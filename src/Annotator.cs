using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace ReadyZoom;

/// <summary>The look of the dark floating toolbars used by still zoom, draw on screen and the editors.</summary>
internal static class Kit
{
    public static readonly Brush BarBrush = Frozen(new SolidColorBrush(Color.FromArgb(0xEB, 0x1C, 0x1C, 0x21)));
    public static readonly Brush MenuBrush = Frozen(new SolidColorBrush(Color.FromArgb(0xF7, 0x24, 0x24, 0x2A)));
    public static readonly Brush EdgeBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)));
    public static readonly Brush HoverBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x2A, 0xFF, 0xFF, 0xFF)));
    public static readonly Brush SelectedBrush = Frozen(new SolidColorBrush(Color.FromArgb(0xB0, 0x2F, 0x6F, 0xE0)));
    public static readonly Brush DimText = Frozen(new SolidColorBrush(Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF)));
    public static readonly FontFamily Glyphs = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    public static readonly FontFamily UiFont = new("Segoe UI");
    static readonly Brush Checker = MakeChecker();
    static readonly Brush NoneBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xE5, 0x39, 0x35)));
    const string SelectedTag = "selected";

    static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

    public static Border Bar(UIElement child, HorizontalAlignment h = HorizontalAlignment.Center, VerticalAlignment v = VerticalAlignment.Top) => new()
    {
        Child = child, Background = BarBrush, BorderBrush = EdgeBrush, BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(12), Padding = new Thickness(6, 4, 6, 4),
        HorizontalAlignment = h, VerticalAlignment = v, Cursor = Cursors.Arrow,
    };

    public static Border Separator() =>
        new() { Width = 1, Height = 22, Margin = new Thickness(6, 0, 6, 0), Background = EdgeBrush, VerticalAlignment = VerticalAlignment.Center };

    public static Border IconButton(string geometry, string tip, Action click, Action? rightClick = null)
    {
        var path = new Path
        {
            Data = Geometry.Parse(geometry), Stroke = Brushes.White, StrokeThickness = 1.5, Width = 16, Height = 16,
            StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        return Button(path, tip, click, rightClick);
    }

    public static Border GlyphButton(string glyph, string tip, Action click, double size = 16) =>
        Button(new TextBlock
        {
            Text = glyph, FontFamily = Glyphs, FontSize = size, Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        }, tip, click);

    public static Border TextButton(string text, string tip, Action click) =>
        Button(new TextBlock
        {
            Text = text, Foreground = Brushes.White, FontSize = 16, FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        }, tip, click);

    public static Border Button(UIElement child, string? tip, Action click, Action? rightClick = null)
    {
        var b = new Border
        {
            MinWidth = 32, Height = 32, CornerRadius = new CornerRadius(7), Background = Brushes.Transparent,
            Child = child, ToolTip = tip, Margin = new Thickness(1, 0, 1, 0), Cursor = Cursors.Hand, Padding = new Thickness(4, 0, 4, 0),
        };
        b.MouseEnter += (_, _) => { if (!IsSelected(b)) b.Background = HoverBrush; };
        b.MouseLeave += (_, _) => { if (!IsSelected(b)) b.Background = Brushes.Transparent; };
        b.MouseLeftButtonDown += (_, e) => e.Handled = true;
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        if (rightClick != null) b.PreviewMouseRightButtonDown += (_, e) => { e.Handled = true; rightClick(); };
        return b;
    }

    /// <summary>A small text button; <paramref name="on"/> shows it switched on.</summary>
    public static Border Chip(string text, string tip, Action click, bool on = false)
    {
        var b = Button(Label(text, 13), tip, click);
        b.Padding = new Thickness(8, 0, 8, 0);
        SetSelected(b, on);
        return b;
    }

    /// <summary>A row in a drop-down list.</summary>
    public static Border MenuItem(UIElement content, bool on, Action click)
    {
        var b = Button(content, null, click);
        b.HorizontalAlignment = HorizontalAlignment.Stretch;
        b.Padding = new Thickness(8, 0, 8, 0);
        if (content is FrameworkElement fe) fe.HorizontalAlignment = HorizontalAlignment.Left;
        SetSelected(b, on);
        return b;
    }

    static bool IsSelected(Border b) => ReferenceEquals(b.Tag, SelectedTag);

    public static void SetSelected(Border? b, bool on)
    {
        if (b == null) return;
        b.Tag = on ? SelectedTag : null;
        b.Background = on ? SelectedBrush : b.IsMouseOver ? HoverBrush : Brushes.Transparent;
    }

    public static TextBlock Label(string text, double size = 14) => new()
    {
        Text = text, Foreground = Brushes.White, FontSize = size, VerticalAlignment = VerticalAlignment.Center,
    };

    public static TextBlock Hint(string text) => new()
    {
        Text = text, Foreground = DimText, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(6, 0, 6, 0), TextWrapping = TextWrapping.Wrap, MaxWidth = 560,
    };

    /// <summary>A colour sample; null shows a crossed-out square ("none").</summary>
    public static FrameworkElement Swatch(Color? c, double size = 18)
    {
        var g = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 2, 0) };
        var radius = new CornerRadius(4);
        if (c is Color col && col.A < 255) g.Children.Add(new Border { CornerRadius = radius, Background = Checker });
        g.Children.Add(new Border
        {
            CornerRadius = radius, BorderBrush = EdgeBrush, BorderThickness = new Thickness(1.5),
            Background = c is Color f ? new SolidColorBrush(f) : Brushes.Transparent,
        });
        if (c == null) g.Children.Add(new Line { X1 = 3, Y1 = size - 3, X2 = size - 3, Y2 = 3, Stroke = NoneBrush, StrokeThickness = 1.6 });
        return g;
    }

    /// <summary>The small "opens a list" arrow.</summary>
    public static Path Chevron() => new()
    {
        Data = Geometry.Parse("M0,0 L4,4 L8,0"), Stroke = DimText, StrokeThickness = 1.4, Width = 8, Height = 5,
        Margin = new Thickness(5, 1, 1, 0), VerticalAlignment = VerticalAlignment.Center, Stretch = Stretch.None,
        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
    };

    public static StackPanel Row(params UIElement[] children)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var c in children) p.Children.Add(c);
        return p;
    }

    static Brush MakeChecker()
    {
        var dark = new GeometryGroup();
        dark.Children.Add(new RectangleGeometry(new Rect(0, 0, 4, 4)));
        dark.Children.Add(new RectangleGeometry(new Rect(4, 4, 4, 4)));
        var drawing = new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, 8, 8))));
        drawing.Children.Add(new GeometryDrawing(Brushes.LightGray, null, dark));
        var b = new DrawingBrush(drawing) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 8, 8), ViewportUnits = BrushMappingMode.Absolute };
        b.Freeze();
        return b;
    }
}

/// <summary>How one drawing looks. Lengths are in drawing units (the host's picture units) and stay as drawn.</summary>
internal sealed record Look
{
    public Color Color { get; set; }
    public double Width { get; set; }              // line thickness; a copied part's border
    public Color? Fill { get; set; }               // the inside of pen shapes, rectangles and ellipses
    public double Opacity { get; set; } = 1;       // highlighter
    public string Font { get; set; } = "Segoe UI";
    public double FontSize { get; set; }
    public bool Bold { get; set; }
    public bool Italic { get; set; }
    public bool Underline { get; set; }
    public bool Bullets { get; set; }
    public bool Numbers { get; set; }              // numbered lines (never together with bullets)
    public bool Shadow { get; set; }               // text and copied parts
    public Color? Back { get; set; }               // text background
    public int Level { get; set; }                 // pixelate strength
    public bool Border { get; set; }               // copied part's border
    public double Unit { get; set; } = 1;          // drawing units per screen pixel when it was drawn
    public Look Copy() => this with { };
}

/// <summary>One drawing on the surface: it can be selected, moved, restyled and undone.</summary>
internal abstract class Mark
{
    public Look Look;
    public FrameworkElement Visual { get; private set; } = null!;
    readonly TranslateTransform shift = new();

    protected Mark(Look look) => Look = look;
    public abstract DrawTool Kind { get; }
    public Vector Offset => new(shift.X, shift.Y);
    public void SetOffset(Vector v) { shift.X = v.X; shift.Y = v.Y; }

    protected void Place(FrameworkElement v, double x, double y)
    {
        Visual = v;
        v.RenderTransform = shift;
        v.Tag = this;
        Canvas.SetLeft(v, x);
        Canvas.SetTop(v, y);
    }

    /// <summary>Where it is on the surface, moves included.</summary>
    public abstract Rect Bounds { get; }

    public virtual bool Hit(Point p, double tol)
    {
        var b = Bounds;
        if (b.IsEmpty) return false;
        b.Inflate(tol, tol);
        return b.Contains(p);
    }

    /// <summary>Shows <see cref="Look"/>.</summary>
    public abstract void Apply();
    public virtual void MoveDone() { }
    public virtual object Save() => Look.Copy();
    public virtual void Load(object state)
    {
        if (state is Look l) Look = l.Copy();
        Apply();
    }

    protected static double Luma(Color c) => c.R * 0.3 + c.G * 0.59 + c.B * 0.11;
}

/// <summary>Pen and highlighter strokes, lines, arrows, rectangles and ellipses.</summary>
internal sealed class ShapeMark : Mark
{
    readonly DrawTool kind;
    readonly Path path = new() { IsHitTestVisible = false, StrokeLineJoin = PenLineJoin.Round };
    Geometry geom = Geometry.Empty;
    public readonly List<Point> Points = new();

    public ShapeMark(DrawTool kind, Look look) : base(look)
    {
        this.kind = kind;
        Place(path, 0, 0);
    }

    public override DrawTool Kind => kind;
    bool CanFill => kind is DrawTool.Pen or DrawTool.Rectangle or DrawTool.Ellipse;
    double StrokeWidth => kind == DrawTool.Highlighter ? Look.Width * 4 : Look.Width;

    public void Rebuild()
    {
        geom = Build();
        path.Data = geom;
    }

    public override void Apply()
    {
        Rebuild();
        var c = Look.Color;
        if (kind == DrawTool.Highlighter) c.A = (byte)Math.Round(255 * Math.Clamp(Look.Opacity, 0.05, 1));
        path.Stroke = new SolidColorBrush(c);
        path.StrokeThickness = StrokeWidth;
        path.StrokeStartLineCap = path.StrokeEndLineCap = kind == DrawTool.Highlighter ? PenLineCap.Square : PenLineCap.Round;
        path.Fill = CanFill && Look.Fill is Color f ? new SolidColorBrush(f) : null;
    }

