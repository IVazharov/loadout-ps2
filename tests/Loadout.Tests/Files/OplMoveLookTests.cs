using System.Text;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Fakes;
using Loadout.Setup;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>
/// The next Connect after a change of OPL's partition (<see cref="OplMoveLook"/>): cut at each of its steps, ended with nobody there, undone by
/// something else, or its setting lost or not to be read.
/// </summary>
public sealed class OplMoveLookTests : IDisposable
{
    private const string BackedUp = "If this happens again, the hard disk may be failing: back up your saves on Memory cards.";

    private readonly OplLookRig _rig = new();

    public void Dispose() => _rig.Dispose();

    private FakeLoadoutBay Bay => _rig.Bay;

    private static void Said(OplFinding? found, CardNewsKind kind, string headline, string detail, OplFindingAct act, string? to = null)
    {
        Assert.NotNull(found);
        Assert.Equal(detail, found.News.Detail);
        Assert.Equal((kind, headline, act, to), (found.News.Kind, found.News.Headline, found.Act, found.To));
    }

    // At some steps the disk looks as after a write it refused: told once, with the end.
    private const string MayBeFailing = " If the PS2 wasn't switched off just then, the hard disk may be failing: back up your saves.";

    private static bool Has(FakeLoadoutBay bay, string partition) => bay.Partitions!.Any(each => each.Name == partition);

    // ---- Nothing moved ----

    // A healthy PS2 pays nothing for this at a Connect: no connection, no word, nothing kept.
    [Fact]
    public async Task APs2WhoseOplNeverMovedIsAskedNothing()
    {
        Assert.Null(await _rig.ConnectAsync());

        Assert.Equal((0, 0, 0), (_rig.Connections, _rig.Lines.Count, _rig.Store.All("opl.").Count));
        Assert.Empty(_rig.Changes());
        Assert.Empty(_rig.Settles());
        Assert.Empty(_rig.Opl.Rig.Log.Recent);
    }

    // One with a job Loadout Bay before 0.12.0-dev.353 left tells nothing and asks nothing: that one doesn't settle by the rules of now.
    [Fact]
    public async Task AnOlderLoadoutBayIsToldNothingOf()
    {
        await _rig.MoveAloneAsync(cutAfter: 20);
        Bay.PutBay("+OPL", "0.12.0-dev.352");
        Bay.PowerOff();
        Assert.Equal("0.12.0-dev.352", Bay.Version);

        Assert.Null(await _rig.ConnectAsync());

        Assert.Empty(_rig.Settles());
        Assert.Empty(_rig.Changes());
    }

    // ---- Cut ----

    // Every step of a move: what is said is what is on the disk, only the settle changed anything there, and it is said once, also by a Loadout
    // started again.
    [Fact]
    public async Task EachCutOfAMoveIsClearedUpAndToldOnce()
    {
        var seen = new HashSet<string>();
        for (var cut = 1; ; cut++)
        {
            using var rig = new OplLookRig();
            var bay = rig.Bay;
            var before = OplDisk.Of(bay, "+OPL");
            await rig.MoveAloneAsync(cutAfter: cut);
            if (!bay.WasCut)
            {
                break;
            }

            var was = (await rig.InfoAsync()).OplMove!;
            rig.Clear();
            var found = await rig.ConnectAsync();

            Assert.Equal(before, OplDisk.Of(bay, "+OPL"));
            Assert.Equal(before, OplDisk.Of(bay, bay.OplPartitionName));
            Assert.Empty(rig.Changes());
            Assert.Equal(was.Now is OplMoveNow.Stopped or OplMoveNow.Switched ? [was.Id] : [], rig.Settles());
            Assert.Equal(was.Now == OplMoveNow.None ? OplMoveNow.None : OplMoveNow.Ended, (await rig.InfoAsync()).OplMove!.Now);
            Assert.Equal(was.Now is OplMoveNow.Stopped or OplMoveNow.Switched, rig.Lines.Contains(FilesTexts.OplClearingUp));
            var doubt = (await rig.InfoAsync()).OplMove!.Doubt == OplMoveDoubt.CantTell ? MayBeFailing : string.Empty;
            seen.Add(was.Now + (Has(bay, "+OPL2") ? " there" : string.Empty) + (doubt.Length > 0 ? " in doubt" : string.Empty));
            switch (was.Now)
            {
                case OplMoveNow.None:
                    Assert.Null(found);
                    break;
                case OplMoveNow.Stopped when Has(bay, "+OPL2"):
                    // The copy was whole: OPL may have used it.
                    Assert.Equal(before, OplDisk.Of(bay, "+OPL2"));
                    Said(
                        found, CardNewsKind.Warn, "OPL still uses its old partition",
                        "The change was cut short at its last step. The new partition, +OPL2, is ready: switch OPL to it, or right-click it to remove it." + doubt, OplFindingAct.SwitchTo, "+OPL2");
                    Assert.Equal("Switch OPL to +OPL2…", found!.Label);
                    break;
                case OplMoveNow.Stopped:
                    Said(
                        found, CardNewsKind.Warn, "OPL's partition wasn't changed",
                        "It was cut short before the copy was done, as when the PS2 goes off. OPL works as before, and the unfinished copy is gone." + doubt, OplFindingAct.TryAgain);
                    Assert.Equal("Try again…", found!.Label);
                    break;
                default:
                    Said(
                        found, doubt.Length > 0 ? CardNewsKind.Warn : CardNewsKind.Info, "OPL uses its new partition; one step is left",
                        "Free HDBoot's menu still starts the programs in the old one. Finish changes that, and keeps the old menu." + doubt, OplFindingAct.Finish);
                    Assert.Equal("Finish", found!.Label);
                    break;
            }

            // It waits for its answer, whichever page connects next, and a Loadout started again doesn't tell it again; what is left to do it does.
            foreach (var again in new[] { false, true })
            {
                if (again)
                {
                    rig.Restart();
                }

                rig.Clear();
                var next = await rig.ConnectAsync();
                if (!again)
                {
                    Assert.Equal(found, next);
                    continue;
                }

                Assert.Equal(
                    found?.Act == OplFindingAct.Finish ? found.News with { Kind = CardNewsKind.Info, Detail = found.News.Detail.Replace(MayBeFailing, string.Empty, StringComparison.Ordinal) } : null,
                    next?.News);
                Assert.Empty(rig.Settles());
                Assert.Empty(rig.Changes());
            }
        }

        Assert.Superset(new HashSet<string> { "Ended there", "None", "Stopped", "Stopped there", "Switched there" }, seen);
        Assert.Contains(seen, each => each.EndsWith(" in doubt", StringComparison.Ordinal));
    }

    // The unfinished partition doesn't go: it is named, as is one the disk still holds back.
    [Theory]
    [InlineData(false, "The unfinished copy, +OPL2, is still there: right-click it to remove it.")]
    [InlineData(true, "The hard disk didn't finish a change, so the new partition, +OPL2, may still appear or go when Loadout Bay next starts. If it's there then, right-click it to remove it. The disk may be failing.")]
    public async Task AnUnfinishedCopyThatStaysIsNamed(bool waits, string says)
    {
        await _rig.MoveAloneAsync(cutAfter: 20);
        Assert.True(Has(Bay, "+OPL2"));
        if (waits)
        {
            Bay.DiskTakes = "+OPL2";
            Bay.DiskChangeWaits = true;
        }
        else
        {
            // Somebody's file, and no mark of the job: a settle leaves it.
            Bay.PathFiles.Remove("hdd0:+OPL2/" + FakeLoadoutBay.OplMark);
            Bay.PathFiles["hdd0:+OPL2/mine.txt"] = [1];
        }

        var found = await _rig.ConnectAsync();

        if (waits)
        {
            // The disk's own trouble first, as nothing else on it helps.
            Said(found, CardNewsKind.Warn, FilesTexts.ChangeWaits(await _rig.InfoAsync())!.Headline, FilesTexts.ChangeWaits(await _rig.InfoAsync())!.Detail, OplFindingAct.None);
            _rig.Look.Leave((await _rig.InfoAsync()).ConsoleKey);
            found = _rig.Look.FindingOf((await _rig.InfoAsync()).ConsoleKey);
        }

        Said(
            found, CardNewsKind.Warn, "OPL's partition wasn't changed", "It was cut short before the copy was done, as when the PS2 goes off. OPL works as before. " + says, OplFindingAct.TryAgain);
    }

