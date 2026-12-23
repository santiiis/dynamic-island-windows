using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Small touches that make the island feel of a piece: content moves on the island's own spring, the page that is
/// left slips away while the new one comes in, the shadow takes the colour of the song playing, and a press gives
/// way under the cursor.
/// </summary>
public partial class MainWindow
{
    // ---------------------------------------------------------------- one spring

    /// <summary>The island's width spring as an easing curve (Fast and Calm in Settings change both alike).</summary>
    private Services.IslandSpringEase IslandEase()
    {
        var e = new Services.IslandSpringEase { Stiffness = _w.Stiffness, Damping = _w.Damping };
        e.Freeze();
        return e;
    }

    // ---------------------------------------------------------------- the page that is left

    private FrameworkElement? _shownPage;
    private int _leaveGen;

    /// <summary>
    /// Tabs: every page but the new one goes; the one that was on screen slips a little the other way and fades in
    /// 0.13 s (no blur on it: a blur over a whole page costs frames), while the new one comes in over it.
    /// </summary>
    private void SwapPages(FrameworkElement next, double slide)
    {
        var was = _shownPage ?? AllPages.FirstOrDefault(p => p != next && p.Visibility == Visibility.Visible);
        _shownPage = next;
        foreach (var page in AllPages)
        {
            if (page == next) continue;
            if (page == was && page.IsVisible && _mode == Mode.Expanded && !Services.Motion.Reduced && !HasNativeWindow(page)) LeavePage(page, slide);
            else if (page.Visibility != Visibility.Collapsed || page.Opacity < 1 || !page.IsHitTestVisible) { page.Visibility = Visibility.Collapsed; ResetPage(page); }
        }
        next.IsHitTestVisible = true;
    }

