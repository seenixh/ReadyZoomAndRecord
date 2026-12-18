using System;
using System.IO;

namespace ReadyZoom;

/// <summary>
/// The app's log, ReadyZoomAndRecord.log in the settings folder: what it does and what goes wrong (errors and crashes with
/// their details, and warnings), each run starting with the version and Windows. Personal details are masked before
/// anything is written (see <see cref="LogPrivacy"/>). Over 1 MB, the log becomes ReadyZoomAndRecord.log.old and a new one
/// starts. Settings › Problems and logs saves both in one file to send (see <see cref="LogReport"/>).
/// </summary>
internal static class Log
{
    static readonly object gate = new();

    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Ready Zoom and Record");
    public static string FilePath => Path.Combine(Folder, "ReadyZoomAndRecord.log");
    public static string OldFilePath => FilePath + ".old";

    /// <summary>Something the app did, worth knowing when a problem is looked at.</summary>
    public static void Info(string message) => Add("Info", message);

    /// <summary>Something that didn't go as it should, but the app carried on.</summary>
    public static void Warn(string message) => Add("Warning", message);

    /// <summary>An error, with its details.</summary>
    public static void Error(string where, Exception ex) => Add("Error", $"{where}: {ex}");

    public static void Error(string message) => Add("Error", message);

    /// <summary>The same as <see cref="Info"/>.</summary>
    public static void Write(string message) => Info(message);

    static void Add(string level, string message)
    {
        try
        {
            string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {LogPrivacy.Scrub(message)}{Environment.NewLine}";
            lock (gate)
            {
                Directory.CreateDirectory(Folder);
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > 1_000_000) File.Move(FilePath, OldFilePath, true);   // keep it small, and the last one too
                File.AppendAllText(FilePath, line);
            }
        }
        catch { }   // logging must never throw
    }
}
