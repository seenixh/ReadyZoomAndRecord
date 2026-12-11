using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace ReadyZoom;

/// <summary>Sizes as Explorer shows them (1 KB = 1024 bytes).</summary>
internal static class SizeText
{
    public static string Bytes(long b) => b >= 1L << 30 ? $"{b / 1073741824.0:0.0#} GB" : b >= 1 << 20 ? $"{b / 1048576.0:0.0} MB" : $"{Math.Max(1, Math.Ceiling(b / 1024.0)):0} KB";

    /// <summary>A limit given in KB, e.g. "500 KB" or "1.5 MB".</summary>
    public static string Kb(double kb) => kb >= 1024 * 1024 ? $"{kb / 1048576:0.##} GB" : kb >= 1024 ? $"{kb / 1024:0.##} MB" : $"{kb:0.#} KB";
    public static string Mb(double mb) => Kb(mb * 1024);
}

/// <summary>A picture made to fit a file size: the file's bytes and what was given up to get there.</summary>
internal sealed record ImageFitResult(byte[] Bytes, int Width, int Height, int SourceWidth, int SourceHeight, ImageFormat Format,
                                      string Quality, bool Fits, bool Changed)
{
    public bool Scaled => Width != SourceWidth || Height != SourceHeight;

    /// <summary>"1920 × 1080, JPEG quality 52, 498 KB" (or just the size when nothing had to change).</summary>
    public string Describe()
    {
        var parts = new List<string>();
        if (Scaled) parts.Add($"{Width} × {Height}");
        if (Quality.Length > 0) parts.Add(Quality);
        if (Changed && !Scaled && Quality.Length == 0) parts.Add("no quality lost");
        parts.Add(SizeText.Bytes(Bytes.Length));
        return string.Join(", ", parts);
    }
}

/// <summary>
/// Saves a picture under a file size while keeping as many pixels as it can: first the format's own ways of
/// saving space at full size (JPEG quality down to <see cref="JpegFloor"/>; for PNG, TIFF, BMP and GIF 24-bit color, then
/// its exact colors when there are 256 or fewer, then a 256-color palette), and only then a smaller picture, as large
/// as still fits.
/// </summary>
internal static class ImageFit
{
    /// <summary>Below this JPEG turns blocky and text smears: the picture gets smaller instead.</summary>
    public const int JpegFloor = 40;
    const int MinSide = 16;

    static readonly object gate = new();
    static (WeakReference<BitmapSource> img, ImageFormat f, int q, long limit, Task<ImageFitResult> task)? last;

    /// <summary>
    /// <see cref="Run"/> on a worker thread. Asking again for the same picture, format and limit (a preview, then Save)
    /// reuses the answer. Call on the picture's own thread.
    /// </summary>
    public static Task<ImageFitResult> RunAsync(BitmapSource bmp, ImageFormat f, int quality, long limit)
    {
        lock (gate)
        {
            if (last is { } l && l.img.TryGetTarget(out var img) && ReferenceEquals(img, bmp) && l.f == f && l.q == quality && l.limit == limit && !l.task.IsFaulted)
                return l.task;
            var frozen = Frozen(bmp);
            var task = Task.Run(() => Run(frozen, f, quality, limit));
            last = (new WeakReference<BitmapSource>(bmp), f, quality, limit, task);
            return task;
        }
    }

    static BitmapSource Frozen(BitmapSource bmp)
    {
        if (bmp.IsFrozen) return bmp;
        int stride = bmp.PixelWidth * ((bmp.Format.BitsPerPixel + 7) / 8);
        var px = new byte[stride * bmp.PixelHeight];
        bmp.CopyPixels(px, stride, 0);
        var copy = BitmapSource.Create(bmp.PixelWidth, bmp.PixelHeight, bmp.DpiX, bmp.DpiY, bmp.Format, bmp.Palette, px, stride);
        copy.Freeze();
        return copy;
    }

