using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using SnapReel.Core;

namespace SnapReel.App;

internal sealed class SettingsWindow : Window
{
    public SettingsWindow(Settings settings)
    {
        Theme.Apply(this);
        Title = "SnapReel settings";
        SizeToContent = SizeToContent.Height;
        Width = 480;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var grid = new Grid { Margin = new Thickness(12) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());

        void Row(string label, UIElement control)
        {
            var row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var text = Theme.Label(label);
            Grid.SetRow(text, row);
            Grid.SetRow(control, row);
            Grid.SetColumn(control, 1);
            grid.Children.Add(text);
            grid.Children.Add(control);
        }

        TextBox Box(string value) => new() { Text = value, Margin = new Thickness(3), Padding = new Thickness(3) };

        var folder = Box(settings.SaveFolder);
        folder.ToolTip = "Leave empty for Pictures\\SnapReel";
        var format = new ComboBox { Margin = new Thickness(3), ItemsSource = Enum.GetValues<ImageFormatKind>(), SelectedItem = settings.Format };
        var width = Box(settings.FixedWidth.ToString());
        var height = Box(settings.FixedHeight.ToString());
        Row("Save folder", folder);
        Row("Auto-save format", format);
        Row("Fixed width (px)", width);
        Row("Fixed height (px)", height);

        var keys = new Dictionary<CaptureMode, TextBox>();
        foreach (var mode in Enum.GetValues<CaptureMode>())
            Row($"Hotkey: {mode}", keys[mode] = Box(settings.Hotkeys[mode]));

        var recordKey = Box(settings.RecordHotkey);
        var pauseKey = Box(settings.PauseHotkey);
        Row("Hotkey: start/stop recording", recordKey);
        Row("Hotkey: pause recording", pauseKey);

        var scrollKey = Box(settings.ScrollHotkey);
        var textKey = Box(settings.TextHotkey);
        Row("Hotkey: scrolling capture", scrollKey);
        Row("Hotkey: capture text", textKey);

        var error = Theme.Label("");
        error.TextWrapping = TextWrapping.Wrap;
        var ok = Theme.Flat("Save");
        ok.IsDefault = true;
        var cancel = Theme.Flat("Cancel");
        cancel.IsCancel = true;
        ok.Click += (_, _) =>
        {
            if (!int.TryParse(width.Text, out var w) || !int.TryParse(height.Text, out var h) || w < 1 || h < 1)
            {
                error.Text = "Width and height must be whole numbers above zero.";
                return;
            }
            var bad = keys.Values.Append(recordKey).Append(pauseKey).Append(scrollKey).Append(textKey)
                .Where(k => k.Text.Trim().Length > 0 && !Hotkey.TryParse(k.Text, out _)).ToList();
            if (bad.Count > 0)
            {
                error.Text = $"Not a usable hotkey: {bad[0].Text}. Try something like Ctrl+Shift+F1.";
                return;
            }
            settings.SaveFolder = folder.Text.Trim();
            settings.Format = (ImageFormatKind)format.SelectedItem;
            settings.FixedWidth = w;
            settings.FixedHeight = h;
            settings.ScrollHotkey = scrollKey.Text.Trim();
            settings.TextHotkey = textKey.Text.Trim();
            settings.RecordHotkey = recordKey.Text.Trim();
            settings.PauseHotkey = pauseKey.Text.Trim();
            foreach (var (mode, box) in keys) settings.Hotkeys[mode] = box.Text.Trim();
            DialogResult = true;
        };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var root = new StackPanel();
        root.Children.Add(grid);
        error.Margin = new Thickness(15, 0, 15, 0);
        root.Children.Add(error);
        buttons.Margin = new Thickness(12);
        root.Children.Add(buttons);
        // The list is taller than small screens.
        Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        MaxHeight = SystemParameters.WorkArea.Height;
    }
}
