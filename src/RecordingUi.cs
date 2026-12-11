using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using static ReadyZoom.Native;
using Path = System.IO.Path;
using static ReadyZoom.EditorChrome;

namespace ReadyZoom;

/// <summary>Helpers for small always-on-top windows that never show up in captures or recordings.</summary>
internal static class Floating
{
    public static void Prepare(Window w, bool clickThrough)
    {
        w.WindowStyle = WindowStyle.None;
        w.AllowsTransparency = true;
        w.Background = Brushes.Transparent;
        w.Topmost = true;
        w.ShowInTaskbar = false;
        w.ShowActivated = false;
        w.ResizeMode = ResizeMode.NoResize;
        w.SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(w).Handle;
            AddExStyle(h, WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | (clickThrough ? WS_EX_TRANSPARENT : 0));
            SetWindowDisplayAffinity(h, WDA_EXCLUDEFROMCAPTURE);
            SetDwmInt(h, DWMWA_TRANSITIONS_FORCEDISABLED, 1);
        };
    }

    public static void Place(Window w, int x, int y, int width = 0, int height = 0)
    {
        var h = new WindowInteropHelper(w).Handle;
        SetWindowPos(h, HWND_TOPMOST, x, y, width, height, SWP_NOACTIVATE | (width == 0 ? SWP_NOSIZE : 0));
    }
}

/// <summary>A dashed frame around the area being recorded (not part of the recording).</summary>
internal sealed class RegionFrame : Window
{
    public RegionFrame(RECT area, double scale)
    {
        Floating.Prepare(this, true);
        int pad = (int)Math.Ceiling(3 * scale);
        Content = new Rectangle
        {
            Stroke = new SolidColorBrush(Color.FromRgb(0xE5, 0x39, 0x35)), StrokeThickness = 2, StrokeDashArray = new DoubleCollection { 4, 3 },
        };
        SourceInitialized += (_, _) => Floating.Place(this, area.Left - pad, area.Top - pad, area.Width + pad * 2, area.Height + pad * 2);
    }
}

/// <summary>3, 2, 1 before recording starts. Esc cancels.</summary>
internal static class Countdown
{
    public static async Task<bool> RunAsync(RECT area, int seconds)
    {
        var text = new TextBlock { FontSize = 72, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center };
        var sub = new TextBlock { Text = "Recording starts…  Esc cancels", FontSize = 14, Foreground = Kit.DimText, HorizontalAlignment = HorizontalAlignment.Center };
        var stack = new StackPanel { Margin = new Thickness(36, 14, 36, 18) };
        stack.Children.Add(text);
        stack.Children.Add(sub);
        var w = new Window { SizeToContent = SizeToContent.WidthAndHeight, Content = new Border { Background = Kit.BarBrush, CornerRadius = new CornerRadius(18), Child = stack } };
        Floating.Prepare(w, true);
        w.ContentRendered += (_, _) =>
        {
            var h = new WindowInteropHelper(w).Handle;
            GetWindowRect(h, out var r);
            Floating.Place(w, area.Left + (area.Width - r.Width) / 2, area.Top + (area.Height - r.Height) / 2);
        };
        try
        {
            for (int n = seconds; n > 0; n--)
            {
                text.Text = n.ToString();
                if (!w.IsVisible) w.Show();
                for (int i = 0; i < 10; i++)
                {
                    await Task.Delay(100);
                    if (KeyDown(VK_ESCAPE)) return false;
                }
            }
            return true;
        }
        finally
        {
            w.Close();
            await Task.Delay(60);         // let it leave the screen before the first frame
        }
    }
}

