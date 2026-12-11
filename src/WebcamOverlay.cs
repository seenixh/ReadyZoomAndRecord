using System;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using static ReadyZoom.Native;

namespace ReadyZoom;

/// <summary>
/// The webcam in a round window in a corner of the area being recorded, so it is part of the video (drag it anywhere).
/// The camera is on only while this window is open: from just before recording starts until it stops.
/// </summary>
internal sealed class WebcamOverlay : Window
{
    MediaCapture? capture;
    MediaFrameReader? reader;
    WriteableBitmap? picture;
    readonly ImageBrush brush = new() { Stretch = Stretch.UniformToFill, RelativeTransform = new ScaleTransform(-1, 1, 0.5, 0.5) };   // a mirror, as in video calls
    int pending;
    bool closed;

    /// <summary>The share of the recorded area's shorter side the circle takes, for Small, Medium and Large.</summary>
    static readonly double[] Sizes = { 0.18, 0.25, 0.33 };

    /// <summary>Opens the camera and shows it in the area's bottom-right corner. Null (after <paramref name="failed"/>) when there is no camera or it can't be used.</summary>
    public static async Task<WebcamOverlay?> OpenAsync(RECT area, double scale, int size, Action<string> failed)
    {
        var w = new WebcamOverlay(area, scale, size);
        try
        {
            string? problem = await w.StartAsync();
            if (problem != null) { Log.Write("Webcam: " + problem); await w.StopAsync(); w.Close(); failed(problem); return null; }
            w.Show();
            return w;
        }
        catch (Exception ex)
        {
            Log.Error("webcam", ex);
            await w.StopAsync();         // a window never shown has no Closed event to do it
            w.Close();
            failed(ex is UnauthorizedAccessException
                ? "Windows doesn't let desktop apps use the camera. Turn it on in Settings › Privacy & security › Camera."
                : "The webcam couldn't be started: " + ex.Message);
            return null;
        }
    }

    WebcamOverlay(RECT area, double scale, int size)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Title = "Ready Zoom and Record webcam";
        Cursor = System.Windows.Input.Cursors.SizeAll;
        ToolTip = "Your webcam, recorded with the screen. Drag it anywhere.";

        int px = (int)Math.Clamp(Math.Min(area.Width, area.Height) * Sizes[Math.Clamp(size, 0, Sizes.Length - 1)], 100, 480);
        int margin = (int)(24 * scale);
        double dip = px / scale;
        Width = Height = dip;
        var circle = new Ellipse
        {
            Fill = brush, Stroke = Brushes.White, StrokeThickness = 3,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 12, ShadowDepth = 2, Opacity = 0.5 },
            Margin = new Thickness(6),
        };
        var back = new Ellipse { Fill = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x24)), Margin = new Thickness(6) };
        var root = new System.Windows.Controls.Grid();
        root.Children.Add(back);
        root.Children.Add(circle);
        Content = root;
        MouseLeftButtonDown += (_, _) => { try { DragMove(); } catch { } };

        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            // Never takes the focus, but is recorded (unlike the recording bar).
            AddExStyle(h, WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
            SetDwmInt(h, DWMWA_TRANSITIONS_FORCEDISABLED, 1);
            SetWindowPos(h, HWND_TOPMOST, area.Right - px - margin, area.Bottom - px - margin, px, px, SWP_NOACTIVATE);
        };
        Closed += (_, _) => { closed = true; _ = StopAsync(); };
    }

    /// <summary>Null when the camera is running, else why not.</summary>
    async Task<string?> StartAsync()
    {
        var groups = await MediaFrameSourceGroup.FindAllAsync();
        var pick = groups
            .Select(g => (group: g, info: g.SourceInfos.FirstOrDefault(i => i.SourceKind == MediaFrameSourceKind.Color && i.MediaStreamType is MediaStreamType.VideoRecord or MediaStreamType.VideoPreview)))
            .FirstOrDefault(x => x.info != null);
        if (pick.group == null) return "No webcam found.";

        capture = new MediaCapture();
        try
        {
            await capture.InitializeAsync(new MediaCaptureInitializationSettings
            {
                SourceGroup = pick.group, SharingMode = MediaCaptureSharingMode.ExclusiveControl,
                MemoryPreference = MediaCaptureMemoryPreference.Cpu, StreamingCaptureMode = StreamingCaptureMode.Video,
            });
        }
        catch (Exception ex) when (ex is not UnauthorizedAccessException)
        {
            // Another app has the camera: watch along with it.
            capture.Dispose();
            capture = new MediaCapture();
            await capture.InitializeAsync(new MediaCaptureInitializationSettings
            {
                SourceGroup = pick.group, SharingMode = MediaCaptureSharingMode.SharedReadOnly,
                MemoryPreference = MediaCaptureMemoryPreference.Cpu, StreamingCaptureMode = StreamingCaptureMode.Video,
            });
        }
        var source = capture.FrameSources[pick.info!.Id];
        // About 720p is plenty for a small circle (and keeps the work down); only possible with the camera to ourselves.
        try
        {
            var format = source.SupportedFormats
                .Where(f => f.VideoFormat.Width >= 320 && f.VideoFormat.Width <= 1280)
                .OrderBy(f => Math.Abs((int)f.VideoFormat.Width - 960))
                .ThenByDescending(f => f.FrameRate.Denominator == 0 ? 0 : f.FrameRate.Numerator / (double)f.FrameRate.Denominator)
                .FirstOrDefault();
            if (format != null) await source.SetFormatAsync(format);
        }
        catch (Exception ex) { Log.Write("webcam: keeping the camera's format (" + ex.Message + ")"); }

        reader = await capture.CreateFrameReaderAsync(source);
        reader.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime;
        reader.FrameArrived += OnFrame;
        var status = await reader.StartAsync();
        if (status != MediaFrameReaderStartStatus.Success) return $"The webcam couldn't be started ({status}).";
        Log.Write($"Webcam on: {pick.group.DisplayName}");
        return null;
    }

    void OnFrame(MediaFrameReader sender, MediaFrameArrivedEventArgs args)
    {
        if (Interlocked.Exchange(ref pending, 1) == 1) return;        // the last one isn't on screen yet: skip this one
        bool posted = false;
        try
        {
            using var frame = sender.TryAcquireLatestFrame();
            var sb = frame?.VideoMediaFrame?.SoftwareBitmap;
            if (sb == null) return;
            using var bgra = Windows.Graphics.Imaging.SoftwareBitmap.Convert(sb, Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Ignore);
            int w = bgra.PixelWidth, h = bgra.PixelHeight;
            var bytes = new byte[w * h * 4];
            bgra.CopyToBuffer(bytes.AsBuffer());
            posted = true;
            Dispatcher.BeginInvoke(() =>
            {
                try
                {
                    if (closed) return;
                    if (picture == null || picture.PixelWidth != w || picture.PixelHeight != h)
                    {
                        picture = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr32, null);
                        brush.ImageSource = picture;
                    }
                    picture.WritePixels(new Int32Rect(0, 0, w, h), bytes, w * 4, 0);
                }
                finally { Volatile.Write(ref pending, 0); }
            });
        }
        catch (Exception ex) { Log.Error("webcam frame", ex); }
        finally { if (!posted) Volatile.Write(ref pending, 0); }
    }

    async Task StopAsync()
    {
        try
        {
            if (reader != null)
            {
                reader.FrameArrived -= OnFrame;
                await reader.StopAsync();
                reader.Dispose();
                reader = null;
            }
        }
        catch (Exception ex) { Log.Error("webcam stop", ex); }
        capture?.Dispose();
        capture = null;
    }
}
