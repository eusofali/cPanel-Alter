namespace SnapReel.Core;

[Flags]
public enum HotkeyModifiers { None = 0, Alt = 1, Ctrl = 2, Shift = 4, Win = 8 } // values match Win32 MOD_*

public readonly record struct Hotkey(HotkeyModifiers Modifiers, int VirtualKey)
{
    /// <summary>Parses text such as "Ctrl+Shift+F1" or "PrintScreen".</summary>
    public static bool TryParse(string? text, out Hotkey hotkey)
    {
        hotkey = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var modifiers = HotkeyModifiers.None;
        int? key = null;
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries))
        {
            var name = part.ToUpperInvariant();
            if (name is "CTRL" or "CONTROL") modifiers |= HotkeyModifiers.Ctrl;
            else if (name == "ALT") modifiers |= HotkeyModifiers.Alt;
            else if (name == "SHIFT") modifiers |= HotkeyModifiers.Shift;
            else if (name == "WIN") modifiers |= HotkeyModifiers.Win;
            else if (key is null && KeyCode(name) is { } code) key = code;
            else return false;
        }
        if (key is null) return false;
        // A bare letter or digit would swallow normal typing in every application.
        if (modifiers == HotkeyModifiers.None && key is >= '0' and <= 'Z') return false;
        hotkey = new Hotkey(modifiers, key.Value);
        return true;
    }

    private static int? KeyCode(string name)
    {
        if (name is "PRINTSCREEN" or "PRTSC") return 0x2C;
        if (name.Length == 1 && (char.IsAsciiLetterUpper(name[0]) || char.IsAsciiDigit(name[0]))) return name[0];
        if (name.Length is 2 or 3 && name[0] == 'F' && int.TryParse(name[1..], out var n) && n is >= 1 and <= 24)
            return 0x70 + n - 1;
        return null;
    }
}
