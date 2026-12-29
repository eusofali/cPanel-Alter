using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using SnapReel.Core;

namespace SnapReel.App;

/// <summary>The image editor: one tab per picture. Closing the window hides it and keeps the tabs.</summary>
internal sealed class EditorWindow : Window
{
    private readonly Settings _settings;
    private readonly ToolState _tools = new();
    private readonly TabControl _tabs = new() { Margin = new Thickness(6, 0, 6, 0) };
    private readonly Dictionary<Tool, ToggleButton> _toolButtons = new();
    private readonly Button _undo, _redo;
    private readonly ComboBox _thickness, _fontSize;
    private readonly List<Button> _swatches = new();
    private readonly TextBlock _status = Theme.Label("");
    private int _count;

    public bool Exiting { get; set; }

    /// <summary>True while a dialog is open; captures wait until it is closed.</summary>
    public bool InDialog { get; private set; }

    public DocumentView? Active => (_tabs.SelectedItem as TabItem)?.Content as DocumentView;

    public EditorWindow(Settings settings)
    {
        _settings = settings;
        Theme.Apply(this);
        Title = "SnapReel editor";
        Width = Math.Min(1100, SystemParameters.WorkArea.Width * 0.95);
        Height = Math.Min(760, SystemParameters.WorkArea.Height * 0.95);
        MinWidth = 640;
        MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var files = new WrapPanel();
        Button Command(Panel panel, string text, string? tip, Action action)
        {
            var b = Theme.Flat(text, tip);
            b.Focusable = false;
            b.Click += (_, _) => action();
            panel.Children.Add(b);
            return b;
        }
        Command(files, "Open…", "Ctrl+O", OpenFile);
        Command(files, "Save as…", "Ctrl+S", () => Save(Active));
        Command(files, "Copy", "Ctrl+C", Copy);
        _undo = Command(files, "Undo", "Ctrl+Z", () => Active?.Undo());
        _redo = Command(files, "Redo", "Ctrl+Y", () => Active?.Redo());
        Command(files, "Resize…", null, Resize);
        Command(files, "Rotate left", null, () => Edit(p => Images.Rotate(p, false)));
        Command(files, "Rotate right", null, () => Edit(p => Images.Rotate(p, true)));
        Command(files, "Brightness…", "Brightness and contrast", Adjust);
        Command(files, "Sharpen", null, () => Edit(Images.Sharpen));
        Button? effects = null;
        effects = Command(files, "Effects ▾", "Shadow, frame, edges, caption and watermark", () => Menu(effects!,
            ("Drop shadow", () => Edit(p => Images.Apply(p, PictureEffect.DropShadow))),
            ("Frame", () => Edit(p => Images.Apply(p, PictureEffect.Frame))),
            ("Torn bottom edge", () => Edit(p => Images.Apply(p, PictureEffect.TornEdge))),
            ("Faded edges", () => Edit(p => Images.Apply(p, PictureEffect.FadeEdge))),
            ("Caption…", () => AddText(PictureEffect.Caption)),
            ("Watermark…", () => AddText(PictureEffect.Watermark))));
        Command(files, "Read text", "Recognise the text in this picture", ReadText);
        Command(files, "Pin", "Keep this picture on top of other windows", () =>
        {
            if (Active is not { } view) return;
            view.FinishText();
            new Tools.PinWindow(Renderer.Flatten(view.Picture)).Show();
        });
        Command(files, "All tabs to PDF…", "One page for each open picture", SaveAllAsPdf);
        Command(files, "Zoom −", null, () => ZoomBy(1 / 1.25));
        Command(files, "100%", null, () => { if (Active is { } d) d.Zoom = 1; });
        Command(files, "Zoom +", null, () => ZoomBy(1.25));

        var tools = new WrapPanel();
        foreach (var tool in Enum.GetValues<Tool>())
        {
            var b = Theme.Toggle(tool == Tool.Step ? "Step number" : tool.ToString(), tool switch
            {
                Tool.Blur => "Pixelates an area. To hide secrets completely, use Redact.",
                Tool.Text => "Click to type. Enter finishes, Shift+Enter starts a new line.",
                Tool.Select => "Move, reshape or delete objects. Double-click text to edit it.",
                _ => null,
            });
            b.Focusable = false;
            b.Click += (_, _) => Choose(tool);
            _toolButtons[tool] = b;
            tools.Children.Add(b);
        }

        var style = new WrapPanel();
        foreach (var color in new uint[] { 0xFFE53935, 0xFFFB8C00, 0xFFFFEB3B, 0xFF43A047, 0xFF1E88E5, 0xFF8E24AA, 0xFF000000, 0xFFFFFFFF })
        {
            var swatch = new Button
            {
                Width = 24, Height = 24, Margin = new Thickness(2), Focusable = false, Tag = color,
                Background = new SolidColorBrush(Color.FromRgb((byte)(color >> 16), (byte)(color >> 8), (byte)color)),
                BorderBrush = Theme.Edge,
            };
            swatch.Click += (_, _) =>
            {
                _tools.Color = color;
                Active?.Restyle(a => a with { Color = color });
                Sync();
            };
            _swatches.Add(swatch);
            style.Children.Add(swatch);
        }
        ComboBox Choice(string label, double[] values, double current, Action<double> apply)
        {
            var box = new ComboBox { ItemsSource = values, SelectedItem = current, Width = 62, Margin = new Thickness(3), Focusable = false };
            box.SelectionChanged += (_, _) => { if (box.SelectedItem is double v) apply(v); };
            style.Children.Add(Theme.Label(label));
            style.Children.Add(box);
            return box;
        }
        _thickness = Choice("Line", new double[] { 2, 4, 6, 10, 16 }, _tools.Thickness, v =>
        {
            _tools.Thickness = v;
            Active?.Restyle(a => a with { Thickness = v });
        });
        _fontSize = Choice("Text size", new double[] { 14, 18, 24, 32, 48, 72 }, _tools.FontSize, v =>
        {
            _tools.FontSize = v;
            Active?.Restyle(a => a with { FontSize = v });
        });
        style.Children.Add(_status);

        var bars = new StackPanel { Margin = new Thickness(6) };
        bars.Children.Add(files);
        bars.Children.Add(tools);
        bars.Children.Add(style);

        var dock = new DockPanel();
        DockPanel.SetDock(bars, Dock.Top);
        dock.Children.Add(bars);
        dock.Children.Add(_tabs);
        Content = dock;

        _tabs.SelectionChanged += (_, e) => { if (e.Source == _tabs) Sync(); };
        PreviewKeyDown += OnKey;
        Choose(_tools.Tool);
    }

