namespace DynamicIsland.Services;

/// <summary>
/// A spectrum's bands turned into a few bars that move with the music's beat. Each bar watches its own part of the
/// spectrum (bass on the left, treble on the right) and measures the sound against what that part has done for the
/// last few seconds: the quietest it has been and the loudest. So a kick drum throws the bass bar to the top and it
/// falls back before the next one, in a quiet song as in a loud one; a part that only hums stays low. (Bands read
/// as they are sit between a half and four fifths all the time: the bars just trembled near the top.) Pure.
/// </summary>
public sealed class BeatBars
{
    private readonly (int From, int To)[] _parts;
    private readonly float[] _floor, _ceiling, _shown;

    /// <summary>The bars, 0..1 (left = bass).</summary>
    public float[] Levels { get; }

    /// <summary>How hard the bass hits right now, 0..1.</summary>
    public float Bass { get; private set; }

    public BeatBars(int bars, int bandCount)
    {
        _parts = new (int, int)[bars];
        // the bands are log-spaced already: the lowest sixth (to ~130 Hz) is the first bar's alone when there are
        // few bars, then the rest share evenly
        for (int i = 0; i < bars; i++)
        {
            int from = bars <= 4 ? (i == 0 ? 0 : bandCount / 6 + (i - 1) * (bandCount - bandCount / 6) / (bars - 1)) : i * bandCount / bars;
            int to = bars <= 4 ? (i == 0 ? bandCount / 6 : bandCount / 6 + i * (bandCount - bandCount / 6) / (bars - 1)) : (i + 1) * bandCount / bars;
            _parts[i] = (from, Math.Max(from + 1, Math.Min(bandCount, to)));
        }
        _floor = new float[bars];
        _ceiling = new float[bars];
        _shown = new float[bars];
        Levels = new float[bars];
        Array.Fill(_floor, 1f);
    }

    /// <summary>One frame of bands (0..1, ~30 a second): the bars move on.</summary>
    public void Step(float[] bands)
    {
        float bassHit = 0;
        for (int i = 0; i < _parts.Length; i++)
        {
            var (from, to) = _parts[i];
            float v = 0;
            for (int b = from; b < to && b < bands.Length; b++) v = Math.Max(v, bands[b]);
            // the loudest of late falls back over a few seconds; the quietest rises towards the sound slowly and
            // drops at once
            _ceiling[i] = Math.Max(v, _ceiling[i] - 0.004f);
            _floor[i] = v < _floor[i] ? v : _floor[i] + (v - _floor[i]) * 0.02f;
            float range = Math.Max(0.1f, _ceiling[i] - _floor[i]);
            float target = Math.Clamp((v - _floor[i]) / range, 0, 1);
            target *= target;   // quiet parts stay low, hits stand out
            _shown[i] += (target - _shown[i]) * (target > _shown[i] ? 0.75f : 0.22f);
            Levels[i] = _shown[i];
            if (i == 0) bassHit = target;
        }
        Bass += (bassHit - Bass) * (bassHit > Bass ? 0.8f : 0.2f);
    }

    /// <summary>Music stopped: everything rests and the next song is measured afresh.</summary>
    public void Reset()
    {
        Array.Fill(_floor, 1f);
        Array.Clear(_ceiling);
        Array.Clear(_shown);
        Array.Clear(Levels);
        Bass = 0;
    }
}
