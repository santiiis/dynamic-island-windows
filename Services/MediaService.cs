using System.IO;
using System.Windows.Media.Imaging;
using global::Windows.Media.Control;
using global::Windows.Storage.Streams;

namespace DynamicIsland.Services;

public sealed record MediaSnapshot(
    string Title,
    string Artist,
    string SourceApp,
    string AppId,
    BitmapImage? Art,
    bool IsPlaying,
    TimeSpan Position,
    DateTimeOffset PositionUpdatedAt,
    TimeSpan Duration)
{
    /// <summary>The album, when the player tells it (lyrics are found more exactly with it).</summary>
    public string Album { get; init; } = "";

    public TimeSpan CurrentPosition
    {
        get
        {
            var pos = Position;
            if (IsPlaying && PositionUpdatedAt != default)
                pos += DateTimeOffset.Now - PositionUpdatedAt;
            if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;
            if (Duration > TimeSpan.Zero && pos > Duration) pos = Duration;
            return pos;
        }
    }
}

/// <summary>
/// Reads "now playing" from any app that reports to Windows media controls
/// (Spotify, Яндекс Музыка, AIMP, browsers, etc.) and controls playback.
/// </summary>
public sealed class MediaService
{
    private readonly object _lock = new();
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;

    private string _title = "", _artist = "", _source = "", _appId = "", _album = "";
    private LegacyPlayers.Track? _legacy;
    private BitmapImage? _art;
    private bool _playing;
    private TimeSpan _position, _duration;
    private DateTimeOffset _positionAt;

    public event Action? Changed;

    /// <summary>
    /// A session the user picked (the widget's switcher): followed even while another one plays, until it goes away
    /// or has been quiet for half a minute while another one plays.
    /// </summary>
    private string _chosen = "";
    private DateTime _chosenQuietSince;

    /// <summary>Every app reporting to Windows media controls now: its media id, a name to show, whether it plays.</summary>
    public IReadOnlyList<(string AppId, string Name, bool Playing)> Sessions()
    {
        if (_manager == null) return [];
        try
        {
            return _manager.GetSessions().Select(s => (s.SourceAppUserModelId ?? "", PrettyAppName(s.SourceAppUserModelId ?? ""),
                s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)).ToList();
        }
        catch (Exception e) { Log.Write("media sessions: " + e.Message); return []; }
    }

    /// <summary>Follow this app's session (the widget's switcher).</summary>
    public void Choose(string appId)
    {
        var s = _manager?.GetSessions().FirstOrDefault(x => x.SourceAppUserModelId == appId);
        if (s == null) return;
        _chosen = appId;
        _chosenQuietSince = default;
        Attach(s);
    }

    /// <summary>The next session after the one shown (wraps around).</summary>
    public void ChooseNext()
    {
        var list = Sessions();
        if (list.Count < 2) return;
        int i = list.ToList().FindIndex(x => x.AppId == _appId);
        Choose(list[(i + 1) % list.Count].AppId);
    }

    public MediaSnapshot? Current
    {
        get
        {
            lock (_lock)
            {
                if (_session == null)
                {
                    var l = _legacy;
                    return l == null ? null
                        : new MediaSnapshot(l.Title, l.Artist, L.T(l.App), l.App, null, l.Playing,
                            TimeSpan.Zero, default, TimeSpan.Zero);
                }
                return new MediaSnapshot(_title, _artist, _source, _appId, _art, _playing, _position, _positionAt, _duration) { Album = _album };
            }
        }
    }

    /// <summary>
    /// Every 2 s: follows the session that plays, picks up AIMP / Winamp when no modern player is active, and reads
    /// the shown session again — Windows' change events for a session sometimes simply stop coming (the island and
    /// the widget then kept an old song, or none), and a player that was restarted leaves a dead session behind.
    /// </summary>
    public void PollLegacy()
    {
        // Windows' "current" session can be a paused tab while another app plays - follow the one that plays
        if (_chosen.Length > 0 && _manager != null)
        {
            try
            {
                var sessions = _manager.GetSessions();
                if (sessions.All(x => x.SourceAppUserModelId != _chosen)) _chosen = "";
                else if (_playing) _chosenQuietSince = default;
                else
                {
                    if (_chosenQuietSince == default) _chosenQuietSince = DateTime.Now;
                    bool other = sessions.Any(x => x.SourceAppUserModelId != _chosen && x.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing);
                    if (other && DateTime.Now - _chosenQuietSince > TimeSpan.FromSeconds(30)) { Log.Write("media: the chosen player has been quiet, following the one that plays"); _chosen = ""; }
                }
            }
            catch { _chosen = ""; }
        }
        Refresh();
        if (_manager != null && !_playing && _chosen.Length == 0)
        {
            try
            {
                var playing = _manager.GetSessions().FirstOrDefault(s =>
                    s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing);
                if (playing != null && playing != _session) Attach(playing);
            }
            catch (Exception ex) { Log.Error("media: sessions", ex); }
        }

        if (_session != null) { _legacy = null; return; }
        var now = LegacyPlayers.Detect();
        if (now != _legacy)
        {
            _legacy = now;
            Changed?.Invoke();
        }
    }

