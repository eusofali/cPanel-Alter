using System.Globalization;

namespace SnapReel.Core;

public static class FileNaming
{
    /// <summary>A timestamped path that does not collide with an existing file.</summary>
    public static string NextPath(string folder, ImageFormatKind format, DateTime time, Func<string, bool> exists) =>
        NextPath(folder, format.Extension(), time, exists);

    public static string NextPath(string folder, string extension, DateTime time, Func<string, bool> exists)
    {
        var stem = "SnapReel_" + time.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
        var ext = "." + extension;
        var path = Path.Combine(folder, stem + ext);
        for (var n = 2; exists(path); n++)
            path = Path.Combine(folder, $"{stem}_{n}{ext}");
        return path;
    }
}

public enum ImageFormatKind { Png, Jpeg, Bmp, Gif, Tiff, Pdf }

public static class ImageFormatKindExtensions
{
    public static string Extension(this ImageFormatKind f) => f switch
    {
        ImageFormatKind.Jpeg => "jpg",
        ImageFormatKind.Bmp => "bmp",
        ImageFormatKind.Gif => "gif",
        ImageFormatKind.Tiff => "tif",
        ImageFormatKind.Pdf => "pdf",
        _ => "png",
    };

    public static ImageFormatKind FromPath(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => ImageFormatKind.Jpeg,
        ".bmp" => ImageFormatKind.Bmp,
        ".gif" => ImageFormatKind.Gif,
        ".tif" or ".tiff" => ImageFormatKind.Tiff,
        ".pdf" => ImageFormatKind.Pdf,
        _ => ImageFormatKind.Png,
    };
}
