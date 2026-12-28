using Loadout.Fakes;

namespace Loadout.Artwork;

/// <summary>Any picture made into what OPL shows: the size of the downloaded files, 256 colours, and the part of it the person chose.</summary>
public sealed class OwnPictureTests
{
    private static readonly OplArtKind[] Kinds = [OplArtKind.Cover, OplArtKind.Icon, OplArtKind.Background, OplArtKind.Screenshot1, OplArtKind.Screenshot2];

    private static readonly (byte R, byte G, byte B, byte A) Red = (220, 20, 20, 255), Green = (20, 220, 20, 255), Blue = (20, 20, 220, 255), Black = (0, 0, 0, 255), Nothing = (0, 0, 0, 0);

    [Theory]
    [InlineData(OplArtKind.Cover, 140, 200)]
    [InlineData(OplArtKind.Icon, 64, 64)]
    [InlineData(OplArtKind.Background, 640, 480)]
    [InlineData(OplArtKind.Screenshot1, 250, 188)]
    [InlineData(OplArtKind.Screenshot2, 250, 188)]
    public void EachKindHasItsSizeAnd256Colours(OplArtKind kind, int width, int height)
    {
        // A photo: every colour there is, more or less.
        var photo = Picture(1200, 900, (x, y) => ((byte)(x * 255 / 1200), (byte)(y * 255 / 900), (byte)((x + y) % 256), 255));
        foreach (var show in Enum.GetValues<PictureShow>())
        {
            var file = OwnPicture.Make(photo, kind, show);
            var png = new PngPixels(file);
            Assert.Equal((width, height, 8, 3, 0), (png.Width, png.Height, png.Depth, png.ColourType, png.Interlace));
            Assert.InRange(png.Colours, 100, 256);

            // What Loadout keeps and OPL reads: PNG, under 1024 either way, under 1,474,560 bytes unpacked.
            Assert.Equal(new ArtworkInspection(ArtworkInspectionStatus.Valid, ArtworkFormat.Png, width, height), ArtworkImages.Inspect(file));
        }
    }

    // Three stripes beside each other in a picture three times as wide as the artwork; and the same one above the other.
    [Theory]
    [InlineData(PictureShow.Start)]
    [InlineData(PictureShow.Middle)]
    [InlineData(PictureShow.End)]
    public void TheChosenPartShows(PictureShow show)
    {
        foreach (var kind in Kinds)
        {
            var (width, height) = OwnPicture.SizeOf(kind);
            var part = show switch { PictureShow.Start => Red, PictureShow.Middle => Green, _ => Blue };
            var wide = Picture(width * 3, height, (x, _) => x < width ? Red : x < width * 2 ? Green : Blue);
            Assert.Equal(PictureShape.Wider, OwnPicture.ShapeOf(wide, kind));
            Same(part, new PngPixels(OwnPicture.Make(wide, kind, show))[width / 2, height / 2]);

            var high = Picture(width, height * 3, (_, y) => y < height ? Red : y < height * 2 ? Green : Blue);
            Assert.Equal(PictureShape.Higher, OwnPicture.ShapeOf(high, kind));
            Same(part, new PngPixels(OwnPicture.Make(high, kind, show))[width / 2, height / 2]);
        }
    }

    [Fact]
    public void AllOfItHasBlackBesideIt()
    {
        var wide = Picture(600, 100, (x, _) => x < 200 ? Red : x < 400 ? Green : Blue);
        var png = new PngPixels(OwnPicture.Make(wide, OplArtKind.Background, PictureShow.All));

        // 640 x 107 in the middle of 480.
        Assert.Equal((Black, Black), (png[320, 5], png[320, 474]));
        Same(Red, png[60, 240]);
        Same(Green, png[320, 240]);
        Same(Blue, png[580, 240]);
        Assert.Equal((Black, Black), (png[320, 180], png[320, 300]));

        var high = new PngPixels(OwnPicture.Make(Picture(100, 1000, (_, _) => Red), OplArtKind.Cover, PictureShow.All));
        Assert.Equal((Black, Black), (high[2, 100], high[137, 100]));
        Same(Red, high[70, 2]);
        Same(Red, high[70, 197]);
    }

    // A scan a few percent off: nothing is asked, and there is no black edge whatever was chosen before for another kind.
    [Fact]
    public void AShapeAFewPercentOffIsTheSame()
    {
        Assert.Equal(PictureShape.Same, OwnPicture.ShapeOf(Picture(143, 200, (_, _) => Red), OplArtKind.Cover));
        Assert.Equal(PictureShape.Same, OwnPicture.ShapeOf(Picture(140, 205, (_, _) => Red), OplArtKind.Cover));
        Assert.Equal(PictureShape.Wider, OwnPicture.ShapeOf(Picture(150, 200, (_, _) => Red), OplArtKind.Cover));
        Assert.Equal(PictureShape.Higher, OwnPicture.ShapeOf(Picture(140, 215, (_, _) => Red), OplArtKind.Cover));
        var png = new PngPixels(OwnPicture.Make(Picture(143, 200, (_, _) => Red), OplArtKind.Cover, PictureShow.All));
        Same(Red, png[0, 0]);
        Same(Red, png[139, 199]);
    }

