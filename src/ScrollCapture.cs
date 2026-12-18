using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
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
/// a status bar) are kept once, at the top or bottom, instead of repeating; columns that stay put (a fixed side
/// menu, another panel) are left out of the matching, and out of the picture.
/// </summary>
internal static class ScrollCapture
{
    /// <param name="at">Where the wheel turns: the point clicked to pick the part that scrolls. Null (a dragged
    /// area) turns it in the middle of the area.</param>
    public static async Task<BitmapSource?> RunAsync(RECT area, IntPtr target, POINT? at, bool toTop, int maxHeight,
                                                     string kind = "Scrolling", bool keepScreens = false)
    {
        var log = new ScrollLog(keepScreens);
        var mon = Monitors.FromPoint(new POINT(area.Left + area.Width / 2, area.Top + area.Height / 2));
        var progress = new ScrollProgressWindow(mon);
        progress.Show();
        var oldCursor = Monitors.Cursor();
        var clock = Stopwatch.StartNew();
        try
        {
            log.Line($"{kind} capture of {area.Left},{area.Top} {area.Width}x{area.Height} (display scale {mon.Scale:0.##}), " +
                     $"from the top: {(toTop ? "yes" : "no")}, height limit {maxHeight:N0} px" +
                     (at is POINT c ? $", clicked at {c.X},{c.Y}" : ", dragged"));
            log.Line("picked: " + ScrollLog.Describe(target));
            IntPtr top = target != IntPtr.Zero ? GetAncestor(target, GA_ROOT) : IntPtr.Zero;
            if (top != IntPtr.Zero) { SetForegroundWindow(top); BringWindowToTop(top); }
            if (top != target) log.Line("its window: " + ScrollLog.Describe(top));

            // The wheel goes to whatever is under the pointer, so it turns where the part that scrolls was clicked.
            // In between, the pointer waits outside the area, so hover effects, tooltips and scrollbars that
            // appear under it stay out of the pictures. (A screen copy never includes the pointer itself.)
            var wheelAt = at is POINT p && p.X >= area.Left && p.X < area.Right && p.Y >= area.Top && p.Y < area.Bottom
                ? p : new POINT(area.Left + area.Width / 2, area.Top + area.Height / 2);
            // With no room outside it (a maximized window), the pointer waits at the right edge of the area.
            var away = Away(area) ?? new POINT(area.Right - Math.Min(12, area.Width / 4), area.Top + area.Height / 2);
            log.Line($"the wheel turns at {wheelAt.X},{wheelAt.Y}, over: {ScrollLog.Describe(WindowFromPoint(wheelAt))}");
            log.Line($"between turns the pointer waits at {away.X},{away.Y}" + (Away(area) == null ? " (the right edge: no room outside the area)" : ""));
            SetCursorPos(away.X, away.Y);
            await Task.Delay(250);
            log.Line("in front: " + ScrollLog.Describe(GetForegroundWindow()));

            // Another window coming up over the part being scrolled (a message, a chat window, a click elsewhere)
            // would get the wheel and end up in the picture, so the capture stops there with what it has.
            IntPtr Under() { var h = WindowFromPoint(wheelAt); return h == IntPtr.Zero ? h : GetAncestor(h, GA_ROOT); }
            var underAtStart = Under();
            async Task<string?> Covered()
            {
                for (int tries = 0; tries < 3; tries++)
                {
                    var now = Under();
                    if (now == underAtStart || now == IntPtr.Zero) return null;
                    GetWindowThreadProcessId(now, out int pid);
                    if (pid == Environment.ProcessId) return null;
                    if (tries < 2) await Task.Delay(500);        // a tooltip or a menu closing by itself
                    else return "ANOTHER WINDOW came in front of the part being scrolled: " + ScrollLog.Describe(now);
                }
                return null;
            }

            // Notches go one wheel message each. Some programs (WPF lists, for one) work each one out from where
            // they were at the last screen update, so a quick burst counts once: for those they're spaced out.
            bool slow = false;
            async Task Turn(int notches)
            {
                SetCursorPos(wheelAt.X, wheelAt.Y);
                await Task.Delay(20);
                for (int i = 0; i < Math.Abs(notches); i++)
                {
                    mouse_event(MOUSEEVENTF_WHEEL, 0, 0, Math.Sign(notches) * 120, UIntPtr.Zero);
                    if (slow && i < Math.Abs(notches) - 1) await Task.Delay(25);
                }
                await Task.Delay(80);
                SetCursorPos(away.X, away.Y);
            }

            if (toTop)
            {
                progress.Set("Going to the top…");
                bool reached = false;
                // Quick turns first; if that never gets there, the window may take one notch at a time.
                for (int round = 0; round < 2 && !reached && !Canceled(); round++)
                {
                    slow = round == 1;
                    Capture? before = null;
                    int turns = 0;
                    for (int i = 0; i < 80 && !Canceled(); i++)
                    {
                        if (await Covered() is string over) { log.Line(over); break; }
                        await Turn(15);
                        turns++;
                        if (i % 4 != 3) continue;
                        var (now, _, _) = await Settle(area);
                        if (before != null && Still(before, now)) { reached = true; break; }
                        before = now;
                    }
                    log.Line($"going to the top: {turns} {(slow ? "slow " : "")}turns of 15 notches up, {(reached ? "then it stopped moving" : "STILL MOVING after the last one")}");
                }
                slow = false;
            }

            var st = new Stitcher(area.Width, area.Height, (int)Math.Ceiling(10 * mon.Scale));
            var (first, n0, ok0) = await Settle(area);
            st.Add(first);
            log.Line($"screen 1: {Settled(n0, ok0)}{log.Screen(first)}");

            // Each step aims to bring in about 60% of the moving part: enough overlap to match reliably, not too
            // slow. Notches are worked out from the most a notch has moved so far, so a short step at the end
            // of what has loaded doesn't make the next one jump too far.
            double perNotch = 0;
            int notches = 3, cap = 30, quiet = 0, step = 0, backoffs = 0, blind = 0, lastNotches = 0, lastMoved = 0;
            string why;
            while (true)
            {
                if (Canceled()) { why = "you stopped it (Esc or right-click)"; break; }
                if (st.Height >= maxHeight) { why = $"THE HEIGHT LIMIT of {maxHeight:N0} px (Settings > Capture > Longest scrolling capture)"; break; }
                if (st.Frames >= 400) { why = "THE LIMIT of 400 screens"; break; }
                progress.Set($"Scrolling…  {st.Frames} screens  ·  {st.Height:N0} px  ·  Esc or right-click to stop");
                if (await Covered() is string over) { why = over; break; }
                step++;
                await Turn(-notches);
                var (frame, n, ok) = await Settle(area);
                if (await Covered() is string over2) { why = over2 + " (the last screen was left out)"; break; }
                var m = st.Match(frame);
                string head = $"step {step}: {notches} notches down, {Settled(n, ok)}; ";

                if (m.Kind == Stitcher.Found.NoOverlap && notches > 1 && backoffs < 4)
                {
                    // Too far (or the page changed): go back and take a smaller step.
                    log.Line(head + m.Note + $"; back up {notches} notches and try a smaller step{log.Screen(frame)}");
                    await Turn(notches);
                    await Settle(area);
                    cap = Math.Max(1, notches / 2);
                    notches = cap;
                    backoffs++;
                    continue;
                }
                if (m.Kind is Stitcher.Found.NotMoved or Stitcher.Found.Changed)
                {
                    // A slow window that hasn't scrolled yet, or a page loading more: look again before the next turn.
                    st.Refresh(m);
                    log.Line(head + m.Note + log.Screen(frame));
                    await Task.Delay(700);
                    var (again, n2, ok2) = await Settle(area);
                    if (await Covered() is string over3) { why = over3 + " (the last screen was left out)"; break; }
                    m = st.Match(again);
                    head = $"  looked again: {Settled(n2, ok2)}; ";
                    frame = again;
                    if (m.Kind is Stitcher.Found.NotMoved or Stitcher.Found.Changed)
                    {
                        st.Refresh(m);
                        log.Line(head + m.Note + log.Screen(again));
                        if (++quiet >= 2) { why = "the end: nothing moved after two turns of the wheel"; break; }
                        continue;
                    }
                }
                quiet = 0;
                backoffs = 0;
                int moved = st.Accept(m);
                log.Line(head + m.Note + $"; picture {st.Height:N0} px{log.Screen(frame)}");
                blind = m.Kind == Stitcher.Found.NoOverlap ? blind + 1 : 0;
                if (blind >= 3) { why = "LOST TRACK: three steps in a row that couldn't be matched to the one before"; break; }
                if (m.Kind == Stitcher.Found.Moved)
                {
                    // Twice the notches but no further than before: the window took the burst as one notch.
                    if (!slow && lastNotches > 0 && notches >= 2 * lastNotches && Math.Abs(moved - lastMoved) <= lastMoved / 10)
                    {
                        slow = true;
                        perNotch = moved;
                        log.Line("  a quick turn of several notches moves this window only one notch: from now on they're spaced out");
                    }
                    else perNotch = Math.Max(perNotch, (double)moved / notches);
                    lastNotches = notches;
                    lastMoved = moved;
                }
                cap = Math.Min(30, cap + 1);
                if (perNotch > 0) notches = (int)Math.Clamp(Math.Round(st.MovingHeight * 0.6 / perNotch), 1, cap);
            }
            var bmp = st.Compose();
            log.Line($"stopped: {why}. {st.Layout}. Result {bmp?.PixelWidth}x{bmp?.PixelHeight} from {st.Frames} screens in {clock.Elapsed.TotalSeconds:0.0} s");
            return bmp;
        }
        catch (Exception ex)
        {
            log.Line("FAILED: " + ex);
            throw;
        }
        finally
        {
            SetCursorPos(oldCursor.X, oldCursor.Y);
            progress.Close();
        }
    }

