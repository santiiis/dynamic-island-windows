#if DEBUG
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using DynamicIsland.Services;
using DynamicIsland.Views;

namespace DynamicIsland;

public partial class MainWindow
{
    /// <summary>
    /// Test (--run widgetshapes dir, with --cover): every widget in each of the six shapes, drawn by itself on a
    /// made-up wallpaper (sheets per shape); a widget resized in its window (the spring, the content swapped, nothing
    /// left behind), by its corner (live, then let go), the folder (things added, too many for its shape), and the
    /// look (corners, glowing edge, font, text size, a picture).
    /// </summary>
    private async Task RunWidgetShapesTestAsync(string dir)
    {
        Settings.ReadOnly = true;
        Directory.CreateDirectory(dir);
        int fails = 0;
        void Check(string what, bool ok) { if (!ok) fails++; Log.Write($"widgetshapes: {what} -> {(ok ? "ok" : "FAIL")}"); }
        await Task.Delay(2500);
        _settings.WidgetTheme = "liquid"; _settings.WidgetThemeOf.Clear(); _settings.WidgetSizeOf.Clear();
        _settings.WidgetPictureOf.Clear(); _settings.WidgetRadiusOf.Clear(); _settings.WidgetTextOf.Clear(); _settings.WidgetFontOf.Clear(); _settings.WidgetEdgeOf.Clear();
        _settings.FolderApps.Clear();
        foreach (var p in new[] { @"C:\Windows\System32\notepad.exe", @"C:\Windows\explorer.exe", @"C:\Windows\System32\calc.exe", @"C:\Windows\System32\mspaint.exe",
                                  @"C:\Windows\System32\cmd.exe", @"C:\Windows\regedit.exe", @"C:\Windows\System32\taskmgr.exe", @"C:\Windows" })
            if (File.Exists(p) || Directory.Exists(p)) _settings.FolderApps.Add(p);

        // the made-up wallpaper, blurred where the glass is
        var wall = new Grid { Width = 1200, Height = 900 };
        wall.Children.Add(new System.Windows.Shapes.Rectangle { Fill = new LinearGradientBrush(Color.FromRgb(0x1B, 0x26, 0x5C), Color.FromRgb(0x6A, 0x1B, 0x5C), 35) });
        foreach (var (x, y, d, c) in new[] { (220.0, 160.0, 520.0, Color.FromRgb(0xFF, 0x7A, 0x45)), (820, 520, 600, Color.FromRgb(0x2E, 0xC4, 0xD8)), (380, 700, 420, Color.FromRgb(0xF2, 0x4B, 0x9B)), (980, 120, 360, Color.FromRgb(0xFF, 0xD2, 0x4A)) })
            wall.Children.Add(new System.Windows.Shapes.Ellipse { Width = d, Height = d, Fill = new RadialGradientBrush(c, Color.FromArgb(0, c.R, c.G, c.B)), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(x - d / 2, y - d / 2, 0, 0) });
        wall.Measure(new Size(1200, 900)); wall.Arrange(new Rect(0, 0, 1200, 900));
        var wallBmp = new RenderTargetBitmap(1200, 900, 96, 96, PixelFormats.Pbgra32); wallBmp.Render(wall); wallBmp.Freeze();

        // ---- every widget in every shape. Nothing of the user's own in the pictures: no clipboard, no reminders, demo
        // to-dos and weather; notes and the process list are left out, and the calendars too if events remain
        _clips.Clear(); _settings.Reminders.Clear(); _settings.WidgetTodos = [.. DemoTodos];
        _weatherFrozen = true; _lastWeather = DemoWeather(DateTime.Now, DateTime.Now);
        var skip = new HashSet<string> { "notes", "top" };
        if (_calendar.Upcoming(31).Count > 0) { skip.Add("calendar"); skip.Add("month"); skip.Add("reminders"); }
        Log.Write("widgetshapes: left out of the pictures: " + string.Join(", ", skip));
        var kinds = WidgetKinds.Where(k => !skip.Contains(k.Id)).ToList();
        foreach (var shape in Shapes)
        {
            var (cw, ch) = SizeOf(shape);
            int cols = shape switch { WidgetSize.Small or WidgetSize.Tall => 9, WidgetSize.Wide => 4, _ => 6 };
            int rows = (kinds.Count + cols - 1) / cols;
            double gap = 18, label = 18;
            var sheet = new Canvas { Width = cols * (cw + gap) + gap, Height = rows * (ch + gap + label) + gap, Background = Brushes.Black };
            var tiled = new ImageBrush(wallBmp) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 1200, 900), ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.None };
            sheet.Children.Add(new System.Windows.Shapes.Rectangle { Width = sheet.Width, Height = sheet.Height, Fill = tiled });
            int broke = 0;
            for (int i = 0; i < kinds.Count; i++)
            {
                var k = kinds[i];
                double x = gap + i % cols * (cw + gap), y = gap + i / cols * (ch + gap + label);
                var card = new WidgetCard(cw, ch);
                card.Apply(WidgetThemeOf(k.Id), GlassKind.Live, GlassOf(k.Id));
                var (view, content, wash, build) = ShapedView(k.Id, shape);
                card.Body.Children.Add(view);
                _buildSize = LayoutOf(build); _buildShape = build; _buildAccent = AccentOf(k.Id);
                try { var u = BuildWidget(k.Id, content, wash); u(); }
                catch (Exception e) { broke++; Log.Write($"widgetshapes: {k.Id} {SizeLabel(shape)}: {e.GetType().Name}: {e.Message}"); }
                finally { _buildAccent = null; }
                // the glass: the wallpaper under it, blurred
                var under = new System.Windows.Shapes.Rectangle { Width = cw, Height = ch, RadiusX = WidgetCard.Radius, RadiusY = WidgetCard.Radius, Fill = tiled, Effect = new BlurEffect { Radius = 30 } };
                Canvas.SetLeft(under, x); Canvas.SetTop(under, y); sheet.Children.Add(under);
                Canvas.SetLeft(card.Card, x); Canvas.SetTop(card.Card, y); sheet.Children.Add(card.Card);
                var name = new TextBlock { Text = k.Id + " " + SizeLabel(shape), Foreground = Brushes.White, FontSize = 11, Opacity = 0.8 };
                Canvas.SetLeft(name, x + 4); Canvas.SetTop(name, y + ch + 2); sheet.Children.Add(name);
            }
            sheet.Measure(new Size(sheet.Width, sheet.Height)); sheet.Arrange(new Rect(0, 0, sheet.Width, sheet.Height)); sheet.UpdateLayout();
            await Task.Delay(300);
            sheet.UpdateLayout();
            var rtb = new RenderTargetBitmap((int)sheet.Width, (int)sheet.Height, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(sheet);
            CaptureService.SavePng(rtb, Path.Combine(dir, $"shape-{Letter(shape)}-{SizeLabel(shape).Replace('×', 'x')}.png"));
            Check($"every widget builds as {SizeLabel(shape)} ({kinds.Count - broke} of {kinds.Count})", broke == 0);
        }

