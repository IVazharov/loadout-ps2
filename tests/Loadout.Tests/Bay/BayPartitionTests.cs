using Loadout.Fakes;

namespace Loadout.Bay;

public sealed class BayPartitionTests
{
    // A PART_LIST reply as ps2/src/parts.c writes it (its text is ps2/tests/parts_test.c's first), with keys, a line and
    // fields of a later Loadout Bay among them.
    private const string Text =
        "disk=80418240\nfree=73864640\nlimit=0\napa_jail=0\nmax_piece=2097152\nfits=128,256,512,1024\ngames=1\n"
        + "swap=1\nno equals\n"
        + "reason=Other programs use it.\n"
        + "part=__common|files|512|1|1|0|1\n"
        + "reason=OPL keeps its files here.\n"
        + "part=+OPL|files|256|2|1|0|2\n"
        + "part=__linux.1|other|128|1|0|0|1|a later field|and another\n"
        + "part=+Pok%C3%A9%7Ca%3Db|files|128|1|1|1|0\n"
        + "part=|files|128|1|0|0|0\n";

    // A 40 GB disk: a gap of 128 MB, OPL's partition with a sub-partition past the game, and a game of two pieces.
    private static List<FakePartition> SomeDisk() =>
    [
        new("__mbr", 128, FakePartitionKind.Mbr),
        FakePartition.Gap(128),
        new("__system", 256),
        new("__common", 512),
        new("+OPL", 128),
        new("PP.SLUS-20043.HDL.ONE", 128, FakePartitionKind.Game),
        new("+OPL", 256, Sub: true),
        new("PP.SLUS-20043.HDL.ONE", 512, FakePartitionKind.Game, Sub: true),
        new("__linux.1", 1024, FakePartitionKind.Other),
        new("+Pok\u00C3\u00A9|x", 1024),
    ];

    private const ulong Disk40 = 80418240;

    private const ulong Mb = 2048;

    private const string OplKept = "OPL keeps its apps, artwork, game settings and memory cards in this partition, so Loadout keeps it.";

    private const string Asks = "Loadout asks before it changes the hard disk's partitions.";

    [Fact]
    public void TheListIsReadWithWhatALaterLoadoutBayAddsLeftOut()
    {
        var list = BayPartitions.Parse(Text);

        Assert.Equal(80418240L * 512, list.DiskBytes);
        Assert.Equal(73864640L * 512, list.FreeBytes);
        Assert.Equal(0, list.LimitBytes);
        Assert.False(list.ApaJail);
        Assert.Equal(1024, list.MaxPieceMegabytes);
        Assert.Equal([128, 256, 512, 1024], list.FitsMegabytes);
        Assert.Equal(1, list.Games);
        Assert.Equal(
            [
                new BayPartition("__common", true, 512, 1, true, false, "Other programs use it."),
                new BayPartition("+OPL", true, 256, 2, true, false, "OPL keeps its files here."),
                new BayPartition("__linux.1", false, 128, 1, false, false, "Other programs use it."),
                new BayPartition("+Pok\u00C3\u00A9|a=b", true, 128, 1, true, true, string.Empty),
                new BayPartition(string.Empty, true, 128, 1, false, false, string.Empty),
            ],
            list.Partitions);
        Assert.Equal("+Pok\u00E9|a=b", BayWire.NameText(list.Partitions[3].Name));
    }

    [Fact]
    public void AnApaJailDiskHasNoSizesThatFit()
    {
        var list = BayPartitions.Parse("disk=625142448\nfree=267124736\nlimit=268435456\napa_jail=1\nmax_piece=16777216\nfits=\ngames=57\n");

        Assert.True(list.ApaJail);
        Assert.Equal(128L << 30, list.LimitBytes);
        Assert.Equal(8192, list.MaxPieceMegabytes);
        Assert.Empty(list.FitsMegabytes);
        Assert.Equal(57, list.Games);
        Assert.Empty(list.Partitions);
    }

