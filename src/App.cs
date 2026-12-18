using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static ReadyZoom.Native;

namespace ReadyZoom;

internal sealed class App : Application
{
    public const string MessageWindowTitle = "ReadyZoomAndRecord.Messages.v1";
    const int HK_STILL = 1, HK_LIVE = 2, HK_LENS = 3, HK_IN = 4, HK_OUT = 5, HK_ESC = 6,
              HK_REGION = 7, HK_FULL = 8, HK_WINDOW = 9, HK_SCROLL = 10, HK_RECORD = 11, HK_DRAW = 12, HK_MENU = 13,
              HK_LAST = 14, HK_LIST = 15, HK_WEB = 16, HK_REC_WINDOW = 17, HK_REC_SCREEN = 18, HK_ADD = 19;

    public AppSettings Settings { get; private set; } = AppSettings.Load();
    public ImageSource? WindowIcon { get; private set; }
    public bool HotkeysPaused { get; private set; }
    public bool Exiting { get; private set; }
    /// <summary>Why a shortcut could not be registered, by setting name (missing or null = fine).</summary>
    public Dictionary<string, string?> HotkeyErrors { get; } = new();
    public event Action? HotkeysChanged;
    public event Action? LiveStateChanged;

    readonly string[] args;
    HwndSource? messages;
    HotkeyManager? hotkeys;
    TrayIcon? tray;
    LevelOsd? osd;
    SettingsWindow? settingsWindow;
    readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    bool hotkeysSuspended, busy;

    Recorder? recorder;
    RecordingBar? recBar;
    RegionFrame? recFrame;
    InputOverlay? recInput;
    IDisposable? recIcons;                  // desktop icons hidden for this recording
    WebcamOverlay? recCam;
    bool discardRecording;
    // Between picking what to record and the first frame (the countdown, then the recorder starting): a stop then
    // calls the recording off rather than being missed.
    bool recordStarting, stopWhileStarting;
    System.Threading.CancellationTokenSource? countdownStop;
    public bool IsRecording => recorder != null;
    public bool RecordingPaused => recorder?.Paused == true;

    /// <summary>
    /// For the test harness: the app object only (its settings), without what starting it does (the tray icon, shortcuts,
    /// update checks, windows). WPF raises Startup once the dispatcher runs, even without Run().
    /// </summary>
    internal static bool HarnessOnly;

    public App(string[] args)
    {
        this.args = args;
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (HarnessOnly) return;
        Log.Info($"Started: Ready Zoom and Record {LogReport.VersionText} on {LogReport.WindowsText}");
        DispatcherUnhandledException += (_, ex) =>
        {
            Log.Error("unhandled", ex.Exception);
            ClipCursorNone(IntPtr.Zero);
            ex.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) => { Log.Error("crash: " + ex.ExceptionObject); ClipCursorNone(IntPtr.Zero); DesktopIcons.RestoreNow(); };
        DesktopIcons.RestoreAfterCrash();
        TaskScheduler.UnobservedTaskException += (_, ex) => { Log.Error("task", ex.Exception); ex.SetObserved(); };

        if (Settings.Renderer == Renderer.Cpu) RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        WindowIcon = LoadWindowIcon();
        saveTimer.Tick += (_, _) => { saveTimer.Stop(); Settings.Save(); };

        messages = new HwndSource(new HwndSourceParameters(MessageWindowTitle) { ParentWindow = HWND_MESSAGE, WindowStyle = 0 });
        messages.AddHook(MessageHook);
        hotkeys = new HotkeyManager(messages.Handle);
        osd = new LevelOsd();
        tray = new TrayIcon(this);
        RegisterHotkeys();
        Rename.RemoveOldEntries();
        AutoStart.Apply(Settings.StartWithWindows);
        GpuInfo.ApplyPreference(Settings.Gpu);
        Settings.Save();          // keeps any moves made while loading (e.g. folders renamed with the app)
        {
            string captures = Settings.SaveFolder, videos = Settings.VideoFolder;
            bool sub = Settings.FileFolders != SubFolders.None;
            Task.Run(() => CaptureHistory.SeedIfNew(captures, sub, videos));
        }
        _ = Task.Run(TempRecordings.CleanUp);

        bool trayStart = args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        bool updated = args.Any(a => a.Equals("--updated", StringComparison.OrdinalIgnoreCase));
        bool silently = args.Any(a => a.Equals("--silent", StringComparison.OrdinalIgnoreCase));
        CleanUpAfterUpdate();
        bool notInstalled = InstallerFailed(restarted: updated, tell: !updated || silently);
        StartUpdateChecks(soon: notInstalled);
        string? cmd = Program.CommandFrom(args);
        if (notInstalled && updated) { if (!silently) ShowSettings("Updates"); }   // after a click: the Updates page says why
        else if (updated && silently) Log.Write($"updated to version {Updates.CurrentText} automatically");
        else if (updated) tray?.ShowTip("Updated", $"Ready Zoom and Record is now version {Updates.CurrentText}.", () => ShowSettings("Updates"));
        else if (cmd != null) RunCommand(cmd);
        else if (!trayStart && !Settings.StartInTray) ShowSettings();
        else if (!trayStart && !Settings.TrayTipShown) TrayTip();
    }

    // ------------------------------------------------------------------ updates

    /// <summary>A newer release found by a background check (null when none, or not checked yet).</summary>
    public UpdateInfo? AvailableUpdate { get; private set; }
    public event Action? UpdateFound;
    readonly DispatcherTimer updateTimer = new();

    /// <summary>The copy an update replaced goes once it has closed, and so do installers that aren't needed any more.</summary>
    void CleanUpAfterUpdate()
    {
        _ = Task.Run(Updates.CleanUpDownloads);
        string exe = Environment.ProcessPath ?? "";
        if (exe.Length == 0 || Updates.CleanUp(exe)) return;
        int tries = 0;
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        t.Tick += (_, _) => { if (Updates.CleanUp(exe) || ++tries >= 30) t.Stop(); };
        t.Start();
    }

    /// <summary>
    /// After an installer an update started: did the new version go in? The installer starts the app again when it's done
    /// (<paramref name="restarted"/>), whether or not it did, unless it ran as the app was closed; so the old version finding
    /// itself here means it didn't. That's said once per version (<paramref name="tell"/>: in the tray), and it isn't tried
    /// again by itself for a day. True when it didn't go in.
    /// </summary>
    bool InstallerFailed(bool restarted, bool tell)
    {
        if (Updates.Parse(Settings.UpdateFailed) is Version f && f <= Updates.Current)
        {
            Settings.UpdateFailed = "";          // it went in since
            Settings.UpdateFailedAt = null;
            SaveSoon();
        }
        if (Updates.Parse(Settings.UpdateInstalling) is not Version wanted) return false;
        // Started some other way while the installer is still at work: it closes this copy and starts it again, or the
        // next start checks. (The installer's first process is still ending as it starts the app again.)
        if (!restarted && Updates.InstallerRunning(Settings.UpdateInstallerPid)) return false;
        Settings.UpdateInstalling = "";
        Settings.UpdateInstallerPid = 0;
        SaveSoon();
        string text = Updates.Text(wanted);
        if (Updates.Current >= wanted) { Log.Write($"update {text} installed"); return false; }
        bool toldBefore = Settings.UpdateFailed == text;
        Settings.UpdateFailed = text;
        Settings.UpdateFailedAt = DateTime.Now;
        Log.Warn($"update {text} didn't go in; the installer's log is in {Updates.Folder}");
        if (tell && !toldBefore)
            tray?.ShowTip("Not updated", $"Ready Zoom and Record {text} couldn't be installed, so you still have {Updates.CurrentText}. " +
                                         "It tries again tomorrow.\nClick to install it now.", () => ShowSettings("Updates"));
        return true;
    }

