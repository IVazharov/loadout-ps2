using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>The PS2's places as the Files tab reads them.</summary>
public sealed class FilesReaderTests
{
    private const ulong Disk40 = 78_125_000;

    private static readonly BayPlaceSpace Room = new(128L << 20, 3_800_000, 8192, true, 0);

    private static readonly BayPlaceSpace StickRoom = new(8L << 30, 7L << 30, 8192, true, 0x5A3C1E07);

    // A disk with games, a partition that doesn't open, HDD-OSD's, one of another system and one without a name.
    private static FakeLoadoutBay Bay()
    {
        var bay = new FakeLoadoutBay(version: LoadoutBayClient.StickMarkBayVersion, disk: new BayFreeSpace(Disk40, 0))
        {
            Partitions =
            [
                new("__mbr", 128, FakePartitionKind.Mbr), new("__system", 256), new("PP.HDL.Game", 1024, FakePartitionKind.Game), new("+OPL", 1024),
                new("PP.FILES", 128), new(string.Empty, 128), new("+BROKEN", 128), new("__linux.1", 256, FakePartitionKind.Other), FakePartition.Gap(512), new("__common", 128),
            ],
            Verdicts = path => path.StartsWith("hdd0:__system", StringComparison.Ordinal) || path.StartsWith("hdd0:PP.", StringComparison.Ordinal)
                || path.StartsWith("hdd0:__linux", StringComparison.Ordinal)
                ? new(BayPathClass.Never, "Kept.")
                : new(BayPathClass.Free, string.Empty),
        };
        bay.PlaceSpaces["hdd0:+OPL"] = Room;
        bay.PlaceSpaces["hdd0:__common"] = Room;
        bay.PlaceSpaces["hdd0:+BROKEN"] = new(128L << 20, 0, 0, false, 0);
        bay.PlaceSpaces["mass0:/"] = StickRoom;
        bay.Cards[0] = new FakeCard().WithFolder("SAVE");
        return bay;
    }

    private static SetupSnapshot Setup(FakeLoadoutBay bay, bool card1 = true, bool stick = true) => new(
        "10.0.0.5", bay.Version, BayConsoleInfo.Parse(bay.ConsoleInfo), [], card1, false, false, false, stick, new Dictionary<string, SetupFile>());

    private static Task<LoadoutBayClient> ConnectAsync(FakeLoadoutBay bay) => LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

    private static async Task<(PlacesRead Read, List<PlacesRead> Told)> ReadAsync(FakeLoadoutBay bay, SetupSnapshot? setup = null)
    {
        using var client = await ConnectAsync(bay);
        var told = new List<PlacesRead>();
        var read = await FilesReader.ReadPlacesAsync(client, setup ?? Setup(bay), new Told(told), CancellationToken.None);
        Assert.Same(told[^1], read);
        return (read, told);
    }

    // One name no path carries once kept every other place's room from being read.
    [Fact]
    public async Task APartitionWhoseNameNoPathCarriesTakesNoOtherPlaceDown()
    {
        using var bay = Bay();
        bay.Partitions!.Insert(3, new("+MY,FILES", 128));
        var (read, _) = await ReadAsync(bay);
        Assert.Contains(read.Disk!.Partitions, partition => partition.Name == "+MY,FILES");
        Assert.Equal(["hdd0:+OPL", "hdd0:+BROKEN", "hdd0:__common", "mc0:/", "mass0:/"], Asked(bay));
        Assert.Equal(5, read.Spaces.Count);
    }

    private static List<string> Asked(FakeLoadoutBay bay) =>
        [.. bay.PathRequests.Where(request => request.Command == BayWire.CommandPlaceSpace).Select(request => request.Path)];