    static string Settled(int pictures, bool ok) => ok ? $"still after {pictures} pictures" : $"STILL CHANGING after {pictures} pictures";

    /// <summary>A spot just right of or below the area for the pointer to wait at, on a screen and off the taskbar
    /// (its tooltips would cover the area); null when there's none. Tooltips open below and right of the pointer,
    /// so left of or above the area would put them in the pictures.</summary>
    static POINT? Away(RECT a)
    {
        foreach (var p in new[] { new POINT(a.Right + 8, a.Top + a.Height / 2), new POINT(a.Left + a.Width / 2, a.Bottom + 8) })
        {
            if (MonitorFromPoint(p, 0 /* MONITOR_DEFAULTTONULL */) == IntPtr.Zero) continue;
            var work = Monitors.FromPoint(p).Work;
            if (p.X >= work.Left && p.X < work.Right && p.Y >= work.Top && p.Y < work.Bottom) return p;
        }
        return null;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);

    static bool Canceled() => KeyDown(VK_ESCAPE) || KeyDown(VK_RBUTTON);

    /// <summary>
    /// Waits for smooth scrolling to finish: two pictures in a row the same, or differing only in the same few rows
    /// twice running (something animating in one place, like a spinner or a chat button). Also says how many
    /// pictures that took, and whether it ever stood still.
    /// </summary>
    static async Task<(Capture frame, int pictures, bool settled)> Settle(RECT area)
    {
        await Task.Delay(60);
        var prev = Capture.Screen(area);
        (int count, int first, int last) before = (-1, 0, 0);
        for (int i = 0; i < 12; i++)
        {
            await Task.Delay(45);
            var cur = Capture.Screen(area);
            var d = Changed(prev, cur);
            if (d.count == 0) return (cur, i + 2, true);
            bool small = d.count <= cur.Height / 8;
            if (small && before.count > 0 && Math.Abs(before.first - d.first) <= 2 && Math.Abs(before.last - d.last) <= 2) return (cur, i + 2, true);
            before = small ? d : (-1, 0, 0);
            prev = cur;
        }
        return (prev, 13, false);
    }

