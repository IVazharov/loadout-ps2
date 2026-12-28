using System.Text;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Setup;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

// A change found running, a Cancel as Loadout closes, a menu nobody can tell the state of, and rules no
// other test held.
public sealed partial class OplMoveRunTests
{
    private const string LostGoesOn =
        "If the PS2 is still on, it goes on by itself: leave it on, and connect again in about a minute. Loadout then says how it ended.";

    // ---- A change found running ----

    [Fact]
    public async Task AJobFoundRunningThatCantBeReachedIsNeverToldAsNothingChanged()
    {
        // The network is away for a moment, or the job ended in that second and Loadout Bay is starting again.
        await BeginsAloneAsync();
        _rig.Rig.ConnectFails = new LoadoutBayException("Loadout Bay didn't answer.");
        var result = await _rig.WatchAsync();

        Assert.Equal((CardNewsKind.Warn, Lost, LostGoesOn), Of(result.News));
        Assert.Equal((true, OplNext.None), (result.OplMoved, result.Next));

        // And so it is.
        while (Bay.StepOplJob())
        {
        }

        Assert.Contains("hdd_partition=+OPL2", _rig.Setting, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("before it began")]
    [InlineData("as it waits for its turn")]
    [InlineData("as it connects")]
    [InlineData("in the copy")]
    public async Task ACancelStopsAJobFoundRunning(string pressed)
    {
        await BeginsAloneAsync();
        using var cancel = pressed == "in the copy" ? CancelIn(Bay, OplMoveStep.Copy) : new CancellationTokenSource();
        var install = pressed == "as it waits for its turn" ? await _rig.Rig.Turn.TakeAsync(BayUse.PutRight, CancellationToken.None) : null;
        _rig.Hears = line =>
        {
            if (pressed.StartsWith("as it", StringComparison.Ordinal) && !cancel.IsCancellationRequested)
            {
                Assert.Equal(install is not null, line.Headline == "Waiting for Loadout Bay");
                cancel.Cancel();
                Assert.Equal((CardNewsKind.Busy, "Stopping"), (_rig.Told[^1].Kind, _rig.Told[^1].Headline));
                install?.Dispose();
            }
        };
        if (pressed == "before it began")
        {
            await cancel.CancelAsync();
        }

        var result = await _rig.WatchAsync(cancel.Token);

        Assert.Equal((CardNewsKind.Warn, Unchanged), (result.News.Kind, result.News.Headline));
        Assert.StartsWith("You stopped it. OPL works as before", result.News.Detail, StringComparison.Ordinal);
        Assert.Single(Bay.Commands, command => command == BayWire.CommandOplCancel);
        Assert.False(Bay.OplJobRuns);
        Assert.Equal(OplDisk.Setting, _rig.Setting);
        Assert.DoesNotContain(Bay.Partitions!, partition => partition.Name == "+OPL2");
    }

    [Fact]
    public async Task ACancelOfAJobFoundPastItsSwitchChangesNothingOfItsEnd()
    {
        await BeginsAloneAsync();
        while (!_rig.Setting.Contains("+OPL2", StringComparison.Ordinal))
        {
            Bay.StepOplJob();
        }

        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();
        var result = await _rig.WatchAsync(cancel.Token);

        Assert.Equal((CardNewsKind.Info, "OPL uses its new partition; one step is left"), (result.News.Kind, result.News.Headline));
        Assert.Equal((true, OplNext.Finish), (result.OplMoved, result.Next));
        Assert.DoesNotContain(BayWire.CommandOplCancel, Bay.Commands);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASwitchFoundRunningSaysWhichPartitionIsWhich(bool menuIsLeft)
    {
        await _rig.MovedAsync();
        if (!menuIsLeft)
        {
            _rig.PutMenu("wLaunchELF|mass:/WLE.ELF");
        }

        await _rig.ReadAsync();
        using (var bay = await _rig.Rig.ConnectAsync())
        {
            await bay.SwitchOplAsync("+OPL", "+OPL2", new DateOnly(2026, 12, 23), "fedcba9876543210", OplDisk.NoEarlier);
        }

        Assert.Equal(
            menuIsLeft
                ? (CardNewsKind.Info, "OPL uses +OPL now; one step is left", "Free HDBoot's menu still starts the programs in +OPL2. Finish changes that, and keeps the old menu.")
                : (CardNewsKind.Ok, "OPL uses +OPL now", "64 MB is free, as before the change. +OPL2 stays on the hard disk with what changed since. To have that back, switch OPL to it again."),
            Of((await _rig.WatchAsync()).News));
    }

    [Fact]
    public void WhatIsLeftWithoutAMenuNamesThePartitions()
    {
        Assert.Equal(
            ("OPL uses its new partition; one step is left", "Loadout Bay still runs from the old partition. Finish starts it again from +OPL2."),
            (FilesTexts.OplFinishLeft("+OPL2", null, []).Headline, FilesTexts.OplFinishLeft("+OPL2", null, []).Detail));
        Assert.Equal(
            ("OPL uses +OPL now; one step is left", "Loadout Bay still runs from +OPL2. Finish starts it again from +OPL."),
            (FilesTexts.OplFinishLeft("+OPL", "+OPL2", []).Headline, FilesTexts.OplFinishLeft("+OPL", "+OPL2", []).Detail));
    }

    // ---- A Cancel, and Loadout closed ----

    [Theory]
    [InlineData(OplMoveStep.Make)]
    [InlineData(OplMoveStep.Copy)]
    public async Task LoadoutMayCloseAfterACancelOnlyOnceItsStopIsOut(OplMoveStep at)
    {
        var plan = await _rig.PlanMoveAsync();
        var menu = _rig.Menu;
        using var cancel = new CancellationTokenSource();
        using var leaves = new CancellationTokenSource();
        _rig.Leaves = leaves.Token;
        Bay.OplStepsPerStatus = 1;
        var now = OplMoveStep.None;
        Bay.AfterOplStep = step => now = step;

        // Pressed while an answer is out, as in the seconds the partition is made; and the window closed, as soon as its page lets it.
        Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandOplStatus && now == at && !cancel.IsCancellationRequested)
            {
                cancel.Cancel();
                Thread.Sleep(200);
            }
        };
        _rig.Hears = line =>
        {
            if (cancel.IsCancellationRequested && line.MayLeave)
            {
                leaves.Cancel();
            }
        };
        var result = await _rig.MoveAsync(plan, ct: cancel.Token);

        Assert.True(leaves.IsCancellationRequested);
        Assert.Equal((CardNewsKind.Info, "The PS2 goes on by itself"), (result.News.Kind, result.News.Headline));
        Assert.Contains(BayWire.CommandOplCancel, Bay.Commands);
        Assert.Equal([false, true], _rig.Told.Where(line => line.Headline == "Stopping").Select(line => line.MayLeave));
        Assert.All(_rig.Told.Where(line => line.Headline == "Stopping"), line => Assert.Equal("Loadout is stopping the change of OPL's partition. Close it once that is done.", line.NoStop));

        // Nobody watches any more, and OPL stays where it was.
        while (Bay.StepOplJob())
        {
        }

        Assert.Equal(OplDisk.Setting, _rig.Setting);
        AssertMenuUntouched(menu);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClosingEndsTheWaitForTheTurn(bool watches)
    {
        var plan = await _rig.PlanMoveAsync();
        if (watches)
        {
            await BeginsAloneAsync();
        }

        using var leaves = new CancellationTokenSource();
        _rig.Leaves = leaves.Token;
        using var install = await _rig.Rig.Turn.TakeAsync(BayUse.Install, CancellationToken.None);
        CardNews? line = null;
        var progress = new InlineProgress<CardNews>(news => line = news);
        var run = watches ? _rig.Runner.WatchOplAsync(Host, progress, CancellationToken.None)
            : _rig.Runner.MoveOplAsync(plan, OplRunRig.Size(plan), progress, CancellationToken.None);
        Assert.Equal((CardNewsKind.Busy, "Waiting for Loadout Bay", "An install is using it.", true), (line!.Kind, line.Headline, line.Detail, line.MayLeave));
        await leaves.CancelAsync();
        var result = await run.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(watches, result.OplMoved);
        Assert.Equal(watches ? "The PS2 goes on by itself" : Unchanged, result.News.Headline);
        Assert.Equal(watches, Bay.OplJobRuns);
        Assert.Empty(Bay.OplRequests);
    }

    // ---- A menu nobody can tell the state of ----

    [Theory]
    [InlineData("reads back otherwise")]
    [InlineData("its commit fails halfway")]
    public async Task AMenuThatMayBeDamagedIsNeverToldAsWorkingAsBefore(string how)
    {
        var plan = await _rig.PlanMoveAsync();
        if (how == "reads back otherwise")
        {
            var written = false;
            _rig.BeforePath = (command, path) =>
            {
                written |= command == BayWire.CommandPathCommit;
                if (written && command == BayWire.CommandPathRead && path == FreeHdBootCnf)
                {
                    Bay.PathFiles[FreeHdBootCnf] = [0x20];
                }
            };
        }
        else
        {
            _rig.BeforePath = (command, path) =>
            {
                if (command == BayWire.CommandPathCommit)
                {
                    Bay.PathFiles[FreeHdBootCnf] = [0x20];
                    Bay.Guard = (_, _) => (BayWire.StatusIo, string.Empty);
                }
                else
                {
                    Bay.Guard = (_, _) => (0, string.Empty);
                }
            };
        }

        var result = await _rig.MoveAsync(plan);

        Assert.Equal((CardNewsKind.Warn, "OPL's partition is 1 GB now, but the start-up menu needs a look"), (result.News.Kind, result.News.Headline));
        Assert.EndsWith("Loadout can't tell whether Free HDBoot's menu is whole. Connect again before you switch the PS2 off.", result.News.Detail, StringComparison.Ordinal);
        Assert.Equal((true, OplNext.None), (result.OplMoved, result.Next));

        // Its note is there for that Connect.
        Assert.NotNull(_rig.Store.NoteOf(Host, FreeHdBootCnf, _rig.Setup!.Info.ConsoleKey));
    }

    [Fact]
    public async Task ACardPulledOutJustAfterItsMenuWasSavedIsAskedFor()
    {
        Bay.WithCard(1).WithLauncher("fmcb", OplRunRig.CardMenu, Latin1(MenuText(OplRunRig.OplItem)));
        var plan = await _rig.PlanMoveAsync();
        var written = false;
        _rig.BeforePath = (command, path) =>
        {
            written |= command == BayWire.CommandPathCommit && path == OplRunRig.CardMenu;
            if (written && command == BayWire.CommandPathRead)
            {
                Bay.PathFiles.Remove(OplRunRig.CardMenu);
                Bay.PathFolders.RemoveWhere(folder => folder.StartsWith("mc0:", StringComparison.Ordinal));
                Bay.PathReadStatus = file => file.StartsWith("mc0:", StringComparison.Ordinal) ? BayWire.StatusNoDevice : 0;
            }
        };
        var result = await _rig.MoveAsync(plan);

        Assert.Equal((CardNewsKind.Warn, "OPL's partition is 1 GB now, but the start-up menu needs a look"), (result.News.Kind, result.News.Headline));
        Assert.Equal(
            "Loadout Bay found no formatted PS2 memory card in slot 1. Loadout can't tell whether FreeMcBoot's menu on memory card 1 is whole. Connect again, with memory card 1 in the PS2, before you switch the PS2 off.",
            result.News.Detail);
        Assert.Equal(OplRunRig.New + OplRunRig.BayPath, _rig.Paths("Loadout Bay")[0]);
    }

    [Fact]
    public async Task AMenuChangedInOneOfItsTwoFilesSaysWhatStillStartsFromWhere()
    {
        // The same menu on both cards, and the second one is full.
        const string Other = "mc1:/SYS-CONF/FREEMCB.CNF";
        Bay.WithCard(1).WithLauncher("fmcb", OplRunRig.CardMenu, Latin1(MenuText(OplRunRig.OplItem)));
        Bay.WithCard(2).WithLauncher("fmcb", Other, Latin1(MenuText(OplRunRig.OplItem)));
        var plan = await _rig.PlanMoveAsync();
        Assert.Contains(plan.Menus.Changes, change => change.Menu.Paths.Count == 2);
        Bay.PathWriteStatus = path => path == Other ? BayWire.StatusNoSpace : 0;
        var result = await _rig.MoveAsync(plan);

        Assert.Equal(CardNewsKind.Warn, result.News.Kind);
        Assert.EndsWith(" was only partly changed", result.News.Headline, StringComparison.Ordinal);
        Assert.Equal("There isn't room for the new FREEMCB.CNF on memory card 2. What wasn't changed still starts from +OPL, and that works.", result.News.Detail);
        Assert.Equal(OplNext.Finish, result.Next);
        Assert.Equal(OplRunRig.New + "/APPS/OPL/OPNPS2LD.ELF", _rig.Paths("Open PS2 Loader", OplRunRig.CardMenu)[0]);
        Assert.Equal(OplRunRig.Old + "/APPS/OPL/OPNPS2LD.ELF", _rig.Paths("Open PS2 Loader", Other)[0]);
    }

    // ---- Rules no other test held ----

    [Fact]
    public async Task AFailureWhileTheDiskWaitsWithAChangeNeverSaysThatTheNewPartitionIsGone()
    {
        var plan = await _rig.PlanMoveAsync();
        Bay.FailOplStep(OplMoveStep.Copy, BayWire.StatusIo, "OPNPS2LD.ELF", OplMoveWhy.Write);
        Bay.AfterOplStep = step => Bay.DiskChangeWaits |= step == OplMoveStep.Copy;
        var result = await _rig.MoveAsync(plan);

        Assert.Equal((CardNewsKind.Warn, Unchanged), (result.News.Kind, result.News.Headline));
        Assert.DoesNotContain("is removed", result.News.Detail, StringComparison.Ordinal);
        Assert.Contains("so the new partition, +OPL2, may still appear or go when Loadout Bay next starts.", result.News.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnotherPs2AtTheAddressAfterTheJobKeepsItsMenus()
    {
        // From the stick, so that no tag tells the two apart.
        using var rig = new OplRunRig(fromStick: true);
        rig.Bay.ConsoleInfo += "console_id=0011223344556677\n";
        var plan = await rig.PlanMoveAsync();
        var menu = rig.Menu;
        rig.Bay.AfterOplStep = step =>
        {
            if (step == OplMoveStep.Switch)
            {
                rig.Bay.ConsoleInfo = rig.Bay.ConsoleInfo.Replace("0011223344556677", "0011223344556678", StringComparison.Ordinal);
            }
        };
        var result = await rig.MoveAsync(plan);

        Assert.Equal(
            (CardNewsKind.Warn, "OPL's partition is 1 GB now, but the start-up menu wasn't changed",
                "Another PS2 answers at 127.0.0.1 now. Everything works. Connect again, and Loadout offers to finish this."),
            Of(result.News));
        Assert.Equal(menu, rig.Menu);
        Assert.Empty(rig.Events);
    }

    [Theory]
    [InlineData("done")]
    [InlineData("cancelled")]
    [InlineData("failed")]
    public async Task ARefusedWriteAsksForABackupHoweverTheJobEnds(string how)
    {
        var plan = await _rig.PlanMoveAsync();
        var menu = _rig.Menu;
        (Bay.OplWritesRefused, Bay.OplStepsPerStatus) = (true, 1);
        using var cancel = how == "cancelled" ? CancelIn(Bay, OplMoveStep.Copy) : new CancellationTokenSource();
        if (how == "failed")
        {
            Bay.FailOplStep(OplMoveStep.Copy, BayWire.StatusIo, "OPNPS2LD.ELF", OplMoveWhy.Write);
        }

        var result = await _rig.MoveAsync(plan, ct: cancel.Token);

        // The disk comes first, whatever else there is to say.
        Assert.Equal((CardNewsKind.Warn, OplNext.None), (result.News.Kind, result.Next));
        Assert.Equal(how == "done" ? "OPL's partition is 1 GB now, but the hard disk has a problem" : Unchanged, result.News.Headline);
        Assert.StartsWith(
            how == "done" ? "It refused a write, and may be failing." : "The hard disk refused a write, and may be failing. OPL works as before.", result.News.Detail, StringComparison.Ordinal);
        Assert.EndsWith(how == "done" ? "Back up your saves on Memory cards now." : "Back up your saves on Memory cards.", result.News.Detail, StringComparison.Ordinal);
        AssertMenuUntouched(menu);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALostConnectionTellsHowLongTheJobStillTakes(bool asTheRequestGoesOut)
    {
        for (var file = 0; file < 3000; file++)
        {
            Bay.PathFiles["hdd0:+OPL/ART/" + file + ".png"] = [1];
        }

        var plan = await _rig.PlanMoveAsync();
        if (asTheRequestGoesOut)
        {
            (Bay.HangUpOn, Bay.HangUpAfterDoing) = ((BayWire.CommandOplMove, 1), true);
        }
        else
        {
            Bay.OplStepsPerStatus = 1;
            Bay.AfterOplStep = step =>
            {
                if (step == OplMoveStep.List)
                {
                    Bay.AfterOplStep = null;
                    Bay.DropConnection();
                }
            };
        }

        var result = await _rig.MoveAsync(plan);
        Assert.Equal((CardNewsKind.Warn, Lost), (result.News.Kind, result.News.Headline));
        Assert.EndsWith(" leave it on, and connect again in about 3 minutes. Loadout then says how it ended.", result.News.Detail, StringComparison.Ordinal);
    }

    // ---- Words ----

    [Fact]
    public async Task AnUpdateCutByTheConnectionSaysToConnectAgain()
    {
        _rig.Elf = [0x7F, (byte)'E', (byte)'L', (byte)'F', 9, 9, 9];
        var plan = await _rig.PlanMoveAsync(updates: "0.12.0");
        var menu = _rig.Menu;
        Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandElfData)
            {
                Bay.DropConnection();
            }
        };
        var result = await _rig.MoveAsync(plan);

        Assert.Equal((CardNewsKind.Warn, "OPL's partition is 1 GB now, but Loadout Bay wasn't updated"), (result.News.Kind, result.News.Headline));
        Assert.EndsWith(" was lost. Connect again, and Loadout offers to finish this.", result.News.Detail, StringComparison.Ordinal);
        AssertMenuUntouched(menu);

        // The time-out's own words say when to connect again.
        Assert.Equal("X; Connect again then. Then Loadout offers to finish this.", FilesTexts.OplBayNotUpdated("Now", "X; Connect again then.").Detail);
    }

    [Fact]
    public async Task NothingLeftToDoSaysWhatStaysInTheOldPartition()
    {
        PutFullItem();
        PutNewPartitionPast128GiB();
        Assert.Equal(CardNewsKind.Ok, (await _rig.MoveAsync()).News.Kind);

        Assert.Equal(
            (CardNewsKind.Info, "Nothing is left to do", "Free HDBoot's item Tool still starts from the old partition. That works."), Of((await _rig.PlanFinishAsync()).Refusal!.News));
    }
}
