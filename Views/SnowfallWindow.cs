using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland.Views;

/// <summary>
/// The snowfall drawn by WPF, where Direct3D can't be had (<see cref="Direct3DSnowfall"/> is the usual
/// one): a see-through window over the whole screen. WPF copies its whole picture from the graphics card back to
/// memory on every frame, on the one thread that draws the island too, so it is stepped less often on big screens.
/// </summary>
public sealed class SnowfallWindow : Window, ISnowfall
{
    private sealed class Canvas : FrameworkElement
    {
        public SnowSky Sky = new();
        public double T;
        protected override void OnRender(DrawingContext dc)
        {
            foreach (var f in Sky.Flakes)
            {
                var (x, y) = Sky.At(f, T);
                if (f.Crystal)
                {
                    double h = f.Size * 1.1, spin = SnowSky.Spin(f, T);
                    dc.DrawImage(CrystalHalo, new Rect(x - h, y - h, h * 2, h * 2));
                    dc.PushTransform(new MatrixTransform(f.Size * Math.Cos(spin), f.Size * Math.Sin(spin), -f.Size * Math.Sin(spin), f.Size * Math.Cos(spin), x, y));
                    dc.DrawGeometry(null, CrystalPen, Crystal);
                    dc.Pop();
                }
                else dc.DrawImage(Soft[f.Depth], new Rect(x - f.Size, y - f.Size, f.Size * 2, f.Size * 2));
            }
        }
    }

    // a soft round flake for each depth, a ready-made picture: a bright middle fading out, fainter the further away
    // (as ellipses filled with a radial gradient, three hundred of them were the costliest thing Atoll drew)
    private static readonly System.Windows.Media.Imaging.BitmapSource[] Soft = [SoftFlake(0x70), SoftFlake(0xB0), SoftFlake(0xF0)];
    private static System.Windows.Media.Imaging.BitmapSource SoftFlake(byte a) =>
        Sprites.Dot(Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF), Color.FromArgb(0, 0xE8, 0xF1, 0xFF), a / 255.0);

    // a six-pointed crystal on a unit circle, drawn with a thin bright pen
    private static readonly Geometry Crystal = MakeCrystal();
    private static readonly Pen CrystalPen = MakePen();
    // a soft glow behind each crystal, so it reads against any wallpaper
    private static readonly System.Windows.Media.Imaging.BitmapSource CrystalHalo = SoftFlake(0x55);
    private static Geometry MakeCrystal()
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
            foreach (var (a, b) in SnowSky.CrystalLines())
            {
                c.BeginFigure(a, false, false);
                c.LineTo(b, true, false);
            }
        g.Freeze();
        return g;
    }
    private static Pen MakePen() { var p = new Pen(new SolidColorBrush(Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF)), 0.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; p.Freeze(); return p; }

    private readonly Canvas _canvas = new();
    private bool _hideFromCapture;

    public double Density { get; set; } = 1;

    public int FrameMs
    {
        get
        {
            double mp = Monitor.Width * Monitor.Height * Dpi * Dpi / 1e6;
            int ms = mp <= 2.4 ? 40 : mp <= 4.5 ? 50 : 66;   // 25, 20, 15 a second: the flakes drift slowly, it is enough
            return Density < 1 ? ms * 3 / 2 : ms;
        }
    }

    private double Dpi => PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1;

    public Rect Monitor { get; private set; }
    public Func<Point, double, bool>? Land { get; set; }
    public Rect Island { get; set; } = Rect.Empty;

    public SnowfallWindow(Rect monitor)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        Topmost = false;
        Title = "Atoll snow";
        Content = _canvas;
        _canvas.IsHitTestVisible = false;
        MoveTo(monitor);
        SourceInitialized += (_, _) =>
        {
            // click-through and never activated: whatever is under the snow keeps working
            var h = Handle;
            Native.SetWindowLong(h, Native.GWL_EXSTYLE, Native.GetWindowLong(h, Native.GWL_EXSTYLE) | 0x20 | Native.WS_EX_TOOLWINDOW | 0x08000000);
            HideFromCapture = _hideFromCapture;
        };
    }

    public IntPtr Handle => new WindowInteropHelper(this).Handle;

    public void KeepOnDesktop() => Direct3DSnowfall.JustAboveDesktop(Handle);

    public bool HideFromCapture
    {
        get => _hideFromCapture;
        set
        {
            _hideFromCapture = value;
            var h = Handle;
            if (h != IntPtr.Zero) Native.SetWindowDisplayAffinity(h, value ? Native.WDA_EXCLUDEFROMCAPTURE : 0);
        }
    }

    public void MoveTo(Rect monitor)
    {
        Monitor = monitor;
        Left = monitor.Left; Top = monitor.Top; Width = monitor.Width; Height = monitor.Height;
        _canvas.Sky.Clear();
    }

    public void Step(double dt)
    {
        _canvas.T = (_canvas.T + dt) % SnowSky.Period;
        _canvas.Sky.Step(_canvas.T, Monitor, Density, Island, Land);
        _canvas.InvalidateVisual();
    }

    public (int Flakes, int Near) TestState => _canvas.Sky.TestState;
}
