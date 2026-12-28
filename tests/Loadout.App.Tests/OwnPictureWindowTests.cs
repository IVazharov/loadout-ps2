using System.Windows.Media;
using System.Windows.Media.Imaging;
using Loadout.Artwork;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Images;

namespace Loadout.App;

/// <summary>The window "Picture for …" without its window: what it shows, what it says of each kind of file, and what it keeps on this PC.</summary>
public sealed class OwnPictureWindowTests : IDisposable
{
    private static readonly ArtworkGame Game = new(DiscId.TryParse("SLUS-20001", out var id) ? id : default, "One");

    private readonly string _folder = Directory.CreateDirectory(Path.Combine(Ui.Folder, "own-" + Guid.NewGuid().ToString("N")[..8])).FullName;
    private readonly ArtworkCache _cache;
    private readonly List<string?> _chosen = [];

    public OwnPictureWindowTests() => _cache = new ArtworkCache(Path.Combine(_folder, "cache"), Path.Combine(_folder, "own"));

    public void Dispose() => Ui.Remove(_folder);

    [Fact]
    public Task ItOpensOnTheCoverWithNothingChosen() => Ui.Run(() =>
    {
        _cache.Store(Game.DiscId, OplArtKind.Icon, TinyImages.Png((1, 2, 3), (4, 5, 6)));
        _cache.Own.Keep(Game.DiscId, OplArtKind.Screenshot2, TinyImages.Png((1, 2, 3), (4, 5, 6)));
        var window = Window();
        Assert.Equal("Picture for One", window.Title);
        Assert.Equal(["Cover", "Disc", "Background", "First screenshot", "Second screenshot"], window.Kinds.Select(kind => kind.Name));
        Assert.Equal((OplArtKind.Cover, "None yet", "Choose a picture"), (window.Kind.Kind, window.NowText, window.NewText));
        Assert.Equal((false, true, true, false, false), (window.CanUse, window.CanChoose, window.ChooseIsDefault, window.CanTakeAway, window.HasShow));
        Assert.Null(window.NowPicture);
        Assert.Null(window.NewPicture);

        window.Kind = Kind(window, OplArtKind.Icon);
        Assert.Equal(("Downloaded", "Now: downloaded disc", false), (window.NowText, window.NowSpoken, window.CanTakeAway));
        Assert.NotNull(window.NowPicture);
        window.Kind = Kind(window, OplArtKind.Screenshot2);
        Assert.Equal(("Yours", "Now: your second screenshot", true), (window.NowText, window.NowSpoken, window.CanTakeAway));
    });

    // What is shown is the file the PS2 gets: its size, and the part of the picture that SHOW says.
    [Fact]
    public Task WhatIsShownIsWhatIsKept() => Ui.Run(async () =>
    {
        var window = Window();
        var read = 0;
        window.PictureRead += (_, _) => read++;
        _chosen.Add(Stripes("wide.png", 900, 300));
        window.ChooseCommand.Execute(null);
        await Ui.Until(() => window.CanUse);
        Assert.Equal((1, "wide.png", true, "Left", "Right", PictureShow.Middle, string.Empty, false),
            (read, window.NewText, window.HasShow, window.StartLabel, window.EndLabel, window.Show, window.Note, window.ChooseIsDefault));
        Assert.Equal("New: wide.png, middle shown", window.NewSpoken);
        Assert.Equal((140, 200, "green"), Shown(window));

        window.Show = PictureShow.End;
        await Ui.Until(() => Shown(window) == (140, 200, "blue"));
        window.Show = PictureShow.Start;
        await Ui.Until(() => Shown(window) == (140, 200, "red"));

        // The same picture, cut anew for another kind, from its middle again.
        window.Kind = Kind(window, OplArtKind.Background);
        await Ui.Until(() => window.NewPicture is not null);
        Assert.Equal((640, 480, "green"), Shown(window));
        Assert.Equal((PictureShow.Middle, "wide.png"), (window.Show, window.NewText));

        // Used at once after a click, while the picture is still being made: what was clicked is kept, and only that kind.
        window.Kind = Kind(window, OplArtKind.Cover);
        window.Show = PictureShow.End;
        var closed = 0;
        window.Closes += (_, _) => closed++;
        window.UseCommand.Execute(null);
        window.UseCommand.Execute(null);
        Assert.Equal((true, false, false), (window.IsKeeping, window.CanUse, window.CanChoose));
        await Ui.Until(() => window.Done is not null);
        await Ui.Idle();
        Assert.Equal((1, OplArtKind.Cover, false, false), (closed, window.Done!.Kind, window.Done.TookAway, window.IsKeeping));
        Assert.Equal((140, 200, "blue"), Seen(_cache.TryGet(Game.DiscId, OplArtKind.Cover)!.Content));
        Assert.Equal([OplArtKind.Cover], _cache.Of(Game.DiscId).Own);
    });

