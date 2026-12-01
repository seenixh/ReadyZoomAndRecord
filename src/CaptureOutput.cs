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

    /// <summary>The file name from the pattern in Settings, e.g. "Ready Zoom and Record {date} {time}".</summary>
    public static string MakeName(string pattern, string kind, string? window, string ext)
    {
        var now = DateTime.Now;
        string name = pattern
            .Replace("{date}", now.ToString("yyyy-MM-dd"), StringComparison.OrdinalIgnoreCase)
            .Replace("{time}", now.ToString("HH.mm.ss"), StringComparison.OrdinalIgnoreCase)
            .Replace("{type}", kind, StringComparison.OrdinalIgnoreCase)
            .Replace("{window}", window ?? "", StringComparison.OrdinalIgnoreCase)
            .Replace("{computer}", Environment.MachineName, StringComparison.OrdinalIgnoreCase);
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, ' ');
        name = string.Join(" ", name.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim();
        if (name.Length > 150) name = name[..150].Trim();
        return (name.Length == 0 ? "Ready Zoom and Record capture" : name) + ext;
    }

    static string Unique(string folder, string fileName)
    {
        string path = Path.Combine(folder, fileName);
        string stem = Path.GetFileNameWithoutExtension(fileName), ext = Path.GetExtension(fileName);
        for (int n = 2; File.Exists(path); n++) path = Path.Combine(folder, $"{stem} ({n}){ext}");
        return path;
    }

    public static void Write(BitmapSource bmp, string path, ImageFormat format, int jpegQuality)
    {
        BitmapEncoder enc = format switch
        {
            ImageFormat.Jpeg => new JpegBitmapEncoder { QualityLevel = jpegQuality },
            ImageFormat.Bmp => new BmpBitmapEncoder(),
            ImageFormat.Tiff => new TiffBitmapEncoder { Compression = TiffCompressOption.Lzw },
            ImageFormat.Gif => new GifBitmapEncoder(),
            _ => new PngBitmapEncoder(),
        };
        BitmapSource frame = bmp;
        if (format is ImageFormat.Jpeg or ImageFormat.Bmp && bmp.Format != PixelFormats.Bgr32)
            frame = new FormatConvertedBitmap(bmp, PixelFormats.Bgr32, null, 0);    // no alpha in these formats
        enc.Frames.Add(BitmapFrame.Create(frame));
        string tmp = path + ".part";
        using (var fs = File.Create(tmp)) enc.Save(fs);
        File.Move(tmp, path, true);
    }

    /// <summary>Saves straight to the capture folder with the preferred format and name. Returns the file path.</summary>
    public static string Save(BitmapSource bmp, AppSettings s, string kind, string? window)
    {
        Directory.CreateDirectory(s.SaveFolder);
        string path = Unique(s.SaveFolder, MakeName(s.FileNamePattern, kind, window, Extension(s.CaptureFormat)));
        Write(bmp, path, s.CaptureFormat, s.JpegQuality);
        return path;
    }

    /// <summary>Asks where to save. Returns the path, or null when cancelled.</summary>
    public static string? SaveAs(BitmapSource bmp, AppSettings s, string kind, string? window, Window? owner)
    {
        Directory.CreateDirectory(s.SaveFolder);
        var formats = new[] { ImageFormat.Png, ImageFormat.Jpeg, ImageFormat.Bmp, ImageFormat.Tiff, ImageFormat.Gif };
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save capture", InitialDirectory = s.SaveFolder,
            FileName = MakeName(s.FileNamePattern, kind, window, Extension(s.CaptureFormat)),
            Filter = "PNG image|*.png|JPEG image|*.jpg;*.jpeg|Bitmap|*.bmp|TIFF image|*.tif;*.tiff|GIF image|*.gif",
            FilterIndex = Array.IndexOf(formats, s.CaptureFormat) + 1, AddExtension = true,
        };
        if (dlg.ShowDialog(owner) != true) return null;
        var fmt = FormatFromPath(dlg.FileName, formats[Math.Clamp(dlg.FilterIndex - 1, 0, formats.Length - 1)]);
        Write(bmp, dlg.FileName, fmt, s.JpegQuality);
        return dlg.FileName;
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

    public static bool CopyText(string text)
    {
        for (int i = 0; i < 4; i++)
        {
            try { Clipboard.SetText(text); return true; }
            catch (Exception ex) { if (i == 3) Log.Error("clipboard", ex); System.Threading.Thread.Sleep(60); }
        }
        return false;
    }

    /// <summary>Prints the picture, as large as fits on the page, turned to landscape when it is wide.</summary>
    public static void Print(BitmapSource bmp, string title)
    {
        var dlg = new PrintDialog();
        try
        {
            if (dlg.PrintTicket != null)
                dlg.PrintTicket.PageOrientation = bmp.PixelWidth > bmp.PixelHeight
                    ? System.Printing.PageOrientation.Landscape : System.Printing.PageOrientation.Portrait;
        }
        catch { }
        if (dlg.ShowDialog() != true) return;
        double pw = dlg.PrintableAreaWidth, ph = dlg.PrintableAreaHeight, margin = 36;
        var img = new Image { Source = bmp, Stretch = Stretch.Uniform, Width = pw - margin * 2, Height = ph - margin * 2 };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        var page = new Grid { Width = pw, Height = ph };
        img.HorizontalAlignment = HorizontalAlignment.Center;
        img.VerticalAlignment = VerticalAlignment.Center;
        page.Children.Add(img);
        page.Measure(new Size(pw, ph));
        page.Arrange(new Rect(0, 0, pw, ph));
        dlg.PrintVisual(page, title);
    }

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
