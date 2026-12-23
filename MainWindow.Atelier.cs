using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// The Atelier: the island's parts made your own right where they are. Alt+click a part (or the island's menu →
/// Atelier, or Settings → Appearance) and a panel opens beside the island with that part's look: the clock's font,
/// size, weight, colour and what it shows; the cover's shape, size and spin; the pill's corners, size, width and
/// outline; the character and its size; what is on the right; each tab's icon and colour; the tiles' corners and
/// border. Every change shows at once, Ctrl+Z takes it back, Esc or "Done" ends it. Kept in Settings.Atelier.
/// </summary>
public partial class MainWindow
{
    private bool _atelier;
    private Views.AtelierPanel? _atelierPanel;
    private string _atelierPart = "pill", _atelierTab = "TabHome";
    private string? _atelierHoverPart;
    private FrameworkElement? _atelierPicked, _atelierHovered;
    private Canvas? _atelierLayer;
    private Rectangle? _atelierChosenMark, _atelierHoverMark;
    private Border? _atelierLabel;
    private Style? _tileStyle;
    private readonly DispatcherTimer _atelierTimer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly List<AtelierState> _atelierUndo = [];
    private string? _undoKey;
    private DateTime _undoAt;

    private sealed record AtelierState(Dictionary<string, string> Looks, int Roundness, int Scale, int Extra,
                                       string PillClock, bool Clock12, bool Seconds, string PillRight, string TabIcons, string Character);

    private static (string Id, string Name)[] AtelierParts() =>
    [
        ("pill", L.T("Пилюля")), ("clock", L.T("Часы")), ("cover", L.T("Обложка")), ("character", L.T("Персонаж")),
        ("right", L.T("Справа")), ("tabs", L.T("Вкладки")), ("tiles", L.T("Плитки")), ("outfits", L.T("Образы")),
    ];

    private static string PartName(string id) => AtelierParts().FirstOrDefault(p => p.Id == id).Name ?? id;

    private void InitAtelier()
    {
        Root.PreviewMouseLeftButtonDown += Atelier_PreviewMouseDown;
        Root.PreviewMouseLeftButtonUp += (_, e) => { if (_atelier) e.Handled = true; };
        Root.PreviewMouseMove += (_, e) =>
        {
            if (!_atelier) return;
            _atelierHoverPart = AtelierPartAt(e.OriginalSource as DependencyObject, out _atelierHovered);
        };
        Root.MouseLeave += (_, _) => { _atelierHovered = null; _atelierHoverPart = null; };
        _atelierTimer.Tick += (_, _) => Measure("atelier", AtelierTick);
    }

    private void Atelier_Click(object sender, RoutedEventArgs e) => EnterAtelier("pill");

