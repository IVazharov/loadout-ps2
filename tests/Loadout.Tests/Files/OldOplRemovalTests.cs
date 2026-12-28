using System.Text;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Setup;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>
/// The removal of the partition OPL left (<see cref="OldOplRemoval"/>): when it is offered, when it may go, what its question says, and the order in
/// which it goes: a copy on this PC, out of the menus, a look whether the PS2 starts without it, and only then the partition.
/// </summary>
public sealed class OldOplRemovalTests : IDisposable
{
    private const string Card = "VMC/SLUS_200.62_0.bin";
    private const string NothingDeleted = " Nothing in it was deleted. You can try again on this tab.";

    private readonly OplLookRig _rig = new();

    public OldOplRemovalTests() =>
        Bay.WithFile("hdd0:+OPL/APPS/Loadout-Bay/title.cfg", Latin1("title=Loadout Bay for PS2\nboot=loadout-bay.elf\n"));

    public void Dispose() => _rig.Dispose();

    private OplRunRig Opl => _rig.Opl;

    private FakeLoadoutBay Bay => _rig.Bay;

    private static bool Has(FakeLoadoutBay bay, string partition) => bay.Partitions!.Exists(each => each.Name == partition);

    private bool IsThere => Has(Bay, "+OPL");

    // OPL moved from here, and since then the PS2 started Loadout Bay from the new partition, as its menu does.
    private async Task MovedAsync(int days = 7, BayStart? started = BayStart.Launcher, string from = "+OPL2", bool past = false)
    {
        if (past)
        {
            Bay.Disk = new BayFreeSpace(300UL << 21, 0);
            Bay.Partitions!.Add(new("PP.SLUS-20312..GAME", 140 * 1024, FakePartitionKind.Game));
        }

        var result = await Opl.MoveAsync();
        Assert.True(result.News.Kind == CardNewsKind.Ok, result.News.ToString());
        _rig.Look.Ran(_rig.Key, result);
        if (started is { } how)
        {
            Bay.StartedBy(how, from);
        }

        Opl.Rig.Clock.Advance(TimeSpan.FromDays(days));
        _rig.Clear();
    }

    private async Task<OldOplPlan> AskedAsync()
    {
        var plan = await Opl.PlanRemoveOldAsync();
        Assert.True(plan.Removal is { Off: null, Refusal: null }, plan.Removal.Off ?? plan.Removal.Refusal?.News.ToString());
        Assert.NotNull(plan.Removal.Question);
        Assert.Empty(_rig.Changes());
        _rig.Clear();
        return plan;
    }

    private static (CardNewsKind Kind, string Headline, string Detail) Said(CardNews news) => (news.Kind, news.Headline, news.Detail);

    // ---- The way it goes ----

    // First everything is on this PC, then the menu is changed, and only once the PS2 reads back without it the partition goes.
    [Fact]
    public async Task ItIsCopiedThenGoesOutOfTheMenusAndThenGoes()
    {
        Opl.Rig.Put("hdd0:+OPL/" + Card, 9_000);
        await MovedAsync();
        var had = OplDisk.Of(Bay, "+OPL2");
        var plan = await AskedAsync();
        var (files, order) = (Bay.PathFiles.Where(file => file.Key.StartsWith("hdd0:+OPL/", StringComparison.Ordinal)).ToList(), new List<string>());
        Opl.BeforePath = (command, path) =>
        {
            if (command == BayWire.CommandPathWrite)
            {
                order.Add("write " + path + ", copied " + Directory.EnumerateFiles(Opl.Rig.Kept, "*", SearchOption.AllDirectories).Count());
            }
        };

        var result = await Opl.RemoveOldAsync(plan);

        Assert.Equal((CardNewsKind.Ok, "OPL's old partition is removed"), (result.News.Kind, result.News.Headline));
        Assert.Matches(@"^Its files are on this PC, in .+\\\+OPL\.$", result.News.Detail);
        Assert.Equal(("+OPL", true, true, true, false), (result.Removed, result.ReadAgain, result.DiskChanged, result.SetupOld, result.OplMoved));
        Assert.False(IsThere);
        Assert.Equal(had, OplDisk.Of(Bay, "+OPL2"));
        Assert.All(files, file => Assert.Equal(file.Value, File.ReadAllBytes(Path.Combine(result.ShowOnPc!, file.Key["hdd0:+OPL/".Length..].Replace("%7E", "~").Replace('/', '\\')))));
        Assert.Equal(["write " + FreeHdBootCnf + ", copied " + files.Count], order);
        Assert.Equal([OplRunRig.New + OplRunRig.BayPath], Opl.Paths("Loadout Bay"));
        Assert.Equal([OplRunRig.New + "/APPS/OPL/OPNPS2LD.ELF"], Opl.Paths("Open PS2 Loader"));
        var asked = Bay.Commands.ToList();
        Assert.True(asked.LastIndexOf(BayWire.CommandPathCommit) < asked.LastIndexOf(BayWire.CommandConsoleInfo) && asked.LastIndexOf(BayWire.CommandConsoleInfo) < asked.IndexOf(BayWire.CommandPartRemove));
        Assert.Equal(
            ["OPL's old partition · 1 of 3", "OPL's old partition · 2 of 3", "OPL's old partition · 3 of 3"], Opl.Told.Select(line => line.RailLine).Distinct());

        // Nothing is left to do or to say, and nothing on the PS2 names it.
        _rig.Look.Ran(_rig.Key, result);
        Assert.Null(await _rig.ConnectAsync());
        Assert.Empty((await _rig.InfoAsync()).OplLeft);
    }

    // ---- The offer ----

    [Theory]
    [InlineData(6, false)]
    [InlineData(7, true)]
    [InlineData(400, true)]
    public async Task ItIsOfferedAWeekAfterTheMoveAtTheEarliest(int days, bool offered)
    {
        await MovedAsync(days);

        var found = await _rig.ConnectAsync();

        Assert.Equal(offered, found is not null);
        if (found is not null)
        {
            Assert.Equal(
                (CardNewsKind.Info, "OPL's old partition can go, if you like",
                    "First check on the PS2 that your games find their saves. The old partition, +OPL, takes 128 MB, and without it OPL can't be switched back."), Said(found.News));
            Assert.Equal((OplFindingAct.RemoveOld, "+OPL", "Keep it", "Remove the old partition…"), (found.Act, found.To, found.LeaveLabel, found.Label));
        }

        // The Files tab's own Remove partition… isn't held back by the week, and nothing was changed.
        Assert.Empty(_rig.Changes());
        Assert.NotNull((await AskedAsync()).Removal.Question);
    }

    // The days alone bring it, with Loadout Bay still running since the last Connect and nothing else new: each day is looked at once.
    [Fact]
    public async Task ItComesByTheDaysAlone()
    {
        await MovedAsync(days: 5);
        foreach (var _ in new[] { 5, 6 })
        {
            Assert.Null(await _rig.ConnectAsync());
            Assert.Equal(1, _rig.Connections);
            _rig.Clear();
            Assert.Null(await _rig.ConnectAsync());
            Assert.Equal(0, _rig.Connections);
            Opl.Rig.Clock.Advance(TimeSpan.FromDays(1));
        }

        Assert.Equal(OplFindingAct.RemoveOld, (await _rig.ConnectAsync())?.Act);

        // Kept, it costs nothing more that day.
        Assert.Equal("The old partition stays", _rig.Look.Leave(_rig.Key)?.Headline);
        _rig.Clear();
        Assert.Null(await _rig.ConnectAsync());
        Assert.Equal(0, _rig.Connections);
    }

    // The day is this PC's: one that lies before the move tells nothing, and the PS2's own clock isn't asked.
    [Fact]
    public async Task ADateThatWasChangedOrIsntKnownBringsNoOffer()
    {
        Assert.False(OldOplRemoval.WeekPassed(null, new DateOnly(2030, 1, 1)));
        Assert.False(OldOplRemoval.WeekPassed(new DateOnly(2026, 12, 25), new DateOnly(2026, 12, 24)));
        Assert.False(OldOplRemoval.WeekPassed(new DateOnly(2026, 12, 25), new DateOnly(2025, 12, 25)));
        Assert.False(OldOplRemoval.WeekPassed(new DateOnly(2026, 12, 25), new DateOnly(2026, 12, 31)));
        Assert.True(OldOplRemoval.WeekPassed(new DateOnly(2026, 12, 25), new DateOnly(2027, 1, 1)));

        await MovedAsync(6);
        Bay.ConsoleInfo += "clock=2028-01-01\n";
        Assert.Null(await _rig.ConnectAsync());
    }

    // A move without a date counts from the first Connect that saw the PS2 start without the old one.
    [Fact]
    public async Task AMoveWithoutADateCountsFromTheConnectThatSawTheProof()
    {
        await _rig.MoveAloneAsync(dated: false);
        await FinishedAsync();
        Opl.Rig.Clock.Advance(TimeSpan.FromDays(30));
        Assert.Null(await _rig.ConnectAsync());

        Bay.StartedBy(BayStart.Launcher, "+OPL2");
        Assert.Null(await _rig.ConnectAsync());
        Opl.Rig.Clock.Advance(TimeSpan.FromDays(6));
        Assert.Null(await _rig.ConnectAsync());
        Opl.Rig.Clock.Advance(TimeSpan.FromDays(1));
        _rig.Restart();
        Assert.Equal(OplFindingAct.RemoveOld, (await _rig.ConnectAsync())?.Act);
    }

    // Finish, once a move that nobody watched ended, with its news answered.
    private async Task FinishedAsync()
    {
        var found = await _rig.ConnectAsync();
        Assert.Equal(OplFindingAct.Finish, found?.Act);
        var result = await Opl.FinishAsync(await Opl.PlanFinishAsync());
        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        _rig.Look.Ran(_rig.Key, result);
        _rig.Clear();
    }

    // Without a start that shows that the PS2 does without it there is no offer, and the Files tab says what to do.
    [Fact]
    public async Task WithoutAStartFromTheNewOneThereIsNoOffer()
    {
        await MovedAsync(started: null);
        Assert.Null(await _rig.ConnectAsync());
        await StaysAsync("Switch the PS2 off and on. In the first menu that comes up, before OPL, choose Loadout Bay. Then connect. Loadout has to see that the PS2 starts without this partition.");

        // Nor is one that isn't the menu's: Loadout's own, OPL's, or the PS2 started from the stick.
        foreach (var how in new[] { BayStart.Tag, BayStart.Restarted, BayStart.Opl, BayStart.Unknown })
        {
            Bay.StartedBy(how, "+OPL2");
            Assert.Null(await _rig.ConnectAsync());
            await StaysAsync("Switch the PS2 off and on. In the first menu that comes up");
        }

        // The menu passes the new one by: also after Loadout is started again.
        Bay.StartedBy(BayStart.Launcher, "+OPL");
        await _rig.ConnectAsync();
        _rig.Restart();
        Assert.NotEqual(OplFindingAct.RemoveOld, (await _rig.ConnectAsync())?.Act);
        await StaysAsync("Keep this one: with the start-up menu as it is, Loadout Bay was started from it, not from +OPL2.");
    }

    // By the page's read, and by a look at the PS2: it is off with this line, and nothing changes.
    private async Task StaysAsync(string line, string name = "+OPL")
    {
        _rig.Clear();
        var plan = await Opl.PlanRemoveOldAsync(name);
        Assert.NotNull(plan.Removal.Off);
        Assert.StartsWith(line, plan.Removal.Off, StringComparison.Ordinal);
        Assert.Equal((null, null), (plan.Removal.Question, plan.StartQuestion));
        Assert.Empty(_rig.Changes());
        using var bay = await Opl.Rig.ConnectAsync();
        Assert.Equal(plan.Removal.Off, OldOplRemoval.Off((await bay.ListPartitionsAsync()).Partitions.Single(each => each.Name == name), Opl.Context, Opl.Context.Start));
    }

    // Nor while the hard disk waits with a change of its partitions, or where OPL's new setting may not last.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhileTheDiskMayTakeTheSwitchBackThereIsNoOffer(bool held)
    {
        await MovedAsync();
        if (held)
        {
            Bay.DiskChangeWaits = true;
        }
        else
        {
            var record = Encoding.ASCII.GetString(Bay.PathFiles[FakeLoadoutBay.OplRecordPath]);
            Assert.Contains("\nwhy=0\nstatus=0\n", record, StringComparison.Ordinal);
            Bay.PathFiles[FakeLoadoutBay.OplRecordPath] = Encoding.ASCII.GetBytes(record.Replace("\nwhy=0\nstatus=0\n", "\nwhy=10\nstatus=-5\n", StringComparison.Ordinal));
        }

        // Nor behind the news that comes first.
        for (var found = await _rig.ConnectAsync(); found is not null; found = _rig.Look.FindingOf(_rig.Key))
        {
            Assert.NotEqual(OplFindingAct.RemoveOld, found.Act);
            _rig.Look.Leave(_rig.Key);
        }
    }

