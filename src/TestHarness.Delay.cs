using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static ReadyZoom.Native;

namespace ReadyZoom;

/// <summary>
/// Tests for the capture delay (the countdown box, cancelling it, the capture menu's delay button) and
/// for the logs (masking, the saved file, the Problems and logs page). Nothing is shown on the screen: the countdown is
/// cloaked, the menu and Settings aren't opened, and the pointer isn't moved.
///   ReadyZoomAndRecord.exe --test-delay out      (out.txt: PASS/FAIL lines; out-*.png: pictures to look at)
///   ReadyZoomAndRecord.exe --test-logs out       (out.txt; out-report.txt: a saved log file)
/// </summary>
internal static partial class TestHarness
{
    sealed class Checks
    {
        readonly List<string> lines = new();
        public int Failed { get; private set; }
        public void Check(string name, bool ok, string? detail = null)
        {
            if (!ok) Failed++;
            lines.Add($"{(ok ? "PASS" : "FAIL")} {name}{(detail != null ? ": " + detail : "")}");
        }
        public void Note(string text) => lines.Add("NOTE " + text);
        public int Done(string outBase)
        {
            lines.Add(Failed == 0 ? $"ALL {lines.Count(l => l.StartsWith("PASS"))} PASSED" : $"{Failed} FAILED");
            File.WriteAllLines(outBase + ".txt", lines);
            return Failed == 0 ? 0 : 1;
        }
    }

