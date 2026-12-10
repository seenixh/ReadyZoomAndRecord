using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static ReadyZoom.Native;

namespace ReadyZoom;

/// <summary>The menu after a capture: save, save as, copy, print, draw on it, open in another app, copy text, pin.</summary>
internal sealed class CaptureResultWindow : Window
{
    readonly App app;
    AppSettings S => app.Settings;
    BitmapSource image;
    readonly string kind;
    readonly string? windowTitle;
    string? tempPath;
    readonly Image preview = new() { Stretch = Stretch.Uniform, MaxWidth = 600, MaxHeight = 340, Cursor = Cursors.Hand };
    readonly TextBlock sizeText = new() { FontSize = 13, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10, 0, 0, 2) };
    readonly TextBlock status = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock sizeNote = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
    readonly Button openIn;
    readonly UniformGrid tiles = new() { Columns = 4, Margin = new Thickness(-4, 12, -4, 0) };
    int estimateToken;
    bool saving;

    public CaptureResultWindow(App app, BitmapSource image, string kind, string? windowTitle)
    {
        this.app = app;
        this.image = image;
        this.kind = kind;
        this.windowTitle = windowTitle;
        Title = "Ready Zoom and Record capture";
        ThemeMode = ThemeMode.System;
        if (app.WindowIcon != null) Icon = app.WindowIcon;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -32000;                       // placed on the right monitor once its size is known

        var root = new StackPanel { Margin = new Thickness(20, 14, 20, 16), Width = 600 };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        head.Children.Add(new TextBlock { Text = kind + " capture", FontSize = 18, FontWeight = FontWeights.SemiBold });
        sizeText.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        head.Children.Add(sizeText);
        root.Children.Add(head);

        var frame = new Border
        {
            CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Padding = new Thickness(6),
            Child = preview, HorizontalAlignment = HorizontalAlignment.Center, ToolTip = "Click to draw on it",
        };
        frame.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        frame.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        preview.MouseLeftButtonUp += (_, _) => Edit();
        RenderOptions.SetBitmapScalingMode(preview, BitmapScalingMode.HighQuality);
        root.Children.Add(frame);

        tiles.Children.Add(Tile("", "Save", "Ctrl+S", Save, accent: true));
        tiles.Children.Add(Tile("", "Save as…", "Ctrl+Shift+S", SaveAs));
        tiles.Children.Add(Tile("", "Copy", "Ctrl+C", Copy));
        tiles.Children.Add(Tile("", "Print…", "Ctrl+P", Print));
        tiles.Children.Add(Tile("", "Draw on it", "D", Edit));
        openIn = Tile("", "Open in  ▾", "O", ShowOpenIn);
        tiles.Children.Add(openIn);
        tiles.Children.Add(Tile("", "Copy text", "T", CopyText));
        tiles.Children.Add(Tile("", "Pin to screen", "P", Pin));
        root.Children.Add(tiles);

        // Keep the file under a size (Settings › Capture has the same choice).
        var limitRow = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        var limitLabel = new TextBlock { Text = "Keep the file under", FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        var limit = new SizeLimitBox(SizeLimitBox.PicturePresetsKB, S.CaptureMaxKB, false, 10, 130)
        {
            ToolTip = "Save makes the picture fit: lower quality or fewer colours first, a smaller picture only if that isn't enough",
        };
        limit.Changed += v => { S.CaptureMaxKB = v; app.Changed(); UpdateEstimate(); };
        DockPanel.SetDock(limitLabel, Dock.Left);
        DockPanel.SetDock(limit, Dock.Left);
        limitRow.Children.Add(limitLabel);
        limitRow.Children.Add(limit);
        sizeNote.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        limitRow.Children.Add(sizeNote);
        root.Children.Add(limitRow);

        var foot = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = true };
        var close = new Button { Content = "Close", Padding = new Thickness(18, 5, 18, 5) };
        close.Click += (_, _) => Close();
        DockPanel.SetDock(close, Dock.Right);
        foot.Children.Add(close);
        status.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        status.Text = $"Saves as {S.CaptureFormat.ToString().ToUpperInvariant()} in {S.SaveFolder}";
        foot.Children.Add(status);
        root.Children.Add(foot);
        Content = root;

        ShowImage();
        PreviewKeyDown += OnKey;
        Loaded += (_, _) => PlaceOnMonitor();
    }

    void PlaceOnMonitor()
    {
        IntPtr h = new WindowInteropHelper(this).Handle;
        var m = Monitors.FromCursor();
        GetWindowRect(h, out var r);
        int x = m.Work.Left + (m.Work.Width - r.Width) / 2, y = m.Work.Top + (m.Work.Height - r.Height) / 2;
        SetWindowPos(h, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE);
        Activate();
        SetForegroundWindow(h);
    }

    void ShowImage()
    {
        preview.Source = image;
        sizeText.Text = $"{image.PixelWidth} × {image.PixelHeight} px";
        tempPath = null;
        UpdateEstimate();
    }

    /// <summary>How big the file will be, and with a size limit, what Save will do to fit it (worked out in the background).</summary>
    async void UpdateEstimate()
    {
        int token = ++estimateToken;
        long limit = Output.Limit(S);
        var fmt = S.CaptureFormat;
        string f = fmt.ToString().ToUpperInvariant();
        sizeNote.Text = limit > 0 ? "Working out the size…" : "";
        try
        {
            var r = await ImageFit.RunAsync(image, fmt, S.JpegQuality, limit > 0 ? limit : long.MaxValue);
            if (token != estimateToken) return;
            sizeNote.Text = limit <= 0 ? $"{f} file: about {SizeText.Bytes(r.Bytes.Length)}"
                : !r.Changed ? $"Fits as it is: {f}, {SizeText.Bytes(r.Bytes.Length)}"
                : r.Fits ? $"Save makes it fit: {f}, {r.Describe()}"
                : $"Can't get under {SizeText.Bytes(limit)}; smallest is {r.Describe()}";
        }
        catch (Exception ex)
        {
            Log.Error("size estimate", ex);
            if (token == estimateToken) sizeNote.Text = "";
        }
    }

    Button Tile(string glyph, string text, string keys, Action click, bool accent = false)
    {
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        stack.Children.Add(new TextBlock { Text = glyph, FontFamily = Kit.Glyphs, FontSize = 20, HorizontalAlignment = HorizontalAlignment.Center });
        stack.Children.Add(new TextBlock { Text = text, FontSize = 13, Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Center });
        var b = new Button { Content = stack, Height = 70, Margin = new Thickness(4), HorizontalAlignment = HorizontalAlignment.Stretch, ToolTip = $"{text.TrimEnd('▾', ' ')} ({keys})" };
        if (accent && TryFindResource("AccentButtonStyle") is Style st) b.Style = st;
        b.Click += (_, _) => Run(click);
        return b;
    }

    void Run(Action a)
    {
        try { a(); }
        catch (Exception ex) { Log.Error("capture action", ex); status.Text = "That didn't work: " + ex.Message; }
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        bool ctrl = (mods & ModifierKeys.Control) != 0, shift = (mods & ModifierKeys.Shift) != 0;
        Action? a = key switch
        {
            Key.Escape => Close,
            Key.S when ctrl && shift => SaveAs,
            Key.S when ctrl => Save,
            Key.C when ctrl => Copy,
            Key.P when ctrl => Print,
            Key.D or Key.E when mods == ModifierKeys.None => Edit,
            Key.O when mods == ModifierKeys.None => ShowOpenIn,
            Key.T when mods == ModifierKeys.None => CopyText,
            Key.P when mods == ModifierKeys.None => Pin,
            _ => null,
        };
        if (a == null) return;
        e.Handled = true;
        Run(a);
    }

    void Save() => _ = SaveAsync(false);

    void SaveAs() => _ = SaveAsync(true);

    async Task SaveAsync(bool ask)
    {
        if (saving) return;
        saving = true;
        tiles.IsEnabled = false;
        try
        {
            if (!ask && Output.Limit(S) > 0) status.Text = $"Saving under {SizeText.Kb(S.CaptureMaxKB)}…";
            var saved = ask ? await Output.SaveAsAsync(image, S, kind, windowTitle, this) : await Output.SaveAsync(image, S, kind, windowTitle);
            if (saved == null) return;
            app.NotifySaved(saved);
            Close();
        }
        catch (Exception ex) { Log.Error("capture save", ex); status.Text = "That didn't work: " + ex.Message; }
        finally
        {
            saving = false;
            tiles.IsEnabled = true;
        }
    }

    void Copy()
    {
        status.Text = Output.CopyImage(image) ? "Copied to the clipboard." : "The clipboard is busy; try again.";
    }

    void Print()
    {
        Output.Print(image, "Ready Zoom and Record capture");
        status.Text = "Sent to the printer.";
    }

    void Edit()
    {
        var ed = new ImageEditorWindow(app, image) { Owner = this };
        if (ed.ShowDialog() == true && ed.Result != null)
        {
            image = ed.Result;
            ShowImage();
            status.Text = "Your drawing is now part of the picture.";
        }
    }

    string FileForApps() => tempPath ??= Output.TempFile(image, kind);

    void ShowOpenIn()
    {
        var menu = new ContextMenu { PlacementTarget = openIn, Placement = PlacementMode.Bottom };
        var apps = EditorApps.Detect(S);
        foreach (var e in apps)
        {
            var item = new MenuItem { Header = e.Name };
            if (e.Icon != null) item.Icon = new Image { Source = e.Icon, Width = 16, Height = 16 };
            var entry = e;
            item.Click += (_, _) => Run(() =>
            {
                EditorApps.Open(entry, FileForApps());
                status.Text = $"Opened in {entry.Name}.";
            });
            menu.Items.Add(item);
        }
        if (apps.Count == 0) menu.Items.Add(new MenuItem { Header = "No picture apps found", IsEnabled = false });
        menu.Items.Add(new Separator());
        var add = new MenuItem { Header = "Add an app…" };
        add.Click += (_, _) => Run(AddApp);
        menu.Items.Add(add);
        var manage = new MenuItem { Header = "Choose which apps show…" };
        manage.Click += (_, _) => app.ShowSettings("Capture");
        menu.Items.Add(manage);
        menu.IsOpen = true;
    }

    void AddApp()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose a picture editor", Filter = "Programs|*.exe",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        };
        if (dlg.ShowDialog(this) != true) return;
        var e = EditorApps.AddCustom(S, dlg.FileName);
        app.Changed();
        EditorApps.Open(e, FileForApps());
        status.Text = $"Added {e.Name} and opened the picture in it.";
    }

    async void CopyText()
    {
        status.Text = "Reading the text…";
        try
        {
            string? text = await Output.RecognizeTextAsync(image);
            if (text == null) status.Text = "Windows has no text-recognition language installed (Settings › Time & language › Language).";
            else if (text.Length == 0) status.Text = "No text found in the picture.";
            else status.Text = Output.CopyText(text) ? $"Copied {text.Split('\n').Length} line(s) of text." : "The clipboard is busy; try again.";
        }
        catch (Exception ex) { Log.Error("ocr", ex); status.Text = "Couldn't read the text: " + ex.Message; }
    }

    void Pin()
    {
        new PinWindow(app, image).Show();
        Close();
    }
}

