using System;
using System.IO;

namespace ReadyZoom;

internal static class Log
{
    static readonly object gate = new();

    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Ready Zoom and Record");
    public static string FilePath => Path.Combine(Folder, "ReadyZoomAndRecord.log");

    public static void Write(string message)
    {
        try
        {
            lock (gate)
            {
                Directory.CreateDirectory(Folder);
                var fi = new FileInfo(FilePath);
                if (fi.Exists && fi.Length > 512 * 1024) File.Delete(FilePath);   // keep it small
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {message}{Environment.NewLine}");
            }
        }
        catch { }
    }

    public static void Error(string where, Exception ex) => Write($"{where}: {ex}");
}
