using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using SnapReel.Core;

namespace SnapReel.App;

/// <summary>Shows a capture with copy and save actions. The phase 2 editor replaces this window.</summary>
internal sealed class PreviewWindow : Window
{
    public PreviewWindow(BitmapSource image, Settings settings)
    {
        Theme.Apply(this);
        Title = $"SnapReel: {image.PixelWidth} × {image.PixelHeight}";
        Width = Math.Clamp(image.PixelWidth + 60, 420, SystemParameters.WorkArea.Width * 0.8);
        Height = Math.Clamp(image.PixelHeight + 110, 300, SystemParameters.WorkArea.Height * 0.8);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var status = Theme.Label("");
        var copy = Theme.Flat("Copy", "Ctrl+C");
        var save = Theme.Flat("Save as…", "Ctrl+S");

        void CopyImage() => Try(status, () => { ImageOutput.Copy(image); status.Text = "Copied"; });
        void SaveImage()
        {
            var dialog = new SaveFileDialog
            {
                Filter = "PNG image|*.png|JPEG image|*.jpg|Bitmap|*.bmp|GIF image|*.gif",
                FilterIndex = (int)settings.Format + 1,
                FileName = Path.GetFileName(FileNaming.NextPath("", settings.Format, DateTime.Now, _ => false)),
            };
            if (dialog.ShowDialog(this) == true)
                Try(status, () => { ImageOutput.Save(image, dialog.FileName); status.Text = "Saved"; });
        }

        copy.Click += (_, _) => CopyImage();
        save.Click += (_, _) => SaveImage();
        PreviewKeyDown += (_, e) =>
        {
            var ctrl = (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) != 0;
            if (ctrl && e.Key == System.Windows.Input.Key.C) CopyImage();
            else if (ctrl && e.Key == System.Windows.Input.Key.S) SaveImage();
        };

        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 6, 8, 6) };
        bar.Children.Add(copy);
        bar.Children.Add(save);
        bar.Children.Add(status);

        var dock = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        dock.Children.Add(bar);
        dock.Children.Add(new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new Image { Source = image, Stretch = Stretch.None, Margin = new Thickness(8) },
        });
        Content = dock;
    }

    private static void Try(TextBlock status, Action action)
    {
        try { action(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or COMException or NotSupportedException)
        {
            status.Text = e.Message;
        }
    }
}
