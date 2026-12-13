using System;
using System.Runtime.InteropServices;

namespace ReadyZoom;

/// <summary>
/// Writes an MP4 with Media Foundation's sink writer, sharing the recorder's Direct3D device so color conversion
/// and H.264/HEVC encoding stay on the graphics card. Video arrives as BGRA textures, audio as 16-bit stereo PCM.
/// Without a device (the recording window's effects) frames come from memory instead: <see cref="WriteFrame"/>.
/// </summary>
internal sealed unsafe class MfWriter : IDisposable
{
    [DllImport("mfplat.dll")] static extern int MFStartup(uint version, uint flags);
    [DllImport("mfplat.dll")] static extern int MFShutdown();
    [DllImport("mfplat.dll")] static extern int MFCreateAttributes(out IntPtr attributes, uint initialSize);
    [DllImport("mfplat.dll")] static extern int MFCreateMediaType(out IntPtr type);
    [DllImport("mfplat.dll")] static extern int MFCreateSample(out IntPtr sample);
    [DllImport("mfplat.dll")] static extern int MFCreateMemoryBuffer(uint maxLength, out IntPtr buffer);
    [DllImport("mfplat.dll")] static extern int MFCreateDXGIDeviceManager(out uint resetToken, out IntPtr manager);
    [DllImport("mfplat.dll")] static extern int MFCreateDXGISurfaceBuffer(ref Guid riid, IntPtr surface, uint subresource, int bottomUp, out IntPtr buffer);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] static extern int MFCreateSinkWriterFromURL(string url, IntPtr byteStream, IntPtr attributes, out IntPtr writer);

    static readonly Guid MF_MT_MAJOR_TYPE = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    static readonly Guid MF_MT_SUBTYPE = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    static readonly Guid MF_MT_AVG_BITRATE = new("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
    static readonly Guid MF_MT_INTERLACE_MODE = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
    static readonly Guid MF_MT_FRAME_SIZE = new("1652c33d-d6b2-4012-b834-72030849a37d");
    static readonly Guid MF_MT_FRAME_RATE = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
    static readonly Guid MF_MT_PIXEL_ASPECT_RATIO = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
    static readonly Guid MF_MT_DEFAULT_STRIDE = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    static readonly Guid MF_MT_MPEG2_PROFILE = new("ad76a80b-2d5c-4e0b-b375-64e520137036");
    static readonly Guid MF_MT_AUDIO_BITS_PER_SAMPLE = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
    static readonly Guid MF_MT_AUDIO_SAMPLES_PER_SECOND = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
    static readonly Guid MF_MT_AUDIO_NUM_CHANNELS = new("37e48bf5-645e-4c5b-89de-ada9e29b696a");
    static readonly Guid MF_MT_AUDIO_AVG_BYTES_PER_SECOND = new("1aab75c8-cfef-451c-ab95-ac034b8e1731");
    static readonly Guid MF_MT_AUDIO_BLOCK_ALIGNMENT = new("322de230-9eeb-43bd-ab7a-ff412251541d");
    static readonly Guid MF_MT_AAC_PAYLOAD_TYPE = new("bfbabe79-7434-4d1c-94f0-72a3b9e17188");
    static readonly Guid MF_MT_AAC_AUDIO_PROFILE_LEVEL_INDICATION = new("7632f0e6-9538-4d61-acda-ea29c8c14456");
    static readonly Guid MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS = new("a634a91c-822b-41b9-a494-4de4643612b0");
    static readonly Guid MF_SINK_WRITER_D3D_MANAGER = new("ec822da2-e1e9-4b29-a0d8-563c719f5269");
    static readonly Guid MFMediaType_Video = new("73646976-0000-0010-8000-00AA00389B71");
    static readonly Guid MFMediaType_Audio = new("73647561-0000-0010-8000-00AA00389B71");
    static readonly Guid MFVideoFormat_H264 = new("34363248-0000-0010-8000-00AA00389B71");
    static readonly Guid MFVideoFormat_HEVC = new("43564548-0000-0010-8000-00AA00389B71");
    static readonly Guid MFVideoFormat_RGB32 = new("00000016-0000-0010-8000-00AA00389B71");
    static readonly Guid MFVideoFormat_NV12 = new("3231564E-0000-0010-8000-00AA00389B71");
    static readonly Guid MF_MT_YUV_MATRIX = new("3e23d450-2c75-4d25-a00e-b91670d12327");
    static readonly Guid MF_MT_VIDEO_NOMINAL_RANGE = new("c21b8ee5-b956-4071-8daf-325edf5cab11");
    static readonly Guid MFAudioFormat_AAC = new("00001610-0000-0010-8000-00AA00389B71");
    static readonly Guid MFAudioFormat_PCM = new("00000001-0000-0010-8000-00AA00389B71");
    static Guid IID_ID3D11Texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

    IntPtr writer, manager;
    uint videoStream, audioStream;
    readonly bool hasAudio;
    readonly int width, height;
    readonly bool nv12In;          // frames from memory: converted to NV12 here, on every core (the writer's own converter uses one)
    bool started, finalized;
    public string Codec { get; private set; } = "H.264";

    static void* V(IntPtr p, int i) => (*(void***)p)[i];
    static void Check(int hr, string what) { if (hr < 0) throw new COMException($"{what} failed (0x{hr:X8}).", hr); }
    static void Release(ref IntPtr p) { if (p != IntPtr.Zero) { Marshal.Release(p); p = IntPtr.Zero; } }

    static void SetGuid(IntPtr a, Guid key, Guid value) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, Guid*, int>)V(a, 24))(a, &key, &value), "SetGUID");
    static void SetU32(IntPtr a, Guid key, uint value) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint, int>)V(a, 21))(a, &key, value), "SetUINT32");
    static void SetU64(IntPtr a, Guid key, ulong value) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, ulong, int>)V(a, 22))(a, &key, value), "SetUINT64");
    static void SetUnknown(IntPtr a, Guid key, IntPtr value) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr, int>)V(a, 27))(a, &key, value), "SetUnknown");
    static ulong Pair(int hi, int lo) => ((ulong)(uint)hi << 32) | (uint)lo;

    public MfWriter(string path, IntPtr d3dDevice, int width, int height, int fps, uint bitrate, bool audio)
    {
        this.width = width; this.height = height; hasAudio = audio;
        nv12In = d3dDevice == IntPtr.Zero && width % 2 == 0 && height % 2 == 0;
        Check(MFStartup(0x00020070, 0), "MFStartup");
        started = true;
        try
        {
            if (d3dDevice != IntPtr.Zero)
            {
                Check(MFCreateDXGIDeviceManager(out uint token, out manager), "MFCreateDXGIDeviceManager");
                Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, int>)V(manager, 7))(manager, d3dDevice, token), "ResetDevice");
            }

            bool hevc = width > 4096 || height > 2304;     // beyond H.264's usual hardware limit
            Exception? last = null;
            foreach (bool useHevc in hevc ? new[] { true } : new[] { false, true })
            {
                try
                {
                    Open(path, fps, bitrate, useHevc);
                    Codec = useHevc ? "HEVC" : "H.264";
                    last = null;
                    break;
                }
                catch (Exception ex) { last = ex; Release(ref writer); Log.Write($"Encoder setup ({(useHevc ? "HEVC" : "H.264")}) failed: {ex.Message}"); }
            }
            if (last != null) throw last;
        }
        catch { Dispose(); throw; }
    }

    void Open(string path, int fps, uint bitrate, bool hevc)
    {
        IntPtr attrs = IntPtr.Zero, outType = IntPtr.Zero, inType = IntPtr.Zero;
        try
        {
            Check(MFCreateAttributes(out attrs, 2), "MFCreateAttributes");
            SetU32(attrs, MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS, 1);
            if (manager != IntPtr.Zero) SetUnknown(attrs, MF_SINK_WRITER_D3D_MANAGER, manager);
            Check(MFCreateSinkWriterFromURL(path, IntPtr.Zero, attrs, out writer), "MFCreateSinkWriterFromURL");

            Check(MFCreateMediaType(out outType), "MFCreateMediaType");
            SetGuid(outType, MF_MT_MAJOR_TYPE, MFMediaType_Video);
            SetGuid(outType, MF_MT_SUBTYPE, hevc ? MFVideoFormat_HEVC : MFVideoFormat_H264);
            SetU32(outType, MF_MT_AVG_BITRATE, bitrate);
            SetU32(outType, MF_MT_INTERLACE_MODE, 2);                       // progressive
            SetU64(outType, MF_MT_FRAME_SIZE, Pair(width, height));
            SetU64(outType, MF_MT_FRAME_RATE, Pair(fps, 1));
            SetU64(outType, MF_MT_PIXEL_ASPECT_RATIO, Pair(1, 1));
            if (!hevc) SetU32(outType, MF_MT_MPEG2_PROFILE, 100);           // H.264 High profile
            if (nv12In) { SetU32(outType, MF_MT_YUV_MATRIX, 1); SetU32(outType, MF_MT_VIDEO_NOMINAL_RANGE, 2); }   // BT.709, 16–235
            uint vs;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint*, int>)V(writer, 3))(writer, outType, &vs), "AddStream (video)");
            videoStream = vs;

            Check(MFCreateMediaType(out inType), "MFCreateMediaType");
            SetGuid(inType, MF_MT_MAJOR_TYPE, MFMediaType_Video);
            SetGuid(inType, MF_MT_SUBTYPE, nv12In ? MFVideoFormat_NV12 : MFVideoFormat_RGB32);
            SetU32(inType, MF_MT_INTERLACE_MODE, 2);
            SetU64(inType, MF_MT_FRAME_SIZE, Pair(width, height));
            SetU64(inType, MF_MT_FRAME_RATE, Pair(fps, 1));
            SetU64(inType, MF_MT_PIXEL_ASPECT_RATIO, Pair(1, 1));
            SetU32(inType, MF_MT_DEFAULT_STRIDE, (uint)(nv12In ? width : width * 4));
            if (nv12In) { SetU32(inType, MF_MT_YUV_MATRIX, 1); SetU32(inType, MF_MT_VIDEO_NOMINAL_RANGE, 2); }
            Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, int>)V(writer, 4))(writer, videoStream, inType, IntPtr.Zero), "SetInputMediaType (video)");
            Release(ref outType); Release(ref inType);

            if (hasAudio)
            {
                Check(MFCreateMediaType(out outType), "MFCreateMediaType");
                SetGuid(outType, MF_MT_MAJOR_TYPE, MFMediaType_Audio);
                SetGuid(outType, MF_MT_SUBTYPE, MFAudioFormat_AAC);
                SetU32(outType, MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
                SetU32(outType, MF_MT_AUDIO_SAMPLES_PER_SECOND, AudioCapture.Rate);
                SetU32(outType, MF_MT_AUDIO_NUM_CHANNELS, 2);
                SetU32(outType, MF_MT_AUDIO_AVG_BYTES_PER_SECOND, 24000);    // 192 kbps
                SetU32(outType, MF_MT_AAC_PAYLOAD_TYPE, 0);
                SetU32(outType, MF_MT_AAC_AUDIO_PROFILE_LEVEL_INDICATION, 0x29);
                uint aus;
                Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint*, int>)V(writer, 3))(writer, outType, &aus), "AddStream (audio)");
                audioStream = aus;

                Check(MFCreateMediaType(out inType), "MFCreateMediaType");
                SetGuid(inType, MF_MT_MAJOR_TYPE, MFMediaType_Audio);
                SetGuid(inType, MF_MT_SUBTYPE, MFAudioFormat_PCM);
                SetU32(inType, MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
                SetU32(inType, MF_MT_AUDIO_SAMPLES_PER_SECOND, AudioCapture.Rate);
                SetU32(inType, MF_MT_AUDIO_NUM_CHANNELS, 2);
                SetU32(inType, MF_MT_AUDIO_BLOCK_ALIGNMENT, 4);
                SetU32(inType, MF_MT_AUDIO_AVG_BYTES_PER_SECOND, AudioCapture.Rate * 4);
                Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, int>)V(writer, 4))(writer, audioStream, inType, IntPtr.Zero), "SetInputMediaType (audio)");
            }
            Check(((delegate* unmanaged[Stdcall]<IntPtr, int>)V(writer, 5))(writer), "BeginWriting");
        }
        finally { Release(ref attrs); Release(ref outType); Release(ref inType); }
    }

    /// <summary>Queues one video frame. The writer keeps its own reference to the texture until it is encoded.</summary>
    public void WriteVideo(IntPtr texture, long time100ns, long duration100ns)
    {
        IntPtr buffer = IntPtr.Zero, sample = IntPtr.Zero;
        try
        {
            Check(MFCreateDXGISurfaceBuffer(ref IID_ID3D11Texture2D, texture, 0, 0, out buffer), "MFCreateDXGISurfaceBuffer");
            Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)V(buffer, 6))(buffer, (uint)(width * height * 4)), "SetCurrentLength");
            WriteBuffer(videoStream, buffer, time100ns, duration100ns, ref sample);
        }
        finally { Release(ref sample); Release(ref buffer); }
    }

    /// <summary>Queues one video frame from memory: width × height pixels, 0x00RRGGBB, top row first (copied right away).</summary>
    public void WriteFrame(uint[] pixels, long time100ns, long duration100ns)
    {
        IntPtr buffer = IntPtr.Zero, sample = IntPtr.Zero;
        try
        {
            uint len = (uint)(nv12In ? width * height * 3 / 2 : width * height * 4);
            Check(MFCreateMemoryBuffer(len, out buffer), "MFCreateMemoryBuffer");
            byte* data; uint max, cur;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, byte**, uint*, uint*, int>)V(buffer, 3))(buffer, &data, &max, &cur), "Lock");
            fixed (uint* p = pixels)
            {
                if (nv12In) ToNv12(p, data);
                else System.Buffer.MemoryCopy(p, data, len, len);
            }
            ((delegate* unmanaged[Stdcall]<IntPtr, int>)V(buffer, 4))(buffer);
            Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)V(buffer, 6))(buffer, len), "SetCurrentLength");
            WriteBuffer(videoStream, buffer, time100ns, duration100ns, ref sample);
        }
        finally { Release(ref sample); Release(ref buffer); }
    }

    /// <summary>0x00RRGGBB pixels to NV12 (BT.709, 16–235): a luma plane, then the color at half size, a row pair at a time.</summary>
    void ToNv12(uint* src, byte* dst)
    {
        int w = width, h = height;
        IntPtr sI = (IntPtr)src, dI = (IntPtr)dst;
        System.Threading.Tasks.Parallel.For(0, h / 2, j =>
        {
            uint* s0 = (uint*)sI + (long)(2 * j) * w, s1 = s0 + w;
            byte* y0 = (byte*)dI + (long)(2 * j) * w, y1 = y0 + w;
            byte* uv = (byte*)dI + (long)w * h + (long)j * w;
            for (int x = 0; x < w; x += 2)
            {
                uint a = s0[x], b = s0[x + 1], c = s1[x], d = s1[x + 1];
                y0[x] = Luma(a); y0[x + 1] = Luma(b); y1[x] = Luma(c); y1[x + 1] = Luma(d);
                int r = (int)((a >> 16 & 255) + (b >> 16 & 255) + (c >> 16 & 255) + (d >> 16 & 255));
                int g = (int)((a >> 8 & 255) + (b >> 8 & 255) + (c >> 8 & 255) + (d >> 8 & 255));
                int bl = (int)((a & 255) + (b & 255) + (c & 255) + (d & 255));
                // ×1024 fixed point, on the sum of four pixels (hence the extra >> 2)
                uv[x] = (byte)Math.Clamp(128 + ((-103 * r - 347 * g + 450 * bl + 2048) >> 12), 16, 240);
                uv[x + 1] = (byte)Math.Clamp(128 + ((450 * r - 409 * g - 41 * bl + 2048) >> 12), 16, 240);
            }
        });
    }

    static byte Luma(uint p) => (byte)(16 + ((187 * (int)(p >> 16 & 255) + 629 * (int)(p >> 8 & 255) + 63 * (int)(p & 255) + 512) >> 10));

    public void WriteAudio(byte[] pcm, long time100ns, long duration100ns)
    {
        IntPtr buffer = IntPtr.Zero, sample = IntPtr.Zero;
        try
        {
            Check(MFCreateMemoryBuffer((uint)pcm.Length, out buffer), "MFCreateMemoryBuffer");
            byte* data; uint max, cur;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, byte**, uint*, uint*, int>)V(buffer, 3))(buffer, &data, &max, &cur), "Lock");
            Marshal.Copy(pcm, 0, (IntPtr)data, pcm.Length);
            ((delegate* unmanaged[Stdcall]<IntPtr, int>)V(buffer, 4))(buffer);
            Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)V(buffer, 6))(buffer, (uint)pcm.Length), "SetCurrentLength");
            WriteBuffer(audioStream, buffer, time100ns, duration100ns, ref sample);
        }
        finally { Release(ref sample); Release(ref buffer); }
    }

    void WriteBuffer(uint stream, IntPtr buffer, long time, long duration, ref IntPtr sample)
    {
        Check(MFCreateSample(out sample), "MFCreateSample");
        Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)V(sample, 42))(sample, buffer), "AddBuffer");
        Check(((delegate* unmanaged[Stdcall]<IntPtr, long, int>)V(sample, 36))(sample, time), "SetSampleTime");
        Check(((delegate* unmanaged[Stdcall]<IntPtr, long, int>)V(sample, 38))(sample, duration), "SetSampleDuration");
        Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, int>)V(writer, 6))(writer, stream, sample), "WriteSample");
    }

    /// <summary>Finishes the file (writes the MP4 index). Call once, after the last sample.</summary>
    public void Finish()
    {
        if (finalized || writer == IntPtr.Zero) return;
        finalized = true;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, int>)V(writer, 11))(writer), "Finalize");
    }

    public void Dispose()
    {
        Release(ref writer);
        Release(ref manager);
        if (started) { MFShutdown(); started = false; }
    }
}
