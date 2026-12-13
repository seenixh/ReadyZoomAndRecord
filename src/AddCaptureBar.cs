using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using static ReadyZoom.Native;

namespace ReadyZoom;

/// <summary>
/// Shown while another capture is being added to the save menu's picture: a small bar at the top of the screen to take
/// it (region, window or screen) once the screen shows what you want, or to go back. A capture taken any other way (a
/// shortcut, the tray menu) is added too. Like the recording bar it never shows up in pictures.
/// </summary>
internal sealed class AddCaptureBar : Window
{
    public AddCaptureBar(App app, int count)
    {
        Floating.Prepare(this, false);
        SizeToContent = SizeToContent.WidthAndHeight;
        var s = app.Settings;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var head = Kit.Label(count == 1 ? "Add another capture" : $"Add another capture ({count} so far)", 13);
        head.FontWeight = FontWeights.SemiBold;
        head.Margin = new Thickness(8, 0, 4, 0);
        head.ToolTip = "Go to what you want to capture, then pick Region, Window or Screen here (or use your capture shortcuts " +
                       "or the tray menu). The new picture joins the one" + (count == 1 ? "" : "s") + " you have, as the save menu's Layout says.";
        row.Children.Add(head);
        row.Children.Add(Kit.Separator());
        row.Children.Add(Choice("", "Region", Tip("Drag an area, or click a window", s.HotkeyRegion), app.CaptureRegion));
        row.Children.Add(Choice("", "Window", Tip("Click a window", s.HotkeyWindow), () => app.CaptureWindow()));
        row.Children.Add(Choice("", "Screen", Tip("The screen the mouse is on", s.HotkeyFullScreen), app.CaptureFullScreen));
        row.Children.Add(Choice("\uE916", "In 3 s", "The screen the mouse is on, in 3 seconds: time to open a menu or point at something first",
                                () => app.CaptureFullScreen(3)));
        Border more = null!;
        more = Choice("\uE712", "More", "The last region, a window from a list, a scrolling capture, a picture file or the clipboard", () => MoreMenu(app, more));
        row.Children.Add(more);
        row.Children.Add(Kit.Separator());
        row.Children.Add(Choice("", "Back", "Back to the capture without adding one" +
                                (string.IsNullOrEmpty(s.HotkeyAddCapture) ? "" : $" ({Hotkey.Parse(s.HotkeyAddCapture)})"), app.CancelAddCapture));
        var bar = Kit.Bar(row);
        bar.Padding = new Thickness(4);
        bar.MouseLeftButtonDown += (_, e) => { if (e.Source == bar || e.Source == row || e.Source == head) try { DragMove(); } catch { } };
        Content = bar;

        ContentRendered += (_, _) =>
        {
            var m = Monitors.FromCursor();
            GetWindowRect(new WindowInteropHelper(this).Handle, out var r);
            Floating.Place(this, m.Work.Left + (m.Work.Width - r.Width) / 2, m.Work.Top + 12);
        };
    }

