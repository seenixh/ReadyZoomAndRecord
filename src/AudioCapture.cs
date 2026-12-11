using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace ReadyZoom;

/// <summary>
/// Captures what the speakers play (WASAPI loopback) or the microphone, converted to 48 kHz stereo floats in a
/// small ring the recorder reads from. Runs on its own thread; if the device can't be opened, <see cref="Error"/> says why.
/// </summary>
internal sealed class AudioCapture : IDisposable
{
    public const int Rate = 48000;
    readonly bool loopback;
    readonly Thread thread;
    volatile bool stop;
    readonly object gate = new();
    readonly float[] ring = new float[Rate * 2 * 2];      // two seconds of stereo
    int readPos, count;
    double resamplePos = -1;                             // resampler position, relative to the previous input sample
    float prevL, prevR;
    float peak;                                          // the loudest sample since TakePeak (for a level meter)
    public string? Error { get; private set; }

    /// <summary>The loudest sample (0 to 1) since the last call.</summary>
    public float TakePeak() { lock (gate) { float p = peak; peak = 0; return p; } }
    public string Name => loopback ? "system audio" : "microphone";

    public AudioCapture(bool loopback)
    {
        this.loopback = loopback;
        thread = new Thread(Run) { IsBackground = true, Name = loopback ? "Ready Zoom and Record loopback" : "Ready Zoom and Record microphone", Priority = ThreadPriority.AboveNormal };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
    }

    /// <summary>Throws away what has been captured (used when recording resumes after a pause).</summary>
    public void Clear() { lock (gate) { readPos = 0; count = 0; } }

    /// <summary>Adds up to <paramref name="frames"/> stereo frames into <paramref name="mix"/>.</summary>
    public void MixInto(float[] mix, int frames)
    {
        lock (gate)
        {
            // Keep latency in check if the device clock runs ahead of ours.
            int maxBuffered = Rate / 5 * 2;
            if (count > maxBuffered) { int drop = count - Rate / 10 * 2; readPos = (readPos + drop) % ring.Length; count -= drop; }
            int n = Math.Min(frames * 2, count);
            for (int i = 0; i < n; i++)
            {
                mix[i] += ring[readPos];
                readPos = (readPos + 1) % ring.Length;
            }
            count -= n;
        }
    }

    void Push(float l, float r)
    {
        // Caller holds the lock.
        if (count >= ring.Length - 2) { readPos = (readPos + 2) % ring.Length; count -= 2; }
        int w = (readPos + count) % ring.Length;
        ring[w] = l;
        ring[(w + 1) % ring.Length] = r;
        count += 2;
    }

    void Run()
    {
        IntPtr format = IntPtr.Zero;
        IAudioClient? client = null;
        try
        {
            var enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"))!)!;
            int hr = enumerator.GetDefaultAudioEndpoint(loopback ? 0 /* render */ : 1 /* capture */, 0 /* console */, out var device);
            if (hr != 0 || device == null) { Error = loopback ? "No speakers or headphones found." : "No microphone found."; return; }
            var iid = typeof(IAudioClient).GUID;
            Marshal.ThrowExceptionForHR(device.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out var obj));
            client = (IAudioClient)obj;
            Marshal.ThrowExceptionForHR(client.GetMixFormat(out format));

            short tag = Marshal.ReadInt16(format, 0);
            int channels = Marshal.ReadInt16(format, 2), rate = Marshal.ReadInt32(format, 4), bits = Marshal.ReadInt16(format, 14);
            bool isFloat = tag == 3;
            if (tag == unchecked((short)0xFFFE))       // WAVE_FORMAT_EXTENSIBLE: the real type is in SubFormat
            {
                var sub = Marshal.PtrToStructure<Guid>(format + 24);
                isFloat = sub == new Guid("00000003-0000-0010-8000-00aa00389b71");
            }
            if (!isFloat && bits != 16 && bits != 32) { Error = $"Unsupported {Name} format ({bits}-bit)."; return; }

            Marshal.ThrowExceptionForHR(client.Initialize(0, loopback ? 0x20000 : 0, 2_000_000, 0, format, IntPtr.Zero));
            var iidCap = typeof(IAudioCaptureClient).GUID;
            Marshal.ThrowExceptionForHR(client.GetService(ref iidCap, out var capObj));
            var cap = (IAudioCaptureClient)capObj;
            Marshal.ThrowExceptionForHR(client.Start());

            double step = rate / (double)Rate;          // input frames per output frame
            var frame = new float[2];
            while (!stop)
            {
                Thread.Sleep(5);
                while (!stop && cap.GetNextPacketSize(out uint packet) == 0 && packet > 0)
                {
                    if (cap.GetBuffer(out var data, out uint frames, out uint flags, out _, out _) != 0) break;
                    bool silent = (flags & 0x2) != 0;
                    lock (gate)
                    {
                        for (int i = 0; i < frames; i++)
                        {
                            float l = 0, r = 0;
                            if (!silent)
                            {
                                l = Sample(data, i * channels, isFloat, bits);
                                r = channels > 1 ? Sample(data, i * channels + 1, isFloat, bits) : l;
                                float a = Math.Max(Math.Abs(l), Math.Abs(r));
                                if (a > peak) peak = a;
                            }
                            if (rate == Rate) { Push(l, r); continue; }
                            // Linear resampling: emit every output sample that falls between the previous and this input sample.
                            while (resamplePos < 0)
                            {
                                double t = resamplePos + 1;
                                Push((float)(prevL + (l - prevL) * t), (float)(prevR + (r - prevR) * t));
                                resamplePos += step;
                            }
                            resamplePos -= 1;
                            prevL = l; prevR = r;
                        }
                    }
                    cap.ReleaseBuffer(frames);
                }
            }
            client.Stop();
        }
        catch (Exception ex)
        {
            Error = $"Could not record the {Name}: {ex.Message}";
            Log.Error("audio " + Name, ex);
        }
        finally
        {
            if (format != IntPtr.Zero) Marshal.FreeCoTaskMem(format);
        }
    }

    static float Sample(IntPtr data, int index, bool isFloat, int bits)
    {
        if (isFloat) return BitConverter.Int32BitsToSingle(Marshal.ReadInt32(data, index * 4));
        if (bits == 16) return Marshal.ReadInt16(data, index * 2) / 32768f;
        return Marshal.ReadInt32(data, index * 4) / 2147483648f;
    }

    public void Dispose()
    {
        stop = true;
        thread.Join(500);
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint padding);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
}
