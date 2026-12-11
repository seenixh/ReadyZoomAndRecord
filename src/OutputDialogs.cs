using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Printing;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ReadyZoom;

/// <summary>The small windows saving and printing can show first, in the Windows look of the other dialogs.</summary>
internal static class DialogKit
{
    public static Window Make(string title, Window? owner, App? app = null)
    {
        var w = new Window
        {
            Title = title, ThemeMode = ThemeMode.System, ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.WidthAndHeight,
            ShowInTaskbar = owner == null, WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
        };
        if (owner != null && owner.IsVisible) w.Owner = owner;
        else w.Topmost = true;
        var icon = app?.WindowIcon ?? (Application.Current as App)?.WindowIcon;
        if (icon != null) w.Icon = icon;
        return w;
    }

    public static TextBlock Heading(string text, double top = 0) =>
        new() { Text = text, FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, top, 0, 6) };

    public static TextBlock Dim(string text = "", double size = 12)
    {
        var t = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        return t;
    }

    public static CheckBox Check(string text, bool value, double top = 2) =>
        new() { Content = text, IsChecked = value, Margin = new Thickness(0, top, 0, 2) };

    public static StackPanel Buttons(Window w, string ok, Action onOk)
    {
        var okB = new Button { Content = ok, IsDefault = true, MinWidth = 96, Margin = new Thickness(0, 0, 8, 0) };
        if (w.TryFindResource("AccentButtonStyle") is Style st) okB.Style = st;
        okB.Click += (_, _) => onOk();
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 96 };
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        row.Children.Add(okB);
        row.Children.Add(cancel);
        return row;
    }
}

/// <summary>"Ask for the quality each time": JPEG quality or 256 colors for this file, with its size worked out as you go.</summary>
internal static class QualityWindow
{
    /// <summary>The quality and 256-color choice for this file; null when canceled.</summary>
    public static (int quality, bool reduce)? Ask(Window? owner, BitmapSource bmp, ImageFormat format, AppSettings s, string path, string? kind = null)
    {
        var w = DialogKit.Make("Save picture", owner);
        var root = new StackPanel { Margin = new Thickness(22, 16, 22, 18), Width = 400 };
        var name = DialogKit.Dim(Path.GetFileName(path), 13);
        name.Margin = new Thickness(0, 0, 0, 14);
        root.Children.Add(name);

        bool jpeg = format == ImageFormat.Jpeg;
        int quality = s.JpegQuality;
        bool reduce = s.Reduce256;
        var sizeText = DialogKit.Dim("", 13);
        sizeText.Margin = new Thickness(0, 12, 0, 0);
        var frozen = Output.Frozen(bmp);
        int asked = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        async void Measure()
        {
            timer.Stop();
            int ticket = ++asked;
            sizeText.Text = "Working out the file size…";
            int q = quality; bool r = reduce;
            try
            {
                long bytes = await Task.Run(() =>
                {
                    var b = r && !jpeg ? ImageFit.Reduce256(frozen) : frozen;
                    return (long)Output.Encode(b, format, q).Length;
                });
                if (ticket != asked) return;
                long limit = Output.Limit(s, kind);
                sizeText.Text = $"The file will be about {SizeText.Bytes(bytes)}." +
                    (limit > 0 && bytes > limit ? $" Your limit of {SizeText.Bytes(limit)} then makes it fit." : "");
            }
            catch { if (ticket == asked) sizeText.Text = ""; }
        }
        timer.Tick += (_, _) => Measure();

        if (jpeg)
        {
            root.Children.Add(DialogKit.Heading("JPEG quality"));
            var value = new TextBlock { Text = quality.ToString(), FontSize = 14, MinWidth = 36, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            var slider = new Slider { Minimum = 30, Maximum = 100, Value = quality, TickFrequency = 1, IsSnapToTickEnabled = true, SmallChange = 1, LargeChange = 5, Width = 340 };
            slider.ValueChanged += (_, _) => { quality = (int)slider.Value; value.Text = quality.ToString(); timer.Stop(); timer.Start(); };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(slider);
            row.Children.Add(value);
            root.Children.Add(row);
            root.Children.Add(DialogKit.Dim("Higher keeps more detail; lower makes a smaller file. 85–95 suits most screenshots."));
            w.Loaded += (_, _) => slider.Focus();
        }
        else
        {
            var few = DialogKit.Check("Use at most 256 colors", reduce);
            few.Checked += (_, _) => { reduce = true; Measure(); };
            few.Unchecked += (_, _) => { reduce = false; Measure(); };
            root.Children.Add(few);
            var hint = DialogKit.Dim("Much smaller files for screenshots of apps and text. Photos and color gradients can look banded.");
            hint.Margin = new Thickness(28, 0, 0, 0);
            root.Children.Add(hint);
        }
        root.Children.Add(sizeText);

        var remember = DialogKit.Check(jpeg ? "Use this quality from now on" : "Use this choice from now on", false, 14);
        var askAgain = DialogKit.Check("Ask every time a picture is saved", true);
        root.Children.Add(remember);
        root.Children.Add(askAgain);
        bool ok = false;
        root.Children.Add(DialogKit.Buttons(w, "Save", () => { ok = true; w.DialogResult = true; }));
        w.Content = root;
        w.Loaded += (_, _) => Measure();
        try { w.ShowDialog(); }
        finally { timer.Stop(); asked++; }
        if (!ok) return null;

        bool changed = false;
        if (remember.IsChecked == true)
        {
            if (jpeg && s.JpegQuality != quality) { s.JpegQuality = quality; changed = true; }
            if (!jpeg && s.Reduce256 != reduce) { s.Reduce256 = reduce; changed = true; }
        }
        if (askAgain.IsChecked != true) { s.AskQuality = false; changed = true; }
        if (changed) s.Save();
        return (quality, reduce);
    }
}

/// <summary>A printed page: the picture fitted, turned, placed and colored the way Settings › Printing says.</summary>
internal static class PrintLayout
{
    public static readonly (int value, string label)[] Margins =
        { (0, "As small as the printer allows"), (19, "Narrow (0.5 cm)"), (36, "Normal (1 cm)"), (72, "Wide (2 cm)") };