    /// <summary>The best file at most <paramref name="limit"/> bytes (long.MaxValue: just the normal file).</summary>
    public static ImageFitResult Run(BitmapSource bmp, ImageFormat f, int quality, long limit)
    {
        int W = bmp.PixelWidth, H = bmp.PixelHeight;
        var plain = Output.Encode(bmp, f, quality);
        if (plain.Length <= limit) return new(plain, W, H, W, H, f, "", true, false);

        var full = Px.From(bmp);
        var atFull = Best(full, f, quality, limit, compactOnly: false);
        if (atFull.Fits) return Result(atFull, full, W, H, f);

        // Smaller pictures, in the most compact form: find the largest that fits. File size grows roughly with the
        // number of pixels, so each guess aims straight at the limit from the last measurement.
        var source = full.ToBitmap();
        double minS = Math.Min(1, MinSide / (double)Math.Min(W, H));
        double lo = 0, hi = 1, s = Math.Sqrt(limit / (double)atFull.Bytes.Length) * 0.97;
        Px? bestPx = null;
        Attempt smallest = atFull;
        for (int i = 0; i < 14; i++)
        {
            s = Math.Clamp(s, minS, 1);
            var p = full.Scale(source, s);
            var a = Best(p, f, quality, limit, compactOnly: true);
            if (a.Bytes.Length < smallest.Bytes.Length) smallest = a;
            if (a.Fits) { lo = s; bestPx = p; }
            else hi = s;
            if (lo > 0 && (hi - lo) * Math.Max(W, H) < 4) break;           // within a few pixels of the largest that fits
            if (!a.Fits && s <= minS) break;                                // can't go smaller
            double guess = s * Math.Sqrt(limit / (double)a.Bytes.Length) * (a.Fits ? 1.0 : 0.98);
            if (guess <= lo || guess >= hi) guess = lo > 0 ? (lo + hi) / 2 : hi * 0.8;
            s = guess;
        }
        if (bestPx == null) return Result(smallest, smallest.Px, W, H, f) with { Fits = false };
        // At that size, the best quality that still fits (a higher JPEG quality, or full color instead of 256).
        return Result(Best(bestPx, f, quality, limit, compactOnly: false), bestPx, W, H, f);
    }

    /// <summary>The picture with at most 256 colors: its exact colors when it has that few, otherwise the best 256.</summary>
    public static BitmapSource Reduce256(BitmapSource bmp) => Px.From(bmp).Indexed(out _);

    sealed record Attempt(byte[] Bytes, string Quality, bool Fits, Px Px);

    static ImageFitResult Result(Attempt a, Px p, int W, int H, ImageFormat f) =>
        new(a.Bytes, p.W, p.H, W, H, f, a.Quality, a.Fits, true);

    /// <summary>
    /// The best-looking encoding of these pixels that fits; when none does, the most compact one (Fits = false).
    /// compactOnly: just the most compact one (used while searching for the size).
    /// </summary>
    static Attempt Best(Px p, ImageFormat f, int quality, long limit, bool compactOnly)
    {
        if (f == ImageFormat.Jpeg)
        {
            var bmp = p.ToBitmap();
            int floorQ = Math.Min(JpegFloor, quality);
            var floor = Output.EncodeAs(bmp, f, floorQ);
            if (floor.Length > limit || compactOnly) return new(floor, $"JPEG quality {floorQ}", floor.Length <= limit, p);
            // Highest quality that fits (file size rises with quality).
            int lo = floorQ, hi = quality;
            byte[] best = floor;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                var b = Output.EncodeAs(bmp, f, mid);
                if (b.Length <= limit) { lo = mid; best = b; } else hi = mid - 1;
            }
            return new(best, lo >= quality ? "" : $"JPEG quality {lo}", true, p);
        }

