using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Works with Axel Keys (Settings → Supported programs), another author's typing helper: it tells that a word was corrected and
/// the island shows it. Only a number comes, in a registered window message, never the text.
/// </summary>
public partial class MainWindow
{
    private const string AxelSiteUrl = "https://axelsadovv.github.io/axelkeys/", AxelTelegramUrl = "https://t.me/AxelTech9";

    // wParam of AxelKeys.Event.v1, agreed with its author; other numbers are for later versions and are skipped
    private const int AxelTypo = 1, AxelLayout = 2, AxelSpaces = 3, AxelGrammar = 4, AxelOn = 10, AxelPaused = 11, AxelClosed = 12;

    private int _axelEventMsg, _axelQueryMsg;
    private HwndSource? _axelEar;
    private int _axelState;   // the last of AxelOn, AxelPaused, AxelClosed; 0 — never heard
    private DateTime _axelNews;
    private int _axelUnanswered;
    private Func<bool> _axelRuns = AxelKeysRuns;   // a test puts its own here

    private void InitAxelKeys()
    {
        if (!IsToolRun) ListenToAxelKeys();
    }

    private void ListenToAxelKeys()
    {
        _axelEventMsg = (int)RegisterWindowMessage("AxelKeys.Event.v1");
        _axelQueryMsg = (int)RegisterWindowMessage("AxelKeys.Query.v1");
        // the island is owned by WPF's hidden window (it isn't in the taskbar), and broadcasts pass owned windows by
        _axelEar ??= new HwndSource(new HwndSourceParameters("Atoll: Axel Keys") { WindowStyle = 0, Width = 0, Height = 0 });
        _axelEar.RemoveHook(AxelProc);
        _axelEar.AddHook(AxelProc);
        AskAxelKeys();
        _ = Dispatcher.InvokeAsync(async () =>
        {
            await Task.Delay(3000);
            if (_axelState == 0 && await Task.Run(_axelRuns) && _axelState == 0) _axelState = AxelOn;
        });
    }

    /// <summary>
    /// Is a version that sends signals running? Windows lets no message of an ordinary program through to one run as
    /// administrator: such an Axel Keys never hears the question, though its own signals do come.
    /// </summary>
    private static bool AxelKeysRuns()
    {
        bool found = false;
        foreach (var p in Process.GetProcessesByName("AxelKeys"))
            using (p)
                try
                {
                    var v = FileVersionInfo.GetVersionInfo(Native.ProcessPath((uint)p.Id));
                    found |= new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart) >= new Version(1, 9, 4);
                }
                catch { }   // closed meanwhile
        return found;
    }

    private IntPtr AxelProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != _axelEventMsg || msg == 0) return IntPtr.Zero;
        handled = true;
        OnAxelKeys(wParam.ToInt64());
        return IntPtr.Zero;
    }

    /// <summary>Is it running? It answers with AxelOn or AxelPaused.</summary>
    private void AskAxelKeys()
    {
        _axelNews = DateTime.Now;
        if (_axelQueryMsg != 0) Native.PostMessage(0xFFFF /* HWND_BROADCAST */, _axelQueryMsg, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>A crash sends no AxelClosed, and the layout fix here would rest for good: asked once a minute, silent three times and not among the processes — gone.</summary>
    private void WatchAxelKeys()
    {
        if (_axelState != AxelOn || DateTime.Now - _axelNews < TimeSpan.FromMinutes(1)) return;
        if (++_axelUnanswered > 3)
        {
            _axelUnanswered = 0;
            if (!_axelRuns()) { _axelState = AxelClosed; return; }
        }
        AskAxelKeys();
    }

    private void OnAxelKeys(long what)
    {
        if (what is not (>= AxelTypo and <= AxelGrammar or >= AxelOn and <= AxelClosed)) return;
        _axelNews = DateTime.Now;
        _axelUnanswered = 0;
        _axelState = what >= AxelOn ? (int)what : AxelOn;
        if (what >= AxelOn || !_settings.ShowAxelKeys) return;
        _fixShownAt = DateTime.Now;   // the layout it switched needs no note of its own
        var (glyph, title) = what switch
        {
            AxelLayout => ("\uE765", L.T("Раскладка исправлена")),
            AxelSpaces => ("\uE73E", L.T("Пробелы исправлены")),
            AxelGrammar => ("\uE73E", L.T("Текст исправлен")),
            _ => ("\uE73E", L.T("Слово исправлено")),
        };
        ShowKeyPill(glyph, title, "Axel Keys", Color.FromRgb(0x0A, 0x84, 0xFF), kind: "axel");
    }

    // ================================================================ Settings → Supported programs

    private Border AxelKeysTile()
    {
        Button Link(string text, string url)
        {
            var b = new Button { Style = (Style)FindResource("Pill"), Content = text, ToolTip = url, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 6, 0) };
            b.Click += (_, _) => SafeShell.OpenUrl(url);
            return b;
        }
        var links = new StackPanel { Orientation = Orientation.Horizontal };
        links.Children.Add(Link(L.T("Сайт Axel Keys"), AxelSiteUrl));
        links.Children.Add(Link(L.T("Telegram автора"), AxelTelegramUrl));
        var status = SettingsHint("");
        status.IsVisibleChanged += (_, _) => { if (status.IsVisible) status.Text = AxelKeysStatus(); };
        return SettingsTile("Axel Keys",
            SettingsHint(L.T("Работает с Axel Keys — бесплатным умным вводом для Windows, автор Axel. Программа исправляет опечатки, раскладку и пробелы, а остров показывает, что слово исправлено. Сам текст Atoll не получает.")),
            SettingsSwitch(L.T("Показывать исправления Axel Keys на острове"), () => _settings.ShowAxelKeys, v => _settings.ShowAxelKeys = v),
            status, links);
    }

    private string AxelKeysStatus() => _axelState switch
    {
        AxelOn => L.T("Axel Keys включена. Раскладку сейчас исправляет она, а исправление Atoll отдыхает, чтобы не менять слово дважды."),
        AxelPaused => L.T("Axel Keys на паузе."),
        _ => L.T("Axel Keys сейчас не запущена."),
    };
}
