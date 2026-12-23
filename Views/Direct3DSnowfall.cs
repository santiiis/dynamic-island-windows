using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using DynamicIsland.Services;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;

namespace DynamicIsland.Views;

/// <summary>
/// The snowfall drawn by Atoll on the graphics card with Direct3D 11, on a thread of its own, once for every frame of
/// the screen: all the flakes in one call into one picture, which DWM only has to put on the screen. (Each flake a
/// visual of Windows' composition moved by DWM on a path of sums, DWM worked through three hundred of them every
/// frame: up to a whole core.) Where a flake is follows from the time alone (<see cref="SnowSky.At"/>); the island's
/// thread only looks, 20 times a second, which flakes have reached the island.
/// The window has no surface of its own and lets clicks through.
/// </summary>
public sealed unsafe class Direct3DSnowfall : ISnowfall
{
    private const int MaxFlakes = 512;
    private const int BufferBytes = 16 + MaxFlakes * 32;
    // as the soft dots were: fainter the further away; a crystal's glow fainter still
    private static readonly float[] Strength = [0x70 / 255f, 0xB0 / 255f, 0xF0 / 255f];
    private const float HaloStrength = 0x55 / 255f;
    private const int Bgra = 87, WaitableFlag = 0x40;

    private const string Hlsl = """
        cbuffer Snow : register(b0)
        {
            float4 Screen;    // 2 / width, -2 / height of the picture (px)
            float4 F[1024];   // two for each flake: (x, y, size, strength), (cos, sin of its turn, 1 for a crystal, 0); px
        };

        struct V
        {
            float4 Pos : SV_Position;
            float2 Local : TEXCOORD0;   // px from the flake's middle
            float3 Flake : TEXCOORD1;   // size (px), strength, 1 for a crystal
            float2 Turn : TEXCOORD2;
        };

        static const float2 Corners[6] = { float2(-1, -1), float2(1, -1), float2(-1, 1), float2(-1, 1), float2(1, -1), float2(1, 1) };

        V vs(uint id : SV_VertexID)
        {
            float4 a = F[id / 6 * 2], b = F[id / 6 * 2 + 1];
            // a crystal's glow and arms reach 1.1 of its size; a pixel more for the arms' soft edge
            float r = b.z > 0 ? a.z * 1.1 + 1 : a.z;
            V o;
            o.Local = Corners[id % 6] * r;
            float2 p = a.xy + o.Local;
            o.Pos = float4(p.x * Screen.x - 1, p.y * Screen.y + 1, 0, 1);
            o.Flake = float3(a.z, a.w, b.z);
            o.Turn = b.xy;
            return o;
        }

        float Seg(float2 p, float2 a, float2 b)
        {
            float2 pa = p - a, ba = b - a;
            return length(pa - ba * saturate(dot(pa, ba) / dot(ba, ba)));
        }

        float4 ps(V v) : SV_Target
        {
            float size = v.Flake.x;
            bool crystal = v.Flake.z > 0;
            // a soft dot: full strength in the middle, three quarters of it 0.45 of the way out, nothing at the rim
            float t = length(v.Local) / (crystal ? size * 1.1 : size);
            float k = t < 0.45 ? 1 - t / 1.8 : 0.75 * saturate((1 - t) / 0.55);
            float3 rgb = t < 0.45 ? lerp(float3(1, 1, 1), float3(0.949, 0.969, 1), t / 0.45)
                                  : lerp(float3(0.949, 0.969, 1), float3(0.91, 0.945, 1), saturate((t - 0.45) / 0.55));
            float a = v.Flake.y * k;
            float4 o = float4(rgb * a, a);
            if (crystal)
            {
                // six arms with two little branches each, folded into half an arm (a twelfth of the turn); lines 0.2 of the size
                float2 q = float2(dot(v.Local, v.Turn), dot(v.Local, float2(-v.Turn.y, v.Turn.x))) / size;
                float ang = atan2(q.y, q.x + 1e-6);
                ang -= floor(ang / 1.0471976) * 1.0471976;
                ang = min(ang, 1.0471976 - ang);
                float2 p = length(q) * float2(cos(ang), sin(ang));
                float d = min(Seg(p, float2(0, 0), float2(1, 0)), Seg(p, float2(0.55, 0), float2(0.73, 0.28)));
                float ink = saturate((0.1 - d) * size + 0.5) * 0.949;
                o = ink + o * (1 - ink);
            }
            return o;
        }
        """;

