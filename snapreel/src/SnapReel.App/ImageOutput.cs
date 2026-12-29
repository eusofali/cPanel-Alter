using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SnapReel.Core;

namespace SnapReel.App;

internal static class ImageOutput
{
    /// <summary>Makes everything outside a freehand outline transparent.</summary>
    public static BitmapSource Mask(BitmapSource crop, IReadOnlyList<PixelPoint> path, PixelRect bounds)
    {
        var points = path.Select(p => new Point(p.X - bounds.X, p.Y - bounds.Y)).ToList();
        return Render(crop.PixelWidth, crop.PixelHeight, dc =>
        {
            dc.PushClip(Shapes.Polygon(points));
            dc.DrawImage(crop, new Rect(0, 0, crop.PixelWidth, crop.PixelHeight));
        });
    }

    /// <summary>JPEG, BMP and the clipboard's plain bitmap have no transparency, so use white instead of black.</summary>
    private static BitmapSource OnWhite(BitmapSource image) => Render(image.PixelWidth, image.PixelHeight, dc =>
    {
        var all = new Rect(0, 0, image.PixelWidth, image.PixelHeight);
        dc.DrawRectangle(Brushes.White, null, all);
        dc.DrawImage(image, all);
    });

    private static BitmapSource Render(int width, int height, Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) draw(dc);
        var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();
        return target;
    }

    public static void Save(BitmapSource image, string path)
    {
        var format = ImageFormatKindExtensions.FromPath(path);
        BitmapEncoder encoder = format switch
        {
            ImageFormatKind.Jpeg => new JpegBitmapEncoder { QualityLevel = 92 },
            ImageFormatKind.Bmp => new BmpBitmapEncoder(),
            ImageFormatKind.Gif => new GifBitmapEncoder(),
            _ => new PngBitmapEncoder(),
        };
        encoder.Frames.Add(BitmapFrame.Create(format == ImageFormatKind.Png ? image : OnWhite(image)));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    public static string AutoSave(BitmapSource image, Settings settings)
    {
        var folder = string.IsNullOrWhiteSpace(settings.SaveFolder)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "SnapReel")
            : settings.SaveFolder;
        var path = FileNaming.NextPath(folder, settings.Format, DateTime.Now, File.Exists);
        Save(image, path);
        return path;
    }

    public static void Copy(BitmapSource image)
    {
        var data = new DataObject();
        data.SetImage(OnWhite(image));
        var png = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        encoder.Save(png);
        data.SetData("PNG", png, false); // applications that understand it keep transparency

        // Another program may hold the clipboard open for a moment.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(data, true);
                return;
            }
            catch (COMException) when (attempt < 5)
            {
                Thread.Sleep(80);
            }
        }
    }
}
