using System.Globalization;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace DynamicIsland.Services;

/// <summary>Upcoming events: the user's own reminders + any calendar's secret ICS link (Google, Outlook, Яндекс…).</summary>
public sealed partial class CalendarService
{
    /// <summary>An event or a reminder (local time). End: when it is over (none known: 15 minutes after it starts).</summary>
    public sealed record Event(string Title, DateTime Start, bool AllDay, bool IsReminder, string? Link = null, DateTime? End = null);

    [GeneratedRegex(@"https://[^\s\\""<>,;]+")]
    private static partial Regex Url();

    private static readonly string[] CallHosts =
        ["zoom.us", "meet.google.com", "teams.microsoft.com", "teams.live.com", "telemost.yandex.ru", "webex.com", "meet.jit.si",
         "discord.gg", "discord.com", "whereby.com", "salutejazz.ru", "jazz.sber.ru", "ktalk.ru", "skype.com", "meet.vk.com"];

    /// <summary>The address of the call an event is about: a known meeting site in its fields, else its own URL.</summary>
    private static string? CallLink(Dictionary<string, (string Params, string Value)> e)
    {
        string? first = null;
        foreach (var key in new[] { "X-GOOGLE-CONFERENCE", "X-MICROSOFT-SKYPETEAMSMEETINGURL", "URL", "LOCATION", "DESCRIPTION" })
        {
            if (!e.TryGetValue(key, out var f)) continue;
            foreach (Match m in Url().Matches(Unescape(f.Value)))
            {
                var link = m.Value.TrimEnd('.', ')', ']');
                if (!SafeShell.IsWebUrl(link, out var uri)) continue;
                if (CallHosts.Any(h => uri!.Host == h || uri.Host.EndsWith("." + h))) return link;
                if (key is "URL" or "X-GOOGLE-CONFERENCE" or "X-MICROSOFT-SKYPETEAMSMEETINGURL") first ??= link;
            }
        }
        return first;
    }

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private List<Event> _ics = [];
    private DateTime _icsLoaded;
    private string _icsUrl = "";
    private Task? _loading;

    public string? Error { get; private set; }

    /// <summary>How far ahead the calendar is read: the month card and the next 31 days need it all (14 days were read before).</summary>
    public const int DaysAhead = 40;

    public async Task RefreshAsync(bool force = false)
    {
        var url = Settings.Current.CalendarIcs.Trim();
        if (url.Length == 0) { _ics = []; _icsUrl = ""; Error = null; return; }
        // another address: the old calendar's events go at once, not after 15 minutes
        if (url != _icsUrl) { _ics = []; _icsLoaded = default; _icsUrl = url; force = true; }
        if (!force && DateTime.Now - _icsLoaded < TimeSpan.FromMinutes(15)) return;
        // one download at a time: asked again meanwhile (the address was changed), it waits for that one, which goes
        // on to read the new address (the list stayed empty till the next refresh, a quarter of an hour later)
        if (_loading is { IsCompleted: false } busy) { await busy; return; }
        _loading = Load();
        await _loading;
    }

