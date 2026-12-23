using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Services;
using DynamicIsland.Views;

namespace DynamicIsland;

/// <summary>
/// A widget's own look on top of its theme (the widget editor): a picture of your own behind it, how round its
/// corners are, the size and the font of its text, and a glowing edge in a colour of your choice.
/// </summary>
public partial class MainWindow
{
    private static readonly (string Key, string Name, FontFamily? Font)[] WidgetFonts =
    [
        ("", L.T("Обычный"), null),
        ("strict", L.T("Строгий"), new FontFamily("Bahnschrift")),
        ("serif", L.T("С засечками"), new FontFamily("Georgia")),
        ("mono", L.T("Моноширинный"), new FontFamily("Cascadia Mono, Consolas")),
        ("hand", L.T("Рукописный"), new FontFamily("Ink Free, Segoe Print")),
    ];

    private double RadiusOf(string id) => _settings.WidgetRadiusOf.TryGetValue(id, out var r) ? Math.Clamp(r, 6, 44) : WidgetCard.Radius;
    private double TextScaleOf(string id) => _settings.WidgetTextOf.TryGetValue(id, out var s) ? Math.Clamp(s, 0.8, 1.3) : 1;
    private FontFamily? FontOf(string id) => _settings.WidgetFontOf.TryGetValue(id, out var k) ? WidgetFonts.FirstOrDefault(f => f.Key == k).Font : null;
    private Color? EdgeOf(string id) => _settings.WidgetEdgeOf.TryGetValue(id, out var hex) && TryColor(hex, out var c) ? c : null;

    private readonly Dictionary<string, BitmapSource?> _widgetPictures = [];

