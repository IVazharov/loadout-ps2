using Loadout.Persistence;

namespace Loadout.Discs;

/// <summary>A disc copy goes on only from an image that is still there, and its map is only believed for what is on the disk.</summary>
public sealed class DiscCopyStartTests : IDisposable
{
    private const long Sectors = 200;
    private static readonly DiscIdentity Disc = new(Core.DiscId.TryParse("SLES-55002", out var id) ? id : null, Sectors, "0123456789abcdef");

    private readonly string _folder = Directory.CreateTempSubdirectory("loadout-start-").FullName;

    public void Dispose() => TempDirectory.Delete(_folder);

    [Theory]
    [InlineData(-1L)]
    [InlineData((Sectors * 2048) - 1)]
    public void ACopyWhoseImageIsGoneOrCutShortStartsAnew(long left)
    {
        var files = Copy("Game", read: Sectors, imageBytes: left);
        File.WriteAllText(files.Hashes, "Game.iso\nRedump: matches Game\n");
        File.WriteAllText(files.ChdPending, string.Empty);
        File.WriteAllText(files.ImagePending, DiscBackupFiles.ImageMadeMark);

        var listed = Assert.Single(DiscBackupLibrary.List(_folder));

        // The library: not copied, whatever the map and the hashes say.
        Assert.True(listed.ImageGone);
        Assert.Equal(0, listed.ReadSectors);
        Assert.Equal(DiscBackupResult.Incomplete, listed.Result);

        var (into, next) = DiscCopyStart.For(listed, isCd: false);
        Assert.Equal(DiscCopyNext.StartsAnew, next);
        Assert.Equal(files, into);
        var map = DiscCopyStart.Map(into, Disc, Sectors, next == DiscCopyNext.GoesOn, cleaned: false, []);
        Assert.Equal(Sectors, map.UntriedSectors);
        Assert.Equal(Sectors, DiscCopyMap.Load(files.Map).UntriedSectors);
        Assert.False(File.Exists(files.Hashes));
        Assert.False(File.Exists(files.ChdPending));
        Assert.False(File.Exists(files.ImagePending));
    }

    [Fact]
    public void ACdWhoseBinIsGoneIsKnownByItsCue()
    {
        var files = Copy("Game", read: Sectors, imageBytes: -1) with { IsCd = true };
        files.WriteCue(2);

        var listed = Assert.Single(DiscBackupLibrary.List(_folder));

        Assert.True(listed.Files.IsCd);
        Assert.True(listed.ImageGone);
        Assert.Equal(DiscBackupFormat.BinCue, listed.Format);
    }

