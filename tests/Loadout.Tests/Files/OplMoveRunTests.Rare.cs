using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Setup;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

// A memory card taken out while its menu is saved, a Cancel once the PS2 is done, and the words of both.
public sealed partial class OplMoveRunTests
{
    private const string OtherCardMenu = "mc1:/SYS-CONF/FREEMCB.CNF";
    private const string NeedsALook = "OPL's partition is 1 GB now, but the start-up menu needs a look";

    // A card is out: nothing of it answers any more.
    private void PullCard(string root, string menu)
    {
        Bay.PathFiles.Remove(menu);
        Bay.PathFolders.RemoveWhere(folder => folder.StartsWith(root, StringComparison.Ordinal));
        Bay.PathReadStatus = file => file.StartsWith(root, StringComparison.Ordinal) ? BayWire.StatusNoDevice : 0;
    }

    private void PutMenuOnBothCards()
    {
        Bay.WithCard(1).WithLauncher("fmcb", OplRunRig.CardMenu, Latin1(MenuText(OplRunRig.OplItem)));
        Bay.WithCard(2).WithLauncher("fmcb", OtherCardMenu, Latin1(MenuText(OplRunRig.OplItem)));
    }

    // ---- A card taken out while its menu is saved ----

    [Theory]
    [InlineData(OplRunRig.CardMenu, "mc0:", "Memory card 1")]
    [InlineData(OtherCardMenu, "mc1:", "Memory card 2")]
    public async Task ACardTakenOutInTheCommitIsAskedFor(string menu, string root, string card)
    {
        PutMenuOnBothCards();
        var plan = await _rig.PlanMoveAsync();
        _rig.BeforePath = (command, path) =>
        {
            Bay.Guard = (_, _) => (0, string.Empty);
            if (command == BayWire.CommandPathCommit && path == menu)
            {
                PullCard(root, menu);
                Bay.Guard = (_, _) => (BayWire.StatusNoDevice, string.Empty);
            }
        };
        var result = await _rig.MoveAsync(plan);

        Assert.Equal(
            (CardNewsKind.Warn, NeedsALook, card + " was taken out while Loadout changed FreeMcBoot's menu on it. Put it back in, and connect again before you switch the PS2 off."),
            Of(result.News));
        Assert.Equal((true, OplNext.None), (result.OplMoved, result.Next));

        // Its note is there for the Connect with the card.
        Assert.NotNull(_rig.Store.NoteOf(Host, menu, _rig.Setup!.Info.ConsoleKey));
    }

    [Fact]
    public async Task TheCardAskedForIsTheOneWhoseFileIsInDoubt()
    {
        PutMenuOnBothCards();
        var plan = await _rig.PlanMoveAsync();
        var written = false;
        _rig.BeforePath = (command, path) =>
        {
            written |= command == BayWire.CommandPathCommit && path == OtherCardMenu;
            if (written && command == BayWire.CommandPathRead)
            {
                PullCard("mc1:", OtherCardMenu);
            }
        };
        var result = await _rig.MoveAsync(plan);

        Assert.Equal(
            (CardNewsKind.Warn, NeedsALook,
                "Loadout Bay found no formatted PS2 memory card in slot 2. Loadout can't tell whether FreeMcBoot's menu on memory card 2 is whole. Connect again, with memory card 2 in the PS2, before you switch the PS2 off."),
            Of(result.News));
    }

    [Theory]
    [InlineData(FreeHdBootCnf, "The connection was lost while Loadout changed Free HDBoot's menu. Connect again before you switch the PS2 off.")]
    [InlineData(OtherCardMenu, "The connection was lost while Loadout changed FreeMcBoot's menu on memory card 2. Connect again, with memory card 2 in the PS2, before you switch the PS2 off.")]
    public async Task ALostConnectionInAMenusSaveNamesTheFilesPlace(string menu, string detail)
    {
        PutMenuOnBothCards();
        var plan = await _rig.PlanMoveAsync();
        _rig.BeforePath = (command, path) =>
        {
            if (command == BayWire.CommandPathCommit && path == menu)
            {
                Bay.DropConnection();
            }
        };

        Assert.Equal((CardNewsKind.Warn, NeedsALook, detail), Of((await _rig.MoveAsync(plan)).News));
    }

    // ---- A menu's words ----