    /// <summary>True for the version that didn't go in by itself less than a day ago (it isn't tried again by itself yet).</summary>
    public bool RecentlyFailed(UpdateInfo u) =>
        u.VersionText == Settings.UpdateFailed && Settings.UpdateFailedAt is DateTime t && DateTime.Now - t < TimeSpan.FromHours(20);

    /// <summary>
    /// Checks GitHub about once a day (if allowed), quietly. Something new is installed with nothing shown (if allowed),
    /// otherwise a tray message says so. <paramref name="soon"/>: the first check doesn't wait for a day to pass (so the
    /// Updates page has the version that didn't go in).
    /// </summary>
    void StartUpdateChecks(bool soon)
    {
        updateTimer.Interval = TimeSpan.FromSeconds(Updates.Quick ? 3 : 30);
        updateTimer.Tick += async (_, _) =>
        {
            updateTimer.Interval = TimeSpan.FromHours(3);
            if (!Settings.CheckForUpdates) return;
            bool now = soon;
            soon = false;
            if (!now && !Updates.Quick && Settings.LastUpdateCheck is DateTime last && DateTime.Now - last < TimeSpan.FromHours(20)) return;
            await CheckForUpdatesAsync(quiet: true);
        };
        updateTimer.Start();
    }

    /// <summary>Asks GitHub for the newest release. Returns it (newer or not); quiet checks swallow errors.</summary>
    public async Task<UpdateInfo?> CheckForUpdatesAsync(bool quiet)
    {
        try
        {
            var u = await Updates.LatestAsync();
            Settings.LastUpdateCheck = DateTime.Now;
            SaveSoon();
            if (u.Version > Updates.Current)
            {
                AvailableUpdate = u;
                UpdateFound?.Invoke();
                if (quiet && u.VersionText != Settings.SkipVersion && !RecentlyFailed(u))   // one that didn't go in was said already
                {
                    if (Settings.InstallUpdatesAutomatically && Updates.FileFor(u) != null) _ = DownloadSilentlyAsync(u);
                    else TellAboutUpdate(u);
                }
            }
            else AvailableUpdate = null;
            return u;
        }
        catch (Exception ex)
        {
            Log.Error("update check", ex);
            if (!quiet) throw;
            return null;
        }
    }

    void TellAboutUpdate(UpdateInfo u) =>
        tray?.ShowTip("Update available", $"Ready Zoom and Record {u.VersionText} is ready (you have {Updates.CurrentText}).\nClick to see what's new.", () => ShowSettings("Updates"));

    // ---- updates that install themselves, with nothing shown

    string? silentFile;                 // downloaded and checked, waiting for a quiet moment
    Version? silentVersion;
    bool silentDownloading;
    DispatcherTimer? silentTimer;

    /// <summary>True while an update is downloaded and waiting to go in at a quiet moment.</summary>
    public bool UpdateWaiting => silentFile != null;

