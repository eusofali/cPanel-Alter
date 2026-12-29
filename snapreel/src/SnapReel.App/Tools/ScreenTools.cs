using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SnapReel.Core;

namespace SnapReel.App.Tools;

internal static class ToolWindows
{
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);

    /// <summary>Leaves a window out of screen captures and recordings.</summary>
    public static void HideFromCapture(Window window) =>
        window.SourceInitialized += (_, _) => SetWindowDisplayAffinity(new WindowInteropHelper(window).Handle, 0x11);

    public static void SetClipboardText(string text)
    {
        try { Clipboard.SetDataObject(text, true); }
        catch (COMException) { MessageBox.Show("The clipboard is busy. Please try again.", "SnapReel"); }
    }
}

/// <summary>A picture that stays on top of other windows.</summary>
internal sealed class PinWindow : Window
{
    private static readonly List<PinWindow> Open = new();
    private readonly double _width, _height;
    private double _zoom = 1;

    public PinWindow(BitmapSource image)
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Title = "SnapReel pin";
        ToolTip = "Drag to move · wheel to zoom · Ctrl+wheel to fade · double-click or Esc to close";

        var screen = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        var dpi = screen.Width / SystemParameters.PrimaryScreenWidth;
        _width = image.PixelWidth / dpi;
        _height = image.PixelHeight / dpi;
        _zoom = Math.Min(1, Math.Min(SystemParameters.WorkArea.Width * 0.9 / _width, SystemParameters.WorkArea.Height * 0.9 / _height));
        var picture = new Image { Source = image, Stretch = Stretch.Fill, Width = _width * _zoom, Height = _height * _zoom };
        Content = new Border { BorderBrush = new SolidColorBrush(Color.FromRgb(37, 99, 235)), BorderThickness = new Thickness(1), Child = picture };

        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) Close();
            else if (e.LeftButton == MouseButtonState.Pressed) DragMove();
        };
        MouseWheel += (_, e) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
                Opacity = Math.Clamp(Opacity + Math.Sign(e.Delta) * 0.1, 0.2, 1);
            else
            {
                _zoom = Math.Clamp(_zoom * (e.Delta > 0 ? 1.1 : 1 / 1.1), 0.1, 5);
                picture.Width = _width * _zoom;
                picture.Height = _height * _zoom;
            }
        };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };

        var menu = new ContextMenu();
        void Item(string text, Action action)
        {
            var item = new MenuItem { Header = text };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Item("Copy", () =>
        {
            try { ImageOutput.Copy(image); }
            catch (COMException) { MessageBox.Show("The clipboard is busy. Please try again.", "SnapReel"); }
        });
        Item("Close", Close);
        Item("Close all pins", () => Open.ToList().ForEach(w => w.Close()));
        ContextMenu = menu;
        Open.Add(this);
        Closed += (_, _) => Open.Remove(this);
    }
}

/// <summary>Picks a colour from the frozen screen, with an enlarged view under the pointer.</summary>
internal sealed class ColorPickerWindow : Window
{
    private readonly Snapshot _snapshot;
    private readonly Canvas _canvas = new();
    private readonly Image _loupe = new() { Width = 132, Height = 132, Stretch = Stretch.Fill };
    private readonly Border _card;
    private readonly Border _swatch = new() { Width = 18, Height = 18, Margin = new Thickness(0, 0, 6, 0) };
    private readonly TextBlock _value = new() { Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };

    public string? Picked { get; private set; }

