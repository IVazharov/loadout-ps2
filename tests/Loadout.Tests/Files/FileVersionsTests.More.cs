using System.Security.Cryptography;
using Loadout.Bay;
using Loadout.Cards;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>Restore previous version….</summary>
public sealed partial class FileVersionsTests
{
    private const string NoRecord = "Loadout doesn't know where BOOT.ELF.bak comes from: it may not be an older BOOT.ELF.";

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private FilesRecord Record(FilesChange change, string path, string? to = null, byte[]? was = null, byte[]? sent = null, PlaceMark? mark = null) => _rig.Records.Open(
        new FilesRecord(
            0, Key, change, path, to, was?.Length, was is null ? null : Hash(was), sent?.Length, sent is null ? null : Hash(sent), null, null, _rig.Clock.GetUtcNow(),
            mark ?? PlaceMark.None),
        withoutCopy: true);

    private async Task<FilesResult> DeleteAsync(string root, params string[] names)
    {
        var plan = await Runner.PlanDeleteAsync(await _rig.ReadAsync(PlaceOf(root)), names, Context, new Hears(_told), CancellationToken.None).WaitAsync(Limit);
        Assert.Null(plan.Off);
        var result = await Runner.DeleteAsync(plan, FileAnswer.Yes, new Hears(_told), CancellationToken.None).WaitAsync(Limit);
        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        _rig.Clock.Advance(TimeSpan.FromMinutes(5));
        return result;
    }

    private async Task RenameAsync(string root, string from, string to)
    {
        var plan = RenameFiles.Ask(await _rig.ReadAsync(PlaceOf(root)), from, Context, _rig.Time);
        Assert.Equal(CardNewsKind.Ok, (await Runner.RenameAsync(plan, new FileAnswer(0, 0, to), new Hears(_told), CancellationToken.None).WaitAsync(Limit)).News.Kind);
    }

    private async Task PutBackAsync(FilesResult deleted)
    {
        var plan = await Runner.PlanRestoreAsync(deleted.Restore!, Context, new Hears(_told), CancellationToken.None).WaitAsync(Limit);
        Assert.Null(plan.Refusal);
        Assert.Equal(CardNewsKind.Ok, (await Runner.RestoreAsync(plan, FileAnswer.Yes, new Hears(_told), CancellationToken.None).WaitAsync(Limit)).News.Kind);
    }

    // ---- A part-written file ----

    // A rename on a card is cut, the short new file deleted as Loadout advises, and the rename made again.
    [Fact]
    public async Task APartLeftByACutRenameIsNeverAVersion()
    {
        var whole = Put(Card + "x.bin", Made(5000, 1));
        var part = Put(Card + "c.bin", whole[..100]);
        var record = Record(FilesChange.Rename, Card + "x.bin", Card + "c.bin", whole, whole);

        var deleted = await DeleteAsync(Card, "c.bin");
        Assert.True(IsKeptHere(part));
        await RenameAsync(Card, "x.bin", "c.bin");
        Assert.Null(await OfAsync(Card, "c.bin"));

        // Also once the record is closed; the file itself comes back by the delete's own Restore.
        _rig.Records.Close(record);
        await ReplaceAsync(Card, Made(6000, 2), "c.bin");
        Assert.Equal([5000L, 5000L], (await OfAsync(Card, "c.bin"))!.Versions.Select(version => version.Size));
        await DeleteAsync(Card, "c.bin");
        await PutBackAsync(deleted);
        Assert.Equal(part, OnPs2(Card + "c.bin"));
        Assert.All((await OfAsync(Card, "c.bin"))!.Versions, version => Assert.True(version.Size >= 5000));
    }

