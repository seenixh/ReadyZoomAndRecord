using System;
using System.IO;
using System.Linq;
using System.Threading;
using static ReadyZoom.Native;

namespace ReadyZoom;

/// <summary>
/// Testing aids that run without the tray app (and without its single-instance lock):
///   ReadyZoomAndRecord.exe --test-record seconds file.mp4 [region|screen|window] [mic] [nosound]
///   ReadyZoomAndRecord.exe --test-scroll x y w h file.png      (scrolling capture of a screen area)
/// Each writes a one-line result to "file.txt".
/// </summary>
internal static partial class TestHarness
{
    public static int Run(string[] args)
    {
        string report = args.Length > 2 ? args[^1] : Path.Combine(Path.GetTempPath(), "readyzoom-test");
        try
        {
            return args[0] switch
            {
                "--test-record" => Record(args),
                "--test-trim" => Trim(args),
                "--test-ocr" => Ocr(args),
                "--test-private" => Private(args),
                "--test-join" => Join(args),
                "--test-joinmany" => JoinMany(args),
                "--test-frame" => FrameAt(args),
                "--test-edits" => Edits(args),
                "--test-mic" => Mic(args),
                "--test-icons" => DesktopIconsTest(args),
                "--test-scroll" => Scroll(args),
                "--test-winsnap" => WinSnap(args),
                "--test-gif" => Gif(args),
                "--test-webm" => Webm(args),
                "--test-editors" => Editors(args),
                "--test-update" => Update(args),
                "--test-fitimage" => FitImage(args),
                "--test-fitmp4" => FitMp4(args),
                "--test-player" => Player(args),
                "--test-fitgif" => FitGif(args),
                "--test-delay" => DelayTest(args),
                "--test-logs" => LogsTest(args),
                "--test-viewer" => ViewerTest(args),
                _ => 2,
            };
        }
        catch (Exception ex)
        {
            Write(args.Length > 2 ? args[2] : report, "error: " + ex);
            return 1;
        }
    }

    static void Write(string path, string text)
    {
        try { File.WriteAllText(path + ".txt", text); } catch { }
        Log.Write("test: " + text);
    }