    private int _polling;

    /// <summary>
    /// <see cref="PollLegacy"/> away from the island's thread: asking Windows for its sessions (and the players for
    /// their state) took up to 20 ms, a frame or more of the island's every two seconds.
    /// </summary>
    public void PollInBackground()
    {
        if (Interlocked.Exchange(ref _polling, 1) == 1) return;
        Task.Run(() =>
        {
            try { PollLegacy(); }
            catch (Exception e) { Log.Error("media: poll", e); }
            finally { Volatile.Write(ref _polling, 0); }
        });
    }

    /// <summary>Windows gave us its media sessions (false: the media API is not available on this system).</summary>
    public bool Ready => _manager != null;

    public async Task InitAsync()
    {
        _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        _manager.CurrentSessionChanged += (m, _) =>
        {
            // don't jump away from something that plays to a paused session
            var cur = m.GetCurrentSession();
            if (_chosen.Length > 0 && _session != null && cur?.SourceAppUserModelId != _chosen) return;
            if (_playing && _session != null && cur != null && cur != _session &&
                cur.GetPlaybackInfo().PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing) return;
            Attach(cur);
        };
        Attach(_manager.GetCurrentSession());
    }

    private void Attach(GlobalSystemMediaTransportControlsSession? session)
    {
        lock (_lock)
        {
            if (_session != null)
            {
                _session.MediaPropertiesChanged -= OnPropertiesChanged;
                _session.PlaybackInfoChanged -= OnPlaybackChanged;
                _session.TimelinePropertiesChanged -= OnTimelineChanged;
            }

            _session = session;
            _title = _artist = _source = _appId = _album = "";
            _art = null;
            _artKey = "";
            _playing = false;
            _position = _duration = TimeSpan.Zero;
            _positionAt = default;

            if (session != null)
            {
                session.MediaPropertiesChanged += OnPropertiesChanged;
                session.PlaybackInfoChanged += OnPlaybackChanged;
                session.TimelinePropertiesChanged += OnTimelineChanged;
                _appId = session.SourceAppUserModelId ?? "";
                _source = PrettyAppName(_appId);
                ReadPlayback(session);
                ReadTimeline(session);
            }
        }

        // another player: told once its song is read (an empty title in between flashed "nothing plays" and
        // restarted the lyrics); no player: told at once
        if (session != null) _ = ReadPropertiesAsync(session);
        else Changed?.Invoke();
    }

    /// <summary>Reads the shown session again (state, position, its song): missed events, a dead session.</summary>
    private void Refresh()
    {
        var s = _session;
        if (s == null || _manager == null) return;
        bool alive;
        try { alive = _manager.GetSessions().Any(x => x.SourceAppUserModelId == s.SourceAppUserModelId); }
        catch { alive = false; }
        if (!alive)
        {
            Log.Write("media: the shown player's session is gone, taking Windows' current one");
            _chosen = "";
            try { Attach(_manager.GetCurrentSession()); } catch (Exception e) { Log.Write("media: reattach: " + e.Message); }
            return;
        }
        bool was, now;
        lock (_lock)
        {
            if (s != _session) return;
            was = _playing;
            ReadPlayback(s);
            now = _playing;
        }
        if (was != now) Changed?.Invoke();
        _ = ReadPropertiesAsync(s);   // every 2 s: the song may have changed unheard (Yandex Music never says); an unchanged cover isn't decoded again
    }

    private void OnPropertiesChanged(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e)
        => _ = ReadPropertiesAsync(s);

    private void OnPlaybackChanged(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs e)
    {
        lock (_lock) { if (s == _session) ReadPlayback(s); }
        Changed?.Invoke();
    }

