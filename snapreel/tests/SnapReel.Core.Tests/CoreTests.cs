using SnapReel.Core;
using Xunit;

public class CoreTests
{
    [Fact]
    public void DragInAnyDirectionGivesTheSameRectangle()
    {
        var a = new PixelPoint(-50, 10);
        var b = new PixelPoint(20, 40);
        Assert.Equal(new PixelRect(-50, 10, 71, 31), PixelRect.FromDrag(a, b));
        Assert.Equal(PixelRect.FromDrag(a, b), PixelRect.FromDrag(b, a));
    }

    [Fact]
    public void IntersectOfSeparateRectanglesIsEmpty() =>
        Assert.True(new PixelRect(0, 0, 10, 10).Intersect(new PixelRect(10, 0, 5, 5)).IsEmpty);

    [Fact]
    public void BoundingBoxCoversEveryPoint() =>
        Assert.Equal(new PixelRect(1, 2, 9, 7),
            PixelRect.BoundingBox([new(5, 2), new(1, 8), new(9, 4)]));

    [Theory]
    [InlineData(-1920, 0, -1920, 0)]
    [InlineData(5000, 5000, 1120, 780)]
    public void FixedRegionStaysInsideTheDesktop(int cx, int cy, int x, int y)
    {
        var desktop = new PixelRect(-1920, 0, 3840, 1080);
        Assert.Equal(new PixelRect(x, y, 800, 300), PixelRect.FixedAt(new(cx, cy), 800, 300, desktop));
    }

    [Fact]
    public void FixedRegionLargerThanTheDesktopIsShrunk() =>
        Assert.Equal(new PixelRect(0, 0, 100, 50), PixelRect.FixedAt(new(3, 3), 800, 600, new(0, 0, 100, 50)));

    [Fact]
    public void FrontWindowWins()
    {
        WindowInfo[] windows = [new(1, new(0, 0, 10, 10), "front"), new(2, new(0, 0, 100, 100), "back")];
        Assert.Equal("front", WindowPicker.TopmostAt(windows, new(5, 5))!.Title);
        Assert.Equal("back", WindowPicker.TopmostAt(windows, new(50, 50))!.Title);
        Assert.Null(WindowPicker.TopmostAt(windows, new(500, 500)));
    }

    [Fact]
    public void FileNamesDoNotCollide()
    {
        var time = new DateTime(2026, 1, 2, 3, 4, 5);
        var taken = new HashSet<string> { Path.Combine("d", "SnapReel_2026-01-02_03-04-05.png") };
        Assert.Equal(Path.Combine("d", "SnapReel_2026-01-02_03-04-05_2.png"),
            FileNaming.NextPath("d", ImageFormatKind.Png, time, taken.Contains));
    }

    [Theory]
    [InlineData("Ctrl+Shift+F1", HotkeyModifiers.Ctrl | HotkeyModifiers.Shift, 0x70)]
    [InlineData("alt + a", HotkeyModifiers.Alt, 'A')]
    [InlineData("PrintScreen", HotkeyModifiers.None, 0x2C)]
    public void ParsesHotkeys(string text, HotkeyModifiers modifiers, int key)
    {
        Assert.True(Hotkey.TryParse(text, out var h));
        Assert.Equal(new Hotkey(modifiers, key), h);
    }

    [Theory]
    [InlineData("")]
    [InlineData("A")]
    [InlineData("Ctrl")]
    [InlineData("Ctrl+A+B")]
    [InlineData("Ctrl+F25")]
    public void RejectsBadHotkeys(string text) => Assert.False(Hotkey.TryParse(text, out _));

    [Fact]
    public void SettingsSurviveSavingAndDamage()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString(), "settings.json");
        new Settings { Format = ImageFormatKind.Gif, FixedWidth = 320 }.Save(path);
        var loaded = Settings.Load(path);
        Assert.Equal(ImageFormatKind.Gif, loaded.Format);
        Assert.Equal(320, loaded.FixedWidth);

        File.WriteAllText(path, "{ not json");
        Assert.Equal(800, Settings.Load(path).FixedWidth);
        File.WriteAllText(path, """{"Hotkeys":null,"FixedHeight":-4}""");
        Assert.Equal(6, Settings.Load(path).Hotkeys.Count);
        Assert.Equal(600, Settings.Load(path).FixedHeight);
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }
}
