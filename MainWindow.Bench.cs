#if DEBUG
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// The redesign's before and after (stage 5): the same steps in 2.4.0 and now — what the island costs at rest, with
/// music playing, opening and folding; its memory and its share of the graphics card. Copied as it is into a 2.4.0
/// checkout to measure that one, so it uses nothing 2.4.0 did not have. No frame hook: one would make WPF draw.
/// </summary>
public partial class MainWindow
{
    private async Task RunBench5Async(string dir)
    {
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "bench.txt");
        void Say(string s) { Log.Write("bench5: " + s); File.AppendAllText(file, s + Environment.NewLine); }
        Settings.ReadOnly = true;
        Island.IsHitTestVisible = false;
        _settings.ExpandOnHover = false;
        var me = Process.GetCurrentProcess();
        Say($"Atoll {FileVersionInfo.GetVersionInfo(Environment.ProcessPath!).ProductVersion}, {DateTime.Now:HH:mm:ss}");

        int ui = (int)Native.GetCurrentThreadId();
        Dictionary<int, double> ThreadMs()
        {
            var d = new Dictionary<int, double>();
            me.Refresh();
            foreach (ProcessThread t in me.Threads)
                try { d[t.Id] = t.TotalProcessorTime.TotalMilliseconds; } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
            return d;
        }

        async Task Bench(string name, int ms, Func<Task>? act = null)
        {
            me.Refresh();
            var cpu0 = me.TotalProcessorTime;
            long frames0 = _islandFrames;
            var threads0 = ThreadMs();
            ResetCosts();
            var sw = Stopwatch.StartNew();
            var gpu = SystemStats.GpuOf(Environment.ProcessId, ms);
            if (act == null) await Task.Delay(ms);
            else while (sw.ElapsedMilliseconds < ms) await act();
            double wall = sw.Elapsed.TotalMilliseconds;
            me.Refresh();
            double core = (me.TotalProcessorTime - cpu0).TotalMilliseconds / wall * 100;
            Say($"{name}: CPU {core:0.00}% of one core ({core / Environment.ProcessorCount:0.00}% of all {Environment.ProcessorCount}), island frames {(_islandFrames - frames0) / (wall / 1000):0.0}/s, " +
                $"GPU {await gpu:0.0}%, private {me.PrivateMemorySize64 / 1048576} MB, working set {me.WorkingSet64 / 1048576} MB");
            if (!name.StartsWith("rest")) return;
            // at rest: which threads, and which of the island's own parts (Measure), the time went to
            var busiest = ThreadMs().Select(t => (t.Key, Ms: t.Value - threads0.GetValueOrDefault(t.Key))).OrderByDescending(t => t.Ms).Take(5);
            Log.Write($"bench5: {name}: threads " + string.Join(", ", busiest.Select(t => $"{(t.Key == ui ? "UI" : t.Key.ToString())} {t.Ms / wall * 100:0.00}%")));
            Log.Write($"bench5: {name}: " + TopCosts(_costs, (long)(wall / 1000 * Stopwatch.Frequency), 0).Replace(Environment.NewLine, " | "));
        }

        await Task.Delay(8000);   // started: the weather, the layout, the first pictures
        _demoIdle = true; UpdateMediaUi(); SetMode(Mode.Compact);
        await Task.Delay(6000);
        await Bench("rest", 20000);
        _demoIdle = false; UpdateMediaUi();
        await Task.Delay(4000);
        await Bench("music playing", 15000);
        _demoIdle = true; UpdateMediaUi();
        await Task.Delay(3000);
        await Bench("open and fold", 20000, async () =>
        {
            TabHome.IsChecked = true; _pinnedOpen = true; Expand(); await Task.Delay(900);
            _pinnedOpen = false; SetMode(Mode.Compact); await Task.Delay(900);
        });
        await Task.Delay(4000);
        await Bench("rest after", 15000);
        // the season's decorations move by design (the garland's lights, snow on the island): the island without them
        _settings.NewYearMode = "off"; ApplyNewYear();
        await Task.Delay(3000);
        await Bench("rest, New Year off", 15000);
        Application.Current.Shutdown();
    }
}
#endif
