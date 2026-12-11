using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Path = System.IO.Path;

namespace ReadyZoom;

/// <summary>
/// The pictures and videos saved lately, newest first, kept in history.json beside settings.json. Only the file paths
/// are kept: the files stay where they were saved, and ones that have been moved or deleted drop off the list.
/// </summary>
internal static class CaptureHistory
{
    public sealed record Entry(string Path, DateTime Saved);

    const int Max = 100;
    static readonly object gate = new();
    static string FilePath => Path.Combine(Log.Folder, "history.json");

    /// <summary>Raised (on any thread) when the list changes.</summary>
    public static event Action? Changed;

    static readonly string[] VideoExtensions = { ".mp4", ".webm", ".gif" };
    public static bool IsVideo(string path) => VideoExtensions.Contains(Path.GetExtension(path).ToLowerInvariant()) && !IsGif(path);
    public static bool IsGif(string path) => Path.GetExtension(path).Equals(".gif", StringComparison.OrdinalIgnoreCase);

    /// <summary>Puts a saved file at the top of the list.</summary>
    public static void Add(string path)
    {
        try
        {
            lock (gate)
            {
                var list = Read();
                list.RemoveAll(e => string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase));
                list.Insert(0, new Entry(path, DateTime.Now));
                if (list.Count > Max) list.RemoveRange(Max, list.Count - Max);
                Write(list);
            }
            Changed?.Invoke();
        }
        catch (Exception ex) { Log.Error("history add", ex); }
    }

    /// <summary>The files on the list that are still there, newest first.</summary>
    public static List<Entry> Load()
    {
        try
        {
            lock (gate)
            {
                var list = Read();
                int before = list.Count;
                list.RemoveAll(e => !File.Exists(e.Path));
                if (list.Count != before) Write(list);
                return list;
            }
        }
        catch (Exception ex) { Log.Error("history load", ex); return new List<Entry>(); }
    }

    /// <summary>
    /// The first time (no list yet): the newest pictures and videos already in the captures and videos folders, so the
    /// list starts with what was saved before it existed.
    /// </summary>
    public static void SeedIfNew(string captures, bool captureSubfolders, string videos)
    {
        try
        {
            lock (gate)
            {
                if (File.Exists(FilePath)) return;
                var exts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff", ".gif", ".mp4", ".webm" };
                var files = new List<FileInfo>();
                void Scan(string dir, bool sub)
                {
                    if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
                    var d = new DirectoryInfo(dir);
                    files.AddRange(d.EnumerateFiles().Where(f => exts.Contains(f.Extension)));
                    if (sub) foreach (var c in d.EnumerateDirectories()) files.AddRange(c.EnumerateFiles().Where(f => exts.Contains(f.Extension)));
                }
                Scan(captures, captureSubfolders);
                if (!string.Equals(Path.GetFullPath(videos), Path.GetFullPath(captures), StringComparison.OrdinalIgnoreCase)) Scan(videos, false);
                Write(files.OrderByDescending(f => f.LastWriteTime).Take(Max).Select(f => new Entry(f.FullName, f.LastWriteTime)).ToList());
            }
        }
        catch (Exception ex) { Log.Error("history seed", ex); }
    }

    /// <summary>Takes a file off the list (the file itself stays).</summary>
    public static void Remove(string path)
    {
        try
        {
            lock (gate)
            {
                var list = Read();
                list.RemoveAll(e => string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase));
                Write(list);
            }
            Changed?.Invoke();
        }
        catch (Exception ex) { Log.Error("history remove", ex); }
    }

    /// <summary>Empties the list (the files themselves stay).</summary>
    public static void Clear()
    {
        try { lock (gate) Write(new List<Entry>()); Changed?.Invoke(); }
        catch (Exception ex) { Log.Error("history clear", ex); }
    }

    static List<Entry> Read()
    {
        if (!File.Exists(FilePath)) return new List<Entry>();
        try { return JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(FilePath)) ?? new List<Entry>(); }
        catch (Exception ex) { Log.Error("history read", ex); return new List<Entry>(); }
    }

    static void Write(List<Entry> list)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, FilePath, true);
    }

    /// <summary>A picture file as a 96 DPI BGRA picture, the way captures are, for the editor and the clipboard.</summary>
    public static BitmapSource LoadPicture(string path)
    {
        var img = new BitmapImage();
        img.BeginInit();
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        img.UriSource = new Uri(path);
        img.EndInit();
        var conv = new FormatConvertedBitmap(img, PixelFormats.Bgra32, null, 0);
        int w = conv.PixelWidth, h = conv.PixelHeight;
        var px = new byte[w * h * 4];
        conv.CopyPixels(px, w * 4, 0);
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        bmp.Freeze();
        return bmp;
    }
}

