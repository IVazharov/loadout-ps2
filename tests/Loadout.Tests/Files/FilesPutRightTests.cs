using System.Globalization;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using static Loadout.Files.PutRightRig;

namespace Loadout.Files;

/// <summary>
/// What the next Connect makes of a change that was cut short (<see cref="FilesPutRight"/>), one kind of cut after
/// the other, and its Restore.
/// </summary>
public sealed partial class FilesPutRightTests : IDisposable
{
    private const string Name = "BOOT.ELF";
    private const string CardCut = "The PS2 went off or the card came out.";

    // The other name of the file, after BOOT.ELF.
    private static string TwoNames(string other) => "It lists one file as BOOT.ELF and as " + other
        + ". Delete neither yet: plug the stick into this PC, right-click it in File Explorer, then Properties, Tools, Check.";

    private readonly PutRightRig _rig = new();
    private readonly byte[] _old = Made(5000, 1);
    private readonly byte[] _new = Made(7000, 2);

    public void Dispose() => _rig.Dispose();

    private static string PlaceIn(string root) => root == Card ? "memory card 1" : root == Stick ? "the USB stick" : "+OPL";

    private static string Where(string root) => root == Card ? " on memory card 1" : root == Stick ? " on the USB stick" : " in +OPL";

    private static string Cause(string root) => root == Card ? CardCut
        : root == Stick ? "The PS2 went off or the stick came out."
        : "The PS2 went off or the connection was lost.";

    private async Task FindsNothingAsync(bool closed = true)
    {
        var finds = await _rig.FindAsync();
        Assert.True(finds.Count == 0, string.Join(", ", finds.Select(find => find.News)));
        Assert.Equal(0, _rig.Changes());
        Assert.Equal(closed ? 0 : 1, _rig.Open.Count);
    }

    private async Task<FilesFind> OneAsync()
    {
        var find = Assert.Single(await _rig.FindAsync());
        Assert.Equal(0, _rig.Changes());
        return find;
    }

    private async Task RestoresAsync(FilesFind find, string path, byte[] bytes)
    {
        var result = await _rig.RestoreAsync(find);
        Assert.Equal((CardNewsKind.Ok, "BOOT.ELF is restored"), (result.News.Kind, result.News.Headline));
        Assert.Equal(bytes, _rig.Get(path));
        Assert.DoesNotContain(_rig.Open, record => record.Id == find.Record.Id);
        Assert.Empty(await _rig.FindAsync());
        Assert.Empty(_rig.Open);
    }

    // The state a replace leaves between its two renames; on a card the name may have a part.
    private FilesRecord Lost(string root, bool copy = true)
    {
        _rig.Set(root + Name + ".bak", _old);
        _rig.Set(root + Name + ".part", _new);
        return _rig.Cut(FilesChange.Replace, root + Name, _old, _new, copy: copy);
    }

    // ---- Rows 1 to 4: the hard disk and the stick ----

    [Theory]
    [InlineData(Disk, false)]
    [InlineData(Disk, true)]
    [InlineData(Stick, false)]
    [InlineData(Stick, true)]
    public async Task ANewFileThatNeverCameClosesAndItsPartStays(string root, bool whole)
    {
        _rig.Set(root + Name + ".part", whole ? _new : _new[..100]);
        _rig.Cut(FilesChange.Write, root + Name, null, _new);

        await FindsNothingAsync();

        Assert.NotNull(_rig.Get(root + Name + ".part"));
        Assert.Empty(_rig.Reads());
    }

    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    public async Task AReplaceWithTheFileThereCloses(string root)
    {
        foreach (var there in new[] { _old, _new, Made(123, 9) })
        {
            _rig.Set(root + Name, there);
            _rig.Set(root + Name + ".part", _new[..100]);
            _rig.Cut(FilesChange.Replace, root + Name, _old, _new);

            await FindsNothingAsync();
            Assert.Equal(there, _rig.Get(root + Name));
        }
    }

    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    public async Task AReplaceCutBetweenItsTwoRenamesOffersTheBak(string root)
    {
        var record = Lost(root);

        var find = await OneAsync();

        Assert.Equal((CardNewsKind.Warn, "Copying BOOT.ELF to " + PlaceIn(root) + " didn't finish", Cause(root) + (root == Card ? " The earlier version is safe." : " The earlier version should still be on the PS2.")), Said(find.News));
        Assert.Equal((CardNewsLinkKind.RestoreFiles, "Put it back"), (find.News.Link!.Kind, find.News.Link.Label));
        Assert.True(find is { RestoresVersion: true, Restore: null, Question: null, Check: null });
        Assert.Equal(record.Id, find.Record.Id);
        Assert.True(Assert.Single(_rig.Open).Found);
        await RestoresAsync(find, root + Name, _old);
    }

    // The .bak is an older change's: of another size, or as long as the old file with other bytes.
    [Theory]
    [InlineData(Disk, 4000)]
    [InlineData(Disk, 5000)]
    [InlineData(Stick, 4000)]
    [InlineData(Stick, 5000)]
    [InlineData(Card, 4000)]
    [InlineData(Card, 5000)]
    public async Task ABakFromAnOlderChangeGivesWayToThisPcsCopy(string root, int size)
    {
        var older = Made(size, 77);
        Lost(root);
        _rig.Set(root + Name + ".bak", older);

        var find = await OneAsync();

        Assert.EndsWith(root == Card ? "The earlier version is safe." : size == 5000 ? "The earlier version should still be on the PS2." : "The earlier version is on this PC.", find.News.Detail, StringComparison.Ordinal);
        await RestoresAsync(find, root + Name, _old);
        Assert.Equal(older, _rig.Get(root + Name + ".bak"));
    }

    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    public async Task WithoutACopyOnThisPcTheBakGetsItsNameBackAndNothingIsRead(string root)
    {
        Lost(root, copy: false);
        var result = await _rig.RestoreAsync(await OneAsync());

        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        Assert.Empty(_rig.Reads());
        Assert.Equal(_old, _rig.Get(root + Name));
        Assert.Null(_rig.Get(root + Name + ".bak"));
        Assert.Equal(_new, _rig.Get(root + Name + ".part"));
        await FindsNothingAsync();
    }

    [Fact]
    public async Task WithNothingToRestoreItIsToldOnce()
    {
        _rig.Set(Disk + Name + ".part", _new);
        _rig.Cut(FilesChange.Replace, Disk + Name, _old, _new, copy: false);

        var find = await OneAsync();

        Assert.Equal((CardNewsKind.Warn, "Copying BOOT.ELF to +OPL didn't finish", Cause(Disk) + " Copy it again."), Said(find.News));
        Assert.True(find is { RestoresVersion: false, Restore: null, News.Link: null });
        await FindsNothingAsync();
    }

    // The answer never came, but the change was done, and the file was deleted since.
    [Theory]
    [InlineData(Disk, false)]
    [InlineData(Stick, false)]
    [InlineData(Disk, true)]
    [InlineData(Card, true)]
    public async Task AFileTakenAwaySinceIsNoCut(string root, bool bak)
    {
        if (bak)
        {
            _rig.Set(root + Name + ".bak", _old);
        }

        _rig.Cut(FilesChange.Replace, root + Name, _old, _new);
        await FindsNothingAsync();
    }

    // ---- Row 4a: two names on one chain ----