    // A switch without a copy, cut before and after its one step; the way back again.
    [Fact]
    public async Task EachCutOfASwitchIsClearedUp()
    {
        var seen = new HashSet<OplMoveNow>();
        for (var cut = 1; ; cut++)
        {
            using var rig = new OplLookRig();
            var moved = await rig.Opl.MoveAsync();
            rig.Look.Ran(rig.Key, moved);

            // From here on the PS2's menu starts the Loadout Bay in +OPL2.
            rig.Bay.ConsoleInfo = rig.Bay.ConsoleInfo.Replace("bay=hdd0:+OPL/", "bay=hdd0:+OPL2/", StringComparison.Ordinal);
            await rig.SwitchAloneAsync("+OPL2", "+OPL", cut);
            if (!rig.Bay.WasCut)
            {
                break;
            }

            var was = (await rig.InfoAsync()).OplMove!;
            rig.Clear();
            var found = await rig.ConnectAsync();

            seen.Add(was.Now);
            var doubt = (await rig.InfoAsync()).OplMove!.Doubt == OplMoveDoubt.CantTell ? MayBeFailing : string.Empty;
            Assert.Empty(rig.Changes());
            if (was.Now == OplMoveNow.Stopped)
            {
                Assert.Equal("+OPL2", rig.Bay.OplPartitionName);
                Said(found, CardNewsKind.Warn, "OPL still uses +OPL2", "The switch was cut short, and nothing else was changed." + doubt, OplFindingAct.TryAgain, "+OPL");
            }
            else if (was.Now is OplMoveNow.Switched or OplMoveNow.Ended && was.IsSwitch)
            {
                Assert.Equal("+OPL", rig.Bay.OplPartitionName);
                Said(
                    found, doubt.Length > 0 ? CardNewsKind.Warn : CardNewsKind.Info, "OPL uses +OPL now; one step is left",
                    "Free HDBoot's menu still starts the programs in +OPL2. Finish changes that, and keeps the old menu." + doubt, OplFindingAct.Finish);
            }
            else
            {
                Assert.Null(found);
            }
        }

        Assert.Contains(OplMoveNow.Stopped, seen);
        Assert.Contains(OplMoveNow.Switched, seen);
    }

    // Another PC's Loadout was first: the PS2 has nothing to settle any more, and what is said is what its record says by then.
    [Fact]
    public async Task AnotherLoadoutThatWasFirstIsNoError()
    {
        await _rig.MoveAloneAsync(cutAfter: 20);
        var info = await _rig.InfoAsync();
        _rig.Connecting = () =>
        {
            _rig.Connecting = null;
            Task.Run(async () =>
            {
                using var other = await _rig.Opl.Rig.ConnectAsync();
                await other.SettleOplMoveAsync(info.OplMove!.Id);
            }).GetAwaiter().GetResult();
        };

        Said(
            await _rig.LookAsync(info), CardNewsKind.Warn, "OPL's partition wasn't changed",
            "It was stopped before the copy was done. OPL works as before, and the unfinished copy is gone.", OplFindingAct.TryAgain);

        Assert.Single(_rig.Settles());
        Assert.False(Has(Bay, "+OPL2"));

        // The page read it before the other one cleared it up.
        Assert.Equal([ListedPs2.Of(Host, info)], _rig.Settled);
    }

    // What the pages read before the clear-up is old: they are told once, after what there is to say, and the read they make of it needs no
    // look of its own. What was found stays through it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThePagesAreToldOnceThatAChangeWasClearedUp(bool switched)
    {
        var done = false;
        for (var cut = 20; !done; cut++)
        {
            using var rig = new OplLookRig();
            await rig.MoveAloneAsync(cutAfter: cut);
            Assert.True(rig.Bay.WasCut);
            var info = await rig.InfoAsync();
            if (info.OplMove!.Now != (switched ? OplMoveNow.Switched : OplMoveNow.Stopped))
            {
                continue;
            }

            done = true;
            OplFinding? told = null;
            rig.Look.Settled += (_, _) => told = rig.Look.FindingOf(info.ConsoleKey);

            var found = await rig.LookAsync(info);

            Assert.NotNull(found);
            Assert.Same(found, told);
            Assert.Equal([ListedPs2.Of(Host, info)], rig.Settled);

            rig.Clear();
            var shown = 0;
            rig.Look.Looked += (_, _) => shown++;
            Assert.Same(found, await rig.ConnectAsync());
            Assert.Equal((0, 1), (rig.Connections, shown));

            // The next one is somebody's own: what still waits for its answer is looked at again.
            Assert.Equal(found, await rig.ConnectAsync());
            Assert.Equal(1, rig.Connections);
            Assert.Empty(rig.Settled);
        }
    }