    [Fact]
    public async Task ThePlacesAreReadThePartitionsFirstAndTheSticksRoomLast()
    {
        using var bay = Bay();
        var setup = Setup(bay);

        var (read, told) = await ReadAsync(bay, setup);

        Assert.Equal(("10.0.0.5", setup.Info.ConsoleKey), (read.Host, read.ConsoleKey));
        Assert.Equal(["__system", "+OPL", "PP.FILES", string.Empty, "+BROKEN", "__linux.1", "__common"], read.Disk!.Partitions.Select(partition => partition.Name));
        Assert.Equal(1, read.Disk.Games);
        Assert.Equal(read.Disk.FreeBytes, read.DiskFree);
        Assert.Equal([BayCardKind.Ps2, BayCardKind.None], read.Cards!.Select(card => card.Kind));
        Assert.True(read.StickIn);
        Assert.Null(read.DiskError);
        Assert.Null(read.BrokenList);

        // Only the partitions Loadout may change are mounted, one that doesn't open among them; not the empty slot.
        Assert.Equal(["hdd0:+OPL", "hdd0:+BROKEN", "hdd0:__common", "mc0:/", "mass0:/"], Asked(bay));
        Assert.Equal(Asked(bay).Order(), read.Spaces.Keys.Order());
        Assert.Equal((Room, false, StickRoom), (read.Spaces["hdd0:+OPL"], read.Spaces["hdd0:+BROKEN"].Opens, read.Spaces["mass0:/"]));
        Assert.Equal(bay.Cards[0]!.FreeKb * 1024L, read.Spaces["mc0:/"].Free);
        Assert.Empty(read.SpacesUnread);

        // Told as each comes: the partitions, the cards, then a room at a time.
        Assert.Equal([0, 0, 1, 2, 3, 4, 5], told.Select(each => each.Spaces.Count));
        Assert.Null(told[0].Cards);
        Assert.NotNull(told[0].Disk);
        Assert.DoesNotContain(BayWire.CommandPartRepair, bay.Commands);
    }

    [Fact]
    public async Task TheDisksFreeRoomIsFreeSpacesAndNotTheLists()
    {
        using var bay = Bay();
        bay.PartitionLimit = 8UL * 1024 * 2048;

        var (read, _) = await ReadAsync(bay);

        using var client = await ConnectAsync(bay);
        Assert.Equal((long)(await client.GetFreeSpaceAsync()).FreeBytes, read.DiskFree);
        Assert.NotEqual(read.Disk!.FreeBytes, read.DiskFree);
    }

    [Fact]
    public async Task APs2WithoutAHardDiskAStickOrACardShowsNone()
    {
        using var bay = new FakeLoadoutBay(version: LoadoutBayClient.StickMarkBayVersion);

        var (read, _) = await ReadAsync(bay, Setup(bay, card1: false));

        Assert.Null(read.Disk);
        Assert.Null(read.DiskFree);
        Assert.Null(read.DiskError);
        Assert.Null(read.BrokenList);
        Assert.False(read.StickIn);
        Assert.Equal(["mass0:/"], Asked(bay));
        Assert.Empty(read.Spaces);
        Assert.Empty(read.SpacesUnread);
    }

    [Fact]
    public async Task AnApaJailDisksPartitionsAreListedWithNoSizeThatFits()
    {
        using var bay = Bay();
        bay.PartitionsOnApaJail = true;

        var (read, _) = await ReadAsync(bay);

        Assert.True(read.Disk!.ApaJail);
        Assert.Empty(read.Disk.FitsMegabytes);
        Assert.Contains("hdd0:+OPL", read.Spaces.Keys);
    }

    [Theory]
    [InlineData(BayWire.StatusIo)]
    [InlineData(BayWire.StatusStale)]
    public async Task TheSticksRoomThatCantBeToldLeavesItsRowAndTheOthers(int status)
    {
        using var bay = Bay();
        bay.BeforePathRequest = (_, path) => bay.PlaceSpaceStatus = path == "mass0:/" ? status : 0;

        var (read, _) = await ReadAsync(bay);

        Assert.True(read.StickIn);
        Assert.Equal(["mass0:/"], read.SpacesUnread);
        Assert.Equal(4, read.Spaces.Count);
    }

