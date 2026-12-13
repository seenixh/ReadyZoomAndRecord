using System;
using System.Runtime.InteropServices;

namespace ReadyZoom;

/// <summary>
/// Reads a video file's sound with Media Foundation's source reader, decoded to 16-bit stereo PCM at the recorder's
/// rate (what <see cref="MfWriter"/> takes). Used to keep the sound when a recording is made again with effects.
/// </summary>
internal sealed unsafe class MfAudioReader : IDisposable
{
    [DllImport("mfplat.dll")] static extern int MFStartup(uint version, uint flags);
    [DllImport("mfplat.dll")] static extern int MFShutdown();
    [DllImport("mfplat.dll")] static extern int MFCreateMediaType(out IntPtr type);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] static extern int MFCreateSourceReaderFromURL(string url, IntPtr attributes, out IntPtr reader);

    [StructLayout(LayoutKind.Sequential, Size = 24)]
    struct PropVariant { public ushort vt; ushort r1, r2, r3; public long value; }

    static readonly Guid MF_MT_MAJOR_TYPE = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    static readonly Guid MF_MT_SUBTYPE = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    static readonly Guid MF_MT_AUDIO_BITS_PER_SAMPLE = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
    static readonly Guid MF_MT_AUDIO_SAMPLES_PER_SECOND = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
    static readonly Guid MF_MT_AUDIO_NUM_CHANNELS = new("37e48bf5-645e-4c5b-89de-ada9e29b696a");
    static readonly Guid MF_MT_AUDIO_AVG_BYTES_PER_SECOND = new("1aab75c8-cfef-451c-ab95-ac034b8e1731");
    static readonly Guid MF_MT_AUDIO_BLOCK_ALIGNMENT = new("322de230-9eeb-43bd-ab7a-ff412251541d");
    static readonly Guid MFMediaType_Audio = new("73647561-0000-0010-8000-00AA00389B71");
    static readonly Guid MFAudioFormat_PCM = new("00000001-0000-0010-8000-00AA00389B71");
    const uint FirstAudio = 0xFFFFFFFD, AllStreams = 0xFFFFFFFE;

    IntPtr reader;
    bool started;

    /// <summary>The file has sound (otherwise <see cref="Next"/> gives nothing).</summary>
    public bool HasAudio { get; }

    static void* V(IntPtr p, int i) => (*(void***)p)[i];
    static void Check(int hr, string what) { if (hr < 0) throw new COMException($"{what} failed (0x{hr:X8}).", hr); }
    static void SetGuid(IntPtr a, Guid key, Guid value) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, Guid*, int>)V(a, 24))(a, &key, &value), "SetGUID");
    static void SetU32(IntPtr a, Guid key, uint value) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint, int>)V(a, 21))(a, &key, value), "SetUINT32");

    public MfAudioReader(string path)
    {
        Check(MFStartup(0x00020070, 0), "MFStartup");
        started = true;
        IntPtr type = IntPtr.Zero;
        try
        {
            Check(MFCreateSourceReaderFromURL(path, IntPtr.Zero, out reader), "Open video");
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, int, int>)V(reader, 4))(reader, AllStreams, 0);
            if (((delegate* unmanaged[Stdcall]<IntPtr, uint, int, int>)V(reader, 4))(reader, FirstAudio, 1) < 0) return;     // no sound
            Check(MFCreateMediaType(out type), "MFCreateMediaType");
            SetGuid(type, MF_MT_MAJOR_TYPE, MFMediaType_Audio);
            SetGuid(type, MF_MT_SUBTYPE, MFAudioFormat_PCM);
            SetU32(type, MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
            SetU32(type, MF_MT_AUDIO_SAMPLES_PER_SECOND, AudioCapture.Rate);
            SetU32(type, MF_MT_AUDIO_NUM_CHANNELS, 2);
            SetU32(type, MF_MT_AUDIO_BLOCK_ALIGNMENT, 4);
            SetU32(type, MF_MT_AUDIO_AVG_BYTES_PER_SECOND, AudioCapture.Rate * 4);
            Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, int>)V(reader, 7))(reader, FirstAudio, IntPtr.Zero, type), "Sound format");
            HasAudio = true;
        }
        catch { Dispose(); throw; }
        finally { if (type != IntPtr.Zero) Marshal.Release(type); }
    }

    public void Seek(TimeSpan t)
    {
        var pv = new PropVariant { vt = 20 /* VT_I8 */, value = Math.Max(0, t.Ticks) };
        Guid none = Guid.Empty;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, PropVariant*, int>)V(reader, 8))(reader, &none, &pv), "Seek");
    }

    /// <summary>The next piece of sound and when it starts (100 ns units). False at the end.</summary>
    public bool Next(out byte[] pcm, out long time)
    {
        pcm = Array.Empty<byte>();
        time = 0;
        if (!HasAudio) return false;
        while (true)
        {
            uint actual, flags;
            long ts;
            IntPtr s;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, uint*, uint*, long*, IntPtr*, int>)V(reader, 9))
                (reader, FirstAudio, 0, &actual, &flags, &ts, &s), "ReadSample");
            if ((flags & 0x2) != 0)            // end of stream
            {
                if (s != IntPtr.Zero) Marshal.Release(s);
                return false;
            }
            if (s == IntPtr.Zero) continue;
            IntPtr buffer = IntPtr.Zero;
            try
            {
                Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)V(s, 41))(s, &buffer), "ConvertToContiguousBuffer");
                byte* data; uint max, len;
                Check(((delegate* unmanaged[Stdcall]<IntPtr, byte**, uint*, uint*, int>)V(buffer, 3))(buffer, &data, &max, &len), "Lock");
                try
                {
                    pcm = new byte[len & ~3u];
                    Marshal.Copy((IntPtr)data, pcm, 0, pcm.Length);
                }
                finally { ((delegate* unmanaged[Stdcall]<IntPtr, int>)V(buffer, 4))(buffer); }
            }
            finally
            {
                if (buffer != IntPtr.Zero) Marshal.Release(buffer);
                Marshal.Release(s);
            }
            time = ts;
            if (pcm.Length == 0) continue;
            return true;
        }
    }

    public void Dispose()
    {
        if (reader != IntPtr.Zero) { Marshal.Release(reader); reader = IntPtr.Zero; }
        if (started) { MFShutdown(); started = false; }
    }
}
