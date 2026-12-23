using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// The sleep timer (the Timer tab, the island menu): after so many minutes or at the end of the track the music
/// pauses, or the PC sleeps or shuts down. The pill counts down; a minute before, a card offers ten minutes more.
/// </summary>
public partial class MainWindow
{
    private readonly SleepTimer _sleep = new();
    private static readonly int[] SleepPresetMinutes = [15, 30, 45, 60, 90];
    private static readonly Color SleepPurple = Color.FromRgb(0xAF, 0x52, 0xDE);
    private readonly SolidColorBrush _sleepBrush = new(SleepPurple);
    /// <summary>The action itself; a test run (Debug only) puts a recorder here, so nothing pauses, sleeps or shuts down.</summary>
    private Action<string>? _sleepDo = null;
    private TextBlock? _sleepLine;
    private WrapPanel? _sleepPresets;
    private StackPanel? _sleepRunning;
    private bool _sleepShownOn;
    private string? _sleepCardTitle;

    private static (string Id, string Name)[] SleepActions() =>
        [("pause", L.T("Пауза музыки")), ("sleep", L.T("Сон")), ("shutdown", L.T("Выключение"))];

    private static string SleepSpan(int minutes) => minutes < 60 ? L.F("{0} мин", minutes) : minutes == 60 ? L.T("1 ч") : L.T("1,5 ч");

    private void InitSleepTimer()
    {
        var tile = SleepTile();
        tile.Margin = new Thickness(0, 10, 0, 0);
        TimerPage.Children.Add(tile);
        IslandMenu.Opened += (_, _) => FillSleepMenu();
    }

    // ================================================================ the timer

    /// <summary>
    /// The player's track: what "till the end of the track" waits to end. The player's own state, not what the island
    /// shows (it hides a song paused for two minutes, which must not look like the song ending).
    /// </summary>
    private string? PlayingTrack() => _playerMedia is { } m && m.Title.Length > 0 ? m.AppId + "\n" + m.Title + "\n" + m.Artist : null;

    private TimeSpan? TrackLeft()
    {
        if (_playerMedia is not { } m || m.Duration <= TimeSpan.Zero) return null;
        var left = m.Duration - m.CurrentPosition;
        return left < TimeSpan.Zero ? TimeSpan.Zero : left;
    }

    private void StartSleep(TimeSpan span)
    {
        _sleep.Start(span, DateTime.Now);
        SleepStarted();
    }

    private void StartSleepAtTrackEnd()
    {
        if (_lastMedia?.IsPlaying != true || PlayingTrack() is not { } track)
        {
            ShowToast("", L.T("Сейчас ничего не играет"), L.T("Таймер до конца трека ждёт, пока играет музыка"), ms: 3000);
            return;
        }
        _sleep.StartTrack(track, DateTime.Now);
        SleepStarted();
    }

    private void SleepStarted()
    {
        Log.Write("sleep timer: " + (_sleep.Until is { } u ? $"{Math.Round((u - DateTime.Now).TotalMinutes)} min" : "till the end of the track") + ", then " + _settings.SleepAction);
        HideSleepCard();
        _liveChoice = "sleep";   // the countdown on the pill at once; the wheel goes back to the music
        UpdateSleepTile();
        UpdateLive();
    }

    private void MoreSleep()
    {
        if (!_sleep.Active) return;
        _sleep.More(TimeSpan.FromMinutes(10), DateTime.Now, TrackLeft());
        HideSleepCard();
        Log.Write("sleep timer: +10 min");
        UpdateSleepTile();
    }

    private void CancelSleep()
    {
        if (!_sleep.Active) return;
        _sleep.Cancel();
        HideSleepCard();
        Log.Write("sleep timer: cancelled");
        UpdateSleepTile();
    }

    private long _sleepWall;
    private ulong _sleepAwake;

