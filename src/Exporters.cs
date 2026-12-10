using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReadyZoom;

internal sealed class GifOptions
{
    public int Fps = 12;
    public int Width;                 // 0 = original
    public int Colors = 256;
    public bool Dither, Loop = true;
    public double Speed = 1;
    public double TargetMB;           // 0 = no limit
    public GifOptions Clone() => (GifOptions)MemberwiseClone();
}

/// <summary>What a GIF made to fit a size ended up as.</summary>
internal sealed record GifFitResult(long Bytes, int Width, int Height, int Fps, int Colors, bool Dither, int Frames, int Attempts, bool Fits);

/// <summary>Turns (part of) a recording into an animated GIF, using only what Windows provides.</summary>
internal static class GifExport
{
    public static (int w, int h) OutputSize(int srcW, int srcH, int width)
    {
        if (width <= 0 || width >= srcW) return (srcW, srcH);
        return (width, Math.Max(1, (int)Math.Round(srcH * (double)width / srcW)));
    }

    public static int FrameCount(TimeSpan start, TimeSpan end, GifOptions o) =>
        Math.Max(1, (int)Math.Ceiling((end - start).TotalSeconds / o.Speed * o.Fps));

    public static Task<int> RunAsync(string src, string dst, TimeSpan start, TimeSpan end, GifOptions o, Action<double>? progress, CancellationToken ct) =>
        Task.Run(() =>
        {
            using var reader = new MfReader(src);
            if (end <= start || end > reader.Duration) end = reader.Duration;
            var (ow, oh) = OutputSize(reader.Width, reader.Height, o.Width);
            var frame = new uint[reader.Width * reader.Height];
            var scaled = ow == reader.Width && oh == reader.Height ? frame : new uint[ow * oh];
            double step = o.Speed / o.Fps;                   // seconds of recording per GIF frame
            double frameTime = 1.0 / o.Fps;                  // seconds each GIF frame is shown
            double next = start.TotalSeconds, stop = end.TotalSeconds;
            string tmp = dst + ".part";
            int frames;
            using (var fs = File.Create(tmp))
            {
                var gif = new GifEncoder(fs, ow, oh, o.Loop, o.Colors, o.Dither);
                if (start > TimeSpan.Zero) reader.Seek(start);
                while (next < stop - 1e-6 && reader.Next(out var t))
                {
                    ct.ThrowIfCancellationRequested();
                    // Frames are about 1/60 s apart: a frame stands in for every GIF moment it reaches.
                    // Frames in between are skipped without being converted.
                    if (t.TotalSeconds + 0.0005 < next) continue;
                    reader.Frame(frame);
                    if (!ReferenceEquals(scaled, frame)) Scale(frame, reader.Width, reader.Height, scaled, ow, oh);
                    while (next <= t.TotalSeconds + 0.0005 && next < stop - 1e-6)
                    {
                        gif.AddFrame(scaled, frameTime);
                        next += step;
                    }
                    progress?.Invoke(Math.Clamp((t.TotalSeconds - start.TotalSeconds) / Math.Max(0.001, stop - start.TotalSeconds), 0, 1));
                }
                gif.Finish();
                frames = gif.FramesWritten;
            }
            File.Move(tmp, dst, true);
            return frames;
        }, ct);

