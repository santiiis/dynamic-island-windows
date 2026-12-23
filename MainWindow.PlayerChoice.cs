using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// The Music tab's source line opens a menu (the beta testers asked for it): every player Windows knows of, the one
/// shown ticked and the ones playing marked — a click follows that one — and "Open the player" brings its window up.
/// </summary>
public partial class MainWindow
{
    private string? _sourceShown;

    private void ShowTrackSource(string name)
    {
        if (name == _sourceShown) return;
        _sourceShown = name;
        TrackSource.Inlines.Clear();
        if (name.Length == 0) return;
        TrackSource.Inlines.Add(new Run(name));
        TrackSource.Inlines.Add(new Run("  ") { FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 8 });
        TrackSource.ToolTip ??= L.T("Выбрать плеер");
    }

    private void TrackSource_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var current = _lastMedia?.AppId ?? "";
        var menu = new ContextMenu { PlacementTarget = TrackSource, Placement = PlacementMode.Bottom };
        // two tabs of one browser are one app to Windows: it lets us follow the app, not the tab
        foreach (var app in MediaSessions().GroupBy(s => s.AppId, StringComparer.OrdinalIgnoreCase))
        {
            var appId = app.Key;
            var name = app.First().Name.Length > 0 ? app.First().Name : appId;
            var item = new MenuItem
            {
                Header = app.Any(s => s.Playing) ? L.F("{0} · играет", name) : name,
                IsChecked = string.Equals(appId, current, StringComparison.OrdinalIgnoreCase),
            };
            item.Click += (_, _) => { _media.Choose(appId); UpdateMediaUi(); };
            menu.Items.Add(item);
        }
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        var open = new MenuItem { Header = L.T("Открыть плеер"), IsEnabled = current.Length > 0 && !MediaService.IsOwn(current) };
        open.Click += (_, _) => OpenPlayer();
        menu.Items.Add(open);
        menu.IsOpen = true;
#if DEBUG
        _openMenuForTests = menu;
#endif
    }

    /// <summary>
    /// The player shown, brought forward: its window (a browser's: the one playing the song), else the app started
    /// again — a player living in the tray comes back that way, and Windows starts a Store or web app or shows it.
    /// </summary>
    private void OpenPlayer()
    {
        var m = _lastMedia;
        if (m == null || m.AppId.Length == 0) return;
        var names = PlayerProcessNames(m.AppId);
        var window = Native.WindowOf(names, m.Title);
        if (window != IntPtr.Zero)
        {
            if (Native.IsIconic(window)) Native.ShowWindow(window, 9);   // SW_RESTORE
            Native.SetForegroundWindow(window);
            return;
        }
        try
        {
            if (m.AppId.Contains('!') || m.AppId.Contains("._crx_", StringComparison.OrdinalIgnoreCase))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", @"shell:AppsFolder\" + m.AppId) { UseShellExecute = true });
                return;
            }
            string? exe = null;
            foreach (var n in names)
                foreach (var p in Process.GetProcessesByName(n))
                    using (p)
                        try { exe ??= p.MainModule?.FileName; }
                        catch (System.ComponentModel.Win32Exception) { /* another user's or an elevated process: not ours to start */ }
            if (exe != null)
            {
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
                return;
            }
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Write($"open player {m.AppId}: {e.Message}");
        }
        ShowToast("", L.T("Плеер"), L.T("Окно плеера не найдено"));
    }

    /// <summary>Which processes a media app id stands for: "Spotify.exe", "…SpotifyMusic_…!Spotify", "Chrome._crx_…", Firefox's hash.</summary>
    internal static string[] PlayerProcessNames(string aumid)
    {
        if (aumid.Contains("yandex", StringComparison.OrdinalIgnoreCase) && aumid.Contains("music", StringComparison.OrdinalIgnoreCase))
            return ["Яндекс Музыка", "Yandex Music"];
        var crx = aumid.IndexOf("._crx_", StringComparison.OrdinalIgnoreCase);
        var name = crx > 0 ? aumid[..crx] : aumid;
        var bang = name.LastIndexOf('!');
        if (bang >= 0) name = name[(bang + 1)..];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        if (name.Length >= 12 && name.All(Uri.IsHexDigit)) return ["firefox"];   // Firefox reports a hash of its folder
        return [name.Equals("MSEdge", StringComparison.OrdinalIgnoreCase) ? "msedge" : name];
    }
}
