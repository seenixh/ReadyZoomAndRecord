using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ReadyZoom;

internal enum LiveView { FullScreen, Lens }
internal enum LensShape { Rectangle, Circle }
internal enum ColorFilter { None, Inverted, Grayscale }
internal enum WheelModifier { CtrlAlt, CtrlShift, Ctrl, Off }
internal enum Renderer { Gpu, Cpu }
internal enum GpuChoice { Auto, PowerSaving, HighPerformance }
internal enum DrawTool { Pen, Highlighter, Line, Arrow, Rectangle, Ellipse, Text, Pixelate, Eraser, Select, Cutout, Counter, Bubble, Crop, Emoji, CopyCut }
/// <summary>The outline Copy & Cut selects with.</summary>
internal enum AreaShape { Rectangle, Ellipse, Freehand }
internal enum ImageFormat { Png, Jpeg, Bmp, Tiff, Gif }
internal enum AfterCapture { ShowMenu, Save, Copy, SaveAndCopy, Edit }
internal enum WindowCapture { Auto, Screen, WindowOnly }
internal enum SubFolders { None, Day, Month, Year }
/// <summary>How captures added on the save menu are put together (Auto: rows that come out closest to square).</summary>
internal enum JoinLayout { SideBySide, Stacked, Auto, Floating }
internal enum JoinGap { None, Thin, Wide }
internal enum JoinBackground { White, Dark, Transparent }
internal enum PrintTurn { Page, Picture, None }      // settings version 5 only
internal enum PrintPage { Auto, Portrait, Landscape }
internal enum PrintColors { Full, [JsonStringEnumMemberName("Grey")] Gray, BlackWhite }   // saved names stay as they were
internal enum PrintScale { Fit, Percent, Size }
internal enum PrintSide { Width, Height }
internal enum PrintUnit { Inches, [JsonStringEnumMemberName("Centimetres")] Centimeters, [JsonStringEnumMemberName("Millimetres")] Millimeters }
internal enum RecordQuality { Standard, High, Maximum }

/// <summary>The drawing tools' options (still zoom, draw on screen and the capture editor share them).</summary>
internal sealed class DrawOptions
{
    public string PenFill { get; set; } = "";           // "#AARRGGBB"; empty = no fill
    public string ShapeFill { get; set; } = "";         // rectangles and ellipses
    public double HighlightOpacity { get; set; } = 0.5;
    public string Font { get; set; } = "Arial";
    public double TextPoints { get; set; } = 12;        // text size in points, as in Word (12 pt = 16 screen pixels at 100 %)
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double TextSize { get; set; }                // before settings version 5: the size in screen pixels
    public bool Bold { get; set; } = true;
    public bool Italic { get; set; }
    public bool Underline { get; set; }
    public bool Bullets { get; set; }
    public bool Numbers { get; set; }                   // numbered lines (not together with bullets)
    public bool TextShadow { get; set; } = true;
    public string TextBackground { get; set; } = "";
    public string BubbleFill { get; set; } = "#FFFFFFFF";   // inside speech bubbles; empty = none
    public int PixelLevel { get; set; } = 1;            // 0 light … 3 very heavy
    public bool CutFreehand { get; set; }
    public bool CutBorder { get; set; } = true;
    public bool CutShadow { get; set; } = true;
    public AreaShape CopyShape { get; set; } = AreaShape.Rectangle;   // Copy & Cut's selection
    public List<string> CustomColors { get; set; } = new();
    public List<string> HiddenColors { get; set; } = new();   // standard colors taken off the bar ("#RRGGBB")
    public string Emoji { get; set; } = "😀";                 // the emoji tool's emoji
    public double EmojiSize { get; set; } = 64;              // a new emoji's size on screen, in pixels
    public double StampSize { get; set; } = 64;              // a new rubber stamp's height on screen, in pixels