    // A replace cut on a card leaves the name short; the person replaces it again through Add, whose copy is of the short one.
    [Fact]
    public async Task APartReplacedByAddIsNeverAVersion()
    {
        var (old, sent) = (Made(5000, 1), Made(7000, 2));
        Put(Card + Name, sent[..100]);
        Record(FilesChange.Replace, Card + Name, null, old, sent);

        await ReplaceAsync(Card, sent);

        Assert.True(IsKeptHere(sent[..100]));
        Assert.Equal(sent[..100], OnPs2(Card + Name + ".bak"));
        Assert.Null(await OfAsync(Card));

        // The whole ones of that change are versions as before.
        await ReplaceAsync(Card, old);
        Assert.Equal([7000L, 7000L], (await OfAsync(Card))!.Versions.Select(version => version.Size));
    }

    // Neither the short .bak of a cut replace, nor one whose record is closed already, by a copy of its own.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACardsShortBakDeletedAndPutBackIsStillNotOffered(bool open)
    {
        var old = Put(Card + Name, Made(5000, 1));
        Put(Card + Name + ".bak", old[..100]);
        if (open)
        {
            Record(FilesChange.Replace, Card + Name, null, old, Made(7000, 2));
        }

        await PutBackAsync(await DeleteAsync(Card, Name + ".bak"));

        Assert.Equal(old[..100], OnPs2(Card + Name + ".bak"));
        Assert.Null(await OfAsync(Card));
        Assert.Equal(open, _rig.Copies.IsPart(Card + Name + ".bak", Key, Hash(old[..100])));
    }

    [Theory]
    [InlineData(FilesChange.Write, "", true)]
    [InlineData(FilesChange.Replace, "", true)]
    [InlineData(FilesChange.Delete, "", false)]
    [InlineData(FilesChange.Write, ".bak", false)]
    [InlineData(FilesChange.Replace, ".bak", true)]
    [InlineData(FilesChange.Delete, ".bak", true)]
    [InlineData(FilesChange.Write, ".part", true)]
    [InlineData(FilesChange.Replace, ".part", true)]
    [InlineData(FilesChange.Delete, ".part", false)]
    public void WhatAnOpenChangeWasWritingOnACardMayBeAPart(FilesChange change, string ending, bool part)
    {
        var (old, sent, other) = (Made(50, 1), Made(60, 2), Made(20, 3));
        Record(change, Card + "a b", null, old, sent);

        Assert.Equal(part, _rig.Copies.IsPart(Card + "a b" + ending, Key, Hash(other)));
        Assert.False(_rig.Copies.IsPart(Card + "a b" + ending, Key, Hash(old)));
        Assert.False(_rig.Copies.IsPart(Card + "a b" + ending, Key, Hash(sent)));
        Assert.False(_rig.Copies.IsPart(Card + "b" + ending, Key, Hash(other)));
        Assert.False(_rig.Copies.IsPart("mc1:/a b" + ending, Key, Hash(other)));
        Assert.False(_rig.Copies.IsPart(Card + "a b" + ending, "another", Hash(other)));
        Assert.False(_rig.Copies.IsPart(Card + "a b" + ending, null, Hash(other)));
        Record(change, Disk + "a b", null, old, sent);
        Assert.False(_rig.Copies.IsPart(Disk + "a b" + ending, Key, Hash(other)));
    }

    // For the next Connect, which finds one and closes its record: also a copy made before that is none any more.
    [Fact]
    public async Task ACopyNotedAsAPartLaterIsNoVersionAnyMore()
    {
        var versions = await ThreeAsync(Card);
        Assert.Equal(3, (await OfAsync(Card))!.Versions.Count);

        _rig.Copies.KeepAsPart(Card + Name, Key, Hash(versions[0]));
        _rig.Copies.KeepAsPart(Card + Name, Key, Hash(versions[0]));

        Assert.Equal([5001L, 5001L], (await OfAsync(Card))!.Versions.Select(version => version.Size));
        Assert.True(IsKeptHere(versions[0]));

        // A replace makes a part the .bak.
        Assert.True(_rig.Copies.IsPart(Card + Name + ".bak", Key, Hash(versions[0])));
        Assert.False(_rig.Copies.IsPart(Card + Name + ".bak", Key, Hash(versions[1])));

        // What Loadout sent whole itself is a version, whatever is noted.
        _rig.Copies.KeepAsPart(Card + Name, Key, Hash(versions[1]));
        Assert.Equal([5001L, 5001L], (await OfAsync(Card))!.Versions.Select(version => version.Size));
    }

