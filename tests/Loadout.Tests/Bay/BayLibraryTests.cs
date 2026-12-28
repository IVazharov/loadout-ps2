using System.Text;
using Loadout.Apps;
using Loadout.Fakes;
using Loadout.Library;

namespace Loadout.Bay;

public sealed class BayLibraryTests
{
    private static readonly BayFreeSpace Disk = new(TotalSectors: 0x05000000, FreeSectors: 0x043C0000);

    [Fact]
    public async Task OneReadGivesTheSpaceAndEveryGameAsInstalledGamesRows()
    {
        using var bay = new FakeLoadoutBay(
            disk: Disk,
            games:
            [
                ("PP.SLES-53886.HDL.Game_One", BayGameTests.Synthetic("Game One", "SLES_538.86")),
                ("PP.BROKEN", new byte[HdlGameHeader.Bytes]),
            ]);

        var library = await BayLibrary.ReadAsync("127.0.0.1", bay.Port);

        Assert.Equal(bay.Version, library.Hello.Version);
        Assert.Equal(Disk, library.Space);
        Assert.Equal(["PP.SLES-53886.HDL.Game_One", "PP.BROKEN"], library.Games.Select(g => g.PartitionName));
        Assert.Equal("SLES-53886", library.Games[0].DiscId);
        Assert.Equal(BayGame.UnreadableTitle, library.Games[1].Title);
        Assert.Equal(MemoryCardStatus.None, library.Games[0].MemoryCard);
        Assert.Null(library.MemoryCardError);
        // The memory cards: OPL's VMC and CFG folders, with no settings file to read for Game One; then which PS2 it is.
        Assert.Equal(
            [
                BayWire.CommandHello, BayWire.CommandFreeSpace, BayWire.CommandListGames, BayWire.CommandFileList, BayWire.CommandFileList,
                BayWire.CommandConsoleInfo,
            ],
            bay.Commands);
    }

    // Where the Loadout Bay that answered was started from comes with the list: only from elsewhere than its place on the hard disk does
    // Installed Games look whether to offer to put it there.
    [Theory]
    [InlineData("bay=mass0:/loadout-bay.elf\n", BayPlace.UsbStick)]
    [InlineData("bay=hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf\n", BayPlace.HardDisk)]
    [InlineData("bay=hdd0:__common/loadout-bay.elf\n", BayPlace.HardDiskElsewhere)]
    [InlineData("", BayPlace.Unknown)]
    public async Task TheListSaysWhereLoadoutBayWasStartedFrom(string started, BayPlace place)
    {
        using var bay = new FakeLoadoutBay(disk: Disk) { ConsoleInfo = "opl_partition=+OPL\nopl_free=4000000\napa_jail=0\nconfig_unparsed=0\n" + started };

        Assert.Equal(place, (await BayLibrary.ReadAsync("127.0.0.1", bay.Port)).BayRunsFrom);

        // One that can't say how the console starts.
        bay.KnowsPaths = false;
        Assert.Null((await BayLibrary.ReadAsync("127.0.0.1", bay.Port)).BayRunsFrom);
    }

    // A disk whose list is damaged: the failure says whose it is, so that the page reads it again once it is mended.
    [Theory]
    [InlineData(BayWire.CommandFreeSpace)]
    [InlineData(BayWire.CommandListGames)]
    public async Task AListThatCantBeReadIsToldOfItsPs2(uint fails)
    {
        using var bay = new FakeLoadoutBay(disk: Disk)
        {
            ConsoleInfo = "hdd_boot=unknown\nopl_partition=+OPL\nconsole_id=0123456789ABCDEF\n",
            FreeSpaceStatus = fails == BayWire.CommandFreeSpace ? BayWire.StatusIo : 0,
            ListGamesStatus = fails == BayWire.CommandListGames ? BayWire.StatusIo : 0,
        };
        var failure = await Assert.ThrowsAsync<LoadoutBayException>(() => BayLibrary.ReadAsync("127.0.0.1", bay.Port));
        Assert.Equal(BayWire.StatusIo, failure.Status);
        Assert.Equal(ListedPs2.WithoutOpl("127.0.0.1", BayConsoleInfo.Parse(bay.ConsoleInfo).ConsoleKey), failure.ListOf);
        Assert.NotNull(failure.ListOf!.ConsoleKey);

        // A Loadout Bay that can't say: its address is all there is.
        bay.KnowsPaths = false;
        Assert.Equal(ListedPs2.WithoutOpl("127.0.0.1", null), (await Assert.ThrowsAsync<LoadoutBayException>(() => BayLibrary.ReadAsync("127.0.0.1", bay.Port))).ListOf);
    }