    /// <summary>How many rows differ between two pictures, and the first and last of them.</summary>
    static (int count, int first, int last) Changed(Capture a, Capture b)
    {
        int n = 0, first = -1, last = -1, stride = a.Width * 4;
        for (int y = 0; y < a.Height; y++)
            if (!a.Pixels.AsSpan(y * stride, stride).SequenceEqual(b.Pixels.AsSpan(y * stride, stride)))
            {
                n++;
                if (first < 0) first = y;
                last = y;
            }
        return (n, first, last);
    }

    /// <summary>Nothing moved: the same, or only a few rows changed (something animating in place).</summary>
    static bool Still(Capture a, Capture b) => Changed(a, b).count <= a.Height / 8;

    internal sealed class Stitcher
    {
        /// <summary>NotMoved: the same, or a few rows changed in place. Changed: in the same place, but part of it is
        /// new (a page that loaded more where "Loading…" was). Moved: scrolled, and the overlap was found.</summary>
        public enum Found { NotMoved, Changed, Moved, NoOverlap }

        /// <summary>What a new picture shows compared with the last one; <see cref="Accept"/> adds it.</summary>
        public sealed class Step
        {
            public required Found Kind;
            public required Capture Frame;
            public required ulong[] Hash;
            public required bool[] Info;
            public int Dy;
            public string Note = "";
        }

