using Loadout.Bay;
using Loadout.Cards;

namespace Loadout.Files;

/// <summary>What is or may be a memory card or a save goes with a copy, or not at all: never by "Delete it without a copy", and never unnamed.</summary>
public sealed partial class DeleteFilesTests
{
    private const long OnDisk = 3L << 30;
    private const long OnStick = 700L << 20;

    // A film or a disc image makes the delete a long one, and a save is beside it, by its name, in a VMC folder, as an older version, or as a folder copied from a card.
    [Theory]
    [InlineData(Stick, "MEDIA", "film.mkv", "saves/Mcd001.ps2", "MEDIA/saves/Mcd001.ps2")]
    [InlineData(Stick, "POPS", "Crash.VCD", "Crash/SLOT0.VMC", "POPS/Crash/SLOT0.VMC")]
    [InlineData(Stick, "MEDIA", "film.mkv", "BESLES-50330RESI/icon.sys", "MEDIA/BESLES-50330RESI")]
    [InlineData(Disk, "MEDIA", "film.mkv", "saves/Mcd001.ps2", "MEDIA/saves/Mcd001.ps2")]
    [InlineData(Disk, "MEDIA", "film.mkv", "ff.PSU.bak", "MEDIA/ff.PSU.bak")]
    [InlineData(Disk, "MEDIA", "film.mkv", "Mcd001.ps2.part", "MEDIA/Mcd001.ps2.part")]
    [InlineData(Disk, "MEDIA", "film.mkv", "old/VMC/A.bin", "MEDIA/old/VMC/A.bin")]
    [InlineData(Disk, "MEDIA", "film.mkv", "old/VMC/notes.txt", "MEDIA/old/VMC/notes.txt")]
    public async Task WhereSavesGoTooThereIsNoDeleteWithoutACopy(string root, string folder, string big, string save, string named)
    {
        _rig.PutSize(root + folder + "/" + big, root == Stick ? OnStick : OnDisk);
        Assert.Equal(2, (await AskedAsync(root, string.Empty, folder)).Answers.Count);

        Put(root + folder + "/" + save);
        var plan = await AskedAsync(root, string.Empty, folder);

        Assert.Equal([DeleteWay.CopyFirst], plan.Answers);
        Assert.Empty(plan.Question!.Choices);
        Assert.False(plan.Question.Destructive);
        Assert.Equal("_Delete", plan.Question.Confirm);
        Assert.StartsWith("Loadout copies it to this PC first, then deletes it from ", plan.Question.Body, StringComparison.Ordinal);
        Assert.Contains(" " + named + " may hold saves, so nothing here is deleted without a copy.", plan.Question.Body, StringComparison.Ordinal);

        // The film by itself has its choice still.
        Assert.Equal(2, (await AskedAsync(root, folder, big)).Answers.Count);
    }

    // OPL's own cards in a folder of another name, by their length: a copy of the VMC folder, or that folder renamed.
    [Theory]
    [InlineData(Disk, "OPL cards/SLES_544.39_0.bin", 8, 512)]
    [InlineData(Disk, "SLES_544.39_0.bin.bak", 64, 528)]
    [InlineData(Stick, "VMC old/Game.BIN", 16, 512)]
    public async Task ACardInAnyFolderGoesWithACopy(string root, string card, int mb, int page)
    {
        var (path, size) = (root + "MEDIA/" + card, ((long)mb << 20) / 512 * page);
        _rig.PutSize(root + "MEDIA/film.mkv", root == Stick ? OnStick : OnDisk);
        _rig.PutSize(path, size + 1);
        Assert.Equal(2, (await AskedAsync(root, string.Empty, "MEDIA")).Answers.Count);

        _rig.PutSize(path, size);
        var plan = await AskedAsync(root, string.Empty, "MEDIA");

        Assert.Equal([DeleteWay.CopyFirst], plan.Answers);
        Assert.Contains(" MEDIA/" + card + " may hold saves, so nothing here is deleted without a copy.", plan.Question!.Body, StringComparison.Ordinal);

        // Nor by an answer nobody was offered.
        await Assert.ThrowsAsync<InvalidOperationException>(() => DeleteAsync(plan with { Answers = [DeleteWay.WithoutCopy] }));
        Assert.True(_rig.Bay.PathSizes.ContainsKey(path));
        Assert.Equal(0, Deletes());
    }

