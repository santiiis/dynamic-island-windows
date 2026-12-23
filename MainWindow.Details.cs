using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// The little things: the open island pinned open; Alt held over the island showing what the Atelier can change
/// (and one notice about the Atelier); the clock's colon blinking and its digits rolling in; the accent taking the
/// cover's colour while music plays; a message lighting the edge in its app's colour; a quieter island at night.
/// </summary>
public partial class MainWindow
{
    private void InitDetails()
    {
        IslandMenu.Opened += (_, _) =>
        {
            PinMenuItem.Header = _userPinned ? L.T("Открепить") : L.T("Закрепить открытым");
            PinMenuIcon.Text = _userPinned ? "" : "";
            FillOutfitMenu();
        };
        InitAtelierTip();
    }

    // ================================================================ pinned open

    private bool _userPinned;

    private void PinButton_Click(object sender, RoutedEventArgs e) => SetPinned(!_userPinned);

    private void PinMenu_Click(object sender, RoutedEventArgs e)
    {
        SetPinned(!_userPinned);
        if (_userPinned && _mode == Mode.Compact) Expand();
    }

    /// <summary>Pinned, the open island stays open: the cursor leaving or a click elsewhere doesn't fold it.</summary>
    private void SetPinned(bool on)
    {
        if (on == _userPinned) return;
        _userPinned = on;
        PinButton.Content = on ? "" : "";
        PinButton.ToolTip = on ? L.T("Открепить: остров снова будет сворачиваться") : L.T("Закрепить открытым");
        if (on) PinButton.SetResourceReference(ForegroundProperty, "Accent");
        else PinButton.ClearValue(ForegroundProperty);
        Log.Write("pin: " + (on ? "on" : "off"));
    }

    /// <summary>Every tick: a pinned island that something folded meanwhile (an agent's question, a dropped file) opens again.</summary>
    private void KeepPinnedOpen()
    {
        if (_userPinned && _mode == Mode.Compact && !_hidden && !_fullscreenHidden && !_atelier && !_editMode && !_dragging && !Morphing) Expand();
    }

    // ================================================================ Alt over the island: what the Atelier changes

    private bool _peek;
    private int _altTicks;

    /// <summary>Every tick: Alt held over the island (two ticks running, so Alt+Tab passes by) outlines the part under the cursor.</summary>
    private void WatchAltPeek()
    {
        bool alt = !_atelier && !_hidden && !_fullscreenHidden && (_mode is Mode.Compact or Mode.Expanded) && Island.IsMouseOver && Native.KeyDown(0x12);
        _altTicks = alt ? _altTicks + 1 : 0;
        if (_altTicks < 2 || _peek) return;
        _peek = true;
        GrowWindow();   // room for the name under the folded pill
        EnsureAtelierLayer();
        _atelierLayer!.Visibility = Visibility.Visible;
        _atelierTimer.Start();
        PeekTick();
    }

    /// <summary>On the Atelier's timer while Alt is held: the part under the cursor dashed, and that a click opens it.</summary>
    private void PeekTick()
    {
        if (!_peek || !Native.KeyDown(0x12) || !Island.IsMouseOver || _hidden || _fullscreenHidden || _mode is not (Mode.Compact or Mode.Expanded))
        {
            EndPeek();
            return;
        }
        var part = AtelierPartAt(Mouse.DirectlyOver as DependencyObject, out var box) ?? "pill";
        DrawPeek(box ?? Island, part);
    }

    private void DrawPeek(FrameworkElement box, string part)
    {
        _atelierChosenMark!.Visibility = Visibility.Collapsed;
        Mark(_atelierHoverMark!, box);
        PlaceAtelierLabel(BoxIn(box), L.F("Клик — настроить: {0}", PartName(part)));
    }

    private void EndPeek()
    {
        _peek = false;
        _altTicks = 0;
        if (_atelier) return;
        _atelierTimer.Stop();
        if (_atelierLayer != null) _atelierLayer.Visibility = Visibility.Collapsed;
        ShrinkWindowToPill();
    }

    // ================================================================ the Atelier, told about once