        readonly int w, h, edge;
        readonly List<byte[]> rows = new();             // the picture so far, one row each, full width (without the footer)
        Capture? first, last;
        ulong[]? lastHash;
        bool[]? lastInfo;
        int top = -1, bottom = -1, cropRight = -1, scrollbarLooks = 0;
        int x0, x1, hx1;                                // the columns that move, and the ones compared
        public int Frames { get; private set; }
        public int Height { get; private set; }
        public int MovingHeight => h - Math.Max(0, top) - Math.Max(0, bottom);
        /// <summary>What was found about the window's layout, for the log.</summary>
        public string Layout => top < 0 ? "nothing ever moved"
            : $"fixed rows: {top} at the top, {bottom} at the bottom; moving columns {x0}-{x1}; scrollbar {Math.Max(0, cropRight)} px; picture columns {OutLeft()}-{OutRight()}";

        /// <param name="edge">Rows at the bottom never taken from the middle pictures (a window's rounded corners live there).</param>
        public Stitcher(int w, int h, int edge)
        {
            this.w = w; this.h = h; this.edge = Math.Min(edge, h / 6);
            x0 = 0; x1 = w;
            hx1 = w - Math.Min(28, w / 8);     // ignore the right edge, where a scrollbar thumb moves
        }

        uint Px(Capture c, int x, int y) => BitConverter.ToUInt32(c.Pixels, (y * w + x) * 4) & 0xFFFFFF;

        public static bool Same(Capture a, Capture b)
        {
            if (a.Width != b.Width || a.Height != b.Height) return false;
            return a.Pixels.AsSpan().SequenceEqual(b.Pixels);
        }

