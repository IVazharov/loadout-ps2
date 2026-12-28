using Loadout.Bay;
using Loadout.Core;
using Loadout.Drives;
using Loadout.Fakes;
using Loadout.Images;

namespace Loadout.Artwork;

/// <summary>
/// Two PS2s that each have a picture of somebody's own for one game: what goes over the one of the first is no copy of the second's, so each is on this
/// PC before the person's own goes over it, and each PS2 gets its own back. Two drives the same.
/// </summary>
public sealed class ArtworkOfEachPs2Tests : IDisposable
{
    private const string Back = "SLUS_202.97_BG.png", Cover = "SLUS_202.97_COV.png";

    private static readonly byte[] Mine = TinyImages.Png((200, 10, 10), (10, 200, 10), (10, 10, 200), (90, 9, 9));
    private static readonly byte[] Livings = TinyImages.Png((70, 60, 50), (40, 30, 20), (10, 110, 120));
    private static readonly byte[] Bedrooms = TinyImages.Png((7, 6, 5), (4, 3, 2));
    private static readonly byte[] FromTheWebsite = TinyImages.Png((1, 2, 3), (4, 5, 6), (7, 8, 9), (10, 11, 12), (13, 14, 15), (200, 100, 50));
    private static readonly ArtworkGame Game = new(DiscId.TryParse("SLUS-20297", out var id) ? id : default, "Return to Castle Ravensworth");

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-each-ps2-").FullName;
    private readonly ArtworkCache _cache;
    private readonly FakeLoadoutBay _living = new(disk: new BayFreeSpace(TotalSectors: 0x04FFFFFF, FreeSectors: 0x04000000));
    private readonly FakeLoadoutBay _bedroom = new(disk: new BayFreeSpace(TotalSectors: 0x04FFFFFF, FreeSectors: 0x04000000));

    public ArtworkOfEachPs2Tests()
    {
        _cache = new ArtworkCache(Path.Combine(_root, "artwork-cache"), Path.Combine(_root, "artwork-own"));
        _bedroom.ConsoleInfo = _bedroom.ConsoleInfo.Replace("console_id=0123456789ABCDEF", "console_id=FEDCBA9876543210", StringComparison.Ordinal);
        Assert.Equal(4, new[] { Mine, Livings, Bedrooms, FromTheWebsite }.Select(picture => picture.Length).Distinct().Count());
    }

    public void Dispose()
    {
        _living.Dispose();
        _bedroom.Dispose();
        TempDirectory.Delete(_root);
    }

    // Use it, Send to PS2 and an install go over what is there; Take my picture away brings each PS2's own back.
    [Theory]
    [InlineData("Use it")]
    [InlineData("Send")]
    [InlineData("an install")]
    public async Task EachPs2GetsItsOwnBack(string way)
    {
        _living.Files[(BayFolder.Art, Back)] = Livings;
        _bedroom.Files[(BayFolder.Art, Back)] = Bedrooms;
        _cache.Own.Keep(Game.DiscId, OplArtKind.Background, Mine);
        await GoAsync(_living, way);
        await GoAsync(_bedroom, way);
        Assert.Equal(Mine, _living.Files[(BayFolder.Art, Back)]);
        Assert.Equal(Mine, _bedroom.Files[(BayFolder.Art, Back)]);

        _cache.Own.TakeAway(Game.DiscId, OplArtKind.Background);
        await GoAsync(_living, "Send");
        await GoAsync(_bedroom, "Send");
        Assert.Equal(Livings, _living.Files[(BayFolder.Art, Back)]);
        Assert.Equal(Bedrooms, _bedroom.Files[(BayFolder.Art, Back)]);
    }

