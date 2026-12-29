using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Vortice.MediaFoundation;

namespace SnapReel.App.Recording;

/// <summary>Delivers interleaved float samples: data, channel count, sample rate.</summary>
internal interface IAudioSource : IDisposable
{
    void Start(Action<float[], int, int> deliver);
}

/// <summary>The default microphone, or everything being played through the default speakers.</summary>
internal sealed class DeviceAudio : IAudioSource
{
    private readonly WasapiCapture _capture;

    /// <summary>Throws when there is no such device.</summary>
    public DeviceAudio(bool systemSound) => _capture = systemSound ? new WasapiLoopbackCapture() : new WasapiCapture();

    public void Start(Action<float[], int, int> deliver)
    {
        var format = _capture.WaveFormat;
        _capture.DataAvailable += (_, e) =>
        {
            var bytes = format.BitsPerSample / 8;
            var samples = new float[e.BytesRecorded / bytes];
            for (var i = 0; i < samples.Length; i++)
                samples[i] = bytes switch
                {
                    2 => BitConverter.ToInt16(e.Buffer, i * 2) / 32768f,
                    3 => (e.Buffer[i * 3] << 8 | e.Buffer[i * 3 + 1] << 16 | e.Buffer[i * 3 + 2] << 24) / 2147483648f,
                    // Shared-mode devices mix in 32-bit float.
                    _ => BitConverter.ToSingle(e.Buffer, i * 4),
                };
            deliver(samples, format.Channels, format.SampleRate);
        };
        _capture.StartRecording();
    }

    public void Dispose() => _capture.Dispose();
}

/// <summary>Draws a picture-in-picture onto each frame.</summary>
internal interface IOverlaySource : IDisposable
{
    void Draw(Graphics g, int width, int height);
}

internal sealed class Webcam : IOverlaySource
{
    private readonly IMFSourceReader _reader;
    private readonly IMFMediaSource _source;
    private readonly Thread _thread;
    private readonly object _lock = new();
    private readonly int _width, _height, _stride;
    private Bitmap? _latest;
    private volatile bool _stop;

    /// <summary>Opens the first camera; throws when there is none.</summary>
    public Webcam()
    {
        MediaFactory.MFStartup(false).CheckError();
        using var filter = MediaFactory.MFCreateAttributes(1);
        filter.Set(CaptureDeviceAttributeKeys.SourceType, CaptureDeviceAttributeKeys.SourceTypeVidcap);
        using var devices = MediaFactory.MFEnumDeviceSources(filter);
        IMFActivate? first = null;
        foreach (var device in devices) { first = device; break; }
        if (first is null) throw new InvalidOperationException("No webcam was found.");
        _source = first.ActivateObject<IMFMediaSource>();

        using var options = MediaFactory.MFCreateAttributes(1);
        options.Set(SourceReaderAttributeKeys.EnableVideoProcessing, 1u);
        _reader = MediaFactory.MFCreateSourceReaderFromMediaSource(_source, options);
        using var wanted = MediaFactory.MFCreateMediaType();
        wanted.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
        wanted.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.Rgb32);
        _reader.SetCurrentMediaType(SourceReaderIndex.FirstVideoStream, wanted);

        using var actual = _reader.GetCurrentMediaType(SourceReaderIndex.FirstVideoStream);
        var size = actual.GetUInt64(MediaTypeAttributeKeys.FrameSize);
        _width = (int)(size >> 32);
        _height = (int)size;
        _stride = actual.GetUInt32(MediaTypeAttributeKeys.DefaultStride, out var stride).Success ? unchecked((int)stride) : -_width * 4;

        _thread = new Thread(Read) { IsBackground = true, Name = "webcam" };
        _thread.Start();
    }

    private void Read()
    {
        try
        {
            while (!_stop)
            {
                using var sample = _reader.ReadSample(SourceReaderIndex.FirstVideoStream, SourceReaderControlFlag.None,
                    out _, out var flags, out _);
                if ((flags & (SourceReaderFlag.Error | SourceReaderFlag.EndOfStream)) != 0) break;
                if (sample is null) continue;
                using var buffer = sample.ConvertToContiguousBuffer();
                buffer.Lock(out var data, out _, out var length);
                try
                {
                    var row = Math.Abs(_stride);
                    if (length < row * _height) continue;
                    var frame = new Bitmap(_width, _height, PixelFormat.Format32bppRgb);
                    var bits = frame.LockBits(new Rectangle(0, 0, _width, _height), ImageLockMode.WriteOnly, frame.PixelFormat);
                    var line = new byte[_width * 4];
                    for (var y = 0; y < _height; y++)
                    {
                        Marshal.Copy(data + (_stride < 0 ? _height - 1 - y : y) * row, line, 0, line.Length);
                        Marshal.Copy(line, 0, bits.Scan0 + y * bits.Stride, line.Length);
                    }
                    frame.UnlockBits(bits);
                    lock (_lock)
                    {
                        _latest?.Dispose();
                        _latest = frame;
                    }
                }
                finally
                {
                    buffer.Unlock();
                }
            }
        }
        catch (SharpGen.Runtime.SharpGenException e)
        {
            Trace.WriteLine("Webcam stopped: " + e.Message); // unplugged: keep the last picture
        }
    }

    public void Draw(Graphics g, int width, int height)
    {
        lock (_lock)
        {
            if (_latest is null) return;
            var w = width / 5;
            var h = w * _latest.Height / _latest.Width;
            var margin = Math.Max(8, width / 80);
            g.DrawImage(_latest, width - w - margin, height - h - margin, w, h);
        }
    }

    public void Dispose()
    {
        _stop = true;
        _source.Stop();
        _thread.Join(2000);
        _reader.Dispose();
        _source.Shutdown();
        _source.Dispose();
        _latest?.Dispose();
        MediaFactory.MFShutdown();
    }
}
