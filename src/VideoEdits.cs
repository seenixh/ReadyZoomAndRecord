using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReadyZoom;

/// <summary>What an effect added in the recording window does.</summary>
internal enum EditKind { Text, Arrow, Box, Blur, Zoom }

/// <summary>
/// An effect in a recording, shown from <see cref="A"/> to <see cref="B"/> seconds in that recording's own time (so
/// trimming never moves it). Points are in the recording's pixels: the corners of a box, blur or zoom area, an arrow's
/// tail and tip, the top-left corner of a text.
/// </summary>
internal sealed class VideoEdit
{
    public EditKind Kind;
    public double A, B;
    public Point P, Q;
    public string Text = "";
    public Color Color;
    public double Size;               // a text's letter height, in the recording's pixels

    public Rect Area => new(P, Q);
    public bool At(double t) => t >= A && t < B;
    public VideoEdit Clone() => (VideoEdit)MemberwiseClone();

    /// <summary>A copy put into a bigger or smaller picture and at another time (for the joined video).</summary>
    public VideoEdit Mapped(double scale, double dx, double dy, double a, double b)
    {
        var e = Clone();
        e.P = new Point(P.X * scale + dx, P.Y * scale + dy);
        e.Q = new Point(Q.X * scale + dx, Q.Y * scale + dy);
        e.Size = Size * scale;
        e.A = a; e.B = b;
        return e;
    }

    /// <summary>Everything that changes how it looks, to tell when a copy made with it is out of date.</summary>
    public string Key => FormattableString.Invariant($"{Kind},{A:0.000},{B:0.000},{P.X:0.0},{P.Y:0.0},{Q.X:0.0},{Q.Y:0.0},{Size:0.0},{Color},{Text}");

    /// <summary>How it is named on its bar under the trim bar.</summary>
    public string Label => Kind switch
    {
        EditKind.Text => Text.Length > 0 ? Text.Replace('\n', ' ') : "Text",
        EditKind.Arrow => "Arrow",
        EditKind.Box => "Box",
        EditKind.Blur => "Blur",
        _ => "Zoom",
    };
}

/// <summary>How the text, arrow and box effects look: the same in the window and in the saved video.</summary>
internal static class EditPaint
{
    static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    static readonly Brush DarkText = Kit.Frozen(new SolidColorBrush(Color.FromRgb(0x21, 0x21, 0x21)));

    /// <summary>Line width for arrows and boxes in a picture <paramref name="h"/> pixels high.</summary>
    public static double Stroke(double h) => Math.Max(3, h / 180);
    public static double BlurRadius(double h) => Math.Max(4, h / 90);
    public static double DefaultTextSize(double h) => Math.Max(14, h / 22);

    static double Luma(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255;
    public static Brush TextBrush(Color c) => Luma(c) > 0.6 ? DarkText : Brushes.White;
    /// <summary>A soft edge in the opposite shade, so a line shows on any background.</summary>
    static Brush Halo(Color c) => Kit.Frozen(new SolidColorBrush(Luma(c) < 0.25 ? Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x70, 0, 0, 0)));

    public static FormattedText Format(VideoEdit e) =>
        new(e.Text.Length > 0 ? e.Text : " ", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, Math.Max(4, e.Size), TextBrush(e.Color), 1.0);

    public static double Pad(VideoEdit e) => e.Size * 0.35;

    /// <summary>A text's colored box (the text inside it, with a margin).</summary>
    public static Rect TextRect(VideoEdit e)
    {
        var f = Format(e);
        double p = Pad(e);
        return new Rect(e.P.X, e.P.Y, f.WidthIncludingTrailingWhitespace + 2 * p, f.Height + 1.4 * p);
    }

    public static double Head(VideoEdit e, double w) => Math.Min(Math.Max(w * 3.4, 12), Math.Max((e.Q - e.P).Length * 0.6, w));

    static Geometry ArrowGeometry(VideoEdit e, double w)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            Point a = e.P, b = e.Q;
            c.BeginFigure(a, false, false);
            c.LineTo(b, true, true);
            if ((b - a).Length > 0.5)
            {
                double ang = Math.Atan2(b.Y - a.Y, b.X - a.X), head = Head(e, w);
                c.BeginFigure(new Point(b.X - head * Math.Cos(ang - 0.5), b.Y - head * Math.Sin(ang - 0.5)), false, false);
                c.LineTo(b, true, true);
                c.LineTo(new Point(b.X - head * Math.Cos(ang + 0.5), b.Y - head * Math.Sin(ang + 0.5)), true, true);
            }
        }
        g.Freeze();
        return g;
    }

    static Pen Pen(Brush b, double w)
    {
        var p = new Pen(b, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        p.Freeze();
        return p;
    }

    /// <summary>Draws a text, arrow or box in the coordinates of a picture <paramref name="h"/> pixels high.</summary>
    public static void Draw(DrawingContext dc, VideoEdit e, double h)
    {
        double w = Stroke(h), halo = Math.Max(1.5, w * 0.35);
        var color = Kit.Frozen(new SolidColorBrush(e.Color));
        switch (e.Kind)
        {
            case EditKind.Arrow:
            {
                var g = ArrowGeometry(e, w);
                dc.DrawGeometry(null, Pen(Halo(e.Color), w + 2 * halo), g);
                dc.DrawGeometry(null, Pen(color, w), g);
                break;
            }
            case EditKind.Box:
            {
                var r = e.Area;
                dc.DrawRoundedRectangle(null, Pen(Halo(e.Color), w + 2 * halo), r, w, w);
                dc.DrawRoundedRectangle(null, Pen(color, w), r, w, w);
                break;
            }
            case EditKind.Text:
            {
                var f = Format(e);
                var r = TextRect(e);
                double p = Pad(e);
                dc.DrawRoundedRectangle(color, Pen(Halo(e.Color), Math.Max(1, e.Size / 16)), r, p, p);
                dc.DrawText(f, new Point(r.X + p, r.Y + 0.7 * p));
                break;
            }
        }
    }

    /// <summary>Everything a text, arrow or box covers, with its edge.</summary>
    public static Rect Bounds(VideoEdit e, double h)
    {
        double w = Stroke(h);
        var r = e.Kind switch
        {
            EditKind.Text => TextRect(e),
            EditKind.Arrow => e.Area,
            _ => e.Area,
        };
        double m = e.Kind switch { EditKind.Text => Math.Max(2, e.Size / 10), EditKind.Arrow => Head(e, w) + w * 2, _ => w * 2 };
        r.Inflate(m, m);
        return r;
    }
}

