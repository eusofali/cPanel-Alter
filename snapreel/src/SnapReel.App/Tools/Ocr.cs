using System;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace SnapReel.App.Tools;

/// <summary>Reads text from a picture with the recognition built into Windows. Nothing leaves the PC.</summary>
internal static class Ocr
{
    public static async Task<string> Read(BitmapSource image)
    {
        var engine = OcrEngine.TryCreateFromUserProfileLanguages()
                     ?? throw new InvalidOperationException(
                         "Windows has no text recognition language installed. Add one in Settings, Time & language, Language & region.");
        var limit = (double)OcrEngine.MaxImageDimension;
        var largest = Math.Max(image.PixelWidth, image.PixelHeight);
        // Screen text is small; recognition is much better on an enlarged copy.
        var scale = Math.Min(largest < 1500 ? 2.0 : 1.0, limit / largest);
        var source = Images.OnWhite(image, scale);
        var pixels = Images.Pixels(source);
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(pixels.AsBuffer(), BitmapPixelFormat.Bgra8,
            source.PixelWidth, source.PixelHeight, BitmapAlphaMode.Ignore);
        var result = await engine.RecognizeAsync(bitmap);
        return string.Join(Environment.NewLine, result.Lines.Select(l => l.Text));
    }
}