    private async Task Load()
    {
        while (_icsUrl.Length > 0)
        {
            var want = _icsUrl;
            try
            {
                var fetch = want.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase) ? "https://" + want[9..] : want;
                var text = await Http.GetStringAsync(fetch);
                if (want != _icsUrl) continue;   // the address changed meanwhile: the new one
                _ics = Parse(text, DateTime.Now.AddDays(-1), DateTime.Now.AddDays(DaysAhead));
                _icsLoaded = DateTime.Now;
                Error = null;
            }
            catch (Exception e)
            {
                if (want != _icsUrl) continue;
                Error = e.Message;   // the events read before stay
            }
            return;
        }
    }

    public List<Event> Upcoming(int days = 7)
    {
        var now = DateTime.Now;
        var reminders = Settings.Current.Reminders
            .Where(r => r.When > now.AddMinutes(-30))
            .Select(r => new Event(r.Title, r.When, false, true));
        return _ics.Concat(reminders)
            // a meeting stays while it goes on (until its end), not 15 minutes after it began
            .Where(e => e.AllDay ? (e.End is { } ae ? ae > now : e.Start.Date >= now.Date)
                                 : e.End is { } end && end > e.Start ? end > now : e.Start > now.AddMinutes(-15))
            .Where(e => e.Start < now.AddDays(days))
            .OrderBy(e => e.Start)
            .ToList();
    }

    // -------------------------------------------------------------- "when" parsing for quick reminders

    /// <summary>"18:30", "завтра 9:00", "завтра 9.05", "через 20 мин", "через 3 дня", "через 2 месяца", "15.11 14:00", "tomorrow 3pm".</summary>
    public static DateTime? ParseWhen(string s) => ParseWhen(s, DateTime.Now);

    /// <summary>
    /// The same at a given moment (tests). A time asked for "today" that has passed stays in the past (the caller says
    /// so); without a day word a passed time means tomorrow.
    /// </summary>
    public static DateTime? ParseWhen(string s, DateTime now)
    {
        s = s.Trim().ToLowerInvariant();

        // "через 20 мин", "через 3 дня", "через 2 недели", "через 2 месяца", "in 2 months", "en 3 días", "20分钟后"
        var rel = Regex.Match(s, @"(?:через|in|en|em|dentro de|за)\s+(\d+)\s*([a-zа-яёіїєíú]+|分钟|小时|天|周|个月)");
        if (!rel.Success) rel = Regex.Match(s, @"(\d+)\s*(分钟|小时|天|周|个月)后?");
        if (rel.Success && int.TryParse(rel.Groups[1].Value, out int n))
        {
            if (Later(now, n, rel.Groups[2].Value) is not { } at) return null;   // a unit it doesn't know: not guessed
            // "через 2 часа 30 минут": the next pairs too
            var rest = s[(rel.Index + rel.Length)..];
            for (var more = Regex.Match(rest, @"^\s*(?:,|и|і|and|y|und|e)?\s*(\d+)\s*([a-zа-яёіїєíú]+)"); more.Success; more = Regex.Match(rest, @"^\s*(?:,|и|і|and|y|und|e)?\s*(\d+)\s*([a-zа-яёіїєíú]+)"))
            {
                if (Later(at, int.Parse(more.Groups[1].Value), more.Groups[2].Value) is not { } further) break;
                at = further;
                rest = rest[more.Length..];
            }
            return at;
        }

        string[] dayAfter = ["послезавтра", "післязавтра", "day after tomorrow", "pasado mañana", "übermorgen", "depois de amanhã", "后天"];
        string[] tomorrow = ["завтра", "tomorrow", "mañana", "morgen", "amanhã", "明天"];
        string[] today = ["сегодня", "сьогодні", "today", "hoy", "heute", "hoje", "今天"];
        var day = now.Date;
        bool dayWord = false;
        if (dayAfter.Any(s.Contains)) { day = day.AddDays(2); dayWord = true; }
        else if (tomorrow.Any(s.Contains)) { day = day.AddDays(1); dayWord = true; }
        else if (today.Any(s.Contains)) dayWord = true;

        // "3pm", "3:30 pm", "11 am"
        var ampm = Regex.Match(s, @"\b(\d{1,2})(?::(\d{2}))?\s*(a\.?m\.?|p\.?m\.?)(?![a-z])");
        // "15.11" is a date, "9.05" after "завтра" or "14.30" is a time: a dotted pair is a time when a day word comes with
        // it, when its second number can't be a month, or when no other time is written
        var date = Regex.Match(s, @"(\d{1,2})\.(\d{1,2})(?:\.(\d{2,4}))?");
        bool dottedTime = false;
        if (date.Success && !date.Groups[3].Success)
        {
            int a = int.Parse(date.Groups[1].Value), b = int.Parse(date.Groups[2].Value);
            bool otherTime = Regex.IsMatch(s.Remove(date.Index, date.Length), @"\d{1,2}:\d{2}") || ampm.Success;
            bool canBeTime = a <= 23 && b <= 59 && date.Groups[2].Value.Length == 2;
            dottedTime = canBeTime && !otherTime && (dayWord || b > 12 || a > 31);
        }
        if (date.Success && !dottedTime)
        {
            int d = int.Parse(date.Groups[1].Value), m = int.Parse(date.Groups[2].Value);
            int y = date.Groups[3].Success ? int.Parse(date.Groups[3].Value) : now.Year;
            if (y < 100) y += 2000;
            try { day = new DateTime(y, m, d); } catch { return null; }
            dayWord = true;
            s = s.Remove(date.Index, date.Length);
        }

        int h, min;
        if (ampm.Success)
        {
            h = int.Parse(ampm.Groups[1].Value) % 12;
            min = ampm.Groups[2].Success ? int.Parse(ampm.Groups[2].Value) : 0;
            if (ampm.Groups[3].Value.StartsWith('p')) h += 12;
        }
        else
        {
            var time = Regex.Match(s, @"(\d{1,2})[:.](\d{2})");
            // "забрать 2 заказа завтра в 9": the hour is the number after "в", not the first one written
            if (!time.Success) time = Regex.Match(s, @"(?:^|\s)(?:в|о|об|at|um|a las|a la|às|à)\s+(\d{1,2})\b()");
            if (!time.Success) time = Regex.Match(s, @"\b(\d{1,2})\b()", RegexOptions.RightToLeft);
            if (!time.Success) return date.Success && !dottedTime ? day.AddHours(9) : null;
            h = int.Parse(time.Groups[1].Value);
            min = time.Groups[2].Value.Length > 0 ? int.Parse(time.Groups[2].Value) : 0;
        }
        if (h > 23 || min > 59) return null;
        var result = day.AddHours(h).AddMinutes(min);
        if (!dayWord && result < now) result = result.AddDays(1);   // "9:00" later today or tomorrow
        return result;
    }

    /// <summary>So many units after a moment; null for a unit it doesn't know.</summary>
    private static DateTime? Later(DateTime from, int n, string u)
    {
        // years before hours: Russian "год" is a year, Ukrainian "година" an hour
        if (u is "год" or "года" or "годы" or "лет" || u.StartsWith("рік") || u.StartsWith("рок") || u.StartsWith("year") || u.StartsWith("año") || u.StartsWith("ano") || u.StartsWith("jahr") || u == "年") return from.AddYears(n);
        if (u.StartsWith("мес") || u.StartsWith("міс") || u.StartsWith("mon") || u.StartsWith("mes") || u == "个月") return from.AddMonths(n);
        if (u.StartsWith("нед") || u.StartsWith("тиж") || u.StartsWith("week") || u.StartsWith("woche") || u.StartsWith("seman") || u == "周") return from.AddDays(7 * n);
        if (u.StartsWith('д') || u.StartsWith("day") || u.StartsWith("día") || u.StartsWith("dia") || u.StartsWith("tag") || u == "天") return from.AddDays(n);
        if (u.StartsWith('ч') || u.StartsWith("годин") || u.StartsWith('h') || u.StartsWith("std") || u.StartsWith("stunde") || u.StartsWith("hora") || u == "小时") return from.AddHours(n);
        if (u.StartsWith('м') || u.StartsWith("хв") || u.StartsWith("min") || u == "m" || u == "分钟") return from.AddMinutes(n);
        return null;
    }

    /// <summary>The words of a reminder without its time: "позвонить маме завтра в 9:00" → "позвонить маме".</summary>
    public static string WithoutWhen(string s)
    {
        var t = Regex.Replace(s, @"(послезавтра|післязавтра|завтра|сегодня|сьогодні|day after tomorrow|tomorrow|today|(?:через|in)\s+\d+\s*\S+(?:\s+(?:и\s+|і\s+|and\s+)?\d+\s*(?:мин\S*|хв\S*|min\S*))?|(?:\b(?:в|о|at)\s+)?\d{1,2}(?:[:.]\d{2})?\s*(?:a\.?m\.?|p\.?m\.?)(?![a-z])|\b(?:в|о|at)\s+\d{1,2}(?:[:.]\d{2})?\b|\d{1,2}:\d{2}|\d{1,2}\.\d{1,2}(?:\.\d{2,4})?)", "", RegexOptions.IgnoreCase);
        return Regex.Replace(t, @"\s{2,}", " ").Trim(' ', ',', '.', '-');
    }

    // -------------------------------------------------------------- ICS

    private static readonly HashSet<string> UnknownZones = [];

    /// <summary>
    /// The events between from and to (local time). Repeats are worked out in the event's own time zone; an
    /// occurrence moved or cancelled on its own (RECURRENCE-ID) replaces the one of the series; what is inside an
    /// event's alarm (VALARM) is not taken for the event's own (its "Alarm notification" became the title before).
    /// </summary>
    public static List<Event> Parse(string ics, DateTime from, DateTime to)
    {
        var events = new List<Event>();
        var lines = Regex.Replace(ics, @"\r?\n[ \t]", "").Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var comps = new List<Dictionary<string, List<(string Params, string Value)>>>();
        Dictionary<string, List<(string Params, string Value)>>? cur = null;
        int inner = 0;
        foreach (var line in lines)
        {
            if (line.StartsWith("BEGIN:", StringComparison.OrdinalIgnoreCase))
            {
                if (cur == null) { if (line.Equals("BEGIN:VEVENT", StringComparison.OrdinalIgnoreCase)) { cur = []; inner = 0; } }
                else inner++;
                continue;
            }
            if (line.StartsWith("END:", StringComparison.OrdinalIgnoreCase))
            {
                if (cur == null) continue;
                if (inner > 0) inner--;
                else if (line.Equals("END:VEVENT", StringComparison.OrdinalIgnoreCase)) { comps.Add(cur); cur = null; }
                continue;
            }
            if (cur == null || inner > 0) continue;   // a VALARM's SUMMARY, DESCRIPTION… are its own
            int colon = line.IndexOf(':');
            if (colon <= 0) continue;
            var head = line[..colon];
            int semi = head.IndexOf(';');
            var name = (semi >= 0 ? head[..semi] : head).ToUpperInvariant();
            var prms = semi >= 0 ? head[(semi + 1)..] : "";
            if (!cur.TryGetValue(name, out var list)) cur[name] = list = [];
            list.Add((prms, line[(colon + 1)..]));
        }

        static string Uid(Dictionary<string, List<(string Params, string Value)>> c) => c.TryGetValue("UID", out var u) ? u[0].Value : "";
        var overrides = comps.Where(c => c.ContainsKey("RECURRENCE-ID")).GroupBy(Uid).ToDictionary(g => g.Key, g => g.ToList());
        var masters = comps.Where(c => !c.ContainsKey("RECURRENCE-ID")).ToList();
        foreach (var m in masters) AddEvent(m, overrides.GetValueOrDefault(Uid(m)) ?? [], from, to, events);
        // moved occurrences whose series isn't in the file: on their own
        var masterUids = masters.Select(Uid).ToHashSet();
        foreach (var (uid, list) in overrides)
            if (!masterUids.Contains(uid))
                foreach (var o in list) AddEvent(o, [], from, to, events);
        return events;
    }

    private static (string Params, string Value)? One(Dictionary<string, List<(string Params, string Value)>> e, string name) =>
        e.TryGetValue(name, out var l) && l.Count > 0 ? l[0] : null;

    private static void AddEvent(Dictionary<string, List<(string Params, string Value)>> e, List<Dictionary<string, List<(string Params, string Value)>>> moved,
        DateTime from, DateTime to, List<Event> output)
    {
        if (One(e, "DTSTART") is not { } ds || !ParseDate(ds.Params, ds.Value, out var start, out bool allDay, out var wall, out var zone)) return;
        if (One(e, "STATUS") is { } st && st.Value.Equals("CANCELLED", StringComparison.OrdinalIgnoreCase)) return;
        var title = One(e, "SUMMARY") is { } sum ? Unescape(sum.Value) : L.T("Событие");
        var link = CallLink(e.ToDictionary(p => p.Key, p => p.Value[0]));
        var length = Length(e, start, allDay ? TimeSpan.FromDays(1) : TimeSpan.Zero);
        DateTime? End(DateTime s) => length > TimeSpan.Zero ? s + length : null;

        // the dates the series leaves out, and those that were moved or cancelled on their own
        var skip = new HashSet<DateTime>();
        if (e.TryGetValue("EXDATE", out var exs))
            foreach (var (prms, value) in exs)
                foreach (var v in value.Split(','))
                    if (ParseDate(prms, v, out var ex, out _, out _, out _)) skip.Add(Minute(ex));
        foreach (var o in moved)
            if (One(o, "RECURRENCE-ID") is { } rid && ParseDate(rid.Params, rid.Value, out var was, out _, out _, out _)) skip.Add(Minute(was));

        // every start of the series once (the first, the rule's, RDATE's), less the ones left out (RFC 5545 3.8.5.1)
        var starts = new SortedSet<DateTime>();
        if (One(e, "RRULE") is not { } rr || Recurrence.Parse(rr.Value, u => UntilToWall(u, zone)) is not { } rule) starts.Add(start);
        else
            // in the event's own clock, a day either side (the zones differ by hours) and back by its length (a
            // meeting of two weeks begun before the window is still on), then each into local time
            foreach (var occ in Recurrence.Expand(wall, rule, Wall(from.AddDays(-1) - length, zone), Wall(to.AddDays(1), zone)))
                starts.Add(ToLocal(occ, zone));
        if (e.TryGetValue("RDATE", out var rds))
            foreach (var (prms, value) in rds)
                foreach (var v in value.Split(','))
                    if (ParseDate(prms, v, out var rd, out _, out _, out _)) starts.Add(rd);
        var seen = new HashSet<DateTime>();
        foreach (var s in starts)
            if (seen.Add(Minute(s)) && !skip.Contains(Minute(s)) && s + length >= from && s <= to)
                output.Add(new Event(title, s, allDay, false, link, End(s)));
        // an occurrence moved to another time: there, with its own title if it has one; a cancelled one: nowhere
        foreach (var o in moved)
        {
            if (One(o, "STATUS") is { } os && os.Value.Equals("CANCELLED", StringComparison.OrdinalIgnoreCase)) continue;
            if (One(o, "DTSTART") is not { } ods || !ParseDate(ods.Params, ods.Value, out var at, out bool oAll, out _, out _)) continue;
            var oLength = Length(o, at, length);   // its own DTEND or DURATION, else the series'
            if (at + oLength < from || at > to) continue;
            output.Add(new Event(One(o, "SUMMARY") is { } os2 ? Unescape(os2.Value) : title, at, oAll, false, CallLink(o.ToDictionary(p => p.Key, p => p.Value[0])) ?? link,
                                 oLength > TimeSpan.Zero ? at + oLength : null));
        }
    }

    /// <summary>How long an event lasts: DTEND, else DURATION, else the given length.</summary>
    private static TimeSpan Length(Dictionary<string, List<(string Params, string Value)>> e, DateTime start, TimeSpan otherwise)
    {
        if (One(e, "DTEND") is { } de && ParseDate(de.Params, de.Value, out var end, out _, out _, out _) && end > start) return end - start;
        if (One(e, "DURATION") is { } du)
            try { return System.Xml.XmlConvert.ToTimeSpan(du.Value); }
            catch (FormatException) { /* not ISO 8601: as if there were none */ }
        return otherwise;
    }

    private static DateTime Minute(DateTime d) => new(d.Year, d.Month, d.Day, d.Hour, d.Minute, 0);

    /// <summary>Where an event's clock is: a zone, UTC (null zone, utc), or floating (local).</summary>
    private sealed record Zone(TimeZoneInfo? Tz, bool Utc);

    private static DateTime ToLocal(DateTime wall, Zone? z)
    {
        if (z == null) return wall;
        if (z.Utc) return DateTime.SpecifyKind(wall, DateTimeKind.Utc).ToLocalTime();
        var tz = z.Tz!;
        if (tz.IsInvalidTime(wall)) wall = wall.AddHours(1);   // in the hour the clocks skip: the hour after
        return TimeZoneInfo.ConvertTime(DateTime.SpecifyKind(wall, DateTimeKind.Unspecified), tz, TimeZoneInfo.Local);
    }

    private static DateTime Wall(DateTime local, Zone? z)
    {
        if (z == null) return local;
        if (z.Utc) return DateTime.SpecifyKind(local, DateTimeKind.Local).ToUniversalTime();
        return TimeZoneInfo.ConvertTime(DateTime.SpecifyKind(local, DateTimeKind.Local), z.Tz!);
    }

    private static DateTime? UntilToWall(string value, Zone? z)
    {
        var inv = CultureInfo.InvariantCulture;
        if (value.Length == 8 && DateTime.TryParseExact(value, "yyyyMMdd", inv, DateTimeStyles.None, out var d)) return d.AddDays(1).AddTicks(-1);
        if (!DateTime.TryParseExact(value.TrimEnd('Z'), "yyyyMMdd'T'HHmmss", inv, DateTimeStyles.None, out var t)) return null;
        if (!value.EndsWith('Z')) return t;
        // UNTIL in UTC: into the event's own clock
        if (z == null) return DateTime.SpecifyKind(t, DateTimeKind.Utc).ToLocalTime();
        if (z.Utc) return t;
        return TimeZoneInfo.ConvertTimeFromUtc(t, z.Tz!);
    }

    private static bool ParseDate(string prms, string value, out DateTime result, out bool allDay) => ParseDate(prms, value, out result, out allDay, out _, out _);

    /// <summary>A date or date-time: in local time, and as written (wall) with its zone.</summary>
    private static bool ParseDate(string prms, string value, out DateTime result, out bool allDay, out DateTime wall, out Zone? zone)
    {
        result = wall = default;
        zone = null;
        value = value.Trim();
        allDay = prms.Contains("VALUE=DATE", StringComparison.OrdinalIgnoreCase) && !prms.Contains("DATE-TIME", StringComparison.OrdinalIgnoreCase) || value.Length == 8;
        var inv = CultureInfo.InvariantCulture;
        if (allDay)
        {
            if (!DateTime.TryParseExact(value, "yyyyMMdd", inv, DateTimeStyles.None, out result)) return false;
            wall = result;
            return true;
        }
        bool utc = value.EndsWith('Z');
        if (!DateTime.TryParseExact(value.TrimEnd('Z'), "yyyyMMdd'T'HHmmss", inv, DateTimeStyles.None, out wall)) return false;
        if (utc) zone = new Zone(null, true);
        else
        {
            var tzid = Regex.Match(prms, "TZID=\"?([^;\":]+)").Groups[1].Value.Trim().TrimStart('/');
            if (tzid.Length > 0)
            {
                try { zone = new Zone(TimeZoneInfo.FindSystemTimeZoneById(tzid), false); }
                catch
                {
                    // an Outlook "Customized Time Zone" and the like: taken as local (said once in the log)
                    lock (UnknownZones) if (UnknownZones.Add(tzid)) Log.Write($"calendar: unknown time zone \"{tzid}\", taken as local time");
                }
            }
        }
        result = ToLocal(wall, zone);
        return true;
    }

    // "\N" too (Outlook writes capital N for a new line)
    private static string Unescape(string s) => s.Replace("\\n", " ").Replace("\\N", " ").Replace("\\,", ",").Replace("\\;", ";").Replace("\\\\", "\\");
}