    public static readonly (PrintPage v, string text)[] PageChoices =
        { (PrintPage.Auto, "Automatic"), (PrintPage.Portrait, "Portrait"), (PrintPage.Landscape, "Landscape") };

    public static readonly (PrintColors v, string text)[] ColorChoices =
        { (PrintColors.Full, "Full color"), (PrintColors.Gray, "Grayscale"), (PrintColors.BlackWhite, "Black and white") };

    public static readonly (PrintScale v, string text)[] ScaleChoices =
        { (PrintScale.Fit, "Fit to the page"), (PrintScale.Percent, "A percentage of that"), (PrintScale.Size, "A set width or height") };

    public static readonly (PrintSide v, string text)[] SideChoices = { (PrintSide.Width, "Width"), (PrintSide.Height, "Height") };

    public static readonly (PrintUnit v, string text)[] UnitChoices =
        { (PrintUnit.Inches, "in"), (PrintUnit.Centimeters, "cm"), (PrintUnit.Millimeters, "mm") };

    public const int MinPercent = 5, MaxPercent = 200;
    public const double MinInches = 0.1, MaxInches = 100;

    public static double PerInch(PrintUnit u) => u switch { PrintUnit.Centimeters => 2.54, PrintUnit.Millimeters => 25.4, _ => 1 };
    public static string Unit(PrintUnit u) => u switch { PrintUnit.Centimeters => "cm", PrintUnit.Millimeters => "mm", _ => "in" };

    /// <summary>A length in inches shown in <paramref name="u"/>: "4", "10.16", "101.6".</summary>
    public static string Length(double inches, PrintUnit u) =>
        (inches * PerInch(u)).ToString(u == PrintUnit.Millimeters ? "0.#" : "0.##", CultureInfo.CurrentCulture);

    /// <summary>A typed length in <paramref name="u"/>, in inches; false when it isn't a number in range.</summary>
    public static bool TryLength(string text, PrintUnit u, out double inches)
    {
        inches = 0;
        if (!double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out double v) || !(v > 0)) return false;
        inches = v / PerInch(u);
        return inches is >= MinInches and <= MaxInches;
    }

    /// <summary>"0.1 in" to "100 in" (or the same in cm or mm).</summary>
    public static string LengthRange(PrintUnit u) => $"{Length(MinInches, u)} to {Length(MaxInches, u)} {Unit(u)}";