    /// <summary>The picture chosen for a widget, decoded once at a sensible size (null: none, or the file is gone).</summary>
    private BitmapSource? PictureOf(string id)
    {
        if (!_settings.WidgetPictureOf.TryGetValue(id, out var path) || string.IsNullOrEmpty(path)) return null;
        if (_widgetPictures.TryGetValue(path, out var cached)) return cached;
        BitmapSource? bmp = null;
        try
        {
            if (File.Exists(path))
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.UriSource = new Uri(path);
                bi.DecodePixelWidth = 1100;   // the largest widget is ~520 DIP: sharp at 200 %, never the full photo in memory
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bi.EndInit();
                bi.Freeze();
                bmp = bi;
            }
        }
        catch (Exception e) { Log.Write("widget picture: " + e.Message); }
        return _widgetPictures[path] = bmp;
    }

    /// <summary>The card itself: the picture behind, the corners, the glowing edge.</summary>
    private void ApplyWidgetFrame(string id, DesktopWidgetWindow w)
    {
        w.SetCornerRadius(RadiusOf(id));
        w.SetEdge(EdgeOf(id));
        w.Card.SetPicture(PictureOf(id));
    }

    /// <summary>
    /// The content as built for this widget's text: its size (the content drawn larger or smaller, laid out to fit
    /// the card) and its font (on every text but the icons, again after each refresh, which may add new lines).
    /// </summary>
    private Action DressWidget(string id, Grid view, Grid content, Action update)
    {
        double scale = TextScaleOf(id);
        if (Math.Abs(scale - 1) > 0.01) content.LayoutTransform = new ScaleTransform(scale, scale);
        if (FontOf(id) is not { } font) return update;
        TextElement.SetFontFamily(view, font);
        SetFontDeep(view, font);
        return () => { update(); SetFontDeep(view, font); };
    }

    private static void SetFontDeep(DependencyObject d, FontFamily font)
    {
        if (d is TextBlock t && !ReferenceEquals(t.FontFamily, font) && !IsIconFont(t.FontFamily)) t.FontFamily = font;
        for (int i = 0, n = VisualTreeHelper.GetChildrenCount(d); i < n; i++) SetFontDeep(VisualTreeHelper.GetChild(d, i), font);
    }

    private static bool IsIconFont(FontFamily f) => f.Source.Contains("Icons", StringComparison.OrdinalIgnoreCase) || f.Source.Contains("MDL2", StringComparison.OrdinalIgnoreCase)
                                                   || f.Source.Contains("Symbol", StringComparison.OrdinalIgnoreCase) || f.Source.Contains("Emoji", StringComparison.OrdinalIgnoreCase);

    /// <summary>The content view showing in a widget now (its first child; a view still fading out comes after it).</summary>
    private static Grid? CurrentView(DesktopWidgetWindow w) => w.Host.Children.Count > 0 ? w.Host.Children[0] as Grid : null;

    // ------------------------------------------------------------------ in the widget editor

    /// <summary>The editor's part for the look: picture, corners, text (size and font), glowing edge.</summary>
    private void AddLookEditor(StackPanel stack, string id, Func<string, TextBlock> head)
    {
        var white = Brushes.White;
        Border Chip(string text, bool on, Action click)
        {
            var chip = new Border
            {
                Height = 26, Padding = new Thickness(11, 0, 11, 0), CornerRadius = new CornerRadius(13), Margin = new Thickness(0, 0, 6, 6), Cursor = Cursors.Hand,
                Background = on ? Solid(0xFF, 0xFF, 0xFF, 0x40) : Solid(0xFF, 0xFF, 0xFF, 0x18),
                Child = new TextBlock { Text = text, FontSize = 12, Foreground = white, VerticalAlignment = VerticalAlignment.Center },
            };
            chip.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
            return chip;
        }
        void Refresh() { if (_widgets.TryGetValue(id, out var w)) ApplyWidgetFrame(id, w); _settings.Save(); }
        void Rebuild()
        {
            if (_widgets.TryGetValue(id, out var w) && WidgetKinds.FirstOrDefault(k => k.Id == id) is { } kind) SwapContent(w, id, SizeFor(kind));
            _settings.Save();
            ShowWidgetEditor(id);
        }

        // a picture of your own behind it
        stack.Children.Add(head(L.T("Картинка")));
        var pics = new WrapPanel();
        pics.Children.Add(Chip(L.T("Выбрать картинку…"), false, () =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = L.T("Картинки") + "|*.jpg;*.jpeg;*.png;*.webp;*.bmp;*.gif" };
            if (dlg.ShowDialog() != true) return;
            _settings.WidgetPictureOf[id] = dlg.FileName;
            Refresh();
            ShowWidgetEditor(id);
        }));
        if (_settings.WidgetPictureOf.ContainsKey(id))
            pics.Children.Add(Chip(L.T("Убрать картинку"), false, () => { _settings.WidgetPictureOf.Remove(id); Refresh(); ShowWidgetEditor(id); }));
        stack.Children.Add(pics);

        // corners
        var corners = new Scrubber { Label = L.T("Скругление углов"), Format = v => $"{v:0} px", Minimum = 6, Maximum = 44, Step = 1, Value = RadiusOf(id), Margin = new Thickness(0, 12, 0, 0) };
        corners.ValueChanged += (_, e) =>
        {
            _settings.WidgetRadiusOf[id] = Math.Round(e.NewValue);
            if (_widgets.TryGetValue(id, out var w)) w.SetCornerRadius(RadiusOf(id));
            _settings.SaveSoon();
        };
        stack.Children.Add(corners);

        // text: size (drawn larger or smaller at once), font
        stack.Children.Add(head(L.T("Текст")));
        var size = new Scrubber { Label = L.T("Размер текста"), Format = v => $"{v * 100:0}%", Minimum = 0.8, Maximum = 1.3, Step = 0.05, Value = TextScaleOf(id) };
        size.ValueChanged += (_, e) =>
        {
            _settings.WidgetTextOf[id] = Math.Round(e.NewValue, 2);
            if (_widgets.TryGetValue(id, out var w) && CurrentView(w) is { Children.Count: > 1 } v && v.Children[1] is Grid content)
                content.LayoutTransform = Math.Abs(e.NewValue - 1) < 0.01 ? null : new ScaleTransform(e.NewValue, e.NewValue);
            _settings.SaveSoon();
        };
        stack.Children.Add(size);
        var fonts = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        string ownFont = _settings.WidgetFontOf.GetValueOrDefault(id, "");
        foreach (var (key, name, font) in WidgetFonts)
        {
            var chip = Chip(name, key == ownFont, () =>
            {
                if (key.Length == 0) _settings.WidgetFontOf.Remove(id); else _settings.WidgetFontOf[id] = key;
                Rebuild();
            });
            if (font != null && chip.Child is TextBlock t) t.FontFamily = font;
            fonts.Children.Add(chip);
        }
        stack.Children.Add(fonts);

        // a glowing edge
        stack.Children.Add(head(L.T("Свечение края")));
        var edges = new WrapPanel();
        string ownEdge = _settings.WidgetEdgeOf.GetValueOrDefault(id, "");
        edges.Children.Add(Chip(L.T("Нет"), ownEdge == "", () => { _settings.WidgetEdgeOf.Remove(id); Refresh(); ShowWidgetEditor(id); }));
        foreach (var c in Palette)
        {
            string hex = c.ToString().Substring(3);
            bool on = ownEdge == hex;
            var dot = new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Margin = new Thickness(0, 2, 8, 8), Cursor = Cursors.Hand, Background = new SolidColorBrush(c),
                BorderThickness = new Thickness(on ? 2.5 : 0), BorderBrush = white,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = c, BlurRadius = on ? 12 : 6, ShadowDepth = 0, Opacity = 0.9 },
            };
            dot.MouseLeftButtonUp += (_, e) => { e.Handled = true; _settings.WidgetEdgeOf[id] = hex; Refresh(); ShowWidgetEditor(id); };
            edges.Children.Add(dot);
        }
        stack.Children.Add(edges);
    }
}
