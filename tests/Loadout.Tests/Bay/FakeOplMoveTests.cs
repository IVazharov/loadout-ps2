using System.Text;
using Loadout.Fakes;

namespace Loadout.Bay;

/// <summary>
/// The fake Loadout Bay's own job against what the real one leaves at each cut ("What the move can be cut
/// at"): the tests of Loadout's side rest on it.
/// </summary>
public sealed class FakeOplMoveTests
{
    private const string Id = "0123456789abcdef";

    // What SettleAsync says of a settle whose answer never came.
    private const int Lost = 1;

    private static readonly DateOnly Day = new(2027, 1, 4);

    private static async Task BeginAsync(FakeLoadoutBay bay, string to = "+OPL2", string from = "+OPL", string id = Id, bool isSwitch = false, List<OplMoveRecord>? earlier = null) =>
        Assert.Null(await AskAsync(bay, to, from, id, isSwitch, earlier));

    // The same, where an earlier job's record may be the answer.
    private static async Task<OplMoveRecord?> AskAsync(FakeLoadoutBay bay, string to, string from, string id, bool isSwitch, List<OplMoveRecord>? earlier)
    {
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var told = earlier is null ? OplDisk.NoEarlier : earlier.Add;
        return await (isSwitch ? client.SwitchOplAsync(to, from, Day, id, told) : client.MoveOplAsync(to, 1024, from, Day, id, told));
    }

    private static async Task<BayConsoleInfo> InfoAsync(FakeLoadoutBay bay)
    {
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        return await client.GetConsoleInfoAsync();
    }

    private static async Task<int> SettleAsync(FakeLoadoutBay bay, string id = Id)
    {
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        try
        {
            await client.SettleOplMoveAsync(id);
            return 0;
        }
        catch (LoadoutBayException ex)
        {
            return ex.Status == 0 ? Lost : ex.Status;
        }
    }

    // The record says that the copy is whole, and that the switch comes next.
    private static bool Ready(FakeLoadoutBay bay) => Record(bay).Contains("\nready=1\n", StringComparison.Ordinal);

    private static string Record(FakeLoadoutBay bay) =>
        bay.PathFiles.TryGetValue(FakeLoadoutBay.OplRecordPath, out var text) ? Encoding.ASCII.GetString(text) : string.Empty;

    private static bool Has(FakeLoadoutBay bay, string partition) => bay.Partitions!.Exists(one => one.Name == partition);

    // A restart without a tag waits for the last connection's end, which the fake hears of on its own thread.
    private static void Finish(FakeLoadoutBay bay)
    {
        bay.StepOplJob(100_000);
        Assert.True(SpinWait.SpinUntil(() => !bay.OplJobRuns, TimeSpan.FromSeconds(10)));
    }

    // The elementary steps of a whole move of OplDisk's files: a cut after more of them finds no job.
    private static async Task<int> StepsAsync(Func<FakeLoadoutBay> make, bool isSwitch = false)
    {
        using var bay = make();
        await (isSwitch ? BeginAsync(bay, "+OPL", "+OPL2", "two", isSwitch: true) : BeginAsync(bay));
        var steps = 0;
        bay.AfterOplStep = _ => steps++;
        Finish(bay);
        return steps;
    }

    private static async Task<FakeLoadoutBay> MovedAsync(bool fromStick = true)
    {
        var bay = OplDisk.Bay(fromStick);
        await BeginAsync(bay);
        Finish(bay);
        return bay;
    }

    [Fact]
    public async Task AWholeMoveLeavesTheSameFilesInBothPartitionsAndTheRecordDone()
    {
        using var bay = OplDisk.Bay();
        var before = OplDisk.Of(bay, "+OPL");
        await BeginAsync(bay);
        var steps = new List<OplMoveStep>();
        bay.AfterOplStep = steps.Add;

        Finish(bay);

        Assert.Equal(before, OplDisk.Of(bay, "+OPL"));
        Assert.Equal(before, OplDisk.Of(bay, "+OPL2"));
        Assert.Equal(Id, Encoding.ASCII.GetString(bay.PathFiles["hdd0:+OPL2/loadout-move.cfg"]));
        Assert.Equal("hdd_partition=+OPL2\r\n# Loadout's test\r\nother=1\r\n", Encoding.ASCII.GetString(bay.PathFiles[FakeLoadoutBay.OplSettingPath]));
        Assert.Equal(
            "id=0123456789abcdef\njob=move\nfrom=+OPL\nto=+OPL2\nsize_mb=1024\ndate=2027-01-04\nbefore=f3ddb4ce\nafter=1ec7bf11\nstate=done\nwhy=0\nstatus=0\nremoved=0\nleft=+OPL|2027-01-04\nend=1\n",
            Encoding.ASCII.GetString(bay.PathFiles[FakeLoadoutBay.OplRecordPath]));
        Assert.Equal(
            [OplMoveStep.List, OplMoveStep.Make, OplMoveStep.Copy, OplMoveStep.Compare, OplMoveStep.Switch], steps.Distinct());
        Assert.DoesNotContain(bay.PathFiles.Keys, path => path.StartsWith("hdd0:__common/", StringComparison.Ordinal) && path.EndsWith(".part", StringComparison.Ordinal));

        var info = await InfoAsync(bay);
        Assert.Equal("+OPL2", info.OplPartition);
        Assert.Equal(new OplMoveRecord(OplMoveNow.Ended, false, "+OPL", "+OPL2", 1024, Day, OplMoveEnd.Done, OplMoveWhy.None, 0, OplNewPartition.MayBeThere, Id), info.OplMove);
        Assert.Equal([new OplLeft("+OPL", Day)], info.OplLeft);
        Assert.Equal([new OplPlace("+OPL", 262144 * 2, 262144 * 3), new OplPlace("+OPL2", 2097152, 2097152 * 2)], info.OplAt);
        Assert.InRange(info.OplFreeBytes, 1011L << 20, (1012L << 20) - 1);
    }

