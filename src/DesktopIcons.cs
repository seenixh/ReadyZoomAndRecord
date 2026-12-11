using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace ReadyZoom;

/// <summary>
/// Hides the desktop icons and their names while a picture is taken or a recording runs (Settings › Capture › Hide
/// desktop icons). Only the window that holds the icons is hidden and shown again: the Windows setting "Show desktop
/// icons" and the icons' places are not touched. A small marker file says they are hidden, so if the app ever ends
/// without showing them again, the next start does it (signing out, or restarting Explorer, brings them back too).
/// </summary>
internal static class DesktopIcons
{
    static string Marker => Path.Combine(Log.Folder, "desktop-icons-hidden");
    static IntPtr hidden;   // the icon list this app hid, shown again when the last user lets go
    static int users;

    /// <summary>
    /// Hides the icons until the result is disposed, and waits until the screen no longer shows them. Calls can nest
    /// (a picture taken during a recording): the icons come back when the last one lets go. Null when <paramref name="on"/>
    /// is false.
    /// </summary>
    public static IDisposable? Hide(bool on)
    {
        if (!on) return null;
        if (users++ == 0) HideNow();
        return new Release();
    }

    sealed class Release : IDisposable
    {
        bool done;
        public void Dispose()
        {
            if (done) return;
            done = true;
            if (--users == 0) ShowAgain();
        }
    }

    static void HideNow()
    {
        try
        {
            var (view, list) = Find();
            if (list == IntPtr.Zero || !IsWindowVisible(list)) return;   // none, or already hidden by Windows' own setting
            try { File.WriteAllText(Marker, "The desktop icons were hidden for a capture or recording."); } catch { }
            hidden = list;
            ShowWindowAsync(list, SW_HIDE);
            var sw = Stopwatch.StartNew();
            while (IsWindowVisible(list) && sw.ElapsedMilliseconds < 500) System.Threading.Thread.Sleep(5);
            // Have Explorer paint the wallpaper where the icons were before the screen is read. On a worker thread with
            // a time limit, so a busy Explorer can't hold up the capture for long.
            Task.Run(() => RedrawWindow(view, IntPtr.Zero, IntPtr.Zero, RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_UPDATENOW)).Wait(400);
            try { DwmFlush(); DwmFlush(); } catch { }
        }
        catch (Exception ex) { Log.Error("hide desktop icons", ex); }
    }

    static void ShowAgain()
    {
        try
        {
            if (hidden != IntPtr.Zero && IsWindow(hidden)) ShowWindowAsync(hidden, SW_SHOWNA);
            hidden = IntPtr.Zero;
            try { File.Delete(Marker); } catch { }
        }
        catch (Exception ex) { Log.Error("show desktop icons", ex); }
    }

    /// <summary>Shows the icons now if this app hid them (exiting, or a crash on the way out).</summary>
    public static void RestoreNow()
    {
        users = 0;
        if (hidden != IntPtr.Zero) ShowAgain();
    }

    /// <summary>At startup: the icons are still hidden from a run that ended without showing them again.</summary>
    public static void RestoreAfterCrash()
    {
        try
        {
            if (!File.Exists(Marker)) return;
            var (_, list) = Find();
            // Unless Windows' own "Show desktop icons" is off, in which case Windows hid them, not this app.
            if (list != IntPtr.Zero && !IsWindowVisible(list) && !WindowsHidesIcons())
            {
                ShowWindowAsync(list, SW_SHOWNA);
                Log.Write("Desktop icons were still hidden from the last run; shown again.");
            }
            File.Delete(Marker);
        }
        catch (Exception ex) { Log.Error("restore desktop icons", ex); }
    }

    static bool WindowsHidesIcons()
    {
        using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
        return k?.GetValue("HideIcons") is int v && v != 0;
    }

    /// <summary>The desktop's folder view and its icon list: under Progman, or under a WorkerW behind the wallpaper.</summary>
    static (IntPtr view, IntPtr list) Find()
    {
        IntPtr view = FindWindowEx(FindWindow("Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
        for (IntPtr w = IntPtr.Zero; view == IntPtr.Zero && (w = FindWindowEx(IntPtr.Zero, w, "WorkerW", null)) != IntPtr.Zero;)
            view = FindWindowEx(w, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (view == IntPtr.Zero) return (IntPtr.Zero, IntPtr.Zero);
        return (view, FindWindowEx(view, IntPtr.Zero, "SysListView32", null));
    }

    /// <summary>For --test-icons: whether the icon list is on screen now.</summary>
    public static bool Showing { get { var (_, l) = Find(); return l != IntPtr.Zero && IsWindowVisible(l); } }

    const int SW_HIDE = 0, SW_SHOWNA = 8;
    const uint RDW_INVALIDATE = 0x1, RDW_ERASE = 0x4, RDW_ALLCHILDREN = 0x80, RDW_UPDATENOW = 0x100;
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string? cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? title);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool RedrawWindow(IntPtr h, IntPtr rect, IntPtr rgn, uint flags);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
}
