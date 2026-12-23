using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// The hidden debug panel (Ctrl+Alt+Shift+D): the island's springs and glass tuned on the running island, and what it
/// costs — its frames, frame time, CPU, graphics card, memory. Closed, it measures and draws nothing.
/// </summary>
public partial class MainWindow
{
    internal static double LensTrail = 1, LensShimmer = 1;   // the glass's lag and rainbow in motion, × the designed amount

    private Window? _debugPanel;
    private TextBlock? _debugStats;
    private DispatcherTimer? _debugTick;
    private SystemStats.GpuMeter? _debugGpu;
    private Process? _debugMe;
    private double _debugGpuLast = double.NaN;
    private bool _debugGpuBusy;
    private double _frameSum, _frameWorst;   // the island's frames since the panel last looked: the time between them
    private long _debugAt, _debugFrames, _debugCalls, _debugTicks;
    private TimeSpan _debugCpu;
    private (MotionSpec.Preset[] Springs, double Trail, double Shimmer)? _debugDefaults;

    private static (string Name, Func<MotionSpec.Preset> Get, Action<MotionSpec.Preset> Set)[] TunedSprings() =>
    [
        (L.T("Ширина"), () => MotionSpec.Width, p => MotionSpec.Width = p),
        // folding stays 1.3 times stiffer than opening, as designed
        (L.T("Высота"), () => MotionSpec.Height, p => { MotionSpec.Height = p; MotionSpec.HeightFolding = p with { Stiffness = p.Stiffness * 1.3 }; }),
        (L.T("Углы"), () => MotionSpec.Corner, p => MotionSpec.Corner = p),
        (L.T("Нажатие"), () => MotionSpec.Press, p => MotionSpec.Press = p),
        (L.T("Желе"), () => MotionSpec.Jelly, p => MotionSpec.Jelly = p),
        (L.T("Появление содержимого"), () => MotionSpec.ContentIn, p => MotionSpec.ContentIn = p),
        (L.T("Курсор: ведущая точка"), () => MotionSpec.Lead, p => MotionSpec.Lead = p),
        (L.T("Курсор: тело"), () => MotionSpec.Body, p => MotionSpec.Body = p),
    ];

    private static double Response(MotionSpec.Preset p) => 2 * Math.PI * Math.Sqrt(p.Mass / p.Stiffness);
    private static double Ratio(MotionSpec.Preset p) => p.Damping / (2 * Math.Sqrt(p.Stiffness * p.Mass));

    private void ToggleDebugPanel()
    {
        if (_debugPanel?.IsVisible == true) { _debugPanel.Hide(); return; }
        _debugPanel ??= BuildDebugPanel();
        _debugPanel.Show();
        _debugPanel.Activate();
    }

    private void CloseDebugPanel()
    {
        _debugTick?.Stop();
        _debugPanel?.Close();
        _debugGpu?.Dispose();
    }

    /// <summary>The springs the island built once take the panel's values; the rest take them at their next move.</summary>
    private void ApplyTunedSprings()
    {
        _r.Use(MotionSpec.Corner);
        _leadX.Use(MotionSpec.Lead); _leadY.Use(MotionSpec.Lead);
        _bodyX.Use(MotionSpec.Body); _bodyY.Use(MotionSpec.Body);
        ApplyMotionLevel();
    }

