using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static ReadyZoom.Native;

namespace ReadyZoom;

/// <summary>
/// Tests for the picture viewer (Open in › Ready Zoom and Record viewer): its place in the menu, its size, buttons, zoom
/// and saving. Its windows open on a Windows desktop of their own, so nothing shows on the screen or takes the focus.
///   ReadyZoomAndRecord.exe --test-viewer out     (out.txt: PASS/FAIL lines; out-*.png: pictures to look at)
/// </summary>
internal static partial class TestHarness
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateDesktopW(string name, IntPtr device, IntPtr mode, int flags, uint access, IntPtr security);
    [DllImport("user32.dll", SetLastError = true)] static extern bool SetThreadDesktop(IntPtr desktop);

    /// <summary>Runs a test on a thread whose windows are on a desktop nobody sees.</summary>
    static int OnHiddenDesktop(Func<int> test)
    {
        int result = 1;
        Exception? failed = null;
        var t = new Thread(() =>
        {
            try
            {
                IntPtr d = CreateDesktopW("ReadyZoomTest" + Environment.ProcessId, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000 /* GENERIC_ALL */, IntPtr.Zero);
                if (d == IntPtr.Zero || !SetThreadDesktop(d)) throw new InvalidOperationException($"no desktop to test on (error {Marshal.GetLastWin32Error()})");
                result = test();
            }
            catch (Exception ex) { failed = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        return failed == null ? result : throw new InvalidOperationException("the test stopped", failed);
    }

    static BitmapSource Sample(int w, int h)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Colors.SteelBlue, Colors.Khaki, 45), null, new Rect(0, 0, w, h));
            for (int y = 40; y < h; y += 200) dc.DrawEllipse(Brushes.White, new Pen(Brushes.Navy, 4), new Point(w / 2.0, y + 40), 30, 30);
        }
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        bmp.Freeze();
        return bmp;
    }

    // --test-viewer out
    static int ViewerTest(string[] args) => OnHiddenDesktop(() => ViewerChecks(args));

    static int ViewerChecks(string[] args)
    {
        string outBase = args[1];
        var c = new Checks();
        var app = TestApp(args);
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var S = app.Settings;
        var kept = (S.SaveFolder, S.ViewerOnTop, S.CopyPathAfterSave, S.AskQuality, S.FileFolders, S.CaptureMaxKB, S.WheelZoom);
        string folder = outBase + "-saved", history = Path.Combine(Path.GetDirectoryName(Log.FilePath)!, "history.json");
        byte[]? recent = File.Exists(history) ? File.ReadAllBytes(history) : null;
        object? Call(object o, string name, params object[] a) => o.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(o, a);
        PictureViewerWindow Open(BitmapSource pic)
        {
            var v = new PictureViewerWindow(app, pic, "Region", null);
            v.Show();
            Pump(400);
            return v;
        }
        try
        {
            S.SaveFolder = folder;
            (S.ViewerOnTop, S.CopyPathAfterSave, S.AskQuality, S.FileFolders, S.CaptureMaxKB, S.WheelZoom) = (false, false, false, SubFolders.None, 0, true);

            // ---- how big it opens
            c.Check("a small picture opens at its actual size", PictureViewerWindow.OpeningScale(300, 200, 1700, 900) == (1, true));
            var big = PictureViewerWindow.OpeningScale(3840, 2160, 1700, 900);
            c.Check("a big one is made to fit", big.Fitted && Math.Abs(big.Scale - 900 / 2160.0) < 0.001, $"{big.Scale:0.###}");
            c.Check("a tall scrolling capture opens as wide as it is, not squeezed", PictureViewerWindow.OpeningScale(1200, 12000, 1700, 900) == (1, false));

            // ---- from the capture menu's Open in
            var menuWindow = new CaptureResultWindow(app, Sample(640, 400), "Region", null);
            menuWindow.Show();
            Pump(300);
            var items = ((ContextMenu)Call(menuWindow, "OpenInMenu")!).Items.OfType<object>().ToList();
            c.Check("Open in: the editor first, the viewer right below it, then other apps",
                items[0] is MenuItem { Header: "Ready Zoom and Record editor" } && items[1] is MenuItem { Header: "Ready Zoom and Record viewer" } && items[2] is Separator);
            ((MenuItem)items[1]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Pump(600);
            var viewer = app.Windows.OfType<PictureViewerWindow>().SingleOrDefault();
            c.Check("choosing it opens the viewer and closes the capture menu", viewer is { IsVisible: true } && !app.Windows.OfType<CaptureResultWindow>().Any());
            if (viewer == null) return c.Done(outBase);

            var view = Field<Canvas>(viewer, "view")!;
            var picture = Field<Image>(viewer, "picture")!;
            double dpi = VisualTreeHelper.GetDpi(viewer).DpiScaleX;
            double Shown() => picture.Width * dpi / ((BitmapSource)picture.Source).PixelWidth;
            c.Check("the picture is at its actual size and fills the window", Math.Abs(Shown() - 1) < 0.001 && Math.Abs(view.ActualWidth * dpi - 640) <= 1 && Math.Abs(view.ActualHeight * dpi - 400) <= 1,
                $"scale {Shown():0.###}, view {view.ActualWidth * dpi:0}x{view.ActualHeight * dpi:0}");
            GetWindowRect(new WindowInteropHelper(viewer).Handle, out var r);
            var work = Monitors.FromPoint(new POINT((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2)).Work;
            c.Check("it's in the middle of the screen", Math.Abs(r.Left + r.Right - work.Left - work.Right) <= 4 && Math.Abs(r.Top + r.Bottom - work.Top - work.Bottom) <= 4, $"{r.Left},{r.Top} {r.Width}x{r.Height}");

            // ---- only the five buttons
            var buttons = Find<ButtonBase>(viewer.Content).ToList();
            c.Check("its buttons: Save, Save as, Keep on top, Minimize, Close, and nothing else",
                buttons.Select(AutomationProperties.GetName).SequenceEqual(new[] { "Save", "Save as", "Keep on top", "Minimize", "Close" }), string.Join(", ", buttons.Select(AutomationProperties.GetName)));
            void Click(int i) => buttons[i].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Snap((FrameworkElement)viewer.Content, outBase + "-window.png", 0, viewer.Background);

            // ---- keep on top
            var top = (ToggleButton)buttons[2];
            c.Check("not on top to start with", !viewer.Topmost && top.IsChecked == false);
            top.IsChecked = true;
            c.Check("Keep on top puts it on top, and is remembered", viewer.Topmost && S.ViewerOnTop);
            Snap((FrameworkElement)viewer.Content, outBase + "-ontop.png", 0, viewer.Background);
            var second = Open(Sample(28, 41));
            c.Check("the next one opens on top too, a step away from the first", second.Topmost && Math.Abs(second.Left - viewer.Left) > 1);
            var small = Field<Image>(second, "picture")!;
            c.Check("a tiny picture isn't blown up", Math.Abs(small.Width * dpi - 28) < 0.01, $"{small.Width * dpi:0.#} px wide");
            second.Close();
            top.IsChecked = false;
            c.Check("and off again", !viewer.Topmost && !S.ViewerOnTop);

            // ---- the picture grows with the window; the wheel's zoom
            double w0 = viewer.Width, h0 = viewer.Height;
            viewer.Width = w0 * 1.5; viewer.Height = h0 * 1.5;
            Pump(150);
            c.Check("a bigger window shows a bigger picture", Shown() > 1.4, $"{Shown():0.##}");
            viewer.Width = w0; viewer.Height = h0;
            Pump(150);
            c.Check("and back", Math.Abs(Shown() - 1) < 0.01, $"{Shown():0.##}");
            Call(viewer, "ZoomTo", 2.0, new Point(0, 0));
            Snap((FrameworkElement)viewer.Content, outBase + "-zoomed.png", 0, viewer.Background);
            c.Check("zoomed to 200% around the corner", Math.Abs(Shown() - 2) < 0.01 && Canvas.GetLeft(picture) == 0 && Canvas.GetTop(picture) == 0);
            SetField(viewer, "at", new Point(-9999, 50));
            Call(viewer, "Arrange");
            c.Check("it can't be dragged past its edges", Math.Abs(Canvas.GetLeft(picture) + picture.Width - view.ActualWidth) < 1 && Canvas.GetTop(picture) == 0, $"{Canvas.GetLeft(picture):0},{Canvas.GetTop(picture):0}");
            Call(viewer, "ZoomTo", 0.2, new Point(10, 10));
            c.Check("zooming out stops when all of it shows", Math.Abs(Shown() - 1) < 0.01, $"{Shown():0.##}");

            // ---- saving
            int Files() => Directory.Exists(folder) ? Directory.GetFiles(folder).Length : 0;
            Click(0);
            Pump(1500);
            var said = Field<TextBlock>(viewer, "toastText")!;
            c.Check("Save puts it in the capture folder and says so", Files() == 1 && said.Text.StartsWith("Saved: "), $"{Files()} file(s), \"{said.Text}\"");
            var file = Directory.Exists(folder) ? Directory.GetFiles(folder).FirstOrDefault() : null;
            c.Check("the file is the whole picture", file != null && BitmapFrame.Create(new Uri(file), BitmapCreateOptions.None, BitmapCacheOption.OnLoad) is { PixelWidth: 640, PixelHeight: 400 });
            Click(0);
            Pump(400);
            c.Check("Save again doesn't make a second copy", Files() == 1 && said.Text.StartsWith("Already saved: "), said.Text);
            Snap((FrameworkElement)viewer.Content, outBase + "-saved.png", 0, viewer.Background);

            // ---- minimize, maximize (a double-click on the bar), close
            Click(3);
            Pump(200);
            c.Check("Minimize", viewer.WindowState == WindowState.Minimized);
            viewer.WindowState = WindowState.Maximized;
            Pump(400);
            var tl = view.PointToScreen(new Point(0, 0));
            var br = view.PointToScreen(new Point(view.ActualWidth, view.ActualHeight));
            c.Check("maximized, all of it is on the screen", tl.X >= work.Left - 1 && br.X <= work.Right + 1 && br.Y <= work.Bottom + 1, $"{tl.X:0},{tl.Y:0} to {br.X:0},{br.Y:0} in {work.Left},{work.Top} to {work.Right},{work.Bottom}");
            viewer.WindowState = WindowState.Normal;
            Pump(200);
            Click(4);
            Pump(200);
            c.Check("Close closes it, with no question", !app.Windows.OfType<PictureViewerWindow>().Any());

            // ---- a tall scrolling capture
            var tall = Open(Sample(800, 9000));
            var tallPicture = Field<Image>(tall, "picture")!;
            c.Check("a tall capture opens at its top, wide enough to read", Math.Abs(tallPicture.Width * dpi - 800) < 1 && Canvas.GetTop(tallPicture) == 0 && tall.ActualHeight * dpi <= work.Height,
                $"{tallPicture.Width * dpi:0} px wide, top at {Canvas.GetTop(tallPicture):0}, window {tall.ActualHeight * dpi:0} px high");
            tall.Close();
        }
        finally
        {
            (S.SaveFolder, S.ViewerOnTop, S.CopyPathAfterSave, S.AskQuality, S.FileFolders, S.CaptureMaxKB, S.WheelZoom) = kept;
            try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch { }
            try { if (recent != null) File.WriteAllBytes(history, recent); else File.Delete(history); } catch { }
        }
        return c.Done(outBase);
    }
}
