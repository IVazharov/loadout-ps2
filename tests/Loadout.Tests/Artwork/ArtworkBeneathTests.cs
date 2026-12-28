using Loadout.Bay;
using Loadout.Core;
using Loadout.Drives;
using Loadout.Fakes;
using Loadout.Images;
using Loadout.Persistence;

namespace Loadout.Artwork;

/// <summary>
/// A picture the PS2 or a drive has and this PC doesn't, as every background somebody put there with another program: it is on this PC before the
/// person's own goes over it, by whichever way that goes, and back again after Take my picture away.
/// </summary>
public sealed class ArtworkBeneathTests : IDisposable
{
    private const string Back = "SLUS_202.97_BG.png", Cover = "SLUS_202.97_COV.png", Icon = "SLUS_202.97_ICO.png", Shot = "SLUS_202.97_SCR.png", Shot1 = "SLUS_202.97_SCR1.png";

    private static readonly BayFreeSpace Disk = new(TotalSectors: 0x04FFFFFF, FreeSectors: 0x04000000);
    private static readonly byte[] Mine = TinyImages.Png((200, 10, 10), (10, 200, 10), (10, 10, 200), (90, 9, 9));
    private static readonly byte[] Earlier = TinyImages.Png((200, 10, 10), (10, 200, 10), (10, 10, 200), (90, 9, 9), (1, 90, 7), (7, 1, 90));
    private static readonly byte[] Theirs = TinyImages.Png((70, 60, 50), (40, 30, 20), (10, 110, 120));
    private static readonly byte[] Other = TinyImages.Png((7, 6, 5), (4, 3, 2));
    private static readonly ArtworkGame Game = new(DiscId.TryParse("SLUS-20297", out var id) ? id : default, "Return to Castle Ravensworth");

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-beneath-").FullName;
    private readonly ArtworkCache _cache;

    public ArtworkBeneathTests()
    {
        _cache = new ArtworkCache(Path.Combine(_root, "artwork-cache"), Path.Combine(_root, "artwork-own"));
        Assert.Equal(4, new[] { Mine, Earlier, Theirs, Other }.Select(picture => picture.Length).Distinct().Count());
        Assert.All([Theirs, Other], picture => Assert.True(ArtworkImages.Inspect(picture).IsCacheable));
    }

    public void Dispose() => TempDirectory.Delete(_root);

    /// <summary>The ways an own picture goes over another one: the one picture after Use it, Send, an install, and the same on a drive.</summary>
    public enum Way
    {
        UseIt,
        Send,
        Install,
        UseItOnADrive,
        Copy,
        InstallOnADrive,
    }

    [Theory]
    [InlineData(Way.UseIt)]
    [InlineData(Way.Send)]
    [InlineData(Way.Install)]
    [InlineData(Way.UseItOnADrive)]
    [InlineData(Way.Copy)]
    [InlineData(Way.InstallOnADrive)]
    public async Task ItIsKeptFirstAndComesBack(Way way)
    {
        _cache.Own.Keep(Game.DiscId, OplArtKind.Background, Mine);
        using var there = new There(this, way, (Back, Theirs), (Icon, Other));
        await there.GoAsync();
        Assert.Equal(Mine, there.File(Back));
        Assert.Equal(Theirs, _cache.Downloaded(Game.DiscId, OplArtKind.Background)?.Content);

        // Only what an own picture goes over is read.
        Assert.Null(_cache.Downloaded(Game.DiscId, OplArtKind.Icon));

        _cache.Own.TakeAway(Game.DiscId, OplArtKind.Background);
        await there.GoAsync(takesAway: true);
        Assert.Equal((Theirs, Other), (there.File(Back), there.File(Icon)), Same);
    }

