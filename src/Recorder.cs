using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using static ReadyZoom.Native;

namespace ReadyZoom;

internal enum RecordKind { Region, Window, Screen }

internal sealed class RecordTarget
{
    public RecordKind Kind { get; init; }
    public IntPtr Window { get; init; }
    public required MonitorInfo Monitor { get; init; }
    /// <summary>For a region: the area in screen pixels.</summary>
    public RECT Region { get; init; }
    public string? Title { get; init; }
}

internal sealed class RecordOptions
{
    public int Fps = 60;
    public RecordQuality Quality = RecordQuality.High;
    public bool Cursor = true, SystemAudio = true, Microphone;
}

/// <summary>
/// Records the screen to MP4. Windows Graphics Capture delivers frames as GPU textures; they are copied (and cropped)
/// on the GPU and Media Foundation encodes them on the same device with the hardware H.264 encoder (HEVC above 4K).
/// Speaker and/or microphone sound is mixed and encoded to AAC. Frames are taken at a steady rate on a writer
/// thread, so a still screen still records and the timing stays exact.
/// </summary>
internal sealed class Recorder
{
    public string FilePath { get; }
    public RecordTarget Target { get; }
    public int Width { get; private set; }
    public int Height { get; private set; }
    public bool Paused { get; private set; }
    public string? Warning { get; private set; }
    public string Codec => writer?.Codec ?? "H.264";
    public Task<string?> Completion => done.Task;    // null on success, otherwise why it failed

    readonly RecordOptions opt;
    readonly TaskCompletionSource<string?> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    D3DDevice? dev;
    GraphicsCaptureItem? item;
    Direct3D11CaptureFramePool? pool;
    GraphicsCaptureSession? session;
    MfWriter? writer;
    IntPtr latest, latestRtv;
    AudioCapture? loop, mic;
    int cropX, cropY;
    Windows.Graphics.SizeInt32 poolSize;
    volatile bool stopping, haveFrame;
    readonly Stopwatch clock = new();
    long pausedTicks, pauseStartTicks;
    long videoIndex, audioIndex, dropped;
    readonly float[] mix = new float[ChunkFrames * 2];
    readonly byte[] pcm = new byte[ChunkFrames * 4];
    const int ChunkFrames = AudioCapture.Rate / 50;          // 20 ms
    static readonly long ChunkTicks = TimeSpan.FromMilliseconds(20).Ticks;
    static readonly long AudioLatency = TimeSpan.FromMilliseconds(80).Ticks;
    bool HasAudio => loop != null || mic != null;

    Recorder(RecordTarget target, RecordOptions opt, string path)
    {
        Target = target;
        this.opt = opt;
        FilePath = path;
    }

