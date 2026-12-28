using System.Globalization;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Setup;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>Restore previous version… (<see cref="FileVersions"/>, <see cref="FilesRunner.RestoreVersionAsync"/>), against a PS2 that can be cut off at every step.</summary>
public sealed partial class FileVersionsTests : IDisposable
{
    private const string Disk = "hdd0:+OPL/";
    private const string Stick = "mass0:/";
    private const string Card = "mc0:/";
    private const string Name = "BOOT.ELF";

    // A run that waits for ever fails instead.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    private readonly CopyRig _rig = new();
    private readonly string _pc;
    private readonly List<CardNews> _told = [];
    private SetupSnapshot _setup;

    public FileVersionsTests()
    {
        _pc = _rig.Beside("pc");
        _setup = Snapshot(_rig.Bay.ConsoleInfo);
        foreach (var partition in new[] { "+OPL", "__sysconf" })
        {
            _rig.Bay.PathFolders.Add("hdd0:" + partition);
            _rig.Bay.PlaceSpaces["hdd0:" + partition] = new(64L << 30, 4L << 30, 8192, true, 0);
        }
    }

    public void Dispose() => _rig.Dispose();

    // ---- The scene ----

    private FilesContext Context => new(_setup, null, null);

    private string Key => Snapshot(_rig.Bay.ConsoleInfo).Info.ConsoleKey!;

    private IReadOnlyList<FilesRecord> Open => [.. _rig.Store.Changes(Key)];

    private FilesRunner Runner => new(_rig.Turn, _rig.ConnectAsync, _rig.Copies, _rig.Records, _rig.Time, FilesLimits.Default, _ => { }, _ => true, _rig.Log, _rig.Clock)
    {
        FreeBytes = _ => _rig.Free,
    };

    private static byte[] Made(int size, int seed)
    {
        var bytes = new byte[size];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    private byte[] Put(string path, byte[] bytes)
    {
        if (!path.StartsWith(Card, StringComparison.Ordinal))
        {
            _rig.Folder(path[..path.LastIndexOf('/')]);
            _rig.Bay.PathFiles[path] = bytes;
            return bytes;
        }

        var card = _rig.Bay.Cards[0] ??= new FakeCard();
        if (path[Card.Length..].Split('/') is [var folder, _] && card.Info(folder) is null)
        {
            card.WithFolder(folder);
        }

        card.WithFile(path[Card.Length..], bytes, new DateTime(2024, 3, 2, 12, 0, 0, DateTimeKind.Utc));
        return bytes;
    }

    private byte[]? OnPs2(string path) =>
        path.StartsWith(Card, StringComparison.Ordinal) ? _rig.Bay.Cards[0]!.File(path[Card.Length..]) : _rig.Bay.PathFiles.GetValueOrDefault(path);

    private void SetOnPs2(string path, byte[] bytes)
    {
        if (path.StartsWith(Card, StringComparison.Ordinal))
        {
            _rig.Bay.Cards[0]!.Put(path[Card.Length..], bytes, _rig.Bay.PathClock);
        }
        else
        {
            _rig.Bay.PathFiles[path] = bytes;
        }
    }

    private static Place PlaceOf(string root) => Place.Of(root)!.Value.Place;

    // Sends a file over the one there, as Add from this PC does: the PS2 keeps a .bak, and this PC a copy.
    private async Task ReplaceAsync(string root, byte[] bytes, string name = Name)
    {
        var file = Path.Combine(_pc, name);
        File.WriteAllBytes(file, bytes);
        var items = new PcItems([new PcItem(-1, file, name, false, bytes.Length, null)], []);
        var plan = await Runner.PlanCopyToPs2Async(await _rig.ReadAsync(PlaceOf(root)), items, Context, new Hears(_told), CancellationToken.None).WaitAsync(Limit);
        Assert.Null(plan.Refusal);
        Assert.Equal(CardNewsKind.Ok, (await Runner.SendAsync(plan, FileAnswer.Yes, new Hears(_told), CancellationToken.None).WaitAsync(Limit)).News.Kind);
        _rig.Clock.Advance(TimeSpan.FromMinutes(5));
    }

    // Three versions: the first in a copy on this PC, the second there too and in the .bak, the third the file itself.
    private async Task<byte[][]> ThreeAsync(string root, int size = 5000)
    {
        var versions = new[] { Made(size, 1), Made(size + 1, 2), Made(size + 2, 3) };
        Put(root + Name, versions[0]);
        await ReplaceAsync(root, versions[1]);
        await ReplaceAsync(root, versions[2]);
        return versions;
    }

    private async Task<VersionsPlan?> OfAsync(string root, string name = Name, string inner = "") =>
        FileVersions.Of(await _rig.ReadAsync(PlaceOf(root), inner), name, Context, _rig.Copies, _rig.Time);

    private Task<FilesResult> RestoreAsync(VersionsPlan plan, int option = 0, CancellationToken ct = default)
    {
        Assert.Null(plan.Off);
        _told.Clear();
        _rig.Bay.PathRequests.Clear();
        return Runner.RestoreVersionAsync(plan, new FileAnswer(option, 0, string.Empty), new Hears(_told), ct).WaitAsync(Limit, CancellationToken.None);
    }

    private static (CardNewsKind, string, string) Said(FilesResult result) => (result.News.Kind, result.News.Headline, result.News.Detail);

    private string[] KeptHere() => Directory.Exists(_rig.Kept) ? Directory.GetFiles(_rig.Kept, "*", SearchOption.AllDirectories) : [];

    private bool IsKeptHere(byte[] bytes) =>
        KeptHere().Any(file => !file.EndsWith(BackupFiles.Partial, StringComparison.Ordinal) && File.ReadAllBytes(file).AsSpan().SequenceEqual(bytes));

    private int Sent() => _rig.Bay.PathRequests.Count(request => request.Command is BayWire.CommandPathWrite or BayWire.CommandPathCommit);

    private static string At(DateTimeOffset copied) => copied.ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);