    [Fact]
    public async Task APartitionsRoomThatCantBeToldLeavesTheOthers()
    {
        using var bay = Bay();
        bay.PlaceSpaces.Remove("hdd0:+OPL");

        var (read, _) = await ReadAsync(bay);

        Assert.Equal(["hdd0:+OPL"], read.SpacesUnread);
        Assert.Equal(["hdd0:+BROKEN", "hdd0:__common", "mass0:/", "mc0:/"], read.Spaces.Keys.Order(StringComparer.Ordinal));
    }

    // The stick is asked whatever the setup said, as one may have been put in or taken out since.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheStickIsInWhenItAnswers(bool isIn)
    {
        using var bay = Bay();
        if (!isIn)
        {
            bay.PlaceSpaces.Remove("mass0:/");
        }

        var (read, told) = await ReadAsync(bay, Setup(bay, stick: !isIn));

        Assert.Equal((isIn, !isIn), (read.StickIn, told[0].StickIn));
        Assert.Equal(isIn, read.Spaces.ContainsKey("mass0:/"));
        Assert.Empty(read.SpacesUnread);
    }

    [Fact]
    public async Task WithoutTheSlotsAnswerTheSetupTellsWhichCardIsIn()
    {
        using var bay = Bay();
        bay.CardInfoStatus = BayWire.StatusIo;

        var (read, _) = await ReadAsync(bay);

        Assert.Null(read.Cards);
        Assert.Contains("mc0:/", read.Spaces.Keys);
        Assert.DoesNotContain("mc1:/", Asked(bay));
    }

    [Theory]
    [InlineData(BayPartitionListState.Repairable)]
    [InlineData(BayPartitionListState.Broken)]
    public async Task ABrokenPartitionListIsLookedAtOnlyWhenAskedAndNeverRepaired(BayPartitionListState state)
    {
        using var bay = Bay();
        bay.PartitionListState = state;

        var (read, told) = await ReadAsync(bay);

        Assert.Null(read.Disk);
        Assert.Null(read.DiskFree);
        Assert.Equal("The PS2's hard disk driver reported an error.", read.DiskError);
        Assert.Equal((true, null), (read.ListUnread, read.BrokenList));
        Assert.Empty(bay.PartitionRepairs);

        // The stick and the card are read all the same.
        Assert.Equal(["mc0:/", "mass0:/"], Asked(bay));
        Assert.True(read.StickIn);
        Assert.NotNull(told[0].DiskError);

        using var client = await ConnectAsync(bay);
        var look = await FilesReader.LookAtListAsync(client, CancellationToken.None);
        Assert.Equal(state, look.State);
        Assert.NotEmpty(look.Reason);
        Assert.Equal(0u, Assert.Single(bay.PartitionRepairs));
        Assert.Equal(state, bay.PartitionListState);
    }

    // Only the disk's own error may be a damaged list.
    [Theory]
    [InlineData(BayWire.StatusIo, true)]
    [InlineData(BayWire.StatusNoSpace, false)]
    public async Task OnlyAListTheDiskFailedToReadIsOfferedALook(int status, bool offered)
    {
        using var bay = Bay();
        bay.PartListStatus = status;

        var (read, _) = await ReadAsync(bay);

        Assert.NotNull(read.DiskError);
        Assert.Equal((offered, null), (read.ListUnread, read.BrokenList));
        Assert.Empty(bay.PartitionRepairs);
        Assert.Contains("mass0:/", read.Spaces.Keys);
    }

    // The partitions are shown without the room beside them, and never with the list's own figure, which counts otherwise.
    [Fact]
    public async Task TheDisksFreeRoomThatCantBeToldLeavesTheOthers()
    {
        using var bay = Bay();
        bay.FreeSpaceStatus = BayWire.StatusIo;

        var (read, _) = await ReadAsync(bay);

        Assert.NotEmpty(read.Disk!.Partitions);
        Assert.Null(read.DiskFree);
        Assert.Null(read.DiskError);
        Assert.Equal(5, read.Spaces.Count);
    }

