using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;

namespace SnapReel.App;

/// <summary>Light or dark colours, following the Windows app setting.</summary>
internal static class Theme
{
    private static readonly bool Dark = Registry.GetValue(
        @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
        "AppsUseLightTheme", 1) is 0;

    public static readonly Brush Back = Make(Dark ? "#202124" : "#F7F8FA");
    public static readonly Brush Text = Make(Dark ? "#F1F3F4" : "#1F2328");
    public static readonly Brush Button = Make(Dark ? "#303134" : "#FFFFFF");
    public static readonly Brush Edge = Make(Dark ? "#5F6368" : "#D0D7DE");

    private static Brush Make(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    public static void Apply(Window window)
    {
        window.Background = Back;
        window.Foreground = Text;
        window.FontFamily = new FontFamily("Segoe UI");
        window.UseLayoutRounding = true;
    }

    public static Button Flat(object content, string? tip = null) => Style(new Button(), content, tip);

    public static ToggleButton Toggle(object content, string? tip = null) => Style(new ToggleButton(), content, tip);

    private static T Style<T>(T button, object content, string? tip) where T : ButtonBase
    {
        button.Content = content;
        button.ToolTip = tip;
        button.Background = Button;
        button.Foreground = Text;
        button.BorderBrush = Edge;
        button.Padding = new Thickness(10, 6, 10, 6);
        button.Margin = new Thickness(3);
        button.Template = button is ToggleButton ? ToggleTemplate : ButtonTemplate;
        return button;
    }

    // The default templates paint light hover and checked colours, which hide light text in dark mode.
    private static readonly ControlTemplate ButtonTemplate = Template("Button", "");
    private static readonly ControlTemplate ToggleTemplate = Template("ToggleButton",
        "<Trigger Property='IsChecked' Value='True'><Setter TargetName='b' Property='Background' Value='#2563EB'/>" +
        "<Setter TargetName='c' Property='TextElement.Foreground' Value='White'/></Trigger>");

    private static ControlTemplate Template(string type, string extra) => (ControlTemplate)XamlReader.Parse(
        "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
        $"xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='{type}'>" +
        "<Border x:Name='b' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' " +
        "BorderThickness='1' CornerRadius='4' Padding='{TemplateBinding Padding}'>" +
        "<ContentPresenter x:Name='c' HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>" +
        "<ControlTemplate.Triggers>" +
        "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='#2563EB'/></Trigger>" +
        "<Trigger Property='IsEnabled' Value='False'><Setter TargetName='b' Property='Opacity' Value='0.4'/></Trigger>" +
        extra + "</ControlTemplate.Triggers></ControlTemplate>");

    public static TextBlock Label(string text) => new()
    {
        Text = text,
        Foreground = Text,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(3),
    };
}