    private static readonly Guid IID_IDXGIDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    private static readonly Guid IID_IDXGIFactory2 = new("50c83a1c-e072-4c48-87b0-3630fa36a6d0");
    private static readonly Guid IID_IDXGISwapChain2 = new("a8be2ac4-199f-4946-b331-79599fb98de7");
    private static readonly Guid IID_ID3D11Texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

    private readonly SnowSky _sky = new();
    private readonly double _k;   // pixels per DIP
    private readonly System.Windows.Threading.Dispatcher _ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
    private IntPtr _hwnd;
    private DesktopWindowTarget? _target;
    private SpriteVisual? _visual;
    private CompositionSurfaceBrush? _brush;
    private ICompositionSurface? _surface;

    // the graphics card's side: made on the island's thread, then used by the drawing thread alone
    private nint _device, _context, _swapChain, _waitable, _vs, _ps, _buffer, _blend, _raster, _view;
    private int _width, _height;           // the pictures' size (px)
    private volatile int _wantW, _wantH;   // the screen's: the pictures are made that size before the next frame
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _wake = new(false);
    private volatile bool _shown, _stop;
    // times the graphics card was lost (a new driver, a reset): after three, WPF draws the snow
    private static int _lost;

    /// <summary>The flakes as the island's thread last changed them: a copy the drawing thread reads as it is.</summary>
    private sealed record Sky(SnowSky.Flake[] Flakes, double Span, double Wrap);
    private volatile Sky? _shared;
    private long _clockFrom;   // when the snow's clock was started (Stopwatch); 0: stopped
    private long _frames, _busy;   // frames drawn, and the time spent on them (Stopwatch ticks, the wait not counted)
    private int _threadId;
    private bool _hideFromCapture;

    public Rect Monitor { get; private set; }
    public double Density { get; set; } = 1;
    public Func<Point, double, bool>? Land { get; set; }
    public Rect Island { get; set; } = Rect.Empty;
    public IntPtr Handle => _hwnd;
    public bool IsVisible => _hwnd != IntPtr.Zero && Native.IsWindowVisible(_hwnd);
    public event EventHandler? Closed;

    /// <summary>Only to see which flakes reached the island: 20 looks a second (a flake falls 1 to 4 DIP between them).</summary>
    public int FrameMs => 50;

    private Direct3DSnowfall(double k)
    {
        _k = k;
        _thread = new Thread(Run) { IsBackground = true, Name = "Atoll snowfall" };
    }

    /// <summary>The snowfall drawn with Direct3D, or null where it can't be had (then WPF draws it).</summary>
    public static Direct3DSnowfall? TryCreate(Rect monitor, double pixelsPerDip)
    {
        if (_lost >= 3 || Composition.Compositor is not { } c) return null;
        var made = new Direct3DSnowfall(pixelsPerDip);
        try
        {
            made.Make(c, monitor);
            return made;
        }
        catch (Exception e)
        {
            Log.Write("snowfall: Direct3D failed (" + e.GetType().Name + ": " + e.Message + "), drawn by WPF");
            made.FreeCard();
            made.Close();
            return null;
        }
    }

    private (int X, int Y, int W, int H) Pixels(Rect monitor) =>
        ((int)Math.Round(monitor.Left * _k), (int)Math.Round(monitor.Top * _k), Math.Max(1, (int)Math.Round(monitor.Width * _k)), Math.Max(1, (int)Math.Round(monitor.Height * _k)));

    private void Make(Compositor c, Rect monitor)
    {
        Monitor = monitor;
        var (x, y, w, h) = Pixels(monitor);
        // no surface of its own (only composition draws in it); layered + transparent: clicks pass through
        _hwnd = Native.CreateWindowEx(Native.WS_EX_NOREDIRECTIONBITMAP | Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE,
            "Static", "Atoll snow", Native.WS_POPUP, x, y, w, h, IntPtr.Zero, IntPtr.Zero, Native.GetModuleHandle(null), IntPtr.Zero);
        if (_hwnd == IntPtr.Zero) throw new InvalidOperationException("no window");
        Native.SetLayeredWindowAttributes(_hwnd, 0, 255, Native.LWA_ALPHA);
        _target = Composition.TargetFor(_hwnd, topmost: false) ?? throw new InvalidOperationException("no composition for the window");
        MakeCard(w, h);
        _surface = Composition.SurfaceFor(_swapChain) ?? throw new InvalidOperationException("no picture for the swap chain");
        _brush = c.CreateSurfaceBrush(_surface);
        _brush.Stretch = CompositionStretch.None;   // pixel for pixel, from the top left
        _brush.HorizontalAlignmentRatio = 0;
        _brush.VerticalAlignmentRatio = 0;
        _visual = c.CreateSpriteVisual();
        _visual.Size = new Vector2(w, h);
        _visual.Brush = _brush;
        _target.Root = _visual;
        _thread.Start();
    }

