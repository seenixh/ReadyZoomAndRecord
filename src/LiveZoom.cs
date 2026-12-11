using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;
using static ReadyZoom.Native;

namespace ReadyZoom;

internal sealed class LiveOptions
{
    public double Level = 2, Step = 0.25, Min = AppSettings.MinZoom, Max = AppSettings.LiveCeiling;
    public LiveView View;
    public int LensWidth = 520, LensHeight = 320;
    public LensShape Shape;
    public bool UseGpu = true, Smooth = true, Animate = true, FollowMonitors = true;
    public ColorFilter Filter;
    public int FpsCap;
    public IntPtr[] Exclude = Array.Empty<IntPtr>();
}

/// <summary>
/// Mode 2: a live, click-through magnified view of the screen around the mouse.
/// GPU renderer: the Windows Magnification API (drawn by the Desktop Window Manager on the graphics card).
/// CPU renderer: GDI copies and stretches the screen on the processor.
/// Runs on its own thread with its own Win32 window, so the rest of the app can never make it stutter.
/// The view is placed so the real screen point under the pointer is also what is drawn under the pointer,
/// which means clicks always land on what you see.
/// </summary>
internal sealed class LiveZoom
{
    public static LiveZoom? Active { get; private set; }

    /// <summary>Set while the level badge is showing, so the overlay stays just under it.</summary>
    public static IntPtr OsdAbove;

    readonly LiveOptions o;
    readonly Dispatcher ui;
    readonly Thread thread;
    readonly object gate = new();
    double target, current = 1;
    volatile bool stopRequested, stopNow;

    public LiveView View => o.View;
    public bool Stopping => stopRequested;
    public bool UsingGpu { get; private set; }
    public double Target { get { lock (gate) return target; } }
    public double CurrentLevel => Volatile.Read(ref current);
    public string? FailReason { get; private set; }
    public event Action<LiveZoom>? Ended;

    static WndProc? hostProc;
    static string? hostClass;
    static IntPtr borderBrush;
    static bool paintBorder;

    LiveZoom(LiveOptions o, Dispatcher ui)
    {
        this.o = o;
        this.ui = ui;
        target = Math.Clamp(o.Level, o.Min, o.Max);
        thread = new Thread(Run) { IsBackground = true, Name = "Ready Zoom and Record live zoom", Priority = ThreadPriority.AboveNormal };
    }

    public static LiveZoom Start(LiveOptions o, Dispatcher ui)
    {
        var z = new LiveZoom(o, ui);
        Active = z;
        z.thread.Start();
        return z;
    }

    public double ZoomBy(double notches)
    {
        lock (gate)
        {
            target = Math.Clamp(Math.Round((target + notches * o.Step) * 100) / 100, o.Min, o.Max);
            return target;
        }
    }

    public void Stop(bool animated = true)
    {
        if (!animated) stopNow = true;
        stopRequested = true;
    }

    public void Join(int ms) { try { thread.Join(ms); } catch { } }

    // ------------------------------------------------------------------ the live thread

    static IntPtr HostProc(IntPtr h, uint msg, IntPtr wp, IntPtr lp)
    {
        switch ((int)msg)
        {
            case WM_NCHITTEST: return new IntPtr(HTTRANSPARENT);
            case WM_MOUSEACTIVATE: return new IntPtr(MA_NOACTIVATE);
            case WM_ERASEBKGND: return new IntPtr(1);
            case WM_DPICHANGED: return IntPtr.Zero;      // we size the window ourselves, in pixels
            case WM_PAINT:
                BeginPaint(h, out var ps);
                if (paintBorder && borderBrush != IntPtr.Zero && GetClientRect(h, out var r)) FillRect(ps.hdc, ref r, borderBrush);
                EndPaint(h, ref ps);
                return IntPtr.Zero;
        }
        return DefWindowProc(h, msg, wp, lp);
    }

