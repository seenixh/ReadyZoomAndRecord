using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using static ReadyZoom.Native;

namespace ReadyZoom;

internal static class Program
{
    const string MutexName = @"Local\ReadyZoomAndRecord.SingleInstance.v1";
    static readonly string[] Commands = { "still", "live", "lens", "stop", "in", "out", "settings", "exit", "menu", "region", "screen", "window",
        "windowlist", "lastregion", "scroll", "webpage", "record", "recordwindow", "recordscreen", "draw", "history" };

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length > 0 && args[0].StartsWith("--test-", StringComparison.Ordinal)) return TestHarness.Run(args);
        string? cmd = CommandFrom(args);
        bool restarting = args.Any(a => a.Equals("--restart", StringComparison.OrdinalIgnoreCase));
        using var mutex = new Mutex(false, MutexName);
        bool owned;
        try { owned = mutex.WaitOne(restarting ? 8000 : 0); }
        catch (AbandonedMutexException) { owned = true; }

        if (!owned)
        {
            // Already running: hand the command over (a plain second launch opens Settings; a --tray launch does nothing).
            bool trayOnly = args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
            if (cmd != null || !trayOnly) Forward(cmd ?? "settings");
            return 0;
        }
        try
        {
            if (cmd == "exit") return 0;
            Rename.MoveOldFolders();
            var app = new App(args);
            return app.Run();
        }
        finally
        {
            ClipCursorNone(IntPtr.Zero);
            try { mutex.ReleaseMutex(); } catch { }
        }
    }

    public static string? CommandFrom(string[] args)
    {
        foreach (var a in args)
        {
            var t = a.TrimStart('-', '/').ToLowerInvariant();
            if (Commands.Contains(t)) return t;
        }
        return null;
    }

    static void Forward(string cmd)
    {
        for (int i = 0; i < 20; i++)
        {
            IntPtr h = FindWindowEx(HWND_MESSAGE, IntPtr.Zero, null, App.MessageWindowTitle);
            if (h != IntPtr.Zero)
            {
                GetWindowThreadProcessId(h, out int pid);
                AllowSetForegroundWindow(pid);      // so the running copy may bring its window to the front
                byte[] bytes = Encoding.Unicode.GetBytes(cmd);
                IntPtr mem = Marshal.AllocHGlobal(bytes.Length + 2);
                try
                {
                    Marshal.Copy(bytes, 0, mem, bytes.Length);
                    var cds = new COPYDATASTRUCT { dwData = new IntPtr(0x525A), cbData = bytes.Length, lpData = mem };
                    SendMessage(h, WM_COPYDATA, IntPtr.Zero, ref cds);
                }
                finally { Marshal.FreeHGlobal(mem); }
                return;
            }
            Thread.Sleep(150);
        }
    }
}
