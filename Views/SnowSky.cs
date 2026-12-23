using System.Windows;

namespace DynamicIsland.Views;

/// <summary>
/// The New Year snowfall over a screen, whoever draws it (<see cref="Direct3DSnowfall"/> on the graphics card,
/// <see cref="SnowfallWindow"/> where that can't be had). It lies just above the wallpaper, under every program's
/// window, lets every click through and never takes the keyboard.
/// </summary>
public interface ISnowfall
{
    /// <summary>The screen it covers, in DIPs.</summary>
    Rect Monitor { get; }
    /// <summary>How many flakes, 1 = the usual ("light" snowfall: half).</summary>
    double Density { get; set; }
    /// <summary>How often it is stepped (ms).</summary>
    int FrameMs { get; }
    /// <summary>A near flake reached this point (screen DIPs, with its size): true when the island took it.</summary>
    Func<Point, double, bool>? Land { get; set; }
    /// <summary>The island's box on the screen (DIPs): only flakes inside it are offered to <see cref="Land"/>.</summary>
    Rect Island { get; set; }
    /// <summary>Left out of screenshots and recordings together with the island.</summary>
    bool HideFromCapture { get; set; }
    IntPtr Handle { get; }
    bool IsVisible { get; }
    event EventHandler Closed;
    void Show();
    void Hide();
    void Close();
    /// <summary>Another screen (the island moved there): the snow goes along.</summary>
    void MoveTo(Rect monitor);
    /// <summary>Down to just above the desktop, under every program's window (called now and then).</summary>
    void KeepOnDesktop();
    /// <summary>Moves the snow on by dt seconds and shows it.</summary>
    void Step(double dt);
    /// <summary>Tests: flakes in the air, and how many of them are near enough to land.</summary>
    (int Flakes, int Near) TestState { get; }
}

/// <summary>
/// The flakes themselves: three depths (far ones small, faint and slow, near ones bigger, with a few six-pointed
/// crystals) drifting in a soft wind; the near two depths land on the island when they reach its top. A flake is a
/// few numbers, and where it is follows from the time alone (<see cref="At"/>): the same sum handed to Windows'
/// composition moves the snow on every frame of the screen with nothing for Atoll to do. Pure: no drawing here.
/// </summary>
public sealed class SnowSky
{
    /// <summary>A six-pointed crystal on a unit circle: each arm with two little branches (pairs of points to join).</summary>
    public static IEnumerable<(Point A, Point B)> CrystalLines()
    {
        for (int i = 0; i < 6; i++)
        {
            double a = i * Math.PI / 3;
            Vector d = new(Math.Cos(a), Math.Sin(a)), n = new(-d.Y, d.X);
            yield return (new Point(0, 0), (Point)d);
            var b = (Point)(d * 0.55);
            yield return (b + n * 0.28 + d * 0.18, b);
            yield return (b, b - n * 0.28 + d * 0.18);
        }
    }

    /// <summary>
    /// X0: where it started across (one round of the screen's width further, so the sums stay positive); Y0: how far
    /// it had fallen at time 0; Shift: how far across it moves on for each fall (it doesn't come down the same line twice).
    /// </summary>
    public struct Flake { public double X0, Y0, Vy, Shift, Sway, SwayW, Phase, Size, Spin0; public int Depth; public bool Crystal; public int Born; }

    public readonly List<Flake> Flakes = [];
    private readonly Random _rnd = new();
    private int _born;
    private Size _screen;
    private bool _filled;

    // all of it comes round again after Period seconds exactly (every speed and every turn a whole number of rounds in
    // it): the compositor's clock runs from 0 to Period and over again, so its float sums never lose their precision
    public const double Period = 600;
    /// <summary>A flake starts this far above the screen, goes this far below it, and wraps round this far to its sides.</summary>
    public const double Above = 40, Below = 10, Side = 30;
    // the wind of before (two slow turns), crystals' spin
    public static readonly double WindW1 = Turns(11), WindW2 = Turns(35), SpinW = Turns(57);
    public static readonly double WindA1 = 14 / WindW1, WindA2 = 6 / WindW2;
    private static double Turns(int n) => 2 * Math.PI * n / Period;

    /// <summary>One fall, top to bottom (DIP).</summary>
    public double Span => _screen.Height + Above + Below;
    /// <summary>What a flake wraps round across (DIP).</summary>
    public double Wrap => _screen.Width + 2 * Side;

