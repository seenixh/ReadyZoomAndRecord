using System;
using System.Runtime.InteropServices;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace ReadyZoom;

/// <summary>
/// The little bit of Direct3D 11 the recorder needs (device, textures, copies, read-back), called through COM vtables,
/// plus the bridges to the Windows Runtime capture and media types.
/// </summary>
internal sealed unsafe class D3DDevice : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct TextureDesc
    {
        public uint Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality, Usage, BindFlags, CpuAccessFlags, MiscFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Box { public uint Left, Top, Front, Right, Bottom, Back; }

    [StructLayout(LayoutKind.Sequential)]
    struct Mapped { public IntPtr Data; public uint RowPitch, DepthPitch; }

    [DllImport("d3d11.dll")]
    static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags, IntPtr levels, uint numLevels,
        uint sdkVersion, out IntPtr device, out int featureLevel, out IntPtr context);
    [DllImport("d3d11.dll")] static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);
    [DllImport("d3d11.dll")] static extern int CreateDirect3D11SurfaceFromDXGISurface(IntPtr dxgiSurface, out IntPtr graphicsSurface);
    [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int length, out IntPtr hstring);
    [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr hstring);
    [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr classId, ref Guid iid, out IntPtr factory);

    static readonly Guid IID_ID3D10Multithread = new("9B7E4E00-342C-4106-A19F-4F2704F689F0");
    static readonly Guid IID_IDXGIDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    static readonly Guid IID_IDXGISurface = new("cafcb56c-6ac3-4889-bf47-9e23bbd260ec");
    static readonly Guid IID_ID3D11Texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    static readonly Guid IID_IDirect3DDxgiInterfaceAccess = new("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");
    static readonly Guid IID_IGraphicsCaptureItemInterop = new("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
    static readonly Guid IID_IGraphicsCaptureItem = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");

    const uint FormatBgra = 87;     // DXGI_FORMAT_B8G8R8A8_UNORM

    public IntPtr Device { get; }
    public IntPtr Context { get; }
    public IDirect3DDevice WinRT { get; }
    /// <summary>The immediate context is not thread-safe: take this lock around every copy.</summary>
    public object Gate { get; } = new();

    static void* Slot(IntPtr com, int i) => (*(void***)com)[i];

    public D3DDevice()
    {
        const uint BgraSupport = 0x20;
        // Video support lets Media Foundation encode straight from our textures.
        int hr = D3D11CreateDevice(IntPtr.Zero, 1 /* hardware */, IntPtr.Zero, BgraSupport | 0x800, IntPtr.Zero, 0, 7, out var device, out _, out var context);
        if (hr < 0) hr = D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, BgraSupport, IntPtr.Zero, 0, 7, out device, out _, out context);
        if (hr < 0) hr = D3D11CreateDevice(IntPtr.Zero, 5 /* WARP */, IntPtr.Zero, BgraSupport, IntPtr.Zero, 0, 7, out device, out _, out context);
        Marshal.ThrowExceptionForHR(hr);
        Device = device;
        Context = context;

        // The media pipeline uses this device from its own threads too.
        if (Marshal.QueryInterface(Device, in IID_ID3D10Multithread, out var mt) >= 0)
        {
            ((delegate* unmanaged[Stdcall]<IntPtr, int, int>)Slot(mt, 5))(mt, 1);
            Marshal.Release(mt);
        }

        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(Device, in IID_IDXGIDevice, out var dxgi));
        try
        {
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out var inspectable));
            WinRT = MarshalInterface<IDirect3DDevice>.FromAbi(inspectable);
            Marshal.Release(inspectable);
        }
        finally { Marshal.Release(dxgi); }
    }

    IntPtr NewTexture(TextureDesc d)
    {
        IntPtr tex;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, TextureDesc*, IntPtr, IntPtr*, int>)Slot(Device, 5))(Device, &d, IntPtr.Zero, &tex);
        Marshal.ThrowExceptionForHR(hr);
        return tex;
    }

    /// <summary>A GPU texture in BGRA that can be cleared and handed to the encoder.</summary>
    public IntPtr CreateTexture(int w, int h) => NewTexture(new TextureDesc
    {
        Width = (uint)w, Height = (uint)h, MipLevels = 1, ArraySize = 1, Format = FormatBgra, SampleCount = 1,
        BindFlags = 0x8 /* shader resource */ | 0x20 /* render target */,
    });

    IntPtr CreateStaging(int w, int h) => NewTexture(new TextureDesc
    {
        Width = (uint)w, Height = (uint)h, MipLevels = 1, ArraySize = 1, Format = FormatBgra, SampleCount = 1,
        Usage = 3 /* staging */, CpuAccessFlags = 0x20000 /* read */,
    });

    public IntPtr CreateRenderTargetView(IntPtr tex)
    {
        IntPtr rtv;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, IntPtr*, int>)Slot(Device, 9))(Device, tex, IntPtr.Zero, &rtv));
        return rtv;
    }

    public void Clear(IntPtr rtv)
    {
        float* black = stackalloc float[4] { 0, 0, 0, 1 };
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, float*, void>)Slot(Context, 50))(Context, rtv, black);
    }

    /// <summary>Copies a rectangle of <paramref name="src"/> to (dx, dy) in <paramref name="dst"/>.</summary>
    public void CopyRegion(IntPtr dst, int dx, int dy, IntPtr src, int sx, int sy, int w, int h)
    {
        if (w <= 0 || h <= 0) return;
        var box = new Box { Left = (uint)sx, Top = (uint)sy, Front = 0, Right = (uint)(sx + w), Bottom = (uint)(sy + h), Back = 1 };
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, uint, uint, IntPtr, uint, Box*, void>)Slot(Context, 46))
            (Context, dst, 0, (uint)dx, (uint)dy, 0, src, 0, &box);
    }

    public void CopyAll(IntPtr dst, IntPtr src) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, void>)Slot(Context, 47))(Context, dst, src);

    /// <summary>Reads a texture back to memory as top-down BGRA rows.</summary>
    public byte[] ReadPixels(IntPtr tex, int w, int h)
    {
        IntPtr staging = CreateStaging(w, h);
        try
        {
            var px = new byte[w * h * 4];
            lock (Gate)
            {
                CopyAll(staging, tex);
                Mapped m;
                Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, int, uint, Mapped*, int>)Slot(Context, 14))(Context, staging, 0, 1, 0, &m));
                for (int y = 0; y < h; y++) Marshal.Copy(m.Data + (int)(y * m.RowPitch), px, y * w * 4, w * 4);
                ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, void>)Slot(Context, 15))(Context, staging, 0);
            }
            return px;
        }
        finally { Marshal.Release(staging); }
    }

    /// <summary>Reads a whole texture back, whatever its size.</summary>
    public byte[] ReadPixelsFull(IntPtr tex, out int w, out int h)
    {
        TextureDesc d;
        ((delegate* unmanaged[Stdcall]<IntPtr, TextureDesc*, void>)Slot(tex, 10))(tex, &d);    // ID3D11Texture2D::GetDesc
        w = (int)d.Width; h = (int)d.Height;
        return ReadPixels(tex, w, h);
    }

    /// <summary>Wraps one of our textures as a Windows Runtime surface (what the media pipeline takes).</summary>
    public static IDirect3DSurface Wrap(IntPtr tex)
    {
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(tex, in IID_IDXGISurface, out var dxgi));
        try
        {
            Marshal.ThrowExceptionForHR(CreateDirect3D11SurfaceFromDXGISurface(dxgi, out var inspectable));
            var s = MarshalInterface<IDirect3DSurface>.FromAbi(inspectable);
            Marshal.Release(inspectable);
            return s;
        }
        finally { Marshal.Release(dxgi); }
    }

    /// <summary>The Direct3D texture behind a capture frame (release it when done).</summary>
    public static IntPtr TextureOf(IDirect3DSurface surface)
    {
        IntPtr abi = MarshalInterface<IDirect3DSurface>.FromManaged(surface);
        try
        {
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(abi, in IID_IDirect3DDxgiInterfaceAccess, out var access));
            try
            {
                IntPtr tex;
                Guid iid = IID_ID3D11Texture2D;
                Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)Slot(access, 3))(access, &iid, &tex));
                return tex;
            }
            finally { Marshal.Release(access); }
        }
        finally { Marshal.Release(abi); }
    }

    public static GraphicsCaptureItem ItemForWindow(IntPtr hwnd) => CreateItem(hwnd, 3);
    public static GraphicsCaptureItem ItemForMonitor(IntPtr hmon) => CreateItem(hmon, 4);

    static GraphicsCaptureItem CreateItem(IntPtr handle, int slot)
    {
        const string cls = "Windows.Graphics.Capture.GraphicsCaptureItem";
        Marshal.ThrowExceptionForHR(WindowsCreateString(cls, cls.Length, out var hs));
        try
        {
            Guid iidInterop = IID_IGraphicsCaptureItemInterop;
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(hs, ref iidInterop, out var factory));
            try
            {
                IntPtr item;
                Guid iidItem = IID_IGraphicsCaptureItem;
                Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, Guid*, IntPtr*, int>)Slot(factory, slot))(factory, handle, &iidItem, &item));
                var result = GraphicsCaptureItem.FromAbi(item);
                Marshal.Release(item);
                return result;
            }
            finally { Marshal.Release(factory); }
        }
        finally { WindowsDeleteString(hs); }
    }

    public void Dispose()
    {
        try { (WinRT as IDisposable)?.Dispose(); } catch { }
        if (Context != IntPtr.Zero) Marshal.Release(Context);
        if (Device != IntPtr.Zero) Marshal.Release(Device);
    }
}
