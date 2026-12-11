using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ReadyZoom;

/// <summary>
/// "Keep the file under": No limit, a few common sizes, or Custom… with a box that takes "750", "750 KB" or "1.5 MB".
/// The value is in KB (pictures) or MB (videos); 0 means no limit.
/// </summary>
internal sealed class SizeLimitBox : StackPanel
{
    readonly ComboBox combo;
    readonly TextBox box = new() { Width = 84, Margin = new Thickness(8, 0, 0, 0), VerticalContentAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    readonly bool megabytes;
    readonly double min;
    bool loading = true;

    public double Value { get; private set; }
    public event Action<double>? Changed;

    public static readonly double[] PicturePresetsKB = { 100, 200, 500, 1024, 2048, 5120, 10240 };
    public static readonly double[] VideoPresetsMB = { 8, 10, 25, 50, 100, 250, 500 };
    public static readonly double[] GifPresetsMB = { 1, 2, 5, 8, 10, 25 };

    /// <param name="presets">Sizes offered, in KB or (megabytes) MB.</param>
    /// <param name="min">The smallest custom size accepted, in the same unit.</param>
    public SizeLimitBox(double[] presets, double current, bool megabytes, double min, double width = 150)
    {
        this.megabytes = megabytes;
        this.min = min;
        Orientation = Orientation.Horizontal;
        Value = current;
        combo = new ComboBox { Width = width };
        combo.Items.Add(new ComboBoxItem { Content = "No limit", Tag = 0.0 });
        foreach (var p in presets) combo.Items.Add(new ComboBoxItem { Content = Label(p), Tag = p });
        combo.Items.Add(new ComboBoxItem { Content = "Custom…", Tag = double.NaN });
        Select(current);
        box.ToolTip = megabytes ? "A size such as 20, 20 MB or 750 KB" : "A size such as 300, 300 KB or 1.5 MB";
        combo.SelectionChanged += (_, _) =>
        {
            if (loading || combo.SelectedItem is not ComboBoxItem { Tag: double v }) return;
            if (double.IsNaN(v))
            {
                box.Visibility = Visibility.Visible;
                if (string.IsNullOrWhiteSpace(box.Text)) box.Text = Label(Value > 0 ? Value : presets[presets.Length / 2]);
                Apply();
                box.Focus();
                box.SelectAll();
            }
            else
            {
                box.Visibility = Visibility.Collapsed;
                Set(v);
            }
        };
        box.TextChanged += (_, _) => { if (!loading) Apply(); };
        box.LostKeyboardFocus += (_, _) => { if (Parse(box.Text) is double v) box.Text = Label(v); };
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter && Parse(box.Text) is double v) { box.Text = Label(v); e.Handled = true; } };
        Children.Add(combo);
        Children.Add(box);
        loading = false;
    }

    string Label(double v) => megabytes ? SizeText.Mb(v) : SizeText.Kb(v);

    /// <summary>Shows a size chosen somewhere else, without raising <see cref="Changed"/>.</summary>
    public void ShowValue(double v)
    {
        loading = true;
        Value = v;
        Select(v);
        loading = false;
    }

    void Select(double v)
    {
        var match = combo.Items.Cast<ComboBoxItem>().FirstOrDefault(i => i.Tag is double t && !double.IsNaN(t) && Math.Abs(t - v) < 0.001);
        if (match != null)
        {
            combo.SelectedItem = match;
            box.Visibility = Visibility.Collapsed;
        }
        else
        {
            combo.SelectedIndex = combo.Items.Count - 1;
            box.Text = Label(v);
            box.Visibility = Visibility.Visible;
        }
    }

    void Apply()
    {
        if (Parse(box.Text) is double v) { box.ClearValue(Control.BorderBrushProperty); Set(v); }
        else box.BorderBrush = System.Windows.Media.Brushes.IndianRed;
    }

    void Set(double v)
    {
        if (Math.Abs(v - Value) < 1e-9) return;
        Value = v;
        Changed?.Invoke(v);
    }

    static readonly Regex Number = new(@"^\s*(\d+(?:[.,]\d+)?)\s*(k|kb|kib|m|mb|mib|g|gb|gib)?\s*$", RegexOptions.IgnoreCase);

    /// <summary>The size typed, in this box's unit; null when it isn't a size (or is below the minimum).</summary>
    double? Parse(string text)
    {
        var m = Number.Match(text);
        if (!m.Success || !double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double n)) return null;
        string unit = m.Groups[2].Value.ToLowerInvariant();
        double kb = unit.StartsWith('k') ? n : unit.StartsWith('m') ? n * 1024 : unit.StartsWith('g') ? n * 1024 * 1024 : megabytes ? n * 1024 : n;
        double v = megabytes ? kb / 1024 : kb;
        return v >= min ? Math.Round(v, 3) : null;
    }
}
