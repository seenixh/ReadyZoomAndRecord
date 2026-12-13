using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace ReadyZoom;

/// <summary>
/// Decodes a video file frame by frame with Media Foundation's source reader. Frames come out in the decoder's own
/// NV12 format and are only turned into RGB when asked for, so skipping frames (a 12 fps GIF from a 60 fps recording)
/// costs almost nothing. Used to make GIFs without any extra software.
/// </summary>
internal sealed unsafe class MfReader : IDisposable
{
    [DllImport("mfplat.dll")] static extern int MFStartup(uint version, uint flags);
    [DllImport("mfplat.dll")] static extern int MFShutdown();
    [DllImport("mfplat.dll")] static extern int MFCreateAttributes(out IntPtr attributes, uint initialSize);
    [DllImport("mfplat.dll")] static extern int MFCreateMediaType(out IntPtr type);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] static extern int MFCreateSourceReaderFromURL(string url, IntPtr attributes, out IntPtr reader);

    [StructLayout(LayoutKind.Sequential, Size = 24)]
    struct PropVariant { public ushort vt; ushort r1, r2, r3; public long value; }

    static readonly Guid MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING = new("fb394f3d-ccf1-42ee-bbb3-f9b845d5681d");
    static readonly Guid MF_MT_MAJOR_TYPE = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    static readonly Guid MF_MT_SUBTYPE = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    static readonly Guid MF_MT_FRAME_SIZE = new("1652c33d-d6b2-4012-b834-72030849a37d");
    static readonly Guid MF_MT_DEFAULT_STRIDE = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    static readonly Guid MF_MT_MINIMUM_DISPLAY_APERTURE = new("d7388766-18fe-48c6-a177-ee894867c8c4");
    static readonly Guid MF_MT_YUV_MATRIX = new("3e23d450-2c75-4d25-a00e-b91670d12327");
    static readonly Guid MF_MT_VIDEO_NOMINAL_RANGE = new("c21b8ee5-b956-4071-8daf-325edf5cab11");
    static readonly Guid MF_PD_DURATION = new("6c990d33-bb8e-477a-8598-0d5d96fcd88a");
    static readonly Guid MFMediaType_Video = new("73646976-0000-0010-8000-00AA00389B71");
    static readonly Guid MFVideoFormat_NV12 = new("3231564E-0000-0010-8000-00AA00389B71");
    static readonly Guid MFVideoFormat_RGB32 = new("00000016-0000-0010-8000-00AA00389B71");
    static readonly Guid IID_IMF2DBuffer = new("7DC9D5F9-9ED9-44ec-9BBF-0600BB589FBB");
    const uint FirstVideo = 0xFFFFFFFC, AllStreams = 0xFFFFFFFE, MediaSource = 0xFFFFFFFF;

    IntPtr reader, sample;
    bool started, nv12, bt709 = true, fullRange;
    int stride, bufW, bufH, offX, offY;
    public int Width { get; }
    public int Height { get; }
    public TimeSpan Duration { get; }

    static void* V(IntPtr p, int i) => (*(void***)p)[i];
    static void Check(int hr, string what) { if (hr < 0) throw new COMException($"{what} failed (0x{hr:X8}).", hr); }

    static void SetGuid(IntPtr a, Guid key, Guid value) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, Guid*, int>)V(a, 24))(a, &key, &value), "SetGUID");
    static bool TryU32(IntPtr a, Guid key, out uint v) { uint x; bool ok = ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint*, int>)V(a, 7))(a, &key, &x) >= 0; v = x; return ok; }

    public MfReader(string path)
    {
        Check(MFStartup(0x00020070, 0), "MFStartup");
        started = true;
        IntPtr attrs = IntPtr.Zero, cur = IntPtr.Zero;
        try
        {
            Check(MFCreateAttributes(out attrs, 1), "MFCreateAttributes");
            Guid k = MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint, int>)V(attrs, 21))(attrs, &k, 1), "SetUINT32");
            Check(MFCreateSourceReaderFromURL(path, attrs, out reader), "Open video");
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, int, int>)V(reader, 4))(reader, AllStreams, 0);
            Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, int, int>)V(reader, 4))(reader, FirstVideo, 1), "SetStreamSelection");

            // NV12 is what H.264 decoders produce: no conversion pass. RGB32 if a decoder can't give it.
            nv12 = TrySetOutput(MFVideoFormat_NV12);
            if (!nv12 && !TrySetOutput(MFVideoFormat_RGB32)) throw new InvalidOperationException("This video can't be decoded on this PC.");

            Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)V(reader, 6))(reader, FirstVideo, &cur), "GetCurrentMediaType");
            ulong size;
            Guid fk = MF_MT_FRAME_SIZE;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, ulong*, int>)V(cur, 8))(cur, &fk, &size), "Frame size");
            bufW = (int)(size >> 32); bufH = (int)(size & 0xFFFFFFFF);
            stride = TryU32(cur, MF_MT_DEFAULT_STRIDE, out uint s) ? (int)s : bufW * (nv12 ? 1 : 4);
            // Decoders pad the picture to whole 16-pixel blocks (1080 → 1088); the display aperture says what is real.
            int w = bufW, h = bufH;
            byte* area = stackalloc byte[16];
            uint got;
            Guid ak = MF_MT_MINIMUM_DISPLAY_APERTURE;
            if (((delegate* unmanaged[Stdcall]<IntPtr, Guid*, byte*, uint, uint*, int>)V(cur, 15))(cur, &ak, area, 16, &got) >= 0 && got >= 16)
            {
                offX = *(short*)(area + 2); offY = *(short*)(area + 6);
                int aw = *(int*)(area + 8), ah = *(int*)(area + 12);
                if (aw > 0 && ah > 0 && offX + aw <= bufW && offY + ah <= bufH) { w = aw; h = ah; }
                else { offX = offY = 0; }
            }
            Width = w & ~1; Height = h & ~1;
            // Color matrix: what the stream says, otherwise BT.709 for HD and BT.601 for SD. Video range unless stated.
            bt709 = TryU32(cur, MF_MT_YUV_MATRIX, out uint m) && m is 1 or 2 ? m == 1 : Height >= 720;
            fullRange = TryU32(cur, MF_MT_VIDEO_NOMINAL_RANGE, out uint r) && r == 1;

            PropVariant pv;
            Guid dk = MF_PD_DURATION;
            if (((delegate* unmanaged[Stdcall]<IntPtr, uint, Guid*, PropVariant*, int>)V(reader, 12))(reader, MediaSource, &dk, &pv) >= 0)
                Duration = TimeSpan.FromTicks(pv.value);
        }
        catch { Dispose(); throw; }
        finally
        {
            if (attrs != IntPtr.Zero) Marshal.Release(attrs);
            if (cur != IntPtr.Zero) Marshal.Release(cur);
        }
    }

    bool TrySetOutput(Guid subtype)
    {
        Check(MFCreateMediaType(out var type), "MFCreateMediaType");
        try
        {
            SetGuid(type, MF_MT_MAJOR_TYPE, MFMediaType_Video);
            SetGuid(type, MF_MT_SUBTYPE, subtype);
            return ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint*, IntPtr, int>)V(reader, 7))(reader, FirstVideo, null, type) >= 0;
        }
        finally { Marshal.Release(type); }
    }

    public void Seek(TimeSpan t)
    {
        var pv = new PropVariant { vt = 20 /* VT_I8 */, value = Math.Max(0, t.Ticks) };
        Guid none = Guid.Empty;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, PropVariant*, int>)V(reader, 8))(reader, &none, &pv), "Seek");
    }

    /// <summary>Moves to the next frame. False at the end. Call <see cref="Frame"/> to get its pixels.</summary>
    public bool Next(out TimeSpan time)
    {
        time = TimeSpan.Zero;
        if (sample != IntPtr.Zero) { Marshal.Release(sample); sample = IntPtr.Zero; }
        while (true)
        {
            uint actual, flags;
            long ts;
            IntPtr s;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, uint*, uint*, long*, IntPtr*, int>)V(reader, 9))
                (reader, FirstVideo, 0, &actual, &flags, &ts, &s), "ReadSample");
            if ((flags & 0x2) != 0)            // end of stream
            {
                if (s != IntPtr.Zero) Marshal.Release(s);
                return false;
            }
            if (s == IntPtr.Zero) continue;
            sample = s;
            time = TimeSpan.FromTicks(ts);
            return true;
        }
    }

    /// <summary>The current frame as Width × Height pixels, 0x00RRGGBB, top row first.</summary>
    public void Frame(uint[] dest)
    {
        if (sample == IntPtr.Zero) throw new InvalidOperationException("No frame.");
        IntPtr buffer;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)V(sample, 40))(sample, 0, &buffer), "GetBufferByIndex");
        try
        {
            byte* scan0;
            int pitch;
            bool twoD = Marshal.QueryInterface(buffer, in IID_IMF2DBuffer, out var b2) >= 0;
            try
            {
                if (twoD) Check(((delegate* unmanaged[Stdcall]<IntPtr, byte**, int*, int>)V(b2, 3))(b2, &scan0, &pitch), "Lock2D");
                else
                {
                    byte* data; uint max, len;
                    Check(((delegate* unmanaged[Stdcall]<IntPtr, byte**, uint*, uint*, int>)V(buffer, 3))(buffer, &data, &max, &len), "Lock");
                    pitch = stride;
                    scan0 = !nv12 && pitch < 0 ? data + (long)(bufH - 1) * -pitch : data;     // bottom-up RGB rows
                }
                try
                {
                    if (nv12) FromNv12(scan0, pitch, PlaneRows(buffer, pitch), dest);
                    else
                        fixed (uint* d = dest)
                            for (int y = 0; y < Height; y++)
                            {
                                uint* src = (uint*)(scan0 + (long)(y + offY) * pitch) + offX;
                                uint* row = d + (long)y * Width;
                                for (int x = 0; x < Width; x++) row[x] = src[x] & 0xFFFFFF;
                            }
                }
                finally
                {
                    if (twoD) ((delegate* unmanaged[Stdcall]<IntPtr, int>)V(b2, 4))(b2);
                    else ((delegate* unmanaged[Stdcall]<IntPtr, int>)V(buffer, 4))(buffer);
                }
            }
            finally { if (twoD) Marshal.Release(b2); }
        }
        finally { Marshal.Release(buffer); }
    }

    /// <summary>
    /// How many rows the NV12 brightness plane has in this buffer: the frame height, or more when the decoder pads it to
    /// whole 16-pixel blocks without saying so (800 × 1000 comes as 1008 rows). The color plane starts after them.
    /// </summary>
    int PlaneRows(IntPtr buffer, int pitch)
    {
        uint len;
        if (pitch <= 0 || ((delegate* unmanaged[Stdcall]<IntPtr, uint*, int>)V(buffer, 5))(buffer, &len) < 0) return bufH;      // GetCurrentLength
        long rows = (long)len * 2 / 3 / pitch;
        return rows > bufH && rows <= bufH + 64 ? (int)rows : bufH;
    }

    void FromNv12(byte* y0, int pitch, int planeRows, uint[] dest)
    {
        // Fixed-point YCbCr → RGB (×1024), for the stream's matrix and range.
        int ky = fullRange ? 1024 : 1192, yOff = fullRange ? 0 : 16;
        int crR, cbG, crG, cbB;
        if (bt709) { crR = fullRange ? 1613 : 1836; cbG = fullRange ? 192 : 218; crG = fullRange ? 479 : 546; cbB = fullRange ? 1900 : 2163; }
        else { crR = fullRange ? 1436 : 1634; cbG = fullRange ? 352 : 401; crG = fullRange ? 731 : 832; cbB = fullRange ? 1815 : 2066; }
        byte* uv0 = y0 + (long)pitch * planeRows;
        int w = Width, h = Height, ox = offX, oy = offY;
        fixed (uint* dp = dest)
        {
            IntPtr dI = (IntPtr)dp, yI = (IntPtr)y0, uvI = (IntPtr)uv0;
            Parallel.For(0, h, y =>
            {
                byte* yr = (byte*)yI + (long)(y + oy) * pitch + ox;
                byte* uvr = (byte*)uvI + (long)((y + oy) >> 1) * pitch + (ox & ~1);
                uint* row = (uint*)dI + (long)y * w;
                for (int x = 0; x < w; x++)
                {
                    int Y = (yr[x] - yOff) * ky;
                    int cb = uvr[x & ~1] - 128, cr = uvr[(x & ~1) + 1] - 128;
                    int r = (Y + crR * cr + 512) >> 10, g = (Y - cbG * cb - crG * cr + 512) >> 10, b = (Y + cbB * cb + 512) >> 10;
                    r = r < 0 ? 0 : r > 255 ? 255 : r; g = g < 0 ? 0 : g > 255 ? 255 : g; b = b < 0 ? 0 : b > 255 ? 255 : b;
                    row[x] = (uint)(r << 16 | g << 8 | b);
                }
            });
        }
    }

    public void Dispose()
    {
        if (sample != IntPtr.Zero) { Marshal.Release(sample); sample = IntPtr.Zero; }
        if (reader != IntPtr.Zero) { Marshal.Release(reader); reader = IntPtr.Zero; }
        if (started) { MFShutdown(); started = false; }
    }
}
