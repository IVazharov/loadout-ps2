using Loadout.Artwork;
using Loadout.Core;
using Loadout.Drives;
using Loadout.Fakes;
using Loadout.Images;

namespace Loadout.Bay;

/// <summary>What Send, Install and the copy to a drive do with a picture of the person's own, and that without one they do what they did.</summary>
public sealed class OwnArtworkSendTests : IDisposable
{
    private const string Cover = "SLUS_202.97_COV.png", Shot = "SLUS_202.97_SCR.png", Shot1 = "SLUS_202.97_SCR1.png";

    private static readonly BayFreeSpace Disk = new(TotalSectors: 0x04FFFFFF, FreeSectors: 0x04000000);
    private static readonly byte[] Mine = TinyImages.Png((200, 10, 10), (10, 200, 10), (10, 10, 200), (90, 9, 9));
    private static readonly byte[] Downloaded = TinyImages.Png((1, 2, 3), (4, 5, 6));
    private static readonly byte[] Handmade = [.. TinyImages.Png((7, 7, 7), (4, 5, 6)), 0, 0, 0, 0, 0, 0, 0];
    private static readonly ArtworkGame Game = new(DiscId.TryParse("SLUS-20297", out var id) ? id : default, "Return to Castle Ravensworth");

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-own-send-").FullName;
    private readonly ArtworkCache _cache;

    public OwnArtworkSendTests()
    {
        _cache = new ArtworkCache(Path.Combine(_root, "artwork-cache"), Path.Combine(_root, "artwork-own"));
        Assert.Equal(3, new[] { Mine, Downloaded, Handmade }.Select(picture => picture.Length).Distinct().Count());
    }

    public void Dispose() => TempDirectory.Delete(_root);

    [Fact]
    public void ThePersonsOwnGoesWhereThePs2HasAnother()
    {
        _cache.Store(Game.DiscId, OplArtKind.Cover, Downloaded);
        _cache.Store(Game.DiscId, OplArtKind.Icon, Downloaded);
        _cache.Own.Keep(Game.DiscId, OplArtKind.Cover, Mine);

        var there = new Dictionary<string, long> { [Cover] = Downloaded.Length, ["SLUS_202.97_ICO.png"] = Handmade.Length };
        var plan = BayArtwork.Plan([Game], _cache, there, replaceExisting: false);
        Assert.Equal([(Cover, true)], plan.ToSend.Select(file => (file.RemoteName, file.Cached.IsOwn)));
        Assert.Equal(Mine, plan.ToSend[0].Cached.Content);
        Assert.Equal((1, 0), (plan.AlreadyOnPs2, plan.Replaces));

        // There already, by its size.
        there[Cover] = Mine.Length;
        plan = BayArtwork.Plan([Game], _cache, there, replaceExisting: false);
        Assert.Empty(plan.ToSend);
        Assert.Equal(2, plan.AlreadyOnPs2);
    }

    // OPL's own theme reads _SCR, older ones _SCR1: a new one under one name alone would show the old picture on some.
    [Fact]
    public void TheFirstScreenshotGoesUnderBothItsNames()
    {
        _cache.Own.Keep(Game.DiscId, OplArtKind.Screenshot1, Mine);
        Assert.Equal([Shot, Shot1], Names(new() { [Shot] = 5, [Shot1] = 5 }));
        Assert.Equal([Shot, Shot1], Names([]));
        Assert.Equal([Shot1], Names(new() { [Shot] = Mine.Length }));
        Assert.Empty(Names(new() { [Shot] = Mine.Length, [Shot1] = Mine.Length }));

        IEnumerable<string> Names(Dictionary<string, long> there) => BayArtwork.Plan([Game], _cache, there, replaceExisting: false).ToSend.Select(file => file.RemoteName);
    }