    // The disk of the PS2 can't read it, or another program holds it on the drive: it stays as it is, and the reason is told. Everything else goes.
    [Theory]
    [InlineData(Way.UseIt)]
    [InlineData(Way.Send)]
    [InlineData(Way.Install)]
    [InlineData(Way.UseItOnADrive)]
    [InlineData(Way.Copy)]
    [InlineData(Way.InstallOnADrive)]
    public async Task OneThatCantBeReadStays(Way way)
    {
        _cache.Own.Keep(Game.DiscId, OplArtKind.Background, Mine);
        _cache.Own.Keep(Game.DiscId, OplArtKind.Icon, Mine);
        using var there = new There(this, way, (Back, Theirs));
        string told;
        using (there.Unreadable(Back))
        {
            told = await there.GoAsync();
        }

        Assert.Equal(Theirs, there.File(Back));
        Assert.Null(_cache.Downloaded(Game.DiscId, OplArtKind.Background));
        Assert.Matches("The picture (the PS2|the drive) has couldn't be copied to this PC first, so it stays\\. .+", told);
        if (way is not (Way.UseIt or Way.UseItOnADrive))
        {
            Assert.Equal(Mine, there.File(Icon));
        }

        // Once it can be read, the next send takes it.
        await there.GoAsync();
        Assert.Equal((Mine, Theirs), (there.File(Back)!, _cache.Downloaded(Game.DiscId, OplArtKind.Background)!.Content), Same);
    }

    // An install that brings nothing else says so of the game, for a person: not that there is no artwork, nor the driver's or Windows' own words.
    [Theory]
    [InlineData(Way.Install, "Its artwork wasn't sent: The picture the PS2 has couldn't be copied to this PC first, so it stays.")]
    [InlineData(Way.InstallOnADrive, "Its artwork wasn't copied: The picture the drive has couldn't be copied to this PC first, so it stays.")]
    public async Task AnInstallSaysThatItStays(Way way, string why)
    {
        _cache.Own.Keep(Game.DiscId, OplArtKind.Background, Mine);
        using var there = new There(this, way, (Back, Theirs));
        using (there.Unreadable(Back))
        {
            await there.GoAsync();
        }

        Assert.Equal(why, there.Told);
        Assert.Equal(Theirs, there.File(Back));
    }

    // A read that the PS2's disk fails partway ends short with no error, and what it gave is no picture: that isn't taken for nothing to lose. It is read
    // once more, and where that ends short too the one there stays.
    [Theory]
    [InlineData(Way.UseIt, 0)]
    [InlineData(Way.UseIt, -4)]
    [InlineData(Way.Send, 20)]
    [InlineData(Way.Install, -20)]
    public async Task OneThatIsReadShortIsntTakenForNone(Way way, int at)
    {
        _cache.Own.Keep(Game.DiscId, OplArtKind.Background, Mine);
        using var there = new There(this, way, (Back, Theirs));
        at = at < 0 ? Theirs.Length + at : at;
        there.Bay!.FailReads(BayFolder.Art + "/" + Back, at);
        Assert.Contains("The picture the PS2 has couldn't be copied to this PC first, so it stays.", await there.GoAsync(), StringComparison.Ordinal);
        Assert.Equal((Theirs, null), (there.File(Back), _cache.Downloaded(Game.DiscId, OplArtKind.Background)?.Content), Same);

        there.Bay.FailReads(BayFolder.Art + "/" + Back, at, times: 1);
        await there.GoAsync();
        Assert.Equal((Mine, Theirs), (there.File(Back), _cache.Downloaded(Game.DiscId, OplArtKind.Background)?.Content), Same);
    }

    // The same for the window, which else says "None yet".
    [Fact]
    public async Task TheWindowReadsAShortOneAgain()
    {
        using var there = new There(this, Way.Send, (Back, Theirs));
        there.Bay!.FailReads(BayFolder.Art + "/" + Back, 20);
        Assert.NotNull(await there.FindAsync([OplArtKind.Background]));
        there.Bay.FailReads(BayFolder.Art + "/" + Back, 20, times: 1);
        Assert.Null(await there.FindAsync([OplArtKind.Background]));
        Assert.Equal(Theirs, _cache.Downloaded(Game.DiscId, OplArtKind.Background)?.Content);
    }

    // This PC's own disk is full, or the folder can't be written: the same.
    [Theory]
    [InlineData(Way.UseIt)]
    [InlineData(Way.UseItOnADrive)]
    public async Task OneThatCantBeKeptHereStays(Way way)
    {
        _cache.Own.Keep(Game.DiscId, OplArtKind.Background, Mine);
        using var there = new There(this, way, (Back, Theirs));
        var folder = Path.Combine(_cache.Root, Game.DiscId.OplFileStem);
        File.WriteAllText(folder, "A file where the folder should be.");
        Assert.Contains("couldn't be copied to this PC first, so it stays.", await there.GoAsync(), StringComparison.Ordinal);
        Assert.Matches("^The picture (the PS2|the drive) has couldn't be copied to this PC first, so it stays\\.$", there.Told);
        Assert.Equal(Theirs, there.File(Back));
        File.Delete(folder);
        await there.GoAsync();
        Assert.Equal(Mine, there.File(Back));
    }