    [Fact]
    public async Task ACardThatIsntAFormattedPs2CardIsntAskedForItsRoom()
    {
        using var bay = Bay();
        bay.Cards[0] = new FakeCard(BayCardKind.Ps2Unformatted);

        var (read, _) = await ReadAsync(bay);

        Assert.Equal(BayCardKind.Ps2Unformatted, read.Cards![0].Kind);
        Assert.DoesNotContain("mc0:/", Asked(bay));
        Assert.Empty(read.SpacesUnread);
    }

    [Fact]
    public async Task AConnectionLostInTheLookAtTheListFailsTheLook()
    {
        using var bay = Bay();
        bay.PartitionListState = BayPartitionListState.Broken;
        bay.HangUpOn = (BayWire.CommandPartRepair, 1);
        using var client = await ConnectAsync(bay);

        await FilesReader.ReadPlacesAsync(client, Setup(bay), null, CancellationToken.None);
        await Assert.ThrowsAsync<LoadoutBayException>(() => FilesReader.LookAtListAsync(client, CancellationToken.None));
    }

    [Fact]
    public async Task ALoadoutBayTooOldAndALostConnectionFailTheRead()
    {
        using var bay = Bay();
        bay.KnowsPartList = false;
        using (var client = await ConnectAsync(bay))
        {
            Assert.True((await Assert.ThrowsAsync<LoadoutBayException>(() => FilesReader.ReadPlacesAsync(client, Setup(bay), null, CancellationToken.None))).NeedsNewerBay);
        }

        bay.KnowsPartList = true;
        bay.HangUpOn = (BayWire.CommandPlaceSpace, 3);
        using var second = await ConnectAsync(bay);
        await Assert.ThrowsAsync<LoadoutBayException>(() => FilesReader.ReadPlacesAsync(second, Setup(bay), null, CancellationToken.None));
    }

    [Fact]
    public void TheContextGivesACardsFacts()
    {
        using var bay = Bay();
        var setup = Setup(bay);
        var facts = CardFacts.OfPs2Slot(1, setup, new Dictionary<string, IReadOnlyList<string>>(), []);
        var context = new FilesContext(setup, null, facts);

        Assert.Same(facts, context.Card(Place.Card(1)));
        Assert.Null(context.Card(Place.Card(0)));
        Assert.Null(context.Card(Place.Stick));
    }

    // ---- What else this task left the Files tab ----

    [Theory]
    [InlineData(BayUse.Files)]
    [InlineData(BayUse.FilesJob)]
    public void AnotherPageWaitsForTheFilesTabByItsName(BayUse use)
    {
        Assert.Equal("The Files tab is using it.", BayTurn.UsingIt(use));
        Assert.Equal("The Files tab is using it.", BayTurn.UsingIt(use, BayUse.InstalledGames));
        Assert.Equal("The job before it is using it.", BayTurn.UsingIt(use, BayUse.Setup));
        Assert.Equal("The job before it is using it.", BayTurn.UsingIt(BayUse.CardJob, use));
        Assert.StartsWith("PS2 Setup is using Loadout Bay", CardTexts.AutoBackupGaveWay(use).Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheClassesOfACopyToAFakeCardAreItsPlaces()
    {
        using var bay = Bay();
        bay.Cards[0] = new FakeCard { Places = at => at == "BOOT/BOOT.ELF" ? (BayPathClass.Never, "Starts.") : (BayPathClass.Free, string.Empty) }.WithFolder("BOOT");
        using var client = await ConnectAsync(bay);

        var verdicts = await client.ClassifyPathsAsync("mc0:/BOOT", [("BOOT.ELF", false), ("NEW", true)]);

        Assert.Equal([new BayVerdict(BayPathClass.Never, "Starts."), new BayVerdict(BayPathClass.Confirm, FakeCard.CardQuestion)], verdicts);
    }

    private sealed class Told(List<PlacesRead> told) : IProgress<PlacesRead>
    {
        public void Report(PlacesRead value) => told.Add(value);
    }
}
