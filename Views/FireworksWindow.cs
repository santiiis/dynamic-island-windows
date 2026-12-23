using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland.Views;

/// <summary>
/// New Year fireworks over the whole screen for ~9 seconds: rockets rise from the island and burst into
/// coloured sparks that fall and fade. A transparent, click-through window that never takes the keyboard;
/// it closes itself. Frames only while it is up.
/// </summary>
public sealed class FireworksWindow : Window
{
    private struct Spark { public Point P; public Vector V; public Color C; public double Life, Age, Size; public bool Rocket; public double Fuse; }

    private sealed class Sky : FrameworkElement
    {
        public readonly List<Spark> Sparks = [];
        protected override void OnRender(DrawingContext dc)
        {
            foreach (var s in Sparks)
            {
                double a = s.Rocket ? 1 : Math.Clamp(1 - s.Age / s.Life, 0, 1);
                var c = s.C;
                dc.PushOpacity(a * 0.55);
                dc.DrawEllipse(Glow(c), null, s.P, s.Size * 4.5, s.Size * 4.5);
                dc.Pop();
                dc.PushOpacity(a);
                dc.DrawEllipse(Dot(c), null, s.P, s.Size, s.Size);
                if (s.Rocket) dc.DrawLine(Trail, s.P, s.P - s.V * 0.04);
                dc.Pop();
            }
        }
    }

    private static readonly Color[] Colors =
    [
        Color.FromRgb(0xFF, 0x4D, 0x4D), Color.FromRgb(0xFF, 0xC9, 0x3C), Color.FromRgb(0x4D, 0xD2, 0x6B),
        Color.FromRgb(0x4D, 0xA6, 0xFF), Color.FromRgb(0xC7, 0x7D, 0xFF), Color.FromRgb(0xFF, 0x8A, 0xD0), Color.FromRgb(0xFF, 0xFF, 0xFF),
    ];

    private static readonly Dictionary<Color, Brush> Glows = [], Dots = [];
    private static readonly Pen Trail = MakeTrail();
    private static Pen MakeTrail() { var p = new Pen(new SolidColorBrush(Color.FromArgb(0xA0, 0xFF, 0xE0, 0xA0)), 1.6); p.Freeze(); return p; }

    private static Brush Glow(Color c)
    {
        if (Glows.TryGetValue(c, out var b)) return b;
        var g = new RadialGradientBrush(Color.FromArgb(0xFF, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B)); g.Freeze();
        return Glows[c] = g;
    }

    private static Brush Dot(Color c)
    {
        if (Dots.TryGetValue(c, out var b)) return b;
        var d = new SolidColorBrush(Color.FromRgb((byte)((c.R + 255) / 2), (byte)((c.G + 255) / 2), (byte)((c.B + 255) / 2))); d.Freeze();
        return Dots[c] = d;
    }

    private readonly Sky _sky = new();
    private readonly Point _from;
    private readonly Random _rnd = new();
    private TimeSpan _last;
    private double _t, _nextRocket;
    private const double LaunchFor = 6.5, Total = 9.5;

    /// <summary>The show up now, if any: the midnight one and the Settings preview never run two at once.</summary>
    public static FireworksWindow? Current { get; private set; }

    /// <param name="monitor">The screen to cover, in DIPs.</param>
    /// <param name="from">Where the rockets start (the island), in DIPs.</param>
    public FireworksWindow(Rect monitor, Point from)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Left = monitor.Left; Top = monitor.Top; Width = monitor.Width; Height = monitor.Height;
        Title = "Atoll fireworks";
        Content = _sky;
        _from = new Point(from.X - monitor.Left, from.Y - monitor.Top);
        SourceInitialized += (_, _) =>
        {
            // click-through and never activated: whatever is under it keeps working
            var h = new WindowInteropHelper(this).Handle;
            Native.SetWindowLong(h, Native.GWL_EXSTYLE, Native.GetWindowLong(h, Native.GWL_EXSTYLE) | 0x20 | Native.WS_EX_TOOLWINDOW | 0x08000000);
        };
        Loaded += (_, _) => CompositionTarget.Rendering += OnFrame;
        Closed += (_, _) =>
        {
            CompositionTarget.Rendering -= OnFrame;
            if (Current == this) Current = null;
        };
        Current = this;
    }

    private void Launch()
    {
        double w = ActualWidth, h = ActualHeight;
        // up and out across the screen, bursting somewhere in its upper two thirds
        var target = new Point(w * (0.12 + _rnd.NextDouble() * 0.76), h * (0.12 + _rnd.NextDouble() * 0.45));
        double fuse = 0.9 + _rnd.NextDouble() * 0.5;
        var v = new Vector((target.X - _from.X) / fuse, (target.Y - _from.Y) / fuse - 0.5 * 120 * fuse);
        _sky.Sparks.Add(new Spark { P = _from, V = v, C = Color.FromRgb(0xFF, 0xE8, 0xB0), Size = 2.2, Rocket = true, Fuse = fuse, Life = fuse });
    }

    private void Burst(Point at)
    {
        var c = Colors[_rnd.Next(Colors.Length)];
        var c2 = _rnd.NextDouble() < 0.4 ? Colors[_rnd.Next(Colors.Length)] : c;
        int n = 70 + _rnd.Next(40);
        double speed = 150 + _rnd.NextDouble() * 120;
        for (int i = 0; i < n; i++)
        {
            // a full chrysanthemum, not a thin ring: most sparks near the full speed, some slower inside
            double a = i * Math.Tau / n + _rnd.NextDouble() * 0.15, sp = speed * (_rnd.NextDouble() < 0.7 ? 0.8 + _rnd.NextDouble() * 0.25 : 0.3 + _rnd.NextDouble() * 0.5);
            _sky.Sparks.Add(new Spark
            {
                P = at, V = new Vector(Math.Cos(a) * sp, Math.Sin(a) * sp), C = i % 2 == 0 ? c : c2,
                Life = 1.4 + _rnd.NextDouble() * 1.0, Size = 2.2 + _rnd.NextDouble() * 1.4,
            });
        }
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _last) return;
        double dt = _last == TimeSpan.Zero ? 1 / 60.0 : Math.Min((now - _last).TotalSeconds, 1 / 30.0);
        _last = now;
        _t += dt;
        if (_t < LaunchFor && _t >= _nextRocket)
        {
            Launch();
            if (_rnd.NextDouble() < 0.35) Launch();
            _nextRocket = _t + 0.32 + _rnd.NextDouble() * 0.35;
        }
        var list = _sky.Sparks;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            var s = list[i];
            s.Age += dt;
            if (s.Rocket)
            {
                s.V += new Vector(0, 120 * dt);
                s.P += s.V * dt;
                if (s.Age >= s.Fuse) { list.RemoveAt(i); Burst(s.P); continue; }
            }
            else
            {
                s.V *= 1 - 1.6 * dt;              // air drag
                s.V += new Vector(0, 90 * dt);   // gravity
                s.P += s.V * dt;
                if (s.Age >= s.Life) { list.RemoveAt(i); continue; }
            }
            list[i] = s;
        }
        _sky.InvalidateVisual();
        if (_t >= Total && list.Count == 0 || _t > Total + 3) Close();
    }

    /// <summary>Tests: sparks in the air and seconds since it began.</summary>
    internal (int Sparks, double T) TestState => (_sky.Sparks.Count, _t);
}
