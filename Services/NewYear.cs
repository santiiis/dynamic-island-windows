namespace DynamicIsland.Services;

/// <summary>
/// The calendar of the New Year mood: when it is on by itself (1 December to 14 January — the Old New Year),
/// when the fireworks go off, which of the tree widget's daily gifts can be opened.
/// </summary>
public static class NewYear
{
    /// <summary>
    /// "auto": the season only — or from the day it was switched on early (<paramref name="earlyFor"/>: the
    /// season's year, see <see cref="SeasonYear"/>) to the end of that season; "on": always; "off": never.
    /// </summary>
    public static bool On(string? mode, DateTime today, int earlyFor = 0) => mode switch
    {
        "on" => true,
        "off" => false,
        _ => InSeason(today) || earlyFor == today.Year && today.Month is 10 or 11,
    };

    /// <summary>Asking "switch it on already?" once a year, from 15 November until December brings it anyway.</summary>
    public static bool OfferEarly(DateTime today, int offeredFor) => today.Month == 11 && today.Day >= 15 && offeredFor != today.Year;

    public static bool InSeason(DateTime d) => d.Month == 12 || d.Month == 1 && d.Day <= 14;

    /// <summary>The last week of the year: the characters wave now and then.</summary>
    public static bool LastWeek(DateTime d) => d.Month == 12 && d.Day >= 25;

    /// <summary>The year whose first minutes these are (midnight to 00:05 on 1 January), or null.</summary>
    public static int? FireworksYear(DateTime now) => now.Month == 1 && now.Day == 1 && now.Hour == 0 && now.Minute < 5 ? now.Year : null;

    /// <summary>
    /// The tree's gifts: one a day from 1 to 31 December; a day missed can still be opened later in December.
    /// Returns the days that wait to be opened, earliest first (none outside December).
    /// </summary>
    public static List<int> GiftsWaiting(DateTime today, IReadOnlyCollection<int> opened)
    {
        var waiting = new List<int>();
        if (today.Month != 12) return waiting;
        for (int d = 1; d <= today.Day; d++) if (!opened.Contains(d)) waiting.Add(d);
        return waiting;
    }

    /// <summary>The ornaments on the tree are the gifts opened this season (kept until 14 January, then a fresh tree).</summary>
    public static int SeasonYear(DateTime d) => d.Month == 12 ? d.Year : d.Year - 1;

    /// <summary>Days to the first gift (0 in December and up to the Old New Year).</summary>
    public static int DaysToDecember(DateTime d) => InSeason(d) ? 0 : (new DateTime(d.Month == 12 ? d.Year + 1 : d.Year, 12, 1) - d.Date).Days;
}