    // ---------------------------------------------------------------- Direct3D, through the objects' tables of functions

    private static nint Slot(nint com, int i) => ((nint*)*(nint*)com)[i];

    private static void Check(int hr, string what)
    {
        if (hr < 0) throw new COMException($"{what}: 0x{hr:X8}", hr);
    }

    private static nint Query(nint com, Guid iid)
    {
        Check(Marshal.QueryInterface(com, in iid, out var p), "QueryInterface");
        return p;
    }

    private static void Release(ref nint p)
    {
        if (p != 0) Marshal.Release(p);
        p = 0;
    }

    private void MakeCard(int w, int h)
    {
        const int Hardware = 1;
        const uint BgraSupport = 0x20, SdkVersion = 7;
        Check(Native.D3D11CreateDevice(IntPtr.Zero, Hardware, IntPtr.Zero, BgraSupport, IntPtr.Zero, 0, SdkVersion, out var device, out int level, out var context), "D3D11CreateDevice");
        _device = device; _context = context;
        if (level < 0xA000) throw new NotSupportedException($"Direct3D feature level 0x{level:X}");   // SV_VertexID wants 10.0

        nint dxgi = 0, adapter = 0, factory = 0, chain = 0;
        try
        {
            dxgi = Query(_device, IID_IDXGIDevice);
            Check(((delegate* unmanaged<nint, nint*, int>)Slot(dxgi, 7))(dxgi, &adapter), "IDXGIDevice.GetAdapter");
            Guid iid = IID_IDXGIFactory2;
            Check(((delegate* unmanaged<nint, Guid*, nint*, int>)Slot(adapter, 6))(adapter, &iid, &factory), "IDXGIAdapter.GetParent");
            // DXGI_SWAP_CHAIN_DESC1: w, h, BGRA, no stereo, 1 sample, a render target, 2 pictures, stretched, flip
            // sequential (composition takes no other), premultiplied alpha, a frame-latency waitable object
            var desc = stackalloc uint[12] { (uint)w, (uint)h, Bgra, 0, 1, 0, 0x20, 2, 0, 3, 1, WaitableFlag };
            Check(((delegate* unmanaged<nint, nint, uint*, nint, nint*, int>)Slot(factory, 24))(factory, _device, desc, 0, &chain), "CreateSwapChainForComposition");
            _swapChain = Query(chain, IID_IDXGISwapChain2);
        }
        finally { Release(ref chain); Release(ref factory); Release(ref adapter); Release(ref dxgi); }
        // one frame queued at most: the snow drawn is the snow shown next
        Check(((delegate* unmanaged<nint, uint, int>)Slot(_swapChain, 31))(_swapChain, 1), "SetMaximumFrameLatency");
        _waitable = ((delegate* unmanaged<nint, nint>)Slot(_swapChain, 33))(_swapChain);
        _width = _wantW = w; _height = _wantH = h;

        _vs = Shader(12, Native.CompileShader(Hlsl, "vs", "vs_4_0"));
        _ps = Shader(15, Native.CompileShader(Hlsl, "ps", "ps_4_0"));
        _buffer = ConstantBuffer(BufferBytes);
        // D3D11_BLEND_DESC: premultiplied alpha over what is there (one, one minus the source's alpha)
        var blend = stackalloc byte[264];
        new Span<byte>(blend, 264).Clear();
        var rt = (int*)(blend + 8);
        rt[0] = 1; rt[1] = 2; rt[2] = 6; rt[3] = 1; rt[4] = 2; rt[5] = 6; rt[6] = 1;
        blend[8 + 28] = 0x0F;
        nint bs;
        Check(((delegate* unmanaged<nint, byte*, nint*, int>)Slot(_device, 20))(_device, blend, &bs), "CreateBlendState");
        _blend = bs;
        // D3D11_RASTERIZER_DESC: solid, no faces left out, clipped at depth
        var rd = stackalloc int[10] { 3, 1, 0, 0, 0, 0, 1, 0, 0, 0 };
        nint rs;
        Check(((delegate* unmanaged<nint, int*, nint*, int>)Slot(_device, 22))(_device, rd, &rs), "CreateRasterizerState");
        _raster = rs;
        MakeView();
    }

