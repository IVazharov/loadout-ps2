using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Loadout.Artwork;

namespace Loadout.App;

/// <summary>
/// Reads a person's picture file, whatever it is, with Windows' own decoder and nothing else. The file is only read, and closed again at once: it may
/// be moved or deleted afterwards. Runs off the window's thread, as a photo of 50 megapixels takes a moment.
/// </summary>
internal static class PictureFile
{
    // Enough for the largest artwork, 640 x 480, cut from any side: a photo is read at this size from the start.
    private const double Width = 1280;
    private const double Height = 960;

    // A panorama 20,000 pixels wide keeps its height, but no more than these many pixels, 64 MB, are ever held.
    private const double MostHeld = 16_000_000;

    // Past this no camera goes, and a small file may say so to fill the memory.
    private const double MostPixels = 400_000_000;

    public static (PicturePixels? Picture, PictureProblem Problem) Read(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var opened = false;
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

            // One that is only online opens, and stops at its first byte while the PC isn't online.
            file.ReadByte();
            (file.Position, opened) = (0, true);
            var decoder = BitmapDecoder.Create(file, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);

            // A moving picture's first one.
            var frame = decoder.Frames[0];
            double width = frame.PixelWidth, height = frame.PixelHeight;
            if (width * height > MostPixels)
            {
                return (null, PictureProblem.TooLarge);
            }

            var scale = Math.Min(1, Math.Max(Width / width, Height / height));
            scale = Math.Min(scale, Math.Sqrt(MostHeld / (width * height)));

            // The colours first, with what is see-through in them, as a palette's numbers can't be made smaller; Windows takes both row by row.
            BitmapSource pixels = new FormatConvertedBitmap(frame, PixelFormats.Pbgra32, null, 0);
            if (scale < 1)
            {
                pixels = new TransformedBitmap(pixels, new ScaleTransform(Math.Max(scale, 1 / width), Math.Max(scale, 1 / height)));
            }

            var read = new byte[pixels.PixelWidth * pixels.PixelHeight * 4];
            pixels.CopyPixels(read, pixels.PixelWidth * 4, 0);
            return (new PicturePixels(pixels.PixelWidth, pixels.PixelHeight, read, frame.PixelWidth, frame.PixelHeight).Turned(OrientationOf(frame)), PictureProblem.None);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or DriveNotFoundException)
        {
            return (null, PictureProblem.Gone);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FormatException or ArgumentException
            or ArithmeticException or InvalidOperationException or ExternalException or OutOfMemoryException)
        {
            // Whatever a decoder says of a file that is no picture, or half of one. One it never came to may be a good one, which another program has open,
            // and a stick pulled out in the middle is neither.
            return (null, !opened && File.Exists(path) ? PictureProblem.CantOpen
                : File.Exists(path) || Directory.Exists(path) ? PictureProblem.NotAPicture
                : PictureProblem.Gone);
        }
    }

    // What the camera wrote beside the picture of how it was held; 1, as it is, where nothing can be read of it.
    private static int OrientationOf(BitmapFrame frame)
    {
        try
        {
            return frame.Metadata is BitmapMetadata about && about.GetQuery("System.Photo.Orientation") is ushort orientation ? orientation : 1;
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException or InvalidOperationException or IOException or ExternalException)
        {
            return 1;
        }
    }
}
