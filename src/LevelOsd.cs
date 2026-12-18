using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using static ReadyZoom.Native;

namespace ReadyZoom;

/// <summary>The small zoom-level badge shown during live zoom, and the capture delay's countdown (next to the pointer, and
/// following it). Click-through, never takes focus, and kept out of the magnified picture (and out of screenshots) so it
/// is never zoomed or captured itself.</summary>
internal sealed class LevelOsd : Window
{
    readonly TextBlock text = new() { Foreground = Brushes.White, FontSize = 20, FontWeight = FontWeights.SemiBold };
    readonly TextBlock sub = new() { Foreground = SubBrush, FontSize = 12, Margin = new Thickness(0, 2, 0, 0) };
    static readonly Brush SubBrush = Frozen(new SolidColorBrush(Color.FromArgb(0xC8, 0xFF, 0xFF, 0xFF)));
    /// <summary>The capture delay's countdown: a bright red that reads well on the badge's dark background (5.3:1).</summary>
    internal static readonly Brush AlertBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0x4D, 0x4D)));
    static Brush Frozen(Brush b) { b.Freeze(); return b; }
    readonly DispatcherTimer timer = new();
    // Near the pointer: moved with it while shown
    readonly DispatcherTimer follow = new() { Interval = TimeSpan.FromMilliseconds(15) };
    bool nearPointer;
    MonitorInfo? monitor;
    public IntPtr Hwnd { get; }

    public LevelOsd()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Focusable = false;
        IsHitTestVisible = false;
        Title = "Ready Zoom and Record level";

        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        text.HorizontalAlignment = HorizontalAlignment.Center;
        sub.HorizontalAlignment = HorizontalAlignment.Center;
        sub.TextAlignment = TextAlignment.Center;
        stack.Children.Add(text);
        stack.Children.Add(sub);
        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xE8, 0x1C, 0x1C, 0x21)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12), Padding = new Thickness(18, 8, 18, 9), Child = stack,
        };

        Hwnd = new WindowInteropHelper(this).EnsureHandle();
        AddExStyle(Hwnd, WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
        SetDwmInt(Hwnd, DWMWA_TRANSITIONS_FORCEDISABLED, 1);
        SetWindowDisplayAffinity(Hwnd, WDA_EXCLUDEFROMCAPTURE);
        HwndSource.FromHwnd(Hwnd).AddHook(Hook);

        timer.Tick += (_, _) =>
        {
            timer.Stop();
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(300));
            fade.Completed += (_, _) => { if (Opacity < 0.05) { Hide(); follow.Stop(); LiveZoom.OsdAbove = IntPtr.Zero; } };
            BeginAnimation(OpacityProperty, fade);
        };
        follow.Tick += (_, _) => { if (IsVisible && nearPointer) Place(); else follow.Stop(); };
    }

    IntPtr Hook(IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled)
    {
        if (msg == WM_MOUSEACTIVATE) { handled = true; return new IntPtr(MA_NOACTIVATE); }
        if (msg == WM_DPICHANGED) Dispatcher.BeginInvoke(Place, DispatcherPriority.Background);
        return IntPtr.Zero;
    }

    public void ShowMessage(string big, string? small, MonitorInfo mon, double seconds = 1.1)
    {
        nearPointer = false;
        follow.Stop();
        Plain();
        Show(big, small, mon, seconds);
    }

    /// <summary>
    /// Next to the pointer, and following it while shown: above and to the left of it, where menus and tooltips don't
    /// open (below or to the right when there's no room). <paramref name="alert"/>: the capture delay's countdown, in
    /// red, the number big and the line under it bold and large ("DELAY ACTIVE").
    /// </summary>
    public void ShowNearPointer(string big, string? small, double seconds, bool alert = false)
    {
        nearPointer = true;
        if (alert)
        {
            text.Foreground = sub.Foreground = AlertBrush;
            text.FontSize = 40;
            text.FontWeight = FontWeights.Bold;
            sub.FontSize = 20;
            sub.FontWeight = FontWeights.Bold;
            sub.Margin = new Thickness(0, -2, 0, 0);
        }
        else Plain();
        Show(big, small, Monitors.FromCursor(), seconds);
        follow.Start();
    }

    // The zoom level badge's look
    void Plain()
    {
        text.Foreground = Brushes.White;
        text.FontSize = 20;
        text.FontWeight = FontWeights.SemiBold;
        sub.Foreground = SubBrush;
        sub.FontSize = 12;
        sub.FontWeight = FontWeights.Normal;
        sub.Margin = new Thickness(0, 2, 0, 0);
    }

    void Show(string big, string? small, MonitorInfo mon, double seconds)
    {
        monitor = mon;
        text.Text = big;
        sub.Text = small ?? "";
        sub.Visibility = string.IsNullOrEmpty(small) ? Visibility.Collapsed : Visibility.Visible;
        BeginAnimation(OpacityProperty, null);
        Opacity = 1;
        if (!IsVisible) Show();
        UpdateLayout();
        Place();
        LiveZoom.OsdAbove = Hwnd;
        SetWindowPos(Hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        timer.Stop();
        timer.Interval = TimeSpan.FromSeconds(seconds);
        timer.Start();
    }

    void Place()
    {
        if (monitor == null || !IsVisible) return;
        if (nearPointer) { PlaceNearPointer(); return; }
        GetWindowRect(Hwnd, out var r);
        var b = monitor.Bounds;
        int x = b.Left + (b.Width - r.Width) / 2;
        int y = b.Bottom - r.Height - (int)(90 * monitor.Scale);
        SetWindowPos(Hwnd, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
    }

    void PlaceNearPointer()
    {
        var p = Monitors.Cursor();
        var m = Monitors.FromPoint(p);
        GetWindowRect(Hwnd, out var r);
        var (x, y) = NearPointer(p, m.Bounds, r.Width, r.Height, m.Scale);
        if (x == r.Left && y == r.Top) return;
        SetWindowPos(Hwnd, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
    }

    /// <summary>
    /// Where a w × h box goes next to the pointer at <paramref name="p"/> on a screen: above and to the left of it, or
    /// below or to the right where there's no room (far enough to clear the pointer itself), always on that screen.
    /// </summary>
    internal static (int X, int Y) NearPointer(POINT p, RECT screen, int w, int h, double scale)
    {
        int gap = (int)(18 * scale), clear = (int)(30 * scale);
        int x = p.X - gap - w, y = p.Y - gap - h;
        if (x < screen.Left) x = p.X + clear;
        if (y < screen.Top) y = p.Y + clear;
        x = Math.Clamp(x, screen.Left, Math.Max(screen.Left, screen.Right - w));
        y = Math.Clamp(y, screen.Top, Math.Max(screen.Top, screen.Bottom - h));
        return (x, y);
    }

    public void HideNow()
    {
        follow.Stop();
        timer.Stop();
        BeginAnimation(OpacityProperty, null);
        Hide();
        LiveZoom.OsdAbove = IntPtr.Zero;
    }
}
