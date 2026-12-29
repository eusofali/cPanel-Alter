using System;
using System.Collections.Generic;
using System.Windows.Interop;
using SnapReel.Core;
using static SnapReel.App.NativeMethods;

namespace SnapReel.App;

/// <summary>System-wide hotkeys, delivered to a hidden message window.</summary>
internal sealed class HotkeyService : IDisposable
{
    private readonly HwndSource _source;
    private readonly Dictionary<int, Action> _registered = new();

    public HotkeyService()
    {
        _source = new HwndSource(new HwndSourceParameters("SnapReel hotkeys") { ParentWindow = new IntPtr(-3) });
        _source.AddHook((IntPtr _, int msg, IntPtr id, IntPtr _, ref bool handled) =>
        {
            if (msg == WM_HOTKEY && _registered.TryGetValue(id.ToInt32(), out var action))
            {
                handled = true;
                action();
            }
            return IntPtr.Zero;
        });
    }

    /// <summary>Registers the keys and returns those that could not be used.</summary>
    public List<string> Register(IEnumerable<(string Name, string Keys, Action Action)> hotkeys)
    {
        Unregister();
        var failed = new List<string>();
        var id = 0;
        foreach (var (name, text, action) in hotkeys)
        {
            id++;
            if (string.IsNullOrWhiteSpace(text)) continue;
            if (Hotkey.TryParse(text, out var key)
                && RegisterHotKey(_source.Handle, id, (uint)key.Modifiers | MOD_NOREPEAT, (uint)key.VirtualKey))
                _registered[id] = action;
            else
                failed.Add($"{name}: {text}");
        }
        return failed;
    }

    private void Unregister()
    {
        foreach (var id in _registered.Keys) UnregisterHotKey(_source.Handle, id);
        _registered.Clear();
    }

    public void Dispose()
    {
        Unregister();
        _source.Dispose();
    }
}
