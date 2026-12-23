using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// The island's moments: it comes out of a point, a second live activity is pulled out of it as a bubble of the same
/// glass (and drawn back in), a notification falls on it as a drop and pours in, it leans towards the cursor, and it
/// shakes at a refusal. All on springs (MotionSpec) stepped by the island's own frame loop: nothing runs at rest.
/// </summary>
public partial class MainWindow
{
    // ---------------------------------------------------------------- coming out of a point

    /// <summary>
    /// The folded pill appears: out of a point where it stands (wider first, then taller, stretched tall and wobbling
    /// round), or, flush with an edge, out of that edge.
    /// </summary>
    private void Emerge()
    {
        if (_hidden || _mode != Mode.Compact || !IsLoaded) return;
        Island.BeginAnimation(OpacityProperty, null);
        if (Services.Motion.Reduced || Lite) { Island.Opacity = 0; Fade(Island, 1, 160, 0); return; }
        if (Attached || _inBar)
        {
            // flush with an edge (or in the taskbar): it comes back out of that edge, the way it went into it
            _y.Snap(-AwayDistance(30));
            _y.Target = 0;
            _sx.Snap(Liquid ? (Vertical ? 1.2 : 0.85) : 1);
            _sy.Snap(Liquid ? (Vertical ? 0.85 : 1.2) : 1);
            _sx.Target = _sy.Target = 1;
            Kick(5);
            StartRendering();
            Island.Opacity = 0;
            Fade(Island, 1, 220, 0);
            return;
        }
        var size = TargetSize(Mode.Compact);
        Island.Opacity = 1;
        _w.Snap(MotionSpec.EmergeDot);
        _h.Snap(MotionSpec.EmergeDot);
        _hShrinking = false;
        _w.Use(OutlineSpring(MotionSpec.EmergeWidth));
        _h.Use(OutlineSpring(MotionSpec.EmergeHeight));
        _w.To(size.Width);
        _h.To(size.Height, MotionSpec.EmergeDelay);
        if (!Services.Motion.Calm)
        {
            _sx.Snap(1 - MotionSpec.EmergeStretch * 0.7);
            _sy.Snap(1 + MotionSpec.EmergeStretch);
        }
        _sx.Target = _sy.Target = 1;
        // the pill's content waits for the outline, then comes into focus (MorphIn starts it from nothing)
        StopContent(CompactView, 0);
        var st = MorphScale(CompactView);
        st.ScaleX = st.ScaleY = MotionSpec.ContentScale;
        MorphIn(CompactView);
        StartRendering();
    }

    // ---------------------------------------------------------------- the second bubble

    private readonly Spring _split = new(0, MotionSpec.SplitOut, MotionSpec.Fraction);
    private string? _splitId;
    private bool _splitTorn;
    private Canvas? _splitLayer;
    private Button? _splitFace;
    private Path? _splitRing;
    private Ellipse? _splitTrack;
    private TextBlock? _splitIcon;
    private Border? _splitArt;
    private ImageBrush? _splitCover;   // the cover the bubble shows (null: the empty place)
    private bool _splitCoverKnown;
    // the bubble as drawn this frame (island coordinates; radius 0: none), for the glass under it
    private (Point C, double R) _bubbleNow, _dropNow;

    /// <summary>Folded and lying along the top, with room on the right: two activities can stand apart.</summary>
    private bool SplitPossible => _mode == Mode.Compact && !Vertical && !_inBar && !_hidden && !_editMode && !_atelier && IsLoaded;