    private void LeavePage(FrameworkElement page, double slide)
    {
        int gen = ++_leaveGen;
        page.IsHitTestVisible = false;
        page.Effect = null;
        page.RenderTransformOrigin = new Point(0.5, 0);
        if (page.RenderTransform is not TransformGroup { Children: [ScaleTransform { IsFrozen: false } st, TranslateTransform { IsFrozen: false } tt] })
        {
            st = new ScaleTransform(1, 1);
            tt = new TranslateTransform();
            page.RenderTransform = new TransformGroup { Children = { st, tt } };
        }
        var dur = TimeSpan.FromMilliseconds(150);
        tt.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-slide * 0.45, dur) { EasingFunction = CssEase });
        var shrink = new DoubleAnimation(0.985, dur) { EasingFunction = CssEase };
        st.BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
        st.BeginAnimation(ScaleTransform.ScaleYProperty, shrink);
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(130)) { EasingFunction = CssEase };
        fade.Completed += (_, _) =>
        {
            if (gen != _leaveGen || ReferenceEquals(page, _shownPage)) return;   // switched again meanwhile
            page.Visibility = Visibility.Collapsed;
            ResetPage(page);
        };
        page.BeginAnimation(OpacityProperty, fade);
    }

    private static void ResetPage(FrameworkElement page)
    {
        page.BeginAnimation(OpacityProperty, null);
        page.Opacity = 1;
        page.IsHitTestVisible = true;
        page.RenderTransform = Transform.Identity;
        page.Effect = null;
    }

    /// <summary>A page with a window of its own inside (the chat, the web player): it can't fade, so it goes at once.</summary>
    private static bool HasNativeWindow(DependencyObject d)
    {
        if (d is HwndHost { IsVisible: true }) return true;
        for (int i = 0, n = VisualTreeHelper.GetChildrenCount(d); i < n; i++)
            if (HasNativeWindow(VisualTreeHelper.GetChild(d, i))) return true;
        return false;
    }

    // ---------------------------------------------------------------- the shadow in the song's colour

    private Color _shadowRest = Colors.Black;

    private double ShadowOpacity => (_settings.DarkTheme && !GlassScene ? 0.38 : 0.18) + (_shadowRest != Colors.Black ? 0.2 : 0);

    /// <summary>
    /// While music plays, the island's shadow turns, over a second, into a deep glow of the cover's colour; paused or
    /// silent, back to black. (Settings › reacting to music; not with light graphics.)
    /// </summary>
    private void TintShadow(Color? cover)
    {
        var want = cover is Color c && _settings.Reactive && !Lite
            ? Color.FromRgb((byte)(c.R * 0.78), (byte)(c.G * 0.78), (byte)(c.B * 0.78))
            : Colors.Black;
        if (want == _shadowRest || IslandShadow is not DropShadowEffect fx) return;
        _shadowRest = want;
        var dur = TimeSpan.FromMilliseconds(Services.Motion.Reduced ? 1 : 1000);
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        Color fromColor = fx.Color; double fromOpacity = fx.Opacity;
        fx.Color = want;
        fx.Opacity = ShadowOpacity;
        fx.BeginAnimation(DropShadowEffect.ColorProperty, new ColorAnimation(fromColor, want, dur) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        fx.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(fromOpacity, fx.Opacity, dur) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
    }

    // ---------------------------------------------------------------- a press under the cursor

    /// <summary>
    /// The folded island gives way where it was pressed: it shrinks toward that point, not toward its middle (along
    /// a top or bottom edge; upright on a side it keeps its edge's way). Only from rest, so nothing jumps.
    /// </summary>
    private void LeanPressAt(Point p)
    {
        if (Vertical || Math.Abs(IslandScale.ScaleX - 1) > 0.003 || Math.Abs(IslandScale.ScaleY - 1) > 0.003) return;
        double w = Island.ActualWidth;
        if (w < 1) return;
        IslandScale.CenterX = Math.Clamp(p.X, w * 0.12, w * 0.88) - w * Island.RenderTransformOrigin.X;
        IslandScale.CenterY = 0;
    }

    /// <summary>Every frame: once the press has let go and the island is at rest, it shrinks about its middle again.</summary>
    private void SettleLean()
    {
        if ((IslandScale.CenterX != 0 || IslandScale.CenterY != 0) && _press.IsSettled && _sx.IsSettled && _sy.IsSettled)
            IslandScale.CenterX = IslandScale.CenterY = 0;
    }

    private static readonly System.Windows.Media.Imaging.BitmapSource LightDot =
        Views.Sprites.Dot(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 1);
    private static readonly System.Windows.Media.Imaging.BitmapSource ShadeDot =
        Views.Sprites.Dot(Color.FromArgb(0x30, 0x00, 0x00, 0x00), Color.FromArgb(0x00, 0x00, 0x00, 0x00), 1);

    /// <summary>A soft light blooms under the cursor where the island was touched and fades (every look, not just liquid glass).</summary>
    private void SpawnPressLight(Point p)
    {
        if (Services.Motion.Reduced || RippleLayer.ActualWidth < 1) return;
        double r = Math.Clamp(Math.Min(Island.ActualWidth, Island.ActualHeight) * 0.85, 26, 70);
        var scale = new ScaleTransform(0.45, 0.45);
        var spot = new Image
        {
            Source = _settings.DarkTheme || GlassScene ? LightDot : ShadeDot,
            Width = r * 2, Height = r * 2, IsHitTestVisible = false,
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = scale,
        };
        Canvas.SetLeft(spot, p.X - r);
        Canvas.SetTop(spot, p.Y - r);
        RippleLayer.Children.Add(spot);
        var grow = new DoubleAnimation(0.45, 1.2, TimeSpan.FromMilliseconds(460)) { EasingFunction = ContentEase };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(380)) { BeginTime = TimeSpan.FromMilliseconds(90), EasingFunction = CssEase };
        fade.Completed += (_, _) => RippleLayer.Children.Remove(spot);
        spot.BeginAnimation(OpacityProperty, fade);
    }

