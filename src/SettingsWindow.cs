using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ReadyZoom;

/// <summary>The main window: every option, applied (and saved) the moment it changes.</summary>
internal sealed class SettingsWindow : Window
{
    readonly App app;
    AppSettings S => app.Settings;
    readonly ListBox nav = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    readonly ScrollViewer scroller = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    readonly List<(string name, string glyph, Func<FrameworkElement> build)> pages;
    readonly List<Action> hotkeyRefreshers = new();
    readonly Button tryLive;

    public static string Version =>
        Assembly.GetExecutingAssembly().GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "1.0";

    public SettingsWindow(App app)
    {
        this.app = app;
        Title = "Ready Zoom and Record";
        Width = 940; Height = 700; MinWidth = 760; MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ThemeMode = ThemeMode.System;
        if (app.WindowIcon != null) Icon = app.WindowIcon;

        pages = new()
        {
            ("Still zoom", "", BuildStill),
            ("Live zoom", "", BuildLive),
            ("Capture", "", BuildCapture),
            ("Recording", "", BuildRecording),
            ("Shortcuts", "", BuildShortcuts),
            ("Graphics", "", BuildGraphics),
            ("General", "", BuildGeneral),
            ("Updates", "", BuildUpdates),
            ("About", "", BuildAbout),
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // ---- left: brand, navigation, exit
        var left = new DockPanel { Margin = new Thickness(12, 16, 8, 16), LastChildFill = true };
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 0, 20) };
        if (app.WindowIcon != null) brand.Children.Add(new Image { Source = app.WindowIcon, Width = 32, Height = 32, Margin = new Thickness(0, 0, 10, 0) });
        var brandText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        brandText.Children.Add(new TextBlock { Text = "Ready Zoom and Record", FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxWidth = 150 });
        brandText.Children.Add(Secondary(new TextBlock { Text = "Version " + Version, FontSize = 12 }));
        brand.Children.Add(brandText);
        DockPanel.SetDock(brand, Dock.Top);
        left.Children.Add(brand);

        var exit = new Button { Content = "Exit Ready Zoom and Record", HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(6, 12, 6, 0) };
        exit.Click += (_, _) => app.ExitApp();
        DockPanel.SetDock(exit, Dock.Bottom);
        left.Children.Add(exit);