    public static string TempPath()
    {
        string dir = Path.Combine(Path.GetTempPath(), "Ready Zoom and Record");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, $"Recording {DateTime.Now:yyyy-MM-dd HH.mm.ss}.mp4");
    }

    /// <summary>The video bit rate for a recording (and for a recording made again with effects) at this quality.</summary>
    public static uint Bitrate(int width, int height, int fps, RecordQuality quality) =>
        (uint)Math.Clamp(width * (double)height * fps * quality switch
        {
            RecordQuality.Standard => 0.07, RecordQuality.Maximum => 0.22, _ => 0.12,
        }, 2_000_000, 150_000_000);

    /// <summary>Starts recording to <paramref name="path"/>. Throws when the capture or encoder can't start.</summary>
    public static async Task<Recorder> StartAsync(RecordTarget target, RecordOptions opt, string path)
    {
        var r = new Recorder(target, opt, path);
        try { await r.InitAsync(); }
        catch { r.Cleanup(); throw; }
        return r;
    }

    async Task InitAsync()
    {
        if (!GraphicsCaptureSession.IsSupported()) throw new NotSupportedException("Screen recording needs Windows 10 version 1903 or later.");
        dev = new D3DDevice();
        item = Target.Kind == RecordKind.Window ? D3DDevice.ItemForWindow(Target.Window) : D3DDevice.ItemForMonitor(Target.Monitor.Handle);
        poolSize = item.Size;

        int w, h;
        if (Target.Kind == RecordKind.Region)
        {
            cropX = Target.Region.Left - Target.Monitor.Bounds.Left;
            cropY = Target.Region.Top - Target.Monitor.Bounds.Top;
            w = Target.Region.Width; h = Target.Region.Height;
        }
        else { w = item.Size.Width; h = item.Size.Height; }
        Width = Math.Max(2, w & ~1);          // encoders want even sizes
        Height = Math.Max(2, h & ~1);

        latest = dev.CreateTexture(Width, Height);
        latestRtv = dev.CreateRenderTargetView(latest);
        lock (dev.Gate) dev.Clear(latestRtv);

        pool = Direct3D11CaptureFramePool.CreateFreeThreaded(dev.WinRT, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, poolSize);
        session = pool.CreateCaptureSession(item);
        session.IsCursorCaptureEnabled = opt.Cursor;
        try
        {
            // Windows 11 can drop the yellow "being captured" border; harmless where it can't.
            var access = await GraphicsCaptureAccess.RequestAccessAsync(GraphicsCaptureAccessKind.Borderless);
            if (access == Windows.Security.Authorization.AppCapabilityAccess.AppCapabilityAccessStatus.Allowed) session.IsBorderRequired = false;
        }
        catch { }
        pool.FrameArrived += OnFrame;

        if (opt.SystemAudio) loop = new AudioCapture(true);
        if (opt.Microphone) mic = new AudioCapture(false);

        uint bitrate = Bitrate(Width, Height, opt.Fps, opt.Quality);
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        writer = new MfWriter(FilePath, dev.Device, Width, Height, opt.Fps, bitrate, HasAudio);

        session.StartCapture();
        clock.Start();
        new Thread(WriterLoop) { IsBackground = true, Name = "Ready Zoom and Record recorder", Priority = ThreadPriority.AboveNormal }.Start();
    }

    // ------------------------------------------------------------------ capture side

    void OnFrame(Direct3D11CaptureFramePool sender, object args)
    {
        try
        {
            using var frame = sender.TryGetNextFrame();
            var d = dev;
            if (frame == null || d == null || stopping) return;
            var size = frame.ContentSize;
            IntPtr tex = D3DDevice.TextureOf(frame.Surface);
            try
            {
                lock (d.Gate)
                {
                    if (Target.Kind == RecordKind.Region)
                    {
                        int w = Math.Min(Width, size.Width - cropX), h = Math.Min(Height, size.Height - cropY);
                        d.CopyRegion(latest, 0, 0, tex, Math.Max(0, cropX), Math.Max(0, cropY), w, h);
                    }
                    else
                    {
                        int w = Math.Min(Width, size.Width), h = Math.Min(Height, size.Height);
                        if (w < Width || h < Height) d.Clear(latestRtv);       // a window got smaller: black around it
                        d.CopyRegion(latest, 0, 0, tex, 0, 0, w, h);
                    }
                }
                haveFrame = true;
            }
            finally { Marshal.Release(tex); }
            if (size.Width != poolSize.Width || size.Height != poolSize.Height)
            {
                poolSize = size;
                sender.Recreate(d.WinRT, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size);
            }
        }
        catch (Exception ex) { Log.Error("capture frame", ex); }
    }

    // ------------------------------------------------------------------ writer side

    long RecordingTicks()
    {
        long t = clock.Elapsed.Ticks - pausedTicks;
        if (Paused) t -= clock.Elapsed.Ticks - pauseStartTicks;
        return Math.Max(0, t);
    }

    public TimeSpan Elapsed => TimeSpan.FromTicks(RecordingTicks());

    void WriteAudioChunk()
    {
        Array.Clear(mix);
        loop?.MixInto(mix, ChunkFrames);
        mic?.MixInto(mix, ChunkFrames);
        for (int i = 0; i < mix.Length; i++)
        {
            short v = (short)Math.Clamp((int)(mix[i] * 32767f), short.MinValue, short.MaxValue);
            pcm[i * 2] = (byte)v;
            pcm[i * 2 + 1] = (byte)(v >> 8);
        }
        writer!.WriteAudio(pcm, audioIndex * ChunkTicks, ChunkTicks);
        audioIndex++;
    }

    void WriterLoop()
    {
        string? error = null;
        long frameTicks = TimeSpan.TicksPerSecond / opt.Fps;
        timeBeginPeriod(1);
        try
        {
            while (!stopping)
            {
                long t = RecordingTicks();
                while (HasAudio && (audioIndex + 1) * ChunkTicks + AudioLatency <= t) WriteAudioChunk();

                long due = videoIndex * frameTicks;
                if (t >= due && haveFrame)
                {
                    long behind = (t - due) / frameTicks;
                    if (behind > 2) { videoIndex += behind; dropped += behind; due = videoIndex * frameTicks; }   // stay real-time
                    IntPtr tex = dev!.CreateTexture(Width, Height);
                    try
                    {
                        lock (dev.Gate) dev.CopyAll(tex, latest);
                        writer!.WriteVideo(tex, due, frameTicks);
                    }
                    finally { Marshal.Release(tex); }
                    videoIndex++;
                }
                else if (t >= due) videoIndex = t / frameTicks;     // nothing captured yet: keep the start aligned

                long next = Math.Min(videoIndex * frameTicks, HasAudio ? (audioIndex + 1) * ChunkTicks + AudioLatency : long.MaxValue);
                long wait = next - RecordingTicks();
                Thread.Sleep(wait > 20_000 ? (int)Math.Min(wait / 10_000 - 1, 15) : 1);
            }
            // Audio up to the end of the video, then close the file.
            long end = videoIndex * frameTicks;
            while (HasAudio && (audioIndex + 1) * ChunkTicks <= end) WriteAudioChunk();
            writer!.Finish();
        }
        catch (Exception ex)
        {
            error = ex.Message;
            Log.Error("recording", ex);
        }
        finally
        {
            timeEndPeriod(1);
            Log.Write($"Recorded {videoIndex} frames ({dropped} skipped to stay real-time), {audioIndex} audio chunks, {Width}×{Height} {Codec}.");
            string? audioError = loop?.Error ?? mic?.Error;
            if (error == null && audioError != null) Warning = audioError;
            Cleanup();
            done.TrySetResult(error);
        }
    }

    // ------------------------------------------------------------------ control

    public void Pause()
    {
        if (Paused || stopping) return;
        pauseStartTicks = clock.Elapsed.Ticks;
        Paused = true;
    }

    public void Resume()
    {
        if (!Paused) return;
        pausedTicks += clock.Elapsed.Ticks - pauseStartTicks;
        loop?.Clear();
        mic?.Clear();
        Paused = false;
    }

    /// <summary>Finishes the file. Await <see cref="Completion"/> for the result.</summary>
    public void Stop()
    {
        if (Paused) Resume();
        stopping = true;
    }

    void Cleanup()
    {
        stopping = true;
        try { session?.Dispose(); } catch { }
        try { pool?.Dispose(); } catch { }
        session = null; pool = null;
        loop?.Dispose(); mic?.Dispose();
        writer?.Dispose();
        writer = null;
        if (latestRtv != IntPtr.Zero) { Marshal.Release(latestRtv); latestRtv = IntPtr.Zero; }
        if (latest != IntPtr.Zero) { Marshal.Release(latest); latest = IntPtr.Zero; }
        dev?.Dispose();
        dev = null;
    }
}
