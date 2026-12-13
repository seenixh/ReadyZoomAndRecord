using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static ReadyZoom.Native;

namespace ReadyZoom;

/// <summary>
/// Mode 1: a frozen picture of the monitor under the mouse, zoomed from 1.5× up to pixel level (16×).
/// Moving the mouse pans (the point under the pointer stays put), the wheel zooms, and left-drag draws.
/// </summary>
internal sealed class StillZoomWindow : Window
{
    public static StillZoomWindow? Current { get; private set; }
    static bool lockTipShown;

    readonly App app;
    AppSettings S => app.Settings;
    readonly MonitorInfo mon;
    readonly Capture cap;
    readonly double startZoom;

    readonly Grid root = new() { Background = Brushes.Black };
    readonly Grid viewport = new() { ClipToBounds = true };
    readonly Grid content = new();
    readonly Image image = new() { Stretch = Stretch.Fill };
    readonly Annotator ann;
    readonly PixelGrid grid = new() { IsHitTestVisible = false };
    readonly MatrixTransform xf = new();

    readonly Border toolbar, osd, help, info;
    readonly TextBlock zoomText = new(), osdText = new(), infoText = new();
    readonly Border infoSwatch = new() { Width = 14, Height = 14, CornerRadius = new CornerRadius(3), BorderBrush = Brushes.White, BorderThickness = new Thickness(1) };
    Border lockButton = null!;
    DispatcherTimer? osdTimer;

    double zoom = 1, zoomTarget;
    Vector offset;                       // top-left of the view, in picture units (DIPs of the unzoomed screen)
    bool panLocked, easeOffset, closing, closed, activatedOnce, dialogOpen, contentRendered, uncloaked, sharp;
    Point anchorImg, anchorScreen;       // while panning is locked: this picture point stays under this screen point
    TimeSpan lastFrame;
    int framesAfterRender;
    IntPtr hwnd, prevForeground;
    string lastZoomText = "", lastInfo = "";

    /// <param name="instant">Start already zoomed in (when freezing what live zoom was showing).</param>
    public static void Open(App app, double? zoomOverride = null, bool instant = false)
    {
        if (Current != null) return;
        IntPtr prev = GetForegroundWindow();
        var mon = Monitors.FromCursor();
        try { DwmFlush(); } catch { }                      // let any menu or overlay that just closed leave the screen
        var cap = Capture.Screen(mon.Bounds);
        double z = Math.Clamp(zoomOverride ?? app.Settings.StillStartZoom, AppSettings.MinZoom, app.Settings.StillMaxZoom);
        var w = new StillZoomWindow(app, mon, cap, z, instant) { prevForeground = prev };
        Current = w;
        w.Show();
        w.Activate();
        SetForegroundWindow(w.hwnd);
    }

