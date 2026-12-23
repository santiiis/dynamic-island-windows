using System.Windows;
using System.Windows.Media;

namespace DynamicIsland.Views;

/// <summary>
/// Winter on the island. Snow that lands on its top (from the snowfall over the screen, or — without it — a few
/// flakes of its own) piles up in a handful round the middle of the top, with a smaller lump beside it — not in an
/// even band along the whole top (2.4.0 and before). The snow keeps its place while the island changes size: grown
/// wider (opened, a long sung line), the handful stays where it lies; narrower, what is left beyond
/// its edges falls off; the rounded ends shed whatever slides onto them; shaken (dragged), it all slides off in
/// a puff. Upright on a side, only its small top catches a little. Frost grows into the folded pill's two ends
/// while it is freezing outside and melts under the cursor.
/// It sits inside the island with negative margins (the island is the element's box minus those margins), so what
/// lies on it rides the island's own motion — a press, the jelly, the pull towards the cursor — and its outline's
/// bends: the snow is laid on the top as drawn in the same frame, not on a straight one a few frames old (in 2.4.0
/// it was placed fifteen times a second against the island moving sixty, and shook whenever the island moved).
/// </summary>
public sealed class SnowView : FrameworkElement
{
    private struct Flake { public double X, Y, Vx, Vy, Phase, Size, Alpha; public bool Loose; }

    private readonly List<Flake> _flakes = [];
    private double[] _drift = [];       // the drift's height over each DIP of the island's top
    // where the drift's first column is, and the island's left end at the last look: DIP from where the island stays
    // put as it changes size (see GrowsFrom)
    private double _driftLeft = double.NaN, _anchor = double.NaN;
    private readonly Random _rnd = new(17);
    private double _t, _spawn, _frost;
    // where the snow piles up: mounds kept where the drift is (their middle, highest point and half-width, DIP); see Cap
    private readonly List<(double X, double Height, double Half)> _heaps = [];
    private Drawing? _frostLines;   // the crystals and glints; the icy rim is drawn along the outline each time
    private Pen? _frostRim;
    private Size _frostFor;
    private bool _dirty, _driftDirty;
    private double _sinceDrawn, _frostDrawn;

    /// <summary>A few flakes of its own fall onto it (when the snowfall over the screen is off).</summary>
    public bool Snow { get; set; }
    /// <summary>No top to settle on (the notch at the top edge): nothing lands.</summary>
    public bool Docked { get; set; }
    /// <summary>The radius of its top corners; 0 on a side where it meets the screen's edge square.</summary>
    public double CornerLeft { get; set; } = 18;
    public double CornerRight { get; set; } = 18;
    /// <summary>
    /// Where along its top the island stays put as it grows or shrinks (0 its left end, 1 its right): its middle, or
    /// on a side of the screen the end at that side. The drift keeps its place there; the snow rides along with
    /// whatever else the island does (moves, presses, jelly, the pull towards the cursor).
    /// </summary>
    public double GrowsFrom { get; set; } = 0.5;

    // the outline as drawn now (the island's coordinates) and its top over each DIP from its left end when it is bent
    // or rippling (null: the plain rounded top), for an island this big; see Bend
    private Geometry? _outline;
    private double[]? _topLine;
    private Size _bentFor;
    /// <summary>Frost can grow into its ends (the folded pill, lying along a top or bottom edge).</summary>
    public bool FrostShape { get; set; } = true;
    /// <summary>It is freezing outside: the frost grows (else it melts).</summary>
    public bool Freezing { get; set; }
    /// <summary>The cursor is over the island: the frost melts.</summary>
    public bool Warmed { get; set; }

    /// <summary>
    /// The falling flakes are drawn by Windows' composition (from <see cref="FallingDots"/>): here only the drift and
    /// the frost, and those a few times a second at most. Falling here, each flake made WPF draw the island's whole
    /// window again, fifteen times a second for as long as it snowed.
    /// </summary>
    public bool FlakesElsewhere { get; set; }

    /// <summary>The flakes in the air melt away in a moment (a program's window came round the island: snow is the desktop's).</summary>
    public bool FadeFalling { get; set; }

    /// <summary>The falling flakes now: where (this element's coordinates), how big, how clear (0..1).</summary>
    public IEnumerable<(Point At, double Radius, double Alpha)> FallingDots => _flakes.Select(f => (new Point(f.X, f.Y), f.Size * 1.9, Math.Clamp(f.Alpha, 0, 1)));