    private void OnTimelineChanged(GlobalSystemMediaTransportControlsSession s, TimelinePropertiesChangedEventArgs e)
    {
        lock (_lock) { if (s == _session) ReadTimeline(s); }
        Changed?.Invoke();
    }

    /// <summary>Diagnostics: what the player reports right now, untouched.</summary>
    public string RawTimeline()
    {
        var s = _session;
        if (s == null) return "no session";
        try
        {
            var t = s.GetTimelineProperties();
            return $"app={s.SourceAppUserModelId} pos={t.Position.TotalSeconds:0.000} start={t.StartTime.TotalSeconds:0.0} updated={(DateTimeOffset.Now - t.LastUpdatedTime).TotalSeconds:0.000}s ago";
        }
        catch (Exception e) { return e.Message; }
    }

    private Windows.Media.MediaPlaybackAutoRepeatMode? _repeat;
    private bool _canRepeat;

    /// <summary>The player's repeat mode (null when it doesn't tell) and whether it lets us change it.</summary>
    public Windows.Media.MediaPlaybackAutoRepeatMode? Repeat { get { lock (_lock) return _session != null ? _repeat : null; } }
    public bool CanRepeat { get { lock (_lock) return _session != null && _canRepeat; } }

    /// <summary>Off → whole list → this track → off. Players that don't support it simply ignore the request.</summary>
    public async Task CycleRepeat()
    {
        try
        {
            var s = _session;
            if (s == null) return;
            var next = _repeat switch
            {
                Windows.Media.MediaPlaybackAutoRepeatMode.List => Windows.Media.MediaPlaybackAutoRepeatMode.Track,
                Windows.Media.MediaPlaybackAutoRepeatMode.Track => Windows.Media.MediaPlaybackAutoRepeatMode.None,
                _ => Windows.Media.MediaPlaybackAutoRepeatMode.List,
            };
            if (await s.TryChangeAutoRepeatModeAsync(next)) { lock (_lock) _repeat = next; Changed?.Invoke(); }
        }
        catch (Exception ex) { Log.Write("media: repeat: " + ex.GetType().Name + ": " + ex.Message); }
    }

    private void ReadPlayback(GlobalSystemMediaTransportControlsSession s)
    {
        try
        {
            var wasPlaying = _playing;
            var info = s.GetPlaybackInfo();
            _repeat = info.AutoRepeatMode;
            _canRepeat = info.Controls.IsRepeatEnabled;
            _playing = info.PlaybackStatus ==
                       GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            // Freeze/unfreeze the extrapolated position at the moment state flips.
            if (wasPlaying && !_playing && _positionAt != default)
            {
                _position += DateTimeOffset.Now - _positionAt;
                _positionAt = DateTimeOffset.Now;
            }
            else if (!wasPlaying && _playing)
            {
                _positionAt = DateTimeOffset.Now;
            }
        }
        catch { /* session went away */ }
    }

    private void ReadTimeline(GlobalSystemMediaTransportControlsSession s)
    {
        try
        {
            var t = s.GetTimelineProperties();
            var duration = t.EndTime - t.StartTime;
            // Firefox and YouTube Music in a browser now and then send an empty timeline (0 of 0) for the song they
            // play: the length and place known are kept (it fell to 0:00, the bar couldn't seek, the words restarted)
            if (IgnoreEmptyTimeline(t.Position, duration, _position, _duration, _playing)) return;
            _position = t.Position;
            _duration = duration;
            // Telegram gives no time of its last update (year 1601), a few players one in the future: as of now
            var at = t.LastUpdatedTime;
            _positionAt = at.Year < 2000 || at > DateTimeOffset.Now.AddSeconds(5) ? DateTimeOffset.Now : at;
        }
        catch { /* session went away */ }
    }

    internal static bool IgnoreEmptyTimeline(TimeSpan position, TimeSpan duration, TimeSpan knownPosition, TimeSpan knownDuration, bool playing) =>
        duration <= TimeSpan.Zero && (knownDuration > TimeSpan.Zero || playing && position <= TimeSpan.Zero && knownPosition > TimeSpan.Zero);

