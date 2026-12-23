using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Rules for notices (Settings → Notifications): for a program or a sender — found in the program's name or in the
/// title — the edge's own colour, no text (for a stream), longer on the screen, or not shown at all. And words that
/// make a notice important: longer, with a sound, even in focus mode.
/// </summary>
public partial class MainWindow
{
    private readonly List<string> _noticeApps = [];   // programs that sent notices since the start: one click makes a rule

    private NotifyRule? RuleFor(string app, string title)
    {
        foreach (var r in _settings.NotifyRules)
        {
            var match = r.Match.Trim();
            if (match.Length > 1 && (app.Contains(match, StringComparison.CurrentCultureIgnoreCase) || title.Contains(match, StringComparison.CurrentCultureIgnoreCase))) return r;
        }
        return null;
    }

    private bool Important(string text)
    {
        foreach (var w in _settings.ImportantWords.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (w.Length > 1 && text.Contains(w, StringComparison.CurrentCultureIgnoreCase)) return true;
        return false;
    }

    /// <summary>A notice from Windows, by the rules: not shown, shown without its text, in its own colour, kept longer.</summary>
    private void ShowNotice(NotificationMirror.Message m)
    {
        if (m.App.Length > 0 && !_noticeApps.Contains(m.App)) { _noticeApps.Add(m.App); if (_noticeApps.Count > 12) _noticeApps.RemoveAt(0); }
        var rule = RuleFor(m.App, m.Title);
        if (rule?.Mute == true) return;
        bool important = Important(m.Title + "\n" + m.Body);
        _unread++;
        if (FocusMode.IsOn && !important) return;   // quiet, only the counter grows
        bool hide = rule?.HideText == true;
        Brush? badge = m.Logo != null ? new ImageBrush(m.Logo) { Stretch = Stretch.UniformToFill } : null;
        var color = rule != null && Theme.Parse(rule.Color) is Color own ? own : AppColor(m.App, m.Logo);
        string title = hide ? m.App : m.Title;
        string text = hide ? L.T("Новое сообщение") : string.IsNullOrEmpty(m.Body) ? m.App : m.Body;
        int ms = important || rule?.Long == true ? 10000 : 5000;
        // the smart island holds messages while you type and shows them at the first pause
        WhenNotTyping(() =>
        {
            FlashEdge(color);
            if (important) PlayChime();
            ShowToast(m.Logo != null ? "" : "", title, text, () => FocusApp(m.App), badge, ms: ms, keep: true, glow: color);
        });
    }

    // ================================================================ Settings → Notifications

    private static readonly string[] RuleColors = ["", "#FF453A", "#FF9F0A", "#FFD60A", "#30D158", "#64D2FF", "#0A84FF", "#BF5AF2", "#FF375F"];

    private Border NotifyRulesTile()
    {
        var list = new StackPanel();
        var seen = new WrapPanel();
        void Fill()
        {
            list.Children.Clear();
            foreach (var r in _settings.NotifyRules.ToList()) list.Children.Add(RuleRow(r, Fill));
            seen.Children.Clear();
            var add = new Button { Style = (Style)FindResource("GhostPill"), Content = L.T("+ Правило"), Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 6, 6) };
            add.Click += (_, _) => { _settings.NotifyRules.Add(new NotifyRule()); _settings.Save(); Fill(); };
            seen.Children.Add(add);
            // programs that wrote meanwhile: a rule for one of them in one click
            foreach (var app in _noticeApps.Where(a => RuleFor(a, "") == null).Take(5))
            {
                var chip = new Button { Style = (Style)FindResource("GhostPill"), Content = "+ " + Shorten(app, 18), Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 6, 6), ToolTip = app };
                var name = app;
                chip.Click += (_, _) => { _settings.NotifyRules.Add(new NotifyRule { Match = name }); _settings.Save(); Fill(); };
                seen.Children.Add(chip);
            }
        }
        Fill();
        list.IsVisibleChanged += (_, _) => { if (list.IsVisible) Fill(); };

        var words = new TextBox { Style = (Style)FindResource("SoftBox"), Height = 30, MaxLength = 200, Text = _settings.ImportantWords };
        words.TextChanged += (_, _) => { _settings.ImportantWords = words.Text; _settings.SaveSoon(); };
        var wordsLabel = new TextBlock { Text = L.T("Важные слова"), FontSize = 13, Margin = new Thickness(0, 10, 0, 6) };
        wordsLabel.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
        return SettingsTile(L.T("ПРАВИЛА"),
            SettingsHint(L.T("Для программы или отправителя: свой цвет вспышки, без текста (для стрима), дольше на экране или не показывать вовсе.")),
            list, seen,
            wordsLabel, AtelierPlaceholder(words, L.T("срочно, созвон, пароль")),
            SettingsHint(L.T("Сообщение с этими словами видно дольше, звучит и приходит даже в режиме «Не беспокоить».")));
    }

    private UIElement RuleRow(NotifyRule r, Action refresh)
    {
        var match = new TextBox { Style = (Style)FindResource("SoftBox"), Height = 28, Width = 150, MaxLength = 40, Text = r.Match };
        match.TextChanged += (_, _) => { r.Match = match.Text; _settings.SaveSoon(); };
        var matchBox = AtelierPlaceholder(match, L.T("Программа или имя"));
        matchBox.Margin = new Thickness(0, 0, 8, 6);

        var dots = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 6) };
        void Paint()
        {
            foreach (Border d in dots.Children)
            {
                bool on = (string)d.Tag == r.Color;
                d.BorderThickness = new Thickness(on ? 2 : 0);
                d.SetResourceReference(Border.BorderBrushProperty, "Fg");
            }
        }
        foreach (var c in RuleColors)
        {
            var dot = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 0, 5, 0), Cursor = Cursors.Hand, Tag = c,
                                   ToolTip = c.Length == 0 ? L.T("Цвет программы") : c };
            if (c.Length == 0) dot.SetResourceReference(Border.BackgroundProperty, "ChipBg");
            else dot.Background = new SolidColorBrush(Theme.Parse(c) ?? Colors.Gray);
            dot.MouseLeftButtonUp += (_, _) => { r.Color = c; _settings.Save(); Paint(); };
            dots.Children.Add(dot);
        }
        Paint();

        Button Flag(string text, Func<bool> get, Action<bool> set)
        {
            var b = new Button { Style = (Style)FindResource("GhostPill"), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 6) };
            void Show() { b.Content = (get() ? "✓ " : "") + text; b.Opacity = get() ? 1 : 0.55; }
            b.Click += (_, _) => { set(!get()); _settings.Save(); Show(); };
            Show();
            return b;
        }
        var drop = new Button { Style = (Style)FindResource("IconButton"), Width = 26, Height = 26, FontSize = 10, Content = "", ToolTip = L.T("Убрать правило"), Margin = new Thickness(0, 0, 0, 6) };
        drop.Click += (_, _) => { _settings.NotifyRules.Remove(r); _settings.Save(); refresh(); };
        drop.VerticalAlignment = VerticalAlignment.Center;
        // who and which colour on one line, what to do on the next: every rule reads the same however wide the page
        return new StackPanel
        {
            Margin = new Thickness(0, 0, 0, 8),
            Children =
            {
                new WrapPanel { Children = { matchBox, dots, drop } },
                new WrapPanel
                {
                    Children =
                    {
                        Flag(L.T("Без текста"), () => r.HideText, v => r.HideText = v),
                        Flag(L.T("Дольше"), () => r.Long, v => r.Long = v),
                        Flag(L.T("Не показывать"), () => r.Mute, v => r.Mute = v),
                    },
                },
            },
        };
    }
}