    /// <summary>
    /// Makes the GIF, then while it is over the size limit makes it again with less: dithering off, a lower frame rate
    /// (down to 8 fps), fewer colours (down to 64) and only then a narrower picture. Each try aims from the last size.
    /// </summary>
    public static async Task<GifFitResult> RunToFitAsync(string src, string dst, TimeSpan start, TimeSpan end, GifOptions o,
                                                         Action<double>? progress, Action<string>? status, CancellationToken ct)
    {
        long limit = o.TargetMB > 0 ? (long)(o.TargetMB * 1024 * 1024) : long.MaxValue;
        var opt = o.Clone();
        int srcW, srcH;
        using (var r = new MfReader(src)) { srcW = r.Width; srcH = r.Height; }
        int minFps = Math.Min(8, o.Fps);
        const int MaxAttempts = 5;
        string tmp = dst + ".fit.gif";
        long size = 0;
        int frames = 0, attempt = 0;
        try
        {
            while (true)
            {
                attempt++;
                var (w, h) = OutputSize(srcW, srcH, opt.Width);
                if (attempt > 1) status?.Invoke($"It came out at {SizeText.Bytes(size)}: trying {w} × {h}, {opt.Fps} fps, {opt.Colors} colours (try {attempt})…");
                frames = await RunAsync(src, tmp, start, end, opt, progress, ct);
                size = new FileInfo(tmp).Length;
                Log.Write($"GIF fit try {attempt}: {w}x{h} {opt.Fps}fps {opt.Colors} colours dither={opt.Dither} -> {size / 1024} KB (limit {(limit == long.MaxValue ? 0 : limit / 1024)} KB)");
                if (size <= limit || attempt >= MaxAttempts) break;
                double need = limit * 0.92 / size;
                var before = (opt.Dither, opt.Fps, opt.Colors, w);
                if (opt.Dither) { opt.Dither = false; need /= 0.75; }
                if (need < 1 && opt.Fps > minFps)
                {
                    int f = Math.Max(minFps, (int)Math.Floor(opt.Fps * need));
                    need /= f / (double)opt.Fps;
                    opt.Fps = f;
                }
                if (need < 1 && opt.Colors > 64) { opt.Colors = 64; need /= 0.85; }
                if (need < 1) opt.Width = Math.Max(64, (int)(w * Math.Sqrt(need)));
                if (before == (opt.Dither, opt.Fps, opt.Colors, OutputSize(srcW, srcH, opt.Width).w)) break;     // nothing left to lower
            }
            File.Move(tmp, dst, true);
            var (fw, fh) = OutputSize(srcW, srcH, opt.Width);
            return new GifFitResult(size, fw, fh, opt.Fps, opt.Colors, opt.Dither, frames, attempt, size <= limit);
        }
        finally { try { File.Delete(tmp); } catch { } }
    }

    static void Scale(uint[] src, int sw, int sh, uint[] dst, int dw, int dh)
    {
        var bmp = BitmapSource.Create(sw, sh, 96, 96, PixelFormats.Bgr32, null, src, sw * 4);
        var t = new TransformedBitmap(bmp, new ScaleTransform(dw / (double)sw, dh / (double)sh));
        // Rounding can make the scaled picture a pixel off: copy what overlaps.
        int tw = Math.Min(dw, t.PixelWidth), th = Math.Min(dh, t.PixelHeight);
        if (tw == dw && th == dh) { t.CopyPixels(dst, dw * 4, 0); }
        else
        {
            var tmp = new uint[t.PixelWidth * t.PixelHeight];
            t.CopyPixels(tmp, t.PixelWidth * 4, 0);
            for (int y = 0; y < th; y++) Array.Copy(tmp, y * t.PixelWidth, dst, y * dw, tw);
        }
        for (int i = 0; i < dst.Length; i++) dst[i] &= 0xFFFFFF;
    }
}

internal sealed class WebmOptions
{
    public int Height;               // 0 = original
    public int BitrateKbps = -1;     // -1 automatic (best), -2 automatic (smaller)
    public double TargetMB;          // 0 = no limit; otherwise overrides the bitrate
    public bool Audio = true;
    public int AudioKbps = 128;
    public int Fps;                  // 0 = same as the source
    public string Codec = "vp9";     // vp9 or vp8
    public int Speed = 1;            // 0 fast, 1 balanced, 2 best
    public bool Gpu;                 // Intel Quick Sync VP9
    public double PlaybackSpeed = 1;
    public bool FitBySizing = true;  // with a size limit: lower the frame rate / resolution when the budget is too thin
}

/// <summary>What a recording is: needed to plan an export.</summary>
internal sealed record VideoInfo(int Width, int Height, int Fps, bool HasAudio, TimeSpan Duration);

/// <summary>What a WebM export ended up as.</summary>
internal sealed record WebmResult(long Bytes, int Width, int Height, int Fps, int VideoKbps, int Attempts);