    /// <summary>
    /// Print… : the app's own print window (printer, copies, these options and a preview), or with that turned off the
    /// Windows print window, the options from Settings applied as they are. False when canceled.
    /// </summary>
    public static bool Print(BitmapSource bmp, string title, App app, Window? owner)
    {
        var s = app.Settings;
        if (s.PrintAsk && PrintWindow.Show(owner, bmp, title, app) is { } printed) return printed;
        var dlg = new PrintDialog();
        try
        {
            if (dlg.PrintTicket != null)
                dlg.PrintTicket.PageOrientation = Landscape(s.PrintPage, bmp.PixelWidth, bmp.PixelHeight) ? PageOrientation.Landscape : PageOrientation.Portrait;
        }
        catch { }
        if (dlg.ShowDialog() != true) return false;
        Send(dlg, bmp, title, Options.From(s));
        return true;
    }

    public static bool Landscape(PrintPage p, double w, double h) => p == PrintPage.Landscape || (p == PrintPage.Auto && w > h);

    /// <summary>Lays the picture out on the page the dialog's printer and settings give, and prints it.</summary>
    public static void Send(PrintDialog dlg, BitmapSource bmp, string title, Options o)
    {
        double edge = dlg.PrintQueue != null && dlg.PrintTicket != null ? Edge(dlg.PrintQueue, dlg.PrintTicket) : 0;
        var page = Page(Output.Frozen(bmp), bmp.PixelWidth, bmp.PixelHeight, dlg.PrintableAreaWidth, dlg.PrintableAreaHeight, o, DateTime.Now, edge);
        dlg.PrintVisual(page, title);
    }

    /// <summary>How far from the paper's edge the printer can print (1/96 inch), so the smallest margin still prints.</summary>
    public static double Edge(PrintQueue q, PrintTicket t)
    {
        try
        {
            var ia = q.GetPrintCapabilities(t).PageImageableArea;
            if (ia != null) return Math.Min(48, Math.Max(ia.OriginWidth, ia.OriginHeight));
        }
        catch { }
        return 0;
    }

    /// <summary>The choices a page is made with (the print window edits a copy, kept when you print).</summary>
    public sealed record Options(bool Shrink, bool Enlarge, PrintPage Orientation, bool Rotate, bool Center, bool DateTime,
                                 PrintColors Colors, bool Invert, int Margin,
                                 PrintScale Scale, int Percent, PrintSide SizeSide, double SizeInches, PrintUnit Unit)
    {
        public static Options From(AppSettings s) =>
            new(s.PrintShrink, s.PrintEnlarge, s.PrintPage, s.PrintRotate, s.PrintCenter, s.PrintDateTime, s.PrintColors, s.PrintInvert, s.PrintMargin,
                s.PrintScale, s.PrintPercent, s.PrintSizeSide, s.PrintSizeInches, s.PrintUnit);

        public void To(AppSettings s)
        {
            s.PrintShrink = Shrink; s.PrintEnlarge = Enlarge; s.PrintPage = Orientation; s.PrintRotate = Rotate; s.PrintCenter = Center;
            s.PrintDateTime = DateTime; s.PrintColors = Colors; s.PrintInvert = Invert; s.PrintMargin = Margin;
            s.PrintScale = Scale; s.PrintPercent = Percent; s.PrintSizeSide = SizeSide; s.PrintSizeInches = SizeInches; s.PrintUnit = Unit;
        }
    }

    /// <summary>
    /// Where the picture goes on the page and how big (1/96 inch). <see cref="Turned"/>: printed on its side, so its own
    /// width runs up the page. <see cref="Capped"/>: the percentage or set size was bigger than the page, so it is as big
    /// as fits. <see cref="Clipped"/>: bigger than the page and not shrunk, so the edges are cut off.
    /// </summary>
    public readonly record struct Placement(double X, double Y, double W, double H, bool Turned, bool Capped, bool Clipped)
    {
        /// <summary>The picture's own width and height on paper, in inches.</summary>
        public (double w, double h) Inches => Turned ? (H / 96, W / 96) : (W / 96, H / 96);
    }

    static double MarginOf(Options o, double pw, double ph, double edge) => Math.Min(Math.Max(o.Margin, edge), Math.Min(pw, ph) / 4);

