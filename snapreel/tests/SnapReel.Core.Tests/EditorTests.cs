using SnapReel.Core;
using Xunit;

public class EditorTests
{
    [Fact]
    public void UndoAndRedoWalkTheStates()
    {
        var h = new History<string>("a");
        h.Push("b");
        h.Push("c");
        h.Undo();
        h.Undo();
        h.Undo();
        Assert.Equal("a", h.Current);
        Assert.False(h.CanUndo);
        h.Redo();
        Assert.Equal("b", h.Current);
        h.Push("d");
        Assert.False(h.CanRedo);
        Assert.Equal("d", h.Current);
    }

    [Fact]
    public void HistoryIsLimitedAndTracksSaving()
    {
        var h = new History<string>("0", limit: 2);
        Assert.True(h.IsDirty);
        h.MarkSaved();
        Assert.False(h.IsDirty);
        h.Push("1"); h.Push("2"); h.Push("3");
        Assert.True(h.IsDirty);
        h.Undo(); h.Undo(); h.Undo();
        Assert.Equal("1", h.Current);
    }

    [Fact]
    public void HitTestingFollowsTheShape()
    {
        var line = new Annotation(AnnotationKind.Arrow, new(0, 0), new(100, 0));
        Assert.True(line.Hit(new(50, 3), 2));
        Assert.False(line.Hit(new(50, 20), 2));
        var box = new Annotation(AnnotationKind.Rectangle, new(100, 100), new(0, 0));
        Assert.True(box.Hit(new(0, 50), 2));
        Assert.False(box.Hit(new(50, 50), 2));
        var ring = box with { Kind = AnnotationKind.Ellipse };
        Assert.True(ring.Hit(new(100, 50), 2));
        Assert.False(ring.Hit(new(50, 50), 2));
        Assert.False(ring.Hit(new(2, 2), 2));
        Assert.True((box with { Kind = AnnotationKind.Blur }).Hit(new(50, 50), 2));
    }

    [Fact]
    public void MappingScalesPositionAndSize()
    {
        var a = new Annotation(AnnotationKind.Pen, new(1, 2), new(3, 4)) { Points = [new(1, 2), new(3, 4)] };
        var scaled = a.Map(p => new(p.X * 2, p.Y * 2), 2);
        Assert.Equal(new PointD(6, 8), scaled.B);
        Assert.Equal(new PointD(2, 4), scaled.Points[0]);
        Assert.Equal(8, scaled.Thickness);
        Assert.Equal(a.Id, scaled.Id);
    }

    [Fact]
    public void StepNumbersContinueFromTheHighest()
    {
        Assert.Equal(1, Annotation.NextStep([]));
        var p = new PointD(0, 0);
        Assert.Equal(8, Annotation.NextStep([new(AnnotationKind.Step, p, p) { Number = 7 }, new(AnnotationKind.Step, p, p) { Number = 2 }]));
    }

    [Fact]
    public void PixelateAveragesWholeBlocksIncludingTheRemainder()
    {
        var pixels = new byte[5 * 2 * 4];
        for (var i = 0; i < 10; i++) pixels[i * 4] = (byte)(i % 5 * 10);
        PixelOps.Pixelate(pixels, 5, 2, 2);
        Assert.Equal(5, pixels[0]);
        Assert.Equal(30, pixels[2 * 4]);
        Assert.Equal(30, pixels[4 * 4]);
    }

    [Fact]
    public void AdjustAndSharpenKeepAlphaAndFlatAreas()
    {
        var pixels = new byte[3 * 3 * 4];
        Array.Fill(pixels, (byte)100);
        Assert.Equal(pixels, PixelOps.Sharpen(pixels, 3, 3));
        PixelOps.Adjust(pixels, 100, 0);
        Assert.Equal(new byte[] { 255, 255, 255, 100 }, pixels[..4]);
    }
}