    // A Connect copies the cover that this PC lacks, and what a Loadout before several PS2s kept lies in the same place: that is Living room's, and no copy
    // of Bedroom's. Nor is one from the website.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACoverOfTheOtherOneOrOfTheWebsiteIsNoCopy(bool ofLiving)
    {
        _bedroom.Files[(BayFolder.Art, Cover)] = Bedrooms;
        if (ofLiving)
        {
            _living.Files[(BayFolder.Art, Cover)] = Livings;
            Assert.Equal(1, await BayArtwork.ReadCoversAsync("127.0.0.1", [Game.DiscId], _cache, port: _living.Port));
        }
        else
        {
            _cache.Store(Game.DiscId, OplArtKind.Cover, FromTheWebsite);
        }

        _cache.Own.Keep(Game.DiscId, OplArtKind.Cover, Mine);
        await GoAsync(_bedroom, "Send");
        Assert.Equal(Mine, _bedroom.Files[(BayFolder.Art, Cover)]);
        _cache.Own.TakeAway(Game.DiscId, OplArtKind.Cover);
        await GoAsync(_bedroom, "Send");
        Assert.Equal(Bedrooms, _bedroom.Files[(BayFolder.Art, Cover)]);

        // This PC's own picture of the game is as it was.
        Assert.Equal(ofLiving ? Livings : FromTheWebsite, _cache.Downloaded(Game.DiscId, OplArtKind.Cover)!.Content);
    }

    // What was kept before Loadout knew the PS2 by its ID goes back where that PS2 has nothing kept by it.
    [Fact]
    public async Task WhatWasKeptWithoutAKeyGoesBackToo()
    {
        _living.Files[(BayFolder.Art, Back)] = Livings;
        _cache.Own.Keep(Game.DiscId, OplArtKind.Background, Mine);
        await BayArtwork.SendAsync("127.0.0.1", [Game], _cache, replaceExisting: false, port: _living.Port);
        _cache.Own.TakeAway(Game.DiscId, OplArtKind.Background);
        await GoAsync(_living, "Send");
        Assert.Equal(Livings, _living.Files[(BayFolder.Art, Back)]);
    }

    // Loadout Bay gave no ID as the person's own went over what that PS2 had, and the website's is on this PC: its own comes back, also once Loadout has
    // updated Loadout Bay, which gives one from then on.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OneWithoutAnIdGetsItsOwnBack(bool tellsOneNow)
    {
        var tells = _living.ConsoleInfo;
        _living.ConsoleInfo = tells.Replace("console_id=0123456789ABCDEF\n", string.Empty, StringComparison.Ordinal);
        Assert.Null(_living.Listed.ConsoleKey);
        _living.Files[(BayFolder.Art, Back)] = Livings;
        _cache.Store(Game.DiscId, OplArtKind.Background, FromTheWebsite);
        _cache.Own.Keep(Game.DiscId, OplArtKind.Background, Mine);
        await GoAsync(_living, "Send");
        Assert.Equal(Mine, _living.Files[(BayFolder.Art, Back)]);

        _living.ConsoleInfo = tellsOneNow ? tells : _living.ConsoleInfo;
        _cache.Own.TakeAway(Game.DiscId, OplArtKind.Background);
        await GoAsync(_living, "Send");
        Assert.Equal(Livings, _living.Files[(BayFolder.Art, Back)]);
        Assert.Equal(FromTheWebsite, _cache.Downloaded(Game.DiscId, OplArtKind.Background)!.Content);
    }

    // A drive is told by its volume, whatever its letter is by then.
    [Fact]
    public void EachDriveGetsItsOwnBack()
    {
        DriveTarget Drive(string letter, uint serial) => new(Path.Combine(_root, letter), "STICK", "exFAT", 16L << 30, 8L << 30, serial, DriveKind.Usb);
        void Go(DriveTarget drive) => Assert.Empty(DriveArtwork.Copy(drive, [Game], _cache, replaceExisting: false, null, CancellationToken.None).Failed);
        byte[] There(DriveTarget drive) => File.ReadAllBytes(Path.Combine(drive.Root, "ART", Back));

        var (one, two) = (Drive("X", 0x5A3C2E01), Drive("Y", 0x5A3C2E02));
        foreach (var (drive, picture) in new[] { (one, Livings), (two, Bedrooms) })
        {
            Directory.CreateDirectory(Path.Combine(drive.Root, "ART"));
            File.WriteAllBytes(Path.Combine(drive.Root, "ART", Back), picture);
        }

        _cache.Store(Game.DiscId, OplArtKind.Background, FromTheWebsite);
        _cache.Own.Keep(Game.DiscId, OplArtKind.Background, Mine);
        Go(one);
        Go(two);
        Assert.Equal(Mine, There(one));
        Assert.Equal(Mine, There(two));

        // The first has the second's letter now, and that one another.
        _cache.Own.TakeAway(Game.DiscId, OplArtKind.Background);
        Directory.Move(two.Root, Path.Combine(_root, "Z"));
        Directory.Move(one.Root, two.Root);
        (one, two) = (Drive("Y", one.VolumeSerial), Drive("Z", two.VolumeSerial));
        Go(one);
        Go(two);
        Assert.Equal(Livings, There(one));
        Assert.Equal(Bedrooms, There(two));
    }

