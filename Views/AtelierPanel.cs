using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using DynamicIsland.Services;

namespace DynamicIsland.Views;

/// <summary>
/// The Atelier's panel beside the island: the island's parts in a row (a click on the island picks one too), the
/// chosen part's settings under it, changed live, and undo / reset / done at the bottom. It can be dragged by its
/// top; Esc closes it, Ctrl+Z undoes. The settings themselves are made by the island (it knows them).
/// </summary>
public sealed class AtelierPanel : Window
{
    private readonly WrapPanel _parts = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly ContentControl _body = new();
    private readonly Button _undo, _reset;
    private readonly Dictionary<string, RadioButton> _chips = [];
    private bool _choosing, _hideFromCapture;

    /// <summary>A part was chosen in the row.</summary>
    public event Action<string>? Chosen;
    public event Action? UndoAsked, ResetAsked, DoneAsked;

    public AtelierPanel(IEnumerable<(string Id, string Name)> parts)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        Width = 400;
        Title = "Atoll Atelier";

        var title = new TextBlock { Text = L.T("Ателье"), FontSize = 16, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
        var close = new Button { Style = (Style)FindResource("IconButton"), Width = 30, Height = 30, FontSize = 11, Content = "", ToolTip = L.T("Готово (Esc)") };
        close.Click += (_, _) => DoneAsked?.Invoke();
        var head = new DockPanel { Background = Brushes.Transparent, Cursor = Cursors.SizeAll };
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        head.Children.Add(title);
        head.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource is not Button) { try { DragMove(); } catch (InvalidOperationException) { } } };

        var hint = new TextBlock
        {
            Text = L.T("Нажмите на часть острова или выберите её здесь — всё меняется сразу. Alt+клик по острову открывает Ателье в любой момент."),
            Style = (Style)FindResource("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0),
        };
        foreach (var (id, name) in parts)
        {
            var chip = new RadioButton { Style = (Style)FindResource("Segment"), GroupName = "AtelierParts", Content = name, Margin = new Thickness(0, 0, 4, 4) };
            var key = id;
            chip.Checked += (_, _) => { if (!_choosing) Chosen?.Invoke(key); };
            _chips[id] = chip;
            _parts.Children.Add(chip);
        }
        // no bar (the island has none either): the edge where more is fades out instead
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, MaxHeight = 420, Margin = new Thickness(0, 8, 0, 0), Content = _body };
        scroll.ScrollChanged += (_, _) => FadeEdges(scroll);

        _undo = new Button { Style = (Style)FindResource("GhostPill"), Content = L.T("Отменить"), Padding = new Thickness(12, 6, 12, 6), ToolTip = "Ctrl+Z", IsEnabled = false };
        _undo.Click += (_, _) => UndoAsked?.Invoke();
        _reset = new Button { Style = (Style)FindResource("GhostPill"), Content = L.T("Сбросить"), Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(6, 0, 0, 0) };
        _reset.Click += (_, _) => ResetAsked?.Invoke();
        var done = new Button { Style = (Style)FindResource("AccentPill"), Content = L.T("Готово"), Padding = new Thickness(16, 6, 16, 6) };
        done.Click += (_, _) => DoneAsked?.Invoke();
        var foot = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
        DockPanel.SetDock(done, Dock.Right);
        foot.Children.Add(_undo);
        foot.Children.Add(_reset);
        foot.Children.Add(done);

        var stack = new StackPanel { Children = { head, hint, _parts, scroll, foot } };
        var card = new Border
        {
            CornerRadius = new CornerRadius(24), BorderThickness = new Thickness(1), Padding = new Thickness(16, 12, 16, 14), Margin = new Thickness(12),
            Child = stack, Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.45, Color = Colors.Black },
        };
        // the island's own colour, made solid: a see-through glass theme would leave the settings over a busy desktop
        card.Background = TryFindResource("IslandBg") is SolidColorBrush island
            ? new SolidColorBrush(Color.FromArgb(0xF0, island.Color.R, island.Color.G, island.Color.B))
            : Brushes.Black;
        card.SetResourceReference(Border.BorderBrushProperty, "GlassRim");
        Content = card;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { DoneAsked?.Invoke(); e.Handled = true; }
            else if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control && Keyboard.FocusedElement is not TextBox) { UndoAsked?.Invoke(); e.Handled = true; }
        };
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            Native.SetWindowLong(h, Native.GWL_EXSTYLE, Native.GetWindowLong(h, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW);
            HideFromCapture = _hideFromCapture;
        };
    }

    /// <summary>Left out of screenshots and screen sharing with the island.</summary>
    public bool HideFromCapture
    {
        get => _hideFromCapture;
        set
        {
            _hideFromCapture = value;
            var h = new WindowInteropHelper(this).Handle;
            if (h != IntPtr.Zero) Native.SetWindowDisplayAffinity(h, value ? Native.WDA_EXCLUDEFROMCAPTURE : 0);
        }
    }

    public bool CanUndo { set => _undo.IsEnabled = value; }

    private static void FadeEdges(ScrollViewer s)
    {
        bool before = s.VerticalOffset > 1, more = s.VerticalOffset + s.ViewportHeight < s.ExtentHeight - 1;
        if (!before && !more) { s.OpacityMask = null; return; }
        double f = Math.Min(0.4, 28 / Math.Max(1, s.ActualHeight));
        var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        g.GradientStops.Add(new GradientStop(before ? Colors.Transparent : Colors.Black, 0));
        g.GradientStops.Add(new GradientStop(Colors.Black, f));
        g.GradientStops.Add(new GradientStop(Colors.Black, 1 - f));
        g.GradientStops.Add(new GradientStop(more ? Colors.Transparent : Colors.Black, 1));
        g.Freeze();
        s.OpacityMask = g;
    }

    /// <summary>Shows this part's settings, its chip chosen (without asking for it again).</summary>
    public void ShowPart(string id, UIElement body)
    {
        _choosing = true;
        if (_chips.TryGetValue(id, out var chip)) chip.IsChecked = true;
        _choosing = false;
        _body.Content = body;
    }

    /// <summary>
    /// Beside the island (its box in screen pixels), clear of it even when it opens (as wide as the open island
    /// gets): to its right, else to its left, level with its top (with its bottom on a bottom edge); below it only
    /// on a screen too narrow for that.
    /// </summary>
    public void PlaceBeside(Rect island, double openHalfWidth)
    {
        UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(this);
        var screen = System.Windows.Forms.Screen.FromRectangle(new System.Drawing.Rectangle((int)island.X, (int)island.Y, (int)Math.Max(1, island.Width), (int)Math.Max(1, island.Height))).WorkingArea;
        double w = ActualWidth * dpi.DpiScaleX, h = Math.Max(ActualHeight, 320) * dpi.DpiScaleY;
        double cx = island.Left + island.Width / 2, half = Math.Max(island.Width / 2, openHalfWidth * dpi.DpiScaleX) + 8 * dpi.DpiScaleX;
        double x, y;
        bool low = island.Top + island.Height / 2 > screen.Top + screen.Height / 2;
        if (cx + half + w <= screen.Right || cx - half - w >= screen.Left)
        {
            x = cx + half + w <= screen.Right ? cx + half : cx - half - w;
            y = low ? island.Bottom - h : island.Top;
        }
        else
        {
            x = cx - w / 2;
            y = low ? island.Top - 6 * dpi.DpiScaleY - h : island.Bottom + 6 * dpi.DpiScaleY;
        }
        Left = Math.Clamp(x, screen.Left, Math.Max(screen.Left, screen.Right - w)) / dpi.DpiScaleX;
        Top = Math.Clamp(y, screen.Top, Math.Max(screen.Top, screen.Bottom - h)) / dpi.DpiScaleY;
    }
}
