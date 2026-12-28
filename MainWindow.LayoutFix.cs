using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// The layout fix (Settings → Actions): a word typed in the wrong layout is typed again in the right one after the
/// space. A note beside the island says what became what; a click on it puts the word back as typed.
/// </summary>
public partial class MainWindow
{
    private LayoutFixer? _fixer;
    private DateTime _fixShownAt;
    private bool _fixInTest = false;   // "--run axellive": works though nothing may be saved

    /// <summary>On as the setting says; resting while a game or another full-screen program is in front, while Axel Keys corrects the layout, and in test runs.</summary>
    private void SyncLayoutFix()
    {
        bool want = _settings.LayoutFix && !IsToolRun && (!Settings.ReadOnly || _fixInTest) && !_fullscreenFront && _axelState != AxelOn;
        if (want == (_fixer?.Running == true)) return;
        if (!want) { _fixer!.Stop(); return; }
        if (_fixer == null)
        {
            _fixer = new LayoutFixer();
            _fixer.Fixed += (typed, meant) => Dispatcher.BeginInvoke(() => ShowFixNote(typed, meant));
            _fixer.Undone += word => Dispatcher.BeginInvoke(() => KeepAsTyped(word));
            PassFixLists();
        }
        _fixer.Start();
    }

    private void PassFixLists()
    {
        if (_fixer == null) return;
        _fixer.SkipApps = ListItems(_settings.LayoutFixApps).Select(a => a.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? a[..^4] : a);
        _fixer.Keep = new HashSet<string>(ListItems(_settings.LayoutFixKeep), StringComparer.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> ListItems(string list) =>
        list.Split([',', ';', ' ', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private void ShowFixNote(string typed, string meant)
    {
        _fixShownAt = DateTime.Now;
        ShowKeyPill("", Shorten(typed, 18) + "  →  " + Shorten(meant, 18), L.T("вернуть"), Color.FromRgb(0x0A, 0x84, 0xFF), kind: "fix", onClick: () => _fixer?.Undo());
    }

    /// <summary>A fixed word put back: it was meant as typed, and is never fixed again.</summary>
    private void KeepAsTyped(string word)
    {
        var words = ListItems(_settings.LayoutFixKeep).ToList();
        if (!words.Contains(word, StringComparer.OrdinalIgnoreCase))
        {
            words.Add(word);
            _settings.LayoutFixKeep = string.Join(", ", words.TakeLast(300));
            _settings.Save();
        }
        PassFixLists();
        _fixShownAt = DateTime.Now;
        ShowKeyPill("", Shorten(word, 24), L.T("больше не исправляю"), null, kind: "fix");
    }

    // ================================================================ Settings → Actions

    private Border LayoutFixTile()
    {
        TextBlock Label(string text)
        {
            var t = new TextBlock { Text = text, FontSize = 13, Margin = new Thickness(0, 6, 0, 6) };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
            return t;
        }
        var apps = new TextBox { Style = (Style)FindResource("SoftBox"), Height = 30, MaxLength = 300, Text = _settings.LayoutFixApps };
        apps.TextChanged += (_, _) => { _settings.LayoutFixApps = apps.Text; _settings.SaveSoon(); PassFixLists(); };
        var keep = new TextBox { Style = (Style)FindResource("SoftBox"), Height = 30, MaxLength = 4000, Text = _settings.LayoutFixKeep };
        keep.TextChanged += (_, _) => { if (keep.Text == _settings.LayoutFixKeep) return; _settings.LayoutFixKeep = keep.Text; _settings.SaveSoon(); PassFixLists(); };
        keep.IsVisibleChanged += (_, _) => { if (keep.IsVisible) keep.Text = _settings.LayoutFixKeep; };   // words put back meanwhile
        var status = SettingsHint("");
        status.IsVisibleChanged += (_, _) => { if (status.IsVisible) status.Text = LayoutFixStatus(); };
        return SettingsTile(L.T("РАСКЛАДКА"),
            SettingsSwitch(L.T("Исправлять слова, набранные не в той раскладке"), () => _settings.LayoutFix, v => _settings.LayoutFix = v),
            SettingsHint(L.T("«ghbdtn» станет «привет», «руддщ» — «hello»: после пробела остров перепечатает слово и переключит раскладку. Вернуть как было — щелчок по подсказке у острова или клавиша Pause; такое слово больше не исправляется.")),
            status,
            Label(L.T("Не исправлять в программах")), AtelierPlaceholder(apps, "telegram, code"),
            Label(L.T("Не исправлять слова")), AtelierPlaceholder(keep, "ghbdtn, yfcnz"));
    }

    /// <summary>Which languages it can tell apart here, and what it never touches.</summary>
    private static string LayoutFixStatus()
    {
        List<(string Name, string Script, bool Dictionary)> langs;
        try { langs = LayoutFixer.Languages().Where(l => l.Script.Length > 0).ToList(); }
        catch (Exception e) { Log.Write("layout fix: languages: " + e.Message); return ""; }
        if (langs.Select(l => l.Script).Distinct().Count() < 2)
            return L.T("Нужны две раскладки с разными буквами, например английская и русская.");
        var text = L.F("Словари: {0}.", string.Join(", ", langs.Select(l => l.Dictionary ? l.Name + " ✓" : l.Name + " — " + L.T("нет словаря"))));
        if (langs.Any(l => !l.Dictionary)) text += " " + L.T("Словарь появится, если добавить язык в «Параметры → Время и язык».");
        return text + " " + L.T("Не работает в терминалах, удалённом рабочем столе, полях пароля и окнах администратора.");
    }
}
