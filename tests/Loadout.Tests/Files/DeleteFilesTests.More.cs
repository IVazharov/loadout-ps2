using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>Delete… and its Restore: names left out of the listings first of all.</summary>
public sealed partial class DeleteFilesTests
{
    // Names no path can carry, which a folder's listing only counts: on the hard disk and the stick, and on a card.
    private const string Odd = "Film ";
    private const string OddOnCard = "Film?";
    private const string OneOdd = "This folder can't be deleted here: Loadout can't copy 1 item in it to this PC first, as its name or path is one it can't use.";

    private static string OddOf(string root) => root == Card ? OddOnCard : Odd;

    // ---- Names left out ----

    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    [InlineData(Card)]
    public async Task AFolderWithAnUnfinishedCopyAndANameLeftOutStays(string root)
    {
        Ready(root);
        Put(root + "X/b.part");
        Put(root + "X/" + OddOf(root));

        Assert.Equal(OneOdd, (await PlanAsync(root, string.Empty, "X")).Off);
    }

    // On the stick a path of some 41 Cyrillic letters is over 255 bytes once escaped.
    [Fact]
    public async Task ANameTooLongForAPathIsLeftOutToo()
    {
        Put(Stick + "X/b.part");
        var film = Put(Stick + "X/" + string.Concat(Enumerable.Repeat("%D0%96", 42)));

        var plan = await PlanAsync(Stick, string.Empty, "X");

        Assert.Equal(OneOdd, plan.Off);
        Assert.Contains(film, _rig.Bay.PathFiles.Values);
    }

    [Theory]
    [InlineData("X", "X/Film ", OneOdd)]
    [InlineData("X", "X/Film /a", "This folder can't be deleted here: Loadout can't copy 2 items in it to this PC first, as their names or paths are ones it can't use.")]
    [InlineData("VMC", "VMC/Game .bin ", OneOdd)]
    [InlineData("OPL", "OPL/VMC/Game .bin ", OneOdd)]
    public async Task WhatHasANameLeftOutStaysBelowTheLimit(string name, string odd, string says)
    {
        Folder(Disk + odd[..odd.LastIndexOf('/')]);
        Put(Disk + odd);
        Assert.Equal(says, (await PlanAsync(Disk, string.Empty, name)).Off);

        Put(Disk + name + "/b.bin.part");
        Assert.Equal(says, (await PlanAsync(Disk, string.Empty, name)).Off);
    }

    // From the limit on it goes only without a copy, and the question says what of it isn't listed.
    [Fact]
    public async Task FromTheLimitOnANameLeftOutIsToldAndGoesOnlyWithoutACopy()
    {
        _rig.PutSize(Disk + "Movies/film.mkv", 2L << 30);
        Put(Disk + "Movies/" + Odd);

        var plan = await AskedAsync(Disk, string.Empty, "Movies");

        Assert.Equal([DeleteWay.WithoutCopy], plan.Answers);
        Assert.Equal("Loadout can't copy 1 item in it to this PC first, as its name or path is one it can't use, so nothing brings it back. That item may be a save.", plan.Question!.Body);
        Assert.Equal(["Movies · a folder, 2 GB in 1 file, and 1 item Loadout can't read"], plan.Question.Items);
        Assert.Equal(("Delete Movies for good?", "_Delete for good"), (plan.Question.Title, plan.Question.Confirm));
        Assert.Equal((CardQuestionKind.Warn, true), (plan.Question.Kind, plan.Question.Destructive));
        Assert.Equal((CardNewsKind.Ok, "Deleted Movies from +OPL", "It's gone from the PS2."), Said(await DeleteAsync(plan)));
    }