    // A full disk of this PC is something a person can do something about: that is told, by its letter.
    [Fact]
    public async Task AFullPcIsTold()
    {
        _cache.Own.Keep(Game.DiscId, OplArtKind.Background, Mine);
        var plan = BayArtwork.Plan([Game], _cache, new Dictionary<string, long> { [Back] = Theirs.Length }, replaceExisting: false);
        var stays = await ArtworkBeneath.KeepAsync(plan, _cache, "the PS2", _ => throw new IOException("There is not enough space on the disk.", unchecked((int)0x80070070)));
        var told = Assert.Single(stays).Value.Told;
        Assert.Matches("^The picture the PS2 has couldn't be copied to this PC first, so it stays\\. There's no room on [A-Z]:\\.$", told);
    }

    // What came from here, told by its size as elsewhere, isn't kept as if it were somebody's: the one there now, and one replaced since.
    [Fact]
    public async Task WhatIsFromHereIsNotKept()
    {
        _cache.Own.Keep(Game.DiscId, OplArtKind.Background, Earlier);
        _cache.Own.Keep(Game.DiscId, OplArtKind.Background, Mine);
        _cache.Own.Keep(Game.DiscId, OplArtKind.Cover, Mine);
        using var there = new There(this, Way.Send, (Back, Earlier), (Cover, Mine));
        await there.GoAsync();
        Assert.Equal((Mine, Mine), (there.File(Back), there.File(Cover)), Same);
        Assert.All([OplArtKind.Background, OplArtKind.Cover], kind => Assert.Null(_cache.Downloaded(Game.DiscId, kind)));
        Assert.DoesNotContain(BayWire.CommandFileRead, there.Bay!.Commands);
    }

    // The downloaded one on this PC is no copy of theirs, whichever way the own one goes: both are kept, and theirs comes back. A PS2 whose Loadout Bay
    // gives no ID, and a drive.
    [Theory]
    [InlineData(Way.UseIt)]
    [InlineData(Way.Send)]
    [InlineData(Way.Install)]
    [InlineData(Way.UseItOnADrive)]
    [InlineData(Way.Copy)]
    [InlineData(Way.InstallOnADrive)]
    public async Task ItComesBackThoughThisPcHasTheDownloadedOne(Way way)
    {
        _cache.Store(Game.DiscId, OplArtKind.Background, Other);
        _cache.Own.Keep(Game.DiscId, OplArtKind.Background, Mine);
        using var there = new There(this, way, (Back, Theirs));
        await there.GoAsync();
        Assert.Equal((Mine, Other), (there.File(Back)!, _cache.Downloaded(Game.DiscId, OplArtKind.Background)!.Content), Same);
        _cache.Own.TakeAway(Game.DiscId, OplArtKind.Background);
        await there.GoAsync(takesAway: true);
        Assert.Equal(Theirs, there.File(Back));
    }

    // Where the downloaded one is what is there, it is on this PC already: nothing is read, and it comes back.
    [Fact]
    public async Task ADownloadedOneThatIsThereIsntReadAgain()
    {
        _cache.Store(Game.DiscId, OplArtKind.Background, Other);
        _cache.Own.Keep(Game.DiscId, OplArtKind.Background, Mine);
        using var there = new There(this, Way.Send, (Back, Other));
        await there.GoAsync();
        Assert.Equal(Mine, there.File(Back));
        Assert.DoesNotContain(BayWire.CommandFileRead, there.Bay!.Commands);
        _cache.Own.TakeAway(Game.DiscId, OplArtKind.Background);
        await there.GoAsync(takesAway: true);
        Assert.Equal(Other, there.File(Back));
    }

    // The first screenshot has two names: OPL reads _SCR, so that one is kept; an older set has _SCR1 alone.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheFirstScreenshotIsKeptByTheNameThatIsThere(bool both)
    {
        _cache.Own.Keep(Game.DiscId, OplArtKind.Screenshot1, Mine);
        using var there = new There(this, Way.Send, both ? [(Shot, Theirs), (Shot1, Other)] : [(Shot1, Theirs)]);
        await there.GoAsync();
        Assert.Equal((Mine, Mine), (there.File(Shot), there.File(Shot1)), Same);
        _cache.Own.TakeAway(Game.DiscId, OplArtKind.Screenshot1);
        await there.GoAsync(takesAway: true);
        Assert.Equal((Theirs, Theirs), (there.File(Shot), there.File(Shot1)), Same);
    }

