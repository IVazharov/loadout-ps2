using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using static Loadout.Files.PutRightRig;

namespace Loadout.Files;

/// <summary>A copy to a memory card cut in its last step: what stays of it, and of the whole file from before.</summary>
public sealed partial class FilesPutRightTests
{
    private bool SaidCut(string root) => _rig.Bay.PathRequests.Any(request =>
        request.Path == root + Name && request.Command == BayWire.CommandPathCommit && (request.Flags & BayWire.PathFlagCutCopy) != 0);

    // F2 of the big test: the .bak is the last whole version on the card, and the 0 bytes or the part under the name never take its place. A launcher's
    // file too, which any delete keeps as its .bak.
    [Theory]
    [InlineData(0, false)]
    [InlineData(3000, false)]
    [InlineData(0, true)]
    [InlineData(3000, true)]
    public async Task ACutCardFilePutBackLeavesTheWholeBakAlone(int there, bool launchers)
    {
        if (launchers)
        {
            _rig.TheCard.Places = path => path == Name ? (BayPathClass.Confirm, "A launcher starts it.") : (BayPathClass.Free, string.Empty);
        }

        _rig.Set(Card + Name, _new[..there]);
        Lost(Card);
        var find = await OneAsync();

        var result = await _rig.RestoreAsync(find);

        Assert.True(SaidCut(Card));
        Assert.Equal((CardNewsKind.Ok, "BOOT.ELF is restored"), (result.News.Kind, result.News.Headline));
        Assert.Equal([_old, _old, null], new[] { _rig.Get(Card + Name), _rig.Get(Card + Name + ".bak"), _rig.Get(Card + Name + ".part") });
        Assert.False(_rig.Rig.Copies.IsPart(Card + Name + ".bak", _rig.Key, Hash(_old)));
        await FindsNothingAsync();
    }

    // The PS2 goes off again at each step of it.
    [Theory]
    [InlineData(0)]
    [InlineData(3000)]
    public async Task TheWholeBakStaysWhereverThatIsCut(int there)
    {
        for (var step = 1; ; step++)
        {
            using var rig = new PutRightRig();
            rig.Set(Card + Name, _new[..there]);
            rig.Set(Card + Name + ".bak", _old);
            rig.Set(Card + Name + ".part", _new);
            rig.Cut(FilesChange.Replace, Card + Name, _old, _new);
            var find = Assert.Single(await rig.FindAsync());
            rig.Bay.CutAfterSteps(step);
            var result = await rig.RestoreAsync(find);
            Assert.Equal(_old, rig.Get(Card + Name + ".bak"));
            if (!rig.Bay.WasCut)
            {
                Assert.Equal((CardNewsKind.Ok, true), (result.News.Kind, step > 3));
                return;
            }
        }
    }

    // One that doesn't know of a cut copy: that is deleted first, so the .bak stays there too.
    [Fact]
    public async Task AnOlderLoadoutBayLeavesTheWholeBakAloneToo()
    {
        _rig.Bay.Version = LoadoutBayClient.DeleteStepsBayVersion;
        _rig.Set(Card + Name, _new[..3000]);
        Lost(Card);
        await RestoresAsync(await OneAsync(), Card + Name, _old);
        Assert.False(SaidCut(Card));
        Assert.Equal(_old, _rig.Get(Card + Name + ".bak"));
    }

    // A card with just so much room left.
    private void Leave(int freeKb) => Leave(_rig, freeKb);

    private static void Leave(PutRightRig rig, int freeKb)
    {
        rig.Set(Card + "filler", []);
        rig.Set(Card + "filler", Made((rig.TheCard.FreeKb - freeKb) * 1024, 5));
        Assert.Equal(freeKb, rig.TheCard.FreeKb);
    }