/// <summary>The bar shown while recording: time, pause, stop and discard.</summary>
internal sealed class RecordingBar : Window
{
    public event Action? StopClicked, DiscardClicked;
    readonly Recorder rec;
    readonly TextBlock time = Kit.Label("0:00", 15);
    readonly Ellipse dot = new() { Width = 12, Height = 12, Fill = new SolidColorBrush(Color.FromRgb(0xE5, 0x39, 0x35)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
    readonly TextBlock pauseGlyph = new() { Text = "", FontFamily = Kit.Glyphs, FontSize = 15, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromMilliseconds(250) };

    public RecordingBar(App app, Recorder rec, RECT area, MonitorInfo mon, string stopKey)
    {
        this.rec = rec;
        Floating.Prepare(this, false);
        SizeToContent = SizeToContent.WidthAndHeight;
        time.MinWidth = 58;
        time.FontWeight = FontWeights.SemiBold;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(dot);
        row.Children.Add(time);
        row.Children.Add(Kit.Separator());
        row.Children.Add(Kit.Button(pauseGlyph, "Pause or resume", TogglePause));
        row.Children.Add(Kit.GlyphButton("", $"Stop and review ({stopKey})", () => StopClicked?.Invoke()));
        row.Children.Add(Kit.GlyphButton("", "Throw this recording away", () => DiscardClicked?.Invoke()));
        row.Children.Add(Kit.Separator());
        var s = app.Settings;
        row.Children.Add(Indicator("", s.RecordSystemAudio, s.RecordSystemAudio ? "Recording the computer's sound" : "Not recording the computer's sound"));
        row.Children.Add(Indicator("", s.RecordMic, s.RecordMic ? "Recording the microphone" : "Not recording the microphone"));
        row.Children.Add(Kit.Label($"  {rec.Width}×{rec.Height}", 12));
        var bar = Kit.Bar(row);
        bar.Padding = new Thickness(4, 4, 10, 4);
        bar.MouseLeftButtonDown += (_, e) => { if (e.Source == bar || e.Source == row) try { DragMove(); } catch { } };
        Content = bar;

        ContentRendered += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            GetWindowRect(h, out var r);
            int x = Math.Clamp(area.Left + (area.Width - r.Width) / 2, mon.Work.Left + 4, mon.Work.Right - r.Width - 4);
            int y = area.Top - r.Height - 12;
            if (y < mon.Work.Top + 4) y = area.Bottom + 12;
            if (y + r.Height > mon.Work.Bottom - 4) y = mon.Work.Top + 12;      // full screen: top of the screen, inside the recording but invisible to it
            Floating.Place(this, x, y);
        };
        tick.Tick += (_, _) =>
        {
            var t = rec.Elapsed;
            time.Text = t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
            dot.Opacity = rec.Paused ? (DateTime.Now.Millisecond < 500 ? 1 : 0.2) : 1;
        };
        tick.Start();
        Closed += (_, _) => tick.Stop();
    }

    static Border Indicator(string glyph, bool on, string tip) => new()
    {
        Child = new TextBlock { Text = glyph, FontFamily = Kit.Glyphs, FontSize = 14, Foreground = on ? Brushes.White : Kit.EdgeBrush, VerticalAlignment = VerticalAlignment.Center },
        ToolTip = tip, Padding = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent,
    };

    public void TogglePause()
    {
        if (rec.Paused) rec.Resume(); else rec.Pause();
        pauseGlyph.Text = rec.Paused ? "" : "";
    }
}

/// <summary>After recording: watch it, trim the start and end if wanted, and save.</summary>
internal sealed class RecordingWindow : Window
{
    readonly App app;
    readonly string file;
    readonly string? title;
    readonly MediaElement player = new() { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual, ScrubbingEnabled = true, Stretch = Stretch.Uniform };
    readonly TrimBar trim = new();
    readonly TextBlock timeText = new() { FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) };
    readonly TextBlock status = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock playGlyph = new() { Text = "", FontFamily = Kit.Glyphs, FontSize = 16 };
    readonly ProgressBar progress = new() { Height = 4, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 0) };
    readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromMilliseconds(40) };
    readonly WrapPanel actions = new();      // the toolbar (switched off with the menu bar while a save is running)
    readonly Menu menuBar;
    readonly TextBlock sizeNote = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
    readonly SizeLimitBox limitBox;
    TimeSpan duration;
    bool playing, saved, busy, exported;
    readonly VideoInfo video;
    readonly long fileBytes;

    public RecordingWindow(App app, string file, string info, string? title, VideoInfo video)
    {
        this.app = app;
        this.file = file;
        this.title = title;
        this.video = video;
        Title = "Ready Zoom and Record recording";
        ThemeMode = ThemeMode.Dark;         // dark like the picture editor, with the same menu bar and toolbar
        if (app.WindowIcon != null) Icon = app.WindowIcon;
        Width = 920; Height = 700; MinWidth = 640; MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var root = new DockPanel { Margin = new Thickness(18, 12, 18, 14) };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        head.Children.Add(new TextBlock { Text = "Recording", FontSize = 18, FontWeight = FontWeights.SemiBold });
        var sub = new TextBlock { Text = "   " + info, FontSize = 13, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 2) };
        sub.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        head.Children.Add(sub);
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        // bottom: trim bar, controls, buttons
        var bottom = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        var controls = new DockPanel();
        var play = new Button { Content = playGlyph, Padding = new Thickness(12, 6, 12, 6), ToolTip = "Play or pause (Space)" };
        play.Click += (_, _) => TogglePlay();
        DockPanel.SetDock(play, Dock.Left);
        controls.Children.Add(play);
        DockPanel.SetDock(timeText, Dock.Left);
        controls.Children.Add(timeText);
        var trimHelp = new TextBlock { Text = "Drag the ends of the bar to trim  ·  I / O set start / end at the playhead", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        trimHelp.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        controls.Children.Add(trimHelp);
        bottom.Children.Add(trim);
        bottom.Children.Add(controls);

        // Keep the saved file under a size (Settings › Recording has the same choice).
        fileBytes = new FileInfo(file).Length;
        var limitRow = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var limitLabel = new TextBlock { Text = "Keep the file under", FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        limitBox = new SizeLimitBox(SizeLimitBox.VideoPresetsMB, app.Settings.VideoMaxMB, true, 0.5, 130)
        {
            ToolTip = "Save, Save as and Copy file re-encode the video when it would be bigger: lower bit rate and frame rate first, a smaller picture only if that isn't enough",
        };
        limitBox.Changed += v => { app.Settings.VideoMaxMB = v; app.Changed(); UpdateSizeNote(); };
        DockPanel.SetDock(limitLabel, Dock.Left);
        DockPanel.SetDock(limitBox, Dock.Left);
        limitRow.Children.Add(limitLabel);
        limitRow.Children.Add(limitBox);
        sizeNote.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        limitRow.Children.Add(sizeNote);
        bottom.Children.Add(limitRow);
        bottom.Children.Add(progress);

        var foot = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        status.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        status.Text = $"Saves to {app.Settings.VideoFolder}";
        foot.Children.Add(status);
        bottom.Children.Add(foot);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        var screen = new Border { Background = Brushes.Black, CornerRadius = new CornerRadius(6), Child = player, ClipToBounds = true };
        root.Children.Add(screen);

        // On top, as in the picture editor: a menu bar with every command and its shortcut, and a toolbar.
        void Do(Func<Task> a) { if (!busy) _ = RunAsync(a); }
        void Now(Action a) { if (!busy) a(); }
        actions.Children.Add(Kit.IconButton(Icons.Floppy, $"Save to {app.Settings.VideoFolder} (Ctrl+S)", () => Do(() => SaveAsync(null))));
        actions.Children.Add(Kit.IconButton(Icons.FloppyAs, "Save as: choose where and the name (Ctrl+Shift+S)", () => Do(SaveAsAsync)));
        actions.Children.Add(Kit.IconButton(Icons.Copy, "Copy the video file, to paste into a folder, chat or email (Ctrl+C)", () => Do(CopyFileAsync)));
        actions.Children.Add(Kit.IconButton(Icons.Player, "Open it in your video player", () => Now(OpenInPlayer)));
        actions.Children.Add(Kit.Chip("GIF", "Save the kept part as an animated GIF", () => Now(() => Export(ExportKind.Gif))));
        actions.Children.Add(Kit.Chip("WebM", "Save the kept part as a WebM video", () => Now(() => Export(ExportKind.Webm))));
        actions.Children.Add(Kit.Separator());
        actions.Children.Add(Kit.IconButton(Icons.TrimStart, "Start the kept part here, at the playhead (I)", () => Now(TrimHereStart)));
        actions.Children.Add(Kit.IconButton(Icons.TrimEnd, "End the kept part here, at the playhead (O)", () => Now(TrimHereEnd)));
        actions.Children.Add(Kit.IconButton(Icons.KeepAll, "Keep it all (undo the trim)", () => Now(KeepAll)));
        actions.Children.Add(Kit.Separator());
        actions.Children.Add(Kit.IconButton(Icons.Trash, "Discard: throw this recording away", () => Now(Discard)));
        actions.Children.Add(Kit.Separator());
        actions.Children.Add(Kit.GlyphButton("\uE713", "Settings", () => app.ShowSettings("Recording"), 15));
        var toolbar = Strip(actions, new Thickness(0, 0, 0, 1));
        toolbar.Padding = new Thickness(6, 4, 6, 4);

        menuBar = MenuBar(
            MenuHead("_File",
                Item("_Save", "Ctrl+S", () => Do(() => SaveAsync(null)), Icons.Floppy),
                Item("Save _as…", "Ctrl+Shift+S", () => Do(SaveAsAsync), Icons.FloppyAs),
                Item("Save as _GIF…", null, () => Now(() => Export(ExportKind.Gif))),
                Item("Save as _WebM…", null, () => Now(() => Export(ExportKind.Webm))),
                new Separator(),
                Item("_Copy the video file", "Ctrl+C", () => Do(CopyFileAsync), Icons.Copy),
                Item("_Open in your video player", null, () => Now(OpenInPlayer), Icons.Player),
                new Separator(),
                Item("_Discard…", null, () => Now(Discard), Icons.Trash),
                new Separator(),
                Item("Se_ttings…", null, () => app.ShowSettings("Recording")),
                Item("C_lose", "Esc", Close)),
            MenuHead("_Trim",
                Item("_Start here", "I", () => Now(TrimHereStart), Icons.TrimStart),
                Item("_End here", "O", () => Now(TrimHereEnd), Icons.TrimEnd),
                Item("_Keep it all", null, () => Now(KeepAll), Icons.KeepAll)),
            MenuHead("_Play",
                Item("_Play or pause", "Space", () => Now(TogglePlay), Icons.Player),
                Item("Go to the _start", "Home", () => Now(GoToStart)),
                Item("Go to the _end", "End", () => Now(GoToEnd)),
                new Separator(),
                Item("_Back a frame", "Left", () => Now(() => Step(-1 / 30.0))),
                Item("_Forward a frame", "Right", () => Now(() => Step(1 / 30.0))),
                Item("Back a second", "Ctrl+Left", () => Now(() => Step(-1))),
                Item("Forward a second", "Ctrl+Right", () => Now(() => Step(1)))));

        var top = new StackPanel();
        top.Children.Add(menuBar);
        top.Children.Add(toolbar);
        var outer = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        outer.Children.Add(top);
        outer.Children.Add(root);
        Content = outer;

        player.Source = new Uri(file);
        player.MediaOpened += (_, _) =>
        {
            duration = player.NaturalDuration.HasTimeSpan ? player.NaturalDuration.TimeSpan : TimeSpan.Zero;
            trim.Duration = duration.TotalSeconds;
            trim.Start = 0; trim.End = duration.TotalSeconds;
            player.Pause();
            player.Position = TimeSpan.Zero;
            UpdateTime();
            UpdateSizeNote();
        };
        player.MediaEnded += (_, _) => { SetPlaying(false); player.Position = TimeSpan.FromSeconds(trim.Start); };
        player.MediaFailed += (_, e) => status.Text = "This PC can't preview the video here: " + e.ErrorException?.Message + " (saving still works).";
        player.Play();                     // loads the first frame
        trim.Seek += t => { player.Position = TimeSpan.FromSeconds(t); UpdateTime(); };
        trim.RangeChanged += () => { UpdateTime(); UpdateSizeNote(); };
        tick.Tick += (_, _) =>
        {
            if (playing && player.Position.TotalSeconds >= trim.End) { SetPlaying(false); player.Position = TimeSpan.FromSeconds(trim.End); }
            UpdateTime();
        };
        tick.Start();
        PreviewKeyDown += OnKey;
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            tick.Stop();
            player.Close();
            // Kept when quitting the app and the copy to the video folder failed: then it's the only one.
            if (saved || !app.Exiting) TempRecordings.Remove(file, EditedPath);
        };
    }

    bool Trimmed => duration > TimeSpan.Zero && (trim.Start > 0.05 || trim.End < duration.TotalSeconds - 0.05);

    /// <summary>The size limit for saved recordings in bytes (0: none).</summary>
    long Limit => app.Settings.VideoMaxMB > 0 ? (long)(app.Settings.VideoMaxMB * 1048576) : 0;

    /// <summary>The recording's details, with its length (from the player, or the file when the player doesn't know yet).</summary>
    VideoInfo Info()
    {
        var length = duration > TimeSpan.Zero ? duration : video.Duration;
        if (length <= TimeSpan.Zero)
        {
            try { using var r = new MfReader(file); length = r.Duration; } catch (Exception ex) { Log.Error("recording length", ex); }
        }
        return video with { Duration = length };
    }

    double KeptSeconds(VideoInfo info) => Trimmed ? trim.End - trim.Start : info.Duration.TotalSeconds;

    /// <summary>About how big the kept part is now (the recording's size in proportion to the part kept).</summary>
    long EstimatedBytes(VideoInfo info) =>
        info.Duration.TotalSeconds <= 0 ? fileBytes : (long)(fileBytes * Math.Min(1, KeptSeconds(info) / info.Duration.TotalSeconds));

    void UpdateSizeNote()
    {
        if (duration <= TimeSpan.Zero) { sizeNote.Text = ""; return; }
        var info = Info();
        long est = EstimatedBytes(info), limit = Limit;
        string part = Trimmed ? "The kept part is" : "It is";
        if (limit <= 0) { sizeNote.Text = $"{part} about {SizeText.Bytes(est)}."; return; }
        if (est <= limit * 0.95) { sizeNote.Text = $"{part} about {SizeText.Bytes(est)}: already under {SizeText.Bytes(limit)}."; return; }
        var plan = Mp4Fit.MakePlan(info, KeptSeconds(info), limit);
        sizeNote.Text = $"{part} about {SizeText.Bytes(est)}. Saving re-encodes it to fit: {plan.Width} × {plan.Height}, {plan.Fps} fps" +
                        (plan.Width != info.Width ? " (smaller picture: the limit is tight for this length)." : ".");
    }

    static string Fmt(double s) => TimeSpan.FromSeconds(Math.Max(0, s)).ToString(s >= 3600 ? @"h\:mm\:ss\.f" : @"m\:ss\.f");

    void UpdateTime()
    {
        trim.Position = player.Position.TotalSeconds;
        timeText.Text = $"{Fmt(player.Position.TotalSeconds)} / {Fmt(duration.TotalSeconds)}" +
                        (Trimmed ? $"   ·   keeping {Fmt(trim.Start)} – {Fmt(trim.End)} ({Fmt(trim.End - trim.Start)})" : "");
    }

    void SetPlaying(bool on)
    {
        playing = on;
        playGlyph.Text = on ? "" : "";
        if (on) player.Play(); else player.Pause();
    }

    void TogglePlay()
    {
        if (!playing)
        {
            double p = player.Position.TotalSeconds;
            if (p < trim.Start || p >= trim.End - 0.05) player.Position = TimeSpan.FromSeconds(trim.Start);
        }
        SetPlaying(!playing);
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (busy || HasKeys(menuBar)) return;      // the menu bar's own keys (Esc closes it, not the window)
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0, shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        switch (e.Key)
        {
            case Key.Space: TogglePlay(); break;
            case Key.I: TrimHereStart(); break;
            case Key.O: TrimHereEnd(); break;
            case Key.Home: GoToStart(); break;
            case Key.End: GoToEnd(); break;
            case Key.Left: Step(ctrl ? -1 : -1 / 30.0); break;
            case Key.Right: Step(ctrl ? 1 : 1 / 30.0); break;
            case Key.S when ctrl && shift: _ = RunAsync(SaveAsAsync); break;
            case Key.S when ctrl: _ = RunAsync(() => SaveAsync(null)); break;
            case Key.C when ctrl: _ = RunAsync(CopyFileAsync); break;
            case Key.Escape: Close(); break;
            default: return;
        }
        e.Handled = true;
    }

    void TrimHereStart() { trim.Start = Math.Min(player.Position.TotalSeconds, trim.End - 0.2); UpdateTime(); UpdateSizeNote(); }
    void TrimHereEnd() { trim.End = Math.Max(player.Position.TotalSeconds, trim.Start + 0.2); UpdateTime(); UpdateSizeNote(); }
    void KeepAll() { trim.Start = 0; trim.End = duration.TotalSeconds; UpdateTime(); UpdateSizeNote(); }
    void GoToStart() { player.Position = TimeSpan.FromSeconds(trim.Start); UpdateTime(); }
    void GoToEnd() { player.Position = TimeSpan.FromSeconds(trim.End); UpdateTime(); }
    void Step(double seconds) { player.Position += TimeSpan.FromSeconds(seconds); UpdateTime(); }
    void OpenInPlayer() => Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });

    async Task RunAsync(Func<Task> a)
    {
        try { await a(); }
        catch (Exception ex) { Log.Error("recording action", ex); status.Text = "That didn't work: " + ex.Message; }
    }

    /// <summary>
    /// Writes the (trimmed) video to <paramref name="dest"/>, re-encoded to fit the size limit when it would be over it.
    /// Returns a line for the "Saved" message when the limit changed anything.
    /// </summary>
    async Task<string?> ProduceAsync(string dest)
    {
        busy = true;
        SetPlaying(false);
        actions.IsEnabled = menuBar.IsEnabled = false;
        limitBox.IsEnabled = false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            var info = Info();
            long limit = Limit;
            // Clearly too big: one re-encode straight from the recording (it trims as well).
            if (limit > 0 && EstimatedBytes(info) > limit * 0.95) return await FitAsync(dest, limit, info);
            if (!Trimmed) File.Copy(file, dest, true);
            else
            {
                status.Text = "Trimming…";
                progress.Visibility = Visibility.Visible;
                progress.Value = 0;
                var src = await StorageFile.GetFileFromPathAsync(file);
                var folder = await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(dest)!);
                var dst = await folder.CreateFileAsync(Path.GetFileName(dest), CreationCollisionOption.ReplaceExisting);
                await VideoTrim.RunAsync(src, dst, TimeSpan.FromSeconds(trim.Start), TimeSpan.FromSeconds(trim.End),
                    pct => Dispatcher.BeginInvoke(() => progress.Value = pct));
            }
            // The estimate was close and the result came out over: fit it after all.
            if (limit > 0 && new FileInfo(dest).Length > limit) return await FitAsync(dest, limit, info);
            return null;
        }
        finally
        {
            busy = false;
            actions.IsEnabled = menuBar.IsEnabled = true;
            limitBox.IsEnabled = true;
            progress.Visibility = Visibility.Collapsed;
        }
    }

    async Task<string> FitAsync(string dest, long limit, VideoInfo info)
    {
        progress.Visibility = Visibility.Visible;
        progress.Value = 0;
        var start = Trimmed ? TimeSpan.FromSeconds(trim.Start) : TimeSpan.Zero;
        var end = Trimmed ? TimeSpan.FromSeconds(trim.End) : info.Duration;
        var r = await Mp4Fit.RunAsync(file, dest, start, end, info, limit,
            p => Dispatcher.BeginInvoke(() => progress.Value = p * 100),
            m => Dispatcher.BeginInvoke(() => status.Text = m), CancellationToken.None);
        if (!r.Fits)
            MessageBox.Show(this, $"Saved, but it came out at {SizeText.Bytes(r.Bytes)}: this part doesn't fit in {SizeText.Bytes(limit)} at a watchable quality. " +
                                  "Try a shorter part or a bigger limit.", "Ready Zoom and Record", MessageBoxButton.OK, MessageBoxImage.Information);
        return (r.Fits ? $"Under {SizeText.Bytes(limit)}: " : $"Couldn't get under {SizeText.Bytes(limit)}: ") + r.Describe(info);
    }

    string DefaultName() => Output.MakeName(app.Settings, "Recording", title, ".mp4");

    async Task SaveAsync(string? path)
    {
        string folder = app.Settings.VideoFolder;
        path ??= Unique(Path.Combine(folder, DefaultName()));
        string? note = await ProduceAsync(path);
        saved = true;
        app.NotifySaved(path, note);
        Close();
    }

    async Task SaveAsAsync()
    {
        Directory.CreateDirectory(app.Settings.VideoFolder);
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = Limit > 0 ? $"Save recording (kept under {SizeText.Bytes(Limit)})" : "Save recording", InitialDirectory = app.Settings.VideoFolder, FileName = DefaultName(),
            Filter = "MP4 video|*.mp4", DefaultExt = ".mp4", AddExtension = true,
        };
        if (dlg.ShowDialog(this) != true) return;
        await SaveAsync(dlg.FileName);
    }

    /// <summary>Where the trimmed or made-smaller copy for the clipboard goes (beside the temporary recording).</summary>
    string EditedPath => Path.Combine(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file) + " (edited).mp4");

    async Task CopyFileAsync()
    {
        string path = file;
        string? note = null;
        if (Trimmed || (Limit > 0 && fileBytes > Limit))
        {
            path = EditedPath;
            note = await ProduceAsync(path);
        }
        var list = new System.Collections.Specialized.StringCollection { path };
        Clipboard.SetFileDropList(list);
        status.Text = "Copied the video file" + (note != null ? $" ({note})" : "") + ". Paste it into a folder, chat or email.";
    }

    static string Unique(string path)
    {
        string dir = Path.GetDirectoryName(path)!, stem = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
        for (int n = 2; File.Exists(path); n++) path = Path.Combine(dir, $"{stem} ({n}){ext}");
        return path;
    }

    /// <summary>Saves the kept part (between the trim handles) as a GIF or WebM.</summary>
    void Export(ExportKind kind)
    {
        SetPlaying(false);
        var start = TimeSpan.FromSeconds(trim.Start);
        var info = Info();
        var length = info.Duration;
        var end = duration > TimeSpan.Zero ? TimeSpan.FromSeconds(trim.End) : length;
        if (end <= start) { start = TimeSpan.Zero; end = length; }
        var dlg = new ExportDialog(app, kind, file, info, start, end, title) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            exported = true;
            status.Text = kind == ExportKind.Gif ? "GIF saved. Save keeps the MP4 as well." : "WebM saved. Save keeps the MP4 as well.";
        }
    }

    void Discard()
    {
        if (MessageBox.Show(this, "Throw this recording away?", "Ready Zoom and Record", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        saved = true;          // nothing to keep
        Close();
    }

    void OnClosing(object? sender, CancelEventArgs e)
    {
        if (busy) { e.Cancel = true; return; }
        if (saved) return;
        if (app.Exiting)
        {
            // Quitting the app: keep the recording rather than lose it.
            try
            {
                Directory.CreateDirectory(app.Settings.VideoFolder);
                string path = Unique(Path.Combine(app.Settings.VideoFolder, DefaultName()));
                File.Copy(file, path);
                saved = true;
            }
            catch (Exception ex) { Log.Error("save on exit", ex); }
            return;
        }
        var r = MessageBox.Show(this, exported ? "Keep the MP4 recording too (you already saved a GIF or WebM)?" : "Save this recording before closing?",
            "Ready Zoom and Record", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (r == MessageBoxResult.Cancel) { e.Cancel = true; return; }
        if (r == MessageBoxResult.Yes)
        {
            // Save once this close has been called off: saving closes the window, which can't happen inside Closing.
            e.Cancel = true;
            Dispatcher.BeginInvoke(() => _ = RunAsync(() => SaveAsync(null)));
        }
    }

}

/// <summary>Cuts a video down to [start, end] with Windows' (hardware) transcoder.</summary>
internal static class VideoTrim
{
    public static async Task RunAsync(StorageFile src, StorageFile dst, TimeSpan start, TimeSpan end, Action<double>? progress)
    {
        // Same picture settings as the recording; the sound spelled out (a profile copied from the file can
        // produce a few broken AAC packets right at the cut).
        var from = await MediaEncodingProfile.CreateFromFileAsync(src);
        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
        profile.Video = from.Video;
        profile.Audio = from.Audio == null ? null : AudioEncodingProperties.CreateAac(AudioCapture.Rate, 2, 160000);
        var t = new MediaTranscoder
        {
            HardwareAccelerationEnabled = true,
            TrimStartTime = start,
            TrimStopTime = end,            // where the kept part ends (a time in the source, not an amount to cut)
        };
        var prep = await t.PrepareFileTranscodeAsync(src, dst, profile);
        if (!prep.CanTranscode) throw new InvalidOperationException($"Windows couldn't trim this video ({prep.FailureReason}).");
        var op = prep.TranscodeAsync();
        if (progress != null) op.Progress = (_, pct) => progress(pct);
        await op;
    }
}

/// <summary>A timeline with a draggable start and end (the part to keep) and the playhead.</summary>
internal sealed class TrimBar : FrameworkElement
{
    public double Duration { get; set; }
    double start, end, position;
    public double Start { get => start; set { start = Math.Clamp(value, 0, Math.Max(0, end - 0.1)); InvalidateVisual(); RangeChanged?.Invoke(); } }
    public double End { get => end; set { end = Math.Clamp(value, start + 0.1, Duration); InvalidateVisual(); RangeChanged?.Invoke(); } }
    public double Position { get => position; set { position = value; InvalidateVisual(); } }
    public event Action<double>? Seek;
    public event Action? RangeChanged;
    int dragging;            // 0 none, 1 start, 2 end, 3 playhead

    static readonly Brush Track = new SolidColorBrush(Color.FromArgb(0x40, 0x80, 0x80, 0x80));
    static readonly Brush Keep = new SolidColorBrush(Color.FromArgb(0x70, 0x2F, 0x6F, 0xE0));
    static readonly Brush Handle = new SolidColorBrush(Color.FromRgb(0x2F, 0x6F, 0xE0));
    static readonly Pen Head = new(Brushes.White, 2);

    public TrimBar()
    {
        Height = 44;
        Margin = new Thickness(0, 0, 0, 8);
        Cursor = Cursors.Hand;
        ToolTip = "Drag the blue ends to trim; click to jump";
    }

    double X(double t) => Duration <= 0 ? 0 : 8 + (ActualWidth - 16) * t / Duration;
    double T(double x) => Duration <= 0 ? 0 : Math.Clamp((x - 8) / (ActualWidth - 16) * Duration, 0, Duration);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRoundedRectangle(Track, null, new Rect(8, 10, Math.Max(0, w - 16), h - 20), 4, 4);
        if (Duration <= 0) return;
        double a = X(start), b = X(end);
        dc.DrawRectangle(Keep, null, new Rect(a, 10, Math.Max(0, b - a), h - 20));
        dc.DrawRoundedRectangle(Handle, null, new Rect(a - 5, 4, 10, h - 8), 3, 3);
        dc.DrawRoundedRectangle(Handle, null, new Rect(b - 5, 4, 10, h - 8), 3, 3);
        double p = X(position);
        dc.DrawLine(Head, new Point(p, 2), new Point(p, h - 2));
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        double x = e.GetPosition(this).X;
        dragging = Math.Abs(x - X(start)) < 10 ? 1 : Math.Abs(x - X(end)) < 10 ? 2 : 3;
        CaptureMouse();
        Move(x);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (dragging != 0) Move(e.GetPosition(this).X);
        else
        {
            double x = e.GetPosition(this).X;
            Cursor = Math.Abs(x - X(start)) < 10 || Math.Abs(x - X(end)) < 10 ? Cursors.SizeWE : Cursors.Hand;
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        dragging = 0;
        ReleaseMouseCapture();
    }

    void Move(double x)
    {
        double t = T(x);
        switch (dragging)
        {
            case 1: Start = t; Seek?.Invoke(start); break;
            case 2: End = t; Seek?.Invoke(end); break;
            case 3: Seek?.Invoke(t); break;
        }
    }
}