/// <summary>Finding and running ffmpeg (needed for WebM; Windows has no VP8/VP9 encoder or WebM writer of its own).</summary>
internal static class Ffmpeg
{
    static readonly ConcurrentDictionary<string, string> encoders = new();
    static readonly ConcurrentDictionary<string, bool> qsv = new();

    public static string? Find(AppSettings s)
    {
        if (!string.IsNullOrWhiteSpace(s.FfmpegPath) && File.Exists(s.FfmpegPath)) return s.FfmpegPath;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try { string p = Path.Combine(dir.Trim().Trim('"'), "ffmpeg.exe"); if (File.Exists(p)) return p; } catch { }
        }
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var candidates = new List<string>
        {
            Path.Combine(local, "Microsoft", "WinGet", "Links", "ffmpeg.exe"),
            @"C:\ffmpeg\bin\ffmpeg.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ffmpeg", "bin", "ffmpeg.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "scoop", "shims", "ffmpeg.exe"),
            @"C:\ProgramData\chocolatey\bin\ffmpeg.exe",
        };
        foreach (var c in candidates) if (File.Exists(c)) return c;
        try
        {
            string pkgs = Path.Combine(local, "Microsoft", "WinGet", "Packages");
            if (Directory.Exists(pkgs))
                foreach (var d in Directory.EnumerateDirectories(pkgs, "*FFmpeg*"))
                {
                    var hit = Directory.EnumerateFiles(d, "ffmpeg.exe", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3 }).FirstOrDefault();
                    if (hit != null) return hit;
                }
        }
        catch { }
        return null;
    }

    public static string Encoders(string exe) => encoders.GetOrAdd(exe, e =>
    {
        try
        {
            var psi = new ProcessStartInfo(e) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            psi.ArgumentList.Add("-hide_banner"); psi.ArgumentList.Add("-encoders");
            using var p = Process.Start(psi)!;
            string text = p.StandardOutput.ReadToEnd();
            p.WaitForExit(10000);
            return text;
        }
        catch { return ""; }
    });

    public static bool Has(string exe, string encoder) => Encoders(exe).Contains(" " + encoder + " ");

    /// <summary>Whether Intel Quick Sync VP9 encoding actually works here (listed is not enough: it needs an Intel GPU).</summary>
    public static bool QsvWorks(string exe) => qsv.GetOrAdd(exe, e =>
    {
        if (!Has(e, "vp9_qsv")) return false;
        try
        {
            var psi = new ProcessStartInfo(e) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in new[] { "-nostdin", "-hide_banner", "-f", "lavfi", "-i", "testsrc=size=320x240:rate=30:duration=0.5", "-c:v", "vp9_qsv", "-f", "null", "-" }) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            p.StandardError.ReadToEnd();
            p.WaitForExit(15000);
            return p.ExitCode == 0;
        }
        catch { return false; }
    });

    /// <summary>Runs ffmpeg, reporting progress (0–1) over <paramref name="seconds"/> of output.</summary>
    public static async Task RunAsync(string exe, IList<string> args, double seconds, Action<double>? progress, CancellationToken ct)
    {
        // -nostdin and an empty, closed stdin: ffmpeg otherwise reads keys (q = stop) from whatever stdin it inherits.
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
        };
        psi.ArgumentList.Add("-nostdin");
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = new Process { StartInfo = psi };
        var err = new StringBuilder();
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (err) { err.AppendLine(e.Data); if (err.Length > 20000) err.Remove(0, 10000); } };
        p.OutputDataReceived += (_, e) =>
        {
            // -progress lines: out_time_us=…  (older builds call it out_time_ms but still mean microseconds)
            if (e.Data == null || progress == null) return;
            int eq = e.Data.IndexOf('=');
            if (eq < 0) return;
            string key = e.Data[..eq];
            if ((key == "out_time_us" || key == "out_time_ms") && long.TryParse(e.Data[(eq + 1)..], out long us) && seconds > 0)
                progress(Math.Clamp(us / 1e6 / seconds, 0, 1));
        };
        p.Start();
        try { p.StandardInput.Close(); } catch { }
        p.BeginErrorReadLine();
        p.BeginOutputReadLine();
        using (ct.Register(() => { try { p.Kill(true); } catch { } }))
            await p.WaitForExitAsync(CancellationToken.None);
        ct.ThrowIfCancellationRequested();
        if (p.ExitCode != 0)
        {
            string[] lines;
            lock (err) lines = err.ToString().Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
            Log.Write($"ffmpeg exit {p.ExitCode}: {string.Join(" ", args)}{Environment.NewLine}  " + string.Join(Environment.NewLine + "  ", lines.TakeLast(25)));
            throw new InvalidOperationException("ffmpeg stopped: " + string.Join(" ", lines.TakeLast(3)));
        }
    }
}


