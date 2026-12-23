using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DynamicIsland.Services;
using DynamicIsland.Views;

namespace DynamicIsland;

/// <summary>
/// The folder widget: apps, shortcuts, files and folders of your own, dropped onto it from Explorer or the desktop
/// (or picked with "Add…"). A click opens one; right click: open, show in its folder, take out of the folder. As
/// many as the shape holds are shown (a small one is a 2×2 of icons, like a folder on a phone); the rest are behind
/// "+N", which opens the widget with all of them.
/// </summary>
public partial class MainWindow
{
    private string FolderName => string.IsNullOrWhiteSpace(_settings.FolderName) ? L.T("Папка") : _settings.FolderName;

    /// <summary>Columns, rows and whether the names show, for a shape (or opened: everything, scrolled).</summary>
    private static (int Cols, int Rows, bool Names, bool Title) FolderGrid(WidgetSize shape) => shape switch
    {
        WidgetSize.Small => (2, 2, false, false),
        WidgetSize.Tall => (2, 4, false, true),
        WidgetSize.Medium => (4, 1, true, true),
        WidgetSize.Large => (4, 3, true, true),
        WidgetSize.Wide => (6, 3, true, true),
        _ => (4, 5, true, true),
    };

    private Action FolderWidget(Grid body, WidgetSize shape, bool open = false)
    {
        var (cols, rows, names, title) = open ? (5, int.MaxValue, true, true) : FolderGrid(shape);
        var stack = new DockPanel { LastChildFill = true };
        if (title)
        {
            var head = Caption("", FolderName, Solid(0xFF, 0xC8, 0x4A));
            head.Margin = new Thickness(0, 0, 0, 8);
            DockPanel.SetDock(head, Dock.Top);
            stack.Children.Add(head);
        }
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = cols, VerticalAlignment = VerticalAlignment.Top };
        FrameworkElement area = grid;
        if (open) area = new ScrollViewer { Content = grid, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        stack.Children.Add(area);
        body.Children.Add(stack);

        // nothing in it yet: where to drop, and a button to pick
        var empty = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Visibility = Visibility.Collapsed };
        var plus = Glyph("", shape == WidgetSize.Small && !open ? 22 : 26, Dim);
        plus.HorizontalAlignment = HorizontalAlignment.Center;
        empty.Children.Add(plus);
        if (shape != WidgetSize.Small || open)
        {
            var hint = W(L.T("Перетащите сюда приложения, ярлыки или папки"), 12.5, null, Dim);
            hint.TextWrapping = TextWrapping.Wrap; hint.TextAlignment = TextAlignment.Center; hint.Margin = new Thickness(0, 8, 0, 8); hint.MaxWidth = 240;
            empty.Children.Add(hint);
            var add = Pill(L.T("Добавить…"), PickForFolder, null, double.NaN, 28);
            add.Padding = new Thickness(14, 0, 14, 0); add.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Children.Add(add);
        }
        var dashed = new Border
        {
            CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1.5), Child = empty, Padding = new Thickness(10),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)) { }, Visibility = Visibility.Collapsed,
        };
        ((SolidColorBrush)dashed.BorderBrush).Freeze();
        dashed.MouseLeftButtonUp += (_, e) => { if (_widgetsEditing) return; e.Handled = true; PickForFolder(); };
        body.Children.Add(dashed);

        string last = "-";
        return () =>
        {
            var apps = _settings.FolderApps.Where(p => AppIndex.IsStoreApp(p) || File.Exists(p) || Directory.Exists(p)).ToList();
            var key = string.Join("|", apps) + "|" + FolderName;
            if (key == last) return;
            last = key;
            grid.Children.Clear();
            bool none = apps.Count == 0;
            dashed.Visibility = none ? Visibility.Visible : Visibility.Collapsed;
            stack.Visibility = none ? Visibility.Collapsed : Visibility.Visible;
            if (none) { empty.Visibility = Visibility.Visible; return; }
            int slots = rows == int.MaxValue ? apps.Count : cols * rows;
            bool more = apps.Count > slots;
            var shown = more ? apps.Take(slots - 1).ToList() : apps;
            double plate = shape == WidgetSize.Small && !open ? 52 : names ? 54 : 52, icon = plate * 0.66;
            foreach (var path in shown) grid.Children.Add(FolderTile(path, plate, icon, names));
            if (more)
            {
                var n = new Border { Width = plate, Height = plate, CornerRadius = new CornerRadius(plate * 0.27), HorizontalAlignment = HorizontalAlignment.Center };
                n.SetResourceReference(Border.BackgroundProperty, "WFill");
                n.Child = W("+" + (apps.Count - shown.Count), plate * 0.34, FontWeights.SemiBold);
                ((TextBlock)n.Child).HorizontalAlignment = HorizontalAlignment.Center; ((TextBlock)n.Child).VerticalAlignment = VerticalAlignment.Center;
                var press = WKey(n, Brushes.Transparent, null, () => ExpandWidget("folder"), plate + 12, plate + (names ? 22 : 8), plate * 0.27, name: L.T("Все"));
                grid.Children.Add(press);
            }
        };
    }

    /// <summary>One thing in the folder: its icon on a plate, its name under it; click opens it, right click for more.</summary>
    private FrameworkElement FolderTile(string path, double plate, double icon, bool names)
    {
        string name = AppIndex.IsStoreApp(path) ? path : Directory.Exists(path) ? new DirectoryInfo(path).Name : Path.GetFileNameWithoutExtension(path);
        var img = new Image { Width = icon, Height = icon, Source = ShellIcons.Get(path, 64) };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        var face = new Border { Width = plate, Height = plate, CornerRadius = new CornerRadius(plate * 0.27), Child = img, HorizontalAlignment = HorizontalAlignment.Center };
        face.SetResourceReference(Border.BackgroundProperty, "WFill");
        var tile = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        tile.Children.Add(face);
        if (names)
        {
            var n = W(name, 10.5, null, Dim);
            n.HorizontalAlignment = HorizontalAlignment.Center; n.TextAlignment = TextAlignment.Center; n.MaxWidth = plate + 14; n.Margin = new Thickness(0, 4, 0, 0);
            tile.Children.Add(n);
        }
        var press = WKey(tile, Brushes.Transparent, null, () => AppIndex.Launch(path), plate + 14, plate + (names ? 24 : 10), plate * 0.27, name: name);
        press.ToolTip = name;
        press.Margin = new Thickness(0, 0, 0, names ? 6 : 4);
        var menu = new ContextMenu();
        MenuItem Item(string header, Action click) { var mi = new MenuItem { Header = header }; mi.Click += (_, _) => click(); return mi; }
        menu.Items.Add(Item(L.T("Открыть"), () => AppIndex.Launch(path)));
        if (!AppIndex.IsStoreApp(path))
            menu.Items.Add(Item(L.T("Показать в папке"), () =>
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }); }
                catch (Exception e) { Log.Write("folder widget: show: " + e.Message); }
            }));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(L.T("Убрать из папки"), () => { _settings.FolderApps.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)); _settings.Save(); RefreshFolder(); }));
        press.ContextMenu = menu;
        press.MouseRightButtonUp += (_, e) => { e.Handled = true; menu.PlacementTarget = press; menu.IsOpen = true; };
        return press;
    }

    /// <summary>"Add…": apps, shortcuts or any files, several at once.</summary>
    private void PickForFolder()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Multiselect = true, DereferenceLinks = false,
            Filter = L.T("Приложения и ярлыки") + "|*.exe;*.lnk;*.url;*.appref-ms|" + L.T("Все файлы") + "|*.*",
        };
        if (dlg.ShowDialog() == true) AddToFolder(dlg.FileNames);
    }

    /// <summary>Into the folder (each once, in the order given); the widget shows them at once.</summary>
    private void AddToFolder(IEnumerable<string> paths)
    {
        int added = 0;
        foreach (var p in paths)
        {
            if (string.IsNullOrWhiteSpace(p) || _settings.FolderApps.Contains(p, StringComparer.OrdinalIgnoreCase)) continue;
            _settings.FolderApps.Add(p);
            added++;
        }
        if (added == 0) return;
        _settings.Save();
        Log.Write($"folder widget: {added} added, {_settings.FolderApps.Count} in all");
        RefreshFolder();
    }

    /// <summary>The folder widget (and the opened one) drawn again now, not at the next tick.</summary>
    private void RefreshFolder()
    {
        if (_widgetUpdaters.TryGetValue("folder", out var u)) try { u(); } catch (Exception e) { Log.Write("folder widget: " + e.Message); }
        if (_openWidgets.TryGetValue("folder", out var o)) try { o.Update(); } catch (Exception e) { Log.Write("folder widget: " + e.Message); }
    }

    /// <summary>The folder widget's window takes files dropped on it (from Explorer, the desktop, the Start menu).</summary>
    private void MakeFolderDropTarget(DesktopWidgetWindow w)
    {
        w.AllowDrop = true;
        void Over(object s, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None;
            e.Handled = true;
        }
        w.DragEnter += (s, e) => { Over(s, e); if (e.Effects != DragDropEffects.None) w.Card.Hover(true, e.GetPosition(w.Card.Card)); };
        w.DragOver += Over;
        w.DragLeave += (_, _) => w.Card.Hover(false, null);
        w.Drop += (_, e) =>
        {
            w.Card.Hover(false, null);
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files) AddToFolder(files);
            e.Handled = true;
        };
    }

    /// <summary>The folder's options in the widget editor: its name, add, empty it.</summary>
    private FrameworkElement FolderOptions()
    {
        var white = Brushes.White;
        var s = new StackPanel();
        var name = new TextBox { Text = _settings.FolderName, Style = (Style)FindResource("SoftBox"), Height = 30, Margin = new Thickness(0, 0, 0, 8), ToolTip = L.T("Название папки") };
        name.LostFocus += (_, _) => { _settings.FolderName = name.Text.Trim(); _settings.Save(); if (_widgets.TryGetValue("folder", out var w) && WidgetKinds.FirstOrDefault(k => k.Id == "folder") is { } kind) SwapContent(w, "folder", SizeFor(kind)); };
        name.KeyDown += (_, e) => { if (e.Key == Key.Enter) Keyboard.ClearFocus(); };
        s.Children.Add(new TextBlock { Text = L.T("Название папки"), FontSize = 12, Foreground = new SolidColorBrush(Color.FromArgb(0xA8, 0xFF, 0xFF, 0xFF)), Margin = new Thickness(2, 0, 0, 4) });
        s.Children.Add(name);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var add = WKey(W(L.T("Добавить…"), 13, FontWeights.SemiBold, white), Solid(0xFF, 0xFF, 0xFF, 0x26), null, PickForFolder, double.NaN, 32, 16, evenWhenEditing: true);
        add.Padding = new Thickness(14, 0, 14, 0); add.Margin = new Thickness(0, 0, 8, 0);
        var clear = WKey(W(L.T("Очистить папку"), 13, FontWeights.SemiBold, Solid(0xFF, 0x6B, 0x60)), Solid(0xFF, 0x45, 0x3A, 0x26), null,
                         () => { _settings.FolderApps.Clear(); _settings.Save(); RefreshFolder(); }, double.NaN, 32, 16, evenWhenEditing: true);
        clear.Padding = new Thickness(14, 0, 14, 0);
        row.Children.Add(add); row.Children.Add(clear);
        s.Children.Add(row);
        return s;
    }
}
