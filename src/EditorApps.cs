using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using ComDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace ReadyZoom;

/// <summary>
/// The "Open in" list: picture editors found on this PC (known editors plus everything Windows offers in
/// "Open with" for PNG files) and the apps the user added in Settings.
/// </summary>
internal static class EditorApps
{
    public sealed class Entry
    {
        public required string Name { get; init; }
        public string? Exe { get; init; }
        public string Arguments { get; init; } = "\"%1\"";
        public bool Custom { get; init; }
        public bool KnownEditor { get; init; }
        internal IAssocHandler? Handler { get; init; }
        public ImageSource? Icon { get; init; }
    }

    // Well-known picture editors: (display name, App Paths name, folders to look in under Program Files).
    static readonly (string name, string exe, string[] dirs)[] Known =
    {
        ("Paint", "mspaint.exe", Array.Empty<string>()),
        ("Paint.NET", "paintdotnet.exe", new[] { "paint.net" }),
        ("GIMP", "gimp-3.exe", new[] { "GIMP 3\\bin" }),
        ("GIMP", "gimp-3.0.exe", new[] { "GIMP 3\\bin" }),
        ("GIMP", "gimp-2.10.exe", new[] { "GIMP 2\\bin" }),
        ("Adobe Photoshop", "Photoshop.exe", new[] { "Adobe" }),
        ("Krita", "krita.exe", new[] { "Krita (x64)\\bin", "Krita\\bin" }),
        ("Affinity Photo 2", "Photo.exe", new[] { "Affinity\\Photo 2" }),
        ("Inkscape", "inkscape.exe", new[] { "Inkscape\\bin" }),
        ("IrfanView", "i_view64.exe", new[] { "IrfanView" }),
        ("XnView MP", "xnviewmp.exe", new[] { "XnViewMP" }),
        ("Pinta", "Pinta.exe", new[] { "Pinta" }),
        ("Greenshot", "Greenshot.exe", new[] { "Greenshot" }),
    };

    public static List<Entry> Detect(AppSettings s)
    {
        var list = new List<Entry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(Entry e)
        {
            string key = e.Exe != null ? Path.GetFileName(e.Exe) : e.Name;
            if (!seen.Add(key) || s.HiddenEditors.Contains(e.Name, StringComparer.OrdinalIgnoreCase)) return;
            list.Add(e);
        }

        foreach (var c in s.CustomEditors.Where(c => File.Exists(c.Path)))
            Add(new Entry { Name = c.Name, Exe = c.Path, Arguments = string.IsNullOrWhiteSpace(c.Arguments) ? "\"%1\"" : c.Arguments, Custom = true, Icon = IconOf(c.Path) });

        foreach (var (name, exe, dirs) in Known)
        {
            string? path = FindExe(exe, dirs);
            if (path != null) Add(new Entry { Name = name, Exe = path, KnownEditor = true, Icon = IconOf(path) });
        }

        try
        {
            if (SHAssocEnumHandlers(".png", 1 /* ASSOC_FILTER_RECOMMENDED */, out var en) == 0 && en != null)
            {
                var one = new IAssocHandler[1];
                while (en.Next(1, one, out int got) == 0 && got == 1)
                {
                    var h = one[0];
                    if (h.GetUIName(out var ui) != 0 || string.IsNullOrWhiteSpace(ui)) continue;
                    h.GetName(out var exePath);
                    bool isFile = !string.IsNullOrEmpty(exePath) && File.Exists(exePath);
                    if (isFile && Path.GetFileName(exePath).Equals("ReadyZoomAndRecord.exe", StringComparison.OrdinalIgnoreCase)) continue;
                    Add(new Entry { Name = ui, Exe = isFile ? exePath : null, Handler = h, Icon = isFile ? IconOf(exePath) : null });
                }
            }
        }
        catch (Exception ex) { Log.Error("open-with list", ex); }
        return list;
    }

    public static Entry AddCustom(AppSettings s, string exe)
    {
        string name;
        try { name = FileVersionInfo.GetVersionInfo(exe).FileDescription is { Length: > 0 } d ? d : Path.GetFileNameWithoutExtension(exe); }
        catch { name = Path.GetFileNameWithoutExtension(exe); }
        s.CustomEditors.RemoveAll(c => c.Path.Equals(exe, StringComparison.OrdinalIgnoreCase));
        s.CustomEditors.Add(new EditorApp { Name = name, Path = exe });
        s.HiddenEditors.RemoveAll(h => h.Equals(name, StringComparison.OrdinalIgnoreCase));
        return new Entry { Name = name, Exe = exe, Custom = true, Icon = IconOf(exe) };
    }