    public bool Busy => Snow || _frost > 0.002 || Freezing || _flakes.Count > 0 || _drift.Any(v => v > 0.05);

    /// <summary>Something lies on the island to be seen (snow, frost): it has to follow the outline as it bends.</summary>
    public bool Lying => _frost > 0.01 || _drift.Any(v => v >= 0.15);

    // snow sticks together: a handful keeps a round top (the even band of 2.4.0 held 0.45)
    private const double MaxHeap = 12, Rest = 0.8;

    private Rect Pill => new(-Margin.Left, -Margin.Top,
        Math.Max(1, ActualWidth + Margin.Left + Margin.Right), Math.Max(1, ActualHeight + Margin.Top + Margin.Bottom));

    /// <summary>Snow on the island switched off: the drift and the flakes are gone at once.</summary>
    public void Clear()
    {
        Array.Clear(_drift);
        _heaps.Clear();
        _flakes.Clear();
        _seed = 0;
        _dirty = false;
        InvalidateVisual();
    }

    private double _seed;

    /// <summary>
    /// Snow already lies on it (switched on, or Atoll started with it on): the handfuls this full at once, the snow
    /// falling over the desktop fills them up. Bare at the start, the island showed no snow at all while a program
    /// covered the screen (nothing falls over a program).
    /// </summary>
    public void Seed(double full) => _seed = full;

    /// <summary>Shaken: the drift slides off as a puff of loose snow.</summary>
    public void Shake()
    {
        var pill = Pill;
        for (int i = 0; i < _drift.Length; i += 2)
            for (int k = 0; k < (int)(_drift[i] * 0.8); k++)
                AddLoose(pill.Left + i + Frac, DrawnTop(pill, i) - _drift[i] * _rnd.NextDouble(), (_rnd.NextDouble() - 0.5) * 60, -20 - _rnd.NextDouble() * 30);
        Array.Clear(_drift);
        _heaps.Clear();   // the next snow piles up round the middle of wherever the island is then
        _dirty = true;
        InvalidateVisual();
    }

    /// <summary>
    /// A flake from the snowfall at this point (in this element's coordinates): true when it lands on the island's
    /// top — its snow then goes into the handfuls (or, on a rounded end, just melts in).
    /// </summary>
    // the snowfall's flakes are few and big, the island's own many and small (on a pill 250 DIP wide some 0.3 land
    // a second against 5): with either, a handful shows in under a minute and is full in two or three
    public bool TryLand(Point p, double size) => Land(p, size * 3);

    private bool Land(Point p, double snow)
    {
        if (Docked || _drift.Length == 0) return false;
        var pill = Pill;
        int col = (int)Math.Round(p.X - pill.Left - Frac);
        if (col < 0 || col >= _drift.Length) return false;
        double edge = DrawnTop(pill, col);
        if (p.Y < edge - _drift[col] - 1.5 || p.Y > edge + 4) return false;
        if (Holds(pill, col)) { EnsureHeaps(pill); Gather(pill, snow); }
        return true;
    }

    /// <summary>
    /// Under the island's top: it grew round the flake (opened while it fell beside the pill). Gone, or it fell on
    /// over the open island's player for half a minute (2.4.0).
    /// </summary>
    private bool Inside(Rect pill, Flake f) => f.X > pill.Left && f.X < pill.Right && f.Y > Top(pill, f.X) + 4 && f.Y < pill.Bottom;

    private void AddLoose(double x, double y, double vx, double vy, double size = 1) =>
        _flakes.Add(new Flake { X = x, Y = y, Vx = vx, Vy = vy, Phase = _rnd.NextDouble() * 6, Size = (0.8 + _rnd.NextDouble() * 0.8) * size, Alpha = 1, Loose = true });