    // --test-trim in.mp4 out.mp4 startSeconds endSeconds
    static int Trim(string[] args)
    {
        string src = args[1], dst = args[2];
        double start = double.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture);
        double end = double.Parse(args[4], System.Globalization.CultureInfo.InvariantCulture);
        var t = System.Threading.Tasks.Task.Run(async () =>
        {
            var sf = await Windows.Storage.StorageFile.GetFileFromPathAsync(src);
            var props = await sf.Properties.GetVideoPropertiesAsync();
            var folder = await Windows.Storage.StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(dst)!);
            var df = await folder.CreateFileAsync(Path.GetFileName(dst), Windows.Storage.CreationCollisionOption.ReplaceExisting);
            await VideoTrim.RunAsync(sf, df, TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(end), null);
            return $"ok source {props.Duration.TotalSeconds:0.00}s";
        });
        string r = t.GetAwaiter().GetResult() + "; " + SourceFree(src);
        Write(dst, r);
        return r.StartsWith("ok") ? 0 : 1;
    }

    /// <summary>
    /// Whether nothing holds <paramref name="path"/> open any more (what deleting the temporary recording needs),
    /// checked for 3 seconds without forcing a garbage collection.
    /// </summary>
    static string SourceFree(string path) => SourceFreeAsync(path).GetAwaiter().GetResult();

    static async System.Threading.Tasks.Task<string> SourceFreeAsync(string path, double seconds = 3)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            try
            {
                using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                return $"source free after {sw.Elapsed.TotalSeconds:0.0}s";
            }
            catch (IOException) when (sw.Elapsed.TotalSeconds < seconds) { await System.Threading.Tasks.Task.Delay(250); }
            catch (IOException) { return $"source still open after {seconds:0}s"; }
        }
    }

    // --test-player in.mp4 out.mp4 limitMB fit|reader|storage|copy: like the recording window. A player has the video
    // open (paused), then it is re-encoded to fit (or only read, or copied), the window closes, and the source is
    // checked for 10 s and again after a garbage collection. With "fit" Windows' transcoder holds the source until
    // the collection, which is why TempRecordings.Remove collects before giving up.
    static int Player(string[] args)
    {
        string result = "error: nothing ran";
        var th = new Thread(() =>
        {
            var d = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(d));
            d.BeginInvoke(async () =>
            {
                try
                {
                    var player = new System.Windows.Controls.MediaElement
                    {
                        LoadedBehavior = System.Windows.Controls.MediaState.Manual, UnloadedBehavior = System.Windows.Controls.MediaState.Manual,
                        ScrubbingEnabled = true,
                    };
                    var w = new System.Windows.Window
                    {
                        Width = 320, Height = 200, Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false,
                        WindowStyle = System.Windows.WindowStyle.None, Content = player,
                    };
                    w.Closed += (_, _) => player.Close();
                    w.Show();
                    var opened = new System.Threading.Tasks.TaskCompletionSource();
                    player.MediaOpened += (_, _) => { player.Pause(); player.Position = TimeSpan.Zero; opened.TrySetResult(); };
                    player.MediaFailed += (_, e) => opened.TrySetException(e.ErrorException);
                    player.Source = new Uri(args[1]);
                    player.Play();
                    await opened.Task;
                    await System.Threading.Tasks.Task.Delay(500);
                    switch (args[4])
                    {
                        case "fit":            // the length read as the recording window does: from the player
                            var info = new VideoInfo(1280, 720, 60, true, player.NaturalDuration.TimeSpan);
                            await Mp4Fit.RunAsync(args[1], args[2], TimeSpan.Zero, info.Duration, info, (long)(D(args[3]) * 1024 * 1024), null, null, default);
                            break;
                        case "reader":         // only Media Foundation's source reader
                            using (var r = new MfReader(args[1])) { _ = r.Duration; }
                            break;
                        case "storage":        // only a StorageFile and its stream
                            var sf = await Windows.Storage.StorageFile.GetFileFromPathAsync(args[1]);
                            using (var s = await sf.OpenReadAsync()) { await Windows.Media.MediaProperties.MediaEncodingProfile.CreateFromStreamAsync(s); }
                            break;
                        default: File.Copy(args[1], args[2], true); break;
                    }
                    w.Close();
                    string before = await SourceFreeAsync(args[1], 10);
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    string after = await SourceFreeAsync(args[1]);
                    result = $"ok {args[4]}: {before}; after a garbage collection: {after}";
                }
                catch (Exception ex) { result = "error: " + ex; }
                finally { d.InvokeShutdown(); }
            });
            System.Windows.Threading.Dispatcher.Run();
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Write(args[2], result);
        return result.StartsWith("ok") ? 0 : 1;
    }

    // --test-ocr picture.png out.txt
    static int Ocr(string[] args)
    {
        var bmp = new System.Windows.Media.Imaging.BitmapImage();
        bmp.BeginInit();
        bmp.UriSource = new Uri(args[1]);
        bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
        bmp.EndInit();
        bmp.Freeze();
        string? text = System.Threading.Tasks.Task.Run(() => Output.RecognizeTextAsync(bmp)).GetAwaiter().GetResult();
        Write(args[2], text ?? "(no OCR engine)");
        return text == null ? 1 : 0;
    }

    // --test-mic seconds out : the microphone's loudest level each 100 ms (as the level meter reads it)
    static int Mic(string[] args)
    {
        int secs = int.Parse(args[1]);
        using var cap = new AudioCapture(false);
        var levels = new System.Collections.Generic.List<string>();
        float max = 0;
        for (int i = 0; i < secs * 10; i++)
        {
            Thread.Sleep(100);
            float p = cap.TakePeak();
            max = Math.Max(max, p);
            levels.Add(p <= 0 ? "-inf" : (20 * Math.Log10(p)).ToString("0"));
        }
        Write(args[2], (cap.Error ?? "ok") + $" max {(max <= 0 ? "-inf" : (20 * Math.Log10(max)).ToString("0.0"))} dB: " + string.Join(" ", levels));
        return cap.Error == null ? 0 : 1;
    }

    // --test-join in.mp4 out.mp4 a1 b1 [a2 b2 ...] : keeps [a1,b1], [a2,b2], … (seconds) joined into out.mp4
    static int Join(string[] args)
    {
        var parts = new System.Collections.Generic.List<(TimeSpan, TimeSpan)>();
        for (int i = 3; i + 1 < args.Length; i += 2)
            parts.Add((TimeSpan.FromSeconds(double.Parse(args[i], System.Globalization.CultureInfo.InvariantCulture)),
                       TimeSpan.FromSeconds(double.Parse(args[i + 1], System.Globalization.CultureInfo.InvariantCulture))));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        System.Threading.Tasks.Task.Run(() => VideoJoin.RunAsync(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]), parts, null)).GetAwaiter().GetResult();
        using var r = new MfReader(args[2]);
        Write(args[2], $"ok {r.Duration.TotalSeconds:0.000} s, {new FileInfo(args[2]).Length} bytes, {sw.ElapsedMilliseconds} ms");
        return 0;
    }

    // --test-edits in.mp4 out.mp4 [start end] : makes the video again with a text, an arrow, a box, a blur and a zoom
    // (text and arrow 0.2–1.6 s, box 0.4–2 s, blur all along, zoom 0.8–2.4 s on the top-left quarter)
    static int Edits(string[] args)
    {
        string src = Path.GetFullPath(args[1]), dst = Path.GetFullPath(args[2]);
        double start = args.Length > 4 ? D(args[3]) : 0;
        int w, h; TimeSpan len;
        using (var r = new MfReader(src)) { w = r.Width; h = r.Height; len = r.Duration; }
        double end = args.Length > 4 ? D(args[4]) : len.TotalSeconds;
        var red = Annotator.Palette[0];
        var edits = new System.Collections.Generic.List<VideoEdit>
        {
            new() { Kind = EditKind.Text, A = 0.2, B = 1.6, P = new System.Windows.Point(w * 0.1, h * 0.1), Text = "Click here", Color = red, Size = EditPaint.DefaultTextSize(h) },
            new() { Kind = EditKind.Arrow, A = 0.2, B = 1.6, P = new System.Windows.Point(w * 0.2, h * 0.3), Q = new System.Windows.Point(w * 0.35, h * 0.45), Color = Annotator.Palette[2] },
            new() { Kind = EditKind.Box, A = 0.4, B = 2.0, P = new System.Windows.Point(w * 0.5, h * 0.5), Q = new System.Windows.Point(w * 0.8, h * 0.7), Color = Annotator.Palette[4] },
            new() { Kind = EditKind.Blur, A = 0, B = 1e6, P = new System.Windows.Point(w * 0.55, h * 0.1), Q = new System.Windows.Point(w * 0.9, h * 0.3) },
            new() { Kind = EditKind.Zoom, A = 0.8, B = 2.4, P = new System.Windows.Point(0, 0), Q = new System.Windows.Point(w / 2.0, h / 2.0) },
        };
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var task = VideoEditRender.RunAsync(src, TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(end), 60, Recorder.Bitrate(w, h, 60, RecordQuality.High), edits, dst, null);
        // The drawing happened on this thread; the frames are made on another: wait while letting this one run.
        var frame = new System.Windows.Threading.DispatcherFrame();
        task.ContinueWith(_ => frame.Continue = false);
        System.Windows.Threading.Dispatcher.PushFrame(frame);
        task.GetAwaiter().GetResult();
        using var o = new MfReader(dst);
        bool sound;
        using (var a = new MfAudioReader(dst)) sound = a.HasAudio;
        Write(dst, $"ok {o.Width}x{o.Height} {o.Duration.TotalSeconds:0.000} s, sound {sound}, {new FileInfo(dst).Length / 1024} KB, {sw.Elapsed.TotalSeconds:0.00} s");
        return 0;
    }

    // --test-frame in.mp4 seconds out.png : saves the first frame at or after the time as a picture
    static int FrameAt(string[] args)
    {
        using var r = new MfReader(args[1]);
        var want = TimeSpan.FromSeconds(double.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture));
        r.Seek(want);             // lands on the key frame before it: read on from there
        TimeSpan t;
        do { if (!r.Next(out t)) { Write(args[3], "no frame"); return 1; } } while (t < want - TimeSpan.FromMilliseconds(5));
        var px = new uint[r.Width * r.Height];
        r.Frame(px);
        var bmp = System.Windows.Media.Imaging.BitmapSource.Create(r.Width, r.Height, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null, px, r.Width * 4);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using (var f = File.Create(args[3])) enc.Save(f);
        Write(args[3], $"ok {r.Width}x{r.Height} at {t.TotalSeconds:0.000} s of {r.Duration.TotalSeconds:0.000} s");
        return 0;
    }

    // --test-joinmany out.mp4 in1.mp4 a1 b1 [in2.mp4 a2 b2 ...] : keeps [a1,b1] of in1, then [a2,b2] of in2, … joined into out.mp4
    static int JoinMany(string[] args)
    {
        var parts = new System.Collections.Generic.List<(string, TimeSpan, TimeSpan)>();
        for (int i = 2; i + 2 < args.Length; i += 3)
            parts.Add((Path.GetFullPath(args[i]),
                       TimeSpan.FromSeconds(double.Parse(args[i + 1], System.Globalization.CultureInfo.InvariantCulture)),
                       TimeSpan.FromSeconds(double.Parse(args[i + 2], System.Globalization.CultureInfo.InvariantCulture))));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        System.Threading.Tasks.Task.Run(() => VideoJoin.RunAsync(parts, Path.GetFullPath(args[1]), null)).GetAwaiter().GetResult();
        using var r = new MfReader(args[1]);
        Write(args[1], $"ok {r.Width}x{r.Height} {r.Duration.TotalSeconds:0.000} s, {new FileInfo(args[1]).Length} bytes, {sw.ElapsedMilliseconds} ms");
        return 0;
    }

    // --test-icons out : reads the screen with the desktop icons shown, hidden (as a capture does) and shown again, and
    // reports the pixels that changed. Hides the icons for a moment. With "crops" it also saves the changed area as
    // out-shown.png and out-hidden.png.
    static int DesktopIconsTest(string[] args)
    {
        var vr = ScreenGrab.VirtualScreen;
        bool before = DesktopIcons.Showing;
        var a = Capture.Screen(vr);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Capture b; long hideMs; bool during;
        using (DesktopIcons.Hide(true)) { hideMs = sw.ElapsedMilliseconds; b = Capture.Screen(vr); during = DesktopIcons.Showing; }
        Thread.Sleep(500);
        bool after = DesktopIcons.Showing;
        var c = Capture.Screen(vr);
        var (n, box) = Changed(a, b);
        var (n2, _) = Changed(a, c);
        if (args.Length > 2 && args[2] == "crops" && n > 0)
        {
            Save(a.Bitmap, box, args[1] + "-shown.png");
            Save(b.Bitmap, box, args[1] + "-hidden.png");
        }
        Write(args[1], $"showing before {before}, while hidden {during}, after {after}; hiding took {hideMs} ms\n" +
                       $"shown vs hidden: {n} px changed in {box.Left},{box.Top} {box.Width}x{box.Height}\nshown vs shown again: {n2} px changed");
        return before == after && !during ? 0 : 1;

        static (int, RECT) Changed(Capture x, Capture y)
        {
            int n = 0, l = int.MaxValue, t = int.MaxValue, r = -1, btm = -1;
            for (int yy = 0; yy < x.Height; yy++)
                for (int xx = 0; xx < x.Width; xx++)
                    if (x.PixelAt(xx, yy) != y.PixelAt(xx, yy)) { n++; l = Math.Min(l, xx); t = Math.Min(t, yy); r = Math.Max(r, xx); btm = Math.Max(btm, yy); }
            return n == 0 ? (0, new RECT(0, 0, 0, 0)) : (n, new RECT(l, t, r + 1, btm + 1));
        }
        static void Save(System.Windows.Media.Imaging.BitmapSource src, RECT r, string path)
        {
            var crop = new System.Windows.Media.Imaging.CroppedBitmap(src, new System.Windows.Int32Rect(r.Left, r.Top, r.Width, r.Height));
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(crop));
            using var f = File.Create(path);
            enc.Save(f);
        }
    }

    // --test-private picture.png out : the areas "Hide personal details" would pixelate, one per line
    static int Private(string[] args)
    {
        var bmp = new System.Windows.Media.Imaging.BitmapImage();
        bmp.BeginInit();
        bmp.UriSource = new Uri(args[1]);
        bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
        bmp.EndInit();
        bmp.Freeze();
        var found = System.Threading.Tasks.Task.Run(() => PersonalDetails.FindAsync(bmp)).GetAwaiter().GetResult();
        Write(args[2], found == null ? "(no OCR engine)"
            : string.Join(Environment.NewLine, found.Select(f => $"{f.Kind} {f.Area.X:0},{f.Area.Y:0},{f.Area.Width:0},{f.Area.Height:0}")));
        return found == null ? 1 : 0;
    }

    // --test-scroll out.png : opens its own long, scrollable window with a fixed header, scrolled halfway down, and captures it.
    static int Scroll(string[] args)
    {
        string outPath = args[1];
        var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        int code = 1;
        app.Startup += async (_, _) =>
        {
            try
            {
                var list = new System.Windows.Controls.StackPanel();
                for (int i = 1; i <= 160; i++)
                {
                    var c = System.Windows.Media.Color.FromRgb((byte)(40 + i * 37 % 200), (byte)(60 + i * 53 % 180), (byte)(80 + i * 71 % 160));
                    list.Children.Add(new System.Windows.Controls.Border
                    {
                        Height = 34, Background = new System.Windows.Media.SolidColorBrush(i % 2 == 0 ? System.Windows.Media.Colors.White : System.Windows.Media.Color.FromRgb(0xF2, 0xF4, 0xF8)),
                        Child = new System.Windows.Controls.TextBlock { Text = $"Row {i}  —  the quick brown fox jumps over the lazy dog {i * 7919 % 1000}", FontSize = 16, Margin = new System.Windows.Thickness(12, 6, 0, 0),
                            Foreground = new System.Windows.Media.SolidColorBrush(c) },
                    });
                }
                var sv = new System.Windows.Controls.ScrollViewer { Content = list, VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Visible };
                var dock = new System.Windows.Controls.DockPanel();
                var header = new System.Windows.Controls.Border { Height = 48, Background = System.Windows.Media.Brushes.SteelBlue,
                    Child = new System.Windows.Controls.TextBlock { Text = "Fixed header (should appear once)", Foreground = System.Windows.Media.Brushes.White, FontSize = 18, Margin = new System.Windows.Thickness(12) } };
                System.Windows.Controls.DockPanel.SetDock(header, System.Windows.Controls.Dock.Top);
                dock.Children.Add(header);
                dock.Children.Add(sv);
                var w = new System.Windows.Window { Title = "Ready Zoom and Record scroll test", Width = 700, Height = 520, Content = dock, Topmost = true, WindowStartupLocation = System.Windows.WindowStartupLocation.CenterScreen };
                w.Show();
                w.Activate();
                await System.Threading.Tasks.Task.Delay(300);
                sv.ScrollToVerticalOffset(sv.ScrollableHeight / 2);     // so the capture has to go back to the top first
                await System.Threading.Tasks.Task.Delay(300);
                var h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
                GetClientRect(h, out var cr);
                var tl = new POINT(0, 0);
                ClientToScreen(h, ref tl);
                var area = new RECT(tl.X, tl.Y, tl.X + cr.Width, tl.Y + cr.Height);
                var bmp = await ScrollCapture.RunAsync(area, h, null, true, 20000);
                w.Close();
                if (bmp != null)
                {
                    Output.Write(bmp, outPath, ImageFormat.Png, 100);
                    Write(outPath, $"ok {bmp.PixelWidth}x{bmp.PixelHeight} from a {area.Width}x{area.Height} window");
                    code = 0;
                }
                else Write(outPath, "no picture");
            }
            catch (Exception ex) { Write(outPath, "error: " + ex); }
            app.Shutdown();
        };
        app.Run();
        return code;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd, ref POINT p);

    // --test-winsnap out.png : the second window in the Alt+Tab order, through Windows Graphics Capture.
    static int WinSnap(string[] args)
    {
        var wins = ScreenGrab.Windows(true);
        var w = wins.FirstOrDefault(x => !x.Minimized);
        if (w == null) { Write(args[1], "no windows"); return 1; }
        var bmp = System.Threading.Tasks.Task.Run(() => ScreenGrab.WindowSnapshotAsync(w.Hwnd, false)).GetAwaiter().GetResult();
        if (bmp == null) { Write(args[1], $"snapshot failed for '{w.Title}'"); return 1; }
        Output.Write(bmp, args[1], ImageFormat.Png, 100);
        Write(args[1], $"ok '{w.Title}' {bmp.PixelWidth}x{bmp.PixelHeight} (window list has {wins.Count})");
        return 0;
    }

    static double D(string s) => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture);

    // --test-gif in.mp4 out.gif fps width colors dither(0/1) speed start end
    static int Gif(string[] args)
    {
        var o = new GifOptions { Fps = int.Parse(args[3]), Width = int.Parse(args[4]), Colors = int.Parse(args[5]), Dither = args[6] == "1", Speed = D(args[7]) };
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int frames = GifExport.RunAsync(args[1], args[2], TimeSpan.FromSeconds(D(args[8])), TimeSpan.FromSeconds(D(args[9])), o, null, default).GetAwaiter().GetResult();
        Write(args[2], $"ok {frames} frames, {new FileInfo(args[2]).Length / 1024} KB, {sw.Elapsed.TotalSeconds:0.0}s");
        return 0;
    }

    // --test-webm in.mp4 out.webm height kbps targetMB audio(0/1) codec gpu(0/1) speed start end
    static int Webm(string[] args)
    {
        string? ff = Ffmpeg.Find(new AppSettings());
        if (ff == null) { Write(args[2], "no ffmpeg"); return 1; }
        var o = new WebmOptions { Height = int.Parse(args[3]), BitrateKbps = int.Parse(args[4]), TargetMB = D(args[5]), Audio = args[6] == "1", Codec = args[7], Gpu = args[8] == "1", PlaybackSpeed = D(args[9]) };
        if (o.Gpu && !Ffmpeg.QsvWorks(ff)) { Write(args[2], "quick sync not available"); return 1; }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        double last = 0;
        VideoInfo info;
        using (var r = new MfReader(args[1])) info = new VideoInfo(r.Width, r.Height, 60, true, r.Duration);
        var res = WebmExport.RunAsync(ff, args[1], args[2], TimeSpan.FromSeconds(D(args[10])), TimeSpan.FromSeconds(D(args[11])), info, o, v => last = v, null, default).GetAwaiter().GetResult();
        Write(args[2], $"ok {res.Bytes / 1024} KB, {res.Width}x{res.Height} {res.Fps}fps {res.VideoKbps}k, {res.Attempts} tries, {sw.Elapsed.TotalSeconds:0.0}s, progress {last:0.00}");
        return 0;
    }

    // --test-fitimage in.png out.(png|jpg|bmp|tif|gif) limitKB [jpegQuality]
    static int FitImage(string[] args)
    {
        var bmp = new System.Windows.Media.Imaging.BitmapImage();
        bmp.BeginInit();
        bmp.UriSource = new Uri(Path.GetFullPath(args[1]));
        bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
        bmp.EndInit();
        bmp.Freeze();
        var fmt = Path.GetExtension(args[2]).ToLowerInvariant() switch
        {
            ".jpg" => ImageFormat.Jpeg, ".bmp" => ImageFormat.Bmp, ".tif" => ImageFormat.Tiff, ".gif" => ImageFormat.Gif, _ => ImageFormat.Png,
        };
        int q = args.Length > 4 ? int.Parse(args[4]) : 92;
        long limit = (long)(D(args[3]) * 1024);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        long plain = Output.Encode(bmp, fmt, q).Length;
        var r = ImageFit.Run(bmp, fmt, q, limit);
        File.WriteAllBytes(args[2], r.Bytes);
        Write(args[2], $"{(r.Fits ? "ok" : "over")} {fmt} plain {plain / 1024} KB -> {r.Bytes.Length / 1024} KB (limit {limit / 1024} KB): " +
                       $"{r.Width}x{r.Height} of {r.SourceWidth}x{r.SourceHeight} '{r.Quality}' changed={r.Changed}, {sw.Elapsed.TotalSeconds:0.00}s");
        return r.Fits ? 0 : 1;
    }

    // --test-fitmp4 in.mp4 out.mp4 limitMB start end fps
    static int FitMp4(string[] args)
    {
        VideoInfo info;
        using (var r = new MfReader(args[1])) info = new VideoInfo(r.Width, r.Height, args.Length > 6 ? int.Parse(args[6]) : 60, true, r.Duration);
        long limit = (long)(D(args[3]) * 1024 * 1024);
        var start = TimeSpan.FromSeconds(D(args[4]));
        var end = D(args[5]) > 0 ? TimeSpan.FromSeconds(D(args[5])) : info.Duration;
        var plan = Mp4Fit.MakePlan(info, (end - start).TotalSeconds, limit);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        double last = 0;
        var lines = new System.Collections.Generic.List<string>();
        var res = Mp4Fit.RunAsync(args[1], args[2], start, end, info, limit, v => last = v, m => lines.Add(m), default).GetAwaiter().GetResult();
        string free = SourceFree(args[1]);
        string got;
        using (var r = new MfReader(args[2]))
        {
            int frames = 0;
            while (r.Next(out _)) frames++;
            got = $"file {r.Width}x{r.Height} {r.Duration.TotalSeconds:0.00}s {frames} frames";
        }
        Write(args[2], $"{(res.Fits ? "ok" : "over")} {res.Bytes / 1024} KB of {limit / 1024} KB: plan {plan.Width}x{plan.Height} {plan.Fps}fps {plan.VideoKbps}k+{plan.AudioKbps}k; " +
                       $"result {res.Width}x{res.Height} {res.Fps}fps {res.VideoKbps}k in {res.Attempts} tries, {sw.Elapsed.TotalSeconds:0.0}s, progress {last:0.00}; {got}; {free}" +
                       Environment.NewLine + string.Join(Environment.NewLine, lines));
        return res.Fits ? 0 : 1;
    }

    // --test-fitgif in.mp4 out.gif limitMB fps width start end
    static int FitGif(string[] args)
    {
        var o = new GifOptions { Fps = int.Parse(args[4]), Width = int.Parse(args[5]), TargetMB = D(args[3]) };
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var lines = new System.Collections.Generic.List<string>();
        var r = GifExport.RunToFitAsync(args[1], args[2], TimeSpan.FromSeconds(D(args[6])), TimeSpan.FromSeconds(D(args[7])), o, null, m => lines.Add(m), default).GetAwaiter().GetResult();
        Write(args[2], $"{(r.Fits ? "ok" : "over")} {r.Bytes / 1024} KB: {r.Width}x{r.Height} {r.Fps}fps {r.Colors} colors, {r.Frames} frames, {r.Attempts} tries, {sw.Elapsed.TotalSeconds:0.0}s" +
                       Environment.NewLine + string.Join(Environment.NewLine, lines));
        return r.Fits ? 0 : 1;
    }

    // --test-update fakeVersion out target.exe [apiUrl]
    //   Pretends to be fakeVersion, asks GitHub (or apiUrl) for the newest release, downloads and checks its program, then
    //   swaps it in for target.exe: a scratch copy, never the running program.
    static int Update(string[] args)
    {
        Updates.FakeVersion = args[1];
        if (args.Length > 4) Updates.ApiOverride = args[4];
        string outp = args[2], target = args[3];
        var u = Updates.LatestAsync().GetAwaiter().GetResult();
        string line = $"latest {u.VersionText}, exe {(u.Exe != null ? $"{u.Exe.Size} bytes, sha256 {u.Exe.Sha256 ?? "none"}" : "none")}, " +
                      $"setup {(u.Setup != null ? $"{u.Setup.Size} bytes, sha256 {u.Setup.Sha256 ?? "none"}" : "none")}, installed copy {Updates.Installed}";
        if (u.Version <= Updates.Current) { Write(outp, line + $"; not newer than {Updates.CurrentText}"); return 0; }
        double last = 0;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        string file = Updates.DownloadAsync(u, new Progress<double>(v => last = v), default).GetAwaiter().GetResult();
        string dl = $"downloaded and verified in {sw.Elapsed.TotalSeconds:0.0}s (progress {last:0.00})";
        string? err = Updates.Install(file, target);
        var fv = System.Diagnostics.FileVersionInfo.GetVersionInfo(target);
        Write(outp, $"{line}; {dl}; install {err ?? "ok"}; target now {fv.ProductName} {fv.FileVersion}; " +
                    $"old copy kept {File.Exists(Updates.OldCopyOf(target))}, cleaned up {Updates.CleanUp(target)}");
        return 0;
    }

    // --test-editors out : the Open in list.
    static int Editors(string[] args)
    {
        var list = EditorApps.Detect(new AppSettings());
        Write(args[1], string.Join(Environment.NewLine, list.Select(e => $"{e.Name} | {(e.KnownEditor ? "editor" : e.Handler != null ? "windows" : "custom")} | {e.Exe}")));
        return 0;
    }

    static int Record(string[] args)
    {
        int secs = int.Parse(args[1]);
        string path = args[2];
        string kind = args.Length > 3 ? args[3] : "screen";
        var mon = Monitors.FromPoint(new POINT(1, 1));
        // region:WxH records a W × H area instead of 1280 × 720
        int rw = 1280, rh = 720;
        if (kind.StartsWith("region:")) { var wh = kind[7..].Split('x'); rw = int.Parse(wh[0]); rh = int.Parse(wh[1]); kind = "region"; }
        RecordTarget target = kind switch
        {
            "region" => new RecordTarget { Kind = RecordKind.Region, Monitor = mon, Region = new RECT(mon.Bounds.Left + 101, mon.Bounds.Top + 101, mon.Bounds.Left + 101 + rw, mon.Bounds.Top + 101 + rh) },
            "window" => new RecordTarget { Kind = RecordKind.Window, Monitor = mon, Window = GetForegroundWindow() },
            _ => new RecordTarget { Kind = RecordKind.Screen, Monitor = mon },
        };
        var opt = new RecordOptions { Fps = 60, SystemAudio = !args.Contains("nosound"), Microphone = args.Contains("mic") };
        var rec = Recorder.StartAsync(target, opt, path).GetAwaiter().GetResult();
        Thread.Sleep(secs * 1000 / 2);
        rec.Pause();
        Thread.Sleep(700);
        rec.Resume();
        Thread.Sleep(secs * 1000 / 2);
        rec.Stop();
        string? err = rec.Completion.GetAwaiter().GetResult();
        Write(path, $"{(err == null ? "ok" : "failed: " + err)} {rec.Width}x{rec.Height} warning={rec.Warning ?? "none"}");
        return err == null ? 0 : 1;
    }
}