        /// <summary>A hash of each row over the compared columns, and whether the row has anything on it.</summary>
        (ulong[] hash, bool[] info) Rows(Capture c)
        {
            var hash = new ulong[h];
            var info = new bool[h];
            for (int y = 0; y < h; y++)
            {
                var row = c.Pixels.AsSpan((y * w + x0) * 4, (hx1 - x0) * 4);
                ulong hv = 14695981039346656037;
                uint firstPx = BitConverter.ToUInt32(row[..4]) & 0xFFFFFF;
                bool varied = false;
                for (int i = 0; i < row.Length; i += 4)
                {
                    uint px = BitConverter.ToUInt32(row.Slice(i, 4)) & 0xFFFFFF;
                    hv = (hv ^ px) * 1099511628211;
                    if (!varied && px != firstPx) varied = true;
                }
                hash[y] = hv;
                // Rows with something on them, and plain rows where the color changes (the top of a colored
                // band); not every row of a blank stretch, which would match anywhere.
                info[y] = varied || (y > 0 && hv != hash[y - 1]);
            }
            return (hash, info);
        }

        void Append(Capture c, int y0, int y1)
        {
            for (int y = y0; y < y1; y++)
            {
                var r = new byte[w * 4];
                Buffer.BlockCopy(c.Pixels, y * w * 4, r, 0, r.Length);
                rows.Add(r);
            }
        }

        /// <summary>The first picture.</summary>
        public void Add(Capture c)
        {
            (lastHash, lastInfo) = Rows(c);
            first = last = c;
            Append(c, 0, h);
            Frames = 1;
            Height = h;
        }

        /// <summary>
        /// A picture that didn't move: the end of the picture so far is the same part of the page, so it's replaced
        /// with this one (what loaded in the meantime), and later pictures are matched against it.
        /// </summary>
        public void Refresh(Step m)
        {
            if (top < 0 || m.Frame == last || Same(m.Frame, last!)) return;
            int lo = top, hi = h - bottom, len = hi - lo, start = rows.Count - len;
            if (start < 0) return;
            for (int y = lo; y < hi; y++) Buffer.BlockCopy(m.Frame.Pixels, y * w * 4, rows[start + y - lo], 0, w * 4);
            last = m.Frame; lastHash = m.Hash; lastInfo = m.Info;
        }

        /// <summary>
        /// The first real move shows the layout: rows that stay put (toolbars, sticky headers, footers) and columns
        /// that stay put (a fixed side menu, a panel next to the one that scrolls).
        /// </summary>
        string FindLayout(Capture c)
        {
            var full = new ulong[2][];
            for (int k = 0; k < 2; k++)
            {
                var src = k == 0 ? last! : c;
                full[k] = new ulong[h];
                for (int y = 0; y < h; y++)
                {
                    var row = src.Pixels.AsSpan(y * w * 4, w * 4);
                    ulong hv = 14695981039346656037;
                    for (int i = 0; i < row.Length; i += 4) hv = (hv ^ (BitConverter.ToUInt32(row.Slice(i, 4)) & 0xFFFFFF)) * 1099511628211;
                    full[k][y] = hv;
                }
            }
            int t = 0, b = 0;
            while (t < h && full[0][t] == full[1][t]) t++;
            while (b < h - t && full[0][h - 1 - b] == full[1][h - 1 - b]) b++;
            if (t + b >= h - 8) return "";

            // Columns that changed between the two pictures (in the rows that did).
            int need = Math.Max(2, (h - t - b) / 100), cx0 = -1, cx1 = -1;
            for (int x = 0; x < w; x++)
            {
                int diff = 0;
                for (int y = t; y < h - b && diff < need; y++) if (Px(last!, x, y) != Px(c, x, y)) diff++;
                if (diff >= need) { if (cx0 < 0) cx0 = x; cx1 = x + 1; }
            }
            if (cx0 < 0 || cx1 - cx0 < 40) return "";

            top = Math.Min(t, (int)(h * 0.45));
            bottom = Math.Min(Math.Max(b, edge), (int)(h * 0.45));
            x0 = cx0; x1 = cx1;
            hx1 = x1 - Math.Min(28, (x1 - x0) / 8);
            (lastHash, lastInfo) = Rows(last!);
            string overlay = Overlays(c);
            rows.RemoveRange(h - bottom, bottom);        // the footer goes on at the end, from the last picture
            return $"rows that stay put: {top} at the top, {bottom} at the bottom (found {t} and {b}){overlay}; columns that move: {x0}-{x1} of {w}; ";
        }

