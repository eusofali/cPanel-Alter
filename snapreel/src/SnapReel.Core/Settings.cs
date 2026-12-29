using System.Text.Json;
using System.Text.Json.Serialization;

namespace SnapReel.Core;

public enum CaptureMode { Window, Object, Rectangle, Freehand, FixedSize, FullScreen }

public enum Destination { Preview, Clipboard, SaveFile }

public sealed class Settings
{
    public Destination Destination { get; set; } = Destination.Preview;
    public ImageFormatKind Format { get; set; } = ImageFormatKind.Png;
    public string SaveFolder { get; set; } = "";
    public int FixedWidth { get; set; } = 800;
    public int FixedHeight { get; set; } = 600;
    public int RecordFps { get; set; } = 30;
    public bool RecordMicrophone { get; set; } = true;
    public bool RecordSystemSound { get; set; } = true;
    public bool RecordWebcam { get; set; }
    public bool RecordPointer { get; set; } = true;
    public bool RecordClicks { get; set; } = true;
    public string RecordHotkey { get; set; } = "Ctrl+Shift+F9";
    public string PauseHotkey { get; set; } = "Ctrl+Shift+F10";
    public string ScrollHotkey { get; set; } = "Ctrl+Shift+F7";
    public string TextHotkey { get; set; } = "Ctrl+Shift+F8";
    public int AutoCaptureSeconds { get; set; } = 10;
    public string Watermark { get; set; } = "";
    public Dictionary<CaptureMode, string> Hotkeys { get; set; } = DefaultHotkeys();

    public static Dictionary<CaptureMode, string> DefaultHotkeys() => new()
    {
        [CaptureMode.Window] = "Ctrl+Shift+F1",
        [CaptureMode.Object] = "Ctrl+Shift+F2",
        [CaptureMode.Rectangle] = "Ctrl+Shift+F3",
        [CaptureMode.Freehand] = "Ctrl+Shift+F4",
        [CaptureMode.FixedSize] = "Ctrl+Shift+F5",
        [CaptureMode.FullScreen] = "Ctrl+Shift+F6",
    };

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Loads settings; a missing or damaged file gives the defaults.</summary>
    public static Settings Load(string path)
    {
        Settings? s = null;
        try { s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Json); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        s ??= new Settings();
        s.Hotkeys ??= DefaultHotkeys();
        s.SaveFolder ??= "";
        foreach (var (mode, key) in DefaultHotkeys()) s.Hotkeys.TryAdd(mode, key);
        s.RecordFps = Math.Clamp(s.RecordFps, 5, 60);
        s.RecordHotkey ??= "";
        s.PauseHotkey ??= "";
        s.ScrollHotkey ??= "";
        s.TextHotkey ??= "";
        s.Watermark ??= "";
        s.AutoCaptureSeconds = Math.Clamp(s.AutoCaptureSeconds, 1, 86400);
        if (s.FixedWidth < 1) s.FixedWidth = 800;
        if (s.FixedHeight < 1) s.FixedHeight = 600;
        return s;
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, Json));
    }
}
