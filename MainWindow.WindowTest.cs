#if DEBUG
using System.Windows;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland;

public partial class MainWindow
{
    /// <summary>
    /// Test (--run windowtest dir, with --cover, and --window composed or layered): over backdrops of our own (light,
    /// dark) the window shows the backdrop around the island (see-through where nothing is drawn), and it takes clicks
    /// on the island's outline only — not at a corner outside the outline, not on the shadow, not far off — folded,
    /// open and put away (the handle), also after the window has moved.
    /// </summary>
    private async Task RunWindowTestAsync(string dir)
    {
        Settings.ReadOnly = true;
        _settings.ExpandOnHover = false; NoClickOutside = true; _settings.YieldToCursor = false; _settings.PlacePerApp = false;
        _settings.CaptureHidden = false; ApplyCaptureExclusion();
        _settings.Glass = false; ApplyGlass();   // a solid island: its middle must not change with the backdrop
        // still: a karaoke line changing under the middle between the two pictures is not the window's doing
        if (_demoMedia != null) { _demoMedia = _demoMedia with { IsPlaying = false }; UpdateMediaUi(); }
        System.IO.Directory.CreateDirectory(dir);
        string kind = _composed ? "composed" : "layered";
        int fails = 0, checks = 0;
        void Check(string what, bool ok) { checks++; if (!ok) fails++; Log.Write($"windowtest {kind}: {(ok ? "ok" : "FAIL")}: {what}"); }
        await Task.Delay(3000);
        Log.Write($"windowtest {kind}: render tier {RenderCapability.Tier >> 16}, dpi {Dpi:0.00}, window {Width:0}x{Height:0}, style {Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE):X8}");

        var backdrop = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Topmost = true, ShowActivated = false, Width = 10, Height = 10 };
        backdrop.Show();
        IntPtr back = new System.Windows.Interop.WindowInteropHelper(backdrop).Handle;
        double k = Dpi;

        Rect Box(FrameworkElement e) => new(e.PointToScreen(new Point(0, 0)), e.PointToScreen(new Point(e.ActualWidth, e.ActualHeight)));
        IntPtr At(Point p) => Native.WindowFromPoint(new Native.POINT { X = (int)Math.Round(p.X), Y = (int)Math.Round(p.Y) });
        // where the cursor is decides whether the window takes it: put it there, then ask Windows whose the point is
        IntPtr With(Point cursor)
        {
            _fakeCursor = new Native.POINT { X = (int)Math.Round(cursor.X), Y = (int)Math.Round(cursor.Y) };
            UpdateClickThrough();
            return At(cursor);
        }
        string Name(IntPtr h) => h == _hwnd ? "the island" : h == back ? "the backdrop" : h == IntPtr.Zero ? "nothing" : "another window";
        // null when every point of r is a window of ours, else whose window is in the way
        string? Foreign(System.Drawing.Rectangle r)
        {
            for (int i = 0; i <= 12; i++)
                for (int j = 0; j <= 8; j++)
                {
                    int x = r.Left + (r.Width - 1) * i / 12, y = r.Top + (r.Height - 1) * j / 8;
                    var h = Native.WindowFromPoint(new Native.POINT { X = x, Y = y });
                    uint pid = 0;
                    if (h != IntPtr.Zero && Native.GetWindowThreadProcessId(h, out pid) != 0 && pid == (uint)Environment.ProcessId) continue;
                    string who = "nothing";
                    if (h != IntPtr.Zero)
                        try { who = $"{System.Diagnostics.Process.GetProcessById((int)pid).ProcessName} ({Native.ClassName(h)})"; }
                        catch (ArgumentException) { who = $"pid {pid} ({Native.ClassName(h)})"; }
                    return $"{who} at {x - r.Left},{y - r.Top}";
                }
            return null;
        }
        // a corner of the island's box outside its rounded outline
        Point? CornerOutside()
        {
            if (IslandShape.Data is not Geometry g) return null;
            double w = Island.ActualWidth, h = Island.ActualHeight;
            foreach (var p in new[] { new Point(1.5, h - 1.5), new Point(w - 1.5, h - 1.5), new Point(1.5, 1.5), new Point(w - 1.5, 1.5) })
                if (!g.FillContains(Island.TranslatePoint(p, IslandShape))) return Island.PointToScreen(p);
            return null;
        }

