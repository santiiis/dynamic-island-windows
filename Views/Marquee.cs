using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DynamicIsland.Services;

namespace DynamicIsland.Views;

/// <summary>
/// A line too long for its place drifts slowly to its end, rests, and glides back, instead of ending in "…".
/// With reduced motion it is cut with "…" as before. Only runs while it can be seen.
/// </summary>
public sealed class Marquee : Decorator
{
    private const double Speed = 30, Tail = 16;   // DIPs a second; the faded strip at the right edge
    private readonly TranslateTransform _shift = new();
    private double _overflow = -1;

    public Marquee()
    {
        ClipToBounds = true;
        IsVisibleChanged += (_, _) => Restart();
    }

    /// <summary>How far the line reaches past its place (0: it fits). For tests.</summary>
    internal double Overflow => Math.Max(0, _overflow);

    internal bool Drifting => _shift.HasAnimatedProperties;

    protected override Size MeasureOverride(Size available)
    {
        if (Child == null) return default;
        Child.Measure(Motion.Reduced ? available : new Size(double.PositiveInfinity, available.Height));
        var want = Child.DesiredSize;
        return new Size(Math.Min(want.Width, available.Width), want.Height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        if (Child == null) return final;
        double full = Motion.Reduced ? final.Width : Math.Max(final.Width, Child.DesiredSize.Width);
        Child.Arrange(new Rect(0, 0, full, final.Height));
        double overflow = full - final.Width;
        if (Math.Abs(overflow - _overflow) > 0.5)
        {
            _overflow = overflow;
            Dispatcher.BeginInvoke(Restart);   // not inside the layout pass
        }
        return final;
    }

    private void Restart()
    {
        if (Child == null) return;
        Child.RenderTransform = _shift;
        _shift.BeginAnimation(TranslateTransform.XProperty, null);
        _shift.X = 0;
        if (_overflow < 1 || !IsVisible || Motion.Reduced) { OpacityMask = null; return; }
        // the last letter comes clear of the faded strip before it rests
        double run = _overflow + Tail + 4, t = 2.2;
        var drift = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
        drift.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t))));
        t += run / Speed;
        drift.KeyFrames.Add(new LinearDoubleKeyFrame(-run, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t))));
        t += 1.6;
        drift.KeyFrames.Add(new LinearDoubleKeyFrame(-run, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t))));
        t += Math.Clamp(run / 120, 0.4, 1.2);
        drift.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t)), new SineEase { EasingMode = EasingMode.EaseInOut }));
        Timeline.SetDesiredFrameRate(drift, 30);   // the layered island is read back each frame: a slow drift needs no more
        _shift.BeginAnimation(TranslateTransform.XProperty, drift);

        // the right edge fades out: there is more of the line
        double w = Math.Max(ActualWidth, Tail + 1);
        var fade = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(w - Tail, 0), EndPoint = new Point(w, 0) };
        fade.GradientStops.Add(new GradientStop(Colors.Black, 0));
        fade.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
        fade.Freeze();
        OpacityMask = fade;
    }
}
