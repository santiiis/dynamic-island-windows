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
    /// Test (--run ateliertest dir, with --cover): the Atelier opened at the clock, looks set through the panel's own
    /// controls and seen on the island (also after the clock's ticks), part after part; a click on each part picks it
    /// and presses nothing; the panel beside the island and clear of it, folded or open; Ctrl+Z step by step back to
    /// where it started; a part's reset (undone too); and out. Pictures of the island and of the panel go to dir; the
    /// panel itself stays invisible on the screen.
    /// </summary>
    private async Task RunAtelierTestAsync(string dir)
    {
        Settings.ReadOnly = true;
        Directory.CreateDirectory(dir);
        int fails = 0;
        void Check(string what, bool ok) { if (!ok) fails++; Log.Write($"ateliertest: {what} -> {(ok ? "ok" : "FAIL")}"); }
        Island.IsHitTestVisible = false;
        _settings.ExpandOnHover = false;
        NoClickOutside = true;
        await Task.Delay(3000);
        try
        {
            _settings.Atelier.Clear();
            _settings.Roundness = 100; _settings.IslandScale = 100; _settings.PillExtra = 0; _settings.TabIcons = "hover"; _settings.PillRight = "weather";
            ApplyIslandScale();
            ApplyLook();
            var start = AtelierNow();

            T Find<T>(Func<T, bool> pick) where T : DependencyObject =>
                FindAll<T>((DependencyObject)_atelierPanel!.Content).FirstOrDefault(pick) ?? throw new InvalidOperationException("not in the panel: " + typeof(T).Name);
            Views.Scrubber Slider(string label) => Find<Views.Scrubber>(s => s.Label == label);
            RadioButton Chip(string text) => Find<RadioButton>(r => r.Content is string s && s == text || r.Content is TextBlock t && t.Text == text);
            Border Dot(string value) => Find<Border>(b => b.Tag is string s && s == value && b.Width == 24);
            void Click(UIElement e) => e.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
            void Quiet() { if (_atelierPanel != null) _atelierPanel.Opacity = 0; }   // drawn into the pictures, never shown on the screen
            static bool Is(Brush? b, byte r, byte g, byte bl) => b is SolidColorBrush s && s.Color == Color.FromRgb(r, g, bl);
            // an animated colour ends a float's rounding off its goal
            static bool Near(Color? a, Color b) => a is Color c && Math.Abs(c.R - b.R) <= 1 && Math.Abs(c.G - b.G) <= 1 && Math.Abs(c.B - b.B) <= 1;
            const string LongName = "A very long name of a song that goes on and on, far past the end of its place";

            // in, at the clock: the island stays folded
            EnterAtelier("clock");
            Quiet();
            await Task.Delay(800);
            Check("in the Atelier: the panel is up", _atelier && _atelierPanel is { IsVisible: true });
            Check("the island stays folded for the clock", _mode == Mode.Compact);
            Beside("folded");

            Chip("Georgia").IsChecked = true;
            Slider(L.T("Размер")).Value = 16;
            Chip(L.T("Жирный")).IsChecked = true;
            Click(Dot("#FF453A"));
            await Task.Delay(800);   // the clock is painted again on every tick
            Check($"the clock: Georgia ({CompactTime.FontFamily.Source})", CompactTime.FontFamily.Source.StartsWith("Georgia", StringComparison.Ordinal));
            Check($"the clock: size 16 ({CompactTime.FontSize})", Math.Abs(CompactTime.FontSize - 16) < 0.01);
            Check("the clock: bold", CompactTime.FontWeight == FontWeights.Bold);
            Check("the clock: red, after the ticks too", Is(CompactTime.Foreground, 0xFF, 0x45, 0x3A));
            Check("the open island's clock alike", ExpandedTime.FontFamily.Source.StartsWith("Georgia", StringComparison.Ordinal) && Is(ExpandedTime.Foreground, 0xFF, 0x45, 0x3A));
            Check($"four steps to go back ({_atelierUndo.Count})", _atelierUndo.Count == 4);
            Snap(dir, "atelier-clock");
            ShotPanel(dir, "panel-clock");

            // the clock's own pattern; its colon blinking; the digits that change rolling in
            Chip(L.T("Свой формат")).IsChecked = true;
            await Task.Delay(300);
            Find<TextBox>(t => t.MaxLength == 80).Text = "'T'HH:mm";
            await Task.Delay(600);
            Check($"the clock: its own pattern ({CompactTime.Text})", System.Text.RegularExpressions.Regex.IsMatch(CompactTime.Text, @"^T\d\d:\d\d$"));
            bool calm = _upright || Lite || Motion.Reduced;
            var blink = Find<CheckBox>(c => c.Content is string s && s == L.T("Двоеточие мигает"));
            blink.IsChecked = true;
            blink.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            bool hidden = false, shown = false;
            for (int i = 0; i < 14; i++)
            {
                await Task.Delay(100);
                string text = CompactTime.Text;
                bool off = CompactTime.TextEffects?.Any(fx => fx.Foreground == Brushes.Transparent && fx.PositionStart < text.Length && text[fx.PositionStart] == ':') == true;
                hidden |= off;
                shown |= !off;
            }
            Check($"the clock: the colon blinks (hidden {hidden}, shown {shown}, calm {calm})", calm ? !hidden : hidden && shown);
            var roll = Find<CheckBox>(c => c.Content is string s && s == L.T("Цифры перелистываются"));
            roll.IsChecked = true;
            roll.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            _pillClock = "T10:59";
            SetPillClock("T11:00");
            int rolling = Rolling(CompactTime).Length;
            Check($"the clock: the three digits that changed roll in ({rolling}, calm {calm})", calm ? rolling == 0 : rolling == 3 && _drums[CompactTime].Layer.Children.Count == 6);
            await Task.Delay(1500);
            Check("…and settle, their layer gone", Rolling(CompactTime).Length == 0 && CompactTime.TextEffects?.Any(fx => fx.Foreground == Brushes.Transparent && CompactTime.Text[fx.PositionStart] != ':') != true
                  && (!_drums.TryGetValue(CompactTime, out var drum) || drum.Layer.Children.Count == 0));
            Snap(dir, "atelier-clock-own");
            ShotPanel(dir, "panel-clock-own");

            // the cover: a record, bigger, turning while the music plays
            Chip(L.T("Обложка")).IsChecked = true;
            await Task.Delay(500);
            Chip(L.T("Пластинка")).IsChecked = true;
            Slider(L.T("Размер")).Value = 26;
            var spin = Find<CheckBox>(c => c.Content is string s && s == L.T("Крутится, пока играет музыка"));
            spin.IsChecked = true;
            spin.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await Task.Delay(700);
            Check("the cover: a record 26 across", MiniArt.Width == 26 && Math.Abs(MiniArt.CornerRadius.TopLeft - 13) < 0.01 && MiniArt.Child is Grid);
            bool turns = _lastMedia?.IsPlaying == true && !Lite && !Motion.Reduced;
            Check($"the cover turns only while the music plays (playing {_lastMedia?.IsPlaying}, turning {_coverTurn?.HasAnimatedProperties})", (_coverTurn?.HasAnimatedProperties == true) == turns);
            var fromCover = Find<CheckBox>(c => c.Content is string s && s == L.T("Акцент — из цвета обложки"));
            fromCover.IsChecked = true;
            fromCover.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await Task.Delay(1400);
            bool follows = _lastMedia?.IsPlaying == true && _albumColor != null;
            var accentNow = (TryFindResource("Accent") as SolidColorBrush)?.Color;
            Check($"the accent takes the cover's colour while it plays ({accentNow}, cover {_albumColor}, playing {_lastMedia?.IsPlaying})",
                  Near(accentNow, follows ? AccentFrom(_albumColor!.Value) : _accentOfTheme));
            Snap(dir, "atelier-cover");
            ShotPanel(dir, "panel-cover");

            // the pill: an accent outline, squarer corners
            Chip(L.T("Пилюля")).IsChecked = true;
            await Task.Delay(500);
            Slider(L.T("Обводка")).Value = 2;
            Click(Dot("accent"));
            Slider(L.T("Скругление углов")).Value = 40;
            await Task.Delay(800);
            Check("the pill: a 2 px outline in the accent", IslandShape.StrokeThickness == 2 && ReferenceEquals(IslandShape.Stroke, TryFindResource("Accent")));
            Check("the pill: corners 40%", _settings.Roundness == 40);
            Snap(dir, "atelier-pill");
            ShotPanel(dir, "panel-pill");

            // the character, bigger
            Chip(L.T("Персонаж")).IsChecked = true;
            await Task.Delay(500);
            Slider(L.T("Размер")).Value = 140;
            await Task.Delay(500);
            Check("the character: 140%", Eyes.LayoutTransform is ScaleTransform { ScaleX: var sx } && Math.Abs(sx - 1.4) < 0.01);
            Snap(dir, "atelier-character");
            ShotPanel(dir, "panel-character");

            // the right side: nothing there
            Chip(L.T("Справа")).IsChecked = true;
            await Task.Delay(400);
            Chip(L.T("Ничего")).IsChecked = true;
            await Task.Delay(400);
            Check("the right side: nothing", _settings.PillRight == "none" && CompactWeather.Visibility != Visibility.Visible);

            // the tabs: the island opens (not on the chat), the icons come out; the Music tab gets another icon, in pink
            Chip(L.T("Вкладки")).IsChecked = true;
            await Task.Delay(1000);
            Check("the tabs: the island opens, not on the chat", _mode == Mode.Expanded && TabChat.IsChecked != true);
            Check("the tabs: their icons are out", _iconsShown);
            Beside("open");
            Find<RadioButton>(r => r.GroupName == "atelier.tab" && r.Content is StackPanel sp && sp.Children.OfType<TextBlock>().Any(t => t.Text == (string)TabMusic.Content)).IsChecked = true;
            await Task.Delay(300);
            Find<RadioButton>(r => r.GroupName == "atelier.glyph" && r.Content is TextBlock { Text: "" }).IsChecked = true;
            Click(Dot("#FF375F"));
            await Task.Delay(600);
            Check("the Music tab: its new icon", TabMusic.Tag as string == "");
            Check("the Music tab: in pink", TabMusic.Template?.FindName("Icon", TabMusic) is TextBlock icon && Is(icon.Foreground, 0xFF, 0x37, 0x5F));
            string musicName = _tabNames.GetValueOrDefault("TabMusic", "");
            Find<TextBox>(t => t.MaxLength == 18).Text = "Песни";
            await Task.Delay(300);
            Check($"the Music tab: renamed ({TabMusic.Content})", TabMusic.Content as string == "Песни");
            Snap(dir, "atelier-tabs");
            ShotPanel(dir, "panel-tabs");

            // the tiles: squarer, a stronger border
            Chip(L.T("Плитки")).IsChecked = true;
            await Task.Delay(700);
            Slider(L.T("Скругление")).Value = 8;
            Slider(L.T("Рамка")).Value = 2;
            await Task.Delay(600);
            var tile = FindAll<Border>(HomePage).FirstOrDefault(b => IsTile(b.Style) && b.IsVisible);
            Check($"the tiles: corners 8, border 2 ({tile?.CornerRadius.TopLeft}, {tile?.BorderThickness.Left})", tile != null && tile.CornerRadius.TopLeft == 8 && tile.BorderThickness.Left == 2);
            // Home's wide buttons: a little less round than the tiles, as they always were
            var wide = FindAll<Border>(HomePage).FirstOrDefault(b => b.TemplatedParent is Button { Style: var st } && st == TryFindResource("WideAction") && b.BorderThickness.Left > 0);
            Check($"Home's wide buttons alike ({wide?.CornerRadius.TopLeft}, {wide?.BorderThickness.Left})", wide != null && wide.CornerRadius.TopLeft == 6 && wide.BorderThickness.Left == 2);
            Snap(dir, "atelier-tiles");
            ShotPanel(dir, "panel-tiles");

            // a song's name too long for its place drifts instead of ending in "…"
            // (a real player's tick on this PC puts the demo song's name back: then it is set again)
            for (int i = 0; i < 6 && !(HomeTrack.Text == LongName && HomeTrackLine.Overflow > 20 && HomeTrackLine.Drifting == !Motion.Reduced); i++)
            {
                if (HomeTrack.Text != LongName) HomeTrack.Text = LongName;
                await Task.Delay(250);
            }
            Check($"Home: a long song name drifts (over by {HomeTrackLine.Overflow:0}, drifting {HomeTrackLine.Drifting})", HomeTrackLine.Overflow > 20 && HomeTrackLine.Drifting == !Motion.Reduced);
            Snap(dir, "marquee-home");
            TabMusic.IsChecked = true;
            for (int i = 0; i < 60 && TrackTitle.TestScroll <= 5; i++)
            {
                if (TrackTitle.Text != LongName) TrackTitle.Text = LongName;
                await Task.Delay(100);
            }
            Check($"Music: the long name loops after a rest (shown {TrackTitle.IsVisible}, moved {TrackTitle.TestScroll:0})", Motion.Reduced ? TrackTitle.TestScroll == 0 : TrackTitle.TestScroll > 5);
            Snap(dir, "marquee-music");
            UpdateMediaUi();
            TabHome.IsChecked = true;
            await Task.Delay(500);

            // what a click picks
            Check("picks: the clock", AtelierPartAt(CompactTime, out _) == "clock");
            Check("picks: the cover", AtelierPartAt(MiniArt, out _) == "cover");
            Check("picks: the character", AtelierPartAt(Character, out _) == "character");
            Check("picks: the right side", AtelierPartAt(CompactTemp, out _) == "right");
            Check("picks: a tab, that one", AtelierPartAt(TabMusic, out var tb) == "tabs" && tb == TabMusic);
            Check("picks: a tile", tile?.Child != null && AtelierPartAt(tile.Child, out _) == "tiles");
            Check("picks: the pill elsewhere on it", AtelierPartAt(LiveSlot, out _) == "pill");
            // the real path: the press tunnels down from the island's root (which re-raises it as the left button's), picks there, goes no further
            var down = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent };
            TabWeather.RaiseEvent(down);
            await Task.Delay(300);
            Check("a press on the Weather tab picks it, and is taken", _atelierPart == "tabs" && _atelierTab == "TabWeather" && down.Handled);

            // Ctrl+Z, step by step, back to where it started
            int steps = 0;
            while (_atelierUndo.Count > 0 && steps < 100) { UndoAtelier(); steps++; }
            await Task.Delay(700);
            var back = AtelierNow();
            Check($"Ctrl+Z all the way ({steps} steps): the settings as they were", back.Looks.Count == 0 && back.Roundness == start.Roundness && back.PillRight == start.PillRight
                  && back.TabIcons == start.TabIcons && back.Scale == start.Scale && back.Extra == start.Extra);
            Check("…and the island as it was", CompactTime.FontWeight == FontWeights.SemiBold && IslandShape.StrokeThickness == 1 && TabMusic.Tag as string == ""
                  && MiniArt.Width == 22 && MiniArt.Child == null && Eyes.LayoutTransform is not ScaleTransform && Is(CompactTime.Foreground, 0xFF, 0xFF, 0xFF));
            Check("…and the undo button greyed", !_atelierUndo.Any());
            Check($"…the tab's own name back ({TabMusic.Content})", TabMusic.Content as string == musicName);
            await Task.Delay(1200);
            Check("…and the accent the theme's again", Near((TryFindResource("Accent") as SolidColorBrush)?.Color, _accentOfTheme));

            // a part's reset, and the reset undone
            Chip(L.T("Часы")).IsChecked = true;
            await Task.Delay(400);
            Slider(L.T("Размер")).Value = 18;
            await Task.Delay(300);
            ResetAtelierPart();
            await Task.Delay(300);
            Check("reset: the clock as it came (13)", Math.Abs(CompactTime.FontSize - 13) < 0.01 && !_settings.Atelier.Keys.Any(k => k.StartsWith("clock.", StringComparison.Ordinal)));
            UndoAtelier();
            await Task.Delay(300);
            Check("…the reset undone (18 again)", Math.Abs(CompactTime.FontSize - 18) < 0.01);
            UndoAtelier();

            // out
            ExitAtelier();
            await Task.Delay(900);
            Check("out: the panel closed, the island folded and free", !_atelier && _atelierPanel == null && _mode == Mode.Compact && !_pinnedOpen);
            Check("out: the marks gone", _atelierLayer?.Visibility != Visibility.Visible);

            // pinned open: what folds it meanwhile doesn't keep it folded, nor does the cursor leaving; unpinned, it folds
            SetPinned(true);
            Expand();
            await Task.Delay(700);
            SetMode(Mode.Compact);
            await Task.Delay(900);
            Check($"pinned: it opens again by itself ({_mode})", _mode == Mode.Expanded && PinButton.Content as string == "\uE842");
            TryCollapse();
            Check("pinned: the cursor leaving doesn't fold it", _mode == Mode.Expanded);
            Snap(dir, "pinned");
            SetPinned(false);
            SetMode(Mode.Compact);
            await Task.Delay(900);
            Check($"unpinned: it stays folded ({_mode})", _mode == Mode.Compact && PinButton.Content as string == "\uE718");

            // a message lights the edge in its app's colour
            var accentColor = (TryFindResource("Accent") as SolidColorBrush)?.Color;
            Check("app colours: Telegram, Discord, Teams by name, the rest the accent",
                  AppColor("Telegram Desktop", null) == Color.FromRgb(0x2A, 0xAB, 0xEE) && AppColor("Discord", null) == Color.FromRgb(0x58, 0x65, 0xF2)
                  && AppColor("Microsoft Teams", null) == Color.FromRgb(0x62, 0x64, 0xA7) && AppColor("Notepad", null) == accentColor);
            FlashEdge(AppColor("Discord", null));
            await Task.Delay(450);
            Check($"the edge lights up in Discord's colour (opacity {FlashRim.Opacity:0.00}, shape {FlashRim.Data != null})",
                  Motion.Reduced || FlashRim.Data != null && FlashRim.Stroke is SolidColorBrush { Color: var fc } && fc == Color.FromRgb(0x58, 0x65, 0xF2) && FlashRim.Opacity > 0.5);
            Snap(dir, "flash-discord");
            await Task.Delay(1500);
            Check($"…and fades ({FlashRim.Opacity:0.00})", FlashRim.Opacity < 0.05);

            // Alt held over the island: the part under the cursor dashed, and what a click does under it
            // (the demo song's words take the clock's place on the folded pill: then the pill itself)
            EnsureAtelierLayer();
            _atelierLayer!.Visibility = Visibility.Visible;
            GrowWindow();
            await Task.Delay(300);
            var (peekAt, peekPart) = CompactTime.IsVisible ? ((FrameworkElement)CompactTime, "clock") : (Island, "pill");
            DrawPeek(peekAt, peekPart);
            var said = ((TextBlock)_atelierLabel!.Child).Text;
            Check($"Alt over the {peekPart}: \"{said}\"", said == L.F("Клик — настроить: {0}", PartName(peekPart)) && _atelierHoverMark!.Visibility == Visibility.Visible && _atelierLabel.Visibility == Visibility.Visible);
            Snap(dir, "peek-" + peekPart);
            EndPeek();
            Check("Alt let go: the marks gone", _atelierLayer.Visibility != Visibility.Visible);
            Check("night: 23:00 to 7:00", NightAt(23) && NightAt(3) && NightAt(6) && !NightAt(7) && !NightAt(12) && !NightAt(22));
        }
        catch (Exception e)
        {
            fails++;
            Log.Write("ateliertest: crashed: " + e);
        }
        Log.Write($"ateliertest: {(fails == 0 ? "all ok" : fails + " FAILED")}");
        Application.Current.Shutdown();

        void Beside(string when)
        {
            var card = (FrameworkElement)_atelierPanel!.Content;
            var tl = card.PointToScreen(new Point(0, 0));
            var br = card.PointToScreen(new Point(card.ActualWidth, card.ActualHeight));
            var itl = Island.PointToScreen(new Point(0, 0));
            var ibr = Island.PointToScreen(new Point(Island.ActualWidth, Island.ActualHeight));
            // the island's widest: as it is, or open on Home
            double cx = (itl.X + ibr.X) / 2, half = Math.Max((ibr.X - itl.X) / 2, (HomePage.Width + 28) * UiScale / 2 * Dpi);
            bool clear = br.X <= cx - half + 1 || tl.X >= cx + half - 1 || br.Y <= itl.Y + 1 || tl.Y >= ibr.Y - 1;
            Check($"{when}: the panel beside the island, clear of it (panel {tl.X:0},{tl.Y:0}..{br.X:0},{br.Y:0}; island {itl.X:0},{itl.Y:0}..{ibr.X:0},{ibr.Y:0}, open half {half:0})", clear);
        }
    }

    /// <summary>The Atelier's panel drawn by itself on a plain grey (it is invisible on the screen during the test).</summary>
    private void ShotPanel(string dir, string name)
    {
        var card = (FrameworkElement)_atelierPanel!.Content;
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
