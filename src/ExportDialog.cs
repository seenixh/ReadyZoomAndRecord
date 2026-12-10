using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ReadyZoom;

internal enum ExportKind { Gif, Webm }

/// <summary>Options for saving a recording (or the trimmed part of it) as a GIF or a WebM, and the export itself.</summary>
internal sealed class ExportDialog : Window
{
    readonly App app;
    AppSettings S => app.Settings;
    readonly ExportKind kind;
    readonly string source;
    readonly VideoInfo info;
    readonly TimeSpan start, end;
    readonly string? title;
    readonly StackPanel rows = new();
    readonly TextBlock estimate = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
    readonly TextBlock status = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    readonly ProgressBar progress = new() { Height = 4, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed, Maximum = 1 };
    readonly Button save = new() { Content = "Save…", Padding = new Thickness(20, 6, 20, 6), Margin = new Thickness(8, 0, 0, 0) };
    readonly Button cancel = new() { Content = "Cancel", Padding = new Thickness(16, 6, 16, 6) };
    CancellationTokenSource? running;
    string? ffmpeg;
    readonly List<Action> refreshers = new();

    // the options being edited
    readonly GifOptions gif;
    readonly WebmOptions webm;

    static readonly double[] Speeds = { 0.5, 0.75, 1, 1.25, 1.5, 2, 3, 4 };

    public ExportDialog(App app, ExportKind kind, string source, VideoInfo info, TimeSpan start, TimeSpan end, string? title)
    {
        this.app = app; this.kind = kind; this.source = source; this.info = info; this.start = start; this.end = end; this.title = title;
        var s = app.Settings;
        gif = new GifOptions { Fps = s.GifFps, Width = s.GifWidth, Colors = s.GifColors, Dither = s.GifDither, Loop = s.GifLoop, Speed = s.GifSpeed, TargetMB = s.GifTargetMB };
        webm = new WebmOptions
        {
            Height = s.WebmHeight, BitrateKbps = s.WebmBitrate, TargetMB = s.WebmTargetMB, Audio = s.WebmAudio, AudioKbps = s.WebmAudioKbps,
            Fps = s.WebmFps, Codec = s.WebmCodec, Speed = s.WebmSpeed, Gpu = s.WebmGpu, PlaybackSpeed = s.WebmPlaybackSpeed,
        };

        Title = kind == ExportKind.Gif ? "Save as GIF" : "Save as WebM";
        ThemeMode = ThemeMode.System;
        if (app.WindowIcon != null) Icon = app.WindowIcon;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var root = new StackPanel { Margin = new Thickness(22, 14, 22, 18), Width = 560 };
        root.Children.Add(new TextBlock { Text = Title, FontSize = 20, FontWeight = FontWeights.SemiBold });
        var sub = new TextBlock
        {
            Text = $"{Fmt(start)} – {Fmt(end)}  ({(end - start).TotalSeconds:0.0} s)  ·  recorded at {info.Width} × {info.Height}, {info.Fps} fps" +
                   (start > TimeSpan.Zero || end < info.Duration - TimeSpan.FromMilliseconds(50) ? "  ·  trimmed part" : ""),
            FontSize = 12, Margin = new Thickness(0, 2, 0, 12), TextWrapping = TextWrapping.Wrap,
        };
        sub.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        root.Children.Add(sub);
        root.Children.Add(rows);
        if (kind == ExportKind.Gif) BuildGif(); else BuildWebm();
        root.Children.Add(estimate);
        root.Children.Add(progress);

        var foot = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        if (TryFindResource("AccentButtonStyle") is Style st) save.Style = st;
        DockPanel.SetDock(buttons, Dock.Right);
        foot.Children.Add(buttons);
        status.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        foot.Children.Add(status);
        root.Children.Add(foot);
        Content = root;

        save.Click += async (_, _) => await SaveAsync();
        cancel.Click += (_, _) => { if (running != null) running.Cancel(); else Close(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; if (running != null) running.Cancel(); else Close(); } };
        Closing += (_, e) => { if (running != null) { e.Cancel = true; running.Cancel(); } };
        Refresh();
    }

    static string Fmt(TimeSpan t) => t.ToString(t.TotalHours >= 1 ? @"h\:mm\:ss\.f" : @"m\:ss\.f");
    static string X(double v) => v.ToString("0.##", CultureInfo.InvariantCulture) + "×";
    double Seconds(double speed) => (end - start).TotalSeconds / speed;

    // ------------------------------------------------------------------ building blocks

