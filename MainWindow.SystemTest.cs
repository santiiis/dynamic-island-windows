#if DEBUG
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Tests of stage 4: the motion setting and Windows' switches, no flicker as things change around the island, nothing
/// left behind after many moments. Frames of this window only, drawn by WPF; the glass over made-up stripes, never
/// over the screen.
/// </summary>
public partial class MainWindow
{
    private static byte[] Stripes(int w, int h, bool light)
    {
        var px = new byte[w * h * 4];
        Color[] bars = light
            ? [Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0xF2, 0xE6, 0xC8), Color.FromRgb(0xD8, 0xEC, 0xFF)]
            : [Color.FromRgb(0x10, 0x12, 0x18), Color.FromRgb(0x2A, 0x1C, 0x3A), Color.FromRgb(0x0C, 0x2A, 0x30)];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var c = bars[(x / 22) % bars.Length];
                int i = (y * w + x) * 4;
                px[i] = c.B; px[i + 1] = c.G; px[i + 2] = c.R;
            }
        return px;
    }

    private sealed record Frame(double T, double Lum, double Cover, BitmapSource Bmp)
    {
        public string Info = "";
    }

    /// <summary>The island's band of the window as drawn: the mean brightness (over black) and the share that is solid.</summary>
    private Frame TakeFrame(double t)
    {
        // laid out first, as it will be drawn: taken in the middle of a frame, a size set this frame would not show yet
        // while an opacity set with it would (a blink that never reaches the screen)
        Root.UpdateLayout();
        double w = Math.Min(Root.ActualWidth, 760), h = Math.Min(Root.ActualHeight, 200);
        var rtb = new RenderTargetBitmap((int)Math.Max(1, Root.ActualWidth), (int)Math.Max(1, h), 96, 96, PixelFormats.Pbgra32);
        rtb.Render(Root);
        var cut = new CroppedBitmap(rtb, new Int32Rect((int)((Root.ActualWidth - w) / 2), 0, (int)Math.Max(1, w), (int)Math.Max(1, h)));
        cut.Freeze();
        int stride = cut.PixelWidth * 4;
        var px = new byte[stride * cut.PixelHeight];
        cut.CopyPixels(px, stride, 0);
        double lum = 0; int solid = 0, n = px.Length / 4;
        for (int i = 0; i < px.Length; i += 4)
        {
            lum += 0.0722 * px[i] + 0.7152 * px[i + 1] + 0.2126 * px[i + 2];
            if (px[i + 3] > 200) solid++;
        }
        return new Frame(t, lum / Math.Max(1, n), solid / (double)Math.Max(1, n), cut)
        {
            Info = $"island {Island.ActualWidth:0.0}x{Island.ActualHeight:0.0}, w {_w.Value:0.0}→{_w.Target:0.0}, outline {IslandShape.Data?.Bounds.Width:0.0}, rendering {_rendering}; " +
                   $"glass covers {_frostCovers}, front {_frostFront}, layers at {System.Windows.Controls.Canvas.GetLeft(Frost):0.0}/{Frost.Width:0.0} o{Frost.Opacity:0.00}, {System.Windows.Controls.Canvas.GetLeft(FrostNext):0.0}/{FrostNext.Width:0.0} o{FrostNext.Opacity:0.00}, lens {FrostLens.Width:0.0}"
        };
    }

    /// <summary>What still moves (the island draws frames while anything does).</summary>
    private string Moving()
    {
        var list = new List<string>();
        foreach (var (name, s) in new (string, Spring)[] { ("w", _w), ("h", _h), ("r", _r), ("y", _y), ("press", _press), ("sx", _sx), ("sy", _sy), ("skew", _skew), ("reach", _reach),
                     ("lean", _lean), ("hover", _hover), ("magX", _magX), ("magY", _magY), ("shake", _shake), ("split", _split), ("ring", _liveRingAt), ("timer ring", _timerRingAt), ("glow", _lensGlow) })
            if (!s.IsSettled) list.Add($"{name} {s.Value:0.###}→{s.Target:0.###}");
        if (_ripple > 0) list.Add($"ripple {_ripple:0.###}");
        if (_audioLevel > 0) list.Add($"sound {_audioLevel:0.###}");
        if (_dropFalling) list.Add("drop");
        return list.Count == 0 ? "nothing" : string.Join(", ", list);
    }

    /// <summary>
    /// The worst blink in a run of frames: one to three frames unlike those before and after them, all the same way,
    /// while before and after agree (a jump that comes back). A change that stays, a fade, a slow wobble are not one.
    /// Sizes: brightness in 0…255, cover as a share of what it was.
    /// </summary>
    internal static (int At, double Lum, double Cover) WorstBlink(IReadOnlyList<(double Lum, double Cover)> f)
    {
        (int At, double Lum, double Cover) worst = (-1, 0, 0);
        for (int i = 1; i < f.Count - 1; i++)
            for (int len = 1; len <= 3 && i + len < f.Count; len++)
            {
                var (b, a) = (f[i - 1], f[i + len]);
                double lum = 0, cover = 0;
                if (Math.Abs(b.Lum - a.Lum) < 2)
                {
                    double lo = double.MaxValue, hi = double.MinValue;
                    for (int k = i; k < i + len; k++) { lo = Math.Min(lo, f[k].Lum - b.Lum); hi = Math.Max(hi, f[k].Lum - b.Lum); }
                    lum = lo > 0 ? lo : hi < 0 ? -hi : 0;
                }
                double base0 = Math.Max(1e-6, Math.Max(b.Cover, a.Cover));
                if (Math.Abs(b.Cover - a.Cover) / base0 < 0.03)
                {
                    double lo = double.MaxValue;
                    for (int k = i; k < i + len; k++) lo = Math.Min(lo, (b.Cover - f[k].Cover) / base0);
                    cover = Math.Max(0, lo);
                }
                if (lum > worst.Lum) worst = (i, lum, Math.Max(cover, worst.Cover));
                if (cover > worst.Cover) worst = (worst.At < 0 ? i : worst.At, worst.Lum, cover);
            }
        return worst;
    }

    private async Task RunSystemTestAsync(string dir)
    {
        Settings.ReadOnly = true;
        Directory.CreateDirectory(dir);
        Island.IsHitTestVisible = false;
        _settings.ExpandOnHover = false;
        _settings.LiteGraphics = null;
        _settings.LiquidWaves = true;
        bool light = true;
        _frostTestBackdrop = (w, h) => Stripes(w, h, light);
        ApplyThemePreset(BuiltInThemes.First(t => t.Id == "liquid"));
        _settings.MotionLevel = "full";
        ApplyMotionLevel();
        await Task.Delay(3000);
        int failed = 0;
        var results = Path.Combine(dir, "results.txt");
        File.WriteAllText(results, "");
        void Note(string line) { Log.Write("systemtest: " + line); File.AppendAllText(results, line + Environment.NewLine); }
        void Check(string what, bool ok) { if (!ok) failed++; Note($"{(ok ? "ok  " : "FAIL")} {what}"); }

        async Task<List<Frame>> Film(string name, int ms, Action act)
        {
            var frames = new List<Frame>();
            var sw = Stopwatch.StartNew();
            void OnFrame(object? s, EventArgs e) => frames.Add(TakeFrame(sw.Elapsed.TotalMilliseconds));
            CompositionTarget.Rendering += OnFrame;
            act();
            await Task.Delay(ms);
            CompositionTarget.Rendering -= OnFrame;
            var folder = Path.Combine(dir, name);
            Directory.CreateDirectory(folder);
            var times = new System.Text.StringBuilder();
            for (int i = 0; i < frames.Count; i++)
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(frames[i].Bmp));
                using (var fs = File.Create(Path.Combine(folder, $"{i:000}.png"))) enc.Save(fs);
                times.AppendLine($"{i:000} {frames[i].T:0} ms  lum {frames[i].Lum:0.0}  cover {frames[i].Cover:0.000}  {frames[i].Info}");
            }
            File.WriteAllText(Path.Combine(folder, "times.txt"), times.ToString());
            return frames;
        }

        // ---- no flicker: each change filmed, no blink in it
        async Task NoBlink(string name, Action act, int ms = 1200)
        {
            var frames = await Film(name, ms, act);
            var (at, lum, cover) = WorstBlink(frames.Select(f => (f.Lum, f.Cover)).ToList());
            Check($"{name}: no blink in {frames.Count} frames (worst: {lum:0.0} of brightness, {cover * 100:0}% of the island{(at >= 0 ? $" at frame {at}" : "")})",
                  frames.Count >= 5 && lum < 6 && cover < 0.15);
        }

        await NoBlink("1-theme-light", ToggleTheme);
        await NoBlink("2-theme-dark", ToggleTheme);
        await NoBlink("3-screens", OnScreensChanged);
        await NoBlink("4-resume", OnResumed);
        light = false;
        await NoBlink("5-backdrop-dark", () => CaptureFrost());
        await NoBlink("6-transparency-off", () => { Motion.TestNoTransparency = true; CheckSystemSettings(); });
        Check($"transparency off: a solid island (glass {IslandGlass}, liquid {LiquidGlass}, picture shown {FrostHost.IsVisible})", !IslandGlass && !LiquidGlass && !FrostHost.IsVisible);
        await NoBlink("7-transparency-on", () => { Motion.TestNoTransparency = false; CheckSystemSettings(); });
        await Task.Delay(800);
        Check($"transparency on: the glass is back (glass {IslandGlass}, liquid {LiquidGlass}, picture {_frostCovers})", IslandGlass && LiquidGlass && _frostCovers);

        await NoBlink("8-battery", () => { _testPower = (true, false, false); WatchBattery(); });
        Check($"on battery: the glass a level down (lens {LiquidGlass}, light {Lite}, picture {_frostCovers})", !LiquidGlass && !Lite && IslandGlass);
        await NoBlink("9-energy-saver", () => { _testPower = (true, true, false); WatchBattery(); });
        Check($"energy saver: light graphics ({Lite}), nothing wobbles ({!Liquid})", Lite && !Liquid);
        await NoBlink("10-plugged-in", () => { _testPower = (false, false, false); WatchBattery(); });
        await Task.Delay(800);
        Check($"plugged in: everything back (lens {LiquidGlass}, light {Lite})", LiquidGlass && !Lite);

        // ---- the motion setting
        Check($"expressive: springs overshoot (outline {OutlineSpring(MotionSpec.Width).Damping:0.0} < critical {2 * Math.Sqrt(OutlineSpring(MotionSpec.Width).Stiffness):0.0}), the jelly on ({Liquid})",
              OutlineSpring(MotionSpec.Width).Damping < 2 * Math.Sqrt(OutlineSpring(MotionSpec.Width).Stiffness) - 1 && Liquid);
        await NoBlink("11-calm", () => { _settings.MotionLevel = "calm"; ApplyMotionLevel(); });
        Check($"calm: no spring past its goal (outline {OutlineSpring(MotionSpec.Width).Damping:0.0}, press {_press.Damping:0.0} of {2 * Math.Sqrt(_press.Stiffness):0.0}), no jelly ({!Liquid}), level {Motion.Level}",
              Math.Abs(OutlineSpring(MotionSpec.Width).Damping - 2 * Math.Sqrt(OutlineSpring(MotionSpec.Width).Stiffness)) < 0.01
              && Math.Abs(_press.Damping - 2 * Math.Sqrt(_press.Stiffness)) < 0.01 && !Liquid && Motion.Calm && !Motion.Reduced);
        double peakW = 0, minScale = 1, target = 0;
        void Watch(object? s, EventArgs e) { peakW = Math.Max(peakW, _w.Value); minScale = Math.Min(minScale, Math.Min(_sx.Value, _sy.Value)); }
        CompositionTarget.Rendering += Watch;
        await Film("12-calm-emerge", 1200, () => { HideIsland(animate: false); ShowIsland(); target = _w.Target; });
        CompositionTarget.Rendering -= Watch;
        Check($"calm: comes out with no overshoot (widest {peakW:0.0} of {target:0.0}) and no stretch (least scale {minScale:0.000})", peakW <= target + 0.5 && minScale > 0.998);
        ShowToast("", "Уведомление", "Сдержанно", ms: 1500);
        Check($"calm: a notice comes without a falling drop ({!_dropFalling})", !_dropFalling);
        await Task.Delay(1800);
        await NoBlink("13-off", () => { _settings.MotionLevel = "off"; ApplyMotionLevel(); });
        Check($"off: least motion (reduced {Motion.Reduced}, the drum {DrumAllowed})", Motion.Reduced && !DrumAllowed);
        ShowToast("", "Уведомление", "Выкл", ms: 1500);
        Check($"off: no drop ({!_dropFalling})", !_dropFalling);
        await Task.Delay(1800);
        _settings.MotionLevel = "full"; ApplyMotionLevel();
        await NoBlink("14-windows-animations-off", () => { Motion.TestSystemReduced = true; CheckSystemSettings(); });
        TabSettings.IsChecked = true; _pinnedOpen = true; Expand(); await Task.Delay(1500);
        Check($"Windows' animations off: least motion whatever was chosen ({Motion.Reduced}), the choice shows Выкл and can't change ({MotionOff.IsChecked}, {!MotionChoice.IsEnabled}), says why ({MotionSystemNote.IsVisible})",
              Motion.Reduced && MotionOff.IsChecked == true && !MotionChoice.IsEnabled && MotionSystemNote.IsVisible);
        Motion.TestSystemReduced = false; CheckSystemSettings();
        await Task.Delay(400);
        Check($"Windows' animations on: the choice is back ({MotionFull.IsChecked}, {MotionChoice.IsEnabled}, note {MotionSystemNote.IsVisible})",
              !Motion.Reduced && MotionFull.IsChecked == true && MotionChoice.IsEnabled && !MotionSystemNote.IsVisible);
        _pinnedOpen = false; SetMode(Mode.Compact);
        await Task.Delay(1500);

        // ---- nothing left behind: many moments, then what the process holds
        using var me = Process.GetCurrentProcess();
        async Task<(long Mb, int Handles, int Gdi, int User)> Held()
        {
            await Task.Delay(1500);
            for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
            me.Refresh();
            var h = me.Handle;
            return (GC.GetTotalMemory(true) / 1048576, me.HandleCount, (int)Native.GetGuiResources(h, 0), (int)Native.GetGuiResources(h, 1));
        }
        // each kind of moment on its own, 60 times (after 10 to fill caches), and as long doing nothing: what each leaves
        var kinds = new (string Name, Func<int, Task> Once)[]
        {
            ("nothing", async i => await Task.Delay(200)),
            ("songs", async i => { _demoMedia = _demoMedia! with { IsPlaying = true, Title = "Песня " + i, Art = OtherDemoArt(icon: i % 2 == 0) }; UpdateMediaUi(); await Task.Delay(200); }),
            ("timers", async i => { _timer.SetDuration(TimeSpan.FromMinutes(5)); _timer.Start(); UpdateLive(); await Task.Delay(100); _timer.Reset(); UpdateLive(); await Task.Delay(100); }),
            ("notices", async i => { ShowToast("\uE7E7", "Уведомление " + i, null, ms: 150); await Task.Delay(200); }),
            ("openings", async i => { _pinnedOpen = true; Expand(); await Task.Delay(100); _pinnedOpen = false; SetMode(Mode.Compact); await Task.Delay(100); }),
            ("themes", async i => { ToggleTheme(); await Task.Delay(100); ToggleTheme(); await Task.Delay(100); }),
        };
        bool leaks = false;
        foreach (var (name, once) in kinds)
        {
            for (int i = 0; i < 10; i++) await once(i);
            var a = await Held();
            for (int i = 0; i < 60; i++) await once(i);
            var b = await Held();
            bool ok = b.Mb - a.Mb <= 4 && b.Handles - a.Handles <= 12 && b.Gdi - a.Gdi <= 4 && b.User - a.User <= 4;
            leaks |= !ok;
            Note($"{(ok ? "    " : "LEAK")} 60 × {name}: memory {a.Mb}→{b.Mb} MB, handles {a.Handles}→{b.Handles}, GDI {a.Gdi}→{b.Gdi}, USER {a.User}→{b.User}");
        }
        Check("nothing left behind by songs, timers, notices, openings, theme changes", !leaks);
        _demoMedia = _demoMedia! with { IsPlaying = false };
        UpdateMediaUi();
        await Task.Delay(5000);   // the music keeps its place 1.5 s (a gap between songs?), then the island folds and settles
        long f0 = _islandFrames;
        await Task.Delay(1500);
        Check($"after them, at rest: no frames ({_islandFrames - f0}: {Moving()}), no drum layers left ({_drums.Values.Sum(d => d.Layer.Children.Count)})",
              _islandFrames - f0 == 0 && _drums.Values.All(d => d.Layer.Children.Count == 0));

        Note(failed == 0 ? "all ok" : $"{failed} FAILED");
        Application.Current.Shutdown();
    }

    /// <summary>
    /// --film-start: the first frames of the island as it starts, the glass over stripes whose first picture comes
    /// late (as the screen's does), into the folder; a blink there is logged.
    /// </summary>
    private void FilmStart(string dir)
    {
        Settings.ReadOnly = true;
        Directory.CreateDirectory(dir);
        _settings.Glass = true;
        _settings.Hidden = false;
        _settings.LiteGraphics = false;
        long born = Environment.TickCount64;
        _frostTestBackdrop = (w, h) => Environment.TickCount64 - born < 600 ? null! : Stripes(w, h, light: true);
        var frames = new List<Frame>();
        var sw = new Stopwatch();
        void OnFrame(object? s, EventArgs e)
        {
            if (!IsLoaded) return;
            sw.Start();
            if (sw.ElapsedMilliseconds < 2500) { frames.Add(TakeFrame(sw.Elapsed.TotalMilliseconds)); return; }
            CompositionTarget.Rendering -= OnFrame;
            var times = new System.Text.StringBuilder();
            for (int i = 0; i < frames.Count; i++)
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(frames[i].Bmp));
                using (var fs = File.Create(Path.Combine(dir, $"{i:000}.png"))) enc.Save(fs);
                times.AppendLine($"{i:000} {frames[i].T:0} ms  lum {frames[i].Lum:0.0}  cover {frames[i].Cover:0.000}");
            }
            File.WriteAllText(Path.Combine(dir, "times.txt"), times.ToString());
            var (at, lum, cover) = WorstBlink(frames.Select(f => (f.Lum, f.Cover)).ToList());
            bool ok = frames.Count >= 5 && lum < 6 && cover < 0.15;
            Log.Write($"filmstart: {(ok ? "ok  " : "FAIL")} the start: no blink in {frames.Count} frames (worst: {lum:0.0} of brightness, {cover * 100:0}% of the island{(at >= 0 ? $" at frame {at}" : "")}); first frame cover {frames.FirstOrDefault()?.Cover:0.000}");
            Application.Current.Shutdown();
        }
        CompositionTarget.Rendering += OnFrame;
    }
}
#endif