    // A plain black background is somebody's choice, and one larger than OPL shows is theirs too: neither would be taken from the artwork website.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APlainOrALargeOneIsKeptToo(bool plain)
    {
        byte[] theirs = plain ? TinyImages.SolidPng(0, 0, 0) : [.. Theirs, .. new byte[ArtworkImages.MaxBytes]];
        Assert.False(ArtworkImages.Inspect(theirs).IsCacheable);
        _cache.Own.Keep(Game.DiscId, OplArtKind.Background, Mine);
        using var there = new There(this, Way.Send, (Back, theirs));
        await there.GoAsync();
        Assert.Equal((Mine, theirs), (there.File(Back), _cache.Downloaded(Game.DiscId, OplArtKind.Background)?.Content), Same);
        _cache.Own.TakeAway(Game.DiscId, OplArtKind.Background);
        await there.GoAsync(takesAway: true);
        Assert.True(theirs.AsSpan().SequenceEqual(there.File(Back)));
    }

    // A file that is no picture is none to lose: OPL shows nothing of it.
    [Fact]
    public async Task WhatIsNoPictureGivesWay()
    {
        _cache.Own.Keep(Game.DiscId, OplArtKind.Background, Mine);
        using var there = new There(this, Way.Send, (Back, [1, 2, 3]));
        await there.GoAsync();
        Assert.Equal(Mine, there.File(Back));
        Assert.Null(_cache.Downloaded(Game.DiscId, OplArtKind.Background));
    }

