using System.Globalization;
using System.Windows.Controls;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// The day's two cards below the island: in the morning, the first time someone sits down at the PC, the weather,
/// what it will do and the first meeting; in the evening before an early meeting with no alarm before it, an offer
/// to set one. Each once a day, each can be turned off (Settings → Notifications).
/// </summary>
public partial class MainWindow
{
    private Views.SideToast? _dayCard;
    private DateTime _activeAt;      // the last second someone was at the PC
    private DateTime? _backAt;       // they sat down this morning after being away (or the island started then)

    /// <summary>Once a second (the slow tick).</summary>
    private void WatchDay()
    {
        if (Settings.ReadOnly || IsToolRun || Native.IdleSeconds() > 20) return;
        var now = DateTime.Now;
        // away two hours or more (the night, sleep: the ticks stop then too), or the first second since the start
        if (_activeAt == default || now - _activeAt > TimeSpan.FromHours(2)) _backAt = now.Hour is >= 4 and < 12 ? now : null;
        _activeAt = now;
        if (_hidden || _fullscreenHidden || _fullscreenFront) return;

        if (_backAt is { } back && _settings.MorningCard && now.Hour is >= 5 and < 12 && _settings.MorningShownOn.Date != now.Date
            && (_lastWeather != null || now - back > TimeSpan.FromSeconds(90)))   // a moment for the weather after a cold start
        {
            _backAt = null;
            _settings.MorningShownOn = now;
            _settings.Save();
            ShowMorningCard(now);
        }
        else if (_settings.EveningAlarm && now.Hour >= 19 && _settings.EveningShownOn.Date != now.Date
                 && DayPlan.Evening(now, _calendar.Upcoming(2), _settings.Alarms) is { } offer)
        {
            _settings.EveningShownOn = now;
            _settings.Save();
            OfferAlarm(offer.Meeting, offer.Alarm);
        }
    }

    private void ShowDayCard(string glyph, Color badge, string title, string? text, Action? onClick, int ms, IReadOnlyList<(string, Action)>? buttons = null, bool sticky = false)
    {
        _dayCard ??= new Views.SideToast { HideFromCapture = HideFromCapture };
        _dayCard.Show(AlarmCardPlace(), glyph, new SolidColorBrush(badge), title, text, onClick, ms, buttons, under: true, sticky: sticky);
    }

    private void ShowMorningCard(DateTime now)
    {
        var culture = L.Culture;
        var (title, text, first) = DayPlan.Morning(now, _lastWeather, _calendar.Upcoming(1), culture);
        var buttons = first == null ? null : new List<(string, Action)>
        {
            (first.Start.ToString(_settings.Clock12 ? "h:mm" : "HH:mm", culture) + " " + Shorten(first.Title, 16), () => OpenTab(TabCalendar)),
        };
        string glyph = _lastWeather is { } w ? WeatherService.Glyph(w.Code, w.IsDay) : "";
        ShowDayCard(glyph, Color.FromRgb(0xFF, 0x9F, 0x0A), title, text, () => OpenTab(_lastWeather != null ? TabWeather : TabCalendar), 15000, buttons);
        Log.Write("day: morning card");
    }

    private void OfferAlarm(CalendarService.Event meeting, TimeSpan at)
    {
        var culture = L.Culture;
        string clock = _settings.Clock12 ? "h:mm" : "HH:mm";
        string when = DateTime.Today.Add(at).ToString(clock, culture);
        ShowDayCard("", ClockOrange, L.F("Завтра в {0} — {1}", meeting.Start.ToString(clock, culture), Shorten(meeting.Title, 22)),
            L.T("Будильника до неё нет"), null, 30000,
            [(L.F("Будильник на {0}", when), () => SetAlarmFor(meeting, at)), (L.T("Не надо"), () => { })], sticky: true);
        Log.Write("day: evening alarm offered");
    }

    private void SetAlarmFor(CalendarService.Event meeting, TimeSpan at)
    {
        if (Settings.ReadOnly) return;
        if (DayPlan.SetOnce(_settings.Alarms, at, meeting.Title, DateTime.Now) == null)
        {
            ShowToast("", L.T("Будильник не поставлен"), L.F("Будильников уже {0} — удалите ненужный в виджете часов", DayPlan.MaxAlarms), null, new SolidColorBrush(ClockOrange));
            return;
        }
        _settings.Save();
        ShowToast("", L.F("Будильник на {0}", DateTime.Today.Add(at).ToString(_settings.Clock12 ? "h:mm" : "HH:mm", L.Culture)), meeting.Title, null, new SolidColorBrush(ClockOrange));
    }

    // ================================================================ Settings → Notifications

    private Border DayTile() => SettingsTile(L.T("УТРО И ВЕЧЕР"),
        SettingsSwitch(L.T("Утренняя карточка: погода, что взять с собой и первая встреча"), () => _settings.MorningCard, v => _settings.MorningCard = v),
        SettingsSwitch(L.T("Вечером предлагать будильник перед ранней встречей"), () => _settings.EveningAlarm, v => _settings.EveningAlarm = v),
        SettingsHint(L.T("Карточка появляется под островом раз в день: утром — когда вы впервые садитесь за компьютер, вечером — если завтра встреча до 10:00, а будильника перед ней нет.")));
}
