namespace DynamicIsland.Services;

/// <summary>
/// The repeats of a calendar event (RRULE, RFC 5545): FREQ daily, weekly, monthly or yearly with INTERVAL, COUNT,
/// UNTIL, BYDAY (with "1MO", "-1FR"), BYMONTHDAY (also negative), BYMONTH and BYSETPOS. Dates that don't exist are
/// left out, as the standard says (a monthly series on the 31st skips April, the 29th of February comes back in a
/// leap year), and every repeat is counted from the series' own first date (never from the one before it). Times are
/// the event's own wall clock: the caller turns each into local time, so a repeat stays at 09:00 Berlin time across
/// a change of the clocks. Pure.
/// </summary>
public static class Recurrence
{
    public sealed record Rule(string Freq, int Interval, int Count, DateTime? Until,
        IReadOnlyList<(int Ord, DayOfWeek Day)> ByDay, IReadOnlyList<int> ByMonthDay, IReadOnlyList<int> ByMonth, IReadOnlyList<int> BySetPos,
        DayOfWeek WeekStart = DayOfWeek.Monday);

    /// <summary>The rule from "FREQ=MONTHLY;BYDAY=1MO;COUNT=4"; untilToWall turns UNTIL into the event's wall time. Null: no repeat it knows.</summary>
    public static Rule? Parse(string rrule, Func<string, DateTime?> untilToWall)
    {
        var p = rrule.Split(';').Select(x => x.Split('=', 2)).Where(x => x.Length == 2)
                     .GroupBy(x => x[0].Trim().ToUpperInvariant()).ToDictionary(g => g.Key, g => g.First()[1].Trim());
        var freq = p.GetValueOrDefault("FREQ", "").ToUpperInvariant();
        if (freq is not ("DAILY" or "WEEKLY" or "MONTHLY" or "YEARLY")) return null;
        int interval = int.TryParse(p.GetValueOrDefault("INTERVAL", "1"), out var iv) ? Math.Max(1, iv) : 1;
        int count = int.TryParse(p.GetValueOrDefault("COUNT", "0"), out var c) ? Math.Max(0, c) : 0;
        DateTime? until = p.TryGetValue("UNTIL", out var u) ? untilToWall(u) : null;
        var byDay = new List<(int, DayOfWeek)>();
        foreach (var d in (p.GetValueOrDefault("BYDAY", "")).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (d.Length < 2 || DayOf(d[^2..]) is not { } day) continue;   // a broken entry is skipped
            int ord = d.Length > 2 && int.TryParse(d[..^2], out var o) ? o : 0;
            byDay.Add((ord, day));
        }
        static List<int> Ints(string? s) => (s ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => int.TryParse(x.Trim(), out var v) ? v : 0).Where(v => v != 0).ToList();
        // WKST: where a week begins; it decides which weeks an every-other-week series skips
        var weekStart = DayOf(p.GetValueOrDefault("WKST", "MO")) ?? DayOfWeek.Monday;
        return new Rule(freq, interval, count, until, byDay, Ints(p.GetValueOrDefault("BYMONTHDAY")), Ints(p.GetValueOrDefault("BYMONTH")), Ints(p.GetValueOrDefault("BYSETPOS")), weekStart);
    }

    public static DayOfWeek? DayOf(string d) => d.ToUpperInvariant() switch
    {
        "MO" => DayOfWeek.Monday, "TU" => DayOfWeek.Tuesday, "WE" => DayOfWeek.Wednesday, "TH" => DayOfWeek.Thursday,
        "FR" => DayOfWeek.Friday, "SA" => DayOfWeek.Saturday, "SU" => DayOfWeek.Sunday, _ => null,
    };

    /// <summary>
    /// The repeats from start that fall between from and to (all wall time of the event). Without COUNT the periods
    /// long before from are skipped (a daily series begun in 2020 is not walked from 2020); with COUNT every repeat
    /// from the first is counted.
    /// </summary>
    public static IEnumerable<DateTime> Expand(DateTime start, Rule r, DateTime from, DateTime to)
    {
        var tod = start.TimeOfDay;
        int produced = 0;
        long k = r.Count > 0 ? 0 : Math.Max(0, PeriodsBefore(start, r, from) - 1);
        for (int guard = 0; guard < 50000; guard++, k++)
        {
            var (first, days) = Period(start, r, k);
            if (first > to || r.Until is { } u0 && first > u0.Date.AddDays(1)) yield break;
            foreach (var d in days)
            {
                var occ = d.Date + tod;
                if (occ < start) continue;
                if (r.Until is { } u && occ > u) yield break;
                if (r.Count > 0 && produced >= r.Count) yield break;
                produced++;
                if (occ > to) yield break;
                if (occ >= from) yield return occ;
            }
        }
    }

    private static DateTime WeekOf(DateTime d, DayOfWeek weekStart) => d.Date.AddDays(-(((int)d.DayOfWeek - (int)weekStart + 7) % 7));

    private static long PeriodsBefore(DateTime start, Rule r, DateTime from)
    {
        if (from <= start) return 0;
        return r.Freq switch
        {
            "DAILY" => (long)(from.Date - start.Date).TotalDays / r.Interval,
            "WEEKLY" => (long)((WeekOf(from, r.WeekStart) - WeekOf(start, r.WeekStart)).TotalDays / 7) / r.Interval,
            "MONTHLY" => ((from.Year - start.Year) * 12L + from.Month - start.Month) / r.Interval,
            _ => (long)(from.Year - start.Year) / r.Interval,
        };
    }

