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
    public POINT? Point;               // where it was clicked; null for a dragged area
    public bool Dragged;               // an area dragged (not a click or Enter)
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
            Log.Info($"Selection ({mode}): " + (r == null ? "canceled"
                : r.Dragged ? $"dragged an area, {r.Rect.Width}×{r.Rect.Height}"
                : r.Point != null ? (r.Window != IntPtr.Zero ? "clicked a window" : "clicked the desktop (the whole screen)") + $", {r.Rect.Width}×{r.Rect.Height}"
                : $"pressed Enter, {r.Rect.Width}×{r.Rect.Height}"));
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
    // The magnifier: a round close-up of the pixels under the pointer, with a crosshair of four black, white-edged bars
    // along the pointer's row and column and a gap in the middle that leaves the pointer's pixel in view, so a selection
    // edge can be put on an exact pixel.
    const double LoupeSize = 264;
    readonly Border loupe;
    readonly Canvas loupeView = new()
    {
        Width = LoupeSize, Height = LoupeSize, ClipToBounds = true, Background = Brushes.Black,
        Clip = new EllipseGeometry(new Point(LoupeSize / 2, LoupeSize / 2), LoupeSize / 2, LoupeSize / 2),
    };
    readonly Image loupeImage = new() { Stretch = Stretch.None };
    readonly MatrixTransform loupeXf = new();
    readonly Rectangle[] loupeArms = [Arm(), Arm(), Arm(), Arm()];   // left, right, top, bottom
    readonly TextBlock loupeText = new() { Foreground = Brushes.White, FontSize = 12, FontFamily = new FontFamily("Consolas"), TextAlignment = TextAlignment.Center };

    POINT? dragStart;
    bool dragging, closingQuietly, shown;
    RECT sel;
    RECT? hover;
    IntPtr hoverHwnd;
    string? hoverTitle;
    const double LoupeZoom = 10;
    // The instructions: a box in the top-left corner that moves to the top-right corner when the pointer comes onto it
    // (and back again the same way), so it never covers what is being picked.
    readonly Border hintBox;
    bool hintRight;
    const double HintMargin = 18;
    // A short note at the bottom of the screen ("Copied #1A2B3C").
    readonly TextBlock toastText = new() { Foreground = Brushes.White, FontSize = 14, Margin = new Thickness(10, 4, 10, 5) };
    readonly Border toast;
    readonly DispatcherTimer toastTimer = new() { Interval = TimeSpan.FromSeconds(1.6) };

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
        foreach (var arm in loupeArms) loupeView.Children.Add(arm);
        // A white ring inside a dark one, so the edge of the circle shows on any background.
        var circle = new Grid { Width = LoupeSize + 4, Height = LoupeSize + 4, HorizontalAlignment = HorizontalAlignment.Center };
        circle.Children.Add(new Ellipse { Fill = Brushes.Black, Stroke = new SolidColorBrush(Color.FromArgb(0xC0, 0x00, 0x00, 0x00)), StrokeThickness = 2 });
        loupeView.HorizontalAlignment = HorizontalAlignment.Center; loupeView.VerticalAlignment = VerticalAlignment.Center;
        circle.Children.Add(loupeView);
        circle.Children.Add(new Ellipse { Width = LoupeSize, Height = LoupeSize, Stroke = Brushes.White, StrokeThickness = 2 });
        var lstack = new StackPanel();
        lstack.Children.Add(circle);
        lstack.Children.Add(new Border
        {
            Background = Kit.BarBrush, CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3, 8, 4), Margin = new Thickness(0, 6, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center, Child = loupeText,
        });
        loupe = new Border
        {
            Child = lstack,
            IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Visibility = app.Settings.CaptureMagnifier && RegionMode ? Visibility.Visible : Visibility.Collapsed,
        };
        root.Children.Add(loupe);

        hintBox = Kit.Bar(BuildHint(mode), HorizontalAlignment.Left, VerticalAlignment.Top);
        hintBox.Padding = new Thickness(14, 11, 16, 12);
        hintBox.Margin = new Thickness(HintMargin);
        hintBox.IsHitTestVisible = false;
        root.Children.Insert(root.Children.IndexOf(loupe), hintBox);   // under the magnifier
        toast = Kit.Bar(toastText, HorizontalAlignment.Center, VerticalAlignment.Bottom);
        toast.Margin = new Thickness(0, 0, 0, 56);
        toast.IsHitTestVisible = false;
        toast.Visibility = Visibility.Collapsed;
        root.Children.Add(toast);
        toastTimer.Tick += (_, _) => { toastTimer.Stop(); toast.Visibility = Visibility.Collapsed; };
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
            shown = true;
            UpdateView();          // first, so the instructions are already out of the pointer's way when the overlay shows
            UpdateLayout();
            SetDwmInt(Hwnd, DWMWA_CLOAK, 0);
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
        if (here) MoveHintAside(p);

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
            double lx = Math.Max(4, rr.X), ly = rr.Y - 30 < 4 ? rr.Y + 6 : rr.Y - 30;
            // Not under the instructions: beside them instead, on the same line.
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            if (HintRect() is Rect hb && hb.IntersectsWith(new Rect(lx, ly, label.DesiredSize.Width, label.DesiredSize.Height)))
                lx = hintRight ? Math.Max(4, hb.Left - 6 - label.DesiredSize.Width) : hb.Right + 6;
            label.Margin = new Thickness(lx, ly, 0, 0);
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

    /// <summary>Where the instructions are, in DIPs; null before they are laid out.</summary>
    Rect? HintRect(bool? right = null)
    {
        double w = hintBox.ActualWidth, h = hintBox.ActualHeight, W = root.ActualWidth;
        if (w <= 0 || W <= 0) return null;
        return new Rect((right ?? hintRight) ? W - HintMargin - w : HintMargin, HintMargin, w, h);
    }

    /// <summary>When the pointer comes onto the instructions, they move to the other top corner.</summary>
    void MoveHintAside(POINT p)
    {
        var pt = new Point(Dx(p.X), Dy(p.Y));
        bool On(bool right) => HintRect(right) is Rect r && Rect.Inflate(r, 12, 12).Contains(pt);
        if (On(hintRight) && !On(!hintRight))
        {
            hintRight = !hintRight;
            hintBox.HorizontalAlignment = hintRight ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        }
    }

    /// <summary>The instructions for this kind of pick: a key or mouse action on the left, what it does on the right.</summary>
    static Grid BuildHint(PickMode mode)
    {
        string[] Keys(params string[] k) => k;
        (string[] Keys, string What)[] rows = mode switch
        {
            PickMode.Region =>
            [
                (Keys("Drag"), "Select an area"),
                (Keys("Click"), "Capture the outlined window"),
                (Keys("Enter"), "Capture the full screen"),
                (Keys("Arrow keys"), "Move 1 pixel"),
                (Keys("Shift", "Arrow keys"), "Move 10 pixels"),
                (Keys("C"), "Copy the color under the pointer"),
                (Keys("Esc"), "Cancel"),
            ],
            PickMode.RecordRegion =>
            [
                (Keys("Drag"), "Select the area to record"),
                (Keys("Click"), "Record the outlined window's area"),
                (Keys("Enter"), "Record the full screen"),
                (Keys("Arrow keys"), "Move 1 pixel"),
                (Keys("Shift", "Arrow keys"), "Move 10 pixels"),
                (Keys("Esc"), "Cancel"),
            ],
            PickMode.ScrollTarget =>
            [
                (Keys("Click"), "Pick the part that scrolls (on a web page, the page)"),
                (Keys("Drag"), "Or select around it"),
                (Keys("Arrow keys"), "Move 1 pixel"),
                (Keys("Shift", "Arrow keys"), "Move 10 pixels"),
                (Keys("Esc"), "Cancel"),
            ],
            PickMode.Window => [(Keys("Click"), "Capture the window"), (Keys("Esc"), "Cancel")],
            _ => [(Keys("Click"), "Record the window"), (Keys("Esc"), "Cancel")],
        };
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (int i = 0; i < rows.Length; i++)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            double top = i == 0 ? 0 : 7;
            var keys = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, top, 14, 0), VerticalAlignment = VerticalAlignment.Center };
            for (int k = 0; k < rows[i].Keys.Length; k++)
            {
                if (k > 0) keys.Children.Add(new TextBlock { Text = "+", Foreground = Kit.DimText, FontSize = 12, Margin = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center });
                keys.Children.Add(Keycap(rows[i].Keys[k]));
            }
            var what = new TextBlock { Text = rows[i].What, Foreground = Brushes.White, FontSize = 14, Margin = new Thickness(0, top, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(keys, i);
            Grid.SetRow(what, i); Grid.SetColumn(what, 1);
            g.Children.Add(keys); g.Children.Add(what);
        }
        return g;
    }

    static readonly Brush KeycapBrush = new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));

    // A key (or mouse action) drawn like a keyboard key: a thicker lower edge.
    static Border Keycap(string text) => new()
    {
        Background = KeycapBrush, BorderBrush = Kit.EdgeBrush, BorderThickness = new Thickness(1, 1, 1, 2), CornerRadius = new CornerRadius(5),
        Padding = new Thickness(8, 1, 8, 2), MinWidth = 30, VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center },
    };

    void UpdateLoupe(POINT p)
    {
        int px = p.X - Monitor.Bounds.Left, py = p.Y - Monitor.Bounds.Top;
        double s = LoupeZoom / K;            // DIPs per source pixel inside the loupe
        double size = LoupeSize, c = size / 2;
        // The loupe image is the monitor picture at 1 DIP per pixel, scaled up and moved so this pixel sits in the middle.
        loupeImage.Width = shot.PixelWidth; loupeImage.Height = shot.PixelHeight;
        loupeXf.Matrix = new Matrix(s, 0, 0, s, c - (px + 0.5) * s, c - (py + 0.5) * s);
        // The crosshair: four bars, each exactly as wide as one magnified pixel and lying on the pointer's row or column.
        // They stop a pixel and a half from the middle, so the pointer's pixel and its neighbors show between them, and a
        // little short of the edge of the circle.
        double half = s / 2, gap = 1.5 * s, end = 10;
        foreach (var arm in loupeArms) arm.StrokeThickness = 1 / K;   // a white edge one screen pixel wide
        Place(loupeArms[0], end, c - half, c - gap - end, s);
        Place(loupeArms[1], c + gap, c - half, c - gap - end, s);
        Place(loupeArms[2], c - half, end, s, c - gap - end);
        Place(loupeArms[3], c - half, c + gap, s, c - gap - end);
        uint rgb = PixelAt(px, py);
        loupeText.Text = $"{p.X}, {p.Y}  ·  #{rgb:X6}";
        double lw = loupe.ActualWidth > 0 ? loupe.ActualWidth : LoupeSize + 4, lh = loupe.ActualHeight > 0 ? loupe.ActualHeight : LoupeSize + 36;
        double x = Dx(p.X) + 24, y = Dy(p.Y) + 24;
        if (x + lw > root.ActualWidth) x = Dx(p.X) - 24 - lw;
        if (y + lh > root.ActualHeight) y = Dy(p.Y) - 24 - lh;
        loupe.Margin = new Thickness(x, y, 0, 0);
    }

    static Rectangle Arm() => new() { Fill = Brushes.Black, Stroke = Brushes.White, IsHitTestVisible = false };

    static void Place(FrameworkElement e, double x, double y, double w, double h)
    {
        Canvas.SetLeft(e, x); Canvas.SetTop(e, y);
        e.Width = Math.Max(0, w); e.Height = Math.Max(0, h);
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
        if (wasDrag) { Done(sel, mode == PickMode.ScrollTarget ? TopWindowAt(new POINT(sel.Left + sel.Width / 2, sel.Top + sel.Height / 2)) : IntPtr.Zero, null, dragged: true); return; }
        // A click: take what is highlighted.
        var at = CursorPos();
        FindHover(at);
        if (hover is RECT hr) Done(mode == PickMode.RecordRegion ? Clamp(hr) : hr, hoverHwnd, hoverTitle, at);
    }

    IntPtr TopWindowAt(POINT p) =>
        windows.FirstOrDefault(x => p.X >= x.Bounds.Left && p.X < x.Bounds.Right && p.Y >= x.Bounds.Top && p.Y < x.Bounds.Bottom)?.Hwnd ?? IntPtr.Zero;

    /// <summary>C: the color of the pixel under the pointer goes on the clipboard as #RRGGBB.</summary>
    void CopyColor(POINT p)
    {
        int x = p.X - Monitor.Bounds.Left, y = p.Y - Monitor.Bounds.Top;
        if (x < 0 || y < 0 || x >= shot.PixelWidth || y >= shot.PixelHeight) return;
        string hex = $"#{PixelAt(x, y):X6}";
        bool ok = false;
        for (int i = 0; i < 5 && !ok; i++)
        {
            try { Clipboard.SetText(hex); ok = true; }
            catch (System.Runtime.InteropServices.COMException) { System.Threading.Thread.Sleep(40); }    // the clipboard is busy for a moment
        }
        toastText.Text = ok ? $"Copied {hex}" : "The clipboard is busy; press C again";
        toast.Visibility = Visibility.Visible;
        toastTimer.Stop();
        toastTimer.Start();
    }

    void Done(RECT r, IntPtr hwnd, string? title, POINT? at = null, bool dragged = false)
    {
        if (mode is PickMode.RecordRegion && (r.Width < 16 || r.Height < 16)) return;
        finish(new PickResult { Rect = r, Window = hwnd, Title = title, Point = at, Dragged = dragged, Monitor = Monitor });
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
            case Key.C when mode == PickMode.Region && Keyboard.Modifiers == ModifierKeys.None:
                e.Handled = true;
                CopyColor(p);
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
