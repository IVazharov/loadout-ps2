using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Setup;
using static Loadout.Files.PartitionRig;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>Remove partition… (<see cref="PartitionRemoval"/>, <see cref="FilesRunner.RemovePartitionAsync"/>): nothing goes before its copy is whole.</summary>
public sealed partial class PartitionRemovalTests : IDisposable
{
    private const long Gb = 1L << 30;
    private const string LeaveOn = " Leave the PS2 on until it's done.";

    private readonly PartitionRig _rig = new();

    public void Dispose() => _rig.Dispose();

    private static BayPartition Part(string name, bool may = true, string reason = "") => new(name, true, 2048, 1, may, may, reason);

    private static SetupFile FreeHdBoot(params (string Name, string[] Paths)[] items) => FileOf(
        FreeHdBootCnf,
        "CNF_version = 1\r\nhacked_OSDSYS = 1\r\n" + string.Concat(items.Select((item, at) =>
            $"name_OSDSYS_ITEM_{at + 1} = {item.Name}\r\n" + string.Concat(item.Paths.Select((path, n) => $"path{n + 1}_OSDSYS_ITEM_{at + 1} = {path}\r\n")))));

    private static SetupSnapshot With(params SetupFile[] files) => Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), files);

    private void Uses(params (string Name, string[] Paths)[] items) => _rig.Setup = OnThePs2(With(FreeHdBoot(items)));

    // A read of the setup, and the PS2 as it was read: the last way to start Loadout Bay is asked for again.
    private SetupSnapshot OnThePs2(SetupSnapshot setup)
    {
        var key = _rig.Setup.Info.ConsoleKey;
        _rig.Bay.Holding(setup);
        if (setup.Info.BayPath is { } running && !_rig.Bay.PathFiles.ContainsKey(running))
        {
            _rig.Bay.WithFile(running, new byte[3000]);
        }

        return setup with { Host = _rig.Setup.Host, Info = setup.Info with { ConsoleKey = key } };
    }

    // ---- What stays ----

    [Theory]
    [InlineData("OPL keeps its apps here.", "OPL keeps its apps here.")]
    [InlineData("", "Loadout keeps this partition.")]
    public void WhatLoadoutBayKeepsIsOffWithItsReason(string reason, string off) => Assert.Equal(off, PartitionRemoval.Off(Part("+X", may: false, reason), Snapshot()));

    // Loadout Bay says why, and Loadout what to do about it, or that there is nothing to do.
    [Theory]
    [InlineData("Loadout couldn't read which partitions the PS2 needs, so it removes none.", " Connect again. If this stays, look at the Start-up menu tab.")]
    [InlineData("Loadout Bay can't tell which partition it was started from, so Loadout removes none.", " Start Loadout Bay from the PS2's menu, then connect.")]
    [InlineData(
        "Loadout Bay can't tell where it was started from, and a launcher starts a program from this partition, so Loadout keeps it.", " Start Loadout Bay from the PS2's menu, then connect.")]
    [InlineData(
        "Loadout Bay runs from this partition, so Loadout keeps it.", " To remove it, start Loadout Bay from another place, such as the USB stick, then connect.")]
    [InlineData("A launcher loads a driver from this partition when the PS2 starts, so Loadout keeps it.", " Everything works as it is.")]
    [InlineData("A launcher reads its settings from this partition, so Loadout keeps it.", " Everything works as it is.")]
    [InlineData("OPL and other programs keep settings in __common, so Loadout keeps it.", "")]
    public void EachOfLoadoutBaysReasonsSaysWhatToDo(string reason, string then)
    {
        Assert.Equal(reason + then, PartitionRemoval.Off(Part("+X", may: false, reason), Snapshot()));
        Assert.Contains("\"" + reason + "\"", GuardSource(), StringComparison.Ordinal);
    }

    private static string GuardSource()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir!.FullName, "Loadout.slnx")))
        {
            dir = dir.Parent;
        }

        return File.ReadAllText(Path.Combine(dir.FullName, "ps2", "src", "guard.c"));
    }

    // Loadout Bay gives one reason for a start-up file and for OPL's setting: where it is the setting, the same is said of it as everywhere.
    [Theory]
    [InlineData("opl_move=unread\nopl_setting=unread\n", "Loadout can't tell where OPL keeps its files. Switch the PS2 off and on, start Loadout Bay, then connect.")]
    [InlineData("opl_move=unread\nopl_setting=lost\n", "OPL's setting is lost. First choose the partition that has OPL's files.")]
    [InlineData("opl_move=none\nopl_setting=lost\n", "OPL's setting is lost. First choose the partition that has OPL's files.")]
    [InlineData("opl_move=unread\nopl_partition=\n", "OPL's setting on the hard disk isn't written as Loadout knows it, so Loadout leaves OPL's partitions as they are.")]
    [InlineData("opl_move=none\n", "Loadout couldn't read which partitions the PS2 needs, so it removes none. Connect again. If this stays, look at the Start-up menu tab.")]
    public void WhatLoadoutBayCouldntReadIsNamed(string lines, string off)
    {
        var setup = SetupScenes.Snapshot(SetupScenes.PlusOplInfo + lines) with { BayVersion = "0.12.0" };
        Assert.Equal(off, PartitionRemoval.Off(Part("+X", may: false, "Loadout couldn't read which partitions the PS2 needs, so it removes none."), setup, Disk("+OPL", "+OPL2", "+X")));
    }

    // A disk prepared on a PC can have a __common that was never formatted: OPL uses +OPL there, and no switch off and on helps. What names another
    // partition is the record, this PC's own note or the disk's list; a list that isn't at hand names none and rules none out.
    [Fact]
    public void WhereNothingNamesAnotherPartitionTheLineIsCalm()
    {
        const string Calm = "Loadout can't read __common, where OPL's setting would be, so it leaves the hard disk's partitions as they are. OPL works as before.";
        const string Alarm = "Loadout can't tell where OPL keeps its files. Switch the PS2 off and on, start Loadout Bay, then connect.";
        var setup = SetupScenes.Snapshot(SetupScenes.PlusOplInfo + "console_id=calm\nopl_move=unread\nopl_setting=unread\n") with { BayVersion = "0.12.0" };
        var part = Part("+X", may: false, "Loadout couldn't read which partitions the PS2 needs, so it removes none.");

        Assert.Equal(Calm, PartitionRemoval.Off(part, setup, Disk("+OPL", "+X")));
        Assert.Equal(Alarm, PartitionRemoval.Off(part, setup, Disk("+OPL", "+OPL2", "+X")));
        Assert.Equal(Alarm, PartitionRemoval.Off(part, setup));

        OplHold.Note(setup.Info.ConsoleKey!, "+X");
        Assert.Equal(Alarm, PartitionRemoval.Off(part, setup, Disk("+OPL", "+X")));
        OplHold.Note(setup.Info.ConsoleKey!, "+OPL");
        Assert.Equal(Calm, PartitionRemoval.Off(part, setup, Disk("+OPL", "+X")));
    }

    private static BayPartitions Disk(params string[] names) => new(0, 0, 0, false, 0, [], 0, [.. names.Select(name => Part(name))]);

    [Fact]
    public void OneWithoutANameIsOffWhateverItSays() => Assert.Equal("Loadout keeps this partition.", PartitionRemoval.Off(Part(string.Empty), Snapshot()));

    [Fact]
    public void AnyOtherCanBeRemoved() => Assert.Null(PartitionRemoval.Off(Part("+X"), Snapshot()));

    // By the PS2's start-up as read: Loadout Bay, started from +MEDIA, has no other way.
    [Fact]
    public void TheLastWayToStartLoadoutBayStays()
    {
        const string Bay = "hdd0:+MEDIA:pfs:/BAY/loadout-bay.elf";
        var setup = With(FreeHdBoot(("Loadout Bay", [Bay])));
        setup = setup with { Info = setup.Info with { BayPath = "hdd0:+MEDIA/BAY/loadout-bay.elf" } };
        Assert.Equal(
            "Loadout Bay could no longer be started: keep +MEDIA, or add Loadout Bay to a start-up menu first.", PartitionRemoval.Off(Part("+MEDIA"), setup));
        Assert.Null(PartitionRemoval.Off(Part("+X"), setup));
    }

    // Every row of the table comes with Loadout Bay's own reason, before anything is counted.
    [Theory]
    [InlineData("__net", "The PS2's own system keeps its data here.")]
    [InlineData("__common", "OPL and other programs keep settings in __common, so Loadout keeps it.")]
    [InlineData("+OPL", "OPL keeps its apps, artwork, game settings and memory cards in this partition, so Loadout keeps it.")]
    public async Task WhatIsKeptIsNeverCountedOrAskedAbout(string name, string off)
    {
        var plan = await _rig.PlanAsync(name);
        Assert.Equal((off, null, null), (plan.Off, plan.Question, plan.Refusal));
        Assert.DoesNotContain(_rig.Bay.PathRequests, request => request.Command is BayWire.CommandPathBrowse || (request.Command is BayWire.CommandPathTree && request.Path == "hdd0:" + name));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _rig.RemoveAsync(plan with { Answers = [DeleteWay.CopyFirst] }));
        Assert.Empty(_rig.Bay.PartitionsRemoved);
    }

    // ---- The menu items that go with it ----

    [Fact]
    public void AMenuItemThatStartsFromItIsNamed()
    {
        var setup = With(FreeHdBoot(
            ("wLaunchELF", ["hdd0:+MEDIA:pfs:/APPS/w.elf"]), ("Header", ["hdd0:+media:PATINFO"]), ("Other", ["hdd0:+MEDIA2:pfs:/x.elf"]),
            ("Two", ["mc0:/BOOT/a.elf", "hdd0:+MEDIA:pfs:/a.elf"]), ("Card", ["mc0:/BOOT/b.elf"]), ("Kelf", ["$RUNKELF:hdd0: +MEDIA:pfs:/k.kelf"])));

        Assert.Equal(
            [("Free HDBoot", "menu item wLaunchELF"), ("Free HDBoot", "menu item Header"), ("Free HDBoot", "menu item Two"), ("Free HDBoot", "menu item Kelf")],
            MenuTargets.ItemsStartingFrom(setup, "+MEDIA"));
        Assert.Equal(
            [
                "Free HDBoot's menu item wLaunchELF starts its program from +MEDIA, so it stops working.",
                "Free HDBoot's menu item Header starts its program from +MEDIA, so it stops working.",
                "Free HDBoot's menu item Two looks for its program in +MEDIA too, so it may stop working.",
                "And 1 more.",
            ],
            PartitionRemoval.Lines(Part("+MEDIA"), new FilesContext(setup, null, null)));
        Assert.Empty(PartitionRemoval.Lines(Part("+OTHER"), new FilesContext(setup, null, null)));
        Assert.Empty(PartitionRemoval.Lines(Part(string.Empty), new FilesContext(setup, null, null)));
    }

    [Fact]
    public void ThreeAreNamedWithoutACount()
    {
        var setup = With(FreeHdBoot([.. Enumerable.Range(0, 3).Select(i => ("I" + i, new[] { "hdd0:+MEDIA:pfs:/" + i + ".elf" }))]));
        Assert.Equal(3, PartitionRemoval.Lines(Part("+MEDIA"), new FilesContext(setup, null, null)).Count);
        setup = With(FreeHdBoot([.. Enumerable.Range(0, 5).Select(i => ("I" + i, new[] { "hdd0:+MEDIA:pfs:/" + i + ".elf" }))]));
        Assert.Equal("And 2 more.", PartitionRemoval.Lines(Part("+MEDIA"), new FilesContext(setup, null, null))[^1]);
    }

    [Fact]
    public void ButtonsThatStartFromItAreNamedToo()
    {
        var setup = With(FileOf(FreeHdBootCnf, "CNF_version = 1\r\nhacked_OSDSYS = 1\r\nLK_Auto_E1 = hdd0:+MEDIA:pfs:/a.elf\r\nLK_Cross_E1 = hdd0:+MEDIA:pfs:/b.elf\r\n"));
        Assert.Equal([("Free HDBoot", "entry for no button"), ("Free HDBoot", "Cross button")], MenuTargets.ItemsStartingFrom(setup, "+MEDIA"));
        setup = Snapshot(LaunchersInfo("0", "ps2bbl|mc0:/SYS-CONF/PS2BBL.INI"), FileOf("mc0:/SYS-CONF/PS2BBL.INI", "LK_AUTO_E1 = hdd0:+MEDIA:pfs:/a.elf\r\nLK_L1_E1 = hdd0:+MEDIA:pfs:/b.elf\r\n"));
        Assert.Equal([("PS2BBL", "entry for no button"), ("PS2BBL", "L1 button")], MenuTargets.ItemsStartingFrom(setup, "+MEDIA"));
    }

    // What Loadout Bay found a launcher to start, though no menu Loadout shows has it.
    [Fact]
    public void AFileOnlyLoadoutBayFoundIsNamedOnce()
    {
        var setup = With(FreeHdBoot(("w", ["hdd0:+MEDIA:pfs:/w.elf"])));
        setup = setup with { Info = setup.Info with { LaunchPaths = ["hdd0:+MEDIA/w.elf", "hdd0:+MEDIA/boot/z%26.elf", "hdd0:+OPL/x.elf", "hdd0:+MEDIA/boot/z%26.elf"] } };
        Assert.Equal(
            ["Free HDBoot's menu item w starts its program from +MEDIA, so it stops working.", "A launcher starts z&.elf from +MEDIA, so that stops working."],
            PartitionRemoval.Lines(Part("+MEDIA"), new FilesContext(setup, null, null)));
    }

    // ---- The question ----

    [Fact]
    public async Task TheQuestionSaysFirstThatEverythingGoes()
    {
        _rig.Scene();
        Uses(("w", ["hdd0:+OPL2:pfs:/APPS/x.elf"]));
        var plan = await _rig.AskedAsync();
        var question = plan.Question!;

        Assert.Equal("Remove +OPL2 and its 3 files?", question.Title);
        Assert.Equal("This deletes everything in the partition +OPL2 from the PS2: 3 files, 64 KB." + LeaveOn, question.Body);
        Assert.Equal((CardQuestionKind.Warn, true, true, "_Remove partition", "Cancel"), (question.Kind, question.CancelIsDefault, question.Destructive, question.Confirm, question.Cancel));
        Assert.Equal(["Copy its files to this PC first (64 KB, less than a minute)", "Remove it without a copy: its files are gone for good"], question.Choices);
        Assert.Equal([DeleteWay.CopyFirst, DeleteWay.WithoutCopy], plan.Answers);
        Assert.Equal(["Free HDBoot's menu item w starts its program from +OPL2, so it stops working."], question.Items);
        Assert.Equal("+OPL2", Path.GetFileName(plan.PcFolder));
        Assert.Equal("The copies go to " + FilesTexts.Shown(plan.PcFolder!) + ".", question.Note);
        var without = question.Show!(new FileAnswer(0, 1, string.Empty));
        Assert.Equal(("_Remove for good", string.Empty, true, true), (without.Confirm, without.Note, without.CanConfirm, without.CancelIsDefault));
        Assert.True(without.Destructive && question.Show(FileAnswer.Yes).Destructive);
        Assert.Equal((question.Note, true), (question.Show(FileAnswer.Yes).Note, question.Show(FileAnswer.Yes).CanConfirm));
        Assert.False(Directory.Exists(plan.PcFolder));
    }

    // With no start-up menu in sight nothing told that names it, and the memory card that starts the PS2 may be out: said where a program is in it.
    [Theory]
    [InlineData("APPS/x.ELF", false, true)]
    [InlineData("APPS/x.ELF", true, false)]
    [InlineData("music/x.adp", false, false)]
    public async Task WithNoStartUpMenuInSightTheCardsLookedAtAreNamed(string file, bool menu, bool said)
    {
        _rig.Rig.Put(Root + "/" + file, 900);
        _rig.Setup = OnThePs2(menu ? With(FreeHdBoot(("w", ["mass:/w.elf"]))) : Snapshot(LaunchersInfo("1")));

        var question = (await _rig.AskedAsync()).Question!;

        const string Said = "Loadout looked only at the memory cards that are in the PS2 now. If you also start the PS2 with another card, keep +OPL2.";
        Assert.Equal(said, question.Note.EndsWith(Said, StringComparison.Ordinal));
        Assert.Equal(said ? Said : string.Empty, question.Show!(new FileAnswer(0, 1, string.Empty)).Note);
    }

    [Theory]
    [InlineData(false, "Remove the empty partition +OPL2?", "")]
    [InlineData(true, "Remove the partition +OPL2?", " Only empty folders are in it.")]
    public async Task AnEmptyOneHasNothingToChoose(bool folder, string title, string more)
    {
        if (folder)
        {
            _rig.Rig.Folder(Root + "/APPS/sub");
        }

        var plan = await _rig.AskedAsync();
        Assert.Equal(
            (title, "The partition +OPL2 is deleted from the PS2, and its 2 GB become free." + more + LeaveOn, "_Remove partition"),
            (plan.Question!.Title, plan.Question.Body, plan.Question.Confirm));
        Assert.Empty(plan.Question.Choices);
        Assert.Equal([DeleteWay.WithoutCopy], plan.Answers);

        var result = await _rig.RemoveAsync(plan, DeleteWay.WithoutCopy);
        Assert.Equal((CardNewsKind.Ok, "+OPL2 is removed", "The hard disk has room for a new partition of up to 8 GB."), Said(result));
        Assert.False(_rig.IsListed());
        Assert.Empty(_rig.OnPc());
    }

    [Theory]
    [InlineData(false, FakePartitionKind.Files)]
    [InlineData(true, FakePartitionKind.Other)]
    public async Task OneThatCantBeOpenedSaysThatNobodyKnowsWhatGoes(bool opens, FakePartitionKind kind)
    {
        _rig.Bay.Partitions![5] = new(Name, 2048, kind);
        _rig.Opens(Name, opens);
        var plan = await _rig.AskedAsync();
        Assert.Equal(
            ("Remove +OPL2 without knowing what's in it?", "_Remove for good",
                "Loadout can't open it, so it can't copy anything from it first. If another program keeps files there, they're gone for good. Its 2 GB become free." + LeaveOn),
            (plan.Question!.Title, plan.Question.Confirm, plan.Question.Body));
        Assert.Equal([DeleteWay.WithoutCopy], plan.Answers);
        Assert.Equal(CardNewsKind.Ok, (await _rig.RemoveAsync(plan, DeleteWay.WithoutCopy)).News.Kind);
        Assert.False(_rig.IsListed());
    }

    // Its yes was to a partition nobody could look into: once it opens, there is something to tell.
    [Fact]
    public async Task OneThatOpensByThenStays()
    {
        _rig.Opens(Name, opens: false);
        var plan = await _rig.AskedAsync();
        _rig.Opens(Name);
        Assert.Equal((CardNewsKind.Warn, "+OPL2 changed since Loadout counted it", "Nothing was removed. Try again."), Said(await _rig.RemoveAsync(plan, DeleteWay.WithoutCopy)));
        Assert.True(_rig.IsListed());
    }

    [Theory]
    [InlineData("VMC/a.bin", ": the saves of 1 game.")]
    [InlineData("VMC/a.bin,vmc/b.BIN", ": the saves of 2 games.")]
    [InlineData("OPL/VMC/a.bin", ": the saves of 1 game.")]
    [InlineData("VMC/other", ".")]
    public async Task MemoryCardsAreAlwaysCopiedFirst(string files, string saves)
    {
        _rig.Scene();
        foreach (var file in files.Split(','))
        {
            _rig.Rig.Put(Root + "/" + file, 40);
        }

        var plan = await _rig.AskedAsync();
        Assert.Equal([DeleteWay.CopyFirst], plan.Answers);
        Assert.Empty(plan.Question!.Choices);
        Assert.Contains(" Its VMC folder holds OPL's memory cards" + saves + " Loadout copies them to this PC first." + LeaveOn, plan.Question.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnEmptyVmcFolderHoldsNoSaves()
    {
        _rig.Scene();
        _rig.Rig.Folder(Root + "/VMC");
        Assert.Equal(2, (await _rig.AskedAsync()).Answers.Count);
    }

    [Fact]
    public async Task ALongCopySaysItsTime()
    {
        _rig.Rig.PutSize(Root + "/VMC/a.bin", 400 << 20);
        Assert.Contains(" Loadout copies it to this PC first, which takes about 2", (await _rig.AskedAsync()).Question!.Body, StringComparison.Ordinal);
    }

    // ---- What no copy can have is always told ----

    private static string Bad(string folder) => Root + "/" + folder + (folder.Length == 0 ? string.Empty : "/") + new string('n', 250);

    [Theory]
    [InlineData(true, false, "Loadout can't copy Movies/film.mkv (4 GB or more) to this PC: it's gone for good.")]
    [InlineData(false, true, "Loadout can't copy 1 item with a name or path it can't use to this PC: it's gone for good. That item may be a save.")]
    [InlineData(true, true, "Loadout can't copy Movies/film.mkv (4 GB or more) or 1 item with a name or path it can't use to this PC: they're gone for good. That item may be a save.")]
    public async Task WhatCantBeCopiedIsNamedWhateverIsChosen(bool big, bool hidden, string told)
    {
        var files = _rig.Scene();
        if (big)
        {
            _rig.Rig.PutSize(Root + "/Movies/film.mkv", 5 * Gb);
        }

        if (hidden)
        {
            _rig.Bay.PathFiles[Bad("APPS")] = [1];
        }

        var plan = await _rig.AskedAsync();
        Assert.EndsWith(" " + told + LeaveOn, plan.Question!.Body, StringComparison.Ordinal);
        Assert.Equal(plan.Question.Body, plan.Question.Show!(new FileAnswer(0, 1, string.Empty)).Body);
        Assert.StartsWith(big ? "Copy its other 3 files to this PC first (" : "Copy its files to this PC first (", plan.Question.Choices[0], StringComparison.Ordinal);

        var result = await _rig.RemoveAsync(plan);
        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        Assert.StartsWith((big && hidden ? "2 items that couldn't be copied are gone." : "1 item that couldn't be copied is gone.") + " " + RoomNow + " Its other files are on this PC, in ", result.News.Detail, StringComparison.Ordinal);
        Assert.All(files, file => Assert.Equal(file.Value, Copied(result, file.Key)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhereNothingCanBeCopiedItIsForGood(bool big)
    {
        if (big)
        {
            _rig.Rig.PutSize(Root + "/film.mkv", 5 * Gb);
        }
        else
        {
            _rig.Bay.PathFiles[Bad(string.Empty)] = [1];
        }

        var plan = await _rig.AskedAsync();
        Assert.Equal((big ? "Remove +OPL2 and its 1 file for good?" : "Remove +OPL2 for good?", "_Remove for good"), (plan.Question!.Title, plan.Question.Confirm));
        Assert.Equal([DeleteWay.WithoutCopy], plan.Answers);
        Assert.Contains("gone for good.", plan.Question.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFolderNobodyCanLookIntoIsTold()
    {
        _rig.Scene();
        _rig.Bay.PathFolders.Add(Bad("APPS"));
        _rig.Bay.PathFiles[Bad("APPS") + "/x"] = [1];
        Assert.Contains(" Loadout can't look into a folder in it, which may hold OPL's memory cards.", (await _rig.AskedAsync()).Question!.Body, StringComparison.Ordinal);
    }

    // What isn't a memory card's may go with them, as told.
    [Fact]
    public async Task AFilmBesideTheMemoryCardsIsToldAndTheyAreCopied()
    {
        _rig.Rig.PutSize(Root + "/film.mkv", 5 * Gb);
        _rig.Rig.Put(Root + "/VMC/a.bin", 40);
        var plan = await _rig.AskedAsync();
        Assert.Equal([DeleteWay.CopyFirst], plan.Answers);
        Assert.Contains("Loadout can't copy film.mkv (4 GB or more) to this PC: it's gone for good.", plan.Question!.Body, StringComparison.Ordinal);
    }

    // ---- Room on this PC ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TooLittleRoomOnThisPcLeavesOnlyTheOtherChoice(bool saves)
    {
        _rig.Scene();
        if (saves)
        {
            _rig.Rig.Put(Root + "/VMC/a.bin", 40);
        }

        _rig.Rig.Free = 65_536;
        var plan = await _rig.PlanAsync();
        if (saves)
        {
            Assert.StartsWith("There isn't room on this PC's drive ", plan.Refusal!.News.Headline, StringComparison.Ordinal);
            Assert.EndsWith(" is free there. Nothing was removed. Make room there, or choose another files backups folder in Settings.", plan.Refusal.News.Detail, StringComparison.Ordinal);
            return;
        }

        Assert.True(plan.Question!.NoteWarns);
        Assert.False(plan.Question.Show!(FileAnswer.Yes).CanConfirm);
        Assert.True(plan.Question.Show(new FileAnswer(0, 1, string.Empty)).CanConfirm);
    }

    // ---- Plans that can't be made ----

    [Fact]
    public async Task OneThatIsGoneIsSaidToBe()
    {
        var plan = await _rig.PlanAsync("+GONE");
        Assert.Equal((CardNewsKind.Warn, "+GONE isn't on the hard disk any more", "Nothing was removed."), Said(plan.Refusal!));
        Assert.Same(plan.Refusal, await _rig.RemoveAsync(plan with { Answers = [DeleteWay.CopyFirst] }));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(6)]
    public async Task AListingThatFailsOnceIsAskedForAgain(int after)
    {
        _rig.Scene();
        _rig.Bay.FailListingAfter(after);
        var before = _rig.Rig.Connections;
        Assert.Equal("Remove +OPL2 and its 3 files?", (await _rig.AskedAsync()).Question!.Title);
        Assert.Equal(before + 2, _rig.Rig.Connections);
    }

    // A file that comes between the listings and the count.
    [Fact]
    public async Task ACountThatIsntOfWhatIsListedGivesNoQuestion()
    {
        _rig.Scene();
        _rig.Bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathTree)
            {
                _rig.Bay.PathFiles[Root + "/APPS/new"] = [1];
            }
        };
        Assert.Equal("+OPL2 changed since Loadout counted it", (await _rig.PlanAsync()).Refusal!.News.Headline);
    }

    [Fact]
    public async Task ACancelledCountRemovesNothing()
    {
        _rig.Scene();
        using var stop = new CancellationTokenSource();
        _rig.Bay.BeforePathRequest = (_, _) => stop.Cancel();
        Assert.Equal(FilesTexts.RemoveStoppedBefore, (await _rig.PlanAsync(ct: stop.Token)).Refusal!.News);
    }

    // ---- The remove, with a copy ----

    [Fact]
    public async Task ItsFilesAreOnThisPcWholeBeforeItGoes()
    {
        var files = _rig.Scene();
        var plan = await _rig.AskedAsync();
        var before = _rig.Rig.Connections;
        string[]? there = null;
        _rig.Bay.BeforeCommand = command => there = command == BayWire.CommandPartRemove ? _rig.OnPc() : there;

        var result = await _rig.RemoveAsync(plan);

        Assert.Equal([.. files.Keys.Select(path => "+OPL2/" + path).Order(StringComparer.Ordinal)], there!);
        Assert.Equal(before + 2, _rig.Rig.Connections);
        Assert.Equal([(1U, Name)], _rig.Bay.PartitionsRemoved);
        Assert.False(_rig.IsListed());
        Assert.Equal(
            (CardNewsKind.Ok, "+OPL2 is removed", "The hard disk has room for a new partition of up to 8 GB. Its files are on this PC, in " + InNews(result) + "."),
            Said(result));
        Assert.Equal(plan.PcFolder, result.ShowOnPc);
        Assert.True(result is { ReadAgain: true, DiskChanged: true, Restore: null, Opens: null });
        Assert.All(files, file => Assert.Equal(file.Value, Copied(result, file.Key)));
        Assert.True(Directory.Exists(Path.Combine(result.ShowOnPc!, "empty")));
        Assert.Empty(_rig.Rig.Store.Changes(_rig.Setup.Info.ConsoleKey!));

        // They are found as versions of their files, should the partition be there again.
        Assert.Single(_rig.Rig.Copies.Versions(Root + "/APPS/x.elf", _rig.Setup.Info.ConsoleKey, PlaceMark.None));
    }

    [Fact]
    public async Task ASecondOneThatDayGetsANumberTheQuestionNames()
    {
        _rig.Scene();
        await _rig.RemoveAsync(await _rig.AskedAsync());
        _rig.Bay.PartitionsRemoved.Clear();
        _rig.Bay.Partitions!.Add(new(Name, 2048));
        _rig.Bay.PathFolders.Add(Root);
        _rig.Opens(Name);
        _rig.Scene();
        var plan = await _rig.AskedAsync();
        Assert.EndsWith("+OPL2 (2)", plan.PcFolder, StringComparison.Ordinal);
        Assert.Equal(plan.PcFolder, (await _rig.RemoveAsync(plan)).ShowOnPc);
    }

    [Fact]
    public async Task WithoutACopyNothingIsKeptAndItSaysNothingOfOne()
    {
        _rig.Scene();
        var result = await _rig.RemoveAsync(await _rig.AskedAsync(), DeleteWay.WithoutCopy);
        Assert.Equal((CardNewsKind.Ok, "+OPL2 is removed", "The hard disk has room for a new partition of up to 8 GB."), Said(result));
        Assert.Empty(_rig.OnPc());
        Assert.Null(result.ShowOnPc);
        Assert.DoesNotContain(_rig.Bay.PathRequests, request => request.Command == BayWire.CommandPathRead);
    }

    [Theory]
    [InlineData("read")]
    [InlineData("short")]
    [InlineData("full")]
    [InlineData("lost")]
    [InlineData("cancel")]
    public async Task ACopyThatDoesntEndLeavesThePartition(string how)
    {
        _rig.Scene();
        var plan = await _rig.AskedAsync();
        using var stop = new CancellationTokenSource();
        switch (how)
        {
            case "read":
                _rig.Bay.FailReads(Root + "/APPS/x.elf", 100);
                break;
            case "short":
                _rig.Rig.PutSize(Root + "/APPS/x.elf", 5);
                _rig.Bay.PathFiles.Remove(Root + "/APPS/x.elf");
                break;
            case "full":
                _rig.Rig.ThroughKept = _ => new FullDrive();
                break;
            case "lost":
                _rig.Bay.HangUpOn = (BayWire.CommandPathRead, 2);
                _rig.Bay.Commands.Clear();
                break;
            default:
                _rig.Bay.BeforePathRequest = (command, _) =>
                {
                    if (command == BayWire.CommandPathRead)
                    {
                        stop.Cancel();
                    }
                };
                break;
        }

        var result = await _rig.RemoveAsync(plan, ct: stop.Token);

        Assert.Empty(_rig.Bay.PartitionsRemoved);
        Assert.True(_rig.IsListed());
        Assert.Empty(_rig.OnPc());
        Assert.Null(result.ShowOnPc);
        Assert.Contains("Nothing was removed", result.News.Headline + result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(
            how switch
            {
                "read" => (CardNewsKind.Error, "+OPL2 is still on the hard disk", "Loadout couldn't read APPS/x.elf to its end. Nothing was removed. Choose Remove partition… again: Loadout then asks about removing it without that file."),
                "short" => (CardNewsKind.Warn, "+OPL2 changed since Loadout counted it", "Nothing was removed. Try again."),
                "full" => (CardNewsKind.Error, result.News.Headline, "Loadout copies the partition's files to this PC first. Nothing was removed. Make room there, or choose another files backups folder in Settings."),
                "lost" => (CardNewsKind.Error, "+OPL2 is still on the hard disk", "The connection to Loadout Bay was lost while Loadout copied its files. Nothing was removed."),
                _ => (CardNewsKind.Warn, "Nothing was removed", "You stopped the copy to this PC before it finished. Everything is still on the PS2."),
            },
            Said(result));
    }

    // Lost while this PC makes a folder of the copy, writes a file of it or brings one to the disk: what is under way is waited for, and nothing stays.
    [Fact]
    public async Task AConnectionLostWhileAFolderIsMadeHereLeavesNothing()
    {
        for (var n = 1; ; n++)
        {
            using var rig = new PartitionRig();
            var files = rig.Scene();
            var plan = await rig.AskedAsync();
            var made = 0;
            rig.Rig.MakeKeptFolder = folder =>
            {
                if (++made == n)
                {
                    rig.Rig.LosesTheBay();
                }

                return PcFile.TryMakeFolder(folder);
            };

            var result = await rig.Rig.EndsAsync(rig.RemoveAsync(plan));

            if (made < n)
            {
                Assert.Equal((CardNewsKind.Ok, true), (result.News.Kind, n > 5));
                break;
            }

            AssertLostInTheCopy(rig, result, files);
        }
    }

    [Theory]
    [InlineData("write")]
    [InlineData("flush")]
    public async Task AConnectionLostWhileAFileIsKeptHereLeavesNothing(string at)
    {
        var files = _rig.Scene();
        var plan = await _rig.AskedAsync();
        _rig.Rig.LosesTheBayAt(at);

        AssertLostInTheCopy(_rig, await _rig.Rig.EndsAsync(_rig.RemoveAsync(plan)), files);
    }

    private static void AssertLostInTheCopy(PartitionRig rig, FilesResult result, Dictionary<string, byte[]> files)
    {
        Assert.Equal(
            (CardNewsKind.Error, "+OPL2 is still on the hard disk", "The connection to Loadout Bay was lost while Loadout copied its files. Nothing was removed."),
            Said(result));
        Assert.Empty(rig.Bay.PartitionsRemoved);
        Assert.All(files, file => Assert.Equal(file.Value, rig.Bay.PathFiles[Root + "/" + file.Key]));
        Assert.False(rig.Rig.EndedBeside, "The job ended while a step of it still went on.");
        Assert.Empty(rig.Rig.AllKept());
        Assert.Equal(0, rig.Rig.KeptRecords());
    }

    // ---- What changed since (W16), or while it was copied (W25) ----

    [Theory]
    [InlineData("new file")]
    [InlineData("bigger")]
    [InlineData("another size")]
    [InlineData("pieces")]
    [InlineData("gone")]
    [InlineData("swapped file")]
    [InlineData("new folder")]
    [InlineData("hidden")]
    public async Task WhatIsntAsTheQuestionSaidStays(string what)
    {
        _rig.Scene();
        var plan = await _rig.AskedAsync();
        var other = await _rig.AskedAsync();
        Change(what);
        foreach (var (each, way) in new[] { (plan, DeleteWay.WithoutCopy), (other, DeleteWay.CopyFirst) })
        {
            var result = await _rig.RemoveAsync(each, way);
            Assert.Equal((CardNewsKind.Warn, "+OPL2 changed since Loadout counted it", "Nothing was removed. Try again."), Said(result));
            Assert.True(result is { ReadAgain: true, DiskChanged: true });
        }

        Assert.Empty(_rig.Bay.PartitionsRemoved);
        Assert.Empty(_rig.OnPc());
    }

    private void Change(string what)
    {
        var at = _rig.Bay.Partitions!.FindIndex(each => each.Name == Name);
        switch (what)
        {
            case "new file":
                _rig.Bay.PathFiles[Root + "/APPS/sub/new"] = [1];
                break;
            case "bigger":
                _rig.Bay.PathFiles[Root + "/readme.txt"] = new byte[31];
                break;
            case "another size":
                _rig.Bay.Partitions[at] = new(Name, 4096);
                break;
            case "pieces":
                _rig.Bay.Partitions[at] = new(Name, 1024);
                _rig.Bay.Partitions.Add(new(Name, 1024, Sub: true));
                break;
            case "gone":
                _rig.Bay.Partitions.RemoveAt(at);
                break;
            case "swapped file":
                // As many files, folders and bytes.
                _rig.Bay.PathFiles.Remove(Root + "/readme.txt", out var bytes);
                _rig.Bay.PathFiles[Root + "/VMC.bin"] = bytes!;
                break;
            case "new folder":
                _rig.Bay.PathFolders.Add(Root + "/more");
                break;
            default:
                _rig.Bay.PathFiles[Bad("APPS")] = [1];
                break;
        }
    }

    // Between the copy and the remove, right before the remove's own look.
    [Theory]
    [InlineData("new file")]
    [InlineData("bigger")]
    [InlineData("pieces")]
    [InlineData("gone")]
    [InlineData("swapped file")]
    [InlineData("hidden")]
    public async Task WhatChangesWhileItIsCopiedStays(string what)
    {
        _rig.Scene();
        var plan = await _rig.AskedAsync();
        var lists = 0;
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandPartList && ++lists == 2)
            {
                Change(what);
            }
        };
        var result = await _rig.RemoveAsync(plan);
        Assert.Equal((CardNewsKind.Warn, "+OPL2 changed while Loadout copied it", "Nothing was removed. Try again."), Said(result));
        Assert.Empty(_rig.Bay.PartitionsRemoved);
        Assert.Empty(_rig.OnPc());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(6)]
    public async Task AListingThatFailsOnceRightBeforeItIsAskedForAgain(int after)
    {
        _rig.Scene();
        var plan = await _rig.AskedAsync();
        var lists = 0;
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandPartList && ++lists == 2)
            {
                _rig.Bay.FailListingAfter(after);
            }
        };
        Assert.Equal("+OPL2 is removed", (await _rig.RemoveAsync(plan)).News.Headline);
        Assert.Equal(3, _rig.OnPc().Length);
    }

    // One that fails again keeps it, and takes the copies back.
    [Theory]
    [InlineData("APPS")]
    [InlineData("")]
    public async Task AFolderThatFailsRightBeforeItLeavesIt(string folder)
    {
        _rig.Scene();
        var plan = await _rig.AskedAsync();
        var lists = 0;
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandPartList && ++lists == 2)
            {
                _rig.Unlisted(folder);
            }
        };
        var result = await _rig.RemoveAsync(plan);
        Assert.Equal((CardNewsKind.Error, "Nothing was removed"), (result.News.Kind, result.News.Headline));
        Assert.Empty(_rig.Bay.PartitionsRemoved);
        Assert.Empty(_rig.OnPc());
    }

    [Fact]
    public async Task ACopyThatChangedOnThisPcLeavesIt()
    {
        _rig.Scene();
        var plan = await _rig.AskedAsync();
        _rig.StillWhole = copy => !copy.Ps2Path.EndsWith("readme.txt", StringComparison.Ordinal);
        var result = await _rig.RemoveAsync(plan);
        Assert.Equal(
            (CardNewsKind.Error, "+OPL2 is still on the hard disk", "This PC's copy of readme.txt changed before it was deleted from the PS2. Nothing was removed."), Said(result));
        Assert.Empty(_rig.Bay.PartitionsRemoved);
    }

    // Every copy is read again on the remove's own connection, before the last look at the partition.
    [Fact]
    public async Task TheLastLookComesAfterTheCopiesWereRead()
    {
        _rig.Scene();
        var plan = await _rig.AskedAsync();
        List<string> order = [];
        _rig.StillWhole = copy =>
        {
            order.Add("copy");
            return PcCopies.StillWhole(copy);
        };
        _rig.Bay.BeforeCommand = command =>
        {
            if (command is BayWire.CommandPartList or BayWire.CommandPathTree or BayWire.CommandPartRemove)
            {
                order.Add(command switch { BayWire.CommandPartList => "list", BayWire.CommandPathTree => "count", _ => "remove" });
            }
        };
        await _rig.RemoveAsync(plan);
        Assert.Equal(["list", "count", "copy", "copy", "copy", "list", "count", "remove", "list"], order.Where((step, i) => i == 0 || step != "count" || order[i - 1] != "count"));
    }

    // Once the change is about to begin no copy may be taken back, and where that can't be noted it doesn't begin.
    [Fact]
    public async Task CopiesThatCantBeMarkedLeaveThePartition()
    {
        _rig.Scene();
        var plan = await _rig.AskedAsync();
        var lists = 0;
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandPartList && ++lists == 2)
            {
                var kept = _rig.Rig.Store.Batch(_rig.Rig.Store.Copies(Root, _rig.Setup.Info.ConsoleKey!, null, null)[0].Batch)!;
                _rig.Rig.Store.Remove(kept.Files.Select(file => file.Id), []);
            }
        };
        var result = await _rig.RemoveAsync(plan);
        Assert.Equal((CardNewsKind.Error, "+OPL2 is still on the hard disk"), (result.News.Kind, result.News.Headline));
        Assert.Empty(_rig.Bay.PartitionsRemoved);
    }

    // ---- Refused, failed, or not known ----

    [Fact]
    public async Task WhatLoadoutBayKeepsByThenIsSaidWithItsReason()
    {
        _rig.Scene();
        var plan = await _rig.AskedAsync();
        _rig.Bay.PartitionVerdicts = _ => new(BayPathClass.Never, "A launcher reads its settings from this partition, so Loadout keeps it.");
        Assert.Equal(
            (CardNewsKind.Error, "Loadout Bay keeps +OPL2", "A launcher reads its settings from this partition, so Loadout keeps it. Everything works as it is. Nothing was changed."),
            Said(await _rig.RemoveAsync(plan)));
        Assert.Empty(_rig.Bay.PartitionsRemoved);
        Assert.Empty(_rig.OnPc());
    }

    // Refused by the remove itself: the copies are there by then, and stay.
    [Fact]
    public async Task ARefusedRemoveSaysWhereTheCopiesAre()
    {
        _rig.Scene();
        var plan = await _rig.AskedAsync();
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandPartRemove)
            {
                _rig.Bay.PartitionVerdicts = _ => new(BayPathClass.Never, "No.");
            }
        };
        var result = await _rig.RemoveAsync(plan);
        Assert.Equal(
            (CardNewsKind.Error, "Loadout Bay keeps +OPL2", "No. Nothing was changed. The copies of its files are on this PC, in " + InNews(result) + "."), Said(result));
        Assert.Equal(3, _rig.OnPc().Length);
    }

    [Theory]
    [InlineData(BayPartitionListState.Whole, true, "The hard disk didn't take the change, so the partition +OPL2 wasn't removed whole. The disk may be failing.")]
    [InlineData(BayPartitionListState.Repairable, false, "The hard disk gave an error. The hard disk's list of games needs a repair. Connect again to see what's there.")]
    [InlineData(BayPartitionListState.Broken, false, "The hard disk gave an error. Loadout can't use the hard disk's list of games. Connect again to see what's there.")]
    public async Task ADiskErrorAsksWhatTheListIsFirst(BayPartitionListState state, bool known, string detail)
    {
        var plan = await _rig.AskedAsync();
        _rig.Bay.PartRemoveStatus = BayWire.StatusIo;
        _rig.Bay.BeforeCommand = command => _rig.Bay.PartitionListState = command == BayWire.CommandPartRepair ? state : BayPartitionListState.Whole;
        Assert.Equal(
            known ? (CardNewsKind.Error, "+OPL2 wasn't removed whole", detail) : (CardNewsKind.Warn, "Loadout doesn't know whether +OPL2 was removed", detail),
            Said(await _rig.RemoveAsync(plan, DeleteWay.WithoutCopy)));
        Assert.True(_rig.IsListed());
    }

    // It may go yet, whether it is in the list or not: neither is told, and nothing looks.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARemoveTheDiskTookOnlyAPartOfMayStillGo(bool listed)
    {
        var plan = await _rig.AskedAsync();
        _rig.Bay.PartRemoveStatus = BayWire.StatusChangeHeld;
        _rig.Bay.Commands.Clear();
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandPartRemove && !listed)
            {
                _rig.Bay.PartRemoveStatus = 0;
                _rig.Bay.DiskChangeWaits = true;
                _rig.Bay.Partitions!.RemoveAll(each => each.Name == Name);
            }
        };

        var result = await _rig.RemoveAsync(plan, DeleteWay.WithoutCopy);

        Assert.Equal(
            (CardNewsKind.Warn, "+OPL2 isn't removed yet",
                "The hard disk didn't finish a change, so the partition +OPL2 isn't removed yet. It may still go when Loadout Bay next starts: put nothing in it. The disk may be failing."),
            Said(result));
        Assert.DoesNotContain(BayWire.CommandPartRepair, _rig.Bay.Commands);
    }

    // One of several pieces: its first is cut off, the rest is there.
    [Fact]
    public async Task ARemoveThatStoppedHalfWaySaysToRemoveItAgain()
    {
        _rig.Scene();
        var plan = await _rig.AskedAsync();
        _rig.Bay.PartRemoveStatus = BayWire.StatusIo;
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandPartRepair)
            {
                _rig.Opens(Name, opens: false);
            }
        };
        var result = await _rig.RemoveAsync(plan);
        Assert.Equal("Removing +OPL2 didn't finish", result.News.Headline);
        Assert.StartsWith("It is still on the hard disk, but it can't be opened any more. Remove it again. The copies of its files are on this PC, in ", result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(3, _rig.OnPc().Length);
    }

    // One that didn't open before says nothing of how far a remove came.
    [Fact]
    public async Task OneThatNeverOpenedIsOnlySaidNotToBeRemoved()
    {
        _rig.Opens(Name, opens: false);
        var plan = await _rig.AskedAsync();
        _rig.Bay.PartRemoveStatus = BayWire.StatusIo;
        Assert.Equal(
            (CardNewsKind.Error, "+OPL2 wasn't removed whole", "The hard disk didn't take the change, so the partition +OPL2 wasn't removed whole. The disk may be failing."),
            Said(await _rig.RemoveAsync(plan, DeleteWay.WithoutCopy)));
    }

    [Fact]
    public async Task AnErrorAfterItWasGoneIsARemove()
    {
        var plan = await _rig.AskedAsync();
        _rig.Bay.PartRemoveStatus = BayWire.StatusIo;
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandPartRepair)
            {
                _rig.Bay.Partitions!.RemoveAll(each => each.Name == Name);
            }
        };
        Assert.Equal((CardNewsKind.Ok, "+OPL2 is removed"), (await _rig.RemoveAsync(plan, DeleteWay.WithoutCopy)) is var result ? (result.News.Kind, result.News.Headline) : default);
    }

    // With the look after the error lost too, nothing is claimed of it.
    [Fact]
    public async Task ALookLostAfterADiskErrorClaimsNothing()
    {
        var plan = await _rig.AskedAsync();
        _rig.Bay.Commands.Clear();
        _rig.Bay.PartRemoveStatus = BayWire.StatusIo;
        var removing = false;
        _rig.Bay.BeforeCommand = command =>
        {
            removing |= command == BayWire.CommandPartRemove;
            _rig.Bay.PartListStatus = removing ? BayWire.StatusIo : 0;
        };
        Assert.Equal(
            (CardNewsKind.Warn, "Loadout doesn't know whether +OPL2 was removed",
                "The hard disk gave an error, and Loadout couldn't look at it after that. Connect again to see what's there."),
            Said(await _rig.RemoveAsync(plan, DeleteWay.WithoutCopy)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARemoveWhoseAnswerNeverCameKeepsTheCopies(bool done)
    {
        _rig.Scene();
        var plan = await _rig.AskedAsync();
        if (done)
        {
            _rig.Bay.CutAfterSteps(1);
        }
        else
        {
            _rig.Bay.Commands.Clear();
            _rig.Bay.HangUpOn = (BayWire.CommandPartRemove, 1);
        }

        var result = await _rig.RemoveAsync(plan);
        Assert.Equal(
            (CardNewsKind.Warn, "Loadout doesn't know whether +OPL2 was removed",
                "The connection to Loadout Bay was lost. Connect again to see what's there. The copies of its files are on this PC, in " + InNews(result) + "."),
            Said(result));
        Assert.Equal(done, !_rig.IsListed());
        Assert.Equal(3, _rig.OnPc().Length);
    }

    [Fact]
    public async Task ACancelIsNotHeardOnceTheRemoveIsAskedFor()
    {
        _rig.Scene();
        var plan = await _rig.AskedAsync();
        using var stop = new CancellationTokenSource();
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandPartRemove)
            {
                stop.Cancel();
            }
        };
        Assert.Equal("+OPL2 is removed", (await _rig.RemoveAsync(plan, ct: stop.Token)).News.Headline);
    }

    [Fact]
    public async Task ACancelAtTheLastLookRemovesNothing()
    {
        _rig.Scene();
        var plan = await _rig.AskedAsync();
        using var stop = new CancellationTokenSource();
        var lists = 0;
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandPartList && ++lists == 2)
            {
                stop.Cancel();
            }
        };
        Assert.Equal(FilesTexts.RemoveStoppedBefore, (await _rig.RemoveAsync(plan, ct: stop.Token)).News);
        Assert.Empty(_rig.Bay.PartitionsRemoved);
        Assert.Empty(_rig.OnPc());
    }

    [Fact]
    public async Task NothingIsRemovedOnAnotherPs2()
    {
        _rig.Scene();
        var plan = await _rig.AskedAsync();
        _rig.Bay.ConsoleInfo = _rig.Bay.ConsoleInfo.Replace("0123456789ABCDEF", "FEDCBA9876543210", StringComparison.Ordinal);
        foreach (var way in plan.Answers)
        {
            Assert.Equal((CardNewsKind.Warn, Ps2Texts.AnswersAt(_rig.Setup.Host), "Nothing was changed. Connect again to see what's there."), Said(await _rig.RemoveAsync(plan, way)));
        }

        Assert.Equal(Ps2Texts.AnswersAt(_rig.Setup.Host), (await _rig.PlanAsync()).Refusal!.News.Headline);
        Assert.Empty(_rig.Bay.PartitionsRemoved);
    }

    // What was noted of it goes with it: another partition of that name later has none of it.
    [Fact]
    public async Task ItsOpenChangesAndLeftPartsAreForgotten()
    {
        var key = _rig.Setup.Info.ConsoleKey!;
        FilesRecord Open(string path) => _rig.Rig.Records.Open(
            new FilesRecord(0, key, FilesChange.Write, path, null, null, null, 100, null, null, null, _rig.Rig.Clock.GetUtcNow(), PlaceMark.None));
        foreach (var root in new[] { Root, "hdd0:+MEDIA" })
        {
            Open(root + "/open");
            var left = Open(root + "/film");
            _rig.Rig.Copies.KeepAsLeft(left, 100);
            _rig.Rig.Records.Close(left);
        }

        await _rig.RemoveAsync(await _rig.AskedAsync(), DeleteWay.WithoutCopy);

        Assert.Equal(["hdd0:+MEDIA/open"], _rig.Rig.Store.Changes(key).Select(record => record.Ps2Path));
        Assert.Equal(["hdd0:+MEDIA/film"], _rig.Rig.Store.Left(key).Select(left => left.Ps2Path));
    }

    // ---- Anything, cut anywhere ----

    public static TheoryData<int> Seeds() => [.. Enumerable.Range(1600, 60)];

    /// <summary>
    /// A partition of anything, removed with something going wrong at a random command: it is gone only with every file it had whole on
    /// this PC, but those the question named, or by the choice without a copy; and the news never say what isn't so.
    /// </summary>
    [Theory]
    [MemberData(nameof(Seeds))]
    public async Task NothingIsEverLostUntold(int seed)
    {
        var random = new Random(seed);
        string[] folders = ["", "A/", "A/B/", "VMC/", "OPL/VMC/"];
        for (var i = random.Next(0, 7); i > 0; i--)
        {
            _rig.Rig.Put(Root + "/" + folders[random.Next(folders.Length)] + "f" + i + (random.Next(2) == 0 ? ".bin" : ""), random.Next(3) == 0 ? 0 : random.Next(90_000), i);
        }

        if (random.Next(4) == 0)
        {
            _rig.Rig.PutSize(Root + "/A/big", 5 * Gb);
        }

        if (random.Next(4) == 0)
        {
            _rig.Bay.PathFiles[Bad(random.Next(2) == 0 ? "A" : string.Empty)] = [1];
            _rig.Rig.Folder(Root + "/A");
        }

        var plan = await _rig.PlanAsync();
        if (plan.Question is null)
        {
            Assert.NotNull(plan.Off ?? plan.Refusal?.News.Headline);
            return;
        }

        var had = _rig.Bay.PathFiles.Where(file => file.Key.StartsWith(Root + "/", StringComparison.Ordinal) && BayWire.IsPath(file.Key)).ToDictionary();
        var lossy = _rig.Bay.PathSizes.Count > 0 || _rig.Bay.PathFiles.Keys.Any(path => !BayWire.IsPath(path));
        var way = plan.Answers[random.Next(plan.Answers.Count)];
        using var stop = new CancellationTokenSource();
        var (at, what, count) = (random.Next(1, 45), random.Next(6), 0);
        byte[]? came = null;
        _rig.Bay.Commands.Clear();
        if (what == 0)
        {
            _rig.Bay.CutAfterSteps(1);
        }

        _rig.Bay.BeforeCommand = command =>
        {
            if (++count != at)
            {
                return;
            }

            switch (what)
            {
                case 1:
                    stop.Cancel();
                    break;
                case 2:
                    _rig.Bay.HangUpOn = (command, _rig.Bay.Commands.Count(each => each == command));
                    break;
                case 3:
                    _rig.Bay.FailListingAfter(random.Next(1, 5));
                    break;
                case 4 when command == BayWire.CommandPathRead:
                    came = [9, 9];
                    _rig.Bay.PathFiles[Root + "/came"] = came;
                    break;
                case 5:
                    _rig.Bay.PartRemoveStatus = BayWire.StatusIo;
                    break;
            }
        };

        var result = await _rig.RemoveAsync(plan, way, stop.Token);
        _rig.Bay.BeforeCommand = null;

        var gone = !_rig.IsListed();
        Assert.Equal(gone, !_rig.Bay.PartitionsRemoved.IsEmpty && result.News.Kind != CardNewsKind.Error);
        Assert.True(gone || result.News.Kind != CardNewsKind.Ok, result.News.ToString());
        Assert.True(result.News.Kind != CardNewsKind.Warn || !gone || result.News.Headline.StartsWith("Loadout doesn't know", StringComparison.Ordinal));
        if (!gone)
        {
            Assert.All(had, file => Assert.Equal(file.Value, _rig.Bay.PathFiles[file.Key]));
            return;
        }

        Assert.Null(came);
        if (way == DeleteWay.CopyFirst)
        {
            Assert.All(had, file => Assert.Equal(file.Value, Copied(result, file.Key[(Root.Length + 1)..])));
        }
        else
        {
            Assert.DoesNotContain(had.Keys, path => SavesRule.Holds(new Place(PlaceKind.Partition, Name), path[(Root.Length + 1)..], null));
        }

        Assert.Equal(lossy, plan.Question.Body.Contains("Loadout can't copy", StringComparison.Ordinal));
    }

    private sealed class FullDrive : MemoryStream
    {
        public override void Write(ReadOnlySpan<byte> buffer) => throw new IOException("Full.", unchecked((int)0x80070070));

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
    }

    // ---- A partition OPL left ----

    // Those named +GONE… aren't on the disk any more; whole is what opl_whole tells.
    private static FilesContext AfterAMove(string move, string opl, params string[] left) => AfterAMove(move, opl, null, left);

    private static FilesContext AfterAMove(string move, string opl, string? whole, string[] left) => new(
        With(FreeHdBoot(("w", ["hdd0:+OPL:pfs:/w.elf"]))) is var setup
            ? setup with
            {
                Info = setup.Info with
                {
                    OplPartition = opl,
                    OplMove = OplMoveRecord.Parse(move),
                    OplLeft = [.. left.Select(name => new OplLeft(name, null))],
                    OplWhole = whole,
                    OplAt = [.. left.Append(opl).Where(name => !name.StartsWith("+GONE", StringComparison.Ordinal)).Select((name, at) => new Bay.OplPlace(name, at * 1000, (at * 1000) + 1000))],
                },
            }
            : setup,
        null, null);

    [Theory]
    [InlineData("+OPL", "ended|move|+OPL|+OPL2|1024||done|0|0|0|a1", "+OPL2", "OPL used +OPL until it moved to +OPL2. Without +OPL, OPL can't be switched back.", "+OPL")]
    [InlineData("+OPL2", "ended|switch|+OPL2|+OPL|0||done|0|0|0|a1", "+OPL", "OPL used +OPL2 until it moved to +OPL. Without +OPL2, OPL can't be switched back.", "+OPL2")]
    [InlineData("+OPL2", "ended|move|+OPL2|+OPL3|1024||done|0|0|0|a1", "+OPL3", "OPL used +OPL2 until it moved to +OPL3. Without +OPL2, OPL can't be switched back.", "+OPL2", "+OPL")]
    [InlineData("+OPL", "ended|move|+OPL2|+OPL3|1024||cancelled|0|0|1|a1", "+OPL2", "OPL used +OPL until it moved to +OPL2. Without +OPL, OPL can't be switched back.", "+OPL")]
    [InlineData("+OPL", "elsewhere|move|+OPL|+OPL2|1024||done|0|0|0|a1", "+X", "OPL used +OPL until it moved to +OPL2. Without +OPL, OPL can't be switched back.", "+OPL")]
    [InlineData("+OPL", "ended|move|+OPL|+OPL2|1024||done|0|0|0|a1", "+OPL2", "OPL used +OPL until it moved to +OPL2. Without +OPL, OPL can't be switched back.", "+OPL2", "+OPL")]
    [InlineData("+OPL", "ended|move|+GONE|+OPL3|1024||done|0|0|0|a1", "+OPL3", "OPL used +OPL until it moved to +GONE. Without +OPL, OPL can't be switched back.", "+GONE", "+OPL")]
    [InlineData("+OPL", "ended|move|+GONE2|+OPL3|1024||done|0|0|0|a1", "+OPL3", "OPL used +OPL until it moved to +GONE. Without +OPL, OPL can't be switched back.", "+GONE2", "+GONE", "+OPL")]
    [InlineData("+OPL", "ended|switch|+OPL2|+OPL|0||cancelled|0|0|0|a1", "+OPL2", "OPL used +OPL until it moved to +OPL2. Without +OPL, OPL can't be switched back.", "+OPL")]
    public void TheOneOplLeftLastSaysWhatGoesWithIt(string name, string move, string opl, string line, params string[] left) =>
        Assert.Equal(line, PartitionRemoval.Lines(Part(name), AfterAMove(move, opl, left))[0]);

    // A word of a later Loadout Bay's about the setting takes nothing from the record, which was read whole.
    [Fact]
    public void AWordThisLoadoutDoesntKnowAboutTheSettingLeavesTheRecordsLine()
    {
        var context = AfterAMove("ended|move|+OPL|+OPL2|1024||done|0|0|0|a1", "+OPL2", "+OPL");
        context = context with { Setup = context.Setup with { Info = context.Setup.Info with { OplSetting = OplSetting.Unknown } } };
        Assert.Equal("OPL used +OPL until it moved to +OPL2. Without +OPL, OPL can't be switched back.", PartitionRemoval.Lines(Part("+OPL"), context)[0]);
    }

    // One a settle kept: its copy was whole, and OPL may have used it before it lost its setting.
    [Fact]
    public void OneOplMayHaveUsedSaysThat() => Assert.Equal(
        "OPL may have used +OPL2 for a while, so saves may be in it.",
        PartitionRemoval.Lines(Part("+OPL2"), AfterAMove("ended|move|+OPL|+OPL2|1024||cancelled|11|0|2|a1", "+OPL", "+OPL2"))[0]);

    // Only what the record says was kept: one it calls gone or unfinished is told by OPL's list of those it left.
    [Theory]
    [InlineData("cancelled|0|0|0")]
    [InlineData("failed|2|-5|1")]
    public void OneThatWasntKeptIsntToldAsThat(string end) => Assert.Equal(
        "OPL used +OPL2 until it moved to +OPL. Without +OPL2, OPL can't be switched back.",
        PartitionRemoval.Lines(Part("+OPL2"), AfterAMove("ended|move|+OPL|+OPL2|1024||" + end + "|a1", "+OPL", "+OPL2"))[0]);

    // OPL went back to +OPL by itself, as its setting was lost: what was saved since the move is in the partition Loadout offers to
    // switch to.
    [Fact]
    public void OneOplWentBackFromSaysThatToo()
    {
        var context = AfterAMove("elsewhere|move|+OPL|+OPL2|1024||done|0|0|0|a1", "+OPL", "+OPL2", ["+OPL"]);
        Assert.Equal("OPL may have used +OPL2 for a while, so saves may be in it.", Assert.Single(PartitionRemoval.Lines(Part("+OPL2"), context)));
        Assert.DoesNotContain(PartitionRemoval.Lines(Part("+OPL"), context), line => line.StartsWith("OPL ", StringComparison.Ordinal));
        Assert.Empty(PartitionRemoval.Lines(Part("+MEDIA"), context));
    }

    [Theory]
    [InlineData("+OPL", "ended|move|+OPL2|+OPL3|1024||done|0|0|0|a1", "+OPL3", "+OPL2", "+OPL")]
    [InlineData("+MEDIA", "ended|move|+OPL|+OPL2|1024||done|0|0|0|a1", "+OPL2", "+OPL")]
    [InlineData("+OPL", "elsewhere|move|+OPL|+OPL2|1024||done|0|0|0|a1", "+OPL", "+OPL")]
    [InlineData("+OPL", "unread", "+OPL2")]
    [InlineData("+OPL", "none", "+OPL2")]

    // A record of a later Loadout's, which this one can't read, names no partition to say it of.
    [InlineData("+OPL", "paused|move|+OPL|+OPL2|1024||done|0|0|0|a1", "+OPL2", "+OPL")]
    public void AnyOtherSaysNothingOfOpl(string name, string move, string opl, params string[] left) =>
        Assert.DoesNotContain(PartitionRemoval.Lines(Part(name), AfterAMove(move, opl, left)), line => line.StartsWith("OPL ", StringComparison.Ordinal));

    [Fact]
    public void TheMenuItemsFollowItAndAreCountedWithoutIt()
    {
        var context = AfterAMove("ended|move|+OPL|+OPL2|1024||done|0|0|0|a1", "+OPL2", "+OPL");
        Assert.Equal(["Free HDBoot's menu item w starts its program from +OPL, so it stops working."], PartitionRemoval.Lines(Part("+OPL"), context).Skip(1));

        context = context with
        {
            Setup = With(FreeHdBoot([.. Enumerable.Range(0, 5).Select(i => ("I" + i, new[] { "hdd0:+OPL:pfs:/" + i + ".elf" }))])) with { Info = context.Setup.Info },
        };
        var lines = PartitionRemoval.Lines(Part("+OPL"), context);
        Assert.Equal((5, "And 2 more."), (lines.Count, lines[^1]));
        Assert.StartsWith("OPL used +OPL until", lines[0], StringComparison.Ordinal);
    }
}