        foreach (var (name, glyph, _) in pages)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock
            {
                Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 16,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0),
            });
            row.Children.Add(new TextBlock { Text = name, FontSize = 14, VerticalAlignment = VerticalAlignment.Center });
            nav.Items.Add(new ListBoxItem { Content = row, Padding = new Thickness(10, 8, 10, 8) });
        }
        nav.SelectionChanged += (_, _) => ShowPage();
        left.Children.Add(nav);
        grid.Children.Add(left);

        // ---- right: page and the try-it bar
        var right = new Grid();
        right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        right.Children.Add(scroller);
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(24, 10, 28, 16) };
        var tryStill = new Button { Content = "Try still zoom", Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(16, 6, 16, 6) };
        tryStill.Click += (_, _) => app.ToggleStill();
        tryLive = new Button { Content = "Try live zoom", Padding = new Thickness(16, 6, 16, 6) };
        if (TryFindResource("AccentButtonStyle") is Style accent) tryLive.Style = accent;
        tryLive.Click += (_, _) => app.ToggleLive(LiveView.FullScreen);
        bar.Children.Add(tryStill);
        bar.Children.Add(tryLive);
        Grid.SetRow(bar, 1);
        right.Children.Add(bar);
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        Content = grid;

        app.HotkeysChanged += RefreshHotkeys;
        app.LiveStateChanged += RefreshLiveButton;
        app.UpdateFound += UpdateFound;
        Closed += (_, _) => { app.HotkeysChanged -= RefreshHotkeys; app.LiveStateChanged -= RefreshLiveButton; app.UpdateFound -= UpdateFound; };
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized && S.MinimizeToTray)
            {
                Hide();
                WindowState = WindowState.Normal;
                app.TrayTip();
            }
        };
        Closing += OnClosing;
        nav.SelectedIndex = 0;
        RefreshLiveButton();
    }

    void OnClosing(object? sender, CancelEventArgs e)
    {
        if (app.Exiting) return;
        if (S.CloseToTray)
        {
            e.Cancel = true;
            Hide();
            app.TrayTip();
        }
        else Dispatcher.BeginInvoke(app.ExitApp);
    }

    /// <summary>Opens a page by name ("Capture", "Shortcuts", …).</summary>
    public void GoTo(string page)
    {
        int i = pages.FindIndex(p => p.name.Equals(page, StringComparison.OrdinalIgnoreCase));
        if (i >= 0) nav.SelectedIndex = i;
    }

    /// <summary>The Updates page's refresh, while it is the page shown.</summary>
    Action? onUpdateFound;
    void UpdateFound() => onUpdateFound?.Invoke();

    void ShowPage()
    {
        hotkeyRefreshers.Clear();
        onUpdateFound = null;
        int i = Math.Max(0, nav.SelectedIndex);
        scroller.Content = pages[i].build();
        scroller.ScrollToTop();
    }

    void RefreshHotkeys() { foreach (var r in hotkeyRefreshers) r(); }

    void RefreshLiveButton() =>
        tryLive.Content = LiveZoom.Active is { Stopping: false } ? "Stop live zoom" : "Try live zoom";

    // ------------------------------------------------------------------ building blocks

    static T Secondary<T>(T t) where T : FrameworkElement
    {
        t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        return t;
    }

    static StackPanel Page(string title, string intro)
    {
        var p = new StackPanel { Margin = new Thickness(28, 20, 28, 12), MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Left };
        p.Children.Add(new TextBlock { Text = title, FontSize = 28, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        p.Children.Add(Secondary(new TextBlock { Text = intro, FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 18) }));
        return p;
    }

    static TextBlock Heading(string text) =>
        new() { Text = text, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 6, 0, 8) };

    static Border Card(params FrameworkElement[] rows)
    {
        var stack = new StackPanel();
        for (int i = 0; i < rows.Length; i++)
        {
            if (i > 0)
            {
                var line = new Border { Height = 1 };
                line.SetResourceReference(Border.BackgroundProperty, "CardStrokeColorDefaultBrush");
                stack.Children.Add(line);
            }
            stack.Children.Add(rows[i]);
        }
        var card = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 18), Child = stack };
        card.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        return card;
    }

    static FrameworkElement Row(string title, string? desc, UIElement? control, TextBlock? note = null)
    {
        var g = new Grid { Margin = new Thickness(16, 12, 16, 12) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = title, FontSize = 14, TextWrapping = TextWrapping.Wrap });
        if (!string.IsNullOrEmpty(desc))
            text.Children.Add(Secondary(new TextBlock { Text = desc, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) }));
        if (note != null) text.Children.Add(note);
        g.Children.Add(text);
        if (control != null)
        {
            if (control is FrameworkElement fe) { fe.VerticalAlignment = VerticalAlignment.Center; fe.Margin = new Thickness(24, 0, 0, 0); }
            Grid.SetColumn(control, 1);
            g.Children.Add(control);
        }
        return g;
    }

    FrameworkElement Toggle(string title, string? desc, Func<bool> get, Action<bool> set, Action? after = null)
    {
        var cb = new CheckBox { IsChecked = get(), MinWidth = 0, Content = null };
        cb.Click += (_, _) => { set(cb.IsChecked == true); (after ?? app.Changed)(); };
        return Row(title, desc, cb);
    }

    FrameworkElement SliderRow(string title, string? desc, double min, double max, double step, Func<double> get, Action<double> set,
                               Func<double, string> format, out Slider slider, Action? after = null)
    {
        var sl = new Slider
        {
            Minimum = min, Maximum = max, Value = get(), TickFrequency = step, IsSnapToTickEnabled = true,
            SmallChange = step, LargeChange = step * 4, Width = 220, VerticalAlignment = VerticalAlignment.Center,
        };
        var value = new TextBlock { Text = format(sl.Value), MinWidth = 64, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, FontSize = 14 };
        sl.ValueChanged += (_, _) =>
        {
            set(sl.Value);
            value.Text = format(sl.Value);
            (after ?? app.Changed)();
        };
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(sl);
        panel.Children.Add(value);
        slider = sl;
        return Row(title, desc, panel);
    }

    FrameworkElement Combo<T>(string title, string? desc, (T value, string label)[] items, Func<T> get, Action<T> set,
                              Action? after = null, TextBlock? note = null) where T : notnull
    {
        var cb = new ComboBox { Width = 260 };
        foreach (var (v, label) in items)
        {
            var item = new ComboBoxItem { Content = label, Tag = v };
            cb.Items.Add(item);
            if (EqualityComparer<T>.Default.Equals(v, get())) cb.SelectedItem = item;
        }
        cb.SelectionChanged += (_, _) =>
        {
            if (cb.SelectedItem is ComboBoxItem { Tag: T v }) { set(v); (after ?? app.Changed)(); }
        };
        return Row(title, desc, cb, note);
    }

    static string X(double v) => $"{v:0.00}×";

    static TextBlock Note(string text = "")
    {
        var t = new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCautionBrush");
        t.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        return t;
    }

    static void SetNote(TextBlock t, string? text)
    {
        t.Text = text ?? "";
        t.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    static string Key(string hk) { var h = Hotkey.Parse(hk); return h.IsEmpty ? "(no shortcut)" : h.ToString(); }

    // ------------------------------------------------------------------ pages

    FrameworkElement BuildStill()
    {
        var p = Page("Still zoom", $"Mode 1. Freezes the screen under the mouse so you can zoom into the picture, look around by moving the mouse, and draw on it. Shortcut: {Key(S.HotkeyStill)}.");
        Slider start = null!;
        var maxRow = SliderRow("Maximum zoom", "How far the wheel can zoom in. All the way right is pixel level (16×): every screen pixel becomes a clear block, with a grid from 8×.",
            AppSettings.MinZoom, AppSettings.StillCeiling, 0.5,
            () => S.StillMaxZoom, v => { S.StillMaxZoom = v; if (start != null) { start.Maximum = v; if (start.Value > v) start.Value = v; } },
            v => v >= AppSettings.StillCeiling - 0.01 ? "16× pixels" : X(v), out _);
        var startRow = SliderRow("Starting zoom", "The zoom level still zoom opens at.", AppSettings.MinZoom, S.StillMaxZoom, 0.25,
            () => S.StillStartZoom, v => S.StillStartZoom = v, X, out start);
        p.Children.Add(Card(maxRow, startRow,
            SliderRow("Zoom step", "How far each wheel notch or + / − key zooms near 2×. Steps grow as you zoom further, so pixel level is a few notches away.", 0.05, 1.0, 0.05, () => S.StillZoomStep, v => S.StillZoomStep = v, X, out _)));

        p.Children.Add(Card(
            Toggle("Smooth zoomed picture", "Up to 4×. Beyond that pixels are always shown as crisp blocks. Off: crisp at every zoom.", () => S.StillSmooth, v => S.StillSmooth = v),
            Toggle("Pixel grid at high zoom", "Thin lines between pixels from 8× on.", () => S.StillPixelGrid, v => S.StillPixelGrid = v),
            Toggle("Animate zooming", "Glide between zoom levels instead of jumping.", () => S.StillAnimate, v => S.StillAnimate = v),
            Toggle("Show the drawing toolbar", "Pen, highlighter, shapes, colors, undo, copy and save. Tab hides or shows it while zoomed.", () => S.StillToolbar, v => S.StillToolbar = v),
            Toggle("Keep the mouse on the zoomed screen", "Stops the pointer wandering onto another monitor while zoomed.", () => S.StillConfineCursor, v => S.StillConfineCursor = v),
            Toggle("Show a tip when still zoom opens", null, () => S.StillTips, v => S.StillTips = v)));

        var folder = new TextBlock { Text = S.SaveFolder, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        Secondary(folder);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        var change = new Button { Content = "Change…", Margin = new Thickness(0, 0, 8, 0) };
        change.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Folder for saved zooms", InitialDirectory = Directory.Exists(S.SaveFolder) ? S.SaveFolder : null };
            if (dlg.ShowDialog(this) == true) { S.SaveFolder = dlg.FolderName; folder.Text = S.SaveFolder; app.Changed(); }
        };
        var open = new Button { Content = "Open" };
        open.Click += (_, _) => OpenFolder(S.SaveFolder);
        buttons.Children.Add(change);
        buttons.Children.Add(open);
        p.Children.Add(Card(Row("Saved pictures folder", "Ctrl+S in still zoom saves the zoomed view (with your drawings) here, as do screen captures.", buttons, folder)));

        p.Children.Add(Heading("While still zoom is open"));
        p.Children.Add(Card(KeyTable(new[]
        {
            ("Wheel  ·  + −", "Zoom in or out"), ("Move the mouse", "Look around"), ("Left drag", "Draw"),
            ("P H L A R O E", "Pen, highlighter, line, arrow, rectangle, ellipse, eraser"), ("1 – 8", "Colors"),
            ("Ctrl+Z  ·  Delete", "Undo  ·  erase all"), ("Ctrl+C  ·  Ctrl+S", "Copy  ·  save the view"),
            ("Space  ·  right-click", "Lock or unlock panning"), ("F1", "All keys"), ("Esc", "Exit"),
        })));
        return p;
    }

    FrameworkElement BuildLive()
    {
        var p = Page("Live zoom", $"Mode 2. Magnifies the live screen around the mouse while everything keeps working: click, type and scroll as usual. Full screen: {Key(S.HotkeyLive)}. Lens that follows the mouse: {Key(S.HotkeyLens)}.");
        p.Children.Add(Card(
            SliderRow("Starting zoom", "From 1.5× to 3×.", AppSettings.MinZoom, AppSettings.LiveCeiling, 0.25, () => S.LiveStartZoom, v => S.LiveStartZoom = v, X, out _),
            Toggle("Remember the last zoom level", "Start where you left off next time.", () => S.LiveRemember, v => S.LiveRemember = v),
            SliderRow("Zoom step", "How far each wheel notch or zoom shortcut changes the level.", 0.05, 0.5, 0.05, () => S.LiveZoomStep, v => S.LiveZoomStep = v, X, out _),
            Combo("Zoom with the mouse wheel", "Hold these keys and turn the wheel while live zoom is on.",
                new[] { (WheelModifier.CtrlAlt, "Ctrl + Alt + wheel"), (WheelModifier.CtrlShift, "Ctrl + Shift + wheel"), (WheelModifier.Ctrl, "Ctrl + wheel"), (WheelModifier.Off, "Off") },
                () => S.LiveWheel, v => S.LiveWheel = v),
            Toggle("Esc stops live zoom", "While live zoom is on, Esc goes to Ready Zoom and Record instead of the app you are using.", () => S.LiveEscExits, v => S.LiveEscExits = v)));

        p.Children.Add(Heading("Lens"));
        p.Children.Add(Card(
            SliderRow("Lens width", null, 200, 1600, 20, () => S.LensWidth, v => S.LensWidth = (int)v, v => $"{v:0} px", out _),
            SliderRow("Lens height", null, 120, 1000, 20, () => S.LensHeight, v => S.LensHeight = (int)v, v => $"{v:0} px", out _),
            Combo("Lens shape", null, new[] { (LensShape.Rectangle, "Rectangle"), (LensShape.Circle, "Oval") }, () => S.LensShape, v => S.LensShape = v)));

        p.Children.Add(Heading("Look"));
        p.Children.Add(Card(
            Toggle("Smooth zoomed picture", "Off shows crisp, blocky pixels.", () => S.LiveSmooth, v => S.LiveSmooth = v),
            Toggle("Animate zooming", "Glide in and out instead of jumping.", () => S.LiveAnimate, v => S.LiveAnimate = v),
            Combo("Color filter", "Inverted colors can make text easier to read. Grayscale needs the GPU renderer.",
                new[] { (ColorFilter.None, "None"), (ColorFilter.Inverted, "Inverted colors"), (ColorFilter.Grayscale, "Grayscale") },
                () => S.LiveFilter, v => S.LiveFilter = v),
            Toggle("Follow the mouse to other monitors", "Full-screen live zoom moves to whichever monitor the mouse is on.", () => S.LiveFollowMonitors, v => S.LiveFollowMonitors = v),
            Toggle("Show the zoom level when it changes", null, () => S.LiveShowLevel, v => S.LiveShowLevel = v)));
        p.Children.Add(Secondary(new TextBlock
        {
            Text = "Changes apply the next time live zoom starts.", FontSize = 12, Margin = new Thickness(2, -8, 0, 12),
        }));
        return p;
    }

    FrameworkElement FolderRow(string title, string desc, Func<string> get, Action<string> set)
    {
        var folder = Secondary(new TextBlock { Text = get(), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        var change = new Button { Content = "Change…", Margin = new Thickness(0, 0, 8, 0) };
        change.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = title, InitialDirectory = Directory.Exists(get()) ? get() : null };
            if (dlg.ShowDialog(this) == true) { set(dlg.FolderName); folder.Text = get(); app.Changed(); }
        };
        var open = new Button { Content = "Open" };
        open.Click += (_, _) => OpenFolder(get());
        buttons.Children.Add(change);
        buttons.Children.Add(open);
        return Row(title, desc, buttons, folder);
    }

    FrameworkElement BuildCapture()
    {
        var p = Page("Screen capture", $"Click the tray icon (or press {Key(S.HotkeyCaptureMenu)}) for every kind of capture. Afterwards a menu offers save, save as, copy, print, draw on it, open in another app, copy the text and pin to screen.");

        var pattern = new TextBox { Text = S.FileNamePattern, Width = 260 };
        var preview = Secondary(new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        void UpdatePreview() => preview.Text = "Example: " + Output.MakeName(S.FileNamePattern, "Region", "Notepad", Output.Extension(S.CaptureFormat)) +
                                               "   ·   {date} {time} {type} {window} {computer}";
        pattern.TextChanged += (_, _) => { S.FileNamePattern = pattern.Text; UpdatePreview(); app.Changed(); };
        UpdatePreview();

        p.Children.Add(Heading("Saving"));
        p.Children.Add(Card(
            FolderRow("Captures folder", "Save puts pictures here (still zoom's Ctrl+S too).", () => S.SaveFolder, v => S.SaveFolder = v),
            Combo("File type", "PNG keeps every pixel exact; JPEG makes smaller files for photos.",
                new[] { (ImageFormat.Png, "PNG"), (ImageFormat.Jpeg, "JPEG"), (ImageFormat.Bmp, "BMP"), (ImageFormat.Tiff, "TIFF"), (ImageFormat.Gif, "GIF") },
                () => S.CaptureFormat, v => S.CaptureFormat = v, () => { app.Changed(); UpdatePreview(); }),
            SliderRow("JPEG quality", "Only used for JPEG files.", 30, 100, 1, () => S.JpegQuality, v => S.JpegQuality = (int)v, v => $"{v:0}", out _),
            Row("Keep files under", "Bigger pictures are made to fit at full size first (lower JPEG quality, down to 40, or 256 colours for PNG, TIFF, BMP and GIF), and only made smaller when that isn't enough. Copy and Open in always use the full picture.",
                PictureLimit()),
            Row("File name", null, pattern, preview),
            Combo("After a capture", "What happens as soon as a picture is taken.",
                new[] { (AfterCapture.ShowMenu, "Show the save menu"), (AfterCapture.Save, "Save it right away"), (AfterCapture.Copy, "Copy it to the clipboard"), (AfterCapture.SaveAndCopy, "Save and copy") },
                () => S.AfterCapture, v => S.AfterCapture = v)));

        p.Children.Add(Heading("Taking pictures"));
        p.Children.Add(Card(
            Toggle("Include the mouse pointer", null, () => S.CaptureCursor, v => S.CaptureCursor = v),
            Toggle("Magnifier while selecting", "A close-up of the pixels under the pointer, with its position and color.", () => S.CaptureMagnifier, v => S.CaptureMagnifier = v),
            Combo("Delay", "Wait before capturing, to open a menu or hover over something first.",
                new[] { (0, "No delay"), (3, "3 seconds"), (5, "5 seconds"), (10, "10 seconds") }, () => S.CaptureDelay, v => S.CaptureDelay = v),
            Toggle("Scrolling capture starts from the top", "Scrolls back to the top before capturing (always on for full web pages).", () => S.ScrollToTopFirst, v => S.ScrollToTopFirst = v),
            SliderRow("Longest scrolling capture", "Stops when the picture gets this tall.", 5000, 60000, 1000, () => S.ScrollMaxHeight, v => S.ScrollMaxHeight = (int)v, v => $"{v:N0} px", out _)));

        p.Children.Add(Heading("Open in"));
        var appsCard = new StackPanel();
        void FillApps()
        {
            appsCard.Children.Clear();
            var rows = new List<FrameworkElement>();
            foreach (var e in EditorApps.DetectAll(S))
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                var show = new CheckBox { IsChecked = !S.HiddenEditors.Contains(e.Name, StringComparer.OrdinalIgnoreCase), MinWidth = 0, ToolTip = "Show in the Open in menu", VerticalAlignment = VerticalAlignment.Center };
                var entry = e;
                show.Click += (_, _) =>
                {
                    S.HiddenEditors.RemoveAll(h => h.Equals(entry.Name, StringComparison.OrdinalIgnoreCase));
                    if (show.IsChecked != true) S.HiddenEditors.Add(entry.Name);
                    app.Changed();
                };
                row.Children.Add(show);
                if (e.Custom)
                {
                    var remove = new Button { Content = "Remove", Margin = new Thickness(8, 0, 0, 0) };
                    remove.Click += (_, _) => { S.CustomEditors.RemoveAll(c => c.Path.Equals(entry.Exe, StringComparison.OrdinalIgnoreCase)); app.Changed(); FillApps(); };
                    row.Children.Add(remove);
                }
                string kind = e.Custom ? "Added by you" : e.KnownEditor ? "Picture editor found on this PC" : "Offered by Windows for PNG files";
                var r = Row(e.Name, kind + (e.Exe != null ? "  ·  " + e.Exe : ""), row);
                if (e.Icon != null && r is Grid g && g.Children[0] is StackPanel sp)
                {
                    var head = new StackPanel { Orientation = Orientation.Horizontal };
                    var title = (TextBlock)sp.Children[0];
                    sp.Children.RemoveAt(0);
                    head.Children.Add(new Image { Source = e.Icon, Width = 16, Height = 16, Margin = new Thickness(0, 0, 8, 0) });
                    head.Children.Add(title);
                    sp.Children.Insert(0, head);
                }
                rows.Add(r);
            }
            var add = new Button { Content = "Add an app…" };
            add.Click += (_, _) =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Choose a picture editor", Filter = "Programs|*.exe", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) };
                if (dlg.ShowDialog(this) != true) return;
                EditorApps.AddCustom(S, dlg.FileName);
                app.Changed();
                FillApps();
            };
            rows.Add(Row("Add your own", "Any program that opens pictures. Ticked apps appear in the Open in menu after a capture.", add));
            appsCard.Children.Add(Card(rows.ToArray()));
        }
        FillApps();
        p.Children.Add(appsCard);
        return p;
    }

    SizeLimitBox PictureLimit()
    {
        var box = new SizeLimitBox(SizeLimitBox.PicturePresetsKB, S.CaptureMaxKB, false, 10);
        box.Changed += v => { S.CaptureMaxKB = v; app.Changed(); };
        return box;
    }

    SizeLimitBox VideoLimit()
    {
        var box = new SizeLimitBox(SizeLimitBox.VideoPresetsMB, S.VideoMaxMB, true, 0.5);
        box.Changed += v => { S.VideoMaxMB = v; app.Changed(); };
        return box;
    }

    FrameworkElement BuildRecording()
    {
        var p = Page("Screen recording", $"Records a region ({Key(S.HotkeyRecord)}), a window or the whole screen to MP4 at the screen's full resolution, encoded by the graphics card. Press the same shortcut again, or Stop on the recording bar, to finish; then you can watch it, trim it and save it.");
        p.Children.Add(Card(
            FolderRow("Videos folder", "Save puts recordings here.", () => S.VideoFolder, v => S.VideoFolder = v),
            Combo("Frame rate", "60 is smoothest for scrolling and games; 30 makes smaller files.",
                new[] { (60, "60 frames per second"), (30, "30 frames per second") }, () => S.RecordFps, v => S.RecordFps = v),
            Combo("Quality", "Higher quality makes bigger files. At 1920 × 1080 and 60 fps: about 9, 15 or 27 Mbit/s.",
                new[] { (RecordQuality.Standard, "Standard"), (RecordQuality.High, "High"), (RecordQuality.Maximum, "Maximum") }, () => S.RecordQuality, v => S.RecordQuality = v),
            Row("Keep saved videos under", "For upload limits (Discord, email…). Bigger recordings are re-encoded to fit: lower bit rate and frame rate (down to 15 fps) first, a smaller picture only when that isn't enough.",
                VideoLimit())));
        p.Children.Add(Card(
            Toggle("Record the computer's sound", "Everything you would hear from the speakers or headphones.", () => S.RecordSystemAudio, v => S.RecordSystemAudio = v),
            Toggle("Record the microphone", "The default microphone in Windows sound settings.", () => S.RecordMic, v => S.RecordMic = v),
            Toggle("Show the mouse pointer", null, () => S.RecordCursor, v => S.RecordCursor = v),
            Toggle("Count down 3, 2, 1 before recording", "Esc during the countdown cancels.", () => S.RecordCountdown, v => S.RecordCountdown = v),
            Toggle("Open the recording to watch, trim and save", "Off: recordings are saved to the videos folder straight away.", () => S.RecordShowEditor, v => S.RecordShowEditor = v)));

        p.Children.Add(Heading("GIF and WebM"));
        var ffText = Secondary(new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        void UpdateFf()
        {
            string? ff = Ffmpeg.Find(S);
            ffText.Text = ff == null
                ? "Not found. Install it (for example: winget install Gyan.FFmpeg) or choose ffmpeg.exe."
                : (string.IsNullOrWhiteSpace(S.FfmpegPath) ? "Found: " : "Chosen: ") + ff;
        }
        UpdateFf();
        var ffButtons = new StackPanel { Orientation = Orientation.Horizontal };
        var choose = new Button { Content = "Choose…", Margin = new Thickness(0, 0, 8, 0) };
        choose.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Where is ffmpeg.exe?", Filter = "ffmpeg|ffmpeg.exe|Programs|*.exe" };
            if (dlg.ShowDialog(this) != true) return;
            S.FfmpegPath = dlg.FileName; app.Changed(); UpdateFf();
        };
        var auto = new Button { Content = "Find it myself" };
        auto.ToolTip = "Forget the chosen file and look for ffmpeg automatically";
        auto.Click += (_, _) => { S.FfmpegPath = ""; app.Changed(); UpdateFf(); };
        ffButtons.Children.Add(choose);
        ffButtons.Children.Add(auto);
        p.Children.Add(Card(
            Row("Animated GIF", "Built in. In the recording window, GIF / WebM ▾ › Animated GIF: frame rate, width, colours, dithering, speed, looping and a file size limit.", null),
            Row("WebM video", "Uses the free ffmpeg tool (Windows has no WebM encoder): resolution, quality or bit rate, file size limit, frame rate, sound, VP9 or VP8, speed, and Intel GPU encoding.", null),
            Row("ffmpeg", null, ffButtons, ffText)));
        p.Children.Add(Secondary(new TextBlock { Text = "Your last GIF and WebM choices are remembered. Both save the part between the trim handles.", FontSize = 12, Margin = new Thickness(2, -8, 0, 12), TextWrapping = TextWrapping.Wrap }));
        return p;
    }

    FrameworkElement BuildShortcuts()
    {
        var p = Page("Keyboard shortcuts", "These work everywhere in Windows. Click a box, then press the keys you want (use Ctrl, Alt, Shift or Win with a key; F1–F24 also work on their own). Backspace clears a shortcut, Esc cancels.");
        p.Children.Add(Heading("Zoom"));
        p.Children.Add(Card(
            HotkeyRow("Still zoom (mode 1)", "Freeze and zoom the screen. Press again to close.", nameof(S.HotkeyStill), () => S.HotkeyStill, v => S.HotkeyStill = v),
            HotkeyRow("Live zoom, full screen (mode 2)", "Press again to stop.", nameof(S.HotkeyLive), () => S.HotkeyLive, v => S.HotkeyLive = v),
            HotkeyRow("Live zoom, lens", "A magnifying lens that follows the mouse. Press again to stop.", nameof(S.HotkeyLens), () => S.HotkeyLens, v => S.HotkeyLens = v),
            HotkeyRow("Zoom in", "In whichever zoom is open. With nothing open it starts live zoom.", nameof(S.HotkeyZoomIn), () => S.HotkeyZoomIn, v => S.HotkeyZoomIn = v),
            HotkeyRow("Zoom out", "In whichever zoom is open.", nameof(S.HotkeyZoomOut), () => S.HotkeyZoomOut, v => S.HotkeyZoomOut = v)));

        p.Children.Add(Heading("Screen capture"));
        p.Children.Add(Card(
            HotkeyRow("Capture menu", "The same menu as clicking the tray icon.", nameof(S.HotkeyCaptureMenu), () => S.HotkeyCaptureMenu, v => S.HotkeyCaptureMenu = v),
            HotkeyRow("Region", "Drag an area, or click a window to take all of it.", nameof(S.HotkeyRegion), () => S.HotkeyRegion, v => S.HotkeyRegion = v),
            HotkeyRow("Full screen", "The screen the mouse is on.", nameof(S.HotkeyFullScreen), () => S.HotkeyFullScreen, v => S.HotkeyFullScreen = v),
            HotkeyRow("Window", "Click a window.", nameof(S.HotkeyWindow), () => S.HotkeyWindow, v => S.HotkeyWindow = v),
            HotkeyRow("Window from list", "Pick from the open windows (even covered or minimized ones).", nameof(S.HotkeyWindowList), () => S.HotkeyWindowList, v => S.HotkeyWindowList = v),
            HotkeyRow("Last region", "The same area as last time, straight away.", nameof(S.HotkeyLastRegion), () => S.HotkeyLastRegion, v => S.HotkeyLastRegion = v),
            HotkeyRow("Scrolling capture", "Scroll a window and capture all of it as one picture.", nameof(S.HotkeyScroll), () => S.HotkeyScroll, v => S.HotkeyScroll = v),
            HotkeyRow("Full web page", "Click a page in your browser; it is captured from top to bottom.", nameof(S.HotkeyWebPage), () => S.HotkeyWebPage, v => S.HotkeyWebPage = v)));

        p.Children.Add(Heading("Recording and drawing"));
        p.Children.Add(Card(
            HotkeyRow("Record a region", "Press again to stop.", nameof(S.HotkeyRecord), () => S.HotkeyRecord, v => S.HotkeyRecord = v),
            HotkeyRow("Record a window", "Press again to stop.", nameof(S.HotkeyRecordWindow), () => S.HotkeyRecordWindow, v => S.HotkeyRecordWindow = v),
            HotkeyRow("Record the screen", "Press again to stop.", nameof(S.HotkeyRecordScreen), () => S.HotkeyRecordScreen, v => S.HotkeyRecordScreen = v),
            HotkeyRow("Draw on screen", "Press again (or Esc) to stop drawing.", nameof(S.HotkeyDraw), () => S.HotkeyDraw, v => S.HotkeyDraw = v)));

        var reset = new Button { Content = "Restore defaults" };
        reset.Click += (_, _) =>
        {
            var d = new AppSettings();
            S.HotkeyStill = d.HotkeyStill; S.HotkeyLive = d.HotkeyLive; S.HotkeyLens = d.HotkeyLens;
            S.HotkeyZoomIn = d.HotkeyZoomIn; S.HotkeyZoomOut = d.HotkeyZoomOut;
            S.HotkeyCaptureMenu = d.HotkeyCaptureMenu; S.HotkeyRegion = d.HotkeyRegion; S.HotkeyFullScreen = d.HotkeyFullScreen;
            S.HotkeyWindow = d.HotkeyWindow; S.HotkeyWindowList = d.HotkeyWindowList; S.HotkeyLastRegion = d.HotkeyLastRegion;
            S.HotkeyScroll = d.HotkeyScroll; S.HotkeyWebPage = d.HotkeyWebPage; S.HotkeyRecord = d.HotkeyRecord;
            S.HotkeyRecordWindow = d.HotkeyRecordWindow; S.HotkeyRecordScreen = d.HotkeyRecordScreen; S.HotkeyDraw = d.HotkeyDraw;
            app.HotkeysEdited();
            ShowPage();
        };
        p.Children.Add(Card(
            Toggle("Pause all shortcuts", "Handy in games or apps that need these keys. Also in the tray menu.", () => app.HotkeysPaused, v => app.SetHotkeysPaused(v), () => { }),
            Row("Default shortcuts", "Ctrl+Alt+1 still zoom, 2 live zoom, 3 lens, 4 region, 5 full screen, 6 window, 7 scrolling, 8 record, 9 draw, 0 capture menu, = / − zoom in / out.", reset)));
        RefreshHotkeys();
        return p;
    }

    FrameworkElement HotkeyRow(string title, string desc, string setting, Func<string> get, Action<string> set)
    {
        var note = Note();
        var box = new HotkeyBox(app, get(), v => { set(v); app.HotkeysEdited(); }) { Width = 190 };
        var clear = new Button { Content = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), ToolTip = "No shortcut", Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 6, 10, 6) };
        clear.Click += (_, _) => { set(""); box.SetHotkey(""); app.HotkeysEdited(); };
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(box);
        panel.Children.Add(clear);
        hotkeyRefreshers.Add(() =>
        {
            box.SetHotkey(get());
            string? err = app.HotkeyErrors.TryGetValue(setting, out var e) ? e : null;
            SetNote(note, app.HotkeysPaused && !Hotkey.Parse(get()).IsEmpty ? "Paused." : err);
        });
        return Row(title, desc, panel, note);
    }

    FrameworkElement BuildGraphics()
    {
        var p = Page("Graphics", "Ready Zoom and Record can draw with the graphics card (GPU) or the processor (CPU).");
        var gpuNote = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        Secondary(gpuNote);
        void UpdateGpuNote()
        {
            string? name = GpuInfo.AdapterFor(S.Gpu);
            gpuNote.Text = (name != null ? $"Windows picks: {name}. " : "") + "Takes effect when Ready Zoom and Record restarts.";
        }
        UpdateGpuNote();
        var restart = new Button { Content = "Restart Ready Zoom and Record" };
        restart.Click += (_, _) => app.Restart();

        p.Children.Add(Card(
            Combo("Renderer", "GPU: still zoom is drawn with DirectX, and live zoom uses the Windows Magnification engine, which the Desktop Window Manager runs on the graphics card. CPU: everything is drawn by the processor; try it if you see glitches. Applies the next time a zoom starts.",
                new[] { (Renderer.Gpu, "GPU, hardware accelerated"), (Renderer.Cpu, "CPU, software only") },
                () => S.Renderer, v => S.Renderer = v),
            Combo("Graphics card", "For PCs with two GPUs, such as laptops with integrated and dedicated graphics. The same setting as Windows Settings › System › Display › Graphics.",
                new[] { (GpuChoice.Auto, "Let Windows decide"), (GpuChoice.PowerSaving, "Power saving"), (GpuChoice.HighPerformance, "High performance") },
                () => S.Gpu, v => S.Gpu = v, () => { app.GpuEdited(); UpdateGpuNote(); }, gpuNote),
            Combo("Live zoom frame rate", "Matching the display is smoothest (the CPU renderer stops at 60 fps). A lower cap saves power.",
                new[] { (0, "Match the display"), (120, "Up to 120 fps"), (60, "Up to 60 fps"), (30, "Up to 30 fps") },
                () => S.LiveFps, v => S.LiveFps = v),
            Row("Restart", "Needed after changing the graphics card.", restart)));

        var adapters = GpuInfo.Adapters();
        int tier = GpuInfo.WpfTier;
        bool mag = File.Exists(Path.Combine(Environment.SystemDirectory, "Magnification.dll"));
        var monitors = string.Join("\n", System.Windows.Forms.Screen.AllScreens.Select(s =>
        {
            var m = Monitors.FromPoint(new Native.POINT(s.Bounds.Left + 1, s.Bounds.Top + 1));
            return $"{m.Bounds.Width} × {m.Bounds.Height} at {m.Scale * 100:0}% scale, {m.RefreshRate} Hz{(s.Primary ? " (main)" : "")}";
        }));
        p.Children.Add(Heading("This PC"));
        p.Children.Add(Card(
            Row("Graphics cards", adapters.Count == 0 ? "None found" : string.Join("\n", adapters.Select(a => a.VideoMemory >= 512UL << 20
                ? $"{a.Name}  ({a.VideoMemory / (1024 * 1024 * 1024.0):0.#} GB of its own memory)" : $"{a.Name}  (shares system memory)"))
                , null),
            Row("Hardware drawing", tier switch { 2 => "Available: full GPU acceleration (tier 2).", 1 => "Partly available (tier 1).", _ => "Not available, so drawing uses the CPU (tier 0)." }, null),
            Row("Windows Magnification engine", mag ? "Available for live zoom." : "Missing, so live zoom uses the CPU renderer.", null),
            Row("Monitors", monitors, null)));
        return p;
    }

    FrameworkElement BuildGeneral()
    {
        var p = Page("General", "Ready Zoom and Record lives in the notification area (the tray) and waits for your shortcuts.");
        var startupNote = Note(AutoStart.DisabledByWindows && S.StartWithWindows ? "Windows has Ready Zoom and Record switched off in Task Manager › Startup apps, so it won't start until you switch it back on there." : "");
        var startRow = Toggle("Start with Windows", "Starts quietly in the tray when you sign in.", () => S.StartWithWindows, v => S.StartWithWindows = v, app.StartupEdited);
        if (startRow is Grid g && g.Children[0] is StackPanel sp) sp.Children.Add(startupNote);
        p.Children.Add(Card(
            startRow,
            Toggle("Start in the tray", "When you open Ready Zoom and Record yourself, go straight to the tray without showing this window.", () => S.StartInTray, v => S.StartInTray = v),
            Toggle("Minimize to the tray", "Minimizing this window tucks it into the tray.", () => S.MinimizeToTray, v => S.MinimizeToTray = v),
            Toggle("Keep running when this window closes", "Off: closing this window exits Ready Zoom and Record.", () => S.CloseToTray, v => S.CloseToTray = v)));

        var openSettings = new Button { Content = "Open folder" };
        openSettings.Click += (_, _) => OpenFolder(Log.Folder);
        var reset = new Button { Content = "Reset…" };
        reset.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Put every Ready Zoom and Record option back to its default?", "Ready Zoom and Record", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            app.ResetSettings();
            ShowPage();
        };
        var path = Secondary(new TextBlock { Text = AppSettings.FilePath, FontSize = 12, TextWrapping = TextWrapping.Wrap });
        p.Children.Add(Card(
            Row("Settings and log", null, openSettings, path),
            Row("Reset all settings", "Every option back to how it was when first installed.", reset)));
        return p;
    }

    FrameworkElement BuildUpdates()
    {
        var p = Page("Updates and source code", "New versions are published on GitHub. Ready Zoom and Record can look for them and install one for you.");

        var status = Secondary(new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        status.Text = S.LastUpdateCheck is DateTime last ? "Last checked " + When(last) + "." : "Not checked yet.";
        var check = new Button { Content = "Check for updates" };
        p.Children.Add(Card(Row("Version " + Updates.CurrentText, null, check, status)));

        // ---- the newer release, when there is one
        var title = new TextBlock { FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        var notes = new TextBox
        {
            IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MaxHeight = 220, FontSize = 13,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 10, 0, 0),
        };
        var progress = new ProgressBar { Minimum = 0, Maximum = 1, Height = 4, Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
        var problem = Note();
        var install = new Button { Content = "Download and install", Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(0, 0, 8, 0) };
        if (TryFindResource("AccentButtonStyle") is Style accent) install.Style = accent;
        var releasePage = new Button { Content = "Release page", Margin = new Thickness(0, 0, 8, 0) };
        var skip = new Button { Content = "Skip this version" };
        var buttons = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        buttons.Children.Add(install);
        buttons.Children.Add(releasePage);
        buttons.Children.Add(skip);
        var how = Secondary(new TextBlock
        {
            FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0),
            Text = "Downloads the new " + Updates.ExeName + " from GitHub, checks it, swaps it in and restarts. Your settings stay as they are.",
        });
        var panel = new StackPanel { Margin = new Thickness(16, 14, 16, 16) };
        foreach (var e in new FrameworkElement[] { title, notes, progress, problem, buttons, how }) panel.Children.Add(e);
        var updateCard = Card(panel);
        updateCard.Visibility = Visibility.Collapsed;
        p.Children.Add(updateCard);

        void ShowUpdate()
        {
            var u = app.AvailableUpdate;
            if (u == null || u.Version <= Updates.Current) { updateCard.Visibility = Visibility.Collapsed; return; }
            title.Text = $"Version {u.VersionText} is available";
            notes.Text = PlainNotes(u.Notes);
            how.Text = "Downloads the new " + Updates.ExeName + " from GitHub, checks it, swaps it in and restarts. Your settings stay as they are." +
                       (app.UpdateWaiting ? " It's downloaded already, and goes in by itself the next time the PC is left alone for a few minutes." : "");
            skip.Visibility = u.VersionText == S.SkipVersion ? Visibility.Collapsed : Visibility.Visible;
            updateCard.Visibility = Visibility.Visible;
        }
        ShowUpdate();
        onUpdateFound = ShowUpdate;

        check.Click += async (_, _) =>
        {
            check.IsEnabled = false;
            status.Text = "Asking GitHub…";
            try
            {
                var u = await app.CheckForUpdatesAsync(quiet: false);
                status.Text = u == null ? "" : u.Version > Updates.Current ? $"Version {u.VersionText} is available."
                    : $"This is the newest version (checked {When(DateTime.Now)}).";
                ShowUpdate();
            }
            catch (Exception ex) { status.Text = ex.Message; }
            finally { check.IsEnabled = true; }
        };
        releasePage.Click += (_, _) => OpenUrl(app.AvailableUpdate?.PageUrl ?? Updates.ReleasesUrl + "/latest");
        skip.Click += (_, _) =>
        {
            if (app.AvailableUpdate is not { } u) return;
            S.SkipVersion = u.VersionText;
            app.Changed();
            skip.Visibility = Visibility.Collapsed;
            status.Text = $"No more reminders about version {u.VersionText}. It stays here if you change your mind.";
        };

        CancellationTokenSource? downloading = null;
        install.Click += async (_, _) =>
        {
            if (downloading != null) { downloading.Cancel(); return; }
            if (app.AvailableUpdate is not { } u) return;
            if (u.ExeUrl == null) { OpenUrl(u.PageUrl); return; }
            downloading = new CancellationTokenSource();
            install.Content = "Cancel";
            check.IsEnabled = false;
            progress.Value = 0;
            progress.Visibility = Visibility.Visible;
            SetNote(problem, null);
            try
            {
                string file = await Updates.DownloadAsync(u, new Progress<double>(v => progress.Value = v), downloading.Token);
                install.Content = "Installing…";
                install.IsEnabled = false;
                string? error = app.ApplyUpdate(file);       // on success the app restarts into the new version
                if (error != null) SetNote(problem, error);
            }
            catch (OperationCanceledException) { SetNote(problem, "The download was cancelled."); }
            catch (Exception ex) { Log.Error("update", ex); SetNote(problem, ex.Message); }
            finally
            {
                downloading.Dispose();
                downloading = null;
                install.Content = "Download and install";
                install.IsEnabled = check.IsEnabled = true;
                progress.Visibility = Visibility.Collapsed;
            }
        };

        p.Children.Add(Card(
            Toggle("Check for updates automatically", "About once a day, in the background.",
                () => S.CheckForUpdates, v => S.CheckForUpdates = v),
            Toggle("Install updates by themselves", "A new version is downloaded, checked and put in with nothing shown, when the PC has been left alone " +
                   "for a few minutes and nothing of Ready Zoom and Record is open or recording; it carries on in the tray. Off: a message in the tray " +
                   "says when there's a new version, and nothing is downloaded until you choose to. A skipped version is never installed.",
                () => S.InstallUpdatesAutomatically, v => S.InstallUpdatesAutomatically = v),
            Row("What a check sends", "Only a request to GitHub for the newest release, like opening the releases page in a browser. Nothing about you or this PC.", null)));

        p.Children.Add(Heading("Source code"));
        p.Children.Add(Card(
            LinkRow("Ready Zoom and Record on GitHub", "The source code, open for anyone to read and build.", Updates.ProjectUrl),
            LinkRow("All releases", "Every version, with installers and what changed.", Updates.ReleasesUrl),
            LinkRow("Report a problem or suggest an idea", "Opens GitHub Issues (a free GitHub account is needed to post).", Updates.IssuesUrl)));
        return p;
    }

    Button GoButton(string page)
    {
        var b = new Button { Content = "Open" };
        b.Click += (_, _) => GoTo(page);
        return b;
    }

    FrameworkElement LinkRow(string title, string desc, string url)
    {
        var open = new Button { Content = "Open", ToolTip = url };
        open.Click += (_, _) => OpenUrl(url);
        return Row(title, desc, open);
    }

    static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error("open link", ex); }
    }

    static string When(DateTime t) =>
        t.Date == DateTime.Today ? "today at " + t.ToShortTimeString()
        : t.Date == DateTime.Today.AddDays(-1) ? "yesterday at " + t.ToShortTimeString()
        : t.ToShortDateString();

    /// <summary>GitHub release notes are Markdown; this shows them as plain text.</summary>
    static string PlainNotes(string md)
    {
        if (string.IsNullOrWhiteSpace(md)) return "No notes came with this release.";
        var lines = md.Replace("\r\n", "\n").Split('\n').Select(l =>
        {
            string s = l.TrimEnd();
            string t = s.TrimStart();
            if (t.StartsWith('#')) s = t.TrimStart('#').Trim();
            else if (t.StartsWith("- ") || t.StartsWith("* ")) s = new string(' ', (s.Length - t.Length)) + "•  " + t[2..];
            s = s.Replace("**", "").Replace("__", "").Replace("`", "");
            s = System.Text.RegularExpressions.Regex.Replace(s, @"\[([^\]]+)\]\(([^)]+)\)", "$1");
            return s;
        });
        return string.Join("\n", lines).Trim();
    }

    FrameworkElement BuildAbout()
    {
        var p = Page("About Ready Zoom and Record", $"Version {Version}. Screen zoom, capture, recording and drawing for Windows 10 and 11.");
        p.Children.Add(Card(
            LinkRow("Source code and releases", "github.com/seenixh/ReadyZoomAndRecord", Updates.ProjectUrl),
            Row("Updates", app.AvailableUpdate is { } u && u.Version > Updates.Current ? $"Version {u.VersionText} is available." : "Look for a newer version.",
                GoButton("Updates"))));
        p.Children.Add(Heading("Shortcuts right now"));
        p.Children.Add(Card(KeyTable(new[]
        {
            (Key(S.HotkeyStill), "Still zoom (mode 1)"), (Key(S.HotkeyLive), "Live zoom, full screen (mode 2)"),
            (Key(S.HotkeyLens), "Live zoom, lens"), (Key(S.HotkeyZoomIn) + "  ·  " + Key(S.HotkeyZoomOut), "Zoom in  ·  out"),
            (Key(S.HotkeyCaptureMenu), "Capture menu (same as clicking the tray icon)"), (Key(S.HotkeyRegion), "Capture a region"),
            (Key(S.HotkeyFullScreen), "Capture the screen"), (Key(S.HotkeyWindow), "Capture a window"), (Key(S.HotkeyScroll), "Scrolling capture"),
            (Key(S.HotkeyRecord), "Record a region (again to stop)"), (Key(S.HotkeyDraw), "Draw on screen"),
        })));
        p.Children.Add(Heading("While live zoom is on"));
        p.Children.Add(Card(KeyTable(new[]
        {
            (S.LiveWheel switch { WheelModifier.CtrlAlt => "Ctrl+Alt+wheel", WheelModifier.CtrlShift => "Ctrl+Shift+wheel", WheelModifier.Ctrl => "Ctrl+wheel", _ => "(wheel zoom off)" }, "Zoom in or out"),
            (S.LiveEscExits ? "Esc" : Key(S.HotkeyLive), "Stop live zoom"),
            (Key(S.HotkeyStill), "Freeze the live view into still zoom (to draw on it)"),
            ("Mouse and keyboard", "Work as usual: what is under the pointer is what you click"),
        })));
        p.Children.Add(Heading("Command line"));
        p.Children.Add(Card(KeyTable(new[]
        {
            ("ReadyZoomAndRecord.exe --still", "Still zoom (also --live, --lens, --stop)"), ("ReadyZoomAndRecord.exe --in  /  --out", "Zoom in or out"),
            ("ReadyZoomAndRecord.exe --region", "Capture (also --screen, --window, --windowlist, --lastregion, --scroll, --webpage)"),
            ("ReadyZoomAndRecord.exe --record", "Record a region (also --recordwindow, --recordscreen); run again to stop"),
            ("ReadyZoomAndRecord.exe --draw  /  --menu", "Draw on screen  ·  the capture menu"),
            ("ReadyZoomAndRecord.exe --settings", "Open this window"), ("ReadyZoomAndRecord.exe --tray", "Start in the tray"), ("ReadyZoomAndRecord.exe --exit", "Quit"),
        })));
        return p;
    }

    static FrameworkElement KeyTable((string keys, string what)[] rows)
    {
        var g = new Grid { Margin = new Thickness(16, 10, 16, 10) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < rows.Length; i++)
        {
            g.RowDefinitions.Add(new RowDefinition());
            var k = new TextBlock { Text = rows[i].keys, FontWeight = FontWeights.SemiBold, FontSize = 13, Margin = new Thickness(0, 3, 24, 3) };
            var w = Secondary(new TextBlock { Text = rows[i].what, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 3) });
            Grid.SetRow(k, i); Grid.SetRow(w, i); Grid.SetColumn(w, 1);
            g.Children.Add(k); g.Children.Add(w);
        }
        return g;
    }

    static void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { Log.Error("open folder", ex); }
    }
}

