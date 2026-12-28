using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using static Loadout.Files.PutRightRig;

namespace Loadout.Files;

// The last cases.
public sealed partial class FilesPutRightTests
{
    // ---- m1: a folder's delete cut twice, newer files in between ----

    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    public async Task AnEarlierDeleteWhoseFilesAreAllGoneIsStillOffered(string root)
    {
        var all = await CutFolderAsync(root, 3, 2);
        _rig.Set(root + "CFG/x1", Made(50, 91));
        _rig.Set(root + "CFG/x2", Made(51, 92));

        // f2 goes, x1 and x2 stay.
        await CutDeleteAsync(root, 1);
        Assert.Equal([root + "CFG/x1", root + "CFG/x2"], _rig.All(root).Keys.Order(StringComparer.Ordinal));

        var last = await OneAsync();
        Assert.Contains("2 of its 3 files are still on the PS2.", last.News.Detail, StringComparison.Ordinal);
        Assert.EndsWith(FilesTexts.EarlierDelete, last.News.Detail, StringComparison.Ordinal);
        Assert.Equal(2, _rig.Open.Count);
        Assert.Equal(CardNewsKind.Ok, (await _rig.PutBackAsync(last)).News.Kind);

        Assert.Equal(CardNewsKind.Ok, (await _rig.PutBackAsync(await OneAsync())).News.Kind);
        Assert.All(all, file => Assert.Equal(file.Value, _rig.Get(file.Key)));
        await FindsNothingAsync();
    }

    // The later find is left as it is: the earlier delete's files are offered all the same, until they are answered too.
    [Theory]
    [InlineData(Disk, true)]
    [InlineData(Stick, true)]
    [InlineData(Disk, false)]
    [InlineData(Stick, false)]
    public async Task AnEarlierDeleteIsOfferedAfterTheLaterOneIsLeft(string root, bool back)
    {
        var all = await CutFolderAsync(root, 3, 2);
        _rig.Set(root + "CFG/x1", Made(50, 91));
        _rig.Set(root + "CFG/x2", Made(51, 92));
        await CutDeleteAsync(root, 1);
        Assert.Equal(CardNewsKind.Info, (await _rig.Runner.LeaveFindAsync(await OneAsync())).News.Kind);
        for (var connect = 0; connect < 2; connect++)
        {
            Assert.Equal(
                (CardNewsKind.Warn, "Deleting CFG didn't finish", "None of its 3 files is on the PS2 any more, only newer ones. All 3 are on this PC. Put it back, or leave it."),
                Said((await OneAsync()).News));
            Assert.Single(_rig.Open);
        }

        if (back)
        {
            Assert.Equal(CardNewsKind.Ok, (await _rig.PutBackAsync(await OneAsync())).News.Kind);
            Assert.All(all, file => Assert.Equal(file.Value, _rig.Get(file.Key)));
        }
        else
        {
            await _rig.Runner.LeaveFindAsync(await OneAsync());
        }

        Assert.Equal(Made(50, 91), _rig.Get(root + "CFG/x1"));
        await FindsNothingAsync();
    }

    // Its copies go from this PC before it is answered.
    [Fact]
    public async Task AnEarlierDeleteThatLostItsCopiesIsForgotten()
    {
        await CutFolderAsync(Disk, 3, 2);
        _rig.Set(Disk + "CFG/x1", Made(50, 91));
        _rig.Set(Disk + "CFG/x2", Made(51, 92));
        await CutDeleteAsync(Disk, 1);
        await _rig.Runner.LeaveFindAsync(await OneAsync());
        foreach (var file in _rig.KeptHere())
        {
            File.Delete(file);
        }

        await FindsNothingAsync();
    }

    [Fact]
    public async Task EachOfThreeDeletesOfAFolderIsOffered()
    {
        await CutFolderAsync(Disk, 3, 2);
        foreach (var name in new[] { "x", "y" })
        {
            _rig.Set(Disk + "CFG/" + name + "1", Made(50, 91));
            _rig.Set(Disk + "CFG/" + name + "2", Made(51, 92));
            await CutDeleteAsync(Disk, name == "x" ? 1 : 2);
        }

        for (var left = 3; left > 0; left--)
        {
            Assert.Equal(left, _rig.Open.Count);
            await _rig.Runner.LeaveFindAsync(await OneAsync());
        }

        await FindsNothingAsync();
    }

