using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using static ReadyZoom.Native;

namespace ReadyZoom;

/// <summary>
/// Draw on the live screen (videos keep playing underneath), optionally on a whiteboard or blackboard, and capture
/// the screen with the drawing on it.
/// </summary>
internal sealed class DrawWindow : Window
{
    public static DrawWindow? Current { get; private set; }

    readonly App app;
    readonly MonitorInfo mon;
    readonly Annotator ann;
    readonly Grid root = new();
    readonly Border toolbar, osd;
    readonly TextBlock osdText = new() { Foreground = Brushes.White, FontSize = 15 };
    readonly DispatcherTimer osdTimer = new();
    int board;                                    // 0 = see-through, 1 = whiteboard, 2 = blackboard
    IntPtr hwnd;
    bool capturing;
    readonly bool recording;                      // opened while recording: the drawing is recorded, the toolbar isn't
    Window? toolWindow;

    static readonly Brush Clear = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));   // nearly invisible, but still catches the mouse
    static readonly Brush White = new SolidColorBrush(Color.FromRgb(0xFA, 0xFA, 0xF7));
    static readonly Brush Black = new SolidColorBrush(Color.FromRgb(0x1E, 0x23, 0x24));

    public static void Toggle(App app)
    {
        if (Current != null) { Current.Close(); return; }
        var w = new DrawWindow(app, Monitors.FromCursor());
        Current = w;
        w.Show();
        w.Activate();
    }

    DrawWindow(App app, MonitorInfo mon)
    {
        this.app = app;
        this.mon = mon;
        recording = app.IsRecording;
        Title = "Ready Zoom and Record - draw on screen";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Transparent;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = mon.Bounds.Left / mon.Scale; Top = mon.Bounds.Top / mon.Scale;
        Width = mon.Bounds.Width / mon.Scale; Height = mon.Bounds.Height / mon.Scale;

        var s = app.Settings;
        ann = new Annotator(s)
        {
            Message = ShowOsd,
            Pixelate = (r, block) => Grab(r) is { } g ? Annotator.PixelatedCopy(g, new Int32Rect(0, 0, g.PixelWidth, g.PixelHeight), block) : null,
            Crop = Grab,
        };
        root.Background = Clear;
        root.Children.Add(ann.Surface);

        var row = new WrapPanel();
        ann.AddTools(row);
        row.Children.Add(Kit.Separator());
        row.Children.Add(Kit.IconButton(Icons.Board, "Whiteboard / blackboard / see-through (W, K)", NextBoard));
        row.Children.Add(Kit.IconButton(Icons.Camera, "Capture the screen with your drawing (Enter)", () => CaptureScreen(false)));
        row.Children.Add(Kit.IconButton(Icons.Copy, "Copy the screen with your drawing to the clipboard (Ctrl+C)", () => CaptureScreen(true)));
        row.Children.Add(Kit.IconButton(Icons.Close, "Stop drawing (Esc)", Close));
        toolbar = Kit.Bar(ann.WithOptions(row));
        toolbar.Margin = new Thickness(14, 14, 14, 0);
        if (!recording) root.Children.Add(toolbar);

        osd = new Border
        {
            Background = Kit.BarBrush, BorderBrush = Kit.EdgeBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 8, 16, 8), Child = osdText, IsHitTestVisible = false, Opacity = 0,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 56),
        };
        root.Children.Add(osd);
        Content = root;
        osdTimer.Tick += (_, _) => { osdTimer.Stop(); osd.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(350))); };

        SourceInitialized += (_, _) =>
        {
            hwnd = new WindowInteropHelper(this).Handle;
            AddExStyle(hwnd, WS_EX_TOOLWINDOW);
            SetDwmInt(hwnd, DWMWA_TRANSITIONS_FORCEDISABLED, 1);
            var b = mon.Bounds;
            SetWindowPos(hwnd, HWND_TOPMOST, b.Left, b.Top, b.Width, b.Height, SWP_NOACTIVATE);
        };
        ContentRendered += (_, _) =>
        {
            if (recording) ShowToolWindow();
            else ShowOsd("Draw on the screen  ·  W whiteboard, K blackboard  ·  Enter: capture  ·  Esc: stop", 2.6);
        };
        PreviewKeyDown += OnKey;
        PreviewMouseWheel += (_, e) => { if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) { ann.SizeStep(Math.Sign(e.Delta)); e.Handled = true; } };
        PreviewMouseRightButtonDown += (_, e) => { if (!toolbar.IsMouseOver && ann.IsTyping) { ann.CommitText(); e.Handled = true; } };
        Closed += (_, _) =>
        {
            if (Current == this) Current = null;
            ann.SaveTo(s);
            app.SaveSoon();
        };
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (ann.IsTyping || capturing) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        if ((mods & ModifierKeys.Alt) != 0) return;
        e.Handled = true;
        switch (key)
        {
            case Key.Escape: if (!ann.Escape()) Close(); return;
            case Key.Enter: CaptureScreen(false); return;
            case Key.C when mods == ModifierKeys.Control: CaptureScreen(true); return;
            case Key.W when mods == ModifierKeys.None: SetBoard(board == 1 ? 0 : 1); return;
            case Key.K when mods == ModifierKeys.None: SetBoard(board == 2 ? 0 : 2); return;
            case Key.Tab: toolbar.Visibility = toolbar.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible; return;
        }
        e.Handled = ann.HandleKey(key, mods);
    }

    void NextBoard() => SetBoard((board + 1) % 3);

    void SetBoard(int b)
    {
        board = b;
        root.Background = b switch { 1 => White, 2 => Black, _ => Clear };
        ShowOsd(b switch { 1 => "Whiteboard", 2 => "Blackboard", _ => "See-through" }, 0.9);
    }

    /// <summary>Captures the screen with the drawing on it (the toolbar left out): to the capture menu, or to the clipboard.</summary>
    async void CaptureScreen(bool copy)
    {
        if (capturing) return;
        capturing = true;
        ann.CommitText();
        try
        {
            toolbar.Visibility = Visibility.Hidden;
            osd.BeginAnimation(OpacityProperty, null);
            osd.Opacity = 0;
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
            await System.Threading.Tasks.Task.Delay(80);
            Capture cap;
            using (DesktopIcons.Hide(app.Settings.HideDesktopIcons))
            {
                try { DwmFlush(); } catch { }
                cap = Capture.Screen(mon.Bounds, !copy && app.Settings.CaptureCursor);
            }
            toolbar.Visibility = Visibility.Visible;
            if (copy && app.Settings.CaptureSound) Shutter.Play();
            if (copy) ShowOsd(Output.CopyImage(cap.Bitmap) ? "Copied to the clipboard" : "The clipboard is busy; try again", 1.4);
            else app.HandleCapture(cap.Bitmap, "Drawing", null);
        }
        catch (Exception ex) { Log.Error("draw capture", ex); toolbar.Visibility = Visibility.Visible; }
        finally { capturing = false; }
    }

    /// <summary>The live screen under a rectangle (this window left out), for pixelate and copy a part.</summary>
    System.Windows.Media.Imaging.BitmapSource? Grab(Rect r)
    {
        if (board != 0)
        {
            ShowOsd("Pixelate and copy a part work on the screen, not on the whiteboard or blackboard", 2.4);
            return null;
        }
        double k = mon.Scale;
        var px = new RECT(mon.Bounds.Left + (int)Math.Floor(r.X * k), mon.Bounds.Top + (int)Math.Floor(r.Y * k),
            mon.Bounds.Left + (int)Math.Ceiling(r.Right * k), mon.Bounds.Top + (int)Math.Ceiling(r.Bottom * k));
        if (px.Width <= 0 || px.Height <= 0 || hwnd == IntPtr.Zero) return null;
        try
        {
            SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE);
            try { DwmFlush(); } catch { }
            return Capture.Screen(px).Bitmap;
        }
        catch (Exception ex) { Log.Error("draw grab", ex); return null; }
        finally { SetWindowDisplayAffinity(hwnd, WDA_NONE); }
    }

    /// <summary>
    /// While recording, the toolbar goes in a small window of its own at the bottom left, left out of the video
    /// (like the recording bar): the video shows what you draw, not the tools.
    /// </summary>
    void ShowToolWindow()
    {
        toolbar.Margin = new Thickness(0);
        toolWindow = new Window { SizeToContent = SizeToContent.WidthAndHeight, Content = toolbar, Owner = this, Title = "Ready Zoom and Record - drawing tools" };
        Floating.Prepare(toolWindow, false);
        toolWindow.ContentRendered += (_, _) =>
        {
            GetWindowRect(new WindowInteropHelper(toolWindow).Handle, out var r);
            Floating.Place(toolWindow, mon.Work.Left + 14, mon.Work.Bottom - r.Height - 14);
        };
        toolWindow.Show();
    }

    void ShowOsd(string text, double seconds)
    {
        osdText.Text = text;
        osd.BeginAnimation(OpacityProperty, null);
        osd.Opacity = 1;
        osdTimer.Stop();
        osdTimer.Interval = TimeSpan.FromSeconds(seconds);
        osdTimer.Start();
    }
}