    // The old file is the bigger one, and the card has room to replace it but not to hold it three times, as its .bak, its .part and under its name.
    // The part that has the name then becomes the .bak as in any replace, and the old file is on this PC first. From the first KB that is enough on, the .bak stays.
    [Theory]
    [InlineData(4, 0, false, false)]
    [InlineData(9, 0, false, false)]
    [InlineData(10, 0, false, true)]
    [InlineData(8, 1024, false, false)]
    [InlineData(9, 1024, false, true)]
    [InlineData(4, 0, true, false)]
    [InlineData(9, 0, true, false)]
    [InlineData(10, 0, true, true)]
    public async Task ABiggerOldFileGoesBackAlsoWhereTheCardHasNoRoomForItThreeTimes(int freeKb, int there, bool olderBay, bool bakStays)
    {
        if (olderBay)
        {
            _rig.Bay.Version = LoadoutBayClient.DeleteStepsBayVersion;
        }

        var small = Made(1500, 3);
        _rig.Set(Card + Name, small[..there]);
        _rig.Set(Card + Name + ".bak", _old);
        _rig.Set(Card + Name + ".part", small);
        _rig.Cut(FilesChange.Replace, Card + Name, _old, small);
        Array.ForEach(_rig.KeptHere(), File.Delete);
        Leave(freeKb);
        var find = await OneAsync();

        var result = await _rig.RestoreAsync(find);

        Assert.Equal((CardNewsKind.Ok, "BOOT.ELF is restored"), (result.News.Kind, result.News.Headline));
        Assert.Equal([_old, bakStays ? _old : small[..there], null], new[] { _rig.Get(Card + Name), _rig.Get(Card + Name + ".bak"), _rig.Get(Card + Name + ".part") });
        Assert.Equal(bakStays && !olderBay, SaidCut(Card));
        Assert.Equal(bakStays && olderBay, _rig.Bay.PathRequests.Any(request => request.Command == BayWire.CommandPathDelete && request.Path == Card + Name));
        Assert.True(_rig.IsKeptHere(_old));
        Assert.Equal(!bakStays, _rig.Rig.Copies.IsPart(Card + Name + ".bak", _rig.Key, Hash(_rig.Get(Card + Name + ".bak")!)));
        await FindsNothingAsync();
    }

    // What the cut left where the old file was: nothing, or its size on the card with only a part of its bytes; the card has just so much room left.
    private static void CutWithRoom(PutRightRig rig, bool readsShort, int freeKb, byte[] old, byte[] sent)
    {
        if (readsShort)
        {
            rig.TheCard.PutUnreadable(Name, sent.Length, sent[..700], rig.Bay.PathClock);
        }

        rig.Set(Card + Name + ".bak", old);
        rig.Set(Card + Name + ".part", sent);
        rig.Cut(FilesChange.Replace, Card + Name, old, sent);
        Array.ForEach(rig.KeptHere(), File.Delete);
        Leave(rig, freeKb);
    }

    // The commit can't copy to the .bak what reads short, and has no use for the .bak's room where nothing has the name.
    [Theory]
    [InlineData(true, 4, false, false)]
    [InlineData(true, 9, false, false)]
    [InlineData(true, 10, false, true)]
    [InlineData(true, 4, true, false)]
    [InlineData(true, 10, true, true)]
    [InlineData(false, 4, false, false)]
    [InlineData(false, 9, false, false)]
    [InlineData(false, 10, false, true)]
    [InlineData(false, 4, true, false)]
    [InlineData(false, 10, true, true)]
    public async Task ACardFileThatReadsShortOrIsMissingGoesBackWithLittleRoom(bool readsShort, int freeKb, bool olderBay, bool bakStays)
    {
        if (olderBay)
        {
            _rig.Bay.Version = LoadoutBayClient.DeleteStepsBayVersion;
        }

        CutWithRoom(_rig, readsShort, freeKb, _old, Made(1500, 3));

        var result = await _rig.RestoreAsync(await OneAsync());

        Assert.Equal((CardNewsKind.Ok, "BOOT.ELF is restored"), (result.News.Kind, result.News.Headline));
        Assert.Equal([_old, bakStays ? _old : [], null], new[] { _rig.Get(Card + Name), _rig.Get(Card + Name + ".bak"), _rig.Get(Card + Name + ".part") });
        Assert.Equal(!bakStays || readsShort, _rig.IsKeptHere(_old));
        Assert.Equal(!bakStays, _rig.Rig.Copies.IsPart(Card + Name + ".bak", _rig.Key, Hash(_rig.Get(Card + Name + ".bak")!)));
        await FindsNothingAsync();
    }