    /// <summary>
    /// From UpdateLive: the second activity (null: none) gets a bubble of its own beside the pill, pulled out of the
    /// pill's end; with none, or no room, the bubble is drawn back in.
    /// </summary>
    private void UpdateSplit(string? id, string? icon, double ring, Brush brush)
    {
        bool want = id != null && SplitPossible && SplitRoom();
        if (want)
        {
            EnsureSplitFace();
            _splitId = id;
            bool music = id == "music";
            _splitArt!.Visibility = music ? Visibility.Visible : Visibility.Collapsed;
            if (music && (!_splitCoverKnown || !ReferenceEquals(_splitCover, _coverBrush)))
            {
                // a new song's cover fades in over the old one in the bubble (it doesn't turn: the bubble is round)
                bool fade = _coverBrush != null && _splitCover != null && _split.Value > 0.5 && !Services.Motion.Reduced && !Lite;
                if (fade) CrossfadeCover(_splitArt, _coverBrush!);
                else if (_coverBrush != null) _splitArt.Background = _coverBrush;
                else _splitArt.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "ChipBg");
                _splitCover = _coverBrush;
                _splitCoverKnown = true;
            }
            _splitIcon!.Text = icon ?? "";
            _splitIcon.Visibility = _splitTrack!.Visibility = music ? Visibility.Collapsed : Visibility.Visible;
            _splitRing!.Stroke = brush;
            double d = Math.Max(20, Island.ActualHeight > 0 ? Math.Min(Island.ActualHeight, CompactHeight) : CompactHeight);
            _splitRing.Data = !music && ring > 0 ? RingGeometry(d - 8, 2.5, ring) : null;
        }
        SplitTo(want);
    }

    private void SplitTo(bool apart)
    {
        double goal = apart ? 1 : 0;
        if (_split.Target == goal) return;
        _split.Use(OutlineSpring(apart ? MotionSpec.SplitOut : MotionSpec.SplitIn));
        if (Services.Motion.Reduced) _split.Snap(goal);
        else _split.To(goal, apart && _split.Value < 0.05 ? MotionSpec.SplitDelay : 0);   // out once the pill has settled a little
        if (apart) _splitTorn = false;
        StartRendering();
    }

    /// <summary>Is there room on the screen for the bubble to the right of the pill.</summary>
    private bool SplitRoom()
    {
        if (PresentationSource.FromVisual(Island) == null) return false;
        double h = Island.ActualHeight, reach = (Island.ActualWidth + MotionSpec.SplitGap + h) * UiScale;
        var right = Island.PointToScreen(new Point(Island.ActualWidth + MotionSpec.SplitGap + h + 4, 0));
        var screen = System.Windows.Forms.Screen.FromHandle(_hwnd).WorkingArea;
        return right.X <= screen.Right && Island.TranslatePoint(new Point(0, 0), Root).X + reach + 4 <= Root.ActualWidth;
    }

    /// <summary>The bubble's room beside the pill (the Discord and Caps Lock islands go after it).</summary>
    private double SplitTaken => _split.Target > 0 ? (MotionSpec.SplitGap + CompactHeight) * UiScale : 0;

    private void EnsureSplitFace()
    {
        if (_splitFace != null) return;
        _splitLayer = new Canvas();
        ((Panel)Island.Child).Children.Add(_splitLayer);
        _splitTrack = new Ellipse { StrokeThickness = 2.5, Margin = new Thickness(4) };
        _splitTrack.SetResourceReference(Shape.StrokeProperty, "TrackBg");
        _splitRing = new Path { StrokeThickness = 2.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Margin = new Thickness(4) };
        _splitIcon = new TextBlock { FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _splitIcon.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
        _splitArt = new Border { Margin = new Thickness(5) };
        var face = new Grid { Children = { _splitArt, _splitTrack, _splitRing, _splitIcon } };
        // a plain face: no button chrome, only what is drawn (a Button so that a press is its own, not the island's)
        var template = new ControlTemplate(typeof(Button));
        var host = new FrameworkElementFactory(typeof(Border));
        host.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        host.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        template.VisualTree = host;
        _splitFace = new Button { Template = template, Content = face, Cursor = System.Windows.Input.Cursors.Hand, Focusable = false,
                                  RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(), Opacity = 0 };
        _splitFace.Click += (_, _) => SplitClicked();
        _splitLayer.Children.Add(_splitFace);
    }

    /// <summary>A click on the bubble: its activity goes into the pill, and the pill's into the bubble.</summary>
    private void SplitClicked()
    {
        if (_splitId == null) return;
        _liveChoice = _splitId;
        if (!Services.Motion.Calm) _split.Velocity -= MotionSpec.SplitPoke;   // poked: it dips towards the pill and springs back
        Kick(MotionSpec.SplitPokeKick);
        StartRendering();
        UpdateLive();
    }

    /// <summary>
    /// Where the bubble is this frame (island coordinates): it travels from inside the pill's end to a gap beyond it,
    /// growing as it comes out. False when there is none to draw.
    /// </summary>
    private bool SplitCircles(double w, double h, out Point c1, out double r1, out Point c2, out double r2)
    {
        double p = Math.Max(0, _split.Value);
        r1 = Math.Min(h, w) / 2;
        c1 = new Point(w - r1, h / 2);
        r2 = h / 2 * (0.4 + 0.6 * p);
        double from = w - r2, to = w + MotionSpec.SplitGap + h / 2;
        c2 = new Point(from + (to - from) * p, h / 2);
        return p > 0.02 && !Vertical && (c2 - c1).Length > r1 - r2 + 0.5;
    }

    /// <summary>The face of the bubble follows the drawn one: it comes into sight once the bubble is mostly out.</summary>
    private void PlaceSplitFace(double w, double h)
    {
        if (_splitFace == null) return;
        bool shown = SplitCircles(w, h, out _, out _, out var c, out var r);
        double o = shown ? Math.Clamp((_split.Value - 0.6) / 0.3, 0, 1) : 0;
        _splitFace.Visibility = o > 0.01 ? Visibility.Visible : Visibility.Collapsed;
        if (o <= 0.01) return;
        double d = h;
        _splitFace.Width = _splitFace.Height = d;
        if (_splitArt != null) _splitArt.CornerRadius = new CornerRadius((d - 10) / 2);
        Canvas.SetLeft(_splitFace, c.X - d / 2);
        Canvas.SetTop(_splitFace, c.Y - d / 2);
        _splitFace.Opacity = o;
        var s = (ScaleTransform)_splitFace.RenderTransform;
        s.ScaleX = s.ScaleY = r / (h / 2) * (0.9 + 0.1 * o);
    }

    // ---------------------------------------------------------------- a notification's drop

    private bool _dropFalling;
    private double _dropY, _dropV, _dropAge;

    /// <summary>
    /// A notification arrives: a drop forms above the island, falls with its top reaching up for it, pours in, and the
    /// island gives under it. Where there is no room above it (attached to an edge, on a side) it only gives.
    /// </summary>
    private void DropIn()
    {
        if (Services.Motion.Reduced || Lite) return;
        // "Сдержанно": no falling drop, the island only gives a little
        if (Services.Motion.Calm || Vertical || Attached || _inBar || IslandTopMargin < 6) { Sag(); return; }
        _dropFalling = true;
        _dropAge = 0;
        _dropY = -IslandTopMargin - MotionSpec.DropRadius * 0.4;
        _dropV = 0;
        StartRendering();
    }

    /// <summary>The island gives under a blow from above and wobbles back.</summary>
    private void Sag()
    {
        if (Services.Motion.Reduced) return;
        bool calm = Services.Motion.Calm;
        _y.Velocity += MotionSpec.DropSag * (calm ? 0.5 : 1);
        if (!calm)
        {
            _sy.Velocity -= MotionSpec.DropSquash;
            _sx.Velocity += MotionSpec.DropSquash * 0.6;
        }
        Kick(MotionSpec.DropKick);
        StartRendering();
    }


    private bool StepDrop(double dt)
    {
        if (!_dropFalling) return false;
        _dropAge += Math.Min(dt, MotionSpec.MaxStep);
        if (_dropAge > MotionSpec.DropForms)
        {
            _dropV += MotionSpec.DropGravity * Math.Min(dt, MotionSpec.MaxStep);
            _dropY += _dropV * Math.Min(dt, MotionSpec.MaxStep);
        }
        double h = Island.Height;
        if (double.IsNaN(h) || _dropY >= Math.Min(h, Island.Width) / 2 * 0.35 || _mode is not (Mode.Compact or Mode.Toast) || Vertical)
        {
            _dropFalling = false;   // poured in
            Sag();
        }
        return true;
    }

    /// <summary>The drop this frame: it grows while it gathers.</summary>
    private bool DropCircle(double w, out Point c, out double r)
    {
        r = MotionSpec.DropRadius * Math.Sqrt(Math.Clamp(_dropAge / MotionSpec.DropForms, 0.15, 1));
        c = new Point(w / 2, _dropY);
        return _dropFalling;
    }

    // ---------------------------------------------------------------- one body

    /// <summary>
    /// The outline with the bubble and the drop as parts of it: tied to the island by a liquid neck while they are
    /// close, the whole one outline (so the rim, the shadow and the glass go round it as one).
    /// </summary>
    private Geometry WithMoments(Geometry g, double w, double h)
    {
        _bubbleNow = _dropNow = default;
        if (Vertical) return g;
#if DEBUG
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var all = JoinMoments(g, w, h);
        if (_bubbleNow.R > 0 || _dropNow.R > 0)
        {
            double ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            _momentsMs += ms; _momentsCalls++; _momentsMax = Math.Max(_momentsMax, ms);
        }
        return all;
#else
        return JoinMoments(g, w, h);
#endif
    }

    private Geometry JoinMoments(Geometry g, double w, double h)
    {
        Geometry all = g;
        // each piece (a circle and its neck) joined to the body by a true union: a group of them would leave the part
        // where the neck crosses the circle empty (their outlines turn opposite ways) and draw a seam there
        void Add(Point c, double r, Geometry? neck, bool touching)
        {
            Geometry piece = new EllipseGeometry(c, r, r);
            if (neck != null) piece = Geometry.Combine(piece, neck, GeometryCombineMode.Union, null);
            all = touching || neck != null ? Geometry.Combine(all, piece, GeometryCombineMode.Union, null)
                                           : new GeometryGroup { FillRule = FillRule.Nonzero, Children = { all, piece } };
        }
        if (SplitCircles(w, h, out var c1, out var r1, out var c2, out var r2))
        {
            _bubbleNow = (c2, r2);
            var neck = Views.Goo.Neck(c1, r1, c2, r2, r1 + h / 2 + MotionSpec.SplitGap * MotionSpec.SplitTear);
            double d = (c2 - c1).Length;
            Add(c2, r2, neck, d < r1 + r2);
            // on the way out the neck snaps just short of the bubble's place: the pill feels it let go
            if (_split.Target > 0 && neck == null && d > r1 + r2 && !_splitTorn) { _splitTorn = true; Kick(MotionSpec.SplitTearKick); }
        }
        if (DropCircle(w, out var dc, out var dr))
        {
            _dropNow = (dc, dr);
            double ir = Math.Min(h, w) / 2;
            Add(dc, dr, Views.Goo.Neck(new Point(w / 2, ir), ir, dc, dr), dc.Y + dr > 0);
        }
        if (ReferenceEquals(all, g)) return g;
        all.Freeze();
        return all;
    }

#if DEBUG
    private double _momentsMs, _momentsMax;
    private int _momentsCalls;
#endif

    // ---------------------------------------------------------------- the cursor, a press, a refusal

    private readonly Spring _hover = new(0, MotionSpec.Hover, MotionSpec.Fraction);
    // the magnet's lean (DIP), apart from the pull towards a cursor beside it: it holds still under a resting cursor
    private readonly Spring _magX = new(0, MotionSpec.Hover), _magY = new(0, MotionSpec.Hover);
    private readonly Spring _shake = new(0, MotionSpec.Shake);

    /// <summary>Something was refused or failed: a short shake sideways, as a head shakes "no".</summary>
    private void Shake()
    {
        if (Services.Motion.Reduced || _hidden) return;
        _shake.Velocity += MotionSpec.ShakeKick * (Services.Motion.Calm ? 0.5 : 1);   // "Сдержанно": one nudge aside and back
        StartRendering();
    }

    /// <summary>Every frame, before the outline is drawn. True while any of them still moves.</summary>
    private bool StepMoments(double dt)
    {
        bool over = Island.IsMouseOver;
#if DEBUG
        over = _testHover ?? over;
#endif
        _hover.Target = _mode == Mode.Compact && !_dragging && !_hidden && !_editMode && over && !Services.Motion.Reduced ? 1 : 0;
        _hover.Step(dt);
        if (_mode != Mode.Compact || _dragging || _hidden) _magX.Target = _magY.Target = 0;
        _magX.Step(dt); _magY.Step(dt);
        _shake.Step(dt);
        if (_split.Target > 0 && !SplitPossible) SplitTo(false);
        _split.Step(dt);
        bool drop = StepDrop(dt);
        double w = Island.Width, h = Island.Height;
        if (!double.IsNaN(w) && !double.IsNaN(h)) PlaceSplitFace(w, h);
        return drop || !_hover.IsSettled || !_shake.IsSettled || !_split.IsSettled || !_magX.IsSettled || !_magY.IsSettled;
    }
}