    [Theory]
    [InlineData(".bak")]
    [InlineData(".part")]
    public async Task AReplaceThatLeftTwoNamesOnTheStickNeedsACheck(string other)
    {
        // The .bak pair is of the old file, with the whole .part beside it; the .part pair of the new one.
        var twin = other == ".bak" ? _old : _new;
        Lost(Stick);
        _rig.Set(Stick + Name, twin);
        _rig.Set(Stick + Name + other, twin);

        for (var connect = 0; connect < 2; connect++)
        {
            var find = await OneAsync();
            Assert.Equal((CardNewsKind.Warn, "The USB stick in the PS2 may need a check", TwoNames(Name + other)), Said(find.News));
            Assert.True(find is { RestoresVersion: false, Restore: null, Question: null, News.Link.Label: "Leave it" });
            Assert.Single(_rig.Open);
        }

        // Once Windows checked it and one name is gone, nothing is told.
        _rig.Remove(Stick + Name + other);
        await FindsNothingAsync();
    }

    [Fact]
    public async Task ANewFileWithItsPartStillThereNeedsACheck()
    {
        _rig.Set(Stick + Name, _new);
        _rig.Set(Stick + Name + ".part", _new);
        _rig.Cut(FilesChange.Write, Stick + Name, null, _new);
        Assert.Equal(TwoNames("BOOT.ELF.part"), (await OneAsync()).News.Detail);
        Assert.Single(_rig.Open);
    }

    // As long, but another file: no pair.
    [Theory]
    [InlineData(".bak")]
    [InlineData(".part")]
    public async Task TwoFilesOfOneSizeAreNoPair(string other)
    {
        _rig.Set(Stick + Name, _old);
        _rig.Set(Stick + Name + ".part", Made(5000, 2));
        _rig.Set(Stick + Name + other, Made(5000, 3));
        _rig.Cut(FilesChange.Replace, Stick + Name, _old, Made(5000, 2));
        await FindsNothingAsync();
    }

    // The same file sent again, the change done and its answer lost: the .bak is a copy, not a second name.
    [Fact]
    public async Task ABakWithTheSameBytesIsNoPair()
    {
        _rig.Set(Stick + Name, _old);
        _rig.Set(Stick + Name + ".bak", _old);
        _rig.Cut(FilesChange.Replace, Stick + Name, _old, _old);
        await FindsNothingAsync();
    }

    [Fact]
    public async Task ADeleteThatKeepsTheFileMayLeaveAPairToo()
    {
        _rig.Set(Stick + Name, _old);
        _rig.Set(Stick + Name + ".bak", _old);
        _rig.Cut(FilesChange.Delete, Stick + Name, _old, null);
        Assert.Equal(TwoNames("BOOT.ELF.bak"), (await OneAsync()).News.Detail);

        _rig.Set(Stick + Name + ".bak", Made(5000, 8));
        await FindsNothingAsync();
    }

    [Fact]
    public async Task EmptyFilesShareNoClusters()
    {
        _rig.Set(Stick + Name, []);
        _rig.Set(Stick + "new.elf", []);
        _rig.Cut(FilesChange.Rename, Stick + Name, [], [], Stick + "new.elf");
        await FindsNothingAsync();
    }

    // Too long to compare unasked: the find says so, and Check it compares them.
    [Fact]
    public async Task ABigPairIsAskedAboutBeforeItIsRead()
    {
        _rig.Rig.PutSize(Stick + Name, 20_000_000);
        _rig.Rig.PutSize(Stick + Name + ".part", 20_000_000);
        _rig.Rig.PutSize(Stick + Name + ".bak", 20_000_000);
        _rig.Rig.Records.Open(
            new FilesRecord(0, _rig.Key, FilesChange.Replace, Stick + Name, null, 20_000_000, null, 20_000_000, null, null, null, _rig.Rig.Clock.GetUtcNow(), _rig.Mark(Stick)),
            withoutCopy: true);
        var find = await OneAsync();
        Assert.True(find is { Check: not null, News.Link.Label: "Check it" });
        Assert.Empty(_rig.Reads());
        Assert.Equal(TwoNames("BOOT.ELF.part"), (await _rig.CheckAsync(find)).News.Detail);
        Assert.Single(_rig.Open);
    }

    // ---- Rows 5 and 6: a memory card ----

    // Which one and where, as its older version may lie beside it: the file under its own name is the cut one, the .part is whole.
    [Fact]
    public async Task ACutCardFileIsNamedWithItsFolder()
    {
        _rig.Set(Card + "BOOT/" + Name, _new[..3000]);
        _rig.Set(Card + "BOOT/" + Name + ".part", _new);
        _rig.Set(Card + "BOOT/" + Name + ".bak", _old);
        _rig.Cut(FilesChange.Write, Card + "BOOT/" + Name, null, _new);

        Assert.Equal((CardNewsKind.Warn, "Copying BOOT.ELF to memory card 1 didn't finish", CardCut + " Delete only BOOT.ELF, in the folder BOOT, then copy it again."), Said((await OneAsync()).News));
    }

    [Fact]
    public async Task ANewCardFileCutShortIsToldOnceAndNeverOfferedAsAVersion()
    {
        _rig.Set(Card + Name, _new[..3000]);
        _rig.Set(Card + Name + ".part", _new);
        _rig.Cut(FilesChange.Write, Card + Name, null, _new);

        var find = await OneAsync();

        Assert.Equal((CardNewsKind.Warn, "Copying BOOT.ELF to memory card 1 didn't finish", CardCut + " Delete only BOOT.ELF, then copy it again."), Said(find.News));
        Assert.True(find is { RestoresVersion: false, Restore: null, Question: null, News.Link: null });
        Assert.Empty(_rig.Open);
        Assert.True(_rig.Rig.Copies.IsPart(Card + Name, _rig.Key, Hash(_new[..3000])));

        Assert.Equal(CardNewsKind.Ok, (await _rig.SendAsync(Card + Name, _new)).News.Kind);
        Assert.True(_rig.IsKeptHere(_new[..3000]));
        Assert.Empty(_rig.Rig.Copies.Versions(Card + Name, _rig.Key, PlaceMark.None));
        await FindsNothingAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACardFileThatIsTheNewOrTheOldOneByItsHashCloses(bool isNew)
    {
        _rig.Set(Card + Name, isNew ? _new : _old);
        _rig.Set(Card + Name + ".part", _new);
        _rig.Cut(FilesChange.Replace, Card + Name, _old, _new);
        await FindsNothingAsync();
    }

    // The old file is half copied to its .bak: whole itself, but that part is no version later.
    [Theory]
    [InlineData(FilesChange.Replace)]
    [InlineData(FilesChange.Delete)]
    public async Task AShortBakIsNotedAsTheRecordCloses(FilesChange change)
    {
        _rig.Set(Card + Name, _old);
        _rig.Set(Card + Name + ".bak", _old[..2000]);
        _rig.Cut(change, Card + Name, _old, change == FilesChange.Delete ? null : _new);
        await FindsNothingAsync();
        Assert.True(_rig.Rig.Copies.IsPart(Card + Name + ".bak", _rig.Key, Hash(_old[..2000])));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(3000)]
    public async Task ACardReplaceThatLostItsFileOffersTheBakAndAsksWhichCard(int there)
    {
        if (there >= 0)
        {
            _rig.Set(Card + Name, _new[..there]);
        }

        Lost(Card);

        var find = await OneAsync();

        Assert.Equal((CardNewsKind.Warn, "Copying BOOT.ELF to memory card 1 didn't finish", CardCut + " The earlier version is safe."), Said(find.News));
        var question = find.Question!;
        var at = _rig.Rig.Clock.GetUtcNow().ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);
        Assert.Equal(
            ("Put the earlier version of BOOT.ELF back?", CardQuestionKind.Warn, true, "_Put it back", "Cancel"),
            (question.Title, question.Kind, question.CancelIsDefault, question.Confirm, question.Cancel));
        Assert.StartsWith(
            "Is this the same memory card as on " + at + "? Loadout can't tell one card from another. Leave the card in the PS2", question.Body, StringComparison.Ordinal);
        await Assert.ThrowsAsync<ArgumentNullException>(() => _rig.Runner.RestoreFindAsync(find, null, new Progress<CardNews>(), CancellationToken.None));
        Assert.Single(_rig.Open);

        await RestoresAsync(find, Card + Name, _old);

        // The part-written file isn't kept here as an old version.
        Assert.False(there > 0 && _rig.IsKeptHere(_new[..there]));
        Assert.All(_rig.Rig.Copies.Versions(Card + Name, _rig.Key, PlaceMark.None), copy => Assert.Equal(Hash(_old), copy.Sha256));
        Assert.Equal(_old, _rig.Get(Card + Name + ".bak"));
    }