    // Rows 2 to 10 (2b with a record that isn't one): the power off after every step, what the next start finds, the settle, and
    // the move again to its end.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ACutAfterAnyStepLeavesOplAWholePartitionAndASettleClearsTheRest(bool brokenRecord, bool oldFiles)
    {
        FakeLoadoutBay Make()
        {
            var bay = OplDisk.Bay();
            if (brokenRecord)
            {
                bay.PathFiles[FakeLoadoutBay.OplRecordPath] = "id=half"u8.ToArray();
            }

            bay.OplOldFiles = oldFiles ? ["somebody.txt"] : [];
            return bay;
        }

        var seen = new HashSet<string>();
        var steps = await StepsAsync(Make);
        for (var cut = 1; cut <= steps; cut++)
        {
            using var bay = Make();
            var before = OplDisk.Of(bay, "+OPL");
            await BeginAsync(bay);
            bay.CutOplJobAfter(cut);
            Assert.False(bay.StepOplJob(100_000));
            Assert.True(bay.WasCut);

            Assert.Equal(before, OplDisk.Of(bay, "+OPL"));
            var info = await InfoAsync(bay);
            var now = info.OplMove!.Now;
            Assert.Equal(now is OplMoveNow.Switched or OplMoveNow.Ended ? "+OPL2" : "+OPL", bay.OplPartitionName);
            Assert.Equal(before, OplDisk.Of(bay, bay.OplPartitionName));
            var ready = now == OplMoveNow.Stopped && Ready(bay);
            var foreign = Has(bay, "+OPL2") && bay.PathFiles.ContainsKey("hdd0:+OPL2/somebody.txt");
            seen.Add(now + (Has(bay, "+OPL2") ? foreign ? " somebody's" : ready ? " whole" : " made" : string.Empty));

            // Before the first record there is nothing to settle; a broken one can't be read.
            var settled = await SettleAsync(bay);
            Assert.Equal(
                now switch
                {
                    OplMoveNow.None or OplMoveNow.Ended => BayWire.StatusNotFound,
                    OplMoveNow.Unread => BayWire.StatusIo,
                    _ => 0,
                },
                settled);
            info = await InfoAsync(bay);
            var after = (info.OplMove!.Now, info.OplMove.End, Has(bay, "+OPL2"));
            Assert.Equal(
                now switch
                {
                    OplMoveNow.Stopped => (OplMoveNow.Ended, OplMoveEnd.Cancelled, foreign || ready),
                    OplMoveNow.Switched or OplMoveNow.Ended => (OplMoveNow.Ended, OplMoveEnd.Done, true),
                    _ => (now, OplMoveEnd.None, false),
                },
                after);
            Assert.Equal(
                now != OplMoveNow.Stopped || (foreign && !ready) ? OplNewPartition.MayBeThere : ready ? OplNewPartition.Kept : OplNewPartition.Gone, info.OplMove.NewOne);
            Assert.Equal(ready ? ["+OPL2"] : now is OplMoveNow.Switched or OplMoveNow.Ended ? ["+OPL"] : [], info.OplLeft.Select(left => left.Name));
            Assert.DoesNotContain(FakeLoadoutBay.OplSettingPath + ".part", bay.PathFiles.Keys);

            if (bay.OplPartitionName == "+OPL")
            {
                await BeginAsync(bay, "+OPL3", id: "again");
                Finish(bay);
                Assert.Equal(before, OplDisk.Of(bay, "+OPL3"));
                Assert.Equal("+OPL3", bay.OplPartitionName);
            }
        }

        var expected = new List<string> { "Stopped", "Stopped made", "Stopped whole", "Switched made", "Ended made", brokenRecord ? "Unread" : "None" };
        if (brokenRecord)
        {
            expected.Add("None");
        }

        if (oldFiles)
        {
            expected.Add("Stopped somebody's");
        }

        Assert.Equal(expected.Order(), seen.Order());
    }

    [Fact]
    public async Task ABrokenRecordIsKeptAsItsBak()
    {
        using var bay = OplDisk.Bay();
        bay.PathFiles[FakeLoadoutBay.OplRecordPath] = "id=half"u8.ToArray();
        Assert.Equal(OplMoveNow.Unread, (await InfoAsync(bay)).OplMove!.Now);

        await BeginAsync(bay);
        Finish(bay);

        Assert.Equal("id=half"u8.ToArray(), bay.PathFiles[FakeLoadoutBay.OplRecordPath + ".bak"]);
        Assert.Equal(OplMoveNow.Ended, (await InfoAsync(bay)).OplMove!.Now);
    }

    // Row 7b: the settle itself cut, at each of its steps, and settled again.
    [Theory]
    [InlineData(60, OplMoveEnd.Cancelled)]
    [InlineData(0, OplMoveEnd.Done)]
    public async Task ASettleThatIsCutGoesOnAtTheNext(int stepsFromTheEnd, OplMoveEnd end)
    {
        // The rename is the fifth step from the end: after it come the record's three and the move's last.
        var steps = await StepsAsync(() => OplDisk.Bay());
        var cutAt = stepsFromTheEnd > 0 ? 20 : steps - 3;
        for (var cut = 1; cut < 20; cut++)
        {
            using var bay = OplDisk.Bay();
            await BeginAsync(bay);
            bay.CutOplJobAfter(cutAt);
            bay.StepOplJob(100_000);
            Assert.Equal(end == OplMoveEnd.Done ? OplMoveNow.Switched : OplMoveNow.Stopped, (await InfoAsync(bay)).OplMove!.Now);

            bay.CutOplJobAfter(cut);
            var lost = await SettleAsync(bay);
            if (lost != Lost)
            {
                Assert.Equal(0, lost);
                Assert.Equal(end == OplMoveEnd.Done ? 4 : 5, cut);
                return;
            }

            // The settle's answer never came, and the next one ends it, unless it was at its last step.
            var again = await SettleAsync(bay);
            Assert.True(again is 0 or BayWire.StatusNotFound);
            var info = await InfoAsync(bay);
            Assert.Equal((OplMoveNow.Ended, end, end == OplMoveEnd.Done), (info.OplMove!.Now, info.OplMove.End, Has(bay, "+OPL2")));
        }

        Assert.Fail("The settle never came to its end.");
    }