    // The count of the question before replacing: what a person may have put there by hand, never their own from here, and the first screenshot once.
    [Fact]
    public async Task TheQuestionCountsWhatWouldBeLost()
    {
        foreach (var kind in OplArtCatalog.Kinds)
        {
            _cache.Store(Game.DiscId, kind, Downloaded);
        }

        _cache.Own.Keep(Game.DiscId, OplArtKind.Cover, Mine);
        var there = new Dictionary<string, long> { [Cover] = Handmade.Length, [Shot] = Handmade.Length, [Shot1] = Handmade.Length, ["SLUS_999.99_COV.png"] = 5 };
        var plan = BayArtwork.Plan([Game], _cache, there, replaceExisting: true);
        Assert.Equal((6, 0, 1), (plan.ToSend.Count, plan.AlreadyOnPs2, plan.Replaces));

        using var bay = Bay([.. there.Select(file => (file.Key, new byte[file.Value]))]);
        Assert.Equal(1, await BayArtwork.CountReplacedAsync("127.0.0.1", [Game], _cache, bay.Port));

        // One that is this PC's already, told by its size, loses nothing.
        bay.Files[(BayFolder.Art, Shot)] = Downloaded;
        bay.Files[(BayFolder.Art, Shot1)] = Downloaded;
        Assert.Equal(0, await BayArtwork.CountReplacedAsync("127.0.0.1", [Game], _cache, bay.Port));
        await Assert.ThrowsAsync<OtherPs2Exception>(() => BayArtwork.CountReplacedAsync("127.0.0.1", [Game], _cache, bay.Port, ListedPs2.WithoutOpl("127.0.0.1", "another PS2's")));
        Assert.DoesNotContain(BayWire.CommandFileWrite, bay.Commands);

        var drive = Drive([.. there.Select(file => (file.Key, new byte[file.Value]))]);
        Assert.Equal(1, DriveArtwork.CountReplaced(TestDrive.At(drive), [Game], _cache));
        Assert.Equal(0, DriveArtwork.CountReplaced(TestDrive.At(_root), [Game], _cache));
    }

    // Another PS2 has it still: the downloaded one goes over that picture and no other, without the tick.
    [Fact]
    public void WhatWasTakenAwayHereGoesThereToo()
    {
        _cache.Store(Game.DiscId, OplArtKind.Cover, Downloaded);
        _cache.Own.Keep(Game.DiscId, OplArtKind.Cover, Mine);
        _cache.Own.Keep(Game.DiscId, OplArtKind.Screenshot1, Mine);
        _cache.Own.TakeAway(Game.DiscId, OplArtKind.Cover);
        _cache.Own.TakeAway(Game.DiscId, OplArtKind.Screenshot1);

        var plan = BayArtwork.Plan([Game], _cache, new Dictionary<string, long> { [Cover] = Mine.Length, [Shot] = Mine.Length, [Shot1] = Handmade.Length }, replaceExisting: false);
        Assert.Equal([(Cover, Downloaded)], plan.ToSend.Select(file => (file.RemoteName, file.Cached.Content)));
        Assert.Equal([Shot], plan.ToTakeAway.Select(gone => gone.RemoteName));

        // A picture put there by hand since stays, with the tick too where there is nothing to go in its place.
        plan = BayArtwork.Plan([Game], _cache, new Dictionary<string, long> { [Cover] = Handmade.Length, [Shot] = Handmade.Length }, replaceExisting: false);
        Assert.Equal((0, 0, 1), (plan.ToSend.Count, plan.ToTakeAway.Count, plan.AlreadyOnPs2));
    }

    // The picture beneath came from the PS2 as a JPG, as older OPLs had them: it has a name of its own, so nothing goes over the person's there, and
    // that one is deleted.
    [Fact]
    public async Task WhereAJpgIsBeneathTheOwnOneIsTakenAwayThere()
    {
        const string CoverJpg = "SLUS_202.97_COV.jpg", ShotJpg = "SLUS_202.97_SCR1.jpg";
        foreach (var kind in new[] { OplArtKind.Cover, OplArtKind.Screenshot1 })
        {
            Assert.Equal(ArtworkInspectionStatus.Valid, _cache.Store(Game.DiscId, kind, TinyImages.Jpeg).Status);
            _cache.Own.Keep(Game.DiscId, kind, Mine);
        }

        (string, byte[])[] there = [(Cover, Mine), (CoverJpg, TinyImages.Jpeg), (Shot, Mine), (Shot1, Handmade)];
        Assert.Empty(BayArtwork.Plan([Game], _cache, there.ToDictionary(file => file.Item1, file => (long)file.Item2.Length), replaceExisting: true).ToTakeAway);
        _cache.Own.TakeAway(Game.DiscId, OplArtKind.Cover);
        _cache.Own.TakeAway(Game.DiscId, OplArtKind.Screenshot1);

        // One put there by hand since stays.
        using var bay = Bay(there);
        Is(await BayArtwork.SendAsync("127.0.0.1", [Game], _cache, replaceExisting: false, port: bay.Port));
        Assert.Equal([CoverJpg, ShotJpg, Shot1], bay.Files.Keys.Select(file => file.Name).Order(StringComparer.Ordinal));
        Assert.Equal(Handmade, bay.Files[(BayFolder.Art, Shot1)]);

        var drive = Drive(there);
        Is(DriveArtwork.Copy(TestDrive.At(drive), [Game], _cache, replaceExisting: false, null, CancellationToken.None));
        Assert.Equal([CoverJpg, ShotJpg, Shot1], Directory.GetFiles(Path.Combine(drive, "ART")).Select(file => Path.GetFileName(file)!).Order(StringComparer.Ordinal));
        Assert.Equal(Handmade, File.ReadAllBytes(Path.Combine(drive, "ART", Shot1)));

        static void Is(ArtworkSendResult result)
        {
            Assert.Equal([ShotJpg], result.Sent.Select(file => file.RemoteName));
            Assert.Equal((2, 0, 1), (result.TakenAway, result.NotTakenAway.Count, result.Plan.AlreadyOnPs2));
        }
    }

