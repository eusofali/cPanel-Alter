using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using SnapReel.Core;
using Vortice.MediaFoundation;
using Brushes = System.Windows.Media.Brushes;

namespace SnapReel.App.Recording;

/// <summary>
/// Part of the self-test: records a known window with generated sound, then reads the MP4 back.
/// The build server has no microphone, speakers or camera, so those are stood in for.
/// </summary>
internal static class RecorderTest
{
    private sealed class Tone : IAudioSource
    {
        private volatile bool _stop;
        private Thread? _thread;

        public void Start(Action<float[], int, int> deliver)
        {
            _thread = new Thread(() =>
            {
                var watch = Stopwatch.StartNew();
                long sent = 0;
                while (!_stop)
                {
                    var due = (long)(watch.Elapsed.TotalSeconds * 44100);
                    var samples = new float[due - sent];
                    for (var i = 0; i < samples.Length; i++) samples[i] = 0.5f * MathF.Sin((sent + i) * 2 * MathF.PI * 440 / 44100);
                    sent = due;
                    deliver(samples, 1, 44100);
                    Thread.Sleep(10);
                }
            });
            _thread.Start();
        }

        public void Dispose()
        {
            _stop = true;
            _thread?.Join();
        }
    }

    private sealed class GreenCamera : IOverlaySource
    {
        public void Draw(Graphics g, int width, int height) => g.FillRectangle(System.Drawing.Brushes.Lime, width - 90, height - 70, 80, 60);
        public void Dispose() { }
    }

    private sealed record Movie(int Width, int Height, int Frames, double VideoSeconds, double AudioSeconds, double Loudness,
        uint Top, uint Bottom, uint Corner);

    public static void Run(string folder, Action<string, Func<string>> check, Action<int> pump)
    {
        var panel = new System.Windows.Controls.Grid();
        panel.RowDefinitions.Add(new System.Windows.Controls.RowDefinition());
        panel.RowDefinitions.Add(new System.Windows.Controls.RowDefinition());
        var lower = new System.Windows.Controls.Border { Background = Brushes.Blue };
        System.Windows.Controls.Grid.SetRow(lower, 1);
        panel.Children.Add(new System.Windows.Controls.Border { Background = Brushes.Red });
        panel.Children.Add(lower);
        var window = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Topmost = true,
            Left = 100, Top = 100, Width = 481, Height = 361, Content = panel,
        };
        window.Show();
        pump(800);
        var p = window.PointToScreen(new System.Windows.Point(0, 0));
        var area = new PixelRect((int)p.X, (int)p.Y, 481, 361);

        Movie Record(string name, int seconds, int pause)
        {
            var path = Path.Combine(folder, name);
            using var clicks = new ClickWatcher();
            var recorder = new Recorder(new RecorderOptions(area, path, 30, true, new IAudioSource[] { new Tone() }, new GreenCamera(), clicks));
            pump(seconds * 500);
            if (pause > 0)
            {
                recorder.Pause();
                pump(pause * 1000);
                recorder.Resume();
            }
            pump(seconds * 500);
            recorder.Stop();
            return Read(path);
        }

        static void Require(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
        static bool IsColour(uint c, int r, int g, int b) => Math.Abs((int)(c >> 16 & 255) - r) < 60
            && Math.Abs((int)(c >> 8 & 255) - g) < 60 && Math.Abs((int)(c & 255) - b) < 60;
        string Verify(Movie m, double seconds)
        {
            var summary = $"{m.Width}x{m.Height}, {m.Frames} frames, video {m.VideoSeconds:F2}s, audio {m.AudioSeconds:F2}s, level {m.Loudness:F2}";
            Require(m.Width == 480 && m.Height == 360, "size: " + summary);
            Require(Math.Abs(m.VideoSeconds - seconds) < 0.5, "length: " + summary);
            Require(Math.Abs(m.VideoSeconds - m.AudioSeconds) < 0.25, "sound and picture differ: " + summary);
            Require(m.Loudness > 0.2, "sound is missing: " + summary);
            Require(m.Frames > seconds * 15, "too few frames: " + summary);
            Require(IsColour(m.Top, 255, 0, 0) && IsColour(m.Bottom, 0, 0, 255), $"picture {m.Top:X6}/{m.Bottom:X6}: " + summary);
            Require(IsColour(m.Corner, 0, 255, 0), $"webcam overlay {m.Corner:X6}");
            return summary;
        }

        check("record MP4 with sound and overlay", () => Verify(Record("record.mp4", 6, 0), 6));
        check("record with a pause", () => Verify(Record("paused.mp4", 4, 3), 4));
        check("recording bar stays out of the picture", () =>
        {
            var bar = new RecordingBar(() => { }, () => { });
            bar.Show();
            pump(500);
            bar.Left = window.Left + 20;
            bar.Top = window.Top + 20;
            pump(500);
            var m = Record("bar.mp4", 2, 0);
            bar.Finish();
            Require(IsColour(m.Top, 255, 0, 0), $"the bar was recorded ({m.Top:X6})");
            return "excluded";
        });
        check("click highlighting", () =>
        {
            using var clicks = new ClickWatcher();
            NativeMethods.SetCursorPos(area.X + 50, area.Y + 50);
            NativeMethods.mouse_event(2, 0, 0, 0, IntPtr.Zero);
            NativeMethods.mouse_event(4, 0, 0, 0, IntPtr.Zero);
            pump(300);
            Require(clicks.Count == 1, $"saw {clicks.Count} clicks");
            return "click seen";
        });
        check("missing devices are reported, not fatal", () =>
        {
            var found = new List<string>();
            foreach (var (name, open) in new (string, Func<IDisposable>)[]
                     { ("microphone", () => new DeviceAudio(false)), ("speakers", () => new DeviceAudio(true)), ("webcam", () => new Webcam()) })
            {
                try { open().Dispose(); found.Add(name + " present"); }
                catch (Exception e) when (e is COMException or InvalidOperationException or UnauthorizedAccessException
                                              or SharpGen.Runtime.SharpGenException)
                {
                    found.Add($"{name} unavailable ({e.GetType().Name})");
                }
            }
            return string.Join(", ", found);
        });

        if (int.TryParse(Environment.GetEnvironmentVariable("SNAPREEL_SOAK_SECONDS"), out var soak) && soak > 0)
            check($"long recording of {soak} s", () => Verify(Record("soak.mp4", soak, 0), soak));
        window.Close();
    }

