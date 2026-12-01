using System;
using System.IO;
using Microsoft.Win32;

namespace ReadyZoom;

/// <summary>
/// The app used to be called "Ready Zoom" (ReadyZoom.exe). Its folders and Windows entries move to the new name the
/// first time Ready Zoom and Record starts, so settings, captures and recordings carry on where they were.
/// </summary>
internal static class Rename
{
    public const string OldName = "Ready" + " Zoom";            // split so a find-and-replace of the name can't change it
    public const string OldExe = "Ready" + "Zoom.exe";

    /// <summary>Settings/log and temporary folders, before anything reads them.</summary>
    public static void MoveOldFolders()
    {
        MoveFolder(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), OldName), Log.Folder);
        MoveFolder(Path.Combine(Path.GetTempPath(), OldName), Path.Combine(Path.GetTempPath(), "Ready Zoom and Record"));
        try
        {
            string oldLog = Path.Combine(Log.Folder, "Ready" + "Zoom.log");
            if (File.Exists(oldLog) && !File.Exists(Log.FilePath)) File.Move(oldLog, Log.FilePath);
        }
        catch { }
    }

    /// <summary>Moves (or merges) a folder to its new name. Returns the folder to use from now on.</summary>
    public static string MoveFolder(string from, string to)
    {
        try
        {
            if (!Directory.Exists(from)) return to;
            if (!Directory.Exists(to))
            {
                Directory.Move(from, to);
                Log.Write($"Renamed {from} to {to}.");
                return to;
            }
            // Both exist: bring the old files across (never overwriting), then drop the old folder if it is empty.
            foreach (var f in Directory.EnumerateFiles(from))
            {
                string dest = Path.Combine(to, Path.GetFileName(f));
                if (!File.Exists(dest)) File.Move(f, dest);
            }
            foreach (var d in Directory.EnumerateDirectories(from))
            {
                string dest = Path.Combine(to, Path.GetFileName(d));
                if (!Directory.Exists(dest)) Directory.Move(d, dest);
            }
            if (Directory.GetFileSystemEntries(from).Length == 0) Directory.Delete(from);
            return to;
        }
        catch (Exception ex)
        {
            Log.Error("rename folder " + from, ex);
            return Directory.Exists(from) && !Directory.Exists(to) ? from : to;
        }
    }

    /// <summary>The startup entry and graphics-card preference under the old name / old program file.</summary>
    public static void RemoveOldEntries()
    {
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
            if (run?.GetValue(OldName) != null) run.DeleteValue(OldName, false);
        }
        catch { }
        try
        {
            string oldExe = Path.Combine(AppContext.BaseDirectory, OldExe);
            using var gpu = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\DirectX\UserGpuPreferences", true);
            if (gpu?.GetValue(oldExe) != null) gpu.DeleteValue(oldExe, false);
        }
        catch { }
    }
}