    private async Task ReadPropertiesAsync(GlobalSystemMediaTransportControlsSession s)
    {
        try
        {
            var props = await s.TryGetMediaPropertiesAsync();
            if (props == null) return;
            // the cover is known by its bytes: read again unchanged it is not decoded again (no flicker, no new cover
            // colour); changed — some players send the new cover a moment after the new title — it is taken
            var bytes = props.Thumbnail != null ? await ReadArtAsync(props.Thumbnail) : null;
            string artKey = bytes == null ? "" : ArtKey(bytes);
            bool songChanged, artChanged;
            lock (_lock)
            {
                if (s != _session) return;
                songChanged = _title != (props.Title ?? "") || _artist != (props.Artist ?? "") || _album != (props.AlbumTitle ?? "");
                artChanged = artKey != _artKey;
                _title = props.Title ?? "";
                _artist = props.Artist ?? "";
                _album = props.AlbumTitle ?? "";
                if (songChanged)
                {
                    // a new song: its own timeline, even an empty one, not the length kept from the song before
                    _position = _duration = TimeSpan.Zero;
                    ReadTimeline(s);
                }
            }
            var art = artChanged && bytes != null ? DecodeArt(bytes) : null;
            lock (_lock)
            {
                if (s != _session) return;
                if (artChanged) { _art = art; _artKey = artKey; }
            }
            if (songChanged || artChanged) Changed?.Invoke();
            // a new song with the old song's cover still: the player sends its cover late — look again shortly
            if (songChanged && !artChanged && artKey.Length > 0) LookAgain(s, 1200, 3500);
        }
        catch
        {
            if (s == _session) Changed?.Invoke();   // the session it attached to: show what is known (never a stale song)
        }
    }

    private string _artKey = "";

    /// <summary>The song's properties read again after these delays (ms): a cover sent after the title.</summary>
    private void LookAgain(GlobalSystemMediaTransportControlsSession s, params int[] delays)
    {
        foreach (var ms in delays)
            _ = Task.Delay(ms).ContinueWith(_ => { if (s == _session) _ = ReadPropertiesAsync(s); });
    }