/// <summary>Zoom effects: the part of the picture shown at a time, gliding in and out.</summary>
internal static class EditZoom
{
    public const double MaxZoom = 6;

    /// <summary>The area a zoom ends up showing: the picture's shape (grown from the area's middle), inside the picture.</summary>
    public static Rect Target(Rect r, double w, double h)
    {
        double aspect = w / h;
        double vw = Math.Max(r.Width, r.Height * aspect);
        vw = Math.Clamp(vw, w / MaxZoom, w);
        double vh = vw / aspect;
        double cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
        return new Rect(Math.Clamp(cx - vw / 2, 0, w - vw), Math.Clamp(cy - vh / 2, 0, h - vh), vw, vh);
    }

    /// <summary>The part of the picture shown at <paramref name="t"/> seconds (all of it when no zoom is on).</summary>
    public static Rect View(IEnumerable<VideoEdit> edits, double t, double w, double h)
    {
        var full = new Rect(0, 0, w, h);
        VideoEdit? z = null;
        foreach (var e in edits)
            if (e.Kind == EditKind.Zoom && e.At(t) && (z == null || e.A >= z.A)) z = e;
        if (z == null) return full;
        double ease = Math.Max(0.05, Math.Min(0.6, (z.B - z.A) / 3));
        double p = Math.Clamp(Math.Min((t - z.A) / ease, (z.B - t) / ease), 0, 1);
        p = p * p * (3 - 2 * p);
        var r = Target(z.Area, w, h);
        return new Rect(r.X * p, r.Y * p, w + (r.Width - w) * p, h + (r.Height - h) * p);
    }
}

/// <summary>
/// Makes a recording (or the part from start to end) again with its effects: each frame is decoded, blurred, drawn on
/// and zoomed, and encoded again with the sound copied across. Uses only what Windows provides.
/// </summary>
internal static class VideoEditRender
{
    /// <summary>A text, arrow or box drawn ahead: premultiplied BGRA pixels at X, Y.</summary>
    sealed class Sprite { public int X, Y, W, H; public uint[] Px = Array.Empty<uint>(); public double A, B; }