        var indexed = p.Indexed(out bool exact);
        var idxBytes = Output.EncodeAs(indexed, f, 100);
        string idxQuality = exact ? "" : "256 colors";
        if (exact || compactOnly || f == ImageFormat.Gif)
            return new(idxBytes, idxQuality, idxBytes.Length <= limit, p);       // exact colors: smallest and loses nothing
        // Full color if it fits, otherwise 256 colors.
        var rgb = Output.EncodeAs(new FormatConvertedBitmap(p.ToBitmap(), PixelFormats.Bgr24, null, 0), f, 100);
        if (rgb.Length <= limit) return new(rgb, "", true, p);
        return new(idxBytes, idxQuality, idxBytes.Length <= limit, p);
    }

    /// <summary>Opaque pixels (0x00RRGGBB) of a picture.</summary>
    sealed class Px
    {
        public int W, H;
        public double DpiX = 96, DpiY = 96;
        public uint[] Data = Array.Empty<uint>();
        BitmapSource? bitmap;

        public static Px From(BitmapSource bmp)
        {
            var src = bmp.Format == PixelFormats.Bgra32 || bmp.Format == PixelFormats.Pbgra32 || bmp.Format == PixelFormats.Bgr32
                ? bmp : new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
            var p = new Px { W = bmp.PixelWidth, H = bmp.PixelHeight, DpiX = bmp.DpiX, DpiY = bmp.DpiY };
            p.Data = new uint[p.W * p.H];
            src.CopyPixels(p.Data, p.W * 4, 0);
            for (int i = 0; i < p.Data.Length; i++) p.Data[i] &= 0xFFFFFF;
            return p;
        }

        public BitmapSource ToBitmap()
        {
            if (bitmap != null) return bitmap;
            var b = BitmapSource.Create(W, H, DpiX, DpiY, PixelFormats.Bgr32, null, Data, W * 4);
            b.Freeze();
            return bitmap = b;
        }

        /// <summary>A copy <paramref name="s"/> times the size (Fant filtering, which averages pixels when shrinking).</summary>
        public Px Scale(BitmapSource source, double s)
        {
            int w = Math.Max(1, (int)Math.Round(W * s)), h = Math.Max(1, (int)Math.Round(H * s));
            if (w == W && h == H) return this;
            var t = new TransformedBitmap(source, new ScaleTransform(w / (double)W, h / (double)H));
            var p = new Px { W = t.PixelWidth, H = t.PixelHeight, DpiX = DpiX, DpiY = DpiY };
            p.Data = new uint[p.W * p.H];
            t.CopyPixels(p.Data, p.W * 4, 0);
            for (int i = 0; i < p.Data.Length; i++) p.Data[i] &= 0xFFFFFF;
            return p;
        }

        /// <summary>An 8-bit palette picture: its exact colors when there are 256 or fewer, otherwise the best 256.</summary>
        public BitmapSource Indexed(out bool exact)
        {
            var map = new Dictionary<uint, int>();
            exact = true;
            uint prev = 0xFFFFFFFF;
            foreach (uint c in Data)
            {
                if (c == prev) continue;
                prev = c;
                if (map.ContainsKey(c)) continue;
                if (map.Count == 256) { exact = false; break; }
                map[c] = map.Count;
            }
            var idx = new byte[W * H];
            uint[] palette;
            if (exact)
            {
                palette = new uint[map.Count];
                foreach (var kv in map) palette[kv.Value] = kv.Key;
                for (int i = 0; i < Data.Length; i++) idx[i] = (byte)map[Data[i]];
            }
            else
            {
                var count = new int[32768];
                var sum = new long[32768 * 3];
                foreach (uint c in Data) Quantizer.Count(c, count, sum);
                palette = Quantizer.MedianCut(count, sum, 256);
                var cache = new int[32768];
                Array.Fill(cache, -1);
                for (int i = 0; i < Data.Length; i++)
                {
                    uint c = Data[i];
                    int r = (int)(c >> 16) & 255, g = (int)(c >> 8) & 255, b = (int)c & 255;
                    int key = (r >> 3) << 10 | (g >> 3) << 5 | (b >> 3);
                    int v = cache[key];
                    if (v < 0) cache[key] = v = Quantizer.Nearest(palette, r, g, b);
                    idx[i] = (byte)v;
                }
            }
            var colors = palette.Select(c => Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c)).ToList();
            if (colors.Count == 0) colors.Add(Colors.Black);
            var bmp = BitmapSource.Create(W, H, DpiX, DpiY, PixelFormats.Indexed8, new BitmapPalette(colors), idx, W);
            bmp.Freeze();
            return bmp;
        }
    }
}

