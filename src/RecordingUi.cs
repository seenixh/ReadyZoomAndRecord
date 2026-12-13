using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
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
    readonly string? title;             // the first recording's (a window recording's window title), for the file name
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

    /// <summary>One recording in the window (Add recording puts more in): its file and, while another one is shown, its trim.</summary>
    sealed class Take
    {
        public required string File;
        public required VideoInfo Video;
        public required string Info;
        public long Bytes;
        public TimeSpan Duration;                     // from the player once shown, else read from the file
        public double Start, End = -1;                // the kept part while another recording is shown (-1: all of it)
        public System.Collections.Generic.List<(double A, double B)> Cuts = new();
        public ImageSource? Thumb;
        public System.Collections.Generic.List<VideoEdit> Edits = new();   // its effects, in its own time and pixels
    }

    // The recordings, in the order the saved video plays them; the one shown is in the player and the trim bar.
    readonly System.Collections.Generic.List<Take> clips = new();
    readonly System.Collections.Generic.List<string> dropped = new();     // taken out of the video (their files go when the window closes)
    Take cur;
    readonly string first;              // the first recording's file: the joined and edited copies are named after it
    string file => cur.File;
    VideoInfo video => cur.Video;
    long fileBytes => cur.Bytes;
    bool Multi => clips.Count > 1;
    readonly TextBlock sub = new() { FontSize = 13, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 2) };
    readonly StackPanel strip = new() { Orientation = Orientation.Horizontal };
    readonly DockPanel stripHost = new() { Margin = new Thickness(0, 0, 0, 10), Visibility = Visibility.Collapsed };

    // Effects (text, arrows, boxes, blur, zoom), each recording its own: drawn over the video, timed on the lane under the trim bar.
    readonly EditLayer layer = new();
    readonly EditLane lane = new();
    readonly Grid zoomHost = new();               // the video and the blur preview, enlarged while a zoom is shown
    readonly Grid zoomClip = new();
    readonly Canvas blurs = new() { IsHitTestVisible = false };
    readonly Canvas typingHost = new();
    readonly Border videoBox;                     // the player on a see-through background, which the blur preview copies
    readonly System.Collections.Generic.Dictionary<EditKind, Border> toolButtons = new();
    readonly Border colorButton;
    static Color effectColor = Annotator.Palette[0];
    string overlayKey = "";
    double shownTime = -1;
    Rect shownView;
    TextBox? typing;
    VideoEdit? typingEdit;
    string typingOld = "";
    bool typingNew;

    /// <summary>The window is closed (a recording being added can't come back to it).</summary>
    public bool IsClosed { get; private set; }

    /// <summary>How many recordings it holds.</summary>
    public int Count => clips.Count;

    public RecordingWindow(App app, string file, string info, string? title, VideoInfo video)
    {
        this.app = app;
        this.title = title;
        first = file;
        cur = NewTake(file, info, video);
        clips.Add(cur);
        Title = "Ready Zoom and Record recording";
        ThemeMode = ThemeMode.Dark;         // dark like the picture editor, with the same menu bar and toolbar
        if (app.WindowIcon != null) Icon = app.WindowIcon;
        // Taller than the picture's shape needs: the trim bar, the effects lane and the size line go below it.
        Width = 920; Height = Math.Min(780, SystemParameters.WorkArea.Height - 16); MinWidth = 640; MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var root = new DockPanel { Margin = new Thickness(18, 12, 18, 14) };
        void Do(Func<Task> a) { if (!busy) _ = RunAsync(a); }
        void Now(Action a) { if (!busy) a(); }
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        // Add recording: colored, so it isn't overlooked (as the save menu's Layout button).
        var addContent = new StackPanel { Orientation = Orientation.Horizontal };
        addContent.Children.Add(new TextBlock { Text = "\uE710", FontFamily = Kit.Glyphs, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        addContent.Children.Add(new TextBlock { Text = "Add recording", FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        var addButton = new Button
        {
            Content = addContent, Padding = new Thickness(12, 5, 12, 5), VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Record another video (a region, a window or the screen) and add it after this one. Each recording keeps its own " +
                      "trim; Save joins them into one video.",
        };
        if (TryFindResource("AccentButtonStyle") is Style accent) addButton.Style = accent;
        addButton.Click += (_, _) => Now(AddRecording);
        DockPanel.SetDock(addButton, Dock.Right);
        head.Children.Add(addButton);
        var titles = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = "Recording", FontSize = 18, FontWeight = FontWeights.SemiBold });
        sub.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        titles.Children.Add(sub);
        head.Children.Add(titles);
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);
        ShowHead();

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
        // With more than one recording: a tile for each, in the order the saved video plays them.
        var stripHelp = new TextBlock
        {
            Text = "The saved video plays these one after another. Click one to trim it; right-click to move it or take it out.",
            FontSize = 12, Margin = new Thickness(0, 0, 0, 6),
        };
        stripHelp.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        DockPanel.SetDock(stripHelp, Dock.Top);
        stripHost.Children.Add(stripHelp);
        stripHost.Children.Add(new ScrollViewer
        {
            Content = strip, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        });
        bottom.Children.Add(stripHost);
        bottom.Children.Add(trim);
        bottom.Children.Add(lane);
        bottom.Children.Add(controls);

        // Keep the saved file under a size (Settings › Recording has the same choice).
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

        videoBox = new Border { Background = Brushes.Transparent, Child = player };
        zoomHost.Children.Add(videoBox);
        zoomHost.Children.Add(blurs);
        zoomClip.Children.Add(zoomHost);
        var stage = new Grid();
        stage.Children.Add(zoomClip);
        stage.Children.Add(layer);
        stage.Children.Add(typingHost);
        stage.SizeChanged += (_, _) => { overlayKey = ""; UpdateOverlays(); };
        var screen = new Border { Background = Brushes.Black, CornerRadius = new CornerRadius(6), Child = stage, ClipToBounds = true };
        root.Children.Add(screen);

        // On top, as in the picture editor: a menu bar with every command and its shortcut, and a toolbar.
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
        void AddTool(EditKind k, string icon, string tip)
        {
            var b = Kit.IconButton(icon, tip, () => Now(() => SetTool(layer.Tool == k ? null : k)));
            toolButtons[k] = b;
            actions.Children.Add(b);
        }
        AddTool(EditKind.Text, Icons.Text, "Text: click on the video where it goes, then type (T)");
        AddTool(EditKind.Arrow, Icons.Arrow, "Arrow: drag on the video from where it starts to what it points at (A)");
        AddTool(EditKind.Box, Icons.Rectangle, "Box: drag on the video around something to point it out (R)");
        AddTool(EditKind.Blur, Icons.Blur, "Blur: drag on the video over something to hide, such as a name or a password (B)");
        AddTool(EditKind.Zoom, Icons.Zoom, "Zoom: drag on the video around the part to show up close; the video glides in and back out (Z)");
        colorButton = Kit.Button(Kit.Swatch(effectColor), "Color of texts, arrows and boxes", () => Now(OpenColors));
        actions.Children.Add(colorButton);
        actions.Children.Add(Kit.Separator());
        actions.Children.Add(Kit.GlyphButton("\uE710", "Add another recording after this one: Save joins them into one video", () => Now(AddRecording), 15));
        actions.Children.Add(Kit.IconButton(Icons.Trash, "Discard: throw the recording away (all of them, when you added more)", () => Now(Discard)));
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
            MenuHead("_Effects",
                Item("_Text", "T", () => Now(() => SetTool(EditKind.Text)), Icons.Text),
                Item("_Arrow", "A", () => Now(() => SetTool(EditKind.Arrow)), Icons.Arrow),
                Item("_Box", "R", () => Now(() => SetTool(EditKind.Box)), Icons.Rectangle),
                Item("B_lur", "B", () => Now(() => SetTool(EditKind.Blur)), Icons.Blur),
                Item("_Zoom", "Z", () => Now(() => SetTool(EditKind.Zoom)), Icons.Zoom),
                new Separator(),
                ColorMenu(),
                new Separator(),
                Item("_Start it at the playhead", "[", () => Now(() => TimeSelected(true))),
                Item("_End it at the playhead", "]", () => Now(() => TimeSelected(false))),
                Item("_Delete the selected effect", "Delete", () => Now(() => DeleteSelected())),
                new Separator(),
                Item("_Remove every effect from this recording…", null, () => Now(RemoveAllEffects))),
            MenuHead("_Recordings",
                Item("_Add another recording…", null, () => Now(AddRecording)),
                new Separator(),
                Item("_Previous recording", "Page Up", () => Now(() => Go(-1))),
                Item("_Next recording", "Page Down", () => Now(() => Go(1))),
                new Separator(),
                Item("Move it _earlier", "Ctrl+Page Up", () => Now(() => Move(cur, -1))),
                Item("Move it _later", "Ctrl+Page Down", () => Now(() => Move(cur, 1))),
                Item("_Take it out of the video…", "Delete", () => Now(() => TakeOut(cur)))),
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
            cur.Duration = duration;
            double len = duration.TotalSeconds;
            trim.Load(len, cur.Start, cur.End < 0 ? len : Math.Min(cur.End, len), cur.Cuts);     // its own trim (all of it the first time)
            player.Pause();
            player.Position = TimeSpan.FromSeconds(trim.Start);
            lane.Duration = len;
            lane.Refresh();
            UpdateTime();
            UpdateSizeNote();
            ShowStrip();
        };
        player.MediaEnded += (_, _) => { SetPlaying(false); player.Position = TimeSpan.FromSeconds(trim.Start); };
        player.MediaFailed += (_, e) => status.Text = "This PC can't preview the video here: " + e.ErrorException?.Message + " (saving still works).";
        player.Play();                     // loads the first frame
        trim.Seek += t => { player.Position = TimeSpan.FromSeconds(t); UpdateTime(); };
        trim.RangeChanged += () => { UpdateTime(); UpdateSizeNote(); ShowStrip(); };
        trim.CutsChanged += () => { UpdateTime(); UpdateSizeNote(); ShowStrip(); };
        layer.Color = effectColor;
        layer.Created += OnCreated;
        layer.SelectedChanged += e => { lane.Selected = e; lane.InvalidateVisual(); OnSelected(e); };
        lane.SelectedChanged += e => { layer.Selected = e; OnSelected(e); };
        layer.Changed += () => { lane.InvalidateVisual(); UpdateOverlays(); };
        lane.Changed += () => { layer.InvalidateVisual(); UpdateOverlays(); };
        lane.Seek += t => { player.Position = TimeSpan.FromSeconds(t); UpdateTime(); };
        layer.EditText += e => BeginTyping(e, false);
        lane.EditText += e => BeginTyping(e, false);
        lane.Menu += (e, _) => EffectMenu(e);
        // A click anywhere but the text being typed finishes it (the video and the bars can't take the keyboard).
        PreviewMouseDown += (_, m) =>
        {
            if (typing != null && !(m.OriginalSource is Visual v && (ReferenceEquals(v, typing) || typing.IsAncestorOf(v)))) EndTyping(true, true);
        };
        ShowEffects();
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
            IsClosed = true;
            tick.Stop();
            player.Close();
            app.RecordingTargetClosed(this);
            // Kept when quitting the app and the copy to the video folder failed: then they're the only ones.
            if (saved || !app.Exiting) TempRecordings.Remove([.. clips.Select(c => c.File), .. dropped, EditedPath, JoinedPath, EffectsPath]);
            else TempRecordings.Remove([.. dropped, JoinedPath, EffectsPath]);
        };
        LoadThumb(cur);
    }

    Take NewTake(string path, string info, VideoInfo v) => new() { File = path, Info = info, Video = v, Bytes = new FileInfo(path).Length };

    // ------------------------------------------------------------------ more than one recording (Add recording)

    /// <summary>Add recording: the window goes away while another recording is made (the bar at the top of the screen starts it).</summary>
    public void AddRecording()
    {
        if (busy) return;
        SetPlaying(false);
        app.BeginAddRecording(this);
    }

    /// <summary>Back after Add recording, without a new one.</summary>
    public void ComeBack()
    {
        if (IsClosed) return;
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    /// <summary>A recording made after Add recording: it goes after the others and is shown, to trim it.</summary>
    public void Append(string path, string info, VideoInfo v)
    {
        var c = NewTake(path, info, v);
        clips.Add(c);
        joinedKey = null;
        ComeBack();
        Select(c);
        LoadThumb(c);
        var f = clips[0].Video;
        status.Text = (clips.Count == 2
                          ? "Added. Each recording keeps its own trim: click one above the bar to trim it. Save joins them into one video, in this order."
                          : $"Added recording {clips.Count}. Save joins them into one video, in this order.") +
                      (v.Width != f.Width || v.Height != f.Height
                          ? $" This one is {v.Width} × {v.Height}: the video is the first recording's size ({f.Width} × {f.Height}), so it is fitted in."
                          : "");
        Log.Write($"Recording: added recording {clips.Count} ({v.Width} x {v.Height})");
    }

    /// <summary>Shows another recording in the player and the trim bar; the one shown keeps its trim.</summary>
    void Select(Take c)
    {
        if (c == cur) return;
        SetPlaying(false);
        EndTyping(true, false);
        SetTool(null);
        KeepTrim();
        cur = c;
        duration = c.Duration;
        double len = c.Duration.TotalSeconds;
        trim.Load(len, c.Start, c.End < 0 ? len : Math.Min(c.End, len), c.Cuts);       // until the player has opened it
        player.Source = new Uri(c.File);
        player.Play();                     // loads the first frame (opening pauses it)
        ShowEffects();
        ShowHead();
        ShowStrip();
        UpdateTime();
        UpdateSizeNote();
    }

    /// <summary>The trim of the recording shown, kept with it (before showing another one).</summary>
    void KeepTrim()
    {
        if (duration <= TimeSpan.Zero) return;
        cur.Start = trim.Start;
        cur.End = trim.End;
        cur.Cuts = trim.Cuts.Select(k => (k.A, k.B)).ToList();
    }

    void Go(int step)
    {
        int i = clips.IndexOf(cur) + step;
        if (i >= 0 && i < clips.Count) Select(clips[i]);
    }

    void Move(Take c, int step)
    {
        int i = clips.IndexOf(c), j = i + step;
        if (i < 0 || j < 0 || j >= clips.Count) return;
        clips.RemoveAt(i);
        clips.Insert(j, c);
        joinedKey = null;
        ShowHead();
        ShowStrip();
        UpdateTime();
        UpdateSizeNote();
        var f = clips[0].Video;
        status.Text = $"Moved: it plays {(j == 0 ? "first" : j == clips.Count - 1 ? "last" : $"as number {j + 1}")}." +
                      (clips.Any(k => k.Video.Width != f.Width || k.Video.Height != f.Height) ? $" The video is the first recording's size ({f.Width} × {f.Height})." : "");
    }

    void TakeOut(Take c)
    {
        if (!Multi) { Discard(); return; }
        int i = clips.IndexOf(c);
        if (MessageBox.Show(this, $"Take recording {i + 1} out of the video? It is thrown away.", "Ready Zoom and Record",
                            MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        if (c == cur) Select(clips[i + 1 < clips.Count ? i + 1 : i - 1]);
        clips.Remove(c);
        dropped.Add(c.File);
        joinedKey = null;
        ShowHead();
        ShowStrip();
        UpdateTime();
        UpdateSizeNote();
        status.Text = Multi ? $"Taken out. {clips.Count} recordings are left." : "Taken out. One recording is left.";
    }

    /// <summary>The line beside "Recording": which one is shown, and its size, frame rate and sound.</summary>
    void ShowHead() => sub.Text = "   " + (Multi ? $"{clips.IndexOf(cur) + 1} of {clips.Count}  ·  " : "") + cur.Info;

    /// <summary>A recording's length (the one shown: as the player has it).</summary>
    TimeSpan Length(Take c)
    {
        if (c == cur && duration > TimeSpan.Zero) return duration;
        if (c.Duration <= TimeSpan.Zero)
        {
            try { using var r = new MfReader(c.File); c.Duration = r.Duration; } catch (Exception ex) { Log.Error("recording length", ex); }
        }
        return c.Duration;
    }

    /// <summary>A recording's kept parts in seconds (the one shown: as the trim bar has them now).</summary>
    System.Collections.Generic.List<(double A, double B)> PartsOf(Take c)
    {
        if (c == cur && duration > TimeSpan.Zero) return trim.KeptParts();
        double len = Length(c).TotalSeconds;
        if (len <= 0) return new();
        return TrimBar.KeptParts(c.Start, c.End < 0 ? len : Math.Min(c.End, len), c.Cuts);
    }

    /// <summary>How long the joined video is: every recording's kept parts.</summary>
    double KeptAll() => clips.Sum(c => PartsOf(c).Sum(p => p.B - p.A));

    /// <summary>About how big the joined video is (each recording's size in proportion to the part kept).</summary>
    long EstimatedAll() => clips.Sum(c =>
    {
        double len = Length(c).TotalSeconds;
        return len <= 0 ? c.Bytes : (long)(c.Bytes * Math.Min(1, PartsOf(c).Sum(p => p.B - p.A) / len));
    });

    /// <summary>What the joined video will be: the first recording's picture, sound if any has it, and the length of them all.</summary>
    VideoInfo AllInfo()
    {
        if (!Multi) return Info();
        return clips[0].Video with { HasAudio = clips.Any(c => c.Video.HasAudio), Duration = TimeSpan.FromSeconds(clips.Sum(c => Length(c).TotalSeconds)) };
    }

    /// <summary>The tiles above the trim bar (only with more than one recording).</summary>
    void ShowStrip()
    {
        stripHost.Visibility = Multi ? Visibility.Visible : Visibility.Collapsed;
        strip.Children.Clear();
        if (!Multi) return;
        for (int i = 0; i < clips.Count; i++)
        {
            var c = clips[i];
            var box = new StackPanel();
            box.Children.Add(new Border
            {
                Width = 96, Height = 54, Background = Brushes.Black, CornerRadius = new CornerRadius(3), ClipToBounds = true,
                Child = c.Thumb == null ? null : new Image { Source = c.Thumb, Stretch = Stretch.Uniform },
            });
            double len = Length(c).TotalSeconds, kept = PartsOf(c).Sum(p => p.B - p.A);
            box.Children.Add(new TextBlock
            {
                Text = $"{i + 1}    " + (len > 0 && Math.Abs(kept - len) > 0.05 ? $"{Fmt(kept)} of {Fmt(len)}" : Fmt(len)),
                FontSize = 12, Margin = new Thickness(2, 4, 0, 0),
            });
            var tile = new Border
            {
                Child = box, Padding = new Thickness(4), Margin = new Thickness(0, 0, 8, 0), CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(2), Cursor = Cursors.Hand,
                ToolTip = $"Recording {i + 1}: {c.Info}. Click to trim it; right-click to move it or take it out.",
            };
            tile.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
            if (c == cur) tile.SetResourceReference(Border.BorderBrushProperty, "AccentFillColorDefaultBrush");
            else tile.BorderBrush = Brushes.Transparent;
            tile.MouseLeftButtonUp += (_, _) => { if (!busy) Select(c); };
            var menu = new ContextMenu();
            menu.Items.Add(Item("Move it _earlier", null, () => { if (!busy) Move(c, -1); }));
            menu.Items.Add(Item("Move it _later", null, () => { if (!busy) Move(c, 1); }));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("_Take it out of the video…", null, () => { if (!busy) TakeOut(c); }));
            ((MenuItem)menu.Items[0]).IsEnabled = i > 0;
            ((MenuItem)menu.Items[1]).IsEnabled = i < clips.Count - 1;
            tile.ContextMenu = menu;
            strip.Children.Add(tile);
        }
        // The last tile adds one more.
        var plus = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        plus.Children.Add(new TextBlock { Text = "\uE710", FontFamily = Kit.Glyphs, FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center });
        plus.Children.Add(new TextBlock { Text = "Add", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) });
        var add = new Border
        {
            Child = plus, Width = 72, Padding = new Thickness(4), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1),
            Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = "Record another video and add it at the end",
        };
        add.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        add.MouseLeftButtonUp += (_, _) => { if (!busy) AddRecording(); };
        strip.Children.Add(add);
    }

    async void LoadThumb(Take c)
    {
        try
        {
            c.Thumb = await Task.Run(() => Thumb(c.File));
            if (Multi) ShowStrip();
        }
        catch (Exception ex) { Log.Error("recording thumbnail", ex); }
    }

    /// <summary>A small picture of the recording's first frame, for its tile.</summary>
    static ImageSource Thumb(string path)
    {
        using var r = new MfReader(path);
        if (!r.Next(out _)) throw new InvalidOperationException("no frames");
        var px = new uint[r.Width * r.Height];
        r.Frame(px);
        var full = BitmapSource.Create(r.Width, r.Height, 96, 96, PixelFormats.Bgr32, null, px, r.Width * 4);
        double k = 108.0 / r.Height;              // twice the tile's height, for high-DPI screens
        var small = new WriteableBitmap(new TransformedBitmap(full, new ScaleTransform(k, k)));
        small.Freeze();
        return small;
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

    double KeptSeconds(VideoInfo info) => Multi ? KeptAll() : Edited ? KeptNow : info.Duration.TotalSeconds;

    /// <summary>About how big the kept part is now (the recording's size in proportion to the part kept).</summary>
    long EstimatedBytes(VideoInfo info) =>
        Multi ? EstimatedAll() :
        info.Duration.TotalSeconds <= 0 ? fileBytes : (long)(fileBytes * Math.Min(1, KeptSeconds(info) / info.Duration.TotalSeconds));

    void UpdateSizeNote() => sizeNote.Text = SizeNote(Limit);

    /// <summary>How big the kept part is, and what saving does with a size limit of <paramref name="limit"/> bytes (0: none).</summary>
    string SizeNote(long limit)
    {
        if (duration <= TimeSpan.Zero) return "";
        var info = AllInfo();
        long est = EstimatedBytes(info);
        string part = Multi ? $"The {clips.Count} recordings joined are" : Edited ? "The kept part is" : "It is";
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
                         : Trimmed ? $"   ·   keeping {Fmt(trim.Start)} – {Fmt(trim.End)} ({Fmt(trim.End - trim.Start)})" : "") +
                        (Multi ? $"   ·   all {clips.Count}: {Fmt(KeptAll())}" : "");
        UpdateOverlays();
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
        if (Keyboard.FocusedElement is TextBox) return;     // typing (a text effect, the size box)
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
            case Key.PageUp when ctrl: Move(cur, -1); break;
            case Key.PageDown when ctrl: Move(cur, 1); break;
            case Key.PageUp: Go(-1); break;
            case Key.PageDown: Go(1); break;
            case Key.T when !ctrl: SetTool(layer.Tool == EditKind.Text ? null : EditKind.Text); break;
            case Key.A when !ctrl: SetTool(layer.Tool == EditKind.Arrow ? null : EditKind.Arrow); break;
            case Key.R when !ctrl: SetTool(layer.Tool == EditKind.Box ? null : EditKind.Box); break;
            case Key.B when !ctrl: SetTool(layer.Tool == EditKind.Blur ? null : EditKind.Blur); break;
            case Key.Z when !ctrl: SetTool(layer.Tool == EditKind.Zoom ? null : EditKind.Zoom); break;
            case Key.OemOpenBrackets: TimeSelected(true); break;
            case Key.OemCloseBrackets: TimeSelected(false); break;
            case Key.Delete:
                if (!DeleteSelected() && Multi) TakeOut(cur);
                break;
            case Key.Escape:
                // The tool first, then the selection, then the window.
                if (layer.Tool != null) SetTool(null);
                else if (layer.Selected != null) Deselect();
                else Close();
                break;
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
        EndTyping(true, false);
        SetTool(null);
        actions.IsEnabled = menuBar.IsEnabled = false;
        limitBox.IsEnabled = false;
        layer.IsHitTestVisible = lane.IsHitTestVisible = false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            var info = AllInfo();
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
            layer.IsHitTestVisible = lane.IsHitTestVisible = true;
            progress.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>What saving starts from: the recording and the part kept, or (with parts cut out) the kept parts joined.</summary>
    sealed record Source(string File, TimeSpan Start, TimeSpan End, VideoInfo Info, bool Whole);

    string? joinedKey;          // the kept parts the joined file was made from

    /// <summary>Where the kept parts are joined (beside the temporary recording, removed with it).</summary>
    string JoinedPath => Path.Combine(Path.GetDirectoryName(first)!, Path.GetFileNameWithoutExtension(first) + " (joined).mp4");

    /// <summary>Where the video made again with its effects goes (beside the temporary recording, removed with it).</summary>
    string EffectsPath => Path.Combine(Path.GetDirectoryName(first)!, Path.GetFileNameWithoutExtension(first) + " (effects).mp4");

    string? effectsKey;         // what the effects copy was made from

    bool HasEffects => clips.Any(c => c.Edits.Count > 0);

    /// <summary>What saving starts from, with the effects added when there are any.</summary>
    async Task<Source> SourceAsync()
    {
        var from = await PlainSourceAsync();
        if (!HasEffects) return from;
        var edits = EffectsIn(from);
        if (edits.Count == 0) return from;          // none is in the part kept
        string key = $"{from.File}|{joinedKey}|{from.Start.Ticks}|{from.End.Ticks}|" + string.Join(";", edits.Select(e => e.Key));
        if (key != effectsKey || !File.Exists(EffectsPath))
        {
            status.Text = "Adding the effects…";
            progress.Visibility = Visibility.Visible;
            progress.Value = 0;
            int fps = Math.Clamp(from.Info.Fps > 0 ? from.Info.Fps : 30, 1, 120);
            uint bitrate = Recorder.Bitrate(from.Info.Width, from.Info.Height, fps, app.Settings.RecordQuality);
            await VideoEditRender.RunAsync(from.File, from.Start, from.End, fps, bitrate, edits, EffectsPath,
                                           p => Dispatcher.BeginInvoke(() => progress.Value = p * 100));
            effectsKey = key;
            Log.Write($"Recording: added {edits.Count} effect(s), {(from.End - from.Start).TotalSeconds:0.0} s");
        }
        TimeSpan length;
        using (var r = new MfReader(EffectsPath)) length = r.Duration;
        return new Source(EffectsPath, TimeSpan.Zero, length, from.Info with { Duration = length }, true);
    }

    /// <summary>
    /// The effects in the time and pixels of what saving starts from: the recording itself (trimmed or whole), or the
    /// kept parts joined, where each effect moves along with the parts before it and is fitted in with its recording.
    /// </summary>
    System.Collections.Generic.List<VideoEdit> EffectsIn(Source from)
    {
        var list = new System.Collections.Generic.List<VideoEdit>();
        if (!Multi && !trim.HasCuts)
        {
            foreach (var e in cur.Edits)
                if (e.B > from.Start.TotalSeconds && e.A < from.End.TotalSeconds) list.Add(e.Clone());
            return list;
        }
        double w = from.Info.Width, h = from.Info.Height, offset = 0;
        foreach (var c in Multi ? clips : new System.Collections.Generic.List<Take> { cur })
        {
            double k = Math.Min(w / Math.Max(1, c.Video.Width), h / Math.Max(1, c.Video.Height));
            double dx = (w - c.Video.Width * k) / 2, dy = (h - c.Video.Height * k) / 2;
            foreach (var (a, b) in PartsOf(c))
            {
                foreach (var e in c.Edits)
                {
                    double ea = Math.Max(e.A, a), eb = Math.Min(e.B, b);
                    if (eb - ea > 0.01) list.Add(e.Mapped(k, dx, dy, offset + ea - a, offset + eb - a));
                }
                offset += b - a;
            }
        }
        return list;
    }

    /// <summary>What saving starts from without the effects: the recording and the part kept, or the kept parts joined.</summary>
    async Task<Source> PlainSourceAsync()
    {
        if (Multi) return await JoinAllAsync();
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

    /// <summary>Every recording's kept parts, joined into one video in their order.</summary>
    async Task<Source> JoinAllAsync()
    {
        var parts = new System.Collections.Generic.List<(string File, TimeSpan Start, TimeSpan End)>();
        foreach (var c in clips)
            foreach (var (a, b) in PartsOf(c)) parts.Add((c.File, TimeSpan.FromSeconds(a), TimeSpan.FromSeconds(b)));
        if (parts.Count == 0) throw new InvalidOperationException("nothing is left: every part is cut out. Right-click a red part to put it back.");
        string key = string.Join(";", parts.Select(p => $"{p.File}|{p.Start.TotalSeconds:0.000}-{p.End.TotalSeconds:0.000}"));
        if (key != joinedKey || !File.Exists(JoinedPath))
        {
            status.Text = $"Joining the {clips.Count} recordings…";
            progress.Visibility = Visibility.Visible;
            progress.Value = 0;
            await VideoJoin.RunAsync(parts, JoinedPath, pct => Dispatcher.BeginInvoke(() => progress.Value = pct));
            joinedKey = key;
            Log.Write($"Recording: joined {clips.Count} recordings ({parts.Count} part(s)), {parts.Sum(p => (p.End - p.Start).TotalSeconds):0.0} s");
        }
        TimeSpan length;
        using (var r = new MfReader(JoinedPath)) length = r.Duration;
        return new Source(JoinedPath, TimeSpan.Zero, length, AllInfo() with { Duration = length }, true);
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
    string EditedPath => Path.Combine(Path.GetDirectoryName(first)!, Path.GetFileNameWithoutExtension(first) + " (edited).mp4");

    async Task CopyFileAsync()
    {
        string path = file;
        string? note = null;
        if (Multi || Edited || HasEffects || (Limit > 0 && fileBytes > Limit))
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
        if (Multi || trim.HasCuts || HasEffects)
        {
            busy = true;
            EndTyping(true, false);
            SetTool(null);
            actions.IsEnabled = menuBar.IsEnabled = limitBox.IsEnabled = false;
            layer.IsHitTestVisible = lane.IsHitTestVisible = false;
            try
            {
                var joined = await SourceAsync();
                (from, start, end, info) = (joined.File, joined.Start, joined.End, joined.Info);
            }
            finally
            {
                busy = false;
                actions.IsEnabled = menuBar.IsEnabled = limitBox.IsEnabled = true;
                layer.IsHitTestVisible = lane.IsHitTestVisible = true;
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

    // ------------------------------------------------------------------ effects

    /// <summary>The effects of the recording shown, over the video and on the lane.</summary>
    void ShowEffects()
    {
        layer.Edits = cur.Edits;
        lane.Edits = cur.Edits;
        layer.VideoW = Math.Max(1, cur.Video.Width);
        layer.VideoH = Math.Max(1, cur.Video.Height);
        layer.Selected = lane.Selected = null;
        lane.Duration = duration.TotalSeconds;
        lane.Refresh();
        overlayKey = "";
        layer.InvalidateVisual();
        UpdateOverlays();
    }

    static string Named(VideoEdit e) => e.Kind.ToString().ToLowerInvariant();

    /// <summary>Picks a tool (null puts it away): the next drag (a click, for a text) on the video places that effect.</summary>
    void SetTool(EditKind? k)
    {
        EndTyping(true, false);
        if (k != null && duration <= TimeSpan.Zero) return;
        if (k != null) SetPlaying(false);
        layer.Tool = k;
        foreach (var (kind, b) in toolButtons) Kit.SetSelected(b, kind == k);
        if (k != null && layer.Selected != null) Deselect();
        layer.InvalidateVisual();
        UpdateOverlays();
        if (k is not EditKind tool) return;
        status.Text = tool switch
        {
            EditKind.Text => "Click on the video where the text goes, then type. It shows for 3 seconds from the playhead.",
            EditKind.Arrow => "Drag on the video from where the arrow starts to what it points at. It shows for 3 seconds from the playhead.",
            EditKind.Box => "Drag on the video around what the box points out. It shows for 3 seconds from the playhead.",
            EditKind.Blur => "Drag on the video over what to hide. It stays blurred from the playhead to the end of the kept part.",
            _ => "Drag on the video around the part to show up close. The video glides in to it for 3 seconds from the playhead.",
        };
    }

    /// <summary>An effect placed on the video: timed from the playhead, then selected to adjust it (a text is typed first).</summary>
    void OnCreated(VideoEdit e)
    {
        double len = duration.TotalSeconds, end = trim.End > 0 ? trim.End : len;
        double t = Math.Clamp(player.Position.TotalSeconds, 0, len);
        if (e.Kind == EditKind.Blur)
        {
            e.A = t >= end - 0.2 ? trim.Start : t;
            e.B = end;
        }
        else
        {
            e.A = t > end - 0.5 ? Math.Max(trim.Start, end - 3) : t;
            e.B = Math.Min(e.A + 3, len);
        }
        if (e.B - e.A < 0.2) e.A = Math.Max(0, e.B - 0.2);
        cur.Edits.Add(e);
        SetTool(null);                 // put away: the new effect is selected, to move or reshape it
        layer.Selected = lane.Selected = e;
        if (!e.At(player.Position.TotalSeconds)) player.Position = TimeSpan.FromSeconds(e.A + 0.01);
        lane.Refresh();
        UpdateTime();
        layer.InvalidateVisual();
        if (e.Kind == EditKind.Text) { BeginTyping(e, true); return; }
        status.Text = $"The {Named(e)} shows from {Fmt(e.A)} to {Fmt(e.B)}. Drag it or its corners to change it, its bar below to change when it shows.";
        Log.Write($"Recording: added a {Named(e)} effect");
    }

    void OnSelected(VideoEdit? e)
    {
        if (e != null && layer.Tool != null) SetTool(null);
        layer.InvalidateVisual();
        UpdateOverlays();
    }

    void Deselect()
    {
        layer.Selected = lane.Selected = null;
        lane.InvalidateVisual();
        layer.InvalidateVisual();
        UpdateOverlays();
    }

    /// <summary>Removes the selected effect; false when none is selected.</summary>
    bool DeleteSelected()
    {
        var e = layer.Selected;
        if (e == null || !cur.Edits.Remove(e)) return false;
        Deselect();
        lane.Refresh();
        status.Text = $"Removed the {Named(e)}.";
        return true;
    }

    /// <summary>The selected effect starts (or ends) at the playhead.</summary>
    void TimeSelected(bool start)
    {
        if (layer.Selected is not { } e)
        {
            status.Text = "Select an effect first: click it on the video, or its bar under the trim bar.";
            return;
        }
        double t = Math.Clamp(player.Position.TotalSeconds, 0, duration.TotalSeconds);
        if (start) e.A = Math.Min(t, e.B - 0.2);
        else e.B = Math.Max(t, e.A + 0.2);
        e.A = Math.Max(0, e.A);
        e.B = Math.Min(Math.Max(duration.TotalSeconds, e.A + 0.2), e.B);
        lane.Refresh();
        layer.InvalidateVisual();
        UpdateOverlays();
        status.Text = $"The {Named(e)} shows from {Fmt(e.A)} to {Fmt(e.B)}.";
    }

    void RemoveAllEffects()
    {
        int n = cur.Edits.Count;
        if (n == 0) { status.Text = "This recording has no effects."; return; }
        if (MessageBox.Show(this, n == 1 ? "Remove the effect from this recording?" : $"Remove the {n} effects from this recording?", "Ready Zoom and Record",
                            MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        cur.Edits.Clear();
        Deselect();
        lane.Refresh();
        status.Text = "Removed the effects.";
    }

    /// <summary>The selected effect's menu (right-click on its bar).</summary>
    void EffectMenu(VideoEdit e)
    {
        var menu = new ContextMenu();
        if (e.Kind == EditKind.Text) menu.Items.Add(Item("_Change the text", null, () => { if (!busy) BeginTyping(e, false); }));
        menu.Items.Add(Item("_Start it at the playhead", "[", () => { if (!busy) TimeSelected(true); }));
        menu.Items.Add(Item("_End it at the playhead", "]", () => { if (!busy) TimeSelected(false); }));
        if (e.Kind is EditKind.Text or EditKind.Arrow or EditKind.Box)
        {
            var colors = new MenuItem { Header = "C_olor" };
            foreach (var item in ColorItems()) colors.Items.Add(item);
            menu.Items.Add(colors);
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("_Delete", "Delete", () => { if (!busy) DeleteSelected(); }));
        menu.PlacementTarget = lane;
        menu.Placement = PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    System.Collections.Generic.IEnumerable<MenuItem> ColorItems()
    {
        for (int i = 0; i < Annotator.Palette.Length; i++)
        {
            var c = Annotator.Palette[i];
            var item = new MenuItem { Header = Annotator.PaletteNames[i], Icon = Kit.Swatch(c, 14) };
            item.Click += (_, _) => { if (!busy) SetColor(c); };
            yield return item;
        }
    }

    MenuItem ColorMenu()
    {
        var m = new MenuItem { Header = "_Color" };
        foreach (var item in ColorItems()) m.Items.Add(item);
        return m;
    }

    void OpenColors()
    {
        var menu = new ContextMenu { PlacementTarget = colorButton, Placement = PlacementMode.Bottom };
        foreach (var item in ColorItems()) menu.Items.Add(item);
        menu.IsOpen = true;
    }

    /// <summary>The color of new texts, arrows and boxes, and of the selected one.</summary>
    void SetColor(Color c)
    {
        effectColor = c;
        layer.Color = c;
        colorButton.Child = Kit.Swatch(c);
        var e = typingEdit ?? layer.Selected;
        if (e is { Kind: EditKind.Text or EditKind.Arrow or EditKind.Box })
        {
            e.Color = c;
            layer.InvalidateVisual();
            lane.InvalidateVisual();
        }
        ApplyTypingLook();
    }

    /// <summary>Types a text effect's words in a box over the video, looking as the text will.</summary>
    void BeginTyping(VideoEdit e, bool isNew)
    {
        EndTyping(true, false);
        SetPlaying(false);
        if (!e.At(player.Position.TotalSeconds)) { player.Position = TimeSpan.FromSeconds(e.A + 0.01); UpdateTime(); }
        typingEdit = e;
        typingOld = e.Text;
        typingNew = isNew;
        layer.Typing = e;
        var box = new TextBox
        {
            Text = e.Text, AcceptsReturn = true, MinWidth = 30, MinHeight = 0, BorderThickness = new Thickness(0),
            FontFamily = new FontFamily("Segoe UI"), FontWeight = FontWeights.SemiBold, Template = PlainBox(),
        };
        typing = box;
        ApplyTypingLook();
        box.PreviewKeyDown += (_, k) =>
        {
            if (k.Key == Key.Escape) { k.Handled = true; EndTyping(false, true); }
            else if (k.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0) { k.Handled = true; EndTyping(true, true); }
        };
        box.TextChanged += (_, _) => { if (typing == box) { e.Text = box.Text.Replace("\r\n", "\n"); lane.InvalidateVisual(); } };
        box.LostKeyboardFocus += (_, _) => { if (typing == box) EndTyping(true, false); };
        typingHost.Children.Add(box);
        layer.InvalidateVisual();
        box.Focus();
        box.SelectAll();
        status.Text = "Type the text. Enter finishes it, Shift+Enter starts a new line, Esc " + (isNew ? "leaves it out." : "keeps the words it had.");
    }

    /// <summary>Puts the text box where the text is, at its size and colors (after a resize or a zoom too).</summary>
    void ApplyTypingLook()
    {
        if (typing == null || typingEdit == null) return;
        var e = typingEdit;
        double k = layer.Scale;
        typing.FontSize = Math.Max(6, e.Size * k);
        double pad = EditPaint.Pad(e) * k;
        typing.Padding = new Thickness(pad, pad * 0.7, pad, pad * 0.7);
        typing.Background = new SolidColorBrush(e.Color);
        typing.Foreground = typing.CaretBrush = EditPaint.TextBrush(e.Color);
        var at = layer.ToScreen(e.P);
        Canvas.SetLeft(typing, at.X);
        Canvas.SetTop(typing, at.Y);
    }

    /// <summary>A text box with just its background and text (the theme's own has an edge and its own colors).</summary>
    static ControlTemplate PlainBox()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        border.AppendChild(new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost"));
        return new ControlTemplate(typeof(TextBox)) { VisualTree = border };
    }

    /// <summary>Done typing: keeps the words (or, with <paramref name="keep"/> false, the ones it had); an empty text goes.</summary>
    void EndTyping(bool keep, bool refocus)
    {
        if (typing == null || typingEdit == null) return;
        var box = typing;
        var e = typingEdit;
        typing = null;
        typingEdit = null;
        layer.Typing = null;
        typingHost.Children.Remove(box);
        e.Text = keep ? box.Text.Replace("\r\n", "\n").TrimEnd() : typingOld;
        if (e.Text.Trim().Length == 0)
        {
            cur.Edits.Remove(e);
            if (layer.Selected == e) Deselect();
            status.Text = typingNew ? "No text added." : "Removed the empty text.";
        }
        else if (keep)
        {
            status.Text = $"The text shows from {Fmt(e.A)} to {Fmt(e.B)}. Drag it to move it, its corner to resize it. Double-click it to change the words.";
            if (typingNew) Log.Write("Recording: added a text effect");
        }
        else status.Text = "";
        lane.Refresh();
        layer.InvalidateVisual();
        if (refocus) Focus();          // the window's keys again
    }

    /// <summary>
    /// What the effects look like at the playhead: the blur preview (a blurred copy of the video, clipped to each area)
    /// and the zoom (the video enlarged; not while a zoom is being placed or is selected, unless it is playing).
    /// </summary>
    void UpdateOverlays()
    {
        double t = player.Position.TotalSeconds;
        double w = Math.Max(1, cur.Video.Width), h = Math.Max(1, cur.Video.Height);
        double aw = zoomHost.ActualWidth, ah = zoomHost.ActualHeight;
        layer.Time = t;
        lane.Position = t;
        if (aw <= 0 || ah <= 0) return;
        double s = Math.Min(aw / w, ah / h);
        var d = new Rect((aw - w * s) / 2, (ah - h * s) / 2, w * s, h * s);
        bool placingZoom = layer.Tool == EditKind.Zoom || layer.Selected?.Kind == EditKind.Zoom;
        var view = playing || !placingZoom ? EditZoom.View(cur.Edits, t, w, h) : new Rect(0, 0, w, h);
        double k = w / view.Width;
        zoomHost.RenderTransform = view.X == 0 && view.Y == 0 && Math.Abs(k - 1) < 1e-6 ? Transform.Identity
            : new MatrixTransform(k, 0, 0, k, d.X - (d.X + view.X * s) * k, d.Y - (d.Y + view.Y * s) * k);
        if (t != shownTime || view != shownView)
        {
            shownTime = t;
            shownView = view;
            layer.View = view;
            layer.InvalidateVisual();
            lane.InvalidateVisual();
        }

        var active = cur.Edits.Where(e => e.Kind == EditKind.Blur && e.At(t)).ToList();
        string key = $"{aw:0.0},{ah:0.0},{w},{h}|" + string.Join(";", active.Select(e => e.Key));
        if (key != overlayKey)
        {
            overlayKey = key;
            zoomClip.Clip = new RectangleGeometry(d);
            blurs.Children.Clear();
            double radius = Math.Max(2, EditPaint.BlurRadius(h) * s * 3);      // about as strong as in the saved video
            foreach (var e in active)
            {
                var r = new Rect(d.X + e.Area.X * s, d.Y + e.Area.Y * s, e.Area.Width * s, e.Area.Height * s);
                var big = r;
                big.Inflate(radius, radius);
                var copy = new Rectangle
                {
                    Width = big.Width, Height = big.Height,
                    Fill = new VisualBrush(videoBox) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = big, Stretch = Stretch.Fill },
                    Effect = new BlurEffect { Radius = radius, KernelType = KernelType.Gaussian },
                };
                Canvas.SetLeft(copy, -radius);
                Canvas.SetTop(copy, -radius);
                var area = new Canvas { Width = r.Width, Height = r.Height, ClipToBounds = true, Background = Brushes.Black };
                area.Children.Add(copy);
                Canvas.SetLeft(area, r.X);
                Canvas.SetTop(area, r.Y);
                blurs.Children.Add(area);
            }
        }
        ApplyTypingLook();
    }

    void Discard()
    {
        if (MessageBox.Show(this, Multi ? $"Throw all {clips.Count} recordings away?" : "Throw this recording away?", "Ready Zoom and Record",
                            MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        saved = true;          // nothing to keep
        Close();
    }

    void OnClosing(object? sender, CancelEventArgs e)
    {
        if (busy) { e.Cancel = true; return; }
        if (saved) return;
        if (app.Exiting)
        {
            // Quitting the app: keep the recording rather than lose it (each one, when more were added).
            try
            {
                Directory.CreateDirectory(app.Settings.VideoFolder);
                foreach (var c in clips)
                {
                    string path = Unique(Path.Combine(app.Settings.VideoFolder, DefaultName()));
                    File.Copy(c.File, path);
                }
                saved = true;
            }
            catch (Exception ex) { Log.Error("save on exit", ex); }
            return;
        }
        var r = MessageBox.Show(this, exported ? "Keep the MP4 recording too (you already saved a GIF or WebM)?"
                                      : Multi ? $"Save the {clips.Count} recordings as one video before closing?" : "Save this recording before closing?",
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

/// <summary>
/// Joins parts of videos into one file (cutting out what lies between them) with Windows' video editing: parts of one
/// recording, or of several (Add recording), in order.
/// </summary>
internal static class VideoJoin
{
    public static Task RunAsync(string src, string dst, System.Collections.Generic.IReadOnlyList<(TimeSpan Start, TimeSpan End)> parts,
                                Action<double>? progress) =>
        RunAsync(parts.Select(p => (src, p.Start, p.End)).ToList(), dst, progress);

    /// <summary>The picture is the size of the first video's (the others are fitted into it); there is sound if any has it.</summary>
    public static async Task RunAsync(System.Collections.Generic.IReadOnlyList<(string File, TimeSpan Start, TimeSpan End)> parts, string dst,
                                      Action<double>? progress)
    {
        if (parts.Count == 0) throw new InvalidOperationException("Nothing is left to save: every part is cut out.");
        var files = new System.Collections.Generic.Dictionary<string, StorageFile>(StringComparer.OrdinalIgnoreCase);
        MediaEncodingProfile? first = null;
        bool sound = false;
        var comp = new Windows.Media.Editing.MediaComposition();
        foreach (var (path, a, b) in parts)
        {
            if (!files.TryGetValue(path, out var file))
            {
                file = await StorageFile.GetFileFromPathAsync(path);
                files[path] = file;
                var p = await MediaEncodingProfile.CreateFromFileAsync(file);
                first ??= p;
                sound |= p.Audio != null;
            }
            var clip = await Windows.Media.Editing.MediaClip.CreateFromFileAsync(file);
            var length = clip.OriginalDuration;
            clip.TrimTimeFromStart = a < TimeSpan.Zero ? TimeSpan.Zero : a;
            var fromEnd = length - b;
            clip.TrimTimeFromEnd = fromEnd < TimeSpan.Zero ? TimeSpan.Zero : fromEnd;
            comp.Clips.Add(clip);
        }
        // The same picture settings as the (first) recording, and the sound spelled out (as VideoTrim does).
        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
        profile.Video = first!.Video;
        profile.Audio = sound ? AudioEncodingProperties.CreateAac(AudioCapture.Rate, 2, 160000) : null;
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

    /// <summary>Shows another recording's timeline: its length, the part kept and what is cut out.</summary>
    public void Load(double duration, double start, double end, System.Collections.Generic.IEnumerable<(double A, double B)> cuts)
    {
        Duration = Math.Max(0, duration);
        this.start = Math.Clamp(start, 0, Duration);
        this.end = Math.Clamp(end, this.start, Duration);
        var list = cuts.ToList();
        Cuts.Clear();
        foreach (var (a, b) in list) Cuts.Add(new Cut { A = a, B = b });
        InvalidateVisual();
        RangeChanged?.Invoke();
        CutsChanged?.Invoke();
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
    public System.Collections.Generic.List<(double A, double B)> KeptParts() => KeptParts(start, end, Cuts.Select(c => (c.A, c.B)));

    /// <summary>The same for a trim kept aside (another recording in the window).</summary>
    public static System.Collections.Generic.List<(double A, double B)> KeptParts(double start, double end, System.Collections.Generic.IEnumerable<(double A, double B)> cuts)
    {
        var parts = new System.Collections.Generic.List<(double, double)>();
        double at = start;
        foreach (var c in cuts.OrderBy(c => c.A))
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