    public void Normalize()
    {
        PenFill ??= ""; ShapeFill ??= ""; TextBackground ??= ""; BubbleFill ??= "";
        if (string.IsNullOrWhiteSpace(Font)) Font = "Arial";
        HighlightOpacity = double.IsNaN(HighlightOpacity) ? 0.5 : Math.Clamp(HighlightOpacity, 0.05, 1);
        TextPoints = double.IsNaN(TextPoints) ? 12 : Math.Clamp(TextPoints, 5, 150);
        PixelLevel = Math.Clamp(PixelLevel, 0, 3);
        if (Bullets) Numbers = false;
        CustomColors ??= new();
        CustomColors.RemoveAll(string.IsNullOrWhiteSpace);
        HiddenColors ??= new();
        HiddenColors.RemoveAll(string.IsNullOrWhiteSpace);
        if (string.IsNullOrEmpty(Emoji) || !EmojiArt.Known(Emoji)) Emoji = "😀";
        EmojiSize = double.IsFinite(EmojiSize) ? Math.Clamp(EmojiSize, 16, 512) : 64;
        StampSize = double.IsFinite(StampSize) ? Math.Clamp(StampSize, 16, 512) : 64;
        if (CustomColors.Count > 12) CustomColors.RemoveRange(0, CustomColors.Count - 12);
    }

    /// <summary>
    /// Settings version 5: text sizes are in points, and new text starts in Arial 12 (asked for in Dec 2026). The old
    /// defaults (Segoe UI, 22 pixels) become the new ones; a size that was changed keeps its look.
    /// </summary>
    public void UpgradeText()
    {
        if (Font == "Segoe UI") Font = "Arial";
        if (TextSize > 0) TextPoints = Math.Abs(TextSize - 22) < 0.01 ? 12 : Math.Round(TextSize * 0.75);
        TextSize = 0;
    }
}

/// <summary>An app the user added to the "Open in" list.</summary>
internal sealed class EditorApp
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string Arguments { get; set; } = "\"%1\"";
}

internal sealed class AppSettings
{
    public int SettingsVersion { get; set; } = CurrentVersion;
    const int CurrentVersion = 6;

    // ---- Still zoom (mode 1) ----
    public double StillMaxZoom { get; set; } = StillCeiling;
    public double StillStartZoom { get; set; } = 2.0;
    public double StillZoomStep { get; set; } = 0.25;
    public bool StillSmooth { get; set; } = true;
    public bool StillPixelGrid { get; set; } = true;
    public bool StillAnimate { get; set; } = true;
    public bool StillToolbar { get; set; } = true;
    public bool StillConfineCursor { get; set; } = true;
    public bool StillTips { get; set; } = true;
    public string SaveFolder { get; set; } = DefaultSaveFolder;
    public DrawTool PenTool { get; set; } = DrawTool.Pen;
    public string PenColor { get; set; } = "#FFE53935";
    public double PenSize { get; set; } = 5;
    public DrawOptions Draw { get; set; } = new();
    public bool WheelZoom { get; set; } = true;             // the picture editor: the mouse wheel zooms (Shift+wheel scrolls)
    public bool ViewerOnTop { get; set; } = false;          // the picture viewer: Keep on top, as it was last left

    // ---- Live zoom (mode 2) ----
    public double LiveStartZoom { get; set; } = 2.0;
    public bool LiveRemember { get; set; } = true;
    public double LiveZoomStep { get; set; } = 0.25;
    public int LensWidth { get; set; } = 520;
    public int LensHeight { get; set; } = 320;
    public LensShape LensShape { get; set; } = LensShape.Rectangle;
    public bool LiveSmooth { get; set; } = true;
    public bool LiveAnimate { get; set; } = true;
    public ColorFilter LiveFilter { get; set; } = ColorFilter.None;
    public WheelModifier LiveWheel { get; set; } = WheelModifier.CtrlShift;
    public bool LiveEscExits { get; set; } = true;
    public bool LiveFollowMonitors { get; set; } = true;
    public bool LiveShowLevel { get; set; } = true;

