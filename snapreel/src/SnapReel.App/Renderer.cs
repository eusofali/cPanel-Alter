using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SnapReel.Core;

namespace SnapReel.App;

/// <summary>The picture and what is drawn on it. Immutable, so undo simply returns to an earlier one.</summary>
internal enum PictureEffect { DropShadow, Frame, TornEdge, FadeEdge, Caption, Watermark }

internal sealed record Picture(BitmapSource Image, IReadOnlyList<Annotation> Items);

/// <summary>Draws a picture. The screen and the exported file share this code, so they always match.</summary>
internal static class Renderer
{
    private static readonly ConditionalWeakTable<BitmapSource, Dictionary<Int32Rect, BitmapSource>> Blurs = new();

    public static void Draw(DrawingContext dc, Picture picture)
    {
        var image = picture.Image;
        dc.DrawImage(image, new Rect(0, 0, image.PixelWidth, image.PixelHeight));
        foreach (var a in picture.Items) Draw(dc, a, image);
    }

    public static BitmapSource Flatten(Picture picture)
    {
        if (picture.Items.Count == 0) return picture.Image;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) Draw(dc, picture);
        var target = new RenderTargetBitmap(picture.Image.PixelWidth, picture.Image.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();
        return target;
    }

    public static FormattedText Format(string text, double size, Brush brush) => new(text, CultureInfo.CurrentCulture,
        FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold,
        FontStretches.Normal), size, brush, 1.0);

    private static void Draw(DrawingContext dc, Annotation a, BitmapSource image)
    {
        var color = Color.FromArgb((byte)(a.Color >> 24), (byte)(a.Color >> 16), (byte)(a.Color >> 8), (byte)a.Color);
        var brush = new SolidColorBrush(color);
        var pen = new Pen(brush, a.Thickness)
        {
            StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round,
        };
        var box = new Rect(a.Left, a.Top, a.Width, a.Height);
        Point from = new(a.A.X, a.A.Y), to = new(a.B.X, a.B.Y);

        switch (a.Kind)
        {
            case AnnotationKind.Line:
                dc.DrawLine(pen, from, to);
                break;
            case AnnotationKind.Arrow:
                var direction = to - from;
                if (direction.Length < 1) break;
                direction.Normalize();
                var head = Math.Min(Math.Max(12, a.Thickness * 4), (to - from).Length);
                var side = new Vector(-direction.Y, direction.X) * head * 0.45;
                var back = to - direction * head;
                dc.DrawLine(pen, from, back);
                dc.DrawGeometry(brush, null, Shapes.Polygon(new[] { to, back + side, back - side }));
                break;
            case AnnotationKind.Rectangle:
                dc.DrawRectangle(null, pen, box);
                break;
            case AnnotationKind.Ellipse:
                dc.DrawEllipse(null, pen, new Point(box.X + box.Width / 2, box.Y + box.Height / 2), box.Width / 2, box.Height / 2);
                break;
            case AnnotationKind.Pen when a.Points.Length > 1:
                var path = new StreamGeometry();
                using (var c = path.Open())
                {
                    c.BeginFigure(new Point(a.Points[0].X, a.Points[0].Y), false, false);
                    c.PolyLineTo(a.Points.Skip(1).Select(p => new Point(p.X, p.Y)).ToList(), true, true);
                }
                dc.DrawGeometry(null, pen, path);
                break;
            case AnnotationKind.Highlight:
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(100, color.R, color.G, color.B)), null, box);
                break;
            case AnnotationKind.Redact:
                dc.DrawRectangle(brush, null, box);
                break;
            case AnnotationKind.Blur:
                DrawBlur(dc, a, image);
                break;
            case AnnotationKind.Step:
                dc.DrawEllipse(brush, new Pen(Brushes.White, 2), from, a.StepRadius, a.StepRadius);
                var number = Format(a.Number.ToString(CultureInfo.CurrentCulture), a.FontSize, Contrast(color));
                dc.DrawText(number, new Point(from.X - number.Width / 2, from.Y - number.Height / 2));
                break;
            case AnnotationKind.Text:
                var text = Format(a.Text, a.FontSize, brush);
                dc.DrawText(text, new Point(a.Left + (a.Width - text.WidthIncludingTrailingWhitespace) / 2,
                    a.Top + (a.Height - text.Height) / 2));
                break;
        }
    }

    private static Brush Contrast(Color c) => c.R * 299 + c.G * 587 + c.B * 114 > 150000 ? Brushes.Black : Brushes.White;

    private static void DrawBlur(DrawingContext dc, Annotation a, BitmapSource image)
    {
        int x0 = Math.Clamp((int)Math.Floor(a.Left), 0, image.PixelWidth), y0 = Math.Clamp((int)Math.Floor(a.Top), 0, image.PixelHeight);
        int x1 = Math.Clamp((int)Math.Ceiling(a.Left + a.Width), 0, image.PixelWidth);
        int y1 = Math.Clamp((int)Math.Ceiling(a.Top + a.Height), 0, image.PixelHeight);
        if (x1 - x0 < 1 || y1 - y0 < 1) return;
        var area = new Int32Rect(x0, y0, x1 - x0, y1 - y0);
        var cache = Blurs.GetOrCreateValue(image);
        if (!cache.TryGetValue(area, out var blurred))
        {
            var pixels = Images.Pixels(new CroppedBitmap(image, area));
            // Large blocks: small ones can leave text readable.
            PixelOps.Pixelate(pixels, area.Width, area.Height, Math.Max(16, Math.Min(area.Width, area.Height) / 3));
            blurred = Images.FromPixels(pixels, area.Width, area.Height);
            if (cache.Count > 30) cache.Clear();
            cache[area] = blurred;
        }
        dc.DrawImage(blurred, new Rect(area.X, area.Y, area.Width, area.Height));
    }
}