    public override Rect Bounds
    {
        get
        {
            var b = geom.Bounds;
            if (b.IsEmpty) return Rect.Empty;
            b.Inflate(StrokeWidth / 2, StrokeWidth / 2);
            b.Offset(Offset);
            return b;
        }
    }

    public override bool Hit(Point p, double tol)
    {
        if (geom.IsEmpty()) return false;
        var q = p - Offset;
        if (path.Fill != null && geom.FillContains(q)) return true;
        return geom.StrokeContains(new Pen(null, StrokeWidth + 2 * tol), q);
    }

    Geometry Build()
    {
        if (Points.Count == 0) return Geometry.Empty;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            Point a = Points[0], b = Points[^1];
            switch (kind)
            {
                case DrawTool.Pen:
                case DrawTool.Highlighter:
                    Smooth(c, Points, kind == DrawTool.Pen && Look.Fill != null && Points.Count > 2);
                    break;
                case DrawTool.Line:
                case DrawTool.Arrow:
                    c.BeginFigure(a, false, false);
                    c.LineTo(b, true, true);
                    if (kind == DrawTool.Arrow && (b - a).Length > 0.01)
                    {
                        double ang = Math.Atan2(b.Y - a.Y, b.X - a.X);
                        double head = Math.Max(14 * Look.Unit, Look.Width * 3.2);
                        head = Math.Min(head, Math.Max((b - a).Length * 0.6, 4 * Look.Unit));
                        c.BeginFigure(new Point(b.X - head * Math.Cos(ang - 0.5), b.Y - head * Math.Sin(ang - 0.5)), false, false);
                        c.LineTo(b, true, true);
                        c.LineTo(new Point(b.X - head * Math.Cos(ang + 0.5), b.Y - head * Math.Sin(ang + 0.5)), true, true);
                    }
                    break;
                case DrawTool.Rectangle:
                    var r = new Rect(a, b);
                    c.BeginFigure(r.TopLeft, true, true);
                    c.PolyLineTo(new[] { r.TopRight, r.BottomRight, r.BottomLeft }, true, true);
                    break;
                case DrawTool.Ellipse:
                    var e = new Rect(a, b);
                    double rx = e.Width / 2, ry = e.Height / 2;
                    var mid = new Point(e.X + rx, e.Y + ry);
                    c.BeginFigure(new Point(mid.X - rx, mid.Y), true, true);
                    c.ArcTo(new Point(mid.X + rx, mid.Y), new Size(rx, ry), 0, false, SweepDirection.Clockwise, true, true);
                    c.ArcTo(new Point(mid.X - rx, mid.Y), new Size(rx, ry), 0, false, SweepDirection.Clockwise, true, true);
                    break;
            }
        }
        g.Freeze();
        return g;
    }

    /// <summary>A smooth line through the points (curves through the midpoints).</summary>
    static void Smooth(StreamGeometryContext c, List<Point> p, bool closed)
    {
        c.BeginFigure(p[0], closed, closed);
        if (p.Count == 1) { c.LineTo(p[0] + new Vector(0.01, 0), true, true); return; }
        if (p.Count == 2) { c.LineTo(p[1], true, true); return; }
        for (int i = 1; i < p.Count - 1; i++)
            c.QuadraticBezierTo(p[i], new Point((p[i].X + p[i + 1].X) / 2, (p[i].Y + p[i + 1].Y) / 2), true, true);
        c.LineTo(p[^1], true, true);
    }
}

/// <summary>A text box: typed in place, then shown as a label that can be moved and typed in again.</summary>
internal sealed class TextMark : Mark
{
    /// <summary>A text box with nothing around the text (so the app's theme can't add borders or padding).</summary>
    public static readonly Style PlainStyle = new(typeof(TextBox));
    public static readonly ControlTemplate PlainTemplate = MakeTemplate();

    public readonly Border Outer, Inner;
    public readonly TextBox Box;
    public readonly double Grab;          // the ring round the text that moves it while typing
    readonly Point origin;

    public TextMark(Look look, Point textAt) : base(look)
    {
        Grab = GrabFor(look);
        origin = new Point(textAt.X - Grab - PadX(look), textAt.Y - Grab - PadTop(look));
        Box = new TextBox
        {
            Style = PlainStyle, Template = PlainTemplate, AcceptsReturn = true, AcceptsTab = false, TextWrapping = TextWrapping.NoWrap,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0), MinHeight = 0,
            FocusVisualStyle = null, Cursor = Cursors.IBeam,
        };
        Inner = new Border { Child = Box };
        Outer = new Border { Child = Inner, Padding = new Thickness(Grab), Background = Brushes.Transparent, Cursor = Cursors.SizeAll };
        Place(Outer, origin.X, origin.Y);
        SetEditing(false);
        Apply();
    }

    public override DrawTool Kind => DrawTool.Text;
    public static double GrabFor(Look l) => 7 * l.Unit;
    static double PadX(Look l) => l.FontSize * 0.28;
    static double PadTop(Look l) => l.FontSize * 0.06;

    public string Text { get => Box.Text; set => Box.Text = value; }

    public void SetEditing(bool on)
    {
        Box.IsReadOnly = !on;
        Box.Focusable = on;
        Box.IsHitTestVisible = on;
        Outer.IsHitTestVisible = on;
        Box.MinWidth = on ? Math.Max(Look.FontSize * 0.6, 4 * Look.Unit) : 0;
    }

    public override void Apply()
    {
        var L = Look;
        Box.FontFamily = new FontFamily(L.Font);
        Box.FontSize = Math.Max(1, L.FontSize);
        Box.FontWeight = L.Bold ? FontWeights.Bold : FontWeights.Normal;
        Box.FontStyle = L.Italic ? FontStyles.Italic : FontStyles.Normal;
        Box.TextDecorations = L.Underline ? TextDecorations.Underline : null;
        Box.Foreground = new SolidColorBrush(L.Color);
        Box.CaretBrush = new SolidColorBrush(L.Color);
        Box.Effect = L.Shadow
            ? new DropShadowEffect
            {
                Color = Luma(L.Color) > 150 ? Colors.Black : Colors.White, ShadowDepth = 1.6 * L.Unit, Direction = 315,
                BlurRadius = 4 * L.Unit, Opacity = 0.85,
            }
            : null;
        Inner.Background = L.Back is Color b ? new SolidColorBrush(b) : null;
        Inner.Padding = new Thickness(PadX(L), PadTop(L), PadX(L), L.FontSize * 0.1);
        Inner.CornerRadius = new CornerRadius(L.FontSize * 0.18);
        if (!Box.IsReadOnly) Box.MinWidth = Math.Max(L.FontSize * 0.6, 4 * L.Unit);
    }

    public override Rect Bounds
    {
        get
        {
            var size = Inner.RenderSize;
            if (size.Width <= 0 || !Inner.IsArrangeValid)
            {
                Outer.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                size = Inner.DesiredSize;
            }
            return new Rect(origin.X + Grab + Offset.X, origin.Y + Grab + Offset.Y, size.Width, size.Height);
        }
    }

    public override object Save() => (Look.Copy(), Text);

    public override void Load(object state)
    {
        if (state is ValueTuple<Look, string> s)
        {
            Look = s.Item1.Copy();
            Text = s.Item2;
        }
        Apply();
    }

    static ControlTemplate MakeTemplate()
    {
        var t = new ControlTemplate(typeof(TextBox)) { VisualTree = new FrameworkElementFactory(typeof(Decorator), "PART_ContentHost") };
        t.Seal();
        return t;
    }
}

/// <summary>A pixelated area. Moved, it pixelates the picture where it lands.</summary>
internal sealed class PixelMark : Mark
{
    public readonly Rect Area;
    readonly Image img = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
    readonly Func<Rect, int, ImageSource?> make;

    public PixelMark(Rect area, Look look, Func<Rect, int, ImageSource?> make) : base(look)
    {
        Area = area;
        this.make = make;
        img.Width = area.Width;
        img.Height = area.Height;
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.NearestNeighbor);
        Place(img, area.X, area.Y);
        Apply();
    }

    public override DrawTool Kind => DrawTool.Pixelate;
    public bool HasImage => img.Source != null;

    public override Rect Bounds
    {
        get { var r = Area; r.Offset(Offset); return r; }
    }

    public override void Apply()
    {
        var src = make(Bounds, Annotator.BlockFor(Look.Level));
        if (src != null) img.Source = src;
    }

    public override void MoveDone() => Apply();
}

/// <summary>A copied part of the picture (a rectangle or a freehand outline), with an optional border and shadow.</summary>
internal sealed class CutMark : Mark
{
    public readonly Rect Area;
    readonly Canvas box = new() { IsHitTestVisible = false };
    readonly Path edge = new() { StrokeLineJoin = PenLineJoin.Round };
    readonly Geometry? shape;     // freehand outline, relative to the area; null = the whole rectangle

    public CutMark(Rect area, BitmapSource src, Geometry? shape, Look look) : base(look)
    {
        Area = area;
        this.shape = shape;
        var img = new Image { Source = src, Width = area.Width, Height = area.Height, Stretch = Stretch.Fill };
        if (shape != null) img.Clip = shape;
        edge.Data = shape ?? new RectangleGeometry(new Rect(0, 0, area.Width, area.Height));
        box.Width = area.Width;
        box.Height = area.Height;
        box.Children.Add(img);
        box.Children.Add(edge);
        Place(box, area.X, area.Y);
        Apply();
    }

    public override DrawTool Kind => DrawTool.Cutout;

    public override Rect Bounds
    {
        get
        {
            var r = Area;
            if (Look.Border) r.Inflate(Look.Width / 2, Look.Width / 2);
            r.Offset(Offset);
            return r;
        }
    }

    public override bool Hit(Point p, double tol)
    {
        if (shape == null) return base.Hit(p, tol);
        var q = p - Offset - (Vector)Area.TopLeft;
        return shape.FillContains(q) || shape.StrokeContains(new Pen(null, 2 * tol + (Look.Border ? Look.Width : 0)), q);
    }

    public override void Apply()
    {
        edge.Stroke = Look.Border ? new SolidColorBrush(Look.Color) : null;
        edge.StrokeThickness = Look.Width;
        box.Effect = Look.Shadow
            ? new DropShadowEffect { Color = Colors.Black, ShadowDepth = 4 * Look.Unit, Direction = 300, BlurRadius = 14 * Look.Unit, Opacity = 0.55 }
            : null;
    }
}

