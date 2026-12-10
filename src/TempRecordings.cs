using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace ReadyZoom;

/// <summary>
/// The temporary recordings in %TEMP%\Ready Zoom and Record: removed once they are saved or thrown away, and at the
/// next start when that wasn't possible (still open in another app, or the app was closing).
/// </summary>
internal static class TempRecordings
{
    public static string Folder => Path.Combine(Path.GetTempPath(), "Ready Zoom and Record");
    static string ListPath => Path.Combine(Folder, "remove-later.txt");
    static readonly object Gate = new();

    /// <summary>Removes temporary videos that are no longer needed, in the background.</summary>
    public static void Remove(params string[] files)
    {
        files = files.Where(IsOurs).ToArray();
        if (files.Length == 0) return;
        RemoveLater(files);         // listed first, in case they can't go now or the app exits before they do
        _ = Task.Run(async () =>
        {
            for (int i = 0; i < 20; i++)
            {
                if (files.All(TryDelete)) return;
                // The player lets go of the file a moment after closing. When the video was trimmed or re-encoded
                // while the player had it open, Windows' transcoder keeps its own hold until .NET collects it, which
                // on an idle app can take many minutes: collect now instead.
                if (i == 2)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                }
                await Task.Delay(500);
            }
            Log.Write($"Could not remove the temporary recording {string.Join(", ", files.Where(File.Exists))} yet; it goes the next time the app starts.");
        });
    }

    /// <summary>At start: removes the ones that couldn't be removed before, and unsaved ones older than three days.</summary>
    public static void CleanUp()
    {
        lock (Gate)
        {
            try
            {
                if (File.Exists(ListPath))
                {
                    var left = File.ReadAllLines(ListPath).Where(IsOurs).Distinct(StringComparer.OrdinalIgnoreCase)
                                   .Where(f => !TryDelete(f)).ToList();
                    if (left.Count == 0) File.Delete(ListPath);
                    else File.WriteAllLines(ListPath, left);
                }
            }
            catch (Exception ex) { Log.Error("temporary recordings", ex); }
        }
        try
        {
            if (Directory.Exists(Folder))
                foreach (var f in Directory.EnumerateFiles(Folder, "Recording *.mp4"))
                    if (File.GetLastWriteTime(f) < DateTime.Now.AddDays(-3)) TryDelete(f);
        }
        catch { }
    }

    static void RemoveLater(string[] files)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                File.AppendAllLines(ListPath, files);
            }
            catch (Exception ex) { Log.Error("temporary recordings", ex); }
        }
    }

    static bool TryDelete(string file)
    {
        try
        {
            if (File.Exists(file)) File.Delete(file);
            return true;
        }
        catch { return false; }
    }

    /// <summary>Only videos directly in the app's temporary folder are ever removed.</summary>
    static bool IsOurs(string file)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(file)) return false;
            string full = Path.GetFullPath(file);
            return full.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(Path.GetDirectoryName(full), Path.GetFullPath(Folder), StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }
}