    /// <summary>Once a second (the slow tick).</summary>
    private void WatchSleepTimer()
    {
        if (!_sleep.Active) { _sleepWall = 0; return; }
        // how long the PC slept since the tick before: the clock went on, the awake time did not
        long wall = DateTime.UtcNow.Ticks;
        Native.QueryUnbiasedInterruptTime(out ulong awake);
        var asleep = _sleepWall == 0 ? TimeSpan.Zero : TimeSpan.FromTicks(Math.Max(0, wall - _sleepWall - (long)(awake - _sleepAwake)));
        (_sleepWall, _sleepAwake) = (wall, awake);
        switch (_sleep.Tick(DateTime.Now, PlayingTrack(), TrackLeft(), asleep))
        {
            case SleepTimer.Step.Warn: WarnSleep(); break;
            case SleepTimer.Step.Act: _ = SleepNow(_settings.SleepAction); break;
            case SleepTimer.Step.Missed: Log.Write("sleep timer: the PC was asleep at the time: nothing done"); break;
        }
        UpdateSleepTile();
    }

    private void WarnSleep()
    {
        _sleepCardTitle = _settings.SleepAction switch
        {
            "sleep" => L.T("Через минуту компьютер уснёт"),
            "shutdown" => L.T("Через минуту компьютер выключится"),
            _ => L.T("Через минуту музыка встанет на паузу"),
        };
        ShowDayCard("", SleepPurple, _sleepCardTitle, L.T("Таймер сна"), null, 60000,
            [(L.T("+10 мин"), () => MoreSleep()), (L.T("Отменить таймер"), () => CancelSleep())], sticky: true);
        Log.Write("sleep timer: a minute left");
    }

    private void HideSleepCard()
    {
        // only the sleep card: the morning or evening one may have taken its place meanwhile
        if (_sleepCardTitle != null && _dayCard is { } card && card.TestState.Shown && card.TestState.Title == _sleepCardTitle) card.Hide(animate: true);
        _sleepCardTitle = null;
    }

    private async Task SleepNow(string action)
    {
        HideSleepCard();
        Log.Write("sleep timer: time: " + action);
        if (_sleepDo != null) { _sleepDo(action); return; }
        if (Settings.ReadOnly)   // demo and test runs: the user's own player and PC are left alone
        {
            ShowToast("", L.T("Таймер сна"), L.T("Время вышло"), badge: _sleepBrush, ms: 3000);
            return;
        }
        try
        {
            if (_lastMedia?.IsPlaying == true) await _media.PauseCurrent();
            if (action == "sleep") ControlCenter.Sleep();
            else if (action == "shutdown") ControlCenter.ShutDown();
            else ShowToast("", L.T("Таймер сна"), L.T("Музыка на паузе"), badge: _sleepBrush, ms: 4000);
        }
        catch (Exception e) { Log.Write("sleep timer: " + action + ": " + e.GetType().Name + ": " + e.Message); }
    }

    /// <summary>The pill: the time left (of the track, too, when the player tells it).</summary>
    private string SleepPillText()
    {
        if (_sleep.Left(DateTime.Now, PlayingTrack(), TrackLeft()) is not { } l) return L.T("до конца трека");
        return l.TotalHours >= 1 ? $"{(int)l.TotalHours}:{l.Minutes:00}:{l.Seconds:00}" : $"{l.Minutes:00}:{l.Seconds:00}";
    }

    private double SleepProgress() => _sleep.Progress(DateTime.Now, PlayingTrack(), TrackLeft(), _playerMedia?.Duration ?? TimeSpan.Zero);

    private string SleepStatus()
    {
        string action = _settings.SleepAction;
        if (_sleep.Until is not { } u)
            return action switch
            {
                "sleep" => L.T("Компьютер уснёт, когда кончится трек"),
                "shutdown" => L.T("Компьютер выключится, когда кончится трек"),
                _ => L.T("Музыка встанет на паузу, когда кончится трек"),
            };
        string at = u.ToString(_settings.Clock12 ? "h:mm" : "HH:mm", L.Culture);
        string text = action switch
        {
            "sleep" => L.F("Компьютер уснёт в {0}", at),
            "shutdown" => L.F("Компьютер выключится в {0}", at),
            _ => L.F("Музыка встанет на паузу в {0}", at),
        };
        return text + " · " + L.F("через {0} мин", Math.Max(1, (int)Math.Ceiling((u - DateTime.Now).TotalMinutes)));
    }

