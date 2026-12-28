using Loadout.Bay;
using Loadout.Cards;
using static Loadout.Files.PartitionRig;

namespace Loadout.Files;

/// <summary>Remove partition… with what is or may be a memory card or a save outside OPL's own VMC folder (<see cref="SavesRule"/>).</summary>
public sealed partial class PartitionRemovalTests
{
    // Always copied first, and named.
    [Theory]
    [InlineData("A/VMC/Mcd001.ps2", "A/VMC/Mcd001.ps2")]
    [InlineData("A/VMC/notes.txt", "A/VMC/notes.txt")]
    [InlineData("saves/Mcd001.ps2", "saves/Mcd001.ps2")]
    [InlineData("POPS/Crash/SLOT0.VMC", "POPS/Crash/SLOT0.VMC")]
    [InlineData("ff.psu", "ff.psu")]
    [InlineData("ff.psu.bak", "ff.psu.bak")]
    [InlineData("BESLES-50330RESI/icon.sys", "BESLES-50330RESI")]
    [InlineData("a.srm", "a.srm")]
    [InlineData("VMC old/SLES_544.39_0.bin", "VMC old/SLES_544.39_0.bin", 8 << 20)]
    [InlineData("SLES_544.39_0.bin.bak", "SLES_544.39_0.bin.bak", (8 << 20) / 512 * 528)]
    public async Task WhatMayHoldSavesIsAlwaysCopiedFirst(string file, string named, int size = 70_000)
    {
        _rig.Scene();
        Assert.Equal(2, (await _rig.AskedAsync()).Answers.Count);

        var bytes = Card(file, size);
        var plan = await _rig.AskedAsync();

        Assert.Equal([DeleteWay.CopyFirst], plan.Answers);
        Assert.Empty(plan.Question!.Choices);
        Assert.Contains(" " + named + " may hold saves.", plan.Question.Body, StringComparison.Ordinal);
        Assert.Contains(" to this PC first", plan.Question.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("Its VMC folder", plan.Question.Body, StringComparison.Ordinal);
        Assert.Equal(bytes, Copied(await _rig.RemoveAsync(plan), file));
    }

    // Nothing says so of other files.
    [Theory]
    [InlineData("A/VMC2/notes.txt")]
    [InlineData("A/card.bin")]
    [InlineData("A/icon.sys.txt")]
    public async Task AnyOtherFileMayGoWithoutACopy(string file)
    {
        _rig.Scene();
        Card(file);
        var question = (await _rig.AskedAsync()).Question!;
        Assert.Equal(2, question.Choices.Count);
        Assert.DoesNotContain("saves", question.Body, StringComparison.Ordinal);
    }

    // With OPL's cards beside them both are told; what isn't in the VMC folder isn't said to be.
    [Fact]
    public async Task BesideOplsCardsBothAreTold()
    {
        Card("VMC/a.bin");
        Card("saves/Mcd001.ps2");
        var body = (await _rig.AskedAsync()).Question!.Body;
        Assert.Contains(" Its VMC folder holds OPL's memory cards: the saves of 1 game. saves/Mcd001.ps2 may hold saves.", body, StringComparison.Ordinal);
    }

    // A damaged one goes only by the question that names it, with what else there is copied.
    [Fact]
    public async Task ADamagedOneIsNamedBeforeItGoes()
    {
        var a = Card("a.txt");
        var other = Card("saves/Mcd002.ps2");
        Card("saves/Mcd001.ps2");
        Damaged("saves/Mcd001.ps2");

        var plan = await _rig.AskedAsync();

        Assert.Equal("Remove +OPL2 for good?", plan.Question!.Title);
        Assert.Equal(["saves/Mcd001.ps2 can't be read to its end"], plan.Question.Items);
        Assert.Equal([DeleteWay.CopyFirst], plan.Answers);
        Assert.Contains(" Loadout can't copy 1 of the 2 files that may hold saves to this PC: it's gone for good, with any saves in it.", plan.Question.Body, StringComparison.Ordinal);
        var result = await _rig.RemoveAsync(plan);
        Assert.Equal(a, Copied(result, "a.txt"));
        Assert.Equal(other, Copied(result, "saves/Mcd002.ps2"));
        Assert.StartsWith("saves/Mcd001.ps2 is gone for good, with any saves in it. " + RoomNow, result.News.Detail, StringComparison.Ordinal);
    }

    // So does one of OPL's cards in a folder of another name.
    [Fact]
    public async Task ADamagedCardInAnyFolderIsNamedBeforeItGoes()
    {
        var a = Card("a.txt");
        Card("OPL cards/SLES_544.39_0.bin", 8 << 20);
        Damaged("OPL cards/SLES_544.39_0.bin");

        var plan = await _rig.AskedAsync();

        Assert.Equal("Remove +OPL2 for good?", plan.Question!.Title);
        Assert.Equal(["OPL cards/SLES_544.39_0.bin can't be read to its end"], plan.Question.Items);
        Assert.Contains(" Loadout can't copy the file that may hold saves to this PC: it's gone for good, with any saves in it.", plan.Question.Body, StringComparison.Ordinal);
        Assert.Equal(a, Copied(await _rig.RemoveAsync(plan), "a.txt"));
    }

    // An item nobody can list may be a save, beside a damaged card too.
    [Fact]
    public async Task AnItemThatCantBeListedMayBeASave()
    {
        _rig.Scene();
        Card("VMC/a.bin");
        Damaged("VMC/a.bin");
        _rig.Bay.PathFiles[Bad("APPS")] = [1];
        _rig.Bay.PathFiles[Bad(string.Empty)] = [1];
        Assert.Contains(
            " Loadout can't copy 2 items with a name or path it can't use to this PC: they're gone for good. Some of those items may be saves.",
            (await _rig.AskedAsync()).Question!.Body, StringComparison.Ordinal);
    }

    // Beside a folder that can't be listed they aren't lost in silence: the delete without a copy is of a partition with none in sight.
    [Fact]
    public async Task BesideAFolderThatCantBeListedTheyAreCopied()
    {
        var card = Card("saves/Mcd001.ps2");
        _rig.Rig.Folder(Root + "/bad");
        _rig.Unlisted("bad");
        var plan = await _rig.AskedAsync();

        Assert.Equal([DeleteWay.CopyFirst], plan.Answers);
        Assert.Contains(" saves/Mcd001.ps2 may hold saves.", plan.Question!.Body, StringComparison.Ordinal);
        Assert.Equal(card, Copied(await _rig.RemoveAsync(plan), "saves/Mcd001.ps2"));
    }
}
