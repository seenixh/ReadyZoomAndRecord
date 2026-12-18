using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ReadyZoom;

/// <summary>
/// The logs saved to one text file, to send for a problem to be looked at: what this copy is (its version, Windows, the
/// screens and how capturing is set up), then the app's log, the scrolling capture's log and the logs of the updates it
/// installed. Everything in it is masked for personal details (see <see cref="LogPrivacy"/>), so it can be read before
/// it's sent. (The same report as Ready Radio's Save logs….)
/// </summary>
internal static class LogReport
{
    /// <summary>"ReadyZoomAndRecord-logs-2026-12-17-1840.txt"</summary>
    public static string FileName => $"ReadyZoomAndRecord-logs-{DateTime.Now:yyyy-MM-dd-HHmm}.txt";

    /// <summary>"Windows 11 25H2 (build 26300.1234), X64"</summary>
    public static string WindowsText
    {
        get
        {
            var v = Environment.OSVersion.Version;
            string name = v.Major == 10 && v.Build >= 22000 ? "Windows 11" : v.Major == 10 ? "Windows 10" : $"Windows {v.Major}.{v.Minor}";
            string? release = null;
            int? revision = null;
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
                release = key?.GetValue("DisplayVersion") as string;
                revision = key?.GetValue("UBR") as int?;
            }
            catch { /* the build alone will do */ }
            string build = revision is { } r ? $"{v.Build}.{r}" : $"{v.Build}";
            return $"{name}{(string.IsNullOrWhiteSpace(release) ? "" : " " + release)} (build {build}), {RuntimeInformation.OSArchitecture}";
        }
    }

    /// <summary>"1.8.0 (installed)"</summary>
    public static string VersionText => $"{Updates.CurrentText} ({(Updates.Installed ? "installed" : "stand-alone")})";

    /// <summary>Writes the logs to a file. Everything is masked for personal details.</summary>
    public static void Save(string path, AppSettings s)
    {
        var text = new StringBuilder();
        text.AppendLine($"Ready Zoom and Record logs, saved {DateTime.Now:yyyy-MM-dd HH:mm}");
        text.AppendLine("Personal details are masked: " + string.Join(", ", LogPrivacy.Marks) + " stand in for them.");
        text.AppendLine();
        text.AppendLine("== This copy ==");
        foreach (var line in AboutLines(s)) text.AppendLine(line);

        text.AppendLine();
        text.AppendLine("== The app's log (oldest first) ==");
        bool any = false;
        foreach (var file in new[] { Log.OldFilePath, Log.FilePath })
        {
            if (Read(file) is not { } log) continue;
            text.Append(log);
            if (!log.EndsWith('\n')) text.AppendLine();
            any = true;
        }
        if (!any) text.AppendLine("(empty)");

        text.AppendLine();
        text.AppendLine("== The scrolling capture's log (oldest first) ==");
        any = false;
        foreach (var file in new[] { ScrollLog.OldFilePath, ScrollLog.FilePath })
        {
            if (Read(file) is not { } log) continue;
            text.Append(WithoutTitles(log));
            if (!log.EndsWith('\n')) text.AppendLine();
            any = true;
        }
        if (!any) text.AppendLine("(none: no scrolling capture yet)");

        text.AppendLine();
        text.AppendLine("== The logs of updates the app installed ==");
        var updates = UpdateLogs();
        if (updates.Count == 0) text.AppendLine("(none)");
        foreach (var file in updates)
        {
            text.AppendLine($"--- {Path.GetFileName(file)} ---");
            text.AppendLine(Read(file) ?? "(couldn't be read)");
        }

        // Masked once more as a whole: lines written by versions from before the masking, and the installers' own logs
        File.WriteAllText(path, LogPrivacy.Scrub(text.ToString()), new UTF8Encoding(false));
    }

    /// <summary>The address of GitHub's form for a new issue, with the version and Windows filled in (nothing personal).</summary>
    public static string IssueUrl()
    {
        string body =
            "**What happened?**\n\n\n" +
            "**What did you expect to happen?**\n\n\n" +
            "**How to make it happen again** (if you know)\n\n\n" +
            "**Logs**\nIn Ready Zoom and Record: Settings › Problems and logs › Save logs…, then drag the file it saved into this box.\n\n" +
            $"---\nReady Zoom and Record {VersionText} · {WindowsText}";
        return $"{Updates.IssuesUrl}/new?body={Uri.EscapeDataString(body)}";
    }

    // What this copy is, and how it's set up (nothing personal: no folders, file names or windows)
    static IEnumerable<string> AboutLines(AppSettings s)
    {
        yield return $"Ready Zoom and Record {VersionText}, {RuntimeInformation.FrameworkDescription}";
        yield return WindowsText;
        var screens = System.Windows.Forms.Screen.AllScreens;
        yield return $"Screens: {screens.Length}";
        foreach (var sc in screens)
        {
            string scale = "";
            try
            {
                var m = Monitors.FromPoint(new Native.POINT(sc.Bounds.Left + sc.Bounds.Width / 2, sc.Bounds.Top + sc.Bounds.Height / 2));
                scale = $" at {m.Scale * 100:0}%, {m.RefreshRate} Hz";
            }
            catch { }
            yield return $"  {sc.Bounds.Width} x {sc.Bounds.Height}{scale}{(sc.Primary ? " (main)" : "")}";
        }
        yield return $"Capture: {s.CaptureFormat}, then {s.AfterCapture}; delay {(s.CaptureDelay > 0 ? s.CaptureDelay + " s" : "none")}; " +
                     $"window pictures {s.WindowCapture}; pointer {(s.CaptureCursor ? "in" : "left out")}; magnifier {(s.CaptureMagnifier ? "on" : "off")}; " +
                     $"desktop icons {(s.HideDesktopIcons ? "hidden" : "shown")}";
        yield return $"Recording: {s.RecordFps} frames a second, {s.RecordQuality} quality; system sound {(s.RecordSystemAudio ? "on" : "off")}; " +
                     $"microphone {(s.RecordMic ? "on" : "off")}";
        yield return $"Graphics: {s.Renderer}, {s.Gpu}";
        yield return "Shortcuts: " + string.Join(", ", new[]
        {
            ("still zoom", s.HotkeyStill), ("live zoom", s.HotkeyLive), ("region", s.HotkeyRegion), ("full screen", s.HotkeyFullScreen),
            ("window", s.HotkeyWindow), ("scrolling", s.HotkeyScroll), ("record", s.HotkeyRecord), ("capture menu", s.HotkeyCaptureMenu),
        }.Select(k => $"{k.Item1} {(string.IsNullOrEmpty(k.Item2) ? "none" : k.Item2)}"));
        yield return $"Updates: {(s.CheckForUpdates ? "checked automatically" : "checked by hand")}, " +
                     $"{(s.InstallUpdatesAutomatically ? "installed by themselves" : "installed when chosen")}";
        yield return $"Starts with Windows: {(s.StartWithWindows ? "yes" : "no")}; closes to the notification area: {(s.CloseToTray ? "yes" : "no")}";
    }

    // Older scrolling capture logs named the windows they looked at; a window's title can name a person or a document
    static readonly Regex QuotedTitle = new(@"""[^""\r\n]*""(?= at -?\d+,-?\d+ \d+x\d+)", RegexOptions.Compiled);
    internal static string WithoutTitles(string log) => QuotedTitle.Replace(log, "\"(title left out)\"");

    static List<string> UpdateLogs()
    {
        try
        {
            return Directory.Exists(Updates.Folder)
                ? Directory.GetFiles(Updates.Folder, "*.log").OrderBy(File.GetLastWriteTime).ToList()
                : new List<string>();
        }
        catch { return new List<string>(); }
    }

    // Read even while the app is writing to it
    static string? Read(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }
        catch { return null; }
    }
}