    // The connection goes right after the clear-up: the pages are told all the same, though nothing could be found.
    [Fact]
    public async Task ThePagesAreToldAlsoWhereTheLookFailsAfterIt()
    {
        await _rig.MoveAloneAsync(cutAfter: 20);
        var info = await _rig.InfoAsync();
        Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandConsoleInfo && Bay.OplCancels.Count > 0)
            {
                Bay.BeforeCommand = null;
                Bay.DropConnection();
            }
        };

        Assert.Null(await _rig.LookAsync(info));

        Assert.Equal([ListedPs2.Of(Host, info)], _rig.Settled);
        Assert.False(Has(Bay, "+OPL2"));
        Assert.Equal(OplFindingAct.TryAgain, (await _rig.ConnectAsync())!.Act);
        Assert.Single(_rig.Settled);
    }

    // The settle fails: OPL's partition is as it was, that is said each time, and nothing is offered on a disk in that state.
    [Fact]
    public async Task AChangeThatCantBeClearedUpIsToldEachTime()
    {
        await _rig.MoveAloneAsync(cutAfter: 20);
        Bay.OplFolderGrew = true;
        Bay.OplWritesRefused = true;

        for (var connect = 0; connect < 2; connect++)
        {
            var found = await _rig.ConnectAsync();

            Assert.Equal(("OPL's partition wasn't changed", OplFindingAct.None), (found!.News.Headline, found.Act));
            Assert.StartsWith("It was cut short, and Loadout couldn't clear that up: ", found.News.Detail, StringComparison.Ordinal);
            Assert.EndsWith(" OPL works as before. Connect again to try once more.", found.News.Detail, StringComparison.Ordinal);
        }

        // Nothing changed, so no page reads again, which would end in the same. After its OK too the next Connect tries once more.
        Assert.Empty(_rig.Settled);
        _rig.Look.Leave((await _rig.InfoAsync()).ConsoleKey);
        (Bay.OplFolderGrew, Bay.OplWritesRefused) = (false, false);
        Assert.Equal(OplFindingAct.TryAgain, (await _rig.ConnectAsync())!.Act);
        Assert.Equal(3, _rig.Settles().Length);
        Assert.Single(_rig.Settled);
    }

    // While the look waits for the connection somebody wants Loadout Bay: it gives way, and looks again after.
    [Fact]
    public async Task ItGivesWayAndLooksAgain()
    {
        await _rig.MoveAloneAsync(cutAfter: 20);
        var info = await _rig.InfoAsync();
        Task? page = null;
        _rig.Connecting = () =>
        {
            _rig.Connecting = null;
            page = Task.Run(async () =>
            {
                using var held = await _rig.Opl.Rig.Turn.TakeAsync(BayUse.Apps, CancellationToken.None);
            });
            SpinWait.SpinUntil(() => _rig.Opl.Rig.Turn.Asking is not null, TimeSpan.FromSeconds(10));
        };

        var found = await _rig.LookAsync(info);

        await page!;
        Assert.Equal(OplFindingAct.TryAgain, found!.Act);
        Assert.Equal(2, _rig.Connections);
        Assert.Single(_rig.Settles());
    }

    // ---- One look is enough ----

    // While Loadout Bay runs on, its last change and OPL's partition are the same and nothing waits, the pages' Connects cost nothing more.
    [Fact]
    public async Task WhatWasLookedAtIsNotLookedAtAgain()
    {
        await _rig.Opl.MovedAsync();
        Assert.Equal("OPL's partition is 1 GB now", (await _rig.ConnectAsync())!.News.Headline);
        Assert.Equal(1, _rig.Connections);
        _rig.Look.Leave(_rig.Key);

        foreach (var _ in new[] { 1, 2 })
        {
            _rig.Clear();
            Assert.Null(await _rig.ConnectAsync());
            Assert.Equal((0, 0), (_rig.Connections, _rig.Lines.Count));
        }

        // Another start of Loadout Bay, another partition of OPL's, a change of the disk's that waits: each is news.
        Bay.PowerOff();
        _rig.Clear();
        Assert.Null(await _rig.ConnectAsync());
        Assert.Equal(1, _rig.Connections);
        Bay.DiskChangeWaits = true;
        Assert.Equal("The hard disk still can't finish an earlier change", (await _rig.ConnectAsync())!.News.Headline);
        Bay.DiskChangeWaits = false;
        Assert.Null(await _rig.ConnectAsync());
        Bay.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("hdd_partition=+OPL\r\n");
        Assert.Equal("OPL is back on its old partition", (await _rig.ConnectAsync())!.News.Headline);
    }

    // A change cut short, or one that a run of this Loadout's left, is looked at whatever was found before.
    [Fact]
    public async Task WhatChangedSinceIsLookedAt()
    {
        await _rig.Opl.MovedAsync();
        await _rig.ConnectAsync();
        await _rig.MoveAloneAsync("+OPL2", "+OPL3", cutAfter: 20);
        Assert.Equal(OplFindingAct.TryAgain, (await _rig.ConnectAsync())!.Act);
        _rig.Look.Leave((await _rig.InfoAsync()).ConsoleKey);
        Assert.Null(await _rig.ConnectAsync());

        _rig.Look.Ran(_rig.Key, new FilesResult(FilesTexts.OplStoppedBefore) { OplMoved = true });
        _rig.Clear();
        Assert.Null(await _rig.ConnectAsync());
        Assert.Equal(1, _rig.Connections);
    }

    // Each start of Loadout Bay is looked at once, also one of the same kind as the last: a start-up menu's shows what it can start.
    [Fact]
    public async Task EachStartIsLookedAtOnce()
    {
        await _rig.Opl.MovedAsync();
        foreach (var _ in new[] { 1, 2 })
        {
            Bay.StartedBy(BayStart.Launcher, "+OPL2");
            await _rig.ConnectAsync();
            _rig.Look.Leave(_rig.Key);
            Assert.Equal(1, _rig.Connections);
            Assert.Null(await _rig.ConnectAsync());
            Assert.Equal(1, _rig.Connections);
            _rig.Clear();
        }
    }

    // Without a clock one start of Loadout Bay can't be told from the next, nor without a key one PS2 from another.
    [Theory]
    [InlineData("bay_started=")]
    [InlineData("console_id=")]
    public async Task WhatCantBeToldApartIsLookedAtEachTime(string line)
    {
        await _rig.Opl.MovedAsync();
        Bay.ConsoleInfo = string.Concat(Bay.ConsoleInfo.Split('\n').Where(each => each.Length > 0 && !each.StartsWith(line, StringComparison.Ordinal)).Select(each => each + "\n"));
        foreach (var _ in new[] { 1, 2 })
        {
            _rig.Clear();
            await _rig.ConnectAsync();
            Assert.Equal(1, _rig.Connections);
        }
    }

    // A start-up file couldn't be read at the first look: the start is judged by the next one that reads them all, in the same run.
    [Fact]
    public async Task AStartSeenHalfIsJudgedByTheNextLook()
    {
        await _rig.MoveAloneAsync();
        await _rig.Opl.FinishAsync(await _rig.Opl.PlanFinishAsync());
        Bay.WithLauncher("ps2bbl", "hdd0:__sysconf/PS2BBL/CONFIG.INI", Latin1("OSDHISTORY_READ = 1\r\n"));
        Bay.StartedBy(BayStart.Launcher, "+OPL2");
        Bay.PathReadStatus = path => path.EndsWith("CONFIG.INI", StringComparison.Ordinal) ? BayWire.StatusIo : 0;
        await _rig.ConnectAsync();
        var key = (await _rig.InfoAsync()).ConsoleKey!;
        Assert.NotNull(_rig.Look.NotesOf(key).Start!.HalfRead);
        _rig.Look.Leave(key);

        Bay.PathReadStatus = null;
        _rig.Clear();
        await _rig.ConnectAsync();

        Assert.Equal(1, _rig.Connections);
        var start = _rig.Look.NotesOf(key).Start!;
        Assert.Equal((null, OplStart.Proven), (start.HalfRead, start.Verdict));
    }

    // ---- A save between the cut and the Connect ----

    // OPL was started and a game saved: where OPL was switched by then the save is in the new partition, and nothing touches either.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASaveBetweenTheCutAndTheConnectStays(bool switched)
    {
        const string Card = "/VMC/SLUS_200.01_0.bin";
        var steps = 0;
        for (var cut = 20; steps == 0; cut++)
        {
            using var rig = new OplLookRig();
            await rig.MoveAloneAsync(cutAfter: cut);
            Assert.True(rig.Bay.WasCut);
            if ((await rig.InfoAsync()).OplMove!.Now != (switched ? OplMoveNow.Switched : OplMoveNow.Stopped))
            {
                continue;
            }

            steps = cut;
            var card = "hdd0:" + rig.Bay.OplPartitionName + Card;
            var saved = (byte[])rig.Bay.PathFiles[card].Clone();
            saved[1000] ^= 0xFF;
            rig.Bay.PathFiles[card] = saved;

            var found = await rig.ConnectAsync();

            Assert.Equal(switched ? "+OPL2" : "+OPL", rig.Bay.OplPartitionName);
            Assert.Equal(saved, rig.Bay.PathFiles[card]);
            Assert.Equal(switched ? OplFindingAct.Finish : OplFindingAct.TryAgain, found!.Act);
        }
    }

    // ---- It ended with nobody there ----

    // Loadout Bay on the stick, and no menu on the hard disk: nothing is left, so the end itself is told, once.
    [Fact]
    public async Task AnEndNobodySawIsToldOnce()
    {
        using var rig = new OplLookRig(fromStick: true);
        rig.Opl.PutMenu("Browser|OSDSYS");
        await rig.MoveAloneAsync();

        Said(
            await rig.ConnectAsync(), CardNewsKind.Ok, "OPL's partition is 1 GB now", "1 GB is free. The old partition, +OPL (128 MB), stays as a backup.", OplFindingAct.None);
        Assert.Null(rig.Look.FindingOf("another PS2"));
        await OnlyOnceAsync(rig);
        rig.Restart();
        Assert.Null(await rig.ConnectAsync());

        await rig.SwitchAloneAsync("+OPL2", "+OPL");
        Said(
            await rig.ConnectAsync(), CardNewsKind.Ok, "OPL uses +OPL again",
            "64 MB is free, as before the change. +OPL2 stays on the hard disk with what changed since. To have that back, switch OPL to it again.", OplFindingAct.None);
        await OnlyOnceAsync(rig);
        Assert.Equal(["+OPL2>+OPL True", "+OPL>+OPL2 False"], rig.Look.NotesOf((await rig.InfoAsync()).ConsoleKey!).Jobs.Select(job => job.From + ">" + job.To + " " + job.IsSwitch));
    }

    // One this Loadout told as it ran isn't told again; what it left to do is.
    [Fact]
    public async Task AnEndLoadoutToldAsItRanIsNotToldAgain()
    {
        var plan = await _rig.Opl.PlanMoveAsync();
        var result = await _rig.Opl.MoveAsync(plan);
        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        _rig.Look.Ran(_rig.Key, result);

        Assert.Null(await _rig.ConnectAsync());
        Assert.Equal(new DateOnly(2026, 12, 22), _rig.Look.NotesOf(_rig.Key).Jobs.Single().Day);

        // There and back with nothing left: no Finish.
        var back = await _rig.Opl.SwitchAsync(await _rig.Opl.PlanSwitchAsync("+OPL"));
        Assert.Equal(CardNewsKind.Ok, back.News.Kind);
        _rig.Look.Ran(_rig.Key, back);
        Assert.Null(await _rig.ConnectAsync());
    }

    // Cancelled as the connection went: how it ended is told, and by nobody's fault.
    [Fact]
    public async Task ACancelNobodySawTheEndOfIsTold()
    {
        using (var bay = await _rig.Opl.Rig.ConnectAsync())
        {
            await bay.MoveOplAsync("+OPL2", 1024, "+OPL", null, "1111111111111111", OplDisk.NoEarlier);
            Bay.StepOplJob(20);
            await bay.StopOplMoveAsync("1111111111111111");
        }

        Bay.StepOplJob(100_000);
        var record = (await _rig.InfoAsync()).OplMove!;
        Assert.Equal((OplMoveNow.Ended, OplMoveEnd.Cancelled), (record.Now, record.End));

        Said(
            await _rig.ConnectAsync(), CardNewsKind.Warn, "OPL's partition wasn't changed",
            "It was stopped before the copy was done. OPL works as before, and the unfinished copy is gone.", OplFindingAct.TryAgain);
        await OnlyOnceAsync(_rig);
    }

    [Fact]
    public async Task AMoveThatFailedWithNobodyThereSaysWhy()
    {
        Bay.FailOplStep(OplMoveStep.Copy, BayWire.StatusIo, why: OplMoveWhy.Read);
        await _rig.MoveAloneAsync();

        Said(
            await _rig.ConnectAsync(), CardNewsKind.Warn, "OPL's partition wasn't changed", "The hard disk gave an error while OPL's files were read. OPL works as before.", OplFindingAct.TryAgain);
        await OnlyOnceAsync(_rig);
    }

    // The end told, until its answer: the other pages' Connects tell the same, and log nothing again; after OK none does.
    private static async Task OnlyOnceAsync(OplLookRig rig)
    {
        var key = (await rig.InfoAsync()).ConsoleKey;
        var found = rig.Look.FindingOf(key);
        var logged = rig.Opl.Rig.Log.Recent.Count;
        Assert.Equal(found, await rig.ConnectAsync());
        Assert.Equal(found, await rig.ConnectAsync());
        Assert.Equal(logged, rig.Opl.Rig.Log.Recent.Count);
        Assert.Null(rig.Look.Leave(key));
        Assert.Null(await rig.ConnectAsync());
        Assert.Null(await rig.ConnectAsync());
    }

    // A write the disk refused beside OPL's setting is told first, and nothing more is asked of that disk at this Connect.
    [Fact]
    public async Task ADiskThatRefusedAWriteIsToldFirst()
    {
        Bay.OplSwitchRefused = true;
        await _rig.MoveAloneAsync();

        var found = await _rig.ConnectAsync();
        Said(
            found, CardNewsKind.Warn, "OPL's partition is 1 GB now, but the hard disk has a problem", "It refused a write, and may be failing. Back up your saves on Memory cards now.", OplFindingAct.None);

        // What is left to do comes after its OK, and stays that.
        Assert.Equal(found, await _rig.ConnectAsync());
        _rig.Look.Leave((await _rig.InfoAsync()).ConsoleKey);
        Assert.Equal(OplFindingAct.Finish, (await _rig.ConnectAsync())!.Act);
        Assert.Equal(OplFindingAct.Finish, (await _rig.ConnectAsync())!.Act);
    }

    // ---- What is left to do ----

    [Fact]
    public async Task FinishIsOfferedUntilItIsDone()
    {
        await _rig.MoveAloneAsync();
        var found = await _rig.ConnectAsync();
        Assert.Equal((OplFindingAct.Finish, "Free HDBoot's menu starts Open PS2 Loader and Loadout Bay from +OPL2 then."), (found!.Act, found.Tip));
        Assert.Equal("First save or undo your changes in PS2 Setup.", found.Off(installing: false, busy: false, unsaved: true));
        Assert.Equal("Wait until the job that runs is done.", found.Off(installing: true, busy: true, unsaved: true));
        Assert.Null(found.Off(installing: false, busy: false, unsaved: false));

        var result = await _rig.Opl.FinishAsync(await _rig.Opl.PlanFinishAsync());
        Assert.Equal((CardNewsKind.Ok, "Free HDBoot's menu starts its programs from +OPL2 now"), (result.News.Kind, result.News.Headline));
        _rig.Look.Ran(_rig.Key, result);

        Assert.Null(_rig.Look.FindingOf(_rig.Key));
        Assert.Null(await _rig.ConnectAsync());
        _rig.Restart();
        Assert.Null(await _rig.ConnectAsync());
    }

    // "Leave it" is for that change alone, and outlives Loadout.
    [Fact]
    public async Task LeftAsItIsFinishIsNotOfferedAgain()
    {
        await _rig.MoveAloneAsync();
        await _rig.ConnectAsync();

        var says = _rig.Look.Leave((await _rig.InfoAsync()).ConsoleKey);

        Assert.Equal(
            (CardNewsKind.Info, "The start-up menu stays as it is", "Everything works. To change it later, open +OPL2 on this tab and press Finish. The old partition can't be removed before that."),
            (says!.Kind, says.Headline, says.Detail));
        Assert.Null(await _rig.ConnectAsync());
        _rig.Restart();
        Assert.Null(await _rig.ConnectAsync());

        await _rig.MoveAloneAsync("+OPL2", "+OPL3");
        Assert.Equal(OplFindingAct.Finish, (await _rig.ConnectAsync())!.Act);
    }

    // The menu is on memory card 1: it has to be in.
    [Fact]
    public async Task AMenuOnACardIsNamedWithTheCard()
    {
        Bay.PathFiles.Remove(FreeHdBootCnf);
        Bay.ConsoleInfo = string.Concat(Bay.ConsoleInfo.Split('\n').Where(line => line.Length > 0 && !line.StartsWith("launcher=", StringComparison.Ordinal)).Select(line => line + "\n"));
        Bay.PathFolders.Add("mc0:/SYS-CONF");
        Bay.WithLauncher("fmcb", OplRunRig.CardMenu, Latin1(MenuText(OplRunRig.OplItem, OplRunRig.BayItem)));
        await _rig.MoveAloneAsync();

        Said(
            await _rig.ConnectAsync(), CardNewsKind.Info, "OPL uses its new partition; one step is left",
            "FreeMcBoot's menu on memory card 1 still starts the programs in the old one. Finish changes that, and keeps the old menu. Leave memory card 1 in the PS2.", OplFindingAct.Finish);
    }

    // The menus name the new partition first and the old one's copy runs again: a restart alone would be offered for ever.
    [Fact]
    public async Task AMenuThatPassesTheNewPartitionByGetsNoFinish()
    {
        await _rig.MoveAloneAsync();
        Assert.Equal(CardNewsKind.Ok, (await _rig.Opl.FinishAsync(await _rig.Opl.PlanFinishAsync())).News.Kind);
        await _rig.ConnectAsync();
        Bay.StartedBy(BayStart.Launcher, "+OPL2");
        await _rig.ConnectAsync();

        Bay.StartedBy(BayStart.Launcher, "+OPL");
        await _rig.ConnectAsync();
        Bay.StartedBy(BayStart.Launcher, "+OPL");

        Assert.Equal(OplFindingAct.None, (await _rig.ConnectAsync())!.Act);
        Assert.Equal(OplStart.NotWorking, _rig.Look.NotesOf((await _rig.InfoAsync()).ConsoleKey!).Start!.Verdict);
    }

    // A menu of a partition OPL left before the last one is told by that one's name, not by the last change's.
    [Fact]
    public async Task WhatIsLeftIsToldByThePartitionTheMenuStarts()
    {
        await _rig.Opl.MovedAsync();
        await _rig.MoveAloneAsync("+OPL2", "+OPL3");
        await _rig.SwitchAloneAsync("+OPL3", "+OPL");

        Said(
            await _rig.ConnectAsync(), CardNewsKind.Info, "OPL uses +OPL now; one step is left",
            "Free HDBoot's menu still starts the programs in +OPL2. Finish changes that, and keeps the old menu.", OplFindingAct.Finish);
    }

    // ---- The start ----

    // A start from the menu is a proof, kept with the PS2, and the snapshot of whoever reads next has it.
    [Fact]
    public async Task TheStartIsJudgedAndKept()
    {
        await _rig.MoveAloneAsync();
        await _rig.Opl.FinishAsync(await _rig.Opl.PlanFinishAsync());
        Bay.StartedBy(BayStart.Launcher, "+OPL2");
        var info = await _rig.InfoAsync();

        await _rig.LookAsync(info);

        var seen = _rig.Look.NotesOf(info.ConsoleKey!).Start!;
        Assert.Equal((OplStart.Proven, "+OPL2"), (seen.Verdict, seen.Partition));
        _rig.Restart();
        Assert.Equal(seen with { Read = null }, _rig.Look.NotesOf(info.ConsoleKey!).Start! with { Launchers = seen.Launchers, SomeOf = seen.SomeOf });
        var read = _rig.Look.Judged(await _rig.Opl.ReadAsync());
        Assert.Equal(["Free HDBoot"], read.ProvenLaunchers.Select(proof => proof.Launcher));
    }

    // An update of Loadout Bay is a start of its own: the one before it is judged first.
    [Fact]
    public async Task TheStartIsJudgedBeforeAnUpdate()
    {
        await _rig.MoveAloneAsync();
        await _rig.Opl.FinishAsync(await _rig.Opl.PlanFinishAsync());
        Bay.StartedBy(BayStart.Launcher, "+OPL2");
        var info = await _rig.InfoAsync();

        await _rig.Look.JudgeBeforeUpdateAsync(Host, info, CancellationToken.None);
        Bay.StartedBy(BayStart.Tag, "+OPL2");

        Assert.Equal(OplStart.Proven, _rig.Look.NotesOf(info.ConsoleKey!).Start!.Verdict);
        await _rig.ConnectAsync();
        Assert.Equal(OplStart.Proven, _rig.Look.NotesOf(info.ConsoleKey!).Start!.Verdict);
    }

    // On a PS2 that never moved OPL an update costs nothing more.
    [Fact]
    public async Task BeforeAnUpdateAPs2WhoseOplNeverMovedIsAskedNothing()
    {
        await _rig.Look.JudgeBeforeUpdateAsync(Host, await _rig.InfoAsync(), CancellationToken.None);

        Assert.Equal((0, 0), (_rig.Connections, _rig.Store.All("opl.").Count));
    }

    // Without a console key nothing is kept, so the PS2 is told the same again, and none of it is another PS2's.
    [Fact]
    public async Task OfAPs2WithoutAKeyNothingIsKept()
    {
        await _rig.MoveAloneAsync(cutAfter: 20);
        Bay.ConsoleInfo = string.Concat(Bay.ConsoleInfo.Split('\n').Where(line => line.Length > 0 && !line.StartsWith("console_id=", StringComparison.Ordinal)).Select(line => line + "\n"));

        Assert.Equal(OplFindingAct.TryAgain, (await _rig.ConnectAsync())!.Act);
        Assert.Single(_rig.Settles());
        Assert.Equal(OplFindingAct.TryAgain, (await _rig.ConnectAsync())!.Act);
        Assert.Empty(_rig.Store.All("opl."));
        Assert.Null(_rig.Look.FindingOf("0123"));
    }

    // Two PS2s in turn at one address: each its own.
    [Fact]
    public async Task EachPs2HasItsOwn()
    {
        await _rig.MoveAloneAsync();
        var first = await _rig.ConnectAsync();
        var key = (await _rig.InfoAsync()).ConsoleKey;
        using var second = new OplLookRig(store: _rig.Store);

        Assert.Null(await second.ConnectAsync());
        Assert.Equal(first, _rig.Look.FindingOf(key));
        Assert.Null(_rig.Look.FindingOf((await second.InfoAsync()).ConsoleKey));

        // The page read one PS2, and another answers the look: nothing is settled or said.
        var info = await _rig.InfoAsync();
        _rig.IsAnotherPs2();
        _rig.Clear();
        await _rig.LookAsync(info);
        Assert.Contains(_rig.Opl.Rig.Log.Recent, line => line.Contains("Another PS2 answered.", StringComparison.Ordinal));
        Assert.Empty(_rig.Settles());
    }

    // ---- The date ----

    // The day in the record is what counts; without one, the first Connect that sees the proof. The PS2's clock is never asked.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheDayOfAMove(bool dated)
    {
        await _rig.MoveAloneAsync(date: new DateOnly(2027, 12, 25), dated: dated);
        await _rig.ConnectAsync();
        var key = (await _rig.InfoAsync()).ConsoleKey!;
        Assert.Equal(dated ? new DateOnly(2027, 12, 25) : null, _rig.Look.NotesOf(key).Jobs.Single().Day);

        await _rig.Opl.FinishAsync(await _rig.Opl.PlanFinishAsync());
        Bay.StartedBy(BayStart.Launcher, "+OPL2");
        await _rig.ConnectAsync();

        Assert.Equal(dated ? new DateOnly(2027, 12, 25) : new DateOnly(2026, 12, 22), _rig.Look.NotesOf(key).Jobs.Single().Day);
        _rig.Opl.Rig.Clock.Advance(TimeSpan.FromDays(3));
        await _rig.ConnectAsync();
        Assert.Equal(dated ? new DateOnly(2027, 12, 25) : new DateOnly(2026, 12, 22), _rig.Look.NotesOf(key).Jobs.Single().Day);
    }

    // ---- Another partition than Loadout left it on ----

    [Fact]
    public async Task OplBackOnItsOldPartitionIsToldOnceForEachName()
    {
        await _rig.Opl.MovedAsync();
        await _rig.ConnectAsync();
        Bay.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("hdd_partition=+OPL\r\n");

        Said(
            await _rig.ConnectAsync(), CardNewsKind.Warn, "OPL is back on its old partition",
            "Something other than Loadout changed that. Saves made while OPL used +OPL2 aren't lost: they are in +OPL2.", OplFindingAct.SwitchTo, "+OPL2");
        Assert.Empty(_rig.Settles());
        await OnlyOnceAsync(_rig);

        // The switch it offers can be asked.
        var plan = await _rig.Opl.PlanSwitchAsync("+OPL2");
        Assert.True(plan.Refusal is null, plan.Refusal?.News.ToString());
    }

    // The other one is gone from the disk: nothing is offered, and no saves are promised.
    [Fact]
    public async Task APartitionThatIsGoneIsNotOffered()
    {
        await _rig.Opl.MovedAsync();
        await _rig.ConnectAsync();
        Bay.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("hdd_partition=+OPL\r\n");
        Bay.Partitions!.RemoveAll(each => each.Name == "+OPL2");

        Said(await _rig.ConnectAsync(), CardNewsKind.Warn, "OPL is back on its old partition", "Something other than Loadout changed that.", OplFindingAct.None);
    }

    // OPL on +OPL2, a move to +OPL3 cut in the copy, then OPL's setting reset by OPL itself: +OPL3 was never whole.
    [Fact]
    public async Task ACutMovesUnfinishedCopyIsNeverOffered()
    {
        await _rig.Opl.MovedAsync();
        await _rig.ConnectAsync();
        await _rig.MoveAloneAsync("+OPL2", "+OPL3", cutAfter: 20);
        Assert.True(Has(Bay, "+OPL3"));
        Bay.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("hdd_partition=+OPL\r\n");

        Said(
            await _rig.ConnectAsync(), CardNewsKind.Warn, "OPL is back on its old partition",
            "Something other than Loadout changed that. Saves made while OPL used +OPL2 aren't lost: they are in +OPL2.", OplFindingAct.SwitchTo, "+OPL2");
    }

    // ---- It can't be read which one OPL uses ----

    // X13 at each Connect while it lasts, by its words; from the second start of Loadout Bay in a row what to do about it. Nothing is settled or offered.
    [Theory]
    [InlineData(null)]
    [InlineData(20)]
    [InlineData(100_000)]
    public async Task WhileItCantBeReadNothingIsSettledOrOffered(int? cut)
    {
        await _rig.Opl.MovedAsync();
        await _rig.ConnectAsync();
        if (cut is not null)
        {
            await _rig.MoveAloneAsync("+OPL2", "+OPL3", cutAfter: cut);
        }

        Bay.OplSettingUnreadable = true;
        _rig.Clear();
        const string First =
            "Loadout changes nothing. Switch the PS2 off and on, start Loadout Bay, then connect. Until then Loadout shows what is in +OPL, which may be older.";
        Said(await _rig.ConnectAsync(), CardNewsKind.Warn, "Loadout can't tell where OPL keeps its files", First, OplFindingAct.None);

        // Another page connects to the same run of Loadout Bay: nothing came back.
        Said(await _rig.ConnectAsync(), CardNewsKind.Warn, "Loadout can't tell where OPL keeps its files", First, OplFindingAct.None);

        Bay.PowerOff();
        _rig.Restart();
        Said(
            await _rig.ConnectAsync(), CardNewsKind.Warn, "Loadout can't tell where OPL keeps its files",
            First + " If this comes back, the hard disk may be failing: open +OPL2 on the Files tab and copy its VMC folder to this PC. Your saves are in it.", OplFindingAct.None);
        Assert.Empty(_rig.Settles());
        Assert.Empty(_rig.Changes());

        // Once it can be read again the count begins anew.
        Bay.OplSettingUnreadable = false;
        await _rig.ConnectAsync();
        Assert.Equal(cut == 20 ? 1 : 0, _rig.Settles().Length);
        Bay.OplSettingUnreadable = true;
        Bay.PowerOff();
        Assert.Equal(First, (await _rig.ConnectAsync())!.News.Detail);
    }

    // This PC knows of no other partition than +OPL, and the disk has another: no partition is named as the one with the saves.
    [Fact]
    public async Task WithoutANoteOfItNoPartitionIsNamed()
    {
        await _rig.Opl.MovedAsync();
        Bay.OplSettingUnreadable = true;
        await _rig.ConnectAsync();
        Bay.PowerOff();

        Assert.EndsWith(
            " If this comes back, the hard disk may be failing: open each partition whose name begins with +OPL on the Files tab and copy its VMC folder to this PC. Your saves are in one of them.",
            (await _rig.ConnectAsync())!.News.Detail, StringComparison.Ordinal);
    }

    // An older Loadout Bay, started from another place, takes a setting it can't read for +OPL and doesn't say so: what this PC knows stays.
    [Fact]
    public async Task AnOlderLoadoutBaysWordForThePartitionIsNotKept()
    {
        await _rig.Opl.MovedAsync();
        await _rig.ConnectAsync();
        var key = (await _rig.InfoAsync()).ConsoleKey;
        Bay.KnowsOplMove = false;
        Assert.Equal("+OPL", (await _rig.InfoAsync()).OplPartition);

        Assert.Null(await _rig.ConnectAsync());

        Assert.Equal("+OPL2", _rig.Look.LastOf(key));
    }

    // The old partition was removed since: nothing of OPL's shows then, and nothing says that something does.
    [Fact]
    public async Task WithTheOldPartitionRemovedNothingIsSaidToShow()
    {
        await _rig.Opl.MovedAsync();
        await _rig.ConnectAsync();
        Bay.Partitions!.RemoveAll(each => each.Name == "+OPL");
        Bay.OplSettingUnreadable = true;

        Assert.Equal("Loadout changes nothing. Switch the PS2 off and on, start Loadout Bay, then connect.", (await _rig.ConnectAsync())!.News.Detail);
    }

    // What tells of a partition is over once that one is removed on the Files tab, as it asks to; what doesn't stays.
    [Fact]
    public async Task WhatNamesARemovedPartitionIsOver()
    {
        await _rig.Opl.MovedAsync();
        await _rig.ConnectAsync();
        Bay.Partitions!.Add(new("+MEDIA2", 128));
        Bay.PathFolders.Add("hdd0:+MEDIA2");
        Bay.PlaceSpaces["hdd0:+MEDIA2"] = new(128L << 20, 4_000_000, 8192, true, 0);
        _rig.Opl.PutMenu(OplRunRig.OplItem, OplRunRig.BayItem);
        Bay.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("hdd_partition=+OPL\r\n");
        var found = await _rig.ConnectAsync();
        Assert.Equal("+OPL2", found!.To);

        foreach (var (name, left) in new (string, OplFinding?)[] { ("+MEDIA2", found), ("+OPL2", null) })
        {
            await _rig.Opl.ReadAsync();
            var plan = await _rig.Opl.Runner.PlanRemovePartitionAsync(new Place(PlaceKind.Partition, name), _rig.Opl.Context, new InlineProgress<CardNews>(_ => { }), CancellationToken.None, null);
            Assert.True(plan.Question is not null, plan.Off ?? plan.Refusal?.News.Detail);
            var result = await _rig.Opl.Runner.RemovePartitionAsync(plan, new FileAnswer(0, 0, string.Empty), new InlineProgress<CardNews>(_ => { }), CancellationToken.None);
            Assert.Equal((CardNewsKind.Ok, name), (result.News.Kind, result.Removed));
            _rig.Look.Ran(_rig.Key, result);
            Assert.Equal(left, _rig.Look.FindingOf(_rig.Key));
        }

        Assert.Null(await _rig.ConnectAsync());
    }

    // A look that can't be made, as while a game installs, leaves only what the page's own read bears out: never the news of a Connect before, which
    // isn't so any more.
    [Fact]
    public async Task WhereTheLookFailsNothingOldIsTold()
    {
        await _rig.Opl.MovedAsync();
        await _rig.ConnectAsync();
        Bay.OplSettingUnreadable = true;
        Assert.NotNull(await _rig.ConnectAsync());
        (Bay.OplSettingUnreadable, Bay.InstallOpen) = (false, true);
        Assert.Null(await _rig.ConnectAsync());
        Bay.InstallOpen = false;

        await _rig.MoveAloneAsync("+OPL2", "+OPL3", cutAfter: 20);
        var cut = await _rig.ConnectAsync();
        Assert.Equal(OplFindingAct.TryAgain, cut!.Act);
        Bay.InstallOpen = true;
        Assert.Equal(cut, await _rig.ConnectAsync());

        // OPL went back to +OPL by itself: that its partition wasn't changed is no news then.
        Bay.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("hdd_partition=+OPL\r\n");
        Assert.Null(await _rig.ConnectAsync());
        Bay.InstallOpen = false;
        Assert.Equal("OPL is back on its old partition", (await _rig.ConnectAsync())!.News.Headline);
    }

    // OPL is in +OPL whatever its setting says: nothing is news on a PS2 where it never moved.
    [Fact]
    public async Task ASettingThatCantBeReadIsNoNewsWhereOplNeverMoved()
    {
        Bay.OplSettingUnreadable = true;

        Assert.Null(await _rig.ConnectAsync());
        Assert.Empty(_rig.Changes());
    }

    // The same for good on a disk whose __common was never formatted, at every Connect, until the disk names another partition that may be OPL's.
    [Fact]
    public async Task ADiskWithoutAPlaceForTheSettingIsNoNews()
    {
        Bay.CommonHasNoFiles = true;
        foreach (var _ in Enumerable.Range(0, 3))
        {
            Assert.Null(await _rig.ConnectAsync());
            Bay.PowerOff();
            _rig.Restart();
        }

        Assert.Empty(_rig.Changes());

        Bay.Partitions!.Add(new("+OPL2", 1024));
        Assert.Equal("Loadout can't tell where OPL keeps its files", (await _rig.ConnectAsync())!.News.Headline);
    }

    // ---- The setting is lost ----

    [Fact]
    public async Task ALostSettingLeadsToTheChoiceAtEachConnect()
    {
        await _rig.Opl.MovedAsync();
        await _rig.ConnectAsync();
        Bay.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("nothing here\r\n");
        _rig.Clear();

        foreach (var _ in new[] { 1, 2 })
        {
            var found = await _rig.ConnectAsync();
            Said(
                found, CardNewsKind.Warn, "OPL's setting is lost",
                "OPL may show no apps, artwork or saves, or older ones. Your files are still there. Before you start OPL, choose the partition that has them.", OplFindingAct.Choose);
            Assert.Equal("Choose the partition…", found!.Label);
            Assert.Equal("First undo your changes in PS2 Setup.", found.Off(installing: false, busy: false, unsaved: true));
        }

        Assert.Equal(0, _rig.Connections);
        Assert.Equal("+OPL2", _rig.Look.LastOf((await _rig.InfoAsync()).ConsoleKey));

        // The choice: the likeliest first, and once it is made nothing leads there any more.
        await _rig.Opl.ReadAsync();
        var progress = new InlineProgress<CardNews>(_ => { });
        var plan = await _rig.Opl.Runner.PlanChooseOplAsync(_rig.Opl.Context, _rig.Look.LastOf(_rig.Key), progress, CancellationToken.None);
        Assert.Equal(["+OPL2, 1 GB (most likely)", "+OPL, 128 MB"], plan.Question!.Picker!.Options);
        var result = await _rig.Opl.Runner.ChooseOplAsync(_rig.Opl.Context, plan, "+OPL2", progress, CancellationToken.None);
        Assert.Equal((CardNewsKind.Ok, "OPL uses +OPL2 again", BackedUp), (result.News.Kind, result.News.Headline, result.News.Detail));
        Assert.True(result is { OplMoved: true, ReadAgain: true, DiskChanged: true, SetupOld: true });
        _rig.Look.Ran(_rig.Key, result);
        Assert.Null(_rig.Look.FindingOf(_rig.Key));
        Assert.Equal("+OPL2", Bay.OplPartitionName);
        Assert.Null(await _rig.ConnectAsync());
    }

    // The setting is lost still after a choice that was refused: the way to it stays, and nothing says that OPL works. It goes once it is there.
    [Fact]
    public async Task AChoiceThatFailsLeavesTheWayToIt()
    {
        await _rig.Opl.MovedAsync();
        await _rig.ConnectAsync();
        Bay.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("nothing here\r\n");
        var found = await _rig.ConnectAsync();
        await _rig.Opl.ReadAsync();
        var progress = new InlineProgress<CardNews>(_ => { });
        var plan = await _rig.Opl.Runner.PlanChooseOplAsync(_rig.Opl.Context, null, progress, CancellationToken.None);

        Bay.OplFolderGrew = true;
        var refused = await _rig.Opl.Runner.ChooseOplAsync(_rig.Opl.Context, plan, "+OPL2", progress, CancellationToken.None);
        Assert.Equal(
            (CardNewsKind.Warn, "OPL's partition wasn't changed",
                "OPL's settings folder, __common/OPL, grew too big to change OPL's partition safely. Deleting files there no longer helps. Loadout can't write OPL's setting on this PS2. Your files are still there."),
            (refused.News.Kind, refused.News.Headline, refused.News.Detail));
        _rig.Look.Ran(_rig.Key, refused);
        Assert.Same(found, _rig.Look.FindingOf(_rig.Key));
        Assert.Equal(OplFindingAct.Choose, found!.Act);

        // Nor is it over where the connection went as it was written, which the next Connect tells.
        Bay.OplFolderGrew = false;
        Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandOplSwitch)
            {
                Bay.BeforeCommand = null;
                Bay.DropConnection();
            }
        };
        var unknown = await _rig.Opl.Runner.ChooseOplAsync(_rig.Opl.Context, plan, "+OPL2", progress, CancellationToken.None);
        Assert.Equal("The connection to the PS2 was lost", unknown.News.Headline);
        _rig.Look.Ran(_rig.Key, unknown);
        Assert.Same(found, _rig.Look.FindingOf(_rig.Key));

        // Something else wrote it meanwhile.
        Bay.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("hdd_partition=+OPL2\r\n");
        var there = await _rig.Opl.Runner.ChooseOplAsync(_rig.Opl.Context, plan, "+OPL2", progress, CancellationToken.None);
        Assert.Equal("OPL's setting is there again", there.News.Headline);
        _rig.Look.Ran(_rig.Key, there);
        Assert.Null(_rig.Look.FindingOf(_rig.Key));
    }

    // Loadout writes no setting of OPL's on a disk shared with a PC: it says so instead of offering it, and an OK takes that away until Loadout is
    // started again, whichever page connects.
    [Fact]
    public async Task OnASharedDiskALostSettingIsOnlyTold()
    {
        Bay.PartitionsOnApaJail = true;
        Bay.ConsoleInfo = Bay.ConsoleInfo.Replace("apa_jail=0", "apa_jail=1", StringComparison.Ordinal);
        Bay.PathFolders.Add("hdd0:__common/OPL");
        Bay.PathFiles[FakeLoadoutBay.OplSettingPath] = [];
        var info = await _rig.InfoAsync();
        var key = info.ConsoleKey;
        Assert.Equal((true, OplSetting.Lost), (info.ApaJail, info.OplSetting));

        foreach (var _ in new[] { 1, 2 })
        {
            foreach (var __ in new[] { 1, 2 })
            {
                var found = await _rig.ConnectAsync();
                Said(
                    found, CardNewsKind.Warn, "OPL's setting is lost",
                    "OPL may show no apps, artwork or saves, or older ones. Your files are still there. Loadout can't write this setting on a hard disk that may be shared with a PC, as PSBBN sets it up.",
                    OplFindingAct.None);
                Assert.Equal((null, "OK"), (found!.Label, found.LeaveLabel));
            }

            Assert.Null(_rig.Look.Leave(key));
            Assert.Null(await _rig.ConnectAsync());
            Assert.Null(await _rig.ConnectAsync());
            _rig.Restart();
        }

        // There again and lost again: that is news.
        Assert.NotNull(await _rig.ConnectAsync());
        _rig.Look.Leave(key);
        Bay.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("hdd_partition=+OPL\r\n");
        Assert.Null(await _rig.ConnectAsync());
        Bay.PathFiles[FakeLoadoutBay.OplSettingPath] = [];
        Assert.NotNull(await _rig.ConnectAsync());
    }

    // ---- The disk waits, a job runs ----

    // Also where OPL never moved, and without a connection of the look's.
    [Fact]
    public async Task AChangeTheDiskStillHoldsBackIsToldAtEachConnect()
    {
        Bay.DiskChangeWaits = true;

        foreach (var _ in new[] { 1, 2 })
        {
            Said(
                await _rig.ConnectAsync(), CardNewsKind.Warn, "The hard disk still can't finish an earlier change",
                "The games OPL lists still work, but nothing can be installed or removed until it can. Switch the PS2 off and on, start Loadout Bay, then connect. If this comes back, the hard disk is probably failing: back up your saves.",
                OplFindingAct.None);
        }

        Assert.Equal(0, _rig.Connections);
        Bay.DiskChangeWaits = false;
        Assert.Null(await _rig.ConnectAsync());
    }

    // Another PC's Loadout began one between the page's read and the look.
    [Fact]
    public async Task AChangeThatRunsIsShown()
    {
        await _rig.Opl.MovedAsync();
        var info = await _rig.InfoAsync();
        using (var other = await _rig.Opl.Rig.ConnectAsync())
        {
            await other.SwitchOplAsync("+OPL", "+OPL2", null, "2222222222222222", OplDisk.NoEarlier);
        }

        Assert.True(Bay.OplJobRuns);
        _rig.Clear();

        Said(await _rig.LookAsync(info), CardNewsKind.Info, "The PS2 is changing OPL's partition", "Wait until it's done, and leave the PS2 on.", OplFindingAct.Watch);
        Assert.Empty(_rig.Settles());
    }

    // ---- The hold's note ----

    // From Loadout's start on, before any Connect: the partition OPL was on, whatever its name.
    [Fact]
    public async Task TheHoldKnowsThePartitionFromTheStart()
    {
        const string Key = "THEHOLDKNOWSTHEPARTITION";
        await _rig.Opl.MovedAsync();
        await _rig.ConnectAsync();
        var kept = _rig.Store.Get("opl." + (await _rig.InfoAsync()).ConsoleKey)!;
        _rig.Store.Set("opl." + Key, kept);
        Assert.Null(OplHold.NoteOf(Key));

        _rig.Restart();

        Assert.Equal("+OPL2", OplHold.NoteOf(Key));
    }

    // ---- Asked for, and never begun ----

    private const string NeverBegan = "The connection was lost before the PS2 changed anything. OPL works as before.";

    // The request went out as the PS2 went off: nothing of it is on the disk, whose record is the old one's. Only the Loadout that asked knows of it, and says it at
    // each Connect until its OK, and never again.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AChangeThatNeverBeganIsSaidUntilItsOk(bool isSwitch)
    {
        await _rig.ConnectAsync();
        if (isSwitch)
        {
            var moved = await MovedAsync();
            _rig.Look.Ran(_rig.Key, moved);
            Assert.Null(await _rig.ConnectAsync());
        }

        await LoseAsync(isSwitch, begun: false);
        Bay.PowerOff();

        for (var connects = 0; connects < 3; connects++)
        {
            var (headline, to) = isSwitch ? ("OPL still uses +OPL2", "+OPL") : ("OPL's partition wasn't changed", null);
            Said(await _rig.ConnectAsync(), CardNewsKind.Warn, headline, NeverBegan, OplFindingAct.TryAgain, to);
        }

        Assert.Single(_rig.Opl.Rig.Log.Recent, line => line.Contains(NeverBegan, StringComparison.Ordinal));
        Assert.Empty(_rig.Changes());
        Assert.Null(_rig.Look.Leave(_rig.Key));
        Assert.Null(_rig.Look.FindingOf(_rig.Key));
        Assert.Null(await _rig.ConnectAsync());

        // Another Loadout, or this one started again, knows nothing of it.
        await LoseAsync(isSwitch, begun: false);
        _rig.Restart();
        Assert.Null(await _rig.ConnectAsync());
    }

    // Once the PS2 did begin, how that ended is told as ever. Cut as it still looked at the disk, it had changed nothing.
    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    [InlineData(12)]
    public async Task HowAChangeThatDidBeginEndedIsToldAsEver(int? cutAfter)
    {
        await _rig.ConnectAsync();
        await LoseAsync(isSwitch: false, begun: true);
        if (cutAfter is { } cut)
        {
            Bay.CutOplJobAfter(cut);
        }

        Bay.StepOplJob(100_000);
        var cutShort = Bay.WasCut;
        Bay.PowerOff();

        var found = await _rig.ConnectAsync();
        Assert.Equal(cutAfter is not null, cutShort);
        Assert.NotNull(found);
        Assert.Equal(cutAfter == 1, found.News.Detail == NeverBegan);

        _rig.Look.Leave(_rig.Key);
        Assert.DoesNotContain(NeverBegan, (await _rig.ConnectAsync())?.News.Detail ?? string.Empty, StringComparison.Ordinal);
    }

    // Tried again, by this Loadout or another one, it is that change's end that counts.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALaterChangeTakesThatNewsAway(bool byThisOne)
    {
        await _rig.ConnectAsync();
        await LoseAsync(isSwitch: false, begun: false);
        Said(await _rig.ConnectAsync(), CardNewsKind.Warn, "OPL's partition wasn't changed", NeverBegan, OplFindingAct.TryAgain);

        if (byThisOne)
        {
            var moved = await MovedAsync();
            _rig.Look.Ran(_rig.Key, moved);
        }
        else
        {
            await _rig.MoveAloneAsync();
        }

        var found = await _rig.ConnectAsync();
        Assert.Equal(byThisOne, found is null);
        Assert.NotEqual(NeverBegan, found?.News.Detail);
    }

    private async Task<FilesResult> MovedAsync()
    {
        var result = await _rig.Opl.MoveAsync();
        Assert.True(result.News.Kind == CardNewsKind.Ok, result.News.ToString());
        return result;
    }

    // Asks for the change, and the connection goes with the request, as the page's job does it.
    private async Task LoseAsync(bool isSwitch, bool begun)
    {
        var (move, back) = isSwitch ? (null, await _rig.Opl.PlanSwitchAsync("+OPL")) : (await _rig.Opl.PlanMoveAsync(), (OplSwitchPlan?)null);
        _rig.Clear();
        (Bay.HangUpOn, Bay.HangUpAfterDoing) = ((isSwitch ? BayWire.CommandOplSwitch : BayWire.CommandOplMove, 1), begun);
        var result = move is not null ? await _rig.Opl.MoveAsync(move) : await _rig.Opl.SwitchAsync(back!);
        (Bay.HangUpOn, Bay.HangUpAfterDoing) = (null, false);
        Assert.Equal(("The connection to the PS2 was lost", begun), (result.News.Headline, Bay.OplJobRuns));
        _rig.Look.Ran(_rig.Key, result);
        _rig.Clear();
    }

    // A value nobody can read is no note, and the next one takes its place.
    [Fact]
    public async Task ABrokenNoteIsNone()
    {
        await _rig.Opl.MovedAsync();
        var key = "opl." + (await _rig.InfoAsync()).ConsoleKey;
        _rig.Store.Set(key, "{broken");
        _rig.Restart();

        await _rig.ConnectAsync();

        Assert.DoesNotContain("broken", _rig.Store.Get(key), StringComparison.Ordinal);
        _rig.Restart();
        Assert.Equal("+OPL2", _rig.Look.NotesOf(key["opl.".Length..]).Uses);
    }
}
