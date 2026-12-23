#if DEBUG   // demo videos: not in the release build
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// TikTok no. 2 (the «Будни» stage and the Atelier): "--tiktok2-screen &lt;folder&gt; [--dry]". The user's live
/// wallpaper and the real cursor, as in no. 1: every window minimized first and brought back after, a 15 s countdown,
/// the mouse or Esc stops it. Each scene falls on its word of the voiceover and on the beat of the music (Nightcall:
/// 91.4 BPM, its drums come in at 10.75 s). The typing is shown in a box of our own: no key is pressed and no keyboard
/// hook runs. The sound outputs are the made-up pair, the sleep timer pauses nothing, the morning card's meeting is
/// made up. No camera here: every frame logs where the island, its note, its card, the Atelier and the box are on the
/// monitor, and where the cursor is; tools/edit-tiktok2.py cuts the 9:16 shots from that.
/// --dry: the same scenes on the island where it stands, nothing minimized or filmed, the mouse left alone, no glass;
/// pictures of our own windows at the key moments.
/// </summary>
public partial class MainWindow
{
    /// <summary>The music's beat number k in seconds from the start (k = 16: the drums come in).</summary>
    private static double Beat(double k) => 10.751 + (k - 16) * 0.65669;

    private readonly List<object> _f2Frames = [];
    private readonly List<object> _f2Marks = [];
    private Func<Point?>? _aim;   // where the cursor goes, in monitor pixels; null: out of the way
    private Point _cur2;
    private bool _dry;
    private TypeBox? _typeBox;

    private async Task RunTikTok2Async(string folder, bool dry)
    {
        folder = Path.GetFullPath(folder);
        Directory.CreateDirectory(folder);
        _dry = dry;
        Island.IsHitTestVisible = false;
        NoClickOutside = true;
        _settings.ExpandOnHover = false;
        _settings.MirrorNotifications = false;   // nothing of the user's may come up on the island while it is filmed
        _settings.PlacePerApp = false;
        _bridge.Stop();                          // nor an agent's question or notice
        _settings.Glass = !dry;                  // a dry run's glass would hold whatever is behind it
        ApplyGlass();
        _fakeCursor = null;                      // the character's eyes follow the real cursor
        var b = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        _monitor = new Rect(b.X, b.Y, b.Width, b.Height);
        if (!dry)
        {
            // a little below the screen's top: the 9:16 frame is cut out of a landscape screen, and a phone's own
            // bar covers the top of a video
            _settings.Attach = "";
            _settings.Docked = false;
            _settings.CenterX = (b.X + b.Width / 2.0) / Dpi;
            _settings.Top = (b.Y + 215) / Dpi;
        }
        _settings.IslandScale = 100;
        ApplyIslandScale();
        _settings.TabIcons = "always";
        ApplyTabIconsMode();
        ApplyDock(animate: false);
        ClampPosition();
        _settings.SleepAction = "pause";
        _demoToggles["out"] = false;
        _demoIdle = true;
        UpdateMediaUi();
        SetMode(Mode.Compact);
        await Task.Delay(6000);   // the weather comes, the layout settles

        if (!dry)
        {
            Shell("MinimizeAll");
            await Task.Delay(800);
            Native.KeepTopmost(_hwnd);
            for (int i = 15; i > 0; i--)
            {
                ShowToast("\uE714", $"Запись через {i}", "Отпустите мышь. Шевельнёте мышью или Esc — стоп", null, null, 1300);
                await Task.Delay(1000);
            }
            _pinnedOpen = false;
            SetMode(Mode.Compact);
            await Task.Delay(900);
        }
        _typeBox = new TypeBox { Left = -10000, Top = -10000 };
        _typeBox.Show();
        _typeBox.PlaceUnder(Island);
        _cur2 = Parked();
        CompositionTarget.Rendering += Film2Frame;
        await Task.Delay(1000);

        ScreenRecorderLib.Recorder? rec = null;
        Task<string?>? finished = null;
        if (dry) _promoClock.Restart();
        else (rec, finished) = await StartScreenRecordingAsync(Path.Combine(folder, "screen.mp4"));   // the clock starts at the first frame
        try
        {
            await FilmTikTok2(folder);
        }
        catch (TikTokStopped)
        {
            Log.Write("tiktok2: stopped by the mouse or Esc");
            ShowToast("\uE71A", "Запись остановлена", "Мышь или Esc", null, null, 3000);
        }
        catch (Exception e)
        {
            Log.Write("tiktok2: failed: " + e);
        }
        double total = _promoClock.Elapsed.TotalSeconds;
        rec?.Stop();
        var file = finished == null ? null : await finished;
        CompositionTarget.Rendering -= Film2Frame;
        File.WriteAllText(Path.Combine(folder, "film.json"), JsonSerializer.Serialize(new
        {
            total,
            stopped = _stopFilm,
            dry,
            monitor = new[] { _monitor.Width, _monitor.Height },
            work = WorkArea(),
            frames = _f2Frames,
            marks = _f2Marks,
        }));
        Log.Write($"tiktok2: {(dry ? "dry run" : file ?? "the recording failed")}, {total:0.00} s, {_f2Frames.Count} frames, {_f2Marks.Count} marks");
        _typeBox.Close();
        if (!dry) Shell("UndoMinimizeALL");
        await Task.Delay(_stopFilm ? 3000 : 500);
        Application.Current.Shutdown();
    }