    [Theory]
    [InlineData("disk=80418240\n", "")] // each key it needs is there
    [InlineData("free=73864640\n", "")]
    [InlineData("limit=0\n", "")]
    [InlineData("apa_jail=0\n", "")]
    [InlineData("max_piece=2097152\n", "")]
    [InlineData("fits=128,256,512,1024\n", "")]
    [InlineData("games=1\n", "")]
    [InlineData("disk=80418240", "disk=")]
    [InlineData("disk=80418240", "disk=4294967296")]
    [InlineData("free=73864640", "free=-1")]
    [InlineData("free=73864640", "free=80418241")] // more than the disk
    [InlineData("apa_jail=0", "apa_jail=2")]
    [InlineData("fits=128,", "fits=128,,")]
    [InlineData("games=1", "games=one")]
    [InlineData("__common|files|512|1|1|0|1", "__common|files|512|1|1|0")] // a field short
    [InlineData("__common|files|512|1|1|0|1", "__common|files|512|1|1|0|")]
    [InlineData("__common|files|512|1|1|0|1", "__common|files|512|1|1|0|2")] // a reason that comes only after it
    [InlineData("+OPL|files|256|2|1|0|2", "+OPL|files|256|2|1|0|3")]
    [InlineData("+OPL|files|256|2|1|0|2", "+OPL|files|256|2|1|0|-1")]
    [InlineData("reason=Other programs use it.", "reason=")]
    [InlineData("__common|files|512|", "__common|files|x|")]
    [InlineData("__common|files|512|1|1|", "__common|files|512|1|yes|")]
    [InlineData("+Pok%C3", "+Pok%C")]
    public void AListOfTheWrongFormIsNoList(string part, string instead)
    {
        Assert.Contains(part, Text, StringComparison.Ordinal);

        Assert.Throws<InvalidDataException>(() => BayPartitions.Parse(Text.Replace(part, instead, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task ThePartitionsComeWithWhatFitsAndWhatMayChange()
    {
        using var bay = new FakeLoadoutBay(disk: new BayFreeSpace(Disk40, 0))
        {
            Partitions = SomeDisk(),
            Verdicts = path => path.StartsWith("hdd0:__system/", StringComparison.Ordinal) || path.StartsWith("hdd0:__linux", StringComparison.Ordinal)
                ? new BayVerdict(BayPathClass.Never, "The PS2's own.")
                : new BayVerdict(BayPathClass.Confirm, "Loadout asks first."),
        };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var list = await client.ListPartitionsAsync();

        Assert.Equal(
            [
                new BayPartition("__system", true, 256, 1, false, false, "The PS2 starts from these files, and changing them can stop it from starting."),
                new BayPartition("__common", true, 512, 1, true, false, "OPL and other programs keep settings in __common, so Loadout keeps it."),
                new BayPartition("+OPL", true, 384, 2, true, false, OplKept),
                new BayPartition("__linux.1", false, 1024, 1, false, false, "Another system lives here, and Loadout leaves it alone."),
                new BayPartition("+Pok\u00C3\u00A9|x", true, 1024, 1, true, true, string.Empty),
            ],
            list.Partitions);
        Assert.Equal(1, list.Games);
        Assert.Equal([128, 256, 512, 1024], list.FitsMegabytes);
        Assert.Equal(1024, list.MaxPieceMegabytes);
    }

    [Fact]
    public async Task FreeSpaceAndTheListTellOneFigureOnADiskWithoutALimit()
    {
        using var bay = new FakeLoadoutBay(disk: new BayFreeSpace(Disk40, 0)) { Partitions = SomeDisk() };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var list = await client.ListPartitionsAsync();
        var space = await client.GetFreeSpaceAsync();

        // The gap of 128 MB, and all after the list's end at 4,096 MB.
        Assert.Equal((long)((Disk40 - (4096 * Mb) + (128 * Mb)) * 512), list.FreeBytes);
        Assert.Equal((ulong)list.FreeBytes, space.FreeBytes);
        Assert.Equal((ulong)list.DiskBytes, space.TotalBytes);
        Assert.Equal(0, list.LimitBytes);
    }

    [Fact]
    public async Task WithALimitFreeSpaceCountsOnlyTheRoomAfterTheListAndTheListItsGapsToo()
    {
        var limit = 5120 * Mb;
        using var bay = new FakeLoadoutBay(disk: new BayFreeSpace(Disk40, 0)) { Partitions = SomeDisk(), PartitionLimit = limit };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var list = await client.ListPartitionsAsync();
        var space = await client.GetFreeSpaceAsync();

        Assert.Equal((long)limit * 512, list.LimitBytes);
        Assert.Equal((1024L + 128) << 20, list.FreeBytes);
        Assert.Equal(1024UL << 20, space.FreeBytes);
        Assert.Equal(limit, space.TotalSectors);
        Assert.Equal([128, 256, 512, 1024], list.FitsMegabytes);
    }

    [Fact]
    public async Task RoomThatAGameLeavesIsCountedWhole()
    {
        // Two gaps of 512 MB where a game's pieces were: the driver's own figure counted them as 896 MB.
        using var bay = new FakeLoadoutBay(disk: new BayFreeSpace(4096 * Mb, 0))
        {
            Partitions =
            [
                new("__mbr", 128, FakePartitionKind.Mbr), new("__net", 128), new("__system", 256), new("__sysconf", 512),
                FakePartition.Gap(512), FakePartition.Gap(512), new("+OPL", 1024), new("__common", 1024),
            ],
        };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        Assert.Equal(1024UL << 20, (await client.GetFreeSpaceAsync()).FreeBytes);
        var list = await client.ListPartitionsAsync();
        Assert.Equal(1L << 30, list.FreeBytes);
        // Two gaps side by side are two places: nothing of 1 GB fits in one piece.
        Assert.DoesNotContain(list.FitsMegabytes, size => size > 512);
    }

    [Fact]
    public async Task AnOlderBayNeedsANewerOneForTheList()
    {
        using var older = new FakeLoadoutBay(disk: new BayFreeSpace(Disk40, 0)) { KnowsPartList = false };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", older.Port);

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.ListPartitionsAsync());

        Assert.True(error.NeedsNewerBay);
        Assert.Equal(BayWire.StatusNotImplemented, error.Status);
    }

    [Theory]
    [InlineData(BayWire.StatusIo, "The PS2's hard disk driver reported an error.")]
    [InlineData(BayWire.StatusBusy, "Loadout Bay is installing a game, so the list of the hard disk's partitions has to wait.")]
    [InlineData(BayWire.StatusNoSpace, "The PS2's hard disk has more partitions than Loadout Bay can list.")]
    public async Task AListLoadoutBayCantGiveIsItsError(int status, string message)
    {
        using var bay = new FakeLoadoutBay(disk: new BayFreeSpace(Disk40, 0)) { PartListStatus = status };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.ListPartitionsAsync());

        Assert.Equal((status, message), (error.Status, error.Message));
    }

    [Fact]
    public async Task APs2WithoutAHardDiskHasNoList()
    {
        using var bay = new FakeLoadoutBay();
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.ListPartitionsAsync());

        Assert.Equal((BayWire.StatusNoDevice, "Loadout Bay found no usable hard disk."), (error.Status, error.Message));
    }

    [Fact]
    public async Task AReplyOfTheWrongFormIsAnErrorOfTheConnection()
    {
        using var bay = new FakeLoadoutBay(disk: new BayFreeSpace(Disk40, 0)) { PartListText = "disk=80418240\nfree=1\nlimit=0\n" };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.ListPartitionsAsync());

        Assert.Equal("Loadout Bay's list of the hard disk's partitions has the wrong form.", error.Message);
    }

