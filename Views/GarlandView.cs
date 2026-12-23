using System.Windows;
using System.Windows.Media;

namespace DynamicIsland.Views;

/// <summary>
/// A New Year garland wrapped around the folded pill, drawn just outside its outline:
/// "lights" — warm fairy lights on a twisted wire, strands hanging from the bottom;
/// "tinsel" — a golden tinsel rope with tiny lights and a few short drops;
/// "bulbs" — big old-fashioned coloured bulbs on a green wire, pointing outwards;
/// "stars" — star-shaped warm lights on a thin wire.
/// The wire and the tinsel are drawn once per size (frozen); only the lights' glow changes as they twinkle.
/// It sits inside the island (it moves, squashes and scales with it) with negative margins: the pill is the
/// element's box minus those margins. Docked to the top edge the garland goes round the sides and bottom only.
/// </summary>
public sealed class GarlandView : FrameworkElement
{
    public static readonly string[] Kinds = ["lights", "tinsel", "bulbs", "stars"];

    private sealed record Light(Point At, Vector Out, Color Color, double Size, double Speed, double Phase);

    private string _kind = "";
    private Drawing? _still;
    private readonly List<Light> _lights = [];
    private Size _builtFor;
    private bool _builtDocked;
    private double _t;

    public string Kind
    {
        get => _kind;
        set { if (_kind == value) return; _kind = value; _builtFor = default; InvalidateVisual(); }
    }

    public bool Docked { get; set; }

    /// <summary>No room below the pill (in a taskbar along the bottom, or at the bottom edge): no strands hanging from it.</summary>
    public bool NoStrands
    {
        get => _noStrands;
        set { if (_noStrands == value) return; _noStrands = value; _builtFor = default; InvalidateVisual(); }
    }
    private bool _noStrands;

    /// <summary>Light graphics: the lights shine steadily.</summary>
    public bool Still { get; set; }

    /// <summary>
    /// The lights' glow is drawn by Windows' composition (twinkling there, on the graphics card): here only what
    /// stands still is drawn, once. (Twinkling here, it made WPF draw the island's whole window ten times a second.)
    /// </summary>
    public bool GlowElsewhere
    {
        get => _glowElsewhere;
        set { if (_glowElsewhere == value) return; _glowElsewhere = value; InvalidateVisual(); }
    }
    private bool _glowElsewhere;

    /// <summary>Goes up each time the garland is built anew (another size, kind or place): its glows are elsewhere too.</summary>
    public int Builds { get; private set; }

    /// <summary>A light's glow: where (this element's coordinates), its colour and radius, and its strength over time (Base + Amp·sin(t·Speed + Phase)).</summary>
    public readonly record struct Glow(Point At, Color Color, double Radius, double Speed, double Phase, double Base, double Amp);

    /// <summary>The glows of the lights as built now.</summary>
    public IEnumerable<Glow> Glows => _lights.Select(l => _kind switch
    {
        "bulbs" => new Glow(l.At + l.Out * 8, l.Color, 15, l.Speed, l.Phase, 0.35 + 0.65 * 0.62, 0.65 * 0.38),
        "stars" => new Glow(l.At, l.Color, l.Size * 2.8, l.Speed, l.Phase, 0.4 + 0.6 * 0.62, 0.6 * 0.38),
        _ => new Glow(l.At, l.Color, l.Size * 4.2, l.Speed, l.Phase, 0.62, 0.38),
    });

    public void Step(double dt)
    {
        _t += dt;
        InvalidateVisual();
    }

    private Rect Pill => new(-Margin.Left, -Margin.Top,
        Math.Max(1, ActualWidth + Margin.Left + Margin.Right), Math.Max(1, ActualHeight + Margin.Top + Margin.Bottom));

    // ---------------------------------------------------------------- the outline

