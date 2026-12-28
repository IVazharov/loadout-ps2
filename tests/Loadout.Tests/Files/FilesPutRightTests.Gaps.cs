using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using static Loadout.Files.PutRightRig;

namespace Loadout.Files;

// A test for each fault no other test caught, and for the .part a closed change leaves.
public sealed partial class FilesPutRightTests
{
    // ---- What a wrong file, a lost record or untrue news would come of ----

    // This PC's newest copy is of another content: only the one with the old file's SHA-256 goes back.
    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    [InlineData(Card)]
    public async Task OnlyTheCopyWithTheOldFilesHashGoesBack(string root)
    {
        Lost(root);
        _rig.Remove(root + Name + ".bak");
        _rig.Rig.Clock.Advance(TimeSpan.FromMinutes(5));
        _rig.Keep(root + Name, Made(5000, 66), PcCopyKind.Replaced);
        await RestoresAsync(await OneAsync(), root + Name, _old);
    }

    [Theory]
    [InlineData(Disk, true)]
    [InlineData(Stick, true)]
    [InlineData(Card, true)]
    [InlineData(Disk, false)]
    public async Task AFolderThatCantBeListedLeavesTheRecord(string root, bool copied)
    {
        if (copied)
        {
            await CutFolderAsync(root, 5, 3);
        }
        else
        {
            _rig.Set(root + "CFG/f", _old);
            _rig.Cut(FilesChange.Delete, root + "CFG", null, null, files: 5);
        }

        _rig.Bay.PathListStatus = path => path == root + "CFG" ? BayWire.StatusIo : 0;
        await FindsNothingAsync(closed: false);
        _rig.Bay.PathListStatus = null;
        Assert.Contains(" still on the PS2.", (await OneAsync()).News.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Disk)]
    [InlineData(Card)]
    public async Task ARestoreWhoseAnswerIsLostNeverSaysThatNothingWasRestored(string root)
    {
        Lost(root);
        var find = await OneAsync();
        var command = root == Card ? BayWire.CommandPathCommit : BayWire.CommandPathRename;
        _rig.Bay.HangUpOn = (command, _rig.Bay.Commands.Count(each => each == command) + 1);
        _rig.Bay.HangUpAfterDoing = true;
        var result = await _rig.RestoreAsync(find);
        Assert.Equal((CardNewsKind.Error, "Loadout doesn't know whether BOOT.ELF was restored"), (result.News.Kind, result.News.Headline));
        Assert.Single(_rig.Open);
        Assert.Equal(_old, _rig.Get(root + Name));
    }

    // A pair's -EBUSY isn't an install.
    [Theory]
    [InlineData(Stick)]
    [InlineData(Disk)]
    public async Task ARestoreRefusedForAPairSaysSo(string root)
    {
        Lost(root);
        _rig.Remove(root + Name + ".bak");
        var find = await OneAsync();
        _rig.Bay.PathWriteStatus = _ => BayWire.StatusBusy;
        var result = await _rig.RestoreAsync(find);
        Assert.Equal("Nothing was restored", result.News.Headline);
        Assert.Equal(root == Stick, result.News.Detail == FilesTexts.TwoNames);
        Assert.Single(_rig.Open);
    }

    private async Task<(FilesFind Find, byte[] Sent)> LongToTellAsync()
    {
        var sent = Made(3_100_000, 6);
        _rig.Set(Card + Name, sent[..70_000]);
        _rig.Set(Card + Name + ".part", sent);
        _rig.Cut(FilesChange.Write, Card + Name, null, sent);
        var find = await OneAsync();
        Assert.NotNull(find.Check);
        return (find, sent);
    }

    [Fact]
    public async Task ACheckThatCantTellLeavesTheRecord()
    {
        var (find, _) = await LongToTellAsync();
        _rig.Bay.FailReads(Card + Name + ".part", 1000);
        var known = await _rig.CheckAsync(find);
        Assert.Equal((CardNewsKind.Warn, "Loadout couldn't check BOOT.ELF"), (known.News.Kind, known.News.Headline));
        Assert.NotNull(known.Check);
        Assert.Single(_rig.Open);
    }