    // The PS2 goes off again at each step of that: the old file is whole on the card all the time, on this PC too before its .bak goes, and the next Connect
    // offers it, which then goes back. No cut leaves less room than 6 KB after a replace by this file, or 5 where the name has some of it.
    [Theory]
    [InlineData(true, 5, false)]
    [InlineData(true, 10, false)]
    [InlineData(true, 5, true)]
    [InlineData(true, 10, true)]
    [InlineData(false, 6, false)]
    [InlineData(false, 6, true)]
    public async Task ThatIsOfferedAgainWhereverItIsCut(bool readsShort, int freeKb, bool olderBay)
    {
        for (var step = 1; ; step++)
        {
            using var rig = new PutRightRig();
            if (olderBay)
            {
                rig.Bay.Version = LoadoutBayClient.DeleteStepsBayVersion;
            }

            CutWithRoom(rig, readsShort, freeKb, _old, Made(1500, 3));
            var find = Assert.Single(await rig.FindAsync());
            rig.Bay.CutAfterSteps(step);
            var result = await rig.RestoreAsync(find);
            var was = rig.Bay.WasCut;
            rig.NoCut();
            var whole = new[] { string.Empty, ".bak", ".part" }.Where(ending => rig.Get(Card + Name + ending) is { } bytes && bytes.AsSpan().SequenceEqual(_old)).ToList();
            Assert.True(whole.Count > 0, "step " + step);
            Assert.True(whole.Contains(".bak") || rig.IsKeptHere(_old), "step " + step);
            if (!was)
            {
                Assert.Equal((CardNewsKind.Ok, true), (result.News.Kind, step > 4));
                return;
            }

            // The last step may have been the last of all.
            var finds = await rig.FindAsync();
            if (!whole.Contains(string.Empty))
            {
                var again = await rig.RestoreAsync(Assert.Single(finds));
                Assert.True(again.News.Kind == CardNewsKind.Ok, "step " + step + ": " + again.News.Headline + " / " + again.News.Detail);
                Assert.Equal(_old, rig.Get(Card + Name));
                finds = await rig.FindAsync();
            }

            Assert.Empty(finds);
            Assert.Empty(rig.Open);
        }
    }

    // A put back that lost its connection takes its .part along: what read short is known by then. Read shorter, it may be another file at a bad contact.
    [Fact]
    public async Task AFileThatReadsShortIsKnownOnceItsPartIsGone()
    {
        CutWithRoom(_rig, readsShort: true, 10, _old, Made(1500, 3));
        await OneAsync();
        _rig.Remove(Card + Name + ".part");
        _rig.Bay.FailReads(Card + Name, 300);
        await FindsNothingAsync(closed: false);
        _rig.Bay.FailReads(Card + Name, 700);
        await RestoresAsync(await OneAsync(), Card + Name, _old);
    }

    // The put back itself was cut with the old file's size on the card before its bytes: what is beside it, the old file whole, says so.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APutBackCutWithItsSizeOnTheCardIsOfferedAgain(bool bak)
    {
        _rig.TheCard.PutUnreadable(Name, _old.Length, _old[..2000], _rig.Bay.PathClock);
        _rig.Set(Card + Name + ".part", _old);
        if (bak)
        {
            _rig.Set(Card + Name + ".bak", _old);
        }

        _rig.Cut(FilesChange.Replace, Card + Name, _old, _new);
        await RestoresAsync(await OneAsync(), Card + Name, _old);
    }

