using System.Diagnostics;
using System.Globalization;

namespace SnapReel.Core;

public static class VideoSize
{
    /// <summary>The even output size H.264 needs, shrunk if necessary to what the encoder accepts.</summary>
    public static (int Width, int Height) Fit(int width, int height, int maxWidth = 4096, int maxHeight = 2304)
    {
        var scale = Math.Min(1.0, Math.Min((double)maxWidth / width, (double)maxHeight / height));
        return (Math.Max(2, (int)(width * scale) & ~1), Math.Max(2, (int)(height * scale) & ~1));
    }
}

/// <summary>Recording time, which stands still while paused.</summary>
public sealed class RecordingClock
{
    private readonly Stopwatch _watch = new();
    public TimeSpan Elapsed => _watch.Elapsed;
    public bool Paused => !_watch.IsRunning;
    public void Start() => _watch.Start();
    public void Pause() => _watch.Stop();
}

public static class Schedule
{
    /// <summary>The next time the clock shows "HH:mm": later today, otherwise tomorrow.</summary>
    public static bool TryNext(string text, DateTime now, out DateTime start)
    {
        start = default;
        if (!TimeOnly.TryParseExact(text.Trim(), ["H:mm", "HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            return false;
        start = now.Date + time.ToTimeSpan();
        if (start <= now) start = start.AddDays(1);
        return true;
    }
}