    public ColorPickerWindow(Snapshot snapshot)
    {
        _snapshot = snapshot;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Cursor = Cursors.Cross;
        Title = "SnapReel colour picker";
        RenderOptions.SetBitmapScalingMode(_loupe, BitmapScalingMode.NearestNeighbor);

        var centre = new Grid();
        centre.Children.Add(_loupe);
        centre.Children.Add(new Border { Width = 12, Height = 12, BorderBrush = Brushes.Red, BorderThickness = new Thickness(1) });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4) };
        row.Children.Add(_swatch);
        row.Children.Add(_value);
        var stack = new StackPanel();
        stack.Children.Add(centre);
        stack.Children.Add(row);
        _card = new Border { Background = new SolidColorBrush(Color.FromRgb(32, 33, 36)), Child = stack, Width = 140, Padding = new Thickness(4) };
        _canvas.Children.Add(_card);

        var root = new Grid();
        root.Children.Add(new Image { Source = snapshot.Image, Stretch = Stretch.Fill });
        root.Children.Add(_canvas);
        Content = root;

        void Place()
        {
            var b = snapshot.Bounds;
            NativeMethods.SetWindowPos(new WindowInteropHelper(this).Handle, new IntPtr(-1), b.X, b.Y, b.Width, b.Height, 0x0040);
        }
        SourceInitialized += (_, _) => Place();
        Loaded += (_, _) => { Place(); Activate(); Track(); };
        MouseMove += (_, _) => Track();
        MouseLeftButtonUp += (_, _) => { Picked = Hex(Desktop.Cursor); Close(); };
        MouseRightButtonUp += (_, _) => Close();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private string Hex(PixelPoint p)
    {
        var pixels = Images.Pixels(_snapshot.Crop(new PixelRect(p.X, p.Y, 1, 1)));
        return $"#{pixels[2]:X2}{pixels[1]:X2}{pixels[0]:X2}";
    }

    private void Track()
    {
        var p = Desktop.Cursor;
        var b = _snapshot.Bounds;
        if (!b.Contains(p) || ActualWidth <= 0) return;
        var around = new PixelRect(p.X - 5, p.Y - 5, 11, 11).Intersect(b);
        _loupe.Source = _snapshot.Crop(around);
        var hex = Hex(p);
        _value.Text = hex;
        _swatch.Background = (Brush)new BrushConverter().ConvertFromString(hex)!;
        var x = (p.X - b.X) * ActualWidth / b.Width;
        var y = (p.Y - b.Y) * ActualHeight / b.Height;
        Canvas.SetLeft(_card, x + 180 > ActualWidth ? x - 160 : x + 24);
        Canvas.SetTop(_card, y + 200 > ActualHeight ? y - 190 : y + 24);
    }
}

/// <summary>A movable window showing the area around the pointer, enlarged.</summary>
internal sealed class MagnifierWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(50) };

    public MagnifierWindow()
    {
        Theme.Apply(this);
        Title = "SnapReel magnifier";
        Width = 360;
        Height = 300;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = SystemParameters.WorkArea.Right - 380;
        Top = SystemParameters.WorkArea.Top + 20;
        ToolWindows.HideFromCapture(this); // or it would magnify itself

        var zoom = new ComboBox { ItemsSource = new[] { 2, 4, 8, 16 }, SelectedItem = 4, Width = 70, Margin = new Thickness(3) };
        var info = Theme.Label("");
        var bar = new StackPanel { Orientation = Orientation.Horizontal };
        bar.Children.Add(Theme.Label("Zoom"));
        bar.Children.Add(zoom);
        bar.Children.Add(info);
        var view = new Image { Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(view, BitmapScalingMode.NearestNeighbor);
        var dock = new DockPanel();
        DockPanel.SetDock(bar, Dock.Bottom);
        dock.Children.Add(bar);
        dock.Children.Add(view);
        Content = dock;

        _timer.Tick += (_, _) =>
        {
            var p = Desktop.Cursor;
            var factor = (int)zoom.SelectedItem;
            var (w, h) = (Math.Max(4, (int)view.ActualWidth / factor), Math.Max(4, (int)view.ActualHeight / factor));
            var around = new PixelRect(p.X - w / 2, p.Y - h / 2, w, h).Intersect(Desktop.VirtualBounds);
            if (around.IsEmpty) return;
            try { view.Source = Desktop.Grab().Crop(around); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or ArgumentException) { return; }
            info.Text = $"{p.X}, {p.Y}";
        };
        Loaded += (_, _) => _timer.Start();
        Closed += (_, _) => _timer.Stop();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }
}

/// <summary>An on-screen ruler marked in real screen pixels.</summary>
internal sealed class RulerWindow : Window
{
    private const double Thick = 56;
    private bool _vertical;
    private double _length = 600;
    private readonly Marks _marks;

    public RulerWindow()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = new SolidColorBrush(Color.FromArgb(225, 255, 236, 130));
        ShowInTaskbar = false;
        Topmost = true;
        Title = "SnapReel ruler";
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ToolTip = "Drag to move · wheel or arrow keys to resize · R turns it · Esc closes";
        _marks = new Marks(this);
        Content = _marks;
        Apply();