    // One too big to look through unasked isn't told of, but isn't forgotten either.
    [Fact]
    public async Task AnEarlierDeleteTooBigToLookThroughIsNoted()
    {
        var batch = _rig.Keep(Disk + "CFG/f9", Made(9, 9), PcCopyKind.Deleted);
        _rig.Rig.Records.Open(new FilesRecord(
            0, _rig.Key, FilesChange.Delete, Disk + "CFG", null, null, null, null, null, 200_000, batch, _rig.Rig.Clock.GetUtcNow(), PlaceMark.None));
        await CutFolderAsync(Disk, 3, 1);
        Assert.DoesNotContain("An earlier delete", (await OneAsync()).News.Detail, StringComparison.Ordinal);
        Assert.Equal([(200_000, true), (3, false)], _rig.Open.Select(record => (record.Files!.Value, record.Found)));
    }

    // Without its copies on this PC an earlier delete has nothing to offer: nothing is promised, or told later.
    [Fact]
    public async Task AnEarlierDeleteWithoutItsCopiesPromisesNothing()
    {
        await CutFolderAsync(Disk, 3, 2);
        _rig.Set(Disk + "CFG/x1", Made(50, 91));
        _rig.Set(Disk + "CFG/x2", Made(51, 92));
        foreach (var file in _rig.KeptHere())
        {
            File.Delete(file);
        }

        await CutDeleteAsync(Disk, 1);
        var last = await OneAsync();
        Assert.DoesNotContain("An earlier delete", last.News.Detail, StringComparison.Ordinal);
        await _rig.Runner.LeaveFindAsync(last);
        await FindsNothingAsync();
    }

    // ---- m2: a cut rename on the stick whose two names don't read the same ----

    [Fact]
    public async Task AnEmptyFolderUnderTwoNamesIsToldToo()
    {
        _rig.Folder(Stick + "A");
        _rig.Folder(Stick + "B");
        _rig.Cut(FilesChange.Rename, Stick + "A", null, null, Stick + "B");
        Assert.Contains("It lists one file as A and as ", (await OneAsync()).News.Detail, StringComparison.Ordinal);
        Assert.Single(_rig.Open);
        _rig.Bay.PathFolders.Remove(Stick + "A");
        await FindsNothingAsync();
    }

    // A PS2 program made one name longer or shorter, or wrote other bytes: nothing had the new name right before.
    [Theory]
    [InlineData(true, 9000)]
    [InlineData(false, 9000)]
    [InlineData(true, 0)]
    [InlineData(false, 5000)]
    public async Task APairOfWhichOneNameChangedIsStillTold(bool renamed, int size)
    {
        await PairAsync();
        _rig.Set(renamed ? C : A, Made(size, 33));
        Assert.Contains("It lists one file as A.BIN and as C.BIN", (await OneAsync()).News.Detail, StringComparison.Ordinal);
        await _rig.Runner.LeaveFindAsync(await OneAsync());
        await FindsNothingAsync();
    }

    [Theory]
    [InlineData(A)]
    [InlineData(C)]
    public async Task APairOfWhichOneNameIsGoneIsNone(string gone)
    {
        await PairAsync();
        _rig.Remove(gone);
        await FindsNothingAsync();
    }

    // An empty file has no clusters to share.
    [Fact]
    public async Task AnEmptyFileUnderTwoNamesIsNoPair()
    {
        _rig.Set(Stick + Name, []);
        _rig.Set(Stick + "new.elf", []);
        _rig.Cut(FilesChange.Rename, Stick + Name, [], [], Stick + "new.elf");
        await FindsNothingAsync();
    }

    // ---- m4: the .part a send left is forgotten with its folder ----

