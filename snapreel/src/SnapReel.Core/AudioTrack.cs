namespace SnapReel.Core;

/// <summary>
/// One audio source placed on the recording's timeline as 48 kHz stereo. Devices deliver nothing while
/// silent and run on their own clocks, so data is positioned by when it arrived: gaps become silence and
/// a device that runs ahead has audio dropped. This keeps sound in step with the picture.
/// </summary>
public sealed class AudioTrack
{
    public const int Rate = 48000;
    private const int GapTolerance = Rate / 10;   // shorter gaps are delivery jitter, not silence
    private const int DriftTolerance = Rate / 5;

    private readonly float[] _ring = new float[Rate * 10 * 2];
    private readonly object _lock = new();
    private long _next = -1;       // where the next delivery continues
    private long _readTo;          // everything before this has been handed out
    private double _phase;         // resampler position between source frames
    private float _lastLeft, _lastRight;

    /// <param name="arrivalFrame">The recording clock, in 48 kHz frames, when this data was delivered.</param>
    public void Write(ReadOnlySpan<float> samples, int channels, int sampleRate, long arrivalFrame)
    {
        lock (_lock)
        {
            var converted = Convert(samples, channels, sampleRate);
            var count = converted.Count / 2;
            if (count == 0) return;
            var start = arrivalFrame - count;
            var skip = 0;
            if (_next < 0 || start - _next > GapTolerance) _next = start;
            else if (_next - start > DriftTolerance) skip = (int)Math.Min(count, _next - start);

            for (var i = skip; i < count; i++, _next++)
            {
                if (_next < _readTo || _next - _readTo >= _ring.Length / 2) continue;
                var at = (int)(_next % (_ring.Length / 2)) * 2;
                _ring[at] = converted[i * 2];
                _ring[at + 1] = converted[i * 2 + 1];
            }
        }
    }

    /// <summary>Adds this track to <paramref name="mix"/> for consecutive frames starting at <paramref name="from"/>.</summary>
    public void MixInto(float[] mix, long from, int frames)
    {
        lock (_lock)
        {
            for (var i = 0; i < frames; i++)
            {
                var at = (int)((from + i) % (_ring.Length / 2)) * 2;
                mix[i * 2] += _ring[at];
                mix[i * 2 + 1] += _ring[at + 1];
                _ring[at] = _ring[at + 1] = 0;
            }
            _readTo = from + frames;
        }
    }

    public static void ToPcm16(float[] mix, int frames, byte[] destination)
    {
        for (var i = 0; i < frames * 2; i++)
        {
            var v = (short)(Math.Clamp(mix[i], -1f, 1f) * short.MaxValue);
            destination[i * 2] = (byte)v;
            destination[i * 2 + 1] = (byte)(v >> 8);
        }
    }

    private List<float> Convert(ReadOnlySpan<float> samples, int channels, int sampleRate)
    {
        var frames = samples.Length / channels;
        var result = new List<float>((int)((long)frames * Rate / sampleRate + 2) * 2);
        var step = (double)sampleRate / Rate;
        for (var f = 0; f < frames; f++)
        {
            float left = samples[f * channels], right = channels > 1 ? samples[f * channels + 1] : left;
            for (; _phase < 1; _phase += step)
            {
                var t = (float)_phase;
                result.Add(_lastLeft + (left - _lastLeft) * t);
                result.Add(_lastRight + (right - _lastRight) * t);
            }
            _phase -= 1;
            _lastLeft = left;
            _lastRight = right;
        }
        return result;
    }
}
