using System.Windows;
using System.Windows.Controls;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// The "Tree" widget: an advent calendar on a fir. Every day of December a gift waits under the tree (a missed
/// day waits too); opening it hangs an ornament, and the 31st puts the star on top. The decorated tree stays up
/// until the Old New Year; the next December starts a fresh one.
/// </summary>
public partial class MainWindow
{
    private Action TreeWidget(Grid body)
    {
        var tree = new Views.ChristmasTreeView();
        var title = W("", 13.5, FontWeights.SemiBold); title.TextWrapping = TextWrapping.Wrap;
        var line = W("", 11.5, null, Dim); line.TextWrapping = TextWrapping.Wrap;
        var cap = Caption("", L.T("Ёлка"), Solid(0x4D, 0xD2, 0x6B));
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Children = { title, line } };
        if (_buildSize == WidgetSize.Small)
        {
            tree.Margin = new Thickness(0, 18, 0, 22);
            line.Visibility = Visibility.Collapsed;
            title.FontSize = 11.5;
            body.Children.Add(tree); body.Children.Add(cap); body.Children.Add(info);
        }
        else
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            tree.Margin = new Thickness(-6, 6, 4, -4);
            var right = new Grid { Children = { cap, info } };
            Grid.SetColumn(right, 1);
            grid.Children.Add(tree); grid.Children.Add(right);
            body.Children.Add(grid);
        }

        void Update()
        {
            var today = DateTime.Today;
            bool season = NewYear.InSeason(today);
            if (season && _settings.TreeSeason != NewYear.SeasonYear(today))
            {
                _settings.TreeSeason = NewYear.SeasonYear(today);
                _settings.TreeOpened.Clear();
                _settings.Save();
            }
            var opened = season ? _settings.TreeOpened : [];
            var waiting = NewYear.GiftsWaiting(today, opened);
            tree.Ornaments = opened.Count;
            tree.Waiting = waiting.Count;
            tree.Star = opened.Contains(31);
            if (!season)
            {
                title.Text = L.T("Ёлка ждёт декабря");
                line.Text = L.F("Первый подарок через {0} дн.", NewYear.DaysToDecember(today));
            }
            else if (today.Month == 1)
            {
                title.Text = L.T("С Новым годом!");
                line.Text = L.F("Игрушек на ёлке: {0}", opened.Count);
            }
            else if (waiting.Count > 0)
            {
                title.Text = L.F("Подарок на {0}", new DateTime(today.Year, 12, waiting[0]).ToString("d MMMM", Loc.Culture));
                line.Text = waiting.Count > 1 ? L.F("Ждут подарков: {0}. Нажмите на подарок под ёлкой", waiting.Count) : L.T("Нажмите на подарок под ёлкой");
            }
            else
            {
                title.Text = L.F("Открыто подарков: {0} из 31", opened.Count);
                line.Text = opened.Contains(31) ? L.T("Ёлка наряжена. С наступающим!") : L.T("Следующий — завтра");
            }
        }

        tree.GiftClicked += () =>
        {
            var waiting = NewYear.GiftsWaiting(DateTime.Today, _settings.TreeOpened);
            if (waiting.Count == 0) return;
            _settings.TreeOpened.Add(waiting[0]);
            _settings.Save();
            Update();
            tree.Opened();
        };
        return Update;
    }
}