/// <summary>How a video is made to fit a size: frame rate first, picture size last.</summary>
internal static class VideoFit
{
    /// <summary>Below about this many bits per pixel per frame, screen video turns to mush (and encoders stop obeying the budget).</summary>
    public const double MinBitsPerPixel = 0.02;
    static readonly int[] Heights = { 2160, 1440, 1080, 900, 720, 540, 480, 360 };
    static readonly int[] Rates = { 30, 24, 20, 15 };

    public static int WidthFor(VideoInfo src, int h) => h >= src.Height ? src.Width : Math.Max(2, (int)Math.Round(src.Width * (double)h / src.Height / 2) * 2);
    public static double Bpp(int kbps, int w, int h, int fps) => kbps * 1000.0 / ((double)w * h * Math.Max(1, fps));

    /// <summary>
    /// Keeps the resolution as long as it can: lowers the frame rate (down to 15 fps) until each frame gets enough bits,
    /// and only then the resolution (down to 360 lines).
    /// </summary>
    public static (int h, int fps, bool lowered) Fit(VideoInfo src, int h, int fps, int videoKbps)
    {
        bool lowered = false;
        while (Bpp(videoKbps, WidthFor(src, h), h, fps) < MinBitsPerPixel)
        {
            int lowerFps = Rates.FirstOrDefault(r => r < fps);
            int lowerH = Heights.FirstOrDefault(x => x < h);
            if (lowerFps > 0) fps = lowerFps;
            else if (lowerH >= 360) h = lowerH;
            else break;
            lowered = true;
        }
        return (h, fps, lowered);
    }
}

/// <summary>What an MP4 made to fit a size ended up as.</summary>
internal sealed record Mp4FitResult(long Bytes, int Width, int Height, int Fps, int VideoKbps, int Attempts, bool Fits)
{
    public string Describe(VideoInfo src) =>
        (Width != src.Width || Height != src.Height ? $"{Width} × {Height}, " : "") + (Fps != src.Fps ? $"{Fps} fps, " : "") + SizeText.Bytes(Bytes);
}

/// <summary>Re-encodes (part of) a recording to MP4 under a file size, with Windows' own (hardware) encoder.</summary>
internal static class Mp4Fit
{
    public sealed record Plan(int Width, int Height, int Fps, int VideoKbps, int AudioKbps, bool Lowered);

    /// <summary>The bit rates, frame rate and size for a part of <paramref name="seconds"/> to fit <paramref name="limit"/> bytes.</summary>
    public static Plan MakePlan(VideoInfo src, double seconds, long limit)
    {
        double totalK = limit * 8 / 1000.0 / Math.Max(0.1, seconds) * 0.94;     // a little room for the MP4 index and rate control
        int audioK = !src.HasAudio ? 0 : totalK >= 4000 ? 160 : totalK >= 1200 ? 128 : 96;   // the AAC encoder's own steps
        int videoK = (int)Math.Max(50, totalK - audioK);
        var (h, fps, lowered) = VideoFit.Fit(src, src.Height, src.Fps, videoK);
        return new Plan(VideoFit.WidthFor(src, h), h, fps, videoK, audioK, lowered);
    }

