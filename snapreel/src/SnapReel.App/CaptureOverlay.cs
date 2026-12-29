using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SnapReel.Core;
using CaptureMode = SnapReel.Core.CaptureMode;
using static SnapReel.App.NativeMethods;

namespace SnapReel.App;

/// <summary>
/// Full-desktop window showing the frozen screen, on which the user selects what to capture.
/// Selection is tracked in physical pixels so mixed-DPI monitors stay accurate.
/// </summary>
internal sealed class CaptureOverlay : Window
{
    private readonly Snapshot _snapshot;
    private readonly CaptureMode _mode;
    private readonly Settings _settings;
    private readonly List<WindowInfo> _windows;
    private readonly Surface _surface;
    private readonly List<PixelPoint> _path = new();
    private PixelPoint _start;
    private bool _dragging;
    private bool _searching;
    private PixelPoint? _pending;
    private PixelRect _selection;
    private BitmapSource? _result;
    private PixelRect _area;

    private CaptureOverlay(Snapshot snapshot, CaptureMode mode, Settings settings, List<WindowInfo> windows)
    {
        _snapshot = snapshot;
        _mode = mode;
        _settings = settings;
        _windows = windows;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Title = "SnapReel selection";
        Cursor = Cursors.Cross;
        _surface = new Surface(this);
        var grid = new Grid();
        grid.Children.Add(new Image { Source = snapshot.Image, Stretch = Stretch.Fill });
        grid.Children.Add(_surface);
        Content = grid;

        SourceInitialized += (_, _) =>
        {
            var source = (HwndSource)PresentationSource.FromVisual(this)!;
            // Keep the window at desktop size when it straddles monitors with different scaling.
            source.AddHook((IntPtr _, int msg, IntPtr _, IntPtr _, ref bool handled) =>
            {
                handled = msg == WM_DPICHANGED;
                return IntPtr.Zero;
            });
            Place();
        };
        Loaded += (_, _) =>
        {
            Place();
            Activate();
            SetForegroundWindow(new WindowInteropHelper(this).Handle);
            Track(Desktop.Cursor);
        };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        MouseRightButtonUp += (_, _) => Close();
        MouseLeftButtonDown += OnDown;
        MouseMove += (_, _) => Track(Desktop.Cursor);
        MouseLeftButtonUp += OnUp;
    }

    /// <summary>Returns the captured picture, or null when the user cancels.</summary>
    public static BitmapSource? Select(Snapshot snapshot, CaptureMode mode, Settings settings, List<WindowInfo> windows)
    {
        var overlay = new CaptureOverlay(snapshot, mode, settings, windows);
        overlay.ShowDialog();
        return overlay._result;
    }

    /// <summary>Lets the user pick an area of the screen; returns null when cancelled.</summary>
    public static PixelRect? SelectArea(Snapshot snapshot, CaptureMode mode, Settings settings, List<WindowInfo> windows)
    {
        var overlay = new CaptureOverlay(snapshot, mode, settings, windows);
        overlay.ShowDialog();
        return overlay._result is null ? null : overlay._area;
    }

    private void Place()
    {
        var b = _snapshot.Bounds;
        SetWindowPos(new WindowInteropHelper(this).Handle, new IntPtr(-1), b.X, b.Y, b.Width, b.Height, 0x0040);
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (_mode is not (CaptureMode.Rectangle or CaptureMode.Freehand)) return;
        _start = Desktop.Cursor;
        _dragging = true;
        _path.Clear();
        _path.Add(_start);
        CaptureMouse();
    }

    private void Track(PixelPoint p)
    {
        switch (_mode)
        {
            case CaptureMode.Rectangle when _dragging:
                _selection = PixelRect.FromDrag(_start, p);
                break;
            case CaptureMode.Freehand when _dragging:
                if (_path[^1] != p) _path.Add(p);
                _selection = PixelRect.BoundingBox(_path);
                break;
            case CaptureMode.FixedSize:
                _selection = PixelRect.FixedAt(p, _settings.FixedWidth, _settings.FixedHeight, _snapshot.Bounds);
                break;
            case CaptureMode.Window:
                _selection = WindowPicker.TopmostAt(_windows, p)?.Bounds ?? default;
                break;
            case CaptureMode.Object:
                _ = FindElement(p);
                break;
        }
        _surface.InvalidateVisual();
    }