        async Task Look(string state)
        {
            var b = Box(Island);
            var mid = new Point((b.Left + b.Right) / 2, (b.Top + b.Bottom) / 2);
            var scr = System.Windows.Forms.Screen.FromHandle(_hwnd).Bounds;
            var r = System.Drawing.Rectangle.FromLTRB((int)b.Left - 60, (int)b.Top - 30, (int)b.Right + 60, (int)b.Bottom + 90);
            r.Intersect(scr);
            backdrop.Left = r.Left / k; backdrop.Top = r.Top / k; backdrop.Width = r.Width / k; backdrop.Height = r.Height / k;
            Color light = Color.FromRgb(0xE8, 0xE8, 0xE8), dark = Color.FromRgb(0x1E, 0x1E, 0x1E);
            var middles = new List<(int R, int G, int B)>();
            foreach (var (shade, c) in new[] { ("light", light), ("dark", dark) })
            {
                backdrop.Background = new SolidColorBrush(c);
                Native.KeepTopmost(back); Native.KeepTopmost(_hwnd);
                await Task.Delay(600);
                With(mid);
                if (Foreign(r) is string who) { Log.Write($"windowtest {kind}: {state}, {shade}: another program's window is in the way ({who}), no picture"); continue; }
                using var bmp = new System.Drawing.Bitmap(r.Width, r.Height);
                using (var gr = System.Drawing.Graphics.FromImage(bmp)) gr.CopyFromScreen(r.Left, r.Top, 0, 0, r.Size);
                bmp.Save(System.IO.Path.Combine(dir, $"windowtest-{kind}-{state}-{shade}.png"));
                int Diff(int x, int y) { var p = bmp.GetPixel(Math.Clamp(x, 0, r.Width - 1), Math.Clamp(y, 0, r.Height - 1)); return Math.Abs(p.R - c.R) + Math.Abs(p.G - c.G) + Math.Abs(p.B - c.B); }
                int corners = new[] { Diff(4, 4), Diff(r.Width - 5, 4), Diff(4, r.Height - 5), Diff(r.Width - 5, r.Height - 5) }.Max();
                Check($"{state}, {shade}: the backdrop shows round the island (corners off by {corners})", corners <= 6);
                int mx = (int)(mid.X - r.Left), my = (int)(mid.Y - r.Top), sr = 0, sg = 0, sb = 0;
                for (int x = mx - 4; x <= mx + 4; x++)
                    for (int y = my - 4; y <= my + 4; y++) { var p = bmp.GetPixel(Math.Clamp(x, 0, r.Width - 1), Math.Clamp(y, 0, r.Height - 1)); sr += p.R; sg += p.G; sb += p.B; }
                middles.Add((sr / 81, sg / 81, sb / 81));
            }
            // a dark island on the dark backdrop is close to it in colour, yet drawn: what is drawn stays the same whatever
            // is under it, a window that draws nothing there changes with the backdrop by all of the backdrops' difference
            if (middles.Count == 2)
            {
                int apart = 3 * (light.R - dark.R), moved = Math.Abs(middles[0].R - middles[1].R) + Math.Abs(middles[0].G - middles[1].G) + Math.Abs(middles[0].B - middles[1].B);
                Check($"{state}: the island is drawn (its middle changes by {moved} of {apart} with the backdrop under it)", moved < apart / 4);
            }
            // clicks: on the outline taken, elsewhere through to what is under
            var below = new Point(mid.X, Math.Min(b.Bottom + 16, r.Bottom - 4));
            var far = new Point(Left * k + 24, (Top + Height) * k - 24);
            Check($"{state}: on the island the click is the island's ({Name(With(mid))})", With(mid) == _hwnd);
            Check($"{state}: on the shadow under it the click goes through ({Name(With(below))})", With(below) == back);
            if (CornerOutside() is Point corner) Check($"{state}: at a corner outside the outline the click goes through ({Name(With(corner))})", With(corner) == back);
            else Check($"{state}: a corner outside the outline was found", false);
            Check($"{state}: far off in the window the click goes through ({Name(With(far))})", With(far) != _hwnd);
            With(mid);
        }

        await Look("folded");

        // moved (WPF takes the layered style off a plain window on every move): still see-through for clicks
        double x0 = Left;
        for (int i = 0; i < 5; i++) { MoveWindow(x0 + (i % 2 == 0 ? 3 : -3), Top); await Task.Delay(60); }
        MoveWindow(x0, Top); await Task.Delay(300);
        int style = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
        Check($"after moves the window is still layered ({style:X8})", (style & Native.WS_EX_LAYERED) != 0);
        await Look("folded-moved");

        _pinnedOpen = true; TabHome.IsChecked = true; Expand(); await Task.Delay(1500);
        await Look("open");
        _pinnedOpen = false; SetMode(Mode.Compact); await Task.Delay(1500);

        backdrop.Hide();
        HideIsland(animate: false); await Task.Delay(800);
        var hb = Box(Handle);
        var hmid = new Point((hb.Left + hb.Right) / 2, (hb.Top + hb.Bottom) / 2);
        Check($"put away: on the handle the click is the island's ({Name(With(hmid))})", With(hmid) == _hwnd);
        Check($"put away: beside the handle the click goes through ({Name(With(new Point(hb.Right + 60, hmid.Y)))})", With(new Point(hb.Right + 60, hmid.Y)) != _hwnd);
        ShowIsland(); await Task.Delay(1500);

        _fakeCursor = null;
        UpdateClickThrough();
        backdrop.Close();
        Log.Write($"windowtest {kind}: {checks - fails} of {checks} checks passed");
        Application.Current.Shutdown();
    }
}
#endif