    [Fact]
    public async Task ANameLeftOutBesideABigFileIsToldToo()
    {
        _rig.PutSize(Disk + "Movies/film.mkv", 5L << 30);
        Put(Disk + "Movies/" + Odd);

        Assert.Equal(
            "Loadout can't copy all of it to this PC first, as Movies/film.mkv is 4 GB or more and 1 item has a name or path it can't use, so nothing brings it back. That item may be a save.",
            (await AskedAsync(Disk, string.Empty, "Movies")).Question!.Body);

        Put(Disk + "Movies/2" + Odd);
        Assert.EndsWith(
            " and 2 items have names or paths it can't use, so nothing brings it back. Some of those items may be saves.",
            (await AskedAsync(Disk, string.Empty, "Movies")).Question!.Body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("old", "old/VMC/Game .bin ")]
    [InlineData("old", "old/deep/vmc/Game .bin ")]
    public async Task AVmcFolderThatMayHideACardStaysFromTheLimitOnToo(string name, string odd)
    {
        _rig.PutSize(Disk + "old/film.mkv", 2L << 30);
        Put(Disk + odd);

        Assert.Equal(OneOdd, (await PlanAsync(Disk, string.Empty, name)).Off);

        // Shown from inside the VMC folder, too, where every file may be a card's.
        var folder = odd[..odd.LastIndexOf('/')];
        _rig.PutSize(Disk + folder + "/sub/film.mkv", 2L << 30);
        Put(Disk + folder + "/sub/" + Odd);
        Assert.Equal(OneOdd[..^1] + ", and sub/film.mkv may hold saves.", (await PlanAsync(Disk, folder, "sub")).Off);
    }

    // A name left out that comes while the rest is copied, or while the question waits: only the count right before the delete tells.
    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    [InlineData(Card)]
    public async Task ANameLeftOutThatCameSinceStopsIt(string root)
    {
        var files = Scene(root);
        var plan = await AskedAsync(root, string.Empty, "CFG");
        var odd = root + "CFG/" + OddOf(root);
        _whole = copy =>
        {
            files[odd] = Put(odd, 10, 9);
            return PcCopies.StillWhole(copy);
        };

        var result = await DeleteAsync(plan);

        AssertNothingDeleted(result, files);
        Assert.Equal("CFG changed while Loadout copied it", result.News.Headline);
    }

    [Fact]
    public async Task WithoutACopyANameLeftOutThatCameSinceStopsItToo()
    {
        _rig.PutSize(Disk + "Movies/film.mkv", 2L << 30);
        var plan = await AskedAsync(Disk, string.Empty, "Movies");
        Put(Disk + "Movies/" + Odd);

        Assert.Equal("Movies changed since Loadout read it", (await DeleteAsync(plan, choice: 1)).News.Headline);
        Assert.Equal(0, Deletes());
    }

    // A file of 4 GiB or more that comes while the rest is copied.
    [Fact]
    public async Task ABigFileThatCameSinceStopsIt()
    {
        var files = Scene(Disk);
        var plan = await AskedAsync(Disk, string.Empty, "CFG");
        _whole = copy =>
        {
            _rig.PutSize(Disk + "CFG/film.mkv", 5L << 30);
            return PcCopies.StillWhole(copy);
        };

        AssertNothingDeleted(await DeleteAsync(plan), files);
        Assert.Contains(Disk + "CFG/film.mkv", _rig.Bay.PathSizes.Keys);
    }

    // The older .bak that goes for a file, its path too long for a listing, is told where one may be there.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ABakWithAPathTooLongIsTold(bool there)
    {
        var name = "x" + new string('y', 252 - Disk.Length - 1);
        Put(Disk + name);
        Asks(Disk + name);
        if (there)
        {
            Put(Disk + name + ".bak");
        }

        var items = (await AskedAsync(Disk, string.Empty, name)).Question!.Items;

        Assert.Equal(there ? 1 : 0, items.Count(item => item == "If there is an older " + name + ".bak, it goes without a copy: " + name + " takes its place"));
    }

    // And one that came while the question waited stops the delete.
    [Fact]
    public async Task ABakWithAPathTooLongThatCameSinceStays()
    {
        var name = "x" + new string('y', 252 - Disk.Length - 1);
        Put(Disk + name);
        Asks(Disk + name);
        var plan = await AskedAsync(Disk, string.Empty, name);
        var bak = Put(Disk + name + ".bak", 5, 5);

        Assert.Equal("+OPL changed since Loadout read it", (await DeleteAsync(plan)).News.Headline);
        Assert.Equal(bak, OnPs2(Disk + name + ".bak"));
        Assert.Equal(0, Deletes());
    }

    // ---- The delete's own time ----

    [Theory]
    [InlineData(Stick, 950, false)]
    [InlineData(Stick, 1000, true)]
    [InlineData(Disk, 1000, false)]
    [InlineData(Card, 1000, false)]
    public async Task FromTwoMinutesOnTheQuestionSaysHowLongTheDeleteTakes(string root, int files, bool says)
    {
        Ready(root);
        for (var i = 0; i < files; i++)
        {
            Put(root + "X/" + i, 1, i);
        }

        Assert.Equal(says, (await AskedAsync(root, string.Empty, "X")).Question!.Body.Contains("Deleting it takes about 2 minutes.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WithoutACopyTheQuestionSaysHowLongTheDeleteTakesToo()
    {
        for (var i = 0; i < 1000; i++)
        {
            Put(Stick + "X/" + i + ".part", 1, i);
            Sending(Stick + "X/" + i);
        }

        Assert.Equal("These are only unfinished copies, so Loadout keeps no copy of them. Deleting it takes about 2 minutes.", (await AskedAsync(Stick, string.Empty, "X")).Question!.Body);

        _rig.PutSize(Stick + "X/film.mkv", 5L << 30);
        Assert.EndsWith(" is 4 GB or more, so nothing brings it back. Deleting it takes about 2 minutes.", (await AskedAsync(Stick, string.Empty, "X")).Question!.Body, StringComparison.Ordinal);
    }

    // With the choice, the copy's time tells the delete's too: 2,400 files at 0.25 s, then at 0.125 s.
    [Fact]
    public async Task WithTheChoiceBothTimesAreTold()
    {
        for (var i = 0; i < 2400; i++)
        {
            Put(Stick + "X/" + i, 1, i);
        }

        var question = (await AskedAsync(Stick, string.Empty, "X")).Question!;

        Assert.EndsWith(". Choose whether Loadout keeps a copy on this PC first. Deleting it takes about 5 minutes.", question.Body, StringComparison.Ordinal);
        Assert.Contains("about 15 minutes)", question.Choices[0], StringComparison.Ordinal);
    }

    // ---- The last way ----

    [Fact]
    public async Task ItSaysWhyLoadoutBaysTitleMatters()
    {
        _setup = _rig.Bay.Holding(Snapshot(
            LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, MenuText("Loadout Bay|hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf"))) with
        {
            Apps = [BayInApps()],
        });
        Put(Disk + "APPS/Loadout-Bay/loadout-bay.elf");
        Put(Disk + "APPS/Loadout-Bay/title.cfg");
        Put(Disk + "APPS/Loadout-Bay/other");
        const string Title = "Keep title.cfg: OPL's Apps tab finds Loadout Bay by this file.";

        Assert.Equal(Title, (await PlanAsync(Disk, "APPS/Loadout-Bay", "title.cfg")).Off);
        Assert.Equal(Title, (await PlanAsync(Disk, "APPS/Loadout-Bay", "title.cfg", "other")).Off);
        Assert.Equal(FilesTexts.LastWay, (await PlanAsync(Disk, "APPS/Loadout-Bay", "title.cfg", "loadout-bay.elf")).Off);
        Assert.Equal(FilesTexts.LastWay, (await PlanAsync(Disk, "APPS", "Loadout-Bay")).Off);
    }

    // With all of them gone Loadout Bay starts, by a path the launcher only then gets to; but not with the copy gone alone. So
    // the copy goes last, whatever its name.
    [Theory]
    [InlineData("a", "other")]
    [InlineData("z", "other")]
    public async Task ADeleteThatStopsAfterAnyItemLeavesAWayToo(string copy, string before)
    {
        _rig.Put("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf");
        _setup = _rig.Bay.Holding(Snapshot(
            LaunchersInfo("1", "fmcb|" + FreeHdBootCnf) + "bay=" + Disk + "APPS/" + copy + "/bay.elf\n",
            FileOf(FreeHdBootCnf, "CNF_version = 1\r\nhacked_OSDSYS = 1\r\nname_OSDSYS_ITEM_1 = One\r\npath1_OSDSYS_ITEM_1 = hdd0:+OPL:pfs:/APPS/" + copy + "/bay.elf\r\n"
                + "name_OSDSYS_ITEM_2 = Two\r\npath1_OSDSYS_ITEM_2 = hdd0:+OPL:pfs:/APPS/" + before + "/x.elf\r\n"
                + "path2_OSDSYS_ITEM_2 = hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf\r\n")) with
        {
            Apps = [BayInApps(), AppInApps(copy, "Copy", "bay.elf"), AppInApps(before, "Other", "x.elf")],
        });
        Put(Disk + "APPS/" + copy + "/bay.elf");
        Put(Disk + "APPS/" + before + "/x.elf");

        var plan = await PlanAsync(Disk, "APPS", copy, before);
        Assert.Null(plan.Off);
        Assert.Equal([before, copy], plan.Items.Select(item => item.Name));
        Assert.Equal(FilesTexts.LastWay, (await PlanAsync(Disk, "APPS", copy)).Off);
        Assert.Equal(CardNewsKind.Ok, (await DeleteAsync(plan)).News.Kind);
    }

    // ---- What a delete that failed says ----

    [Theory]
    [InlineData(false, BayWire.StatusIo, true)]
    [InlineData(false, BayWire.StatusIo, false)]
    [InlineData(true, BayWire.StatusIo, true)]
    [InlineData(true, BayWire.StatusIo, false)]
    [InlineData(true, BayWire.StatusNoDevice, true)]
    public async Task ADeleteThatFailedIsOnlySaidToHaveDeletedNothingWhereAllIsThere(bool folder, int status, bool lost)
    {
        Put(Stick + "X/a", 10, 1);
        Put(Stick + "X/b", 10, 2);
        var plan = await AskedAsync(Stick, folder ? string.Empty : "X", folder ? "X" : "a");
        _rig.Bay.DeleteFailureTells = true;
        _rig.Bay.PathDeleteStatus = _ =>
        {
            if (lost)
            {
                _rig.Bay.PathFiles.Remove(Stick + "X/a");
            }

            // With the stick out nothing more is counted.
            _rig.Bay.PathTreeStatus = _ => status == BayWire.StatusNoDevice ? status : 0;
            return status;
        };

        var result = await DeleteAsync(plan);

        var name = folder ? "X" : "a";
        Assert.Equal(lost ? 1 : 0, Open.Count);
        Assert.Equal(lost, result.News.Detail.Contains("Loadout doesn't know how much of " + name + " was deleted.", StringComparison.Ordinal));
        Assert.Equal(lost, result.News.Detail.Contains("Its copy is on this PC, in ", StringComparison.Ordinal));
        Assert.Equal(!lost, result.News.Detail.Contains("Nothing was deleted.", StringComparison.Ordinal));
        Assert.Equal(lost, result.Restore is not null);
    }

    // A file kept as its .bak keeps the count as it was: the names tell.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFailedDeleteOfAFolderThatKeepsAFileLooksAtTheNames(bool renamed)
    {
        Put(Disk + "X/x.elf");
        Put(Disk + "X/b", 5);
        Asks(Disk + "X/x.elf");
        var plan = await AskedAsync(Disk, string.Empty, "X");
        _rig.Bay.DeleteFailureTells = true;
        _rig.Bay.PathDeleteStatus = _ =>
        {
            if (renamed && _rig.Bay.PathFiles.Remove(Disk + "X/x.elf", out var bytes))
            {
                _rig.Bay.PathFiles[Disk + "X/x.elf.bak"] = bytes;
            }

            return BayWire.StatusIo;
        };

        var result = await DeleteAsync(plan);

        Assert.Equal(renamed ? 1 : 0, Open.Count);
        Assert.Contains(renamed ? "Loadout doesn't know how much of X was deleted." : "Nothing was deleted.", result.News.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TwoNamesOfOneFileOnTheStickAreNoInstall()
    {
        var files = Scene(Stick);
        var plan = await AskedAsync(Stick, string.Empty, "CFG");
        _rig.Bay.PathDeleteStatus = _ => BayWire.StatusBusy;

        var result = await DeleteAsync(plan);

        Assert.Equal((CardNewsKind.Error, "Loadout Bay couldn't delete CFG", FilesTexts.TwoNamesToDelete + " Nothing was deleted."), Said(result));
        Assert.All(files, file => Assert.Equal(file.Value, OnPs2(file.Key)));
    }

    [Fact]
    public async Task AFolderThatKeepsAFileStaysAndEveryBakInItIsCounted()
    {
        Put(Disk + "X/x.elf", 10, 1);
        Put(Disk + "X/x.elf.bak", 10, 2);
        Put(Disk + "X/sub/old.BAK", 10, 3);
        Put(Disk + "X/b", 10, 4);
        Asks(Disk + "X/x.elf");

        var result = await DeleteAsync(Disk, "X");

        Assert.Equal(["X/sub/old.BAK", "X/x.elf.bak"], _rig.Bay.PathFiles.Keys.Select(path => path[Disk.Length..]).Order(StringComparer.Ordinal));
        Assert.Equal(
            (CardNewsKind.Ok, "Deleted the files in X", "Its copy is on this PC, in " + DayFolder(Disk) + ". X stays on the PS2, with 2 .bak files in it."), Said(result));

        // Beside another item, and a file kept by itself.
        Put(Disk + "a");
        Put(Disk + "X/x.elf", 10, 1);
        Assert.Equal(
            (CardNewsKind.Ok, "Deleted 2 items from +OPL", "Their copies are on this PC, in " + DayFolder(Disk) + ". X stays on the PS2, with 2 .bak files in it."),
            Said(await DeleteAsync(Disk, "a", "X")));
    }

    [Fact]
    public async Task WithoutACopyAFolderThatStaysIsNotSaidToBeGone()
    {
        _rig.PutSize(Disk + "X/film.mkv", 2L << 30);
        Put(Disk + "X/x.elf");
        Asks(Disk + "X/x.elf");

        Assert.Equal(
            (CardNewsKind.Ok, "Deleted the files in X", "X stays on the PS2, with 1 .bak file in it."),
            Said(await DeleteAsync(await AskedAsync(Disk, string.Empty, "X"), choice: 1)));
    }

    // ---- The question's words about the copy ----

    [Fact]
    public async Task AnOlderBakThatIsSelectedTooIsCopiedAndNotSaidToGoWithoutOne()
    {
        Put(Disk + "x.elf");
        Put(Disk + "x.elf.bak");
        Asks(Disk + "x.elf");
        const string Without = "The older x.elf.bak goes without a copy: x.elf takes its place";

        Assert.Contains(Without, (await AskedAsync(Disk, string.Empty, "x.elf")).Question!.Items);
        Assert.DoesNotContain((await AskedAsync(Disk, string.Empty, "x.elf", "x.elf.bak")).Question!.Items, item => item.StartsWith("Deletes ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task APs2WithoutAnIdHasNoRestoreAndTheQuestionPromisesNone()
    {
        Assert.Contains(" Put it back, beside the result, ", (await AskedAsync(Disk, string.Empty, PutA())).Question!.Body, StringComparison.Ordinal);
        _rig.Bay.ConsoleInfo = _rig.Bay.ConsoleInfo.Replace("console_id=0123456789ABCDEF\n", string.Empty, StringComparison.Ordinal);
        _setup = Snapshot(_rig.Bay.ConsoleInfo);
        var plan = await AskedAsync(Disk, string.Empty, "a");
        var result = await DeleteAsync(plan);

        Assert.DoesNotContain("Restore", plan.Question!.Body, StringComparison.Ordinal);
        Assert.Equal((CardNewsKind.Ok, null), (result.News.Kind, result.Restore));
        Assert.NotNull(result.ShowOnPc);

        string PutA()
        {
            Put(Disk + "a");
            return "a";
        }
    }

    // ---- The connection ----

    // This PC is slow to read a copy once more, right before the delete.
    [Fact]
    public async Task ACopyThatIsSlowToReadKeepsTheConnection()
    {
        Put(Disk + "a");
        var plan = await AskedAsync(Disk, string.Empty, "a");
        using var goes = new ManualResetEventSlim();
        var (hellos, reading) = (0, false);
        _whole = _ =>
        {
            reading = true;
            return goes.Wait(TimeSpan.FromSeconds(20));
        };
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandHello && Volatile.Read(ref reading) && ++hellos == 3)
            {
                goes.Set();
            }
        };

        var deleting = DeleteAsync(plan);
        while (!deleting.IsCompleted)
        {
            _rig.Clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(20);
        }

        Assert.Equal(CardNewsKind.Ok, (await deleting).News.Kind);
        Assert.Equal(3, hellos);
        Assert.Null(OnPs2(Disk + "a"));
    }

    // ---- Restore ----

    [Fact]
    public async Task RestoreOffersOnlyWhatTheDeleteTook()
    {
        var a = Put(Disk + "a", 10, 1);
        var b = Put(Disk + "D/b", 10, 2);
        var plan = await AskedAsync(Disk, string.Empty, "a", "D");
        plan = plan with { Items = [.. plan.Items.OrderBy(item => item.IsFolder ? 1 : 0)] };
        _rig.Bay.PathDeleteStatus = path => path == Disk + "D" ? BayWire.StatusBusy : 0;
        var deleted = await DeleteAsync(plan);
        Assert.Equal("1 of 2 items was deleted. Files can be deleted when it's done. Its copy is on this PC, in " + DayFolder(Disk) + ".", deleted.News.Detail);
        var newer = Put(Disk + "D/b", 12, 3);

        var restore = await RestorePlanAsync(deleted.Restore!);
        Assert.Null(restore.Question);
        await RestoreAsync(restore);

        Assert.Equal(a, OnPs2(Disk + "a"));
        Assert.Equal(newer, OnPs2(Disk + "D/b"));
        Assert.Null(OnPs2(Disk + "D/b.bak"));

        // Its copy stays on this PC, and is one of the file's versions.
        Assert.True(IsKeptHere(b));
        Assert.Contains(_rig.Copies.Versions(Disk + "D/b", Key, PlaceMark.None), copy => copy.Size == 10);
    }

    [Fact]
    public async Task RestoreIsRefusedWhereAnotherPs2Answers()
    {
        Scene(Disk);
        var deleted = await DeleteAsync(Disk, "CFG");
        _rig.Bay.ConsoleInfo = _rig.Bay.ConsoleInfo.Replace("0123456789ABCDEF", "FEDCBA9876543210", StringComparison.Ordinal);

        Assert.Equal("These files are from another PS2. Their copies stay on this PC, in " + DayFolder(Disk) + ".", (await RestorePlanAsync(deleted.Restore!)).Refusal?.News.Detail);
    }

    [Fact]
    public async Task RestoreAsksAndTellsInItsOwnWords()
    {
        Put(Disk + "a", 10, 1);
        Put(Disk + "b", 10, 2);
        var deleted = await DeleteAsync(Disk, "a", "b");
        Put(Disk + "a", 12, 3);

        var plan = await RestorePlanAsync(deleted.Restore!);

        Assert.Equal(("Put 2 items back?", "_Put them back"), (plan.Question!.Title, plan.Question.Confirm));
        Assert.Equal("_Put them back", plan.Question.Show!(FileAnswer.Yes).Confirm);
        _rig.Bay.HangUpOn = (BayWire.CommandPathWrite, _rig.Bay.Commands.Count(each => each == BayWire.CommandPathWrite) + 1);
        var result = await RestoreAsync(plan);
        Assert.Equal("The restore stopped: the connection to Loadout Bay was lost", result.News.Headline);
        Assert.DoesNotContain("copied", result.News.Detail, StringComparison.Ordinal);
    }

    // The PS2 can't make this name itself.
    [Fact]
    public async Task ANameThePs2CantMakeIsShownAsRenamedInARestore()
    {
        var bytes = Put(Disk + "CFG/a%5B1%5D.cfg");
        var deleted = await DeleteAsync(Disk, "CFG");

        var plan = await RestorePlanAsync(deleted.Restore!);

        var file = Assert.Single(plan.Files);
        var name = file.Inner[(file.Inner.LastIndexOf('/') + 1)..];
        Assert.True(BayWire.IsPathName(name));
        Assert.Equal(["Renamed: CFG\\a[1].cfg → " + name], plan.Question!.Items);
        await RestoreAsync(plan);
        Assert.Equal(bytes, OnPs2(Disk + "CFG/" + name));
    }

    // ---- Random mixes with names left out ----

    // Whatever is selected and whatever stops it: a file no copy can be made of goes only where the question said that it isn't
    // copied, and never one that may be a memory card; every other file gone is whole on this PC or was said to go without one.
    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    [InlineData(Card)]
    public async Task ANameLeftOutNeverGoesUntold(string root)
    {
        var (off, went) = (0, 0);
        for (var seed = 1; seed <= 60; seed++)
        {
            using var test = new DeleteFilesTests();
            switch (await test.RandomOddMixAsync(root, seed))
            {
                case true:
                    went++;
                    break;
                case false:
                    off++;
                    break;
            }
        }

        // Both happen: some are off, and off the cards some go.
        Assert.True(off > 5 && (root == Card || went > 5), off + " off, " + went + " gone");
    }

    // False for a delete that is off, true for one that took a file, null for another.
    private async Task<bool?> RandomOddMixAsync(string root, int seed)
    {
        var random = new Random((seed * 2003) + root.Length);
        Ready(root);
        var files = new Dictionary<string, byte[]>();
        var odd = new HashSet<string>();
        var tops = new List<string>();
        for (var i = random.Next(1, 4); i > 0; i--)
        {
            var top = "D" + i;
            tops.Add(top);
            Folder(root + top);
            var deep = random.Next(3) switch { 0 => "/VMC", 1 => "/sub", _ => string.Empty };
            string[] names = ["b.part", "Game.bin", "x", OddOf(root), "Card.bin" + (root == Card ? "?" : " ")];
            foreach (var name in names.Where(_ => random.Next(3) == 0))
            {
                var path = root + top + deep + "/" + name;
                files[path] = Put(path, random.Next(0, 40), random.Next());
                if (name[^1] is ' ' or '?')
                {
                    odd.Add(path);
                }
            }

            if (root != Card && random.Next(3) == 0)
            {
                _rig.PutSize(root + top + "/film.mkv", random.Next(2) == 0 ? 2L << 30 : 5L << 30);
            }
        }

        string[] selected = [.. tops.Where(_ => random.Next(3) != 0)];
        selected = selected.Length == 0 ? [tops[0]] : selected;
        bool Selected(string path) => selected.Any(name => path.StartsWith(root + name + "/", StringComparison.Ordinal));
        var oddThere = odd.Where(Selected).ToList();
        var plan = await PlanAsync(root, string.Empty, selected);
        var where = root + " seed " + seed + ": " + plan.Off + plan.Question?.Body;
        Assert.True(plan.Refusal is null, where);
        if (plan.Question is null)
        {
            Assert.True(oddThere.Count == 0 || plan.Off!.Contains("can't copy", StringComparison.Ordinal), where);
            return false;
        }

        if (oddThere.Count > 0)
        {
            Assert.True(plan.Answers is [DeleteWay.WithoutCopy], where);
            Assert.True(plan.Question.Destructive && plan.Question.Body.Contains(oddThere.Count + (oddThere.Count == 1 ? " item " : " items "), StringComparison.Ordinal), where);
            Assert.True(!oddThere.Exists(path => path.Contains("/VMC/", StringComparison.Ordinal)), where);
        }

        // The films are only sizes, whose bytes no test copies.
        var way = plan.Answers.Count - 1;
        var without = plan.Answers[way] == DeleteWay.WithoutCopy;
        if (!without && _rig.Bay.PathSizes.Keys.Any(Selected))
        {
            return null;
        }

        using var cancel = new CancellationTokenSource();
        var (what, at, seen) = (random.Next(4), random.Next(1, 25), 0);
        string? came = null;
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command is BayWire.CommandPathDelete or BayWire.CommandPathTree && _rig.Bay.PathRequests[^2].Command == BayWire.CommandPathTree && seen + 1 == at)
            {
                at++;
            }

            if (++seen != at)
            {
                return;
            }

            if (what == 1)
            {
                cancel.Cancel();
            }
            else if (what == 2)
            {
                _rig.Bay.HangUpOn = (command, _rig.Bay.Commands.Count(each => each == command));
            }
            else if (what == 3 && FolderIsThere(root + selected[0]))
            {
                came = root + selected[0] + "/new" + (root == Card ? "?" : " ");
                Put(came);
            }
        };

        var result = await DeleteAsync(plan, way, cancel.Token);

        where += " / " + what + " / " + result.News.Headline + " / " + result.News.Detail;
        var gone = files.Where(file => OnPs2(file.Key) is null).ToList();
        Assert.True(gone.TrueForAll(file => Selected(file.Key)), where);
        Assert.True(came is null || OnPs2(came) is not null, where);
        var parts = plan.Question.Body.Contains("only unfinished cop", StringComparison.Ordinal) || plan.Question.Body.StartsWith("This is only an unfinished copy", StringComparison.Ordinal);
        Assert.True(gone.TrueForAll(file => parts ? file.Key.EndsWith(".part", StringComparison.Ordinal) : without || IsKeptHere(file.Value)), where);
        return gone.Count > 0 ? true : null;
    }

    // ---- The order of the items ----

    // Letters are items; what is gone decides. A capital touches a way by itself.
    [Theory]
    [InlineData("aBc", "", "acB")]
    [InlineData("ABc", "A Ac", "cBA")]
    [InlineData("AB", "A", "BA")]
    [InlineData("BA", "A", "BA")]
    [InlineData("ABC", "A C AB AC", "BCA")]
    [InlineData("AB", "A B", null)]
    [InlineData("AB", "AB", null)]
    [InlineData("ab", "ab", null)]
    [InlineData("abC", "a", "baC")]
    [InlineData("abC", "ab", "aCb")]
    [InlineData("abC", "a b", "Cab")]
    [InlineData("ab", "a b", null)]
    public void ItemsThatTouchAWayGoLastInAnOrderThatAlwaysLeavesOne(string items, string refused, string? order)
    {
        var sets = refused.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(set => new string([.. set.Order()])).ToHashSet();

        var found = DeleteFiles.InOrder([.. items], gone => (sets.Contains(new string([.. gone.Order()])), gone.Any(char.IsUpper)));

        Assert.Equal(order, found is null ? null : new string([.. found]));
    }

    // ---- A person's own .part ----

    // As a cut copy of Loadout's leaves it: its record is still open.
    private void Sending(string path, FilesChange change = FilesChange.Write, string? key = null, PlaceMark? mark = null) => _rig.Records.Open(
        new FilesRecord(
            0, key ?? Key, change, path, change == FilesChange.Rename ? path : null, null, null, 10, null, null, null, _rig.Clock.GetUtcNow(),
            mark ?? (path.StartsWith(Stick, StringComparison.Ordinal) ? PlaceMark.Of(CopyRig.Stick) : PlaceMark.None)),
        withoutCopy: true);

    [Theory]
    [InlineData(Disk, "save.bin.part", "save.bin.part")]
    [InlineData(Disk, "VMC", "VMC/save.bin.part")]
    [InlineData(Stick, "X", "X/deep/film.PART")]
    [InlineData(Card, "a.part", "a.part")]
    public async Task APersonsOwnPartIsCopiedAsAnyFile(string root, string name, string file)
    {
        Ready(root);
        var bytes = Put(root + file, 30, 3);

        var plan = await AskedAsync(root, string.Empty, name);
        Assert.Equal([DeleteWay.CopyFirst], plan.Answers);
        Assert.StartsWith("Loadout copies it to this PC first, then deletes it from ", plan.Question!.Body, StringComparison.Ordinal);
        var deleted = await DeleteAsync(plan);

        Assert.Null(OnPs2(root + file));
        Assert.True(IsKeptHere(bytes));
        await RestoreAsync(await RestorePlanAsync(deleted.Restore!));
        Assert.Equal(bytes, OnPs2(root + file));
    }

    [Theory]
    [InlineData(Disk, "X/a b", FilesChange.Write, "", true)]
    [InlineData(Disk, "X/a b", FilesChange.Replace, "", true)]
    [InlineData(Card, "X/a b", FilesChange.Replace, "", true)]
    [InlineData(Stick, "X/a b", FilesChange.Write, "", true)]
    [InlineData(Stick, "x/A B", FilesChange.Write, "", true)]
    [InlineData(Disk, "x/A B", FilesChange.Write, "", false)]
    [InlineData(Disk, "X/a b", FilesChange.Delete, "", false)]
    [InlineData(Disk, "X/a b", FilesChange.Rename, "", false)]
    [InlineData(Disk, "X/a", FilesChange.Write, "", false)]
    [InlineData(Disk, "a b", FilesChange.Write, "", false)]
    [InlineData(Disk, "X/a b", FilesChange.Write, "PS2", false)]
    [InlineData(Stick, "X/a b", FilesChange.Write, "stick", false)]
    public async Task OnlyWhatAnOpenChangeWasWritingGoesWithoutACopy(string root, string path, FilesChange change, string another, bool ours)
    {
        Ready(root);
        Put(root + "X/a b.part");
        Sending(root + path, change, another == "PS2" ? "another" : null, another == "stick" ? PlaceMark.Of(CopyRig.AnotherStick) : null);

        Assert.Equal([ours ? DeleteWay.WithoutCopy : DeleteWay.CopyFirst], (await AskedAsync(root, string.Empty, "X")).Answers);

        // Beside one that isn't Loadout's all are copied.
        Put(root + "X/other.part");
        Assert.Equal([DeleteWay.CopyFirst], (await AskedAsync(root, string.Empty, "X")).Answers);
    }

    // ---- A folder that can't be looked into ----

    [Theory]
    [InlineData("old/Film /VMC/Game.bin", true)]
    [InlineData("old/sub/Film /x", true)]
    [InlineData("old/Film ", false)]
    [InlineData("old/sub/Film ", false)]
    public async Task AFolderLoadoutCantLookIntoIsToldFromTheLimitOn(string odd, bool says)
    {
        const string Line = "Loadout can't look into a folder in it, which may hold OPL's memory cards.";
        _rig.PutSize(Disk + "old/film.mkv", 2L << 30);
        Put(Disk + "old/VMCs");
        Folder(Disk + odd[..odd.LastIndexOf('/')]);
        Put(Disk + odd);

        var plan = await AskedAsync(Disk, string.Empty, "old");

        Assert.Equal([DeleteWay.WithoutCopy], plan.Answers);
        Assert.Equal(says, plan.Question!.Body.Contains(Line, StringComparison.Ordinal));

        // Another item's name left out is no folder of this one's.
        Put(Disk + "a/Film ");
        Assert.Equal(says, (await AskedAsync(Disk, string.Empty, "a", "old")).Question!.Body.Contains(Line.Replace("in it", "in them", StringComparison.Ordinal), StringComparison.Ordinal));
    }

    // The size is said of what is listed alone.
    [Fact]
    public async Task TheSizeSaysThatItLeavesOutWhatHasNoName()
    {
        _rig.PutSize(Disk + "old/film.mkv", 2L << 30);
        Put(Disk + "old/Film ");
        Put(Disk + "old/Game ");
        Put(Disk + "a");

        var question = (await AskedAsync(Disk, string.Empty, "a", "old")).Question!;

        Assert.Equal(["a \u00B7 10 bytes", "old \u00B7 a folder, 2 GB in 1 file, and 2 items Loadout can't read"], question.Items);
        Assert.StartsWith("Loadout can't copy 2 items in them to this PC first, ", question.Body, StringComparison.Ordinal);
    }

    // ---- The other rules ----

    // What went is only a file with a name left out: the files that are listed are all there, and it isn't said that nothing went.
    [Fact]
    public async Task AFailedDeleteThatTookOnlyANameLeftOutIsNotSaidToHaveDeletedNothing()
    {
        _rig.PutSize(Disk + "Movies/film.mkv", 2L << 30);
        Put(Disk + "Movies/" + Odd);
        var plan = await AskedAsync(Disk, string.Empty, "Movies");
        _rig.Bay.DeleteFailureTells = true;
        _rig.Bay.PathDeleteStatus = _ =>
        {
            _rig.Bay.PathFiles.Remove(Disk + "Movies/" + Odd);
            return BayWire.StatusIo;
        };

        var result = await DeleteAsync(plan);

        Assert.Contains("Loadout doesn't know how much of Movies was deleted.", result.News.Detail, StringComparison.Ordinal);
        Assert.Single(Open);
    }

    // The look at what a failed delete left goes to its end, though the job was cancelled meanwhile.
    [Fact]
    public async Task ACancelAfterADeleteFailedDoesNotStopTheLookAtWhatIsThere()
    {
        Put(Disk + "X/x.elf");
        Put(Disk + "X/b", 5);
        Asks(Disk + "X/x.elf");
        var plan = await AskedAsync(Disk, string.Empty, "X");
        using var cancel = new CancellationTokenSource();
        var failed = false;
        _rig.Bay.DeleteFailureTells = true;
        _rig.Bay.PathDeleteStatus = _ =>
        {
            failed = true;
            return BayWire.StatusIo;
        };
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (failed && command == BayWire.CommandPathTree)
            {
                cancel.Cancel();
            }
        };

        var result = await DeleteAsync(plan, 0, cancel.Token);

        Assert.True(cancel.IsCancellationRequested);
        Assert.Contains("Nothing was deleted.", result.News.Detail, StringComparison.Ordinal);
        Assert.Empty(Open);
    }

    // Loadout Bay stops before a file for these, and has told that none went: no look is needed, which a stick that is out
    // wouldn't give.
    [Theory]
    [InlineData(BayWire.StatusStale)]
    [InlineData(BayWire.StatusBusy)]
    [InlineData(BayWire.StatusChangeHeld)]
    public async Task AStopBeforeTheFirstFileIsKnownWithoutALook(int status)
    {
        var files = Scene(Stick);
        var plan = await AskedAsync(Stick, string.Empty, "CFG");
        _rig.Bay.DeleteFailureTells = true;
        _rig.Bay.PathDeleteStatus = _ =>
        {
            _rig.Bay.PathTreeStatus = _ => BayWire.StatusIo;
            return status;
        };

        var result = await DeleteAsync(plan);

        Assert.Contains("Nothing was deleted.", result.News.Detail, StringComparison.Ordinal);
        Assert.Empty(Open);
        Assert.Null(result.Restore);
        Assert.All(files, file => Assert.Equal(file.Value, OnPs2(file.Key)));
    }

    // So is one of a file, whose answer has no counts: it was refused before it began.
    [Theory]
    [InlineData(BayWire.StatusBusy)]
    [InlineData(BayWire.StatusChangeHeld)]
    public async Task ADeleteOfAFileThatHadToWaitIsKnownWithoutALook(int status)
    {
        Put(Disk + "X/a", 10, 1);
        var plan = await AskedAsync(Disk, "X", "a");
        _rig.Bay.PathDeleteStatus = _ =>
        {
            _rig.Bay.PathTreeStatus = _ => BayWire.StatusIo;
            _rig.Bay.PathListStatus = _ => BayWire.StatusIo;
            return status;
        };

        var result = await DeleteAsync(plan);

        Assert.Contains("Nothing was deleted.", result.News.Detail, StringComparison.Ordinal);
        Assert.Empty(Open);
        Assert.Null(result.Restore);
    }

    // Beside its file: both came to this PC, and both go back, the .part after the file whose sending would take it.
    [Theory]
    [InlineData(Disk, false)]
    [InlineData(Disk, true)]
    [InlineData(Stick, false)]
    [InlineData(Stick, true)]
    [InlineData(Card, false)]
    [InlineData(Card, true)]
    public async Task APersonsOwnPartComesBackWithItsFile(string root, bool folder)
    {
        Ready(root);
        var top = root + (folder ? "X/" : string.Empty);
        string[] names = ["b.bin.part", "b.bin", "b.bin.part.part", "a"];
        var files = names.Select((name, i) => (Path: top + name, Bytes: Put(top + name, 30 + i, i))).ToList();
        var deleted = await DeleteAsync(await AskedAsync(root, string.Empty, folder ? ["X"] : [.. files.Select(file => file.Path[root.Length..])]));
        Assert.All(files, file => Assert.Null(OnPs2(file.Path)));

        var plan = await RestorePlanAsync(deleted.Restore!);
        Assert.Empty(plan.LeftOut);
        Assert.Equal(CardNewsKind.Ok, (await RestoreAsync(plan)).News.Kind);

        Assert.All(files, file => Assert.Equal(file.Bytes, OnPs2(file.Path)));
        Assert.Empty(Open);
    }

    // One that is there again goes for the file, with a copy; the old one isn't put in its place, and it says so.
    [Fact]
    public async Task APartThatIsThereAgainKeepsTheOldOneOnThisPc()
    {
        Put(Disk + "b.bin", 20, 1);
        var old = Put(Disk + "b.bin.part", 30, 2);
        var deleted = await DeleteAsync(Disk, "b.bin", "b.bin.part");
        var newer = Put(Disk + "b.bin.part", 40, 3);

        var plan = await RestorePlanAsync(deleted.Restore!);
        Assert.Contains(plan.Question!.Items, item => item.StartsWith("Not restored: b.bin.part ", StringComparison.Ordinal));
        await RestoreAsync(plan);

        Assert.NotNull(OnPs2(Disk + "b.bin"));
        Assert.True(IsKeptHere(old));
        Assert.True(IsKeptHere(newer));
    }

    // Nothing tells whose they are then: they are copied as any file.
    [Fact]
    public async Task PartsWithRecordsThatCantBeReadAreCopied()
    {
        _rig.DatabaseIsFile = true;
        Put(Disk + "a.part");
        Sending(Disk + "a");
        Assert.Equal([DeleteWay.WithoutCopy], (await AskedAsync(Disk, string.Empty, "a.part")).Answers);
        var (runner, folder) = (Runner, await _rig.ReadAsync(PlaceOf(Disk), string.Empty));
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(_rig.Store.DatabasePath + "-wal");
        File.Delete(_rig.Store.DatabasePath + "-shm");
        File.WriteAllText(_rig.Store.DatabasePath, new string('x', 4096));

        var plan = await runner.PlanDeleteAsync(folder, ["a.part"], new FilesContext(_setup, null, null), new Hears(_told), CancellationToken.None).WaitAsync(Limit);
        Assert.Equal([DeleteWay.CopyFirst], plan.Answers);
    }

    // Only once x.elf is gone does the launcher start Loadout Bay by the path after it, so its .bak could go last alone; but the PS2
    // keeps x.elf under that name, and a delete of it then would take the file that was to stay.
    [Fact]
    public async Task ABakNeverGoesAfterTheFileThatIsKeptUnderItsName()
    {
        const string File1 = "hdd0:+OPL:pfs:/APPS/y/x.elf";
        _setup = _rig.Bay.Holding(Snapshot(
            LaunchersInfo("1", "fmcb|" + FreeHdBootCnf) + "bay=" + Disk + "APPS/y/x.elf.bak\n",
            FileOf(FreeHdBootCnf, "CNF_version = 1\r\nhacked_OSDSYS = 1\r\nname_OSDSYS_ITEM_1 = One\r\npath1_OSDSYS_ITEM_1 = " + File1 + ".bak\r\n"
                + "name_OSDSYS_ITEM_2 = Two\r\npath1_OSDSYS_ITEM_2 = " + File1 + "\r\npath2_OSDSYS_ITEM_2 = hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf\r\n")) with
        {
            Apps = [BayInApps(), AppInApps("y", "Copy", "x.elf.bak"), AppInApps("y", "Other", "x.elf")],
        });
        Put(Disk + "APPS/Loadout-Bay/loadout-bay.elf");
        Put(Disk + "APPS/y/x.elf");
        Put(Disk + "APPS/y/x.elf.bak");

        string[] order = ["x.elf", "x.elf.bak"];

        // Not kept, the order alone would do.
        Assert.Equal(order, (await PlanAsync(Disk, "APPS/y", "x.elf", "x.elf.bak")).Items.Select(item => item.Name));
        Asks(Disk + "APPS/y/x.elf");
        Assert.Equal(FilesTexts.LastWay, (await PlanAsync(Disk, "APPS/y", "x.elf", "x.elf.bak")).Off);
    }
}