        // ---- a widget resized in its window
        AddWidget("folder", pop: false);
        await Task.Delay(1500);
        if (!_widgets.TryGetValue("folder", out var fw)) { Check("the folder widget is on the desktop", false); Application.Current.Shutdown(); return; }
        Check($"the folder shows what is in it ({_settings.FolderApps.Count} things)", FindAll<Image>(fw.Host).Count() >= 3);
        foreach (var shape in new[] { WidgetSize.Medium, WidgetSize.Wide, WidgetSize.Tall, WidgetSize.Grand, WidgetSize.Large, WidgetSize.Small })
        {
            var hwnd = fw.Handle;
            ResizeWidget("folder", shape);
            await Task.Delay(140);
            bool swapping = fw.Host.Children.Count == 2 || fw.Spring.Running;
            await Task.Delay(1100);
            var (cw, ch) = SizeOf(shape);
            Check($"resized to {SizeLabel(shape)}: the same window ({fw.Handle == hwnd}), it moved on a spring ({swapping}), card {fw.CardW:0}x{fw.CardH:0} (want {cw:0}x{ch:0}), one view left ({fw.Host.Children.Count})",
                  fw.Handle == hwnd && swapping && Math.Abs(fw.CardW - cw) < 1.5 && Math.Abs(fw.CardH - ch) < 1.5 && fw.Host.Children.Count == 1);
        }
        int shownSmall = FindAll<Image>(fw.Host).Count();
        Check($"small: 2×2, the rest behind +N ({shownSmall} icons, {FindAll<TextBlock>(fw.Host).Any(t => t.Text.StartsWith('+'))})", shownSmall == 3 && FindAll<TextBlock>(fw.Host).Any(t => t.Text.StartsWith('+')));