    // The driver put the size on the card before the bytes: listed whole, it reads short.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACardFileListedWholeButReadShortIsNotWhole(bool replaces)
    {
        _rig.TheCard.PutUnreadable(Name, _new.Length, _new[..3000], _rig.Bay.PathClock);
        _rig.Set(Card + Name + ".part", _new);
        if (replaces)
        {
            _rig.Set(Card + Name + ".bak", _old);
        }

        _rig.Cut(replaces ? FilesChange.Replace : FilesChange.Write, Card + Name, replaces ? _old : null, _new);

        var find = await OneAsync();

        Assert.Equal("Copying BOOT.ELF to memory card 1 didn't finish", find.News.Headline);
        Assert.Single(_rig.Open);
        if (replaces)
        {
            Assert.Equal(CardNewsKind.Ok, (await _rig.RestoreAsync(find)).News.Kind);
            Assert.Equal(_old, _rig.Get(Card + Name));
            Assert.Equal(_old, _rig.Get(Card + Name + ".bak"));
            await FindsNothingAsync();
        }
    }

    // A dirty contact: the old file stops short, and nothing says it is a part of the new one.
    [Fact]
    public async Task ACardFileThatCantBeReadNowLeavesTheRecord()
    {
        _rig.Set(Card + Name, _old);
        Lost(Card);
        _rig.Bay.FailReads(Card + Name, 1000);
        await FindsNothingAsync(closed: false);
        _rig.Bay.FailReads(Card + Name, _old.Length);
        await FindsNothingAsync();
    }

    // The new file begins as the old one does: a read that stops there tells neither.
    [Fact]
    public async Task AnOldFileThatBeginsAsTheNewOneIsNotCalledAPart()
    {
        byte[] sent = [.. _old[..2000], .. Made(4000, 60)];
        _rig.Set(Card + Name, _old);
        _rig.Set(Card + Name + ".part", sent);
        _rig.Cut(FilesChange.Replace, Card + Name, _old, sent);
        _rig.Bay.FailReads(Card + Name, 1000);
        await FindsNothingAsync(closed: false);
    }

    // Without the .part's bytes nothing tells whether the file is a part of it, or why it is gone.
    [Theory]
    [InlineData(-1)]
    [InlineData(3000)]
    public async Task APartThatCantBeReadLeavesTheRecord(int there)
    {
        if (there > 0)
        {
            _rig.Set(Card + Name, _new[..there]);
        }

        Lost(Card);
        _rig.Bay.FailReads(Card + Name + ".part", 100);
        await FindsNothingAsync(closed: false);
    }

    [Fact]
    public async Task ACardsBakThatCantBeReadGivesWayToThisPcsCopy()
    {
        Lost(Card);
        _rig.Bay.FailReads(Card + Name + ".bak", 100);
        var find = await OneAsync();
        Assert.EndsWith("The earlier version is safe.", find.News.Detail, StringComparison.Ordinal);
        await RestoresAsync(find, Card + Name, _old);
    }

    // The .part or .bak says it is the card, and the file is neither the old one, the new one nor a part of it.
    [Theory]
    [InlineData(".bak", 6000)]
    [InlineData(".part", 6000)]
    [InlineData(".bak", 7000)]
    [InlineData(".part", 5000)]
    public async Task ACardFileChangedSinceClosesAndNothingIsOffered(string left, int size)
    {
        var theirs = Made(size, 50);
        _rig.Set(Card + Name, theirs);
        _rig.Set(Card + Name + left, left == ".bak" ? _old : _new);
        _rig.Cut(FilesChange.Replace, Card + Name, _old, _new);
        await FindsNothingAsync();
        Assert.Equal(theirs, _rig.Get(Card + Name));
    }

    // A part that happens to be as long as the old file: only its bytes tell.
    [Fact]
    public async Task APartAsLongAsTheOldFileIsFoundByItsBytes()
    {
        _rig.Set(Card + Name, _new[..5000]);
        Lost(Card);
        await RestoresAsync(await OneAsync(), Card + Name, _old);
    }

    // ---- Another card ----

    [Fact]
    public async Task ACardThatDoesntTellIsAskedAboutAndItsYesOnlyCloses()
    {
        _rig.Cut(FilesChange.Replace, Card + Name, _old, _new);
        var theirs = Made(300, 60);
        _rig.Set(Card + Name, theirs);

        var find = await OneAsync();

        Assert.Equal((CardNewsKind.Info, "BOOT.ELF on memory card 1 may not be whole"), (find.News.Kind, find.News.Headline));
        Assert.Equal("Stop asking…", find.News.Link!.Label);
        var at = _rig.Rig.Clock.GetUtcNow().ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);
        Assert.StartsWith("A change didn't finish on " + at + ", on this card or another one.", find.News.Detail, StringComparison.Ordinal);
        Assert.True(find is { RestoresVersion: false, Restore: null, Question.Confirm: "_Stop asking", Question.Cancel: "Keep asking" });
        Assert.Equal(
            ("Stop asking about BOOT.ELF?",
                "A change to it didn't finish on " + at + ", and Loadout can't tell one memory card from another. If this is that card, try BOOT.ELF on the PS2 first. "
                    + "Loadout leaves it as it is."),
            (find.Question!.Title, find.Question.Body));
        Assert.Single(_rig.Open);

