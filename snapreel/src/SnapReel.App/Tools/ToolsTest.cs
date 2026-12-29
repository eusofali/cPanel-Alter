using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SnapReel.Core;

namespace SnapReel.App.Tools;

/// <summary>Part of the self-test: the phase 4 tools on the build server's real desktop.</summary>
internal static class ToolsTest
{
    private const int Lines = 60, LineHeight = 40;

    public static void Run(string folder, Action<string, Func<string>> check, Action<int> pump)
    {
        static void Require(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
        // Runs UI-thread async work to completion while keeping the window responsive.
        static T Await<T>(Task<T> task)
        {
            var frame = new DispatcherFrame();
            task.ContinueWith(_ => frame.Continue = false, TaskScheduler.FromCurrentSynchronizationContext());
            Dispatcher.PushFrame(frame);
            return task.GetAwaiter().GetResult();
        }
        System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());

        check("scrolling capture", () =>
        {
            var list = new StackPanel { Background = Brushes.White };
            for (var i = 0; i < Lines; i++)
                list.Children.Add(new Border
                {
                    Height = LineHeight,
                    // Each line carries its number as a bar as well as text, so no two look alike.
                    Child = new DockPanel
                    {
                        Children =
                        {
                            new Border { Width = 4 + i * 5, Height = 8, Background = Brushes.Black, Margin = new Thickness(4) },
                            new TextBlock { Text = $"Line number {i + 1} of the long page", FontSize = 16, Foreground = Brushes.Black },
                        },
                    },
                });
            var header = new Border { Height = 30, Background = Brushes.SteelBlue };
            DockPanel.SetDock(header, Dock.Top);
            var page = new DockPanel();
            page.Children.Add(header);
            page.Children.Add(new ScrollViewer { Content = list, CanContentScroll = false });
            var window = new Window
            {
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Topmost = true,
                Left = 60, Top = 60, Width = 440, Height = 430, Content = page,
            };
            window.Show();
            window.Activate();
            pump(900);
            var p = window.PointToScreen(new Point(0, 0));
            var (image, warning) = Await(ScrollCapture.Run(new PixelRect((int)p.X, (int)p.Y, 440, 430)));
            window.Close();
            var lost = Path.Combine(Path.GetTempPath(), "lost.png");
            if (File.Exists(lost)) File.Copy(lost, Path.Combine(folder, "lost.png"), true);
            ImageOutput.Save(image, Path.Combine(folder, "scrolling.png"));
            var expected = 30 + Lines * LineHeight;
            Require(warning is null && Math.Abs(image.PixelHeight - expected) <= 2,
                $"height {image.PixelHeight}, wanted {expected}. {warning}");
            return $"{image.PixelWidth}x{image.PixelHeight} from a 430 px window";
        });

        var sample = Sample();
        check("text recognition", () =>
        {
            var text = Await(Ocr.Read(sample));
            Require(text.Contains("reads text", StringComparison.OrdinalIgnoreCase) && text.Contains("12345"), "read: " + text);
            return text.Replace("\r\n", " | ");
        });

        check("effects", () =>
        {
            var picture = new Picture(sample, Array.Empty<Annotation>());
            var sizes = Enum.GetValues<PictureEffect>().Select(effect =>
            {
                var result = Images.Apply(picture, effect, "SnapReel").Image;
                ImageOutput.Save(result, Path.Combine(folder, $"effect-{effect}.png"));
                return $"{effect} {result.PixelWidth}x{result.PixelHeight}";
            }).ToList();
            Require(Images.Apply(picture, PictureEffect.Frame).Image.PixelWidth == sample.PixelWidth + 24, "frame size");
            return string.Join(", ", sizes);
        });

        check("PDF and TIFF", () =>
        {
            var pdf = Path.Combine(folder, "pages.pdf");
            ImageOutput.SavePdf(new[] { sample, sample }, pdf);
            var tiff = Path.Combine(folder, "format.tif");
            ImageOutput.Save(sample, tiff);
            var decoded = BitmapDecoder.Create(new Uri(Path.GetFullPath(tiff)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            Require(decoded.Frames[0].PixelWidth == sample.PixelWidth, "TIFF is damaged");
            // Windows' own PDF reader has the final say on whether the file is valid.
            var file = Await(Windows.Storage.StorageFile.GetFileFromPathAsync(Path.GetFullPath(pdf)).AsTask());
            var document = Await(Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(file).AsTask());
            Require(document.PageCount == 2, $"{document.PageCount} pages");
            return "2-page PDF opened by Windows, TIFF read back";
        });

        check("colour picker, pin, ruler, magnifier and auto capture", () =>
        {
            var swatch = new Window
            {
                WindowStyle = WindowStyle.None, Topmost = true, Left = 100, Top = 100, Width = 200, Height = 200,
                Background = new SolidColorBrush(Color.FromRgb(0x12, 0x80, 0xC0)),
            };
            swatch.Show();
            pump(700);
            var p = swatch.PointToScreen(new Point(100, 100));
            var picker = new ColorPickerWindow(Desktop.Grab());
            picker.Show();
            pump(600);
            NativeMethods.SetCursorPos((int)p.X, (int)p.Y);
            NativeMethods.mouse_event(1, 0, 0, 0, IntPtr.Zero);
            pump(300);
            NativeMethods.mouse_event(2, 0, 0, 0, IntPtr.Zero);
            NativeMethods.mouse_event(4, 0, 0, 0, IntPtr.Zero);
            pump(500);
            swatch.Close();
            Require(picker.Picked == "#1280C0", "picked " + picker.Picked);

            Window[] windows = { new PinWindow(sample), new RulerWindow(), new MagnifierWindow() };
            foreach (var w in windows) w.Show();
            pump(800);
            foreach (var w in windows) w.Close();

            var settings = new Settings { SaveFolder = Path.GetFullPath(Path.Combine(folder, "auto")) };
            var auto = new AutoCaptureWindow(settings, new PixelRect(0, 0, 100, 100), 1);
            auto.Show();
            pump(2600);
            auto.Close();
            var saved = Directory.GetFiles(settings.SaveFolder).Length;
            Require(saved >= 2 && saved == auto.Saved, $"{saved} files for {auto.Saved} captures");
            return $"picked {picker.Picked}, {saved} automatic captures";
        });
    }

    private static BitmapSource Sample()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 420, 120));
            dc.DrawText(Renderer.Format("SnapReel reads text", 30, Brushes.Black), new Point(20, 14));
            dc.DrawText(Renderer.Format("Order 12345", 30, Brushes.Black), new Point(20, 62));
        }
        var target = new RenderTargetBitmap(420, 120, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        return Images.Normalize(target);
    }
}