    /// <summary>
    /// Call on the window's thread (the drawing needs it); the frames are made on another. Edit times are in the
    /// source file's time, their points in its pixels.
    /// </summary>
    public static async Task RunAsync(string src, TimeSpan start, TimeSpan end, int fps, uint bitrate, IReadOnlyList<VideoEdit> edits,
                                      string dst, Action<double>? progress)
    {
        int w, h;
        TimeSpan length;
        using (var r = new MfReader(src)) { w = r.Width; h = r.Height; length = r.Duration; }
        if (end <= start || (length > TimeSpan.Zero && end > length)) end = length > TimeSpan.Zero ? length : end;
        var sprites = edits.Where(e => e.Kind is EditKind.Text or EditKind.Arrow or EditKind.Box).Select(e => MakeSprite(e, w, h)).OfType<Sprite>().ToList();
        var blurs = edits.Where(e => e.Kind == EditKind.Blur).ToList();
        var zooms = edits.Where(e => e.Kind == EditKind.Zoom).ToList();
        int radius = (int)Math.Round(EditPaint.BlurRadius(h));
        fps = Math.Clamp(fps, 1, 240);
        string tmp = Path.Combine(Path.GetDirectoryName(dst)!, Path.GetFileNameWithoutExtension(dst) + " (part).mp4");
        await Task.Run(() =>
        {
            using var reader = new MfReader(src);
            using var audio = new MfAudioReader(src);
            bool sound = audio.HasAudio;
            using var writer = new MfWriter(tmp, IntPtr.Zero, w, h, fps, bitrate, sound);
            long s100 = start.Ticks, e100 = end.Ticks, frameTicks = 10_000_000 / fps;
            var frame = new uint[w * h];
            var zoomed = new uint[w * h];
            var full = new Rect(0, 0, w, h);

            // The sound: the same span, written as one unbroken stream.
            long samplesOut = 0, maxSamples = (e100 - s100) * AudioCapture.Rate / 10_000_000;
            bool audioDone = !sound;
            if (sound) audio.Seek(start);
            void PumpAudio(long upTo)
            {
                while (!audioDone && samplesOut * 10_000_000 / AudioCapture.Rate < upTo)
                {
                    if (!audio.Next(out var pcm, out long ta)) { audioDone = true; break; }
                    long n = pcm.Length / 4, a0 = ta, a1 = ta + n * 10_000_000 / AudioCapture.Rate;
                    if (a1 <= s100) continue;
                    long skip = a0 < s100 ? (s100 - a0) * AudioCapture.Rate / 10_000_000 : 0;
                    long keep = Math.Min(n - skip, maxSamples - samplesOut);
                    if (keep <= 0) { if (samplesOut >= maxSamples) audioDone = true; continue; }
                    var part = new byte[keep * 4];
                    Buffer.BlockCopy(pcm, (int)(skip * 4), part, 0, part.Length);
                    writer.WriteAudio(part, samplesOut * 10_000_000 / AudioCapture.Rate, keep * 10_000_000 / AudioCapture.Rate);
                    samplesOut += keep;
                }
            }

            if (start > TimeSpan.Zero) reader.Seek(start);
            long last = -1;
            while (reader.Next(out var t))
            {
                if (t.Ticks < s100 - frameTicks / 2) continue;
                if (t.Ticks >= e100) break;
                reader.Frame(frame);
                double sec = t.TotalSeconds;
                foreach (var b in blurs) if (b.At(sec)) BlurArea(frame, w, h, b.Area, radius);
                foreach (var s in sprites) if (sec >= s.A && sec < s.B) Blend(frame, w, h, s);
                var view = EditZoom.View(zooms, sec, w, h);
                var output = frame;
                if (view != full) { Zoom(frame, w, h, view, zoomed); output = zoomed; }
                long at = Math.Max(0, t.Ticks - s100);
                if (at <= last) at = last + 1;
                last = at;
                writer.WriteFrame(output, at, frameTicks);
                PumpAudio(at + 5_000_000);
                progress?.Invoke(Math.Clamp((t.Ticks - s100) / (double)Math.Max(1, e100 - s100), 0, 1));
            }
            PumpAudio(long.MaxValue);
            writer.Finish();
        });
        File.Move(tmp, dst, true);
    }

    static Sprite? MakeSprite(VideoEdit e, int w, int h)
    {
        var b = EditPaint.Bounds(e, h);
        b.Intersect(new Rect(0, 0, w, h));
        if (b.IsEmpty || b.Width < 1 || b.Height < 1) return null;
        int x0 = (int)Math.Floor(b.X), y0 = (int)Math.Floor(b.Y);
        int sw = (int)Math.Ceiling(b.Right) - x0, sh = (int)Math.Ceiling(b.Bottom) - y0;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.PushTransform(new TranslateTransform(-x0, -y0));
            EditPaint.Draw(dc, e, h);
            dc.Pop();
        }
        var bmp = new RenderTargetBitmap(sw, sh, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        var px = new uint[sw * sh];
        bmp.CopyPixels(px, sw * 4, 0);
        return new Sprite { X = x0, Y = y0, W = sw, H = sh, Px = px, A = e.A, B = e.B };
    }

    /// <summary>Lays a sprite over the frame (0x00RRGGBB pixels).</summary>
    static void Blend(uint[] px, int w, int h, Sprite s)
    {
        int x0 = Math.Max(0, s.X), y0 = Math.Max(0, s.Y), x1 = Math.Min(w, s.X + s.W), y1 = Math.Min(h, s.Y + s.H);
        if (x1 <= x0 || y1 <= y0) return;
        Parallel.For(y0, y1, y =>
        {
            int so = (y - s.Y) * s.W - s.X, o = y * w;
            for (int x = x0; x < x1; x++)
            {
                uint c = s.Px[so + x], a = c >> 24;
                if (a == 0) continue;
                if (a == 255) { px[o + x] = c & 0xFFFFFF; continue; }
                uint d = px[o + x], inv = 255 - a;
                uint r = ((c >> 16) & 255) + ((((d >> 16) & 255) * inv + 127) / 255);
                uint g = ((c >> 8) & 255) + ((((d >> 8) & 255) * inv + 127) / 255);
                uint bl = (c & 255) + (((d & 255) * inv + 127) / 255);
                px[o + x] = Math.Min(r, 255u) << 16 | Math.Min(g, 255u) << 8 | Math.Min(bl, 255u);
            }
        });
    }

    /// <summary>A strong blur (three box blurs) inside the area only, so nothing around it runs in.</summary>
    static void BlurArea(uint[] px, int w, int h, Rect area, int radius)
    {
        int x0 = Math.Clamp((int)Math.Floor(area.Left), 0, w), x1 = Math.Clamp((int)Math.Ceiling(area.Right), 0, w);
        int y0 = Math.Clamp((int)Math.Floor(area.Top), 0, h), y1 = Math.Clamp((int)Math.Ceiling(area.Bottom), 0, h);
        int rw = x1 - x0, rh = y1 - y0;
        if (rw < 2 || rh < 2) return;
        var a = new uint[rw * rh];
        var b = new uint[rw * rh];
        for (int y = 0; y < rh; y++) Array.Copy(px, (y0 + y) * w + x0, a, y * rw, rw);
        int r = Math.Max(1, Math.Min(radius, Math.Min(rw, rh) / 2));
        for (int pass = 0; pass < 3; pass++)
        {
            BoxRows(a, b, rw, rh, r);
            BoxColumns(b, a, rw, rh, r);
        }
        for (int y = 0; y < rh; y++) Array.Copy(a, y * rw, px, (y0 + y) * w + x0, rw);
    }

