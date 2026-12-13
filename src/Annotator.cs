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

    public static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

    public static Border Bar(UIElement child, HorizontalAlignment h = HorizontalAlignment.Center, VerticalAlignment v = VerticalAlignment.Top) => new()
    {
        Child = child, Background = BarBrush, BorderBrush = EdgeBrush, BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(12), Padding = new Thickness(6, 4, 6, 4),
        HorizontalAlignment = h, VerticalAlignment = v, Cursor = Cursors.Arrow,
    };

    public static Border Separator() =>
        new() { Width = 1, Height = 22, Margin = new Thickness(6, 0, 6, 0), Background = EdgeBrush, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>The line between groups in a tool strip down the side.</summary>
    public static Border LineAcross() =>
        new() { Width = 24, Height = 1, Margin = new Thickness(4, 5, 4, 5), Background = EdgeBrush, HorizontalAlignment = HorizontalAlignment.Center };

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
        if (rightClick != null)
        {
            // On the release, as the other right-click menus: a list opened on the press would close again on it.
            b.PreviewMouseRightButtonDown += (_, e) => e.Handled = true;
            b.PreviewMouseRightButtonUp += (_, e) => { e.Handled = true; rightClick(); };
        }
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

    /// <summary>A color sample; null shows a crossed-out square ("none").</summary>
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
    readonly RotateTransform turn = new();

    protected Mark(Look look) => Look = look;
    public abstract DrawTool Kind { get; }
    public Vector Offset => new(shift.X, shift.Y);
    public void SetOffset(Vector v) { shift.X = v.X; shift.Y = v.Y; }

    // ---- rotation (emoji, symbols, stamps and text). The visual turns about its own top-left corner, so a text that
    // grows while it is typed doesn't wander; rotating by hand moves it as well, so that its middle stays put.

    public virtual bool CanRotate => false;
    /// <summary>Degrees clockwise.</summary>
    public double Angle => turn.Angle;
    public void SetAngle(double degrees) => turn.Angle = degrees;
    /// <summary>The point it turns about (the visual's top-left corner), moves included.</summary>
    public Point Pivot => new Point(Canvas.GetLeft(Visual), Canvas.GetTop(Visual)) + Offset;
    /// <summary>A point of its unrotated box (<see cref="Frame"/>) where it is on the surface, and back.</summary>
    public Point ToWorld(Point p) => Angle == 0 ? p : Pivot + Rotate(p - Pivot, Angle);
    public Point ToLocal(Point p) => Angle == 0 ? p : Pivot + Rotate(p - Pivot, -Angle);

    public static Vector Rotate(Vector v, double degrees)
    {
        double r = degrees * Math.PI / 180, c = Math.Cos(r), s = Math.Sin(r);
        return new Vector(v.X * c - v.Y * s, v.X * s + v.Y * c);
    }

    /// <summary>The upright box around a box of it once rotated.</summary>
    protected Rect Turned(Rect r)
    {
        if (Angle == 0 || r.IsEmpty) return r;
        var a = ToWorld(r.TopLeft);
        var box = new Rect(a, a);
        box.Union(ToWorld(r.TopRight));
        box.Union(ToWorld(r.BottomRight));
        box.Union(ToWorld(r.BottomLeft));
        return box;
    }

    protected void Place(FrameworkElement v, double x, double y)
    {
        Visual = v;
        v.RenderTransform = new TransformGroup { Children = { turn, shift } };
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

    // ---- grab points (moves included in every position)

    /// <summary>The box its grab points sit on; null when it isn't resized that way.</summary>
    public virtual Rect? Frame => null;
    public virtual void SetFrame(Rect r) { }
    /// <summary>Lines and arrows: their two ends, each with a grab point.</summary>
    public virtual Point[]? Ends => null;
    public virtual void SetEnd(int i, Point p) { }
    /// <summary>A speech bubble's tail tip.</summary>
    public virtual Point? Tail => null;
    public virtual void SetTail(Point p) { }
    /// <summary>Its size and shape, for undoing a resize.</summary>
    public virtual object? SaveShape() => null;
    public virtual void LoadShape(object s) { }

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

    bool Boxed => kind is DrawTool.Rectangle or DrawTool.Ellipse;
    bool Straight => kind is DrawTool.Line or DrawTool.Arrow;

    Rect PointsBounds()
    {
        double x0 = Points.Min(q => q.X), y0 = Points.Min(q => q.Y), x1 = Points.Max(q => q.X), y1 = Points.Max(q => q.Y);
        return new Rect(x0, y0, x1 - x0, y1 - y0);
    }

    public override Rect? Frame
    {
        get
        {
            if (Points.Count == 0 || Straight) return null;
            var r = Boxed ? new Rect(Points[0], Points[^1]) : PointsBounds();
            r.Offset(Offset);
            return r;
        }
    }

    /// <summary>Rectangles and ellipses take the new box; pen and highlighter strokes are stretched to it.</summary>
    public override void SetFrame(Rect r)
    {
        if (Points.Count == 0) return;
        r.Offset(-Offset.X, -Offset.Y);
        if (Boxed)
        {
            Points.Clear();
            Points.Add(r.TopLeft);
            Points.Add(r.BottomRight);
        }
        else
        {
            var b = PointsBounds();
            for (int i = 0; i < Points.Count; i++)
            {
                var q = Points[i];
                double x = b.Width > 1e-6 ? r.X + (q.X - b.X) * r.Width / b.Width : q.X + (r.X - b.X);
                double y = b.Height > 1e-6 ? r.Y + (q.Y - b.Y) * r.Height / b.Height : q.Y + (r.Y - b.Y);
                Points[i] = new Point(x, y);
            }
        }
        Rebuild();
    }

    public override Point[]? Ends => Straight && Points.Count >= 2 ? new[] { Points[0] + Offset, Points[^1] + Offset } : null;

    public override void SetEnd(int i, Point p)
    {
        if (Points.Count < 2) return;
        Points[i == 0 ? 0 : Points.Count - 1] = p - Offset;
        Rebuild();
    }

    public override object? SaveShape() => Points.ToArray();

    public override void LoadShape(object s)
    {
        if (s is not Point[] pts) return;
        Points.Clear();
        Points.AddRange(pts);
        Rebuild();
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

/// <summary>
/// A text box, or a speech bubble with text in it: typed in place, then shown as a label that can be moved, resized
/// (it then keeps that width and wraps the text) and typed in again.
/// </summary>
internal sealed class TextMark : Mark
{
    /// <summary>A text box with nothing around the text (so the app's theme can't add borders or padding).</summary>
    public static readonly Style PlainStyle = new(typeof(TextBox));
    public static readonly ControlTemplate PlainTemplate = MakeTemplate();

    public readonly Border Outer, Inner;
    public readonly TextBox Box;
    public readonly double Grab;          // the ring around the text that moves it while typing
    public readonly bool IsBubble;
    readonly Grid holder = new();
    readonly Path outline = new() { IsHitTestVisible = false, StrokeLineJoin = PenLineJoin.Round };   // a bubble's body and tail
    Point origin;                         // the whole visual's top-left
    double boxW, boxH;                    // the size the box was given (0: as big as the text)
    Point tailAt;                         // a bubble's tail tip

    /// <summary>A text that sizes itself to what is typed, starting at <paramref name="textAt"/>.</summary>
    public TextMark(Look look, Point textAt) : this(look, new Rect(textAt.X - PadX(look, false), textAt.Y - PadTop(look, false), 0, 0), false) { }

    /// <summary>A text box (or bubble) of a given size; a zero width or height means as big as the text.</summary>
    public TextMark(Look look, Rect box, bool bubble) : base(look)
    {
        IsBubble = bubble;
        Grab = GrabFor(look);
        origin = new Point(box.X - Grab, box.Y - Grab);
        boxW = box.Width;
        boxH = box.Height;
        tailAt = new Point(box.X + box.Width * 0.22, box.Bottom + Math.Max(box.Height * 0.7, 26 * look.Unit));
        Box = new TextBox
        {
            Style = PlainStyle, Template = PlainTemplate, AcceptsReturn = true, AcceptsTab = false, TextWrapping = TextWrapping.NoWrap,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0), MinHeight = 0,
            FocusVisualStyle = null, Cursor = Cursors.IBeam,
        };
        Inner = new Border { Child = Box, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        // The outline sits on a canvas of no size, so the tail never makes the box bigger.
        if (bubble) holder.Children.Add(new Canvas { Children = { outline }, IsHitTestVisible = false });
        holder.Children.Add(Inner);
        Outer = new Border { Child = holder, Padding = new Thickness(Grab), Background = Brushes.Transparent, Cursor = Cursors.SizeAll };
        Inner.SizeChanged += (_, _) => Shape();
        Place(Outer, origin.X, origin.Y);
        SetEditing(false);
        Apply();
    }

    public override DrawTool Kind => IsBubble ? DrawTool.Bubble : DrawTool.Text;
    public override bool CanRotate => !IsBubble;     // a bubble's tail aims at a point, so it stays level
    public static double GrabFor(Look l) => 7 * l.Unit;
    static double PadX(Look l, bool bubble) => bubble ? l.FontSize * 0.6 + l.Width : l.FontSize * 0.28;
    static double PadTop(Look l, bool bubble) => bubble ? l.FontSize * 0.4 + l.Width / 2 : l.FontSize * 0.06;
    static double PadBottom(Look l, bool bubble) => bubble ? l.FontSize * 0.45 + l.Width / 2 : l.FontSize * 0.1;
    /// <summary>The box was given a width (the text wraps in it).</summary>
    public bool FixedWidth => boxW > 0;

    public string Text { get => Box.Text; set => Box.Text = value; }

    public void SetEditing(bool on)
    {
        Box.IsReadOnly = !on;
        Box.Focusable = on;
        Box.IsHitTestVisible = on;
        Outer.IsHitTestVisible = on;
        Box.MinWidth = on && boxW <= 0 ? Math.Max(Look.FontSize * 0.6, 4 * Look.Unit) : 0;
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
        Box.Effect = L.Shadow && !IsBubble
            ? new DropShadowEffect
            {
                Color = Luma(L.Color) > 150 ? Colors.Black : Colors.White, ShadowDepth = 1.6 * L.Unit, Direction = 315,
                BlurRadius = 4 * L.Unit, Opacity = 0.85,
            }
            : null;
        // A bubble's shadow falls behind the whole bubble.
        holder.Effect = L.Shadow && IsBubble
            ? new DropShadowEffect { Color = Colors.Black, ShadowDepth = 3 * L.Unit, Direction = 300, BlurRadius = 10 * L.Unit, Opacity = 0.4 }
            : null;
        if (IsBubble)
        {
            Inner.Background = null;
            outline.Fill = L.Back is Color f ? new SolidColorBrush(f) : null;
            outline.Stroke = new SolidColorBrush(L.Color);
            outline.StrokeThickness = L.Width;
        }
        else
        {
            Inner.Background = L.Back is Color b ? new SolidColorBrush(b) : null;
            Inner.CornerRadius = new CornerRadius(L.FontSize * 0.18);
        }
        Inner.Padding = new Thickness(PadX(L, IsBubble), PadTop(L, IsBubble), PadX(L, IsBubble), PadBottom(L, IsBubble));
        Inner.Width = boxW > 0 ? boxW : double.NaN;
        Inner.MinHeight = boxH > 0 ? boxH : 0;
        Box.TextWrapping = boxW > 0 ? TextWrapping.Wrap : TextWrapping.NoWrap;
        if (!Box.IsReadOnly) Box.MinWidth = boxW > 0 ? 0 : Math.Max(L.FontSize * 0.6, 4 * L.Unit);
        Canvas.SetLeft(Outer, origin.X);
        Canvas.SetTop(Outer, origin.Y);
        Shape();
    }

    /// <summary>The text box itself (moves included), without the ring that moves it or a bubble's tail.</summary>
    public Rect InnerRect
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

    public override Rect Bounds
    {
        get
        {
            var r = InnerRect;
            if (IsBubble) r.Union(tailAt + Offset);
            return Turned(r);
        }
    }

    public override Rect? Frame => InnerRect;

    /// <summary>The box (a bubble also by its tail).</summary>
    public override bool Hit(Point p, double tol)
    {
        var r = InnerRect;
        r.Inflate(tol, tol);
        if (r.Contains(ToLocal(p))) return true;
        return IsBubble && outline.Data is Geometry g && g.FillContains(p - Offset - new Vector(origin.X + Grab, origin.Y + Grab), tol, ToleranceType.Absolute);
    }

    public override void SetFrame(Rect r)
    {
        origin = new Point(r.X - Offset.X - Grab, r.Y - Offset.Y - Grab);
        boxW = r.Width;
        boxH = r.Height;
        Apply();
    }

    public override Point? Tail => IsBubble ? tailAt + Offset : null;

    public override void SetTail(Point p)
    {
        tailAt = p - Offset;
        Shape();
    }

    public override object? SaveShape() => (origin, boxW, boxH, tailAt);

    public override void LoadShape(object s)
    {
        if (s is not ValueTuple<Point, double, double, Point> t) return;
        (origin, boxW, boxH, tailAt) = t;
        Apply();
    }

    /// <summary>A bubble's outline: a rounded box joined to a tail that points at <see cref="tailAt"/>.</summary>
    void Shape()
    {
        if (!IsBubble) return;
        double w = Inner.ActualWidth, h = Inner.ActualHeight;
        if (w <= 0 || h <= 0)
        {
            var r0 = InnerRect;
            w = r0.Width;
            h = r0.Height;
        }
        if (w <= 0 || h <= 0) return;
        double radius = Math.Min(Math.Min(w, h) * 0.3, Math.Max(Look.FontSize, 8 * Look.Unit));
        Geometry body = new RectangleGeometry(new Rect(0, 0, w, h), radius, radius);
        var center = new Point(w / 2, h / 2);
        var tip = tailAt - new Vector(origin.X + Grab, origin.Y + Grab);
        var d = tip - center;
        if (d.Length > 1e-6 && !new Rect(0, 0, w, h).Contains(tip))
        {
            var n = new Vector(-d.Y, d.X);
            n.Normalize();
            double half = Math.Min(w, h) * 0.17;
            var tail = new StreamGeometry();
            using (var c = tail.Open())
            {
                c.BeginFigure(center + n * half, true, true);
                c.LineTo(tip, true, true);
                c.LineTo(center - n * half, true, true);
            }
            body = new CombinedGeometry(GeometryCombineMode.Union, body, tail);
        }
        body.Freeze();
        outline.Data = body;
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

/// <summary>A numbered circle; each one placed gets the next number.</summary>
internal sealed class CounterMark : Mark
{
    public readonly int Number;
    readonly Point center;
    readonly Grid face = new() { IsHitTestVisible = false };
    readonly Ellipse disc = new();
    readonly TextBlock label = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        FontWeight = FontWeights.Bold, FontFamily = new FontFamily("Segoe UI"),
    };

    public CounterMark(Point center, int number, Look look) : base(look)
    {
        this.center = center;
        Number = number;
        label.Text = number.ToString();
        face.Children.Add(disc);
        face.Children.Add(label);
        Place(face, center.X, center.Y);
        Apply();
    }

    public override DrawTool Kind => DrawTool.Counter;
    /// <summary>The circle's size follows the thickness setting.</summary>
    double D => 16 * Look.Unit + Look.Width * 2.2;

    public override Rect Bounds
    {
        get { double d = D; return new Rect(center.X - d / 2 + Offset.X, center.Y - d / 2 + Offset.Y, d, d); }
    }

    public override bool Hit(Point p, double tol) => (p - (center + Offset)).Length <= D / 2 + tol;

    public override void Apply()
    {
        double d = D;
        face.Width = face.Height = d;
        Canvas.SetLeft(face, center.X - d / 2);
        Canvas.SetTop(face, center.Y - d / 2);
        bool light = Luma(Look.Color) > 150;
        disc.Fill = new SolidColorBrush(Look.Color);
        disc.Stroke = light ? new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)) : Brushes.White;
        disc.StrokeThickness = Math.Max(Look.Unit, d * 0.06);
        label.Foreground = light ? Brushes.Black : Brushes.White;
        label.FontSize = d * (Number >= 100 ? 0.38 : Number >= 10 ? 0.47 : 0.58);
        label.Margin = new Thickness(0, 0, 0, d * 0.04);
        face.Effect = new DropShadowEffect { Color = Colors.Black, ShadowDepth = 1.5 * Look.Unit, Direction = 300, BlurRadius = 5 * Look.Unit, Opacity = 0.45 };
    }
}

/// <summary>A pixelated area. Moved or resized, it pixelates the picture where it lands.</summary>
internal sealed class PixelMark : Mark
{
    public Rect Area { get; private set; }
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

    public override Rect? Frame => Bounds;

    public override void SetFrame(Rect r)
    {
        r.Offset(-Offset.X, -Offset.Y);
        SetArea(r);
    }

    void SetArea(Rect r)
    {
        Area = r;
        img.Width = r.Width;
        img.Height = r.Height;
        Canvas.SetLeft(img, r.X);
        Canvas.SetTop(img, r.Y);
        Apply();
    }

    public override object? SaveShape() => Area;
    public override void LoadShape(object s) { if (s is Rect r) SetArea(r); }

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

/// <summary>An emoji stamped on the picture, in color and sharp at any size.</summary>
internal sealed class EmojiMark : Mark
{
    public Rect Area { get; private set; }
    public string Emoji { get; private set; }
    readonly Image img = new() { Stretch = Stretch.Uniform, IsHitTestVisible = false };

    public EmojiMark(Rect area, string emoji, Look look) : base(look)
    {
        Emoji = emoji;
        img.Source = EmojiArt.Image(emoji);
        Place(img, area.X, area.Y);
        SetArea(area);
    }

    public override DrawTool Kind => DrawTool.Emoji;
    public override bool CanRotate => true;

    /// <summary>Another emoji or stamp in its place. A stamp is wider than an emoji, so the box keeps its height and middle
    /// and takes the new one's shape.</summary>
    public void SetEmoji(string emoji)
    {
        double was = EmojiArt.Aspect(Emoji), now = EmojiArt.Aspect(emoji);
        Emoji = emoji;
        img.Source = EmojiArt.Image(emoji);
        if (Math.Abs(was - now) > 0.01 && Area.Height > 0)
        {
            double w = Area.Height * now;
            SetArea(new Rect(Area.X + (Area.Width - w) / 2, Area.Y, w, Area.Height));
        }
    }

    void SetArea(Rect r)
    {
        Area = r;
        img.Width = r.Width;
        img.Height = r.Height;
        Canvas.SetLeft(img, r.X);
        Canvas.SetTop(img, r.Y);
    }

    Rect Box { get { var r = Area; r.Offset(Offset); return r; } }
    public override Rect Bounds => Turned(Box);
    public override Rect? Frame => Box;

    public override bool Hit(Point p, double tol)
    {
        var b = Box;
        b.Inflate(tol, tol);
        return b.Contains(ToLocal(p));
    }

    public override void SetFrame(Rect r)
    {
        r.Offset(-Offset.X, -Offset.Y);
        SetArea(r);
    }

    public override object? SaveShape() => Area;
    public override void LoadShape(object s) { if (s is Rect r) SetArea(r); }
    public override object Save() => (Look.Copy(), Emoji, Area);

    public override void Load(object state)
    {
        if (state is ValueTuple<Look, string, Rect> s)
        {
            Look = s.Item1.Copy();
            Emoji = s.Item2;
            img.Source = EmojiArt.Image(Emoji);
            SetArea(s.Item3);
        }
        Apply();
    }

    public override void Apply() { }
}

/// <summary>A copied part of the picture (a rectangle or a freehand outline), with an optional border and shadow.</summary>
internal sealed class CutMark : Mark
{
    public Rect Area { get; private set; }
    readonly Canvas box = new() { IsHitTestVisible = false };
    readonly Image img;
    readonly Path edge = new() { StrokeLineJoin = PenLineJoin.Round };
    readonly Geometry? original;  // freehand outline, relative to the area as copied; null = the whole rectangle
    readonly Size copied;
    Geometry? shape;              // the outline at the current size

    public CutMark(Rect area, BitmapSource src, Geometry? shape, Look look) : base(look)
    {
        original = shape;
        copied = area.Size;
        img = new Image { Source = src, Stretch = Stretch.Fill };
        box.Children.Add(img);
        box.Children.Add(edge);
        Place(box, area.X, area.Y);
        SetArea(area);
        Apply();
    }

    public override DrawTool Kind => DrawTool.Cutout;

    /// <summary>
    /// A whole capture laid out on the editor's canvas (Add capture), not a copied part: it stays under the drawings,
    /// keeps its shape when resized (unless Shift is held), and the canvas grows to keep it on.
    /// </summary>
    public bool IsCapture { get; init; }

    /// <summary>Resizing stretches the copy (a zoomed-in callout, say).</summary>
    public override Rect? Frame { get { var r = Area; r.Offset(Offset); return r; } }

    public override void SetFrame(Rect r)
    {
        r.Offset(-Offset.X, -Offset.Y);
        SetArea(r);
    }

    void SetArea(Rect r)
    {
        Area = r;
        box.Width = img.Width = r.Width;
        box.Height = img.Height = r.Height;
        Canvas.SetLeft(box, r.X);
        Canvas.SetTop(box, r.Y);
        if (original != null)
        {
            var g = original.Clone();
            g.Transform = new ScaleTransform(r.Width / copied.Width, r.Height / copied.Height);
            g.Freeze();
            shape = g;
        }
        img.Clip = shape;
        edge.Data = shape ?? new RectangleGeometry(new Rect(0, 0, r.Width, r.Height));
    }

    public override object? SaveShape() => Area;
    public override void LoadShape(object s) { if (s is Rect r) SetArea(r); }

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
/// move, pen, highlighter, line, arrow, rectangle, ellipse, text, pixelate, copy a part (copy &amp; cut in the editor), and eraser, with colors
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
    static readonly double[] TextSizes = { 8, 9, 10, 11, 12, 14, 16, 18, 20, 24, 28, 32, 36, 48, 60, 72 };   // points
    const double PxPerPt = 96.0 / 72;
    static readonly double[] Opacities = { 0.2, 0.35, 0.5, 0.65, 0.8 };
    static readonly double[] FillAlphas = { 1, 0.75, 0.5, 0.25 };
    static readonly string[] LevelNames = { "Light", "Medium", "Heavy", "Very heavy" };
    static readonly int[] Blocks = { 5, 10, 16, 28 };
    static readonly string[] Popular =
    {
        "Arial", "Calibri", "Cambria", "Comic Sans MS", "Consolas", "Courier New", "Georgia", "Impact",
        "Segoe Print", "Segoe Script", "Segoe UI", "Tahoma", "Times New Roman", "Trebuchet MS", "Verdana",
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
    /// <summary>Crops the host's picture to a rectangle (drawing units). The crop tool only shows when set.</summary>
    public Action<Rect>? CropPicture { get; set; }
    /// <summary>
    /// The picture with the drawings on it under an area (drawing units), see-through outside the outline (which is
    /// relative to the area's top-left; null = the whole rectangle). Copy &amp; Cut only shows when set.
    /// </summary>
    public Func<Rect, Geometry?, BitmapSource?>? Snapshot { get; set; }
    /// <summary>Makes the picture white under an area (and outline); returns how to undo and redo it, null when it couldn't.</summary>
    public Func<Rect, Geometry?, (Action Undo, Action Redo)?>? ClearPicture { get; set; }
    /// <summary>Where a picture pasted from another app goes: the middle of what shows (the middle of the picture when not set).</summary>
    public Func<Point>? ViewCenter { get; set; }
    /// <summary>The picture under the drawings, so an outline being dragged can take a color that shows on it (red when not set).</summary>
    public Func<BitmapSource?>? Backdrop { get; set; }
    public Action<string, double>? Message { get; set; }
    /// <summary>Called when the user starts drawing (still zoom uses it to stop panning).</summary>
    public Action? DrawingStarted { get; set; }
    /// <summary>A floating capture was moved or resized (the editor grows the canvas to keep it on).</summary>
    public Action? CaptureMoved { get; set; }
    /// <summary>Makes the canvas just big enough for the captures and drawings; a selected capture offers it when set.</summary>
    public Action? FitCanvas { get; set; }
    /// <summary>Something was drawn, changed, undone or redone.</summary>
    public event Action? Changed;

    public DrawTool Tool { get; private set; }
    public Color Color { get; private set; }
    public double Size { get; private set; }
    /// <summary>Text is being typed: in a text box on the picture, or in a box of the tool options (keys go to it then).</summary>
    public bool IsTyping => editing != null || Keyboard.FocusedElement is TextBox;
    public bool HasDrawings => layer.Children.Count > 0;
    /// <summary>A drop-down list is open (still zoom must not close when it takes the focus).</summary>
    public bool MenuOpen => popup is { IsOpen: true };

    readonly DrawOptions O;
    readonly Dictionary<DrawTool, Border> toolButtons = new();
    readonly List<(Border b, Color c)> swatches = new();
    StackPanel? swatchPanel;
    WrapPanel? options;
    Rectangle? sizeLine;
    Popup? popup;
    PlacementMode listSide = PlacementMode.Bottom;     // where the emoji list opens: below a toolbar, or beside a tool strip

    Mark? selected;
    TextMark? editing;
    object? editBefore;
    bool editIsNew;

    enum Drag { None, Move, Pen, Shape, Pixel, CutRect, CutFree, Erase, Grip, TextBox, Bubble, CropNew, CropMove, Band, MoveGroup, AreaRect, AreaEllipse, AreaFree }
    Drag drag;
    Point downAt;
    Mark? dragMark;
    Vector dragFrom;
    bool moved;
    TextMark? clickedText;
    // The outline of what is being dragged over (a box, an ellipse or a loop): dashes on a white line, so it shows on any
    // picture, red, or blue where the picture under it is reddish.
    readonly Path dragHalo = new() { Stroke = Brushes.White, StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    readonly Path dragInk = new() { StrokeDashArray = new DoubleCollection { 4, 3 }, StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    PolyLineSegment? lasso;               // the loop being drawn around a part
    static readonly Color OutlineRed = Color.FromRgb(0xE8, 0x11, 0x23), OutlineBlue = Color.FromRgb(0x1E, 0x6F, 0xFF);
    static readonly Brush RedInk = Kit.Frozen(new SolidColorBrush(OutlineRed)), BlueInk = Kit.Frozen(new SolidColorBrush(OutlineBlue)),
        RedTint = Kit.Frozen(new SolidColorBrush(Color.FromArgb(0x22, 0xE8, 0x11, 0x23))),
        BlueTint = Kit.Frozen(new SolidColorBrush(Color.FromArgb(0x22, 0x1E, 0x6F, 0xFF)));
    BitmapSource? thumbOf;                // a small copy of the backdrop, to see the colors under an outline
    byte[]? thumb;
    int thumbW, thumbH;
    double selZoom = -1;

    // Several drawings selected together (dragged around with Select and move, Shift+click, Ctrl+A): moved and deleted together.
    readonly List<Mark> group = new();
    readonly List<Rectangle> groupFrames = new();
    readonly List<(Mark m, Vector from)> groupFrom = new();

    // Copy & Cut: the part of the picture selected (its outline relative to its top-left; null = the whole rectangle),
    // the bar beside it, and the last part copied or cut, which Paste puts back as a piece that can be moved.
    Rect? area;
    Geometry? areaShape;
    bool areaCut;
    readonly Path areaOuter = new() { Stroke = Brushes.White, StrokeLineJoin = PenLineJoin.Round, Visibility = Visibility.Collapsed };
    readonly Path areaInner = new() { Stroke = RedInk, StrokeDashArray = new DoubleCollection { 4, 3 }, StrokeLineJoin = PenLineJoin.Round, Visibility = Visibility.Collapsed };
    readonly Canvas chrome = new();       // what can be clicked on the picture itself (the Copy & Cut bar)
    Border? areaBar;
    sealed class Piece
    {
        public BitmapSource Picture = null!;
        public Rect At;
        public Geometry? Shape;
        public bool WasCut;
        public uint Clipboard;            // the clipboard's sequence number after it was put there (0: it couldn't be)
        public int Pasted;
    }
    Piece? piece;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern uint GetClipboardSequenceNumber();

    // Grab points: the 8 around a box, the two ends of a line or arrow, a bubble's tail.
    // Emoji, symbols, stamps and text also have a round Turn grab point just beyond each corner, which rotates them.
    enum Grip { TopLeft, Top, TopRight, Right, BottomRight, Bottom, BottomLeft, Left, Start, End, Tail, Turn }
    readonly List<Shape> gripVisuals = new();
    Grip grip;
    Rect gripBox;                 // the drawing's unrotated box when the drag began
    Point gripPivot;              // and the point it turned about, and how far it was turned
    double gripAngle;
    object? gripBefore;
    Point turnCenter;             // rotating: the middle, which stays put
    double turnStart;             // the pointer's direction from the middle when the drag began
    (double Angle, Vector Offset) turnFrom;
    static readonly Brush TurnGripBrush = Kit.Frozen(new SolidColorBrush(Color.FromRgb(0x2F, 0x6F, 0xE0)));
    static readonly Lazy<Cursor> rotateCursor = new(MakeRotateCursor);

    // The crop tool: the part to keep, shown with the rest dimmed.
    Rect? cropArea;
    Rect cropFrom;
    readonly Path cropShade = new() { Fill = new SolidColorBrush(Color.FromArgb(0x90, 0, 0, 0)), Visibility = Visibility.Collapsed };
    readonly Rectangle cropFrame = new() { Stroke = Brushes.White, StrokeDashArray = new DoubleCollection { 4, 3 }, Visibility = Visibility.Collapsed };

    sealed record Op(Action Undo, Action Redo);
    readonly Stack<Op> undo = new(), redo = new();

    public Annotator(AppSettings s)
    {
        s.Draw ??= new DrawOptions();
        O = s.Draw;
        Tool = Keepable(s.PenTool);
        Color = ParseColor(s.PenColor);
        Size = Math.Clamp(s.PenSize, 1, 40);
        overlay.Children.Add(cropShade);
        overlay.Children.Add(cropFrame);
        overlay.Children.Add(selOuter);
        overlay.Children.Add(selInner);
        overlay.Children.Add(areaOuter);
        overlay.Children.Add(areaInner);
        overlay.Children.Add(dragHalo);
        overlay.Children.Add(dragInk);
        Surface.Children.Add(layer);
        Surface.Children.Add(overlay);
        Surface.Children.Add(chrome);
        Surface.PreviewMouseLeftButtonDown += OnDown;
        Surface.PreviewMouseMove += OnMove;
        Surface.PreviewMouseLeftButtonUp += OnUp;
        Surface.LostMouseCapture += (_, e) => { if (drag != Drag.None && e.OriginalSource == Surface) EndDrag(Mouse.GetPosition(Surface)); };
        SetTool(Tool, false);
    }

    /// <summary>Tools worth starting with next time (the others are one-off jobs).</summary>
    static DrawTool Keepable(DrawTool t) =>
        t is DrawTool.Eraser or DrawTool.Pixelate or DrawTool.Select or DrawTool.Cutout or DrawTool.Crop or DrawTool.Emoji or DrawTool.CopyCut ? DrawTool.Pen : t;

    public void SaveTo(AppSettings s)
    {
        s.PenTool = Keepable(Tool);
        s.PenColor = Color.ToString();
        s.PenSize = Size;
    }

    // ------------------------------------------------------------------ picture helpers for the hosts

    public static int BlockFor(int level) => Blocks[Math.Clamp(level, 0, Blocks.Length - 1)];

    /// <summary>A blocky copy of part of a picture, for the pixelate tool (shown stretched with nearest-neighbor).</summary>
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

    public static bool Fit(BitmapSource src, ref Int32Rect r)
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

    /// <summary>Adds the tool, color, thickness and undo buttons to a toolbar row (a wrap panel, so nothing is ever cut off).</summary>
    public void AddTools(Panel row)
    {
        var tools = new StackPanel { Orientation = Orientation.Horizontal };
        AddToolButtons(tools);
        row.Children.Add(tools);
        row.Children.Add(Kit.Separator());
        row.Children.Add(ColorButtons());
        row.Children.Add(Kit.Separator());
        var edit = new StackPanel { Orientation = Orientation.Horizontal };
        edit.Children.Add(SizeButton());
        edit.Children.Add(Kit.Separator());
        edit.Children.Add(Kit.IconButton(Icons.Undo, "Undo (Ctrl+Z)", Undo));
        edit.Children.Add(Kit.IconButton(Icons.Redo, "Redo (Ctrl+Y)", Redo));
        edit.Children.Add(Kit.IconButton(Icons.Trash, "Erase all drawings (Delete, when nothing is selected)", ClearAll));
        row.Children.Add(edit);
        RefreshUi();
    }

    /// <summary>
    /// The drawing tools as buttons. <paramref name="vertical"/>: a tool strip down the side of an editor, with a line
    /// between the groups (select; pens; lines and shapes; text; picture tools; eraser).
    /// </summary>
    public void AddToolButtons(Panel into, bool vertical = false)
    {
        listSide = vertical ? PlacementMode.Right : PlacementMode.Bottom;
        void Add(DrawTool t, string icon, string tip, Action<Border>? click = null)
        {
            Border b = null!;
            b = Kit.IconButton(icon, tip, () => { if (click != null) click(b); else SetTool(t, false); });
            if (vertical) b.Margin = new Thickness(0, 1, 0, 1);
            toolButtons[t] = b;
            into.Children.Add(b);
        }
        void Group() { if (vertical) into.Children.Add(Kit.LineAcross()); }
        Add(DrawTool.Select, Icons.Select, "Select and move: drag any drawing to move it, or drag around several (Shift+click adds one) to move them together; double-click text to change it (V)");
        Group();
        Add(DrawTool.Pen, Icons.Pen, "Pen (P)");
        Add(DrawTool.Highlighter, Icons.Highlighter, "Highlighter (H)");
        Group();
        Add(DrawTool.Line, Icons.Line, "Line (L)");
        Add(DrawTool.Arrow, Icons.Arrow, "Arrow (A)");
        Add(DrawTool.Rectangle, Icons.Rectangle, "Rectangle (R)");
        Add(DrawTool.Ellipse, Icons.Ellipse, "Ellipse (O)");
        Group();
        Add(DrawTool.Text, Icons.Text, "Text: click where it goes (or drag a box for it), or click a text to change it; drag a text to move it (T)");
        Add(DrawTool.Bubble, Icons.Bubble, "Speech bubble: drag a box for it, then type; drag the yellow point to aim the tail (B)");
        Add(DrawTool.Counter, Icons.Counter, "Counter: click to place 1, then 2, 3… (N)");
        Add(DrawTool.Emoji, Icons.Emoji, "Emoji, symbols and rubber stamps: choose one, then click where it goes (J)", b => EmojiMenu(b, PickEmoji));
        if (Pixelate != null || Crop != null || CropPicture != null || Snapshot != null) Group();
        if (Pixelate != null) Add(DrawTool.Pixelate, Icons.Pixelate, "Pixelate: drag over anything private (X)");
        // Copy & Cut (the editor) takes the place of Copy a part (drawing on the screen and still zoom).
        if (Snapshot != null) Add(DrawTool.CopyCut, Icons.CopyCut, "Copy & Cut: drag over a part of the picture, then Copy or Cut it on the bar beside it (S)");
        else if (Crop != null) Add(DrawTool.Cutout, Icons.Cutout, "Copy a part: drag around part of the picture, then drag the copy where you want it (M)");
        if (CropPicture != null) Add(DrawTool.Crop, Icons.Crop, "Crop: drag over the part to keep, then press Enter (C)");
        Group();
        Add(DrawTool.Eraser, Icons.Eraser, "Eraser: click or drag over a drawing to remove it (E)");
        RefreshUi();
    }

    /// <summary>The color dots, your own colors and the button that adds one.</summary>
    public UIElement ColorButtons()
    {
        swatchPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        BuildSwatches();
        return swatchPanel;
    }

    /// <summary>The thickness (or text size) button: a line in the color, thicker for thicker lines. Click: a list to choose from.</summary>
    public Border SizeButton()
    {
        sizeLine = new Rectangle { Width = 22, Stroke = Kit.EdgeBrush, StrokeThickness = 0.8, VerticalAlignment = VerticalAlignment.Center };
        Border b = null!;
        b = Kit.Button(Kit.Row(sizeLine, Kit.Chevron()), "Thickness, or the text size for text: click to choose ([ and ] change it too)", () => SizeList(b));
        UpdateSizeLine();
        return b;
    }

    /// <summary>The options for the tool, or for the selected drawing (filled in as they change).</summary>
    public UIElement OptionsRow()
    {
        options = new WrapPanel { MinHeight = 32, VerticalAlignment = VerticalAlignment.Center };
        BuildOptions();
        return options;
    }

    /// <summary>The toolbar's rows: the host's row, then a row of options for the tool or the selected drawing.</summary>
    public UIElement WithOptions(Panel row)
    {
        var line = new Border
        {
            BorderBrush = Kit.EdgeBrush, BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(2, 4, 2, 0),
            Padding = new Thickness(0, 4, 0, 0), Child = OptionsRow(),
        };
        var stack = new StackPanel();
        stack.Children.Add(row);
        stack.Children.Add(line);
        return stack;
    }

    /// <summary>A drawing is selected, or several are (Edit › Delete has something to delete).</summary>
    public bool HasSelection => selected != null || group.Count > 0;
    /// <summary>Copy &amp; Cut has a part of the picture selected.</summary>
    public bool HasArea => area != null && !areaCut;

    /// <summary>A tool's button in the tool strip (null when it has none), so the host can give it a longer tip.</summary>
    public Border? ToolButton(DrawTool t) => toolButtons.GetValueOrDefault(t);

    /// <summary>
    /// The tools this editor has (pixelate, copy a part and crop need a picture under the drawing; Copy &amp; Cut needs
    /// one to cut from, and takes the place of copy a part).
    /// </summary>
    public bool HasTool(DrawTool t) => t switch
    {
        DrawTool.Pixelate => Pixelate != null,
        DrawTool.Cutout => Crop != null && Snapshot == null,
        DrawTool.Crop => CropPicture != null,
        DrawTool.CopyCut => Snapshot != null,
        _ => true,
    };

    bool IsHidden(Color c) => O.HiddenColors.Any(h => string.Equals(h, Hex6(c), StringComparison.OrdinalIgnoreCase));

    /// <summary>The colors on the bar, in order: the standard ones that weren't taken off it, then your own.</summary>
    List<Color> BarColors()
    {
        var list = Palette.Where(c => !IsHidden(c)).ToList();
        foreach (var hex in O.CustomColors)
            if (ParseOptional(hex) is Color c && !list.Contains(c)) list.Add(c);
        return list;
    }

    void BuildSwatches()
    {
        if (swatchPanel == null) return;
        swatchPanel.Children.Clear();
        swatches.Clear();
        int n = 0;
        string Key() => ++n <= 9 ? $" ({n})" : "";
        for (int i = 0; i < Palette.Length; i++)
        {
            var c = Palette[i];
            if (!IsHidden(c)) AddSwatch(c, $"{PaletteNames[i]}{Key()}  ·  right-click to take it off the bar", () => HideColor(c));
        }
        foreach (var hex in O.CustomColors.ToList())
            if (ParseOptional(hex) is Color c && !swatches.Any(s => s.c == c))
                AddSwatch(c, $"Your color {Hex6(c)}{Key()}  ·  right-click to take it off the bar", () => RemoveCustom(hex));
        Border plus = null!;
        bool hidden = O.HiddenColors.Count > 0;
        plus = Kit.IconButton(Icons.CustomColor, "Choose your own color and keep it on the bar" + (hidden ? "  ·  right-click to put back the standard colors" : ""),
            () => OpenPicker(plus));
        if (hidden)
        {
            // Opened when the button comes up: a list opened on the press would close again as it is let go.
            plus.PreviewMouseRightButtonDown += (_, e) => e.Handled = true;
            plus.PreviewMouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                var menu = new StackPanel { MinWidth = 210 };
                menu.Children.Add(Kit.MenuItem(Kit.Label("Put back the standard colors", 14), false, () => { ClosePopup(); RestoreColors(); }));
                ShowPopup(plus, menu);
            };
        }
        swatchPanel.Children.Add(plus);
        RefreshSwatches();
    }

    void AddSwatch(Color c, string tip, Action remove)
    {
        var sw = new Border
        {
            Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(c),
            BorderBrush = Kit.EdgeBrush, BorderThickness = new Thickness(2), Margin = new Thickness(3, 0, 3, 0),
            ToolTip = tip, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center,
        };
        sw.MouseLeftButtonDown += (_, e) => e.Handled = true;
        sw.MouseLeftButtonUp += (_, e) => { e.Handled = true; SetColor(c, false); };
        // Right-click offers to take it off the bar; nothing goes until that is clicked.
        sw.PreviewMouseRightButtonDown += (_, e) => e.Handled = true;
        sw.PreviewMouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            var menu = new StackPanel { MinWidth = 210 };
            menu.Children.Add(Kit.MenuItem(Kit.Row(Kit.Swatch(c, 16), Kit.Label("  Use this color", 14)), false, () => { ClosePopup(); SetColor(c, false); }));
            menu.Children.Add(Kit.MenuItem(Kit.Label("Take it off the bar", 14), false, () => { ClosePopup(); remove(); }));
            if (O.HiddenColors.Count > 0)
                menu.Children.Add(Kit.MenuItem(Kit.Label("Put back the standard colors", 14), false, () => { ClosePopup(); RestoreColors(); }));
            ShowPopup(sw, menu);
        };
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
        Message?.Invoke("Color taken off the bar", 1);
    }

    void HideColor(Color c)
    {
        if (!IsHidden(c)) O.HiddenColors.Add(Hex6(c));
        BuildSwatches();
        Message?.Invoke("Color taken off the bar  ·  right-click + to put the standard colors back", 2.2);
    }

    void RestoreColors()
    {
        O.HiddenColors.Clear();
        BuildSwatches();
        Message?.Invoke("The standard colors are back on the bar", 1.4);
    }

    Mark? Current => (Mark?)editing ?? selected;
    Color ActiveColor => Current?.Look.Color ?? Color;

    void RefreshUi()
    {
        foreach (var kv in toolButtons) Kit.SetSelected(kv.Value, kv.Key == Tool);
        RefreshSwatches();
        UpdateSizeLine();
        BuildOptions();
    }

    void RefreshSwatches()
    {
        var c = ActiveColor;
        foreach (var (b, col) in swatches) b.BorderBrush = col == c ? Brushes.White : Kit.EdgeBrush;
    }

    void UpdateSizeLine()
    {
        if (sizeLine == null) return;
        var m = Current;
        double s = m is ShapeMark or CutMark or CounterMark ? m.Look.Width / m.Look.Unit : Size;
        double h = Math.Clamp(Math.Sqrt(s) * 2.4, 2.5, 12);       // 2 … 26 all look different on a 32-pixel button
        sizeLine.Height = h;
        sizeLine.RadiusX = sizeLine.RadiusY = h / 2;
        sizeLine.Fill = new SolidColorBrush(ActiveColor);
    }

    /// <summary>The thickness button's list: lines from thin to thick (text sizes for text).</summary>
    void SizeList(FrameworkElement target)
    {
        var m = Current;
        if (m is TextMark || (m == null && Tool is DrawTool.Text or DrawTool.Bubble))
        {
            SizeMenu(target, m is TextMark tm ? Points(tm.Look) : O.TextPoints);
            return;
        }
        double cur = m is ShapeMark or CutMark or CounterMark ? m.Look.Width / m.Look.Unit : Size;
        var c = ActiveColor;
        Brush ink = c.R * 0.3 + c.G * 0.59 + c.B * 0.11 < 70 ? new SolidColorBrush(Color.FromRgb(0xE0, 0xE0, 0xE0)) : new SolidColorBrush(c);
        var list = new StackPanel { MinWidth = 170 };
        foreach (var s in Sizes)
        {
            double v = s;
            var line = new Rectangle { Width = 96, Height = v, RadiusX = v / 2, RadiusY = v / 2, Fill = ink, VerticalAlignment = VerticalAlignment.Center };
            var label = Kit.Label($"{v:0} px", 13);
            label.Foreground = Kit.DimText;
            label.Margin = new Thickness(14, 0, 0, 0);
            var item = Kit.MenuItem(Kit.Row(line, label), Math.Abs(v - cur) < 0.01, () => { ClosePopup(); SetSize(v); });
            item.Height = Math.Max(32, v + 14);
            list.Children.Add(item);
        }
        ShowPopup(target, list);
    }

    // ------------------------------------------------------------------ the options row

    void BuildOptions()
    {
        var row = options;
        if (row == null) return;
        row.Children.Clear();
        var m = Current;
        if (group.Count > 1)
        {
            row.Children.Add(Caption($"{group.Count} drawings"));
            row.Children.Add(Kit.Hint("Drag any of them to move them all. Shift+click adds one or takes it off; Delete removes them; Esc lets go."));
            row.Children.Add(Kit.Separator());
            row.Children.Add(Kit.IconButton(Icons.Trash, "Delete these drawings (Delete)", DeleteSelected));
            return;
        }
        if (Tool == DrawTool.Crop && m == null)
        {
            CropOptions();
            return;
        }
        if (Tool == DrawTool.CopyCut && m == null)
        {
            AreaOptions();
            return;
        }
        if (m == null && Tool == DrawTool.Select)
        {
            row.Children.Add(Kit.Hint("Drag a drawing to move it, or its grab points to resize it. Drag around several (or Shift+click them, or Ctrl+A for all) to move them together. Double-click a text to change it."));
            return;
        }
        if (m != null && m != editing)
            row.Children.Add(Caption(m is EmojiMark sm && EmojiArt.IsStamp(sm.Emoji) ? "Stamp" : m is CutMark { IsCapture: true } ? "Capture" : KindName(m.Kind)));
        switch (m?.Kind ?? Tool)
        {
            case DrawTool.Pen:
                FillOption(m, true);
                row.Children.Add(Kit.Hint(m != null ? "Drag the grab points to stretch it" : "A fill colors the inside of the shape you draw"));
                break;
            case DrawTool.Rectangle:
            case DrawTool.Ellipse:
                FillOption(m, false);
                row.Children.Add(Kit.Hint(m != null ? "Drag the grab points to resize it" : "Hold Shift for a square or circle"));
                break;
            case DrawTool.Highlighter:
                OpacityOption(m);
                break;
            case DrawTool.Line:
            case DrawTool.Arrow:
                row.Children.Add(Kit.Hint(m != null ? "Drag either end to resize it or turn it; Shift keeps 45° steps" : "Hold Shift for straight lines in 45° steps"));
                break;
            case DrawTool.Text:
            case DrawTool.Bubble:
                TextOptions(m as TextMark);
                break;
            case DrawTool.Counter:
                row.Children.Add(Kit.Hint(m is CounterMark cm
                    ? $"Number {cm.Number}: drag it to move it; the thickness button sets its size"
                    : $"Click to place {NextNumber()}; each click places the next number. The thickness button sets the size."));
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
            case DrawTool.Emoji:
                EmojiOptions(m as EmojiMark);
                break;
        }
        if (m is { CanRotate: true } && m.Angle != 0)
        {
            row.Children.Add(Kit.Separator());
            var turned = m;
            row.Children.Add(Kit.Chip($"Straighten ({Level(m.Angle):0}°)", "Rotate it back level", () => Straighten(turned)));
        }
        if (m != null && m != editing)
        {
            row.Children.Add(Kit.Separator());
            row.Children.Add(Kit.IconButton(Icons.Trash, "Delete this drawing (Delete)", DeleteSelected));
        }
    }

    // ------------------------------------------------------------------ emoji

    static bool symbolsTab;              // the list opens on the tab and subject last used
    static int symbolGroup;
    const double Cell = 34, ListHeight = 430;

    /// <summary>The emoji, symbols and rubber stamps to choose from, with the one in use marked. Two tabs: Emoji, and
    /// Symbols with its subjects listed down the side.</summary>
    void EmojiMenu(FrameworkElement target, Action<string> pick, string? current = null, PlacementMode? side = null)
    {
        current ??= O.Emoji;
        int found = EmojiArt.SymbolGroupOf(current, symbolGroup);
        bool inEmoji = EmojiArt.InEmojiTab(current);
        if (symbolsTab ? found < 0 && inEmoji : !inEmoji && found >= 0) symbolsTab = !symbolsTab;
        if (symbolsTab && found >= 0) symbolGroup = found;
        void Pick(string e) { ClosePopup(); pick(e); }

        var body = new Border();
        Border emojiTab = null!, symbolTab = null!;
        void Show()
        {
            Kit.SetSelected(emojiTab, !symbolsTab);
            Kit.SetSelected(symbolTab, symbolsTab);
            body.Child = symbolsTab ? SymbolPage(Pick, current) : Scroller(Cells(EmojiArt.Groups, Pick, current), 15 * Cell);
        }
        emojiTab = Kit.Chip("Emoji", "Faces, hands, marks and everyday things", () => { symbolsTab = false; Show(); });
        symbolTab = Kit.Chip("Symbols", "Symbols and icons by subject, and rubber stamps", () => { symbolsTab = true; Show(); });
        var tabs = Kit.Row(emojiTab, symbolTab);
        tabs.Margin = new Thickness(0, 0, 0, 8);
        var panel = new StackPanel();
        panel.Children.Add(tabs);
        panel.Children.Add(body);
        Show();
        ShowPopup(target, panel, side ?? listSide);
    }

    static ScrollViewer Scroller(UIElement content, double width) => new()
    {
        Content = content, Width = width + 22, Height = ListHeight, CanContentScroll = false,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
    };

    /// <summary>Groups of emoji under their headings.</summary>
    static StackPanel Cells(IEnumerable<(string Name, string Chars)> groups, Action<string> pick, string current)
    {
        var stack = new StackPanel();
        foreach (var (name, chars) in groups)
        {
            var head = Kit.Hint(name);
            head.Margin = new Thickness(4, stack.Children.Count == 0 ? 0 : 8, 0, 3);
            stack.Children.Add(head);
            var wrap = new WrapPanel();
            foreach (var e in EmojiArt.Split(chars)) wrap.Children.Add(EmojiCell(e, pick, current));
            stack.Children.Add(wrap);
        }
        return stack;
    }

    static Border EmojiCell(string em, Action<string> pick, string current)
    {
        var b = Kit.Button(new Image { Source = EmojiArt.Image(em), Width = 24, Height = 24, Stretch = Stretch.Uniform }, null, () => pick(em));
        b.MinWidth = b.Width = Cell;
        b.Height = Cell;
        b.Margin = new Thickness(0);
        b.Padding = new Thickness(0);
        Kit.SetSelected(b, em == current);
        return b;
    }

    /// <summary>The Symbols tab: the subjects down the left, the chosen subject's symbols (or the stamps) on the right.</summary>
    static FrameworkElement SymbolPage(Action<string> pick, string current)
    {
        var names = EmojiArt.Symbols.Select(g => g.Name).Append(EmojiArt.StampsName).ToArray();
        var list = new StackPanel { Width = 170 };
        var right = new Border();
        var rows = new Border[names.Length];
        void ShowGroup(int i)
        {
            symbolGroup = Math.Clamp(i, 0, names.Length - 1);
            for (int k = 0; k < rows.Length; k++) Kit.SetSelected(rows[k], k == symbolGroup);
            if (symbolGroup < EmojiArt.Symbols.Length)
            {
                right.Child = Scroller(Cells(new[] { EmojiArt.Symbols[symbolGroup] }, pick, current), 10 * Cell);
                return;
            }
            var stack = new StackPanel();
            var head = Kit.Hint(EmojiArt.StampsName);
            head.Margin = new Thickness(4, 0, 0, 3);
            stack.Children.Add(head);
            var wrap = new WrapPanel();
            foreach (var (text, _) in EmojiArt.Stamps)
            {
                string key = EmojiArt.Stamp(text);
                var b = Kit.Button(new Image { Source = EmojiArt.Image(key), Height = 30, MaxWidth = 150, Stretch = Stretch.Uniform }, null, () => pick(key));
                b.Width = 5 * Cell;
                b.Height = 46;
                b.Margin = new Thickness(0);
                Kit.SetSelected(b, key == current);
                wrap.Children.Add(b);
            }
            stack.Children.Add(wrap);
            right.Child = Scroller(stack, 10 * Cell);
        }
        for (int i = 0; i < names.Length; i++)
        {
            int k = i;
            rows[i] = Kit.MenuItem(Kit.Label(names[i], 13), false, () => ShowGroup(k));
            rows[i].Height = 28;
            list.Children.Add(rows[i]);
        }
        ShowGroup(symbolGroup);
        var chosen = rows[symbolGroup];
        chosen.Loaded += (_, _) => chosen.BringIntoView();
        var side = new ScrollViewer
        {
            Content = list, Height = ListHeight, Margin = new Thickness(0, 0, 8, 0), CanContentScroll = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        var page = new DockPanel();
        DockPanel.SetDock(side, Dock.Left);
        page.Children.Add(side);
        page.Children.Add(right);
        return page;
    }

    void PickEmoji(string e)
    {
        O.Emoji = e;
        SetTool(DrawTool.Emoji, false);
        Message?.Invoke("Click where it goes", 1.2);
    }

    void EmojiOptions(EmojiMark? em)
    {
        string face = em?.Emoji ?? O.Emoji;
        Border b = null!;
        b = Kit.Button(Kit.Row(new Image { Source = EmojiArt.Image(face), Height = 22, MaxWidth = 96, Stretch = Stretch.Uniform }, Kit.Chevron()),
            em != null ? "Change it for another emoji, symbol or stamp" : "Choose the emoji, symbol or stamp",
            () => EmojiMenu(b, e =>
            {
                O.Emoji = e;
                if (em != null && layer.Children.Contains(em.Visual)) Change(em, x => ((EmojiMark)x).SetEmoji(e));
                RefreshUi();
            }, face, PlacementMode.Bottom));
        options!.Children.Add(b);
        options.Children.Add(Kit.Hint(em != null ? "Drag it to move it, a corner to resize it, or a blue dot beyond a corner to rotate it (Shift: 15° steps)"
            : "Click where it goes; then drag its corners to resize it, or the blue dots beyond them to rotate it"));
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
        DrawTool.CopyCut => "Copy & Cut: drag over a part",
        DrawTool.Bubble => "Speech bubble",
        DrawTool.Emoji => "Emoji: click where it goes",
        _ => t.ToString(),
    };

    static string KindName(DrawTool t) => t switch
    {
        DrawTool.Pen => "Pen drawing",
        DrawTool.Highlighter => "Highlight",
        DrawTool.Pixelate => "Pixelated area",
        DrawTool.Cutout => "Copied part",
        DrawTool.Bubble => "Speech bubble",
        _ => t.ToString(),
    };

    /// <summary>Copy &amp; Cut's options: the outline to select with, and the border and shadow of pasted pieces.</summary>
    void AreaOptions()
    {
        var row = options!;
        row.Children.Add(Caption("Select"));
        foreach (var (shape, name, tip) in new[]
                 {
                     (AreaShape.Rectangle, "Rectangle", "Drag a rectangle (Shift: a square)"),
                     (AreaShape.Ellipse, "Ellipse", "Drag an ellipse (Shift: a circle)"),
                     (AreaShape.Freehand, "Freehand", "Draw around the part"),
                 })
            row.Children.Add(Kit.Chip(name, tip, () => { O.CopyShape = shape; RefreshUi(); }, O.CopyShape == shape));
        row.Children.Add(Kit.Separator());
        row.Children.Add(Caption("Pasted"));
        row.Children.Add(Kit.Chip("Border", "Pasted pieces get a border in the drawing color and thickness (select one to change it)",
            () => { O.CutBorder = !O.CutBorder; RefreshUi(); }, O.CutBorder));
        row.Children.Add(Kit.Chip("Shadow", "Pasted pieces get a soft shadow (select one to change it)",
            () => { O.CutShadow = !O.CutShadow; RefreshUi(); }, O.CutShadow));
        row.Children.Add(Kit.Hint(area == null ? "Drag over the part to copy or cut; a bar beside it has Copy and Cut"
            : areaCut ? "Paste puts the cut part back as a piece you can drag anywhere"
            : "Copy or Cut on the bar (Ctrl+C, Ctrl+X); Delete makes it white; Esc lets go"));
    }

    void CropOptions()
    {
        var row = options!;
        if (cropArea is not Rect r)
        {
            row.Children.Add(Kit.Hint("Drag over the part of the picture to keep"));
            return;
        }
        row.Children.Add(Caption($"Keep {Math.Round(r.Width)} × {Math.Round(r.Height)}"));
        var apply = Kit.Chip("Crop", "Cut the picture down to this part (Enter)", ApplyCrop, true);
        row.Children.Add(apply);
        row.Children.Add(Kit.Chip("Cancel", "Keep the whole picture (Esc)", CancelCrop));
        row.Children.Add(Kit.Hint("Drag the grab points to adjust it, or drag inside to move it"));
    }

    /// <summary>The number the next counter gets: one more than the highest on the picture.</summary>
    int NextNumber() => Math.Max(baked, Marks().OfType<CounterMark>().Select(c => c.Number).DefaultIfEmpty(0).Max()) + 1;

    /// <summary>The highest counter made part of the picture (turning or resizing it), so counting carries on after it.</summary>
    int baked;

    /// <summary>A crop frame on whole pixels.</summary>
    static Rect Snap(Rect r)
    {
        double l = Math.Floor(r.Left + 0.5), t = Math.Floor(r.Top + 0.5), rr = Math.Floor(r.Right + 0.5), b = Math.Floor(r.Bottom + 0.5);
        return new Rect(l, t, Math.Max(0, rr - l), Math.Max(0, b - t));
    }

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
        b = Kit.Button(Kit.Row(Kit.Label("Fill", 13), Kit.Swatch(fill), Kit.Chevron()), "Fill the inside with a color", () =>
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
            row.Children.Add(Kit.Chip("Freehand", "Draw around the part to copy", () => { O.CutFreehand = true; RefreshUi(); }, O.CutFreehand));
            row.Children.Add(Kit.Separator());
        }
        bool border = c?.Look.Border ?? O.CutBorder, shadow = c?.Look.Shadow ?? O.CutShadow;
        row.Children.Add(Kit.Chip("Border", "A border in the drawing color and thickness",
            () => Option(x => x is CutMark, x => x.Look.Border = !border, () => O.CutBorder = !border), border));
        row.Children.Add(Kit.Chip("Shadow", "A soft shadow under the copy",
            () => Option(x => x is CutMark, x => x.Look.Shadow = !shadow, () => O.CutShadow = !shadow), shadow));
        if (c is { IsCapture: true })
        {
            if (FitCanvas != null)
            {
                row.Children.Add(Kit.Separator());
                row.Children.Add(Kit.Chip("Fit the canvas", "Make the canvas just big enough for the captures and the drawings (Ctrl+Z undoes it)", FitCanvas, false));
            }
            row.Children.Add(Kit.Hint("Drag it anywhere, or a corner to resize it (Shift stretches it). Shift+click its drawings to move them with it."));
            return;
        }
        row.Children.Add(Kit.Hint(c == null
            ? "Drag around part of the picture to copy it"
            : "Drag the copy to move it; the color and thickness buttons set its border"));
    }

    void TextOptions(TextMark? t)
    {
        var row = options!;
        var L = t?.Look;
        bool bubble = t?.IsBubble ?? Tool == DrawTool.Bubble;
        string font = L?.Font ?? O.Font;
        double size = L != null ? Points(L) : O.TextPoints;
        bool bold = L?.Bold ?? O.Bold, italic = L?.Italic ?? O.Italic, underline = L?.Underline ?? O.Underline;
        bool bullets = L?.Bullets ?? O.Bullets, numbers = L?.Numbers ?? O.Numbers, shadow = L?.Shadow ?? O.TextShadow;
        Color? back = L != null ? L.Back : ParseOptional(bubble ? O.BubbleFill : O.TextBackground);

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
        sizeButton = Kit.Button(Kit.Row(Kit.Label($"{size:0.#}", 13), Kit.Chevron()), "Text size in points ([ and ])", () => SizeMenu(sizeButton, size));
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
        row.Children.Add(Kit.Chip("Shadow", bubble ? "A soft shadow under the bubble" : "A shadow behind the letters, so they stand out on any picture",
            () => SetTextFlag(TextFlag.Shadow, !shadow), shadow));
        row.Children.Add(Kit.Separator());

        Border backButton = null!;
        backButton = Kit.Button(Kit.Row(Kit.Label(bubble ? "Fill" : "Background", 13), Kit.Swatch(back), Kit.Chevron()),
            bubble ? "The color inside the bubble" : "A colored box behind the text", () =>
            ColorMenu(backButton, back, bubble ? "No fill" : "No background", c => Option(x => x is TextMark tm && tm.IsBubble == bubble, x => x.Look.Back = c,
                () => { if (bubble) O.BubbleFill = Hex(c); else O.TextBackground = Hex(c); })));
        backButton.Padding = new Thickness(8, 0, 8, 0);
        row.Children.Add(backButton);
        if (t == editing && t != null)
            row.Children.Add(Kit.Hint(bubble
                ? "Enter: new line  ·  Esc or a click outside: done  ·  grab points resize it, the yellow one aims the tail"
                : "Enter: new line  ·  Esc, Ctrl+Enter or a click outside: done  ·  drag the edge to move it, the grab points to resize it, the blue dots to rotate it"));
        else if (t == null && Tool == DrawTool.Bubble)
            row.Children.Add(Kit.Hint("Drag a box for the bubble (or click), then type"));
        else if (t == null)
            row.Children.Add(Kit.Hint("Click to type, or drag a box to type in"));
    }

    /// <summary>A text's size in points.</summary>
    static double Points(Look l) => l.FontSize / l.Unit / PxPerPt;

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

    /// <summary>Sets the text size, in points.</summary>
    void SetTextSize(double v) =>
        Option(x => x is TextMark, x => x.Look.FontSize = v * PxPerPt * x.Look.Unit, () => O.TextPoints = v);

    // ------------------------------------------------------------------ drop-down lists

    public void ShowPopup(FrameworkElement target, UIElement content, PlacementMode placement = PlacementMode.Bottom)
    {
        ClosePopup();
        var p = new Popup
        {
            PlacementTarget = target, Placement = placement, StaysOpen = false, AllowsTransparency = true,
            VerticalOffset = placement == PlacementMode.Bottom ? 6 : 0, HorizontalOffset = placement == PlacementMode.Right ? 6 : 0,
            Child = new Border
            {
                Background = Kit.MenuBrush, BorderBrush = Kit.EdgeBrush, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10), Padding = new Thickness(8), Child = content,
            },
        };
        p.Closed += (_, _) => { if (popup == p) popup = null; RefocusEditor(); };
        p.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; ClosePopup(); } };
        popup = p;
        p.IsOpen = true;
    }

    public void ClosePopup()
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

    /// <summary>A list of colors (or none) and opacities, for fills and text backgrounds.</summary>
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
            list.Children.Add(Kit.MenuItem(Kit.Label($"{v:0}", 14), Math.Abs(v - current) < 0.25, () => { ClosePopup(); SetTextSize(v); }));
        }
        ShowPopup(target, new ScrollViewer { Content = list, MaxHeight = 400, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
    }

    /// <summary>Pick any color (a saturation/brightness square, a hue strip and a hex box), use it, or keep it on the bar.</summary>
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
            VerticalAlignment = VerticalAlignment.Center, MaxLength = 7, ToolTip = "Type a color code, such as #1E88E5",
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
        var use = Kit.Chip("Use", "Draw with this color", () => { ClosePopup(); SetColor(Now()); });
        var keep = Kit.Chip("Add to the bar", "Keep this color on the toolbar (right-click it there to remove it)", () =>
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

    /// <summary>Tool, color, size, undo and delete keys. Returns true when the key was used.</summary>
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
            case Key.A when ctrl: SelectAll(); return true;
            case Key.Delete: case Key.Back:
                if (selected != null || group.Count > 0) DeleteSelected();
                else if (HasArea) CutArea(false);
                else ClearAll();
                return true;
            case Key.OemOpenBrackets: SizeStep(-1); return true;
            case Key.OemCloseBrackets: SizeStep(1); return true;
            case >= Key.D1 and <= Key.D9 when !ctrl: BarColor(key - Key.D1); return true;
            case >= Key.NumPad1 and <= Key.NumPad9 when !ctrl: BarColor(key - Key.NumPad1); return true;
            case Key.Enter or Key.Return when !ctrl && cropArea != null: ApplyCrop(); return true;
        }
        if (ctrl) return false;
        DrawTool? t = key switch
        {
            Key.V => DrawTool.Select, Key.P => DrawTool.Pen, Key.H => DrawTool.Highlighter, Key.L => DrawTool.Line,
            Key.A => DrawTool.Arrow, Key.R => DrawTool.Rectangle, Key.O => DrawTool.Ellipse, Key.T => DrawTool.Text,
            Key.B => DrawTool.Bubble, Key.N => DrawTool.Counter, Key.J => DrawTool.Emoji,
            Key.E => DrawTool.Eraser, Key.X when Pixelate != null => DrawTool.Pixelate,
            Key.S or Key.M when Snapshot != null => DrawTool.CopyCut, Key.M when Crop != null => DrawTool.Cutout,
            Key.C when CropPicture != null => DrawTool.Crop, _ => null,
        };
        if (t == null) return false;
        SetTool(t.Value);
        return true;
    }

    /// <summary>The 1 … 9 keys: the colors in the order they are on the bar.</summary>
    void BarColor(int i)
    {
        var list = BarColors();
        if (i < list.Count) SetColor(list[i]);
    }

    /// <summary>Esc: closes a list, finishes the text, cancels a crop or drops the selection. False when there was nothing to do.</summary>
    public bool Escape()
    {
        if (MenuOpen) { ClosePopup(); return true; }
        if (editing != null) { EndEdit(); return true; }
        if (cropArea != null) { CancelCrop(); return true; }
        if (area != null) { ClearArea(); RefreshUi(); return true; }
        if (selected != null || group.Count > 0) { Select(null); return true; }
        return false;
    }

    // ------------------------------------------------------------------ tools, colors, sizes

    public void SetTool(DrawTool t, bool announce = true)
    {
        ClosePopup();
        EndEdit();
        if (t == DrawTool.Cutout && Snapshot != null) t = DrawTool.CopyCut;      // the editor has Copy & Cut in its place
        if ((t == DrawTool.Pixelate && Pixelate == null) || (t == DrawTool.Cutout && Crop == null) || (t == DrawTool.Crop && CropPicture == null)
            || (t == DrawTool.CopyCut && Snapshot == null)) t = DrawTool.Pen;
        if (t != DrawTool.Crop) ClearCrop();
        if (t != DrawTool.CopyCut) ClearArea();
        Tool = t;
        if (t != DrawTool.Select) Select(null, false);
        Surface.Cursor = t switch { DrawTool.Text => Cursors.IBeam, DrawTool.Select => Cursors.Arrow, _ => Cursors.Cross };
        RefreshUi();
        if (announce) Message?.Invoke(ToolName(t), 0.9);
    }

    public void SetColor(Color c, bool announce = true)
    {
        if (Current is PixelMark or EmojiMark) Select(null, false);       // it has no color: the color is for what comes next
        if (Current is Mark m) Change(m, x => x.Look.Color = c);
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
        bool text = m is TextMark || (m == null && Tool is DrawTool.Text or DrawTool.Bubble);
        var list = text ? TextSizes : Sizes;
        double cur = m is TextMark tm ? Points(tm.Look)
            : m is ShapeMark or CutMark or CounterMark ? m.Look.Width / m.Look.Unit
            : text ? O.TextPoints : Size;
        int i = Array.FindIndex(list, s => s >= cur - 0.01);
        if (i < 0) i = list.Length - 1;
        double v = list[wrap && dir > 0 && i >= list.Length - 1 ? 0 : Math.Clamp(i + dir, 0, list.Length - 1)];
        if (text)
        {
            SetTextSize(v);
            Message?.Invoke($"Text size {v:0} pt", 0.9);
            return;
        }
        SetSize(v);
    }

    void SetSize(double v)
    {
        var m = Current;
        if (m is ShapeMark or CutMark or CounterMark) Change(m, x => x.Look.Width = v * x.Look.Unit);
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
            case DrawTool.Bubble:
                l.Font = O.Font; l.FontSize = O.TextPoints * PxPerPt * u; l.Bold = O.Bold; l.Italic = O.Italic; l.Underline = O.Underline;
                l.Bullets = O.Bullets; l.Numbers = O.Numbers && !O.Bullets; l.Shadow = O.TextShadow;
                l.Back = ParseOptional(t == DrawTool.Bubble ? O.BubbleFill : O.TextBackground);
                if (t == DrawTool.Bubble) l.Width = Math.Clamp(Size, 1.5, 4) * u;      // the bubble's outline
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
        group.Clear();
        selected = m;
        UpdateSelBox();
        if (refresh) RefreshUi();
    }

    /// <summary>Several drawings selected together (one is a plain selection).</summary>
    void SelectGroup(IEnumerable<Mark> marks)
    {
        var list = marks.Distinct().Where(m => layer.Children.Contains(m.Visual)).ToList();
        if (list.Count <= 1) { Select(list.FirstOrDefault()); return; }
        selected = null;
        group.Clear();
        group.AddRange(list);
        UpdateSelBox();
        RefreshUi();
    }

    /// <summary>Ctrl+A: every drawing, to move or delete them together.</summary>
    public void SelectAll()
    {
        EndEdit();
        ClearCrop();
        ClearArea();
        if (!HasDrawings) { Message?.Invoke("There are no drawings to select", 1.4); return; }
        if (Tool != DrawTool.Select) SetTool(DrawTool.Select, false);
        SelectGroup(Marks());
        if (group.Count > 1) Message?.Invoke($"All {group.Count} drawings: drag one to move them all", 1.8);
    }

    /// <summary>A frame around each drawing of the group.</summary>
    void UpdateGroup()
    {
        group.RemoveAll(m => !layer.Children.Contains(m.Visual));
        foreach (var r in groupFrames) overlay.Children.Remove(r);
        groupFrames.Clear();
        double z = Z;
        foreach (var m in group)
        {
            var b = m.Bounds;
            if (b.IsEmpty) continue;
            b.Inflate(3 / z, 3 / z);
            foreach (var (stroke, w, dashed) in new[] { (selOuter.Stroke, 3.0, false), (selInner.Stroke, 1.5, true) })
            {
                var r = new Rectangle { Stroke = stroke, StrokeThickness = w / z, Width = b.Width, Height = b.Height };
                if (dashed) r.StrokeDashArray = new DoubleCollection { 4, 3 };
                Canvas.SetLeft(r, b.X);
                Canvas.SetTop(r, b.Y);
                overlay.Children.Add(r);
                groupFrames.Add(r);
            }
        }
    }

    void UpdateSelBox()
    {
        UpdateGroup();
        UpdateArea();
        UpdateCrop();
        UpdateGrips();
        var m = Current;
        bool shown = m != null && layer.Children.Contains(m.Visual);
        // Lines and arrows show only their two grab points; other drawings a frame (on the box their grab points sit on).
        var b = !shown || m!.Ends != null ? Rect.Empty : m.Frame ?? m.Bounds;
        if (b.IsEmpty)
        {
            selOuter.Visibility = selInner.Visibility = Visibility.Collapsed;
            return;
        }
        double z = Z;
        if (m!.Frame == null) b.Inflate(3 / z, 3 / z);
        var pivot = m.Pivot;
        Transform turned = m.Frame != null && m.Angle != 0 ? new RotateTransform(m.Angle, pivot.X - b.X, pivot.Y - b.Y) : Transform.Identity;
        foreach (var (r, w) in new[] { (selOuter, 3.0), (selInner, 1.5) })
        {
            Canvas.SetLeft(r, b.X);
            Canvas.SetTop(r, b.Y);
            r.Width = b.Width;
            r.Height = b.Height;
            r.StrokeThickness = w / z;
            r.RenderTransform = turned;
            r.Visibility = Visibility.Visible;
        }
        selZoom = z;
    }

    // ------------------------------------------------------------------ grab points

    /// <summary>The grab points to show: around the crop frame, or around the selected drawing (or the text being typed).</summary>
    List<(Grip g, Point at)> Grips()
    {
        var list = new List<(Grip, Point)>();
        void Around(Rect b)
        {
            list.Add((Grip.TopLeft, b.TopLeft)); list.Add((Grip.Top, new Point(b.X + b.Width / 2, b.Y)));
            list.Add((Grip.TopRight, b.TopRight)); list.Add((Grip.Right, new Point(b.Right, b.Y + b.Height / 2)));
            list.Add((Grip.BottomRight, b.BottomRight)); list.Add((Grip.Bottom, new Point(b.X + b.Width / 2, b.Bottom)));
            list.Add((Grip.BottomLeft, b.BottomLeft)); list.Add((Grip.Left, new Point(b.X, b.Y + b.Height / 2)));
        }
        if (cropArea is Rect c) { Around(c); return list; }
        var m = Current;
        if (m == null || !layer.Children.Contains(m.Visual)) return list;
        if (m.Ends is Point[] e) { list.Add((Grip.Start, e[0])); list.Add((Grip.End, e[1])); return list; }
        if (m.Frame is Rect b)
        {
            int first = list.Count;
            Around(b);
            if (m.Angle != 0) for (int i = first; i < list.Count; i++) list[i] = (list[i].Item1, m.ToWorld(list[i].Item2));
            if (m.CanRotate)
            {
                double d = 18 / Z * Math.Sqrt(0.5);     // 18 screen pixels out from each corner, on the diagonal
                foreach (var (x, y, sx, sy) in new[] { (b.Left, b.Top, -1, -1), (b.Right, b.Top, 1, -1), (b.Right, b.Bottom, 1, 1), (b.Left, b.Bottom, -1, 1) })
                    list.Add((Grip.Turn, m.ToWorld(new Point(x + sx * d, y + sy * d))));
            }
        }
        if (m.Tail is Point t) list.Add((Grip.Tail, t));
        return list;
    }

    void UpdateGrips()
    {
        foreach (var v in gripVisuals) overlay.Children.Remove(v);
        gripVisuals.Clear();
        double z = Z, s = 9 / z;
        foreach (var (g, at) in Grips())
        {
            Shape v = g is Grip.Start or Grip.End or Grip.Tail or Grip.Turn
                ? new Ellipse { Width = s * 1.2, Height = s * 1.2 }
                : new Rectangle { Width = s, Height = s };
            v.Fill = g == Grip.Tail ? new SolidColorBrush(Color.FromRgb(0xFD, 0xD8, 0x35)) : g == Grip.Turn ? TurnGripBrush : Brushes.White;
            v.Stroke = g == Grip.Turn ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x1F, 0x1F, 0x24));
            v.StrokeThickness = 1.2 / z;
            if (g != Grip.Turn && Current is { Angle: not 0 } cur && cropArea == null)
                v.RenderTransform = new RotateTransform(cur.Angle, v.Width / 2, v.Height / 2);   // square grab points turn with it
            Canvas.SetLeft(v, at.X - v.Width / 2);
            Canvas.SetTop(v, at.Y - v.Height / 2);
            overlay.Children.Add(v);
            gripVisuals.Add(v);
        }
    }

    Grip? GripAt(Point p)
    {
        Grip? best = null;
        double bestD = editing != null ? 6 : 8;     // screen pixels (less while typing, so clicks near the text still place the caret)
        foreach (var (g, at) in Grips())
        {
            double d = (p - at).Length * Z;
            if (d <= bestD + (g == Grip.Tail ? 1 : g == Grip.Turn ? 2 : 0)) { best = g; bestD = d; }
        }
        return best;
    }

    /// <summary>The cursor over a grab point: the resize arrow nearest its direction (a rotated drawing's arrows turn
    /// with it), or a round arrow over the points that rotate.</summary>
    Cursor GripCursor(Grip g)
    {
        if (g == Grip.Turn) return rotateCursor.Value;
        double a = g switch
        {
            Grip.Left or Grip.Right => 0, Grip.TopLeft or Grip.BottomRight => 45,
            Grip.Top or Grip.Bottom => 90, Grip.TopRight or Grip.BottomLeft => 135, _ => double.NaN,
        };
        if (double.IsNaN(a)) return Cursors.Hand;
        if (cropArea == null && Current is Mark m) a += m.Angle;
        int k = (int)Math.Round((a % 180 + 180) % 180 / 45) % 4;
        return k switch { 0 => Cursors.SizeWE, 1 => Cursors.SizeNWSE, 2 => Cursors.SizeNS, _ => Cursors.SizeNESW };
    }

    /// <summary>A round arrow for the grab points that rotate (Windows has no such cursor): a 32-pixel cursor file made
    /// on the spot, white with a dark line so it shows on any picture.</summary>
    static Cursor MakeRotateCursor()
    {
        try
        {
            const int S = 32;
            const double R = 8.5, C = 16;
            Point At(double deg) => new(C + R * Math.Cos(deg * Math.PI / 180), C + R * Math.Sin(deg * Math.PI / 180));
            var arc = new StreamGeometry();
            using (var c = arc.Open())
            {
                c.BeginFigure(At(-45), false, false);
                c.ArcTo(At(215), new Size(R, R), 0, true, SweepDirection.Clockwise, true, false);
            }
            arc.Freeze();
            // The arrowhead at the end of the arc, pointing the way it turns.
            var end = At(215);
            var along = Mark.Rotate(new Vector(1, 0), 215 + 90);
            var outward = Mark.Rotate(new Vector(1, 0), 215);
            var head = new StreamGeometry();
            using (var c = head.Open())
            {
                c.BeginFigure(end + along * 5.5, true, true);
                c.LineTo(end + outward * 4.6 - along * 1.5, true, true);
                c.LineTo(end - outward * 4.6 - along * 1.5, true, true);
            }
            head.Freeze();
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                var white = new Pen(Brushes.White, 5.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                var dark = new Pen(Brushes.Black, 2.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Flat };
                dc.DrawGeometry(null, white, arc);
                dc.DrawGeometry(Brushes.White, new Pen(Brushes.White, 3) { LineJoin = PenLineJoin.Round }, head);
                dc.DrawGeometry(null, dark, arc);
                dc.DrawGeometry(Brushes.Black, null, head);
            }
            var rtb = new RenderTargetBitmap(S, S, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            var px = new byte[S * S * 4];
            rtb.CopyPixels(px, S * 4, 0);
            for (int i = 0; i < px.Length; i += 4)        // a cursor's colors aren't premultiplied by its transparency
            {
                int a = px[i + 3];
                if (a is > 0 and < 255) for (int k = 0; k < 3; k++) px[i + k] = (byte)Math.Min(255, px[i + k] * 255 / a);
            }
            using var ms = new System.IO.MemoryStream();
            var w = new System.IO.BinaryWriter(ms);
            w.Write((short)0); w.Write((short)2); w.Write((short)1);                     // a cursor file with one picture
            w.Write((byte)S); w.Write((byte)S); w.Write((byte)0); w.Write((byte)0);
            w.Write((short)16); w.Write((short)16);                                      // the hot spot: the middle
            w.Write(40 + S * S * 4 + S * S / 8); w.Write(22);
            w.Write(40); w.Write(S); w.Write(S * 2); w.Write((short)1); w.Write((short)32);  // BITMAPINFOHEADER, 32 bits
            w.Write(0); w.Write(S * S * 4); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
            for (int y = S - 1; y >= 0; y--) w.Write(px, y * S * 4, S * 4);              // rows bottom-up
            w.Write(new byte[S * S / 8]);                                                 // the mask: transparency decides
            w.Flush();
            ms.Position = 0;
            return new Cursor(ms, true);
        }
        catch (Exception ex)
        {
            Log.Error("rotate cursor", ex);
            return Cursors.Hand;
        }
    }

    static Point Middle(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

    /// <summary>An angle in the range -180..180.</summary>
    static double Level(double a)
    {
        a %= 360;
        if (a > 180) a -= 360;
        if (a <= -180) a += 360;
        return Math.Abs(a) < 1e-9 ? 0 : a;
    }

    /// <summary>Rotates a drawing to <paramref name="angle"/> degrees about <paramref name="center"/>, which stays put.</summary>
    static void TurnTo(Mark m, double angle, Point center)
    {
        if (m.Frame is not Rect f) return;
        var toMiddle = Middle(f) - m.Pivot;          // unrotated, from the point it turns about
        m.SetAngle(Level(angle));
        var pivot = center - Mark.Rotate(toMiddle, m.Angle);
        m.SetOffset(m.Offset + (pivot - m.Pivot));
    }

    /// <summary>Straighten: back to level, about its middle (Ctrl+Z turns it again).</summary>
    void Straighten(Mark m)
    {
        if (m.Frame is not Rect f || m.Angle == 0) return;
        double a0 = m.Angle;
        var o0 = m.Offset;
        TurnTo(m, 0, m.ToWorld(Middle(f)));
        var o1 = m.Offset;
        Push(new Op(() => { m.SetAngle(a0); m.SetOffset(o0); }, () => { m.SetAngle(0); m.SetOffset(o1); }));
        UpdateSelBox();
        RefreshUi();
    }

    /// <summary><paramref name="b"/> with the edges the grab point moves taken to <paramref name="p"/> (never smaller than <paramref name="min"/>).</summary>
    static Rect Resized(Rect b, Grip g, Point p, double min)
    {
        double l = b.Left, t = b.Top, r = b.Right, bo = b.Bottom;
        if (g is Grip.TopLeft or Grip.Left or Grip.BottomLeft) l = Math.Min(p.X, r - min);
        if (g is Grip.TopRight or Grip.Right or Grip.BottomRight) r = Math.Max(p.X, l + min);
        if (g is Grip.TopLeft or Grip.Top or Grip.TopRight) t = Math.Min(p.Y, bo - min);
        if (g is Grip.BottomLeft or Grip.Bottom or Grip.BottomRight) bo = Math.Max(p.Y, t + min);
        return new Rect(l, t, r - l, bo - t);
    }

    void BeginGrip(Grip g, Point p)
    {
        grip = g;
        downAt = p;
        moved = false;
        if (cropArea is Rect c) { gripBox = c; dragMark = null; Begin(Drag.Grip); return; }
        var m = Current!;
        dragMark = m;
        gripBox = m.Frame ?? Rect.Empty;
        gripPivot = m.Pivot;
        gripAngle = m.Angle;
        if (g == Grip.Turn)
        {
            turnCenter = m.ToWorld(Middle(gripBox));
            turnStart = Math.Atan2(p.Y - turnCenter.Y, p.X - turnCenter.X) * 180 / Math.PI;
            turnFrom = (m.Angle, m.Offset);
            Begin(Drag.Grip);
            return;
        }
        gripBefore = m.SaveShape();
        Begin(Drag.Grip);
    }

    void MoveGrip(Point p)
    {
        if (!moved && (p - downAt).Length * Z < 2) return;
        moved = true;
        var m = dragMark;
        if (m == null)
        {
            var area = Snap(Clip(Resized(gripBox, grip, p, 8 / Z)));
            if (!area.IsEmpty) cropArea = area;
        }
        else if (grip is Grip.Start or Grip.End)
        {
            var ends = m.Ends!;
            var fixedEnd = grip == Grip.Start ? ends[1] : ends[0];
            m.SetEnd(grip == Grip.Start ? 0 : 1, ShapePoints(DrawTool.Line, fixedEnd, p)[1]);
        }
        else if (grip == Grip.Tail) m.SetTail(p);
        else if (grip == Grip.Turn)
        {
            double now = Math.Atan2(p.Y - turnCenter.Y, p.X - turnCenter.X) * 180 / Math.PI;
            double a = Level(turnFrom.Angle + now - turnStart);
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) a = Math.Round(a / 15) * 15;      // Shift: 15° steps
            else if (Math.Abs(a - Math.Round(a / 90) * 90) < 3) a = Math.Round(a / 90) * 90;    // it settles level, or on its side
            TurnTo(m, a, turnCenter);
            Message?.Invoke($"Rotated {Level(a):0}°", 0.8);
        }
        else
        {
            double min = m is TextMark t ? Math.Max(t.Look.FontSize * 1.2, 12 / Z) : 6 / Z;
            // A rotated drawing is resized in its own, rotated, frame.
            if (gripAngle != 0) p = gripPivot + Mark.Rotate(p - gripPivot, -gripAngle);
            var r = Resized(gripBox, grip, p, min);
            if (m is PixelMark)
            {
                r = Clip(r);                    // a pixelated area only shows the picture under it
                if (r.IsEmpty || r.Width * Z < 3 || r.Height * Z < 3) return;
            }
            if (m is EmojiMark em) r = Kept(r, grip, 12 / Z, EmojiArt.Aspect(em.Emoji));
            if (m is CutMark { IsCapture: true } && gripBox.Height > 0 && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
                r = Kept(r, grip, 12 / Z, gripBox.Width / gripBox.Height);       // a capture keeps its shape; Shift stretches it
            if (gripAngle != 0)
            {
                // Where the new box's corner ends up once rotated as before; the drawing turns about its own corner,
                // which sits this far from its box (the ring around a text).
                var corner = gripPivot + Mark.Rotate(r.TopLeft - gripPivot, gripAngle);
                var k = gripBox.TopLeft - gripPivot;
                r = new Rect(corner - Mark.Rotate(k, gripAngle) + k, r.Size);
            }
            m.SetFrame(r);
        }
        UpdateSelBox();
    }

    /// <summary>A resized box kept to its shape (width over height: 1 for an emoji, wider for a stamp), on the side of the
    /// grip being dragged.</summary>
    static Rect Kept(Rect r, Grip g, double min, double aspect)
    {
        double h = Math.Max(min, g is Grip.Left or Grip.Right ? r.Width / aspect : g is Grip.Top or Grip.Bottom ? r.Height : Math.Max(r.Width / aspect, r.Height));
        double w = h * aspect;
        double x = g is Grip.TopLeft or Grip.Left or Grip.BottomLeft ? r.Right - w : g is Grip.Top or Grip.Bottom ? r.X + (r.Width - w) / 2 : r.X;
        double y = g is Grip.TopLeft or Grip.Top or Grip.TopRight ? r.Bottom - h : g is Grip.Left or Grip.Right ? r.Y + (r.Height - h) / 2 : r.Y;
        return new Rect(x, y, w, h);
    }

    void EndGrip(Mark? m)
    {
        if (m == null) { RefreshUi(); return; }       // the crop frame
        if (grip == Grip.Turn)
        {
            if (moved && !(m == editing && editIsNew))
            {
                var (a0, o0) = turnFrom;
                double a1 = m.Angle;
                var o1 = m.Offset;
                Push(new Op(() => { m.SetAngle(a0); m.SetOffset(o0); }, () => { m.SetAngle(a1); m.SetOffset(o1); }));
            }
            m.MoveDone();
            RefreshUi();
            RefocusEditor();
            return;
        }
        if (moved && m is EmojiMark em && em.Frame is Rect box)       // the next one comes out this size
        {
            double size = Math.Clamp(box.Height * Z, 16, 512);
            if (EmojiArt.IsStamp(em.Emoji)) O.StampSize = size; else O.EmojiSize = size;
        }
        var before = gripBefore;
        gripBefore = null;
        if (moved && before != null && !(m == editing && editIsNew))   // a new text's size goes with it as one step
        {
            var after = m.SaveShape()!;
            Push(new Op(() => m.LoadShape(before), () => m.LoadShape(after)));
        }
        m.MoveDone();
        RefocusEditor();
        if (moved && m is CutMark { IsCapture: true }) CaptureMoved?.Invoke();
    }

    // ------------------------------------------------------------------ crop (the capture editor)

    void UpdateCrop()
    {
        if (cropArea is not Rect c)
        {
            cropShade.Visibility = cropFrame.Visibility = Visibility.Collapsed;
            return;
        }
        var all = new Rect(0, 0, Surface.ActualWidth, Surface.ActualHeight);
        var g = new GeometryGroup { FillRule = FillRule.EvenOdd };
        g.Children.Add(new RectangleGeometry(all));
        g.Children.Add(new RectangleGeometry(c));
        cropShade.Data = g;
        cropShade.Visibility = Visibility.Visible;
        Canvas.SetLeft(cropFrame, c.X);
        Canvas.SetTop(cropFrame, c.Y);
        cropFrame.Width = c.Width;
        cropFrame.Height = c.Height;
        cropFrame.StrokeThickness = 1.5 / Z;
        cropFrame.Visibility = Visibility.Visible;
    }

    void ApplyCrop()
    {
        if (cropArea is not Rect c || CropPicture == null) return;
        ClearCrop();
        CropPicture(c);
        SetTool(DrawTool.Select, false);
        Message?.Invoke($"Cropped to {Math.Round(c.Width)} × {Math.Round(c.Height)} (Ctrl+Z undoes it)", 1.6);
    }

    void CancelCrop()
    {
        ClearCrop();
        RefreshUi();
    }

    void ClearCrop()
    {
        if (cropArea == null) return;
        cropArea = null;
        UpdateSelBox();
    }

    public void DeleteSelected()
    {
        if (group.Count > 0)
        {
            var gone = group.Select(x => (m: x, i: layer.Children.IndexOf(x.Visual))).Where(x => x.i >= 0).OrderBy(x => x.i).ToList();
            foreach (var (x, _) in gone) Detach(x);
            Push(new Op(() => { foreach (var (x, i) in gone) Attach(x, i); }, () => { foreach (var (x, _) in gone) Detach(x); }));
            Select(null);
            Message?.Invoke($"Deleted {gone.Count} drawings (Ctrl+Z brings them back)", 1.6);
            return;
        }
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
        if (chrome.IsMouseOver) return;           // the Copy & Cut bar takes its own clicks
        ClosePopup();
        var p = e.GetPosition(Surface);
        if (editing != null)
        {
            if (drag != Drag.None) return;
            e.Handled = true;
            if (GripAt(p) is Grip eg) { BeginGrip(eg, p); return; }             // resizing the box (or aiming a bubble's tail)
            if (editing.Box.IsMouseOver) { e.Handled = false; return; }         // placing the caret or selecting text
            if (editing.Visual.IsMouseOver) { BeginMove(editing, p); return; }    // the ring around the text moves it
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
        if (GripAt(p) is Grip g) { BeginGrip(g, p); return; }
        switch (Tool)
        {
            case DrawTool.Select:
                var hit = HitTest(p);
                if ((Keyboard.Modifiers & (ModifierKeys.Shift | ModifierKeys.Control)) != 0)
                {
                    // Shift+click (or Ctrl+click) adds a drawing to the selection or takes it off; dragging from empty space adds those it touches.
                    if (hit == null) { Begin(Drag.Band); return; }
                    var now = group.Count > 0 ? group.ToList() : selected != null ? new List<Mark> { selected } : new List<Mark>();
                    if (!now.Remove(hit)) now.Add(hit);
                    SelectGroup(now);
                    if (group.Contains(hit)) BeginGroupMove(p);
                    else if (selected == hit) BeginMove(hit, p);
                    return;
                }
                if (hit != null && group.Contains(hit)) { BeginGroupMove(p); return; }
                Select(hit);
                if (hit is TextMark ht && e.ClickCount >= 2) { EditExisting(ht); return; }
                if (hit != null) BeginMove(hit, p);
                else Begin(Drag.Band);                  // a drag around drawings selects them all
                return;
            case DrawTool.CopyCut:
                if (HitTest(p, m => m is CutMark { IsCapture: false }) is CutMark pasted) { ClearArea(); Select(pasted); BeginMove(pasted, p); return; }
                Select(null);
                ClearArea();
                Begin(O.CopyShape switch { AreaShape.Ellipse => Drag.AreaEllipse, AreaShape.Freehand => Drag.AreaFree, _ => Drag.AreaRect });
                return;
            case DrawTool.Text:
            case DrawTool.Bubble:
                bool bubble = Tool == DrawTool.Bubble;
                if (HitTest(p, m => m is TextMark tm && tm.IsBubble == bubble) is TextMark t) { clickedText = t; BeginMove(t, p); return; }
                Select(null);
                Begin(bubble ? Drag.Bubble : Drag.TextBox);
                return;
            case DrawTool.Counter:
                if (HitTest(p, m => m is CounterMark) is CounterMark cm) { Select(cm); BeginMove(cm, p); return; }
                Select(null);
                var counter = new CounterMark(p, NextNumber(), NewLook(DrawTool.Counter));
                layer.Children.Add(counter.Visual);
                Record(counter);
                RefreshUi();
                return;
            case DrawTool.Emoji:
                if (HitTest(p, m => m is EmojiMark) is EmojiMark em) { Select(em); BeginMove(em, p); return; }
                Select(null);
                double h = (EmojiArt.IsStamp(O.Emoji) ? O.StampSize : O.EmojiSize) / Z, w = h * EmojiArt.Aspect(O.Emoji);
                var stamp = new EmojiMark(new Rect(p.X - w / 2, p.Y - h / 2, w, h), O.Emoji, NewLook(DrawTool.Emoji));
                layer.Children.Add(stamp.Visual);
                Record(stamp);
                Select(stamp);      // its corners resize it right away
                return;
            case DrawTool.Crop:
                if (cropArea is Rect ca && ca.Contains(p))
                {
                    if (e.ClickCount >= 2) { ApplyCrop(); return; }
                    cropFrom = ca;
                    Begin(Drag.CropMove);
                    return;
                }
                Begin(Drag.CropNew);
                return;
            case DrawTool.Cutout:
                if (HitTest(p, m => m is CutMark { IsCapture: false }) is CutMark c) { Select(c); BeginMove(c, p); return; }
                Select(null);
                Begin(O.CutFreehand ? Drag.CutFree : Drag.CutRect);
                return;
            case DrawTool.Eraser:
                Begin(Drag.Erase);
                EraseAt(p);
                return;
            case DrawTool.Pen:
            case DrawTool.Highlighter:
                Select(null);
                var pen = new ShapeMark(Tool, NewLook(Tool));
                pen.Points.Add(p);
                pen.Apply();
                layer.Children.Add(pen.Visual);
                dragMark = pen;
                Begin(Drag.Pen);
                return;
            default:
                // The drawing just made stays selected: dragging it moves it, its grab points resize it.
                if (selected is Mark s && s.Hit(p, Tol)) { BeginMove(s, p); return; }
                Select(null);
                Begin(Tool == DrawTool.Pixelate ? Drag.Pixel : Drag.Shape);
                return;
        }
    }

    void Begin(Drag d)
    {
        drag = d;
        Surface.CaptureMouse();
    }

    void BeginGroupMove(Point p)
    {
        groupFrom.Clear();
        foreach (var m in group) groupFrom.Add((m, m.Offset));
        downAt = p;
        moved = false;
        Begin(Drag.MoveGroup);
    }

    void BeginMove(Mark m, Point p)
    {
        if (m is CutMark { IsCapture: true } c) RaiseCapture(c);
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
            if (e.LeftButton != MouseButtonState.Released) return;
            if (editing != null) editing.Outer.Cursor = GripAt(p) is Grip g ? GripCursor(g) : Cursors.SizeAll;
            else Surface.Cursor = CursorAt(p);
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
            case Drag.Grip:
                MoveGrip(p);
                return;
            case Drag.TextBox:
            case Drag.Bubble:
                ShowPreview(new Rect(downAt, p));
                return;
            case Drag.CropNew:
                if (!moved && (p - downAt).Length * Z < 3) return;
                moved = true;
                var area = Snap(Clip(new Rect(downAt, p)));
                cropArea = area.IsEmpty ? null : area;
                UpdateSelBox();
                return;
            case Drag.CropMove:
                var v = p - downAt;
                double W = Surface.ActualWidth, H = Surface.ActualHeight;
                v.X = Math.Clamp(v.X, -cropFrom.X, W - cropFrom.Right);
                v.Y = Math.Clamp(v.Y, -cropFrom.Y, H - cropFrom.Bottom);
                cropArea = Snap(Rect.Offset(cropFrom, v));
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
            case Drag.AreaFree:
                TraceLasso(p);
                return;
            case Drag.Band:
                ShowPreview(new Rect(downAt, p));
                return;
            case Drag.MoveGroup:
                var gd = p - downAt;
                if (!moved && gd.Length * Z < 3) return;
                moved = true;
                foreach (var (gm, from) in groupFrom) gd = Keep(gm, from + gd) - from;     // pixelated areas stay on the picture
                foreach (var (gm, from) in groupFrom) gm.SetOffset(from + gd);
                UpdateSelBox();
                return;
            case Drag.AreaRect:
            case Drag.AreaEllipse:
                var aq = ShapePoints(DrawTool.Rectangle, downAt, p);
                ShowAreaPreview(new Rect(aq[0], aq[1]), drag == Drag.AreaEllipse);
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
                    // Kept as a step, not as where it ended up, so cropping (which moves everything) can't upset undo.
                    var step = m.Offset - dragFrom;
                    Push(new Op(() => { m.SetOffset(m.Offset - step); m.MoveDone(); }, () => { m.SetOffset(m.Offset + step); m.MoveDone(); }));
                    if (m is CutMark { IsCapture: true }) CaptureMoved?.Invoke();
                }
                else if (!moved && clickedText != null && editing == null) EditExisting(clickedText);
                clickedText = null;
                break;
            case Drag.Grip:
                EndGrip(m);
                break;
            case Drag.TextBox:
            case Drag.Bubble:
                HidePreview();
                StartText(downAt, p, d == Drag.Bubble);
                return;
            case Drag.CropNew:
            case Drag.CropMove:
                if (cropArea is Rect ca && (ca.Width * Z < 4 || ca.Height * Z < 4)) cropArea = null;
                UpdateSelBox();
                RefreshUi();
                return;
            case Drag.Pen:
                if (m is ShapeMark pen)
                {
                    if ((p - pen.Points[^1]).Length > 0.01) pen.Points.Add(p);
                    pen.Apply();
                    Record(pen);
                }
                break;
            case Drag.Shape:
                if (m != null)
                {
                    Record(m);
                    Select(m);
                }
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
                MakeCut(Rect.Empty, EndLasso());
                break;
            case Drag.Band:
                HidePreview();
                var band = new Rect(downAt, p);
                if (band.Width * Z < 4 && band.Height * Z < 4) break;
                var touched = Marks().Where(x => { var b = x.Bounds; return !b.IsEmpty && b.IntersectsWith(band); }).ToList();
                bool adding = (Keyboard.Modifiers & (ModifierKeys.Shift | ModifierKeys.Control)) != 0;
                var before = group.Count > 0 ? group.ToList() : selected != null ? new List<Mark> { selected } : new List<Mark>();
                SelectGroup(adding ? before.Concat(touched) : touched);
                if (group.Count > 1) Message?.Invoke($"{group.Count} drawings: drag one to move them all", 1.6);
                break;
            case Drag.MoveGroup:
                if (moved && groupFrom.Count > 0)
                {
                    var members = groupFrom.Select(x => x.m).ToList();
                    var step = members[0].Offset - groupFrom[0].from;
                    foreach (var gm in members) gm.MoveDone();
                    Push(new Op(() => { foreach (var gm in members) { gm.SetOffset(gm.Offset - step); gm.MoveDone(); } },
                                () => { foreach (var gm in members) { gm.SetOffset(gm.Offset + step); gm.MoveDone(); } }));
                    if (members.Any(x => x is CutMark { IsCapture: true })) CaptureMoved?.Invoke();
                }
                groupFrom.Clear();
                break;
            case Drag.AreaRect:
            case Drag.AreaEllipse:
                HidePreview();
                var eq = ShapePoints(DrawTool.Rectangle, downAt, p);
                var ar = Snap(Clip(new Rect(eq[0], eq[1])));
                if (ar.IsEmpty || ar.Width * Z < 4 || ar.Height * Z < 4) break;
                Geometry? eg = null;
                if (d == Drag.AreaEllipse)
                {
                    eg = new EllipseGeometry(new Rect(0, 0, ar.Width, ar.Height));
                    eg.Freeze();
                }
                SetArea(ar, eg);
                break;
            case Drag.AreaFree:
                if (Outline(EndLasso(),"Draw a loop around the part to copy or cut") is { } loop) SetArea(loop.Item1, loop.Item2);
                break;
        }
        UpdateSelBox();
    }

    Cursor CursorAt(Point p) => GripAt(p) is Grip g ? GripCursor(g) : Tool switch
    {
        DrawTool.Select => HitTest(p) != null ? Cursors.SizeAll : Cursors.Arrow,
        DrawTool.Text => HitTest(p, m => m is TextMark { IsBubble: false }) != null ? Cursors.SizeAll : Cursors.IBeam,
        DrawTool.Bubble => HitTest(p, m => m is TextMark { IsBubble: true }) != null ? Cursors.SizeAll : Cursors.Cross,
        DrawTool.Counter => HitTest(p, m => m is CounterMark) != null ? Cursors.SizeAll : Cursors.Cross,
        DrawTool.Cutout or DrawTool.CopyCut => HitTest(p, m => m is CutMark { IsCapture: false }) != null ? Cursors.SizeAll : Cursors.Cross,
        DrawTool.Crop => cropArea is Rect c && c.Contains(p) ? Cursors.SizeAll : Cursors.Cross,
        DrawTool.Eraser => HitTest(p, Erasable) != null ? Cursors.Hand : Cursors.Cross,
        DrawTool.Pen or DrawTool.Highlighter => Cursors.Cross,
        _ => selected?.Hit(p, Tol) == true ? Cursors.SizeAll : Cursors.Cross,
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

    void ShowPreview(Rect r) => ShowOutline(new RectangleGeometry(r), r.Width * Z >= 3 || r.Height * Z >= 3);

    /// <summary>The outline being dragged (from when it is a few pixels big), in a color that shows on the picture there.</summary>
    void ShowOutline(Geometry g, bool bigEnough = true)
    {
        if (dragInk.Visibility != Visibility.Visible && !bigEnough) return;
        dragHalo.Data = dragInk.Data = g;
        dragHalo.StrokeThickness = 3 / Z;
        dragInk.StrokeThickness = 1.5 / Z;
        dragHalo.Visibility = dragInk.Visibility = Visibility.Visible;
        ColorOutline();
    }

    void ColorOutline()
    {
        if (dragInk.Data is not Geometry g) return;
        bool blue = Reddish(g, default);
        dragInk.Stroke = blue ? BlueInk : RedInk;
        dragHalo.Fill = blue ? BlueTint : RedTint;
    }

    void HidePreview()
    {
        dragHalo.Visibility = dragInk.Visibility = Visibility.Collapsed;
        dragHalo.Data = dragInk.Data = null;
        lasso = null;
    }

    /// <summary>
    /// Most of the picture under an outline (relative to <paramref name="at"/>) is reddish, so blue shows on it better
    /// than red. Only the picture is looked at, not the drawings on it; false when there is no picture (the live screen).
    /// </summary>
    bool Reddish(Geometry g, Vector at)
    {
        var b = Backdrop?.Invoke();
        double W = Surface.ActualWidth, H = Surface.ActualHeight;
        if (b == null || W <= 0 || H <= 0) return false;
        if (!ReferenceEquals(b, thumbOf))
        {
            thumbOf = b;
            thumb = null;
            try
            {
                double k = Math.Min(1, 240.0 / Math.Max(1, Math.Max(b.PixelWidth, b.PixelHeight)));
                BitmapSource s = k < 1 ? new TransformedBitmap(b, new ScaleTransform(k, k)) : b;
                s = new FormatConvertedBitmap(s, PixelFormats.Bgra32, null, 0);
                thumbW = s.PixelWidth;
                thumbH = s.PixelHeight;
                var px = new byte[thumbW * thumbH * 4];
                s.CopyPixels(px, thumbW * 4, 0);
                thumb = px;
            }
            catch (Exception ex) { Log.Write("Outline color: " + ex.Message); }
        }
        if (thumb == null) return false;
        List<Point> samples;
        try { samples = Along(g, 32); }
        catch (Exception ex) { Log.Write("Outline color: " + ex.Message); return false; }
        int n = 0, red = 0, blue = 0;
        foreach (var along in samples)
        {
            var q = along + at;
            int x = (int)(q.X / W * thumbW), y = (int)(q.Y / H * thumbH);
            if (x < 0 || y < 0 || x > thumbW || y > thumbH) continue;
            int o = (Math.Min(y, thumbH - 1) * thumbW + Math.Min(x, thumbW - 1)) * 4;
            n++;
            if (Apart(thumb[o + 2], thumb[o + 1], thumb[o], OutlineRed)) red++;
            if (Apart(thumb[o + 2], thumb[o + 1], thumb[o], OutlineBlue)) blue++;
        }
        return n > 0 && blue - red > n / 6;
    }

    /// <summary>Points evenly along an outline: its start alone while it has no length (a loop just begun).</summary>
    static List<Point> Along(Geometry g, int count)
    {
        var line = new List<Point>();
        foreach (var f in g.GetFlattenedPathGeometry(0.5, ToleranceType.Absolute).Figures)
        {
            line.Add(f.StartPoint);
            foreach (var s in f.Segments)
                if (s is PolyLineSegment pl) line.AddRange(pl.Points);
                else if (s is LineSegment ls) line.Add(ls.Point);
            if (f.IsClosed) line.Add(f.StartPoint);
        }
        double total = 0;
        for (int i = 1; i < line.Count; i++) total += (line[i] - line[i - 1]).Length;
        if (total <= 0) return line.Take(1).ToList();
        var pts = new List<Point>(count);
        double step = total / count, next = 0, walked = 0;
        for (int i = 1; i < line.Count && pts.Count < count; i++)
        {
            double len = (line[i] - line[i - 1]).Length;
            while (len > 0 && next <= walked + len && pts.Count < count)
            {
                pts.Add(line[i - 1] + (line[i] - line[i - 1]) * ((next - walked) / len));
                next += step;
            }
            walked += len;
        }
        return pts;
    }

    static bool Apart(int r, int g, int b, Color c)
    {
        int dr = r - c.R, dg = g - c.G, db = b - c.B;
        return dr * dr + dg * dg + db * db > 140 * 140;
    }

    void EraseAt(Point p)
    {
        if (HitTest(p, Erasable) is Mark m) RemoveMark(m);
    }

    /// <summary>What the eraser takes: any drawing but a floating capture (Delete or the bin takes that, once selected),
    /// so erasing a line on a capture leaves the capture.</summary>
    static bool Erasable(Mark m) => m is not CutMark { IsCapture: true };

    void MakePixel(Rect r)
    {
        if (Pixelate == null || r.IsEmpty || r.Width * Z < 3 || r.Height * Z < 3) return;
        var pm = new PixelMark(r, NewLook(DrawTool.Pixelate), Pixelate);
        if (!pm.HasImage) return;
        layer.Children.Add(pm.Visual);
        Record(pm);
        Select(pm);
    }

    /// <summary>
    /// Pixelates several areas at once (hiding personal details): each is a pixelated area that can be moved, resized or
    /// deleted, and one Undo takes them all back. Returns how many were added.
    /// </summary>
    public int AddPixelAreas(IEnumerable<Rect> areas)
    {
        if (Pixelate == null) return 0;
        CommitText();
        var added = new List<(Mark m, int i)>();
        foreach (var r in areas)
        {
            if (r.IsEmpty || r.Width < 2 || r.Height < 2) continue;
            var pm = new PixelMark(r, NewLook(DrawTool.Pixelate), Pixelate);
            if (!pm.HasImage) continue;
            layer.Children.Add(pm.Visual);
            added.Add((pm, layer.Children.Count - 1));
        }
        if (added.Count == 0) return 0;
        Push(new Op(() => { foreach (var (m, _) in added) Detach(m); }, () => { foreach (var (m, i) in added) Attach(m, i); }));
        UpdateSelBox();
        RefreshUi();
        return added.Count;
    }

    /// <summary>
    /// A freehand loop as the whole pixels around it and the loop relative to their top-left, or null (saying
    /// <paramref name="tooSmall"/>) when it encloses next to nothing: a line or scribble would make an empty copy.
    /// </summary>
    (Rect, Geometry)? Outline(List<Point> outline, string tooSmall)
    {
        double size = 0;
        for (int i = 0; i < outline.Count; i++)
        {
            Point a = outline[i], b = outline[(i + 1) % outline.Count];
            size += a.X * b.Y - b.X * a.Y;
        }
        if (outline.Count < 3 || Math.Abs(size) / 2 * Z * Z < 150)
        {
            Message?.Invoke(tooSmall, 1.8);
            return null;
        }
        double x0 = outline.Min(q => q.X), y0 = outline.Min(q => q.Y), x1 = outline.Max(q => q.X), y1 = outline.Max(q => q.Y);
        var r = Clip(new Rect(x0, y0, x1 - x0, y1 - y0));
        if (r.IsEmpty) return null;
        var px = PixelRect(r, 1);
        r = Clip(new Rect(px.X, px.Y, px.Width, px.Height));
        if (r.IsEmpty) return null;
        var at = (Vector)r.TopLeft;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(outline[0] - at, true, true);
            c.PolyLineTo(outline.Skip(1).Select(q => q - at).ToList(), true, true);
        }
        g.Freeze();
        return (r, g);
    }

    void TraceLasso(Point p)
    {
        if (lasso == null)
        {
            var seg = new PolyLineSegment();
            var figure = new PathFigure { StartPoint = downAt, IsClosed = false, IsFilled = true };
            figure.Segments.Add(seg);
            var g = new PathGeometry();
            g.Figures.Add(figure);
            ShowOutline(g);
            lasso = seg;
        }
        var last = lasso.Points.Count > 0 ? lasso.Points[^1] : downAt;
        if ((p - last).Length * Z < 2) return;
        lasso.Points.Add(p);
        if (lasso.Points.Count % 8 == 0) ColorOutline();
    }

    /// <summary>The loop just drawn around a part (empty when there was none), and its outline goes.</summary>
    List<Point> EndLasso()
    {
        var pts = lasso == null ? new List<Point>() : new List<Point> { downAt };
        if (lasso != null) pts.AddRange(lasso.Points);
        HidePreview();
        return pts;
    }

    void MakeCut(Rect r, List<Point>? outline)
    {
        if (Crop == null) return;
        Geometry? shape = null;
        if (outline != null)
        {
            if (Outline(outline, "Draw a loop around the part you want to copy") is not { } loop) return;
            (r, shape) = loop;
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

    // ------------------------------------------------------------------ copy & cut, paste, and pictures dropped in

    void ShowAreaPreview(Rect r, bool ellipse) =>
        ShowOutline(ellipse ? new EllipseGeometry(r) : new RectangleGeometry(r), r.Width * Z >= 3 || r.Height * Z >= 3);

    void SetArea(Rect r, Geometry? shape)
    {
        area = r;
        areaShape = shape;
        areaCut = false;
        BuildAreaBar();
        UpdateArea();
        RefreshUi();
    }

    void ClearArea()
    {
        if (area == null && areaBar == null) return;
        area = null;
        areaShape = null;
        areaCut = false;
        UpdateArea();
    }

    /// <summary>The selected part's outline, and its bar beside it.</summary>
    void UpdateArea()
    {
        if (area is not Rect r)
        {
            areaOuter.Visibility = areaInner.Visibility = Visibility.Collapsed;
            if (areaBar != null) { chrome.Children.Remove(areaBar); areaBar = null; }
            return;
        }
        double z = Z;
        Geometry g = areaShape ?? new RectangleGeometry(new Rect(0, 0, r.Width, r.Height));
        areaInner.Stroke = Reddish(g, (Vector)r.TopLeft) ? BlueInk : RedInk;
        foreach (var (path, w) in new[] { (areaOuter, 3.0), (areaInner, 1.5) })
        {
            path.Data = g;
            path.StrokeThickness = w / z;
            Canvas.SetLeft(path, r.X);
            Canvas.SetTop(path, r.Y);
            path.Visibility = Visibility.Visible;
        }
        PlaceAreaBar();
    }

    /// <summary>The bar beside the selected part: Copy and Cut, then Paste once something was copied or cut.</summary>
    void BuildAreaBar()
    {
        if (areaBar != null) chrome.Children.Remove(areaBar);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        Border Button(string icon, string text, string tip, Action a)
        {
            var path = new Path
            {
                Data = Geometry.Parse(icon), Stroke = Brushes.White, StrokeThickness = 1.5, Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center,
                StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            };
            var label = Kit.Label(text, 13);
            label.Margin = new Thickness(6, 0, 2, 0);
            var b = Kit.Button(Kit.Row(path, label), tip, a);
            b.Padding = new Thickness(8, 0, 8, 0);
            return b;
        }
        if (!areaCut)
        {
            row.Children.Add(Button(Icons.Copy, "Copy", "Copy this part, with your drawing on it, to the clipboard (Ctrl+C)", () => CopyArea()));
            row.Children.Add(Button(Icons.Scissors, "Cut", "Cut it out: it goes on the clipboard and the picture is white there (Ctrl+X; Ctrl+Z undoes it)", () => CutArea()));
        }
        if (piece != null)
            row.Children.Add(Button(Icons.Paste, "Paste", "Put the part copied or cut back on the picture, as a piece you can drag anywhere (Ctrl+V)", () => Paste()));
        row.Children.Add(Kit.Separator());
        row.Children.Add(Kit.IconButton(Icons.Close, "Let go of this part (Esc)", () => { ClearArea(); RefreshUi(); }));
        areaBar = Kit.Bar(row, HorizontalAlignment.Left, VerticalAlignment.Top);
        areaBar.Padding = new Thickness(4, 3, 4, 3);
        chrome.Children.Add(areaBar);
    }

    /// <summary>Above the part, or below it when there's no room above, at the same size on screen at any zoom.</summary>
    void PlaceAreaBar()
    {
        if (areaBar == null || area is not Rect r) return;
        double z = Z;
        areaBar.LayoutTransform = new ScaleTransform(1 / z, 1 / z);
        areaBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double bw = areaBar.DesiredSize.Width, bh = areaBar.DesiredSize.Height, gap = 8 / z;
        double W = Surface.ActualWidth, H = Surface.ActualHeight;
        double y = r.Top - bh - gap >= 0 ? r.Top - bh - gap : r.Bottom + gap + bh <= H ? r.Bottom + gap : Math.Max(0, r.Top + gap);
        Canvas.SetLeft(areaBar, Math.Clamp(r.Left, 0, Math.Max(0, W - bw)));
        Canvas.SetTop(areaBar, y);
    }

    /// <summary>Copy (Ctrl+C): the selected part, with the drawings on it, goes on the clipboard. False when no part is selected.</summary>
    public bool CopyArea()
    {
        if (area is not Rect r || Snapshot == null) return false;
        if (areaCut) { Message?.Invoke("That part is cut out already: Paste puts it back", 1.8); return true; }
        var pic = Snapshot(r, areaShape);
        if (pic == null) return true;
        bool ok = Output.CopyPicture(pic);
        piece = new Piece { Picture = pic, At = r, Shape = areaShape, Clipboard = ok ? GetClipboardSequenceNumber() : 0 };
        BuildAreaBar();
        UpdateArea();
        Message?.Invoke(ok ? "Copied: paste it in another app, or Paste here for a copy you can move" : "The clipboard is busy, but Paste here still works", 2.2);
        return true;
    }

    /// <summary>
    /// Cut (Ctrl+X): the selected part goes on the clipboard and the picture is white there; drawings wholly inside it
    /// go too (they are in the part). With <paramref name="toClipboard"/> false (Delete) it is only made white.
    /// One Undo brings it all back. False when no part is selected.
    /// </summary>
    public bool CutArea(bool toClipboard = true)
    {
        if (area is not Rect r || Snapshot == null || ClearPicture == null) return false;
        if (areaCut) return true;
        var shape = areaShape;
        var pic = toClipboard ? Snapshot(r, shape) : null;
        if (toClipboard && pic == null) return true;
        bool floated = Captures().Count > 0;
        if (ClearPicture(r, shape) is not { } cleared) return true;      // (floating captures become part of the picture first)
        var (undoPicture, redoPicture) = cleared;
        var inside = new List<(Mark m, int i)>();
        for (int i = 0; i < layer.Children.Count; i++)
            if (layer.Children[i] is FrameworkElement { Tag: Mark m } && m is not CutMark { IsCapture: true } && Inside(m, r, shape)) inside.Add((m, i));
        foreach (var (m, _) in inside) Detach(m);
        Push(new Op(() => { undoPicture(); foreach (var (m, i) in inside) Attach(m, i); }, () => { redoPicture(); foreach (var (m, _) in inside) Detach(m); }));
        if (pic != null)
        {
            bool ok = Output.CopyPicture(pic);
            piece = new Piece { Picture = pic, At = r, Shape = shape, WasCut = true, Clipboard = ok ? GetClipboardSequenceNumber() : 0 };
        }
        areaCut = true;
        BuildAreaBar();
        UpdateArea();
        RefreshUi();
        Message?.Invoke((pic != null ? "Cut out (Ctrl+Z undoes it). Paste puts it back as a piece you can drag anywhere." : "Made white (Ctrl+Z undoes it)") +
                        (floated && Captures().Count == 0 ? "  The captures are part of the picture now (Ctrl+Z twice floats them again)." : ""), floated ? 3.6 : 2.6);
        return true;
    }

    /// <summary>A drawing wholly inside an area (and its outline, relative to the area's top-left).</summary>
    static bool Inside(Mark m, Rect r, Geometry? shape)
    {
        var b = m.Bounds;
        if (b.IsEmpty || !r.Contains(b)) return false;
        if (shape == null) return true;
        var at = (Vector)r.TopLeft;
        return new[] { b.TopLeft, b.TopRight, b.BottomLeft, b.BottomRight }.All(q => shape.FillContains(q - at));
    }

    /// <summary>
    /// Paste (Ctrl+V): the part Copy &amp; Cut copied or cut last (a cut part where it was, a copy a little aside), or a
    /// picture copied in another app (in the middle of what shows), as a piece to drag where it goes. False when there
    /// is nothing to paste.
    /// </summary>
    public bool Paste()
    {
        EndEdit();
        ClearCrop();
        if (piece is Piece pc && (pc.Clipboard == 0 || pc.Clipboard == GetClipboardSequenceNumber()))
        {
            var at = pc.At;
            int steps = pc.Pasted + (pc.WasCut ? 0 : 1);
            double d = 16 / Z * steps;
            at.X = Math.Max(0, Math.Min(at.X + d, Surface.ActualWidth - at.Width));
            at.Y = Math.Max(0, Math.Min(at.Y + d, Surface.ActualHeight - at.Height));
            pc.Pasted++;
            ClearArea();
            PlacePiece(pc.Picture, at, pc.Shape);
            Message?.Invoke("Pasted: drag it where you want it. Border and Shadow are in the row above.", 2.2);
            return true;
        }
        var pics = Joiner.FromClipboard();
        if (pics.Count == 0) return false;
        var c = ViewCenter?.Invoke() ?? new Point(Surface.ActualWidth / 2, Surface.ActualHeight / 2);
        foreach (var pic in pics)
        {
            AddPicture(pic, c);
            c.Offset(20 / Z, 20 / Z);
        }
        return true;
    }

    /// <summary>
    /// A picture added on top (dropped in, or pasted from another app): centered at <paramref name="center"/>, made
    /// smaller if it is bigger than most of the picture, as a piece to move, resize, give a border or a shadow.
    /// </summary>
    public void AddPicture(BitmapSource pic, Point center)
    {
        EndEdit();
        ClearCrop();
        ClearArea();
        double W = Math.Max(1, Surface.ActualWidth), H = Math.Max(1, Surface.ActualHeight);
        double k = Math.Min(1, Math.Min(W * 0.8 / pic.PixelWidth, H * 0.8 / pic.PixelHeight));
        double w = Math.Max(1, pic.PixelWidth * k), h = Math.Max(1, pic.PixelHeight * k);
        var r = new Rect(Math.Clamp(center.X - w / 2, 0, Math.Max(0, W - w)), Math.Clamp(center.Y - h / 2, 0, Math.Max(0, H - h)), w, h);
        PlacePiece(pic, r, null);
        Message?.Invoke((k < 1 ? $"Added at {k * 100:0}% to fit. " : "Added. ") + "Drag it where you want it, or its corners to resize it.", 2.4);
    }

    void PlacePiece(BitmapSource pic, Rect r, Geometry? shape)
    {
        var cm = new CutMark(r, pic, shape, NewLook(DrawTool.Cutout));
        layer.Children.Add(cm.Visual);
        Record(cm);
        if (Tool is not (DrawTool.Select or DrawTool.Cutout or DrawTool.CopyCut)) SetTool(DrawTool.Select, false);
        Select(cm);
    }

    /// <summary>Hides the selection frames and the bar while the host makes a picture of the drawings.</summary>
    public IDisposable Quiet()
    {
        overlay.Visibility = chrome.Visibility = Visibility.Hidden;
        return new Restore(() => overlay.Visibility = chrome.Visibility = Visibility.Visible);
    }

    sealed class Restore(Action done) : IDisposable
    {
        public void Dispose() => done();
    }

    // ------------------------------------------------------------------ text

    /// <summary>
    /// A new text (or bubble) from a press at <paramref name="a"/> let go at <paramref name="b"/>: a box that size when
    /// dragged, else a text that grows as it is typed (or a bubble of a usual size).
    /// </summary>
    void StartText(Point a, Point b, bool bubble)
    {
        var look = NewLook(bubble ? DrawTool.Bubble : DrawTool.Text);
        var r = new Rect(a, b);
        bool dragged = r.Width * Z >= 12 && r.Height * Z >= 8;
        TextMark t;
        if (bubble)
        {
            double u = look.Unit;
            if (!dragged) r = new Rect(a.X, a.Y, Math.Max(180 * u, look.FontSize * 9), Math.Max(56 * u, look.FontSize * 3.2));
            r.Width = Math.Max(r.Width, look.FontSize * 2.5);
            r.Height = Math.Max(r.Height, look.FontSize * 2.2);
            t = new TextMark(look, r, true);
        }
        else if (dragged) t = new TextMark(look, new Rect(r.X, r.Y, Math.Max(r.Width, look.FontSize * 2), r.Height), false);
        else t = new TextMark(look, new Point(a.X, a.Y - look.FontSize * 0.7));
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
        ClearCrop();
        ClearArea();
        if (selected != null || group.Count > 0) Select(null);
    }

    /// <summary>The last change made (null: none); hosts compare it to tell whether there is anything unsaved.</summary>
    public object? LastChange => undo.TryPeek(out var op) ? op : null;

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
        group.Remove(m);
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
        Changed?.Invoke();
    }

    /// <summary>A change the host made (to the picture, say) that Undo and Redo take back and do again.</summary>
    public void PushOp(Action undoIt, Action redoIt)
    {
        Push(new Op(undoIt, redoIt));
        UpdateSelBox();
        RefreshUi();
    }

    /// <summary>Moves every drawing (cropping the picture moves what is on it).</summary>
    public void ShiftAll(Vector by)
    {
        foreach (var m in Marks()) m.SetOffset(m.Offset + by);
        Refresh();
    }

    // ------------------------------------------------------------------ floating captures (the editor's Add capture)

    /// <summary>The captures laid out on the canvas, the bottom one first.</summary>
    public List<CutMark> Captures() => Marks().OfType<CutMark>().Where(c => c.IsCapture).ToList();

    /// <summary>A capture as a picture of its own at <paramref name="at"/>, not on the canvas yet (see <see cref="AddCapture"/>).</summary>
    public CutMark NewCapture(BitmapSource pic, Rect at)
    {
        var look = NewLook(DrawTool.Cutout);
        look.Border = look.Shadow = false;
        return new CutMark(at, pic, null, look) { IsCapture = true };
    }

    /// <summary>
    /// Puts a capture on the canvas, at <paramref name="index"/> in the drawing order or over the other captures (always
    /// under the drawings). No undo step: the host makes one.
    /// </summary>
    public void AddCapture(CutMark c, int index = -1)
    {
        if (layer.Children.Contains(c.Visual)) return;
        int top = Marks().Count(x => x is CutMark { IsCapture: true });
        layer.Children.Insert(index >= 0 ? Math.Min(index, layer.Children.Count) : top, c.Visual);
        c.MoveDone();
        UpdateSelBox();
    }

    /// <summary>Takes a capture off the canvas and says where it was in the drawing order. No undo step.</summary>
    public int RemoveCapture(CutMark c)
    {
        int i = layer.Children.IndexOf(c.Visual);
        if (i >= 0) Detach(c);
        UpdateSelBox();
        return i;
    }

    /// <summary>Redraws the pixelated areas (what is under them changed: a capture moved).</summary>
    public void RefreshPixels()
    {
        foreach (var m in Marks()) if (m is PixelMark) m.MoveDone();
    }

    /// <summary>Selects a drawing (a capture just added, say).</summary>
    public void SelectOnly(Mark m) => Select(m);

    /// <summary>The selected drawing (one only), to select again after the host changed the canvas.</summary>
    public Mark? SelectedMark => group.Count > 0 ? null : selected;

    /// <summary>The capture pressed comes over the other captures (still under the drawings).</summary>
    void RaiseCapture(CutMark c)
    {
        int top = Marks().Count(x => x is CutMark { IsCapture: true }) - 1;
        int i = layer.Children.IndexOf(c.Visual);
        if (i < 0 || i >= top) return;
        layer.Children.RemoveAt(i);
        layer.Children.Insert(top, c.Visual);
    }

    /// <summary>Where everything on the canvas is: the captures (and their shadows) and the drawings.</summary>
    public Rect ContentBounds()
    {
        var box = Rect.Empty;
        foreach (var m in Marks())
        {
            var b = m.Bounds;
            if (b.IsEmpty) continue;
            if (m is CutMark { Look.Shadow: true }) b.Inflate(18 * m.Look.Unit, 18 * m.Look.Unit);
            box.Union(b);
        }
        return box;
    }

    /// <summary>Hides everything but the captures (the selection, the bar, the drawings) while the host makes a picture of them.</summary>
    public IDisposable OnlyCaptures()
    {
        var hidden = new List<UIElement> { overlay, chrome };
        foreach (var m in Marks()) if (m is not CutMark { IsCapture: true }) hidden.Add(m.Visual);
        var was = hidden.Select(h => h.Visibility).ToList();
        foreach (var h in hidden) h.Visibility = Visibility.Hidden;
        return new Restore(() => { for (int i = 0; i < hidden.Count; i++) hidden[i].Visibility = was[i]; });
    }

    /// <summary>Takes every drawing off (the host flattened them into the picture); <see cref="PutBack"/> undoes it.</summary>
    public IReadOnlyList<Mark> TakeAll()
    {
        CommitText();
        var all = Marks();
        baked = Math.Max(baked, all.OfType<CounterMark>().Select(c => c.Number).DefaultIfEmpty(0).Max());
        layer.Children.Clear();
        UpdateSelBox();
        return all;
    }

    public void PutBack(IReadOnlyList<Mark> all)
    {
        layer.Children.Clear();
        foreach (var m in all) layer.Children.Add(m.Visual);
        Refresh();
    }

    /// <summary>Redraws what shows the picture under it (pixelated areas), after the picture changed.</summary>
    public void Refresh()
    {
        foreach (var m in Marks()) m.MoveDone();
        UpdateSelBox();
    }

    List<Mark> Marks() => layer.Children.OfType<FrameworkElement>().Select(v => v.Tag).OfType<Mark>().ToList();

    public void Undo()
    {
        ClosePopup();
        EndEdit();
        ClearCrop();
        ClearArea();
        if (undo.Count == 0) return;
        var op = undo.Pop();
        op.Undo();
        redo.Push(op);
        UpdateSelBox();
        RefreshUi();
        Changed?.Invoke();
    }

    public void Redo()
    {
        ClosePopup();
        EndEdit();
        ClearCrop();
        ClearArea();
        if (redo.Count == 0) return;
        var op = redo.Pop();
        op.Redo();
        undo.Push(op);
        UpdateSelBox();
        RefreshUi();
        Changed?.Invoke();
    }

    public void ClearAll()
    {
        ClosePopup();
        EndEdit();
        selected = null;
        group.Clear();
        if (!HasDrawings) { RefreshUi(); return; }
        var all = layer.Children.OfType<FrameworkElement>().Select(v => v.Tag).OfType<Mark>().ToList();
        layer.Children.Clear();
        Push(new Op(() => { for (int i = 0; i < all.Count; i++) Attach(all[i], i); }, () => { foreach (var m in all) Detach(m); }));
        UpdateSelBox();
        RefreshUi();
        Message?.Invoke("Drawings cleared (Ctrl+Z brings them back)", 1.4);
    }
}
