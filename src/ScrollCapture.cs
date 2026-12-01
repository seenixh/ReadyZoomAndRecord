using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static ReadyZoom.Native;

namespace ReadyZoom;

/// <summary>
/// Scrolling capture: scrolls a window with the mouse wheel, takes a picture after each step and stitches the
/// pictures into one tall image. Rows that stay put between pictures (a browser's toolbar, a sticky page header,
/// a status bar) are kept once, at the top or bottom, instead of repeating.
/// </summary>
internal static class ScrollCapture
{
    public static async Task<BitmapSource?> RunAsync(RECT area, IntPtr target, bool toTop, int maxHeight)
    {
        var progress = new ScrollProgressWindow(Monitors.FromPoint(new POINT(area.Left + area.Width / 2, area.Top + area.Height / 2)));
        progress.Show();
        var oldCursor = Monitors.Cursor();
        try
        {
            IntPtr top = target != IntPtr.Zero ? GetAncestor(target, GA_ROOT) : IntPtr.Zero;
            if (top != IntPtr.Zero) { SetForegroundWindow(top); BringWindowToTop(top); }
            // The wheel goes to whatever is under the pointer: park it near the right edge (usually the scrollbar,
            // away from links and hover effects). A screen copy never includes the pointer.
            SetCursorPos(area.Right - Math.Min(12, area.Width / 4), area.Top + area.Height / 2);
            await Task.Delay(250);

            if (toTop)
            {
                progress.Set("Going to the top…");
                Capture? before = null;
                for (int i = 0; i < 80 && !Cancelled(); i++)
                {
                    Wheel(15);
                    await Task.Delay(30);
                    if (i % 4 != 3) continue;
                    var now = await Settle(area);
                    if (before != null && Stitcher.Same(before, now)) break;
                    before = now;
                }
            }

            var mon = Monitors.FromPoint(new POINT(area.Left + area.Width / 2, area.Top + area.Height / 2));
            var st = new Stitcher(area.Width, area.Height, (int)Math.Ceiling(10 * mon.Scale));
            var first = await Settle(area);
            st.Add(first);
            int notches = 3, still = 0;
            while (!Cancelled() && st.Height < maxHeight && st.Frames < 400)
            {
                progress.Set($"Scrolling…  {st.Frames} screens  ·  {st.Height:N0} px  ·  Esc or right-click to stop");
                Wheel(-notches);
                var frame = await Settle(area);
                int moved = st.Add(frame);
                if (moved == 0)
                {
                    if (++still >= 2) break;           // the end (one retry for pages that load more)
                    await Task.Delay(400);
                    continue;
                }
                still = 0;
                // Aim for about 60% of the view per step: enough overlap to match reliably, not too slow.
                double want = st.MovingHeight * 0.6;
                notches = (int)Math.Clamp(Math.Round(notches * want / Math.Max(1, moved)), 1, 30);
            }
            return st.Compose();
        }
        finally
        {
            SetCursorPos(oldCursor.X, oldCursor.Y);
            progress.Close();
        }
    }

    static bool Cancelled() => KeyDown(VK_ESCAPE) || KeyDown(VK_RBUTTON);

    static void Wheel(int notches) => mouse_event(MOUSEEVENTF_WHEEL, 0, 0, notches * 120, UIntPtr.Zero);

    /// <summary>Waits for smooth scrolling to finish: two pictures in a row the same.</summary>
    static async Task<Capture> Settle(RECT area)
    {
        await Task.Delay(60);
        var prev = Capture.Screen(area);
        for (int i = 0; i < 12; i++)
        {
            await Task.Delay(45);
            var cur = Capture.Screen(area);
            if (Stitcher.Same(prev, cur)) return cur;
            prev = cur;
        }
        return prev;
    }

    sealed class Stitcher
    {
        readonly int w, h, side;
        readonly List<(Capture frame, int y0, int y1)> parts = new();
        Capture? first, last;
        ulong[]? lastHash;
        bool[]? lastInfo;
        int top = -1, bottom = -1, cropRight = -1;
        readonly int edge;
        public int Frames { get; private set; }
        public int Height { get; private set; }
        public int MovingHeight => h - Math.Max(0, top) - Math.Max(0, bottom);

        /// <param name="edge">Rows at the bottom never taken from the middle pictures (a window's rounded corners live there).</param>
        public Stitcher(int w, int h, int edge)
        {
            this.w = w; this.h = h; this.edge = Math.Min(edge, h / 6);
            side = Math.Min(28, w / 8);        // ignore the right edge, where a scrollbar thumb moves
        }

        uint Px(Capture c, int x, int y) => BitConverter.ToUInt32(c.Pixels, (y * w + x) * 4) & 0xFFFFFF;

        /// <summary>
        /// Columns at the right edge that stay put on screen instead of moving with the content are a scrollbar:
        /// they would repeat its arrows and thumb in every strip, so they are left out of the result.
        /// </summary>
        int ScrollbarWidth(Capture cur, Capture prev, int dy, int lo, int hi)
        {
            int crop = 0;
            for (int x = w - 1; x >= w - Math.Min(40, w / 6); x--)
            {
                int still = 0, moved = 0, n = 0;
                for (int y = lo; y < hi - dy; y += 2)
                {
                    n++;
                    uint v = Px(cur, x, y);
                    if (v == Px(prev, x, y)) still++;
                    if (v == Px(prev, x, y + dy)) moved++;
                }
                if (n > 0 && still > moved + n / 50) crop = w - x; else break;
            }
            return crop;
        }