    static void BoxRows(uint[] src, uint[] dst, int w, int h, int r)
    {
        int n = 2 * r + 1;
        Parallel.For(0, h, y =>
        {
            int row = y * w, sr = 0, sg = 0, sb = 0;
            for (int i = -r; i <= r; i++) { uint c = src[row + Math.Clamp(i, 0, w - 1)]; sr += (int)(c >> 16 & 255); sg += (int)(c >> 8 & 255); sb += (int)(c & 255); }
            for (int x = 0; x < w; x++)
            {
                dst[row + x] = (uint)(sr / n) << 16 | (uint)(sg / n) << 8 | (uint)(sb / n);
                uint add = src[row + Math.Min(x + r + 1, w - 1)], rem = src[row + Math.Max(x - r, 0)];
                sr += (int)(add >> 16 & 255) - (int)(rem >> 16 & 255);
                sg += (int)(add >> 8 & 255) - (int)(rem >> 8 & 255);
                sb += (int)(add & 255) - (int)(rem & 255);
            }
        });
    }

    static void BoxColumns(uint[] src, uint[] dst, int w, int h, int r)
    {
        int n = 2 * r + 1;
        Parallel.For(0, w, x =>
        {
            int sr = 0, sg = 0, sb = 0;
            for (int i = -r; i <= r; i++) { uint c = src[Math.Clamp(i, 0, h - 1) * w + x]; sr += (int)(c >> 16 & 255); sg += (int)(c >> 8 & 255); sb += (int)(c & 255); }
            for (int y = 0; y < h; y++)
            {
                dst[y * w + x] = (uint)(sr / n) << 16 | (uint)(sg / n) << 8 | (uint)(sb / n);
                uint add = src[Math.Min(y + r + 1, h - 1) * w + x], rem = src[Math.Max(y - r, 0) * w + x];
                sr += (int)(add >> 16 & 255) - (int)(rem >> 16 & 255);
                sg += (int)(add >> 8 & 255) - (int)(rem >> 8 & 255);
                sb += (int)(add & 255) - (int)(rem & 255);
            }
        });
    }

    /// <summary>The view's part of the frame, enlarged to the whole frame (bilinear).</summary>
    static void Zoom(uint[] src, int w, int h, Rect v, uint[] dst)
    {
        double sx = v.Width / w, sy = v.Height / h;
        var xa = new int[w]; var xb = new int[w]; var wx = new int[w];
        for (int x = 0; x < w; x++)
        {
            double fx = v.X + (x + 0.5) * sx - 0.5;
            int i = (int)Math.Floor(fx);
            wx[x] = (int)((fx - i) * 256);
            xa[x] = Math.Clamp(i, 0, w - 1);
            xb[x] = Math.Clamp(i + 1, 0, w - 1);
        }
        Parallel.For(0, h, y =>
        {
            double fy = v.Y + (y + 0.5) * sy - 0.5;
            int j = (int)Math.Floor(fy), wy = (int)((fy - j) * 256);
            int ra = Math.Clamp(j, 0, h - 1) * w, rb = Math.Clamp(j + 1, 0, h - 1) * w, o = y * w;
            for (int x = 0; x < w; x++)
            {
                uint c00 = src[ra + xa[x]], c10 = src[ra + xb[x]], c01 = src[rb + xa[x]], c11 = src[rb + xb[x]];
                int fx = wx[x], ifx = 256 - fx, ify = 256 - wy;
                uint Ch(int shift)
                {
                    int top = (int)(c00 >> shift & 255) * ifx + (int)(c10 >> shift & 255) * fx;
                    int bottom = (int)(c01 >> shift & 255) * ifx + (int)(c11 >> shift & 255) * fx;
                    return (uint)((top * ify + bottom * wy + 32768) >> 16);
                }
                dst[o + x] = Ch(16) << 16 | Ch(8) << 8 | Ch(0);
            }
        });
    }
}

/// <summary>
/// Over the video in the recording window: draws the effects shown at the playhead, places a new one (drag with a tool
/// picked) and moves or reshapes the selected one by its handles.
/// </summary>
internal sealed class EditLayer : FrameworkElement
{
    public IReadOnlyList<VideoEdit> Edits = Array.Empty<VideoEdit>();
    public double Time;
    public int VideoW = 1, VideoH = 1;
    public VideoEdit? Selected;
    public EditKind? Tool;
    public Color Color = Annotator.Palette[0];
    public VideoEdit? Typing;                   // the text being typed: its text box shows it instead
    /// <summary>The part of the picture shown (a zoom being previewed); empty for all of it.</summary>
    public Rect View = Rect.Empty;

    /// <summary>Placed with the tool (the window gives it its time and adds it).</summary>
    public event Action<VideoEdit>? Created;
    public event Action<VideoEdit?>? SelectedChanged;
    /// <summary>Moved or reshaped.</summary>
    public event Action? Changed;
    /// <summary>A text was double-clicked.</summary>
    public event Action<VideoEdit>? EditText;

