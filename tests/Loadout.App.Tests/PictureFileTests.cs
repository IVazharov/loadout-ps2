using System.Diagnostics;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Loadout.Artwork;

namespace Loadout.App;

/// <summary>
/// A person's picture file, read with Windows' own decoder: turned as the camera was held, a huge one read small, what is no picture said so, and
/// the file itself left as it was. Every picture here is made here.
/// </summary>
public sealed class PictureFileTests : IDisposable
{
    private readonly string _folder = Directory.CreateDirectory(Path.Combine(Ui.Folder, "pictures-" + Guid.NewGuid().ToString("N")[..8])).FullName;

    public void Dispose() => Ui.Remove(_folder);

    [Fact]
    public void ItsColoursAndWhatIsSeeThroughAreRead()
    {
        // Red, green, half see-through blue, nothing.
        var file = Save(new PngBitmapEncoder(), Pixels(2, 2, [0, 0, 255, 255, 0, 255, 0, 255, 255, 0, 0, 128, 0, 0, 0, 0]), "four.png");
        var (picture, problem) = PictureFile.Read(file);
        Assert.Equal((PictureProblem.None, 2, 2, 2, 2), (problem, picture!.Width, picture.Height, picture.FullWidth, picture.FullHeight));
        Assert.Equal<byte[]>([0, 0, 255, 255, 0, 255, 0, 255, 128, 0, 0, 128, 0, 0, 0, 0], picture.Pixels);
    }

    // The camera writes how it was held beside the picture, and WPF doesn't look: 6 is a quarter turn to the right, 3 upside down, 8 a quarter to the left.
    [Theory]
    [InlineData(1, 32, 16, "red", "green")]
    [InlineData(3, 32, 16, "green", "red")]
    [InlineData(6, 16, 32, "red", "green")]
    [InlineData(8, 16, 32, "green", "red")]
    public void APhotoIsTurnedAsTheCameraWasHeld(int turn, int width, int height, string first, string last)
    {
        // Red on the left half, green on the right: 16 x 8 blocks, as a JPEG keeps them whole.
        var pixels = new byte[32 * 16 * 4];
        for (var i = 0; i < 32 * 16; i++)
        {
            (pixels[(i * 4) + (i % 32 < 16 ? 2 : 1)], pixels[(i * 4) + 3]) = (255, 255);
        }

        var about = new BitmapMetadata("jpg");
        about.SetQuery("/app1/ifd/{ushort=274}", (ushort)turn);
        var file = Save(new JpegBitmapEncoder { QualityLevel = 100 }, new FormatConvertedBitmap(Pixels(32, 16, pixels), PixelFormats.Bgr24, null, 0), "photo.jpg", about);
        var picture = PictureFile.Read(file).Picture!;
        Assert.Equal((width, height, width, height), (picture.Width, picture.Height, picture.FullWidth, picture.FullHeight));
        Assert.Equal((first, last), (ColourAt(picture, 2, 2), ColourAt(picture, width - 3, height - 3)));
    }

    // 50 megapixels, as a phone makes them: read at the size of the largest artwork, in a moment, and never held whole.
    [Fact]
    public void AHugePhotoIsReadSmall()
    {
        var file = Save(new JpegBitmapEncoder(), new TransformedBitmap(new FormatConvertedBitmap(Photo(1024, 768), PixelFormats.Bgr24, null, 0), new ScaleTransform(8, 8)), "50 MP.jpg");
        var (before, began) = (Peak(), Stopwatch.StartNew());
        var picture = PictureFile.Read(file).Picture!;
        Assert.Equal((1280, 960, 8192, 6144), (picture.Width, picture.Height, picture.FullWidth, picture.FullHeight));
        Assert.True(began.Elapsed < TimeSpan.FromSeconds(10), "It took " + began.Elapsed);
        Assert.True(Peak() - before < 120L << 20, "It took " + ((Peak() - before) >> 20) + " MB of memory, and the whole photo is 192.");
    }

