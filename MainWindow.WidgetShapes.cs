using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DynamicIsland.Services;
using DynamicIsland.Views;

namespace DynamicIsland;

/// <summary>
/// The six shapes of a widget, counted in small widgets (one small widget is a square of 2×2 grid cells): 1×1,
/// 2×1 across, 1×2 tall, 2×2, 3×2 across, 2×3 tall. Every widget takes every shape; its content is laid out by the
/// nearest of its three designs (small, medium, large) and fills the rest. A new shape is taken in the same
/// window: the card springs to it while the old content fades and the new one grows in, as when a widget opens.
/// </summary>
public partial class MainWindow
{
    /// <summary>The shapes in the order they are offered.</summary>
    private static readonly WidgetSize[] Shapes = [WidgetSize.Small, WidgetSize.Medium, WidgetSize.Tall, WidgetSize.Large, WidgetSize.Wide, WidgetSize.Grand];

    /// <summary>The design a shape is built from: a tall 1×2 from the small one, 3×2 and 2×3 from the large one.</summary>
    private static WidgetSize LayoutOf(WidgetSize s) => s switch
    {
        WidgetSize.Small or WidgetSize.Tall => WidgetSize.Small,
        WidgetSize.Medium => WidgetSize.Medium,
        _ => WidgetSize.Large,
    };

    /// <summary>Its size in small widgets, across × down ("2×1").</summary>
    private static string SizeLabel(WidgetSize s) => s switch
    {
        WidgetSize.Small => "1×1", WidgetSize.Medium => "2×1", WidgetSize.Tall => "1×2",
        WidgetSize.Large => "2×2", WidgetSize.Wide => "3×2", _ => "2×3",
    };

    /// <summary>The shape a widget is being built in right now (the builders that care read it; the rest go by <see cref="_buildSize"/>).</summary>
    private WidgetSize _buildShape = WidgetSize.Medium;

    /// <summary>The shapes a widget was designed in (the others are made from these).</summary>
    private static string NativeSizes(string id) => id switch
    {
        "music" or "weather" or "photos" or "notes" or "system" or "breathe" => "SML",
        "clock" => "SL", "calendar" or "sun" => "SM", "month" or "worldclock" => "ML",
        "todo" or "reminders" or "clipboard" or "launcher" or "top" => "ML",
        "calc" => "L", "folder" => "SMTLWG",
        _ => "SM",
    };

    /// <summary>
    /// Widgets that show one thing (a dial, a number, a picture): in a shape they weren't designed for, their nearest
    /// design is drawn larger to fill it, instead of being stretched with emptiness in the middle. The lists (to-do,
    /// clipboard, cities…) stretch instead: a bigger card shows more of them.
    /// </summary>
    private static readonly HashSet<string> ZoomWidgets =
        ["clock", "calendar", "sun", "countdown", "timer", "stopwatch", "focus", "cpu", "gpu", "ram", "net", "battery", "water", "moon", "tree", "calc", "month"];

    /// <summary>The design a widget is drawn from, larger or smaller, in this shape (null: built for the shape itself).</summary>
    private static WidgetSize? ZoomFrom(string id, WidgetSize shape)
    {
        var natives = NativeSizes(id);
        if (!ZoomWidgets.Contains(id) || natives.Contains(Letter(shape))) return null;
        if (id == "month" && shape is WidgetSize.Small or WidgetSize.Tall) return null;   // a small month of its own
        var (cw, ch) = SizeOf(shape);
        WidgetSize best = FromLetter(natives[0]); double area = 0;
        foreach (var c in natives)
        {
            var (nw, nh) = SizeOf(FromLetter(c));
            double k = Math.Min(cw / nw, ch / nh), a = nw * k * nh * k;
            if (a > area + 1) { area = a; best = FromLetter(c); }
        }
        return best;
    }

    /// <summary>
    /// The view for a widget in a shape: the card's size; for a zoomed one, its content laid out at the design's
    /// size and drawn to fit (the colour layer still fills the whole card). Returns what the builder builds as.
    /// </summary>
    private (Grid View, Grid Content, Border Wash, WidgetSize Build) ShapedView(string id, WidgetSize shape)
    {
        var (cw, ch) = SizeOf(shape);
        var (view, content, wash) = NewWidgetView();
        view.Width = cw; view.Height = ch;
        view.HorizontalAlignment = HorizontalAlignment.Left; view.VerticalAlignment = VerticalAlignment.Top;
        if (ZoomFrom(id, shape) is not { } native) return (view, content, wash, shape);
        var (nw, nh) = SizeOf(native);
        view.Children.Remove(content);
        var m = content.Margin;
        content.Margin = new Thickness(0);
        content.Width = nw - m.Left - m.Right; content.Height = nh - m.Top - m.Bottom;
        view.Children.Add(new Viewbox { Stretch = Stretch.Uniform, Child = content, Margin = m });
        return (view, content, wash, native);
    }