    // Row 9b.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithoutOplsSettingNothingIsSettledOrRemoved(bool atTheSwitch)
    {
        using var bay = OplDisk.Bay();
        await BeginAsync(bay);
        if (atTheSwitch)
        {
            bay.OplSettingBreaksAtSwitch = true;
            Finish(bay);
            using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
            var status = await client.GetOplMoveStatusAsync();
            Assert.Equal((false, OplMoveEnd.Moving, OplMoveWhy.Setting), (status.Running, status.End, status.Why));
        }
        else
        {
            bay.CutOplJobAfter(20);
            bay.StepOplJob(100_000);
            bay.OplSettingUnreadable = true;
        }

        var info = await InfoAsync(bay);
        Assert.Equal((OplMoveNow.Unread, "+OPL", 0, 0), (info.OplMove!.Now, info.OplPartition, info.OplLeft.Count, info.OplAt.Count));
        Assert.Equal(BayWire.StatusIo, await SettleAsync(bay));
        Assert.True(Has(bay, "+OPL2"));

        bay.OplSettingUnreadable = false;
        Assert.Equal(atTheSwitch ? OplMoveNow.Switched : OplMoveNow.Stopped, (await InfoAsync(bay)).OplMove!.Now);
        Assert.Equal(0, await SettleAsync(bay));
        Assert.Equal(atTheSwitch, Has(bay, "+OPL2"));
    }

    // Rows 11 and 16: with a PC that watches the new copy names the job's tag, without one it was only restarted.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALoadoutBayFromTheOldPartitionStartsAgainFromTheNew(bool watched)
    {
        using var bay = OplDisk.Bay(fromStick: false, version: "0.12.0-dev.400");
        bay.StartedBy(BayStart.Launcher);
        var before = await InfoAsync(bay);
        Assert.Equal((BayStart.Launcher, "hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf"), (before.Start, before.BayPath));

        if (watched)
        {
            using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
            await client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier);
            var status = await BayOplMoveTests.UntilAsync(client, asked => asked.Step == OplMoveStep.Restart, before => Assert.True(before.Running));
            Assert.Equal((true, false, OplMoveEnd.Done), (status.Running, status.MayCancel, status.End));
            await Assert.ThrowsAsync<LoadoutBayException>(() => client.GetOplMoveStatusAsync());
        }
        else
        {
            await BeginAsync(bay);
            Finish(bay);
        }

