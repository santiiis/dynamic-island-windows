using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Speakers ↔ headphones in one click: «Вывод звука» in the control centre, a gesture of the user's choice and the
/// island menu. A note beside the island says where the sound went.
/// </summary>
public partial class MainWindow
{
    private void InitOutputs()
    {
        IslandMenu.Opened += (_, _) => _ = FillOutputMenu();
    }

    /// <summary>Demo / recording: two made-up outputs; switching them never touches the real ones.</summary>
    private List<AudioOutputs.Output> DemoOutputs() =>
    [
        new("demo-speakers", D("Динамики", "Speakers"), false, !_demoToggles["out"]),
        new("demo-headphones", D("Наушники", "Headphones"), true, _demoToggles["out"]),
    ];

    private async Task<List<AudioOutputs.Output>> OutputsAsync() =>
        Settings.ReadOnly ? DemoOutputs() : await Task.Run(AudioOutputs.List);

    private static string OutputGlyph(AudioOutputs.Output? o) => o?.Headphones == true ? "" : "";

    /// <summary>The next output (of two: the other one) becomes the one everything plays through.</summary>
    private async Task SwitchOutput()
    {
        var all = await OutputsAsync();
        if (AudioOutputs.Next(all) is { } next) { await UseOutput(next); return; }
        var only = all.FirstOrDefault();
        ShowKeyPill(OutputGlyph(only), only == null ? L.T("Выходов звука нет") : Shorten(only.Name, 28), L.T("другого выхода нет"), null, kind: "output");
    }

    private async Task UseOutput(AudioOutputs.Output o)
    {
        bool ok = true;
        if (Settings.ReadOnly) _demoToggles["out"] = o.Headphones;
        else ok = await Task.Run(() => AudioOutputs.MakeDefault(o.Id));
        Log.Write("audio output: " + (ok ? (o.Headphones ? "headphones" : "speakers") : "Windows refused"));
        if (!ok)
        {
            ShowToast("", L.T("Не удалось сменить вывод звука"), L.T("Откройте «Параметры → Звук»"), OpenSoundSettings, ms: 5000);
            return;
        }
        ShowKeyPill(OutputGlyph(o), Shorten(o.Name, 28), L.T("теперь звук здесь"), Color.FromRgb(0x0A, 0x84, 0xFF), kind: "output");
        if (SystemPage.IsVisible) _ = RefreshControlsAsync();
    }

    private static void OpenSoundSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:sound") { UseShellExecute = true }); }
        catch (Exception e) { Log.Write("audio output: settings: " + e.Message); }
    }

    /// <summary>The control centre's circle: the output playing now; lit while it is headphones, dim with nothing to switch to.</summary>
    private void PaintOutput(List<AudioOutputs.Output> all)
    {
        var now = all.FirstOrDefault(o => o.IsDefault);
        if (_toggles.TryGetValue("out", out var t)) ((TextBlock)t.Circle.Child).Text = OutputGlyph(now);
        Paint("out", all.Count < 2 ? null : now?.Headphones == true, now?.Name ?? L.T("нет выхода"));
    }

    private async Task FillOutputMenu()
    {
        var all = await OutputsAsync();
        OutputMenu.Items.Clear();
        OutputMenuIcon.Text = OutputGlyph(all.FirstOrDefault(o => o.IsDefault));
        foreach (var o in all)
        {
            // a TextBlock: a device name with "_" in it would lose it to the menu's access keys
            var item = new MenuItem { Header = new TextBlock { Text = o.Name }, IsCheckable = true, IsChecked = o.IsDefault };
            var output = o;
            item.Click += (_, _) => { if (!output.IsDefault) _ = UseOutput(output); };
            OutputMenu.Items.Add(item);
        }
        if (all.Count == 0) OutputMenu.Items.Add(new MenuItem { Header = L.T("Выходов звука нет"), IsEnabled = false });
        OutputMenu.Items.Add(new Separator());
        var settings = new MenuItem { Header = L.T("Параметры звука…") };
        settings.Click += (_, _) => OpenSoundSettings();
        OutputMenu.Items.Add(settings);
    }
}