    // ---- A .bak this PC has no record of ----

    // The picker's items take no access key, so an underscore stays one; a long name keeps its ends.
    [Theory]
    [InlineData("my_app__1.elf", "my_app__1.elf.bak on the PS2 \u00B7 ")]
    [InlineData("a234567890123456789012345678901234.elf", "a234567890123456789012345678901234.elf.bak on the PS2 \u00B7 ")]
    [InlineData("a234567890123456789012345678901234567890123456789012345.elf", "a234567890123456789012\u20269012345.elf.bak on the PS2 \u00B7 ")]
    public async Task ABaksNameInThePickerIsShownAsItIsAndNotTooLong(string name, string option)
    {
        Put(Stick + name, Made(50, 1));
        Put(Stick + name + ".bak", Made(40, 2));

        Assert.Equal(option + "40 bytes", (await OfAsync(Stick, name))!.Question!.Picker!.Options[0]);
    }

    [Theory]
    [InlineData(Disk, true)]
    [InlineData(Stick, true)]
    [InlineData(Card, false)]
    public async Task AWholeBakWithoutARecordIsOfferedAndSaysSo(string root, bool offered)
    {
        var now = Put(root + Name, Made(5000, 1));
        var older = Put(root + Name + ".bak", Made(4000, 2));

        var plan = await OfAsync(root);

        Assert.Equal(offered, plan is not null);
        if (plan is null)
        {
            return;
        }

        var date = root == Stick ? string.Empty : Day(plan.Bak!.Modified!.Value);
        Assert.Equal(["BOOT.ELF.bak on the PS2 · " + (date.Length == 0 ? string.Empty : date + " · ") + "4 KB"], plan.Question!.Picker!.Options);
        Assert.StartsWith(NoRecord + " The one there now is kept too, on the PS2 and on this PC.", plan.Question.Body, StringComparison.Ordinal);
        Assert.Equal((CardNewsKind.Ok, "BOOT.ELF is restored", "It was BOOT.ELF.bak on the PS2" + (date.Length == 0 ? string.Empty : ", of " + date) + ". The one it replaced is kept."), Said(await RestoreAsync(plan)));
        Assert.Equal(older, OnPs2(root + Name));
        Assert.Equal(now, OnPs2(root + Name + ".bak"));
        Assert.True(IsKeptHere(older) && IsKeptHere(now));
    }

    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    public async Task ABakAnOpenChangeIsMakingIsNotOffered(string root)
    {
        var mark = (await _rig.ReadAsync(PlaceOf(root))).Mark;
        foreach (var rename in new[] { true, false })
        {
            using var test = new FileVersionsTests();
            test.Put(root + Name, Made(5000, 1));
            test.Put(root + Name + ".bak", Made(4000, 2));
            test.Record(FilesChange.Rename, root + "x", root + "y.bak", mark: mark);
            Assert.NotNull(await test.OfAsync(root));
            test.Record(FilesChange.Delete, root + Name + ".bak", mark: mark);
            Assert.NotNull(await test.OfAsync(root));
            test.Record(rename ? FilesChange.Rename : FilesChange.Write, rename ? root + "x" : root + Name + ".bak", rename ? root + Name + ".bak" : null, mark: mark);
            Assert.Null(await test.OfAsync(root));
        }

        Put(root + Name, Made(5000, 1));
        _rig.PutSize(root + Name + ".bak", 5L << 30);
        Assert.Null(await OfAsync(root));
    }

