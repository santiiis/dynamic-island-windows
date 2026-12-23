using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Outfits: the island's whole look — the Atelier's choices, the theme, the font, the pill — under a name. Put on by
/// hand (the Atelier, the island's menu) or by a rule: a program in front, or hours of the day; when the rule ends,
/// the island is as it was before. Saved to a file and read back, to keep or to share.
/// </summary>
public partial class MainWindow
{
    private IslandOutfit OutfitNow(string name) => new()
    {
        Name = name,
        Atelier = new Dictionary<string, string>(_settings.Atelier),
        Roundness = _settings.Roundness, Scale = _settings.IslandScale, Extra = _settings.PillExtra,
        PillClock = _settings.PillClock, Clock12 = _settings.Clock12, Seconds = _settings.ClockSeconds,
        PillRight = _settings.PillRight, TabIcons = _settings.TabIcons, Character = _settings.Character, Font = _settings.Font,
        ThemeId = _settings.ThemeId, Dark = _settings.DarkTheme, Island = _settings.IslandColor, Accent = _settings.AccentColor,
        Aura = _settings.Aura, Scene = _settings.Scene,
    };

    /// <summary>The outfit on the island: its looks, its pill, its font, its theme (if it is another one).</summary>
    private void Wear(IslandOutfit o)
    {
        _settings.Atelier = new Dictionary<string, string>(o.Atelier);
        _settings.Roundness = o.Roundness;
        _settings.IslandScale = o.Scale;
        _settings.PillExtra = o.Extra;
        _settings.PillClock = o.PillClock;
        _settings.Clock12 = o.Clock12;
        _settings.ClockSeconds = o.Seconds;
        _settings.PillRight = o.PillRight;
        _settings.TabIcons = o.TabIcons;
        _settings.Font = o.Font;
        if (_settings.Character != o.Character) UseCharacterHere(o.Character);
        if (_settings.ThemeId != o.ThemeId || _settings.DarkTheme != o.Dark || _settings.IslandColor != o.Island
            || _settings.AccentColor != o.Accent || _settings.Aura != o.Aura || _settings.Scene != o.Scene)
            ApplyThemePreset(new ThemePreset(o.ThemeId, o.Name, o.Dark, o.Island, o.Accent, o.Aura, o.Scene));
        _settings.Save();
        AtelierRefresh(all: true);
        UpdatePillRight();
        OnTick();
    }

    /// <summary>Chosen by hand: this is how the island is now, and the end of a rule won't undo it.</summary>
    private void WearByHand(IslandOutfit o)
    {
        _settings.OutfitBefore = null;
        _settings.OutfitOn = o.Name;
        Wear(o);
        Log.Write($"outfit: \"{o.Name}\" put on");
    }

    /// <summary>The island as it is now, kept under this name (an outfit of that name is overwritten, its rules kept).</summary>
    private void SaveOutfit(string name)
    {
        var o = OutfitNow(name);
        int at = _settings.Outfits.FindIndex(x => x.Name == name);
        if (at >= 0)
        {
            (o.Apps, o.From, o.To) = (_settings.Outfits[at].Apps, _settings.Outfits[at].From, _settings.Outfits[at].To);
            _settings.Outfits[at] = o;
        }
        else _settings.Outfits.Add(o);
        _settings.OutfitOn = name;
        _settings.Save();
        Log.Write($"outfit: \"{name}\" saved");
    }

    // ================================================================ rules

    private string? _ruleOutfit = "\u0001";   // the outfit a rule has on the island ("\u0001": not looked at yet)

