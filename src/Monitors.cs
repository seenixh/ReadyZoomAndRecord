using System;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using static ReadyZoom.Native;

namespace ReadyZoom;

/// <summary>A monitor in physical pixels (the process is per-monitor DPI aware).</summary>
internal sealed record MonitorInfo(IntPtr Handle, RECT Bounds, RECT Work, double Scale, string Device)
{
    public int RefreshRate
    {
        get
        {
            try
            {
                var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
                if (EnumDisplaySettings(Device, -1, ref dm) && dm.dmDisplayFrequency > 1) return dm.dmDisplayFrequency;
            }
            catch { }
            return 60;
        }
    }
}

internal static class Monitors
{
    public static POINT Cursor()
    {
        GetCursorPos(out var p);
        return p;
    }

    public static MonitorInfo FromCursor() => FromPoint(Cursor());

    public static MonitorInfo FromPoint(POINT p) => FromHandle(MonitorFromPoint(p, MONITOR_DEFAULTTONEAREST));

    public static MonitorInfo FromHandle(IntPtr h)
    {
        var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        GetMonitorInfo(h, ref mi);
        double scale = 1;
        try { if (GetDpiForMonitor(h, 0, out uint dx, out _) == 0 && dx > 0) scale = dx / 96.0; } catch { }
        return new MonitorInfo(h, mi.rcMonitor, mi.rcWork, scale, mi.szDevice ?? "");
    }
}

/// <summary>A frozen picture of one monitor.</summary>
internal sealed class Capture
{
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required byte[] Pixels { get; init; }    // BGRA, top-down, stride = Width * 4
    public required BitmapSource Bitmap { get; init; }

    public uint PixelAt(int x, int y)
    {
        if (x < 0 || y < 0 || x >= Width || y >= Height) return 0;
        int i = (y * Width + x) * 4;
        return (uint)(Pixels[i + 2] << 16 | Pixels[i + 1] << 8 | Pixels[i]);
    }

    /// <summary>Copies a screen rectangle with GDI (the desktop as Windows composed it, layered windows included).</summary>
    public static Capture Screen(RECT r) => Screen(r, false);

    /// <summary>As <see cref="Screen(RECT)"/>, optionally with the mouse pointer drawn in.</summary>
    public static Capture Screen(RECT r, bool cursor)
    {
        int w = Math.Max(1, r.Width), h = Math.Max(1, r.Height);
        var bmi = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = w, biHeight = -h,  // negative: top-down rows
            biPlanes = 1, biBitCount = 32, biCompression = 0
        };
        IntPtr screen = GetDC(IntPtr.Zero), mem = IntPtr.Zero, dib = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            mem = CreateCompatibleDC(screen);
            dib = CreateDIBSection(screen, ref bmi, 0, out IntPtr bits, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero) throw new InvalidOperationException("Could not make a bitmap for the screen capture.");
            old = SelectObject(mem, dib);
            BitBlt(mem, 0, 0, w, h, screen, r.Left, r.Top, SRCCOPY | CAPTUREBLT);
            if (cursor) DrawCursor(mem, r.Left, r.Top);
            GdiFlush();
            var px = new byte[w * h * 4];
            Marshal.Copy(bits, px, 0, px.Length);
            var bmp = BitmapSource.Create(w, h, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null, px, w * 4);
            bmp.Freeze();
            return new Capture { Width = w, Height = h, Pixels = px, Bitmap = bmp };
        }
        finally
        {
            if (old != IntPtr.Zero) SelectObject(mem, old);
            if (dib != IntPtr.Zero) DeleteObject(dib);
            if (mem != IntPtr.Zero) DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    static void DrawCursor(IntPtr hdc, int originX, int originY)
    {
        var ci = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
        if (!GetCursorInfo(ref ci) || (ci.flags & 1) == 0 || ci.hCursor == IntPtr.Zero) return;
        int hx = 0, hy = 0;
        if (GetIconInfo(ci.hCursor, out var ii))
        {
            hx = ii.xHotspot; hy = ii.yHotspot;
            if (ii.hbmMask != IntPtr.Zero) DeleteObject(ii.hbmMask);
            if (ii.hbmColor != IntPtr.Zero) DeleteObject(ii.hbmColor);
        }
        DrawIconEx(hdc, ci.pt.X - hx - originX, ci.pt.Y - hy - originY, ci.hCursor, 0, 0, 0, IntPtr.Zero, 3 /* DI_NORMAL */);
    }

    /// <summary>A part of this capture as its own picture (x, y relative to this capture).</summary>
    public BitmapSource Crop(int x, int y, int w, int h)
    {
        x = Math.Clamp(x, 0, Width - 1); y = Math.Clamp(y, 0, Height - 1);
        w = Math.Clamp(w, 1, Width - x); h = Math.Clamp(h, 1, Height - y);
        var px = new byte[w * h * 4];
        for (int row = 0; row < h; row++) Buffer.BlockCopy(Pixels, ((y + row) * Width + x) * 4, px, row * w * 4, w * 4);
        var bmp = BitmapSource.Create(w, h, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null, px, w * 4);
        bmp.Freeze();
        return bmp;
    }
}