    // As long as a version this PC knows, and another content: off a card it is whole, so the question comes again and says so.
    [Fact]
    public async Task ABakThatIsntTheVersionItLookedLikeIsAskedAboutAgain()
    {
        var versions = await ThreeAsync(Stick);
        var kept = KeptHere().Length;
        var other = Made(5001, 9);
        SetOnPs2(Stick + Name + ".bak", other);

        var first = await RestoreAsync((await OfAsync(Stick))!);

        Assert.Equal((CardNewsKind.Warn, "Nothing was restored", NoRecord), Said(first));
        Assert.Equal((0, kept), (Sent(), KeptHere().Length));
        Assert.Equal(versions[2], OnPs2(Stick + Name));
        var question = first.AgainVersion!.Question!;
        Assert.Equal(("BOOT.ELF.bak on the PS2 · 5 KB", 3), (question.Picker!.Options[0], question.Picker.Options.Count));
        Assert.StartsWith(NoRecord, question.Body, StringComparison.Ordinal);
        Assert.Equal(CardNewsKind.Ok, (await RestoreAsync(first.AgainVersion)).News.Kind);
        Assert.Equal(other, OnPs2(Stick + Name));
        Assert.True(IsKeptHere(other) && IsKeptHere(versions[2]));
    }

    // The .bak was deleted and put back: this PC has a record of it, by its own name alone.
    [Fact]
    public async Task ABakKnownByItsOwnNameIsOfferedAsKnown()
    {
        Put(Stick + Name, Made(5000, 1));
        var older = Put(Stick + Name + ".bak", Made(4000, 2));
        await DeleteAsync(Stick, Name + ".bak");
        Put(Stick + Name + ".bak", older);

        var plan = (await OfAsync(Stick))!;

        Assert.Equal(["From before the last change · 4 KB"], plan.Question!.Picker!.Options);
        Assert.Equal(CardNewsKind.Ok, (await RestoreAsync(plan)).News.Kind);
        Assert.Equal(older, OnPs2(Stick + Name));
    }

    // ---- The question ----

    // The copy that is the .bak too changed on this PC: the .bak itself is read.
    [Fact]
    public async Task TheVersionListedOnceComesFromTheBakWhereItsCopyChanged()
    {
        var versions = await ThreeAsync(Disk);
        var plan = (await OfAsync(Disk))!;
        Assert.Equal(2, plan.Versions.Count);
        File.WriteAllBytes(plan.Versions[0].Copy!.File, Made(5001, 9));

        Assert.Equal(CardNewsKind.Ok, (await RestoreAsync(plan)).News.Kind);

        Assert.Equal(versions[1], OnPs2(Disk + Name));
        Assert.True(IsKeptHere(versions[1]));
    }

    // Loadout Bay would delete it as the version takes the file's name, and nothing can read it first.
    [Theory]
    [InlineData(251, ".part")]
    [InlineData(252, ".bak")]
    [InlineData(252, ".part")]
    [InlineData(255, ".bak")]
    [InlineData(255, ".part")]
    public async Task WhereAFileThatWouldGoMayHaveAPathTooLongToReadNothingIsRestored(int length, string ending)
    {
        var (path, deep, name) = Long(length);
        var old = Put(path, Made(50, 1));
        Kept(path, [1, 2, 3, 4]);
        var without = (await OfAsync(Stick, name, deep))!;
        Assert.Null(without.Off);
        Assert.DoesNotContain("takes the place", without.Question!.Body, StringComparison.Ordinal);

        var beside = Put(path + ending, Made(60, 2));

        var gone = name + (length == 251 ? ".part" : ".bak");
        Assert.Equal(
            "This would delete " + gone + ", if it is there: its path is too long for Loadout to see it or keep a copy.", (await OfAsync(Stick, name, deep))!.Off);

        // One that came since the question stops it.
        Assert.Equal("Nothing was restored. Check the files and try again.", (await RestoreAsync(without)).News.Detail);
        Assert.Equal(0, Sent());
        Assert.Equal((old, beside), (OnPs2(path)!, OnPs2(path + ending)!));
    }

