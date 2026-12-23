using System.Windows;
using System.Windows.Media.Animation;

namespace DynamicIsland.Services;

/// <summary>
/// The curve of one of the island's own springs (stiffness k, damping c, mass 1: the same numbers the outline is
/// stepped with), from rest at 0 to 1, over the time it takes to settle. Content animated with it moves exactly as
/// the island's shape does: they arrive together and bounce together.
/// </summary>
public sealed class IslandSpringEase : EasingFunctionBase
{
    public static readonly DependencyProperty StiffnessProperty = DependencyProperty.Register(nameof(Stiffness), typeof(double), typeof(IslandSpringEase), new PropertyMetadata(380.0));
    public static readonly DependencyProperty DampingProperty = DependencyProperty.Register(nameof(Damping), typeof(double), typeof(IslandSpringEase), new PropertyMetadata(24.0));

    public double Stiffness { get => (double)GetValue(StiffnessProperty); set => SetValue(StiffnessProperty, value); }
    public double Damping { get => (double)GetValue(DampingProperty); set => SetValue(DampingProperty, value); }

    public IslandSpringEase() => EasingMode = EasingMode.EaseIn;   // EaseInCore is the whole curve

    /// <summary>How long the spring takes to settle (within a fraction of a percent of its target).</summary>
    public TimeSpan Duration
    {
        get
        {
            double a = Damping / 2, w0 = Math.Sqrt(Math.Max(1, Stiffness));
            double slow = a <= w0 ? a : a - Math.Sqrt(a * a - w0 * w0);   // over-damped: the slower of its two decays
            return TimeSpan.FromSeconds(Math.Clamp(Math.Log(400) / Math.Max(0.1, slow), 0.15, 1.2));
        }
    }

    protected override double EaseInCore(double t)
    {
        if (t >= 1) return 1;
        if (t <= 0) return 0;
        double s = t * Duration.TotalSeconds, a = Damping / 2, w0 = Math.Sqrt(Math.Max(1, Stiffness));
        if (a < w0 - 1e-6)
        {
            double wd = Math.Sqrt(w0 * w0 - a * a);
            return 1 - Math.Exp(-a * s) * (Math.Cos(wd * s) + a / wd * Math.Sin(wd * s));
        }
        if (a <= w0 + 1e-6) return 1 - Math.Exp(-a * s) * (1 + a * s);
        double d = Math.Sqrt(a * a - w0 * w0), r1 = -a + d, r2 = -a - d;
        return 1 - (r2 * Math.Exp(r1 * s) - r1 * Math.Exp(r2 * s)) / (r2 - r1);
    }

    protected override Freezable CreateInstanceCore() => new IslandSpringEase();
}