    // A panorama keeps its height, so nothing of what is cut from it is blurred.
    [Fact]
    public void AVeryWideOrHighOneIsRead()
    {
        var wide = PictureFile.Read(Save(new PngBitmapEncoder(), new TransformedBitmap(Photo(200, 8), new ScaleTransform(100, 100)), "wide.png")).Picture!;
        Assert.Equal((20000, 800, 20000, 800), (wide.Width, wide.Height, wide.FullWidth, wide.FullHeight));
        var high = PictureFile.Read(Save(new PngBitmapEncoder(), new TransformedBitmap(Photo(2, 200), new ScaleTransform(100, 100)), "high.png")).Picture!;
        Assert.Equal((200, 20000), (high.Width, high.Height));

        // One that would be 64 MB and more is held smaller still.
        var both = PictureFile.Read(Save(new PngBitmapEncoder(), new TransformedBitmap(Photo(200, 20), new ScaleTransform(100, 100)), "both.png")).Picture!;
        Assert.Equal((20000, 2000), (both.FullWidth, both.FullHeight));
        Assert.InRange(both.Width * both.Height, 9_000_000, 16_100_000);
        var made = Loadout.Artwork.OwnPicture.Make(both, OplArtKind.Background, PictureShow.All);
        Assert.Equal(ArtworkInspectionStatus.Valid, ArtworkImages.Inspect(made).Status);
    }

    [Fact]
    public void WhatIsNoPictureSaysSo()
    {
        Assert.Equal(PictureProblem.NotAPicture, Problem("notes.jpg", Encoding.UTF8.GetBytes("Buy milk. " + new string('x', 4000))));
        Assert.Equal(PictureProblem.NotAPicture, Problem("nothing.png", []));
        Assert.Equal(PictureProblem.NotAPicture, Problem("page.webp", TinyImages.Html));
        Assert.Equal(PictureProblem.NotAPicture, PictureFile.Read(_folder).Problem);
        Assert.Equal(PictureProblem.Gone, PictureFile.Read(Path.Combine(_folder, "gone.png")).Problem);
        Assert.Equal(PictureProblem.Gone, PictureFile.Read(Path.Combine(_folder, "gone", "too.png")).Problem);

        // Cut off in the middle: Windows shows the part there is, or it is none; it is never a crash.
        var whole = File.ReadAllBytes(Save(new PngBitmapEncoder(), Photo(300, 300), "whole.png"));
        var half = PictureFile.Read(Write("half.png", whole[..(whole.Length / 2)]));
        Assert.True(half.Picture is not null || half.Problem == PictureProblem.NotAPicture);
        Assert.Equal(PictureProblem.NotAPicture, Problem("start.png", whole[..20]));
    }

    // A good picture that Windows can't open, or can't read from its start, as one that is only online while the PC isn't: it is no use to save it anew.
    [Fact]
    public void AGoodOneThatCantBeOpenedNowIsToldApart()
    {
        var file = Save(new PngBitmapEncoder(), Photo(300, 200), "held.png");
        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal((null, PictureProblem.CantOpen), PictureFile.Read(file));
        }

        using (var locked = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            locked.Lock(0, locked.Length);
            Assert.Equal((null, PictureProblem.CantOpen), PictureFile.Read(file));
            locked.Unlock(0, locked.Length);
        }