        // ---- by its corner: live, then let go
        var x0 = fw.CardX; var y0 = fw.CardY;
        ResizingWidget(fw, new Point(x0 + 500, y0 + 330));
        await Task.Delay(500);
        Check($"dragging the corner to 3×2: it takes the shape while held ({SizeFor(WidgetKinds.First(k => k.Id == "folder"))}), stretched a little ({fw.CardW:0}x{fw.CardH:0})", SizeFor(WidgetKinds.First(k => k.Id == "folder")) == WidgetSize.Wide);
        ResizingWidget(fw, new Point(x0 + 150, y0 + 330));
        await Task.Delay(500);
        Check($"on to 1×2 while still held ({SizeFor(WidgetKinds.First(k => k.Id == "folder"))})", SizeFor(WidgetKinds.First(k => k.Id == "folder")) == WidgetSize.Tall);
        ResizedWidget(fw);
        await Task.Delay(1200);
        var (tw, th) = SizeOf(WidgetSize.Tall);
        Check($"let go: lands exactly 1×2 ({fw.CardW:0}x{fw.CardH:0}), one view", Math.Abs(fw.CardW - tw) < 1.5 && Math.Abs(fw.CardH - th) < 1.5 && fw.Host.Children.Count == 1);
        ResizeWidget("folder", WidgetSize.Large); await Task.Delay(1200);

        // ---- the look
        var pic = Path.Combine(dir, "test-picture.png");
        var pv = new System.Windows.Shapes.Rectangle { Width = 600, Height = 600, Fill = new LinearGradientBrush(Color.FromRgb(0x10, 0x6E, 0x5A), Color.FromRgb(0xE8, 0xA8, 0x38), 45) };
        pv.Measure(new Size(600, 600)); pv.Arrange(new Rect(0, 0, 600, 600));
        var pb = new RenderTargetBitmap(600, 600, 96, 96, PixelFormats.Pbgra32); pb.Render(pv); CaptureService.SavePng(pb, pic);
        _settings.WidgetRadiusOf["folder"] = 12; _settings.WidgetEdgeOf["folder"] = "0A84FF"; _settings.WidgetFontOf["folder"] = "serif"; _settings.WidgetTextOf["folder"] = 1.15;
        ApplyWidgetFrame("folder", fw); SwapContent(fw, "folder", WidgetSize.Large);
        await Task.Delay(900);
        Check($"corners 12 ({fw.Card.CornerRadius})", Math.Abs(fw.Card.CornerRadius - 12) < 0.1);
        var serif = FindAll<TextBlock>(fw.Host).Where(t => !IsIconFont(t.FontFamily)).ToList();
        Check($"font: every text in Georgia ({serif.Count(t => t.FontFamily.Source.Contains("Georgia"))} of {serif.Count})", serif.Count > 0 && serif.All(t => t.FontFamily.Source.Contains("Georgia")));
        Check("text 115 %", CurrentView(fw) is { Children.Count: > 1 } v && v.Children[1] is Grid g && g.LayoutTransform is ScaleTransform { ScaleX: > 1.14 and < 1.16 });
        Shot(fw, "look-edge-serif");
        _settings.WidgetPictureOf["folder"] = pic; ApplyWidgetFrame("folder", fw);
        await Task.Delay(500);
        Shot(fw, "look-picture");
        _settings.WidgetPictureOf.Remove("folder"); _settings.WidgetEdgeOf.Remove("folder"); _settings.WidgetFontOf.Remove("folder"); _settings.WidgetTextOf.Remove("folder"); _settings.WidgetRadiusOf.Remove("folder");
        ApplyWidgetFrame("folder", fw); SwapContent(fw, "folder", WidgetSize.Large);
        await Task.Delay(900);
        Check($"all back to its plain look (corners {fw.Card.CornerRadius})", Math.Abs(fw.Card.CornerRadius - WidgetCard.Radius) < 0.1);
        Shot(fw, "look-plain");