    [Fact]
    public void SeeThroughPartsAreBlackButNotOnTheDisc()
    {
        // See-through on the left, half of it in the middle, and whole on the right.
        var picture = Picture(300, 300, (x, _) => x < 100 ? Nothing : x < 200 ? ((byte)200, (byte)100, (byte)50, (byte)128) : Red);
        foreach (var kind in Kinds.Where(kind => kind != OplArtKind.Icon))
        {
            var (width, height) = OwnPicture.SizeOf(kind);
            var png = new PngPixels(OwnPicture.Make(picture, kind, PictureShow.All));
            Assert.Empty(png.SeeThrough);
            Assert.Equal(Black, png[(width / 2) - (Math.Min(width, height) / 3), height / 2]);
            Same((100, 50, 25, 255), png[width / 2, height / 2]);
        }

        var disc = new PngPixels(OwnPicture.Make(picture, OplArtKind.Icon, PictureShow.Middle));
        Assert.Equal(0, disc[10, 32].A);
        Same((200, 100, 50, 128), disc[32, 32]);
        Same(Red, disc[54, 32]);
    }

    [Fact]
    public void TheDiscIsCutRound()
    {
        var png = new PngPixels(OwnPicture.Make(Picture(500, 500, (_, _) => Red), OplArtKind.Icon, PictureShow.Middle));
        foreach (var (x, y) in new[] { (0, 0), (63, 0), (0, 63), (63, 63), (8, 8) })
        {
            Assert.Equal(0, png[x, y].A);
        }

        foreach (var (x, y) in new[] { (32, 1), (1, 32), (32, 62), (62, 32), (32, 32), (12, 12) })
        {
            Same(Red, png[x, y]);
        }

        // The edge is soft, and what is see-through comes first in the palette, so that the file says it of those alone.
        Assert.Contains(png.SeeThrough, alpha => alpha is > 0 and < 255);
        Assert.Equal(png.SeeThrough.Order(), png.SeeThrough);

        // A wide picture with all of it shown is a disc with black above and below, and one with see-through parts of its own has none added.
        Assert.Equal(Black, new PngPixels(OwnPicture.Make(Picture(600, 100, (_, _) => Red), OplArtKind.Icon, PictureShow.All))[32, 5]);
        Assert.Equal(0, new PngPixels(OwnPicture.Make(Picture(600, 100, (x, _) => x < 50 ? Nothing : Red), OplArtKind.Icon, PictureShow.All))[32, 5].A);
    }

    // The camera's own mark beside its pixels, 1 to 8: what each means, by a picture with another colour in each corner.
    [Theory]
    [InlineData(1, "RG BK")]
    [InlineData(2, "GR KB")]
    [InlineData(3, "KB GR")]
    [InlineData(4, "BK RG")]
    [InlineData(5, "RB GK")]
    [InlineData(6, "BR KG")]
    [InlineData(7, "KG BR")]
    [InlineData(8, "GK RB")]
    [InlineData(0, "RG BK")]
    [InlineData(99, "RG BK")]
    public void APictureIsTurnedAsTheCameraMeant(int orientation, string corners)
    {
        var picture = new PicturePixels(3, 2, [.. Corner(Red), .. Corner(Black), .. Corner(Green), .. Corner(Blue), .. Corner(Black), .. Corner(Black)], 3000, 2000);
        var turned = picture.Turned(orientation);
        var sideways = orientation is >= 5 and <= 8;
        Assert.Equal(sideways ? (2, 3, 2000, 3000) : (3, 2, 3000, 2000), (turned.Width, turned.Height, turned.FullWidth, turned.FullHeight));
        var (right, bottom) = (turned.Width - 1, turned.Height - 1);
        Assert.Equal(corners, string.Concat(At(0, 0), At(right, 0)) + " " + string.Concat(At(0, bottom), At(right, bottom)));

        char At(int x, int y)
        {
            var pixel = turned.Pixels.AsSpan(((y * turned.Width) + x) * 4, 3);
            return pixel[2] > 100 ? 'R' : pixel[1] > 100 ? 'G' : pixel[0] > 100 ? 'B' : 'K';
        }

        static byte[] Corner((byte R, byte G, byte B, byte A) c) => [c.B, c.G, c.R, c.A];
    }

