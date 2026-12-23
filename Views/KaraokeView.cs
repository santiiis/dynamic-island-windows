using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace DynamicIsland.Views;

/// <summary>
/// The line being sung, in the folded island. The whole line is shown (the island sizes itself to it), light
/// runs across the words as they are sung, and a new line springs up from below while the old one leaves.
/// Drawn in code and animated every frame while it is visible.
/// </summary>
public sealed class KaraokeView : FrameworkElement
{
    /// <summary>The widest a line may be; longer ones are set a little smaller, then cut with an ellipsis.</summary>
    public double MaxLineWidth { get; set; } = 620;
    /// <summary>The colour of the light's leading edge (the album's colour); null = the app accent.</summary>
    public Color? Tint { get; set; }

    private string _text = "";
    private FormattedText? _line, _old;
    private double _scale = 1, _oldScale = 1;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _changedAt = -10;
    private TimeSpan _start, _length = TimeSpan.FromSeconds(3), _position;
    private double _positionAt;
    private bool _playing;
    private bool _ticking;
    /// <summary>How long each character takes (pauses at dashes and commas), and the width sung after k characters.</summary>
    private double[] _weights = [];
    private double[] _prefix = [0];

    public KaraokeView()
    {
        Height = 20;
        ClipToBounds = true;
        IsHitTestVisible = false;
        IsVisibleChanged += (_, _) => Hook();
    }

    public string Text => _text;

    /// <summary>Where the view books the time its frames take (the island's performance report).</summary>
    public Action<string, long>? Spent { get; set; }

    /// <summary>A new line starts: its words, when it starts in the song and when the next one does.</summary>
    public void SetLine(string text, TimeSpan start, TimeSpan next)
    {
        // the same words again (a repeated "Hey!", a chorus line twice) are a new line all the same: the light starts over
        if (text == _text && start == _start) return;
        _old = _line; _oldScale = _scale;
        _text = text;
        _line = Format(text, out _scale);
        _weights = KaraokeTiming.Weights(text);
        _prefix = new double[text.Length + 1];
        for (int k = 1; k <= text.Length; k++) _prefix[k] = Format(text[..k], out _, _scale).WidthIncludingTrailingWhitespace;
        _changedAt = _clock.Elapsed.TotalSeconds;
        _start = start;
        // the light fills the time to the next line (the singing does), with pauses at dashes and commas;
        // earlier it ran at a fixed letter speed and finished before the singer (seen on a photo of the island)
        _length = TimeSpan.FromSeconds(KaraokeTiming.Duration(text, (next - start).TotalSeconds));
        InvalidateMeasure();
        InvalidateVisual();
        Hook();
    }

    /// <summary>Where the song is now (called a few times a second; in between the view counts by itself).</summary>
    public void Sync(TimeSpan position, bool playing)
    {
        _position = position;
        _positionAt = _clock.Elapsed.TotalSeconds;
        _playing = playing;
        Hook();
    }