    /// <summary>Runs the slow automation search off the UI thread, keeping only the latest cursor position.</summary>
    private async Task FindElement(PixelPoint p)
    {
        _pending = p;
        if (_searching) return;
        _searching = true;
        while (_pending is { } next)
        {
            _pending = null;
            var window = WindowPicker.TopmostAt(_windows, next);
            _selection = window is null ? default : await Task.Run(() => Desktop.ElementAt(window, next));
            _surface.InvalidateVisual();
        }
        _searching = false;
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        var p = Desktop.Cursor;
        if (_mode is CaptureMode.Rectangle or CaptureMode.Freehand)
        {
            if (!_dragging) return;
            Track(p);
            _dragging = false;
            ReleaseMouseCapture();
            if (_selection.Width < 3 || _selection.Height < 3)
            {
                _selection = default; // a stray click: wait for a real drag
                _surface.InvalidateVisual();
                return;
            }
        }
        else if (_mode != CaptureMode.Object)
        {
            Track(p);
        }

        var r = _selection.Intersect(_snapshot.Bounds);
        if (r.IsEmpty) return;
        _area = r;
        _result = _mode == CaptureMode.Freehand ? ImageOutput.Mask(_snapshot.Crop(r), _path, r) : _snapshot.Crop(r);
        Close();
    }

    private sealed class Surface : FrameworkElement
    {
        private static readonly Brush Shade = new SolidColorBrush(Color.FromArgb(110, 0, 0, 0));
        private static readonly Brush LabelBack = new SolidColorBrush(Color.FromArgb(220, 20, 20, 20));
        private static readonly Pen Outline = new(new SolidColorBrush(Color.FromRgb(37, 99, 235)), 2);
        private readonly CaptureOverlay _owner;

        public Surface(CaptureOverlay owner) => _owner = owner;

        protected override void OnRender(DrawingContext dc)
        {
            var b = _owner._snapshot.Bounds;
            double sx = ActualWidth / b.Width, sy = ActualHeight / b.Height;
            Point Map(PixelPoint p) => new((p.X - b.X) * sx, (p.Y - b.Y) * sy);

            var all = new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight));
            Geometry? hole = null;
            var s = _owner._selection;
            if (_owner._mode == CaptureMode.Freehand)
            {
                if (_owner._path.Count > 2) hole = Shapes.Polygon(_owner._path.Select(Map).ToList());
            }
            else if (!s.IsEmpty)
            {
                hole = new RectangleGeometry(new Rect(Map(new(s.X, s.Y)), Map(new(s.Right, s.Bottom))));
            }

            dc.DrawGeometry(Shade, null, hole is null ? all : new CombinedGeometry(GeometryCombineMode.Exclude, all, hole));
            if (hole is null || s.IsEmpty) return;
            dc.DrawGeometry(null, Outline, hole);

            var text = new FormattedText($"{s.Width} × {s.Height}", CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, new Typeface("Segoe UI"), 13, Brushes.White,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            var at = Map(new(s.X, s.Y));
            at.Y = at.Y >= text.Height + 8 ? at.Y - text.Height - 8 : at.Y + 6;
            dc.DrawRoundedRectangle(LabelBack, null, new Rect(at.X, at.Y, text.Width + 12, text.Height + 4), 4, 4);
            dc.DrawText(text, new Point(at.X + 6, at.Y + 2));
        }
    }
}

internal static class Shapes
{
    public static Geometry Polygon(IReadOnlyList<Point> points)
    {
        var geometry = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var c = geometry.Open())
        {
            c.BeginFigure(points[0], true, true);
            c.PolyLineTo(points.Skip(1).ToList(), true, false);
        }
        geometry.Freeze();
        return geometry;
    }
}
