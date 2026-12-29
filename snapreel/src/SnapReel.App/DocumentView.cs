using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SnapReel.Core;

namespace SnapReel.App;

internal enum Tool { Select, Arrow, Line, Rectangle, Ellipse, Pen, Text, Step, Highlight, Blur, Redact, Crop }

/// <summary>The current tool and its look, shared by all tabs. Each tool remembers its own colour.</summary>
internal sealed class ToolState
{
    public Tool Tool { get; set; } = Tool.Arrow;
    public double Thickness { get; set; } = 4;
    public double FontSize { get; set; } = 24;
    private readonly Dictionary<Tool, uint> _colors = new() { [Tool.Highlight] = 0xFFFFEB3B, [Tool.Redact] = 0xFF000000 };
    public uint Color
    {
        get => _colors.TryGetValue(Tool, out var c) ? c : 0xFFE53935;
        set => _colors[Tool] = value;
    }
}

/// <summary>One open picture: its canvas, undo history and mouse editing. One canvas unit is one image pixel.</summary>
internal sealed class DocumentView : ScrollViewer
{
    private readonly ToolState _tools;
    private readonly Surface _surface;
    private readonly Canvas _layer = new() { Background = Brushes.Transparent };
    private readonly ScaleTransform _scale = new(1, 1);
    private TextBox? _editing;
    private Annotation? _editedText;
    private PointD _textAt;

    private PointD _start;
    private bool _dragging;
    private Annotation? _draft;       // being drawn, moved or reshaped
    private Annotation? _original;    // as it was before the drag
    private int _handle;              // 0 moves the object, 1 drags A, 2 drags B
    private Rect _crop;
    private double _zoom = 1;

    public History<Picture> History { get; }
    public Guid? Selected { get; private set; }
    public string Name_ { get; }
    public Canvas Layer => _layer;
    public event Action? Changed;

    public DocumentView(BitmapSource image, string name, ToolState tools)
    {
        _tools = tools;
        Name_ = name;
        History = new History<Picture>(new Picture(image, new List<Annotation>()), 60);
        _surface = new Surface(this);
        _layer.Children.Add(_surface);
        _layer.LayoutTransform = _scale;
        _layer.HorizontalAlignment = HorizontalAlignment.Left;
        _layer.VerticalAlignment = VerticalAlignment.Top;
        _layer.Margin = new Thickness(12);
        Content = _layer;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Focusable = false;

        _layer.MouseLeftButtonDown += (_, e) => Down(Position(e), e.ClickCount);
        _layer.MouseMove += (_, e) => { if (_dragging) Drag(Position(e)); };
        _layer.MouseLeftButtonUp += (_, e) => Up(Position(e));
        _layer.LostMouseCapture += (_, _) => { if (_dragging) CancelDrag(); };
        Loaded += (_, _) => Apply();
        Apply();
    }

