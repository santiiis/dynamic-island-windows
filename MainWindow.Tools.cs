using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>Timer, clipboard history, notes, calendar tabs and dropping files on the island.</summary>
public partial class MainWindow
{
    // ================================================================ timer tab

    private static readonly int[] TimerPresetMinutes = [1, 3, 5, 10, 15, 25, 45, 60];

    private void InitTimerPage()
    {
        foreach (var m in TimerPresetMinutes)
        {
            var b = new Button
            {
                Style = (Style)FindResource("Pill"),
                Content = m < 60 ? L.F("{0} мин", m) : L.T("1 ч"),
                Padding = new Thickness(11, 5, 11, 5),
                Margin = new Thickness(0, 0, 6, 6),
            };
            b.Click += (_, _) =>
            {
                if (!MayReplaceTimer(TimerKind.Timer)) return;
                PomodoroFocusOff();
                _timer.SetKind(TimerKind.Timer);
                _timer.SetDuration(TimeSpan.FromMinutes(m));
                TimerMinutesBox.Text = m.ToString();
                _timer.Start();
                RenderTimer();
            };
            TimerPresets.Children.Add(b);
        }
        RenderTimer();
    }

    private void TimerMode_Checked(object sender, RoutedEventArgs e)
    {
        if (TimerPresets == null) return; // XAML still loading
        var kind = TimerModePomodoro.IsChecked == true ? TimerKind.Pomodoro
                 : TimerModeStopwatch.IsChecked == true ? TimerKind.Stopwatch : TimerKind.Timer;
        if (_timer.Kind != kind)
        {
            if (_focusByPomodoro) { FocusMode.End(); _focusByPomodoro = false; }
            _timer.SetKind(kind);
            if (kind == TimerKind.Timer && int.TryParse(TimerMinutesBox.Text, out var m) && m > 0)
                _timer.SetDuration(TimeSpan.FromMinutes(m));
        }
        RenderTimer();
    }

    private void RenderTimer()
    {
        if (TimerPresets == null) return;
        var kind = _timer.Kind;
        (kind == TimerKind.Pomodoro ? TimerModePomodoro : kind == TimerKind.Stopwatch ? TimerModeStopwatch : TimerModeTimer).IsChecked = true;
        TimerPresets.Visibility = kind == TimerKind.Timer ? Visibility.Visible : Visibility.Collapsed;
        TimerCustomRow.Visibility = kind == TimerKind.Timer ? Visibility.Visible : Visibility.Collapsed;
        PomodoroFocusSwitch.Visibility = kind == TimerKind.Pomodoro ? Visibility.Visible : Visibility.Collapsed;
        UpdateTimerPage();
        Remeasure();
    }

    private void UpdateTimerPage()
    {
        SetRolling(TimerBig, _timer.Display, roll: _mode == Mode.Expanded && TabTimer.IsChecked == true);
        TimerPhase.Text = _timer.Phase;
        SetRing(TimerRing, _timerRingAt, 132, 7, _timer.Progress, glide: _mode == Mode.Expanded && TabTimer.IsChecked == true);
        TimerRing.Stroke = (Brush)FindResource(_timer.Kind == TimerKind.Pomodoro && !_timer.PomodoroWork ? "AccentBlue" : "Accent");
        TimerStartButton.Content = _timer.Running ? L.T("Пауза") : _timer.Active ? L.T("Продолжить") : L.T("Старт");
    }

    private void TimerStart_Click(object sender, RoutedEventArgs e)
    {
        if (_timer.Running) { _timer.Pause(); UpdateTimerPage(); return; }

        if (_timer.Kind == TimerKind.Timer && !_timer.Active)
        {
            if (!int.TryParse(TimerMinutesBox.Text.Trim(), out var m) || m <= 0 || m > 600) m = 5;
            _timer.SetDuration(TimeSpan.FromMinutes(m));
        }
        _timer.Start();
        PomodoroFocusOn();
        UpdateTimerPage();
    }

    private void TimerReset_Click(object sender, RoutedEventArgs e)
    {
        _timer.Reset();
        PomodoroFocusOff();
        UpdateTimerPage();
    }