    private double[] WorkArea()
    {
        var w = System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea;
        return [w.X - _monitor.X, w.Y - _monitor.Y, w.Width, w.Height];
    }

    /// <summary>Out of the 9:16 frame: low on the right of the screen.</summary>
    private Point Parked() => new(_monitor.X + _monitor.Width * 0.9, _monitor.Y + _monitor.Height * 0.88);

    /// <summary>An element's box on the monitor (pixels), or null when it is not on the screen.</summary>
    private double[]? On(FrameworkElement? e)
    {
        if (e == null || !e.IsVisible || e.ActualWidth < 1 || PresentationSource.FromVisual(e) == null) return null;
        try
        {
            var a = e.PointToScreen(new Point(0, 0));
            var z = e.PointToScreen(new Point(e.ActualWidth, e.ActualHeight));
            return [Math.Round(Math.Min(a.X, z.X) - _monitor.X, 1), Math.Round(Math.Min(a.Y, z.Y) - _monitor.Y, 1), Math.Round(Math.Abs(z.X - a.X), 1), Math.Round(Math.Abs(z.Y - a.Y), 1)];
        }
        catch (InvalidOperationException) { return null; }
    }

    private static Point? Spot(FrameworkElement e, double fx = 0.5, double fy = 0.5)
    {
        if (!e.IsVisible || PresentationSource.FromVisual(e) == null) return null;
        try { return e.PointToScreen(new Point(e.ActualWidth * fx, e.ActualHeight * fy)); }
        catch (InvalidOperationException) { return null; }
    }

    private void Mark(string kind, FrameworkElement? e = null, string? name = null) =>
        _f2Marks.Add(new { t = Math.Round(_promoClock.Elapsed.TotalSeconds, 4), kind, name, r = On(e), m = new[] { Math.Round(_cur2.X - _monitor.X, 1), Math.Round(_cur2.Y - _monitor.Y, 1) } });

