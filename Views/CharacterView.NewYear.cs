using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DynamicIsland.Views;

/// <summary>
/// The New Year: Ded Moroz, his reindeer and his elf helper, and a Santa hat that sits right on the head of every
/// character. Where a head is differs from one character to the next (ears, antennae, a flame's tip), so the head's
/// top is found in the drawing itself, once per character and size: the highest row where the body is wide enough
/// to be a head, not an ear or a feeler.
/// </summary>
public sealed partial class CharacterView
{
    /// <summary>The New Year: a Santa hat on the character's head (the three New Year ones wear their own).</summary>
    public bool Hat { get; set; }

    private static bool OwnHat(string kind) => kind is "santa" or "elf" or "none" or "pulse";

    /// <summary>Characters seen from the side: how far right of the middle their head is.</summary>
    private static readonly Dictionary<string, double> FaceAt = new() { ["dino"] = 8.5, ["fish"] = 4.5, ["moon"] = -4 };

    private readonly record struct HeadTop(double Dx, double Dy, double Width, double FollowsY);
    private static readonly Dictionary<(string Kind, int W, int H), HeadTop> Heads = [];
    private bool _measuring;

    /// <summary>The top of the head relative to the centre of the box: found by drawing the character once, unseen.</summary>
    private HeadTop FindHead(double w, double h, double cx, double cy)
    {
        var key = (Kind, (int)Math.Round(w), (int)Math.Round(h));
        if (Heads.TryGetValue(key, out var head)) return head;
        const double k = 4;   // drawn 4× larger: the head's edge to a quarter of a DIP
        (double Row, double Mid, double Width)? Scan(double y)
        {
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen())
            {
                dc.PushTransform(new ScaleTransform(k, k));
                DrawBody(dc, w, cx, cy, y, CharacterMood.Idle);
                dc.Pop();
            }
            int pw = Math.Max(1, (int)(w * k)), ph = Math.Max(1, (int)(h * k));
            var bmp = new RenderTargetBitmap(pw, ph, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(v);
            var px = new byte[pw * ph * 4];
            bmp.CopyPixels(px, pw * 4, 0);
            // side-on characters: the head is not in the middle
            double face = cx + FaceAt.GetValueOrDefault(Kind);
            int c = (int)(face * k), lo = (int)((face - w * 0.36) * k), hi = (int)((face + w * 0.36) * k);
            lo = Math.Max(0, lo); hi = Math.Min(pw - 1, hi);
            bool On(int x, int r) => px[(r * pw + x) * 4 + 3] > 60;
            // the head: the highest row where the body runs wide through the middle (ears and feelers are thin, off to the sides)
            for (int r = 0; r < ph; r++)
            {
                if (!On(c, r)) continue;
                int a = c, b = c;
                while (a > lo && On(a - 1, r)) a--;
                while (b < hi && On(b + 1, r)) b++;
                if (b - a + 1 >= w * k * 0.2) return (r / k, (a + b) / 2.0 / k, (b - a + 1) / k);
            }
            // nothing in the middle (two eyes on their own): the top of what is there
            for (int r = 0; r < ph; r++)
            {
                int total = 0, first = -1, last = -1;
                for (int x = lo; x <= hi; x++) if (On(x, r)) { total++; if (first < 0) first = x; last = x; }
                if (total >= w * k * 0.25) return (r / k, (first + last) / 2.0 / k, (last - first + 1) / k);
            }
            return null;
        }
        _measuring = true;
        var emotion = _emoNow;
        _emoNow = Emotion.None;   // measured as it usually looks, not mid-emotion
        try
        {
            var at = Scan(cy);
            var up = Scan(cy - 2);   // drawn 2 DIP higher: does this character hop with the music and breathing?
            if (at is not { } a) head = new HeadTop(0, -h * 0.4, w * 0.5, 1);
            else
            {
                // the hat's width: the head a little below its top
                double width = Math.Clamp(a.Width * 0.8, w * 0.3, w * 0.46);
                head = new HeadTop(a.Mid - cx, a.Row - cy, width, up is { } u && Math.Abs(a.Row - u.Row - 2) < 0.6 ? 1 : 0);
            }
        }
        finally { _measuring = false; _emoNow = emotion; }
        Heads[key] = head;
        return head;
    }

#if DEBUG
    /// <summary>Tests: every character, with and without the hat, drawn large on one dark sheet.</summary>
    internal static BitmapSource TestSheet()
    {
        const int cols = 8, cell = 34, zoom = 6;
        var kinds = All.Select(a => a.Id).Where(k => k != "none").ToList();
        int rows = (kinds.Count + cols - 1) / cols;
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x14, 0x16, 0x1E)), null, new Rect(0, 0, cols * cell * 2, rows * cell));
            for (int i = 0; i < kinds.Count; i++)
                foreach (var hat in new[] { false, true })
                {
                    var ch = new CharacterView { Kind = kinds[i], Hat = hat, Margin = new Thickness(2, 10, 2, 2) };
                    var box = new System.Windows.Controls.Grid { Children = { ch } };
                    box.Measure(new Size(34, 34)); box.Arrange(new Rect(0, 0, 34, 34));
                    var b = new RenderTargetBitmap(34 * zoom, 34 * zoom, 96 * zoom, 96 * zoom, PixelFormats.Pbgra32);
                    b.Render(box);
                    double x = (i % cols) * cell * 2 + (hat ? cell : 0), y = (i / cols) * cell;
                    dc.DrawImage(b, new Rect(x, y, 34, 34));
                }
        }
        var sheet = new RenderTargetBitmap(cols * cell * 2 * zoom, rows * cell * zoom, 96 * zoom, 96 * zoom, PixelFormats.Pbgra32);
        sheet.Render(v);
        return sheet;
    }