    private static Movie Read(string path)
    {
        MediaFactory.MFStartup(false).CheckError();
        try
        {
            using var options = MediaFactory.MFCreateAttributes(1);
            options.Set(SourceReaderAttributeKeys.EnableVideoProcessing, 1u);
            using var reader = MediaFactory.MFCreateSourceReaderFromURL(path, options);

            void Ask(SourceReaderIndex stream, Guid major, Guid format)
            {
                using var type = MediaFactory.MFCreateMediaType();
                type.Set(MediaTypeAttributeKeys.MajorType, major);
                type.Set(MediaTypeAttributeKeys.Subtype, format);
                reader.SetCurrentMediaType(stream, type);
            }
            Ask(SourceReaderIndex.FirstVideoStream, MediaTypeGuids.Video, VideoFormatGuids.Rgb32);
            Ask(SourceReaderIndex.FirstAudioStream, MediaTypeGuids.Audio, AudioFormatGuids.Pcm);

            int width, height, stride;
            using (var type = reader.GetCurrentMediaType(SourceReaderIndex.FirstVideoStream))
            {
                var size = type.GetUInt64(MediaTypeAttributeKeys.FrameSize);
                width = (int)(size >> 32);
                height = (int)size;
                stride = type.GetUInt32(MediaTypeAttributeKeys.DefaultStride, out var s).Success ? unchecked((int)s) : width * 4;
            }

            int frames = 0;
            double videoEnd = 0, audioEnd = 0, sum = 0;
            long samples = 0;
            uint top = 0, bottom = 0, corner = 0;

            foreach (var stream in new[] { SourceReaderIndex.FirstVideoStream, SourceReaderIndex.FirstAudioStream })
            {
                while (true)
                {
                    using var sample = reader.ReadSample(stream, SourceReaderControlFlag.None, out _, out var flags, out var time);
                    if ((flags & SourceReaderFlag.EndOfStream) != 0) break;
                    if (sample is null) continue;
                    var end = (time + sample.SampleDuration) / 1e7;
                    using var buffer = sample.ConvertToContiguousBuffer();
                    buffer.Lock(out var data, out _, out var length);
                    if (stream == SourceReaderIndex.FirstVideoStream)
                    {
                        videoEnd = end;
                        if (++frames == 15) // half a second in
                        {
                            // Decoders pad the height to a multiple of 16, so work out the row from the top.
                            var row = Math.Abs(stride);
                            var rows = length / row;
                            uint At(int x, int y) => (uint)Marshal.ReadInt32(data + (stride < 0 ? rows - 1 - y : y) * row + x * 4) & 0xFFFFFF;
                            top = At(width / 2, height / 4);
                            bottom = At(width / 2, height * 3 / 4);
                            corner = At(width - 50, height - 40);
                        }
                    }
                    else
                    {
                        audioEnd = end;
                        for (var i = 0; i + 1 < length; i += 2, samples++)
                        {
                            var v = Marshal.ReadInt16(data, i) / 32768.0;
                            sum += v * v;
                        }
                    }
                    buffer.Unlock();
                }
            }
            // Root mean square of a half-amplitude tone is about 0.35.
            return new Movie(width, height, frames, videoEnd, audioEnd, Math.Sqrt(sum / Math.Max(1, samples)), top, bottom, corner);
        }
        finally
        {
            MediaFactory.MFShutdown();
        }
    }
}
