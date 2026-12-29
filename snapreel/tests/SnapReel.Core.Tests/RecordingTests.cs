using SnapReel.Core;
using Xunit;

public class RecordingTests
{
    private static float[] Mix(AudioTrack track, long from, int frames)
    {
        var mix = new float[frames * 2];
        track.MixInto(mix, from, frames);
        return mix;
    }

    [Fact]
    public void SilenceFromADeviceBecomesSilenceInTheFile()
    {
        var track = new AudioTrack();
        var block = Enumerable.Repeat(0.5f, 480 * 2).ToArray();
        track.Write(block, 2, 48000, 480);
        track.Write(block, 2, 48000, 96000); // nothing for two seconds, then sound again
        var mix = Mix(track, 0, 96000);
        Assert.Equal(0.5f, mix[100 * 2]);
        Assert.Equal(0f, mix[48000 * 2]);
        Assert.Equal(0.5f, mix[95900 * 2]);
    }

    [Fact]
    public void JitterDoesNotLeaveHoles()
    {
        var track = new AudioTrack();
        var block = Enumerable.Repeat(0.5f, 480).ToArray(); // mono
        track.Write(block, 1, 48000, 480);
        track.Write(block, 1, 48000, 2000); // delivered late
        var mix = Mix(track, 0, 960);
        Assert.All(mix.Skip(2), v => Assert.Equal(0.5f, v));
    }

    [Theory]
    [InlineData(48960)] // two percent fast
    [InlineData(47040)] // two percent slow
    public void AFastOrSlowDeviceStaysInStep(int actualRate)
    {
        var track = new AudioTrack();
        var chunk = new float[actualRate / 100 * 2];
        var mix = new float[480 * 2];
        for (var i = 1; i <= 100 * 600; i++) // ten minutes in 10 ms steps
        {
            Array.Fill(chunk, 0.25f);
            track.Write(chunk, 2, 48000, i * 480L);
            if (i <= 50) continue;
            Array.Clear(mix);
            track.MixInto(mix, (i - 51) * 480L, 480);
        }
        // Still delivering sound at the read position after ten minutes: neither run away nor run dry.
        Assert.Contains(0.25f, mix);
    }

    [Fact]
    public void ResamplesToFortyEightKilohertz()
    {
        var track = new AudioTrack();
        track.Write(Enumerable.Repeat(1f, 44100 * 2).ToArray(), 2, 44100, 48000);
        var mix = Mix(track, 0, 48000);
        Assert.InRange(mix.Count(v => v > 0.99f), 95900, 96000);
    }

    [Fact]
    public void PcmIsClipped()
    {
        var bytes = new byte[4];
        AudioTrack.ToPcm16([2f, -2f], 1, bytes);
        Assert.Equal(short.MaxValue, BitConverter.ToInt16(bytes, 0));
        Assert.Equal(-short.MaxValue, BitConverter.ToInt16(bytes, 2));
    }

    [Theory]
    [InlineData(1921, 1081, 1920, 1080)]
    [InlineData(5760, 1080, 4096, 768)]
    [InlineData(1, 1, 2, 2)]
    public void VideoSizeIsEvenAndEncodable(int w, int h, int ew, int eh) => Assert.Equal((ew, eh), VideoSize.Fit(w, h));

    [Fact]
    public void ScheduledTimeIsTheNextOccurrence()
    {
        var now = new DateTime(2026, 3, 1, 14, 0, 0);
        Assert.True(Schedule.TryNext("14:30", now, out var later));
        Assert.Equal(now.AddMinutes(30), later);
        Assert.True(Schedule.TryNext("9:00", now, out var tomorrow));
        Assert.Equal(new DateTime(2026, 3, 2, 9, 0, 0), tomorrow);
        Assert.False(Schedule.TryNext("25:00", now, out _));
        Assert.False(Schedule.TryNext("soon", now, out _));
    }
}