    // Taken away once and chosen again since: while another program has it open, just as a send looks, it isn't taken for gone.
    [Fact]
    public void OneHeldByAnotherProgramStaysThere()
    {
        _cache.Own.Keep(Game.DiscId, OplArtKind.Cover, Mine);
        _cache.Own.TakeAway(Game.DiscId, OplArtKind.Cover);
        var again = _cache.Own.Keep(Game.DiscId, OplArtKind.Cover, Mine).FullPath;
        var there = new Dictionary<string, long> { [Cover] = Mine.Length };
        using (new FileStream(again, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var plan = BayArtwork.Plan([Game], _cache, there, replaceExisting: true);
            Assert.Equal((0, 0), (plan.ToSend.Count, plan.ToTakeAway.Count));
        }

        _cache.Own.TakeAway(Game.DiscId, OplArtKind.Cover);
        Assert.Single(BayArtwork.Plan([Game], _cache, there, replaceExisting: true).ToTakeAway);
    }

    [Fact]
    public async Task ASendPutsItThereAndLeavesTheRest()
    {
        _cache.Store(Game.DiscId, OplArtKind.Icon, Downloaded);
        _cache.Own.Keep(Game.DiscId, OplArtKind.Cover, Mine);
        _cache.Own.Keep(Game.DiscId, OplArtKind.Screenshot1, Mine);
        _cache.Own.TakeAway(Game.DiscId, OplArtKind.Screenshot1);
        using var bay = Bay((Cover, Handmade), (Shot, Mine), (Shot1, Handmade), ("SLUS_202.97_ICO.png", Handmade), ("SLUS_999.99_COV.png", Handmade));

        var result = await BayArtwork.SendAsync("127.0.0.1", [Game], _cache, replaceExisting: false, port: bay.Port);

        Assert.Equal([Cover], result.Sent.Select(file => file.RemoteName));
        Assert.Equal((1, 0), (result.TakenAway, result.NotTakenAway.Count));
        Assert.Equal(Mine, bay.Files[(BayFolder.Art, Cover)]);
        Assert.False(bay.Files.ContainsKey((BayFolder.Art, Shot)));
        Assert.All(new[] { Shot1, "SLUS_202.97_ICO.png", "SLUS_999.99_COV.png" }, name => Assert.Equal(Handmade, bay.Files[(BayFolder.Art, name)]));

        // The next one has nothing to do.
        result = await BayArtwork.SendAsync("127.0.0.1", [Game], _cache, replaceExisting: false, port: bay.Port);
        Assert.Equal((0, 0, 2), (result.Sent.Count, result.TakenAway, result.Plan.AlreadyOnPs2));
    }

    // Use it and Take my picture away are about one kind: the rest of the game's artwork isn't sent with it.
    [Fact]
    public async Task OneKindAloneGoes()
    {
        foreach (var kind in OplArtCatalog.Kinds)
        {
            _cache.Store(Game.DiscId, kind, Downloaded);
        }

        _cache.Own.Keep(Game.DiscId, OplArtKind.Screenshot1, Mine);
        using var bay = Bay((Cover, Handmade));
        var result = await BayArtwork.SendAsync("127.0.0.1", [Game], _cache, replaceExisting: true, port: bay.Port, only: OplArtKind.Screenshot1);
        Assert.Equal([Shot, Shot1], result.Sent.Select(file => file.RemoteName));
        Assert.Equal(3, bay.Files.Count);
        Assert.Equal(Handmade, bay.Files[(BayFolder.Art, Cover)]);

        var drive = Drive((Cover, Handmade));
        Assert.Equal([Shot, Shot1], DriveArtwork.Copy(TestDrive.At(drive), [Game], _cache, replaceExisting: true, null, CancellationToken.None, OplArtKind.Screenshot1).Sent.Select(file => file.RemoteName));
        Assert.Equal(3, Directory.GetFiles(Path.Combine(drive, "ART")).Length);
    }

    [Fact]
    public async Task APictureThatDoesntFitSaysSo()
    {
        _cache.Own.Keep(Game.DiscId, OplArtKind.Cover, Mine);
        using var bay = Bay((Cover, Handmade));
        bay.FileWriteStatus = BayWire.StatusNoSpace;
        var failure = Assert.Single((await BayArtwork.SendAsync("127.0.0.1", [Game], _cache, replaceExisting: false, port: bay.Port)).Failed);
        Assert.True(failure.NoRoom);
        Assert.Equal(Handmade, bay.Files[(BayFolder.Art, Cover)]);
        bay.FileWriteStatus = BayWire.StatusNotPermitted;
        Assert.False(Assert.Single((await BayArtwork.SendAsync("127.0.0.1", [Game], _cache, replaceExisting: false, port: bay.Port)).Failed).NoRoom);
    }

    [Fact]
    public async Task AnInstallBringsItAndLeavesWhatElseIsThere()
    {
        _cache.Store(Game.DiscId, OplArtKind.Icon, Downloaded);
        _cache.Own.Keep(Game.DiscId, OplArtKind.Cover, Mine);
        using var bay = Bay((Cover, Handmade), ("SLUS_202.97_ICO.png", Handmade));

        var run = await BayQueueInstaller.RunAsync("127.0.0.1", [Image()], port: bay.Port, dataPort: bay.DataPort, artwork: _cache);

        Assert.Equal(BayInstallOutcome.Installed, Assert.Single(run.Results).Outcome);
        Assert.Equal(Mine, bay.Files[(BayFolder.Art, Cover)]);
        Assert.Equal(Handmade, bay.Files[(BayFolder.Art, "SLUS_202.97_ICO.png")]);
        Assert.Contains("1 of 1 files, 1 already on the PS2", run.Results[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ADriveGetsItToo()
    {
        _cache.Store(Game.DiscId, OplArtKind.Icon, Downloaded);
        _cache.Own.Keep(Game.DiscId, OplArtKind.Cover, Mine);
        _cache.Own.Keep(Game.DiscId, OplArtKind.Screenshot2, Mine);
        _cache.Own.TakeAway(Game.DiscId, OplArtKind.Screenshot2);

        // A drive's names have no case of their own.
        var drive = Drive(("slus_202.97_cov.PNG", Handmade), ("SLUS_202.97_ICO.png", Handmade), ("SLUS_202.97_SCR2.png", Mine));
        var result = DriveArtwork.Copy(TestDrive.At(drive), [Game], _cache, replaceExisting: false, null, CancellationToken.None);
        Assert.Equal([Cover], result.Sent.Select(file => file.RemoteName));
        Assert.Equal((1, 1), (result.TakenAway, result.Plan.AlreadyOnPs2));
        Assert.Equal(Mine, File.ReadAllBytes(Path.Combine(drive, "ART", Cover)));
        Assert.Equal(["SLUS_202.97_ICO.png", Cover], Directory.GetFiles(Path.Combine(drive, "ART")).Select(file => Path.GetFileName(file)!.ToUpperInvariant().Replace(".PNG", ".png", StringComparison.Ordinal)).OrderDescending(StringComparer.Ordinal));
        Assert.Equal(Handmade, File.ReadAllBytes(Path.Combine(drive, "ART", "SLUS_202.97_ICO.png")));
    }

    // A Connect fetches covers this PC lacks from the PS2: one just taken away must not come back as if it were a downloaded one.
    [Fact]
    public async Task OneTakenAwayDoesntComeBackFromThePs2()
    {
        _cache.Own.Keep(Game.DiscId, OplArtKind.Cover, Mine);
        _cache.Own.TakeAway(Game.DiscId, OplArtKind.Cover);
        using var bay = Bay((Cover, Mine));
        Assert.Equal(0, await BayArtwork.ReadCoversAsync("127.0.0.1", [Game.DiscId], _cache, port: bay.Port));
        Assert.Null(_cache.TryGet(Game.DiscId, OplArtKind.Cover));

        // Any other does.
        bay.Files[(BayFolder.Art, Cover)] = Downloaded;
        Assert.Equal(1, await BayArtwork.ReadCoversAsync("127.0.0.1", [Game.DiscId], _cache, port: bay.Port));
        Assert.Equal(Downloaded, _cache.TryGet(Game.DiscId, OplArtKind.Cover)!.Content);
        Assert.False(_cache.TryGet(Game.DiscId, OplArtKind.Cover)!.IsOwn);
    }

    private static FakeLoadoutBay Bay(params (string Name, byte[] Content)[] files)
    {
        var bay = new FakeLoadoutBay(disk: Disk);
        foreach (var (name, content) in files)
        {
            bay.Files[(BayFolder.Art, name)] = content;
        }

        return bay;
    }

    private string Drive(params (string Name, byte[] Content)[] files)
    {
        var drive = Path.Combine(_root, "drive-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(drive, "ART"));
        foreach (var (name, content) in files)
        {
            File.WriteAllBytes(Path.Combine(drive, "ART", name), content);
        }

        return drive;
    }

    private QueuePreviewItem Image()
    {
        var path = Path.Combine(_root, "game.iso");
        File.WriteAllBytes(path, new byte[2 * 2048]);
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
}