        public static bool Same(Capture a, Capture b)
        {
            if (a.Width != b.Width || a.Height != b.Height) return false;
            return a.Pixels.AsSpan().SequenceEqual(b.Pixels);
        }

        (ulong[] hash, bool[] info) Rows(Capture c)
        {
            var hash = new ulong[h];
            var info = new bool[h];
            int usable = (w - side) * 4;
            for (int y = 0; y < h; y++)
            {
                var row = c.Pixels.AsSpan(y * w * 4, usable);
                ulong hv = 14695981039346656037;
                uint firstPx = BitConverter.ToUInt32(row[..4]);
                bool varied = false;
                for (int i = 0; i < row.Length; i += 4)
                {
                    uint px = BitConverter.ToUInt32(row.Slice(i, 4)) & 0xFFFFFF;
                    hv = (hv ^ px) * 1099511628211;
                    if (!varied && px != (firstPx & 0xFFFFFF)) varied = true;
                }
                hash[y] = hv;
                info[y] = varied;
            }
            return (hash, info);
        }

        /// <summary>Adds a picture. Returns how many new rows it brought (0 = nothing moved).</summary>
        public int Add(Capture c)
        {
            var (hash, info) = Rows(c);
            if (first == null)
            {
                first = last = c; lastHash = hash; lastInfo = info;
                Frames = 1; Height = h;
                return h;
            }
            if (Same(last!, c)) return 0;

            if (top < 0)
            {
                // The first real move shows which rows stay put (toolbars, sticky headers, footers).
                int t = 0, b = 0;
                while (t < h && hash[t] == lastHash![t]) t++;
                while (b < h - t && hash[h - 1 - b] == lastHash![h - 1 - b]) b++;
                if (t + b >= h - 8) return 0;
                top = Math.Min(t, (int)(h * 0.45));
                bottom = Math.Min(Math.Max(b, edge), (int)(h * 0.45));
            }

            int lo = top, hi = h - bottom, len = hi - lo;
            int bestDy = -1, bestScore = 0;
            for (int dy = 1; dy < len - 4; dy++)
            {
                int score = 0, total = 0;
                for (int y = lo; y < hi - dy; y++)
                {
                    if (!info[y]) continue;
                    total++;
                    if (hash[y] == lastHash![y + dy]) score++;
                }
                if (total >= 6 && score >= total * 0.9 && score > bestScore) { bestScore = score; bestDy = dy; }
            }
            if (bestDy > 0 && cropRight < 0) cropRight = ScrollbarWidth(c, last!, bestDy, lo, hi);
            int added = bestDy > 0 ? bestDy : len;       // no overlap found: keep the whole moving part
            parts.Add((c, hi - added, hi));
            Height += added;
            Frames++;
            last = c; lastHash = hash; lastInfo = info;
            return added;
        }

        public BitmapSource? Compose()
        {
            if (first == null) return null;
            int t = Math.Max(0, top), b = Math.Max(0, bottom);
            if (parts.Count == 0) { t = 0; b = 0; }
            // First picture minus its footer, every new strip, then the footer from the last picture.
            int total = (h - b) + 0;
            foreach (var p in parts) total += p.y1 - p.y0;
            total += b;
            int ow = parts.Count > 0 ? w - Math.Max(0, cropRight) : w;
            var px = new byte[ow * total * 4];
            int row = 0;
            void Copy(Capture c, int y0, int y1)
            {
                for (int y = y0; y < y1; y++, row++) Buffer.BlockCopy(c.Pixels, y * w * 4, px, row * ow * 4, ow * 4);
            }
            Copy(first, 0, h - b);
            foreach (var p in parts) Copy(p.frame, p.y0, p.y1);
            if (b > 0) Copy(last!, h - b, h);
            var bmp = BitmapSource.Create(ow, total, 96, 96, PixelFormats.Bgr32, null, px, ow * 4);
            bmp.Freeze();
            return bmp;
        }
    }
}

/// <summary>A small status bar shown while scrolling (kept out of the pictures and never takes the focus).</summary>
internal sealed class ScrollProgressWindow : Window
{
    readonly TextBlock text = new() { Foreground = Brushes.White, FontSize = 14, Margin = new Thickness(12, 7, 12, 8) };
    readonly MonitorInfo mon;

    public ScrollProgressWindow(MonitorInfo mon)
    {
        this.mon = mon;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        Content = Kit.Bar(text);
        text.Text = "Starting the scrolling capture…";
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            AddExStyle(h, WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
            SetWindowDisplayAffinity(h, WDA_EXCLUDEFROMCAPTURE);
        };
        ContentRendered += (_, _) => Place();
    }

    public void Set(string s)
    {
        text.Text = s;
        Dispatcher.BeginInvoke(Place, System.Windows.Threading.DispatcherPriority.Background);
    }

    void Place()
    {
        var h = new WindowInteropHelper(this).Handle;
        GetWindowRect(h, out var r);
        SetWindowPos(h, HWND_TOPMOST, mon.Work.Left + (mon.Work.Width - r.Width) / 2, mon.Work.Bottom - r.Height - 24, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
    }
}