    /// <summary>Moves everything on by dt seconds. False when nothing changed (no need to draw again).</summary>
    public bool Step(double dt)
    {
        _t += dt;
        var pill = Pill;
        Follow(pill);
        if (_seed > 0 && _drift.Length > 0)
        {
            if (!Docked)
            {
                EnsureHeaps(pill);
                for (int i = 0; i < _drift.Length; i++) if (Holds(pill, i)) _drift[i] = Math.Max(_drift[i], Cap(i) * _seed);
                _driftDirty = true;
            }
            _seed = 0;
        }
        double w = ActualWidth, h = ActualHeight;

        if (Snow && !Docked)
        {
            _spawn += dt * w / 34;   // ~1 flake a second per 34 DIP of width
            while (_spawn >= 1)
            {
                _spawn--;
                _flakes.Add(new Flake
                {
                    X = _rnd.NextDouble() * w, Y = -4, Vy = 12 + _rnd.NextDouble() * 16, Phase = _rnd.NextDouble() * 6,
                    Size = 0.7 + _rnd.NextDouble() * 1.5, Alpha = 0.55 + _rnd.NextDouble() * 0.4,
                });
            }
        }
        int flakesBefore = _flakes.Count;
        for (int i = _flakes.Count - 1; i >= 0; i--)
        {
            var f = _flakes[i];
            if (f.Loose) { f.Vy += 130 * dt; f.Vx *= 1 - dt; f.X += f.Vx * dt; f.Alpha -= dt * 0.45; }
            else
            {
                f.X += Math.Sin(_t * 1.3 + f.Phase) * 9 * dt;
                if (FadeFalling) f.Alpha -= dt * 2.5;
            }
            f.Y += f.Vy * dt;
            if (!f.Loose && (Land(new Point(f.X, f.Y), f.Size * 0.5) || Inside(pill, f))) { _flakes.RemoveAt(i); continue; }
            if (f.Y > h + 4 || f.Alpha <= 0) { _flakes.RemoveAt(i); continue; }
            _flakes[i] = f;
        }
        // drawn again also when the last flake has just gone: else its last picture stayed on, flakes frozen in the
        // air beside the island (beta 1, after a change of character made the island narrower)
        if (!FlakesElsewhere && (_flakes.Count > 0 || flakesBefore > 0)) _dirty = true;

        Relax(pill, dt);

        double target = Freezing && !Warmed && FrostShape ? 1 : 0;
        double was = _frost;
        _frost += (target - _frost) * Math.Min(1, dt * (target > _frost ? 1 / 40.0 : 1.6));
        // the frost grows over forty seconds: drawn again when it has changed enough to see
        if (Math.Abs(_frost - _frostDrawn) > (FlakesElsewhere ? 0.015 : 0.002)) _dirty = true;
        // flakes settling, snow sliding: four times a second is enough to see it grow
        _sinceDrawn += dt;
        if (_driftDirty && (!FlakesElsewhere || _sinceDrawn >= 0.25)) _dirty = true;

        if (!_dirty) return false;
        _dirty = _driftDirty = false;
        _sinceDrawn = 0;
        _frostDrawn = _frost;
        InvalidateVisual();
        return true;
    }

    /// <summary>Where the drift's columns are, off whole DIPs of the island's top: it keeps its place to a fraction of a DIP.</summary>
    private double Frac => double.IsNaN(_driftLeft) || double.IsNaN(_anchor) ? 0 : _driftLeft - _anchor;

    /// <summary>
    /// The island grew or shrank: the drift keeps its place (see GrowsFrom), new top on a side starts bare, what is
    /// no longer over the island falls off; the flakes in the air keep theirs too. Done as the snow moves on and
    /// again as it is drawn, against the island's size in that very frame. (2.4.0 kept it in place on the screen,
    /// fifteen times a second, by whole DIPs: in between, it was drawn moving with the island's edge, and jumped back.)
    /// </summary>
    private void Follow(Rect pill)
    {
        int n = (int)Math.Max(1, pill.Width);
        // the island's left end, from where it stays put: by the outline's own width, which is not rounded to the
        // pixel as the island's box is (rounded, the snow stepped half a pixel against the outline as it grew)
        double left = -GrowsFrom * (BentNow(pill) ? _bentFor.Width : pill.Width);
        if (!double.IsNaN(_anchor) && left != _anchor)
            for (int k = 0; k < _flakes.Count; k++) { var f = _flakes[k]; f.X += _anchor - left; _flakes[k] = f; }
        _anchor = left;
        if (double.IsNaN(_driftLeft) || _drift.Length == 0)
        {
            if (_drift.Length != n) { _drift = new double[n]; _dirty = true; }
            _driftLeft = left;
            return;
        }
        // the whole columns the island's left end has moved by under the drift (new ones on the left); what is left
        // over, under half a DIP, is where the columns are drawn from (Frac)
        int shift = (int)Math.Round(_driftLeft - left);
        if (_drift.Length == n && shift == 0) return;
        var to = new double[n];
        for (int i = 0; i < _drift.Length; i++)
        {
            int j = i + shift;
            if (j >= 0 && j < n) { to[j] = _drift[i]; continue; }
            // past the island's new edge: off it goes (where there was snow: a bare top shed "snow" too, every time the
            // island narrowed, even with the snow switched off and only the frost on)
            double x = pill.Left + i + Frac, y = pill.Top - _drift[i];   // Frac is still the old columns' here
            if (_drift[i] < 0.3 || _rnd.NextDouble() < 0.65) continue;   // a clump here and there, crumbling: not a line of snow in the air
            AddLoose(x + (_rnd.NextDouble() - 0.5) * 4, y + _rnd.NextDouble() * (_drift[i] + 3), (j < 0 ? -1 : 1) * (6 + _rnd.NextDouble() * 30), 8 + _rnd.NextDouble() * 55, 1 + _drift[i] * 0.3);
        }
        _drift = to;
        _driftLeft -= shift;
        _dirty = true;
    }

