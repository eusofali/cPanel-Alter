using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using SnapReel.Core;
using Vortice.MediaFoundation;

namespace SnapReel.App.Recording;

internal sealed record RecorderOptions(
    PixelRect Area, string Path, int Fps, bool Pointer,
    IReadOnlyList<IAudioSource> Audio, IOverlaySource? Overlay, ClickWatcher? Clicks);

/// <summary>Records a screen area and sound into an MP4 (H.264 and AAC) on its own thread.</summary>
internal sealed class Recorder : IDisposable
{
    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint ms);
    [DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint flags);

    private const long TicksPerSecond = 10_000_000;
    private const int AudioDelay = AudioTrack.Rate * 3 / 10; // lets late deliveries arrive before mixing

    private readonly RecorderOptions _options;
    private readonly RecordingClock _clock = new();
    private readonly List<AudioTrack> _tracks = new();
    private readonly ManualResetEventSlim _ready = new();
    private readonly Thread _thread;
    private volatile bool _stop;
    private Exception? _error;

    /// <summary>Raised on the recording thread if recording has to end by itself.</summary>
    public event Action<Exception>? Failed;

    public TimeSpan Elapsed => _clock.Elapsed;
    public bool Paused => _clock.Paused;
    public int Frames { get; private set; }

    /// <summary>Returns once the file is open and recording has begun; throws if it cannot start.</summary>
    public Recorder(RecorderOptions options)
    {
        _options = options;
        _thread = new Thread(Run) { Name = "recorder", IsBackground = false };
        _thread.Start();
        _ready.Wait();
        if (_error != null)
        {
            _thread.Join();
            throw new InvalidOperationException("Recording could not start. " + _error.Message, _error);
        }
    }

    public void Pause() => _clock.Pause();
    public void Resume() => _clock.Start();

    /// <summary>Finishes the file.</summary>
    public void Stop()
    {
        _stop = true;
        _thread.Join();
    }

    public void Dispose() => Stop();

    private void Run()
    {
        var started = false;
        try
        {
            MediaFactory.MFStartup(false).CheckError();
            timeBeginPeriod(1);
            SetThreadExecutionState(0x80000003); // keep the PC and display awake
            try
            {
                using var frames = new ScreenFrames(_options.Area);
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(_options.Path))!);
                using var writer = OpenWriter(frames.Width, frames.Height, out var video, out var audio);
                writer.BeginWriting();
                StartAudio();
                _clock.Start();
                started = true;
                _ready.Set();
                Record(frames, writer, video, audio);
                writer.Finalize();
            }
            finally
            {
                foreach (var source in _options.Audio) source.Dispose();
                SetThreadExecutionState(0x80000000);
                timeEndPeriod(1);
                MediaFactory.MFShutdown();
            }
        }
        catch (Exception e)
        {
            _error = e;
            if (started) Failed?.Invoke(e);
        }
        finally
        {
            _ready.Set();
        }
    }

    private void StartAudio()
    {
        foreach (var source in _options.Audio)
        {
            var track = new AudioTrack();
            _tracks.Add(track);
            source.Start((samples, channels, rate) =>
            {
                if (!_clock.Paused)
                    track.Write(samples, channels, rate, (long)(_clock.Elapsed.TotalSeconds * AudioTrack.Rate));
            });
        }
    }

    private void Record(ScreenFrames frames, IMFSinkWriter writer, int video, int audio)
    {
        var fps = _options.Fps;
        long nextFrame = 0, audioFrames = 0;
        while (!_stop)
        {
            var elapsed = _clock.Elapsed.TotalSeconds;
            if (!_clock.Paused && elapsed * fps >= nextFrame)
            {
                // If encoding falls behind, skip ahead so the picture never lags the sound.
                nextFrame = (long)(elapsed * fps);
                frames.Grab(_options.Pointer, _options.Clicks, _options.Overlay);
                WriteVideo(writer, video, frames, nextFrame * TicksPerSecond / fps, TicksPerSecond / fps);
                Frames++;
                nextFrame++;
            }
            if (audio >= 0)
                audioFrames = WriteAudio(writer, audio, audioFrames, (long)(_clock.Elapsed.TotalSeconds * AudioTrack.Rate) - AudioDelay);
            Thread.Sleep(2);
        }
        if (audio >= 0) WriteAudio(writer, audio, audioFrames, (long)(_clock.Elapsed.TotalSeconds * AudioTrack.Rate));
    }

    private static void WriteVideo(IMFSinkWriter writer, int stream, ScreenFrames frames, long time, long duration)
    {
        var length = frames.Width * frames.Height * 4;
        using var buffer = MediaFactory.MFCreateMemoryBuffer(length);
        buffer.Lock(out var data, out _, out _);
        unsafe
        {
            Buffer.MemoryCopy((void*)frames.Bits, (void*)data, length, length);
        }
        buffer.Unlock();
        buffer.CurrentLength = length;
        Write(writer, stream, buffer, time, duration);
    }

    private long WriteAudio(IMFSinkWriter writer, int stream, long from, long to)
    {
        while (to - from >= AudioTrack.Rate / 100)
        {
            var count = (int)Math.Min(to - from, AudioTrack.Rate / 10);
            var mix = new float[count * 2];
            foreach (var track in _tracks) track.MixInto(mix, from, count);
            var pcm = new byte[count * 4];
            AudioTrack.ToPcm16(mix, count, pcm);

            using var buffer = MediaFactory.MFCreateMemoryBuffer(pcm.Length);
            buffer.Lock(out var data, out _, out _);
            Marshal.Copy(pcm, 0, data, pcm.Length);
            buffer.Unlock();
            buffer.CurrentLength = pcm.Length;
            Write(writer, stream, buffer, from * TicksPerSecond / AudioTrack.Rate, count * TicksPerSecond / AudioTrack.Rate);
            from += count;
        }
        return from;
    }

    private static void Write(IMFSinkWriter writer, int stream, IMFMediaBuffer buffer, long time, long duration)
    {
        using var sample = MediaFactory.MFCreateSample();
        sample.AddBuffer(buffer);
        sample.SampleTime = time;
        sample.SampleDuration = duration;
        writer.WriteSample(stream, sample);
    }

    private IMFSinkWriter OpenWriter(int width, int height, out int video, out int audio)
    {
        using var settings = MediaFactory.MFCreateAttributes(2);
        settings.Set(SinkWriterAttributeKeys.ReadwriteEnableHardwareTransforms, 1u);
        settings.Set(SinkWriterAttributeKeys.DisableThrottling, 1u);
        var writer = MediaFactory.MFCreateSinkWriterFromURL(_options.Path, null!, settings);
        var bitrate = (uint)Math.Clamp((long)width * height * _options.Fps / 10, 1_500_000, 12_000_000);

        IMFMediaType Video(Guid format)
        {
            var type = MediaFactory.MFCreateMediaType();
            type.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
            type.Set(MediaTypeAttributeKeys.Subtype, format);
            type.Set(MediaTypeAttributeKeys.InterlaceMode, 2u); // progressive
            MediaFactory.MFSetAttributeSize(type, MediaTypeAttributeKeys.FrameSize, (uint)width, (uint)height);
            MediaFactory.MFSetAttributeRatio(type, MediaTypeAttributeKeys.FrameRate, (uint)_options.Fps, 1);
            MediaFactory.MFSetAttributeRatio(type, MediaTypeAttributeKeys.PixelAspectRatio, 1, 1);
            return type;
        }

        using (var output = Video(VideoFormatGuids.H264))
        using (var input = Video(VideoFormatGuids.Rgb32))
        {
            output.Set(MediaTypeAttributeKeys.AvgBitrate, bitrate);
            input.Set(MediaTypeAttributeKeys.DefaultStride, (uint)(width * 4)); // positive: top row first
            video = writer.AddStream(output);
            writer.SetInputMediaType(video, input, null!);
        }

        audio = -1;
        if (!_options.Audio.Any()) return writer;

        IMFMediaType Sound(Guid format)
        {
            var type = MediaFactory.MFCreateMediaType();
            type.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Audio);
            type.Set(MediaTypeAttributeKeys.Subtype, format);
            type.Set(MediaTypeAttributeKeys.AudioSamplesPerSecond, (uint)AudioTrack.Rate);
            type.Set(MediaTypeAttributeKeys.AudioNumChannels, 2u);
            type.Set(MediaTypeAttributeKeys.AudioBitsPerSample, 16u);
            return type;
        }

        using (var output = Sound(AudioFormatGuids.Aac))
        using (var input = Sound(AudioFormatGuids.Pcm))
        {
            output.Set(MediaTypeAttributeKeys.AudioAvgBytesPerSecond, 20000u);
            input.Set(MediaTypeAttributeKeys.AudioBlockAlignment, 4u);
            input.Set(MediaTypeAttributeKeys.AudioAvgBytesPerSecond, (uint)AudioTrack.Rate * 4);
            audio = writer.AddStream(output);
            writer.SetInputMediaType(audio, input, null!);
        }
        return writer;
    }
}
