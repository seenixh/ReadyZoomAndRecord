using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReadyZoom;

/// <summary>A window another capture can be added to (the save menu, the editor): it steps aside while that one is taken.</summary>
internal interface ICaptureTarget
{
    int CaptureCount { get; }
    void Append(BitmapSource picture);
    void ComeBack();
}

/// <summary>One capture in a joined picture, and the caption typed under its thumbnail.</summary>
internal sealed class CapturePart
{
    public BitmapSource Picture;
    public string Caption = "";
    /// <summary>How many captures it holds: 1, or more once several became one picture (cropped or resized in the editor).</summary>
    public int Count = 1;
    /// <summary>Where its picture's top-left corner is (Each capture floats); null until it has a place.</summary>
    public Point? At;
    /// <summary>Which one is on top where they overlap (Each capture floats): the higher, the later it is drawn.</summary>
    public int Z;
    public CapturePart(BitmapSource picture) => Picture = picture;
}

/// <summary>How captures are put together (from Settings › Capture, or the save menu's Layout menu).</summary>
internal readonly record struct JoinStyle(JoinLayout Layout, bool SameSize, int Gap, Color? Fill, bool Numbers)
{
    /// <summary><paramref name="alphaOk"/>: the file type keeps transparency (PNG, TIFF); otherwise "transparent" is white.</summary>
    public static JoinStyle From(AppSettings s, bool alphaOk) =>
        new(s.JoinLayout, s.JoinSameSize, GapOf(s.JoinGap), FillOf(s.JoinBackground, alphaOk), s.JoinNumbers);

    public static int GapOf(JoinGap g) => g switch { JoinGap.None => 0, JoinGap.Wide => 40, _ => 12 };

    public static Color? FillOf(JoinBackground b, bool alphaOk) => b switch
    {
        JoinBackground.Dark => Color.FromRgb(0x20, 0x20, 0x24),
        JoinBackground.Transparent when alphaOk => null,
        _ => Colors.White,
    };
}

/// <summary>A joined picture, where each capture is in it (its picture only, not its caption), and the order they are
/// drawn in (the last on top, where floating captures overlap).</summary>
internal sealed record Joined(BitmapSource Picture, Int32Rect[] Places, int[] Order);

internal static class Joiner
{
    static readonly Typeface CaptionFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    static readonly Typeface NumberFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    static readonly Brush BadgeBrush = Kit.Frozen(new SolidColorBrush(Color.FromRgb(0xE5, 0x39, 0x35)));

    /// <summary>The sizes the captures are drawn at, and the caption band and step number badge that go with them.</summary>
    sealed record Look((int W, int H)[] Sizes, bool Captions, double Font, int Band, double Badge, Brush Ink);

    static Look Measure(IReadOnlyList<CapturePart> parts, JoinStyle st)
    {
        var sizes = DrawnSizes(parts, st);
        bool captions = parts.Any(p => !string.IsNullOrWhiteSpace(p.Caption));
        double font = Math.Clamp(sizes.Max(s => s.H) * 0.028, 14, 44);
        int band = captions ? (int)Math.Ceiling(font * 1.9) : 0;
        double badge = Math.Clamp(sizes.Min(s => Math.Min(s.W, s.H)) * 0.12, 24, 64);
        var ink = st.Fill is Color c && c.R < 0x80 ? Brushes.WhiteSmoke : new SolidColorBrush(Color.FromRgb(0x20, 0x21, 0x24));
        return new Look(sizes, captions, font, band, badge, ink);
    }