        /// <summary>
        /// Something that stays put over the moving page (a chat button, "back to top", a cookie bar, a spinner)
        /// spoils the match in its rows and would repeat in every strip. With the move found roughly, rows near
        /// the top or bottom where pixels don't follow it are added to the header or footer.
        /// </summary>
        string Overlays(Capture c)
        {
            var (hash, info) = Rows(c);
            int lo = top, hi = h - bottom, dy = -1;
            double best = 0;
            for (int d = 1; d < hi - lo - 4; d++)
            {
                int score = 0, total = 0;
                for (int y = lo; y < hi - d; y++) { if (!info[y]) continue; total++; if (hash[y] == lastHash![y + d]) score++; }
                if (total >= 6 && (double)score / total > best) { best = (double)score / total; dy = d; }
            }
            if (dy < 0 || best < 0.6 || best >= 0.999) return "";
            bool Off(Capture a, int ya, Capture b, int yb)
            {
                int n = 0;
                for (int x = x0; x < hx1 && n < 3; x++) if (Px(a, x, ya) != Px(b, x, yb)) n++;
                return n >= 3;
            }
            // Bottom: rows of the last picture whose content should now be dy higher, but isn't.
            int foot = -1;
            for (int y = hi - 1; y >= lo + dy && y >= h * 0.55; y--) if (Off(last!, y, c, y - dy)) foot = y;
            // Top: rows of the new picture that should match the last one dy lower, but don't.
            int head = -1;
            for (int y = lo; y < hi - dy && y < h * 0.45; y++) if (Off(c, y, last!, y + dy)) head = y;
            string found = "";
            if (foot >= 0) { int nb = Math.Min(h - foot + 2, (int)(h * 0.45)); if (nb > bottom) { bottom = nb; found += $", the footer taken down to row {h - bottom} for something that stays put over the page"; } }
            if (head >= 0) { int nt = Math.Min(head + 3, (int)(h * 0.45)); if (nt > top) { top = nt; found += $", the header taken to row {top} for something that stays put over the page"; } }
            return found;
        }

        /// <summary>Compares a new picture with the last one (nothing is added until <see cref="Accept"/>).</summary>
        public Step Match(Capture c)
        {
            string layout = "";
            if (Same(last!, c)) return new Step { Kind = Found.NotMoved, Frame = c, Hash = lastHash!, Info = lastInfo!, Note = "nothing moved (the same picture)" };
            if (top < 0)
            {
                layout = FindLayout(c);
                if (top < 0) return new Step { Kind = Found.NotMoved, Frame = c, Hash = lastHash!, Info = lastInfo!, Note = "hardly anything changed, so it counts as not moved" };
            }
            var (hash, info) = Rows(c);
            int lo = top, hi = h - bottom, len = hi - lo;

            int Score(int dy, out int total)
            {
                int score = 0;
                total = 0;
                for (int y = lo; y < hi - dy; y++)
                {
                    if (!info[y]) continue;
                    total++;
                    if (hash[y] == lastHash![y + dy]) score++;
                }
                return score;
            }

            // Still in place apart from a few rows (a blinking caret, an animation, a hover effect): not moved.
            int still = Score(0, out int stillTotal);
            if (stillTotal >= 6 && still >= stillTotal * 0.97)
                return new Step { Kind = Found.NotMoved, Frame = c, Hash = hash, Info = info, Note = layout + $"nothing moved ({stillTotal - still} rows changed in place)" };

            int bestDy = -1, bestScore = 0, bestTotal = 0;
            int nearDy = 0, nearScore = still, nearTotal = stillTotal;   // the closest match, even if not good enough
            for (int dy = 1; dy < len - 4; dy++)
            {
                int score = Score(dy, out int total);
                if (total >= 6 && score >= total * 0.9 && score > bestScore) { bestScore = score; bestDy = dy; bestTotal = total; }
                if (total >= 6 && (nearTotal == 0 || (double)score / total > (double)nearScore / nearTotal)) { nearScore = score; nearTotal = total; nearDy = dy; }
            }
            if (bestDy > 0)
                return new Step { Kind = Found.Moved, Frame = c, Hash = hash, Info = info, Dy = bestDy, Note = layout + $"moved {bestDy} rows ({bestScore} of {bestTotal} rows match)" };
            // Not scrolled, but part of it is new: most rows are where they were.
            if (stillTotal >= 6 && still >= stillTotal * 0.5)
                return new Step { Kind = Found.Changed, Frame = c, Hash = hash, Info = info,
                                  Note = layout + $"in the same place, but {stillTotal - still} of {stillTotal} rows changed (loaded more?): the end of the picture is updated" };
            return new Step { Kind = Found.NoOverlap, Frame = c, Hash = hash, Info = info, Dy = len,
                               Note = layout + $"NO OVERLAP FOUND (closest: {nearScore} of {nearTotal} rows at {nearDy})" };
        }

