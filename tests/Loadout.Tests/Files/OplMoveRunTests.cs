using System.Text;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Fakes;
using Loadout.Persistence;
using Loadout.Setup;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>
/// The runs that change OPL's partition (<see cref="FilesRunner.MoveOplAsync"/> and its kin): what they send and when, what they change on the
/// PS2 themselves, and what they say of a job that Loadout Bay finishes, stops, or goes on with alone.
/// </summary>
public sealed partial class OplMoveRunTests : IDisposable
{
    private const string Stopped = "You stopped it. OPL works as before, and the new partition is removed.";
    private const string Unchanged = "OPL's partition wasn't changed";
    private const string Lost = "The connection to the PS2 was lost";
    private const string Backup = "The old partition, +OPL (128 MB), stays as a backup.";
    private const string NotStarted =
        "Loadout Bay didn't start again by itself. Start it on the PS2 as you always do, then connect. If the TV stays dark, switch the PS2 off and on first.";

    private readonly OplRunRig _rig = new();

    private FakeLoadoutBay Bay => _rig.Bay;

    public void Dispose() => _rig.Dispose();

    private static (CardNewsKind, string, string) Of(CardNews news) => (news.Kind, news.Headline, news.Detail);

    // The menu is what it was, and no write of it was tried.
    private void AssertMenuUntouched(string before)
    {
        Assert.Equal(before, _rig.Menu);
        Assert.Empty(_rig.Events);
        Assert.DoesNotContain(Bay.PathFiles.Keys, path => path.StartsWith("hdd0:__sysconf/", StringComparison.Ordinal) && path != FreeHdBootCnf);
    }

    // Nothing of OPL's was asked for or changed.
    private void AssertNothingSent(string setting = OplDisk.Setting)
    {
        Assert.Empty(Bay.OplRequests);
        Assert.Equal(setting, _rig.Setting);
        Assert.Empty(_rig.Events);
        Assert.False(Bay.OplJobRuns);
    }

    // Cancels as the job is in a step, or its request out.
    private static CancellationTokenSource CancelIn(FakeLoadoutBay bay, OplMoveStep step)
    {
        var cancel = new CancellationTokenSource();
        bay.OplStepsPerStatus = 1;
        bay.AfterOplStep = at =>
        {
            if (at == step)
            {
                cancel.Cancel();
            }
        };
        return cancel;
    }

    // ---- The whole flow ----