    private FormattedText Format(string text, out double scale, double? fixedScale = null)
    {
        var face = new Typeface(TextElement.GetFontFamily(this), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (fixedScale is { } fs) { scale = fs; return new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, 13 * fs, Brushes.White, dpi); }
        var f = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, 13, Brushes.White, dpi);
        scale = 1;
        if (f.Width > MaxLineWidth)
        {
            scale = Math.Max(0.8, MaxLineWidth / f.Width);
            f = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, 13 * scale, Brushes.White, dpi)
            { MaxTextWidth = MaxLineWidth, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        }
        return f;
    }

    protected override Size MeasureOverride(Size availableSize) => new(_line == null ? 0 : Math.Ceiling(Math.Min(_line.Width, MaxLineWidth)) + 2, 20);

    /// <summary>Paused, or the line fully lit and the new one arrived: nothing moves.</summary>
    private bool Still => _clock.Elapsed.TotalSeconds - _changedAt > 0.8 && (!_playing || Progress() >= 1);

    /// <summary>
    /// Frames only while the line moves. A handler on CompositionTarget.Rendering makes WPF draw every frame
    /// even when it returns at once, so a still line keeps none (1.8.0 kept it while visible: CPU load).
    /// </summary>
    private void Hook()
    {
        bool want = IsVisible && !Still;
        if (want == _ticking) return;
        _ticking = want;
        if (want) CompositionTarget.Rendering += OnFrame; else CompositionTarget.Rendering -= OnFrame;
    }

    private double _drawnAt = -1;

    private void OnFrame(object? sender, EventArgs e)
    {
        // the light creeps along a letter at a time: 30 frames a second are as smooth to the eye; the change of line
        // (the old one sliding off) keeps the screen's own rate
        double now = _clock.Elapsed.TotalSeconds;
        if (now - _changedAt > 0.8 && now - _drawnAt < 1 / 31.0) return;
        _drawnAt = now;
        long t0 = Stopwatch.GetTimestamp();
        Step();
        Spent?.Invoke("frame: karaoke", Stopwatch.GetTimestamp() - t0);
    }

    private void Step()
    {
        InvalidateVisual();   // the last frame draws the line as it stays
        if (Still) Hook();
    }

    private double Progress()
    {
        double now = _position.TotalSeconds + (_playing ? _clock.Elapsed.TotalSeconds - _positionAt : 0);
        return Math.Clamp((now - _start.TotalSeconds) / Math.Max(0.3, _length.TotalSeconds), 0, 1);
    }

    protected override void OnRender(DrawingContext dc)
    {
        long t0 = Stopwatch.GetTimestamp();
        Draw(dc);
        Spent?.Invoke("karaoke draw", Stopwatch.GetTimestamp() - t0);
    }

    private void Draw(DrawingContext dc)
    {
        if (_line == null) return;
        double w = ActualWidth, h = ActualHeight;
        double t = _clock.Elapsed.TotalSeconds - _changedAt;
        var fg = (TryFindResource("Fg") as SolidColorBrush)?.Color ?? Colors.White;
        var accent = Tint ?? (TryFindResource("Accent") as SolidColorBrush)?.Color ?? fg;

        // the line that was: lifts off and fades
        if (_old != null && t < 0.22)
        {
            double k = t / 0.22, ease = 1 - (1 - k) * (1 - k);
            _old.SetForegroundBrush(new SolidColorBrush(Color.FromArgb((byte)(fg.A * 0.55 * (1 - k)), fg.R, fg.G, fg.B)));
            dc.DrawText(_old, new Point((w - _old.Width) / 2, (h - _old.Height) / 2 - 11 * ease));
        }

        // the line that is: springs up from below, light running across it as it is sung; the share of time is
        // turned into the share of the line's width actually sung (pauses hold the light after a dash)
        double p = Progress();
        if (p < 1 && _prefix.Length > 1 && _line.Width > 0)
        {
            double c = KaraokeTiming.CharAt(_weights, p);
            int k = Math.Clamp((int)c, 0, _prefix.Length - 1), k2 = Math.Min(k + 1, _prefix.Length - 1);
            p = Math.Clamp((_prefix[k] + (_prefix[k2] - _prefix[k]) * (c - k)) / _line.Width, 0, 1);
        }
        double rise = 13 * Math.Exp(-8.5 * t) * Math.Cos(13 * t);          // a soft spring: up, a touch past, settle
        double x = (w - _line.Width) / 2, y = (h - _line.Height) / 2;
        var dim = Color.FromArgb((byte)(fg.A * 0.42), fg.R, fg.G, fg.B);
        _line.SetForegroundBrush(SungBrush(fg, accent, dim, p, x, _line.Width));

        double grow = 1 - 0.07 * Math.Exp(-9 * t);
        double alpha = Math.Clamp(t / 0.16, 0, 1);
        dc.PushOpacity(alpha);
        dc.PushTransform(new ScaleTransform(grow, grow, w / 2, h / 2));
        dc.DrawText(_line, new Point(x, y + rise));
        dc.Pop();
        dc.Pop();
    }

    /// <summary>
    /// The light over a line drawn from <paramref name="x"/> and <paramref name="width"/> wide, lit up to share
    /// <paramref name="p"/>. In absolute coordinates: relative to its bounding box the gradient restarts on every
    /// glyph run, and Chinese, Japanese or Korean drawn by a fallback font is split into several runs.
    /// </summary>
    public static Brush SungBrush(Color fg, Color accent, Color dim, double p, double x, double width)
    {
        if (p >= 1) return new SolidColorBrush(fg);
        const double edge = 0.05;
        var g = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(x, 0), EndPoint = new Point(x + Math.Max(1, width), 0) };
        g.GradientStops.Add(new GradientStop(fg, 0));
        g.GradientStops.Add(new GradientStop(fg, Math.Max(0, p - edge)));
        g.GradientStops.Add(new GradientStop(Blend(fg, accent, 0.75), p));
        g.GradientStops.Add(new GradientStop(dim, Math.Min(1, p + edge)));
        g.GradientStops.Add(new GradientStop(dim, 1));
        return g;
    }

    private static Color Blend(Color a, Color b, double t) => Color.FromArgb(255,
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
}