/// <summary>Draw on a captured picture before saving it.</summary>
internal sealed class ImageEditorWindow : Window
{
    public BitmapSource? Result { get; private set; }
    readonly BitmapSource src;
    readonly Annotator ann;
    readonly Grid content;
    readonly ScaleTransform scale = new();
    readonly ScrollViewer viewer;
    readonly Image img;
    double viewZoom = 1;
    readonly TextBlock zoomText = Kit.Label("100%", 13);
    readonly MonitorInfo mon = Monitors.FromCursor();

    public ImageEditorWindow(App app, BitmapSource source)
    {
        src = source;
        Title = "Draw on the capture";
        ThemeMode = ThemeMode.System;
        if (app.WindowIcon != null) Icon = app.WindowIcon;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Background = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x24));

        var s = app.Settings;
        ann = new Annotator(s)
        {
            Zoom = () => viewZoom,
            Pixelate = (r, block) => Annotator.PixelatedCopy(src, Annotator.PixelRect(r, 1), block),
            Crop = r => Annotator.Cut(src, Annotator.PixelRect(r, 1)),
        };
        img = new Image { Source = src, Stretch = Stretch.Fill };
        content = new Grid { Width = src.PixelWidth, Height = src.PixelHeight, Background = Brushes.White };
        content.Children.Add(img);
        content.Children.Add(ann.Surface);
        var host = new Border { Child = content, LayoutTransform = scale, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20) };
        viewer = new ScrollViewer { Content = host, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        // The tools wrap onto more lines when the window is narrow; Done and Cancel keep their own column, so they always show.
        var row = new WrapPanel();
        ann.AddTools(row);
        row.Children.Add(Kit.Separator());
        zoomText.MinWidth = 48; zoomText.TextAlignment = TextAlignment.Center;
        row.Children.Add(Kit.Row(
            Kit.IconButton(Icons.Minus, "Zoom out (Ctrl+wheel)", () => SetZoom(viewZoom / 1.25)),
            zoomText,
            Kit.IconButton(Icons.Plus, "Zoom in (Ctrl+wheel)", () => SetZoom(viewZoom * 1.25))));
        var done = Kit.Button(Kit.Label("Done", 14), "Keep the drawing (Ctrl+Enter)", Done);
        done.Background = Kit.SelectedBrush; done.Tag = "selected"; done.Padding = new Thickness(14, 0, 14, 0);
        var actions = Kit.Row(done, Kit.Button(Kit.Label("Cancel", 14), "Leave without the drawing (Esc)", () => { DialogResult = false; }));
        actions.VerticalAlignment = VerticalAlignment.Top;
        actions.Margin = new Thickness(10, 0, 0, 0);
        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var tools = ann.WithOptions(row);
        Grid.SetColumn(actions, 1);
        top.Children.Add(tools);
        top.Children.Add(actions);
        var bar = Kit.Bar(top, HorizontalAlignment.Stretch);
        bar.Margin = new Thickness(8);

        var dock = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        dock.Children.Add(bar);
        dock.Children.Add(viewer);
        Content = dock;

        // As wide as the toolbar needs (or the picture, if wider), within the screen it opens on.
        bar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double k = mon.Scale, workW = mon.Work.Width / k, workH = mon.Work.Height / k;
        Width = Math.Min(workW * 0.96, Math.Max(Math.Max(760, src.PixelWidth / k + 80), bar.DesiredSize.Width + 40));
        Height = Math.Min(workH * 0.92, Math.Max(520, src.PixelHeight / k + bar.DesiredSize.Height + 110));
        MinWidth = 480;
        MinHeight = 360;
        SourceInitialized += (_, _) => CenterOnScreen();

        Loaded += (_, _) =>
        {
            double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            double fit = Math.Min((viewer.ActualWidth - 50) / src.PixelWidth, (viewer.ActualHeight - 50) / src.PixelHeight);
            SetZoom(Math.Min(1 / dpi, fit));      // actual pixels when it fits, otherwise fit the window
        };
        PreviewKeyDown += (_, e) =>
        {
            if (ann.IsTyping) return;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape) { e.Handled = true; if (!ann.Escape()) DialogResult = false; return; }
            if ((key == Key.Enter || key == Key.S) && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { e.Handled = true; Done(); return; }
            if (ann.HandleKey(key, Keyboard.Modifiers)) e.Handled = true;
        };
        PreviewMouseWheel += (_, e) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
            e.Handled = true;
            SetZoom(viewZoom * (e.Delta > 0 ? 1.15 : 1 / 1.15));
        };
        Closed += (_, _) =>
        {
            ann.SaveTo(s);
            app.SaveSoon();
        };
    }

    /// <summary>Centred on the work area of the screen the mouse is on, never off its edges.</summary>
    void CenterOnScreen()
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        double k = mon.Scale;
        int w = (int)Math.Round(Width * k), h = (int)Math.Round(Height * k);
        var wa = mon.Work;
        int x = wa.Left + Math.Max(0, (wa.Width - w) / 2), y = wa.Top + Math.Max(0, (wa.Height - h) / 2);
        Native.SetWindowPos(hwnd, IntPtr.Zero, x, y, Math.Min(w, wa.Width), Math.Min(h, wa.Height), Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }

    void SetZoom(double z)
    {
        viewZoom = Math.Clamp(z, 0.05, 16);
        scale.ScaleX = scale.ScaleY = viewZoom;
        double k = VisualTreeHelper.GetDpi(this).DpiScaleX;
        zoomText.Text = $"{viewZoom * k * 100:0}%";
        RenderOptions.SetBitmapScalingMode(img, viewZoom * k >= 2 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        ann.RefreshAttributes();
    }

    void Done()
    {
        ann.CommitText();
        if (!ann.HasDrawings) { DialogResult = false; return; }
        content.UpdateLayout();
        var rtb = new RenderTargetBitmap(src.PixelWidth, src.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(content);
        rtb.Freeze();
        Result = rtb;
        DialogResult = true;
    }
}

/// <summary>A capture pinned on top of everything: drag to move, wheel to resize, Ctrl+wheel for see-through.</summary>
internal sealed class PinWindow : Window
{
    readonly BitmapSource image;
    readonly Image view;
    double zoom = 1;
    readonly double dpi;
    readonly App app;

    public PinWindow(App app, BitmapSource image)
    {
        this.app = app;
        this.image = image;
        Title = "Ready Zoom and Record pin";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        ShowInTaskbar = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        var m = Monitors.FromCursor();
        dpi = m.Scale;
        view = new Image { Source = image, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(view, BitmapScalingMode.HighQuality);
        Content = new Border { Child = view, BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromRgb(0x4F, 0x8E, 0xF7)) };
        ToolTip = "Drag to move · wheel to resize · Ctrl+wheel to see through · double-click or Esc to close";
        ApplyZoom();
        WindowStartupLocation = WindowStartupLocation.Manual;
        var c = Monitors.Cursor();
        Left = (c.X - image.PixelWidth / 2.0) / dpi;
        Top = (c.Y - image.PixelHeight / 2.0) / dpi;

        MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) Close(); else try { DragMove(); } catch { } };
        MouseWheel += (_, e) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) Opacity = Math.Clamp(Opacity + (e.Delta > 0 ? 0.1 : -0.1), 0.2, 1);
            else { zoom = Math.Clamp(zoom * (e.Delta > 0 ? 1.1 : 1 / 1.1), 0.1, 8); ApplyZoom(); }
        };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };

        var menu = new ContextMenu();
        void Add(string header, Action a) { var i = new MenuItem { Header = header }; i.Click += (_, _) => a(); menu.Items.Add(i); }
        Add("Copy", () => Output.CopyImage(image));
        Add("Save as…", async () =>
        {
            try { if (await Output.SaveAsAsync(image, app.Settings, "Pinned", null, this) is { } saved) app.NotifySaved(saved); }
            catch (Exception ex) { Log.Error("pin save", ex); MessageBox.Show(this, "Couldn't save: " + ex.Message, "Ready Zoom and Record"); }
        });
        Add("Actual size", () => { zoom = 1; Opacity = 1; ApplyZoom(); });
        menu.Items.Add(new Separator());
        Add("Close", Close);
        ContextMenu = menu;
        SourceInitialized += (_, _) => AddExStyle(new WindowInteropHelper(this).Handle, WS_EX_TOOLWINDOW);
    }

    void ApplyZoom()
    {
        view.Width = image.PixelWidth / dpi * zoom;
        view.Height = image.PixelHeight / dpi * zoom;
    }
}