    /// <summary>
    /// Every frame: where everything is (monitor pixels), then the real cursor eased toward its aim. The user taking
    /// the mouse back (it is not where the script put it) or Esc stops the film; a dry run leaves the mouse alone.
    /// </summary>
    private void Film2Frame(object? sender, EventArgs e)
    {
        double t = _promoClock.Elapsed.TotalSeconds;
        double dt = Math.Clamp(t - _lastFrameT, 0, 0.1);
        _lastFrameT = t;
        _f2Frames.Add(new
        {
            t = Math.Round(t, 4),
            i = On(Island),
            n = _keyPill is { Opacity: > 0.05 } && _keyLayer?.IsVisible == true ? On(_keyPill) : null,
            c = _dayCard is { IsVisible: true, Opacity: > 0.05 } ? On(_dayCard.Content as FrameworkElement) : null,
            p = _atelierPanel is { IsVisible: true } ? On(_atelierPanel.Content as FrameworkElement) : null,
            b = _typeBox is { IsVisible: true, Opacity: > 0.05 } ? On(_typeBox.Card) : null,
            m = new[] { Math.Round(_cur2.X - _monitor.X, 1), Math.Round(_cur2.Y - _monitor.Y, 1) },
        });

        if (_stopFilm) return;
        Native.GetCursorPos(out var now);
        if (!_dry)
        {
            if (Native.KeyDown(0x1B)) { _stopFilm = true; Log.Write($"tiktok2: Esc at {t:0.00} s"); return; }
            if (_realSet is Native.POINT set && Math.Abs(now.X - set.X) + Math.Abs(now.Y - set.Y) > 40)
            {
                _stopFilm = true;
                Log.Write($"tiktok2: the cursor is at {now.X},{now.Y}, the script put it at {set.X},{set.Y} ({t:0.00} s)");
                return;
            }
        }
        var aim = _aim?.Invoke() ?? Parked();
        double k = Math.Min(1, dt * 7);
        _cur2 = new Point(_cur2.X + (aim.X - _cur2.X) * k, _cur2.Y + (aim.Y - _cur2.Y) * k);
        if (_dry) return;
        // inside the monitor: Windows holds the cursor at its edge, and that must not look like the user's hand
        var p = new Native.POINT
        {
            X = (int)Math.Round(Math.Clamp(_cur2.X, _monitor.Left + 2, _monitor.Right - 3)),
            Y = (int)Math.Round(Math.Clamp(_cur2.Y, _monitor.Top + 2, _monitor.Bottom - 3)),
        };
        Native.SetCursorPos(p.X, p.Y);
        _realSet = p;
    }