#endif

    private static readonly Brush HatVelvet = Frozen(new LinearGradientBrush(
        [new GradientStop(Color.FromRgb(0xF2, 0x44, 0x3E), 0), new GradientStop(Color.FromRgb(0xD3, 0x22, 0x2A), 0.55), new GradientStop(Color.FromRgb(0x9E, 0x12, 0x1C), 1)], new Point(0, 0), new Point(1, 1)));
    private static readonly Brush HatFur = Frozen(new LinearGradientBrush(Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0xDC, 0xE2, 0xEA), 90));
    private static readonly Pen HatFold = FrozenPen(Frozen(new SolidColorBrush(Color.FromArgb(0x55, 0x6E, 0x08, 0x10))), 0.5);

    /// <summary>
    /// A Santa hat on the head: a soft red cap whose tip flops over to the side and sways, a fluffy white brim
    /// across the top of the head, a pompom. Sized to the head.
    /// </summary>
    private void DrawHat(DrawingContext dc, double w, double h, double cx, double cy, double y)
    {
        var head = FindHead(w, h, cx, cy);
        double s = head.Width / 13;
        double hx = cx + head.Dx, top = cy + head.Dy + (y - cy) * head.FollowsY;   // the head's top, where it is now
        double brim = top + 1.5 * s;                                                // the brim sits on the head, over its top
        double sway = Math.Sin(_t * 1.6) * 0.9 + (Mood == CharacterMood.Music ? Math.Sin(_t * 7) * 1.2 * (0.4 + _beat) : 0);
        var tip = new Point(hx + 7.4 * s + sway * 0.6 * s, brim - 4.4 * s + Math.Abs(sway) * 0.2 * s);
        var cap = new StreamGeometry();
        using (var c = cap.Open())
        {
            c.BeginFigure(new Point(hx - 6.2 * s, brim), true, true);
            c.BezierTo(new Point(hx - 5.6 * s, brim - 5.2 * s), new Point(hx + 1.5 * s, brim - 7.6 * s), new Point(hx + 5.2 * s, brim - 6 * s), true, true);
            c.BezierTo(new Point(hx + 6.6 * s, brim - 5.4 * s), new Point(tip.X - 0.6 * s, tip.Y - 1.4 * s), tip, true, true);
            c.BezierTo(new Point(tip.X - 2.2 * s, tip.Y + 0.4 * s), new Point(hx + 4.8 * s, brim - 3.4 * s), new Point(hx + 6.2 * s, brim), true, true);
        }
        cap.Freeze();
        dc.DrawGeometry(HatVelvet, null, cap);
        // a fold where the tip bends over
        dc.DrawLine(HatFold, new Point(hx + 3.4 * s, brim - 5.4 * s), new Point(hx + 5.4 * s, brim - 3.8 * s));
        // the fluffy brim: a row of soft bumps
        var fur = new StreamGeometry();
        using (var c = fur.Open())
        {
            double l = hx - 7 * s, r = hx + 7 * s, t = brim - 1.4 * s, b = brim + 1.6 * s;
            c.BeginFigure(new Point(l + 1.2 * s, b), true, true);
            c.ArcTo(new Point(l + 1.2 * s, t), new Size(1.5 * s, 1.5 * s), 0, false, SweepDirection.Clockwise, true, true);
            int bumps = 5;
            for (int i = 1; i <= bumps; i++)
                c.ArcTo(new Point(l + 1.2 * s + (r - l - 2.4 * s) * i / bumps, t + (i % 2 == 0 ? 0 : 0.25 * s)), new Size(1.6 * s, 1.1 * s), 0, false, SweepDirection.Clockwise, true, true);
            c.ArcTo(new Point(r - 1.2 * s, b), new Size(1.5 * s, 1.5 * s), 0, false, SweepDirection.Clockwise, true, true);
            for (int i = bumps - 1; i >= 0; i--)
                c.ArcTo(new Point(l + 1.2 * s + (r - l - 2.4 * s) * i / bumps, b - (i % 2 == 0 ? 0 : 0.2 * s)), new Size(1.6 * s, 1.0 * s), 0, false, SweepDirection.Clockwise, true, true);
        }
        fur.Freeze();
        dc.DrawGeometry(HatFur, null, fur);
        // the pompom, with a little shade
        double pr = 1.9 * s;
        dc.DrawEllipse(HatFur, null, tip, pr, pr);
        dc.DrawEllipse(Paper, null, new Point(tip.X - pr * 0.3, tip.Y - pr * 0.3), pr * 0.45, pr * 0.45);
    }

    // ---------------------------------------------------------------- Ded Moroz, his reindeer, his elf

    private static readonly Brush Skin = Rgb(0xFF, 0xD7, 0xB8), SkinShade = Rgb(0xF2, 0xB8, 0x98),
        Beard = Frozen(new LinearGradientBrush(Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0xDD, 0xE4, 0xEE), 90)),
        Fur = Rgb(0x9C, 0x62, 0x3A), FurLight = Rgb(0xD9, 0xA8, 0x7A), Antler = Rgb(0xE8, 0xC9, 0x96), RedNose = Frozen(new RadialGradientBrush(Color.FromRgb(0xFF, 0x6B, 0x6B), Color.FromRgb(0xD3, 0x14, 0x22))),
        ElfGreen = Frozen(new LinearGradientBrush(Color.FromRgb(0x46, 0xC0, 0x5C), Color.FromRgb(0x1E, 0x8A, 0x3A), 70)), Gold = Rgb(0xFF, 0xC8, 0x3D);
    private static readonly Pen AntlerPen = FrozenPen(Antler, 1.5), AntlerTip = FrozenPen(Antler, 1.1);

    /// <summary>Ded Moroz: a round rosy face, bushy white brows and beard, a red hat with white fur.</summary>
    private void DrawSanta(DrawingContext dc, double cx, double y, CharacterMood mood)
    {
        dc.DrawEllipse(Skin, null, new Point(cx, y + 0.4), 7.2, 6.4);
        // the beard: soft clouds under the face, and a moustache
        var beard = new StreamGeometry();
        using (var c = beard.Open())
        {
            c.BeginFigure(new Point(cx - 7.4, y + 1), true, true);
            c.BezierTo(new Point(cx - 8.6, y + 7), new Point(cx - 4, y + 11), new Point(cx, y + 10.6), true, true);
            c.BezierTo(new Point(cx + 4, y + 11), new Point(cx + 8.6, y + 7), new Point(cx + 7.4, y + 1), true, true);
            c.BezierTo(new Point(cx + 5, y + 4.4), new Point(cx - 5, y + 4.4), new Point(cx - 7.4, y + 1), true, true);
        }
        beard.Freeze();
        dc.DrawGeometry(Beard, null, beard);
        dc.DrawEllipse(Beard, null, new Point(cx - 2.2, y + 3.6), 2.6, 1.5);
        dc.DrawEllipse(Beard, null, new Point(cx + 2.2, y + 3.6), 2.6, 1.5);
        dc.DrawEllipse(Rgb(0xF2, 0x8C, 0x82), null, new Point(cx, y + 2.2), 1.3, 1.1);   // the nose
        Blush(dc, cx - 5, y + 1.6, 1.5);
        Blush(dc, cx + 5, y + 1.6, 1.5);
        DarkEyes(dc, cx, y - 0.8, 2.7, 1.25, 1.45, mood);
        // bushy brows
        dc.DrawEllipse(Beard, null, new Point(cx - 2.9, y - 3), 1.9, 0.8);
        dc.DrawEllipse(Beard, null, new Point(cx + 2.9, y - 3), 1.9, 0.8);
        // his hat: red, the tip flopping to the side, white fur
        double sway = Math.Sin(_t * 1.4) * 0.6 + (mood == CharacterMood.Music ? Math.Sin(_t * 7) * (0.5 + _beat) : 0);
        var hat = new StreamGeometry();
        using (var c = hat.Open())
        {
            c.BeginFigure(new Point(cx - 7.4, y - 3.6), true, true);
            c.BezierTo(new Point(cx - 6.5, y - 10), new Point(cx + 2, y - 12), new Point(cx + 6, y - 9.6), true, true);
            c.BezierTo(new Point(cx + 8.5, y - 8.4), new Point(cx + 9.6 + sway, y - 6.4), new Point(cx + 10.2 + sway, y - 4.6), true, true);
            c.BezierTo(new Point(cx + 8.6, y - 5.6), new Point(cx + 6.6, y - 6.4), new Point(cx + 7.4, y - 3.6), true, true);
        }
        hat.Freeze();
        dc.DrawGeometry(HatVelvet, null, hat);
        dc.DrawRoundedRectangle(HatFur, null, new Rect(cx - 8, y - 5.4, 16, 2.8), 1.4, 1.4);
        dc.DrawEllipse(HatFur, null, new Point(cx + 10.2 + sway, y - 4.2), 1.8, 1.8);
        if (mood is CharacterMood.Happy or CharacterMood.Music) Mouth(dc, cx, y + 5.4, mood, 1.4, Rgb(0xB0, 0x3A, 0x3A));
    }

    /// <summary>His reindeer: a brown face with a light muzzle, branching antlers, little ears and a shiny red nose.</summary>
    private void DrawReindeer(DrawingContext dc, double cx, double y, CharacterMood mood)
    {
        foreach (var side in new[] { -1, 1 })
        {
            // antlers: a main branch with two tines, curving up and out
            double bx = cx + side * 3.4, by = y - 4.6;
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(bx, by), false, false);
                c.BezierTo(new Point(bx + side * 1.4, by - 3), new Point(bx + side * 4.2, by - 4.2), new Point(bx + side * 6.2, by - 7.2), true, true);
                c.BeginFigure(new Point(bx + side * 1.6, by - 2.8), false, false);
                c.LineTo(new Point(bx + side * 0.6, by - 6.2), true, true);
                c.BeginFigure(new Point(bx + side * 4, by - 4.6), false, false);
                c.LineTo(new Point(bx + side * 3.6, by - 7.8), true, true);
            }
            g.Freeze();
            dc.DrawGeometry(null, AntlerPen, g);
            // ears, sideways
            dc.PushTransform(new RotateTransform(side * 28, cx + side * 7.6, y - 2.4));
            dc.DrawEllipse(Fur, null, new Point(cx + side * 7.6, y - 2.4), 2.8, 1.5);
            dc.DrawEllipse(FurLight, null, new Point(cx + side * 7.8, y - 2.4), 1.6, 0.7);
            dc.Pop();
        }
        dc.DrawEllipse(Fur, null, new Point(cx, y + 0.6), 6.8, 6.6);
        dc.DrawEllipse(FurLight, null, new Point(cx, y + 4.4), 4.6, 3.4);
        DarkEyes(dc, cx, y - 0.8, 2.9, 1.35, 1.6, mood);
        // the nose shines, brighter with the music
        double glow = mood == CharacterMood.Music ? 0.5 + _beat * 0.5 : 0.35 + Math.Sin(_t * 2) * 0.1;
        dc.PushOpacity(glow);
        dc.DrawEllipse(Frozen(new RadialGradientBrush(Color.FromArgb(0xC0, 0xFF, 0x50, 0x50), Color.FromArgb(0, 0xFF, 0x50, 0x50))), null, new Point(cx, y + 3.2), 4.2, 3.6);
        dc.Pop();
        dc.DrawEllipse(RedNose, null, new Point(cx, y + 3.2), 2, 1.7);
        dc.DrawEllipse(Paper, null, new Point(cx - 0.7, y + 2.6), 0.55, 0.45);
        if (mood is CharacterMood.Happy or CharacterMood.Music) Mouth(dc, cx, y + 6, mood, 1.2, Ink);
    }

    /// <summary>His elf: a round face with pointed ears, freckles, a green hat with a striped brim and a little bell.</summary>
    private void DrawElf(DrawingContext dc, double cx, double y, CharacterMood mood)
    {
        foreach (var side in new[] { -1, 1 })
        {
            dc.DrawGeometry(Skin, null, Poly(cx + side * 5.6, y - 1.6, cx + side * 11, y - 4.6, cx + side * 6.6, y + 2.2));
            dc.DrawGeometry(SkinShade, null, Poly(cx + side * 6.6, y - 1, cx + side * 9.6, y - 3.6, cx + side * 7, y + 0.8));
        }
        dc.DrawEllipse(Skin, null, new Point(cx, y + 1), 6.6, 6.2);
        Blush(dc, cx - 4.4, y + 2.6, 1.4);
        Blush(dc, cx + 4.4, y + 2.6, 1.4);
        foreach (var (fx, fy) in new[] { (-4.6, 1.2), (-3.6, 1.9), (3.8, 1.3), (4.7, 2.0) })
            dc.DrawEllipse(SkinShade, null, new Point(cx + fx, y + fy), 0.35, 0.35);
        DarkEyes(dc, cx, y + 0.2, 2.6, 1.25, 1.45, mood);
        Mouth(dc, cx, y + 4, mood == CharacterMood.Idle ? CharacterMood.Happy : mood, 1.4, Rgb(0xB0, 0x4A, 0x3A));
        // the hat: a tall green cone leaning back, its tip curling over, a bell at the end
        double sway = Math.Sin(_t * 1.5) * 0.8 + (mood == CharacterMood.Music ? Math.Sin(_t * 7) * (0.6 + _beat) : 0);
        var bell = new Point(cx - 9.4 + sway, y - 6.6);
        var hat = new StreamGeometry();
        using (var c = hat.Open())
        {
            c.BeginFigure(new Point(cx - 6.8, y - 3), true, true);
            c.BezierTo(new Point(cx - 5, y - 9), new Point(cx + 0.5, y - 12.4), new Point(cx - 4.2, y - 11.6), true, true);
            c.BezierTo(new Point(cx - 7.4, y - 11), new Point(bell.X + 0.8, bell.Y - 2), bell, true, true);
            c.BezierTo(new Point(bell.X + 2.6, bell.Y - 0.6), new Point(cx - 2.4, y - 9.4), new Point(cx + 6.8, y - 3), true, true);
        }
        hat.Freeze();
        dc.DrawGeometry(ElfGreen, null, hat);
        // the brim: red and white stripes
        dc.PushClip(new RectangleGeometry(new Rect(cx - 7.6, y - 4.6, 15.2, 2.6), 1.3, 1.3));
        dc.DrawRectangle(Rgb(0xE5, 0x38, 0x3B), null, new Rect(cx - 7.6, y - 4.6, 15.2, 2.6));
        for (double x = cx - 7.6; x < cx + 7.6; x += 2.4)
            dc.DrawGeometry(Paper, null, Poly(x, y - 2, x + 1.2, y - 2, x + 2.4, y - 4.6, x + 1.2, y - 4.6));
        dc.Pop();
        dc.DrawEllipse(Gold, null, bell, 1.5, 1.5);
        dc.DrawEllipse(Paper, null, new Point(bell.X - 0.5, bell.Y - 0.5), 0.45, 0.45);
    }
}