    static void Pump(int ms)
    {
        var frame = new DispatcherFrame();
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) => { t.Stop(); frame.Continue = false; };
        t.Start();
        Dispatcher.PushFrame(frame);
    }

    static T? Field<T>(object o, string name) =>
        (T?)o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)!.GetValue(o);

    static void SetField(object o, string name, object? value) =>
        o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(o, value);

    static IEnumerable<T> Find<T>(object root) where T : DependencyObject
    {
        if (root is not DependencyObject d) yield break;
        if (d is T t) yield return t;
        foreach (var c in LogicalTreeHelper.GetChildren(d)) foreach (var x in Find<T>(c)) yield return x;
    }

    /// <summary>An element laid out and drawn to a PNG on the theme's background, without a window on the screen.</summary>
    static void Snap(FrameworkElement e, string path, double width, Brush? back = null)
    {
        if (width > 0)                       // 0: as it is in its window
        {
            e.Measure(new Size(width, double.PositiveInfinity));
            e.Arrange(new Rect(new Point(0, 0), new Size(Math.Max(1, e.DesiredSize.Width), Math.Max(1, e.DesiredSize.Height))));
        }
        e.UpdateLayout();
        int w = (int)Math.Ceiling(e.ActualWidth), h = (int)Math.Ceiling(e.ActualHeight);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var rect = new Rect(0, 0, w, h);
            dc.DrawRectangle(back ?? (Application.Current.TryFindResource("SolidBackgroundFillColorBaseBrush") as Brush) ?? Brushes.White, null, rect);
            dc.DrawRectangle(new VisualBrush(e) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, rect);
        }
        var bmp = new RenderTargetBitmap(Math.Max(1, w), Math.Max(1, h), 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(path);
        enc.Save(f);
    }

    static long LogLength() { try { return new FileInfo(Log.FilePath).Length; } catch { return 0; } }

    /// <summary>What the log got since <paramref name="mark"/> (its length then).</summary>
    static string LogSince(long mark)
    {
        try
        {
            using var s = new FileStream(Log.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            s.Seek(Math.Min(mark, s.Length), SeekOrigin.Begin);
            return new StreamReader(s).ReadToEnd();
        }
        catch { return ""; }
    }

    static string LogTail(int lines)
    {
        try
        {
            using var s = new FileStream(Log.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var r = new StreamReader(s);
            return string.Join("\n", r.ReadToEnd().Split('\n').TakeLast(lines));
        }
        catch { return ""; }
    }

    /// <summary>The app object for a test: its settings, and none of what starting it does; awaits come back to this thread.</summary>
    static App TestApp(string[] args)
    {
        App.HarnessOnly = true;
        var app = new App(args);
        System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        return app;
    }

    // --test-delay out
    static int DelayTest(string[] args)
    {
        string outBase = args[1];
        var c = new Checks();
        var app = TestApp(args);
        app.ThemeMode = ThemeMode.System;                     // the theme's colors, for the pictures (no window is shown)
        var S = app.Settings;
        int keptDelay = S.CaptureDelay;
        try
        {
            // ---- where the countdown goes (worked out, so the pointer needn't move): a 420 x 260 box
            var screen = new RECT(0, 0, 1920, 1040);                  // the work area: no taskbar
            void At(string name, int px, int py, RECT sc, double scale, bool was, bool want)
            {
                var (x, y, bottom) = LevelOsd.CountdownPlace(new POINT(px, py), sc, 420, 260, scale, was);
                bool middle = Math.Abs(x + 210 - (sc.Left + sc.Right) / 2) <= 1;
                bool side = bottom ? sc.Bottom - (y + 260) == (int)(36 * scale) : y - sc.Top == (int)(36 * scale);
                c.Check("countdown place: " + name, bottom == want && middle && side, $"{x},{y} {(bottom ? "bottom" : "top")}");
            }
            At("top center to start with", 960, 700, screen, 1, false, false);
            At("the pointer far to the side at the top: stays", 100, 100, screen, 1, false, false);
            At("the pointer comes up toward it: to the bottom", 960, 440, screen, 1, false, true);
            At("the pointer comes from the left: to the bottom", 640, 150, screen, 1, false, true);
            At("the pointer on it: to the bottom", 960, 150, screen, 1, false, true);
            At("it stays at the bottom while the pointer leaves", 300, 500, screen, 1, true, true);
            At("the pointer comes down toward it: back to the top", 960, 640, screen, 1, true, false);
            At("on the second screen: that screen's top center", 2880, 800, new RECT(1920, 0, 3840, 1040), 1, false, false);
            // A low screen where both places are near the pointer: one move, then it stays put
            var lowScreen = new RECT(0, 0, 1366, 640);
            bool side1 = LevelOsd.CountdownPlace(new POINT(683, 318), lowScreen, 420, 260, 1, false).Bottom, side2 = LevelOsd.CountdownPlace(new POINT(683, 318), lowScreen, 420, 260, 1, side1).Bottom;
            c.Check("countdown place: no jumping back and forth on a low screen", side1 == side2, $"{side1} then {side2}");

            // ---- the countdown itself (cloaked: Windows doesn't draw it)
            var osd = new LevelOsd();
            SetDwmInt(osd.Hwnd, DWMWA_CLOAK, 1);
            SetField(app, "osd", osd);
            var text = Find<TextBlock>(osd.Content).ToList();
            osd.ShowCountdown("3", "DELAY ACTIVE", 5);
            Pump(120);
            GetWindowRect(osd.Hwnd, out var r);
            var cur = Monitors.Cursor();
            var mon = Monitors.FromPoint(cur);
            var (ex, ey, _) = LevelOsd.CountdownPlace(cur, mon.Work, r.Width, r.Height, mon.Scale, false);
            c.Check("countdown is where it should be on the pointer's screen", Math.Abs(r.Left - ex) <= 2 && Math.Abs(r.Top - ey) <= 2, $"at {r.Left},{r.Top}, expected {ex},{ey}");
            c.Check("countdown is a large box", r.Width >= 420 * mon.Scale && r.Height >= 280 * mon.Scale, $"{r.Width}x{r.Height} at {mon.Scale:0.##}x");
            // While it's shown it keeps moving to where it belongs (here as if it had been at the bottom)
            SetField(osd, "atBottom", true);
            Pump(80);
            GetWindowRect(osd.Hwnd, out var r2);
            cur = Monitors.Cursor();
            var (_, by, _) = LevelOsd.CountdownPlace(cur, mon.Work, r2.Width, r2.Height, mon.Scale, true);
            c.Check("countdown moves to its other place while shown", Math.Abs(r2.Top - by) <= 2, $"at {r2.Left},{r2.Top}, expected top {by}");
            long style = GetWindowLongPtr(osd.Hwnd, GWL_EXSTYLE).ToInt64();
            c.Check("countdown is click-through and never takes the focus", (style & WS_EX_TRANSPARENT) != 0 && (style & WS_EX_NOACTIVATE) != 0);
            bool Red(TextBlock t) => t.Foreground == LevelOsd.AlertBrush;
            c.Check("countdown is the number and DELAY ACTIVE, both red and bold, the number big",
                text[0].Text == "3" && text[1].Text == "DELAY ACTIVE" && Red(text[0]) && Red(text[1])
                && text[0].FontWeight == FontWeights.Bold && text[1].FontWeight == FontWeights.Bold && text[0].FontSize >= 100 && text[1].FontSize >= 30,
                $"{text[0].FontSize} / {text[1].FontSize}");
            Snap((FrameworkElement)osd.Content, outBase + "-countdown.png", 800, Brushes.SteelBlue);
            osd.ShowMessage("2.0×", null, mon);
            Pump(80);
            GetWindowRect(osd.Hwnd, out r);
            c.Check("the zoom level badge is still at the bottom of the screen, white as before",
                r.Bottom > mon.Bounds.Bottom - 200 * mon.Scale && text[0].FontSize == 20 && text[0].Foreground == Brushes.White && text[0].FontWeight == FontWeights.SemiBold);
            osd.HideNow();

            // ---- a delayed capture, and stopping it with another capture (its shortcut). Stand-in captures go through
            // RunCapture, as every capture does, so no picture is ever taken and no selection opens.
            var busy = typeof(App).GetField("busy", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var run = typeof(App).GetMethod("RunCapture", BindingFlags.NonPublic | BindingFlags.Instance)!;
            int ran = 0;
            void Start(int? delay, string what) =>
                run.Invoke(app, new object?[] { (Func<System.Threading.Tasks.Task>)(() => { ran++; return System.Threading.Tasks.Task.CompletedTask; }), delay, what });
            long mark = LogLength();
            Start(3, "Full screen");
            Pump(300);
            c.Check("countdown shows 3", osd.IsVisible && text[0].Text == "3", text[0].Text);
            c.Check("countdown says DELAY ACTIVE, in red", text[1].Text == "DELAY ACTIVE" && Red(text[0]) && Red(text[1]), text[1].Text);
            Pump(1000);
            c.Check("countdown counts down to 2", text[0].Text == "2", text[0].Text);
            c.Check("busy while counting down", (bool)busy.GetValue(app)!);
            Start(null, "Region");                               // the region shortcut, pressed during the countdown
            Pump(250);
            c.Check("another capture stops the countdown (said in white, not red)", text[0].Text == "Canceled" && text[1].Text == "No picture was taken"
                && text[0].Foreground == Brushes.White, text[0].Text);
            Snap((FrameworkElement)osd.Content, outBase + "-canceled.png", 800, Brushes.SteelBlue);
            c.Check("not busy after stopping", !(bool)busy.GetValue(app)! && Field<object>(app, "countdown") == null);
            Pump(2300);
            c.Check("nothing was captured", ran == 0, $"{ran}");
            c.Check("the countdown goes away", !osd.IsVisible || osd.Opacity < 0.05);
            string log = LogSince(mark);
            c.Check("the log says a delayed capture started, and was stopped",
                log.Contains("[Info] Capture: Full screen, after a 3 s delay") && log.Contains("[Info] Capture: canceled during the countdown")
                && !log.Contains("Capture: Region"), log.Replace("\n", " | "));

            // ---- the delay set in Settings, for a region
            S.CaptureDelay = 2;
            Start(null, "Region");
            Pump(300);
            c.Check("Settings' 2 s delay counts from 2, in red", text[0].Text == "2" && text[1].Text == "DELAY ACTIVE" && Red(text[0]), text[0].Text + " / " + text[1].Text);
            Start(null, "Window");
            Pump(250);
            c.Check("the window shortcut stops it too", text[0].Text == "Canceled" && !(bool)busy.GetValue(app)!);
            Pump(1500);

            // ---- a countdown that runs out: the capture goes ahead, and the countdown is gone first
            S.CaptureDelay = 0;
            bool shownAtCapture = true;
            run.Invoke(app, new object?[] { (Func<System.Threading.Tasks.Task>)(() => { ran++; shownAtCapture = osd.IsVisible; return System.Threading.Tasks.Task.CompletedTask; }),
                1, "Last region" });
            Pump(1500);
            c.Check("when the countdown runs out the capture goes ahead, with the countdown gone", ran == 1 && !shownAtCapture && !(bool)busy.GetValue(app)!,
                $"ran {ran}, countdown shown at capture {shownAtCapture}");
            c.Check("no delay: straight to the capture", RunsAtOnce());
            bool RunsAtOnce()
            {
                int before = ran;
                Start(null, "Full screen");
                return ran == before + 1;
            }

            // ---- the capture menu's delay button (built, not shown)
            var ctor = typeof(TrayMenu).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, new[] { typeof(App), typeof(bool) })!;
            var red = TrayMenu.DelayRed;
            foreach (int v in new[] { 0, 1, 2, 3, 5, 10 })
            {
                S.CaptureDelay = v;
                var m = (TrayMenu)ctor.Invoke(new object[] { app, false });
                var b = Field<Button>(m, "delayButton")!;
                var label = Field<TextBlock>(m, "delayLabel")!;
                bool on = v > 0;
                bool looks = on
                    ? label.Text == $"{v} s delay active" && b.Background is SolidColorBrush { Color: var bg } && bg == red && b.Foreground == Brushes.White
                      && b.FontWeight == FontWeights.Bold && b.FontSize == 14
                    : label.Text == "No delay" && b.FontWeight == FontWeights.Normal && b.FontSize == 12 && !(b.Background is SolidColorBrush { Color: var c0 } && c0 == red);
                c.Check($"menu button with {(on ? v + " s" : "no delay")}", looks, $"\"{label.Text}\", {b.FontWeight}, {b.FontSize}");
                if (v is 0 or 3)
                {
                    Snap((FrameworkElement)m.Content, outBase + $"-menu-{(on ? "delay" : "nodelay")}.png", 520);
                    // The blink as the menu shows (its ContentRendered), only with a delay on
                    typeof(Window).GetMethod("OnContentRendered", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(m, new object[] { EventArgs.Empty });
                    bool animating = b.HasAnimatedProperties;
                    c.Check($"blink as the menu opens {(on ? "with" : "without")} a delay",
                        on ? animating == SystemParameters.ClientAreaAnimation : !animating,
                        $"animating {animating}, Windows animation effects {(SystemParameters.ClientAreaAnimation ? "on" : "off")}");
                    if (on && animating)
                    {
                        double low = 1;
                        for (int i = 0; i < 40; i++) { Pump(20); low = Math.Min(low, b.Opacity); }
                        Pump(400);
                        c.Check("the blink goes out and back once", low < 0.5 && b.Opacity == 1, $"lowest {low:0.00}, then {b.Opacity:0.00}");
                    }
                }
                if (v == 3)
                {
                    var menu = Field<ContextMenu>(m, "delayMenu")!;
                    var items = menu.Items.OfType<MenuItem>().ToList();
                    c.Check("the delay list matches Settings (1 and 2 s too)",
                        string.Join(",", items.Select(i => i.Header)) == "No delay,1 s delay,2 s delay,3 s delay,5 s delay,10 s delay"
                        && TrayMenu.Delays.SequenceEqual(new[] { 0, 1, 2, 3, 5, 10 }), string.Join(",", items.Select(i => i.Header)));
                    items[4].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    c.Check("choosing 5 s sets it and the button says so", S.CaptureDelay == 5 && label.Text == "5 s delay active", label.Text);
                    items[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    c.Check("choosing No delay turns the button back", S.CaptureDelay == 0 && label.Text == "No delay" && b.FontWeight == FontWeights.Normal, label.Text);
                }
                m.Close();
            }
        }
        finally
        {
            S.CaptureDelay = keptDelay;
        }
        return c.Done(outBase);
    }

    // --test-logs out
    static int LogsTest(string[] args)
    {
        string outBase = args[1];
        var c = new Checks();
        var app = TestApp(args);
        app.ThemeMode = ThemeMode.System;
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string user = Environment.UserName, pc = Environment.MachineName;
        bool Has(string text, string word) => Regex.IsMatch(text, @"(?<![\w])" + Regex.Escape(word) + @"(?![\w])", RegexOptions.IgnoreCase);
        bool Clean(string text) => !text.Contains(profile, StringComparison.OrdinalIgnoreCase) && !Has(text, user) && !Has(text, pc)
                                   && !text.Contains("jordan.test@example.com") && !text.Contains("192.168.1.20") && !text.Contains("40.7128");

        // ---- each line masked as it's written
        Log.Info($"test line: {profile}\\Pictures\\Screenshots\\x.png by {user} on {pc}, mail jordan.test@example.com, ip 192.168.1.20 " +
                 "and 127.0.0.1, at 40.7128, -74.0060, version 1.8.0.0, 2560×1440, file:///" + profile.Replace('\\', '/') + "/Videos/a.mp4");
        string line = LogTail(2);
        c.Check("a log line leaves out the user folder, user name, PC name, email, IP and coordinates", Clean(line));
        c.Check("and says what stands in for them", line.Contains("%USERPROFILE%\\Pictures\\Screenshots\\x.png") && line.Contains("by <user> on <pc>")
            && line.Contains("<email>") && line.Contains("ip <ip> and 127.0.0.1") && line.Contains("at <location>") && line.Contains("%USERPROFILE%/Videos/a.mp4"),
            line.Length > 0 ? "" : "no line");
        c.Check("versions and sizes stay", line.Contains("version 1.8.0.0") && line.Contains("2560×1440"));
        c.Check("the line has its time and level", Regex.IsMatch(line, @"\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3} \[Info\] test line"));
        Log.Warn("test warning");
        Log.Error("test where", new InvalidOperationException("test boom"));
        string tail = LogTail(6);
        c.Check("warnings and errors are marked", tail.Contains("[Warning] test warning") && tail.Contains("[Error] test where: System.InvalidOperationException: test boom"));

        // ---- an older version's line, not masked when it was written
        File.AppendAllText(Log.FilePath, $"2026-12-10 14:27:37.713  Could not remove the temporary recording {profile}\\AppData\\Local\\Temp\\Ready Zoom and Record\\Recording 2026-12-10 14.25.54.mp4.{Environment.NewLine}");

        // ---- the saved file
        string report = outBase + "-report.txt";
        LogReport.Save(report, app.Settings);
        string saved = File.ReadAllText(report);
        c.Check("the saved file has no personal details, older lines included", Clean(saved));
        c.Check("an older line is masked in it", saved.Contains("%USERPROFILE%\\AppData\\Local\\Temp\\Ready Zoom and Record\\Recording 2026-12-10 14.25.54.mp4."));
        c.Check("it says what this copy is: version, Windows, screens",
            saved.Contains($"Ready Zoom and Record {Updates.CurrentText} (") && Regex.IsMatch(saved, @"Windows 1[01][^\r\n]*\(build \d+") && saved.Contains("Screens: "));
        c.Check("it has every part", new[] { "== This copy ==", "== The app's log (oldest first) ==", "== The scrolling capture's log", "== The logs of updates the app installed ==" }
            .All(saved.Contains));
        c.Check("it says how capturing is set up", saved.Contains("Capture: ") && saved.Contains("Shortcuts: ") && saved.Contains("delay "));
        c.Check("it's plain UTF-8 without a BOM", File.ReadAllBytes(report).Take(3).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF }) == false);
        c.Check("the file name has the date", Regex.IsMatch(LogReport.FileName, @"^ReadyZoomAndRecord-logs-\d{4}-\d\d-\d\d-\d{4}\.txt$"), LogReport.FileName);

        // ---- window titles stay out of the scrolling capture's log
        string old = "  123 ms  picked: chrome Chrome_WidgetWin_1 \"Inbox (3) - Jordan Test\" at 10,20 800x600";
        c.Check("older scrolling capture lines lose their window titles", LogReport.WithoutTitles(old) == "  123 ms  picked: chrome Chrome_WidgetWin_1 \"(title left out)\" at 10,20 800x600",
            LogReport.WithoutTitles(old));
        string described = ScrollLog.Describe(GetForegroundWindow());
        c.Check("new scrolling capture lines have no titles", !described.Contains('"'), described);

        // ---- the report form on GitHub
        string url = LogReport.IssueUrl();
        string body = Uri.UnescapeDataString(url[(url.IndexOf("body=") + 5)..]);
        c.Check("Report a problem opens GitHub's form with the version and Windows", url.StartsWith(Updates.IssuesUrl + "/new?body=")
            && body.Contains(Updates.CurrentText) && body.Contains("Windows") && Clean(body) && !body.Contains("Save logs"));

        // ---- the Problems and logs page (built, not shown)
        var sw = new SettingsWindow(app);
        sw.GoTo("Problems and logs");
        var page = (FrameworkElement)Field<ScrollViewer>(sw, "scroller")!.Content;
        var buttons = Find<Button>(page).Select(b => b.Content as string).ToList();
        c.Check("the page has Save logs…, Report a problem… and Open folder",
            buttons.Contains("Save logs…") && buttons.Contains("Report a problem…") && buttons.Contains("Open folder"), string.Join(", ", buttons));
        var texts = Find<TextBlock>(page).Select(t => t.Text).ToList();
        c.Check("it says what the logs leave out", texts.Any(t => t.Contains("Window titles and what's in your pictures")));
        var said = texts.Concat(Find<Button>(page).Select(b => b.ToolTip as string ?? "")).ToList();
        c.Check("nothing on it suggests sending the file to anyone", !said.Any(t => Regex.IsMatch(t, @"\b(send|sent|attach\w*|share)\b", RegexOptions.IgnoreCase)),
            string.Join(" | ", said.Where(t => Regex.IsMatch(t, @"\b(send|sent|attach\w*|share)\b", RegexOptions.IgnoreCase))));
        Snap(page, outBase + "-page.png", 760);
        sw.GoTo("About");
        var about = (FrameworkElement)Field<ScrollViewer>(sw, "scroller")!.Content;
        c.Check("About points to Problems and logs", Find<TextBlock>(about).Any(t => t.Text == "Problems and logs"));
        return c.Done(outBase);
    }
}
