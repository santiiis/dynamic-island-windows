using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// The pill's own line (the Atelier → Clock → Own pattern): a date pattern with live values in braces —
/// "HH:mm · {weather} · {meeting}". A value with nothing to say goes, and the separator before it with it.
/// </summary>
public partial class MainWindow
{
    private static readonly Regex PillToken = new(@"\{([a-z]+)\}", RegexOptions.Compiled);
    private static readonly Regex SeparatorAtEnd = new(@"\s*[·|•/—–,-]\s*$", RegexOptions.Compiled);
    private static readonly Regex SeparatorAtStart = new(@"^\s*[·|•/—–,-]\s*", RegexOptions.Compiled);
    // .NET reads "/" as the language's date separator ("." in Russian): a slash typed is a slash
    private static readonly Regex LiteralSlash = new(@"(?<!\\)/", RegexOptions.Compiled);

    /// <summary>The values the line can show: the key in braces, and the name on the chip that puts it in.</summary>
    private static (string Key, string Name)[] PillTokens() =>
    [
        ("time", L.T("Время")), ("date", L.T("Дата")), ("weather", L.T("Погода")), ("battery", L.T("Батарея")),
        ("cpu", L.T("Процессор")), ("gpu", L.T("Видеокарта")), ("ram", L.T("Память")), ("cputemp", L.T("Темп. процессора")),
        ("gputemp", L.T("Темп. видеокарты")), ("meeting", L.T("Встреча")), ("net", L.T("Сеть")), ("song", L.T("Песня")),
        ("unread", L.T("Непрочитанные")),
    ];

    /// <summary>The pill's line by the user's own pattern; a pattern .NET can't read gives the plain time.</summary>
    private string? OwnClockText(DateTime now, CultureInfo culture, string time)
    {
        var parts = PillToken.Split(Look("clock.format", DefaultClockFormat));   // text, key, text, key, …, text
        var values = new string?[parts.Length];
        for (int i = 1; i < parts.Length; i += 2) values[i] = PillValue(parts[i], now, culture, time);
        for (int i = 1; i < parts.Length; i += 2)
        {
            if (values[i] is not "") continue;
            if (SeparatorAtEnd.IsMatch(parts[i - 1])) parts[i - 1] = SeparatorAtEnd.Replace(parts[i - 1], "");
            else if (i + 1 < parts.Length) parts[i + 1] = SeparatorAtStart.Replace(parts[i + 1], "");
        }
        // each value stands in the pattern as a private-use character .NET copies as it is, and takes its place after
        var pattern = new StringBuilder();
        var marks = new List<(string Mark, string Value)>();
        for (int i = 0; i < parts.Length; i++)
        {
            if (i % 2 == 0) pattern.Append(LiteralSlash.Replace(parts[i], @"\/"));
            else if (values[i] is not { } v) pattern.Append("'{").Append(parts[i]).Append("}'");   // no such value: as written
            else if (v.Length > 0)
            {
                var mark = ((char)(0xE000 + marks.Count)).ToString();
                marks.Add((mark, v));
                pattern.Append(mark);
            }
        }
        try
        {
            var p = pattern.ToString();
            // one character alone is a standard pattern to .NET ("d": the short date): "%" makes it the custom one
            string s = p.Length == 0 ? "" : p.Length == 1 && marks.Count == 0 ? now.ToString("%" + p, culture) : p.Length == 1 ? p : now.ToString(p, culture);
            foreach (var (mark, value) in marks) s = s.Replace(mark, value);
            s = s.Trim();
            return s.Length == 0 ? null : Shorten(s, 48);
        }
        catch (FormatException) { return null; }
    }

    private string? PillValue(string key, DateTime now, CultureInfo culture, string time) => key switch
    {
        "time" => time,
        "date" => now.ToString("d MMM", culture),
        "weather" => _lastWeather is { } w ? Deg(w.Temp) : "",
        "battery" => BatteryPercent() is var b and >= 0 ? b + "%" : "",
        "cpu" => PillStats() is { } c ? $"{c.Cpu:0}%" : "",
        "gpu" => PillStats() is { } g ? $"{g.Gpu:0}%" : "",
        "ram" => PillStats() is { } r ? $"{r.Ram:0}%" : "",
        "cputemp" => PillSensors()?.CpuTemp is { } ct ? $"{ct:0}°" : "",
        "gputemp" => PillSensors()?.GpuTemp is { } gt ? $"{gt:0}°" : "",
        "meeting" => NextMeeting(now, culture),
        "net" => _netAt == default ? "" : "↓" + L.F("{0}/с", DownloadWatcher.FormatBytes(_netDown)),
        "song" => _lastMedia is { IsPlaying: true } m && m.Title.Length > 0 ? Shorten(m.Title, 24) : "",
        "unread" => _unread > 0 ? _unread.ToString(culture) : "",
        _ => null,
    };

    // README pictures (--cover): calm made-up numbers, as on the System tab
    private SystemStats.Snapshot? PillStats() => _demoMedia != null ? new SystemStats.Snapshot(23, 41, 54, 8.6, 16, "GeForce RTX 4060") : _stats.Last;

    private HardwareSensors.Reading? PillSensors() => _demoMedia != null ? new HardwareSensors.Reading(48, 1150, 41, 980, true) : _sensors;

    /// <summary>Today's next event: "через 12 мин Стендап", "14:00 Стендап", "сейчас Стендап" while it goes on.</summary>
    private string NextMeeting(DateTime now, CultureInfo culture)
    {
        var e = _calendar.Upcoming(1).FirstOrDefault(x => !x.AllDay && !x.IsReminder && x.Start.Date == now.Date && (x.End ?? x.Start.AddMinutes(5)) > now);
        if (e == null) return "";
        var left = e.Start - now;
        string when = left <= TimeSpan.Zero ? L.T("сейчас")
            : left < TimeSpan.FromHours(1) ? L.F("через {0} мин", (int)Math.Ceiling(left.TotalMinutes))
            : e.Start.ToString(_settings.Clock12 ? "h:mm" : "HH:mm", culture);
        return when + " " + Shorten(e.Title, 18);
    }

    /// <summary>The pill's own line shows one of these values: the island keeps it fresh (the load is read only then).</summary>
    private bool PillWants(params string[] keys)
    {
        if (_settings.PillClock != "custom") return false;
        var f = Look("clock.format");
        foreach (var k in keys) if (f.Contains("{" + k + "}", StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>Chips that put a live value at the end of the pattern ("HH:mm" → "HH:mm · {weather}").</summary>
    private WrapPanel PillTokenChips(TextBox box)
    {
        var chips = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        foreach (var (key, name) in PillTokens())
        {
            if (key == "battery" && BatteryPercent() < 0) continue;
            var token = "{" + key + "}";
            var chip = new Button { Style = (Style)FindResource("GhostPill"), Content = "+ " + name, ToolTip = token, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 4, 4) };
            chip.Click += (_, _) =>
            {
                var t = box.Text.TrimEnd();
                box.Text = t + (t.Length == 0 ? "" : SeparatorAtEnd.IsMatch(t) ? " " : " · ") + token;
                box.CaretIndex = box.Text.Length;
            };
            chips.Children.Add(chip);
        }
        return chips;
    }
}