    // The replace itself, by a file of the same size, cut with that size on the card and no bytes, or only bytes both files begin with: neither tells
    // the name from the old file at a bad contact, but the .bak has that whole.
    [Theory]
    [InlineData(0)]
    [InlineData(700)]
    public async Task AReplaceByAFileOfTheSameSizeCutBeforeItsBytesIsTold(int reads)
    {
        byte[] sent = [.. _old[..700], .. Made(_old.Length - 700, 61)];
        _rig.TheCard.PutUnreadable(Name, sent.Length, sent[..reads], _rig.Bay.PathClock);
        _rig.Set(Card + Name + ".part", sent);
        _rig.Set(Card + Name + ".bak", _old);
        _rig.Cut(FilesChange.Replace, Card + Name, _old, sent);
        await RestoresAsync(await OneAsync(), Card + Name, _old);
    }

    // Not even for that is there room: nothing on the card is taken away, and once there is some it goes back.
    [Theory]
    [InlineData(true, true, 2)]
    [InlineData(true, false, 3)]
    [InlineData(false, false, 3)]
    public async Task WithoutRoomThePutBackSaysWhereTheEarlierVersionIs(bool isThere, bool readsShort, int freeKb)
    {
        CutWithRoom(_rig, readsShort, freeKb, _old, Made(1500, 3));
        if (isThere && !readsShort)
        {
            _rig.Set(Card + Name, []);
        }

        for (var i = 0; i < 2; i++)
        {
            var result = await _rig.RestoreAsync(await OneAsync());
            Assert.Equal(
                (CardNewsKind.Error, "Nothing was restored",
                    "There isn't room for BOOT.ELF on the memory card. The earlier version is safe there as BOOT.ELF.bak. Make room on the card, then try again."),
                Said(result.News));
            Assert.Equal(_old, _rig.Get(Card + Name + ".bak"));
            Assert.True(_rig.IsKeptHere(_old));
        }

        _rig.Remove(Card + "filler");
        await RestoresAsync(await OneAsync(), Card + Name, _old);
    }

    [Fact]
    public async Task WithoutRoomAndWithoutTheBakThatNamesThisPc()
    {
        CutWithRoom(_rig, readsShort: false, 3, _old, Made(1500, 3));
        _rig.Set(Card + Name, []);
        _rig.Remove(Card + Name + ".bak");
        _rig.Keep(Card + Name, _old, PcCopyKind.Replaced);
        var result = await _rig.RestoreAsync(await OneAsync());
        Assert.Equal(
            ("Nothing was restored", "There isn't room for BOOT.ELF on the memory card. The earlier version is on this PC. Make room on the card, then try again."),
            (result.News.Headline, result.News.Detail));
    }

    // The copy on this PC is read once more before what stands for it on the card goes.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NothingOnTheCardGoesWithoutAWholeCopyOnThisPc(bool readsShort)
    {
        CutWithRoom(_rig, readsShort, 4, _old, Made(1500, 3));
        var find = await OneAsync();
        _rig.StillWhole = _ => false;
        Assert.Equal("Nothing was restored", (await _rig.RestoreAsync(find)).News.Headline);
        Assert.DoesNotContain(_rig.Bay.PathRequests, request => request.Command is BayWire.CommandPathWrite or BayWire.CommandPathCommit or BayWire.CommandPathDelete);
        Assert.Equal(_old, _rig.Get(Card + Name + ".bak"));
        Assert.Single(_rig.Open);
    }