    private void Atelier_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_atelier)
        {
            // Alt+click: straight into the Atelier, at the part that was clicked (the island is never the active
            // window, so the key is read from the keyboard itself)
            if (!Native.KeyDown(0x12) || _hidden || _mode is not (Mode.Compact or Mode.Expanded or Mode.Toast)) return;
            e.Handled = true;
            var first = AtelierPartAt(e.OriginalSource as DependencyObject, out var at) ?? "pill";
            if (at is RadioButton t) _atelierTab = t.Name;
            EnterAtelier(first);
            _atelierPicked = at;
            return;
        }
        e.Handled = true;   // in the Atelier a click picks a part: nothing on the island is pressed, opened or dragged
        var part = AtelierPartAt(e.OriginalSource as DependencyObject, out var box);
        if (part == null) return;
        if (box is RadioButton tab) _atelierTab = tab.Name;
        ChooseAtelierPart(part);
        _atelierPicked = box;
    }

    /// <summary>The part of the island at this element (walking up from it), and the element that is that part.</summary>
    private string? AtelierPartAt(DependencyObject? d, out FrameworkElement? box)
    {
        var right = RightSlot;
        var tabs = Tabs;
        for (; d != null && d != Root; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is not FrameworkElement fe) continue;
            string? part = fe == CompactTime || fe == ExpandedTime ? "clock"
                         : fe == MiniArt ? "cover"
                         : fe == Eyes || fe == MenuBuddy ? "character"
                         : fe == right ? "right"
                         : fe is RadioButton rb && tabs.Contains(rb) || fe == TabArea ? "tabs"
                         : fe is Border b && IsTile(b.Style) ? "tiles"
                         : fe == Island ? "pill" : null;
            if (part == null) continue;
            box = fe;
            return part;
        }
        box = null;
        return null;
    }

    private bool IsTile(Style? s)
    {
        _tileStyle ??= (Style)FindResource("Tile");
        for (; s != null; s = s.BasedOn) if (s == _tileStyle) return true;
        return false;
    }

    /// <summary>The right side of the folded pill: weather or battery, the music's bars, the mic/camera dots.</summary>
    private FrameworkElement RightSlot => (FrameworkElement)((FrameworkElement)CompactWeather.Parent).Parent;

    private FrameworkElement? AtelierBox(string part) => part switch
    {
        "clock" => _mode == Mode.Expanded ? ExpandedTime : CompactTime,
        "cover" => MiniArt,
        "character" => _mode == Mode.Expanded && MenuBuddy.IsVisible ? MenuBuddy : Eyes,
        "right" => RightSlot,
        "tabs" => Tabs.FirstOrDefault(t => t.Name == _atelierTab && t.IsVisible) ?? (FrameworkElement)TabArea,
        "tiles" => CurrentPage,
        _ => Island,
    };

    // ================================================================ in and out

    private void EnterAtelier(string part)
    {
        _peek = false;
        if (_atelier) { ChooseAtelierPart(part); _atelierPanel?.Activate(); return; }
        if (_mode is Mode.Claude or Mode.Drop or Mode.Command) return;   // an agent's question, a file being dropped, the command bar: not now
        if (_editMode) ExitEditMode();
        if (_hidden) ShowIsland();
        _atelier = true;
        _expandDelay.Stop();
        _collapseDelay.Stop();
        _atelierUndo.Clear();
        _undoKey = null;
        EnsureAtelierLayer();
        _atelierLayer!.Visibility = Visibility.Visible;
        Island.Cursor = Cursors.Hand;

        var panel = new Views.AtelierPanel(AtelierParts()) { HideFromCapture = HideFromCapture, Opacity = 0 };
        panel.Chosen += ChooseAtelierPart;
        panel.UndoAsked += UndoAtelier;
        panel.ResetAsked += ResetAtelierPart;
        panel.DoneAsked += ExitAtelier;
        panel.Closed += (_, _) => { if (ReferenceEquals(_atelierPanel, panel)) ExitAtelier(); };
        _atelierPanel = panel;
        ChooseAtelierPart(part);
        panel.Show();
        PlaceAtelierPanel();
        panel.Opacity = 1;
        _atelierTimer.Start();
        Log.Write("atelier: opened at " + part);
    }

    private void ExitAtelier()
    {
        if (!_atelier) return;
        _atelier = false;
        _atelierTimer.Stop();
        if (_atelierLayer != null) _atelierLayer.Visibility = Visibility.Collapsed;
        Island.ClearValue(CursorProperty);
        _atelierHovered = _atelierPicked = null;
        var panel = _atelierPanel;
        _atelierPanel = null;
        panel?.Close();
        _atelierUndo.Clear();
        _pinnedOpen = false;
        if (_mode == Mode.Expanded) SetMode(Mode.Compact);
        ApplyTabIconsMode();
        UpdateEyesVisibility();   // the cover's place goes again if nothing plays
        UpdateLive();
        FitPill();
        _settings.Save();
        ShrinkWindowToPill();
        Log.Write("atelier: closed");
    }

    /// <summary>Shows a part's settings; the tabs and the tiles are on the open island, the rest on the folded pill.</summary>
    private void ChooseAtelierPart(string id)
    {
        _atelierPart = id;
        _atelierPicked = null;
        _undoKey = null;
        if (id is "tabs" or "tiles")
        {
            _pinnedOpen = true;
            if (_mode != Mode.Expanded)
            {
                if (TabSettings.IsChecked == true || TabChat.IsChecked == true) TabHome.IsChecked = true;
                Expand();
            }
        }
        else
        {
            _pinnedOpen = false;
            if (_mode != Mode.Compact) SetMode(Mode.Compact);
        }
        ShowTabIcons(id == "tabs" || _settings.TabIcons == "always", animate: true);
        UpdateEyesVisibility();   // the cover's place is shown even with nothing playing
        UpdateLive();             // the clock comes out from under a sung line or a timer while it is chosen
        FitPill();
        _atelierPanel?.ShowPart(id, AtelierBody(id));
    }

    private void PlaceAtelierPanel()
    {
        if (_atelierPanel == null || PresentationSource.FromVisual(Island) == null) return;
        var tl = Island.PointToScreen(new Point(0, 0));
        var br = Island.PointToScreen(new Point(Island.ActualWidth, Island.ActualHeight));
        // clear of the island even when it opens (as wide as its Home page)
        _atelierPanel.PlaceBeside(new Rect(tl, br), (HomePage.Width + 28) * UiScale / 2);
    }

    private void AtelierTick()
    {
        if (!_atelier) { PeekTick(); return; }
        if (_hidden || _fullscreenHidden) { ExitAtelier(); return; }
        // a notice may have folded the island meanwhile: back to what the chosen part needs
        bool open = _atelierPart is "tabs" or "tiles";
        _pinnedOpen = open;
        if (open && _mode == Mode.Compact) Expand();
        else if (!open && _mode == Mode.Expanded) SetMode(Mode.Compact);
        PlaceAtelierMarks();
    }

    // ================================================================ the marks on the island

    private void EnsureAtelierLayer()
    {
        if (_atelierLayer != null) return;
        _atelierLayer = new Canvas { IsHitTestVisible = false };
        Panel.SetZIndex(_atelierLayer, 100);
        Root.Children.Add(_atelierLayer);
        _atelierChosenMark = new Rectangle { StrokeThickness = 2 };
        _atelierChosenMark.SetResourceReference(Shape.StrokeProperty, "Accent");
        _atelierHoverMark = new Rectangle { StrokeThickness = 1.5, StrokeDashArray = [4, 3], Opacity = 0.8 };
        _atelierHoverMark.SetResourceReference(Shape.StrokeProperty, "Fg");
        _atelierLabel = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 2, 8, 3), Child = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold } };
        _atelierLabel.SetResourceReference(Border.BackgroundProperty, "Accent");
        _atelierLayer.Children.Add(_atelierChosenMark);
        _atelierLayer.Children.Add(_atelierHoverMark);
        _atelierLayer.Children.Add(_atelierLabel);
    }

    /// <summary>The chosen part outlined in the accent, the one under the cursor dashed, and the name of either under it.</summary>
    private void PlaceAtelierMarks()
    {
        if (_atelierLayer == null) return;
        var chosen = _atelierPicked is { IsVisible: true } ? _atelierPicked : AtelierBox(_atelierPart);
        var hover = _atelierHovered is { IsVisible: true } h && h != chosen ? h : null;
        Mark(_atelierChosenMark!, chosen);
        Mark(_atelierHoverMark!, hover);

        PlaceAtelierLabel(BoxIn(hover ?? chosen), PartName(hover != null ? _atelierHoverPart ?? _atelierPart : _atelierPart));
    }

    /// <summary>A name tag under a box (above it when there is no room), its letters dark or light for the accent behind them.</summary>
    private void PlaceAtelierLabel(Rect? box, string name)
    {
        if (box is not Rect r) { _atelierLabel!.Visibility = Visibility.Collapsed; return; }
        var text = (TextBlock)_atelierLabel!.Child;
        text.Text = name;
        // dark letters on a light accent, light on a dark one
        var accent = (TryFindResource("Accent") as SolidColorBrush)?.Color ?? Colors.White;
        text.Foreground = 0.299 * accent.R + 0.587 * accent.G + 0.114 * accent.B > 150 ? Brushes.Black : Brushes.White;
        _atelierLabel.Visibility = Visibility.Visible;
        _atelierLabel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = _atelierLabel.DesiredSize;
        double x = Math.Clamp(r.X + r.Width / 2 - size.Width / 2, 0, Math.Max(0, Root.ActualWidth - size.Width));
        double y = r.Bottom + 7;
        if (y + size.Height > Root.ActualHeight) y = Math.Max(0, r.Top - 7 - size.Height);
        Canvas.SetLeft(_atelierLabel, x);
        Canvas.SetTop(_atelierLabel, y);
    }

    private void Mark(Rectangle mark, FrameworkElement? e)
    {
        if (BoxIn(e) is not Rect r) { mark.Visibility = Visibility.Collapsed; return; }
        const double pad = 3;
        mark.Visibility = Visibility.Visible;
        mark.Width = r.Width + 2 * pad;
        mark.Height = r.Height + 2 * pad;
        double radius = e == Island ? Radius(Vertical ? Island.ActualWidth : Island.ActualHeight) * UiScale + pad : 8;
        mark.RadiusX = mark.RadiusY = Math.Min(radius, Math.Min(mark.Width, mark.Height) / 2);
        Canvas.SetLeft(mark, r.X - pad);
        Canvas.SetTop(mark, r.Y - pad);
    }

    private Rect? BoxIn(FrameworkElement? e)
    {
        if (e == null || !e.IsVisible || e.ActualWidth < 1 || e.ActualHeight < 1 || !Root.IsAncestorOf(e)) return null;
        try { return e.TransformToAncestor(Root).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight)); }
        catch (InvalidOperationException) { return null; }
    }

    // ================================================================ the looks

    private readonly Dictionary<string, string> _tabGlyphs = [], _tabNames = [];
    private string _clockColor = "";
    private Brush? _clockBrush;
    private RotateTransform? _coverTurn;

    private string Look(string key, string def = "") => _settings.Atelier.TryGetValue(key, out var v) && v.Length > 0 ? v : def;

    private double LookNum(string key, double def) =>
        double.TryParse(Look(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : def;

    private void SetLook(string key, string value)
    {
        if (value.Length == 0) _settings.Atelier.Remove(key);
        else _settings.Atelier[key] = value;
    }

    private void SetLookNum(string key, double value, double def)
    {
        SetLook(key, Math.Abs(value - def) < 0.001 ? "" : value.ToString("0.##", CultureInfo.InvariantCulture));
        AtelierRefresh();
    }

    private double ClockSize => Math.Clamp(LookNum("clock.size", 13), 10, 20);

    private static FontWeight WeightOf(string w) => w switch
    {
        "Light" => FontWeights.Light, "Normal" => FontWeights.Normal, "Medium" => FontWeights.Medium,
        "Bold" => FontWeights.Bold, "Black" => FontWeights.Black, _ => FontWeights.SemiBold,
    };

    private static SolidColorBrush? AtelierBrush(string hex)
    {
        try
        {
            if (ColorConverter.ConvertFromString(hex) is not Color c) return null;
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }
        catch (Exception e) when (e is FormatException or NotSupportedException) { return null; }
    }

    /// <summary>A colour look on a property: the theme's own (a resource, or what it inherits), the accent, or a #hex.</summary>
    private static void PaintLook(FrameworkElement e, DependencyProperty dp, string value, string? themeKey)
    {
        if (value == "accent") e.SetResourceReference(dp, "Accent");
        else if (value.StartsWith('#') && AtelierBrush(value) is { } brush) e.SetValue(dp, brush);
        else if (themeKey != null) e.SetResourceReference(dp, themeKey);
        else e.ClearValue(dp);
    }

    /// <summary>The pill's clock in its colour (each tick paints it again: a recording turns it red).</summary>
    private void PaintClock()
    {
        // four ticks a second: painted again only when the colour asked for changed (or a recording's red took over)
        object want = _clockColor == "accent" ? "Accent" : (object?)_clockBrush ?? "Fg";
        if (Equals(want, _clockPainted)) return;
        _clockPainted = want;
        if (want is Brush b) CompactTime.Foreground = b;
        else CompactTime.SetResourceReference(TextBlock.ForegroundProperty, want);
    }

    /// <summary>What the pill's clock was painted with last (a brush, or a theme's key); null: something else painted it.</summary>
    private object? _clockPainted;

    /// <summary>The Atelier's looks on the island (with nothing set, the island as it always was). Safe to call any time.</summary>
    private void ApplyAtelier()
    {
        IslandShape.StrokeThickness = Math.Clamp(LookNum("pill.stroke", 1), 0, 3);
        PaintLook(IslandShape, Shape.StrokeProperty, Look("pill.strokeColor"), "GlassRim");

        var font = Look("clock.font");
        foreach (var t in new[] { CompactTime, ExpandedTime })
        {
            if (font.Length > 0) t.FontFamily = new FontFamily(font + ", Segoe UI Variable Text, Segoe UI");
            else t.ClearValue(TextBlock.FontFamilyProperty);
            t.FontWeight = WeightOf(Look("clock.weight"));
        }
        if (!_upright) CompactTime.FontSize = ClockSize;   // a column on a side keeps its small clock
        _clockColor = Look("clock.color");
        _clockBrush = _clockColor.StartsWith('#') ? AtelierBrush(_clockColor) : null;
        if (!_recording.IsRecording) PaintClock();
        PaintLook(ExpandedTime, TextBlock.ForegroundProperty, _clockColor, null);

        double art = Math.Clamp(LookNum("cover.size", 22), 16, 30);
        var shape = Look("cover.shape", "rounded");
        MiniArt.Width = MiniArt.Height = art;
        MiniArt.CornerRadius = new CornerRadius(shape switch { "square" => art * 0.12, "circle" or "record" => art / 2, _ => art * 7 / 22 });
        MiniArt.Child = shape == "record" ? RecordGrooves(art) : null;
        UpdateCoverSpin(restart: true);

        double k = Math.Clamp(LookNum("character.size", 100), 60, 160) / 100;
        var scale = new ScaleTransform(k, k);
        scale.Freeze();
        Eyes.LayoutTransform = Math.Abs(k - 1) < 0.001 ? Transform.Identity : scale;   // the pill's only: the open island's header has no room to spare

        foreach (var tab in Tabs)
        {
            if (!_tabGlyphs.ContainsKey(tab.Name)) _tabGlyphs[tab.Name] = tab.Tag as string ?? "";
            if (!_tabNames.ContainsKey(tab.Name)) _tabNames[tab.Name] = tab.Content as string ?? "";
            tab.Tag = Look($"tab.{tab.Name}.icon", _tabGlyphs[tab.Name]);
            tab.Content = Look($"tab.{tab.Name}.name", _tabNames[tab.Name]);
            tab.ApplyTemplate();
            if (tab.Template?.FindName("Icon", tab) is TextBlock icon) PaintLook(icon, TextBlock.ForegroundProperty, Look($"tab.{tab.Name}.color"), null);
        }
        FitTabStrip();   // a name may be longer, or short enough to be shown again

        // the tiles take their corners and border from these (a change reaches every tile at once)
        var res = Application.Current.Resources;
        double r = Math.Clamp(LookNum("tiles.radius", 22), 0, 36);
        var radius = new CornerRadius(r);
        if (!Equals(res["TileRadius"], radius)) res["TileRadius"] = radius;
        var wide = new CornerRadius(Math.Max(0, r - 2));   // the low wide buttons were always a little less round
        if (!Equals(res["WideTileRadius"], wide)) res["WideTileRadius"] = wide;
        var border = new Thickness(Math.Clamp(LookNum("tiles.border", 1), 0, 3));
        if (!Equals(res["TileBorder"], border)) res["TileBorder"] = border;
    }

    /// <summary>A few faint grooves and the hole in the middle: the cover becomes a little record.</summary>
    private static Grid RecordGrooves(double size)
    {
        var groove = new SolidColorBrush(Color.FromArgb(0x50, 0, 0, 0));
        groove.Freeze();
        var g = new Grid { IsHitTestVisible = false };
        foreach (double at in new[] { 0.1, 0.2, 0.3 })
            g.Children.Add(new Ellipse { Margin = new Thickness(size * at), Stroke = groove, StrokeThickness = 0.7 });
        var hole = new Ellipse { Width = size * 0.18, Height = size * 0.18, Stroke = groove, StrokeThickness = 0.7, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        hole.SetResourceReference(Shape.FillProperty, "IslandBg");
        g.Children.Add(hole);
        return g;
    }

    /// <summary>The cover turns while the music plays (if chosen): a record at 33⅓ turns a minute, a picture slowly.</summary>
    private void UpdateCoverSpin(bool restart = false)
    {
        bool on = Look("cover.spin") == "1";
        bool spin = on && MiniArt.Visibility == Visibility.Visible && _lastMedia?.IsPlaying == true && !Lite && !Services.Motion.Reduced;
        bool spinning = _coverTurn?.HasAnimatedProperties == true;
        if (spin == spinning && !restart) return;
        if (spin)
        {
            _coverTurn ??= new RotateTransform();
            MiniArt.RenderTransformOrigin = new Point(0.5, 0.5);
            MiniArt.RenderTransform = _coverTurn;
            double from = _coverTurn.Angle % 360;
            var turn = new DoubleAnimation(from, from + 360, TimeSpan.FromSeconds(Look("cover.shape") == "record" ? 1.8 : 8)) { RepeatBehavior = RepeatBehavior.Forever };
            Timeline.SetDesiredFrameRate(turn, 30);   // the layered island is read back each frame: a turn needs no more
            _coverTurn.BeginAnimation(RotateTransform.AngleProperty, turn);
        }
        else if (_coverTurn != null)
        {
            double at = _coverTurn.Angle;
            _coverTurn.BeginAnimation(RotateTransform.AngleProperty, null);
            _coverTurn.Angle = on ? at : 0;   // paused: where it stopped; switched off: upright again
        }
    }

    /// <summary>After a change: the island takes it at once (and keeps it).</summary>
    private void AtelierRefresh(bool all = false)
    {
        if (all)
        {
            ApplyIslandScale();
            ScaleSlider.Value = _settings.IslandScale;
            ApplyLook();   // the corners, and the looks with them
        }
        else ApplyAtelier();
        // the clock's text in its new format (not the whole tick: that also reads the screen's brightness and more)
        var now = _demoClock ?? DateTime.Now.ToString(ClockFormat, CultureInfo.InvariantCulture);
        ExpandedTime.Text = now;
        if (!_recording.IsRecording) SetPillClock(PillClockText(now));
        UpdateLive();
        UpdatePillRight();
        UpdateEyesVisibility();
        bool icons = _atelier && _atelierPart == "tabs" || _settings.TabIcons == "always";
        if (icons != _iconsShown) ShowTabIcons(icons, animate: false);
        FitPill();
        _settings.SaveSoon();
    }

    /// <summary>Once the new look is laid out, the folded pill takes the width it now needs (the open island its height).</summary>
    private void FitPill() => Dispatcher.BeginInvoke(() =>
    {
        if (_mode == Mode.Compact) MorphTo(PillSize(CompactWidth));
        else Remeasure();
    }, DispatcherPriority.Loaded);

    // ================================================================ undo, reset

    private AtelierState AtelierNow() => new(new Dictionary<string, string>(_settings.Atelier), _settings.Roundness, _settings.IslandScale, _settings.PillExtra,
        _settings.PillClock, _settings.Clock12, _settings.ClockSeconds, _settings.PillRight, _settings.TabIcons, _settings.Character);

    /// <summary>Before a change: the state to go back to. One drag of a slider (changes of one thing close together) is one step.</summary>
    private void Remember(string key)
    {
        var now = DateTime.UtcNow;
        bool same = key == _undoKey && (now - _undoAt).TotalSeconds < 1.2;
        _undoKey = key;
        _undoAt = now;
        if (same) return;
        _atelierUndo.Add(AtelierNow());
        if (_atelierUndo.Count > 80) _atelierUndo.RemoveAt(0);
        if (_atelierPanel != null) _atelierPanel.CanUndo = true;
    }

    private void UndoAtelier()
    {
        if (_atelierUndo.Count == 0) return;
        var s = _atelierUndo[^1];
        _atelierUndo.RemoveAt(_atelierUndo.Count - 1);
        _undoKey = null;
        _settings.Atelier = new Dictionary<string, string>(s.Looks);
        _settings.Roundness = s.Roundness;
        _settings.IslandScale = s.Scale;
        _settings.PillExtra = s.Extra;
        _settings.PillClock = s.PillClock;
        _settings.Clock12 = s.Clock12;
        _settings.ClockSeconds = s.Seconds;
        _settings.PillRight = s.PillRight;
        _settings.TabIcons = s.TabIcons;
        if (_settings.Character != s.Character) UseCharacterHere(s.Character);
        AtelierRefresh(all: true);
        if (_atelierPanel == null) return;
        _atelierPanel.CanUndo = _atelierUndo.Count > 0;
        _atelierPanel.ShowPart(_atelierPart, AtelierBody(_atelierPart));
    }

    /// <summary>The chosen part as it came (the creature itself and what the clock shows stay: they are choices, not looks).</summary>
    private void ResetAtelierPart()
    {
        Remember("reset");
        _undoKey = null;
        void Drop(string prefix)
        {
            foreach (var k in _settings.Atelier.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList()) _settings.Atelier.Remove(k);
        }
        switch (_atelierPart)
        {
            case "pill": Drop("pill."); _settings.Roundness = 100; _settings.IslandScale = 100; _settings.PillExtra = 0; break;
            case "clock": Drop("clock."); break;
            case "cover": Drop("cover."); break;
            case "character": Drop("character."); break;
            case "right": _settings.PillRight = "weather"; break;
            case "tabs": Drop("tab."); _settings.TabIcons = "hover"; break;
            case "tiles": Drop("tiles."); break;
        }
        AtelierRefresh(all: true);
        _atelierPanel?.ShowPart(_atelierPart, AtelierBody(_atelierPart));
    }

    private void UseCharacterHere(string id)
    {
        _settings.Character = id;
        Character.Kind = id;
        SetupAura();   // Claude Code lights the island orange
        HighlightCharacter();
    }

    // ================================================================ the panel's settings, part by part

    private UIElement AtelierBody(string id) => id switch
    {
        "clock" => ClockBody(),
        "cover" => CoverBody(),
        "character" => CharacterBody(),
        "right" => RightBody(),
        "tabs" => TabsBody(),
        "tiles" => TilesBody(),
        "outfits" => OutfitsBody(),
        _ => PillBody(),
    };

    private UIElement PillBody() => AtelierStack(
        AtelierSlider(L.T("Скругление углов"), 0, 100, 5, _settings.Roundness, v => $"{v:0}%", "pill.round", v =>
        {
            _settings.Roundness = (int)Math.Round(v);
            ApplyLook();
            _settings.SaveSoon();
        }),
        AtelierSlider(L.T("Размер"), 80, 130, 5, _settings.IslandScale, v => $"{v:0}%", "pill.scale", v =>
        {
            _settings.IslandScale = (int)Math.Round(v);
            ScaleSlider.Value = _settings.IslandScale;
            ApplyIslandScale();
            _settings.SaveSoon();
        }),
        AtelierSlider(L.T("Ширина"), PillExtraMin, PillExtraMax, 2, _settings.PillExtra, v => (v >= 0 ? "+" : "") + v.ToString("0", CultureInfo.CurrentCulture), "pill.extra", v =>
        {
            _settings.PillExtra = (int)Math.Round(v);
            if (_mode == Mode.Compact) MorphTo(PillSize(CompactWidth));
            _settings.SaveSoon();
        }),
        AtelierSlider(L.T("Обводка"), 0, 3, 0.5, LookNum("pill.stroke", 1), v => v < 0.01 ? L.T("нет") : v.ToString("0.#", CultureInfo.CurrentCulture), "pill.stroke",
            v => SetLookNum("pill.stroke", v, 1)),
        AtelierColors(L.T("Цвет обводки"), "pill.strokeColor", "GlassRim"));

    private static (string Id, string Name)[] Weights() =>
        [("Light", L.T("Тонкий")), ("Normal", L.T("Обычный")), ("Medium", L.T("Средний")), ("SemiBold", L.T("Полужирный")), ("Bold", L.T("Жирный")), ("Black", L.T("Сверхжирный"))];

    private const string DefaultClockFormat = "HH:mm · ddd d MMM";

    // ready patterns for the clock's own format (each chip shows how it reads now)
    private static readonly string[] ClockPresets = ["HH:mm", "HH:mm:ss", "ddd HH:mm", "d MMM · HH:mm", "dddd", "HH:mm · dd.MM"];

    private UIElement ClockBody()
    {
        var own = ClockFormatBox();
        own.Visibility = _settings.PillClock == "custom" ? Visibility.Visible : Visibility.Collapsed;
        return AtelierStack(
            AtelierChoice(L.T("Показывает"), [("time", L.T("Время")), ("timedate", L.T("Время и дата")), ("date", L.T("Дата")), ("custom", L.T("Свой формат"))], _settings.PillClock, "clock.show", v =>
            {
                _settings.PillClock = v;
                own.Visibility = v == "custom" ? Visibility.Visible : Visibility.Collapsed;
                AtelierRefresh();
            }),
            own,
            AtelierSwitch(L.T("12-часовой формат времени"), _settings.Clock12, "clock.12", v => { _settings.Clock12 = v; AtelierRefresh(); }),
            AtelierSwitch(L.T("Показывать секунды"), _settings.ClockSeconds, "clock.seconds", v => { _settings.ClockSeconds = v; AtelierRefresh(); }),
            AtelierSwitch(L.T("Двоеточие мигает"), Look("clock.blink") == "1", "clock.blink", v => { SetLook("clock.blink", v ? "1" : ""); AtelierRefresh(); }),
            AtelierSwitch(L.T("Цифры перелистываются"), Look("clock.roll", "1") == "1", "clock.roll", v => { SetLook("clock.roll", v ? "1" : "0"); AtelierRefresh(); }),
            ClockLooks());
    }

    /// <summary>The clock's own pattern: a box for any, and ready ones shown as they read now.</summary>
    private FrameworkElement ClockFormatBox()
    {
        var box = new TextBox { Style = (Style)FindResource("SoftBox"), Height = 30, MaxLength = 80, Text = Look("clock.format", DefaultClockFormat) };
        var ready = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        foreach (var f in ClockPresets)
        {
            var chip = new Button { Style = (Style)FindResource("GhostPill"), Content = DateTime.Now.ToString(f, Loc.Culture), ToolTip = f, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 4, 4) };
            var pattern = f;
            chip.Click += (_, _) => box.Text = pattern;
            ready.Children.Add(chip);
        }
        box.TextChanged += (_, _) =>
        {
            var f = box.Text.Trim();
            Remember("clock.format");
            SetLook("clock.format", f == DefaultClockFormat ? "" : f);
            AtelierRefresh();
        };
        return new StackPanel
        {
            Margin = new Thickness(0, 0, 0, 4),
            Children =
            {
                box, ready, AtelierHint(L.T("HH — часы, mm — минуты, ss — секунды, ddd — день недели, d MMM — число и месяц. Текст в кавычках остаётся как есть.")),
                PillTokenChips(box), AtelierHint(L.T("Живые данные в фигурных скобках обновляются сами. Если сказать нечего (встреч нет), значение пропадает вместе с разделителем.")),
            },
        };
    }

    private UIElement ClockLooks() => AtelierStack(
        AtelierFonts("clock.font"),
        AtelierSlider(L.T("Размер"), 10, 20, 0.5, ClockSize, v => v.ToString("0.#", CultureInfo.CurrentCulture), "clock.size", v => SetLookNum("clock.size", v, 13)),
        AtelierChoice(L.T("Начертание"), Weights(), Look("clock.weight", "SemiBold"), "clock.weight", v =>
        {
            SetLook("clock.weight", v == "SemiBold" ? "" : v);
            AtelierRefresh();
        }, w => new TextBlock { Text = Weights().First(x => x.Id == w).Name, FontWeight = WeightOf(w) }),
        AtelierColors(L.T("Цвет"), "clock.color", "Fg"));

    private UIElement CoverBody() => AtelierStack(
        _lastMedia?.IsPlaying == true ? null : AtelierHint(L.T("Сейчас ничего не играет — на острове показано место обложки.")),
        AtelierChoice(L.T("Форма"), [("square", L.T("Квадрат")), ("rounded", L.T("Скруглённая")), ("circle", L.T("Круг")), ("record", L.T("Пластинка"))],
            Look("cover.shape", "rounded"), "cover.shape", v => { SetLook("cover.shape", v == "rounded" ? "" : v); AtelierRefresh(); }),
        AtelierSlider(L.T("Размер"), 16, 30, 1, LookNum("cover.size", 22), v => v.ToString("0", CultureInfo.CurrentCulture), "cover.size", v => SetLookNum("cover.size", v, 22)),
        AtelierSwitch(L.T("Крутится, пока играет музыка"), Look("cover.spin") == "1", "cover.spin", v => { SetLook("cover.spin", v ? "1" : ""); AtelierRefresh(); }),
        AtelierSwitch(L.T("Акцент — из цвета обложки"), Look("cover.accent") == "1", "cover.accent", v => { SetLook("cover.accent", v ? "1" : ""); AtelierRefresh(); UpdateCoverAccent(); }),
        AtelierHint(L.T("Пока играет музыка, цвет акцента плавно перетекает в цвет обложки, а после — обратно.")));

    private UIElement CharacterBody()
    {
        var cards = new WrapPanel();
        void Paint()
        {
            foreach (Border card in cards.Children)
            {
                if ((string)card.Tag == _settings.Character) card.SetResourceReference(Border.BorderBrushProperty, "Accent");
                else card.BorderBrush = Brushes.Transparent;
            }
        }
        foreach (var (id, name) in Views.CharacterView.All)
        {
            var preview = new Views.CharacterView { Placeholder = true, Kind = id, HorizontalAlignment = HorizontalAlignment.Center };
            var label = new TextBlock { Text = name, FontSize = 10.5, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) };
            label.SetResourceReference(TextBlock.ForegroundProperty, "Fg2");
            var card = new Border
            {
                Width = 78, Padding = new Thickness(4, 6, 4, 5), Margin = new Thickness(0, 0, 6, 6), CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1.5), Cursor = Cursors.Hand, Tag = id, ToolTip = name,
                Child = new StackPanel { Children = { new Border { Height = 30, Child = preview }, label } },
            };
            card.SetResourceReference(Border.BackgroundProperty, "ChipBg");
            card.MouseLeftButtonUp += (_, _) =>
            {
                if (_settings.Character == id) return;
                Remember("character.kind");
                UseCharacterHere(id);
                AtelierRefresh();
                Paint();
            };
            cards.Children.Add(card);
        }
        Paint();
        return AtelierStack(
            AtelierSlider(L.T("Размер"), 60, 160, 5, LookNum("character.size", 100), v => $"{v:0}%", "character.size", v => SetLookNum("character.size", v, 100)),
            AtelierLabeled(L.T("Кто живёт в пилюле"), cards));
    }

    private UIElement RightBody()
    {
        var options = new List<(string, string)> { ("weather", L.T("Погода")) };
        if (BatteryPercent() >= 0) options.Add(("battery", L.T("Батарея")));
        options.Add(("none", L.T("Ничего")));
        return AtelierStack(
            AtelierChoice(L.T("Справа на пилюле"), options.ToArray(), _settings.PillRight, "right.show", v => { _settings.PillRight = v; AtelierRefresh(); }),
            AtelierHint(L.T("Пока играет музыка, здесь пляшут полоски в такт.")));
    }

    private static readonly string[] TabGlyphs =
    [
        "", "", "", "", "", "", "", "", "", "", "", "",
        "", "", "", "", "", "", "", "", "", "", "", "",
        "", "", "", "", "", "",
    ];

    private UIElement TabsBody()
    {
        var tab = Tabs.FirstOrDefault(t => t.Name == _atelierTab) ?? TabHome;
        var iconFont = (FontFamily)FindResource("IconFont");

        var which = new WrapPanel();
        TextBlock? chosenIcon = null, chosenName = null;
        foreach (var t in Tabs.Where(t => t == TabSettings || PageTabs.Contains(t)))
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var mark = new TextBlock { Text = t.Tag as string ?? "", FontFamily = iconFont, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            PaintLook(mark, TextBlock.ForegroundProperty, Look($"tab.{t.Name}.color"), null);
            if (t == tab) chosenIcon = mark;
            row.Children.Add(mark);
            var label = new TextBlock { Text = t.Content as string ?? t.Name, VerticalAlignment = VerticalAlignment.Center };
            if (t == tab) chosenName = label;
            row.Children.Add(label);
            var chip = new RadioButton { Style = (Style)FindResource("Segment"), GroupName = "atelier.tab", Content = row, IsChecked = t == tab, Margin = new Thickness(0, 0, 4, 4) };
            var name = t.Name;
            chip.Checked += (_, _) =>
            {
                _atelierTab = name;
                _atelierPicked = null;
                _atelierPanel?.ShowPart("tabs", TabsBody());
            };
            which.Children.Add(chip);
        }

        string def = _tabGlyphs.GetValueOrDefault(tab.Name, tab.Tag as string ?? ""), now = tab.Tag as string ?? "";
        var glyphs = new WrapPanel();
        foreach (var g in TabGlyphs.Contains(def) ? TabGlyphs : TabGlyphs.Prepend(def))
        {
            var chip = new RadioButton
            {
                Style = (Style)FindResource("Segment"), GroupName = "atelier.glyph", IsChecked = g == now, Margin = new Thickness(0, 0, 3, 3),
                Content = new TextBlock { Text = g, FontFamily = iconFont, FontSize = 15 },
            };
            var glyph = g;
            chip.Checked += (_, _) =>
            {
                Remember("tab.icon");
                SetLook($"tab.{tab.Name}.icon", glyph == def ? "" : glyph);
                AtelierRefresh();
                if (chosenIcon != null) chosenIcon.Text = glyph;
            };
            glyphs.Children.Add(chip);
        }

        var title = new TextBox { Style = (Style)FindResource("SoftBox"), Height = 30, MaxLength = 18, Text = Look($"tab.{tab.Name}.name") };
        title.TextChanged += (_, _) =>
        {
            Remember("tab.name");
            SetLook($"tab.{tab.Name}.name", title.Text.Trim());
            AtelierRefresh();
            if (chosenName != null) chosenName.Text = tab.Content as string ?? tab.Name;
            UpdatePageDots();   // the header's page name
        };

        return AtelierStack(
            AtelierChoice(L.T("Значки в заголовке"), [("hover", L.T("При наведении")), ("always", L.T("Всегда"))], _settings.TabIcons, "tabs.mode", v =>
            {
                _settings.TabIcons = v;
                AtelierRefresh();
            }),
            AtelierLabeled(L.T("Вкладка"), which),
            AtelierLabeled(L.T("Название"), AtelierPlaceholder(title, _tabNames.GetValueOrDefault(tab.Name, tab.Name))),
            AtelierLabeled(L.T("Значок"), glyphs),
            AtelierColors(L.T("Цвет значка"), $"tab.{tab.Name}.color", "Fg2",
                () => { if (chosenIcon != null) PaintLook(chosenIcon, TextBlock.ForegroundProperty, Look($"tab.{tab.Name}.color"), null); }));
    }

    private UIElement TilesBody() => AtelierStack(
        AtelierSlider(L.T("Скругление"), 0, 36, 1, LookNum("tiles.radius", 22), v => v.ToString("0", CultureInfo.CurrentCulture), "tiles.radius", v => SetLookNum("tiles.radius", v, 22)),
        AtelierSlider(L.T("Рамка"), 0, 3, 0.5, LookNum("tiles.border", 1), v => v < 0.01 ? L.T("нет") : v.ToString("0.#", CultureInfo.CurrentCulture), "tiles.border",
            v => SetLookNum("tiles.border", v, 1)),
        AtelierHint(L.T("Плитки на «Главной» можно переставлять: зажмите Ctrl и тяните плитку.")));

    // ================================================================ the panel's controls

    private static StackPanel AtelierStack(params UIElement?[] items)
    {
        var s = new StackPanel();
        foreach (var i in items) if (i != null) s.Children.Add(i);
        return s;
    }

    private TextBlock AtelierHint(string text) =>
        new() { Style = (Style)FindResource("Muted"), Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };

    private StackPanel AtelierLabeled(string label, UIElement content) => new()
    {
        Margin = new Thickness(0, 0, 0, 8),
        Children = { new TextBlock { Style = (Style)FindResource("Caption"), Text = label, Margin = new Thickness(0, 0, 0, 6) }, content },
    };

    private Views.Scrubber AtelierSlider(string label, double min, double max, double step, double value, Func<double, string> show, string key, Action<double> set)
    {
        var s = new Views.Scrubber { Label = label, Format = show, Minimum = min, Maximum = max, Step = step, Value = Math.Clamp(value, min, max), Margin = new Thickness(0, 0, 0, 10) };
        s.ValueChanged += (_, e) => { Remember(key); set(e.NewValue); };
        return s;
    }

    private UIElement AtelierChoice(string label, (string Id, string Name)[] options, string current, string key, Action<string> set, Func<string, object>? content = null)
    {
        var chips = new WrapPanel();
        foreach (var (id, name) in options)
        {
            var chip = new RadioButton { Style = (Style)FindResource("Segment"), GroupName = "atelier." + key, Content = content?.Invoke(id) ?? name, IsChecked = id == current, Margin = new Thickness(0, 0, 4, 4) };
            chip.Checked += (_, _) => { Remember(key); set(id); };
            chips.Children.Add(chip);
        }
        return AtelierLabeled(label, chips);
    }

    private CheckBox AtelierSwitch(string text, bool on, string key, Action<bool> set)
    {
        var c = new CheckBox { Style = (Style)FindResource("Switch"), Content = text, IsChecked = on, Margin = new Thickness(0, 0, 0, 8) };
        c.Click += (_, _) => { Remember(key); set(c.IsChecked == true); };
        return c;
    }

    private static readonly string[] AtelierPalette =
        ["#FFFFFF", "#FF453A", "#FF9F0A", "#FFD60A", "#30D158", "#63E6E2", "#64D2FF", "#0A84FF", "#5E5CE6", "#BF5AF2", "#FF375F", "#AC8E68", "#8E8E93"];

    /// <summary>Colours for one look: as in the theme, the accent, a dozen bright ones, or one of your own (#RRGGBB).</summary>
    private UIElement AtelierColors(string label, string key, string themeKey, Action? changed = null)
    {
        var dots = new WrapPanel();
        var own = new TextBox { Style = (Style)FindResource("SoftBox"), Width = 104, Height = 28, MaxLength = 9 };
        var rim = new SolidColorBrush(Color.FromArgb(0x44, 0xFF, 0xFF, 0xFF));
        rim.Freeze();
        void Paint()
        {
            string now = Look(key);
            foreach (Border dot in dots.Children.OfType<Border>())
            {
                bool on = (string)dot.Tag == now;
                dot.BorderThickness = new Thickness(on ? 2.5 : 1);
                if (on) dot.SetResourceReference(Border.BorderBrushProperty, "Fg");
                else dot.BorderBrush = rim;
            }
        }
        void Add(string value, string tip)
        {
            var dot = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 6, 6), Cursor = Cursors.Hand, ToolTip = tip, Tag = value };
            if (value.Length == 0) dot.SetResourceReference(Border.BackgroundProperty, themeKey);
            else if (value == "accent") dot.SetResourceReference(Border.BackgroundProperty, "Accent");
            else dot.Background = AtelierBrush(value);
            dot.MouseLeftButtonUp += (_, _) =>
            {
                Remember(key);
                SetLook(key, value);
                AtelierRefresh();
                Paint();
                changed?.Invoke();
            };
            dots.Children.Add(dot);
        }
        Add("", L.T("Как в теме"));
        Add("accent", L.T("Цвет акцента"));
        foreach (var c in AtelierPalette) Add(c, c);

        var current = Look(key);
        own.Text = current.StartsWith('#') && !AtelierPalette.Contains(current) ? current : "";
        own.TextChanged += (_, _) =>
        {
            var t = own.Text.Trim();
            if (t.Length > 0 && t[0] != '#') t = "#" + t;
            if (t.Length is not (7 or 9) || AtelierBrush(t) == null) return;
            Remember(key);
            SetLook(key, t.ToUpperInvariant());
            AtelierRefresh();
            Paint();
            changed?.Invoke();
        };
        Paint();
        dots.Children.Add(AtelierPlaceholder(own, "#RRGGBB"));
        return AtelierLabeled(label, dots);
    }

    private static Grid AtelierPlaceholder(TextBox box, string hint)
    {
        var shown = new TextBlock { Text = hint, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), FontSize = 12.5 };
        shown.SetResourceReference(TextBlock.ForegroundProperty, "Fg3");
        void Update() => shown.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        box.TextChanged += (_, _) => Update();
        Update();
        return new Grid { VerticalAlignment = VerticalAlignment.Top, Children = { box, shown } };
    }

    // a few good faces most Windows computers have; the search finds any installed one
    private static readonly string[] AtelierFontPicks =
    [
        "Segoe UI Variable Display", "Bahnschrift", "Cascadia Code", "Consolas", "Georgia", "Cambria", "Palatino Linotype", "Constantia",
        "Corbel", "Candara", "Franklin Gothic Medium", "Trebuchet MS", "Verdana", "Sitka Text", "Ink Free", "Segoe Print", "Segoe Script",
        "Gabriola", "Comic Sans MS", "Impact", "Courier New", "Lucida Console", "Times New Roman", "Arial",
    ];

    private static readonly Lazy<SortedSet<string>> InstalledFonts = new(() =>
        new SortedSet<string>(Fonts.SystemFontFamilies.Select(f => f.Source), StringComparer.OrdinalIgnoreCase));

    /// <summary>Font chips, each in its own face: a good few to start with, any installed one by search.</summary>
    private UIElement AtelierFonts(string key)
    {
        var chips = new WrapPanel();
        var search = new TextBox { Style = (Style)FindResource("SoftBox"), Height = 30 };
        void Fill()
        {
            chips.Children.Clear();
            string q = search.Text.Trim();
            var names = q.Length == 0
                ? AtelierFontPicks.Where(InstalledFonts.Value.Contains).Prepend("")
                : InstalledFonts.Value.Where(n => n.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(40);
            string now = Look(key);
            foreach (var name in names)
            {
                var text = new TextBlock { Text = name.Length == 0 ? L.T("Как у острова") : name, FontSize = 13 };
                if (name.Length > 0) text.FontFamily = new FontFamily(name);
                var chip = new RadioButton { Style = (Style)FindResource("Segment"), GroupName = "atelier." + key, Content = text, IsChecked = name == now, Margin = new Thickness(0, 0, 4, 4) };
                var n = name;
                chip.Checked += (_, _) =>
                {
                    Remember(key);
                    SetLook(key, n);
                    AtelierRefresh();
                };
                chips.Children.Add(chip);
            }
            if (chips.Children.Count == 0) chips.Children.Add(AtelierHint(L.T("Такого шрифта на компьютере нет")));
        }
        search.TextChanged += (_, _) => Fill();
        Fill();
        var find = AtelierPlaceholder(search, L.T("Найти шрифт…"));
        find.Margin = new Thickness(0, 0, 0, 8);
        return AtelierLabeled(L.T("Шрифт"), new StackPanel { Children = { find, chips } });
    }
}