        MouseLeftButtonDown += (_, e) => { if (e.LeftButton == MouseButtonState.Pressed) DragMove(); };
        MouseDoubleClick += (_, _) => Turn();
        MouseWheel += (_, e) => Grow(Math.Sign(e.Delta) * 20);
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
            else if (e.Key == Key.R) Turn();
            else if (e.Key is Key.Right or Key.Down) Grow(1);
            else if (e.Key is Key.Left or Key.Up) Grow(-1);
        };
    }

    private void Turn() { _vertical = !_vertical; Apply(); }
    private void Grow(double by) { _length = Math.Clamp(_length + by, 80, 4000); Apply(); }

    private void Apply()
    {
        Width = _vertical ? Thick : _length;
        Height = _vertical ? _length : Thick;
        _marks.InvalidateVisual();
    }

    private sealed class Marks : FrameworkElement
    {
        private readonly RulerWindow _owner;
        public Marks(RulerWindow owner) => _owner = owner;

        protected override void OnRender(DrawingContext dc)
        {
            var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            var vertical = _owner._vertical;
            var pixels = (int)Math.Round(_owner._length * dpi);
            var pen = new Pen(Brushes.Black, 1 / dpi);
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            for (var p = 0; p <= pixels; p += 10)
            {
                var at = p / dpi;
                var tick = p % 100 == 0 ? 18 : p % 50 == 0 ? 13 : 7;
                dc.DrawLine(pen, vertical ? new Point(0, at) : new Point(at, 0), vertical ? new Point(tick, at) : new Point(at, tick));
                if (p % 100 == 0 && p > 0 && p < pixels - 20)
                    dc.DrawText(Text(p.ToString(CultureInfo.CurrentCulture), dpi),
                        vertical ? new Point(20, at - 8) : new Point(at - 10, 20));
            }
            dc.DrawText(Text($"{pixels} px", dpi), vertical ? new Point(6, RenderSize.Height - 18) : new Point(6, Thick - 18));
        }

        private static FormattedText Text(string s, double dpi) => new(s, CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, Brushes.Black, dpi);
    }
}

/// <summary>Saves the screen or a chosen area again and again until stopped.</summary>
internal sealed class AutoCaptureWindow : Window
{
    private readonly Settings _settings;
    private readonly DispatcherTimer _timer = new();
    private readonly PixelRect _area;

    public int Saved { get; private set; }

    public AutoCaptureWindow(Settings settings, PixelRect area, int seconds)
    {
        _settings = settings;
        _area = area;
        Theme.Apply(this);
        Title = "SnapReel auto capture";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.CanMinimize;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = SystemParameters.WorkArea.Right - 330;
        Top = SystemParameters.WorkArea.Bottom - 120;
        ToolWindows.HideFromCapture(this);

        var status = Theme.Label("");
        status.MinWidth = 220;
        var stop = Theme.Flat("Stop");
        stop.Click += (_, _) => Close();
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8) };
        row.Children.Add(status);
        row.Children.Add(stop);
        Content = row;

        _timer.Interval = TimeSpan.FromSeconds(seconds);
        void Take()
        {
            try
            {
                ImageOutput.AutoSave(Desktop.Grab().Crop(_area), _settings);
                status.Text = $"{++Saved} saved, one every {seconds} s";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException
                                          or System.ComponentModel.Win32Exception or ArgumentException)
            {
                status.Text = "Could not save: " + e.Message;
            }
        }
        _timer.Tick += (_, _) => Take();
        Loaded += (_, _) => { Take(); _timer.Start(); };
        Closed += (_, _) => _timer.Stop();
    }
}

/// <summary>Asks how often to capture, and what.</summary>
internal sealed class AutoCaptureDialog : Window
{
    public bool FullScreen { get; private set; }

    public AutoCaptureDialog(Settings settings)
    {
        Theme.Apply(this);
        Title = "SnapReel: auto capture";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var seconds = new TextBox { Text = settings.AutoCaptureSeconds.ToString(CultureInfo.CurrentCulture), Width = 70, Margin = new Thickness(3) };
        var area = new ComboBox { ItemsSource = new[] { "Full screen", "A rectangle I choose" }, SelectedIndex = 0, Width = 180, Margin = new Thickness(3) };
        var error = Theme.Label("");
        var ok = Theme.Flat("Start");
        ok.IsDefault = true;
        var cancel = Theme.Flat("Cancel");
        cancel.IsCancel = true;
        ok.Click += (_, _) =>
        {
            if (!int.TryParse(seconds.Text, out var s) || s is < 1 or > 86400) { error.Text = "Enter 1 to 86400 seconds."; return; }
            settings.AutoCaptureSeconds = s;
            FullScreen = area.SelectedIndex == 0;
            DialogResult = true;
        };

        var root = new StackPanel { Margin = new Thickness(14) };
        foreach (var row in new[] { new UIElement[] { Theme.Label("Capture"), area }, new UIElement[] { Theme.Label("Every (seconds)"), seconds } })
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var child in row) line.Children.Add(child);
            root.Children.Add(line);
        }
        root.Children.Add(Theme.Label("Pictures are saved to your save folder until you press Stop."));
        root.Children.Add(error);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);
        Content = root;
    }
}