    /// <summary>
    /// The captures in one picture: side by side, stacked, (Auto) in rows that come out closest to square, or (Each
    /// capture floats) each where it was dragged to, the picture just big enough for them all. Top edges (left edges when
    /// stacked) line up; the background fills the gaps and the space beside smaller ones. With
    /// <paramref name="decorations"/> off the captions and step numbers are left out, but their space is kept, so the
    /// places are the same either way.
    /// </summary>
    public static Joined Render(IReadOnlyList<CapturePart> parts, JoinStyle st, bool decorations = true)
    {
        int n = parts.Count;
        var lk = Measure(parts, st);
        var sizes = lk.Sizes;
        var cells = sizes.Select(s => (s.W, H: s.H + lk.Band)).ToArray();
        (int X, int Y)[] at;
        int w, h;
        if (st.Layout == JoinLayout.Floating) (at, w, h) = Float(parts, cells, st);
        else
        {
            int cols = st.Layout switch { JoinLayout.Stacked => 1, JoinLayout.SideBySide => n, _ => BestColumns(cells, st.Gap) };
            (at, w, h) = Arrange(cells, cols, st.Gap);
        }
        if ((long)w * h * 4 > int.MaxValue) throw new InvalidOperationException("the joined picture would be too big");

        var places = new Int32Rect[n];
        for (int i = 0; i < n; i++) places[i] = new Int32Rect(at[i].X, at[i].Y, sizes[i].W, sizes[i].H);
        var order = Enumerable.Range(0, n).OrderBy(i => parts[i].Z).ThenBy(i => i).ToArray();
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            if (st.Fill is Color fill) dc.DrawRectangle(new SolidColorBrush(fill), null, new Rect(0, 0, w, h));
            foreach (int i in order)            // each with its caption and number, so one on top covers those too
            {
                DrawPicture(dc, parts[i].Picture, places[i]);
                if (!decorations) continue;
                DrawCaption(dc, parts[i].Caption, places[i], lk);
                if (st.Numbers) DrawNumber(dc, i + 1, places[i].X, places[i].Y, lk.Badge);
            }
        }
        return new Joined(Rendered(dv, w, h), places, order);
    }

    static void DrawCaption(DrawingContext dc, string caption, Int32Rect r, Look lk)
    {
        string text = caption.Trim();
        if (text.Length == 0 || lk.Band == 0) return;
        var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, CaptionFace, lk.Font, lk.Ink, 1.0)
        {
            MaxTextWidth = Math.Max(1, r.Width - 8), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Center,
        };
        dc.DrawText(ft, new Point(r.X + 4, r.Y + r.Height + (lk.Band - ft.Height) / 2));
    }

    static void DrawNumber(DrawingContext dc, int number, double x, double y, double d)
    {
        var ring = new Pen(Brushes.White, Math.Max(2, d * 0.07));
        var center = new Point(x + d * 0.3 + d / 2, y + d * 0.3 + d / 2);
        dc.DrawEllipse(BadgeBrush, ring, center, d / 2, d / 2);
        var num = new FormattedText(number.ToString(CultureInfo.CurrentCulture), CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight, NumberFace, d * (number >= 10 ? 0.42 : 0.55), Brushes.White, 1.0);
        dc.DrawText(num, new Point(center.X - num.Width / 2, center.Y - num.Height / 2));
    }

    /// <summary>
    /// Each capture where it was put (Each capture floats); one without a place yet goes beside the others, as Auto would
    /// put it. The places are moved so the top-left one is at 0, 0, and kept that way.
    /// </summary>
    static ((int X, int Y)[] at, int W, int H) Float(IReadOnlyList<CapturePart> parts, (int W, int H)[] cells, JoinStyle st)
    {
        int n = parts.Count;
        var box = Rect.Empty;
        for (int i = 0; i < n; i++) if (parts[i].At is Point p) box.Union(new Rect(p.X, p.Y, cells[i].W, cells[i].H));
        for (int i = 0; i < n; i++)
        {
            if (parts[i].At != null) continue;
            var r = box.IsEmpty ? new Rect(0, 0, cells[i].W, cells[i].H) : Beside(box, cells[i].W, cells[i].H, st with { SameSize = false });
            parts[i].At = r.TopLeft;
            box.Union(r);
        }
        int x0 = (int)Math.Floor(box.Left), y0 = (int)Math.Floor(box.Top);
        var at = new (int X, int Y)[n];
        int w = 1, h = 1;
        for (int i = 0; i < n; i++)
        {
            var p = parts[i].At!.Value;
            at[i] = ((int)Math.Round(p.X) - x0, (int)Math.Round(p.Y) - y0);
            parts[i].At = new Point(at[i].X, at[i].Y);
            w = Math.Max(w, at[i].X + cells[i].W);
            h = Math.Max(h, at[i].Y + cells[i].H);
        }
        return (at, w, h);
    }

    /// <summary>
    /// Each capture as a picture of its own, with its caption under it and its step number, and where it is in
    /// <paramref name="shown"/>, the bottom one first: Each capture floats, opened in the editor.
    /// </summary>
    public static List<(BitmapSource Picture, Rect At)> Pieces(IReadOnlyList<CapturePart> parts, JoinStyle st, Joined shown)
    {
        var lk = Measure(parts, st);
        var list = new List<(BitmapSource, Rect)>();
        foreach (int i in shown.Order)
        {
            var r = shown.Places[i];
            int w = r.Width, h = r.Height + (string.IsNullOrWhiteSpace(parts[i].Caption) ? 0 : lk.Band);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                if (h > r.Height && st.Fill is Color fill) dc.DrawRectangle(new SolidColorBrush(fill), null, new Rect(0, r.Height, w, h - r.Height));
                var own = new Int32Rect(0, 0, r.Width, r.Height);
                DrawPicture(dc, parts[i].Picture, own);
                DrawCaption(dc, parts[i].Caption, own, lk);
                if (st.Numbers) DrawNumber(dc, i + 1, 0, 0, lk.Badge);
            }
            list.Add((Rendered(dv, w, h), new Rect(r.X, r.Y, w, h)));
        }
        return list;
    }

    /// <summary>
    /// Where the editor puts an added capture of <paramref name="aw"/> × <paramref name="ah"/> pixels: to the right of
    /// the captures already there (<paramref name="box"/>), or below them (Stacked; Auto: whichever keeps the whole closer
    /// to square), the gap apart, and the same height (or width) as all of them when Same size is on.
    /// </summary>
    public static Rect Beside(Rect box, int aw, int ah, JoinStyle st)
    {
        double cw = box.Width, ch = box.Height;
        Rect Option(bool below)
        {
            double w = aw, h = ah;
            if (st.SameSize)
            {
                if (below) { w = cw; h = Math.Max(1, ah * cw / aw); }
                else { h = ch; w = Math.Max(1, aw * ch / ah); }
            }
            return below ? new Rect(box.Left, box.Bottom + st.Gap, w, h) : new Rect(box.Right + st.Gap, box.Top, w, h);
        }
        double Whole(Rect r) => Squareness((int)Math.Ceiling(Math.Max(box.Right, r.Right) - box.Left), (int)Math.Ceiling(Math.Max(box.Bottom, r.Bottom) - box.Top));
        var right = Option(false);
        var down = Option(true);
        bool useBelow = st.Layout == JoinLayout.Stacked || (st.Layout != JoinLayout.SideBySide && Whole(down) < Whole(right));
        return useBelow ? down : right;
    }

    /// <summary>
    /// After drawing on the joined picture: each capture takes what was drawn over its own place, so the captures can
    /// still be moved, taken out or laid out differently. One with nothing drawn on it stays exactly as it was (a capture
    /// shown smaller isn't swapped for its smaller copy). Where floating captures overlap, what was drawn there goes to
    /// the one on top; the one under it keeps its own picture there. Drawings over the gaps or captions stay in the
    /// picture until it is laid out again. False when the picture changed size (cropped, turned, resized): it can't be
    /// split then.
    /// </summary>
    public static bool SplitBack(IList<CapturePart> parts, Joined shown, BitmapSource plain, BitmapSource edited)
    {
        var before = shown.Picture;
        if (edited.PixelWidth != before.PixelWidth || edited.PixelHeight != before.PixelHeight
            || plain.PixelWidth != before.PixelWidth || plain.PixelHeight != before.PixelHeight) return false;
        int w = before.PixelWidth, stride = w * 4;
        byte[] e = Pixels(edited), b = Pixels(before), p = Pixels(plain);
        var rank = new int[parts.Count];
        for (int k = 0; k < shown.Order.Length; k++) rank[shown.Order[k]] = k;
        for (int i = 0; i < parts.Count; i++)
        {
            var r = shown.Places[i];
            var over = Enumerable.Range(0, parts.Count).Where(j => rank[j] > rank[i] && Overlap(shown.Places[j], r)).Select(j => shown.Places[j]).ToArray();
            var own = over.Length > 0 ? Pixels(Drawn(parts[i].Picture, r.Width, r.Height)) : null;
            var px = new byte[r.Width * r.Height * 4];
            bool drawn = false;
            for (int y = 0; y < r.Height; y++)
            {
                int row = (r.Y + y) * stride + r.X * 4, to = y * r.Width * 4;
                for (int x = 0; x < r.Width * 4; x += 4)
                {
                    int k = row + x;
                    if (own != null && Covered(over, r.X + x / 4, r.Y + y))
                    {
                        px[to + x] = own[to + x]; px[to + x + 1] = own[to + x + 1]; px[to + x + 2] = own[to + x + 2]; px[to + x + 3] = own[to + x + 3];
                        continue;
                    }
                    bool same = Near(e[k], b[k]) && Near(e[k + 1], b[k + 1]) && Near(e[k + 2], b[k + 2]) && Near(e[k + 3], b[k + 3]);
                    var src = same ? p : e;
                    if (!same) drawn = true;
                    px[to + x] = src[k]; px[to + x + 1] = src[k + 1]; px[to + x + 2] = src[k + 2]; px[to + x + 3] = src[k + 3];
                }
            }
            if (!drawn) continue;
            var pic = BitmapSource.Create(r.Width, r.Height, 96, 96, PixelFormats.Bgra32, null, px, r.Width * 4);
            pic.Freeze();
            parts[i].Picture = pic;
        }
        return true;
    }

    static bool Near(byte a, byte b) => Math.Abs(a - b) <= 2;

    static bool Overlap(Int32Rect a, Int32Rect b) => a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;

    static bool Covered(Int32Rect[] over, int x, int y)
    {
        foreach (var r in over) if (x >= r.X && x < r.X + r.Width && y >= r.Y && y < r.Y + r.Height) return true;
        return false;
    }

    /// <summary>A capture at the size it is drawn at.</summary>
    static BitmapSource Drawn(BitmapSource pic, int w, int h)
    {
        if (pic.PixelWidth == w && pic.PixelHeight == h) return pic;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen()) DrawPicture(dc, pic, new Int32Rect(0, 0, w, h));
        return Rendered(dv, w, h);
    }

    static double Squareness(int w, int h) => Math.Abs(Math.Log((double)w / h));

    /// <summary>The size each capture is drawn at: as taken, or scaled to the first one's height (its width when stacked).</summary>
    static (int W, int H)[] DrawnSizes(IReadOnlyList<CapturePart> parts, JoinStyle st)
    {
        var first = parts[0].Picture;
        return parts.Select(p =>
        {
            int w = p.Picture.PixelWidth, h = p.Picture.PixelHeight;
            if (!st.SameSize) return (w, h);
            return st.Layout == JoinLayout.Stacked
                ? (first.PixelWidth, Math.Max(1, (int)Math.Round(h * (double)first.PixelWidth / w)))
                : (Math.Max(1, (int)Math.Round(w * (double)first.PixelHeight / h)), first.PixelHeight);
        }).ToArray();
    }

    /// <summary>The number of captures in a row that makes the picture closest to square.</summary>
    static int BestColumns((int W, int H)[] cells, int gap)
    {
        int best = 1;
        double score = double.MaxValue;
        for (int c = 1; c <= cells.Length; c++)
        {
            var (_, w, h) = Arrange(cells, c, gap);
            double s = Squareness(w, h);
            if (s < score - 1e-9) { score = s; best = c; }
        }
        return best;
    }

    /// <summary>Rows of <paramref name="cols"/> cells, left to right and top to bottom, each row as tall as its tallest.</summary>
    static ((int X, int Y)[] at, int W, int H) Arrange((int W, int H)[] cells, int cols, int gap)
    {
        var at = new (int X, int Y)[cells.Length];
        int x = 0, y = 0, rowH = 0, w = 0;
        for (int i = 0; i < cells.Length; i++)
        {
            if (i > 0 && i % cols == 0) { y += rowH + gap; x = 0; rowH = 0; }
            at[i] = (x, y);
            x += cells[i].W;
            w = Math.Max(w, x);
            x += gap;
            rowH = Math.Max(rowH, cells[i].H);
        }
        return (at, w, y + rowH);
    }

    /// <summary>A picture at its place: pixel for pixel when it isn't scaled, smoothly when it is.</summary>
    static void DrawPicture(DrawingContext dc, BitmapSource pic, Int32Rect r)
    {
        bool scaled = r.Width != pic.PixelWidth || r.Height != pic.PixelHeight;
        var g = new DrawingGroup();
        RenderOptions.SetBitmapScalingMode(g, scaled ? BitmapScalingMode.HighQuality : BitmapScalingMode.NearestNeighbor);
        using (var gc = g.Open()) gc.DrawImage(pic, new Rect(r.X, r.Y, r.Width, r.Height));
        dc.DrawDrawing(g);
    }

    /// <summary>A visual as a plain 32-bit picture at 96 dpi.</summary>
    static BitmapSource Rendered(Visual v, int w, int h)
    {
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(v);
        var px = Pixels(rtb);
        var pic = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        pic.Freeze();
        return pic;
    }

    static readonly string[] PictureTypes = { ".png", ".jpg", ".jpeg", ".jpe", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".heic", ".jxr" };

    /// <summary>A file of a kind <see cref="LoadFile"/> can read (by its extension).</summary>
    public static bool IsPictureFile(string path) => Array.IndexOf(PictureTypes, Path.GetExtension(path).ToLowerInvariant()) >= 0;

    /// <summary>A picture file as a plain 32-bit picture, or null when it isn't one that can be read.</summary>
    public static BitmapSource? LoadFile(string path)
    {
        try
        {
            if (!File.Exists(path) || Array.IndexOf(PictureTypes, Path.GetExtension(path).ToLowerInvariant()) < 0) return null;
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bi.UriSource = new Uri(path);
            bi.EndInit();
            bi.Freeze();
            return Plain(bi);
        }
        catch (Exception ex) { Log.Error("add picture file", ex); return null; }
    }

    /// <summary>The picture on the clipboard, or the pictures among files copied in File Explorer.</summary>
    public static List<BitmapSource> FromClipboard()
    {
        var list = new List<BitmapSource>();
        try
        {
            if (Clipboard.ContainsFileDropList())
                foreach (string? f in Clipboard.GetFileDropList())
                    if (f != null && LoadFile(f) is { } pic) list.Add(pic);
            if (list.Count == 0 && Clipboard.ContainsImage() && Clipboard.GetImage() is { } img)
                list.Add(Plain(new FormatConvertedBitmap(img, PixelFormats.Bgr32, null, 0)));   // clipboard pictures often carry a broken alpha
        }
        catch (Exception ex) { Log.Error("paste picture", ex); }
        return list;
    }

    /// <summary>A copy as 32-bit pixels at 96 dpi, so it is drawn pixel for pixel whatever dpi the file said.</summary>
    static BitmapSource Plain(BitmapSource b)
    {
        var px = Pixels(b);
        var pic = BitmapSource.Create(b.PixelWidth, b.PixelHeight, 96, 96, PixelFormats.Bgra32, null, px, b.PixelWidth * 4);
        pic.Freeze();
        return pic;
    }

    public static byte[] Pixels(BitmapSource b)
    {
        BitmapSource c = b.Format == PixelFormats.Bgra32 ? b : new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0);
        var px = new byte[c.PixelWidth * c.PixelHeight * 4];
        c.CopyPixels(px, c.PixelWidth * 4, 0);
        return px;
    }
}