    [Fact]
    public async Task ACheckThatTellsOnceClosesAndNotesThePart()
    {
        var (find, sent) = await LongToTellAsync();
        var known = await _rig.CheckAsync(find);
        Assert.EndsWith("Delete only BOOT.ELF, then copy it again.", known.News.Detail, StringComparison.Ordinal);
        Assert.Empty(_rig.Open);
        Assert.True(_rig.Rig.Copies.IsProvenPart(Card + Name, _rig.Key, Hash(sent[..70_000])));
    }

    // The file is whole, and its .bak is a part: that is noted as the record closes.
    [Fact]
    public async Task ACheckThatFindsItWholeNotesWhatItLeft()
    {
        var (old, sent) = (Made(3_000_000, 5), Made(3_100_000, 6));
        _rig.Set(Card + Name, old);
        _rig.Set(Card + Name + ".bak", old[..70_000]);
        _rig.Cut(FilesChange.Replace, Card + Name, old, sent);
        var find = await OneAsync();
        Assert.NotNull(find.Check);
        Assert.Equal(CardNewsKind.Ok, (await _rig.CheckAsync(find)).News.Kind);
        Assert.Empty(_rig.Open);
        Assert.True(_rig.Rig.Copies.IsNotedPart(Card + Name + ".bak", _rig.Key, Hash(old[..70_000])));
    }

    [Fact]
    public async Task ACheckOnAnotherPs2ReadsNothing()
    {
        var (find, _) = await LongToTellAsync();
        _rig.Bay.PathRequests.Clear();
        var known = await _rig.CheckAsync(find with { Record = find.Record with { ConsoleKey = "another" } });
        Assert.StartsWith("It is on another PS2.", known.News.Detail, StringComparison.Ordinal);
        Assert.Empty(_rig.Bay.PathRequests);
        Assert.Single(_rig.Open);
    }

    // As long as the old file, but it can't be read to its end: this PC's copy goes back, and the .bak stays as it is.
    [Fact]
    public async Task ABakThatCantBeReadIsNeverGivenTheName()
    {
        Lost(Disk);
        var find = await OneAsync();
        _rig.Bay.FailReads(Disk + Name + ".bak", 1000);
        Assert.Equal(CardNewsKind.Ok, (await _rig.RestoreAsync(find)).News.Kind);
        Assert.DoesNotContain(_rig.Bay.PathRequests, request => request.Command == BayWire.CommandPathRename);
        Assert.Equal(_old, _rig.Get(Disk + Name));
        Assert.Equal(_old, _rig.Get(Disk + Name + ".bak"));
    }

    // Two files that differ only past their first 512 KB.
    [Theory]
    [InlineData(524_289)]
    [InlineData(599_999)]
    public async Task APairIsComparedToItsEnd(int differs)
    {
        var one = Made(600_000, 4);
        var other = one.ToArray();
        other[differs]++;
        _rig.Set(Stick + Name, one);
        _rig.Set(Stick + Name + ".part", other);
        _rig.Set(Stick + Name + ".bak", _old);
        _rig.Cut(FilesChange.Replace, Stick + Name, _old, other);
        await FindsNothingAsync();
    }

    // Each of the three takes about 14 s to read.
    [Fact]
    public async Task TheTimeAConnectReadsIsForAllChangesTogether()
    {
        foreach (var name in new[] { "a", "b", "c" })
        {
            var sent = Made(900_000, name[0]);
            _rig.Set(Card + name, sent);
            _rig.Cut(FilesChange.Write, Card + name, null, sent);
        }

        var find = await OneAsync();
        Assert.Equal((Card + "c", true), (find.Record.Ps2Path, find.Check is not null));
        Assert.Equal([Card + "a", Card + "b"], _rig.Reads());
        Assert.Single(_rig.Open);
    }

    // The stick finds a name in any case, the hard disk doesn't.
    [Theory]
    [InlineData(Stick, 1)]
    [InlineData(Disk, 2)]
    public async Task ChangesInTwoSpellingsAreOfOneFileOnTheStickOnly(string root, int files)
    {
        var (second, last) = (Made(5000, 31), Made(5000, 30));
        foreach (var name in files == 1 ? new[] { "BOOT.ELF" } : ["boot.elf", "BOOT.ELF"])
        {
            _rig.Set(root + name + ".bak", second);
            _rig.Set(root + name + ".part", last);
        }

        _rig.Cut(FilesChange.Replace, root + "boot.elf", files == 1 ? _old : second, files == 1 ? second : last);
        _rig.Cut(FilesChange.Replace, root + "BOOT.ELF", second, last);
        var finds = await _rig.FindAsync();
        Assert.Equal(files, finds.Count);
        Assert.Equal(files, _rig.Open.Count);
        Assert.Equal(root + "BOOT.ELF", finds[^1].Record.Ps2Path);
        await _rig.RestoreAsync(finds[^1]);
        Assert.Equal(second, _rig.Get(root + "BOOT.ELF"));
    }