        /// <summary>Adds the new rows a picture brought. Returns how many.</summary>
        public int Accept(Step m)
        {
            var c = m.Frame;
            int hi = h - bottom;
            // A plain scrollbar track looks the same moved or not; it shows up by its thumb, which may only come
            // into the rows compared after a few steps (with a tall header set aside, say).
            if (m.Kind == Found.Moved && cropRight <= 0 && scrollbarLooks < 8)
            {
                scrollbarLooks++;
                cropRight = ScrollbarWidth(c, last!, m.Dy, top, hi);
                if (cropRight > 0) m.Note += $"; scrollbar: {cropRight} px left out";
            }
            if (m.Kind == Found.NoOverlap) m.Note += $", so all {m.Dy} moving rows were kept and a part may be missing or repeated";
            int added = m.Dy;
            Append(c, hi - added, hi);
            Height += added;
            Frames++;
            last = c; lastHash = m.Hash; lastInfo = m.Info;
            return added;
        }

        /// <summary>
        /// Columns at the right edge of the moving part that stay put on screen instead of moving with the content
        /// are a scrollbar: they would repeat its arrows and thumb in every strip, so they are left out of the result.
        /// </summary>
        int ScrollbarWidth(Capture cur, Capture prev, int dy, int lo, int hi)
        {
            int crop = 0;
            for (int x = x1 - 1; x >= x1 - Math.Min(40, (x1 - x0) / 6); x--)
            {
                int still = 0, moved = 0, n = 0;
                for (int y = lo; y < hi - dy; y += 2)
                {
                    n++;
                    uint v = Px(cur, x, y);
                    if (v == Px(prev, x, y)) still++;
                    if (v == Px(prev, x, y + dy)) moved++;
                }
                if (n > 0 && still > moved + n / 50) crop = x1 - x; else break;
            }
            return crop;
        }

        /// <summary>True when every column in [from, to) is one color from the top of the moving rows to the bottom
        /// (a plain margin, which can stay in the picture).</summary>
        bool Plain(int from, int to)
        {
            for (int x = from; x < to; x++)
            {
                uint v = Px(first!, x, Math.Max(0, top));
                for (int y = Math.Max(0, top); y < h - Math.Max(0, bottom); y++) if (Px(first!, x, y) != v) return false;
            }
            return true;
        }

        // Fixed side columns with something on them (a menu, another panel) are left out of the picture; they
        // can't be stitched. Plain margins stay.
        int OutLeft() => x0 > 0 && !Plain(0, x0) ? x0 : 0;
        int OutRight() => cropRight > 0 ? x1 - cropRight : x1 < w && !Plain(x1, w) ? x1 : w;

