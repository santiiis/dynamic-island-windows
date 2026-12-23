using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using DynamicIsland.Services;

namespace DynamicIsland;

public partial class MainWindow
{
    /// <summary>
    /// The island is changing shape, being pressed or dragged, or floating to a place: every frame should go to that
    /// now. The garland's twinkle, the season scene, the widgets and the periodic checks wait those few tenths of a
    /// second (measured with everything on: 35 frames a second opening without the wait, 44-50 with it).
    /// </summary>
    private bool Morphing
    {
        get
        {
            bool now = !TestNoGates && (!(_w.IsSettled && _h.IsSettled) || !_press.IsSettled || !_sx.IsSettled || !_sy.IsSettled || _dragging || _posActive);
            if (!now) { _morphSince = default; return false; }
            if (_morphSince == default) _morphSince = DateTime.UtcNow;
            // at most 1.5 s: whatever keeps it "moving" (music, a stuck drag), the widgets, the garland and the checks
            // never wait longer (in beta 1 a widget could stop changing altogether)
            return (DateTime.UtcNow - _morphSince).TotalSeconds < 1.5;
        }
    }
    private DateTime _morphSince;
    private static bool TestNoGates;
    /// <summary>Frames the island has drawn (at rest it draws none).</summary>
    private long _islandFrames;

    /// <summary>
    /// A drag of the island whose mouse-up never came (another window took the mouse, the island hid mid-drag): it
    /// ends as if let go. Otherwise it stayed "dragged" — redrawing without end, and everything waiting on it waited.
    /// </summary>
    private void EndLostDrag()
    {
        if (!_dragging) return;
        Log.Write("island: a drag lost its mouse-up, ended");
        _dragging = false;
        _pressed = false;
        _px.Use(MotionSpec.Glide); _py.Use(MotionSpec.Glide);
        _skew.Target = 0;
        _sx.Target = _sy.Target = 1;
        if (Island.IsMouseCaptured) Island.ReleaseMouseCapture();
        DropAt(default);
        StartRendering();
    }