    private static string Day(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    // ---- What is offered ----

    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    [InlineData(Card)]
    public async Task TheBakComesFirstThenThisPcsCopiesNewestFirst(string root)
    {
        await ThreeAsync(root);
        var copies = _rig.Copies.Versions(root + Name, Key, (await _rig.ReadAsync(PlaceOf(root))).Mark);

        var question = (await OfAsync(root))!.Question!;

        var from = root == Card ? " · from memory card 1" : string.Empty;
        var date = root == Stick ? string.Empty : Day((await _rig.ReadAsync(PlaceOf(root))).Browse.Entries.Single(entry => entry.Name == Name + ".bak").Modified!.Value) + " · ";
        var newest = "Copied to this PC on " + At(copies[0].Copied) + " · 5 KB" + from;
        var oldest = "Copied to this PC on " + At(copies[1].Copied) + " · 5 KB" + from;

        // Of one size and one date, the .bak and the newest copy are one version.
        Assert.Equal(
            root == Disk ? ["From before the last change · " + date + "5 KB", oldest] : ["From before the last change · " + date + "5 KB", newest, oldest],
            question.Picker!.Options);
        Assert.Equal(("Version", 0, true), (question.Picker.Label, question.Picker.Selected, question.Picker.Enabled.All(on => on)));
        Assert.Equal(("Restore an earlier version of BOOT.ELF?", "_Restore", "Cancel"), (question.Title, question.Confirm, question.Cancel));
        Assert.Equal(root == Card ? (CardQuestionKind.Warn, true) : (CardQuestionKind.Question, false), (question.Kind, question.CancelIsDefault));
        const string Keeps = "The one there now is kept too, on the PS2 and on this PC. It takes the place of the older BOOT.ELF.bak.";
        Assert.StartsWith(Keeps, question.Body, StringComparison.Ordinal);
        var second = question.Show!(new FileAnswer(1, 0, string.Empty)).Body!;
        Assert.Equal(root == Card, second.Contains("Loadout can't tell one memory card from another: this copy is from the card that was in slot 1 then.", StringComparison.Ordinal));
        Assert.DoesNotContain("tell one memory card", question.Body, StringComparison.Ordinal);
        Assert.Equal(root == Card, second.Contains("Leave the card in the PS2", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WithoutABakOrACopyNothingIsOffered()
    {
        Put(Disk + Name, Made(10, 1));
        Assert.Null(await OfAsync(Disk));

        // Another PS2's copies, or another stick's, aren't this file's.
        await ThreeAsync(Stick);
        _rig.Bay.PathFiles.Remove(Stick + Name + ".bak");
        Assert.Equal(2, (await OfAsync(Stick))!.Versions.Count);
        _rig.PutIn(CopyRig.AnotherStick);
        Assert.Null(await OfAsync(Stick));
        _rig.PutIn(CopyRig.Stick);
        _setup = _setup with { Info = _setup.Info with { ConsoleKey = "another" } };
        Assert.Null(await OfAsync(Stick));
    }

    // A .bak as long as no version this PC knows may be a part of one.
    [Theory]
    [InlineData(4999)]
    [InlineData(5002)]
    [InlineData(0)]
    public async Task ABakNoRecordKnowsIsNotOffered(int size)
    {
        await ThreeAsync(Card);
        SetOnPs2(Card + Name + ".bak", Made(size, 9));

        var plan = (await OfAsync(Card))!;

        Assert.Equal(2, plan.Versions.Count);
        Assert.DoesNotContain(plan.Question!.Picker!.Options, option => option.Contains(".bak", StringComparison.Ordinal));
        foreach (var file in KeptHere())
        {
            File.Delete(file);
        }

        Assert.Null(await OfAsync(Card));
    }

    // The records know a version whose copy isn't on this PC any more: the PS2's .bak is then the only one there is.
    [Fact]
    public async Task ABakWhoseCopyIsGoneIsStillKnown()
    {
        var versions = await ThreeAsync(Disk);
        foreach (var file in KeptHere())
        {
            File.Delete(file);
        }

        var plan = (await OfAsync(Disk))!;

        Assert.Single(plan.Versions);
        Assert.Equal(CardNewsKind.Ok, (await RestoreAsync(plan)).News.Kind);
        Assert.Equal(versions[1], OnPs2(Disk + Name));
        Assert.True(IsKeptHere(versions[1]) && IsKeptHere(versions[2]));
    }

    [Theory]
    [InlineData("Pok\u00C3\u00A9mon.bin")]
    [InlineData("123456789012345678901234567890123456789012345678901234567.bin")]
    public async Task ANameLoadoutBayCantMakeIsOff(string name)
    {
        Put(Disk + BayWire.EscapeName(name), Made(10, 1));
        Assert.Null(await OfAsync(Disk, name));
        Put(Disk + BayWire.EscapeName(name + ".bak"), Made(10, 2));

        var plan = (await OfAsync(Disk, name))!;

        Assert.Equal("Loadout can't write this name, so it can't restore an earlier version. Rename the file first.", plan.Off);
        Assert.Null(plan.Question);
    }

    [Fact]
    public async Task OnACardANameHasRoomForItsPartToo()
    {
        var name = new string('a', 27);
        Put(Card + name, Made(10, 1));
        Put(Card + name + ".bak", Made(10, 2));

        Assert.Equal(FilesTexts.CantMakeName, (await OfAsync(Card, name))!.Off);
    }

    [Fact]
    public async Task WhatAsksFirstOrIsNeverChangedSaysSo()
    {
        await ThreeAsync(Disk);
        _rig.Bay.Verdicts = path => path == Disk + Name ? new(BayPathClass.Confirm, "The PS2's start-up menu starts this file.") : new(BayPathClass.Free, string.Empty);
        var plan = (await OfAsync(Disk))!;
        Assert.Equal((CardQuestionKind.Warn, true), (plan.Question!.Kind, plan.Question.CancelIsDefault));
        Assert.StartsWith("The PS2's start-up menu starts this file. The one there now is kept", plan.Question.Body, StringComparison.Ordinal);
        Assert.Equal(CardNewsKind.Ok, (await RestoreAsync(plan)).News.Kind);
        Assert.All(
            _rig.Bay.PathRequests.Where(request => request.Command is BayWire.CommandPathWrite or BayWire.CommandPathCommit),
            request => Assert.Equal(BayWire.PathFlagConfirmed, request.Flags));

        _rig.Bay.Verdicts = _ => new(BayPathClass.Never, "Loadout Bay keeps itself here.");
        Assert.Equal("Loadout Bay keeps itself here.", (await OfAsync(Disk))!.Off);
    }

    [Fact]
    public async Task InACardsSaveItIsOff()
    {
        await ThreeAsync(Card);
        Put(Card + "BASLUS/icon.sys", Made(10, 1));
        Put(Card + "BASLUS/a", Made(10, 1));
        Assert.Null(await OfAsync(Card, "a", "BASLUS"));
        Put(Card + "BASLUS/a.bak", Made(10, 2));
        _rig.Store.AddCopy(new FileCopy(0, PcCopyKind.Replaced, Card + "BASLUS/a", Key, "x", 10, "ab", null, _rig.Clock.GetLocalNow(), "b", PlaceMark.None), Card, true);

        Assert.StartsWith("Saves are deleted on the Memory cards tab", (await OfAsync(Card, "a", "BASLUS"))!.Off, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnotherProgramsPartIsToldAndTheTimeIsEachVersions()
    {
        await ThreeAsync(Stick);
        Put(Stick + Name + ".part", Made(10, 1));
        Assert.Equal(["Deletes BOOT.ELF.part · This name is needed for copying BOOT.ELF. This PC keeps a copy first."], (await OfAsync(Stick))!.Question!.Items);
        Record(FilesChange.Replace, Stick + Name, mark: PlaceMark.Of(CopyRig.Stick));
        Assert.Equal(["Deletes BOOT.ELF.part · This name is needed for copying BOOT.ELF."], (await OfAsync(Stick))!.Question!.Items);
        Assert.DoesNotContain("takes less", (await OfAsync(Stick))!.Question!.Body, StringComparison.Ordinal);

        // 80 s to read the .bak, 80 s for the file, 100 s to write; without the .bak 3 minutes.
        const int Size = 38_800_000;
        _rig.Bay.PathFiles.Remove(Stick + Name);
        _rig.Bay.PathFiles.Remove(Stick + Name + ".bak");
        _rig.PutSize(Stick + Name, Size);
        _rig.PutSize(Stick + Name + ".bak", Size);
        var file = Path.Combine(_pc, "big");
        using (var big = File.Create(file))
        {
            big.SetLength(0);
        }

        _rig.Store.AddCopy(
            new FileCopy(0, PcCopyKind.Replaced, Stick + Name, Key, file, Size, "ab", null, _rig.Clock.GetLocalNow(), "b", PlaceMark.Of(CopyRig.Stick)), Stick, true);
        Assert.Contains("This takes about 4 minutes, as the PS2's USB ports are slow.", (await OfAsync(Stick))!.Question!.Body, StringComparison.Ordinal);
    }

    // ---- The restore ----

    [Theory]
    [InlineData(Disk, 0)]
    [InlineData(Disk, 1)]
    [InlineData(Stick, 0)]
    [InlineData(Stick, 2)]
    [InlineData(Card, 0)]
    [InlineData(Card, 2)]
    public async Task TheVersionPickedIsTheFileAndEveryOtherIsKept(string root, int option)
    {
        var versions = await ThreeAsync(root);
        var plan = (await OfAsync(root))!;
        var (bak, copied) = (plan.Versions[0].Modified, plan.Versions[option].Copy?.Copied);
        var seen = 0;
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command is BayWire.CommandPathWrite or BayWire.CommandPathCommit)
            {
                seen++;
                Assert.All(versions, version => Assert.True(IsKeptHere(version)));
                var record = Assert.Single(Open);
                Assert.Equal((FilesChange.Replace, root + Name, 5002), (record.Change, record.Ps2Path, record.OldSize));
                Assert.NotNull(record.Batch);
            }
        };

        var result = await RestoreAsync(plan, option);

        var which = copied is { } at && !plan.Versions[option].IsBak ? "The version copied to this PC on " + At(at) + "." : bak is { } day ? "The version of " + Day(day) + "." : "The version from before the last change.";
        Assert.Equal((CardNewsKind.Ok, "BOOT.ELF is restored", which + " The one it replaced is kept."), Said(result));
        Assert.Equal((Name, true), (result.Select, result.ReadAgain));
        Assert.Equal(versions[option == plan.Versions.Count - 1 ? 0 : 1], OnPs2(root + Name));
        Assert.Equal(versions[2], OnPs2(root + Name + ".bak"));
        Assert.All(versions, version => Assert.True(IsKeptHere(version)));
        Assert.True(seen >= 2);
        Assert.Empty(Open);
        Assert.StartsWith("Restoring BOOT.ELF", _told[0].Headline, StringComparison.Ordinal);

        // And back again.
        _rig.Bay.BeforePathRequest = null;
        Assert.Equal(CardNewsKind.Ok, (await RestoreAsync((await OfAsync(root))!)).News.Kind);
        Assert.Equal(versions[2], OnPs2(root + Name));
    }

    // A save's .bak goes with the replace: this PC gets one copy of it first, whether it is read as the version put back or isn't.
    [Theory]
    [InlineData(Disk, 0)]
    [InlineData(Disk, 1)]
    [InlineData(Stick, 0)]
    [InlineData(Stick, 2)]
    [InlineData(Disk, 1, "Game.bin", 8 << 20)]
    public async Task ASavesBakIsCopiedOnceBeforeItGoes(string root, int option, string save = "Mcd001.ps2", int size = 50)
    {
        var longer = save.EndsWith(".bin", StringComparison.Ordinal) ? 0 : 1;
        var versions = new[] { Made(size, 1), Made(size + longer, 2), Made(size + (2 * longer), 3) };
        Put(root + save, versions[0]);
        await ReplaceAsync(root, versions[1], save);
        await ReplaceAsync(root, versions[2], save);
        var plan = (await OfAsync(root, save))!;
        var before = Copies();

        Assert.Equal(CardNewsKind.Ok, (await RestoreAsync(plan, option)).News.Kind);

        Assert.Equal(before + 1, Copies());
        Assert.Equal(versions[option == plan.Versions.Count - 1 ? 0 : 1], OnPs2(root + save));
        Assert.Equal(versions[2], OnPs2(root + save + ".bak"));

        int Copies() => KeptHere().Count(file => File.ReadAllBytes(file).AsSpan().SequenceEqual(versions[1]));
    }

    [Theory]
    [InlineData(Stick, "The USB stick")]
    [InlineData(Card, "Memory card 1")]
    public async Task AStickOrCardTakenOutInTheMiddleOfItsBytesIsOutAndNotFull(string root, string which)
    {
        var versions = await ThreeAsync(root);
        var plan = (await OfAsync(root))!;
        _rig.Bay.TakenOutIn = (BayWire.CommandPathWrite, 1);

        var result = await RestoreAsync(plan, 1);

        Assert.Equal((CardNewsKind.Error, which + " isn't in the PS2 any more"), (result.News.Kind, result.News.Headline));
        Assert.StartsWith("Nothing was restored. ", result.News.Detail, StringComparison.Ordinal);
        Assert.All(versions, version => Assert.True(IsKeptHere(version)));
        Assert.Equal(versions[2], OnPs2(root + Name));
        Assert.Empty(Open);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task AVersionOfNothingIsAVersion(int option)
    {
        Put(Stick + Name, []);
        await ReplaceAsync(Stick, Made(10, 1));

        Assert.Equal(CardNewsKind.Ok, (await RestoreAsync((await OfAsync(Stick))!, option)).News.Kind);
        Assert.Equal([], OnPs2(Stick + Name)!);
    }

    // As long as a version this PC knows, and another content: a write cut short on a card.
    [Fact]
    public async Task ACardsBakThatIsntAKnownVersionIsNotSent()
    {
        const string root = Card;
        var versions = await ThreeAsync(root);
        var kept = KeptHere().Length;
        SetOnPs2(root + Name + ".bak", Made(5001, 9));

        var result = await RestoreAsync((await OfAsync(root))!);

        Assert.Equal((CardNewsKind.Warn, "Nothing was restored", "BOOT.ELF.bak isn't a version this PC has a record of, so it may not be whole."), Said(result));
        Assert.Equal(versions[2], OnPs2(root + Name));
        Assert.Equal((0, kept), (Sent(), KeptHere().Length));
        Assert.Empty(Open);
    }

    [Fact]
    public async Task ABakThatReadsShortIsNotSent()
    {
        var versions = await ThreeAsync(Stick);
        var plan = (await OfAsync(Stick))!;
        _rig.Bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathRead && path.EndsWith(".bak", StringComparison.Ordinal))
            {
                _rig.Bay.PathFiles[path] = versions[1][..100];
            }
        };
        var kept = KeptHere().Length;

        var result = await RestoreAsync(plan);

        Assert.Equal((CardNewsKind.Error, "Nothing was restored"), (result.News.Kind, result.News.Headline));
        Assert.Equal(versions[2], OnPs2(Stick + Name));
        Assert.Equal((0, kept), (Sent(), KeptHere().Length));
    }

    // The drive may try a bad spot for minutes and then read it.
    [Fact]
    public async Task ASlowBadSpotOfTheBakIsNoLostConnection()
    {
        var versions = await ThreeAsync(Disk);

        // Without this PC's copy of it, it is read from the PS2.
        File.Delete((await OfAsync(Disk))!.Versions[0].Copy!.File);
        var plan = (await OfAsync(Disk))!;
        Assert.Null(plan.Versions[0].Copy);
        _rig.Bay.Takes = (command, path) => TimeSpan.FromSeconds(command == BayWire.CommandPathRead && path.EndsWith(".bak", StringComparison.Ordinal) ? 100 : 0);
        Assert.Equal(CardNewsKind.Ok, (await RestoreAsync(plan)).News.Kind);
        Assert.Equal(versions[1], OnPs2(Disk + Name));
    }

    [Fact]
    public async Task ACopyChangedOrGoneSinceIsNotSent()
    {
        var versions = await ThreeAsync(Stick);
        var plan = (await OfAsync(Stick))!;
        File.WriteAllBytes(plan.Versions[1].Copy!.File, Made(5001, 9));
        File.Delete(plan.Versions[2].Copy!.File);

        foreach (var option in new[] { 1, 2 })
        {
            var result = await RestoreAsync(plan, option);
            Assert.Equal((CardNewsKind.Warn, "Nothing was restored", "A copy on this PC changed since Loadout checked it. Try again."), Said(result));
            Assert.Equal(versions[2], OnPs2(Stick + Name));
            Assert.Equal(0, Sent());
        }
    }

    [Theory]
    [InlineData(Disk, "")]
    [InlineData(Stick, "")]
    [InlineData(Card, "")]
    [InlineData(Disk, ".bak")]
    [InlineData(Stick, ".bak")]
    [InlineData(Disk, ".part")]
    public async Task WhatChangedSinceTheQuestionStaysAsItIs(string root, string ending)
    {
        await ThreeAsync(root);
        var plan = (await OfAsync(root))!;
        var kept = KeptHere().Length;
        SetOnPs2(root + Name + ending, Made(7, 9));

        var result = await RestoreAsync(plan, 1);

        Assert.EndsWith(" changed since Loadout read it", result.News.Headline, StringComparison.Ordinal);
        Assert.Equal((CardNewsKind.Warn, "Nothing was restored. Check the files and try again.", true), (result.News.Kind, result.News.Detail, result.ReadAgain));
        Assert.Equal((0, kept), (Sent(), KeptHere().Length));
    }

    [Fact]
    public async Task OnAnotherPs2OrStickNothingIsRestored()
    {
        await ThreeAsync(Stick);
        var plan = (await OfAsync(Stick))!;
        var another = plan with { Context = Context with { Setup = _setup with { Info = _setup.Info with { ConsoleKey = "another" } } } };
        Assert.Equal("Nothing was restored. Connect again to see its files.", (await RestoreAsync(another)).News.Detail);
        Assert.Empty(_rig.Bay.PathRequests);
        _rig.PutIn(CopyRig.AnotherStick);
        Assert.Equal("Nothing was restored. Check the files and try again.", (await RestoreAsync(plan)).News.Detail);

        // Also one that is in only while the .bak is read.
        _rig.PutIn(CopyRig.Stick);
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathRead)
            {
                _rig.PutIn(CopyRig.AnotherStick);
            }
        };
        Assert.Equal("Nothing was restored. Check the files and try again.", (await RestoreAsync(plan)).News.Detail);
        Assert.Equal(0, Sent());
    }

    [Fact]
    public async Task WithoutRoomNothingIsRestored()
    {
        await ThreeAsync(Disk);
        var plan = (await OfAsync(Disk))!;
        _rig.Free = 100;
        var here = await RestoreAsync(plan, 1);
        Assert.StartsWith("There isn't room on this PC's drive ", here.News.Headline, StringComparison.Ordinal);
        Assert.EndsWith(" Nothing was restored. Make room there, or choose another files backups folder in Settings.", here.News.Detail, StringComparison.Ordinal);

        _rig.Free = 1L << 40;
        _rig.Bay.PlaceSpaces["hdd0:+OPL"] = new(64L << 30, 0, 8192, true, 0);
        var there = await RestoreAsync(plan, 1);
        Assert.Equal("There isn't room in +OPL", there.News.Headline);

        // A big file could go without this PC's copy, which this question didn't offer.
        _rig.Bay.PlaceSpaces["hdd0:+OPL"] = new(64L << 30, 4L << 30, 8192, true, 0);
        _rig.Bay.PathFiles.Remove(Disk + Name);
        _rig.PutSize(Disk + Name, 2L << 30);
        _rig.Free = 100;
        var big = await RestoreAsync((await OfAsync(Disk))!, 1);
        Assert.Equal((CardNewsKind.Error, "Nothing was restored"), (big.News.Kind, big.News.Headline));
        Assert.StartsWith("There isn't room on this PC's drive ", big.News.Detail, StringComparison.Ordinal);
        Assert.Contains("Nothing was restored.", there.News.Detail, StringComparison.Ordinal);
        Assert.Equal(0, Sent());
    }

    // This PC can't keep a copy of 4 GiB or more: the question says so, and the version goes without one.
    [Fact]
    public async Task AFileOf4GigabytesIsReplacedWithoutACopy()
    {
        var versions = await ThreeAsync(Disk);
        _rig.Bay.PathFiles.Remove(Disk + Name);
        _rig.PutSize(Disk + Name, 5L << 30);
        _rig.Bay.PlaceSpaces["hdd0:+OPL"] = new(64L << 30, 40L << 30, 8192, true, 0);

        var plan = (await OfAsync(Disk))!;

        Assert.Equal(CardQuestionKind.Warn, plan.Question!.Kind);
        Assert.StartsWith(
            "The one there now is kept too, but only on the PS2. It takes the place of the older BOOT.ELF.bak. This PC can't keep a copy of the old BOOT.ELF, as it is 4 GB or more.",
            plan.Question.Body, StringComparison.Ordinal);
        Assert.Equal(CardNewsKind.Ok, (await RestoreAsync(plan)).News.Kind);
        Assert.Equal(versions[1], OnPs2(Disk + Name));
        Assert.True(IsKeptHere(versions[1]));
    }

    [Fact]
    public async Task ASettingsFileThatWouldTakeTheLastWayStays()
    {
        _rig.Put("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf");
        const string Item = "Loadout Bay|hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf";
        const string Cnf = "FREEHDB.CNF";
        var root = FreeHdBootCnf[..^Cnf.Length];
        Put(FreeHdBootCnf, Latin1(MenuText("A game|hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF")));
        var file = Path.Combine(_pc, Cnf);
        File.WriteAllBytes(file, Latin1(MenuText(Item)));
        var read = await _rig.ReadAsync(PlaceOf(root), "FMCB");
        var items = new PcItems([new PcItem(-1, file, Cnf, false, new FileInfo(file).Length, null)], []);
        var send = await Runner.PlanCopyToPs2Async(read, items, Context, new Hears(_told), CancellationToken.None).WaitAsync(Limit);
        Assert.Equal(CardNewsKind.Ok, (await Runner.SendAsync(send, FileAnswer.Yes, new Hears(_told), CancellationToken.None).WaitAsync(Limit)).News.Kind);
        var key = _setup.Info.ConsoleKey;
        _setup = _rig.Bay.Holding(Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, MenuText(Item))) with { Apps = [BayInApps()] });
        _setup = _setup with { Info = _setup.Info with { ConsoleKey = key } };