    // ---- Screen capture ----
    public ImageFormat CaptureFormat { get; set; } = ImageFormat.Png;
    public int JpegQuality { get; set; } = 92;
    public double CaptureMaxKB { get; set; } = 0;    // keep saved pictures under this many KB; 0 = no limit
    public string FileNamePattern { get; set; } = "Ready Zoom and Record {date} {time}";
    public AfterCapture AfterCapture { get; set; } = AfterCapture.ShowMenu;
    public bool CaptureCursor { get; set; } = false;
    public int CaptureDelay { get; set; } = 0;
    public bool CaptureMagnifier { get; set; } = true;
    public bool CaptureSound { get; set; } = false;          // a camera click when a picture is taken
    public bool HideDesktopIcons { get; set; } = false;      // desktop icons hidden while capturing and recording
    // Captures joined with Add capture (the save menu's Layout menu has the same choices)
    public JoinLayout JoinLayout { get; set; } = JoinLayout.SideBySide;
    public bool JoinSameSize { get; set; } = false;           // the same height as the first (the same width when stacked)
    public JoinGap JoinGap { get; set; } = JoinGap.Thin;
    public JoinBackground JoinBackground { get; set; } = JoinBackground.White;
    public bool JoinNumbers { get; set; } = false;            // 1, 2, 3 in the corner of each capture
    public bool ShowNotifications { get; set; } = true;      // "Saved" and "Copied" messages (problems always show)
    public bool WindowShortcutActive { get; set; } = false;  // the window shortcut takes the active window instead of asking for a click
    public WindowCapture WindowCapture { get; set; } = WindowCapture.Auto;
    public bool CopyPathAfterSave { get; set; } = false;
    public bool AskQuality { get; set; } = false;            // ask for the JPEG quality / 256 colors each time a picture is saved
    public bool Reduce256 { get; set; } = false;             // PNG, BMP and TIFF files with at most 256 colors
    public string FileDateStyle { get; set; } = "yyyy-MM-dd";
    public string FileTimeStyle { get; set; } = "HH.mm.ss";
    public SubFolders FileFolders { get; set; } = SubFolders.None;
    public int FileNumber { get; set; } = 1;                 // the next {number}
    public int[]? LastRegion { get; set; }
    public bool ScrollToTopFirst { get; set; } = true;
    public int ScrollMaxHeight { get; set; } = 30000;
    public bool ScrollKeepScreens { get; set; }
    public List<EditorApp> CustomEditors { get; set; } = new();
    public List<string> HiddenEditors { get; set; } = new();

    // ---- Printing ----
    public bool PrintShrink { get; set; } = true;
    public bool PrintEnlarge { get; set; } = false;
    public PrintPage PrintPage { get; set; } = PrintPage.Auto;
    public bool PrintRotate { get; set; } = false;          // turn the picture when it suits the page the other way
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PrintTurn? PrintTurn { get; set; }                // version 5's single choice, read once and replaced
    public string PrintPrinter { get; set; } = "";          // the printer last used in the print window
    public bool PrintCenter { get; set; } = true;
    public bool PrintDateTime { get; set; } = false;
    public PrintColors PrintColors { get; set; } = PrintColors.Full;
    public bool PrintInvert { get; set; } = false;
    public bool PrintAsk { get; set; } = true;               // the print window (printer, options, preview) each time
    public int PrintMargin { get; set; } = 36;               // 1/96 inch: 36 is about 1 cm
    public PrintScale PrintScale { get; set; } = PrintScale.Fit;
    public int PrintPercent { get; set; } = 50;              // of the size "fit to the page" gives
    public PrintSide PrintSizeSide { get; set; } = PrintSide.Width;
    public double PrintSizeInches { get; set; } = 4;         // the set width (or height), kept in inches
    public PrintUnit PrintUnit { get; set; } = RegionInfo.CurrentRegion.IsMetric ? PrintUnit.Centimeters : PrintUnit.Inches;

