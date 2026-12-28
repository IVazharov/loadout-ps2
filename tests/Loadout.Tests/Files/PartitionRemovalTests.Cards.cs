using Loadout.Bay;
using Loadout.Cards;
using static Loadout.Files.PartitionRig;

namespace Loadout.Files;

// Memory cards no copy can take: the partition goes all the same, after a warning.
public sealed partial class PartitionRemovalTests
{
    private const string Bionicle = "VMC/SLUS_208.18_0.bin";
    private const string BionicleName = "Bionicle (VMC/SLUS_208.18_0.bin)";
    private const string TryFirst = " To try Copy to this PC… first, cancel.";
    private const string RoomNow = "The hard disk has room for a new partition of up to 8 GB.";

    private static readonly FileAnswer Second = new(0, 1, string.Empty);

    private byte[] Card(string inner, int size = 70_000) => _rig.Rig.Put(Root + "/" + inner, size, inner.Length);

    private void Damaged(string inner, int times = int.MaxValue) => _rig.Bay.FailReads(Root + "/" + inner, 1_000, times);

    private string[] ReadPaths() => [.. _rig.Bay.PathReads.Select(read => read.Path[(Root.Length + 1)..]).Distinct()];

    private static string In(FilesResult result) => " on this PC, in " + InNews(result) + ".";

    // The folder of the copies as the news says it: a long path keeps its first two folders and its last, the partition's.
    private static string InNews(FilesResult result) => FilesTexts.Shown(result.ShowOnPc!) is { Length: > 60 } shown && shown.Split('\\') is [var first, var second, _, .., var last]
        ? first + "\\" + second + "\\…\\" + last : FilesTexts.Shown(result.ShowOnPc!);

    // ---- The question ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACardThatCantBeReadIsNamedAndTheOthersAreCopied(bool error)
    {
        var files = _rig.Scene();
        Card(Bionicle);
        files["VMC/b.bin"] = Card("VMC/b.bin");
        Uses(("w", ["hdd0:+OPL2:pfs:/APPS/x.elf"]));
        if (error)
        {
            _rig.Bay.PathReadStatus = path => path == Root + "/" + Bionicle ? BayWire.StatusIo : 0;
        }
        else
        {
            Damaged(Bionicle);
        }

        var plan = await _rig.AskedAsync();
        var question = plan.Question!;
        Assert.Equal(("Remove +OPL2 for good?", "_Remove for good", "Cancel"), (question.Title, question.Confirm, question.Cancel));
        Assert.Equal((CardQuestionKind.Warn, true, true), (question.Kind, question.CancelIsDefault, question.Destructive));
        Assert.Equal(
            "This deletes everything in the partition +OPL2 from the PS2: 5 files, 201 KB. Loadout can't copy 1 of the 2 memory cards in it to this PC: its saves are gone for good."
                + " Loadout copies its other 4 files to this PC first." + TryFirst + LeaveOn,
            question.Body);
        Assert.Equal([BionicleName + " can't be read to its end", "Free HDBoot's menu item w starts its program from +OPL2, so it stops working."], question.Items);
        Assert.Empty(question.Choices);
        Assert.Equal([DeleteWay.CopyFirst], plan.Answers);
        Assert.Equal("The copies go to " + FilesTexts.Shown(plan.PcFolder!) + ".", question.Note);
        Assert.False(Directory.Exists(plan.PcFolder));

        var result = await _rig.RemoveAsync(plan);
        Assert.Equal((CardNewsKind.Ok, "+OPL2 is removed", "The saves on " + BionicleName + " are gone for good. " + RoomNow + " The 4 files Loadout could copy are" + In(result)), Said(result));
        Assert.False(_rig.IsListed());
        Assert.Equal([.. files.Keys.Select(path => "+OPL2/" + path).Order(StringComparer.Ordinal)], _rig.OnPc());
        Assert.All(files, file => Assert.Equal(file.Value, Copied(result, file.Key)));
    }

    // Without a card that reads whole there are no saves a copy could keep, so its other files are the person's to choose.
    [Fact]
    public async Task WithNoCardThatReadsTheOtherFilesAreAChoice()
    {
        var files = _rig.Scene();
        Card("VMC/a.bin");
        Damaged("VMC/a.bin");
        var plan = await _rig.AskedAsync();
        var question = plan.Question!;
        Assert.Equal([DeleteWay.CopyFirst, DeleteWay.WithoutCopy], plan.Answers);
        Assert.Equal(["Copy its other 3 files to this PC first (64 KB, less than a minute)", "Remove it without a copy: its files are gone for good"], question.Choices);
        Assert.Contains(" Loadout can't copy the memory card in it to this PC: its saves are gone for good." + TryFirst, question.Body, StringComparison.Ordinal);
        foreach (var view in new[] { question.Show!(FileAnswer.Yes), question.Show(Second) })
        {
            Assert.Equal((question.Body, "_Remove for good", true, true, true), (view.Body, view.Confirm, view.CancelIsDefault, view.CanConfirm, view.Destructive));
            Assert.Equal(["VMC/a.bin can't be read to its end"], view.Items);
        }

        var result = await _rig.RemoveAsync(plan);
        Assert.Equal("The saves on VMC/a.bin are gone for good. " + RoomNow + " The 3 files Loadout could copy are" + In(result), result.News.Detail);
        Assert.All(files, file => Assert.Equal(file.Value, Copied(result, file.Key)));
    }

    [Fact]
    public async Task WithoutACopyOfTheOthersItSaysSo()
    {
        _rig.Scene();
        Card("VMC/a.bin");
        Damaged("VMC/a.bin");
        var result = await _rig.RemoveAsync(await _rig.AskedAsync(), DeleteWay.WithoutCopy);
        Assert.Equal((CardNewsKind.Ok, "+OPL2 is removed", "The saves on VMC/a.bin are gone for good. What else was in it wasn't copied. " + RoomNow), Said(result));
        Assert.Null(result.ShowOnPc);
        Assert.Empty(_rig.OnPc());
        Assert.Equal(["VMC/a.bin"], ReadPaths());
    }

    [Fact]
    public async Task ACardAloneThatCantBeReadGoesWithoutAChoice()
    {
        Card(Bionicle);
        Damaged(Bionicle);
        var plan = await _rig.AskedAsync();
        Assert.Equal([DeleteWay.WithoutCopy], plan.Answers);
        Assert.Equal(("Remove +OPL2 for good?", string.Empty, null), (plan.Question!.Title, plan.Question.Note, plan.PcFolder));
        var result = await _rig.RemoveAsync(plan, DeleteWay.WithoutCopy);
        Assert.Equal((CardNewsKind.Ok, "+OPL2 is removed", "The saves on " + BionicleName + " are gone for good. " + RoomNow), Said(result));
        Assert.False(_rig.IsListed());

        // Not even an empty folder is left of the try to copy it.
        Assert.False(Directory.Exists(_rig.Rig.Kept) && Directory.EnumerateDirectories(_rig.Rig.Kept, Name, SearchOption.AllDirectories).Any());
    }

