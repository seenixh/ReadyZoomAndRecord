using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static ReadyZoom.EditorChrome;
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
    readonly UniformGrid tiles = new() { Columns = 3, Margin = new Thickness(-4, 12, -4, 0) };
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
        tiles.Children.Add(Tile("\uEA18", "Hide details", "H", HideDetails,
            tip: "Hide details (H)\n\nFinds the email addresses, phone numbers and other long numbers (such as card or account numbers) " +
                 "in the picture and pixelates them, so it can be shared without them.\n\nThe picture opens in the drawing window to show " +
                 "what was covered: each pixelated box can be moved, resized or deleted, Pixelate (X) covers anything else, and Ctrl+Z " +
                 "takes them all back. The text is read on this PC by Windows' own text recognition; nothing is sent anywhere. It can " +
                 "miss things, so look over the rest before sharing."));
        tiles.Children.Add(Tile("", "Pin to screen", "P", Pin));
        root.Children.Add(tiles);

        // Keep the file under a size (Settings › Capture has the same choice). Scrolling captures are saved at full
        // size, so they only say how big the file will be.
        var limitRow = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        if (!Output.FullSize(kind))
        {
            var limitLabel = new TextBlock { Text = "Keep the file under", FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            var limit = new SizeLimitBox(SizeLimitBox.PicturePresetsKB, S.CaptureMaxKB, false, 10, 130)
            {
                ToolTip = "Save makes the picture fit: lower quality or fewer colors first, a smaller picture only if that isn't enough",
            };
            limit.Changed += v => { S.CaptureMaxKB = v; app.Changed(); UpdateEstimate(); };
            DockPanel.SetDock(limitLabel, Dock.Left);
            DockPanel.SetDock(limit, Dock.Left);
            limitRow.Children.Add(limitLabel);
            limitRow.Children.Add(limit);
        }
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
        long limit = Output.Limit(S, kind);
        var fmt = S.CaptureFormat;
        string f = fmt.ToString().ToUpperInvariant();
        sizeNote.Text = limit > 0 ? "Working out the size…" : "";
        try
        {
            var r = await ImageFit.RunAsync(image, fmt, S.JpegQuality, limit > 0 ? limit : long.MaxValue);
            if (token != estimateToken) return;
            sizeNote.Text = limit <= 0 ? $"{f} file: about {SizeText.Bytes(r.Bytes.Length)}" +
                    (Output.FullSize(kind) && S.CaptureMaxKB > 0 ? ", at full size (scrolling captures skip the size limit)" : "")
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

    Button Tile(string glyph, string text, string keys, Action click, bool accent = false, string? tip = null)
    {
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        stack.Children.Add(new TextBlock { Text = glyph, FontFamily = Kit.Glyphs, FontSize = 20, HorizontalAlignment = HorizontalAlignment.Center });
        stack.Children.Add(new TextBlock { Text = text, FontSize = 13, Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Center });
        var b = new Button { Content = stack, Height = 70, Margin = new Thickness(4), HorizontalAlignment = HorizontalAlignment.Stretch, ToolTip = tip == null ? $"{text.TrimEnd('▾', ' ')} ({keys})" : WrappedTip(tip) };
        if (accent && TryFindResource("AccentButtonStyle") is Style st) b.Style = st;
        b.Click += (_, _) => Run(click);
        return b;
    }

    /// <summary>A tooltip for a longer explanation: wrapped to a readable width instead of one long line.</summary>
    internal static ToolTip WrappedTip(string text) =>
        new() { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 340 } };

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
            Key.H when mods == ModifierKeys.None => HideDetails,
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
            if (!ask && Output.Limit(S, kind) > 0) status.Text = $"Saving under {SizeText.Kb(S.CaptureMaxKB)}…";
            var saved = ask ? await Output.SaveAsAsync(image, S, kind, windowTitle, this) : await Output.SaveAsync(image, S, kind, windowTitle, this);
            if (saved == null) return;
            app.NotifySaved(saved);
            Close();
        }
        catch (OperationCanceledException) { status.Text = ""; }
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
        try { if (Output.Print(image, "Ready Zoom and Record capture", app, this)) status.Text = "Sent to the printer."; }
        catch (Exception ex) { Log.Error("print", ex); status.Text = "Couldn't print: " + ex.Message; }
    }

    void Edit() => Edit(false);

    /// <summary>Opens the drawing window with the emails and phone numbers in the picture already pixelated.</summary>
    void HideDetails() => Edit(true);

    void Edit(bool hideDetails)
    {
        var ed = new ImageEditorWindow(app, image) { Owner = this };
        if (hideDetails) ed.ContentRendered += (_, _) => _ = ed.HideDetailsAsync();
        if (ed.ShowDialog() == true && ed.Result != null)
        {
            image = ed.Result;
            ShowImage();
            status.Text = "Your changes are now part of the picture.";
        }
    }

    /// <summary>"Open in" › the app's own editor: the picture moves to a window of its own, and this menu closes.</summary>
    void OpenEditor()
    {
        var ed = new ImageEditorWindow(app, image, standalone: true, kind, windowTitle);
        ed.Show();
        ed.Activate();
        Close();
    }

    string FileForApps() => tempPath ??= Output.TempFile(image, kind);

    void ShowOpenIn()
    {
        var menu = new ContextMenu { PlacementTarget = openIn, Placement = PlacementMode.Bottom };
        var own = new MenuItem { Header = "Ready Zoom and Record editor", ToolTip = "Edit it in a window of its own (this menu closes); save from there" };
        if (app.WindowIcon != null) own.Icon = new Image { Source = app.WindowIcon, Width = 16, Height = 16 };
        own.Click += (_, _) => Run(OpenEditor);
        menu.Items.Add(own);
        menu.Items.Add(new Separator());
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

/// <summary>
/// Draw on a captured picture, crop it, turn it, resize it or change its colors. Opened with "Draw on it" it is a
/// dialog that hands the picture back to the capture menu (Done); opened from "Open in" it stands on its own, with
/// Save, Save as and Copy.
/// </summary>
internal sealed class ImageEditorWindow : Window
{
    public BitmapSource? Result { get; private set; }
    readonly App app;
    AppSettings S => app.Settings;
    readonly bool standalone;
    readonly string kind;
    readonly string? windowTitle;
    BitmapSource src;                 // the picture, in color
    BitmapSource? gray;               // its grayscale copy, shown while Grayscale is on
    BitmapSource? flattening;         // the picture being flattened (pixelated areas are made from it meanwhile)
    BitmapSource Shown => gray ?? src;
    readonly Annotator ann;
    readonly Grid content;
    readonly ScaleTransform scale = new();
    readonly ScrollViewer viewer;
    readonly Image img;
    double viewZoom = 1;
    readonly TextBlock zoomText = Kit.Label("100%", 13);
    readonly MonitorInfo mon = Monitors.FromCursor();
    readonly Border toast;
    readonly TextBlock toastText = new() { Foreground = Brushes.White, FontSize = 14, TextWrapping = TextWrapping.Wrap, MaxWidth = 560 };
    readonly DispatcherTimer toastTimer = new();
    readonly Menu menuBar;
    Border? resizeButton, canvasButton, grayButton, wheelButton, openInButton;
    MenuItem? grayItem, wheelItem;
    ContextMenu? openInMenu;
    object? savedAt;          // the last change when it was saved
    string? savedPath;
    bool saving, closeAnyway;

    readonly bool fromFile;           // opened from a saved file (Recent): closing it unchanged asks nothing

    public ImageEditorWindow(App app, BitmapSource source, bool standalone = false, string kind = "Region", string? windowTitle = null, bool fromFile = false)
    {
        this.app = app;
        this.standalone = standalone;
        this.fromFile = fromFile;
        this.kind = kind;
        this.windowTitle = windowTitle;
        src = source;
        Title = standalone ? "Ready Zoom and Record editor" : "Draw on the capture";
        ThemeMode = ThemeMode.Dark;         // the editor is dark whatever Windows uses, and its menus match it
        if (app.WindowIcon != null) Icon = app.WindowIcon;
        Topmost = !standalone;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Background = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x24));

        var s = app.Settings;
        ann = new Annotator(s)
        {
            Zoom = () => viewZoom,
            Pixelate = (r, block) => Annotator.PixelatedCopy(flattening ?? Shown, Annotator.PixelRect(r, 1), block),
            Crop = r => Annotator.Cut(Shown, Annotator.PixelRect(r, 1)),
            CropPicture = CropTo,
            Message = Toast,
        };
        img = new Image { Source = src, Stretch = Stretch.Fill };
        content = new Grid { Width = src.PixelWidth, Height = src.PixelHeight, Background = Brushes.White };
        content.Children.Add(img);
        content.Children.Add(ann.Surface);
        var host = new Border { Child = content, LayoutTransform = scale, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20) };
        viewer = new ScrollViewer { Content = host, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        // Laid out the way picture editors usually are: a menu bar, a toolbar for the file and edit actions and the zoom,
        // a row for the colors, the thickness and the tool's options, and the drawing tools down the left side.
        var strip = new WrapPanel { Orientation = Orientation.Vertical, Margin = new Thickness(5, 6, 5, 6) };
        ann.AddToolButtons(strip, vertical: true);
        strip.Children.Add(Kit.LineAcross());
        strip.Children.Add(StripButton(Icons.RotateLeft, "Turn left (counter-clockwise)", () => Turn(false)));
        strip.Children.Add(StripButton(Icons.RotateRight, "Turn right (clockwise)", () => Turn(true)));
        resizeButton = StripButton(Icons.Resize, "Resize the picture", () => ResizeMenu(resizeButton!));
        strip.Children.Add(resizeButton);
        canvasButton = StripButton(Icons.Canvas, "Make the canvas bigger: add space on every side, or only on some", () => CanvasMenu(canvasButton!));
        strip.Children.Add(canvasButton);
        strip.Children.Add(Kit.LineAcross());
        strip.Children.Add(StripButton(Icons.Invert, "Invert the picture's colors (your drawings keep theirs)", Invert));
        grayButton = StripButton(Icons.Grayscale, "Grayscale: click again for the colors (your drawings keep theirs)", ToggleGrayscale);
        strip.Children.Add(grayButton);
        var side = Strip(strip, new Thickness(0, 0, 1, 0));

        var actions = new WrapPanel();
        if (standalone)
        {
            actions.Children.Add(Kit.IconButton(Icons.Floppy, $"Save to {s.SaveFolder} (Ctrl+S); after that, saves over the same file", () => _ = SaveAsync(false)));
            actions.Children.Add(Kit.IconButton(Icons.FloppyAs, "Save as: choose where, the name and the file type (Ctrl+Shift+S)", () => _ = SaveAsync(true)));
        }
        actions.Children.Add(Kit.IconButton(Icons.Copy, "Copy the picture with your drawing (Ctrl+C)", Copy));
        actions.Children.Add(Kit.IconButton(Icons.Print, "Print… (Ctrl+P)", Print));
        if (standalone)
        {
            openInButton = Kit.IconButton(Icons.OpenIn, "Open in another app", () => ShowOpenIn(openInButton!));
            actions.Children.Add(openInButton);
        }
        actions.Children.Add(Kit.Separator());
        actions.Children.Add(Kit.IconButton(Icons.Undo, "Undo (Ctrl+Z)", ann.Undo));
        actions.Children.Add(Kit.IconButton(Icons.Redo, "Redo (Ctrl+Y)", ann.Redo));
        actions.Children.Add(Kit.Separator());
        actions.Children.Add(Kit.IconButton(Icons.DeleteOne, "Delete the selected drawing (Delete)", ann.DeleteSelected));
        actions.Children.Add(Kit.IconButton(Icons.Trash, "Erase all drawings", ann.ClearAll));
        actions.Children.Add(Kit.Separator());
        var hideBtn = Kit.GlyphButton("\uEA18", "", () => _ = HideDetailsAsync(), 15);
        hideBtn.ToolTip = CaptureResultWindow.WrappedTip(
            "Hide personal details (Ctrl+H)\n\nFinds the email addresses, phone numbers and other long numbers (such as card or " +
            "account numbers) in the picture and pixelates them. Each pixelated box can be moved, resized or deleted, and Ctrl+Z " +
            "takes them all back. The text is read on this PC; nothing is sent anywhere. It can miss things, so look over the rest.");
        actions.Children.Add(hideBtn);
        if (standalone)
        {
            actions.Children.Add(Kit.Separator());
            actions.Children.Add(Kit.GlyphButton("\uE713", "Settings", () => app.ShowSettings(), 15));
        }

        zoomText.MinWidth = 42; zoomText.TextAlignment = TextAlignment.Right;
        Border zoomButton = null!;
        zoomButton = Kit.Button(Kit.Row(zoomText, Kit.Chevron()), "Zoom level: click for a list (100% is actual size)", () => ZoomMenu(zoomButton));
        wheelButton = Kit.IconButton(Icons.Wheel, "", () => SetWheelZoom(!S.WheelZoom));
        var right = Kit.Row(
            Kit.IconButton(Icons.Minus, "Zoom out (Ctrl+minus or Ctrl+wheel)", () => ZoomAt(viewZoom / 1.25)),
            zoomButton,
            Kit.IconButton(Icons.Plus, "Zoom in (Ctrl+plus or Ctrl+wheel)", () => ZoomAt(viewZoom * 1.25)),
            Kit.IconButton(Icons.Fit, "Fit in the window (Ctrl+0)", FitZoom),
            wheelButton);
        if (!standalone)
        {
            var done = Kit.Button(Kit.Label("Done", 14), "Keep the changes (Ctrl+Enter)", Done);
            Accent(done);
            var cancel = Kit.Button(Kit.Label("Cancel", 14), "Leave without the changes (Esc)", () => { DialogResult = false; });
            cancel.Padding = new Thickness(12, 0, 12, 0);
            right.Children.Add(Kit.Separator());
            right.Children.Add(done);
            right.Children.Add(cancel);
        }
        right.VerticalAlignment = VerticalAlignment.Top;
        right.Margin = new Thickness(10, 0, 0, 0);
        var toolbarGrid = new Grid();
        toolbarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        toolbarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(right, 1);
        toolbarGrid.Children.Add(actions);
        toolbarGrid.Children.Add(right);
        var toolbar = Strip(toolbarGrid, new Thickness(0, 0, 0, 1));
        toolbar.Padding = new Thickness(6, 4, 6, 4);

        // Colors, thickness, then the options for the tool or the selected drawing.
        var props = new Grid();
        props.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        props.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var look = Kit.Row(ann.ColorButtons(), Kit.Separator(), ann.SizeButton(), Kit.Separator());
        look.VerticalAlignment = VerticalAlignment.Top;
        var opts = ann.OptionsRow();
        Grid.SetColumn((UIElement)opts, 1);
        props.Children.Add(look);
        props.Children.Add(opts);
        var properties = Strip(props, new Thickness(0, 0, 0, 1));
        properties.Padding = new Thickness(6, 4, 6, 4);

        menuBar = BuildMenu();

        toast = new Border
        {
            Background = Kit.BarBrush, BorderBrush = Kit.EdgeBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 8, 16, 8), Child = toastText, IsHitTestVisible = false, Opacity = 0,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 28),
        };
        toastTimer.Tick += (_, _) => { toastTimer.Stop(); toast.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(350))); };
        var stage = new Grid();
        stage.Children.Add(viewer);
        stage.Children.Add(toast);

        var top = new StackPanel();
        top.Children.Add(menuBar);
        top.Children.Add(toolbar);
        top.Children.Add(properties);
        var dock = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(side, Dock.Left);
        dock.Children.Add(top);
        dock.Children.Add(side);
        dock.Children.Add(stage);
        Content = dock;

        // As wide as the toolbar needs (or the picture, if wider), and tall enough for the tool strip, within the screen it opens on.
        toolbar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        top.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        side.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double k = mon.Scale, workW = mon.Work.Width / k, workH = mon.Work.Height / k;
        Width = Math.Min(workW * 0.96, Math.Max(Math.Max(820, src.PixelWidth / k + side.DesiredSize.Width + 80), toolbar.DesiredSize.Width + 40));
        Height = Math.Min(workH * 0.92, Math.Max(top.DesiredSize.Height + side.DesiredSize.Height + 50, src.PixelHeight / k + top.DesiredSize.Height + 110));
        MinWidth = 560;
        MinHeight = 420;
        SourceInitialized += (_, _) => CenterOnScreen();

        Loaded += (_, _) => FitZoom();
        PreviewKeyDown += OnKey;
        // The wheel zooms around the pointer when "Zoom with the mouse wheel" is on (Shift+wheel scrolls then); Ctrl+wheel always zooms.
        PreviewMouseWheel += (_, e) =>
        {
            var mods = Keyboard.Modifiers;
            bool ctrl = (mods & ModifierKeys.Control) != 0, shift = (mods & ModifierKeys.Shift) != 0;
            if (!ctrl && !(S.WheelZoom && !shift && viewer.IsMouseOver)) return;
            e.Handled = true;
            ZoomAt(viewZoom * Math.Pow(1.15, e.Delta / 120.0), viewer.IsMouseOver ? e.GetPosition(viewer) : null);
        };
        // Dragging with the wheel (middle button) pressed moves the picture around.
        Point? panFrom = null;
        double panX = 0, panY = 0;
        viewer.PreviewMouseDown += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Middle) return;
            panFrom = e.GetPosition(viewer);
            panX = viewer.HorizontalOffset;
            panY = viewer.VerticalOffset;
            viewer.CaptureMouse();
            viewer.Cursor = Cursors.SizeAll;
            e.Handled = true;
        };
        viewer.PreviewMouseMove += (_, e) =>
        {
            if (panFrom is not Point f) return;
            var p = e.GetPosition(viewer);
            viewer.ScrollToHorizontalOffset(panX - (p.X - f.X));
            viewer.ScrollToVerticalOffset(panY - (p.Y - f.Y));
            e.Handled = true;
        };
        viewer.PreviewMouseUp += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Middle || panFrom == null) return;
            panFrom = null;
            viewer.ReleaseMouseCapture();
            e.Handled = true;
        };
        viewer.LostMouseCapture += (_, _) => { panFrom = null; viewer.Cursor = null; };
        Activated += (_, _) => SyncWheel();         // Settings may have changed it
        SyncWheel();
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            ann.SaveTo(s);
            app.SaveSoon();
        };
    }

    static void Accent(Border b)
    {
        b.Background = Kit.SelectedBrush;
        b.Tag = "selected";
        b.Padding = new Thickness(14, 0, 14, 0);
    }

    static Border StripButton(string icon, string tip, Action click)
    {
        var b = Kit.IconButton(icon, tip, click);
        b.Margin = new Thickness(0, 1, 0, 1);
        return b;
    }

    void ActualSize() => ZoomAt(1 / VisualTreeHelper.GetDpi(this).DpiScaleX);

    /// <summary>Zooms, keeping the part of the picture at <paramref name="at"/> (in the viewer; its middle when null) where it is.</summary>
    void ZoomAt(double z, Point? at = null)
    {
        var m = at ?? new Point(viewer.ViewportWidth / 2, viewer.ViewportHeight / 2);
        var p = viewer.TranslatePoint(m, content);
        SetZoom(z);
        viewer.UpdateLayout();
        var q = content.TranslatePoint(p, viewer);
        viewer.ScrollToHorizontalOffset(viewer.HorizontalOffset + q.X - m.X);
        viewer.ScrollToVerticalOffset(viewer.VerticalOffset + q.Y - m.Y);
    }

    static readonly int[] ZoomLevels = { 25, 50, 75, 100, 150, 200, 400 };

    /// <summary>The zoom level's list: 25% to 400% (100% is actual size) and fit in the window.</summary>
    void ZoomMenu(FrameworkElement target)
    {
        double k = VisualTreeHelper.GetDpi(this).DpiScaleX, now = viewZoom * k * 100;
        var list = new StackPanel { MinWidth = 180 };
        foreach (int p in ZoomLevels)
        {
            int v = p;
            list.Children.Add(Kit.MenuItem(Kit.Label(p == 100 ? "100%  (actual size)" : $"{p}%", 14), Math.Abs(now - p) < 0.5,
                () => { ann.ClosePopup(); ZoomAt(v / 100.0 / k); }));
        }
        list.Children.Add(new Border { Height = 1, Background = Kit.EdgeBrush, Margin = new Thickness(4) });
        list.Children.Add(Kit.MenuItem(Kit.Label("Fit in the window", 14), false, () => { ann.ClosePopup(); FitZoom(); }));
        ann.ShowPopup(target, list);
    }

    void SetWheelZoom(bool on)
    {
        S.WheelZoom = on;
        app.Changed();
        SyncWheel();
        Toast(on ? "The mouse wheel zooms  ·  Shift+wheel scrolls" : "The mouse wheel scrolls  ·  Ctrl+wheel zooms", 1.8);
    }

    void SyncWheel()
    {
        bool on = S.WheelZoom;
        Kit.SetSelected(wheelButton, on);
        if (wheelButton != null)
            wheelButton.ToolTip = on
                ? "Zoom with the mouse wheel: on. Shift+wheel scrolls; drag with the wheel pressed to move around. Click to turn it off."
                : "Zoom with the mouse wheel: off (the wheel scrolls; Ctrl+wheel zooms). Click to turn it on.";
        if (wheelItem != null) wheelItem.IsChecked = on;
    }

    // ------------------------------------------------------------------ the menu bar

    static readonly (DrawTool tool, string name, string key)[] ToolMenu =
    {
        (DrawTool.Select, "_Select and move", "V"), (DrawTool.Pen, "_Pen", "P"), (DrawTool.Highlighter, "_Highlighter", "H"),
        (DrawTool.Line, "_Line", "L"), (DrawTool.Arrow, "_Arrow", "A"), (DrawTool.Rectangle, "_Rectangle", "R"),
        (DrawTool.Ellipse, "_Ellipse", "O"), (DrawTool.Text, "_Text", "T"), (DrawTool.Bubble, "Speech _bubble", "B"),
        (DrawTool.Counter, "_Counter", "N"), (DrawTool.Pixelate, "Pi_xelate", "X"), (DrawTool.Cutout, "Copy a _part", "M"),
        (DrawTool.Eraser, "Eras_er", "E"),
    };

    static readonly System.Collections.Generic.Dictionary<DrawTool, string> ToolIcons = new()
    {
        [DrawTool.Select] = Icons.Select, [DrawTool.Pen] = Icons.Pen, [DrawTool.Highlighter] = Icons.Highlighter, [DrawTool.Line] = Icons.Line,
        [DrawTool.Arrow] = Icons.Arrow, [DrawTool.Rectangle] = Icons.Rectangle, [DrawTool.Ellipse] = Icons.Ellipse, [DrawTool.Text] = Icons.Text,
        [DrawTool.Bubble] = Icons.Bubble, [DrawTool.Counter] = Icons.Counter, [DrawTool.Pixelate] = Icons.Pixelate, [DrawTool.Cutout] = Icons.Cutout,
        [DrawTool.Eraser] = Icons.Eraser,
    };

    Menu BuildMenu()
    {
        var file = new System.Collections.Generic.List<object>();
        if (standalone)
        {
            file.Add(Item("_Save", "Ctrl+S", () => _ = SaveAsync(false), Icons.Floppy));
            file.Add(Item("Save _as…", "Ctrl+Shift+S", () => _ = SaveAsync(true), Icons.FloppyAs));
        }
        else file.Add(Item("_Done: keep the changes", "Ctrl+Enter", Done));
        file.Add(new Separator());
        file.Add(Item("_Copy to the clipboard", "Ctrl+C", Copy, Icons.Copy));
        file.Add(Item("_Print…", "Ctrl+P", Print, Icons.Print));
        if (standalone)
        {
            var openIn = new MenuItem { Header = "Open _in", Icon = MenuIcon(Icons.OpenIn) };
            openIn.Items.Add(new MenuItem { Header = "…" });       // filled in when it opens
            openIn.SubmenuOpened += (_, e) => { if (e.OriginalSource == openIn) FillOpenIn(openIn.Items); };
            file.Add(openIn);
            file.Add(new Separator());
            file.Add(Item("Se_ttings…", null, () => app.ShowSettings()));
        }
        file.Add(new Separator());
        file.Add(standalone ? Item("C_lose", "Esc", Close) : Item("Cance_l: leave without the changes", "Esc", () => DialogResult = false));

        var delete = Item("_Delete the selected drawing", "Delete", ann.DeleteSelected, Icons.DeleteOne);
        var eraseAll = Item("_Erase all drawings", null, ann.ClearAll, Icons.Trash);
        var edit = MenuHead("_Edit",
            Item("_Undo", "Ctrl+Z", ann.Undo, Icons.Undo),
            Item("_Redo", "Ctrl+Y", ann.Redo, Icons.Redo),
            new Separator(), delete, eraseAll,
            new Separator(), Item("_Hide personal details (emails, phone numbers)", "Ctrl+H", () => _ = HideDetailsAsync()));
        edit.SubmenuOpened += (_, _) => { delete.IsEnabled = ann.HasSelection; eraseAll.IsEnabled = ann.HasDrawings; };

        var tools = MenuHead("_Tools");
        // The tool in use has its icon on the same blue as its button in the tool strip.
        var toolItems = new System.Collections.Generic.List<(Border icon, DrawTool tool)>();
        foreach (var (tool, name, key) in ToolMenu)
        {
            if (!ann.HasTool(tool)) continue;
            var t = tool;
            var item = Item(name, key, () => ann.SetTool(t, false), ToolIcons[tool]);
            var icon = new Border { Child = (UIElement)item.Icon, CornerRadius = new CornerRadius(4), Padding = new Thickness(2), Margin = new Thickness(-2) };
            item.Icon = icon;
            toolItems.Add((icon, tool));
            tools.Items.Add(item);
            if (tool is DrawTool.Select or DrawTool.Highlighter or DrawTool.Ellipse or DrawTool.Counter) tools.Items.Add(new Separator());
        }
        tools.Items.Add(new Separator());
        tools.Items.Add(Item("_Thicker, or bigger text", "]", () => ann.SizeStep(1)));
        tools.Items.Add(Item("Thi_nner, or smaller text", "[", () => ann.SizeStep(-1)));
        tools.SubmenuOpened += (_, _) => { foreach (var (icon, tool) in toolItems) icon.Background = ann.Tool == tool ? Kit.SelectedBrush : null; };

        var picture = MenuHead("_Picture",
            Item("_Crop", "C", () => ann.SetTool(DrawTool.Crop, false), Icons.Crop),
            Item("Turn _left", null, () => Turn(false), Icons.RotateLeft),
            Item("Turn _right", null, () => Turn(true), Icons.RotateRight),
            Item("Re_size…", null, () => ResizeMenu(resizeButton!), Icons.Resize),
            Item("Ca_nvas size…", null, () => CanvasMenu(canvasButton!), Icons.Canvas),
            new Separator(),
            Item("_Invert colors", null, Invert, Icons.Invert),
            grayItem = Item("_Grayscale", null, ToggleGrayscale, Icons.Grayscale));
        // While the picture is grayscale its icon sits on blue (as the tool in use does in the Tools menu) and it says so.
        var grayMark = new Border { Child = (UIElement)grayItem.Icon, CornerRadius = new CornerRadius(4), Padding = new Thickness(2), Margin = new Thickness(-2) };
        grayItem.Icon = grayMark;
        picture.SubmenuOpened += (_, _) =>
        {
            grayMark.Background = gray != null ? Kit.SelectedBrush : null;
            grayItem.Header = gray != null ? "_Grayscale is on: click for the colors" : "_Grayscale";
        };

        var level = new MenuItem { Header = "Zoom _level", Icon = new Border { Width = 16, Height = 16 } };     // an empty icon lines it up with the others
        double Now() => viewZoom * VisualTreeHelper.GetDpi(this).DpiScaleX * 100;
        foreach (int p in ZoomLevels)
        {
            int v = p;
            var li = Item(p == 100 ? "100% (actual size)" : $"{p}%", null, () => ZoomAt(v / 100.0 / VisualTreeHelper.GetDpi(this).DpiScaleX));
            li.IsCheckable = true;          // the theme only shows a check mark on checkable items
            level.Items.Add(li);
            level.SubmenuOpened += (_, _) => li.IsChecked = Math.Abs(Now() - v) < 0.5;
        }
        wheelItem = Item("Zoom with the mouse _wheel", null, () => SetWheelZoom(!S.WheelZoom));
        wheelItem.IsCheckable = true;
        wheelItem.IsChecked = S.WheelZoom;
        var view = MenuHead("_View",
            Item("Zoom _in", "Ctrl+Plus", () => ZoomAt(viewZoom * 1.25), Icons.Plus),
            Item("Zoom _out", "Ctrl+Minus", () => ZoomAt(viewZoom / 1.25), Icons.Minus),
            Item("_Fit in the window", "Ctrl+0", FitZoom, Icons.Fit),
            Item("_Actual size", "Ctrl+1", ActualSize),
            level,
            new Separator(),
            wheelItem);

        return MenuBar(MenuHead("_File", file.ToArray()), edit, tools, picture, view);
    }

    // ------------------------------------------------------------------ open in another app

    void ShowOpenIn(FrameworkElement target)
    {
        openInMenu = new ContextMenu { PlacementTarget = target, Placement = PlacementMode.Bottom };
        FillOpenIn(openInMenu.Items);
        openInMenu.IsOpen = true;
    }

    /// <summary>The picture apps (as in the capture menu's Open in); the picture goes to them with your drawing on it.</summary>
    void FillOpenIn(ItemCollection items)
    {
        items.Clear();
        var apps = EditorApps.Detect(S);
        foreach (var e in apps)
        {
            var item = new MenuItem { Header = e.Name };
            if (e.Icon != null) item.Icon = new Image { Source = e.Icon, Width = 16, Height = 16 };
            var entry = e;
            item.Click += (_, _) => OpenIn(entry);
            items.Add(item);
        }
        if (apps.Count == 0) items.Add(new MenuItem { Header = "No picture apps found", IsEnabled = false });
        items.Add(new Separator());
        var manage = new MenuItem { Header = "Choose which apps show…" };
        manage.Click += (_, _) => app.ShowSettings("Capture");
        items.Add(manage);
    }

    void OpenIn(EditorApps.Entry e)
    {
        try
        {
            EditorApps.Open(e, Output.TempFile(Flatten(), kind));
            Toast($"Opened in {e.Name}", 1.6);
        }
        catch (Exception ex)
        {
            Log.Error("editor open in", ex);
            Toast("Couldn't open it: " + ex.Message, 4);
        }
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (ann.IsTyping) return;
        // The menu bar (after Alt or a click) and the Open in list use the keys themselves: Esc there closes them, not the editor.
        if (HasKeys(menuBar) || openInMenu is { IsOpen: true }) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        bool ctrl = (mods & ModifierKeys.Control) != 0, shift = (mods & ModifierKeys.Shift) != 0;
        Action? a = key switch
        {
            Key.Escape => () => { if (!ann.Escape()) { if (standalone) Close(); else DialogResult = false; } },
            Key.C when ctrl && !shift => Copy,
            Key.S when ctrl && standalone => () => _ = SaveAsync(shift),
            Key.P when ctrl => Print,
            Key.H when ctrl && !shift => () => _ = HideDetailsAsync(),
            Key.S when ctrl => Done,
            Key.Enter when ctrl && !standalone => Done,
            Key.OemPlus or Key.Add when ctrl => () => ZoomAt(viewZoom * 1.25),
            Key.OemMinus or Key.Subtract when ctrl => () => ZoomAt(viewZoom / 1.25),
            Key.D0 or Key.NumPad0 when ctrl => FitZoom,
            Key.D1 or Key.NumPad1 when ctrl => ActualSize,
            _ => null,
        };
        if (a != null)
        {
            e.Handled = true;
            a();
            return;
        }
        if (ann.HandleKey(key, mods)) e.Handled = true;
    }

    /// <summary>Centered on the work area of the screen the mouse is on, never off its edges.</summary>
    void CenterOnScreen()
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        double k = mon.Scale;
        int w = (int)Math.Round(Width * k), h = (int)Math.Round(Height * k);
        var wa = mon.Work;
        int x = wa.Left + Math.Max(0, (wa.Width - w) / 2), y = wa.Top + Math.Max(0, (wa.Height - h) / 2);
        Native.SetWindowPos(hwnd, IntPtr.Zero, x, y, Math.Min(w, wa.Width), Math.Min(h, wa.Height), Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }

    /// <summary>Actual pixels when the picture fits, otherwise small enough to fit the window.</summary>
    void FitZoom()
    {
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double fit = Math.Min((viewer.ActualWidth - 50) / src.PixelWidth, (viewer.ActualHeight - 50) / src.PixelHeight);
        SetZoom(Math.Min(1 / dpi, fit));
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

    bool hiding;

    /// <summary>
    /// Finds the email addresses and phone numbers in the picture (Windows' own text recognition, on this computer) and
    /// pixelates them. Each is a pixelated area that can be moved, resized or deleted; Undo takes them all back.
    /// </summary>
    public async Task HideDetailsAsync()
    {
        if (hiding) return;
        hiding = true;
        Toast("Looking for email addresses and phone numbers…", 30);
        try
        {
            var found = await PersonalDetails.FindAsync(Shown);
            if (found == null) { Toast("Windows has no text-recognition language installed (Settings › Time & language › Language).", 4); return; }
            int n = ann.AddPixelAreas(found.Select(f => f.Area));
            Toast(n == 0 ? "No email addresses or phone numbers found. Use Pixelate (X) for anything else private."
                         : $"Pixelated {PersonalDetails.Describe(found)}. Check the rest; Ctrl+Z takes them back.", n == 0 ? 3.5 : 4.5);
            Log.Write($"Hide personal details: {PersonalDetails.Describe(found)} in a {Shown.PixelWidth}x{Shown.PixelHeight} picture");
        }
        catch (Exception ex) { Log.Error("hide details", ex); Toast("Couldn't read the picture: " + ex.Message, 4); }
        finally { hiding = false; }
    }

    void Toast(string text, double seconds)
    {
        toastText.Text = text;
        toast.BeginAnimation(OpacityProperty, null);
        toast.Opacity = 1;
        toastTimer.Stop();
        toastTimer.Interval = TimeSpan.FromSeconds(seconds);
        toastTimer.Start();
    }

    // ------------------------------------------------------------------ the picture

    /// <summary>The picture as it is shown (grayscale or not) with the drawings on it.</summary>
    BitmapSource Flatten() => FlattenOn(Shown);

    /// <summary><paramref name="pic"/> (the color picture or its grayscale copy) with the drawings on it.</summary>
    BitmapSource FlattenOn(BitmapSource pic)
    {
        ann.CommitText();
        if (!ann.HasDrawings) return pic;
        bool other = pic != Shown;
        if (other) { flattening = pic; img.Source = pic; ann.Refresh(); }
        try
        {
            content.UpdateLayout();
            var rtb = new RenderTargetBitmap(pic.PixelWidth, pic.PixelHeight, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(content);
            rtb.Freeze();
            return rtb;
        }
        finally
        {
            if (other) { flattening = null; img.Source = Shown; ann.Refresh(); }
        }
    }

    /// <summary>Shows a picture: <paramref name="color"/>, or its grayscale copy <paramref name="grayCopy"/> while Grayscale is on.</summary>
    void SetPicture(BitmapSource color, BitmapSource? grayCopy)
    {
        src = color;
        gray = grayCopy;
        img.Source = Shown;
        content.Width = color.PixelWidth;
        content.Height = color.PixelHeight;
        content.UpdateLayout();
        ann.Refresh();
        Kit.SetSelected(grayButton, gray != null);
    }

    /// <summary>A plain copy of a picture (32-bit, 96 dpi), changed by <paramref name="change"/> on the way.</summary>
    static BitmapSource Plain(BitmapSource b, Action<byte[]>? change = null)
    {
        BitmapSource c = b.Format == PixelFormats.Bgra32 ? b : new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0);
        int w = c.PixelWidth, h = c.PixelHeight, stride = w * 4;
        var px = new byte[stride * h];
        c.CopyPixels(px, stride, 0);
        change?.Invoke(px);
        var r = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, stride);
        r.Freeze();
        return r;
    }

    /// <summary>The crop tool: keeps part of the picture; the drawings stay where they were on it.</summary>
    void CropTo(Rect r)
    {
        var pr = Annotator.PixelRect(r, 1);
        if (!Annotator.Fit(src, ref pr)) return;
        BitmapSource old = src, cut = Plain(new CroppedBitmap(src, pr));
        BitmapSource? oldGray = gray, cutGray = gray != null ? Plain(new CroppedBitmap(gray, pr)) : null;
        var by = new Vector(-pr.X, -pr.Y);
        void Do() { SetPicture(cut, cutGray); ann.ShiftAll(by); }
        void Undo() { SetPicture(old, oldGray); ann.ShiftAll(-by); }
        Do();
        ann.PushOp(Undo, Do);
    }

    /// <summary>
    /// A new picture made by <paramref name="make"/> from the old one with the drawings on it (they become part of it).
    /// Undo brings both back. While Grayscale is on, a color one is made as well, for when the colors come back.
    /// </summary>
    void Replace(Func<BitmapSource, BitmapSource> make, string message)
    {
        BitmapSource old = src, next = make(FlattenOn(src));
        BitmapSource? oldGray = gray, nextGray = gray != null ? make(FlattenOn(gray)) : null;
        var marks = ann.TakeAll();
        void Do() { ann.TakeAll(); SetPicture(next, nextGray); }
        void Undo() { SetPicture(old, oldGray); ann.PutBack(marks); }
        SetPicture(next, nextGray);
        ann.PushOp(Undo, Do);
        Toast(message + (marks.Count > 0 ? "  ·  your drawings are part of the picture now (Ctrl+Z undoes it)" : ""), marks.Count > 0 ? 2.6 : 1.4);
    }

    void Turn(bool right)
    {
        Replace(b => Plain(new TransformedBitmap(b, new RotateTransform(right ? 90 : 270))), right ? "Turned right" : "Turned left");
        FitZoom();
    }

    void ResizeTo(int w, int h)
    {
        if (w == src.PixelWidth && h == src.PixelHeight) return;
        Replace(flat =>
        {
            var dv = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.HighQuality);
            using (var dc = dv.RenderOpen()) dc.DrawImage(flat, new Rect(0, 0, w, h));
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            return Plain(rtb);
        }, $"Resized to {w} × {h} px");
        FitZoom();
    }

    /// <summary>Changes the picture's colors (the drawings keep theirs).</summary>
    void Recolor(Action<byte[]> change, string message)
    {
        ann.CommitText();
        BitmapSource old = src, next = Plain(src, change);
        BitmapSource? oldGray = gray, nextGray = gray != null ? Plain(gray, change) : null;
        void Do() => SetPicture(next, nextGray);
        void Undo() => SetPicture(old, oldGray);
        Do();
        ann.PushOp(Undo, Do);
        Toast(message + "  (Ctrl+Z undoes it)", 1.6);
    }

    void Invert() => Recolor(px =>
    {
        for (int i = 0; i < px.Length; i += 4)
        {
            px[i] = (byte)(255 - px[i]);
            px[i + 1] = (byte)(255 - px[i + 1]);
            px[i + 2] = (byte)(255 - px[i + 2]);
        }
    }, "Colors inverted");

    static byte Luma(byte r, byte g, byte b) => (byte)((r * 77 + g * 150 + b * 29 + 128) >> 8);

    static void GrayPixels(byte[] px)
    {
        for (int i = 0; i < px.Length; i += 4) px[i] = px[i + 1] = px[i + 2] = Luma(px[i + 2], px[i + 1], px[i]);
    }

    /// <summary>Grayscale on, or off again: the colors come back, with whatever was done to the picture meanwhile.</summary>
    void ToggleGrayscale()
    {
        ann.CommitText();
        BitmapSource color = src;
        BitmapSource? before = gray, after = gray == null ? Plain(src, GrayPixels) : null;
        void Do() => SetPicture(color, after);
        void Undo() => SetPicture(color, before);
        Do();
        ann.PushOp(Undo, Do);
        Toast(after != null ? "Grayscale  ·  click Grayscale again for the colors" : "The colors are back", 1.8);
    }

    /// <summary>The picture on a bigger canvas: <paramref name="l"/>, <paramref name="t"/>, <paramref name="r"/> and <paramref name="b"/> pixels more at the sides, in <paramref name="fill"/>.</summary>
    static BitmapSource Grown(BitmapSource pic, int l, int t, int r, int b, Color fill)
    {
        var old = Plain(pic);
        int ow = old.PixelWidth, oh = old.PixelHeight, w = ow + l + r, h = oh + t + b;
        var opx = new byte[ow * 4 * oh];
        old.CopyPixels(opx, ow * 4, 0);
        var px = new byte[w * 4 * h];
        for (int i = 0; i < px.Length; i += 4) { px[i] = fill.B; px[i + 1] = fill.G; px[i + 2] = fill.R; px[i + 3] = 255; }
        for (int y = 0; y < oh; y++) Buffer.BlockCopy(opx, y * ow * 4, px, ((y + t) * w + l) * 4, ow * 4);
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>Adds space around the picture; the drawings stay where they were on it.</summary>
    void AddCanvas(int l, int t, int r, int b, Color fill)
    {
        ann.CommitText();
        BitmapSource old = src, next = Grown(src, l, t, r, b, fill);
        byte y = Luma(fill.R, fill.G, fill.B);
        BitmapSource? oldGray = gray, nextGray = gray != null ? Grown(gray, l, t, r, b, Color.FromRgb(y, y, y)) : null;
        var by = new Vector(l, t);
        void Do() { SetPicture(next, nextGray); ann.ShiftAll(by); }
        void Undo() { SetPicture(old, oldGray); ann.ShiftAll(-by); }
        Do();
        ann.PushOp(Undo, Do);
        FitZoom();
        Toast($"The canvas is now {next.PixelWidth} × {next.PixelHeight} pixels  (Ctrl+Z undoes it)", 2);
    }

    // The canvas size choices, kept while the app runs.
    static int canvasUnit;              // 0 pixels, 1 inches, 2 centimeters
    static bool canvasSame = true;      // the same on every side
    static int canvasFill;              // 0 white, 1 black, 2 the drawing color

    static double PerUnit(int u) => u switch { 1 => 96, 2 => 96 / 2.54, _ => 1 };
    static string InUnit(double px, int u) => u == 0 ? Math.Round(px).ToString(CultureInfo.InvariantCulture) : (px / PerUnit(u)).ToString("0.##", CultureInfo.InvariantCulture);

    static double? ReadAmount(TextBox b)
    {
        string t = b.Text.Trim().Replace(',', '.');
        if (t.Length == 0) return 0;
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v >= 0 && v < 100000 ? v : null;
    }

    /// <summary>Make the canvas bigger: the space to add on each side (or the same on all) in pixels, inches or centimeters, and its color.</summary>
    void CanvasMenu(FrameworkElement target)
    {
        int w0 = src.PixelWidth, h0 = src.PixelHeight;
        string[] unitNames = { "pixels", "inches", "cm" };
        string[] sideNames = { "Top", "Left", "Right", "Bottom" };
        var boxes = new TextBox[4];
        var cells = new FrameworkElement[4];
        for (int i = 0; i < 4; i++)
        {
            var (cell, box) = DecimalBox("0", $"Space to add at the {sideNames[i].ToLowerInvariant()}");
            boxes[i] = box;
            var label = Kit.Label(sideNames[i], 12);
            label.Foreground = Kit.DimText;
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.Margin = new Thickness(0, 0, 0, 2);
            var stack = new StackPanel { Margin = new Thickness(4) };
            stack.Children.Add(label);
            stack.Children.Add(cell);
            cells[i] = stack;
        }
        var note = Kit.Hint("");
        note.Margin = new Thickness(2, 8, 0, 8);
        int[]? Pixels()
        {
            var r = new int[4];
            for (int i = 0; i < 4; i++)
            {
                if (ReadAmount(boxes[i]) is not double v) return null;
                r[i] = (int)Math.Round(v * PerUnit(canvasUnit));
            }
            return r;
        }
        void Update()
        {
            if (Pixels() is not int[] p) { note.Text = "Type numbers in the boxes (0 or more)"; return; }
            int w = w0 + p[1] + p[2], h = h0 + p[0] + p[3];
            string inUnits = canvasUnit == 0 ? "" : $"  ({InUnit(w, canvasUnit)} × {InUnit(h, canvasUnit)} {unitNames[canvasUnit]})";
            note.Text = w > 16000 || h > 16000 ? $"Too big: {w} × {h} pixels (16000 at most each way)" : $"New size: {w} × {h} pixels{inUnits}";
        }
        bool syncing = false;
        foreach (var box in boxes)
        {
            var b = box;
            b.TextChanged += (_, _) =>
            {
                if (canvasSame && !syncing)
                {
                    syncing = true;
                    foreach (var other in boxes) if (other != b) other.Text = b.Text;
                    syncing = false;
                }
                Update();
            };
        }

        void Apply()
        {
            if (Pixels() is not int[] p) { Toast("Type numbers in the boxes (0 or more)", 2); return; }
            int w = w0 + p[1] + p[2], h = h0 + p[0] + p[3];
            if (w > 16000 || h > 16000) { Toast("That's too big: 16000 pixels at most each way", 2); return; }
            if (p.All(v => v == 0)) { Toast("Type how much space to add on at least one side", 2); return; }
            var c = ann.Color;
            var fill = canvasFill switch { 1 => Colors.Black, 2 => Color.FromRgb(c.R, c.G, c.B), _ => Colors.White };
            ann.ClosePopup();
            AddCanvas(p[1], p[0], p[2], p[3], fill);
        }
        foreach (var b in boxes)
            b.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Apply(); } else if (e.Key == Key.Escape) { e.Handled = true; ann.ClosePopup(); } };

        var panel = new StackPanel { Width = 330 };
        var head = Kit.Hint($"Now {w0} × {h0} pixels. Add space on every side, or only on the sides you choose.");
        head.Margin = new Thickness(2, 0, 0, 8);
        panel.Children.Add(head);

        // Pixels, inches or centimeters: changing it converts what is typed.
        var unitChips = new Border[3];
        var unitRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        var unitLabel = Kit.Label("In  ", 13);
        unitLabel.Width = 52;
        unitRow.Children.Add(unitLabel);
        for (int u = 0; u < 3; u++)
        {
            int unit = u;
            string tip = u switch { 1 => "96 pixels to the inch (as a picture prints at its own size)", 2 => "96 pixels to the inch: about 38 to the centimeter", _ => "The picture's own pixels" };
            unitChips[u] = Kit.Chip(unitNames[u], tip, () =>
            {
                if (unit == canvasUnit) return;
                var px = boxes.Select(b => ReadAmount(b) is double v ? v * PerUnit(canvasUnit) : (double?)null).ToArray();
                canvasUnit = unit;
                syncing = true;
                for (int i = 0; i < 4; i++) if (px[i] is double v) boxes[i].Text = InUnit(v, unit);
                syncing = false;
                for (int i = 0; i < 3; i++) Kit.SetSelected(unitChips[i], i == unit);
                Update();
            }, u == canvasUnit);
            unitRow.Children.Add(unitChips[u]);
        }
        panel.Children.Add(unitRow);

        Border same = null!;
        same = Kit.Chip("Same on every side", "On: what you type goes on all four sides. Off: type each side (0 for none).", () =>
        {
            canvasSame = !canvasSame;
            Kit.SetSelected(same, canvasSame);
            if (canvasSame) boxes[0].Text = boxes.FirstOrDefault(b => ReadAmount(b) is double v && v > 0)?.Text ?? boxes[0].Text;
        }, canvasSame);
        var sameRow = Kit.Row(same);
        sameRow.Margin = new Thickness(52, 2, 0, 4);
        panel.Children.Add(sameRow);

        // The four sides around the picture.
        var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Center };
        for (int i = 0; i < 3; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        void At(FrameworkElement e, int row, int col) { Grid.SetRow(e, row); Grid.SetColumn(e, col); grid.Children.Add(e); }
        At(cells[0], 0, 1);
        At(cells[1], 1, 0);
        At(cells[2], 1, 2);
        At(cells[3], 2, 1);
        At(new Border
        {
            Width = 74, Height = 48, Margin = new Thickness(6), BorderBrush = Kit.DimText, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(3),
            Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = "picture", Foreground = Kit.DimText, FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        }, 1, 1);
        panel.Children.Add(grid);

        // The new space's color.
        var c0 = ann.Color;
        (string name, Color color)[] fills = { ("White", Colors.White), ("Black", Colors.Black), ("Drawing color", Color.FromRgb(c0.R, c0.G, c0.B)) };
        var fillChips = new Border[3];
        var fillRow = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        var fillLabel = Kit.Label("Color  ", 13);
        fillLabel.Width = 52;
        fillRow.Children.Add(fillLabel);
        for (int i = 0; i < 3; i++)
        {
            int f = i;
            fillChips[i] = Kit.Button(Kit.Row(Kit.Swatch(fills[i].color, 15), Kit.Label(" " + fills[i].name, 13)), $"Fill the new space with {(i == 2 ? "the drawing color" : fills[i].name.ToLowerInvariant())}", () =>
            {
                canvasFill = f;
                for (int j = 0; j < 3; j++) Kit.SetSelected(fillChips[j], j == f);
            });
            fillChips[i].Padding = new Thickness(2, 0, 8, 0);
            Kit.SetSelected(fillChips[i], i == canvasFill);
            fillRow.Children.Add(fillChips[i]);
        }
        panel.Children.Add(fillRow);
        panel.Children.Add(note);
        panel.Children.Add(Kit.Row(Kit.Chip("Make it bigger", "Add the space (Enter); Ctrl+Z undoes it", Apply, true)));
        Update();
        ann.ShowPopup(target, panel, PlacementMode.Right);
        var first = boxes[0];
        first.Dispatcher.BeginInvoke(() => { first.Focus(); first.SelectAll(); }, DispatcherPriority.Input);
    }

    /// <summary>A small box for an amount that may have decimals.</summary>
    static (Border, TextBox) DecimalBox(string value, string tip)
    {
        var box = new TextBox
        {
            Style = TextMark.PlainStyle, Template = TextMark.PlainTemplate, Width = 56, Foreground = Brushes.White, CaretBrush = Brushes.White,
            FontSize = 14, Background = Brushes.Transparent, BorderThickness = new Thickness(0), MaxLength = 7, Text = value,
            VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right, ToolTip = tip,
        };
        box.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(ch => char.IsDigit(ch) || ch is '.' or ',');
        box.GotKeyboardFocus += (_, _) => box.SelectAll();
        // A click into the box selects what is in it (so typing replaces it); once in, clicks place the caret as usual.
        box.PreviewMouseLeftButtonDown += (_, e) => { if (!box.IsKeyboardFocusWithin) { box.Focus(); e.Handled = true; } };
        return (new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(7, 4, 7, 4), Child = box, VerticalAlignment = VerticalAlignment.Center,
        }, box);
    }

    /// <summary>Width and height in pixels (kept in proportion, or not), or a percentage.</summary>
    void ResizeMenu(FrameworkElement target)
    {
        int w0 = src.PixelWidth, h0 = src.PixelHeight;
        bool keep = true, syncing = false;
        var wBox = NumberBox(w0, "Width in pixels");
        var hBox = NumberBox(h0, "Height in pixels");
        void Sync(TextBox from, TextBox to, double ratio)
        {
            if (syncing || !keep || !int.TryParse(from.Text, out int v) || v <= 0) return;
            syncing = true;
            to.Text = Math.Max(1, (int)Math.Round(v * ratio)).ToString();
            syncing = false;
        }
        ((TextBox)wBox.Child).TextChanged += (_, _) => Sync((TextBox)wBox.Child, (TextBox)hBox.Child, (double)h0 / w0);
        ((TextBox)hBox.Child).TextChanged += (_, _) => Sync((TextBox)hBox.Child, (TextBox)wBox.Child, (double)w0 / h0);

        void Apply()
        {
            if (!int.TryParse(((TextBox)wBox.Child).Text, out int w) || !int.TryParse(((TextBox)hBox.Child).Text, out int h) ||
                w < 1 || h < 1 || w > 16000 || h > 16000)
            {
                Toast("Type a width and height from 1 to 16000 pixels", 2);
                return;
            }
            ann.ClosePopup();
            ResizeTo(w, h);
        }
        foreach (var b in new[] { wBox, hBox })
            ((TextBox)b.Child).PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Apply(); } else if (e.Key == Key.Escape) { e.Handled = true; ann.ClosePopup(); } };

        var panel = new StackPanel { MinWidth = 270 };
        var head = Kit.Hint($"Now {w0} × {h0} pixels");
        head.Margin = new Thickness(2, 0, 0, 8);
        panel.Children.Add(head);
        var size = Kit.Row(wBox, Kit.Label("  ×  ", 14), hBox, Kit.Label("  pixels", 13));
        size.Margin = new Thickness(0, 0, 0, 8);
        panel.Children.Add(size);
        Border keepChip = null!;
        keepChip = Kit.Chip("Keep proportions", "Change the width and height together", () =>
        {
            keep = !keep;
            Kit.SetSelected(keepChip, keep);
            if (keep) Sync((TextBox)wBox.Child, (TextBox)hBox.Child, (double)h0 / w0);
        }, keep);
        var keepRow = Kit.Row(keepChip);
        keepRow.Margin = new Thickness(0, 0, 0, 8);
        panel.Children.Add(keepRow);
        var pct = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        foreach (int p in new[] { 25, 50, 75, 150, 200 })
            pct.Children.Add(Kit.Chip($"{p}%", $"{Math.Max(1, (int)Math.Round(w0 * p / 100.0))} × {Math.Max(1, (int)Math.Round(h0 * p / 100.0))} pixels", () =>
            {
                syncing = true;
                ((TextBox)wBox.Child).Text = Math.Max(1, (int)Math.Round(w0 * p / 100.0)).ToString();
                ((TextBox)hBox.Child).Text = Math.Max(1, (int)Math.Round(h0 * p / 100.0)).ToString();
                syncing = false;
            }));
        panel.Children.Add(pct);
        var go = Kit.Row(Kit.Chip("Resize", "Resize the picture (Enter); drawings become part of it", Apply, true));
        panel.Children.Add(go);
        ann.ShowPopup(target, panel, PlacementMode.Right);
        var first = (TextBox)wBox.Child;
        first.Dispatcher.BeginInvoke(() => { first.Focus(); first.SelectAll(); }, DispatcherPriority.Input);
    }

    static Border NumberBox(int value, string tip)
    {
        var box = new TextBox
        {
            Style = TextMark.PlainStyle, Template = TextMark.PlainTemplate, Width = 64, Foreground = Brushes.White, CaretBrush = Brushes.White,
            FontSize = 14, Background = Brushes.Transparent, BorderThickness = new Thickness(0), MaxLength = 5, Text = value.ToString(),
            VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right, ToolTip = tip,
        };
        box.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsDigit);
        return new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(7, 4, 7, 4), Child = box, VerticalAlignment = VerticalAlignment.Center,
        };
    }

    // ------------------------------------------------------------------ done, copy, save

    /// <summary>The "Draw on it" dialog: hands the changed picture back.</summary>
    void Done()
    {
        if (standalone) return;
        var flat = Flatten();
        if (ann.LastChange == null) { DialogResult = false; return; }      // nothing changed
        Result = flat;
        DialogResult = true;
    }

    void Copy() => Toast(Output.CopyImage(Flatten()) ? "Copied to the clipboard" : "The clipboard is busy; try again", 1.6);

    void Print()
    {
        ann.CommitText();
        try { if (Output.Print(Flatten(), "Ready Zoom and Record picture", app, this)) Toast("Sent to the printer", 1.6); }
        catch (Exception ex) { Log.Error("editor print", ex); Toast("Couldn't print: " + ex.Message, 4); }
    }

    /// <summary>Saves the picture with the drawings; Save after the first time saves over that file. False when it wasn't saved.</summary>
    async Task<bool> SaveAsync(bool ask)
    {
        if (saving) return false;
        saving = true;
        try
        {
            var bmp = Flatten();
            var saved = ask ? await Output.SaveAsAsync(bmp, S, kind, windowTitle, this)
                : savedPath != null ? await Output.SaveToAsync(bmp, S, savedPath, this, kind)
                : await Output.SaveAsync(bmp, S, kind, windowTitle, this);
            if (saved == null) return false;
            savedPath = saved.Path;
            savedAt = ann.LastChange;
            app.NotifySaved(saved);
            Toast("Saved " + Path.GetFileName(saved.Path), 2);
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex)
        {
            Log.Error("editor save", ex);
            Toast("Couldn't save: " + ex.Message, 4);
            return false;
        }
        finally { saving = false; }
    }

    /// <summary>Whether closing would lose something: on its own, a picture that was never saved or changed since; opened
    /// with Draw on it, drawing not yet handed back to the capture menu.</summary>
    public bool HasUnsavedWork()
    {
        if (closeAnyway || !IsVisible) return false;
        ann.CommitText();
        return standalone ? !(savedPath != null && ann.LastChange == savedAt) : ann.LastChange != null;
    }

    /// <summary>The app is about to close: asks whether to save the picture first. Yes saves it as Save does (the first time,
    /// to the capture folder). False when the user wants the app to stay open, or the picture couldn't be saved.</summary>
    public async Task<bool> AskBeforeAppCloses()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        string question = !standalone ? "Save this picture with your drawing before Ready Zoom and Record closes? It goes in your capture folder."
            : savedPath == null ? "Save this picture before Ready Zoom and Record closes? It goes in your capture folder."
            : $"Save your changes to {Path.GetFileName(savedPath)} before Ready Zoom and Record closes?";
        var r = MessageBox.Show(this, question + "\n\nNo closes without saving it. Cancel keeps Ready Zoom and Record open.",
            "Ready Zoom and Record", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning, MessageBoxResult.Yes);
        if (r == MessageBoxResult.Cancel) return false;
        if (r == MessageBoxResult.No) return true;
        return await SaveAsync(false);
    }

    /// <summary>The editor on its own asks before a picture that was never saved, or changed since, is closed.</summary>
    void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!standalone || closeAnyway || app.Exiting) return;
        ann.CommitText();
        if (savedPath != null && ann.LastChange == savedAt) return;
        if (fromFile && savedPath == null && ann.LastChange == null) return;     // the file is already saved, and unchanged
        var r = MessageBox.Show(this, savedPath == null ? "Save this picture before closing?" : "Save your changes before closing?",
            "Ready Zoom and Record", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (r == MessageBoxResult.No) return;
        e.Cancel = true;
        if (r == MessageBoxResult.Yes) _ = SaveThenClose();
    }

    async Task SaveThenClose()
    {
        if (!await SaveAsync(false)) return;
        closeAnyway = true;
        Close();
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