        Assert.NotNull(PictureFile.Read(file).Picture);
    }

    // A small file can say it is 60,000 pixels wide and high: 14 GB of memory.
    [Fact]
    public void ASizeNoCameraMakesIsRefusedBeforeItIsRead()
    {
        var file = Write("bomb.png", TinyImages.EncodePng(60_000, 60_000, new byte[4000]));
        var before = Peak();
        Assert.Equal((null, PictureProblem.TooLarge), PictureFile.Read(file));

        // And one just under it that isn't there: read in rows, so it ends at once.
        var began = Stopwatch.StartNew();
        var under = PictureFile.Read(Write("under.png", TinyImages.EncodePng(19_000, 19_000, new byte[4000])));
        Assert.True(under.Picture is not null || under.Problem == PictureProblem.NotAPicture);
        Assert.True(began.Elapsed < TimeSpan.FromSeconds(20), "It took " + began.Elapsed);
        Assert.True(Peak() - before < 300L << 20, "It took " + ((Peak() - before) >> 20) + " MB of memory.");
    }

    [Fact]
    public void AMovingPicturesFirstOneIsTaken()
    {
        var gif = new GifBitmapEncoder();
        gif.Frames.Add(BitmapFrame.Create(Pixels(1, 1, [0, 0, 255, 255])));
        gif.Frames.Add(BitmapFrame.Create(Pixels(1, 1, [0, 255, 0, 255])));
        var file = Path.Combine(_folder, "moving.gif");
        using (var to = File.Create(file))
        {
            gif.Save(to);
        }

        Assert.Equal("red", ColourAt(PictureFile.Read(file).Picture!, 0, 0));
    }

    // It is only read, whatever becomes of it: write-protected, open in another program that reads, and moved the moment after.
    [Fact]
    public void TheFileIsLeftAsItWasAndFree()
    {
        var file = Save(new PngBitmapEncoder(), Photo(300, 200), "mine.png");
        var (bytes, written) = (File.ReadAllBytes(file), new DateTime(2024, 2, 3, 4, 5, 6, DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(file, written);
        File.SetAttributes(file, FileAttributes.ReadOnly);
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.NotNull(PictureFile.Read(file).Picture);
        }

        Assert.Equal(bytes, File.ReadAllBytes(file));
        Assert.Equal((written, FileAttributes.ReadOnly), (File.GetLastWriteTimeUtc(file), File.GetAttributes(file) & FileAttributes.ReadOnly));
        Assert.Equal(["mine.png"], Directory.GetFiles(_folder).Select(Path.GetFileName));
        File.SetAttributes(file, FileAttributes.Normal);
        File.Move(file, file + ".moved");
        Assert.NotNull(PictureFile.Read(file + ".moved").Picture);
        File.Delete(file + ".moved");
    }

    private PictureProblem Problem(string name, byte[] content)
    {
        var (picture, problem) = PictureFile.Read(Write(name, content));
        Assert.Null(picture);
        return problem;
    }

    private string Write(string name, byte[] content)
    {
        var file = Path.Combine(_folder, name);
        File.WriteAllBytes(file, content);
        return file;
    }

    private string Save(BitmapEncoder encoder, BitmapSource picture, string name, BitmapMetadata? about = null) => SaveTo(Path.Combine(_folder, name), encoder, picture, about);

    internal static string SaveTo(string file, BitmapEncoder encoder, BitmapSource picture, BitmapMetadata? about = null)
    {
        encoder.Frames.Add(BitmapFrame.Create(picture, null, about, null));
        using var to = File.Create(file);
        encoder.Save(to);
        return file;
    }

    internal static BitmapSource Pixels(int width, int height, byte[] bgra) => BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, bgra, width * 4);

    /// <summary>A sky, a sun and a hill, with every colour in between: drawn, so that it is nobody's.</summary>
    internal static BitmapSource Photo(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var (across, down) = (x / (double)width, y / (double)height);
                var sun = Math.Exp(-(Math.Pow(across - 0.7, 2) + Math.Pow(down - 0.3, 2)) * 40);
                var hill = down > 0.6 + (0.1 * Math.Sin(across * 9));
                var at = ((y * width) + x) * 4;
                pixels[at] = (byte)(hill ? 40 : 230 - (150 * sun));
                pixels[at + 1] = (byte)(hill ? 150 - (100 * down) : 120 + (100 * sun) + (30 * down));
                pixels[at + 2] = (byte)(hill ? 60 + (60 * across) : 60 + (190 * sun));
                pixels[at + 3] = 255;
            }
        }

        return Pixels(width, height, pixels);
    }

    private static string ColourAt(PicturePixels picture, int x, int y)
    {
        var at = ((y * picture.Width) + x) * 4;
        return (picture.Pixels[at + 2] > 200, picture.Pixels[at + 1] > 200) switch
        {
            (true, false) => "red",
            (false, true) => "green",
            _ => "neither",
        };
    }

    private static long Peak()
    {
        using var here = Process.GetCurrentProcess();
        return here.PeakPagedMemorySize64;
    }
}