    public Picture Picture => History.Current;

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Apply();
    }

    /// <summary>100% shows one image pixel on one screen pixel, whatever the display scaling.</summary>
    public double Zoom
    {
        get => _zoom;
        set { _zoom = Math.Clamp(value, 0.1, 8); Apply(); Changed?.Invoke(); }
    }

    private void Apply()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        _scale.ScaleX = _zoom / dpi.DpiScaleX;
        _scale.ScaleY = _zoom / dpi.DpiScaleY;
        _surface.Width = _layer.Width = Picture.Image.PixelWidth;
        _surface.Height = _layer.Height = Picture.Image.PixelHeight;
        _surface.InvalidateVisual();
    }

    private PointD Position(MouseEventArgs e)
    {
        var p = e.GetPosition(_layer);
        return new PointD(p.X, p.Y);
    }

    private PointD Clamp(PointD p) =>
        new(Math.Clamp(p.X, 0, Picture.Image.PixelWidth), Math.Clamp(p.Y, 0, Picture.Image.PixelHeight));

    public void Commit(Picture next)
    {
        History.Push(next);
        Refresh();
    }

    private void Refresh()
    {
        if (Selected is { } id && Picture.Items.All(a => a.Id != id)) Selected = null;
        Apply();
        Changed?.Invoke();
    }

    public void Undo() { FinishText(); CancelDrag(); History.Undo(); Refresh(); }
    public void Redo() { FinishText(); CancelDrag(); History.Redo(); Refresh(); }

    public Annotation? SelectedItem => Picture.Items.FirstOrDefault(a => a.Id == Selected);

    private void Replace(Annotation item) =>
        Commit(Picture with { Items = Picture.Items.Select(a => a.Id == item.Id ? item : a).ToList() });

    public void Restyle(Func<Annotation, Annotation> change)
    {
        if (SelectedItem is not { } item) return;
        var next = change(item);
        if (next.Kind == AnnotationKind.Text) next = Measure(next, new PointD(next.Left, next.Top));
        if (next != item) Replace(next);
    }

    public void Delete()
    {
        if (Selected is not { } id) return;
        Selected = null;
        Commit(Picture with { Items = Picture.Items.Where(a => a.Id != id).ToList() });
    }

    public void Deselect()
    {
        Selected = null;
        _surface.InvalidateVisual();
        Changed?.Invoke();
    }

    private void Down(PointD p, int clicks)
    {
        if (_editing != null) { FinishText(); return; }
        _start = p;
        var reach = 8 / Math.Max(0.1, _zoom);
        switch (_tools.Tool)
        {
            case Tool.Select:
                var item = SelectedItem;
                _handle = 0;
                if (item is { HasHandles: true })
                    _handle = Near(p, item.A, reach) ? 1 : Near(p, item.B, reach) ? 2 : 0;
                if (_handle == 0)
                {
                    item = Picture.Items.LastOrDefault(a => a.Hit(p, reach / 2)); // front-most first
                    Selected = item?.Id;
                    Changed?.Invoke();
                }
                if (item is { Kind: AnnotationKind.Text } && clicks == 2) { BeginText(new(item.Left, item.Top), item); return; }
                _draft = _original = item;
                if (item is null) { _surface.InvalidateVisual(); return; }
                break;
            case Tool.Text:
                BeginText(p, null);
                return;
            case Tool.Step:
                Commit(Picture with { Items = Picture.Items.Append(New(AnnotationKind.Step, p, p) with
                    { Number = Annotation.NextStep(Picture.Items) }).ToList() });
                return;
            case Tool.Crop:
                _start = Clamp(p);
                _crop = Rect.Empty;
                break;
            default:
                var kind = Enum.Parse<AnnotationKind>(_tools.Tool.ToString());
                _original = null;
                _draft = New(kind, p, p);
                if (kind == AnnotationKind.Pen) _draft = _draft with { Points = [p] };
                break;
        }
        _dragging = true;
        _layer.CaptureMouse();
        _surface.InvalidateVisual();
    }

    private static bool Near(PointD a, PointD b, double reach) => Math.Abs(a.X - b.X) <= reach && Math.Abs(a.Y - b.Y) <= reach;

    private Annotation New(AnnotationKind kind, PointD a, PointD b) =>
        new(kind, a, b) { Color = _tools.Color, Thickness = _tools.Thickness, FontSize = _tools.FontSize };

    private void Drag(PointD p)
    {
        if (_tools.Tool == Tool.Crop)
        {
            var q = Clamp(p);
            _crop = new Rect(new Point(_start.X, _start.Y), new Point(q.X, q.Y));
        }
        else if (_original is { } o)
        {
            _draft = _handle switch
            {
                1 => o with { A = p },
                2 => o with { B = p },
                _ => o.Move(p.X - _start.X, p.Y - _start.Y),
            };
        }
        else if (_draft is { Kind: AnnotationKind.Pen } pen)
        {
            _draft = pen with { B = p, Points = pen.Points.Add(p) };
        }
        else if (_draft != null)
        {
            _draft = _draft with { B = p };
        }
        _surface.InvalidateVisual();
    }

    private void Up(PointD p)
    {
        if (!_dragging) return;
        Drag(p);
        _dragging = false;
        var (draft, original, crop) = (_draft, _original, _crop);
        _draft = _original = null;
        _layer.ReleaseMouseCapture();

        if (_tools.Tool == Tool.Crop)
        {
            _crop = Rect.Empty;
            var area = crop.IsEmpty ? default : new Int32Rect((int)Math.Round(crop.X), (int)Math.Round(crop.Y),
                (int)Math.Round(crop.Width), (int)Math.Round(crop.Height));
            if (area.Width >= 3 && area.Height >= 3) Commit(Images.Crop(Picture, area));
        }
        else if (original != null)
        {
            if (draft != null && (draft.A != original.A || draft.B != original.B)) Replace(draft);
        }
        else if (draft != null)
        {
            var size = Math.Max(Math.Abs(p.X - _start.X), Math.Abs(p.Y - _start.Y));
            if (size >= 3) Commit(Picture with { Items = Picture.Items.Append(draft).ToList() }); // ignore stray clicks
        }
        _surface.InvalidateVisual();
    }

    private void CancelDrag()
    {
        _dragging = false;
        _draft = _original = null;
        _crop = Rect.Empty;
        _surface.InvalidateVisual();
    }

    private void BeginText(PointD at, Annotation? existing)
    {
        _editedText = existing;
        _textAt = at;
        var color = existing?.Color ?? _tools.Color;
        _editing = new TextBox
        {
            Text = existing?.Text ?? "",
            AcceptsReturn = false,
            MinWidth = 60,
            FontFamily = new FontFamily("Segoe UI"),
            FontWeight = FontWeights.SemiBold,
            FontSize = existing?.FontSize ?? _tools.FontSize,
            Foreground = new SolidColorBrush(Color.FromRgb((byte)(color >> 16), (byte)(color >> 8), (byte)color)),
            Background = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(0),
        };
        Canvas.SetLeft(_editing, at.X - 3);
        Canvas.SetTop(_editing, at.Y - 1);
        _editing.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { RemoveEditor(); e.Handled = true; }
            else if (e.Key == Key.Enter)
            {
                if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
                {
                    var caret = _editing!.CaretIndex;
                    _editing.Text = _editing.Text.Insert(caret, "\n");
                    _editing.CaretIndex = caret + 1;
                }
                else FinishText();
                e.Handled = true;
            }
        };
        _layer.Children.Add(_editing);
        var box = _editing;
        Dispatcher.BeginInvoke(() => box.Focus());
        _surface.InvalidateVisual();
    }

    private void RemoveEditor()
    {
        if (_editing is null) return;
        _layer.Children.Remove(_editing);
        _editing = null;
        _editedText = null;
        _surface.InvalidateVisual();
    }

    /// <summary>Turns what was typed into a text object. Called before saving, so nothing typed is lost.</summary>
    public void FinishText()
    {
        if (_editing is null) return;
        var (value, existing) = (_editing.Text.TrimEnd(), _editedText);
        RemoveEditor();
        if (existing != null)
        {
            if (value.Length == 0) { Selected = existing.Id; Delete(); }
            else if (value != existing.Text) Replace(Measure(existing with { Text = value }, new(existing.Left, existing.Top)));
        }
        else if (value.Length > 0)
        {
            var item = Measure(New(AnnotationKind.Text, _textAt, _textAt) with { Text = value }, _textAt);
            Commit(Picture with { Items = Picture.Items.Append(item).ToList() });
        }
    }

    private static Annotation Measure(Annotation text, PointD topLeft)
    {
        var f = Renderer.Format(text.Text, text.FontSize, Brushes.Black);
        return text with { A = topLeft, B = new(topLeft.X + f.WidthIncludingTrailingWhitespace, topLeft.Y + f.Height) };
    }

    private sealed class Surface : FrameworkElement
    {
        private static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(37, 99, 235));
        private readonly DocumentView _view;

        public Surface(DocumentView view)
        {
            _view = view;
            ClipToBounds = true;
        }

        protected override void OnRender(DrawingContext dc)
        {
            var picture = _view.Picture;
            var items = picture.Items.Where(a => a.Id != _view._editedText?.Id);
            if (_view._draft is { } draft)
                items = _view._original is null ? items.Append(draft) : items.Select(a => a.Id == draft.Id ? draft : a);
            var shown = picture with { Items = items.ToList() };
            Renderer.Draw(dc, shown);

            // Guides below are for the screen only and never reach the exported picture.
            var line = 1.5 / _view._zoom;
            if (shown.Items.FirstOrDefault(a => a.Id == _view.Selected) is { } s)
            {
                var pen = new Pen(Accent, line) { DashStyle = DashStyles.Dash };
                var r = s.Kind == AnnotationKind.Step
                    ? new Rect(s.A.X - s.StepRadius, s.A.Y - s.StepRadius, s.StepRadius * 2, s.StepRadius * 2)
                    : s.Kind == AnnotationKind.Pen && s.Points.Length > 0
                        ? new Rect(new Point(s.Points.Min(p => p.X), s.Points.Min(p => p.Y)),
                                   new Point(s.Points.Max(p => p.X), s.Points.Max(p => p.Y)))
                        : new Rect(s.Left, s.Top, s.Width, s.Height);
                r.Inflate(4 / _view._zoom, 4 / _view._zoom);
                dc.DrawRectangle(null, pen, r);
                if (s.HasHandles)
                    foreach (var p in new[] { s.A, s.B })
                        dc.DrawEllipse(Brushes.White, new Pen(Accent, line), new Point(p.X, p.Y), 5 / _view._zoom, 5 / _view._zoom);
            }
            if (!_view._crop.IsEmpty)
            {
                var all = new RectangleGeometry(new Rect(0, 0, picture.Image.PixelWidth, picture.Image.PixelHeight));
                dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)), null,
                    new CombinedGeometry(GeometryCombineMode.Exclude, all, new RectangleGeometry(_view._crop)));
                dc.DrawRectangle(null, new Pen(Accent, line), _view._crop);
            }
        }
    }
}
