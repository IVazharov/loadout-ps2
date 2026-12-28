using Loadout.Bay;
using Loadout.Cards;

namespace Loadout.Files;

public sealed partial class DeleteFilesTests
{
    // F1 of the big test: each of a folder's folders is made here in a moment, and thousands of them take longer than the 30 seconds after which
    // Loadout Bay hangs up on a Loadout it hears nothing of.
    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    [InlineData(Card)]
    public async Task ADeleteWhoseManyFoldersTakeLongHereKeepsTheConnection(string root)
    {
        Ready(root);
        for (var i = 0; i < 9; i++)
        {
            Put(root + "CFG/" + i + "/a", 10, i);
        }

        var plan = await AskedAsync(root, string.Empty, "CFG");
        _rig.Bay.HangsUpWhenIdle = true;
        _rig.MakeKeptFolder = folder =>
        {
            _rig.IsBusyFor(TimeSpan.FromSeconds(7));
            return PcFile.TryMakeFolder(folder);
        };
        var began = _rig.Clock.GetUtcNow();

        var result = await DeleteAsync(plan);

        Assert.True(_rig.Clock.GetUtcNow() - began > TimeSpan.FromSeconds(60));
        Assert.Equal((CardNewsKind.Ok, "Deleted CFG from " + PlaceOf(root).InWords), (result.News.Kind, result.News.Headline));
        Assert.False(FolderIsThere(root + "CFG"));
        Assert.Equal(9, KeptHere().Length);
    }

    // One folder alone may take that long too, as on a share of the network: the HELLO doesn't wait for this PC's work.
    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    [InlineData(Card)]
    public async Task ADeleteOfWhichOneFolderTakesMinutesHereKeepsTheConnection(string root)
    {
        Scene(root);
        var plan = await AskedAsync(root, string.Empty, "CFG");
        _rig.Bay.HangsUpWhenIdle = true;
        var made = 0;
        _rig.MakeKeptFolder = folder =>
        {
            _rig.IsBusyFor(++made == 5 ? TimeSpan.FromMinutes(3) : TimeSpan.Zero);
            return PcFile.TryMakeFolder(folder);
        };

        var result = await DeleteAsync(plan);

        Assert.True(made >= 5);
        Assert.Equal((CardNewsKind.Ok, "Deleted CFG from " + PlaceOf(root).InWords), (result.News.Kind, result.News.Headline));
        Assert.False(FolderIsThere(root + "CFG"));
    }

    // Fault A of the big test: at six times the speed Loadout Bay's 30 seconds are 5, and it hung up while this PC made the folders of a copy. The one
    // under way then went on beside the job's end, which read the list of folders it adds to. Each folder in turn, the copies' own ones too.
    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    [InlineData(Card)]
    public async Task AConnectionLostWhileAFolderIsMadeHereLeavesNothing(string root)
    {
        for (var n = 1; ; n++)
        {
            using var rig = new DeleteFilesTests();
            var (result, made) = await rig.LostAtFolderAsync(root, n);
            if (made < n)
            {
                Assert.Equal((CardNewsKind.Ok, true), (result.News.Kind, n > 5));
                break;
            }
        }
    }

    private async Task<(FilesResult Result, int Made)> LostAtFolderAsync(string root, int folder)
    {
        var files = Scene(root);
        var plan = await AskedAsync(root, string.Empty, "CFG");
        var made = 0;
        _rig.MakeKeptFolder = path =>
        {
            if (++made == folder)
            {
                _rig.LosesTheBay();
            }

            return PcFile.TryMakeFolder(path);
        };

        var result = await _rig.EndsAsync(DeleteAsync(plan));

        if (made >= folder)
        {
            AssertLostInTheCopy(result, files);
        }

        return (result, made);
    }

