using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Numbers that change: digits turn over like a drum (only those that changed), and rings of progress follow their
/// value on a spring instead of jumping.
/// </summary>
public partial class MainWindow
{
    // ---------------------------------------------------------------- the drum

    // A line that rolls keeps its text still and draws nothing of the digits that change: those are small text blocks of
    // their own on a layer over it, moved only by their transforms. Animating the line's own TextEffects instead
    // re-laid and re-drew its text every frame: a timer's roll each second cost about 17% of a core, this a fraction.
    private sealed class Drum
    {
        public required Canvas Layer;
        public TextEffect[] Hides = [];
        public int Gen;
    }

    private readonly Dictionary<TextBlock, Drum> _drums = [];

    /// <summary>Digits may roll here: not on a side, not with light graphics or Windows' animations off.</summary>
    private bool DrumAllowed => !_upright && !Lite && !Services.Motion.Reduced && Look("clock.roll", "1") == "1";

    /// <summary>Whose numbers in the pill roll: countdowns (a timer, do-not-disturb, the sleep timer, minutes to an event), not measures.</summary>
    internal static bool RollsDigits(string? live) => live is "timer" or "focus" or "sleep" or "event";

    /// <summary>The effects that keep a rolling line's changing digits undrawn (its layer draws them), for its owner to keep among its own.</summary>
    private TextEffect[] Rolling(TextBlock tb) => _drums.TryGetValue(tb, out var d) ? d.Hides : [];

    /// <summary>The positions that differ, counted from the right ("9:59" → "10:00" lines up from the right).</summary>
    internal static List<int> ChangedFromRight(string was, string now)
    {
        var list = new List<int>();
        for (int i = 1; i <= Math.Max(was.Length, now.Length); i++)
        {
            char a = i <= was.Length ? was[^i] : '\0', b = i <= now.Length ? now[^i] : '\0';
            if (a != b && (char.IsDigit(a) || char.IsDigit(b))) list.Add(i);
        }
        return list;
    }

    /// <summary>
    /// The digits that changed turn over: the old ones roll up out of the line, the new ones up into it from below,
    /// right to left, on a spring (MotionSpec.Digit). The text must already be the new one; the line's TextEffects
    /// get the hiding ones added (an owner that rebuilds them keeps <see cref="Rolling"/> among its own).
    /// </summary>
    private void RollDigits(TextBlock tb, string was, string now)
    {
        StopDrum(tb);
        var changed = ChangedFromRight(was, now);
        if (changed.Count == 0 || tb.ActualHeight < 1 || tb.Parent is not Grid host) return;
        if (!_drums.TryGetValue(tb, out var d))
        {
            // over the line, in its cell: a canvas asks for no room, so the cell keeps the size the line gives it
            var layer = new Canvas { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            host.Children.Insert(host.Children.IndexOf(tb) + 1, layer);
            _drums[tb] = d = new Drum { Layer = layer };
        }
        var lay = d.Layer;
        Grid.SetColumn(lay, Grid.GetColumn(tb)); Grid.SetRow(lay, Grid.GetRow(tb));
        Grid.SetColumnSpan(lay, Grid.GetColumnSpan(tb)); Grid.SetRowSpan(lay, Grid.GetRowSpan(tb));
        lay.Visibility = Visibility.Visible;
        host.UpdateLayout();   // the new text and the layer laid out: the digits' places are read from them
        double rise = Math.Max(6, tb.ActualHeight + 1);   // a whole line and a pixel: no part of a digit stays behind
        var at = tb.TranslatePoint(new Point(tb.Padding.Left, tb.Padding.Top), lay);
        var clip = new RectangleGeometry(new Rect(-10000, at.Y - tb.Padding.Top, 20000, tb.ActualHeight));
        clip.Freeze();
        lay.Clip = clip;

        var face = new Typeface(tb.FontFamily, tb.FontStyle, tb.FontWeight, tb.FontStretch);
        double dip = VisualTreeHelper.GetDpi(tb).PixelsPerDip;
        double Wide(string text) => new FormattedText(text, System.Globalization.CultureInfo.CurrentUICulture, tb.FlowDirection, face,
            tb.FontSize, Brushes.Black, dip).WidthIncludingTrailingWhitespace;
        double box = tb.ActualWidth - tb.Padding.Left - tb.Padding.Right, nowW = Wide(now), wasW = Wide(was);
        // where a text starts in the line's box as it is laid out now (the old one too, as if it were still there)
        double Start(double w) => tb.TextAlignment switch { TextAlignment.Center => (box - w) / 2, TextAlignment.Right => box - w, _ => 0 }
                                  + (tb.HorizontalAlignment switch { HorizontalAlignment.Center => (nowW - w) / 2, HorizontalAlignment.Right => nowW - w, _ => 0 });
        double nowX = at.X + Start(nowW), wasX = at.X + Start(wasW);

        var ease = new IslandSpringEase { Stiffness = MotionSpec.Digit.Stiffness, Damping = MotionSpec.Digit.Damping };
        ease.Freeze();
        var dur = ease.Duration;
        var hides = new List<TextEffect>();
        int n = 0;
        foreach (int i in changed)
        {
            var begin = TimeSpan.FromSeconds(MotionSpec.DigitStagger * n++);
            if (i <= now.Length && char.IsDigit(now[^i]))
            {
                int k = now.Length - i;
                Roll(now[k], nowX + Wide(now[..k]), rise, 0);
                hides.Add(new TextEffect { PositionStart = k, PositionCount = 1, Foreground = Brushes.Transparent });
            }
            if (i <= was.Length && char.IsDigit(was[^i]))
            {
                int k = was.Length - i;
                Roll(was[k], wasX + Wide(was[..k]), 0, -rise);
            }

            void Roll(char c, double x, double from, double to)
            {
                var g = new TextBlock
                {
                    Text = c.ToString(), FontFamily = tb.FontFamily, FontSize = tb.FontSize, FontWeight = tb.FontWeight,
                    FontStyle = tb.FontStyle, FontStretch = tb.FontStretch, Foreground = tb.Foreground, Effect = tb.Effect,
                    UseLayoutRounding = false,   // at the digit's own place to the fraction, as the line draws it
                };
                var move = new TranslateTransform(0, from);
                g.RenderTransform = move;
                Canvas.SetLeft(g, x);
                Canvas.SetTop(g, at.Y);
                lay.Children.Add(g);
                move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(from, to, dur) { EasingFunction = ease, BeginTime = begin });
            }
        }
        d.Hides = [.. hides];
        var keep = tb.TextEffects?.ToList() ?? [];
        tb.TextEffects = new TextEffectCollection(keep.Concat(d.Hides));
        int gen = d.Gen;
        var end = new System.Windows.Threading.DispatcherTimer { Interval = dur + TimeSpan.FromSeconds(MotionSpec.DigitStagger * n + 0.05) };
        end.Tick += (_, _) =>
        {
            end.Stop();
            if (d.Gen == gen) StopDrum(tb);
        };
        end.Start();
    }