    [Fact]
    public async Task ButtonsInDoubtAreToldAsMoreThanOne()
    {
        const string Ini = "hdd0:__sysconf/PS2BBL/CONFIG.INI";
        Bay.WithLauncher("ps2bbl", Ini, Latin1("LK_TRIANGLE_E1 = hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF\r\n"));
        var plan = await _rig.PlanMoveAsync();
        var written = false;
        _rig.BeforePath = (command, path) =>
        {
            written |= command == BayWire.CommandPathCommit && path == Ini;
            if (written && command == BayWire.CommandPathRead && path == Ini)
            {
                Bay.PathFiles[Ini] = [0x20];
            }
        };

        Assert.EndsWith(
            "Loadout can't tell whether PS2BBL's buttons are whole. Connect again before you switch the PS2 off.", (await _rig.MoveAsync(plan)).News.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMenuThatIsThereWholeAfterAnErrorIsChanged()
    {
        var plan = await _rig.PlanMoveAsync();
        _rig.BeforePath = (command, path) =>
        {
            Bay.Guard = (_, _) => (0, string.Empty);
            if (command == BayWire.CommandPathCommit)
            {
                Bay.PathFiles[FreeHdBootCnf] = Bay.PathFiles[FreeHdBootCnf + ".part"];
                Bay.Guard = (_, _) => (BayWire.StatusIo, string.Empty);
            }
        };
        var result = await _rig.MoveAsync(plan);

        Assert.Equal((CardNewsKind.Ok, "OPL's partition is 1 GB now", OplNext.None), (result.News.Kind, result.News.Headline, result.Next));
        Assert.Equal(OplRunRig.New + OplRunRig.BayPath, _rig.Paths("Loadout Bay")[0]);
    }

    // ---- A Cancel ----

    [Fact]
    public async Task ACancelOnceAWatchedJobIsOverSaysNothing()
    {
        // From the stick, so that no restart comes after the end.
        using var rig = new OplRunRig(fromStick: true);
        await BeginsAloneAsync(rig);
        while (rig.Bay.StepOplJob())
        {
        }

        using var cancel = new CancellationTokenSource();
        var asked = false;
        rig.Bay.BeforeCommand = command =>
        {
            asked |= command == BayWire.CommandOplStatus;
            if (asked && command == BayWire.CommandConsoleInfo)
            {
                cancel.Cancel();
            }
        };
        var result = await rig.WatchAsync(cancel.Token);

        Assert.True(cancel.IsCancellationRequested);
        Assert.DoesNotContain(rig.Told, line => line.Headline == "Stopping");
        Assert.DoesNotContain(BayWire.CommandOplCancel, rig.Bay.Commands);
        Assert.Equal((CardNewsKind.Info, "OPL uses its new partition; one step is left"), (result.News.Kind, result.News.Headline));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStopNamesItsJob(bool foundRunning)
    {
        using var cancel = CancelIn(Bay, OplMoveStep.Copy);
        string id;
        if (foundRunning)
        {
            await BeginsAloneAsync();
            id = "0123456789abcdef";
            await _rig.WatchAsync(cancel.Token);
        }
        else
        {
            var plan = await _rig.PlanMoveAsync();
            await _rig.MoveAsync(plan, ct: cancel.Token);
            id = _rig.Tag;
        }

        Assert.NotEmpty(id);
        Assert.Equal([(false, id)], Bay.OplCancels);
    }

    [Theory]
    [InlineData("as the request goes out", true)]
    [InlineData("as the stop goes out", true)]
    [InlineData("past the switch", false)]
    [InlineData("no Cancel", false)]
    public async Task ALostConnectionAfterACancelSaysThatThePs2MayNotHaveHeardIt(string when, bool mayGoOn)
    {
        var plan = await _rig.PlanMoveAsync();
        Bay.OplStepsPerStatus = 1;
        using var cancel = new CancellationTokenSource();
        if (when == "as the request goes out")
        {
            Bay.BeforeCommand = command =>
            {
                if (command == BayWire.CommandOplMove)
                {
                    cancel.Cancel();
                }
            };
            (Bay.HangUpOn, Bay.HangUpAfterDoing) = ((BayWire.CommandOplMove, 1), true);
        }
        else
        {
            var past = 0;
            Bay.AfterOplStep = step =>
            {
                // Its first status in the switch has told Loadout that nothing stops it now.
                past += step == OplMoveStep.Switch ? 1 : 0;
                if ((when == "past the switch" ? past == 2 : step == OplMoveStep.Copy) && !cancel.IsCancellationRequested)
                {
                    if (when != "no Cancel")
                    {
                        cancel.Cancel();
                    }

                    if (when != "as the stop goes out")
                    {
                        Bay.AfterOplStep = null;
                        Bay.DropConnection();
                    }
                }
            };
            if (when == "as the stop goes out")
            {
                Bay.HangUpOn = (BayWire.CommandOplCancel, 1);
            }
        }

        var result = await _rig.MoveAsync(plan, ct: cancel.Token);

        Assert.Equal(
            (CardNewsKind.Warn, Lost,
                mayGoOn ? "The PS2 may not have heard that you stopped it, so it may go on by itself: leave it on, and connect again in about a minute. Loadout then says how it ended."
                    : LostGoesOn),
            Of(result.News));
    }
}
