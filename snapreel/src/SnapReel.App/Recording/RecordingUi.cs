using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using SnapReel.Core;
using CaptureMode = SnapReel.Core.CaptureMode;

namespace SnapReel.App.Recording;

internal enum RecordArea { Rectangle, Window, FullScreen }

internal sealed record RecordRequest(RecordArea Area, DateTime? StartAt, TimeSpan? Length);

/// <summary>Choices made before recording starts.</summary>
internal sealed class RecorderWindow : Window
{
    public RecordRequest? Request { get; private set; }

    public RecorderWindow(Settings settings)
    {
        Theme.Apply(this);
        Title = "SnapReel: record the screen";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var root = new StackPanel { Margin = new Thickness(14), MinWidth = 320 };
        CheckBox Check(string text, bool value)
        {
            var box = new CheckBox { Content = text, IsChecked = value, Foreground = Theme.Text, Margin = new Thickness(3) };
            root.Children.Add(box);
            return box;
        }
        StackPanel Row(params UIElement[] children)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var child in children) row.Children.Add(child);
            root.Children.Add(row);
            return row;
        }

        var area = new ComboBox { Width = 170, Margin = new Thickness(3), ItemsSource = new[] { "Rectangle", "Window", "Full screen" }, SelectedIndex = 0 };
        Row(Theme.Label("Record"), area);
        var mic = Check("Microphone", settings.RecordMicrophone);
        var system = Check("Computer sound", settings.RecordSystemSound);
        var webcam = Check("Webcam (bottom-right corner)", settings.RecordWebcam);
        var pointer = Check("Show mouse pointer", settings.RecordPointer);
        var clicks = Check("Highlight mouse clicks", settings.RecordClicks);
        var fps = new ComboBox { Width = 70, Margin = new Thickness(3), ItemsSource = new[] { 15, 30, 60 }, SelectedItem = settings.RecordFps };
        Row(Theme.Label("Frames per second"), fps);
        var startAt = new TextBox { Width = 60, Margin = new Thickness(3), ToolTip = "24-hour time such as 14:30; empty starts now" };
        var minutes = new TextBox { Width = 60, Margin = new Thickness(3), ToolTip = "Empty records until you stop it" };
        Row(Theme.Label("Start at (HH:mm)"), startAt, Theme.Label("Stop after (minutes)"), minutes);

        var error = Theme.Label("");
        root.Children.Add(error);
        var ok = Theme.Flat("Choose area and record");
        ok.IsDefault = true;
        var cancel = Theme.Flat("Cancel");
        cancel.IsCancel = true;
        Row(ok, cancel).HorizontalAlignment = HorizontalAlignment.Right;
        area.SelectionChanged += (_, _) => ok.Content = area.SelectedIndex == 2 ? "Record" : "Choose area and record";

        ok.Click += (_, _) =>
        {
            DateTime? start = null;
            TimeSpan? length = null;
            if (startAt.Text.Trim().Length > 0)
            {
                if (!Schedule.TryNext(startAt.Text, DateTime.Now, out var time)) { error.Text = "Enter the start time like 14:30."; return; }
                start = time;
            }
            if (minutes.Text.Trim().Length > 0)
            {
                if (!int.TryParse(minutes.Text, out var m) || m is < 1 or > 1440) { error.Text = "Enter 1 to 1440 minutes."; return; }
                length = TimeSpan.FromMinutes(m);
            }
            settings.RecordMicrophone = mic.IsChecked == true;
            settings.RecordSystemSound = system.IsChecked == true;
            settings.RecordWebcam = webcam.IsChecked == true;
            settings.RecordPointer = pointer.IsChecked == true;
            settings.RecordClicks = clicks.IsChecked == true;
            settings.RecordFps = fps.SelectedItem is int f ? f : 30;
            Request = new RecordRequest((RecordArea)area.SelectedIndex, start, length);
            DialogResult = true;
        };
        Content = root;
    }
}

/// <summary>
/// The always-visible sign that recording is on or waiting to start, with pause and stop.
/// Windows leaves it out of the recorded picture.
/// </summary>
internal sealed class RecordingBar : Window
{
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);

    private readonly TextBlock _text = Theme.Label("");
    private readonly TextBlock _dot = new() { Text = "●", Foreground = Brushes.Red, FontSize = 18, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _pause;
    private bool _closingAllowed;

    public RecordingBar(Action pause, Action stop)
    {
        Theme.Apply(this);
        Title = "SnapReel recording";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        BorderBrush = Brushes.Red;
        BorderThickness = new Thickness(1);

        _pause = Theme.Flat("Pause");
        _pause.Click += (_, _) => pause();
        var stopButton = Theme.Flat("Stop");
        stopButton.Click += (_, _) => stop();
        _text.MinWidth = 150;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 3, 3, 3) };
        foreach (var child in new UIElement[] { _dot, _text, _pause, stopButton }) row.Children.Add(child);
        Content = row;

        MouseLeftButtonDown += (_, _) => { if (Mouse.LeftButton == MouseButtonState.Pressed) DragMove(); };
        SourceInitialized += (_, _) => SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, 0x11);
        Loaded += (_, _) =>
        {
            Left = SystemParameters.WorkArea.Left + (SystemParameters.WorkArea.Width - ActualWidth) / 2;
            Top = SystemParameters.WorkArea.Bottom - ActualHeight - 12;
        };
    }

    public void Show(string text, bool paused, bool waiting)
    {
        _text.Text = text;
        _pause.Content = paused ? "Resume" : "Pause";
        _pause.IsEnabled = !waiting;
        _dot.Opacity = paused || waiting ? 0.35 : 1;
    }

    public void Finish()
    {
        _closingAllowed = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = !_closingAllowed; // recording must never run without this sign
        base.OnClosing(e);
    }
}