    /// <summary>Points every ~1 px along the pill's outline (clockwise from its top left), with outward normals.</summary>
    private static List<(Point P, Vector N)> Outline(Rect r, bool docked)
    {
        var pts = new List<(Point, Vector)>();
        double rad = Math.Min(r.Height / 2, r.Width / 2);
        void Line(Point a, Point b, Vector n)
        {
            int k = Math.Max(1, (int)(a - b).Length);
            for (int i = 0; i < k; i++) pts.Add((a + (b - a) * (i / (double)k), n));
        }
        void Arc(Point c, double from, double to)
        {
            int k = Math.Max(2, (int)(Math.Abs(to - from) * rad));
            for (int i = 0; i < k; i++)
            {
                double a = from + (to - from) * i / k;
                var n = new Vector(Math.Cos(a), Math.Sin(a));
                pts.Add((c + n * rad, n));
            }
        }
        double l = r.Left + rad, ri = r.Right - rad, top = r.Top, bot = r.Bottom;
        if (docked)
        {
            // flush with the screen at the top: down the left side, round the bottom, up the right side
            Line(new Point(r.Left, top), new Point(r.Left, bot - rad), new Vector(-1, 0));
            Arc(new Point(l, bot - rad), Math.PI, Math.PI / 2);
            Line(new Point(l, bot), new Point(ri, bot), new Vector(0, 1));
            Arc(new Point(ri, bot - rad), Math.PI / 2, 0);
            Line(new Point(r.Right, bot - rad), new Point(r.Right, top), new Vector(1, 0));
            return pts;
        }
        double cy = top + rad;
        Line(new Point(l, top), new Point(ri, top), new Vector(0, -1));
        Arc(new Point(ri, cy), -Math.PI / 2, Math.PI / 2);
        Line(new Point(ri, bot), new Point(l, bot), new Vector(0, 1));
        Arc(new Point(l, cy), Math.PI / 2, Math.PI * 1.5);
        return pts;
    }

    // ---------------------------------------------------------------- building (once per size)

    private void Build()
    {
        Builds++;
        _lights.Clear();
        var pill = Pill;
        var line = Outline(pill, Docked);
        var g = new DrawingGroup();
        using (var dc = g.Open())
        {
            switch (_kind)
            {
                case "lights": BuildLights(dc, line, pill); break;
                case "tinsel": BuildTinsel(dc, line, pill); break;
                case "bulbs": BuildBulbs(dc, line); break;
                case "stars": BuildStars(dc, line); break;
            }
        }
        g.Freeze();
        _still = g;
    }