    [Fact]
    public async Task AMoveSwitchesOplRestartsLoadoutBayAndOnlyThenChangesTheMenu()
    {
        var plan = await _rig.PlanMoveAsync();
        var files = OplDisk.Of(Bay, "+OPL");
        _rig.Clear();
        var result = await _rig.MoveAsync(plan);

        Assert.Equal((CardNewsKind.Ok, "OPL's partition is 1 GB now", "1 GB is free. " + Backup), Of(result.News));
        Assert.Equal((true, true, true, true, OplNext.None), (result.OplMoved, result.DiskChanged, result.ReadAgain, result.SetupOld, result.Next));

        // Asked for once, with this PC's date and a tag, which the Loadout Bay that runs now says.
        var asked = Assert.Single(Bay.OplRequests);
        Assert.Equal((BayWire.CommandOplMove, "+OPL2", 1024, "+OPL", "2026-12-22"), (asked.Command, asked.To, asked.Megabytes, asked.From, asked.Date));
        Assert.Matches("^[0-9a-f]{16}$", asked.Tag);
        Assert.Equal(asked.Tag, Bay.RunTag);

        // One write, of the menu, through the Loadout Bay in the new partition; both items start from there first.
        Assert.Equal(["write " + FreeHdBootCnf + " by the new Loadout Bay"], _rig.Events);
        Assert.Equal([OplRunRig.New + "/APPS/OPL/OPNPS2LD.ELF", OplRunRig.Old + "/APPS/OPL/OPNPS2LD.ELF"], _rig.Paths("Open PS2 Loader"));
        Assert.Equal([OplRunRig.New + OplRunRig.BayPath, OplRunRig.Old + OplRunRig.BayPath], _rig.Paths("Loadout Bay"));
        Assert.Contains("hdd_partition=+OPL2", _rig.Setting, StringComparison.Ordinal);
        Assert.Equal(files, OplDisk.Of(Bay, "+OPL"));
        Assert.Equal(files, OplDisk.Of(Bay, "+OPL2"));

        // What was replaced is on this PC: OPL's setting and the menu.
        var setting = Assert.Single(_rig.Store.For(FakeLoadoutBay.OplSettingPath));
        Assert.Equal(OplDisk.Setting, await File.ReadAllTextAsync(setting.File));
        Assert.Single(_rig.Store.For(FreeHdBootCnf));
        Assert.Contains(_rig.Rig.Log.Recent, line => line.StartsWith("OPL's partition is 1 GB now. ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OneBarGoesOverTheCopyAndItsCheckAndCancelIsOffFromTheSwitchOn()
    {
        Bay.OplStepsPerStatus = 1;
        var plan = await _rig.PlanMoveAsync();
        await _rig.MoveAsync(plan);

        var told = _rig.Told;
        Assert.Equal((CardNewsKind.Busy, "Reading OPL's partition", "Counting OPL's files."), Of(told[0]));
        Assert.Equal((CardNewsKind.Busy, "Making OPL's partition bigger", "Making the new partition. Leave the PS2 on until it's done."), Of(told[1]));
        Assert.All(told.Skip(1), line => Assert.Equal((CardNewsKind.Busy, true), (line.Kind, line.Headline.StartsWith("Making OPL's partition bigger", StringComparison.Ordinal))));

        var bar = told.Where(line => line.Percent is not null).ToList();
        Assert.Equal(bar.Select(line => line.Percent), bar.Select(line => line.Percent).Order());
        Assert.InRange(bar[0].Percent!.Value, 0, 10);
        Assert.InRange(bar[^1].Percent!.Value, 95, 99);

        // The page has a place for the percentage, so its headline leaves it out; and no MB, which would say something else halfway.
        Assert.All(bar, line => Assert.Equal("Making OPL's partition bigger", line.Headline));
        Assert.All(bar, line => Assert.Equal("OPL's partition · " + (int)line.Percent!.Value + "%", line.RailLine));
        Assert.All(bar, line => Assert.Null(line.NoStop));
        Assert.Contains(bar, line => line.Percent < 50 && line.Detail == "Copying OPL's files, then checking them · less than a minute left. Leave the PS2 on.");
        Assert.All(bar.Where(line => line.Detail.StartsWith("Checking", StringComparison.Ordinal)), line => Assert.InRange(line.Percent!.Value, 50, 99));
        Assert.Contains(bar, line => line.Detail == "Checking the copy · less than a minute left. Leave the PS2 on.");

        // Then no Cancel; closing Loadout may leave all of it but a menu's save.
        var after = told.Skip(told.IndexOf(bar[^1]) + 1).ToList();
        Assert.Equal(
            [
                "Switching OPL to the new partition. This can't be stopped now.",
                "Loadout Bay starts again on the PS2. The TV may go dark for a moment: leave the PS2 on.",
                "Changing Free HDBoot's menu. Leave the PS2 on.",
            ],
            after.Select(line => line.Detail));
        Assert.All(after, line => Assert.NotNull(line.NoStop));
        Assert.Equal([true, true, false], after.Select(line => line.MayLeave));
        Assert.All(told.SkipLast(1), line => Assert.True(line.MayLeave));
    }

    [Fact]
    public async Task ASmallerSizeSaysThatTheSizeChanges()
    {
        var at = Bay.Partitions!.FindIndex(each => each.Name == "+OPL");
        Bay.Partitions[at] = new("+OPL", 2048);
        var plan = await _rig.PlanMoveAsync();
        var result = await _rig.MoveAsync(plan, 512);

        Assert.Equal((CardNewsKind.Ok, "OPL's partition is 512 MB now", "501 MB is free. The old partition, +OPL (2 GB), stays as a backup."), Of(result.News));
        Assert.Equal("Changing OPL's partition size", _rig.Told[1].Headline);
    }

    [Fact]
    public async Task FromTheUsbStickNothingRestartsAndTheMenuIsChangedAllTheSame()
    {
        using var rig = new OplRunRig(fromStick: true);
        var result = await rig.MoveAsync();

        Assert.Equal((CardNewsKind.Ok, "OPL's partition is 1 GB now", "1 GB is free. " + Backup), Of(result.News));
        Assert.Equal(["write " + FreeHdBootCnf + " by the old one"], rig.Events);
        Assert.Equal(OplRunRig.New + OplRunRig.BayPath, rig.Paths("Loadout Bay")[0]);
        Assert.DoesNotContain(rig.Told, line => line.Detail.Contains("starts again", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ARefusedPlanGivesItsRefusalAndSendsNothing()
    {
        var plan = await _rig.PlanMoveAsync();
        var refusal = new FilesResult(FilesTexts.OplChanged);
        Assert.Same(refusal, await _rig.MoveAsync(plan with { Refusal = refusal }));
        AssertNothingSent();
        await Assert.ThrowsAsync<ArgumentException>(() => _rig.Runner.MoveOplAsync(plan with { Setup = null }, FileAnswer.Yes, new InlineProgress<CardNews>(_ => { }), CancellationToken.None));
    }

    // ---- Before it begins ----

    [Theory]
    [InlineData("a file", false)]
    [InlineData("a file grew", false)]
    [InlineData("a folder", false)]
    [InlineData("the setting", false)]
    [InlineData("a doubt about the disk", false)]
    [InlineData("another Loadout Bay", false)]
    [InlineData("a file", true)]
    public async Task WhatChangedSinceTheQuestionStopsItWithNothingSent(string what, bool whileClosingAsks)
    {
        var plan = await _rig.PlanMoveAsync();
        var setting = _rig.Setting;
        void Change()
        {
            switch (what)
            {
                case "a file":
                    Bay.PathFiles["hdd0:+OPL/ART/new.png"] = [1];
                    break;
                case "a file grew":
                    Bay.PathFiles["hdd0:+OPL/ART/SLUS_200.01_COV.png"] = new byte[701];
                    break;
                case "a folder":
                    Bay.PathFolders.Add("hdd0:+OPL/CHT");
                    break;
                case "the setting":
                    Bay.PathFolders.Add("hdd0:+MEDIA");
                    Bay.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("hdd_partition=+MEDIA\r\n");
                    break;
                case "a doubt about the disk":
                    Bay.DiskChangeWaits = true;
                    break;
                default:
                    Bay.StartedBy(BayStart.Launcher, "+MEDIA");
                    break;
            }
        }

        if (whileClosingAsks)
        {
            // The question came up as the job was about to begin, and went again.
            var asks = 0;
            _rig.Begins = _ =>
            {
                Change();
                return asks++ > 0;
            };
        }
        else
        {
            Change();
        }

        var result = await _rig.MoveAsync(plan);

        Assert.Equal((CardNewsKind.Warn, "Something in OPL's partition changed meanwhile", "Loadout changed nothing. Try again."), Of(result.News));
        Assert.Equal((true, false, OplNext.TryAgain), (result.ReadAgain, result.OplMoved, result.Next));
        AssertNothingSent(what == "the setting" ? _rig.Setting : setting);
        Assert.Empty(_rig.Store.For(FakeLoadoutBay.OplSettingPath));
    }

    [Fact]
    public async Task AnotherPs2GetsNothing()
    {
        Bay.ConsoleInfo += "console_id=0011223344556677\n";
        var plan = await _rig.PlanMoveAsync();
        Assert.NotNull(_rig.Setup!.Info.ConsoleKey);
        Bay.ConsoleInfo = Bay.ConsoleInfo.Replace("0011223344556677", "0011223344556678", StringComparison.Ordinal);
        var result = await _rig.MoveAsync(plan);

        Assert.Equal((CardNewsKind.Warn, "Another PS2 answers at 127.0.0.1 now", "Nothing was changed. Connect again to see what's there."), Of(result.News));
        Assert.False(result.OplMoved);
        AssertNothingSent();
    }

    [Fact]
    public async Task WithoutACopyOfOplsSettingOnThisPcNothingIsSent()
    {
        var plan = await _rig.PlanMoveAsync();
        _rig.CopiesRoot = Path.Combine(_rig.Rig.Beside("no folder"), "Settings");
        await File.WriteAllTextAsync(_rig.CopiesRoot, "a file is in the way");
        var result = await _rig.MoveAsync(plan);

        Assert.Equal((CardNewsKind.Warn, Unchanged), (result.News.Kind, result.News.Headline));
        Assert.StartsWith("Loadout first keeps a copy of OPL's setting on this PC, and that didn't work: ", result.News.Detail, StringComparison.Ordinal);
        Assert.False(result.OplMoved);
        AssertNothingSent();
    }

    [Fact]
    public async Task WhereOplHasNoSettingYetThereIsNoneToKeepAndTheMoveGoesOn()
    {
        Bay.PathFiles.Remove(FakeLoadoutBay.OplSettingPath);
        var result = await _rig.MoveAsync();

        Assert.Equal((CardNewsKind.Ok, "OPL's partition is 1 GB now"), (result.News.Kind, result.News.Headline));
        Assert.Empty(_rig.Store.For(FakeLoadoutBay.OplSettingPath));
        Assert.Contains("hdd_partition=+OPL2", _rig.Setting, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(BayWire.CommandConsoleInfo)]
    [InlineData(BayWire.CommandOplMove)]
    public async Task AnInstallThatBeganSinceTheQuestionIsSaid(uint before)
    {
        var plan = await _rig.PlanMoveAsync();
        Bay.BeforeCommand = command => Bay.InstallOpen |= command == before;
        var result = await _rig.MoveAsync(plan);

        Assert.Equal((CardNewsKind.Warn, Unchanged, "Loadout Bay is installing a game. OPL's partition can be changed when it's done."), Of(result.News));
        Assert.False(result.OplMoved);
        Assert.Equal(OplDisk.Setting, _rig.Setting);
        Assert.False(Bay.OplJobRuns);
    }

    [Fact]
    public async Task AnothersChangeThatBeganSinceTheQuestionIsNeverToldAsNothingChanged()
    {
        var plan = await _rig.PlanMoveAsync();
        await BeginsAloneAsync();
        var result = await _rig.MoveAsync(plan);

        Assert.Equal((CardNewsKind.Info, "The PS2 is changing OPL's partition", "Wait until it's done, and leave the PS2 on."), Of(result.News));
        Assert.True(Bay.OplJobRuns);
        Assert.DoesNotContain(BayWire.CommandOplCancel, Bay.Commands);
        Assert.Empty(Bay.OplRequests);
        Assert.Empty(_rig.Events);
    }

    [Fact]
    public async Task AnEarlierChangeThatWasStillToBeClearedUpIsToldBeforeAnotherBegins()
    {
        byte[] record;
        using (var other = new OplRunRig())
        {
            await BeginsAloneAsync(other);
            while (other.Bay.Partitions!.TrueForAll(partition => partition.Name != "+OPL2"))
            {
                other.Bay.StepOplJob();
            }

            record = other.Bay.PathFiles[FakeLoadoutBay.OplRecordPath];
        }

        var plan = await _rig.PlanMoveAsync();
        Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandOplMove && !Bay.PathFiles.ContainsKey(FakeLoadoutBay.OplRecordPath))
            {
                // Its partition, which has files and not the mark of the change that made it, is never removed.
                Bay.PathFiles[FakeLoadoutBay.OplRecordPath] = record;
                Bay.Partitions!.Add(new("+OPL2", 1024));
                Bay.WithFile("hdd0:+OPL2/old.bin", [1]);
            }
        };
        var result = await _rig.MoveAsync(plan);

        Assert.Equal(
            (CardNewsKind.Warn, Unchanged,
                "The last change of OPL's partition was cut short, and that is cleared up now. The unfinished copy, +OPL2, is still there: right-click it to remove it. Try again."),
            Of(result.News));
        Assert.Equal((false, OplNext.TryAgain), (result.OplMoved, result.Next));
        Assert.False(Bay.OplJobRuns);
        Assert.Equal(OplDisk.Setting, _rig.Setting);
    }

    [Fact]
    public async Task ASizeThatDoesntFitAnyMoreIsSaidWithTheWayToAnother()
    {
        var plan = await _rig.PlanMoveAsync();

        // Games took the end of the disk but for 512 MB.
        Bay.Partitions!.Add(new("PP.SLUS-20312..GAME", (37 * 1024) + 512 + 384, FakePartitionKind.Game));
        var result = await _rig.MoveAsync(plan);

        Assert.Equal((CardNewsKind.Warn, Unchanged, "The hard disk has no free place for 1 GB in one piece any more."), Of(result.News));
        Assert.Equal((OplNext.ChooseSize, "Choose another size…"), (result.Next, FilesTexts.OplNextLabel(result.Next)));
        Assert.Equal(OplDisk.Setting, _rig.Setting);
    }

    [Fact]
    public async Task ANameTakenMeanwhileAsksAgain()
    {
        var plan = await _rig.PlanMoveAsync();
        Bay.Partitions!.Add(new("+OPL2", 128));
        var result = await _rig.MoveAsync(plan);

        Assert.Equal(("Something in OPL's partition changed meanwhile", OplNext.TryAgain, false), (result.News.Headline, result.Next, result.OplMoved));
        Assert.False(Bay.OplJobRuns);
    }

    [Fact]
    public async Task ACancelBeforeTheRequestSendsNothing()
    {
        var plan = await _rig.PlanMoveAsync();
        using var cancel = new CancellationTokenSource();
        _rig.Begins = _ =>
        {
            cancel.Cancel();
            return true;
        };
        var result = await _rig.MoveAsync(plan, ct: cancel.Token);

        Assert.Equal((CardNewsKind.Warn, Unchanged, "You stopped it before anything was changed."), Of(result.News));
        Assert.False(result.OplMoved);
        AssertNothingSent();
    }

    [Fact]
    public async Task NoConnectionIsSaidAndNothingIsSent()
    {
        var plan = await _rig.PlanMoveAsync();
        _rig.Rig.ConnectFails = new LoadoutBayException("Loadout Bay didn't answer.");
        var result = await _rig.MoveAsync(plan);

        Assert.Equal((CardNewsKind.Warn, Unchanged, "Loadout Bay didn't answer."), Of(result.News));
        AssertNothingSent();
    }

    // ---- The job may run ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARequestWithoutAnAnswerMayRunAndNothingIsAskedOrChangedAfterIt(bool begun)
    {
        var plan = await _rig.PlanMoveAsync();
        var menu = _rig.Menu;
        _rig.Clear();
        (Bay.HangUpOn, Bay.HangUpAfterDoing) = ((BayWire.CommandOplMove, 1), begun);
        var result = await _rig.MoveAsync(plan);

        Assert.Equal(
            (CardNewsKind.Warn, Lost, "The PS2 may be changing OPL's partition by itself: leave it on, and connect again in about a minute. Loadout then says how it ended."), Of(result.News));
        Assert.True(result.OplMoved);
        Assert.Equal(BayWire.CommandOplMove, Bay.Commands[^1]);
        Assert.Equal(begun, Bay.OplJobRuns);
        AssertMenuUntouched(menu);
    }

    [Theory]
    [InlineData(OplMoveStep.List)]
    [InlineData(OplMoveStep.Make)]
    [InlineData(OplMoveStep.Copy)]
    [InlineData(OplMoveStep.Compare)]
    [InlineData(OplMoveStep.Switch)]
    public async Task AConnectionLostInTheJobIsNeverToldAsNothingChanged(OplMoveStep step)
    {
        var plan = await _rig.PlanMoveAsync();
        var menu = _rig.Menu;
        _rig.Clear();
        Bay.OplStepsPerStatus = 1;
        Bay.AfterOplStep = at =>
        {
            if (at == step)
            {
                Bay.AfterOplStep = null;
                Bay.DropConnection();
            }
        };
        var result = await _rig.MoveAsync(plan);

        Assert.Equal(
            (CardNewsKind.Warn, Lost, "If the PS2 is still on, it goes on by itself: leave it on, and connect again in about a minute. Loadout then says how it ended."), Of(result.News));
        Assert.Equal((true, OplNext.None), (result.OplMoved, result.Next));
        Assert.True(Bay.OplJobRuns);
        AssertMenuUntouched(menu);

        // And so it is: with nobody there it ends by itself.
        while (Bay.StepOplJob())
        {
        }

        Assert.Contains("hdd_partition=+OPL2", _rig.Setting, StringComparison.Ordinal);
        AssertMenuUntouched(menu);
    }

    [Fact]
    public async Task ALoadoutBayThatDoesntStartAgainLeavesTheMenusAsTheyAre()
    {
        var plan = await _rig.PlanMoveAsync();
        var menu = _rig.Menu;
        (Bay.NeverRestarts, _rig.RestartWait) = (true, TimeSpan.FromMilliseconds(200));
        var result = await _rig.MoveAsync(plan);

        Assert.Equal((CardNewsKind.Warn, "OPL's partition is 1 GB now", NotStarted), Of(result.News));
        Assert.True(result.OplMoved);
        AssertMenuUntouched(menu);
    }

    [Fact]
    public async Task ARestartThatTakesItsTimeIsWaitedFor()
    {
        var plan = await _rig.PlanMoveAsync();
        Bay.RestartsAfter(TimeSpan.FromMilliseconds(400));
        var result = await _rig.MoveAsync(plan);

        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        Assert.Equal(["write " + FreeHdBootCnf + " by the new Loadout Bay"], _rig.Events);
    }

    [Fact]
    public async Task ASettingThatCantBeReadBackLeavesEverythingAsItIsAndWaitsForNoRestart()
    {
        var plan = await _rig.PlanMoveAsync();
        var menu = _rig.Menu;
        Bay.OplSettingBreaksAtSwitch = true;
        var result = await _rig.MoveAsync(plan);

        Assert.Equal(
            (CardNewsKind.Warn, "Loadout can't tell where OPL keeps its files",
                "Loadout changes nothing. Switch the PS2 off and on, start Loadout Bay, then connect. Until then Loadout shows what is in +OPL, which may be older."),
            Of(result.News));
        Assert.True(result.OplMoved);
        Assert.DoesNotContain(_rig.Told, line => line.Detail.Contains("starts again", StringComparison.Ordinal));
        AssertMenuUntouched(menu);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASettingThatNamesAnotherPartitionOnceItIsReadAgainLeavesTheMenus(bool unreadable)
    {
        var plan = await _rig.PlanMoveAsync();
        var menu = _rig.Menu;
        _rig.Hears = line =>
        {
            if (line.Detail.StartsWith("Loadout Bay starts again", StringComparison.Ordinal))
            {
                Bay.OplSettingUnreadable = unreadable;
                Bay.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes(OplDisk.Setting);
            }
        };
        var result = await _rig.MoveAsync(plan);

        Assert.Equal((CardNewsKind.Warn, "Loadout can't tell where OPL keeps its files", true), (result.News.Kind, result.News.Headline, result.OplMoved));
        AssertMenuUntouched(menu);
    }

    // ---- Cancel ----

    [Theory]
    [InlineData(OplMoveStep.List, "You stopped it. OPL works as before.")]
    [InlineData(OplMoveStep.Make, Stopped)]
    [InlineData(OplMoveStep.Copy, Stopped)]
    [InlineData(OplMoveStep.Compare, Stopped)]
    public async Task ACancelStopsTheJobAndTheNewPartitionGoes(OplMoveStep step, string detail)
    {
        var plan = await _rig.PlanMoveAsync();
        var menu = _rig.Menu;
        using var cancel = CancelIn(Bay, step);
        var result = await _rig.MoveAsync(plan, ct: cancel.Token);

        Assert.Equal((CardNewsKind.Warn, Unchanged, detail), Of(result.News));
        Assert.Equal((false, true, true, OplNext.None), (result.OplMoved, result.ReadAgain, result.DiskChanged, result.Next));
        Assert.Equal((CardNewsKind.Busy, "Stopping", "Removing the new partition. This can take a few minutes. Leave the PS2 on."), Of(_rig.Told[^1]));

        // Loadout may be closed from where the PS2 has the stop on, as it takes the partition away by itself.
        Assert.Equal([false, true], _rig.Told.Where(line => line.Headline == "Stopping").Select(line => line.MayLeave));
        Assert.False(Bay.OplJobRuns);
        Assert.DoesNotContain(Bay.Partitions!, partition => partition.Name == "+OPL2");
        Assert.Equal(OplDisk.Setting, _rig.Setting);
        AssertMenuUntouched(menu);
    }

    [Fact]
    public async Task ACancelWhileTheRequestIsOutSaysSoAtOnceAndStopsTheJobItBegan()
    {
        var plan = await _rig.PlanMoveAsync();
        using var cancel = new CancellationTokenSource();
        var stopping = false;
        Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandOplMove)
            {
                cancel.Cancel();
                stopping = _rig.Told[^1].Headline == "Stopping";
            }
        };
        var result = await _rig.MoveAsync(plan, ct: cancel.Token);

        Assert.True(stopping);
        Assert.Equal((CardNewsKind.Warn, Unchanged), (result.News.Kind, result.News.Headline));
        Assert.StartsWith("You stopped it. OPL works as before", result.News.Detail, StringComparison.Ordinal);
        Assert.Contains(BayWire.CommandOplCancel, Bay.Commands);
        Assert.False(Bay.OplJobRuns);
        Assert.Equal(OplDisk.Setting, _rig.Setting);
    }

    [Fact]
    public async Task ACancelThatComesTooLateChangesNothingOfTheEnd()
    {
        var plan = await _rig.PlanMoveAsync();
        using var cancel = CancelIn(Bay, OplMoveStep.Switch);
        var result = await _rig.MoveAsync(plan, ct: cancel.Token);

        Assert.Equal((CardNewsKind.Ok, "OPL's partition is 1 GB now"), (result.News.Kind, result.News.Headline));
        Assert.True(result.OplMoved);
        Assert.Equal(["write " + FreeHdBootCnf + " by the new Loadout Bay"], _rig.Events);
        Assert.Equal("Changing Free HDBoot's menu. Leave the PS2 on.", _rig.Told[^1].Detail);
    }

    [Fact]
    public async Task AStopThatFindsTheSwitchBegunLetsThePageGoOn()
    {
        var plan = await _rig.PlanMoveAsync();
        using var cancel = new CancellationTokenSource();

        // Pressed in the check, and the job is past its switch as the stop arrives.
        Bay.OplStepsPerStatus = 1;
        Bay.AfterOplStep = step =>
        {
            if (step == OplMoveStep.Compare)
            {
                cancel.Cancel();
            }
        };
        Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandOplCancel)
            {
                Bay.StepOplJob(10_000);
            }
        };
        var result = await _rig.MoveAsync(plan, ct: cancel.Token);

        Assert.Equal((CardNewsKind.Ok, "OPL's partition is 1 GB now"), (result.News.Kind, result.News.Headline));
        // Until the job says that it is switched; then nothing says any more that the new partition is being removed.
        var after = _rig.Told.Skip(_rig.Told.FindIndex(line => line.Headline == "Stopping") + 1).Select(line => line.Detail).ToList();
        Assert.Contains("Loadout Bay starts again on the PS2. The TV may go dark for a moment: leave the PS2 on.", after);
        Assert.Equal("Changing Free HDBoot's menu. Leave the PS2 on.", after[^1]);
    }

    [Fact]
    public async Task ALoadoutBayThatStaysInTheOldPartitionIsSaidAndNoMenuNamesTheOther()
    {
        var plan = await _rig.PlanMoveAsync();
        var menu = _rig.Menu;

        // The job ends without the restart that was to come.
        Bay.AfterOplStep = step =>
        {
            if (step == OplMoveStep.Switch)
            {
                Bay.ConsoleInfo = Bay.ConsoleInfo.Replace("bay=hdd0:+OPL/", "bay=hdd0:+MEDIA/", StringComparison.Ordinal);
            }
        };
        var result = await _rig.MoveAsync(plan);

        Assert.Equal(
            (CardNewsKind.Warn, "OPL's partition is 1 GB now", "Loadout Bay still runs from the old partition, +OPL, so the start-up menu stays as it is. Both work."), Of(result.News));
        Assert.Equal((true, OplNext.Finish), (result.OplMoved, result.Next));
        AssertMenuUntouched(menu);
    }

    [Fact]
    public async Task ACancelInTheWaitForTheTurnSendsNothingAndSaysForWhatItWaited()
    {
        var plan = await _rig.PlanMoveAsync();
        using var cancel = new CancellationTokenSource();
        using var install = await _rig.Rig.Turn.TakeAsync(BayUse.Install, CancellationToken.None);
        _rig.Hears = line =>
        {
            Assert.Equal((CardNewsKind.Busy, "Waiting for Loadout Bay", "An install is using it."), Of(line));
            cancel.Cancel();
        };
        var run = _rig.Runner.MoveOplAsync(plan, OplRunRig.Size(plan), new InlineProgress<CardNews>(line => _rig.Hears(line)), cancel.Token);
        Assert.Equal((CardNewsKind.Warn, Unchanged, "You stopped it before anything was changed."), Of((await run).News));
        AssertNothingSent();
    }

    // ---- How it can end ----

    [Theory]
    [InlineData(OplMoveStep.List, BayWire.StatusIo, "ART/SLUS_200.01_COV.png", OplMoveWhy.Read, OplNext.TryAgain,
        "The hard disk gave an error at ART/SLUS_200.01_COV.png. If this comes back and you can do without that file, delete it on the Files tab. OPL works as before.")]
    [InlineData(OplMoveStep.Copy, BayWire.StatusIo, "VMC/Card%7E1.bin", OplMoveWhy.Read, OplNext.TryAgain,
        "The hard disk gave an error at VMC/Card~1.bin. If this comes back and you can do without that file, delete it on the Files tab. OPL works as before, and the new partition is removed.")]
    [InlineData(OplMoveStep.Copy, BayWire.StatusIo, "OPNPS2LD.ELF", OplMoveWhy.Write, OplNext.TryAgain,
        "The hard disk gave an error while the copy was written, and may be failing. OPL works as before, and the new partition is removed.")]
    [InlineData(OplMoveStep.Compare, 0, "VMC/SLUS_200.01_0.bin", OplMoveWhy.Differs, OplNext.TryAgain,
        "The copy of VMC/SLUS_200.01_0.bin wasn't the same as the file. OPL works as before, and the new partition is removed.")]
    [InlineData(OplMoveStep.Compare, 0, "VMC/SLUS_200.01_0.bin", OplMoveWhy.Pieces, OplNext.TryAgain,
        "The hard disk's free room is too scattered for OPL's memory card SLUS_200.01_0.bin. OPL works as before, and the new partition is removed.")]
    [InlineData(OplMoveStep.List, BayWire.StatusTooLarge, "ART/SLUS_200.01_COV.png", OplMoveWhy.CantCopy, OplNext.TryAgain,
        "Loadout Bay can't copy ART/SLUS_200.01_COV.png: it is 4 GB or more. If you don't need it, delete it on the Files tab, then try again. OPL works as before.")]
    [InlineData(OplMoveStep.List, BayWire.StatusNameTooLong, "ART/SLUS_200.01_COV.png", OplMoveWhy.CantCopy, OplNext.TryAgain,
        "Loadout Bay can't copy ART/SLUS_200.01_COV.png, because of its name. Rename or delete it on the PS2, with wLaunchELF, then try again. OPL works as before.")]
    [InlineData(OplMoveStep.Copy, BayWire.StatusNoSpace, "OPNPS2LD.ELF", OplMoveWhy.Room, OplNext.ChooseSize,
        "OPL's files need more room than 1 GB. Choose a bigger size. OPL works as before, and the new partition is removed.")]
    [InlineData(OplMoveStep.Make, BayWire.StatusNoSpace, "", OplMoveWhy.Make, OplNext.ChooseSize,
        "The hard disk has no free place for 1 GB in one piece any more. OPL works as before.")]
    [InlineData(OplMoveStep.Make, BayWire.StatusIo, "", OplMoveWhy.Make, OplNext.TryAgain,
        "The hard disk gave an error while the new partition was made, and may be failing. OPL works as before.")]
    [InlineData(OplMoveStep.Switch, BayWire.StatusIo, "", OplMoveWhy.Setting, OplNext.TryAgain,
        "Loadout Bay couldn't change OPL's setting. OPL works as before, and the new partition is removed.")]
    [InlineData(OplMoveStep.Switch, BayWire.StatusNoSpace, "", OplMoveWhy.Record, OplNext.TryAgain,
        "Loadout Bay couldn't change OPL's setting: the hard disk's partition __common is full. Deleting files there on the Files tab makes room. OPL works as before, and the new partition is removed.")]
    public async Task EachFailureSaysWhyAndWhatIsLeft(OplMoveStep step, int status, string path, OplMoveWhy why, OplNext next, string detail)
    {
        var plan = await _rig.PlanMoveAsync();
        var menu = _rig.Menu;
        Bay.OplStepsPerStatus = 1;
        Bay.FailOplStep(step, status, path, why);
        var result = await _rig.MoveAsync(plan);

        Assert.Equal((CardNewsKind.Warn, Unchanged, detail), Of(result.News));
        Assert.Equal((false, true, true, next), (result.OplMoved, result.ReadAgain, result.DiskChanged, result.Next));
        Assert.DoesNotContain(Bay.Partitions!, partition => partition.Name == "+OPL2");
        Assert.Equal(OplDisk.Setting, _rig.Setting);
        AssertMenuUntouched(menu);
    }

    [Fact]
    public async Task ANewPartitionThatCouldntBeRemovedIsNeverToldAsGone()
    {
        var plan = await _rig.PlanMoveAsync();
        Bay.PartRemoveStatus = BayWire.StatusIo;
        Bay.FailOplStep(OplMoveStep.Copy, BayWire.StatusIo, "OPNPS2LD.ELF", OplMoveWhy.Write);
        var result = await _rig.MoveAsync(plan);

        Assert.Equal(
            "The hard disk gave an error while the copy was written, and may be failing. OPL works as before. The unfinished copy, +OPL2, is still there: right-click it to remove it.",
            result.News.Detail);
        Assert.Contains(Bay.Partitions!, partition => partition.Name == "+OPL2");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWriteTheDiskRefusedAtTheSwitchIsSaidAndNoMenuIsChanged(bool switched)
    {
        var plan = await _rig.PlanMoveAsync();
        var menu = _rig.Menu;
        Bay.OplSwitchRefused = switched;
        var result = await _rig.MoveAsync(plan);

        Assert.Equal(
            switched
                ? (CardNewsKind.Warn, "OPL's partition is 1 GB now, but the hard disk has a problem", "It refused a write, and may be failing. Back up your saves on Memory cards now.")
                : (CardNewsKind.Warn, Unchanged, "The hard disk refused a write, and may be failing. OPL works as before. Back up your saves on Memory cards."),
            Of(result.News));
        Assert.Equal((switched, OplNext.None), (result.OplMoved, result.Next));
        AssertMenuUntouched(menu);
    }

    [Fact]
    public async Task ADoubtWhetherThePowerWentIsSaidAfterTheUsualNews()
    {
        const string Doubt = " If the PS2 wasn't switched off just then, the hard disk may be failing: back up your saves.";
        var plan = await _rig.PlanMoveAsync();
        Bay.FailOplStep(OplMoveStep.Copy, BayWire.StatusIo, "OPNPS2LD.ELF", OplMoveWhy.RefusedOrCut);
        var result = await _rig.MoveAsync(plan);

        Assert.Equal((CardNewsKind.Warn, Unchanged, "Loadout Bay couldn't finish it. OPL works as before, and the new partition is removed." + Doubt), Of(result.News));
        Assert.Equal(
            (CardNewsKind.Warn, "Now", "Detail." + Doubt), Of(FilesTexts.OplDone("Now", "Detail.", string.Empty, OplMoveDoubt.CantTell, [])));
    }

    // ---- The menus ----

    [Fact]
    public async Task AnItemThatCameSinceTheQuestionStaysAsItIsAndTheNamedOnesChange()
    {
        const string Nhddl = "hdd0:+OPL:pfs:/APPS/NHDDL/nhddl.elf";
        Bay.WithFile("hdd0:+OPL/APPS/NHDDL/nhddl.elf", [1]);
        var plan = await _rig.PlanMoveAsync();
        _rig.PutMenu(OplRunRig.OplItem, OplRunRig.BayItem, "NHDDL|" + Nhddl);
        var result = await _rig.MoveAsync(plan);

        Assert.Equal(
            (CardNewsKind.Ok, "OPL's partition is 1 GB now", "1 GB is free. " + Backup + " Free HDBoot's item NHDDL still starts from the old partition. That works."), Of(result.News));
        Assert.Equal([Nhddl], _rig.Paths("NHDDL"));
        Assert.Equal(OplRunRig.New + OplRunRig.BayPath, _rig.Paths("Loadout Bay")[0]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnItemWithoutAFreePathIsChangedOnlyWhereItsLauncherSurelyReachesTheNewPartition(bool past)
    {
        PutFullItem();
        if (past)
        {
            PutNewPartitionPast128GiB();
        }

        var plan = await _rig.PlanMoveAsync();
        Assert.Contains("Tool", Assert.Single(plan.Menus.Changes).Items);
        var result = await _rig.MoveAsync(plan);

        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        Assert.Equal([(past ? OplRunRig.Old : OplRunRig.New) + Tool, "mass:/TOOL.ELF", "mc0:/TOOL.ELF"], _rig.Paths("Tool"));
        Assert.Equal([OplRunRig.New + OplRunRig.BayPath, OplRunRig.Old + OplRunRig.BayPath], _rig.Paths("Loadout Bay"));
        Assert.Equal(past, result.News.Detail.EndsWith(" Free HDBoot's item Tool still starts from the old partition. That works.", StringComparison.Ordinal));
    }

    private const string Tool = "/APPS/TOOL/tool.elf";

    // An item, Tool, whose three paths are all taken.
    private void PutFullItem()
    {
        Bay.WithFile("hdd0:+OPL" + Tool, [1]);
        Bay.PathFiles[FreeHdBootCnf] = Latin1(
            MenuText(OplRunRig.OplItem, OplRunRig.BayItem, "Tool|" + OplRunRig.Old + Tool) + "path2_OSDSYS_ITEM_3 = mass:/TOOL.ELF\r\npath3_OSDSYS_ITEM_3 = mc0:/TOOL.ELF\r\n");
    }

    // The new partition comes after the first 128 GiB, which Free HDBoot wasn't seen to read.
    private void PutNewPartitionPast128GiB()
    {
        Bay.Disk = new BayFreeSpace(300UL << 21, 0);
        Bay.Partitions!.Add(new("PP.SLUS-20312..GAME", 140 * 1024, FakePartitionKind.Game));
    }

    [Fact]
    public async Task AMenuTheQuestionDidntNameIsntChanged()
    {
        var plan = await _rig.PlanMoveAsync();
        Bay.WithCard(1).WithLauncher("fmcb", OplRunRig.CardMenu, Latin1(MenuText(OplRunRig.OplItem)));
        var before = Bay.PathFiles[OplRunRig.CardMenu];
        var result = await _rig.MoveAsync(plan);

        Assert.Equal(before, Bay.PathFiles[OplRunRig.CardMenu]);
        Assert.Equal(["write " + FreeHdBootCnf + " by the new Loadout Bay"], _rig.Events);
        Assert.EndsWith(" FreeMcBoot's item Open PS2 Loader still starts from the old partition. That works.", result.News.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACardTakenOutBeforeItsMenuIsSavedIsSaidAndTheOtherMenuIsChanged(bool beforeTheRead)
    {
        Bay.WithCard(1).WithLauncher("fmcb", OplRunRig.CardMenu, Latin1(MenuText(OplRunRig.OplItem)));
        var plan = await _rig.PlanMoveAsync();
        Assert.Equal(2, plan.Menus.Changes.Count);
        void TakeOut()
        {
            Bay.PathFiles.Remove(OplRunRig.CardMenu);
            Bay.PathFolders.RemoveWhere(path => path.StartsWith("mc0:", StringComparison.Ordinal));
            Bay.ConsoleInfo = Bay.ConsoleInfo.Replace("launcher=fmcb|" + OplRunRig.CardMenu + "\n", string.Empty, StringComparison.Ordinal);
        }

        _rig.Hears = line =>
        {
            if (beforeTheRead ? line.Detail.StartsWith("Loadout Bay starts again", StringComparison.Ordinal) : line.Detail.Contains("on memory card 1", StringComparison.Ordinal))
            {
                TakeOut();
            }
        };
        var result = await _rig.MoveAsync(plan);

        Assert.Equal(
            (CardNewsKind.Warn, "OPL's partition is 1 GB now, but FreeMcBoot's menu on memory card 1 wasn't changed",
                "Memory card 1 isn't in the PS2. Its items still start the copies in +OPL, which work as before."),
            Of(result.News));
        Assert.Equal((true, OplNext.Finish, "Finish"), (result.OplMoved, result.Next, FilesTexts.OplNextLabel(result.Next)));
        Assert.Equal(OplRunRig.New + OplRunRig.BayPath, _rig.Paths("Loadout Bay")[0]);
    }

    [Fact]
    public async Task AMenuOnACardSaysToLeaveTheCardIn()
    {
        Bay.WithCard(1).WithLauncher("fmcb", OplRunRig.CardMenu, Latin1(MenuText(OplRunRig.OplItem)));
        var result = await _rig.MoveAsync();

        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        Assert.Contains(_rig.Told, line => line.Detail == "Changing FreeMcBoot's menu on memory card 1. Leave the PS2 on, and memory card 1 in it.");
        Assert.Equal(OplRunRig.New + "/APPS/OPL/OPNPS2LD.ELF", _rig.Paths("Open PS2 Loader", OplRunRig.CardMenu)[0]);
    }

    [Fact]
    public async Task AMenuSaveCutShortSaysToConnectBeforeThePs2GoesOff()
    {
        var plan = await _rig.PlanMoveAsync();
        _rig.BeforePath = (command, _) =>
        {
            if (command == BayWire.CommandPathWrite)
            {
                Bay.DropConnection();
            }
        };
        var result = await _rig.MoveAsync(plan);

        Assert.Equal(
            (CardNewsKind.Warn, "OPL's partition is 1 GB now, but the start-up menu needs a look",
                "The connection was lost while Loadout changed Free HDBoot's menu. Connect again before you switch the PS2 off."),
            Of(result.News));
        Assert.True(result.OplMoved);
    }

    // The news after Finish promise Restore previous menu… only where it takes the old menu: its Loadout Bay went meanwhile.
    [Fact]
    public async Task FinishDoesntPromiseAMenuWhoseLoadoutBayIsGone()
    {
        var plan = await _rig.PlanMoveAsync();
        _rig.Hears = line =>
        {
            if (line.Detail.StartsWith("Changing Free HDBoot", StringComparison.Ordinal))
            {
                _rig.PutMenu(OplRunRig.OplItem, OplRunRig.BayItem, "wLaunchELF|mass:/WLE.ELF");
            }
        };
        Assert.Equal(OplNext.Finish, (await _rig.MoveAsync(plan)).Next);
        _rig.Hears = null;
        Bay.PathFiles.Remove("hdd0:+OPL" + OplRunRig.BayPath);

        var result = await _rig.FinishAsync(await _rig.PlanFinishAsync());

        Assert.Equal((CardNewsKind.Ok, "Free HDBoot's menu starts its programs from +OPL2 now", "The old menu is kept on this PC."), Of(result.News));
        Assert.NotEmpty(_rig.Store.For(FreeHdBootCnf));
    }

    [Fact]
    public async Task AMenuItCantSaveKeepsItsOldOneAndFinishDoesItLater()
    {
        var plan = await _rig.PlanMoveAsync();
        _rig.Hears = line =>
        {
            if (line.Detail.StartsWith("Changing Free HDBoot", StringComparison.Ordinal))
            {
                _rig.PutMenu(OplRunRig.OplItem, OplRunRig.BayItem, "wLaunchELF|mass:/WLE.ELF");
            }
        };
        var result = await _rig.MoveAsync(plan);

        Assert.Equal(
            (CardNewsKind.Warn, "OPL's partition is 1 GB now, but Free HDBoot's menu wasn't changed",
                "FREEHDB.CNF changed on the PS2 since Loadout read it. Its items still start the copies in +OPL, which work as before."),
            Of(result.News));
        Assert.Equal(OplNext.Finish, result.Next);
        Assert.Empty(_rig.Events);

        _rig.Hears = null;
        var finish = await _rig.PlanFinishAsync();
        Assert.Null(finish.Refusal);
        Assert.Equal((false, "+OPL2"), (finish.RestartsBay, finish.To));
        Assert.Equal(["Open PS2 Loader", "Loadout Bay"], Assert.Single(finish.Menus.Changes).Items);
        _rig.Clear();
        result = await _rig.FinishAsync(finish);

        Assert.Equal(
            (CardNewsKind.Ok, "Free HDBoot's menu starts its programs from +OPL2 now", "The old menu is kept: Restore previous menu… on the Start-up menu tab brings it back."),
            Of(result.News));
        Assert.Empty(Bay.OplRequests);
        Assert.Equal(OplRunRig.New + OplRunRig.BayPath, _rig.Paths("Loadout Bay")[0]);
        Assert.Equal(["mass:/WLE.ELF"], _rig.Paths("wLaunchELF"));
    }

    [Fact]
    public async Task AButtonNamedOtherwiseAfterTheMoveIsStillTheOneTheQuestionNamed()
    {
        // Its name comes from the apps in OPL's partition, whose folder is another one after the move.
        Bay.WithFile("hdd0:+OPL/APPS/NHDDL/nhddl.elf", [0x7F, (byte)'E', (byte)'L', (byte)'F', 2]);
        Bay.WithFile("hdd0:+OPL/APPS/NHDDL/title.cfg", Latin1("title=My games\nboot=nhddl.elf\n"));
        Bay.WithCard(1).WithLauncher("ps2bbl", "mc0:/PS2BBL/CONFIG.INI", Latin1("LK_CROSS_E1 = hdd0:+OPL:pfs:/APPS/NHDDL/nhddl.elf\r\n"));
        var plan = await _rig.PlanMoveAsync();
        Assert.Contains(plan.Menus.Changes, change => change.Menu.IsButtons);
        await _rig.MoveAsync(plan);

        Assert.StartsWith("LK_CROSS_E1 = hdd0:+OPL2:pfs:/APPS/NHDDL/nhddl.elf\r\n", Encoding.Latin1.GetString(Bay.PathFiles["mc0:/PS2BBL/CONFIG.INI"]), StringComparison.Ordinal);
    }

    // ---- Loadout Bay from memory ----

    [Fact]
    public async Task TheOlderLoadoutBayInTheNewPartitionIsUpdatedBeforeTheMenus()
    {
        _rig.Elf = [0x7F, (byte)'E', (byte)'L', (byte)'F', 9, 9, 9];
        Bay.PutBay("+OPL", "0.11.0");
        var plan = await _rig.PlanMoveAsync(updates: "0.12.0");
        byte[]? savedBefore = null;
        _rig.BeforePath = (command, _) => savedBefore ??= command == BayWire.CommandPathWrite ? Bay.SavedElf : null;
        var result = await _rig.MoveAsync(plan);

        Assert.Equal((CardNewsKind.Ok, "OPL's partition is 1 GB now", "1 GB is free. " + Backup), Of(result.News));
        Assert.Equal(_rig.Elf, Assert.Single(Bay.StartedElfs));
        Assert.Equal(_rig.Elf, savedBefore);
        Assert.Contains(_rig.Told, line => line.Detail == "Saving Loadout Bay 0.12.0 in the new partition. The TV may go dark for a moment: leave the PS2 on.");
        Assert.Equal(OplRunRig.New + OplRunRig.BayPath, _rig.Paths("Loadout Bay")[0]);
    }

    [Fact]
    public async Task AnUpdateThatIsntSavedIsSaidAndTheMenusAreChanged()
    {
        _rig.Elf = [0x7F, (byte)'E', (byte)'L', (byte)'F', 9, 9, 9];
        var plan = await _rig.PlanMoveAsync(updates: "0.12.0");
        Bay.ElfSaveStatus = BayWire.StatusNoSpace;
        var result = await _rig.MoveAsync(plan);

        Assert.Equal((CardNewsKind.Warn, "OPL's partition is 1 GB now"), (result.News.Kind, result.News.Headline));
        Assert.StartsWith("1 GB is free. " + Backup + " Loadout Bay's update wasn't saved there. ", result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(OplRunRig.New + OplRunRig.BayPath, _rig.Paths("Loadout Bay")[0]);
    }

    [Fact]
    public async Task AnUpdateThatNeverStartsLeavesTheMenusAsTheyAre()
    {
        _rig.Elf = [0x7F, (byte)'E', (byte)'L', (byte)'F', 9, 9, 9];
        var plan = await _rig.PlanMoveAsync(updates: "0.12.0");
        var menu = _rig.Menu;
        Bay.NewCopyNeverStarts = true;
        _rig.RestartWait = TimeSpan.FromMilliseconds(500);
        var result = await _rig.MoveAsync(plan);

        Assert.Equal((CardNewsKind.Warn, "OPL's partition is 1 GB now, but Loadout Bay wasn't updated"), (result.News.Kind, result.News.Headline));
        Assert.True(result.OplMoved);
        AssertMenuUntouched(menu);
    }

    [Fact]
    public async Task ALoadoutBayThatRunsFromItsOwnFileIsntUpdated()
    {
        _rig.Elf = [0x7F, (byte)'E', (byte)'L', (byte)'F', 9, 9, 9];
        Assert.Equal(CardNewsKind.Ok, (await _rig.MoveAsync()).News.Kind);
        Assert.Empty(Bay.StartedElfs);
    }

    // ---- Switch ----

    [Fact]
    public async Task SwitchingBackTellsWhatStaysBehindAndPointsTheMenuBack()
    {
        await _rig.MovedAsync();
        var plan = await _rig.PlanSwitchAsync("+OPL");

        Assert.Null(plan.Refusal);
        var question = plan.Question!;
        Assert.Equal(
            ("Switch OPL back to +OPL?", CardQuestionKind.Warn, true, "_Switch back", "Cancel"), (question.Title, question.Kind, question.CancelIsDefault, question.Confirm, question.Cancel));
        Assert.Equal(
            "Saves made since 22 Dec 2026 won't be there: they stay in +OPL2, with apps, artwork and settings changed since. Switch OPL to +OPL2 again to have them back.", question.Body);
        Assert.Equal(["Changed: Free HDBoot's menu starts Open PS2 Loader and Loadout Bay from +OPL", "Kept: +OPL2, with everything in it"], question.Items);
        Assert.Equal("This takes about a minute. Leave the PS2 on until it's done.", question.Note);
        AssertNothingSent(_rig.Setting);

        var result = await _rig.SwitchAsync(plan);

        Assert.Equal(
            (CardNewsKind.Ok, "OPL uses +OPL again", "64 MB is free, as before the change. +OPL2 stays on the hard disk with what changed since. To have that back, switch OPL to it again."),
            Of(result.News));
        Assert.True(result.OplMoved);
        var asked = Assert.Single(Bay.OplRequests);
        Assert.Equal((BayWire.CommandOplSwitch, "+OPL", "+OPL2", "2026-12-22"), (asked.Command, asked.To, asked.From, asked.Date));
        Assert.Equal(["write " + FreeHdBootCnf + " by the new Loadout Bay"], _rig.Events);
        Assert.Equal([OplRunRig.Old + OplRunRig.BayPath, OplRunRig.New + OplRunRig.BayPath], _rig.Paths("Loadout Bay"));
        Assert.All(_rig.Told, line => Assert.Equal(("Switching OPL back to +OPL", true), (line.Headline, line.NoStop is not null || line == _rig.Told[0])));
        Assert.Equal(2, _rig.Store.For(FakeLoadoutBay.OplSettingPath).Count);
    }

    [Fact]
    public async Task SwitchingOnAgainSaysWhatTheOtherPartitionHas()
    {
        await _rig.MovedAsync();
        await _rig.SwitchAsync(await _rig.PlanSwitchAsync("+OPL"));
        _rig.Clear();
        var plan = await _rig.PlanSwitchAsync("+OPL2");

        Assert.Equal(("Switch OPL to +OPL2?", "_Switch OPL"), (plan.Question!.Title, plan.Question.Confirm));
        Assert.Equal("+OPL2 has what OPL had on 22 Dec 2026. Saves made since then stay in +OPL.", plan.Question.Body);
        var result = await _rig.SwitchAsync(plan);

        Assert.Equal(
            (CardNewsKind.Ok, "OPL uses +OPL2 again", "1 GB is free. +OPL stays on the hard disk with what changed since. To have that back, switch OPL to it again."), Of(result.News));
        Assert.Equal([OplRunRig.New + OplRunRig.BayPath, OplRunRig.Old + OplRunRig.BayPath], _rig.Paths("Loadout Bay"));
    }

    [Fact]
    public async Task WithoutADateTheQuestionSaysSinceTheMove()
    {
        await _rig.MovedAsync();
        Bay.PathFiles[FakeLoadoutBay.OplRecordPath] = Encoding.ASCII.GetBytes(
            Encoding.ASCII.GetString(Bay.PathFiles[FakeLoadoutBay.OplRecordPath]).Replace("2026-12-22", string.Empty, StringComparison.Ordinal));
        var plan = await _rig.PlanSwitchAsync("+OPL");
        Assert.StartsWith("Saves made since OPL moved to +OPL2 won't be there: they stay in +OPL2,", plan.Question!.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutLoadoutBayInTheOtherPartitionItStaysWhereItIsAndIsntWaitedFor()
    {
        await _rig.MovedAsync();
        Bay.PathFiles.Remove("hdd0:+OPL" + OplRunRig.BayPath);
        _rig.RestartWait = TimeSpan.FromMinutes(10);
        var plan = await _rig.PlanSwitchAsync("+OPL");

        // The item for what isn't there stays, and the question says so.
        Assert.Equal(
            [
                "Changed: Free HDBoot's menu starts Open PS2 Loader from +OPL",
                "Not changed: Free HDBoot's menu goes on starting Loadout Bay from +OPL2, as +OPL doesn't have it",
                "Kept: +OPL2, with everything in it",
            ],
            plan.Question!.Items);
        var result = await _rig.SwitchAsync(plan);

        Assert.Equal((CardNewsKind.Ok, "OPL uses +OPL again"), (result.News.Kind, result.News.Headline));
        Assert.Equal([OplRunRig.New + OplRunRig.BayPath, OplRunRig.Old + OplRunRig.BayPath], _rig.Paths("Loadout Bay"));
        Assert.Equal(OplRunRig.Old + "/APPS/OPL/OPNPS2LD.ELF", _rig.Paths("Open PS2 Loader")[0]);
    }

    [Theory]
    [InlineData("+MEDIA", "+MEDIA isn't on this hard disk any more, or OPL never used it.")]
    [InlineData("+OPL2", "+OPL2 isn't on this hard disk any more, or OPL never used it.")]
    [InlineData("+OPL7", "+OPL7 isn't on this hard disk any more, or OPL never used it.")]
    public async Task OnlyAPartitionOplUsedIsSwitchedTo(string to, string reason)
    {
        await _rig.MovedAsync();
        var plan = await _rig.PlanSwitchAsync(to);
        Assert.Null(plan.Question);
        Assert.Equal((CardNewsKind.Warn, "OPL still uses +OPL2", reason), Of(plan.Refusal!.News));
        Assert.Same(plan.Refusal, await _rig.SwitchAsync(plan));
        Assert.Empty(Bay.OplRequests);
    }

    // The reasons a control for the change gives, in its words: neither names a message that may not be there.
    [Fact]
    public async Task ASwitchWaitsForAChangeThatWasCutShortAndForALostSetting()
    {
        using (var bay = await _rig.Rig.ConnectAsync())
        {
            await bay.MoveOplAsync("+OPL2", 1024, "+OPL", new DateOnly(2026, 12, 24), "0123456789abcdef", OplDisk.NoEarlier);
        }

        Bay.CutOplJobAfter(20);
        Bay.StepOplJob(100_000);
        Assert.True(Bay.WasCut);
        _rig.Clear();
        var plan = await _rig.PlanSwitchAsync("+OPL2");
        Assert.Null(plan.Question);
        Assert.Equal(
            (CardNewsKind.Warn, "OPL still uses +OPL", "The last change of OPL's partition was cut short. Connect again: Loadout clears that up first."), Of(plan.Refusal!.News));

        Bay.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("nothing here\r\n");
        plan = await _rig.PlanSwitchAsync("+OPL2");
        Assert.Null(plan.Question);
        Assert.Equal("OPL's setting is lost. First choose the partition that has OPL's files.", plan.Refusal!.News.Detail);
        Assert.Empty(Bay.OplRequests);
    }

    [Fact]
    public async Task ASwitchThatFailsSaysThatOplStillUsesTheOtherOne()
    {
        await _rig.MovedAsync();
        var plan = await _rig.PlanSwitchAsync("+OPL");
        var menu = _rig.Menu;
        _rig.Clear();
        Bay.FailOplStep(OplMoveStep.Switch, BayWire.StatusIo);
        var result = await _rig.SwitchAsync(plan);

        Assert.Equal((CardNewsKind.Warn, "OPL still uses +OPL2", "Loadout Bay couldn't change OPL's setting. OPL works as before."), Of(result.News));
        Assert.False(result.OplMoved);
        Assert.Equal(menu, _rig.Menu);
        Assert.Empty(_rig.Events);
    }

    [Fact]
    public async Task ASecondMoveTakesTheItemsOfBothOldPartitionsAlong()
    {
        await _rig.MovedAsync();
        var plan = await _rig.PlanMoveAsync();
        Assert.Equal(("+OPL2", "+OPL3"), (plan.From, plan.To));
        var result = await _rig.MoveAsync(plan, 512);

        Assert.Equal((CardNewsKind.Ok, "OPL's partition is 512 MB now", "501 MB is free. The old partition, +OPL2 (1 GB), stays as a backup."), Of(result.News));
        Assert.Equal(["hdd0:+OPL3:pfs:" + OplRunRig.BayPath, OplRunRig.New + OplRunRig.BayPath], _rig.Paths("Loadout Bay"));
        Assert.Equal("hdd0:+OPL3" + OplRunRig.BayPath, (await _rig.ReadAsync()).Info.BayPath);
    }

    // ---- What was found running, and what was left ----

    [Fact]
    public async Task AJobFoundRunningIsShownToItsEndWithNoMenuChangedAndTheRestOffered()
    {
        await BeginsAloneAsync();
        var menu = _rig.Menu;
        var result = await _rig.WatchAsync();

        Assert.Equal(
            (CardNewsKind.Info, "OPL uses its new partition; one step is left",
                "Free HDBoot's menu still starts the programs in the old one. Finish changes that, and keeps the old menu."),
            Of(result.News));
        Assert.Equal((true, OplNext.Finish), (result.OplMoved, result.Next));
        Assert.All(_rig.Told, line => Assert.StartsWith("Changing OPL's partition", line.Headline, StringComparison.Ordinal));
        AssertMenuUntouched(menu);

        // Finish, with Loadout Bay in the new partition already.
        var finish = await _rig.PlanFinishAsync();
        Assert.False(finish.RestartsBay);
        await _rig.FinishAsync(finish);
        Assert.Equal(OplRunRig.New + OplRunRig.BayPath, _rig.Paths("Loadout Bay")[0]);
        finish = await _rig.PlanFinishAsync();
        Assert.Equal((CardNewsKind.Info, "Nothing is left to do", "The PS2 starts its programs from +OPL2 already."), Of(finish.Refusal!.News));
    }

    [Fact]
    public async Task FinishStartsLoadoutBayAgainFromTheNewPartitionAndThenChangesTheMenu()
    {
        // The PS2 went off after the switch, and its menu started the old copy.
        await _rig.MovedAsync();
        _rig.PutMenu(OplRunRig.OplItem, OplRunRig.BayItem);
        Bay.StartedBy(BayStart.Launcher, "+OPL");
        var plan = await _rig.PlanFinishAsync();
        Assert.True(plan.RestartsBay);
        _rig.Clear();
        var setting = _rig.Setting;
        var result = await _rig.FinishAsync(plan);

        Assert.Equal((CardNewsKind.Ok, "Free HDBoot's menu starts its programs from +OPL2 now"), (result.News.Kind, result.News.Headline));
        var asked = Assert.Single(Bay.OplRequests);
        Assert.Equal((BayWire.CommandOplSwitch, "+OPL2", "+OPL2"), (asked.Command, asked.To, asked.From));
        Assert.Equal(["write " + FreeHdBootCnf + " by the new Loadout Bay"], _rig.Events);
        Assert.Equal(setting, _rig.Setting);
        Assert.Equal("Changing the start-up menu", _rig.Told[^1].Headline);
        Assert.Equal("hdd0:+OPL2" + OplRunRig.BayPath, (await _rig.ReadAsync()).Info.BayPath);
    }

    [Fact]
    public async Task FinishLeavesTheMenusWhereLoadoutBayDoesntStartAgain()
    {
        await _rig.MovedAsync();
        _rig.PutMenu(OplRunRig.OplItem, OplRunRig.BayItem);
        Bay.StartedBy(BayStart.Launcher, "+OPL");
        var plan = await _rig.PlanFinishAsync();
        _rig.Clear();
        var menu = _rig.Menu;
        (Bay.NeverRestarts, _rig.RestartWait) = (true, TimeSpan.FromMilliseconds(200));
        var result = await _rig.FinishAsync(plan);

        Assert.Equal((CardNewsKind.Warn, "OPL uses +OPL2", NotStarted), Of(result.News));
        Assert.Equal(menu, _rig.Menu);
        Assert.Empty(_rig.Events);
    }

    // A move begun by another Loadout that went away.
    private Task BeginsAloneAsync() => BeginsAloneAsync(_rig);

    private static async Task BeginsAloneAsync(OplRunRig rig)
    {
        await rig.ReadAsync();
        using (var bay = await rig.Rig.ConnectAsync())
        {
            await bay.MoveOplAsync("+OPL2", 1024, "+OPL", new DateOnly(2026, 12, 22), "0123456789abcdef", OplDisk.NoEarlier);
        }

        Assert.True(rig.Bay.OplJobRuns);
        rig.Clear();
        rig.Bay.OplStepsPerStatus = 1;
    }

    // ---- The turn, and closing Loadout ----

    [Fact]
    public async Task TheTurnIsHeldFromTheLookToTheLastMenuAndOthersHearForWhat()
    {
        var plan = await _rig.PlanMoveAsync();
        var turn = _rig.Rig.Turn;
        var holders = new List<BayUse?>();
        turn.Changed += (_, _) => holders.Add(turn.Holder);
        var heard = new List<BayUse?>();
        Task<IDisposable>? install = null;
        var early = false;
        Bay.BeforeCommand = command =>
        {
            install ??= command == BayWire.CommandOplMove ? turn.TakeAsync(BayUse.Install, new InlineProgress<BayUse?>(heard.Add), CancellationToken.None) : null;
            early |= install?.IsCompleted == true;
        };
        var result = await _rig.MoveAsync(plan, turnIsFree: false);

        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        Assert.False(early);
        (await install!).Dispose();
        Assert.Equal([BayUse.OplMove, BayUse.Install, null], holders);
        Assert.Equal([BayUse.OplMove, null], heard);
        Assert.Equal("Loadout is changing OPL's partition.", BayTurn.UsingIt(BayUse.OplMove));
        Assert.Equal("Loadout is changing OPL's partition.", BayTurn.UsingIt(BayUse.OplMove, BayUse.FilesJob));
        Assert.Equal("Loadout is changing OPL's partition; the saves are backed up when it's done.", CardTexts.AutoBackupGaveWay(BayUse.OplMove).Detail);
    }

    [Fact]
    public async Task WhileClosingAsksNothingIsSentAndNoMenuIsBegun()
    {
        var plan = await _rig.PlanMoveAsync();
        var asks = new TaskCompletionSource();
        _rig.Held = () => asks.Task;
        var run = _rig.MoveAsync(plan);
        await Task.Delay(100);
        AssertNothingSent();
        asks.SetResult();

        // It asks again as the first menu would be next.
        var menus = new TaskCompletionSource();
        var reached = new TaskCompletionSource();
        _rig.Held = () =>
        {
            if (Bay.OplRequests.Count > 0)
            {
                reached.TrySetResult();
                return menus.Task;
            }

            return Task.CompletedTask;
        };
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await Task.Delay(100);
        Assert.Empty(_rig.Events);
        menus.SetResult();
        Assert.Equal(CardNewsKind.Ok, (await run).News.Kind);
        Assert.Single(_rig.Events);
    }

    [Theory]
    [InlineData("Copying")]
    [InlineData("Loadout Bay starts again")]
    [InlineData("Changing Free HDBoot")]
    public async Task ClosingLoadoutLeavesTheJobToThePs2AndStopsNothing(string at)
    {
        var plan = await _rig.PlanMoveAsync();
        var menu = _rig.Menu;
        using var leaves = new CancellationTokenSource();
        _rig.Leaves = leaves.Token;
        Bay.OplStepsPerStatus = 1;
        Bay.RestartsAfter(TimeSpan.FromMilliseconds(300));
        var closes = false;
        _rig.Begins = line =>
        {
            // In the question, as a menu is next: closed then, none is begun.
            if (line.Detail.StartsWith(at, StringComparison.Ordinal))
            {
                leaves.Cancel();
                return false;
            }

            return true;
        };
        _rig.Hears = line =>
        {
            if (!closes && line.Detail.StartsWith(at, StringComparison.Ordinal))
            {
                closes = true;
                leaves.Cancel();
            }
        };
        var result = await _rig.MoveAsync(plan);

        Assert.Equal((CardNewsKind.Info, "The PS2 goes on by itself"), (result.News.Kind, result.News.Headline));
        Assert.True(result.OplMoved);
        Assert.DoesNotContain(BayWire.CommandOplCancel, Bay.Commands);
        Assert.Equal(menu, _rig.Menu);
        Assert.Empty(_rig.Events);
        if (at == "Copying")
        {
            while (Bay.StepOplJob())
            {
            }
        }

        Assert.Contains("hdd_partition=+OPL2", _rig.Setting, StringComparison.Ordinal);
    }

    // ---- What goes by OPL's partition ----

    [Fact]
    public async Task TheAutomaticBackupTakesTheCardsInTheNewPartitionForTheSameOnes()
    {
        const string Card = "SLUS_210.05_0";
        Bay.PathFiles["hdd0:+OPL/VMC/" + Card + ".bin"] = CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves);
        var folder = _rig.Rig.Beside("saves");
        var store = new SaveBackupStore(TestDatabase.At(Path.Combine(folder, "loadout.sqlite")));
        var jobs = new CardJobs(store, folder);
        var backups = new SaveBackups(store, jobs, () => Path.Combine(folder, "PS2 Saves"), _ => null, _rig.Rig.Clock);
        const string Key = "c0ffee5eedc0ffee5eedc0ffee5eedc0ffee5eedc0ffee5eedc0ffee5eedc0ff";
        store.Seen(Key, Host, _rig.Rig.Clock.GetUtcNow());
        store.SetAnswer(Key, true);
        async Task<CardNews> BackUpAsync(string started)
        {
            var info = (await _rig.ReadAsync()).Info;
            var card = new OplHddCard(_rig.Rig.ConnectAsync, Ps2CardReader.VmcFolderOf(info)!, Card, BayMemoryCards.SourceOf(Key, Card, "Kingdom Hearts II"), jobs, backups);
            return (await AutoBackup.RunAsync(
                new AutoBackupRun(Key, started, string.Empty, string.Empty), [(card, null)], backups, store, _ => null, _rig.Rig.Clock, new InlineProgress<CardNews>(_ => { }),
                CancellationToken.None, CancellationToken.None)).News!;
        }

        Assert.StartsWith("3 new or changed", (await BackUpAsync("1")).Detail, StringComparison.Ordinal);
        await _rig.MovedAsync();
        Assert.Equal("+OPL2", (await _rig.ReadAsync()).Info.OplPartition);

        Assert.StartsWith("Nothing new or changed", (await BackUpAsync("2")).Detail, StringComparison.Ordinal);
        Assert.Equal(3, backups.AllSaves().Count);
    }
}
