using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ReadyZoom;

/// <summary>Graphics cards (through DXGI) and the per-app Windows GPU preference.</summary>
internal static unsafe class GpuInfo
{
    public sealed record Adapter(string Name, ulong VideoMemory, bool Software);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DXGI_ADAPTER_DESC1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint VendorId, DeviceId, SubSysId, Revision;
        public nuint DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
        public uint LuidLow; public int LuidHigh;
        public uint Flags;
    }

    [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr factory);

    static Guid IID_IDXGIFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");
    static Guid IID_IDXGIFactory6 = new("c1b6694f-ff09-44a9-b03c-77900a0a1d17");
    static Guid IID_IDXGIAdapter1 = new("29038f61-3839-4626-91fd-086879011a05");

    // vtable slots: IUnknown 0-2, IDXGIObject 3-6, IDXGIFactory 7-11, IDXGIFactory1 12-13 (EnumAdapters1 = 12),
    // IDXGIFactory2 14-24, 3: 25, 4: 26-27, 5: 28, IDXGIFactory6 EnumAdapterByGpuPreference = 29. IDXGIAdapter1 GetDesc1 = 10.
    static void* Slot(IntPtr com, int i) => (*(void***)com)[i];

    static Adapter? Describe(IntPtr adapter)
    {
        var getDesc1 = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Slot(adapter, 10);
        var mem = Marshal.AllocHGlobal(Marshal.SizeOf<DXGI_ADAPTER_DESC1>());
        try
        {
            if (getDesc1(adapter, mem) < 0) return null;
            var d = Marshal.PtrToStructure<DXGI_ADAPTER_DESC1>(mem);
            return new Adapter(d.Description.Trim(), d.DedicatedVideoMemory, (d.Flags & 2) != 0);
        }
        finally { Marshal.FreeHGlobal(mem); }
    }

    public static List<Adapter> Adapters()
    {
        var list = new List<Adapter>();
        try
        {
            if (CreateDXGIFactory1(ref IID_IDXGIFactory1, out var factory) < 0) return list;
            try
            {
                var enumAdapters1 = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Slot(factory, 12);
                for (uint i = 0; i < 16; i++)
                {
                    IntPtr a;
                    if (enumAdapters1(factory, i, &a) < 0) break;
                    try { var d = Describe(a); if (d != null && !d.Software) list.Add(d); }
                    finally { Marshal.Release(a); }
                }
            }
            finally { Marshal.Release(factory); }
        }
        catch (Exception ex) { Log.Error("gpu list", ex); }
        return list;
    }

    /// <summary>The card Windows hands out for a preference (0 auto, 1 power saving, 2 high performance).</summary>
    public static string? AdapterFor(GpuChoice choice)
    {
        try
        {
            if (CreateDXGIFactory1(ref IID_IDXGIFactory1, out var f1) < 0) return null;
            try
            {
                if (Marshal.QueryInterface(f1, in IID_IDXGIFactory6, out var f6) < 0) return null;
                try
                {
                    var byPref = (delegate* unmanaged[Stdcall]<IntPtr, uint, int, Guid*, IntPtr*, int>)Slot(f6, 29);
                    IntPtr a; Guid iid = IID_IDXGIAdapter1;
                    int pref = choice switch { GpuChoice.PowerSaving => 1, GpuChoice.HighPerformance => 2, _ => 0 };
                    if (byPref(f6, 0, pref, &iid, &a) < 0) return null;
                    try { return Describe(a)?.Name; } finally { Marshal.Release(a); }
                }
                finally { Marshal.Release(f6); }
            }
            finally { Marshal.Release(f1); }
        }
        catch (Exception ex) { Log.Error("gpu pref", ex); return null; }
    }

    const string PrefKey = @"Software\Microsoft\DirectX\UserGpuPreferences";

    /// <summary>Writes the same per-app setting as Windows Settings › Display › Graphics.</summary>
    public static void ApplyPreference(GpuChoice choice)
    {
        try
        {
            string exe = Environment.ProcessPath ?? "";
            if (exe.Length == 0) return;
            using var key = Registry.CurrentUser.CreateSubKey(PrefKey);
            var parts = ((key.GetValue(exe) as string) ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
                .Where(p => !p.StartsWith("GpuPreference=", StringComparison.OrdinalIgnoreCase)).ToList();
            if (choice != GpuChoice.Auto) parts.Insert(0, $"GpuPreference={(choice == GpuChoice.PowerSaving ? 1 : 2)}");
            if (parts.Count == 0) { if (key.GetValue(exe) != null) key.DeleteValue(exe, false); }
            else key.SetValue(exe, string.Join(";", parts) + ";");
        }
        catch (Exception ex) { Log.Error("gpu pref write", ex); }
    }

    /// <summary>WPF's rendering tier: 2 = full hardware acceleration, 1 = partial, 0 = software.</summary>
    public static int WpfTier => System.Windows.Media.RenderCapability.Tier >> 16;
}

/// <summary>Start with Windows through the per-user Run key (no elevation, no scheduled tasks).</summary>
internal static class AutoStart
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    const string Name = "Ready Zoom and Record";

    static string Command => $"\"{Environment.ProcessPath}\" --tray";

    public static void Apply(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled)
            {
                if (!string.Equals(key.GetValue(Name) as string, Command, StringComparison.OrdinalIgnoreCase))
                    key.SetValue(Name, Command);
            }
            else if (key.GetValue(Name) != null) key.DeleteValue(Name, false);
        }
        catch (Exception ex) { Log.Error("startup", ex); }
    }

    /// <summary>True when the user switched Ready Zoom and Record off in Task Manager › Startup apps.</summary>
    public static bool DisabledByWindows
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(ApprovedKey);
                return key?.GetValue(Name) is byte[] b && b.Length > 0 && (b[0] & 1) == 1;
            }
            catch { return false; }
        }
    }
}
