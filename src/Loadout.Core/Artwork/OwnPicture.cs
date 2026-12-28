namespace Loadout.Artwork;

/// <summary>Which part of a picture shows, where its shape isn't the artwork's.</summary>
public enum PictureShow
{
    /// <summary>The left of a wide picture, the top of a high one.</summary>
    Start,
    Middle,

    /// <summary>The right of a wide picture, the bottom of a high one.</summary>
    End,

    /// <summary>The whole picture, with black beside it.</summary>
    All,
}

/// <summary>A picture's shape beside that of the artwork it is to be.</summary>
public enum PictureShape
{
    Same,
    Wider,
    Higher,
}

/// <summary>
/// Makes a game's artwork from any picture, as OPL shows it: the size the downloaded files have, and a PNG of 256 colours. OPL shows no JPG, nothing
/// over 1024 pixels wide or high and nothing over 1,474,560 bytes unpacked.
/// </summary>
public static class OwnPicture
{
    // A shape a few percent off is cut without a word: nobody sees which side it came from.
    private const double SameShape = 0.04;

    /// <summary>The size of each kind, in pixels.</summary>
    public static (int Width, int Height) SizeOf(OplArtKind kind) => kind switch
    {
        OplArtKind.Cover => (140, 200),
        OplArtKind.Icon => (64, 64),
        OplArtKind.Background => (640, 480),
        OplArtKind.Screenshot1 or OplArtKind.Screenshot2 => (250, 188),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static PictureShape ShapeOf(PicturePixels picture, OplArtKind kind)
    {
        ArgumentNullException.ThrowIfNull(picture);
        var (width, height) = SizeOf(kind);
        var ratio = (double)picture.FullWidth * height / ((double)picture.FullHeight * width);
        return ratio > 1 + SameShape ? PictureShape.Wider : ratio < 1 / (1 + SameShape) ? PictureShape.Higher : PictureShape.Same;
    }

    /// <summary>True when the part that shows has less than half the pixels the artwork has, side by side: it looks blurred on a TV.</summary>
    public static bool IsSmall(PicturePixels picture, OplArtKind kind, PictureShow show)
    {
        ArgumentNullException.ThrowIfNull(picture);
        var (part, into) = Parts(picture, kind, show);
        return part.Width * picture.FullWidth / picture.Width * 2 < into.Width;
    }

    /// <summary>The finished file: PNG, 256 colours, exactly the kind's size.</summary>
    public static byte[] Make(PicturePixels picture, OplArtKind kind, PictureShow show)
    {
        ArgumentNullException.ThrowIfNull(picture);
        var (width, height) = SizeOf(kind);
        var (part, into) = Parts(picture, kind, show);
        var scaled = PictureScaler.Scale(picture, part.X, part.Y, part.Width, part.Height, into.Width, into.Height);
        var disc = kind == OplArtKind.Icon;

        // Beside the whole picture it is black; on the disc see-through, where the picture has see-through parts itself.
        var beside = disc && HasSeeThrough(scaled) ? 0 : 255;
        var pixels = new uint[width * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var (inX, inY) = (x - into.X, y - into.Y);
                var at = inX >= 0 && inY >= 0 && inX < into.Width && inY < into.Height ? ((inY * into.Width) + inX) * 4 : -1;
                var (blue, green, red, alpha) = at < 0 ? (0, 0, 0, beside) : (scaled[at], scaled[at + 1], scaled[at + 2], (int)scaled[at + 3]);
                if (disc)
                {
                    // The colour as it is without the see-through, then the round edge.
                    (blue, green, red) = alpha == 0 ? (0, 0, 0) : (Whole(blue, alpha), Whole(green, alpha), Whole(red, alpha));
                    alpha = (int)Math.Round(alpha * Round(x, y, width));
                }
                else
                {
                    // The colours are multiplied already, which is the picture over black.
                    alpha = 255;
                }

                pixels[(y * width) + x] = alpha == 0 ? 0 : (uint)((alpha << 24) | (red << 16) | (green << 8) | blue);
            }
        }

        return PalettePng.Write(pixels, width, height);
    }

    // The part of the picture that shows, in its own pixels, and where it goes in the artwork.
    private static ((double X, double Y, double Width, double Height) Part, (int X, int Y, int Width, int Height) Into) Parts(PicturePixels picture, OplArtKind kind, PictureShow show)
    {
        var (width, height) = SizeOf(kind);
        var (down, across) = ((double)height / picture.Height, (double)width / picture.Width);
        if (show == PictureShow.All && ShapeOf(picture, kind) != PictureShape.Same)
        {
            var fits = Math.Min(down, across);
            var (w, h) = (Math.Clamp((int)Math.Round(picture.Width * fits), 1, width), Math.Clamp((int)Math.Round(picture.Height * fits), 1, height));
            return ((0, 0, picture.Width, picture.Height), ((width - w) / 2, (height - h) / 2, w, h));
        }

        var fills = Math.Max(down, across);
        var (partWidth, partHeight) = (Math.Min(picture.Width, width / fills), Math.Min(picture.Height, height / fills));
        var from = show switch { PictureShow.Start => 0, PictureShow.End => 1, _ => 0.5 };
        return (((picture.Width - partWidth) * from, (picture.Height - partHeight) * from, partWidth, partHeight), (0, 0, width, height));
    }

    private static bool HasSeeThrough(byte[] pixels)
    {
        for (var i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] != 255)
            {
                return true;
            }
        }

        return false;
    }

    private static int Whole(int colour, int alpha) => Math.Min(255, ((colour * 255) + (alpha / 2)) / alpha);

    // How much of a pixel the disc covers: the edge is soft, as on the downloaded ones.
    private static double Round(int x, int y, int size)
    {
        var (dx, dy) = (x + 0.5 - (size / 2.0), y + 0.5 - (size / 2.0));
        return Math.Clamp((size / 2.0) + 0.5 - Math.Sqrt((dx * dx) + (dy * dy)), 0, 1);
    }
}
