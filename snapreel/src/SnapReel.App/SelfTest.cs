using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SnapReel.App.Recording;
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
            // PDF is checked with Windows' PDF reader in the tools test.
            foreach (var format in Enum.GetValues<ImageFormatKind>().Where(f => f != ImageFormatKind.Pdf))
            {
                var path = Path.Combine(folder, "format." + format.Extension());
                ImageOutput.Save(crop, path);
                var decoded = BitmapDecoder.Create(new Uri(Path.GetFullPath(path)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                if (decoded.Frames[0].PixelWidth != crop.PixelWidth) throw new InvalidOperationException($"{format} is damaged");
            }
            return "png, jpg, bmp, gif, tif";
        });

        Check("clipboard", () =>
        {
            ImageOutput.Copy(snapshot.Crop(bounds));
            var pasted = Clipboard.GetImage() ?? throw new InvalidOperationException("no image on the clipboard");
            return $"{pasted.PixelWidth}x{pasted.PixelHeight}";
        });

        Check("hotkeys", () =>
        {
            using var hotkeys = new HotkeyService();
            var defaults = new Settings();
            var failed = hotkeys.Register(defaults.Hotkeys.Select(h => (h.Key.ToString(), h.Value, (Action)(() => { })))
                .Append(("record", defaults.RecordHotkey, () => { })).Append(("pause", defaults.PauseHotkey, () => { })));
            return failed.Count == 0 ? "all registered" : throw new InvalidOperationException(string.Join(", ", failed));
        });

        target.Close();

        Check("panel and settings pictures", () =>
        {
            var panel = new ToolbarWindow(new Settings(), _ => { }, () => { }, () => { }, () => { }, Array.Empty<(string, Action)>());
            Photograph(panel, Path.Combine(folder, "ui-panel.png"));
            panel.Exiting = true;
            panel.Close();
            var options = new SettingsWindow(new Settings());
            Photograph(options, Path.Combine(folder, "ui-settings.png"));
            options.Close();
            var record = new RecorderWindow(new Settings());
            Photograph(record, Path.Combine(folder, "ui-record.png"));
            record.Close();
            return "saved";
        });

        Check("editor", () => EditorTest(folder, Check));
        RecorderTest.Run(folder, Check, Pump);
        Tools.ToolsTest.Run(folder, Check, Pump);

        app.Shutdown();
        return failures == 0 ? 0 : 1;
    }

    /// <summary>Draws on a plain white picture with the real mouse and checks the exported pixels.</summary>
    private static string EditorTest(string folder, Action<string, Func<string>> check)
    {
        const int width = 640, height = 360;
        var white = new byte[width * height * 4];
        Array.Fill(white, (byte)255);
        for (var x = 40; x < 200; x += 8) // fine black stripes for the blur to destroy
        for (var y = 260; y < 320; y++)
        for (var c = 0; c < 4 * 4; c++)
            if (c % 4 != 3) white[(y * width + x) * 4 + c] = 0;

        var editor = new EditorWindow(new Settings()) { Topmost = true };
        editor.Reveal();
        var view = editor.Add(Images.FromPixels(white, width, height), "Self-test");
        Pump(1000);

        PixelPoint Screen(double x, double y)
        {
            var p = view.Layer.PointToScreen(new Point(x, y));
            return new PixelPoint((int)Math.Round(p.X), (int)Math.Round(p.Y));
        }
        void Drag(Tool tool, double x0, double y0, double x1, double y1)
        {
            editor.Choose(tool);
            Move(Screen(x0, y0));
            Pump(150);
            mouse_event(2, 0, 0, 0, IntPtr.Zero);
            Pump(150);
            Move(Screen((x0 + x1) / 2, (y0 + y1) / 2));
            Pump(100);
            Move(Screen(x1, y1));
            Pump(150);
            mouse_event(4, 0, 0, 0, IntPtr.Zero);
            Pump(250);
        }
        uint At(BitmapSource image, int x, int y)
        {
            var pixels = Images.Pixels(image);
            var i = (y * image.PixelWidth + x) * 4;
            return (uint)(pixels[i + 2] << 16 | pixels[i + 1] << 8 | pixels[i]);
        }
        static void Require(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
        BitmapSource Flat() => Renderer.Flatten(view.Picture);

        check("editor drawing tools", () =>
        {
            Drag(Tool.Rectangle, 40, 40, 140, 100);
            Drag(Tool.Ellipse, 160, 40, 260, 100);
            Drag(Tool.Arrow, 280, 100, 380, 40);
            Drag(Tool.Line, 400, 40, 480, 100);
            Drag(Tool.Pen, 500, 40, 600, 100);
            Drag(Tool.Highlight, 40, 130, 200, 170);
            Drag(Tool.Redact, 230, 130, 330, 170);
            Drag(Tool.Blur, 40, 260, 200, 320);
            editor.Choose(Tool.Step);
            foreach (var x in new[] { 380, 440 })
            {
                Move(Screen(x, 150));
                mouse_event(2, 0, 0, 0, IntPtr.Zero);
                mouse_event(4, 0, 0, 0, IntPtr.Zero);
                Pump(300);
            }
            editor.Choose(Tool.Text);
            Move(Screen(250, 250));
            mouse_event(2, 0, 0, 0, IntPtr.Zero);
            mouse_event(4, 0, 0, 0, IntPtr.Zero);
            Pump(500);
            var box = view.Layer.Children.OfType<System.Windows.Controls.TextBox>().Single();
            box.Text = "SnapReel editor";
            view.FinishText();
            Pump(300);

            var kinds = string.Join(",", view.Picture.Items.Select(a => a.Kind));
            Require(view.Picture.Items.Count == 11, "expected 11 objects, got " + kinds);
            Require(view.Picture.Items.Where(a => a.Kind == AnnotationKind.Step).Select(a => a.Number).SequenceEqual(new[] { 1, 2 }), "step numbers");
            var flat = Flat();
            ImageOutput.Save(flat, Path.Combine(folder, "editor-export.png"));
            Require(At(flat, 90, 40) == 0xE53935, $"rectangle colour {At(flat, 90, 40):X6}");
            Require(At(flat, 280, 150) == 0x000000, "redact is not solid");
            var stripe = At(flat, 44, 290) & 0xFF;
            Require(stripe > 40 && stripe < 215 && stripe == (At(flat, 49, 290) & 0xFF), "blur left the stripes readable");
            return kinds;
        });

        check("editor select, move, delete", () =>
        {
            var before = view.Picture.Items[0];
            Drag(Tool.Select, 40, 70, 40, 200);
            var after = view.Picture.Items[0];
            Require(Math.Abs(after.A.Y - before.A.Y - 130) <= 2, $"moved by {after.A.Y - before.A.Y}");
            view.Delete();
            Require(view.Picture.Items.Count == 10, "delete");
            view.Undo();
            view.Undo();
            Require(Math.Abs(view.Picture.Items[0].A.Y - before.A.Y) < 0.1, "undo of move");
            return "moved, deleted and undone";
        });

        check("editor screenshot", () =>
        {
            editor.Choose(Tool.Arrow);
            Pump(400);
            var shot = Desktop.Grab();
            DwmGetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(editor).Handle,
                DWMWA_EXTENDED_FRAME_BOUNDS, out RECT r, 16);
            ImageOutput.Save(shot.Crop(PixelRect.FromEdges(r.Left, r.Top, r.Right, r.Bottom)), Path.Combine(folder, "ui-editor.png"));
            return "saved";
        });

        check("editor image tools and undo", () =>
        {
            Drag(Tool.Crop, 20, 20, 620, 340);
            var p = view.Picture;
            Require(Math.Abs(p.Image.PixelWidth - 600) <= 2 && Math.Abs(p.Image.PixelHeight - 320) <= 2, "crop size");
            var rotated = Images.Rotate(p, true);
            Require(rotated.Image.PixelWidth == p.Image.PixelHeight, "rotate size");
            var back = Images.Rotate(rotated, false);
            Require(Math.Abs(back.Items[0].A.X - p.Items[0].A.X) < 0.01, "rotate positions");
            var half = Images.Resize(p, p.Image.PixelWidth / 2, p.Image.PixelHeight / 2);
            Require(half.Image.PixelWidth == p.Image.PixelWidth / 2 && half.Items.Count == p.Items.Count, "resize");
            Require(At(Images.Adjust(p, -50, 0).Image, 1, 1) == 0x7F7F7F || At(Images.Adjust(p, -50, 0).Image, 1, 1) == 0x808080, "brightness");
            view.Commit(Images.Sharpen(view.Picture));
            while (view.History.CanUndo) view.Undo();
            Require(view.Picture.Items.Count == 0 && view.Picture.Image.PixelWidth == width, "undo to the start");
            while (view.History.CanRedo) view.Redo();
            Require(view.Picture.Items.Count == 11, "redo");
            return "crop, rotate, resize, brightness, sharpen, undo, redo";
        });

        editor.Exiting = true;
        editor.Close();
        return "finished";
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

    private static void Photograph(Window window, string path)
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