    [Fact]
    public Task AHighOneAndOneOfTheCoversShapeSayWhatFits() => Ui.Run(async () =>
    {
        var window = Window();
        await window.ReadAsync(Stripes("high.png", 300, 900));
        Assert.Equal((true, "Top", "Bottom"), (window.HasShow, window.StartLabel, window.EndLabel));
        await window.ReadAsync(Stripes("scan.png", 700, 1000));
        Assert.Equal((false, "New: scan.png"), (window.HasShow, window.NewSpoken));

        // And a small one can be used, once it is said.
        await window.ReadAsync(Stripes("small.png", 60, 80));
        Assert.Equal((true, false, "This picture is small, so it looks blurred on the TV."), (window.CanUse, window.NoteIsError, window.Note));
        window.Kind = Kind(window, OplArtKind.Icon);
        await Ui.Until(() => window.NewPicture is not null);
        Assert.Equal(string.Empty, window.Note);
    });

    // Nothing that isn't a picture is ever used, and none chosen before it in its place.
    [Fact]
    public Task WhatIsNoPictureCantBeUsed() => Ui.Run(async () =>
    {
        var window = Window();
        await window.ReadAsync(Stripes("good.png", 300, 300));
        Assert.True(window.CanUse);
        var text = Path.Combine(_folder, "text.jpg");
        File.WriteAllText(text, "This is no picture.");
        await window.ReadAsync(text);
        Assert.Equal(("text.jpg", false, true, true), (window.NewText, window.CanUse, window.NoteIsError, window.ChooseIsDefault));
        Assert.Equal("Windows can't read this as a picture. Save it as PNG or JPG first.", window.Note);
        Assert.Null(window.NewPicture);
        window.UseCommand.Execute(null);

        await window.ReadAsync(Path.Combine(_folder, "gone.png"));
        Assert.Equal((false, "The picture isn't there any more. Choose it again."), (window.CanUse, window.Note));
        window.Kind = Kind(window, OplArtKind.Background);
        Assert.False(window.CanUse);
        window.UseCommand.Execute(null);
        await Ui.Idle();
        Assert.Null(window.Done);
        Assert.False(Directory.Exists(_cache.Own.Root));
    });