    // The bytes ps2/src/parts.c reads: the flags, the size, the name NUL-padded.
    [Fact]
    public void TheRequestsAreLaidOutAsLoadoutBayReadsThem()
    {
        var make = BayWire.WritePartMakeRequest("+FILES", 1024, confirmed: true);
        var remove = BayWire.WritePartRemoveRequest("+Pok\u00C3\u00A9", confirmed: false);

        Assert.Equal([1, 0, 0, 0, 0, 4, 0, 0, .. "+FILES"u8.ToArray(), .. new byte[30]], make);
        Assert.Equal([0, 0, 0, 0, .. "+Pok\u00E9"u8.ToArray(), .. new byte[30]], remove);
        Assert.Equal((44, 40), (make.Length, remove.Length));
        Assert.Equal((44U, 45U), (BayWire.CommandPartMake, BayWire.CommandPartRemove));
        Assert.Equal(1, BayWire.WritePartRemoveRequest("+OPL2", confirmed: true)[0]);
        Assert.Equal(0, BayWire.WritePartMakeRequest("+FILES", 128, confirmed: false)[0]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("A name of thirty-six bytes, one more")]
    [InlineData("+Pok\u0420")]
    [InlineData("+OPL2\0")]
    public void ANameTheRequestCantCarryIsNeverSentAsAnother(string name)
    {
        Assert.Throws<ArgumentException>(() => BayWire.WritePartRemoveRequest(name, confirmed: true));
        Assert.Throws<ArgumentException>(() => BayWire.WritePartMakeRequest(name, 128, confirmed: true));
    }

    [Fact]
    public async Task APartitionIsMadeWhereItFitsAndRemovedWithItsPieces()
    {
        using var bay = new FakeLoadoutBay(disk: new BayFreeSpace(Disk40, 0)) { Partitions = SomeDisk() };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        await client.MakePartitionAsync("+FILES", 128, confirmed: true);
        await client.MakePartitionAsync("+BIG", 1024, confirmed: true);
        await client.RemovePartitionAsync("+Pok\u00C3\u00A9|x", confirmed: true);

        Assert.Equal([(1U, 128, "+FILES"), (1U, 1024, "+BIG")], bay.PartitionsMade);
        Assert.Equal([(1U, "+Pok\u00C3\u00A9|x")], bay.PartitionsRemoved);
        Assert.Equal(new FakePartition("+FILES", 128), bay.Partitions![1]);
        Assert.Equal(new FakePartition("+BIG", 1024), bay.Partitions[^1]);
        Assert.Equal(
            ["+FILES", "__system", "__common", "+OPL", "__linux.1", "+BIG"],
            (await client.ListPartitionsAsync()).Partitions.Select(partition => partition.Name));
    }

    [Fact]
    public async Task WithoutTheUsersYesNothingChangesAndTheReasonComes()
    {
        using var bay = new FakeLoadoutBay(disk: new BayFreeSpace(Disk40, 0)) { Partitions = [.. SomeDisk(), new("+OPL2", 128)] };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var before = bay.Partitions.ToList();

        var make = await Assert.ThrowsAsync<BayGuardException>(() => client.MakePartitionAsync("+FILES", 128, confirmed: false));
        var remove = await Assert.ThrowsAsync<BayGuardException>(() => client.RemovePartitionAsync("+OPL2", confirmed: false));

        Assert.Equal((BayPathClass.Confirm, Asks, BayWire.StatusCancelled), (make.Class, make.Reason, make.Status));
        Assert.Equal("Loadout Bay makes the partition +FILES only after a yes. " + Asks, make.Message);
        Assert.Equal((BayPathClass.Confirm, Asks, BayWire.StatusCancelled), (remove.Class, remove.Reason, remove.Status));
        Assert.Equal("Loadout Bay removes the partition +OPL2 only after a yes. " + Asks, remove.Message);
        Assert.Equal([(0U, 128, "+FILES")], bay.PartitionsMade);
        Assert.Equal([(0U, "+OPL2")], bay.PartitionsRemoved);
        Assert.Equal(before, bay.Partitions);
    }

    [Fact]
    public async Task APartitionLoadoutBayKeepsIsRefusedWithItsReason()
    {
        using var bay = new FakeLoadoutBay(disk: new BayFreeSpace(Disk40, 0)) { Partitions = SomeDisk() };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var opl = await Assert.ThrowsAsync<BayGuardException>(() => client.RemovePartitionAsync("+OPL", confirmed: true));
        var game = await Assert.ThrowsAsync<BayGuardException>(() => client.RemovePartitionAsync("PP.SLUS-20043.HDL.ONE", confirmed: true));
        bay.PartitionsOnApaJail = true;
        var jail = await Assert.ThrowsAsync<BayGuardException>(() => client.MakePartitionAsync("+FILES", 128, confirmed: true));

        Assert.Equal((BayPathClass.Never, OplKept, BayWire.StatusAccessDenied), (opl.Class, opl.Reason, opl.Status));
        Assert.Equal("Loadout Bay never removes the partition +OPL. " + OplKept, opl.Message);
        Assert.Equal((BayPathClass.Never, "Games are removed on Installed Games."), (game.Class, game.Reason));
        Assert.Equal(BayPathClass.Never, jail.Class);
        Assert.Equal(
            "Loadout Bay never makes the partition +FILES. This hard disk is shared with a PC's partitions, as PSBBN sets it up, so Loadout doesn't make or remove partitions on it.",
            jail.Message);
        Assert.All((await client.ListPartitionsAsync()).Partitions, partition => Assert.Equal((false, jail.Reason), (partition.MayRemove, partition.Reason)));
        Assert.Equal(SomeDisk(), bay.Partitions);
    }

    // The disk speed test's own partition, which a test removes without asking.
    [Theory]
    [InlineData("LOADOUT.SPEEDTEST")]
    [InlineData("Loadout.SpeedTest")]
    public async Task TheSpeedTestsNameIsRefused(string name)
    {
        using var bay = new FakeLoadoutBay(disk: new BayFreeSpace(Disk40, 0)) { Partitions = SomeDisk() };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.MakePartitionAsync(name, 128, confirmed: true));

        Assert.Equal((BayWire.StatusInvalid, "Loadout couldn't make a partition of 128 MB named " + name + "."), (error.Status, error.Message));
        Assert.Equal(SomeDisk(), bay.Partitions);
    }