    public void Reveal()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    public void AddCapture(BitmapSource image)
    {
        Add(image, $"Capture {++_count}");
        Reveal();
    }

    public DocumentView Add(BitmapSource image, string name)
    {
        Active?.FinishText();
        var view = new DocumentView(image, name, _tools);
        var title = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var close = new Button
        {
            Content = "✕", Focusable = false, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            Margin = new Thickness(6, 0, 0, 0), ToolTip = "Close (Ctrl+W)",
        };
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(title);
        header.Children.Add(close);
        var tab = new TabItem { Header = header, Content = view };
        close.Click += (_, _) => Close(tab);
        view.Changed += () => Sync();
        view.Changed += () => title.Text = view.Name_ + (view.History.IsDirty ? " •" : "");
        title.Text = name + " •";
        _tabs.Items.Add(tab);
        _tabs.SelectedItem = tab;
        Sync();
        return view;
    }

    public void Choose(Tool tool)
    {
        Active?.FinishText();
        _tools.Tool = tool;
        if (tool != Tool.Select) Active?.Deselect();
        foreach (var (t, b) in _toolButtons) b.IsChecked = t == tool;
        Sync();
    }

    private void Sync()
    {
        var view = Active;
        _undo.IsEnabled = view?.History.CanUndo == true;
        _redo.IsEnabled = view?.History.CanRedo == true;
        foreach (var b in _swatches) b.BorderThickness = new Thickness((uint)b.Tag == _tools.Color ? 4 : 1);
        _status.Text = view is null
            ? "Take a capture or open an image."
            : $"{view.Picture.Image.PixelWidth} × {view.Picture.Image.PixelHeight} px · {view.Zoom:P0}";
    }