/// <summary>
/// Drawing on top of a picture or the screen, shared by still zoom, draw on screen and the capture editor: select and
/// move, pen, highlighter, line, arrow, rectangle, ellipse, text, pixelate, copy a part, and eraser, with colours
/// (your own too), thickness, fill, text formatting and undo/redo. Every drawing stays an object that can be selected,
/// moved and changed. Drawing units are whatever the host's picture uses; <see cref="Zoom"/> tells how many screen
/// units one drawing unit covers, so new drawings have the same on-screen size at any zoom.
/// </summary>
internal sealed class Annotator
{
    public static readonly Color[] Palette =
    {
        Color.FromRgb(0xE5, 0x39, 0x35), Color.FromRgb(0xFB, 0x8C, 0x00), Color.FromRgb(0xFD, 0xD8, 0x35), Color.FromRgb(0x43, 0xA0, 0x47),
        Color.FromRgb(0x1E, 0x88, 0xE5), Color.FromRgb(0x8E, 0x24, 0xAA), Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0x21, 0x21, 0x21),
    };
    public static readonly string[] PaletteNames = { "Red", "Orange", "Yellow", "Green", "Blue", "Purple", "White", "Black" };
    static readonly double[] Sizes = { 2, 3, 5, 8, 12, 18, 26 };
    static readonly double[] TextSizes = { 12, 14, 16, 18, 20, 22, 24, 28, 32, 40, 48, 64, 80, 96 };
    static readonly double[] Opacities = { 0.2, 0.35, 0.5, 0.65, 0.8 };
    static readonly double[] FillAlphas = { 1, 0.75, 0.5, 0.25 };
    static readonly string[] LevelNames = { "Light", "Medium", "Heavy", "Very heavy" };
    static readonly int[] Blocks = { 5, 10, 16, 28 };
    static readonly string[] Popular =
    {
        "Segoe UI", "Arial", "Calibri", "Cambria", "Comic Sans MS", "Consolas", "Courier New", "Georgia", "Impact",
        "Segoe Print", "Segoe Script", "Tahoma", "Times New Roman", "Trebuchet MS", "Verdana",
    };
    const int MaxCustom = 12;

    /// <summary>What the user draws on; hosts lay it over their picture.</summary>
    public Grid Surface { get; } = new() { Background = Brushes.Transparent, ClipToBounds = true, Focusable = true, FocusVisualStyle = null };
    readonly Canvas layer = new();                                  // the drawings, bottom to top
    readonly Canvas overlay = new() { IsHitTestVisible = false };   // selection frame and previews
    readonly Rectangle selOuter = new() { Stroke = new SolidColorBrush(Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF)), Visibility = Visibility.Collapsed };
    readonly Rectangle selInner = new()
    {
        Stroke = new SolidColorBrush(Color.FromRgb(0x2F, 0x6F, 0xE0)), StrokeDashArray = new DoubleCollection { 4, 3 }, Visibility = Visibility.Collapsed,
    };

    /// <summary>Screen units per drawing unit (the zoom level).</summary>
    public Func<double> Zoom { get; set; } = () => 1;
    /// <summary>A pixelated copy of the picture under a rectangle (drawing units), in blocks of the given number of pixels. The pixelate tool only shows when set.</summary>
    public Func<Rect, int, ImageSource?>? Pixelate { get; set; }
    /// <summary>A copy of the picture under a rectangle (drawing units). The copy-a-part tool only shows when set.</summary>
    public Func<Rect, BitmapSource?>? Crop { get; set; }
    public Action<string, double>? Message { get; set; }
    /// <summary>Called when the user starts drawing (still zoom uses it to stop panning).</summary>
    public Action? DrawingStarted { get; set; }

    public DrawTool Tool { get; private set; }
    public Color Color { get; private set; }
    public double Size { get; private set; }
    public bool IsTyping => editing != null;
    public bool HasDrawings => layer.Children.Count > 0;
    /// <summary>A drop-down list is open (still zoom must not close when it takes the focus).</summary>
    public bool MenuOpen => popup is { IsOpen: true };

    readonly DrawOptions O;
    readonly Dictionary<DrawTool, Border> toolButtons = new();
    readonly List<(Border b, Color c)> swatches = new();
    StackPanel? swatchPanel;
    WrapPanel? options;
    Ellipse? sizeDot;
    Popup? popup;

    Mark? selected;
    TextMark? editing;
    object? editBefore;
    bool editIsNew;

    enum Drag { None, Move, Pen, Shape, Pixel, CutRect, CutFree, Erase }
    Drag drag;
    Point downAt;
    Mark? dragMark;
    Vector dragFrom;
    bool moved;
    TextMark? clickedText;
    Rectangle? preview;
    Polyline? lasso;
    double selZoom = -1;

    sealed record Op(Action Undo, Action Redo);
    readonly Stack<Op> undo = new(), redo = new();

    public Annotator(AppSettings s)
    {
        s.Draw ??= new DrawOptions();
        O = s.Draw;
        Tool = Keepable(s.PenTool);
        Color = ParseColor(s.PenColor);
        Size = Math.Clamp(s.PenSize, 1, 40);
        overlay.Children.Add(selOuter);
        overlay.Children.Add(selInner);
        Surface.Children.Add(layer);
        Surface.Children.Add(overlay);
        Surface.PreviewMouseLeftButtonDown += OnDown;
        Surface.PreviewMouseMove += OnMove;
        Surface.PreviewMouseLeftButtonUp += OnUp;
        Surface.LostMouseCapture += (_, e) => { if (drag != Drag.None && e.OriginalSource == Surface) EndDrag(Mouse.GetPosition(Surface)); };
        SetTool(Tool, false);
    }

    /// <summary>Tools worth starting with next time (the others are one-off jobs).</summary>
    static DrawTool Keepable(DrawTool t) =>
        t is DrawTool.Eraser or DrawTool.Pixelate or DrawTool.Select or DrawTool.Cutout ? DrawTool.Pen : t;

    public void SaveTo(AppSettings s)
    {
        s.PenTool = Keepable(Tool);
        s.PenColor = Color.ToString();
        s.PenSize = Size;
    }

    // ------------------------------------------------------------------ picture helpers for the hosts

    public static int BlockFor(int level) => Blocks[Math.Clamp(level, 0, Blocks.Length - 1)];

    /// <summary>A blocky copy of part of a picture, for the pixelate tool (shown stretched with nearest-neighbour).</summary>
    public static ImageSource? PixelatedCopy(BitmapSource src, Int32Rect r, int block)
    {
        if (!Fit(src, ref r)) return null;
        block = Math.Max(1, block);
        int w = Math.Max(1, (int)Math.Round(r.Width / (double)block)), h = Math.Max(1, (int)Math.Round(r.Height / (double)block));
        var small = new TransformedBitmap(new CroppedBitmap(src, r), new ScaleTransform((double)w / r.Width, (double)h / r.Height));
        small.Freeze();
        return small;
    }

    /// <summary>A copy of part of a picture, for the copy-a-part tool.</summary>
    public static BitmapSource? Cut(BitmapSource src, Int32Rect r)
    {
        if (!Fit(src, ref r)) return null;
        var c = new CroppedBitmap(src, r);
        c.Freeze();
        return c;
    }

    /// <summary>The pixels under a rectangle in drawing units, at <paramref name="k"/> pixels per unit.</summary>
    public static Int32Rect PixelRect(Rect r, double k)
    {
        int x = (int)Math.Floor(r.X * k), y = (int)Math.Floor(r.Y * k);
        return new Int32Rect(x, y, Math.Max(1, (int)Math.Ceiling(r.Right * k) - x), Math.Max(1, (int)Math.Ceiling(r.Bottom * k) - y));
    }

    static bool Fit(BitmapSource src, ref Int32Rect r)
    {
        int x0 = Math.Clamp(r.X, 0, src.PixelWidth), y0 = Math.Clamp(r.Y, 0, src.PixelHeight);
        int x1 = Math.Clamp(r.X + r.Width, 0, src.PixelWidth), y1 = Math.Clamp(r.Y + r.Height, 0, src.PixelHeight);
        r = new Int32Rect(x0, y0, x1 - x0, y1 - y0);
        return r.Width > 0 && r.Height > 0;
    }

    public static Color ParseColor(string s)
    {
        try { return (Color)ColorConverter.ConvertFromString(s); }
        catch { return Palette[0]; }
    }

    static Color? ParseOptional(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        try { return (Color)ColorConverter.ConvertFromString(s); }
        catch { return null; }
    }

    static string Hex(Color? c) => c is Color x ? x.ToString() : "";
    static string Hex6(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    // ------------------------------------------------------------------ toolbar

    /// <summary>Adds the tool, colour, thickness and undo buttons to a toolbar row (a wrap panel, so nothing is ever cut off).</summary>
    public void AddTools(Panel row)
    {
        var tools = new StackPanel { Orientation = Orientation.Horizontal };
        void Add(DrawTool t, string icon, string tip)
        {
            var b = Kit.IconButton(icon, tip, () => SetTool(t, false));
            toolButtons[t] = b;
            tools.Children.Add(b);
        }
        Add(DrawTool.Select, Icons.Select, "Select and move: drag any drawing to move it, double-click text to change it (V)");
        Add(DrawTool.Pen, Icons.Pen, "Pen (P)");
        Add(DrawTool.Highlighter, Icons.Highlighter, "Highlighter (H)");
        Add(DrawTool.Line, Icons.Line, "Line (L)");
        Add(DrawTool.Arrow, Icons.Arrow, "Arrow (A)");
        Add(DrawTool.Rectangle, Icons.Rectangle, "Rectangle (R)");
        Add(DrawTool.Ellipse, Icons.Ellipse, "Ellipse (O)");
        Add(DrawTool.Text, Icons.Text, "Text: click where it goes, or click a text to change it; drag a text to move it (T)");
        if (Pixelate != null) Add(DrawTool.Pixelate, Icons.Pixelate, "Pixelate: drag over anything private (X)");
        if (Crop != null) Add(DrawTool.Cutout, Icons.Cutout, "Copy a part: drag round part of the picture, then drag the copy where you want it (M)");
        Add(DrawTool.Eraser, Icons.Eraser, "Eraser: click or drag over a drawing to remove it (E)");
        row.Children.Add(tools);
        row.Children.Add(Kit.Separator());

        swatchPanel = new StackPanel { Orientation = Orientation.Horizontal };
        BuildSwatches();
        row.Children.Add(swatchPanel);
        row.Children.Add(Kit.Separator());

        sizeDot = new Ellipse { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var edit = new StackPanel { Orientation = Orientation.Horizontal };
        edit.Children.Add(Kit.Button(sizeDot, "Thickness, or text size for text: click for bigger, right-click for smaller ([ and ])",
            () => SizeStep(1, true), () => SizeStep(-1)));
        edit.Children.Add(Kit.Separator());
        edit.Children.Add(Kit.IconButton(Icons.Undo, "Undo (Ctrl+Z)", Undo));
        edit.Children.Add(Kit.IconButton(Icons.Redo, "Redo (Ctrl+Y)", Redo));
        edit.Children.Add(Kit.IconButton(Icons.Trash, "Erase all drawings (Delete, when nothing is selected)", ClearAll));
        row.Children.Add(edit);
        RefreshUi();
    }

    /// <summary>The toolbar's rows: the host's row, then a row of options for the tool or the selected drawing.</summary>
    public UIElement WithOptions(Panel row)
    {
        options = new WrapPanel { MinHeight = 32 };
        var line = new Border
        {
            BorderBrush = Kit.EdgeBrush, BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(2, 4, 2, 0),
            Padding = new Thickness(0, 4, 0, 0), Child = options,
        };
        var stack = new StackPanel();
        stack.Children.Add(row);
        stack.Children.Add(line);
        BuildOptions();
        return stack;
    }

    void BuildSwatches()
    {
        if (swatchPanel == null) return;
        swatchPanel.Children.Clear();
        swatches.Clear();
        for (int i = 0; i < Palette.Length; i++) AddSwatch(Palette[i], $"{PaletteNames[i]} ({i + 1})", null);
        foreach (var hex in O.CustomColors.ToList())
            if (ParseOptional(hex) is Color c)
                AddSwatch(c, $"Your colour {Hex6(c)} (right-click to take it off the bar)", () => RemoveCustom(hex));
        Border plus = null!;
        plus = Kit.IconButton(Icons.CustomColor, "Choose your own colour and keep it on the bar", () => OpenPicker(plus));
        swatchPanel.Children.Add(plus);
        RefreshSwatches();
    }

    void AddSwatch(Color c, string tip, Action? remove)
    {
        var sw = new Border
        {
            Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(c),
            BorderBrush = Kit.EdgeBrush, BorderThickness = new Thickness(2), Margin = new Thickness(3, 0, 3, 0),
            ToolTip = tip, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center,
        };
        sw.MouseLeftButtonDown += (_, e) => e.Handled = true;
        sw.MouseLeftButtonUp += (_, e) => { e.Handled = true; SetColor(c, false); };
        if (remove != null)
        {
            sw.PreviewMouseRightButtonDown += (_, e) => e.Handled = true;
            sw.PreviewMouseRightButtonUp += (_, e) => { e.Handled = true; remove(); };
        }
        swatches.Add((sw, c));
        swatchPanel!.Children.Add(sw);
    }

    void AddCustom(Color c)
    {
        string hex = Hex6(c);
        O.CustomColors.RemoveAll(h => string.Equals(h, hex, StringComparison.OrdinalIgnoreCase));
        O.CustomColors.Add(hex);
        while (O.CustomColors.Count > MaxCustom) O.CustomColors.RemoveAt(0);
        BuildSwatches();
    }

    void RemoveCustom(string hex)
    {
        O.CustomColors.Remove(hex);
        BuildSwatches();
        Message?.Invoke("Colour taken off the bar", 1);
    }

    Mark? Current => (Mark?)editing ?? selected;
    Color ActiveColor => Current?.Look.Color ?? Color;

    void RefreshUi()
    {
        foreach (var kv in toolButtons) Kit.SetSelected(kv.Value, kv.Key == Tool);
        RefreshSwatches();
        UpdateSizeDot();
        BuildOptions();
    }

    void RefreshSwatches()
    {
        var c = ActiveColor;
        foreach (var (b, col) in swatches) b.BorderBrush = col == c ? Brushes.White : Kit.EdgeBrush;
    }

    void UpdateSizeDot()
    {
        if (sizeDot == null) return;
        var m = Current;
        double s = m is ShapeMark or CutMark ? m.Look.Width / m.Look.Unit : Size;
        sizeDot.Width = sizeDot.Height = Math.Clamp(s, 2, 20);
        sizeDot.Fill = new SolidColorBrush(ActiveColor);
    }

    // ------------------------------------------------------------------ the options row

    void BuildOptions()
    {
        var row = options;
        if (row == null) return;
        row.Children.Clear();
        var m = Current;
        if (m == null && Tool == DrawTool.Select)
        {
            row.Children.Add(Kit.Hint("Click a drawing to select it, then drag it to move it. Double-click a text to change it."));
            return;
        }
        if (m != null && m != editing) row.Children.Add(Caption(KindName(m.Kind)));
        switch (m?.Kind ?? Tool)
        {
            case DrawTool.Pen:
                FillOption(m, true);
                row.Children.Add(Kit.Hint("A fill colours the inside of the shape you draw"));
                break;
            case DrawTool.Rectangle:
            case DrawTool.Ellipse:
                FillOption(m, false);
                row.Children.Add(Kit.Hint("Hold Shift for a square or circle"));
                break;
            case DrawTool.Highlighter:
                OpacityOption(m);
                break;
            case DrawTool.Line:
            case DrawTool.Arrow:
                row.Children.Add(Kit.Hint("Hold Shift for straight lines in 45° steps"));
                break;
            case DrawTool.Text:
                TextOptions(m as TextMark);
                break;
            case DrawTool.Pixelate:
                LevelOption(m);
                break;
            case DrawTool.Cutout:
                CutOptions(m as CutMark);
                break;
            case DrawTool.Eraser:
                row.Children.Add(Kit.Hint("Click or drag over drawings to remove them"));
                break;
        }
        if (m != null && m != editing)
        {
            row.Children.Add(Kit.Separator());
            row.Children.Add(Kit.IconButton(Icons.Trash, "Delete this drawing (Delete)", DeleteSelected));
        }
    }

    static TextBlock Caption(string text)
    {
        var t = Kit.Label(text, 13);
        t.Foreground = Kit.DimText;
        t.Margin = new Thickness(6, 0, 6, 0);
        return t;
    }

    static string ToolName(DrawTool t) => t switch
    {
        DrawTool.Select => "Select and move",
        DrawTool.Cutout => "Copy a part",
        _ => t.ToString(),
    };

    static string KindName(DrawTool t) => t switch
    {
        DrawTool.Pen => "Pen drawing",
        DrawTool.Highlighter => "Highlight",
        DrawTool.Pixelate => "Pixelated area",
        DrawTool.Cutout => "Copied part",
        _ => t.ToString(),
    };

    /// <summary>Applies an option to the drawing being changed (when it has that option) and keeps it for new drawings.</summary>
    void Option(Func<Mark, bool> applies, Action<Mark> onMark, Action keep)
    {
        if (Current is Mark m && applies(m)) Change(m, onMark);
        keep();
        RefreshUi();
        RefocusEditor();
    }

    void FillOption(Mark? m, bool pen)
    {
        Color? fill = m != null ? m.Look.Fill : ParseOptional(pen ? O.PenFill : O.ShapeFill);
        Border b = null!;
        b = Kit.Button(Kit.Row(Kit.Label("Fill", 13), Kit.Swatch(fill), Kit.Chevron()), "Fill the inside with a colour", () =>
            ColorMenu(b, fill, "No fill", c => Option(x => x is ShapeMark && x.Kind != DrawTool.Highlighter, x => x.Look.Fill = c,
                () => { if (pen) O.PenFill = Hex(c); else O.ShapeFill = Hex(c); })));
        b.Padding = new Thickness(8, 0, 8, 0);
        options!.Children.Add(b);
    }

    void OpacityOption(Mark? m)
    {
        double cur = m?.Look.Opacity ?? O.HighlightOpacity;
        options!.Children.Add(Caption("Opacity"));
        foreach (var a in Opacities)
            options.Children.Add(Kit.Chip($"{a * 100:0}%", "How strong the highlighter is",
                () => Option(x => x.Kind == DrawTool.Highlighter, x => x.Look.Opacity = a, () => O.HighlightOpacity = a), Math.Abs(cur - a) < 0.01));
    }

    void LevelOption(Mark? m)
    {
        int cur = m?.Look.Level ?? O.PixelLevel;
        options!.Children.Add(Caption("Strength"));
        for (int i = 0; i < LevelNames.Length; i++)
        {
            int level = i;
            options.Children.Add(Kit.Chip(LevelNames[i], $"Blocks of {Blocks[i]} pixels",
                () => Option(x => x is PixelMark, x => x.Look.Level = level, () => O.PixelLevel = level), cur == level));
        }
    }

    void CutOptions(CutMark? c)
    {
        var row = options!;
        if (c == null)
        {
            row.Children.Add(Caption("Shape"));
            row.Children.Add(Kit.Chip("Rectangle", "Copy a rectangle", () => { O.CutFreehand = false; RefreshUi(); }, !O.CutFreehand));
            row.Children.Add(Kit.Chip("Freehand", "Draw round the part to copy", () => { O.CutFreehand = true; RefreshUi(); }, O.CutFreehand));
            row.Children.Add(Kit.Separator());
        }
        bool border = c?.Look.Border ?? O.CutBorder, shadow = c?.Look.Shadow ?? O.CutShadow;
        row.Children.Add(Kit.Chip("Border", "A border in the drawing colour and thickness",
            () => Option(x => x is CutMark, x => x.Look.Border = !border, () => O.CutBorder = !border), border));
        row.Children.Add(Kit.Chip("Shadow", "A soft shadow under the copy",
            () => Option(x => x is CutMark, x => x.Look.Shadow = !shadow, () => O.CutShadow = !shadow), shadow));
        row.Children.Add(Kit.Hint(c == null
            ? "Drag round part of the picture to copy it"
            : "Drag the copy to move it; the colour and thickness buttons set its border"));
    }

    void TextOptions(TextMark? t)
    {
        var row = options!;
        var L = t?.Look;
        string font = L?.Font ?? O.Font;
        double size = L != null ? L.FontSize / L.Unit : O.TextSize;
        bool bold = L?.Bold ?? O.Bold, italic = L?.Italic ?? O.Italic, underline = L?.Underline ?? O.Underline;
        bool bullets = L?.Bullets ?? O.Bullets, numbers = L?.Numbers ?? O.Numbers, shadow = L?.Shadow ?? O.TextShadow;
        Color? back = L != null ? L.Back : ParseOptional(O.TextBackground);

        Border fontButton = null!;
        var fontName = new TextBlock
        {
            Text = font, FontFamily = new FontFamily(font), Foreground = Brushes.White, FontSize = 13, MaxWidth = 140,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
        };
        fontButton = Kit.Button(Kit.Row(fontName, Kit.Chevron()), "Font", () => FontMenu(fontButton, font));
        fontButton.Padding = new Thickness(8, 0, 8, 0);
        row.Children.Add(fontButton);

        Border sizeButton = null!;
        sizeButton = Kit.Button(Kit.Row(Kit.Label($"{size:0}", 13), Kit.Chevron()), "Text size ([ and ])", () => SizeMenu(sizeButton, size));
        sizeButton.Padding = new Thickness(8, 0, 8, 0);
        row.Children.Add(sizeButton);
        row.Children.Add(Kit.Separator());

        row.Children.Add(Toggle(new TextBlock { Text = "B", FontWeight = FontWeights.Bold }, "Bold (Ctrl+B)", bold, () => SetTextFlag(TextFlag.Bold, !bold)));
        row.Children.Add(Toggle(new TextBlock { Text = "I", FontStyle = FontStyles.Italic, FontFamily = new FontFamily("Georgia") }, "Italic (Ctrl+I)", italic,
            () => SetTextFlag(TextFlag.Italic, !italic)));
        row.Children.Add(Toggle(new TextBlock { Text = "U", TextDecorations = TextDecorations.Underline }, "Underline (Ctrl+U)", underline,
            () => SetTextFlag(TextFlag.Underline, !underline)));
        row.Children.Add(Kit.Chip("•  List", "Bullets: every line starts with a bullet", () => SetTextFlag(TextFlag.Bullets, !bullets), bullets));
        row.Children.Add(Kit.Chip("1.  List", "Numbering: the lines are numbered 1, 2, 3…", () => SetTextFlag(TextFlag.Numbers, !numbers), numbers));
        row.Children.Add(Kit.Chip("Shadow", "A shadow behind the letters, so they stand out on any picture",
            () => SetTextFlag(TextFlag.Shadow, !shadow), shadow));
        row.Children.Add(Kit.Separator());

        Border backButton = null!;
        backButton = Kit.Button(Kit.Row(Kit.Label("Background", 13), Kit.Swatch(back), Kit.Chevron()), "A coloured box behind the text", () =>
            ColorMenu(backButton, back, "No background", c => Option(x => x is TextMark, x => x.Look.Back = c, () => O.TextBackground = Hex(c))));
        backButton.Padding = new Thickness(8, 0, 8, 0);
        row.Children.Add(backButton);
        if (t == editing && t != null)
            row.Children.Add(Kit.Hint("Enter: new line  ·  Esc, Ctrl+Enter or a click outside: done  ·  drag the edge to move it"));
    }

    static Border Toggle(TextBlock face, string tip, bool on, Action click)
    {
        face.Foreground = Brushes.White;
        face.FontSize = 15;
        face.HorizontalAlignment = HorizontalAlignment.Center;
        face.VerticalAlignment = VerticalAlignment.Center;
        var b = Kit.Button(face, tip, click);
        Kit.SetSelected(b, on);
        return b;
    }

    enum TextFlag { Bold, Italic, Underline, Bullets, Numbers, Shadow }

    void SetTextFlag(TextFlag f, bool on)
    {
        Option(x => x is TextMark, x =>
        {
            var l = x.Look;
            switch (f)
            {
                case TextFlag.Bold: l.Bold = on; break;
                case TextFlag.Italic: l.Italic = on; break;
                case TextFlag.Underline: l.Underline = on; break;
                case TextFlag.Shadow: l.Shadow = on; break;
                case TextFlag.Bullets or TextFlag.Numbers:
                    bool wasBullets = l.Bullets, wasNumbers = l.Numbers;
                    l.Bullets = f == TextFlag.Bullets && on;
                    l.Numbers = f == TextFlag.Numbers && on;
                    if (x is TextMark t)
                    {
                        t.Text = Listed(t.Text, wasBullets, wasNumbers, l.Bullets, l.Numbers);
                        if (t == editing) t.Box.CaretIndex = t.Box.Text.Length;
                    }
                    break;
            }
        }, () =>
        {
            switch (f)
            {
                case TextFlag.Bold: O.Bold = on; break;
                case TextFlag.Italic: O.Italic = on; break;
                case TextFlag.Underline: O.Underline = on; break;
                case TextFlag.Shadow: O.TextShadow = on; break;
                case TextFlag.Bullets: O.Bullets = on; if (on) O.Numbers = false; break;
                case TextFlag.Numbers: O.Numbers = on; if (on) O.Bullets = false; break;
            }
        });
    }

    void ToggleText(TextFlag f)
    {
        var l = Current is TextMark t ? t.Look : null;
        bool now = f switch
        {
            TextFlag.Bold => l?.Bold ?? O.Bold,
            TextFlag.Italic => l?.Italic ?? O.Italic,
            TextFlag.Underline => l?.Underline ?? O.Underline,
            TextFlag.Shadow => l?.Shadow ?? O.TextShadow,
            TextFlag.Numbers => l?.Numbers ?? O.Numbers,
            _ => l?.Bullets ?? O.Bullets,
        };
        SetTextFlag(f, !now);
    }

    static readonly System.Text.RegularExpressions.Regex NumberStart = new(@"^\d{1,3}\.(\s|$)");

    /// <summary>How many characters of <paramref name="line"/> are its bullet or number (only the kind the text has).</summary>
    static int ListPrefix(string line, bool bullets, bool numbers)
    {
        if (bullets && (line.StartsWith("• ") || line == "•")) return Math.Min(2, line.Length);
        if (numbers && NumberStart.Match(line) is { Success: true } m) return m.Length;
        return 0;
    }

    /// <summary>
    /// Takes the old bullets or numbers off every line and puts the new ones on: a bullet, or 1., 2., 3.… in line order.
    /// </summary>
    static string Listed(string s, bool wasBullets, bool wasNumbers, bool bullets, bool numbers)
    {
        var lines = s.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string rest = lines[i][ListPrefix(lines[i], wasBullets, wasNumbers)..];
            lines[i] = (bullets ? "• " : numbers ? $"{i + 1}. " : "") + rest;
        }
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>Numbers the lines 1, 2, 3… again (after a line was added or removed), keeping the caret where it was.</summary>
    static void Renumber(TextBox box)
    {
        string old = box.Text;
        var lines = old.Replace("\r\n", "\n").Split('\n');
        int caret = box.CaretIndex, at = 0, caretLine = lines.Length - 1, caretCol = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            int len = lines[i].Length;
            if (caret <= at + len) { caretLine = i; caretCol = caret - at; break; }
            at += len + Environment.NewLine.Length;
        }
        string redone = Listed(old, false, true, false, true);
        if (redone == old) return;
        var newLines = redone.Split(Environment.NewLine);
        int oldPrefix = ListPrefix(lines[caretLine], false, true), newPrefix = ListPrefix(newLines[caretLine], false, true);
        int pos = 0;
        for (int i = 0; i < caretLine; i++) pos += newLines[i].Length + Environment.NewLine.Length;
        box.Text = redone;
        box.CaretIndex = pos + Math.Max(newPrefix, caretCol - oldPrefix + newPrefix);
    }

    void SetTextSize(double v) =>
        Option(x => x is TextMark, x => x.Look.FontSize = v * x.Look.Unit, () => O.TextSize = v);

    // ------------------------------------------------------------------ drop-down lists

    void ShowPopup(FrameworkElement target, UIElement content)
    {
        ClosePopup();
        var p = new Popup
        {
            PlacementTarget = target, Placement = PlacementMode.Bottom, VerticalOffset = 6, StaysOpen = false, AllowsTransparency = true,
            Child = new Border
            {
                Background = Kit.MenuBrush, BorderBrush = Kit.EdgeBrush, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10), Padding = new Thickness(8), Child = content,
            },
        };
        p.Closed += (_, _) => { if (popup == p) popup = null; RefocusEditor(); };
        popup = p;
        p.IsOpen = true;
    }

    void ClosePopup()
    {
        if (popup is not Popup p) return;
        popup = null;
        p.IsOpen = false;
    }

    void RefocusEditor()
    {
        var t = editing;
        if (t == null) return;
        t.Box.Dispatcher.BeginInvoke(() => { if (editing == t && !t.Box.IsKeyboardFocused) t.Box.Focus(); }, DispatcherPriority.Input);
    }

    IEnumerable<Color> AllColors() =>
        Palette.Concat(O.CustomColors.Select(ParseOptional).OfType<Color>()).Distinct();

    /// <summary>A list of colours (or none) and opacities, for fills and text backgrounds.</summary>
    void ColorMenu(FrameworkElement target, Color? current, string noneLabel, Action<Color?> pick)
    {
        double alpha = current is Color cur ? cur.A / 255.0 : 1;
        Color rgb = current is Color cc ? Color.FromRgb(cc.R, cc.G, cc.B) : Color;
        var panel = new StackPanel { Width = 264 };
        var none = Kit.Chip(noneLabel, noneLabel, () => { ClosePopup(); pick(null); }, current == null);
        none.HorizontalAlignment = HorizontalAlignment.Left;
        panel.Children.Add(none);
        var grid = new WrapPanel { Margin = new Thickness(0, 6, 0, 6) };
        foreach (var c in AllColors())
        {
            var col = c;
            var sw = new Border
            {
                Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(col), Margin = new Thickness(3),
                BorderBrush = current is Color k && k.R == col.R && k.G == col.G && k.B == col.B ? Brushes.White : Kit.EdgeBrush,
                BorderThickness = new Thickness(2), Cursor = Cursors.Hand, ToolTip = Hex6(col),
            };
            sw.MouseLeftButtonDown += (_, e) => e.Handled = true;
            sw.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                ClosePopup();
                pick(Color.FromArgb((byte)Math.Round(alpha * 255), col.R, col.G, col.B));
            };
            grid.Children.Add(sw);
        }
        panel.Children.Add(grid);
        var row = Kit.Row(Caption("Opacity"));
        foreach (var a in FillAlphas)
            row.Children.Add(Kit.Chip($"{a * 100:0}%", "How see-through it is", () =>
            {
                ClosePopup();
                pick(Color.FromArgb((byte)Math.Round(a * 255), rgb.R, rgb.G, rgb.B));
            }, current != null && Math.Abs(alpha - a) < 0.02));
        panel.Children.Add(row);
        ShowPopup(target, panel);
    }

    static readonly Lazy<List<string>> installedFonts = new(() =>
    {
        var en = XmlLanguage.GetLanguage("en-us");
        return Fonts.SystemFontFamilies
            .Select(f => f.FamilyNames.TryGetValue(en, out var n) ? n : f.Source)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
    });

    void FontMenu(FrameworkElement target, string current)
    {
        var all = installedFonts.Value;
        var list = new StackPanel();
        Border? currentItem = null;
        void Item(string name, bool inItsOwnFace)
        {
            var label = new TextBlock
            {
                Text = name, Foreground = Brushes.White, FontSize = 14, VerticalAlignment = VerticalAlignment.Center,
                FontFamily = inItsOwnFace ? new FontFamily(name) : Kit.UiFont,
            };
            bool on = string.Equals(name, current, StringComparison.OrdinalIgnoreCase);
            var b = Kit.MenuItem(label, on, () => { ClosePopup(); SetFont(name); });
            if (on && currentItem == null) currentItem = b;
            list.Children.Add(b);
        }
        foreach (var f in Popular.Where(p => all.Contains(p, StringComparer.OrdinalIgnoreCase))) Item(f, true);
        list.Children.Add(new Border { Height = 1, Background = Kit.EdgeBrush, Margin = new Thickness(4, 6, 4, 6) });
        foreach (var f in all) Item(f, false);
        var scroll = new ScrollViewer { Content = list, MaxHeight = 400, Width = 270, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        ShowPopup(target, scroll);
    }

    void SetFont(string name) =>
        Option(x => x is TextMark, x => x.Look.Font = name, () => O.Font = name);

    void SizeMenu(FrameworkElement target, double current)
    {
        var list = new StackPanel { Width = 90 };
        foreach (var s in TextSizes)
        {
            double v = s;
            list.Children.Add(Kit.MenuItem(Kit.Label($"{v:0}", 14), Math.Abs(v - current) < 0.5, () => { ClosePopup(); SetTextSize(v); }));
        }
        ShowPopup(target, new ScrollViewer { Content = list, MaxHeight = 400, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
    }

    /// <summary>Pick any colour (a saturation/brightness square, a hue strip and a hex box), use it, or keep it on the bar.</summary>
    void OpenPicker(FrameworkElement target)
    {
        const double W = 230, H = 150;
        Rgb2Hsv(ActiveColor, out double h, out double s, out double v);
        var hueFace = new SolidColorBrush();
        var square = new Grid { Width = W, Height = H, Background = hueFace, Cursor = Cursors.Cross, ClipToBounds = true };
        square.Children.Add(new Border { Background = new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0) });
        square.Children.Add(new Border { Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90) });
        var knob = new Ellipse
        {
            Width = 14, Height = 14, Stroke = Brushes.White, StrokeThickness = 2, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Effect = new DropShadowEffect { ShadowDepth = 0, BlurRadius = 3, Opacity = 0.9 },
        };
        square.Children.Add(knob);
        var rainbow = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        for (int i = 0; i <= 6; i++) rainbow.GradientStops.Add(new GradientStop(Hsv2Rgb(i * 60 % 360, 1, 1), i / 6.0));
        var hue = new Grid { Width = W, Height = 18, Background = rainbow, Margin = new Thickness(0, 10, 0, 0), Cursor = Cursors.Hand };
        var hueKnob = new Border
        {
            Width = 7, BorderBrush = Brushes.White, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(3),
            HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false,
        };
        hue.Children.Add(hueKnob);
        var sample = new Border { Width = 46, Height = 30, CornerRadius = new CornerRadius(6), BorderBrush = Kit.EdgeBrush, BorderThickness = new Thickness(1) };
        var hex = new TextBox
        {
            Style = TextMark.PlainStyle, Template = TextMark.PlainTemplate, Width = 80, Foreground = Brushes.White, CaretBrush = Brushes.White,
            FontFamily = new FontFamily("Consolas"), FontSize = 14, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center, MaxLength = 7, ToolTip = "Type a colour code, such as #1E88E5",
        };
        var hexBox = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(7, 4, 7, 4), Child = hex, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        };
        bool typing = false;
        Color Now() => Hsv2Rgb(h, s, v);
        void Update()
        {
            hueFace.Color = Hsv2Rgb(h, 1, 1);
            knob.Margin = new Thickness(s * W - 7, (1 - v) * H - 7, 0, 0);
            hueKnob.Margin = new Thickness(h / 360 * (W - 7), 0, 0, 0);
            sample.Background = new SolidColorBrush(Now());
            if (!typing) hex.Text = Hex6(Now());
        }
        void Track(FrameworkElement el, Action<Point> set)
        {
            el.MouseLeftButtonDown += (_, e) => { e.Handled = true; el.CaptureMouse(); set(e.GetPosition(el)); Update(); };
            el.MouseMove += (_, e) => { if (el.IsMouseCaptured) { set(e.GetPosition(el)); Update(); } };
            el.MouseLeftButtonUp += (_, e) => { e.Handled = true; el.ReleaseMouseCapture(); };
        }
        Track(square, p => { s = Math.Clamp(p.X / W, 0, 1); v = 1 - Math.Clamp(p.Y / H, 0, 1); });
        Track(hue, p => h = Math.Clamp(p.X / W, 0, 0.9999) * 360);
        hex.TextChanged += (_, _) =>
        {
            if (!hex.IsKeyboardFocused) return;
            var t = hex.Text.Trim().TrimStart('#');
            if (t.Length != 6 || !int.TryParse(t, System.Globalization.NumberStyles.HexNumber, null, out int n)) return;
            Rgb2Hsv(Color.FromRgb((byte)(n >> 16), (byte)(n >> 8), (byte)n), out h, out s, out v);
            typing = true;
            Update();
            typing = false;
        };
        var use = Kit.Chip("Use", "Draw with this colour", () => { ClosePopup(); SetColor(Now()); });
        var keep = Kit.Chip("Add to the bar", "Keep this colour on the toolbar (right-click it there to take it off)", () =>
        {
            var c = Now();
            ClosePopup();
            AddCustom(c);
            SetColor(c);
        });
        Kit.SetSelected(keep, true);
        var panel = new StackPanel();
        panel.Children.Add(square);
        panel.Children.Add(hue);
        var mid = Kit.Row(sample, hexBox);
        mid.Margin = new Thickness(0, 10, 0, 8);
        panel.Children.Add(mid);
        var buttons = Kit.Row(use, keep);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        panel.Children.Add(buttons);
        Update();
        ShowPopup(target, panel);
    }

    static Color Hsv2Rgb(double h, double s, double v)
    {
        double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
        (double r, double g, double b) = (h % 360) switch
        {
            < 60 => (c, x, 0d),
            < 120 => (x, c, 0d),
            < 180 => (0d, c, x),
            < 240 => (0d, x, c),
            < 300 => (x, 0d, c),
            _ => (c, 0d, x),
        };
        static byte B(double d) => (byte)Math.Round(Math.Clamp(d, 0, 1) * 255);
        return Color.FromRgb(B(r + m), B(g + m), B(b + m));
    }

    static void Rgb2Hsv(Color c, out double h, out double s, out double v)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        v = max;
        s = max <= 0 ? 0 : d / max;
        if (d <= 0) h = 0;
        else if (max == r) h = 60 * ((g - b) / d % 6);
        else if (max == g) h = 60 * ((b - r) / d + 2);
        else h = 60 * ((r - g) / d + 4);
        if (h < 0) h += 360;
    }

    // ------------------------------------------------------------------ keys

    /// <summary>Tool, colour, size, undo and delete keys. Returns true when the key was used.</summary>
    public bool HandleKey(Key key, ModifierKeys mods)
    {
        if (IsTyping) return false;
        bool ctrl = (mods & ModifierKeys.Control) != 0, shift = (mods & ModifierKeys.Shift) != 0;
        if ((mods & ModifierKeys.Alt) != 0) return false;
        switch (key)
        {
            case Key.Z when ctrl: if (shift) Redo(); else Undo(); return true;
            case Key.Y when ctrl: Redo(); return true;
            case Key.B when ctrl && Current is TextMark: ToggleText(TextFlag.Bold); return true;
            case Key.I when ctrl && Current is TextMark: ToggleText(TextFlag.Italic); return true;
            case Key.U when ctrl && Current is TextMark: ToggleText(TextFlag.Underline); return true;
            case Key.Delete: case Key.Back:
                if (selected != null) DeleteSelected(); else ClearAll();
                return true;
            case Key.OemOpenBrackets: SizeStep(-1); return true;
            case Key.OemCloseBrackets: SizeStep(1); return true;
            case >= Key.D1 and <= Key.D8 when !ctrl: SetColor(Palette[key - Key.D1]); return true;
            case >= Key.NumPad1 and <= Key.NumPad8 when !ctrl: SetColor(Palette[key - Key.NumPad1]); return true;
        }
        if (ctrl) return false;
        DrawTool? t = key switch
        {
            Key.V => DrawTool.Select, Key.P => DrawTool.Pen, Key.H => DrawTool.Highlighter, Key.L => DrawTool.Line,
            Key.A => DrawTool.Arrow, Key.R => DrawTool.Rectangle, Key.O => DrawTool.Ellipse, Key.T => DrawTool.Text,
            Key.E => DrawTool.Eraser, Key.X when Pixelate != null => DrawTool.Pixelate, Key.M when Crop != null => DrawTool.Cutout, _ => null,
        };
        if (t == null) return false;
        SetTool(t.Value);
        return true;
    }

    /// <summary>Esc: closes a list, finishes the text or drops the selection. False when there was nothing to do.</summary>
    public bool Escape()
    {
        if (MenuOpen) { ClosePopup(); return true; }
        if (editing != null) { EndEdit(); return true; }
        if (selected != null) { Select(null); return true; }
        return false;
    }

    // ------------------------------------------------------------------ tools, colours, sizes

    public void SetTool(DrawTool t, bool announce = true)
    {
        ClosePopup();
        EndEdit();
        if ((t == DrawTool.Pixelate && Pixelate == null) || (t == DrawTool.Cutout && Crop == null)) t = DrawTool.Pen;
        Tool = t;
        if (t != DrawTool.Select) Select(null, false);
        Surface.Cursor = t switch { DrawTool.Text => Cursors.IBeam, DrawTool.Select => Cursors.Arrow, _ => Cursors.Cross };
        RefreshUi();
        if (announce) Message?.Invoke(ToolName(t), 0.9);
    }

    public void SetColor(Color c, bool announce = true)
    {
        if (Current is Mark m && m.Kind != DrawTool.Pixelate) Change(m, x => x.Look.Color = c);
        Color = c;
        if ((Tool is DrawTool.Eraser or DrawTool.Pixelate) && Current == null) SetTool(DrawTool.Pen, false);
        RefreshUi();
        RefocusEditor();
        if (announce)
        {
            int i = Array.IndexOf(Palette, c);
            Message?.Invoke(i >= 0 ? PaletteNames[i] : Hex6(c), 0.9);
        }
    }

    public void SizeStep(int dir) => SizeStep(dir, false);

    void SizeStep(int dir, bool wrap)
    {
        var m = Current;
        bool text = m is TextMark || (m == null && Tool == DrawTool.Text);
        var list = text ? TextSizes : Sizes;
        double cur = m is TextMark tm ? tm.Look.FontSize / tm.Look.Unit
            : m is ShapeMark or CutMark ? m.Look.Width / m.Look.Unit
            : text ? O.TextSize : Size;
        int i = Array.FindIndex(list, s => s >= cur - 0.01);
        if (i < 0) i = list.Length - 1;
        double v = list[wrap && dir > 0 && i >= list.Length - 1 ? 0 : Math.Clamp(i + dir, 0, list.Length - 1)];
        if (text)
        {
            SetTextSize(v);
            Message?.Invoke($"Text size {v:0}", 0.9);
            return;
        }
        if (m is ShapeMark or CutMark) Change(m, x => x.Look.Width = v * x.Look.Unit);
        Size = v;
        RefreshUi();
        Message?.Invoke($"Thickness {v:0}", 0.9);
    }

    double Z => Math.Max(Zoom(), 0.01);
    double Tol => 6 / Z;

    /// <summary>A new drawing's look, from the current tool options, at the current zoom.</summary>
    Look NewLook(DrawTool t)
    {
        double u = 1 / Z;
        var l = new Look { Color = Color, Width = Size * u, Unit = u };
        switch (t)
        {
            case DrawTool.Pen: l.Fill = ParseOptional(O.PenFill); break;
            case DrawTool.Rectangle: case DrawTool.Ellipse: l.Fill = ParseOptional(O.ShapeFill); break;
            case DrawTool.Highlighter: l.Opacity = O.HighlightOpacity; break;
            case DrawTool.Pixelate: l.Level = O.PixelLevel; break;
            case DrawTool.Cutout: l.Border = O.CutBorder; l.Shadow = O.CutShadow; break;
            case DrawTool.Text:
                l.Font = O.Font; l.FontSize = O.TextSize * u; l.Bold = O.Bold; l.Italic = O.Italic; l.Underline = O.Underline;
                l.Bullets = O.Bullets; l.Numbers = O.Numbers && !O.Bullets; l.Shadow = O.TextShadow; l.Back = ParseOptional(O.TextBackground);
                break;
        }
        return l;
    }

    /// <summary>Call when the zoom changes, so the selection frame keeps its on-screen thickness.</summary>
    public void RefreshAttributes() => UpdateSelBox();

    public void ZoomChanged()
    {
        if (Current != null && Math.Abs(Z - selZoom) > selZoom * 0.01) UpdateSelBox();
    }

    // ------------------------------------------------------------------ selection

    void Select(Mark? m, bool refresh = true)
    {
        selected = m;
        UpdateSelBox();
        if (refresh) RefreshUi();
    }

    void UpdateSelBox()
    {
        var m = Current;
        var b = m != null && layer.Children.Contains(m.Visual) ? m.Bounds : Rect.Empty;
        if (b.IsEmpty)
        {
            selOuter.Visibility = selInner.Visibility = Visibility.Collapsed;
            return;
        }
        double z = Z;
        b.Inflate(3 / z, 3 / z);
        foreach (var (r, w) in new[] { (selOuter, 3.0), (selInner, 1.5) })
        {
            Canvas.SetLeft(r, b.X);
            Canvas.SetTop(r, b.Y);
            r.Width = b.Width;
            r.Height = b.Height;
            r.StrokeThickness = w / z;
            r.Visibility = Visibility.Visible;
        }
        selZoom = z;
    }

    void DeleteSelected()
    {
        if (selected is not Mark m) return;
        RemoveMark(m);
        Select(null);
    }

    Mark? HitTest(Point p, Func<Mark, bool>? only = null)
    {
        double tol = Tol;
        for (int i = layer.Children.Count - 1; i >= 0; i--)
            if (layer.Children[i] is FrameworkElement { Tag: Mark m } && (only == null || only(m)) && m.Hit(p, tol)) return m;
        return null;
    }

    // ------------------------------------------------------------------ mouse

    void OnDown(object sender, MouseButtonEventArgs e)
    {
        ClosePopup();
        var p = e.GetPosition(Surface);
        if (editing != null)
        {
            if (editing.Box.IsMouseOver) return;                                // placing the caret or selecting text
            e.Handled = true;
            if (editing.Visual.IsMouseOver) { BeginMove(editing, p); return; }    // the ring round the text moves it
            EndEdit();                                                          // a click outside finishes the text
            return;
        }
        if (drag != Drag.None) return;
        DrawingStarted?.Invoke();
        e.Handled = true;
        downAt = p;
        moved = false;
        dragMark = null;
        clickedText = null;
        switch (Tool)
        {
            case DrawTool.Select:
                var hit = HitTest(p);
                Select(hit);
                if (hit is TextMark ht && e.ClickCount >= 2) { EditExisting(ht); return; }
                if (hit != null) BeginMove(hit, p);
                return;
            case DrawTool.Text:
                if (HitTest(p, m => m is TextMark) is TextMark t) { clickedText = t; BeginMove(t, p); return; }
                StartText(p);
                return;
            case DrawTool.Cutout:
                if (HitTest(p, m => m is CutMark) is CutMark c) { Select(c); BeginMove(c, p); return; }
                Select(null);
                Begin(O.CutFreehand ? Drag.CutFree : Drag.CutRect);
                return;
            case DrawTool.Eraser:
                Begin(Drag.Erase);
                EraseAt(p);
                return;
            case DrawTool.Pen:
            case DrawTool.Highlighter:
                var pen = new ShapeMark(Tool, NewLook(Tool));
                pen.Points.Add(p);
                pen.Apply();
                layer.Children.Add(pen.Visual);
                dragMark = pen;
                Begin(Drag.Pen);
                return;
            case DrawTool.Pixelate:
                Begin(Drag.Pixel);
                return;
            default:
                Begin(Drag.Shape);
                return;
        }
    }

    void Begin(Drag d)
    {
        drag = d;
        Surface.CaptureMouse();
    }

    void BeginMove(Mark m, Point p)
    {
        dragMark = m;
        dragFrom = m.Offset;
        downAt = p;
        moved = false;
        Begin(Drag.Move);
    }

    void OnMove(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(Surface);
        if (drag == Drag.None)
        {
            if (editing == null && e.LeftButton == MouseButtonState.Released) Surface.Cursor = CursorAt(p);
            return;
        }
        e.Handled = true;
        switch (drag)
        {
            case Drag.Move:
                var d = p - downAt;
                if (!moved && d.Length * Z < 3) return;
                moved = true;
                dragMark!.SetOffset(Keep(dragMark, dragFrom + d));
                UpdateSelBox();
                return;
            case Drag.Pen:
                var pen = (ShapeMark)dragMark!;
                if ((p - pen.Points[^1]).Length * Z >= 1.5) { pen.Points.Add(p); pen.Rebuild(); }
                return;
            case Drag.Shape:
                if (dragMark == null)
                {
                    if ((p - downAt).Length * Z < 3) return;
                    dragMark = new ShapeMark(Tool, NewLook(Tool));
                    layer.Children.Add(dragMark.Visual);
                }
                var shape = (ShapeMark)dragMark;
                shape.Points.Clear();
                shape.Points.AddRange(ShapePoints(Tool, downAt, p));
                shape.Apply();
                return;
            case Drag.Pixel:
            case Drag.CutRect:
                ShowPreview(new Rect(downAt, p));
                return;
            case Drag.CutFree:
                if (lasso == null)
                {
                    lasso = new Polyline
                    {
                        Stroke = Brushes.White, StrokeThickness = 1.5 / Z, StrokeDashArray = new DoubleCollection { 4, 3 },
                        Fill = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), StrokeLineJoin = PenLineJoin.Round,
                    };
                    lasso.Points.Add(downAt);
                    overlay.Children.Add(lasso);
                }
                if ((p - lasso.Points[^1]).Length * Z >= 2) lasso.Points.Add(p);
                return;
            case Drag.Erase:
                EraseAt(p);
                return;
        }
    }

    void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (drag == Drag.None) return;
        e.Handled = true;
        EndDrag(e.GetPosition(Surface));
    }

    void EndDrag(Point p)
    {
        var d = drag;
        drag = Drag.None;
        if (Surface.IsMouseCaptured) Surface.ReleaseMouseCapture();
        var m = dragMark;
        dragMark = null;
        switch (d)
        {
            case Drag.Move:
                if (m != null && moved)
                {
                    m.MoveDone();
                    Vector from = dragFrom, to = m.Offset;
                    Push(new Op(() => { m.SetOffset(from); m.MoveDone(); }, () => { m.SetOffset(to); m.MoveDone(); }));
                }
                else if (!moved && clickedText != null && editing == null) EditExisting(clickedText);
                clickedText = null;
                break;
            case Drag.Pen:
                if (m is ShapeMark pen)
                {
                    if ((p - pen.Points[^1]).Length > 0.01) pen.Points.Add(p);
                    pen.Apply();
                    Record(pen);
                }
                break;
            case Drag.Shape:
                if (m != null) Record(m);
                break;
            case Drag.Pixel:
                HidePreview();
                MakePixel(Clip(new Rect(downAt, p)));
                break;
            case Drag.CutRect:
                HidePreview();
                MakeCut(Clip(new Rect(downAt, p)), null);
                break;
            case Drag.CutFree:
                var pts = lasso?.Points.ToList() ?? new List<Point>();
                if (lasso != null) { overlay.Children.Remove(lasso); lasso = null; }
                MakeCut(Rect.Empty, pts);
                break;
        }
        UpdateSelBox();
    }

    Cursor CursorAt(Point p) => Tool switch
    {
        DrawTool.Select => HitTest(p) != null ? Cursors.SizeAll : Cursors.Arrow,
        DrawTool.Text => HitTest(p, m => m is TextMark) != null ? Cursors.SizeAll : Cursors.IBeam,
        DrawTool.Cutout => HitTest(p, m => m is CutMark) != null ? Cursors.SizeAll : Cursors.Cross,
        DrawTool.Eraser => HitTest(p) != null ? Cursors.Hand : Cursors.Cross,
        _ => Cursors.Cross,
    };

    /// <summary>Pixelated areas stay on the picture (they show what is under them).</summary>
    Vector Keep(Mark m, Vector off)
    {
        if (m is not PixelMark pm) return off;
        double W = Surface.ActualWidth, H = Surface.ActualHeight;
        double minX = -pm.Area.X, maxX = W - pm.Area.Right, minY = -pm.Area.Y, maxY = H - pm.Area.Bottom;
        return new Vector(maxX < minX ? minX : Math.Clamp(off.X, minX, maxX), maxY < minY ? minY : Math.Clamp(off.Y, minY, maxY));
    }

    Rect Clip(Rect r) => Rect.Intersect(r, new Rect(0, 0, Surface.ActualWidth, Surface.ActualHeight));

    static Point[] ShapePoints(DrawTool tool, Point a, Point b)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
        {
            if (tool is DrawTool.Line or DrawTool.Arrow)
            {
                double ang = Math.Round(Math.Atan2(b.Y - a.Y, b.X - a.X) / (Math.PI / 4)) * (Math.PI / 4), len = (b - a).Length;
                b = new Point(a.X + Math.Cos(ang) * len, a.Y + Math.Sin(ang) * len);
            }
            else
            {
                double d = Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
                b = new Point(a.X + Math.Sign(b.X - a.X + 1e-9) * d, a.Y + Math.Sign(b.Y - a.Y + 1e-9) * d);
            }
        }
        return new[] { a, b };
    }

    void ShowPreview(Rect r)
    {
        if (preview == null)
        {
            if (r.Width * Z < 3 && r.Height * Z < 3) return;
            preview = new Rectangle
            {
                Stroke = Brushes.White, StrokeDashArray = new DoubleCollection { 4, 3 },
                Fill = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)),
            };
            overlay.Children.Add(preview);
        }
        preview.StrokeThickness = 1.5 / Z;
        Canvas.SetLeft(preview, r.X);
        Canvas.SetTop(preview, r.Y);
        preview.Width = r.Width;
        preview.Height = r.Height;
    }

    void HidePreview()
    {
        if (preview == null) return;
        overlay.Children.Remove(preview);
        preview = null;
    }

    void EraseAt(Point p)
    {
        if (HitTest(p) is Mark m) RemoveMark(m);
    }

    void MakePixel(Rect r)
    {
        if (Pixelate == null || r.IsEmpty || r.Width * Z < 3 || r.Height * Z < 3) return;
        var pm = new PixelMark(r, NewLook(DrawTool.Pixelate), Pixelate);
        if (!pm.HasImage) return;
        layer.Children.Add(pm.Visual);
        Record(pm);
    }

    void MakeCut(Rect r, List<Point>? outline)
    {
        if (Crop == null) return;
        Geometry? shape = null;
        if (outline != null)
        {
            // A line or scribble that encloses (almost) nothing would make an empty copy.
            double area = 0;
            for (int i = 0; i < outline.Count; i++)
            {
                Point a = outline[i], b = outline[(i + 1) % outline.Count];
                area += a.X * b.Y - b.X * a.Y;
            }
            if (outline.Count < 3 || Math.Abs(area) / 2 * Z * Z < 150)
            {
                Message?.Invoke("Draw a loop round the part you want to copy", 1.8);
                return;
            }
            double x0 = outline.Min(q => q.X), y0 = outline.Min(q => q.Y), x1 = outline.Max(q => q.X), y1 = outline.Max(q => q.Y);
            r = Clip(new Rect(x0, y0, x1 - x0, y1 - y0));
            if (r.IsEmpty) return;
            var at = (Vector)r.TopLeft;
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(outline[0] - at, true, true);
                c.PolyLineTo(outline.Skip(1).Select(q => q - at).ToList(), true, true);
            }
            g.Freeze();
            shape = g;
        }
        if (r.IsEmpty || r.Width * Z < 4 || r.Height * Z < 4) return;
        var src = Crop(r);
        if (src == null) return;
        var cm = new CutMark(r, src, shape, NewLook(DrawTool.Cutout));
        layer.Children.Add(cm.Visual);
        Record(cm);
        Select(cm);
        Message?.Invoke("Copied: drag the copy where you want it", 1.8);
    }

    // ------------------------------------------------------------------ text

    void StartText(Point p)
    {
        var look = NewLook(DrawTool.Text);
        var t = new TextMark(look, new Point(p.X, p.Y - look.FontSize * 0.7));
        if (look.Bullets) t.Text = "• ";
        else if (look.Numbers) t.Text = "1. ";
        t.Box.PreviewKeyDown += (_, e) => OnTextKey(t, e);
        t.Inner.SizeChanged += (_, _) => { if (Current == t) UpdateSelBox(); };
        layer.Children.Add(t.Visual);
        editIsNew = true;
        editBefore = null;
        Edit(t);
    }

    void EditExisting(TextMark t)
    {
        editIsNew = false;
        editBefore = t.Save();
        Edit(t);
    }

    void Edit(TextMark t)
    {
        selected = null;
        editing = t;
        t.SetEditing(true);
        UpdateSelBox();
        RefreshUi();
        t.Box.Dispatcher.BeginInvoke(() =>
        {
            if (editing != t) return;
            t.Box.Focus();
            Keyboard.Focus(t.Box);
            t.Box.CaretIndex = t.Box.Text.Length;
        }, DispatcherPriority.Input);
    }

    void OnTextKey(TextMark t, KeyEventArgs e)
    {
        if (editing != t) return;
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true; EndEdit(); return;
            case Key.Enter when ctrl:
                e.Handled = true; EndEdit(); return;
            case Key.Enter when t.Look.Bullets || t.Look.Numbers:
                e.Handled = true;
                var box = t.Box;
                box.SelectedText = Environment.NewLine + (t.Look.Bullets ? "• " : "0. ");
                box.Select(box.SelectionStart + box.SelectionLength, 0);
                if (t.Look.Numbers) Renumber(box);      // the new line gets its number, and the lines after it move up one
                return;
            case Key.B when ctrl: e.Handled = true; ToggleText(TextFlag.Bold); return;
            case Key.I when ctrl: e.Handled = true; ToggleText(TextFlag.Italic); return;
            case Key.U when ctrl: e.Handled = true; ToggleText(TextFlag.Underline); return;
        }
    }

    /// <summary>Finishes the text being typed: keeps it as a drawing (one undo step), or drops it when it was emptied.</summary>
    void EndEdit()
    {
        var t = editing;
        if (t == null) return;
        if (t.Box.IsKeyboardFocusWithin) Surface.Focus();
        editing = null;
        t.SetEditing(false);
        string text = Tidy(t.Text, t.Look);
        if (t.Look.Numbers) text = Listed(text, false, true, false, true);    // numbers in order after lines were removed
        if (text.Replace("\r\n", "\n").Split('\n').All(l => string.IsNullOrWhiteSpace(l[ListPrefix(l, t.Look.Bullets, t.Look.Numbers)..])))
        {
            if (editIsNew) layer.Children.Remove(t.Visual);
            else
            {
                if (editBefore != null) t.Load(editBefore);
                RemoveMark(t);
            }
        }
        else
        {
            if (t.Text != text) t.Text = text;
            if (editIsNew) Record(t);
            else if (editBefore is object before)
            {
                var after = t.Save();
                if (!Equals(before, after)) Push(new Op(() => t.Load(before), () => t.Load(after)));
            }
        }
        editBefore = null;
        UpdateSelBox();
        RefreshUi();
    }

    /// <summary>Drops trailing spaces and empty last lines (also ones with only a bullet or number).</summary>
    static string Tidy(string s, Look look)
    {
        var lines = s.Replace("\r\n", "\n").Split('\n').Select(l => l.TrimEnd()).ToList();
        while (lines.Count > 0 && lines[^1].Length == ListPrefix(lines[^1], look.Bullets, look.Numbers)) lines.RemoveAt(lines.Count - 1);
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>Finishes any text being typed and drops the selection (hosts call it before copying or saving).</summary>
    public void CommitText()
    {
        ClosePopup();
        EndEdit();
        if (selected != null) Select(null);
    }

    // ------------------------------------------------------------------ undo

    /// <summary>Changes a drawing (one undo step, except while its text is typed: that is one step at the end).</summary>
    void Change(Mark m, Action<Mark> f)
    {
        var before = m.Save();
        f(m);
        m.Apply();
        if (m != editing)
        {
            var after = m.Save();
            if (!Equals(before, after)) Push(new Op(() => m.Load(before), () => m.Load(after)));
        }
        UpdateSelBox();
    }

    void Record(Mark m)
    {
        int i = layer.Children.IndexOf(m.Visual);
        if (i < 0) return;
        Push(new Op(() => Detach(m), () => Attach(m, i)));
    }

    void Attach(Mark m, int i)
    {
        if (!layer.Children.Contains(m.Visual)) layer.Children.Insert(Math.Clamp(i, 0, layer.Children.Count), m.Visual);
    }

    void Detach(Mark m)
    {
        if (selected == m) selected = null;
        layer.Children.Remove(m.Visual);
    }

    void RemoveMark(Mark m)
    {
        int i = layer.Children.IndexOf(m.Visual);
        if (i < 0) return;
        Detach(m);
        Push(new Op(() => Attach(m, i), () => Detach(m)));
        UpdateSelBox();
    }

    void Push(Op op)
    {
        undo.Push(op);
        redo.Clear();
    }

    public void Undo()
    {
        ClosePopup();
        EndEdit();
        if (undo.Count == 0) return;
        var op = undo.Pop();
        op.Undo();
        redo.Push(op);
        UpdateSelBox();
        RefreshUi();
    }

    public void Redo()
    {
        ClosePopup();
        EndEdit();
        if (redo.Count == 0) return;
        var op = redo.Pop();
        op.Redo();
        undo.Push(op);
        UpdateSelBox();
        RefreshUi();
    }

    public void ClearAll()
    {
        ClosePopup();
        EndEdit();
        selected = null;
        if (!HasDrawings) { RefreshUi(); return; }
        var all = layer.Children.OfType<FrameworkElement>().Select(v => v.Tag).OfType<Mark>().ToList();
        layer.Children.Clear();
        Push(new Op(() => { for (int i = 0; i < all.Count; i++) Attach(all[i], i); }, () => { foreach (var m in all) Detach(m); }));
        UpdateSelBox();
        RefreshUi();
        Message?.Invoke("Drawings cleared (Ctrl+Z brings them back)", 1.4);
    }
}