    /// <summary>The wind carries the near ones further.</summary>
    public static double DepthWind(int depth) => 0.45 + depth * 0.3;
    /// <summary>How far the wind has blown by time t.</summary>
    public static double Wind(double t) => -WindA1 * Math.Cos(WindW1 * t) - WindA2 * Math.Cos(WindW2 * t + 1.3);

    /// <summary>Where the flake is at time t (seconds, 0..Period), on the screen (DIP).</summary>
    public (double X, double Y) At(in Flake f, double t) => At(f, t, Span, Wrap);

    /// <summary>The same for a screen whose fall and width were these (the snowfall's drawing thread keeps its own copy).</summary>
    public static (double X, double Y) At(in Flake f, double t, double span, double wrap)
    {
        double s = f.Y0 + f.Vy * t;
        double x = Mod(f.X0 + Math.Floor(s / span) * f.Shift + DepthWind(f.Depth) * Wind(t) + f.Sway * Math.Sin(f.SwayW * t + f.Phase), wrap) - Side;
        return (x, Mod(s, span) - Above);
    }

    /// <summary>A crystal's turn at time t.</summary>
    public static double Spin(in Flake f, double t) => f.Spin0 + SpinW * t;

    private static double Mod(double a, double m) => a - Math.Floor(a / m) * m;

    public void Clear()
    {
        Flakes.Clear();
        _filled = false;
    }

    private Flake NewFlake(double t, bool anywhere)
    {
        // more far flakes than near ones; the near ones are bigger and fall faster
        double r = _rnd.NextDouble();
        int depth = r < 0.5 ? 0 : r < 0.85 ? 1 : 2;
        double size = depth switch { 0 => 1.5 + _rnd.NextDouble() * 1.1, 1 => 2.4 + _rnd.NextDouble() * 1.6, _ => 3.6 + _rnd.NextDouble() * 2.4 };
        bool crystal = depth == 2 && _rnd.NextDouble() < 0.3;
        if (crystal) size = 6 + _rnd.NextDouble() * 4;
        double vy = depth switch { 0 => 18 + _rnd.NextDouble() * 12, 1 => 30 + _rnd.NextDouble() * 18, _ => 46 + _rnd.NextDouble() * 24 };
        // falls a whole number of times in a period; on each fall a golden step across, back where it began after them all
        int falls = Math.Max(1, (int)Math.Round(vy * Period / Span));
        int step = Math.Max(1, (int)Math.Round(falls * 0.618));
        double w = 0.8 + depth * 0.2;
        var f = new Flake
        {
            Depth = depth, Size = size, Crystal = crystal, Born = ++_born,
            Vy = falls * Span / Period,
            Shift = Wrap * step / falls,
            SwayW = Turns((int)Math.Round(w * Period / (2 * Math.PI))),
            Sway = (6 + depth * 4) / w,
            Phase = _rnd.NextDouble() * 2 * Math.PI,
            Spin0 = _rnd.NextDouble() * 2 * Math.PI,
            X0 = Wrap * (1 + _rnd.NextDouble()),
        };
        // where on its fall it is now: anywhere (the screen fills at once), or just above the screen
        f.Y0 = Mod((anywhere ? _rnd.NextDouble() * Span : 0) - f.Vy * t, Span);
        return f;
    }

    /// <summary>
    /// The snow as it is at time t (seconds, 0..Period) over this screen (DIPs): as many flakes as the screen wants, and
    /// near ones over the island offered to land there (one that does starts again above the screen, a new flake).
    /// </summary>
    public void Step(double t, Rect monitor, double density, Rect island, Func<Point, double, bool>? land)
    {
        if (monitor.Size != _screen) { _screen = monitor.Size; Clear(); }
        int want = (int)Math.Clamp(_screen.Width * _screen.Height / 9500 * density, 20, 320);
        while (Flakes.Count < want) Flakes.Add(NewFlake(t, anywhere: !_filled));
        _filled = true;
        if (Flakes.Count > want) Flakes.RemoveRange(want, Flakes.Count - want);
        if (island.IsEmpty || land == null) return;
        for (int i = 0; i < Flakes.Count; i++)
        {
            if (Flakes[i].Depth == 0) continue;
            var (x, y) = At(Flakes[i], t);
            double sx = x + monitor.Left, sy = y + monitor.Top;
            if (sx >= island.Left && sx <= island.Right && sy >= island.Top - 10 && sy <= island.Bottom && land(new Point(sx, sy), Flakes[i].Size))
                Flakes[i] = NewFlake(t, anywhere: false);
        }
    }

    public (int Flakes, int Near) TestState => (Flakes.Count, Flakes.Count(f => f.Depth > 0));
}
