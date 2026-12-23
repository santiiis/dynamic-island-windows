using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace DynamicIsland.Views;

/// <summary>
/// The tree widget's picture: a fir with twinkling lights, an ornament for every gift opened so far (31 places,
/// filled in order), a star on top once the 31st is opened, and the gifts still waiting stacked under it.
/// Clicking a gift opens it: the lid pops, sparks fly, and a new ornament drops onto the tree. Frames only
/// while it is on screen and something moves (the lights twinkle at ~8 frames a second).
/// </summary>
public sealed class ChristmasTreeView : FrameworkElement
{
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(120) };
    private double _t, _open = -1, _drop = -1;
    private DateTime _last;
    private readonly List<(Point P, Vector V, Color C, double Age)> _sparks = [];

    /// <summary>How many ornaments hang on the tree (gifts opened).</summary>
    public int Ornaments { get; set { field = Math.Clamp(value, 0, 31); InvalidateVisual(); } }
    /// <summary>Gifts waiting under it.</summary>
    public int Waiting { get; set { field = value; InvalidateVisual(); } }
    public bool Star { get; set { field = value; InvalidateVisual(); } }

    /// <summary>A gift was clicked (the widget opens the earliest one waiting).</summary>
    public event Action? GiftClicked;

    public ChristmasTreeView()
    {
        Cursor = Cursors.Arrow;
        _timer.Tick += (_, _) => Tick();
        IsVisibleChanged += (_, _) => { if (IsVisible) { _last = DateTime.UtcNow; _timer.Start(); } else _timer.Stop(); };
    }

    private void Tick()
    {
        var now = DateTime.UtcNow;
        double dt = Math.Min((now - _last).TotalSeconds, 0.25);
        _last = now;
        _t += dt;
        if (_open >= 0) { _open += dt; if (_open > 0.6) _open = -1; }
        if (_drop >= 0) { _drop += dt; if (_drop > 0.7) _drop = -1; }
        for (int i = _sparks.Count - 1; i >= 0; i--)
        {
            var s = _sparks[i];
            s.Age += dt; s.V += new Vector(0, 140 * dt); s.P += s.V * dt;
            if (s.Age > 0.9) _sparks.RemoveAt(i); else _sparks[i] = s;
        }
        // faster while something pops, a gentle twinkle otherwise
        _timer.Interval = TimeSpan.FromMilliseconds(_open >= 0 || _drop >= 0 || _sparks.Count > 0 ? 33 : 120);
        InvalidateVisual();
    }

    /// <summary>The widget opened a gift: pop, sparks, a new ornament dropping in.</summary>
    public void Opened()
    {
        _open = 0; _drop = 0;
        var g = GiftRect(0);
        var c = new Point(g.X + g.Width / 2, g.Y);
        var rnd = new Random();
        Color[] cs = [Color.FromRgb(0xFF, 0xD7, 0x5E), Color.FromRgb(0xFF, 0x6B, 0x6B), Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0x7C, 0xD8, 0xFF)];
        for (int i = 0; i < 22; i++)
        {
            double a = -Math.PI / 2 + (rnd.NextDouble() - 0.5) * 2.2, sp = 40 + rnd.NextDouble() * 70;
            _sparks.Add((c, new Vector(Math.Cos(a) * sp, Math.Sin(a) * sp), cs[i % cs.Length], 0));
        }
        if (!_timer.IsEnabled && IsVisible) { _last = DateTime.UtcNow; _timer.Start(); }
    }

    // ---------------------------------------------------------------- layout

    private double S => Math.Min(ActualWidth, ActualHeight) / 120;
    private Point Top => new(ActualWidth / 2, ActualHeight * 0.08);

    private Rect GiftRect(int k)
    {
        double s = S, cx = ActualWidth / 2, ground = ActualHeight * 0.93;
        double w = 22 * s, h = 16 * s;
        // the first one front right of the trunk, the others round it
        double[] dx = [14, -18, 34];
        double[] lift = [0, 0, 4];
        return new Rect(cx + dx[k] * s - w / 2, ground - h - lift[k] * s, w, h);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (Waiting <= 0) return;
        var p = e.GetPosition(this);
        for (int k = 0; k < Math.Min(3, Waiting); k++)
            if (GiftRect(k).Contains(p)) { e.Handled = true; return; }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (Waiting <= 0) return;
        var p = e.GetPosition(this);
        for (int k = 0; k < Math.Min(3, Waiting); k++)
            if (GiftRect(k).Contains(p)) { e.Handled = true; GiftClicked?.Invoke(); return; }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        bool over = false;
        for (int k = 0; k < Math.Min(3, Waiting); k++) over |= GiftRect(k).Contains(p);
        Cursor = over ? Cursors.Hand : Cursors.Arrow;
    }

    // ---------------------------------------------------------------- drawing

    private static Brush F(Brush b) { b.Freeze(); return b; }
    private static readonly Brush Needles = F(new LinearGradientBrush(Color.FromRgb(0x2E, 0x8B, 0x4E), Color.FromRgb(0x14, 0x4A, 0x2A), 90));
    private static readonly Brush Shade = F(new SolidColorBrush(Color.FromArgb(0x40, 0x00, 0x20, 0x08)));
    private static readonly Brush Trunk = F(new SolidColorBrush(Color.FromRgb(0x6B, 0x45, 0x2A)));
    private static readonly Brush Ground = F(new RadialGradientBrush(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF), Color.FromArgb(0, 0xFF, 0xFF, 0xFF)));
    private static readonly Color[] Balls =
    [
        Color.FromRgb(0xE5, 0x38, 0x3B), Color.FromRgb(0xFF, 0xC9, 0x3C), Color.FromRgb(0x3A, 0x8D, 0xFF),
        Color.FromRgb(0xD8, 0xDC, 0xE6), Color.FromRgb(0xB0, 0x6B, 0xFF), Color.FromRgb(0xFF, 0x8A, 0x2A),
    ];

    /// <summary>The 31 places for ornaments, spread over the tiers (fixed, so a tree fills in the same way each year).</summary>
    private List<Point> Slots()
    {
        var rnd = new Random(1225);
        var slots = new List<Point>();
        var (tiers, cx) = (Tiers(), ActualWidth / 2);
        while (slots.Count < 31)
        {
            // a tier gets ornaments by its size: the small top one a few, the wide bottom one the most
            double pick = rnd.NextDouble() * 6;
            var (top, bottom, half) = tiers[pick < 1 ? 0 : pick < 3 ? 1 : 2];
            double f = 0.35 + rnd.NextDouble() * 0.6, y = top + (bottom - top) * f;
            double w = half * f * 0.85, x = cx + (rnd.NextDouble() * 2 - 1) * w;
            if (slots.All(p => (p - new Point(x, y)).Length > 7 * S)) slots.Add(new Point(x, y));
            else if (rnd.NextDouble() < 0.02) slots.Add(new Point(x, y));
        }
        return slots;
    }

    private List<(double Top, double Bottom, double Half)> Tiers()
    {
        double s = S, y = Top.Y + 6 * s;
        var t = new List<(double, double, double)>();
        double[] heights = [30, 32, 34], halves = [22, 32, 42];
        for (int i = 0; i < 3; i++)
        {
            double top = y - (i == 0 ? 0 : 12 * s), bottom = top + heights[i] * s;
            t.Add((top, bottom, halves[i] * s));
            y = bottom;
        }
        return t;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, s = S, cx = w / 2;
        if (w < 10 || h < 10) return;
        var tiers = Tiers();
        double groundY = h * 0.93;
        dc.DrawEllipse(Ground, null, new Point(cx, groundY), 52 * s, 8 * s);
        dc.DrawRectangle(Trunk, null, new Rect(cx - 5 * s, tiers[^1].Bottom - 2 * s, 10 * s, groundY - tiers[^1].Bottom));

        foreach (var (top, bottom, half) in tiers)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(cx, top), true, true);
                c.QuadraticBezierTo(new Point(cx + half * 0.55, top + (bottom - top) * 0.55), new Point(cx + half, bottom), true, true);
                // a scalloped hem
                for (int k = 4; k >= 1; k--)
                {
                    double x0 = cx + half - (2 * half) * (4 - k + 1) / 4;
                    c.QuadraticBezierTo(new Point(x0 + half / 4, bottom + 4 * s), new Point(x0, bottom), true, true);
                }
                c.QuadraticBezierTo(new Point(cx - half * 0.55, top + (bottom - top) * 0.55), new Point(cx, top), true, true);
            }
            g.Freeze();
            dc.DrawGeometry(Needles, null, g);
            dc.DrawRectangle(Shade, null, new Rect(cx - half, bottom - 2 * s, 2 * half, 2 * s));
        }

        // the lights: a loose spiral of little bulbs over the tiers, each twinkling on its own
        var rnd = new Random(7);
        foreach (var (top, bottom, half) in tiers)
            for (double f = 0.2; f < 1; f += 0.16)
            {
                double y = top + (bottom - top) * f, x = cx + (f * 2 - 1.1) * half * 0.85 * (rnd.NextDouble() < 0.5 ? 1 : -1) * 0.9;
                double b = 0.5 + 0.5 * Math.Sin(_t * (2 + rnd.NextDouble() * 2) + rnd.NextDouble() * 6);
                var c = Color.FromRgb(0xFF, 0xD8, 0x80);
                dc.PushOpacity(0.25 + 0.5 * b);
                dc.DrawEllipse(new RadialGradientBrush(c, Color.FromArgb(0, c.R, c.G, c.B)), null, new Point(x, y), 5 * s, 5 * s);
                dc.Pop();
                dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xFF, 0xF4, 0xD0)), null, new Point(x, y), 1.4 * s, 1.4 * s);
            }

        // the ornaments: the newest one drops in from above
        var slots = Slots();
        for (int i = 0; i < Ornaments; i++)
        {
            var p = slots[i];
            if (i == Ornaments - 1 && _drop >= 0)
            {
                double k = Math.Min(1, _drop / 0.5);
                double ease = 1 - Math.Pow(1 - k, 3);
                p = new Point(p.X, p.Y - (1 - ease) * 40 * s);
            }
            var c = Balls[i % Balls.Length];
            var ball = new RadialGradientBrush(Color.FromRgb((byte)Math.Min(255, c.R + 90), (byte)Math.Min(255, c.G + 90), (byte)Math.Min(255, c.B + 90)), c)
            { GradientOrigin = new Point(0.35, 0.3), Center = new Point(0.4, 0.35) };
            dc.DrawEllipse(ball, null, p, 3.6 * s, 3.6 * s);
            dc.DrawRectangle(Brushes.Goldenrod, null, new Rect(p.X - 1 * s, p.Y - 4.6 * s, 2 * s, 1.4 * s));
        }

        // the star on top
        if (Star)
        {
            double pulse = 0.85 + 0.15 * Math.Sin(_t * 3);
            var gold = Color.FromRgb(0xFF, 0xD2, 0x4A);
            dc.PushOpacity(0.5 * pulse);
            dc.DrawEllipse(new RadialGradientBrush(gold, Color.FromArgb(0, gold.R, gold.G, gold.B)), null, Top, 18 * s, 18 * s);
            dc.Pop();
            dc.DrawGeometry(new SolidColorBrush(gold), new Pen(new SolidColorBrush(Color.FromRgb(0xC8, 0x8A, 0x10)), 0.6 * s), StarShape(Top, 7 * s));
        }

        // the gifts waiting (up to three), the front one wobbling now and then to say "open me"
        Color[] wraps = [Color.FromRgb(0xE5, 0x38, 0x3B), Color.FromRgb(0x3A, 0x8D, 0xFF), Color.FromRgb(0xB0, 0x6B, 0xFF)];
        for (int k = Math.Min(3, Waiting) - 1; k >= 0; k--)
        {
            var r = GiftRect(k);
            double wob = k == 0 && _open < 0 ? Math.Sin(_t * 9) * 4 * Math.Max(0, Math.Sin(_t * 0.9)) : 0;
            dc.PushTransform(new RotateTransform(wob, r.X + r.Width / 2, r.Bottom));
            var wrap = wraps[k % wraps.Length];
            dc.DrawRoundedRectangle(new SolidColorBrush(wrap), null, r, 1.5 * s, 1.5 * s);
            var ribbon = new SolidColorBrush(Color.FromRgb(0xFF, 0xD7, 0x5E));
            dc.DrawRectangle(ribbon, null, new Rect(r.X + r.Width / 2 - 1.6 * s, r.Y, 3.2 * s, r.Height));
            // the lid (pops up while this one opens)
            double lift = k == 0 && _open >= 0 ? Math.Sin(Math.Min(1, _open / 0.6) * Math.PI) * 12 * s : 0;
            var lid = new Rect(r.X - 1.5 * s, r.Y - 4 * s - lift, r.Width + 3 * s, 4.5 * s);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb((byte)(wrap.R * 0.85), (byte)(wrap.G * 0.85), (byte)(wrap.B * 0.85))), null, lid, 1.2 * s, 1.2 * s);
            dc.DrawRectangle(ribbon, null, new Rect(lid.X + lid.Width / 2 - 1.6 * s, lid.Y, 3.2 * s, lid.Height));
            dc.DrawEllipse(null, new Pen(ribbon, 1.4 * s), new Point(lid.X + lid.Width / 2 - 3 * s, lid.Y - 1.5 * s), 3 * s, 1.8 * s);
            dc.DrawEllipse(null, new Pen(ribbon, 1.4 * s), new Point(lid.X + lid.Width / 2 + 3 * s, lid.Y - 1.5 * s), 3 * s, 1.8 * s);
            dc.Pop();
        }

        foreach (var sp in _sparks)
        {
            dc.PushOpacity(Math.Max(0, 1 - sp.Age / 0.9));
            dc.DrawEllipse(new SolidColorBrush(sp.C), null, sp.P, 1.6 * s, 1.6 * s);
            dc.Pop();
        }
    }

    private static Geometry StarShape(Point c, double r)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
            for (int i = 0; i < 10; i++)
            {
                double a = -Math.PI / 2 + i * Math.PI / 5, rr = i % 2 == 0 ? r : r * 0.45;
                var p = new Point(c.X + Math.Cos(a) * rr, c.Y + Math.Sin(a) * rr);
                if (i == 0) ctx.BeginFigure(p, true, true); else ctx.LineTo(p, true, true);
            }
        g.Freeze();
        return g;
    }
}