    // ================================================================ the Timer tab

    private Border SleepTile()
    {
        var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        foreach (var (id, name) in SleepActions())
        {
            var chip = new RadioButton { Style = (Style)FindResource("Segment"), GroupName = "SleepAction", Content = name, IsChecked = _settings.SleepAction == id, Margin = new Thickness(0, 0, 4, 4) };
            chip.Checked += (_, _) => { _settings.SleepAction = id; _settings.Save(); UpdateSleepTile(); };
            chips.Children.Add(chip);
        }
        _sleepPresets = new WrapPanel();
        foreach (var m in SleepPresetMinutes)
        {
            var b = new Button { Style = (Style)FindResource("Pill"), Content = SleepSpan(m), Padding = new Thickness(11, 5, 11, 5), Margin = new Thickness(0, 0, 6, 6) };
            b.Click += (_, _) => StartSleep(TimeSpan.FromMinutes(m));
            _sleepPresets.Children.Add(b);
        }
        var track = new Button { Style = (Style)FindResource("Pill"), Content = L.T("До конца трека"), Padding = new Thickness(11, 5, 11, 5), Margin = new Thickness(0, 0, 6, 6) };
        track.Click += (_, _) => StartSleepAtTrackEnd();
        _sleepPresets.Children.Add(track);

        var more = new Button { Style = (Style)FindResource("AccentPill"), Content = L.T("+10 мин"), Margin = new Thickness(0, 0, 8, 0) };
        more.Click += (_, _) => MoreSleep();
        var cancel = new Button { Style = (Style)FindResource("GhostPill"), Content = L.T("Отменить таймер") };
        cancel.Click += (_, _) => CancelSleep();
        _sleepRunning = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0), Children = { more, cancel } };
        _sleepLine = new TextBlock { Style = (Style)FindResource("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };

        var tile = SettingsTile(L.T("ТАЙМЕР СНА"), chips, _sleepPresets, _sleepLine, _sleepRunning);
        UpdateSleepTile();
        return tile;
    }

    private void UpdateSleepTile()
    {
        if (_sleepLine == null || _sleepPresets == null || _sleepRunning == null) return;
        bool on = _sleep.Active;
        _sleepPresets.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        _sleepRunning.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        _sleepLine.Text = on ? SleepStatus() : L.T("Остров досчитает в пилюле, а за минуту до конца спросит, не продлить ли.");
        if (on != _sleepShownOn)
        {
            _sleepShownOn = on;
            if (TimerPage.IsVisible) Remeasure();
        }
    }

    // ================================================================ the island menu

    private void FillSleepMenu()
    {
        SleepMenu.Items.Clear();
        void Add(string header, Action click)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => click();
            SleepMenu.Items.Add(item);
        }
        if (_sleep.Active)
        {
            SleepMenu.Items.Add(new MenuItem { Header = SleepStatus(), IsEnabled = false });
            Add(L.T("+10 мин"), MoreSleep);
            Add(L.T("Отменить таймер"), CancelSleep);
            return;
        }
        var then = SleepActions().FirstOrDefault(a => a.Id == _settings.SleepAction);
        SleepMenu.Items.Add(new MenuItem { Header = L.F("{0} через…", then.Name ?? SleepActions()[0].Name), IsEnabled = false });
        foreach (var m in SleepPresetMinutes) Add(SleepSpan(m), () => StartSleep(TimeSpan.FromMinutes(m)));
        if (_lastMedia?.IsPlaying == true) Add(L.T("До конца трека"), StartSleepAtTrackEnd);
        SleepMenu.Items.Add(new Separator());
        Add(L.T("Настроить…"), () => OpenTab(TabTimer));
    }
}
