using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ReadyZoom;

/// <summary>The look of the dark floating toolbars used by still zoom, draw on screen and the editors.</summary>
internal static class Kit
{
    public static readonly Brush BarBrush = Frozen(new SolidColorBrush(Color.FromArgb(0xEB, 0x1C, 0x1C, 0x21)));
    public static readonly Brush EdgeBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)));
    public static readonly Brush HoverBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x2A, 0xFF, 0xFF, 0xFF)));
    public static readonly Brush SelectedBrush = Frozen(new SolidColorBrush(Color.FromArgb(0xB0, 0x2F, 0x6F, 0xE0)));
    public static readonly Brush DimText = Frozen(new SolidColorBrush(Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF)));
    public static readonly FontFamily Glyphs = new("Segoe Fluent Icons, Segoe MDL2 Assets");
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

    public static Border Button(UIElement child, string tip, Action click, Action? rightClick = null)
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
}

/// <summary>
/// Drawing on top of a picture or the screen: pen, highlighter, line, arrow, rectangle, ellipse, text, pixelate and
/// eraser, eight colors, thickness, and undo/redo. Shared by still zoom, draw on screen and the capture editor.
/// Ink coordinates are whatever the host's picture uses; <see cref="Zoom"/> tells how many screen units one ink unit
/// covers, so lines keep the same on-screen thickness at any zoom.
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

    public InkCanvas Ink { get; } = new() { Background = Brushes.Transparent, UseCustomCursor = true, Cursor = Cursors.Cross };
    /// <summary>Screen units per ink unit (the zoom level).</summary>
    public Func<double> Zoom { get; set; } = () => 1;
    /// <summary>Makes a pixelated copy of the picture under a rectangle (ink units). The pixelate tool only shows when set.</summary>
    public Func<Rect, ImageSource?>? Pixelate { get; set; }
    public Action<string, double>? Message { get; set; }
    /// <summary>Called when the user starts drawing (still zoom uses it to stop panning).</summary>
    public Action? DrawingStarted { get; set; }

    public DrawTool Tool { get; private set; }
    public Color Color { get; private set; }
    public double Size { get; private set; }
    public bool IsTyping => editing != null;
    public bool HasDrawings => Ink.Strokes.Count > 0 || Ink.Children.Count > 0;

    readonly Dictionary<DrawTool, Border> toolButtons = new();
    readonly List<Border> swatches = new();
    Ellipse? sizeDot;
    Point? dragStart;
    Stroke? shapeStroke;
    Rectangle? pixelPreview;
    TextBox? editing;
    double attributesZoom = -1;

    sealed record Op(StrokeCollection AddedStrokes, StrokeCollection RemovedStrokes, UIElement[] AddedElements, UIElement[] RemovedElements);
    readonly Stack<Op> undo = new(), redo = new();
    bool replaying;

    public Annotator(DrawTool tool, Color color, double size)
    {
        Tool = tool is DrawTool.Eraser or DrawTool.Pixelate ? DrawTool.Pen : tool;
        Color = color;
        Size = Math.Clamp(size, 1, 40);
        Ink.Strokes.StrokesChanged += OnStrokesChanged;
        Ink.PreviewMouseLeftButtonDown += OnDown;
        Ink.PreviewMouseMove += OnMove;
        Ink.PreviewMouseLeftButtonUp += OnUp;
        Ink.PreviewStylusDown += (_, _) => { if (editing == null) { DrawingStarted?.Invoke(); RefreshAttributes(); } };
        SetTool(Tool, false);
    }

    /// <summary>A blocky copy of part of a picture, for the pixelate tool (shown stretched with nearest-neighbour).</summary>
    public static ImageSource? PixelatedCopy(System.Windows.Media.Imaging.BitmapSource src, Int32Rect r)
    {
        r.X = Math.Clamp(r.X, 0, src.PixelWidth - 1); r.Y = Math.Clamp(r.Y, 0, src.PixelHeight - 1);
        r.Width = Math.Clamp(r.Width, 1, src.PixelWidth - r.X); r.Height = Math.Clamp(r.Height, 1, src.PixelHeight - r.Y);
        double block = Math.Clamp(Math.Min(r.Width, r.Height) / 6.0, 6, 14);
        var crop = new System.Windows.Media.Imaging.CroppedBitmap(src, r);
        var small = new System.Windows.Media.Imaging.TransformedBitmap(crop, new ScaleTransform(1 / block, 1 / block));
        small.Freeze();
        return small;
    }

    public static Color ParseColor(string s)
    {
        try { return (Color)ColorConverter.ConvertFromString(s); }
        catch { return Palette[0]; }
    }

    // ------------------------------------------------------------------ toolbar

    /// <summary>Adds the tool, color, thickness and undo buttons to a toolbar row.</summary>
    public void AddTools(Panel row)
    {
        var tools = new List<(DrawTool t, string icon, string tip)>
        {
            (DrawTool.Pen, Icons.Pen, "Pen (P)"), (DrawTool.Highlighter, Icons.Highlighter, "Highlighter (H)"),
            (DrawTool.Line, Icons.Line, "Line (L)"), (DrawTool.Arrow, Icons.Arrow, "Arrow (A)"),
            (DrawTool.Rectangle, Icons.Rectangle, "Rectangle (R)"), (DrawTool.Ellipse, Icons.Ellipse, "Ellipse (O)"),
            (DrawTool.Text, Icons.Text, "Text: click where it goes, Enter to finish (T)"),
        };
        if (Pixelate != null) tools.Add((DrawTool.Pixelate, Icons.Pixelate, "Pixelate: drag over anything private (X)"));
        tools.Add((DrawTool.Eraser, Icons.Eraser, "Eraser: click a drawing to remove it (E)"));
        foreach (var (t, icon, tip) in tools)
        {
            var b = Kit.IconButton(icon, tip, () => SetTool(t, false));
            toolButtons[t] = b;
            row.Children.Add(b);
        }
        row.Children.Add(Kit.Separator());
        for (int i = 0; i < Palette.Length; i++)
        {
            var c = Palette[i];
            var sw = new Border
            {
                Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(c),
                BorderBrush = Kit.EdgeBrush, BorderThickness = new Thickness(2), Margin = new Thickness(3, 0, 3, 0),
                ToolTip = $"{PaletteNames[i]} ({i + 1})", Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center,
            };
            sw.MouseLeftButtonDown += (_, e) => e.Handled = true;
            sw.MouseLeftButtonUp += (_, e) => { e.Handled = true; SetColor(c, false); };
            swatches.Add(sw);
            row.Children.Add(sw);
        }
        row.Children.Add(Kit.Separator());
        sizeDot = new Ellipse { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(Kit.Button(sizeDot, "Thickness: click for thicker, right-click for thinner ([ and ])",
            () => SizeStep(Size >= Sizes[^1] ? -Sizes.Length : 1), () => SizeStep(-1)));
        row.Children.Add(Kit.Separator());
        row.Children.Add(Kit.IconButton(Icons.Undo, "Undo (Ctrl+Z)", Undo));
        row.Children.Add(Kit.IconButton(Icons.Redo, "Redo (Ctrl+Y)", Redo));
        row.Children.Add(Kit.IconButton(Icons.Trash, "Erase all drawings (Delete)", ClearAll));
        SetTool(Tool, false);
        SetColor(Color, false);
        UpdateSizeDot();
    }

    // ------------------------------------------------------------------ keys

    /// <summary>Tool, color, thickness and undo keys. Returns true when the key was used.</summary>
    public bool HandleKey(Key key, ModifierKeys mods)
    {
        if (IsTyping) return false;
        bool ctrl = (mods & ModifierKeys.Control) != 0, shift = (mods & ModifierKeys.Shift) != 0;
        if ((mods & ModifierKeys.Alt) != 0) return false;
        switch (key)
        {
            case Key.Z when ctrl: if (shift) Redo(); else Undo(); return true;
            case Key.Y when ctrl: Redo(); return true;
            case Key.Delete: case Key.Back: ClearAll(); return true;
            case Key.OemOpenBrackets: SizeStep(-1); return true;
            case Key.OemCloseBrackets: SizeStep(1); return true;
            case >= Key.D1 and <= Key.D8 when !ctrl: SetColor(Palette[key - Key.D1]); return true;
            case >= Key.NumPad1 and <= Key.NumPad8 when !ctrl: SetColor(Palette[key - Key.NumPad1]); return true;
        }
        if (ctrl) return false;
        DrawTool? t = key switch
        {
            Key.P => DrawTool.Pen, Key.H => DrawTool.Highlighter, Key.L => DrawTool.Line, Key.A => DrawTool.Arrow,
            Key.R => DrawTool.Rectangle, Key.O => DrawTool.Ellipse, Key.T => DrawTool.Text, Key.E => DrawTool.Eraser,
            Key.X when Pixelate != null => DrawTool.Pixelate, _ => null,
        };
        if (t == null) return false;
        SetTool(t.Value);
        return true;
    }

    // ------------------------------------------------------------------ tools, colors, sizes

    public void SetTool(DrawTool t, bool announce = true)
    {
        CommitText();
        if (t == DrawTool.Pixelate && Pixelate == null) t = DrawTool.Pen;
        Tool = t;
        Ink.EditingMode = t switch
        {
            DrawTool.Pen or DrawTool.Highlighter => InkCanvasEditingMode.Ink,
            DrawTool.Eraser => InkCanvasEditingMode.EraseByStroke,
            _ => InkCanvasEditingMode.None,
        };
        Ink.Cursor = t == DrawTool.Text ? Cursors.IBeam : Cursors.Cross;
        RefreshAttributes();
        foreach (var kv in toolButtons) Kit.SetSelected(kv.Value, kv.Key == t);
        if (announce) Message?.Invoke(t.ToString(), 0.9);
    }

    public void SetColor(Color c, bool announce = true)
    {
        Color = c;
        RefreshAttributes();
        for (int i = 0; i < swatches.Count; i++) swatches[i].BorderBrush = Palette[i] == c ? Brushes.White : Kit.EdgeBrush;
        if (sizeDot != null) sizeDot.Fill = new SolidColorBrush(c);
        if (editing != null) editing.Foreground = new SolidColorBrush(c);
        if (announce)
        {
            int i = Array.IndexOf(Palette, c);
            Message?.Invoke(i >= 0 ? PaletteNames[i] : c.ToString(), 0.9);
        }
        if (Tool is DrawTool.Eraser or DrawTool.Pixelate) SetTool(DrawTool.Pen, false);
    }

    public void SizeStep(int dir)
    {
        int i = Array.FindIndex(Sizes, s => s >= Size - 0.01);
        if (i < 0) i = Sizes.Length - 1;
        Size = Sizes[Math.Clamp(i + dir, 0, Sizes.Length - 1)];
        RefreshAttributes();
        UpdateSizeDot();
        Message?.Invoke($"Thickness {Size:0}", 0.9);
    }

    void UpdateSizeDot()
    {
        if (sizeDot == null) return;
        sizeDot.Width = sizeDot.Height = Math.Clamp(Size, 2, 20);
        sizeDot.Fill = new SolidColorBrush(Color);
    }

    double Z => Math.Max(Zoom(), 0.01);

    DrawingAttributes MakeAttributes()
    {
        double w = Size / Z;
        var da = new DrawingAttributes
        {
            Color = Color, Width = w, Height = w, FitToCurve = Tool == DrawTool.Pen, IgnorePressure = true, StylusTip = StylusTip.Ellipse,
        };
        if (Tool == DrawTool.Highlighter)
        {
            da.IsHighlighter = true;
            da.StylusTip = StylusTip.Rectangle;
            da.Width = w * 1.6;
            da.Height = w * 5;
        }
        return da;
    }

    /// <summary>Call when the zoom changes, so the next stroke has the right on-screen thickness.</summary>
    public void RefreshAttributes()
    {
        if (Mouse.LeftButton == MouseButtonState.Pressed && Ink.IsMouseCaptured) return;
        Ink.DefaultDrawingAttributes = MakeAttributes();
        attributesZoom = Z;
    }

    public void ZoomChanged()
    {
        if (Math.Abs(Z - attributesZoom) > attributesZoom * 0.01 && Mouse.LeftButton == MouseButtonState.Released) RefreshAttributes();
    }

    // ------------------------------------------------------------------ mouse

    void OnDown(object sender, MouseButtonEventArgs e)
    {
        var p = e.GetPosition(Ink);
        if (editing != null)
        {
            // Clicking outside the text being typed finishes it.
            if (!editing.IsMouseOver) { CommitText(); e.Handled = true; }
            return;
        }
        DrawingStarted?.Invoke();
        switch (Tool)
        {
            case DrawTool.Pen or DrawTool.Highlighter:
                RefreshAttributes();
                return;
            case DrawTool.Eraser:
                var hit = Ink.Children.OfType<UIElement>().Reverse().FirstOrDefault(el => Bounds(el).Contains(p));
                if (hit != null)
                {
                    Ink.Children.Remove(hit);
                    Push(new Op(new(), new(), Array.Empty<UIElement>(), new[] { hit }));
                    e.Handled = true;
                }
                return;
            case DrawTool.Text:
                StartText(p);
                e.Handled = true;
                return;
            default:
                dragStart = p;
                shapeStroke = null;
                Ink.CaptureMouse();
                e.Handled = true;
                return;
        }
    }

    void OnMove(object sender, MouseEventArgs e)
    {
        if (dragStart is not Point a) return;
        var b = e.GetPosition(Ink);
        e.Handled = true;
        if (Tool == DrawTool.Pixelate)
        {
            var r = new Rect(a, b);
            if (pixelPreview == null)
            {
                if ((b - a).Length * Z < 3) return;
                pixelPreview = new Rectangle
                {
                    Stroke = Brushes.White, StrokeThickness = 1.5 / Z, StrokeDashArray = new DoubleCollection { 4, 3 },
                    Fill = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), IsHitTestVisible = false,
                };
                Ink.Children.Add(pixelPreview);
            }
            InkCanvas.SetLeft(pixelPreview, r.X); InkCanvas.SetTop(pixelPreview, r.Y);
            pixelPreview.Width = r.Width; pixelPreview.Height = r.Height;
            return;
        }
        if (shapeStroke == null)
        {
            if ((b - a).Length * Z < 3) return;
            var da = MakeAttributes();
            da.FitToCurve = false;
            shapeStroke = new Stroke(ShapePoints(a, b), da);
            Ink.Strokes.Add(shapeStroke);
        }
        else shapeStroke.StylusPoints = ShapePoints(a, b);
    }

    void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (dragStart is not Point a) return;
        dragStart = null;
        shapeStroke = null;
        Ink.ReleaseMouseCapture();
        e.Handled = true;
        if (pixelPreview != null)
        {
            Ink.Children.Remove(pixelPreview);
            pixelPreview = null;
            var r = new Rect(a, e.GetPosition(Ink));
            var src = r.Width > 1 && r.Height > 1 ? Pixelate?.Invoke(r) : null;
            if (src != null)
            {
                var img = new Image { Source = src, Width = r.Width, Height = r.Height, Stretch = Stretch.Fill, IsHitTestVisible = false };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.NearestNeighbor);
                InkCanvas.SetLeft(img, r.X); InkCanvas.SetTop(img, r.Y);
                AddElement(img);
            }
        }
    }

    static Rect Bounds(UIElement el)
    {
        double x = InkCanvas.GetLeft(el), y = InkCanvas.GetTop(el);
        var fe = el as FrameworkElement;
        return new Rect(double.IsNaN(x) ? 0 : x, double.IsNaN(y) ? 0 : y, fe?.ActualWidth ?? 0, fe?.ActualHeight ?? 0);
    }

    StylusPointCollection ShapePoints(Point a, Point b)
    {
        bool constrain = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        var pts = new List<Point>();
        switch (Tool)
        {
            case DrawTool.Line:
            case DrawTool.Arrow:
                if (constrain)
                {
                    double ang = Math.Round(Math.Atan2(b.Y - a.Y, b.X - a.X) / (Math.PI / 4)) * (Math.PI / 4), len = (b - a).Length;
                    b = new Point(a.X + Math.Cos(ang) * len, a.Y + Math.Sin(ang) * len);
                }
                pts.Add(a); pts.Add(b);
                if (Tool == DrawTool.Arrow)
                {
                    double ang = Math.Atan2(b.Y - a.Y, b.X - a.X);
                    double head = Math.Max(14, Size * 3.2) / Z;
                    head = Math.Min(head, Math.Max((b - a).Length * 0.6, 4 / Z));
                    pts.Add(new Point(b.X - head * Math.Cos(ang - 0.5), b.Y - head * Math.Sin(ang - 0.5)));
                    pts.Add(b);
                    pts.Add(new Point(b.X - head * Math.Cos(ang + 0.5), b.Y - head * Math.Sin(ang + 0.5)));
                }
                break;
            default:
                if (constrain)
                {
                    double d = Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
                    b = new Point(a.X + Math.Sign(b.X - a.X + 1e-9) * d, a.Y + Math.Sign(b.Y - a.Y + 1e-9) * d);
                }
                if (Tool == DrawTool.Rectangle)
                {
                    pts.Add(a); pts.Add(new Point(b.X, a.Y)); pts.Add(b); pts.Add(new Point(a.X, b.Y)); pts.Add(a);
                }
                else
                {
                    double cx = (a.X + b.X) / 2, cy = (a.Y + b.Y) / 2, rx = Math.Abs(b.X - a.X) / 2, ry = Math.Abs(b.Y - a.Y) / 2;
                    for (int i = 0; i <= 96; i++)
                    {
                        double t = i / 96.0 * Math.PI * 2;
                        pts.Add(new Point(cx + rx * Math.Cos(t), cy + ry * Math.Sin(t)));
                    }
                }
                break;
        }
        return new StylusPointCollection(pts.Select(p => new StylusPoint(p.X, p.Y)));
    }

    // ------------------------------------------------------------------ text

    void StartText(Point p)
    {
        double font = Math.Max(14, 10 + Size * 2.4) / Z;
        var tb = new TextBox
        {
            FontSize = font, Foreground = new SolidColorBrush(Color), CaretBrush = new SolidColorBrush(Color),
            Background = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)), BorderBrush = new SolidColorBrush(Color.FromArgb(0xA0, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1 / Z), Padding = new Thickness(0), MinWidth = font * 2, AcceptsReturn = true,
            FontFamily = new FontFamily("Segoe UI"), FontWeight = FontWeights.SemiBold,
        };
        InkCanvas.SetLeft(tb, p.X);
        InkCanvas.SetTop(tb, p.Y - font * 0.7);
        tb.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape || (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0))
            {
                e.Handled = true;
                CommitText();
            }
        };
        tb.LostKeyboardFocus += (_, _) => tb.Dispatcher.BeginInvoke(CommitText);
        Ink.Children.Add(tb);
        editing = tb;
        tb.Dispatcher.BeginInvoke(() => { tb.Focus(); Keyboard.Focus(tb); }, System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>Turns the text being typed into a finished label (or drops it when empty).</summary>
    public void CommitText()
    {
        var tb = editing;
        if (tb == null) return;
        editing = null;
        Ink.Children.Remove(tb);
        if (string.IsNullOrWhiteSpace(tb.Text)) return;
        var label = new TextBlock
        {
            Text = tb.Text.TrimEnd(), FontSize = tb.FontSize, Foreground = tb.Foreground, FontFamily = tb.FontFamily,
            FontWeight = tb.FontWeight, IsHitTestVisible = false,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 3 / Z, ShadowDepth = 0, Opacity = 0.8,
                Color = (Color.R * 0.3 + Color.G * 0.59 + Color.B * 0.11) > 150 ? Colors.Black : Colors.White },
        };
        InkCanvas.SetLeft(label, InkCanvas.GetLeft(tb) + 2 / Z);
        InkCanvas.SetTop(label, InkCanvas.GetTop(tb) + 1 / Z);
        AddElement(label);
    }

    // ------------------------------------------------------------------ undo

    void AddElement(UIElement el)
    {
        Ink.Children.Add(el);
        Push(new Op(new(), new(), new[] { el }, Array.Empty<UIElement>()));
    }

    void Push(Op op)
    {
        undo.Push(op);
        redo.Clear();
    }

    void OnStrokesChanged(object? sender, StrokeCollectionChangedEventArgs e)
    {
        if (replaying) return;
        Push(new Op(new StrokeCollection(e.Added), new StrokeCollection(e.Removed), Array.Empty<UIElement>(), Array.Empty<UIElement>()));
    }

    void Apply(StrokeCollection addS, StrokeCollection removeS, UIElement[] addE, UIElement[] removeE)
    {
        replaying = true;
        try
        {
            foreach (var s in removeS) if (Ink.Strokes.Contains(s)) Ink.Strokes.Remove(s);
            foreach (var s in addS) if (!Ink.Strokes.Contains(s)) Ink.Strokes.Add(s);
            foreach (var el in removeE) Ink.Children.Remove(el);
            foreach (var el in addE) if (!Ink.Children.Contains(el)) Ink.Children.Add(el);
        }
        finally { replaying = false; }
    }

    public void Undo()
    {
        CommitText();
        if (undo.Count == 0) return;
        var op = undo.Pop();
        Apply(op.RemovedStrokes, op.AddedStrokes, op.RemovedElements, op.AddedElements);
        redo.Push(op);
    }

    public void Redo()
    {
        if (redo.Count == 0) return;
        var op = redo.Pop();
        Apply(op.AddedStrokes, op.RemovedStrokes, op.AddedElements, op.RemovedElements);
        undo.Push(op);
    }

    public void ClearAll()
    {
        CommitText();
        if (!HasDrawings) return;
        var strokes = new StrokeCollection(Ink.Strokes);
        var els = Ink.Children.OfType<UIElement>().ToArray();
        replaying = true;
        try { Ink.Strokes.Clear(); Ink.Children.Clear(); }
        finally { replaying = false; }
        Push(new Op(new(), strokes, Array.Empty<UIElement>(), els));
        Message?.Invoke("Drawings cleared (Ctrl+Z brings them back)", 1.4);
    }
}
