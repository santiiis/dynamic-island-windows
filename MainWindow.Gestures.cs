using System.Windows.Input;
using System.Windows.Threading;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// The island's gestures, each the user's choice (Settings → Behaviour): the wheel over the folded pill, a double
/// click on it, the middle button anywhere on the island. With a double click chosen, a single one waits a moment to
/// be sure it is single.
/// </summary>
public partial class MainWindow
{
    private static (string Id, string Name)[] GestureActions() =>
    [
        ("none", L.T("Ничего")), ("play", L.T("Пауза")), ("next", L.T("Следующий трек")), ("mute", L.T("Без звука")),
        ("pin", L.T("Закрепить")), ("region", L.T("Снимок области")), ("hide", L.T("Спрятать")), ("atelier", L.T("Ателье")), ("output", L.T("Колонки ↔ наушники")),
    ];

    private static (string Id, string Name)[] WheelActions() =>
    [
        ("live", L.T("Активности")), ("volume", L.T("Громкость")), ("track", L.T("Треки")), ("none", L.T("Ничего")),
    ];

    // a double click quicker than this counts (Windows' own time is often half a second: too long a wait for one click)
    private readonly DispatcherTimer _singleClick = new() { Interval = TimeSpan.FromMilliseconds(Math.Clamp(System.Windows.Forms.SystemInformation.DoubleClickTime, 200, 320)) };

    private void InitGestures()
    {
        _singleClick.Tick += (_, _) =>
        {
            _singleClick.Stop();
            if (_mode == Mode.Compact && !_editMode && !_hidden) OpenSmart();
        };
        Island.PreviewMouseDown += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Middle || _settings.MiddleClickAction is "" or "none" || _hidden || _atelier) return;
            e.Handled = true;
            RunGesture(_settings.MiddleClickAction);
        };
    }

    /// <summary>The folded pill clicked: open it now, or (a double click chosen) once no second click follows.</summary>
    private void PillClicked()
    {
        if (_settings.DoubleClickAction is "" or "none") { OpenSmart(); return; }
        _singleClick.Stop();
        _singleClick.Start();
    }

    /// <summary>The second press of a double click on the folded pill: its action, and the pill stays folded.</summary>
    private bool TakeDoubleClick(MouseButtonEventArgs e)
    {
        if (e.ClickCount < 2 || !_singleClick.IsEnabled) return false;
        _singleClick.Stop();
        e.Handled = true;
        RunGesture(_settings.DoubleClickAction);
        return true;
    }

    /// <summary>The wheel over the folded pill: through the live activities (as it always was), the volume, the tracks, or nothing.</summary>
    private void WheelGesture(int delta)
    {
        switch (_settings.WheelAction)
        {
            case "volume":
                _audio.Master = Math.Clamp(_audio.Master + (delta > 0 ? 0.04f : -0.04f), 0f, 1f);
                break;
            case "track":
                _ = delta > 0 ? _media.Previous() : _media.Next();
                break;
            case "none":
                break;
            default:
                SwitchLive(delta < 0 ? 1 : -1);
                break;
        }
    }

    private void RunGesture(string id)
    {
        Log.Write("gesture: " + id);
        switch (id)
        {
            case "play": _ = _media.TogglePlayPause(); break;
            case "next": _ = _media.Next(); break;
            case "mute":
                _audio.MasterMuted = !_audio.MasterMuted;
                ShowToast(_audio.MasterMuted ? "" : "", _audio.MasterMuted ? L.T("Звук выключен") : L.T("Звук включён"), "", ms: 1500);
                break;
            case "pin":
                SetPinned(!_userPinned);
                if (_userPinned && _mode == Mode.Compact) Expand();
                break;
            case "region": _ = RunAction("region"); break;
            case "hide": HideIsland(animate: true); break;
            case "atelier": EnterAtelier("pill"); break;
            case "output": _ = SwitchOutput(); break;
        }
    }
}