        Log.Write($"widgetshapes: {(fails == 0 ? "all ok" : fails + " FAILED")}");
        Application.Current.Shutdown();

        void Shot(DesktopWidgetWindow w, string name)
        {
            var el = (FrameworkElement)w.Content;
            double W = el.ActualWidth, H = el.ActualHeight;
            var g = new Grid { Width = W, Height = H };
            g.Children.Add(new Image { Source = wallBmp, Stretch = Stretch.None, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(-200, -150, 0, 0) });
            var glass = new Grid { Width = w.CardW, Height = w.CardH, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(w.Pad) };
            glass.Clip = new RectangleGeometry(new Rect(0, 0, w.CardW, w.CardH), w.Card.CornerRadius, w.Card.CornerRadius);
            glass.Children.Add(new Image { Source = wallBmp, Stretch = Stretch.None, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(-200 - w.Pad, -150 - w.Pad, 0, 0), Effect = new BlurEffect { Radius = 30 } });
            g.Children.Add(glass);
            g.Children.Add(new System.Windows.Shapes.Rectangle { Width = W, Height = H, Fill = new VisualBrush(el) { Stretch = Stretch.None } });
            g.Measure(new Size(W, H)); g.Arrange(new Rect(0, 0, W, H)); g.UpdateLayout();
            var rtb = new RenderTargetBitmap((int)(W * 1.5), (int)(H * 1.5), 144, 144, PixelFormats.Pbgra32);
            rtb.Render(g);
            CaptureService.SavePng(rtb, Path.Combine(dir, name + ".png"));
        }
    }

    /// <summary>
    /// Test (--run ocrtest dir, with --cover): text recognition of two lines drawn tight in a crop (the first touching
    /// its top edge), as in the beta report: both lines must come back. Pictures of the crops are kept in dir.
    /// </summary>
    private async Task RunOcrTestAsync(string dir)
    {
        Settings.ReadOnly = true;
        Directory.CreateDirectory(dir);
        int fails = 0;
        var cases = new[]
        {
            ("gibberish", "лзбдбльотрпеа6ке7пнргошльбьотрипмасеква6еп7нр8гошщлзбдюже.жюбдльщоштргипнмаесвкчіквсеамнпиртоьлбдюдбальщтимсвчквсеамприотльдьоштригпмасевкчіквсеамнпиргтошьло", "тшргипмаесвкчсеамнпиртоьлбддбльтимсеамнроьлщбщьотшипменпиртоьл"),
            ("russian", "Привет! Это первая строка текста, она довольно длинная и идёт через весь экран слева направо до самого края", "А это вторая строка"),
            ("english", "The first line of the message runs right across the window from one edge to the other one", "and the second line is short"),
        };
        foreach (var (name, one, two) in cases)
        {
            var tb = new TextBlock { FontFamily = new FontFamily("Segoe UI"), FontSize = 15, Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromRgb(0x31, 0x33, 0x38)),
                                     Text = one + "\n" + two, TextWrapping = TextWrapping.NoWrap, Padding = new Thickness(4, 0, 4, 1) };
            tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); tb.Arrange(new Rect(tb.DesiredSize));
            var bmp = new RenderTargetBitmap((int)Math.Ceiling(tb.ActualWidth * 1.5), (int)Math.Ceiling(tb.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
            bmp.Render(tb); bmp.Freeze();
            CaptureService.SavePng(bmp, Path.Combine(dir, "ocr-" + name + ".png"));
            var got = await CaptureService.RecognizeTextAsync(bmp);
            var lines = got.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            static string Squash(string x) => new string(x.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
            // English read with the Russian language mixes letters ("Iine"): there only the two lines count
            bool both = lines.Count >= 2 && (name == "english" || Squash(got).Contains(Squash(two)[..Math.Min(12, Squash(two).Length)]) && Squash(got).Contains(Squash(one)[..12]));
            if (!both) fails++;
            Log.Write($"ocrtest: {name}: {lines.Count} line(s): '{got.Replace("\r", "").Replace("\n", " / ")}' -> {(both ? "ok" : "FAIL")}");
        }
        Log.Write($"ocrtest: {(fails == 0 ? "all ok" : fails + " FAILED")}");
        Application.Current.Shutdown();
    }

    /// <summary>
    /// Test (--run alarmtest dir, with --cover): an alarm rings without a sound; its card is below the island with
    /// "Snooze" and "Stop"; Snooze puts it off five minutes and the card goes; with the island hidden the card is at
    /// the top of the screen; a running pomodoro isn't replaced by the clock's timer at the first press.
    /// </summary>
    private async Task RunAlarmTestAsync(string dir)
    {
        Settings.ReadOnly = true;
        TestMuteAlarm = true;
        Directory.CreateDirectory(dir);
        int fails = 0;
        void Check(string what, bool ok) { if (!ok) fails++; Log.Write($"alarmtest: {what} -> {(ok ? "ok" : "FAIL")}"); }
        await Task.Delay(2500);

        void Shot(string name)
        {
            var card = (FrameworkElement)_alarmCard!.Content;
            double k = Dpi;
            var rtb = new RenderTargetBitmap((int)(card.ActualWidth * k * 2), (int)(card.ActualHeight * k * 2), 192 * k, 192 * k, PixelFormats.Pbgra32);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x5A, 0x63, 0x70)), null, new Rect(0, 0, card.ActualWidth, card.ActualHeight));
                dc.DrawRectangle(new VisualBrush(card), null, new Rect(0, 0, card.ActualWidth, card.ActualHeight));
            }
            rtb.Render(dv);
            CaptureService.SavePng(rtb, Path.Combine(dir, name));
        }
        Border? Button(string label) => FindAll<Border>((DependencyObject)_alarmCard!.Content)
            .FirstOrDefault(b => System.Windows.Automation.AutomationProperties.GetName(b) == label);
        void Press(UIElement e) => e.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left)
            { RoutedEvent = UIElement.MouseLeftButtonUpEvent });

        var a = new Alarm { Time = new TimeSpan(7, 0, 0), Days = 0, Label = "Демо" };
        RingAlarm(a);
        await Task.Delay(700);
        Check("the card is up", _alarmCard?.TestState.Shown == true);
        Check("the sound is on (muted here)", _alarmRinging);
        // below the island, or above it when the island is at the bottom of the screen (by the taskbar)
        double islandTop = Island.PointToScreen(new Point(0, 0)).Y, islandBottom = Island.PointToScreen(new Point(0, Island.ActualHeight)).Y;
        double cardTop = _alarmCard!.PointToScreen(new Point(0, 0)).Y, cardBottom = _alarmCard.PointToScreen(new Point(0, _alarmCard.ActualHeight)).Y;
        Check($"beside the island, not over it (island {islandTop:0}..{islandBottom:0}, card {cardTop:0}..{cardBottom:0})", cardTop >= islandBottom - 2 || cardBottom <= islandTop + 2);
        Check("two buttons", Button(L.T("Отложить")) != null && Button(L.T("Выключить")) != null);
        Shot("alarm-card.png");
        Press(Button(L.T("Отложить"))!);
        await Task.Delay(400);
        Check($"snoozed till {a.Snoozed:HH:mm:ss}", a.Snoozed is { } s && Math.Abs((s - DateTime.Now - AlarmService.SnoozeFor).TotalSeconds) < 5);
        Check("the card went", _alarmCard.TestState.Shown == false);
        Check("the sound stopped", !_alarmRinging);

        // the island hidden: at the top of its screen
        _hidden = true;
        RingAlarm(a);
        await Task.Delay(700);
        var area = System.Windows.Forms.Screen.FromHandle(_hwnd).WorkingArea;
        var at = _alarmCard.PointToScreen(new Point(_alarmCard.ActualWidth / 2, 0));
        Check($"island hidden: at the top middle ({at.X:0},{at.Y:0} in {area})", Math.Abs(at.X - (area.Left + area.Width / 2.0)) < 40 && at.Y - area.Top < 60);
        Shot("alarm-card-hidden.png");
        Press(Button(L.T("Выключить"))!);
        await Task.Delay(400);
        _hidden = false;
        Check("stopped: the card went, the sound stopped", _alarmCard.TestState.Shown == false && !_alarmRinging);

        // the clock's timer tab and a running pomodoro
        _timer.SetKind(TimerKind.Pomodoro);
        _timer.Start();
        Check("a pomodoro running is kept at the first press", !MayReplaceTimer(TimerKind.Timer) && _timer.Kind == TimerKind.Pomodoro && _timer.Running);
        Check("a second press replaces it", MayReplaceTimer(TimerKind.Timer));
        _timer.SetKind(TimerKind.Timer);

        Log.Write($"alarmtest: {(fails == 0 ? "all ok" : fails + " FAILED")}");
        Application.Current.Shutdown();
    }

    /// <summary>
    /// Test (--run settingstest dir, with --cover): every settings page drawn whole (pictures to look at), each with
    /// what it should hold; the garland goes at once as the island opens and comes back folded; frost alone brings
    /// no falling snow; the island's own flakes fall when the snowfall can't reach it.
    /// </summary>
    private async Task RunSettingsTestAsync(string dir)
    {
        Settings.ReadOnly = true;
        Directory.CreateDirectory(dir);
        int fails = 0;
        void Check(string what, bool ok) { if (!ok) fails++; Log.Write($"settingstest: {what} -> {(ok ? "ok" : "FAIL")}"); }
        await Task.Delay(3000);
        _settings.HideInApps = ["Zoom", "Minecraft"];   // made-up programs in the lists, not the user's
        _settings.GameStatsApps = [];
        _settings.LiteGraphics = false;
        _settings.NewYearMode = "on"; _settings.Garland = "lights"; _settings.NewYearSnow = true; _settings.NewYearSnowfall = false; _settings.NewYearFrost = true;
        ApplyNewYear();

        // the garland: on while folded, gone at once as the island opens, back once folded again
        await Task.Delay(1500);
        Check($"folded: the garland shows (visible {Garland.Visibility}, opacity {Garland.Opacity:0.00})", Garland.Visibility == Visibility.Visible && Garland.Opacity > 0.9);
        _pinnedOpen = true; TabSettings.IsChecked = true; Expand();
        await Task.Delay(250);
        Check($"opening: the garland is going (opacity {Garland.Opacity:0.00}, still moving {Morphing})", Garland.Opacity < 0.5);
        await Task.Delay(1200);
        Check($"open: the garland is not drawn (visible {Garland.Visibility})", Garland.Visibility == Visibility.Collapsed);

        // every page, drawn whole
        string[] want =
        [
            "ThemeGallery,LookHost,NewYearHost,LiteSwitch", "CharacterGallery", "IslandTopHost,HomeActionsChip,IslandHost",
            "HoverSwitch,HoverDelayHost,PlacePerAppSwitch,HideAppChips,GameStatsSwitch", "NotifySwitch,CapsSwitch,DiscordShowSwitch,SoundHost",
            "CommandBox,ShotModeBox,CaptureSwitch,OpenHotkeyBox", "ClaudeHooksButton", "PartnersHost", "LanguageBox,UpdatesTile,AutostartSwitch,UninstallButton", "WhatsNewHost", "CheckHost",
        ];
        Check($"{SettingsNav.Children.Count} pages ({string.Join(", ", SettingsNav.Children.OfType<RadioButton>().Select(r => r.Content))})", SettingsNav.Children.Count == want.Length);
        for (int i = 0; i < SettingsNav.Children.Count && i < want.Length; i++)
        {
            var nav = (RadioButton)SettingsNav.Children[i];
            nav.IsChecked = true;
            await Task.Delay(900);
            var sec = (FrameworkElement)SettingsSections.Children[i];
            var missing = want[i].Split(',').Where(n => FindName(n) is not FrameworkElement e || !sec.IsAncestorOf(e)).ToList();
            Check($"page {i + 1} '{nav.Content}': {(missing.Count == 0 ? "has all it should" : "missing " + string.Join(", ", missing))}", missing.Count == 0);
            if (sec.IsAncestorOf(WhatsNewHost) || sec.IsAncestorOf(PartnersHost))
            {
                var last = (FrameworkElement)SettingsNav.Children[SettingsNav.Children.Count - 1];
                double bottom = last.TranslatePoint(new Point(0, last.ActualHeight), SettingsNav).Y;
                Check($"the sidebar fits: {bottom:0} of {SettingsNav.ActualHeight:0}", bottom <= SettingsNav.ActualHeight + 0.5);
                var whole = new RenderTargetBitmap((int)(SettingsPage.ActualWidth * 2), (int)(SettingsPage.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
                var bg = new DrawingVisual();
                using (var dc = bg.RenderOpen())
                {
                    dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E)), null, new Rect(SettingsPage.RenderSize));
                    dc.DrawRectangle(new VisualBrush(SettingsPage) { Stretch = Stretch.None }, null, new Rect(SettingsPage.RenderSize));
                }
                whole.Render(bg);
                CaptureService.SavePng(whole, Path.Combine(dir, sec.IsAncestorOf(PartnersHost) ? "settings-partners.png" : "settings-whatsnew.png"));
            }
            if (i == SettingsNav.Children.Count - 1) continue;   // the check page: the PC's own state, no picture
            double k = Dpi, w = sec.ActualWidth, h = sec.ActualHeight;
            if (w < 10 || h < 10) continue;
            var rtb = new RenderTargetBitmap((int)(w * k), (int)(h * k), 96 * k, 96 * k, PixelFormats.Pbgra32);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E)), null, new Rect(0, 0, w, h));
                dc.DrawRectangle(new VisualBrush(sec) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, w, h));
            }
            rtb.Render(dv);
            CaptureService.SavePng(rtb, Path.Combine(dir, $"settings-{i + 1}.png"));
        }

        _pinnedOpen = false; SetMode(Mode.Compact);
        await Task.Delay(2000);
        Check($"folded again: the garland is back (visible {Garland.Visibility}, opacity {Garland.Opacity:0.00})", Garland.Visibility == Visibility.Visible && Garland.Opacity > 0.9);

        // frost by itself: no snow falls
        _settings.NewYearSnow = false; _settings.NewYearSnowfall = false; _settings.NewYearFrost = true; _settings.NewYearFrostAlways = true;
        ApplyNewYear();
        await Task.Delay(3000);
        Check($"frost alone: no flakes ({SnowLayer.TestState.Flakes}), frost growing ({SnowLayer.TestState.Frost:0.000})", !SnowLayer.Snow && SnowLayer.TestState.Flakes == 0 && SnowLayer.TestState.Frost > 0.01);
        // snow settling with the snowfall on but unable to reach the island: the island's own flakes
        _settings.NewYearSnow = true; _settings.NewYearSnowfall = true; ApplyNewYear();
        await Task.Delay(1500);
        Check($"snow on the island, snowfall reaches it: {SnowfallReaches}, the desktop round the island: {_desktopSeen && _desktopAround}, the island's own flakes: {SnowLayer.Snow}",
              SnowLayer.Snow == (!SnowfallReaches && _desktopSeen && _desktopAround));
        CloseSnowfall();

        Log.Write($"settingstest: {(fails == 0 ? "all ok" : fails + " FAILED")}");
        Application.Current.Shutdown();
    }

    private static IEnumerable<T> FindAll<T>(DependencyObject d) where T : DependencyObject
    {
        if (d is T t) yield return t;
        for (int i = 0, n = VisualTreeHelper.GetChildrenCount(d); i < n; i++)
            foreach (var c in FindAll<T>(VisualTreeHelper.GetChild(d, i))) yield return c;
    }
}
#endif
