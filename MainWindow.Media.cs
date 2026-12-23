using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Shapes;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>Music: now playing, lyrics, app volume, equalizer and the liquid wave.</summary>
public partial class MainWindow
{
    private readonly MediaService _media = new();
    private readonly AudioService _audio = new();
    private readonly LyricsService _lyrics = new();
    private MediaSnapshot? _lastMedia;
    private Lyrics? _currentLyrics;
    private string _lyricsKey = "";
    private DateTimeOffset _songSince;
    /// <summary>Lyrics follow this clock, not the player's rare and jumpy reports.</summary>
    private readonly PlaybackClock _lyricsClock = new();
    private int _lyricIndex = int.MinValue;
    private bool _eqRunning;
    private bool _volumeUpdating;

    private async Task InitMediaAsync()
    {
        _media.Changed += () => Dispatcher.BeginInvoke(UpdateMediaUi);
        ArtRecord.Toggled += () => _ = _media.TogglePlayPause();
        SeekSlider.Format = v => _lastMedia is { } sm && sm.Duration > TimeSpan.Zero ? FormatTime(TimeSpan.FromSeconds(v * sm.Duration.TotalSeconds)) : "0:00";
        SeekSlider.Released += v =>
        {
            if (_lastMedia is not { } sm || sm.Duration <= TimeSpan.Zero) return;
            var to = TimeSpan.FromSeconds(sm.Duration.TotalSeconds * v);
            // pictures and tests: the demo song moves, the user's real player is left alone
            if (_demoMedia != null) { _demoMedia = _demoMedia with { Position = to, PositionUpdatedAt = DateTimeOffset.Now }; UpdateMediaUi(); return; }
            _lyricsClock.Seeked(to, System.Diagnostics.Stopwatch.GetTimestamp());
            _ = _media.Seek(to);
        };
        // while the thumb is held, the time on the left is where the song will jump to
        SeekSlider.ValueChanged += (_, e) =>
        {
            if (!SeekSlider.IsDragging || _lastMedia is not { } sm || sm.Duration <= TimeSpan.Zero) return;
            var at = TimeSpan.FromSeconds(e.NewValue * sm.Duration.TotalSeconds);
            Elapsed.Text = FormatTime(at);
            Remaining.Text = "-" + FormatTime(sm.Duration - at);
        };
        Safely("music player", InitMusicPlayer);
        try { await _media.InitAsync(); } catch { /* media API unavailable */ }
        UpdateMediaUi();
    }

    private BitmapImage? _lastArt;
    private DateTime? _pausedSince;
    private static readonly TimeSpan PausedHideAfter = TimeSpan.FromMinutes(2);

    private bool PausedTooLong => _pausedSince is DateTime p && DateTime.Now - p > PausedHideAfter;

    /// <summary>What plays or is paused, even long paused: the music widget is a player and keeps showing it (the island hides it after a while).</summary>
    private MediaSnapshot? _playerMedia;