    int mode;                // 0 none, 1 placing, 2 moving, 3 a handle
    int handle;
    Point start, p0, q0;
    double size0;
    VideoEdit? draft;
    static readonly Pen Dash = Kit.Frozen(new Pen(Brushes.White, 1.5) { DashStyle = new DashStyle(new double[] { 4, 3 }, 0) });
    static readonly Pen DashShade = Kit.Frozen(new Pen(new SolidColorBrush(Color.FromArgb(0xA0, 0, 0, 0)), 3.5));
    static readonly Pen HandleEdge = Kit.Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0x2F, 0x6F, 0xE0)), 1.5));

    public EditLayer()
    {
        Focusable = false;
        System.Windows.Automation.AutomationProperties.SetName(this, "Video");
    }

    // Named for screen readers and UI tests (a plain element isn't listed otherwise).
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() =>
        new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this);

    /// <summary>Where the video is drawn in this layer (fitted and centered, as the player shows it).</summary>
    public Rect Display
    {
        get
        {
            double s = Math.Min(ActualWidth / VideoW, ActualHeight / VideoH);
            if (double.IsNaN(s) || s <= 0) s = 1;
            return new Rect((ActualWidth - VideoW * s) / 2, (ActualHeight - VideoH * s) / 2, VideoW * s, VideoH * s);
        }
    }
    Rect Shown => View.IsEmpty || View.Width <= 0 ? new Rect(0, 0, VideoW, VideoH) : View;
    bool Whole => View.IsEmpty || View.Width <= 0 || View.Width >= VideoW - 0.01;
    /// <summary>Screen pixels per video pixel (more while a zoom is previewed).</summary>
    public double Scale => Display.Width / Shown.Width;
    public Point ToVideo(Point p) { var d = Display; var v = Shown; return new Point(v.X + (p.X - d.X) / Scale, v.Y + (p.Y - d.Y) / Scale); }
    public Point ToScreen(Point v) { var d = Display; var s = Shown; return new Point(d.X + (v.X - s.X) * Scale, d.Y + (v.Y - s.Y) * Scale); }
    public Rect ToScreen(Rect r) => new(ToScreen(r.TopLeft), ToScreen(r.BottomRight));

    public bool Busy => mode != 0;

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var d = Display;
        double s = Scale;
        var shown = Shown;
        dc.PushClip(new RectangleGeometry(d));
        dc.PushTransform(new MatrixTransform(s, 0, 0, s, d.X - shown.X * s, d.Y - shown.Y * s));
        foreach (var e in Edits)
            if (e.At(Time) && e != Typing && e.Kind is EditKind.Text or EditKind.Arrow or EditKind.Box) EditPaint.Draw(dc, e, VideoH);
        if (draft != null && draft.Kind is EditKind.Arrow or EditKind.Box) EditPaint.Draw(dc, draft, VideoH);
        dc.Pop();

        // Outlines on top, in screen pixels: the area being placed, the selected blur or zoom area, the handles.
        if (draft != null && draft.Kind is EditKind.Blur or EditKind.Zoom) Outline(dc, AreaShown(draft), draft.Kind == EditKind.Zoom ? ZoomLabel(draft) : "Blur");
        var sel = Selected;
        if (sel != null && sel.At(Time) && draft == null && (sel.Kind != EditKind.Zoom || Whole))
        {
            if (sel.Kind is EditKind.Blur or EditKind.Zoom) Outline(dc, AreaShown(sel), sel.Kind == EditKind.Zoom ? ZoomLabel(sel) : "Blur");
            // Just outside a box or text, so its own edge still shows.
            else if (sel.Kind is EditKind.Box or EditKind.Text)
                Outline(dc, sel.Kind == EditKind.Text ? EditPaint.TextRect(sel) : sel.Area, null,
                        sel.Kind == EditKind.Box ? EditPaint.Stroke(VideoH) * s / 2 + 4 : 4);
            foreach (var h in Handles(sel)) DrawHandle(dc, ToScreen(h));
        }
        dc.Pop();
    }

    Rect AreaShown(VideoEdit e) => e.Kind == EditKind.Zoom ? EditZoom.Target(e.Area, VideoW, VideoH) : e.Area;

    string ZoomLabel(VideoEdit e) => $"Zoom {VideoW / EditZoom.Target(e.Area, VideoW, VideoH).Width:0.0}×";

    void Outline(DrawingContext dc, Rect videoRect, string? label, double outset = 0)
    {
        var r = ToScreen(videoRect);
        r.Inflate(outset, outset);
        dc.DrawRectangle(null, DashShade, r);
        dc.DrawRectangle(null, Dash, r);
        if (label == null) return;
        var f = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, Brushes.White, 1.0);
        var box = new Rect(r.X + 4, r.Y + 4, f.Width + 10, f.Height + 4);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)), null, box, 3, 3);
        dc.DrawText(f, new Point(box.X + 5, box.Y + 2));
    }

    static void DrawHandle(DrawingContext dc, Point p) =>
        dc.DrawRectangle(Brushes.White, HandleEdge, new Rect(p.X - 5, p.Y - 5, 10, 10));

    /// <summary>The handles of an effect, in video pixels: corners, an arrow's two ends, a text's size corner.</summary>
    List<Point> Handles(VideoEdit e)
    {
        if (e.Kind == EditKind.Arrow) return new() { e.P, e.Q };
        if (e.Kind == EditKind.Text) return new() { EditPaint.TextRect(e).BottomRight };
        var r = AreaShown(e);
        return new() { r.TopLeft, r.TopRight, r.BottomRight, r.BottomLeft };
    }

    int HandleAt(VideoEdit e, Point v)
    {
        double tol = 9 / Scale;
        var hs = Handles(e);
        for (int i = 0; i < hs.Count; i++) if ((hs[i] - v).Length <= tol) return i;
        return -1;
    }

    /// <summary>The top effect under the point (shown now). A zoom is picked by its edge, or anywhere once selected.</summary>
    VideoEdit? HitAt(Point v)
    {
        double tol = 8 / Scale;
        for (int i = Edits.Count - 1; i >= 0; i--)
        {
            var e = Edits[i];
            if (!e.At(Time)) continue;
            bool hit = e.Kind switch
            {
                EditKind.Text => EditPaint.TextRect(e).Contains(v),
                EditKind.Arrow => Distance(v, e.P, e.Q) <= Math.Max(tol, EditPaint.Stroke(VideoH)),
                EditKind.Zoom => e == Selected ? Grow(AreaShown(e), tol).Contains(v) : NearEdge(AreaShown(e), v, tol),
                _ => Grow(e.Area, tol).Contains(v),
            };
            if (hit) return e;
        }
        return null;
    }

    static Rect Grow(Rect r, double by) { r.Inflate(by, by); return r; }
    static bool NearEdge(Rect r, Point v, double tol) => Grow(r, tol).Contains(v) && !Grow(r, -tol).Contains(v);

    static double Distance(Point p, Point a, Point b)
    {
        var ab = b - a;
        double len = ab.LengthSquared;
        double t = len < 1e-9 ? 0 : Math.Clamp(((p - a) * ab) / len, 0, 1);
        return (p - (a + ab * t)).Length;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var v = ToVideo(e.GetPosition(this));
        e.Handled = true;
        if (Tool is EditKind k)
        {
            v = new Point(Math.Clamp(v.X, 0, VideoW), Math.Clamp(v.Y, 0, VideoH));     // a click in the black bars starts at the edge
            mode = 1;
            start = v;
            draft = new VideoEdit { Kind = k, P = v, Q = v, Color = Color, Size = EditPaint.DefaultTextSize(VideoH) };
            CaptureMouse();
            InvalidateVisual();
            return;
        }
        if (Selected != null && Selected.At(Time) && HandleAt(Selected, v) is int hnd and >= 0)
        {
            mode = 3; handle = hnd; start = v;
            p0 = Selected.P; q0 = Selected.Q; size0 = Selected.Size;
            if (Selected.Kind is EditKind.Box or EditKind.Blur or EditKind.Zoom)
            {
                // Corners are kept as top-left and bottom-right while reshaping.
                var r = AreaShown(Selected);
                p0 = r.TopLeft; q0 = r.BottomRight;
            }
            CaptureMouse();
            return;
        }
        var hit = HitAt(v);
        if (hit != Selected) { Selected = hit; SelectedChanged?.Invoke(hit); }
        if (hit != null)
        {
            if (e.ClickCount == 2 && hit.Kind == EditKind.Text) { EditText?.Invoke(hit); return; }
            mode = 2; start = v; p0 = hit.P; q0 = hit.Q;
            CaptureMouse();
        }
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var v = ToVideo(e.GetPosition(this));
        if (mode == 0)
        {
            Cursor = Tool == EditKind.Text ? Cursors.IBeam : Tool != null ? Cursors.Cross
                   : Selected != null && Selected.At(Time) && HandleAt(Selected, v) >= 0 ? Cursors.SizeNWSE
                   : HitAt(v) != null ? Cursors.SizeAll : null;
            return;
        }
        var w = (double)VideoW; var h = (double)VideoH;
        v = new Point(Math.Clamp(v.X, 0, w), Math.Clamp(v.Y, 0, h));
        if (mode == 1 && draft != null)
        {
            if (draft.Kind == EditKind.Text) draft.P = v;
            else draft.Q = v;
        }
        else if (mode == 2 && Selected is { } m)
        {
            var dlt = v - start;
            // Areas stay inside the picture; a text, arrow or box can reach past its edge but not leave it.
            var r = new Rect(p0 + dlt, q0 + dlt);
            var keep = m.Kind is EditKind.Blur or EditKind.Zoom ? r : new Rect(r.X + r.Width / 2, r.Y + r.Height / 2, 0, 0);
            if (m.Kind == EditKind.Text) keep = new Rect(p0 + dlt, new Size(0, 0));
            if (keep.Left < 0) dlt.X -= keep.Left;
            if (keep.Top < 0) dlt.Y -= keep.Top;
            if (keep.Right > w) dlt.X -= keep.Right - w;
            if (keep.Bottom > h) dlt.Y -= keep.Bottom - h;
            m.P = p0 + dlt; m.Q = q0 + dlt;
            Changed?.Invoke();
        }
        else if (mode == 3 && Selected is { } s)
        {
            switch (s.Kind)
            {
                case EditKind.Arrow:
                    if (handle == 0) s.P = v; else s.Q = v;
                    break;
                case EditKind.Text:
                    s.Size = Math.Clamp(size0 + (v.Y - start.Y) * 0.8, 8, h / 3);
                    break;
                default:
                    // The corner across from the one dragged stays put.
                    var fixedCorner = handle switch { 0 => q0, 1 => new Point(p0.X, q0.Y), 2 => p0, _ => new Point(q0.X, p0.Y) };
                    if (s.Kind == EditKind.Zoom)
                    {
                        double aspect = w / h, vw = Math.Max(Math.Abs(v.X - fixedCorner.X), w / EditZoom.MaxZoom);
                        double vh = vw / aspect;
                        v = new Point(fixedCorner.X + Math.Sign(v.X - fixedCorner.X + 1e-9) * vw, fixedCorner.Y + Math.Sign(v.Y - fixedCorner.Y + 1e-9) * vh);
                    }
                    var r = new Rect(fixedCorner, v);
                    if (s.Kind == EditKind.Zoom) r = EditZoom.Target(r, w, h);
                    s.P = r.TopLeft; s.Q = r.BottomRight;
                    break;
            }
            Changed?.Invoke();
        }
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (mode == 0) return;
        e.Handled = true;
        int was = mode;
        mode = 0;
        ReleaseMouseCapture();
        if (was == 1 && draft is { } d)
        {
            draft = null;
            Finish(d);
            Created?.Invoke(d);
        }
        InvalidateVisual();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (mode == 1) draft = null;
        mode = 0;
        InvalidateVisual();
    }

    /// <summary>A new effect's final shape: a sensible size when it was only clicked, areas as top-left and bottom-right.</summary>
    void Finish(VideoEdit d)
    {
        double w = VideoW, h = VideoH, tiny = 6 / Scale;
        var c = d.P;
        switch (d.Kind)
        {
            case EditKind.Arrow:
                if ((d.Q - d.P).Length < tiny) { d.P = new Point(c.X - w / 10, c.Y + h / 10); d.Q = c; }
                break;
            case EditKind.Text:
                break;
            default:
                var r = d.Area;
                if (r.Width < tiny || r.Height < tiny)
                {
                    double bw = d.Kind == EditKind.Zoom ? w / 2 : w / 5, bh = d.Kind == EditKind.Zoom ? h / 2 : h / 8;
                    r = new Rect(c.X - bw / 2, c.Y - bh / 2, bw, bh);
                }
                r.Intersect(new Rect(0, 0, w, h));
                if (r.IsEmpty) r = new Rect(w / 4, h / 4, w / 2, h / 2);
                if (d.Kind == EditKind.Zoom) r = EditZoom.Target(r, w, h);
                d.P = r.TopLeft; d.Q = r.BottomRight;
                break;
        }
    }
}