    [Theory]
    [InlineData("a.bin")]
    [InlineData("m.bin")]
    [InlineData("z.bin")]
    public async Task ABigCardIsNamedAndTheOthersAreCopied(string big)
    {
        string[] cards = ["a.bin", "m.bin", "z.bin"];
        var others = cards.Where(card => card != big).ToDictionary(card => "VMC/" + card, card => Card("VMC/" + card));
        _rig.Rig.PutSize(Root + "/VMC/" + big, 5 * Gb);
        var plan = await _rig.AskedAsync();
        Assert.Equal([DeleteWay.CopyFirst], plan.Answers);
        Assert.Equal(["VMC/" + big + " is 4 GB or more"], plan.Question!.Items);
        Assert.Equal("Remove +OPL2 for good?", plan.Question.Title);
        Assert.Contains("can't copy 1 of the 3 memory cards in it to this PC: its saves are gone for good. Loadout copies its other 2 files to this PC first.", plan.Question.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("(4 GB or more)", plan.Question.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("Copy to this PC…", plan.Question.Body, StringComparison.Ordinal);

        // The size is the count's: a listing gives 4 GB less a byte for it (M2).
        Assert.Contains("from the PS2: 3 files, 5 GB.", plan.Question.Body, StringComparison.Ordinal);

        var result = await _rig.RemoveAsync(plan);
        Assert.Equal("The saves on VMC/" + big + " are gone for good. " + RoomNow + " The 2 files Loadout could copy are" + In(result), result.News.Detail);
        Assert.All(others, file => Assert.Equal(file.Value, Copied(result, file.Key)));
        Assert.Equal(2, _rig.OnPc().Length);
        Assert.DoesNotContain("VMC/" + big, ReadPaths());
    }

    [Fact]
    public async Task EveryLostCardIsNamed()
    {
        for (var i = 0; i < 5; i++)
        {
            Card("VMC/c" + i + ".bin");
            Damaged("VMC/c" + i + ".bin");
        }

        _rig.Rig.PutSize(Root + "/OPL/VMC/z.bin", 5 * Gb);
        var question = (await _rig.AskedAsync()).Question!;
        Assert.Contains("Loadout can't copy the 6 memory cards in it to this PC: their saves are gone for good.", question.Body, StringComparison.Ordinal);
        Assert.Equal(
            ["OPL/VMC/z.bin is 4 GB or more", .. Enumerable.Range(0, 5).Select(i => "VMC/c" + i + ".bin can't be read to its end")],
            question.Items.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("VMC")]
    [InlineData("OPL/VMC")]
    public async Task ANameLeftOutOfAVmcFolderIsToldAndTheCardsAreCopied(string folder)
    {
        var card = Card(folder + "/a.bin");
        _rig.Bay.PathFiles[Bad(folder)] = [1];
        var plan = await _rig.AskedAsync();
        Assert.Equal(("Remove +OPL2 for good?", "_Remove for good"), (plan.Question!.Title, plan.Question.Confirm));
        Assert.Equal([DeleteWay.CopyFirst], plan.Answers);
        Assert.Equal(
            "This deletes everything in the partition +OPL2 from the PS2: 1 file, 68 KB. Its VMC folder holds OPL's memory cards: the saves of 1 game."
                + " Loadout can't copy 1 item with a name or path it can't use to this PC: it's gone for good."
                + " In a VMC folder, where OPL keeps memory cards, such an item may be a card with saves. Loadout copies its file to this PC first." + LeaveOn,
            plan.Question.Body);
        Assert.Empty(plan.Question.Items);

        var result = await _rig.RemoveAsync(plan);
        Assert.Equal("1 other item that couldn't be copied is gone. " + RoomNow + " The file Loadout could copy is" + In(result), result.News.Detail);
        Assert.Equal(card, Copied(result, folder + "/a.bin"));
    }

    // Beside a folder that can't be listed, whatever still reads can be copied, and the cards always are.
    [Theory]
    [InlineData("VMC/a.bin", "bad", true)]
    [InlineData("VMC/", "bad", false)]
    [InlineData("VMC/a.bin", "VMC", false)]
    [InlineData("A/b/vmc/", "bad", false)]
    [InlineData("OPL/VMC/a.bin", "OPL/VMC", false)]
    public async Task ACardFolderBesideAnUnreadFolderIsWarnedOf(string there, string unread, bool card)
    {
        var files = _rig.Scene();
        _rig.Rig.Folder(Root + "/bad");
        if (there.EndsWith('/'))
        {
            _rig.Rig.Folder(Root + "/" + there[..^1]);
        }
        else
        {
            var bytes = Card(there);
            if (card)
            {
                files[there] = bytes;
            }
        }

        _rig.Unlisted(unread);
        var plan = await _rig.AskedAsync();
        Assert.Equal(("Remove +OPL2 for good?", "_Remove for good"), (plan.Question!.Title, plan.Question.Confirm));
        Assert.Equal(card ? [DeleteWay.CopyFirst] : [DeleteWay.CopyFirst, DeleteWay.WithoutCopy], plan.Answers);
        Assert.Equal(
            "This deletes everything in the partition +OPL2 from the PS2: at least " + (card ? "4 files, 132 KB" : "3 files, 64 KB") + ". The PS2's hard disk gives an error at the folder "
                + unread + " in +OPL2, so Loadout can't tell what's in there: any memory cards there are gone for good."
                + (card ? " Its VMC folder holds OPL's memory cards: the saves of 1 game. Loadout copies its files to this PC first." : string.Empty) + TryFirst + LeaveOn,
            plan.Question.Body);

        var result = await _rig.RemoveAsync(plan);
        Assert.Equal(
            "What was in the folder Loadout couldn't read is gone, too. " + RoomNow + " The " + files.Count + " files Loadout could copy are" + In(result), result.News.Detail);
        Assert.All(files, file => Assert.Equal(file.Value, Copied(result, file.Key)));
        Assert.Equal(files.Count, _rig.OnPc().Length);

        // An empty folder on this PC would say that nothing was in it.
        Assert.False(Directory.Exists(Path.Combine(result.ShowOnPc!, unread.Replace('/', '\\'))));
        Assert.True(Directory.Exists(Path.Combine(result.ShowOnPc!, "empty")));
    }

    [Fact]
    public async Task EverythingAtOnceIsTold()
    {
        _rig.Scene();
        Card("VMC/a.bin");
        Card("VMC/b.bin");
        Damaged("VMC/b.bin");
        _rig.Rig.PutSize(Root + "/film.mkv", 5 * Gb);
        _rig.Bay.PathFiles[Bad("APPS")] = [1];
        _rig.Rig.Folder(Root + "/bad");
        _rig.Unlisted("bad", "empty");
        HasHeader();
        var plan = await _rig.AskedAsync();
        Assert.Equal(
            "This deletes everything in the partition +OPL2 from the PS2: at least 6 files, 4 GB. The PS2's hard disk gives an error at the folder bad and 1 more in +OPL2, so Loadout can't tell "
                + "what's in there: any memory cards there are gone for good. Loadout can't copy 1 of the 2 memory cards in it to this PC: its saves are gone for good."
                + " Loadout can't copy film.mkv (4 GB or more) or 1 item with a name or path it can't use to this PC: they're gone for good. Such an item may be a folder with OPL's memory cards."
                + " Loadout copies its other 4 files to this PC first." + HeaderGone + TryFirst + LeaveOn,
            plan.Question!.Body);
        var result = await _rig.RemoveAsync(plan);
        Assert.Equal(
            "Gone for good: the saves on 1 memory card, 2 other items, 2 folders that couldn't be read and the program in its header. " + RoomNow + " The 4 files Loadout could copy are" + In(result) + " Not on this PC: VMC/b.bin.",
            result.News.Detail);
    }

    // Where every card reads whole it is as it was, and only the cards are read for the question.
    [Fact]
    public async Task CardsThatReadWholeChangeNothing()
    {
        _rig.Scene();
        Card("VMC/a.bin");
        Card("VMC/notes");
        _rig.Bay.PathReads.Clear();
        var plan = await _rig.AskedAsync();
        Assert.Equal(["VMC/a.bin", "VMC/notes"], ReadPaths().Order(StringComparer.Ordinal));
        Assert.Equal("Remove +OPL2 and its 5 files?", plan.Question!.Title);
        Assert.Equal("_Remove partition", plan.Question.Confirm);
        Assert.Equal([DeleteWay.CopyFirst], plan.Answers);
        Assert.Contains(_rig.Told, news => news.Headline == "Reading +OPL2's memory cards" && news.RailLine == "Reading cards");
        var result = await _rig.RemoveAsync(plan);
        Assert.Equal(RoomNow + " Its files are" + In(result), result.News.Detail);
    }

    // ---- PFS keeps its first error for as long as the partition is mounted ----

    // Every rig here keeps it, as Loadout Bay did before 0.12.0-dev.333.
    [Theory]
    [InlineData("zbad")]
    [InlineData("aaa")]
    [InlineData("APPS/sub")]
    public async Task OneBadFolderHidesNoOther(string bad)
    {
        var files = _rig.Scene();
        _rig.Rig.Folder(Root + "/" + bad);
        foreach (var card in new[] { "VMC/a.bin", "VMC/b.bin", "VMC/c.bin" })
        {
            files[card] = Card(card);
        }

        _rig.Unlisted(bad);
        files.Remove("APPS/sub/none");
        if (bad != "APPS/sub")
        {
            files["APPS/sub/none"] = [];
        }

        var plan = await _rig.AskedAsync();
        Assert.Equal("Remove +OPL2 for good?", plan.Question!.Title);
        Assert.Contains("at the folder " + bad + " in +OPL2, so", plan.Question.Body, StringComparison.Ordinal);
        Assert.Contains("the saves of 3 games. Loadout copies its files to this PC first.", plan.Question.Body, StringComparison.Ordinal);
        Assert.Empty(plan.Question.Items);
        var result = await _rig.RemoveAsync(plan);
        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        Assert.Equal(files.Count, _rig.OnPc().Length);
        Assert.All(files, file => Assert.Equal(file.Value, Copied(result, file.Key)));
    }

    [Fact]
    public async Task EachBadFolderIsNamedAndNoOther()
    {
        _rig.Scene();
        foreach (var folder in new[] { "a", "b", "c", "d" })
        {
            _rig.Rig.Folder(Root + "/" + folder);
        }

        _rig.Unlisted("b", "d");
        Assert.Equal(["b", "d"], (await _rig.AskedAsync()).Look!.Unread);
    }

    // S1, B: a card whose inode or block list can't be read.
    [Theory]
    [InlineData("a")]
    [InlineData("b")]
    [InlineData("c")]
    public async Task OneBadCardMakesNoOtherLookBad(string bad)
    {
        var files = new Dictionary<string, byte[]>();
        foreach (var card in new[] { "a", "b", "c" })
        {
            files["VMC/" + card + ".bin"] = Card("VMC/" + card + ".bin");
        }

        files.Remove("VMC/" + bad + ".bin");
        _rig.Bay.PathReadStatus = path => path == Root + "/VMC/" + bad + ".bin" ? BayWire.StatusIo : 0;
        var plan = await _rig.AskedAsync();
        Assert.Equal(["VMC/" + bad + ".bin can't be read to its end"], plan.Question!.Items);
        Assert.Equal([DeleteWay.CopyFirst], plan.Answers);
        var result = await _rig.RemoveAsync(plan);
        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        Assert.All(files, file => Assert.Equal(file.Value, Copied(result, file.Key)));
        Assert.Equal(2, _rig.OnPc().Length);
    }

    // Another PS2 at the address when Loadout connects again after an error: nothing is read from it, and nothing removed.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnotherPs2AfterAnErrorEndsIt(bool copying)
    {
        Card("VMC/a.bin");
        Card("VMC/b.bin");
        void Swaps() => _rig.Bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathRead)
            {
                _rig.Bay.ConsoleInfo = _rig.Bay.ConsoleInfo.Replace("0123456789ABCDEF", "FEDCBA9876543210", StringComparison.Ordinal);
            }
        };
        _rig.Bay.PathReadStatus = path => path == Root + "/VMC/a.bin" ? BayWire.StatusIo : 0;
        if (!copying)
        {
            Swaps();
            Assert.Equal(Ps2Texts.AnswersAt(_rig.Setup.Host), (await _rig.PlanAsync()).Refusal!.News.Headline);
            return;
        }

        var plan = await _rig.AskedAsync();
        Swaps();
        Assert.Equal(Ps2Texts.AnswersAt(_rig.Setup.Host), (await _rig.RemoveAsync(plan)).News.Headline);
        Assert.Empty(_rig.Bay.PartitionsRemoved);
        Assert.Empty(_rig.OnPc());
    }

    // ---- What the copy finds ----

    [Theory]
    [InlineData(DeleteWay.CopyFirst)]
    [InlineData(DeleteWay.WithoutCopy)]
    public async Task ACardThatReadsAgainAtTheCopyIsCopiedWhateverWasChosen(DeleteWay way)
    {
        _rig.Scene();
        var card = Card(Bionicle);
        Damaged(Bionicle, times: 2);
        var plan = await _rig.AskedAsync();
        Assert.Equal(2, plan.Answers.Count);
        var result = await _rig.RemoveAsync(plan, way);
        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        Assert.Equal(card, Copied(result, Bionicle));
        Assert.DoesNotContain("saves", result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(
            (way == DeleteWay.CopyFirst ? RoomNow + " The 4 files Loadout could copy are" : "What else was in it wasn't copied. " + RoomNow + " The file Loadout could copy is") + In(result),
            result.News.Detail);
        Assert.Equal(way == DeleteWay.CopyFirst ? 4 : 1, _rig.OnPc().Length);
    }

    [Theory]
    [InlineData(DeleteWay.CopyFirst)]
    [InlineData(DeleteWay.WithoutCopy)]
    public async Task ACopyOfACardThatReadAgainIsLookedAtBeforeTheRemove(DeleteWay way)
    {
        _rig.Scene();
        Card(Bionicle);
        Damaged(Bionicle, times: 2);
        var plan = await _rig.AskedAsync();
        _rig.StillWhole = copy => !copy.Ps2Path.EndsWith(".bin", StringComparison.Ordinal);
        Assert.Equal("+OPL2 is still on the hard disk", (await _rig.RemoveAsync(plan, way)).News.Headline);
        Assert.Empty(_rig.Bay.PartitionsRemoved);
        Assert.Empty(_rig.OnPc());
    }

    // Its yes was to a copy of that card: it stops, and the next question names it.
    [Fact]
    public async Task ACardThatFailsOnlyAtTheCopyStopsItAndIsAskedAbout()
    {
        _rig.Scene();
        Card(Bionicle);
        Card("VMC/b.bin");
        var plan = await _rig.AskedAsync();
        Damaged(Bionicle);
        var stopped = await _rig.RemoveAsync(plan);
        Assert.Equal(
            (CardNewsKind.Error, "+OPL2 is still on the hard disk",
                "Loadout couldn't read VMC/SLUS_208.18_0.bin to its end. Nothing was removed. Choose Remove partition… again: Loadout then asks about removing it without that file."),
            Said(stopped));
        Assert.Empty(_rig.Bay.PartitionsRemoved);
        Assert.Empty(_rig.OnPc());

        plan = await _rig.AskedAsync();
        Assert.Equal([BionicleName + " can't be read to its end"], plan.Question!.Items);
        Assert.Equal("+OPL2 is removed", (await _rig.RemoveAsync(plan)).News.Headline);
    }

    // The yes was to the loss of one card, not of another.
    [Fact]
    public async Task AnotherCardThatFailsAtTheCopyStopsIt()
    {
        Card("VMC/a.bin");
        Card("VMC/b.bin");
        Damaged("VMC/a.bin");
        var plan = await _rig.AskedAsync();
        Damaged("VMC/b.bin");
        var result = await _rig.RemoveAsync(plan);
        Assert.Equal("+OPL2 is still on the hard disk", result.News.Headline);
        Assert.StartsWith("Loadout couldn't read VMC/b.bin to its end. Nothing was removed.", result.News.Detail, StringComparison.Ordinal);
        Assert.Empty(_rig.Bay.PartitionsRemoved);
        Assert.Empty(_rig.OnPc());
    }

    // Only the disk's own error gives a card up: not a lost connection, a Cancel, this PC's drive or a busy PS2.
    [Theory]
    [InlineData("lost", DeleteWay.CopyFirst)]
    [InlineData("lost", DeleteWay.WithoutCopy)]
    [InlineData("cancel", DeleteWay.CopyFirst)]
    [InlineData("cancel", DeleteWay.WithoutCopy)]
    [InlineData("full", DeleteWay.WithoutCopy)]
    [InlineData("busy", DeleteWay.CopyFirst)]
    [InlineData("busy", DeleteWay.WithoutCopy)]
    public async Task ADamagedCardsCopyThatEndsOtherwiseStopsIt(string how, DeleteWay way)
    {
        _rig.Scene();
        Card("VMC/a.bin");
        Damaged("VMC/a.bin");
        var plan = await _rig.AskedAsync();
        using var stop = new CancellationTokenSource();
        _rig.Bay.BeforePathRequest = (command, path) =>
        {
            if (command != BayWire.CommandPathRead || path != Root + "/VMC/a.bin")
            {
                return;
            }

            switch (how)
            {
                case "lost":
                    _rig.Bay.HangUpOn = (command, _rig.Bay.Commands.Count(each => each == command) + 1);
                    break;
                case "cancel":
                    stop.Cancel();
                    break;
                case "busy":
                    _rig.Bay.PathReadStatus = _ => BayWire.StatusBusy;
                    break;
            }
        };
        if (how == "full")
        {
            _rig.Rig.ThroughKept = _ => new FullDrive();
        }

        var result = await _rig.RemoveAsync(plan, way, stop.Token);
        Assert.NotEqual(CardNewsKind.Ok, result.News.Kind);
        Assert.DoesNotContain("Choose Remove partition", result.News.Detail, StringComparison.Ordinal);
        Assert.Empty(_rig.Bay.PartitionsRemoved);
        Assert.True(_rig.IsListed());
        Assert.Empty(_rig.OnPc());
    }

    [Theory]
    [InlineData("new file")]
    [InlineData("bigger")]
    [InlineData("gone")]
    [InlineData("hidden")]
    public async Task WhatChangesWhileTheWholeCardsAreCopiedStays(string what)
    {
        _rig.Scene();
        Card("VMC/a.bin");
        Card("VMC/b.bin");
        Damaged("VMC/b.bin");
        var plan = await _rig.AskedAsync();
        var lists = 0;
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandPartList && ++lists == 2)
            {
                Change(what);
            }
        };
        Assert.Equal((CardNewsKind.Warn, "+OPL2 changed while Loadout copied it", "Nothing was removed. Try again."), Said(await _rig.RemoveAsync(plan)));

        // The same yes once more: it isn't as the question said now.
        Assert.Equal("+OPL2 changed since Loadout counted it", (await _rig.RemoveAsync(plan)).News.Headline);
        Assert.Empty(_rig.Bay.PartitionsRemoved);
        Assert.Empty(_rig.OnPc());
    }