    // A file's bytes on their way to this PC's drive, and the file as it is brought to the disk, named and recorded.
    [Theory]
    [InlineData(Disk, "write")]
    [InlineData(Stick, "write")]
    [InlineData(Card, "write")]
    [InlineData(Disk, "flush")]
    [InlineData(Stick, "flush")]
    [InlineData(Card, "flush")]
    public async Task AConnectionLostWhileAFileIsKeptHereLeavesNothing(string root, string at)
    {
        var files = Scene(root);
        var plan = await AskedAsync(root, string.Empty, "CFG");
        _rig.LosesTheBayAt(at);

        AssertLostInTheCopy(await _rig.EndsAsync(DeleteAsync(plan)), files);
    }

    private void AssertLostInTheCopy(FilesResult result, Dictionary<string, byte[]> files)
    {
        Assert.Equal(
            (CardNewsKind.Error, "Nothing was deleted: the connection to Loadout Bay was lost",
                "Loadout was still copying to this PC. Connect again, then delete again."),
            Said(result));
        AssertNothingDeleted(result, files);
        Assert.False(_rig.EndedBeside, "The job ended while a step of it still went on.");
        Assert.Empty(_rig.AllKept());
        Assert.Equal(0, _rig.KeptRecords());
    }

    // What a person put into a folder of the copy meanwhile stays, with the folders it is in and their records.
    [Fact]
    public async Task WhatAPersonPutInAFolderOfTheLostCopyStays()
    {
        Scene(Stick);
        var plan = await AskedAsync(Stick, string.Empty, "CFG");
        string? mine = null;
        _rig.MakeKeptFolder = folder =>
        {
            var made = PcFile.TryMakeFolder(folder);
            if (Path.GetFileName(folder) == "sub")
            {
                mine = Path.Combine(folder, "mine.txt");
                File.WriteAllText(mine, "mine");
                _rig.LosesTheBay();
            }

            return made;
        };

        var result = await _rig.EndsAsync(DeleteAsync(plan));

        Assert.Equal("Nothing was deleted: the connection to Loadout Bay was lost", result.News.Headline);
        Assert.Equal(mine, Assert.Single(KeptHere()));
        Assert.Equal(2, _rig.KeptRecords());
        Assert.False(_rig.EndedBeside);
    }

    // The first of several items makes the folders the others go in too: ended in the second one's copy, all of them go. What a person has there stays,
    // from before or made meanwhile, with the folders it is in.
    [Theory]
    [InlineData(Disk, "folder", false, "")]
    [InlineData(Disk, "file", false, "")]
    [InlineData(Disk, "folder", true, "")]
    [InlineData(Disk, "file", true, "")]
    [InlineData(Stick, "file", false, "")]
    [InlineData(Stick, "file", true, "")]
    [InlineData(Card, "file", false, "")]
    [InlineData(Card, "file", true, "")]
    [InlineData(Stick, "file", false, "before")]
    [InlineData(Stick, "file", true, "before")]
    [InlineData(Stick, "file", false, "meanwhile")]
    [InlineData(Stick, "file", true, "meanwhile")]
    public async Task EndedInTheSecondItemsCopyNothingOfEitherStays(string root, string at, bool cancelled, string own)
    {
        Ready(root);
        var files = new Dictionary<string, byte[]> { [root + "one/a"] = Put(root + "one/a", 10, 1), [root + "two/b"] = Put(root + "two/b", 10, 2) };
        var mine = Path.Combine(DayFolder(root), "mine");
        if (own == "before")
        {
            Directory.CreateDirectory(mine);
        }

        var plan = await AskedAsync(root, string.Empty, "one", "two");
        using var cancel = new CancellationTokenSource();
        var (ended, second) = (0, false);
        void Ends(string step)
        {
            if (step != at || ended > 0 || !second)
            {
                return;
            }

            Assert.Contains(KeptHere(), file => Path.GetFileName(file) == "a");

            ended++;
            if (own == "meanwhile")
            {
                Directory.CreateDirectory(mine);
            }

            if (cancelled)
            {
                cancel.Cancel();
            }
            else
            {
                _rig.LosesTheBay();
            }
        }

        _rig.MakeKeptFolder = folder =>
        {
            second |= Path.GetFileName(folder) == "two";
            Ends("folder");
            return PcFile.TryMakeFolder(folder);
        };
        _rig.FlushKept = _ => Ends("file");

        var result = await _rig.EndsAsync(DeleteAsync(plan, ct: cancel.Token));

        Assert.Equal(1, ended);
        Assert.Equal(cancelled ? "Nothing was deleted" : "Nothing was deleted: the connection to Loadout Bay was lost", result.News.Headline);
        AssertNothingDeleted(result, files);
        Assert.Equal(own.Length > 0, Directory.Exists(mine));
        Assert.Equal(own.Length > 0 ? Path.GetRelativePath(_rig.Kept, mine).Split('\\').Length : 0, _rig.AllKept().Length);
        Assert.Equal(0, _rig.KeptRecords());
    }