    [Theory]
    [InlineData(BayWire.StatusExists, "The hard disk has a partition named +FILES already.")]
    [InlineData(BayWire.StatusNoSpace, "There isn't room for a partition of 1 GB in one piece on the PS2's hard disk.")]
    [InlineData(BayWire.StatusTooLarge, "There isn't room for a partition of 1 GB in the PS2's part of this disk.")]
    [InlineData(BayWire.StatusInvalid, "Loadout couldn't make a partition of 1 GB named +FILES.")]
    [InlineData(BayWire.StatusBusy, "Loadout Bay is installing a game, so the hard disk's partitions have to wait.")]
    [InlineData(BayWire.StatusIo, "The hard disk didn't take the change, so the partition +FILES wasn't made.")]
    [InlineData(BayWire.StatusChangeHeld, "The hard disk didn't finish a change, so the partition +FILES isn't ready. It may still appear when Loadout Bay next starts: remove it then. The disk may be failing.")]
    public async Task AMakeThatFailsIsItsError(int status, string message)
    {
        using var bay = new FakeLoadoutBay(disk: new BayFreeSpace(Disk40, 0)) { Partitions = SomeDisk(), PartMakeStatus = status };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.MakePartitionAsync("+FILES", 1024, confirmed: true));

        Assert.Equal((status, message, false), (error.Status, error.Message, error.NeedsNewerBay));
        Assert.Equal((status == BayWire.StatusIo, status == BayWire.StatusChangeHeld), (error.DiskChangeFailed, error.ChangeHeld));
    }

    [Theory]
    [InlineData(BayWire.StatusNotFound, "The PS2's hard disk has no partition named +Pok\u00E9|x.")]
    [InlineData(BayWire.StatusInvalid, "Loadout couldn't remove a partition named +Pok\u00E9|x.")]
    [InlineData(BayWire.StatusBusy, "Loadout Bay is installing a game, so the hard disk's partitions have to wait.")]
    [InlineData(BayWire.StatusIo, "The hard disk didn't take the change, so the partition +Pok\u00E9|x wasn't removed whole.")]
    [InlineData(BayWire.StatusChangeHeld, "The hard disk didn't finish a change, so the partition +Pok\u00E9|x isn't removed yet. It may still go when Loadout Bay next starts: put nothing in it. The disk may be failing.")]
    public async Task ARemoveThatFailsIsItsError(int status, string message)
    {
        using var bay = new FakeLoadoutBay(disk: new BayFreeSpace(Disk40, 0)) { Partitions = SomeDisk(), PartRemoveStatus = status };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.RemovePartitionAsync("+Pok\u00C3\u00A9|x", confirmed: true));

        Assert.Equal((status, message, false), (error.Status, error.Message, error.NeedsNewerBay));
        Assert.Equal((status == BayWire.StatusIo, status == BayWire.StatusChangeHeld), (error.DiskChangeFailed, error.ChangeHeld));
    }

    // -EIO from the commands that change the disk's list says that the change wasn't made; from those that read it, nothing of
    // the kind.
    [Fact]
    public async Task AGamesDeleteOrInstallTheDiskDidntTakeIsToldFromAReadThatFails()
    {
        using var bay = new FakeLoadoutBay(disk: new BayFreeSpace(Disk40, 0)) { Partitions = SomeDisk(), PartitionListState = BayPartitionListState.Broken };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        const string Game = "PP.SLUS-20297..RTCW";
        var install = new BayInstallRequest("SLUS-20297", "SLUS_202.97", "RTCW", 1000, 0, 0x14);

        // What wasn't done, never more: a game of several pieces may have lost some, so it isn't said to be whole, and a disk isn't failing for a damaged list.
        foreach (var (change, outcome) in new (Func<Task>, string)[]
        {
            (() => client.DeleteGameAsync(Game), "the game wasn't deleted whole"), (() => client.RemoveIncompleteAsync(Game), "the incomplete install wasn't removed"),
            (() => client.InstallAsync(install, Stream.Null), "nothing was installed"),
            (() => client.MakePartitionAsync("+FILES", 128, confirmed: true), "the partition +FILES wasn't made"),
        })
        {
            Assert.Equal((BayWire.StatusIo, true, "The hard disk didn't take the change, so " + outcome + "."), await Failed(change));
        }

        foreach (var read in new Func<Task>[] { () => client.ListPartitionsAsync(), () => client.GetFreeSpaceAsync(), () => client.ListGamesAsync() })
        {
            Assert.Equal((BayWire.StatusIo, false), await Failed(read) is var (status, failed, _) ? (status, failed) : default);
        }

        async Task<(int, bool, string)> Failed(Func<Task> ask)
        {
            var error = await Assert.ThrowsAsync<LoadoutBayException>(ask);
            return (error.Status, error.DiskChangeFailed, error.Message);
        }
    }

    // Neither done nor surely not: the change may still be made, or an earlier one is.
    [Fact]
    public async Task AGamesChangeTheDiskTookOnlyAPartOfMayStillBeMade()
    {
        using var bay = new FakeLoadoutBay(disk: new BayFreeSpace(Disk40, 0))
        {
            Partitions = SomeDisk(), ListChangeStatus = BayWire.StatusChangeHeld, InstallBeginStatus = BayWire.StatusChangeHeld, FileWriteStatus = BayWire.StatusChangeHeld,
            FileDeleteStatus = BayWire.StatusChangeHeld, ElfSaveStatus = BayWire.StatusChangeHeld,
        };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        const string Game = "PP.SLUS-20297..RTCW";
        const string Took = "The hard disk didn't finish a change, so ";
        const string Failing = " The disk may be failing.";
        const string Earlier = " is about to be removed or changed by an earlier change the hard disk didn't finish, so Loadout Bay writes nothing in it. Start Loadout Bay again, then connect.";
        var install = new BayInstallRequest("SLUS-20297", "SLUS_202.97", "RTCW", 1000, 0, 0x14);

        foreach (var (change, message) in new (Func<Task>, string)[]
        {
            (() => client.DeleteGameAsync(Game), Took + "the game isn't deleted yet. It may still go when Loadout Bay next starts." + Failing),
            (() => client.RemoveIncompleteAsync(Game), Took + "the incomplete install isn't removed yet. It may still go when Loadout Bay next starts." + Failing),
            (() => client.InstallAsync(install, Stream.Null), Took + "the game isn't installed. An entry for it may still appear when Loadout Bay next starts: delete it then." + Failing),
            (() => client.WriteFileAsync(BayFolder.Cfg, "a.cfg", new byte[] { 1 }), "OPL's partition" + Earlier),
            (() => client.DeleteFileAsync(BayFolder.Cfg, "a.cfg"), "OPL's partition" + Earlier),
        })
        {
            var error = await Assert.ThrowsAsync<LoadoutBayException>(change);
            Assert.Equal((BayWire.StatusChangeHeld, true, false, false, message), (error.Status, error.ChangeHeld, error.DiskChangeFailed, error.WaitsForOpl, error.Message));
        }
    }

    [Theory]
    [InlineData("apa_held=1\n", true)]
    [InlineData("apa_held=0\n", false)]
    [InlineData("", false)]
    public void TheConsoleTellsThatTheDiskWaitsWithAChange(string line, bool held)
    {
        var info = BayConsoleInfo.Parse("opl_partition=+OPL\n" + line);

        Assert.Equal(held, info.DiskChangeHeld);
        Assert.Equal(
            "The hard disk didn't finish a change. Loadout Bay tries again at the next change, and when it next starts.", BayWire.DescribeStatus(BayWire.StatusChangeHeld));
        var news = Files.FilesTexts.ChangeWaits(info);
        Assert.Equal(held, news is not null);
        if (news is not null)
        {
            Assert.Equal(
                (Cards.CardNewsKind.Warn, "The hard disk still can't finish an earlier change",
                    "The games OPL lists still work, but nothing can be installed or removed until it can. Switch the PS2 off and on, start Loadout Bay, then connect. "
                        + "If this comes back, the hard disk is probably failing: back up your saves."),
                (news.Kind, news.Headline, news.Detail));
        }
    }

    [Fact]
    public async Task AnOlderBayNeedsANewerOneToChangePartitions()
    {
        using var older = new FakeLoadoutBay(disk: new BayFreeSpace(Disk40, 0)) { KnowsPartChanges = false };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", older.Port);

        var make = await Assert.ThrowsAsync<LoadoutBayException>(() => client.MakePartitionAsync("+FILES", 128, confirmed: true));
        var remove = await Assert.ThrowsAsync<LoadoutBayException>(() => client.RemovePartitionAsync("+OPL2", confirmed: true));

        Assert.True(make.NeedsNewerBay && remove.NeedsNewerBay);
        Assert.Equal("This Loadout Bay is too old to make or remove partitions on the PS2's hard disk. Update Loadout Bay.", make.Message);
    }
    // --- PART_REPAIR ---

    // A reply as ps2/src/parts.c writes it, with a key and a line of a later Loadout Bay among them.
    [Fact]
    public void TheCheckIsReadWithWhatALaterLoadoutBayAddsLeftOut()
    {
        var broken = BayPartitionCheck.Parse("list=repairable\nrepaired=0\nlast=4096\nno equals\ngames=12\npartitions=3\nreason=Its end = lost.\n");
        var whole = BayPartitionCheck.Parse("list=whole\nrepaired=1\ngames=12\npartitions=3\n");

        Assert.Equal(new BayPartitionCheck(BayPartitionListState.Repairable, false, 12, 3, "Its end = lost.") { Kind = BayPartitionRepairKind.End }, broken);
        Assert.Equal(new BayPartitionCheck(BayPartitionListState.Whole, true, 12, 3, string.Empty) { Kind = BayPartitionRepairKind.End }, whole);
        Assert.Equal(BayPartitionListState.Broken, BayPartitionCheck.Parse("list=broken\nrepaired=0\ngames=0\npartitions=0\nreason=x\n").State);
    }

    [Theory]
    [InlineData("")]
    [InlineData("list=mended\nrepaired=0\ngames=1\npartitions=1\nreason=x\n")]
    [InlineData("repaired=0\ngames=1\npartitions=1\n")]
    [InlineData("list=whole\ngames=1\npartitions=1\n")]
    [InlineData("list=whole\nrepaired=2\ngames=1\npartitions=1\n")]
    [InlineData("list=whole\nrepaired=0\npartitions=1\n")]
    [InlineData("list=whole\nrepaired=0\ngames=-1\npartitions=1\n")]
    [InlineData("list=whole\nrepaired=0\ngames=1\n")]
    [InlineData("list=whole\nrepaired=0\ngames=1\npartitions=1\nreason=x\n")]
    [InlineData("list=repairable\nrepaired=0\ngames=1\npartitions=1\n")]
    [InlineData("list=repairable\nrepaired=1\ngames=1\npartitions=1\nreason=x\n")]
    [InlineData("list=repairable\nrepaired=0\ngames=1\npartitions=1\nkind=other\nreason=x\n")]
    [InlineData("list=repairable\nrepaired=0\ngames=1\npartitions=1\nkind=last\nreason=x\n")]
    [InlineData("list=whole\nrepaired=1\ngames=1\npartitions=1\nkind=end\nwarning=y\n")]
    [InlineData("list=broken\nrepaired=0\ngames=1\npartitions=1\nreason=x\nwarning=y\n")]
    [InlineData("list=repairable\nrepaired=0\ngames=1\npartitions=1\nkind=gap\ngames_back=1\nreason=x\nwarning=y\n")]
    [InlineData("list=repairable\nrepaired=0\ngames=1\npartitions=1\nkind=gap\npartitions_back=1\nreason=x\nwarning=y\n")]
    [InlineData("list=repairable\nrepaired=0\ngames=1\npartitions=1\nkind=gap\ngames_back=1\npartitions_back=1\nreason=x\n")]
    [InlineData("list=whole\nrepaired=1\ngames=1\npartitions=1\nkind=last\nwarning=y\n")]
    [InlineData("list=whole\nrepaired=0\ngames=1\npartitions=1\nkind=end\n")]
    [InlineData("list=broken\nrepaired=0\ngames=1\npartitions=1\nkind=gap\ngames_back=1\npartitions_back=1\nreason=x\n")]
    public void ACheckOfTheWrongFormOffersNoRepair(string text) => Assert.Throws<InvalidDataException>(() => BayPartitionCheck.Parse(text));

    [Fact]
    public async Task AListThatLostItsEndIsCheckedAskedForAndRepaired()
    {
        using var bay = new FakeLoadoutBay(disk: new BayFreeSpace(Disk40, 0)) { Partitions = SomeDisk(), PartitionListState = BayPartitionListState.Repairable };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        Assert.Equal(BayWire.StatusIo, (await Assert.ThrowsAsync<LoadoutBayException>(() => client.ListPartitionsAsync())).Status);
        Assert.Equal(BayWire.StatusIo, (await Assert.ThrowsAsync<LoadoutBayException>(() => client.GetFreeSpaceAsync())).Status);
        var check = await client.CheckPartitionsAsync();
        var withoutTheYes = await client.RepairPartitionsAsync(confirmed: false);
        Assert.Equal((BayPartitionListState.Repairable, false, 1, 5), (check.State, check.Repaired, check.Games, check.Partitions));
        Assert.EndsWith("Loadout can repair its end.", check.Reason, StringComparison.Ordinal);
        Assert.StartsWith("If a game or a partition that Loadout can't see lies further on", check.Warning, StringComparison.Ordinal);
        Assert.Equal(check, withoutTheYes);
        Assert.Equal(BayPartitionListState.Repairable, bay.PartitionListState);

        var repaired = await client.RepairPartitionsAsync(confirmed: true);

        Assert.Equal(new BayPartitionCheck(BayPartitionListState.Whole, true, 1, 5, string.Empty) { Kind = BayPartitionRepairKind.End }, repaired);
        Assert.Equal([0U, 0U, 1U], bay.PartitionRepairs);
        Assert.Equal(1, (await client.ListPartitionsAsync()).Games);
        Assert.Equal(repaired with { Repaired = false, Kind = BayPartitionRepairKind.None }, await client.RepairPartitionsAsync(confirmed: true));
        Assert.Equal([0, 0, 0, 0], BayWire.WritePartRepairRequest(confirmed: false));
        Assert.Equal([1, 0, 0, 0], BayWire.WritePartRepairRequest(confirmed: true));
        Assert.Equal(46U, BayWire.CommandPartRepair);
    }

    [Theory]
    [InlineData(BayPartitionRepairKind.Last, 1, 5, 0, 0, "Loadout can repair the list's end.", "is there or further on")]
    [InlineData(BayPartitionRepairKind.Gap, 0, 3, 1, 2, "Loadout can close the gap and bring them back.", "in the gap itself")]
    [InlineData(BayPartitionRepairKind.Gap, 1, 5, 0, 0, "Loadout can close it.", "a later install may write over it")]
    public async Task AListThatLostAnEntryTellsWhichRepairItNeedsAndWhatThatMayLeaveOut(
        BayPartitionRepairKind kind, int games, int partitions, int gamesBack, int partitionsBack, string reason, string warning)
    {
        using var bay = new FakeLoadoutBay(disk: new BayFreeSpace(Disk40, 0))
        {
            Partitions = SomeDisk(),
            PartitionListState = BayPartitionListState.Repairable,
            PartitionRepairKind = kind,
            PartitionsAfterTheGap = (gamesBack, partitionsBack),
        };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var check = await client.CheckPartitionsAsync();
        var repaired = await client.RepairPartitionsAsync(confirmed: true);

        Assert.Equal((BayPartitionListState.Repairable, kind, games, partitions), (check.State, check.Kind, check.Games, check.Partitions));
        Assert.Equal((gamesBack, partitionsBack), (check.GamesBack, check.PartitionsBack));
        Assert.EndsWith(reason, check.Reason, StringComparison.Ordinal);
        Assert.Contains(warning, check.Warning, StringComparison.Ordinal);
        Assert.Equal(
            new BayPartitionCheck(BayPartitionListState.Whole, true, 1, 5, string.Empty) { Kind = kind, GamesBack = gamesBack, PartitionsBack = partitionsBack },
            repaired);
    }

    [Fact]
    public async Task AListLoadoutBayDoesntRepairStaysAsItIsWithItsReason()
    {
        using var bay = new FakeLoadoutBay(disk: new BayFreeSpace(Disk40, 0)) { Partitions = SomeDisk(), PartitionListState = BayPartitionListState.Broken };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var broken = await client.RepairPartitionsAsync(confirmed: true);
        bay.PartitionListState = BayPartitionListState.Repairable;
        bay.PartitionsOnApaJail = true;
        var jail = await client.RepairPartitionsAsync(confirmed: true);

        Assert.Equal((BayPartitionListState.Broken, false, bay.BrokenPartitionListReason), (broken.State, broken.Repaired, broken.Reason));
        Assert.Equal((BayPartitionListState.Broken, false), (jail.State, jail.Repaired));
        Assert.StartsWith("This hard disk is shared with a PC's partitions", jail.Reason, StringComparison.Ordinal);
        Assert.Equal(BayPartitionListState.Repairable, bay.PartitionListState);
    }

    [Theory]
    [InlineData(BayWire.StatusIo, false, "The PS2's hard disk driver reported an error.")]
    [InlineData(BayWire.StatusIo, true, "The repair didn't finish. Start Loadout Bay on the PS2 again, then Connect again: Loadout looks at the list once more.")]
    [InlineData(BayWire.StatusChangeHeld, true, "The repair didn't finish. Start Loadout Bay on the PS2 again, then Connect again: Loadout looks at the list once more.")]
    [InlineData(BayWire.StatusBusy, true, "Loadout Bay is installing a game, so the check of the hard disk has to wait.")]
    [InlineData(BayWire.StatusNoDevice, false, "Loadout Bay found no usable hard disk.")]
    public async Task ACheckThatFailsIsItsError(int status, bool confirmed, string message)
    {
        using var bay = new FakeLoadoutBay(disk: new BayFreeSpace(Disk40, 0)) { PartRepairStatus = status };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.RepairPartitionsAsync(confirmed));

        Assert.Equal((status, message, false), (error.Status, error.Message, error.NeedsNewerBay));
        Assert.Equal(confirmed && status == BayWire.StatusIo, error.DiskChangeFailed);
    }

    [Fact]
    public async Task ARepairIsWaitedForAsLongAsABigDisksListTakes()
    {
        // 14 headers read for each of 2,000 entries, 12 ms a read, and half as much again.
        Assert.InRange(LoadoutBayClient.PartitionRepairTimeout, TimeSpan.FromMilliseconds(14 * 2000 * 12 * 1.5), TimeSpan.FromMinutes(15));
        using var bay = new FakeLoadoutBay(disk: new BayFreeSpace(Disk40, 0)) { Partitions = SomeDisk(), PartRepairDelay = TimeSpan.FromSeconds(5) };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        // Its own wait, not the other partition commands': one shorter than the answer ends it.
        Assert.Equal(LoadoutBayClient.PartitionRepairTimeout, client.PartitionRepairWait);
        client.PartitionRepairWait = TimeSpan.FromMilliseconds(200);
        var timedOut = await Assert.ThrowsAsync<LoadoutBayException>(() => client.CheckPartitionsAsync());

        Assert.True(timedOut.TimedOut);
    }

    [Fact]
    public async Task AnOlderBayNeedsANewerOneToCheckTheDisk()
    {
        using var older = new FakeLoadoutBay(disk: new BayFreeSpace(Disk40, 0)) { KnowsPartRepair = false };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", older.Port);

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.CheckPartitionsAsync());

        Assert.True(error.NeedsNewerBay);
        Assert.Equal("This Loadout Bay is too old to check the PS2's hard disk. Update Loadout Bay.", error.Message);
    }
}
