namespace SnapReel.Core;

/// <summary>Operations on 32-bit BGRA pixels with no row padding. Alpha is left unchanged.</summary>
public static class PixelOps
{
    /// <summary>Brightness and contrast, each from -100 to 100.</summary>
    public static void Adjust(byte[] pixels, int brightness, int contrast)
    {
        var factor = (100.0 + Math.Clamp(contrast, -100, 100)) / 100.0;
        var table = new byte[256];
        for (var v = 0; v < 256; v++)
            table[v] = (byte)Math.Clamp(Math.Round((v - 128) * factor * factor + 128 + brightness * 2.55), 0, 255);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = table[pixels[i]];
            pixels[i + 1] = table[pixels[i + 1]];
            pixels[i + 2] = table[pixels[i + 2]];
        }
    }

    /// <summary>Makes a BGRA picture fade to transparent over <paramref name="band"/> pixels at every edge.</summary>
    public static void FadeEdges(byte[] pixels, int width, int height, int band)
    {
        band = Math.Max(1, band);
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var edge = Math.Min(Math.Min(x, width - 1 - x), Math.Min(y, height - 1 - y));
            if (edge >= band) continue;
            var i = (y * width + x) * 4 + 3;
            pixels[i] = (byte)(pixels[i] * (edge + 1) / (band + 1));
        }
    }

    public static byte[] Sharpen(byte[] source, int width, int height)
    {
        var result = (byte[])source.Clone();
        var stride = width * 4;
        for (var y = 1; y < height - 1; y++)
        for (var x = 1; x < width - 1; x++)
        for (var c = 0; c < 3; c++)
        {
            var i = y * stride + x * 4 + c;
            var v = 3 * source[i] - (source[i - 4] + source[i + 4] + source[i - stride] + source[i + stride]) / 2;
            result[i] = (byte)Math.Clamp(v, 0, 255);
        }
        return result;
    }

    /// <summary>Replaces each block with its average colour, so the detail cannot be read.</summary>
    public static void Pixelate(byte[] pixels, int width, int height, int block)
    {
        block = Math.Max(2, block);
        // The last block in each direction absorbs the remainder, so no thin unaveraged strip is left.
        int columns = Math.Max(1, width / block), rows = Math.Max(1, height / block);
        for (var row = 0; row < rows; row++)
        for (var column = 0; column < columns; column++)
        {
            int x0 = column * block, y0 = row * block;
            int x1 = column == columns - 1 ? width : x0 + block, y1 = row == rows - 1 ? height : y0 + block;
            long b = 0, g = 0, r = 0, a = 0;
            for (var y = y0; y < y1; y++)
            for (var x = x0; x < x1; x++)
            {
                var i = (y * width + x) * 4;
                b += pixels[i]; g += pixels[i + 1]; r += pixels[i + 2]; a += pixels[i + 3];
            }
            var n = (x1 - x0) * (y1 - y0);
            for (var y = y0; y < y1; y++)
            for (var x = x0; x < x1; x++)
            {
                var i = (y * width + x) * 4;
                pixels[i] = (byte)(b / n); pixels[i + 1] = (byte)(g / n); pixels[i + 2] = (byte)(r / n); pixels[i + 3] = (byte)(a / n);
            }
        }
    }
}
