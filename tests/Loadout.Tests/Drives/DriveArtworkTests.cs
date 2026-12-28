using Loadout.Artwork;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Fakes;

namespace Loadout.Drives;

public sealed class DriveArtworkTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("loadout-drive-art-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    [Fact]
    public void TheFilesTheDriveLacksAreCopiedAndItsOwnKeptUnlessReplacing()
    {
        var cache = new ArtworkCache(Path.Combine(_root, "cache"));
        var drive = Path.Combine(_root, "drive");
        var game = new ArtworkGame(DiscId.TryParse("SLUS-20297", out var id) ? id : throw new InvalidOperationException(), "Return to Castle Ravensworth");
        var cover = TinyImages.Png((1, 2, 3), (4, 5, 6));
        var shot = TinyImages.Png((4, 5, 6), (7, 8, 9));
        cache.Store(game.DiscId, OplArtKind.Cover, cover);
        cache.Store(game.DiscId, OplArtKind.Screenshot1, shot);
        Directory.CreateDirectory(Path.Combine(drive, "ART"));
        File.WriteAllBytes(Path.Combine(drive, @"ART\SLUS_202.97_COV.png"), [1, 2, 3]);
        var reported = new List<ArtworkSendProgress>();

        var result = DriveArtwork.Copy(TestDrive.At(drive), [game], cache, replaceExisting: false, new Inline(reported.Add), CancellationToken.None);

        Assert.Equal(["SLUS_202.97_SCR.png", "SLUS_202.97_SCR1.png"], result.Sent.Select(file => file.RemoteName));
        Assert.Empty(result.Failed);
        Assert.Equal(1, result.Plan.AlreadyOnPs2);
        Assert.Equal(shot, File.ReadAllBytes(Path.Combine(drive, @"ART\SLUS_202.97_SCR1.png")));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(drive, @"ART\SLUS_202.97_COV.png")));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(drive, "ART"), "*.part"));
        Assert.Equal(result.Plan.Bytes, reported[^1].BytesDone);

        // Explorer shows the old cover at that moment.
        _ = Loadout.Persistence.PutInPlaceTests.Hold(Path.Combine(drive, @"ART\SLUS_202.97_COV.png"));
        var replaced = DriveArtwork.Copy(TestDrive.At(drive), [game], cache, replaceExisting: true, null, CancellationToken.None);
        Assert.Equal(3, replaced.Sent.Count);
        Assert.Equal(cover, File.ReadAllBytes(Path.Combine(drive, @"ART\SLUS_202.97_COV.png")));
    }

    [Fact]
    public void ADriveWithoutAnArtFolderGetsOneOnlyWhenThereIsArtwork()
    {
        var cache = new ArtworkCache(Path.Combine(_root, "cache"));
        var drive = Path.Combine(_root, "drive");
        Directory.CreateDirectory(drive);
        var game = new ArtworkGame(DiscId.TryParse("SCUS-97399", out var id) ? id : throw new InvalidOperationException(), "Son of Fire");
        var result = DriveArtwork.Copy(TestDrive.At(drive), [game], cache, replaceExisting: false, null, CancellationToken.None);
        Assert.Equal([game], result.Plan.WithoutArt);
        Assert.False(Directory.Exists(Path.Combine(drive, "ART")));
    }

    private sealed class Inline(Action<ArtworkSendProgress> report) : IProgress<ArtworkSendProgress>
    {
        public void Report(ArtworkSendProgress value) => report(value);
    }
}
