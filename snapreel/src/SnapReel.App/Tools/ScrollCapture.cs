using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using SnapReel.Core;

namespace SnapReel.App.Tools;

/// <summary>Scrolls an area with the mouse wheel and joins what appears. Esc stops early.</summary>
internal static class ScrollCapture
{
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

    private const int MaxHeight = 30000;

    public static async Task<(BitmapSource Image, string? Warning)> Run(PixelRect area)
    {
        NativeMethods.SetCursorPos(area.X + area.Width / 2, area.Y + area.Height / 2);
        await Task.Delay(400);
        var lastFrame = Frame(area);
        var good = lastFrame;
        var stitcher = new Stitcher(lastFrame, area.Width, area.Height);
        // Small areas get small steps, so each picture still overlaps the one before.
        var notches = area.Height < 500 ? 1 : 2;
        string? warning = null;
        GetAsyncKeyState(0x1B);

        for (var step = 0; step < 400; step++)
        {
            if ((GetAsyncKeyState(0x1B) & 0x8001) != 0) break;
            NativeMethods.mouse_event(0x0800, 0, 0, unchecked((uint)(-120 * notches)), IntPtr.Zero);
            await Task.Delay(400);
            var previousFrame = good;
            lastFrame = Frame(area);
            var result = stitcher.Add(lastFrame);
            if (result != Stitcher.Step.Added)
            {
                await Task.Delay(600); // smooth scrolling or a page still loading
                result = stitcher.Add(lastFrame = Frame(area));
            }
            if (result == Stitcher.Step.Lost)
            {
                var both = new byte[area.Width * area.Height * 8];
                for (var y = 0; y < area.Height; y++)
                {
                    Array.Copy(previousFrame, y * area.Width * 4, both, y * area.Width * 8, area.Width * 4);
                    Array.Copy(lastFrame, y * area.Width * 4, both, y * area.Width * 8 + area.Width * 4, area.Width * 4);
                }
                ImageOutput.Save(Images.FromPixels(both, area.Width * 2, area.Height), System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lost.png"));
            }
            if (result == Stitcher.Step.Added) good = lastFrame;
            if (result == Stitcher.Step.Unchanged) break; // reached the end
            if (result == Stitcher.Step.Lost)
            {
                warning = "Stopped early: the next part could not be matched to the one before. " + stitcher.Detail;
                break;
            }
            if (stitcher.Height >= MaxHeight)
            {
                warning = $"Stopped at {MaxHeight} pixels.";
                break;
            }
        }
        var height = stitcher.Height;
        return (Images.FromPixels(stitcher.ToPixels(), area.Width, height), warning);
    }

    private static byte[] Frame(PixelRect area)
    {
        var pixels = Images.Pixels(Desktop.Grab().Crop(area));
        for (var i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
        return pixels;
    }
}
