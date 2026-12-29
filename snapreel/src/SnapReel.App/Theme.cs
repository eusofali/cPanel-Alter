using System.Windows;
using System.Windows.Controls;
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

    public static Button Flat(object content, string? tip = null) => new()
    {
        Content = content,
        ToolTip = tip,
        Background = Button,
        Foreground = Text,
        BorderBrush = Edge,
        Padding = new Thickness(10, 6, 10, 6),
        Margin = new Thickness(3),
    };

    public static TextBlock Label(string text) => new()
    {
        Text = text,
        Foreground = Text,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(3),
    };
}
