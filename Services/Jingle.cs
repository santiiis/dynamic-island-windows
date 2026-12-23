using System.IO;
using NAudio.Wave;

namespace DynamicIsland.Services;

/// <summary>
/// A quiet sleigh-bell jingle (~0.7 s), synthesized once — no sound file: each shake is a handful of bright,
/// slightly detuned bell partials ringing out over a tiny burst of noise, four shakes in a little rhythm.
/// </summary>
public static class Jingle
{
    private const int Rate = 44100;
    private static byte[]? _pcm;
    private static DateTime _lastPlayed;

    /// <summary>The 16-bit mono samples (built on first use).</summary>
    internal static byte[] Pcm => _pcm ??= Build();

    private static byte[] Build()
    {
        var rnd = new Random(31);
        int n = (int)(Rate * 0.75);
        var buf = new double[n];
        foreach (var (at, gain) in new[] { (0.0, 1.0), (0.085, 0.8), (0.17, 0.9), (0.33, 0.7) })
        {
            int start = (int)(at * Rate);
            double[] partials = [2650, 3970, 5310, 6880, 8350];
            var detune = partials.Select(_ => 1 + (rnd.NextDouble() - 0.5) * 0.02).ToArray();
            for (int i = start; i < n; i++)
            {
                double t = (i - start) / (double)Rate;
                double env = Math.Exp(-t / 0.11);
                if (env < 0.002) break;
                double v = 0;
                for (int k = 0; k < partials.Length; k++) v += Math.Sin(Math.Tau * partials[k] * detune[k] * t) / (k + 1.5);
                double noise = (rnd.NextDouble() * 2 - 1) * Math.Exp(-t / 0.012) * 0.6;   // the shake itself
                buf[i] += gain * (v * env + noise);
            }
        }
        double peak = buf.Max(Math.Abs);
        var pcm = new byte[n * 2];
        for (int i = 0; i < n; i++)
        {
            double fade = i > n - 2000 ? (n - i) / 2000.0 : 1;
            short s = (short)(buf[i] / peak * fade * 0.9 * short.MaxValue);
            pcm[i * 2] = (byte)s;
            pcm[i * 2 + 1] = (byte)(s >> 8);
        }
        return pcm;
    }

    /// <summary>Play it quietly (at most once every 20 s, so opening and closing the island isn't a carol).</summary>
    public static void Play(float volume = 0.18f)
    {
        if ((DateTime.UtcNow - _lastPlayed).TotalSeconds < 20) return;
        _lastPlayed = DateTime.UtcNow;
        try
        {
            var stream = new RawSourceWaveStream(new MemoryStream(Pcm), new WaveFormat(Rate, 16, 1));
            var output = new WaveOut();
            output.Init(stream);
            output.Volume = Math.Clamp(volume, 0, 1);
            output.PlaybackStopped += (_, _) => { output.Dispose(); stream.Dispose(); };
            output.Play();
        }
        catch (Exception e) { Log.Write("jingle: " + e.Message); }
    }
}
