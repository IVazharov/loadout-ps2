using Loadout.Bay;
using Loadout.Core;
using Loadout.Images;
using Loadout.Persistence;

namespace Loadout.Drives;

public class DriveGameNamesTests
{
    private static readonly DiscId Bionicle = DiscId.TryParse("SLUS-20818", out var id) ? id : throw new InvalidOperationException();

    [Theory]
    [InlineData(DriveLoader.Opl)]
    [InlineData(DriveLoader.Both)]
    public void OplAndBothNameAGameTheOplWay(DriveLoader loader) =>
        Assert.Equal("SLUS_208.18.Bionicle.iso", DriveGameNames.FileName(loader, Bionicle, "Bionicle", "Bionicle (USA)"));

    [Fact]
    public void NhddlNamesAGameByItsRedumpNameElseItsTitle()
    {
        Assert.Equal("Bionicle (USA).iso", DriveGameNames.FileName(DriveLoader.Nhddl, Bionicle, "Bionicle", "Bionicle (USA)"));
        Assert.Equal("Bionicle.iso", DriveGameNames.FileName(DriveLoader.Nhddl, Bionicle, "Bionicle", null));
        Assert.Equal("SLUS_208.18.iso", DriveGameNames.FileName(DriveLoader.Nhddl, Bionicle, "???", null));
    }

    [Theory]
    [InlineData("Star Wars: Episode I / Racer?", "Star Wars Episode I Racer")]
    [InlineData("  ...Tony Hawk's \"Underground\"  ", "Tony Hawk's Underground")]
    [InlineData("A<B>C|D*E", "A B C D E")]
    [InlineData("Tab\there", "Tab here")]
    [InlineData("Ends with dots...", "Ends with dots")]
    public void NamesKeepOnlyWhatFat32AndExFatAllow(string title, string expected) => Assert.Equal(expected, DriveGameNames.Safe(title, 160));

    [Fact]
    public void AZsoIsNamedTheOplWay() =>
        Assert.Equal("SLUS_208.18.Bionicle.zso", DriveGameNames.ZsoFileName(Bionicle, "Bionicle"));

    [Fact]
    public void ALongTitleIsCutTo160Characters()
    {
        var name = DriveGameNames.FileName(DriveLoader.Opl, Bionicle, new string('x', 300), null);
        Assert.Equal("SLUS_208.18.".Length + 160 + ".iso".Length, name.Length);
    }

    [Theory]
    [InlineData(MediaKind.Cd, "CD")]
    [InlineData(MediaKind.CdMultiTrack, "CD")]
    [InlineData(MediaKind.Dvd5, "DVD")]
    [InlineData(MediaKind.Dvd9, "DVD")]
    public void CdsGoInCdAndTheRestInDvd(MediaKind media, string folder) => Assert.Equal(folder, DriveGameNames.FolderOf(media));

    [Fact]
    public void OnlyFat32StopsAtFourGigabytes()
    {
        Assert.False(DriveGameNames.TooLargeFor("FAT32", uint.MaxValue));
        Assert.True(DriveGameNames.TooLargeFor("FAT32", 1L << 32));
        Assert.False(DriveGameNames.TooLargeFor("exFAT", 8L << 30));
    }
}