    // A record of before 0.12.0-dev.304.
    [Theory]
    [InlineData(5000, 2000, true)]
    [InlineData(null, 5000, false)]
    [InlineData(5000, null, false)]
    public async Task ACardsRenameWithoutAHashGoesByTheSize(int? old, int? renamed, bool told)
    {
        _rig.Set(Card + "other", _new);
        foreach (var (name, size) in new[] { (Name, old), ("wLE.ELF", renamed) })
        {
            if (size is { } bytes)
            {
                _rig.Set(Card + name, _old[..bytes]);
            }
        }

        _rig.Rig.Records.Open(
            new FilesRecord(0, _rig.Key, FilesChange.Rename, Card + Name, Card + "wLE.ELF", 5000, null, 5000, null, null, null, _rig.Rig.Clock.GetUtcNow(), PlaceMark.None));
        if (!told)
        {
            await FindsNothingAsync();
            return;
        }

        Assert.Equal("Renaming BOOT.ELF on memory card 1 didn't finish", (await OneAsync()).News.Headline);
        Assert.True(_rig.Rig.Copies.IsNotedPart(Card + "wLE.ELF", _rig.Key, Hash(_old[..2000])));
    }

    // A bad contact in the first pass only: the second one gives the file whole.
    [Fact]
    public async Task ACardFileThatComesShortIsReadOnceMore()
    {
        _rig.Set(Card + Name, _new);
        _rig.Cut(FilesChange.Write, Card + Name, null, _new);
        _rig.Bay.FailReads(Card + Name, 1000);
        var starts = 0;
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            // One pass asks at 0 and once more where it came short.
            if (command == BayWire.CommandPathRead && ++starts == 3)
            {
                _rig.Bay.FailReads(Card + Name, _new.Length);
            }
        };
        await FindsNothingAsync();
        Assert.True(starts >= 3);
    }

    // ---- The smaller ones ----

    [Fact]
    public async Task ACancelAfterTheLastLookClosesNothing()
    {
        _rig.Set(Disk + Name + ".part", _new);
        _rig.Cut(FilesChange.Replace, Disk + Name, _old, _new, copy: false);
        using var cancel = new CancellationTokenSource();
        _rig.Bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathTree && path == Disk + Name + ".part")
            {
                cancel.Cancel();
            }
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _rig.FindAsync(cancel.Token));
        Assert.Single(_rig.Open);
    }

    // Loadout Bay refuses a change to another stick itself; Loadout doesn't even ask for it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStickSwappedRightBeforeTheRestoresChangeIsAskedForNone(bool bak)
    {
        Lost(Stick);
        if (!bak)
        {
            _rig.Remove(Stick + Name + ".bak");
        }

        var find = await OneAsync();
        var written = false;
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            // As the .bak is read, or once the last byte of the copy went, before anything else is asked.
            if (bak ? command == BayWire.CommandPathRead : written)
            {
                _rig.Rig.PutIn(CopyRig.AnotherStick);
            }

            written |= command == BayWire.CommandPathWrite;
        };
        Assert.NotEqual(CardNewsKind.Ok, (await _rig.RestoreAsync(find)).News.Kind);
        Assert.DoesNotContain(_rig.Bay.PathRequests, request => request.Command is BayWire.CommandPathRename or BayWire.CommandPathCommit);
        Assert.Single(_rig.Open);
    }

    [Fact]
    public async Task ACardSwappedSinceTheConnectionBeganIsntRead()
    {
        Lost(Card);
        using var bay = await _rig.Rig.ConnectAsync();
        var info = await bay.GetConsoleInfoAsync();
        _rig.Bay.PathRequests.Clear();
        _rig.Bay.SwapCard(0, new FakeCard().WithFile(Name, _new));
        Assert.Empty(await FilesPutRight.FindAsync(bay, info, _rig.Rig.Records, _rig.Rig.Copies, CancellationToken.None));
        Assert.Empty(_rig.Bay.PathRequests);
        Assert.Single(_rig.Open);
    }

    [Fact]
    public void ADatabaseThatCantBeReadHasNothingOpen()
    {
        _rig.Rig.DatabaseIsFile = true;
        Lost(Disk);
        var (records, key, file) = (_rig.Rig.Records, _rig.Key, _rig.Rig.Store.DatabasePath);
        Assert.True(records.AnyOpen() && records.AnyOpenOn(key) && !records.AnyOpenOn("another") && !records.AnyOpenOn(null));
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.False(records.AnyOpen());
            Assert.False(records.AnyOpenOn(key));
        }

        Assert.True(records.AnyOpen());
    }

    [Fact]
    public async Task AFolderThatHeldNoFileHasNothingToTell()
    {
        _rig.Folder(Disk + "CFG");
        _rig.Cut(FilesChange.Delete, Disk + "CFG", null, null, files: 0);
        await FindsNothingAsync();
        Assert.Empty(_rig.Bay.PathRequests);
    }

    // A PC wrote the stick's names in another case.
    [Fact]
    public async Task TheStickHasAFoldersFilesInAnyCase()
    {
        await CutFolderAsync(Stick, 3, 1);
        _rig.Remove(Stick + "CFG/f1");
        _rig.Remove(Stick + "CFG/f2");
        _rig.Set(Stick + "CFG/F1", Made(41, 1));
        _rig.Set(Stick + "CFG/F2", Made(42, 2));
        Assert.Contains("2 of its 3 files are still on the PS2.", (await OneAsync()).News.Detail, StringComparison.Ordinal);
        _rig.Set(Stick + "CFG/F0", Made(40, 0));
        await FindsNothingAsync();
    }

    [Fact]
    public async Task AStickThatCantBeListedLeavesItsRecordsAndTheOthersGoOn()
    {
        Lost(Stick);
        _rig.Set(Disk + "x.bak", _old);
        _rig.Set(Disk + "x.part", _new);
        _rig.Cut(FilesChange.Replace, Disk + "x", _old, _new);
        _rig.Bay.PathListStatus = path => path == Stick ? BayWire.StatusIo : 0;
        Assert.Equal(Disk + "x", (await OneAsync()).Record.Ps2Path);
        _rig.Bay.PathListStatus = null;
        Assert.Equal(2, (await _rig.FindAsync()).Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARestoredFileIsNamedByItsDate(bool known)
    {
        var copies = _rig.Rig.Copies;
        var target = copies.Start(PcCopyKind.Replaced, PlaceOf(Disk), Name, folder: false, _rig.Key, PlaceMark.None);
        var file = copies.Add(target, string.Empty, _old.Length, known ? new DateTime(2026, 11, 20, 12, 0, 0) : null);
        file.Write(_old);
        await copies.KeepAsync(file);
        _rig.Set(Disk + Name + ".part", _new);
        _rig.Rig.Records.Open(
            new FilesRecord(0, _rig.Key, FilesChange.Replace, Disk + Name, null, _old.Length, Hash(_old), _new.Length, null, null, target.Batch, _rig.Rig.Clock.GetUtcNow(), PlaceMark.None));
        var result = await _rig.RestoreAsync(await OneAsync());
        Assert.Equal(known ? "The version of 20 Nov 2026." : "The version from before the last change.", result.News.Detail);
    }

    [Fact]
    public async Task ACutRenameIsHeldUntilTheUserSaysItWasChecked()
    {
        await PairAsync();
        var find = await OneAsync();
        await _rig.Runner.LeaveFindAsync(find);
        await FindsNothingAsync();
        Assert.Equal(CardNewsKind.Ok, (await _rig.SendAsync(A, _new)).News.Kind);
    }

    // ---- The .part a closed change leaves is Loadout's own ----

    private async Task<string> BodyOfDeleteAsync(string root, string name)
    {
        var plan = await _rig.Runner.PlanDeleteAsync(await _rig.Rig.ReadAsync(PlaceOf(root)), [name], _rig.Context, new Progress<CardNews>(), CancellationToken.None);
        return plan.Question!.Body;
    }

    private const string OnlyUnfinished = "This is only an unfinished copy, so Loadout keeps no copy of it.";

    private static readonly int First = BayWire.PathChunkMaxBytes(0);

    // The PS2 went off in the bytes: the run closes the record itself, as nothing else changed.
    [Theory]
    [InlineData(Disk, 1)]
    [InlineData(Disk, 2)]
    [InlineData(Stick, 1)]
    [InlineData(Stick, 3)]
    public async Task ThePartOfASendThatWasLostIsLoadoutsOwn(string root, int chunks)
    {
        _rig.Bay.CutAfterSteps(chunks);
        await _rig.SendAsync(root + "film", Made(150_000, 3));
        _rig.NoCut();
        Assert.Empty(_rig.Open);
        Assert.NotNull(_rig.Get(root + "film.part"));
        Assert.StartsWith(OnlyUnfinished, await BodyOfDeleteAsync(root, "film.part"), StringComparison.Ordinal);

        // Sent again, it goes without a copy, too.
        Assert.Equal(CardNewsKind.Ok, (await _rig.SendAsync(root + "film", Made(150_000, 3))).News.Kind);
        Assert.Empty(_rig.KeptHere());
    }

    // A card can't be told from another, so its .part is copied first.
    [Fact]
    public async Task ThePartOfASendToACardThatWasLostIsCopiedFirst()
    {
        _rig.Set(Card + "other", _old);
        _rig.Bay.CutAfterSteps(1);
        await _rig.SendAsync(Card + "film", Made(150_000, 3));
        _rig.NoCut();
        Assert.Empty(_rig.Open);
        Assert.NotNull(_rig.Get(Card + "film.part"));
        Assert.DoesNotContain(OnlyUnfinished, await BodyOfDeleteAsync(Card, "film.part"), StringComparison.Ordinal);
    }

    private async Task<FileRowState> StateOfAsync(string root, string name)
    {
        var folder = await _rig.Rig.ReadAsync(PlaceOf(root));
        var pane = FolderPane.Of(folder, PanesScene.Places(), _rig.Context, FolderKnown.Read(folder, _rig.Context, _rig.Rig.Copies));
        return pane.Rows.Single(row => row.Name == name).State;
    }

    // As in PCSX2: the copy is cut in its bytes, so its record closes and no Connect tells of it. The list says what the .part is,
    // on a memory card too, though there a delete still copies it first.
    [Theory]
    [InlineData(Disk, 1)]
    [InlineData(Disk, 3)]
    [InlineData(Stick, 1)]
    [InlineData(Stick, 3)]
    [InlineData(Card, 1)]
    [InlineData(Card, 3)]
    public async Task ThePartOfASendCutInItsBytesIsShownAsUnfinished(string root, int chunks)
    {
        _rig.Set(root + "other", _old);
        _rig.Bay.CutAfterSteps(chunks);
        await _rig.SendAsync(root + "film", Made(250_000, 3));
        _rig.NoCut();
        await FindsNothingAsync();
        Assert.Equal(FileRowState.Unfinished, await StateOfAsync(root, "film.part"));

        // Another file of that name, by its size, isn't.
        _rig.Set(root + "film.part", Made(777, 3));
        Assert.Equal(FileRowState.None, await StateOfAsync(root, "film.part"));
    }

    // A PS2 that goes off within a chunk leaves the card's file at the end of one of the chunk's writes.
    [Theory]
    [InlineData(0, true)]
    [InlineData(56, true)]
    [InlineData(56 + 16_384, true)]
    [InlineData(57, false)]
    public async Task ACardsPartCutWithinAChunkIsShownAsUnfinished(int more, bool shown)
    {
        var sent = Made(250_000, 3);
        _rig.Set(Card + "other", _old);
        _rig.Bay.CutAfterSteps(2);
        await _rig.SendAsync(Card + "film", sent);
        _rig.NoCut();
        _rig.Set(Card + "film.part", sent[..(First + more)]);
        Assert.Equal(shown ? FileRowState.Unfinished : FileRowState.None, await StateOfAsync(Card, "film.part"));
        Assert.DoesNotContain(OnlyUnfinished, await BodyOfDeleteAsync(Card, "film.part"), StringComparison.Ordinal);
    }

    // Nor does the next copy of the file take it without a copy, and once that is whole, a .part of that size is somebody's.
    [Fact]
    public async Task ACardsUnfinishedCopyIsKeptAsItIsSentAgain()
    {
        var sent = Made(150_000, 3);
        _rig.Set(Card + "other", _old);
        _rig.Bay.CutAfterSteps(1);
        await _rig.SendAsync(Card + "film", sent);
        _rig.NoCut();
        var left = _rig.Get(Card + "film.part")!;
        Assert.Equal(CardNewsKind.Ok, (await _rig.SendAsync(Card + "film", sent)).News.Kind);
        Assert.True(_rig.IsKeptHere(left));
        _rig.Set(Card + "film.part", left);
        Assert.Equal(FileRowState.None, await StateOfAsync(Card, "film.part"));
    }

    // The stick's driver notes the size of a .part that is written each 16 MiB: the sizes are those a cut left in PCSX2.
    [Theory]
    [InlineData(8_000_000, 0)]
    [InlineData(26_803_712, 16_842_240)]
    [InlineData(33_619_456, 33_619_456)]
    [InlineData(33_619_456 - 65_536, 16_842_240)]
    [InlineData(33_619_456 - 65_536, 33_619_456)]
    public void TheSizesACutLeavesOnTheStickAreThoseItsDriverNoted(long arrived, long left) =>
        Assert.Contains(left, UnfinishedParts.LeftBy(Place.Stick, arrived, 62_914_560));

    // The PS2 went off before the stick's driver noted the size: the .part has none, and is Loadout's own still.
    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    public async Task AnEmptyPartOfASendThatWasLostIsLoadoutsOwn(string root)
    {
        _rig.Set(root + "film.part", []);
        _rig.Cut(FilesChange.Write, root + "film", null, Made(200_000, 3));
        await FindsNothingAsync();
        Assert.StartsWith(OnlyUnfinished, await BodyOfDeleteAsync(root, "film.part"), StringComparison.Ordinal);
    }

    // The next Connect closes the record: the .part has the size of a send cut between two chunks, or of the whole file.
    [Theory]
    [InlineData(Disk, 0, true)]
    [InlineData(Stick, 0, true)]
    [InlineData(Stick, 65_536, true)]
    [InlineData(Stick, 1, false)]
    [InlineData(Disk, -1, false)]
    [InlineData(Card, 0, false)]
    public async Task ThePartOfAChangeThatClosesIsLoadoutsOwnWhereItsSizeTells(string root, int more, bool ours)
    {
        var sent = Made(200_000, 3);
        _rig.Set(root + "film", _old);
        _rig.Set(root + "film.part", sent[..(First + more)]);
        _rig.Cut(FilesChange.Replace, root + "film", _old, sent);
        Assert.StartsWith(OnlyUnfinished, await BodyOfDeleteAsync(root, "film.part"), StringComparison.Ordinal);
        await FindsNothingAsync();
        Assert.Equal(ours, (await BodyOfDeleteAsync(root, "film.part")).StartsWith(OnlyUnfinished, StringComparison.Ordinal));
        if (!ours)
        {
            return;
        }

        // A person's own of another size since, or on another stick, isn't.
        _rig.Set(root + "film.part", Made(777, 3));
        Assert.DoesNotContain(OnlyUnfinished, await BodyOfDeleteAsync(root, "film.part"), StringComparison.Ordinal);
        _rig.Set(root + "film.part", sent[..(First + more)]);
        if (root == Stick)
        {
            _rig.Rig.PutIn(CopyRig.AnotherStick);
            Assert.DoesNotContain(OnlyUnfinished, await BodyOfDeleteAsync(root, "film.part"), StringComparison.Ordinal);
            _rig.Rig.PutIn(CopyRig.Stick);
        }

        // Once it is deleted, the next one of that name is a person's, as long or not.
        await _rig.DeleteAsync(root + "film.part");
        _rig.Set(root + "film.part", sent[..(First + more)]);
        Assert.DoesNotContain(OnlyUnfinished, await BodyOfDeleteAsync(root, "film.part"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ThePartOfARestoredOrLeftFindIsLoadoutsOwn(bool restored)
    {
        Lost(Disk);
        var find = await OneAsync();
        if (restored)
        {
            await _rig.RestoreAsync(find);
        }
        else
        {
            await _rig.Runner.LeaveFindAsync(find);
        }

        Assert.Empty(_rig.Open);
        Assert.StartsWith(OnlyUnfinished, await BodyOfDeleteAsync(Disk, Name + ".part"), StringComparison.Ordinal);
    }
}