    // At 250 bytes both would be listed, whatever name is left out.
    [Fact]
    public async Task ANameLeftOutBesideAShorterPathStopsNoRestore()
    {
        var (path, deep, name) = Long(250);
        Put(path, Made(50, 1));
        Kept(path, [1, 2, 3, 4]);
        Put(Stick + deep + "/Film ", Made(60, 2));

        Assert.Null((await OfAsync(Stick, name, deep))!.Off);
    }

    // What an open change of Loadout's was writing is Loadout's own.
    [Fact]
    public async Task AnUnfinishedCopyOfLoadoutsWithAPathTooLongStopsNoRestore()
    {
        var (path, deep, name) = Long(251);
        Put(path, Made(50, 1));
        var older = Kept(path, [1, 2, 3, 4]);
        Put(path + ".part", Made(60, 2));
        Record(FilesChange.Replace, path, mark: PlaceMark.Of(CopyRig.AnotherStick));
        Assert.NotNull((await OfAsync(Stick, name, deep))!.Off);
        Record(FilesChange.Replace, path, mark: PlaceMark.Of(CopyRig.Stick));

        Assert.Equal(CardNewsKind.Ok, (await RestoreAsync((await OfAsync(Stick, name, deep))!)).News.Kind);
        Assert.Equal(older, OnPs2(path));
    }

    // A path of so many bytes on the stick.
    private static (string Path, string Folder, string Name) Long(int length)
    {
        var deep = string.Join('/', Enumerable.Repeat(new string('d', 62), 3));
        var name = new string('a', length - (Stick + deep + "/").Length);
        return (Stick + deep + "/" + name, deep, name);
    }

    // A version on this PC of a file on the stick.
    private byte[] Kept(string path, byte[] bytes)
    {
        var file = Path.Combine(_pc, "x");
        File.WriteAllBytes(file, bytes);
        _rig.Store.AddCopy(
            new FileCopy(0, PcCopyKind.Replaced, path, Key, file, bytes.Length, Hash(bytes), null, _rig.Clock.GetLocalNow(), "b", PlaceMark.Of(CopyRig.Stick)), Stick, true);
        return bytes;
    }

    // ---- The restore ----

    // The .bak's copy is a version of this PS2's file: the PS2 has lost the .bak.
    [Fact]
    public async Task TheBaksOwnCopyIsRecordedAsThisPs2s()
    {
        await ThreeAsync(Stick);

        Assert.Equal(CardNewsKind.Ok, (await RestoreAsync((await OfAsync(Stick))!)).News.Kind);

        Assert.Equal([5001L], _rig.Copies.Versions(Stick + Name + ".bak", Key, PlaceMark.Of(CopyRig.Stick)).Select(copy => copy.Size));
    }