    private async Task FilmTikTok2(string dir)
    {
        async Task At(double t)
        {
            while (_promoClock.Elapsed.TotalSeconds < t)
            {
                if (_stopFilm) throw new TikTokStopped();
                await Task.Delay(Math.Clamp((int)((t - _promoClock.Elapsed.TotalSeconds) * 1000), 1, 15));
            }
            if (_stopFilm) throw new TikTokStopped();
        }
        void Aim(FrameworkElement e, double fx = 0.5, double fy = 0.5) => _aim = () => Spot(e, fx, fy);
        void Rest() => _aim = null;
        void Tap(UIElement e) => e.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
        async Task Press()
        {
            Squish(1 - 0.045 * LiquidK);
            _press.Target = 96; StartRendering();
            await Task.Delay(170);
            _press.Target = 100; Unsquish(1.6); StartRendering();
        }
        void Picture(string name) { if (_dry) ComposeOurs(dir, name); }
        T InPanel<T>(Func<T, bool> pick) where T : DependencyObject =>
            FindAll<T>((DependencyObject)_atelierPanel!.Content).FirstOrDefault(pick) ?? throw new InvalidOperationException("not in the Atelier: " + typeof(T).Name);
        RadioButton Chip(string text) => InPanel<RadioButton>(r => r.Content is string s && s == text || r.Content is TextBlock tb && tb.Text == text);
        CheckBox Switch(string text) => InPanel<CheckBox>(c => c.Content is string s && s == text);
        void Turn(CheckBox c) { c.IsChecked = true; c.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
        string Clock(TimeSpan at) => DateTime.Today.Add(at).ToString(_settings.Clock12 ? "h:mm" : "HH:mm", L.Culture);
        var box = _typeBox!;

        // ---------------------------------------------------- «Пишешь «привет»… а получается вот это.»
        Mark("scene", null, "hook");
        foreach (var (c, at) in "ghbdtn".Zip(new[] { Beat(0), 0.40, 0.55, 0.70, 0.85, 1.00 }))
        {
            await At(at);
            box.Type(c);
            Mark("key");
        }
        await At(1.3); Picture("01-typed");
        await At(Beat(5));   // «вот это»
        box.Squiggle(true);
        Mark("word", box.Word);
        await At(3.9); Picture("02-squiggle");

        // ---------------------------------------------------- «Теперь Атолл сам исправляет раскладку — прямо пока ты печатаешь.»
        await At(Beat(8) - 0.14);
        box.Type(' ');
        Mark("key");
        await At(Beat(8));   // the bar the music lifts on
        box.Fix("привет");
        ShowFixNote("ghbdtn", "привет");
        Mark("fix", box.Word);
        await At(6.2); Picture("03-fixed");
        foreach (var (c, at) in "как дела?".Zip(new[] { 6.85, 6.97, 7.09, 7.21, 7.33, 7.45, 7.57, 7.69, 7.85 }))
        {
            await At(at);
            box.Type(c);
            Mark("key");
        }
        await At(8.0); Picture("04-typed-on");
        await At(Beat(12) - 0.2);
        HideKeyPill();
        box.FadeOut();

        // ---------------------------------------------------- «Колонки или наушники? Один клик.»
        await At(Beat(12));
        Mark("scene", null, "output");
        _pinnedOpen = true;
        TabSystem.IsChecked = true;
        Expand();
        var (circle, _, _) = _toggles["out"];
        await At(9.3);
        Aim(circle);
        Mark("spot", circle, "circle");
        await At(9.9); Picture("05-system");
        await At(Beat(16));   // the drums come in
        Tap(circle);
        Mark("click", circle);
        await At(11.2); Picture("06-headphones");

        // ---------------------------------------------------- «Засыпаешь под музыку? Таймер сна сам поставит её на паузу, когда кончится трек.»
        await At(Beat(17));
        Mark("scene", null, "sleep");
        _demoIdle = false;
        // the track's last minute begins right on the beat the warning comes on
        _demoMedia = _demoMedia! with { IsPlaying = true, Position = _demoMedia.Duration - TimeSpan.FromSeconds(60.1 + Beat(23) - Beat(17)), PositionUpdatedAt = DateTimeOffset.Now };
        UpdateMediaUi();
        Aim(TabTimer);
        await At(Beat(18));
        TabTimer.IsChecked = true;
        Mark("click", TabTimer);
        var trackEnd = _sleepPresets!.Children.OfType<Button>().Last();
        await At(12.6);
        Aim(trackEnd);
        Mark("spot", trackEnd, "track-end");
        await At(13.1); Picture("07-timer");
        await At(Beat(20));
        Mark("click", trackEnd);   // before the presets fold away
        StartSleepAtTrackEnd();
        await At(13.8); Picture("08-sleep-started");
        await At(Beat(21));
        Rest();
        _pinnedOpen = false;
        SetMode(Mode.Compact);
        await At(15.0); Picture("09-pill-countdown");
        await At(Beat(23));
        WatchSleepTimer();   // a minute before the track ends: the card
        Mark("card", null, "sleep");
        await At(16.2); Picture("10-sleep-card");

        // ---------------------------------------------------- «Утром — погода и первая встреча, а вечером — будильник перед ранней планёркой.»
        await At(Beat(25));
        Mark("scene", null, "day");
        _sleep.Cancel();
        _sleepCardTitle = null;
        UpdateSleepTile();
        _demoIdle = true;   // the night is over: the morning island shows the time and the weather
        UpdateMediaUi();
        UpdateLive();
        MorningCardFor(new CalendarService.Event("Утренний созвон", DateTime.Today.AddHours(10), false, false));
        Mark("card", null, "morning");
        await At(17.6);
        if (FindAll<Border>((DependencyObject)_dayCard!.Content).FirstOrDefault(x => x.Child is TextBlock { Text: var s } && s.Contains("Созвон")) is { } meeting)
            Aim(meeting);
        await At(18.4); Picture("11-morning");
        await At(Beat(29) - 0.3);
        Rest();
        await At(Beat(29));
        OfferAlarm(new CalendarService.Event("Планёрка", DateTime.Today.AddDays(1).AddHours(8.5), false, false), new TimeSpan(7, 30, 0));
        Mark("card", null, "evening");
        var alarm = FindAll<Border>((DependencyObject)_dayCard.Content).First(x => x.Child is TextBlock { Text: var s } && s.StartsWith("Будильник", StringComparison.Ordinal));
        await At(20.2);
        Aim(alarm);
        Mark("spot", alarm, "alarm");
        await At(20.8); Picture("12-evening");
        await At(Beat(32));
        Mark("click", alarm);
        Tap(alarm);
        // a demo run sets no alarm, so its notice is shown here as the real one says it
        ShowToast("\uE823", L.F("Будильник на {0}", Clock(new TimeSpan(7, 30, 0))), "Планёрка", null, new SolidColorBrush(ClockOrange), 1500);
        await At(21.8); Picture("13-alarm-set");

        // ---------------------------------------------------- «А чтобы сделать остров своим — зажми Alt и кликни. Меняй что угодно.»
        await At(22.4);
        Rest();
        _demoIdle = false;   // music again, behind the notice: the cover is what the Atelier turns into a record
        UpdateMediaUi();
        await At(22.9);
        Mark("scene", null, "atelier");
        Aim(MiniArt);
        await At(Beat(36));   // «зажми Alt»: what Alt held over the island shows (no key is pressed)
        EnsureAtelierLayer();
        _atelierLayer!.Visibility = Visibility.Visible;
        GrowWindow();
        DrawPeek(MiniArt, "cover");
        Mark("alt", MiniArt);
        await At(24.4); Picture("14-alt");
        await At(Beat(38));   // «и кликни»
        Mark("click", MiniArt);
        _ = Press();
        EnterAtelier("cover");
        PanelUnderIsland();
        var record = Chip(L.T("Пластинка"));
        await At(Beat(38) + 0.3);
        Aim(record);
        await At(Beat(39));   // «Меняй…»
        record.IsChecked = true;
        Mark("click", record);
        var spin = Switch(L.T("Крутится, пока играет музыка"));
        await At(Beat(39) + 0.28);
        Aim(spin, 0.92);
        await At(Beat(40));
        Turn(spin);
        Mark("click", spin);
        var fromCover = Switch(L.T("Акцент — из цвета обложки"));
        await At(Beat(40) + 0.28);
        Aim(fromCover, 0.92);
        await At(Beat(41));
        Turn(fromCover);
        Mark("click", fromCover);
        await At(27.4); Picture("15-record");
        var pillChip = Chip(L.T("Пилюля"));
        await At(Beat(41) + 0.28);
        Aim(pillChip);
        await At(Beat(42));
        pillChip.IsChecked = true;
        Mark("click", pillChip);
        await At(Beat(42) + 0.12);
        var stroke = InPanel<Views.Scrubber>(s => s.Label == L.T("Обводка"));
        Aim(stroke, 0.7, 0.6);
        await At(Beat(43));
        stroke.Value = 2;
        Tap(InPanel<Border>(x => x.Tag is string s && s == "accent" && x.Width == 24));
        Mark("click", stroke);
        await At(28.8); Picture("16-outline");
        var done = InPanel<Button>(x => x.Content is string s && s == L.T("Готово"));
        await At(Beat(43) + 0.28);
        Aim(done);
        await At(Beat(44));
        Mark("click", done);
        ExitAtelier();

        // ---------------------------------------------------- «Атолл — динамический остров для Windows. Ссылка в профиле!»
        await At(Beat(44) + 0.35);
        Rest();
        Mark("scene", null, "end");
        await At(30.0); Picture("17-new-look");
        await At(Beat(46));
        ShowToast("\uE71B", "Ссылка в профиле", "Атолл — динамический остров для Windows", null, null, 1700);
        Mark("toast", null, "link");
        await At(30.9); Picture("18-link");
        await At(Beat(48) + 0.8);
    }

    /// <summary>The morning card as WatchDay shows it at eight, with a made-up first meeting (never the user's calendar).</summary>
    private void MorningCardFor(CalendarService.Event meeting)
    {
        var culture = L.Culture;
        var (title, text, first) = DayPlan.Morning(DateTime.Today.AddHours(8), _lastWeather, [meeting], culture);
        var buttons = first == null ? null : new List<(string, Action)>
        {
            (first.Start.ToString(_settings.Clock12 ? "h:mm" : "HH:mm", culture) + " " + Shorten(first.Title, 16), () => { }),
        };
        string glyph = _lastWeather is { } w ? WeatherService.Glyph(w.Code, w.IsDay) : "";
        ShowDayCard(glyph, Color.FromRgb(0xFF, 0x9F, 0x0A), title, text, null, 15000, buttons);
    }

    /// <summary>The Atelier under the island instead of beside it: the two one above the other fit a 9:16 frame.</summary>
    private void PanelUnderIsland()
    {
        if (_atelierPanel is not { } p || PresentationSource.FromVisual(Island) == null) return;
        p.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(p);
        var a = Island.PointToScreen(new Point(0, 0));
        var z = Island.PointToScreen(new Point(Island.ActualWidth, Island.ActualHeight));
        p.Left = (a.X + z.X) / 2 / dpi.DpiScaleX - p.ActualWidth / 2;
        p.Top = z.Y / dpi.DpiScaleY + 30;
    }

    /// <summary>Dry runs: our own windows (the island, its card, the Atelier, the box) drawn where they stand, on grey.</summary>
    private void ComposeOurs(string dir, string name)
    {
        try
        {
            var parts = new List<(FrameworkElement E, double[] R)>();
            void Add(FrameworkElement? e) { if (On(e) is { } r) parts.Add((e!, r)); }
            Add(Root);
            Add(_dayCard is { IsVisible: true, Opacity: > 0.05 } ? _dayCard.Content as FrameworkElement : null);
            Add(_atelierPanel is { IsVisible: true } ? _atelierPanel.Content as FrameworkElement : null);
            Add(_typeBox is { IsVisible: true, Opacity: > 0.05 } ? _typeBox.Content as FrameworkElement : null);
            // the part worth seeing: the island, its note and the other windows, not the island window's empty rest
            var focus = Rect.Empty;
            foreach (var r in new[] { On(Island), _keyPill is { Opacity: > 0.05 } ? On(_keyPill) : null }.Concat(parts.Skip(1).Select(x => x.R)))
                if (r != null) focus.Union(new Rect(r[0], r[1], r[2], r[3]));
            if (focus.IsEmpty) return;
            focus.Inflate(24, 24);
            const double k = 1.5;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x5A, 0x63, 0x70)), null, new Rect(0, 0, focus.Width * k, focus.Height * k));
                // the element's own box, not its drawn bounds: those reach out to shadows and hidden layers and
                // would stretch the picture out of place; the brush keeps the element's offset (a margin) in it
                foreach (var (e, r) in parts)
                {
                    var o = VisualTreeHelper.GetOffset(e);
                    dc.DrawRectangle(new VisualBrush(e) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(o.X, o.Y, e.ActualWidth, e.ActualHeight) },
                        null, new Rect((r[0] - focus.X) * k, (r[1] - focus.Y) * k, r[2] * k, r[3] * k));
                }
            }
            var rtb = new RenderTargetBitmap((int)(focus.Width * k), (int)(focus.Height * k), 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            CaptureService.SavePng(rtb, Path.Combine(dir, name + ".png"));
        }
        catch (Exception e) { Log.Write("tiktok2: picture " + name + ": " + e.Message); }
    }

    /// <summary>
    /// The hook's message box, a window of our own under the island: the letters as they are typed, the misspelt
    /// word underlined, and the word the layout fix puts right rolling in over it.
    /// </summary>
    private sealed class TypeBox : Window
    {
        private readonly TextBlock _word = Line(), _ghost = Line(), _after = Line(), _hint = Line();
        private readonly Border _lit = new() { CornerRadius = new CornerRadius(7), Margin = new Thickness(-5, -1, -5, -1), Opacity = 0 };
        private readonly System.Windows.Shapes.Path _squiggle = new() { StrokeThickness = 1.8, Opacity = 0, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, -4), StrokeLineJoin = PenLineJoin.Round };
        private readonly System.Windows.Shapes.Rectangle _caret = new() { Width = 2, Height = 27, RadiusX = 1, RadiusY = 1, Margin = new Thickness(2, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        private readonly DispatcherTimer _blink = new() { Interval = TimeSpan.FromMilliseconds(530) };
        private TextBlock _into;
        private DateTime _typedAt;

        public FrameworkElement Card { get; }
        public FrameworkElement Word { get; }

        private static TextBlock Line()
        {
            var t = new TextBlock { FontSize = 22, FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"), VerticalAlignment = VerticalAlignment.Center };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
            return t;
        }

        public TypeBox()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            SizeToContent = SizeToContent.WidthAndHeight;
            Title = "Atoll typing";
            _into = _word;
            _hint.Text = "Сообщение";
            _hint.SetResourceReference(TextBlock.ForegroundProperty, "Fg3");
            _lit.Background = new SolidColorBrush(Color.FromArgb(0x5C, 0x0A, 0x84, 0xFF));
            _squiggle.Stroke = new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A));
            _caret.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "AccentBlue");
            _ghost.Opacity = 0;
            _word.RenderTransform = new TranslateTransform();
            _ghost.RenderTransform = new TranslateTransform();
            // the words roll inside their own line: the old one goes up out of it, the new one comes up into it
            var roll = new Grid { ClipToBounds = true, Children = { _ghost, _word } };
            var cell = new Grid { Children = { _lit, roll, _squiggle } };
            Word = cell;
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { cell, _after, _caret } };
            var field = new Grid { Margin = new Thickness(26, 0, 8, 0), Children = { _hint, row } };
            var arrow = new TextBlock { Text = "\uE724", FontSize = 17, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            arrow.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            var send = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(22), Margin = new Thickness(0, 0, 8, 0), Child = arrow };
            send.SetResourceReference(Border.BackgroundProperty, "AccentBlue");
            Grid.SetColumn(send, 1);
            var grid = new Grid { ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } }, Children = { field, send } };
            var card = new Border
            {
                Width = 460, Height = 60, CornerRadius = new CornerRadius(30), BorderThickness = new Thickness(1), Child = grid, Margin = new Thickness(30),
                Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x12, 0x12, 0x16)),
                Effect = new DropShadowEffect { BlurRadius = 28, ShadowDepth = 6, Direction = 270, Opacity = 0.45, Color = Colors.Black },
            };
            card.SetResourceReference(Border.BorderBrushProperty, "GlassRim");
            Card = card;
            Content = card;
            SourceInitialized += (_, _) =>
            {
                var h = new WindowInteropHelper(this).Handle;
                // a tool window that never takes the focus
                Native.SetWindowLong(h, Native.GWL_EXSTYLE, Native.GetWindowLong(h, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW | 0x08000000);
            };
            _blink.Tick += (_, _) => _caret.Opacity = (DateTime.Now - _typedAt).TotalMilliseconds < 450 || _caret.Opacity < 0.5 ? 1 : 0;
            _blink.Start();
            Closed += (_, _) => _blink.Stop();
        }

        /// <summary>Centred under the island, a little apart from it.</summary>
        public void PlaceUnder(FrameworkElement island)
        {
            UpdateLayout();
            var dpi = VisualTreeHelper.GetDpi(this);
            var a = island.PointToScreen(new Point(0, 0));
            var z = island.PointToScreen(new Point(island.ActualWidth, island.ActualHeight));
            Left = (a.X + z.X) / 2 / dpi.DpiScaleX - ActualWidth / 2;
            Top = z.Y / dpi.DpiScaleY + 40 - Card.Margin.Top;
        }

        public void Type(char c)
        {
            _typedAt = DateTime.Now;
            _caret.Opacity = 1;
            _hint.Visibility = Visibility.Collapsed;
            if (c == ' ' && _into == _word) _into = _after;   // the word is done: whatever comes next goes after it
            _into.Text += c;
        }

        /// <summary>The red wavy line of a word no dictionary knows.</summary>
        public void Squiggle(bool on)
        {
            if (on)
            {
                _word.UpdateLayout();
                var g = new StreamGeometry();
                using (var ctx = g.Open())
                {
                    ctx.BeginFigure(new Point(0, 2.5), false, false);
                    for (double x = 2.5, up = 0; x <= _word.ActualWidth; x += 2.5, up = 2.5 - up) ctx.LineTo(new Point(x, up), true, true);
                }
                g.Freeze();
                _squiggle.Data = g;
            }
            _squiggle.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 1 : 0, TimeSpan.FromMilliseconds(on ? 140 : 200)));
        }

        /// <summary>The word as it was meant: the typed one rolls up and out, the right one rolls in, lit for a moment.</summary>
        public void Fix(string meant)
        {
            Squiggle(false);
            _ghost.Text = _word.Text;
            _word.Text = meant;
            var d = TimeSpan.FromMilliseconds(280);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            ((TranslateTransform)_ghost.RenderTransform).BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -24, d) { EasingFunction = ease });
            _ghost.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, d));
            ((TranslateTransform)_word.RenderTransform).BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(24, 0, d) { EasingFunction = ease });
            _word.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, d));
            _lit.BeginAnimation(OpacityProperty, new DoubleAnimationUsingKeyFrames
            {
                KeyFrames =
                {
                    new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(140))),
                    new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(650))),
                    new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1300))),
                },
            });
        }

        public void FadeOut() => BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(280)));
    }
}
#endif
