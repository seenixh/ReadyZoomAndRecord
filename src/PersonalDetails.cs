using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReadyZoom;

/// <summary>
/// Finds email addresses and phone numbers (and other long numbers, such as card or account numbers) in a picture with
/// Windows' built-in, offline text recognition, so they can be pixelated in one step. Nothing leaves the computer.
/// </summary>
internal static class PersonalDetails
{
    public sealed record Found(Rect Area, string Kind);

    static readonly Regex Email = new(@"[A-Za-z0-9._%+\-]+\s?@\s?[A-Za-z0-9\-]+(\s?\.\s?[A-Za-z0-9\-]+)*\s?\.\s?[A-Za-z]{2,}", RegexOptions.Compiled);
    // A run of digits with the usual separators: (555) 123-4567, +1 555 123 4567, 555.123.4567, 4111 1111 1111 1111.
    static readonly Regex Number = new(@"(?<![\w.])\+?\(?\d[\d\s().\-]{5,}\d\)?(?![\w])", RegexOptions.Compiled);
    // Dates and times look like numbers, but aren't private: 2026-12-11, 11.12.2026, 10:30.
    static readonly Regex DateLike = new(@"^(\d{4}[-.]\d{1,2}[-.]\d{1,2}|\d{1,2}[-.]\d{1,2}[-.]\d{2,4})$", RegexOptions.Compiled);

    /// <summary>The areas (in the picture's pixels) to hide. Null when Windows has no text-recognition language.</summary>
    public static async Task<List<Found>?> FindAsync(BitmapSource bmp)
    {
        var engine = Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages();
        if (engine == null) return null;

        // Text recognition reads small text better a little larger; it can't take pictures over MaxImageDimension.
        double max = Windows.Media.Ocr.OcrEngine.MaxImageDimension;
        double scale = Math.Min(2, max / Math.Max(bmp.PixelWidth, bmp.PixelHeight));
        if (bmp.PixelWidth * scale * bmp.PixelHeight * scale > 40_000_000) scale = Math.Sqrt(40_000_000.0 / (bmp.PixelWidth * (double)bmp.PixelHeight));
        BitmapSource src = Math.Abs(scale - 1) > 0.001 ? new TransformedBitmap(bmp, new ScaleTransform(scale, scale)) : bmp;
        var conv = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        int w = conv.PixelWidth, h = conv.PixelHeight;
        var px = new byte[w * h * 4];
        conv.CopyPixels(px, w * 4, 0);
        using var sb = Windows.Graphics.Imaging.SoftwareBitmap.CreateCopyFromBuffer(px.AsBuffer(),
            Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, w, h, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied);
        var result = await engine.RecognizeAsync(sb);

        var found = new List<Found>();
        foreach (var line in result.Lines)
        {
            // The line's text with each word's place in it, so a match can be turned back into the words' boxes.
            var text = new StringBuilder();
            var spans = new List<(int start, int end, Rect box)>();
            foreach (var word in line.Words)
            {
                if (text.Length > 0) text.Append(' ');
                int start = text.Length;
                text.Append(word.Text);
                var b = word.BoundingRect;
                spans.Add((start, text.Length, new Rect(b.X / scale, b.Y / scale, b.Width / scale, b.Height / scale)));
            }
            string s = text.ToString();
            var taken = new List<(int, int)>();
            foreach (Match m in Email.Matches(s)) Add(m, "email");
            foreach (Match m in Number.Matches(s))
            {
                string v = m.Value.Trim();
                int digits = v.Count(char.IsDigit);
                if (digits < 7 || digits > 19 || DateLike.IsMatch(v)) continue;
                if (taken.Any(t => m.Index < t.Item2 && m.Index + m.Length > t.Item1)) continue;   // part of an email
                Add(m, digits >= 13 ? "number" : "phone");
            }

            void Add(Match m, string kind)
            {
                taken.Add((m.Index, m.Index + m.Length));
                Rect? area = null;
                foreach (var (start, end, box) in spans)
                    if (start < m.Index + m.Length && end > m.Index)
                        area = area is Rect a ? Rect.Union(a, box) : box;
                if (area is not Rect r) return;
                double pad = Math.Max(2, r.Height * 0.18);
                r.Inflate(pad, pad);
                r.Intersect(new Rect(0, 0, bmp.PixelWidth, bmp.PixelHeight));
                if (!r.IsEmpty) found.Add(new Found(r, kind));
            }
        }
        return found;
    }

    /// <summary>"2 email addresses and 1 phone number" for what was found.</summary>
    public static string Describe(IReadOnlyCollection<Found> found)
    {
        int emails = found.Count(f => f.Kind == "email"), phones = found.Count(f => f.Kind == "phone"), numbers = found.Count(f => f.Kind == "number");
        var parts = new List<string>();
        if (emails > 0) parts.Add(emails == 1 ? "1 email address" : $"{emails} email addresses");
        if (phones > 0) parts.Add(phones == 1 ? "1 phone number" : $"{phones} phone numbers");
        if (numbers > 0) parts.Add(numbers == 1 ? "1 long number" : $"{numbers} long numbers");
        return parts.Count switch
        {
            0 => "nothing",
            1 => parts[0],
            _ => string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1],
        };
    }
}
