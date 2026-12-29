namespace SnapReel.Core;

/// <summary>A point in physical screen pixels. Negative values are valid on multi-monitor desktops.</summary>
public readonly record struct PixelPoint(int X, int Y);

/// <summary>A rectangle in physical screen pixels; Right and Bottom are exclusive.</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;
    public long Area => IsEmpty ? 0 : (long)Width * Height;

    public static PixelRect FromEdges(int left, int top, int right, int bottom) =>
        new(left, top, right - left, bottom - top);

    /// <summary>The rectangle dragged between two cursor positions, including both pixels.</summary>
    public static PixelRect FromDrag(PixelPoint a, PixelPoint b) =>
        FromEdges(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X) + 1, Math.Max(a.Y, b.Y) + 1);

    public static PixelRect BoundingBox(IReadOnlyList<PixelPoint> points) =>
        points.Count == 0
            ? default
            : FromEdges(points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X) + 1, points.Max(p => p.Y) + 1);

    public bool Contains(PixelPoint p) => p.X >= X && p.X < Right && p.Y >= Y && p.Y < Bottom;

    public PixelRect Intersect(PixelRect other)
    {
        var r = FromEdges(Math.Max(X, other.X), Math.Max(Y, other.Y),
                          Math.Min(Right, other.Right), Math.Min(Bottom, other.Bottom));
        return r.IsEmpty ? default : r;
    }

    public PixelRect Offset(int dx, int dy) => new(X + dx, Y + dy, Width, Height);

    /// <summary>A fixed-size region centred on the cursor and kept inside the bounds.</summary>
    public static PixelRect FixedAt(PixelPoint centre, int width, int height, PixelRect bounds)
    {
        width = Math.Clamp(width, 1, Math.Max(1, bounds.Width));
        height = Math.Clamp(height, 1, Math.Max(1, bounds.Height));
        var x = Math.Clamp(centre.X - width / 2, bounds.X, Math.Max(bounds.X, bounds.Right - width));
        var y = Math.Clamp(centre.Y - height / 2, bounds.Y, Math.Max(bounds.Y, bounds.Bottom - height));
        return new PixelRect(x, y, width, height);
    }
}