        var result = await RestoreAsync((await OfAsync(root, Cnf, "FMCB"))!);

        Assert.Equal((CardNewsKind.Error, "Nothing was restored", FilesTexts.LastWay), Said(result));
        Assert.Equal(0, Sent());
    }

    // A launcher that starts it since the question, on a card too: the question comes again, with the version picked.
    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    [InlineData(Card)]
    public async Task AFileThatAsksOnlyNowIsAskedAboutAgain(string root)
    {
        var versions = await ThreeAsync(root);
        var plan = (await OfAsync(root))!;
        const string Launcher = "The PS2's start-up menu starts this file.";
        _rig.Bay.Verdicts = path => path == root + Name ? new(BayPathClass.Confirm, Launcher) : new(BayPathClass.Free, string.Empty);
        _rig.Bay.Guard = (path, confirmed) => path == root + Name && !confirmed ? (BayWire.StatusCancelled, Launcher) : (0, string.Empty);
        _rig.Bay.Cards[0]?.Places = path => path == Name ? (BayPathClass.Confirm, Launcher) : (BayPathClass.Free, string.Empty);
        var (log, option) = (_rig.Log.Recent.Count, plan.Versions.Count - 1);

        var first = await RestoreAsync(plan, option);

        Assert.Equal((CardNewsKind.Warn, "Nothing was restored", Launcher), Said(first));
        Assert.Equal((0, log), (Sent(), _rig.Log.Recent.Count));
        Assert.Empty(Open);
        var again = first.AgainVersion!;
        Assert.Equal((CardQuestionKind.Warn, true, option), (again.Question!.Kind, again.Question.CancelIsDefault, again.Question.Picker!.Selected));
        Assert.StartsWith(Launcher + " The one there now is kept", again.Question.Body, StringComparison.Ordinal);
        Assert.Equal(again.Question.Body, again.Question.Show!(new FileAnswer(option, 0, string.Empty)).Body);
        Assert.Equal(CardNewsKind.Ok, (await RestoreAsync(again, option)).News.Kind);
        Assert.Equal(versions[0], OnPs2(root + Name));

        plan = (await OfAsync(root))!;
        _rig.Bay.Verdicts = _ => new(BayPathClass.Never, "Loadout Bay keeps itself here.");
        _rig.Bay.Cards[0]?.Places = _ => (BayPathClass.Never, "Loadout Bay keeps itself here.");
        var never = await RestoreAsync(plan, 1);
        Assert.Equal("Loadout Bay keeps itself here.", never.News.Detail);
        Assert.Null(never.AgainVersion);
        Assert.Equal(0, Sent());
    }

    // ---- Cut short ----

    // Wherever the PS2 goes off or a Cancel comes, every version is whole on the PS2 or on this PC, and the news say nothing
    // that isn't so.
    [Theory]
    [InlineData(Disk, false)]
    [InlineData(Stick, false)]
    [InlineData(Card, false)]
    [InlineData(Disk, true)]
    [InlineData(Stick, true)]
    [InlineData(Card, true)]
    public async Task NoVersionIsLostWhereverItStops(string root, bool cancels)
    {
        for (var at = 1; ; at++)
        {
            Assert.InRange(at, 1, 80);
            using var test = new FileVersionsTests();
            var versions = await test.ThreeAsync(root);

            // The .bak is the only place of its version.
            foreach (var file in test.KeptHere())
            {
                File.Delete(file);
            }

            var plan = (await test.OfAsync(root))!;
            using var cancel = new CancellationTokenSource();
            var seen = 0;
            if (cancels)
            {
                test._rig.Bay.BeforePathRequest = (_, _) =>
                {
                    if (++seen == at)
                    {
                        cancel.Cancel();
                    }
                };
            }
            else
            {
                test._rig.Bay.CutAfterSteps(at);
            }

            var result = await test.RestoreAsync(plan, 0, cancel.Token);
            test._rig.Bay.BeforePathRequest = null;

            var where = root + " at " + at + ": " + result.News.Headline + " / " + result.News.Detail;
            foreach (var version in new[] { versions[1], versions[2] })
            {
                Assert.True(
                    test.IsKeptHere(version) || new[] { Name, Name + ".bak" }.Any(name => test.OnPs2(root + name) is { } bytes && bytes.AsSpan().SequenceEqual(version)), where);
            }

            var current = test.OnPs2(root + Name);
            Assert.True(result.News.Kind != CardNewsKind.Ok || current!.AsSpan().SequenceEqual(versions[1]), where);
            Assert.True(!result.News.Detail.Contains("as it was", StringComparison.Ordinal) || current!.AsSpan().SequenceEqual(versions[2]), where);
            Assert.True(test.Open.Count == 1 || current is not null, where);
            Assert.DoesNotContain("copied", result.News.Headline + result.News.Detail, StringComparison.Ordinal);
            Assert.DoesNotContain(test.KeptHere(), file => file.EndsWith(BackupFiles.Partial, StringComparison.Ordinal));
            if (cancels ? seen < at : !test._rig.Bay.WasCut)
            {
                Assert.Equal(CardNewsKind.Ok, result.News.Kind);
                Assert.True(at > 3);
                return;
            }
        }
    }

    private sealed class Hears(List<CardNews> told) : IProgress<CardNews>
    {
        public void Report(CardNews value)
        {
            lock (told)
            {
                told.Add(value);
            }
        }
    }
}
