using System;
using System.Windows;
using System.Windows.Controls;

namespace SnapReel.App;

internal static class Dialogs
{
    private static Window Make(Window owner, string title, StackPanel content, Func<bool> accept)
    {
        var window = new Window
        {
            Title = title, Owner = owner, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        Theme.Apply(window);
        var ok = Theme.Flat("Apply");
        ok.IsDefault = true;
        ok.Click += (_, _) => { if (accept()) window.DialogResult = true; };
        var cancel = Theme.Flat("Cancel");
        cancel.IsCancel = true;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        content.Children.Add(buttons);
        content.Margin = new Thickness(12);
        window.Content = content;
        return window;
    }

    public static string? AskText(Window owner, string title, string label, string initial)
    {
        var box = new TextBox { Text = initial, Width = 300, Margin = new Thickness(3), Padding = new Thickness(3) };
        var panel = new StackPanel();
        panel.Children.Add(Theme.Label(label));
        panel.Children.Add(box);
        var window = Make(owner, title, panel, () => box.Text.Trim().Length > 0);
        window.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return window.ShowDialog() == true ? box.Text.Trim() : null;
    }

    /// <summary>Shows recognised text, ready to correct and copy.</summary>
    public static Window Text(string text)
    {
        var box = new TextBox
        {
            Text = text, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(8),
        };
        var window = new Window { Title = "SnapReel: text", Width = 520, Height = 380, Topmost = true, WindowStartupLocation = WindowStartupLocation.CenterScreen };
        Theme.Apply(window);
        var copy = Theme.Flat("Copy all");
        copy.HorizontalAlignment = HorizontalAlignment.Right;
        copy.Click += (_, _) => { Tools.ToolWindows.SetClipboardText(box.Text); copy.Content = "Copied"; };
        var dock = new DockPanel();
        DockPanel.SetDock(copy, Dock.Bottom);
        dock.Children.Add(copy);
        dock.Children.Add(box);
        window.Content = dock;
        window.Show();
        window.Activate();
        return window;
    }

    public static (int Width, int Height)? Resize(Window owner, int width, int height)
    {
        var w = new TextBox { Text = width.ToString(), Width = 90, Margin = new Thickness(3) };
        var h = new TextBox { Text = height.ToString(), Width = 90, Margin = new Thickness(3) };
        var keep = new CheckBox { Content = "Keep proportions", IsChecked = true, Foreground = Theme.Text, Margin = new Thickness(3) };
        var syncing = false;
        void Sync(TextBox from, TextBox to, double ratio)
        {
            if (syncing || keep.IsChecked != true || !int.TryParse(from.Text, out var v)) return;
            syncing = true;
            to.Text = Math.Max(1, (int)Math.Round(v * ratio)).ToString();
            syncing = false;
        }
        w.TextChanged += (_, _) => Sync(w, h, (double)height / width);
        h.TextChanged += (_, _) => Sync(h, w, (double)width / height);

        var error = Theme.Label("");
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var child in new UIElement[] { Theme.Label("Width"), w, Theme.Label("Height"), h }) row.Children.Add(child);
        var panel = new StackPanel();
        panel.Children.Add(row);
        panel.Children.Add(keep);
        panel.Children.Add(error);

        (int, int) result = default;
        var window = Make(owner, "Resize image", panel, () =>
        {
            if (int.TryParse(w.Text, out var nw) && int.TryParse(h.Text, out var nh)
                && nw is >= 1 and <= 20000 && nh is >= 1 and <= 20000 && (long)nw * nh <= 100_000_000)
            {
                result = (nw, nh);
                return true;
            }
            error.Text = "Use sizes from 1 to 20000, up to 100 megapixels.";
            return false;
        });
        return window.ShowDialog() == true ? result : null;
    }

    public static (int Brightness, int Contrast)? Adjust(Window owner, Action<int, int> preview)
    {
        var brightness = new Slider { Minimum = -100, Maximum = 100, Width = 260, IsSnapToTickEnabled = true, TickFrequency = 1 };
        var contrast = new Slider { Minimum = -100, Maximum = 100, Width = 260, IsSnapToTickEnabled = true, TickFrequency = 1 };
        brightness.ValueChanged += (_, _) => preview((int)brightness.Value, (int)contrast.Value);
        contrast.ValueChanged += (_, _) => preview((int)brightness.Value, (int)contrast.Value);
        var panel = new StackPanel();
        panel.Children.Add(Theme.Label("Brightness"));
        panel.Children.Add(brightness);
        panel.Children.Add(Theme.Label("Contrast"));
        panel.Children.Add(contrast);
        var window = Make(owner, "Brightness and contrast", panel, () => true);
        return window.ShowDialog() == true ? ((int)brightness.Value, (int)contrast.Value) : null;
    }
}