    StillZoomWindow(App app, MonitorInfo mon, Capture cap, double startZoom, bool instant)
    {
        this.app = app; this.mon = mon; this.cap = cap; this.startZoom = startZoom;
        zoomTarget = startZoom;
        zoom = S.StillAnimate && !instant ? 1.0 : startZoom;

        Title = "Ready Zoom and Record - still zoom";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Background = Brushes.Black;
        Left = mon.Bounds.Left / mon.Scale; Top = mon.Bounds.Top / mon.Scale;
        Width = mon.Bounds.Width / mon.Scale; Height = mon.Bounds.Height / mon.Scale;
        UseLayoutRounding = true;
        Cursor = Cursors.Cross;
        if (app.WindowIcon != null) Icon = app.WindowIcon;

        ann = new Annotator(S)
        {
            Zoom = () => zoom,
            Message = ShowOsd,
            DrawingStarted = () => { if (!panLocked) LockPan(true); },
            Pixelate = (r, block) => Annotator.PixelatedCopy(cap.Bitmap, Annotator.PixelRect(r, PxPerDip), block),
            Crop = r => Annotator.Cut(cap.Bitmap, Annotator.PixelRect(r, PxPerDip)),
            Backdrop = () => cap.Bitmap,
        };

        image.Source = cap.Bitmap;
        UpdateScaling();
        content.Children.Add(image);
        content.Children.Add(ann.Surface);
        content.RenderTransform = xf;
        viewport.Children.Add(content);
        root.Children.Add(viewport);
        root.Children.Add(grid);

        toolbar = BuildToolbar();
        toolbar.Visibility = S.StillToolbar ? Visibility.Visible : Visibility.Collapsed;
        root.Children.Add(toolbar);

        osdText.Foreground = Brushes.White; osdText.FontSize = 15; osdText.TextAlignment = TextAlignment.Center;
        osd = new Border
        {
            Background = Kit.BarBrush, BorderBrush = Kit.EdgeBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 8, 16, 8), Child = osdText, IsHitTestVisible = false, Opacity = 0,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 56),
        };
        root.Children.Add(osd);

        infoText.Foreground = Brushes.White; infoText.FontFamily = new FontFamily("Consolas"); infoText.FontSize = 14;
        infoText.VerticalAlignment = VerticalAlignment.Center; infoText.Margin = new Thickness(8, 0, 0, 0);
        var infoRow = new StackPanel { Orientation = Orientation.Horizontal };
        infoRow.Children.Add(infoSwatch); infoRow.Children.Add(infoText);
        info = new Border
        {
            Background = Kit.BarBrush, BorderBrush = Kit.EdgeBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 6, 10, 6), Child = infoRow, IsHitTestVisible = false, Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(16),
        };
        root.Children.Add(info);

        help = BuildHelp();
        root.Children.Add(help);
        Content = root;

        SourceInitialized += OnSourceInitialized;
        ContentRendered += (_, _) => contentRendered = true;
        Activated += (_, _) => { activatedOnce = true; Confine(); };
        Deactivated += (_, _) => { Unconfine(); if (activatedOnce && !closing && !dialogOpen && !ann.MenuOpen) CloseNow(); };
        PreviewKeyDown += OnKeyDown;
        PreviewMouseWheel += OnWheel;
        PreviewMouseRightButtonDown += OnRightDown;
        Closed += OnClosed;
        CompositionTarget.Rendering += OnRendering;
    }

    // ------------------------------------------------------------------ window plumbing

    void OnSourceInitialized(object? sender, EventArgs e)
    {
        hwnd = new WindowInteropHelper(this).Handle;
        AddExStyle(hwnd, WS_EX_TOOLWINDOW);
        SetDwmInt(hwnd, DWMWA_TRANSITIONS_FORCEDISABLED, 1);
        SetDwmInt(hwnd, DWMWA_CLOAK, 1);       // stay out of sight until the first frame is drawn (no flash)
        var src = HwndSource.FromHwnd(hwnd);
        src.AddHook(Hook);
        if (S.Renderer == Renderer.Cpu && src.CompositionTarget != null) src.CompositionTarget.RenderMode = RenderMode.SoftwareOnly;
        PlaceOnMonitor();
    }

    void PlaceOnMonitor()
    {
        var b = mon.Bounds;
        SetWindowPos(hwnd, HWND_TOPMOST, b.Left, b.Top, b.Width, b.Height, SWP_NOACTIVATE);
    }

    IntPtr Hook(IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled)
    {
        // Moving onto a monitor with another scale makes WPF resize the window; put it back over the whole monitor.
        if (msg == WM_DPICHANGED) Dispatcher.BeginInvoke(PlaceOnMonitor, DispatcherPriority.Send);
        return IntPtr.Zero;
    }

    void Confine()
    {
        if (!S.StillConfineCursor || closing) return;
        var r = mon.Bounds;
        ClipCursor(ref r);
    }

    static void Unconfine() => ClipCursorNone(IntPtr.Zero);

    // ------------------------------------------------------------------ frame loop: zoom and pan

    double PxPerDip => root.ActualWidth > 0 ? cap.Width / root.ActualWidth : mon.Scale;

    Point CursorPos()
    {
        var p = Monitors.Cursor();
        double k = PxPerDip, W = root.ActualWidth, H = root.ActualHeight;
        return new Point(Math.Clamp((p.X - mon.Bounds.Left) / k, 0, W), Math.Clamp((p.Y - mon.Bounds.Top) / k, 0, H));
    }

    /// <summary>From 4× on, pixels are shown as crisp blocks (smoothing them only blurs at that size).</summary>
    void UpdateScaling()
    {
        bool want = !S.StillSmooth || zoomTarget >= 4;
        if (want == sharp && image.ReadLocalValue(RenderOptions.BitmapScalingModeProperty) != DependencyProperty.UnsetValue) return;
        sharp = want;
        RenderOptions.SetBitmapScalingMode(image, want ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.Linear);
    }

    void OnRendering(object? sender, EventArgs e)
    {
        if (closed) return;
        var t = ((RenderingEventArgs)e).RenderingTime;
        if (t == lastFrame) return;
        double dt = lastFrame == default ? 1 / 60.0 : Math.Clamp((t - lastFrame).TotalSeconds, 0, 0.1);
        lastFrame = t;

        if (!uncloaked)
        {
            if (contentRendered && ++framesAfterRender >= 2) { SetDwmInt(hwnd, DWMWA_CLOAK, 0); uncloaked = true; ShowStartTip(); }
            else return;
        }

        double W = root.ActualWidth, H = root.ActualHeight;
        if (W <= 0 || H <= 0) return;
        var c = CursorPos();

        if (S.StillAnimate)
        {
            // Glide in log space, so 8× → 16× feels as quick as 2× → 4×.
            double lz = Math.Log(zoom), lt = Math.Log(zoomTarget);
            lz += (lt - lz) * (1 - Math.Exp(-dt / 0.075));
            zoom = Math.Exp(lz);
            if (Math.Abs(zoomTarget - zoom) < 0.002 * zoomTarget) zoom = zoomTarget;
        }
        else zoom = zoomTarget;

        // Unlocked: the picture point under the pointer is the same as on the real screen, so the pointer edges reach the
        // picture edges. Locked: whatever was under the pointer when locking (or zooming) stays there.
        Vector want = panLocked
            ? new Vector(anchorImg.X - anchorScreen.X / zoom, anchorImg.Y - anchorScreen.Y / zoom)
            : new Vector(c.X * (1 - 1 / zoom), c.Y * (1 - 1 / zoom));
        want = ClampOffset(want, W, H);
        if (easeOffset && S.StillAnimate)
        {
            offset += (want - offset) * (1 - Math.Exp(-dt / 0.09));
            if ((want - offset).Length < 0.3) { offset = want; easeOffset = false; }
        }
        else { offset = want; easeOffset = false; }
        offset = ClampOffset(offset, W, H);

        xf.Matrix = new Matrix(zoom, 0, 0, zoom, -offset.X * zoom, -offset.Y * zoom);
        ann.ZoomChanged();
        if (S.StillPixelGrid) grid.Update(offset, zoom, PxPerDip);

        string zt = $"{zoomTarget:0.0#}×";
        if (zt != lastZoomText) { zoomText.Text = zt; lastZoomText = zt; }
        if (info.Visibility == Visibility.Visible) UpdateInfo(c);

        if (closing && Math.Abs(zoom - 1) < 0.004) { closed = true; Close(); }
    }

    Vector ClampOffset(Vector v, double W, double H) =>
        new(Math.Clamp(v.X, 0, Math.Max(0, W - W / zoom)), Math.Clamp(v.Y, 0, Math.Max(0, H - H / zoom)));

    (int x, int y) PixelUnder(Point c)
    {
        double k = PxPerDip;
        return ((int)Math.Floor((offset.X + c.X / zoom) * k), (int)Math.Floor((offset.Y + c.Y / zoom) * k));
    }

    void UpdateInfo(Point c)
    {
        var (x, y) = PixelUnder(c);
        uint rgb = cap.PixelAt(x, y);
        string s = $"{x + mon.Bounds.Left}, {y + mon.Bounds.Top}   #{rgb:X6}";
        if (s == lastInfo) return;
        lastInfo = s;
        infoText.Text = s;
        infoSwatch.Background = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
    }

    public void ZoomBy(double notches)
    {
        if (closing) return;
        // Steps grow with the zoom, so reaching pixel level takes a handful of notches, not dozens.
        double step = S.StillZoomStep * Math.Max(1, zoomTarget / 2);
        SetZoom(Math.Round((zoomTarget + notches * step) * 100) / 100);
    }

    void SetZoom(double z)
    {
        z = Math.Clamp(z, AppSettings.MinZoom, S.StillMaxZoom);
        if (panLocked)
        {
            var c = CursorPos();
            anchorImg = new Point(offset.X + c.X / zoom, offset.Y + c.Y / zoom);
            anchorScreen = c;
        }
        zoomTarget = z;
        UpdateScaling();
        if (toolbar.Visibility != Visibility.Visible) ShowOsd(z >= S.StillMaxZoom && S.StillMaxZoom >= AppSettings.StillCeiling ? "16× (pixel level)" : $"{z:0.0#}×", 0.9);
    }

    void LockPan(bool fromDrawing)
    {
        if (panLocked) return;
        var c = CursorPos();
        anchorImg = new Point(offset.X + c.X / zoom, offset.Y + c.Y / zoom);
        anchorScreen = c;
        panLocked = true;
        Kit.SetSelected(lockButton, true);
        if (!fromDrawing) ShowOsd("Panning locked: Space or right-click to look around again", 1.8);
        else if (!lockTipShown) { lockTipShown = true; ShowOsd("Panning pauses while you draw: Space or right-click to look around", 2.6); }
    }

    void UnlockPan()
    {
        if (!panLocked) return;
        panLocked = false;
        easeOffset = true;
        Kit.SetSelected(lockButton, false);
    }

    // ------------------------------------------------------------------ closing

    public void BeginClose()
    {
        if (closing) return;
        ann.CommitText();
        closing = true;
        Unconfine();
        toolbar.Visibility = help.Visibility = info.Visibility = grid.Visibility = Visibility.Collapsed;
        osd.Opacity = 0;
        ann.Surface.IsHitTestVisible = false;
        if (!S.StillAnimate || !uncloaked) { CloseNow(); return; }
        zoomTarget = 1.0;      // glide back to the real screen, then close (see OnRendering)
    }

    public void CloseNow()
    {
        closing = true;
        if (closed) return;
        closed = true;
        Close();
    }

    void OnClosed(object? sender, EventArgs e)
    {
        closed = true;
        CompositionTarget.Rendering -= OnRendering;
        Unconfine();
        if (Current == this) Current = null;
        ann.SaveTo(S);
        app.SaveSoon();
        if (prevForeground != IntPtr.Zero && IsWindow(prevForeground)) SetForegroundWindow(prevForeground);
    }

    // ------------------------------------------------------------------ input

    void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (ann.IsTyping) return;                         // the text box gets every key while typing
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        bool ctrl = (mods & ModifierKeys.Control) != 0, shift = (mods & ModifierKeys.Shift) != 0;
        if ((mods & ModifierKeys.Alt) != 0) return;      // leave Alt combinations (and the app's own hotkeys) alone
        e.Handled = true;
        switch (key)
        {
            case Key.Escape:
                if (help.Visibility == Visibility.Visible) help.Visibility = Visibility.Collapsed;
                else if (!ann.Escape()) BeginClose();
                return;
            case Key.F1: ToggleHelp(); return;
            case Key.OemQuestion when shift: ToggleHelp(); return;
            case Key.Space: if (panLocked) UnlockPan(); else LockPan(false); return;
            case Key.Tab:
                toolbar.Visibility = toolbar.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
                return;
            case Key.Up: case Key.Add: case Key.OemPlus: ZoomBy(1); return;
            case Key.Down: case Key.Subtract: case Key.OemMinus: ZoomBy(-1); return;
            case Key.D0: case Key.NumPad0: SetZoom(startZoom); return;
            case Key.D9: case Key.NumPad9: SetZoom(S.StillMaxZoom); return;
            case Key.C when ctrl: CopyView(); return;
            case Key.C: CopyColor(); return;
            case Key.S when ctrl: if (shift) SaveAs(); else QuickSave(); return;
            case Key.I:
                info.Visibility = info.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
                lastInfo = "";
                return;
        }
        e.Handled = ann.HandleKey(key, mods);
    }

    void OnWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        double notches = e.Delta / 120.0;
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) ann.SizeStep(Math.Sign(notches));
        else ZoomBy(notches);
    }

    void OnRightDown(object sender, MouseButtonEventArgs e)
    {
        if (toolbar.IsMouseOver) return;      // toolbar buttons handle their own right-click
        e.Handled = true;
        if (ann.IsTyping) { ann.CommitText(); return; }
        if (panLocked) UnlockPan(); else BeginClose();
    }

    // ------------------------------------------------------------------ copy and save

    BitmapSource RenderView()
    {
        ann.CommitText();
        double W = root.ActualWidth, H = root.ActualHeight;
        var rtb = new RenderTargetBitmap(cap.Width, cap.Height, 96.0 * cap.Width / W, 96.0 * cap.Height / H, PixelFormats.Pbgra32);
        rtb.Render(viewport);
        rtb.Freeze();
        return rtb;
    }

    void CopyView()
    {
        try
        {
            System.Windows.Clipboard.SetImage(RenderView());
            ShowOsd("Copied the zoomed view", 1.2);
        }
        catch (Exception ex) { Log.Error("copy view", ex); ShowOsd("Could not reach the clipboard, try again", 1.6); }
    }

    void CopyColor()
    {
        var (x, y) = PixelUnder(CursorPos());
        string hex = $"#{cap.PixelAt(x, y):X6}";
        try { System.Windows.Clipboard.SetText(hex); ShowOsd($"Copied {hex}", 1.2); }
        catch (Exception ex) { Log.Error("copy color", ex); }
    }

    async void QuickSave()
    {
        try
        {
            if (Output.Limit(S) > 0) ShowOsd($"Saving under {SizeText.Kb(S.CaptureMaxKB)}…", 3);
            var saved = await Output.SaveAsync(RenderView(), S, "Zoom", null, mayAsk: false);
            ShowOsd($"Saved {System.IO.Path.GetFileName(saved.Path)}" + (saved.Note != null ? "  ·  " + saved.Note : ""), 2.2);
        }
        catch (Exception ex) { Log.Error("quick save", ex); ShowOsd("Could not save: " + ex.Message, 2.5); }
    }

    async void SaveAs()
    {
        var bmp = RenderView();
        dialogOpen = true;
        Unconfine();
        try
        {
            var saved = await Output.SaveAsAsync(bmp, S, "Zoom", null, this, mayAsk: false);
            if (saved != null) ShowOsd($"Saved {System.IO.Path.GetFileName(saved.Path)}" + (saved.Note != null ? "  ·  " + saved.Note : ""), 2.2);
        }
        catch (Exception ex) { Log.Error("save as", ex); ShowOsd("Could not save: " + ex.Message, 2.5); }
        finally
        {
            dialogOpen = false;
            Activate();
            Confine();
        }
    }

    // ------------------------------------------------------------------ on-screen messages and help

    void ShowStartTip()
    {
        if (S.StillTips) ShowOsd("Scroll to zoom  ·  drag to draw  ·  F1 for all keys  ·  Esc to exit", 2.8);
    }

    void ShowOsd(string text, double seconds)
    {
        if (closing) return;
        osdText.Text = text;
        osd.BeginAnimation(OpacityProperty, null);
        osd.Opacity = 1;
        osdTimer ??= new DispatcherTimer();
        osdTimer.Stop();
        osdTimer.Interval = TimeSpan.FromSeconds(seconds);
        osdTimer.Tick -= FadeOsd;
        osdTimer.Tick += FadeOsd;
        osdTimer.Start();
    }

    void FadeOsd(object? sender, EventArgs e)
    {
        osdTimer?.Stop();
        osd.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(350)));
    }

    void ToggleHelp() =>
        help.Visibility = help.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

    Border BuildHelp()
    {
        (string keys, string what)[] rows =
        {
            ("Mouse wheel  ·  + −  ·  ↑ ↓", "Zoom in and out (up to 16×, where every pixel is a block)"),
            ("0  ·  9", "Starting zoom  ·  maximum zoom"),
            ("Move the mouse", "Look around"),
            ("Left drag", "Draw with the current tool"),
            ("Space", "Lock or unlock panning (drawing locks it)"),
            ("Right-click", "Unlock panning, or exit"),
            ("V", "Select and move: drag any drawing, double-click a text to change it"),
            ("P  H  L  A  R  O", "Pen, highlighter, line, arrow, rectangle, ellipse"),
            ("T  ·  X  ·  M  ·  E", "Text  ·  pixelate  ·  copy a part  ·  eraser"),
            ("Enter  ·  Esc", "New line in a text  ·  finish the text"),
            ("1 – 8", "Red, orange, yellow, green, blue, purple, white, black"),
            ("[  ]  ·  Ctrl+wheel", "Thinner or thicker"),
            ("Shift while drawing", "Straight angles, squares and circles"),
            ("Ctrl+Z  ·  Ctrl+Y", "Undo  ·  redo"),
            ("Delete", "Delete the selected drawing, or all drawings"),
            ("Ctrl+C", "Copy the zoomed view"),
            ("Ctrl+S  ·  Ctrl+Shift+S", "Save the view to your folder  ·  choose where"),
            ("C  ·  I", "Copy the color under the mouse  ·  show pixel position and color"),
            ("Tab", "Show or hide the toolbar"),
            ("Esc", "Exit still zoom"),
        };
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var title = new TextBlock { Text = "Still zoom keys", FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 12) };
        g.RowDefinitions.Add(new RowDefinition());
        Grid.SetColumnSpan(title, 2);
        g.Children.Add(title);
        for (int i = 0; i < rows.Length; i++)
        {
            g.RowDefinitions.Add(new RowDefinition());
            var k = new TextBlock { Text = rows[i].keys, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 14, Margin = new Thickness(0, 4, 24, 4) };
            var w = new TextBlock { Text = rows[i].what, Foreground = Kit.DimText, FontSize = 14, Margin = new Thickness(0, 4, 0, 4) };
            Grid.SetRow(k, i + 1); Grid.SetRow(w, i + 1); Grid.SetColumn(w, 1);
            g.Children.Add(k); g.Children.Add(w);
        }
        var hint = new TextBlock { Text = "F1 or Esc closes this", Foreground = Kit.DimText, FontSize = 12, Margin = new Thickness(0, 12, 0, 0) };
        g.RowDefinitions.Add(new RowDefinition());
        Grid.SetRow(hint, rows.Length + 1); Grid.SetColumnSpan(hint, 2);
        g.Children.Add(hint);
        return new Border
        {
            Background = Kit.BarBrush, BorderBrush = Kit.EdgeBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14),
            Padding = new Thickness(28, 22, 28, 22), Child = g, Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
    }

    // ------------------------------------------------------------------ toolbar

    Border BuildToolbar()
    {
        var row = new WrapPanel();
        ann.AddTools(row);
        row.Children.Add(Kit.Separator());
        lockButton = Kit.IconButton(Icons.Lock, "Lock panning (Space)", () => { if (panLocked) UnlockPan(); else LockPan(false); });
        row.Children.Add(lockButton);
        row.Children.Add(Kit.IconButton(Icons.Copy, "Copy the zoomed view (Ctrl+C)", CopyView));
        row.Children.Add(Kit.IconButton(Icons.Save, "Save the zoomed view (Ctrl+S, or Ctrl+Shift+S to choose where)", QuickSave));
        row.Children.Add(Kit.Separator());
        row.Children.Add(Kit.IconButton(Icons.Minus, "Zoom out (wheel down, −)", () => ZoomBy(-1)));
        zoomText.Foreground = Brushes.White; zoomText.FontSize = 14; zoomText.FontWeight = FontWeights.SemiBold;
        zoomText.MinWidth = 54; zoomText.TextAlignment = TextAlignment.Center; zoomText.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(zoomText);
        row.Children.Add(Kit.IconButton(Icons.Plus, "Zoom in (wheel up, +)", () => ZoomBy(1)));
        row.Children.Add(Kit.Separator());
        row.Children.Add(Kit.TextButton("?", "All keys (F1)", ToggleHelp));
        row.Children.Add(Kit.IconButton(Icons.Close, "Exit still zoom (Esc)", BeginClose));
        var bar = Kit.Bar(ann.WithOptions(row));
        bar.Margin = new Thickness(14, 14, 14, 0);
        return bar;
    }
}

