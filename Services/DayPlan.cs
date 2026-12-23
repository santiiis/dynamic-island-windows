using System.Globalization;

namespace DynamicIsland.Services;

/// <summary>
/// What the morning card says and when the evening offers an alarm. Pure: the caller gives the time, the weather,
/// the events and the alarms.
/// </summary>
public static class DayPlan
{
    /// <summary>The morning card: a greeting with the weather, what the weather will do (or the date), today's first meeting.</summary>
    public static (string Title, string Text, CalendarService.Event? First) Morning(DateTime now, WeatherData? weather, IEnumerable<CalendarService.Event> events, CultureInfo culture)
    {
        string title = L.T("Доброе утро");
        string text;
        if (weather != null)
        {
            var sky = WeatherService.Describe(weather.Code);
            if (sky.Length > 1) sky = char.ToLower(sky[0], culture) + sky[1..];
            title += $" · {(int)Math.Round(weather.Temp)}°, {sky}";
            text = WeatherAdvice.Build(weather, now.ToUniversalTime() + weather.UtcOffset);   // its hours are the place's own
        }
        else
        {
            text = now.ToString("dddd, d MMMM", culture);
        }
        var first = events.Where(e => !e.AllDay && !e.IsReminder && e.Start.Date == now.Date && (e.End ?? e.Start.AddMinutes(15)) > now)
                          .OrderBy(e => e.Start).FirstOrDefault();
        return (title, text, first);
    }

    /// <summary>
    /// The evening before a meeting that starts early (5:00–10:00) with no alarm ringing before it: the meeting, and an
    /// alarm an hour before it.
    /// </summary>
    public static (CalendarService.Event Meeting, TimeSpan Alarm)? Evening(DateTime now, IEnumerable<CalendarService.Event> events, IEnumerable<Alarm> alarms)
    {
        var tomorrow = now.Date.AddDays(1);
        var meeting = events.Where(e => !e.AllDay && !e.IsReminder && e.Start.Date == tomorrow && e.Start.Hour is >= 5 and < 10)
                            .OrderBy(e => e.Start).FirstOrDefault();
        if (meeting == null) return null;
        // an alarm that wakes for it: one ringing in the six hours before it (not tonight's 23:00 one)
        var from = meeting.Start.AddHours(-6);
        if (alarms.Any(a => AlarmService.Next(a, from) is { } ring && ring <= meeting.Start)) return null;
        var at = meeting.Start.AddHours(-1);
        return (meeting, new TimeSpan(at.Hour, at.Minute / 5 * 5, 0));
    }

    /// <summary>The clock widget shows (and lets one edit) this many.</summary>
    public const int MaxAlarms = 4;

    /// <summary>
    /// A one-time alarm for that time: an old one-time alarm that has rung is used again, so they don't pile up (one
    /// the user only turned off is theirs and kept). Null when all the places are taken: a fifth alarm would ring
    /// with no way to see or turn it off.
    /// </summary>
    public static Alarm? SetOnce(List<Alarm> alarms, TimeSpan time, string label, DateTime now)
    {
        var a = alarms.FirstOrDefault(x => x.Days == 0 && x.Enabled && x.Time == time)
                ?? alarms.FirstOrDefault(x => x.Days == 0 && !x.Enabled && x.Snoozed == null && x.LastRang != default);
        if (a == null)
        {
            if (alarms.Count >= MaxAlarms) return null;
            alarms.Add(a = new Alarm());
        }
        a.Time = time;
        a.Days = 0;
        a.Label = label;
        a.Enabled = true;
        a.LastRang = default;
        AlarmService.Arm(a, now);
        return a;
    }
}