    // This PC has no copy of the old file and makes one first: where that doesn't get whole, nothing of it stays, no empty folder either.
    [Theory]
    [InlineData("folder")]
    [InlineData("write")]
    [InlineData("flush")]
    [InlineData("full")]
    public async Task TheCopyMadeFirstLeavesNothingWhereItDoesntGetWhole(string at)
    {
        CutWithRoom(_rig, readsShort: false, 4, _old, Made(1500, 3));
        _rig.Set(Card + Name, Made(1500, 3)[..700]);
        var find = await OneAsync();

        // On another day, so that it isn't made under the name the lost one's record has.
        Array.ForEach(Directory.GetDirectories(_rig.Rig.Kept), folder => Directory.Delete(folder, recursive: true));
        _rig.Rig.Clock.Advance(TimeSpan.FromDays(1));
        var records = _rig.Rig.KeptRecords();
        var kept = 0;
        switch (at)
        {
            case "folder":
                _rig.Rig.MakeKeptFolder = folder =>
                {
                    if (++kept == 3)
                    {
                        _rig.Rig.LosesTheBay();
                    }

                    return PcFile.TryMakeFolder(folder);
                };
                break;
            case "full":
                _rig.Rig.FlushKept = _ => throw new IOException("There is not enough space on the disk.", unchecked((int)0x80070070));
                break;
            default:
                _rig.Rig.LosesTheBayAt(at);
                break;
        }

        var result = await _rig.Rig.EndsAsync(_rig.RestoreAsync(find));

        Assert.Equal((CardNewsKind.Error, "Nothing was restored"), (result.News.Kind, result.News.Headline));
        Assert.Equal(0, _rig.Changes());
        Assert.Equal(_old, _rig.Get(Card + Name + ".bak"));
        Assert.False(_rig.Rig.EndedBeside, "The job ended while a step of it still went on.");
        Assert.Empty(_rig.Rig.AllKept());
        Assert.Equal(records, _rig.Rig.KeptRecords());
        Assert.Single(_rig.Open);
    }

    // Another card in the slot right before the change: once all was read, or once the last byte of the copy went. Loadout Bay refuses a change there
    // itself; Loadout doesn't even ask for it.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ACardSwappedRightBeforeItsPutBackIsAskedForNoChange(bool sent, bool olderBay)
    {
        if (olderBay)
        {
            _rig.Bay.Version = LoadoutBayClient.DeleteStepsBayVersion;
        }

        _rig.Set(Card + Name, _new[..3000]);
        Lost(Card);
        var find = await OneAsync();
        var (written, swapped) = (false, false);
        _rig.Bay.BeforeCommand = command =>
        {
            if (!swapped && (sent ? written : command == BayWire.CommandPlaceSpace))
            {
                swapped = true;
                _rig.Bay.SwapCard(0, new FakeCard().WithFile(Name, _new));
            }

            written |= command == BayWire.CommandPathWrite;
        };

        Assert.NotEqual(CardNewsKind.Ok, (await _rig.RestoreAsync(find)).News.Kind);

        Assert.True(swapped);
        Assert.DoesNotContain(_rig.Bay.PathRequests, request => request.Command == BayWire.CommandPathCommit
            || (!sent && request.Command is BayWire.CommandPathWrite or BayWire.CommandPathDelete));
        Assert.Equal(_new, _rig.Get(Card + Name));
        Assert.Single(_rig.Open);
    }

    // Copied again over the cut one, the new file whole or another: the part goes, and the last whole version stays beside it.
    [Fact]
    public async Task AFileCopiedOverACutOneLeavesTheWholeBakAlone()
    {
        _rig.Set(Card + Name, _new[..3000]);
        Lost(Card);
        await OneAsync();
        _rig.Bay.PathRequests.Clear();

        Assert.Equal(CardNewsKind.Ok, (await _rig.SendAsync(Card + Name, _new)).News.Kind);

        Assert.True(SaidCut(Card));
        Assert.Equal([_new, _old], new[] { _rig.Get(Card + Name), _rig.Get(Card + Name + ".bak") });
        await FindsNothingAsync();

        // The next one replaces a whole file, which becomes the .bak as ever.
        _rig.Bay.PathRequests.Clear();
        Assert.Equal(CardNewsKind.Ok, (await _rig.SendAsync(Card + Name, _old[..4000])).News.Kind);
        Assert.False(SaidCut(Card));
        Assert.Equal(_new, _rig.Get(Card + Name + ".bak"));
    }

