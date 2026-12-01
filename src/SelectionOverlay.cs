using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using static ReadyZoom.Native;

namespace ReadyZoom;

internal enum PickMode { Region, Window, ScrollTarget, RecordRegion, RecordWindow }

internal sealed class PickResult
{
    public RECT Rect;                  // screen pixels
    public IntPtr Window;              // the window (or scrollable pane) picked; zero for a dragged area
    public string? Title;
    public required MonitorInfo Monitor;
}

/// <summary>
/// Freezes the screen and lets the user drag an area or click a window, on every monitor at once.
/// </summary>
internal static class SelectionOverlay
{
    public static Task<PickResult?> PickAsync(App app, PickMode mode, Capture frozen, RECT frozenRect)
    {
        var tcs = new TaskCompletionSource<PickResult?>();
        var windows = ScreenGrab.Windows(false);
        var overlays = new List<OverlayWindow>();
        void Finish(PickResult? r)
        {
            if (tcs.Task.IsCompleted) return;
            foreach (var o in overlays) o.CloseQuietly();
            tcs.TrySetResult(r);
        }
        var monitors = System.Windows.Forms.Screen.AllScreens
            .Select(s => Monitors.FromPoint(new POINT(s.Bounds.Left + s.Bounds.Width / 2, s.Bounds.Top + s.Bounds.Height / 2)))
            .GroupBy(m => m.Handle).Select(g => g.First()).ToList();
        foreach (var m in monitors) overlays.Add(new OverlayWindow(app, mode, m, frozen, frozenRect, windows, Finish));
        foreach (var o in overlays) o.Show();
        var under = Monitors.FromCursor();
        var first = overlays.FirstOrDefault(o => o.Monitor.Handle == under.Handle) ?? overlays.FirstOrDefault();
        first?.Activate();
        if (first != null) SetForegroundWindow(first.Hwnd);
        return tcs.Task;
    }
}

internal sealed class OverlayWindow : Window
{
    public MonitorInfo Monitor { get; }
    public IntPtr Hwnd { get; private set; }
    readonly App app;
    readonly PickMode mode;
    readonly List<WindowInfo> windows;
    readonly Action<PickResult?> finish;
    readonly BitmapSource shot;

