#if DEBUG
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Services;

namespace DynamicIsland;

public partial class MainWindow
{
    /// <summary>
    /// Test (--run budnitest dir, with --cover): the stage «Будни» without touching the PC. The layout fix: Windows'
    /// own layouts and dictionaries, read only, and its decisions — no keyboard hook, no key typed; its note. The
    /// morning and evening cards. The sleep timer with a recorder where the pause, sleep and shutdown would be. The
    /// sound output switched among made-up outputs (the real ones only listed). Pictures to dir.
    /// </summary>
    private async Task RunBudniTestAsync(string dir)
    {
        Settings.ReadOnly = true;
        Directory.CreateDirectory(dir);
        int fails = 0;
        void Check(string what, bool ok) { if (!ok) fails++; Log.Write($"budnitest: {what} -> {(ok ? "ok" : "FAIL")}"); }
        Island.IsHitTestVisible = false;
        _settings.ExpandOnHover = false;
        NoClickOutside = true;
        await Task.Delay(3000);
        try
        {
            // ---------------------------------------------------------------- the layout fix, read only
            Check("the fixer rests in test runs: no keyboard hook", _fixer?.Running != true);
            var layouts = Native.KeyboardLayouts().Select(LayoutFixer.Build).OfType<LayoutFix.Layout>().ToList();
            Log.Write("budnitest: layouts here: " + string.Join(", ", layouts.Select(l => $"{l.Name} ({l.Script})")));
            var en = layouts.FirstOrDefault(l => l.Name == "en");
            var ru = layouts.FirstOrDefault(l => l.Name == "ru");
            var g = new LayoutFix.Key(0x22, false, false);
            Check("layouts: the English one read from Windows", en != null && en.Script == "Latin" && en.Char(g) == 'g' && en.Char(g with { Shift = true }) == 'G');
            if (ru != null) Check("layouts: the Russian one, Shift and Caps Lock", ru.Script == "Cyrillic" && ru.Char(g) == 'п' && ru.Char(g with { Shift = true }) == 'П' && ru.Char(g with { Caps = true }) == 'П');
            var spelling = new Spelling();
            Log.Write("budnitest: dictionaries here: " + string.Join(", ", spelling.Supported()));
            string? Dict(LayoutFix.Layout l) => spelling.DictionaryFor((int)((long)l.Handle & 0xFFFF));
            bool IsWord(LayoutFix.Layout l, string w) => Dict(l) is { } tag && spelling.IsWord(tag, w);
            if (en != null && Dict(en) != null) Check("dictionary en: hello yes, ghbdtn no", IsWord(en, "hello") && IsWord(en, "Hello") && !IsWord(en, "ghbdtn"));
            if (ru != null && Dict(ru) != null) Check("dictionary ru: привет yes, руддщ no", IsWord(ru, "привет") && IsWord(ru, "ПРИВЕТ") && !IsWord(ru, "руддщ"));
            if (en != null && ru != null && Dict(en) != null && Dict(ru) != null)
            {
                LayoutFix.Layout e = en, r = ru;
                string Fixed(LayoutFix.Layout typed, LayoutFix.Layout other, string text) =>
                    LayoutFix.Decide(KeysFor(typed, text), typed, [other], IsWord)?.Text ?? "(stays)";
                foreach (var (typed, other, text, want) in new[]
                {
                    (e, r, "ghbdtn ", "привет "),
                    (e, r, "ghbdtn? ", "привет, "),
                    (e, r, "rfr ltkf& ", "как дела? "),
                    (e, r, "z yt pyf. ", "я не знаю "),
                    (e, r, "Ghbdtn! ", "Привет! "),
                    (r, e, "руддщ ", "hello "),
                    (r, e, "ы ", "(stays)"),
                    (e, r, "hello ", "(stays)"),
                    (r, e, "привет ", "(stays)"),
                    (e, r, "ok ", "(stays)"),
                })
                {
                    string got = Fixed(typed, other, text);
                    Check($"decide with Windows' dictionaries: «{text.TrimEnd()}» → «{got.TrimEnd()}»", got == want);
                }
            }
            else Log.Write("budnitest: no English and Russian dictionaries both: the decisions are left to the unit tests");
            string status = LayoutFixStatus();
            Log.Write("budnitest: the settings say: " + status);
            Check("the settings tell what it can do here", status.Length > 0);

            SetMode(Mode.Compact);
            await Task.Delay(900);
            ShowFixNote("ghbdtn", "привет");
            await Task.Delay(500);
            Check($"the note: beside the island, clickable ({_keyTitle?.Text} · {_keySub?.Text})", _keyClick != null && _keyLayer?.IsHitTestVisible == true && _keyTitle?.Text.Contains("привет") == true);
            SnapAround(dir, "layout-note", _keyPill!);
            string keepBefore = _settings.LayoutFixKeep;
            KeepAsTyped("ghbdtn");
            Check($"put back: never fixed again ({_settings.LayoutFixKeep})", ListItems(_settings.LayoutFixKeep).Contains("ghbdtn") && _keyClick == null && _keySub?.Text == L.T("больше не исправляю"));
            _settings.LayoutFixKeep = keepBefore;
            HideKeyPill();
            await Task.Delay(1500);

            // ---------------------------------------------------------------- the settings
            OpenTab(TabSettings);
            await Task.Delay(1000);
            foreach (var (find, picture) in new[] { (L.T("Исправлять слова, набранные не в той раскладке"), "settings-layout-fix"), (L.T("Утренняя карточка: погода, что взять с собой и первая встреча"), "settings-day") })
            {
                _settingsFind!.Text = find;
                await Task.Delay(300);
                var rows = _found!.Children.OfType<Button>().ToList();
                Check($"settings: found «{find}» ({rows.Count})", rows.Count > 0);
                rows.FirstOrDefault()?.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                await Task.Delay(800);
                Snap(dir, picture);
            }
            _settingsFind!.Text = "";
            SetMode(Mode.Compact);
            await Task.Delay(900);

            // ---------------------------------------------------------------- the morning and the evening
            ShowMorningCard(DateTime.Now);
            await Task.Delay(800);
            var card = _dayCard!.TestState;
            Check($"morning: the card under the island ({card.Title})", card.Shown && card.Title.StartsWith(L.T("Доброе утро")));
            ShotCard(dir, "card-morning", _dayCard);
            var meeting = new CalendarService.Event(D("Планёрка", "Stand-up"), DateTime.Today.AddDays(1).AddHours(8.5), false, false);
            OfferAlarm(meeting, new TimeSpan(7, 30, 0));
            await Task.Delay(800);
            card = _dayCard.TestState;
            Check($"evening: tomorrow's meeting and the offer ({card.Title})", card.Shown && card.Title.Contains(meeting.Title));
            ShotCard(dir, "card-evening", _dayCard);
            _dayCard.Hide(animate: false);
            await Task.Delay(400);

            // ---------------------------------------------------------------- the sleep timer: a recorder, not the PC
            var did = new List<string>();
            _sleepDo = did.Add;
            _settings.SleepAction = "pause";
            OpenTab(TabTimer);
            await Task.Delay(1000);
            Check("timer tab: the sleep tile, its times", _sleepPresets?.IsVisible == true && _sleepRunning?.IsVisible == false);
            Snap(dir, "timer-sleep-idle");
            FillSleepMenu();
            Check($"menu: the times ({SleepMenu.Items.Count})", SleepMenu.Items.Count >= 8 && SleepMenu.Items[0] is MenuItem { IsEnabled: false });
            StartSleep(TimeSpan.FromMinutes(30));
            await Task.Delay(1300);
            Check($"started: the tile says when ({_sleepLine?.Text})", _sleep.Active && _sleepRunning?.IsVisible == true && _sleepPresets?.IsVisible == false && _sleepLine!.Text.Contains("30"));
            Snap(dir, "timer-sleep-running");
            FillSleepMenu();
            Check($"menu while it runs: when, +10, cancel ({SleepMenu.Items.Count})", SleepMenu.Items.Count == 3);
            SetMode(Mode.Compact);
            await Task.Delay(1500);
            Check($"the pill counts down ({CompactTime.Text})", _liveIds.Contains("sleep") && LiveSlot.Visibility == Visibility.Visible && LiveIcon.Text == ""
                                                                && System.Text.RegularExpressions.Regex.IsMatch(CompactTime.Text, "^(29|30):[0-5][0-9]$"));
            Snap(dir, "pill-sleep");

            _sleep.Start(TimeSpan.FromSeconds(61), DateTime.Now);
            await Task.Delay(2600);
            card = _dayCard.TestState;
            Check($"a minute before: the card ({card.Title})", card.Shown && card.Title == L.T("Через минуту музыка встанет на паузу"));
            ShotCard(dir, "card-sleep-warning", _dayCard);
            MoreSleep();
            await Task.Delay(300);
            Check($"+10 min: the card gone, ten more minutes ({(_sleep.Until - DateTime.Now)?.TotalMinutes:0.0} min)", !_dayCard.TestState.Shown && _sleep.Until > DateTime.Now.AddMinutes(10));
            _sleep.Start(TimeSpan.FromSeconds(1), DateTime.Now);
            await Task.Delay(2600);
            Check($"the time: done once ({string.Join(", ", did)})", did.SequenceEqual(["pause"]) && !_sleep.Active);
            await Task.Delay(500);
            Check("…the countdown gone from the pill", !_liveIds.Contains("sleep"));
            _sleep.Start(TimeSpan.FromMinutes(-10), DateTime.Now);
            await Task.Delay(1600);
            Check($"the PC slept past the time: nothing done on waking ({string.Join(", ", did)})", did.Count == 1 && !_sleep.Active);
            if (_demoMedia != null)
            {
                _demoMedia = _demoMedia with { IsPlaying = true, Position = _demoMedia.Duration - TimeSpan.FromSeconds(4), PositionUpdatedAt = DateTimeOffset.Now };
                UpdateMediaUi();
                _settings.SleepAction = "sleep";
                StartSleepAtTrackEnd();
                Check("till the end of the track: waits for the song", _sleep.Track != null);
                await Task.Delay(5000);
                Check($"…its last second: the PC would sleep now ({string.Join(", ", did)})", did.SequenceEqual(["pause", "sleep"]) && !_sleep.Active);
                _demoMedia = _demoMedia with { Position = TimeSpan.FromSeconds(73), PositionUpdatedAt = DateTimeOffset.Now };
                UpdateMediaUi();
            }
            _sleepDo = null;
            _settings.SleepAction = "pause";

            // ---------------------------------------------------------------- speakers ↔ headphones: made-up outputs; the real ones only listed
            var real = await Task.Run(AudioOutputs.List);
            Log.Write($"budnitest: real outputs, listed only: {real.Count} ({real.Count(o => o.Headphones)} headphones), {real.Count(o => o.IsDefault)} playing");
            Check("real outputs: at most one plays", real.Count(o => o.IsDefault) <= 1);
            _demoToggles["out"] = false;
            OpenTab(TabSystem);
            await Task.Delay(1300);
            var (circle, sub, on) = _toggles["out"];
            Check($"control centre: the output ({sub.Text})", sub.Text == D("Динамики", "Speakers") && ((TextBlock)circle.Child).Text == "");
            circle.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
            await Task.Delay(900);
            Check($"one click: headphones, lit ({sub.Text})", _demoToggles["out"] && sub.Text == D("Наушники", "Headphones") && ((TextBlock)circle.Child).Text == ""
                                                                && circle.Background is SolidColorBrush { Color: var c } && c == on);
            Snap(dir, "control-centre-headphones");
            await SwitchOutput();
            Check($"switched back: speakers, and the note says so ({_keyTitle?.Text})", !_demoToggles["out"] && _keyTitle?.Text == D("Динамики", "Speakers"));
            SetMode(Mode.Compact);
            await Task.Delay(1000);
            _settings.MiddleClickAction = "output";
            Island.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Middle) { RoutedEvent = Mouse.PreviewMouseDownEvent });
            await Task.Delay(800);
            Check($"the middle button: headphones ({_keyTitle?.Text})", _demoToggles["out"] && _keyTitle?.Text == D("Наушники", "Headphones"));
            SnapAround(dir, "output-note", _keyPill!);
            _settings.MiddleClickAction = "none";
            await FillOutputMenu();
            Check($"menu: both, the one playing checked ({OutputMenu.Items.Count})", OutputMenu.Items.Count == 4 && OutputMenu.Items[1] is MenuItem { IsChecked: true } && OutputMenu.Items[0] is MenuItem { IsChecked: false });
            await Task.Delay(1500);
        }
        catch (Exception e)
        {
            fails++;
            Log.Write("budnitest: crashed: " + e);
        }
        _sleepDo = null;
        _sleep.Cancel();
        Log.Write($"budnitest: {(fails == 0 ? "all ok" : fails + " FAILED")}");
        Application.Current.Shutdown();
    }

    /// <summary>The keys that type this text in this layout (no Caps Lock).</summary>
    private static List<LayoutFix.Key> KeysFor(LayoutFix.Layout layout, string text)
    {
        var keys = new List<LayoutFix.Key>();
        foreach (char c in text)
        {
            if (c == ' ') { keys.Add(new LayoutFix.Key(LayoutFix.Space, false, false)); continue; }
            LayoutFix.Key? found = null;
            for (byte scan = 1; scan < 0x60 && found == null; scan++)
                foreach (bool shift in new[] { false, true })
                    if (LayoutFix.Typing(scan) && layout.Char(new LayoutFix.Key(scan, shift, false)) == c) { found = new LayoutFix.Key(scan, shift, false); break; }
            keys.Add(found ?? throw new InvalidOperationException($"no key types '{c}' in {layout.Name}"));
        }
        return keys;
    }

    /// <summary>The island and something beside it (a note), on their own.</summary>
    private void SnapAround(string dir, string name, FrameworkElement beside)
    {
        UpdateLayout();
        const double k = 2;
        var rtb = new RenderTargetBitmap((int)(Root.ActualWidth * k), (int)(Root.ActualHeight * k), 96 * k, 96 * k, PixelFormats.Pbgra32);
        rtb.Render(Root);
        var box = Island.TransformToAncestor(Root).TransformBounds(new Rect(Island.RenderSize));
        box.Union(beside.TransformToAncestor(Root).TransformBounds(new Rect(beside.RenderSize)));
        box.Inflate(16, 12);
        box.Intersect(new Rect(0, 0, Root.ActualWidth, Root.ActualHeight));
        CaptureService.SavePng(new CroppedBitmap(rtb, new Int32Rect((int)(box.X * k), (int)(box.Y * k), (int)(box.Width * k), (int)(box.Height * k))), Path.Combine(dir, name + ".png"));
    }

    /// <summary>A card under the island (its own window), on a grey ground.</summary>
    private static void ShotCard(string dir, string name, Window window)
    {
        if (window.Content is not FrameworkElement card) return;
        card.UpdateLayout();
        double w = card.ActualWidth + 40, h = card.ActualHeight + 40, k = 2;
        var rtb = new RenderTargetBitmap((int)(w * k), (int)(h * k), 96 * k, 96 * k, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x5A, 0x63, 0x70)), null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new VisualBrush(card), null, new Rect(20, 20, card.ActualWidth, card.ActualHeight));
        }
        rtb.Render(dv);
        CaptureService.SavePng(rtb, Path.Combine(dir, name + ".png"));
    }
}
#endif