    // Another, bigger file over the cut one: the question counts the room of the .bak, which goes in a replace, so where the card has no more than that the
    // copy goes on as one; the old file is on this PC since the copy that was cut.
    [Theory]
    [InlineData(14, false)]
    [InlineData(15, false)]
    [InlineData(16, true)]
    public async Task ABiggerFileCopiedOverACutOneFitsWhereTheQuestionSaidSo(int freeKb, bool bakStays)
    {
        var third = Made(12_000, 9);
        _rig.Set(Card + Name, _new[..3000]);
        Lost(Card);
        Leave(freeKb);
        await OneAsync();

        var result = await _rig.SendAsync(Card + Name, third);

        Assert.True(result.News.Kind == CardNewsKind.Ok, result.News.Headline + " / " + result.News.Detail);
        Assert.Equal([third, bakStays ? _old : _new[..3000], null], new[] { _rig.Get(Card + Name), _rig.Get(Card + Name + ".bak"), _rig.Get(Card + Name + ".part") });
        Assert.Equal(bakStays, SaidCut(Card));
        Assert.True(_rig.IsKeptHere(_old));
        await FindsNothingAsync();
    }

    // What a copy over a cut one replaces is no version, so nothing is said of one that Restore… would bring back.
    [Fact]
    public async Task TheNewsOfACopyOverACutOneNamesNoOldVersion()
    {
        _rig.Set(Card + Name, _new[..3000]);
        Lost(Card);
        await OneAsync();
        Assert.DoesNotContain("Restore…", (await _rig.SendAsync(Card + Name, _new)).News.Detail ?? string.Empty, StringComparison.Ordinal);
        Assert.Contains("The old one is kept: Restore… brings it back.", (await _rig.SendAsync(Card + Name, _old[..4000])).News.Detail, StringComparison.Ordinal);
    }

    // ---- F7: the .part of a change that is left ----

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(3000)]
    public async Task ThePartOfACardCopyThatIsLeftIsShownAsUnfinished(int there)
    {
        if (there >= 0)
        {
            _rig.Set(Card + Name, _new[..there]);
        }

        Lost(Card);
        await _rig.Runner.LeaveFindAsync(await OneAsync());
        Assert.Empty(_rig.Open);
        Assert.Equal(FileRowState.Unfinished, await StateOfAsync(Card, Name + ".part"));

        // A new Connect changes nothing of that, and a delete copies it first, as any file of a card.
        await FindsNothingAsync();
        Assert.Equal(FileRowState.Unfinished, await StateOfAsync(Card, Name + ".part"));
        Assert.DoesNotContain(OnlyUnfinished, await BodyOfDeleteAsync(Card, Name + ".part"), StringComparison.Ordinal);
    }

    // Left without the look that takes minutes: the sizes tell as much.
    [Fact]
    public async Task ThePartOfALeftCardCopyNobodyLookedAtIsShownAsUnfinished()
    {
        var (find, _) = await LongToTellAsync();
        await _rig.Runner.LeaveFindAsync(find);
        Assert.Empty(_rig.Open);
        Assert.Equal(FileRowState.Unfinished, await StateOfAsync(Card, Name + ".part"));
    }

    // A new file: told once, or, cut before its commit as Loadout itself ended, not at all.
    [Theory]
    [InlineData(3000, 7000)]
    [InlineData(-1, 4152)]
    public async Task ThePartOfANewCardFileThatWasCutIsShownAsUnfinished(int there, int part)
    {
        _rig.Set(Card + "other", _old);
        if (there >= 0)
        {
            _rig.Set(Card + Name, _new[..there]);
        }

        _rig.Set(Card + Name + ".part", _new[..part]);
        _rig.Cut(FilesChange.Write, Card + Name, null, _new);
        Assert.Equal(there < 0 ? 0 : 1, (await _rig.FindAsync()).Count);
        Assert.Empty(_rig.Open);
        Assert.Equal(FileRowState.Unfinished, await StateOfAsync(Card, Name + ".part"));
    }

    [Fact]
    public async Task ThePartOfAnotherCardIsNoUnfinishedCopy()
    {
        _rig.Cut(FilesChange.Replace, Card + Name, _old, _new);
        _rig.Set(Card + Name, Made(300, 60));
        _rig.Set(Card + Name + ".part", Made(400, 61));
        await _rig.Runner.LeaveFindAsync(await OneAsync());
        Assert.Empty(_rig.Open);
        Assert.Equal(FileRowState.None, await StateOfAsync(Card, Name + ".part"));
    }
}