    public static Placement Place(double natW, double natH, double pw, double ph, Options o, double edge = 0)
    {
        double m = MarginOf(o, pw, ph, edge);
        double aw = Math.Max(1, pw - 2 * m), ah = Math.Max(1, ph - 2 * m - (o.DateTime ? 22 : 0));
        bool turned = o.Rotate && Math.Abs(natW - natH) > 0.5 && (natW > natH) != (aw > ah);
        double w = turned ? natH : natW, h = turned ? natW : natH;
        double fit = Math.Min(aw / w, ah / h);
        double k;
        if (o.Scale == PrintScale.Size)
            k = o.SizeInches * 96 / (o.SizeSide == PrintSide.Width ? natW : natH);
        else
        {
            k = fit;
            if (k > 1 && !o.Enlarge) k = 1;
            if (k < 1 && !o.Shrink) k = 1;
            if (o.Scale == PrintScale.Percent) k *= o.Percent / 100.0;
        }
        bool capped = false;
        if (o.Scale != PrintScale.Fit && k > fit * 1.0005) { k = fit; capped = true; }
        double iw = w * k, ih = h * k;
        bool clipped = iw > aw + 0.5 || ih > ah + 0.5;
        return new(o.Center ? m + (aw - iw) / 2 : m, o.Center ? m + (ah - ih) / 2 : m, iw, ih, turned, capped, clipped);
    }

    /// <summary>
    /// A page <paramref name="pw"/> × <paramref name="ph"/> (1/96 inch). <paramref name="natW"/> × <paramref name="natH"/>
    /// is the picture's own size (one pixel = 1/96 inch), so a smaller copy can stand in for it in a preview.
    /// <paramref name="edge"/>: the printer's unprintable border, the least margin used.
    /// </summary>
    public static FrameworkElement Page(BitmapSource pic, double natW, double natH, double pw, double ph, Options o, DateTime when, double edge = 0)
    {
        pic = Recolor(pic, o.Colors, o.Invert);
        var at = Place(natW, natH, pw, ph, o, edge);
        if (at.Turned)
        {
            var turned = new TransformedBitmap(pic, new RotateTransform(90));
            turned.Freeze();
            pic = turned;
        }
        var img = new Image { Source = pic, Stretch = Stretch.Fill, Width = at.W, Height = at.H };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        var page = new Canvas { Width = pw, Height = ph, Background = Brushes.White, ClipToBounds = true };
        Canvas.SetLeft(img, at.X);
        Canvas.SetTop(img, at.Y);
        page.Children.Add(img);
        if (o.DateTime)
        {
            double m = MarginOf(o, pw, ph, edge), aw = Math.Max(1, pw - 2 * m);
            var t = new TextBlock { Text = when.ToString("f"), FontSize = 10, Foreground = Brushes.DimGray, Width = aw, TextAlignment = TextAlignment.Center };
            Canvas.SetLeft(t, m);
            Canvas.SetTop(t, ph - m - 15);
            page.Children.Add(t);
        }
        page.Measure(new Size(pw, ph));
        page.Arrange(new Rect(0, 0, pw, ph));
        page.UpdateLayout();
        return page;
    }

    /// <summary>Grayscale, black and white and/or inverted colors (the picture itself when nothing changes).</summary>
    public static BitmapSource Recolor(BitmapSource bmp, PrintColors colors, bool invert)
    {
        if (colors == PrintColors.Full && !invert) return bmp;
        var src = bmp.Format == PixelFormats.Bgra32 ? bmp : new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
        int w = src.PixelWidth, h = src.PixelHeight;
        var px = new byte[w * h * 4];
        src.CopyPixels(px, w * 4, 0);
        for (int i = 0; i < px.Length; i += 4)
        {
            int b = px[i], g = px[i + 1], r = px[i + 2];
            if (colors != PrintColors.Full)
            {
                int y = (r * 77 + g * 150 + b * 29) >> 8;
                if (colors == PrintColors.BlackWhite) y = y < 128 ? 0 : 255;
                r = g = b = y;
            }
            if (invert) { r = 255 - r; g = 255 - g; b = 255 - b; }
            px[i] = (byte)b; px[i + 1] = (byte)g; px[i + 2] = (byte)r;
        }
        var outBmp = BitmapSource.Create(w, h, bmp.DpiX, bmp.DpiY, PixelFormats.Bgra32, null, px, w * 4);
        outBmp.Freeze();
        return outBmp;
    }
}