    // What the hard disk can't read for the offer takes no other news along: the end nobody saw is told, and the offer comes another time.
    [Fact]
    public async Task ADiskErrorAtTheOffersLookLeavesTheOtherNews()
    {
        await _rig.MoveAloneAsync(date: new DateOnly(2026, 1, 5));
        Bay.PathFiles[FreeHdBootCnf] = Latin1(MenuText("Loadout Bay|" + OplRunRig.New + OplRunRig.BayPath, "Open PS2 Loader|" + OplRunRig.New + "/APPS/OPL/OPNPS2LD.ELF"));
        PowerOn();
        Bay.PathTreeStatus = path => path.EndsWith("OPNPS2LD.ELF", StringComparison.OrdinalIgnoreCase) ? BayWire.StatusIo : 0;

        var found = await _rig.ConnectAsync();

        Assert.Equal(("OPL's partition is 1 GB now", OplFindingAct.None), (found?.News.Headline, found?.Act));
        Bay.PathTreeStatus = null;
        await Opl.ReadAsync();
        _rig.Look.Leave(_rig.Key);
        Assert.Equal(OplFindingAct.RemoveOld, (await _rig.ConnectAsync())?.Act);
    }

    [Fact]
    public async Task KeepItIsAskedOnceAndTheFilesTabStillRemovesIt()
    {
        await MovedAsync();
        Assert.Equal(OplFindingAct.RemoveOld, (await _rig.ConnectAsync())?.Act);

        // It stands until it is answered, whichever page connects.
        Assert.Equal(OplFindingAct.RemoveOld, (await _rig.ConnectAsync())?.Act);
        var left = _rig.Look.Leave(_rig.Key);

        Assert.Equal((CardNewsKind.Info, "The old partition stays", "You can remove it on this tab at any time: right-click +OPL."), Said(left!));
        Assert.Null(await _rig.ConnectAsync());
        _rig.Restart();
        Assert.Null(await _rig.ConnectAsync());
        Assert.Equal(CardNewsKind.Ok, (await Opl.RemoveOldAsync(await AskedAsync())).News.Kind);
        Assert.False(IsThere);
    }

    // A removal that stopped answers nothing: it is offered again.
    [Fact]
    public async Task AfterARemovalThatStoppedItIsOfferedAgain()
    {
        await MovedAsync();
        await _rig.ConnectAsync();
        using var stop = new CancellationTokenSource();
        var plan = await AskedAsync();
        Opl.Hears = _ => stop.Cancel();

        var result = await Opl.RemoveOldAsync(plan, stop.Token);

        Assert.Equal((CardNewsKind.Warn, "The old partition wasn't removed", "You stopped it." + NothingDeleted), Said(result.News));
        _rig.Look.Ran(_rig.Key, result);
        Assert.Equal(OplFindingAct.RemoveOld, (await _rig.ConnectAsync())?.Act);
        _rig.Restart();
        Assert.Equal(OplFindingAct.RemoveOld, (await _rig.ConnectAsync())?.Act);
    }

    // ---- The question ----

    [Fact]
    public async Task TheQuestionSaysWhatGoes()
    {
        Opl.Rig.Put("hdd0:+OPL/" + Card, 9_000);
        await MovedAsync();
        Opl.Rig.Put("hdd0:+OPL/APPS/NHDDL/nhddl.elf", 100);
        Opl.Rig.Put("hdd0:+OPL/APPS/NHDDL/title.cfg", 40);
        Opl.Rig.Put("hdd0:+OPL/ART/SLUS_200.62_COV.png", 100);
        Opl.Rig.Put("hdd0:+OPL2/CFG/SLUS_200.01.cfg.part", 21);

        var question = (await AskedAsync()).Removal.Question!;

        Assert.Equal("Remove OPL's old partition, +OPL?", question.Title);
        Assert.Equal(
            "Your games stay, and so do the saves OPL uses now, in +OPL2. This deletes the old partition, +OPL. Loadout copies everything in it to this PC first. Leave the PS2 on until it's done.",
            question.Body);
        Assert.Equal(
            [
                "OPL can't be switched back to +OPL any more.",
                "Only in +OPL: 3 files, such as APPS/NHDDL/nhddl.elf", "Different in +OPL2: 1 file, CFG/SLUS_200.01.cfg.part", "Free HDBoot's menu no longer looks in +OPL.",
            ],
            question.Items);
        Assert.Matches(@"^The copies go to .+\\\+OPL\. Loadout looked only at the memory cards that are in the PS2 now\. If you also start the PS2 with another card, keep \+OPL\.$", question.Note);
        Assert.Equal((CardQuestionKind.Warn, true, "_Remove old partition", "Cancel"), (question.Kind, question.CancelIsDefault, question.Confirm, question.Cancel));
        Assert.Empty(question.Choices);
    }

    // A card's date doesn't change when a game saves, so a partition OPL used since the move is never said to have only old ones.
    [Fact]
    public async Task AfterOplWasBackThereItsSavesMayBeOnlyThere()
    {
        Opl.Rig.Put("hdd0:+OPL/" + Card, 9_000);
        await MovedAsync();
        var back = await Opl.SwitchAsync(await Opl.PlanSwitchAsync("+OPL"));
        _rig.Look.Ran(_rig.Key, back);
        var saved = Opl.Rig.Put("hdd0:+OPL/" + Card, 9_000, 7);
        _rig.Look.Ran(_rig.Key, await Opl.SwitchAsync(await Opl.PlanSwitchAsync("+OPL2")));
        Bay.StartedBy(BayStart.Launcher, "+OPL2");
        _rig.Clear();
        var plan = await AskedAsync();

        Assert.Contains("Saves you made while OPL used +OPL may be only there.", plan.Removal.Question!.Items!);
        Assert.DoesNotContain(plan.Removal.Question.Items!, line => line.Contains("before the move", StringComparison.Ordinal));
        var result = await Opl.RemoveOldAsync(plan);
        Assert.Equal(saved, File.ReadAllBytes(Path.Combine(result.ShowOnPc!, Card.Replace('/', '\\'))));
        Assert.False(IsThere);
    }

    // Where the PS2's record tells of a later change, by what this PC noted of the one that copied it, as long as the day is the one OPL left it.
    [Theory]
    [InlineData(5, false, true)]
    [InlineData(9, false, false)]
    [InlineData(5, true, false)]
    public async Task BeforeTheMoveIsSaidOnlyOfTheCopyOplLeftItWith(int until, bool wasASwitch, bool copied)
    {
        static DateOnly Day(int day) => new(2026, 12, day);
        var info = (await _rig.InfoAsync()) with { OplMove = null, OplPartition = "+OPL3", OplLeft = [new("+OPL2", Day(20)), new("+OPL", Day(until))] };
        var notes = OplNotes.None.With(new OplJobNoted("1", wasASwitch, "+OPL", "+OPL2", Day(5)));

        Assert.Equal(new OldOplRemoval.LeftBy(copied, Day(until)), OldOplRemoval.HowLeft(info, notes, "+OPL"));
    }

    // Nor one OPL went back to by itself.
    [Fact]
    public async Task AfterOplFellBackThereItsSavesMayBeOnlyThere()
    {
        Opl.Rig.Put("hdd0:+OPL/" + Card, 9_000);
        await MovedAsync();
        Bay.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("hdd_partition=+OPL\r\n");
        await _rig.ConnectAsync();
        Bay.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("hdd_partition=+OPL2\r\n");
        Bay.StartedBy(BayStart.Launcher, "+OPL2");
        await _rig.ConnectAsync();

        Assert.Contains("Saves you made while OPL used +OPL may be only there.", (await AskedAsync()).Removal.Question!.Items!);
    }

    // Loadout Bay's own Exit, a line of the settings beside the file it runs from, the last of them.
    [Theory]
    [InlineData("exit=hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF\n", true)]
    [InlineData("# exit=hdd0:+OPL:pfs:/a.elf\nip=1\n", false)]
    [InlineData("EXIT = hdd0:+opl/APPS/OPL/OPNPS2LD.ELF\n", true)]
    [InlineData("exit=hdd0:+OPL:pfs:/a.elf\nexit=hdd0:+OPL2:pfs:/a.elf\n", false)]
    [InlineData(null, false)]
    public async Task TheQuestionNamesLoadoutBaysExit(string? settings, bool named)
    {
        await MovedAsync();
        if (settings is not null)
        {
            Bay.PathFiles["hdd0:+OPL2/APPS/Loadout-Bay/loadout-bay.cfg"] = Encoding.ASCII.GetBytes(settings);
        }

        Assert.Equal(named, (await AskedAsync()).Removal.Question!.Items!.Contains("Loadout Bay's Exit starts a program in +OPL. Without it, Exit opens the PS2's menu."));
    }

    // An app nobody copied, whose item has no other path: it stops working, and is named.
    [Fact]
    public async Task AnAppOnlyInTheOldPartitionIsNamedAndItsItemStays()
    {
        await MovedAsync();
        Bay.WithFile("hdd0:+OPL/APPS/TOOL/tool.elf", [1]);
        Bay.PathFiles[FreeHdBootCnf] = [.. Bay.PathFiles[FreeHdBootCnf], .. Latin1("name_OSDSYS_ITEM_3 = Tool\r\npath1_OSDSYS_ITEM_3 = " + OplRunRig.Old + "/APPS/TOOL/tool.elf\r\n")];
        Bay.StartedBy(BayStart.Launcher, "+OPL2");
        var plan = await AskedAsync();

        Assert.Contains("Only in +OPL: 1 file, APPS/TOOL/tool.elf", plan.Removal.Question!.Items!);
        Assert.Contains("Free HDBoot's menu item Tool starts its program from +OPL, so it stops working.", plan.Removal.Question.Items!);
        var result = await Opl.RemoveOldAsync(plan);
        Assert.Equal(("OPL's old partition is removed", false), (result.News.Headline, IsThere));
        Assert.Equal([OplRunRig.Old + "/APPS/TOOL/tool.elf"], Opl.Paths("Tool"));
        Assert.Equal([OplRunRig.New + OplRunRig.BayPath], Opl.Paths("Loadout Bay"));
    }

    // OSDMenu's MBR starts programs by a file Loadout never changes: also where a menu starts the same one, which is moved, it stops working there.
    [Fact]
    public async Task WhatOsdMenusMbrStartsFromItIsNamed()
    {
        Bay.WithLauncher("osdmbr", "hdd0:__sysconf/osdmenu/OSDMBR.CNF", Latin1("boot_auto = hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF\n"));
        Bay.ConsoleInfo += "launch=hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF\n";
        await MovedAsync();

        var question = (await AskedAsync()).Removal.Question!;

        Assert.Contains("OSDMBR.CNF on the hard disk still starts programs from +OPL, so those stop working.", question.Items!);
        Assert.Contains("Free HDBoot's menu no longer looks in +OPL.", question.Items!);

        // One that names it no more isn't mentioned.
        Bay.PathFiles["hdd0:__sysconf/osdmenu/OSDMBR.CNF"] = Latin1("boot_auto = hdd0:+OPL2:pfs:/APPS/OPL/OPNPS2LD.ELF\n");
        Assert.DoesNotContain((await AskedAsync()).Removal.Question!.Items!, line => line.Contains("OSDMBR", StringComparison.Ordinal));
    }

    // Without a memory card or a save the copy is a choice.
    [Fact]
    public async Task WithoutMemoryCardsTheCopyIsAChoice()
    {
        foreach (var file in Bay.PathFiles.Keys.Where(path => path.StartsWith("hdd0:+OPL/VMC/", StringComparison.Ordinal)).ToList())
        {
            Bay.PathFiles.Remove(file);
        }

        await MovedAsync();
        var plan = await AskedAsync();

        Assert.Equal([DeleteWay.CopyFirst, DeleteWay.WithoutCopy], plan.Removal.Answers);
        var result = await Opl.Runner.RemoveOldOplAsync(plan, new FileAnswer(0, 1, string.Empty), new InlineProgress<CardNews>(_ => { }), CancellationToken.None);
        Assert.Equal((CardNewsKind.Ok, "OPL's old partition is removed", null), (result.News.Kind, result.News.Headline, result.ShowOnPc));
        Assert.False(IsThere);
        Assert.Equal([OplRunRig.New + OplRunRig.BayPath], Opl.Paths("Loadout Bay"));
    }