    /// <summary>A braided wire: two thin strands twisting round a gently waving line, <paramref name="off"/> outside the pill.</summary>
    private static void Wire(DrawingContext dc, List<(Point P, Vector N)> line, double off, double wave, double waveLen, Color color, bool closed)
    {
        for (int strand = 0; strand < 2; strand++)
        {
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                for (int i = 0; i < line.Count; i++)
                {
                    var (p, n) = line[i];
                    double d = off + wave * Math.Sin(i / waveLen * Math.Tau) + 1.1 * Math.Sin(i / 3.2 + strand * Math.PI);
                    var q = p + n * d;
                    if (i == 0) ctx.BeginFigure(q, false, closed); else ctx.LineTo(q, true, true);
                }
            }
            geo.Freeze();
            var c = strand == 0 ? color : Color.FromArgb(color.A, (byte)(color.R * 0.7), (byte)(color.G * 0.7), (byte)(color.B * 0.7));
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(c), 1.3) { LineJoin = PenLineJoin.Round }, geo);
        }
    }

    private static readonly Color Warm = Color.FromRgb(0xFF, 0xC4, 0x5C);

    private void BuildLights(DrawingContext dc, List<(Point P, Vector N)> line, Rect pill)
    {
        var wire = Color.FromRgb(0x4A, 0x3C, 0x2C);
        Wire(dc, line, 2.5, 1.6, 90, wire, !Docked);
        var rnd = new Random(7);
        for (int i = 9; i < line.Count; i += 30)
        {
            var (p, n) = line[i];
            _lights.Add(new(p + n * (3.5 + rnd.NextDouble() * 2), n, Warm, 2.6, 1.2 + rnd.NextDouble() * 1.6, rnd.NextDouble() * Math.Tau));
        }
        // strands hanging from the bottom, each ending in a light (some with one more on the way)
        double y0 = pill.Bottom + 2;
        for (double x = pill.Left + pill.Height * 0.6; !NoStrands && x < pill.Right - pill.Height * 0.5; x += 34 + rnd.NextDouble() * 18)
        {
            double len = 14 + rnd.NextDouble() * 30;
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                for (int s = 0; s < 2; s++)
                {
                    ctx.BeginFigure(new Point(x, y0), false, false);
                    for (double y = 0; y <= len; y += 1.5)
                        ctx.LineTo(new Point(x + 1.0 * Math.Sin(y / 3 + s * Math.PI) + 1.5 * Math.Sin(y / len * Math.PI), y0 + y), true, true);
                }
            }
            geo.Freeze();
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(wire), 1.1), geo);
            var down = new Vector(0, 1);
            _lights.Add(new(new Point(x + 1.5 * Math.Sin(Math.PI), y0 + len + 3), down, Warm, 2.8, 1 + rnd.NextDouble() * 1.5, rnd.NextDouble() * Math.Tau));
            if (len > 30 && rnd.NextDouble() < 0.5)
                _lights.Add(new(new Point(x + 2, y0 + len * 0.5), down, Warm, 2.2, 1 + rnd.NextDouble() * 1.5, rnd.NextDouble() * Math.Tau));
        }
    }

    private void BuildTinsel(DrawingContext dc, List<(Point P, Vector N)> line, Rect pill)
    {
        // thousands of short golden needles sticking out every way from a rope just outside the edge
        var rnd = new Random(11);
        Color[] gold = [Color.FromRgb(0xB8, 0x7A, 0x1E), Color.FromRgb(0xE0, 0xA8, 0x38), Color.FromRgb(0xFF, 0xD2, 0x6A), Color.FromRgb(0xFF, 0xE9, 0xA8), Color.FromRgb(0x9A, 0x62, 0x14)];
        var groups = gold.Select(_ => new StreamGeometry()).ToArray();
        var ctxs = groups.Select(x => x.Open()).ToArray();
        for (int i = 0; i < line.Count; i++)
        {
            var (p, n) = line[i];
            var c = p + n * (3.5 + 0.8 * Math.Sin(i / 23.0));
            for (int k = 0; k < 6; k++)
            {
                double a = Math.Atan2(n.Y, n.X) + (rnd.NextDouble() * 2 - 1) * 1.9;
                double len = 3 + rnd.NextDouble() * 6;
                var d = new Vector(Math.Cos(a), Math.Sin(a));
                var from = c - d * (len * 0.25);
                var ctx = ctxs[rnd.Next(gold.Length)];
                ctx.BeginFigure(from, false, false);
                ctx.LineTo(from + d * len, true, false);
            }
        }
        foreach (var x in ctxs) x.Close();
        for (int k = 0; k < gold.Length; k++)
        {
            groups[k].Freeze();
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(gold[k]), 0.8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, groups[k]);
        }
        for (int i = 5; i < line.Count; i += 22)
        {
            var (p, n) = line[i];
            _lights.Add(new(p + n * (3 + rnd.NextDouble() * 3), n, Color.FromRgb(0xFF, 0xD8, 0x80), 1.8, 2 + rnd.NextDouble() * 3, rnd.NextDouble() * Math.Tau));
        }
        // a few short drops along the bottom
        var wire = Color.FromRgb(0x6A, 0x50, 0x20);
        for (double x = pill.Left + pill.Height * 0.8; x < pill.Right - pill.Height * 0.6; x += 46 + rnd.NextDouble() * 20)
        {
            double len = 6 + rnd.NextDouble() * 8, y0 = pill.Bottom + 5;
            dc.DrawLine(new Pen(new SolidColorBrush(wire), 1), new Point(x, y0), new Point(x, y0 + len));
            _lights.Add(new(new Point(x, y0 + len + 3), new Vector(0, 1), Warm, 2.4, 1 + rnd.NextDouble(), rnd.NextDouble() * Math.Tau));
        }
    }

    private static readonly Color[] Classic =
    [
        Color.FromRgb(0xFF, 0x3B, 0x3B), Color.FromRgb(0x34, 0xD1, 0x5A), Color.FromRgb(0xFF, 0xC9, 0x3C),
        Color.FromRgb(0x3A, 0x8D, 0xFF), Color.FromRgb(0xFF, 0x8A, 0x2A),
    ];

    private void BuildBulbs(DrawingContext dc, List<(Point P, Vector N)> line)
    {
        Wire(dc, line, 2.5, 3, 70, Color.FromRgb(0x24, 0x4A, 0x2C), !Docked);
        var rnd = new Random(3);
        int c = 0;
        for (int i = 12; i < line.Count; i += 36)
        {
            var (p, n) = line[i];
            _lights.Add(new(p + n * (2.5 + 3 * Math.Sin(i / 70.0 * Math.Tau)), n, Classic[c++ % Classic.Length], 1, 0.8 + rnd.NextDouble() * 0.8, rnd.NextDouble() * Math.Tau));
        }
    }

    private void BuildStars(DrawingContext dc, List<(Point P, Vector N)> line)
    {
        Wire(dc, line, 2.5, 2.2, 80, Color.FromRgb(0x5A, 0x4A, 0x36), !Docked);
        var rnd = new Random(5);
        int k = 0;
        for (int i = 14; i < line.Count; i += 40)
        {
            var (p, n) = line[i];
            _lights.Add(new(p + n * (2.5 + 2.2 * Math.Sin(i / 80.0 * Math.Tau)), n, Color.FromRgb(0xFF, 0xD0, 0x50), k++ % 2 == 0 ? 6.2 : 4.6, 0.6 + rnd.NextDouble() * 0.9, rnd.NextDouble() * Math.Tau));
        }
    }

    // ---------------------------------------------------------------- drawing

    private static Brush Solid(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private static readonly Brush Socket = Solid(Color.FromRgb(0x2A, 0x26, 0x22));
    private static readonly Brush Core = Solid(Color.FromRgb(0xFF, 0xF6, 0xDC));

    protected override void OnRender(DrawingContext dc)
    {
        if (_kind.Length == 0 || ActualWidth <= 0) return;
        var size = new Size(ActualWidth, ActualHeight);
        if (size != _builtFor || Docked != _builtDocked) { _builtFor = size; _builtDocked = Docked; Build(); }
        if (_still != null) dc.DrawDrawing(_still);
        foreach (var l in _lights)
        {
            double b = Still ? 0.9 : _glowElsewhere ? 0.75 : 0.62 + 0.38 * Math.Sin(_t * l.Speed + l.Phase);
            switch (_kind)
            {
                case "bulbs": DrawBulb(dc, l, b, !_glowElsewhere); break;
                case "stars": DrawStar(dc, l, b, !_glowElsewhere); break;
                default:
                    if (!_glowElsewhere) GlowAt(dc, l.Color, b, l.At, l.Size * 4.2);
                    dc.DrawEllipse(Socket, null, l.At - l.Out * (l.Size * 0.9), l.Size * 0.55, l.Size * 0.55);
                    dc.DrawEllipse(Core, null, l.At, l.Size * (0.75 + 0.25 * b), l.Size * (0.75 + 0.25 * b));
                    break;
            }
        }
    }

    /// <summary>
    /// A light's glow, as a ready-made picture with its strength built in (an ellipse with a radial gradient under
    /// an opacity layer for each light cost the island a third of its frames while it was pressed).
    /// </summary>
    private static void GlowAt(DrawingContext dc, Color c, double strength, Point at, double r) =>
        dc.DrawImage(Sprites.Glow(c, strength), new Rect(at.X - r, at.Y - r, r * 2, r * 2));

    private static readonly Geometry BulbShape = MakeDrop();

    /// <summary>A C9 bulb pointing along +y from its base at (0, 0): 12 long, 8 wide.</summary>
    private static Geometry MakeDrop()
    {
        var g = Geometry.Parse("M -2.2,0 L 2.2,0 C 4.6,2.5 4.4,8.5 0,12.4 C -4.4,8.5 -4.6,2.5 -2.2,0 Z");
        g.Freeze();
        return g;
    }

    private static void DrawBulb(DrawingContext dc, Light l, double b, bool glow)
    {
        double angle = Math.Atan2(l.Out.Y, l.Out.X) * 180 / Math.PI - 90;
        var tip = l.At + l.Out * 8;
        if (glow) GlowAt(dc, l.Color, 0.35 + 0.65 * b, tip, 15);
        dc.PushTransform(new TranslateTransform(l.At.X, l.At.Y));
        dc.PushTransform(new RotateTransform(angle));
        var c = l.Color;
        var lit = Color.FromRgb((byte)Math.Min(255, c.R + 70 * b), (byte)Math.Min(255, c.G + 70 * b), (byte)Math.Min(255, c.B + 70 * b));
        dc.DrawGeometry(new LinearGradientBrush(lit, c, 90), null, BulbShape);
        dc.DrawRectangle(Solid(Color.FromRgb(0x1E, 0x3C, 0x24)), null, new Rect(-2.6, -2.4, 5.2, 3));
        dc.Pop(); dc.Pop();
    }

    private static readonly Dictionary<double, Geometry> Stars = [];

    private static Geometry Star(double r)
    {
        if (Stars.TryGetValue(r, out var g)) return g;
        var s = new StreamGeometry();
        using (var ctx = s.Open())
        {
            for (int i = 0; i < 10; i++)
            {
                double a = -Math.PI / 2 + i * Math.PI / 5, rr = i % 2 == 0 ? r : r * 0.45;
                var p = new Point(Math.Cos(a) * rr, Math.Sin(a) * rr);
                if (i == 0) ctx.BeginFigure(p, true, true); else ctx.LineTo(p, true, true);
            }
        }
        s.Freeze();
        Stars[r] = s;
        return s;
    }

    private static void DrawStar(DrawingContext dc, Light l, double b, bool glow)
    {
        if (glow) GlowAt(dc, l.Color, 0.4 + 0.6 * b, l.At, l.Size * 2.8);
        dc.PushTransform(new TranslateTransform(l.At.X, l.At.Y));
        dc.PushTransform(new RotateTransform(Math.Atan2(l.Out.Y, l.Out.X) * 180 / Math.PI + 90));
        var c = l.Color;
        var fill = new RadialGradientBrush(Color.FromRgb(0xFF, 0xF8, 0xD8), Color.FromRgb((byte)(c.R * (0.85 + 0.15 * b)), (byte)(c.G * (0.85 + 0.15 * b)), (byte)(c.B * 0.9)));
        dc.DrawGeometry(fill, new Pen(Solid(Color.FromRgb(0xC8, 0x8A, 0x20)), 0.5), Star(l.Size));
        dc.Pop(); dc.Pop();
    }

    /// <summary>Tests: how many lights it has and how bright the first one is now.</summary>
    internal (int Lights, double First) TestState => (_lights.Count, _lights.Count == 0 ? 0 : 0.62 + 0.38 * Math.Sin(_t * _lights[0].Speed + _lights[0].Phase));
}
