using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ReadyZoom;

/// <summary>
/// What the editors (the picture editor and the recording window) share: a compact menu bar whose items carry the
/// toolbar's icons and shortcuts, and dark panels with a line along one edge for the toolbars and the tool strip.
/// </summary>
internal static class EditorChrome
{
    public static readonly Brush PanelBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x1B, 0x1B, 0x1F)));

    static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

    /// <summary>A toolbar or tool strip: the panel color, with a line on the <paramref name="edge"/> side(s).</summary>
    public static Border Strip(UIElement child, Thickness edge) =>
        new() { Child = child, Background = PanelBrush, BorderBrush = Kit.EdgeBrush, BorderThickness = edge };

    /// <summary>
    /// A compact look for the menu bar's own headings (the theme's are twice as tall); the lists that drop down from them
    /// keep the theme's look.
    /// </summary>
    static readonly ControlTemplate HeadTemplate = (ControlTemplate)XamlReader.Parse(@"
<ControlTemplate TargetType='MenuItem' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Grid SnapsToDevicePixels='True'>
    <Border x:Name='Bd' Background='Transparent' CornerRadius='5' Padding='{TemplateBinding Padding}'>
      <ContentPresenter ContentSource='Header' RecognizesAccessKey='True' VerticalAlignment='Center'/>
    </Border>
    <Popup x:Name='PART_Popup' IsOpen='{Binding IsSubmenuOpen, RelativeSource={RelativeSource TemplatedParent}}' Placement='Bottom'
           VerticalOffset='2' AllowsTransparency='True' Focusable='False' PopupAnimation='Fade'>
      <Border Margin='0,0,10,10' Background='#2C2C2C' BorderBrush='#33FFFFFF' BorderThickness='1' CornerRadius='8' Padding='2,4,2,4'>
        <Border.Effect><DropShadowEffect BlurRadius='12' ShadowDepth='3' Opacity='0.45'/></Border.Effect>
        <ScrollViewer VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Disabled'>
          <ItemsPresenter Grid.IsSharedSizeScope='True' KeyboardNavigation.DirectionalNavigation='Cycle' KeyboardNavigation.TabNavigation='Cycle'/>
        </ScrollViewer>
      </Border>
    </Popup>
  </Grid>
  <ControlTemplate.Triggers>
    <Trigger Property='IsHighlighted' Value='True'><Setter TargetName='Bd' Property='Background' Value='#2AFFFFFF'/></Trigger>
    <Trigger Property='IsSubmenuOpen' Value='True'><Setter TargetName='Bd' Property='Background' Value='#3AFFFFFF'/></Trigger>
  </ControlTemplate.Triggers>
</ControlTemplate>");

    /// <summary>A heading on the menu bar ("_File") with its list.</summary>
    public static MenuItem MenuHead(string header, params object[] items)
    {
        var m = new MenuItem { Header = header, Template = HeadTemplate, Padding = new Thickness(10, 4, 10, 4), Foreground = Brushes.White, FontSize = 13.5 };
        foreach (var i in items) m.Items.Add(i);
        return m;
    }

    /// <summary>A command in a menu list, with its shortcut shown on the right and the toolbar's icon on the left.</summary>
    public static MenuItem Item(string header, string? keys, Action click, string? icon = null)
    {
        var m = new MenuItem { Header = header, InputGestureText = keys ?? "" };
        if (icon != null) m.Icon = MenuIcon(icon);
        m.Click += (_, _) => click();
        return m;
    }

    public static Path MenuIcon(string geometry) => new()
    {
        Data = Geometry.Parse(geometry), Stroke = Brushes.White, StrokeThickness = 1.3, Width = 16, Height = 16,
        StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
    };

    public static Menu MenuBar(params MenuItem[] heads)
    {
        var bar = new Menu { Background = PanelBrush, Padding = new Thickness(4, 3, 4, 2) };
        foreach (var h in heads) bar.Items.Add(h);
        return bar;
    }

    /// <summary>The menu bar has the keys (after Alt or a click, or a list is open): Esc and the arrows are its own then.</summary>
    public static bool HasKeys(Menu bar) => bar.IsKeyboardFocusWithin || bar.Items.OfType<MenuItem>().Any(m => m.IsSubmenuOpen);
}