        await _rig.Runner.LeaveFindAsync(find);
        Assert.Empty(_rig.Open);
        Assert.Equal(theirs, _rig.Get(Card + Name));
        Assert.True(_rig.Rig.Copies.IsPart(Card + Name, _rig.Key, Hash(theirs)));
    }

    [Fact]
    public async Task ACardWithoutTheFileIsAskedAboutAndItsYesRestoresFromThisPc()
    {
        _rig.Set(Card + "other", _new);
        _rig.Cut(FilesChange.Replace, Card + Name, _old, _new);
        var find = await OneAsync();
        Assert.True(find is { RestoresVersion: true, News.Kind: CardNewsKind.Info, News.Link.Label: "Put it back", Question: not null });
        await RestoresAsync(find, Card + Name, _old);
        Assert.Equal(_new, _rig.Get(Card + "other"));
    }

    [Fact]
    public async Task ANewCardFileThatIsntThereIsAskedAboutUnlessItsPartIsThere()
    {
        _rig.Set(Card + "other", _new);
        _rig.Cut(FilesChange.Write, Card + Name, null, _new);
        Assert.True(await OneAsync() is { RestoresVersion: false, News.Kind: CardNewsKind.Info });

        _rig.Set(Card + Name + ".part", _new[..2000]);
        await FindsNothingAsync();
    }

    [Fact]
    public async Task ACardSwappedWhileItIsLookedAtLeavesTheRecord()
    {
        _rig.Set(Card + Name, _new);
        _rig.Cut(FilesChange.Write, Card + Name, null, _new);
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathRead)
            {
                _rig.Bay.SwapCard(0, new FakeCard().WithFile(Name, _new));
            }
        };
        await FindsNothingAsync(closed: false);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACardThatIsOutOrAnotherSinceTheFindGetsNothingWritten(bool another)
    {
        Lost(Card);
        var find = await OneAsync();
        if (another)
        {
            _rig.Bay.Cards[0] = new FakeCard().WithFile(Name, Made(800, 4));
        }
        else
        {
            _rig.TheCard.TakenOut = true;
        }

        var result = await _rig.RestoreAsync(find);

        Assert.NotEqual(CardNewsKind.Ok, result.News.Kind);
        Assert.Contains("othing was restored", result.News.Headline + result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(0, _rig.Changes());
        Assert.Single(_rig.Open);
    }

    // The find was sure of its card; another one, which tells nothing, gets nothing by that yes.
    [Fact]
    public async Task ACardWithoutTheFileGetsNothingByAnotherFindsYes()
    {
        Lost(Card);
        var find = await OneAsync();
        _rig.Bay.Cards[0] = new FakeCard().WithFile("other", _new);
        Assert.NotEqual(CardNewsKind.Ok, (await _rig.RestoreAsync(find)).News.Kind);
        Assert.Equal(0, _rig.Changes());
        Assert.Single(_rig.Open);
    }

    // ---- Rows 7 and 8: a file's delete ----

    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    [InlineData(Card)]
    public async Task AFilesDeleteClosesWhateverIsThere(string root)
    {
        _rig.Set(root + "other", _new);
        foreach (var (there, bak) in new[] { (true, false), (false, false), (false, true) })
        {
            _rig.Remove(root + Name);
            if (there)
            {
                _rig.Set(root + Name, _old);
            }

            if (bak)
            {
                _rig.Set(root + Name + ".bak", _old);
            }

            _rig.Cut(FilesChange.Delete, root + Name, _old, null);
            await FindsNothingAsync();
        }
    }

    // ---- Row 9: a folder's delete ----

    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    [InlineData(Card)]
    public async Task AFoldersDeleteCutShortIsToldAndPutBack(string root)
    {
        var files = Enumerable.Range(0, 5).ToDictionary(i => root + "CFG/f" + i, i => Made(40 + i, i));
        foreach (var (path, bytes) in files)
        {
            _rig.Set(path, bytes);
        }

        _rig.Bay.CutAfterSteps(3);
        await _rig.DeleteAsync(root + "CFG");
        _rig.NoCut();

        var find = await OneAsync();

        Assert.Equal(
            (CardNewsKind.Warn, "Deleting CFG didn't finish",
                "2 of its 5 files are still on the PS2. All 5 are on this PC. Put it back, or press Delete… for the rest."),
            Said(find.News));
        Assert.Equal("Put it back", find.News.Link!.Label);
        Assert.Equal([root + "CFG"], find.Restore!.Items);
        Assert.Equal(root == Card, find.Question is not null);
        Assert.False(find.RestoresVersion);
        Assert.Single(_rig.Open);

        Assert.Equal(CardNewsKind.Ok, (await _rig.PutBackAsync(find)).News.Kind);
        Assert.All(files, file => Assert.Equal(file.Value, _rig.Get(file.Key)));
        await FindsNothingAsync();
    }

    // What a cut delete left is as it was: Put it back stands on leaving it, and sends what is missing alone, with the time for that.
    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    [InlineData(Card)]
    public async Task PutItBackSendsWhatACutDeleteTookAndNoMore(string root)
    {
        var (files, left) = await CutFolderAsync(root, root == Card ? 900_000 : 5000);

        var find = await OneAsync();
        var plan = await _rig.PlanPutBackAsync(find);

        var question = plan.Question!;
        Assert.StartsWith("3 of its 5 files are missing and go back; the others are still there.", question.Body, StringComparison.Ordinal);
        Assert.Equal(["Skip them", "Replace them (the old ones are kept, on the PS2 and on this PC)"], question.Picker!.Options);
        Assert.Equal((0, OnPs2Already.Skip), (question.Picker.Selected, plan.Choice(FileAnswer.Yes)));
        Assert.Empty(question.Items);
        Assert.Equal((string.Empty, "_Put it back"), (question.Note, question.Confirm));
        var replaces = question.Show!(new FileAnswer(1, 0, string.Empty));
        Assert.Equal(["Replaces 2 files in CFG"], replaces.Items);
        Assert.StartsWith("3 of its 5 files are missing and go back; the others are still there.", replaces.Body, StringComparison.Ordinal);
        if (root == Card)
        {
            Assert.EndsWith(" This takes about 2 minutes.", question.Body, StringComparison.Ordinal);
            Assert.EndsWith(" This takes about 4 minutes.", replaces.Body, StringComparison.Ordinal);
        }

        _rig.Bay.PathRequests.Clear();
        var result = await _rig.PutBackAsync(plan);

        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        Assert.EndsWith("2 files that were there already were skipped.", result.News.Detail, StringComparison.Ordinal);
        Assert.All(files, file => Assert.Equal(file.Value, _rig.Get(file.Key)));
        Assert.Equal(files.Keys.Except(left).Order(StringComparer.Ordinal), Written().Order(StringComparer.Ordinal));
        Assert.All(files.Keys, path => Assert.Null(_rig.Get(path + ".bak")));
        await FindsNothingAsync();

        // A Restore of the same files that is no cut delete's asks as ever.
        foreach (var path in files.Keys.Except(left))
        {
            _rig.Remove(path);
        }

        var ever = (await _rig.PlanPutBackAsync(find with { Restore = find.Restore! with { AfterCut = false } })).Question!;
        Assert.StartsWith("2 of its files are on the PS2 already.", ever.Body, StringComparison.Ordinal);
        Assert.Equal((0, "Skip them"), (ever.Picker!.Selected, ever.Picker.Options[1]));
    }

    // One that is there in another size than its copy is not the file the delete left: it goes back too, and the one there is kept, as in any replace.
    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    public async Task AFileOfAnotherSizeThanItsCopyCountsAsMissing(string root)
    {
        var (files, left) = await CutFolderAsync(root);
        var changed = Made(700, 77);
        _rig.Set(left[0], changed);

        var plan = await _rig.PlanPutBackAsync(await OneAsync());

        var question = plan.Question!;
        Assert.StartsWith("4 of its 5 files are missing and go back; the other one is still there.", question.Body, StringComparison.Ordinal);
        Assert.Equal(["Skip it", "Replace it (the old one is kept, on the PS2 and on this PC)"], question.Picker!.Options);
        Assert.Equal(["Replaces 1 file in CFG", "Skips 1 file in CFG"], question.Items);
        Assert.StartsWith("This PC's copy goes to ", question.Note, StringComparison.Ordinal);

        // The picker says nothing of it, so also "Replace them" with no copy on this PC of what is there copies this one first.
        Assert.Equal(changed.Length, (long)Assert.Single(plan.OldFirst(OnPs2Already.ReplaceOnly)).Replaces!.Size);
        Assert.Empty((plan with { AfterCut = false }).OldFirst(OnPs2Already.ReplaceOnly));

        Assert.Equal(CardNewsKind.Ok, (await _rig.PutBackAsync(plan)).News.Kind);
        Assert.All(files, file => Assert.Equal(file.Value, _rig.Get(file.Key)));
        Assert.Equal(changed, _rig.Get(left[0] + ".bak"));
        Assert.True(_rig.IsKeptHere(changed));
        Assert.Null(_rig.Get(left[1] + ".bak"));
    }

    [Theory]
    [InlineData(2, 4, true, "2 files are missing and go back; 2 are still there.", true)]
    [InlineData(1, 2, true, "1 file is missing and goes back; 1 is still there.", true)]
    [InlineData(3, 3, true, "3 files are missing and go back.", true)]
    [InlineData(0, 1, true, "1 file is still there.", true)]
    [InlineData(44, 1510, true, "44 of its 1,510 files are missing and go back; the others are still there.")]
    [InlineData(1, 5, true, "1 of its 5 files is missing and goes back; the others are still there.")]
    [InlineData(1, 2, false, "1 of the 2 files is missing and goes back; the other one is still there.")]
    [InlineData(5, 5, true, "All of its 5 files are missing and go back.")]
    [InlineData(0, 5, false, "All of the 5 files are still there.")]
    public void WhatACutDeleteLeftIsSaidOfItsFiles(int missing, int files, bool its, string text, bool others = false) =>
        Assert.Equal(text, FilesTexts.CutLeft(missing, files, its, others));

    // CFG of five files, cut as three were deleted; those left.
    private async Task<(Dictionary<string, byte[]> Files, string[] Left)> CutFolderAsync(string root, int size = 5000)
    {
        var files = Enumerable.Range(0, 5).ToDictionary(i => root + "CFG/f" + i, i => Made(size + i, i));
        foreach (var (path, bytes) in files)
        {
            _rig.Set(path, bytes);
        }

        _rig.Bay.CutAfterSteps(3);
        await _rig.DeleteAsync(root + "CFG");
        _rig.NoCut();
        string[] left = [.. files.Keys.Where(path => _rig.Get(path) is not null)];
        Assert.Equal(2, left.Length);
        return (files, left);
    }

    private string[] Written() => [.. _rig.Bay.PathRequests.Where(request => request.Command == BayWire.CommandPathWrite).Select(request => request.Path).Distinct()];

    [Theory]
    [InlineData(3, "2 of its 5 files are still on the PS2. Delete it again to remove them.")]
    [InlineData(4, "1 of its 5 files is still on the PS2. Delete it again to remove it.")]
    [InlineData(5, "Only the folder is still on the PS2, with none of its 5 files. Delete it again to remove it.")]
    [InlineData(0, null)]
    public async Task WithoutACopyWhatIsLeftIsToldOnce(int gone, string? left)
    {
        _rig.Folder(Disk + "CFG");
        for (var i = gone; i < 5; i++)
        {
            _rig.Set(Disk + "CFG/sub/f" + i, _old);
        }

        _rig.Cut(FilesChange.Delete, Disk + "CFG", null, null, files: 5);
        if (left is null)
        {
            await FindsNothingAsync();
            return;
        }

        var find = await OneAsync();
        Assert.Equal(left, find.News.Detail);
        Assert.True(find is { Restore: null, RestoresVersion: false, News.Link: null });
        Assert.Empty(_rig.Open);
    }

    // A file kept as its .bak keeps the folder: that delete is done.
    [Fact]
    public async Task AFolderKeptForItsBakFilesIsNoCut()
    {
        _rig.Set(Disk + "CFG/a.elf", _old);
        _rig.Set(Disk + "CFG/b", _new);
        _rig.Bay.CutAfterSteps(1);
        await _rig.DeleteAsync(Disk + "CFG");
        _rig.NoCut();
        Assert.Single(_rig.Open);
        _rig.Remove(Disk + "CFG/a.elf");
        _rig.Remove(Disk + "CFG/b");
        _rig.Set(Disk + "CFG/a.elf.bak", _old);
        await FindsNothingAsync();
    }

    // Somebody made the folder again, with files of their own.
    [Fact]
    public async Task AFolderMadeAgainSinceIsNoCut()
    {
        _rig.Set(Disk + "CFG/a", _old);
        _rig.Set(Disk + "CFG/b", _new);
        _rig.Bay.CutAfterSteps(1);
        await _rig.DeleteAsync(Disk + "CFG");
        _rig.NoCut();
        _rig.Remove(Disk + "CFG/b");
        _rig.Set(Disk + "CFG/theirs", Made(77, 3));
        await FindsNothingAsync();
    }

    [Fact]
    public async Task ACopyThatIsGoneFromThisPcIsntPromised()
    {
        _rig.Set(Disk + "CFG/a", _old);
        _rig.Set(Disk + "CFG/b", _new);
        _rig.Bay.CutAfterSteps(1);
        await _rig.DeleteAsync(Disk + "CFG");
        _rig.NoCut();
        File.Delete(_rig.KeptHere()[0]);
        var find = await OneAsync();
        Assert.EndsWith("1 of its 2 files is still on the PS2. 1 of the 2 files is on this PC. Put it back, or press Delete… for the rest.", find.News.Detail, StringComparison.Ordinal);
        Assert.NotNull(find.Restore);

        File.Delete(_rig.KeptHere()[0]);
        find = await OneAsync();
        Assert.EndsWith("1 of its 2 files is still on the PS2. Delete it again to remove it.", find.News.Detail, StringComparison.Ordinal);
        Assert.Null(find.Restore);
    }

    [Fact]
    public async Task AFolderOnAnotherCardLeavesTheRecord()
    {
        _rig.Set(Card + "CFG/a", _old);
        _rig.Set(Card + "CFG/b", _new);
        _rig.Bay.CutAfterSteps(1);
        await _rig.DeleteAsync(Card + "CFG");
        _rig.NoCut();
        _rig.Bay.Cards[0] = new FakeCard().WithFolder("CFG").WithFile("CFG/theirs", _old);
        Assert.True(await OneAsync() is { News.Kind: CardNewsKind.Info, Restore: null });
        Assert.Single(_rig.Open);
    }

    [Fact]
    public async Task AFolderOfThousandsOnTheStickIsAskedAboutFirst()
    {
        _rig.Set(Stick + "CFG/a", _old);
        _rig.Cut(FilesChange.Delete, Stick + "CFG", null, null, files: 9000);
        var find = await OneAsync();
        Assert.Equal((CardNewsKind.Info, "Deleting CFG on the USB stick may not have finished"), (find.News.Kind, find.News.Headline));
        Assert.True(find.Check > FilesPutRight.Unasked);
        Assert.Contains("1 of its 9,000 files is still on the PS2.", (await _rig.CheckAsync(find)).News.Detail, StringComparison.Ordinal);
    }

    // ---- Rows 10 and 11: a rename ----

    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    public async Task ARenameThatIsDoneOrNotCloses(string root)
    {
        foreach (var there in new[] { Name, "new.elf", null })
        {
            _rig.Remove(root + Name);
            _rig.Remove(root + "new.elf");
            if (there is not null)
            {
                _rig.Set(root + there, _old);
            }

            _rig.Cut(FilesChange.Rename, root + Name, _old, _old, root + "new.elf");
            await FindsNothingAsync();
        }
    }

    [Fact]
    public async Task ARenameThatLeftBothNamesOnTheStickNeedsACheck()
    {
        _rig.Set(Stick + Name, _old);
        _rig.Bay.CutAfterSteps(1);
        await _rig.RenameAsync(Stick + Name, "new.elf");
        _rig.NoCut();

        var find = await OneAsync();

        Assert.Equal((CardNewsKind.Warn, "The USB stick in the PS2 may need a check", TwoNames("new.elf")), Said(find.News));
        Assert.Single(_rig.Open);
        Assert.Equal("It's checked…", find.News.Link!.Label);
        Assert.Equal(
            ("Has Windows checked the stick?", true, "_Yes, it's checked", "No"),
            (find.Question!.Title, find.Question.CancelIsDefault, find.Question.Confirm, find.Question.Cancel));
        _rig.Set(Stick + "new.elf", Made(400, 3));
        await OneAsync();
        _rig.Remove(Stick + "new.elf");
        await FindsNothingAsync();
    }

    // Loadout found nothing under the new name right before, so both of one size are the pair, without a long read.
    [Fact]
    public async Task ABigRenamedFileListedTwiceIsToldUnread()
    {
        const long Size = 1L << 30;
        _rig.Rig.PutSize(Stick + Name, Size);
        _rig.Rig.PutSize(Stick + "new.elf", Size);
        _rig.Rig.Records.Open(
            new FilesRecord(0, _rig.Key, FilesChange.Rename, Stick + Name, Stick + "new.elf", Size, null, Size, null, null, null, _rig.Rig.Clock.GetUtcNow(), _rig.Mark(Stick)));
        Assert.Equal(TwoNames("new.elf"), (await OneAsync()).News.Detail);
        Assert.Empty(_rig.Reads());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARenamedFolderMayBeListedTwiceToo(bool same)
    {
        _rig.Set(Stick + "A/f", _old);
        _rig.Set(Stick + "B/f", same ? _old : _new);
        _rig.Cut(FilesChange.Rename, Stick + "A", null, null, Stick + "B");
        if (!same)
        {
            await FindsNothingAsync();
            return;
        }

        Assert.Contains("It lists one file as A and as ", (await OneAsync()).News.Detail, StringComparison.Ordinal);
    }

    // The stick finds one file under both spellings.
    [Fact]
    public async Task ANameInAnotherCaseIsOneFile()
    {
        _rig.Set(Stick + "boot.elf", _old);
        _rig.Cut(FilesChange.Rename, Stick + Name, _old, _old, Stick + "boot.elf");
        await FindsNothingAsync();
    }

    [Theory]
    [InlineData(2000)]
    [InlineData(5000)]
    public async Task ACardsRenameWithBothNamesThereIsTold(int copied)
    {
        _rig.Set(Card + Name, _old);
        _rig.Set(Card + "wLE.ELF", _old[..copied]);
        _rig.Cut(FilesChange.Rename, Card + Name, _old, _old, Card + "wLE.ELF");

        var find = await OneAsync();

        Assert.Equal(
            (CardNewsKind.Warn, "Renaming BOOT.ELF on memory card 1 didn't finish",
                "BOOT.ELF is still there. Delete wLE.ELF beside it, which may be unfinished, then rename again."),
            Said(find.News));
        Assert.Empty(_rig.Open);
        Assert.Equal(copied == 2000, _rig.Rig.Copies.IsPart(Card + "wLE.ELF", _rig.Key, Hash(_old[..copied])));
    }

    [Theory]
    [InlineData(Name, true)]
    [InlineData("wLE.ELF", true)]
    [InlineData(null, false)]
    public async Task ACardsRenameWithOneNameThereCloses(string? there, bool closes)
    {
        _rig.Set(Card + "other", _new);
        if (there is not null)
        {
            _rig.Set(Card + there, _old);
        }

        _rig.Cut(FilesChange.Rename, Card + Name, _old, _old, Card + "wLE.ELF");
        if (closes)
        {
            await FindsNothingAsync();
        }
        else
        {
            Assert.Equal(CardNewsKind.Info, (await OneAsync()).News.Kind);
            Assert.Single(_rig.Open);
        }
    }

    // Somebody's own file has the new name: nothing says to delete it.
    [Fact]
    public async Task AnotherFileUnderTheNewNameOfACardIsntCalledUnfinished()
    {
        _rig.Set(Card + Name, _old);
        _rig.Set(Card + "wLE.ELF", Made(2000, 40));
        _rig.Cut(FilesChange.Rename, Card + Name, _old, _old, Card + "wLE.ELF");
        await FindsNothingAsync();
    }

    // ---- Which PS2, which stick, what is in ----

    [Fact]
    public async Task APs2WithoutAnIdHasNothingFound()
    {
        Lost(Disk);
        using var bay = await _rig.Rig.ConnectAsync();
        var info = await bay.GetConsoleInfoAsync();
        Assert.Empty(await FilesPutRight.FindAsync(bay, info with { ConsoleKey = null }, _rig.Rig.Records, _rig.Rig.Copies, CancellationToken.None));
        Assert.Empty(await FilesPutRight.FindAsync(bay, info with { ConsoleKey = "another" }, _rig.Rig.Records, _rig.Rig.Copies, CancellationToken.None));
        Assert.Single(_rig.Open);
        Assert.Single(await FilesPutRight.FindAsync(bay, info, _rig.Rig.Records, _rig.Rig.Copies, CancellationToken.None));
    }

    [Fact]
    public async Task AnotherStickLeavesTheRecord()
    {
        _rig.Set(Stick + Name, _new);
        _rig.Cut(FilesChange.Replace, Stick + Name, _old, _new);
        _rig.Rig.PutIn(CopyRig.AnotherStick);
        await FindsNothingAsync(closed: false);
        _rig.Rig.PutIn(CopyRig.Stick);
        await FindsNothingAsync();
    }

    [Fact]
    public async Task AStickSwappedWhileItIsLookedAtLeavesTheRecord()
    {
        _rig.Set(Stick + Name, _new);
        _rig.Cut(FilesChange.Replace, Stick + Name, _old, _new);
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathTree)
            {
                _rig.Rig.PutIn(CopyRig.AnotherStick);
            }
        };
        await FindsNothingAsync(closed: false);
    }

    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    [InlineData(Card)]
    public async Task ALookThatFailsLeavesTheRecordAndTheOthersGoOn(string root)
    {
        _rig.Set(root + Name, _new);
        _rig.Set(Disk + "x.bak", _old);
        _rig.Set(Disk + "x.part", _new);
        _rig.Cut(FilesChange.Replace, root + Name, _old, _new);
        _rig.Cut(FilesChange.Replace, Disk + "x", _old, _new);
        _rig.Bay.PathTreeStatus = path => path == root + Name ? BayWire.StatusIo : 0;
        Assert.Equal(Disk + "x", (await OneAsync()).Record.Ps2Path);
        Assert.Equal(2, _rig.Open.Count);
    }

    [Fact]
    public async Task ALostConnectionClosesNothingItDidntTell()
    {
        _rig.Set(Card + Name, _new[..3000]);
        _rig.Set(Card + Name + ".part", _new);
        _rig.Cut(FilesChange.Write, Card + Name, null, _new);
        _rig.Set(Disk + "x", _new);
        _rig.Cut(FilesChange.Replace, Disk + "x", _old, _new);
        _rig.Bay.BeforePathRequest = (command, path) =>
        {
            if (path.StartsWith(Disk, StringComparison.Ordinal))
            {
                _rig.Bay.HangUpOn = (command, _rig.Bay.Commands.Count(each => each == command) + 1);
            }
        };
        await Assert.ThrowsAnyAsync<LoadoutBayException>(() => _rig.FindAsync());
        Assert.Equal(2, _rig.Open.Count);
        _rig.Bay.BeforePathRequest = null;
        _rig.Bay.HangUpOn = null;
        Assert.Single(await _rig.FindAsync());
        Assert.Empty(_rig.Open);
    }

    // ---- Several, and again ----

    [Fact]
    public async Task TwoFindsAreGivenOneAfterTheOtherOldestFirst()
    {
        foreach (var name in new[] { "b", "a" })
        {
            _rig.Set(Disk + name + ".bak", _old);
            _rig.Set(Disk + name + ".part", _new);
            _rig.Cut(FilesChange.Replace, Disk + name, _old, _new);
        }

        var finds = await _rig.FindAsync();
        Assert.Equal([Disk + "b", Disk + "a"], finds.Select(find => find.Record.Ps2Path));
        Assert.Equal(CardNewsKind.Ok, (await _rig.RestoreAsync(finds[0])).News.Kind);
        Assert.Equal(CardNewsKind.Ok, (await _rig.RestoreAsync(finds[1])).News.Kind);
        Assert.Equal((_old, _old), (_rig.Get(Disk + "a"), _rig.Get(Disk + "b")));
        Assert.Empty(_rig.Open);
    }

    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    [InlineData(Card)]
    public async Task AFindWhoseFileTheUserSentAgainIsOver(string root)
    {
        Lost(root);
        var find = await OneAsync();
        var again = Made(6500, 12);
        Assert.Equal(CardNewsKind.Ok, (await _rig.SendAsync(root + Name, again)).News.Kind);

        // The one still shown writes nothing over it.
        var result = await _rig.RestoreAsync(find);
        Assert.Equal((CardNewsKind.Info, "There is nothing to restore"), (result.News.Kind, result.News.Headline));
        Assert.Equal(0, _rig.Changes());
        Assert.Equal(again, _rig.Get(root + Name));
        Assert.Empty(await _rig.FindAsync());
        Assert.Empty(_rig.Open);
    }

    // The same with a part under the name, which goes to the .bak then.
    [Fact]
    public async Task ACardFindWhosePartTheUserReplacedIsOver()
    {
        _rig.Set(Card + Name, _new[..3000]);
        Lost(Card);
        await OneAsync();
        Assert.Equal(CardNewsKind.Ok, (await _rig.SendAsync(Card + Name, Made(6500, 12))).News.Kind);
        await FindsNothingAsync();
    }

    // Two changes of one file with no Connect between: the last one tells what its previous version is.
    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    [InlineData(Card)]
    public async Task TheLastOfTwoChangesOfAFileTellsItsPreviousVersion(string root)
    {
        var last = Made(5000, 30);
        var second = Made(5000, 31);
        _rig.Set(root + Name + ".bak", second);
        _rig.Set(root + Name + ".part", last);
        _rig.Cut(FilesChange.Replace, root + Name, _old, second);
        _rig.Cut(FilesChange.Replace, root + Name, second, last);
        var find = await OneAsync();

        // Off a card the second change shows that the first one's file was whole.
        Assert.Equal(root == Card ? 2 : 1, _rig.Open.Count);
        await RestoresAsync(find, root + Name, second);
    }

    // Both were done and only their answers lost: the .bak with the first one's file says that it is the card.
    [Fact]
    public async Task TwoDoneChangesOfACardFileClose()
    {
        var last = Made(6000, 30);
        _rig.Set(Card + Name, last);
        _rig.Set(Card + Name + ".bak", _new);
        _rig.Cut(FilesChange.Replace, Card + Name, _old, _new);
        _rig.Cut(FilesChange.Replace, Card + Name, _new, last);
        await FindsNothingAsync();
    }

    // The last change was on another card: this one tells of the first, and that is the find.
    [Fact]
    public async Task ACardThatTellsOfAnOlderChangeIsFoundByThat()
    {
        var first = Lost(Card);
        _rig.Cut(FilesChange.Replace, Card + Name, Made(800, 41), Made(900, 42));
        var find = await OneAsync();
        Assert.Equal((CardNewsKind.Warn, first.Id), (find.News.Kind, find.Record.Id));
        Assert.Equal(2, _rig.Open.Count);
    }

    // The Restore was cut in its bytes, and only the start of the old file in the .part says that it is the card.
    [Fact]
    public async Task ARestoreCutInItsBytesIsFoundByThem()
    {
        var old = Made(100_000, 1);
        _rig.Set(Card + Name + ".bak", Made(300, 77));
        _rig.Set(Card + Name + ".part", _new);
        _rig.Cut(FilesChange.Replace, Card + Name, old, _new);
        await OneAsync();
        _rig.Set(Card + Name + ".part", old[..65_536]);
        var find = await OneAsync();
        Assert.Equal(CardNewsKind.Warn, find.News.Kind);
        await RestoresAsync(find, Card + Name, old);
    }

    // A card's part is replaced, and that is cut too: the part is never the previous version.
    [Fact]
    public async Task APartThatWasReplacedIsNeverThePreviousVersion()
    {
        var (part, last) = (_new[..3000], Made(6000, 30));
        _rig.Set(Card + Name, part);
        Lost(Card);
        await OneAsync();
        _rig.Cut(FilesChange.Replace, Card + Name, part, last);
        _rig.Remove(Card + Name);
        _rig.Set(Card + Name + ".bak", part);
        _rig.Set(Card + Name + ".part", last);
        await RestoresAsync(await OneAsync(), Card + Name, _old);
    }

    // The same, cut as the last file gets its name: a part again, and the version from before both is still the find.
    [Fact]
    public async Task APartInPlaceOfAPartIsStillTheFirstFind()
    {
        var (part, last) = (_new[..3000], Made(6000, 30));
        _rig.Set(Card + Name, part);
        var first = Lost(Card);
        await OneAsync();
        _rig.Cut(FilesChange.Replace, Card + Name, part, last);
        _rig.Set(Card + Name, last[..2000]);
        _rig.Set(Card + Name + ".bak", part);
        _rig.Set(Card + Name + ".part", last);
        var find = await OneAsync();
        Assert.Equal(first.Id, find.Record.Id);
        await RestoresAsync(find, Card + Name, _old);
    }

    // Another card's change of the same file was cut too, while the first waits: its loss is told, though its old file can't be
    // told from a part then.
    [Fact]
    public async Task ASecondCardsLostFileIsToldToo()
    {
        Lost(Card);
        _rig.Bay.Cards[0] = new FakeCard();
        var (theirs, last) = (Made(800, 41), Made(900, 42));
        _rig.Set(Card + Name + ".bak", theirs);
        _rig.Set(Card + Name + ".part", last);
        var second = _rig.Cut(FilesChange.Replace, Card + Name, theirs, last);
        var find = await OneAsync();
        Assert.Equal((second.Id, false), (find.Record.Id, find.RestoresVersion));
        var here = _rig.KeptHere().Single(file => File.ReadAllBytes(file).AsSpan().SequenceEqual(theirs));
        Assert.EndsWith(" Copy it again. The file it replaced is on this PC, in " + Path.GetDirectoryName(here) + ".", find.News.Detail, StringComparison.Ordinal);
        Assert.Single(_rig.Open);

        // And their file, sent again, isn't the first card's part.
        _rig.Set(Card + Name, theirs);
        _rig.Remove(Card + Name + ".bak");
        _rig.Remove(Card + Name + ".part");
        Assert.True(await OneAsync() is { RestoresVersion: false, News.Kind: CardNewsKind.Info });
    }

    // Row 6's Restore, cut at each of its own steps: the next find is the same one, and gives back the version from before the first cut.
    [Theory]
    [InlineData(Disk, -1)]
    [InlineData(Stick, -1)]
    [InlineData(Card, -1)]
    [InlineData(Card, 3000)]
    public async Task ARestoreCutAtEachStepIsTheSameFindAgain(string root, int there)
    {
        for (var step = 1; ; step++)
        {
            using var rig = new PutRightRig();
            if (there >= 0)
            {
                rig.Set(root + Name, _new[..there]);
            }

            rig.Set(root + Name + ".bak", _old);
            rig.Set(root + Name + ".part", _new);
            rig.Cut(FilesChange.Replace, root + Name, _old, _new);
            var id = rig.Open[0].Id;
            var find = Assert.Single(await rig.FindAsync());
            rig.Bay.CutAfterSteps(step);
            var result = await rig.RestoreAsync(find);
            var cut = rig.Bay.WasCut;
            rig.NoCut();
            Assert.True(cut || result.News.Kind == CardNewsKind.Ok, result.News.Detail);
            Assert.True(!cut || (Assert.Single(rig.Open) is { Found: true } open && open.Id == id && open.OldSha256 == Hash(_old)));

            var finds = await rig.FindAsync();
            if (rig.Get(root + Name) is { } now && now.AsSpan().SequenceEqual(_old))
            {
                var pair = rig.IsTwin(root + Name, root + Name + ".bak") || rig.IsTwin(root + Name, root + Name + ".part");
                Assert.Equal(pair ? 1 : 0, finds.Count);
                Assert.All(finds, each => Assert.Contains("It lists one file as ", each.News.Detail, StringComparison.Ordinal));
            }
            else
            {
                Assert.True(finds is [{ RestoresVersion: true }], "step " + step + ": " + string.Join(", ", finds.Select(each => each.News)));
                Assert.Equal(CardNewsKind.Ok, (await rig.RestoreAsync(finds[0])).News.Kind);
                Assert.Empty(rig.Open);
            }

            Assert.Equal(_old, rig.Get(root + Name));
            if (!cut)
            {
                Assert.True(step > 1);
                return;
            }
        }
    }

    // The copies on this PC are gone, and the .bak is the only old file there is: it is on this PC before the card loses it.
    [Fact]
    public async Task ACardsOnlyOldFileComesToThisPcBeforeTheCardLosesIt()
    {
        _rig.Set(Card + Name, _new[..3000]);
        Lost(Card);
        Array.ForEach(_rig.KeptHere(), File.Delete);
        var find = await OneAsync();
        var kept = false;
        _rig.Bay.BeforePathRequest = (command, _) => kept |= command == BayWire.CommandPathCommit && _rig.IsKeptHere(_old);
        await RestoresAsync(find, Card + Name, _old);
        Assert.True(kept);
    }

    [Theory]
    [InlineData(Disk)]
    [InlineData(Card)]
    public async Task ACopyOnThisPcThatChangedIsNotRestored(string root)
    {
        _rig.Set(root + Name + ".part", _new);
        _rig.Cut(FilesChange.Replace, root + Name, _old, _new);
        var find = await OneAsync();
        File.WriteAllBytes(_rig.KeptHere().Single(), Made(5000, 99));
        var result = await _rig.RestoreAsync(find);
        Assert.Contains("othing was restored", result.News.Headline + result.News.Detail, StringComparison.Ordinal);
        Assert.Null(_rig.Get(root + Name));
        Assert.Equal(0, _rig.Changes());
        Assert.Single(_rig.Open);
    }

    [Fact]
    public async Task ACancelledRestoreLeavesTheFindAsItWas()
    {
        Lost(Card);
        var find = await OneAsync();
        using var cancel = new CancellationTokenSource();
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathWrite)
            {
                cancel.Cancel();
            }
        };
        Assert.Equal("Restore stopped", (await _rig.RestoreAsync(find, cancel.Token)).News.Headline);
        _rig.Bay.BeforePathRequest = null;
        Assert.Single(_rig.Open);
        await RestoresAsync(await OneAsync(), Card + Name, _old);
    }

    [Fact]
    public async Task AFileLoadoutBayAsksAboutHasItsReasonInTheQuestion()
    {
        const string Reason = "The PS2's start-up menu starts this file.";
        Lost(Disk);
        _rig.Bay.Verdicts = path => path == Disk + Name ? new(BayPathClass.Confirm, Reason) : new(BayPathClass.Free, string.Empty);
        var find = await OneAsync();
        Assert.StartsWith(Reason, find.Question!.Body, StringComparison.Ordinal);
        Assert.Equal(CardNewsKind.Ok, (await _rig.RestoreAsync(find)).News.Kind);
        Assert.Equal(BayWire.PathFlagConfirmed, Assert.Single(_rig.Bay.PathRequests, request => request.Command == BayWire.CommandPathRename).Flags);
        Assert.Equal(_old, _rig.Get(Disk + Name));
    }

    [Fact]
    public async Task AFileLoadoutBayAsksAboutSinceIsNotRestoredUnasked()
    {
        const string Reason = "The PS2's start-up menu starts this file.";
        Lost(Disk);
        var find = await OneAsync();
        _rig.Bay.Verdicts = path => path == Disk + Name ? new(BayPathClass.Confirm, Reason) : new(BayPathClass.Free, string.Empty);
        var result = await _rig.RestoreAsync(find);
        Assert.Equal(("Nothing was restored", Reason), (result.News.Headline, result.News.Detail));
        Assert.Equal(0, _rig.Changes());
        Assert.Single(_rig.Open);
    }

    [Fact]
    public async Task AnotherPs2GetsNothingRestored()
    {
        Lost(Disk);
        var find = await OneAsync();
        var result = await _rig.RestoreAsync(find with { Record = find.Record with { ConsoleKey = "another" } });
        Assert.Contains("othing was restored", result.News.Headline + result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(0, _rig.Changes());
        Assert.Single(_rig.Open);
    }

    // ---- How long it reads ----

    [Fact]
    public async Task ABigCardFileIsAskedAboutBeforeItIsRead()
    {
        var (old, sent) = (Made(3_000_000, 5), Made(3_100_000, 6));
        _rig.Set(Card + Name, sent[..70_000]);
        _rig.Set(Card + Name + ".bak", old);
        _rig.Set(Card + Name + ".part", sent);
        _rig.Cut(FilesChange.Replace, Card + Name, old, sent);

        var find = await OneAsync();

        Assert.Empty(_rig.Reads());
        Assert.Equal((CardNewsKind.Info, "BOOT.ELF on memory card 1 may not be whole"), (find.News.Kind, find.News.Headline));
        Assert.Equal("A change to it didn't finish. Checking it takes about 2 minutes.", find.News.Detail);
        Assert.Equal("Check it", find.News.Link!.Label);
        Assert.True(find.Check > FilesPutRight.Unasked && find is { RestoresVersion: false, Question: null });
        Assert.Single(_rig.Open);

        using var cancelled = new CancellationTokenSource();
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathRead)
            {
                cancelled.Cancel();
            }
        };
        Assert.Equal(find.News, (await _rig.CheckAsync(find, cancelled.Token)).News);
        _rig.Bay.BeforePathRequest = null;
        Assert.Single(_rig.Open);

        var known = await _rig.CheckAsync(find);
        Assert.True(known is { RestoresVersion: true, Check: null });
        Assert.Contains(_rig.Told, news => news.Kind == CardNewsKind.Busy && news.Detail.Contains(" of ", StringComparison.Ordinal));
        await RestoresAsync(known, Card + Name, old);
    }

    [Fact]
    public async Task ACheckThatFindsTheFileWholeSaysSo()
    {
        var sent = Made(3_100_000, 6);
        _rig.Set(Card + Name, sent);
        _rig.Cut(FilesChange.Write, Card + Name, null, sent);
        var find = await OneAsync();
        Assert.NotNull(find.Check);
        var known = await _rig.CheckAsync(find);
        Assert.Equal((CardNewsKind.Ok, "BOOT.ELF on memory card 1 is whole", string.Empty), Said(known.News));
        Assert.Empty(_rig.Open);
    }

    // On the hard disk and the stick a size settles it, however big.
    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    public async Task ABigFileOffACardIsJudgedByItsSizeUnread(string root)
    {
        const long Old = 3L << 30;
        _rig.Rig.PutSize(root + Name + ".bak", Old);
        _rig.Rig.PutSize(root + Name + ".part", 1L << 30);
        _rig.Rig.Records.Open(
            new FilesRecord(0, _rig.Key, FilesChange.Replace, root + Name, null, Old, null, 1L << 30, null, null, null, _rig.Rig.Clock.GetUtcNow(), _rig.Mark(root)), withoutCopy: true);
        var find = await OneAsync();
        Assert.True(find is { RestoresVersion: true, Check: null });
        var result = await _rig.RestoreAsync(find);
        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        Assert.Empty(_rig.Reads());
        Assert.Equal(Old, _rig.Bay.PathSizes[root + Name]);
    }

    [Fact]
    public async Task ACancelledFindLeavesEveryRecord()
    {
        _rig.Set(Card + Name, _new[..3000]);
        _rig.Set(Card + Name + ".part", _new);
        _rig.Cut(FilesChange.Write, Card + Name, null, _new);
        using var cancel = new CancellationTokenSource();
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathRead)
            {
                cancel.Cancel();
            }
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _rig.FindAsync(cancel.Token));
        Assert.Single(_rig.Open);
    }
}