/// <summary>Lines between pixels once they are big enough to see (8× and up), fading in by 12×.</summary>
internal sealed class PixelGrid : FrameworkElement
{
    Vector offset;
    double zoom, pxPerDip;
    static readonly Pen Light = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(0x55, 0x80, 0x80, 0x80)), 1));

    static Pen Frozen(Pen p) { p.Freeze(); return p; }

    public void Update(Vector o, double z, double k)
    {
        bool was = Show(zoom), now = Show(z);
        if (!was && !now) { zoom = z; return; }
        if (o == offset && z == zoom && k == pxPerDip) return;
        offset = o; zoom = z; pxPerDip = k;
        InvalidateVisual();
    }

    static bool Show(double z) => z >= 8;

    protected override void OnRender(DrawingContext dc)
    {
        if (!Show(zoom) || pxPerDip <= 0) return;
        double W = ActualWidth, H = ActualHeight, k = pxPerDip;
        dc.PushOpacity(Math.Clamp((zoom - 8) / 4, 0, 1));
        var pen = new Pen(Light.Brush, 1 / k);
        // Image pixel i starts at picture DIP i / k, which lands on screen at (i / k - offset) * zoom.
        int x0 = (int)Math.Floor(offset.X * k), x1 = (int)Math.Ceiling((offset.X + W / zoom) * k);
        int y0 = (int)Math.Floor(offset.Y * k), y1 = (int)Math.Ceiling((offset.Y + H / zoom) * k);
        for (int i = x0; i <= x1; i++)
        {
            double x = (i / k - offset.X) * zoom;
            x = (Math.Round(x * k) + 0.5) / k;          // on a device pixel, so lines stay crisp
            dc.DrawLine(pen, new Point(x, 0), new Point(x, H));
        }
        for (int j = y0; j <= y1; j++)
        {
            double y = (j / k - offset.Y) * zoom;
            y = (Math.Round(y * k) + 0.5) / k;
            dc.DrawLine(pen, new Point(0, y), new Point(W, y));
        }
        dc.Pop();
    }
}
