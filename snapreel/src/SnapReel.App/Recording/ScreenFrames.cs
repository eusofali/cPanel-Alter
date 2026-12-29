using System;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using SnapReel.Core;

namespace SnapReel.App.Recording;

/// <summary>Watches mouse clicks so they can be highlighted. Create it on the UI thread.</summary>
internal sealed class ClickWatcher : IDisposable
{
    private const int WH_MOUSE_LL = 14, WM_LBUTTONDOWN = 0x201, WM_RBUTTONDOWN = 0x204;
    private delegate IntPtr Hook(int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int id, Hook hook, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);

    private readonly Hook _callback;
    private readonly IntPtr _hook;
    private readonly ConcurrentQueue<(Point At, long Ticks)> _clicks = new();

    public ClickWatcher()
    {
        _callback = (code, message, data) =>
        {
            if (code >= 0 && (message == WM_LBUTTONDOWN || message == WM_RBUTTONDOWN))
            {
                _clicks.Enqueue((new Point(Marshal.ReadInt32(data), Marshal.ReadInt32(data, 4)), Stopwatch.GetTimestamp()));
                while (_clicks.Count > 20) _clicks.TryDequeue(out _);
            }
            return CallNextHookEx(IntPtr.Zero, code, message, data);
        };
        _hook = SetWindowsHookEx(WH_MOUSE_LL, _callback, GetModuleHandle(null), 0);
    }

    public int Count => _clicks.Count;

    /// <summary>Draws an expanding ring for each recent click.</summary>
    public void Draw(Graphics g, PixelRect area)
    {
        foreach (var (at, ticks) in _clicks)
        {
            var age = Stopwatch.GetElapsedTime(ticks).TotalSeconds / 0.5;
            if (age > 1) continue;
            var radius = (float)(10 + 24 * age);
            using var fill = new SolidBrush(Color.FromArgb((int)(120 * (1 - age)), 255, 213, 0));
            using var edge = new Pen(Color.FromArgb((int)(255 * (1 - age)), 245, 158, 11), 3);
            var ring = new RectangleF(at.X - area.X - radius, at.Y - area.Y - radius, radius * 2, radius * 2);
            g.FillEllipse(fill, ring);
            g.DrawEllipse(edge, ring);
        }
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
    }
}

/// <summary>Grabs one screen area repeatedly into a reused top-down 32-bit bitmap of the output size.</summary>
internal sealed class ScreenFrames : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPels, YPels, Used, Important;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo { public int Size, Flags; public IntPtr Cursor; public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo { public bool IsIcon; public int HotX, HotY; public IntPtr Mask, Color; }

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll")] private static extern bool GetIconInfo(IntPtr icon, out IconInfo info);
    [DllImport("user32.dll")] private static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon, int w, int h, int step, IntPtr brush, int flags);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfoHeader info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dc, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
    [DllImport("gdi32.dll")] private static extern bool StretchBlt(IntPtr dc, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, uint rop);
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(IntPtr dc, int mode);

    private const uint CopyWithLayered = 0x00CC0020 | 0x40000000;
    private readonly PixelRect _area;
    private readonly Surface _source;
    private readonly Surface? _scaled;

    public int Width { get; }
    public int Height { get; }
    public IntPtr Bits => (_scaled ?? _source).Bits;

    public ScreenFrames(PixelRect area)
    {
        (Width, Height) = VideoSize.Fit(area.Width, area.Height);
        // An odd last row or column is left out rather than stretched.
        var fits = area.Width <= 4096 && area.Height <= 2304;
        _area = fits ? area with { Width = Width, Height = Height } : area;
        _source = new Surface(_area.Width, _area.Height);
        if (!fits) _scaled = new Surface(Width, Height);
    }

    public void Grab(bool pointer, ClickWatcher? clicks, IOverlaySource? overlay)
    {
        var screen = GetDC(IntPtr.Zero);
        try
        {
            // Fails on the lock screen and UAC prompts; the previous frame is then repeated.
            if (!BitBlt(_source.Dc, 0, 0, _area.Width, _area.Height, screen, _area.X, _area.Y, CopyWithLayered)) return;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screen);
        }

        if (clicks != null)
        {
            using var g = Graphics.FromHdc(_source.Dc);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            clicks.Draw(g, _area);
        }
        if (pointer) DrawPointer();
        if (_scaled != null)
        {
            SetStretchBltMode(_scaled.Dc, 4);
            StretchBlt(_scaled.Dc, 0, 0, Width, Height, _source.Dc, 0, 0, _area.Width, _area.Height, 0x00CC0020);
        }
        if (overlay != null)
        {
            using var g = Graphics.FromHdc((_scaled ?? _source).Dc);
            overlay.Draw(g, Width, Height);
        }
    }

    private void DrawPointer()
    {
        var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
        if (!GetCursorInfo(ref info) || (info.Flags & 1) == 0 || !GetIconInfo(info.Cursor, out var icon)) return;
        DrawIconEx(_source.Dc, info.X - icon.HotX - _area.X, info.Y - icon.HotY - _area.Y, info.Cursor, 0, 0, 0, IntPtr.Zero, 3);
        if (icon.Mask != IntPtr.Zero) DeleteObject(icon.Mask);
        if (icon.Color != IntPtr.Zero) DeleteObject(icon.Color);
    }

    public void Dispose()
    {
        _source.Dispose();
        _scaled?.Dispose();
    }

    private sealed class Surface : IDisposable
    {
        private readonly IntPtr _bitmap, _old;
        public IntPtr Dc { get; }
        public IntPtr Bits { get; }

        public Surface(int width, int height)
        {
            var header = new BitmapInfoHeader
            {
                Size = Marshal.SizeOf<BitmapInfoHeader>(), Width = width, Height = -height, Planes = 1, BitCount = 32,
            };
            Dc = CreateCompatibleDC(IntPtr.Zero);
            _bitmap = CreateDIBSection(Dc, ref header, 0, out var bits, IntPtr.Zero, 0);
            if (_bitmap == IntPtr.Zero)
            {
                DeleteDC(Dc);
                throw new Win32Exception("Not enough memory to record an area this large.");
            }
            Bits = bits;
            _old = SelectObject(Dc, _bitmap);
        }

        public void Dispose()
        {
            SelectObject(Dc, _old);
            DeleteObject(_bitmap);
            DeleteDC(Dc);
        }
    }
}
