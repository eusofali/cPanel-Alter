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

    public string Detail { get; private set; } = "";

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
        var before = Hashes(_previous);
        var after = Hashes(next);
        var same = 0;
        while (same < _height && before[same] == after[same]) same++;
        if (same == _height) return Step.Unchanged;

        int header = _header, footer = _footer;
        if (header < 0)
        {
            header = same;
            footer = 0;
            while (footer < _height - header && before[_height - 1 - footer] == after[_height - 1 - footer]) footer++;
        }
        var bottom = _height - footer;
        var shift = FindShift(before, after, header, bottom);
        if (shift <= 0)
        {
            var moved = Enumerable.Range(1, _height - 1).Select(s =>
                (s, n: Enumerable.Range(header, Math.Max(0, bottom - header - s)).Count(y => after[y] != after[y - 1] && after[y] == before[y + s])))
                .OrderByDescending(t => t.n).Take(3);
            var telling = Enumerable.Range(header + 1, Math.Max(0, bottom - header - 1)).Count(y => after[y] != after[y - 1]);
            var differing = Enumerable.Range(0, _height).Where(y => before[y] != after[y]).ToList();
            Detail = $"header {header} footer {footer} telling {telling} best {string.Join(" ", moved)} differing {differing.Count} from {differing.First()} to {differing.Last()}";
            var s0 = moved.First().s;
            var bad = Enumerable.Range(header, bottom - header - s0).Where(y => after[y] != before[y + s0]).ToList();
            Detail += $" | unmatched rows at {s0}: {bad.Count}: " + string.Join(" ", bad.Take(40).Select(y =>
            {
                var xs = Enumerable.Range(0, _compared / 4).Where(x => BitConverter.ToInt32(next, y * _stride + x * 4) != BitConverter.ToInt32(_previous, (y + s0) * _stride + x * 4)).ToList();
                var max = xs.Max(x => Enumerable.Range(0, 3).Max(c => Math.Abs(next[y * _stride + x * 4 + c] - _previous[(y + s0) * _stride + x * 4 + c])));
                return $"{y}:{xs.Count}px[{xs.First()}-{xs.Last()}]d{max}";
            }));
            return Step.Lost;
        }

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
    private static int FindShift(ulong[] before, ulong[] after, int top, int bottom)
    {
        // Rows that differ from the one above carry position; blank areas would match anywhere.
        var telling = new bool[after.Length];
        for (var y = top + 1; y < bottom; y++) telling[y] = after[y] != after[y - 1];

        int best = 0, bestMatches = 0;
        double bestScore = 0;
        for (var shift = 1; shift <= bottom - top - 8; shift++)
        {
            int matches = 0, total = 0;
            for (var y = top; y + shift < bottom; y++)
            {
                if (!telling[y]) continue;
                total++;
                if (after[y] == before[y + shift]) matches++;
            }
            if (matches < 4) continue;
            var score = (double)matches / total;
            if (score > bestScore + 1e-9 || (score > bestScore - 1e-9 && matches > bestMatches))
                (best, bestScore, bestMatches) = (shift, score, matches);
        }
        return bestScore >= 0.9 ? best : 0;
    }

    private ulong[] Hashes(byte[] pixels)
    {
        var result = new ulong[_height];
        for (var y = 0; y < _height; y++)
        {
            var hash = 14695981039346656037UL;
            var start = y * _stride;
            for (var i = start; i < start + _compared; i += 4)
                hash = (hash ^ BitConverter.ToUInt32(pixels, i)) * 1099511628211UL;
            result[y] = hash;
        }
        return result;
    }
}