#if DEBUG
    /// <summary>
    /// Test (--run polishtest [dir], with --cover): the content's spring, the pages swapping (also quickly, and back
    /// to the one that was leaving), the shadow in the song's colour, the press under the cursor; with a folder, three
    /// pictures of the folded pill drawn by itself (no glass, so nothing of the screen behind it is in them).
    /// </summary>
    private async Task RunPolishTestAsync(string dir)
    {
        Settings.ReadOnly = true;
        Island.IsHitTestVisible = false; _settings.ExpandOnHover = false; NoClickOutside = true; _settings.LiteGraphics = false;
        ApplyThemePreset(BuiltInThemes.First(t => t.Id == "midnight"));
        _settings.Glass = false; ApplyGlass();
        _settings.Reactive = true;
        int fails = 0;
        // the page's own setting: the test turns clicks off for the whole island, and WPF hands that down to every page
        static bool Hit(UIElement x) => x.ReadLocalValue(IsHitTestVisibleProperty) is not false;
        void Check(string what, bool ok) { if (!ok) fails++; Log.Write($"polishtest: {what} -> {(ok ? "ok" : "FAIL")}"); }
        await Task.Delay(2500);

        var ease = IslandEase();
        double peak = Enumerable.Range(1, 199).Max(i => ease.Ease(i / 200.0));
        Check($"the content's spring is the outline's (stiffness {_w.Stiffness:0}, damping {_w.Damping:0.0}): settles in {ease.Duration.TotalMilliseconds:0} ms, peak {peak:0.000}",
              ease.Duration.TotalMilliseconds is > 200 and < 1000 && ease.Ease(0) == 0 && Math.Abs(ease.Ease(1) - 1) < 1e-9 && (!Services.Motion.Calm ? peak > 1.005 : peak < 1.002));

        _demoMedia = _demoMedia! with { IsPlaying = true }; UpdateMediaUi();
        TabHome.IsChecked = true; _pinnedOpen = true; Expand(); await Task.Delay(1300);
        TabWeather.IsChecked = true; await Task.Delay(45);
        Check($"switching: the page left is still there, fading (opacity {HomePage.Opacity:0.00}), not clickable", HomePage.Visibility == Visibility.Visible && HomePage.Opacity < 1 && !Hit(HomePage));
        string Pages() => string.Join(", ", AllPages.Where(x => x.Visibility != Visibility.Collapsed).Select(x => $"{x.Name} {x.Opacity:0.00}{(Hit(x) ? "" : " no-hit")}{(x.IsVisible ? "" : " unseen")}"));
        Check($"switching: the new page comes in over it [{Pages()}], current {CurrentPage.Name}", WeatherPage.Visibility == Visibility.Visible && Hit(WeatherPage));
        await Task.Delay(450);
        bool Alone(FrameworkElement p) => AllPages.Where(x => x != p).All(x => x.Visibility == Visibility.Collapsed) && p.Visibility == Visibility.Visible && p.Opacity > 0.99 && Hit(p);
        Check($"after it: only the new page, whole and clickable; the old one reset [{Pages()}]", Alone(WeatherPage) && HomePage.Opacity == 1 && Hit(HomePage) && HomePage.RenderTransform == Transform.Identity);
        TabTimer.IsChecked = true; await Task.Delay(30); TabWeather.IsChecked = true; await Task.Delay(30); TabCalendar.IsChecked = true; await Task.Delay(500);
        Check($"three switches in 60 ms: only the last page, nothing left half-faded [{Pages()}]", Alone(CalendarPage));
        TabHome.IsChecked = true; await Task.Delay(40); TabCalendar.IsChecked = true; await Task.Delay(500);
        Check("back to the page that was leaving: it stays, whole", Alone(CalendarPage));
        Check($"the island's size is the page's ({_w.Target:0}x{_h.Target:0})", Math.Abs(_h.Target - TargetSize(Mode.Expanded).Height) < 1);

        await Task.Delay(1200);
        var fx = (DropShadowEffect)IslandShadow;
        Check($"music plays: the shadow takes the cover's colour ({fx.Color}, cover {_albumColor})", _albumColor == null || fx.Color != Colors.Black);
        _pinnedOpen = false; SetMode(Mode.Compact); await Task.Delay(1500);
        if (dir.Length > 0) Picture(dir, "1-playing.png");

        LeanPressAt(new Point(Island.ActualWidth * 0.8, Island.ActualHeight / 2));
        SpawnPressLight(new Point(Island.ActualWidth * 0.8, Island.ActualHeight / 2));
        _press.Target = 96; StartRendering();
        await Task.Delay(140);
        var t = Island.TransformToAncestor(Root);
        double left = t.Transform(new Point(0, 0)).X, right = t.Transform(new Point(Island.ActualWidth, 0)).X;
        double box = Island.TranslatePoint(new Point(0, 0), Root).X;
        var plain = Island.RenderTransform.Inverse?.Transform(new Point(0, 0)) ?? new Point();
        Check($"pressed at 80 %: it gives way toward the cursor (left edge {left:0.0}, right edge {right:0.0}, width {Island.ActualWidth:0}, centre {IslandScale.CenterX:0.0})",
              IslandScale.CenterX > 0 && Island.ActualWidth - (right - left) > 1);
        Check("a light under the cursor", RippleLayer.Children.OfType<Image>().Any());
        if (dir.Length > 0) Picture(dir, "2-pressed.png");
        _press.Target = 100; StartRendering();
        await Task.Delay(1500);
        Check($"let go and at rest: it shrinks about its middle again (centre {IslandScale.CenterX:0.0}), the light is gone", IslandScale.CenterX == 0 && !RippleLayer.Children.OfType<Image>().Any());

        _demoMedia = _demoMedia with { IsPlaying = false }; UpdateMediaUi(); await Task.Delay(1400);
        Check($"paused: the shadow is black again ({fx.Color})", fx.Color == Colors.Black);
        if (dir.Length > 0) Picture(dir, "3-paused.png");

        Log.Write($"polishtest: {(fails == 0 ? "all ok" : fails + " FAILED")}");
        Application.Current.Shutdown();
    }

    /// <summary>
    /// Test (--run widgetspagetest [dir], with --cover): the Widgets tab fits on the screen and scrolls; pressing a
    /// slider (in it and in Settings) is the slider's, not a drag of the island. With a folder: a picture of the tab.
    /// </summary>
    private async Task RunWidgetsPageTestAsync(string dir)
    {
        Settings.ReadOnly = true;
        Island.IsHitTestVisible = false; _settings.ExpandOnHover = false; NoClickOutside = true;
        ApplyThemePreset(BuiltInThemes.First(t => t.Id == "midnight"));
        _settings.Glass = false; ApplyGlass();
        int fails = 0;
        void Check(string what, bool ok) { if (!ok) fails++; Log.Write($"widgetspagetest: {what} -> {(ok ? "ok" : "FAIL")}"); }
        await Task.Delay(2500);
        foreach (var id in new[] { "music", "weather", "month" }) AddWidget(id, pop: false);

        TabWidgets.IsChecked = true; _pinnedOpen = true; Expand(); await Task.Delay(1600);
        var scr = System.Windows.Forms.Screen.FromHandle(_hwnd).WorkingArea;
        double k = Dpi;
        var top = Island.PointToScreen(new Point(0, 0));
        var bottom = Island.PointToScreen(new Point(0, Island.ActualHeight));
        Check($"the Widgets tab: the island {Island.ActualWidth:0}x{Island.ActualHeight:0} fits on the screen (top {top.Y:0}, bottom {bottom.Y:0}, work area {scr.Top}-{scr.Bottom})",
              top.Y >= scr.Top - 1 && bottom.Y <= scr.Bottom + 1 && Island.ActualHeight <= 430 + 80);
        Check($"its page is at most as tall as Settings ({WidgetsPage.ActualHeight:0} DIP) and scrolls ({WidgetsPage.ScrollableHeight:0} DIP more)", WidgetsPage.ActualHeight <= 430.5 && WidgetsPage.ScrollableHeight > 0);
        if (dir.Length > 0) Picture(dir, "widgets-tab.png");
        WidgetsPage.ScrollToVerticalOffset(WidgetsPage.ScrollableHeight); await Task.Delay(400);
        Check($"scrolled to the end: its last row (the buttons) is in view (offset {WidgetsPage.VerticalOffset:0})", Math.Abs(WidgetsPage.VerticalOffset - WidgetsPage.ScrollableHeight) < 1 && WidgetsPage.VerticalOffset > 0);
        if (dir.Length > 0) Picture(dir, "widgets-tab-end.png");

        var scrubbers = new List<Views.Scrubber>();
        void Find(DependencyObject d) { if (d is Views.Scrubber s) scrubbers.Add(s); for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Find(VisualTreeHelper.GetChild(d, i)); }
        Find(WidgetsPage);
        Check($"the glass sliders on the Widgets tab ({scrubbers.Count}) are the slider's to drag, not the island's", scrubbers.Count > 0 && scrubbers.All(IsInteractive));
        TabSettings.IsChecked = true; await Task.Delay(900);
        scrubbers.Clear(); Find(SettingsPage);
        Check($"the sliders in Settings ({scrubbers.Count}) too", scrubbers.Count > 0 && scrubbers.All(IsInteractive));
        Check("the island's own surface can still be dragged", !IsInteractive(CompactView) && !IsInteractive(SettingsPage));

        Log.Write($"widgetspagetest: {(fails == 0 ? "all ok" : fails + " FAILED")}");
        Application.Current.Shutdown();
    }

    /// <summary>
    /// Test (--run widgetglasstest [dir], with --cover): a live wallpaper gets Windows' live blur (not its still
    /// preview), and glass-theme widgets take the island's tint. With a folder: the music, weather and month widgets
    /// over a made-up colourful wallpaper, blurred as Windows would (its own blur can't be drawn into a picture).
    /// </summary>
    private async Task RunWidgetGlassTestAsync(string dir)
    {
        Settings.ReadOnly = true;
        int fails = 0;
        void Check(string what, bool ok) { if (!ok) fails++; Log.Write($"widgetglasstest: {what} -> {(ok ? "ok" : "FAIL")}"); }
        Check("a desktop picture (Windows' wallpaper or a live one's own frame): picture glass, rounded", ChooseWidgetGlass(true) == Views.GlassKind.Image);
        Check("no picture at all: Windows' live blur", ChooseWidgetGlass(false) == Views.GlassKind.Live);
        await Task.Delay(2000);
        // the live wallpaper's own frame (only numbers are looked at: nothing of the desktop is kept or saved)
        if (WallpaperService.DetectLiveWallpaper())
        {
            _wallpaper.BlurPx = _settings.GlassBlur;
            _wallpaper.Rebuild();   // test runs don't start the desktop's picture by themselves
            Check($"a live wallpaper: the glass takes its own frame ({_wallpaper.FromLiveFrame}), not its preview ({_wallpaper.FromLivePreview})", _wallpaper.FromLiveFrame && !_wallpaper.FromLivePreview);
            var bounds = _wallpaper.Monitors.Select(m => m.BoundsPx).ToList();
            var times = new List<long>(); double mean = 0; bool ok = true;
            for (int i = 0; i < 3; i++)
            {
                var (got, ms, mn) = await Task.Run(() => WallpaperService.TestLiveFrame(bounds, _settings.GlassBlur));
                ok &= got; times.Add(ms); mean = mn;
            }
            Check($"taken again in the background: {string.Join(", ", times)} ms, not black (mean {mean:0})", ok && mean > 2 && times.Max() < 400);
            Check($"the window it comes from holds the wallpaper only (no icons, no programs): {Native.ClassName(Native.WallpaperWindow())}", Native.WallpaperWindow() != IntPtr.Zero && Native.ClassName(Native.WallpaperWindow()) == "WorkerW");
        }
        else Log.Write("widgetglasstest: no live wallpaper here: its frame not tested");
        _settings.WidgetTheme = "liquid"; _settings.WidgetThemeOf.Clear(); _settings.GlassTint = 50;
        _forceGlass = Views.GlassKind.Live;
        ApplyGlass();
        foreach (var id in new[] { "music", "weather", "month" }) AddWidget(id, pop: false);
        await Task.Delay(2500);
        var bg = (TryFindResource("IslandBg") as SolidColorBrush)?.Color ?? Colors.Black;
        Check($"the widgets' tint is the island's: {Views.WidgetCard.IslandTint} (island {bg}, glass {_settings.GlassTint} %)",
              Views.WidgetCard.IslandTint.R == bg.R && Views.WidgetCard.IslandTint.G == bg.G && Views.WidgetCard.IslandTint.B == bg.B && Math.Abs(Views.WidgetCard.IslandTint.A - 128) <= 1);
        Check($"glass theme on live glass: tinted like the island ({_widgets.Count} widgets)", _widgets.Values.All(w => w.Kind == Views.GlassKind.Live && Views.WidgetCard.Glassy(w.Card.Theme)));
        Check("a colour theme keeps its own colour (no island tint over it)", !Views.WidgetCard.Glassy(Views.WidgetThemes.Get("ocean")));

        if (dir.Length > 0)
        {
            System.IO.Directory.CreateDirectory(dir);
            var wall = new Grid { Width = 900, Height = 700 };
            wall.Children.Add(new System.Windows.Shapes.Rectangle { Fill = new LinearGradientBrush(Color.FromRgb(0x1B, 0x26, 0x5C), Color.FromRgb(0x6A, 0x1B, 0x5C), 35) });
            foreach (var (x, y, d, c) in new[] { (120.0, 90.0, 380.0, Color.FromRgb(0xFF, 0x7A, 0x45)), (560, 330, 420, Color.FromRgb(0x2E, 0xC4, 0xD8)), (250, 420, 300, Color.FromRgb(0xF2, 0x4B, 0x9B)), (640, 40, 240, Color.FromRgb(0xFF, 0xD2, 0x4A)) })
                wall.Children.Add(new System.Windows.Shapes.Ellipse { Width = d, Height = d, Fill = new RadialGradientBrush(c, Color.FromArgb(0, c.R, c.G, c.B)), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(x - d / 2 + 100, y - d / 2 + 60, 0, 0) });
            wall.Measure(new Size(900, 700)); wall.Arrange(new Rect(0, 0, 900, 700));
            var wallBmp = new System.Windows.Media.Imaging.RenderTargetBitmap(900, 700, 96, 96, PixelFormats.Pbgra32); wallBmp.Render(wall); wallBmp.Freeze();
            int spot = 0;
            foreach (var (id, w) in _widgets)
            {
                var el = (FrameworkElement)w.Content;
                double cw = el.ActualWidth, ch = el.ActualHeight, pad = 30;
                var at = new Point(60 + spot * 150 % 500, 60 + spot * 110 % 400); spot++;
                var g = new Grid { Width = cw + pad * 2, Height = ch + pad * 2, ClipToBounds = true };
                g.Children.Add(new Image { Source = wallBmp, Stretch = Stretch.None, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(-at.X + pad, -at.Y + pad, 0, 0) });
                var glass = new Grid { Width = cw, Height = ch, Margin = new Thickness(pad) };
                glass.Children.Add(new Image { Source = wallBmp, Stretch = Stretch.None, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(-at.X, -at.Y, 0, 0), Effect = new BlurEffect { Radius = 40 } });
                glass.Clip = new RectangleGeometry(new Rect(0, 0, cw, ch), Views.WidgetCard.Radius, Views.WidgetCard.Radius);
                glass.Children.Add(new System.Windows.Shapes.Rectangle { Fill = new VisualBrush(el) { Stretch = Stretch.None } });
                g.Children.Add(glass);
                g.Measure(new Size(g.Width, g.Height)); g.Arrange(new Rect(0, 0, g.Width, g.Height)); g.UpdateLayout();
                var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(g.Width * 2), (int)(g.Height * 2), 192, 192, PixelFormats.Pbgra32);
                rtb.Render(g);
                CaptureService.SavePng(rtb, System.IO.Path.Combine(dir, "widget-" + id + ".png"));
            }
        }
        Log.Write($"widgetglasstest: {(fails == 0 ? "all ok" : fails + " FAILED")}");
        Application.Current.Shutdown();
    }

    /// <summary>The folded pill and its shadow, drawn by itself over a plain dark backdrop (nothing of the screen).</summary>
    private void Picture(string dir, string name)
    {
        System.IO.Directory.CreateDirectory(dir);
        double k = Dpi;
        var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(Root.ActualWidth * k), (int)(Root.ActualHeight * k), 96 * k, 96 * k, PixelFormats.Pbgra32);
        rtb.Render(Root);
        var p = Island.TranslatePoint(new Point(0, 0), Root);
        var crop = new Rect(p.X - 50, Math.Max(0, p.Y - 20), Island.ActualWidth + 100, Island.ActualHeight + 70);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x5A, 0x63, 0x70)), null, new Rect(0, 0, crop.Width, crop.Height));
            dc.DrawImage(rtb, new Rect(-crop.X, -crop.Y, Root.ActualWidth, Root.ActualHeight));
        }
        var outBmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(crop.Width * k * 2), (int)(crop.Height * k * 2), 192 * k, 192 * k, PixelFormats.Pbgra32);
        outBmp.Render(dv);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(outBmp));
        using var f = System.IO.File.Create(System.IO.Path.Combine(dir, name));
        enc.Save(f);
    }
#endif
}
