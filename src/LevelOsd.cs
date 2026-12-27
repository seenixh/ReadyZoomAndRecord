using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using static ReadyZoom.Native;

namespace ReadyZoom;

/// <summary>The small zoom-level badge shown during live zoom, and the capture delay's countdown (a large box at the top of
/// the screen, or at the bottom while the pointer is near the top). Click-through, never takes focus, and kept out of the
/// magnified picture (and out of screenshots) so it is never zoomed or captured itself.</summary>
internal sealed class LevelOsd : Window
{
    readonly TextBlock text = new() { Foreground = Brushes.White, FontSize = 20, FontWeight = FontWeights.SemiBold };
    readonly TextBlock sub = new() { Foreground = SubBrush, FontSize = 12, Margin = new Thickness(0, 2, 0, 0) };
    static readonly Brush SubBrush = Frozen(new SolidColorBrush(Color.FromArgb(0xC8, 0xFF, 0xFF, 0xFF)));
    /// <summary>The capture delay's countdown: a bright red that reads well on the badge's dark background (5.3:1).</summary>
    internal static readonly Brush AlertBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0x4D, 0x4D)));
    static Brush Frozen(Brush b) { b.Freeze(); return b; }
    readonly DispatcherTimer timer = new();
    readonly Border frame;
    // The countdown box: keeps out of the pointer's way while shown
    readonly DispatcherTimer dodge = new() { Interval = TimeSpan.FromMilliseconds(15) };
    bool countdown, atBottom;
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
        Content = frame = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xE8, 0x1C, 0x1C, 0x21)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
            Child = stack,
        };

        Badge();

        Hwnd = new WindowInteropHelper(this).EnsureHandle();
        AddExStyle(Hwnd, WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
        SetDwmInt(Hwnd, DWMWA_TRANSITIONS_FORCEDISABLED, 1);
        SetWindowDisplayAffinity(Hwnd, WDA_EXCLUDEFROMCAPTURE);
        HwndSource.FromHwnd(Hwnd).AddHook(Hook);

        timer.Tick += (_, _) =>
        {
            timer.Stop();
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(300));
            fade.Completed += (_, _) => { if (Opacity < 0.05) { Hide(); dodge.Stop(); LiveZoom.OsdAbove = IntPtr.Zero; } };
            BeginAnimation(OpacityProperty, fade);
        };
        dodge.Tick += (_, _) => { if (IsVisible && countdown) Place(); else dodge.Stop(); };
    }

    IntPtr Hook(IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled)
    {
        if (msg == WM_MOUSEACTIVATE) { handled = true; return new IntPtr(MA_NOACTIVATE); }
        if (msg == WM_DPICHANGED) Dispatcher.BeginInvoke(Place, DispatcherPriority.Background);
        return IntPtr.Zero;
    }

    public void ShowMessage(string big, string? small, MonitorInfo mon, double seconds = 1.1)
    {
        countdown = false;
        dodge.Stop();
        Badge();
        Show(big, small, mon, seconds);
    }

    /// <summary>
    /// The capture delay's countdown: a large box at the top center of the screen the pointer is on, the seconds very big
    /// and the line under them bold, both red. When the pointer comes toward it, it moves to the bottom center (and back
    /// up when the pointer comes there). <paramref name="alert"/> false: a last word in white ("Canceled").
    /// </summary>
    public void ShowCountdown(string big, string small, double seconds, bool alert = true)
    {
        if (!countdown || !IsVisible) atBottom = false;          // each countdown starts at the top
        countdown = true;
        text.Foreground = alert ? AlertBrush : Brushes.White;
        sub.Foreground = alert ? AlertBrush : SubBrush;
        text.FontSize = alert ? 170 : 64;
        text.FontWeight = sub.FontWeight = FontWeights.Bold;
        sub.FontSize = alert ? 46 : 28;
        sub.Margin = new Thickness(0, alert ? -14 : 4, 0, 0);
        frame.Padding = new Thickness(64, alert ? 2 : 34, 64, alert ? 32 : 40);
        frame.CornerRadius = new CornerRadius(24);
        Show(big, small, Monitors.FromCursor(), seconds);
        dodge.Start();
    }

    // The zoom level badge's look
    void Badge()
    {
        text.Foreground = Brushes.White;
        text.FontSize = 20;
        text.FontWeight = FontWeights.SemiBold;
        sub.Foreground = SubBrush;
        sub.FontSize = 12;
        sub.FontWeight = FontWeights.Normal;
        sub.Margin = new Thickness(0, 2, 0, 0);
        frame.Padding = new Thickness(18, 8, 18, 9);
        frame.CornerRadius = new CornerRadius(12);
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
        if (countdown) { PlaceCountdown(); return; }
        GetWindowRect(Hwnd, out var r);
        var b = monitor.Bounds;
        int x = b.Left + (b.Width - r.Width) / 2;
        int y = b.Bottom - r.Height - (int)(90 * monitor.Scale);
        SetWindowPos(Hwnd, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
    }

    void PlaceCountdown()
    {
        var p = Monitors.Cursor();
        var m = Monitors.FromPoint(p);
        if (m.Handle != monitor!.Handle) { monitor = m; atBottom = false; }       // it goes along to the screen being used
        GetWindowRect(Hwnd, out var r);
        (int x, int y, atBottom) = CountdownPlace(p, m.Work, r.Width, r.Height, m.Scale, atBottom);
        if (x == r.Left && y == r.Top) return;
        SetWindowPos(Hwnd, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
    }

    /// <summary>
    /// Where the w × h countdown box goes on a screen (without the taskbar): its top center, or its bottom center. It
    /// changes sides when the pointer at <paramref name="p"/> comes near it, as long as the other side is farther away
    /// from the pointer (on a low screen both can be near, and it mustn't jump back and forth).
    /// </summary>
    internal static (int X, int Y, bool Bottom) CountdownPlace(POINT p, RECT screen, int w, int h, double scale, bool bottom)
    {
        int edge = (int)(36 * scale), near = (int)(170 * scale);
        int x = screen.Left + (screen.Width - w) / 2;
        int top = screen.Top + edge, low = Math.Max(top, screen.Bottom - edge - h);
        double Away(int y)
        {
            double dx = Math.Max(0, Math.Max(x - p.X, p.X - (x + w))), dy = Math.Max(0, Math.Max(y - p.Y, p.Y - (y + h)));
            return Math.Sqrt(dx * dx + dy * dy);
        }
        double here = Away(bottom ? low : top), there = Away(bottom ? top : low);
        if (here < near && there > here) bottom = !bottom;
        return (x, bottom ? low : top, bottom);
    }

    public void HideNow()
    {
        dodge.Stop();
        countdown = false;
        timer.Stop();
        BeginAnimation(OpacityProperty, null);
        Hide();
        LiveZoom.OsdAbove = IntPtr.Zero;
    }
}
