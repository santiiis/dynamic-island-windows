using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>The bars follow the beat: a kick throws the bass bar up and it falls back; a steady hum stays low.</summary>
public class BeatBarsTests
{
    private static float[] Bands(float bass, float rest)
    {
        var b = new float[AudioVisualizer.BandCount];
        for (int i = 0; i < b.Length; i++) b[i] = i < b.Length / 6 ? bass : rest;
        return b;
    }

    [Fact]
    public void A_kick_every_half_second_moves_the_bass_bar_up_and_down()
    {
        var bars = new BeatBars(4, AudioVisualizer.BandCount);
        float highest = 0, lowestAfterWarmUp = 1;
        for (int frame = 0; frame < 30 * 8; frame++)
        {
            // loud music all the time (bands near the top), the bass kicking for 3 frames of every 15
            bool kick = frame % 15 < 3;
            bars.Step(Bands(kick ? 0.86f : 0.70f, 0.72f));
            if (frame < 60) continue;
            highest = Math.Max(highest, bars.Levels[0]);
            if (frame % 15 == 14) lowestAfterWarmUp = Math.Min(lowestAfterWarmUp, bars.Levels[0]);
        }
        Assert.True(highest > 0.75, $"the kick reaches the top ({highest:0.00})");
        Assert.True(lowestAfterWarmUp < 0.25, $"and falls back before the next one ({lowestAfterWarmUp:0.00})");
    }

    [Fact]
    public void A_steady_sound_does_not_hold_the_bars_at_the_top()
    {
        var bars = new BeatBars(4, AudioVisualizer.BandCount);
        for (int frame = 0; frame < 30 * 6; frame++) bars.Step(Bands(0.75f, 0.68f));
        Assert.All(bars.Levels, l => Assert.True(l < 0.2, $"a hum stays low ({l:0.00})"));
    }

    [Fact]
    public void A_quiet_song_moves_the_bars_as_much_as_a_loud_one()
    {
        float Swing(float low, float high)
        {
            var bars = new BeatBars(4, AudioVisualizer.BandCount);
            float max = 0;
            for (int frame = 0; frame < 30 * 6; frame++)
            {
                bars.Step(Bands(frame % 15 < 3 ? high : low, low));
                if (frame > 90) max = Math.Max(max, bars.Levels[0]);
            }
            return max;
        }
        Assert.InRange(Swing(0.30f, 0.42f), 0.7, 1.0);
        Assert.InRange(Swing(0.70f, 0.86f), 0.7, 1.0);
    }

    [Fact]
    public void Twenty_four_bars_cover_every_band()
    {
        var bars = new BeatBars(24, AudioVisualizer.BandCount);
        var b = new float[AudioVisualizer.BandCount];
        b[^1] = 1;   // only the highest band
        for (int i = 0; i < 10; i++) bars.Step(i % 2 == 0 ? b : new float[AudioVisualizer.BandCount]);
        Assert.True(bars.Levels[^1] > 0, "the last bar hears the highest band");
    }
}
