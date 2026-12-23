using System.Windows;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class MomentsTests
{
    [Theory]
    [InlineData("10:59", "11:00", new[] { 1, 2, 4 })]
    [InlineData("9:59", "10:00", new[] { 1, 2, 4, 5 })]
    [InlineData("05:00", "04:59", new[] { 1, 2, 4 })]
    [InlineData("1:00:00", "59:59", new[] { 1, 2, 4, 5, 7 })]
    [InlineData("42%", "43%", new[] { 2 })]
    [InlineData("12:30", "12:30", new int[0])]
    public void OnlyTheDigitsThatChangedRoll(string was, string now, int[] fromRight)
    {
        Assert.Equal(fromRight, MainWindow.ChangedFromRight(was, now));
    }

    [Theory]
    [InlineData("timer", true)]
    [InlineData("focus", true)]
    [InlineData("sleep", true)]
    [InlineData("event", true)]
    [InlineData("game", false)]       // frames a second: a new number every second
    [InlineData("download", false)]
    [InlineData("progress", false)]
    [InlineData("discord", false)]
    [InlineData(null, false)]
    public void OnlyCountdownsRollTheirDigits(string? live, bool rolls)
    {
        Assert.Equal(rolls, MainWindow.RollsDigits(live));
    }

    [Fact]
    public void TheBubblesNeckTearsWhereItIsTold()
    {
        var c1 = new Point(0, 0);
        Assert.NotNull(Views.Goo.Neck(c1, 18, new Point(39, 0), 10, tear: 40));
        Assert.Null(Views.Goo.Neck(c1, 18, new Point(41, 0), 10, tear: 40));
        // without a tear the neck reaches as far as it always did (the menu's drops use it so)
        Assert.NotNull(Views.Goo.Neck(c1, 18, new Point(44, 0), 10));
        Assert.Null(Views.Goo.Neck(c1, 18, new Point(46, 0), 10));
    }

    private static double Ratio(MotionSpec.Preset p) => p.Damping / (2 * Math.Sqrt(p.Stiffness * p.Mass));

    [Fact]
    public void ThePressGoesDownCalmAndComesBackWithABounce()
    {
        Assert.True(Ratio(MotionSpec.PressDown) >= 0.85);
        Assert.True(Ratio(MotionSpec.Press) < 0.7);
        var s = new Spring(100, MotionSpec.PressDown) { Target = MotionSpec.PressScale * 100 };
        double low = 100;
        for (int i = 0; i < 60; i++) { s.Step(1 / 60.0); low = Math.Min(low, s.Value); }
        Assert.True(low > MotionSpec.PressScale * 100 - 0.1);
    }

    [Fact]
    public void ItComesOutOfAPointPastItsSizeAndBack()
    {
        foreach (var p in new[] { MotionSpec.EmergeWidth, MotionSpec.EmergeHeight })
        {
            var s = new Spring(MotionSpec.EmergeDot, p) { Target = 300 };
            double high = 0;
            for (int i = 0; i < 120; i++) { s.Step(1 / 60.0); high = Math.Max(high, s.Value); }
            double past = (high - 300) / (300 - MotionSpec.EmergeDot);
            Assert.InRange(past, 0.02, 0.12);   // a light overshoot, not a wobble (the width a few %, the height a little more)
            Assert.Equal(300, s.Value, 0);
        }
    }

    [Fact]
    public void TheShakeIsShortAndDiesOut()
    {
        var s = new Spring(0, MotionSpec.Shake) { Velocity = MotionSpec.ShakeKick };
        double wide = 0;
        for (int i = 0; i < 30; i++) { s.Step(1 / 60.0); wide = Math.Max(wide, Math.Abs(s.Value)); }
        Assert.InRange(wide, 3, 12);
        for (int i = 0; i < 30; i++) s.Step(1 / 60.0);
        Assert.True(Math.Abs(s.Value) < 0.3);
    }
}
