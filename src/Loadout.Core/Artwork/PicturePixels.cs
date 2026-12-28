namespace Loadout.Artwork;

/// <summary>
/// A picture as Windows' own decoder read it: rows of four bytes a pixel, blue, green, red and see-through, the colours already multiplied by the
/// last (WIC's 32bppPBGRA). A huge one is read small: <see cref="FullWidth"/> and <see cref="FullHeight"/> are the size it has in its file.
/// </summary>
public sealed class PicturePixels
{
    public PicturePixels(int width, int height, byte[] pixels, int? fullWidth = null, int? fullHeight = null)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (pixels.LongLength != (long)width * height * 4)
        {
            throw new ArgumentException("The pixels don't fill the picture.", nameof(pixels));
        }

        (Width, Height, Pixels, FullWidth, FullHeight) = (width, height, pixels, fullWidth ?? width, fullHeight ?? height);
    }

    public int Width { get; }

    public int Height { get; }

    public byte[] Pixels { get; }

    public int FullWidth { get; }

    public int FullHeight { get; }

    /// <summary>
    /// The picture as the camera meant it, by the orientation it writes beside its pixels (EXIF's 1 to 8; 1, and any other number, is as it is).
    /// </summary>
    public PicturePixels Turned(int orientation)
    {
        if (orientation is < 2 or > 8)
        {
            return this;
        }

        var sideways = orientation >= 5;
        var (width, height) = sideways ? (Height, Width) : (Width, Height);
        var turned = new byte[Pixels.Length];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var (fromX, fromY) = orientation switch
                {
                    2 => (Width - 1 - x, y),
                    3 => (Width - 1 - x, Height - 1 - y),
                    4 => (x, Height - 1 - y),
                    5 => (y, x),
                    6 => (y, Height - 1 - x),
                    7 => (Width - 1 - y, Height - 1 - x),
                    _ => (Width - 1 - y, x),
                };
                Pixels.AsSpan(((fromY * Width) + fromX) * 4, 4).CopyTo(turned.AsSpan(((y * width) + x) * 4));
            }
        }

        return sideways ? new PicturePixels(width, height, turned, FullHeight, FullWidth) : new PicturePixels(width, height, turned, FullWidth, FullHeight);
    }
}
