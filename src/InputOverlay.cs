using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using static ReadyZoom.Native;

namespace ReadyZoom;

/// <summary>
/// Shows mouse clicks (a ring where you click) and keyboard shortcuts (a caption at the bottom) over the area being
/// recorded, so they are part of the video. Unlike the recording bar, this window IS captured.
/// It listens with Raw Input only while it is open (that is, while recording): it reads, never changes or blocks, what
/// you press. Plain typing is never shown, only shortcuts (with Ctrl, Alt or Windows) and keys like Enter, Tab or the arrows,
/// so passwords and text you type don't end up in the video.
/// </summary>
internal sealed class InputOverlay : Window
{
    readonly RECT area;
    readonly bool clicks, keys;
    readonly Canvas canvas = new() { IsHitTestVisible = false };
    readonly Border caption;
    readonly TextBlock captionText = new() { FontSize = 26, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
    readonly DispatcherTimer captionTimer = new() { Interval = TimeSpan.FromSeconds(1.4) };
    readonly HashSet<int> down = new();
    HwndSource? source;
    bool registered;

    static readonly Color LeftColor = Color.FromRgb(0xFF, 0xC1, 0x07), RightColor = Color.FromRgb(0x42, 0xA5, 0xF5), MiddleColor = Color.FromRgb(0x66, 0xBB, 0x6A);

    public InputOverlay(RECT area, bool clicks, bool keys)
    {
        this.area = area;
        this.clicks = clicks;
        this.keys = keys;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Title = "Ready Zoom and Record clicks and keys";

        caption = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xD8, 0x20, 0x20, 0x24)), CornerRadius = new CornerRadius(10),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
            Padding = new Thickness(18, 8, 18, 10), Child = captionText, Opacity = 0, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 70),
        };
        var root = new Grid { IsHitTestVisible = false };
        root.Children.Add(canvas);
        root.Children.Add(caption);
        Content = root;
        captionTimer.Tick += (_, _) => { captionTimer.Stop(); caption.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(300))); };

        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            // Click-through and never focused, but (unlike the app's other floating windows) not hidden from capture.
            AddExStyle(h, WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT);
            SetDwmInt(h, DWMWA_TRANSITIONS_FORCEDISABLED, 1);
            // One pixel short of the area's height: a window covering a whole screen can make Windows think a game or
            // full-screen video is running (and hold back notifications).
            SetWindowPos(h, HWND_TOPMOST, area.Left, area.Top, area.Width, Math.Max(1, area.Height - 1), SWP_NOACTIVATE);
            source = HwndSource.FromHwnd(h);
            source.AddHook(Hook);
            Register(h, true);
        };
        Closed += (_, _) =>
        {
            if (registered) Register(IntPtr.Zero, false);
            source?.RemoveHook(Hook);
            captionTimer.Stop();
        };
    }

    void Register(IntPtr hwnd, bool on)
    {
        var list = new List<RAWINPUTDEVICE>();
        uint flags = on ? RIDEV_INPUTSINK : RIDEV_REMOVE;
        if (clicks) list.Add(new RAWINPUTDEVICE { UsagePage = 1, Usage = 2, Flags = flags, Target = on ? hwnd : IntPtr.Zero });
        if (keys) list.Add(new RAWINPUTDEVICE { UsagePage = 1, Usage = 6, Flags = flags, Target = on ? hwnd : IntPtr.Zero });
        if (list.Count == 0) return;
        bool ok = RegisterRawInputDevices(list.ToArray(), (uint)list.Count, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
        if (on) { registered = ok; if (!ok) Log.Write($"Clicks and keys: couldn't listen for input ({Marshal.GetLastWin32Error()})"); }
        else registered = false;
    }

    IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_INPUT) return IntPtr.Zero;
        try { Read(lParam); } catch (Exception ex) { Log.Error("clicks and keys", ex); }
        return IntPtr.Zero;        // DefWindowProc cleans up after WM_INPUT
    }

    void Read(IntPtr handle)
    {
        uint size = 0, header = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
        GetRawInputData(handle, RID_INPUT, IntPtr.Zero, ref size, header);
        if (size == 0 || size > 1024) return;
        IntPtr buf = Marshal.AllocHGlobal((int)size);
        try
        {
            if (GetRawInputData(handle, RID_INPUT, buf, ref size, header) != size) return;
            var head = Marshal.PtrToStructure<RAWINPUTHEADER>(buf);
            IntPtr data = buf + (int)header;
            if (head.Type == RIM_TYPEMOUSE && clicks)
            {
                ushort b = (ushort)Marshal.ReadInt16(data, 4);       // RAWMOUSE.usButtonFlags
                if ((b & 0x0001) != 0) Click(LeftColor);
                if ((b & 0x0004) != 0) Click(RightColor);
                if ((b & 0x0010) != 0) Click(MiddleColor);
            }
            else if (head.Type == RIM_TYPEKEYBOARD && keys)
            {
                ushort flags = (ushort)Marshal.ReadInt16(data, 2);   // RAWKEYBOARD.Flags
                int vk = (ushort)Marshal.ReadInt16(data, 6);          // RAWKEYBOARD.VKey
                if (vk == 0 || vk == 0xFF) return;
                bool up = (flags & 1) != 0;
                vk = Normal(vk);
                if (up) { down.Remove(vk); return; }
                down.RemoveWhere(k => k != vk && !Native.KeyDown(k));        // a release that went unseen
                if (!down.Add(vk)) return;                            // held down: shown once
                ShowKey(vk);
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    /// <summary>Left and right Shift, Ctrl and Alt as one key.</summary>
    static int Normal(int vk) => vk switch
    {
        0xA0 or 0xA1 => 0x10,
        0xA2 or 0xA3 => 0x11,
        0xA4 or 0xA5 => 0x12,
        0x5C => 0x5B,
        _ => vk,
    };

    void Click(Color color)
    {
        GetCursorPos(out var p);
        if (p.X < area.Left || p.Y < area.Top || p.X >= area.Right || p.Y >= area.Bottom) return;
        var toDip = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        var at = toDip.Transform(new Point(p.X - area.Left, p.Y - area.Top));
        const double size = 46;
        var ring = new Ellipse
        {
            Width = size, Height = size, Stroke = new SolidColorBrush(color), StrokeThickness = 4,
            Fill = new SolidColorBrush(Color.FromArgb(0x40, color.R, color.G, color.B)),
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(0.35, 0.35),
        };
        Canvas.SetLeft(ring, at.X - size / 2);
        Canvas.SetTop(ring, at.Y - size / 2);
        canvas.Children.Add(ring);
        var time = TimeSpan.FromMilliseconds(520);
        var grow = new DoubleAnimation(0.35, 1.15, time) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
        var fade = new DoubleAnimation(1, 0, time) { BeginTime = TimeSpan.FromMilliseconds(120) };
        fade.Completed += (_, _) => canvas.Children.Remove(ring);
        ((ScaleTransform)ring.RenderTransform).BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        ((ScaleTransform)ring.RenderTransform).BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        ring.BeginAnimation(OpacityProperty, fade);
    }

    void ShowKey(int vk)
    {
        if (vk is 0x10 or 0x11 or 0x12 or 0x5B) return;          // a modifier on its own: wait for the key it goes with
        // As the keyboard is now (not as remembered), so a missed release can never turn typing into "shortcuts".
        bool ctrl = Native.KeyDown(0x11), alt = Native.KeyDown(0x12), shift = Native.KeyDown(0x10), win = Native.KeyDown(0x5B) || Native.KeyDown(0x5C);
        // Only shortcuts and keys that do something; plain typing (letters, digits, Space, Shift+letter) is never shown.
        if (!ctrl && !alt && !win && !IsSpecial(vk)) return;
        var parts = new List<string>();
        if (ctrl) parts.Add("Ctrl");
        if (alt) parts.Add("Alt");
        if (shift) parts.Add("Shift");
        if (win) parts.Add("Win");
        parts.Add(KeyName(vk));
        captionText.Text = string.Join(" + ", parts);
        caption.BeginAnimation(OpacityProperty, null);
        caption.Opacity = 1;
        captionTimer.Stop();
        captionTimer.Start();
    }

    static bool IsSpecial(int vk) =>
        vk is 0x08 or 0x09 or 0x0D or 0x1B or 0x2D or 0x2E or 0x2C          // Backspace, Tab, Enter, Esc, Insert, Delete, Print Screen
        or (>= 0x21 and <= 0x28)                                            // Page Up/Down, End, Home, arrows
        or (>= 0x70 and <= 0x87);                                           // F1–F24

    static readonly Dictionary<int, string> Names = new()
    {
        [0x08] = "Backspace", [0x09] = "Tab", [0x0D] = "Enter", [0x1B] = "Esc", [0x20] = "Space", [0x21] = "Page Up", [0x22] = "Page Down",
        [0x23] = "End", [0x24] = "Home", [0x25] = "←", [0x26] = "↑", [0x27] = "→", [0x28] = "↓", [0x2C] = "Print Screen", [0x2D] = "Insert",
        [0x2E] = "Delete", [0x6A] = "Num *", [0x6B] = "Num +", [0x6D] = "Num -", [0x6E] = "Num .", [0x6F] = "Num /",
    };

    static string KeyName(int vk)
    {
        if (Names.TryGetValue(vk, out var n)) return n;
        if (vk is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A) return ((char)vk).ToString();
        if (vk is >= 0x60 and <= 0x69) return "Num " + (vk - 0x60);
        if (vk is >= 0x70 and <= 0x87) return "F" + (vk - 0x6F);
        uint ch = MapVirtualKey((uint)vk, 2) & 0x7FFF;         // MAPVK_VK_TO_CHAR: the key's character on this keyboard
        return ch > 32 ? char.ToUpperInvariant((char)ch).ToString() : $"Key {vk:X2}";
    }

    // ------------------------------------------------------------------ Raw Input

    const int WM_INPUT = 0x00FF;
    const uint RIDEV_REMOVE = 0x1, RIDEV_INPUTSINK = 0x100, RID_INPUT = 0x10000003, RIM_TYPEMOUSE = 0, RIM_TYPEKEYBOARD = 1;

    [StructLayout(LayoutKind.Sequential)]
    struct RAWINPUTDEVICE { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }

    [StructLayout(LayoutKind.Sequential)]
    struct RAWINPUTHEADER { public uint Type, Size; public IntPtr Device, WParam; }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);

    [DllImport("user32.dll")]
    static extern uint GetRawInputData(IntPtr rawInput, uint command, IntPtr data, ref uint size, uint headerSize);

    [DllImport("user32.dll")]
    static extern uint MapVirtualKey(uint code, uint mapType);
}