    [Fact]
    public Task AGoodOneThatCantBeOpenedNowSaysSo() => Ui.Run(async () =>
    {
        var window = Window();
        var mine = Stripes("mine.png", 300, 300);
        using (new FileStream(mine, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await window.ReadAsync(mine);
            Assert.Equal((false, true, "This picture can't be opened now. Try again, or copy it to another folder."), (window.CanUse, window.NoteIsError, window.Note));
        }

        await window.ReadAsync(mine);
        Assert.Equal((true, string.Empty), (window.CanUse, window.Note));
    });

    // Another kind, Use it, and a click on SHOW while the picture for that kind is still being made: what was there as Use it was pressed is kept.
    [Fact]
    public Task AfterUseItShowChangesNothing() => Ui.Run(async () =>
    {
        var window = Window();
        await window.ReadAsync(Stripes("wide.png", 900, 300));
        window.Kind = Kind(window, OplArtKind.Background);
        window.UseCommand.Execute(null);
        window.Show = PictureShow.End;
        await window.Ended;
        Assert.Equal((PictureShow.Middle, OplArtKind.Background), (window.Show, window.Done?.Kind));
        Assert.Equal((640, 480, "green"), Seen(_cache.TryGet(Game.DiscId, OplArtKind.Background)!.Content));
    });

    // SHOW as the window has it, cut out of its XAML: off while Use it works, and on again where the picture couldn't be kept.
    [Fact]
    public Task ShowIsOffWhileUseItWorks() => Ui.Run(async () =>
    {
        using var themes = new AppThemes();
        var view = ArtworkBarTests.View("OwnPictureDialog.xaml");
        var at = view.IndexOf("c:Segments.Arrows", StringComparison.Ordinal);
        const string End = "</StackPanel>";
        var show = ArtworkBarTests.Load<System.Windows.Controls.StackPanel>(view[view.LastIndexOf("<StackPanel", at, StringComparison.Ordinal)..(view.IndexOf(End, at, StringComparison.Ordinal) + End.Length)]);
        var window = Window();
        await window.ReadAsync(Stripes("wide.png", 900, 300));
        show.DataContext = window;
        await Ui.Idle();
        Assert.Equal([true, true, true, true], On());
        File.WriteAllText(_cache.Own.Root, "A file where the folder should be.");
        window.UseCommand.Execute(null);
        Assert.True(window.IsKeeping);
        Assert.Equal([false, false, false, false], On());
        await window.Ended;
        Assert.Equal([true, true, true, true], On());

        IEnumerable<bool> On() => show.Children.OfType<System.Windows.Controls.RadioButton>().Select(part => part.IsEnabled);
    });

    // At 150 and 175 % Windows rounds the segments and their border to a little more than 30: nothing may cut them then, or their focus ring, which
    // is drawn outside them, never shows.
    [Fact]
    public Task ShowsFocusRingIsNotCutOff() => Ui.AtEach(async () =>
    {
        using var themes = new AppThemes();
        var view = ArtworkBarTests.View("OwnPictureDialog.xaml");
        const string End = "</Grid>";
        var at = view.LastIndexOf("<Grid", view.IndexOf("Text=\"SHOW\"", StringComparison.Ordinal), StringComparison.Ordinal);
        var row = ArtworkBarTests.Load<System.Windows.Controls.Grid>(view[at..(view.IndexOf(End, at, StringComparison.Ordinal) + End.Length)]);
        var window = Window();
        await window.ReadAsync(Stripes("wide.png", 900, 300));
        var host = Ui.At(new System.Windows.Controls.Border { Child = row, DataContext = window });
        PageView.AsTheWindow(host);
        await Ui.Idle();
        host.Measure(new System.Windows.Size(512, double.PositiveInfinity));
        host.Arrange(new System.Windows.Rect(host.DesiredSize));
        host.UpdateLayout();
        var parts = Under(row).OfType<System.Windows.Controls.RadioButton>().ToList();
        Assert.Equal(4, parts.Count);
        foreach (var part in parts)
        {
            Assert.True(part.IsVisible || part.ActualWidth > 0);
            for (System.Windows.DependencyObject up = part; up != host; up = VisualTreeHelper.GetParent(up))
            {
                Assert.True(VisualTreeHelper.GetClip((Visual)up) is null, $"{up.GetType().Name} cuts {part.Content} at {Ui.Scaling:0 %}.");
            }
        }

        static IEnumerable<System.Windows.DependencyObject> Under(System.Windows.DependencyObject of) =>
            Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(of)).Select(i => VisualTreeHelper.GetChild(of, i)).SelectMany(child => Under(child).Prepend(child));
    }, [.. Ui.Scalings, 2.25]);

    [Fact]
    public Task OfTwoChosenInARowTheLastCounts() => Ui.Run(async () =>
    {
        var window = Window();
        var slow = PictureFileTests.SaveTo(Path.Combine(_folder, "slow.png"), new PngBitmapEncoder(), new TransformedBitmap(PictureFileTests.Photo(500, 400), new ScaleTransform(8, 8)));
        var first = window.ReadAsync(slow);
        Assert.Equal((true, "slow.png", false), (window.IsReading, window.NewText, window.CanUse));
        await window.ReadAsync(Stripes("quick.png", 900, 300));
        await first;
        Assert.Equal(("quick.png", false, true), (window.NewText, window.IsReading, window.CanUse));
        Assert.Equal((140, 200, "green"), Shown(window));

        // Two dropped at once: neither, and the one there stays.
        await window.DropAsync([slow, slow]);
        Assert.Equal(("quick.png", "Drop one picture at a time.", true), (window.NewText, window.Note, window.CanUse));
        await window.DropAsync([slow]);
        Assert.Equal(("slow.png", string.Empty), (window.NewText, window.Note));
    });

