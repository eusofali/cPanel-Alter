using System;
using System.Collections.Generic;
using System.IO;
using SnapReel.App.Tools;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SnapReel.Core;
using SnapReel.App.Recording;
using Forms = System.Windows.Forms;

namespace SnapReel.App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--selftest") return SelfTest.Run(args[1]);

        using var mutex = new Mutex(true, "SnapReel.SingleInstance", out var first);
        if (!first)
        {
            MessageBox.Show("SnapReel is already running. Look for its icon near the clock.", "SnapReel");
            return 0;
        }
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        using var controller = new Controller(app);
        return app.Run();
    }
}

/// <summary>Owns the toolbar, tray icon and hotkeys, and runs captures.</summary>
internal sealed class Controller : IDisposable
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SnapReel", "settings.json");

    private readonly Settings _settings = Settings.Load(SettingsPath);
    private readonly Forms.NotifyIcon _tray;
    private readonly HotkeyService _hotkeys;
    private ToolbarWindow _toolbar;
    private readonly EditorWindow _editor;
    private bool _busy;
    private Window? _magnifier, _ruler, _autoCapture;
    private readonly RecordingController _recording;

    public Controller(Application app)
    {
        app.DispatcherUnhandledException += (_, e) =>
        {
            MessageBox.Show(e.Exception.Message, "SnapReel");
            e.Handled = true;
        };

        _editor = new EditorWindow(_settings);
        _recording = new RecordingController(_settings, SaveSettings, (title, text) =>
            _tray?.ShowBalloonTip(6000, title, text, Forms.ToolTipIcon.Info));
        _toolbar = NewToolbar();
        _toolbar.Show();

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Show panel", null, (_, _) => ShowToolbar());
        foreach (var mode in Enum.GetValues<CaptureMode>())
            menu.Items.Add($"Capture: {mode}", null, (_, _) => Capture(mode));
        foreach (var (text, run) in ToolList())
            menu.Items.Add(text, null, (_, _) => run());
        menu.Items.Add("Record screen…", null, (_, _) => Record());
        menu.Items.Add("Stop recording", null, (_, _) => _recording.Stop());
        menu.Items.Add("Editor", null, (_, _) => _editor.Reveal());
        menu.Items.Add("Open image…", null, (_, _) => { if (!_busy && !_editor.InDialog) _editor.OpenFile(); });
        menu.Items.Add("Settings", null, (_, _) => OpenSettings());
        menu.Items.Add("Exit", null, (_, _) =>
        {
            if (_busy || !_editor.ConfirmExit()) return;
            _recording.Stop(); // finishes the file before leaving
            _toolbar.Exiting = true;
            _editor.Exiting = true;
            app.Shutdown();
        });

        using var icon = Application.GetResourceStream(new Uri("pack://application:,,,/SnapReel;component/snapreel.ico"))!.Stream;
        _tray = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(icon),
            Text = "SnapReel",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _tray.DoubleClick += (_, _) => ShowToolbar();

        app.SessionEnding += (_, _) => _recording.Stop();
        app.Exit += (_, _) => _recording.Stop();
        _hotkeys = new HotkeyService();
        RegisterHotkeys();
    }

    private ToolbarWindow NewToolbar() => new(_settings, Capture, OpenSettings, SaveSettings, Record, ToolList());

    private List<(string, Action)> ToolList() => new()
    {
        ("Scrolling capture", ScrollingCapture),
        ("Capture text", CaptureText),
        ("Pick a colour", PickColor),
        ("Magnifier", () => ShowSingle(ref _magnifier, () => new MagnifierWindow())),
        ("Ruler", () => ShowSingle(ref _ruler, () => new RulerWindow())),
        ("Auto capture…", AutoCapture),
    };

    private void ShowSingle(ref Window? window, Func<Window> create)
    {
        if (window is { IsLoaded: true })
        {
            window.Activate();
            return;
        }
        window = create();
        window.Show();
    }

    /// <summary>Runs one screen operation with SnapReel's own windows out of the way.</summary>
    private async void Exclusive(Func<Task<Action?>> work)
    {
        if (_busy || _editor.InDialog) return;
        _busy = true;
        var restore = _toolbar.IsVisible;
        var restoreEditor = _editor.IsVisible;
        Action? after = null;
        try
        {
            _toolbar.Hide();
            _editor.Hide();
            await Task.Delay(250);
            after = await work();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException
                                      or COMException or InvalidOperationException or OutOfMemoryException or ArgumentException)
        {
            MessageBox.Show(e.Message, "SnapReel");
        }
        finally
        {
            if (restore) _toolbar.Show();
            if (restoreEditor) _editor.Show();
            _busy = false;
        }
        after?.Invoke(); // shows results once everything else is back
    }

    private PixelRect? ChooseArea(CaptureMode mode) =>
        CaptureOverlay.SelectArea(Desktop.Grab(), mode, _settings, Desktop.Windows());

    private void ScrollingCapture() => Exclusive(async () =>
    {
        if (ChooseArea(CaptureMode.Rectangle) is not { } area) return null;
        if (area.Width < 40 || area.Height < 60)
            return () => MessageBox.Show("Choose an area at least 40 × 60 pixels.", "SnapReel");
        await Task.Delay(200);
        var (image, warning) = await ScrollCapture.Run(area);
        return () =>
        {
            if (_settings.Destination == Destination.Preview) _editor.AddCapture(image);
            else Deliver(image);
            if (warning != null) _tray.ShowBalloonTip(5000, "Scrolling capture", warning, Forms.ToolTipIcon.Warning);
        };
    });

    private void CaptureText() => Exclusive(async () =>
    {
        var snapshot = Desktop.Grab();
        var image = CaptureOverlay.Select(snapshot, CaptureMode.Rectangle, _settings, Desktop.Windows());
        if (image is null) return null;
        var text = await Ocr.Read(image);
        return () =>
        {
            if (text.Length == 0) MessageBox.Show("No text was found in that area.", "SnapReel");
            else Dialogs.Text(text);
        };
    });

    private void PickColor() => Exclusive(() =>
    {
        var picker = new ColorPickerWindow(Desktop.Grab());
        picker.ShowDialog();
        Action? after = picker.Picked is { } hex
            ? () =>
            {
                ToolWindows.SetClipboardText(hex);
                _tray.ShowBalloonTip(3000, "Colour copied", hex, Forms.ToolTipIcon.Info);
            }
            : null;
        return Task.FromResult(after);
    });

    private void AutoCapture()
    {
        if (_autoCapture is { IsLoaded: true })
        {
            _autoCapture.Activate();
            return;
        }
        var window = new AutoCaptureDialog(_settings);
        if (window.ShowDialog() != true) return;
        SaveSettings();
        Exclusive(() =>
        {
            PixelRect? area = window.FullScreen ? Desktop.VirtualBounds : ChooseArea(CaptureMode.Rectangle);
            Action? after = area is { } chosen
                ? () =>
                {
                    _autoCapture = new AutoCaptureWindow(_settings, chosen, _settings.AutoCaptureSeconds);
                    _autoCapture.Show();
                }
                : null;
            return Task.FromResult(after);
        });
    }

    private void Record()
    {
        if (_recording.Active)
        {
            _recording.Stop();
            return;
        }
        if (_busy || _editor.InDialog) return;
        _busy = true;
        var restore = _toolbar.IsVisible;
        try
        {
            _toolbar.Hide();
            _recording.Setup(() => _editor.Hide());
        }
        finally
        {
            if (restore) _toolbar.Show();
            _busy = false;
        }
    }

    private void ShowToolbar()
    {
        _toolbar.Show();
        _toolbar.WindowState = WindowState.Normal;
        _toolbar.Activate();
    }

    private void RegisterHotkeys()
    {
        var failed = _hotkeys.Register(Hotkeys());
        if (failed.Count > 0)
            _tray.ShowBalloonTip(6000, "Some hotkeys are in use", string.Join("\n", failed), Forms.ToolTipIcon.Warning);
    }

    private IEnumerable<(string, string, Action)> Hotkeys()
    {
        foreach (var (mode, keys) in _settings.Hotkeys)
            yield return (mode.ToString(), keys, () => Capture(mode));
        yield return ("Start/stop recording", _settings.RecordHotkey, Record);
        yield return ("Pause recording", _settings.PauseHotkey, _recording.TogglePause);
        yield return ("Scrolling capture", _settings.ScrollHotkey, ScrollingCapture);
        yield return ("Capture text", _settings.TextHotkey, CaptureText);
    }

    private void SaveSettings()
    {
        try { _settings.Save(SettingsPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show("Settings could not be saved: " + e.Message, "SnapReel");
        }
    }

    private void OpenSettings()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            if (new SettingsWindow(_settings).ShowDialog() != true) return;
            SaveSettings();
            RegisterHotkeys();
            var visible = _toolbar.IsVisible;
            _toolbar.Exiting = true;
            _toolbar.Close();
            _toolbar = NewToolbar(); // tooltips show the new hotkeys
            if (visible) _toolbar.Show();
        }
        finally
        {
            _busy = false;
        }
    }

    private async void Capture(CaptureMode mode)
    {
        if (_busy || _editor.InDialog) return;
        _busy = true;
        var restore = _toolbar.IsVisible;
        var restoreEditor = _editor.IsVisible;
        try
        {
            _toolbar.Hide();
            _editor.Hide();
            await Task.Delay(250); // let the panel and tray menu disappear before the picture is taken

            var snapshot = Desktop.Grab();
            var image = mode == CaptureMode.FullScreen
                ? snapshot.Image
                : CaptureOverlay.Select(snapshot, mode, _settings, Desktop.Windows());
            if (image != null)
            {
                if (_settings.Destination == Destination.Preview)
                {
                    restoreEditor = false;
                    _editor.AddCapture(image);
                }
                else
                {
                    Deliver(image);
                }
            }
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException
                                      or UnauthorizedAccessException or COMException or InvalidOperationException
                                      or OutOfMemoryException or ArgumentException)
        {
            MessageBox.Show("The capture failed: " + e.Message, "SnapReel");
        }
        finally
        {
            if (restore) _toolbar.Show();
            if (restoreEditor) _editor.Show();
            _busy = false;
        }
    }

    private void Deliver(BitmapSource image)
    {
        switch (_settings.Destination)
        {
            case Destination.Clipboard:
                ImageOutput.Copy(image);
                _tray.ShowBalloonTip(2000, "SnapReel", "Capture copied to the clipboard", Forms.ToolTipIcon.Info);
                break;
            case Destination.SaveFile:
                var path = ImageOutput.AutoSave(image, _settings);
                _tray.ShowBalloonTip(3000, "Capture saved", path, Forms.ToolTipIcon.Info);
                break;
        }
    }

    public void Dispose()
    {
        _recording.Stop();
        _hotkeys.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
    }
}
