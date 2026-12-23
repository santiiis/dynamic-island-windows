#if DEBUG
using System.Windows;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland;

public partial class MainWindow
{
    /// <summary>
    /// Test (--run snowmotiontest, with --cover): the snow lying on the island, frame by frame as it is shown, while
    /// the island opens and folds — it stays where it lies, no shaking back and forth (2.4.0 drew it moving with the
    /// island's edge and put it back fifteen times a second) — and while the island's top bends: pulled towards a
    /// cursor above it (a made-up one: the mouse is not touched) and rippling, the snow lies on the top as drawn.
    /// No pictures.
    /// </summary>
    private async Task RunSnowMotionTestAsync()
    {
        Settings.ReadOnly = true;
        Island.IsHitTestVisible = false; _settings.ExpandOnHover = false; NoClickOutside = true;
        _settings.YieldToCursor = false; _settings.PlacePerApp = false; _settings.FollowMonitor = false; _settings.LiteGraphics = false;
        _settings.Reactive = true; _settings.LiquidWaves = true;
        _desktopForTests = true;
        _fakeCursor = new Native.POINT { X = -20000, Y = -20000 };
        // still: a sung line changing the pill's width is not what is measured here
        if (_demoMedia != null) { _demoMedia = _demoMedia with { IsPlaying = false }; UpdateMediaUi(); }
        int fails = 0;
        void Check(string what, bool ok) { if (!ok) fails++; Log.Write($"snowmotiontest: {what}: {(ok ? "ok" : "FAIL")}"); }
        var scr = System.Windows.Forms.Screen.FromHandle(_hwnd).Bounds;
        double k = Dpi;
        _settings.Attach = ""; _settings.Docked = false; _settings.CenterX = (scr.Left + scr.Width / 2.0) / k; _settings.Top = scr.Top / k + 60;
        ApplyDock(animate: false); ClampPosition();
        _settings.NewYearMode = "on"; _settings.NewYearSnow = true; _settings.NewYearSnowfall = false; _settings.NewYearFrost = false;
        _settings.NewYearHats = false; _settings.Garland = "";
        ApplyNewYear();
        await Task.Delay(2500);
        SnowLayer.TestFill(6);
        async Task Idle() { for (int i = 0; i < 60 && _rendering; i++) await Task.Delay(50); await Task.Delay(300); }
        await Idle();

        // sampled first thing each frame, before the island moves on: what the last frame showed — the snow as it was
        // last drawn, where the island's transforms put it then, against the outline drawn then
        var centres = new List<(double Screen, double OnIsland)>();
        double worstOff = 0, mostBent = 0;
        int bentFrames = 0, frames = 0;
        string worstAt = "";
        bool track = false, lying = false;
        bool Inside(Geometry g, double x, double y) => g.FillContains(new Point(x, y), 0.001, ToleranceType.Absolute);   // (by default a quarter DIP off the edge counts as in)
        void Sample(object? s, EventArgs e)
        {
            if (!track && !lying) return;
            frames++;
            var (centre, under) = SnowLayer.TestDrawn;
            // on the screen, and from the middle of the outline drawn (the island's box is put on whole pixels, the
            // outline is not: as it grows, the island itself steps by half a pixel either way, the snow with it)
            if (track && centre is { } c)
            {
                double x = SnowLayer.TranslatePoint(c, Root).X;
                centres.Add((Left + x, x - Island.TranslatePoint(new Point(Island.Width / 2, 0), Root).X));
            }
            if (!lying || IslandShape.Data is not { } outline) return;
            // the snow's underside against the outline drawn: its top at the same place, found by where it begins
            double h = Island.ActualHeight, bent = 0;
            for (int i = 0; i < under.Count; i += 7)
            {
                var p = under[i];
                double lo = -45, hi = h / 2;
                if (Inside(outline, p.X, lo) || !Inside(outline, p.X, hi)) continue;
                for (int n = 0; n < 24; n++) { double mid = (lo + hi) / 2; if (Inside(outline, p.X, mid)) hi = mid; else lo = mid; }
                double off = Math.Abs(p.Y - hi);
                if (off > worstOff) { worstOff = off; worstAt = $"x {p.X:0.0}: snow at {p.Y:0.00}, top at {hi:0.00}"; }
                bent = Math.Max(bent, Math.Abs(hi));
            }
            mostBent = Math.Max(mostBent, bent);
            if (bent > 0.5) bentFrames++;
        }
        CompositionTarget.Rendering += Sample;
        try
        {
            // opened and folded: the handful stays where it lies
            track = true;
            _pinnedOpen = true; TabMusic.IsChecked = true; Expand();
            await Task.Delay(2200);
            _pinnedOpen = false; SetMode(Mode.Compact);
            await Task.Delay(2200);
            track = false;
            (double Path, double Jump, double Spread) Moves(Func<(double, double), double> of)
            {
                double path = 0, jump = 0;
                for (int i = 1; i < centres.Count; i++) { double d = Math.Abs(of(centres[i]) - of(centres[i - 1])); path += d; jump = Math.Max(jump, d); }
                return (path, jump, centres.Count == 0 ? 0 : centres.Max(of) - centres.Min(of));
            }
            var screen = Moves(c => c.Item1);
            var island = Moves(c => c.Item2);
            // nothing squeezes the island here (no cursor, no press): only snow landing or settling moves its middle a hair
            Check($"opened and folded: the snow stays where it lies on the island ({centres.Count} frames of {frames}: against the outline it moved {island.Path:0.00} DIP in all, at most {island.Jump:0.000} in a frame, over {island.Spread:0.00} DIP; on the screen {screen.Path:0.00} in all, at most {screen.Jump:0.000} in a frame, over {screen.Spread:0.00})",
                  centres.Count > 30 && island.Jump < 0.3 && island.Path < 5 && island.Spread < 1.5 && screen.Spread < 2);
            await Idle();

            // a cursor just above the snow: the top bulges up to it, the snow on it
            void Reset() { frames = 0; worstOff = 0; mostBent = 0; bentFrames = 0; worstAt = ""; }
            lying = true; Reset();
            var c0 = SnowLayer.TestDrawn.Centre ?? new Point(SnowLayer.ActualWidth / 2, 24);
            var above = SnowLayer.PointToScreen(new Point(c0.X, 24 - 40));
            _fakeCursor = new Native.POINT { X = (int)above.X, Y = (int)above.Y };
            await Task.Delay(1600);
            Check($"pulled up: the snow lies on the top as it bends ({frames} frames, the top up to {mostBent:0.0} DIP off straight in {bentFrames}; the snow at most {worstOff:0.000} DIP off it{(worstAt == "" ? "" : ", " + worstAt)})",
                  bentFrames > 10 && mostBent > 2 && worstOff < 0.1);
            _fakeCursor = new Native.POINT { X = -20000, Y = -20000 };
            Reset();
            await Task.Delay(1600);
            Check($"let go: back on the straight top with it ({frames} frames; the snow at most {worstOff:0.000} DIP off the top{(worstAt == "" ? "" : ", " + worstAt)})", worstOff < 0.1);
            await Idle();

            // a wave round the edge
            Reset();
            Kick(7);
            await Task.Delay(1500);
            Check($"rippling: the snow rides the wave ({frames} frames, the top up to {mostBent:0.00} DIP off straight in {bentFrames}; the snow at most {worstOff:0.000} DIP off it{(worstAt == "" ? "" : ", " + worstAt)})",
                  bentFrames > 5 && mostBent > 0.6 && worstOff < 0.1);
            lying = false;
        }
        finally { CompositionTarget.Rendering -= Sample; }

        Log.Write($"snowmotiontest: {(fails == 0 ? "all ok" : fails + " FAILED")}");
        Application.Current.Shutdown();
    }
}
#endif