/// <summary>
/// Under the trim bar: a bar for each effect of the recording shown, from when it starts to when it ends. Drag a bar to
/// move it in time, its ends to change when it starts or ends; click it to select it, right-click for its menu. Its
/// height stays the same (bars that overlap in time go in rows, thinner when there are many), so the video doesn't
/// shrink as effects are added.
/// </summary>
internal sealed class EditLane : FrameworkElement
{
    public IReadOnlyList<VideoEdit> Edits = Array.Empty<VideoEdit>();
    public double Duration;
    public double Position;
    public VideoEdit? Selected;

    public event Action<VideoEdit?>? SelectedChanged;
    public event Action? Changed;
    public event Action<double>? Seek;
    public event Action<VideoEdit, Point>? Menu;
    public event Action<VideoEdit>? EditText;

    const double LaneH = 78, MinRows = 3, MinLength = 0.2;
    readonly List<(VideoEdit Edit, Rect Box)> boxes = new();
    int mode;                  // 0 none, 1 move, 2 start, 3 end
    VideoEdit? dragging;
    double grabT, a0, b0;

    static readonly Brush BlurFill = Kit.Frozen(new SolidColorBrush(Color.FromArgb(0xC0, 0x75, 0x75, 0x80)));
    static readonly Brush ZoomFill = Kit.Frozen(new SolidColorBrush(Color.FromArgb(0xC0, 0x00, 0x89, 0x7B)));
    static readonly Pen SelectedPen = Kit.Frozen(new Pen(Brushes.White, 2));
    static readonly Pen Head = Kit.Frozen(new Pen(new SolidColorBrush(Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF)), 1));
    static readonly Brush Track = Kit.Frozen(new SolidColorBrush(Color.FromArgb(0x24, 0x80, 0x80, 0x80)));
    static readonly Brush Dim = Kit.Frozen(new SolidColorBrush(Color.FromArgb(0xA0, 0xFF, 0xFF, 0xFF)));

    public EditLane()
    {
        Margin = new Thickness(0, 0, 0, 8);
        Height = LaneH;
        Cursor = Cursors.Hand;
        ToolTip = "Effects: drag a bar to move it in time, drag its ends to change when it starts or ends. " +
                  "Click one to select it (Delete removes it), right-click for more.";
        System.Windows.Automation.AutomationProperties.SetName(this, "Effects lane");
    }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() =>
        new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this);

    double X(double t) => Duration <= 0 ? 8 : 8 + (ActualWidth - 16) * t / Duration;
    double T(double x) => Duration <= 0 ? 0 : Math.Clamp((x - 8) / (ActualWidth - 16) * Duration, 0, Duration);

    /// <summary>Draws the bars again (after one was added, removed or moved).</summary>
    public void Refresh() => InvalidateVisual();

    /// <summary>In the order they were added, each bar in the first row where it overlaps none: a bar keeps its row as it is dragged.</summary>
    List<(VideoEdit Edit, int Row)> Rows()
    {
        var rows = new List<List<VideoEdit>>();
        var list = new List<(VideoEdit, int)>();
        foreach (var e in Edits)
        {
            int row = rows.FindIndex(r => r.All(o => o.B <= e.A + 1e-6 || o.A >= e.B - 1e-6));
            if (row < 0) { row = rows.Count; rows.Add(new()); }
            rows[row].Add(e);
            list.Add((e, row));
        }
        return list;
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        dc.DrawRoundedRectangle(Track, null, new Rect(8, 0, Math.Max(0, ActualWidth - 16), ActualHeight), 4, 4);
        boxes.Clear();
        var rows = Rows();
        if (rows.Count == 0)
        {
            var hint = new FormattedText("Effects you add (Text, Arrow, Box, Blur, Zoom) show here, from when they start to when they end.",
                                         CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, Dim, 1.0)
            { MaxTextWidth = Math.Max(1, ActualWidth - 32), MaxLineCount = 2, Trimming = TextTrimming.CharacterEllipsis };
            dc.DrawText(hint, new Point(16, (ActualHeight - hint.Height) / 2));
            return;
        }
        double rowH = (ActualHeight - 2) / Math.Max(MinRows, rows.Max(r => r.Row) + 1);
        foreach (var (e, row) in rows)
        {
            double x0 = X(e.A), x1 = Math.Max(X(e.B), x0 + 6);
            var r = new Rect(x0, row * rowH + 1 + Math.Min(2, rowH * 0.1), x1 - x0, Math.Max(2, rowH - 2 * Math.Min(2, rowH * 0.1)));
            boxes.Add((e, r));
            Brush fill = e.Kind switch
            {
                EditKind.Blur => BlurFill,
                EditKind.Zoom => ZoomFill,
                _ => Kit.Frozen(new SolidColorBrush(Color.FromArgb(0xD0, e.Color.R, e.Color.G, e.Color.B))),
            };
            dc.DrawRoundedRectangle(fill, e == Selected ? SelectedPen : null, r, 4, 4);
            if (r.Width > 18 && r.Height >= 9)
            {
                bool light = e.Kind is EditKind.Text or EditKind.Arrow or EditKind.Box && (0.2126 * e.Color.R + 0.7152 * e.Color.G + 0.0722 * e.Color.B) / 255 > 0.6;
                var f = new FormattedText(e.Label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), Math.Min(11.5, r.Height * 0.78),
                                          light ? Brushes.Black : Brushes.White, 1.0)
                { MaxTextWidth = Math.Max(1, r.Width - 10), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
                dc.PushClip(new RectangleGeometry(r));
                dc.DrawText(f, new Point(r.X + 5, r.Y + (r.Height - f.Height) / 2));
                dc.Pop();
            }
        }
        double px = X(Position);
        dc.DrawLine(Head, new Point(px, 0), new Point(px, ActualHeight));
    }

    (VideoEdit Edit, Rect Box)? HitAt(Point p)
    {
        for (int i = boxes.Count - 1; i >= 0; i--)
        {
            var r = boxes[i].Box;
            r.Inflate(4, 1);
            if (r.Contains(p)) return boxes[i];
        }
        return null;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var p = e.GetPosition(this);
        e.Handled = true;
        var hit = HitAt(p);
        if (hit is not { } h)
        {
            if (Selected != null) { Selected = null; SelectedChanged?.Invoke(null); InvalidateVisual(); }
            return;
        }
        if (h.Edit != Selected) { Selected = h.Edit; SelectedChanged?.Invoke(h.Edit); }
        if (e.ClickCount == 2 && h.Edit.Kind == EditKind.Text) { EditText?.Invoke(h.Edit); return; }
        // Shown at the playhead: jump into it when the playhead is elsewhere.
        if (!h.Edit.At(Position)) Seek?.Invoke(h.Edit.A + 0.001);
        dragging = h.Edit;
        mode = p.X <= h.Box.Left + 6 && h.Box.Width > 14 ? 2 : p.X >= h.Box.Right - 6 && h.Box.Width > 14 ? 3 : 1;
        grabT = T(p.X); a0 = h.Edit.A; b0 = h.Edit.B;
        CaptureMouse();
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (mode == 0 || dragging == null)
        {
            var hit = HitAt(p);
            Cursor = hit is { } h && h.Box.Width > 14 && (p.X <= h.Box.Left + 6 || p.X >= h.Box.Right - 6) ? Cursors.SizeWE : hit != null ? Cursors.SizeAll : Cursors.Hand;
            return;
        }
        double t = T(p.X), d = t - grabT;
        switch (mode)
        {
            case 1:
                d = Math.Clamp(d, -a0, Duration - b0);
                dragging.A = a0 + d; dragging.B = b0 + d;
                break;
            case 2:
                dragging.A = Math.Clamp(t, 0, b0 - MinLength);
                break;
            case 3:
                dragging.B = Math.Clamp(t, a0 + MinLength, Duration);
                break;
        }
        Changed?.Invoke();
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (mode == 0) return;
        mode = 0;
        dragging = null;
        ReleaseMouseCapture();
        Refresh();
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        var p = e.GetPosition(this);
        if (HitAt(p) is not { } h) return;
        e.Handled = true;
        if (h.Edit != Selected) { Selected = h.Edit; SelectedChanged?.Invoke(h.Edit); InvalidateVisual(); }
        Menu?.Invoke(h.Edit, p);
    }
}