    // ---- Screen recording ----
    public string VideoFolder { get; set; } = DefaultVideoFolder;
    public int RecordFps { get; set; } = 60;
    public RecordQuality RecordQuality { get; set; } = RecordQuality.High;
    public bool RecordSystemAudio { get; set; } = true;
    public bool RecordMic { get; set; } = false;
    public bool RecordCursor { get; set; } = true;
    public bool RecordShowClicks { get; set; } = false;      // rings where you click, in the video
    public bool RecordShowKeys { get; set; } = false;        // shortcuts pressed, as a caption in the video
    public bool RecordWebcam { get; set; } = false;          // the webcam in a corner of the video
    public int WebcamSize { get; set; } = 1;                 // 0 small, 1 medium, 2 large
    public bool RecordCountdown { get; set; } = true;
    public bool RecordShowEditor { get; set; } = true;
    public double VideoMaxMB { get; set; } = 0;      // keep saved MP4s under this many MB; 0 = no limit
    public bool VideoAskLimit { get; set; } = true;  // Save and Save as first offer the size limit in a small window

    // ---- Export: GIF ----
    public int GifFps { get; set; } = 12;
    public int GifWidth { get; set; } = 800;        // 0 = original
    public int GifColors { get; set; } = 256;
    public bool GifDither { get; set; } = false;
    public bool GifLoop { get; set; } = true;
    public double GifSpeed { get; set; } = 1.0;
    public double GifTargetMB { get; set; } = 0;     // 0 = no limit

    // ---- Export: WebM (through ffmpeg) ----
    public int WebmHeight { get; set; } = 0;        // 0 = original
    public int WebmBitrate { get; set; } = -1;      // kbit/s; -1 automatic, best; -2 automatic, smaller
    public double WebmTargetMB { get; set; } = 0;   // 0 = no limit
    public bool WebmAudio { get; set; } = true;
    public int WebmAudioKbps { get; set; } = 128;
    public int WebmFps { get; set; } = 0;           // 0 = same as the recording
    public string WebmCodec { get; set; } = "vp9";
    public int WebmSpeed { get; set; } = 1;         // 0 fast, 1 balanced, 2 best
    public bool WebmGpu { get; set; } = false;
    public double WebmPlaybackSpeed { get; set; } = 1.0;
    public string FfmpegPath { get; set; } = "";

    // ---- Keyboard shortcuts ----
    // Ctrl+Shift rather than Ctrl+Alt: Alt closes browser right-click menus and shows the key letters in Explorer's menus,
    // so a menu couldn't be zoomed into or captured. (Saved shortcuts are kept; these are for new installs and Reset.)
    public string HotkeyStill { get; set; } = "Ctrl+Shift+1";
    public string HotkeyLive { get; set; } = "Ctrl+Shift+2";
    public string HotkeyLens { get; set; } = "Ctrl+Shift+3";
    public string HotkeyZoomIn { get; set; } = "Ctrl+Shift+=";
    public string HotkeyZoomOut { get; set; } = "Ctrl+Shift+-";
    public string HotkeyRegion { get; set; } = "Ctrl+Shift+4";
    public string HotkeyFullScreen { get; set; } = "Ctrl+Shift+5";
    public string HotkeyWindow { get; set; } = "Ctrl+Shift+6";
    public string HotkeyScroll { get; set; } = "Ctrl+Shift+7";
    public string HotkeyRecord { get; set; } = "Ctrl+Shift+8";
    public string HotkeyDraw { get; set; } = "Ctrl+Shift+9";
    public string HotkeyCaptureMenu { get; set; } = "Ctrl+Shift+0";
    public string HotkeyLastRegion { get; set; } = "";
    public string HotkeyWindowList { get; set; } = "";
    public string HotkeyWebPage { get; set; } = "";
    public string HotkeyRecordWindow { get; set; } = "";
    public string HotkeyRecordScreen { get; set; } = "";
    public string HotkeyAddCapture { get; set; } = "";        // add another capture to the open save menu or editor; while adding, back

    // ---- Graphics ----
    public Renderer Renderer { get; set; } = Renderer.Gpu;
    public GpuChoice Gpu { get; set; } = GpuChoice.Auto;
    public int LiveFps { get; set; } = 0;     // 0 = match the display

    // ---- General ----
    public bool StartWithWindows { get; set; } = false;
    public bool StartInTray { get; set; } = false;
    public bool MinimizeToTray { get; set; } = true;
    public bool CloseToTray { get; set; } = true;
    public bool TrayTipShown { get; set; } = false;