/// <summary>
/// The app's own print window: printer, copies, orientation, the page layout and color options, and a preview of the
/// page as it will print. "Windows print window…" opens the Windows one for paper and the printer's own settings.
/// </summary>
internal static class PrintWindow
{
    /// <summary>True when printed, false when canceled, null when there is no printer to offer (the Windows window then).</summary>
    public static bool? Show(Window? owner, BitmapSource bmp, string title, App app)
    {
        var s = app.Settings;
        List<PrintQueue> queues;
        string? defaultName = null;
        try
        {
            queues = new LocalPrintServer().GetPrintQueues(new[] { EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections })
                .OrderBy(q => q.FullName, StringComparer.CurrentCultureIgnoreCase).ToList();
            try { defaultName = LocalPrintServer.GetDefaultPrintQueue().FullName; } catch { }
        }
        catch (Exception ex) { Log.Error("printers", ex); return null; }
        if (queues.Count == 0) return null;

        var o = PrintLayout.Options.From(s);
        var queue = queues.FirstOrDefault(q => q.FullName == s.PrintPrinter) ?? queues.FirstOrDefault(q => q.FullName == defaultName) ?? queues[0];
        PrintTicket TicketFor(PrintQueue q)
        {
            try { return (q.UserPrintTicket ?? q.DefaultPrintTicket).Clone(); } catch { return new PrintTicket(); }
        }
        var ticket = TicketFor(queue);
        int copies = 1;
        double natW = bmp.PixelWidth, natH = bmp.PixelHeight;
        bool Land() => PrintLayout.Landscape(o.Orientation, natW, natH);

        var w = DialogKit.Make("Print", owner, app);

        // The preview recolors the picture itself (a reduced copy would lose thin text in black and white the way the
        // print doesn't); only a very large one, like a long scrolling capture, is reduced first. Each color choice is
        // worked out once.
        double t = Math.Min(1, 4000.0 / Math.Max(natW, natH));
        BitmapSource thumb = Output.Frozen(bmp);
        if (t < 1)
        {
            var small = new TransformedBitmap(thumb, new ScaleTransform(t, t));
            small.Freeze();
            thumb = small;
        }
        var colored = new Dictionary<(PrintColors, bool), BitmapSource>();
        BitmapSource Colored() =>
            colored.TryGetValue((o.Colors, o.Invert), out var c) ? c : colored[(o.Colors, o.Invert)] = PrintLayout.Recolor(thumb, o.Colors, o.Invert);
        const double Box = 380;
        var preview = new Grid { Width = Box, Height = Box };
        var caption = DialogKit.Dim("", 12);
        caption.HorizontalAlignment = HorizontalAlignment.Center;
        caption.TextAlignment = TextAlignment.Center;
        caption.Margin = new Thickness(0, 8, 0, 0);
        caption.MaxWidth = Box;
        var sizeNote = DialogKit.Dim("", 12);
        sizeNote.Margin = new Thickness(0, 6, 0, 8);
        sizeNote.TextWrapping = TextWrapping.Wrap;

        PrintDialog Configured()
        {
            ticket.PageOrientation = Land() ? PageOrientation.Landscape : PageOrientation.Portrait;
            ticket.CopyCount = copies;
            return new PrintDialog { PrintQueue = queue, PrintTicket = ticket };
        }

        void Refresh()
        {
            double pw = 816, ph = 1056, edge = 0;
            try
            {
                var d = Configured();
                if (d.PrintableAreaWidth > 50 && d.PrintableAreaHeight > 50) { pw = d.PrintableAreaWidth; ph = d.PrintableAreaHeight; }
                edge = PrintLayout.Edge(queue, ticket);
            }
            catch (Exception ex) { Log.Error("print page size", ex); }
            if (Land() != pw > ph) (pw, ph) = (ph, pw);
            var sheet = PrintLayout.Page(Colored(), natW, natH, pw, ph, o with { Colors = PrintColors.Full, Invert = false }, DateTime.Now, edge);
            preview.Children.Clear();
            preview.Children.Add(new Border
            {
                Child = new Viewbox { Child = sheet, Stretch = Stretch.Uniform }, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Width = pw >= ph ? Box - 10 : (Box - 10) * pw / ph, Height = pw >= ph ? (Box - 10) * ph / pw : Box - 10,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 12, ShadowDepth = 2, Opacity = 0.4 },
            });
            var at = PrintLayout.Place(natW, natH, pw, ph, o, edge);
            var (iw, ih) = at.Inches;
            string size = $"{PrintLayout.Length(iw, o.Unit)} × {PrintLayout.Length(ih, o.Unit)} {PrintLayout.Unit(o.Unit)}";
            sizeNote.Text = at.Capped ? $"Too big for the page, so it prints at {size}: as big as fits."
                : at.Clipped ? $"Prints at {size}: bigger than the page, so the edges are cut off."
                : $"Prints at {size}.";
            sizeNote.SetResourceReference(TextBlock.ForegroundProperty, at.Capped || at.Clipped ? "SystemFillColorCautionBrush" : "TextFillColorSecondaryBrush");
            string paper = PaperName(ticket);
            caption.Text = $"{(paper.Length > 0 ? paper + ", " : "")}{(Land() ? "landscape" : "portrait")}  ·  {copies} {(copies == 1 ? "copy" : "copies")}";
        }

