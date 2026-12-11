using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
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
#if DEBUG
    // Testing aid for README screenshots: with READYZOOM_SCREENSHOTS=1 these windows show up in screen pictures
    // (and recordings). Debug builds only.
    static readonly bool InCaptures = Environment.GetEnvironmentVariable("READYZOOM_SCREENSHOTS") == "1";
#else
    const bool InCaptures = false;
#endif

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
            if (!InCaptures) SetWindowDisplayAffinity(h, WDA_EXCLUDEFROMCAPTURE);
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

/// <summary>3, 2, 1 before recording starts. Esc (or Stop: <paramref name="stop"/>) cancels.</summary>
internal static class Countdown
{
    /// <param name="mic">The microphone will be recorded: a level meter shows it can hear you.</param>
    public static async Task<bool> RunAsync(RECT area, int seconds, CancellationToken stop = default, bool mic = false)
    {
        var text = new TextBlock { FontSize = 72, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center };
        var sub = new TextBlock { Text = "Recording starts…  Esc cancels", FontSize = 14, Foreground = Kit.DimText, HorizontalAlignment = HorizontalAlignment.Center };
        var stack = new StackPanel { Margin = new Thickness(36, 14, 36, 18) };
        stack.Children.Add(text);
        stack.Children.Add(sub);
        MicMeter? meter = null;
        if (mic)
        {
            meter = new MicMeter { Width = 190, VerticalAlignment = VerticalAlignment.Center };
            var micRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) };
            micRow.Children.Add(new TextBlock { Text = "\uE720", FontFamily = Kit.Glyphs, FontSize = 15, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
            micRow.Children.Add(meter);
            var micNote = new TextBlock { Text = "Say something: the bar moves when the microphone hears you", FontSize = 12, Foreground = Kit.DimText, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
            meter.Failed += err => { micNote.Text = err; micNote.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x80)); };
            stack.Children.Add(micRow);
            stack.Children.Add(micNote);
            meter.Start();
        }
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
                    if (KeyDown(VK_ESCAPE) || stop.IsCancellationRequested) return false;
                }
            }
            return true;
        }
        finally
        {
            meter?.Stop();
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
        row.Children.Add(Kit.IconButton(Icons.Pen, "Draw on the screen: your drawing is part of the video, the tools aren't" +
                                                   (string.IsNullOrEmpty(app.Settings.HotkeyDraw) ? "" : $" ({Hotkey.Parse(app.Settings.HotkeyDraw)})"), app.ToggleDraw));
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

    /// <summary>Back on top of other always-on-top windows (the drawing window opened over it).</summary>
    public void Raise() => SetWindowPos(new WindowInteropHelper(this).Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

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
        var trimHelp = new TextBlock { Text = "Drag the ends of the bar to trim  ·  I / O set start / end  ·  X cuts out a part", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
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
        actions.Children.Add(Kit.Chip("GIF", "Save the kept part as an animated GIF", () => Do(() => ExportAsync(ExportKind.Gif))));
        actions.Children.Add(Kit.Chip("WebM", "Save the kept part as a WebM video", () => Do(() => ExportAsync(ExportKind.Webm))));
        actions.Children.Add(Kit.Separator());
        actions.Children.Add(Kit.IconButton(Icons.TrimStart, "Start the kept part here, at the playhead (I)", () => Now(TrimHereStart)));
        actions.Children.Add(Kit.IconButton(Icons.TrimEnd, "End the kept part here, at the playhead (O)", () => Now(TrimHereEnd)));
        actions.Children.Add(Kit.IconButton(Icons.Scissors, "Cut out a part, starting at the playhead (X): drag its red ends to change it, right-click it to put it back", () => Now(CutHere)));
        actions.Children.Add(Kit.IconButton(Icons.KeepAll, "Keep it all (undo the trim and the cuts)", () => Now(KeepAll)));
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
                Item("Save as _GIF…", null, () => Do(() => ExportAsync(ExportKind.Gif))),
                Item("Save as _WebM…", null, () => Do(() => ExportAsync(ExportKind.Webm))),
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
                new Separator(),
                Item("_Cut out a part here", "X", () => Now(CutHere), Icons.Scissors),
                Item("_Put back the parts cut out", null, () => Now(() => { trim.ClearCuts(); status.Text = "Nothing is cut out now."; })),
                new Separator(),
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
            // The player doesn't always know how long a very short recording is (a fraction of a second); then the file says.
            if (duration <= TimeSpan.Zero) duration = Info().Duration;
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
        trim.CutsChanged += () => { UpdateTime(); UpdateSizeNote(); };
        tick.Tick += (_, _) =>
        {
            if (playing && player.Position.TotalSeconds >= trim.End) { SetPlaying(false); player.Position = TimeSpan.FromSeconds(trim.End); }
            // Playing skips what is cut out (it stops at a cut that runs to the end).
            if (playing && trim.CutAt(player.Position.TotalSeconds) is { } cut)
            {
                if (cut.B < trim.End - 0.05) player.Position = TimeSpan.FromSeconds(cut.B);
                else { SetPlaying(false); player.Position = TimeSpan.FromSeconds(Math.Max(trim.Start, cut.A)); }
            }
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
            if (saved || !app.Exiting) TempRecordings.Remove(file, EditedPath, JoinedPath);
            else TempRecordings.Remove(JoinedPath);
        };
    }

    bool Trimmed => duration > TimeSpan.Zero && (trim.Start > 0.05 || trim.End < duration.TotalSeconds - 0.05);

    /// <summary>Trimmed, or a part cut out of the middle: saving makes a new file rather than copying the recording.</summary>
    bool Edited => Trimmed || trim.HasCuts;

    /// <summary>How long the kept part is (less what is cut out), in seconds.</summary>
    double KeptNow => trim.HasCuts ? trim.KeptParts().Sum(p => p.B - p.A) : trim.End - trim.Start;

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

    double KeptSeconds(VideoInfo info) => Edited ? KeptNow : info.Duration.TotalSeconds;

    /// <summary>About how big the kept part is now (the recording's size in proportion to the part kept).</summary>
    long EstimatedBytes(VideoInfo info) =>
        info.Duration.TotalSeconds <= 0 ? fileBytes : (long)(fileBytes * Math.Min(1, KeptSeconds(info) / info.Duration.TotalSeconds));

    void UpdateSizeNote() => sizeNote.Text = SizeNote(Limit);

    /// <summary>How big the kept part is, and what saving does with a size limit of <paramref name="limit"/> bytes (0: none).</summary>
    string SizeNote(long limit)
    {
        if (duration <= TimeSpan.Zero) return "";
        var info = Info();
        long est = EstimatedBytes(info);
        string part = Edited ? "The kept part is" : "It is";
        if (limit <= 0) return $"{part} about {SizeText.Bytes(est)}.";
        if (est <= limit * 0.95) return $"{part} about {SizeText.Bytes(est)}: already under {SizeText.Bytes(limit)}.";
        var plan = Mp4Fit.MakePlan(info, KeptSeconds(info), limit);
        return $"{part} about {SizeText.Bytes(est)}. Saving re-encodes it to fit: {plan.Width} × {plan.Height}, {plan.Fps} fps" +
               (plan.Width != info.Width ? " (smaller picture: the limit is tight for this length)." : ".");
    }

    /// <summary>
    /// Before Save and Save as: a small window with "Keep the file under" and how big the video will be, so the limit can be
    /// changed first. False when canceled. Its "Don't ask again" box turns it off (Settings › Recording turns it back on).
    /// </summary>
    bool AskSizeLimit()
    {
        if (!app.Settings.VideoAskLimit) return true;
        SetPlaying(false);
        var w = DialogKit.Make("Save recording", this, app);
        var root = new StackPanel { Margin = new Thickness(22, 16, 22, 18), Width = 430 };
        root.Children.Add(DialogKit.Heading("Keep the file under a size?"));
        root.Children.Add(DialogKit.Dim("For upload limits, such as email or chat. A bigger video is re-encoded to fit as it is saved: " +
                                        "lower bit rate and frame rate first, a smaller picture only if that isn't enough."));
        double chosen = app.Settings.VideoMaxMB;
        var note = DialogKit.Dim("", 13);
        note.Margin = new Thickness(0, 10, 0, 0);
        void ShowNote() => note.Text = SizeNote(chosen > 0 ? (long)(chosen * 1048576) : 0);
        var box = new SizeLimitBox(SizeLimitBox.VideoPresetsMB, chosen, true, 0.5, 150);
        box.Changed += v => { chosen = v; ShowNote(); };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0) };
        row.Children.Add(new TextBlock { Text = "Keep the file under", FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
        row.Children.Add(box);
        root.Children.Add(row);
        root.Children.Add(note);
        var dontAsk = DialogKit.Check("Don't ask again", false, 18);
        root.Children.Add(dontAsk);
        var back = DialogKit.Dim("You can turn this back on in Settings › Recording.");
        back.Margin = new Thickness(28, 0, 0, 0);
        root.Children.Add(back);
        bool ok = false;
        root.Children.Add(DialogKit.Buttons(w, "Save", () => { ok = true; w.DialogResult = true; }));
        w.Content = root;
        ShowNote();
        w.ShowDialog();
        if (!ok) return false;

        if (Math.Abs(chosen - app.Settings.VideoMaxMB) > 1e-9)
        {
            app.Settings.VideoMaxMB = chosen;
            limitBox.ShowValue(chosen);        // the same choice in this window
            UpdateSizeNote();
        }
        if (dontAsk.IsChecked == true) app.Settings.VideoAskLimit = false;
        app.Changed();
        return true;
    }

    static string Fmt(double s) => TimeSpan.FromSeconds(Math.Max(0, s)).ToString(s >= 3600 ? @"h\:mm\:ss\.f" : @"m\:ss\.f");

    void UpdateTime()
    {
        trim.Position = player.Position.TotalSeconds;
        int parts = trim.HasCuts ? trim.KeptParts().Count : 1;
        timeText.Text = $"{Fmt(player.Position.TotalSeconds)} / {Fmt(duration.TotalSeconds)}" +
                        (trim.HasCuts ? $"   ·   keeping {Fmt(KeptNow)}" + (parts > 1 ? $" in {parts} parts" : "")
                         : Trimmed ? $"   ·   keeping {Fmt(trim.Start)} – {Fmt(trim.End)} ({Fmt(trim.End - trim.Start)})" : "");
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
            if (p < trim.Start || p >= trim.End - 0.05) player.Position = TimeSpan.FromSeconds(p = trim.Start);
            if (trim.CutAt(p) is { } cut && cut.B < trim.End - 0.05) player.Position = TimeSpan.FromSeconds(cut.B);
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
            case Key.X when !ctrl: CutHere(); break;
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
    void KeepAll() { trim.ClearCuts(); trim.Start = 0; trim.End = duration.TotalSeconds; UpdateTime(); UpdateSizeNote(); }

    /// <summary>Cuts out a part starting at the playhead (a few seconds, less for a short recording); its red ends can be dragged.</summary>
    void CutHere()
    {
        if (duration <= TimeSpan.Zero) return;
        SetPlaying(false);
        double a = Math.Max(player.Position.TotalSeconds, trim.Start);
        double len = Math.Clamp((trim.End - trim.Start) * 0.15, 0.5, 5);
        double b = Math.Min(a + len, trim.End);
        if (trim.CutAt(a) != null || !trim.AddCut(a, b))
        {
            status.Text = "Move the playhead into the kept part first: a cut starts at the playhead.";
            return;
        }
        status.Text = "The red part is cut out. Drag its ends to change it; right-click it to put it back.";
    }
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
            var from = await SourceAsync();
            // Clearly too big: one re-encode straight from the recording (it trims as well).
            if (limit > 0 && EstimatedBytes(info) > limit * 0.95) return await FitAsync(dest, limit, from);
            if (from.Whole) File.Copy(from.File, dest, true);
            else
            {
                status.Text = "Trimming…";
                progress.Visibility = Visibility.Visible;
                progress.Value = 0;
                var src = await StorageFile.GetFileFromPathAsync(from.File);
                var folder = await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(dest)!);
                var dst = await folder.CreateFileAsync(Path.GetFileName(dest), CreationCollisionOption.ReplaceExisting);
                await VideoTrim.RunAsync(src, dst, from.Start, from.End, pct => Dispatcher.BeginInvoke(() => progress.Value = pct));
            }
            // The estimate was close and the result came out over: fit it after all.
            if (limit > 0 && new FileInfo(dest).Length > limit) return await FitAsync(dest, limit, from);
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

    /// <summary>What saving starts from: the recording and the part kept, or (with parts cut out) the kept parts joined.</summary>
    sealed record Source(string File, TimeSpan Start, TimeSpan End, VideoInfo Info, bool Whole);

    string? joinedKey;          // the kept parts the joined file was made from

    /// <summary>Where the kept parts are joined (beside the temporary recording, removed with it).</summary>
    string JoinedPath => Path.Combine(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file) + " (joined).mp4");

    async Task<Source> SourceAsync()
    {
        var info = Info();
        if (!trim.HasCuts)
            return Trimmed ? new Source(file, TimeSpan.FromSeconds(trim.Start), TimeSpan.FromSeconds(trim.End), info, false)
                           : new Source(file, TimeSpan.Zero, info.Duration, info, true);
        var parts = trim.KeptParts();
        if (parts.Count == 0) throw new InvalidOperationException("nothing is left: every part is cut out. Right-click a red part to put it back.");
        string key = string.Join(";", parts.Select(p => $"{p.A:0.000}-{p.B:0.000}"));
        if (key != joinedKey || !File.Exists(JoinedPath))
        {
            status.Text = parts.Count > 1 ? "Joining the kept parts…" : "Cutting…";
            progress.Visibility = Visibility.Visible;
            progress.Value = 0;
            await VideoJoin.RunAsync(file, JoinedPath, parts.Select(p => (TimeSpan.FromSeconds(p.A), TimeSpan.FromSeconds(p.B))).ToList(),
                                     pct => Dispatcher.BeginInvoke(() => progress.Value = pct));
            joinedKey = key;
            Log.Write($"Recording: joined {parts.Count} kept part(s), {parts.Sum(p => p.B - p.A):0.0} s");
        }
        TimeSpan length;
        using (var r = new MfReader(JoinedPath)) length = r.Duration;
        return new Source(JoinedPath, TimeSpan.Zero, length, info with { Duration = length }, true);
    }

    async Task<string> FitAsync(string dest, long limit, Source from)
    {
        progress.Visibility = Visibility.Visible;
        progress.Value = 0;
        var info = from.Info;
        var r = await Mp4Fit.RunAsync(from.File, dest, from.Start, from.End, info, limit,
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
        if (path == null && !AskSizeLimit()) return;      // Save as asks before its file window
        string folder = app.Settings.VideoFolder;
        path ??= Unique(Path.Combine(folder, DefaultName()));
        string? note = await ProduceAsync(path);
        saved = true;
        app.NotifySaved(path, note);
        Close();
    }

    async Task SaveAsAsync()
    {
        if (!AskSizeLimit()) return;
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
        if (Edited || (Limit > 0 && fileBytes > Limit))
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

    /// <summary>Saves the kept part (between the trim handles, less what is cut out) as a GIF or WebM.</summary>
    async Task ExportAsync(ExportKind kind)
    {
        SetPlaying(false);
        string from = file;
        var start = TimeSpan.FromSeconds(trim.Start);
        var info = Info();
        var length = info.Duration;
        var end = duration > TimeSpan.Zero ? TimeSpan.FromSeconds(trim.End) : length;
        if (end <= start) { start = TimeSpan.Zero; end = length; }
        if (trim.HasCuts)
        {
            busy = true;
            actions.IsEnabled = menuBar.IsEnabled = limitBox.IsEnabled = false;
            try
            {
                var joined = await SourceAsync();
                (from, start, end, info) = (joined.File, joined.Start, joined.End, joined.Info);
            }
            finally
            {
                busy = false;
                actions.IsEnabled = menuBar.IsEnabled = limitBox.IsEnabled = true;
                progress.Visibility = Visibility.Collapsed;
                status.Text = "";
            }
        }
        var dlg = new ExportDialog(app, kind, from, info, start, end, title) { Owner = this };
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

/// <summary>Joins parts of a video into one file (cutting out what lies between them) with Windows' video editing.</summary>
internal static class VideoJoin
{
    public static async Task RunAsync(string src, string dst, System.Collections.Generic.IReadOnlyList<(TimeSpan Start, TimeSpan End)> parts,
                                      Action<double>? progress)
    {
        if (parts.Count == 0) throw new InvalidOperationException("Nothing is left to save: every part is cut out.");
        var file = await StorageFile.GetFileFromPathAsync(src);
        var comp = new Windows.Media.Editing.MediaComposition();
        foreach (var (a, b) in parts)
        {
            var clip = await Windows.Media.Editing.MediaClip.CreateFromFileAsync(file);
            var length = clip.OriginalDuration;
            clip.TrimTimeFromStart = a < TimeSpan.Zero ? TimeSpan.Zero : a;
            var fromEnd = length - b;
            clip.TrimTimeFromEnd = fromEnd < TimeSpan.Zero ? TimeSpan.Zero : fromEnd;
            comp.Clips.Add(clip);
        }
        // The same picture settings as the recording, and the sound spelled out (as VideoTrim does).
        var from = await MediaEncodingProfile.CreateFromFileAsync(file);
        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
        profile.Video = from.Video;
        profile.Audio = from.Audio == null ? null : AudioEncodingProperties.CreateAac(AudioCapture.Rate, 2, 160000);
        var folder = await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(dst)!);
        var outFile = await folder.CreateFileAsync(Path.GetFileName(dst), CreationCollisionOption.ReplaceExisting);
        var op = comp.RenderToFileAsync(outFile, Windows.Media.Editing.MediaTrimmingPreference.Precise, profile);
        if (progress != null) op.Progress = (_, pct) => progress(pct);
        var result = await op;
        if (result != TranscodeFailureReason.None) throw new InvalidOperationException($"Windows couldn't join the kept parts ({result}).");
    }
}

/// <summary>
/// A timeline with a draggable start and end (the part to keep), parts cut out of the middle (red, with ends of their
/// own; right-click one to put it back) and the playhead.
/// </summary>
internal sealed class TrimBar : FrameworkElement
{
    public sealed class Cut { public double A, B; }

    public double Duration { get; set; }
    public System.Collections.Generic.List<Cut> Cuts { get; } = new();
    double start, end, position;
    Cut? dragCut;
    const double MinKept = 0.1;          // seconds: the start and end handles stay at least this far apart
    public double Start { get => start; set { start = Math.Clamp(value, 0, Math.Max(0, end - MinKept)); InvalidateVisual(); RangeChanged?.Invoke(); } }
    // A recording shorter than MinKept (or one whose length isn't known, 0) keeps all of it rather than failing.
    public double End
    {
        get => end;
        set { double max = Math.Max(0, Duration); end = Math.Clamp(value, Math.Min(start + MinKept, max), max); InvalidateVisual(); RangeChanged?.Invoke(); }
    }
    public double Position { get => position; set { position = value; InvalidateVisual(); } }
    public event Action<double>? Seek;
    public event Action? RangeChanged;
    int dragging;            // 0 none, 1 start, 2 end, 3 playhead, 4 a cut's start, 5 a cut's end

    static readonly Brush Track = new SolidColorBrush(Color.FromArgb(0x40, 0x80, 0x80, 0x80));
    static readonly Brush Keep = new SolidColorBrush(Color.FromArgb(0x70, 0x2F, 0x6F, 0xE0));
    static readonly Brush Handle = new SolidColorBrush(Color.FromRgb(0x2F, 0x6F, 0xE0));
    static readonly Pen Head = new(Brushes.White, 2);
    static readonly Brush CutFill = MakeHatch();
    static readonly Brush CutHandle = new SolidColorBrush(Color.FromRgb(0xE5, 0x39, 0x35));

    /// <summary>Red stripes: what is cut out.</summary>
    static Brush MakeHatch()
    {
        var g = new DrawingGroup();
        g.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromArgb(0x90, 0x60, 0x10, 0x10)), null, new RectangleGeometry(new Rect(0, 0, 8, 8))));
        g.Children.Add(new GeometryDrawing(null, new Pen(new SolidColorBrush(Color.FromRgb(0xE5, 0x39, 0x35)), 2), new LineGeometry(new Point(0, 8), new Point(8, 0))));
        var b = new DrawingBrush(g) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 8, 8), ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.None };
        b.Freeze();
        return b;
    }

    /// <summary>A cut or the list of cuts changed.</summary>
    public event Action? CutsChanged;

    /// <summary>Cuts out [a, b]. False when that leaves (almost) nothing to cut.</summary>
    public bool AddCut(double a, double b)
    {
        a = Math.Clamp(a, 0, Duration);
        b = Math.Clamp(b, 0, Duration);
        if (b - a < MinKept) return false;
        Cuts.Add(new Cut { A = a, B = b });
        InvalidateVisual();
        CutsChanged?.Invoke();
        return true;
    }

    public void ClearCuts()
    {
        if (Cuts.Count == 0) return;
        Cuts.Clear();
        InvalidateVisual();
        CutsChanged?.Invoke();
    }

    /// <summary>The cut the time is in, if any.</summary>
    public Cut? CutAt(double t) => Cuts.Find(c => t >= c.A && t < c.B);

    /// <summary>The parts kept: from the start to the end, less what is cut out (cuts that overlap count once).</summary>
    public System.Collections.Generic.List<(double A, double B)> KeptParts()
    {
        var parts = new System.Collections.Generic.List<(double, double)>();
        double at = start;
        foreach (var c in Cuts.OrderBy(c => c.A))
        {
            if (c.B <= at) continue;
            if (c.A >= end) break;
            if (c.A > at + 0.01) parts.Add((at, Math.Min(c.A, end)));
            at = Math.Max(at, c.B);
        }
        if (end > at + 0.01) parts.Add((at, end));
        return parts;
    }

    /// <summary>Some cut lies between the start and the end.</summary>
    public bool HasCuts => Cuts.Any(c => c.B > start && c.A < end);

    public TrimBar()
    {
        Height = 44;
        Margin = new Thickness(0, 0, 0, 8);
        Cursor = Cursors.Hand;
        ToolTip = "Drag the blue ends to trim; click to jump. Red parts are cut out: drag their ends, right-click one to put it back.";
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
        foreach (var c in Cuts)
        {
            double ca = X(c.A), cb = X(c.B);
            dc.DrawRectangle(CutFill, null, new Rect(ca, 10, Math.Max(0, cb - ca), h - 20));
            dc.DrawRoundedRectangle(CutHandle, null, new Rect(ca - 3, 7, 6, h - 14), 2, 2);
            dc.DrawRoundedRectangle(CutHandle, null, new Rect(cb - 3, 7, 6, h - 14), 2, 2);
        }
        dc.DrawRoundedRectangle(Handle, null, new Rect(a - 5, 4, 10, h - 8), 3, 3);
        dc.DrawRoundedRectangle(Handle, null, new Rect(b - 5, 4, 10, h - 8), 3, 3);
        double p = X(position);
        dc.DrawLine(Head, new Point(p, 2), new Point(p, h - 2));
    }

    /// <summary>The cut end under x: (the cut, true for its start).</summary>
    (Cut cut, bool isStart)? CutEndAt(double x)
    {
        foreach (var c in Cuts)
        {
            if (Math.Abs(x - X(c.A)) < 7) return (c, true);
            if (Math.Abs(x - X(c.B)) < 7) return (c, false);
        }
        return null;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        double x = e.GetPosition(this).X;
        dragCut = null;
        if (CutEndAt(x) is var (cut, isStart)) { dragCut = cut; dragging = isStart ? 4 : 5; }
        else dragging = Math.Abs(x - X(start)) < 10 ? 1 : Math.Abs(x - X(end)) < 10 ? 2 : 3;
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
            Cursor = CutEndAt(x) != null || Math.Abs(x - X(start)) < 10 || Math.Abs(x - X(end)) < 10 ? Cursors.SizeWE : Cursors.Hand;
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        bool cutMoved = dragging is 4 or 5;
        dragging = 0;
        dragCut = null;
        ReleaseMouseCapture();
        if (cutMoved) CutsChanged?.Invoke();
    }

    /// <summary>Right-click a red part: puts it back.</summary>
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        double t = T(e.GetPosition(this).X);
        var c = CutEndAt(e.GetPosition(this).X)?.cut ?? CutAt(t);
        if (c == null) return;
        Cuts.Remove(c);
        InvalidateVisual();
        CutsChanged?.Invoke();
        e.Handled = true;
    }

    void Move(double x)
    {
        double t = T(x);
        switch (dragging)
        {
            case 1: Start = t; Seek?.Invoke(start); break;
            case 2: End = t; Seek?.Invoke(end); break;
            case 3: Seek?.Invoke(t); break;
            case 4 when dragCut != null: dragCut.A = Math.Min(t, dragCut.B - MinKept); InvalidateVisual(); Seek?.Invoke(dragCut.A); break;
            case 5 when dragCut != null: dragCut.B = Math.Max(t, dragCut.A + MinKept); InvalidateVisual(); Seek?.Invoke(dragCut.B); break;
        }
    }
}