    [Fact]
    public async Task ACopyOfTheBakThatCantBeWrittenRestoresNothing()
    {
        var versions = await ThreeAsync(Stick);
        var plan = (await OfAsync(Stick))!;
        _rig.FlushKept = _ => throw new IOException("There is an error on the drive.");

        var result = await RestoreAsync(plan);

        Assert.Equal((CardNewsKind.Error, "Nothing was restored"), (result.News.Kind, result.News.Headline));
        Assert.Contains("the files backups folder", result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(0, Sent());
        Assert.Equal(versions[2], OnPs2(Stick + Name));
    }

    // The copy of the .bak goes again, and only that: the one kept as it was replaced stays.
    [Theory]
    [InlineData("write")]
    [InlineData("flush")]
    public async Task AConnectionLostWhileTheBakIsKeptHereLeavesNothingOfIt(string at)
    {
        var versions = await ThreeAsync(Stick);
        var plan = (await OfAsync(Stick))!;
        var (kept, records) = (_rig.AllKept(), _rig.KeptRecords());
        _rig.LosesTheBayAt(at);

        var result = await _rig.EndsAsync(RestoreAsync(plan));

        Assert.Equal((CardNewsKind.Error, "Nothing was restored"), (result.News.Kind, result.News.Headline));
        Assert.Contains("onnection", result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(0, Sent());
        Assert.Equal([versions[2], versions[1]], new[] { OnPs2(Stick + Name), OnPs2(Stick + Name + ".bak") });
        Assert.False(_rig.EndedBeside, "The job ended while a step of it still went on.");
        Assert.Equal(kept, _rig.AllKept());
        Assert.Equal(records, _rig.KeptRecords());
    }

    [Fact]
    public async Task ReadingTheBakShowsHowFarItIs()
    {
        await ThreeAsync(Stick, 200_000);
        var plan = (await OfAsync(Stick))!;
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathRead)
            {
                _rig.Clock.Advance(TimeSpan.FromSeconds(1));
            }
        };

        Assert.Equal(CardNewsKind.Ok, (await RestoreAsync(plan)).News.Kind);

        Assert.Contains(_told, news => news.Detail.StartsWith("First BOOT.ELF.bak to this PC · ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AStickTakenOutBeforeTheRestoreSaysRestored()
    {
        await ThreeAsync(Stick);
        var plan = (await OfAsync(Stick))!;
        var seen = 0;
        _rig.Bay.BeforePathRequest = (command, _) => seen += command == BayWire.CommandPlaceSpace ? 1 : 0;
        _rig.Bay.PlaceSpaces.Remove("mass0:/");

        var result = await RestoreAsync(plan, 1);

        Assert.True(seen > 0);
        Assert.Contains("Nothing was restored.", result.News.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("copied", result.News.Headline + result.News.Detail, StringComparison.Ordinal);
    }

    // ---- What Loadout sent whole while an older change is still recorded ----

    // What a Connect finds, each find left as it is: that closes the older change.
    private async Task ConnectAsync()
    {
        IReadOnlyList<FilesFind> finds;
        using (var bay = await _rig.ConnectAsync())
        {
            finds = await FilesPutRight.FindAsync(bay, await bay.GetConsoleInfoAsync(CancellationToken.None), _rig.Records, _rig.Copies, CancellationToken.None).WaitAsync(Limit);
        }

        foreach (var find in finds)
        {
            await Runner.LeaveFindAsync(find);
        }

        Assert.Empty(Open);
    }

    private async Task<IEnumerable<long>> SizesAsync(string name) => (await OfAsync(Card, name))!.Versions.Select(version => version.Size);

    // A card's rename leaves both names; the person deletes the new one and renames again, as Loadout advises, then replaces it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatWasSentWholeAfterACutRenameIsAVersion(bool connects)
    {
        var first = Put(Card + "x.bin", Made(5000, 1));
        Put(Card + "c.bin", first[..100]);
        Record(FilesChange.Rename, Card + "x.bin", Card + "c.bin", first, first);
        await DeleteAsync(Card, "c.bin");
        await RenameAsync(Card, "x.bin", "c.bin");

        await ReplaceAsync(Card, Made(6000, 2), "c.bin");
        await ReplaceAsync(Card, Made(7000, 3), "c.bin");
        Assert.Equal([6000L, 6000L, 5000L], await SizesAsync("c.bin"));
        Assert.Single(Open);

        if (connects)
        {
            await ConnectAsync();
            Assert.Equal([6000L, 6000L, 5000L], await SizesAsync("c.bin"));
        }

        await ReplaceAsync(Card, Made(8000, 4), "c.bin");
        Assert.Equal([7000L, 7000L, 6000L, 5000L], await SizesAsync("c.bin"));

        // The .bak is one that can be restored, too.
        Assert.Equal(CardNewsKind.Ok, (await RestoreAsync((await OfAsync(Card, "c.bin"))!)).News.Kind);
        Assert.Equal(Made(7000, 3), OnPs2(Card + "c.bin"));
    }

    // A new file cut short, then added again twice.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatWasSentWholeAfterACutNewFileIsAVersion(bool connects)
    {
        var sent = Made(5000, 1);
        var part = Put(Card + Name, sent[..100]);
        Record(FilesChange.Write, Card + Name, null, null, sent);

        await ReplaceAsync(Card, Made(6000, 2));
        await ReplaceAsync(Card, Made(7000, 3));
        Assert.Equal([6000L, 6000L], await SizesAsync(Name));

        if (connects)
        {
            await ConnectAsync();
            Assert.Equal([6000L, 6000L], await SizesAsync(Name));
        }

        await ReplaceAsync(Card, Made(8000, 4));
        Assert.Equal([7000L, 7000L, 6000L], await SizesAsync(Name));
        Assert.True(IsKeptHere(part));
    }

    // Under a new name a file that was renamed whole is whole too, once its own change is closed.
    [Fact]
    public async Task WhatWasRenamedWholeIsAVersionUnderItsNewName()
    {
        Put(Card + "x.bin", Made(5000, 1));
        Record(FilesChange.Write, Card + "c.bin", null, null, Made(9000, 9));
        await RenameAsync(Card, "x.bin", "c.bin");

        await ReplaceAsync(Card, Made(6000, 2), "c.bin");

        Assert.Equal([5000L, 5000L], await SizesAsync("c.bin"));
        Assert.False(_rig.Copies.IsPart("mc1:/c.bin", Key, Hash(Made(5000, 1))));
        Record(FilesChange.Write, "mc1:/c.bin", null, null, Made(9000, 9));
        Assert.True(_rig.Copies.IsPart("mc1:/c.bin", Key, Hash(Made(5000, 1))));
        Record(FilesChange.Write, Card + "d.bin", null, null, Made(9000, 9));
        Assert.True(_rig.Copies.IsPart(Card + "d.bin", Key, Hash(Made(5000, 1))));
    }

    // ---- The other rules ----

    // Known by a copy of before alone, as the first file here was never sent.
    [Fact]
    public async Task AContentACopyKnowsAsWholeIsNoPartWhileAChangeIsRecorded()
    {
        var versions = await ThreeAsync(Card);
        Record(FilesChange.Replace, Card + Name, null, Made(9000, 8), Made(9000, 9));

        Assert.False(_rig.Copies.IsPart(Card + Name, Key, Hash(versions[0])));
        Assert.False(_rig.Copies.IsPart(Card + Name + ".bak", Key, Hash(versions[0])));
        Assert.True(_rig.Copies.IsPart(Card + Name, Key, Hash(Made(5000, 77))));

        // The one there now was sent, and has no copy yet; the next change makes it the .bak.
        Assert.False(_rig.Copies.IsPart(Card + Name + ".bak", Key, Hash(versions[2])));
        SetOnPs2(Card + Name, versions[0]);
        await ReplaceAsync(Card, Made(6000, 4));
        Assert.Equal([5000L, 5000L, 5001L, 5000L], await SizesAsync(Name));
    }

    [Fact]
    public async Task ABakOfAnotherDateIsAVersionOfItsOwn()
    {
        await ThreeAsync(Disk);
        Assert.Equal(2, (await OfAsync(Disk))!.Versions.Count);

        _rig.Bay.PathClock = _rig.Bay.PathClock.AddDays(1);

        var plan = (await OfAsync(Disk))!;
        Assert.Equal([5001L, 5001L, 5000L], plan.Versions.Select(version => version.Size));
        Assert.StartsWith("From before the last change · ", plan.Question!.Picker!.Options[0], StringComparison.Ordinal);
    }

    // The same two files in turn: the content of the .bak is listed once, however many copies of it there are.
    [Fact]
    public async Task ASecondCopyOfTheBaksContentIsntListedAgain()
    {
        var (one, two) = (Made(5000, 1), Made(5001, 2));
        Put(Disk + Name, one);
        foreach (var next in new[] { two, one, two, Made(5002, 3) })
        {
            await ReplaceAsync(Disk, next);
        }

        Assert.Equal(4, KeptHere().Length);
        Assert.Equal([5001L, 5000L, 5000L], (await OfAsync(Disk))!.Versions.Select(version => version.Size));
    }

    // Its .bak isn't even read.
    [Theory]
    [InlineData(Disk)]
    [InlineData(Card)]
    public async Task AFileThatIsNeverChangedSinceTheQuestionIsLeftAtOnce(string root)
    {
        const string Reason = "Loadout Bay keeps itself here.";
        await ThreeAsync(root);
        var plan = (await OfAsync(root))!;
        _rig.Bay.Verdicts = path => path == root + Name ? new(BayPathClass.Never, Reason) : new(BayPathClass.Free, string.Empty);
        _rig.Bay.Cards[0]?.Places = path => path == Name ? (BayPathClass.Never, Reason) : (BayPathClass.Free, string.Empty);

        var result = await RestoreAsync(plan);

        Assert.Equal((CardNewsKind.Error, "Nothing was restored", Reason), Said(result));
        Assert.DoesNotContain(_rig.Bay.PathRequests, request => request.Command == BayWire.CommandPathRead);
        Assert.Equal(0, Sent());
    }

    [Fact]
    public async Task AnotherSticksChangeHidesNoBakOfThisOne()
    {
        Put(Stick + Name, Made(5000, 1));
        Put(Stick + Name + ".bak", Made(4000, 2));
        Record(FilesChange.Write, Stick + Name + ".bak", mark: PlaceMark.Of(CopyRig.AnotherStick));

        Assert.Single((await OfAsync(Stick))!.Versions);
        Record(FilesChange.Write, Stick + Name + ".bak", mark: PlaceMark.Of(CopyRig.Stick));
        Assert.Null(await OfAsync(Stick));
    }

    // Another program's .part goes as the version is written: this PC keeps a copy of it, as of the file.
    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    [InlineData(Card)]
    public async Task AnotherProgramsPartIsKeptByARestoreToo(string root)
    {
        var versions = await ThreeAsync(root);
        var theirs = Put(root + Name + ".part", Made(70, 9));

        var plan = (await OfAsync(root))!;
        Assert.Equal(["Deletes BOOT.ELF.part · This name is needed for copying BOOT.ELF. This PC keeps a copy first."], plan.Question!.Items);
        Assert.Equal(CardNewsKind.Ok, (await RestoreAsync(plan)).News.Kind);

        Assert.Equal(versions[1], OnPs2(root + Name));
        Assert.Null(OnPs2(root + Name + ".part"));
        Assert.True(IsKeptHere(theirs));
    }

    // 200 seconds to read another program's .part from the stick; everything else takes none to speak of.
    [Fact]
    public async Task TheTimeHasTheCopyOfAnotherProgramsPart()
    {
        await ThreeAsync(Stick);
        Assert.DoesNotContain("minutes", (await OfAsync(Stick))!.Question!.Body, StringComparison.Ordinal);
        _rig.PutSize(Stick + Name + ".part", 97_000_000);

        Assert.Contains(" about 3 minutes", (await OfAsync(Stick))!.Question!.Body, StringComparison.Ordinal);
    }

    // The bytes a cut change left were sent whole at another time: they are a version, and still tell that cut.
    [Fact]
    public void AProvenPartTellsItsCutAlsoWhereItsBytesAreKnownAsWhole()
    {
        var hash = Hash(Made(5000, 1));
        Record(FilesChange.Write, Card + Name, null, null, Made(5000, 1));
        _rig.Copies.KeepAsPart(Card + Name, Key, hash, proven: true);

        Assert.True(_rig.Copies.IsProvenPart(Card + Name, Key, hash));
        Assert.False(_rig.Copies.IsNotedPart(Card + Name, Key, hash));
    }

    // A path may come with a letter written as %XX that needs none.
    [Fact]
    public void WhatARecordKnowsAsWholeIsFoundByItsPathsOtherSpelling()
    {
        var hash = Hash(Made(5000, 1));
        Record(FilesChange.Write, Card + "%61.bin", null, null, Made(5000, 1));
        _rig.Copies.KeepAsPart(Card + "a.bin", Key, hash);

        Assert.False(_rig.Copies.IsNotedPart(Card + "a.bin", Key, hash));
    }
}