    /// <summary>
    /// The drift settles like snow does: anything steeper than it can hold slides to its neighbour; over the top,
    /// more than the handfuls hold melts away (they were placed anew: the island went from under them); a column
    /// that is no longer flat enough to hold snow (the rounded ends) sheds it.
    /// </summary>
    private void Relax(Rect pill, double dt)
    {
        int n = _drift.Length;
        if (n < 3) return;
        bool moved = false;
        for (int i = 0; i < n - 1; i++)
        {
            double d = _drift[i] - _drift[i + 1];
            if (Math.Abs(d) <= Rest) continue;
            double move = (Math.Abs(d) - Rest) * 0.25 * Math.Sign(d);
            _drift[i] -= move; _drift[i + 1] += move;
            moved = true;
        }
        for (int i = 0; i < n; i++)
        {
            // only dust: a flake's snow spread over a handful adds a hundredth of a DIP to a column at a time
            if (_drift[i] < 0.001) { _drift[i] = 0; continue; }
            if (Holds(pill, i))
            {
                double over = _drift[i] - Cap(i);
                if (over > 0) { _drift[i] -= Math.Min(over, 0.2 + over * Math.Min(1, dt * 4)); moved = true; }
                continue;
            }
            // the rounded ends hold nothing: what slides there falls off, a flake or two at a time
            double x = pill.Left + i + Frac;
            if (_drift[i] > 0.6) AddLoose(x, DrawnTop(pill, i) - _drift[i], (x < pill.Left + pill.Width / 2 ? -1 : 1) * (8 + _rnd.NextDouble() * 18), 5);
            _drift[i] = 0;
            moved = true;
        }
        if (moved) _driftDirty = true;
    }

    /// <summary>
    /// A landed flake's snow joins the handfuls wherever on the top it fell, spread by how much each column can still
    /// take: they grow in their own round shape. (Kept where it fell, only a flake right over a handful counted, and
    /// with the snowfall's few flakes no snow showed on the island for many minutes.)
    /// </summary>
    private void Gather(Rect pill, double snow)
    {
        double room = 0;
        for (int i = 0; i < _drift.Length; i++) if (Holds(pill, i)) room += Math.Max(0, Cap(i) - _drift[i]);
        if (room < 0.01) return;
        double k = Math.Min(1, snow / room);
        for (int i = 0; i < _drift.Length; i++)
            if (Holds(pill, i) && Cap(i) - _drift[i] is var r and > 0) _drift[i] += r * k;
        _driftDirty = true;
    }

    private double DriftLeft => double.IsNaN(_driftLeft) ? 0 : _driftLeft;

    /// <summary>Lumpy like real snow: how much of a column's snow shows; the same lumps stay where they lie.</summary>
    private double Lump(int i)
    {
        double col = i + DriftLeft;
        return 0.86 + 0.14 * Math.Sin(col * 0.29) * Math.Sin(col * 0.071 + 1.3) + 0.06 * Math.Sin(col * 0.83);
    }

    /// <summary>
    /// Handfuls to pile up in, if there are none yet or the island has gone from under the first (moved without a
    /// shake): new ones on its top; what lies elsewhere melts away in a moment (Relax).
    /// </summary>
    private void EnsureHeaps(Rect pill)
    {
        int c = _heaps.Count == 0 ? -1 : (int)Math.Round(_heaps[0].X - DriftLeft);
        if (c < 0 || c >= _drift.Length || !Holds(pill, c)) PlaceHeaps(pill);
    }