    private void UpdateMediaUi()
    {
        var m = _demoIdle ? null : _demoMedia ?? _media.Current;
        _playerMedia = m;
        // a forgotten paused tab shouldn't sit on the island forever
        if (m != null && !m.IsPlaying)
        {
            _pausedSince ??= DateTime.Now;
            if (PausedTooLong) m = null;
        }
        else _pausedSince = null;
        bool wasPlaying = _lastMedia?.IsPlaying == true;
        if (wasPlaying && m?.IsPlaying != true)
            _musicStoppedAt = Environment.TickCount64 - _media.AskedAt < 3000 ? 0 : Environment.TickCount64;   // a pause asked here is meant at once
        _lastMedia = m;
        bool playing = m?.IsPlaying == true;
        bool hasTrack = m != null && (m.Title.Length > 0 || m.Artist.Length > 0);

        TrackTitle.Text = HomeTrack.Text = BarTitle.Text = hasTrack ? (m!.Title.Length > 0 ? m.Title : L.T("Без названия")) : L.T("Ничего не играет");
        TrackArtist.Text = HomeArtist.Text = BarArtist.Text = hasTrack ? m!.Artist : L.T("Включите музыку в любом плеере");
        ShowTrackSource(hasTrack ? m!.SourceApp : "");

        // a cover shown changes once the new one stays (a player's own icon a moment before the song's cover never shows)
        if (_lastArt != null && !ReferenceEquals(m?.Art, _lastArt) && MusicOn) WaitForCover(m?.Art);
        else { _coverWait?.Stop(); ShowCover(m?.Art); }

        ArtRecord.SetPlaying(playing);
        TintShadow(playing ? _albumColor : null);   // the shadow glows in the cover's colour while it plays
        TrackTitle.Playing = playing;
        MusicBars.SetPlaying(playing);
        PlayPauseButton.Content = HomePlay.Content = BarPlay.Content = playing ? "" : "";
        UpdateEyesVisibility();
        SetEqualizer(playing && !_gameFront);
        if (playing) StartRendering(); // liquid wave
        SyncMusicShown();

        var key = hasTrack ? $"{m!.Artist}\n{m.Title}" : "";
        if (key != _lyricsKey)
        {
            if (_lyricsKey.Length > 0 && key.Length > 0)
            {
                Kick(3.5); // new track
                Character.Cheer();
                PulseGlow(_albumColor ?? Color.FromRgb(0x30, 0xD1, 0x58));
            }
            // only one song after another: at start the player's report from minutes ago is the true place
            _songSince = _lyricsKey.Length > 0 && key.Length > 0 ? DateTimeOffset.Now : default;
            _lyricsKey = key;
            _currentLyrics = null;
            _lyricIndex = int.MinValue;
            ShowLyrics(false, hasTrack ? L.T("Ищу слова…") : L.T("Здесь появятся слова песни"));
            if (_demoMedia != null) { _currentLyrics = DemoLyrics; _lyricsLoaded = key; ShowLyrics(true, ""); }
            else if (hasTrack && _player.Radio && MediaService.IsOwn(m!.AppId)) ShowLyrics(false, L.T("Радио: слов нет"));
            else if (hasTrack) _ = LoadLyricsAsync(m!, key);
            if (_mode == Mode.Expanded && TabMusic.IsChecked == true) RefreshVolume();
        }
        else if (hasTrack && _demoMedia == null && _lyricsLoaded == key && _lyricsForSeconds is { } asked
                 && m!.Duration > TimeSpan.Zero && Math.Abs(m.Duration.TotalSeconds - asked) > 2 && _lyricsRetried != key)
        {
            // the player told the song's length only after the words were looked up (the length then was the song
            // before's): the words found for that length may be another version's, timed for another recording
            _lyricsRetried = key;
            Log.Write($"lyrics: looked up for {asked:0} s, the song is {m.Duration.TotalSeconds:0} s: again");
            _ = LoadLyricsAsync(m, key);
        }

        RefreshMusicExtras();
        UpdateProgress();
        UpdateLyricLine();
    }

    private long _musicStoppedAt;
    private bool _musicShown;
    private BitmapImage? _coverWaiting;
    private DispatcherTimer? _coverWait;

    /// <summary>The music has its place on the island: it plays, or it stopped a moment ago (between two songs, see MotionSpec.SongGap).</summary>
    private bool MusicOn => _lastMedia?.IsPlaying == true || _lastMedia != null && Environment.TickCount64 - _musicStoppedAt < MotionSpec.SongGap * 1000;

    /// <summary>From the media and every tick: the music took or left its place — the island splashes and takes its new size.</summary>
    private void SyncMusicShown()
    {
        bool on = MusicOn;
        if (on == _musicShown) return;
        _musicShown = on;
        UpdateEyesVisibility();
        Kick(2.5); // play / pause splashes
        if (_mode == Mode.Compact) MorphTo(TargetSize(Mode.Compact));
    }