    // Then too all is looked at before a menu changes.
    [Fact]
    public async Task WithoutACopyAMenuIsLeftAsItIsWhereSomethingChanged()
    {
        foreach (var file in Bay.PathFiles.Keys.Where(path => path.StartsWith("hdd0:+OPL/VMC/", StringComparison.Ordinal)).ToList())
        {
            Bay.PathFiles.Remove(file);
        }

        await MovedAsync();
        var plan = await AskedAsync();
        Opl.Rig.Put("hdd0:+OPL/" + Card, 9_000);

        var result = await Opl.Runner.RemoveOldOplAsync(plan, new FileAnswer(0, 1, string.Empty), new InlineProgress<CardNews>(_ => { }), CancellationToken.None);

        Assert.Equal((CardNewsKind.Warn, "The old partition wasn't removed", "+OPL changed since Loadout counted it." + NothingDeleted), Said(result.News));
        Assert.Empty(_rig.Changes());
    }

    // Where the new one can't be listed to its end nobody can tell what only the old one has, and that may be the better copy.
    [Fact]
    public async Task WhileTheNewOneCantBeListedTheOldOneStays()
    {
        Opl.Rig.Put("hdd0:+OPL/CFG/SLUS_200.62.cfg", 90);
        await MovedAsync();
        Bay.PathListStatus = path => path == "hdd0:+OPL2/CFG" ? BayWire.StatusIo : 0;

        var plan = await Opl.PlanRemoveOldAsync();

        Assert.Equal((null, null), (plan.Removal.Off, plan.Removal.Question));
        Assert.Contains("+OPL2", plan.Removal.Refusal!.News.Headline, StringComparison.Ordinal);
        Assert.Empty(_rig.Changes());
    }

    // What may hold saves, outside OPL's own VMC folder too: a card by its length, and an older version, by its own.
    private Dictionary<string, byte[]> Saves() => new[] { ("VMC/SLES_544.39_0.bin", 70_000), ("Cards/Old.bin", 8 << 20), ("Cards/Old2.bin.bak", 8 << 20), ("Cards/ff.psu", 900) }
        .ToDictionary(save => save.Item1, save => Opl.Rig.Put("hdd0:+OPL/" + save.Item1, save.Item2, save.Item1.Length));

    private static byte[] Copied(FilesResult result, string inner) => File.ReadAllBytes(Path.Combine(result.ShowOnPc!, inner.Replace('/', '\\')));

    // Saved there after the move: they go only with a copy.
    [Fact]
    public async Task ItGoesOnlyWithACopyOfItsSaves()
    {
        await MovedAsync();
        var there = OplDisk.Of(Bay, "+OPL2");
        var saves = Saves();
        var plan = await AskedAsync();
        Assert.Equal([DeleteWay.CopyFirst], plan.Removal.Answers);
        Assert.Contains("Only in +OPL: 4 files, such as VMC/SLES_544.39_0.bin", plan.Removal.Question!.Items);

        var result = await Opl.RemoveOldAsync(plan);

        Assert.False(IsThere);
        Assert.All(saves, save => Assert.Equal(save.Value, Copied(result, save.Key)));
        Assert.Equal(there, OplDisk.Of(Bay, "+OPL2"));
    }

    // A card the disk's own error keeps from being read is named, and the others are copied.
    [Fact]
    public async Task ADamagedCardInItIsNamed()
    {
        await MovedAsync();
        var saves = Saves();
        Bay.FailReads("hdd0:+OPL/Cards/Old.bin", 1_000, int.MaxValue);

        var plan = await AskedAsync();

        var question = plan.Removal.Question!;
        Assert.EndsWith(" for good?", question.Title, StringComparison.Ordinal);
        Assert.Contains("Cards/Old.bin", question.Body + string.Join(' ', question.Items), StringComparison.Ordinal);
        Assert.Contains("OPL used +OPL until it moved to +OPL2. Without +OPL, OPL can't be switched back.", question.Items);
        Assert.Contains("Free HDBoot's menu no longer looks in +OPL.", question.Items);
        Assert.Contains("keep +OPL.", question.Note, StringComparison.Ordinal);
        var result = await Opl.RemoveOldAsync(plan);
        Assert.Equal(("OPL's old partition is removed", false), (result.News.Headline, IsThere));
        Assert.All(saves.Where(save => save.Key != "Cards/Old.bin"), save => Assert.Equal(save.Value, Copied(result, save.Key)));
        Assert.NotEmpty(result.News.Detail);
    }

    // ---- Where it stops ----

    private const string CardTool = "Tool|" + OplRunRig.Old + "/APPS/OPL/OPNPS2LD.ELF";

    // A second start-up menu, on memory card 1, changed by the move too.
    private void PutCard() => Bay.WithCard(1).WithLauncher("fmcb", OplRunRig.CardMenu, Latin1(MenuText(CardTool)));

    private static bool NamesOld(byte[] menu) => Encoding.Latin1.GetString(menu).Contains("+OPL:", StringComparison.Ordinal);

    private void PowerOn() => Bay.StartedBy(BayStart.Launcher, "+OPL2");

    // What is so after each cut: all that was in the old partition is there, the menus start what is there, and the next Connect offers it again,
    // after which it goes.
    private async Task GoesOnAfterAsync(FilesResult result, IReadOnlyList<string> had, bool cardChanged, bool diskChanged)
    {
        Assert.Null(result.Removed);
        Assert.Equal(had, OplDisk.Of(Bay, "+OPL"));
        Assert.Equal((!cardChanged, !diskChanged), (NamesOld(Bay.PathFiles[OplRunRig.CardMenu]), NamesOld(Bay.PathFiles[FreeHdBootCnf])));
        Assert.Equal([OplRunRig.New + OplRunRig.BayPath], Opl.Paths("Loadout Bay").Take(1));
        Assert.DoesNotContain(BayWire.CommandPartRemove, Bay.Commands);
        Opl.Hears = null;
        Opl.BeforePath = null;
        PowerOn();
        _rig.Look.Ran(_rig.Key, result);
        Assert.Equal(OplFindingAct.RemoveOld, (await _rig.ConnectAsync())?.Act);
        _rig.Clear();
        var again = await Opl.RemoveOldAsync(await AskedAsync());
        Assert.Equal((CardNewsKind.Ok, false), (again.News.Kind, IsThere));
        Assert.False(NamesOld(Bay.PathFiles[FreeHdBootCnf]) || NamesOld(Bay.PathFiles[OplRunRig.CardMenu]));
    }

    // R1: the PS2 goes off in the copy.
    [Fact]
    public async Task OffInTheCopyNothingIsChanged()
    {
        PutCard();
        await MovedAsync();
        var (had, plan) = (OplDisk.Of(Bay, "+OPL"), await AskedAsync());
        Opl.BeforePath = (command, path) =>
        {
            if (command == BayWire.CommandPathRead && path.EndsWith("VMC/Card%7E1.bin", StringComparison.Ordinal))
            {
                PowerOn();
                Opl.BeforePath = null;
            }
        };

        var result = await Opl.RemoveOldAsync(plan);

        Assert.Equal((CardNewsKind.Warn, "The old partition wasn't removed", "The connection to Loadout Bay was lost while Loadout copied its files." + NothingDeleted), Said(result.News));
        Assert.Empty(_rig.Changes());
        await GoesOnAfterAsync(result, had, cardChanged: false, diskChanged: false);
    }

    // R2 and R3: in the first menu's save, in the second's, or between the two.
    [Theory]
    [InlineData(1, "The old partition wasn't removed, and the start-up menu needs a look")]
    [InlineData(2, "The old partition wasn't removed, and the start-up menu needs a look")]
    [InlineData(3, "The old partition wasn't removed")]
    public async Task OffWhileTheMenusChangeThePartitionStays(int at, string headline)
    {
        PutCard();
        await MovedAsync();
        var (had, plan) = (OplDisk.Of(Bay, "+OPL"), await AskedAsync());
        Assert.Equal(2, plan.Menus.Changes.Count);
        var second = plan.Menus.Changes[1].Files.Keys.Single();
        var saves = 0;
        Opl.BeforePath = (command, _) =>
        {
            if (command == BayWire.CommandPathWrite && ++saves == at)
            {
                PowerOn();
            }
        };
        Opl.Hears = line =>
        {
            if (at == 3 && line.Headline.StartsWith("Taking +OPL out", StringComparison.Ordinal) && NamesOld(Bay.PathFiles[second]) && saves == 1)
            {
                Opl.Hears = null;
                Bay.HangUpOn = (BayWire.CommandPathRead, Bay.Commands.Count(each => each == BayWire.CommandPathRead) + 1);
            }
        };

        var result = await Opl.RemoveOldAsync(plan);
        Bay.HangUpOn = null;

        Assert.Equal((CardNewsKind.Warn, headline), (result.News.Kind, result.News.Headline));
        Assert.True(result is { ReadAgain: true, DiskChanged: true, SetupOld: true });
        var firstIsDisk = second == OplRunRig.CardMenu;
        await GoesOnAfterAsync(result, had, cardChanged: at > 1 && !firstIsDisk, diskChanged: at > 1 && firstIsDisk);
    }

