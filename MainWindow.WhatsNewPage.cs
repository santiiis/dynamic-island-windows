using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>Settings → What's new: who makes Atoll, its Telegram channel, and what this version changed.</summary>
public partial class MainWindow
{
    private const string AuthorName = "Fuwni", AuthorUrl = "https://github.com/Fuwni";

    private void BuildWhatsNewPage()
    {
        var github = new Button { Style = (Style)FindResource("GhostPill"), Content = "GitHub", ToolTip = AuthorUrl, Padding = new Thickness(14, 7, 14, 7), VerticalAlignment = VerticalAlignment.Center };
        github.Click += (_, _) => SafeShell.OpenUrl(AuthorUrl);
        var name = new TextBlock { Text = AuthorName, FontSize = 20, FontWeight = FontWeights.SemiBold };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
        var author = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        DockPanel.SetDock(github, Dock.Right);
        author.Children.Add(github);
        author.Children.Add(new StackPanel { Children = { new TextBlock { Style = (Style)FindResource("Muted"), Text = L.T("Автор Atoll") }, name } });
        WhatsNewHost.Children.Add(new Border { Style = (Style)FindResource("Tile"), Margin = new Thickness(0, 0, 0, 10), Child = new StackPanel { Children = { author, TelegramButton() } } });

        var version = Updater.Current.ToString(3);
        var lines = WhatsNew(version);
        var tile = SettingsTile(L.F("Что нового в {0}", Updater.Display),
            lines.Count > 0 ? WhatsNewList(lines) : SettingsHint(L.T("Исправления и мелкие улучшения.")));
        if (!AppPackage.IsPackaged)
        {
            var all = new Button { Style = (Style)FindResource("GhostPill"), Content = L.T("Все версии"), Padding = new Thickness(12, 7, 12, 7), HorizontalAlignment = HorizontalAlignment.Left };
            all.Click += (_, _) => SafeShell.OpenUrl(ReleasesUrl);
            ((StackPanel)tile.Child).Children.Add(all);
        }
        WhatsNewHost.Children.Add(tile);
    }

    private Button TelegramButton()
    {
        // Telegram's blue, a step darker: white text on the brand's own is too faint
        var plane = new Path
        {
            Fill = Brushes.White, Stretch = Stretch.Uniform, Width = 22, Height = 19, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0),
            Data = Geometry.Parse("M7.2,14.6 L21.6,9.1 C22.3,8.8 22.9,9.3 22.7,10.2 L20.3,21.6 C20.1,22.4 19.6,22.6 18.9,22.2 L15.3,19.5 L13.5,21.2 C13.3,21.4 13.1,21.6 12.7,21.6 L13,17.9 L19.7,11.8 C20,11.5 19.6,11.4 19.2,11.6 L10.9,16.9 L7.3,15.8 C6.5,15.5 6.5,15 7.2,14.6 Z"),
        };
        var text = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = L.T("Telegram-канал Atoll"), FontSize = 14, FontWeight = FontWeights.SemiBold },
                new TextBlock { Text = L.T("Новости, бета-версии и ваши идеи"), FontSize = 12, FontWeight = FontWeights.Normal, Margin = new Thickness(0, 1, 0, 0) },
            },
        };
        var b = new Button
        {
            Style = (Style)FindResource("AccentPill"), Background = new SolidColorBrush(Color.FromRgb(0x17, 0x7F, 0xBE)), Foreground = Brushes.White,
            Padding = new Thickness(18, 10, 18, 10), HorizontalAlignment = HorizontalAlignment.Stretch, ToolTip = TelegramUrl,
            Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { plane, text } },
        };
        b.Click += Telegram_Click;
        return b;
    }
}