    readonly Grid root = new() { Background = Brushes.Black };
    readonly Path dim = new() { Fill = new SolidColorBrush(Color.FromArgb(0x70, 0, 0, 0)), IsHitTestVisible = false };
    readonly Rectangle frame = new() { Stroke = new SolidColorBrush(Color.FromRgb(0x4F, 0x8E, 0xF7)), StrokeThickness = 2, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    readonly Line crossH = new() { Stroke = new SolidColorBrush(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF)), StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 4, 4 }, IsHitTestVisible = false };
    readonly Line crossV = new() { Stroke = new SolidColorBrush(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF)), StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 4, 4 }, IsHitTestVisible = false };
    readonly Border label = new() { Background = Kit.BarBrush, CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3, 8, 4), IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    readonly TextBlock labelText = new() { Foreground = Brushes.White, FontSize = 13 };
    readonly Canvas overlay = new() { IsHitTestVisible = false };
    readonly Border loupe;
    readonly Canvas loupeView = new() { Width = 132, Height = 132, ClipToBounds = true };
    readonly Image loupeImage = new() { Stretch = Stretch.None };
    readonly MatrixTransform loupeXf = new();
    readonly Rectangle loupeCenter = new() { Stroke = Brushes.White, StrokeThickness = 1, IsHitTestVisible = false };
    readonly TextBlock loupeText = new() { Foreground = Brushes.White, FontSize = 12, FontFamily = new FontFamily("Consolas"), Margin = new Thickness(0, 4, 0, 0) };

    POINT? dragStart;
    bool dragging, closingQuietly, shown;
    RECT sel;
    RECT? hover;
    IntPtr hoverHwnd;
    string? hoverTitle;
    const double LoupeZoom = 10;

    bool RegionMode => mode is PickMode.Region or PickMode.RecordRegion or PickMode.ScrollTarget;

    public OverlayWindow(App app, PickMode mode, MonitorInfo mon, Capture frozen, RECT frozenRect, List<WindowInfo> windows, Action<PickResult?> finish)
    {
        this.app = app; this.mode = mode; Monitor = mon; this.windows = windows; this.finish = finish;
        shot = frozen.Crop(mon.Bounds.Left - frozenRect.Left, mon.Bounds.Top - frozenRect.Top, mon.Bounds.Width, mon.Bounds.Height);

        Title = "Ready Zoom and Record - select";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = mon.Bounds.Left / mon.Scale; Top = mon.Bounds.Top / mon.Scale;
        Width = mon.Bounds.Width / mon.Scale; Height = mon.Bounds.Height / mon.Scale;
        Background = Brushes.Black;
        Cursor = mode is PickMode.Window or PickMode.RecordWindow ? Cursors.Hand : Cursors.Cross;
        UseLayoutRounding = true;

        var img = new Image { Source = shot, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.NearestNeighbor);
        root.Children.Add(img);
        root.Children.Add(dim);
        overlay.Children.Add(crossH);
        overlay.Children.Add(crossV);
        root.Children.Add(overlay);
        root.Children.Add(frame);
        label.Child = labelText;
        root.Children.Add(label);

        loupeImage.Source = shot;
        RenderOptions.SetBitmapScalingMode(loupeImage, BitmapScalingMode.NearestNeighbor);
        loupeImage.RenderTransform = loupeXf;
        loupeView.Children.Add(loupeImage);
        loupeView.Children.Add(loupeCenter);
        var lstack = new StackPanel();
        lstack.Children.Add(new Border { Child = loupeView, BorderBrush = Brushes.White, BorderThickness = new Thickness(1) });
        lstack.Children.Add(loupeText);
        loupe = new Border
        {
            Background = Kit.BarBrush, CornerRadius = new CornerRadius(8), Padding = new Thickness(6), Child = lstack,
            IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Visibility = app.Settings.CaptureMagnifier && RegionMode ? Visibility.Visible : Visibility.Collapsed,
        };
        root.Children.Add(loupe);

        string hint = mode switch
        {
            PickMode.Region => "Drag to select an area  ·  click a window for all of it  ·  Enter: whole screen  ·  arrows: nudge  ·  Esc: cancel",
            PickMode.Window => "Click the window to capture  ·  Esc: cancel",
            PickMode.ScrollTarget => "Click the part that scrolls (for a web page, click the page)  ·  or drag around it  ·  Esc: cancel",
            PickMode.RecordRegion => "Drag the area to record  ·  click a window for its area  ·  Enter: whole screen  ·  Esc: cancel",
            _ => "Click the window to record  ·  Esc: cancel",
        };
        var hintBar = Kit.Bar(new TextBlock { Text = hint, Foreground = Brushes.White, FontSize = 14, Margin = new Thickness(10, 6, 10, 6) });
        hintBar.Margin = new Thickness(0, 18, 0, 0);
        hintBar.IsHitTestVisible = false;
        root.Children.Add(hintBar);
        Content = root;

        SourceInitialized += (_, _) =>
        {
            Hwnd = new WindowInteropHelper(this).Handle;
            AddExStyle(Hwnd, WS_EX_TOOLWINDOW);
            SetDwmInt(Hwnd, DWMWA_TRANSITIONS_FORCEDISABLED, 1);
            SetDwmInt(Hwnd, DWMWA_CLOAK, 1);
            var b = mon.Bounds;
            SetWindowPos(Hwnd, HWND_TOPMOST, b.Left, b.Top, b.Width, b.Height, SWP_NOACTIVATE);
            HwndSource.FromHwnd(Hwnd).AddHook((IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled) =>
            {
                if (msg == WM_DPICHANGED) Dispatcher.BeginInvoke(() => SetWindowPos(Hwnd, HWND_TOPMOST, b.Left, b.Top, b.Width, b.Height, SWP_NOACTIVATE));
                return IntPtr.Zero;
            });
        };
        ContentRendered += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            SetDwmInt(Hwnd, DWMWA_CLOAK, 0);
            shown = true;
            UpdateView();
        }, DispatcherPriority.Background);

        MouseMove += (_, _) => UpdateView();
        MouseLeftButtonDown += OnDown;
        MouseLeftButtonUp += OnUp;
        MouseRightButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (dragging) { dragging = false; dragStart = null; ReleaseMouseCapture(); UpdateView(); }
            else finish(null);
        };
        PreviewKeyDown += OnKey;
        Deactivated += (_, _) => { };
        Closed += (_, _) => { if (!closingQuietly) finish(null); };
    }

    public void CloseQuietly()
    {
        closingQuietly = true;
        try { Close(); } catch { }
    }

    double K => root.ActualWidth > 0 ? Monitor.Bounds.Width / root.ActualWidth : Monitor.Scale;
    double Dx(int px) => (px - Monitor.Bounds.Left) / K;
    double Dy(int px) => (px - Monitor.Bounds.Top) / K;

    static POINT CursorPos() => Monitors.Cursor();

    RECT Clamp(RECT r) => ScreenGrab.Intersect(r, Monitor.Bounds);

    void FindHover(POINT p)
    {
        hover = null; hoverHwnd = IntPtr.Zero; hoverTitle = null;
        var w = windows.FirstOrDefault(x => p.X >= x.Bounds.Left && p.X < x.Bounds.Right && p.Y >= x.Bounds.Top && p.Y < x.Bounds.Bottom);
        if (w != null)
        {
            if (mode == PickMode.ScrollTarget)
            {
                var (h, r) = ScreenGrab.ScrollTargetAt(w.Hwnd, p);
                hover = r; hoverHwnd = h; hoverTitle = w.Title;
            }
            else { hover = w.Bounds; hoverHwnd = w.Hwnd; hoverTitle = w.Title; }
        }
        else if (RegionMode) hover = Monitor.Bounds;          // the desktop: the whole screen
    }

    void UpdateView()
    {
        if (!shown) return;
        var p = CursorPos();
        bool here = p.X >= Monitor.Bounds.Left && p.X < Monitor.Bounds.Right && p.Y >= Monitor.Bounds.Top && p.Y < Monitor.Bounds.Bottom;
        double W = root.ActualWidth, H = root.ActualHeight;
        RECT? hole = null;
        string text = "";

        if (dragStart is POINT s && RegionMode)
        {
            var c = new POINT(Math.Clamp(p.X, Monitor.Bounds.Left, Monitor.Bounds.Right), Math.Clamp(p.Y, Monitor.Bounds.Top, Monitor.Bounds.Bottom));
            if (!dragging && (Math.Abs(c.X - s.X) > 3 || Math.Abs(c.Y - s.Y) > 3)) dragging = true;
            if (dragging)
            {
                sel = new RECT(Math.Min(s.X, c.X), Math.Min(s.Y, c.Y), Math.Max(s.X, c.X), Math.Max(s.Y, c.Y));
                hole = sel;
                text = $"{sel.Width} × {sel.Height}";
            }
        }
        if (hole == null && here)
        {
            FindHover(p);
            if (hover is RECT hr)
            {
                hole = Clamp(hr);
                text = $"{hr.Width} × {hr.Height}" + (string.IsNullOrEmpty(hoverTitle) ? "" : "   " + Shorten(hoverTitle, 60));
            }
        }
        else if (hole == null) { hover = null; hoverHwnd = IntPtr.Zero; }

        var g = new GeometryGroup { FillRule = FillRule.EvenOdd };
        g.Children.Add(new RectangleGeometry(new Rect(0, 0, W, H)));
        if (hole is RECT r && !ScreenGrab.IsEmpty(r))
        {
            var rr = new Rect(Dx(r.Left), Dy(r.Top), r.Width / K, r.Height / K);
            g.Children.Add(new RectangleGeometry(rr));
            frame.Visibility = Visibility.Visible;
            frame.Margin = new Thickness(rr.X - 1, rr.Y - 1, 0, 0);
            frame.Width = rr.Width + 2; frame.Height = rr.Height + 2;
            frame.StrokeDashArray = dragging ? null : new DoubleCollection { 5, 3 };
            label.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            labelText.Text = text;
            double ly = rr.Y - 30 < 4 ? rr.Y + 6 : rr.Y - 30;
            label.Margin = new Thickness(Math.Max(4, rr.X), ly, 0, 0);
        }
        else { frame.Visibility = Visibility.Collapsed; label.Visibility = Visibility.Collapsed; }
        dim.Data = g;

        bool cross = here && RegionMode && !dragging;
        crossH.Visibility = crossV.Visibility = cross ? Visibility.Visible : Visibility.Collapsed;
        if (cross)
        {
            double cx = Dx(p.X) + 0.5 / K, cy = Dy(p.Y) + 0.5 / K;
            crossH.X1 = 0; crossH.X2 = W; crossH.Y1 = crossH.Y2 = cy;
            crossV.Y1 = 0; crossV.Y2 = H; crossV.X1 = crossV.X2 = cx;
        }

        if (loupe.Visibility != Visibility.Collapsed || (app.Settings.CaptureMagnifier && RegionMode))
        {
            loupe.Visibility = here && app.Settings.CaptureMagnifier && RegionMode ? Visibility.Visible : Visibility.Collapsed;
            if (here) UpdateLoupe(p);
        }
    }

    void UpdateLoupe(POINT p)
    {
        int px = p.X - Monitor.Bounds.Left, py = p.Y - Monitor.Bounds.Top;
        double s = LoupeZoom / K;            // DIPs per source pixel inside the loupe
        double size = loupeView.Width;
        // The loupe image is the monitor picture at 1 DIP per pixel, scaled up and moved so this pixel sits in the middle.
        loupeImage.Width = shot.PixelWidth; loupeImage.Height = shot.PixelHeight;
        loupeXf.Matrix = new Matrix(s, 0, 0, s, size / 2 - (px + 0.5) * s, size / 2 - (py + 0.5) * s);
        loupeCenter.Width = loupeCenter.Height = s + 2;
        Canvas.SetLeft(loupeCenter, size / 2 - s / 2 - 1);
        Canvas.SetTop(loupeCenter, size / 2 - s / 2 - 1);
        uint rgb = PixelAt(px, py);
        loupeText.Text = $"{p.X}, {p.Y}\n#{rgb:X6}";
        double x = Dx(p.X) + 24, y = Dy(p.Y) + 24, lw = 146, lh = 186;
        if (x + lw > root.ActualWidth) x = Dx(p.X) - 24 - lw;
        if (y + lh > root.ActualHeight) y = Dy(p.Y) - 24 - lh;
        loupe.Margin = new Thickness(x, y, 0, 0);
    }

    uint PixelAt(int x, int y)
    {
        if (x < 0 || y < 0 || x >= shot.PixelWidth || y >= shot.PixelHeight) return 0;
        var px = new byte[4];
        try { shot.CopyPixels(new Int32Rect(x, y, 1, 1), px, 4, 0); } catch { return 0; }
        return (uint)(px[2] << 16 | px[1] << 8 | px[0]);
    }

    static string Shorten(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    void OnDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        dragStart = CursorPos();
        dragging = false;
        CaptureMouse();
    }

    void OnUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (dragStart == null) return;
        ReleaseMouseCapture();
        bool wasDrag = dragging && RegionMode && sel.Width >= 4 && sel.Height >= 4;
        dragStart = null;
        dragging = false;
        if (wasDrag) { Done(sel, mode == PickMode.ScrollTarget ? TopWindowAt(new POINT(sel.Left + sel.Width / 2, sel.Top + sel.Height / 2)) : IntPtr.Zero, null); return; }
        // A click: take what is highlighted.
        FindHover(CursorPos());
        if (hover is RECT hr) Done(mode == PickMode.RecordRegion ? Clamp(hr) : hr, hoverHwnd, hoverTitle);
    }

    IntPtr TopWindowAt(POINT p) =>
        windows.FirstOrDefault(x => p.X >= x.Bounds.Left && p.X < x.Bounds.Right && p.Y >= x.Bounds.Top && p.Y < x.Bounds.Bottom)?.Hwnd ?? IntPtr.Zero;

    void Done(RECT r, IntPtr hwnd, string? title)
    {
        if (mode is PickMode.RecordRegion && (r.Width < 16 || r.Height < 16)) return;
        finish(new PickResult { Rect = r, Window = hwnd, Title = title, Monitor = Monitor });
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        int step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 10 : 1;
        var p = CursorPos();
        switch (key)
        {
            case Key.Escape: e.Handled = true; finish(null); return;
            case Key.Enter:
                e.Handled = true;
                if (RegionMode) Done(dragging ? sel : Monitor.Bounds, IntPtr.Zero, null);
                else { FindHover(p); if (hover is RECT hr) Done(hr, hoverHwnd, hoverTitle); }
                return;
            case Key.Left: SetCursorPos(p.X - step, p.Y); break;
            case Key.Right: SetCursorPos(p.X + step, p.Y); break;
            case Key.Up: SetCursorPos(p.X, p.Y - step); break;
            case Key.Down: SetCursorPos(p.X, p.Y + step); break;
            default: return;
        }
        e.Handled = true;
        UpdateView();
    }
}