    /// <summary>A constant buffer the processor writes anew each frame.</summary>
    private nint ConstantBuffer(int bytes)
    {
        var bd = stackalloc uint[6] { (uint)bytes, 2, 4, 0x10000, 0, 0 };   // D3D11_BUFFER_DESC: dynamic, constant, written by the processor
        nint made;
        Check(((delegate* unmanaged<nint, uint*, nint, nint*, int>)Slot(_device, 3))(_device, bd, 0, &made), "CreateBuffer");
        return made;
    }

    private nint Shader(int slot, byte[] code)
    {
        nint made;
        fixed (byte* b = code)
            Check(((delegate* unmanaged<nint, byte*, nuint, nint, nint*, int>)Slot(_device, slot))(_device, b, (nuint)code.Length, 0, &made), "Create shader");
        return made;
    }

    private void MakeView()
    {
        Guid iid = IID_ID3D11Texture2D;
        nint texture = 0, view;
        Check(((delegate* unmanaged<nint, uint, Guid*, nint*, int>)Slot(_swapChain, 9))(_swapChain, 0, &iid, &texture), "GetBuffer");
        try { Check(((delegate* unmanaged<nint, nint, nint, nint*, int>)Slot(_device, 9))(_device, texture, 0, &view), "CreateRenderTargetView"); }
        finally { Release(ref texture); }
        _view = view;
    }

    /// <summary>Everything on the graphics card let go (on the drawing thread as it ends, or where it was never started).</summary>
    private void FreeCard()
    {
        if (_context != 0)
        {
            ((delegate* unmanaged<nint, void>)Slot(_context, 110))(_context);   // ClearState
            ((delegate* unmanaged<nint, void>)Slot(_context, 111))(_context);   // Flush
        }
        Release(ref _view); Release(ref _buffer); Release(ref _blend); Release(ref _raster); Release(ref _vs); Release(ref _ps);
        Release(ref _swapChain); Release(ref _context); Release(ref _device);
        if (_waitable != 0) { Native.CloseHandle(_waitable); _waitable = 0; }
    }

    // ---------------------------------------------------------------- the drawing thread

    private void Run()
    {
        _threadId = (int)Native.GetCurrentThreadId();
        try
        {
            bool empty = true;
            while (!_stop)
            {
                if (!_shown)
                {
                    // nothing left of the snow for when it shows again; then asleep till it does
                    if (!empty && Frame(false) < 0) return;
                    empty = true;
                    _wake.Wait();
                    continue;
                }
                empty = false;
                Native.WaitForSingleObjectEx(_waitable, 100, true);
                long t0 = Stopwatch.GetTimestamp();
                if (_wantW != _width || _wantH != _height) Resize();
                int hr = Frame(true);
                Interlocked.Add(ref _busy, Stopwatch.GetTimestamp() - t0);
                Interlocked.Increment(ref _frames);
                if (hr < 0)
                {
                    Interlocked.Increment(ref _lost);
                    Log.Write($"snowfall: the graphics card was lost (0x{hr:X8}), made again");
                    _ui.BeginInvoke(new Action(Close));
                    return;
                }
            }
        }
        catch (Exception e)
        {
            Interlocked.Increment(ref _lost);
            Log.Write("snowfall: drawing failed (" + e.GetType().Name + ": " + e.Message + ")");
            _ui.BeginInvoke(new Action(Close));
        }
        finally { FreeCard(); }
    }

    private void Resize()
    {
        int w = _wantW, h = _wantH;
        Release(ref _view);
        ((delegate* unmanaged<nint, void>)Slot(_context, 110))(_context);   // ClearState: nothing may hold on to the old pictures
        Check(((delegate* unmanaged<nint, uint, uint, uint, int, uint, int>)Slot(_swapChain, 13))(_swapChain, 2, (uint)w, (uint)h, Bgra, WaitableFlag), "ResizeBuffers");
        _width = w; _height = h;
        MakeView();
    }

