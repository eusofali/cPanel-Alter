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