    static void EnsureClass()
    {
        if (hostClass != null) return;
        hostProc = HostProc;
        var wc = new WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(hostProc),
            hInstance = GetModuleHandle(null),
            hCursor = LoadCursor(IntPtr.Zero, new IntPtr(32512)),
            lpszClassName = "ReadyZoomAndRecord.LiveHost",
        };
        if (RegisterClassEx(ref wc) == 0 && Marshal.GetLastWin32Error() != 1410 /* already exists */)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not register the live zoom window.");
        hostClass = wc.lpszClassName;
    }

    static bool Pump()
    {
        while (PeekMessage(out var msg, IntPtr.Zero, 0, 0, PM_REMOVE))
        {
            if (msg.message == WM_QUIT) return false;
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }
        return true;
    }

    static uint AccentColorRef()
    {
        try
        {
            if (DwmGetColorizationColor(out uint argb, out _) == 0)
                return Rgb((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
        }
        catch { }
        return Rgb(0x2F, 0x6F, 0xE0);
    }

    static MAGCOLOREFFECT Effect(ColorFilter f) => f switch
    {
        ColorFilter.Inverted => new MAGCOLOREFFECT { t = new float[] { -1, 0, 0, 0, 0, 0, -1, 0, 0, 0, 0, 0, -1, 0, 0, 0, 0, 0, 1, 0, 1, 1, 1, 0, 1 } },
        ColorFilter.Grayscale => new MAGCOLOREFFECT { t = new float[] { 0.3f, 0.3f, 0.3f, 0, 0, 0.59f, 0.59f, 0.59f, 0, 0, 0.11f, 0.11f, 0.11f, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 1 } },
        _ => new MAGCOLOREFFECT { t = new float[] { 1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 1 } },
    };

    /// <summary>Extra pixels the magnifier extends past its clipping container, room for the sub-pixel nudge.</summary>
    const int Slack = 16;

    static bool Inside(RECT r, POINT p) => p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;

    double FrameInterval(MonitorInfo m)
    {
        int hz = m.RefreshRate;
        // The CPU renderer copies the whole view every frame, so "match the display" stops at 60 fps there.
        int fps = o.FpsCap > 0 ? Math.Min(o.FpsCap, hz) : UsingGpu ? hz : Math.Min(hz, 60);
        return 1.0 / Math.Clamp(fps, 20, 360);
    }

    /// <summary>Testing aid: with READYZOOM_FRAME_DUMP set to a .png path, the CPU renderer saves one frame it drew.
    /// (A normal screenshot can't show it, because the live window is kept out of screen captures.)</summary>
    static readonly string? DumpPath = Environment.GetEnvironmentVariable("READYZOOM_FRAME_DUMP");

    static void DumpFrame(IntPtr wdc, int w, int h)
    {
        try
        {
            using var bmp = new System.Drawing.Bitmap(w, h);
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                IntPtr dst = g.GetHdc();
                BitBlt(dst, 0, 0, w, h, wdc, 0, 0, SRCCOPY);
                g.ReleaseHdc(dst);
            }
            bmp.Save(DumpPath!, System.Drawing.Imaging.ImageFormat.Png);
        }
        catch (Exception ex) { Log.Error("frame dump", ex); }
    }

    static IntPtr ZAbove()
    {
        IntPtr osd = OsdAbove;
        return osd != IntPtr.Zero && IsWindowVisible(osd) ? osd : HWND_TOPMOST;
    }

    void Run()
    {
        IntPtr host = IntPtr.Zero, clip = IntPtr.Zero, mag = IntPtr.Zero, memDC = IntPtr.Zero, memBmp = IntPtr.Zero, memOld = IntPtr.Zero, ringPen = IntPtr.Zero;
        int memW = 0, memH = 0;
        bool magInit = false;
        timeBeginPeriod(1);
        try
        {
            EnsureClass();
            IntPtr hInst = GetModuleHandle(null);
            uint accent = AccentColorRef();
            borderBrush = CreateSolidBrush(accent);
            paintBorder = o.View == LiveView.Lens;

            var m0 = Monitors.FromCursor();
            host = CreateWindowEx(WS_EX_TOPMOST | WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
                hostClass!, "Ready Zoom and Record live zoom", WS_POPUP | WS_CLIPCHILDREN,
                m0.Bounds.Left, m0.Bounds.Top, m0.Bounds.Width, m0.Bounds.Height, IntPtr.Zero, IntPtr.Zero, hInst, IntPtr.Zero);
            if (host == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not create the live zoom window.");
            SetDwmInt(host, DWMWA_TRANSITIONS_FORCEDISABLED, 1);
            SetLayeredWindowAttributes(host, 0, 0, LWA_ALPHA);     // invisible until the first frames are drawn

            if (o.UseGpu)
            {
                try { magInit = MagInitialize(); } catch (Exception ex) { Log.Error("MagInitialize", ex); }
                if (magInit)
                {
                    // The magnifier sits in a clipping container, a little larger than it, so it can be nudged by a
                    // fraction of a zoomed pixel each frame (the magnifier only takes whole-pixel source areas).
                    clip = CreateWindowEx(0, hostClass!, null, WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN,
                        0, 0, m0.Bounds.Width, m0.Bounds.Height, host, IntPtr.Zero, hInst, IntPtr.Zero);
                    if (clip != IntPtr.Zero)
                        mag = CreateWindowEx(0, WC_MAGNIFIER, "Ready Zoom and Record magnifier", WS_CHILD | WS_VISIBLE,
                            0, 0, m0.Bounds.Width + Slack, m0.Bounds.Height + Slack, clip, IntPtr.Zero, hInst, IntPtr.Zero);
                }
                if (mag != IntPtr.Zero)
                {
                    var exclude = new List<IntPtr> { host };
                    exclude.AddRange(o.Exclude.Where(h => h != IntPtr.Zero));
                    MagSetWindowFilterList(mag, MW_FILTERMODE_EXCLUDE, exclude.Count, exclude.ToArray());
                    try { MagSetLensUseBitmapSmoothing(mag, o.Smooth); } catch (EntryPointNotFoundException) { }
                    if (o.Filter != ColorFilter.None) { var fx = Effect(o.Filter); MagSetColorEffect(mag, ref fx); }
                    UsingGpu = true;
                }
                else Log.Write("The Windows magnifier is not available; live zoom is using the CPU renderer.");
            }
            if (!UsingGpu && !SetWindowDisplayAffinity(host, WDA_EXCLUDEFROMCAPTURE))
                Log.Write("Could not keep the live zoom window out of its own screen copy (needs Windows 10 2004 or later).");

            var clock = Stopwatch.StartNew();
            double last = 0, zoom = o.Animate ? 1.0 : Target, appliedZoom = -1, interval = FrameInterval(m0);
            MonitorInfo? placed = null;
            int lensW = 0, lensH = 0, border = 0, frame = 0, lastOx = int.MinValue, lastOy = int.MinValue;
            bool revealed = false, quit = false;
            ShowWindow(host, SW_SHOWNOACTIVATE);

            while (!quit)
            {
                if (!Pump() || stopNow) break;
                double now = clock.Elapsed.TotalSeconds, dt = Math.Clamp(now - last, 0, 0.1);
                last = now;

                double goal = stopRequested ? 1.0 : Target;
                if (o.Animate)
                {
                    zoom += (goal - zoom) * (1 - Math.Exp(-dt / 0.085));
                    if (Math.Abs(goal - zoom) < 0.003) zoom = goal;
                }
                else zoom = goal;
                Volatile.Write(ref current, zoom);
                if (stopRequested && (!o.Animate || zoom <= 1.0005)) break;

                var c = Monitors.Cursor();
                var m = placed != null && Inside(placed.Bounds, c) ? placed : Monitors.FromPoint(c);
                double left, top;              // exact (fractional) top-left of the area being magnified
                int dx, dy, outW, outH;

                if (o.View == LiveView.FullScreen)
                {
                    if (placed == null || (o.FollowMonitors && m.Handle != placed.Handle))
                    {
                        placed = m;
                        var b = m.Bounds;
                        SetWindowPos(host, ZAbove(), b.Left, b.Top, b.Width, b.Height, SWP_NOACTIVATE);
                        if (clip != IntPtr.Zero) SetWindowPos(clip, IntPtr.Zero, 0, 0, b.Width, b.Height, SWP_NOZORDER | SWP_NOACTIVATE);
                        if (mag != IntPtr.Zero) SetWindowPos(mag, IntPtr.Zero, 0, 0, b.Width + Slack, b.Height + Slack, SWP_NOZORDER | SWP_NOACTIVATE);
                        lastOx = lastOy = int.MinValue;
                        interval = FrameInterval(m);
                    }
                    else if (frame % 4 == 0)
                        SetWindowPos(host, ZAbove(), 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);

                    var a = placed.Bounds;
                    outW = a.Width; outH = a.Height; dx = dy = 0;
                    double relX = Math.Clamp(c.X - a.Left, 0, outW), relY = Math.Clamp(c.Y - a.Top, 0, outH);
                    left = a.Left + relX * (1 - 1 / zoom);
                    top = a.Top + relY * (1 - 1 / zoom);
                }
                else
                {
                    int lw = Math.Max(40, (int)Math.Round(o.LensWidth * m.Scale)), lh = Math.Max(40, (int)Math.Round(o.LensHeight * m.Scale));
                    int bw = Math.Max(2, (int)Math.Round(2 * m.Scale));
                    bool resized = lw != lensW || lh != lensH || bw != border;
                    SetWindowPos(host, ZAbove(), c.X - lw / 2, c.Y - lh / 2, lw, lh, SWP_NOACTIVATE | (resized ? 0 : SWP_NOSIZE));
                    if (resized)
                    {
                        lensW = lw; lensH = lh; border = bw;
                        bool circle = o.Shape == LensShape.Circle;
                        SetWindowRgn(host, circle ? CreateEllipticRgn(0, 0, lw + 1, lh + 1) : IntPtr.Zero, true);
                        if (clip != IntPtr.Zero)
                        {
                            SetWindowPos(clip, IntPtr.Zero, bw, bw, lw - 2 * bw, lh - 2 * bw, SWP_NOZORDER | SWP_NOACTIVATE);
                            SetWindowRgn(clip, circle ? CreateEllipticRgn(0, 0, lw - 2 * bw + 1, lh - 2 * bw + 1) : IntPtr.Zero, true);
                            SetWindowPos(mag, IntPtr.Zero, 0, 0, lw - 2 * bw + Slack, lh - 2 * bw + Slack, SWP_NOZORDER | SWP_NOACTIVATE);
                            lastOx = lastOy = int.MinValue;
                        }
                        if (ringPen != IntPtr.Zero) DeleteObject(ringPen);
                        ringPen = CreatePen(PS_SOLID, bw, accent);
                        InvalidateRect(host, IntPtr.Zero, true);
                    }
                    if (placed == null || m.Handle != placed.Handle) { placed = m; interval = FrameInterval(m); }
                    outW = lw - 2 * bw; outH = lh - 2 * bw; dx = dy = bw;
                    left = c.X - outW / (2 * zoom);       // centered exactly on the pointer
                    top = c.Y - outH / (2 * zoom);
                }

                // The source area has to start on a whole pixel. Instead of letting the picture jump by up to a whole
                // zoomed pixel as the level animates (the shake), shift the drawn picture by the leftover fraction.
                int lf = (int)Math.Floor(left), tf = (int)Math.Floor(top);
                int ox = (int)Math.Round((left - lf) * zoom), oy = (int)Math.Round((top - tf) * zoom);
                var src = new RECT(lf, tf, lf + (int)Math.Ceiling((outW + Slack) / zoom), tf + (int)Math.Ceiling((outH + Slack) / zoom));

                if (UsingGpu)
                {
                    if (zoom != appliedZoom)
                    {
                        var t = MAGTRANSFORM.Scale(zoom);
                        MagSetWindowTransform(mag, ref t);
                        appliedZoom = zoom;
                    }
                    if (ox != lastOx || oy != lastOy)
                    {
                        SetWindowPos(mag, IntPtr.Zero, -ox, -oy, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOCOPYBITS);
                        lastOx = ox; lastOy = oy;
                    }
                    MagSetWindowSource(mag, src);
                    InvalidateRect(mag, IntPtr.Zero, false);
                }
                else
                {
                    int sw = src.Width, sh = src.Height;
                    if (memDC == IntPtr.Zero || sw > memW || sh > memH)
                    {
                        if (memDC != IntPtr.Zero) { SelectObject(memDC, memOld); DeleteObject(memBmp); DeleteDC(memDC); }
                        memW = Math.Max(sw, placed!.Bounds.Width + Slack); memH = Math.Max(sh, placed.Bounds.Height + Slack);
                        IntPtr sdc = GetDC(IntPtr.Zero);
                        memDC = CreateCompatibleDC(sdc);
                        memBmp = CreateCompatibleBitmap(sdc, memW, memH);
                        memOld = SelectObject(memDC, memBmp);
                        ReleaseDC(IntPtr.Zero, sdc);
                    }
                    IntPtr screen = GetDC(IntPtr.Zero);
                    BitBlt(memDC, 0, 0, sw, sh, screen, src.Left, src.Top, SRCCOPY | CAPTUREBLT);
                    ReleaseDC(IntPtr.Zero, screen);
                    IntPtr wdc = GetDC(host);
                    SetStretchBltMode(wdc, o.Smooth ? HALFTONE : COLORONCOLOR);
                    SetBrushOrgEx(wdc, 0, 0, IntPtr.Zero);
                    StretchBlt(wdc, dx - ox, dy - oy, (int)Math.Round(sw * zoom), (int)Math.Round(sh * zoom), memDC, 0, 0, sw, sh,
                        o.Filter == ColorFilter.Inverted ? NOTSRCCOPY : SRCCOPY);
                    if (o.View == LiveView.Lens)
                    {
                        if (o.Shape == LensShape.Circle)
                        {
                            IntPtr oldPen = SelectObject(wdc, ringPen), oldBrush = SelectObject(wdc, GetStockObject(NULL_BRUSH));
                            Ellipse(wdc, border / 2, border / 2, lensW - border / 2, lensH - border / 2);
                            SelectObject(wdc, oldPen); SelectObject(wdc, oldBrush);
                        }
                        else
                        {
                            var r1 = new RECT(0, 0, lensW, border); FillRect(wdc, ref r1, borderBrush);
                            var r2 = new RECT(0, lensH - border, lensW, lensH); FillRect(wdc, ref r2, borderBrush);
                            var r3 = new RECT(0, 0, border, lensH); FillRect(wdc, ref r3, borderBrush);
                            var r4 = new RECT(lensW - border, 0, lensW, lensH); FillRect(wdc, ref r4, borderBrush);
                        }
                    }
                    if (frame == 40 && DumpPath != null) DumpFrame(wdc, lensW > 0 && o.View == LiveView.Lens ? lensW : outW, lensH > 0 && o.View == LiveView.Lens ? lensH : outH);
                    ReleaseDC(host, wdc);
                }

                frame++;
                if (!revealed && frame >= 3)
                {
                    SetLayeredWindowAttributes(host, 0, 255, LWA_ALPHA);
                    revealed = true;
                }

                // Pace to the display: wait for the compositor, then top up to the frame-rate cap.
                try { DwmFlush(); } catch { }
                double wait = interval - (clock.Elapsed.TotalSeconds - now);
                while (wait > 0.0015)
                {
                    MsgWaitForMultipleObjectsEx(0, IntPtr.Zero, (uint)Math.Max(1, wait * 1000 - 0.5), QS_ALLINPUT, MWMO_INPUTAVAILABLE);
                    if (!Pump()) { quit = true; break; }
                    if (stopNow) break;
                    wait = interval - (clock.Elapsed.TotalSeconds - now);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("live zoom", ex);
            FailReason = ex.Message;
        }
        finally
        {
            if (host != IntPtr.Zero) { ShowWindow(host, SW_HIDE); DestroyWindow(host); }
            if (magInit) { try { MagUninitialize(); } catch { } }
            if (memDC != IntPtr.Zero) { SelectObject(memDC, memOld); DeleteObject(memBmp); DeleteDC(memDC); }
            if (ringPen != IntPtr.Zero) DeleteObject(ringPen);
            if (borderBrush != IntPtr.Zero) { DeleteObject(borderBrush); borderBrush = IntPtr.Zero; }
            timeEndPeriod(1);
            ui.BeginInvoke(() =>
            {
                if (Active == this) Active = null;
                Ended?.Invoke(this);
            });
        }
    }
}

/// <summary>
/// While live zoom is on: a low-level mouse hook, on its own thread, that turns modifier + wheel into zoom.
/// It only swallows wheel turns made with the chosen modifiers held, and is removed as soon as live zoom ends.
/// </summary>
internal static class WheelHook
{
    static Thread? thread;
    static uint threadId;
    static HookProc? proc;
    static volatile WheelModifier mode;
    static Action<double>? onWheel;

    public static void Start(WheelModifier m, Action<double> wheel)
    {
        mode = m;
        onWheel = wheel;
        if (thread != null || m == WheelModifier.Off) return;
        using var ready = new ManualResetEventSlim();
        thread = new Thread(() =>
        {
            threadId = GetCurrentThreadId();
            proc = Callback;
            IntPtr hook = SetWindowsHookEx(WH_MOUSE_LL, proc, GetModuleHandle(null), 0);
            if (hook == IntPtr.Zero) Log.Write($"Mouse wheel hook failed ({Marshal.GetLastWin32Error()}).");
            PeekMessage(out _, IntPtr.Zero, 0, 0, 0);    // make sure this thread has a message queue
            ready.Set();
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0) { TranslateMessage(ref msg); DispatchMessage(ref msg); }
            if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
        }) { IsBackground = true, Name = "Ready Zoom and Record wheel" };
        thread.Start();
        ready.Wait(1000);
    }

    public static void Stop()
    {
        var t = thread;
        if (t == null) return;
        thread = null;
        PostThreadMessage(threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        t.Join(500);
    }

    static bool ModifiersHeld()
    {
        bool ctrl = KeyDown(VK_CONTROL), alt = KeyDown(VK_MENU), shift = KeyDown(VK_SHIFT);
        return mode switch
        {
            WheelModifier.CtrlAlt => ctrl && alt,
            WheelModifier.CtrlShift => ctrl && shift && !alt,
            WheelModifier.Ctrl => ctrl && !alt && !shift,
            _ => false,
        };
    }

    static IntPtr Callback(int code, IntPtr wp, IntPtr lp)
    {
        if (code >= 0 && wp.ToInt32() == WM_MOUSEWHEEL && ModifiersHeld())
        {
            int data = Marshal.ReadInt32(lp, 8);
            short delta = (short)((data >> 16) & 0xFFFF);
            try { onWheel?.Invoke(delta / 120.0); } catch { }
            return new IntPtr(1);
        }
        return CallNextHookEx(IntPtr.Zero, code, wp, lp);
    }
}