    /// <summary>Every two seconds: a rule's outfit on while its program is in front or its hours last; after, the island as it was.</summary>
    private void CheckOutfitRules()
    {
        if (_atelier || _editMode || _settings.Outfits.Count == 0 && _settings.OutfitBefore == null) return;
        var want = OutfitByRule(_frontApp, DateTime.Now.Hour);
        if (want?.Name == _ruleOutfit) return;
        _ruleOutfit = want?.Name;
        if (want != null)
        {
            _settings.OutfitBefore ??= OutfitNow("");
            Wear(want);
            Log.Write($"outfit: \"{want.Name}\" put on by its rule");
        }
        else if (_settings.OutfitBefore is { } before)
        {
            _settings.OutfitBefore = null;
            Wear(before);
            Log.Write("outfit: its rule ended, the island as it was");
        }
    }

    /// <summary>A program in front wins over the hours; the first outfit that fits.</summary>
    private IslandOutfit? OutfitByRule(string? app, int hour) =>
        _settings.Outfits.FirstOrDefault(o => app != null && AppsOf(o).Any(a => app.Contains(a, StringComparison.OrdinalIgnoreCase)))
        ?? _settings.Outfits.FirstOrDefault(o => o.From is >= 0 and < 24 && o.To is >= 0 and < 24 && o.From != o.To && InHours(hour, o.From, o.To));

    private static IEnumerable<string> AppsOf(IslandOutfit o) =>
        o.Apps.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
              .Select(a => a.ToLowerInvariant().Replace(".exe", "")).Where(a => a.Length > 1);

    private static bool InHours(int hour, int from, int to) => from < to ? hour >= from && hour < to : hour >= from || hour < to;

    private static readonly Regex HoursPattern = new(@"^\s*(\d{1,2})\s*[-–—]\s*(\d{1,2})\s*$", RegexOptions.Compiled);

    // ================================================================ the Atelier's page and the island's menu