/// <summary>Turns (part of) a recording into WebM (VP9 or VP8 video, Opus sound) with ffmpeg.</summary>
internal static class WebmExport
{
    static string T(TimeSpan t) => t.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);
    static string N(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    public sealed record Plan(int Width, int Height, int Fps, int VideoKbps, int AudioKbps, bool Lowered);

    static int WidthFor(VideoInfo src, int h) => VideoFit.WidthFor(src, h);

    /// <summary>The output size, frame rate and bit rates for these options (fitting a size limit when there is one).</summary>
    public static Plan MakePlan(VideoInfo src, TimeSpan start, TimeSpan end, WebmOptions o)
    {
        double secs = Math.Max(0.1, (end - start).TotalSeconds / o.PlaybackSpeed);
        int fps = o.Fps > 0 ? Math.Min(o.Fps, src.Fps) : src.Fps;
        int h = o.Height > 0 && o.Height < src.Height ? o.Height : src.Height;
        int audioK = o.Audio && src.HasAudio ? o.AudioKbps : 0;
        int videoK = o.BitrateKbps;
        bool lowered = false;
        if (o.TargetMB > 0)
        {
            double totalK = o.TargetMB * 8 * 1024 * 0.95 / secs;          // MB as Windows counts them, 5% for the container
            if (audioK > 0) audioK = (int)Math.Clamp(totalK / 5, 24, audioK);   // sound gets at most a fifth of a tight budget
            videoK = (int)Math.Max(20, totalK - audioK);
            if (o.FitBySizing) (h, fps, lowered) = Fit(src, h, fps, videoK);
        }
        return new Plan(WidthFor(src, h), h, fps, videoK, audioK, lowered);
    }

    /// <summary>Lowers the frame rate, then the resolution, until each frame gets enough bits (resolution is kept longest).</summary>
    static (int h, int fps, bool lowered) Fit(VideoInfo src, int h, int fps, int videoK) => VideoFit.Fit(src, h, fps, videoK);

    public static async Task<WebmResult> RunAsync(string ffmpeg, string src, string dst, TimeSpan start, TimeSpan end, VideoInfo info,
                                                  WebmOptions o, Action<double>? progress, Action<string>? status, CancellationToken ct)
    {
        var plan = MakePlan(info, start, end, o);
        double secs = (end - start).TotalSeconds / o.PlaybackSpeed;
        bool gpu = o.Gpu && o.Codec == "vp9";
        long limit = o.TargetMB > 0 ? (long)(o.TargetMB * 1024 * 1024) : long.MaxValue;
        string tmp = dst + ".part.webm";
        int attempts = 0;
        bool exactSeek = false;
        try
        {
            while (true)
            {
                attempts++;
                if (attempts > 1) status?.Invoke($"Still over {o.TargetMB:0.#} MB: making it smaller (try {attempts})…");
                try { await Ffmpeg.RunAsync(ffmpeg, Args(src, tmp, start, end, info, plan, o, gpu, exactSeek), secs, progress, ct); }
                catch (InvalidOperationException ex) when (!exactSeek && ex.Message.Contains("received no packets"))
                {
                    // Jumping straight to the kept part left a stream with nothing: read from the beginning instead.
                    exactSeek = true;
                    attempts--;
                    continue;
                }
                long size = new FileInfo(tmp).Length;
                if (size <= limit || attempts >= 4) break;
                // Over the limit: ask for proportionally fewer bits (and shrink the picture if that gets too thin).
                int k = (int)Math.Max(20, plan.VideoKbps * (double)limit / size * 0.9);
                var (h, fps, lowered) = o.FitBySizing ? Fit(info, plan.Height, plan.Fps, k) : (plan.Height, plan.Fps, false);
                plan = plan with { VideoKbps = k, Height = h, Width = WidthFor(info, h), Fps = fps, Lowered = plan.Lowered || lowered };
            }
            File.Move(tmp, dst, true);
            return new WebmResult(new FileInfo(dst).Length, plan.Width, plan.Height, plan.Fps, plan.VideoKbps, attempts);
        }
        finally { try { File.Delete(tmp); } catch { } }
    }

    static List<string> Args(string src, string dst, TimeSpan start, TimeSpan end, VideoInfo info, Plan plan, WebmOptions o, bool gpu, bool exactSeek)
    {
        // Normally ffmpeg jumps to the kept part (-ss before -i); exactSeek reads from the beginning and drops what comes first.
        var a = exactSeek ? new List<string> { "-hide_banner", "-y", "-i", src, "-ss", T(start), "-to", T(end) }
                          : new List<string> { "-hide_banner", "-y", "-ss", T(start), "-to", T(end), "-i", src };
        var filters = new List<string>();
        bool speed = Math.Abs(o.PlaybackSpeed - 1) > 0.001;
        if (speed) filters.Add($"setpts=PTS/{N(o.PlaybackSpeed)}");
        if (speed || plan.Fps != info.Fps) filters.Add($"fps={plan.Fps}");
        if (plan.Height != info.Height) filters.Add($"scale={plan.Width}:{plan.Height}:flags=lanczos");
        if (gpu) filters.Add("format=nv12");
        if (filters.Count > 0) { a.Add("-vf"); a.Add(string.Join(",", filters)); }

        int k = plan.VideoKbps;
        bool target = o.TargetMB > 0;
        if (gpu)
        {
            a.AddRange(new[] { "-c:v", "vp9_qsv", "-preset", o.Speed switch { 0 => "veryfast", 2 => "veryslow", _ => "medium" } });
            if (k > 0) a.AddRange(new[] { "-b:v", k + "k", "-maxrate", (target ? k : (int)(k * 1.5)) + "k", "-bufsize", k * 2 + "k" });
            else a.AddRange(new[] { "-global_quality", k == -2 ? "40" : "26" });
        }
        else
        {
            if (o.Codec == "vp8")
                a.AddRange(new[] { "-c:v", "libvpx", "-deadline", o.Speed == 0 ? "realtime" : "good", "-cpu-used", o.Speed switch { 0 => "8", 2 => "0", _ => "3" } });
            else
                a.AddRange(new[] { "-c:v", "libvpx-vp9", "-row-mt", "1", "-tile-columns", "2", "-deadline", o.Speed == 0 ? "realtime" : "good",
                                   "-cpu-used", o.Speed switch { 0 => "8", 2 => "1", _ => "4" } });
            if (target) a.AddRange(new[] { "-b:v", k + "k", "-minrate", k + "k", "-maxrate", k + "k", "-bufsize", k + "k" });   // constant: obeys a budget
            else if (k > 0) a.AddRange(new[] { "-b:v", k + "k", "-maxrate", (int)(k * 1.5) + "k", "-bufsize", k * 2 + "k" });
            else if (o.Codec == "vp8") a.AddRange(new[] { "-crf", k == -2 ? "24" : "8", "-b:v", k == -2 ? "2M" : "12M" });
            else a.AddRange(new[] { "-crf", k == -2 ? "38" : "28", "-b:v", "0" });
        }
        if (plan.AudioKbps > 0)
        {
            if (speed) { a.Add("-af"); a.Add($"atempo={N(o.PlaybackSpeed)}"); }
            a.AddRange(new[] { "-c:a", "libopus", "-b:a", plan.AudioKbps + "k" });
        }
        else a.Add("-an");
        a.AddRange(new[] { "-progress", "pipe:1", "-nostats", "-f", "webm", dst });
        return a;
    }
}