/// <summary>Recent captures and recordings: a thumbnail of each saved file, to open, edit, copy or find again.</summary>
internal sealed class HistoryWindow : Window
{
    static HistoryWindow? open;
    readonly App app;
    readonly WrapPanel cards = new() { Margin = new Thickness(18, 4, 10, 18) };
    readonly TextBlock empty = new()
    {
        Text = "Nothing saved yet. Pictures and videos you save show up here, newest first.",
        FontSize = 14, Margin = new Thickness(22, 20, 22, 20), TextWrapping = TextWrapping.Wrap,
    };
    readonly TextBlock count = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
    bool reloadQueued;

    public static void ShowFor(App app)
    {
        if (open == null) { open = new HistoryWindow(app); open.Closed += (_, _) => open = null; }
        open.Show();
        if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
        open.Activate();
    }

    HistoryWindow(App app)
    {
        this.app = app;
        Title = "Recent captures and recordings";
        ThemeMode = ThemeMode.System;
        if (app.WindowIcon != null) Icon = app.WindowIcon;
        Width = 1010; Height = 700; MinWidth = 520; MinHeight = 360;      // four cards across
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var head = new DockPanel { Margin = new Thickness(22, 16, 22, 8) };
        var clear = new Button { Content = "Clear the list", Padding = new Thickness(12, 5, 12, 5), ToolTip = "Empties this list. The files stay where they are." };
        clear.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Clear the list of recent captures and recordings? The files themselves stay where they are.", "Ready Zoom and Record",
                                MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK) CaptureHistory.Clear();
        };
        DockPanel.SetDock(clear, Dock.Right);
        head.Children.Add(clear);
        var title = new StackPanel { Orientation = Orientation.Horizontal };
        title.Children.Add(new TextBlock { Text = "Recent", FontSize = 24, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        count.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        title.Children.Add(count);
        head.Children.Add(title);
        var hint = new TextBlock
        {
            Text = "Double-click to open. Right-click for more. Only saved files are listed; the list keeps the last 100.",
            FontSize = 12, Margin = new Thickness(22, 0, 22, 6), TextWrapping = TextWrapping.Wrap,
        };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");

        var top = new StackPanel();
        top.Children.Add(head);
        top.Children.Add(hint);
        var body = new StackPanel();
        body.Children.Add(empty);
        body.Children.Add(cards);
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        root.Children.Add(scroll);
        Content = root;

        CaptureHistory.Changed += OnChanged;
        Closed += (_, _) => CaptureHistory.Changed -= OnChanged;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
        Reload();
    }

    void OnChanged()
    {
        if (reloadQueued) return;
        reloadQueued = true;
        Dispatcher.BeginInvoke(() => { reloadQueued = false; Reload(); });
    }

    void Reload()
    {
        var list = CaptureHistory.Load();
        cards.Children.Clear();
        empty.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        count.Text = list.Count == 0 ? "" : list.Count == 1 ? "1 file" : $"{list.Count} files";
        foreach (var e in list) cards.Children.Add(Card(e));
    }

    const double ThumbW = 200, ThumbH = 124;

    FrameworkElement Card(CaptureHistory.Entry e)
    {
        string path = e.Path;
        bool video = CaptureHistory.IsVideo(path);
        var thumb = new Image { Width = ThumbW, Height = ThumbH, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(thumb, BitmapScalingMode.HighQuality);
        var placeholder = new TextBlock
        {
            Text = video ? "" : "", FontFamily = Kit.Glyphs, FontSize = 30, Opacity = 0.5,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        var frame = new Grid { Width = ThumbW, Height = ThumbH };
        frame.Children.Add(placeholder);
        frame.Children.Add(thumb);
        if (video)
            frame.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)), CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 1, 5, 2),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(6),
                Child = Badge(Path.GetExtension(path).TrimStart('.').ToUpperInvariant()),
            });
        _ = LoadThumbAsync(path, video, thumb, placeholder);

        var name = new TextBlock { Text = Path.GetFileName(path), FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 8, 0, 0), ToolTip = path };
        long bytes = 0;
        try { bytes = new FileInfo(path).Length; } catch { }
        var meta = new TextBlock { Text = $"{When(e.Saved)}  ·  {SizeText.Bytes(bytes)}", FontSize = 11, Margin = new Thickness(0, 2, 0, 0) };
        meta.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(Small("", video ? "Open in your video player" : "Open in your picture viewer", () => Open(path)));
        if (!video) buttons.Children.Add(Small("", "Edit in Ready Zoom and Record (saved as a new file)", () => Edit(path)));
        buttons.Children.Add(Small("", video ? "Copy the file, to paste into a folder, chat or email" : "Copy the picture", () => Copy(path, video)));
        buttons.Children.Add(Small("", "Show it in its folder", () => App.ShowInFolder(path)));
        buttons.Children.Add(Small("", "Take it off this list (the file stays)", () => CaptureHistory.Remove(path)));

        var stack = new StackPanel { Width = ThumbW };
        var thumbBorder = new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = frame, Cursor = Cursors.Hand };
        thumbBorder.SetResourceReference(Border.BackgroundProperty, "ControlFillColorSecondaryBrush");
        thumbBorder.MouseLeftButtonDown += (_, ev) => { if (ev.ClickCount == 2) { ev.Handled = true; Open(path); } };
        stack.Children.Add(thumbBorder);
        stack.Children.Add(name);
        stack.Children.Add(meta);
        stack.Children.Add(buttons);

        var card = new Border { Padding = new Thickness(10), Margin = new Thickness(0, 0, 10, 10), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Child = stack };
        card.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");

        var menu = new ContextMenu();
        void Item(string text, Action a) { var mi = new MenuItem { Header = text }; mi.Click += (_, _) => a(); menu.Items.Add(mi); }
        Item("Open", () => Open(path));
        if (!video) Item("Edit in Ready Zoom and Record", () => Edit(path));
        Item(video ? "Copy the file" : "Copy the picture", () => Copy(path, video));
        Item("Copy the file's path", () => Output.CopyText(path));
        Item("Show in folder", () => App.ShowInFolder(path));
        menu.Items.Add(new Separator());
        Item("Take off this list", () => CaptureHistory.Remove(path));
        card.ContextMenu = menu;
        return card;
    }

    /// <summary>A camera glyph and the file type, for a video's thumbnail.</summary>
    static TextBlock Badge(string type)
    {
        var t = new TextBlock { FontSize = 11, Foreground = Brushes.White };
        t.Inlines.Add(new System.Windows.Documents.Run("\uE714") { FontFamily = Kit.Glyphs, BaselineAlignment = BaselineAlignment.Center });
        t.Inlines.Add(new System.Windows.Documents.Run("  " + type) { FontFamily = new FontFamily("Segoe UI") });
        return t;
    }

    static Button Small(string glyph, string tip, Action a)
    {
        var b = new Button
        {
            Content = new TextBlock { Text = glyph, FontFamily = Kit.Glyphs, FontSize = 14 },
            Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 4, 0), ToolTip = tip, MinWidth = 0,
        };
        b.Click += (_, _) => a();
        return b;
    }

    static string When(DateTime t)
    {
        if (t.Date == DateTime.Today) return "Today " + t.ToString("t");
        if (t.Date == DateTime.Today.AddDays(-1)) return "Yesterday " + t.ToString("t");
        return t.ToString("MMM d") + (t.Year != DateTime.Now.Year ? t.ToString(", yyyy") : "") + " " + t.ToString("t");
    }

    async Task LoadThumbAsync(string path, bool video, Image target, UIElement placeholder)
    {
        try
        {
            BitmapSource? src = video ? await ShellThumbAsync(path) : await Task.Run(() => PictureThumb(path));
            if (src == null) return;
            target.Source = src;
            placeholder.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex) { Log.Error("history thumbnail", ex); }
    }

    static BitmapSource PictureThumb(string path)
    {
        var img = new BitmapImage();
        img.BeginInit();
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.DecodePixelWidth = (int)(ThumbW * 2);
        img.UriSource = new Uri(path);
        img.EndInit();
        img.Freeze();
        return img;
    }

    /// <summary>The thumbnail Windows makes for a video (as File Explorer shows it).</summary>
    static async Task<BitmapSource?> ShellThumbAsync(string path)
    {
        var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
        using var t = await file.GetThumbnailAsync(Windows.Storage.FileProperties.ThumbnailMode.SingleItem, (uint)(ThumbW * 2),
                                                   Windows.Storage.FileProperties.ThumbnailOptions.ResizeThumbnail);
        if (t == null || t.Size == 0) return null;
        using var s = t.AsStreamForRead();
        var ms = new MemoryStream();
        await s.CopyToAsync(ms);
        ms.Position = 0;
        var img = new BitmapImage();
        img.BeginInit();
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.StreamSource = ms;
        img.EndInit();
        img.Freeze();
        return img;
    }

    void Open(string path)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error("history open", ex); MessageBox.Show(this, "That file couldn't be opened: " + ex.Message, "Ready Zoom and Record"); }
    }

    void Edit(string path)
    {
        try
        {
            var bmp = CaptureHistory.LoadPicture(path);
            var ed = new ImageEditorWindow(app, bmp, standalone: true, kind: "Edited", windowTitle: Path.GetFileNameWithoutExtension(path), fromFile: true);
            ed.Show();
            ed.Activate();
        }
        catch (Exception ex) { Log.Error("history edit", ex); MessageBox.Show(this, "That picture couldn't be opened: " + ex.Message, "Ready Zoom and Record"); }
    }

    void Copy(string path, bool video)
    {
        try
        {
            bool ok;
            if (video || CaptureHistory.IsGif(path))
            {
                ok = false;
                for (int i = 0; i < 4 && !ok; i++)
                {
                    try { Clipboard.SetFileDropList(new System.Collections.Specialized.StringCollection { path }); ok = true; }
                    catch { System.Threading.Thread.Sleep(60); }
                }
            }
            else ok = Output.CopyImage(CaptureHistory.LoadPicture(path));
            app.ShowTip(ok ? "Copied" : "Couldn't copy", ok ? (video ? $"{Path.GetFileName(path)} is ready to paste." : "The picture is on the clipboard.") : "The clipboard was busy.");
        }
        catch (Exception ex) { Log.Error("history copy", ex); }
    }
}