    /// <summary>More ▾: other kinds of capture, and pictures that already exist.</summary>
    static void MoreMenu(App app, FrameworkElement at)
    {
        var s = app.Settings;
        var menu = new ContextMenu { PlacementTarget = at, Placement = PlacementMode.Bottom };
        void Item(string text, string tip, Action a, bool enabled = true)
        {
            var m = new MenuItem { Header = text, ToolTip = tip, IsEnabled = enabled };
            m.Click += (_, _) => a();
            menu.Items.Add(m);
        }
        Item("Last region", Tip("The same area as last time", s.HotkeyLastRegion), app.CaptureLastRegion, s.LastRegion != null);
        Item("Window from a list…", Tip("Pick from the open windows, even covered ones", s.HotkeyWindowList), () => TrayMenu.Toggle(app, true));
        Item("Scrolling capture", Tip("Scroll a window and capture all of it", s.HotkeyScroll), () => app.CaptureScrolling(false));
        menu.Items.Add(new Separator());
        Item("A picture file…", "PNG, JPEG, BMP, GIF, TIFF or WebP", () =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Add a picture", Multiselect = true,
                Filter = "Pictures|*.png;*.jpg;*.jpeg;*.jpe;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.heic;*.jxr|All files|*.*",
                InitialDirectory = s.SaveFolder,
            };
            if (dlg.ShowDialog() != true) return;
            var pics = dlg.FileNames.Select(Joiner.LoadFile).OfType<System.Windows.Media.Imaging.BitmapSource>().ToList();
            if (pics.Count > 0) app.AddPictures(pics);
        });
        Item("Paste from the clipboard", "The picture on the clipboard, or picture files copied in File Explorer", () =>
        {
            var pics = Joiner.FromClipboard();
            if (pics.Count > 0) app.AddPictures(pics);
        }, Clipboard.ContainsImage() || Clipboard.ContainsFileDropList());
        menu.IsOpen = true;
    }

    internal static string Tip(string what, string hotkey) => string.IsNullOrEmpty(hotkey) ? what : $"{what} ({Hotkey.Parse(hotkey)})";

    internal static Border Choice(string glyph, string text, string tip, Action click)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new TextBlock { Text = glyph, FontFamily = Kit.Glyphs, FontSize = 15, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center });
        var label = Kit.Label(text, 13);
        label.Margin = new Thickness(6, 0, 0, 0);
        content.Children.Add(label);
        var b = Kit.Button(content, tip, click);
        b.Padding = new Thickness(8, 0, 10, 0);
        return b;
    }
}

/// <summary>
/// Shown while another recording is being added to the recording window (its Add recording button): a small bar at the
/// top of the screen to start it (region, window or screen) once the screen shows what you want, or to go back. A
/// recording started any other way (a shortcut, the tray menu) is added too. It never shows up in pictures or recordings,
/// and goes away while the recording runs.
/// </summary>
internal sealed class AddRecordingBar : Window
{
    public AddRecordingBar(App app, int count)
    {
        Floating.Prepare(this, false);
        SizeToContent = SizeToContent.WidthAndHeight;
        var s = app.Settings;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var dot = new System.Windows.Shapes.Ellipse { Width = 10, Height = 10, Fill = new SolidColorBrush(Color.FromRgb(0xE5, 0x39, 0x35)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        row.Children.Add(dot);
        var head = Kit.Label(count == 1 ? "Add another recording" : $"Add another recording ({count} so far)", 13);
        head.FontWeight = FontWeights.SemiBold;
        head.Margin = new Thickness(8, 0, 4, 0);
        head.ToolTip = "Go to what you want to record, then pick Region, Window or Screen here (or use your recording shortcuts " +
                       "or the tray menu). The new recording goes after the one" + (count == 1 ? "" : "s") + " you have; Save joins them into one video.";
        row.Children.Add(head);
        row.Children.Add(Kit.Separator());
        row.Children.Add(AddCaptureBar.Choice("\uE7A8", "Region", AddCaptureBar.Tip("Drag the area to record", s.HotkeyRecord), () => app.ToggleRecording(RecordKind.Region)));
        row.Children.Add(AddCaptureBar.Choice("\uE8A7", "Window", AddCaptureBar.Tip("Click the window to record", s.HotkeyRecordWindow), () => app.ToggleRecording(RecordKind.Window)));
        row.Children.Add(AddCaptureBar.Choice("\uE7F4", "Screen", AddCaptureBar.Tip("The whole screen the mouse is on", s.HotkeyRecordScreen), () => app.ToggleRecording(RecordKind.Screen)));
        row.Children.Add(Kit.Separator());
        row.Children.Add(AddCaptureBar.Choice("\uE72B", "Back", "Back to the recording without adding one", app.CancelAddRecording));
        var bar = Kit.Bar(row);
        bar.Padding = new Thickness(4);
        bar.MouseLeftButtonDown += (_, e) => { if (e.Source == bar || e.Source == row || e.Source == head || e.Source == dot) try { DragMove(); } catch { } };
        Content = bar;

        ContentRendered += (_, _) =>
        {
            var m = Monitors.FromCursor();
            GetWindowRect(new WindowInteropHelper(this).Handle, out var r);
            Floating.Place(this, m.Work.Left + (m.Work.Width - r.Width) / 2, m.Work.Top + 12);
        };
    }
}