    /// <summary>The roll is over (or something else took the line): the layer empties, the line draws all its digits again.</summary>
    private void StopDrum(TextBlock tb)
    {
        if (!_drums.TryGetValue(tb, out var d)) return;
        d.Gen++;
        if (d.Layer.Children.Count > 0) d.Layer.Children.Clear();
        d.Layer.Visibility = Visibility.Collapsed;
        if (d.Hides.Length == 0) return;
        var hides = d.Hides;
        d.Hides = [];
        if (tb.TextEffects is not { } fx) return;
        var keep = fx.Where(e => Array.IndexOf(hides, e) < 0).ToList();
        if (keep.Count == 0) tb.ClearValue(TextBlock.TextEffectsProperty);
        else tb.TextEffects = new TextEffectCollection(keep);
    }

    /// <summary>A line of numbers takes a new text: the digits that changed roll, if they may.</summary>
    private void SetRolling(TextBlock tb, string text, bool roll)
    {
        string was = tb.Text;
        if (was == text) return;
        tb.Text = text;
        long now = Environment.TickCount64;
        bool often = _changedAt.TryGetValue(tb, out long at) && now - at < MotionSpec.DigitCalm * 1000;
        _changedAt[tb] = now;
        if (!roll || often || was.Length == 0 || !DrumAllowed) { StopDrum(tb); return; }
        RollDigits(tb, was, text);
    }

    private readonly Dictionary<TextBlock, long> _changedAt = [];

    // ---------------------------------------------------------------- rings of progress

    private readonly Spring _liveRingAt = new(0, MotionSpec.Progress, MotionSpec.Fraction), _timerRingAt = new(0, MotionSpec.Progress, MotionSpec.Fraction);

    /// <summary>
    /// A ring takes a new value: a step big enough to see glides there on a spring; a small one (a long timer's
    /// second), a turn back (a spinner going round, a new job) or a first value just lands.
    /// </summary>
    private void SetRing(Path ring, Spring at, double size, double thickness, double fraction, bool glide)
    {
        if (fraction <= 0) { ring.Data = null; at.Snap(0); return; }
        double px = Math.Abs(fraction - at.Target) * Math.PI * (size - thickness);
        if (!glide || ring.Data == null || px < MotionSpec.ProgressVisible || fraction < at.Value - 0.3 || Services.Motion.Reduced || Lite)
        {
            at.Snap(fraction);
            ring.Data = RingGeometry(size, thickness, fraction);
            return;
        }
        if (at.Target == fraction) return;
        at.To(fraction);
        StartRendering();
    }

    /// <summary>Every frame: the rings on their way. True while one still moves.</summary>
    private bool StepRings(double dt)
    {
        bool moving = false;
        if (!_liveRingAt.IsSettled)
        {
            _liveRingAt.Step(dt);
            LiveRing.Data = RingGeometry(22, 2.5, _liveRingAt.Value);
            moving = true;
        }
        if (!_timerRingAt.IsSettled)
        {
            _timerRingAt.Step(dt);
            TimerRing.Data = RingGeometry(132, 7, _timerRingAt.Value);
            moving = true;
        }
        return moving;
    }
}