    // Nobody can tell of a connection that was lost, nor has a PS2 without a hard disk a list.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALostConnectionOrNoDiskIsNoListOfAnybodys(bool lost)
    {
        using var bay = new FakeLoadoutBay(disk: lost ? Disk : null);
        if (lost)
        {
            bay.HangUpOn = (BayWire.CommandListGames, 1);
        }

        Assert.Null((await Assert.ThrowsAsync<LoadoutBayException>(() => BayLibrary.ReadAsync("127.0.0.1", bay.Port))).ListOf);
    }

    [Fact]
    public async Task WhereNewPartitionsMustEndIsToldOnlyWhenAskedFor()
    {
        // FREE_SPACE counts only the part within the limit: a fenced disk's total is the limit.
        using var bay = new FakeLoadoutBay(disk: new BayFreeSpace(TotalSectors: BayDiskLimit.SonySectors, FreeSectors: 0x043C0000))
        {
            ConsoleInfo = "romver=0160EC20020319\nhdd_boot=unknown\nopl_partition=+OPL\nopl_free=66756608\napa_jail=0\napa_limit=268435456\napa_past_limit=1\n",
        };

        var plain = await BayLibrary.ReadAsync("127.0.0.1", bay.Port);
        Assert.Equal((null, false), (plain.Limit, plain.LimitTold));
        Assert.Single(bay.Commands, command => command == BayWire.CommandConsoleInfo);

        var library = await BayLibrary.ReadAsync("127.0.0.1", bay.Port, readLimit: true);
        Assert.Equal((268435456UL, true, true), (library.Limit!.Sectors, library.Limit.Sony, library.Limit.PartitionsPast));
        Assert.Equal(2, bay.Commands.Count(command => command == BayWire.CommandConsoleInfo));
    }

    [Fact]
    public async Task ADiskOf128GbOrLessHasNoLimitThoughALoadoutBayTellsSonysLine()
    {
        // Sony's 40 GB disk with the HDD Browser is whole for its driver: Loadout Bay 0.12.0-dev.62 to dev.67 told the
        // 128 GB line all the same, past the disk's end, where nothing can go.
        using var bay = new FakeLoadoutBay(disk: Disk)
        {
            ConsoleInfo = "romver=0160EC20020319\nhdd_boot=1\nopl_partition=+OPL\nopl_free=66756608\napa_jail=0\napa_limit=268435456\napa_past_limit=0\n"
                + "config_unparsed=0\nmarker=hdd0:__system/osd100/hosdsys.elf\n",
        };

        var library = await BayLibrary.ReadAsync("127.0.0.1", bay.Port, readLimit: true);

        Assert.Null(library.Limit);
        Assert.True(library.LimitTold);
        Assert.Equal(Disk, library.Space);
    }

    [Fact]
    public async Task ALoadoutBayThatCantSayWhereNewPartitionsMustEndStillGivesTheList()
    {
        using var bay = new FakeLoadoutBay(disk: Disk) { KnowsPaths = false };

        var library = await BayLibrary.ReadAsync("127.0.0.1", bay.Port, readLimit: true);

        Assert.Null(library.Limit);
        Assert.False(library.LimitTold);
        Assert.Equal(Disk, library.Space);
    }

    [Theory]
    [InlineData("apa_jail=0\nconfig_unparsed=0\n", false)]
    [InlineData("apa_jail=0\napa_limit=0\napa_past_limit=0\n", true)]
    public async Task WhetherTheLimitWasToldComesWithTheList(string tail, bool told)
    {
        // A 0.12 Loadout Bay before dev.62 answers CONSOLE_INFO but says nothing of the limit.
        using var bay = new FakeLoadoutBay(disk: Disk)
        {
            ConsoleInfo = "romver=0160EC20020319\nhdd_boot=unknown\nopl_partition=+OPL\nopl_free=66756608\n" + tail,
        };

        var library = await BayLibrary.ReadAsync("127.0.0.1", bay.Port, readLimit: true);

        Assert.Null(library.Limit);
        Assert.Equal(told, library.LimitTold);
    }