    /// <summary>A cover's fingerprint: its length and a hash of its bytes.</summary>
    private static string ArtKey(byte[] b) => b.Length + ":" + Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(b));

    private static async Task<byte[]?> ReadArtAsync(IRandomAccessStreamReference reference)
    {
        try
        {
            using var ras = await reference.OpenReadAsync();
            using var stream = ras.AsStreamForRead();
            var ms = new MemoryStream();
            await stream.CopyToAsync(ms);
            return ms.Length > 0 ? ms.ToArray() : null;
        }
        catch { return null; }
    }

    private static BitmapImage? DecodeArt(byte[] bytes)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 400;   // fills a whole small widget at 150 %
            bmp.StreamSource = new MemoryStream(bytes);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    /// <summary>When the island last asked the player to play or pause (Environment.TickCount64): that pause is meant, not a gap between songs.</summary>
    public long AskedAt { get; private set; }

    public async Task TogglePlayPause()
    {
        AskedAt = Environment.TickCount64;
        try
        {
            if (_session != null) { if (!await _session.TryTogglePlayPauseAsync()) Refused("play/pause", 0xB3); }
            else if (_legacy != null) LegacyPlayers.PlayPause(_legacy);
        }
        catch (Exception ex) { Log.Write("media: play/pause: " + ex.GetType().Name + ": " + ex.Message); Refused("play/pause", 0xB3); }
        SoonRefresh();
    }

    public async Task Next()
    {
        try
        {
            if (_session != null) { if (!await _session.TrySkipNextAsync()) Refused("next", 0xB0); }
            else if (_legacy != null) LegacyPlayers.Next(_legacy);
        }
        catch (Exception ex) { Log.Write("media: next: " + ex.GetType().Name + ": " + ex.Message); Refused("next", 0xB0); }
        SoonRefresh();
    }

    public async Task Previous()
    {
        try
        {
            if (_session != null) { if (!await _session.TrySkipPreviousAsync()) Refused("previous", 0xB1); }
            else if (_legacy != null) LegacyPlayers.Previous(_legacy);
        }
        catch (Exception ex) { Log.Write("media: previous: " + ex.GetType().Name + ": " + ex.Message); Refused("previous", 0xB1); }
        SoonRefresh();
    }

    /// <summary>
    /// The player said no (or its session is dead): the same command as the keyboard's media key, which Windows
    /// hands to the player it thinks is current. Not in test runs: the user's own player is left alone.
    /// </summary>
    private void Refused(string what, byte mediaKey)
    {
        Log.Write($"media: {what}: {PrettyAppName(_appId)} said no, sent as a media key");
        if (!Settings.ReadOnly) Native.PressKey(mediaKey);
    }

    /// <summary>After a command: read the player again shortly (its own report can take seconds).</summary>
    private void SoonRefresh()
    {
        _ = Task.Delay(400).ContinueWith(_ => { try { Refresh(); } catch (Exception e) { Log.Write("media: refresh: " + e.Message); } });
    }

    /// <summary>Atoll's own player: Windows media controls can't move it, so a seek goes to it directly.</summary>
    public Func<TimeSpan, bool>? OwnSeek { get; set; }

    public async Task Seek(TimeSpan position)
    {
        if (_session != null && IsOwn(_appId)) 
        {
            if (OwnSeek?.Invoke(position) != true) return;
            lock (_lock) { _position = position; _positionAt = DateTimeOffset.Now; }   // Windows hears of it seconds later
            Changed?.Invoke();
            return;
        }
        try
        {
            if (_session is not { } s) return;
            // the position is counted from the timeline's start (not always 0); the player's own report comes seconds
            // later: till then the bar stays where it was let go instead of jumping back
            if (await s.TryChangePlaybackPositionAsync((s.GetTimelineProperties().StartTime + position).Ticks))
            {
                lock (_lock) { if (s == _session) { _position = position; _positionAt = DateTimeOffset.Now; } }
                Changed?.Invoke();
                SoonRefresh();
            }
        }
        catch (Exception ex) { Log.Write("media: seek: " + ex.GetType().Name + ": " + ex.Message); }
    }

    /// <summary>The service open in Atoll's own player window: Windows only sees "msedgewebview2.exe".</summary>
    public static string WebPlayerName { get; set; } = "";

    /// <summary>Pause this app's session, whichever one the island shows.</summary>
    public async Task Pause(string appId)
    {
        try
        {
            foreach (var s in _manager?.GetSessions() ?? [])
                if (s.SourceAppUserModelId == appId) await s.TryPauseAsync();
        }
        catch (Exception ex) { Log.Write("media: pause: " + ex.GetType().Name + ": " + ex.Message); }
    }

    /// <summary>The player the island shows pauses (the sleep timer). An old player only toggles: call it while it plays.</summary>
    public async Task PauseCurrent()
    {
        AskedAt = Environment.TickCount64;
        try
        {
            if (_session != null) await _session.TryPauseAsync();
            else if (_legacy != null) LegacyPlayers.PlayPause(_legacy);
        }
        catch (Exception ex) { Log.Write("media: pause current: " + ex.GetType().Name + ": " + ex.Message); }
        SoonRefresh();
    }

    /// <summary>The session of Atoll's own player (radio, files).</summary>
    /// <summary>The island's own web player (a service's site in the Music tab) plays this.</summary>
    public static bool IsOwnWeb(string aumid) => aumid.StartsWith("msedgewebview2", StringComparison.OrdinalIgnoreCase) && WebPlayerName.Length > 0;

    public static bool IsOwn(string aumid) => aumid.Contains("DynamicIsland", StringComparison.OrdinalIgnoreCase);

    public static string PrettyAppName(string aumid)
    {
        if (string.IsNullOrEmpty(aumid)) return "";
        if (aumid.StartsWith("msedgewebview2", StringComparison.OrdinalIgnoreCase) && WebPlayerName.Length > 0) return WebPlayerName;
        if (IsOwn(aumid)) return "Atoll";
        // the Yandex Music app ("ru.yandex.desktop.music") and its old Store version ("A025C540.Yandex.Music_…!App")
        if (aumid.Contains("yandex", StringComparison.OrdinalIgnoreCase) && aumid.Contains("music", StringComparison.OrdinalIgnoreCase))
            return L.T("Яндекс Музыка");
        // installed web apps: "Chrome._crx_<id>", "MSEdge._crx_<id>"
        var crx = aumid.IndexOf("._crx_", StringComparison.OrdinalIgnoreCase);
        if (crx > 0) return (aumid[..crx].Equals("MSEdge", StringComparison.OrdinalIgnoreCase) ? "Edge" : aumid[..crx]) + L.T(" · веб-приложение");
        var name = aumid;
        var bang = name.LastIndexOf('!');
        if (bang >= 0) name = name[(bang + 1)..];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        name = name.Replace("App", "", StringComparison.Ordinal).Trim();
        if (name.Length == 0) return "";
        // Firefox and some others report a hash instead of a name.
        if (name.Length >= 12 && name.All(Uri.IsHexDigit)) return L.T("Браузер");
        return char.ToUpper(name[0]) + name[1..];
    }
}
