#if DEBUG   // a test: not in the release build
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Services;

namespace DynamicIsland;

public partial class MainWindow
{
    /// <summary>Test (with --cover, while Axel Keys or tools/fake_axel.py runs): what each number of Axel Keys does; pictures of the pill and the settings tile.</summary>
    private async Task RunAxelKeysTestAsync(string dir)
    {
        Directory.CreateDirectory(dir);
        var lines = new List<string>();
        void Check(string what, bool ok) => lines.Add((ok ? "ok    " : "FAIL  ") + what);
        // to this window only: a broadcast would reach the user's Atoll Lite too. The mark tells these from the real program's
        const int mark = 7;
        int foreign = 0;
        IntPtr Foreign(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) { if (msg == _axelEventMsg && l != mark) foreign++; return IntPtr.Zero; }
        async Task Send(int number)
        {
            for (int i = 0; i < 5; i++)
            {
                foreign = 0;
                Native.PostMessage(_axelEar!.Handle, _axelEventMsg, number, mark);
                await Task.Delay(400);
                if (foreign == 0) return;
                lines.Add($"note  the real program spoke during {number}: sent again");
                HideKeyPill();
            }
        }
        void Shot(FrameworkElement el, string name)
        {
            var rtb = new RenderTargetBitmap((int)Math.Ceiling(el.ActualWidth * 2), (int)Math.Ceiling(el.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
            rtb.Render(el);
            CaptureService.SavePng(rtb, Path.Combine(dir, name + ".png"));
        }
        Island.IsHitTestVisible = false; _settings.ExpandOnHover = false;
        await Task.Delay(4000);
        SetMode(Mode.Compact); await Task.Delay(1200);

        ListenToAxelKeys(); await Task.Delay(1000);
        Check($"it answers when Atoll starts later: state {_axelState}", _axelState == AxelOn);
        _axelEar!.RemoveHook(AxelProc); _axelEar.AddHook(AxelProc); _axelEar.AddHook(Foreign);   // the last added is called first

        foreach (var (n, title) in new[] { (1, "Слово исправлено"), (2, "Раскладка исправлена"), (3, "Пробелы исправлены"), (4, "Текст исправлен") })
        {
            HideKeyPill(); _keyTitle?.SetCurrentValue(System.Windows.Controls.TextBlock.TextProperty, "");
            await Send(n);
            Check($"{n}: \"{_keyTitle?.Text}\" \"{_keySub?.Text}\"", _keyTitle?.Text == L.T(title) && _keySub?.Text == "Axel Keys" && _keyTimer.IsEnabled);
            if (n == 1) Shot(Root, "pill");
        }
        HideKeyPill();
        foreach (var n in new[] { 0, 5, 9, 13, 99, -1 }) await Send(n);
        Check("unknown numbers are skipped", !_keyTimer.IsEnabled && _axelState == AxelOn);
        _settings.ShowAxelKeys = false; await Send(1);
        Check("switched off: no pill", !_keyTimer.IsEnabled);
        _settings.ShowAxelKeys = true;
        await Send(11); Check("11: paused, no pill", _axelState == AxelPaused && !_keyTimer.IsEnabled);
        await Send(12); Check("12: closed, no pill", _axelState == AxelClosed && !_keyTimer.IsEnabled);
        Visibility = Visibility.Hidden; await Send(10);
        Check("10: heard with the island hidden", _axelState == AxelOn);
        Visibility = Visibility.Visible;

        _axelRuns = () => true;
        for (int i = 0; i < 9; i++) { _axelNews = DateTime.Now.AddMinutes(-2); WatchAxelKeys(); }
        Check("unanswered, but among the processes: still on", _axelState == AxelOn);
        await Send(10);
        _axelRuns = () => false;
        // no message is handled between these calls, so nobody answers
        for (int i = 0; i < 3; i++) { _axelNews = DateTime.Now.AddMinutes(-2); WatchAxelKeys(); }
        Check("three questions unanswered: still on", _axelState == AxelOn);
        _axelNews = DateTime.Now.AddMinutes(-2); WatchAxelKeys();
        Check("then taken for closed", _axelState == AxelClosed);

        await Send(10);
        var tile = AxelKeysTile();
        var host = new Window { Content = new System.Windows.Controls.Border { Padding = new Thickness(12), Background = new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x16)), Child = tile }, Width = 520, SizeToContent = SizeToContent.Height, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false, Left = -4000, Top = 0, Background = new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x16)) };
        host.Resources.MergedDictionaries.Add(Resources);
        host.Show(); await Task.Delay(600);
        Shot((FrameworkElement)host.Content, "tile");
        host.Close();

        File.WriteAllLines(Path.Combine(dir, "axel.txt"), lines);
        Application.Current.Shutdown();
    }

    /// <summary>
    /// Test with the real Axel Keys (without --cover; the user types, pauses and closes it): every number it sends and
    /// what the island did with it. Ends once a fix, a pause, a close, a start and a fix by Atoll itself were seen, or after secs.
    /// </summary>
    private async Task RunAxelKeysLiveAsync(string dir, int secs)
    {
        Settings.ReadOnly = true;
        _fixInTest = true;
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "live.txt");
        void Note(string s) => File.AppendAllText(file, $"{DateTime.Now:HH:mm:ss}  {s}{Environment.NewLine}");
        string Now() => $"state {_axelState}, own layout fix {(_fixer?.Running == true ? "works" : "rests")}, pill {(_keyTimer.IsEnabled ? $"\"{_keyTitle?.Text}\"" : "none")}";
        var seen = new HashSet<string>();
        using var ear = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("Atoll: test") { WindowStyle = 0, Width = 0, Height = 0 });
        ear.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
        {
            if (msg != _axelEventMsg) return IntPtr.Zero;
            int n = (int)w;
            Dispatcher.InvokeAsync(async () =>
            {
                await Task.Delay(700);
                Note($"heard {n}: {Now()}");
                if (n is >= AxelTypo and <= AxelGrammar) seen.Add("fix");
                else if (n == AxelOn && seen.Contains("closed") && seen.Contains("own")) seen.Add("back");
                else if (n == AxelPaused) seen.Add("paused");
                else if (n == AxelClosed) seen.Add("closed");
            });
            return IntPtr.Zero;
        });
        Note($"started, elevated {Native.IsElevated((uint)Environment.ProcessId)}: {Now()}");
        AskAxelKeys();
        await Task.Delay(4500);
        Note($"asked: {Now()}");
        if (_fixer != null) HearOwnFix();
        var end = DateTime.Now.AddSeconds(secs);
        bool heard = _fixer != null;
        while (DateTime.Now < end && seen.Count < 5)
        {
            await Task.Delay(200);
            if (!heard && _fixer != null) { heard = true; HearOwnFix(); }
        }
        await Task.Delay(1500);
        Note($"end, seen: {string.Join(", ", seen)}; {Now()}");
        Application.Current.Shutdown();

        // the words themselves are never written down
        void HearOwnFix() => _fixer!.Fixed += (_, _) => Dispatcher.InvokeAsync(() => { seen.Add("own"); Note($"Atoll fixed a word itself: {Now()}"); });
    }
}
#endif