    // Closed any other way than by Use it, nothing was kept.
    [Fact]
    public Task NothingIsKeptBeforeUseIt() => Ui.Run(async () =>
    {
        var mine = Stripes("mine.png", 300, 300);
        var before = File.ReadAllBytes(mine);
        var window = Window();
        await window.ReadAsync(mine);
        window.Kind = Kind(window, OplArtKind.Icon);
        await Ui.Until(() => window.NewPicture is not null);
        Assert.Null(window.Done);
        Assert.False(Directory.Exists(_cache.Own.Root));
        Assert.Equal(before, File.ReadAllBytes(mine));

        // The file is free: moved or deleted, what was read is still used.
        File.Delete(mine);
        window.UseCommand.Execute(null);
        await Ui.Until(() => window.Done is not null);
        Assert.True(_cache.Own.Has(Game.DiscId, OplArtKind.Icon));
    });

    // A full disk, or a folder that can't be written: the window stays with the picture in it, and what was there before is there still.
    [Fact]
    public Task WhereItCantBeKeptTheWindowStays() => Ui.Run(async () =>
    {
        var window = Window();
        await window.ReadAsync(Stripes("mine.png", 300, 300));
        window.Closes += (_, _) => Assert.Fail("It closed.");
        File.WriteAllText(_cache.Own.Root, "A file where the folder should be.");
        window.UseCommand.Execute(null);
        await Ui.Until(() => !window.IsKeeping && window.Note.Length > 0);
        Assert.StartsWith("Your picture wasn't kept. ", window.Note, StringComparison.Ordinal);
        Assert.Equal((true, true, null), (window.NoteIsError, window.CanUse, window.Done));
    });

    [Fact]
    public Task TakenAwayTheDownloadedOneIsThereAgain() => Ui.Run(async () =>
    {
        var downloaded = TinyImages.Png((1, 2, 3), (4, 5, 6));
        _cache.Store(Game.DiscId, OplArtKind.Cover, downloaded);
        _cache.Own.Keep(Game.DiscId, OplArtKind.Cover, TinyImages.Png((9, 9, 9), (8, 8, 8), (7, 7, 7)));
        var window = Window();
        var closed = 0;
        window.Closes += (_, _) => closed++;
        window.TakeAwayCommand.Execute(null);
        window.TakeAwayCommand.Execute(null);
        await Ui.Until(() => window.Done is not null);
        await Ui.Idle();
        Assert.Equal((1, true, OplArtKind.Cover), (closed, window.Done!.TookAway, window.Done.Kind));
        Assert.Equal(downloaded, _cache.TryGet(Game.DiscId, OplArtKind.Cover)!.Content);
    });

    private OwnPictureViewModel Window() => new(Game, _cache, () =>
    {
        var file = _chosen[0];
        _chosen.RemoveAt(0);
        return file;
    });

    private static PictureKindItem Kind(OwnPictureViewModel window, OplArtKind kind) => window.Kinds.Single(item => item.Kind == kind);

    // Red, green and blue, side by side; on a high one, from the top.
    private string Stripes(string name, int width, int height) => Stripes(Path.Combine(_folder, name), width, height, 0);

    internal static string Stripes(string file, int width, int height, int first)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            var part = width >= height ? i % width * 3 / width : i / width * 3 / height;
            (pixels[(i * 4) + 2 - ((part + first) % 3)], pixels[(i * 4) + 3]) = (255, 255);
        }

        return PictureFileTests.SaveTo(file, new PngBitmapEncoder(), PictureFileTests.Pixels(width, height, pixels));
    }

    private static (int Width, int Height, string Middle)? Shown(OwnPictureViewModel window) => window.NewPicture is { } preview ? Seen(preview) : null;

    // As the window draws it: through the converter that every list's pictures go through.
    private static (int Width, int Height, string Middle) Seen(object? preview)
    {
        var picture = (BitmapSource)new ArtworkPreviewConverter().Convert(preview is byte[] file ? ArtworkPreview.FromBytes(file) : preview!, typeof(ImageSource), null!, System.Globalization.CultureInfo.InvariantCulture)!;
        var pixels = new byte[4];
        new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0).CopyPixels(new System.Windows.Int32Rect(picture.PixelWidth / 2, picture.PixelHeight / 2, 1, 1), pixels, 4, 0);
        return (picture.PixelWidth, picture.PixelHeight, pixels switch
        {
            [< 60, < 60, > 200, 255] => "red",
            [< 60, > 200, < 60, 255] => "green",
            [> 200, < 60, < 60, 255] => "blue",
            _ => string.Join(' ', pixels),
        });
    }
}