    /// <summary>
    /// Where the snow piles up: a handful round the middle of the top, a little off it, with a smaller lump on one
    /// side; on a long top (the open island) a smaller handful or two elsewhere. On the screen, like the drift.
    /// </summary>
    private void PlaceHeaps(Rect pill)
    {
        _heaps.Clear();
        int a = 0, b = _drift.Length - 1;
        while (a < b && !Holds(pill, a)) a++;
        while (b > a && !Holds(pill, b)) b--;
        double width = b - a, left = DriftLeft + a;
        if (width < 4) return;
        // its steepest slope (1.54 · height / half-width for this shape) stays below what snow holds (Rest)
        const double tall = 0.47;
        double half = Math.Clamp(width * 0.18, 14, 28), height = Math.Min(MaxHeap, half * tall);
        double mid = left + width / 2 + (_rnd.NextDouble() - 0.5) * width * 0.2;
        _heaps.Add((mid, height, half));
        double side = _rnd.NextDouble() < 0.5 ? -1 : 1, half2 = half * (0.5 + _rnd.NextDouble() * 0.15);
        _heaps.Add((mid + side * half * (0.6 + _rnd.NextDouble() * 0.2), half2 * tall * (0.8 + _rnd.NextDouble() * 0.2), half2));
        for (int k = 0; k < (int)((width - 220) / 200); k++)
        {
            double half3 = half * (0.45 + _rnd.NextDouble() * 0.25);
            double x = left + half3 + _rnd.NextDouble() * (width - 2 * half3);
            if (Math.Abs(x - mid) < half * 1.8 + half3) continue;   // apart from the first handful
            _heaps.Add((x, half3 * tall * (0.7 + _rnd.NextDouble() * 0.3), half3));
        }
    }

    /// <summary>How much snow a column can hold: the highest of the mounds over it (soft, round-topped), none between them.</summary>
    private double Cap(int col)
    {
        double x = DriftLeft + col, cap = 0;
        foreach (var (hx, height, half) in _heaps)
        {
            double u = (x - hx) / half;
            if (u * u < 1) cap = Math.Max(cap, height * (1 - u * u) * (1 - u * u));
        }
        return cap;
    }

    /// <summary>The island's top edge at x: flat between its corners, curving down round them.</summary>
    private double Top(Rect pill, double x)
    {
        double rl = Math.Min(CornerLeft, pill.Height / 2), rr = Math.Min(CornerRight, pill.Height / 2);
        double l = pill.Left + rl, r = pill.Right - rr;
        if (x >= l && x <= r) return pill.Top;
        double rad = x < l ? rl : rr, dx = x < l ? l - x : x - r;
        if (rad <= 0 || dx >= rad) return pill.Bottom;
        return pill.Top + rad - Math.Sqrt(rad * rad - dx * dx);
    }

    /// <summary>Flat enough to hold snow: the top between the corners and the very start of their curve.</summary>
    private bool Holds(Rect pill, int col)
    {
        double rl = Math.Min(CornerLeft, pill.Height / 2), rr = Math.Min(CornerRight, pill.Height / 2);
        return Top(pill, pill.Left + col + Frac) <= pill.Top + Math.Max(rl, rr) * 0.12 + 0.3;
    }

    /// <summary>The island's top as drawn now over the drift's column (bent towards the cursor, rippling), else the plain one.</summary>
    private double DrawnTop(Rect pill, int col)
    {
        double x = col + Frac;   // the island's coordinates
        if (_topLine is { Length: > 1 } t && BentNow(pill))
        {
            double u = Math.Clamp(x, 0, t.Length - 1);
            int k = Math.Min((int)u, t.Length - 2);
            double y0 = t[k], y1 = t[k + 1];
            if (double.IsFinite(y0) && double.IsFinite(y1)) return pill.Top + y0 + (y1 - y0) * (u - k);
        }
        return Top(pill, pill.Left + x);
    }

    /// <summary>The outline last given is the island's at this size (a resize without a new outline: the plain shape till one comes).</summary>
    private bool BentNow(Rect pill) => Math.Abs(_bentFor.Width - pill.Width) < 0.5 && Math.Abs(_bentFor.Height - pill.Height) < 0.5;