    // What is there and on this PC already isn't read once more, and what the person replaced since goes where it is meant to.
    [Fact]
    public async Task NothingIsReadThatIsOnThisPc()
    {
        _living.Files[(BayFolder.Art, Back)] = FromTheWebsite;
        _cache.Store(Game.DiscId, OplArtKind.Background, FromTheWebsite);
        _cache.Own.Keep(Game.DiscId, OplArtKind.Background, Mine);
        await GoAsync(_living, "Use it");
        Assert.Equal(Mine, _living.Files[(BayFolder.Art, Back)]);
        Assert.DoesNotContain(BayWire.CommandFileRead, _living.Commands);

        _cache.Own.TakeAway(Game.DiscId, OplArtKind.Background);
        await GoAsync(_living, "Send");
        Assert.Equal(FromTheWebsite, _living.Files[(BayFolder.Art, Back)]);
    }

    // Its own is back on Bedroom, and the one this PC has goes there once the person asks for that: the kept one doesn't stand in its way.
    [Fact]
    public async Task TheOneOfThisPcCanStillReplaceIt()
    {
        _bedroom.Files[(BayFolder.Art, Back)] = Bedrooms;
        _cache.Store(Game.DiscId, OplArtKind.Background, FromTheWebsite);
        _cache.Own.Keep(Game.DiscId, OplArtKind.Background, Mine);
        await GoAsync(_bedroom, "Send");
        _cache.Own.TakeAway(Game.DiscId, OplArtKind.Background);
        await GoAsync(_bedroom, "Send");
        Assert.Equal(Bedrooms, _bedroom.Files[(BayFolder.Art, Back)]);

        await GoAsync(_bedroom, "Send");
        Assert.Equal(Bedrooms, _bedroom.Files[(BayFolder.Art, Back)]);
        Assert.Equal(1, await BayArtwork.CountReplacedAsync("127.0.0.1", [Game], _cache, _bedroom.Port, _bedroom.Listed));
        await BayArtwork.SendAsync("127.0.0.1", [Game], _cache, replaceExisting: true, port: _bedroom.Port, ps2: _bedroom.Listed);
        Assert.Equal(FromTheWebsite, _bedroom.Files[(BayFolder.Art, Back)]);
    }

    // As the page and an install send it, each for the PS2 its list was read from.
    private async Task GoAsync(FakeLoadoutBay ps2, string way)
    {
        if (way == "an install")
        {
            ps2.Games = [];
            var path = Path.Combine(_root, "game.iso");
            File.WriteAllBytes(path, new byte[2 * 2048]);
            var item = new QueuePreviewItem
            {
                SourceFile = path,
                DataFile = path,
                DiscId = "SLUS-20297",
                DetectedTitle = Game.Title,
                Layer0Sectors = 2,
                HdlDiscType = HdlDiscTypes.Ps2Dvd,
                Status = QueueItemStatus.Ready,
            };
            Assert.Null(Assert.Single((await BayQueueInstaller.RunAsync("127.0.0.1", [item], port: ps2.Port, dataPort: ps2.DataPort, artwork: _cache, ps2: ps2.Listed)).Results).ArtworkWhy);
            return;
        }

        var result = await BayArtwork.SendAsync(
            "127.0.0.1", [Game], _cache, replaceExisting: way == "Use it", port: ps2.Port, ps2: ps2.Listed, only: way == "Use it" ? OplArtKind.Background : null);
        Assert.Empty(result.Failed);
    }
}
