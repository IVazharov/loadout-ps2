using Loadout.Bay;
using Loadout.Cards;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>A delete of files that can't be read for their copy.</summary>
public sealed partial class DeleteFilesTests
{
    // The disk's own error at a file, each time it is read or only so many times.
    private void Unreadable(string path, int times = int.MaxValue)
    {
        var before = _rig.Bay.PathReadStatus;
        _rig.Bay.PathReadStatus = asked => asked == path && times-- > 0 ? BayWire.StatusIo : before?.Invoke(asked) ?? 0;
    }

    private async Task<DeletePlan> AskedAgainAsync(FilesResult result, string root, string inner, params string[] names)
    {
        Assert.NotNull(result.AgainDelete);
        var plan = await PlanAsync(result.AgainDelete, root, inner, names);
        Assert.Null(plan.Refusal);
        Assert.Null(plan.Off);
        Assert.NotNull(plan.Question);
        return plan;
    }

    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    public async Task ADamagedFileGoesOnlyOnceTheQuestionNamedIt(string root)
    {
        Ready(root);
        var files = new Dictionary<string, byte[]> { [root + "film.mkv"] = Put(root + "film.mkv", 90_000, 1) };
        Unreadable(root + "film.mkv");

        var first = await DeleteAsync(root, "film.mkv");
        AssertNothingDeleted(first, files);
        Assert.Equal(
            (CardNewsKind.Error, "Nothing was deleted", "The PS2 can't read film.mkv to its end, so Loadout couldn't copy it to this PC first."), Said(first));

        var plan = await AskedAgainAsync(first, root, string.Empty, "film.mkv");
        var question = plan.Question!;
        Assert.Equal(("Delete film.mkv for good?", "_Delete for good", CardQuestionKind.Warn, true, true, string.Empty), (question.Title, question.Confirm, question.Kind, question.CancelIsDefault, question.Destructive, question.Note));
        Assert.StartsWith("The PS2 can't read this file to its end, so Loadout can't copy it to this PC first: it's gone for good.", question.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("Put it back", question.Body, StringComparison.Ordinal);
        Assert.Equal("film.mkv can't be read: gone for good", question.Items[0]);

        var result = await DeleteAsync(plan);
        Assert.Equal((CardNewsKind.Ok, "Deleted film.mkv from " + PlaceOf(root).InWords, "It's gone from the PS2. film.mkv couldn't be read and is gone for good."), Said(result));
        Assert.Null(OnPs2(root + "film.mkv"));
        Assert.Empty(KeptHere());
        Assert.Empty(Open);
        Assert.Equal((null, null, null), (result.Restore, result.ShowOnPc, result.AgainDelete));
    }

    // What reads is copied first, and comes back with Put it back.
    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    public async Task WhatReadsBesideItIsCopiedFirst(string root)
    {
        var files = Scene(root);
        Put(root + "CFG/bad.cfg", 30, 9);
        Unreadable(root + "CFG/bad.cfg");
        var plan = await AskedAgainAsync(await DeleteAsync(root, "BOOT.ELF", "CFG"), root, string.Empty, "BOOT.ELF", "CFG");
        var question = plan.Question!;
        Assert.Equal(("Delete 2 items from the PS2?", "_Delete", CardQuestionKind.Warn, true), (question.Title, question.Confirm, question.Kind, question.CancelIsDefault));
        Assert.Contains("Loadout copies what it can read to this PC first, then deletes all of them from ", question.Body, StringComparison.Ordinal);
        Assert.Contains(" The PS2 can't read 1 of the files to its end, so Loadout can't copy it: it's gone for good.", question.Body, StringComparison.Ordinal);
        Assert.Contains(" brings back what was copied.", question.Body, StringComparison.Ordinal);
        Assert.Equal("CFG/bad.cfg can't be read: gone for good", question.Items[0]);

        var result = await DeleteAsync(plan);
        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        Assert.EndsWith(". CFG/bad.cfg couldn't be read and is gone for good.", result.News.Detail, StringComparison.Ordinal);
        Assert.All(files, file => Assert.True(OnPs2(file.Key) is null && IsKeptHere(file.Value)));
        _rig.Bay.PathReadStatus = null;
        Assert.Equal(CardNewsKind.Ok, (await RestoreAsync(await RestorePlanAsync(result.Restore!))).News.Kind);
        Assert.All(files, file => Assert.Equal(file.Value, OnPs2(file.Key)));
        Assert.Null(OnPs2(root + "CFG/bad.cfg"));
    }

    // A memory card, a save, what may be one, and what the PS2 keeps as its .bak: as before, nothing goes and nothing is offered.
    [Theory]
    [InlineData(Disk, "VMC", "a.bin")]
    [InlineData(Disk, "VMC", "readme.txt")]
    [InlineData(Disk, "A/VMC/deep", "x")]
    [InlineData(Disk, "saves", "Mcd001.ps2")]
    [InlineData(Disk, "saves", "ff.PSU")]
    [InlineData(Stick, "POPS/Game", "SLOT0.VMC")]
    [InlineData(Stick, "OPL/VMC", "a.bin")]
    [InlineData(Card, "MINE", "x")]
    [InlineData(Disk, "asks", "x.elf")]
    public async Task NoSaveAndNothingThatMayBeOneEverGoesWithoutACopy(string root, string folder, string name)
    {
        Ready(root);
        var path = root + folder + "/" + name;
        var files = new Dictionary<string, byte[]> { [path] = Put(path, 900, 1), [root + folder + "/other"] = Put(root + folder + "/other", 20, 2) };
        if (folder == "asks")
        {
            Asks(path);
        }

        Unreadable(path);
        var top = folder.Split('/')[0];
        foreach (var (inner, names) in new[] { (folder, new[] { name }), (string.Empty, new[] { top }) })
        {
            var plan = await PlanAsync(root, inner, names);
            var result = await DeleteAsync(plan);
            AssertNothingDeleted(result, files);
            Assert.Null(result.AgainDelete);

            // Nor where a caller says that it failed before.
            var said = new DeleteAgain(PlaceOf(root)) { Mark = plan.From.Mark, ConsoleKey = _setup.Info.ConsoleKey, Files = [.. plan.Items.SelectMany(item => item.Files)] };
            var again = await PlanAsync(said, root, inner, names);
            Assert.Empty(again.Unread);
            AssertNothingDeleted(await DeleteAsync(again), files);
        }
    }

    // A second damaged file, met after the question, asks again; one that reads by then is copied as any other.
    [Fact]
    public async Task EveryDamagedFileIsNamedBeforeAnythingGoes()
    {
        var files = Scene(Disk);
        files[Disk + "CFG/b"] = Put(Disk + "CFG/b", 30, 8);
        files[Disk + "CFG/c"] = Put(Disk + "CFG/c", 31, 9);
        Unreadable(Disk + "CFG/b");
        Unreadable(Disk + "CFG/c");
        var first = await DeleteAsync(Disk, "CFG");
        AssertNothingDeleted(first, files);
        Assert.Contains("CFG/b and CFG/c", first.News.Detail, StringComparison.Ordinal);
        var plan = await AskedAgainAsync(first, Disk, string.Empty, "CFG");
        Assert.Equal(2, plan.Unread.Count);

        Unreadable(Disk + "CFG/a.cfg");
        var second = await DeleteAsync(plan);
        AssertNothingDeleted(second, files);
        _rig.Bay.PathReadStatus = path => path == Disk + "CFG/a.cfg" ? BayWire.StatusIo : 0;
        plan = await AskedAgainAsync(second, Disk, string.Empty, "CFG");
        Assert.Equal(["CFG/a.cfg"], plan.Unread.Select(file => file.Inner));
        Assert.Equal(CardNewsKind.Ok, (await DeleteAsync(plan)).News.Kind);
        Assert.True(IsKeptHere(files[Disk + "CFG/b"]) && IsKeptHere(files[Disk + "CFG/c"]));
    }

    // PFS keeps its first error in the mount: a good file is never blamed for another's, and one that fails once is read again.
    [Fact]
    public async Task OnlyWhatFailsOnAFreshMountIsNamed()
    {
        _rig.Bay.KeepsFirstError = true;
        var files = Scene(Disk);
        Unreadable(Disk + "BOOT.ELF", times: 1);
        Put(Disk + "CFG/a", 10, 9);
        Unreadable(Disk + "CFG/a");
        var plan = await AskedAgainAsync(await DeleteAsync(Disk, "BOOT.ELF", "CFG"), Disk, string.Empty, "BOOT.ELF", "CFG");
        Assert.Equal(["CFG/a"], plan.Unread.Select(file => file.Inner));
        Assert.Equal(CardNewsKind.Ok, (await DeleteAsync(plan)).News.Kind);
        Assert.All(files.Values, bytes => Assert.True(IsKeptHere(bytes)));
    }

    // The drive may look for a bad sector for minutes before it says so.
    [Fact]
    public async Task ASlowBadSpotIsTheDisksErrorToo()
    {
        var files = Scene(Disk);
        Unreadable(Disk + "BOOT.ELF");
        _rig.Bay.Takes = (command, _) => TimeSpan.FromSeconds(command == BayWire.CommandPathRead ? 100 : 0);
        var result = await DeleteAsync(Disk, "BOOT.ELF");
        AssertNothingDeleted(result, files);
        Assert.NotNull(result.AgainDelete);
    }

    // The new connection after the error goes to another PS2: nothing is deleted there, and it is said.
    [Fact]
    public async Task ANewConnectionToAnotherPs2DeletesNothing()
    {
        var files = Scene(Disk);
        _rig.Bay.ConsoleInfo = _rig.Bay.ConsoleInfo.TrimEnd('\n') + "\nconsole_id=0123456789ABCDEF\n";
        _setup = Snapshot(_rig.Bay.ConsoleInfo);
        var plan = await PlanAsync(Disk, string.Empty, "BOOT.ELF");
        _rig.Bay.PathReadStatus = _ =>
        {
            _rig.Bay.PathReadStatus = null;
            _rig.Bay.ConsoleInfo = _rig.Bay.ConsoleInfo.Replace("0123456789ABCDEF", "FEDCBA9876543210", StringComparison.Ordinal);
            return BayWire.StatusIo;
        };
        var result = await DeleteAsync(plan);
        AssertNothingDeleted(result, files);
        Assert.StartsWith("Another PS2 answers at its address now. Loadout was still copying to this PC.", result.News.Detail, StringComparison.Ordinal);
    }

    // Any other end of a read is none of the disk's: nothing is offered.
    [Theory]
    [InlineData(BayWire.StatusBusy)]
    [InlineData(BayWire.StatusNotFound)]
    [InlineData(BayWire.StatusNoDevice)]
    public async Task OnlyTheDisksOwnErrorIsOffered(int status)
    {
        var files = Scene(Disk);
        _rig.Bay.PathReadStatus = path => path == Disk + "BOOT.ELF" ? status : 0;
        var result = await DeleteAsync(Disk, "BOOT.ELF");
        AssertNothingDeleted(result, files);
        Assert.Null(result.AgainDelete);
    }

    // What was found holds for that file, place, stick and PS2 alone.
    [Fact]
    public async Task AnotherFileOfThatNameIsReadAsAny()
    {
        Ready(Disk);
        Put(Disk + "film.mkv", 90, 1);
        Unreadable(Disk + "film.mkv");
        var before = (await DeleteAsync(Disk, "film.mkv")).AgainDelete!;
        foreach (var other in new[] { before with { ConsoleKey = "OTHER" }, before with { Place = PlaceOf(Stick) }, before with { Mark = new PlaceMark(1, 2) } })
        {
            Assert.Empty((await PlanAsync(other, Disk, string.Empty, "film.mkv")).Unread);
        }

        Put(Disk + "film.mkv", 91, 1);
        Assert.Empty((await PlanAsync(before, Disk, string.Empty, "film.mkv")).Unread);
    }
}