    /// <summary>
    /// The island's outline as drawn this frame (its coordinates, for an island w × h): its top corners, and — bent
    /// towards the cursor or rippling — the points it was drawn through (null: the plain rounded top). What lies on
    /// it is drawn again on the outline as it is now, if its top moved enough to see.
    /// </summary>
    public void Bend(Geometry outline, IReadOnlyList<Point>? points, double cornerLeft, double cornerRight, double w, double h)
    {
        bool changed = Math.Abs(cornerLeft - CornerLeft) + Math.Abs(cornerRight - CornerRight) > 0.01 || _bentFor != new Size(w, h);
        _outline = outline;
        _bentFor = new Size(w, h);
        CornerLeft = cornerLeft;
        CornerRight = cornerRight;
        if (points is not { Count: > 2 })
        {
            changed |= _topLine != null;
            _topLine = null;
        }
        else
        {
            // the highest point of the outline over each DIP: its top, however the pull has bent it
            int n = (int)Math.Ceiling(w) + 1;
            var top = _topSpare is { } spare && spare.Length == n ? spare : new double[n];
            Array.Fill(top, double.PositiveInfinity);
            for (int k = 0; k < points.Count; k++)
            {
                Point a = points[k], b = points[(k + 1) % points.Count];
                if (a.X > b.X) (a, b) = (b, a);
                int c0 = Math.Max(0, (int)Math.Ceiling(a.X)), c1 = Math.Min(n - 1, (int)Math.Floor(b.X));
                for (int c = c0; c <= c1; c++)
                {
                    double y = b.X - a.X < 1e-9 ? Math.Min(a.Y, b.Y) : a.Y + (b.Y - a.Y) * (c - a.X) / (b.X - a.X);
                    if (y < top[c]) top[c] = y;
                }
            }
            changed |= _topLine == null || _topLine.Length != n || Moved(_topLine, top);
            _topSpare = _topLine;
            _topLine = top;
        }
        if (changed && Lying) InvalidateVisual();
    }

    private double[]? _topSpare;   // the line before last: filled again next time (one array a frame, otherwise)

    private static bool Moved(double[] a, double[] b)
    {
        for (int i = 0; i < a.Length; i++)
            if (Math.Abs(a[i] - b[i]) > 0.02 && !(double.IsInfinity(a[i]) && double.IsInfinity(b[i]))) return true;
        return false;
    }