    // The share with the copies went away as the PS2 did: the first try of all says so, not one for each item.
    [Fact]
    public async Task OnceTheDriveWithTheCopiesIsGoneNoOtherItemIsTried()
    {
        Ready(Stick);
        var files = Enumerable.Range(0, 5).ToDictionary(i => Stick + i + "/a", i => Put(Stick + i + "/a", 10, i));
        var plan = await AskedAsync(Stick, string.Empty, "0", "1", "2", "3", "4");
        var (flushed, tries) = (0, 0);
        _rig.FlushKept = _ =>
        {
            if (++flushed == 9)
            {
                _rig.LosesTheBay();
            }
        };
        _rig.BeforeKeptGoes = () =>
        {
            tries++;
            throw new IOException("The network path was not found.", unchecked((int)0x80070035));
        };

        var result = await _rig.EndsAsync(DeleteAsync(plan));

        Assert.Equal("Nothing was deleted: the connection to Loadout Bay was lost", result.News.Headline);
        Assert.Equal(1, tries);
        Assert.All(files, file => Assert.Equal(file.Value, OnPs2(file.Key)));
    }

    // Two that don't read leave nothing of the try either: neither as the news name them, nor once they went without a copy.
    [Fact]
    public async Task TwoThatDontReadLeaveNoFolderHere()
    {
        Put(Disk + "one/a", 10, 1);
        Put(Disk + "two/b", 10, 2);
        Unreadable(Disk + "one/a");
        Unreadable(Disk + "two/b");

        var first = await DeleteAsync(Disk, "one", "two");

        Assert.Equal(CardNewsKind.Error, first.News.Kind);
        Assert.Equal((0, 0), (_rig.AllKept().Length, _rig.KeptRecords()));
        var plan = await AskedAgainAsync(first, Disk, string.Empty, "one", "two");
        Assert.Equal(CardNewsKind.Ok, (await DeleteAsync(plan)).News.Kind);
        Assert.False(FolderIsThere(Disk + "one") || FolderIsThere(Disk + "two"));
        Assert.Equal((0, 0), (_rig.AllKept().Length, _rig.KeptRecords()));
    }

    // A cancel waits for the folder under way too.
    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public async Task ACancelWhileAFolderIsMadeHereLeavesNothing(int folder)
    {
        var files = Scene(Stick);
        var plan = await AskedAsync(Stick, string.Empty, "CFG");
        using var cancel = new CancellationTokenSource();
        var made = 0;
        _rig.MakeKeptFolder = path =>
        {
            if (++made == folder)
            {
                cancel.Cancel();
                Thread.Sleep(300);
            }

            return PcFile.TryMakeFolder(path);
        };

        var result = await DeleteAsync(plan, ct: cancel.Token);

        Assert.Equal("You stopped the copy to this PC before it finished. Everything is still on the PS2.", result.News.Detail);
        AssertNothingDeleted(result, files);
        Assert.Empty(_rig.AllKept());
        Assert.Equal(0, _rig.KeptRecords());
    }
}
