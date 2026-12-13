using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReadyZoom;

/// <summary>A saved picture: where, and (with a size limit) what it took to fit.</summary>
internal sealed record SavedPicture(string Path, ImageFitResult? Fit, long Limit)
{
    /// <summary>The file's path was put on the clipboard (Settings › Capture).</summary>
    public bool PathCopied { get; init; }

    /// <summary>A line for the "Saved" message when the size limit changed anything, otherwise null.</summary>
    public string? Note => Fit is not { Changed: true } f ? null
        : f.Fits ? $"Under {SizeText.Bytes(Limit)}: {f.Describe()}"
        : $"Couldn't get under {SizeText.Bytes(Limit)}; smallest was {f.Describe()}";
}

/// <summary>Saving, copying, printing and reading text from captured pictures.</summary>
internal static class Output
{
    public static string Extension(ImageFormat f) => f switch
    {
        ImageFormat.Jpeg => ".jpg", ImageFormat.Bmp => ".bmp", ImageFormat.Tiff => ".tif", ImageFormat.Gif => ".gif", _ => ".png",
    };

    static ImageFormat FormatFromPath(string path, ImageFormat fallback) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => ImageFormat.Jpeg, ".bmp" => ImageFormat.Bmp, ".tif" or ".tiff" => ImageFormat.Tiff,
        ".gif" => ImageFormat.Gif, ".png" => ImageFormat.Png, _ => fallback,
    };

    /// <summary>How {date} and {time} are written in file names (Settings › Capture); none uses characters Windows forbids.</summary>
    public static readonly string[] DateStyles = { "yyyy-MM-dd", "dd-MM-yyyy", "MM-dd-yyyy", "yyyyMMdd", "d MMM yyyy" };
    public static readonly string[] TimeStyles = { "HH.mm.ss", "HH-mm-ss", "HHmmss", "h.mm.ss tt" };

    /// <summary>The parts a file name pattern can use, with what each means.</summary>
    public static readonly (string token, string label, string tip)[] NameParts =
    {
        ("{date}", "Date", "Today's date, in the date style below"),
        ("{time}", "Time", "The time of the capture, in the time style below"),
        ("{type}", "Type", "Region, Window, Screen, Scrolling, Drawing…"),
        ("{window}", "Window name", "The title of the window captured (empty for a region)"),
        ("{number}", "Number", "001, 002, 003… one more for every file"),
        ("{computer}", "Computer name", "This PC's name"),
        ("{user}", "User name", "Your Windows user name"),
    };

    /// <summary>
    /// The file name the pattern in Settings makes, e.g. "Ready Zoom and Record {date} {time}", without using up a
    /// {number} (for examples and suggestions).
    /// </summary>
    public static string MakeName(AppSettings s, string kind, string? window, string ext, string? pattern = null) =>
        Format(pattern ?? s.FileNamePattern, kind, window, ext, s.FileDateStyle, s.FileTimeStyle, s.FileNumber);

    /// <summary><see cref="MakeName(AppSettings, string, string?, string, string?)"/> for a file about to be saved: {number} moves on to the next one.</summary>
    public static string TakeName(AppSettings s, string kind, string? window, string ext)
    {
        string name = MakeName(s, kind, window, ext);
        if (s.FileNamePattern.Contains("{number}", StringComparison.OrdinalIgnoreCase))
        {
            s.FileNumber = s.FileNumber >= 999999 ? 1 : s.FileNumber + 1;
            s.Save();
        }
        return name;
    }

    /// <summary>A name from a fixed pattern (the standard date and time styles).</summary>
    public static string MakeName(string pattern, string kind, string? window, string ext) =>
        Format(pattern, kind, window, ext, DateStyles[0], TimeStyles[0], 1);

    static string Format(string pattern, string kind, string? window, string ext, string dateStyle, string timeStyle, int number)
    {
        var now = DateTime.Now;
        string name = pattern
            .Replace("{date}", now.ToString(dateStyle), StringComparison.OrdinalIgnoreCase)
            .Replace("{time}", now.ToString(timeStyle), StringComparison.OrdinalIgnoreCase)
            .Replace("{type}", kind, StringComparison.OrdinalIgnoreCase)
            .Replace("{window}", window ?? "", StringComparison.OrdinalIgnoreCase)
            .Replace("{number}", number.ToString("000"), StringComparison.OrdinalIgnoreCase)
            .Replace("{computer}", Environment.MachineName, StringComparison.OrdinalIgnoreCase)
            .Replace("{user}", Environment.UserName, StringComparison.OrdinalIgnoreCase);
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, ' ');
        name = string.Join(" ", name.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim().TrimEnd('.');
        if (name.Length > 150) name = name[..150].Trim();
        return (name.Length == 0 ? "Ready Zoom and Record capture" : name) + ext;
    }

    /// <summary>The folder Save uses: the captures folder, or a folder in it for today, this month or this year.</summary>
    public static string SaveFolder(AppSettings s) => s.FileFolders switch
    {
        SubFolders.Day => Path.Combine(s.SaveFolder, DateTime.Now.ToString("yyyy-MM-dd")),
        SubFolders.Month => Path.Combine(s.SaveFolder, DateTime.Now.ToString("yyyy-MM")),
        SubFolders.Year => Path.Combine(s.SaveFolder, DateTime.Now.ToString("yyyy")),
        _ => s.SaveFolder,
    };

    static string Unique(string folder, string fileName)
    {
        string path = Path.Combine(folder, fileName);
        string stem = Path.GetFileNameWithoutExtension(fileName), ext = Path.GetExtension(fileName);
        for (int n = 2; File.Exists(path); n++) path = Path.Combine(folder, $"{stem} ({n}){ext}");
        return path;
    }

    /// <summary>The file a picture makes in this format, exactly as the pixels are (no conversion).</summary>
    public static byte[] EncodeAs(BitmapSource frame, ImageFormat format, int jpegQuality)
    {
        BitmapEncoder enc = format switch
        {
            ImageFormat.Jpeg => new JpegBitmapEncoder { QualityLevel = Math.Clamp(jpegQuality, 1, 100) },
            ImageFormat.Bmp => new BmpBitmapEncoder(),
            ImageFormat.Tiff => new TiffBitmapEncoder { Compression = TiffCompressOption.Lzw },
            ImageFormat.Gif => new GifBitmapEncoder(),
            _ => new PngBitmapEncoder(),
        };
        enc.Frames.Add(BitmapFrame.Create(frame));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    /// <summary>The file a picture makes in this format, as saved with no size limit.</summary>
    public static byte[] Encode(BitmapSource bmp, ImageFormat format, int jpegQuality)
    {
        BitmapSource frame = bmp;
        bool palette = bmp.Format == PixelFormats.Indexed8 && format != ImageFormat.Jpeg;
        if (format is ImageFormat.Jpeg or ImageFormat.Bmp && bmp.Format != PixelFormats.Bgr32 && !palette)
            frame = new FormatConvertedBitmap(bmp, PixelFormats.Bgr32, null, 0);    // no alpha in these formats
        return EncodeAs(frame, format, jpegQuality);
    }

    public static void Write(BitmapSource bmp, string path, ImageFormat format, int jpegQuality) =>
        WriteBytes(Encode(bmp, format, jpegQuality), path);

    static void WriteBytes(byte[] data, string path)
    {
        string tmp = path + ".part";
        File.WriteAllBytes(tmp, data);
        File.Move(tmp, path, true);
    }

    /// <summary>Scrolling and web page captures are saved at full size, whatever the size limit: made to fit, a tall
    /// picture would shrink until its text couldn't be read.</summary>
    public static bool FullSize(string? kind) => kind is "Scrolling" or "Web page";

    /// <summary>The size limit for saved pictures in bytes (0: none, and none for scrolling captures).</summary>
    public static long Limit(AppSettings s, string? kind = null) => s.CaptureMaxKB > 0 && !FullSize(kind) ? (long)(s.CaptureMaxKB * 1024) : 0;

    /// <summary>
    /// Writes the picture: with at most 256 colors when Settings says so (PNG, BMP, TIFF), made to fit the size limit
    /// when there is one (on a worker thread), and its path then copied when Settings says so. With "ask for the quality
    /// each time" on, a small window asks first; Cancel there throws <see cref="OperationCanceledException"/>.
    /// </summary>
    static async Task<SavedPicture> WriteFittedAsync(BitmapSource bmp, string path, ImageFormat format, AppSettings s, Window? owner, bool mayAsk, string? kind)
    {
        int quality = s.JpegQuality;
        bool reduce = s.Reduce256;
        if (mayAsk && s.AskQuality && format != ImageFormat.Gif)
        {
            var q = QualityWindow.Ask(owner, bmp, format, s, path, kind);
            if (q == null) throw new OperationCanceledException();
            (quality, reduce) = q.Value;
        }
        if (reduce && format is ImageFormat.Png or ImageFormat.Bmp or ImageFormat.Tiff)
        {
            var source = Frozen(bmp);       // frozen here, on the picture's own thread, so the worker can read it
            bmp = await Task.Run(() => ImageFit.Reduce256(source));
        }
        long limit = Limit(s, kind);
        SavedPicture saved;
        if (limit <= 0)
        {
            var frozen = Frozen(bmp);
            await Task.Run(() => Write(frozen, path, format, quality));
            saved = new SavedPicture(path, null, limit);
        }
        else
        {
            var fit = await ImageFit.RunAsync(bmp, format, quality, limit);
            await Task.Run(() => WriteBytes(fit.Bytes, path));
            Log.Write($"Saved {Path.GetFileName(path)} under {limit / 1024} KB: {fit.Describe()} (from {fit.SourceWidth}x{fit.SourceHeight}, fits {fit.Fits})");
            saved = new SavedPicture(path, fit, limit);
        }
        CaptureHistory.Add(path);
        return s.CopyPathAfterSave && CopyText(path) ? saved with { PathCopied = true } : saved;
    }

    /// <summary>A frozen copy that a worker thread can read (the picture itself when it is frozen already).</summary>
    public static BitmapSource Frozen(BitmapSource bmp)
    {
        if (bmp.IsFrozen) return bmp;
        if (bmp.CanFreeze) { var c = bmp.Clone(); c.Freeze(); return c; }
        var conv = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
        var px = new byte[conv.PixelWidth * conv.PixelHeight * 4];
        conv.CopyPixels(px, conv.PixelWidth * 4, 0);
        var copy = BitmapSource.Create(conv.PixelWidth, conv.PixelHeight, bmp.DpiX, bmp.DpiY, PixelFormats.Bgra32, null, px, conv.PixelWidth * 4);
        copy.Freeze();
        return copy;
    }

    /// <summary>
    /// Saves straight to the capture folder with the preferred format and name. mayAsk: false where a window can't
    /// come up (still zoom covers the screen).
    /// </summary>
    public static Task<SavedPicture> SaveAsync(BitmapSource bmp, AppSettings s, string kind, string? window, Window? owner = null, bool mayAsk = true)
    {
        string folder = SaveFolder(s);
        Directory.CreateDirectory(folder);
        string path = Unique(folder, TakeName(s, kind, window, Extension(s.CaptureFormat)));
        return WriteFittedAsync(bmp, path, s.CaptureFormat, s, owner, mayAsk, kind);
    }

    /// <summary>Saves over a file saved before (the editor's Save after the first one), in that file's format.</summary>
    public static Task<SavedPicture> SaveToAsync(BitmapSource bmp, AppSettings s, string path, Window? owner = null, string? kind = null) =>
        WriteFittedAsync(bmp, path, FormatFromPath(path, s.CaptureFormat), s, owner, true, kind);

    /// <summary>Asks where to save. Null when canceled.</summary>
    public static async Task<SavedPicture?> SaveAsAsync(BitmapSource bmp, AppSettings s, string kind, string? window, Window? owner, bool mayAsk = true)
    {
        string folder = SaveFolder(s);
        Directory.CreateDirectory(folder);
        var formats = new[] { ImageFormat.Png, ImageFormat.Jpeg, ImageFormat.Bmp, ImageFormat.Tiff, ImageFormat.Gif };
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = Limit(s, kind) > 0 ? $"Save capture (kept under {SizeText.Kb(s.CaptureMaxKB)})" : "Save capture", InitialDirectory = folder,
            FileName = TakeName(s, kind, window, Extension(s.CaptureFormat)),
            Filter = "PNG image|*.png|JPEG image|*.jpg;*.jpeg|Bitmap|*.bmp|TIFF image|*.tif;*.tiff|GIF image|*.gif",
            FilterIndex = Array.IndexOf(formats, s.CaptureFormat) + 1, AddExtension = true,
        };
        if (dlg.ShowDialog(owner) != true) return null;
        var fmt = FormatFromPath(dlg.FileName, formats[Math.Clamp(dlg.FilterIndex - 1, 0, formats.Length - 1)]);
        try { return await WriteFittedAsync(bmp, dlg.FileName, fmt, s, owner, mayAsk, kind); }
        catch (OperationCanceledException) { return null; }
    }

    /// <summary>A PNG in the temp folder, for handing the picture to another app.</summary>
    public static string TempFile(BitmapSource bmp, string kind)
    {
        string dir = Path.Combine(Path.GetTempPath(), "Ready Zoom and Record");
        Directory.CreateDirectory(dir);
        foreach (var old in Directory.EnumerateFiles(dir, "*.png").Where(f => File.GetCreationTime(f) < DateTime.Now.AddDays(-2)))
            try { File.Delete(old); } catch { }
        string path = Unique(dir, MakeName("Ready Zoom and Record {type} {date} {time}", kind, null, ".png"));
        Write(bmp, path, ImageFormat.Png, 100);
        return path;
    }

    public static bool CopyImage(BitmapSource bmp)
    {
        for (int i = 0; i < 4; i++)
        {
            try { Clipboard.SetImage(bmp); return true; }
            catch (Exception ex) { if (i == 3) Log.Error("clipboard", ex); System.Threading.Thread.Sleep(60); }
        }
        return false;
    }

    /// <summary>
    /// A picture with see-through parts (a part cut out with an ellipse or freehand outline) on the clipboard: as PNG for
    /// the apps that keep it see-through, and on white for the rest.
    /// </summary>
    public static bool CopyPicture(BitmapSource bmp)
    {
        try
        {
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, bmp.PixelWidth, bmp.PixelHeight));
                dc.DrawImage(bmp, new Rect(0, 0, bmp.PixelWidth, bmp.PixelHeight));
            }
            var white = new RenderTargetBitmap(bmp.PixelWidth, bmp.PixelHeight, 96, 96, PixelFormats.Pbgra32);
            white.Render(dv);
            white.Freeze();
            var png = new MemoryStream();
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            enc.Save(png);
            var data = new DataObject();
            data.SetImage(white);
            data.SetData("PNG", png, false);
            for (int i = 0; i < 4; i++)
            {
                try { Clipboard.SetDataObject(data, true); return true; }
                catch (Exception ex) { if (i == 3) Log.Error("clipboard", ex); System.Threading.Thread.Sleep(60); }
            }
        }
        catch (Exception ex) { Log.Error("clipboard picture", ex); }
        return false;
    }

    public static bool CopyText(string text)
    {
        for (int i = 0; i < 4; i++)
        {
            try { Clipboard.SetText(text); return true; }
            catch (Exception ex) { if (i == 3) Log.Error("clipboard", ex); System.Threading.Thread.Sleep(60); }
        }
        return false;
    }

    /// <summary>
    /// Prints the picture the way Settings › Printing says (fit, turn, center, colors, date and time), after the print
    /// options when those are asked for each time. False when canceled.
    /// </summary>
    public static bool Print(BitmapSource bmp, string title, App app, Window? owner) => PrintLayout.Print(bmp, title, app, owner);

    /// <summary>Reads the text in a picture with Windows' built-in (offline) text recognition.</summary>
    public static async Task<string?> RecognizeTextAsync(BitmapSource bmp)
    {
        var engine = Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages();
        if (engine == null) return null;
        BitmapSource src = bmp;
        double max = Windows.Media.Ocr.OcrEngine.MaxImageDimension;
        double scale = Math.Min(1, max / Math.Max(bmp.PixelWidth, bmp.PixelHeight));
        // Small text reads better a little larger.
        if (scale >= 1 && bmp.PixelHeight < 60) scale = Math.Min(3, max / Math.Max(bmp.PixelWidth, bmp.PixelHeight));
        if (Math.Abs(scale - 1) > 0.001) src = new TransformedBitmap(bmp, new ScaleTransform(scale, scale));
        var conv = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        int w = conv.PixelWidth, h = conv.PixelHeight;
        var px = new byte[w * h * 4];
        conv.CopyPixels(px, w * 4, 0);
        using var sb = Windows.Graphics.Imaging.SoftwareBitmap.CreateCopyFromBuffer(px.AsBuffer(),
            Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, w, h, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied);
        var result = await engine.RecognizeAsync(sb);
        var text = new StringBuilder();
        foreach (var line in result.Lines) text.AppendLine(line.Text);
        return text.ToString().TrimEnd();
    }

    /// <summary>Puts the picture's pixels in a frozen BGRA bitmap (what the editors and encoders expect).</summary>
    public static BitmapSource Normalize(BitmapSource bmp)
    {
        if (bmp.Format == PixelFormats.Bgra32 || bmp.Format == PixelFormats.Pbgra32 || bmp.Format == PixelFormats.Bgr32) return bmp;
        var c = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
        c.Freeze();
        return c;
    }
}
