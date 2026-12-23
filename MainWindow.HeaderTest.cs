#if DEBUG
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Services;

namespace DynamicIsland;

public partial class MainWindow
{
    /// <summary>
    /// Test (--run headertest dir, with --cover): the tab icons stop short of the header's right side (the character,
    /// the menu button, the clock) on every page but the chat (it would load the real chat), with a long tab name too;
    /// with nothing beside the clock they are left as they are. Pictures of the header only to dir.
    /// </summary>
    private async Task RunHeaderTestAsync(string dir)
    {
        Settings.ReadOnly = true;
        Directory.CreateDirectory(dir);
        int fails = 0;
        void Check(string what, bool ok) { if (!ok) fails++; Log.Write($"headertest: {what} -> {(ok ? "ok" : "FAIL")}"); }
        Island.IsHitTestVisible = false;
        _settings.ExpandOnHover = false;
        NoClickOutside = true;
        await Task.Delay(3000);
        var (character, menu, icons) = (_settings.Character, _settings.MenuButton, _settings.TabIcons);
        try
        {
            if (_settings.Character == "none") _settings.Character = "eyes";
            _settings.MenuButton = true;
            ApplyLook();
            _settings.TabIcons = "always";
            ApplyTabIconsMode();
            TabHome.IsChecked = true;
            _pinnedOpen = true;
            Expand();
            await Task.Delay(1500);

            double Gap()
            {
                UpdateLayout();
                var last = PageTabs[^1];
                return HeaderRight.TranslatePoint(new Point(0, 0), ExpandedView).X - last.TranslatePoint(new Point(last.ActualWidth, 0), ExpandedView).X;
            }
            bool Named() => PageTabs.FirstOrDefault(t => t.IsChecked == true) is { } c && c.Template?.FindName("Label", c) is UIElement { IsVisible: true };
            bool Squeezed() => AllPageTabs.Any(t => t.Template?.FindName("Pad", t) is Border b && b.ReadLocalValue(Border.PaddingProperty) != DependencyProperty.UnsetValue);
            string State() => $"page {CurrentPage.Width:0}, gap {Gap():0} px, {(Squeezed() ? "closed up" : "as they were")}, name {(Named() ? "shown" : "dropped")}";

            Check($"the character and the menu button are out ({MenuBuddy.Visibility}, {MenuButton.Visibility})", MenuBuddy.IsVisible && MenuButton.IsVisible);
            foreach (var tab in PageTabs.Append(TabSettings).Where(t => t != TabChat).ToList())
            {
                tab.IsChecked = true;
                await Task.Delay(1100);
                Check($"{tab.Content}: {State()}", Gap() >= 6 && Math.Abs(ExpandedView.ActualWidth - CurrentPage.Width) < 2);
                if (tab == TabHome) SnapHeader(dir, "header-home");
                if (tab == TabCalendar) SnapHeader(dir, "header-calendar");
            }

            TabHome.IsChecked = true;
            await Task.Delay(1100);
            _settings.Atelier.TryGetValue("tab.TabHome.name", out var own);
            _settings.Atelier["tab.TabHome.name"] = "Моя главная страница";
            ApplyAtelier();
            await Task.Delay(500);
            Check($"a long name (Atelier): {State()}", Gap() >= 6 && !Named());
            SnapHeader(dir, "header-long-name");
            if (own == null) _settings.Atelier.Remove("tab.TabHome.name"); else _settings.Atelier["tab.TabHome.name"] = own;
            ApplyAtelier();
            await Task.Delay(500);
            Check($"its own name back: {State()}", Gap() >= 6 && Named());

            // the island morphs to a wide page and back: the icons follow it, never under the character
            double worst = double.MaxValue;
            void Watch(object? s, EventArgs e) => worst = Math.Min(worst, Gap());
            CompositionTarget.Rendering += Watch;
            TabWeather.IsChecked = true;
            await Task.Delay(900);
            TabHome.IsChecked = true;
            await Task.Delay(900);
            CompositionTarget.Rendering -= Watch;
            Check($"to the weather and back: the smallest gap on the way {worst:0} px", worst >= 4);

            _settings.Character = "none";
            _settings.MenuButton = false;
            ApplyLook();
            await Task.Delay(900);
            Check($"no character, no menu button: {State()}", !MenuBuddy.IsVisible && !Squeezed() && Named() && Gap() >= 6);
            SnapHeader(dir, "header-plain");
        }
        catch (Exception e)
        {
            fails++;
            Log.Write("headertest: crashed: " + e);
        }
        (_settings.Character, _settings.MenuButton, _settings.TabIcons) = (character, menu, icons);
        Log.Write($"headertest: {(fails == 0 ? "all ok" : fails + " FAILED")}");
        Application.Current.Shutdown();
    }

    /// <summary>The open island's header row on its own (nothing of the page under it).</summary>
    private void SnapHeader(string dir, string name)
    {
        _w.Snap(_w.Target);
        _h.Snap(_h.Target);
        _r.Snap(RestRadius(Vertical ? _w.Target : _h.Target));
        Island.Width = _w.Value;
        Island.Height = _h.Value;
        UpdateLayout();
        const double k = 2;
        var rtb = new RenderTargetBitmap((int)(Root.ActualWidth * k), (int)(Root.ActualHeight * k), 96 * k, 96 * k, PixelFormats.Pbgra32);
        rtb.Render(Root);
        var island = Island.TransformToAncestor(Root).TransformBounds(new Rect(Island.RenderSize));
        var box = new Rect(island.X - 6, island.Y - 6, island.Width + 12, 10 + 32 + 12);
        box.Intersect(new Rect(0, 0, Root.ActualWidth, Root.ActualHeight));
        CaptureService.SavePng(new CroppedBitmap(rtb, new Int32Rect((int)(box.X * k), (int)(box.Y * k), (int)(box.Width * k), (int)(box.Height * k))), Path.Combine(dir, name + ".png"));
    }
}
#endif
