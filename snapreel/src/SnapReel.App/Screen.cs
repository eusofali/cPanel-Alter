using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SnapReel.Core;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;
using static SnapReel.App.NativeMethods;

namespace SnapReel.App;

/// <summary>A frozen picture of the whole desktop and where it sits in screen coordinates.</summary>
internal sealed record Snapshot(BitmapSource Image, PixelRect Bounds)
{
    public BitmapSource Crop(PixelRect screenRect)
    {
        var r = screenRect.Intersect(Bounds).Offset(-Bounds.X, -Bounds.Y);
        if (r.IsEmpty) throw new InvalidOperationException("The selection is outside the screen.");
        var cropped = new CroppedBitmap(Image, new System.Windows.Int32Rect(r.X, r.Y, r.Width, r.Height));
        var copy = new WriteableBitmap(cropped); // releases the full-desktop picture
        copy.Freeze();
        return copy;
    }
}

internal static class Desktop
{
    public static PixelRect VirtualBounds
    {
        get
        {
            var v = Forms.SystemInformation.VirtualScreen;
            return new PixelRect(v.X, v.Y, v.Width, v.Height);
        }
    }

    public static PixelPoint Cursor
    {
        get
        {
            GetCursorPos(out var p);
            return new PixelPoint(p.X, p.Y);
        }
    }

    public static Snapshot Grab()
    {
        var b = VirtualBounds;
        using var bitmap = new Drawing.Bitmap(b.Width, b.Height, Drawing.Imaging.PixelFormat.Format32bppRgb);
        using (var g = Drawing.Graphics.FromImage(bitmap))
            g.CopyFromScreen(b.X, b.Y, 0, 0, new Drawing.Size(b.Width, b.Height), Drawing.CopyPixelOperation.SourceCopy);

        var data = bitmap.LockBits(new Drawing.Rectangle(0, 0, b.Width, b.Height),
            Drawing.Imaging.ImageLockMode.ReadOnly, bitmap.PixelFormat);
        try
        {
            var image = BitmapSource.Create(b.Width, b.Height, 96, 96, PixelFormats.Bgr32, null,
                data.Scan0, data.Stride * b.Height, data.Stride);
            image.Freeze();
            return new Snapshot(image, b);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    /// <summary>Visible top-level windows of other applications, front to back.</summary>
    public static List<WindowInfo> Windows()
    {
        var list = new List<WindowInfo>();
        var screen = VirtualBounds;
        var own = (uint)Environment.ProcessId;
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == own) return true;
            if ((GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64() & WS_EX_TRANSPARENT) != 0) return true;
            if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;

            // The DWM frame excludes the invisible resize border that GetWindowRect includes.
            if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT r, Marshal.SizeOf<RECT>()) != 0
                && !GetWindowRect(hwnd, out r)) return true;
            var bounds = PixelRect.FromEdges(r.Left, r.Top, r.Right, r.Bottom).Intersect(screen);
            if (bounds.IsEmpty) return true;

            var title = new StringBuilder(256);
            GetWindowText(hwnd, title, title.Capacity);
            list.Add(new WindowInfo(hwnd, bounds, title.ToString()));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    /// <summary>
    /// The deepest control of a window at a point, found through UI Automation. Searching from the
    /// window handle means the selection overlay on top does not get in the way.
    /// </summary>
    public static PixelRect ElementAt(WindowInfo window, PixelPoint point)
    {
        var best = window.Bounds;
        try
        {
            var walker = TreeWalker.ControlViewWalker;
            var current = AutomationElement.FromHandle(window.Handle);
            for (var depth = 0; depth < 30 && current != null; depth++)
            {
                AutomationElement? next = null;
                var nextRect = default(PixelRect);
                var seen = 0;
                for (var child = walker.GetFirstChild(current); child != null && seen++ < 500; child = walker.GetNextSibling(child))
                {
                    var r = child.Current.BoundingRectangle;
                    if (r.IsEmpty || double.IsInfinity(r.Width)) continue;
                    var rect = new PixelRect((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height).Intersect(window.Bounds);
                    if (!rect.Contains(point) || (next != null && rect.Area >= nextRect.Area)) continue;
                    next = child;
                    nextRect = rect;
                }
                if (next != null) best = nextRect;
                current = next;
            }
        }
        catch (Exception e) when (e is ElementNotAvailableException or COMException or InvalidOperationException
                                      or ArgumentException or TimeoutException)
        {
            // The target closed or does not support automation: keep the best rectangle so far.
        }
        return best;
    }
}
