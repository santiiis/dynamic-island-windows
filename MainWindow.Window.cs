using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// The island's window and where it takes the mouse.
/// Composed: a plain window that Windows puts together from what the graphics card drew, see-through by its alpha —
/// nothing is copied on the CPU, as a layered window is copied on every change. Layered: the window as it always was.
/// Either way clicks land only on what can be seen: the island's outline (not the square box around it, not its
/// shadow), the handle, a pill beside it; anywhere else they go to the window underneath.
/// </summary>
public partial class MainWindow
{
    private readonly bool _composed;
    private bool _yieldThrough, _shapeThrough, _hitFailLogged;
    private readonly DispatcherTimer _hitPoll = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(50) };

    /// <summary>
    /// "--window composed|layered" on the command line, else Settings.WindowMode; layered unless "composed" is asked for
    /// (and the graphics card draws it). Composed is a little smoother while Windows' compositor has time to spare (the
    /// open and fold at 59 frames a second against 57, the compositor at a third of the work), but each of its frames
    /// waits for the compositor: busy with a live wallpaper and the snowfall, it got 19-29 frames a second where the
    /// layered window kept 50-60.
    /// </summary>
    private static bool ComposedWanted(string[] args)
    {
        int i = Array.IndexOf(args, "--window");
        string want = i >= 0 ? args.ElementAtOrDefault(i + 1) ?? "" : Settings.Current.WindowMode;
        return want == "composed" && (RenderCapability.Tier >> 16) >= 2;
    }

    /// <summary>In the constructor, before the window exists: a plain window instead of a layered one.</summary>
    private void UseComposedWindow()
    {
        AllowsTransparency = false;
        // ClearType counts on an opaque background: on a see-through window its colour fringes would show
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);
    }

    /// <summary>In SourceInitialized, after the window's message hook is in place.</summary>
    private void PrepareComposedWindow()
    {
        LiveGlass.Prepare(this);   // see-through by its alpha, no system border or rounding
        // Only a layered window lets clicks through (WS_EX_TRANSPARENT). With a constant alpha of 255 it is still drawn
        // and composed as a plain window. WPF takes the style off such a window on every move: see WindowMessage.
        int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, ex | Native.WS_EX_LAYERED | WS_EX_TRANSPARENT);
        bool alpha = Native.SetLayeredWindowAttributes(_hwnd, 0, 255, Native.LWA_ALPHA);
        _shapeThrough = true;
        bool layered = (Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE) & Native.WS_EX_LAYERED) != 0;
        Log.Write($"island window: composed (layered for clicks: {layered}, alpha set: {alpha})");
    }

    /// <summary>From WndProc, first: true when the message was handled here.</summary>
    private bool WindowMessage(int msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == Native.WM_STYLECHANGING && _composed && unchecked((int)(long)wParam) == Native.GWL_EXSTYLE)
        {
            // WPF (HwndTarget) clears WS_EX_LAYERED on every move or resize of a window it doesn't draw see-through
            // itself. Kept here — STYLESTRUCT.styleNew is at offset 4 — and WPF still draws the window as a plain one.
            Marshal.WriteInt32(lParam, 4, Marshal.ReadInt32(lParam, 4) | Native.WS_EX_LAYERED);
            return true;
        }
        if (msg == Native.WM_MOUSEMOVE) UpdateClickThrough();   // off the outline: the very next click goes through
        return false;
    }

    /// <summary>A few times a second, and about every frame near the island so it takes the cursor as it arrives.</summary>
    private void PollClickThrough()
    {
        var want = TimeSpan.FromMilliseconds(UpdateClickThrough() ? 16 : 50);
        if (_hitPoll.Interval != want) _hitPoll.Interval = want;
    }

    /// <summary>Lets the cursor through unless it is on something of ours. Returns whether it is near the island.</summary>
    private bool UpdateClickThrough()
    {
        if (_hwnd == IntPtr.Zero) return false;
        Native.GetCursorPos(out var c);
        if (_fakeCursor is Native.POINT fake) c = fake;
        var at = new Point(c.X, c.Y);
        bool catches;
        try { catches = _dragging || Mouse.Captured != null || CatchesClicks(at); }   // in the hand (a drag, a slider) it keeps the cursor
        catch (InvalidOperationException e)
        {
            catches = !_composed;   // as the window was without this: a composed window would block the screen
            if (!_hitFailLogged) { _hitFailLogged = true; Log.Write("island window: hit test failed: " + e.Message); }
        }
        if (catches == _shapeThrough)
        {
            _shapeThrough = !catches;
            ApplyClickThrough();
        }
        return NearIsland(at);
    }

    private void ApplyClickThrough()
    {
        if (_hwnd == IntPtr.Zero) return;
        bool on = _yieldThrough || _shapeThrough;
        int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
        if (((ex & WS_EX_TRANSPARENT) != 0) == on) return;
        Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, on ? ex | WS_EX_TRANSPARENT : ex & ~WS_EX_TRANSPARENT);
    }

    /// <summary>Is there something of ours to click at this screen point?</summary>
    private bool CatchesClicks(Point screen)
    {
        if (!IsVisible || Root.Visibility != Visibility.Visible || !Root.IsHitTestVisible || Root.Opacity < 0.05 || PresentationSource.FromVisual(Root) == null) return false;
        if (OnOutline(screen)) return true;
        bool hit = false;
        VisualTreeHelper.HitTest(Root, SkipForClicks, _ => { hit = true; return HitTestResultBehavior.Stop; }, new PointHitTestParameters(Root.PointFromScreen(screen)));
        return hit;
    }

    /// <summary>The island's own outline as drawn now (with its waves, its pull towards the cursor, its ears).</summary>
    private bool OnOutline(Point screen)
    {
        if (!Island.IsVisible || !Island.IsHitTestVisible || Island.Opacity < 0.05 || IslandShape.Data is not Geometry shape || PresentationSource.FromVisual(IslandShape) == null) return false;
        return shape.FillContains(IslandShape.PointFromScreen(screen), 0.25, ToleranceType.Absolute);
    }

    // the island itself counts by its outline (above); elsewhere what is hidden or has nothing to see lets the cursor
    // through, as a layered window's empty pixels do
    private HitTestFilterBehavior SkipForClicks(DependencyObject d)
    {
        if (d == Island || d is UIElement { IsVisible: false } or UIElement { IsHitTestVisible: false } or UIElement { Opacity: < 0.05 })
            return HitTestFilterBehavior.ContinueSkipSelfAndChildren;
        bool empty = d switch { Panel p => Clear(p.Background), Border b => Clear(b.Background), _ => false };
        return empty ? HitTestFilterBehavior.ContinueSkipSelf : HitTestFilterBehavior.Continue;
    }

    private static bool Clear(Brush? b) => b == null || b.Opacity <= 0 || b is SolidColorBrush { Color.A: 0 };

    /// <summary>Within reach of the island (or of the handle while it is put away).</summary>
    private bool NearIsland(Point screen)
    {
        FrameworkElement? el = Island.IsVisible ? Island : Handle.IsVisible ? Handle : null;
        if (el == null || PresentationSource.FromVisual(el) == null) return false;
        var r = new Rect(el.PointToScreen(new Point(0, 0)), el.PointToScreen(new Point(el.ActualWidth, el.ActualHeight)));
        r.Inflate(120, 120);
        return r.Contains(screen);
    }
}
