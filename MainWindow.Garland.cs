using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// The New Year garland around the folded pill (Settings > Appearance > New Year), shown only while the pill is
/// folded and can be seen (not open, in a game or anything full screen). WPF draws it once; its lights twinkle in
/// Windows' composition over the island's window, on the graphics card, so the island is not drawn again for it
/// (where composition can't be had, WPF twinkles them ten times a second as before). Light graphics: steady.
/// </summary>
public partial class MainWindow
{
    // below input: a click or a key is never kept waiting for the lights
    private readonly DispatcherTimer _garlandTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
    private DateTime _garlandLast;
    private bool _garlandShown;

    private void ApplyGarland()
    {
        var kind = Array.IndexOf(Views.GarlandView.Kinds, GarlandKind) >= 0 ? GarlandKind : "";
        Garland.Kind = kind;
        Garland.Docked = TopNotch;
        Garland.NoStrands = _edge == Edge.Bottom;   // in a taskbar along the bottom (or at the bottom edge) they would hang off the screen
        Garland.Still = Lite;
        Garland.GlowElsewhere = kind.Length > 0 && GlowLayer() != null;
        // standing still, it is kept as a ready picture: the island is drawn again for its music and its waves many
        // times a second, and the garland's hundreds of little lines were drawn again with it each time
        Garland.CacheMode = Garland.GlowElsewhere || Lite ? new BitmapCache { RenderAtScale = Dpi, SnapsToDevicePixels = true } : null;
        HideGlows();
        Garland.BeginAnimation(OpacityProperty, null);
        Garland.Visibility = Visibility.Collapsed;   // shown by GarlandTick when the folded pill can be seen
        if (Math.Abs(Island.Margin.Top - IslandTopMargin) > 0.1) ApplyDock(animate: false);   // room above for its upper lights
        if (_garlandTimer.Tag == null)
        {
            _garlandTimer.Tag = true;
            _garlandTimer.Tick += (_, _) => Measure("garland", GarlandTick);
        }
        _garlandShown = false;
        Garland.Opacity = 0;
        _garlandLast = DateTime.UtcNow;
        if (kind.Length > 0) _garlandTimer.Start(); else _garlandTimer.Stop();
        GarlandTick();
    }