    /// <summary>Everything found, hidden ones included (for the Settings list).</summary>
    public static List<Entry> DetectAll(AppSettings s)
    {
        var copy = new AppSettings { CustomEditors = s.CustomEditors, HiddenEditors = new() };
        return Detect(copy);
    }

    static string? FindExe(string exe, string[] dirs)
    {
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var k = root.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\App Paths\{exe}");
                if (k?.GetValue(null) is string p)
                {
                    p = Environment.ExpandEnvironmentVariables(p.Trim('"'));
                    if (File.Exists(p)) return p;
                }
            }
            catch { }
        }
        if (exe.Equals("mspaint.exe", StringComparison.OrdinalIgnoreCase))
        {
            // Windows 11 Paint is a Store app reached through its app-execution alias.
            string alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "mspaint.exe");
            if (File.Exists(alias)) return alias;
            string classic = Path.Combine(Environment.SystemDirectory, "mspaint.exe");
            return File.Exists(classic) ? classic : null;
        }
        foreach (var pf in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
        {
            foreach (var d in dirs)
            {
                try
                {
                    string dir = Path.Combine(pf, d);
                    if (!Directory.Exists(dir)) continue;
                    string direct = Path.Combine(dir, exe);
                    if (File.Exists(direct)) return direct;
                    // e.g. Adobe\Adobe Photoshop 2025\Photoshop.exe
                    var hit = Directory.EnumerateFiles(dir, exe, new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true })
                        .OrderByDescending(f => f).FirstOrDefault();
                    if (hit != null) return hit;
                }
                catch { }
            }
        }
        return null;
    }

    static ImageSource? IconOf(string exe)
    {
        try
        {
            using var ico = System.Drawing.Icon.ExtractAssociatedIcon(exe);
            if (ico == null) return null;
            var src = Imaging.CreateBitmapSourceFromHIcon(ico.Handle, System.Windows.Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        catch { return null; }
    }

    public static void Open(Entry e, string file)
    {
        if (e.Exe != null && e.Handler == null)
        {
            string args = e.Arguments.Contains("%1") ? e.Arguments.Replace("%1", file) : $"{e.Arguments} \"{file}\"".Trim();
            Process.Start(new ProcessStartInfo(e.Exe, args) { UseShellExecute = true });
            return;
        }
        if (e.Handler != null)
        {
            var iidItem = typeof(IShellItem).GUID;
            if (SHCreateItemFromParsingName(file, IntPtr.Zero, ref iidItem, out var item) == 0)
            {
                var bhid = BHID_DataObject; var iidData = IID_IDataObject;
                if (item.BindToHandler(IntPtr.Zero, ref bhid, ref iidData, out var ppv) == 0)
                {
                    var data = (ComDataObject)Marshal.GetObjectForIUnknown(ppv);
                    Marshal.Release(ppv);
                    int hr = e.Handler.Invoke(data);
                    if (hr == 0) return;
                    Log.Write($"Open with {e.Name} failed (0x{hr:X8}).");
                }
            }
        }
        if (e.Exe != null) Process.Start(new ProcessStartInfo(e.Exe, $"\"{file}\"") { UseShellExecute = true });
    }

    static readonly Guid BHID_DataObject = new("B8C0BD9F-ED24-455c-83E6-D5390C4FE8C4");
    static readonly Guid IID_IDataObject = new("0000010e-0000-0000-C000-000000000046");

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHAssocEnumHandlers(string extension, int filter, out IEnumAssocHandlers? enumHandlers);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHCreateItemFromParsingName(string path, IntPtr bindCtx, ref Guid riid, out IShellItem item);

    [ComImport, Guid("973810ae-9599-4b88-9e4d-6ee98c9552da"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IEnumAssocHandlers
    {
        [PreserveSig] int Next(int count, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] IAssocHandler[] items, out int fetched);
    }

    [ComImport, Guid("F04061AC-1659-4a3f-A954-775AA57FC083"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAssocHandler
    {
        [PreserveSig] int GetName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        [PreserveSig] int GetUIName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        [PreserveSig] int GetIconLocation([MarshalAs(UnmanagedType.LPWStr)] out string path, out int index);
        [PreserveSig] int IsRecommended();
        [PreserveSig] int MakeDefault([MarshalAs(UnmanagedType.LPWStr)] string description);
        [PreserveSig] int Invoke(ComDataObject data);
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IShellItem
    {
        [PreserveSig] int BindToHandler(IntPtr bindCtx, ref Guid bhid, ref Guid riid, out IntPtr ppv);
    }
}
