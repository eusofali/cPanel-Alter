using System.Text;
using SnapReel.Core;
using Xunit;

public class ToolTests
{
    private const int Width = 200, View = 100, Header = 10, Footer = 8, Page = 700;

    /// <summary>A colour that differs clearly from row to row.</summary>
    private static int Colour(int row, int x) => unchecked((row + 7) * (int)2654435761 + (x / 16) * 40503);

    /// <summary>A window on a tall page with a fixed header and footer and a moving scroll bar.</summary>
    private static byte[] Frame(int scroll, bool blankBands = false)
    {
        var frame = new byte[Width * View * 4];
        for (var y = 0; y < View; y++)
        for (var x = 0; x < Width; x++)
        {
            var row = y < Header ? 100_000 + y : y >= View - Footer ? 200_000 + y : scroll + y - Header;
            if (blankBands && row < 100_000 && row % 40 < 20) row = -1;
            var value = x >= Width - 10 ? scroll * 7 + y : Colour(row, x);
            BitConverter.TryWriteBytes(frame.AsSpan((y * Width + x) * 4), value);
        }
        return frame;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StitchesAPageAndKeepsHeaderAndFooterOnce(bool blankBands)
    {
        const int body = View - Header - Footer, end = Page - body;
        var stitcher = new Stitcher(Frame(0, blankBands), Width, View);
        for (var scroll = 33; scroll < end + 33; scroll += 33)
            Assert.Equal(Stitcher.Step.Added, stitcher.Add(Frame(Math.Min(scroll, end), blankBands)));
        Assert.Equal(Stitcher.Step.Unchanged, stitcher.Add(Frame(end, blankBands)));
        Assert.Equal(Header + Page + Footer, stitcher.Height);

        var pixels = stitcher.ToPixels();
        for (var y = 0; y < Page; y++)
        {
            var row = blankBands && y % 40 < 20 ? -1 : y;
            Assert.Equal(Colour(row, 0), BitConverter.ToInt32(pixels, (y + Header) * Width * 4));
        }
    }

    [Fact]
    public void TextRedrawnSlightlyDifferentlyStillMatches()
    {
        byte[] Noisy(byte[] frame)
        {
            var random = new Random(frame[40_000]);
            for (var i = 0; i < frame.Length; i += 4)
                if (random.Next(3) == 0) frame[i] = (byte)Math.Clamp(frame[i] + random.Next(-20, 21), 0, 255);
            return frame;
        }
        var stitcher = new Stitcher(Frame(0), Width, View);
        Assert.Equal(Stitcher.Step.Added, stitcher.Add(Noisy(Frame(33))));
        Assert.Equal(Stitcher.Step.Added, stitcher.Add(Noisy(Frame(66))));
        Assert.Equal(View + 66, stitcher.Height);
    }

    [Fact]
    public void UnrelatedFramesAreNotJoined()
    {
        var stitcher = new Stitcher(Frame(0), Width, View);
        Assert.Equal(Stitcher.Step.Lost, stitcher.Add(Frame(5000)));
        Assert.Equal(View, stitcher.Height);
    }

    [Fact]
    public void PdfOffsetsPointAtTheObjects()
    {
        var stream = new MemoryStream();
        PdfWriter.Write(stream, [new([1, 2, 3], 800, 600), new([4, 5], 100, 40000)]);
        var text = Encoding.Latin1.GetString(stream.ToArray());
        Assert.StartsWith("%PDF-1.4", text);
        Assert.Contains("/Count 2", text);
        Assert.Contains("/MediaBox [0 0 600 450]", text);
        Assert.Contains("/MediaBox [0 0 36 14400]", text);
        var xref = int.Parse(text[(text.LastIndexOf("startxref\n") + 10)..].Split('\n')[0]);
        var lines = text[xref..].Split('\n');
        for (var i = 1; i <= 8; i++)
            Assert.StartsWith($"{i} 0 obj", text[int.Parse(lines[2 + i].Split(' ')[0])..]);
    }

    [Fact]
    public void FadeOnlyTouchesTheEdges()
    {
        var pixels = new byte[10 * 10 * 4];
        Array.Fill(pixels, (byte)200);
        PixelOps.FadeEdges(pixels, 10, 10, 3);
        Assert.Equal(50, pixels[3]);
        Assert.Equal(200, pixels[(5 * 10 + 5) * 4 + 3]);
        Assert.Equal(200, pixels[0]);
    }
}