/// <summary>A button that records a key combination while it has the focus.</summary>
internal sealed class HotkeyBox : Button
{
    readonly App app;
    readonly Action<string> commit;
    string value;
    bool listening;

    string Text { set => Content = value; }

    public HotkeyBox(App app, string initial, Action<string> commit)
    {
        this.app = app;
        this.commit = commit;
        value = Hotkey.Parse(initial).ToString();
        SetResourceReference(StyleProperty, typeof(Button));     // a subclass doesn't pick up the theme's Button look by itself
        HorizontalContentAlignment = HorizontalAlignment.Center;
        ToolTip = "Click, then press the shortcut. Backspace clears it, Esc cancels.";
        Text = Shown();
        Click += (_, _) => Focus();
    }

    string Shown() => value.Length == 0 ? "None" : value;

    public void SetHotkey(string v)
    {
        value = Hotkey.Parse(v).ToString();
        if (!listening) Text = Shown();
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        listening = true;
        app.SuspendHotkeys();
        Text = "Press a shortcut…";
        SetResourceReference(BorderBrushProperty, "AccentFillColorDefaultBrush");
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        listening = false;
        Text = Shown();
        ClearValue(BorderBrushProperty);
        app.ResumeHotkeys();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var key = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        if (mods == ModifierKeys.None && key == System.Windows.Input.Key.Tab) return;     // let Tab move on
        e.Handled = true;
        if (key is System.Windows.Input.Key.LeftCtrl or System.Windows.Input.Key.RightCtrl or System.Windows.Input.Key.LeftAlt
            or System.Windows.Input.Key.RightAlt or System.Windows.Input.Key.LeftShift or System.Windows.Input.Key.RightShift
            or System.Windows.Input.Key.LWin or System.Windows.Input.Key.RWin)
        {
            string partial = new Hotkey(Hotkey.ModsFrom(mods), 0x41).ToString();
            Text = partial.Length > 1 ? partial[..^1] + "…" : "Press a shortcut…";
            return;
        }
        if (mods == ModifierKeys.None && key == System.Windows.Input.Key.Escape) { Done(); return; }
        if (mods == ModifierKeys.None && key is System.Windows.Input.Key.Back or System.Windows.Input.Key.Delete)
        {
            value = "";
            commit("");
            Done();
            return;
        }
        if (mods == ModifierKeys.None && !Hotkey.StandsAlone(key)) { Text = "Add Ctrl, Alt, Shift or Win"; return; }
        var hk = new Hotkey(Hotkey.ModsFrom(mods), (uint)KeyInterop.VirtualKeyFromKey(key));
        value = hk.ToString();
        commit(value);
        Done();
    }

    void Done()
    {
        // Hand focus back to the window so the shortcuts come back on.
        var scope = FocusManager.GetFocusScope(this);
        FocusManager.SetFocusedElement(scope, null);
        Keyboard.ClearFocus();
    }
}