public sealed class DriveInstallerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("loadout-drive-install-").FullName;

    private string Images => Path.Combine(_root, "images");

    private string DriveRoot => Path.Combine(_root, "drive");

    public DriveInstallerTests()
    {
        Directory.CreateDirectory(Images);
        Directory.CreateDirectory(DriveRoot);
    }

    public void Dispose() => TempDirectory.Delete(_root);

    private DriveTarget Drive(string fileSystem = "exFAT", long free = 8L << 30) =>
        new(DriveRoot, "STICK", fileSystem, 16L << 30, free, 1, DriveKind.Simulated);

    private static DriveSetup Setup(DriveTarget drive, DriveDevice device = DriveDevice.UsbPort, DriveLoader loader = DriveLoader.Opl) =>
        DriveSetup.For(drive, device, loader);

    private static readonly InstallOptions Plain = new(SendArtwork: false, MemoryCards: false, Check: true);

    [Fact]
    public async Task AGameIsWrittenInOneRunUnderItsOplNameAndChecked()
    {
        var item = Image("SLUS-20043", "Moon Wars", 300, MediaKind.Cd);
        var drive = Drive();
        var reports = new List<BayQueueProgress>();

        var results = await DriveInstaller.RunAsync(drive, Setup(drive), [item], Plain, progress: new SynchronousProgress<BayQueueProgress>(reports.Add));

        var result = Assert.Single(results);
        Assert.Equal(BayInstallOutcome.Installed, result.Outcome);
        Assert.Equal(Path.Combine("CD", "SLUS_200.43.Moon Wars.iso"), result.PartitionName);
        Assert.Contains("and checked", result.Message, StringComparison.Ordinal);
        var written = Path.Combine(DriveRoot, "CD", "SLUS_200.43.Moon Wars.iso");
        Assert.Equal(File.ReadAllBytes(item.DataFile!), File.ReadAllBytes(written));
        Assert.Empty(Directory.EnumerateFiles(DriveRoot, "*.part", SearchOption.AllDirectories));
        Assert.Contains(reports, step => !step.Status.Checking && step.Status.WrittenBytes == (ulong)item.InstallBytes);
        Assert.Contains(reports, step => step.Status.Checking && step.Status.CheckedBytes == (ulong)item.InstallBytes);
    }

    // A virus scanner looks at the game just written: a finished install isn't thrown away for that at its last step.
    [Fact]
    public async Task AGameBeingLookedAtGetsItsNameOnceThatIsDone()
    {
        var item = Image("SLUS-20043", "Moon Wars", 300, MediaKind.Cd);
        var drive = Drive();
        Task? done = null;

        var results = await DriveInstaller.RunAsync(drive, Setup(drive), [item], Plain, progress: new SynchronousProgress<BayQueueProgress>(step =>
        {
            if (done is null && step.Status.Checking && step.Status.CheckedBytes == (ulong)item.InstallBytes)
            {
                done = Loadout.Persistence.PutInPlaceTests.Hold(Assert.Single(Directory.GetFiles(DriveRoot, "*.part", SearchOption.AllDirectories)));
            }
        }));

        Assert.NotNull(done);
        await done;
        var result = Assert.Single(results);
        Assert.True(result.Outcome == BayInstallOutcome.Installed, result.Message);
        Assert.Equal(File.ReadAllBytes(item.DataFile!), File.ReadAllBytes(Path.Combine(DriveRoot, "CD", "SLUS_200.43.Moon Wars.iso")));
    }

    [Fact]
    public async Task ArtworkCutShortNeverTakesItsName()
    {
        var item = Image("SLUS-20818", "Bionicle", 200, MediaKind.Dvd5);
        var drive = Drive();
        var cache = new Loadout.Artwork.ArtworkCache(Path.Combine(_root, "cache"));
        Assert.True(Loadout.Core.DiscId.TryParse("SLUS-20818", out var id));
        cache.Store(id, Loadout.Artwork.OplArtKind.Cover, TinyImages.Png((8, 8, 8), (9, 9, 9)));
        var cover = Path.Combine(DriveRoot, "ART", "SLUS_208.18_COV.png");
        Directory.CreateDirectory(Path.GetDirectoryName(cover)!);
        IReadOnlyList<BayQueueResult> results;
        using (File.Open(cover + ".part", FileMode.Create, FileAccess.Write, FileShare.None))
        {
            results = await DriveInstaller.RunAsync(drive, Setup(drive), [item], Plain, artwork: cache);
        }

        Assert.True(Assert.Single(results).ArtworkMissing);
        Assert.False(File.Exists(cover));
    }

    [Fact]
    public async Task ACopyThatBreaksUnderItsInstallEndsItAsCancelledAndLeavesNothing()
    {
        // The feed breaks a moment before the install's own token is cancelled.
        var item = Image("SLUS-20818", "Bionicle", 200, MediaKind.Dvd5);
        var drive = Drive();
        using var feed = new Loadout.Discs.DiscCopyFeed(200, 100);
        feed.Break();

        var results = await DriveInstaller.RunAsync(drive, Setup(drive), [item], Plain, open: _ => new Loadout.Discs.DiscCopyFeedStream(feed, item.DataFile!, 2048));

        Assert.Equal(BayInstallOutcome.Cancelled, Assert.Single(results).Outcome);
        Assert.Empty(Directory.EnumerateFiles(DriveRoot, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task ADvdForNhddlIsNamedByItsTitleWithoutARedumpMatch()
    {
        var item = Image("SLUS-20818", "Bionicle", 200, MediaKind.Dvd5);
        var drive = Drive();

        var results = await DriveInstaller.RunAsync(drive, Setup(drive, loader: DriveLoader.Nhddl), [item], Plain);

        Assert.Equal(Path.Combine("DVD", "Bionicle.iso"), Assert.Single(results).PartitionName);
        Assert.True(File.Exists(Path.Combine(DriveRoot, "DVD", "Bionicle.iso")));
    }

    [Fact]
    public async Task ACdForNhddlTakesTheNameRedumpGivesABinOfItsSectors()
    {
        // Redump lists the raw .bin: 1000 sectors of 2352 bytes; the iso on the drive holds 1000 of 2048.
        var item = Image("SLES-50219", "Hoops", 1000, MediaKind.Cd);
        var drive = Drive();
        var redump = Loadout.Discs.RedumpDatTests.Parse(Loadout.Discs.RedumpDatTests.Fixture);

        var results = await DriveInstaller.RunAsync(drive, Setup(drive, loader: DriveLoader.Nhddl), [item], Plain, redump: redump);

        Assert.Equal(Path.Combine("CD", "Hoops (Europe) (En,Fr).iso"), Assert.Single(results).PartitionName);
    }

    [Fact]
    public async Task ACdOfASizeRedumpDoesNotListKeepsItsTitleForNhddl()
    {
        var item = Image("SLES-50219", "Hoops", 999, MediaKind.Cd);
        var drive = Drive();
        var redump = Loadout.Discs.RedumpDatTests.Parse(Loadout.Discs.RedumpDatTests.Fixture);

        var results = await DriveInstaller.RunAsync(drive, Setup(drive, loader: DriveLoader.Nhddl), [item], Plain, redump: redump);

        Assert.Equal(Path.Combine("CD", "Hoops.iso"), Assert.Single(results).PartitionName);
    }

    [Theory]
    [InlineData(2_048_000L, true, 2_352_000L)]
    [InlineData(8192L, false, 8192L)]
    public void RedumpListsACdByItsRawSectors(long iso, bool cd, long expected) =>
        Assert.Equal(expected, DriveGameNames.RedumpBytes(iso, cd));

    [Fact]
    public async Task AGameAlreadyOnTheDriveIsLeftAlone()
    {
        Directory.CreateDirectory(Path.Combine(DriveRoot, "DVD"));
        File.WriteAllBytes(Path.Combine(DriveRoot, "DVD", "SLUS_208.18.Old copy.iso"), new byte[2048]);
        var item = Image("SLUS-20818", "Bionicle", 100, MediaKind.Dvd5);
        var drive = Drive();

        var result = Assert.Single(await DriveInstaller.RunAsync(drive, Setup(drive), [item], Plain));

        Assert.Equal(BayInstallOutcome.AlreadyOnPs2, result.Outcome);
        Assert.Equal("Bionicle is already on STICK (test folder).", result.Message);
        Assert.Single(Directory.EnumerateFiles(Path.Combine(DriveRoot, "DVD")));
    }

    [Fact]
    public async Task FatThirtyTwoRefusesAGameOverFourGigabytesBeforeReadingIt()
    {
        var item = Image("SLUS-20818", "Big Game", 1, MediaKind.Dvd9) with { Layer0Sectors = 2_200_000 };
        var drive = Drive("FAT32", free: 16L << 30);

        var result = Assert.Single(await DriveInstaller.RunAsync(drive, Setup(drive), [item], Plain));

        Assert.Equal(BayInstallOutcome.TooLargeForFileSystem, result.Outcome);
        Assert.Contains("FAT32, which holds files up to 4 GB", result.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(DriveRoot, "DVD")));
    }

    [Fact]
    public async Task AGameThatDoesNotFitIsNotStarted()
    {
        var item = Image("SLUS-20818", "Bionicle", 100, MediaKind.Dvd5);
        var drive = Drive(free: 1L << 20);

        var result = Assert.Single(await DriveInstaller.RunAsync(drive, Setup(drive), [item], Plain));

        Assert.Equal(BayInstallOutcome.DoesNotFit, result.Outcome);
        Assert.False(Directory.Exists(Path.Combine(DriveRoot, "DVD")));
    }

    [Fact]
    public async Task AMemoryCardIsMadeAndNamedInTheGamesSettings()
    {
        var item = Image("SLUS-20043", "Moon Wars", 50, MediaKind.Cd);
        var drive = Drive();
        var options = Plain with { MemoryCards = true, MemoryCardSize = 8 };

        var result = Assert.Single(await DriveInstaller.RunAsync(drive, Setup(drive), [item], options));

        Assert.Equal(BayInstallOutcome.Installed, result.Outcome);
        Assert.Equal(8L << 20, new FileInfo(Path.Combine(DriveRoot, "VMC", "SLUS_200.43_0.bin")).Length);
        Assert.Equal("$VMC_0=SLUS_200.43_0\r\n", File.ReadAllText(Path.Combine(DriveRoot, "CFG", "SLUS_200.43.cfg")));
        Assert.Contains("VMC\\SLUS_200.43_0.bin (8 MB)", result.Message, StringComparison.Ordinal);
        Assert.Null(result.CardLeftOut);
    }

    // Its row and the line under "Installed 1 game" say so, as for a game on the PS2.
    [Fact]
    public async Task AGameWhoseCardCouldntBeMadeSaysSo()
    {
        Directory.CreateDirectory(DriveRoot);
        File.WriteAllBytes(Path.Combine(DriveRoot, "VMC"), [1]);
        var drive = Drive();

        var result = Assert.Single(await DriveInstaller.RunAsync(drive, Setup(drive), [Image("SLUS-20043", "Moon Wars", 50, MediaKind.Cd)], Plain with { MemoryCards = true, MemoryCardSize = 8 }));

        Assert.Equal(BayInstallOutcome.Installed, result.Outcome);
        Assert.StartsWith("Its memory card could not be made: ", result.CardLeftOut!.Row, StringComparison.Ordinal);
        Assert.EndsWith(" " + result.CardLeftOut!.Row, result.Message, StringComparison.Ordinal);
        Assert.Equal((InstallCardWhy.Other, InstallCardHas.None), (result.CardLeftOut.Why, result.CardLeftOut.Has));
    }

    [Fact]
    public async Task ACardAlreadyThereKeepsItsSaves()
    {
        Directory.CreateDirectory(Path.Combine(DriveRoot, "VMC"));
        var saves = Enumerable.Repeat((byte)7, 1024).ToArray();
        File.WriteAllBytes(Path.Combine(DriveRoot, "VMC", "SLUS_200.43_0.bin"), saves);
        var item = Image("SLUS-20043", "Moon Wars", 50, MediaKind.Cd);
        var drive = Drive();

        await DriveInstaller.RunAsync(drive, Setup(drive), [item], Plain with { MemoryCards = true });

        Assert.Equal(saves, File.ReadAllBytes(Path.Combine(DriveRoot, "VMC", "SLUS_200.43_0.bin")));
        Assert.Equal("$VMC_0=SLUS_200.43_0\r\n", File.ReadAllText(Path.Combine(DriveRoot, "CFG", "SLUS_200.43.cfg")));
    }

    [Fact]
    public async Task NhddlNamesTheCardInItsOwnSettingsFile()
    {
        var item = Image("SLUS-20818", "Bionicle", 50, MediaKind.Dvd5);
        var drive = Drive();

        var result = Assert.Single(await DriveInstaller.RunAsync(drive, Setup(drive, loader: DriveLoader.Nhddl), [item], Plain with { MemoryCards = true }));

        Assert.Equal(BayInstallOutcome.Installed, result.Outcome);
        Assert.Equal(8L << 20, new FileInfo(Path.Combine(DriveRoot, "VMC", "SLUS_208.18_0.bin")).Length);
        Assert.Equal("mc0: /VMC/SLUS_208.18_0.bin\n", File.ReadAllText(Path.Combine(DriveRoot, "nhddl", "Bionicle.yaml")));
        Assert.False(Directory.Exists(Path.Combine(DriveRoot, "CFG")));
        Assert.Contains("VMC\\SLUS_208.18_0.bin (8 MB)", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BothLoadersNameTheSameCard()
    {
        var item = Image("SLUS-20818", "Bionicle", 50, MediaKind.Dvd5);
        var drive = Drive();

        await DriveInstaller.RunAsync(drive, Setup(drive, loader: DriveLoader.Both), [item], Plain with { MemoryCards = true });

        Assert.Single(Directory.GetFiles(Path.Combine(DriveRoot, "VMC")));
        Assert.Equal("$VMC_0=SLUS_208.18_0\r\n", File.ReadAllText(Path.Combine(DriveRoot, "CFG", "SLUS_208.18.cfg")));
        Assert.Equal("mc0: /VMC/SLUS_208.18_0.bin\n", File.ReadAllText(Path.Combine(DriveRoot, "nhddl", "SLUS_208.18.Bionicle.yaml")));
    }

    [Fact]
    public async Task NhddlTakesTheCardOplsSettingsAlreadyName()
    {
        Directory.CreateDirectory(Path.Combine(DriveRoot, "CFG"));
        File.WriteAllText(Path.Combine(DriveRoot, "CFG", "SLUS_208.18.cfg"), "$VMC_0=Shared\r\n");
        var item = Image("SLUS-20818", "Bionicle", 50, MediaKind.Dvd5);
        var drive = Drive();

        await DriveInstaller.RunAsync(drive, Setup(drive, loader: DriveLoader.Both), [item], Plain with { MemoryCards = true });

        Assert.Equal("$VMC_0=Shared\r\n", File.ReadAllText(Path.Combine(DriveRoot, "CFG", "SLUS_208.18.cfg")));
        Assert.True(File.Exists(Path.Combine(DriveRoot, "VMC", "Shared.bin")));
        Assert.Equal("mc0: /VMC/Shared.bin\n", File.ReadAllText(Path.Combine(DriveRoot, "nhddl", "SLUS_208.18.Bionicle.yaml")));
    }

    [Fact]
    public async Task NhddlSettingsKeepTheirLinesAndGainTheCard()
    {
        Directory.CreateDirectory(Path.Combine(DriveRoot, "nhddl"));
        File.WriteAllText(Path.Combine(DriveRoot, "nhddl", "Bionicle.yaml"), "# modes\r\ngc: 2\r\n$dbc:");
        var item = Image("SLUS-20818", "Bionicle", 50, MediaKind.Dvd5);
        var drive = Drive();

        await DriveInstaller.RunAsync(drive, Setup(drive, loader: DriveLoader.Nhddl), [item], Plain with { MemoryCards = true });

        Assert.Equal("# modes\r\ngc: 2\r\n$dbc:\nmc0: /VMC/SLUS_208.18_0.bin\n", File.ReadAllText(Path.Combine(DriveRoot, "nhddl", "Bionicle.yaml")));
    }

    [Fact]
    public async Task NhddlSettingsThatNameACardAreLeftAlone()
    {
        Directory.CreateDirectory(Path.Combine(DriveRoot, "nhddl"));
        const string Own = "$mc0: /cards/mine.bin # off for now\n";
        File.WriteAllText(Path.Combine(DriveRoot, "nhddl", "Bionicle.yaml"), Own);
        var item = Image("SLUS-20818", "Bionicle", 50, MediaKind.Dvd5);
        var drive = Drive();

        var result = Assert.Single(await DriveInstaller.RunAsync(drive, Setup(drive, loader: DriveLoader.Nhddl), [item], Plain with { MemoryCards = true }));

        Assert.Equal(Own, File.ReadAllText(Path.Combine(DriveRoot, "nhddl", "Bionicle.yaml")));
        Assert.False(Directory.Exists(Path.Combine(DriveRoot, "VMC")));
        Assert.Contains("NHDDL settings already name memory card /cards/mine.bin", result.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("mc0: /VMC/a.bin", "/VMC/a.bin")]
    [InlineData("gc: 2\r\n$mc0:/VMC/b.bin # off\r\n", "/VMC/b.bin")]
    [InlineData("# mc0: /VMC/c.bin\nmc1: /VMC/d.bin\n", null)]
    [InlineData("", null)]
    public void NhddlsCardLineIsReadOnOrOff(string text, string? card) => Assert.Equal(card, NhddlGameSettings.MemoryCard(text));

    [Fact]
    public void NhddlSettingsAreNamedAfterTheGameFile() =>
        Assert.Equal("SLUS_208.18.Bionicle.yaml", NhddlGameSettings.FileName("SLUS_208.18.Bionicle.iso"));

    [Fact]
    public async Task AMemoryCardDeviceGetsNoCard()
    {
        var item = Image("SLUS-20043", "Moon Wars", 50, MediaKind.Cd);
        var drive = Drive();

        var result = Assert.Single(await DriveInstaller.RunAsync(drive, Setup(drive, DriveDevice.Mmce), [item], Plain with { MemoryCards = true }));

        Assert.Equal(BayInstallOutcome.Installed, result.Outcome);
        Assert.False(Directory.Exists(Path.Combine(DriveRoot, "VMC")));
        Assert.Contains("the memory card device keeps one for each game itself", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnImageThatEndsEarlyLeavesNothingBehind()
    {
        var item = Image("SLUS-20043", "Moon Wars", 10, MediaKind.Cd) with { Layer0Sectors = 20 };
        var drive = Drive();

        var result = Assert.Single(await DriveInstaller.RunAsync(drive, Setup(drive), [item], Plain));

        Assert.Equal(BayInstallOutcome.Failed, result.Outcome);
        Assert.Contains("ended before all of it was read", result.Message, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFiles(DriveRoot, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task ACancelledRunStartsNothing()
    {
        var first = Image("SLUS-20043", "Moon Wars", 10, MediaKind.Cd);
        var second = Image("SLUS-20818", "Bionicle", 10, MediaKind.Dvd5);
        var drive = Drive();
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();

        var results = await DriveInstaller.RunAsync(drive, Setup(drive), [first, second], Plain, cancellationToken: cancel.Token);

        Assert.All(results, result => Assert.Equal(BayInstallOutcome.NotRun, result.Outcome));
        Assert.Empty(Directory.EnumerateFiles(DriveRoot, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task TwoGamesGoOneAfterTheOther()
    {
        var first = Image("SLUS-20043", "Moon Wars", 30, MediaKind.Cd);
        var second = Image("SLUS-20818", "Bionicle", 40, MediaKind.Dvd5);
        var drive = Drive();
        var finished = new List<BayQueueResult>();

        var results = await DriveInstaller.RunAsync(drive, Setup(drive, loader: DriveLoader.Both), [first, second], Plain, finished: new SynchronousProgress<BayQueueResult>(finished.Add));

        Assert.All(results, result => Assert.Equal(BayInstallOutcome.Installed, result.Outcome));
        Assert.Equal(2, finished.Count);
        Assert.True(File.Exists(Path.Combine(DriveRoot, "CD", "SLUS_200.43.Moon Wars.iso")));
        Assert.True(File.Exists(Path.Combine(DriveRoot, "DVD", "SLUS_208.18.Bionicle.iso")));
        Assert.Equal(["SLUS-20043", "SLUS-20818"], DriveGameScanner.Scan(DriveRoot).Select(game => game.DiscId).Order(StringComparer.Ordinal));
    }

    // A headerless image of random sectors, queued as Ready.
    private QueuePreviewItem Image(string discId, string title, int sectors, MediaKind media)
    {
        var path = Path.Combine(Images, discId + ".iso");
        var bytes = new byte[sectors * 2048];
        new Random(sectors).NextBytes(bytes);
        File.WriteAllBytes(path, bytes);
        return new QueuePreviewItem
        {
            SourceFile = path,
            DataFile = path,
            DiscId = discId,
            DetectedTitle = title,
            Layer0Sectors = (uint)sectors,
            Media = media,
            HdlDiscType = media is MediaKind.Cd ? HdlDiscTypes.Ps2Cd : HdlDiscTypes.Ps2Dvd,
            Status = QueueItemStatus.Ready,
        };
    }

    private sealed class SynchronousProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
