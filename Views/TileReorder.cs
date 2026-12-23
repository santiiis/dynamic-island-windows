using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DynamicIsland.Views;

/// <summary>
/// Hold Ctrl and drag a tile to put it elsewhere among its neighbours: the tile follows the cursor, the others make
/// room as it passes them, and the new order is kept. Without Ctrl nothing changes (clicks, drags of the island).
/// A tile inside a tile (a button in a row of buttons) is moved among its own neighbours; grabbed between them, the
/// whole row moves. A panel's tiles are told apart by their Uid, else their Name.
/// </summary>
public sealed class TileReorder
{
    private static readonly List<WeakReference<Panel>> Panels = [];

    private readonly Panel _panel;
    private readonly Action _saved;
    private readonly Func<UIElement, UIElement, bool>? _can;
    private readonly Func<UIElement, UIElement, bool>? _move;
    private readonly TranslateTransform _follow = new();
    private UIElement? _held;
    private Point _grab;
    private Transform? _was;
    private double _wasOpacity;
    private bool _moved;

    /// <summary>
    /// Lets this panel's tiles be moved. <paramref name="saved"/>: the order changed (save it). <paramref name="can"/>:
    /// whether the held tile may take the other's place. <paramref name="move"/>: moves it the panel's own way (a grid's
    /// columns), true when it did.
    /// </summary>
    public static void Attach(Panel panel, Action saved, Func<UIElement, UIElement, bool>? can = null, Func<UIElement, UIElement, bool>? move = null)
        => _ = new TileReorder(panel, saved, can, move);

    private TileReorder(Panel panel, Action saved, Func<UIElement, UIElement, bool>? can, Func<UIElement, UIElement, bool>? move)
    {
        _panel = panel;
        _saved = saved;
        _can = can;
        _move = move;
        Panels.Add(new WeakReference<Panel>(panel));
        panel.PreviewMouseLeftButtonDown += Down;
        panel.PreviewMouseMove += Move;
        panel.PreviewMouseLeftButtonUp += (_, e) => { if (_held != null) { e.Handled = true; Drop(); } };
        panel.LostMouseCapture += (_, _) => Drop();
    }

    public static string KeyOf(UIElement e) => e.Uid is { Length: > 0 } uid ? uid : (e as FrameworkElement)?.Name ?? "";

    /// <summary>The keys of a panel's tiles, in order.</summary>
    public static List<string> Order(Panel panel) => panel.Children.Cast<UIElement>().Select(KeyOf).Where(k => k.Length > 0).ToList();

    /// <summary>Puts a panel's tiles in a kept order (tiles it doesn't name keep their places after those it does).</summary>
    public static void Apply(Panel panel, List<string>? order)
    {
        if (order == null || order.Count == 0) return;
        var children = panel.Children.Cast<UIElement>().ToList();
        var sorted = children.Select((c, i) => (c, i, at: order.IndexOf(KeyOf(c)) is var k && k >= 0 ? k : order.Count + i)).OrderBy(x => x.at).Select(x => x.c).ToList();
        if (sorted.SequenceEqual(children)) return;
        panel.Children.Clear();
        foreach (var c in sorted) panel.Children.Add(c);
    }

    /// <summary>The panel a press belongs to: the nearest one of these whose tile holds what was pressed.</summary>
    private static Panel? Owner(DependencyObject? source)
    {
        DependencyObject? child = null;
        for (var d = source; d != null; child = d, d = Parent(d))
            if (d is Panel p && child is UIElement c && p.Children.Contains(c) && Panels.Any(w => w.TryGetTarget(out var x) && x == p)) return p;
        return null;
    }

    private static DependencyObject? Parent(DependencyObject d) => d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);

    private UIElement? TileOf(DependencyObject? source)
    {
        DependencyObject? child = null;
        for (var d = source; d != null; child = d, d = Parent(d))
            if (d == _panel) return child as UIElement;
        return null;
    }

    private void Down(object sender, MouseButtonEventArgs e)
    {
        // the key itself, not WPF's idea of it: the island is never the active window, its keyboard state may be old
        if (!DynamicIsland.Services.Native.KeyDown(0x11) || _held != null) return;   // VK_CONTROL
        var source = e.OriginalSource as DependencyObject;
        if (Owner(source) != _panel || TileOf(source) is not { } tile || tile.Visibility != Visibility.Visible) return;
        _held = tile;
        _grab = e.GetPosition(tile);
        _was = tile.RenderTransform;
        _wasOpacity = tile.Opacity;
        _follow.X = _follow.Y = 0;
        tile.RenderTransform = _follow;
        tile.Opacity = Math.Min(_wasOpacity, 0.88);
        Panel.SetZIndex(tile, 100);
        _moved = false;
        _panel.CaptureMouse();
        e.Handled = true;   // not a click, not a drag of the island
    }

    private void Move(object sender, MouseEventArgs e)
    {
        if (_held is not { } held) return;
        e.Handled = true;
        var p = e.GetPosition(_panel);
        foreach (UIElement other in _panel.Children)
        {
            if (other == held || other.Visibility != Visibility.Visible || !Slot(other).Contains(p)) continue;
            if (_can != null && !_can(held, other)) break;
            if (_move?.Invoke(held, other) != true)
            {
                int to = _panel.Children.IndexOf(other);
                _panel.Children.Remove(held);
                _panel.Children.Insert(to, held);
            }
            _moved = true;
            _panel.UpdateLayout();
            break;
        }
        // the tile follows the cursor from wherever its place is now
        var slot = Slot(held);
        _follow.X = p.X - _grab.X - slot.X;
        _follow.Y = p.Y - _grab.Y - slot.Y;
    }

    /// <summary>Where a tile's place is in the panel (without its following the cursor).</summary>
    private Rect Slot(UIElement tile) => new((Point)VisualTreeHelper.GetOffset(tile), tile.RenderSize);

    private void Drop()
    {
        if (_held is not { } held) return;
        _held = null;
        held.RenderTransform = _was;
        held.Opacity = _wasOpacity;
        Panel.SetZIndex(held, 0);
        if (_panel.IsMouseCaptured) _panel.ReleaseMouseCapture();
        if (_moved) _saved();
    }
}
