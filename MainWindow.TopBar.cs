using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using DynamicIsland.Services;
using Microsoft.Win32;

namespace DynamicIsland;

/// <summary>
/// Reserves a real desktop AppBar strip at the top of the monitor (Bloom-style) so maximized windows
/// start right below the island instead of sliding behind it.
/// Uses a dedicated hidden host window instead of MainWindow's HWND so WDA_EXCLUDEFROMCAPTURE,
/// WS_EX_TOOLWINDOW and spring resize animations on the island remain completely untouched.
/// </summary>
public partial class MainWindow
{
    private const uint ABM_NEW = 0x00000000;
    private const uint ABM_REMOVE = 0x00000001;
    private const uint ABM_QUERYPOS = 0x00000002;
    private const uint ABM_SETPOS = 0x00000003;
    private const uint ABE_TOP = 1;
    private const uint ABE_BOTTOM = 3;

    private enum Strip { None, Top, Bottom }
    private Strip _stripSide;
    /// <summary>Inner (top) edge of the bottom strip (DIP), as Windows granted it; null when the strip is not at the bottom.</summary>
    private double? _stripBottom;

    private bool StripActive => _settings.ReserveTopSpace && WantedStrip() != Strip.None;

    /// <summary>Which edge needs reserved space for where the user put the island.</summary>
    private Strip WantedStrip()
    {
        if (_settings.Attach is "left" or "right" or "taskbar") return Strip.None;
        if (_settings.Docked) return Strip.Top;
        double k = Dpi;
        var a = Anchor();
        var b = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)(a.X * k), (int)(a.Y * k))).Bounds;
        double top = a.Y - 20;
        if (top <= b.Top / k + 80) return Strip.Top;
        if (top + CompactHeight * UiScale >= b.Bottom / k - 160) return Strip.Bottom;
        return Strip.None;
    }

    private void SyncStrip()
    {
        if (!_settings.ReserveTopSpace)
        {
            if (_topAppBarRegistered) DisableFixedTopAppBar();
            return;
        }
        if (WantedStrip() != _stripSide) UpdateFixedTopAppBarPosition();
    }
    private const int ABN_POSCHANGED = 0x00000001;
    private const uint MONITOR_DEFAULTTONEAREST = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct TOP_APPBARDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public Native.RECT rc;
        public int lParam;
    }

    [DllImport("shell32.dll", CallingConvention = CallingConvention.StdCall)]
    private static extern IntPtr SHAppBarMessage(uint dwMessage, ref TOP_APPBARDATA pData);

    private readonly object _topAppBarLock = new();
    private Window? _topAppBarHost;
    private HwndSource? _topAppBarSource;
    private IntPtr _topAppBarHwnd;
    private uint _topAppBarCallbackMsg;
    private bool _topAppBarRegistered;
    private bool _topAppBarUpdating;
    private bool _topAppBarDisplayHooked;
    private bool _topAppBarExitHooked;

    /// <summary>Enables (or re-enables) the hidden top AppBar host. Safe to call multiple times.</summary>
    public void EnableFixedTopAppBar()
    {
        if (_shutDown || _fullscreenHidden) return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(EnableFixedTopAppBar, DispatcherPriority.Normal);
            return;
        }

        EnsureTopAppBarHost();
        if (_topAppBarHwnd == IntPtr.Zero) return;

        HookTopAppBarEvents();

        lock (_topAppBarLock)
        {
            if (!_topAppBarRegistered)
            {
                var abd = NewTopAppBarData(_topAppBarHwnd);
                SHAppBarMessage(ABM_NEW, ref abd);
                _topAppBarRegistered = true;
            }
        }

        UpdateFixedTopAppBarPosition();
    }

    /// <summary>Removes the top AppBar registration and frees the reserved desktop WorkArea. Idempotent.</summary>
    public void DisableFixedTopAppBar()
    {
        UnhookDisplaySettingsChanged();

        IntPtr hwndToRemove;
        lock (_topAppBarLock)
        {
            if (!_topAppBarRegistered && _topAppBarHwnd == IntPtr.Zero) return;
            hwndToRemove = _topAppBarHwnd;
            _topAppBarRegistered = false;
            _stripSide = Strip.None;
            _stripBottom = null;
        }

        if (hwndToRemove != IntPtr.Zero)
        {
            try
            {
                var abd = new TOP_APPBARDATA
                {
                    cbSize = Marshal.SizeOf<TOP_APPBARDATA>(),
                    hWnd = hwndToRemove
                };
                SHAppBarMessage(ABM_REMOVE, ref abd);
            }
            catch (Exception ex)
            {
                Log.Write("topbar: ABM_REMOVE failed: " + ex.Message);
            }
        }

        if (Dispatcher.CheckAccess())
        {
            DestroyTopAppBarHost();
        }
        else if (!_shutDown)
        {
            try { Dispatcher.BeginInvoke(DestroyTopAppBarHost, DispatcherPriority.Normal); }
            catch (InvalidOperationException) { }
        }
    }

    /// <summary>Total reserved strip height in DIPs: 48 DIPs docked, 52 DIPs floating (12 DIP headroom for music glow).</summary>
    private double TopReservedHeightDip => IslandTopMargin + CompactHeight + 12.0;

    /// <summary>Recalculates and applies the reserved top strip height for the current monitor and DPI.</summary>
    public void UpdateFixedTopAppBarPosition()
    {
        if (_shutDown || _fullscreenHidden || _topAppBarHwnd == IntPtr.Zero) return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(UpdateFixedTopAppBarPosition, DispatcherPriority.Normal);
            return;
        }
        if (_topAppBarUpdating) return;

        _topAppBarUpdating = true;
        double? oldBottom = _stripBottom;
        var oldSide = _stripSide;
        try
        {
            var side = WantedStrip();
            if (side == Strip.None)
            {
                if (_topAppBarRegistered)
                {
                    var gone = NewTopAppBarData(_topAppBarHwnd);
                    SHAppBarMessage(ABM_REMOVE, ref gone);
                    _topAppBarRegistered = false;
                }
                _stripSide = Strip.None;
                _stripBottom = null;
                return;
            }
            if (!_topAppBarRegistered)
            {
                var added = NewTopAppBarData(_topAppBarHwnd);
                SHAppBarMessage(ABM_NEW, ref added);
                _topAppBarRegistered = true;
            }

            var dpi = VisualTreeHelper.GetDpi(this);
            double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
            double heightDip = side == Strip.Top ? TopReservedHeightDip : CompactHeight * UiScale + 2 * EdgeGap;
            int heightPx = Math.Max(1, (int)Math.Ceiling(heightDip * scaleY));

            var bounds = GetTopAppBarMonitorBounds();
            var abd = NewTopAppBarData(_topAppBarHwnd);
            abd.uEdge = side == Strip.Top ? ABE_TOP : ABE_BOTTOM;
            abd.rc = new Native.RECT
            {
                Left = bounds.Left,
                Top = side == Strip.Top ? bounds.Top : bounds.Bottom - heightPx,
                Right = bounds.Right,
                Bottom = side == Strip.Top ? bounds.Top + heightPx : bounds.Bottom
            };

            SHAppBarMessage(ABM_QUERYPOS, ref abd);
            // Windows moves the rect past the taskbar and other AppBars; keep the requested height.
            if (side == Strip.Top) abd.rc.Bottom = abd.rc.Top + heightPx;
            else abd.rc.Top = abd.rc.Bottom - heightPx;
            SHAppBarMessage(ABM_SETPOS, ref abd);

            _stripSide = side;
            _stripBottom = side == Strip.Bottom ? abd.rc.Top / scaleY : null;
        }
        catch (Exception ex)
        {
            Log.Write("topbar: update position failed: " + ex.Message);
        }
        finally
        {
            _topAppBarUpdating = false;
            if (oldSide != _stripSide)
            {
                ClearTopStripClip();
                _shrinkTimer.Start();   // the folded window takes its new height and clip
            }
            if (oldBottom != _stripBottom)
                Dispatcher.BeginInvoke(() => FollowEdge(animate: true), DispatcherPriority.Background);
        }
    }

    /// <summary>Toggles the fixed top AppBar on or off.</summary>
    public void ToggleFixedTopAppBar(bool enable)
    {
        if (enable) EnableFixedTopAppBar();
        else DisableFixedTopAppBar();
    }

    private TOP_APPBARDATA NewTopAppBarData(IntPtr hwnd) => new()
    {
        cbSize = Marshal.SizeOf<TOP_APPBARDATA>(),
        hWnd = hwnd,
        uCallbackMessage = _topAppBarCallbackMsg
    };

    private void EnsureTopAppBarHost()
    {
        if (_topAppBarHost != null && _topAppBarHwnd != IntPtr.Zero) return;

        if (_topAppBarCallbackMsg == 0)
            _topAppBarCallbackMsg = RegisterWindowMessage("DynamicIsland.TopAppBar.Callback");

        var host = new Window
        {
            Width = 1,
            Height = 1,
            Left = -10000,
            Top = -10000,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ShowInTaskbar = false,
            ShowActivated = false,
            ResizeMode = ResizeMode.NoResize,
            Topmost = false,
            Title = "AtollTopAppBarHost"
        };

        var helper = new WindowInteropHelper(host);
        IntPtr hwnd = helper.EnsureHandle();
        Native.SetWindowLong(hwnd, Native.GWL_EXSTYLE, Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW);
        host.Show();

        var source = HwndSource.FromHwnd(hwnd);
        source?.AddHook(TopAppBarWndProc);

        _topAppBarHost = host;
        _topAppBarSource = source;
        _topAppBarHwnd = hwnd;
    }

    private void DestroyTopAppBarHost()
    {
        if (_topAppBarRegistered) return; // re-enabled in the meantime

        var source = _topAppBarSource;
        var host = _topAppBarHost;
        _topAppBarSource = null;
        _topAppBarHost = null;
        _topAppBarHwnd = IntPtr.Zero;

        try { source?.RemoveHook(TopAppBarWndProc); }
        catch { }

        if (host != null)
        {
            try { host.Close(); }
            catch { }
        }
    }

    private IntPtr TopAppBarWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_topAppBarCallbackMsg != 0 && msg == (int)_topAppBarCallbackMsg)
        {
            if (wParam.ToInt32() == ABN_POSCHANGED)
            {
                Dispatcher.BeginInvoke(UpdateFixedTopAppBarPosition, DispatcherPriority.Background);
            }
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void HookTopAppBarEvents()
    {
        if (!_topAppBarDisplayHooked)
        {
            SystemEvents.DisplaySettingsChanged += OnTopAppBarDisplaySettingsChanged;
            _topAppBarDisplayHooked = true;
        }
        if (!_topAppBarExitHooked)
        {
            AppDomain.CurrentDomain.ProcessExit += OnTopAppBarProcessExit;
            _topAppBarExitHooked = true;
        }
    }

    private void UnhookDisplaySettingsChanged()
    {
        if (!_topAppBarDisplayHooked) return;
        SystemEvents.DisplaySettingsChanged -= OnTopAppBarDisplaySettingsChanged;
        _topAppBarDisplayHooked = false;
    }

    private void OnTopAppBarDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (_shutDown || !_settings.ReserveTopSpace || _fullscreenHidden) return;
        try { Dispatcher.BeginInvoke(UpdateFixedTopAppBarPosition, DispatcherPriority.Background); }
        catch (InvalidOperationException) { }
    }

    private void OnTopAppBarProcessExit(object? sender, EventArgs e)
    {
        try
        {
            IntPtr hwnd;
            lock (_topAppBarLock)
            {
                if (!_topAppBarRegistered) return;
                hwnd = _topAppBarHwnd;
                _topAppBarRegistered = false;
            }
            if (hwnd != IntPtr.Zero)
            {
                var abd = new TOP_APPBARDATA
                {
                    cbSize = Marshal.SizeOf<TOP_APPBARDATA>(),
                    hWnd = hwnd
                };
                SHAppBarMessage(ABM_REMOVE, ref abd);
            }
        }
        catch { }
    }

    private Native.RECT GetTopAppBarMonitorBounds()
    {
        if (_hwnd != IntPtr.Zero)
        {
            IntPtr monitor = Native.MonitorFromWindow(_hwnd, MONITOR_DEFAULTTONEAREST);
            if (monitor != IntPtr.Zero)
            {
                var mi = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
                if (Native.GetMonitorInfo(monitor, ref mi))
                    return mi.rcMonitor;
            }
        }

        var primary = System.Windows.Forms.Screen.PrimaryScreen?.Bounds ?? new System.Drawing.Rectangle(0, 0, 1920, 1080);
        return new Native.RECT
        {
            Left = primary.Left,
            Top = primary.Top,
            Right = primary.Right,
            Bottom = primary.Bottom
        };
    }
}
