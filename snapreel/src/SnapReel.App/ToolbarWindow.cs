using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using SnapReel.Core;

namespace SnapReel.App;

/// <summary>The small floating capture panel.</summary>
internal sealed class ToolbarWindow : Window
{
    private readonly ComboBox _destination;

    /// <summary>Set when the application is really exiting; otherwise closing only hides to the tray.</summary>
    public bool Exiting { get; set; }

    public ToolbarWindow(Settings settings, Action<CaptureMode> capture, Action openSettings, Action destinationChanged, Action record, IReadOnlyList<(string Text, Action Run)> tools)
    {
        Theme.Apply(this);
        Title = "SnapReel";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.CanMinimize;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = 80;
        Top = 80;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (mode, name) in new[]
        {
            (CaptureMode.Window, "Window"), (CaptureMode.Object, "Object"), (CaptureMode.Rectangle, "Rectangle"),
            (CaptureMode.Freehand, "Freehand"), (CaptureMode.FixedSize, "Fixed size"), (CaptureMode.FullScreen, "Full screen"),
        })
        {
            var button = Theme.Flat(name, $"Capture {name.ToLowerInvariant()} ({settings.Hotkeys[mode]})");
            button.Click += (_, _) => capture(mode);
            buttons.Children.Add(button);
        }

        var recordButton = Theme.Flat("● Record", $"Record the screen ({settings.RecordHotkey})");
        recordButton.Foreground = System.Windows.Media.Brushes.Crimson;
        recordButton.Click += (_, _) => record();
        buttons.Children.Add(recordButton);

        _destination = new ComboBox { Width = 130, Margin = new Thickness(3), VerticalContentAlignment = VerticalAlignment.Center };
        _destination.Items.Add("Editor");
        _destination.Items.Add("Clipboard");
        _destination.Items.Add("Save to file");
        _destination.SelectedIndex = (int)settings.Destination;
        _destination.SelectionChanged += (_, _) =>
        {
            settings.Destination = (Destination)_destination.SelectedIndex;
            destinationChanged();
        };

        var more = Theme.Flat("Tools ▾", "Scrolling capture, text, colour picker, magnifier, ruler and more");
        var menu = new ContextMenu { PlacementTarget = more };
        foreach (var (text, run) in tools)
        {
            var item = new MenuItem { Header = text };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
        more.Click += (_, _) => menu.IsOpen = true;

        var options = Theme.Flat("Settings");
        options.Click += (_, _) => openSettings();

        var bottom = new DockPanel();
        DockPanel.SetDock(options, Dock.Right);
        bottom.Children.Add(options);
        DockPanel.SetDock(more, Dock.Right);
        bottom.Children.Add(more);
        var send = new StackPanel { Orientation = Orientation.Horizontal };
        send.Children.Add(Theme.Label("Send to"));
        send.Children.Add(_destination);
        bottom.Children.Add(send);

        var root = new StackPanel { Margin = new Thickness(8) };
        root.Children.Add(buttons);
        root.Children.Add(bottom);
        Content = root;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!Exiting)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnClosing(e);
    }
}
