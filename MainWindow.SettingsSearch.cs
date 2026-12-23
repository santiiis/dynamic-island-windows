using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Settings search: words typed above the pages find any switch, slider, button, hint or tile on all of them (in the
/// language shown); a click opens the page, brings the tile into view and lights its edge for a moment.
/// </summary>
public partial class MainWindow
{
    private TextBox? _settingsFind;
    private ScrollViewer? _foundScroll;
    private StackPanel? _found;

    private void InitSettingsSearch()
    {
        if (_settingsFind != null) return;
        var dock = (DockPanel)SettingsNav.Parent;
        _settingsFind = new TextBox { Style = (Style)FindResource("SoftBox"), Height = 30 };
        var box = AtelierPlaceholder(_settingsFind, L.T("Поиск настроек"));
        box.Margin = new Thickness(0, 0, 0, 8);
        DockPanel.SetDock(box, Dock.Top);
        dock.Children.Insert(dock.Children.IndexOf(SettingsNav), box);

        _found = new StackPanel();
        _foundScroll = new ScrollViewer { Content = _found, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Margin = new Thickness(12, 0, 0, 0), Visibility = Visibility.Collapsed };
        Grid.SetColumn(_foundScroll, 1);
        ((Grid)SettingsScroll.Parent).Children.Add(_foundScroll);

        _settingsFind.TextChanged += (_, _) => FindSettings(_settingsFind.Text);
        _settingsFind.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _settingsFind.Text.Length > 0) { _settingsFind.Text = ""; e.Handled = true; }
            else if (e.Key == Key.Enter && _found.Children.OfType<Button>().FirstOrDefault() is { } first)
            {
                first.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                e.Handled = true;
            }
        };
        SettingsPage.IsVisibleChanged += (_, _) => { if (!SettingsPage.IsVisible && _settingsFind.Text.Length > 0) _settingsFind.Text = ""; };
    }

    private void FindSettings(string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        _found!.Children.Clear();
        bool searching = words.Length > 0;
        _foundScroll!.Visibility = searching ? Visibility.Visible : Visibility.Collapsed;
        SettingsScroll.Visibility = searching ? Visibility.Collapsed : Visibility.Visible;
        if (!searching) return;
        BuildLayoutPage();   // the tiles made in code are found too

        var hits = new List<(FrameworkElement Target, string Text, string Where, int Rank)>();
        var seen = new HashSet<string>();
        for (int i = 0; i < SettingsSections.Children.Count && i < SettingsNav.Children.Count; i++)
        {
            var section = (FrameworkElement)SettingsSections.Children[i];
            string page = ((RadioButton)SettingsNav.Children[i]).Content as string ?? "";
            foreach (var (el, text) in SettingTexts(section))
            {
                if (!words.All(w => text.Contains(w, StringComparison.CurrentCultureIgnoreCase)) || !seen.Add(page + "\n" + text)) continue;
                string caption = TileOf(el) is { } tile ? CaptionOf(tile) : "";
                bool isCaption = caption.Length > 0 && text == caption;
                hits.Add((el, text, caption.Length > 0 && !isCaption ? page + " · " + caption : page, isCaption ? 0 : text.Length > 70 ? 2 : 1));
            }
        }
        foreach (var h in hits.OrderBy(h => h.Rank).ThenBy(h => h.Text.Length).Take(14)) _found.Children.Add(FoundRow(h.Target, h.Text, h.Where));
        if (_found.Children.Count == 0)
            _found.Children.Add(new TextBlock { Style = (Style)FindResource("Muted"), Text = L.T("Ничего не нашлось. Попробуйте другое слово."), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 6, 0, 0) });
    }

    /// <summary>Every text a page shows: labels, switches, buttons, sliders' names, hints — what is collapsed now isn't there.</summary>
    private static IEnumerable<(FrameworkElement El, string Text)> SettingTexts(DependencyObject node)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<FrameworkElement>())
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            string? text = child switch
            {
                TextBlock t => t.Text,
                Views.Scrubber s => s.Label,
                HeaderedContentControl { Header: string h } => h,
                ContentControl { Content: string c } => c,
                _ => null,
            };
            if (text is { Length: > 1 }) yield return (child, text.Trim());
            foreach (var x in SettingTexts(child)) yield return x;
        }
    }

    private Border? TileOf(DependencyObject? e)
    {
        for (; e != null; e = LogicalTreeHelper.GetParent(e) ?? VisualTreeHelperParent(e))
            if (e is Border b && IsTile(b.Style)) return b;
        return null;
    }

    private static DependencyObject? VisualTreeHelperParent(DependencyObject e) =>
        e is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(e) : null;

    private string CaptionOf(Border tile)
    {
        var caption = FindResource("Caption");
        return SettingTexts(tile).Select(x => x.El).OfType<TextBlock>().FirstOrDefault(t => t.Style == caption)?.Text ?? "";
    }

    private Button FoundRow(FrameworkElement target, string text, string where)
    {
        var name = new TextBlock { Text = Shorten(text.Replace('\n', ' '), 90), FontSize = 13, TextWrapping = TextWrapping.Wrap };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
        var place = new TextBlock { Style = (Style)FindResource("Muted"), Text = where, FontSize = 11.5, Margin = new Thickness(0, 2, 0, 0) };
        var lines = new StackPanel { Children = { name, place } };
        var row = new Button
        {
            Style = (Style)FindResource("GhostPill"),
            Content = lines,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(14, 8, 14, 8),
            Margin = new Thickness(0, 0, 0, 6),
        };
        // the pill centres what it holds: the text as wide as the row keeps every result on one left edge
        row.SizeChanged += (_, _) => lines.Width = Math.Max(0, row.ActualWidth - row.Padding.Left - row.Padding.Right - 2);
        row.Click += (_, _) => OpenFound(target);
        return row;
    }

    /// <summary>The page with it opened, its tile in view and lit for a moment.</summary>
    private void OpenFound(FrameworkElement target)
    {
        _settingsFind!.Text = "";
        ShowSettingsPageOf(target);
        Dispatcher.BeginInvoke(() =>
        {
            var tile = (FrameworkElement?)TileOf(target) ?? target;
            // at the top of the page, not just peeking in at its bottom edge
            if (tile.IsDescendantOf(SettingsScroll))
                SettingsScroll.ScrollToVerticalOffset(SettingsScroll.VerticalOffset + tile.TransformToAncestor(SettingsScroll).Transform(new Point()).Y - 4);
            else tile.BringIntoView();
            if (tile is Border b) LightUp(b);
        }, DispatcherPriority.Loaded);
    }

    private void LightUp(Border b)
    {
        var brush = b.ReadLocalValue(Border.BorderBrushProperty);
        var thick = b.ReadLocalValue(Border.BorderThicknessProperty);
        b.SetResourceReference(Border.BorderBrushProperty, "Accent");
        b.BorderThickness = new Thickness(2);
        var back = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1600) };
        back.Tick += (_, _) =>
        {
            back.Stop();
            if (brush == DependencyProperty.UnsetValue || brush is Expression) b.ClearValue(Border.BorderBrushProperty); else b.SetValue(Border.BorderBrushProperty, brush);
            if (thick == DependencyProperty.UnsetValue || thick is Expression) b.ClearValue(Border.BorderThicknessProperty); else b.SetValue(Border.BorderThicknessProperty, thick);
        };
        back.Start();
    }
}