    private static readonly Brush DriftFill = Frozen(new LinearGradientBrush(
        [new GradientStop(Color.FromRgb(0xFF, 0xFF, 0xFF), 0), new GradientStop(Color.FromRgb(0xEE, 0xF4, 0xFF), 0.55), new GradientStop(Color.FromRgb(0xC9, 0xD9, 0xF0), 1)], 90));
    private static readonly Pen DriftRim = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(0x50, 0xB8, 0xCC, 0xE8)), 0.6));
    private static readonly System.Windows.Media.Imaging.BitmapSource[] LooseDots = Sprites.Dots(Color.FromArgb(0xF0, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x00, 0xF0, 0xF6, 0xFF));
    private static readonly Brush[] Glint = Enumerable.Range(0, 9).Select(i => (Brush)Frozen(new SolidColorBrush(Color.FromArgb((byte)(0xFF * i / 8), 0xFF, 0xFF, 0xFF)))).ToArray();
    private static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

    protected override void OnRender(DrawingContext dc)
    {
        var pill = Pill;
        // against where the island is in this very frame: it may have grown or moved since the snow last moved on
        bool dirty = _dirty;
        Follow(pill);
        _dirty = dirty;   // drawn just now
        if (_frost > 0.01) DrawFrost(dc, pill, pill.Height / 2);
        // each handful: a soft white mound with a pale blue underside and a few glints of sun; one figure per stretch
        // of snow, so the bare top between them carries no thin white line
        int n = _drift.Length;
        double frac = Frac;
#if DEBUG
        NoteDrawn(pill, frac);
#endif
        if (!Docked && n > 2 && _drift.Any(v => v > 0.3))
        {
            var g = new StreamGeometry();
            using (var ctx = g.Open())
                for (int a = 0; a < n; a++)
                {
                    if (_drift[a] < 0.15) continue;
                    int b = a;
                    while (b + 1 < n && _drift[b + 1] >= 0.15) b++;
                    ctx.BeginFigure(new Point(pill.Left + a + frac, DrawnTop(pill, a) + 0.8), true, true);
                    for (int i = a; i <= b; i += 2)
                    {
                        double v = (_drift[Math.Max(a, i - 1)] + 2 * _drift[i] + _drift[Math.Min(b, i + 1)]) / 4;   // a soft line, no steps
                        ctx.LineTo(new Point(pill.Left + i + frac, DrawnTop(pill, i) - Math.Max(0, v * Lump(i))), true, true);
                    }
                    // its underside follows the island's top as drawn (round its corners, along its bends), a hair below it
                    for (int i = b; i >= a; i -= 3) ctx.LineTo(new Point(pill.Left + i + frac, DrawnTop(pill, i) + 0.8), true, true);
                    a = b;
                }
            g.Freeze();
            dc.DrawGeometry(DriftFill, DriftRim, g);
            // glints: a few points on the snow that twinkle slowly
            for (int i = 6; i < n - 4; i += 23)
            {
                double tw = Math.Sin(_t * 1.7 + i * 0.9);
                if (tw < 0.55 || _drift[i] < 2) continue;
                double x = pill.Left + i + frac, y = DrawnTop(pill, i) - _drift[i] * Lump(i) + 1.2;   // on the lumpy surface, not above a dip
                dc.DrawEllipse(Glint[(int)Math.Round(Math.Clamp((tw - 0.55) / 0.45, 0, 1) * 8)], null, new Point(x, y), 0.8, 0.8);
            }
        }
        // each flake a small ready-made picture (as ellipses with a radial gradient, some seventy of them took the
        // island from 60 to 40 frames a second while it opened and folded)
        if (FlakesElsewhere) return;
        foreach (var f in _flakes)
        {
            double r = f.Size * 1.9;
            dc.DrawImage(LooseDots[(int)Math.Round(Math.Clamp(f.Alpha, 0, 1) * (Sprites.Levels - 1))], new Rect(f.X - r, f.Y - r, r * 2, r * 2));
        }
    }

    /// <summary>
    /// Frost on the folded pill's two rounded ends: a thin icy rim along the edge that fades towards the middle, and
    /// small six-pointed crystals of different sizes growing along it, with a couple of glints. Crisp lines, no haze.
    /// </summary>
    private void DrawFrost(DrawingContext dc, Rect pill, double rad)
    {
        if (_frostLines == null || _frostFor != pill.Size)
        {
            _frostFor = pill.Size;
            var rnd = new Random(23);
            var crystals = new StreamGeometry();
            var glints = new List<Point>();
            using (var ctx = crystals.Open())
            {
                void Crystal(Point c, double r, double turn)
                {
                    for (int i = 0; i < 6; i++)
                    {
                        double a = turn + i * Math.PI / 3;
                        Vector d = new(Math.Cos(a), Math.Sin(a)), n = new(-d.Y, d.X);
                        ctx.BeginFigure(c, false, false); ctx.LineTo(c + d * r, true, false);
                        if (r < 2.2) continue;
                        var b = c + d * r * 0.55;   // two little branches on each arm
                        ctx.BeginFigure(b + (d * 0.35 + n * 0.35) * r, false, false); ctx.LineTo(b, true, false); ctx.LineTo(b + (d * 0.35 - n * 0.35) * r, true, false);
                    }
                }
                // at each rounded end: one crystal near the end itself and a smaller one beside it, well apart (tiny and
                // many, they melt into grey noise on a pill this small)
                foreach (var (cx, dir, tilt) in new[] { (pill.Left + rad, Math.PI, -0.5), (pill.Right - rad, 0.0, 0.45) })
                {
                    var big = new Point(cx + Math.Cos(dir + tilt * 0.3) * rad * 0.52, pill.Top + rad + Math.Sin(dir + tilt * 0.3) * rad * 0.52);
                    var small = new Point(cx + Math.Cos(dir + tilt * 2) * rad * 0.62, pill.Top + rad + Math.Sin(dir + tilt * 2) * rad * 0.62);
                    Crystal(big, rad * 0.34, rnd.NextDouble() * Math.PI);
                    Crystal(small, rad * 0.2, rnd.NextDouble() * Math.PI);
                    glints.Add(big + new Vector(Math.Cos(dir) * rad * 0.3, -rad * 0.12));
                }
            }
            crystals.Freeze();
            var group = new DrawingGroup();
            using (var gdc = group.Open())
            {
                // the icy rim: the outline drawn wide and clipped inside, bright at the ends, gone by a third of the way in
                var rim = new LinearGradientBrush { StartPoint = new Point(pill.Left, 0), EndPoint = new Point(pill.Right, 0), MappingMode = BrushMappingMode.Absolute };
                double end = Math.Min(0.3, rad * 2.4 / Math.Max(1, pill.Width));
                rim.GradientStops.Add(new GradientStop(Color.FromArgb(0x60, 0xE8, 0xF4, 0xFF), 0));
                rim.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0xE8, 0xF4, 0xFF), end));
                rim.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0xE8, 0xF4, 0xFF), 1 - end));
                rim.GradientStops.Add(new GradientStop(Color.FromArgb(0x60, 0xE8, 0xF4, 0xFF), 1));
                _frostRim = Frozen(new Pen(rim, 3.2));
                gdc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(0xE8, 0xF4, 0xFA, 0xFF)), 0.75) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, crystals);
                foreach (var g in glints)
                {
                    gdc.DrawEllipse(new RadialGradientBrush(Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF), Color.FromArgb(0, 0xFF, 0xFF, 0xFF)), null, g, 1.6, 1.6);
                }
            }
            group.Freeze();
            _frostLines = group;
        }
        // on the outline as drawn now (bent towards the cursor, rippling); the notch's flat top keeps the plain pill's
        Geometry shape = _outline is { } o && !Docked && BentNow(pill) ? Placed(o, pill) : new RectangleGeometry(pill, rad, rad);
        dc.PushClip(shape);
        dc.PushOpacity(Math.Clamp(_frost, 0, 1));
        if (_frostRim != null) dc.DrawGeometry(null, _frostRim, shape);
        dc.DrawDrawing(_frostLines);
        dc.Pop(); dc.Pop();
    }

    /// <summary>The island's outline where the island is in this element (inside its margins).</summary>
    private static Geometry Placed(Geometry outline, Rect pill)
    {
        var g = new GeometryGroup { Children = { outline }, Transform = new TranslateTransform(pill.Left, pill.Top) };
        g.Freeze();
        return g;
    }