    private void WaitForCover(BitmapImage? art)
    {
        if (_coverWait is { IsEnabled: true } && ReferenceEquals(art, _coverWaiting)) return;
        _coverWaiting = art;
        if (_coverWait == null)
        {
            _coverWait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(MotionSpec.CoverSettle) };
            _coverWait.Tick += (_, _) =>
            {
                _coverWait.Stop();
                if (ReferenceEquals(_lastMedia?.Art, _coverWaiting)) ShowCover(_coverWaiting);
                _coverWaiting = null;
            };
        }
        _coverWait.Stop();
        _coverWait.Start();
    }

    /// <summary>The cover, wherever it shows: a new one of the same music turns over in the pill (if it's there to see) and fades in on the pages.</summary>
    private void ShowCover(BitmapImage? art)
    {
        if (art != null)
        {
            bool turn = !ReferenceEquals(art, _lastArt) && _lastArt != null && !Services.Motion.Reduced && !Lite;
            var brush = new ImageBrush(art) { Stretch = Stretch.UniformToFill };
            brush.Freeze();
            if (turn)
            {
                if (MiniArt.IsVisible && !Services.Motion.Calm) TurnCover(MiniArt, brush);
                else if (MiniArt.IsVisible) CrossfadeCover(MiniArt, brush);   // "Сдержанно": no turning over
                else MiniArt.Background = brush;
                CrossfadeCover(HomeArt, brush);
                CrossfadeCover(BarArt, brush);
            }
            else if (!ReferenceEquals(art, _lastArt) || MiniArt.Background is not (ImageBrush or DrawingBrush)) MiniArt.Background = HomeArt.Background = BarArt.Background = brush;
            _coverBrush = brush.ImageSource == _coverBrush?.ImageSource ? _coverBrush : brush;
            HomeArtPlaceholder.Visibility = Visibility.Collapsed;
        }
        else
        {
            MiniArt.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "ChipBg");
            HomeArt.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "ChipBg");
            BarArt.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "ChipBg");
            HomeArtPlaceholder.Visibility = Visibility.Visible;
            _coverBrush = null;
        }
        ArtRecord.SetCover(art);

        // equaliser, glow and character accents take the cover's colour
        if (!ReferenceEquals(art, _lastArt))
        {
            _lastArt = art;
            _albumColor = _lastArt != null ? DominantColor(_lastArt) : null;
            TintEqBars(_albumColor);
        }
    }

    /// <summary>The cover now (null: none), for the bubble that may carry it.</summary>
    private ImageBrush? _coverBrush;

    private void UpdateProgress()
    {
        var m = _lastMedia;
        if (m == null || m.Duration <= TimeSpan.Zero)
        {
            if (!SeekSlider.IsDragging) SeekSlider.Value = 0;
            ArtRecord.SetProgress(0);
            Elapsed.Text = "0:00";
            Remaining.Text = "-0:00";
            return;
        }
        var pos = m.CurrentPosition;
        double frac = pos.TotalSeconds / m.Duration.TotalSeconds;
        ArtRecord.SetProgress(frac);
        if (SeekSlider.IsDragging) return;   // the thumb is held: the times show where the song will jump to
        SeekSlider.Value = Math.Clamp(frac, 0, 1);
        Elapsed.Text = FormatTime(pos);
        Remaining.Text = "-" + FormatTime(m.Duration - pos);
    }

    private static string FormatTime(TimeSpan t) =>
        t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : $"{(int)t.TotalMinutes}:{t.Seconds:00}";

    private bool _eqFollowing;
    private SolidColorBrush? _eqInk;

    /// <summary>The bars take the cover's colour, gliding to it from the one they have (none: the accent).</summary>
    private void TintEqBars(Color? cover)
    {
        var bars = EqBars.Children.OfType<Rectangle>().ToList();
        if (cover is not Color c)
        {
            foreach (var bar in bars) bar.SetResourceReference(Shape.FillProperty, "Accent");
            return;
        }
        var from = bars.FirstOrDefault()?.Fill is SolidColorBrush shown ? shown.Color : c;
        _eqInk = new SolidColorBrush(from);
        foreach (var bar in bars) bar.Fill = _eqInk;
        if (Services.Motion.Reduced || from == c) { _eqInk.Color = c; return; }
        _eqInk.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(from, c, TimeSpan.FromSeconds(MotionSpec.CoverColour))
        { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } });
    }

    /// <summary>
    /// The pill's cover turns over to the new one: the old turns away edge-on, the new one turns in on a spring (a
    /// cover that spins on a record fades instead: it turns already).
    /// </summary>
    private void TurnCover(System.Windows.Controls.Border art, ImageBrush next)
    {
        if (art.RenderTransform == _coverTurn && _coverTurn != null) { CrossfadeCover(art, next); return; }
        var flip = art.RenderTransform as ScaleTransform ?? new ScaleTransform();
        art.RenderTransformOrigin = new Point(0.5, 0.5);
        art.RenderTransform = flip;
        var away = new DoubleAnimation(flip.ScaleX, 0, TimeSpan.FromSeconds(MotionSpec.CoverTurnOut)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseIn } };
        away.Completed += (_, _) =>
        {
            art.Background = next;
            var ease = new IslandSpringEase { Stiffness = MotionSpec.CoverTurnIn.Stiffness, Damping = MotionSpec.CoverTurnIn.Damping };
            ease.Freeze();
            flip.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0, 1, ease.Duration) { EasingFunction = ease });
        };
        flip.BeginAnimation(ScaleTransform.ScaleXProperty, away);
    }

    /// <summary>The new cover fades in over the old one (each filling the square as the cover always does).</summary>
    private static void CrossfadeCover(System.Windows.Controls.Border art, ImageBrush next)
    {
        if (art.Background is not ImageBrush { ImageSource: { } old } || next.ImageSource == null) { art.Background = next; return; }
        static Drawing Fill(ImageSource img)
        {
            double w = Math.Max(1, img.Width), h = Math.Max(1, img.Height), k = Math.Max(1 / w, 1 / h);
            return new ImageDrawing(img, new Rect((1 - w * k) / 2, (1 - h * k) / 2, w * k, h * k));
        }
        var top = new DrawingGroup { Opacity = 0, Children = { Fill(next.ImageSource) } };
        var both = new DrawingGroup { ClipGeometry = new RectangleGeometry(new Rect(0, 0, 1, 1)), Children = { Fill(old), top } };
        var brush = new DrawingBrush(both) { Stretch = Stretch.UniformToFill };
        art.Background = brush;
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromSeconds(MotionSpec.CoverFade)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        fade.Completed += (_, _) => { if (art.Background == brush) art.Background = next; };
        top.BeginAnimation(DrawingGroup.OpacityProperty, fade);
    }

    /// <summary>The bars follow the sound (<see cref="PushEqBars"/>) or, without it, pulse by their own pattern.</summary>
    private void FollowEq(bool follow)
    {
        if (follow == _eqFollowing) return;
        _eqFollowing = follow;
        bool on = _eqRunning;
        _eqRunning = !on;   // played again from the start: the pattern goes or comes back
        SetEqualizer(on);
    }

    /// <summary>The bars at these levels (0..1, bass first), from the sound itself.</summary>
    private void PushEqBars(float[] levels)
    {
        if (!_eqFollowing || !_eqRunning) return;
        int i = 0;
        foreach (var bar in EqBars.Children.OfType<Rectangle>())
        {
            if (i >= levels.Length) break;
            var scale = (ScaleTransform)bar.RenderTransform;
            double next = 0.22 + 0.78 * levels[i++];
            if (Math.Abs(next - scale.ScaleY) >= 0.008) scale.ScaleY = next;   // less than a pixel's change redraws for nothing
        }
    }

    private void SetEqualizer(bool on)
    {
        if (on == _eqRunning) return;
        _eqRunning = on;
        foreach (var bar in EqBars.Children.OfType<Rectangle>())
        {
            var scale = (ScaleTransform)bar.RenderTransform;
            if (on && _eqFollowing) { scale.BeginAnimation(ScaleTransform.ScaleYProperty, null); continue; }   // the sound moves them
            if (on)
            {
                scale.BeginAnimation(ScaleTransform.ScaleYProperty,
                    Slow(new DoubleAnimation(0.25, 1.0, TimeSpan.FromMilliseconds(_rng.Next(280, 560)))
                    {
                        AutoReverse = true,
                        RepeatBehavior = RepeatBehavior.Forever,
                        EasingFunction = new SineEase(),
                    }, 30));
            }
            else
            {
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                scale.ScaleY = 0.4;
            }
        }
    }

    private void PlayPause_Click(object sender, RoutedEventArgs e) => _ = _media.TogglePlayPause();
    private void Next_Click(object sender, RoutedEventArgs e) => _ = _media.Next();
    private void Prev_Click(object sender, RoutedEventArgs e) => _ = _media.Previous();

    private void HomeMusic_Click(object sender, MouseButtonEventArgs e)
    {
        if (!_justDragged) TabMusic.IsChecked = true;
    }

    // ------------------------------------------------------------------ volume

    private void RefreshVolume()
    {
        var app = _lastMedia?.AppId ?? "";
        var (vol, perApp) = _audio.GetVolume(app);
        _volumeUpdating = true;
        VolumeSlider.Value = vol;
        _volumeUpdating = false;
        VolumeLabel.Text = perApp && _lastMedia != null
            ? $"{_lastMedia.SourceApp} · {Math.Round(vol * 100)}%"
            : L.F("Общая · {0}%", Math.Round(vol * 100));
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_volumeUpdating || !IsLoaded) return;
        var app = _lastMedia?.AppId ?? "";
        _audio.SetVolume(app, (float)e.NewValue);
        var (_, perApp) = _audio.GetVolume(app);
        VolumeLabel.Text = (perApp && _lastMedia != null ? _lastMedia.SourceApp : L.T("Общая")) + $" · {Math.Round(e.NewValue * 100)}%";
    }

    // ------------------------------------------------------------------ lyrics

    /// <summary>The length the shown words were looked up for, and the song looked up again once already.</summary>
    private double? _lyricsForSeconds;
    private string? _lyricsRetried;

    private async Task LoadLyricsAsync(MediaSnapshot track, string key, bool forceRefresh = false)
    {
        if (!forceRefresh) await Task.Delay(400); // duration often arrives a moment after the title
        if (key != _lyricsKey) return;
        var duration = _lastMedia?.Duration ?? track.Duration;
        _lyricsForSeconds = duration > TimeSpan.Zero ? duration.TotalSeconds : null;

        var lyrics = await _lyrics.GetAsync(track.Artist, track.Title, duration, _lastMedia?.Album ?? track.Album, forceRefresh);
        if (key != _lyricsKey) return;

        _currentLyrics = lyrics;
        _lyricsLoaded = key;
        _lyricIndex = int.MinValue;
        ShowLyrics(lyrics is { Lines.Count: > 0 }, lyrics?.Instrumental == true ? L.T("Инструментальная композиция") : L.T("Слова для этой песни не найдены"));
        UpdateLyricLine();
    }

    private void LyricsRetry_Click(object sender, RoutedEventArgs e)
    {
        if (_lastMedia is not { } track || _lyricsKey.Length == 0) return;
        LyricsEmptyText.Text = "Buscando letra…";
        _ = LoadLyricsAsync(track, _lyricsKey, forceRefresh: true);
    }

    private void ShowLyrics(bool show, string emptyText)
    {
        if (LyricsPanel.ContextMenu == null) LyricsPanel.ContextMenu = LyricsShiftMenu();
        LyricsPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        LyricsOtherVersionHint.Visibility = show && _currentLyrics?.OtherVersion == true ? Visibility.Visible : Visibility.Collapsed;
        LyricsEmpty.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        LyricsEmptyText.Text = emptyText;
    }

    /// <summary>
    /// A right click on the words: earlier or later by a tenth of a second, or back to none (the same shift the lyrics
    /// widget's editor sets), for a player or a recording whose words run a little off.
    /// </summary>
    private System.Windows.Controls.ContextMenu LyricsShiftMenu()
    {
        var menu = new System.Windows.Controls.ContextMenu();
        System.Windows.Controls.MenuItem Item(Action click) { var i = new System.Windows.Controls.MenuItem(); i.Click += (_, _) => click(); menu.Items.Add(i); return i; }
        var earlier = Item(() => ShiftLyrics(100));   // a positive shift runs the words ahead
        var later = Item(() => ShiftLyrics(-100));
        var reset = Item(() => ShiftLyrics(0));
        menu.Opened += (_, _) =>
        {
            earlier.Header = L.T("Слова раньше на 0,1 с");
            later.Header = L.T("Слова позже на 0,1 с");
            reset.Header = L.T("Без сдвига") + (_settings.LyricsOffsetMs != 0 ? " (" + LyricsOffsetText() + ")" : "");
            reset.IsEnabled = _settings.LyricsOffsetMs != 0;
        };
        return menu;
    }

    /// <summary>The key of the track whose lyrics search has finished (found or not).</summary>
    private string _lyricsLoaded = "";

    /// <summary>Where the lyrics are now: the smooth clock plus the user's sync shift.</summary>
    private TimeSpan LyricsPosition()
    {
        var m = _lastMedia;
        if (m == null) return TimeSpan.Zero;
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        int resyncs = _lyricsClock.Resyncs;
        var reported = m.CurrentPosition;
        bool same = _lyricsClock.Key == _lyricsKey;
        // a new song's title comes before its timeline (YouTube Music in Chrome): the place is still the song
        // before's — the words started 72 s in, then jumped back
        if (m.IsPlaying && m.PositionUpdatedAt < _songSince && m.Position > TimeSpan.FromSeconds(2)) reported = same ? _lyricsClock.At(now) : TimeSpan.Zero;
        // paused with no new time sent: the place from when it started playing came back; the clock's own is kept
        else if (!m.IsPlaying && same && DateTimeOffset.Now - m.PositionUpdatedAt > TimeSpan.FromSeconds(2)) reported = _lyricsClock.At(now);
        _lyricsClock.Report(_lyricsKey, reported, m.IsPlaying, now);
        if (_lyricsClock.Resyncs != resyncs && _currentLyrics?.Synced == true)
        {
            // why the words run late after a few songs (2.0.1): what the player said and how far the clock was off
            var off = _lyricsClock.LastCorrection;
            Log.Write("lyrics clock: " + (off is { } o
                ? $"{m.AppId}: corrected by {o.TotalMilliseconds:+0;-0} ms at {m.CurrentPosition.TotalSeconds:0.0} s"
                : $"{m.AppId}: took {m.CurrentPosition.TotalSeconds:0.0} s ({(m.IsPlaying ? "playing" : "paused")}), the report is {(DateTimeOffset.Now - m.PositionUpdatedAt).TotalSeconds:0.0} s old"));
        }
        return _lyricsClock.At(now) + TimeSpan.FromMilliseconds(LyricsShiftMs);
    }

    /// <summary>The user's shift plus the player's own lateness (browsers report the position late).</summary>
    private int LyricsShiftMs => _settings.LyricsOffsetMs + PlaybackClock.SourceLeadMs(_lastMedia?.AppId ?? "");

    /// <summary>Jump to a line of the lyrics (the shift is taken back out, so the line starts as it is shown).</summary>
    private void SeekToLyric(TimeSpan lineTime)
    {
        var to = lineTime - TimeSpan.FromMilliseconds(LyricsShiftMs);
        if (to < TimeSpan.Zero) to = TimeSpan.Zero;
        if (Settings.ReadOnly || _demoMedia != null) { if (_lastMedia != null) _lastMedia = _lastMedia with { Position = to, PositionUpdatedAt = DateTimeOffset.Now }; }
        else _ = _media.Seek(to);
        _lyricsClock.Seeked(to, System.Diagnostics.Stopwatch.GetTimestamp());
        UpdateLyricLine();
        TickMusicLyrics();
    }

    private void UpdateLyricLine()
    {
        var lyrics = _currentLyrics;
        var m = _lastMedia;
        if (lyrics == null || m == null || lyrics.Lines.Count == 0) return;

        var lines = lyrics.Lines;
        var at = LyricsPosition();
        // Synced .lrc keeps exact timestamp + browser lead + 200 ms lookahead;
        // unsynced/fallback uses the unshifted playback position so it never runs ahead of the song or panel.
        var effectiveAt = lyrics.Synced
            ? at
            : TimeSpan.FromMilliseconds(Math.Max(0, at.TotalMilliseconds - PlaybackClock.SourceLeadMs(m.AppId)));
        int index = lyrics.Synced
            ? LyricsService.LineAt(lines, at + TimeSpan.FromMilliseconds(200))
            : LyricsService.EstimateLineIndex(lines.Count, effectiveAt, m.Duration);

        if (index == _lyricIndex)
        {
            if (index >= 0 && lines[index].Text.Length > 0) Karaoke.Sync(effectiveAt, m.IsPlaying);
            return;
        }

        bool forward = index > _lyricIndex && _lyricIndex != int.MinValue;
        _lyricIndex = index;

        string Line(int i) => i >= 0 && i < lines.Count ? (lines[i].Text.Length > 0 ? lines[i].Text : "♪") : "";

        // Update expanded panel text first so panel and compact pill always hold the exact same index and line.
        LyricPrev.Text = Line(index - 1);
        LyricCur.Text = index < 0 ? "♪" : Line(index);
        LyricNext.Text = Line(index + 1);
        LyricNext2.Text = Line(index + 2);

        // Update compact pill with the exact same line index and matching time span.
        if (index >= 0 && lines[index].Text.Length > 0)
        {
            TimeSpan start, next;
            if (lyrics.Synced)
            {
                start = lines[index].Time;
                next = index + 1 < lines.Count ? lines[index + 1].Time : start + TimeSpan.FromSeconds(4);
            }
            else
            {
                (start, next) = LyricsService.EstimatedLineSpan(lines.Count, index, m.Duration);
            }
            Karaoke.SetLine(lines[index].Text, start, next);
            Karaoke.Sync(effectiveAt, m.IsPlaying);
            if (Karaoke.IsVisible && _mode == Mode.Compact && !_hidden && !_editMode)
            {
                CompactView.InvalidateMeasure();   // the line's new width counts now, not after the next layout pass
                MorphTo(PillSize(CompactWidth));
                _w.Use(MotionSpec.WidthLively);
                Kick(0.7);
            }
        }

        if (forward)
        {
            var dur = TimeSpan.FromMilliseconds(260);
            LyricCur.BeginAnimation(OpacityProperty, new DoubleAnimation(0.15, 1, dur));
            LyricCurShift.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(10, 0, dur) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
    }
}