    /// <summary>
    /// A new shape for a widget. The card springs to it from where it is, the content changes over (see
    /// <see cref="SwapContent"/>). live: its corner is being dragged — it follows the hand, stretched a little
    /// towards it, and its neighbours wait; let go, it lands on the grid and they make room.
    /// </summary>
    private void ResizeWidget(string id, WidgetSize size, bool live = false, Vector stretch = default)
    {
        if (!_widgets.TryGetValue(id, out var w) || _openWidgets.ContainsKey(id)) return;
        var kind = WidgetKinds.FirstOrDefault(k => k.Id == id);
        if (kind == null) return;
        if (SizeFor(kind) != size)
        {
            _settings.WidgetSizeOf[id] = Letter(size).ToString();
            SwapContent(w, id, size);
        }
        var (cw, ch) = SizeOf(size);
        double x = w.CardX, y = w.CardY;
        if (_settings.WidgetPlaces.TryGetValue(id, out var at) && at.Length == 2) { x = at[0]; y = at[1]; }
        if (live) { w.Spring.To(new Rect(x, y, Math.Max(60, cw + stretch.X), Math.Max(60, ch + stretch.Y))); return; }
        Land(w, new Rect(x, y, cw, ch), glide: true);
    }

    /// <summary>
    /// The widget's content built again for a shape, in its own window: the new view comes in under the old one
    /// (fading in, growing from 94 %), the old one fades out and is let go.
    /// </summary>
    private void SwapContent(DesktopWidgetWindow w, string id, WidgetSize size)
    {
        var (view, content, wash, build) = ShapedView(id, size);
        _buildSize = LayoutOf(build); _buildShape = build; _buildAccent = AccentOf(id);
        Action update;
        try { update = BuildWidget(id, content, wash); }
        catch (Exception e) { Log.Write($"widget {id} build ({SizeLabel(size)}): {e}"); return; }
        finally { _buildAccent = null; }
        update = DressWidget(id, view, content, update);

        // a swap that hasn't finished yet: its leftovers go now
        while (w.Host.Children.Count > 1) w.Host.Children.RemoveAt(1);
        var old = w.Host.Children.Count > 0 ? w.Host.Children[0] as FrameworkElement : null;
        w.Host.Children.Insert(0, view);   // under the old one, which fades away over it
        _widgetUpdaters[id] = update;
        try { update(); } catch (Exception e) { Log.Write($"widget {id} update: {e.Message}"); }

        if (Motion.Reduced) { if (old != null) w.Host.Children.Remove(old); return; }
        view.Opacity = 0;
        view.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { BeginTime = TimeSpan.FromMilliseconds(70) });
        var grow = new ScaleTransform(0.94, 0.94);
        view.RenderTransformOrigin = new Point(0, 0);
        view.RenderTransform = grow;
        var settle = new DoubleAnimation(0.94, 1, TimeSpan.FromMilliseconds(440)) { EasingFunction = new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut } };
        grow.BeginAnimation(ScaleTransform.ScaleXProperty, settle); grow.BeginAnimation(ScaleTransform.ScaleYProperty, settle);
        if (old == null) return;
        old.IsHitTestVisible = false;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(150));
        fade.Completed += (_, _) => w.Host.Children.Remove(old);
        old.BeginAnimation(OpacityProperty, fade);
    }

    // ------------------------------------------------------------------ resizing by the corner

    private WidgetSize? _resizeTo;

    /// <summary>
    /// The corner is dragged: the widget takes the nearest shape as the hand gets to it (its content changes
    /// over on the spot) and stretches a little after the hand in between; the place it would land lights up.
    /// </summary>
    private void ResizingWidget(DesktopWidgetWindow w, Point cursor)
    {
        var kind = WidgetKinds.First(k => k.Id == w.Id);
        var shapes = SizesOf(kind).Select(FromLetter).ToList();
        if (shapes.Count < 2) return;
        double x = w.CardX, y = w.CardY;
        if (_settings.WidgetPlaces.TryGetValue(w.Id, out var at) && at.Length == 2) { x = at[0]; y = at[1]; }
        var want = new Size(Math.Max(1, cursor.X - x), Math.Max(1, cursor.Y - y));
        var sizes = shapes.Select(s => { var (sw, sh) = SizeOf(s); return new Size(sw, sh); }).ToList();
        int i = GridLayout.NearestSize(want, sizes);
        _resizeTo = shapes[i];
        // a rubber band: a fifth of the way to the hand, never more than 28 px
        var stretch = new Vector(Math.Clamp((want.Width - sizes[i].Width) * 0.2, -28, 28), Math.Clamp((want.Height - sizes[i].Height) * 0.2, -28, 28));
        ResizeWidget(w.Id, shapes[i], live: true, stretch);
        ShowGridGhost(SnapRect(new Rect(x, y, sizes[i].Width, sizes[i].Height)));
    }

    /// <summary>Let go: it lands in the shape it took (the stretch springs back), its neighbours make room.</summary>
    private void ResizedWidget(DesktopWidgetWindow w)
    {
        ShowGridGhost(null);
        var to = _resizeTo;
        _resizeTo = null;
        var kind = WidgetKinds.First(k => k.Id == w.Id);
        ResizeWidget(w.Id, to ?? SizeFor(kind));
        _settings.Save();
    }

    // ------------------------------------------------------------------ the small month and world clock

    /// <summary>A day's name over a month's column: "Пн", "Вт" (one letter told Monday from Friday by place only), "Mo", "一".</summary>
    private static string DayHead(DayOfWeek d)
    {
        var n = Loc.Culture.DateTimeFormat.GetShortestDayName(d);
        if (n.Length > 2) n = n[..2];
        return n.Length == 0 ? n : char.ToUpper(n[0], Loc.Culture) + n[1..];
    }

    /// <summary>
    /// The month on a small card: its name, the days in a 7-column grid with today in red; 1×2 adds what is on today
    /// and the next days under it.
    /// </summary>
    private Action MonthSmall(Grid body, bool tall)
    {
        var red = Solid(0xFF, 0x45, 0x3A);
        var s = new StackPanel();
        var title = W("", 12.5, FontWeights.SemiBold, red);
        s.Children.Add(title);
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 7, Margin = new Thickness(-2, 5, -2, 0) };
        s.Children.Add(grid);
        var events = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        if (tall) s.Children.Add(events);
        body.Children.Add(s);
        string built = "";
        return () =>
        {
            var today = DateTime.Today;
            var key = today.ToString("d") + (tall ? string.Join(",", _calendar.Upcoming(7).Take(4).Select(e => e.Start.Ticks + e.Title)) : "");
            if (key == built) return;
            built = key;
            title.Text = today.ToString("MMMM", Loc.Culture).ToUpper(Loc.Culture);
            grid.Children.Clear();
            var monday = new DateTime(2024, 1, 1);   // a Monday: the week starts on Monday, as on the island's calendar
            for (int i = 0; i < 7; i++)
            {
                var d = W(DayHead(monday.AddDays(i).DayOfWeek), 8.5, FontWeights.SemiBold, Dim);
                d.HorizontalAlignment = HorizontalAlignment.Center; d.Margin = new Thickness(0, 0, 0, 2);
                grid.Children.Add(d);
            }
            var first = new DateTime(today.Year, today.Month, 1);
            for (int i = 0; i < ((int)first.DayOfWeek + 6) % 7; i++) grid.Children.Add(new Border());
            for (int day = 1; day <= DateTime.DaysInMonth(today.Year, today.Month); day++)
            {
                var t = W(day.ToString(), 9.5, day == today.Day ? FontWeights.Bold : FontWeights.Normal, day == today.Day ? Brushes.White : null);
                t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center;
                if (day == today.Day) grid.Children.Add(new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Background = red, Child = t });
                else grid.Children.Add(new Border { Height = 16, Child = t });
            }
            if (!tall) return;
            events.Children.Clear();
            var items = _calendar.Upcoming(7).Take(4).ToList();
            if (items.Count == 0) { events.Children.Add(W(L.T("Нет событий"), 12, null, Dim)); return; }
            foreach (var e in items)
            {
                var row = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
                row.Children.Add(W(e.Title, 12, FontWeights.SemiBold));
                row.Children.Add(W(e.AllDay ? e.Start.ToString("d MMM", Loc.Culture) : e.Start.ToString("d MMM, HH:mm", Loc.Culture), 10.5, null, Dim));
                events.Children.Add(row);
            }
        };
    }

    /// <summary>Cities on a small card: under each other, the name and how far from here, the time beside it.</summary>
    private Action WorldClockSmall(Grid body, int count)
    {
        var stack = new StackPanel();
        var cells = new List<(TextBlock Time, TextBlock Diff, TimeZoneInfo? Zone)>();
        foreach (var (name, zone) in ChosenCities().Take(count))
        {
            TimeZoneInfo? tz = null;
            try { tz = TimeZoneInfo.FindSystemTimeZoneById(zone); } catch { /* unknown time zone: local time */ }
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, count > 2 ? 14 : 10) };
            var time = W("", 19, FontWeights.Light, null, big: true);
            time.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(time, Dock.Right);
            row.Children.Add(time);
            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(W(L.T(name), 12.5, FontWeights.SemiBold));
            var diff = W("", 10, null, Dim);
            left.Children.Add(diff);
            row.Children.Add(left);
            stack.Children.Add(row);
            cells.Add((time, diff, tz));
        }
        body.Children.Add(stack);
        return () =>
        {
            var now = DateTime.Now;
            foreach (var (time, diff, tz) in cells)
            {
                if (tz == null) { time.Text = "—"; continue; }
                var t = TimeZoneInfo.ConvertTime(now, tz);
                time.Text = t.ToString("HH:mm");
                int h = (int)Math.Round((t - now).TotalHours);
                diff.Text = (t.Date > now.Date ? L.T("Завтра") : t.Date < now.Date ? L.T("Вчера") : L.T("Сегодня")) + (h == 0 ? "" : $", {(h > 0 ? "+" : "")}{h} {L.T("ч")}");
            }
        };
    }
}