    /// <summary>Downloads and checks the new version in the background, then waits for a quiet moment to put it in.</summary>
    async Task DownloadSilentlyAsync(UpdateInfo u)
    {
        if (silentDownloading || (silentFile != null && silentVersion == u.Version)) return;
        silentDownloading = true;
        try
        {
            string file = await Updates.DownloadAsync(u, null, default);
            if (silentFile != null && !string.Equals(silentFile, file, StringComparison.OrdinalIgnoreCase))
                try { File.Delete(silentFile); } catch { }     // an older one still waiting
            silentFile = file;
            silentVersion = u.Version;
            Log.Write($"update {u.VersionText} downloaded; it goes in at a quiet moment");
            UpdateFound?.Invoke();
            if (silentTimer == null)
            {
                silentTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Updates.Quick ? 2 : 60) };
                silentTimer.Tick += (_, _) => InstallIfQuiet();
            }
            silentTimer.Start();
        }
        catch (Exception ex)
        {
            Log.Error("automatic update download", ex);     // tried again at the next check
        }
        finally { silentDownloading = false; }
    }

    /// <summary>
    /// A quiet moment: nothing recording, zooming or capturing, no window of the app open (a pinned picture, the settings,
    /// a recording waiting to be saved) and nobody at the keyboard or mouse for a few minutes. Restarting then loses nothing.
    /// </summary>
    bool QuietMoment() =>
        !Exiting && !busy && recorder == null && LiveZoom.Active == null && addingTo == null
        && !Windows.OfType<Window>().Any(w => w.IsVisible)
        && Native.IdleTime() >= TimeSpan.FromSeconds(Updates.Quick ? 5 : 180);

    void InstallIfQuiet()
    {
        if (silentFile == null || !Settings.InstallUpdatesAutomatically || !Settings.CheckForUpdates) { silentTimer?.Stop(); return; }
        if (!QuietMoment()) return;
        silentTimer?.Stop();
        string file = silentFile;
        silentFile = null;
        string? error = ApplyUpdate(file, silently: true);         // on success the app closes; the new version starts
        if (error == null) return;
        // It can't go in by itself (the installer can't be started, the folder can't be written to): it's offered the
        // usual way, and tried by itself again a day later.
        Log.Warn("automatic update: " + error);
        NotInstalled(silentVersion);
        try { File.Delete(file); } catch { }
        UpdateFound?.Invoke();
        if (AvailableUpdate is { } u) TellAboutUpdate(u);
    }

    void NotInstalled(Version? v)
    {
        if (v == null) return;
        Settings.UpdateFailed = Updates.Text(v);
        Settings.UpdateFailedAt = DateTime.Now;
        SaveSoon();
    }

    /// <summary>
    /// Puts a downloaded, checked update in and restarts into it: an installer is started (it waits for the app to close,
    /// then starts the new version), or the program is swapped in and started. Returns what went wrong, or null (and the
    /// app exits). <paramref name="silently"/>: nothing is shown, and the new version starts in the tray with no message;
    /// otherwise the installer shows its progress.
    /// </summary>
    public string? ApplyUpdate(string downloaded, bool silently = false)
    {
        if (recorder != null) return "Stop the recording first, then update.";
        string exe = Environment.ProcessPath ?? "";
        if (exe.Length == 0) return "This copy's location couldn't be found.";
        if (Updates.IsInstaller(downloaded))
        {
            string? error = StartInstaller(downloaded, silently ? "auto" : "click");
            if (error != null) return error;
        }
        else
        {
            string? problem = Updates.Install(downloaded, exe);
            if (problem != null) return problem;
            try { Process.Start(new ProcessStartInfo(exe, silently ? "--restart --tray --updated --silent" : "--restart --updated") { UseShellExecute = false }); }
            catch (Exception ex)
            {
                Updates.Restore(exe);
                return "The new version couldn't be started (" + ex.Message + "), so nothing was changed.";
            }
        }
        if (silentFile != null && !string.Equals(silentFile, downloaded, StringComparison.OrdinalIgnoreCase))
        {
            try { File.Delete(silentFile); } catch { }    // one waiting for a quiet moment isn't needed now
            silentFile = null;
        }
        ExitNow();          // open pictures were asked about first (by hand), or none are open (automatically)
        return null;
    }

    /// <summary>
    /// Starts a downloaded installer (see <see cref="Updates.RunInstaller"/>), noting which version it's for so the next
    /// start can tell whether it went in. Null once it has started, otherwise what went wrong.
    /// </summary>
    string? StartInstaller(string setup, string mode)
    {
        var fv = FileVersionInfo.GetVersionInfo(setup);
        Settings.UpdateInstalling = $"{fv.FileMajorPart}.{fv.FileMinorPart}.{fv.FileBuildPart}";
        try { Settings.UpdateInstallerPid = Updates.RunInstaller(setup, mode); }
        catch (Exception ex)
        {
            Log.Error("starting the installer", ex);
            Settings.UpdateInstalling = "";
            Settings.UpdateInstallerPid = 0;
            return "The installer couldn't be started (" + ex.Message + ").";
        }
        finally { Settings.Save(); }
        Log.Write($"installer for {Settings.UpdateInstalling} started ({mode})");
        return null;
    }

    /// <summary>
    /// Exiting by choice, with an update downloaded and waiting for a quiet moment: it goes in now, with nothing shown,
    /// and the app isn't started again (the next start is the new version).
    /// </summary>
    void InstallOnExit()
    {
        if (silentFile is not string file || recorder != null || recordStarting) return;
        if (!Settings.InstallUpdatesAutomatically || !Settings.CheckForUpdates) return;
        silentFile = null;
        silentTimer?.Stop();
        string? error;
        if (Updates.IsInstaller(file)) error = StartInstaller(file, "exit");
        else
        {
            string exe = Environment.ProcessPath ?? "";
            error = exe.Length == 0 ? "this copy's location couldn't be found" : Updates.Install(file, exe);
        }
        if (error == null) Log.Write($"update {silentVersion} goes in as the app closes");
        else { Log.Warn("update on exit: " + error); NotInstalled(silentVersion); }
    }

    static ImageSource? LoadWindowIcon()
    {
        try
        {
            using var s = typeof(App).Assembly.GetManifestResourceStream("ReadyZoom.app.ico");
            if (s == null) return null;
            var f = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            f.Freeze();
            return f;
        }
        catch (Exception ex) { Log.Error("window icon", ex); return null; }
    }

    IntPtr MessageHook(IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled)
    {
        if (hotkeys != null && hotkeys.Handle(msg, wp)) { handled = true; return IntPtr.Zero; }
        if (msg == WM_COPYDATA)
        {
            try
            {
                var cds = Marshal.PtrToStructure<COPYDATASTRUCT>(lp);
                string cmd = Marshal.PtrToStringUni(cds.lpData, cds.cbData / 2) ?? "";
                Dispatcher.BeginInvoke(() => RunCommand(cmd));
            }
            catch (Exception ex) { Log.Error("command", ex); }
            handled = true;
            return new IntPtr(1);
        }
        return IntPtr.Zero;
    }

    /// <summary>Commands from the command line or a second copy of the app (ReadyZoomAndRecord.exe --still, --region, …).</summary>
    public void RunCommand(string cmd)
    {
        switch (cmd.Trim().ToLowerInvariant())
        {
            case "still": ToggleStill(); break;
            case "live": ToggleLive(LiveView.FullScreen); break;
            case "lens": ToggleLive(LiveView.Lens); break;
            case "stop": StopLive(); StillZoomWindow.Current?.BeginClose(); StopRecording(); break;
            case "in": ZoomStep(1); break;
            case "out": ZoomStep(-1); break;
            case "menu": ShowCaptureMenu(); break;
            case "history": ShowHistory(); break;
            case "region": CaptureRegion(); break;
            case "screen": CaptureFullScreen(); break;
            case "window": CaptureWindow(); break;
            case "windowlist": TrayMenu.Toggle(this, true); break;
            case "lastregion": CaptureLastRegion(); break;
            case "scroll": CaptureScrolling(false); break;
            case "webpage": CaptureScrolling(true); break;
            case "record": ToggleRecording(RecordKind.Region); break;
            case "recordwindow": ToggleRecording(RecordKind.Window); break;
            case "recordscreen": ToggleRecording(RecordKind.Screen); break;
            case "draw": ToggleDraw(); break;
            case "exit": ExitApp(); break;
            default: ShowSettings(); break;
        }
    }

    // ------------------------------------------------------------------ keyboard shortcuts

    public void RegisterHotkeys()
    {
        if (hotkeys == null) return;
        hotkeys.UnregisterAll();
        HotkeyErrors.Clear();
        if (!HotkeysPaused && !hotkeysSuspended)
        {
            var used = new Dictionary<Hotkey, string>();
            void Reg(int id, string setting, string label, string text, bool repeat, Action action)
            {
                var hk = Hotkey.Parse(text);
                if (hk.IsEmpty) return;
                if (used.TryGetValue(hk, out var other)) { HotkeyErrors[setting] = $"Already used for {other}."; return; }
                used[hk] = label;
                HotkeyErrors[setting] = hotkeys.Register(id, hk, repeat, action);
            }
            var s = Settings;
            Reg(HK_STILL, nameof(s.HotkeyStill), "still zoom", s.HotkeyStill, false, ToggleStill);
            Reg(HK_LIVE, nameof(s.HotkeyLive), "live zoom", s.HotkeyLive, false, () => ToggleLive(LiveView.FullScreen));
            Reg(HK_LENS, nameof(s.HotkeyLens), "the live lens", s.HotkeyLens, false, () => ToggleLive(LiveView.Lens));
            Reg(HK_IN, nameof(s.HotkeyZoomIn), "zoom in", s.HotkeyZoomIn, true, () => ZoomStep(1));
            Reg(HK_OUT, nameof(s.HotkeyZoomOut), "zoom out", s.HotkeyZoomOut, true, () => ZoomStep(-1));
            Reg(HK_REGION, nameof(s.HotkeyRegion), "region capture", s.HotkeyRegion, false, CaptureRegion);
            Reg(HK_FULL, nameof(s.HotkeyFullScreen), "full-screen capture", s.HotkeyFullScreen, false, CaptureFullScreen);
            Reg(HK_WINDOW, nameof(s.HotkeyWindow), "window capture", s.HotkeyWindow, false, () => CaptureWindow(true));
            Reg(HK_LIST, nameof(s.HotkeyWindowList), "the window list", s.HotkeyWindowList, false, () => TrayMenu.Toggle(this, true));
            Reg(HK_LAST, nameof(s.HotkeyLastRegion), "last region", s.HotkeyLastRegion, false, CaptureLastRegion);
            Reg(HK_SCROLL, nameof(s.HotkeyScroll), "scrolling capture", s.HotkeyScroll, false, () => CaptureScrolling(false));
            Reg(HK_WEB, nameof(s.HotkeyWebPage), "web page capture", s.HotkeyWebPage, false, () => CaptureScrolling(true));
            Reg(HK_RECORD, nameof(s.HotkeyRecord), "recording", s.HotkeyRecord, false, () => ToggleRecording(RecordKind.Region));
            Reg(HK_REC_WINDOW, nameof(s.HotkeyRecordWindow), "window recording", s.HotkeyRecordWindow, false, () => ToggleRecording(RecordKind.Window));
            Reg(HK_REC_SCREEN, nameof(s.HotkeyRecordScreen), "screen recording", s.HotkeyRecordScreen, false, () => ToggleRecording(RecordKind.Screen));
            Reg(HK_DRAW, nameof(s.HotkeyDraw), "draw on screen", s.HotkeyDraw, false, ToggleDraw);
            Reg(HK_MENU, nameof(s.HotkeyCaptureMenu), "the capture menu", s.HotkeyCaptureMenu, false, ShowCaptureMenu);
            Reg(HK_ADD, nameof(s.HotkeyAddCapture), "add capture", s.HotkeyAddCapture, false, AddCaptureKey);
        }
        UpdateEscHotkey();
        tray?.Refresh();
        HotkeysChanged?.Invoke();
    }

    void UpdateEscHotkey()
    {
        if (hotkeys == null) return;
        bool want = !hotkeysSuspended && Settings.LiveEscExits && LiveZoom.Active is { Stopping: false };
        if (want && !hotkeys.IsRegistered(HK_ESC)) hotkeys.Register(HK_ESC, new Hotkey(0, VK_ESCAPE), false, OnEsc);
        else if (!want) hotkeys.Unregister(HK_ESC);
    }

    void OnEsc()
    {
        if (LiveZoom.Active != null) StopLive();
        else StillZoomWindow.Current?.BeginClose();
        UpdateEscHotkey();
    }

    /// <summary>While a shortcut box in Settings is listening, the shortcuts must not fire.</summary>
    public void SuspendHotkeys() { hotkeysSuspended = true; RegisterHotkeys(); }
    public void ResumeHotkeys() { hotkeysSuspended = false; RegisterHotkeys(); }

    public void SetHotkeysPaused(bool paused)
    {
        HotkeysPaused = paused;
        RegisterHotkeys();
    }

    // ------------------------------------------------------------------ zoom modes

    public void ToggleStill()
    {
        if (StillZoomWindow.Current is { } w) { w.BeginClose(); return; }
        double? level = null;
        bool fromLive = false;
        if (LiveZoom.Active is { } live)
        {
            // Freeze what live zoom is showing: same level, same place.
            level = live.Stopping ? null : live.CurrentLevel;
            fromLive = level != null;
            live.Stop(false);
            live.Join(1000);
            osd?.HideNow();
        }
        try { StillZoomWindow.Open(this, level, fromLive); }
        catch (Exception ex) { Log.Error("still zoom", ex); tray?.ShowTip("Still zoom could not start", ex.Message); }
    }

    public void ToggleLive(LiveView view)
    {
        if (LiveZoom.Active is { Stopping: false } a)
        {
            if (a.View == view) StopLive();
            else StartLive(view, a.Target);
            return;
        }
        StartLive(view, null);
    }

    public void StartLive(LiveView view, double? level)
    {
        StillZoomWindow.Current?.CloseNow();
        if (LiveZoom.Active is { } old) { old.Stop(false); old.Join(1000); }
        var s = Settings;
        var o = new LiveOptions
        {
            Level = level ?? s.LiveStartZoom, Step = s.LiveZoomStep, View = view,
            LensWidth = s.LensWidth, LensHeight = s.LensHeight, Shape = s.LensShape,
            UseGpu = s.Renderer == Renderer.Gpu, Smooth = s.LiveSmooth, Animate = s.LiveAnimate,
            FollowMonitors = s.LiveFollowMonitors, Filter = s.LiveFilter, FpsCap = s.LiveFps,
            Exclude = osd != null ? new[] { osd.Hwnd } : Array.Empty<IntPtr>(),
        };
        var z = LiveZoom.Start(o, Dispatcher);
        z.Ended += OnLiveEnded;
        if (s.LiveWheel != WheelModifier.Off)
            WheelHook.Start(s.LiveWheel, notches =>
            {
                // On the hook thread: change the level, then let the UI thread show it.
                var lz = LiveZoom.Active;
                if (lz == null || lz.Stopping) return;
                double t = lz.ZoomBy(notches);
                Dispatcher.BeginInvoke(() => ShowLevel(t, null));
            });
        UpdateEscHotkey();
        tray?.Refresh();
        LiveStateChanged?.Invoke();
        if (s.LiveShowLevel) ShowLevel(z.Target, LiveHint());
    }

    string LiveHint()
    {
        var s = Settings;
        var parts = new List<string>();
        string wheel = s.LiveWheel switch { WheelModifier.CtrlAlt => "Ctrl+Alt+wheel", WheelModifier.CtrlShift => "Ctrl+Shift+wheel", WheelModifier.Ctrl => "Ctrl+wheel", _ => "" };
        if (wheel.Length > 0) parts.Add(wheel + " zooms");
        if (s.LiveEscExits) parts.Add("Esc stops");
        else if (!Hotkey.Parse(s.HotkeyLive).IsEmpty) parts.Add(Hotkey.Parse(s.HotkeyLive) + " stops");
        return string.Join("  ·  ", parts);
    }

    void ShowLevel(double level, string? hint)
    {
        if (!Settings.LiveShowLevel || osd == null) return;
        if (LiveZoom.Active is not { Stopping: false }) return;
        osd.ShowMessage($"{level:0.0#}×", hint, Monitors.FromCursor(), hint != null ? 2.2 : 0.9);
    }

    public void StopLive()
    {
        if (LiveZoom.Active is { } a) a.Stop(Settings.LiveAnimate);
        osd?.HideNow();
        UpdateEscHotkey();
        tray?.Refresh();
    }

    void OnLiveEnded(LiveZoom z)
    {
        if (z.FailReason != null) tray?.ShowTip("Live zoom stopped", z.FailReason);
        if (LiveZoom.Active == null)
        {
            WheelHook.Stop();
            osd?.HideNow();
        }
        if (Settings.LiveRemember && z.FailReason == null) { Settings.LiveStartZoom = z.Target; SaveSoon(); }
        UpdateEscHotkey();
        tray?.Refresh();
        LiveStateChanged?.Invoke();
    }

    void ZoomStep(int dir)
    {
        if (StillZoomWindow.Current is { } w) { w.ZoomBy(dir); return; }
        if (LiveZoom.Active is { Stopping: false } a) { ShowLevel(a.ZoomBy(dir), null); return; }
        if (dir > 0) StartLive(LiveView.FullScreen, null);
    }

    // ------------------------------------------------------------------ screen capture

    public void ShowCaptureMenu() => TrayMenu.Toggle(this);

    /// <summary>The capture delay's countdown, while it runs: another capture started meanwhile (its shortcut, say) stops it.</summary>
    CancellationTokenSource? countdown;

    /// <summary>
    /// Runs one capture at a time, after the optional delay (Settings, or <paramref name="delay"/>), and reports failures.
    /// <paramref name="what"/> names the capture for the log; <paramref name="then"/> says, under the countdown, what
    /// happens when it ends ("Then drag an area"). A capture started during the countdown stops it instead.
    /// </summary>
    async void RunCapture(Func<Task> body, int? delay = null, string what = "Capture", string? then = null)
    {
        if (busy)
        {
            if (countdown is { IsCancellationRequested: false } cd) cd.Cancel();
            return;
        }
        busy = true;
        addBar?.Hide();                     // out of the way of the selection; back if no picture is taken
        try
        {
            int wait = delay ?? Settings.CaptureDelay;
            Log.Info($"Capture: {what}" + (wait > 0 ? $", after a {wait} s delay" : ""));
            if (wait > 0)
            {
                using var cd = new CancellationTokenSource();
                countdown = cd;
                try
                {
                    // Next to the pointer, so it's seen wherever one is looking, and saying what comes next (dragging
                    // before the screen dims does nothing)
                    for (int n = wait; n > 0; n--)
                    {
                        osd?.ShowNearPointer(n.ToString(), (then ?? "Then the picture is taken") + "\nPress the shortcut again to cancel", 1.2);
                        await Task.Delay(1000, cd.Token);
                    }
                }
                catch (OperationCanceledException)
                {
                    osd?.ShowNearPointer("Canceled", "No picture was taken", 1.0);
                    Log.Info("Capture: canceled during the countdown");
                    return;
                }
                finally { countdown = null; }
                osd?.HideNow();
                await Task.Delay(80);
            }
            await body();
        }
        catch (Exception ex)
        {
            Log.Error("capture", ex);
            tray?.ShowTip("Capture didn't work", ex.Message);
        }
        finally
        {
            busy = false;
            if (addingTo != null) addBar?.Show();
        }
    }

    // A save menu or editor waiting for another capture (its Add capture button): the next picture, taken from the bar
    // at the top of the screen, a shortcut or the tray menu, is added to it instead of opening a menu of its own.
    ICaptureTarget? addingTo;
    AddCaptureBar? addBar;

    /// <summary>How many captures the waiting save menu or editor holds, or null when none is waiting.</summary>
    public int? AddingCount => addingTo?.CaptureCount;

    public void BeginAddCapture(ICaptureTarget w)
    {
        if (recordingTo != null) CancelAddRecording();
        if (addingTo != null && addingTo != w) addingTo.ComeBack();
        addingTo = w;
        addBar?.Close();
        addBar = new AddCaptureBar(this, w.CaptureCount);
        addBar.Show();
    }

    /// <summary>The bar's Back (or the tray menu's, or the Add capture shortcut): the window comes back as it was.</summary>
    public void CancelAddCapture()
    {
        var w = addingTo;
        EndAddCapture();
        w?.ComeBack();
    }

    public void CaptureTargetClosed(ICaptureTarget w)
    {
        if (addingTo == w) EndAddCapture();
    }

    /// <summary>Pictures from a file or the clipboard (the bar's More menu) for the waiting window.</summary>
    public void AddPictures(IReadOnlyList<BitmapSource> pictures)
    {
        if (addingTo is not { } target || pictures.Count == 0) return;
        EndAddCapture();
        foreach (var p in pictures) target.Append(p);
    }

    /// <summary>
    /// The Add capture shortcut: while adding, back to the window without one; otherwise starts adding to the save menu or
    /// editor in front (or the last one opened).
    /// </summary>
    void AddCaptureKey()
    {
        if (addingTo != null) { CancelAddCapture(); return; }
        if (recordingTo != null) { CancelAddRecording(); return; }
        var open = Windows.OfType<Window>().Where(w => w.IsVisible && (w is CaptureResultWindow || w is ImageEditorWindow { Standalone: true } || w is RecordingWindow)).ToList();
        var target = open.FirstOrDefault(w => w.IsActive) ?? open.LastOrDefault();
        if (target is CaptureResultWindow m) m.AddCapture();
        else if (target is ImageEditorWindow ed) ed.AddCapture();
        else if (target is RecordingWindow rw) rw.AddRecording();
        else tray?.ShowTip("Add capture", "Take a capture first: the shortcut adds another one to its save menu (or the editor).");
    }

    void EndAddCapture()
    {
        addingTo = null;
        addBar?.Close();
        addBar = null;
    }

    // A recording window waiting for another recording (its Add recording button): the next recording, started from the
    // bar at the top of the screen, a shortcut or the tray menu, is added to it instead of opening a window of its own.
    RecordingWindow? recordingTo;
    AddRecordingBar? addRecBar;

    /// <summary>How many recordings the waiting recording window holds, or null when none is waiting.</summary>
    public int? AddingRecordings => recordingTo?.Count;

    public void BeginAddRecording(RecordingWindow w)
    {
        if (addingTo != null) CancelAddCapture();
        if (recordingTo != null && recordingTo != w) recordingTo.ComeBack();
        recordingTo = w;
        w.Hide();
        addRecBar?.Close();
        addRecBar = new AddRecordingBar(this, w.Count);
        addRecBar.Show();
        tray?.Refresh();
    }

    /// <summary>The bar's Back (or the tray menu's, or the Add capture shortcut): the recording window comes back as it was.</summary>
    public void CancelAddRecording()
    {
        var w = recordingTo;
        EndAddRecording();
        w?.ComeBack();
    }

    public void RecordingTargetClosed(RecordingWindow w)
    {
        if (recordingTo == w) EndAddRecording();
    }

    void EndAddRecording()
    {
        recordingTo = null;
        addRecBar?.Close();
        addRecBar = null;
        tray?.Refresh();
    }

    (Capture frozen, RECT rect) Freeze()
    {
        var vr = ScreenGrab.VirtualScreen;
        return (Grab(vr), vr);
    }

    /// <summary>The screen as it is now, without the desktop icons when Settings › Capture asks for that.</summary>
    Capture Grab(RECT r)
    {
        using (DesktopIcons.Hide(Settings.HideDesktopIcons))
        {
            try { DwmFlush(); } catch { }
            return Capture.Screen(r, Settings.CaptureCursor);
        }
    }

    public void CaptureRegion() => RunCapture(async () =>
    {
        var (frozen, vr) = Freeze();
        var pick = await SelectionOverlay.PickAsync(this, PickMode.Region, frozen, vr);
        if (pick == null) return;
        var r = ScreenGrab.Intersect(pick.Rect, vr);
        if (ScreenGrab.IsEmpty(r)) return;
        if (pick.Window == IntPtr.Zero) { Settings.LastRegion = new[] { r.Left, r.Top, r.Right, r.Bottom }; SaveSoon(); }
        var bmp = pick.Window != IntPtr.Zero ? await WindowOnly(pick.Window) : null;
        HandleCapture(bmp ?? frozen.Crop(r.Left - vr.Left, r.Top - vr.Top, r.Width, r.Height), pick.Window != IntPtr.Zero ? "Window" : "Region", pick.Title);
    }, what: "Region", then: "Then drag an area");

    /// <summary>
    /// The window's own pixels, even where something covers it, when Settings › Capture › Window pictures asks for
    /// that; otherwise (or when Windows can't) null, and the picture comes from the screen as it looked.
    /// </summary>
    async Task<BitmapSource?> WindowOnly(IntPtr hwnd)
    {
        if (Settings.WindowCapture != WindowCapture.WindowOnly) return null;
        try { return await ScreenGrab.WindowSnapshotAsync(hwnd, Settings.CaptureCursor); }
        catch (Exception ex) { Log.Error("window snapshot", ex); return null; }
    }

    /// <summary>The window in front, when it is one worth capturing (not the desktop, the taskbar or this app's own).</summary>
    static IntPtr ActiveWindow()
    {
        IntPtr h = GetForegroundWindow();
        if (h == IntPtr.Zero || !IsWindowVisible(h) || IsIconic(h)) return IntPtr.Zero;
        GetWindowThreadProcessId(h, out int pid);
        if (pid == Environment.ProcessId) return IntPtr.Zero;
        var cls = new System.Text.StringBuilder(64);
        GetClassName(h, cls, cls.Capacity);
        return cls.ToString() is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Progman" or "WorkerW" or "NotifyIconOverflowWindow"
            ? IntPtr.Zero : h;
    }

    public void CaptureFullScreen() => CaptureFullScreen(null);

    /// <summary>The screen the mouse is on; <paramref name="delay"/> seconds first instead of Settings' delay (the add bar's "in 3 s").</summary>
    public void CaptureFullScreen(int? delay) => RunCapture(() =>
    {
        var m = Monitors.FromCursor();
        HandleCapture(Grab(m.Bounds).Bitmap, "Screen", null);
        return Task.CompletedTask;
    }, delay, "Full screen", "Then the screen is captured");

    /// <summary>
    /// Click a window to capture it; from the shortcut, with "take the active window" on, the window in front straight
    /// away (the window that was in front when the shortcut was pressed, so a delay doesn't change which).
    /// </summary>
    public void CaptureWindow(bool fromShortcut = false)
    {
        IntPtr active = fromShortcut && Settings.WindowShortcutActive ? ActiveWindow() : IntPtr.Zero;
        RunCapture(async () =>
        {
            if (active != IntPtr.Zero && IsWindow(active))
            {
                var bmp = await WindowOnly(active);
                if (bmp == null)
                {
                    try { DwmFlush(); } catch { }
                    var ar = ScreenGrab.Intersect(ScreenGrab.Bounds(active), ScreenGrab.VirtualScreen);
                    if (ScreenGrab.IsEmpty(ar)) return;
                    bmp = Capture.Screen(ar, Settings.CaptureCursor).Bitmap;
                }
                HandleCapture(bmp, "Window", ScreenGrab.Title(active));
                return;
            }
            var (frozen, vr) = Freeze();
            var pick = await SelectionOverlay.PickAsync(this, PickMode.Window, frozen, vr);
            if (pick == null) return;
            var r = ScreenGrab.Intersect(pick.Rect, vr);
            if (ScreenGrab.IsEmpty(r)) return;
            var own = pick.Window != IntPtr.Zero ? await WindowOnly(pick.Window) : null;
            HandleCapture(own ?? frozen.Crop(r.Left - vr.Left, r.Top - vr.Top, r.Width, r.Height), "Window", pick.Title);
        }, what: active != IntPtr.Zero ? "Window (the one in front)" : "Window",
           then: active != IntPtr.Zero ? "Then the window in front is captured" : "Then click a window");
    }

    public void CaptureWindowFromList(WindowInfo w) => RunCapture(async () =>
    {
        if (IsIconic(w.Hwnd)) { ShowWindow(w.Hwnd, SW_RESTORE); await Task.Delay(400); }
        // The window's own pixels, even when other windows cover it (unless Settings says "as on screen").
        var bmp = Settings.WindowCapture == WindowCapture.Screen ? null : await ScreenGrab.WindowSnapshotAsync(w.Hwnd, Settings.CaptureCursor);
        if (bmp == null)
        {
            SetForegroundWindow(w.Hwnd);
            await Task.Delay(350);
            try { DwmFlush(); } catch { }
            var r = ScreenGrab.Intersect(ScreenGrab.Bounds(w.Hwnd), ScreenGrab.VirtualScreen);
            if (ScreenGrab.IsEmpty(r)) return;
            bmp = Capture.Screen(r, Settings.CaptureCursor).Bitmap;
        }
        HandleCapture(bmp, "Window", w.Title);
    }, what: "Window from the list", then: "Then the window is captured");

    public void CaptureLastRegion()
    {
        if (Settings.LastRegion is not { Length: 4 } a) { CaptureRegion(); return; }
        RunCapture(() =>
        {
            var r = ScreenGrab.Intersect(new RECT(a[0], a[1], a[2], a[3]), ScreenGrab.VirtualScreen);
            if (!ScreenGrab.IsEmpty(r)) HandleCapture(Grab(r).Bitmap, "Region", null);
            return Task.CompletedTask;
        }, what: "Last region", then: "Then the same area is captured");
    }

    public void CaptureScrolling(bool webPage) => RunCapture(async () =>
    {
        var (frozen, vr) = Freeze();
        var pick = await SelectionOverlay.PickAsync(this, PickMode.ScrollTarget, frozen, vr);
        if (pick == null) return;
        var r = ScreenGrab.Intersect(pick.Rect, vr);
        if (r.Width < 40 || r.Height < 40) return;
        await Task.Delay(120);
        var bmp = await ScrollCapture.RunAsync(r, pick.Window, pick.Point, webPage || Settings.ScrollToTopFirst, Settings.ScrollMaxHeight,
                                               webPage ? "Web page" : "Scrolling", Settings.ScrollKeepScreens);
        if (bmp != null) HandleCapture(bmp, webPage ? "Web page" : "Scrolling", pick.Title);
    }, what: webPage ? "Full web page" : "Scrolling", then: webPage ? "Then click the page" : "Then click the part that scrolls");

    /// <summary>What happens to a fresh capture: the menu, or straight to file and/or clipboard (Settings › Capture).</summary>
    public void HandleCapture(BitmapSource bmp, string kind, string? title)
    {
        if (Settings.CaptureSound) Shutter.Play();
        if (addingTo is { } target)
        {
            EndAddCapture();
            target.Append(bmp);
            return;
        }
        switch (Settings.AfterCapture)
        {
            case AfterCapture.Save:
                _ = SaveCaptureAsync(bmp, kind, title, false);
                break;
            case AfterCapture.Copy:
                bool copied = Output.CopyImage(bmp);
                if (!copied || Settings.ShowNotifications)
                    tray?.ShowTip("Copied", copied ? $"{bmp.PixelWidth} × {bmp.PixelHeight} picture copied to the clipboard." : "The clipboard was busy.");
                break;
            case AfterCapture.SaveAndCopy:
                _ = SaveCaptureAsync(bmp, kind, title, true);
                break;
            case AfterCapture.Edit:
                var editor = new ImageEditorWindow(this, bmp, standalone: true, kind: kind, windowTitle: title);
                editor.Show();
                editor.Activate();
                break;
            default:
                var w = new CaptureResultWindow(this, bmp, kind, title);
                w.Show();
                break;
        }
    }

    /// <summary>Saves a fresh capture; copyToo copies the picture once it is saved (so it, not the file's path, ends up on the clipboard).</summary>
    async Task SaveCaptureAsync(BitmapSource bmp, string kind, string? title, bool copyToo)
    {
        try
        {
            var saved = await Output.SaveAsync(bmp, Settings, kind, title);
            if (copyToo) Output.CopyImage(bmp);
            NotifySaved(copyToo ? saved with { PathCopied = false } : saved);
        }
        catch (OperationCanceledException) { if (copyToo) Output.CopyImage(bmp); }
        catch (Exception ex) { Log.Error("save capture", ex); tray?.ShowTip("Couldn't save", ex.Message); }
    }

    public void NotifySaved(SavedPicture saved) =>
        NotifySaved(saved.Path, saved.PathCopied ? (saved.Note != null ? saved.Note + "\n" : "") + "Its path is on the clipboard." : saved.Note);

    /// <summary>
    /// The "Saved" message (unless Settings › Capture turns these off); <paramref name="note"/> is an extra line (what a
    /// size limit changed, for example).
    /// </summary>
    public void NotifySaved(string path, string? note = null)
    {
        CaptureHistory.Add(path);
        if (!Settings.ShowNotifications) return;
        tray?.ShowTip("Saved", $"{Path.GetFileName(path)}\n{(note != null ? note + "\n" : "")}Click to show it in its folder.", () => ShowInFolder(path));
    }

    /// <summary>A note by the clock (always shown: it answers something the user just did).</summary>
    public void ShowTip(string title, string text) => tray?.ShowTip(title, text);

    /// <summary>Recent captures and recordings.</summary>
    public void ShowHistory()
    {
        if (Exiting) return;
        HistoryWindow.ShowFor(this);
    }

    public static void ShowInFolder(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error("show in folder", ex); }
    }

    public void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { Log.Error("open folder", ex); }
    }

    // ------------------------------------------------------------------ screen recording

    public async void ToggleRecording(RecordKind kind)
    {
        if (recorder != null || recordStarting) { StopRecording(); return; }
        if (busy) return;
        busy = true;
        RECT area;
        MonitorInfo mon;
        string? title = null;
        RecordTarget target;
        try
        {
            StillZoomWindow.Current?.CloseNow();
            if (kind == RecordKind.Screen)
            {
                mon = Monitors.FromCursor();
                area = mon.Bounds;
                target = new RecordTarget { Kind = RecordKind.Screen, Monitor = mon };
            }
            else
            {
                var (frozen, vr) = Freeze();
                var pick = await SelectionOverlay.PickAsync(this, kind == RecordKind.Region ? PickMode.RecordRegion : PickMode.RecordWindow, frozen, vr);
                if (pick == null) return;
                if (kind == RecordKind.Region)
                {
                    mon = pick.Monitor;
                    area = ScreenGrab.Intersect(pick.Rect, mon.Bounds);
                    target = new RecordTarget { Kind = RecordKind.Region, Monitor = mon, Region = area };
                }
                else
                {
                    if (pick.Window == IntPtr.Zero) return;
                    mon = Monitors.FromPoint(new POINT(pick.Rect.Left + pick.Rect.Width / 2, pick.Rect.Top + pick.Rect.Height / 2));
                    area = ScreenGrab.Bounds(pick.Window);
                    title = pick.Title;
                    target = new RecordTarget { Kind = RecordKind.Window, Window = pick.Window, Monitor = mon, Title = title };
                    SetForegroundWindow(pick.Window);
                }
            }
            recordStarting = true;
            stopWhileStarting = false;
            addRecBar?.Hide();          // adding to a recording window: the bar comes back if this is called off
            countdownStop = new System.Threading.CancellationTokenSource();
            // Desktop icons go before the countdown and stay away until the recording ends (a window recording sees only its window).
            if (kind != RecordKind.Window) recIcons = DesktopIcons.Hide(Settings.HideDesktopIcons);
            // The webcam comes on before the countdown, so it is there from the first frame (a window recording sees only its window).
            if (Settings.RecordWebcam && kind != RecordKind.Window)
                recCam = await WebcamOverlay.OpenAsync(ScreenGrab.Intersect(area, mon.Bounds), mon.Scale, Settings.WebcamSize,
                                                       problem => tray?.ShowTip("Recording without the webcam", problem));
            if (Settings.RecordCountdown && !await Countdown.RunAsync(ScreenGrab.Intersect(area, mon.Bounds), 3, countdownStop.Token, Settings.RecordMic)) return;
            if (stopWhileStarting) return;
            var opts = new RecordOptions
            {
                Fps = Settings.RecordFps, Quality = Settings.RecordQuality, Cursor = Settings.RecordCursor,
                SystemAudio = Settings.RecordSystemAudio, Microphone = Settings.RecordMic,
            };
            var started = await Recorder.StartAsync(target, opts, Recorder.TempPath());
            if (stopWhileStarting)
            {
                // Stopped before anything was recorded: there is nothing to keep.
                started.Stop();
                await started.Completion;
                TempRecordings.Remove(started.FilePath);
                Log.Write("Recording stopped as it was starting; nothing kept.");
                return;
            }
            recorder = started;
        }
        catch (Exception ex)
        {
            Log.Error("start recording", ex);
            tray?.ShowTip("Recording couldn't start", ex.Message);
            recorder = null;
            return;
        }
        finally
        {
            busy = false;
            recordStarting = false;
            countdownStop?.Dispose();
            countdownStop = null;
            if (recorder == null)
            {
                recCam?.Close(); recCam = null; recIcons?.Dispose(); recIcons = null;     // called off: the camera goes off, the icons come back
                if (recordingTo != null) addRecBar?.Show();
            }
        }

        var rec = recorder;
        if (kind == RecordKind.Region) { recFrame = new RegionFrame(area, mon.Scale); recFrame.Show(); }
        // Clicks and shortcuts drawn over the area, so they are recorded (a window recording sees only its window).
        if ((Settings.RecordShowClicks || Settings.RecordShowKeys) && kind != RecordKind.Window)
        {
            try { recInput = new InputOverlay(ScreenGrab.Intersect(area, mon.Bounds), Settings.RecordShowClicks, Settings.RecordShowKeys); recInput.Show(); }
            catch (Exception ex) { Log.Error("clicks and keys", ex); recInput = null; }
        }
        recBar = new RecordingBar(this, rec, area, mon, Hotkey.Parse(Settings.HotkeyRecord).ToString());
        recBar.StopClicked += StopRecording;
        recBar.DiscardClicked += DiscardRecording;
        recBar.Show();
        tray?.Refresh();

        string? error = await rec.Completion;
        recBar?.Close(); recBar = null;
        recFrame?.Close(); recFrame = null;
        recInput?.Close(); recInput = null;
        recCam?.Close(); recCam = null;
        recIcons?.Dispose(); recIcons = null;
        recorder = null;
        // Made after a recording window's Add recording: it goes to that window (which comes back either way).
        var addTo = recordingTo is { IsClosed: false } waiting ? waiting : null;
        if (recordingTo != null) EndAddRecording();
        tray?.Refresh();
        if (discardRecording)
        {
            discardRecording = false;
            TempRecordings.Remove(rec.FilePath);
            if (!Exiting) addTo?.ComeBack();
            return;
        }
        if (error != null) { tray?.ShowTip("Recording failed", error); addTo?.ComeBack(); return; }
        if (rec.Warning != null) tray?.ShowTip("Recorded without some sound", rec.Warning);
        var s = Settings;
        string sound = (s.RecordSystemAudio, s.RecordMic) switch { (true, true) => "computer sound + microphone", (true, false) => "computer sound", (false, true) => "microphone", _ => "no sound" };
        string info = $"{rec.Width} × {rec.Height}  ·  {s.RecordFps} fps  ·  {rec.Codec}  ·  {sound}";
        var video = new VideoInfo(rec.Width, rec.Height, s.RecordFps, s.RecordSystemAudio || s.RecordMic, TimeSpan.Zero);
        if (addTo != null) { addTo.Append(rec.FilePath, info, video); return; }
        if (s.RecordShowEditor)
        {
            var w = new RecordingWindow(this, rec.FilePath, info, title, video);
            w.Show();
            w.Activate();
        }
        else
        {
            Directory.CreateDirectory(s.VideoFolder);
            string dest = Path.Combine(s.VideoFolder, Output.TakeName(s, "Recording", title, ".mp4"));
            for (int n = 2; File.Exists(dest); n++) dest = Path.Combine(s.VideoFolder, Path.GetFileNameWithoutExtension(dest) + $" ({n}).mp4");
            long limit = s.VideoMaxMB > 0 ? (long)(s.VideoMaxMB * 1048576) : 0;
            if (limit > 0 && new FileInfo(rec.FilePath).Length > limit)
            {
                // Over the size limit in Settings › Recording: re-encode it to fit, keeping the original if that fails.
                try
                {
                    tray?.ShowTip("Making the recording smaller", $"Re-encoding it to fit {SizeText.Bytes(limit)}…");
                    VideoInfo vi;
                    using (var r = new MfReader(rec.FilePath)) vi = new VideoInfo(rec.Width, rec.Height, s.RecordFps, s.RecordSystemAudio || s.RecordMic, r.Duration);
                    var fit = await Mp4Fit.RunAsync(rec.FilePath, dest, TimeSpan.Zero, vi.Duration, vi, limit, null, null, default);
                    TempRecordings.Remove(rec.FilePath);
                    NotifySaved(dest, (fit.Fits ? $"Under {SizeText.Bytes(limit)}: " : $"Couldn't get under {SizeText.Bytes(limit)}: ") + fit.Describe(vi));
                    return;
                }
                catch (Exception ex) { Log.Error("fit recording", ex); }
            }
            File.Move(rec.FilePath, dest, true);
            NotifySaved(dest);
        }
    }

    /// <summary>Stops the recording; during the countdown, or while the recorder is still starting, calls it off.</summary>
    public void StopRecording()
    {
        if (recorder != null) { recorder.Stop(); return; }
        if (!recordStarting) return;
        stopWhileStarting = true;
        countdownStop?.Cancel();
    }

    public void DiscardRecording()
    {
        if (recorder == null) { StopRecording(); return; }
        discardRecording = true;
        recorder.Stop();
    }

    public void TogglePauseRecording()
    {
        recBar?.TogglePause();
        tray?.Refresh();
    }

    public string RecordingTime => recorder == null ? "" : recorder.Elapsed.ToString(@"m\:ss");

    // ------------------------------------------------------------------ draw on screen

    public void ToggleDraw()
    {
        StillZoomWindow.Current?.CloseNow();
        DrawWindow.Toggle(this);
        // The recording bar stays on top of the drawing, so Stop is always in reach.
        if (recBar != null) Dispatcher.BeginInvoke(() => recBar?.Raise(), System.Windows.Threading.DispatcherPriority.Background);
    }

    // ------------------------------------------------------------------ windows and settings

    public void ShowSettings(string? page = null)
    {
        if (Exiting) return;
        if (settingsWindow == null)
        {
            settingsWindow = new SettingsWindow(this);
            settingsWindow.Closed += (_, _) => settingsWindow = null;
        }
        settingsWindow.Show();
        if (settingsWindow.WindowState == WindowState.Minimized) settingsWindow.WindowState = WindowState.Normal;
        if (page != null) settingsWindow.GoTo(page);
        settingsWindow.Activate();
    }

    public void TrayTip()
    {
        if (Settings.TrayTipShown) return;
        Settings.TrayTipShown = true;
        SaveSoon();
        var s = Settings;
        tray?.ShowTip("Ready Zoom and Record is running in the tray",
            $"Click the icon for capture, recording, drawing and zoom.\nRegion capture: {Hotkey.Parse(s.HotkeyRegion)}   Still zoom: {Hotkey.Parse(s.HotkeyStill)}");
    }

    public void SaveSoon() { saveTimer.Stop(); saveTimer.Start(); }

    /// <summary>Any setting changed in the Settings window.</summary>
    /// <summary>Raised by <see cref="Changed"/>, so an open Settings window can show the new values.</summary>
    public event Action? SettingsChanged;

    public void Changed()
    {
        Settings.Normalize();
        SaveSoon();
        tray?.Refresh();
        SettingsChanged?.Invoke();
    }

    public void HotkeysEdited() { Changed(); RegisterHotkeys(); }
    public void StartupEdited() { Changed(); AutoStart.Apply(Settings.StartWithWindows); }
    public void GpuEdited() { Changed(); GpuInfo.ApplyPreference(Settings.Gpu); }

    public void ResetSettings()
    {
        bool tip = Settings.TrayTipShown;
        Settings = new AppSettings { TrayTipShown = tip };
        Settings.Normalize();
        Settings.Save();
        RegisterHotkeys();
        AutoStart.Apply(Settings.StartWithWindows);
        GpuInfo.ApplyPreference(Settings.Gpu);
    }

    public void Restart()
    {
        try
        {
            Settings.Save();
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--restart --settings") { UseShellExecute = false });
            ExitApp();
        }
        catch (Exception ex) { Log.Error("restart", ex); }
    }

    bool askingToClose;

    /// <summary>
    /// Before the app closes: each editor with a picture that would be lost (never saved or changed since, or a drawing not
    /// yet handed back to the capture menu) asks whether to save it. Yes saves it, No lets it go, Cancel keeps the app open.
    /// False when the user kept the app open, or a picture couldn't be saved.
    /// </summary>
    public async Task<bool> ReadyToClose()
    {
        if (askingToClose) return false;
        askingToClose = true;
        try
        {
            // A window waiting for another capture is hidden: it comes back to be asked about.
            var waiting = addingTo;
            if (waiting != null) CancelAddCapture();
            foreach (var ed in Windows.OfType<ImageEditorWindow>().ToList())
                if (ed.HasUnsavedWork() && !await ed.AskBeforeAppCloses()) return false;
            foreach (var m in Windows.OfType<CaptureResultWindow>().ToList())
                if (m.IsVisible && (m.CaptureCount > 1 || m == waiting) && !await m.AskBeforeAppCloses()) return false;
            return true;
        }
        catch (Exception ex) { Log.Error("asking before exit", ex); return false; }
        finally { askingToClose = false; }
    }

    /// <summary>
    /// Exit chosen in the tray, the capture menu or Settings: as <see cref="ExitApp"/>, and an update waiting for a quiet
    /// moment goes in as the app closes.
    /// </summary>
    public void ExitByUser() => Close(byUser: true);

    /// <summary>Exit (--exit from the installer or the command line, or a restart): asks about unsaved pictures first.</summary>
    public void ExitApp() => Close(byUser: false);

    async void Close(bool byUser)
    {
        if (Exiting || askingToClose) return;       // a second request while the question is up waits for its answer
        if (!await ReadyToClose()) return;
        if (byUser) InstallOnExit();
        ExitNow();
    }

    /// <summary>Closes the app. Open editors close without asking, so their pictures must have been asked about already.</summary>
    void ExitNow()
    {
        if (Exiting) return;
        if (recorder != null)
        {
            var r = MessageBox.Show("A recording is in progress. Stop it and exit? (The recording will be lost.)", "Ready Zoom and Record", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
            if (r != MessageBoxResult.OK) return;
            discardRecording = true;
            recorder.Stop();
            recorder.Completion.Wait(3000);
        }
        Exiting = true;
        try
        {
            StillZoomWindow.Current?.CloseNow();
            DrawWindow.Current?.Close();
            TrayMenu.Current?.Close();
            if (LiveZoom.Active is { } a) { a.Stop(false); a.Join(1000); }
            WheelHook.Stop();
            hotkeys?.UnregisterAll();
            saveTimer.Stop();
            Settings.Save();
            tray?.Dispose();
            foreach (Window w in Windows.OfType<Window>().ToList()) { try { w.Close(); } catch { } }
            messages?.Dispose();
        }
        catch (Exception ex) { Log.Error("exit", ex); }
        ClipCursorNone(IntPtr.Zero);
        DesktopIcons.RestoreNow();
        Shutdown();
    }
}