        public BitmapSource? Compose()
        {
            if (first == null) return null;
            bool moved = Frames > 1;
            int b = top >= 0 ? bottom : 0;
            int left = moved ? OutLeft() : 0, right = moved ? OutRight() : w;
            int ow = right - left;
            // The picture so far, then the footer from the last picture.
            int total = rows.Count + b;
            var px = new byte[ow * total * 4];
            int row = 0;
            foreach (var r in rows) Buffer.BlockCopy(r, left * 4, px, row++ * ow * 4, ow * 4);
            for (int y = h - b; y < h; y++) Buffer.BlockCopy(last!.Pixels, (y * w + left) * 4, px, row++ * ow * 4, ow * 4);
            var bmp = BitmapSource.Create(ow, total, 96, 96, PixelFormats.Bgr32, null, px, ow * 4);
            bmp.Freeze();
            return bmp;
        }
    }
}

/// <summary>
/// The scrolling capture's own log, ScrollCapture.log next to the settings: every capture step by step (what was
/// picked, where the wheel turned, how far each step moved and why it stopped), for troubleshooting. With
/// Settings › Capture › "Keep the screens of the last scrolling capture" on, the pictures it took are kept too.
/// </summary>
internal sealed class ScrollLog
{
    public static string FilePath => Path.Combine(Log.Folder, "ScrollCapture.log");
    public static string OldFilePath => Path.Combine(Log.Folder, "ScrollCapture.old.log");
    public static string ScreensFolder => Path.Combine(Log.Folder, "Scroll capture screens");
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly bool keepScreens;
    int saved;

    public ScrollLog(bool keepScreens)
    {
        this.keepScreens = keepScreens;
        try
        {
            Directory.CreateDirectory(Log.Folder);
            var fi = new FileInfo(FilePath);
            if (fi.Exists && fi.Length > 1024 * 1024) File.Move(FilePath, OldFilePath, true);
            File.AppendAllText(FilePath, $"{Environment.NewLine}==== {DateTime.Now:yyyy-MM-dd HH:mm:ss}, Ready Zoom and Record {Updates.CurrentText}{Environment.NewLine}");
            if (keepScreens)
            {
                Directory.CreateDirectory(ScreensFolder);
                foreach (var f in Directory.GetFiles(ScreensFolder, "*.png")) File.Delete(f);
            }
        }
        catch { }
    }

    public void Line(string text)
    {
        // Personal details are masked, as in the app's log
        try { File.AppendAllText(FilePath, $"{clock.ElapsedMilliseconds,7} ms  {LogPrivacy.Scrub(text)}{Environment.NewLine}"); } catch { }
    }

    /// <summary>Keeps a picture taken while scrolling (only when the setting is on); returns its name for the log line.</summary>
    public string Screen(Capture c)
    {
        if (!keepScreens) return "";
        string name = $"{++saved:000}.png";
        string path = Path.Combine(ScreensFolder, name);
        var bmp = c.Bitmap;
        _ = Task.Run(() =>
        {
            try
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                using var fs = File.Create(path);
                enc.Save(fs);
            }
            catch { }
        });
        return $" [{name}]";
    }

    /// <summary>A window for the log: its program, class and place on the screen.</summary>
    public static string Describe(IntPtr h)
    {
        if (h == IntPtr.Zero) return "none";
        var cls = new StringBuilder(256);
        GetClassName(h, cls, 256);
        string app = "?";
        try
        {
            GetWindowThreadProcessId(h, out int pid);
            using var p = Process.GetProcessById(pid);
            app = p.ProcessName;
        }
        catch { }
        GetWindowRect(h, out var r);
        // Not its title: that can name a person or a document (the log is for sending)
        return $"{app} {cls} at {r.Left},{r.Top} {r.Width}x{r.Height}";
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
