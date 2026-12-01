using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using static ReadyZoom.Native;

namespace ReadyZoom;

internal sealed record WindowInfo(IntPtr Hwnd, string Title, RECT Bounds, bool Minimized, string App);

/// <summary>Finding windows and taking pictures of the screen, a window or an area.</summary>
internal static class ScreenGrab
{
    public static RECT VirtualScreen
    {
        get
        {
            const int SM_XVIRTUALSCREEN = 76, SM_YVIRTUALSCREEN = 77, SM_CXVIRTUALSCREEN = 78, SM_CYVIRTUALSCREEN = 79;
            int x = GetSystemMetrics(SM_XVIRTUALSCREEN), y = GetSystemMetrics(SM_YVIRTUALSCREEN);
            return new RECT(x, y, x + GetSystemMetrics(SM_CXVIRTUALSCREEN), y + GetSystemMetrics(SM_CYVIRTUALSCREEN));
        }
    }

    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);

    public static RECT Intersect(RECT a, RECT b) =>
        new(Math.Max(a.Left, b.Left), Math.Max(a.Top, b.Top), Math.Min(a.Right, b.Right), Math.Min(a.Bottom, b.Bottom));

    public static bool IsEmpty(RECT r) => r.Width <= 0 || r.Height <= 0;

    /// <summary>The window's visible frame (without the invisible resize borders Windows 10/11 add).</summary>
    public static RECT Bounds(IntPtr hwnd)
    {
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out var r, Marshal.SizeOf<RECT>()) == 0 && !IsEmpty(r)) return r;
        GetWindowRect(hwnd, out r);
        return r;
    }

    static bool Cloaked(IntPtr hwnd) => DwmGetWindowAttributeInt(hwnd, DWMWA_CLOAKED, out int c, 4) == 0 && c != 0;

    public static string Title(IntPtr hwnd)
    {
        int n = GetWindowTextLength(hwnd);
        if (n <= 0) return "";
        var sb = new StringBuilder(n + 1);
        GetWindowText(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    public static string ClassName(IntPtr hwnd)
    {
        var sb = new StringBuilder(256);
        GetClassName(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    static string AppName(IntPtr hwnd)
    {
        try
        {
            GetWindowThreadProcessId(hwnd, out int pid);
            using var p = Process.GetProcessById(pid);
            try { return p.MainModule?.FileVersionInfo.FileDescription is { Length: > 0 } d ? d : p.ProcessName; }
            catch { return p.ProcessName; }
        }
        catch { return ""; }
    }

    /// <summary>
    /// Top-level windows, front to back. <paramref name="altTabOnly"/> keeps the ones the Alt+Tab switcher would show
    /// (for the window list); otherwise every visible window counts (for clicking on one).
    /// </summary>
    public static List<WindowInfo> Windows(bool altTabOnly)
    {
        var list = new List<WindowInfo>();
        int self = Environment.ProcessId;
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || Cloaked(h)) return true;
            GetWindowThreadProcessId(h, out int pid);
            if (pid == self) return true;
            string cls = ClassName(h);
            if (cls is "Progman" or "WorkerW") return true;            // the desktop: falls back to the whole monitor
            long ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
            string title = Title(h);
            bool minimized = IsIconic(h);
            if (altTabOnly)
            {
                if (title.Length == 0 || (ex & WS_EX_TOOLWINDOW) != 0) return true;
                if (GetWindow(h, GW_OWNER) != IntPtr.Zero && (ex & 0x40000 /* WS_EX_APPWINDOW */) == 0) return true;
            }
            else if (minimized) return true;
            var r = Bounds(h);
            if (!minimized && (r.Width < 8 || r.Height < 8)) return true;
            list.Add(new WindowInfo(h, title, r, minimized, altTabOnly ? AppName(h) : ""));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    /// <summary>The smallest visible child window of <paramref name="top"/> under the point (a browser's page area,
    /// a document pane…), or the window itself.</summary>
    public static (IntPtr hwnd, RECT rect) ScrollTargetAt(IntPtr top, POINT p)
    {
        IntPtr best = top;
        var bestRect = Bounds(top);
        long bestArea = (long)bestRect.Width * bestRect.Height;
        EnumChildWindows(top, (h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            GetWindowRect(h, out var r);
            if (p.X < r.Left || p.X >= r.Right || p.Y < r.Top || p.Y >= r.Bottom) return true;
            if (r.Width < 120 || r.Height < 120) return true;
            long area = (long)r.Width * r.Height;
            if (area < bestArea) { best = h; bestRect = r; bestArea = area; }
            return true;
        }, IntPtr.Zero);
        return (best, bestRect);
    }

    public static ImageSource? Icon(IntPtr hwnd)
    {
        try
        {
            IntPtr h = SendMessagePtr(hwnd, WM_GETICON, new IntPtr(2) /* ICON_SMALL2 */, IntPtr.Zero);
            if (h == IntPtr.Zero) h = SendMessagePtr(hwnd, WM_GETICON, new IntPtr(1) /* ICON_BIG */, IntPtr.Zero);
            if (h == IntPtr.Zero) h = GetClassLongPtr(hwnd, GCLP_HICONSM);
            if (h == IntPtr.Zero) h = GetClassLongPtr(hwnd, GCLP_HICON);
            if (h == IntPtr.Zero) return null;
            var src = Imaging.CreateBitmapSourceFromHIcon(h, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        catch { return null; }
    }

    /// <summary>
    /// One frame of a window through Windows Graphics Capture: its own pixels even when other windows cover it.
    /// Returns null when that isn't possible (then the caller brings the window forward and copies the screen).
    /// </summary>
    public static async Task<BitmapSource?> WindowSnapshotAsync(IntPtr hwnd, bool cursor)
    {
        if (!GraphicsCaptureSession.IsSupported()) return null;
        D3DDevice? dev = null;
        try
        {
            dev = new D3DDevice();
            var item = D3DDevice.ItemForWindow(hwnd);
            using var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(dev.WinRT, DirectXPixelFormat.B8G8R8A8UIntNormalized, 1, item.Size);
            using var session = pool.CreateCaptureSession(item);
            session.IsCursorCaptureEnabled = cursor;
            try
            {
                var access = await GraphicsCaptureAccess.RequestAccessAsync(GraphicsCaptureAccessKind.Borderless);
                if (access == global::Windows.Security.Authorization.AppCapabilityAccess.AppCapabilityAccessStatus.Allowed) session.IsBorderRequired = false;
            }
            catch { }
            var got = new TaskCompletionSource<(byte[] px, int w, int h)?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var d = dev;
            pool.FrameArrived += (s, _) =>
            {
                try
                {
                    using var f = s.TryGetNextFrame();
                    if (f == null) return;
                    IntPtr tex = D3DDevice.TextureOf(f.Surface);
                    try
                    {
                        int w = f.ContentSize.Width, h = f.ContentSize.Height;
                        var desc = d.ReadPixelsFull(tex, out int tw, out int th);
                        // The texture can be larger than the window's content; keep the content part.
                        w = Math.Min(w, tw); h = Math.Min(h, th);
                        var px = new byte[w * h * 4];
                        for (int y = 0; y < h; y++) Buffer.BlockCopy(desc, y * tw * 4, px, y * w * 4, w * 4);
                        got.TrySetResult((px, w, h));
                    }
                    finally { Marshal.Release(tex); }
                }
                catch (Exception ex) { Log.Error("window snapshot frame", ex); got.TrySetResult(null); }
            };
            session.StartCapture();
            var done = await Task.WhenAny(got.Task, Task.Delay(1500));
            if (done != got.Task || got.Task.Result is not { } r) return null;
            // Rounded corners come through transparent: show them as the window's own border would, not as black.
            for (int i = 3; i < r.px.Length; i += 4) r.px[i] = 255;
            var bmp = BitmapSource.Create(r.w, r.h, 96, 96, PixelFormats.Bgra32, null, r.px, r.w * 4);
            bmp.Freeze();
            return bmp;
        }
        catch (Exception ex)
        {
            Log.Error("window snapshot", ex);
            return null;
        }
        finally { dev?.Dispose(); }
    }
}