    // R4: the PS2 went off as it removed it. What is there is told, and the menus start from the new one either way.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OffInTheRemoveWhatIsOnTheDiskIsTold(bool gone)
    {
        await MovedAsync();
        var (had, plan) = (OplDisk.Of(Bay, "+OPL"), await AskedAsync());
        Bay.PartRemoveStatus = gone ? 0 : BayWire.StatusIo;
        Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandPartRemove)
            {
                Bay.BeforeCommand = null;
                PowerOn();
            }
        };

        var result = await Opl.RemoveOldAsync(plan);
        Bay.PartRemoveStatus = 0;

        Assert.Equal((CardNewsKind.Warn, "Loadout doesn't know whether +OPL was removed"), (result.News.Kind, result.News.Headline));
        Assert.Equal((null, !gone, true, true), (result.Removed, IsThere, result.DiskChanged, result.SetupOld));
        Assert.False(NamesOld(Bay.PathFiles[FreeHdBootCnf]));
        Assert.DoesNotContain("puts that back", result.News.Detail, StringComparison.Ordinal);
        _rig.Look.Ran(_rig.Key, result);
        var found = (await _rig.ConnectAsync())!;
        Assert.Equal((gone ? OplFindingAct.ShowOnPc : OplFindingAct.RemoveOld, gone ? result.ShowOnPc : null), (found.Act, found.Folder));
        if (!gone)
        {
            Assert.Equal(had, OplDisk.Of(Bay, "+OPL"));
            _rig.Clear();
            Assert.Equal((CardNewsKind.Ok, false), ((await Opl.RemoveOldAsync(await AskedAsync())).News.Kind, IsThere));
        }
    }

    // R4: what was removed is told by the next Connect, on whichever page and in whichever run of Loadout, where the connection went before the end was
    // seen: once, with the way to the copies, until its OK.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ARemovalNobodySawTheEndOfIsToldByTheNextConnect(bool unsure, bool restarts)
    {
        await MovedAsync();
        await _rig.ConnectAsync();
        var plan = await AskedAsync();
        if (unsure)
        {
            Bay.HangUpOn = (BayWire.CommandPartRemove, 1);
        }

        var result = await Opl.RemoveOldAsync(plan);
        Bay.HangUpOn = null;
        if (unsure)
        {
            // The PS2 had done it as the connection went.
            Bay.Partitions!.RemoveAll(each => each.Name == "+OPL");
        }

        Assert.Equal((false, unsure ? null : "+OPL", unsure ? "+OPL" : null), (IsThere, result.Removed, result.MayBeRemoved));
        Assert.True(Directory.Exists(result.ShowOnPc));
        _rig.Look.Ran(_rig.Key, result);
        if (!unsure)
        {
            // Its end was shown: there is nothing to tell. Then the connection went, and that end with it.
            Assert.Null(await _rig.ConnectAsync());
            _rig.Look.NotSeen(_rig.Key, result);
        }

        if (restarts)
        {
            _rig.Restart();
        }

        for (var connects = 0; connects < 2; connects++)
        {
            var found = (await _rig.ConnectAsync())!;
            Assert.Equal((CardNewsKind.Ok, "OPL's old partition is removed", OplFindingAct.ShowOnPc), (found.News.Kind, found.News.Headline, found.Act));
            Assert.Equal((result.ShowOnPc, "Show on this PC", "OK", false), (found.Folder, found.Label, found.LeaveLabel, found.ComesFirst));
            Assert.Contains("Its files are on this PC, in ", found.News.Detail, StringComparison.Ordinal);
            Assert.True(found.IsStillSo(await _rig.InfoAsync()));
        }

        Assert.Null(_rig.Look.Leave(_rig.Key));
        Assert.Null(await _rig.ConnectAsync());
        _rig.Restart();
        Assert.Null(await _rig.ConnectAsync());
    }

    // It is told once, though Loadout closes before its OK; and one the PS2 did not come to is offered again instead.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatWasToldIsntToldByTheNextLoadout(bool gone)
    {
        await MovedAsync();
        await _rig.ConnectAsync();
        var plan = await AskedAsync();
        Bay.HangUpOn = (BayWire.CommandPartRemove, 1);
        var result = await Opl.RemoveOldAsync(plan);
        Bay.HangUpOn = null;
        if (gone)
        {
            Bay.Partitions!.RemoveAll(each => each.Name == "+OPL");
        }

        _rig.Look.Ran(_rig.Key, result);
        Assert.Equal(gone ? OplFindingAct.ShowOnPc : OplFindingAct.RemoveOld, (await _rig.ConnectAsync())!.Act);
        _rig.Restart();
        Assert.Equal(gone ? null : OplFindingAct.RemoveOld, (await _rig.ConnectAsync())?.Act);
    }

    // "I'm not sure" changes what is known of the start, by which Remove partition… is on or off: the pages are told at once, also where nothing was offered.
    [Fact]
    public async Task AStartThatIsntKnownIsToldAtOnce()
    {
        await MovedAsync(started: null);
        var told = 0;
        _rig.Look.Found += (_, _) => told++;

        _rig.Look.Ran(_rig.Key, new FilesResult(FilesTexts.OldPartitionStays(byButton: false)) { Answers = OplFindingAct.RemoveOld });

        Assert.Equal(1, told);
    }

    // A menu that isn't saved: the other one was changed by then or not, and the partition stays.
    [Fact]
    public async Task AMenuThatIsntSavedKeepsThePartition()
    {
        PutCard();
        await MovedAsync();
        var (had, plan) = (OplDisk.Of(Bay, "+OPL"), await AskedAsync());
        Bay.PathWriteStatus = path => path.StartsWith(OplRunRig.CardMenu, StringComparison.Ordinal) ? BayWire.StatusIo : 0;

        var result = await Opl.RemoveOldAsync(plan);

        Bay.PathWriteStatus = null;
        Assert.Equal((CardNewsKind.Warn, "The old partition wasn't removed"), (result.News.Kind, result.News.Headline));
        Assert.EndsWith(NothingDeleted + " Free HDBoot's menu no longer looks in +OPL: Restore previous menu… puts that back.", result.News.Detail, StringComparison.Ordinal);
        await GoesOnAfterAsync(result, had, cardChanged: false, diskChanged: plan.Menus.Changes[0].Files.ContainsKey(FreeHdBootCnf));
    }

    // Whatever changed since the question, nothing is copied or changed.
    [Theory]
    [InlineData("menu")]
    [InlineData("card out")]
    [InlineData("another menu")]
    [InlineData("OPL back")]
    [InlineData("setting lost")]
    [InlineData("setting unread")]
    [InlineData("a save")]
    public async Task WhatChangedSinceTheQuestionEndsIt(string what)
    {
        PutCard();
        await MovedAsync();
        var plan = await AskedAsync();
        switch (what)
        {
            case "menu":
                Bay.PathFiles[FreeHdBootCnf] = [.. Bay.PathFiles[FreeHdBootCnf], .. "# mine\r\n"u8];
                break;
            case "card out":
                TakeCardOut();
                break;
            case "another menu":
                Bay.WithLauncher("fmcb", "mass0:/FREEMCB.CNF", Latin1(MenuText(CardTool)));
                break;
            case "OPL back":
                Bay.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("hdd_partition=+OPL\r\n");
                break;
            case "setting lost":
                Bay.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("nothing here\r\n");
                break;
            case "setting unread":
                Bay.OplSettingUnreadable = true;
                break;
            default:
                Opl.Rig.Put("hdd0:+OPL/" + Card, 9_000);
                break;
        }

        var there = OplDisk.Of(Bay, "+OPL");
        var result = await Opl.RemoveOldAsync(plan);

        Assert.Equal(
            (CardNewsKind.Warn, "The old partition wasn't removed",
                (what == "a save" ? "+OPL changed since Loadout counted it." : what == "another menu" ? "The start-up menu still starts programs from this partition." : "Something on the PS2 changed since Loadout asked.") + NothingDeleted), Said(result.News));
        Assert.True(result is { ReadAgain: true, DiskChanged: true, Removed: null });
        Assert.Empty(_rig.Changes());
        Assert.Equal(there, OplDisk.Of(Bay, "+OPL"));
        Assert.False(Directory.Exists(Opl.Rig.Kept) && Directory.EnumerateFiles(Opl.Rig.Kept, "*", SearchOption.AllDirectories).Any());
    }

    // OPL was back there while the question stood, by another PC, and saves went into its cards: what the question said of them isn't true any more.
    [Fact]
    public async Task OplBackAndForthSinceTheQuestionEndsIt()
    {
        await MovedAsync();
        var plan = await AskedAsync();
        await Opl.SwitchAsync(await Opl.PlanSwitchAsync("+OPL"));
        await Opl.SwitchAsync(await Opl.PlanSwitchAsync("+OPL2"));
        Bay.StartedBy(BayStart.Launcher, "+OPL2");
        _rig.Clear();

        var result = await Opl.RemoveOldAsync(plan);

        Assert.Equal((CardNewsKind.Warn, "The old partition wasn't removed", "Something on the PS2 changed since Loadout asked." + NothingDeleted), Said(result.News));
        Assert.Empty(_rig.Changes());
    }

    // Nor where the partitions lie elsewhere: one of that name made anew by another program is no longer the one that was asked about.
    [Fact]
    public async Task PartitionsThatLieElsewhereSinceTheQuestionEndIt()
    {
        await MovedAsync();
        var plan = await AskedAsync();
        Bay.Partitions!.Insert(0, new("PP.SLUS-20312..GAME", 1024, FakePartitionKind.Game));

        var result = await Opl.RemoveOldAsync(plan);

        Assert.Equal((CardNewsKind.Warn, "The old partition wasn't removed", "Something on the PS2 changed since Loadout asked." + NothingDeleted), Said(result.News));
        Assert.Empty(_rig.Changes());
    }

    // Past the old drivers' limit, with a card put in whose menu may not reach the new partition: the question didn't say so.
    [Fact]
    public async Task AMenuPutInSinceTheQuestionThatMayNotReachTheNewOneEndsIt()
    {
        await MovedAsync(past: true);
        var plan = await AnsweredAsync(await AskedOfTheStartAsync());
        Bay.WithCard(1).WithLauncher("fmcb", OplRunRig.CardMenu, Latin1(MenuText("Loadout Bay|" + OplRunRig.New + OplRunRig.BayPath)));
        _rig.Clear();

        var result = await Opl.RemoveOldAsync(plan);

        Assert.Equal((CardNewsKind.Warn, "The old partition wasn't removed", "Something on the PS2 changed since Loadout asked." + NothingDeleted), Said(result.News));
        Assert.Empty(_rig.Changes());
        Assert.True(IsThere);
    }

    private void TakeCardOut()
    {
        foreach (var file in Bay.PathFiles.Keys.Where(path => path.StartsWith("mc0:", StringComparison.Ordinal)).ToList())
        {
            Bay.PathFiles.Remove(file);
        }

        Bay.PathFolders.RemoveWhere(path => path.StartsWith("mc0:", StringComparison.Ordinal));
        Bay.ConsoleInfo = Bay.ConsoleInfo.Replace("launcher=fmcb|" + OplRunRig.CardMenu + "\n", string.Empty, StringComparison.Ordinal);
    }

    // The memory card is pulled right before its menu is changed.
    [Fact]
    public async Task ACardPulledBeforeItsMenuIsChangedKeepsThePartition()
    {
        PutCard();
        await MovedAsync();
        var plan = await AskedAsync();
        Opl.Hears = line =>
        {
            if (line.Headline.StartsWith("Taking +OPL out", StringComparison.Ordinal) && line.Detail.Contains("memory card 1", StringComparison.Ordinal))
            {
                TakeCardOut();
            }
        };

        var result = await Opl.RemoveOldAsync(plan);

        Assert.Equal((CardNewsKind.Warn, "The old partition wasn't removed", "Memory card 1 isn't in the PS2." + NothingDeleted + " Free HDBoot's menu no longer looks in +OPL: Restore previous menu… puts that back."), Said(result.News));
        Assert.True(IsThere);
    }

    // After the menus are changed the PS2 is read again, twice: before its last step, and on the connection that takes it.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task AMenuThatNamesItAgainBeforeTheLastStepKeepsThePartition(int look)
    {
        await MovedAsync();
        var (had, plan) = (OplDisk.Of(Bay, "+OPL"), await AskedAsync());
        var (menu, left) = (Bay.PathFiles[FreeHdBootCnf], look);
        var checking = false;
        Opl.Hears = line => checking |= line.Headline == FilesTexts.CheckingBeforeRemove("+OPL").Headline;
        Bay.BeforeCommand = command =>
        {
            if (checking && command == BayWire.CommandPartList && --left == 0)
            {
                Bay.PathFiles[FreeHdBootCnf] = menu;
            }
        };

        var result = await Opl.RemoveOldAsync(plan);

        Assert.Equal((CardNewsKind.Warn, "The old partition wasn't removed"), (result.News.Kind, result.News.Headline));
        Assert.StartsWith("The start-up menu still starts programs from this partition." + NothingDeleted, result.News.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(BayWire.CommandPartRemove, Bay.Commands);
        Assert.Equal(had, OplDisk.Of(Bay, "+OPL"));
    }

    // Two PS2s of one setup, and the other one has the address by the time of the yes, or once the menus are changed: it keeps its partition.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnotherPs2KeepsItsOldPartition(bool afterTheMenus)
    {
        PutCard();
        await MovedAsync();
        var plan = await AskedAsync();
        var there = OplDisk.Of(Bay, "+OPL");
        if (afterTheMenus)
        {
            Opl.Hears = line =>
            {
                if (line.Headline == FilesTexts.CheckingBeforeRemove("+OPL").Headline)
                {
                    Opl.Hears = null;
                    _rig.IsAnotherPs2();
                }
            };
        }
        else
        {
            _rig.IsAnotherPs2();
        }

        var result = await Opl.RemoveOldAsync(plan);

        Assert.Equal(CardNewsKind.Warn, result.News.Kind);
        Assert.Contains("Another PS2 answers at 127.0.0.1 now", result.News.Headline + ". " + result.News.Detail, StringComparison.Ordinal);
        Assert.True(result is { ReadAgain: true, Removed: null });
        Assert.DoesNotContain(BayWire.CommandPartRemove, Bay.Commands);
        Assert.Equal(there, OplDisk.Of(Bay, "+OPL"));
        Assert.Equal(afterTheMenus, _rig.Changes().Length > 0);
    }

    // Until the last step a Cancel stops it, between two steps; a menu that is being saved is saved.
    [Fact]
    public async Task ACancelStopsItBetweenTwoMenus()
    {
        PutCard();
        await MovedAsync();
        var (had, plan) = (OplDisk.Of(Bay, "+OPL"), await AskedAsync());
        using var stop = new CancellationTokenSource();
        Opl.Hears = line =>
        {
            if (line.Headline.StartsWith("Taking +OPL out", StringComparison.Ordinal))
            {
                stop.Cancel();
            }
        };

        var result = await Opl.RemoveOldAsync(plan, stop.Token);

        var disk = plan.Menus.Changes[0].Files.ContainsKey(FreeHdBootCnf);
        Assert.Equal(
            (CardNewsKind.Warn, "The old partition wasn't removed",
                "You stopped it." + NothingDeleted + " " + (disk ? "Free HDBoot" : "FreeMcBoot") + "'s menu no longer looks in +OPL: Restore previous menu… puts that back."), Said(result.News));
        await GoesOnAfterAsync(result, had, cardChanged: !disk, diskChanged: disk);
    }

    // After the last menu the PS2 is another: the stop says so, whatever it was, and how to put that back.
    [Theory]
    [InlineData(false, "You stopped it.")]
    [InlineData(true, "The start-up menu still starts programs from this partition.")]
    public async Task AStopAfterTheMenusSaysThatTheyWereChanged(bool named, string why)
    {
        PutCard();
        await MovedAsync();
        var (plan, menu) = (await AskedAsync(), Bay.PathFiles[FreeHdBootCnf]);
        using var stop = new CancellationTokenSource();
        Opl.Hears = line =>
        {
            if (line.Headline == FilesTexts.CheckingBeforeRemove("+OPL").Headline)
            {
                Bay.PathFiles[FreeHdBootCnf] = named ? menu : Bay.PathFiles[FreeHdBootCnf];
                (named ? () => { } : (Action)stop.Cancel)();
            }
        };

        var result = await Opl.RemoveOldAsync(plan, stop.Token);

        Assert.Equal(
            (CardNewsKind.Warn, "The old partition wasn't removed", why + NothingDeleted + " The start-up menus no longer look in +OPL: Restore previous menu… puts that back."), Said(result.News));
        Assert.True(IsThere);
    }

    // Also where Loadout Bay itself keeps the partition at the last step: something was changed by then.
    [Theory]
    [InlineData(true, "No.")]
    [InlineData(false, "")]
    public async Task ARefusalOfTheRemoveSaysThatTheMenusWereChanged(bool guard, string why)
    {
        await MovedAsync();
        var plan = await AskedAsync();
        Bay.PartRemoveStatus = guard ? 0 : BayWire.StatusBusy;
        Bay.BeforeCommand = command =>
        {
            if (guard && command == BayWire.CommandPartRemove)
            {
                Bay.PartitionVerdicts = _ => new(BayPathClass.Never, "No.");
            }
        };

        var result = await Opl.RemoveOldAsync(plan);

        (Bay.PartRemoveStatus, Bay.BeforeCommand) = (0, null);
        Assert.Equal((CardNewsKind.Warn, "The old partition wasn't removed"), (result.News.Kind, result.News.Headline));
        Assert.StartsWith(why, result.News.Detail, StringComparison.Ordinal);
        Assert.Contains(NothingDeleted, result.News.Detail, StringComparison.Ordinal);
        Assert.EndsWith(" Free HDBoot's menu no longer looks in +OPL: Restore previous menu… puts that back.", result.News.Detail, StringComparison.Ordinal);
        Assert.True(IsThere && Directory.Exists(result.ShowOnPc));
    }

    // Closing's question says that nothing is removed yet: while it stands no menu is changed and the partition stays.
    [Fact]
    public async Task WhileClosingsQuestionStandsNoStepBegins()
    {
        await MovedAsync();
        var plan = await AskedAsync();
        var (answer, steps) = (new TaskCompletionSource(), new List<string>());
        Opl.Held = () => answer.Task;
        Opl.Begins = line =>
        {
            steps.Add(line.Headline);
            return true;
        };
        var run = Opl.RemoveOldAsync(plan);
        await Until(() => Opl.Told.Exists(line => line.RailLine?.EndsWith("1 of 3", StringComparison.Ordinal) == true) && Opl.Rig.Turn.Holder is not null && Directory.Exists(Opl.Rig.Kept)
            && Directory.EnumerateDirectories(Opl.Rig.Kept, "+OPL", SearchOption.AllDirectories).Any());
        await Task.Delay(200);
        Assert.Empty(_rig.Changes());
        Assert.Empty(steps);

        answer.SetResult();
        Assert.Equal(CardNewsKind.Ok, (await run).News.Kind);
        Assert.Equal(["Taking +OPL out of the start-up menus", FilesTexts.CheckingBeforeRemove("+OPL").Headline], steps.Take(2));
        Assert.Null(FilesTexts.CheckingBeforeRemove("+OPL").NoStop);
    }

    private static async Task Until(Func<bool> so)
    {
        for (var tries = 0; !so(); tries++)
        {
            Assert.True(tries < 600, "It never came to that.");
            await Task.Delay(10);
        }
    }

    // ---- Past 128 GiB, where only the person knows how the PS2 was started ----

    private static FileAnswer Answer(OldOplPlan plan, string choice) => new(0, plan.StartQuestion!.Choices.ToList().IndexOf(choice), string.Empty);

    // The question about the start comes first, with nothing done and no connection open.
    private async Task<OldOplPlan> AskedOfTheStartAsync(string name = "+OPL")
    {
        var plan = await Opl.PlanRemoveOldAsync(name);
        Assert.True(plan.Removal is { Off: null, Refusal: null, Question: null }, plan.Removal.Off ?? plan.Removal.Refusal?.News.ToString());
        Assert.Equal((FilesTexts.AskHowStarted, FilesTexts.StartNotSure), (plan.StartQuestion?.Title, plan.StartQuestion?.Choices[0]));
        Assert.Empty(_rig.Changes());
        return plan;
    }

    private Task<OldOplPlan> AnsweredAsync(OldOplPlan asked, string choice = FilesTexts.StartedAsThePs2Started) => Opl.PlanRemoveOldAsync("+OPL", asked, Answer(asked, choice));

    [Fact]
    public async Task PastTheOldDriversLimitItIsOfferedAndTheStartIsAskedAboutOnceItIsToGo()
    {
        await MovedAsync(past: true);
        Assert.Equal(OplFindingAct.RemoveOld, (await _rig.ConnectAsync())?.Act);
        var asked = await AskedOfTheStartAsync();
        Assert.Null(Opl.Rig.Turn.Holder);

        var plan = await AnsweredAsync(asked);

        Assert.True(plan.StartQuestion is null && plan.Removal is { Off: null, Refusal: null, Question: not null }, plan.Removal.Off);
        var result = await Opl.RemoveOldAsync(plan);
        Assert.Equal((CardNewsKind.Ok, false), (result.News.Kind, IsThere));
    }

    [Theory]
    [InlineData(FilesTexts.StartNotSure)]
    [InlineData(FilesTexts.StartedFromAProgram)]
    public async Task AnyOtherAnswerRemovesNothing(string answer)
    {
        await MovedAsync(past: true);
        var had = OplDisk.Of(Bay, "+OPL");
        var plan = await AnsweredAsync(await AskedOfTheStartAsync(), answer);

        Assert.Equal(
            (CardNewsKind.Info, "The old partition stays for now", "To find out: switch the PS2 off and on. In the first menu that comes up, before OPL, choose Loadout Bay. Then connect."),
            Said(plan.Removal.Refusal!.News));
        Assert.Null(plan.Removal.Question);
        Assert.Empty(_rig.Changes());
        Assert.Equal(had, OplDisk.Of(Bay, "+OPL"));

        // That start is answered for: the next one is asked about again.
        await StaysAsync("Switch the PS2 off and on. ");
        Bay.StartedBy(BayStart.Launcher, "+OPL2");
        await AskedOfTheStartAsync();
    }

    // The answer counts for the start it was given for: one since, by Loadout or by hand, isn't it.
    [Theory]
    [InlineData(BayStart.Tag)]
    [InlineData(BayStart.Launcher)]
    public async Task AStartWhileTheQuestionStandsEndsIt(BayStart how)
    {
        await MovedAsync(past: true);
        var asked = await AskedOfTheStartAsync();
        Bay.StartedBy(how, "+OPL2");

        var plan = await AnsweredAsync(asked);

        Assert.Null(plan.Removal.Question);
        Assert.Equal(how == BayStart.Launcher, plan.StartQuestion is not null);
        Assert.Equal(how == BayStart.Tag, plan.Removal.Off?.EndsWith("Loadout has to see that the PS2 starts without this partition.", StringComparison.Ordinal) == true);
        Assert.Empty(_rig.Changes());
        Assert.True(IsThere);
    }

    // With a PS2 whose clock tells no time only the open connection shows that the same start still runs: it is kept while the question stands.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WithAStoppedClockTheConnectionIsKeptWhileTheQuestionStands(bool lost)
    {
        Bay.ConsoleInfo = Bay.ConsoleInfo.Replace("bay_started=849098096\n", string.Empty, StringComparison.Ordinal);
        await MovedAsync(past: true);
        var asked = await AskedOfTheStartAsync();
        Assert.NotNull(Opl.Rig.Turn.Holder);
        if (lost)
        {
            Bay.DropConnection();
        }

        var plan = await AnsweredAsync(asked);
        Assert.Null(Opl.Rig.Turn.Holder);
        if (lost)
        {
            Assert.Null(plan.Removal.Question);
            Assert.True(IsThere);
            return;
        }

        Assert.True(plan.Removal is { Off: null, Refusal: null, Question: not null }, plan.Removal.Off ?? plan.Removal.Refusal?.News.ToString());
        Assert.Equal((CardNewsKind.Ok, false), ((await Opl.RemoveOldAsync(plan)).News.Kind, IsThere));
    }

    [Fact]
    public async Task ACancelOfTheStartsQuestionGivesTheConnectionBack()
    {
        Bay.ConsoleInfo = Bay.ConsoleInfo.Replace("bay_started=849098096\n", string.Empty, StringComparison.Ordinal);
        await MovedAsync(past: true);
        var asked = await AskedOfTheStartAsync();

        asked.Dispose();

        await Until(() => Opl.Rig.Turn.Holder is null);
        await AskedOfTheStartAsync();
    }

    // Two launchers may have done it, and one of them did: the person is told which items the other may lose.
    [Fact]
    public async Task WhereOneOfTwoMenusStartedItTheQuestionSaysWhatTheOtherMayLose()
    {
        Bay.WithCard(1).WithLauncher("fmcb", OplRunRig.CardMenu, Latin1(MenuText(OplRunRig.OplItem, OplRunRig.BayItem)));
        await MovedAsync(past: true);
        var plan = await AnsweredAsync(await AskedOfTheStartAsync());

        Assert.True(plan.Removal is { Off: null, Refusal: null, Question: not null }, plan.Removal.Off ?? plan.Removal.Refusal?.News.ToString());
        Assert.Contains(FilesTexts.OneOfSeveralMenus, plan.Removal.Question!.Items);
        Assert.Equal(
            ["Free HDBoot's menu item Open PS2 Loader", "Free HDBoot's menu item Loadout Bay", "FreeMcBoot's menu item Open PS2 Loader", "And 1 more."],
            plan.Removal.Question.Items.SkipWhile(line => line != FilesTexts.OneOfSeveralMenus).Skip(1));
        Assert.Equal((CardNewsKind.Ok, false), ((await Opl.RemoveOldAsync(plan)).News.Kind, IsThere));
    }

    // ---- Why it stays ----

    // First what a change left to do, whatever else there is; once that is done it goes.
    [Fact]
    public async Task WhileAMenuStillStartsFromItFinishComesFirst()
    {
        await _rig.MoveAloneAsync();
        Assert.Equal(OplFindingAct.Finish, (await _rig.ConnectAsync())?.Act);
        await StaysAsync("The start-up menu still starts programs from this partition.");
        _rig.Look.Leave(_rig.Key);
        Opl.Rig.Clock.Advance(TimeSpan.FromDays(30));
        PowerOn();
        Assert.Null(await _rig.ConnectAsync());
        await StaysAsync("The start-up menu still starts programs from this partition.");

        _rig.Restart();
        var result = await Opl.FinishAsync(await Opl.PlanFinishAsync());
        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        PowerOn();
        _rig.Clear();
        Assert.Equal((CardNewsKind.Ok, false), ((await Opl.RemoveOldAsync(await AskedAsync())).News.Kind, IsThere));
    }

    // No item starts the new copy: none would show that the PS2 does without the old one.
    [Fact]
    public async Task WithoutAnItemForLoadoutBayTheLineSaysToAddOne()
    {
        await MovedAsync(started: null);
        Bay.PathFiles[FreeHdBootCnf] = Latin1("CNF_version = 1\r\nhacked_OSDSYS = 1\r\nname_OSDSYS_ITEM_1 = Open PS2 Loader\r\npath1_OSDSYS_ITEM_1 = " + OplRunRig.New + "/APPS/OPL/OPNPS2LD.ELF\r\n"
            + "path2_OSDSYS_ITEM_1 = " + OplRunRig.Old + "/APPS/OPL/OPNPS2LD.ELF\r\n");

        await StaysAsync("On the Start-up menu tab, add an item for the Loadout Bay in +OPL2. Start that one on the PS2, then connect. Loadout has to see that the PS2 starts without this partition.");
        Assert.Null(await _rig.ConnectAsync());
    }

    // The new copy is gone since the PS2 started it, and only the second path is left.
    [Fact]
    public async Task TheLastWayToStartLoadoutBayStays()
    {
        await MovedAsync();
        await _rig.ConnectAsync();
        Bay.PathFiles.Remove("hdd0:+OPL2" + OplRunRig.BayPath);

        await StaysAsync("Loadout Bay could no longer be started: keep +OPL, or add Loadout Bay to a start-up menu first.");
        _rig.Look.Leave(_rig.Key);
        Assert.Null(await _rig.ConnectAsync());
    }

    // Nor is a way enough that only is one while the USB stick is in.
    [Fact]
    public async Task AWayThatIsntSureIsNotEnough()
    {
        Bay.WithCard(1).WithLauncher("fmcb", OplRunRig.CardMenu, Latin1(MenuText("Loadout Bay|mass:/loadout-bay.elf")));
        Bay.WithFile("mass0:/loadout-bay.elf", [0x7F, (byte)'E', (byte)'L', (byte)'F', 1]);
        await MovedAsync();
        await _rig.ConnectAsync();
        Bay.PathFiles.Remove("hdd0:+OPL2" + OplRunRig.BayPath);

        Assert.StartsWith("Loadout Bay could no longer be started: keep +OPL", (await Opl.PlanRemoveOldAsync()).Removal.Off, StringComparison.Ordinal);
    }

    // The OPL that was started as the question was asked must have another one still as the partition goes.
    [Fact]
    public async Task TheLastOplGoneSinceTheQuestionKeepsIt()
    {
        await MovedAsync();
        var plan = await AskedAsync();
        Opl.Hears = line =>
        {
            if (line.Headline == FilesTexts.CheckingBeforeRemove("+OPL").Headline)
            {
                Bay.PathFiles.Remove("hdd0:+OPL2/APPS/OPL/OPNPS2LD.ELF");
                Bay.PathFiles.Remove("hdd0:+OPL2/OPNPS2LD.ELF");
            }
        };

        var result = await Opl.RemoveOldAsync(plan);

        Assert.StartsWith("OPL could no longer be started: keep +OPL, or add OPL to a start-up menu first.", result.News.Detail, StringComparison.Ordinal);
        Assert.True(IsThere);
    }

    // Nor does the only OPL that is left: with one at the top of the new partition HDD-OSD's own icon starts it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheLastOplStays(bool icon)
    {
        await MovedAsync();
        Bay.PathFiles.Remove("hdd0:+OPL2/APPS/OPL/OPNPS2LD.ELF");
        if (!icon)
        {
            Bay.PathFiles.Remove("hdd0:+OPL2/OPNPS2LD.ELF");
        }

        Assert.Equal(icon, await _rig.ConnectAsync() is not null);
        _rig.Clear();
        var plan = await Opl.PlanRemoveOldAsync();

        Assert.Equal(icon ? null : "OPL could no longer be started: keep +OPL, or add OPL to a start-up menu first.", plan.Removal.Off);
        Assert.Equal(icon, plan.Removal.Question is not null);
    }

    // Past the old drivers' limit an OPL that only another menu starts from the new partition may be out of that one's reach.
    [Fact]
    public async Task AnOplOnlyAMenuThatMayNotReachItStartsIsNoOtherOne()
    {
        Bay.WithCard(1).WithLauncher("fmcb", OplRunRig.CardMenu, Latin1(MenuText(OplRunRig.OplItem)));
        await MovedAsync(past: true);
        Bay.PathFiles[FreeHdBootCnf] = Latin1(MenuText("Loadout Bay|" + OplRunRig.New + OplRunRig.BayPath));
        Assert.NotNull((await Opl.PlanRemoveOldAsync()).StartQuestion);

        Bay.PathFiles.Remove("hdd0:+OPL2/OPNPS2LD.ELF");
        var plan = await Opl.PlanRemoveOldAsync();
        Assert.Equal(("OPL could no longer be started: keep +OPL, or add OPL to a start-up menu first.", null), (plan.Removal.Off, plan.StartQuestion));
    }

    // Where no menu names it the PS2 doesn't start by it, and no start has to show that. One that can't be read may name it; FunTuna's, which starts
    // nothing from the hard disk, needn't be asked.
    [Fact]
    public async Task OnlyAMenuThatMayStartFromItNeedsAStart()
    {
        Bay.WithCard(1).WithLauncher("fmcb", OplRunRig.CardMenu, Latin1(MenuText("Browser|mc0:/BOOT/BOOT.ELF")))
            .WithLauncher("funtuna", "mc0:/SYS-CONF/FUNTUNA.CNF", Latin1(MenuText(OplRunRig.BayItem)));
        await MovedAsync(started: null);
        Bay.PathFiles[FreeHdBootCnf] = Latin1(MenuText("Loadout Bay|" + OplRunRig.New + OplRunRig.BayPath, "Open PS2 Loader|" + OplRunRig.New + "/APPS/OPL/OPNPS2LD.ELF"));
        Assert.EndsWith(OnlyTheCardsIn, (await AskedAsync()).Removal.Question!.Note, StringComparison.Ordinal);
        Assert.Null(await _rig.ConnectAsync());

        Bay.FailReads(OplRunRig.CardMenu, 0, int.MaxValue);
        await StaysAsync("Switch the PS2 off and on. ");
    }

    // ---- The memory card that starts the PS2 is out ----

    private const string PutTheCardBack =
        "Put the memory card or USB stick you start the PS2 with back in, if it's out, then connect again. "
            + "If none is, keep this partition: Loadout can't tell here whether the PS2 starts without it.";

    private const string OnlyTheCardsIn = "Loadout looked only at the memory cards that are in the PS2 now. If you also start the PS2 with another card, keep +OPL.";

    // This PS2 starts by FreeMcBoot on memory card 1 alone.
    private void StartsFromACard()
    {
        Bay.PathFiles.Remove(FreeHdBootCnf);
        Bay.ConsoleInfo = Bay.ConsoleInfo.Replace("launcher=fmcb|" + FreeHdBootCnf + "\n", string.Empty, StringComparison.Ordinal);
        Bay.WithCard(1).WithLauncher("fmcb", OplRunRig.CardMenu, Latin1(MenuText(OplRunRig.OplItem, OplRunRig.BayItem)));
    }

    // Its menu can't be seen then, and that nothing in sight names the partition doesn't say that nothing needs it: also with another card in, and
    // where the menu was seen to pass the new partition by.
    [Theory]
    [InlineData(true, "not seen")]
    [InlineData(true, "not working")]
    [InlineData(true, "another card in")]
    [InlineData(false, "not seen")]
    public async Task WithTheCardThatStartsThePs2OutItStays(bool past, string what)
    {
        StartsFromACard();
        await MovedAsync(started: null, past: past);
        await StaysAsync("Switch the PS2 off and on. ");
        if (what == "not working")
        {
            Bay.StartedBy(BayStart.Launcher, "+OPL");
            await _rig.ConnectAsync();
            Bay.StartedBy(BayStart.Launcher, "+OPL");
            await _rig.ConnectAsync();
            await StaysAsync("Keep this one: with the start-up menu as it is, Loadout Bay was started from it, not from +OPL2.");
        }

        // Loadout started it from the new one, as after an update.
        Bay.StartedBy(BayStart.Tag, "+OPL2");
        TakeCardOut();
        if (what == "another card in")
        {
            Bay.WithCard(1).WithFile("mc0:/BASLUS-20312/icon.sys", [1]);
        }

        Assert.Null(await _rig.ConnectAsync());
        await StaysAsync(PutTheCardBack);
    }

    // With the card back in, the line says what is left: a start seen without it proves nothing afterwards, the next one from its menu does.
    [Fact]
    public async Task WithTheCardBackInTheNextStartCounts()
    {
        StartsFromACard();
        await MovedAsync();
        var menu = Bay.PathFiles[OplRunRig.CardMenu];
        TakeCardOut();
        Assert.Null(await _rig.ConnectAsync());
        await StaysAsync(PutTheCardBack);

        Bay.WithCard(1).WithLauncher("fmcb", OplRunRig.CardMenu, menu);
        Assert.Null(await _rig.ConnectAsync());
        await StaysAsync("Switch the PS2 off and on. ");
        PowerOn();

        Assert.Equal(OplFindingAct.RemoveOld, (await _rig.ConnectAsync())?.Act);
        Assert.Equal((CardNewsKind.Ok, false), ((await Opl.RemoveOldAsync(await AskedAsync())).News.Kind, IsThere));
    }

    // Once a start by that card was seen it may be out: the question says that only the cards in the PS2 were looked at.
    [Fact]
    public async Task OnceTheCardsStartWasSeenItMayBeOut()
    {
        StartsFromACard();
        await MovedAsync();
        await _rig.ConnectAsync();
        TakeCardOut();
        Assert.Equal(OplFindingAct.RemoveOld, (await _rig.ConnectAsync())?.Act);
        _rig.Clear();

        var plan = await AskedAsync();

        Assert.EndsWith(OnlyTheCardsIn, plan.Removal.Question!.Note, StringComparison.Ordinal);
        Assert.Equal((CardNewsKind.Ok, false), ((await Opl.RemoveOldAsync(plan)).News.Kind, IsThere));
    }

    // Past the old drivers' limit a menu that names the new one alone may not reach it either: then nothing in sight surely starts Loadout Bay, and the
    // start is asked about.
    [Fact]
    public async Task PastTheOldDriversLimitAMenuThatNamesTheNewOneAloneIsAskedAboutToo()
    {
        await MovedAsync(started: null, past: true);
        Bay.PathFiles[FreeHdBootCnf] = Latin1(MenuText("Loadout Bay|" + OplRunRig.New + OplRunRig.BayPath, "Open PS2 Loader|" + OplRunRig.New + "/APPS/OPL/OPNPS2LD.ELF"));
        await StaysAsync("Switch the PS2 off and on. ");

        Bay.StartedBy(BayStart.Launcher, "+OPL2");
        Assert.Equal(OplFindingAct.RemoveOld, (await _rig.ConnectAsync())?.Act);
        var plan = await AnsweredAsync(await AskedOfTheStartAsync());

        Assert.EndsWith(OnlyTheCardsIn, plan.Removal.Question?.Note, StringComparison.Ordinal);
        Assert.Equal((CardNewsKind.Ok, false), ((await Opl.RemoveOldAsync(plan)).News.Kind, IsThere));
    }

    // The same at each look of the run: a card taken out since the question may be the one that starts the PS2.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task TheCardTakenOutSinceTheQuestionKeepsIt(int look)
    {
        StartsFromACard();
        await MovedAsync(started: null);
        Bay.PathFiles[OplRunRig.CardMenu] = Latin1(MenuText("Loadout Bay|" + OplRunRig.New + OplRunRig.BayPath, "Open PS2 Loader|" + OplRunRig.New + "/APPS/OPL/OPNPS2LD.ELF"));
        var plan = await AskedAsync();
        if (look == 0)
        {
            TakeCardOut();
        }

        var (checking, left) = (false, look);
        Opl.Hears = line => checking |= line.Headline == FilesTexts.CheckingBeforeRemove("+OPL").Headline;
        Bay.BeforeCommand = command =>
        {
            if (checking && command == BayWire.CommandPartList && --left == 0)
            {
                TakeCardOut();
            }
        };

        var result = await Opl.RemoveOldAsync(plan);

        Bay.BeforeCommand = null;
        Assert.Equal((CardNewsKind.Warn, "The old partition wasn't removed", PutTheCardBack + NothingDeleted), Said(result.News));
        Assert.True(IsThere);
    }

    // Loadout Bay's guard tells of no partition then, and Loadout saves no menu.
    [Fact]
    public async Task WithSettingsNobodyCouldReadNoPartitionGoes()
    {
        await MovedAsync();
        Bay.ConsoleInfo += "config_unparsed=1\n";

        await StaysAsync("Loadout couldn't read which partitions the PS2 needs, so it removes none.");
        Assert.Null(await _rig.ConnectAsync());
    }

    // A start path too long for the new partition's name keeps Loadout Bay in the old one after a move; or somebody started it there.
    [Fact]
    public async Task ItStaysWhileLoadoutBayRunsFromIt()
    {
        await MovedAsync();
        Assert.Equal(OplFindingAct.RemoveOld, (await _rig.ConnectAsync())?.Act);
        Bay.StartedBy(BayStart.Tag, "+OPL");
        Bay.PartitionVerdicts = name => name == "+OPL" ? new BayVerdict(BayPathClass.Never, "Loadout Bay runs from this partition, so Loadout keeps it.") : new BayVerdict(BayPathClass.Free, string.Empty);

        Assert.NotEqual(OplFindingAct.RemoveOld, (await _rig.ConnectAsync())?.Act);
        var plan = await Opl.PlanRemoveOldAsync();
        Assert.Null(plan.Removal.Question);
        Assert.Equal("Loadout Bay runs from this partition, so Loadout keeps it. To remove it, start Loadout Bay from another place, such as the USB stick, then connect.", plan.Removal.Off);
    }

    // The last thing that is asked for before the partition goes is how the PS2 started: a start of the old copy since the question keeps it.
    [Fact]
    public async Task AStartFromTheOldOneAfterTheQuestionKeepsIt()
    {
        await MovedAsync();
        var plan = await AskedAsync();
        Bay.StartedBy(BayStart.Launcher, "+OPL");

        var result = await Opl.RemoveOldAsync(plan);

        Assert.Equal((CardNewsKind.Warn, "The old partition wasn't removed"), (result.News.Kind, result.News.Headline));
        Assert.StartsWith("Keep this one: with the start-up menu as it is, Loadout Bay was started from it, not from +OPL2.", result.News.Detail, StringComparison.Ordinal);
        Assert.Empty(_rig.Changes());
    }

    // An item whose launcher tries no path after its three: Finish left it on the old one, and here its first path becomes the new one.
    [Fact]
    public async Task AnItemWithoutAFreePathStartsFromTheNewOneThen()
    {
        const string tool = "/APPS/TOOL/tool.elf";
        Bay.WithFile("hdd0:+OPL" + tool, [1]);
        Bay.PathFiles[FreeHdBootCnf] = Latin1(
            MenuText(OplRunRig.OplItem, OplRunRig.BayItem, "Tool|" + OplRunRig.Old + tool) + "path2_OSDSYS_ITEM_3 = mass:/TOOL.ELF\r\npath3_OSDSYS_ITEM_3 = mc0:/TOOL.ELF\r\n");
        await MovedAsync(past: true);
        Assert.Equal(OplRunRig.Old + tool, Opl.Paths("Tool")[0]);

        var result = await Opl.RemoveOldAsync(await AnsweredAsync(await AskedOfTheStartAsync()));

        Assert.Equal((CardNewsKind.Ok, false), (result.News.Kind, IsThere));
        Assert.Equal([OplRunRig.New + tool, "mass:/TOOL.ELF", "mc0:/TOOL.ELF"], Opl.Paths("Tool"));
    }

    // ---- More than one, and afterwards ----

    [Fact]
    public async Task AfterTwoMovesEitherOldOneGoesAndTheLastLeftIsOffered()
    {
        await MovedAsync(8);
        var bigger = await Opl.PlanMoveAsync();
        var second = await Opl.MoveAsync(bigger, bigger.Sizes[0]);
        Assert.Equal(CardNewsKind.Ok, second.News.Kind);
        _rig.Look.Ran(_rig.Key, second);
        Bay.StartedBy(BayStart.Launcher, "+OPL3");
        Assert.Null(await _rig.ConnectAsync());
        Opl.Rig.Clock.Advance(TimeSpan.FromDays(7));
        Assert.Equal("+OPL2", (await _rig.ConnectAsync())?.To);

        _rig.Clear();
        var plan = await AskedAsync();
        Assert.DoesNotContain(plan.Removal.Question!.Items, item => item.Contains("switched back", StringComparison.Ordinal));
        Assert.StartsWith("Your games stay, and so do the saves OPL uses now, in +OPL3. This deletes the old partition, +OPL. ", plan.Removal.Question.Body, StringComparison.Ordinal);
        var result = await Opl.RemoveOldAsync(plan);
        Assert.Equal((CardNewsKind.Ok, false, true), (result.News.Kind, IsThere, Has(Bay, "+OPL2")));
        _rig.Look.Ran(_rig.Key, result);
        PowerOn3();
        Assert.Equal("+OPL2", (await _rig.ConnectAsync())?.To);
        _rig.Clear();
        var last = await Opl.PlanRemoveOldAsync("+OPL2");
        Assert.Contains("OPL can't be switched back to +OPL2 any more.", last.Removal.Question!.Items);
        Assert.Equal(CardNewsKind.Ok, (await Opl.RemoveOldAsync(last)).News.Kind);
        Assert.Equal(["+OPL3"], Bay.Partitions!.Select(each => each.Name).Where(name => name.StartsWith("+OPL", StringComparison.Ordinal)));
        Assert.Equal(["hdd0:+OPL3:pfs:" + OplRunRig.BayPath], Opl.Paths("Loadout Bay"));
    }

    private void PowerOn3() => Bay.StartedBy(BayStart.Launcher, "+OPL3");

    // A switch back there that was cut short is told, with "Try again…"; once the partition is gone nobody is led to it any more.
    [Fact]
    public async Task ASwitchBackThatWasCutIsntOfferedOnceItIsGone()
    {
        await MovedAsync(days: 1);
        Bay.CutOplJobAfter(6);
        await Opl.SwitchAsync(await Opl.PlanSwitchAsync("+OPL"));
        Bay.CutOplJobAfter(int.MaxValue);
        PowerOn();
        var found = await _rig.ConnectAsync();
        Assert.Equal((OplFindingAct.TryAgain, "+OPL"), (found?.Act, found?.To));
        _rig.Clear();

        var result = await Opl.RemoveOldAsync(await AskedAsync());

        Assert.False(IsThere, result.News.ToString());
        _rig.Look.Ran(_rig.Key, result);
        Assert.Null(_rig.Look.FindingOf(_rig.Key));
        Assert.Null(await _rig.ConnectAsync());
    }

    // Nor where another PC removed it.
    [Fact]
    public async Task ASwitchBackThatWasCutIsntOfferedWhereAnotherPcRemovedIt()
    {
        await MovedAsync(days: 1);
        Bay.CutOplJobAfter(6);
        await Opl.SwitchAsync(await Opl.PlanSwitchAsync("+OPL"));
        Bay.CutOplJobAfter(int.MaxValue);
        PowerOn();
        Bay.Partitions!.RemoveAll(each => each.Name == "+OPL");

        var found = await _rig.ConnectAsync();

        Assert.Equal(("OPL still uses +OPL2", OplFindingAct.None), (found?.News.Headline, found?.Act));
    }

    // "One click is left" for a menu that was put right elsewhere since the Connect: with the old partition gone nothing starts from it any more.
    [Fact]
    public async Task FinishIsntOfferedOnceTheOldOneIsGone()
    {
        await _rig.MoveAloneAsync();
        PowerOn();
        Assert.Equal(OplFindingAct.Finish, (await _rig.ConnectAsync())?.Act);
        Bay.PathFiles[FreeHdBootCnf] = Latin1(MenuText("Loadout Bay|" + OplRunRig.New + OplRunRig.BayPath, "Open PS2 Loader|" + OplRunRig.New + "/APPS/OPL/OPNPS2LD.ELF"));
        _rig.Clear();
        var result = await Opl.RemoveOldAsync(await AskedAsync());
        Assert.False(IsThere, result.News.ToString());

        _rig.Look.Ran(_rig.Key, result);

        Assert.Null(_rig.Look.FindingOf(_rig.Key));
        Assert.Null(await _rig.ConnectAsync());
    }

    // But the removal of any other partition leaves it: it is still to do.
    [Fact]
    public async Task FinishStaysAfterAnotherPartitionsRemoval()
    {
        await _rig.MoveAloneAsync();
        await _rig.ConnectAsync();
        await Opl.ReadAsync();

        _rig.Look.Ran(_rig.Key, new FilesResult(new CardNews(CardNewsKind.Ok, "+MEDIA is removed", string.Empty)) { Removed = "+MEDIA" });

        Assert.Equal(OplFindingAct.Finish, _rig.Look.FindingOf(_rig.Key)?.Act);
    }

    // A partition of that name made later is no partition OPL left, and "Keep it" of the old one says nothing of it.
    [Fact]
    public async Task OneMadeAnewIsntCalledOplsOldOne()
    {
        await MovedAsync();
        await _rig.ConnectAsync();
        _rig.Look.Leave(_rig.Key);
        Assert.Equal(CardNewsKind.Ok, (await Opl.RemoveOldAsync(await AskedAsync())).News.Kind);
        await _rig.ConnectAsync();
        Assert.Empty(_rig.Look.NotesOf(_rig.Key).KeptOld);
        Bay.Partitions!.Add(new("+OPL", 256));
        Bay.PathFolders.Add("hdd0:+OPL");
        Bay.PlaceSpaces["hdd0:+OPL"] = new(256L << 20, 4_000_000, 8192, true, 0);
        PowerOn();

        Assert.Null(await _rig.ConnectAsync());
        await Opl.ReadAsync();
        Assert.False(OldOplRemoval.IsOld("+OPL", Opl.Setup!.Info));
        var plan = await Opl.Runner.PlanRemovePartitionAsync(new Place(PlaceKind.Partition, "+OPL"), Opl.Context, new InlineProgress<CardNews>(_ => { }), CancellationToken.None);
        Assert.True(plan.Question?.Title == "Remove the empty partition +OPL?", plan.Off ?? plan.Refusal?.News.ToString() ?? plan.Question?.Title);
    }

    // One that OPL left goes no other way.
    [Fact]
    public async Task AnyOtherRemovalOfItIsAFault()
    {
        await MovedAsync();
        await Opl.ReadAsync();
        await Assert.ThrowsAsync<ArgumentException>(() => Opl.Runner.PlanRemovePartitionAsync(
            new Place(PlaceKind.Partition, "+OPL"), Opl.Context, new InlineProgress<CardNews>(_ => { }), CancellationToken.None));
    }

    // Where OPL left it since the page's read, nothing is asked by that read.
    [Fact]
    public async Task OneThatOplLeftSinceThePagesReadIsReadAgain()
    {
        await Opl.ReadAsync();
        var before = Opl.Context;
        await MovedAsync();

        var plan = await Opl.Runner.PlanRemovePartitionAsync(new Place(PlaceKind.Partition, "+OPL"), before, new InlineProgress<CardNews>(_ => { }), CancellationToken.None);

        Assert.Null(plan.Question);
        Assert.True(plan.Off is not null || plan.Refusal is { ReadAgain: true, SetupOld: true });
        Assert.True(IsThere);
    }

    // ---- Restore previous menu… afterwards ----

    private const string BeforeIt = "This version is from before the old partition was removed. Items that start only from +OPL won't work.";

    // The PS2's own backup of the menu, and the copies on this PC, still name it. Each says so; one that starts Loadout Bay from there alone can't
    // be put back; and one that tries it first, as after a switch back, starts the new one's then.
    [Fact]
    public async Task AVersionOfTheMenuFromBeforeSaysThatThePartitionIsGone()
    {
        var first = Bay.PathFiles[FreeHdBootCnf];
        await MovedAsync();
        _rig.Look.Ran(_rig.Key, await Opl.SwitchAsync(await Opl.PlanSwitchAsync("+OPL")));
        var back = Bay.PathFiles[FreeHdBootCnf];
        Assert.Equal([OplRunRig.Old + OplRunRig.BayPath, OplRunRig.New + OplRunRig.BayPath], Opl.Paths("Loadout Bay"));
        _rig.Look.Ran(_rig.Key, await Opl.SwitchAsync(await Opl.PlanSwitchAsync("+OPL2")));
        PowerOn();
        _rig.Clear();

        // While it is there, nothing is said, and either Loadout Bay a version tries first is there.
        var versions = await VersionsAsync();
        Assert.Equal(3, versions.Count);
        Assert.All(versions, version => Assert.Null(version.Note));
        Assert.True(versions.Single(version => Holds(version, back)).Enabled);
        Assert.True(versions.Single(version => Holds(version, first)).Enabled);

        Assert.Equal(CardNewsKind.Ok, (await Opl.RemoveOldAsync(await AskedAsync())).News.Kind);
        Bay.Commands.Clear();
        versions = await VersionsAsync();

        Assert.Single(Bay.Commands, command => command == BayWire.CommandPartList);
        var both = Assert.Single(versions, version => version.OnPs2);
        Assert.Equal((BeforeIt, true), (both.Note, both.Enabled));
        Assert.Contains(BeforeIt, SetupRestore.Question([.. both.Files.Keys], Opl.Setup!, menu: true, note: both.Note).Body, StringComparison.Ordinal);
        var alone = Assert.Single(versions, version => Holds(version, first));
        Assert.Equal((BeforeIt, false), (alone.Note, alone.Enabled));
        Assert.EndsWith(" · Loadout Bay could no longer be started", alone.Label, StringComparison.Ordinal);
        Assert.Equal(NotThereAnyMore, alone.Why);

        // Nor by a page that didn't know: the save looks at the disk itself.
        var now = Bay.PathFiles[FreeHdBootCnf];
        Assert.Equal((SaveOutcome.Refused, SetupSaver.NoWayLeft), await RestoreAsync(alone) is var refused ? (refused.Outcome, refused.Detail) : default);
        Assert.Equal(now, Bay.PathFiles[FreeHdBootCnf]);
        var switched = Assert.Single(versions, version => Holds(version, back));
        Assert.Equal((BeforeIt, true), (switched.Note, switched.Enabled));
        Assert.Equal(SaveOutcome.Saved, (await RestoreAsync(switched)).Outcome);
    }

    // However a line of it names the partition: also a program without a look, and what the partition's own header starts. A game's isn't in the list
    // the PS2 gives, and nothing says that it is gone.
    [Theory]
    [InlineData("$RUNKELF:hdd0:+OPL:pfs:/APPS/TOOL/tool.kelf", true)]
    [InlineData("hdd0:+OPL:PATINFO", true)]
    [InlineData("hdd0: +opl/APPS/TOOL/tool.elf", true)]
    [InlineData("hdd0:+OPL2:PATINFO", false)]
    [InlineData("mass:/+OPL/tool.elf", false)]
    [InlineData("hdd0:PP.SLUS-20312..GAME:PATINFO", false)]
    public async Task AVersionIsFromBeforeHoweverItNamesThePartition(string value, bool before)
    {
        await MovedAsync();
        Assert.Equal(CardNewsKind.Ok, (await Opl.RemoveOldAsync(await AskedAsync())).News.Kind);
        var read = await Opl.ReadAsync();
        using var bay = await Opl.Rig.ConnectAsync();

        var judged = await SetupRestore.LookedAtAsync(bay, read, [Latin1("LK_CROSS_E1 = " + value + "\r\n")], CancellationToken.None);

        Assert.Equal(before ? ["hdd0:+OPL"] : [], judged.Gone.Select(root => root.ToUpperInvariant().Replace("HDD0", "hdd0", StringComparison.Ordinal)));
    }

    private const string NotThereAnyMore = "Loadout Bay could no longer be started: this version starts it from +OPL, and it isn't there any more.";
    private const string OldBay = "hdd0:+OPL" + OplRunRig.BayPath;
    private const string OldBayFolder = "hdd0:+OPL/APPS/Loadout-Bay";

    // As the news after Finish promises: the menu from before the move starts the Loadout Bay in the partition OPL left, which is still there, asked for as the
    // versions are listed and once more right before the write.
    [Fact]
    public async Task TheMenuFromBeforeTheMoveGoesBackWhileItsLoadoutBayIsThere()
    {
        var first = Bay.PathFiles[FreeHdBootCnf];
        await MovedAsync();
        var asked = new List<string>();
        Opl.BeforePath = (command, path) => asked.AddRange(command == BayWire.CommandPathList && path == OldBayFolder ? [path] : Array.Empty<string>());

        var version = Assert.Single(await VersionsAsync());

        Assert.True(Holds(version, first));
        Assert.Equal((true, null, string.Empty), (version.Enabled, version.Note, version.Why));
        Assert.DoesNotContain("could no longer", version.Label, StringComparison.Ordinal);
        Assert.Single(asked);
        Assert.Equal(SaveOutcome.Saved, (await RestoreAsync(version)).Outcome);
        Assert.Equal(2, asked.Count);
        Assert.Equal(first, Bay.PathFiles[FreeHdBootCnf]);

        // The page's own read never takes that one for sure, so what the menu starts there can't go afterwards.
        await Opl.ReadAsync();
        Assert.False(BayWays.Sure(Opl.Setup!));
        Assert.True(BayWays.Removing(Opl.Setup!, [OldBayFolder]).Refused);
    }

    // It is there only as a file with bytes in it, by the very name the menu has, and seen: all else keeps the version off, with why. The write goes by its own look.
    [Theory]
    [InlineData("gone")]
    [InlineData("empty")]
    [InlineData("another case")]
    [InlineData("a folder")]
    [InlineData("can't be looked at")]
    [InlineData("a game installs")]
    public async Task AMenuWhoseLoadoutBayIsntThereStaysOff(string how)
    {
        await MovedAsync();
        var there = Assert.Single(await VersionsAsync());
        Assert.True(there.Enabled);
        var elf = Bay.PathFiles[OldBay];
        switch (how)
        {
            case "empty":
                Bay.PathFiles[OldBay] = [];
                break;
            case "can't be looked at":
                Bay.PathListStatus = path => path == OldBayFolder ? BayWire.StatusIo : 0;
                break;
            case "a game installs":
                Bay.PathListStatus = path => path == OldBayFolder ? BayWire.StatusBusy : 0;
                break;
            default:
                Bay.PathFiles.Remove(OldBay);
                if (how == "another case")
                {
                    Bay.WithFile("hdd0:+OPL/APPS/Loadout-Bay/LOADOUT-BAY.ELF", elf);
                }
                else if (how == "a folder")
                {
                    Bay.WithFile(OldBay + "/x.elf", elf);
                }

                break;
        }

        var version = Assert.Single(await VersionsAsync());

        var seen = how is not ("can't be looked at" or "a game installs");
        Assert.Equal((false, seen ? NotThereAnyMore : "Loadout Bay could no longer be started with this version."), (version.Enabled, version.Why));
        Assert.EndsWith(" · Loadout Bay could no longer be started", version.Label, StringComparison.Ordinal);
        var now = Bay.PathFiles[FreeHdBootCnf];
        var refused = await RestoreAsync(there);
        Assert.Equal((SaveOutcome.Refused, SetupSaver.NoWayLeft), (refused.Outcome, refused.Detail));
        Assert.Equal(now, Bay.PathFiles[FreeHdBootCnf]);
    }

    // Only a restore looks for it: an ordinary save of the very same menu is refused, and nothing is asked of the old partition for it.
    [Fact]
    public async Task AnOrdinarySaveNeverLooksAtTheOldCopy()
    {
        await MovedAsync();
        var version = Assert.Single(await VersionsAsync());
        var looks = 0;
        Opl.BeforePath = (command, path) => looks += command == BayWire.CommandPathList && path == OldBayFolder ? 1 : 0;

        var saved = await SaveAsync(version.Files, restore: false);

        Assert.Equal((SaveOutcome.Refused, SetupSaver.NoWayLeft, 0), (saved.Outcome, saved.Detail, looks));
        Assert.Equal((SaveOutcome.Saved, 1), ((await RestoreAsync(version)).Outcome, looks));
    }

    // A removal of the old partition that the hard disk took only a part of: its files are still read, and gone once Loadout Bay next starts.
    [Fact]
    public async Task OneInAPartitionWhoseRemovalStillWaitsIsNoWay()
    {
        await MovedAsync();
        var there = Assert.Single(await VersionsAsync());
        Assert.True(there.Enabled);
        Bay.DiskChangeWaits = true;
        Bay.DiskTakes = "+OPL";

        var version = Assert.Single(await VersionsAsync());

        Assert.True(Opl.Setup!.Info.DiskChangeHeld);
        Assert.Equal((false, "Loadout Bay could no longer be started with this version."), (version.Enabled, version.Why));
        var now = Bay.PathFiles[FreeHdBootCnf];
        var refused = await RestoreAsync(there);
        Assert.Equal((SaveOutcome.Refused, SetupSaver.NoWayLeft), (refused.Outcome, refused.Detail));
        Assert.Equal(now, Bay.PathFiles[FreeHdBootCnf]);
    }

    // Past the first 128 GiB a launcher with an old driver may not get to it, there or not: only one that was seen to.
    [Fact]
    public async Task OneInAPartitionTheLauncherMayNotReadIsNoWay()
    {
        await MovedAsync(started: null, past: true);
        _rig.Look.Ran(_rig.Key, await Opl.SwitchAsync(await Opl.PlanSwitchAsync("+OPL")));
        PowerOn();
        var read = await Opl.ReadAsync();
        Assert.Equal(("+OPL", "+OPL2"), (read.Info.OplPartition, Assert.Single(read.Info.OplLeft).Name));
        var only = Latin1(MenuText("Open PS2 Loader|" + OplRunRig.New + "/APPS/OPL/OPNPS2LD.ELF", "Loadout Bay|" + OplRunRig.New + OplRunRig.BayPath));
        using var bay = await Opl.Rig.ConnectAsync();

        var judged = await SetupRestore.LookedAtAsync(bay, read, [only], CancellationToken.None);

        Assert.Equal(["hdd0:+OPL2" + OplRunRig.BayPath], judged.Found);
        Assert.True(BayWays.Refuses(judged, new Dictionary<string, byte[]?> { [FreeHdBootCnf] = only }));
    }

    // Loadout Bay didn't say where on the disk the old partition is, so nobody knows whether the launcher reads it.
    [Fact]
    public async Task OneInAPartitionWhosePlaceIsntKnownIsNoWay()
    {
        await MovedAsync(started: null);
        PowerOn();
        var read = await Opl.ReadAsync();
        var left = Assert.Single(read.Info.OplLeft).Name;
        var only = Latin1(MenuText("Open PS2 Loader|hdd0:" + left + ":pfs:/APPS/OPL/OPNPS2LD.ELF", "Loadout Bay|hdd0:" + left + ":pfs:" + OplRunRig.BayPath));
        using var bay = await Opl.Rig.ConnectAsync();
        async Task<SetupSnapshot> Judged(SetupSnapshot setup) => await SetupRestore.LookedAtAsync(bay, setup, [only], CancellationToken.None);
        bool Refused(SetupSnapshot setup) => BayWays.Refuses(setup, new Dictionary<string, byte[]?> { [FreeHdBootCnf] = only });

        var known = await Judged(read);
        Assert.Equal(["hdd0:" + left + OplRunRig.BayPath], known.Found);
        Assert.False(Refused(known));

        var unknown = await Judged(read with { Info = read.Info with { OplAt = [.. read.Info.OplAt.Where(at => at.Name != left)] } });
        Assert.Empty(unknown.Found);
        Assert.True(Refused(unknown));
    }

    private static bool Holds(RestoreVersion version, byte[] content) => version.Files.Values.Single()!.AsSpan().SequenceEqual(content);

    private async Task<IReadOnlyList<RestoreVersion>> VersionsAsync()
    {
        await Opl.ReadAsync();
        using var bay = await Opl.Rig.ConnectAsync();
        var menu = StartupMenus.Of(Opl.Setup!).Menus.Single();
        return (await SetupRestore.VersionsAsync(bay, Opl.Setup!, menu.Paths, Opl.Store, SetupRestore.MenuReadable(menu), CancellationToken.None)).Versions;
    }

    private Task<SaveResult> RestoreAsync(RestoreVersion version) => SaveAsync(version.Files, restore: true);

    private Task<SaveResult> SaveAsync(IReadOnlyDictionary<string, byte[]?> files, bool restore) => SetupSaver.SaveAsync(
        Host, Opl.Setup!, new SaveRequest(files, NewCardFolder: false, Restore: restore), Opl.Store, Opl.CopiesRoot, Opl.Rig.Clock.GetUtcNow, Opl.Rig.Log, CancellationToken.None, Bay.Port, Opl.Rig.Copies);

    // The old partition's own row on the Files tab: on, or off with the line of its rule.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheFilesTabsMenuGoesByItsRule(bool proven)
    {
        await MovedAsync(started: proven ? BayStart.Launcher : null);
        await Opl.PlanRemoveOldAsync();
        using var bay = await Opl.Rig.ConnectAsync();
        var read = Opl.Setup!;
        var places = new PlacesRead(read.Host, read.Info.ConsoleKey, await bay.ListPartitionsAsync(), null, null, false, new Dictionary<string, BayPlaceSpace>(), DateTimeOffset.UnixEpoch);
        var row = Assert.Single(PlacesPane.Rows(places, Opl.Context, ownOpen: true), each => each.Partition?.Name == "+OPL");

        var items = PlaceMenu.OfRow(row, places, Opl.Context, busy: false);
        Assert.Equal([FileCommand.SwitchOpl, FileCommand.RemovePartition], items.Select(each => each.Command));
        var item = items[1];

        Assert.Equal((FileCommand.RemovePartition, proven), (item.Command, item.IsEnabled));
        Assert.Equal(proven, item.Reason is null);
        Assert.True(proven || item.Reason!.EndsWith("Loadout has to see that the PS2 starts without this partition.", StringComparison.Ordinal));
    }
}
