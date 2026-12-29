namespace SnapReel.Core;

/// <summary>
/// Joins successive pictures of a scrolling area into one tall picture. Frames are 32-bit pixels, top row
/// first. Parts that do not move (a fixed header or footer) are kept once.
/// </summary>
public sealed class Stitcher
{
    private readonly int _width, _height, _stride, _compared;
    private readonly MemoryStream _rows = new();
    private byte[] _previous;
    private int _header = -1, _footer;

    public enum Step { Added, Unchanged, Lost }

    public Stitcher(byte[] first, int width, int height)
    {
        _width = width;
        _height = height;
        _stride = width * 4;
        // A scroll bar at the right edge moves on its own, so it is left out of the comparison.
        _compared = (width > 120 ? width - 24 : width) * 4;
        _previous = first;
    }

    /// <summary>The height the result has so far.</summary>
    public int Height => _header < 0 ? _height : (int)(_rows.Length / _stride) + _footer;

    public Step Add(byte[] next)
    {
        var same = 0;
        while (same < _height && RowsMatch(_previous, same, next, same)) same++;
        if (same == _height) return Step.Unchanged;

        int header = _header, footer = _footer;
        if (header < 0)
        {
            header = same;
            footer = 0;
            while (footer < _height - header && RowsMatch(_previous, _height - 1 - footer, next, _height - 1 - footer)) footer++;
        }
        var bottom = _height - footer;
        var shift = FindShift(_previous, next, header, bottom);
        if (shift <= 0) return Step.Lost;

        if (_header < 0)
        {
            (_header, _footer) = (header, footer);
            _rows.Write(_previous, 0, bottom * _stride);
        }
        _rows.Write(next, (bottom - shift) * _stride, shift * _stride);
        _previous = next;
        return Step.Added;
    }

    /// <summary>The joined picture; its height is <see cref="Height"/>.</summary>
    public byte[] ToPixels()
    {
        if (_header < 0) return _previous;
        var result = new byte[Height * _stride];
        var length = (int)_rows.Length;
        Array.Copy(_rows.GetBuffer(), result, length);
        Array.Copy(_previous, (_height - _footer) * _stride, result, length, _footer * _stride);
        return result;
    }

    /// <summary>How many rows the content moved up between two frames, or 0 if that cannot be told.</summary>
    private int FindShift(byte[] before, byte[] after, int top, int bottom)
    {
        // Rows that differ from the one above carry position; blank areas would match anywhere.
        var telling = new List<int>();
        for (var y = top + 1; y < bottom; y++)
            if (!RowsMatch(after, y - 1, after, y)) telling.Add(y);

        int best = 0, bestMatches = 0;
        double bestScore = 0;
        for (var shift = 1; shift <= bottom - top - 8; shift++)
        {
            int matches = 0, total = 0;
            foreach (var y in telling)
            {
                if (y + shift >= bottom) break;
                total++;
                if (RowsMatch(after, y, before, y + shift)) matches++;
            }
            if (matches < 4) continue;
            var score = (double)matches / total;
            if (score > bestScore + 1e-9 || (score > bestScore - 1e-9 && matches > bestMatches))
                (best, bestScore, bestMatches) = (shift, score, matches);
        }
        return bestScore >= 0.9 ? best : 0;
    }

    /// <summary>
    /// True when two rows show the same thing. Text is redrawn very slightly differently after scrolling,
    /// so small differences in shade are allowed; different content differs far more.
    /// </summary>
    private bool RowsMatch(byte[] a, int rowA, byte[] b, int rowB)
    {
        var one = a.AsSpan(rowA * _stride, _compared);
        var two = b.AsSpan(rowB * _stride, _compared);
        if (one.SequenceEqual(two)) return true;
        var different = 0;
        for (var i = 0; i < _compared; i += 4)
            if (Math.Abs(one[i] - two[i]) > 32 || Math.Abs(one[i + 1] - two[i + 1]) > 32 || Math.Abs(one[i + 2] - two[i + 2]) > 32)
                if (++different > 2) return false;
        return true;
    }
}
