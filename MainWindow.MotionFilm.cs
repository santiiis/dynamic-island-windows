#if DEBUG
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Tests: the island's moments one after another, each checked and filmed — frames of this window only (drawn by
/// WPF into a picture, never taken from the screen), the glass off so that nothing behind the window is in them.
/// </summary>
public partial class MainWindow
{
    private bool? _testHover;
    private bool _testNoSound;
    private string _lastShapeKind = "";
    private Native.POINT? _testReachAt;

    private async Task RunMotionFilmAsync(string dir)
    {
        Settings.ReadOnly = true;
        Directory.CreateDirectory(dir);
        Island.IsHitTestVisible = false;   // the real mouse must not open or move it while filming
        _settings.ExpandOnHover = false;
        _settings.Reactive = true;
        _settings.LiteGraphics = false;
        _settings.Glass = false;
        ApplyGlass();
        await Task.Delay(3500);
        int failed = 0;
        void Check(string what, bool ok) { if (!ok) failed++; Log.Write($"motionfilm: {(ok ? "ok  " : "FAIL")} {what}"); }

        // frames of the window round the island as they are drawn, for a while; what is watched is read each frame
        async Task<List<double>> Film(string name, int ms, Func<double>? watch, Action act, double height = 240)
        {
            var frames = new List<(double T, BitmapSource Bmp)>();
            var seen = new List<double>();
            act();
            UpdateLayout();   // the window as the moment wants it (opening grows it first)
            var sw = System.Diagnostics.Stopwatch.StartNew();
            double w = Math.Min(Root.ActualWidth, 760), h = Math.Min(Root.ActualHeight, height);
            var crop = new Int32Rect((int)((Root.ActualWidth - w) / 2), 0, (int)w, (int)h);
            void OnFrame(object? s, EventArgs e)
            {
                if (watch != null) seen.Add(watch());
                var rtb = new RenderTargetBitmap((int)Root.ActualWidth, (int)Math.Max(h, 1), 96, 96, PixelFormats.Pbgra32);
                rtb.Render(Root);
                var cut = new CroppedBitmap(rtb, crop);
                cut.Freeze();
                frames.Add((sw.Elapsed.TotalMilliseconds, cut));
            }
            CompositionTarget.Rendering += OnFrame;
            await Task.Delay(ms);
            CompositionTarget.Rendering -= OnFrame;
            var folder = Path.Combine(dir, name);
            Directory.CreateDirectory(folder);
            var times = new System.Text.StringBuilder();
            for (int i = 0; i < frames.Count; i++)
            {
                // on a dark card: the island's own see-through parts show as they would on a dark desktop
                var card = new DrawingVisual();
                using (var dc = card.RenderOpen())
                {
                    dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x2A, 0x2F, 0x3A)), null, new Rect(0, 0, crop.Width, crop.Height));
                    dc.DrawImage(frames[i].Bmp, new Rect(0, 0, crop.Width, crop.Height));
                }
                var flat = new RenderTargetBitmap(crop.Width, crop.Height, 96, 96, PixelFormats.Pbgra32);
                flat.Render(card);
                CaptureService.SavePng(flat, Path.Combine(folder, $"{i:0000}.png"));
                times.AppendLine(frames[i].T.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
            }
            File.WriteAllText(Path.Combine(folder, "times.txt"), times.ToString());
            Log.Write($"motionfilm: {name}: {frames.Count} frames in {ms} ms");
            return seen;
        }
        Rect Body() => IslandShape.Data?.Bounds ?? Rect.Empty;

        TabHome.IsChecked = true;
        _pinnedOpen = false;
        SetMode(Mode.Compact);
        await Task.Delay(1200);
        var compact = TargetSize(Mode.Compact);

        // 1. out of a point
        var widths = await Film("1-emerge", 1100, () => Island.Width, Emerge);
        Check($"emerge: from a point ({widths.Take(3).DefaultIfEmpty(0).Min():0} px wide at first) to the pill ({Island.ActualWidth:0} of {compact.Width:0})",
              widths.Count > 3 && widths.Take(3).Min() < 40 && Math.Abs(Island.ActualWidth - compact.Width) < 3);

        // 2. open and fold: in stages, the page after the outline
        double opened = 0;
        var pageSeen = await Film("2-open", 1000, () => ExpandedView.Opacity, () => { _pinnedOpen = true; Expand(); }, height: 600);
        opened = pageSeen.Count > 2 ? pageSeen[1] : 1;
        Check($"open: the page waits for the outline (opacity {opened:0.00} in the first frames, {ExpandedView.Opacity:0.00} at the end)", opened < 0.3 && ExpandedView.Opacity > 0.95);
        await Film("3-fold", 900, null, () => { _pinnedOpen = false; SetMode(Mode.Compact); }, height: 600);
        await Task.Delay(400);

        // 3. two activities: the second one is pulled out into a bubble, and drawn back in
        _timer.SetDuration(TimeSpan.FromMinutes(5));
        _timer.Start();
        bool told = false;
        await Film("4-split", 1500, () =>
        {
            if (!told && _split.Value is > 0.25 and < 0.5 && IslandShape.Data is { } g)
            {
                told = true;
                var pg = PathGeometry.CreateFromGeometry(g);
                Log.Write($"motionfilm: split at {_split.Value:0.00}: {g.GetType().Name}, {pg.Figures.Count} figures " +
                          string.Join(" ", pg.Figures.Select(f => { var r = new PathGeometry([f]).Bounds; return $"[{r.X:0},{r.Y:0} {r.Width:0}x{r.Height:0}]"; })) + $", the pill {Island.Width:0}x{Island.Height:0}, shape {_lastShapeKind}");
            }
            return 0;
        }, UpdateLive);
        var b = Body();
        Check($"split: the bubble stands beside the pill (outline to {b.Right:0}, the pill {Island.ActualWidth:0} wide), the dots gone",
              b.Right > Island.ActualWidth + MotionSpec.SplitGap + Island.ActualHeight * 0.8 && LiveDots.Visibility != Visibility.Visible && _splitFace?.IsVisible == true);
        // a new song with the music in the bubble: the player says "paused" for a moment and shows its own icon before
        // the song's cover — the bubble stays out, the icon never shows, the pill (the timer's) shows no cover or character
        var icon = OtherDemoArt(icon: true);
        var song = OtherDemoArt();
        bool apart = true, iconSeen = false, pillSeen = false;
        await Film("5-song-gap", 1800, () =>
        {
            apart &= _split.Target == 1;
            iconSeen |= ReferenceEquals(_lastArt, icon) || _splitArt?.Background is ImageBrush { ImageSource: var s } && ReferenceEquals(s, icon);
            pillSeen |= MiniArt.IsVisible || Eyes.IsVisible;
            return 0;
        }, async () =>
        {
            _demoMedia = _demoMedia! with { IsPlaying = false };
            UpdateMediaUi(); UpdateLive();
            await Task.Delay(300);
            _demoMedia = _demoMedia! with { IsPlaying = true, Title = "Следующая песня", Art = icon };
            UpdateMediaUi(); UpdateLive();
            await Task.Delay(250);
            _demoMedia = _demoMedia! with { Art = song };
            UpdateMediaUi(); UpdateLive();
        });
        Check($"song gap: the bubble stays out ({apart}), the player's icon never shows ({!iconSeen}), no cover or character flashes in the pill ({!pillSeen}), the song's cover in the end ({ReferenceEquals(_lastArt, song)})",
              apart && !iconSeen && !pillSeen && ReferenceEquals(_lastArt, song));
        await Film("5-split-swap", 900, null, SplitClicked);
        _tick.Stop();
        _timer.Reset();
        await Film("6-merge", 1100, null, UpdateLive);
        b = Body();
        Check($"merge: drawn back in (outline to {b.Right:0}, the pill {Island.ActualWidth:0})", b.Right <= Island.ActualWidth + 2);
        _tick.Start();
        await Task.Delay(600);

        // 4. a notification falls in as a drop
        bool room = !Vertical && !Attached && IslandTopMargin >= 6;
        var tops = await Film("7-drop", 1300, () => Body().Top, () => ShowToast("\uE8BD", "Новое сообщение", "Привет! Как дела?", ms: 1100));
        Check($"drop: falls on the island from above (highest {tops.DefaultIfEmpty(0).Min():0.0} px, room above {IslandTopMargin:0})", room ? tops.Min() < -2 : true);
        await Task.Delay(1500);

        // 5. the cursor over it: it leans towards it and grows a little; away, it comes back
        _tick.Stop();
        var right = Island.PointToScreen(new Point(Island.ActualWidth * 0.9, Island.ActualHeight / 2));
        _testHover = true;
        _testReachAt = new Native.POINT { X = (int)right.X, Y = (int)right.Y };
        var leans = await Film("8-hover", 800, () => IslandShift.X, () => UpdateReach(default));
        Check($"hover: leans to the cursor ({IslandShift.X:0.0} px) and grows ({IslandScale.ScaleX:0.000})", IslandShift.X > 2 && IslandShift.X <= MotionSpec.MagnetX + 0.5 && IslandScale.ScaleX > 1.02);
        _testHover = false;
        _testReachAt = new Native.POINT { X = -30000, Y = -30000 };
        await Film("9-unhover", 700, null, () => UpdateReach(default));
        Check($"unhover: back in place ({IslandShift.X:0.0} px, {IslandScale.ScaleX:0.000})", Math.Abs(IslandShift.X) < 0.3 && Math.Abs(IslandScale.ScaleX - 1) < 0.003);
        _testHover = null;
        _testReachAt = null;

        // 6. a press: down to 0.96 and back with a bounce
        var presses = await Film("10-press", 900, () => _press.Value, () =>
        {
            Squish(1 - 0.045 * LiquidK); _press.Use(MotionSpec.PressDown); _press.Target = MotionSpec.PressScale * 100; StartRendering();
            Dispatcher.InvokeAsync(async () => { await Task.Delay(130); Release(); Unsquish(1.6); });
        });
        Check($"press: to {presses.DefaultIfEmpty(100).Min():0.0} % and back past full ({presses.DefaultIfEmpty(100).Max():0.0} %)",
              presses.Min() is < 97.5 and > MotionSpec.PressScale * 100 - 0.3 && presses.Max() > 100);

        // 7. the clock's digits turn over like a drum (the music paused: its words would take the clock's place)
        _demoMedia = _demoMedia! with { IsPlaying = false };
        UpdateMediaUi();
        UpdateLive();
        await Task.Delay(400);
        _pillClock = "10:59";
        CompactTime.Text = "10:59";
        await Task.Delay(100);
        bool twinSeen = false;
        await Film("11-digits", 900, () => { twinSeen |= _drums.TryGetValue(CompactTime, out var d) && d.Layer.Children.Count == 6; return 0; }, () => SetPillClock("11:00"));
        bool gone = !_drums.TryGetValue(CompactTime, out var dd) || dd.Layer.Children.Count == 0 && Rolling(CompactTime).Length == 0;
        Check($"digits: three old ones roll out, three new ones in, on a layer (seen {twinSeen}), gone after ({gone})", twinSeen && gone);

        // 8. a ring of progress glides
        _liveRingAt.Snap(0.2);
        LiveRing.Data = RingGeometry(22, 2.5, 0.2);
        var rings = await Film("12-ring", 800, () => _liveRingAt.Value, () => SetRing(LiveRing, _liveRingAt, 22, 2.5, 0.8, glide: true));
        Check($"ring: glides from 0.2 to 0.8 ({rings.Count(v => v > 0.25 && v < 0.75)} frames between)", rings.Count(v => v > 0.25 && v < 0.75) >= 3 && Math.Abs(_liveRingAt.Value - 0.8) < 0.01);

        // 9. a new cover turns over, its colour glides
        _demoMedia = _demoMedia! with { IsPlaying = true };
        UpdateMediaUi();
        await Task.Delay(500);
        bool edgeOn = false;
        await Film("13-cover", 1500, () => { if (MiniArt.RenderTransform is ScaleTransform st && st.ScaleX < 0.2) edgeOn = true; return 0; }, () =>
        {
            _demoMedia = _demoMedia! with { Title = "Другая песня", Art = OtherDemoArt() };
            UpdateMediaUi();
        });
        Check($"cover: turned over to the new one (edge-on seen {edgeOn}, shown {MiniArt.IsVisible})", edgeOn || !MiniArt.IsVisible);

        // 10. a refusal: a short shake
        var shakes = await Film("14-shake", 900, () => _shake.Value, Shake);
        Check($"shake: {shakes.DefaultIfEmpty(0).Max():0.0} px each way, still after ({_shake.Value:0.00})", shakes.Max() > 3 && shakes.Max() < 12 && Math.Abs(_shake.Value) < 0.2);
        _tick.Start();

        // at rest nothing is drawn
        _demoMedia = _demoMedia! with { IsPlaying = false };
        UpdateMediaUi();
        await Task.Delay(4000);   // the music keeps its place 1.5 s first (a gap between songs?)
        long before = _islandFrames;
        await Task.Delay(1500);
        Check($"rest: no frames in 1.5 s ({_islandFrames - before})", _islandFrames - before == 0);

        // what it costs: % of one core and frames drawn a second, for a few seconds each
        // (frames are not counted by hooking WPF's own: a handler on it makes it draw every frame, the cost with it)
        var costs = new Dictionary<string, List<double>>();
        async Task Cost(string what)
        {
            await Task.Delay(1500);
            using var me = System.Diagnostics.Process.GetCurrentProcess();
            var c0 = me.TotalProcessorTime; long f0 = _islandFrames; var sw = System.Diagnostics.Stopwatch.StartNew();
            await Task.Delay(5000);
            me.Refresh();
            double wall = sw.Elapsed.TotalMilliseconds, pct = (me.TotalProcessorTime - c0).TotalMilliseconds / wall * 100;
            (costs.TryGetValue(what, out var l) ? l : costs[what] = []).Add(pct);
            Log.Write($"motionfilm: cost, {what}: {pct:0.0}% of one core, island frames {(_islandFrames - f0) * 1000 / wall:0}/s, window {Width:0}x{Height:0} (sound followed: {_viz.Running})");
        }
        await Cost("at rest (music paused)");
        _demoMedia = _demoMedia! with { IsPlaying = true };
        UpdateMediaUi();
        await Cost("music playing, the bars on the pill");
        if (_viz.Running)
        {
            // something is really playing on the PC: the bars follow it; the same without following, to tell the capture's share
            _testNoSound = true;
            VizControl();
            await Cost("music playing, the bars by their own pattern");
            _testNoSound = false;
            VizControl();
        }
        _demoMedia = _demoMedia! with { IsPlaying = false };
        UpdateMediaUi();
        _timer.SetDuration(TimeSpan.FromMinutes(30));
        _timer.Start();
        UpdateLive();
        for (int round = 1; round <= 3; round++)
        {
            _settings.Atelier.Remove("clock.roll");
            await Cost("a timer in the pill, its digits rolling each second");
            _settings.Atelier["clock.roll"] = "0";
            await Cost("a timer in the pill, the digits not rolling");
        }
        _settings.Atelier.Remove("clock.roll");
        foreach (var (what, l) in costs.Where(c => c.Value.Count > 1))
            Log.Write($"motionfilm: cost on average, {what}: {l.Average():0.0}% of one core (from {string.Join(", ", l.Select(v => v.ToString("0.0")))})");
        _timer.Reset();
        UpdateLive();

        Log.Write($"motionfilm: outline with the bubble or drop: {_momentsMs / Math.Max(1, _momentsCalls):0.000} ms a frame on average, at most {_momentsMax:0.000} ms ({_momentsCalls} frames)");
        Log.Write(failed == 0 ? "motionfilm: all ok" : $"motionfilm: {failed} FAILED");
        Application.Current.Shutdown();
    }

    /// <summary>A cover other than the demo's; icon: a player's own picture (a red circle on white).</summary>
    private static BitmapImage OtherDemoArt(bool icon = false)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            if (icon)
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 200, 200));
                dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xFF, 0x00, 0x33)), null, new Point(100, 100), 70, 70);
            }
            else
            {
                dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x30, 0xD1, 0x58), Color.FromRgb(0x0A, 0x84, 0xFF), 45), null, new Rect(0, 0, 200, 200));
                dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)), null, new Point(70, 80), 40, 40);
            }
        }
        var rtb = new RenderTargetBitmap(200, 200, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        var ms = new MemoryStream();
        enc.Save(ms);
        ms.Position = 0;
        var img = new BitmapImage();
        img.BeginInit();
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.StreamSource = ms;
        img.EndInit();
        img.Freeze();
        return img;
    }
}
#endif