    private UIElement OutfitsBody()
    {
        var list = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
        void Fill()
        {
            list.Children.Clear();
            if (_settings.Outfits.Count == 0)
                list.Children.Add(AtelierHint(L.T("Пока ни одного. Настройте остров как нравится и сохраните — потом он надевается одним кликом.")));
            foreach (var o in _settings.Outfits.ToList()) list.Children.Add(OutfitRow(o, Fill));
        }
        Fill();

        var name = new TextBox { Style = (Style)FindResource("SoftBox"), Height = 30, MaxLength = 24 };
        var save = new Button { Style = (Style)FindResource("AccentPill"), Content = L.T("Сохранить как образ"), Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        save.Click += (_, _) =>
        {
            var n = name.Text.Trim();
            if (n.Length == 0) n = L.F("Образ {0}", _settings.Outfits.Count + 1);
            SaveOutfit(n);
            name.Text = "";
            Fill();
        };
        var names = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        foreach (var n in new[] { L.T("Работа"), L.T("Игры"), L.T("Вечер"), L.T("Стрим") })
        {
            var chip = new Button { Style = (Style)FindResource("GhostPill"), Content = n, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 4, 4) };
            chip.Click += (_, _) => name.Text = n;
            names.Children.Add(chip);
        }
        var export = new Button { Style = (Style)FindResource("GhostPill"), Content = L.T("Сохранить в файл…"), Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 6, 0) };
        export.Click += (_, _) => ExportOutfits();
        var import = new Button { Style = (Style)FindResource("GhostPill"), Content = L.T("Открыть файл…"), Padding = new Thickness(12, 5, 12, 5) };
        import.Click += (_, _) => { if (ImportOutfits()) Fill(); };
        return AtelierStack(
            AtelierHint(L.T("Образ — весь вид острова под именем: тема, шрифт, часы, обложка, пилюля. Надевается кликом здесь или в меню острова, а может и сам: пока открыта программа или в свои часы.")),
            list,
            AtelierLabeled(L.T("Новый образ"), AtelierStack(AtelierPlaceholder(name, L.T("Название")), names, save)),
            new WrapPanel { Margin = new Thickness(0, 10, 0, 0), Children = { export, import } });
    }

    private UIElement OutfitRow(IslandOutfit o, Action refresh)
    {
        var wear = new Button { Style = (Style)FindResource(o.Name == _settings.OutfitOn ? "AccentPill" : "GhostPill"), Content = o.Name, Padding = new Thickness(14, 5, 14, 5), ToolTip = L.T("Надеть") };
        wear.Click += (_, _) => { Remember("outfit"); WearByHand(o); refresh(); };
        var keep = new Button { Style = (Style)FindResource("IconButton"), Width = 28, Height = 28, FontSize = 12, Content = "", ToolTip = L.T("Записать в образ то, что сейчас на острове") };
        keep.Click += (_, _) => { SaveOutfit(o.Name); refresh(); };
        var drop = new Button { Style = (Style)FindResource("IconButton"), Width = 28, Height = 28, FontSize = 12, Content = "", ToolTip = L.T("Удалить образ") };
        drop.Click += (_, _) =>
        {
            _settings.Outfits.Remove(o);
            if (_settings.OutfitOn == o.Name) _settings.OutfitOn = "";
            _settings.Save();
            refresh();
        };
        var top = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(drop, Dock.Right);
        DockPanel.SetDock(keep, Dock.Right);
        top.Children.Add(drop);
        top.Children.Add(keep);
        top.Children.Add(wear);

        var apps = new TextBox { Style = (Style)FindResource("SoftBox"), Height = 28, Width = 168, MaxLength = 120, Text = o.Apps };
        apps.TextChanged += (_, _) => { o.Apps = apps.Text; _settings.SaveSoon(); _ruleOutfit = "\u0001"; };
        var hours = new TextBox { Style = (Style)FindResource("SoftBox"), Height = 28, Width = 84, MaxLength = 7, Text = o.From >= 0 && o.To >= 0 ? $"{o.From}-{o.To}" : "" };
        hours.TextChanged += (_, _) =>
        {
            var m = HoursPattern.Match(hours.Text);
            (o.From, o.To) = m.Success && int.Parse(m.Groups[1].Value) is var f and < 24 && int.Parse(m.Groups[2].Value) is var t and < 24 ? (f, t) : (-1, -1);
            _settings.SaveSoon();
            _ruleOutfit = "\u0001";
        };
        var rules = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        var appsBox = AtelierPlaceholder(apps, L.T("программы: steam, obs"));
        appsBox.Margin = new Thickness(0, 0, 6, 0);
        rules.Children.Add(appsBox);
        rules.Children.Add(AtelierPlaceholder(hours, L.T("часы: 9-18")));
        return new Border
        {
            Margin = new Thickness(0, 0, 0, 8),
            Padding = new Thickness(0, 0, 0, 8),
            BorderThickness = new Thickness(0, 0, 0, 1),
            BorderBrush = (System.Windows.Media.Brush)FindResource("ChipBg"),
            Child = new StackPanel { Children = { top, rules } },
        };
    }

    /// <summary>The island's menu: the outfits, one click each, and the way to the Atelier's page of them.</summary>
    private void FillOutfitMenu()
    {
        OutfitMenu.Items.Clear();
        foreach (var o in _settings.Outfits)
        {
            var item = new MenuItem { Header = o.Name, IsCheckable = true, IsChecked = o.Name == _settings.OutfitOn };
            var outfit = o;
            item.Click += (_, _) => WearByHand(outfit);
            OutfitMenu.Items.Add(item);
        }
        if (_settings.Outfits.Count > 0) OutfitMenu.Items.Add(new Separator());
        var edit = new MenuItem { Header = _settings.Outfits.Count > 0 ? L.T("Настроить образы…") : L.T("Сохранить нынешний вид…") };
        edit.Click += (_, _) => EnterAtelier("outfits");
        OutfitMenu.Items.Add(edit);
    }

    // ================================================================ a file of outfits

    private void ExportOutfits()
    {
        if (_settings.Outfits.Count == 0) { ShowToast("", L.T("Образов пока нет"), L.T("Сначала сохраните хотя бы один"), ms: 3000); return; }
        var dlg = new Microsoft.Win32.SaveFileDialog { FileName = "atoll-outfits.json", Filter = "Atoll (*.json)|*.json" };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(dlg.FileName, JsonSerializer.Serialize(_settings.Outfits.Select(o => OutfitForFile(o)).ToList(), new JsonSerializerOptions { WriteIndented = true }));
            ShowToast("", L.F("Образов в файле: {0}", _settings.Outfits.Count), Path.GetFileName(dlg.FileName), ms: 3500);
        }
        catch (Exception e)
        {
            Log.Write("outfits: export: " + e.Message);
            ShowToast("", L.T("Не удалось сохранить файл"), e.Message, ms: 5000);
        }
    }

    /// <summary>Read back (from this PC or someone else's): only what an outfit holds, each value checked; one of the same name is replaced.</summary>
    private bool ImportOutfits()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Atoll (*.json)|*.json" };
        if (dlg.ShowDialog(this) != true) return false;
        try
        {
            if (new FileInfo(dlg.FileName).Length > 2_000_000) throw new InvalidDataException(L.T("Файл слишком большой"));
            var read = JsonSerializer.Deserialize<List<IslandOutfit>>(File.ReadAllText(dlg.FileName)) ?? [];
            int n = 0;
            foreach (var o in read.Take(40))
            {
                if (CleanOutfit(o) is not { } ok) continue;
                _settings.Outfits.RemoveAll(x => x.Name == ok.Name);
                _settings.Outfits.Add(ok);
                n++;
            }
            _settings.Save();
            ShowToast("", L.F("Образов прочитано: {0}", n), Path.GetFileName(dlg.FileName), ms: 3500);
            return true;
        }
        catch (Exception e)
        {
            Log.Write("outfits: import: " + e.Message);
            ShowToast("", L.T("Не удалось прочитать файл"), e.Message, ms: 5000);
            return false;
        }
    }

    /// <summary>The rules stay on this PC: another PC has other programs.</summary>
    private static IslandOutfit OutfitForFile(IslandOutfit o)
    {
        var copy = JsonSerializer.Deserialize<IslandOutfit>(JsonSerializer.Serialize(o))!;
        copy.Apps = "";
        copy.From = copy.To = -1;
        return copy;
    }

    private static IslandOutfit? CleanOutfit(IslandOutfit o)
    {
        var name = (o.Name ?? "").Trim();
        if (name.Length == 0) return null;
        o.Name = name.Length > 24 ? name[..24] : name;
        o.Atelier = (o.Atelier ?? []).Where(kv => kv.Key is { Length: > 0 and < 60 } && kv.Value is { Length: < 200 }).Take(300).ToDictionary(kv => kv.Key, kv => kv.Value);
        o.Roundness = Math.Clamp(o.Roundness, 0, 100);
        o.Scale = Math.Clamp(o.Scale, 80, 130);
        o.Extra = Math.Clamp(o.Extra, PillExtraMin, PillExtraMax);
        if (o.PillClock is not ("time" or "timedate" or "date" or "custom")) o.PillClock = "time";
        if (o.PillRight is not ("weather" or "battery" or "none")) o.PillRight = "weather";
        if (o.TabIcons is not ("hover" or "always")) o.TabIcons = "hover";
        if (!Views.CharacterView.All.Any(c => c.Id == o.Character)) o.Character = "eyes";
        o.Font = (o.Font ?? "").Length > 64 ? "" : o.Font ?? "";
        o.Island = Theme.Parse(o.Island ?? "") != null ? o.Island! : "#000000";
        o.Accent = Theme.Parse(o.Accent ?? "") != null ? o.Accent! : "";
        o.ThemeId = (o.ThemeId ?? "").Length > 40 ? "" : o.ThemeId ?? "";
        o.Aura ??= "aurora";
        o.Scene ??= "";
        o.Apps = "";
        o.From = o.To = -1;
        return o;
    }
}