        var left = new StackPanel { Width = 336 };
        void Label(string text, double top = 10) => left.Children.Add(new TextBlock { Text = text, Margin = new Thickness(0, top, 0, 4) });
        ComboBox Choices<T>((T v, string text)[] items, T current, Action<T> set) where T : notnull
        {
            var cb = new ComboBox();
            foreach (var (v, text) in items)
            {
                var item = new ComboBoxItem { Content = text, Tag = v };
                cb.Items.Add(item);
                if (Equals(v, current)) cb.SelectedItem = item;
            }
            cb.SelectionChanged += (_, _) => { if (cb.SelectedItem is ComboBoxItem { Tag: T v }) { set(v); Refresh(); } };
            return cb;
        }
        ComboBox Pick<T>(string label, (T v, string text)[] items, T current, Action<T> set) where T : notnull
        {
            Label(label);
            var cb = Choices(items, current, set);
            cb.HorizontalAlignment = HorizontalAlignment.Stretch;
            left.Children.Add(cb);
            return cb;
        }
        CheckBox C(string text, bool v, Action<bool> set, Panel? into = null)
        {
            var c = DialogKit.Check(text, v);
            c.Click += (_, _) => { set(c.IsChecked == true); Refresh(); };
            (into ?? left).Children.Add(c);
            return c;
        }
        TextBox NumberBox(double width) =>
            new() { Width = width, TextAlignment = TextAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        TextBlock Text(string text, double l = 0, double r = 0) =>
            new() { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(l, 0, r, 0) };

        // ---- printer and copies
        left.Children.Add(DialogKit.Heading("Printer"));
        Pick("", queues.Select(q => (q, q.FullName == defaultName ? q.FullName + "  (default)" : q.FullName)).ToArray(), queue,
            q => { queue = q; ticket = TicketFor(q); });
        left.Children.RemoveAt(left.Children.Count - 2);     // no label above the printer list
        Label("Copies");
        var copiesBox = new TextBox { Text = "1", Width = 64, TextAlignment = TextAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        var less = new Button { Content = "−", Width = 36, Margin = new Thickness(0, 0, 6, 0) };
        var more = new Button { Content = "+", Width = 36, Margin = new Thickness(6, 0, 0, 0) };
        void SetCopies(int n) { copies = Math.Clamp(n, 1, 99); if (copiesBox.Text != copies.ToString()) copiesBox.Text = copies.ToString(); Refresh(); }
        less.Click += (_, _) => SetCopies(copies - 1);
        more.Click += (_, _) => SetCopies(copies + 1);
        copiesBox.TextChanged += (_, _) => { if (int.TryParse(copiesBox.Text, out int n) && n is >= 1 and <= 99 && n != copies) { copies = n; Refresh(); } };
        copiesBox.LostFocus += (_, _) => copiesBox.Text = copies.ToString();
        var copiesRow = new StackPanel { Orientation = Orientation.Horizontal };
        copiesRow.Children.Add(less);
        copiesRow.Children.Add(copiesBox);
        copiesRow.Children.Add(more);
        left.Children.Add(copiesRow);

        // ---- page layout (the options from Settings › Printing)
        left.Children.Add(DialogKit.Heading("Page layout", 16));
        Pick("Orientation", PrintLayout.PageChoices, o.Orientation, v => o = o with { Orientation = v });
        ((ComboBoxItem)((ComboBox)left.Children[^1]).Items[0]).Content = "Automatic (landscape for wide pictures)";

        // ---- size: fit to the page, a percentage of that, or a set width or height
        var fitPanel = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        var pctRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var sizeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        void ShowScale()
        {
            fitPanel.Visibility = o.Scale == PrintScale.Size ? Visibility.Collapsed : Visibility.Visible;
            pctRow.Visibility = o.Scale == PrintScale.Percent ? Visibility.Visible : Visibility.Collapsed;
            sizeRow.Visibility = o.Scale == PrintScale.Size ? Visibility.Visible : Visibility.Collapsed;
        }
        Pick("Size", PrintLayout.ScaleChoices, o.Scale, v => { o = o with { Scale = v }; ShowScale(); });
        C("Shrink to fit the page", o.Shrink, v => o = o with { Shrink = v }, fitPanel);
        C("Enlarge to fit the page", o.Enlarge, v => o = o with { Enlarge = v }, fitPanel);
        left.Children.Add(fitPanel);

        bool busy = false;      // boxes being filled in, not typed in
        var pctBox = NumberBox(64);
        pctBox.Text = o.Percent.ToString(CultureInfo.CurrentCulture);
        void SetPercent(int n)
        {
            o = o with { Percent = Math.Clamp(n, PrintLayout.MinPercent, PrintLayout.MaxPercent) };
            busy = true;
            pctBox.Text = o.Percent.ToString(CultureInfo.CurrentCulture);
            busy = false;
            Refresh();
        }
        var pctLess = new Button { Content = "−", Width = 36, Margin = new Thickness(0, 0, 6, 0), ToolTip = "5% smaller" };
        var pctMore = new Button { Content = "+", Width = 36, Margin = new Thickness(6, 0, 0, 0), ToolTip = "5% bigger" };
        pctLess.Click += (_, _) => SetPercent((o.Percent - 1) / 5 * 5);
        pctMore.Click += (_, _) => SetPercent(o.Percent / 5 * 5 + 5);
        pctBox.TextChanged += (_, _) =>
        {
            if (!busy && int.TryParse(pctBox.Text.Trim().TrimEnd('%'), NumberStyles.Integer, CultureInfo.CurrentCulture, out int n)
                && n is >= PrintLayout.MinPercent and <= PrintLayout.MaxPercent && n != o.Percent)
            { o = o with { Percent = n }; Refresh(); }
        };
        pctBox.LostFocus += (_, _) => SetPercent(o.Percent);
        pctRow.Children.Add(pctLess);
        pctRow.Children.Add(pctBox);
        pctRow.Children.Add(pctMore);
        pctRow.Children.Add(Text("% of the size that fits", 10));
        pctRow.ToolTip = $"{PrintLayout.MinPercent}% to {PrintLayout.MaxPercent}%: 50% prints half as wide and half as high as \"Fit to the page\" would.";
        left.Children.Add(pctRow);

        // Width and height go together: the one typed in is kept (and remembered), the other follows the picture's shape.
        var wBox = NumberBox(76);         // room for the clear button the box shows while typing
        var hBox = NumberBox(76);
        double WInches() => o.SizeSide == PrintSide.Width ? o.SizeInches : o.SizeInches * natW / natH;
        double HInches() => o.SizeSide == PrintSide.Height ? o.SizeInches : o.SizeInches * natH / natW;
        void ShowLengths(TextBox? typing)
        {
            busy = true;
            if (typing != wBox) wBox.Text = PrintLayout.Length(WInches(), o.Unit);
            if (typing != hBox) hBox.Text = PrintLayout.Length(HInches(), o.Unit);
            busy = false;
        }
        void Typed(TextBox box, PrintSide side)
        {
            if (busy || !PrintLayout.TryLength(box.Text, o.Unit, out double inches)) return;
            o = o with { SizeSide = side, SizeInches = inches };
            ShowLengths(box);
            Refresh();
        }
        wBox.TextChanged += (_, _) => Typed(wBox, PrintSide.Width);
        hBox.TextChanged += (_, _) => Typed(hBox, PrintSide.Height);
        wBox.LostFocus += (_, _) => ShowLengths(null);
        hBox.LostFocus += (_, _) => ShowLengths(null);
        var unitBox = Choices(PrintLayout.UnitChoices, o.Unit, v => { o = o with { Unit = v }; ShowLengths(null); });
        unitBox.Width = 70;
        unitBox.Margin = new Thickness(8, 0, 0, 0);
        sizeRow.Children.Add(Text("Width", 0, 8));
        sizeRow.Children.Add(wBox);
        sizeRow.Children.Add(Text("Height", 10, 8));
        sizeRow.Children.Add(hBox);
        sizeRow.Children.Add(unitBox);
        sizeRow.ToolTip = $"Type the width or the height ({PrintLayout.LengthRange(o.Unit)}); the other follows the picture's shape.";
        left.Children.Add(sizeRow);
        left.Children.Add(sizeNote);
        ShowLengths(null);
        ShowScale();

        C("Rotate the picture to suit the page", o.Rotate, v => o = o with { Rotate = v });
        C("Center on the page", o.Center, v => o = o with { Center = v });
        C("Print the date and time at the bottom", o.DateTime, v => o = o with { DateTime = v });
        Pick("Margins", PrintLayout.Margins, PrintLayout.Margins.Any(x => x.value == o.Margin) ? o.Margin : 36, v => o = o with { Margin = v });

        var colors = new StackPanel { Margin = new Thickness(4, 4, 0, 0) };
        colors.Children.Add(DialogKit.Heading("Colors", 12));
        foreach (var (v, text) in PrintLayout.ColorChoices)
        {
            var r = new RadioButton { Content = text, GroupName = "colors", IsChecked = o.Colors == v, Margin = new Thickness(0, 2, 0, 2) };
            var value = v;
            r.Checked += (_, _) => { o = o with { Colors = value }; Refresh(); };
            colors.Children.Add(r);
        }
        C("Print with inverted colors", o.Invert, v => o = o with { Invert = v }, colors);
        var every = DialogKit.Check("Show this window every time a picture is printed", s.PrintAsk, 16);
        every.ToolTip = "Off: Print opens the Windows print window, and the options here (also in Settings › Printing) are used as they are.";
        left.Children.Add(every);

        var right = new StackPanel { Margin = new Thickness(28, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
        var previewFrame = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(14), Child = preview };
        previewFrame.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        right.Children.Add(previewFrame);
        right.Children.Add(caption);
        right.Children.Add(colors);
        var body = new StackPanel { Orientation = Orientation.Horizontal };
        body.Children.Add(left);
        body.Children.Add(right);

        bool printed = false;
        void Keep()
        {
            o.To(s);
            s.PrintAsk = every.IsChecked == true;
            s.PrintPrinter = queue.FullName;
            app.Changed();
        }
        void PrintWith(PrintDialog d)
        {
            Keep();
            printed = true;
            w.DialogResult = true;      // out of the way first
            PrintLayout.Send(d, bmp, title, o);
        }
        var buttons = DialogKit.Buttons(w, "Print", () => PrintWith(Configured()));
        var windows = new Button { Content = "Windows print window…", ToolTip = "Paper size, quality and the printer's own settings. Print there prints with the layout and colors chosen here." };
        windows.Click += (_, _) =>
        {
            var d = Configured();
            if (d.ShowDialog() == true) PrintWith(d);
        };
        var bottom = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Margin = new Thickness(0);
        DockPanel.SetDock(windows, Dock.Left);
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.Add(windows);
        bottom.Children.Add(buttons);

        var root = new StackPanel { Margin = new Thickness(22, 16, 22, 18) };
        root.Children.Add(body);
        root.Children.Add(bottom);
        w.Content = root;
        Refresh();
        w.ShowDialog();
        return printed;
    }

    /// <summary>"Letter", "A4", "Legal"… from the printer's paper setting.</summary>
    static string PaperName(PrintTicket t)
    {
        try
        {
            if (t.PageMediaSize?.PageMediaSizeName is not { } n) return "";
            string name = n.ToString();
            foreach (var pre in new[] { "NorthAmerica", "ISO", "JIS", "Japan", "PRC", "Roc" })
                if (name.StartsWith(pre, StringComparison.Ordinal) && name.Length > pre.Length) { name = name[pre.Length..]; break; }
            return name;
        }
        catch { return ""; }
    }
}