    private Window BuildDebugPanel()
    {
        var springs = TunedSprings();
        var defaults = _debugDefaults ??= (springs.Select(s => s.Get()).ToArray(), LensTrail, LensShimmer);
        var fg = new SolidColorBrush(Color.FromRgb(0xEE, 0xEE, 0xF2));
        var dim = new SolidColorBrush(Color.FromRgb(0x9C, 0x9C, 0xA8));
        var list = new StackPanel { Margin = new Thickness(14, 8, 14, 14) };
        void Head(string text) => list.Children.Add(new TextBlock { Text = text, Foreground = fg, FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 6) });
        void Note(string text) => list.Children.Add(new TextBlock { Text = text, Foreground = dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6) });

        var follow = new List<Action>();   // the sliders follow a reset
        bool following = false;            // …without writing back their rounded values
        void Row(string label, double min, double max, Func<double> get, Action<double> set, Func<double, string> show)
        {
            var value = new TextBlock { Foreground = fg };
            var top = new DockPanel();
            DockPanel.SetDock(value, Dock.Right);
            top.Children.Add(value);
            top.Children.Add(new TextBlock { Text = label, Foreground = dim });
            var slider = new Slider { Minimum = min, Maximum = max, Value = get(), Margin = new Thickness(0, 1, 0, 5) };
            value.Text = show(slider.Value);
            slider.ValueChanged += (_, e) => { value.Text = show(e.NewValue); if (!following) set(e.NewValue); };
            follow.Add(() => slider.Value = get());
            list.Children.Add(top);
            list.Children.Add(slider);
        }

        Note(L.F("{0} — показать или скрыть", "Ctrl+Alt+Shift+D"));
        Head(L.T("Нагрузка"));
        _debugStats = new TextBlock { Foreground = fg, FontFamily = new FontFamily("Consolas"), LineHeight = 18, TextWrapping = TextWrapping.Wrap };
        list.Children.Add(_debugStats);
        Note(L.T("Сама панель тоже чуть нагружает: для чистых замеров закройте её"));

        Head(L.T("Пружины"));
        foreach (var (name, get, set) in springs)
        {
            list.Children.Add(new TextBlock { Text = name, Foreground = fg, Margin = new Thickness(0, 6, 0, 2) });
            Row(L.T("отклик"), 0.08, 1.5, () => Response(get()),
                v => { set(MotionSpec.Preset.Of(v, Ratio(get()), get().Mass)); ApplyTunedSprings(); }, v => L.F("{0:0.00} с", v));
            Row(L.T("затухание"), 0.15, 1.5, () => Ratio(get()),
                v => { set(MotionSpec.Preset.Of(Response(get()), v, get().Mass)); ApplyTunedSprings(); }, v => $"{v:0.00}");
        }

        Head(L.T("Стекло"));
        Note(L.T("Края стекла видны в оформлении «Жидкое стекло»"));
        // through the settings' own sliders: saved and shown there as if moved there
        foreach (var (label, scrub) in new (string, Views.Scrubber)[]
                 { (L.T("Глубина края"), LiquidBevelSlider), (L.T("Сила линзы"), LiquidBendSlider), (L.T("Радужный край"), LiquidRainbowSlider), (L.T("Матовость"), LiquidFrostSlider) })
            Row(label, 0, 100, () => scrub.Value, v => scrub.Value = Math.Round(v), v => $"{v:0}");
        Row(L.T("Хвост в движении"), 0, 3, () => LensTrail, v => { LensTrail = v; StepLens(0); }, v => $"×{v:0.00}");
        Row(L.T("Радуга в движении"), 0, 3, () => LensShimmer, v => { LensShimmer = v; StepLens(0); }, v => $"×{v:0.00}");

        var reset = new Button { Content = L.T("Сбросить"), Padding = new Thickness(12, 4, 12, 4) };
        reset.Click += (_, _) =>
        {
            for (int i = 0; i < springs.Length; i++) springs[i].Set(defaults.Springs[i]);
            LensTrail = defaults.Trail;
            LensShimmer = defaults.Shimmer;
            ApplyTunedSprings();
            StepLens(0);
            following = true;
            foreach (var f in follow) f();
            following = false;
        };
        var copy = new Button { Content = L.T("Скопировать значения"), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(8, 0, 0, 0) };
        copy.Click += async (_, _) =>
        {
            var lines = new (string Name, MotionSpec.Preset P)[]
            {
                ("Width", MotionSpec.Width), ("Height", MotionSpec.Height), ("HeightFolding", MotionSpec.HeightFolding), ("Corner", MotionSpec.Corner),
                ("Press", MotionSpec.Press), ("Jelly", MotionSpec.Jelly), ("ContentIn", MotionSpec.ContentIn), ("Lead", MotionSpec.Lead), ("Body", MotionSpec.Body),
            }.Select(t => FormattableString.Invariant($"public static Preset {t.Name} = new({t.P.Stiffness:0.#}, {t.P.Damping:0.##});   // response {Response(t.P):0.00} s, damping ratio {Ratio(t.P):0.00}"))
             .Append(FormattableString.Invariant($"LensTrail = {LensTrail:0.00}, LensShimmer = {LensShimmer:0.00}; LiquidBevel {_settings.LiquidBevel}, LiquidBend {_settings.LiquidBend}, LiquidRainbow {_settings.LiquidRainbow}, LiquidFrost {_settings.LiquidFrost}"));
            try
            {
                System.Windows.Clipboard.SetText(string.Join(Environment.NewLine, lines));
                copy.Content = L.T("Скопировано");
                await Task.Delay(1500);
                copy.Content = L.T("Скопировать значения");
            }
            catch (System.Runtime.InteropServices.COMException e) { Log.Write("debug panel: the clipboard is busy: " + e.Message); }
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0) };
        buttons.Children.Add(reset);
        buttons.Children.Add(copy);
        list.Children.Add(buttons);

        var area = SystemParameters.WorkArea;
        var w = new Window
        {
            Title = L.T("Отладка островка"),
            Width = 380,
            SizeToContent = SizeToContent.Height,
            MaxHeight = area.Height - 40,
            WindowStyle = WindowStyle.ToolWindow,
            ResizeMode = ResizeMode.NoResize,
            Topmost = true,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = area.Right - 400,
            Top = area.Top + 20,
            FontSize = 12,
            Content = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x21)) },
        };
        w.Closing += (_, e) => { if (!_shutDown) { e.Cancel = true; w.Hide(); } };
        w.IsVisibleChanged += (_, _) => { if (w.IsVisible) StartDebugStats(); else _debugTick?.Stop(); };
        return w;
    }

    private void StartDebugStats()
    {
        _debugGpu ??= new SystemStats.GpuMeter(Environment.ProcessId);
        _debugMe ??= Process.GetCurrentProcess();
        _debugTick ??= new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => ShowDebugStats(), Dispatcher);
        _debugAt = 0;
        ShowDebugStats();
        _debugTick.Start();
    }

    private void ShowDebugStats()
    {
        long now = Stopwatch.GetTimestamp();
        var cpu = CpuTime();
        _costs.TryGetValue("frame: island", out var cost);
        long calls = cost?.Calls ?? 0, ticks = cost?.Ticks ?? 0;
        if (_debugAt != 0 && _debugStats != null && _debugMe != null)
        {
            double wall = (now - _debugAt) / (double)Stopwatch.Frequency;
            long frames = _islandFrames - _debugFrames;
            long work = calls - _debugCalls, workTicks = ticks - _debugTicks;   // negative once every 10 minutes, when the costs start over
            double core = (cpu - _debugCpu).TotalSeconds / wall * 100;
            _debugMe.Refresh();
            var lines = new List<string>();
            if (frames == 0) lines.Add(L.T("Кадры островка: покой"));
            else
            {
                lines.Add(L.F("Кадры островка: {0:0} в секунду", frames / _frameSum));
                lines.Add(L.F("Время кадра: {0:0.0} мс, худшее {1:0.0} мс", _frameSum / frames * 1000, _frameWorst * 1000));
                if (work > 0 && workTicks >= 0) lines.Add(L.F("Наша работа за кадр: {0:0.00} мс", workTicks * 1000.0 / Stopwatch.Frequency / work));
            }
            lines.Add(L.F("Процессор: {0:0.0}% одного ядра, {1:0.00}% всего", core, core / Environment.ProcessorCount));
            lines.Add(double.IsNaN(_debugGpuLast) ? L.T("Видеокарта: нет данных") : L.F("Видеокарта: {0:0.0}%", _debugGpuLast));
            lines.Add(L.F("Память: {0} МБ своей, {1} МБ в работе, {2} МБ у .NET",
                _debugMe.PrivateMemorySize64 >> 20, _debugMe.WorkingSet64 >> 20, GC.GetTotalMemory(false) >> 20));
            _debugStats.Text = string.Join(Environment.NewLine, lines);
        }
        if (!_debugGpuBusy && _debugGpu is { } meter)
        {
            _debugGpuBusy = true;
            _ = Task.Run(() => { try { _debugGpuLast = meter.Sample(); } finally { _debugGpuBusy = false; } });
        }
        _debugAt = now;
        _debugCpu = cpu;
        _debugFrames = _islandFrames;
        _debugCalls = calls;
        _debugTicks = ticks;
        _frameSum = 0;
        _frameWorst = 0;
    }
}