    // Beside a film no copy can be made of it stays, and is named: that question was "Delete MEDIA for good?", and no word of the card.
    [Fact]
    public async Task ACardInAnyFolderStaysBesideAFileTooBigToCopy()
    {
        _rig.PutSize(Disk + "MEDIA/film.mkv", 5L << 30);
        _rig.PutSize(Disk + "MEDIA/OPL cards/SLES_544.39_0.bin", 8L << 20);
        Assert.Equal(
            "This folder can't be deleted here: Loadout can't copy all of it to this PC first, as MEDIA/film.mkv is 4 GB or more, and MEDIA/OPL cards/SLES_544.39_0.bin may hold saves."
                + " Delete MEDIA/film.mkv by itself first.",
            (await PlanAsync(Disk, string.Empty, "MEDIA")).Off);
    }

    // Damaged, it never goes without a copy, as any other card. Where only its length says that it is one, the news says so, and what helps where it is none:
    // a name without .bin.
    [Theory]
    [InlineData("SLES_544.39_0.bin", " SLES_544.39_0.bin is as long as a memory card. If it is none, give it a name without .bin, then delete it.")]
    [InlineData("Mcd001.ps2", "")]
    public async Task ADamagedCardInAnyFolderNeverGoes(string name, string says)
    {
        var path = Disk + "OPL cards/" + name;
        _rig.PutSize(path, 8 << 20);
        Unreadable(path);

        var result = await DeleteAsync(await AskedAsync(Disk, string.Empty, "OPL cards"));

        Assert.Equal((CardNewsKind.Error, "Loadout couldn't copy OPL cards/" + name + " to this PC"), (result.News.Kind, result.News.Headline));
        Assert.EndsWith("." + says + " Nothing was deleted.", result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(says.Length > 0, result.News.Detail.Contains("memory card", StringComparison.Ordinal));
        Assert.Null(result.AgainDelete);
        Assert.True(_rig.Bay.PathSizes.ContainsKey(path));

        // Under such a name it goes, once a question has named it.
        _rig.PutSize(Disk + "OPL cards/fw.img", 8 << 20);
        Unreadable(Disk + "OPL cards/fw.img");
        Assert.NotNull((await DeleteAsync(await AskedAsync(Disk, "OPL cards", "fw.img"))).AgainDelete);
    }

    // A save by itself, and one selected with a film.
    [Fact]
    public async Task ASaveByItselfGoesWithACopy()
    {
        _rig.PutSize(Stick + "all.psu", OnStick);
        _rig.PutSize(Stick + "film.mkv", OnStick);
        Put(Stick + "zz.psu");

        var save = await AskedAsync(Stick, string.Empty, "all.psu");
        Assert.Equal([DeleteWay.CopyFirst], save.Answers);
        Assert.Contains(" all.psu may hold saves, so nothing here is deleted without a copy.", save.Question!.Body, StringComparison.Ordinal);
        var both = await AskedAsync(Stick, string.Empty, "film.mkv", "zz.psu");
        Assert.Equal([DeleteWay.CopyFirst], both.Answers);
        Assert.Contains(" zz.psu may hold saves, so nothing here is deleted without a copy.", both.Question!.Body, StringComparison.Ordinal);

        // A short one is copied as every file is, and nothing more is said.
        Assert.DoesNotContain("may hold saves", (await AskedAsync(Stick, string.Empty, "zz.psu")).Question!.Body, StringComparison.Ordinal);
    }

    // Whatever a question offered, the delete itself takes nothing of a save's without a copy.
    [Theory]
    [InlineData(Stick, "", "ff.psu")]
    [InlineData(Disk, "", "saves")]
    [InlineData(Disk, "A/VMC", "notes.txt")]
    public async Task TheDeleteItselfTakesNoSaveWithoutACopy(string root, string inner, string name)
    {
        Ready(root);
        var path = root + (inner.Length == 0 ? string.Empty : inner + "/") + name + (name == "saves" ? "/Mcd001.ps2" : string.Empty);
        var bytes = Put(path, 40, 1);
        var plan = await AskedAsync(root, inner, name);
        Assert.Equal([DeleteWay.CopyFirst], plan.Answers);

        await Assert.ThrowsAsync<InvalidOperationException>(() => DeleteAsync(plan with { Answers = [DeleteWay.WithoutCopy] }));

        Assert.Equal(bytes, OnPs2(path));
        Assert.DoesNotContain(_rig.Bay.PathRequests, request => request.Command == BayWire.CommandPathDelete);
    }

    // A file beside the icon.sys of the folder shown.
    [Fact]
    public async Task AFileBesideAnIconSysIsASaves()
    {
        Put(Stick + "BESLES-50330RESI/icon.sys");
        string[] files = [.. Enumerable.Range(0, 8).Select(i => "data" + i)];
        foreach (var file in files)
        {
            _rig.PutSize(Stick + "BESLES-50330RESI/" + file, 64L << 20);
            _rig.PutSize(Stick + "other/" + file, 64L << 20);
        }

        var plan = await AskedAsync(Stick, "BESLES-50330RESI", files);
        Assert.Equal([DeleteWay.CopyFirst], plan.Answers);
        Assert.Contains(" data0, data1, data2 and 5 more may hold saves, so nothing here is deleted without a copy.", plan.Question!.Body, StringComparison.Ordinal);
        Assert.Equal(2, (await AskedAsync(Stick, "other", files)).Answers.Count);

        // What is in a folder below it isn't beside it.
        _rig.PutSize(Stick + "BESLES-50330RESI/films/film.mkv", OnStick);
        Assert.Equal(2, (await AskedAsync(Stick, "BESLES-50330RESI", "films")).Answers.Count);
    }

    // An app's folder has an icon.sys too: a film in it is longer than any card, so it goes as it does anywhere else.
    [Fact]
    public async Task AFilmBesideAnIconSysIsNoSave()
    {
        Put(Stick + "SMS/icon.sys");
        _rig.PutSize(Stick + "SMS/film.mkv", 5L << 30);
        Assert.Equal([DeleteWay.WithoutCopy], (await AskedAsync(Stick, "SMS", "film.mkv")).Answers);

        // The folder has the icon.sys: it stays until the film is gone, and says so.
        Assert.Equal(
            "This folder can't be deleted here: Loadout can't copy all of it to this PC first, as SMS/film.mkv is 4 GB or more, and SMS may hold saves. Delete SMS/film.mkv by itself first.",
            (await PlanAsync(Stick, string.Empty, "SMS")).Off);

        _rig.PutSize(Stick + "SMS/film.mkv", OnStick);
        var plan = await AskedAsync(Stick, "SMS", "film.mkv");
        Assert.Equal(2, plan.Answers.Count);
        Assert.DoesNotContain("may hold saves", plan.Question!.Body, StringComparison.Ordinal);

        // A damaged one is asked about again, and may go.
        _rig.PutSize(Stick + "SMS/film.mkv", 65L << 20);
        Unreadable(Stick + "SMS/film.mkv");
        Assert.NotNull((await DeleteAsync(await AskedAsync(Stick, "SMS", "film.mkv"))).AgainDelete);
    }

    // With a file no copy can be made of, the delete is off, and says what to do.
    [Theory]
    [InlineData("saves/Mcd001.ps2", "MEDIA/saves/Mcd001.ps2")]
    [InlineData("Crash/SLOT0.VMC", "MEDIA/Crash/SLOT0.VMC")]
    [InlineData("RESI/icon.sys", "MEDIA/RESI")]
    public async Task WithAFileTooBigToCopyBesideSavesNothingGoes(string save, string named)
    {
        _rig.PutSize(Disk + "MEDIA/film.mkv", 5L << 30);
        Assert.Equal([DeleteWay.WithoutCopy], (await AskedAsync(Disk, string.Empty, "MEDIA")).Answers);

        Put(Disk + "MEDIA/" + save);
        var plan = await PlanAsync(Disk, string.Empty, "MEDIA");

        Assert.Equal(
            "This folder can't be deleted here: Loadout can't copy all of it to this PC first, as MEDIA/film.mkv is 4 GB or more, and " + named
            + " may hold saves. Delete MEDIA/film.mkv by itself first.",
            plan.Off);
        Assert.Null(plan.Question);

        // A card of that size by itself has nothing to be deleted before it.
        _rig.PutSize(Disk + "big.ps2", 5L << 30);
        Assert.Equal("This file can't be deleted here: Loadout can't copy it to this PC first, as it is 4 GB or more.", (await PlanAsync(Disk, string.Empty, "big.ps2")).Off);
    }

    // Loadout's own unfinished copy of a card is copied too: it may be all that is left of it.
    [Theory]
    [InlineData("Mcd001.ps2")]
    [InlineData("VMC/A.bin")]
    [InlineData("VMC old/A.bin")]
    public async Task AnUnfinishedCopyOfACardIsCopiedFirst(string card)
    {
        var part = Put(Disk + card + ".part");
        Sending(Disk + card);
        var (inner, name) = card.Split('/') is [var folder, var file] ? (folder, file) : (string.Empty, card);

        var plan = await AskedAsync(Disk, inner, name + ".part");

        Assert.Equal([DeleteWay.CopyFirst], plan.Answers);
        Assert.DoesNotContain("unfinished", plan.Question!.Body, StringComparison.Ordinal);
        Assert.Equal(CardNewsKind.Ok, (await DeleteAsync(plan)).News.Kind);
        Assert.Null(OnPs2(Disk + card + ".part"));
        Assert.True(IsKeptHere(part));
    }

    // The older .bak of a file that a launcher starts goes without a copy, but never where it may be a save's.
    [Fact]
    public async Task AnOlderBakThatMayBeASavesDoesntGoUncopied()
    {
        Put(Disk + "RESI/icon.sys");
        Put(Disk + "RESI/x.elf");
        var old = Put(Disk + "RESI/x.elf.bak", 20, 2);
        Asks(Disk + "RESI/x.elf");

        Assert.Equal(
            "x.elf.bak goes with x.elf, and may hold saves. Select both, so that Loadout copies both to this PC first.",
            (await PlanAsync(Disk, "RESI", "x.elf")).Off);

        var both = await AskedAsync(Disk, "RESI", "x.elf", "x.elf.bak");
        Assert.Equal(CardNewsKind.Ok, (await DeleteAsync(both)).News.Kind);
        Assert.True(IsKeptHere(old));
    }

    // The .bak is a card by its own length where the file it is of is none, as one put in a card's place by mistake.
    [Fact]
    public async Task AnOlderBakAsLongAsACardDoesntGoUncopied()
    {
        Put(Disk + "cards/g.bin");
        _rig.PutSize(Disk + "cards/g.bin.bak", 8L << 20);
        Asks(Disk + "cards/g.bin");

        Assert.Equal(
            "g.bin.bak goes with g.bin, and may hold saves. Select both, so that Loadout copies both to this PC first.",
            (await PlanAsync(Disk, "cards", "g.bin")).Off);
    }

    // One whose path is too long for a listing may be there, and can't be selected.
    [Fact]
    public async Task AnOlderBakThatMayBeThereUnseenKeepsASave()
    {
        const string Folder = "RESI/";
        var name = "x" + new string('y', 252 - Disk.Length - Folder.Length - 1);
        Put(Disk + Folder + "icon.sys");
        Put(Disk + Folder + name);
        Put(Disk + Folder + name + ".bak");
        Asks(Disk + Folder + name);

        Assert.Equal(
            "An older " + name + ".bak may go with " + name + ", and may hold saves, but its path is too long for Loadout to copy it to this PC first.",
            (await PlanAsync(Disk, "RESI", name)).Off);
    }

    // ---- A name Loadout can't list, beside saves ----

    // The saves by themselves can go, each with its copy, and then the rest without one: the reason says so, and it is so.
    [Theory]
    [InlineData(Stick, "saves/a.srm", "ROMS/saves/a.srm by itself", "ROMS/saves", "a.srm")]
    [InlineData(Disk, "saves/a.srm", "ROMS/saves/a.srm by itself", "ROMS/saves", "a.srm")]
    [InlineData(Disk, "RESI/icon.sys", "ROMS/RESI by itself", "ROMS", "RESI")]
    [InlineData(Disk, "a.srm,b.srm", "ROMS/a.srm and ROMS/b.srm by themselves", "ROMS", "a.srm,b.srm")]
    public async Task ThatTheSavesGoFirstIsToldAndHelps(string root, string saves, string first, string inner, string names)
    {
        _rig.PutSize(root + "ROMS/film.mkv", root == Stick ? OnStick : OnDisk);
        Put(root + "ROMS/" + Odd);
        Put(root + "ROMS/saves/notes.txt");
        Assert.Equal([DeleteWay.WithoutCopy], (await AskedAsync(root, string.Empty, "ROMS")).Answers);

        var bytes = saves.Split(',').Select((save, i) => Put(root + "ROMS/" + save, 30, i)).ToList();

        Assert.EndsWith(" may hold saves. Delete " + first + " first.", (await PlanAsync(root, string.Empty, "ROMS")).Off, StringComparison.Ordinal);

        Assert.Equal(CardNewsKind.Ok, (await DeleteAsync(await AskedAsync(root, inner, names.Split(',')))).News.Kind);
        Assert.All(bytes, save => Assert.True(IsKeptHere(save)));
        Assert.Equal([DeleteWay.WithoutCopy], (await AskedAsync(root, string.Empty, "ROMS")).Answers);
    }

    // Not where that leaves a delete that is off all the same: the saves are the folder itself, the name nobody can list is with them or may be in a VMC
    // folder, or what is left is so little that it goes only with a copy.
    [Theory]
    [InlineData("film.mkv", "icon.sys", Odd)]
    [InlineData("film.mkv", "RESI/icon.sys", "RESI/" + Odd)]
    [InlineData("film.mkv", "RESI/icon.sys", "RESI/sub/" + Odd)]
    [InlineData("film.mkv", "old/VMC/A.bin", "old/VMC/" + Odd)]
    [InlineData("film.mkv", "old/VMC/A.bin", Odd)]
    [InlineData("all.psu", "a.srm", Odd)]
    public async Task WhereTheSavesByThemselvesDontHelpNothingIsTold(string big, string save, string odd)
    {
        _rig.PutSize(Disk + "ROMS/" + big, OnDisk);
        Put(Disk + "ROMS/" + save);
        Put(Disk + "ROMS/" + odd);

        Assert.EndsWith(" may hold saves.", (await PlanAsync(Disk, string.Empty, "ROMS")).Off, StringComparison.Ordinal);
    }

    // ---- A damaged file ----

    // What Loadout leaves of a save as it replaces it, and a save as a folder of its own: never one that may go for good.
    [Theory]
    [InlineData(Disk, "saves", "Mcd001.ps2.bak")]
    [InlineData(Disk, "saves", "ff.psu.BAK")]
    [InlineData(Stick, "POPS/Game", "SLOT0.VMC.bak")]
    [InlineData(Disk, "saves", "Mcd001.ps2.part")]
    [InlineData(Disk, "saves", "Mcd001.ps2.part.bak")]
    [InlineData(Stick, "BESLES-50330RESI", "BESLES-50330RESI")]
    public async Task ADamagedOlderVersionOrPartOfASaveNeverGoes(string root, string folder, string name)
    {
        var path = root + folder + "/" + name;
        var files = new Dictionary<string, byte[]> { [path] = Put(path, 900, 1) };
        if (name == folder)
        {
            files[root + folder + "/icon.sys"] = Put(root + folder + "/icon.sys", 20, 2);
        }

        Unreadable(path);
        foreach (var (inner, names) in new[] { (folder, new[] { name }), (string.Empty, new[] { folder.Split('/')[0] }) })
        {
            var plan = await PlanAsync(root, inner, names);
            var result = await DeleteAsync(plan);
            AssertNothingDeleted(result, files);
            Assert.Null(result.AgainDelete);
            var said = new DeleteAgain(PlaceOf(root)) { Mark = plan.From.Mark, ConsoleKey = _setup.Info.ConsoleKey, Files = [.. plan.Items.SelectMany(item => item.Files)] };
            Assert.Empty((await PlanAsync(said, root, inner, names)).Unread);
        }
    }

    // The first of several is the damaged one, without a copy: the news have the folder of the others' copies all the same.
    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    public async Task TheFirstOfSeveralMayBeTheDamagedOne(string root)
    {
        Ready(root);
        Put(root + "a.mkv", 30, 1);
        var other = Put(root + "b.txt", 31, 2);
        Unreadable(root + "a.mkv");
        var plan = await AskedAgainAsync(await DeleteAsync(root, "a.mkv", "b.txt"), root, string.Empty, "a.mkv", "b.txt");

        var result = await DeleteAsync(plan);

        Assert.Equal((CardNewsKind.Ok, "Deleted 2 items from " + PlaceOf(root).InWords), (result.News.Kind, result.News.Headline));
        Assert.Contains(" on this PC, in ", result.News.Detail, StringComparison.Ordinal);
        Assert.EndsWith(". a.mkv couldn't be read and is gone for good.", result.News.Detail, StringComparison.Ordinal);
        Assert.NotNull(result.ShowOnPc);
        Assert.Null(OnPs2(root + "a.mkv"));
        Assert.Null(OnPs2(root + "b.txt"));
        Assert.True(IsKeptHere(other));
    }

    // Half a folder went, the damaged file first: its copy isn't on this PC, and the news says so.
    [Theory]
    [InlineData(Disk, 1)]
    [InlineData(Stick, 1)]
    [InlineData(Disk, 2)]
    [InlineData(Stick, 2)]
    public async Task HalfAFolderGoneTellsOfTheDamagedFile(string root, int gone)
    {
        Ready(root);
        Put(root + "CFG/a.mkv", 30, 1);
        Put(root + "CFG/b", 31, 2);
        Put(root + "CFG/c", 32, 3);
        Unreadable(root + "CFG/a.mkv");
        var plan = await AskedAgainAsync(await DeleteAsync(root, "CFG"), root, string.Empty, "CFG");
        _rig.Bay.DeletePlacesAReply = 1;
        using var cancel = new CancellationTokenSource();
        var steps = 0;
        _rig.Bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathDelete && path.EndsWith("CFG", StringComparison.Ordinal) && ++steps == gone)
            {
                cancel.Cancel();
            }
        };

        var result = await DeleteAsync(plan, 0, cancel.Token);

        Assert.Equal((CardNewsKind.Warn, "Deleting stopped"), (result.News.Kind, result.News.Headline));
        Assert.Equal(3 - gone, _rig.Bay.PathFiles.Keys.Count(path => path.StartsWith(root + "CFG/", StringComparison.Ordinal)));
        Assert.StartsWith(gone + " of the 3 files in CFG " + (gone == 1 ? "is" : "are") + " gone. CFG/a.mkv has no copy, as the PS2 couldn't read it. The copies of 2 of the 3 files are on this PC, in ", result.News.Detail, StringComparison.Ordinal);
    }
}