    /// <summary>A pomodoro's work goes on (from the island, a widget, anywhere): "Do not disturb" with it, if asked for.</summary>
    private void PomodoroFocusOn()
    {
        if (_timer.Kind != TimerKind.Pomodoro || !_timer.Running || !_timer.PomodoroWork || !_settings.PomodoroFocus || FocusMode.IsOn) return;
        FocusMode.Start(_timer.Remaining);
        _focusByPomodoro = true;
    }

    private void PomodoroFocusOff()
    {
        if (!_focusByPomodoro) return;
        FocusMode.End();
        _focusByPomodoro = false;
    }

    private void TimerMinutesBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        TimerStart_Click(sender, e);
        Keyboard.ClearFocus();
    }

    private void PomodoroFocus_Click(object sender, RoutedEventArgs e)
    {
        _settings.PomodoroFocus = PomodoroFocusSwitch.IsChecked == true;
        _settings.Save();
    }

    // ================================================================ clipboard history

    /// <summary>
    /// One copied thing. A picture is kept as a small preview (Image) and its PNG (Png): a screenshot held as it came
    /// from the clipboard weighs 8 MB (33 MB at 4K) of memory, thirty of them hundreds; its PNG is a fraction of that.
    /// </summary>
    private sealed record ClipItem(string? Text, BitmapSource? Image, string[]? Files, DateTime At, byte[]? Png = null)
    {
        /// <summary>The picture at its full size again (to put it back on the clipboard).</summary>
        public BitmapSource? Full()
        {
            if (Png == null) return Image;
            var frame = BitmapFrame.Create(new System.IO.MemoryStream(Png), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            frame.Freeze();
            return frame;
        }
    }

    /// <summary>A copied picture → its PNG and a preview up to 240 px wide (off the UI thread: it takes a moment).</summary>
    private static async Task<(byte[] Png, BitmapSource Preview)> PackPicture(BitmapSource img)
    {
        return await Task.Run(() =>
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(img));
            using var ms = new System.IO.MemoryStream();
            enc.Save(ms);
            var png = ms.ToArray();
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.StreamSource = new System.IO.MemoryStream(png);
            bi.CacheOption = BitmapCacheOption.OnLoad;
            if (img.PixelWidth > 240) bi.DecodePixelWidth = 240;
            bi.EndInit();
            bi.Freeze();
            return (png, (BitmapSource)bi);
        });
    }

    private readonly List<ClipItem> _clips = [];
    private IntPtr _lastExternalWindow;

    private bool OwnsWindow(IntPtr h)
    {
        Native.GetWindowThreadProcessId(h, out uint pid);
        return pid == (uint)Environment.ProcessId;
    }

    /// <summary>
    /// Password managers (KeePass, Bitwarden, 1Password, Windows itself…) mark copied secrets as
    /// "not for clipboard history / monitors". Such copies never enter the island's history.
    /// </summary>
    private static bool IsPrivateClip()
    {
        try
        {
            if (Clipboard.ContainsData("ExcludeClipboardContentFromMonitorProcessing")) return true;
            if (Clipboard.ContainsData("Clipboard Viewer Ignore")) return true;
            foreach (var f in new[] { "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard" })
            {
                if (!Clipboard.ContainsData(f)) continue;
                if (Clipboard.GetData(f) is System.IO.MemoryStream ms && ms.Length >= 4)
                {
                    var b = ms.ToArray();
                    if (BitConverter.ToInt32(b, 0) == 0) return true;
                }
            }
        }
        catch { /* clipboard busy: the copy is read (or skipped) as usual */ }
        return false;
    }

    private async Task OnClipboardChanged()
    {
        UiStep("clipboard");
        if (IsPrivateClip()) return;
        _copiedAt = DateTime.Now;   // the smart island opens on the clipboard right after you copy
        ClipItem? item = null;
        for (int attempt = 0; attempt < 3 && item == null; attempt++)
        {
            try
            {
                if (Clipboard.ContainsText())
                {
                    var t = Clipboard.GetText();
                    if (!string.IsNullOrWhiteSpace(t) && t.Length < 200_000) item = new ClipItem(t, null, null, DateTime.Now);
                }
                else if (Clipboard.ContainsImage())
                {
                    var img = Clipboard.GetImage();
                    if (img != null)
                    {
                        img.Freeze();
                        var (png, preview) = await PackPicture(img);
                        item = new ClipItem(null, preview, null, DateTime.Now, png);
                    }
                }
                else if (Clipboard.ContainsFileDropList())
                {
                    var files = Clipboard.GetFileDropList().Cast<string>().ToArray();
                    if (files.Length > 0) item = new ClipItem(null, null, files, DateTime.Now);
                }
                break;
            }
            catch { await Task.Delay(60); } // clipboard busy
        }
        if (item == null) return;

        if (item.Text != null) _clips.RemoveAll(c => c.Text == item.Text); // copying again moves it up
        _clips.Insert(0, item);
        if (_clips.Count > 30) _clips.RemoveRange(30, _clips.Count - 30);
        if (_mode == Mode.Expanded && TabClip.IsChecked == true && ClipSegHistory.IsChecked == true) RenderClipboard();
    }

    private void RenderClipboard()
    {
        ClipList.Children.Clear();
        if (_clips.Count == 0)
        {
            ClipList.Children.Add(new TextBlock { Text = L.T("Скопируйте что-нибудь (Ctrl+C) — оно появится здесь"), Style = (Style)FindResource("Muted"), Margin = new Thickness(4, 6, 0, 6) });
            Remeasure();
            return;
        }
        foreach (var c in _clips)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            FrameworkElement content = c.Image != null
                ? new Image { Source = c.Image, MaxHeight = 70, HorizontalAlignment = HorizontalAlignment.Left, Stretch = Stretch.Uniform }
                : new TextBlock
                {
                    Text = c.Text ?? string.Join(", ", c.Files!.Select(Path.GetFileName)),
                    TextWrapping = TextWrapping.Wrap, MaxHeight = 38, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12.5,
                };
            row.Children.Add(content);
            var time = new TextBlock
            {
                Text = (c.Files != null ? L.T("файлы · ") : "") + c.At.ToString("HH:mm"),
                Style = (Style)FindResource("Muted"), FontSize = 10.5, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top,
            };
            Grid.SetColumn(time, 1);
            row.Children.Add(time);

            var tile = new Border { Style = (Style)FindResource("Tile"), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 6), Cursor = Cursors.Hand, Child = row };
            tile.MouseEnter += (_, _) => tile.SetResourceReference(Border.BackgroundProperty, "TileBgHover");
            tile.MouseLeave += (_, _) => tile.SetResourceReference(Border.BackgroundProperty, "TileBg");
            var item = c;
            tile.MouseLeftButtonUp += async (_, _) => await PasteClipAsync(item);
            ClipList.Children.Add(tile);
        }
        Remeasure();
    }

    private async Task PasteClipAsync(ClipItem c)
    {
        try
        {
            if (c.Text != null) Clipboard.SetText(c.Text);
            else if (c.Full() is { } picture) Clipboard.SetImage(picture);
            else if (c.Files != null) FileDropActions.CopyFiles(c.Files);
        }
        catch { ShowToast("", L.T("Буфер обмена занят"), null); return; }

        SetMode(Mode.Compact);
        var target = _lastExternalWindow;
        if (target != IntPtr.Zero && Native.IsWindow(target))
        {
            Native.SetForegroundWindow(target);
            await Task.Delay(160);
            // Ctrl+V into the window the user was typing in
            Native.keybd_event(0x11, 0, 0, UIntPtr.Zero);
            Native.keybd_event(0x56, 0, 0, UIntPtr.Zero);
            Native.keybd_event(0x56, 0, 2, UIntPtr.Zero);
            Native.keybd_event(0x11, 0, 2, UIntPtr.Zero);
        }
        else ShowToast("", L.T("Скопировано"), L.T("Вставьте Ctrl+V"));
    }

    private void ClipClear_Click(object sender, RoutedEventArgs e)
    {
        if (ClipSegShelf.IsChecked == true) { _settings.Shelf.Clear(); _settings.Save(); }
        else if (ClipSegText.IsChecked == true) { TextToolsBox.Clear(); QrFrame.Visibility = Visibility.Collapsed; }
        else _clips.Clear();
        RenderClipSection();
    }

    // ================================================================ notes

    /// <summary>Enter saves the note, Shift+Enter starts a new line (pasted text keeps all its lines).</summary>
    private void NewNoteBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;   // the box adds the line break itself
        var text = NewNoteBox.Text.Trim();
        e.Handled = true;
        if (text.Length == 0) return;
        NotesStore.Notes.Insert(0, new Note { Text = text });
        NotesStore.Save();
        NewNoteBox.Clear();
        RenderNotes();
    }

    private void NewNoteBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_mode == Mode.Expanded && TabNotes.IsChecked == true) Remeasure();   // the box grows: so does the island
    }

    private readonly HashSet<Note> _openNotes = [];

    private void RenderNotes()
    {
        NotesList.Children.Clear();
        foreach (var n in NotesStore.Notes)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var body = new StackPanel();
            bool open = _openNotes.Contains(n);
            var text = new TextBlock { Text = n.Text, TextWrapping = TextWrapping.Wrap, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis };
            if (!open) text.MaxHeight = 80;
            body.Children.Add(text);
            body.Children.Add(new TextBlock { Text = n.Created.ToString("d MMMM, HH:mm"), Style = (Style)FindResource("Muted"), FontSize = 10.5, Margin = new Thickness(0, 4, 0, 0) });
            row.Children.Add(body);

            var note = n;
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            var copy = new Views.CopyButton(null) { Style = (Style)FindResource("IconButton"), Width = 28, Height = 28, FontSize = 12, ToolTip = L.T("Скопировать"), Text = () => note.Text };
            var del = new Button { Style = (Style)FindResource("IconButton"), Content = "", Width = 28, Height = 28, FontSize = 12, ToolTip = L.T("Удалить") };
            del.Click += (_, _) => { NotesStore.Notes.Remove(note); _openNotes.Remove(note); NotesStore.Save(); RenderNotes(); };
            buttons.Children.Add(copy);
            buttons.Children.Add(del);
            Grid.SetColumn(buttons, 1);
            row.Children.Add(buttons);

            var tile = new Border { Style = (Style)FindResource("Tile"), Padding = new Thickness(12, 9, 6, 9), Margin = new Thickness(0, 0, 0, 6), Cursor = Cursors.Hand, Child = row };
            // a click opens a long note in full (and folds it again)
            body.MouseLeftButtonUp += (_, _) =>
            {
                if (!_openNotes.Remove(note)) _openNotes.Add(note);
                RenderNotes();
            };
            NotesList.Children.Add(tile);
        }
        if (NotesStore.Notes.Count == 0)
            NotesList.Children.Add(new TextBlock { Text = L.T("Пока пусто — напишите мысль выше"), Style = (Style)FindResource("Muted"), Margin = new Thickness(4, 4, 0, 4) });
        Remeasure();
    }

    // ================================================================ calendar

    private void RenderCalendar()
    {
        EventsList.Children.Clear();
        var events = _calendar.Upcoming(7);
        foreach (var e in events.Take(8))
        {
            var when = e.Start.Date == DateTime.Today ? L.T("Сегодня") : e.Start.Date == DateTime.Today.AddDays(1) ? L.T("Завтра") : e.Start.ToString("ddd d MMM");
            var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = e.AllDay ? when : $"{when} {e.Start:HH:mm}", Style = (Style)FindResource("Muted"), VerticalAlignment = VerticalAlignment.Center });
            var title = new TextBlock { Text = (e.IsReminder ? "🔔 " : "") + e.Title, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(title, 1);
            row.Children.Add(title);
            if (e.IsReminder)
            {
                var del = new Button { Style = (Style)FindResource("IconButton"), Content = "", Width = 26, Height = 26, FontSize = 11 };
                var ev = e;
                del.Click += (_, _) =>
                {
                    // just this one: two reminders of one title and time are two (added twice on purpose or not)
                    int at = _settings.Reminders.FindIndex(r => r.Title == ev.Title && r.When == ev.Start);
                    if (at >= 0) _settings.Reminders.RemoveAt(at);
                    _settings.Save();
                    RenderCalendar();
                };
                Grid.SetColumn(del, 2);
                row.Children.Add(del);
            }
            EventsList.Children.Add(row);
        }
        if (events.Count == 0)
            EventsList.Children.Add(new TextBlock { Text = L.T("На неделю ничего не запланировано"), Style = (Style)FindResource("Muted") });
        IcsStatus.Text = _calendar.Error != null
            ? L.T("Не удалось загрузить календарь: ") + _calendar.Error
            : _settings.CalendarIcs.Length > 0 ? L.T("Календарь подключён, обновляется каждые 15 минут.")
            : L.T("Google Календарь → Настройки календаря → «Секретный адрес в формате iCal».");
        Remeasure();
    }

    private void ReminderAdd_Click(object sender, RoutedEventArgs e)
    {
        var title = ReminderTitleBox.Text.Trim();
        var whenText = ReminderWhenBox.Text.Trim();
        var now = DateTime.Now;
        var when = CalendarService.ParseWhen(whenText, now);
        // the time written in the first box: "18:30" there and the words in the second, or "call mum at 18:30" in one
        if (when == null && CalendarService.ParseWhen(title, now) is { } inTitle && CalendarService.WithoutWhen(title) is var rest && rest != title)
        {
            when = inTitle;
            title = rest.Length > 0 ? rest : whenText.Length > 0 ? whenText : L.T("Напоминание");
        }
        if (title.Length == 0 || when == null)
        {
            ReminderHint.Text = title.Length == 0 ? L.T("Напишите, о чём напомнить")
                : L.T("Не понял время. Например: 18:30 · завтра 9:00 · через 20 мин · через 2 дня · 15.11 14:00");
            ReminderHint.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
            return;
        }
        if (when.Value < now.AddSeconds(-30))
        {
            // "сегодня 14:00" after 14:00, "01.01": said, not quietly moved to another day
            ReminderHint.Text = L.F("Это время уже прошло: {0}", when.Value.ToString(L.T("dd.MM в HH:mm")));
            ReminderHint.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
            return;
        }
        _settings.Reminders.Add(new Reminder { Title = title, When = when.Value });
        bool saved = _settings.Save();
        ReminderTitleBox.Clear();
        ReminderWhenBox.Clear();
        // kept in memory and tried again either way; said, so nobody counts on a reminder that may not outlive a restart
        ReminderHint.Text = saved ? L.T("Напомню ") + when.Value.ToString(L.T("dd.MM в HH:mm"))
            : L.F("Напомню {0}, но файл настроек сейчас занят другой программой — сохраню, как только освободится", when.Value.ToString(L.T("dd.MM в HH:mm")));
        ReminderHint.SetResourceReference(TextBlock.ForegroundProperty, saved ? "Fg2" : "Danger");
        Keyboard.ClearFocus();
        RenderCalendar();
    }

    private void Reminder_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) ReminderAdd_Click(sender, e);
    }

    private async void IcsApply_Click(object sender, RoutedEventArgs e)
    {
        _settings.CalendarIcs = IcsBox.Text.Trim();
        _settings.Save();
        IcsStatus.Text = L.T("Загружаю…");
        await _calendar.RefreshAsync(force: true);
        RenderCalendar();
    }

    // ================================================================ drop files on the island

    private string[] _dropped = [];

    private void Island_DragEnter(object sender, DragEventArgs e)
    {
        // while an archive is being made the zone is busy: a second drop would wipe its progress and its ending
        if (_draggingOut || _dropWorking || !e.Data.GetDataPresent(DataFormats.FileDrop) || _mode == Mode.Claude) { e.Effects = DragDropEffects.None; e.Handled = true; return; }
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
        if (_mode == Mode.Expanded && HomeApps.IsVisible) { e.Effects = DragDropEffects.Link; return; }   // pin to the apps row
        if (_mode == Mode.Drop && DropActions.Visibility == Visibility.Visible) return;
        ShowDropTarget();
    }

    /// <summary>A file is being dragged over the island: "drop it here".</summary>
    private void ShowDropTarget()
    {
        _dropped = [];
        DropCoreView.Reset();
        DropCoreView.Glyph = "\uE898";   // an arrow up: "in here"
        DropCoreView.Near(true);
        DropTitle.Text = L.T("Отпустите файл на острове");
        DropSubtitle.Text = L.T("Поделиться, ZIP, конвертировать или сжать картинку");
        DropActions.Visibility = Visibility.Collapsed;
        if (_hidden) ShowIsland();
        SetMode(Mode.Drop);
        Kick(2);
    }

    private void Island_DragLeave(object sender, DragEventArgs e)
    {
        var p = e.GetPosition(Island);
        bool outside = p.X < 0 || p.Y < 0 || p.X > Island.ActualWidth || p.Y > Island.ActualHeight;
        if (outside) DropCoreView.Near(false);
        if (outside && _dropped.Length == 0 && _mode == Mode.Drop) SetMode(Mode.Compact);
    }

    private void Island_Drop(object sender, DragEventArgs e)
    {
        if (_dropWorking || e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0) return;
        e.Handled = true;
        if (_mode == Mode.Expanded && HomeApps.IsVisible)
        {
            if (OverApps(e)) { AddApps(files); return; }
            SetMode(Mode.Drop);   // dropped elsewhere on Home: the usual file actions
        }
        ShowDropped(files);
    }

    private void ShowDropped(string[] files)
    {
        _dropped = files;

        long size = files.Where(File.Exists).Sum(f => new FileInfo(f).Length);
        bool images = files.All(f => File.Exists(f) && FileDropActions.IsImage(f));
        DropCoreView.Glyph = images ? "" : files.Any(Directory.Exists) ? "" : "";
        DropCoreView.Gulp();
        DropTitle.Text = files.Length == 1 ? Path.GetFileName(files[0].TrimEnd('\\')) : L.F("{0} файла(ов)", files.Length);
        DropSubtitle.Text = size > 0 ? DownloadWatcher.FormatBytes(size) : L.T("папка");

        DropActions.Children.Clear();
        AddDropAction("\uE7B8", L.T("На полку"), () => { AddToShelf(files); Done(L.T("На полке"), L.F("{0} файл(ов) ждут во вкладке «Буфер → Полка»", _settings.Shelf.Count)); });
        AddDropAction("", L.T("Поделиться"), () => FileDropActions.Share(_hwnd, files), keepOpen: true);
        AddDropAction("", L.T("Копировать для вставки"), () => { FileDropActions.CopyFiles(files); Done(L.T("Файлы в буфере"), L.T("Вставьте в Telegram, чат или папку: Ctrl+V")); });
        AddDropAction("", L.T("В ZIP"), () => _ = WorkOnDrop(files, L.T("Сжимаю в ZIP"), L.T("Архив готов"), p => FileDropActions.Zip(files, p)));
        if (images)
        {
            AddDropAction("", L.T("В JPG"), () => _ = WorkOnDrop(files, L.T("Перевожу в JPG"), L.T("Готово"), p => EachImage(files, p, f => FileDropActions.ConvertImage(f, "jpg"))));
            AddDropAction("", L.T("В PNG"), () => _ = WorkOnDrop(files, L.T("Перевожу в PNG"), L.T("Готово"), p => EachImage(files, p, f => FileDropActions.ConvertImage(f, "png"))));
            AddDropAction("", L.T("Сжать фото"), () => _ = WorkOnDrop(files, L.T("Сжимаю фото"), L.T("Фото сжато"), p => EachImage(files, p, f => FileDropActions.ConvertImage(f, "jpg", 72, 1920))));
        }
        AddDropAction("", L.T("Копировать путь"), () => { Clipboard.SetText(string.Join(Environment.NewLine, files)); Done(L.T("Путь скопирован"), null); });
        AddDropAction("", L.T("Закрыть"), () => { _dropped = []; SetMode(Mode.Compact); }, keepOpen: true);

        DropActions.Visibility = Visibility.Visible;
        MorphTo(TargetSize(Mode.Drop));
        Kick(3);
    }

    private void AddDropAction(string glyph, string label, Action run, bool keepOpen = false)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new TextBlock { Text = glyph, FontFamily = (FontFamily)FindResource("IconFont"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) });
        content.Children.Add(new TextBlock { Text = label });
        var b = new Button { Style = (Style)FindResource("Pill"), Content = content, Margin = new Thickness(0, 0, 6, 6) };
        b.Click += async (_, _) =>
        {
            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                await Dispatcher.InvokeAsync(run, System.Windows.Threading.DispatcherPriority.Background);
            }
            catch (Exception ex)
            {
                Log.Write("drop action: " + ex);
                ShowToast("", L.T("Не получилось"), ex.Message);
            }
            finally { Mouse.OverrideCursor = null; }
        };
        DropActions.Children.Add(b);
    }

    /// <summary>The zone is at work (ZIP, converting): the island stays open until it is done.</summary>
    private bool _dropWorking;

    /// <summary>
    /// A slow action on the dropped files (File drop): on a background thread, its progress on the circle's ring
    /// and in the line under the name ("12 MB of 40 MB"); at the end the circle goes green and the lines roll over
    /// to the result, and a moment later the usual notice with the file to open.
    /// </summary>
    private async Task WorkOnDrop(string[] files, string working, string doneTitle, Func<IProgress<double>, string> work)
    {
        if (_dropWorking) return;
        _dropWorking = true;
        DropActions.Visibility = Visibility.Collapsed;
        MorphTo(TargetSize(Mode.Drop));
        string result;
        try
        {
            long total = await Task.Run(() => FileDropActions.SizeOf(files));   // a file gone meanwhile throws here too
            DropTitle.Text = working;
            DropSubtitle.Text = L.F("{0} из {1}", DownloadWatcher.FormatBytes(0), DownloadWatcher.FormatBytes(total));
            DropCoreView.Begin();
            var progress = new Progress<double>(p =>
            {
                DropCoreView.SetProgress(p);
                DropSubtitle.Text = L.F("{0} из {1}", DownloadWatcher.FormatBytes(p * total), DownloadWatcher.FormatBytes(total));
            });
            result = await Task.Run(() => work(progress));
        }
        catch (Exception ex)
        {
            Log.Write("drop action: " + ex);
            _dropWorking = false;
            DropCoreView.Reset();
            _dropped = [];
            ShowToast("\uE783", L.T("Не получилось"), ex.Message);
            return;
        }
        var full = new TaskCompletionSource();
        DropCoreView.Finish(() =>
        {
            DropTitle.Text = doneTitle;
            DropSubtitle.Text = Path.GetFileName(result) + " · " + DownloadWatcher.FormatBytes(File.Exists(result) ? new FileInfo(result).Length : 0);
            full.TrySetResult();
        });
        // the circle tells when it is full; if it was reset meanwhile (the island closed) it never will
        await Task.WhenAny(full.Task, Task.Delay(3000));
        await Task.Delay(1400);   // the green and the check, then the notice with the file
        _dropWorking = false;
        Done(doneTitle, null, result);
    }

    /// <summary>Runs one job per image, reporting how many are done; the last result is the one to show.</summary>
    private static string EachImage(string[] files, IProgress<double> progress, Func<string, string> job)
    {
        string last = "";
        for (int i = 0; i < files.Length; i++) { last = job(files[i]); progress.Report((i + 1.0) / files.Length); }
        return last;
    }

    private void Done(string title, string? text, string? file = null)
    {
        _dropped = [];
        Action? open = file == null ? null
            : () => Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true });
        ShowToast("", title, text ?? (file != null ? Path.GetFileName(file) : null), open, (Brush)FindResource("Accent"), ms: 4000);
    }
}