    // For the window: what the game has there of the kinds this PC lacks, a PNG before a JPG, which stays one.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheWindowFindsWhatIsThere(bool drive)
    {
        _cache.Own.Keep(Game.DiscId, OplArtKind.Cover, Mine);
        _cache.Own.TakeAway(Game.DiscId, OplArtKind.Cover);
        _cache.Own.Keep(Game.DiscId, OplArtKind.Icon, Mine);
        using var there = new There(this, drive ? Way.Copy : Way.Send, (Cover, Mine), (Icon, Mine), (Back, Theirs), ("SLUS_202.97_BG.jpg", TinyImages.Jpeg), ("SLUS_202.97_SCR2.jpg", TinyImages.Jpeg), (Shot1, Other));
        Assert.Null(await there.FindAsync(OplArtCatalog.Kinds));
        Assert.Equal(Theirs, _cache.Downloaded(Game.DiscId, OplArtKind.Background)?.Content);
        Assert.Equal(Other, _cache.Downloaded(Game.DiscId, OplArtKind.Screenshot1)?.Content);
        Assert.Equal((ArtworkFormat.Jpeg, TinyImages.Jpeg.Length), (_cache.Downloaded(Game.DiscId, OplArtKind.Screenshot2)?.Format, _cache.Downloaded(Game.DiscId, OplArtKind.Screenshot2)?.Content.Length));

        // One's own, there now or taken away here since, isn't somebody's.
        Assert.All([OplArtKind.Cover, OplArtKind.Icon], kind => Assert.Null(_cache.Downloaded(Game.DiscId, kind)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheWindowHearsThatOneCantBeRead(bool drive)
    {
        using var there = new There(this, drive ? Way.Copy : Way.Send, (Back, Theirs));
        using (there.Unreadable(Back))
        {
            Assert.NotEmpty(await there.FindAsync([OplArtKind.Background]) ?? string.Empty);
        }

        Assert.Null(await there.FindAsync([OplArtKind.Background]));
    }

    private static bool Same((byte[]? A, byte[]? B) one, (byte[]? A, byte[]? B) other) => Is(one.A, other.A) && Is(one.B, other.B);

    private static bool Is(byte[]? one, byte[]? other) => one is null ? other is null : other is not null && one.SequenceEqual(other);

    // A PS2 or a drive with these files in its ART folder, and the way an own picture goes there.
    private sealed class There : IDisposable
    {
        private readonly ArtworkBeneathTests _test;
        private readonly Way _way;
        private readonly string _drive;
        private int _installed;

        public There(ArtworkBeneathTests test, Way way, params (string Name, byte[] Content)[] files)
        {
            (_test, _way) = (test, way);
            _drive = Path.Combine(test._root, "drive");
            Directory.CreateDirectory(Path.Combine(_drive, "ART"));
            if (way is Way.UseIt or Way.Send or Way.Install)
            {
                Bay = new FakeLoadoutBay(disk: Disk);
            }

            foreach (var (name, content) in files)
            {
                if (Bay is null)
                {
                    System.IO.File.WriteAllBytes(OnDrive(name), content);
                }
                else
                {
                    Bay.Files[(BayFolder.Art, name)] = content;
                }
            }
        }

        public FakeLoadoutBay? Bay { get; }

        /// <summary>The reason as the news tells it, without the driver's or Windows' own words.</summary>
        public string? Told { get; private set; }

        public byte[]? File(string name) => Bay is not null ? Bay.Files.GetValueOrDefault((BayFolder.Art, name)) : System.IO.File.Exists(OnDrive(name)) ? System.IO.File.ReadAllBytes(OnDrive(name)) : null;

        public IDisposable Unreadable(string name)
        {
            if (Bay is null)
            {
                return new FileStream(OnDrive(name), FileMode.Open, FileAccess.Read, FileShare.None);
            }

            Bay.FileReadStatus = BayWire.StatusIo;
            return new Readable(Bay);
        }

        // What was told: the reasons, or an install's own line. Take my picture away sends by Send; an install doesn't take away.
        public async Task<string> GoAsync(bool takesAway = false)
        {
            var only = _way is Way.UseIt or Way.UseItOnADrive ? OplArtKind.Background : (OplArtKind?)null;
            if (_way is Way.Install or Way.InstallOnADrive && !takesAway)
            {
                var installed = Assert.Single(_way == Way.Install
                    ? (await BayQueueInstaller.RunAsync("127.0.0.1", [Image()], port: Bay!.Port, dataPort: Bay.DataPort, artwork: _test._cache)).Results
                    : await DriveInstaller.RunAsync(Target(), DriveSetup.For(Target(), DriveDevice.UsbPort, DriveLoader.Opl), [Image()], new InstallOptions(SendArtwork: true, MemoryCards: false, Check: false), artwork: _test._cache));
                Told = installed.ArtworkWhy;
                return installed.Message;
            }

            var result = Bay is not null
                ? await BayArtwork.SendAsync("127.0.0.1", [Game], _test._cache, only is not null && !takesAway, port: Bay.Port, only: only)
                : DriveArtwork.Copy(Target(), [Game], _test._cache, only is not null && !takesAway, null, CancellationToken.None, only);
            Told = result.Failed is [var first, ..] ? first.StaysFirst : null;
            return string.Join(" ", result.Failed.Select(failure => failure.Reason));
        }

        public Task<string?> FindAsync(IReadOnlyList<OplArtKind> kinds) => Bay is not null
            ? BayArtwork.ReadKindsAsync("127.0.0.1", Game.DiscId, kinds, _test._cache, Bay.Port)
            : Task.FromResult(DriveArtwork.ReadKinds(Target(), Game.DiscId, kinds, _test._cache));

        public void Dispose() => Bay?.Dispose();

        private string OnDrive(string name) => Path.Combine(_drive, "ART", name);

        private DriveTarget Target() => TestDrive.At(_drive);

        // Another image of the game each time, as a second install of the same is refused.
        private QueuePreviewItem Image()
        {
            if (Bay is not null)
            {
                Bay.Games = [];
            }

            foreach (var game in Directory.EnumerateFiles(_drive, "*.iso", SearchOption.AllDirectories).ToList())
            {
                System.IO.File.Delete(game);
            }

            var path = Path.Combine(_test._root, $"game {++_installed}.iso");
            System.IO.File.WriteAllBytes(path, new byte[2 * 2048]);
            return new QueuePreviewItem
            {
                SourceFile = path,
                DataFile = path,
                DiscId = "SLUS-20297",
                DetectedTitle = Game.Title,
                Layer0Sectors = 2,
                HdlDiscType = HdlDiscTypes.Ps2Dvd,
                Status = QueueItemStatus.Ready,
            };
        }

        private sealed class Readable(FakeLoadoutBay bay) : IDisposable
        {
            public void Dispose() => bay.FileReadStatus = 0;
        }
    }
}