    public static async Task<Mp4FitResult> RunAsync(string src, string dst, TimeSpan start, TimeSpan end, VideoInfo info, long limit,
                                                    Action<double>? progress, Action<string>? status, CancellationToken ct)
    {
        double secs = Math.Max(0.1, (end - start).TotalSeconds);
        var plan = MakePlan(info, secs, limit);
        string dir = Path.GetDirectoryName(Path.GetFullPath(dst))!;
        string tmpName = Path.GetFileNameWithoutExtension(dst) + ".part.mp4";
        string tmp = Path.Combine(dir, tmpName);
        const int MaxAttempts = 4;
        int attempt = 0;
        long size = 0;
        try
        {
            var srcFile = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(src));
            var folder = await StorageFolder.GetFolderFromPathAsync(dir);
            while (true)
            {
                attempt++;
                status?.Invoke(attempt == 1
                    ? $"Making it fit {SizeText.Bytes(limit)}: {plan.Width} × {plan.Height}, {plan.Fps} fps…"
                    : $"It came out at {SizeText.Bytes(size)}: trying a lower bit rate ({plan.Width} × {plan.Height}, {plan.Fps} fps, try {attempt})…");
                var dstFile = await folder.CreateFileAsync(tmpName, CreationCollisionOption.ReplaceExisting);
                int a = attempt;
                await TranscodeAsync(srcFile, dstFile, start, end, plan, p => progress?.Invoke(Math.Min(1, ((a - 1) + p) / Math.Max(a, 1.0))), ct);
                size = new FileInfo(tmp).Length;
                Log.Write($"MP4 fit try {attempt}: {plan.Width}x{plan.Height} {plan.Fps}fps video {plan.VideoKbps}k audio {plan.AudioKbps}k -> {size / 1024} KB (limit {limit / 1024} KB)");
                if (size <= limit || attempt >= MaxAttempts) break;
                // Over: scale the video's share of the file down to what's left after the sound, with some margin.
                double audioBytes = plan.AudioKbps * 1000.0 / 8 * secs;
                double ratio = (limit * 0.97 - audioBytes) / Math.Max(1, size - audioBytes);
                int k = (int)Math.Max(30, plan.VideoKbps * Math.Min(0.92, ratio * 0.95));
                var (h, fps, lowered) = VideoFit.Fit(info, plan.Height, plan.Fps, k);
                plan = plan with { VideoKbps = k, Height = h, Width = VideoFit.WidthFor(info, h), Fps = fps, Lowered = plan.Lowered || lowered };
            }
            File.Move(tmp, dst, true);
            return new Mp4FitResult(size, plan.Width, plan.Height, plan.Fps, plan.VideoKbps, attempt, size <= limit);
        }
        finally { try { File.Delete(tmp); } catch { } }
    }

    static async Task TranscodeAsync(StorageFile src, StorageFile dst, TimeSpan start, TimeSpan end, Plan plan, Action<double> progress, CancellationToken ct)
    {
        var from = await MediaEncodingProfile.CreateFromFileAsync(src);
        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
        var v = from.Video;
        v.Width = (uint)plan.Width;
        v.Height = (uint)plan.Height;
        v.Bitrate = (uint)(plan.VideoKbps * 1000);
        v.FrameRate.Numerator = (uint)plan.Fps;
        v.FrameRate.Denominator = 1;
        v.PixelAspectRatio.Numerator = 1;
        v.PixelAspectRatio.Denominator = 1;
        profile.Video = v;
        profile.Audio = from.Audio == null || plan.AudioKbps <= 0 ? null : AudioEncodingProperties.CreateAac(AudioCapture.Rate, 2, (uint)(plan.AudioKbps * 1000));
        var t = new MediaTranscoder { HardwareAccelerationEnabled = true };
        if (start > TimeSpan.Zero) t.TrimStartTime = start;
        if (end > start) t.TrimStopTime = end;
        var prep = await t.PrepareFileTranscodeAsync(src, dst, profile);
        if (!prep.CanTranscode) throw new InvalidOperationException($"Windows couldn't re-encode this video ({prep.FailureReason}).");
        var op = prep.TranscodeAsync();
        op.Progress = (_, pct) => progress(pct / 100.0);
        using (ct.Register(() => { try { op.Cancel(); } catch { } }))
        {
            try { await op; }
            catch when (ct.IsCancellationRequested) { }
        }
        ct.ThrowIfCancellationRequested();
    }
}