    /// <summary>One frame: cleared, the flakes where they are now (or none), and shown at the screen's next frame.</summary>
    private int Frame(bool snow)
    {
        nint ctx = _context, view = _view;
        // a flip-model swap chain lets go of its picture at every Present: bound again each frame
        ((delegate* unmanaged<nint, uint, nint*, nint, void>)Slot(ctx, 33))(ctx, 1, &view, 0);   // OMSetRenderTargets
        var clear = stackalloc float[4] { 0, 0, 0, 0 };
        ((delegate* unmanaged<nint, nint, float*, void>)Slot(ctx, 50))(ctx, view, clear);   // ClearRenderTargetView
        int n = Fill(snow);
        if (n > 0)
        {
            nint buffer = _buffer;
            var viewport = stackalloc float[6] { 0, 0, _width, _height, 0, 1 };
            ((delegate* unmanaged<nint, uint, float*, void>)Slot(ctx, 44))(ctx, 1, viewport);   // RSSetViewports
            ((delegate* unmanaged<nint, nint, void>)Slot(ctx, 43))(ctx, _raster);   // RSSetState
            ((delegate* unmanaged<nint, nint, float*, uint, void>)Slot(ctx, 35))(ctx, _blend, null, 0xFFFFFFFF);   // OMSetBlendState
            ((delegate* unmanaged<nint, int, void>)Slot(ctx, 24))(ctx, 4);   // IASetPrimitiveTopology: a list of triangles
            ((delegate* unmanaged<nint, uint, uint, nint*, void>)Slot(ctx, 7))(ctx, 0, 1, &buffer);   // VSSetConstantBuffers
            ((delegate* unmanaged<nint, nint, nint*, uint, void>)Slot(ctx, 11))(ctx, _vs, null, 0);   // VSSetShader
            ((delegate* unmanaged<nint, nint, nint*, uint, void>)Slot(ctx, 9))(ctx, _ps, null, 0);   // PSSetShader
            ((delegate* unmanaged<nint, uint, uint, void>)Slot(ctx, 13))(ctx, (uint)n * 6, 0);   // Draw: two triangles a flake
        }
        // the whole picture every frame: with only the squares round the flakes handed over (Present1) DWM spent
        // less, but Present itself took 5 ms a frame on ~200 of them, the two together no lighter (10.12, 60 Hz)
        return ((delegate* unmanaged<nint, uint, uint, int>)Slot(_swapChain, 8))(_swapChain, 1, 0);   // Present at the screen's next frame
    }

    /// <summary>The picture's size and the flakes where they are now into the constant buffer; how many flakes.</summary>
    private int Fill(bool snow)
    {
        var sky = snow ? _shared : null;
        var map = stackalloc nint[2];   // D3D11_MAPPED_SUBRESOURCE
        const int WriteDiscard = 4;
        if (((delegate* unmanaged<nint, nint, uint, int, uint, nint*, int>)Slot(_context, 14))(_context, _buffer, 0, WriteDiscard, 0, map) < 0) return 0;
        var p = (float*)map[0];
        p[0] = 2f / _width; p[1] = -2f / _height; p[2] = p[3] = 0;
        p += 4;
        double t = Now(), k = _k;
        int n = sky == null ? 0 : Math.Min(sky.Flakes.Length, MaxFlakes);
        for (int i = 0; i < n; i++, p += 8)
        {
            ref readonly var f = ref sky!.Flakes[i];
            var (x, y) = SnowSky.At(f, t, sky.Span, sky.Wrap);
            double turn = f.Crystal ? SnowSky.Spin(f, t) : 0;
            p[0] = (float)(x * k); p[1] = (float)(y * k); p[2] = (float)(f.Size * k);
            p[3] = f.Crystal ? HaloStrength : Strength[f.Depth];
            p[4] = (float)Math.Cos(turn); p[5] = (float)Math.Sin(turn); p[6] = f.Crystal ? 1 : 0; p[7] = 0;
        }
        ((delegate* unmanaged<nint, nint, uint, void>)Slot(_context, 15))(_context, _buffer, 0);   // Unmap
        return n;
    }

    // ---------------------------------------------------------------- ISnowfall (the island's thread)

    /// <summary>The snow's clock now (seconds, 0..Period): both threads read it.</summary>
    private double Now()
    {
        long from = Volatile.Read(ref _clockFrom);
        return from == 0 ? 0 : (Stopwatch.GetTimestamp() - from) / (double)Stopwatch.Frequency % SnowSky.Period;
    }

    public bool HideFromCapture
    {
        get => _hideFromCapture;
        set
        {
            _hideFromCapture = value;
            if (_hwnd != IntPtr.Zero) Native.SetWindowDisplayAffinity(_hwnd, value ? Native.WDA_EXCLUDEFROMCAPTURE : 0);
        }
    }