#if DEBUG
    private Point? _drawnCentre;
    private readonly List<Point> _drawnUnder = [];

    /// <summary>
    /// Tests: what the last drawing put on the island — the middle of the snow by its weight (this element's
    /// coordinates) and the snow's underside over each column it covers (the island's coordinates).
    /// </summary>
    internal (Point? Centre, List<Point> Under) TestDrawn => (_drawnCentre, _drawnUnder);

    private void NoteDrawn(Rect pill, double frac)
    {
        _drawnUnder.Clear();
        double m = 0, mx = 0;
        for (int i = 0; i < _drift.Length && !Docked; i++)
        {
            if (_drift[i] < 0.15) continue;
            m += _drift[i];
            mx += _drift[i] * (pill.Left + i + frac);
            if (_drift[i] >= 0.3) _drawnUnder.Add(new Point(i + frac, DrawnTop(pill, i) - pill.Top));
        }
        _drawnCentre = m < 0.5 ? null : new Point(mx / m, pill.Top);
    }
#endif

    /// <summary>Tests: flakes in the air, the drift's highest point, how much frost; and the snow lying on it.</summary>
    internal (int Flakes, double Drift, double Frost) TestState => (_flakes.Count, _drift.Length == 0 ? 0 : _drift.Max(), _frost);
    internal (double Volume, int Width, int Covered, int Falling) TestDrift => (_drift.Sum(), _drift.Length, _drift.Count(v => v > 0.3), _flakes.Count(f => f.Loose));
    internal void TestFrost(double f) { _frost = f; InvalidateVisual(); }
    internal int TestFlakesInside => _flakes.Count(f => !f.Loose && Inside(Pill, f));
    /// <summary>Tests: the handfuls filled up, each its own shape, the highest to this height (or full).</summary>
    internal void TestFill(double height)
    {
        var pill = Pill;
        EnsureHeaps(pill);
        double k = _heaps.Count == 0 ? 0 : Math.Min(1, height / _heaps.Max(m => m.Height));
        for (int i = 0; i < _drift.Length; i++) if (Holds(pill, i)) _drift[i] = Cap(i) * k;
        _dirty = true;
    }
    /// <summary>
    /// Tests: the stretches of snow lying on the top (a handful is one), the share of the top they cover, and where
    /// along the top the highest point is (0 its left end, 1 its right).
    /// </summary>
    internal (int Mounds, double Covered, double PeakAt) TestMounds
    {
        get
        {
            var pill = Pill;
            int mounds = 0, covered = 0, a = -1, b = -1, peak = 0;
            for (int i = 0; i < _drift.Length; i++)
            {
                if (Holds(pill, i)) { if (a < 0) a = i; b = i; }
                if (_drift[i] > _drift[peak]) peak = i;
                if (_drift[i] <= 0.3) continue;
                covered++;
                if (i == 0 || _drift[i - 1] <= 0.3) mounds++;
            }
            return (mounds, a < 0 ? 0 : covered / (double)(b - a + 1), b > a ? (peak - a) / (double)(b - a) : 0);
        }
    }
}