        using var again = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        Assert.Equal((watched ? Id : string.Empty, false, "0.12.0-dev.400"), (again.Hello.RunTag, again.Hello.ChangesOpl, again.Hello.Version));
        var after = await again.GetConsoleInfoAsync();
        Assert.Equal((watched ? BayStart.Tag : BayStart.Restarted, "hdd0:+OPL2/APPS/Loadout-Bay/loadout-bay.elf"), (after.Start, after.BayPath));
        Assert.NotEqual(before.BayStarted, after.BayStarted);
        var end = await again.GetOplMoveStatusAsync();
        Assert.Equal((false, OplMoveStep.None, OplMoveEnd.Done, Id), (end.Running, end.Step, end.End, end.Id));
    }

    [Fact]
    public async Task OneStartedFromTheStickStaysAndEachPartitionHasItsOwn()
    {
        using var bay = await MovedAsync();
        var info = await InfoAsync(bay);
        Assert.Equal((BayStart.Unknown, "mass0:/loadout-bay.elf"), (info.Start, info.BayPath));

        bay.PutBay("+OPL2", "0.13.0");
        bay.StartedBy(BayStart.Launcher, "+OPL2");
        using (var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port))
        {
            Assert.Equal("0.13.0", client.Hello.Version);
        }

        bay.StartedBy(BayStart.Opl, "+OPL");
        using var old = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        Assert.Equal("0.12.0", old.Hello.Version);
        Assert.Equal(BayStart.Opl, (await old.GetConsoleInfoAsync()).Start);
    }

    [Fact]
    public async Task ARestartThatNeverComesLeavesNobodyToAnswerUntilItIsStartedByHand()
    {
        using var bay = OplDisk.Bay(fromStick: false);
        bay.NeverRestarts = true;
        await BeginAsync(bay);
        Finish(bay);
        await Assert.ThrowsAsync<LoadoutBayException>(() => LoadoutBayClient.ConnectOnceAsync("127.0.0.1", bay.Port, default));

        bay.PowerOff();

        // The menu wasn't touched: it starts the old partition's.
        var info = await InfoAsync(bay);
        Assert.Equal((BayStart.Launcher, "hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf", "+OPL2"), (info.Start, info.BayPath, info.OplPartition));

        // Finish's restart: a switch to the partition OPL uses.
        bay.NeverRestarts = false;
        await BeginAsync(bay, "+OPL2", "+OPL2", "finish", isSwitch: true);
        info = await InfoAsync(bay);
        Assert.Equal("hdd0:+OPL2/APPS/Loadout-Bay/loadout-bay.elf", info.BayPath);
        Assert.Equal(Id, info.OplMove!.Id);
    }

    [Fact]
    public async Task ARestartTakesItsTime()
    {
        using var bay = OplDisk.Bay(fromStick: false);
        bay.RestartsAfter(TimeSpan.FromMilliseconds(400));
        await BeginAsync(bay);
        Finish(bay);

        await Assert.ThrowsAsync<LoadoutBayException>(() => LoadoutBayClient.ConnectOnceAsync("127.0.0.1", bay.Port, default));
        await Task.Delay(600);
        Assert.Equal(BayStart.Restarted, (await InfoAsync(bay)).Start);
    }

    // Row 16: the connection goes, the job stays.
    [Fact]
    public async Task AConnectionThatIsLostLeavesTheJobGoingOn()
    {
        using var bay = OplDisk.Bay();
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        await client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier);
        await client.GetOplMoveStatusAsync();

        bay.DropConnection();

        await Assert.ThrowsAsync<LoadoutBayException>(() => client.GetOplMoveStatusAsync());
        Assert.True(bay.StepOplJob(3));
        using var second = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        Assert.True(second.Hello.ChangesOpl);
        Assert.Equal(Id, (await second.GetOplMoveStatusAsync()).Id);
        Finish(bay);
        Assert.Equal(OplMoveEnd.Done, (await second.GetOplMoveStatusAsync()).End);
    }

    // Row 19: Cancel wherever it still can.
    [Fact]
    public async Task ACancelAfterAnyStepTakesTheNewPartitionAwayOrComesTooLate()
    {
        var steps = await StepsAsync(() => OplDisk.Bay());
        var (cancelled, late) = (0, 0);
        for (var at = 0; at < steps; at++)
        {
            using var bay = OplDisk.Bay();
            bay.OplStepsPerStatus = 0;
            using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
            await client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier);
            bay.StepOplJob(at);
            var may = (await client.GetOplMoveStatusAsync()).MayCancel;
            try
            {
                await client.StopOplMoveAsync(Id);
                Assert.True(may);
                cancelled++;
            }
            catch (LoadoutBayException ex)
            {
                Assert.Equal((false, BayWire.StatusBusy), (may, ex.Status));
                late++;
            }

            Finish(bay);
            var status = await client.GetOplMoveStatusAsync();
            Assert.Equal(may ? (OplMoveEnd.Cancelled, OplNewPartition.Gone) : (OplMoveEnd.Done, OplNewPartition.MayBeThere), (status.End, status.NewOne));
            Assert.Equal(!may, Has(bay, "+OPL2"));
            Assert.Equal(may ? "+OPL" : "+OPL2", bay.OplPartitionName);
        }

        Assert.True(cancelled > 30 && late > 3);
    }

    // Row 20: each way a move fails, with its reason and its file.
    [Theory]
    [InlineData(OplMoveStep.List, -5, "ART", OplMoveWhy.Read)]
    [InlineData(OplMoveStep.Make, -28, "", OplMoveWhy.Make)]
    [InlineData(OplMoveStep.Copy, -5, "VMC/SLUS_200.01_0.bin", OplMoveWhy.Write)]
    [InlineData(OplMoveStep.Compare, 0, "OPNPS2LD.ELF", OplMoveWhy.Differs)]
    [InlineData(OplMoveStep.Compare, -5, "VMC/SLUS_200.01_0.bin", OplMoveWhy.Read)]
    [InlineData(OplMoveStep.Switch, -5, "", OplMoveWhy.Setting)]
    public async Task AMoveThatFailsTellsWhyAndLeavesOplWhereItWas(OplMoveStep step, int status, string path, OplMoveWhy why)
    {
        using var bay = OplDisk.Bay();
        var before = OplDisk.Of(bay, "+OPL");
        bay.FailOplStep(step, status, path);
        await BeginAsync(bay);
        Finish(bay);

        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var end = await client.GetOplMoveStatusAsync();
        Assert.Equal((false, OplMoveEnd.Failed, why, status, OplNewPartition.Gone, path), (end.Running, end.End, end.Why, end.Status, end.NewOne, end.Path));
        Assert.False(Has(bay, "+OPL2"));
        Assert.Equal(before, OplDisk.Of(bay, "+OPL"));
        var info = await client.GetConsoleInfoAsync();
        Assert.Equal(step == OplMoveStep.List ? OplMoveNow.None : OplMoveNow.Ended, info.OplMove!.Now);
        Assert.Equal("+OPL", info.OplPartition);
    }

    [Fact]
    public async Task WhatTheDiskItselfStopsIsToldToo()
    {
        async Task<OplMoveStatus> EndAsync(Action<FakeLoadoutBay> before, int steps = 0, Action<FakeLoadoutBay>? meanwhile = null)
        {
            using var bay = OplDisk.Bay();
            before(bay);
            await BeginAsync(bay);
            bay.StepOplJob(steps);
            meanwhile?.Invoke(bay);
            Finish(bay);
            using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
            Assert.Equal(bay.PartRemoveStatus != 0, Has(bay, "+OPL2"));
            return await client.GetOplMoveStatusAsync();
        }

        var room = await EndAsync(bay => bay.OplFreshZones = _ => 60);
        Assert.Equal((OplMoveWhy.Room, BayWire.StatusNoSpace, OplNewPartition.Gone), (room.Why, room.Status, room.NewOne));
        var pieces = await EndAsync(bay => bay.OplCopyPieces = path => path.EndsWith("_0.bin", StringComparison.Ordinal) ? 11 : 10);
        Assert.Equal((OplMoveWhy.Pieces, "VMC/SLUS_200.01_0.bin"), (pieces.Why, pieces.Path));
        var big = await EndAsync(bay => bay.PathSizes["hdd0:+OPL/ART/big.iso"] = 1L << 32);
        Assert.Equal((OplMoveWhy.CantCopy, BayWire.StatusTooLarge, "ART/big.iso"), (big.Why, big.Status, big.Path));
        var left = await EndAsync(bay =>
        {
            bay.PartRemoveStatus = BayWire.StatusIo;
            bay.FailOplStep(OplMoveStep.Compare, 0);
        });
        Assert.Equal((OplMoveWhy.Differs, OplNewPartition.MayBeThere), (left.Why, left.NewOne));
        var make = await EndAsync(bay => bay.PartMakeStatus = BayWire.StatusIo);
        Assert.Equal((OplMoveWhy.Make, BayWire.StatusIo, OplNewPartition.Gone), (make.Why, make.Status, make.NewOne));
        var changed = await EndAsync(
            _ => { }, 30, bay => bay.PathFiles[FakeLoadoutBay.OplSettingPath] = "hdd_partition=+MEDIA\n"u8.ToArray());
        Assert.Equal((OplMoveWhy.Setting, BayWire.StatusStale), (changed.Why, changed.Status));
    }

    // A write the hard disk refuses in the middle of the switch: nothing more is written or removed, and no answer says that all is well.
    [Theory]
    [InlineData(true, OplMoveEnd.Done, "+OPL2", OplMoveNow.Switched, OplMoveEnd.Done, false, OplMoveDoubt.MayNotLast)]
    [InlineData(false, OplMoveEnd.Moving, "+OPL", OplMoveNow.Stopped, OplMoveEnd.Cancelled, false, OplMoveDoubt.MayNotLast)]
    [InlineData(true, OplMoveEnd.Done, "+OPL2", OplMoveNow.Switched, OplMoveEnd.Done, true, OplMoveDoubt.None)]
    [InlineData(false, OplMoveEnd.Moving, "+OPL", OplMoveNow.Stopped, OplMoveEnd.Cancelled, true, OplMoveDoubt.CantTell)]
    public async Task ASwitchTheDiskRefusedIsNeverToldAsWell(
        bool done, OplMoveEnd end, string uses, OplMoveNow now, OplMoveEnd settled, bool startedAgain, OplMoveDoubt doubt)
    {
        using var bay = OplDisk.Bay(fromStick: false);
        bay.OplSwitchRefused = done;
        await BeginAsync(bay);
        Finish(bay);

        using (var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port))
        {
            var status = await client.GetOplMoveStatusAsync();
            Assert.Equal((false, end, OplMoveWhy.Refused, BayWire.StatusIo, OplNewPartition.MayBeThere), (status.Running, status.End, status.Why, status.Status, status.NewOne));
            Assert.Equal(OplMoveDoubt.MayNotLast, status.Doubt);
        }

        Assert.Equal(uses, bay.OplPartitionName);
        Assert.True(Has(bay, "+OPL2") && Has(bay, "+OPL"));

        // The record on the disk still says that the job isn't over, without the reason; the settle writes what this run of Loadout
        // Bay knows, or after another start what the disk shows. It never started again by itself: that would lose the reason.
        if (startedAgain)
        {
            bay.PowerOff();
        }

        var info = await InfoAsync(bay);
        Assert.Equal((now, OplMoveEnd.Moving), (info.OplMove!.Now, info.OplMove.End));
        Assert.Equal(0, await SettleAsync(bay));
        info = await InfoAsync(bay);
        Assert.Equal((OplMoveNow.Ended, settled), (info.OplMove!.Now, info.OplMove.End));
        Assert.Equal(doubt, info.OplMove.Doubt);
        Assert.Equal("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf", info.BayPath);
    }

    [Theory]
    [InlineData(false, OplMoveEnd.Done)]
    [InlineData(true, OplMoveEnd.Failed)]
    public async Task ARefusedWriteBesideTheSettingStandsAboveEveryOtherReason(bool fails, OplMoveEnd end)
    {
        using var bay = OplDisk.Bay();
        bay.OplWritesRefused = true;
        if (fails)
        {
            bay.FailOplStep(OplMoveStep.Compare, 0, "OPNPS2LD.ELF");
        }

        await BeginAsync(bay);
        Finish(bay);

        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var status = await client.GetOplMoveStatusAsync();
        Assert.Equal((end, OplMoveDoubt.MayNotLast, fails ? OplNewPartition.Gone : OplNewPartition.MayBeThere), (status.End, status.Doubt, status.NewOne));
        var record = (await client.GetConsoleInfoAsync()).OplMove!;
        Assert.Equal((OplMoveNow.Ended, end, OplMoveDoubt.MayNotLast), (record.Now, record.End, record.Doubt));
    }

    // Taking a partition OPL left out of the record can meet a refused write before the settle does: the record then says so already.
    [Fact]
    public async Task ASettleKeepsTheWarningTheRecordHas()
    {
        using var bay = OplDisk.Bay();
        await BeginAsync(bay);
        bay.CutOplJobAfter(20);
        bay.StepOplJob(100_000);
        var text = Encoding.ASCII.GetString(bay.PathFiles[FakeLoadoutBay.OplRecordPath]);
        Assert.Contains("\nwhy=0\nstatus=0\n", text, StringComparison.Ordinal);
        bay.PathFiles[FakeLoadoutBay.OplRecordPath] = Encoding.ASCII.GetBytes(text.Replace("\nwhy=0\nstatus=0\n", "\nwhy=10\nstatus=-5\n", StringComparison.Ordinal));

        Assert.Equal(0, await SettleAsync(bay));

        var record = (await InfoAsync(bay)).OplMove!;
        Assert.Equal((OplMoveNow.Ended, OplMoveEnd.Cancelled, OplMoveDoubt.MayNotLast), (record.Now, record.End, record.Doubt));
    }

    // The setting's new text whole beside the old one: a cut there and a refused write look alike to the next start.
    [Fact]
    public async Task ACutRightBeforeTheRenameCantBeToldFromARefusedWrite()
    {
        var steps = await StepsAsync(() => OplDisk.Bay());
        var told = new List<int>();
        for (var cut = steps - 6; cut <= steps; cut++)
        {
            using var bay = OplDisk.Bay();
            await BeginAsync(bay);
            bay.CutOplJobAfter(cut);
            bay.StepOplJob(100_000);
            await SettleAsync(bay);
            if ((await InfoAsync(bay)).OplMove!.Doubt == OplMoveDoubt.CantTell)
            {
                told.Add(steps - cut);
            }
        }

        // The setting's .part whole, and the record's.
        Assert.Equal([4, 1], told);
    }

    [Fact]
    public async Task AnotherTextInOplsSettingAfterACutIsNothingToGoBy()
    {
        using var bay = OplDisk.Bay();
        await BeginAsync(bay);
        bay.CutOplJobAfter(20);
        bay.StepOplJob(100_000);
        bay.PathFiles[FakeLoadoutBay.OplSettingPath] = "hdd_partition=+OPL\nx=1\n"u8.ToArray();

        Assert.Equal(OplMoveNow.Unread, (await InfoAsync(bay)).OplMove!.Now);
        Assert.Equal(BayWire.StatusIo, await SettleAsync(bay));
        Assert.True(Has(bay, "+OPL2"));
        Assert.Equal(BayPathClass.Never, (await Assert.ThrowsAsync<BayGuardException>(() => BeginAsync(bay, "+OPL3", id: "two"))).Class);

        // The one line OPL writes itself is.
        bay.PathFiles[FakeLoadoutBay.OplSettingPath] = "hdd_partition=+OPL\r\n"u8.ToArray();
        Assert.Equal(0, await SettleAsync(bay));
        Assert.False(Has(bay, "+OPL2"));
    }

    [Fact]
    public async Task ALoadoutBayTheNewPartitionHasntStaysWhereItIs()
    {
        using var bay = OplDisk.Bay(fromStick: false);
        bay.PathFiles.Remove("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf");
        var started = (await InfoAsync(bay)).BayStarted;
        using (var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port))
        {
            await client.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier);
            await BayOplMoveTests.UntilAsync(client, asked => asked.Step == OplMoveStep.Restart);
        }

        using var again = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        Assert.Equal((string.Empty, false), (again.Hello.RunTag, again.Hello.ChangesOpl));
        Assert.Equal(started, (await again.GetConsoleInfoAsync()).BayStarted);
        Assert.Equal((false, OplMoveEnd.Done), ((await again.GetOplMoveStatusAsync()).Running, (await again.GetOplMoveStatusAsync()).End));
    }

    [Fact]
    public async Task ACopyThatChangedIsFoundByItsBytes()
    {
        using var bay = OplDisk.Bay();
        await BeginAsync(bay);
        bay.AfterOplStep = step =>
        {
            if (step == OplMoveStep.Compare)
            {
                bay.PathFiles["hdd0:+OPL2/VMC/SLUS_200.01_0.bin"] = [.. bay.PathFiles["hdd0:+OPL/VMC/SLUS_200.01_0.bin"].SkipLast(1), 0x55];
            }
        };
        Finish(bay);

        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var end = await client.GetOplMoveStatusAsync();
        Assert.Equal((OplMoveWhy.Differs, "VMC/SLUS_200.01_0.bin"), (end.Why, end.Path));
    }

    // Rows 22 and 23.
    [Fact]
    public async Task ASwitchBackCutAfterAnyStepIsSettledEitherWay()
    {
        var seen = new HashSet<OplMoveNow>();
        for (var cut = 1; cut < 50; cut++)
        {
            using var bay = await MovedAsync();
            bay.PathFiles["hdd0:+OPL2/CFG/new.cfg"] = [7];
            await BeginAsync(bay, "+OPL", "+OPL2", "two", isSwitch: true);
            bay.CutOplJobAfter(cut);
            bay.StepOplJob(100_000);
            if (!bay.WasCut)
            {
                Assert.Equal("+OPL", bay.OplPartitionName);
                Assert.Equal(["+OPL2"], (await InfoAsync(bay)).OplLeft.Select(left => left.Name));
                break;
            }

            var info = await InfoAsync(bay);
            seen.Add(info.OplMove!.Now);
            if (info.OplMove.Now is OplMoveNow.Stopped or OplMoveNow.Switched)
            {
                Assert.True(info.OplMove.IsSwitch);
                Assert.Equal(0, await SettleAsync(bay, "two"));
            }

            Assert.True(Has(bay, "+OPL2") && Has(bay, "+OPL"));
            Assert.True(bay.PathFiles.ContainsKey("hdd0:+OPL2/CFG/new.cfg"));
        }

        Assert.Equal([OplMoveNow.Stopped, OplMoveNow.Switched, OplMoveNow.Ended], seen.Order());
    }

    // Row 24, and the half-made partition that is never offered or switched to.
    [Fact]
    public async Task OplElsewhereIsOfferedOnlyAWholePartition()
    {
        using var bay = await MovedAsync();
        await BeginAsync(bay, "+OPL3", "+OPL2", "two");
        bay.CutOplJobAfter(25);
        bay.StepOplJob(100_000);
        Assert.True(Has(bay, "+OPL3"));
        Assert.Equal(OplMoveNow.Stopped, (await InfoAsync(bay)).OplMove!.Now);

        bay.PathFiles.Remove(FakeLoadoutBay.OplSettingPath);

        var info = await InfoAsync(bay);
        Assert.Equal((OplMoveNow.Elsewhere, "+OPL2"), (info.OplMove!.Now, info.OplWhole));
        Assert.Equal(BayWire.StatusNotFound, await SettleAsync(bay, "two"));
        var refused = await Assert.ThrowsAsync<BayGuardException>(() => BeginAsync(bay, "+OPL3", "+OPL", "three", isSwitch: true));
        Assert.Equal(BayWire.StatusAccessDenied, refused.Status);
        await BeginAsync(bay, "+OPL2", "+OPL", "four", isSwitch: true);
        Finish(bay);
        Assert.Equal("+OPL2", bay.OplPartitionName);
    }

    [Fact]
    public async Task AMoveCutAtAnyStepLetsOplBeSwitchedOnlyToACopyKnownToBeWhole()
    {
        var steps = await StepsAsync(() => OplDisk.Bay());
        var wholes = 0;
        var doubts = 0;
        for (var cut = 1; cut <= steps; cut++)
        {
            using var bay = OplDisk.Bay();
            await BeginAsync(bay);
            bay.CutOplJobAfter(cut);
            bay.StepOplJob(100_000);
            if (bay.OplPartitionName == "+OPL2")
            {
                continue;
            }

            var told = new List<OplMoveRecord>();
            if (Ready(bay))
            {
                // What was kept is told before OPL goes there.
                wholes++;
                var kept = await AskAsync(bay, "+OPL2", "+OPL", "two", isSwitch: true, told);
                Assert.Equal((OplMoveEnd.Cancelled, OplNewPartition.Kept, Id), (kept!.End, kept.NewOne, kept.Id));
                Assert.False(bay.OplJobRuns);
                await BeginAsync(bay, "+OPL2", "+OPL", "two", isSwitch: true, told);
                Assert.Same(kept, Assert.Single(told));
                Finish(bay);
                Assert.Equal("+OPL2", bay.OplPartitionName);
                continue;
            }

            await Assert.ThrowsAsync<BayGuardException>(() => BeginAsync(bay, "+OPL2", "+OPL", "two", isSwitch: true, told));
            Assert.Empty(told);

            // Nor does a new job forget what is left: the cut one is settled first, and told.
            var cutShort = (await InfoAsync(bay)).OplMove!.Now == OplMoveNow.Stopped;
            using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
            bay.Commands.Clear();
            if (await client.MoveOplAsync("+OPL3", 1024, "+OPL", Day, "three", told.Add) is { } settled)
            {
                // Cut right before a rename, which could as well be a write the disk refused: that is told first.
                doubts++;
                Assert.Equal(OplMoveWhy.RefusedOrCut, settled.Why);
                Assert.False(bay.OplJobRuns);
                Assert.Null(await client.MoveOplAsync("+OPL3", 1024, "+OPL", Day, "three", told.Add));
            }

            Assert.Equal(cutShort ? new uint[] { 47, 27, 50, 27, 47 } : [47], bay.Commands);
            Assert.Equal(cutShort ? [(OplMoveNow.Ended, OplMoveEnd.Cancelled, Id)] : [], told.Select(one => (one.Now, one.End, one.Id)));
            Assert.False(Has(bay, "+OPL2"));
            Finish(bay);
            Assert.Equal("+OPL3", bay.OplPartitionName);
        }

        Assert.True(wholes > 3);
        Assert.True(doubts > 0);
    }

    // The earlier job's end is the caller's before its record is written over: also where the new job then doesn't begin.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheEarlierJobIsHandedOverBeforeTheNewOneIsAskedFor(bool refusesThen)
    {
        using var bay = OplDisk.Bay();
        await BeginAsync(bay);
        bay.CutOplJobAfter(20);
        bay.StepOplJob(100_000);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        bay.Commands.Clear();
        var told = new List<(OplMoveEnd End, int Asked)>();

        async Task Move() => await client.MoveOplAsync("+OPL3", 1024, "+OPL", Day, "three", earlier =>
        {
            told.Add((earlier.End, bay.Commands.Count(command => command == BayWire.CommandOplMove)));
            if (refusesThen)
            {
                bay.Partitions!.Add(new FakePartition("+OPL3", 128));
            }
        });

        if (refusesThen)
        {
            Assert.Equal(BayWire.StatusExists, (await Assert.ThrowsAsync<LoadoutBayException>(Move)).Status);
        }
        else
        {
            await Move();
        }

        Assert.Equal([(OplMoveEnd.Cancelled, 1)], told);
        Assert.Equal(!refusesThen, bay.OplJobRuns);
    }

    [Fact]
    public async Task WhatTheCallersEarlierThrowsBeginsNothing()
    {
        using var bay = OplDisk.Bay();
        await BeginAsync(bay);
        bay.CutOplJobAfter(20);
        bay.StepOplJob(100_000);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        await Assert.ThrowsAsync<IOException>(() => client.MoveOplAsync("+OPL3", 1024, "+OPL", Day, "three", _ => throw new IOException("Full.")));
        await Assert.ThrowsAsync<ArgumentNullException>(() => client.MoveOplAsync("+OPL3", 1024, "+OPL", Day, "three", null!));

        Assert.False(bay.OplJobRuns);
        var record = (await client.GetConsoleInfoAsync()).OplMove!;
        Assert.Equal((OplMoveNow.Ended, Id), (record.Now, record.Id));
    }

    // The folder grown over its first block: nothing new begins, and the settle ends beside the record, without a rename.
    [Fact]
    public async Task InAFullSettingsFolderACutChangeIsSettledBesideItsRecord()
    {
        using var bay = OplDisk.Bay();
        await BeginAsync(bay);
        bay.CutOplJobAfter(20);
        bay.StepOplJob(100_000);
        for (var i = 0; i < 40; i++)
        {
            bay.PathFiles["hdd0:__common/OPL/other-program-" + i + ".cfg"] = [1];
        }

        var earlier = new List<OplMoveRecord>();
        var refused = await Assert.ThrowsAsync<LoadoutBayException>(() => BeginAsync(bay, "+OPL3", id: "two", earlier: earlier));
        Assert.Equal(BayWire.StatusFolderFull, refused.Status);
        Assert.EndsWith("Deleting files there can help, the newest first.", refused.Message, StringComparison.Ordinal);
        Assert.Equal((OplMoveNow.Ended, Id), (Assert.Single(earlier).Now, earlier[0].Id));
        Assert.Contains("\nstate=moving\n", Record(bay), StringComparison.Ordinal);
        Assert.True(bay.PathFiles.ContainsKey(FakeLoadoutBay.OplEndedPath));
        var record = (await InfoAsync(bay)).OplMove!;
        Assert.Equal((OplMoveNow.Ended, OplMoveEnd.Cancelled, OplNewPartition.Gone), (record.Now, record.End, record.NewOne));
        Assert.False(Has(bay, "+OPL2"));

        // With room again the next job's record takes its place.
        for (var i = 0; i < 40; i++)
        {
            bay.PathFiles.Remove("hdd0:__common/OPL/other-program-" + i + ".cfg");
        }

        await BeginAsync(bay, "+OPL3", id: "two");
        Finish(bay);

        // The end beside the first one stays, and means nothing any more.
        Assert.True(bay.PathFiles.ContainsKey(FakeLoadoutBay.OplEndedPath));
        Assert.Equal("two", (await InfoAsync(bay)).OplMove!.Id);
    }

    // A second change cut once its copy was whole, and OPL's setting lost: nobody can tell which of the two OPL used last. The new one is
    // offered, the old one stays reachable, and the next change keeps both among those OPL left.
    [Fact]
    public async Task AfterACutAtTheSwitchAndALostSettingBothPartitionsStayReachable()
    {
        using var bay = await MovedAsync();
        await BeginAsync(bay, "+OPL3", "+OPL2", "two");
        for (var step = 0; step < 1000 && !(Ready(bay) && Record(bay).Contains("id=two\n", StringComparison.Ordinal)); step++)
        {
            bay.StepOplJob(1);
        }

        bay.PowerOff();
        Assert.Equal((true, "+OPL2"), (Ready(bay), bay.OplPartitionName));
        bay.PathFiles[FakeLoadoutBay.OplSettingPath] = "hdd_partition=+OPL\r\n"u8.ToArray();

        var info = await InfoAsync(bay);
        Assert.Equal((OplMoveNow.Elsewhere, "+OPL3"), (info.OplMove!.Now, info.OplWhole));

        await BeginAsync(bay, "+OPL3", "+OPL", "three", isSwitch: true);
        Finish(bay);
        Assert.Equal("+OPL3", bay.OplPartitionName);
        info = await InfoAsync(bay);
        Assert.Contains("+OPL2", info.OplLeft.Select(left => left.Name));
        Assert.Contains("+OPL", info.OplLeft.Select(left => left.Name));

        await BeginAsync(bay, "+OPL2", "+OPL3", "four", isSwitch: true);
        Finish(bay);
        Assert.Equal("+OPL2", bay.OplPartitionName);
    }

    // Not after a write that was refused: then only the record itself may say so.
    [Fact]
    public async Task InAFullSettingsFolderARefusedWriteWaitsForRoom()
    {
        using var bay = OplDisk.Bay();
        await BeginAsync(bay);
        bay.CutOplJobAfter(20);
        bay.StepOplJob(100_000);
        bay.PathFiles[FakeLoadoutBay.OplRecordPath] = Encoding.ASCII.GetBytes(Record(bay).Replace("\nwhy=0\nstatus=0\n", "\nwhy=10\nstatus=-5\n", StringComparison.Ordinal));
        for (var i = 0; i < 40; i++)
        {
            bay.PathFiles["hdd0:__common/OPL/other-program-" + i + ".cfg"] = [1];
        }

        Assert.Equal(BayWire.StatusFolderFull, await SettleAsync(bay));
        Assert.Equal(OplMoveNow.Stopped, (await InfoAsync(bay)).OplMove!.Now);
        Assert.False(bay.PathFiles.ContainsKey(FakeLoadoutBay.OplEndedPath));
    }

    // While the disk waits with a change, a copy that was cut is never told as gone, whatever its list says.
    [Fact]
    public async Task WhatADiskThatWaitsLeavesMayStillGo()
    {
        using var bay = OplDisk.Bay();
        await BeginAsync(bay);
        bay.CutOplJobAfter(20);
        bay.StepOplJob(100_000);
        bay.DiskChangeWaits = true;

        Assert.Equal(0, await SettleAsync(bay));

        var info = await InfoAsync(bay);
        Assert.True(info.DiskChangeHeld);
        Assert.False(Has(bay, "+OPL2"));
        Assert.Equal((OplMoveEnd.Cancelled, OplNewPartition.MayBeThere, BayWire.StatusChangeHeld), (info.OplMove!.End, info.OplMove.NewOne, info.OplMove.Status));
        Assert.Equal(OplNewNow.Waits, info.OplMove.NewNow(info.DiskChangeHeld, await ListAsync(bay)));

        // It is over: the list decides, though the record still has that status.
        bay.DiskChangeWaits = false;
        info = await InfoAsync(bay);
        Assert.Equal((false, BayWire.StatusChangeHeld), (info.DiskChangeHeld, info.OplMove!.Status));
        Assert.Equal(OplNewNow.Gone, info.OplMove.NewNow(info.DiskChangeHeld, await ListAsync(bay)));
    }

    private static async Task<BayPartitions> ListAsync(FakeLoadoutBay bay)
    {
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        return await client.ListPartitionsAsync();
    }

    [Fact]
    public async Task AMakeTheDiskTookOnlyAPartOfMayStillAppear()
    {
        using var bay = OplDisk.Bay();
        bay.PartMakeStatus = BayWire.StatusChangeHeld;
        await BeginAsync(bay);
        Finish(bay);

        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var status = await client.GetOplMoveStatusAsync();
        Assert.Equal((OplMoveEnd.Failed, OplMoveWhy.Make, BayWire.StatusChangeHeld, OplNewPartition.MayBeThere), (status.End, status.Why, status.Status, status.NewOne));
    }

    [Fact]
    public async Task ThePartitionsOplLeftAreKeptNewestFirstUntilOneIsRemoved()
    {
        using var bay = await MovedAsync();
        await BeginAsync(bay, "+OPL3", "+OPL2", "two");
        Finish(bay);
        Assert.Equal(["+OPL2", "+OPL"], (await InfoAsync(bay)).OplLeft.Select(left => left.Name));

        using (var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port))
        {
            var kept = await Assert.ThrowsAsync<BayGuardException>(() => client.RemovePartitionAsync("+OPL3", confirmed: true));
            Assert.Equal(BayPathClass.Never, kept.Class);
            await client.RemovePartitionAsync("+OPL", confirmed: true);
        }

        var info = await InfoAsync(bay);
        Assert.Equal(["+OPL2"], info.OplLeft.Select(left => left.Name));
        Assert.Equal(["+OPL2", "+OPL3"], info.OplAt.Select(place => place.Name));
    }

    [Fact]
    public async Task AJobOfAnotherPcIsNotSettledByTheFirstOnes()
    {
        using var bay = OplDisk.Bay();
        await BeginAsync(bay);
        bay.CutOplJobAfter(20);
        bay.StepOplJob(100_000);

        // PC A read "stopped"; PC B settles it, and begins its own.
        Assert.Equal(0, await SettleAsync(bay));
        await BeginAsync(bay, id: "b");
        Assert.Equal(BayWire.StatusBusy, await SettleAsync(bay));
        Finish(bay);
        Assert.Equal(BayWire.StatusStale, await SettleAsync(bay));
        Assert.Equal("+OPL2", bay.OplPartitionName);
    }
}