    private void GarlandTick()
    {
        if (Garland.Kind.Length == 0) { _garlandTimer.Stop(); return; }
        var now = DateTime.UtcNow;
        double dt = Math.Min((now - _garlandLast).TotalSeconds, 0.2);
        _garlandLast = now;
        bool show = _mode is Mode.Compact or Mode.Toast && !_hidden && !_fullscreenHidden && !_gameMode && IsVisible;
        // away at once as the island opens: it used to wait for the island to stop moving, stretched round the whole
        // open island (built again for every size on the way) and only then went
        if (!show && _garlandShown)
        {
            _garlandShown = false;
            HideGlows();
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(90));
            fade.Completed += (_, _) => { if (!_garlandShown) Garland.Visibility = Visibility.Collapsed; };   // not drawn while it can't be seen
            Garland.BeginAnimation(OpacityProperty, fade);
        }
        if (Morphing) return;   // frames go to the island while it moves; back (and twinkling) once it has folded
        if (show && !_garlandShown)
        {
            _garlandShown = true;
            Garland.Visibility = Visibility.Visible;
            Garland.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(450)) { BeginTime = TimeSpan.FromMilliseconds(150) });
            _glowsFadeIn = true;
        }
        if (!show) return;
        if (Garland.GlowElsewhere) { ShowGlows(); return; }   // nothing to draw here: the lights twinkle on the card
        Garland.Still = Lite;
        if (Lite) { _garlandTimer.Interval = TimeSpan.FromMilliseconds(500); Garland.InvalidateVisual(); return; }
        _garlandTimer.Interval = TimeSpan.FromMilliseconds(100);   // a slow twinkle: ten pictures a second are plenty
        if (Garland.Kind.Length > 0) Garland.Step(dt);
    }

    // ---------------------------------------------------------------- the lights' glow in Windows' composition

    private Windows.UI.Composition.Desktop.DesktopWindowTarget? _overIsland;
    private Windows.UI.Composition.ContainerVisual? _overRoot, _glowLayer, _flakeLayer;
    private bool _overFailed, _glowsFadeIn;
    private double _glowsK;
    private int _glowsBuilt = -1;
    private Matrix _glowsAt;
    private string _glowsKind = "";
    private bool _glowsStill;
    private int _glowRebuilds;
    private readonly Dictionary<Color, Windows.UI.Composition.CompositionBrush> _glowBrushes = [];

    /// <summary>Windows' composition over the island's window (the garland's glows, the falling flakes), made once; null where it can't be had.</summary>
    private Windows.UI.Composition.ContainerVisual? OverIsland()
    {
        if (_overRoot != null || _overFailed) return _overRoot;
        if (_hwnd == IntPtr.Zero || Composition.Compositor is not { } c || Composition.TargetFor(_hwnd, topmost: true) is not { } target)
        {
            _overFailed = _hwnd != IntPtr.Zero;
            return null;
        }
        _overIsland = target;
        _overRoot = c.CreateContainerVisual();
        target.Root = _overRoot;
        return _overRoot;
    }

    private Windows.UI.Composition.ContainerVisual? Layer(ref Windows.UI.Composition.ContainerVisual? layer)
    {
        if (layer != null) return layer;
        if (OverIsland() is not { } root || Composition.Compositor is not { } c) return null;
        layer = c.CreateContainerVisual();
        layer.IsVisible = false;
        root.Children.InsertAtTop(layer);
        return layer;
    }

    private Windows.UI.Composition.ContainerVisual? GlowLayer() => Layer(ref _glowLayer);

    private void HideGlows()
    {
        if (_glowLayer != null) _glowLayer.IsVisible = false;
    }

    /// <summary>
    /// The glows where the lights are now: made again when the garland was built anew, moved when the pill moved in
    /// its window, each twinkling by itself (an animation DWM runs: nothing here is done per frame).
    /// </summary>
    private void ShowGlows()
    {
        if (GlowLayer() is not { } layer || Composition.Compositor is not { } c) return;
        Matrix m;
        try { m = Garland.TransformToAncestor(this) is Transform t ? t.Value : Matrix.Identity; }
        catch (InvalidOperationException) { return; }
        double k = Dpi;
        bool still = Lite;
        if (Garland.Builds != _glowsBuilt || Garland.Kind != _glowsKind || m != _glowsAt || still != _glowsStill || k != _glowsK)
        {
            _glowsBuilt = Garland.Builds; _glowsKind = Garland.Kind; _glowsAt = m; _glowsStill = still; _glowsK = k;
            _glowRebuilds++;
            foreach (var old in layer.Children.ToList()) { layer.Children.Remove(old); old.Dispose(); }
            var linear = c.CreateLinearEasingFunction();
            foreach (var g in Garland.Glows)
            {
                var at = m.Transform(g.At);
                double r = g.Radius * Math.Sqrt(Math.Abs(m.Determinant));
                var v = c.CreateSpriteVisual();
                v.Brush = GlowBrush(c, g.Color);
                v.Size = new System.Numerics.Vector2((float)(r * 2 * k));
                v.Offset = new System.Numerics.Vector3((float)((at.X - r) * k), (float)((at.Y - r) * k), 0);
                if (still) v.Opacity = (float)Math.Clamp(g.Base + g.Amp * 0.75, 0, 1);
                else
                {
                    // one turn of its sine, round and round
                    var twinkle = c.CreateScalarKeyFrameAnimation();
                    const int steps = 12;
                    for (int i = 0; i <= steps; i++)
                    {
                        float f = i / (float)steps;
                        twinkle.InsertKeyFrame(f, (float)Math.Clamp(g.Base + g.Amp * Math.Sin(g.Phase + f * Math.Tau), 0, 1), linear);
                    }
                    twinkle.Duration = TimeSpan.FromSeconds(Math.Tau / Math.Max(0.2, g.Speed));
                    twinkle.IterationBehavior = Windows.UI.Composition.AnimationIterationBehavior.Forever;
                    v.StartAnimation("Opacity", twinkle);
                }
                layer.Children.InsertAtTop(v);
            }
        }
        if (!layer.IsVisible)
        {
            layer.IsVisible = true;
            if (_glowsFadeIn)
            {
                // in with the garland drawn by WPF (450 ms after 150 ms)
                var fade = c.CreateScalarKeyFrameAnimation();
                fade.InsertKeyFrame(0, 0);
                fade.InsertKeyFrame(1, 1);
                fade.Duration = TimeSpan.FromMilliseconds(450);
                fade.DelayTime = TimeSpan.FromMilliseconds(150);
                fade.DelayBehavior = Windows.UI.Composition.AnimationDelayBehavior.SetInitialValueBeforeDelay;
                layer.StartAnimation("Opacity", fade);
            }
        }
        _glowsFadeIn = false;
    }

    /// <summary>A glow of this colour: strong in the middle, a soft skirt to nothing at the rim (as the garland drew it).</summary>
    private Windows.UI.Composition.CompositionBrush GlowBrush(Windows.UI.Composition.Compositor c, Color color)
    {
        if (_glowBrushes.TryGetValue(color, out var b)) return b;
        var g = c.CreateRadialGradientBrush();
        g.ColorStops.Add(c.CreateColorGradientStop(0, Windows.UI.Color.FromArgb(0xB0, color.R, color.G, color.B)));
        g.ColorStops.Add(c.CreateColorGradientStop(0.45f, Windows.UI.Color.FromArgb(0x40, color.R, color.G, color.B)));
        g.ColorStops.Add(c.CreateColorGradientStop(1, Windows.UI.Color.FromArgb(0, color.R, color.G, color.B)));
        _glowBrushes[color] = g;
        return g;
    }

    // ---------------------------------------------------------------- the island's own falling flakes in Windows' composition

    private readonly List<Windows.UI.Composition.SpriteVisual> _flakeDots = [];
    private Windows.UI.Composition.CompositionBrush? _flakeBrush;

    /// <summary>
    /// The flakes falling onto the island (and off it) drawn where SnowLayer says they are, each tick of the snow:
    /// moving a handful of dots on the card instead of drawing the island's window again. False where composition
    /// can't be had: SnowLayer draws them itself then.
    /// </summary>
    private bool ShowIslandFlakes(bool seen)
    {
        if (Layer(ref _flakeLayer) is not { } layer || Composition.Compositor is not { } c) return false;
        if (!seen || SnowLayer.Visibility != Visibility.Visible) { if (layer.IsVisible) layer.IsVisible = false; return true; }
        // nothing falling, nothing shown: the card is left alone (every tick it was told again to hide what was hidden)
        if (_flakeDotsShown == 0 && !SnowLayer.FallingDots.Any()) return true;
        Matrix m;
        try { m = SnowLayer.TransformToAncestor(this) is Transform t ? t.Value : Matrix.Identity; }
        catch (InvalidOperationException) { layer.IsVisible = false; return true; }
        if (_flakeBrush == null)
        {
            var g = c.CreateRadialGradientBrush();   // as the flakes SnowLayer draws: white in the middle, nothing at the rim
            g.ColorStops.Add(c.CreateColorGradientStop(0, Windows.UI.Color.FromArgb(0xF0, 0xFF, 0xFF, 0xFF)));
            g.ColorStops.Add(c.CreateColorGradientStop(1, Windows.UI.Color.FromArgb(0, 0xF0, 0xF6, 0xFF)));
            _flakeBrush = g;
        }
        double k = Dpi, scale = Math.Sqrt(Math.Abs(m.Determinant));
        int n = 0;
        foreach (var (at, radius, alpha) in SnowLayer.FallingDots)
        {
            if (n == _flakeDots.Count)
            {
                var v = c.CreateSpriteVisual();
                v.Brush = _flakeBrush;
                layer.Children.InsertAtTop(v);
                _flakeDots.Add(v);
            }
            var dot = _flakeDots[n++];
            var p = m.Transform(at);
            double r = radius * scale;
            dot.Size = new System.Numerics.Vector2((float)(r * 2 * k));
            dot.Offset = new System.Numerics.Vector3((float)((p.X - r) * k), (float)((p.Y - r) * k), 0);
            dot.Opacity = (float)alpha;
            dot.IsVisible = true;
        }
        for (int i = n; i < _flakeDotsShown; i++) _flakeDots[i].IsVisible = false;
        _flakeDotsShown = n;
        if (!layer.IsVisible) layer.IsVisible = true;
        return true;
    }

    private int _flakeDotsShown;

    /// <summary>The flakes on the card away at once (only if they were ever made: no composition is set up for this).</summary>
    private void HideIslandFlakes()
    {
        if (_flakeLayer != null) _flakeLayer.IsVisible = false;
        for (int i = 0; i < _flakeDotsShown; i++) _flakeDots[i].IsVisible = false;
        _flakeDotsShown = 0;
    }
}
