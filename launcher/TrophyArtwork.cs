using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;

namespace ReJak.Launcher;

internal static class TrophyArtwork
{
    public static BitmapSource? Load(string local, string bundled, string filename) =>
        ReadIcon(Path.Combine(local, filename)) ?? ReadIcon(Path.Combine(bundled, filename));

    // Match the in-game limits before decoding a private override. Keep no files open.
    private static BitmapSource? ReadIcon(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || (file.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0)
                return null;
            using var stream = file.OpenRead();
            if (stream.Length is < 12 or > 2 * 1024 * 1024) return null;

            // WPF can silently decode just the first rows of an interrupted download.
            // Require the standard zero-length IEND chunk and its fixed CRC.
            ReadOnlySpan<byte> end = [0, 0, 0, 0, 73, 69, 78, 68, 0xae, 0x42, 0x60, 0x82];
            Span<byte> tail = stackalloc byte[end.Length];
            stream.Seek(-end.Length, SeekOrigin.End);
            stream.ReadExactly(tail);
            if (!tail.SequenceEqual(end)) return null;
            stream.Position = 0;
            var decoder = new PngBitmapDecoder(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            var image = decoder.Frames[0];
            if (image.PixelWidth != image.PixelHeight || image.PixelWidth is < 16 or > 1024) return null;
            var copy = new CachedBitmap(image, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            copy.Freeze();
            return copy;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or FileFormatException
                                      or NotSupportedException or ArgumentException or COMException)
        {
            return null;
        }
    }
}
