using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class SpringTests
{
    private static Spring Run(MotionSpec.Preset p, double hz, double seconds, double from = 0, double to = 100)
    {
        var s = new Spring(from, p) { Target = to };
        int frames = (int)Math.Round(seconds * hz);
        for (int i = 0; i < frames; i++) s.Step(1 / hz);
        return s;
    }

    [Theory]
    [InlineData(120)]
    [InlineData(144)]
    [InlineData(165)]
    [InlineData(30)]
    public void SamePathAtAnyRefreshRate(double hz)
    {
        foreach (var p in new[] { MotionSpec.Width, MotionSpec.Jelly, MotionSpec.Smooth, MotionSpec.Preset.Of(0.4, 1.6) })
        {
            // 1/3 s is a whole number of frames at every rate here (0.25 s is 7.5 frames at 30 Hz)
            var at60 = Run(p, 60, 1 / 3.0);
            var atHz = Run(p, hz, 1 / 3.0);
            Assert.False(at60.IsSettled);
            Assert.Equal(at60.Value, atHz.Value, 6);
            Assert.Equal(at60.Velocity, atHz.Velocity, 5);
        }
    }

    [Fact]
    public void NewTargetKeepsTheSpeed()
    {
        var s = Run(MotionSpec.Width, 60, 0.1);
        double v = s.Velocity, x = s.Value;
        Assert.True(v > 100);
        s.To(0);
        Assert.Equal(v, s.Velocity);
        s.Step(0.0001);
        Assert.True(s.Value > x, "carries on the way it was going for a moment, no jump back");
        Assert.True(Math.Abs(s.Value - x - v * 0.0001) < 0.01);
    }

    [Fact]
    public void ArrivesExactlyAndStops()
    {
        var s = Run(MotionSpec.Width, 60, 3);
        Assert.True(s.IsSettled);
        Assert.Equal(100, s.Value);
        Assert.Equal(0, s.Velocity);
    }

    [Fact]
    public void SmallScaleChangeIsAnimatedNotSnapped()
    {
        var s = new Spring(1, MotionSpec.Jelly, MotionSpec.Scale) { Target = 1.05 };
        s.Step(1 / 60.0);
        Assert.False(s.IsSettled);
        Assert.InRange(s.Value, 1.0001, 1.03);
    }

    [Fact]
    public void DelayedTargetWaitsThenGoes()
    {
        var s = new Spring(10, MotionSpec.Height);
        s.To(50, 0.05);
        Assert.Equal(50, s.Target);
        Assert.False(s.IsSettled);
        s.Step(0.03);
        Assert.Equal(10, s.Value);
        s.Step(0.03);
        Assert.True(s.Value > 10);
        s.To(80, 0.05);   // already on its way: the new target waits, the motion goes on
        double before = s.Value;
        s.Step(0.01);
        Assert.True(s.Value > before);
    }

    [Fact]
    public void LongFrameIsCut()
    {
        var a = new Spring(0, MotionSpec.Width) { Target = 100 };
        var b = new Spring(0, MotionSpec.Width) { Target = 100 };
        a.Step(0.5);
        b.Step(MotionSpec.MaxStep);
        Assert.Equal(b.Value, a.Value, 9);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(2.0)]
    public void CalmSpringNeverOvershoots(double ratio)
    {
        var s = new Spring(0, MotionSpec.Preset.Of(0.35, ratio)) { Target = 100 };
        double max = 0;
        for (int i = 0; i < 300; i++) { s.Step(1 / 144.0); max = Math.Max(max, s.Value); }
        Assert.True(max <= 100 + 1e-9);
        Assert.True(s.IsSettled);
    }

    [Fact]
    public void PresetsMeanWhatTheySay()
    {
        var p = MotionSpec.Preset.Of(0.4, 0.55);
        double w = Math.Sqrt(p.Stiffness / p.Mass), ratio = p.Damping / (2 * Math.Sqrt(p.Stiffness * p.Mass));
        Assert.Equal(2 * Math.PI / 0.4, w, 9);
        Assert.Equal(0.55, ratio, 9);
        var calm = p.Calm;
        Assert.Equal(1, calm.Damping / (2 * Math.Sqrt(calm.Stiffness * calm.Mass)), 9);
        var fast = p.Faster(2);
        Assert.Equal(0.55, fast.Damping / (2 * Math.Sqrt(fast.Stiffness * fast.Mass)), 9);
        Assert.Equal(2 * w, Math.Sqrt(fast.Stiffness / fast.Mass), 9);
    }

    [Fact]
    public void FastIsTheOldOneSixtyFiveTimesStiffer()
    {
        var f = MotionSpec.Width.Faster(MotionSpec.FastFactor);
        Assert.Equal(380 * 1.65, f.Stiffness, 9);
        Assert.Equal(24 * Math.Sqrt(1.65), f.Damping, 9);
    }
}