/// <summary>Runs one recording at a time, including a scheduled start and automatic stop.</summary>
internal sealed class RecordingController
{
    private readonly Settings _settings;
    private readonly Action _save;
    private readonly Action<string, string> _notify;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private RecordingBar? _bar;
    private Recorder? _recorder;
    private Webcam? _webcam;
    private ClickWatcher? _clicks;
    private PixelRect _area;
    private RecordRequest? _request;
    private string _path = "";

    /// <summary>True while recording or waiting for a scheduled start.</summary>
    public bool Active => _bar != null;

    public RecordingController(Settings settings, Action save, Action<string, string> notify)
    {
        _settings = settings;
        _save = save;
        _notify = notify;
        _timer.Tick += (_, _) => Tick();
    }

    public void Setup(Action hideOthers)
    {
        if (Active) return;
        var window = new RecorderWindow(_settings);
        if (window.ShowDialog() != true || window.Request is not { } request) return;
        _save();
        hideOthers();

        PixelRect? area = Desktop.VirtualBounds;
        if (request.Area != RecordArea.FullScreen)
        {
            System.Threading.Thread.Sleep(250); // let the dialog disappear before the screen is frozen
            area = CaptureOverlay.SelectArea(Desktop.Grab(),
                request.Area == RecordArea.Window ? CaptureMode.Window : CaptureMode.Rectangle, _settings, Desktop.Windows());
        }
        if (area is not { } chosen) return;
        if (chosen.Width < 16 || chosen.Height < 16)
        {
            MessageBox.Show("Choose an area of at least 16 × 16 pixels.", "SnapReel");
            return;
        }

        _area = chosen;
        _request = request;
        _bar = new RecordingBar(TogglePause, Stop);
        _bar.Show("Waiting…", false, true);
        _bar.Show();
        _timer.Start();
        if (request.StartAt is null) Begin();
    }

    private void Begin()
    {
        var audio = new List<IAudioSource>();
        var missing = new List<string>();
        void Try(string name, Action open)
        {
            try { open(); }
            catch (Exception e) when (e is COMException or InvalidOperationException or UnauthorizedAccessException
                                          or SharpGen.Runtime.SharpGenException)
            {
                missing.Add($"{name}: {e.Message}");
            }
        }
        if (_settings.RecordMicrophone) Try("Microphone", () => audio.Add(new DeviceAudio(false)));
        if (_settings.RecordSystemSound) Try("Computer sound", () => audio.Add(new DeviceAudio(true)));
        if (_settings.RecordWebcam) Try("Webcam", () => _webcam = new Webcam());
        if (_settings.RecordClicks) _clicks = new ClickWatcher();

        try
        {
            var folder = string.IsNullOrWhiteSpace(_settings.SaveFolder)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "SnapReel")
                : _settings.SaveFolder;
            _path = FileNaming.NextPath(folder, "mp4", DateTime.Now, File.Exists);
            _recorder = new Recorder(new RecorderOptions(_area, _path, _settings.RecordFps, _settings.RecordPointer, audio, _webcam, _clicks));
            _recorder.Failed += e => Application.Current.Dispatcher.BeginInvoke(() =>
            {
                Stop();
                MessageBox.Show("Recording stopped: " + e.Message, "SnapReel");
            });
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Cleanup();
            MessageBox.Show(e.Message, "SnapReel");
            return;
        }
        if (missing.Count > 0) _notify("Recording without some inputs", string.Join("\n", missing));
    }

    private void Tick()
    {
        if (_bar is null || _request is null) return;
        if (_recorder is null)
        {
            if (_request.StartAt is not { } start) return;
            if (DateTime.Now >= start) Begin();
            else _bar.Show($"Starts at {start:HH:mm} (in {start - DateTime.Now:hh\\:mm\\:ss})", false, true);
            return;
        }
        _bar.Show($"{(_recorder.Paused ? "Paused" : "Recording")} {_recorder.Elapsed:hh\\:mm\\:ss}", _recorder.Paused, false);
        if (_recorder.Elapsed >= _request.Length) Stop();
    }

    public void TogglePause()
    {
        if (_recorder is null) return;
        if (_recorder.Paused) _recorder.Resume();
        else _recorder.Pause();
        Tick();
    }

    public void Stop()
    {
        if (!Active) return;
        var recorded = _recorder != null;
        _recorder?.Stop();
        Cleanup();
        if (recorded && File.Exists(_path)) _notify("Recording saved", _path);
    }

    private void Cleanup()
    {
        _timer.Stop();
        _recorder = null;
        _webcam?.Dispose();
        _webcam = null;
        _clicks?.Dispose();
        _clicks = null;
        _request = null;
        _bar?.Finish();
        _bar = null;
    }
}