    // A card that got shorter reads like a damaged one, and is the partition's change all the same.
    [Fact]
    public async Task ACardThatChangedIsNotTakenForADamagedOne()
    {
        _rig.Scene();
        Card("VMC/a.bin");
        Damaged("VMC/a.bin");
        var plan = await _rig.AskedAsync();
        _rig.Bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathRead && path == Root + "/VMC/a.bin")
            {
                _rig.Bay.PathFiles[path] = new byte[8];
            }
        };
        Assert.Equal("+OPL2 changed while Loadout copied it", (await _rig.RemoveAsync(plan)).News.Headline);
        Assert.Empty(_rig.Bay.PartitionsRemoved);
        Assert.Empty(_rig.OnPc());
    }

    // ---- After the remove was asked for ----

    [Fact]
    public async Task ARefusedRemoveKeepsTheCopiesThereAre()
    {
        _rig.Scene();
        Card("VMC/a.bin");
        Card("VMC/b.bin");
        Damaged("VMC/b.bin");
        var plan = await _rig.AskedAsync();
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandPartRemove)
            {
                _rig.Bay.PartitionVerdicts = _ => new(BayPathClass.Never, "No.");
            }
        };
        var result = await _rig.RemoveAsync(plan);
        Assert.Equal((CardNewsKind.Error, "Loadout Bay keeps +OPL2", "No. Nothing was changed. The 4 files Loadout could copy are" + In(result)), Said(result));
        Assert.Equal(4, _rig.OnPc().Length);
    }

    [Fact]
    public async Task WithNothingCopiedNoCopiesAreNamed()
    {
        Card("VMC/a.bin");
        Damaged("VMC/a.bin");
        var plan = await _rig.AskedAsync();
        _rig.Bay.PartRemoveStatus = BayWire.StatusBusy;
        var result = await _rig.RemoveAsync(plan, DeleteWay.WithoutCopy);
        Assert.Equal("+OPL2 wasn't removed", result.News.Headline);
        Assert.DoesNotContain("on this PC", result.News.Detail, StringComparison.Ordinal);
        Assert.Null(result.ShowOnPc);
    }

    // The copies are marked used before the remove: one that isn't recorded any more ends it.
    [Fact]
    public async Task CopiesOfWholeCardsThatCantBeMarkedLeaveThePartition()
    {
        Card("VMC/a.bin");
        Card("VMC/b.bin");
        Damaged("VMC/b.bin");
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
        Assert.Equal("+OPL2 is still on the hard disk", (await _rig.RemoveAsync(plan)).News.Headline);
        Assert.Empty(_rig.Bay.PartitionsRemoved);
    }

    // ---- The question's read of the cards ----

    // What must stay is told before a card is read.
    [Fact]
    public async Task WhatStaysIsToldBeforeAnyCardIsRead()
    {
        Card("VMC/a.bin");
        Damaged("VMC/a.bin");
        _rig.Bay.PathReads.Clear();
        Uses(("Loadout Bay", ["hdd0:+OPL2:pfs:/BAY/loadout-bay.elf"]));
        StartedFrom("hdd0:+OPL2/BAY/loadout-bay.elf");
        Assert.StartsWith("Loadout Bay could no longer be started", (await _rig.PlanAsync()).Off, StringComparison.Ordinal);
        HasHeader();
        StartedFrom(null);
        Assert.StartsWith("Loadout Bay can't tell where it was started from", (await _rig.PlanAsync()).Off, StringComparison.Ordinal);
        _rig.Bay.PartitionVerdicts = _ => new(BayPathClass.Never, "No.");
        Assert.Equal("No.", (await _rig.PlanAsync()).Off);
        Assert.DoesNotContain(_rig.Bay.PathReads, read => read.Path.StartsWith(Root + "/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhatLoadoutBayKeepsSinceTheQuestionStaysWithADamagedCardToo()
    {
        Card("VMC/a.bin");
        Damaged("VMC/a.bin");
        var plan = await _rig.AskedAsync();
        _rig.Bay.PartitionVerdicts = _ => new(BayPathClass.Never, "No.");
        Assert.Equal("Loadout Bay keeps +OPL2", (await _rig.RemoveAsync(plan, DeleteWay.WithoutCopy)).News.Headline);
        Assert.Empty(_rig.Bay.PartitionsRemoved);
    }

    [Theory]
    [InlineData(BayWire.StatusBusy)]
    [InlineData(BayWire.StatusNotFound)]
    public async Task ACardThatFailsOtherwiseGivesNoQuestion(int status)
    {
        Card("VMC/a.bin");
        _rig.Bay.PathReadStatus = _ => status;
        var plan = await _rig.PlanAsync();
        Assert.Equal((null, "Loadout couldn't count what's in +OPL2"), (plan.Question, plan.Refusal?.News.Headline));
        Assert.EndsWith("Nothing was removed.", plan.Refusal!.News.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALostConnectionOrACancelWhileTheCardsAreReadGivesNoQuestion(bool cancel)
    {
        Card("VMC/a.bin");
        using var stop = new CancellationTokenSource();
        _rig.Bay.Commands.Clear();
        _rig.Bay.HangUpOn = cancel ? null : (BayWire.CommandPathRead, 1);
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandPathRead && cancel)
            {
                stop.Cancel();
            }
        };
        var plan = await _rig.PlanAsync(ct: stop.Token);
        Assert.Null(plan.Question);
        Assert.Equal(cancel ? "Nothing was removed" : "Loadout couldn't count what's in +OPL2", plan.Refusal?.News.Headline);
    }

    // ---- Room on this PC ----

    // A damaged card is tried once more, whatever is chosen, so it needs its room too.
    [Theory]
    [InlineData(100_000, true, null)]
    [InlineData(50_000, true, "There isn't room")]
    [InlineData(200_000, false, null)]
    [InlineData(100_000, false, "There isn't room")]
    public async Task TheCardsAlwaysNeedTheirRoom(int free, bool damaged, string? refused)
    {
        _rig.Scene();
        Card("VMC/a.bin");
        if (damaged)
        {
            Damaged("VMC/a.bin");
        }

        _rig.Rig.Free = free;
        var plan = await _rig.PlanAsync();
        if (refused is not null)
        {
            Assert.StartsWith(refused, plan.Refusal?.News.Headline, StringComparison.Ordinal);
            return;
        }

        Assert.NotNull(plan.Question);
        Assert.Equal(damaged, plan.Question.NoteWarns);
        if (damaged)
        {
            Assert.False(plan.Question.Show!(FileAnswer.Yes).CanConfirm);
            Assert.True(plan.Question.Show(Second).CanConfirm);
        }
    }

    // One more try at a card nothing may come of is what the room is for (M7).
    [Fact]
    public async Task WithoutRoomForOneMoreTryItSaysWhatItIsFor()
    {
        Card("VMC/a.bin");
        Damaged("VMC/a.bin");
        _rig.Rig.Free = 50_000;
        var news = (await _rig.PlanAsync()).Refusal!.News;
        Assert.StartsWith("There isn't room on ", news.Headline, StringComparison.Ordinal);
        Assert.Equal("Loadout tries once more to copy what couldn't be read. That needs 72 KB, and 49 KB is free there. Nothing was removed. Make room there, or choose another files backups folder in Settings.", news.Detail);
    }

    // ---- Files in OPL's VMC folder that aren't cards (M3) ----

    [Fact]
    public async Task PartsOfAnotherKindOfCardAreCalledFiles()
    {
        Card("VMC/a.bin");
        foreach (var part in new[] { "f1", "f2", "f3" })
        {
            Card("VMC/Mcd001.ps2/BESLES-1/" + part);
        }

        Damaged("VMC/Mcd001.ps2/BESLES-1/f3");
        var plan = await _rig.AskedAsync();
        Assert.Contains(" Loadout can't copy 1 of the 4 files in its VMC folder to this PC: it's gone for good, with any saves in it.", plan.Question!.Body, StringComparison.Ordinal);
        Assert.Equal(["VMC/Mcd001.ps2/BESLES-1/f3 can't be read to its end"], plan.Question.Items);
        Assert.StartsWith("VMC/Mcd001.ps2/BESLES-1/f3 is gone for good, with any saves in it. ", (await _rig.RemoveAsync(plan)).News.Detail, StringComparison.Ordinal);
    }

    // PFS answers -EINVAL for a block list that makes no sense (M4).
    [Fact]
    public async Task AnInvalidAnswerForACardsBytesIsDamageToo()
    {
        var b = Card("VMC/b.bin");
        Card("VMC/a.bin");
        _rig.Bay.PathReadStatus = path => path == Root + "/VMC/a.bin" ? BayWire.StatusInvalid : 0;
        var plan = await _rig.AskedAsync();
        Assert.Equal(["VMC/a.bin can't be read to its end"], plan.Question!.Items);
        var result = await _rig.RemoveAsync(plan);
        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        Assert.Equal(b, Copied(result, "VMC/b.bin"));
    }

    // A drive that takes a minute and a half to give a sector up is waited for (M5), one that never answers isn't.
    [Theory]
    [InlineData(100, true)]
    [InlineData(200, false)]
    public async Task ADriveThatIsSlowToGiveUpIsWaitedFor(int seconds, bool asked)
    {
        Card("VMC/a.bin");
        _rig.Bay.PathReadStatus = _ => BayWire.StatusIo;
        _rig.Bay.Takes = (command, _) => TimeSpan.FromSeconds(command == BayWire.CommandPathRead ? seconds : 0);
        var plan = await _rig.PlanAsync();
        Assert.Equal(asked, plan.Question is not null);
        if (asked)
        {
            Assert.Equal("+OPL2 is removed", (await _rig.RemoveAsync(plan, DeleteWay.WithoutCopy)).News.Headline);
        }
    }

    // ---- The rest ----

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task AnotherPs2WhereACardIsDamagedLosesNothing(int connection)
    {
        _rig.Scene();
        Card("VMC/a.bin");
        Damaged("VMC/a.bin");
        var plan = await _rig.AskedAsync();
        _connections = 0;
        var looks = 0;
        _rig.Bay.BeforeCommand = command =>
        {
            looks += command == BayWire.CommandPartList ? 1 : 0;
            if (command == BayWire.CommandConsoleInfo && looks == connection - 1)
            {
                _rig.Bay.ConsoleInfo = _rig.Bay.ConsoleInfo.Replace("0123456789ABCDEF", "FEDCBA9876543210", StringComparison.Ordinal);
            }
        };
        Assert.Equal(Ps2Texts.AnswersAt(_rig.Setup.Host), (await _rig.RemoveAsync(plan)).News.Headline);
        Assert.Empty(_rig.Bay.PartitionsRemoved);
        Assert.Empty(_rig.OnPc());
    }

    // In the smallest window the status shows two lines of it, beside a button: what is gone stands there whole, however much that is, in numbers where
    // the names would take more. They follow, for the tooltip and the log.
    [Fact]
    public void WhatIsGoneStandsFirstAndIsShort()
    {
        string[] Cards(int count) => [.. Enumerable.Range(1, count).Select(i => "A game with a rather long title " + i + " (VMC/SLUS_208.1" + i + "_0.bin)")];
        string Detail(int cards, bool only, int files, int others, DeleteWay way, int unread, bool header) => FilesTexts.PartitionRemovedForGood(
            "+OPL2", 8192, @"C:\Copies", 12, Cards(cards), only, [.. Enumerable.Range(1, files).Select(i => "Some folder/file " + i + ".cfg")], others, way, unread, header).Detail;

        const string After = " " + RoomNow + " The 12 files Loadout could copy are on this PC, in C:\\Copies.";
        Assert.Equal("The saves on " + Cards(1)[0] + " are gone for good." + After, Detail(1, true, 0, 0, DeleteWay.CopyFirst, 0, false));
        Assert.Equal(
            "Gone for good: the saves on 5 memory cards." + After + " Not on this PC: " + string.Join(", ", Cards(3)) + " and 2 more.", Detail(5, true, 0, 0, DeleteWay.CopyFirst, 0, false));
        Assert.StartsWith("Gone for good: 4 files of OPL's VMC folder and what else was in it. ", Detail(4, false, 0, 3, DeleteWay.WithoutCopy, 0, false), StringComparison.Ordinal);
        Assert.StartsWith(
            "Gone for good: the saves on 2 memory cards, 1 file that couldn't be read, 1 other item and 1 folder that couldn't be read. ", Detail(2, true, 1, 1, DeleteWay.CopyFirst, 1, false), StringComparison.Ordinal);

        // Nobody chose a copy, and nothing in it has a name to tell.
        Assert.Equal(
            "Nothing in it was copied to this PC. What was in the folder Loadout couldn't read is gone, too. " + RoomNow,
            FilesTexts.PartitionRemovedForGood("+OPL2", 8192, null, 0, [], true, [], 3, DeleteWay.WithoutCopy, 1, false).Detail);

        // The most there can be: drawn at 960 x 640 beside "Show on this PC", it ends on the second line, which has 11 characters left.
        const string Most = "Gone for good: the saves on 12 memory cards, 12 files that couldn't be read, 12 other items, 12 folders that couldn't be read and the program in its header.";
        Assert.StartsWith(Most + After, Detail(12, true, 12, 12, DeleteWay.CopyFirst, 12, true), StringComparison.Ordinal);
        Assert.InRange(Most.Length, 0, 156);
    }

    // What the two lines have no room for is the middle of the path, never its end, which is the partition's name: Loadout's folder may be anywhere.
    [Fact]
    public void ThePathOfTheCopiesKeepsItsEnd()
    {
        const string Far = @"D:\Backups\Everything of my consoles\Loadout\PS2 Files\Deleted\2026-12-25\LOADOUT TEST";
        const string Short = @" on this PC, in D:\Backups\…\LOADOUT TEST.";
        Assert.Equal(RoomNow + " Its files are" + Short, FilesTexts.PartitionRemoved("LOADOUT TEST", 8192, Far, 3, 0, false).Detail);
        Assert.Equal(RoomNow + " The 3 files Loadout could copy are" + Short, FilesTexts.PartitionRemovedForGood("LOADOUT TEST", 8192, Far, 3, [], true, [], 0, DeleteWay.CopyFirst, 0, false).Detail);
        var kept = FilesTexts.NotRemoved("LOADOUT TEST", "No");
        Assert.Equal("No. The copies of its files are" + Short, FilesTexts.WithCopies(kept, Far, null).Detail);
        Assert.Equal("No. The file Loadout could copy is" + Short, FilesTexts.WithCopies(kept, Far, 1).Detail);

        // In Documents, where it is unless a person chose another folder, there is room for all of it.
        var usual = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PS2 Files", "Deleted", "2026-12-25", "LOADOUT TEST");
        Assert.EndsWith(@"\PS2 Files\Deleted\2026-12-25\LOADOUT TEST.", FilesTexts.PartitionRemoved("LOADOUT TEST", 8192, usual, 3, 0, false).Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EveryLostCardIsNamedInTheResult()
    {
        Card(Bionicle);
        Card("VMC/b.bin");
        Card("VMC/c.bin");
        Damaged(Bionicle);
        Damaged("VMC/c.bin");
        Assert.StartsWith("The saves on " + BionicleName + " and VMC/c.bin are gone for good. " + RoomNow + " The file Loadout could copy is on this PC, in ", (await _rig.RemoveAsync(await _rig.AskedAsync())).News.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFolderThatMayHoldCardsHiddenByItsNameIsTold()
    {
        _rig.Scene();
        Card("VMC/a.bin");
        Damaged("VMC/a.bin");
        _rig.Bay.PathFolders.Add(Bad("APPS"));
        _rig.Bay.PathFiles[Bad("APPS") + "/x"] = [1];
        Assert.Contains(" Such an item may be a folder with OPL's memory cards.", (await _rig.AskedAsync()).Question!.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AHalfRemovedPartitionWithADamagedCardSaysToRemoveItAgain()
    {
        Card("VMC/a.bin");
        Damaged("VMC/a.bin");
        var plan = await _rig.AskedAsync();
        _rig.Bay.PartRemoveStatus = BayWire.StatusIo;
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandPartRepair)
            {
                _rig.Opens(Name, opens: false);
            }
        };
        Assert.Equal("Removing +OPL2 didn't finish", (await _rig.RemoveAsync(plan, DeleteWay.WithoutCopy)).News.Headline);
    }

    [Fact]
    public async Task ItsRecordsAreClosedAfterARemoveForGood()
    {
        var key = _rig.Setup.Info.ConsoleKey!;
        _rig.Rig.Records.Open(new FilesRecord(0, key, FilesChange.Write, Root + "/open", null, null, null, 100, null, null, null, _rig.Rig.Clock.GetUtcNow(), PlaceMark.None));
        Card("VMC/a.bin");
        Damaged("VMC/a.bin");
        await _rig.RemoveAsync(await _rig.AskedAsync(), DeleteWay.WithoutCopy);
        Assert.Empty(_rig.Rig.Store.Changes(key));
    }

    // Any file in OPL's own VMC folders is read for the question, and no other folder is taken for one.
    [Theory]
    [InlineData("OPL/VMC/other", true)]
    [InlineData("vmc/other", true)]
    [InlineData("VMC2/other", false)]
    [InlineData("OPL/VMC2/other", false)]
    [InlineData("VMC2/a.bin", false)]
    public async Task WhatOplsOwnFoldersHoldIsReadForTheQuestion(string file, bool read)
    {
        Card(file);
        Damaged(file);
        var plan = await _rig.AskedAsync();
        Assert.Equal(read ? [file] : [], ReadPaths());
        Assert.Equal(read, plan.Question!.Title == "Remove +OPL2 for good?");
    }

    // Beside OPL's own folder one whose name only begins as its does is another.
    [Fact]
    public async Task AFolderNamedLikeOplsIsAnother()
    {
        Card("VMC/a.bin");
        Card("VMC2/other");
        Damaged("VMC2/other");
        var plan = await _rig.AskedAsync();
        Assert.Equal(["VMC/a.bin"], ReadPaths());
        Assert.Equal("Remove +OPL2 and its 2 files?", plan.Question!.Title);
    }

    [Fact]
    public async Task WithoutACopyOfTheRestNoEmptyFoldersAreMade()
    {
        _rig.Scene();
        Card("VMC/a.bin");
        Damaged("VMC/a.bin", times: 2);
        var result = await _rig.RemoveAsync(await _rig.AskedAsync(), DeleteWay.WithoutCopy);
        Assert.Equal(["VMC"], Directory.GetDirectories(result.ShowOnPc!, "*", SearchOption.AllDirectories).Select(Path.GetFileName));
    }

    // ---- An ordinary file that can't be read ----

    private RemovalAgain? _again;

    private async Task<RemovalPlan> AskedAgainAsync(FilesResult result)
    {
        Assert.NotNull(result.AgainRemove);
        _again = result.AgainRemove;
        var plan = await _rig.PlanAsync(before: _again);
        Assert.True(plan.Question is not null, plan.Off ?? plan.Refusal?.News.ToString());
        return plan;
    }

    // The copy finds all of them in one go, takes everything back, and the next question names them.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FilesThatCantBeReadAreFoundByTheCopyAndNamedByTheNextQuestion(bool card)
    {
        var files = _rig.Scene();
        if (card)
        {
            files["VMC/z.bin"] = Card("VMC/z.bin");
        }

        Card("CFG/a.cfg");
        Card("CFG/b.cfg");
        Damaged("CFG/a.cfg");
        Damaged("CFG/b.cfg");
        var stopped = await _rig.RemoveAsync(await _rig.AskedAsync());
        Assert.Equal(
            (CardNewsKind.Error, "+OPL2 is still on the hard disk",
                "Loadout couldn't read CFG/a.cfg and CFG/b.cfg to their end. Nothing was removed. Choose Remove partition… again: Loadout then asks about removing it without those files."),
            Said(stopped));
        Assert.True(stopped is { ReadAgain: true, DiskChanged: true, ShowOnPc: null });
        Assert.Empty(_rig.Bay.PartitionsRemoved);
        Assert.Empty(_rig.OnPc());

        _rig.Bay.PathReads.Clear();
        var plan = await AskedAgainAsync(stopped);
        string[] read = card ? ["CFG/a.cfg", "CFG/b.cfg", "VMC/z.bin"] : ["CFG/a.cfg", "CFG/b.cfg"];
        Assert.Equal(read, ReadPaths().Order(StringComparer.Ordinal));
        var question = plan.Question!;
        Assert.Equal(("Remove +OPL2 for good?", "_Remove for good", true), (question.Title, question.Confirm, question.CancelIsDefault));
        Assert.Equal(["CFG/a.cfg can't be read to its end", "CFG/b.cfg can't be read to its end"], question.Items);
        Assert.Contains(" Loadout can't copy 2 files in it to this PC: they're gone for good.", question.Body, StringComparison.Ordinal);
        Assert.Equal(card, question.Body.Contains("saves", StringComparison.Ordinal));
        Assert.EndsWith(TryFirst + LeaveOn, question.Body, StringComparison.Ordinal);
        Assert.Equal(card ? [DeleteWay.CopyFirst] : [DeleteWay.CopyFirst, DeleteWay.WithoutCopy], plan.Answers);

        var result = await _rig.RemoveAsync(plan);
        Assert.Equal(
            (CardNewsKind.Ok, "+OPL2 is removed",
                "CFG/a.cfg and CFG/b.cfg couldn't be read and are gone for good. " + RoomNow + " The " + files.Count + " files Loadout could copy are" + In(result)),
            Said(result));
        Assert.Equal(files.Count, _rig.OnPc().Length);
        Assert.All(files, file => Assert.Equal(file.Value, Copied(result, file.Key)));
    }

    // With damaged cards beside them each is said to be what it is.
    [Fact]
    public async Task FilesAndCardsAreToldApart()
    {
        _rig.Scene();
        Card("VMC/a.bin");
        Card("VMC/b.bin");
        Card("notes.txt");
        Damaged("VMC/a.bin");
        Damaged("notes.txt");
        var plan = await AskedAgainAsync(await _rig.RemoveAsync(await _rig.AskedAsync()));
        Assert.Equal(["VMC/a.bin can't be read to its end", "notes.txt can't be read to its end"], plan.Question!.Items);
        Assert.Contains(" Loadout can't copy 1 of the 2 memory cards in it to this PC: its saves are gone for good. Loadout can't copy 1 other file in it to this PC: it's gone for good.", plan.Question.Body, StringComparison.Ordinal);
        var result = await _rig.RemoveAsync(plan);
        Assert.StartsWith("The saves on VMC/a.bin are gone for good. notes.txt couldn't be read and is gone for good. " + RoomNow + " The 4 files", result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(4, _rig.OnPc().Length);
    }

    [Fact]
    public void OneOtherFileIsNotCounted()
    {
        Assert.StartsWith("Copy its other file to this PC first (", FilesTexts.RemoveChoice(DeleteWay.CopyFirst, 2, 1, 5, TimeSpan.Zero), StringComparison.Ordinal);
        Assert.StartsWith("Copy its other 2 files to this PC first (", FilesTexts.RemoveChoice(DeleteWay.CopyFirst, 3, 2, 5, TimeSpan.Zero), StringComparison.Ordinal);
        Assert.Equal("Loadout copies its other file to this PC first.", FilesTexts.OthersCopiedFirst(1, 2, TimeSpan.Zero));
    }

    // Read again for the question: one that reads by then is copied as any other, and nothing is for good.
    [Fact]
    public async Task AFileThatReadsForTheNextQuestionIsCopied()
    {
        var files = _rig.Scene();
        Damaged("APPS/x.elf");
        var stopped = await _rig.RemoveAsync(await _rig.AskedAsync());
        _rig.Bay.FailReads(Root + "/APPS/x.elf", 0, times: 0);
        var plan = await AskedAgainAsync(stopped);
        Assert.Equal("Remove +OPL2 and its 3 files?", plan.Question!.Title);
        var result = await _rig.RemoveAsync(plan);
        Assert.All(files, file => Assert.Equal(file.Value, Copied(result, file.Key)));
    }

    // And one that reads only at the copy: tried once more there, also where there was no choice.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ANamedFileThatReadsAtTheCopyIsCopied(bool alone)
    {
        if (!alone)
        {
            _rig.Scene();
        }

        var bytes = Card("a.txt");
        Damaged("a.txt", times: 4);
        var plan = await AskedAgainAsync(await _rig.RemoveAsync(await _rig.AskedAsync()));
        Assert.Equal(alone ? [DeleteWay.WithoutCopy] : [DeleteWay.CopyFirst, DeleteWay.WithoutCopy], plan.Answers);
        var result = await _rig.RemoveAsync(plan, plan.Answers[0]);
        Assert.Equal(bytes, Copied(result, "a.txt"));
        Assert.DoesNotContain("gone for good", result.News.Detail, StringComparison.Ordinal);
    }

    // A yes to a remove without a copy is one to the loss of every ordinary file: none is tried again.
    [Fact]
    public async Task WithoutACopyANamedFileIsntTriedAgain()
    {
        _rig.Scene();
        Damaged("APPS/x.elf");
        var plan = await AskedAgainAsync(await _rig.RemoveAsync(await _rig.AskedAsync()));
        _rig.Bay.PathReads.Clear();
        var result = await _rig.RemoveAsync(plan, DeleteWay.WithoutCopy);
        Assert.Equal((CardNewsKind.Ok, "Nothing in it was copied to this PC. " + RoomNow), (result.News.Kind, result.News.Detail));
        Assert.Empty(ReadPaths());
    }

    // The yes was to the loss of the files named: another that fails asks again, and the first stay known.
    [Fact]
    public async Task AnotherFileThatFailsAtTheSecondCopyAsksAgain()
    {
        _rig.Scene();
        Damaged("APPS/x.elf");
        var plan = await AskedAgainAsync(await _rig.RemoveAsync(await _rig.AskedAsync()));
        _rig.Bay.FailReads(Root + "/readme.txt", 3);
        var stopped = await _rig.RemoveAsync(plan);
        Assert.Contains("couldn't read readme.txt to its end. Nothing was removed.", stopped.News.Detail, StringComparison.Ordinal);
        Assert.Empty(_rig.Bay.PartitionsRemoved);
        Assert.Empty(_rig.OnPc());
        plan = await AskedAgainAsync(stopped);
        Assert.Equal(["APPS/x.elf can't be read to its end", "readme.txt can't be read to its end"], plan.Question!.Items.Order(StringComparer.Ordinal));
        Assert.Equal(CardNewsKind.Ok, (await _rig.RemoveAsync(plan)).News.Kind);
    }

    // What is remembered is of this PS2, this partition and the file as it was listed: else the usual question comes, and the copy finds out.
    [Theory]
    [InlineData("ps2")]
    [InlineData("partition")]
    [InlineData("size")]
    [InlineData("date")]
    [InlineData("gone")]
    public async Task WhatIsRememberedHoldsForThatVeryFile(string what)
    {
        _rig.Scene();
        Damaged("readme.txt", times: int.MaxValue);
        _rig.Bay.FailReads(Root + "/readme.txt", 3);
        var again = (await _rig.RemoveAsync(await _rig.AskedAsync())).AgainRemove!;
        switch (what)
        {
            case "ps2":
                again = again with { ConsoleKey = "another" };
                break;
            case "partition":
                again = again with { Partition = new Place(PlaceKind.Partition, "+MEDIA") };
                break;
            case "size":
                _rig.Bay.PathFiles[Root + "/readme.txt"] = new byte[31];
                break;
            case "date":
                _rig.Bay.PathDates[Root + "/readme.txt"] = _rig.Bay.PathClock.AddMinutes(2);
                break;
            default:
                _rig.Bay.PathFiles.Remove(Root + "/readme.txt");
                break;
        }

        _rig.Bay.PathReads.Clear();
        var plan = await _rig.PlanAsync(before: again);
        Assert.StartsWith("Remove +OPL2 and its ", plan.Question!.Title, StringComparison.Ordinal);
        Assert.DoesNotContain("for good", plan.Question.Title, StringComparison.Ordinal);
        Assert.Empty(ReadPaths());
    }

    // Only the disk's own error: the file is named by nothing else, and nothing else lets it go.
    [Theory]
    [InlineData("lost")]
    [InlineData("cancel")]
    [InlineData("busy")]
    [InlineData("full")]
    [InlineData("changed")]
    public async Task ANamedFilesCopyThatEndsOtherwiseStopsIt(string how)
    {
        _rig.Scene();
        Damaged("APPS/x.elf");
        var plan = await AskedAgainAsync(await _rig.RemoveAsync(await _rig.AskedAsync()));
        using var stop = new CancellationTokenSource();
        _rig.Bay.BeforePathRequest = (command, path) =>
        {
            if (command != BayWire.CommandPathRead || path != Root + "/APPS/x.elf")
            {
                return;
            }

            switch (how)
            {
                case "lost":
                    _rig.Bay.HangUpOn = (command, _rig.Bay.Commands.Count(each => each == command) + 1);
                    break;
                case "cancel":
                    stop.Cancel();
                    break;
                case "busy":
                    _rig.Bay.PathReadStatus = _ => BayWire.StatusBusy;
                    break;
                case "changed":
                    _rig.Bay.PathFiles[path] = new byte[8];
                    break;
            }
        };
        _rig.Rig.ThroughKept = how == "full" ? _ => new FullDrive() : _rig.Rig.ThroughKept;
        var result = await _rig.RemoveAsync(plan, DeleteWay.CopyFirst, stop.Token);
        Assert.NotEqual(CardNewsKind.Ok, result.News.Kind);
        Assert.Null(result.AgainRemove);
        Assert.Empty(_rig.Bay.PartitionsRemoved);
        Assert.Empty(_rig.OnPc());
    }

    [Theory]
    [InlineData("copy")]
    [InlineData("mark")]
    [InlineData("look")]
    public async Task WhatIsCopiedBesideANamedFileIsStillChecked(string what)
    {
        _rig.Scene();
        Damaged("APPS/x.elf");
        var plan = await AskedAgainAsync(await _rig.RemoveAsync(await _rig.AskedAsync()));
        if (what == "copy")
        {
            _rig.StillWhole = copy => !copy.Ps2Path.EndsWith("readme.txt", StringComparison.Ordinal);
        }

        var lists = 0;
        _rig.Bay.BeforeCommand = command =>
        {
            if (command != BayWire.CommandPartList || ++lists != 2)
            {
                return;
            }

            if (what == "look")
            {
                Change("new file");
            }
            else if (what == "mark")
            {
                var kept = _rig.Rig.Store.Batch(_rig.Rig.Store.Copies(Root, _rig.Setup.Info.ConsoleKey!, null, null)[0].Batch)!;
                _rig.Rig.Store.Remove(kept.Files.Select(file => file.Id), []);
            }
        };
        Assert.NotEqual(CardNewsKind.Ok, (await _rig.RemoveAsync(plan)).News.Kind);
        Assert.Empty(_rig.Bay.PartitionsRemoved);
    }

    // After one that fails nothing is written to this PC any more: the rest is only read.
    [Fact]
    public async Task AfterAFileThatFailsTheRestIsOnlyRead()
    {
        Card("a.txt");
        Card("b.txt");
        Card("c.txt");
        Damaged("b.txt");
        var plan = await _rig.AskedAsync();
        var written = 0;
        _rig.Rig.ThroughKept = file =>
        {
            written++;
            return file;
        };
        _rig.Bay.PathReads.Clear();
        await _rig.RemoveAsync(plan);
        Assert.Equal(["a.txt", "b.txt", "c.txt"], ReadPaths());

        // a.txt, and b.txt twice.
        Assert.Equal(3, written);
    }

    // ---- Anything, cut anywhere ----

    public static TheoryData<int> FileSeeds() => [.. Enumerable.Range(4800, 60)];

    /// <summary>
    /// Any files, some never readable, some only for a while, and something going wrong at a random command of the first remove; asked and
    /// answered again as the news say, a few times over: it ends in a remove, with every file that reads whole on this PC, and every
    /// other named in the question answered.
    /// </summary>
    [Theory]
    [MemberData(nameof(FileSeeds))]
    public async Task EveryFileIsCopiedOrNamed(int seed)
    {
        var random = new Random(seed);
        string[] folders = ["", "A/", "A/VMC/", "VMC/", "CFG/"];
        var (bad, forAWhile) = (new HashSet<string>(), new HashSet<string>());
        for (var i = random.Next(2, 8); i > 0; i--)
        {
            var inner = folders[random.Next(folders.Length)] + "f" + i + (random.Next(2) == 0 ? ".bin" : ".ps2");
            Card(inner, 66_001 + random.Next(9_000));
            var kind = random.Next(4);
            if (kind == 0)
            {
                Damaged(inner);
                bad.Add(inner);
            }
            else if (kind == 1)
            {
                Damaged(inner, random.Next(1, 7));
                forAWhile.Add(inner);
            }
        }

        var had = _rig.Bay.PathFiles.ToDictionary();
        using var stop = new CancellationTokenSource();
        var (at, what, count) = (random.Next(1, 60), random.Next(5), 0);
        RemovalAgain? again = null;
        for (var round = 0; round < 12; round++)
        {
            var plan = await _rig.PlanAsync(before: again);
            Assert.True(plan.Question is not null, plan.Off ?? plan.Refusal?.News.ToString());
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
                }
            };
            var result = await _rig.RemoveAsync(plan, plan.Answers[0], stop.IsCancellationRequested ? CancellationToken.None : stop.Token);
            _rig.Bay.BeforeCommand = null;
            _rig.Bay.HangUpOn = null;
            again = result.AgainRemove ?? again;
            if (result.News.Headline.StartsWith("Loadout doesn't know", StringComparison.Ordinal))
            {
                // The remove was asked for and its answer lost: the copies stay.
                Assert.NotNull(result.ShowOnPc);
                return;
            }

            if (_rig.Bay.PartitionsRemoved.IsEmpty)
            {
                Assert.NotEqual(CardNewsKind.Ok, result.News.Kind);
                Assert.Empty(_rig.OnPc());
                continue;
            }

            var named = had.Keys.Where(path => !_rig.OnPc().Contains("+OPL2/" + path[(Root.Length + 1)..])).Select(path => path[(Root.Length + 1)..]).ToList();
            Assert.All(named, name => Assert.Contains(plan.Question.Items, line => line.StartsWith(name + " can't be read to its end", StringComparison.Ordinal)));

            // One that fails for a while may do so at each try of the question and of the copy.
            Assert.Subset(named.ToHashSet(), bad.ToHashSet());
            Assert.Subset(bad.Concat(forAWhile).ToHashSet(), named.ToHashSet());
            if (result.ShowOnPc is not null)
            {
                Assert.All(_rig.OnPc(), copy => Assert.Equal(had["hdd0:" + copy], Copied(result, copy["+OPL2/".Length..])));
            }

            return;
        }

        Assert.Fail("It never ended.");
    }

    public static TheoryData<int> CardSeeds() => [.. Enumerable.Range(3600, 60)];

    /// <summary>
    /// Cards that read whole (0, 3), never (1), at the second try only (2), not any more once asked about (5), or of 4 GB or more (4),
    /// beside a name left out, other files and a folder that can't be listed, with something going wrong at a random command: the remove
    /// is asked for only with every card that reads on this PC whole, and every other named in its question.
    /// </summary>
    [Theory]
    [MemberData(nameof(CardSeeds))]
    public async Task NoSavesEverGoUntold(int seed)
    {
        static bool IsCard(string inner) => inner.Contains("VMC/", StringComparison.OrdinalIgnoreCase);

        var random = new Random(seed);
        string[] folders = ["VMC/", "VMC/", "OPL/VMC/", "A/vmc/", "A/", ""];
        var kinds = new Dictionary<string, int>();
        for (var i = random.Next(1, 7); i > 0; i--)
        {
            var inner = folders[random.Next(folders.Length)] + "f" + i + ".bin";
            var kind = kinds[inner] = IsCard(inner) ? random.Next(5) : 0;
            if (kind == 4)
            {
                _rig.Rig.PutSize(Root + "/" + inner, 5 * Gb);
                continue;
            }

            Card(inner, 66_001 + random.Next(9_000));
            if (kind is 1 or 2)
            {
                Damaged(inner, kind == 1 ? int.MaxValue : 2);
            }
        }

        var hidden = random.Next(4) == 0;
        if (hidden)
        {
            _rig.Rig.Folder(Root + "/VMC");
            _rig.Bay.PathFiles[Bad("VMC")] = [1];
        }

        var unread = random.Next(4) == 0;
        if (unread)
        {
            _rig.Rig.Folder(Root + "/bad");
            _rig.Unlisted("bad");
        }

        var plan = await _rig.AskedAsync();
        var question = plan.Question!;
        Assert.Equal(hidden || (unread && kinds.Keys.Any(IsCard)) || kinds.Values.Any(kind => kind is 1 or 2 or 4), question.Title == "Remove +OPL2 for good?");
        Assert.Equal(kinds.Any(file => IsCard(file.Key) && file.Value is 0 or 3), plan.Answers.All(each => each == DeleteWay.CopyFirst));
        foreach (var (inner, kind) in kinds.ToList())
        {
            Assert.Equal(kind is 1 or 2 or 4, question.Items.Any(line => line.StartsWith(inner + " ", StringComparison.Ordinal)));
            if (kind == 3 && random.Next(4) == 0)
            {
                Damaged(inner);
                kinds[inner] = 5;
            }
        }

        var had = _rig.Bay.PathFiles.ToDictionary();
        var way = plan.Answers[random.Next(plan.Answers.Count)];
        using var stop = new CancellationTokenSource();
        var (at, what, count, came) = (random.Next(1, 60), random.Next(7), 0, false);
        string[]? onPc = null;
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandPartRemove)
            {
                onPc = _rig.OnPc();
            }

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
                case 3 when command == BayWire.CommandPathRead:
                    came = true;
                    _rig.Bay.PathFiles[Root + "/came"] = [9];
                    break;
                case 4:
                    _rig.Bay.PartRemoveStatus = BayWire.StatusIo;
                    break;
                case 5:
                    _rig.Bay.FailListingAfter(random.Next(1, 5));
                    break;
            }
        };

        var result = await _rig.RemoveAsync(plan, way, stop.Token);
        _rig.Bay.BeforeCommand = null;
        if (onPc is null)
        {
            Assert.True(_rig.IsListed());
            Assert.NotEqual(CardNewsKind.Ok, result.News.Kind);
            Assert.Empty(_rig.OnPc());
            return;
        }

        // It was asked for: what was on this PC by then is there still, and is all that could be.
        Assert.False(came);
        Assert.DoesNotContain(5, kinds.Values);
        Assert.Equal(onPc, _rig.OnPc());
        Assert.Equal(onPc.Length > 0, result.ShowOnPc is not null);
        foreach (var (inner, kind) in kinds)
        {
            var copied = onPc.Contains("+OPL2/" + inner);
            Assert.Equal(kind is not (1 or 4) && (way == DeleteWay.CopyFirst || IsCard(inner)), copied);
            if (copied)
            {
                Assert.Equal(had[Root + "/" + inner], Copied(result, inner));
            }
            else if (IsCard(inner) && result.News.Kind == CardNewsKind.Ok)
            {
                Assert.Contains("gone for good", result.News.Detail, StringComparison.OrdinalIgnoreCase);
            }
        }
    }
}