    [Theory]
    [InlineData(Disk, "delete")]
    [InlineData(Stick, "delete")]
    [InlineData(Disk, "rename")]
    [InlineData(Stick, "rename")]
    [InlineData(Stick, "rename the part")]
    [InlineData(Disk, "rename another to it")]
    public async Task APartLeftInAFolderIsForgottenWithIt(string root, string how)
    {
        async Task LeaveAsync(string path)
        {
            _rig.Folder(path[..path.LastIndexOf('/')]);
            _rig.Bay.CutAfterSteps(1);
            await _rig.SendAsync(path, Made(150_000, 3));
            _rig.NoCut();
        }

        async Task<bool> IsOursAsync(string folder)
        {
            var plan = await _rig.Runner.PlanDeleteAsync(
                await _rig.Rig.ReadAsync(PlaceOf(root), folder), ["film.part"], _rig.Context, new Progress<CardNews>(), CancellationToken.None);
            return plan.Question!.Body.StartsWith(OnlyUnfinished, StringComparison.Ordinal);
        }

        await LeaveAsync(root + "F/film");
        await LeaveAsync(root + "F2/film");
        var part = _rig.Get(root + "F/film.part")!;
        Assert.True(await IsOursAsync("F"));
        switch (how)
        {
            case "delete":
                Assert.Equal(CardNewsKind.Ok, (await _rig.DeleteAsync(root + "F")).News.Kind);
                break;
            case "rename":
                Assert.Equal(CardNewsKind.Ok, (await _rig.RenameAsync(root + "F", "G")).News.Kind);
                break;
            case "rename the part":
                Assert.Equal(CardNewsKind.Ok, (await _rig.RenameAsync(root + "F/film.part", "mine")).News.Kind);
                break;
            default:
                _rig.Remove(root + "F/film.part");
                _rig.Bay.PathFolders.Remove(root + "F");
                _rig.Set(root + "G/film.part", part);
                Assert.Equal(CardNewsKind.Ok, (await _rig.RenameAsync(root + "G", "F")).News.Kind);
                break;
        }

        // A person's own of exactly that size later.
        _rig.Set(root + "F/film.part", part);
        Assert.False(await IsOursAsync("F"));
        Assert.True(await IsOursAsync("F2"));
    }

    // ---- Its point 6: the two tests that were missing ----

    // The .bak of what is sent goes with a replace, so a name of a cut rename there holds the send, too.
    [Fact]
    public async Task AFileWhoseBakIsANameOfACutRenameIsNotReplaced()
    {
        _rig.Set(Stick + "F/film", _new);
        _rig.Set(Stick + "F/film.bak", _old);
        _rig.Bay.CutAfterSteps(1);
        await _rig.RenameAsync(Stick + "F/film.bak", "keep");
        _rig.NoCut();
        Assert.True(_rig.IsTwin(Stick + "F/film.bak", Stick + "F/keep"));

        var result = await _rig.SendAsync(Stick + "F/film", Made(6000, 7));

        await BothAreWholeAsync();
        Assert.Equal("Loadout couldn't copy film", result.News.Headline);
        Assert.Contains("Renaming film.bak to keep didn't finish", result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(_new, _rig.Get(Stick + "F/film"));
    }

    // Not all came back, so the delete is offered again.
    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    public async Task ARestoreThatWasStoppedLeavesTheCutDelete(string root)
    {
        await CutFolderAsync(root, 5, 4);
        var plan = await _rig.Runner.PlanRestoreAsync((await OneAsync()).Restore!, _rig.Context, new Progress<CardNews>(), CancellationToken.None);
        using var stop = new CancellationTokenSource();
        var commits = 0;
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathCommit && ++commits == 2)
            {
                stop.Cancel();
            }
        };
        var result = await _rig.Runner.RestoreAsync(plan, plan.Question is null ? null : FileAnswer.Yes, new Progress<CardNews>(), stop.Token);
        _rig.Bay.BeforePathRequest = null;

        Assert.Equal((CardNewsKind.Warn, false), (result.News.Kind, result.Sent));
        Assert.Single(_rig.Open);
        Assert.Contains("of its 5 files are still on the PS2.", (await OneAsync()).News.Detail, StringComparison.Ordinal);
    }
}