    private void ZoomBy(double factor)
    {
        if (Active is { } view) view.Zoom *= factor;
    }

    private void Edit(Func<Picture, Picture> change)
    {
        if (Active is not { } view) return;
        view.FinishText();
        Try(() => view.Commit(change(view.Picture)));
    }

    private void Resize()
    {
        if (Active is not { } view) return;
        view.FinishText();
        var size = Modal(() => Dialogs.Resize(this, view.Picture.Image.PixelWidth, view.Picture.Image.PixelHeight));
        if (size is { } s && (s.Width != view.Picture.Image.PixelWidth || s.Height != view.Picture.Image.PixelHeight))
            Edit(p => Images.Resize(p, s.Width, s.Height));
    }

    private void Adjust()
    {
        if (Active is not { } view) return;
        view.FinishText();
        var tab = (TabItem)_tabs.SelectedItem;
        // Preview in a temporary view, so dragging the sliders adds nothing to the undo history.
        var preview = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(12), Source = view.Picture.Image };
        tab.Content = preview;
        (int Brightness, int Contrast)? result;
        try
        {
            result = Modal(() => Dialogs.Adjust(this, (b, c) => preview.Source = Images.Adjust(view.Picture, b, c).Image));
        }
        finally
        {
            tab.Content = view;
        }
        if (result is { } r && (r.Brightness != 0 || r.Contrast != 0)) Edit(p => Images.Adjust(p, r.Brightness, r.Contrast));
    }

    public void OpenFile()
    {
        var dialog = new OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|All files|*.*" };
        if (!Modal(() => dialog.ShowDialog() == true)) return;
        Try(() =>
        {
            var view = Add(Images.Load(dialog.FileName), Path.GetFileName(dialog.FileName));
            view.History.MarkSaved();
            view.Zoom = 1; // refreshes the tab title
            Reveal();
        });
    }

    private static void Menu(Button owner, params (string Text, Action Run)[] items)
    {
        var menu = new ContextMenu { PlacementTarget = owner, Placement = PlacementMode.Bottom };
        foreach (var (text, run) in items)
        {
            var item = new MenuItem { Header = text };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void AddText(PictureEffect effect)
    {
        if (Active is null) return;
        var watermark = effect == PictureEffect.Watermark;
        var text = Modal(() => Dialogs.AskText(this, watermark ? "Watermark" : "Caption",
            watermark ? "Text for the bottom-right corner" : "Text shown under the picture", watermark ? _settings.Watermark : ""));
        if (text is null) return;
        if (watermark) _settings.Watermark = text; // offered again next time
        Edit(p => Images.Apply(p, effect, text));
    }

    private async void ReadText()
    {
        if (Active is not { } view) return;
        view.FinishText();
        _status.Text = "Reading text…";
        try
        {
            var text = await Tools.Ocr.Read(Renderer.Flatten(view.Picture));
            if (text.Length == 0) _status.Text = "No text was found.";
            else
            {
                Dialogs.Text(text);
                Sync();
            }
        }
        catch (Exception e) when (e is InvalidOperationException or COMException or ArgumentException)
        {
            Sync();
            Modal(() => MessageBox.Show(this, e.Message, "SnapReel"));
        }
    }

    private void SaveAllAsPdf()
    {
        var views = _tabs.Items.OfType<TabItem>().Select(t => t.Content).OfType<DocumentView>().ToList();
        if (views.Count == 0) return;
        views.ForEach(v => v.FinishText());
        var dialog = new SaveFileDialog { Filter = "PDF document|*.pdf", FileName = "SnapReel.pdf" };
        if (!Modal(() => dialog.ShowDialog(this) == true)) return;
        Try(() =>
        {
            ImageOutput.SavePdf(views.Select(v => Renderer.Flatten(v.Picture)), dialog.FileName);
            foreach (var v in views)
            {
                v.History.MarkSaved();
                v.Zoom = v.Zoom; // refreshes the tab title
            }
            _status.Text = $"Saved {views.Count} page(s)";
        });
    }

    private void Paste()
    {
        Try(() =>
        {
            if (Clipboard.GetImage() is { } image) Add(Images.Normalize(image), $"Pasted {++_count}");
        });
    }

    private void Copy()
    {
        if (Active is not { } view) return;
        view.FinishText();
        Try(() =>
        {
            ImageOutput.Copy(Renderer.Flatten(view.Picture));
            view.History.MarkSaved();
            view.Zoom = view.Zoom;
            _status.Text = "Copied";
        });
    }

    private bool Save(DocumentView? view)
    {
        if (view is null) return false;
        view.FinishText();
        var dialog = new SaveFileDialog
        {
            Filter = "PNG image|*.png|JPEG image|*.jpg|Bitmap|*.bmp|GIF image|*.gif|TIFF image|*.tif|PDF document|*.pdf",
            FilterIndex = (int)_settings.Format + 1,
            FileName = Path.GetFileName(FileNaming.NextPath("", _settings.Format, DateTime.Now, _ => false)),
        };
        if (!Modal(() => dialog.ShowDialog(this) == true)) return false;
        var saved = false;
        Try(() =>
        {
            ImageOutput.Save(Renderer.Flatten(view.Picture), dialog.FileName);
            view.History.MarkSaved();
            view.Zoom = view.Zoom;
            _status.Text = "Saved";
            saved = true;
        });
        return saved;
    }

    private void Close(TabItem tab)
    {
        var view = tab.Content as DocumentView;
        view?.FinishText();
        if (view is { History.IsDirty: true })
        {
            _tabs.SelectedItem = tab;
            var answer = Modal(() => MessageBox.Show(this, $"Save \"{view.Name_}\" before closing it?", "SnapReel",
                MessageBoxButton.YesNoCancel, MessageBoxImage.Question));
            if (answer == MessageBoxResult.Cancel || (answer == MessageBoxResult.Yes && !Save(view))) return;
        }
        _tabs.Items.Remove(tab);
        Sync();
    }

    /// <summary>Asks before unsaved pictures are lost on exit.</summary>
    public bool ConfirmExit()
    {
        if (InDialog) return false;
        Active?.FinishText();
        var unsaved = _tabs.Items.OfType<TabItem>().Count(t => t.Content is DocumentView { History.IsDirty: true });
        if (unsaved == 0) return true;
        Reveal();
        return Modal(() => MessageBox.Show(this, $"{unsaved} picture(s) are not saved. Exit and discard them?", "SnapReel",
            MessageBoxButton.YesNo, MessageBoxImage.Warning)) == MessageBoxResult.Yes;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox) return; // the text box keeps its own copy, paste and undo
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        e.Handled = true;
        if (ctrl && e.Key == Key.Z) { if (shift) Active?.Redo(); else Active?.Undo(); }
        else if (ctrl && e.Key == Key.Y) Active?.Redo();
        else if (ctrl && e.Key == Key.C) Copy();
        else if (ctrl && e.Key == Key.V) Paste();
        else if (ctrl && e.Key == Key.S) Save(Active);
        else if (ctrl && e.Key == Key.O) OpenFile();
        else if (ctrl && e.Key == Key.W) { if (_tabs.SelectedItem is TabItem t) Close(t); }
        else if (e.Key == Key.Delete) Active?.Delete();
        else if (e.Key == Key.Escape) Active?.Deselect();
        else e.Handled = false;
    }

    private T Modal<T>(Func<T> show)
    {
        InDialog = true;
        try { return show(); }
        finally { InDialog = false; }
    }

    private void Try(Action action)
    {
        try { action(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or COMException or NotSupportedException
                                      or ArgumentException or OutOfMemoryException or InvalidOperationException
                                      or System.IO.FileFormatException)
        {
            Modal(() => MessageBox.Show(this, e.Message, "SnapReel"));
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!Exiting)
        {
            e.Cancel = true;
            Active?.FinishText();
            Hide();
        }
        base.OnClosing(e);
    }
}