    public void Show()
    {
        if (_hwnd == IntPtr.Zero) return;
        Native.ShowWindow(_hwnd, 4);   // SW_SHOWNOACTIVATE
        if (Volatile.Read(ref _clockFrom) == 0) Volatile.Write(ref _clockFrom, Stopwatch.GetTimestamp());
        _shown = true;
        _wake.Set();
    }

    /// <summary>Hidden (a program over the whole screen, a game): the drawing thread sleeps, nothing is drawn for nobody.</summary>
    public void Hide()
    {
        if (_hwnd == IntPtr.Zero || !Native.IsWindowVisible(_hwnd)) return;
        Native.ShowWindow(_hwnd, 0);
        _shown = false;
        _wake.Reset();
        Volatile.Write(ref _clockFrom, 0);
    }

    public void Close()
    {
        if (_hwnd == IntPtr.Zero) return;
        _stop = true;
        _wake.Set();
        if (_thread.IsAlive && Thread.CurrentThread != _thread) _thread.Join(500);
        Native.DestroyWindow(_hwnd);
        _hwnd = IntPtr.Zero;
        _visual?.Dispose();
        _brush?.Dispose();
        (_surface as IDisposable)?.Dispose();
        _target?.Dispose();
        _visual = null; _brush = null; _surface = null; _target = null;
        Closed?.Invoke(this, EventArgs.Empty);
    }

    public void KeepOnDesktop() => JustAboveDesktop(_hwnd);

    /// <summary>
    /// Down to just above the desktop (the wallpaper and its icons), under every program's window. Nothing about the
    /// desktop is changed.
    /// </summary>
    internal static void JustAboveDesktop(IntPtr h)
    {
        var desk = Native.DesktopWindow();
        if (h == IntPtr.Zero || desk == IntPtr.Zero || Native.NextWindow(h) == desk) return;
        var above = Native.PreviousWindow(desk);
        const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10, SWP_NOOWNERZORDER = 0x200;
        // under the window that is right above the desktop = right above the desktop
        Native.SetWindowPos(h, above == IntPtr.Zero || above == h ? new IntPtr(1) : above, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
    }

    public void MoveTo(Rect monitor)
    {
        if (_hwnd == IntPtr.Zero) return;
        Monitor = monitor;
        var (x, y, w, h) = Pixels(monitor);
        const uint SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;
        Native.SetWindowPos(_hwnd, IntPtr.Zero, x, y, w, h, SWP_NOZORDER | SWP_NOACTIVATE);
        if (_visual != null) _visual.Size = new Vector2(w, h);
        _wantW = w; _wantH = h;
        _sky.Clear();
        _shared = null;
    }

    public void Step(double dt)
    {
        if (_hwnd == IntPtr.Zero) return;
        _sky.Step(Now(), Monitor, Density, Island, Land);
        // handed to the drawing thread only when a flake came or went (one landed, the screen or the density changed)
        var shared = _shared;
        if (shared != null && shared.Span == _sky.Span && shared.Wrap == _sky.Wrap && Same(shared.Flakes, _sky.Flakes)) return;
        _shared = new Sky([.. _sky.Flakes], _sky.Span, _sky.Wrap);
    }

    private static bool Same(SnowSky.Flake[] a, List<SnowSky.Flake> b)
    {
        if (a.Length != b.Count) return false;
        for (int i = 0; i < a.Length; i++) if (a[i].Born != b[i].Born) return false;
        return true;
    }

    public (int Flakes, int Near) TestState => _sky.TestState;

#if DEBUG
    /// <summary>Tests: frames drawn so far, the time spent drawing them (ms), the drawing thread.</summary>
    internal long TestFrames => Interlocked.Read(ref _frames);
    internal double TestBusyMs => Interlocked.Read(ref _busy) * 1000.0 / Stopwatch.Frequency;
    internal int TestThread => _threadId;

    /// <summary>Tests: where the sums say each flake is now (screen DIP): the drawn flakes should be just there.</summary>
    internal List<(Point At, double Radius, int Depth, bool Crystal)> TestReckoned()
    {
        double t = Now();
        return _sky.Flakes.Select(f => { var (x, y) = _sky.At(f, t); return (new Point(x + Monitor.Left, y + Monitor.Top), f.Crystal ? f.Size * 1.1 : f.Size, f.Depth, f.Crystal); }).ToList();
    }
#endif
}
