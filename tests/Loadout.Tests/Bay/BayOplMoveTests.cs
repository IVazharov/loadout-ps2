using System.Buffers.Binary;
using System.Text;
using Loadout.Fakes;

namespace Loadout.Bay;

/// <summary>OPL_MOVE, OPL_SWITCH, OPL_STATUS and OPL_CANCEL on the wire, and what CONSOLE_INFO and HELLO tell of them.</summary>
public sealed class BayOplMoveTests
{
    private const string Id = "0123456789abcdef";

    private static readonly DateOnly Day = new(2027, 1, 4);

    private static async Task<LoadoutBayClient> ConnectAsync(FakeLoadoutBay bay) => await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

    // Asks how the job stands until it is as wanted, giving each answer before that to seen.
    internal static async Task<OplMoveStatus> UntilAsync(LoadoutBayClient client, Func<OplMoveStatus, bool> wanted, Action<OplMoveStatus>? seen = null)
    {
        for (var asked = 0; asked < 2000; asked++)
        {
            var status = await client.GetOplMoveStatusAsync();
            if (wanted(status))
            {
                return status;
            }

            seen?.Invoke(status);
        }

        throw new InvalidOperationException("The job never came there.");
    }

    // ---- The requests ----

    [Fact]
    public void AMoveIsAskedForInOneHundredAndEightBytes()
    {
        var request = BayWire.WriteOplMoveRequest("+OPL2", 1024, "+OPL", Day, Id);

        Assert.Equal(108, request.Length);
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(request));
        Assert.Equal(1024u, BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(4)));
        Assert.Equal("+OPL2".PadRight(36, '\0'), Encoding.ASCII.GetString(request, 8, 36));
        Assert.Equal("+OPL".PadRight(36, '\0'), Encoding.ASCII.GetString(request, 44, 36));
        Assert.Equal("2027-01-04\0\0", Encoding.ASCII.GetString(request, 80, 12));
        Assert.Equal(Id, Encoding.ASCII.GetString(request, 92, 16));
    }

    [Fact]
    public void ASwitchIsAskedForWithoutASizeAndMayHaveNoDate()
    {
        var request = BayWire.WriteOplSwitchRequest("+OPL", "+OPL2", null, "ab1");

        Assert.Equal(104, request.Length);
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(request));
        Assert.Equal("+OPL".PadRight(36, '\0'), Encoding.ASCII.GetString(request, 4, 36));
        Assert.Equal("+OPL2".PadRight(36, '\0'), Encoding.ASCII.GetString(request, 40, 36));
        Assert.All(request[76..88], b => Assert.Equal(0, b));
        Assert.Equal("ab1".PadRight(16, '\0'), Encoding.ASCII.GetString(request, 88, 16));
    }

    [Theory]
    [InlineData(false, 0u)]
    [InlineData(true, 1u)]
    public void AStopAndASettleDifferInOneField(bool settle, uint what)
    {
        var request = BayWire.WriteOplCancelRequest(settle, Id);

        Assert.Equal(20, request.Length);
        Assert.Equal(what, BinaryPrimitives.ReadUInt32LittleEndian(request));
        Assert.Equal(Id, Encoding.ASCII.GetString(request, 4, 16));
    }

    [Fact]
    public void AStopOfWhicheverJobRunsHasNoIdButASettleAlwaysHasOne()
    {
        Assert.All(BayWire.WriteOplCancelRequest(settle: false, string.Empty), b => Assert.Equal(0, b));
        Assert.Throws<ArgumentException>(() => BayWire.WriteOplCancelRequest(settle: true, string.Empty));
    }

    [Theory]
    [InlineData("")]
    [InlineData("0123456789abcdef0")]
    [InlineData("a-b")]
    [InlineData("a\u00E9")]
    public void AnIdTheRecordCouldntKeepIsRefusedHere(string id)
    {
        Assert.Throws<ArgumentException>(() => BayWire.WriteOplMoveRequest("+OPL2", 1024, "+OPL", Day, id));
        Assert.Throws<ArgumentException>(() => BayWire.WriteOplSwitchRequest("+OPL2", "+OPL", Day, id));
    }

    // ---- The status ----

    private static byte[] StatusReply()
    {
        var payload = new byte[328];
        var numbers = new[] { 1, 1, 4, 1, 17, 40 };
        for (var i = 0; i < numbers.Length; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(i * 4), numbers[i]);
        }

        BinaryPrimitives.WriteInt64LittleEndian(payload.AsSpan(24), 5L << 32);
        BinaryPrimitives.WriteInt64LittleEndian(payload.AsSpan(32), 6L << 32);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(40), 4);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(44), 3);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(48), -5);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(52), 1);
        Encoding.ASCII.GetBytes(Id).CopyTo(payload, 56);
        Encoding.ASCII.GetBytes("VMC/Card%7E1.bin").CopyTo(payload, 72);
        return payload;
    }

    [Fact]
    public void TheStatusTellsTheJobTheStepAndTheEnd()
    {
        Assert.Equal(
            new OplMoveStatus(
                true, false, OplMoveStep.Compare, true, 17, 40, 5L << 32, 6L << 32, OplMoveEnd.Failed, OplMoveWhy.Differs, -5, OplNewPartition.Gone, Id, "VMC/Card%7E1.bin"),
            BayWire.ReadOplStatus(StatusReply()));
    }

    [Fact]
    public void WhatALaterLoadoutBayAddsToTheStatusIsNotTakenForSomethingElse()
    {
        var payload = StatusReply();
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(4), 2);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(8), 7);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(40), 5);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(44), 12);

        var status = BayWire.ReadOplStatus(payload);

        Assert.True(status.IsSwitch);
        Assert.Equal(OplMoveStep.None, status.Step);
        Assert.Equal(OplMoveEnd.Unknown, status.End);
        Assert.Equal(OplMoveWhy.Other, status.Why);
        Assert.Equal(OplMoveDoubt.Unknown, status.Doubt);
        Assert.Throws<InvalidDataException>(() => BayWire.ReadOplStatus(payload.AsSpan(0, 327)));
    }

    // No job ever, a job of today, and what a later Loadout Bay adds: the last is never taken for one of the others.
    [Theory]
    [InlineData(0, 0, OplMoveEnd.None, false, false, false)]
    [InlineData(1, 4, OplMoveEnd.Failed, false, false, false)]
    [InlineData(2, 2, OplMoveEnd.Done, true, false, false)]
    [InlineData(1, 5, OplMoveEnd.Unknown, false, false, true)]
    [InlineData(1, -1, OplMoveEnd.Unknown, false, false, true)]
    [InlineData(3, 2, OplMoveEnd.Done, false, true, true)]
    [InlineData(-1, 1, OplMoveEnd.Moving, false, true, true)]
    public void AJobOrAnEndItDoesntKnowTakesANewerLoadout(int job, int state, OplMoveEnd end, bool isSwitch, bool unknown, bool newer)
    {
        var payload = StatusReply();
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(4), job);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(40), state);

        var status = BayWire.ReadOplStatus(payload);

        Assert.Equal((end, isSwitch, unknown, newer), (status.End, status.IsSwitch, status.JobUnknown, status.NeedsNewerLoadout));
    }

    [Theory]
    [InlineData(9, OplMoveWhy.Record, OplMoveDoubt.None)]
    [InlineData(10, OplMoveWhy.Refused, OplMoveDoubt.MayNotLast)]
    [InlineData(11, OplMoveWhy.RefusedOrCut, OplMoveDoubt.CantTell)]
    [InlineData(12, OplMoveWhy.Other, OplMoveDoubt.Unknown)]
    [InlineData(-1, OplMoveWhy.Other, OplMoveDoubt.Unknown)]
    public void WhatIsInDoubtIsToldAlsoOfAMoveThatIsDone(int number, OplMoveWhy why, OplMoveDoubt doubt)
    {
        var payload = StatusReply();
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(40), 2);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(44), number);

        var status = BayWire.ReadOplStatus(payload);
        Assert.Equal((OplMoveEnd.Done, why, doubt), (status.End, status.Why, status.Doubt));

        var record = OplMoveRecord.Parse("ended|move|+OPL|+OPL2|1024||done|" + number + "|-5|0|ab");
        Assert.Equal((OplMoveNow.Ended, OplMoveEnd.Done, why, doubt), (record.Now, record.End, record.Why, record.Doubt));
    }

    // ---- CONSOLE_INFO and HELLO ----

    [Fact]
    public void TheConsoleTellsTheRecordThePartitionsLeftAndWhereTheyLie()
    {
        var info = BayConsoleInfo.Parse(
            "opl_partition=+OPL3\nbay_start=launcher\n"
            + "opl_move=elsewhere|move|+OPL|+OPL2|1024|2027-01-04|failed|4|-28|1|" + Id + "|a later field\n"
            + "opl_whole=+OPL\nopl_left=+OPL4|2026-12-01\nopl_left=+OPL5|\nopl_left=|2026-12-01\n"
            + "opl_at=+OPL|262144|268435456\nopl_at=+OPL4|268435456|270532608\nopl_at=+OPL5|1\nopl_at=+OPL6|5|5\n");

        Assert.Equal(
            new OplMoveRecord(OplMoveNow.Elsewhere, false, "+OPL", "+OPL2", 1024, Day, OplMoveEnd.Failed, OplMoveWhy.Pieces, -28, OplNewPartition.Gone, Id),
            info.OplMove);
        Assert.Equal("+OPL", info.OplWhole);
        Assert.Equal([new OplLeft("+OPL4", new DateOnly(2026, 12, 1)), new OplLeft("+OPL5", null)], info.OplLeft);
        Assert.Equal([new OplPlace("+OPL", 262144, 268435456), new OplPlace("+OPL4", 268435456, 270532608)], info.OplAt);
        Assert.Equal(BayStart.Launcher, info.Start);
        Assert.False(info.EndsPastOld("+OPL"));
        Assert.True(info.EndsPastOld("+OPL4"));
        Assert.True(info.EndsPastOld("+OPL5"));
        Assert.True(info.EndsPastOld("+opl"));
    }

    [Theory]
    [InlineData("stopped", OplMoveNow.Stopped)]
    [InlineData("switched", OplMoveNow.Switched)]
    [InlineData("ended", OplMoveNow.Ended)]
    [InlineData("elsewhere", OplMoveNow.Elsewhere)]
    [InlineData("later", OplMoveNow.Unknown)]
    [InlineData("", OplMoveNow.Unknown)]
    [InlineData("Unread", OplMoveNow.Unknown)]
    [InlineData("unread", OplMoveNow.Unread)]
    public void EachStateOfTheRecordIsReadAndOneOfALaterLoadoutBayIsItsOwn(string word, OplMoveNow now)
    {
        var record = OplMoveRecord.Parse(word + "|switch|+OPL2|+OPL|0||moving|0|0|0|ab");

        Assert.Equal(now, record.Now);
        Assert.Equal(now is OplMoveNow.Unread or OplMoveNow.Unknown ? string.Empty : "+OPL2", record.From);
        Assert.Null(record.Date);
    }

    [Theory]
    [InlineData("stopped")]
    [InlineData("stopped|copy|+OPL|+OPL2|1024||moving|0|0|0|ab")]
    [InlineData("stopped|move|+OPL|+OPL2|1024||paused|0|0|0|ab")]
    [InlineData("stopped|move||+OPL2|1024||moving|0|0|0|ab")]
    [InlineData("stopped|move|+OPL||1024||moving|0|0|0|ab")]
    [InlineData("stopped|move|+OPL|+OPL2|x||moving|0|0|0|ab")]
    [InlineData("stopped|move|+OPL|+OPL2|1024||moving|0|0|0|")]
    [InlineData("stopped|move|+OPL|+OPL2|1024||moving|0|0|0")]
    public void ARecordUnderstoodByHalfIsUnknown(string value) => Assert.Equal(OplMoveNow.Unknown, OplMoveRecord.Parse(value).Now);

    [Theory]
    [InlineData("ended|move|+OPL|+OPL2|1024||cancelled|0|0|1|ab", true)]
    [InlineData("ended|move|+OPL|+OPL2|1024||done|0|0|0|ab", true)]
    [InlineData("ended|switch|+OPL|+OPL2|0||cancelled|0|0|0|ab", true)]
    [InlineData("ended|move|+OPL|+OPL2|1024||cancelled|0|0|0|ab", false)]
    [InlineData("ended|move|+OPL|+OPL2|1024||cancelled|0|-119|0|ab", false)]
    [InlineData("ended|move|+OPL|+OPL2|1024||cancelled|0|0|2|ab", false)]
    [InlineData("ended|move|+OPL|+OPL2|1024||done|10|-5|0|ab", false)]
    [InlineData("ended|move|+OPL|+OPL2|1024||cancelled|11|0|1|ab", false)]
    [InlineData("ended|switch|+OPL|+OPL2|0||done|12|0|0|ab", false)]
    [InlineData("stopped|move|+OPL|+OPL2|1024||moving|0|0|1|ab", false)]
    [InlineData("unread", false)]
    [InlineData("later", false)]
    public void AnEndIsCleanWithoutADoubtAndWithoutAPartitionLeft(string value, bool clean) => Assert.Equal(clean, OplMoveRecord.Parse(value).EndedClean);

    [Fact]
    public void AReasonAStatusOrADateItCantReadIsLeftOut()
    {
        var record = OplMoveRecord.Parse("ended|move|+OPL|+OPL2|1024|4 Jan|failed|99|?|0|ab");

        Assert.Equal((OplMoveNow.Ended, OplMoveWhy.Other, 0, null), (record.Now, record.Why, record.Status, record.Date));
    }

    [Theory]
    [InlineData("none", OplMoveNow.None)]
    [InlineData("unread", OplMoveNow.Unread)]
    public void NothingAndUnreadStandAlone(string word, OplMoveNow now)
    {
        var info = BayConsoleInfo.Parse("opl_move=" + word + "\nopl_whole=+OPL\n");

        Assert.Equal(now, info.OplMove!.Now);
        Assert.Equal(string.Empty, info.OplMove.Id);
        Assert.Null(info.OplWhole);
    }

    [Theory]
    [InlineData("tag", BayStart.Tag)]
    [InlineData("restarted", BayStart.Restarted)]
    [InlineData("opl", BayStart.Opl)]
    [InlineData("launcher", BayStart.Launcher)]
    [InlineData("unknown", BayStart.Unknown)]
    [InlineData("Launcher", BayStart.Unknown)]
    public void HowLoadoutBayWasStartedIsAProofOnlyInTheWordsItKnows(string word, BayStart start) =>
        Assert.Equal(start, BayConsoleInfo.Parse("bay_start=" + word + "\n").Start);

    [Fact]
    public async Task AnOlderLoadoutBayTellsNothingAndKnowsNoneOfTheCommands()
    {
        using var bay = new FakeLoadoutBay(disk: new BayFreeSpace(1, 1)) { KnowsOplMove = false };
        using var client = await ConnectAsync(bay);

        var info = await client.GetConsoleInfoAsync();
        Assert.Null(info.OplMove);
        Assert.Null(info.OplWhole);
        Assert.Empty(info.OplLeft);
        Assert.Empty(info.OplAt);
        Assert.Equal(BayStart.Unknown, info.Start);
        foreach (var ask in new Func<Task>[]
        {
            () => client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier), () => client.SwitchOplAsync("+OPL2", "+OPL", Day, Id, OplDisk.NoEarlier),
            () => client.GetOplMoveStatusAsync(), () => client.StopOplMoveAsync(Id), () => client.SettleOplMoveAsync(Id),
        })
        {
            var refused = await Assert.ThrowsAsync<LoadoutBayException>(ask);
            Assert.True(refused.NeedsNewerBay);
            Assert.Equal("This Loadout Bay is too old to change OPL's partition. Update Loadout Bay.", refused.Message);
        }
    }

    // ---- While a job runs ----

    [Fact]
    public async Task AMoveBeginsOnTheYesAndTheGreetingTellsThatItRuns()
    {
        using var bay = OplDisk.Bay();
        using (var client = await ConnectAsync(bay))
        {
            Assert.False(client.Hello.ChangesOpl);
            await client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier);
        }

        Assert.Equal([(BayWire.CommandOplMove, "+OPL2", 1024, "+OPL", "2027-01-04", Id)], bay.OplRequests);
        using var second = await ConnectAsync(bay);
        Assert.True(second.Hello.ChangesOpl);
        Assert.True(second.Hello.HasHardDisk);
    }

    [Fact]
    public async Task EveryOtherCommandSaysWhatItWaitsForWhileAJobRuns()
    {
        const string Waits = "Loadout Bay is changing OPL's partition. Try again when it's done.";
        using var bay = OplDisk.Bay();
        using (var client = await ConnectAsync(bay))
        {
            await client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier);
            Assert.Equal(Waits, (await Assert.ThrowsAsync<LoadoutBayException>(() => client.GetFreeSpaceAsync())).Message);
        }

        using var second = await ConnectAsync(bay);
        foreach (var ask in new Func<Task>[]
        {
            () => second.GetFreeSpaceAsync(), () => second.ListGamesAsync(), () => second.GetConsoleInfoAsync(), () => second.ListPartitionsAsync(),
            () => second.ReadPathAsync("hdd0:+OPL/OPNPS2LD.ELF"), () => second.MakePartitionAsync("+X", 128, true),
            () => second.WriteFileAsync(BayFolder.Cfg, "a.cfg", new byte[] { 1 }), () => second.GetCardInfoAsync(),
            () => second.SendElfAsync("\u007FELF"u8.ToArray()), () => second.MoveOplAsync("+OPL3", 512, "+OPL", Day, "other", OplDisk.NoEarlier),
        })
        {
            var refused = await Assert.ThrowsAsync<LoadoutBayException>(ask);
            Assert.Equal(BayWire.StatusBusy, refused.Status);
            Assert.Equal(Waits, refused.Message);
        }
    }

    [Fact]
    public async Task WithNoJobABusyLoadoutBayInstallsAGame()
    {
        using var bay = OplDisk.Bay();
        bay.OplStepsPerStatus = int.MaxValue;
        using var client = await ConnectAsync(bay);
        await client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier);
        Assert.False((await client.GetOplMoveStatusAsync()).Running);
        bay.InstallOpen = true;

        // The job this connection began is over: the words are the install's again.
        var refused = await Assert.ThrowsAsync<LoadoutBayException>(() => client.ReadPathAsync("hdd0:+OPL/OPNPS2LD.ELF"));

        Assert.Equal("Loadout Bay is installing a game, so OPNPS2LD.ELF has to wait.", refused.Message);
        refused = await Assert.ThrowsAsync<LoadoutBayException>(() => client.SwitchOplAsync("+OPL", "+OPL2", Day, "two", OplDisk.NoEarlier));
        Assert.Equal("Loadout Bay is installing a game, so OPL's partition has to wait.", refused.Message);
        refused = await Assert.ThrowsAsync<LoadoutBayException>(() => client.SettleOplMoveAsync(Id));
        Assert.Equal((BayWire.StatusBusy, "Loadout Bay is installing a game, so OPL's partition has to wait."), (refused.Status, refused.Message));

        // Nothing has run since this one's start: the status is the record's, which an install keeps from being read.
        client.Dispose();
        bay.StartedBy(BayStart.Launcher);
        using var second = await ConnectAsync(bay);
        Assert.Equal(BayWire.StatusBusy, (await Assert.ThrowsAsync<LoadoutBayException>(() => second.GetOplMoveStatusAsync())).Status);
    }

    [Theory]
    [InlineData(OplMoveStep.Make, 45, true)]
    [InlineData(OplMoveStep.Copy, 45, false)]
    [InlineData(OplMoveStep.Make, 61, false)]
    public async Task TheAnswerThatWaitsForTheNewPartitionIsWaitedForLonger(OplMoveStep step, int seconds, bool answered)
    {
        using var bay = OplDisk.Bay();
        using var client = await ConnectAsync(bay);
        await client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier);
        await UntilAsync(client, status => status.Step >= step);
        var clock = new FakeClock();
        client.Clock = clock;
        bay.BeforeCommand = _ => clock.Advance(TimeSpan.FromSeconds(seconds));

        if (answered)
        {
            Assert.True((await client.GetOplMoveStatusAsync()).Running);
        }
        else
        {
            Assert.True((await Assert.ThrowsAsync<LoadoutBayException>(() => client.GetOplMoveStatusAsync())).TimedOut);
        }
    }

    [Fact]
    public async Task TheFirstStatusMayMeetTheMakeToo()
    {
        using var bay = OplDisk.Bay();
        using (var client = await ConnectAsync(bay))
        {
            await client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier);
        }

        using var second = await ConnectAsync(bay);
        var clock = new FakeClock();
        second.Clock = clock;
        bay.BeforeCommand = _ => clock.Advance(TimeSpan.FromSeconds(45));

        Assert.True((await second.GetOplMoveStatusAsync()).Running);
    }

    [Fact]
    public async Task WithoutAHardDiskNoneOfThemDoesAnything()
    {
        using var bay = new FakeLoadoutBay();
        using var client = await ConnectAsync(bay);
        foreach (var ask in new Func<Task>[]
        {
            () => client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier), () => client.GetOplMoveStatusAsync(), () => client.SettleOplMoveAsync(Id),
        })
        {
            var refused = await Assert.ThrowsAsync<LoadoutBayException>(ask);
            Assert.Equal((BayWire.StatusNoDevice, "Loadout Bay found no usable hard disk."), (refused.Status, refused.Message));
        }

        Assert.Null((await client.GetConsoleInfoAsync()).OplMove);
    }

    // ---- The refusals ----

    [Fact]
    public async Task ARefusalOfTheGuardCarriesItsReason()
    {
        using var bay = OplDisk.Bay();
        bay.PartitionsOnApaJail = true;
        using var client = await ConnectAsync(bay);

        var refused = await Assert.ThrowsAsync<BayGuardException>(() => client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier));

        Assert.Equal(BayPathClass.Never, refused.Class);
        Assert.StartsWith("This hard disk is shared", refused.Message, StringComparison.Ordinal);
        Assert.Equal(refused.Reason, refused.Message);
        Assert.False(bay.OplJobRuns);
    }

    [Fact]
    public async Task EachRefusalOfABeginSaysWhatIsInTheWay()
    {
        static void Fill(FakeLoadoutBay bay, int files)
        {
            for (var i = 0; i < files; i++)
            {
                bay.PathFiles["hdd0:__common/OPL/other-program-" + i + ".cfg"] = [1];
            }
        }

        async Task Refused(int status, string message, Action<FakeLoadoutBay> before, Func<LoadoutBayClient, Task>? ask = null, string? from = null)
        {
            using var bay = OplDisk.Bay();
            if (from is not null)
            {
                bay.PathFiles[FakeLoadoutBay.OplSettingPath] = System.Text.Encoding.ASCII.GetBytes("hdd_partition=" + from + "\n");
            }

            before(bay);
            using var client = await ConnectAsync(bay);
            var refused = await Assert.ThrowsAnyAsync<LoadoutBayException>(() => ask?.Invoke(client) ?? client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier));
            Assert.Equal((status, message), (refused.Status, refused.Message));
            Assert.False(bay.OplJobRuns);
            Assert.False(bay.PathFiles.ContainsKey(FakeLoadoutBay.OplRecordPath));
        }

        await Refused(
            BayWire.StatusStale, "OPL uses another partition than Loadout read, so Loadout Bay left OPL's partitions as they are.",
            bay => bay.PathFiles[FakeLoadoutBay.OplSettingPath] = "hdd_partition=+OPL9\n"u8.ToArray());
        await Refused(BayWire.StatusExists, "The hard disk has a partition named +OPL2 already.", bay => bay.Partitions!.Add(new FakePartition("+OPL2", 128)));
        await Refused(
            BayWire.StatusAccessDenied,
            "Loadout can't read __common, where OPL's setting would be, so it leaves the hard disk's partitions as they are. OPL works as before.",
            bay => bay.CommonHasNoFiles = true);
        await Refused(
            BayWire.StatusAccessDenied, "Loadout can't tell where OPL keeps its files. Switch the PS2 off and on, start Loadout Bay, then connect.",
            bay =>
            {
                bay.OplSettingUnreadable = true;
                bay.Partitions!.Add(new FakePartition("+OPL3", 1024));
            });
        await Refused(
            BayWire.StatusAccessDenied,
            "Loadout Bay can't tell which partition it was started from, so Loadout leaves OPL's partitions as they are. Start Loadout Bay from the PS2's menu, then connect.",
            bay => bay.BayPlaceUnknown = true);
        await Refused(
            BayWire.StatusAccessDenied, "OPL goes back only to a partition it used before, or to one that Loadout finished copying.",
            _ => { }, client => client.SwitchOplAsync("+MEDIA", "+OPL", Day, Id, OplDisk.NoEarlier));
        const string Full =
            "OPL's settings folder, __common/OPL, has no safe room for this change. Deleting files there can help, the newest first.";
        await Refused(-139, Full, bay => Fill(bay, 36));
        await Refused(-139, Full, bay => Fill(bay, 60), client => client.SwitchOplAsync("+OPL", "+OPL2", Day, Id, OplDisk.NoEarlier), from: "+OPL2");
        await Refused(
            -139,
            "OPL's settings folder, __common/OPL, grew too big to change OPL's partition safely. Deleting files there no longer helps. OPL works as before, but Loadout can't change its partition on this PS2.",
            bay => bay.OplFolderGrew = true);
        await Refused(BayWire.StatusExists, "The hard disk has a partition named +OPL2 already.", bay => bay.Partitions!.Add(new FakePartition("+opl2", 128)));
        await Refused(
            BayWire.StatusTooLarge, "This hard disk can't have a partition of that size.",
            _ => { }, client => client.MoveOplAsync("+OPL2", 2048, "+OPL", Day, Id, OplDisk.NoEarlier));
        await Refused(
            BayWire.StatusTooLarge, "The hard disk has no free place in one piece for a partition of that size.",
            bay => bay.Partitions!.Add(new FakePartition("PP.SLUS-20312..GAME", 38 * 1024, FakePartitionKind.Game)));
        await Refused(
            BayWire.StatusTooLarge,
            "Loadout couldn't read where new partitions are safe on this hard disk, so it makes none.", bay => bay.SafeLimitUnknown = true);
        await Refused(
            BayWire.StatusInvalid, "Loadout Bay can't change OPL's partition to +OPL.",
            bay => bay.Partitions!.RemoveAll(partition => partition.Name == "+OPL"), client => client.MoveOplAsync("+OPL", 1024, "+OPL2", Day, Id, OplDisk.NoEarlier), from: "+OPL2");

        // A name that is taken comes before a size without a place, and that before +OPL as a new name.
        await Refused(
            BayWire.StatusExists, "The hard disk has a partition named +OPL already.", _ => { }, client => client.MoveOplAsync("+OPL", 2048, "+OPL2", Day, Id, OplDisk.NoEarlier), from: "+OPL2");
        await Refused(BayWire.StatusInvalid, "Loadout Bay can't change OPL's partition to OPL2.", _ => { }, client => client.MoveOplAsync("OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier));
    }

    // OPL_MOVE's -EFBIG without a reason isn't a game's.
    [Fact]
    public async Task ASizeWithoutAPlaceIsNeverToldAsAGames()
    {
        using var bay = OplDisk.Bay();
        bay.OplReasonsLeftOut = true;
        using var client = await ConnectAsync(bay);

        var refused = await Assert.ThrowsAsync<LoadoutBayException>(() => client.MoveOplAsync("+OPL2", 2048, "+OPL", Day, Id, OplDisk.NoEarlier));

        Assert.Equal((BayWire.StatusTooLarge, "The hard disk has no place for a partition of that size."), (refused.Status, refused.Message));
    }

    // Both the record of a cut change that doesn't know OPL's setting and a setting that names no partition for sure are told by
    // Loadout Bay as if it couldn't read which one OPL uses. CONSOLE_INFO tells that it was read.
    [Theory]
    [InlineData("hdd_partition=+OPL\nx=1\n", true)]
    [InlineData("#hdd_partition=+OPL\n", false)]
    public async Task ASettingThatWasReadButIsntKnownIsntToldAsUnread(string setting, bool cut)
    {
        const string Truth = "OPL's setting on the hard disk isn't written as Loadout knows it, so Loadout leaves OPL's partitions as they are.";
        using var bay = cut ? await CutAsync() : OplDisk.Bay();
        bay.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes(setting);
        using var client = await ConnectAsync(bay);
        var info = await client.GetConsoleInfoAsync();
        Assert.Equal((OplMoveNow.Unread, OplSetting.Named, "+OPL"), (info.OplMove!.Now, info.OplSetting, info.OplPartition));

        var refused = await Assert.ThrowsAsync<BayGuardException>(() => client.MoveOplAsync("+OPL3", 1024, "+OPL", Day, "two", OplDisk.NoEarlier));

        Assert.Equal((BayWire.StatusAccessDenied, Truth, Truth), (refused.Status, refused.Reason, refused.Message));

        // Nor is another failure, as of the disk, told as that.
        bay.OplFailsWith = BayWire.StatusIo;
        var failed = await Assert.ThrowsAsync<LoadoutBayException>(() => client.MoveOplAsync("+OPL3", 1024, "+OPL", Day, "two", OplDisk.NoEarlier));
        Assert.Equal((BayWire.StatusIo, BayWire.DescribeStatus(BayWire.StatusIo)), (failed.Status, failed.Message));
        bay.OplFailsWith = 0;

        // To where OPL is there is nothing to refuse but the settle, whose error isn't the disk's.
        if (cut)
        {
            var stays = await Assert.ThrowsAsync<LoadoutBayException>(() => client.SwitchOplAsync("+OPL", "+OPL", Day, "two", OplDisk.NoEarlier));
            Assert.Equal((BayWire.StatusIo, Truth), (stays.Status, stays.Message));

            // Nor does what the change holds until then wait for the PS2 to be switched off and on, which wouldn't help.
            var held = await Assert.ThrowsAsync<LoadoutBayException>(() => client.RemovePartitionAsync("+OPL2", confirmed: true));
            Assert.Equal((BayBusyWith.OplNotKnown, Truth), (held.BusyWith, held.Message));
        }
    }

    // A setting that is lost while a question is open: the way out is the choice, not a new connection.
    [Fact]
    public async Task ASettingLostMeanwhileIsToldAsThat()
    {
        using var bay = OplDisk.Bay();
        bay.PathFiles[FakeLoadoutBay.OplSettingPath] = "x"u8.ToArray();
        using var client = await ConnectAsync(bay);

        var refused = await Assert.ThrowsAsync<BayGuardException>(() => client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier));

        Assert.Equal("OPL's setting is lost. First choose the partition that has OPL's files.", refused.Message);
    }

    // Without Loadout Bay's reason the refusal still says what is so.
    [Fact]
    public async Task ARefusalWithoutAReasonSaysThatNothingWasChanged()
    {
        using var bay = OplDisk.Bay();
        bay.PartitionsOnApaJail = true;
        bay.OplReasonsLeftOut = true;
        using var client = await ConnectAsync(bay);

        var refused = await Assert.ThrowsAsync<BayGuardException>(() => client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier));

        Assert.Equal("Loadout Bay left OPL's partition as it is.", refused.Message);
    }

    [Fact]
    public async Task WithoutARecordToGoByASwitchBackSaysThat()
    {
        using var bay = OplDisk.Bay();
        bay.PathFiles[FakeLoadoutBay.OplRecordPath] = "id=half"u8.ToArray();
        using var client = await ConnectAsync(bay);

        var refused = await Assert.ThrowsAsync<BayGuardException>(() => client.SwitchOplAsync("+MEDIA", "+OPL", Day, Id, OplDisk.NoEarlier));

        Assert.Equal(
            "Loadout can't tell which partitions OPL used before, so it doesn't switch OPL to another one.", refused.Reason);
    }

    // The PS2's own reason stays where CONSOLE_INFO tells the same state for another cause, or from a Loadout Bay that doesn't tell it apart.
    [Theory]
    [InlineData("0.12.0", "This hard disk is shared", true, false, false)]
    [InlineData("0.12.0", "Loadout Bay can't tell which partition it was started from", false, true, false)]
    [InlineData("0.12.0", "Loadout can't tell where OPL keeps its files. Switch the PS2 off and on", false, false, true)]
    [InlineData("0.12.0-dev.352", "Loadout couldn't read which partition OPL uses", false, false, false)]
    public async Task AnyOtherReasonIsToldAsThePs2GivesIt(string version, string reason, bool jail, bool placeUnknown, bool unreadable)
    {
        using var bay = OplDisk.Bay(version: version);
        bay.PathFiles[FakeLoadoutBay.OplSettingPath] = "#hdd_partition=+OPL\n"u8.ToArray();
        bay.OplSettingUnreadable = unreadable;
        bay.Partitions!.Add(new FakePartition("+OPL3", 1024));
        if (jail || placeUnknown)
        {
            bay.PathFiles[FakeLoadoutBay.OplSettingPath] = "hdd_partition=+OPL\n"u8.ToArray();
            bay.PathFiles[FakeLoadoutBay.OplRecordPath] = "id=half"u8.ToArray();
        }

        bay.PartitionsOnApaJail = jail;
        bay.BayPlaceUnknown = placeUnknown;
        using var client = await ConnectAsync(bay);

        var refused = await Assert.ThrowsAsync<BayGuardException>(() => client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier));

        Assert.StartsWith(reason, refused.Reason, StringComparison.Ordinal);
    }

    // The reasons Loadout puts its own words for, or adds what to do to, as Loadout Bay has them.
    [Fact]
    public void TheReasonsReplacedAreLoadoutBaysOwn()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir!.FullName, "Loadout.slnx")))
        {
            dir = dir.Parent;
        }

        var source = System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(Path.Combine(dir.FullName, "ps2", "src", "opljob.c")), @"\s*\\\r?\n\s*", " ");
        Assert.Contains("#define UNKNOWN_REASON \"" + LoadoutBayClient.OplUnknownReason + "\"", source, StringComparison.Ordinal);
        Assert.Contains("#define TARGET_REASON \"" + LoadoutBayClient.OplTargetReason + "\"", source, StringComparison.Ordinal);
        Assert.Contains("#define START_REASON \"" + LoadoutBayClient.OplStartReason + "\"", source, StringComparison.Ordinal);
        Assert.Contains("#define STUCK_REASON \"" + LoadoutBayClient.OplStuckReason + "\"", source, StringComparison.Ordinal);
    }

    // ---- Whether the job runs ----

    private static Task<OplMoveRecord?> Begin(LoadoutBayClient client, bool isSwitch, Action<OplMoveRecord>? earlier = null, CancellationToken token = default) => isSwitch
        ? client.SwitchOplAsync("+OPL", "+OPL2", Day, "two", earlier ?? OplDisk.NoEarlier, token)
        : client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, "two", earlier ?? OplDisk.NoEarlier, token);

    // OPL on +OPL2, so that it can be switched back.
    private static async Task<FakeLoadoutBay> MovedAsync()
    {
        var bay = OplDisk.Bay();
        using (var client = await ConnectAsync(bay))
        {
            await client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier);
            await UntilAsync(client, status => !status.Running);
        }

        return bay;
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task WithoutAnAnswerNobodyKnowsWhetherTheJobRuns(bool isSwitch, bool does)
    {
        using var bay = isSwitch ? await MovedAsync() : OplDisk.Bay();
        using var client = await ConnectAsync(bay);
        bay.Commands.Clear();
        bay.HangUpOn = (isSwitch ? BayWire.CommandOplSwitch : BayWire.CommandOplMove, 1);
        bay.HangUpAfterDoing = does;

        var lost = await Assert.ThrowsAsync<LoadoutBayException>(() => Begin(client, isSwitch));

        Assert.Equal((true, true, false, 0), (lost.OplMayRun, lost.NoAnswer, lost.TimedOut, lost.Status));
        Assert.Equal("The connection to Loadout Bay was lost. The PS2 may be changing OPL's partition all the same: leave it on, and connect again.", lost.Message);
        Assert.Equal(does, bay.OplJobRuns);

        // On that connection nothing is asked for any more, so nothing more can run.
        var asked = bay.Commands.Count;
        lost = await Assert.ThrowsAsync<LoadoutBayException>(() => Begin(client, isSwitch));
        Assert.Equal((false, false, asked), (lost.OplMayRun, lost.NoAnswer, bay.Commands.Count));
    }

    [Fact]
    public async Task AnAnswerThatComesTooLateLeavesItOpenToo()
    {
        using var bay = OplDisk.Bay();
        using var client = await ConnectAsync(bay);
        var clock = new FakeClock();
        client.Clock = clock;
        bay.BeforeCommand = _ => clock.Advance(TimeSpan.FromSeconds(121));

        var late = await Assert.ThrowsAsync<LoadoutBayException>(() => Begin(client, isSwitch: false));

        Assert.Equal((true, true, true), (late.OplMayRun, late.NoAnswer, late.TimedOut));
    }

    [Fact]
    public async Task AReplyThatIsntLoadoutBaysLeavesItOpenToo()
    {
        using var bay = OplDisk.Bay();
        using var client = await ConnectAsync(bay);
        bay.ReplyMagic = 0x01020304;

        var lost = await Assert.ThrowsAsync<LoadoutBayException>(() => Begin(client, isSwitch: false));

        Assert.Equal((true, true, false), (lost.OplMayRun, lost.NoAnswer, lost.TimedOut));
        Assert.True(bay.OplJobRuns);
    }

    [Fact]
    public async Task ARefusalNeverLeavesItOpen()
    {
        using var bay = OplDisk.Bay();
        bay.Partitions!.Add(new FakePartition("+OPL2", 128));
        using var client = await ConnectAsync(bay);

        var refused = await Assert.ThrowsAsync<LoadoutBayException>(() => Begin(client, isSwitch: false));

        Assert.Equal((BayWire.StatusExists, false, false), (refused.Status, refused.OplMayRun, refused.NoAnswer));
    }

    // Before the request a cancel ends it; after it the answer tells, and the caller stops the job.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACancelNeverLeavesItOpen(bool before)
    {
        using var bay = OplDisk.Bay();
        using var client = await ConnectAsync(bay);
        using var cancel = new CancellationTokenSource();
        if (before)
        {
            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Begin(client, false, token: cancel.Token));
            Assert.Empty(bay.OplRequests);
        }
        else
        {
            bay.BeforeCommand = _ => cancel.Cancel();
            Assert.Null(await Begin(client, false, token: cancel.Token));
        }

        Assert.Equal(!before, bay.OplJobRuns);
        Assert.Equal(!before, (await client.GetOplMoveStatusAsync()).Running);
    }

    // ---- An earlier change that was cut ----

    // Loadout Bay asks for the settle before it looks at the name and the room, so the cut change's own partition stands in no new one's way.
    [Fact]
    public async Task AnEarlierChangesPartitionGivesItsNameAndItsPlace()
    {
        using var bay = await CutAsync();
        bay.Partitions!.Add(new FakePartition("PP.SLUS-20312..GAME", 36 * 1024, FakePartitionKind.Game));
        using var client = await ConnectAsync(bay);
        Assert.DoesNotContain(1024, (await client.ListPartitionsAsync()).FitsMegabytes);
        var earlier = new List<OplMoveRecord>();

        Assert.Null(await client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, "two", earlier.Add));

        Assert.Equal((OplMoveNow.Ended, Id, true), (Assert.Single(earlier).Now, earlier[0].Id, earlier[0].EndedClean));
        Assert.True(bay.OplJobRuns);
        Assert.Equal("two", (await client.GetOplMoveStatusAsync()).Id);
    }

    // What must be told first keeps the new change from beginning: a doubt about OPL's setting, or the earlier one's partition that is there.
    [Theory]
    [InlineData("doubt", 10, OplMoveDoubt.MayNotLast, OplNewPartition.Gone)]
    [InlineData("doubt", 11, OplMoveDoubt.CantTell, OplNewPartition.Gone)]
    [InlineData("there", 0, OplMoveDoubt.None, OplNewPartition.MayBeThere)]
    [InlineData("kept", 0, OplMoveDoubt.None, OplNewPartition.Kept)]
    public async Task ASettleThatLeavesSomethingToTellBeginsNothing(string leaves, int why, OplMoveDoubt doubt, OplNewPartition became)
    {
        using var bay = await CutAsync(readyFirst: leaves == "kept");
        bay.PartRemoveStatus = leaves == "there" ? BayWire.StatusIo : 0;
        var record = Encoding.ASCII.GetString(bay.PathFiles[FakeLoadoutBay.OplRecordPath]);
        bay.PathFiles[FakeLoadoutBay.OplRecordPath] = Encoding.ASCII.GetBytes(record.Replace("\nwhy=0\n", "\nwhy=" + why + "\n", StringComparison.Ordinal));
        using var client = await ConnectAsync(bay);
        bay.OplRequests.Clear();
        var earlier = new List<OplMoveRecord>();

        var settled = await client.MoveOplAsync("+OPL3", 512, "+OPL", Day, "two", earlier.Add);

        Assert.Equal((OplMoveNow.Ended, Id, doubt, became), (settled!.Now, settled.Id, settled.Doubt, settled.NewOne));
        Assert.Same(settled, Assert.Single(earlier));
        Assert.False(bay.OplJobRuns);
        Assert.Single(bay.OplRequests);

        // The person hears of it, says yes again, and the change goes on.
        bay.PartRemoveStatus = 0;
        Assert.Null(await client.MoveOplAsync("+OPL3", 512, "+OPL", Day, "two", OplDisk.NoEarlier));
        Assert.True(bay.OplJobRuns);
    }

    [Fact]
    public async Task ACutSwitchThatEndsCleanGoesOnToTheNew()
    {
        using var bay = await MovedAsync();
        using (var first = await ConnectAsync(bay))
        {
            await first.SwitchOplAsync("+OPL", "+OPL2", Day, "back", OplDisk.NoEarlier);
        }

        bay.CutOplJobAfter(3);
        bay.StepOplJob(100);
        Assert.True(bay.WasCut);
        using var client = await ConnectAsync(bay);
        var earlier = new List<OplMoveRecord>();

        Assert.Null(await Begin(client, isSwitch: true, earlier.Add));

        Assert.Equal((true, "back", OplMoveEnd.Cancelled), (Assert.Single(earlier).IsSwitch, earlier[0].Id, earlier[0].End));
        Assert.True(bay.OplJobRuns);
    }

    // The settle's own answer that is lost, or the look after it: the caller has the record as it was before, which says that how it
    // ended isn't known, and the new change surely doesn't run.
    [Theory]
    [InlineData(BayWire.CommandOplCancel, 1)]
    [InlineData(BayWire.CommandConsoleInfo, 2)]
    public async Task ASettleWhoseEndIsntReadIsHandedOverAsItWasBefore(uint command, int request)
    {
        using var bay = await CutAsync();
        using var client = await ConnectAsync(bay);
        bay.Commands.Clear();
        bay.OplRequests.Clear();
        bay.HangUpOn = (command, request);
        bay.HangUpAfterDoing = true;
        var earlier = new List<OplMoveRecord>();

        var lost = await Assert.ThrowsAsync<LoadoutBayException>(() => client.MoveOplAsync("+OPL3", 1024, "+OPL", Day, "two", earlier.Add));

        Assert.Equal((true, false), (lost.NoAnswer, lost.OplMayRun));
        Assert.Equal((OplMoveNow.Stopped, Id, false), (Assert.Single(earlier).Now, earlier[0].Id, earlier[0].EndedClean));
        Assert.Single(bay.OplRequests);
        Assert.DoesNotContain(bay.Partitions!, partition => partition.Name == "+OPL2");
        Assert.False(bay.OplJobRuns);
    }

    [Fact]
    public async Task ACancelInTheSettleBeginsNothingAndHandsItsEndOver()
    {
        using var bay = await CutAsync();
        using var client = await ConnectAsync(bay);
        using var cancel = new CancellationTokenSource();
        bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandOplCancel)
            {
                cancel.Cancel();
            }
        };
        var earlier = new List<OplMoveRecord>();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.MoveOplAsync("+OPL3", 1024, "+OPL", Day, "two", earlier.Add, cancel.Token));

        Assert.Equal((OplMoveNow.Ended, OplMoveEnd.Cancelled), (Assert.Single(earlier).Now, earlier[0].End));
        Assert.False(bay.OplJobRuns);
        Assert.False((await client.GetOplMoveStatusAsync()).Running);
    }

    // A settled record outlives a refusal of the new change.
    [Fact]
    public async Task ARefusalAfterASettleKeepsItsRecord()
    {
        using var bay = await CutAsync();
        using var client = await ConnectAsync(bay);
        var earlier = new List<OplMoveRecord>();

        var refused = await Assert.ThrowsAsync<LoadoutBayException>(() => client.MoveOplAsync("+MEDIA", 1024, "+OPL", Day, "two", earlier.Add));

        Assert.Equal((BayWire.StatusExists, false), (refused.Status, refused.OplMayRun));
        Assert.Equal(OplMoveNow.Ended, Assert.Single(earlier).Now);
    }

    // One that Loadout Bay couldn't finish stays there to be settled, so there is nothing to hand over.
    [Fact]
    public async Task ASettleThatIsRefusedLeavesItsRecordWhereItIs()
    {
        using var bay = await CutAsync();
        bay.CommonIsFull = true;
        using var client = await ConnectAsync(bay);
        var earlier = new List<OplMoveRecord>();

        var refused = await Assert.ThrowsAsync<LoadoutBayException>(() => client.MoveOplAsync("+OPL3", 1024, "+OPL", Day, "two", earlier.Add));

        Assert.Equal((BayWire.StatusNoSpace, false), (refused.Status, refused.OplMayRun));
        Assert.Empty(earlier);
        Assert.Equal((OplMoveNow.Stopped, Id), ((await client.GetConsoleInfoAsync()).OplMove!.Now, (await client.GetConsoleInfoAsync()).OplMove!.Id));
    }

    // After a settle that went well: CONSOLE_INFO is refused, or tells of no hard disk any more, or the new change is still told to wait.
    [Theory]
    [InlineData("refused")]
    [InlineData("no disk")]
    [InlineData("busy")]
    public async Task WhatGoesWrongAfterASettleIsToldAsItIs(string what)
    {
        using var bay = await CutAsync();
        using var client = await ConnectAsync(bay);
        var cut = bay.PathFiles[FakeLoadoutBay.OplRecordPath];
        var settled = false;
        bay.BeforeCommand = command =>
        {
            settled |= command == BayWire.CommandOplCancel;
            if (settled && command == BayWire.CommandConsoleInfo)
            {
                bay.ConsoleInfoStatus = what == "refused" ? BayWire.StatusNoMemory : 0;
                bay.Disk = what == "no disk" ? null : bay.Disk;
            }
            else if (settled && command == BayWire.CommandOplMove && what == "busy")
            {
                bay.PathFiles[FakeLoadoutBay.OplRecordPath] = cut;
            }
        };
        var earlier = new List<OplMoveRecord>();
        Task<OplMoveRecord?> Move() => client.MoveOplAsync("+OPL3", 1024, "+OPL", Day, "two", earlier.Add);

        if (what == "no disk")
        {
            Assert.Same(await Move(), Assert.Single(earlier));
        }
        else
        {
            var failed = await Assert.ThrowsAsync<LoadoutBayException>(Move);
            Assert.Equal(
                what == "busy" ? (BayWire.StatusBusy, BayBusyWith.OplNotSettled, false) : (BayWire.StatusNoMemory, BayBusyWith.None, false),
                (failed.Status, failed.BusyWith, failed.OplMayRun));
        }

        Assert.Equal((Id, what == "busy" ? OplMoveNow.Ended : OplMoveNow.Stopped), (Assert.Single(earlier).Id, earlier[0].Now));
        Assert.False(bay.OplJobRuns);
    }

    [Theory]
    [InlineData("opl_move=paused|move|+OPL|+OPL2|1024||moving|0|0|0|ab\n")]
    [InlineData("opl_move=none\nopl_setting=another word\n")]
    [InlineData("opl_move=stopped|move|+OPL|+OPL2|1024||moving|0|0|0|ab\nopl_setting=another word\n")]
    public async Task ABusyLoadoutBayInAStateOfALaterOneIsNotToldAsAnInstall(string lines)
    {
        using var bay = await CutAsync();
        bay.ConsoleInfo += lines;
        using var client = await ConnectAsync(bay);

        foreach (var ask in new Func<Task>[]
        {
            () => client.MoveOplAsync("+OPL3", 1024, "+OPL", Day, "two", OplDisk.NoEarlier), () => client.RemovePartitionAsync("+OPL2", confirmed: true),
            () => client.WritePathAsync("hdd0:__common/OPL/new.cfg", new byte[] { 1 }, confirmed: true),
        })
        {
            var refused = await Assert.ThrowsAsync<LoadoutBayException>(ask);
            Assert.Equal(
                (BayWire.StatusBusy, BayBusyWith.OplNotKnown, "This Loadout is older than the PS2's Loadout Bay: update Loadout."), (refused.Status, refused.BusyWith, refused.Message));
        }

        Assert.DoesNotContain(BayWire.CommandOplCancel, bay.Commands);
    }

    // ---- Stop and settle ----

    // The disk's driver makes a partition in one call: a stop that meets it is answered only after that. A settle removes one, and may take longer.
    [Theory]
    [InlineData(false, 45, true)]
    [InlineData(false, 61, false)]
    [InlineData(true, 100, true)]
    [InlineData(true, 121, false)]
    public async Task AStopWaitsForTheMakeAndASettleForTheRemoval(bool settles, int seconds, bool answered)
    {
        using var bay = settles ? await CutAsync() : OplDisk.Bay();
        using var client = await ConnectAsync(bay);
        if (!settles)
        {
            await client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier);
        }

        var clock = new FakeClock();
        client.Clock = clock;
        bay.BeforeCommand = _ => clock.Advance(TimeSpan.FromSeconds(seconds));
        Task Ask() => settles ? client.SettleOplMoveAsync(Id) : client.StopOplMoveAsync(Id);

        if (answered)
        {
            await Ask();
        }
        else
        {
            var late = await Assert.ThrowsAsync<LoadoutBayException>(Ask);
            Assert.Equal((true, true, false), (late.TimedOut, late.NoAnswer, late.OplMayRun));
        }
    }

    // What the same status means to a settle, to the look at how it ended, and to a choice.
    [Fact]
    public async Task ASettlesErrorsAreItsOwn()
    {
        const string Full = "The hard disk's partition __common, where OPL's setting is, is full, so Loadout Bay couldn't finish this. Deleting files there on PS2 Setup's Files tab makes room.";
        using var bay = await CutAsync();
        bay.CommonIsFull = true;
        using var client = await ConnectAsync(bay);
        var refused = await Assert.ThrowsAsync<LoadoutBayException>(() => client.SettleOplMoveAsync(Id));
        Assert.Equal((BayWire.StatusNoSpace, Full), (refused.Status, refused.Message));

        bay.CommonIsFull = false;
        bay.OplSettingUnreadable = true;
        refused = await Assert.ThrowsAsync<LoadoutBayException>(() => client.SettleOplMoveAsync(Id));
        Assert.Equal(
            (BayWire.StatusIo, "The hard disk gave an error, so the last change of OPL's partition isn't finished yet. Switch the PS2 off and on, start Loadout Bay, then connect."),
            (refused.Status, refused.Message));
        refused = await Assert.ThrowsAsync<LoadoutBayException>(() => client.GetOplMoveStatusAsync());
        Assert.Equal((BayWire.StatusIo, "Loadout Bay can't tell how the last change of OPL's partition stands."), (refused.Status, refused.Message));

        bay.OplSettingUnreadable = false;
        bay.CommonIsFull = true;
        bay.PathFiles[FakeLoadoutBay.OplSettingPath] = "x"u8.ToArray();
        refused = await Assert.ThrowsAsync<LoadoutBayException>(() => client.ChooseOplAsync("+OPL"));
        Assert.Equal((BayWire.StatusNoSpace, Full), (refused.Status, refused.Message));
    }

    // The same failure is another thing to each command.
    [Fact]
    public async Task AFailureIsToldForWhatWasAsked()
    {
        const string Full = "The hard disk's partition __common, where OPL's setting is, is full, so Loadout Bay couldn't finish this. Deleting files there on PS2 Setup's Files tab makes room.";
        using var bay = OplDisk.Bay();
        using var client = await ConnectAsync(bay);
        Task Move() => client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier);
        Task Stays() => client.SwitchOplAsync("+OPL", "+OPL", Day, Id, OplDisk.NoEarlier);
        Task Settle() => client.SettleOplMoveAsync(Id);
        Task Stop() => client.StopOplMoveAsync(Id);

        foreach (var (status, ask, message) in new (int, Func<Task>, string)[]
        {
            (BayWire.StatusIo, Move, BayWire.DescribeStatus(BayWire.StatusIo)),
            (BayWire.StatusIo, Stays, "The hard disk gave an error, so Loadout Bay couldn't start again from +OPL. Switch the PS2 off and on, start Loadout Bay, then connect."),
            (BayWire.StatusIo, Settle, "The hard disk gave an error, so the last change of OPL's partition isn't finished yet. Switch the PS2 off and on, start Loadout Bay, then connect."),
            (BayWire.StatusIo, Stop, BayWire.DescribeStatus(BayWire.StatusIo)),
            (BayWire.StatusNoSpace, Move, "OPL's settings on the hard disk have no room for the name of another partition."),
            (BayWire.StatusNoSpace, Stays, Full),
            (BayWire.StatusNoSpace, Settle, Full),
            (BayWire.StatusChangeHeld, Stays, "The hard disk still has an earlier change to finish, which may take +OPL away, so OPL can't go there. The disk may be failing."),
            (BayWire.StatusChangeHeld, Settle, BayWire.DescribeStatus(BayWire.StatusChangeHeld)),
        })
        {
            bay.OplFailsWith = status;
            var failed = await Assert.ThrowsAsync<LoadoutBayException>(ask);
            Assert.Equal((status, message), (failed.Status, failed.Message));
        }
    }

    // What tells the two apart can't be asked: the PS2's own words stay.
    [Fact]
    public async Task WithoutConsoleInfoThePs2sReasonStays()
    {
        using var bay = OplDisk.Bay();
        bay.PathFiles[FakeLoadoutBay.OplSettingPath] = "#hdd_partition=+OPL\n"u8.ToArray();
        bay.ConsoleInfoStatus = BayWire.StatusNoMemory;
        using var client = await ConnectAsync(bay);

        var refused = await Assert.ThrowsAsync<BayGuardException>(() => client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier));

        Assert.Equal(LoadoutBayClient.OplUnknownReason, refused.Reason);
    }

    [Fact]
    public async Task AStopAndASettleNeverDoTheOthersWork()
    {
        using var bay = OplDisk.Bay();
        using var client = await ConnectAsync(bay);
        Assert.Equal(BayWire.StatusNotFound, (await Assert.ThrowsAsync<LoadoutBayException>(() => client.StopOplMoveAsync(Id))).Status);
        Assert.Equal(BayWire.StatusNotFound, (await Assert.ThrowsAsync<LoadoutBayException>(() => client.SettleOplMoveAsync(Id))).Status);

        await client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier);
        Assert.Equal(BayWire.StatusStale, (await Assert.ThrowsAsync<LoadoutBayException>(() => client.StopOplMoveAsync("another"))).Status);
        var busy = await Assert.ThrowsAsync<LoadoutBayException>(() => client.SettleOplMoveAsync(Id));
        Assert.Equal((BayWire.StatusBusy, "Loadout Bay is changing OPL's partition. Try again when it's done."), (busy.Status, busy.Message));
        Assert.True(bay.OplJobRuns);
        await UntilAsync(client, asked => asked.Step == OplMoveStep.Copy);
        await client.StopOplMoveAsync(string.Empty);
        var status = await UntilAsync(client, asked => !asked.Running);
        Assert.Equal((OplMoveEnd.Cancelled, OplMoveWhy.None, OplNewPartition.Gone), (status.End, status.Why, status.NewOne));

        // A stop that comes late settles nothing, and there is nothing to settle.
        Assert.Equal(BayWire.StatusNotFound, (await Assert.ThrowsAsync<LoadoutBayException>(() => client.StopOplMoveAsync(Id))).Status);
        Assert.Equal(BayWire.StatusNotFound, (await Assert.ThrowsAsync<LoadoutBayException>(() => client.SettleOplMoveAsync(Id))).Status);
        Assert.Equal(BayWire.StatusStale, (await Assert.ThrowsAsync<LoadoutBayException>(() => client.SettleOplMoveAsync("another"))).Status);
    }

    [Fact]
    public async Task ASwitchCantBeStopped()
    {
        using var bay = OplDisk.Bay();
        using var client = await ConnectAsync(bay);
        await client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier);
        var status = await UntilAsync(client, asked => asked.Step == OplMoveStep.Switch, before => Assert.True(before.MayCancel));
        Assert.False(status.MayCancel);
        var refused = await Assert.ThrowsAsync<LoadoutBayException>(() => client.StopOplMoveAsync(Id));

        Assert.Equal((BayWire.StatusBusy, "Loadout Bay is switching OPL to the other partition, and that can't be stopped now."), (refused.Status, refused.Message));
        status = await UntilAsync(client, asked => !asked.Running);
        Assert.Equal(OplMoveEnd.Done, status.End);
    }

    // ---- What waits for a change that isn't settled ----

    private static readonly byte[] BayElf = [0x7F, (byte)'E', (byte)'L', (byte)'F', 1, 2, 3];

    // The file that CONSOLE_INFO says the Loadout Bay of OplDisk was started from.
    private static void StartedFrom(FakeLoadoutBay bay, string file) =>
        bay.ConsoleInfo = string.Join('\n', bay.ConsoleInfo.Split('\n').Select(line => line.StartsWith("bay=", StringComparison.Ordinal) ? "bay=" + file : line));

    // A move cut in its copy, or right after its record says that the copy is whole and the switch comes next.
    private static async Task<FakeLoadoutBay> CutAsync(bool readyFirst = false)
    {
        var bay = OplDisk.Bay();
        using (var client = await ConnectAsync(bay))
        {
            await client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier);
        }

        while (readyFirst && !Encoding.ASCII.GetString(bay.PathFiles.GetValueOrDefault(FakeLoadoutBay.OplRecordPath, [])).Contains("\nready=1\n", StringComparison.Ordinal))
        {
            Assert.True(bay.StepOplJob());
        }

        bay.CutOplJobAfter(readyFirst ? 1 : 20);
        bay.StepOplJob(100_000);
        Assert.True(bay.WasCut);
        return bay;
    }

    [Fact]
    public async Task WhatACutChangeHoldsIsntToldAsAnInstall()
    {
        const string Waits = "The last change of OPL's partition was cut short. Connect again: Loadout clears that up first.";
        const string Unfinished = "+OPL2 is the unfinished copy of a change that was cut short. Connect again: Loadout removes it.";
        using var bay = await CutAsync();
        bay.PathFiles["hdd0:__common/OPL/old.cfg"] = [1];
        bay.PathFolders.Add("hdd0:__common/EMPTY");
        using var client = await ConnectAsync(bay);
        foreach (var (ask, message) in new (Func<Task>, string)[]
        {
            (() => client.WritePathAsync("hdd0:__common/OPL/new.cfg", new byte[] { 1 }, confirmed: true), Waits), (() => client.MakeFolderAsync("hdd0:__common/NEW", confirmed: true), Waits),
            (() => client.RenamePathAsync("hdd0:__common/OPL/old.cfg", "hdd0:__common/OPL/b.cfg", confirmed: true), Waits),
            (() => client.DeletePathAsync("hdd0:__common/EMPTY", confirmed: true), Waits), (() => client.RemovePartitionAsync("+OPL2", confirmed: true), Waits),

            // The settle takes the unfinished new partition away with whatever is written in it.
            (() => client.WritePathAsync("hdd0:+OPL2/new.cfg", new byte[] { 1 }, confirmed: true), Unfinished), (() => client.MakeFolderAsync("hdd0:+OPL2/NEW", confirmed: true), Unfinished),
        })
        {
            var refused = await Assert.ThrowsAsync<LoadoutBayException>(ask);
            Assert.Equal((BayWire.StatusBusy, BayBusyWith.OplNotSettled, true, message), (refused.Status, refused.BusyWith, refused.WaitsForOpl, refused.Message));
        }

        // A partition can't be made under a name of the change's either, though the disk hasn't it any more.
        bay.Partitions!.RemoveAll(one => one.Name == "+OPL2");
        var made = await Assert.ThrowsAsync<LoadoutBayException>(() => client.MakePartitionAsync("+OPL2", 128, confirmed: true));
        Assert.Equal(
            (BayWire.StatusBusy, BayBusyWith.OplNotSettled, "The last change of OPL's partition was cut short, and +OPL2 is its name. Connect again: Loadout clears that up first."),
            (made.Status, made.BusyWith, made.Message));
        await client.MakePartitionAsync("+NEW", 128, confirmed: true);

        // A file's delete makes room there, and what is elsewhere isn't held.
        await client.DeletePathAsync("hdd0:__common/OPL/old.cfg", confirmed: true);
        await client.WritePathAsync("hdd0:+MEDIA/b.txt", new byte[] { 1 }, confirmed: true);
        await client.RemovePartitionAsync("+MEDIA", confirmed: true);

        await client.SettleOplMoveAsync(Id);
        await client.WritePathAsync("hdd0:__common/OPL/new.cfg", new byte[] { 1 }, confirmed: true);
    }

    // The new partition of a move whose copy was whole stays at the settle, so it takes files as ever.
    [Fact]
    public async Task TheNewPartitionOfAWholeCopyTakesFiles()
    {
        using var bay = await CutAsync(readyFirst: true);
        using var client = await ConnectAsync(bay);

        await client.WritePathAsync("hdd0:+OPL2/new.cfg", new byte[] { 1 }, confirmed: true);
        await client.SettleOplMoveAsync(Id);

        Assert.True(bay.PathFiles.ContainsKey("hdd0:+OPL2/new.cfg"));
    }

    // With a change cut short, what it doesn't hold is told as it is: another partition while a game installs, and a Loadout Bay on the
    // USB stick, whose own file has two names there.
    [Fact]
    public async Task WhatACutChangeDoesntHoldIsntToldAsHeld()
    {
        using var bay = await CutAsync();
        bay.PathWriteStatus = _ => BayWire.StatusBusy;
        bay.ElfSaveStatus = BayWire.StatusBusy;
        StartedFrom(bay, "mass0:/loadout-bay.elf");
        bay.Partitions!.Add(new FakePartition("+OPL22", 128));
        bay.PathFolders.Add("hdd0:+OPL22");
        using var client = await ConnectAsync(bay);

        LoadoutBayException refused;
        foreach (var path in new[] { "hdd0:+MEDIA/b.txt", "hdd0:+OPL22/b.txt" })
        {
            refused = await Assert.ThrowsAsync<LoadoutBayException>(() => client.WritePathAsync(path, new byte[] { 1 }, confirmed: true));
            Assert.Equal((BayBusyWith.Install, false), (refused.BusyWith, refused.WaitsForOpl));
        }

        await client.SendElfAsync(BayElf);
        refused = await Assert.ThrowsAsync<LoadoutBayException>(() => client.SaveElfAsync());
        Assert.Equal((false, Files.FilesTexts.BayTwoNames), (refused.WaitsForOpl, refused.Message));
    }

    // A change back to a partition OPL used before makes none, so one cut short holds only __common: the settle takes no partition away.
    [Fact]
    public async Task ASwitchCutShortHoldsNoPartition()
    {
        using var bay = await MovedAsync();
        using (var first = await ConnectAsync(bay))
        {
            await first.SwitchOplAsync("+OPL", "+OPL2", Day, "back", OplDisk.NoEarlier);
        }

        bay.CutOplJobAfter(3);
        bay.StepOplJob(100);
        Assert.True(bay.WasCut);
        bay.PathWriteStatus = _ => BayWire.StatusBusy;
        using var client = await ConnectAsync(bay);
        Assert.Equal((OplMoveNow.Stopped, true, "+OPL"), (await client.GetConsoleInfoAsync()).OplMove is { } cut ? (cut.Now, cut.IsSwitch, cut.To) : default);

        foreach (var (path, held) in new[] { ("hdd0:+OPL/b.txt", false), ("hdd0:+OPL2/b.txt", false), ("hdd0:__common/b.txt", true) })
        {
            var refused = await Assert.ThrowsAsync<LoadoutBayException>(() => client.WritePathAsync(path, new byte[] { 1 }, confirmed: true));
            Assert.Equal((held ? BayBusyWith.OplNotSettled : BayBusyWith.Install, held), (refused.BusyWith, refused.WaitsForOpl));
        }
    }

    // Where the new copy of Loadout Bay writes its file: beside the one it was started from.
    [Theory]
    [InlineData("hdd0:__common/loadout-bay.elf", true)]
    [InlineData("hdd0:+OPL2/APPS/Loadout-Bay/loadout-bay.elf", true)]
    [InlineData("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf", false)]
    [InlineData("hdd0:+OPL22/loadout-bay.elf", false)]
    [InlineData("mass0:/loadout-bay.elf", false)]
    public async Task AnUpdateIsntSavedWhereACutChangeHolds(string file, bool held)
    {
        using var bay = await CutAsync();
        StartedFrom(bay, file);

        var result = await BayUpgrade.RunAsync("127.0.0.1", BayElf, save: true, port: bay.Port);

        Assert.Equal(
            (!held, !held ? null : file.StartsWith("hdd0:+OPL2/", StringComparison.Ordinal) ? "+OPL2 is the unfinished copy of a change that was cut short. Connect again: Loadout removes it."
                : "The last change of OPL's partition was cut short. Connect again: Loadout clears that up first."),
            (result.Saved, result.NotSaved));
    }

    // An install that runs then holds everything back in its own words: CONSOLE_INFO tells no cut change.
    [Fact]
    public async Task AnInstallIsStillToldAsOne()
    {
        using var bay = OplDisk.Bay();
        bay.PartRemoveStatus = BayWire.StatusBusy;
        using var client = await ConnectAsync(bay);
        var refused = await Assert.ThrowsAsync<LoadoutBayException>(() => client.RemovePartitionAsync("+MEDIA", confirmed: true));
        Assert.Equal((BayBusyWith.Install, false, "Loadout Bay is installing a game, so the hard disk's partitions have to wait."), (refused.BusyWith, refused.WaitsForOpl, refused.Message));

        // Only what OPL's change can hold is asked about again: a write on the hard disk, not on the stick.
        bay.PathWriteStatus = _ => BayWire.StatusBusy;
        bay.PathFolders.Add("mass0:/P4");
        foreach (var (path, asked, with) in new[] { ("hdd0:+MEDIA/b.txt", true, BayBusyWith.Install), ("mass0:/P4/b.txt", false, BayBusyWith.TwoNames) })
        {
            bay.Commands.Clear();
            refused = await Assert.ThrowsAsync<LoadoutBayException>(() => client.WritePathAsync(path, new byte[] { 1 }, confirmed: true));
            Assert.Equal((with, asked), (refused.BusyWith, bay.Commands.Contains(BayWire.CommandConsoleInfo)));
        }
    }

    // A change on the USB stick is kept back by a file of two names there, never by an install, which ends with the connection that
    // made it: whoever asks says so, also where the Files tab's own words aren't (PS2 Setup's save, a restore, an app's menu item).
    [Fact]
    public async Task AFileOfTwoNamesOnTheStickIsntToldAsAnInstall()
    {
        using var bay = OplDisk.Bay();
        bay.PathFolders.Add("mass0:");
        bay.PathFiles["mass0:/conf_opl.cfg"] = [1];
        bay.PathWriteStatus = _ => BayWire.StatusBusy;
        bay.PathDeleteStatus = _ => BayWire.StatusBusy;
        using var client = await ConnectAsync(bay);

        foreach (var change in new Func<Task>[]
        {
            () => client.WritePathAsync("mass0:/conf_opl.cfg", new byte[] { 2 }, confirmed: true),
            () => client.DeletePathAsync("mass0:/conf_opl.cfg", confirmed: true),
        })
        {
            var refused = await Assert.ThrowsAsync<LoadoutBayException>(change);
            Assert.Equal(
                (BayWire.StatusBusy, BayBusyWith.TwoNames, false,
                    "The USB stick lists conf_opl.cfg, or its older copy, under two names, which can happen when the PS2 goes off during a change. "
                    + "Plug the stick into this PC, right-click it in File Explorer, then Properties, Tools, Check."),
                (refused.Status, refused.BusyWith, refused.WaitsForOpl, refused.Message));
        }

        // What only reads there waits for an install alone.
        bay.PathReadStatus = _ => BayWire.StatusBusy;
        var read = await Assert.ThrowsAsync<LoadoutBayException>(() => client.ReadPathAsync("mass0:/conf_opl.cfg"));
        Assert.Equal((BayBusyWith.Install, "Loadout Bay is installing a game, so conf_opl.cfg has to wait."), (read.BusyWith, read.Message));
    }

    [Fact]
    public async Task WithOplsSettingLostWhatItMayNeedIsntRemoved()
    {
        using var bay = OplDisk.Bay();
        using var client = await ConnectAsync(bay);
        await client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier);
        await UntilAsync(client, asked => !asked.Running);
        bay.PathFiles.Remove(FakeLoadoutBay.OplSettingPath);

        var refused = await Assert.ThrowsAsync<LoadoutBayException>(() => client.RemovePartitionAsync("+OPL2", confirmed: true));

        Assert.Equal(
            (BayWire.StatusBusy, BayBusyWith.OplNotKnown, "OPL's setting is lost. First choose the partition that has OPL's files."), (refused.Status, refused.BusyWith, refused.Message));
        Assert.Contains(bay.Partitions!, one => one.Name == "+OPL2");
    }

    // The unfinished partition stays held while nobody can tell which one OPL uses, and what the switch off and on may mend says so.
    [Fact]
    public async Task WhileOplsSettingCantBeReadTheHoldSaysWhatToDo()
    {
        const string Then = " Switch the PS2 off and on, start Loadout Bay, then connect.";
        using var bay = await CutAsync();
        bay.OplSettingUnreadable = true;

        // The guard's look at the disk before it was a good one.
        bay.PartitionVerdicts = _ => new(BayPathClass.Confirm, "Loadout asks before it changes the hard disk's partitions.");
        using var client = await ConnectAsync(bay);

        foreach (var (ask, message) in new (Func<Task>, string)[]
        {
            (() => client.RemovePartitionAsync("+OPL2", confirmed: true), "Loadout Bay can't tell which partition OPL uses, so it removes none that OPL may need." + Then),
            (() => client.WritePathAsync("hdd0:+OPL2/new.cfg", new byte[] { 1 }, confirmed: true), "Loadout Bay can't tell which partition OPL uses." + Then),
        })
        {
            var refused = await Assert.ThrowsAsync<LoadoutBayException>(ask);
            Assert.Equal((BayWire.StatusBusy, BayBusyWith.OplNotKnown, message), (refused.Status, refused.BusyWith, refused.Message));
        }

        bay.Partitions!.RemoveAll(one => one.Name == "+OPL2");
        Assert.Equal(
            "Loadout Bay can't tell which partition OPL uses." + Then,
            (await Assert.ThrowsAsync<LoadoutBayException>(() => client.MakePartitionAsync("+OPL2", 128, confirmed: true))).Message);

        // Where the setting is gone instead, the choice is what helps.
        bay.OplSettingUnreadable = false;
        bay.Partitions.Add(new FakePartition("+OPL2", 1024));
        bay.PathFiles[FakeLoadoutBay.OplSettingPath] = "x"u8.ToArray();
        Assert.Equal(
            "OPL's setting is lost. First choose the partition that has OPL's files.",
            (await Assert.ThrowsAsync<LoadoutBayException>(() => client.WritePathAsync("hdd0:+OPL2/new.cfg", new byte[] { 1 }, confirmed: true))).Message);
    }

    [Fact]
    public async Task NothingIsWrittenInAPartitionTheDiskIsAboutToTakeAway()
    {
        using var bay = OplDisk.Bay();
        bay.DiskChangeWaits = true;
        bay.DiskTakes = "+MEDIA";
        using var client = await ConnectAsync(bay);

        var refused = await Assert.ThrowsAsync<LoadoutBayException>(() => client.WritePathAsync("hdd0:+MEDIA/b.txt", new byte[] { 1 }, confirmed: true));

        Assert.Equal(
            (true, "+MEDIA is about to be removed or changed by an earlier change the hard disk didn't finish, so Loadout Bay writes nothing in it. "
                + "Start Loadout Bay again, then connect."),
            (refused.ChangeHeld, refused.Message));
        Assert.False(bay.PathFiles.ContainsKey("hdd0:+MEDIA/b.txt"));

        // One that isn't in the list may come yet.
        refused = await Assert.ThrowsAsync<LoadoutBayException>(() => client.RemovePartitionAsync("+GONE", confirmed: true));
        Assert.True(refused.ChangeHeld);
        Assert.Contains("isn't removed yet", refused.Message, StringComparison.Ordinal);
    }

    // ---- What became of the new partition ----

    [Theory]
    [InlineData(1, OplNewPartition.Gone)]
    [InlineData(0, OplNewPartition.MayBeThere)]
    [InlineData(2, OplNewPartition.Kept)]
    [InlineData(3, OplNewPartition.MayBeThere)]
    public void WhatBecameOfTheNewPartitionIsOneOfThree(int number, OplNewPartition became)
    {
        var payload = StatusReply();
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(52), number);

        Assert.Equal(became, BayWire.ReadOplStatus(payload).NewOne);
        Assert.Equal(became, OplMoveRecord.Parse("ended|move|+OPL|+OPL2|1024||cancelled|0|0|" + number + "|ab").NewOne);
    }

    // Its line, by the record, whether the disk waits with a change, and whether the list has it (null: not read).
    [Theory]
    [InlineData("cancelled", 1, false, true, OplNewNow.Gone)]
    [InlineData("failed", 1, true, null, OplNewNow.Gone)]
    [InlineData("cancelled", 0, false, true, OplNewNow.There)]
    [InlineData("cancelled", 0, false, null, OplNewNow.There)]
    [InlineData("cancelled", 0, false, false, OplNewNow.Gone)]
    [InlineData("cancelled", 0, true, false, OplNewNow.Waits)]
    [InlineData("failed", 0, true, true, OplNewNow.Waits)]
    [InlineData("cancelled", 2, false, true, OplNewNow.Kept)]
    [InlineData("cancelled", 2, true, true, OplNewNow.Kept)]
    [InlineData("cancelled", 2, false, false, OplNewNow.Gone)]
    [InlineData("done", 0, false, true, OplNewNow.None)]
    [InlineData("moving", 0, true, true, OplNewNow.None)]
    public void WhatToSayOfTheNewPartitionGoesByTheRecordTheDiskAndItsList(string end, int removed, bool held, bool? listed, OplNewNow now)
    {
        var record = OplMoveRecord.Parse("ended|move|+OPL|+OPL2|1024||" + end + "|0|-119|" + removed + "|ab");
        var disk = listed is not { } there ? null : Files.OplMovePlanTests.ListOf(there ? ["+OPL", "+OPL2"] : ["+OPL"]);

        Assert.Equal(now, record.NewNow(held, disk));

        var said = Files.FilesTexts.OplNewPartitionNow(record, held, disk);
        Assert.Equal(now == OplNewNow.None, said.Length == 0);
        Assert.Equal(now == OplNewNow.Gone, said.Contains(" is gone", StringComparison.Ordinal));
        Assert.Equal(now == OplNewNow.Kept, said == "The new partition, +OPL2, is ready: switch OPL to it, or right-click it to remove it.");
        Assert.Equal(now == OplNewNow.Waits, said.StartsWith("The hard disk didn't finish a change, so the new partition, +OPL2, may still appear or go", StringComparison.Ordinal));
        Assert.Equal(OplNewNow.None, OplMoveRecord.Parse("ended|switch|+OPL|+OPL2|0||failed|0|0|0|ab").NewNow(held, disk));
    }
}