    void Row(string title, string? desc, FrameworkElement control, TextBlock? note = null)
    {
        var g = new Grid { Margin = new Thickness(0, 5, 0, 5) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        text.Children.Add(new TextBlock { Text = title, FontSize = 14 });
        if (desc != null)
        {
            var d = new TextBlock { Text = desc, FontSize = 12, TextWrapping = TextWrapping.Wrap };
            d.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            text.Children.Add(d);
        }
        if (note != null) text.Children.Add(note);
        g.Children.Add(text);
        control.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(control, 1);
        g.Children.Add(control);
        rows.Children.Add(g);
    }

    static TextBlock Note()
    {
        var t = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
        return t;
    }

    ComboBox Combo<T>(IEnumerable<(T value, string label)> items, T current, Action<T> set, double width = 230) where T : notnull
    {
        var cb = new ComboBox { Width = width };
        foreach (var (v, label) in items)
        {
            var it = new ComboBoxItem { Content = label, Tag = v };
            cb.Items.Add(it);
            if (EqualityComparer<T>.Default.Equals(v, current)) cb.SelectedItem = it;
        }
        if (cb.SelectedItem == null && cb.Items.Count > 0) cb.SelectedIndex = 0;
        cb.SelectionChanged += (_, _) => { if (cb.SelectedItem is ComboBoxItem { Tag: T v }) { set(v); Refresh(); } };
        return cb;
    }

    CheckBox Check(string text, bool current, Action<bool> set)
    {
        var c = new CheckBox { Content = text, IsChecked = current, Margin = new Thickness(0, 6, 0, 2) };
        c.Click += (_, _) => { set(c.IsChecked == true); Refresh(); };
        rows.Children.Add(c);
        return c;
    }

    /// <summary>A preset list with a "Custom" entry that shows a number box.</summary>
    FrameworkElement ComboWithCustom(IEnumerable<(double value, string label)> presets, double current, string unit, Action<double> set, double customDefault)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        var box = new TextBox { Width = 76, Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed, VerticalContentAlignment = VerticalAlignment.Center };
        var unitText = new TextBlock { Text = unit, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), Visibility = Visibility.Collapsed };
        var list = presets.ToList();
        bool isPreset = list.Any(p => Math.Abs(p.value - current) < 0.001);
        list.Add((double.NaN, "Custom…"));
        var cb = new ComboBox { Width = 180 };
        foreach (var (v, label) in list)
        {
            var it = new ComboBoxItem { Content = label, Tag = v };
            cb.Items.Add(it);
            if (double.IsNaN(v) ? !isPreset : Math.Abs(v - current) < 0.001) cb.SelectedItem = it;
        }
        void ShowBox(bool on) { box.Visibility = unitText.Visibility = on ? Visibility.Visible : Visibility.Collapsed; }
        if (!isPreset) { box.Text = current.ToString("0.##", CultureInfo.CurrentCulture); ShowBox(true); }
        cb.SelectionChanged += (_, _) =>
        {
            if (cb.SelectedItem is not ComboBoxItem { Tag: double v }) return;
            if (double.IsNaN(v))
            {
                ShowBox(true);
                if (string.IsNullOrWhiteSpace(box.Text)) box.Text = customDefault.ToString(CultureInfo.CurrentCulture);
                if (double.TryParse(box.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var c) && c > 0) set(c);
                box.Focus();
            }
            else { ShowBox(false); set(v); }
            Refresh();
        };
        box.TextChanged += (_, _) =>
        {
            if (double.TryParse(box.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var c) && c > 0) { set(c); Refresh(); }
        };
        panel.Children.Add(cb);
        panel.Children.Add(box);
        panel.Children.Add(unitText);
        return panel;
    }

    // ------------------------------------------------------------------ GIF

    void BuildGif()
    {
        var framesNote = Note();
        refreshers.Add(() => framesNote.Text = $"{GifExport.FrameCount(start, end, gif):N0} frames, each shown {1000.0 / gif.Fps:0} ms");
        Row("Frame rate", "Frames per second. Fewer frames: smaller file, jerkier motion.",
            Combo(new[] { 5, 8, 10, 12, 15, 20, 25, 30 }.Select(f => (f, $"{f} frames per second")), gif.Fps, v => gif.Fps = v), framesNote);

        var sizeNote = Note();
        refreshers.Add(() =>
        {
            var (w, h) = GifExport.OutputSize(info.Width, info.Height, gif.Width);
            sizeNote.Text = $"{w} × {h} pixels";
        });
        var widths = new List<(int, string)> { (0, $"Original ({info.Width} px)") };
        foreach (var w in new[] { 1920, 1600, 1280, 1024, 800, 640, 480, 320 }) if (w < info.Width) widths.Add((w, $"{w} px wide"));
        Row("Width", "GIFs get big fast; 800 px is plenty for most chats and docs.", Combo(widths, gif.Width, v => gif.Width = v), sizeNote);

        Row("Colours", "GIF allows up to 256 per frame. Screens of apps and text rarely need more than 64.",
            Combo(new[] { (256, "256 (best)"), (128, "128"), (64, "64"), (32, "32"), (16, "16 (smallest)") }, gif.Colors, v => gif.Colors = v));
        Row("Playback speed", "Speed it up to show a long task in a short clip.",
            Combo(Speeds.Select(v => (v, X(v) + (v == 1 ? " (normal)" : ""))), gif.Speed, v => gif.Speed = v));
        Check("Smooth gradients (dithering): for photos and video; makes files bigger", gif.Dither, v => gif.Dither = v);
        Check("Loop forever (off: plays once and stops)", gif.Loop, v => gif.Loop = v);

        var limit = new SizeLimitBox(SizeLimitBox.GifPresetsMB, gif.TargetMB, true, 0.1, 230);
        limit.Changed += v => { gif.TargetMB = v; Refresh(); };
        Row("File size limit", "For upload limits. If it comes out bigger, it is made again with dithering off, then a lower frame rate (down to 8), " +
                               "then fewer colours, and only then a narrower picture.", limit);
    }

    // ------------------------------------------------------------------ WebM

    void BuildWebm()
    {
        ffmpeg = Ffmpeg.Find(S);
        var ffNote = Note();
        var ffButton = new Button { Content = "Choose ffmpeg.exe…" };
        ffButton.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Where is ffmpeg.exe?", Filter = "ffmpeg|ffmpeg.exe|Programs|*.exe" };
            if (dlg.ShowDialog(this) != true) return;
            S.FfmpegPath = dlg.FileName;
            app.Changed();
            ffmpeg = dlg.FileName;
            Refresh();
        };
        refreshers.Add(() =>
        {
            if (ffmpeg == null) ffNote.Text = "Not found. WebM needs the free ffmpeg tool: install it (for example, winget install Gyan.FFmpeg) or choose its ffmpeg.exe.";
            else if (!Ffmpeg.Has(ffmpeg, "libvpx-vp9") && !Ffmpeg.Has(ffmpeg, "libvpx")) ffNote.Text = "This ffmpeg can't make WebM (no VP8/VP9 encoder). Choose a full build.";
            else ffNote.Text = ffmpeg;
        });
        Row("ffmpeg", "WebM is made with ffmpeg; Windows has no WebM encoder of its own.", ffButton, ffNote);

        var heights = new List<(int, string)> { (0, $"Original ({info.Height}p)") };
        foreach (var h in new[] { 2160, 1440, 1080, 720, 480, 360 }) if (h < info.Height) heights.Add((h, $"{h}p"));
        Row("Resolution", null, Combo(heights, webm.Height, v => webm.Height = v));

        var presets = new List<(double, string)> { (-1, "Automatic: best quality"), (-2, "Automatic: smaller file") };
        foreach (var k in new[] { 1000, 2500, 5000, 8000, 12000, 20000 }) presets.Add((k, $"{k / 1000.0:0.#} Mbit/s"));
        Row("Video quality", "Automatic picks the bit rate the picture needs. A fixed rate gives predictable sizes.",
            ComboWithCustom(presets, webm.BitrateKbps, "kbit/s", v => webm.BitrateKbps = (int)v, 4000));

        var sizes = new List<(double, string)> { (0, "No limit") };
        foreach (var mb in new[] { 8.0, 10, 25, 50, 100, 500 }) sizes.Add((mb, $"{mb:0} MB"));
        Row("File size limit", "For upload limits (Discord, email…). Overrides video quality.",
            ComboWithCustom(sizes, webm.TargetMB, "MB", v => webm.TargetMB = v, 20));
        Check("To fit the size, lower the frame rate (first) or the resolution (last) when needed", webm.FitBySizing, v => webm.FitBySizing = v);

        var fpsList = new List<(int, string)> { (0, $"Same as the recording ({info.Fps})") };
        foreach (var f in new[] { 60, 30, 24, 15 }) if (f < info.Fps) fpsList.Add((f, $"{f} frames per second"));
        Row("Frame rate", null, Combo(fpsList, webm.Fps, v => webm.Fps = v));
        Row("Playback speed", null, Combo(Speeds.Select(v => (v, X(v) + (v == 1 ? " (normal)" : ""))), webm.PlaybackSpeed, v => webm.PlaybackSpeed = v));

        var audio = new StackPanel { Orientation = Orientation.Horizontal };
        var audioBox = new CheckBox { Content = "Include", IsChecked = webm.Audio && info.HasAudio, IsEnabled = info.HasAudio, MinWidth = 0, Margin = new Thickness(0, 0, 10, 0) };
        var audioQ = Combo(new[] { 64, 96, 128, 160, 192 }.Select(k => (k, $"{k} kbit/s")), webm.AudioKbps, v => webm.AudioKbps = v, 130);
        audioQ.IsEnabled = audioBox.IsChecked == true;
        audioBox.Click += (_, _) => { webm.Audio = audioBox.IsChecked == true; audioQ.IsEnabled = webm.Audio; Refresh(); };
        audio.Children.Add(audioBox);
        audio.Children.Add(audioQ);
        Row("Sound", info.HasAudio ? "Opus, the WebM sound format." : "This recording has no sound.", audio);

        Row("Codec", "VP9 makes smaller files; VP8 plays on older devices and encodes faster.",
            Combo(new[] { ("vp9", "VP9"), ("vp8", "VP8") }, webm.Codec, v => webm.Codec = v));
        Row("Encoding speed", "Slower takes longer but looks better at the same size.",
            Combo(new[] { (0, "Fast"), (1, "Balanced"), (2, "Best quality (slow)") }, webm.Speed, v => webm.Speed = v));
        var gpu = Check("Encode on the graphics card (Intel Quick Sync, VP9 only)", webm.Gpu, v => webm.Gpu = v);
        gpu.IsEnabled = false;
        gpu.ToolTip = "Checking whether this PC can…";
        if (ffmpeg != null)
        {
            string ff = ffmpeg;
            Task.Run(() => Ffmpeg.QsvWorks(ff)).ContinueWith(t => Dispatcher.Invoke(() =>
            {
                bool ok = t.Status == TaskStatus.RanToCompletion && t.Result;
                gpu.IsEnabled = ok;
                gpu.ToolTip = ok ? "Uses the Intel GPU's video encoder" : "Not available on this PC (needs an Intel GPU with VP9 encoding)";
                if (!ok) { gpu.IsChecked = false; webm.Gpu = false; }
                Refresh();
            }));
        }
    }

    // ------------------------------------------------------------------ estimate and save

    void Refresh()
    {
        foreach (var r in refreshers) r();
        if (kind == ExportKind.Gif)
        {
            var (w, h) = GifExport.OutputSize(info.Width, info.Height, gif.Width);
            estimate.Text = $"{Seconds(gif.Speed):0.0} s of GIF at {w} × {h}. " + (gif.TargetMB > 0
                ? $"Kept under {SizeText.Mb(gif.TargetMB)}: the frame rate, colours and (last) the width are lowered if it comes out bigger."
                : "The size depends on how much moves: still screens make tiny GIFs.");
            save.IsEnabled = running == null;
            return;
        }
        var plan = WebmExport.MakePlan(info, start, end, webm);
        double secs = Seconds(webm.PlaybackSpeed);
        string size = webm.TargetMB > 0 ? $"At most {webm.TargetMB:0.#} MB"
            : webm.BitrateKbps > 0 ? $"About {(webm.BitrateKbps + plan.AudioKbps) * secs / 8 / 1024:0.0} MB"
            : "Size depends on what's on screen";
        estimate.Text = $"{size}  ·  {plan.Width} × {plan.Height}, {plan.Fps} fps, {secs:0.0} s" +
                        (plan.Lowered ? "  ·  frame rate / resolution lowered to fit" : "") +
                        (webm.TargetMB > 0 ? $"  ·  video {plan.VideoKbps:N0} kbit/s" : "");
        save.IsEnabled = running == null && ffmpeg != null;
    }

    void SaveOptions()
    {
        var s = S;
        if (kind == ExportKind.Gif)
        {
            s.GifFps = gif.Fps; s.GifWidth = gif.Width; s.GifColors = gif.Colors; s.GifDither = gif.Dither; s.GifLoop = gif.Loop; s.GifSpeed = gif.Speed;
            s.GifTargetMB = gif.TargetMB;
        }
        else
        {
            s.WebmHeight = webm.Height; s.WebmBitrate = webm.BitrateKbps; s.WebmTargetMB = webm.TargetMB; s.WebmAudio = webm.Audio;
            s.WebmAudioKbps = webm.AudioKbps; s.WebmFps = webm.Fps; s.WebmCodec = webm.Codec; s.WebmSpeed = webm.Speed;
            s.WebmGpu = webm.Gpu; s.WebmPlaybackSpeed = webm.PlaybackSpeed;
        }
        app.Changed();
    }

    async Task SaveAsync()
    {
        string ext = kind == ExportKind.Gif ? ".gif" : ".webm";
        Directory.CreateDirectory(S.VideoFolder);
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = Title, InitialDirectory = S.VideoFolder, FileName = Output.MakeName(S.FileNamePattern, "Recording", title, ext),
            Filter = kind == ExportKind.Gif ? "Animated GIF|*.gif" : "WebM video|*.webm", DefaultExt = ext, AddExtension = true,
        };
        if (dlg.ShowDialog(this) != true) return;
        SaveOptions();
        running = new CancellationTokenSource();
        save.IsEnabled = false;
        rows.IsEnabled = false;
        cancel.Content = "Stop";
        progress.Visibility = Visibility.Visible;
        progress.Value = 0;
        status.Text = kind == ExportKind.Gif ? "Making the GIF…" : "Encoding the WebM…";
        var ct = running.Token;
        void Progress(double v) => Dispatcher.BeginInvoke(() => progress.Value = v);
        try
        {
            string? note = null;
            if (kind == ExportKind.Gif && gif.TargetMB > 0)
            {
                var r = await GifExport.RunToFitAsync(source, dlg.FileName, start, end, gif, Progress, msg => Dispatcher.BeginInvoke(() => status.Text = msg), ct);
                var (w0, h0) = GifExport.OutputSize(info.Width, info.Height, gif.Width);
                note = (w0 != r.Width ? $"{r.Width} × {r.Height}, " : "") + (r.Fps != gif.Fps ? $"{r.Fps} fps, " : "") +
                       (r.Colors != gif.Colors ? $"{r.Colors} colours, " : "") + SizeText.Bytes(r.Bytes);
                note = (r.Fits ? $"Under {SizeText.Mb(gif.TargetMB)}: " : $"Couldn't get under {SizeText.Mb(gif.TargetMB)}: ") + note;
                if (!r.Fits)
                    MessageBox.Show(this, $"Saved, but it came out at {SizeText.Bytes(r.Bytes)}: this part doesn't fit in {SizeText.Mb(gif.TargetMB)} as a GIF. " +
                                          "Try a shorter part, a faster playback speed, or WebM (much smaller for the same picture).", Title, MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else if (kind == ExportKind.Gif)
            {
                int frames = await GifExport.RunAsync(source, dlg.FileName, start, end, gif, Progress, ct);
                Log.Write($"GIF saved: {frames} frames, {new FileInfo(dlg.FileName).Length / 1024} KB");
            }
            else
            {
                var r = await WebmExport.RunAsync(ffmpeg!, source, dlg.FileName, start, end, info, webm, Progress,
                    msg => Dispatcher.BeginInvoke(() => status.Text = msg), ct);
                if (webm.TargetMB > 0)
                    note = $"{(r.Bytes <= webm.TargetMB * 1048576 ? "Under" : "Over")} {SizeText.Mb(webm.TargetMB)}: {r.Width} × {r.Height}, {r.Fps} fps, {SizeText.Bytes(r.Bytes)}";
                if (webm.TargetMB > 0 && r.Bytes > webm.TargetMB * 1024 * 1024)
                    MessageBox.Show(this, $"Saved, but it came out at {r.Bytes / 1048576.0:0.0} MB: this clip doesn't fit in {webm.TargetMB:0.#} MB at a watchable quality. " +
                                          "Try a shorter part, a lower resolution or a faster playback speed.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
            }
            running = null;
            app.NotifySaved(dlg.FileName, note);
            DialogResult = true;
        }
        catch (OperationCanceledException)
        {
            status.Text = "Stopped. Nothing was saved.";
            try { File.Delete(dlg.FileName + ".part"); } catch { }
            try { File.Delete(dlg.FileName + ".fit.gif.part"); } catch { }
        }
        catch (Exception ex)
        {
            Log.Error("export", ex);
            status.Text = "That didn't work: " + ex.Message;
        }
        finally
        {
            running = null;
            rows.IsEnabled = true;
            cancel.Content = "Cancel";
            progress.Visibility = Visibility.Collapsed;
            Refresh();
        }
    }
}