    /// <summary>
    /// Once, at a calm moment a minute or so after a start (after an update's own notice): the Atelier is there, and
    /// a click on the notice opens it. A first start learns it from the welcome card instead.
    /// </summary>
    private void InitAtelierTip()
    {
        if (IsToolRun || _demoMedia != null || _settings.AtelierTipShown || Settings.ReadOnly) return;
        var wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(75) };
        int tries = 0;
        wait.Tick += (_, _) =>
        {
            wait.Interval = TimeSpan.FromSeconds(20);
            if (_settings.AtelierTipShown) { wait.Stop(); return; }
            bool calm = !_hidden && !_fullscreenHidden && _mode == Mode.Compact && !_atelier && !_editMode && !Island.IsMouseOver;
            if (!calm) { if (++tries > 60) wait.Stop(); return; }
            wait.Stop();
            _settings.AtelierTipShown = true;
            _settings.Save();
            ShowToast("", L.T("Новое: Ателье"), L.T("Alt + клик по части острова — и она настраивается прямо здесь. Нажмите, чтобы попробовать"),
                () => EnterAtelier("clock"), (Brush)FindResource("Accent"), ms: 10000, keep: true);
            Log.Write("atelier: the notice about it shown");
        };
        wait.Start();
    }

    // ================================================================ the clock: a blinking colon, digits rolling in

    private string _pillClock = "";

    /// <summary>The pill's clock: its colon blinking and its changed digits rolling in from below, if chosen in the Atelier.</summary>
    private void SetPillClock(string text)
    {
        // an activity's text is in the pill (a timer, a job): the clock keeps its time aside, the line is the activity's
        // (written here first each tick and then replaced, its digits rolled from the clock's to the timer's)
        if (_liveTextOf != null) { _pillClock = text; return; }
        string was = _pillClock;
        _pillClock = text;
        bool changed = CompactTime.Text != text;
        if (changed) CompactTime.Text = text;
        bool calm = _upright || Lite || Services.Motion.Reduced;
        if (changed && !calm && was.Length > 0 && was != text && _mode == Mode.Compact && DrumAllowed) RollDigits(CompactTime, was, text);

        var effects = new List<TextEffect>(Rolling(CompactTime));
        if (!calm && Look("clock.blink") == "1" && DateTime.Now.Millisecond >= 500)
            for (int i = 0; i < text.Length; i++)
                if (text[i] == ':') effects.Add(new TextEffect { PositionStart = i, PositionCount = 1, Foreground = Brushes.Transparent });
        if (effects.Count > 0 || CompactTime.TextEffects is { Count: > 0 }) CompactTime.TextEffects = new TextEffectCollection(effects);
    }

    /// <summary>Something else takes the clock's place (a timer, a recording): the clock's effects go, or they would land on that text.</summary>
    private void ClearClockFx()
    {
        StopDrum(CompactTime);
        if (CompactTime.TextEffects is { Count: > 0 }) CompactTime.ClearValue(TextBlock.TextEffectsProperty);
    }

    // ================================================================ the accent from the cover

    // the island's own "Accent" while it follows the cover, its colour gliding between the two. It lives in the window's
    // resources: the application's freeze what is put in them (and the widgets keep the theme's accent).
    private SolidColorBrush? _coverAccent;
    private Color _accentOfTheme = Color.FromRgb(0x30, 0xD1, 0x58);
    private Color? _accentGoal;

    /// <summary>Every tick: while music plays (if chosen in the Atelier), the island's accent glides to the cover's colour, and back after.</summary>
    private void UpdateCoverAccent()
    {
        if (Application.Current.Resources["Accent"] is SolidColorBrush theme) _accentOfTheme = theme.Color;
        bool follow = Look("cover.accent") == "1" && MusicOn && _albumColor is not null && !_recording.IsRecording;
        if (!follow && _coverAccent == null) return;
        var goal = follow ? AccentFrom(_albumColor!.Value) : _accentOfTheme;
        if (_coverAccent == null)
        {
            _coverAccent = new SolidColorBrush(_accentOfTheme);
            Resources["Accent"] = _coverAccent;
            _accentGoal = null;
        }
        if (_accentGoal == goal) return;
        _accentGoal = goal;
        var glide = new ColorAnimation(goal, TimeSpan.FromMilliseconds(Services.Motion.Reduced ? 1 : 900)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        if (!follow)
            glide.Completed += (_, _) =>
            {
                // back at the theme's: the island takes the theme's own brush again, and with it a theme's later changes
                if (_accentGoal != goal || _coverAccent == null) return;
                Resources.Remove("Accent");
                _coverAccent = null;
                _accentGoal = null;
            };
        _coverAccent.BeginAnimation(SolidColorBrush.ColorProperty, glide);
    }

    /// <summary>The cover's colour fit for an accent: light enough on a dark island, deep enough on a light one; a grey cover keeps the theme's.</summary>
    private Color AccentFrom(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min, l = (max + min) / 2;
        if (d < 0.08) return _accentOfTheme;
        double s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        double h = (max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4) / 6;
        s = Math.Max(s, 0.55);
        l = _settings.DarkTheme ? Math.Clamp(l, 0.55, 0.7) : Math.Clamp(l, 0.36, 0.48);
        double q = l < 0.5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
        byte Channel(double t)
        {
            t = (t % 1 + 1) % 1;
            double v = t < 1 / 6.0 ? p + (q - p) * 6 * t : t < 0.5 ? q : t < 2 / 3.0 ? p + (q - p) * (2 / 3.0 - t) * 6 : p;
            return (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
        }
        return Color.FromRgb(Channel(h + 1 / 3.0), Channel(h), Channel(h - 1 / 3.0));
    }

    // ================================================================ a message: the edge in its app's colour

    private static readonly (string Word, uint Rgb)[] AppColors =
    [
        ("telegram", 0x2AABEE), ("discord", 0x5865F2), ("whatsapp", 0x25D366), ("viber", 0x7360F2), ("slack", 0xE01E5A),
        ("teams", 0x6264A7), ("signal", 0x3A76F0), ("messenger", 0x0084FF), ("instagram", 0xE1306C), ("skype", 0x00AFF0),
        ("gmail", 0xEA4335), ("outlook", 0x0078D4), ("thunderbird", 0x0A84FF), ("zoom", 0x2D8CFF), ("steam", 0x66C0F4), ("vk", 0x0077FF),
    ];

    /// <summary>An app's own colour: known messengers by name, else the strongest colour of its logo, else the accent.</summary>
    private Color AppColor(string app, BitmapSource? logo)
    {
        var words = Regex.Split(app.ToLowerInvariant(), @"[^\p{L}\p{N}]+");
        foreach (var (word, rgb) in AppColors)
            if (words.Contains(word)) return Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        if (logo != null && DominantColor(logo) is Color c && Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) > 60) return c;
        return (TryFindResource("Accent") as SolidColorBrush)?.Color ?? Color.FromRgb(0x0A, 0x84, 0xFF);
    }

    /// <summary>A message came: the island's edge lights up in its app's colour and fades (Settings → Notifications).</summary>
    private void FlashEdge(Color color)
    {
        if (!_settings.NotifyFlash || Services.Motion.Reduced || _hidden || _fullscreenHidden) return;
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        FlashRim.Stroke = brush;
        var flash = new DoubleAnimationUsingKeyFrames();
        flash.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(180)), new SineEase { EasingMode = EasingMode.EaseOut }));
        flash.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(650))));
        flash.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1500)), new SineEase { EasingMode = EasingMode.EaseIn }));
        FlashRim.BeginAnimation(OpacityProperty, flash);
    }

    // ================================================================ night

    /// <summary>The island's night (if chosen): 23:00 to 7:00. The folded island dims, chimes are quieter.</summary>
    private static bool QuietNight => Settings.Current.NightDim && NightAt(DateTime.Now.Hour);

    private static bool NightAt(int hour) => hour is >= 23 or < 7;

    /// <summary>A chime at a part of its loudness (SoundPlayer has no volume of its own).</summary>
    private static void PlayQuietly(string wav, float volume)
    {
        var reader = new NAudio.Wave.WaveFileReader(wav);
        var quiet = new NAudio.Wave.SampleProviders.VolumeSampleProvider(NAudio.Wave.WaveExtensionMethods.ToSampleProvider(reader)) { Volume = volume };
        var output = new NAudio.Wave.WaveOut();
        output.PlaybackStopped += (_, _) => { output.Dispose(); reader.Dispose(); };
        output.Init(new NAudio.Wave.SampleProviders.SampleToWaveProvider(quiet));
        output.Play();
    }
}
