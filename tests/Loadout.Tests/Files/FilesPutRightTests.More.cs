using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Persistence;
using static Loadout.Files.PutRightRig;

namespace Loadout.Files;

// The rarer cases.
public sealed partial class FilesPutRightTests
{
    private const string A = Stick + "F/A.BIN";
    private const string C = Stick + "F/C.BIN";
    private const string HeldWords = "Renaming A.BIN to C.BIN didn't finish, so the USB stick may list one file under "
        + "both names, and a change to one could lose the other. Plug the stick into this PC, right-click it in File Explorer, then Properties, Tools, Check. Then Connect again.";

    // ---- I1: the two names a rename left on one chain ----

    // The PS2 goes off between FatFs's two writes.
    private async Task PairAsync()
    {
        _rig.Set(A, _old);
        _rig.Bay.CutAfterSteps(1);
        await _rig.RenameAsync(A, "C.BIN");
        _rig.NoCut();
        Assert.True(_rig.IsTwin(A, C));
    }

    // What Loadout Bay writes next on the stick goes over clusters a delete freed.
    private async Task BothAreWholeAsync(int names = 2)
    {
        Assert.Equal(CardNewsKind.Ok, (await _rig.SendAsync(Stick + "other.bin", Made(70_000, 90))).News.Kind);
        var left = _rig.All(Stick).Where(file => !file.Key.EndsWith("other.bin", StringComparison.Ordinal)).ToList();
        Assert.True(left.Count(file => file.Value.AsSpan().SequenceEqual(_old)) >= names, string.Join(", ", left.Select(file => file.Key)));
    }

    [Theory]
    [InlineData("F/A.BIN")]
    [InlineData("F/C.BIN")]
    [InlineData("F")]
    public async Task NeitherNameOfACutRenameIsDeleted(string what)
    {
        await PairAsync();
        var (inner, name) = what == "F" ? (string.Empty, "F") : ("F", what[2..]);
        var plan = await _rig.Runner.PlanDeleteAsync(await _rig.Rig.ReadAsync(Place.Stick, inner), [name], _rig.Context, new Progress<CardNews>(), CancellationToken.None);
        if (plan.Off is null)
        {
            await _rig.Runner.DeleteAsync(plan, FileAnswer.Yes, new Progress<CardNews>(), CancellationToken.None);
        }

        await BothAreWholeAsync();
        Assert.Equal(HeldWords, plan.Off);
        Assert.Single(_rig.Open);
        Assert.Contains("It lists one file as ", (await OneAsync()).News.Detail, StringComparison.Ordinal);
    }