    /// <summary>The slow tick (a second's checks) waits while the island moves and runs as soon as it is still.</summary>
    private bool _slowDue;

#if DEBUG
    /// <summary>
    /// Test (--run smoothbench [variant], with --cover): how smooth the island moves — opening, folding, switching
    /// tabs, a click on the pill — frame by frame, and where the UI thread's time goes meanwhile (layout and
    /// rendering, our own frame work, input, the rest), so a slow frame can be traced to what made it slow.
    /// "user+ab" takes one part out at a time, in turns ("user+ab+gates": the waits above on and off).
    /// </summary>
    private async Task RunSmoothBenchAsync(string variant)
    {
        var flags = variant.Split('+').Skip(1).ToHashSet();
        variant = variant.Split('+')[0];
        Settings.ReadOnly = true;
        Island.IsHitTestVisible = false; _settings.ExpandOnHover = false; NoClickOutside = true; _settings.LiteGraphics = false;
        // "mine": this computer's own look as it is (its glass may keep taking pictures of the screen behind the island)
        if (variant != "mine")
        {
            var theme = variant switch { "liquid" => "liquid", "plain" => "midnight", _ => "clear" };
            ApplyThemePreset(BuiltInThemes.First(t => t.Id == theme));
            _settings.Glass = variant != "plain";
        }
        _settings.CaptureHidden = false; ApplyCaptureExclusion(); ApplyGlass();
        if (variant is "user" or "nosnow" or "widgets" or "music" or "calm")
            foreach (var id in variant == "music" ? ["music"] : variant == "calm" ? ["weather", "month"] : new[] { "music", "weather", "month" }) AddWidget(id, pop: false);
        if (variant is "user" or "nosnow" or "newyear" or "garland" or "islandsnow")
        {
            _settings.NewYearMode = "on"; _settings.NewYearSnow = variant != "garland"; _settings.NewYearFrost = false; _settings.NewYearSnowfall = variant == "user";
            _settings.Garland = variant == "islandsnow" ? "" : "lights"; ApplyNewYear();
        }
        // "mine": the New Year as set in this computer's settings (snowfall, frost, garland), with snow on the island;
        // every window counts as the desktop, so the snowfall and the island's own flakes go whatever is open
        bool fall0 = _settings.NewYearSnowfall, frost0 = _settings.NewYearFrost, glass0 = _settings.Glass;
        var blur0 = FrostBlur.Effect;
        if (variant == "mine")
        {
            _desktopForTests = true;
            _settings.NewYearMode = "on"; _settings.NewYearSnow = true; ApplyNewYear();
        }
        await Task.Delay(6000);

        var busy = new Dictionary<DispatcherPriority, double>();
        var started = new Dictionary<DispatcherOperation, long>();
        DispatcherHookEventHandler begin = (_, e) => started[e.Operation] = System.Diagnostics.Stopwatch.GetTimestamp();
        DispatcherHookEventHandler end = (_, e) =>
        {
            if (!started.Remove(e.Operation, out var t0)) return;
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            busy[e.Operation.Priority] = busy.GetValueOrDefault(e.Operation.Priority) + ms;
        };
        var gaps = new List<double>();
        TimeSpan last = default;
        EventHandler frame = (_, e) =>
        {
            var t = ((RenderingEventArgs)e).RenderingTime;
            if (_rendering && last != default && t != last) gaps.Add((t - last).TotalMilliseconds);
            last = _rendering ? t : default;
        };

        // where the time goes beside the UI thread: each of our threads (WPF draws on one of its own), DWM, the graphics card
        var me = System.Diagnostics.Process.GetCurrentProcess();
        var dwm = System.Diagnostics.Process.GetProcessesByName("dwm").FirstOrDefault();
        int uiThread = (int)Native.GetCurrentThreadId();
        Dictionary<int, double> ThreadTimes()
        {
            var d = new Dictionary<int, double>();
            me.Refresh();
            foreach (System.Diagnostics.ProcessThread t in me.Threads)
                try { d[t.Id] = t.TotalProcessorTime.TotalMilliseconds; } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
            return d;
        }
        double DwmCpu() { try { dwm?.Refresh(); return dwm?.TotalProcessorTime.TotalMilliseconds ?? double.NaN; } catch (InvalidOperationException) { return double.NaN; } catch (System.ComponentModel.Win32Exception) { return double.NaN; } }

        async Task Phase(string name, int ms, Func<Task> act)
        {
            busy.Clear(); gaps.Clear(); ResetCosts(); last = default;
            _frostShownCount = 0; _frostGrabCount = 0; _frostGrabTicks = 0;
            var th0 = ThreadTimes(); double dwm0 = DwmCpu();
            var gpuMine = Services.SystemStats.GpuOf(Environment.ProcessId, ms);
            var gpuDwm = dwm != null ? Services.SystemStats.GpuOf(dwm.Id, ms) : Task.FromResult(double.NaN);
            Dispatcher.Hooks.OperationStarted += begin; Dispatcher.Hooks.OperationCompleted += end;
            CompositionTarget.Rendering += frame;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            await act();
            sw.Stop();
            CompositionTarget.Rendering -= frame;
            Dispatcher.Hooks.OperationStarted -= begin; Dispatcher.Hooks.OperationCompleted -= end;
            var g = gaps.Where(x => x < 300).OrderBy(x => x).ToList();
            double wall = sw.Elapsed.TotalMilliseconds;
            var th1 = ThreadTimes(); double dwm1 = DwmCpu();
            var spent = th1.Select(t => (t.Key, Ms: t.Value - th0.GetValueOrDefault(t.Key))).OrderByDescending(t => t.Ms).ToList();
            string ui = $"{spent.FirstOrDefault(t => t.Key == uiThread).Ms / wall * 100:0}%";
            string others = string.Join(", ", spent.Where(t => t.Key != uiThread).Take(3).Select(t => $"{t.Ms / wall * 100:0}%"));
            await Task.WhenAll(gpuMine, gpuDwm);
            string Pr(params DispatcherPriority[] ps) => $"{ps.Sum(p => busy.GetValueOrDefault(p)) / wall * 100:0}%";
            Log.Write($"smoothbench {variant}: {name}: {g.Count} frames, {(g.Count > 0 ? 1000 / g.Average() : 0):0} fps, late >20 ms {(g.Count > 0 ? g.Count(x => x > 20) * 100.0 / g.Count : 0):0}%, " +
                      $"p95 {(g.Count > 0 ? g[(int)(g.Count * 0.95)] : 0):0} ms, worst {(g.Count > 0 ? g[^1] : 0):0} ms; UI thread busy: layout+render {Pr(DispatcherPriority.Render, DispatcherPriority.Loaded)}, " +
                      $"input {Pr(DispatcherPriority.Input)}, normal {Pr(DispatcherPriority.Normal, DispatcherPriority.Send)}, background {Pr(DispatcherPriority.Background, DispatcherPriority.ContextIdle, DispatcherPriority.ApplicationIdle)}; " +
                      $"CPU: UI thread {ui}, busiest others {others}, DWM {(dwm1 - dwm0) / wall * 100:0}%; GPU: Atoll {gpuMine.Result:0.0}%, DWM {gpuDwm.Result:0.0}%; " +
                      $"glass: grabs {_frostGrabCount / (wall / 1000):0.0}/s at {(_frostGrabCount > 0 ? _frostGrabTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / _frostGrabCount : 0):0.0} ms, new pictures {_frostShownCount / (wall / 1000):0.0}/s");
            Log.Write($"smoothbench {variant}: {name}: " + TopCosts(_costs, (long)(wall / 1000 * System.Diagnostics.Stopwatch.Frequency), 0).Replace(Environment.NewLine, " | "));
        }

        if (flags.Contains("ab"))
        {
            // the same setup with one part taken out at a time, in turns, twice over: each part's cost measured under the
            // same load on the computer (single runs drift with whatever else the computer is doing)
            var parts = variant == "mine" ? new (string Name, Action Off, Action On)[]
            {
                ("everything", () => { }, () => { }),
                // which part of the snowfall costs: the glass looking past it;
                // which part of the island: its shadow, the glass's blur, the glass
                ("the glass not leaving the snowfall out", () => MagCapture.Also = IntPtr.Zero, () => MagCapture.Also = _snowfall?.Handle ?? IntPtr.Zero),
                ("no snowfall", () => { _settings.NewYearSnowfall = false; ApplySnow(); }, () => { _settings.NewYearSnowfall = fall0; ApplySnow(); }),
                ("no shadow", () => ShadowHost.Visibility = Visibility.Collapsed, () => ShadowHost.Visibility = Visibility.Visible),
                ("the glass not blurred", () => FrostBlur.Effect = null, () => FrostBlur.Effect = blur0),
                ("no glass", () => { _settings.Glass = false; ApplyGlass(); }, () => { _settings.Glass = glass0; ApplyGlass(); }),
                ("no glass, no snowfall", () => { _settings.Glass = false; ApplyGlass(); _settings.NewYearSnowfall = false; ApplySnow(); },
                                          () => { _settings.Glass = glass0; ApplyGlass(); _settings.NewYearSnowfall = fall0; ApplySnow(); }),
                ("New Year off", () => { _settings.NewYearMode = "off"; ApplyNewYear(); }, () => { _settings.NewYearMode = "on"; ApplyNewYear(); }),
            } : flags.Contains("gates") ? new (string Name, Action Off, Action On)[]
            {
                ("everything", () => { }, () => { }),
                ("everything, no waits", () => TestNoGates = true, () => TestNoGates = false),
                ("nothing", () => { _settings.NewYearSnowfall = false; ApplySnow(); foreach (var w in _widgets.Values) w.Hide(); Garland.Visibility = Visibility.Collapsed; SnowLayer.Visibility = Visibility.Collapsed; },
                            () => { _settings.NewYearSnowfall = true; ApplySnow(); foreach (var w in _widgets.Values) w.Show(); Garland.Visibility = Visibility.Visible; SnowLayer.Visibility = Visibility.Visible; }),
            } : new (string Name, Action Off, Action On)[]
            {
                ("everything", () => { }, () => { }),
                ("no snowfall", () => { _settings.NewYearSnowfall = false; ApplySnow(); }, () => { _settings.NewYearSnowfall = true; ApplySnow(); }),
                ("no widgets", () => { foreach (var w in _widgets.Values) w.Hide(); }, () => { foreach (var w in _widgets.Values) w.Show(); }),
                ("no garland", () => Garland.Visibility = Visibility.Collapsed, () => Garland.Visibility = Visibility.Visible),
                ("no island snow", () => SnowLayer.Visibility = Visibility.Collapsed, () => SnowLayer.Visibility = Visibility.Visible),
                ("nothing", () => { _settings.NewYearSnowfall = false; ApplySnow(); foreach (var w in _widgets.Values) w.Hide(); Garland.Visibility = Visibility.Collapsed; SnowLayer.Visibility = Visibility.Collapsed; },
                            () => { _settings.NewYearSnowfall = true; ApplySnow(); foreach (var w in _widgets.Values) w.Show(); Garland.Visibility = Visibility.Visible; SnowLayer.Visibility = Visibility.Visible; }),
            };
            for (int round = 0; round < (flags.Contains("gates") || variant == "mine" ? 3 : 2); round++)
                foreach (var (name, off, on) in parts)
                {
                    off(); await Task.Delay(1500);
                    await Phase($"{name}, open and fold x3", 4500, async () =>
                    {
                        for (int i = 0; i < 3; i++)
                        {
                            TabMusic.IsChecked = true; _pinnedOpen = true; Expand(); await Task.Delay(800);
                            _pinnedOpen = false; SetMode(Mode.Compact); await Task.Delay(800);
                        }
                    });
                    await Phase($"{name}, clicks x4", 2200, async () =>
                    {
                        for (int i = 0; i < 4; i++)
                        {
                            Squish(1 - 0.045 * LiquidK); _press.Target = 96; StartRendering(); await Task.Delay(120);
                            Unsquish(1.6); _press.Target = 100; StartRendering(); await Task.Delay(480);
                        }
                    });
                    on();
                }
            CloseSnowfall();
            Application.Current.Shutdown();
            return;
        }

        if (flags.Contains("rest"))
        {
            // at rest, one part of the New Year taken out at a time, in turns, twice over: what each costs Atoll and DWM
            // (it snows whatever is open, as for "mine"; DWM's share holds only with the desktop in sight)
            _desktopForTests = true;
            if (_demoMedia != null) { _demoMedia = _demoMedia with { IsPlaying = false }; UpdateMediaUi(); }
            bool snow0 = _settings.NewYearSnow, frost0b = _settings.NewYearFrost, fallOn = _settings.NewYearSnowfall;
            var parts = new (string Name, Action Off, Action On)[]
            {
                ("everything", () => { }, () => { }),
                ("no snowfall", () => { _settings.NewYearSnowfall = false; ApplySnow(); }, () => { _settings.NewYearSnowfall = fallOn; ApplySnow(); }),
                ("no snow on the island", () => { _settings.NewYearSnow = false; ApplyNewYear(); }, () => { _settings.NewYearSnow = snow0; ApplyNewYear(); }),
                ("no frost", () => { _settings.NewYearFrost = false; ApplyNewYear(); }, () => { _settings.NewYearFrost = frost0b; ApplyNewYear(); }),
                ("New Year off", () => { _settings.NewYearMode = "off"; ApplyNewYear(); }, () => { _settings.NewYearMode = "on"; ApplyNewYear(); }),
            };
            for (int round = 0; round < 2; round++)
                foreach (var (name, off, on) in parts)
                {
                    off();
                    await Task.Delay(2000);
                    long frames0 = _islandFrames;
                    var d3 = _snowfall as Views.Direct3DSnowfall;
                    long f0 = d3?.TestFrames ?? 0;
                    double b0 = d3?.TestBusyMs ?? 0;
                    ResetCosts();
                    var th0 = ThreadTimes(); double dwm0 = DwmCpu();
                    var gpu = SystemStats.GpuOf(Environment.ProcessId, 5000);
                    await Task.Delay(5000);
                    var th1 = ThreadTimes(); double dwm1 = DwmCpu();
                    var spent = th1.Select(t => (t.Key, Ms: t.Value - th0.GetValueOrDefault(t.Key))).OrderByDescending(t => t.Ms).ToList();
                    string others = string.Join(", ", spent.Where(t => t.Key != uiThread).Take(3).Select(t => $"{t.Ms / 50:0.0}%"));
                    Log.Write($"smoothbench {variant}: at rest, {name}: island frames {_islandFrames - frames0}, CPU: UI thread {spent.FirstOrDefault(t => t.Key == uiThread).Ms / 50:0.0}%, " +
                              $"busiest others {others}, all of Atoll {spent.Sum(t => t.Ms) / 50:0.0}%, DWM {(dwm1 - dwm0) / 50:0.0}%; GPU Atoll {await gpu:0.0}%" +
                              (d3 == null || d3.TestFrames == f0 ? "" : $"; snowfall {(d3.TestFrames - f0) / 5.0:0} frames a second, {(d3.TestBusyMs - b0) / (d3.TestFrames - f0):0.00} ms a frame"));
                    Log.Write($"smoothbench {variant}: at rest, {name}: " + TopCosts(_costs, 5 * System.Diagnostics.Stopwatch.Frequency, 0).Replace(Environment.NewLine, " | "));
                    on();
                }
            CloseSnowfall();
            Application.Current.Shutdown();
            return;
        }

        // at rest: no frame hook here (hooking every frame would itself make WPF draw), only the island's own count;
        // then without the season's decorations, which move by design (the garland's lights, snow on the island)
        {
            if (_demoMedia != null) { _demoMedia = _demoMedia with { IsPlaying = false }; UpdateMediaUi(); }
            var mode0 = _settings.NewYearMode;
            foreach (var (name, set) in new (string, Action)[] { ("at rest", () => { }), ("at rest, New Year off", () => { _settings.NewYearMode = "off"; ApplyNewYear(); }) })
            {
                set();
                await Task.Delay(1500);
                long frames0 = _islandFrames;
                var th0 = ThreadTimes(); double dwm0 = DwmCpu();
                var gpu = SystemStats.GpuOf(Environment.ProcessId, 4000);
                await Task.Delay(4000);
                var th1 = ThreadTimes(); double dwm1 = DwmCpu();
                var spent = th1.Select(t => (t.Key, Ms: t.Value - th0.GetValueOrDefault(t.Key))).OrderByDescending(t => t.Ms).ToList();
                string others = string.Join(", ", spent.Where(t => t.Key != uiThread).Take(3).Select(t => $"{t.Ms / 40:0.0}%"));
                Log.Write($"smoothbench {variant}: {name} 4 s: island frames {_islandFrames - frames0}, CPU: UI thread {spent.FirstOrDefault(t => t.Key == uiThread).Ms / 40:0.0}%, " +
                          $"busiest others {others}, DWM {(dwm1 - dwm0) / 40:0.0}%; GPU Atoll {await gpu:0.0}%");
            }
            _settings.NewYearMode = mode0; ApplyNewYear();
            if (_demoMedia != null) { _demoMedia = _demoMedia with { IsPlaying = true }; UpdateMediaUi(); }
            await Task.Delay(1500);
        }

        await Phase("open and fold x4", 6800, async () =>
        {
            for (int i = 0; i < 4; i++)
            {
                TabMusic.IsChecked = true; _pinnedOpen = true; Expand(); await Task.Delay(900);
                _pinnedOpen = false; SetMode(Mode.Compact); await Task.Delay(900);
            }
        });
        _pinnedOpen = true; Expand(); await Task.Delay(1200);
        await Phase("switch tabs x8", 5200, async () =>
        {
            foreach (var t in new[] { TabHome, TabMusic, TabWeather, TabTimer, TabCalendar, TabSettings, TabMusic, TabHome }) { t.IsChecked = true; await Task.Delay(700); }
        });
        _pinnedOpen = false; SetMode(Mode.Compact); await Task.Delay(1500);
        await Phase("clicks on the pill x6", 3500, async () =>
        {
            for (int i = 0; i < 6; i++)
            {
                Squish(1 - 0.045 * LiquidK); _press.Target = 96; StartRendering(); await Task.Delay(120);
                Unsquish(1.6); _press.Target = 100; StartRendering(); await Task.Delay(500);
            }
        });
        // a notice drops in and folds back (with its glow, then without: the glow's blur is drawn over the whole shadow)
        bool reactive0 = _settings.Reactive;
        foreach (var glow in new[] { true, false })
        {
            _settings.Reactive = glow && reactive0;
            await Task.Delay(1500);
            await Phase($"notices x3{(glow ? "" : ", no glow")}", 6600, async () =>
            {
                for (int i = 0; i < 3; i++) { ShowToast("", "Atoll", L.T("Готово"), ms: 1100); await Task.Delay(2200); }
            });
        }
        _settings.Reactive = reactive0;
        CloseSnowfall();
        Application.Current.Shutdown();
    }
#endif
}