    [Fact]
    public async Task EachGameGetsTheCardItsSettingsNameAsPresentSharedOrMissing()
    {
        using var bay = new FakeLoadoutBay(
            disk: Disk,
            games:
            [
                ("PP.SLES-53886.HDL.Game_One", BayGameTests.Synthetic("Game One", "SLES_538.86")),
                ("PP.SLUS-20297.HDL.Game_Two", BayGameTests.Synthetic("Game Two", "SLUS_202.97")),
                ("PP.SLUS-20675.HDL.Game_Three", BayGameTests.Synthetic("Game Three", "SLUS_206.75")),
                ("PP.SLUS-20062.HDL.Game_Four", BayGameTests.Synthetic("Game Four", "SLUS_200.62")),
            ]);
        bay.Files[(BayFolder.Vmc, "SLES_538.86_0.bin")] = new byte[8 << 20];
        bay.Files[(BayFolder.Vmc, "Shared.bin")] = new byte[16 << 20];
        bay.Files[(BayFolder.Cfg, "SLES_538.86.cfg")] = Encoding.UTF8.GetBytes("$VMC_0=SLES_538.86_0\r\n");
        bay.Files[(BayFolder.Cfg, "SLUS_202.97.cfg")] = Encoding.UTF8.GetBytes("$DMA=7\r\n$VMC_0=Shared\r\n");
        bay.Files[(BayFolder.Cfg, "SLUS_206.75.cfg")] = Encoding.UTF8.GetBytes("$VMC_0=Shared\r\n");
        bay.Files[(BayFolder.Cfg, "SLUS_200.62.cfg")] = Encoding.UTF8.GetBytes("$VMC_0=Gone\r\n");

        var library = await BayLibrary.ReadAsync("127.0.0.1", bay.Port);
        var cards = library.Games.ToDictionary(game => game.Title, game => game.MemoryCard!);

        Assert.Equal(new MemoryCardStatus(MemoryCardKind.Present, "SLES_538.86_0", 8 << 20), cards["Game One"]);
        Assert.Equal("8 MB", cards["Game One"].Label);
        Assert.Equal("16 MB, shared", cards["Game Two"].Label);
        Assert.Equal(["Game Three"], cards["Game Two"].SharedWith!);
        Assert.Equal(["Game Two"], cards["Game Three"].SharedWith!);
        Assert.Equal(MemoryCardKind.Missing, cards["Game Four"].Kind);
        Assert.Equal("Gone", cards["Game Four"].Card);
        Assert.Equal("Missing", cards["Game Four"].Label);
        Assert.False(library.Games.Single(game => game.Title == "Game One").CanGetMemoryCard);
        Assert.True(library.Games.Single(game => game.Title == "Game Four").CanGetMemoryCard);
    }

    [Fact]
    public async Task WithoutOplsPartitionTheListIsWholeAndSaysWhyTheCardsWereNotRead()
    {
        using var bay = new FakeLoadoutBay(
            disk: Disk,
            games: [("PP.SLES-53886.HDL.Game_One", BayGameTests.Synthetic("Game One", "SLES_538.86"))]);
        bay.HasOplPartition = false;

        var library = await BayLibrary.ReadAsync("127.0.0.1", bay.Port);

        Assert.Equal("Game One", Assert.Single(library.Games).Title);
        Assert.Null(library.Games[0].MemoryCard);
        Assert.Equal("", library.Games[0].MemoryCardLabel);
        Assert.Contains("didn't find OPL's partition", library.MemoryCardError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ALoadoutBayWithoutAHardDiskIsReportedBeforeAnythingElseIsAsked()
    {
        using var bay = new FakeLoadoutBay(disk: null);

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => BayLibrary.ReadAsync("127.0.0.1", bay.Port));

        Assert.Equal(BayWire.StatusNoDevice, error.Status);
        Assert.Equal([BayWire.CommandHello], bay.Commands);

        // What to do about it, not only that there is none. Also a disk full of games in exFAT, one over 2 TB and one that sits loose are "no
        // hard disk" to Loadout Bay, so formatting comes last and only of an empty one.
        Assert.Equal(
            "Loadout Bay found no hard disk it can use. Is the disk firmly in the PS2? If it has games on it, don't format it. A new, empty one is formatted with wLaunchELF's HDD Manager. Or pick a USB stick at the top of Install.",
            error.Message);
        Assert.InRange(error.Message.IndexOf("has games on it", StringComparison.Ordinal), 1, error.Message.IndexOf("format", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ItSaysSoOnceConnectedBeforeTheGamesAreRead()
    {
        using var bay = new FakeLoadoutBay(disk: Disk, games: [("PP.SLES-53886.HDL.Game_One", BayGameTests.Synthetic("Game One", "SLES_538.86"))]);
        var heard = new Heard(bay);

        await BayLibrary.ReadAsync("127.0.0.1", bay.Port, heard);

        Assert.Equal(bay.Version, heard.Hello?.Version);
        Assert.Equal([BayWire.CommandHello], heard.CommandsSoFar);
    }

    [Fact]
    public async Task WithoutAHardDiskItDoesNotSayItIsReadingGames()
    {
        using var bay = new FakeLoadoutBay(disk: null);
        var heard = new Heard(bay);

        await Assert.ThrowsAsync<LoadoutBayException>(() => BayLibrary.ReadAsync("127.0.0.1", bay.Port, heard));

        Assert.Null(heard.Hello);
    }

    private sealed class Heard(FakeLoadoutBay bay) : IProgress<BayHello>
    {
        public BayHello? Hello { get; private set; }

        public IReadOnlyList<uint> CommandsSoFar { get; private set; } = [];

        public void Report(BayHello value)
        {
            Hello = value;
            CommandsSoFar = bay.Commands.ToList();
        }
    }
}