    [Fact]
    public void ACueIsOnTheDiskOnceItIsWritten()
    {
        var flushed = new List<string>();
        DiskFlush.Flushed.Value = file => flushed.Add(Path.GetFileName(file));
        try
        {
            new DiscBackupFiles(_folder, "Game", IsCd: true).WriteCue(2);
        }
        finally
        {
            DiskFlush.Flushed.Value = null;
        }

        Assert.Equal(["Game.cue"], flushed);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ARenamedCdsCueKeepsItsMode(int mode)
    {
        var files = Copy("Game", read: Sectors, imageBytes: -1) with { IsCd = true };
        File.WriteAllBytes(files.Image, [1]);
        files.WriteCue(mode);

        Assert.Equal((files with { Name = "Redump" }).CueText(mode), File.ReadAllText(files.RenameTo("Redump").Cue));
    }

    [Fact]
    public void ACdWhoseCueCanNotBeWrittenKeepsItsOldNameWhole()
    {
        var files = Copy("Game", read: Sectors, imageBytes: -1) with { IsCd = true };
        File.WriteAllBytes(files.Image, [1]);
        files.WriteCue(2);
        var cue = File.ReadAllText(files.Cue);

        // A scanner has the cue open: it may be moved, but not written.
        using (File.Open(files.Cue, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        {
            Assert.ThrowsAny<IOException>(() => files.RenameTo("Redump"));
        }

        Assert.Equal(["Game.bin", "Game.cue", "Game.map"], Directory.EnumerateFiles(_folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal(cue, File.ReadAllText(files.Cue));
        Assert.Contains("\"Redump.bin\"", File.ReadAllText(files.RenameTo("Redump").Cue), StringComparison.Ordinal);
    }

    [Fact]
    public void AFailedReplaceSaysBothAreKeptOnlyWhileTheyAre()
    {
        var earlier = Copy("Game", read: Sectors, imageBytes: 1);
        var added = new DiscBackupFiles(_folder, "Game (2)");

        Assert.Equal("The earlier copy could not be replaced (in use), so both are kept.", DiscBackupReplaced.ReplaceFailed(earlier, added, recycleBin: true, "in use"));

        File.Delete(earlier.Image);
        Assert.Equal(
            "The earlier copy is in the Recycle Bin, but the new one could not take its name (in use), so it stays Game (2).",
            DiscBackupReplaced.ReplaceFailed(earlier, added, recycleBin: true, "in use"));
        Assert.Contains("deleted for good", DiscBackupReplaced.ReplaceFailed(earlier, added, recycleBin: false, "in use"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-1L)]
    [InlineData(0L)]
    public void ACopyThatNeverGotASectorStartsAgain(long left)
    {
        // Its map was saved, then its image could not be made or given its size: a FAT32 folder, a full drive.
        var files = Copy("Game", read: 0, imageBytes: left);
        var listed = DiscBackupLibrary.Read(files)!;
        Assert.False(listed.ImageGone);

        var (into, next) = DiscCopyStart.For(listed, isCd: false);

        Assert.Equal(DiscCopyNext.StartsAnew, next);
        Assert.Equal(Sectors, DiscCopyStart.Map(into, Disc, Sectors, goesOn: false, cleaned: false, []).UntriedSectors);
    }

    [Fact]
    public async Task ACopyStartedAnewReadsTheWholeDisc()
    {
        var files = Copy("Game", read: Sectors, imageBytes: -1);
        var (into, next) = DiscCopyStart.For(DiscBackupLibrary.Read(files)!, isCd: false);
        var clock = new FakeDiscClock();
        using var drive = new FakeDiscDrive(Sectors, clock);
        await using (var image = new FileStream(into.Image, FileMode.OpenOrCreate, FileAccess.ReadWrite))
        {
            var map = DiscCopyStart.Map(into, Disc, Sectors, next == DiscCopyNext.GoesOn, cleaned: false, []);
            Assert.Equal(DiscCopyOutcome.Complete, await new DiscCopier(drive, image, map, m => m.Save(into.Map), clock: clock).RunAsync(CancellationToken.None));
        }

        Assert.Equal(drive.Expected(0, (int)Sectors), File.ReadAllBytes(files.Image));
        Assert.False(DiscBackupLibrary.Read(files)!.ImageGone);
    }

    [Fact]
    public void ACopyWithItsImageGoesOnFromItsMap()
    {
        var files = Copy("Game", read: 150, imageBytes: Sectors * 2048);
        var listed = Assert.Single(DiscBackupLibrary.List(_folder));
        Assert.False(listed.ImageGone);
        Assert.Equal(150, listed.ReadSectors);

        var (into, next) = DiscCopyStart.For(listed, isCd: false);

        Assert.Equal(DiscCopyNext.GoesOn, next);
        Assert.Equal(150, DiscCopyStart.Map(into, Disc, Sectors, next == DiscCopyNext.GoesOn, cleaned: true, []).ReadSectors);

        // The image goes between the look and the copy: nothing is made again as zeros.
        File.Delete(files.Image);
        Assert.Equal(DiscCopyNext.TellsFirst, DiscCopyStart.For(listed, isCd: false).Next);
        Assert.Equal(DiscCopyNext.StartsAnew, DiscCopyStart.For(DiscBackupLibrary.Read(files)!, isCd: false).Next);
        Assert.Throws<IOException>(() => DiscCopyStart.Map(into, Disc, Sectors, next == DiscCopyNext.GoesOn, cleaned: false, []));
        Assert.False(File.Exists(files.Image));
        Assert.Throws<InvalidDataException>(() => DiscCopyStart.Map(into, Disc with { VolumeHash = "ffffffffffffffff" }, Sectors, goesOn: true, cleaned: false, []));
    }

    [Fact]
    public void ACdWhoseBinIsGoneStartsAnewAsACd()
    {
        var files = Copy("Game", read: Sectors, imageBytes: -1);

        var (into, next) = DiscCopyStart.For(DiscBackupLibrary.Read(files)!, isCd: true);

        Assert.Equal(DiscCopyNext.StartsAnew, next);
        Assert.Equal(files.Map, into.Map);
        Assert.EndsWith("Game.bin", into.Image, StringComparison.Ordinal);

        // Raw sectors take 2352 bytes each: an image as long as a DVD's is a cut CD's.
        File.WriteAllBytes(into.Image, new byte[Sectors * 2048]);
        Assert.False(into.HasWholeImage(Sectors));
        File.WriteAllBytes(into.Image, new byte[Sectors * 2352]);
        Assert.True(into.HasWholeImage(Sectors));
    }

    [Fact]
    public void ACopyWhoseImageIsGoneNeverStandsForOneThatIsThere()
    {
        var whole = Copy("Game", read: Sectors, imageBytes: Sectors * 2048);
        File.SetLastWriteTimeUtc(whole.Image, DateTime.UtcNow.AddDays(-2));
        Copy("Game (2)", read: Sectors, imageBytes: -1);

        Assert.Equal("Game", DiscBackupLibrary.FindSameDisc(DiscBackupLibrary.List(_folder), Disc)?.Files.Name);
    }

    [Fact]
    public async Task TheImageIsOnTheDiskBeforeEachMapThatClaimsItsSectors()
    {
        var path = Path.Combine(_folder, "Game.iso");
        var clock = new FakeDiscClock();
        using var drive = new FakeDiscDrive(20_000, clock);
        drive.Weak[9000] = 1;
        var order = new List<string>();
        DiskFlush.Flushed.Value = file => order.Add("flush " + Path.GetFileName(file));
        try
        {
            await using var image = new FileStream(path, FileMode.Create, FileAccess.ReadWrite);
            await new DiscCopier(drive, image, DiscCopyMap.New(20_000, "test"), _ => order.Add("map"), clock: clock).RunAsync(CancellationToken.None);
        }
        finally
        {
            DiskFlush.Flushed.Value = null;
        }

        Assert.True(order.Count >= 4, string.Join(", ", order));
        Assert.All(order.Chunk(2), pair => Assert.Equal(["flush Game.iso", "map"], pair));
    }

    [Fact]
    public void TheMapIsOnTheDiskBeforeItTakesTheOldOnesPlace()
    {
        var flushed = new List<string>();
        DiskFlush.Flushed.Value = file => flushed.Add(Path.GetFileName(file));
        try
        {
            DiscCopyMap.New(4, "test").Save(Path.Combine(_folder, "Game.map"));
        }
        finally
        {
            DiskFlush.Flushed.Value = null;
        }

        Assert.Equal(["Game.map.new"], flushed);
        Assert.Equal(4, DiscCopyMap.Load(Path.Combine(_folder, "Game.map")).Sectors);
    }

    [Fact]
    public void ARenameThatFailsHalfWayLeavesEveryFileItsOldName()
    {
        var files = Copy("Game", read: Sectors, imageBytes: Sectors * 2048);
        using (File.Open(files.Map, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.ThrowsAny<IOException>(() => files.RenameTo("Redump's name"));
        }

        Assert.True(File.Exists(files.Image));
        Assert.True(File.Exists(files.Map));
        Assert.DoesNotContain(Directory.EnumerateFiles(_folder), file => Path.GetFileName(file).StartsWith("Redump", StringComparison.Ordinal));
    }

    [Fact]
    public void AnImageTheChdReplacedGoesOnlyWhileItIsStillTheSame()
    {
        var files = Copy("Game", read: Sectors, imageBytes: Sectors * 2048);
        File.WriteAllBytes(files.Chd, [1]);
        var replaced = new DiscBackupReplaced(files);
        Assert.Equal([files.Image], replaced.Paths);
        Assert.True(replaced.MayGo());

        // The chd alone gone: the image is the only copy.
        File.Delete(files.Chd);
        Assert.False(replaced.MayGo());
        File.WriteAllBytes(files.Chd, [1]);

        // Back up again's Replace while the conversion waited: the old copy went, the new image took its name.
        File.Delete(files.Chd);
        File.WriteAllBytes(files.Image, new byte[Sectors * 2048]);
        File.SetLastWriteTimeUtc(files.Image, DateTime.UtcNow.AddMinutes(1));
        Assert.False(replaced.MayGo());

        // Also once the new image has its own chd.
        File.WriteAllBytes(files.Chd, [1]);
        Assert.False(replaced.MayGo());
    }

    [Theory]
    [InlineData(0, 2_295_104, true)]
    [InlineData(0, 2_295_105, false)]
    [InlineData(1, 2_295_105, true)]
    [InlineData(2, 100, false)]
    public void ADvdOfUnknownLayersIsFollowedOnlyWhenOneLayerHoldsIt(int layers, long sectors, bool follows)
    {
        var item = DiscBackupInstall.FollowingCopy(new DiscBackupFiles(_folder, "Game"), "Game", Disc.DiscId!.Value, DiscMedia.Dvd, sectors, layers);

        Assert.Equal(follows, item is not null);
        Assert.NotNull(DiscBackupInstall.FollowingCopy(new DiscBackupFiles(_folder, "Game", IsCd: true), "Game", Disc.DiscId!.Value, DiscMedia.Cd, 300_000, 0));
    }

    // A copy with its map; its image of this many bytes, or none for -1.
    private DiscBackupFiles Copy(string name, long read, long imageBytes)
    {
        var files = new DiscBackupFiles(_folder, name);
        var map = DiscCopyMap.New(Sectors, Disc.Format());
        if (read > 0)
        {
            map.Mark(0, read, DiscSectorState.ReadNormally);
        }

        map.Save(files.Map);
        if (imageBytes >= 0)
        {
            File.WriteAllBytes(files.Image, new byte[imageBytes]);
        }

        return files;
    }
}