    // The question was asked before the rename was cut.
    [Fact]
    public async Task ADeleteAskedBeforeTheRenameWasCutIsRefusedAsItRuns()
    {
        await PairAsync();
        var record = _rig.Open[0];
        _rig.Rig.Records.Close(record);
        var plan = await _rig.Runner.PlanDeleteAsync(await _rig.Rig.ReadAsync(Place.Stick, "F"), ["C.BIN"], _rig.Context, new Progress<CardNews>(), CancellationToken.None);
        Assert.Null(plan.Off);
        _rig.Rig.Records.Open(record);
        var result = await _rig.Runner.DeleteAsync(plan, FileAnswer.Yes, new Progress<CardNews>(), CancellationToken.None);
        await BothAreWholeAsync();
        Assert.Contains(HeldWords, result.News.Detail, StringComparison.Ordinal);
        Assert.Contains("othing was deleted", result.News.Headline + result.News.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(A)]
    [InlineData(C)]
    [InlineData(Stick + "f/c.bin")]
    public async Task NeitherNameOfACutRenameIsReplaced(string path)
    {
        await PairAsync();
        var result = await _rig.SendAsync(path, _new);

        // The second replace is what takes the .bak, and with it the clusters.
        var again = await _rig.SendAsync(path, Made(6000, 7));
        await BothAreWholeAsync();
        Assert.All([result, again], each => Assert.Equal(("Loadout couldn't copy " + path[(Stick.Length + 2)..], true), (each.News.Headline, each.News.Detail.Contains(HeldWords, StringComparison.Ordinal))));
        Assert.Single(_rig.Open);
    }

    [Theory]
    [InlineData("F", "A.BIN", "D.BIN")]
    [InlineData("F", "C.BIN", "D.BIN")]
    [InlineData("", "F", "G")]
    public async Task NeitherNameOfACutRenameIsRenamed(string inner, string name, string to)
    {
        await PairAsync();
        var result = await _rig.RenameAsync(Stick + (inner.Length == 0 ? string.Empty : inner + "/") + name, to);
        Assert.Equal(HeldWords, result.News.Detail);
        Assert.True(_rig.IsTwin(A, C));
        Assert.Contains("It lists one file as ", (await OneAsync()).News.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnOlderVersionIsNotRestoredOverANameOfACutRename()
    {
        await PairAsync();
        _rig.Set(A + ".bak", _new);
        var plan = FileVersions.Of(await _rig.Rig.ReadAsync(Place.Stick, "F"), "A.BIN", _rig.Context, _rig.Rig.Copies, _rig.Rig.Time);
        Assert.Equal(HeldWords, plan!.Off);
    }

    [Fact]
    public async Task AFindIsNotRestoredOverANameOfACutRename()
    {
        _rig.Set(Stick + "C.BIN", _old);
        _rig.Cut(FilesChange.Rename, Stick + "C.BIN", _old, _old, Stick + Name + ".bak");
        _rig.Set(Stick + Name + ".bak", _old);
        _rig.Set(Stick + Name + ".part", _new);
        _rig.Cut(FilesChange.Replace, Stick + Name, _old, _new);
        var finds = await _rig.FindAsync();
        Assert.Equal(2, finds.Count);
        var result = await _rig.RestoreAsync(finds.Single(each => each.RestoresVersion));
        Assert.Contains("Renaming C.BIN to BOOT.ELF.bak didn't finish, ", result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(0, _rig.Changes());
    }

    // Another stick's names, the hard disk's and a card's are free.
    [Fact]
    public async Task OnlyTheStickOfTheCutRenameIsHeld()
    {
        await PairAsync();
        foreach (var root in new[] { Disk, Card })
        {
            _rig.Set(root + "A.BIN", _old);
            _rig.Cut(FilesChange.Rename, root + "A.BIN", _old, _old, root + "C.BIN");
            Assert.Equal(CardNewsKind.Ok, (await _rig.DeleteAsync(root + "A.BIN")).News.Kind);
        }

        Assert.Equal(CardNewsKind.Ok, (await _rig.SendAsync(Stick + "F/A.BIN2", _new)).News.Kind);
        _rig.Rig.PutIn(CopyRig.AnotherStick);
        Assert.Equal(CardNewsKind.Ok, (await _rig.DeleteAsync(A)).News.Kind);
    }

    // A delete of the same name cut before it began, or any later change, doesn't tell that the pair is gone.
    [Theory]
    [InlineData(FilesChange.Delete)]
    [InlineData(FilesChange.Replace)]
    public async Task ALaterChangeDoesntCloseACutRename(FilesChange later)
    {
        await PairAsync();
        var rename = _rig.Open[0];
        _rig.Cut(later, A, _old, later == FilesChange.Delete ? null : _new);
        Assert.Contains(await _rig.FindAsync(), find => find.Record.Id == rename.Id && find.News.Detail.Contains("It lists one file as ", StringComparison.Ordinal));
        Assert.Contains(_rig.Open, record => record.Id == rename.Id);
    }

    // ---- I2: a folder's delete, by what it deletes ----

    private async Task<Dictionary<string, byte[]>> CutFolderAsync(string root, int files, int gone)
    {
        var all = Enumerable.Range(0, files).ToDictionary(i => root + "CFG/f" + i, i => Made(40 + i, i));
        foreach (var (path, bytes) in all)
        {
            _rig.Set(path, bytes);
        }

        await CutDeleteAsync(root, gone);
        return all;
    }

    private async Task CutDeleteAsync(string root, int gone)
    {
        _rig.Bay.CutAfterSteps(gone);
        await _rig.DeleteAsync(root + "CFG");
        _rig.NoCut();
    }

    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    [InlineData(Card)]
    public async Task ARestoreThatEndedWellAnswersTheCutDelete(string root)
    {
        await CutFolderAsync(root, 5, 3);
        Assert.Equal(CardNewsKind.Ok, (await _rig.PutBackAsync(await OneAsync())).News.Kind);
        Assert.Empty(_rig.Open);

        // The PS2 writes its settings at another length: nothing is told of the delete.
        _rig.Set(root + "CFG/f1", Made(99, 9));
        await FindsNothingAsync();
    }

    // The delete's record is still there, as where the PS2 went off right after, or nothing went.
    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    public async Task AFolderWithEveryNameThereIsWholeWhateverTheirSizes(string root)
    {
        await CutFolderAsync(root, 5, 1);
        _rig.Set(root + "CFG/f0", Made(40, 0));
        _rig.Set(root + "CFG/f1", Made(99, 9));
        await FindsNothingAsync();
    }

    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    public async Task WhatIsLeftIsToldThoughThePs2ChangedIt(string root)
    {
        await CutFolderAsync(root, 5, 4);
        _rig.Set(root + "CFG/f4", Made(99, 9));
        _rig.Set(root + "CFG/new", _new);
        Assert.Contains("1 of its 5 files is still on the PS2. All 5 are on this PC. Put it back, or press Delete… for the rest.", (await OneAsync()).News.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACardsFolderWithANewFileIsStillTold()
    {
        await CutFolderAsync(Card, 5, 3);
        _rig.Set(Card + "CFG/launcher.cfg", _new);
        var find = await OneAsync();
        Assert.Contains("2 of its 5 files are still on the PS2. All 5 are on this PC. Put it back, or press Delete… for the rest.", find.News.Detail, StringComparison.Ordinal);
        Assert.True(find is { Restore: not null, Question: not null, News.Kind: CardNewsKind.Warn });
    }

    // Nothing in the folder is as it was: it may be another card's, so it is asked, never silent for good.
    [Theory]
    [InlineData("f0,f1,f2", false)]
    [InlineData("f1", true)]
    [InlineData("theirs", false)]
    [InlineData("", true)]
    public async Task ACardsFolderThatDoesntTellIsAskedAbout(string there, bool offers)
    {
        await CutFolderAsync(Card, 3, 1);
        _rig.Remove(Card + "CFG/f1");
        _rig.Remove(Card + "CFG/f2");
        foreach (var name in there.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            _rig.Set(Card + "CFG/" + name, Made(300, 5));
        }

        var find = await OneAsync();
        Assert.Equal((CardNewsKind.Info, "Deleting CFG on memory card 1 may not have finished"), (find.News.Kind, find.News.Headline));
        Assert.True(find.Question is not null && find.Restore is not null == offers);
        Assert.Equal(offers ? ("Put it back", "Put CFG back?") : ("Stop asking\u2026", "Stop asking about CFG?"), (find.News.Link!.Label, find.Question!.Title));
        Assert.Single(_rig.Open);
        await _rig.Runner.LeaveFindAsync(find);
        await FindsNothingAsync();
    }

    // The news warn then, as one stays on this PC, but the question said so: the delete isn't offered again.
    [Fact]
    public async Task ACutDeletePutBackWithoutACopyThatChangedIsAnswered()
    {
        await CutFolderAsync(Disk, 5, 3);
        File.WriteAllBytes(_rig.KeptHere().Order(StringComparer.Ordinal).First(), [1]);

        var plan = await _rig.PlanPutBackAsync(await OneAsync());
        Assert.StartsWith("2 files are missing and go back; 2 are still there. ", plan.Question!.Body, StringComparison.Ordinal);
        var result = await _rig.PutBackAsync(plan);

        Assert.Equal((CardNewsKind.Warn, true), (result.News.Kind, result.Sent));
        Assert.Contains("1 file can't go back, as the question said.", result.News.Detail, StringComparison.Ordinal);
        await FindsNothingAsync();
    }

    // ---- I3: a folder's delete cut twice ----

    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    [InlineData(Card)]
    public async Task AFoldersDeleteCutTwiceOffersEveryFile(string root)
    {
        var all = await CutFolderAsync(root, 6, 3);
        await CutDeleteAsync(root, 1);

        var last = await OneAsync();
        Assert.Contains("2 of its 3 files are still on the PS2. All 3 are on this PC. Put it back, or press Delete… for the rest.", last.News.Detail, StringComparison.Ordinal);
        Assert.EndsWith(" An earlier delete of it didn't finish either: Loadout offers its files at the next Connect once this one is put back or left as it is.", last.News.Detail, StringComparison.Ordinal);
        Assert.Equal(2, _rig.Open.Count);
        Assert.Equal(CardNewsKind.Ok, (await _rig.PutBackAsync(last)).News.Kind);

        var first = await OneAsync();
        Assert.Contains("3 of its 6 files are still on the PS2. All 6 are on this PC. Put it back, or press Delete… for the rest.", first.News.Detail, StringComparison.Ordinal);
        Assert.Equal(CardNewsKind.Ok, (await _rig.PutBackAsync(first)).News.Kind);
        Assert.All(all, file => Assert.Equal(file.Value, _rig.Get(file.Key)));
        await FindsNothingAsync();
    }

    // The folder was to be renamed after it, and that never began.
    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    public async Task ALaterRenameOfTheFolderDoesntHideItsFiles(string root)
    {
        await CutFolderAsync(root, 5, 3);
        _rig.Cut(FilesChange.Rename, root + "CFG", null, null, root + "CFG2");
        Assert.Contains("2 of its 5 files are still on the PS2. All 5 are on this PC. Put it back, or press Delete… for the rest.", (await OneAsync()).News.Detail, StringComparison.Ordinal);
        Assert.Single(_rig.Open);
    }

    // ---- Concern 4: which pairs are one ----

    // The commit's last rename: the .bak has the old file by then. Without it, two files hold the same bytes.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ANameAndItsPartAreAPairOnlyWithTheOldFileInItsBak(bool bak)
    {
        _rig.Set(Stick + Name, _new);
        _rig.Set(Stick + Name + ".part", _new);
        _rig.Set(Stick + Name + ".bak", bak ? _old : Made(4321, 8));
        _rig.Cut(FilesChange.Replace, Stick + Name, _old, _new);
        if (bak)
        {
            Assert.Contains("It lists one file as ", (await OneAsync()).News.Detail, StringComparison.Ordinal);
        }
        else
        {
            await FindsNothingAsync();
        }
    }

    // ---- The minors ----

    // M2: the file is sent again, which Loadout Bay refuses at the commit, and the .part has another size since.
    [Fact]
    public async Task APairOnceFoundIsToldUntilItIsGone()
    {
        _rig.Set(Stick + Name, _old);
        _rig.Bay.CutAfterSteps(2);
        await _rig.SendAsync(Stick + Name, _new);
        _rig.NoCut();
        Assert.True(_rig.IsTwin(Stick + Name, Stick + Name + ".bak"));
        await OneAsync();
        Assert.Equal(CardNewsKind.Error, (await _rig.SendAsync(Stick + Name, Made(3000, 9))).News.Kind);
        _rig.Set(Stick + Name + ".part", Made(3000, 9));
        Assert.Contains("It lists one file as ", (await OneAsync()).News.Detail, StringComparison.Ordinal);
    }

    // M3: a part under the name, and a later send of the same file cut before its commit, with no Connect between.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APartIsNeverTakenForAWholeFileByALaterCut(bool recorded)
    {
        var (part, last) = (_new[..3000], Made(6000, 30));
        _rig.Set(Card + Name, part);
        _rig.Set(Card + Name + ".bak", _old);
        _rig.Cut(FilesChange.Replace, Card + Name, _old, _new);
        if (recorded)
        {
            _rig.Set(Card + Name + ".part", last);
            _rig.Cut(FilesChange.Replace, Card + Name, part, last);
        }
        else
        {
            _rig.Bay.CutAfterSteps(1);
            await _rig.SendAsync(Card + Name, last);
            _rig.NoCut();
        }

        Assert.Equal(part, _rig.Get(Card + Name));
        var find = await OneAsync();
        Assert.Contains("BOOT.ELF on memory card 1", find.News.Headline, StringComparison.Ordinal);
        Assert.Equal(recorded ? 2 : 1, _rig.Open.Count);
    }

    // What a cut change replaced was a part for certain: there is nothing on this PC to look at.
    [Fact]
    public async Task AReplacedPartIsNotNamedAsAFileOnThisPc()
    {
        var (part, last) = (_new[..3000], Made(6000, 30));
        _rig.Set(Card + Name, part);
        _rig.Set(Card + Name + ".part", _new);
        _rig.Cut(FilesChange.Write, Card + Name, null, _new);
        await OneAsync();
        Assert.Empty(_rig.Open);
        _rig.Cut(FilesChange.Replace, Card + Name, part, last);
        _rig.Remove(Card + Name);
        _rig.Set(Card + Name + ".part", last);
        Assert.Equal(CardCut + " Copy it again.", (await OneAsync()).News.Detail);
    }

    // M4: the .bak is as long as the old file with other bytes, and this PC's copy is gone.
    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    public async Task ABakThatIsNotTheOldFileIsOfferedOnceOnly(string root)
    {
        Lost(root);
        _rig.Set(root + Name + ".bak", Made(5000, 77));
        Array.ForEach(_rig.KeptHere(), File.Delete);
        var result = await _rig.RestoreAsync(await OneAsync());
        Assert.Equal(("Copying BOOT.ELF to " + PlaceIn(root) + " didn't finish", Cause(root) + " Copy it again."), (result.News.Headline, result.News.Detail));
        Assert.Equal(0, _rig.Changes());
        await FindsNothingAsync();
    }

    // One that can't be read now may be the old file.
    [Fact]
    public async Task ABakThatCantBeReadNowIsOfferedAgain()
    {
        Lost(Disk);
        Array.ForEach(_rig.KeptHere(), File.Delete);
        var find = await OneAsync();
        _rig.Bay.FailReads(Disk + Name + ".bak", 100);
        var result = await _rig.RestoreAsync(find);
        Assert.Equal("Nothing was restored", result.News.Headline);
        Assert.Equal(0, _rig.Changes());
        _rig.Bay.FailReads(Disk + Name + ".bak", _old.Length);
        await RestoresAsync(await OneAsync(), Disk + Name, _old);
    }

    // M5: the .part was deleted on a PC before the first Connect. Nothing tells that from a file deleted there, so it is a line only.
    [Fact]
    public async Task ANameThatIsGoneBesideItsBakOnTheStickIsALineOnce()
    {
        _rig.Set(Stick + Name + ".bak", _old);
        _rig.Cut(FilesChange.Replace, Stick + Name, _old, _new);
        var find = await OneAsync();
        Assert.Equal((CardNewsKind.Info, "BOOT.ELF isn't on the USB stick"), (find.News.Kind, find.News.Headline));
        Assert.EndsWith(", and the file is gone since. If you didn't delete it, its earlier version is BOOT.ELF.bak, beside where it was.", find.News.Detail, StringComparison.Ordinal);
        await FindsNothingAsync();
    }

    // M6: somebody made a folder of that name.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFolderAtACardFilesNameIsNeverSilentForGood(bool bak)
    {
        _rig.Set(Card + Name + "/theirs", _new);
        if (bak)
        {
            _rig.Set(Card + Name + ".bak", _old);
        }

        _rig.Cut(FilesChange.Replace, Card + Name, _old, _new);
        if (!bak)
        {
            var find = await OneAsync();
            Assert.Equal(CardNewsKind.Info, find.News.Kind);
            await _rig.Runner.LeaveFindAsync(find);
        }

        await FindsNothingAsync();
    }

    // M6 the other way round: a file at a folder's name.
    [Theory]
    [InlineData(Disk)]
    [InlineData(Card)]
    public async Task AFileAtADeletedFoldersNameEndsIt(string root)
    {
        _rig.Set(root + "CFG", _new);
        _rig.Cut(FilesChange.Delete, root + "CFG", null, null, files: 5);
        await FindsNothingAsync();
    }

    // M8: one listing of the stick's top folder for each change, and one before them.
    [Fact]
    public async Task TheStickIsLookedAtOnceAfterEachChange()
    {
        for (var i = 0; i < 10; i++)
        {
            _rig.Set(Stick + "f" + i, _new);
            _rig.Cut(FilesChange.Replace, Stick + "f" + i, _old, _new);
        }

        await FindsNothingAsync();
        Assert.Equal(11, _rig.Bay.PathRequests.Count(request => request.Command == BayWire.CommandPathBrowse));
    }

    // M8: a file read twice takes twice as long.
    [Fact]
    public async Task ACardFileReadTwiceTakesItsTimeTwice()
    {
        var sent = Made(1_200_000, 6);
        _rig.Set(Card + Name, sent);
        _rig.Cut(FilesChange.Write, Card + Name, null, sent);
        _rig.Bay.FailReads(Card + Name, 1000);
        var find = await OneAsync();
        Assert.NotNull(find.Check);
    }
}
