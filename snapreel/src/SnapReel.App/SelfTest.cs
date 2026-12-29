using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SnapReel.Core;
using static SnapReel.App.NativeMethods;

namespace SnapReel.App;

/// <summary>
/// Run by the build server on a real Windows desktop: <c>SnapReel.exe --selftest folder</c>.
/// Drives each capture mode with the real mouse and writes pictures and a log to the folder.
/// </summary>
internal static class SelfTest
{
    public static int Run(string folder)
    {
        Directory.CreateDirectory(folder);
        var log = new List<string>();
        var failures = 0;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        void Check(string name, Func<string> test)
        {
            try { log.Add($"PASS {name}: {test()}"); }
            catch (Exception e) { failures++; log.Add($"FAIL {name}: {e}"); }
            File.WriteAllLines(Path.Combine(folder, "selftest.log"), log);
        }

        var screen = Desktop.VirtualBounds;
        var target = new Window
        {
            Title = "SnapReel test target",
            Width = 420, Height = 300, Left = 120, Top = 120, Topmost = true,
            Background = Brushes.DarkOrange,
            Content = new System.Windows.Controls.Button { Content = "Target button", Width = 160, Height = 60 },
        };
        target.Show();
        Pump(1500);

        Snapshot snapshot = null!;
        Check("grab desktop", () =>
        {
            snapshot = Desktop.Grab();
            ImageOutput.Save(snapshot.Image, Path.Combine(folder, "fullscreen.png"));
            return $"{snapshot.Image.PixelWidth}x{snapshot.Image.PixelHeight}";
        });

        var windows = OwnWindow(target);
        var bounds = windows[0].Bounds;
        var centre = new PixelPoint(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        var settings = new Settings { FixedWidth = 200, FixedHeight = 100 };

        BitmapSource Select(CaptureMode mode, params PixelPoint[] mouse)
        {
            var step = 0;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            var actions = new List<Action> { () => Move(mouse[0]) };
            if (mouse.Length > 1)
            {
                actions.Add(() => mouse_event(2, 0, 0, 0, IntPtr.Zero));
                actions.AddRange(mouse.Skip(1).Select<PixelPoint, Action>(p => () => Move(p)));
            }
            else
            {
                actions.Add(() => Move(new(mouse[0].X + 1, mouse[0].Y))); // a real move once the overlay is up
                actions.Add(() => { });
                actions.Add(() => mouse_event(2, 0, 0, 0, IntPtr.Zero));
            }
            actions.Add(() => mouse_event(4, 0, 0, 0, IntPtr.Zero));
            // If nothing was selected, cancel so the test fails instead of hanging.
            actions.AddRange(Enumerable.Repeat<Action>(() => { }, 10));
            actions.Add(() => { foreach (var w in app.Windows.OfType<CaptureOverlay>().ToList()) w.Close(); });
            timer.Tick += (_, _) => { if (step < actions.Count) actions[step++](); };
            timer.Start();
            try
            {
                return CaptureOverlay.Select(snapshot, mode, settings, windows)
                       ?? throw new InvalidOperationException("nothing was selected");
            }
            finally
            {
                timer.Stop();
                mouse_event(4, 0, 0, 0, IntPtr.Zero);
            }
        }

        string Expect(CaptureMode mode, BitmapSource image, int width, int height)
        {
            ImageOutput.Save(image, Path.Combine(folder, $"{mode}.png"));
            if (Math.Abs(image.PixelWidth - width) > 1 || Math.Abs(image.PixelHeight - height) > 1)
                throw new InvalidOperationException($"got {image.PixelWidth}x{image.PixelHeight}, wanted {width}x{height}");
            return $"{image.PixelWidth}x{image.PixelHeight}";
        }

        var a = new PixelPoint(bounds.X + 10, bounds.Y + 10);
        var b = new PixelPoint(a.X + 149, a.Y + 99);
        Check("rectangle", () => Expect(CaptureMode.Rectangle, Select(CaptureMode.Rectangle, a, b), 150, 100));
        Check("freehand", () => Expect(CaptureMode.Freehand,
            Select(CaptureMode.Freehand, a, new(b.X, a.Y), b, new(a.X + 40, b.Y)), 150, 100));
        Check("fixed size", () => Expect(CaptureMode.FixedSize, Select(CaptureMode.FixedSize, centre), 200, 100));
        Check("window", () => Expect(CaptureMode.Window, Select(CaptureMode.Window, centre), bounds.Width, bounds.Height));
        Check("object", () =>
        {
            var image = Select(CaptureMode.Object, centre);
            ImageOutput.Save(image, Path.Combine(folder, "Object.png"));
            if (image.PixelWidth >= bounds.Width) throw new InvalidOperationException("the button was not found inside the window");
            return $"{image.PixelWidth}x{image.PixelHeight}";
        });

        Check("formats", () =>
        {
            var crop = snapshot.Crop(bounds);
            foreach (var format in Enum.GetValues<ImageFormatKind>())
            {
                var path = Path.Combine(folder, "format." + format.Extension());
                ImageOutput.Save(crop, path);
                var decoded = BitmapDecoder.Create(new Uri(Path.GetFullPath(path)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                if (decoded.Frames[0].PixelWidth != crop.PixelWidth) throw new InvalidOperationException($"{format} is damaged");
            }
            return "png, jpg, bmp, gif";
        });

        Check("clipboard", () =>
        {
            ImageOutput.Copy(snapshot.Crop(bounds));
            var pasted = Clipboard.GetImage() ?? throw new InvalidOperationException("no image on the clipboard");
            return $"{pasted.PixelWidth}x{pasted.PixelHeight}";
        });

        Check("hotkeys", () =>
        {
            using var hotkeys = new HotkeyService(_ => { });
            var failed = hotkeys.Register(new Settings());
            return failed.Count == 0 ? "all registered" : throw new InvalidOperationException(string.Join(", ", failed));
        });

        target.Close();

        Check("panel and settings pictures", () =>
        {
            var panel = new ToolbarWindow(new Settings(), _ => { }, () => { }, () => { });
            Picture(panel, Path.Combine(folder, "ui-panel.png"));
            panel.Exiting = true;
            panel.Close();
            var options = new SettingsWindow(new Settings());
            Picture(options, Path.Combine(folder, "ui-settings.png"));
            options.Close();
            return "saved";
        });

        app.Shutdown();
        return failures == 0 ? 0 : 1;
    }

    /// <summary>The finder skips our own process, so the test describes its target window itself.</summary>
    private static List<WindowInfo> OwnWindow(Window window)
    {
        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        DwmGetWindowAttribute(handle, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT r, 16);
        return new List<WindowInfo> { new(handle, PixelRect.FromEdges(r.Left, r.Top, r.Right, r.Bottom), window.Title) };
    }

    private static void Move(PixelPoint p)
    {
        SetCursorPos(p.X, p.Y);
        mouse_event(1, 0, 0, 0, IntPtr.Zero); // tells the window under the cursor that the mouse moved
    }

    private static void Picture(Window window, string path)
    {
        window.Show();
        Pump(800);
        var shot = Desktop.Grab();
        DwmGetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(window).Handle,
            DWMWA_EXTENDED_FRAME_BOUNDS, out RECT r, 16);
        ImageOutput.Save(shot.Crop(PixelRect.FromEdges(r.Left, r.Top, r.Right, r.Bottom)), path);
    }

    private static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
}