/// <summary>Whole-picture operations. Each returns a new picture.</summary>
internal static class Images
{
    public static byte[] Pixels(BitmapSource image)
    {
        var bgra = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
        bgra.CopyPixels(pixels, image.PixelWidth * 4, 0);
        return pixels;
    }

    public static BitmapSource FromPixels(byte[] pixels, int width, int height)
    {
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        image.Freeze();
        return image;
    }

    /// <summary>Loads a file into memory, ignoring its DPI so one image pixel is one editor unit.</summary>
    public static BitmapSource Load(string path)
    {
        using var stream = System.IO.File.OpenRead(path);
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        return Normalize(frame);
    }

    public static BitmapSource Normalize(BitmapSource image) => FromPixels(Pixels(image), image.PixelWidth, image.PixelHeight);

    public static Picture Crop(Picture p, Int32Rect area)
    {
        var image = Normalize(new CroppedBitmap(p.Image, area));
        return new Picture(image, p.Items.Select(a => a.Move(-area.X, -area.Y)).ToList());
    }

    public static Picture Rotate(Picture p, bool clockwise)
    {
        int width = p.Image.PixelWidth, height = p.Image.PixelHeight;
        var image = Normalize(new TransformedBitmap(p.Image, new RotateTransform(clockwise ? 90 : 270)));
        PointD Map(PointD q) => clockwise ? new(height - q.Y, q.X) : new(q.Y, width - q.X);
        return new Picture(image, p.Items.Select(a => a.Map(Map)).ToList());
    }

