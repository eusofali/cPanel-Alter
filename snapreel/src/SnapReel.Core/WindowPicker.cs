namespace SnapReel.Core;

public sealed record WindowInfo(IntPtr Handle, PixelRect Bounds, string Title);

public static class WindowPicker
{
    /// <summary>Returns the first window containing the point; the list is ordered front to back.</summary>
    public static WindowInfo? TopmostAt(IEnumerable<WindowInfo> frontToBack, PixelPoint p) =>
        frontToBack.FirstOrDefault(w => w.Bounds.Contains(p));
}