    /// <summary>The k-th period of the series (its first day) and the days in it, in order, BYSETPOS applied.</summary>
    private static (DateTime First, List<DateTime> Days) Period(DateTime start, Rule r, long k)
    {
        List<DateTime> days;
        DateTime first;
        switch (r.Freq)
        {
            case "DAILY":
            {
                first = start.Date.AddDays(k * r.Interval);
                days = [first];
                days = days.Where(d => (r.ByDay.Count == 0 || r.ByDay.Any(b => b.Day == d.DayOfWeek)) && MonthOk(d, r) && MonthDayOk(d, r)).ToList();
                break;
            }
            case "WEEKLY":
            {
                first = WeekOf(start, r.WeekStart).AddDays(7 * k * r.Interval);
                List<DayOfWeek> wanted = r.ByDay.Count > 0 ? r.ByDay.Select(b => b.Day).Distinct().ToList() : [start.DayOfWeek];
                var weekStart = first;
                days = wanted.Select(d => weekStart.AddDays(((int)d - (int)r.WeekStart + 7) % 7)).Where(d => MonthOk(d, r)).OrderBy(d => d).ToList();
                break;
            }
            case "MONTHLY":
            {
                first = new DateTime(start.Year, start.Month, 1).AddMonths((int)(k * r.Interval));
                days = MonthOk(first, r) ? InMonth(first, r, start.Day) : [];
                break;
            }
            default:   // YEARLY
            {
                int year = start.Year + (int)(k * r.Interval);
                first = new DateTime(year, 1, 1);
                // BYDAY alone spans the whole year, as RFC 5545 has it: "BYDAY=MO" is every Monday, "20MO" the year's 20th
                if (r.ByDay.Count > 0 && r.ByMonth.Count == 0 && r.ByMonthDay.Count == 0)
                {
                    days = Weekdays(first, DateTime.IsLeapYear(year) ? 366 : 365, r.ByDay);
                    break;
                }
                // BYMONTHDAY without BYMONTH is that day of every month of the year ("12" — the 12th of each)
                List<int> months = r.ByMonth.Count > 0 ? r.ByMonth.Where(m => m is >= 1 and <= 12).Distinct().OrderBy(m => m).ToList()
                                 : r.ByMonthDay.Count > 0 ? [.. Enumerable.Range(1, 12)] : [start.Month];
                days = months.SelectMany(m => InMonth(new DateTime(year, m, 1), r, start.Day)).ToList();
                break;
            }
        }
        days = days.Distinct().OrderBy(d => d).ToList();
        if (r.BySetPos.Count > 0 && days.Count > 0)
            days = r.BySetPos.Select(p => p > 0 ? p - 1 : days.Count + p).Where(i => i >= 0 && i < days.Count).Select(i => days[i]).Distinct().OrderBy(d => d).ToList();
        return (first, days);
    }

    private static bool MonthOk(DateTime d, Rule r) => r.ByMonth.Count == 0 || r.ByMonth.Contains(d.Month);

    private static bool MonthDayOk(DateTime d, Rule r)
    {
        if (r.ByMonthDay.Count == 0) return true;
        int dim = DateTime.DaysInMonth(d.Year, d.Month);
        return r.ByMonthDay.Any(md => (md > 0 ? md : dim + md + 1) == d.Day);
    }

    /// <summary>The days of one month the rule picks: BYMONTHDAY, BYDAY ("1MO", "-1FR", every Monday), or the start's day if it exists.</summary>
    private static List<DateTime> InMonth(DateTime first, Rule r, int startDay)
    {
        int dim = DateTime.DaysInMonth(first.Year, first.Month);
        var byMonthDay = r.ByMonthDay.Select(md => md > 0 ? md : dim + md + 1).Where(d => d >= 1 && d <= dim).Select(d => first.AddDays(d - 1)).ToList();
        if (r.ByDay.Count > 0)
        {
            var picked = Weekdays(first, dim, r.ByDay);
            return r.ByMonthDay.Count > 0 ? picked.Intersect(byMonthDay).ToList() : picked;
        }
        if (r.ByMonthDay.Count > 0) return byMonthDay;
        return startDay <= dim ? [first.AddDays(startDay - 1)] : [];   // the 31st in a month of 30: none that month
    }

    /// <summary>The days BYDAY picks among the given ones from first: every Monday ("MO"), the first ("1MO"), the last ("-1MO").</summary>
    private static List<DateTime> Weekdays(DateTime first, int length, IReadOnlyList<(int Ord, DayOfWeek Day)> byDay)
    {
        var picked = new List<DateTime>();
        foreach (var (ord, dow) in byDay)
        {
            var all = Enumerable.Range(0, length).Select(i => first.AddDays(i)).Where(d => d.DayOfWeek == dow).ToList();
            if (ord == 0) picked.AddRange(all);
            else if (ord > 0 && ord <= all.Count) picked.Add(all[ord - 1]);
            else if (ord < 0 && -ord <= all.Count) picked.Add(all[all.Count + ord]);
        }
        return picked;
    }
}