    public static Picture Resize(Picture p, int width, int height)
    {
        double sx = (double)width / p.Image.PixelWidth, sy = (double)height / p.Image.PixelHeight;
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen()) dc.DrawImage(p.Image, new Rect(0, 0, width, height));
        var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        var scale = Math.Sqrt(sx * sy);
        return new Picture(Normalize(target), p.Items.Select(a => a.Map(q => new(q.X * sx, q.Y * sy), scale)).ToList());
    }

    public static Picture Adjust(Picture p, int brightness, int contrast)
    {
        var pixels = Pixels(p.Image);
        PixelOps.Adjust(pixels, brightness, contrast);
        return p with { Image = FromPixels(pixels, p.Image.PixelWidth, p.Image.PixelHeight) };
    }

    /// <summary>A scaled copy with transparency filled in white.</summary>
    public static BitmapSource OnWhite(BitmapSource image, double scale = 1)
    {
        int width = Math.Max(1, (int)(image.PixelWidth * scale)), height = Math.Max(1, (int)(image.PixelHeight * scale));
        return Compose(width, height, dc =>
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
            dc.DrawImage(image, new Rect(0, 0, width, height));
        });
    }

    private static BitmapSource Compose(int width, int height, Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen()) draw(dc);
        var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();
        return Normalize(target);
    }

    /// <summary>
    /// Decorates the finished picture. Drawn objects become part of it, so undo is the way back.
    /// </summary>
    public static Picture Apply(Picture p, PictureEffect effect, string text = "")
    {
        var image = Renderer.Flatten(p);
        int w = image.PixelWidth, h = image.PixelHeight;
        var all = new Rect(0, 0, w, h);
        BitmapSource result;
        switch (effect)
        {
            case PictureEffect.DropShadow:
                const int reach = 14;
                result = Compose(w + reach * 2, h + reach * 2, dc =>
                {
                    for (var i = reach; i > 0; i--)
                        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(9, 0, 0, 0)), null,
                            new Rect(reach - i + 4, reach - i + 4, w + i * 2, h + i * 2), i, i);
                    dc.DrawImage(image, new Rect(reach - 2, reach - 2, w, h));
                });
                break;
            case PictureEffect.Frame:
                result = Compose(w + 24, h + 24, dc =>
                {
                    dc.DrawRectangle(Brushes.White, new Pen(Brushes.DimGray, 2), new Rect(1, 1, w + 22, h + 22));
                    dc.DrawImage(image, new Rect(12, 12, w, h));
                });
                break;
            case PictureEffect.TornEdge:
                var random = new Random(w * 31 + h);
                var outline = new List<Point> { new(0, 0), new(w, 0) };
                for (var x = w; x > 0; x -= 9) outline.Add(new Point(x, h - random.Next(0, Math.Min(14, h / 2 + 1))));
                outline.Add(new Point(0, h - 6));
                result = Compose(w, h, dc =>
                {
                    dc.PushClip(Shapes.Polygon(outline));
                    dc.DrawImage(image, all);
                });
                break;
            case PictureEffect.FadeEdge:
                var pixels = Pixels(image);
                PixelOps.FadeEdges(pixels, w, h, Math.Min(24, Math.Min(w, h) / 4));
                result = FromPixels(pixels, w, h);
                break;
            case PictureEffect.Caption:
                var caption = Renderer.Format(text, Math.Clamp(w / 36.0, 14, 36), Brushes.Black);
                caption.MaxTextWidth = Math.Max(1, w - 16);
                caption.TextAlignment = TextAlignment.Center;
                var band = (int)Math.Ceiling(caption.Height) + 16;
                result = Compose(w, h + band, dc =>
                {
                    dc.DrawRectangle(Brushes.White, null, new Rect(0, h, w, band));
                    dc.DrawImage(image, all);
                    dc.DrawText(caption, new Point(8, h + 8));
                });
                break;
            default: // watermark, bottom right
                var size = Math.Clamp(w / 28.0, 14, 48);
                var light = Renderer.Format(text, size, new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)));
                var dark = Renderer.Format(text, size, new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)));
                var at = new Point(Math.Max(0, w - light.Width - 14), Math.Max(0, h - light.Height - 10));
                result = Compose(w, h, dc =>
                {
                    dc.DrawImage(image, all);
                    dc.DrawText(dark, at + new Vector(1.5, 1.5)); // readable on light and dark pictures
                    dc.DrawText(light, at);
                });
                break;
        }
        return new Picture(result, new List<Annotation>());
    }

    public static Picture Sharpen(Picture p)
    {
        int w = p.Image.PixelWidth, h = p.Image.PixelHeight;
        return p with { Image = FromPixels(PixelOps.Sharpen(Pixels(p.Image), w, h), w, h) };
    }
}