    // ---- Updates ----
    public bool CheckForUpdates { get; set; } = true;
    public bool InstallUpdatesAutomatically { get; set; } = true;   // with nothing shown, at a quiet moment
    public DateTime? LastUpdateCheck { get; set; }
    public string SkipVersion { get; set; } = "";
    public string UpdateInstalling { get; set; } = "";             // the version an installer was started for (checked at the next start)
    public int UpdateInstallerPid { get; set; }
    public string UpdateFailed { get; set; } = "";                 // a version that didn't go in, and when: tried again by itself a day later
    public DateTime? UpdateFailedAt { get; set; }

    /// <summary>16× is Windows Magnifier's top level too: each screen pixel becomes a clear 16 × 16 block.</summary>
    public const double MinZoom = 1.5, StillCeiling = 16.0, LiveCeiling = 3.0;

    public static string DefaultSaveFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Ready Zoom and Record");
    public static string DefaultVideoFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Ready Zoom and Record");

    public static string FilePath => Path.Combine(Log.Folder, "settings.json");

    static readonly JsonSerializerOptions json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Keeps every value inside the range the app supports.</summary>
    public void Normalize()
    {
        if (SettingsVersion < 3)
        {
            // Earlier versions topped out at 5×; still zoom now goes on to pixel level (asked for in Dec 2026).
            StillMaxZoom = StillCeiling;
            SettingsVersion = 3;
        }
        if (SettingsVersion < 4)
        {
            // Renamed from Ready Zoom: the default folders and file names follow the new name.
            string oldPictures = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), Rename.OldName);
            string oldVideos = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), Rename.OldName);
            if (SamePath(SaveFolder, oldPictures)) SaveFolder = Rename.MoveFolder(oldPictures, DefaultSaveFolder);
            if (SamePath(VideoFolder, oldVideos)) VideoFolder = Rename.MoveFolder(oldVideos, DefaultVideoFolder);
            if (FileNamePattern == Rename.OldName + " {date} {time}") FileNamePattern = "Ready Zoom and Record {date} {time}";
            SettingsVersion = 4;
        }
        Draw ??= new();
        if (SettingsVersion < 5)
        {
            Draw.UpgradeText();
            SettingsVersion = 5;
        }
        if (SettingsVersion < 6)
        {
            // Settings version 6: Print shows the app's own print window each time (asked for in Dec 2026, as
            // Greenshot does), and "turn the page / the picture" became an orientation plus a rotate option.
            PrintAsk = true;
            if (PrintTurn == ReadyZoom.PrintTurn.Picture) { PrintPage = PrintPage.Portrait; PrintRotate = true; }
            else if (PrintTurn == ReadyZoom.PrintTurn.None) PrintPage = PrintPage.Portrait;
            SettingsVersion = 6;
        }
        PrintTurn = null;
        PrintPrinter ??= "";
        StillMaxZoom = Clamp(StillMaxZoom, MinZoom, StillCeiling);
        StillStartZoom = Clamp(StillStartZoom, MinZoom, StillMaxZoom);
        StillZoomStep = Clamp(StillZoomStep, 0.05, 1.0);
        LiveStartZoom = Clamp(LiveStartZoom, MinZoom, LiveCeiling);
        LiveZoomStep = Clamp(LiveZoomStep, 0.05, 0.5);
        LensWidth = (int)Clamp(LensWidth, 160, 2000);
        LensHeight = (int)Clamp(LensHeight, 100, 1400);
        PenSize = Clamp(PenSize, 1, 40);
        if (LiveFps < 0 || LiveFps > 500) LiveFps = 0;
        if (string.IsNullOrWhiteSpace(SaveFolder)) SaveFolder = DefaultSaveFolder;
        if (string.IsNullOrWhiteSpace(VideoFolder)) VideoFolder = DefaultVideoFolder;
        if (string.IsNullOrWhiteSpace(FileNamePattern)) FileNamePattern = "Ready Zoom and Record {date} {time}";
        JpegQuality = (int)Clamp(JpegQuality, 30, 100);
        CaptureMaxKB = CaptureMaxKB <= 0 ? 0 : Clamp(CaptureMaxKB, 10, 4 * 1024 * 1024);
        VideoMaxMB = VideoMaxMB <= 0 ? 0 : Clamp(VideoMaxMB, 0.5, 100000);
        GifTargetMB = GifTargetMB <= 0 ? 0 : Clamp(GifTargetMB, 0.1, 4096);
        CaptureDelay = (int)Clamp(CaptureDelay, 0, 30);
        if (!Output.DateStyles.Contains(FileDateStyle)) FileDateStyle = "yyyy-MM-dd";
        if (!Output.TimeStyles.Contains(FileTimeStyle)) FileTimeStyle = "HH.mm.ss";
        FileNumber = (int)Clamp(FileNumber, 1, 999999);
        PrintMargin = (int)Clamp(PrintMargin, 0, 96);
        PrintPercent = (int)Clamp(PrintPercent, PrintLayout.MinPercent, PrintLayout.MaxPercent);
        PrintSizeInches = double.IsFinite(PrintSizeInches) ? Clamp(PrintSizeInches, PrintLayout.MinInches, PrintLayout.MaxInches) : 4;
        ScrollMaxHeight = (int)Clamp(ScrollMaxHeight, 2000, 60000);
        RecordFps = RecordFps >= 45 ? 60 : 30;
        if (LastRegion is { Length: not 4 }) LastRegion = null;
        GifFps = (int)Clamp(GifFps, 1, 50);
        GifWidth = GifWidth <= 0 ? 0 : (int)Clamp(GifWidth, 64, 4096);
        GifColors = (int)Clamp(GifColors, 2, 256);
        GifSpeed = Clamp(GifSpeed, 0.25, 4);
        WebmTargetMB = Clamp(WebmTargetMB, 0, 4096);
        WebmAudioKbps = (int)Clamp(WebmAudioKbps, 32, 320);
        WebmSpeed = (int)Clamp(WebmSpeed, 0, 2);
        WebmPlaybackSpeed = Clamp(WebmPlaybackSpeed, 0.25, 4);
        if (WebmCodec != "vp8") WebmCodec = "vp9";
        FfmpegPath ??= "";
        CustomEditors ??= new();
        HiddenEditors ??= new();
        PenColor ??= "#FFE53935";
        Draw ??= new();
        Draw.Normalize();
        HotkeyStill ??= ""; HotkeyLive ??= ""; HotkeyLens ??= ""; HotkeyZoomIn ??= ""; HotkeyZoomOut ??= "";
        HotkeyRegion ??= ""; HotkeyFullScreen ??= ""; HotkeyWindow ??= ""; HotkeyScroll ??= ""; HotkeyRecord ??= "";
        HotkeyDraw ??= ""; HotkeyCaptureMenu ??= ""; HotkeyLastRegion ??= ""; HotkeyWindowList ??= ""; HotkeyWebPage ??= "";
        HotkeyRecordWindow ??= ""; HotkeyRecordScreen ??= ""; HotkeyAddCapture ??= "";
    }

    static bool SamePath(string? a, string b)
    {
        if (string.IsNullOrWhiteSpace(a)) return false;
        try { return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    static double Clamp(double v, double lo, double hi) => double.IsNaN(v) ? lo : Math.Min(hi, Math.Max(lo, v));

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), json);
                if (s != null)
                {
                    // Files written before versions existed have no SettingsVersion: treat them as version 1.
                    if (!File.ReadAllText(FilePath).Contains("\"SettingsVersion\"")) s.SettingsVersion = 1;
                    s.Normalize();
                    return s;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("settings load", ex);
            try { File.Copy(FilePath, FilePath + ".bad", true); } catch { }
        }
        var d = new AppSettings();
        d.Normalize();
        return d;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Log.Folder);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, json));
            File.Move(tmp, FilePath, true);
        }
        catch (Exception ex) { Log.Error("settings save", ex); }
    }
}
