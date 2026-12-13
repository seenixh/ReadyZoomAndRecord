using System;
using System.IO;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace ReadyZoom;

/// <summary>The notification-area icon. Left-click opens the capture/record/draw/zoom menu; right-click a short menu.</summary>
internal sealed class TrayIcon : IDisposable
{
    readonly App app;
    readonly Forms.NotifyIcon icon;
    readonly Forms.ContextMenuStrip menu;
    readonly Forms.ToolStripMenuItem region, screen, window, still, live, lens, stopLive, stopRec, draw, pause;
    Action? tipClick;

    public TrayIcon(App app)
    {
        this.app = app;
        menu = new Forms.ContextMenuStrip { ShowImageMargin = false, Font = Drawing.SystemFonts.MenuFont };
        var open = Item("Capture, record, draw and zoom…", (_, _) => app.ShowCaptureMenu());
        open.Font = new Drawing.Font(menu.Font ?? Forms.Control.DefaultFont, Drawing.FontStyle.Bold);
        region = Item("Capture a region", (_, _) => app.CaptureRegion());
        screen = Item("Capture the screen", (_, _) => app.CaptureFullScreen());
        window = Item("Capture a window", (_, _) => app.CaptureWindow());
        stopRec = Item("Stop recording", (_, _) => app.StopRecording());
        draw = Item("Draw on screen", (_, _) => app.ToggleDraw());
        still = Item("Still zoom", (_, _) => app.ToggleStill());
        live = Item("Live zoom (full screen)", (_, _) => app.ToggleLive(LiveView.FullScreen));
        lens = Item("Live zoom (lens)", (_, _) => app.ToggleLive(LiveView.Lens));
        stopLive = Item("Stop live zoom", (_, _) => app.StopLive());
        pause = Item("Pause keyboard shortcuts", (_, _) => app.SetHotkeysPaused(!app.HotkeysPaused));
        menu.Items.AddRange(new Forms.ToolStripItem[]
        {
            open, new Forms.ToolStripSeparator(), region, screen, window, stopRec, draw, new Forms.ToolStripSeparator(),
            still, live, lens, stopLive, new Forms.ToolStripSeparator(), pause, Item("Settings…", (_, _) => app.ShowSettings()),
            new Forms.ToolStripSeparator(), Item("Exit Ready Zoom and Record", (_, _) => app.ExitByUser()),
        });
        menu.Opening += (_, _) => Refresh();

        icon = new Forms.NotifyIcon { Icon = LoadIcon(), Visible = true, ContextMenuStrip = menu };
        icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) app.ShowCaptureMenu(); };
        icon.BalloonTipClicked += (_, _) => { var a = tipClick; tipClick = null; a?.Invoke(); };
        icon.BalloonTipClosed += (_, _) => tipClick = null;
        Refresh();
    }

    static Forms.ToolStripMenuItem Item(string text, EventHandler click)
    {
        var i = new Forms.ToolStripMenuItem(text);
        i.Click += click;
        return i;
    }

    static Drawing.Icon LoadIcon()
    {
        try
        {
            using Stream? s = typeof(TrayIcon).Assembly.GetManifestResourceStream("ReadyZoom.app.ico");
            if (s != null) return new Drawing.Icon(s, Forms.SystemInformation.SmallIconSize);
        }
        catch (Exception ex) { Log.Error("tray icon", ex); }
        return Drawing.SystemIcons.Application;
    }

    public void Refresh()
    {
        var s = app.Settings;
        region.ShortcutKeyDisplayString = Shortcut(s.HotkeyRegion);
        screen.ShortcutKeyDisplayString = Shortcut(s.HotkeyFullScreen);
        window.ShortcutKeyDisplayString = Shortcut(s.HotkeyWindow);
        draw.ShortcutKeyDisplayString = Shortcut(s.HotkeyDraw);
        still.ShortcutKeyDisplayString = Shortcut(s.HotkeyStill);
        live.ShortcutKeyDisplayString = Shortcut(s.HotkeyLive);
        lens.ShortcutKeyDisplayString = Shortcut(s.HotkeyLens);
        stopRec.ShortcutKeyDisplayString = Shortcut(s.HotkeyRecord);
        stopLive.Visible = LiveZoom.Active is { Stopping: false };
        stopRec.Visible = app.IsRecording;
        pause.Checked = app.HotkeysPaused;
        string tip = app.IsRecording ? "Ready Zoom and Record: recording. Click to stop or pause."
            : app.HotkeysPaused ? "Ready Zoom and Record (shortcuts paused)"
            : $"Ready Zoom and Record: click for capture, recording, drawing and zoom\nRegion capture: {Shortcut(s.HotkeyRegion)}  ·  Still zoom: {Shortcut(s.HotkeyStill)}";
        icon.Text = tip.Length > 127 ? tip[..127] : tip;
    }

    static string Shortcut(string s) { var h = Hotkey.Parse(s); return h.IsEmpty ? "" : h.ToString(); }

    public void ShowTip(string title, string text, Action? onClick = null)
    {
        tipClick = onClick;
        icon.ShowBalloonTip(4000, title, text, Forms.ToolTipIcon.Info);
    }

    public void Dispose()
    {
        icon.Visible = false;
        icon.Dispose();
        menu.Dispose();
    }
}
