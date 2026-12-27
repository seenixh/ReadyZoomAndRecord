using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using static ReadyZoom.Native;

namespace ReadyZoom;

/// <summary>
/// "Open in" › Ready Zoom and Record viewer: a capture kept open as a picture to look at while working. A plain window
/// with only Save, Save as, Keep on top, Minimize and Close along its top; the rest is the picture. It opens at its
/// actual size (smaller when it doesn't fit on the screen) and grows and shrinks with the window; the wheel zooms, and
/// dragging moves the window, or the picture when it's bigger than the window.
/// </summary>
internal sealed class PictureViewerWindow : Window
{
    const double BarHeight = 36, LeastWidth = 260, LeastHeight = 80, MostZoom = 8;

    readonly App app;
    AppSettings S => app.Settings;
    readonly BitmapSource image;
    readonly string kind;
    readonly string? windowTitle;
    readonly MonitorInfo mon = Monitors.FromCursor();

    readonly Border frame = new();                       // keeps the content on the screen while maximized
    readonly Canvas view = new() { ClipToBounds = true, Background = Brushes.Transparent };
    readonly Image picture;
    readonly Button save, saveAs;
    readonly ToggleButton onTop;
    readonly Border toast;
    readonly TextBlock toastText = new() { Foreground = Brushes.White, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly DispatcherTimer toastTimer = new();

    double? zoom;                 // screen pixels per picture pixel; null: fitted to the window
    Point at;                     // the picture's top left corner in the view, while zoomed
    Size opened;                  // the view's size to open with: the fitted picture grows from there with the window
    double openedScale = 1;
    Point? panFrom;
    Point panAt;
    string? savedPath;
    bool saving;

    public PictureViewerWindow(App app, BitmapSource image, string kind, string? windowTitle)
    {
        this.app = app;
        this.image = image;
        this.kind = kind;
        this.windowTitle = windowTitle;
        Title = $"{kind} capture, {DateTime.Now:t} - Ready Zoom and Record viewer";
        ThemeMode = ThemeMode.Dark;                      // dark whatever Windows uses, like the editor
        if (app.WindowIcon != null) Icon = app.WindowIcon;
        Background = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x24));
        WindowStartupLocation = WindowStartupLocation.Manual;
        ResizeMode = ResizeMode.CanResize;
        MinWidth = LeastWidth;
        MinHeight = BarHeight + LeastHeight;
        // Its own bar in place of Windows' title bar; Windows still moves, resizes, snaps and shades the window.
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = BarHeight, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0, 0, 0, 1),
            CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false,
        });

        save = Mark(new Button { Content = Stroke(Icons.Floppy) }, "Save", $"Save to {S.SaveFolder} (Ctrl+S)");
        saveAs = Mark(new Button { Content = Stroke(Icons.FloppyAs) }, "Save as", "Save as: choose where, the name and the file type (Ctrl+Shift+S)");
        onTop = Mark(new ToggleButton { Content = Glyph("\uE718", 14), IsChecked = S.ViewerOnTop }, "Keep on top", "");
        var minimize = Mark(new Button { Content = Glyph("\uE921", 10) }, "Minimize", "Minimize");
        var close = Mark(new Button { Content = Glyph("\uE8BB", 10) }, "Close", "Close (Alt+F4)", Color.FromRgb(0xC4, 0x2B, 0x1C));
        save.Click += (_, _) => _ = SaveAsync(false);
        saveAs.Click += (_, _) => _ = SaveAsync(true);
        onTop.Checked += (_, _) => KeepOnTop(true);
        onTop.Unchecked += (_, _) => KeepOnTop(false);
        minimize.Click += (_, _) => WindowState = WindowState.Minimized;
        close.Click += (_, _) => Close();
        ShowOnTop();

        var left = new StackPanel { Orientation = Orientation.Horizontal, Children = { save, saveAs } };
        var right = new StackPanel { Orientation = Orientation.Horizontal, Children = { onTop, minimize, close } };
        DockPanel.SetDock(left, Dock.Left);
        DockPanel.SetDock(right, Dock.Right);
        var bar = new DockPanel { Height = BarHeight, LastChildFill = false, Children = { left, right } };

        picture = new Image { Source = image, Stretch = Stretch.Fill };
        AutomationProperties.SetName(picture, $"{kind} capture, {image.PixelWidth} by {image.PixelHeight} pixels");
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        view.Children.Add(picture);
        toast = new Border
        {
            Child = toastText, Background = Kit.BarBrush, BorderBrush = Kit.EdgeBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 6, 12, 7), Margin = new Thickness(12), Opacity = 0, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
        };
        toastTimer.Tick += (_, _) => { toastTimer.Stop(); toast.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(250))); };
        var below = new Grid { Children = { view, toast } };

        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        root.Children.Add(below);
        frame.Child = root;
        Content = frame;

        SizeToPicture();
        view.SizeChanged += (_, _) => Arrange();
        view.MouseWheel += OnWheel;
        view.MouseLeftButtonDown += OnDown;
        view.MouseMove += OnMove;
        view.MouseLeftButtonUp += (_, _) => view.ReleaseMouseCapture();
        view.LostMouseCapture += (_, _) => { panFrom = null; ShowCursor(); };
        PreviewKeyDown += OnKey;
        StateChanged += (_, _) => StayInside();
        LocationChanged += (_, _) => StayInside();           // maximized, it can move to another screen
        SourceInitialized += (_, _) => PlaceOnMonitor();
        DpiChanged += (_, _) => Arrange();
        ContentRendered += (_, _) => Log.Info($"Viewer: opened, {image.PixelWidth}×{image.PixelHeight}");
    }

    // ------------------------------------------------------------------ the window

    /// <summary>
    /// The size a picture opens at on a screen of <paramref name="availW"/> × <paramref name="availH"/> pixels: its actual
    /// size, or smaller to fit. A very tall or wide one (a scrolling capture) would be too small to read like that, so it
    /// opens as wide (or as high) as fits and is zoomed, to be moved around.
    /// </summary>
    internal static (double Scale, bool Fitted) OpeningScale(double w, double h, double availW, double availH)
    {
        double across = Math.Min(1, availW / w), down = Math.Min(1, availH / h);
        double fit = Math.Min(across, down);
        return fit >= 0.35 || across == down ? (fit, true) : (Math.Max(across, down), false);
    }

    void SizeToPicture()
    {
        double dpi = mon.Scale;
        double availW = mon.Work.Width * 0.9, availH = mon.Work.Height * 0.9 - BarHeight * dpi;
        var (scale, fitted) = OpeningScale(image.PixelWidth, image.PixelHeight, availW, availH);
        openedScale = scale;
        if (!fitted) zoom = scale;
        Width = Math.Max(LeastWidth, Math.Min(availW, image.PixelWidth * scale) / dpi);
        Height = BarHeight + Math.Max(LeastHeight, Math.Min(availH, image.PixelHeight * scale) / dpi);
        opened = new Size(Width, Height - BarHeight);
    }

    /// <summary>In the middle of the screen the capture was taken on, a step down and right of a viewer already there.</summary>
    void PlaceOnMonitor()
    {
        IntPtr h = new WindowInteropHelper(this).Handle;
        SetDwmInt(h, 20 /* DWMWA_USE_IMMERSIVE_DARK_MODE */, 1);
        int w = (int)Math.Round(Width * mon.Scale), t = (int)Math.Round(Height * mon.Scale);
        int step = (int)(32 * mon.Scale) * (app.Windows.OfType<PictureViewerWindow>().Count(v => v != this && v.IsVisible) % 6);
        int x = Math.Clamp(mon.Work.Left + (mon.Work.Width - w) / 2 + step, mon.Work.Left, Math.Max(mon.Work.Left, mon.Work.Right - w));
        int y = Math.Clamp(mon.Work.Top + (mon.Work.Height - t) / 2 + step, mon.Work.Top, Math.Max(mon.Work.Top, mon.Work.Bottom - t));
        SetWindowPos(h, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    /// <summary>A maximized window is a little bigger than the screen on every side: its content stays inside by that much.</summary>
    void StayInside()
    {
        if (WindowState != WindowState.Maximized) { frame.Padding = default; return; }
        GetWindowRect(new WindowInteropHelper(this).Handle, out var r);
        var work = Monitors.FromPoint(new POINT((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2)).Work;
        double Over(int px) => Math.Max(0, px) / Dpi;
        frame.Padding = new Thickness(Over(work.Left - r.Left), Over(work.Top - r.Top), Over(r.Right - work.Right), Over(r.Bottom - work.Bottom));
    }

    void KeepOnTop(bool on)
    {
        S.ViewerOnTop = on;                              // the next picture opens the same way
        app.Changed();
        ShowOnTop();
    }

    void ShowOnTop()
    {
        bool on = onTop.IsChecked == true;
        Topmost = on;
        onTop.ToolTip = on ? "Kept on top of other windows: click to stop" : "Keep on top of other windows";
    }

    static System.Windows.Shapes.Path Stroke(string geometry) => new()
    {
        Data = Geometry.Parse(geometry), Stroke = Brushes.White, StrokeThickness = 1.3, Width = 16, Height = 16,
        StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
    };

    static TextBlock Glyph(string glyph, double size) => new() { Text = glyph, FontFamily = Kit.Glyphs, FontSize = size, Foreground = Brushes.White };

    /// <summary>A button of the bar: flat, lit under the pointer (and blue while switched on), with a name for screen readers.</summary>
    static T Mark<T>(T b, string name, string tip, Color? hover = null) where T : ButtonBase
    {
        b.Width = 44;
        b.Height = BarHeight;
        b.MinWidth = b.MinHeight = 0;
        b.Margin = b.Padding = default;
        b.Template = FlatTemplate(typeof(T), hover ?? Color.FromArgb(0x2A, 0xFF, 0xFF, 0xFF));
        b.ToolTip = tip;
        AutomationProperties.SetName(b, name);
        WindowChrome.SetIsHitTestVisibleInChrome(b, true);
        return b;
    }

    static ControlTemplate FlatTemplate(Type type, Color hover)
    {
        var back = new FrameworkElementFactory(typeof(Border), "back");
        back.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var content = new FrameworkElementFactory(typeof(ContentPresenter), "content");
        content.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        back.AppendChild(content);
        var t = new ControlTemplate(type) { VisualTree = back };
        void When(DependencyProperty p, object value, DependencyProperty set, object to, string target)
        {
            var trigger = new Trigger { Property = p, Value = value };
            trigger.Setters.Add(new Setter(set, to, target));
            t.Triggers.Add(trigger);
        }
        When(IsMouseOverProperty, true, Border.BackgroundProperty, Kit.Frozen(new SolidColorBrush(hover)), "back");
        if (type == typeof(ToggleButton)) When(ToggleButton.IsCheckedProperty, true, Border.BackgroundProperty, Kit.SelectedBrush, "back");
        When(ButtonBase.IsPressedProperty, true, OpacityProperty, 0.6, "content");
        When(IsEnabledProperty, false, OpacityProperty, 0.35, "content");
        return t;
    }

    // ------------------------------------------------------------------ the picture

    double Dpi => VisualTreeHelper.GetDpi(this).DpiScaleX;

    /// <summary>
    /// The scale that shows the whole picture in the view. A small one isn't blown up as it opens: it grows from its
    /// opening size as the window does.
    /// </summary>
    internal static double FitScale(Size view, double w, double h, Size opened, double openedScale)
    {
        double fit = Math.Min(view.Width / w, view.Height / h);
        double grown = opened.Width > 0 && opened.Height > 0 ? Math.Max(1, Math.Max(view.Width / opened.Width, view.Height / opened.Height)) : 1;
        return Math.Min(fit, openedScale * grown);
    }

    double Fit()
    {
        double s = FitScale(new Size(view.ActualWidth * Dpi, view.ActualHeight * Dpi), image.PixelWidth, image.PixelHeight,
                            new Size(opened.Width * Dpi, opened.Height * Dpi), openedScale);
        // The window's size is rounded to whole pixels: a pixel more or less is still the actual size, and sharp
        return Math.Abs(s - 1) * Math.Max(image.PixelWidth, image.PixelHeight) <= 1.5 ? 1 : s;
    }

    void Arrange()
    {
        double vw = view.ActualWidth, vh = view.ActualHeight, dpi = Dpi;
        if (vw < 1 || vh < 1) return;
        double s = zoom ?? Fit();
        double w = Math.Max(1, Math.Round(image.PixelWidth * s)) / dpi, h = Math.Max(1, Math.Round(image.PixelHeight * s)) / dpi;
        // Smaller than the view: in the middle of it. Bigger: anywhere that leaves no gap at an edge.
        at.X = w <= vw + Spare ? (vw - w) / 2 : Math.Clamp(at.X, vw - w, 0);
        at.Y = h <= vh + Spare ? (vh - h) / 2 : Math.Clamp(at.Y, vh - h, 0);
        picture.Width = w;
        picture.Height = h;
        Canvas.SetLeft(picture, Math.Round(at.X * dpi) / dpi);       // on whole screen pixels, so actual size is sharp
        Canvas.SetTop(picture, Math.Round(at.Y * dpi) / dpi);
        ShowCursor();
    }

    /// <summary>Whether part of the picture is outside the view (dragging then moves the picture, not the window).</summary>
    bool Bigger => picture.Width > view.ActualWidth + Spare || picture.Height > view.ActualHeight + Spare;

    double Spare => 2 / Dpi;            // rounding, not worth moving the picture for

    void ShowCursor() => view.Cursor = Bigger ? Cursors.SizeAll : Cursors.Arrow;

    void ZoomTo(double to, Point p)
    {
        double from = zoom ?? Fit(), fit = Fit();
        if ((from < 0.999 && to > 1.001) || (from > 1.001 && to < 0.999)) to = 1;       // stops at the actual size on the way past
        to = Math.Min(to, Math.Max(MostZoom, fit));
        if (to <= fit * 1.001) zoom = null;                                             // all of it shows: fitted again
        else
        {
            zoom = to;
            at = new Point(p.X - (p.X - at.X) * to / from, p.Y - (p.Y - at.Y) * to / from);
        }
        Arrange();
    }

    /// <summary>As in the editor: the wheel zooms around the pointer and Shift+wheel scrolls (or the wheel scrolls and
    /// Ctrl+wheel zooms, when Settings › Capture › The editor says so).</summary>
    void OnWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0, shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        if (ctrl || (S.WheelZoom && !shift)) { ZoomTo((zoom ?? Fit()) * Math.Pow(1.15, e.Delta / 120.0), e.GetPosition(view)); return; }
        if (picture.Height > view.ActualHeight + Spare) at.Y += e.Delta / 120.0 * 90;
        else at.X += e.Delta / 120.0 * 90;
        Arrange();
    }

    void OnDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (e.ClickCount == 2)
        {
            // Between all of it and its actual size
            if (zoom == null) ZoomTo(1, e.GetPosition(view));
            else { zoom = null; Arrange(); }
            return;
        }
        if (!Bigger) { try { DragMove(); } catch (InvalidOperationException) { /* let go already */ } return; }
        panFrom = e.GetPosition(view);
        panAt = at;
        view.CaptureMouse();
    }

    void OnMove(object sender, MouseEventArgs e)
    {
        if (panFrom is not Point f) return;
        at = panAt + (e.GetPosition(view) - f);
        Arrange();
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        var middle = new Point(view.ActualWidth / 2, view.ActualHeight / 2);
        switch (e.Key)
        {
            case Key.S: _ = SaveAsync(shift); break;
            case Key.OemPlus or Key.Add: ZoomTo((zoom ?? Fit()) * 1.25, middle); break;
            case Key.OemMinus or Key.Subtract: ZoomTo((zoom ?? Fit()) / 1.25, middle); break;
            case Key.D0 or Key.NumPad0: zoom = null; Arrange(); break;
            case Key.D1 or Key.NumPad1: ZoomTo(1, middle); break;
            default: return;
        }
        e.Handled = true;
    }

    // ------------------------------------------------------------------ saving

    /// <summary>Save puts it in the capture folder, once: the picture doesn't change here, so there's nothing to save again.</summary>
    async Task SaveAsync(bool ask)
    {
        if (saving) return;
        if (!ask && savedPath != null && File.Exists(savedPath)) { Toast("Already saved: " + Path.GetFileName(savedPath)); return; }
        saving = true;
        save.IsEnabled = saveAs.IsEnabled = false;
        try
        {
            var saved = ask ? await Output.SaveAsAsync(image, S, kind, windowTitle, this) : await Output.SaveAsync(image, S, kind, windowTitle, this);
            if (saved == null) return;
            savedPath = saved.Path;
            Title = $"{Path.GetFileName(saved.Path)} - Ready Zoom and Record viewer";
            app.NotifySaved(saved);
            Toast("Saved: " + Path.GetFileName(saved.Path));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Log.Error("viewer save", ex);
            Toast("Couldn't save: " + ex.Message, 5);
        }
        finally
        {
            saving = false;
            save.IsEnabled = saveAs.IsEnabled = true;
        }
    }

    void Toast(string text, double seconds = 2.5)
    {
        toastText.Text = text;
        toast.BeginAnimation(OpacityProperty, null);
        toast.Opacity = 1;
        toastTimer.Stop();
        toastTimer.Interval = TimeSpan.FromSeconds(seconds);
        toastTimer.Start();
    }
}
