using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DynamicIsland.Services;

public sealed record LyricLine(TimeSpan Time, string Text);

/// <param name="Synced">true = each line has a timestamp; false = plain text only.</param>
/// <param name="Instrumental">The track has no words (LRCLIB says so).</param>
/// <param name="OtherVersion">true when matched by artist and title with a different duration (unsynced fallback).</param>
public sealed record Lyrics(IReadOnlyList<LyricLine> Lines, bool Synced, bool Instrumental = false, bool OtherVersion = false);

/// <summary>A search result, reduced to what choosing one needs.</summary>
public sealed record LyricsCandidate(double Duration, bool Synced, bool Plain, bool Instrumental, string Artist = "", string Title = "");

/// <summary>
/// Lyrics from LRCLIB (lrclib.net): free, no API key, time-synced LRC. Asked once per track and kept on disk
/// (%APPDATA%\DynamicIsland\lyrics), so a song played again needs no network; "not found" is kept for 3 days.
/// </summary>
public sealed partial class LyricsService
{
    private static readonly HttpClient Http = CreateClient();
    private readonly Dictionary<string, Lyrics?> _cache = new();
    private DateTime _pauseUntil;

    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DynamicIsland", "lyrics");

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        // LRCLIB asks clients to say who they are (an identified client also gets a higher rate limit)
        var version = typeof(LyricsService).Assembly.GetName().Version?.ToString(3) ?? "1";
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"Atoll/{version} (+https://github.com/Fuwni/dynamic-island-windows)");
        return http;
    }

    public async Task<Lyrics?> GetAsync(string artist, string title, TimeSpan duration, string album = "", bool forceRefresh = false)
    {
        (artist, title) = Clean(artist, title);
        if (title.Length == 0) return null;

        var cacheKey = $"v2|{artist}\n{title}\n{Math.Round(duration.TotalSeconds / 2)}".ToLowerInvariant();
        if (!forceRefresh)
        {
            if (_cache.TryGetValue(cacheKey, out var cached)) return cached;
            if (FromDisk(cacheKey) is { } disk) { _cache[cacheKey] = disk.Lyrics; return disk.Lyrics; }
        }
        if (DateTime.Now < _pauseUntil) return null;   // asked to slow down: not now, not cached

        try
        {
            Lyrics? result = null;
            Lyrics? otherVersion = null;
            double seconds = Math.Round(duration.TotalSeconds);

            // 1) exact match (artist + title + duration within ±2 s on LRCLIB's side; album helps)
            if (artist.Length > 0 && duration > TimeSpan.Zero)
            {
                var url = $"https://lrclib.net/api/get?track_name={E(title)}&artist_name={E(artist)}&duration={seconds}" +
                          (album.Length > 0 ? $"&album_name={E(album)}" : "");
                using var doc = await TryGetJsonAsync(url);
                if (doc != null) result = FromRecord(doc.RootElement);
            }

            // 2) search: by artist and title, then as free text; only results within ±2 s of this track
            //    If none fits within ±2 s, remember the best same-artist & same-title match as unsynced fallback.
            if (result == null)
            {
                var mainArtist = MainArtist(artist);
                foreach (var url in new[]
                {
                    mainArtist.Length > 0 ? $"https://lrclib.net/api/search?track_name={E(title)}&artist_name={E(mainArtist)}" : null,
                    $"https://lrclib.net/api/search?q={E((mainArtist + " " + title).Trim())}",
                    // by the title alone: players like VK spell the artist differently from LRCLIB ("Артист feat. X",
                    // Latin vs Cyrillic); taken only with the same length and an artist that still matches
                    mainArtist.Length > 0 && duration > TimeSpan.Zero ? $"https://lrclib.net/api/search?track_name={E(title)}" : null,
                })
                {
                    if (url == null || result != null) continue;
                    using var doc = await TryGetJsonAsync(url);
                    if (doc == null || doc.RootElement.ValueKind != JsonValueKind.Array) continue;
                    var items = doc.RootElement.EnumerateArray().ToList();
                    var candidates = items.Select(ToCandidate).ToList();
                    bool titleOnly = !url.Contains("artist_name=") && !url.Contains("?q=");
                    int best = PickBest(candidates, duration.TotalSeconds, titleOnly ? mainArtist : null);
                    if (best >= 0) result = FromRecord(items[best]);
                    else if (otherVersion == null && mainArtist.Length > 0)
                    {
                        int alt = PickOtherVersion(candidates, duration.TotalSeconds, mainArtist, title);
                        if (alt >= 0) otherVersion = AsUnsyncedOtherVersion(items[alt]);
                    }
                }
            }

            result ??= otherVersion;
            _cache[cacheKey] = result;
            ToDisk(cacheKey, result);
            return result;
        }
        catch (Exception e)
        {
            Log.Write("lyrics: " + e.Message);
            return null; // network problem: don't cache, try again next time
        }
    }

    private async Task<JsonDocument?> TryGetJsonAsync(string url)
    {
        using var response = await Http.GetAsync(url);
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(60);
            _pauseUntil = DateTime.Now + wait + TimeSpan.FromSeconds(Random.Shared.NextDouble() * wait.TotalSeconds * 0.3);
            throw new HttpRequestException($"LRCLIB asks to wait {wait.TotalSeconds:0} s");
        }
        if (!response.IsSuccessStatusCode) return null;
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static LyricsCandidate ToCandidate(JsonElement e) => new(
        e.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() : 0,
        HasText(e, "syncedLyrics"), HasText(e, "plainLyrics"),
        e.TryGetProperty("instrumental", out var i) && i.ValueKind == JsonValueKind.True,
        e.TryGetProperty("artistName", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString()! : "",
        e.TryGetProperty("trackName", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()! : "");

    /// <summary>
    /// Fallback when no result fits within ±2 s: same artist and same title with any duration.
    /// Never returns another artist. Prefers lyrics over instrumental, then closest duration.
    /// </summary>
    public static int PickOtherVersion(IReadOnlyList<LyricsCandidate> items, double duration, string artist, string title)
    {
        if (string.IsNullOrWhiteSpace(artist) || string.IsNullOrWhiteSpace(title)) return -1;
        int best = -1, bestRank = 0;
        double bestDiff = double.PositiveInfinity;
        for (int i = 0; i < items.Count; i++)
        {
            var c = items[i];
            if (!SameArtist(c.Artist, artist) || !SameTitle(c.Title, title)) continue;
            int rank = c.Plain || c.Synced ? 2 : c.Instrumental ? 1 : 0;
            if (rank == 0) continue;
            double diff = duration > 0 && c.Duration > 0 ? Math.Abs(c.Duration - duration) : double.MaxValue;
            if (rank > bestRank || (rank == bestRank && diff < bestDiff))
            {
                best = i;
                bestRank = rank;
                bestDiff = diff;
            }
        }
        return best;
    }

    public static bool SameTitle(string a, string b)
    {
        static string N(string s) => new(s.ToLowerInvariant().Replace('ё', 'е').Where(char.IsLetterOrDigit).ToArray());
        string x = N(a), y = N(b);
        return x.Length > 0 && x == y;
    }

    internal static Lyrics? AsUnsyncedOtherVersion(JsonElement e)
    {
        if (HasText(e, "plainLyrics"))
        {
            var lines = e.GetProperty("plainLyrics").GetString()!
                .Split('\n')
                .Select(l => l.Trim())
                .Where(l => l.Length > 0)
                .Select(l => new LyricLine(TimeSpan.Zero, l))
                .ToList();
            if (lines.Count > 0) return new Lyrics(lines, Synced: false, Instrumental: false, OtherVersion: true);
        }
        if (HasText(e, "syncedLyrics"))
        {
            var lines = ParseLrc(e.GetProperty("syncedLyrics").GetString()!)
                .Select(l => l.Text.Trim())
                .Where(t => t.Length > 0)
                .Select(t => new LyricLine(TimeSpan.Zero, t))
                .ToList();
            if (lines.Count > 0) return new Lyrics(lines, Synced: false, Instrumental: false, OtherVersion: true);
        }
        if (e.TryGetProperty("instrumental", out var i) && i.ValueKind == JsonValueKind.True)
            return new Lyrics([], Synced: false, Instrumental: true, OtherVersion: true);
        return null;
    }

    /// <summary>
    /// The best search result for a track of this length: only those within ±2 s (when the length is known),
    /// synced before plain, words before "instrumental". −1 when none fits.
    /// </summary>
    public static int PickBest(IReadOnlyList<LyricsCandidate> items, double duration, string? artist = null)
    {
        int best = -1, bestRank = 0;
        for (int i = 0; i < items.Count; i++)
        {
            var c = items[i];
            if (duration > 0 && c.Duration > 0 && Math.Abs(c.Duration - duration) > 2) continue;
            if (artist != null && !SameArtist(c.Artist, artist)) continue;
            int rank = c.Synced ? 3 : c.Plain ? 2 : c.Instrumental ? 1 : 0;
            if (rank > bestRank) { best = i; bestRank = rank; }
        }
        return best;
    }

    private static bool HasText(JsonElement e, string prop) =>
        e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String && v.GetString()!.Length > 0;

    private static Lyrics? FromRecord(JsonElement e)
    {
        if (HasText(e, "syncedLyrics"))
        {
            var lines = ParseLrc(e.GetProperty("syncedLyrics").GetString()!);
            if (lines.Count > 0) return new Lyrics(lines, true);
        }
        if (HasText(e, "plainLyrics"))
        {
            var lines = e.GetProperty("plainLyrics").GetString()!
                .Split('\n')
                .Select(l => l.Trim())
                .Where(l => l.Length > 0)
                .Select(l => new LyricLine(TimeSpan.Zero, l))
                .ToList();
            if (lines.Count > 0) return new Lyrics(lines, false);
        }
        if (e.TryGetProperty("instrumental", out var i) && i.ValueKind == JsonValueKind.True) return new Lyrics([], false, Instrumental: true);
        return null;
    }

    /// <summary>
    /// LRC to lines: "[mm:ss.xx]text" (also [mm:ss:xx] and [mm:ss]), several stamps on one line, tags like
    /// [ar:…] skipped; [offset:+250] moves every line earlier by 250 ms (negative: later).
    /// </summary>
    public static List<LyricLine> ParseLrc(string lrc)
    {
        var result = new List<LyricLine>();
        double offsetMs = 0;
        foreach (var raw in lrc.Split('\n'))
        {
            var off = OffsetTag().Match(raw);
            if (off.Success) { offsetMs = double.Parse(off.Groups[1].Value, CultureInfo.InvariantCulture); continue; }
            var stamps = TimeTag().Matches(raw);
            if (stamps.Count == 0) continue;
            var text = TimeTag().Replace(raw, "").Trim();
            foreach (Match m in stamps)
            {
                var minutes = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                var seconds = double.Parse(m.Groups[2].Value.Replace(':', '.'), CultureInfo.InvariantCulture);
                result.Add(new LyricLine(TimeSpan.FromSeconds(minutes * 60 + seconds), text));
            }
        }
        if (offsetMs != 0)
            for (int i = 0; i < result.Count; i++)
                result[i] = result[i] with { Time = TimeSpan.FromMilliseconds(Math.Max(0, result[i].Time.TotalMilliseconds - offsetMs)) };
        result.Sort((a, b) => a.Time.CompareTo(b.Time));
        return result;
    }

    /// <summary>The line being sung at t (the last one that started at or before t), −1 before the first.</summary>
    public static int LineAt(IReadOnlyList<LyricLine> lines, TimeSpan t)
    {
        int lo = 0, hi = lines.Count - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (lines[mid].Time <= t) { found = mid; lo = mid + 1; } else hi = mid - 1;
        }
        return found;
    }

    // ------------------------------------------------------------------ disk cache

    private sealed record Stored(bool Found, bool Synced, bool Instrumental, List<double> Times, List<string> Texts, DateTime At, bool OtherVersion = false);

    private static string FileFor(string key) =>
        Path.Combine(Folder, Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key)))[..20] + ".json");

    private static (Lyrics? Lyrics, bool Hit)? FromDisk(string key)
    {
        try
        {
            var path = FileFor(key);
            if (!File.Exists(path)) return null;
            var s = JsonSerializer.Deserialize<Stored>(File.ReadAllText(path));
            if (s == null) return null;
            if (!s.Found) return DateTime.Now - s.At < TimeSpan.FromDays(3) ? (null, true) : null;   // ask again after a few days
            var lines = s.Times.Zip(s.Texts, (t, x) => new LyricLine(TimeSpan.FromMilliseconds(t), x)).ToList();
            return (new Lyrics(lines, s.Synced, s.Instrumental, s.OtherVersion), true);
        }
        catch (Exception e) { Log.Write("lyrics cache read: " + e.Message); return null; }
    }

    private static void ToDisk(string key, Lyrics? l)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var s = new Stored(l != null, l?.Synced ?? false, l?.Instrumental ?? false,
                               l?.Lines.Select(x => x.Time.TotalMilliseconds).ToList() ?? [], l?.Lines.Select(x => x.Text).ToList() ?? [], DateTime.Now, l?.OtherVersion ?? false);
            var path = FileFor(key);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(s));
            File.Move(path + ".tmp", path, overwrite: true);
        }
        catch (Exception e) { Log.Write("lyrics cache write: " + e.Message); }
    }

    /// <summary>
    /// One artist is the other, ignoring case, ё/е, spaces and punctuation ("Би-2" = "би 2"), and Cyrillic against
    /// Latin ("Анна Асти" = "ANNA ASTI"): Yandex and VK often spell an artist one way and LRCLIB the other.
    /// </summary>
    public static bool SameArtist(string a, string b)
    {
        static string N(string s) => new(s.ToLowerInvariant().Replace('ё', 'е').Where(char.IsLetterOrDigit).ToArray());
        static bool In(string x, string y) => x.Length > 0 && y.Length > 0 && (x.Contains(y) || y.Contains(x));
        string x = N(a), y = N(b);
        return In(x, y) || In(Latin(x), Latin(y));
    }

    private static string Latin(string s)
    {
        var sb = new StringBuilder(s.Length + 8);
        foreach (var c in s)
            sb.Append(c switch
            {
                'а' => "a", 'б' => "b", 'в' => "v", 'г' => "g", 'ґ' => "g", 'д' => "d", 'е' => "e", 'є' => "ye", 'ж' => "zh",
                'з' => "z", 'и' => "i", 'і' => "i", 'ї' => "yi", 'й' => "y", 'к' => "k", 'л' => "l", 'м' => "m", 'н' => "n",
                'о' => "o", 'п' => "p", 'р' => "r", 'с' => "s", 'т' => "t", 'у' => "u", 'ф' => "f", 'х' => "h", 'ц' => "ts",
                'ч' => "ch", 'ш' => "sh", 'щ' => "sch", 'ъ' or 'ь' => "", 'ы' => "y", 'э' => "e", 'ю' => "yu", 'я' => "ya",
                _ => c.ToString(),
            });
        // spellings the Latin side varies in: "kh"/"h", "j"/"y", "x"/"ks"
        return sb.Replace("kh", "h").Replace('j', 'y').Replace("x", "ks").ToString();
    }

    /// <summary>
    /// What players put around a song's name, taken away: "(Official Video)", "(feat. X)", "(prod. by Y)",
    /// "[Explicit]", "(OST …)", " - Remastered", emoji; "Artist - Song" and "Artist — Song" titles (YouTube, VK in
    /// a browser) are split into artist and song.
    /// </summary>
    public static (string artist, string title) Clean(string artist, string title)
    {
        title = NoEmoji(title); artist = NoEmoji(artist);
        var pipe = title.IndexOf(" | ", StringComparison.Ordinal);   // "Song | NCS Release"
        if (pipe > 0) title = title[..pipe];
        title = Junk().Replace(title, "").Trim();
        title = Extra().Replace(title, "").Trim();
        title = Featuring().Replace(title, "").Trim();               // "(feat. X)" confuses search
        title = VersionSuffix().Replace(title, "").Trim();   // "Song - Remastered 2011" -> "Song"
        artist = artist.Replace(" - Topic", "", StringComparison.OrdinalIgnoreCase).Trim();

        // YouTube or VK in a browser: artist = channel name, title = "Artist - Song" (or with a long dash)
        var m = TitleDash().Match(title);
        if (m.Success)
        {
            var left = title[..m.Index].Trim();
            var right = title[(m.Index + m.Length)..].Trim();
            if (left.Length > 0 && right.Length > 0)
            {
                artist = left;
                title = right;
            }
        }
        return (Spaces().Replace(artist, " ").Trim(), Spaces().Replace(title, " ").Trim());
    }

    private static string NoEmoji(string s) =>
        new(s.Where(c => !char.IsSurrogate(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.OtherSymbol && c != (char)0xFE0F).ToArray());   // FE0F: "show as emoji"

    private static string MainArtist(string artist)
    {
        var cut = MainArtistSplit().Split(artist);
        return cut.Length > 0 ? cut[0].Trim() : artist;
    }

    private static string E(string s) => Uri.EscapeDataString(s);

    [GeneratedRegex(@"\[(\d+):(\d+(?:[.:]\d+)?)\]")]
    private static partial Regex TimeTag();

    [GeneratedRegex(@"^\s*\[offset:\s*([+-]?\d+)\s*\]", RegexOptions.IgnoreCase)]
    private static partial Regex OffsetTag();

    [GeneratedRegex(@"\s*[\(\[][^\)\]]*(official|video|audio|lyric|clip|клип|visuali[sz]er|remaster|\bmv\b|\bhd\b|4k)[^\)\]]*[\)\]]",
        RegexOptions.IgnoreCase)]
    private static partial Regex Junk();

    [GeneratedRegex(@"\s*[\(\[](?:prod\.?|produced|explicit|ost|саундтрек|из (?:к/ф|фильма|сериала))(?![a-zа-я])[^\)\]]*[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex Extra();

    [GeneratedRegex(@"\s+[-–—]\s+")]
    private static partial Regex TitleDash();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\s*[\(\[](?:feat\.?|ft\.?|featuring|при уч\.)\s[^\)\]]*[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex Featuring();

    [GeneratedRegex(@"\s+-\s+[^-]*(remaster|live|version|edit|mix|mono|stereo|acoustic|demo)[^-]*$", RegexOptions.IgnoreCase)]
    private static partial Regex VersionSuffix();

    [GeneratedRegex(@"\s+(?:feat\.?|ft\.?|featuring|x|&)\s+|,\s*", RegexOptions.IgnoreCase)]
    private static partial Regex MainArtistSplit();
}
