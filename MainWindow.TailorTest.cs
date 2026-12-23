#if DEBUG
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland;

public partial class MainWindow
{
    /// <summary>
    /// Test (--run tailortest dir, with --cover): the pill's own line with live values (an empty one takes its
    /// separator with it); outfits saved, put on, put on by a rule and taken off when it ends, read from a file only
    /// as far as they make sense; notices by their rules; the settings search; the gestures that don't touch the PC's
    /// sound or music. Pictures of the island and of the Atelier's pages go to dir.
    /// </summary>
    private async Task RunTailorTestAsync(string dir)
    {
        Settings.ReadOnly = true;
        Directory.CreateDirectory(dir);
        int fails = 0;
        void Check(string what, bool ok) { if (!ok) fails++; Log.Write($"tailortest: {what} -> {(ok ? "ok" : "FAIL")}"); }
        Island.IsHitTestVisible = false;
        _settings.ExpandOnHover = false;
        NoClickOutside = true;
        await Task.Delay(3000);
        try
        {
            // ---------------------------------------------------------------- the pill's own line
            var culture = Loc.Culture;
            var at = new DateTime(2026, 12, 7, 16, 5, 0);
            _settings.PillClock = "custom";
            string Line(string pattern) { SetLook("clock.format", pattern); return OwnClockText(at, culture, "16:05") ?? "(none)"; }
            _unread = 0;
            Check($"line: an empty value goes with the separator before it ({Line("'A' · {unread} · 'B'")})", Line("'A' · {unread} · 'B'") == "A · B");
            Check($"line: …first in the line, with the one after it ({Line("{unread} · HH")})", Line("{unread} · HH") == "16");
            Check($"line: …last, with the one before it ({Line("HH · {unread}")})", Line("HH · {unread}") == "16");
            _unread = 3;
            Check($"line: a value in its place ({Line("'A' · {unread} · 'B'")})", Line("'A' · {unread} · 'B'") == "A · 3 · B");
            _unread = 0;
            Check($"line: one letter is a pattern of its own ({Line("H")})", Line("H") == "16");
            Check($"line: a value alone ({Line("{time}")})", Line("{time}") == "16:05");
            Check($"line: no such value stays as written ({Line("{nope} HH")})", Line("{nope} HH") == "{nope} 16");
            if (_demoMedia != null) Check($"line: the load, as on the System tab ({Line("{cpu} · {gpu} · {ram}")})", Line("{cpu} · {gpu} · {ram}") == "23% · 41% · 54%");
            if (_demoMedia != null) Check($"line: the temperatures ({Line("{cputemp}/{gputemp}")})", Line("{cputemp}/{gputemp}") == "48°/41°");
            Check($"line: a slash is a slash in any language ({Line("dd/MM")}, {Line("'a/b' HH")})", Line("dd/MM") == "07/12" && Line("'a/b' HH") == "a/b 16");
            Check($"line: the weather ({Line("{weather}")}, known {_lastWeather != null})", _lastWeather == null ? Line("{weather}") == "(none)" : Line("{weather}").EndsWith('°'));
            if (_lastMedia is { IsPlaying: true } song) Check($"line: the song ({Line("{song}")})", Line("{song}") == Shorten(song.Title, 24));
            SetLook("clock.format", "HH:mm · {cpu}");
            Check("line: the load is read while the line shows it", PillWants("cpu") && !PillWants("net"));
            _settings.PillClock = "time";
            Check("line: not shown, not read", !PillWants("cpu"));
            _settings.PillClock = "custom";
            SetLook("clock.format", "HH:mm · {weather} · {cpu}");
            EnterAtelier("clock");
            if (_atelierPanel != null) _atelierPanel.Opacity = 0;
            await Task.Delay(900);
            ShotPanel(dir, "panel-clock-values");
            ExitAtelier();
            await Task.Delay(900);
            SetLook("clock.format", "");
            _settings.PillClock = "time";

            // ---------------------------------------------------------------- outfits
            _settings.Outfits.Clear();
            _settings.OutfitBefore = null;
            _settings.Atelier.Clear();
            _settings.Roundness = 100;
            ApplyLook();
            var plain = OutfitNow("plain");
            SetLook("clock.color", "#FF453A");
            _settings.Roundness = 40;
            SaveOutfit(L.T("Игры"));
            var games = _settings.Outfits.Single();
            Check("outfit: saved as it is", games.Roundness == 40 && games.Atelier.GetValueOrDefault("clock.color") == "#FF453A" && _settings.OutfitOn == games.Name);
            WearByHand(plain);
            await Task.Delay(600);
            Check("outfit: another put on", _settings.Roundness == 100 && Look("clock.color") == "");
            WearByHand(games);
            await Task.Delay(600);
            Check("outfit: put on again, the island in it", _settings.Roundness == 40 && Is(CompactTime.Foreground, 0xFF, 0x45, 0x3A));
            Snap(dir, "outfit-games");
            FillOutfitMenu();
            Check($"outfit: in the island's menu ({OutfitMenu.Items.Count})", OutfitMenu.Items.Count == 3 && OutfitMenu.Items[0] is MenuItem { IsChecked: true });

            // by a rule: a program in front, then not
            WearByHand(plain);
            _settings.OutfitOn = "";
            games.Apps = "notepad, Steam.exe";
            _testFrontApps = true;
            _frontApp = "notepad";
            _ruleOutfit = "\u0001";
            CheckOutfitRules();
            Check("rule: on while its program is in front", _settings.Roundness == 40 && _settings.OutfitBefore != null);
            _frontApp = "steam";
            CheckOutfitRules();
            Check("rule: another of its programs, still on", _settings.Roundness == 40);
            _frontApp = "explorer";
            CheckOutfitRules();
            Check("rule: ended, the island as it was", _settings.Roundness == 100 && _settings.OutfitBefore == null && Look("clock.color") == "");
            _frontApp = "notepad";
            CheckOutfitRules();
            WearByHand(plain);
            _frontApp = "explorer";
            CheckOutfitRules();
            Check("rule: chosen by hand meanwhile, its end undoes nothing", _settings.Roundness == 100 && _settings.OutfitOn == "plain");
            games.Apps = "";
            Check("hours: 9-18, 23-7", InHours(9, 9, 18) && !InHours(18, 9, 18) && InHours(23, 23, 7) && InHours(3, 23, 7) && !InHours(7, 23, 7));
            (games.From, games.To) = (5, 5);
            Check("hours: from 5 to 5 is no hours", OutfitByRule(null, 5) == null);
            (games.From, games.To) = (-1, -1);

            // a file: no rules go out, what comes in is checked
            games.Apps = "steam";
            var out1 = OutfitForFile(games);
            Check("file: the rules stay on this PC", out1.Apps == "" && out1.From == -1 && games.Apps == "steam");
            games.Apps = "";
            var back = JsonSerializer.Deserialize<List<IslandOutfit>>(JsonSerializer.Serialize(new List<IslandOutfit> { out1 }))!;
            Check("file: read back whole", back[0].Name == games.Name && back[0].Roundness == 40 && back[0].Atelier.GetValueOrDefault("clock.color") == "#FF453A");
            var odd = new IslandOutfit { Name = "  x  ", Roundness = 500, Scale = 5, Extra = 9000, PillClock = "evil", Character = "nobody", Island = "not a colour", Apps = "x", Atelier = { ["k"] = new string('a', 500) } };
            var clean = CleanOutfit(odd);
            Check("file: odd values made sane", clean is { Name: "x", Roundness: 100, Scale: 80, PillClock: "time", Character: "eyes", Island: "#000000", Apps: "" } && clean.Extra == PillExtraMax && clean.Atelier.Count == 0);
            Check("file: no name, no outfit", CleanOutfit(new IslandOutfit { Name = " " }) == null);

            EnterAtelier("outfits");
            if (_atelierPanel != null) _atelierPanel.Opacity = 0;
            await Task.Delay(900);
            Check("the Atelier: a page of outfits", _atelierPart == "outfits");
            ShotPanel(dir, "panel-outfits");
            ExitAtelier();
            await Task.Delay(900);
            _testFrontApps = false;

            // ---------------------------------------------------------------- notices by their rules
            _settings.NotifyRules = [new NotifyRule { Match = "Telegram", HideText = true, Color = "#FF453A" }, new NotifyRule { Match = "Spam", Mute = true }, new NotifyRule { Match = "Мама", Long = true }];
            _settings.ImportantWords = "срочно, созвон";
            _settings.Sounds = false;          // an important notice chimes: not on the PC of whoever is at it
            _settings.SmartIsland = false;     // the smart island holds notices while someone types: the test can't wait for that
            _settings.NotifyFlash = true;
            Check("rules: by the program, by the sender", RuleFor("Telegram Desktop", "x")?.Color == "#FF453A" && RuleFor("WhatsApp", "Мама")?.Long == true && RuleFor("Discord", "Вася") == null);
            Check("rules: important words, any case", Important("СРОЧНО нужен отчёт") && !Important("просто так"));
            SetMode(Mode.Compact);
            await Task.Delay(600);
            _unread = 0;
            ShowNotice(new NotificationMirror.Message("Telegram Desktop", "Мама", "Купи хлеба", null));
            await Task.Delay(500);
            Check($"rules: Telegram without its text (\"{ToastTitle.Text}\": \"{ToastText.Text}\")", ToastTitle.Text == "Telegram Desktop" && ToastText.Text == L.T("Новое сообщение"));
            Check("rules: …the edge in the rule's red", Motion.Reduced || FlashRim.Stroke is SolidColorBrush { Color: var red } && red == Color.FromRgb(0xFF, 0x45, 0x3A));
            Snap(dir, "notice-no-text");
            ShowNotice(new NotificationMirror.Message("Spam Center", "Акция", "Купите", null));
            await Task.Delay(300);
            Check($"rules: a muted one not shown, not counted ({_unread})", _unread == 1 && ToastTitle.Text == "Telegram Desktop");
            ShowNotice(new NotificationMirror.Message("Slack", "Босс", "Срочно нужен отчёт", null));
            await Task.Delay(300);
            Check($"rules: an important one shown ({ToastTitle.Text})", _unread == 2 && ToastTitle.Text == "Босс");
            _unread = 0;
            await Task.Delay(1500);

            // ---------------------------------------------------------------- the settings search
            OpenTab(TabSettings);
            await Task.Delay(1000);
            _settingsFind!.Text = "вспыш";
            await Task.Delay(300);
            var rows = _found!.Children.OfType<Button>().ToList();
            Check($"search: found ({rows.Count})", rows.Count > 0 && _foundScroll!.Visibility == Visibility.Visible && SettingsScroll.Visibility != Visibility.Visible);
            Snap(dir, "search");
            rows.FirstOrDefault()?.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await Task.Delay(700);
            Check("search: its page open, the search cleared", _settingsFind.Text == "" && SettingsScroll.Visibility == Visibility.Visible && SoundHost.IsVisible);
            Snap(dir, "search-opened");
            _settingsFind.Text = L.T("Колёсико");
            await Task.Delay(200);
            Check("search: the gestures", _found.Children.OfType<Button>().Any());
            _found.Children.OfType<Button>().FirstOrDefault()?.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await Task.Delay(700);
            Snap(dir, "settings-gestures");
            _settingsFind.Text = L.T("Важные слова");
            await Task.Delay(200);
            _found.Children.OfType<Button>().FirstOrDefault()?.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await Task.Delay(700);
            Snap(dir, "settings-rules");
            _settingsFind.Text = "zzzqqq";
            await Task.Delay(200);
            Check("search: nothing found, and it says so", !_found.Children.OfType<Button>().Any() && _found.Children.OfType<TextBlock>().Any());
            _settingsFind.Text = "";
            OpenTab(TabHome);
            await Task.Delay(500);

            // ---------------------------------------------------------------- gestures (only those that leave the PC's sound and music alone)
            SetMode(Mode.Compact);
            await Task.Delay(800);
            _settings.MiddleClickAction = "pin";
            Island.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Middle) { RoutedEvent = Mouse.PreviewMouseDownEvent });
            await Task.Delay(700);
            Check($"middle click: pinned open ({_mode})", _userPinned && _mode == Mode.Expanded);
            SetPinned(false);
            SetMode(Mode.Compact);
            await Task.Delay(900);
            _settings.DoubleClickAction = "pin";
            PillClicked();
            Check("a double click chosen: a single one waits", _mode == Mode.Compact && _singleClick.IsEnabled);
            await Task.Delay(600);
            Check($"…then opens ({_mode})", _mode == Mode.Expanded && !_userPinned);
            SetMode(Mode.Compact);
            await Task.Delay(900);
            _settings.DoubleClickAction = "none";
            PillClicked();
            Check($"no double click: it opens at once ({_mode})", _mode == Mode.Expanded);
            SetMode(Mode.Compact);
            await Task.Delay(600);
        }
        catch (Exception e)
        {
            fails++;
            Log.Write("tailortest: crashed: " + e);
        }
        Log.Write($"tailortest: {(fails == 0 ? "all ok" : fails + " FAILED")}");
        Application.Current.Shutdown();

        static bool Is(Brush? b, byte r, byte g, byte bl) => b is SolidColorBrush s && s.Color == Color.FromRgb(r, g, bl);
    }
}
#endif
