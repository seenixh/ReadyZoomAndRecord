using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using static ReadyZoom.Native;

namespace ReadyZoom;

/// <summary>The menu that opens from a left-click on the tray icon: capture, record, draw and zoom.</summary>
internal sealed class TrayMenu : Window
{
    public static TrayMenu? Current { get; private set; }
    readonly App app;
    AppSettings S => app.Settings;
    readonly ContentControl body = new();
    readonly POINT anchor;
    bool closing;

    public static void Toggle(App app, bool windowList = false)
    {
        if (Current != null) { Current.Close(); return; }
        var m = new TrayMenu(app, windowList);
        Current = m;
        m.Show();
        m.Activate();
    }

    TrayMenu(App app, bool windowList)
    {
        this.app = app;
        anchor = Monitors.Cursor();
        Title = "Ready Zoom and Record";
        ThemeMode = ThemeMode.System;
        if (app.WindowIcon != null) Icon = app.WindowIcon;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -32000;
        var frame = new Border { Child = body, Padding = new Thickness(14, 10, 14, 12), BorderThickness = new Thickness(1) };
        frame.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        Content = frame;
        if (windowList) ShowWindowList(); else ShowMain();

        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            AddExStyle(h, WS_EX_TOOLWINDOW);
            SetDwmInt(h, DWMWA_WINDOW_CORNER_PREFERENCE, 2);       // rounded corners on Windows 11
        };
        Loaded += (_, _) => Place();
        SizeChanged += (_, _) => Place();
        Deactivated += (_, _) => { if (!closing && !ComboOpen() && delayMenu?.IsOpen != true) SafeClose(); };
        // A capture delay that is on blinks once as the menu opens, so it isn't missed (not with Windows' animation effects off)
        ContentRendered += (_, _) => { if (S.CaptureDelay > 0 && SystemParameters.ClientAreaAnimation) BlinkDelay(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; SafeClose(); } };
        Closed += (_, _) => { if (Current == this) Current = null; };
    }

    bool ComboOpen() => FindCombos(body).Any(c => c.IsDropDownOpen);

    static System.Collections.Generic.IEnumerable<ComboBox> FindCombos(DependencyObject d)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is ComboBox cb) yield return cb;
            foreach (var x in FindCombos(c)) yield return x;
        }
    }

    void SafeClose()
    {
        if (closing) return;
        closing = true;
        Dispatcher.BeginInvoke(Close);
    }

    /// <summary>Above and to the left of where the tray icon was clicked, inside that screen's work area.</summary>
    void Place()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero) return;
        GetWindowRect(h, out var r);
        var m = Monitors.FromPoint(anchor);
        int x = Math.Clamp(anchor.X - r.Width + 24, m.Work.Left + 8, m.Work.Right - r.Width - 8);
        int y = anchor.Y > m.Work.Bottom - 40 || anchor.Y > m.Work.Top + m.Work.Height / 2
            ? Math.Max(m.Work.Top + 8, Math.Min(anchor.Y, m.Work.Bottom) - r.Height - 12)
            : Math.Min(anchor.Y + 12, m.Work.Bottom - r.Height - 8);
        SetWindowPos(h, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE);
    }

    /// <summary>Closes the menu, then runs the action once the menu is off the screen.</summary>
    void Do(Action a)
    {
        closing = true;
        Hide();
        Close();
        Dispatcher.BeginInvoke(() =>
        {
            try { a(); } catch (Exception ex) { Log.Error("menu action", ex); }
        }, DispatcherPriority.Background);
    }

    static string Short(string hk) { var h = Hotkey.Parse(hk); return h.IsEmpty ? "" : h.ToString(); }

    // ---- the capture delay: a button that opens a list of delays. While one is set, it's red and says so in bold
    // ("3 s delay active"), so a delay that's on isn't missed (and the countdown, next to the pointer, says what's next).

    internal static readonly int[] Delays = [0, 1, 2, 3, 5, 10];        // the same as Settings › Capture › Delay
    static string DelayText(int v) => v == 0 ? "No delay" : $"{v} s delay";
    internal static readonly Color DelayRed = Color.FromRgb(0xC4, 0x2B, 0x1C);   // white text on it reads well (5.9:1), light or dark

    Button? delayButton;
    TextBlock? delayLabel;
    ContextMenu? delayMenu;

    Button DelayButton()
    {
        delayLabel = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var chevron = new TextBlock { Text = "\uE70D", FontFamily = Kit.Glyphs, FontSize = 10, Margin = new Thickness(8, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(delayLabel);
        row.Children.Add(chevron);
        var b = new Button
        {
            Content = row, Margin = new Thickness(12, 6, 4, 0), Padding = new Thickness(10, 4, 8, 5), BorderThickness = new Thickness(1),
            Template = ChipTemplate(), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Wait before capturing (to open a menu or hover over something first)",
        };
        System.Windows.Automation.AutomationProperties.SetName(b, "Capture delay");
        var menu = new ContextMenu { PlacementTarget = b, Placement = PlacementMode.Bottom };
        foreach (int v in Delays)
        {
            var it = new MenuItem { Header = DelayText(v), Tag = v };
            it.Click += (_, _) => { S.CaptureDelay = v; app.Changed(); ShowDelay(); };
            menu.Items.Add(it);
        }
        menu.Opened += (_, _) => { foreach (MenuItem it in menu.Items) it.IsChecked = it.Tag is int v && v == S.CaptureDelay; };
        // Back to the menu after choosing (or closed by a click elsewhere, when another app came forward)
        menu.Closed += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (closing || !IsVisible || IsActive) return;
            GetWindowThreadProcessId(GetForegroundWindow(), out int pid);
            if (pid == Environment.ProcessId) Activate(); else SafeClose();
        }, DispatcherPriority.Background);
        b.Click += (_, _) => menu.IsOpen = true;
        delayButton = b;
        delayMenu = menu;
        ShowDelay();
        return b;
    }

    /// <summary>The delay as it's set: plain when there's none; red, bold and bigger ("3 s delay active") when there is.</summary>
    void ShowDelay()
    {
        if (delayButton is not { } b || delayLabel is not { } label) return;
        int v = S.CaptureDelay;
        if (v > 0)
        {
            label.Text = DelayText(v) + " active";
            b.Background = new SolidColorBrush(DelayRed);
            b.BorderBrush = new SolidColorBrush(DelayRed);
            b.Foreground = Brushes.White;
            b.FontWeight = FontWeights.Bold;
            b.FontSize = 14;
        }
        else
        {
            label.Text = DelayText(0);
            b.SetResourceReference(BackgroundProperty, "ControlFillColorDefaultBrush");
            b.SetResourceReference(BorderBrushProperty, "ControlStrokeColorDefaultBrush");
            b.SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");
            b.FontWeight = FontWeights.Normal;
            b.FontSize = 12;
        }
    }

    /// <summary>One blink of the delay button: out and back in, a moment after the menu shows.</summary>
    void BlinkDelay()
    {
        if (delayButton is not { } b) return;
        var blink = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(250) };
        blink.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        blink.KeyFrames.Add(new LinearDoubleKeyFrame(0.1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(140))));
        blink.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(320))));
        blink.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(460))));
        b.BeginAnimation(OpacityProperty, blink);
    }

    /// <summary>A rounded box that shows the button's own colors (the theme's button look would change them on hover).</summary>
    static ControlTemplate ChipTemplate()
    {
        var chrome = new FrameworkElementFactory(typeof(Border), "chrome");
        chrome.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        chrome.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        chrome.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(BorderBrushProperty));
        chrome.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(BorderThicknessProperty));
        chrome.SetValue(Border.PaddingProperty, new TemplateBindingExtension(PaddingProperty));
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        chrome.AppendChild(content);
        var t = new ControlTemplate(typeof(Button)) { VisualTree = chrome };
        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(OpacityProperty, 0.85, "chrome"));
        t.Triggers.Add(hover);
        var pressed = new Trigger { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(OpacityProperty, 0.7, "chrome"));
        t.Triggers.Add(pressed);
        return t;
    }

    Button Tile(string glyph, string text, string tip, Action a, bool enabled = true, bool accent = false, bool keepOpen = false)
    {
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        stack.Children.Add(new TextBlock { Text = glyph, FontFamily = Kit.Glyphs, FontSize = 20, HorizontalAlignment = HorizontalAlignment.Center });
        stack.Children.Add(new TextBlock { Text = text, FontSize = 12, Margin = new Thickness(0, 6, 0, 0), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 84 });
        var b = new Button
        {
            Content = stack, Width = 94, Height = 74, Margin = new Thickness(3), IsEnabled = enabled, Padding = new Thickness(4),
            ToolTip = tip, VerticalContentAlignment = VerticalAlignment.Center,
        };
        if (accent && TryFindResource("AccentButtonStyle") is Style st) b.Style = st;
        b.Click += (_, _) => { if (keepOpen) a(); else Do(a); };
        return b;
    }

    static TextBlock Section(string text)
    {
        var t = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 12, 0, 4) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        return t;
    }

    static string Tip(string what, string key) => key.Length == 0 ? what : $"{what} ({key})";

    /// <summary>An on/off setting under a group of tiles. Checked and Unchecked rather than Click, so keyboard and screen readers work too.</summary>
    CheckBox Option(string text, string tip, Func<bool> get, Action<bool> set, bool enabled = true)
    {
        var cb = new CheckBox { Content = text, IsChecked = get(), MinWidth = 0, ToolTip = tip, IsEnabled = enabled, Margin = new Thickness(0, 0, 8, 2) };
        void OnChange(object? _, RoutedEventArgs __) { set(cb.IsChecked == true); app.Changed(); }
        cb.Checked += OnChange;
        cb.Unchecked += OnChange;
        return cb;
    }

    /// <summary>Options in two columns that line up with each other, two to a row.</summary>
    static Grid Options(params CheckBox[] boxes)
    {
        var g = new Grid { Margin = new Thickness(6, 4, 0, 0), Width = 4 * 100 - 6, HorizontalAlignment = HorizontalAlignment.Left };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < boxes.Length; i++)
        {
            if (i % 2 == 0) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(boxes[i], i / 2);
            Grid.SetColumn(boxes[i], i % 2);
            g.Children.Add(boxes[i]);
        }
        return g;
    }

    void ShowMain()
    {
        var p = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(4, 0, 0, 0) };
        var close = new Button { Content = new TextBlock { Text = "", FontFamily = Kit.Glyphs, FontSize = 12 }, Padding = new Thickness(8, 5, 8, 5), ToolTip = "Close (Esc)" };
        close.Click += (_, _) => SafeClose();
        var settings = new Button { Content = new TextBlock { Text = "", FontFamily = Kit.Glyphs, FontSize = 14 }, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 0, 4, 0), ToolTip = "Settings" };
        settings.Click += (_, _) => Do(() => app.ShowSettings());
        DockPanel.SetDock(close, Dock.Right); DockPanel.SetDock(settings, Dock.Right);
        head.Children.Add(close); head.Children.Add(settings);
        var brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (app.WindowIcon != null) brand.Children.Add(new Image { Source = app.WindowIcon, Width = 20, Height = 20, Margin = new Thickness(0, 0, 8, 0) });
        brand.Children.Add(new TextBlock { Text = "Ready Zoom and Record", FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        head.Children.Add(brand);
        p.Children.Add(head);

        // Waiting for another capture (Add capture): the way back, and a reminder that a capture taken here joins it.
        if (app.AddingCount is int waiting)
        {
            var label = new StackPanel { Orientation = Orientation.Horizontal };
            label.Children.Add(new TextBlock { Text = "\uE72B", FontFamily = Kit.Glyphs, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            label.Children.Add(new TextBlock { Text = $"Back to the capture ({waiting} so far)", FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
            var back = new Button
            {
                Content = label, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 8, 0, 0),
                ToolTip = "Return to it without adding another. A capture taken below is added to it.",
            };
            if (TryFindResource("AccentButtonStyle") is Style st) back.Style = st;
            back.Click += (_, _) => Do(app.CancelAddCapture);
            back.Loaded += (_, _) => back.Focus();
            p.Children.Add(back);
        }

        // Waiting for another recording (Add recording): the way back, and a reminder that a recording started here joins it.
        if (app.AddingRecordings is int recs && !app.IsRecording)
        {
            var label = new StackPanel { Orientation = Orientation.Horizontal };
            label.Children.Add(new TextBlock { Text = "\uE72B", FontFamily = Kit.Glyphs, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            label.Children.Add(new TextBlock { Text = $"Back to the recording ({recs} so far)", FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
            var back = new Button
            {
                Content = label, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 8, 0, 0),
                ToolTip = "Return to it without adding another. A recording started below is added to it.",
            };
            if (TryFindResource("AccentButtonStyle") is Style st) back.Style = st;
            back.Click += (_, _) => Do(app.CancelAddRecording);
            back.Loaded += (_, _) => back.Focus();
            p.Children.Add(back);
        }

        // ---- capture
        var capHead = new DockPanel();
        var delay = DelayButton();
        DockPanel.SetDock(delay, Dock.Right);
        capHead.Children.Add(delay);
        capHead.Children.Add(Section("SCREEN CAPTURE"));
        p.Children.Add(capHead);
        var cap = new WrapPanel { MaxWidth = 4 * 100 };
        cap.Children.Add(Tile("", "Region", Tip("Drag an area, or click a window", Short(S.HotkeyRegion)), app.CaptureRegion, accent: true));
        cap.Children.Add(Tile("", "Full screen", Tip("The screen the mouse is on", Short(S.HotkeyFullScreen)), app.CaptureFullScreen));
        cap.Children.Add(Tile("", "Window", Tip("Click a window", Short(S.HotkeyWindow)), () => app.CaptureWindow()));
        cap.Children.Add(Tile("", "Window from list", Tip("Pick from the open windows", Short(S.HotkeyWindowList)), ShowWindowList, keepOpen: true));
        cap.Children.Add(Tile("", "Last region", Tip("The same area again", Short(S.HotkeyLastRegion)), app.CaptureLastRegion, enabled: S.LastRegion != null));
        cap.Children.Add(Tile("", "Scrolling", Tip("Scroll a window and capture all of it", Short(S.HotkeyScroll)), () => app.CaptureScrolling(false)));
        cap.Children.Add(Tile("", "Full web page", Tip("Click a page in your browser: it is scrolled from top to bottom", Short(S.HotkeyWebPage)), () => app.CaptureScrolling(true)));
        cap.Children.Add(Tile("", "Captures folder", "Open the folder your captures are saved in", () => app.OpenFolder(S.SaveFolder)));
        p.Children.Add(cap);
        p.Children.Add(Options(
            Option("Mouse pointer", "Include the mouse pointer in pictures", () => S.CaptureCursor, v => S.CaptureCursor = v),
            Option("Hide desktop icons", "Leave the icons on the desktop, and their names, out of pictures, and out of region and full-screen " +
                   "recordings. They are hidden only while the screen is read (for a recording, until it stops), then come back.",
                   () => S.HideDesktopIcons, v => S.HideDesktopIcons = v)));

        // ---- record
        p.Children.Add(Section("SCREEN RECORDING"));
        var rec = new WrapPanel { MaxWidth = 4 * 100 };
        if (app.IsRecording)
        {
            rec.Children.Add(Tile("", "Stop recording", Tip("Stop and review", Short(S.HotkeyRecord)), app.StopRecording, accent: true));
            rec.Children.Add(Tile(app.RecordingPaused ? "" : "", app.RecordingPaused ? "Resume" : "Pause", "Pause or resume", app.TogglePauseRecording));
            rec.Children.Add(Tile("", "Discard", "Stop and throw the recording away", app.DiscardRecording));
        }
        else
        {
            rec.Children.Add(Tile("", "Record region", Tip("Drag the area to record", Short(S.HotkeyRecord)), () => app.ToggleRecording(RecordKind.Region)));
            rec.Children.Add(Tile("", "Record window", Tip("Click the window to record", Short(S.HotkeyRecordWindow)), () => app.ToggleRecording(RecordKind.Window)));
            rec.Children.Add(Tile("", "Record screen", Tip("The whole screen the mouse is on", Short(S.HotkeyRecordScreen)), () => app.ToggleRecording(RecordKind.Screen)));
        }
        rec.Children.Add(Tile("", "Videos folder", "Open the folder your recordings are saved in", () => app.OpenFolder(S.VideoFolder)));
        p.Children.Add(rec);
        // These are fixed when a recording starts, so they wait while one is running.
        bool idle = !app.IsRecording;
        p.Children.Add(Options(
            Option("Computer sound", "Record everything you would hear from the speakers or headphones",
                   () => S.RecordSystemAudio, v => S.RecordSystemAudio = v, idle),
            Option("Microphone", "Record the default microphone; the countdown shows its level",
                   () => S.RecordMic, v => S.RecordMic = v, idle),
            Option("Mouse pointer", "Show the mouse pointer in recordings", () => S.RecordCursor, v => S.RecordCursor = v, idle),
            Option("Mouse clicks", "A ring where you click (yellow for the left button, blue for the right), in region and full-screen recordings",
                   () => S.RecordShowClicks, v => S.RecordShowClicks = v, idle)));

        // ---- draw and zoom
        p.Children.Add(Section("DRAW AND ZOOM"));
        var dz = new WrapPanel { MaxWidth = 4 * 100 };
        dz.Children.Add(Tile("", "Draw on screen", Tip("Draw over everything, then capture it", Short(S.HotkeyDraw)), app.ToggleDraw));
        dz.Children.Add(Tile("", "Still zoom", Tip("Freeze and zoom up to pixel level", Short(S.HotkeyStill)), app.ToggleStill));
        dz.Children.Add(Tile("", "Live zoom", Tip("Magnify the live screen", Short(S.HotkeyLive)), () => app.ToggleLive(LiveView.FullScreen)));
        dz.Children.Add(Tile("", "Lens", Tip("A magnifying lens that follows the mouse", Short(S.HotkeyLens)), () => app.ToggleLive(LiveView.Lens)));
        p.Children.Add(dz);

        var foot = new DockPanel { Margin = new Thickness(4, 10, 2, 0) };
        var exit = new Button { Content = "Exit", Padding = new Thickness(14, 4, 14, 4) };
        exit.Click += (_, _) => Do(app.ExitByUser);
        DockPanel.SetDock(exit, Dock.Right);
        foot.Children.Add(exit);
        var recentRow = new StackPanel { Orientation = Orientation.Horizontal };
        recentRow.Children.Add(new TextBlock { Text = "\uE81C", FontFamily = Kit.Glyphs, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        recentRow.Children.Add(new TextBlock { Text = "Recent", VerticalAlignment = VerticalAlignment.Center });
        var recent = new Button { Content = recentRow, Padding = new Thickness(12, 4, 14, 4), Margin = new Thickness(0, 0, 6, 0), ToolTip = "Recent captures and recordings: open, edit, copy or find them again" };
        recent.Click += (_, _) => Do(app.ShowHistory);
        DockPanel.SetDock(recent, Dock.Right);
        foot.Children.Add(recent);
        var tip = new TextBlock { Text = app.HotkeysPaused ? "Keyboard shortcuts are paused" : "Shortcuts are listed on each button", FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        tip.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        foot.Children.Add(tip);
        p.Children.Add(foot);
        body.Content = p;
    }

    void ShowWindowList()
    {
        var p = new StackPanel { Width = 400 };
        var head = new DockPanel();
        var back = new Button { Content = new TextBlock { Text = "", FontFamily = Kit.Glyphs, FontSize = 13 }, Padding = new Thickness(8, 5, 8, 5), ToolTip = "Back" };
        back.Click += (_, _) => ShowMain();
        DockPanel.SetDock(back, Dock.Left);
        head.Children.Add(back);
        head.Children.Add(new TextBlock { Text = "Capture a window", FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) });
        p.Children.Add(head);

        var lb = new ListBox { MaxHeight = 440, Margin = new Thickness(0, 10, 0, 0), BorderThickness = new Thickness(0) };
        ScrollViewer.SetHorizontalScrollBarVisibility(lb, ScrollBarVisibility.Disabled);
        foreach (var w in ScreenGrab.Windows(true))
        {
            var row = new DockPanel();
            var icon = new Image { Source = ScreenGrab.Icon(w.Hwnd), Width = 20, Height = 20, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon);
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = w.Title, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
            var sub = new TextBlock { Text = w.App + (w.Minimized ? "  ·  minimized" : ""), FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            text.Children.Add(sub);
            row.Children.Add(text);
            var item = new ListBoxItem { Content = row, Padding = new Thickness(8, 6, 8, 6), Tag = w };
            lb.Items.Add(item);
        }
        if (lb.Items.Count == 0) lb.Items.Add(new ListBoxItem { Content = "No windows to capture", IsEnabled = false });
        void Pick()
        {
            if (lb.SelectedItem is ListBoxItem { Tag: WindowInfo w }) Do(() => app.CaptureWindowFromList(w));
        }
        lb.PreviewMouseLeftButtonUp += (_, _) => Pick();
        lb.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Pick(); };
        p.Children.Add(lb);
        body.Content = p;
        Dispatcher.BeginInvoke(() => { lb.Focus(); if (lb.Items.Count > 0) lb.SelectedIndex = 0; }, DispatcherPriority.Input);
    }
}
