using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DynamicIsland.Views;

/// <summary>
/// Soft round dots (snowflakes, glows) as small ready-made pictures. Drawn as a picture, a dot costs the island a
/// fraction of what an ellipse filled with a radial gradient does: measured, some seventy falling snowflakes drawn
/// as gradient ellipses took the island from 60 to 40 frames a second while it opened and folded.
/// </summary>
internal static class Sprites
{
    /// <summary>How many strengths each dot comes in (its transparency is built into the picture).</summary>
    public const int Levels = 9;

    private static readonly Dictionary<(int Kind, Color, Color, int), BitmapSource> Cache = [];

    private static int Level(double strength) => (int)Math.Round(Math.Clamp(strength, 0, 1) * (Levels - 1));

    /// <summary>A dot fading from <paramref name="inner"/> at its centre to <paramref name="outer"/> at its rim, at this strength (0..1).</summary>
    public static BitmapSource Dot(Color inner, Color outer, double strength)
    {
        int level = Level(strength);
        if (Cache.TryGetValue((0, inner, outer, level), out var bmp)) return bmp;
        bmp = Paint(24, t => (inner.A + (outer.A - inner.A) * t, Mix(inner.R, outer.R, t), Mix(inner.G, outer.G, t), Mix(inner.B, outer.B, t)), level / (double)(Levels - 1));
        Cache[(0, inner, outer, level)] = bmp;
        return bmp;
    }

    /// <summary>
    /// A coloured glow: strong in the middle, a soft skirt to nothing at the rim (the garland's lights), at this
    /// strength (0..1).
    /// </summary>
    public static BitmapSource Glow(Color c, double strength)
    {
        int level = Level(strength);
        if (Cache.TryGetValue((1, c, c, level), out var bmp)) return bmp;
        bmp = Paint(32, t => (t < 0.45 ? 0xB0 + (0x40 - 0xB0) * t / 0.45 : 0x40 * (1 - (t - 0.45) / 0.55), c.R, c.G, c.B), level / (double)(Levels - 1));
        Cache[(1, c, c, level)] = bmp;
        return bmp;
    }

    private static double Mix(byte a, byte b, double t) => a + (b - a) * t;

    /// <summary>A round picture: at each distance t from the centre (0..1 at the rim) the colour (alpha, red, green, blue), all alpha times k.</summary>
    private static BitmapSource Paint(int size, Func<double, (double A, double R, double G, double B)> at, double k)
    {
        var px = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                double dx = (x + 0.5) / (size / 2.0) - 1, dy = (y + 0.5) / (size / 2.0) - 1;
                double t = Math.Sqrt(dx * dx + dy * dy);
                if (t >= 1) continue;
                var c = at(t);
                double a = Math.Clamp(c.A / 255 * k, 0, 1);
                int i = (y * size + x) * 4;
                px[i] = (byte)Math.Round(c.B * a);       // premultiplied BGRA
                px[i + 1] = (byte)Math.Round(c.G * a);
                px[i + 2] = (byte)Math.Round(c.R * a);
                px[i + 3] = (byte)Math.Round(255 * a);
            }
        var bmp = BitmapSource.Create(size, size, 96, 96, PixelFormats.Pbgra32, null, px, size * 4);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>All <see cref="Levels"/> strengths of one dot, weakest first.</summary>
    public static BitmapSource[] Dots(Color inner, Color outer) =>
        Enumerable.Range(0, Levels).Select(i => Dot(inner, outer, i / (double)(Levels - 1))).ToArray();
}
