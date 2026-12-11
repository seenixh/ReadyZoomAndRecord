using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace ReadyZoom;

/// <summary>
/// A level meter for the microphone: green while talking normally, yellow when loud, red when it is about to clip.
/// It listens only between <see cref="Start"/> and <see cref="Stop"/> (or until it leaves the screen); nothing is recorded.
/// </summary>
internal sealed class MicMeter : FrameworkElement
{
    AudioCapture? capture;
    readonly DispatcherTimer timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
    double level, hold;
    DateTime holdAt;
    bool reported;

    /// <summary>Why the microphone couldn't be opened (no microphone, blocked in Windows' privacy settings…).</summary>
    public event Action<string>? Failed;

    public bool Running => capture != null;

    static readonly Brush Track = new SolidColorBrush(Color.FromArgb(0x40, 0x80, 0x80, 0x80));
    static readonly Brush Fill = MakeFill();
    static readonly Pen HoldPen = new(Brushes.White, 2);

    static Brush MakeFill()
    {
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0), MappingMode = BrushMappingMode.RelativeToBoundingBox };
        b.GradientStops.Add(new GradientStop(Color.FromRgb(0x3F, 0xB9, 0x50), 0));
        b.GradientStops.Add(new GradientStop(Color.FromRgb(0x3F, 0xB9, 0x50), 0.66));
        b.GradientStops.Add(new GradientStop(Color.FromRgb(0xF2, 0xC0, 0x2E), 0.8));
        b.GradientStops.Add(new GradientStop(Color.FromRgb(0xE5, 0x39, 0x35), 0.95));
        b.Freeze();
        return b;
    }

    public MicMeter()
    {
        Height = 10;
        MinWidth = 120;
        timer.Tick += (_, _) => Tick();
        Unloaded += (_, _) => Stop();
    }

    public void Start()
    {
        if (capture != null) return;
        reported = false;
        capture = new AudioCapture(false);
        timer.Start();
    }

    public void Stop()
    {
        timer.Stop();
        capture?.Dispose();
        capture = null;
        level = hold = 0;
        InvalidateVisual();
    }

    void Tick()
    {
        if (capture == null) return;
        if (capture.Error is { } err)
        {
            if (!reported) { reported = true; Failed?.Invoke(err); }
            Stop();
            return;
        }
        float peak = capture.TakePeak();
        // -60 dB (silence) to 0 dB (the loudest a microphone can send), falling back slowly like a real meter.
        double v = peak <= 0 ? 0 : Math.Clamp((20 * Math.Log10(peak) + 60) / 60, 0, 1);
        level = Math.Max(v, level - 0.025);
        if (level >= hold || (DateTime.Now - holdAt).TotalSeconds > 1.2) { hold = level; holdAt = DateTime.Now; }
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        var full = new Rect(0, 0, w, h);
        dc.DrawRoundedRectangle(Track, null, full, h / 2, h / 2);
        if (level > 0.005)
        {
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, w * level, h)));
            dc.DrawRoundedRectangle(Fill, null, full, h / 2, h / 2);
            dc.Pop();
        }
        if (hold > 0.02) dc.DrawLine(HoldPen, new Point(w * hold, 0), new Point(w * hold, h));
    }
}