    // Judged by the size the file has, not by the one it was read at, and by the part that shows.
    [Fact]
    public void ASmallPictureIsToldFromOneReadSmall()
    {
        Assert.False(OwnPicture.IsSmall(Picture(70, 100, (_, _) => Red), OplArtKind.Cover, PictureShow.Middle));
        Assert.True(OwnPicture.IsSmall(Picture(69, 99, (_, _) => Red), OplArtKind.Cover, PictureShow.Middle));
        Assert.True(OwnPicture.IsSmall(Picture(400, 99, (_, _) => Red), OplArtKind.Cover, PictureShow.Middle));
        Assert.False(OwnPicture.IsSmall(Picture(400, 99, (_, _) => Red), OplArtKind.Cover, PictureShow.All));
        Assert.True(OwnPicture.IsSmall(Picture(300, 220, (_, _) => Red), OplArtKind.Background, PictureShow.Middle));
        Assert.False(OwnPicture.IsSmall(new PicturePixels(69, 99, new byte[69 * 99 * 4], 6900, 9900), OplArtKind.Cover, PictureShow.Middle));
    }

    // A sky must not show steps, nor a face turn green: every part of a photo keeps its colour when seen from the sofa.
    [Fact]
    public void ColoursStayTrueWith256OfThem()
    {
        var photo = Picture(640, 480, (x, y) => ((byte)(40 + (x * 180 / 640)), (byte)(90 + (y * 120 / 480)), (byte)(230 - (x * 60 / 640) - (y * 60 / 480)), 255));
        var png = new PngPixels(OwnPicture.Make(photo, OplArtKind.Background, PictureShow.Middle));
        for (var y = 0; y < 480; y += 16)
        {
            for (var x = 0; x < 640; x += 16)
            {
                var (off, now) = (new double[3], new double[3]);
                for (var i = 0; i < 256; i++)
                {
                    var (px, py) = (x + (i % 16), y + (i / 16));
                    var (at, was) = (png[px, py], photo.Pixels[(((py * 640) + px) * 4)..((((py * 640) + px) * 4) + 3)]);
                    (off[0], off[1], off[2]) = (off[0] + was[2], off[1] + was[1], off[2] + was[0]);
                    (now[0], now[1], now[2]) = (now[0] + at.R, now[1] + at.G, now[2] + at.B);
                }

                for (var c = 0; c < 3; c++)
                {
                    Assert.True(Math.Abs(off[c] - now[c]) / 256 < 5, $"{x},{y}: {off[c] / 256:0.0} became {now[c] / 256:0.0}");
                }
            }
        }
    }

    // Drawn pictures and pixel art have few colours: they come out as they are, to the last.
    [Fact]
    public void FewColoursStayExact()
    {
        var drawn = Picture(280, 400, (x, y) => ((byte)(x / 40 * 30), (byte)(y / 40 * 20), 77, 255));
        var png = new PngPixels(OwnPicture.Make(Picture(140, 200, (x, y) => ((byte)(x / 20 * 30), (byte)(y / 20 * 20), 77, 255)), OplArtKind.Cover, PictureShow.Middle));
        for (var y = 0; y < 200; y++)
        {
            for (var x = 0; x < 140; x++)
            {
                Assert.Equal(((byte)(x / 20 * 30), (byte)(y / 20 * 20), (byte)77, (byte)255), png[x, y]);
            }
        }

        Assert.Equal(70, png.Colours);
        Same((90, 60, 77, 255), new PngPixels(OwnPicture.Make(drawn, OplArtKind.Cover, PictureShow.Middle))[70, 70]);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 5000)]
    [InlineData(20000, 3)]
    [InlineData(2, 2)]
    public void OddShapesAreMadeToo(int width, int height)
    {
        var picture = Picture(width, height, (_, _) => Red);
        foreach (var kind in Kinds)
        {
            foreach (var show in Enum.GetValues<PictureShow>())
            {
                // Of all of a line there is hardly a pixel left, somewhere in the middle.
                var png = new PngPixels(OwnPicture.Make(picture, kind, show));
                var middle = from x in Enumerable.Range((png.Width / 2) - 1, 2) from y in Enumerable.Range((png.Height / 2) - 1, 2) select png[x, y];
                Same(Red, middle.MaxBy(pixel => pixel.R));
            }
        }
    }

    [Fact]
    public void PixelsThatDontFillThePictureAreRefused()
    {
        Assert.Throws<ArgumentException>(() => new PicturePixels(2, 2, new byte[15]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PicturePixels(0, 2, []));
    }

    /// <summary>A picture by its colours, as Windows' decoder gives one.</summary>
    internal static PicturePixels Picture(int width, int height, Func<int, int, (byte R, byte G, byte B, byte A)> colour)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var (r, g, b, a) = colour(x, y);
                var at = ((y * width) + x) * 4;
                (pixels[at], pixels[at + 1], pixels[at + 2], pixels[at + 3]) = ((byte)(b * a / 255), (byte)(g * a / 255), (byte)(r * a / 255), a);
            }
        }

        return new PicturePixels(width, height, pixels);
    }

    private static void Same((byte R, byte G, byte B, byte A) want, (byte R, byte G, byte B, byte A) is_)
    {
        foreach (var (a, b) in new[] { (want.R, is_.R), (want.G, is_.G), (want.B, is_.B), (want.A, is_.A) })
        {
            Assert.True(Math.Abs(a - b) <= 3, $"{want} became {is_}");
        }
    }
}
