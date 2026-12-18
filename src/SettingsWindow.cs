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
    // Each control on the page shown, set again from the settings: a setting can change while this window is open
    // (a "Don't ask again" box, a size picked in a recording window…).
    readonly List<Action> syncers = new();
    bool syncing;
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
            ("Printing", "\uE749", BuildPrinting),
            ("Recording", "", BuildRecording),
            ("Shortcuts", "", BuildShortcuts),
            ("Graphics", "", BuildGraphics),
            ("General", "", BuildGeneral),
            ("Updates", "", BuildUpdates),
            ("Problems and logs", "", BuildLogs),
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
        exit.Click += (_, _) => app.ExitByUser();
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
            var item = new ListBoxItem { Content = row, Padding = new Thickness(10, 8, 10, 8) };
            System.Windows.Automation.AutomationProperties.SetName(item, name);   // what screen readers say for the item
            nav.Items.Add(item);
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
        app.SettingsChanged += ChangedElsewhere;
        Activated += (_, _) => Sync();
        Closed += (_, _) =>
        {
            app.HotkeysChanged -= RefreshHotkeys; app.LiveStateChanged -= RefreshLiveButton; app.UpdateFound -= UpdateFound;
            app.SettingsChanged -= ChangedElsewhere;
        };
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
        else Dispatcher.BeginInvoke(app.ExitByUser);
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
        syncers.Clear();
        nameExample = null;
        onUpdateFound = null;
        int i = Math.Max(0, nav.SelectedIndex);
        scroller.Content = pages[i].build();
        scroller.ScrollToTop();
    }

    void RefreshHotkeys() { foreach (var r in hotkeyRefreshers) r(); }

    /// <summary>A setting changed somewhere else (changes made here come while this window is the active one).</summary>
    void ChangedElsewhere() { if (!IsActive) Sync(); }

    /// <summary>Sets the controls on the page shown from the settings, without changing (or saving) anything.</summary>
    void Sync()
    {
        if (syncing) return;
        syncing = true;
        try { foreach (var s in syncers) s(); }
        catch (Exception ex) { Log.Error("settings sync", ex); }
        finally { syncing = false; }
    }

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

    /// <summary>A caution box: an icon, a bold line and an explanation, for something to know before changing settings.</summary>
    static Border Warning(string title, string text)
    {
        var icon = new TextBlock { Text = "\uE7BA", FontFamily = Kit.Glyphs, FontSize = 18, Margin = new Thickness(0, 1, 14, 0), VerticalAlignment = VerticalAlignment.Top };
        icon.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCautionBrush");
        var words = new StackPanel();
        words.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        words.Children.Add(new TextBlock { Text = text, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        var dock = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        dock.Children.Add(icon);
        dock.Children.Add(words);
        var box = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 0, 0, 18), Child = dock };
        box.SetResourceReference(Border.BackgroundProperty,
            Application.Current?.TryFindResource("SystemFillColorCautionBackgroundBrush") != null ? "SystemFillColorCautionBackgroundBrush" : "CardBackgroundFillColorDefaultBrush");
        box.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        return box;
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
        // Checked and Unchecked rather than Click, so keyboard and screen readers (UI Automation) change the setting too.
        void OnChange(object? _, RoutedEventArgs __) { if (syncing) return; set(cb.IsChecked == true); (after ?? app.Changed)(); }
        cb.Checked += OnChange;
        cb.Unchecked += OnChange;
        syncers.Add(() => { bool v = get(); if (cb.IsChecked != v) cb.IsChecked = v; });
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
            value.Text = format(sl.Value);
            if (syncing) return;
            set(sl.Value);
            (after ?? app.Changed)();
        };
        syncers.Add(() => { double v = get(); if (Math.Abs(sl.Value - v) > 1e-9) sl.Value = v; });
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
            if (!syncing && cb.SelectedItem is ComboBoxItem { Tag: T v }) { set(v); (after ?? app.Changed)(); }
        };
        syncers.Add(() =>
        {
            var now = get();
            if (cb.SelectedItem is ComboBoxItem { Tag: T shown } && EqualityComparer<T>.Default.Equals(shown, now)) return;
            foreach (ComboBoxItem item in cb.Items)
                if (item.Tag is T v && EqualityComparer<T>.Default.Equals(v, now)) { cb.SelectedItem = item; break; }
        });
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

    /// <summary>Test the microphone: a level meter for 20 seconds (or until Stop), so you can see it hears you. Nothing is recorded.</summary>
    FrameworkElement MicTestRow()
    {
        var meter = new MicMeter { Width = 180, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0), Visibility = Visibility.Collapsed };
        var button = new Button { Content = "Test", MinWidth = 76 };
        var note = Secondary(new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap });
        var stopAt = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        void Stop()
        {
            stopAt.Stop();
            meter.Stop();
            meter.Visibility = Visibility.Collapsed;
            button.Content = "Test";
        }
        stopAt.Tick += (_, _) => Stop();
        meter.Failed += err => { Stop(); note.Text = err + " Check Windows Settings › Privacy & security › Microphone, and Sound › Input."; };
        button.Click += (_, _) =>
        {
            if (meter.Running) { Stop(); return; }
            note.Text = "";
            meter.Visibility = Visibility.Visible;
            meter.Start();
            button.Content = "Stop";
            stopAt.Start();
        };
        meter.Unloaded += (_, _) => Stop();
        var control = new StackPanel { Orientation = Orientation.Horizontal };
        control.Children.Add(meter);
        control.Children.Add(button);
        return Row("Test the microphone", "Talk and watch the bar: green is a good level, red is too loud. Nothing is recorded; it stops after 20 seconds.", control, note);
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
        var p = Page("Screen capture", $"Click the tray icon (or press {Key(S.HotkeyCaptureMenu)}) for every kind of capture. Afterwards a menu offers save, save as, copy, print, draw on it, open in another app, copy the text, hide personal details, pin to screen and add another capture.");

        p.Children.Add(Heading("Saving"));
        p.Children.Add(Card(
            FolderRow("Captures folder", "Save puts pictures here (still zoom's Ctrl+S too).", () => S.SaveFolder, v => S.SaveFolder = v),
            Combo("Sort into folders", "Folders inside the captures folder, made as they are needed. Save as… starts in the same one.",
                new[] { (SubFolders.None, "No, all in one folder"), (SubFolders.Day, $"A folder for each day ({DateTime.Now:yyyy-MM-dd})"),
                        (SubFolders.Month, $"A folder for each month ({DateTime.Now:yyyy-MM})"), (SubFolders.Year, $"A folder for each year ({DateTime.Now:yyyy})") },
                () => S.FileFolders, v => S.FileFolders = v, () => { app.Changed(); nameExample?.Invoke(); }),
            Combo("File type", "PNG keeps every pixel exact; JPEG makes smaller files for photos.",
                new[] { (ImageFormat.Png, "PNG"), (ImageFormat.Jpeg, "JPEG"), (ImageFormat.Bmp, "BMP"), (ImageFormat.Tiff, "TIFF"), (ImageFormat.Gif, "GIF") },
                () => S.CaptureFormat, v => S.CaptureFormat = v, () => { app.Changed(); nameExample?.Invoke(); }),
            SliderRow("JPEG quality", "Only used for JPEG files.", 30, 100, 1, () => S.JpegQuality, v => S.JpegQuality = (int)v, v => $"{v:0}", out _),
            Toggle("Use at most 256 colors", "For PNG, BMP and TIFF files (GIF always has 256). Much smaller files for screenshots of apps and text; photos and color gradients can look banded.",
                () => S.Reduce256, v => S.Reduce256 = v),
            Toggle("Ask for the quality each time", "Before each save, a small window offers the JPEG quality (or 256 colors) for that file and shows how big it will be.",
                () => S.AskQuality, v => S.AskQuality = v),
            Row("Keep files under", "Bigger pictures are made to fit at full size first (lower JPEG quality, down to 40, or 256 colors for PNG, TIFF, BMP and GIF), and only made smaller when that isn't enough. Copy and Open in always use the full picture, and scrolling and web page captures are always saved at full size.",
                PictureLimit()),
            Toggle("Copy the file's path after saving", "Ready to paste into a chat, an email or an upload box. With \"Save and copy\" below, the picture stays on the clipboard instead.",
                () => S.CopyPathAfterSave, v => S.CopyPathAfterSave = v),
            Combo("After a capture", "What happens as soon as a picture is taken.",
                new[] { (AfterCapture.ShowMenu, "Show the save menu"), (AfterCapture.Save, "Save it right away"), (AfterCapture.Copy, "Copy it to the clipboard"),
                        (AfterCapture.SaveAndCopy, "Save and copy"), (AfterCapture.Edit, "Open it in the editor") },
                () => S.AfterCapture, v => S.AfterCapture = v)));

        p.Children.Add(Heading("File names"));
        p.Children.Add(Card(NameEditor(),
            Row("Date and time", "How {date} and {time} look in the name.", DateTimeStyles()),
            NumberRow()));

        p.Children.Add(Heading("Taking pictures"));
        p.Children.Add(Card(
            Toggle("Include the mouse pointer", null, () => S.CaptureCursor, v => S.CaptureCursor = v),
            Toggle("Hide desktop icons", "The icons on the desktop, and their names, are hidden for the moment a picture is taken (and for the whole of a region or full-screen recording), then come back. The Windows setting and the icons' places are not changed.",
                () => S.HideDesktopIcons, v => S.HideDesktopIcons = v, () => { app.Changed(); Sync(); }),
            Toggle("Play a camera sound", "A shutter click when a picture is taken.", () => S.CaptureSound, v => { S.CaptureSound = v; if (v) Shutter.Play(); }),
            Toggle("Magnifier while selecting", "A round close-up of the pixels under the pointer, with a crosshair for lining up with a pixel, and the pointer's position and color.", () => S.CaptureMagnifier, v => S.CaptureMagnifier = v),
            Combo("Delay", "Wait before capturing, to open a menu or hover over something first.",
                new[] { (0, "No delay"), (1, "1 second"), (2, "2 seconds"), (3, "3 seconds"), (5, "5 seconds"), (10, "10 seconds") }, () => S.CaptureDelay, v => S.CaptureDelay = v),
            Toggle("Show a message after saving or copying", "A note by the clock with the file's name; click it to see the file in its folder. Problems are always shown.",
                () => S.ShowNotifications, v => S.ShowNotifications = v),
            Toggle("Scrolling capture starts from the top", "Scrolls back to the top before capturing (always on for full web pages).", () => S.ScrollToTopFirst, v => S.ScrollToTopFirst = v),
            SliderRow("Longest scrolling capture", "Stops when the picture gets this tall.", 5000, 60000, 1000, () => S.ScrollMaxHeight, v => S.ScrollMaxHeight = (int)v, v => $"{v:N0} px", out _),
            Toggle("Keep the screens of the last scrolling capture", "For troubleshooting: the pictures taken while scrolling are kept in the \"Scroll capture screens\" folder, and each new scrolling capture replaces them. Every scrolling capture is also described step by step in ScrollCapture.log. Both are in the settings folder (General › Settings and log › Open folder).",
                () => S.ScrollKeepScreens, v => S.ScrollKeepScreens = v)));

        p.Children.Add(Heading("Adding captures"));
        p.Children.Add(Card(
            Combo("Layout", "How captures joined with Add capture (in the save menu or the editor) are put together. Auto makes rows that come out closest to square; with Each capture floats you drag them anywhere in the save menu's picture (in the editor, every added capture floats). The save menu's Layout button has the same choices.",
                new[] { (JoinLayout.SideBySide, "Side by side"), (JoinLayout.Stacked, "Stacked, one under the other"), (JoinLayout.Auto, "Auto: closest to square"), (JoinLayout.Floating, "Each capture floats") },
                () => S.JoinLayout, v => S.JoinLayout = v),
            Toggle("The same size", "Each capture is scaled to the first one's height (its width when stacked), so a small one isn't lost beside a big one.",
                () => S.JoinSameSize, v => S.JoinSameSize = v),
            Combo("Gap", "Space between the captures.",
                new[] { (JoinGap.None, "None"), (JoinGap.Thin, "Thin (12 px)"), (JoinGap.Wide, "Wide (40 px)") }, () => S.JoinGap, v => S.JoinGap = v),
            Combo("Background", "Fills the gaps and the space beside smaller captures. Transparent works in PNG and TIFF files; other types get white.",
                new[] { (JoinBackground.White, "White"), (JoinBackground.Dark, "Dark"), (JoinBackground.Transparent, "Transparent") },
                () => S.JoinBackground, v => S.JoinBackground = v),
            Toggle("Step numbers", "1, 2, 3 in the top-left corner of each capture, for step-by-step guides. Captions are typed under the thumbnails in the save menu.",
                () => S.JoinNumbers, v => S.JoinNumbers = v)));

        p.Children.Add(Heading("The editor"));
        p.Children.Add(Card(
            Toggle("Zoom with the mouse wheel", "In the picture editor (Draw on it, and Open in › Ready Zoom and Record) the wheel zooms in and out around the pointer; Shift+wheel scrolls. Off: the wheel scrolls and Ctrl+wheel zooms. The mouse button by the zoom level in the editor turns it on and off too.",
                () => S.WheelZoom, v => S.WheelZoom = v)));

        p.Children.Add(Heading("Window captures"));
        p.Children.Add(Card(
            Combo("Window shortcut", $"What {Key(S.HotkeyWindow)} does. \"Capture a window\" in the tray menu always lets you click one.",
                new[] { (false, "Click the window you want"), (true, "Take the window in front right away") },
                () => S.WindowShortcutActive, v => S.WindowShortcutActive = v),
            Combo("Window pictures", "Automatic: a clicked window as it looks on screen (with any menu open over it), and one from the window list on its own, even when covered. Just the window: never anything in front of it.",
                new[] { (WindowCapture.Auto, "Automatic"), (WindowCapture.Screen, "As seen on screen"), (WindowCapture.WindowOnly, "Just the window, even when covered") },
                () => S.WindowCapture, v => S.WindowCapture = v)));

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
            rows.Add(Row("Add your own", "Any program that opens pictures. Checked apps appear in the Open in menu after a capture.", add));
            appsCard.Children.Add(Card(rows.ToArray()));
        }
        FillApps();
        p.Children.Add(appsCard);
        return p;
    }

    /// <summary>Updates the file name example (set while the Capture page is shown).</summary>
    Action? nameExample;

    static readonly string[] NamePresets =
    {
        "Ready Zoom and Record {date} {time}", "Screenshot {date} {time}", "{date} {time}", "{window} {date} {time}",
        "{type} {date} {time}", "Capture {number}", "{date} {number}",
    };

    /// <summary>The file name: a ready-made one, or your own with buttons that add the parts that change.</summary>
    FrameworkElement NameEditor()
    {
        var panel = new StackPanel { Margin = new Thickness(16, 12, 16, 14) };
        panel.Children.Add(new TextBlock { Text = "File name", FontSize = 14 });
        panel.Children.Add(Secondary(new TextBlock
        {
            Text = "Pick a ready-made name, or type your own. The buttons add the parts that change with each picture; anything else stays as you type it.",
            FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 10),
        }));
        var presets = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var own = new ComboBoxItem { Content = "Your own (below)", Tag = "" };
        string ext = Output.Extension(S.CaptureFormat);
        foreach (var preset in NamePresets)
            presets.Items.Add(new ComboBoxItem { Content = Output.MakeName(S, "Window", "Notepad", ext, preset), Tag = preset });
        presets.Items.Add(own);
        var pattern = new TextBox { Text = S.FileNamePattern, Margin = new Thickness(0, 8, 0, 0), FontFamily = new FontFamily("Cascadia Mono, Consolas") };
        var chips = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        var example = Secondary(new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
        bool syncing = false;

        void Sync()
        {
            syncing = true;
            var match = presets.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i != own && (string)i.Tag == S.FileNamePattern);
            presets.SelectedItem = match ?? own;
            syncing = false;
            string e = Output.Extension(S.CaptureFormat);
            string folder = Output.SaveFolder(S) == S.SaveFolder ? "" : Path.GetFileName(Output.SaveFolder(S)) + "\\";
            example.Text = "For example:  " + folder + Output.MakeName(S, "Window", "Notepad", e) + "   ·   " + folder + Output.MakeName(S, "Region", null, e);
        }
        nameExample = Sync;
        presets.SelectionChanged += (_, _) =>
        {
            if (syncing || presets.SelectedItem is not ComboBoxItem { Tag: string t } || t.Length == 0) return;
            pattern.Text = t;      // TextChanged saves it
        };
        pattern.TextChanged += (_, _) =>
        {
            S.FileNamePattern = pattern.Text;
            app.Changed();
            Sync();
        };
        pattern.LostFocus += (_, _) => { if (string.IsNullOrWhiteSpace(pattern.Text)) pattern.Text = new AppSettings().FileNamePattern; };
        foreach (var (token, label, tip) in Output.NameParts)
        {
            var b = new Button { Content = "+ " + label, ToolTip = $"{tip}. Adds {token}.", Margin = new Thickness(0, 4, 6, 0), Padding = new Thickness(10, 4, 10, 4), FontSize = 12 };
            b.Click += (_, _) =>
            {
                int at = Math.Clamp(pattern.CaretIndex, 0, pattern.Text.Length);
                string t = pattern.Text, ins = token;
                if (at > 0 && t[at - 1] != ' ') ins = " " + ins;
                if (at < t.Length && t[at] != ' ') ins += " ";
                pattern.Text = t.Insert(at, ins);
                pattern.Focus();
                pattern.CaretIndex = at + ins.Length;
            };
            chips.Children.Add(b);
        }
        panel.Children.Add(presets);
        panel.Children.Add(pattern);
        panel.Children.Add(chips);
        panel.Children.Add(example);
        Sync();
        return panel;
    }

    FrameworkElement DateTimeStyles()
    {
        var now = DateTime.Now;
        string[] dateNotes = { "sorts in order", "day first", "month first", "no gaps", "month by name" };
        var date = new ComboBox { Width = 200, Margin = new Thickness(0, 0, 8, 0) };
        for (int i = 0; i < Output.DateStyles.Length; i++)
        {
            var item = new ComboBoxItem { Content = $"{now.ToString(Output.DateStyles[i])}  ({dateNotes[i]})", Tag = Output.DateStyles[i] };
            date.Items.Add(item);
            if (Output.DateStyles[i] == S.FileDateStyle) date.SelectedItem = item;
        }
        var time = new ComboBox { Width = 130 };
        foreach (var st in Output.TimeStyles)
        {
            var item = new ComboBoxItem { Content = now.ToString(st), Tag = st };
            time.Items.Add(item);
            if (st == S.FileTimeStyle) time.SelectedItem = item;
        }
        date.SelectionChanged += (_, _) => { if (date.SelectedItem is ComboBoxItem { Tag: string v }) { S.FileDateStyle = v; app.Changed(); nameExample?.Invoke(); } };
        time.SelectionChanged += (_, _) => { if (time.SelectedItem is ComboBoxItem { Tag: string v }) { S.FileTimeStyle = v; app.Changed(); nameExample?.Invoke(); } };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(date);
        row.Children.Add(time);
        return row;
    }

    FrameworkElement NumberRow()
    {
        var value = new TextBlock { FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0), MinWidth = 40, TextAlignment = TextAlignment.Right };
        void Show() => value.Text = S.FileNumber.ToString("000");
        Show();
        var reset = new Button { Content = "Start again at 001" };
        reset.Click += (_, _) => { S.FileNumber = 1; app.Changed(); Show(); nameExample?.Invoke(); };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(value);
        row.Children.Add(reset);
        return Row("Next number", "What {number} gives the next file. It goes up by one with every picture or recording saved with a name that uses it.", row);
    }

    /// <summary>"Width / Height [4] [in]": with Size set to a width or height, the picture prints exactly that big.</summary>
    FrameworkElement SetSizeRow()
    {
        var side = new ComboBox { Width = 96 };
        foreach (var (v, text) in PrintLayout.SideChoices)
        {
            var item = new ComboBoxItem { Content = text, Tag = v };
            side.Items.Add(item);
            if (v == S.PrintSizeSide) side.SelectedItem = item;
        }
        var unit = new ComboBox { Width = 76, Margin = new Thickness(8, 0, 0, 0) };
        foreach (var (v, text) in PrintLayout.UnitChoices)
        {
            var item = new ComboBoxItem { Content = text, Tag = v };
            unit.Items.Add(item);
            if (v == S.PrintUnit) unit.SelectedItem = item;
        }
        var box = new TextBox { Width = 72, Margin = new Thickness(8, 0, 0, 0), TextAlignment = TextAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        var note = Note();
        bool busy = false;
        void Show()
        {
            busy = true;
            box.Text = PrintLayout.Length(S.PrintSizeInches, S.PrintUnit);
            busy = false;
            SetNote(note, null);
        }
        Show();
        box.TextChanged += (_, _) =>
        {
            if (busy) return;
            if (PrintLayout.TryLength(box.Text, S.PrintUnit, out double inches)) { S.PrintSizeInches = inches; app.Changed(); SetNote(note, null); }
            else SetNote(note, $"Type a length from {PrintLayout.LengthRange(S.PrintUnit)}.");
        };
        box.LostFocus += (_, _) => Show();
        side.SelectionChanged += (_, _) => { if (side.SelectedItem is ComboBoxItem { Tag: PrintSide v }) { S.PrintSizeSide = v; app.Changed(); } };
        unit.SelectionChanged += (_, _) => { if (unit.SelectedItem is ComboBoxItem { Tag: PrintUnit v }) { S.PrintUnit = v; app.Changed(); Show(); } };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(side);
        row.Children.Add(box);
        row.Children.Add(unit);
        return Row("Set width or height", "With Size set to a width or height: the picture prints exactly this big, and the other side follows its shape. Bigger than the page: as big as fits.", row, note);
    }

    SizeLimitBox PictureLimit()
    {
        var box = new SizeLimitBox(SizeLimitBox.PicturePresetsKB, S.CaptureMaxKB, false, 10);
        box.Changed += v => { S.CaptureMaxKB = v; app.Changed(); };
        syncers.Add(() => { if (Math.Abs(box.Value - S.CaptureMaxKB) > 1e-9) box.ShowValue(S.CaptureMaxKB); });
        return box;
    }

    SizeLimitBox VideoLimit()
    {
        var box = new SizeLimitBox(SizeLimitBox.VideoPresetsMB, S.VideoMaxMB, true, 0.5);
        box.Changed += v => { S.VideoMaxMB = v; app.Changed(); };
        syncers.Add(() => { if (Math.Abs(box.Value - S.VideoMaxMB) > 1e-9) box.ShowValue(S.VideoMaxMB); });
        return box;
    }

    FrameworkElement BuildPrinting()
    {
        var p = Page("Printing", "How Print… lays out a picture: in the save menu after a capture (Ctrl+P) and in the editor. The print window shows the same options, with a preview.");
        p.Children.Add(Heading("Page layout"));
        FrameworkElement? shrinkRow = null, enlargeRow = null, percentRow = null, setSizeRow = null;
        // Rows the chosen size doesn't use are switched off and dimmed (text doesn't gray out by itself).
        static void Use(FrameworkElement? row, bool on)
        {
            if (row == null) return;
            row.IsEnabled = on;
            row.Opacity = on ? 1 : 0.4;
        }
        void ShowScale()
        {
            Use(shrinkRow, S.PrintScale != PrintScale.Size);
            Use(enlargeRow, S.PrintScale != PrintScale.Size);
            Use(percentRow, S.PrintScale == PrintScale.Percent);
            Use(setSizeRow, S.PrintScale == PrintScale.Size);
        }
        var sizeCombo = Combo("Size", "Fit to the page (with the two options below), a percentage of that size, or an exact width or height.",
            PrintLayout.ScaleChoices, () => S.PrintScale, v => S.PrintScale = v, () => { app.Changed(); ShowScale(); });
        shrinkRow = Toggle("Shrink to fit the page", "Pictures bigger than the page are made smaller to fit. Off: printed at their own size (96 pixels to the inch), so a big one is cut off at the edges.",
            () => S.PrintShrink, v => S.PrintShrink = v);
        enlargeRow = Toggle("Enlarge to fit the page", "Small pictures are made bigger to fill the page. Off: printed at their own size.",
            () => S.PrintEnlarge, v => S.PrintEnlarge = v);
        percentRow = SliderRow("Percentage", "With Size set to a percentage: 50% prints half as wide and half as high as fitting to the page would.",
            PrintLayout.MinPercent, PrintLayout.MaxPercent, 5, () => S.PrintPercent, v => S.PrintPercent = (int)v, v => $"{v:0}%", out _);
        setSizeRow = SetSizeRow();
        ShowScale();
        p.Children.Add(Card(
            Combo("Orientation", "Automatic: landscape for wide pictures, portrait for tall ones.",
                PrintLayout.PageChoices, () => S.PrintPage, v => S.PrintPage = v),
            sizeCombo, shrinkRow, enlargeRow, percentRow, setSizeRow,
            Toggle("Rotate the picture to suit the page", "Turns a wide picture on a portrait page (or a tall one on a landscape page), so it prints bigger.",
                () => S.PrintRotate, v => S.PrintRotate = v),
            Toggle("Center on the page", "Off: the picture goes in the top left corner.", () => S.PrintCenter, v => S.PrintCenter = v),
            Combo("Margins", null, PrintLayout.Margins, () => PrintLayout.Margins.Any(m => m.value == S.PrintMargin) ? S.PrintMargin : 36, v => S.PrintMargin = v),
            Toggle("Print the date and time at the bottom", null, () => S.PrintDateTime, v => S.PrintDateTime = v)));

        p.Children.Add(Heading("Colors"));
        p.Children.Add(Card(
            Combo("Colors", "Black and white makes every pixel either black or white: crisp text, and no gray ink.",
                PrintLayout.ColorChoices, () => S.PrintColors, v => S.PrintColors = v),
            Toggle("Inverted colors", "Dark pages print light: saves ink with screenshots of apps in dark mode.", () => S.PrintInvert, v => S.PrintInvert = v)));

        p.Children.Add(Card(
            Toggle("Show the print window every time a picture is printed", "The printer, copies and all these options, with a preview of the page; what you choose there is kept for next time. Off: Print opens the Windows print window and uses these options as they are.",
                () => S.PrintAsk, v => S.PrintAsk = v)));
        return p;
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
                VideoLimit()),
            Toggle("Ask about the file size when saving", "Save and Save as first show a small window with Keep the file under and how big the video will be. Its \"Don't ask again\" box turns this off.",
                () => S.VideoAskLimit, v => S.VideoAskLimit = v)));
        p.Children.Add(Card(
            Toggle("Record the computer's sound", "Everything you would hear from the speakers or headphones.", () => S.RecordSystemAudio, v => S.RecordSystemAudio = v),
            Toggle("Record the microphone", "The default microphone in Windows sound settings. The countdown shows a level meter when it is on.", () => S.RecordMic, v => S.RecordMic = v),
            MicTestRow(),
            Toggle("Show the mouse pointer", null, () => S.RecordCursor, v => S.RecordCursor = v),
            Toggle("Hide desktop icons", "The icons on the desktop, and their names, stay hidden from the countdown until the recording stops, then come back. In region and full-screen recordings. The same setting as in Capture.",
                () => S.HideDesktopIcons, v => S.HideDesktopIcons = v, () => { app.Changed(); Sync(); }),
            Toggle("Show mouse clicks", "A ring where you click: yellow for the left button, blue for the right. In region and full-screen recordings (a window recording shows only that window).",
                () => S.RecordShowClicks, v => S.RecordShowClicks = v),
            Toggle("Show keyboard shortcuts", "Shortcuts such as Ctrl + C, and keys like Enter, Tab or the arrows, appear at the bottom of the video. Plain typing is never shown, so passwords and text stay out of it. In region and full-screen recordings.",
                () => S.RecordShowKeys, v => S.RecordShowKeys = v),
            Toggle("Show the webcam in a corner", "A round picture of you in the bottom-right corner of the video; drag it anywhere while recording. The camera is on only while recording. In region and full-screen recordings.",
                () => S.RecordWebcam, v => S.RecordWebcam = v),
            Combo("Webcam size", "How much of the recorded area the webcam circle takes.",
                new[] { (0, "Small"), (1, "Medium"), (2, "Large") }, () => S.WebcamSize, v => S.WebcamSize = v),
            Toggle("Count down 3, 2, 1 before recording", "Esc during the countdown cancels.", () => S.RecordCountdown, v => S.RecordCountdown = v),
            Toggle("Open the recording to watch, trim and save", "Off: recordings are saved to the videos folder right away.", () => S.RecordShowEditor, v => S.RecordShowEditor = v)));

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
            Row("Animated GIF", "Built in. In the recording window, GIF / WebM ▾ › Animated GIF: frame rate, width, colors, dithering, speed, looping and a file size limit.", null),
            Row("WebM video", "Uses the free ffmpeg tool (Windows has no WebM encoder): resolution, quality or bit rate, file size limit, frame rate, sound, VP9 or VP8, speed, and Intel GPU encoding.", null),
            Row("ffmpeg", null, ffButtons, ffText)));
        p.Children.Add(Secondary(new TextBlock { Text = "Your last GIF and WebM choices are remembered. Both save the part between the trim handles.", FontSize = 12, Margin = new Thickness(2, -8, 0, 12), TextWrapping = TextWrapping.Wrap }));
        return p;
    }

    FrameworkElement BuildShortcuts()
    {
        var p = Page("Keyboard shortcuts", "These work everywhere in Windows. Click a box, then press the keys you want (use Ctrl, Alt, Shift or Win with a key; F1–F24 also work on their own). Backspace clears a shortcut, Esc cancels.");
        p.Children.Add(Warning("Avoid the Alt key in shortcuts",
            "Pressing Alt tells the app in front to close its menus. Chrome (and often Firefox) closes an open right-click menu, and " +
            "File Explorer can leave boxed letters showing on its menus. So a shortcut that uses Alt can't zoom in on or capture an " +
            "open menu. Ctrl+Shift shortcuts, like the defaults, don't have this problem. Shortcuts that use Alt will be marked with a warning."));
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
            HotkeyRow("Window", S.WindowShortcutActive ? "Takes the window in front right away (Settings › Capture)." : "Click a window.", nameof(S.HotkeyWindow), () => S.HotkeyWindow, v => S.HotkeyWindow = v),
            HotkeyRow("Window from list", "Pick from the open windows (even covered or minimized ones).", nameof(S.HotkeyWindowList), () => S.HotkeyWindowList, v => S.HotkeyWindowList = v),
            HotkeyRow("Last region", "The same area as last time, right away.", nameof(S.HotkeyLastRegion), () => S.HotkeyLastRegion, v => S.HotkeyLastRegion = v),
            HotkeyRow("Scrolling capture", "Scroll a window and capture all of it as one picture.", nameof(S.HotkeyScroll), () => S.HotkeyScroll, v => S.HotkeyScroll = v),
            HotkeyRow("Full web page", "Click a page in your browser; it is captured from top to bottom.", nameof(S.HotkeyWebPage), () => S.HotkeyWebPage, v => S.HotkeyWebPage = v),
            HotkeyRow("Add capture", "With a save menu or the editor open: add another capture to it. While adding: back to it without one.", nameof(S.HotkeyAddCapture), () => S.HotkeyAddCapture, v => S.HotkeyAddCapture = v)));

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
            S.HotkeyAddCapture = d.HotkeyAddCapture;
            app.HotkeysEdited();
            ShowPage();
        };
        p.Children.Add(Card(
            Toggle("Pause all shortcuts", "Handy in games or apps that need these keys. Also in the tray menu.", () => app.HotkeysPaused, v => app.SetHotkeysPaused(v), () => { }),
            Row("Default shortcuts", "Ctrl+Shift+1 still zoom, 2 live zoom, 3 lens, 4 region, 5 full screen, 6 window, 7 scrolling, 8 record, 9 draw, 0 capture menu, = / − zoom in / out.", reset)));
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
            var hk = Hotkey.Parse(get());
            SetNote(note, app.HotkeysPaused && !hk.IsEmpty ? "Paused."
                : err ?? ((hk.Modifiers & Native.MOD_ALT) != 0 ? "Uses Alt: an open menu closes when you press it." : null));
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
        var how = Secondary(new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) });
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
            how.Text = (Updates.FileFor(u) is { } f && f == u.Setup
                           ? "Downloads the new installer from GitHub, checks it and runs it (it shows its progress), then Ready Zoom and Record starts again."
                           : "Downloads the new " + Updates.ExeName + " from GitHub, checks it, swaps it in and restarts.") +
                       " Your settings stay as they are." +
                       (u.VersionText == S.UpdateFailed ? " It couldn't be installed last time" +
                                                          (S.InstallUpdatesAutomatically ? ", and tries again by itself a day later." : ".") :
                        app.UpdateWaiting ? " It's downloaded already, and goes in by itself the next time the PC is left alone for a few minutes, " +
                                            "or when you exit Ready Zoom and Record." : "");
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
            if (Updates.FileFor(u) == null) { OpenUrl(u.PageUrl); return; }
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
                if (!await app.ReadyToClose())              // an open picture that isn't saved: asked about first
                {
                    SetNote(problem, "Not updated, so your picture stays open. Click Download and install when you're ready.");
                    return;
                }
                string? error = app.ApplyUpdate(file);       // on success the app restarts into the new version
                if (error != null) SetNote(problem, error);
            }
            catch (OperationCanceledException) { SetNote(problem, "The download was canceled."); }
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
                   "for a few minutes and nothing of Ready Zoom and Record is open or recording (it carries on in the tray), or when you exit it. " +
                   "Off: a message in the tray says when there's a new version, and nothing is downloaded until you choose to. A skipped version is never installed.",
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

    // ------------------------------------------------------------------ problems and logs (see LogReport and LogPrivacy)

    /// <summary>Where the logs were last saved to, while the app runs: the page says so.</summary>
    static string? savedLogs;

    FrameworkElement BuildLogs()
    {
        var p = Page("Problems and logs", "Ready Zoom and Record keeps a log of what it does and what goes wrong: errors and crashes with their details, " +
            "warnings, and updates. To have a problem looked at, save the logs in one file and send it, or report the problem on GitHub with the file attached.");
        var saved = Secondary(new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        void ShowSaved()
        {
            saved.Text = savedLogs == null ? "" : "Saved to " + savedLogs;
            saved.Visibility = savedLogs == null ? Visibility.Collapsed : Visibility.Visible;
        }
        ShowSaved();

        var save = new Button { Content = "Save logs…", ToolTip = "Saves the logs, with this copy's version and Windows, in one text file to send" };
        if (TryFindResource("AccentButtonStyle") is Style accent) save.Style = accent;
        save.Click += (_, _) =>
        {
            if (SaveLogs() is not { } path) return;
            ShowSaved();
            if (MessageBox.Show(this, $"The logs are saved in one file.\n\nIt's here: {path}\n\nSend it to whoever is looking into the problem, or attach " +
                    "it to a report on GitHub. Open it first if you'd like to see what's in it: your personal details are masked.\n\nShow the file in its folder?",
                    "Logs saved", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                ShowInFolder(path);
        };
        var report = new Button { Content = "Report a problem…", ToolTip = "Saves the logs, then opens GitHub's form for a new issue, to attach them to" };
        report.Click += (_, _) =>
        {
            if (SaveLogs() is not { } path) return;
            ShowSaved();
            OpenUrl(LogReport.IssueUrl());
            if (MessageBox.Show(this, $"The logs are saved in one file.\n\nIt's here: {path}\n\nGitHub's form for a new issue is opening in your browser " +
                    "(posting needs a free GitHub account). Say what happened, then drag the file into the form's box to attach it.\n\nShow the file in its folder?",
                    "Report a problem", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                ShowInFolder(path);
        };
        var folder = new Button { Content = "Open folder", ToolTip = Log.FilePath };
        folder.Click += (_, _) => ShowInFolder(Log.FilePath);
        p.Children.Add(Card(
            Row("Save logs", "The logs, with this copy's version, Windows and screens, in one text file to send.", save, saved),
            Row("Report a problem", "Saves the logs, then opens GitHub's form for a new issue to attach them to (posting needs a free GitHub account).", report),
            Row("The log folder", "Where the app writes its log, ReadyZoomAndRecord.log (next to its settings).", folder)));

        p.Children.Add(Heading("What the logs leave out"));
        p.Children.Add(Card(Row("Your personal details are masked", "Before anything is written: your Windows user name and user folder, this PC's name, " +
            "email addresses, IP addresses and coordinates. Window titles and what's in your pictures and recordings aren't logged. The file saved is plain " +
            "text, so you can read it before you send it. It can name files you saved, which some problems are about.", null)));
        return p;
    }

    /// <summary>Asks where, and saves the logs there in one file; null when canceled or it couldn't be saved.</summary>
    string? SaveLogs()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save Ready Zoom and Record's logs",
            Filter = "Text file (*.txt)|*.txt",
            FileName = LogReport.FileName,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        };
        if (dialog.ShowDialog(this) != true) return null;
        try
        {
            LogReport.Save(dialog.FileName, S);
        }
        catch (Exception ex)
        {
            Log.Error("save logs", ex);
            MessageBox.Show(this, "The logs couldn't be saved there: " + ex.Message, "Ready Zoom and Record", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
        Log.Info("The logs were saved to a file, to send");
        return savedLogs = dialog.FileName;
    }

    static void ShowInFolder(string path)
    {
        try
        {
            if (File.Exists(path)) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            else OpenFolder(Path.GetDirectoryName(path)!);
        }
        catch (Exception ex) { Log.Error("show in folder", ex); }
    }

    FrameworkElement BuildAbout()
    {
        var p = Page("About Ready Zoom and Record", $"Version {Version}. Screen zoom, capture, recording and drawing for Windows 10 and 11.");
        p.Children.Add(Card(
            LinkRow("Source code and releases", "github.com/seenixh/ReadyZoomAndRecord", Updates.ProjectUrl),
            Row("Updates", app.AvailableUpdate is { } u && u.Version > Updates.Current ? $"Version {u.VersionText} is available." : "Look for a newer version.",
                GoButton("Updates")),
            Row("Problems and logs", "Save the logs in one file to send, or report a problem.", GoButton("Problems and logs"))));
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
            ("ReadyZoomAndRecord.exe --history", "Recent captures and recordings"),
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
