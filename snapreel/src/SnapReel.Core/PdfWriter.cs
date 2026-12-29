using System.Globalization;
using System.Text;

namespace SnapReel.Core;

public sealed record PdfImage(byte[] Jpeg, int Width, int Height);

/// <summary>Writes a PDF with one picture per page.</summary>
public static class PdfWriter
{
    public static void Write(Stream output, IReadOnlyList<PdfImage> pages)
    {
        var offsets = new List<long>();
        long position = 0;
        void Raw(byte[] bytes) { output.Write(bytes); position += bytes.Length; }
        void Text(string text) => Raw(Encoding.ASCII.GetBytes(text));
        void Object(string body)
        {
            offsets.Add(position);
            Text($"{offsets.Count} 0 obj\n{body}\nendobj\n");
        }
        void StreamObject(string dictionary, byte[] data)
        {
            offsets.Add(position);
            Text($"{offsets.Count} 0 obj\n<< {dictionary} /Length {data.Length} >>\nstream\n");
            Raw(data);
            Text("\nendstream\nendobj\n");
        }
        static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        Text("%PDF-1.4\n");
        Object("<< /Type /Catalog /Pages 2 0 R >>");
        var kids = string.Join(" ", Enumerable.Range(0, pages.Count).Select(i => $"{3 + i * 3} 0 R"));
        Object($"<< /Type /Pages /Count {pages.Count} /Kids [{kids}] >>");

        for (var i = 0; i < pages.Count; i++)
        {
            var image = pages[i];
            // 96 pixels per inch, shrunk if needed to the largest page a PDF reader accepts.
            var scale = Math.Min(0.75, 14400.0 / Math.Max(image.Width, image.Height));
            var (w, h) = (N(image.Width * scale), N(image.Height * scale));
            var first = 3 + i * 3;
            Object($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {w} {h}] /Contents {first + 1} 0 R " +
                   $"/Resources << /XObject << /Im {first + 2} 0 R >> >> >>");
            StreamObject("", Encoding.ASCII.GetBytes($"q {w} 0 0 {h} 0 0 cm /Im Do Q"));
            StreamObject($"/Type /XObject /Subtype /Image /Width {image.Width} /Height {image.Height} " +
                         "/ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode", image.Jpeg);
        }

        var xref = position;
        Text($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) Text($"{offset:D10} 00000 n \n");
        Text($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
    }
}
