using System.Diagnostics;
using System.IO;

using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;
using WinImaging = global::Windows.Graphics.Imaging;
using WinOcr = global::Windows.Media.Ocr;
using ZXing;

namespace DynamicIsland.Services;

/// <summary>Screen capture, OCR (built into Windows), QR decoding and translation.</summary>
public static class CaptureService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public static string PicturesFolder
    {
        get
        {
            var root = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            var dir = Path.Combine(root, "Dynamic Island");          // folder from before the rename
            if (!Directory.Exists(dir)) dir = Path.Combine(root, "Atoll");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    /// <summary>Whole virtual desktop (all monitors), in physical pixels.</summary>
    public static (BitmapSource Image, Drawing.Rectangle Bounds) CaptureDesktop()
    {
        var bounds = System.Windows.Forms.SystemInformation.VirtualScreen;
        return (CaptureRect(bounds), bounds);
    }

    /// <summary>The monitor under the mouse.</summary>
    public static BitmapSource CaptureMonitorUnderCursor()
    {
        var screen = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position);
        return CaptureRect(screen.Bounds);
    }

    public static BitmapSource CaptureRect(Drawing.Rectangle r)
    {
        using var bmp = new Drawing.Bitmap(r.Width, r.Height, Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Drawing.Graphics.FromImage(bmp))
            g.CopyFromScreen(r.Left, r.Top, 0, 0, bmp.Size, Drawing.CopyPixelOperation.SourceCopy);

        var h = bmp.GetHbitmap();
        try
        {
            var src = Imaging.CreateBitmapSourceFromHBitmap(h, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        finally { DeleteObject(h); }
    }

    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] private static extern bool StretchBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, int rop);

    private static Drawing.Bitmap? _small;

    /// <summary>
    /// A screen area shrunk to (w, h) pixels, as BGRA bytes (reuses one buffer). For the frosted glass:
    /// it's blurred anyway, so a quarter of the resolution looks the same and costs a fraction.
    /// Plain StretchBlt leaves layered windows (the island itself) out of the picture.
    /// </summary>
    /// <summary>Like CaptureSmall, but from a picture of the desktop taken earlier (whose top-left is at screen point at).</summary>
    public static byte[]? CropSmall(Drawing.Bitmap plate, Drawing.Point at, Drawing.Rectangle r, int w, int h, byte[]? buffer)
    {
        if (w < 1 || h < 1 || r.Width < 1 || r.Height < 1) return null;
        using var small = new Drawing.Bitmap(w, h, Drawing.Imaging.PixelFormat.Format32bppRgb);
        using (var g = Drawing.Graphics.FromImage(small))
        {
            g.InterpolationMode = Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            g.DrawImage(plate, new Drawing.Rectangle(0, 0, w, h), new Drawing.Rectangle(r.Left - at.X, r.Top - at.Y, r.Width, r.Height), Drawing.GraphicsUnit.Pixel);
        }
        if (buffer == null || buffer.Length != w * h * 4) buffer = new byte[w * h * 4];
        var data = small.LockBits(new Drawing.Rectangle(0, 0, w, h), Drawing.Imaging.ImageLockMode.ReadOnly, Drawing.Imaging.PixelFormat.Format32bppRgb);
        try { for (int y = 0; y < h; y++) Marshal.Copy(data.Scan0 + y * data.Stride, buffer, y * w * 4, w * 4); }
        finally { small.UnlockBits(data); }
        return buffer;
    }

    private static readonly object SmallLock = new();

    /// <summary>Any thread (the glass's grab loop and the one-off grabs share the small bitmap).</summary>
    public static byte[]? CaptureSmall(Drawing.Rectangle r, int w, int h, byte[]? buffer)
    {
        if (w < 1 || h < 1 || r.Width < 1 || r.Height < 1) return null;
        lock (SmallLock) return CaptureSmallLocked(r, w, h, buffer);
    }

    private static byte[]? CaptureSmallLocked(Drawing.Rectangle r, int w, int h, byte[]? buffer)
    {
        if (_small == null || _small.Width != w || _small.Height != h)
        {
            _small?.Dispose();
            _small = new Drawing.Bitmap(w, h, Drawing.Imaging.PixelFormat.Format32bppRgb);
        }
        using (var g = Drawing.Graphics.FromImage(_small))
        {
            var dst = g.GetHdc();
            var screen = GetDC(IntPtr.Zero);
            try
            {
                SetStretchBltMode(dst, 4);   // HALFTONE: averages the pixels instead of skipping them
                StretchBlt(dst, 0, 0, w, h, screen, r.Left, r.Top, r.Width, r.Height, 0x00CC0020);
            }
            finally { ReleaseDC(IntPtr.Zero, screen); g.ReleaseHdc(dst); }
        }
        if (buffer == null || buffer.Length != w * h * 4) buffer = new byte[w * h * 4];
        var data = _small.LockBits(new Drawing.Rectangle(0, 0, w, h), Drawing.Imaging.ImageLockMode.ReadOnly, Drawing.Imaging.PixelFormat.Format32bppRgb);
        try { for (int y = 0; y < h; y++) Marshal.Copy(data.Scan0 + y * data.Stride, buffer, y * w * 4, w * 4); }
        finally { _small.UnlockBits(data); }
        return buffer;
    }

    public static BitmapSource Crop(BitmapSource src, Int32Rect rect)
    {
        var c = new CroppedBitmap(src, rect);
        c.Freeze();
        return c;
    }

    public static string SavePng(BitmapSource bmp, string? path = null)
    {
        path ??= Path.Combine(PicturesFolder, L.T("Скриншот") + DateTime.Now.ToString(" yyyy-MM-dd HH-mm-ss") + ".png");
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        enc.Save(fs);
        return path;
    }

    /// <summary>The file selected in File Explorer.</summary>
    public static void Reveal(string path)
    {
        try { using var _ = Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }); }
        catch (Exception ex) { Log.Write("reveal screenshot: " + ex.Message); }
    }

    private static byte[] ToBgra(
BitmapSource bmp, out int w, out int h)
    {
        var conv = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
        w = conv.PixelWidth;
        h = conv.PixelHeight;
        var bytes = new byte[w * h * 4];
        conv.CopyPixels(bytes, w * 4, 0);
        return bytes;
    }

    // ------------------------------------------------------------------ OCR

    public static async Task<string> RecognizeTextAsync(BitmapSource bmp)
    {
        var engine = WinOcr.OcrEngine.TryCreateFromUserProfileLanguages()
                     ?? WinOcr.OcrEngine.TryCreateFromLanguage(new global::Windows.Globalization.Language("en-US"));
        if (engine == null) throw new InvalidOperationException(L.T("В Windows не установлен язык для распознавания текста"));

        var src = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
        src.Freeze();
        int sw = src.PixelWidth, sh = src.PixelHeight;
        var px = new byte[sw * sh * 4];
        src.CopyPixels(px, sw * 4, 0);
        var edge = EdgeColor(px, sw, sh);
        var whole = new Int32Rect(0, 0, sw, sh);

        // Windows' OCR misses a line that touches the picture's edge: a margin of the picture's own background goes
        // round it first. Small crops read better larger; very wide ones may come out too small then: both are
        // tried, the one with more text wins.
        double up = sh < 300 ? Math.Min(3, 300.0 / sh) : 1;
        var best = new List<(double Top, double Bottom, string Text)>();
        foreach (var k in up > 1.01 ? new[] { up, 1.0 } : [1.0])
        {
            var lines = await ReadLinesAsync(engine, src, edge, whole, k);
            if (lines.Sum(l => Letters(l.Text)) > best.Sum(l => Letters(l.Text))) best = lines;
        }
        // a row of text Windows gave nothing for (it drops a "word" of a hundred letters, a long link; beta 1: the
        // first of two lines was lost): read again in pieces, joined back
        foreach (var (top, bottom) in InkRows(px, sw, sh, edge))
            if (!best.Any(l => l.Top < bottom - 1 && l.Bottom > top + 1))
            {
                var text = await ReadInPiecesAsync(engine, src, px, sw, sh, edge, top, bottom);
                if (text.Length > 0) best.Add((top, bottom, text));
            }
        return string.Join(Environment.NewLine, best.OrderBy(l => l.Top).Select(l => l.Text)).Trim();
    }

    private static int Letters(string s) => s.Count(char.IsLetterOrDigit);

    /// <summary>The lines read in this part of the picture at scale k, with where they are (rows of the picture).</summary>
    private static async Task<List<(double Top, double Bottom, string Text)>> ReadLinesAsync(WinOcr.OcrEngine engine, BitmapSource src, Color edge, Int32Rect part, double k)
    {
        var (input, pad, kk) = Padded(src, edge, part, k);
        var bgra = ToBgra(input, out int w, out int h);
        using var sb = new WinImaging.SoftwareBitmap(WinImaging.BitmapPixelFormat.Bgra8, w, h, WinImaging.BitmapAlphaMode.Premultiplied);
        sb.CopyFromBuffer(System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(bgra));
        var result = await engine.RecognizeAsync(sb);
        var lines = new List<(double, double, string)>();
        foreach (var line in result.Lines)
        {
            if (line.Words.Count == 0) continue;
            double top = line.Words.Min(x => x.BoundingRect.Y), bottom = line.Words.Max(x => x.BoundingRect.Y + x.BoundingRect.Height);
            lines.Add(((top - pad) / kk + part.Y, (bottom - pad) / kk + part.Y, line.Text));
        }
        return lines;
    }

    /// <summary>A row of text read in pieces of a couple of dozen letters, cut where there is a gap between letters.</summary>
    private static async Task<string> ReadInPiecesAsync(WinOcr.OcrEngine engine, BitmapSource src, byte[] px, int sw, int sh, Color edge, int top, int bottom)
    {
        int y0 = Math.Max(0, top - 3), y1 = Math.Min(sh, bottom + 3), bh = Math.Max(1, y1 - y0);
        var ink = new bool[sw];
        for (int x = 0; x < sw; x++)
            for (int y = y0; y < y1 && !ink[x]; y++) ink[x] = IsInk(px, sw, x, y, edge);
        int first = Array.IndexOf(ink, true), last = Array.LastIndexOf(ink, true);
        if (first < 0) return "";
        int target = Math.Max(bh * 8, 100);   // about two dozen letters: a longer piece without a space can still be dropped
        double k = Math.Clamp(48.0 / bh, 1, 3);
        var text = new System.Text.StringBuilder();
        for (int x = first; x <= last;)
        {
            int end = Math.Min(last + 1, x + target);
            if (end <= last)
            {
                // the widest gap near the cut
                int bestCut = end, bestGap = 0;
                for (int c = Math.Max(x + target / 2, first); c < Math.Min(last, x + target + target / 3); c++)
                {
                    if (ink[c]) continue;
                    int g = c; while (g < last && !ink[g]) g++;
                    if (g - c > bestGap) { bestGap = g - c; bestCut = c + (g - c) / 2; }
                    c = g;
                }
                end = bestCut;
            }
            var piece = await ReadLinesAsync(engine, src, edge, new Int32Rect(x, y0, Math.Max(1, end - x), bh), k);
            string t = string.Join(" ", piece.Select(p => p.Text)).Trim();
            if (t.Length > 0)
            {
                // a space only where the cut fell in a gap as wide as a space
                int gap = 0; while (end + gap <= last && !ink[end + gap]) gap++;
                int before = 0; while (end - 1 - before >= x && !ink[end - 1 - before]) before++;
                text.Append(t);
                if (end <= last) text.Append(gap + before > bh * 0.3 ? " " : "");
            }
            x = end;
            while (x <= last && !ink[x]) x++;
        }
        return text.ToString().Trim();
    }

    /// <summary>The bands of rows that have text in them (pixels well apart from the background).</summary>
    private static List<(int Top, int Bottom)> InkRows(byte[] px, int sw, int sh, Color edge)
    {
        var rows = new List<(int, int)>();
        int need = Math.Max(1, sw / 400), start = -1, quiet = 0;
        for (int y = 0; y <= sh; y++)
        {
            bool inked = false;
            if (y < sh) { int c = 0; for (int x = 0; x < sw && c < need; x++) if (IsInk(px, sw, x, y, edge)) c++; inked = c >= need; }
            if (inked) { if (start < 0) start = y; quiet = 0; }
            else if (start >= 0 && (++quiet > 2 || y == sh))
            {
                int bottom = y - quiet + 1;
                if (bottom - start >= 4) rows.Add((start, bottom));
                start = -1; quiet = 0;
            }
        }
        return rows;
    }

    private static bool IsInk(byte[] px, int sw, int x, int y, Color edge)
    {
        int i = (y * sw + x) * 4;
        int d = Math.Abs(px[i] - edge.B) + Math.Abs(px[i + 1] - edge.G) + Math.Abs(px[i + 2] - edge.R);
        return d > 150;
    }

    /// <summary>The colour round the picture's edge (its background, most likely).</summary>
    private static Color EdgeColor(byte[] px, int sw, int sh)
    {
        long r = 0, g = 0, b = 0, n = 0;
        void At(int x, int y) { int i = (y * sw + x) * 4; b += px[i]; g += px[i + 1]; r += px[i + 2]; n++; }
        for (int x = 0; x < sw; x += Math.Max(1, sw / 200)) { At(x, 0); At(x, sh - 1); }
        for (int y = 0; y < sh; y += Math.Max(1, sh / 200)) { At(0, y); At(sw - 1, y); }
        return n == 0 ? Colors.White : Color.FromRgb((byte)(r / n), (byte)(g / n), (byte)(b / n));
    }

    /// <summary>
    /// A part of the picture at scale k with a margin round it in the background colour (a sixth of its height,
    /// 12 to 40 px), all within the size Windows' OCR takes. Returns the margin and the scale it really got.
    /// </summary>
    private static (BitmapSource Image, double Pad, double K) Padded(BitmapSource src, Color edge, Int32Rect part, double k)
    {
        BitmapSource piece = part.X == 0 && part.Y == 0 && part.Width == src.PixelWidth && part.Height == src.PixelHeight ? src : new CroppedBitmap(src, part);
        int sw = part.Width, sh = part.Height;
        double pad = Math.Clamp(sh * k / 6, 12, 40);
        double fit = Math.Min(1, (WinOcr.OcrEngine.MaxImageDimension - 2 * pad) / Math.Max(sw * k, sh * k));
        k *= fit;
        int w = (int)Math.Ceiling(sw * k + 2 * pad), h = (int)Math.Ceiling(sh * k + 2 * pad);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(edge), null, new Rect(0, 0, w, h));
            dc.DrawImage(piece, new Rect(pad, pad, sw * k, sh * k));
        }
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return (rtb, pad, k);
    }

    // ------------------------------------------------------------------- QR

    public static string? DecodeQr(BitmapSource bmp)
    {
        var bgra = ToBgra(bmp, out int w, out int h);
        var source = new RGBLuminanceSource(bgra, w, h, RGBLuminanceSource.BitmapFormat.BGRA32);
        var reader = new BarcodeReaderGeneric
        {
            AutoRotate = true,
            Options = { TryHarder = true, TryInverted = true },
        };
        return reader.Decode(source)?.Text;
    }

    // ------------------------------------------------------------ translate

    /// <summary>Google Translate public endpoint (no key). Only called when the user presses "Перевести".</summary>
    public static async Task<string> TranslateAsync(string text, string to)
        => (await TranslateDetailedAsync(text, to)).Text;

    /// <summary>
    /// Translate with Google's public endpoint. If the text is already in the target language
    /// (a Russian text "to Russian"), it goes the other way - to English, or to Russian when the target is English.
    /// </summary>
    public static async Task<(string Text, string From, string To)> TranslateDetailedAsync(string text, string to)
    {
        var (result, from) = await TranslateOnceAsync(text, to);
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase) || result.Trim() == text.Trim())
        {
            // already in the target language: go to English, or to Russian/the UI language when the target is English
            var other = !to.Equals("en", StringComparison.OrdinalIgnoreCase) ? "en" : Loc.Lang != "en" ? Loc.Lang : "ru";
            (result, from) = await TranslateOnceAsync(text, other);
            return (result, from, other);
        }
        return (result, from, to);
    }

    private static async Task<(string Text, string From)> TranslateOnceAsync(string text, string to)
    {
        using var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["q"] = text });
        var url = $"https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl={Uri.EscapeDataString(to)}&dt=t";
        using var resp = await Http.PostAsync(url, content);
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var sb = new System.Text.StringBuilder();
        foreach (var part in doc.RootElement[0].EnumerateArray())
            if (part.ValueKind == JsonValueKind.Array && part[0].ValueKind == JsonValueKind.String)
                sb.Append(part[0].GetString());
        var from = doc.RootElement.GetArrayLength() > 2 && doc.RootElement[2].ValueKind == JsonValueKind.String
            ? doc.RootElement[2].GetString() ?? "" : "";
        return (sb.ToString(), from);
    }

    // ----------------------------------------------------------- clean text

    public static string CleanText(string s)
    {
        s = s.Replace(' ', ' ')
             .Replace("​", "").Replace("‌", "").Replace("‍", "").Replace("﻿", "")
             .Replace("\r\n", "\n").Replace('\r', '\n')
             .Replace('“', '"').Replace('”', '"').Replace('„', '"').Replace('«', '"').Replace('»', '"')
             .Replace('‘', '\'').Replace('’', '\'')
             .Replace('\t', ' ');
        var lines = s.Split('\n').Select(l => System.Text.RegularExpressions.Regex.Replace(l, " {2,}", " ").Trim());
        var joined = string.Join(Environment.NewLine, lines);
        return System.Text.RegularExpressions.Regex.Replace(joined, @"(\r?\n){3,}", Environment.NewLine + Environment.NewLine).Trim();
    }
}
