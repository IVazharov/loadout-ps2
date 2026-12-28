using System.Security.Cryptography;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Setup;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>A copy to the PS2 as it is sent (<see cref="FilesRunner.SendAsync"/>), against a PS2 that can be cut off at every step.</summary>
public sealed class FilesSendTests : IDisposable
{
    private const int Chunk = BayWire.FileChunkMaxBytes;
    private const string BayItem = "hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf";
    private const string OplItem = "hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF";
    private const string Changed = " changed since Loadout read it";
    private const string Lost = "The copy stopped: the connection to Loadout Bay was lost";

    // A run that waits for ever fails instead.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    private readonly CopyRig _rig = new();
    private readonly string _pc;
    private readonly List<PcItem> _items = [];
    private readonly List<CardNews> _told = [];
    private SetupSnapshot _setup;
    private Func<string, Stream>? _open;
    private Func<FileCopy, bool>? _whole;
    private PcCopies? _copies;

    public FilesSendTests()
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

    private string? Key => _setup.Info.ConsoleKey;

    // A file on this PC, to be copied.
    private byte[] Add(string name, int size = 10, int seed = 100, int parent = -1) => Add(name, Made(size, seed), parent);

    private byte[] Add(string name, byte[] bytes, int parent = -1)
    {
        var path = Path.Combine(parent < 0 ? _pc : _items[parent].Path, name);
        File.WriteAllBytes(path, bytes);
        _items.Add(new PcItem(parent, path, name, false, bytes.Length, File.GetLastWriteTimeUtc(path)));
        return bytes;
    }

    private int AddFolder(string name, int parent = -1)
    {
        var path = Directory.CreateDirectory(Path.Combine(parent < 0 ? _pc : _items[parent].Path, name)).FullName;
        _items.Add(new PcItem(parent, path, name, true, 0, null));
        return _items.Count - 1;
    }

    private string OnPc(string name) => Path.Combine(_pc, name);

    private FilesRunner Runner => _open is null && _whole is null && _copies is null
        ? _rig.Runner
        : new(_rig.Turn, _rig.ConnectAsync, _copies ?? _rig.Copies, _rig.Records, _rig.Time, FilesLimits.Default, _ => { }, _ => true, _rig.Log, _rig.Clock)
        {
            FreeBytes = _ => _rig.Free,
            OpenSource = _open ?? File.OpenRead,
            StillWhole = _whole ?? PcCopies.StillWhole,
        };

    private async Task<CopyToPs2Plan> PlanAsync(Place place, string inner = "")
    {
        var plan = await Runner.PlanCopyToPs2Async(
            await _rig.ReadAsync(place, inner), new PcItems([.. _items], []), new FilesContext(_setup, null, null), new Hears(_told), CancellationToken.None)
            .WaitAsync(Limit);
        Assert.Null(plan.Refusal);
        return plan;
    }

    private Task<FilesResult> SendAsync(CopyToPs2Plan plan, OnPs2Already? already = null, CancellationToken ct = default)
    {
        _told.Clear();
        _rig.Bay.PathRequests.Clear();
        _rig.Bay.Commands.Clear();
        var answer = plan.Question is null ? null
            : new FileAnswer(already is { } wanted ? plan.Answers.ToList().IndexOf(wanted) : 0, 0, string.Empty);
        return Runner.SendAsync(plan, answer, new Hears(_told), ct).WaitAsync(Limit, CancellationToken.None);
    }

    private async Task<FilesResult> SendAsync(Place place, string inner = "") => await SendAsync(await PlanAsync(place, inner));

    private static (CardNewsKind, string, string) Said(FilesResult result) => (result.News.Kind, result.News.Headline, result.News.Detail);

    // The records of changes whose end wasn't seen.
    private IReadOnlyList<FilesRecord> Open => [.. _rig.Store.Changes(Key!)];

    private string[] KeptHere() => Directory.Exists(_rig.Kept) ? Directory.GetFiles(_rig.Kept, "*", SearchOption.AllDirectories) : [];

    private bool IsKeptHere(byte[] bytes) =>
        KeptHere().Any(file => !file.EndsWith(BackupFiles.Partial, StringComparison.Ordinal) && Same(File.ReadAllBytes(file), bytes));

    private static bool Same(byte[]? one, byte[]? other) => one is not null && other is not null && one.AsSpan().SequenceEqual(other);

    private byte[]? OnPs2(string path) => path.StartsWith("mc0:/", StringComparison.Ordinal)
        ? _rig.Bay.Cards[0]!.File(path[5..])
        : _rig.Bay.PathFiles.GetValueOrDefault(path);

    private void Put(string path, byte[] bytes)
    {
        if (path.StartsWith("mc0:/", StringComparison.Ordinal))
        {
            _rig.Bay.Cards[0]!.WithFile(path[5..], bytes, new DateTime(2024, 3, 2, 1, 0, 0, DateTimeKind.Utc));
        }
        else
        {
            _rig.Folder(path[..path.LastIndexOf('/')]);
            _rig.Bay.PathFiles[path] = bytes;
        }
    }

    private static byte[] Made(int size, int seed)
    {
        var bytes = new byte[size];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    private static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    // The changes asked of the PS2, but for the delete of an unfinished copy.
    private (uint Command, string Path, uint Flags)[] Changes() =>
        [.. _rig.Bay.PathRequests.Where(request =>
            request.Command is BayWire.CommandPathWrite or BayWire.CommandPathCommit or BayWire.CommandPathMkdir or BayWire.CommandPathRename
            || (request.Command == BayWire.CommandPathDelete && !request.Path.EndsWith(".part", StringComparison.Ordinal)))];

    private static bool Is(string path, string name) => path.EndsWith("/" + name, StringComparison.Ordinal);

    private static Place PlaceOf(string root) => Place.Of(root)!.Value.Place;

    // OPL's partition, the stick, or a card put in slot 1, by its root.
    private void Ready(string root)
    {
        if (root == "mc0:/")
        {
            _rig.Bay.Cards[0] = new FakeCard();
        }
    }

    // ---- What is sent ----

    [Theory]
    [InlineData("hdd0:+OPL/")]
    [InlineData("mass0:/")]
    [InlineData("mc0:/")]
    public async Task NewFilesAndFoldersArriveWholeAndNoRecordStays(string root)
    {
        Ready(root);
        var big = Add("big.bin", (2 * Chunk) + 7, 1);
        Add("none.bin", 0);
        var cfg = AddFolder("CFG");
        var inside = Add("a.cfg", 20, 2, cfg);
        AddFolder("empty");
        var plan = await PlanAsync(PlaceOf(root));
        var records = new List<FilesRecord>();
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathCommit)
            {
                records.Add(Assert.Single(Open));
            }
        };

        var result = await SendAsync(plan);

        Assert.Equal(big, OnPs2(root + "big.bin"));
        Assert.Equal([], OnPs2(root + "none.bin")!);
        Assert.Equal(inside, OnPs2(root + "CFG/a.cfg"));
        Assert.Contains(_rig.Bay.PathRequests, request => request.Command == BayWire.CommandPathMkdir && request.Path == root + "empty");
        Assert.Equal((CardNewsKind.Ok, "Copied 4 items to " + PlaceOf(root).InWords, string.Empty), Said(result));
        Assert.All(records, record => Assert.Equal((FilesChange.Write, null, null, null), (record.Change, record.Batch, record.OldSize, record.OldSha256)));
        Assert.Equal(3, records.Count);
        Assert.Empty(Open);
        Assert.Empty(KeptHere());
        Assert.True(result.ReadAgain);
    }

    [Fact]
    public async Task TheNewsNamesOneItemAndItsFolder()
    {
        _rig.Folder("hdd0:+OPL/APPS");
        Add("BOOT.ELF");

        var result = await SendAsync(CopyRig.Opl, "APPS");

        Assert.Equal((CardNewsKind.Ok, "Copied BOOT.ELF to APPS in +OPL", string.Empty), Said(result));
        Assert.Equal("BOOT.ELF", result.Select);
        Assert.True(result.ReadAgain);
        Assert.Equal("Copying BOOT.ELF to APPS in +OPL", _told[0].Headline);
        Assert.Equal("0 of 1 file · less than a minute", _told[0].Detail);
        Assert.Equal("Copying files", _told[0].RailLine);
    }

    [Theory]
    [InlineData("hdd0:+OPL/")]
    [InlineData("mass0:/")]
    [InlineData("mc0:/")]
    public async Task TheOldFileIsWholeOnThisPcAndTheRecordOpenBeforeTheFirstByte(string root)
    {
        Ready(root);
        var old = Made(Chunk + 5, 7);
        Put(root + "BOOT.ELF", old);
        var sent = Add("BOOT.ELF", (2 * Chunk) + 3, 8);
        var plan = await PlanAsync(PlaceOf(root));
        var seen = 0;
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command is BayWire.CommandPathWrite or BayWire.CommandPathCommit)
            {
                seen++;
                Assert.True(IsKeptHere(old));
                var record = Assert.Single(Open);
                Assert.Equal(
                    (FilesChange.Replace, root + "BOOT.ELF", (long?)old.Length, Sha(old), (long?)sent.Length),
                    (record.Change, record.Ps2Path, record.OldSize, record.OldSha256, record.NewSize));
                Assert.Equal(root == "mc0:/" ? Sha(sent) : null, record.NewSha256);
                Assert.Equal(root == "mass0:/" ? plan.Into.Mark : PlaceMark.None, record.Mark);
                Assert.NotNull(record.Batch);
            }
        };

        var result = await SendAsync(plan);

        Assert.InRange(seen, 4, 5);
        Assert.Equal(sent, OnPs2(root + "BOOT.ELF"));
        Assert.Equal(old, OnPs2(root + "BOOT.ELF.bak"));
        Assert.Empty(Open);
        Assert.Equal((CardNewsKind.Ok, "The old one is kept: Restore… brings it back."), (result.News.Kind, result.News.Detail));
        Assert.StartsWith(Path.Combine(_rig.Kept, "Replaced"), Assert.Single(KeptHere()), StringComparison.Ordinal);
        Assert.Equal(old, File.ReadAllBytes(Assert.Single(_rig.Copies.Versions(root + "BOOT.ELF", Key, plan.Into.Mark)).File));
    }

    [Fact]
    public async Task EachFilesRecordClosesBeforeTheNextOnesOpensAndAllCopiesShareABatch()
    {
        foreach (var name in new[] { "a.bin", "b.bin", "c.bin" })
        {
            Put("hdd0:+OPL/" + name, Made(10, name[0]));
            Add(name);
        }

        var plan = await PlanAsync(CopyRig.Opl);
        var batches = new HashSet<string?>();
        _rig.Bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathCommit)
            {
                var record = Assert.Single(Open);
                Assert.Equal(path, record.Ps2Path);
                batches.Add(record.Batch);
            }
        };

        var result = await SendAsync(plan);

        Assert.NotNull(Assert.Single(batches));
        Assert.Equal(3, KeptHere().Length);
        Assert.All(KeptHere(), file => Assert.Equal(_rig.Bay.PathClock, File.GetLastWriteTimeUtc(file)));
        Assert.Equal("a.bin", result.Select);
        Assert.Equal((CardNewsKind.Ok, "Copied 3 items to +OPL", "The 3 old ones are kept: Restore… brings one back."), Said(result));
    }

    [Theory]
    [InlineData("hdd0:+OPL/")]
    [InlineData("mass0:/")]
    public async Task OnlyWhatTheQuestionAskedAboutGoesConfirmed(string root)
    {
        static bool Asks(string path) => path.EndsWith("ask.elf", StringComparison.Ordinal) || path.TrimEnd('/').EndsWith("/ASK", StringComparison.Ordinal);
        _rig.Bay.Verdicts = path => Asks(path) ? new(BayPathClass.Confirm, "The PS2's start-up menu starts this file.") : new(BayPathClass.Free, string.Empty);
        Add("ask.elf");
        Add("plain.bin");
        Put(root + "old.bin", Made(10, 3));
        Add("old.bin");
        Add("inside.bin", 10, 1, AddFolder("ASK"));
        AddFolder("PLAIN");

        await SendAsync(PlaceOf(root));

        Assert.Equal(10, Changes().Length);
        Assert.All(Changes(), change => Assert.Equal(Asks(change.Path) ? BayWire.PathFlagConfirmed : 0, change.Flags));
    }

    [Fact]
    public async Task EverythingOnACardGoesConfirmed()
    {
        Ready("mc0:/");
        Add("a.bin", 10, 1, AddFolder("MINE"));

        await SendAsync(Place.Card(0));

        Assert.Equal(3, Changes().Length);
        Assert.All(Changes(), change => Assert.Equal(BayWire.PathFlagConfirmed, change.Flags));
    }

    // The PS2 judges a file otherwise than the question had it: it is never sent with a yes nobody gave.
    [Theory]
    [InlineData(BayWire.StatusCancelled, "Loadout Bay changes b.bin only after a yes. The PS2's start-up menu starts this file.")]
    [InlineData(BayWire.StatusAccessDenied, "Loadout Bay never changes b.bin. The PS2's start-up menu starts this file.")]
    public async Task AFileThatAsksOnlyNowIsNotSentAndTheOthersAre(int status, string reason)
    {
        Put("hdd0:+OPL/b.bin", Made(10, 3));
        Add("a.bin");
        Add("b.bin");
        Add("c.bin");
        var plan = await PlanAsync(CopyRig.Opl);
        _rig.Bay.Guard = (path, _) => Is(path, "b.bin") ? (status, "The PS2's start-up menu starts this file.") : (0, string.Empty);

        var result = await SendAsync(plan);

        Assert.Equal((CardNewsKind.Error, "Loadout Bay couldn't copy b.bin", reason + " The other files were copied."), Said(result));
        Assert.Equal(Made(10, 3), OnPs2("hdd0:+OPL/b.bin"));
        Assert.NotNull(OnPs2("hdd0:+OPL/c.bin"));
        Assert.All(Changes(), change => Assert.Equal(0u, change.Flags));
        Assert.Empty(Open);
        Assert.True(result.ReadAgain);
    }

    // ---- The answer ----

    [Fact]
    public async Task ItNeedsTheAnswerAndGivesARefusalBack()
    {
        Put("hdd0:+OPL/a.bin", Made(10, 3));
        Add("a.bin");
        var plan = await PlanAsync(CopyRig.Opl);
        await Assert.ThrowsAsync<ArgumentNullException>(() => Runner.SendAsync(plan, null, new Hears(_told), CancellationToken.None));

        var refusal = new FilesResult(new CardNews(CardNewsKind.Error, "No", "room"));
        var connections = _rig.Connections;
        Assert.Same(refusal, await SendAsync(plan with { Refusal = refusal }));
        Assert.Equal(connections, _rig.Connections);
    }

    [Fact]
    public async Task SkippedFilesStayAndNothingLeftToSendSaysSo()
    {
        var old = Made(10, 3);
        Put("hdd0:+OPL/a.bin", old);
        Add("a.bin");
        var plan = await PlanAsync(CopyRig.Opl);
        var connections = _rig.Connections;
        Assert.Equal((CardNewsKind.Info, "Nothing was copied", "The file is in +OPL already."), Said(await SendAsync(plan, OnPs2Already.Skip)));
        Assert.Equal(connections, _rig.Connections);

        Add("b.bin");
        var result = await SendAsync(await PlanAsync(CopyRig.Opl), OnPs2Already.Skip);

        Assert.Equal((CardNewsKind.Ok, "Copied 1 file to +OPL", "1 file that was there already was skipped."), Said(result));

        // With one skipped, "the other" would be both.
        _rig.Bay.PathFiles.Remove("hdd0:+OPL/b.bin");
        Add("no.bin");
        _rig.Bay.Verdicts = path => Is(path, "no.bin") ? new(BayPathClass.Never, "No.") : new(BayPathClass.Free, string.Empty);
        Assert.Equal(
            (CardNewsKind.Warn, "Copied 1 of 3 files to +OPL", "1 file can't go there, as the question said. 1 file that was there already was skipped."),
            Said(await SendAsync(await PlanAsync(CopyRig.Opl), OnPs2Already.Skip)));
        Assert.Equal(old, OnPs2("hdd0:+OPL/a.bin"));
        Assert.Empty(KeptHere());
    }

    [Fact]
    public async Task AnEmptyFolderThatIsThereIsSaidToBe()
    {
        _rig.Folder("hdd0:+OPL/CFG");
        AddFolder("CFG");

        Assert.Equal((CardNewsKind.Info, "Nothing was copied", "CFG is in +OPL already, and there's nothing in it to copy."), Said(await SendAsync(CopyRig.Opl)));
    }

    [Fact]
    public async Task WithoutACopyOnThisPcOnlyWhereItWasChosenOrCannotBe()
    {
        _rig.PutSize("hdd0:+OPL/huge.bin", 1L << 32);
        _rig.PutSize("hdd0:+OPL/big.bin", 1L << 30);
        Add("huge.bin");
        Add("big.bin");
        var plan = await PlanAsync(CopyRig.Opl);
        var records = new List<FilesRecord>();
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathCommit)
            {
                records.AddRange(Open);
            }
        };

        var result = await SendAsync(plan, OnPs2Already.ReplaceOnly);

        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        Assert.Equal(
            [(FilesChange.Replace, null, uint.MaxValue), (FilesChange.Replace, null, 1L << 30)],
            records.Select(record => (record.Change, record.Batch, record.OldSize!.Value)));
        Assert.Empty(KeptHere());
        Assert.DoesNotContain(_rig.Bay.PathRequests, request => request.Command == BayWire.CommandPathRead);
    }

    [Theory]
    [InlineData("hdd0:+OPL/")]
    [InlineData("mass0:/")]
    public async Task AnOldFileOf4GbGoesWithoutACopyBesideOneThatHasOne(string root)
    {
        var old = Made(10, 3);
        _rig.PutSize(root + "huge.bin", 1L << 32);
        Put(root + "small.bin", old);
        Add("huge.bin");
        Add("small.bin");

        await SendAsync(PlaceOf(root));

        Assert.Equal(old, File.ReadAllBytes(Assert.Single(KeptHere())));
        Assert.Equal(10, OnPs2(root + "huge.bin")!.Length);
    }

    // ---- It isn't what the question knew any more ----

    [Theory]
    [InlineData("size")]
    [InlineData("new")]
    [InlineData("nested")]
    [InlineData("gone")]
    [InlineData("folder gone")]
    [InlineData("date")]
    public async Task WhatChangedSinceTheQuestionStopsItAll(string change)
    {
        Put("hdd0:+OPL/a.bin", Made(10, 3));
        Put("hdd0:+OPL/CFG/deep/x.cfg", Made(10, 4));
        AddFolder("NEW");
        Add("a.bin");
        Add("x.cfg", 10, 5, AddFolder("deep", AddFolder("CFG")));
        var plan = await PlanAsync(CopyRig.Opl);
        switch (change)
        {
            case "size":
                Put("hdd0:+OPL/a.bin", Made(11, 3));
                break;
            case "new":
                Put("hdd0:+OPL/other.bin", Made(11, 3));
                break;
            case "nested":
                Put("hdd0:+OPL/CFG/deep/y.cfg", Made(11, 3));
                break;
            case "gone":
                _rig.Bay.PathFiles.Remove("hdd0:+OPL/a.bin");
                break;
            case "folder gone":
                _rig.Bay.PathFiles.Remove("hdd0:+OPL/CFG/deep/x.cfg");
                _rig.Bay.PathFolders.Remove("hdd0:+OPL/CFG/deep");
                break;
            default:
                _rig.Bay.PathClock = _rig.Bay.PathClock.AddDays(1);
                break;
        }

        var result = await SendAsync(plan);

        Assert.Equal((CardNewsKind.Warn, "+OPL" + Changed, "Nothing was copied. Check the files and try again."), Said(result));
        Assert.Empty(Changes());
        Assert.Empty(KeptHere());
        Assert.True(result.ReadAgain);
    }

    [Fact]
    public async Task TheFolderCopiedToIsGone()
    {
        _rig.Folder("hdd0:+OPL/APPS");
        Add("a.bin");
        var plan = await PlanAsync(CopyRig.Opl, "APPS");
        _rig.Bay.PathFolders.Remove("hdd0:+OPL/APPS");

        Assert.Equal((CardNewsKind.Warn, "+OPL" + Changed, "Nothing was copied. Check the files and try again."), Said(await SendAsync(plan)));
        Assert.Empty(Changes());
    }

    [Fact]
    public async Task AnotherStickOrCardSinceTheQuestionGetsNothing()
    {
        Add("a.bin");
        var plan = await PlanAsync(Place.Stick);
        _rig.PutIn(CopyRig.AnotherStick);
        Assert.Equal(
            (CardNewsKind.Warn, "The USB stick in the PS2" + Changed, "Nothing was copied. Check the files and try again."), Said(await SendAsync(plan)));
        Assert.Empty(Changes());

        _rig.Bay.Cards[0] = new FakeCard().WithFile("b.bin", [1, 2, 3], new DateTime(2004, 3, 2, 1, 0, 0, DateTimeKind.Utc));
        plan = await PlanAsync(Place.Card(0));
        _rig.Bay.Cards[0] = new FakeCard().WithFile("b.bin", [1, 2, 3], new DateTime(2005, 3, 2, 1, 0, 0, DateTimeKind.Utc));
        Assert.Equal((CardNewsKind.Warn, "Memory card 1" + Changed, "Nothing was copied. Check the files and try again."), Said(await SendAsync(plan)));
        Assert.Empty(Changes());
    }

    [Fact]
    public async Task AnotherPs2AtTheAddressGetsNothing()
    {
        Add("a.bin");
        var plan = await PlanAsync(CopyRig.Opl);
        _rig.Bay.ConsoleInfo = _rig.Bay.ConsoleInfo.Replace("0123456789ABCDEF", "0123456789ABCDE0", StringComparison.Ordinal);

        Assert.Equal(
            (CardNewsKind.Warn, "Another PS2 answers at 127.0.0.1 now", "Nothing was copied. Connect again to see its files."), Said(await SendAsync(plan)));
        Assert.Empty(Changes());
    }

    // Row 16: a listing that ends in an error is never a folder's end.
    [Theory]
    [InlineData("mass0:/")]
    [InlineData("hdd0:+OPL/")]
    public async Task AListingThatFailsPartWayReplacesNothing(string root)
    {
        Put(root + "a.bin", Made(10, 3));
        Put(root + "CFG/x.cfg", Made(10, 4));
        Add("a.bin");
        Add("x.cfg", 10, 5, AddFolder("CFG"));
        var plan = await PlanAsync(PlaceOf(root));
        foreach (var after in new[] { 1, 2 })
        {
            _rig.Bay.FailListingAfter(after);

            var result = await SendAsync(plan);

            // It said something else once in many runs, so all of it is told then.
            Assert.True(
                result.News.Kind == CardNewsKind.Error && result.News.Headline.StartsWith("Loadout Bay couldn't read what's in ", StringComparison.Ordinal)
                    && result.News.Detail.EndsWith("Nothing was copied.", StringComparison.Ordinal),
                after + ": " + result.News);
            Assert.Empty(Changes());
            Assert.Empty(KeptHere());
        }
    }

    // A path of 252 to 255 bytes on the stick: no request can name its .bak, which Loadout Bay keeps all the same, so it isn't
    // looked at. The file is replaced, its old one kept here and as its .bak, and the files after it are sent.
    [Theory]
    [InlineData(251)]
    [InlineData(252)]
    [InlineData(255)]
    public async Task AReplaceWhosePathLeavesNoRoomForABakIsSent(int length)
    {
        var (path, parent) = ("mass0:", -1);
        foreach (var letters in (int[])[40, 40, 40, 40, 40, length - 6 - (5 * 41) - 1 - 6])
        {
            var name = new string('d', letters);
            path += "/" + name;
            parent = AddFolder(name, parent);
            _rig.Folder(path);
        }

        path += "/b.bin";
        Assert.Equal(length, path.Length);
        var old = Made(10, 3);
        Put(path, old);
        var sent = Add("b.bin", 3 * Chunk, 5, parent);
        var after = Add("z.bin");

        var result = await SendAsync(await PlanAsync(Place.Stick));

        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        Assert.Equal(sent, OnPs2(path));
        Assert.Equal(old, OnPs2(path + ".bak"));
        Assert.Equal(after, OnPs2("mass0:/z.bin"));
        Assert.True(IsKeptHere(old));
        Assert.Empty(Open);
    }

    // A look at a name that fails says nothing of the name: never "not there", so nothing is written.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALookThatFailsIsNeverTakenForNotThere(bool lost)
    {
        _rig.Folder("mass0:/CFG");
        Add("b.bin", 3 * Chunk, 5);
        var plan = await PlanAsync(Place.Stick);
        var looks = 0;
        _rig.Bay.PathTreeStatus = path =>
        {
            looks += path == "mass0:/b.bin" ? 1 : 0;
            return path != "mass0:/b.bin" ? 0 : lost ? BayWire.StatusNoDevice : BayWire.StatusIo;
        };

        var result = await SendAsync(plan);

        Assert.True(looks > 0);
        Assert.NotEqual(CardNewsKind.Ok, result.News.Kind);
        Assert.Null(OnPs2("mass0:/b.bin"));
        Assert.DoesNotContain(_rig.Bay.PathRequests, request => request.Command is BayWire.CommandPathWrite or BayWire.CommandPathCommit);
        Assert.Empty(Open);
    }

    // The same stick can be taken out, changed on a PC and put back while Loadout waits for a file of this PC: its mark tells
    // nothing, so the name itself is looked at, before the record and before the commit.
    [Theory]
    [InlineData("open", "CFG/b.bin", "new")]
    [InlineData("first", "CFG/b.bin", "new")]
    [InlineData("middle", "CFG/b.bin", "new")]
    [InlineData("open", "b.bin", "new")]
    [InlineData("first", "b.bin", "new")]
    [InlineData("middle", "b.bin", "new")]
    [InlineData("first", "b.bin", "folder")]
    [InlineData("old one here", "b.bin", "size")]
    [InlineData("middle", "b.bin", "size")]
    [InlineData("old one here", "b.bin", "gone")]
    [InlineData("middle", "b.bin", "bak")]
    [InlineData("middle", "b.bin", "bak size")]
    public async Task WhatCameOnTheSameStickMeanwhileIsNeverReplaced(string when, string at, string what)
    {
        var path = "mass0:/" + at;
        _rig.Folder("mass0:/CFG");
        if (what is not ("new" or "folder"))
        {
            Put(path, Made(10, 3));
        }

        if (what == "bak size")
        {
            Put(path + ".bak", Made(9, 4));
        }

        Add("a.bin");
        var bytes = Add("b.bin", 3 * Chunk, 5, at == "b.bin" ? -1 : AddFolder("CFG"));
        var plan = await PlanAsync(Place.Stick);
        var (theirs, bak) = (Made(77, 6), Made(78, 7));
        _open = file =>
        {
            if (!file.EndsWith("b.bin", StringComparison.Ordinal))
            {
                return File.OpenRead(file);
            }

            if (when == "open")
            {
                Changes();
            }

            return new Slow(bytes, when == "middle" ? 2 * Chunk : 0, () =>
            {
                if (when is "first" or "middle")
                {
                    Changes();
                }
            });
        };
        _whole = copy =>
        {
            if (when == "old one here")
            {
                Changes();
            }

            return PcCopies.StillWhole(copy);
        };

        void Changes()
        {
            switch (what)
            {
                case "new":
                    Put(path, theirs);
                    Put(path + ".bak", bak);
                    break;
                case "folder":
                    _rig.Folder(path);
                    break;
                case "size":
                    Put(path, theirs);
                    break;
                case "gone":
                    _rig.Bay.PathFiles.Remove(path);
                    break;
                default:
                    Put(path + ".bak", bak);
                    break;
            }
        }

        var result = await SendAsync(plan);

        Assert.Equal(
            (CardNewsKind.Warn, "The USB stick in the PS2" + Changed, "1 of 2 files were copied. Check the files and try again."), Said(result));
        Assert.True(result.ReadAgain);
        Assert.Equal(what is "new" or "size" ? theirs : what is "gone" or "folder" ? null : Made(10, 3), OnPs2(path));
        Assert.Equal(what is "new" or "bak" or "bak size" ? bak : null, OnPs2(path + ".bak"));
        Assert.Null(OnPs2(path + ".part"));
        Assert.DoesNotContain(
            _rig.Bay.PathRequests, request => request.Path == path && (request.Command == BayWire.CommandPathCommit || (request.Command == BayWire.CommandPathWrite && when != "middle")));
        Assert.Empty(Open);
    }

    // Each folder is listed again before its own first file, wherever it is.
    [Theory]
    [InlineData("hdd0:+OPL/")]
    [InlineData("mc0:/")]
    public async Task AFolderThatChangedBeforeItsFirstFileEndsTheCopy(string root)
    {
        Ready(root);
        _rig.Bay.Cards[0]?.WithFolder("CFG");
        Put(root + "CFG/x.cfg", Made(5, 1));
        Add("a.bin");
        var bytes = Add("b.bin", 10, 5, AddFolder("CFG"));
        var plan = await PlanAsync(PlaceOf(root));
        var theirs = Made(77, 6);
        _open = file =>
        {
            if (!file.EndsWith("b.bin", StringComparison.Ordinal))
            {
                return File.OpenRead(file);
            }

            Put(root + "CFG/b.bin", theirs);
            return new MemoryStream(bytes);
        };

        var result = await SendAsync(plan);

        Assert.Equal(
            (CardNewsKind.Warn, (root == "mc0:/" ? "Memory card 1" : "+OPL") + Changed, "1 of 2 files were copied. Check the files and try again."), Said(result));
        Assert.Equal(theirs, OnPs2(root + "CFG/b.bin"));
        Assert.Empty(Open);
    }

    // A listing of a folder of thousands takes a minute on the stick: no file costs one.
    [Fact]
    public async Task ABigFolderOfTheStickIsListedOnceHoweverManyFilesGoIntoIt()
    {
        for (var i = 0; i < 60; i++)
        {
            Put("mass0:/" + i + ".dat", [1]);
        }

        for (var i = 0; i < 5; i++)
        {
            Add("new" + i + ".bin");
        }

        var plan = await PlanAsync(Place.Stick);

        var result = await SendAsync(plan);

        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        Assert.Single(_rig.Bay.PathRequests, request => request.Command == BayWire.CommandPathBrowse);
        // Its own name and its .part's before the first byte, and its own once more before the commit.
        Assert.Equal(15, _rig.Bay.PathRequests.Count(request => request.Command == BayWire.CommandPathTree));
        Assert.Equal(10, _rig.Bay.Commands.Count(command => command == BayWire.CommandPlaceSpace));
    }

    // And another stick is told there too.
    [Fact]
    public async Task AnotherStickIsToldWhereItsFoldersAreBig()
    {
        for (var i = 0; i < 60; i++)
        {
            Put("mass0:/" + i + ".dat", [1]);
        }

        Add("a.bin");
        Add("b.bin");
        var plan = await PlanAsync(Place.Stick);
        _open = file =>
        {
            if (file.EndsWith("b.bin", StringComparison.Ordinal))
            {
                _rig.PutIn(CopyRig.AnotherStick);
            }

            return File.OpenRead(file);
        };

        var result = await SendAsync(plan);

        Assert.Equal(
            (CardNewsKind.Warn, "The USB stick in the PS2" + Changed, "1 of 2 files went to the stick that was in before. Check the files and try again."), Said(result));
        Assert.DoesNotContain(Changes(), change => Is(change.Path, "b.bin"));
        Assert.Empty(Open);
    }

    // The look before the first file would tell another stick or card too, but the new folders are made before it.
    [Theory]
    [InlineData("mass0:/")]
    [InlineData("mc0:/")]
    [InlineData("hdd0:+OPL/")]
    public async Task NoFolderIsMadeWhereWhatIsThereIsNotWhatTheQuestionKnew(string root)
    {
        Ready(root);
        AddFolder("NEW");
        Add("a.bin");
        var plan = await PlanAsync(PlaceOf(root));
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathBrowse && root == "mc0:/")
            {
                _rig.Bay.SwapCard(0, new FakeCard());
            }
        };
        if (root == "mass0:/")
        {
            _rig.PutIn(CopyRig.AnotherStick);
        }
        else if (root != "mc0:/")
        {
            // A name no path can carry: counted, not listed.
            _rig.Bay.PathFiles[root + "bad<name"] = [1];
        }

        var result = await SendAsync(plan);

        Assert.EndsWith(Changed, result.News.Headline, StringComparison.Ordinal);
        Assert.Empty(Changes());
        Assert.Equal("Nothing was copied. Check the files and try again.", result.News.Detail);
    }

    // ---- The old file's copy (row 17) ----

    [Fact]
    public async Task AnOldFileThatDoesNotReadIsNotReplacedAndTheOthersAre()
    {
        var old = Made(3 * Chunk, 3);
        Put("mass0:/a.bin", old);
        Add("a.bin");
        Add("b.bin");
        var plan = await PlanAsync(Place.Stick);
        _rig.Bay.PathReadStatus = path => Is(path, "a.bin") ? BayWire.StatusIo : 0;

        var result = await SendAsync(plan);

        Assert.Equal(
            (CardNewsKind.Error, "Loadout Bay couldn't read a.bin", "The USB stick gave an error at this file. The other file was copied."), Said(result));
        Assert.DoesNotContain(Changes(), change => change.Path == "mass0:/a.bin");
        Assert.Equal(old, OnPs2("mass0:/a.bin"));
        Assert.Empty(KeptHere());
        Assert.Empty(Open);
    }

    [Fact]
    public async Task AFullDriveHereSendsNothingMore()
    {
        var old = Made(3 * Chunk, 3);
        Put("hdd0:+OPL/b.bin", old);
        Add("a.bin");
        Add("b.bin");
        Add("c.bin");
        var plan = await PlanAsync(CopyRig.Opl);
        _rig.ThroughKept = _ => new FullDrive();

        var result = await SendAsync(plan);

        Assert.Equal(CardNewsKind.Error, result.News.Kind);
        Assert.StartsWith("There isn't room on ", result.News.Headline, StringComparison.Ordinal);
        Assert.Equal(
            "Loadout copies the files it replaces to this PC first. 1 of 3 files were copied. The one being copied, b.bin, is as it was on the PS2. Make room there, or choose another files backups folder in Settings.",
            result.News.Detail);
        Assert.Equal(["hdd0:+OPL/a.bin"], Changes().Select(change => change.Path).Distinct());
        Assert.Equal(old, OnPs2("hdd0:+OPL/b.bin"));
        Assert.Empty(KeptHere());
        Assert.Empty(Open);
    }

    [Fact]
    public async Task ACopyHereThatChangedBeforeTheSendingSendsNothing()
    {
        var old = Made(10, 3);
        Put("mass0:/a.bin", old);
        Add("a.bin");
        var plan = await PlanAsync(Place.Stick);

        _whole = copy =>
        {
            File.WriteAllBytes(copy.File, Made(10, 99));
            return PcCopies.StillWhole(copy);
        };

        var result = await SendAsync(plan);

        Assert.Equal(
            (CardNewsKind.Error, "The copy to the USB stick stopped",
                "This PC's copy of the old a.bin changed before the new one was sent. Nothing was copied. The one being copied, a.bin, is as it was on the PS2."),
            Said(result));
        Assert.Empty(Changes());
        Assert.Equal(old, OnPs2("mass0:/a.bin"));
        Assert.Empty(Open);
    }

    [Fact]
    public async Task ChangesThatCannotBeNotedAreNotMade()
    {
        Add("a.bin");
        var plan = await PlanAsync(CopyRig.Opl);
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection("Pooling=False;Data Source=" + _rig.Store.DatabasePath))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TRIGGER none BEFORE INSERT ON files_changes BEGIN SELECT RAISE(ABORT, 'no'); END";
            command.ExecuteNonQuery();
        }

        var result = await SendAsync(plan);

        Assert.Equal((CardNewsKind.Error, "The copy to +OPL stopped"), (result.News.Kind, result.News.Headline));
        Assert.Contains("Nothing was copied.", result.News.Detail, StringComparison.Ordinal);
        Assert.Empty(Changes());
    }

    // ---- This PC's file ----

    [Theory]
    [InlineData("gone", "It isn't there any more.")]
    [InlineData("locked", "Another program has it open.")]
    [InlineData("grown", "It changed on this PC while Loadout copied it.")]
    [InlineData("shrunk", "It changed on this PC while Loadout copied it.")]
    [InlineData("shrinks", "It changed on this PC while Loadout copied it.")]
    [InlineData("grows", "It changed on this PC while Loadout copied it.")]
    [InlineData("written", "It changed on this PC while Loadout copied it.")]
    [InlineData("fails", "Windows couldn't read it: ")]
    public async Task AFileOfThisPcsThatCannotBeSentIsNamedAndTheOthersGoOn(string what, string reason)
    {
        var old = Made(10, 3);
        Put("hdd0:+OPL/b.bin", old);
        Add("a.bin");
        var bytes = Add("b.bin", 3 * Chunk, 4);
        Add("c.bin");
        var plan = await PlanAsync(CopyRig.Opl);
        var file = OnPc("b.bin");
        FileStream? held = null;
        switch (what)
        {
            case "gone":
                File.Delete(file);
                break;
            case "locked":
                held = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                break;
            case "grown":
                File.WriteAllBytes(file, [.. bytes, 1]);
                break;
            case "shrunk":
                File.WriteAllBytes(file, bytes[1..]);
                break;
            case "fails":
                _open = path => path.EndsWith("b.bin", StringComparison.Ordinal)
                    ? new Slow(bytes, 2 * Chunk, () => throw new IOException("bad", unchecked((int)0x80070017))) : File.OpenRead(path);
                break;
            default:
                // As its second chunk goes.
                var writes = 0;
                _rig.Bay.BeforePathRequest = (command, path) =>
                {
                    if (command == BayWire.CommandPathWrite && Is(path, "b.bin") && ++writes == 2)
                    {
                        using var changed = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
                        if (what == "written")
                        {
                            changed.WriteByte(0);
                            changed.Flush();
                        }
                        else
                        {
                            changed.SetLength(bytes.Length + (what == "grows" ? 1 : -Chunk));
                        }

                        File.SetLastWriteTimeUtc(changed.SafeFileHandle, DateTime.UtcNow.AddMinutes(1));
                    }
                };
                break;
        }

        FilesResult result;
        using (held)
        {
            result = await SendAsync(plan);
        }

        Assert.Equal((CardNewsKind.Error, "Loadout couldn't copy b.bin"), (result.News.Kind, result.News.Headline));
        Assert.StartsWith("Not copied: b.bin · " + reason, result.News.Detail, StringComparison.Ordinal);
        Assert.EndsWith(". The other files were copied.", result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(old, OnPs2("hdd0:+OPL/b.bin"));
        Assert.Null(OnPs2("hdd0:+OPL/b.bin.part"));
        if (what is "gone" or "locked" or "grown" or "shrunk")
        {
            // Seen before anything of it is done.
            Assert.DoesNotContain(Changes(), change => Is(change.Path, "b.bin"));
            Assert.Empty(KeptHere());
        }

        Assert.NotNull(OnPs2("hdd0:+OPL/a.bin"));
        Assert.NotNull(OnPs2("hdd0:+OPL/c.bin"));
        Assert.Empty(Open);
        Assert.Contains(_rig.Log.Recent, entry => entry.Contains("b.bin", StringComparison.Ordinal));
    }

    // On a card the file is read before anything is written, so nothing of one that changed goes there.
    [Fact]
    public async Task ACardGetsNothingOfAFileThatChanged()
    {
        Ready("mc0:/");
        var bytes = Add("a.bin", 100);
        var plan = await PlanAsync(Place.Card(0));
        File.WriteAllBytes(OnPc("a.bin"), [.. bytes, 1]);

        var result = await SendAsync(plan);

        Assert.Equal(
            (CardNewsKind.Error, "Loadout couldn't copy a.bin", "Not copied: a.bin · It changed on this PC while Loadout copied it. Nothing was copied."),
            Said(result));
        Assert.Empty(Changes());
    }

    [Fact]
    public async Task AFileWithADotAtItsEndAndOneDeepInFoldersAreFound()
    {
        var path = @"\\?\" + Path.Combine(_pc, "odd") + ".";
        File.WriteAllBytes(path, [1, 2, 3]);
        _items.Add(new PcItem(-1, OnPc("odd."), "odd.", false, 3, null));
        var deep = _pc;
        while (deep.Length < 300)
        {
            deep = Path.Combine(deep, new string('d', 40));
        }

        Directory.CreateDirectory(@"\\?\" + deep);
        File.WriteAllBytes(@"\\?\" + Path.Combine(deep, "far.bin"), [4, 5]);
        _items.Add(new PcItem(-1, Path.Combine(deep, "far.bin"), "far.bin", false, 2, null));

        var result = await SendAsync(CopyRig.Opl);

        File.Delete(path);
        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        Assert.Equal([1, 2, 3], OnPs2("hdd0:+OPL/odd")!);
        Assert.Equal([4, 5], OnPs2("hdd0:+OPL/far.bin")!);
    }

    // ---- A silent PC ----

    [Theory]
    [InlineData("hdd0:+OPL/")]
    [InlineData("mc0:/")]
    public async Task AFileThatGivesNothingFor10SecondsKeepsTheConnection(string root)
    {
        Ready(root);
        var bytes = Add("a.bin", 3 * Chunk, 4);
        using var goes = new ManualResetEventSlim();
        _open = _ => new Slow(bytes, 2 * Chunk, () => Assert.True(goes.Wait(Limit)));
        var plan = await PlanAsync(PlaceOf(root));
        var hellos = 0;
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandHello && ++hellos == 4)
            {
                goes.Set();
            }
        };

        var began = _rig.Clock.GetUtcNow();
        var sending = SendAsync(plan);
        await AdvanceAsync(sending);

        Assert.Equal(CardNewsKind.Ok, (await sending).News.Kind);

        // The connection's own, then one for each 10 seconds.
        Assert.Equal(4, hellos);
        Assert.True(_rig.Clock.GetUtcNow() - began >= TimeSpan.FromSeconds(30));
        Assert.Equal(bytes, OnPs2(root + "a.bin"));
        Assert.Empty(Open);
    }

    [Fact]
    public async Task ACopyHereThatIsSlowToReachTheDiskKeepsTheConnection()
    {
        Put("hdd0:+OPL/a.bin", Made(10, 3));
        Add("a.bin");
        var plan = await PlanAsync(CopyRig.Opl);
        using var goes = new ManualResetEventSlim();
        _rig.FlushKept = _ => goes.Wait(Limit);
        var hellos = 0;
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandHello && ++hellos == 3)
            {
                goes.Set();
            }
        };

        var sending = SendAsync(plan);
        await AdvanceAsync(sending);

        Assert.Equal(CardNewsKind.Ok, (await sending).News.Kind);
        Assert.Equal(3, hellos);
    }

    // Each piece of work on this PC that a drive or share may hold up: the copy of the old file is begun, written and read
    // once more. Its close and its going again have nothing here that a test could hold up.
    [Theory]
    [InlineData("start")]
    [InlineData("write")]
    [InlineData("read again")]
    public async Task ASlowDriveForTheOldFilesCopyKeepsTheConnection(string at)
    {
        Put("hdd0:+OPL/a.bin", Made(10, 3));
        Add("a.bin");
        var plan = await PlanAsync(CopyRig.Opl);
        using var goes = new ManualResetEventSlim();
        var waited = false;
        void Waits()
        {
            waited = true;
            Assert.True(goes.Wait(Limit));
        }

        switch (at)
        {
            case "start":
                var asked = 0;
                _copies = new PcCopies(
                    () =>
                    {
                        // Not the sweep's, before there is a connection.
                        if (_rig.Bay.Commands.Count > 0 && ++asked == 1)
                        {
                            Waits();
                        }

                        return _rig.Kept;
                    },
                    _rig.Store, _rig.Clock);
                break;
            case "read again":
                _whole = copy =>
                {
                    Waits();
                    return PcCopies.StillWhole(copy);
                };
                break;
            default:
                _rig.ThroughKept = file => new SlowDrive(file, Waits);
                break;
        }

        var hellos = 0;
        _rig.Bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandHello && ++hellos == 3)
            {
                goes.Set();
            }
        };

        var sending = SendAsync(plan);
        await AdvanceAsync(sending);
        await sending;

        Assert.True(waited);
        Assert.Equal(3, hellos);
    }

    // Lost in one of these, the job waits for it, and its copy of the old file goes: nothing was changed that it would be for.
    [Theory]
    [InlineData("hdd0:+OPL/", "write")]
    [InlineData("hdd0:+OPL/", "flush")]
    [InlineData("hdd0:+OPL/", "read again")]
    [InlineData("mass0:/", "write")]
    [InlineData("mass0:/", "flush")]
    [InlineData("mass0:/", "read again")]
    [InlineData("mc0:/", "write")]
    [InlineData("mc0:/", "flush")]
    [InlineData("mc0:/", "read again")]
    public async Task AConnectionLostWhileTheOldFileIsKeptHereLeavesNothingOfIt(string root, string at)
    {
        var old = Made(10, 3);
        _rig.Bay.Cards[0] = new FakeCard();
        Put(root + "a.bin", old);
        Add("a.bin");
        var plan = await PlanAsync(PlaceOf(root));
        if (at == "read again")
        {
            _whole = copy =>
            {
                using var file = new FileStream(copy.File, FileMode.Open, FileAccess.Read, FileShare.Read);
                _rig.LosesTheBay();
                return true;
            };
        }
        else
        {
            _rig.LosesTheBayAt(at);
        }

        var result = await _rig.EndsAsync(SendAsync(plan));

        Assert.Equal(Lost, result.News.Headline);
        Assert.Equal(old, OnPs2(root + "a.bin"));
        Assert.Empty(Open);
        Assert.False(_rig.EndedBeside, "The job ended while a step of it still went on.");
        Assert.Empty(_rig.AllKept());
        Assert.Equal(0, _rig.KeptRecords());
    }

    // The copy of another program's .part goes with the old file's, in the folders that one made.
    [Theory]
    [InlineData("hdd0:+OPL/")]
    [InlineData("mass0:/")]
    public async Task AConnectionLostWhileAPartIsKeptHereTooLeavesNothingOfEither(string root)
    {
        Put(root + "b.bin", Made(10, 3));
        Put(root + "b.bin.part", Made(30, 5));
        Add("b.bin");
        var plan = await PlanAsync(PlaceOf(root));
        var flushed = 0;
        _rig.FlushKept = _ =>
        {
            if (++flushed == 3)
            {
                Assert.Single(KeptHere(), file => !file.EndsWith(BackupFiles.Partial, StringComparison.Ordinal));
                _rig.LosesTheBay();
            }
        };

        var result = await _rig.EndsAsync(SendAsync(plan));

        Assert.True(flushed >= 3);
        Assert.Equal(Lost, result.News.Headline);
        Assert.Empty(_rig.AllKept());
        Assert.Equal(0, _rig.KeptRecords());
    }

    // On a partition nothing is asked of the PS2 for the second file of a folder between its old copy and its record.
    [Fact]
    public async Task ACancelRightBeforeTheRecordBeginsNoChange()
    {
        Put("hdd0:+OPL/a.bin", Made(10, 1));
        Put("hdd0:+OPL/b.bin", Made(10, 2));
        Add("a.bin");
        Add("b.bin");
        var plan = await PlanAsync(CopyRig.Opl);
        using var cancel = new CancellationTokenSource();
        var copies = 0;
        _whole = copy =>
        {
            if (++copies == 2)
            {
                cancel.Cancel();
            }

            return PcCopies.StillWhole(copy);
        };

        var result = await SendAsync(plan, ct: cancel.Token);

        Assert.Equal(CardNewsKind.Warn, result.News.Kind);
        Assert.DoesNotContain(Changes(), change => Is(change.Path, "b.bin"));
        Assert.False(IsKeptHere(Made(10, 2)));
        Assert.Empty(Open);
    }

    // ---- An older .part ----

    // One a cut copy of Loadout's left goes without a question; another program's asks.
    [Theory]
    [InlineData("mass0:/", "", true)]
    [InlineData("hdd0:+OPL/", "", true)]
    [InlineData("mass0:/", "none", false)]
    [InlineData("mass0:/", "other stick", false)]
    [InlineData("mass0:/", "other PS2", false)]
    [InlineData("mass0:/", "other name", false)]
    [InlineData("mass0:/", "delete", false)]
    [InlineData("hdd0:+OPL/", "case", false)]
    [InlineData("mass0:/", "case", true)]
    public async Task AnOlderPartAsksUnlessARecordOfLoadoutsNamesItsFile(string root, string record, bool ours)
    {
        Put(root + "b.bin.part", Made(5, 1));
        Add("a.bin");
        Add("b.bin");
        Add("c.bin");
        var mark = record == "other stick" ? PlaceMark.Of(CopyRig.AnotherStick) : root == "mass0:/" ? PlaceMark.Of(CopyRig.Stick) : PlaceMark.None;
        if (record != "none")
        {
            _rig.Records.Open(
                new FilesRecord(
                    0, record == "other PS2" ? "another" : Key, record == "delete" ? FilesChange.Delete : FilesChange.Write,
                    root + (record == "other name" ? "a.bin" : record == "case" ? "B.BIN" : "b.bin"), null, null, null, 10, null, null, null, _rig.Clock.GetUtcNow(), mark),
                withoutCopy: true);
        }

        var plan = await PlanAsync(PlaceOf(root));

        Assert.Equal(ours, plan.Question is null);
        if (ours)
        {
            Assert.Equal((CardNewsKind.Ok, "Copied 3 items to " + PlaceOf(root).InWords), (await SendAsync(plan)).News is var news ? (news.Kind, news.Headline) : default);
            Assert.Empty(KeptHere());
        }
    }

    // Another program's is whole on this PC before the first byte, which deletes it; whatever the question's answer, and for a
    // new file as for one that replaces.
    [Theory]
    [InlineData("hdd0:+OPL/", false)]
    [InlineData("hdd0:+OPL/", true)]
    [InlineData("mass0:/", false)]
    [InlineData("mass0:/", true)]
    [InlineData("mc0:/", false)]
    [InlineData("mc0:/", true)]
    public async Task AnothersPartIsWholeOnThisPcBeforeTheFirstByte(string root, bool replaces)
    {
        Ready(root);
        var theirs = Made(Chunk + 9, 5);
        Put(root + "b.bin.part", theirs);
        if (replaces)
        {
            Put(root + "b.bin", Made(20, 6));
        }

        var sent = Add("b.bin");
        var (seen, kept) = (0, 0);
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command is BayWire.CommandPathWrite or BayWire.CommandPathCommit)
            {
                seen++;
                kept += IsKeptHere(theirs) && Open.Count == 1 ? 1 : 0;
            }
        };

        var result = await SendAsync(PlaceOf(root));

        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        Assert.True(seen > 0);
        Assert.Equal(seen, kept);
        Assert.Equal(sent, OnPs2(root + "b.bin"));
        Assert.Null(OnPs2(root + "b.bin.part"));
        Assert.Equal(replaces ? 2 : 1, KeptHere().Length);
        Assert.Contains(_rig.Copies.Versions(root + "b.bin.part", Key, root == "mass0:/" ? PlaceMark.Of(CopyRig.Stick) : PlaceMark.None), copy => copy.Size == theirs.Length);
        Assert.Contains(_told, news => news.Detail.StartsWith("First the old b.bin" + (replaces ? string.Empty : ".part") + " to this PC \u00B7 ", StringComparison.Ordinal));
        Assert.Empty(Open);
    }

    // Its answer without copies of the old files doesn't mean another program's.
    [Fact]
    public async Task AnothersPartIsKeptAlsoWhereTheOldFilesArent()
    {
        var theirs = Made(30, 5);
        Put("hdd0:+OPL/b.bin.part", theirs);
        _rig.PutSize("hdd0:+OPL/b.bin", 2L << 30);
        Add("b.bin");

        Assert.Equal(CardNewsKind.Ok, (await SendAsync(await PlanAsync(CopyRig.Opl), OnPs2Already.ReplaceOnly)).News.Kind);

        Assert.Equal(theirs, File.ReadAllBytes(Assert.Single(KeptHere())));
    }

    [Theory]
    [InlineData("changed")]
    [InlineData("full")]
    [InlineData("unread")]
    [InlineData("cancel")]
    public async Task WithoutAWholeCopyOfAnothersPartNothingIsSent(string what)
    {
        var theirs = Made(30, 5);
        Put("hdd0:+OPL/b.bin.part", theirs);
        Add("b.bin");
        var plan = await PlanAsync(CopyRig.Opl);
        using var cancel = new CancellationTokenSource();
        _rig.ThroughKept = file => what == "full" ? new FullDrive() : file;
        _whole = what == "changed" ? copy => !copy.Ps2Path.EndsWith(".part", StringComparison.Ordinal) : null;
        _rig.Bay.BeforePathRequest = (command, path) =>
        {
            if (command != BayWire.CommandPathRead)
            {
                return;
            }

            if (what == "unread")
            {
                _rig.Bay.PathFiles[path] = [];
            }
            else if (what == "cancel")
            {
                Stop(cancel);
            }
        };

        var result = await SendAsync(plan, ct: cancel.Token);

        Assert.NotEqual(CardNewsKind.Ok, result.News.Kind);
        Assert.Empty(Changes());
        Assert.NotNull(OnPs2("hdd0:+OPL/b.bin.part"));
        Assert.Empty(KeptHere());
        Assert.Empty(Open);
    }

    // The stick can come back changed while the question waits or another file is sent.
    [Theory]
    [InlineData("mass0:/", 0)]
    [InlineData("mass0:/", 7)]
    [InlineData("mc0:/", 7)]
    public async Task AnothersPartThatChangedSinceStopsTheCopy(string root, int before)
    {
        Ready(root);
        if (before > 0)
        {
            Put(root + "b.bin.part", Made(before, 1));
        }

        Add("b.bin");
        var plan = await PlanAsync(PlaceOf(root));
        var newer = Made(9, 2);
        var asked = false;
        _open = path =>
        {
            // After the look before the copy, before the one right before the file.
            if (!asked)
            {
                asked = true;
                if (root == "mc0:/")
                {
                    _rig.Bay.Cards[0]!.Put("b.bin.part", newer, _rig.Bay.PathClock);
                }
                else
                {
                    Put(root + "b.bin.part", newer);
                }
            }

            return File.OpenRead(path);
        };

        var result = await SendAsync(plan);

        Assert.True(asked);
        Assert.NotEqual(CardNewsKind.Ok, result.News.Kind);
        Assert.Empty(Changes());
        Assert.Equal(newer, OnPs2(root + "b.bin.part"));
        Assert.Empty(Open);
    }

    // The stick came back with a .part the question didn't know, or with another one, while the file before was sent, or in a
    // folder too big to be listed again: nothing keeps a copy of it, so the file beside it isn't sent. Loadout's own goes.
    [Theory]
    [InlineData("second", 0, false)]
    [InlineData("second", 7, false)]
    [InlineData("big folder", 0, false)]
    [InlineData("big folder", 7, false)]
    [InlineData("second", 0, true)]
    [InlineData("big folder", 0, true)]
    public async Task AnothersPartThatComesToTheStickStopsTheCopyBeforeItsFile(string where, int before, bool ours)
    {
        const string Part = "mass0:/b.bin.part";
        if (before > 0)
        {
            Put(Part, Made(before, 1));
        }

        for (var i = 0; where == "big folder" && i < PlaceWatch.SmallFolder + 5; i++)
        {
            Put("mass0:/old " + i, [1]);
        }

        if (where == "second")
        {
            Add("a.bin");
        }

        if (ours)
        {
            _rig.Records.Open(
                new FilesRecord(0, Key, FilesChange.Write, "mass0:/b.bin", null, null, null, 10, null, null, null, _rig.Clock.GetUtcNow(), PlaceMark.Of(CopyRig.Stick)));
        }

        Add("b.bin");
        var plan = await PlanAsync(Place.Stick);
        var newer = Made(9, 2);
        _open = path =>
        {
            if (path.EndsWith("b.bin", StringComparison.Ordinal) && before == 0)
            {
                Put(Part, newer);
            }

            return File.OpenRead(path);
        };

        // One the question knew is changed once it was copied, before the first byte.
        _whole = copy =>
        {
            Put(copy.Ps2Path, newer);
            return true;
        };

        var result = await SendAsync(plan);

        Assert.Equal(ours, result.News.Kind == CardNewsKind.Ok);
        Assert.Equal(ours, OnPs2(Part) is null);
        Assert.Equal(ours, OnPs2("mass0:/b.bin") is not null);
        if (!ours)
        {
            Assert.Equal(newer, OnPs2(Part));
            Assert.Equal("The USB stick in the PS2" + Changed, result.News.Headline);
        }
    }

    // A file of 0 bytes has no byte that takes the .part: the commit does, so it is looked at right before that too.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task AnothersPartThatComesRightBeforeAnEmptyFilesCommitStopsIt(bool replaces, bool ours)
    {
        if (replaces)
        {
            Put("mass0:/none.bin", Made(5, 1));
        }

        if (ours)
        {
            _rig.Records.Open(
                new FilesRecord(0, Key, FilesChange.Write, "mass0:/none.bin", null, null, null, 10, null, null, null, _rig.Clock.GetUtcNow(), PlaceMark.Of(CopyRig.Stick)));
        }

        Add("none.bin", 0);
        var plan = await PlanAsync(Place.Stick);
        var newer = Made(9, 2);
        var looks = 0;
        _rig.Bay.BeforePathRequest = (command, path) =>
        {
            // The first look at the name is before the record, the second right before the commit.
            if (command == BayWire.CommandPathTree && path == "mass0:/none.bin" && ++looks == 2)
            {
                Put("mass0:/none.bin.part", newer);
            }
        };

        var result = await SendAsync(plan);

        Assert.Equal(2, looks);
        Assert.Equal(ours, result.News.Kind == CardNewsKind.Ok);
        Assert.Equal(ours ? null : newer, OnPs2("mass0:/none.bin.part"));
    }

    // The record is of the file alone, so only this mark keeps the copy from being dropped.
    [Fact]
    public async Task TheCopyOfAnothersPartIsMarkedAsUsed()
    {
        Put("hdd0:+OPL/b.bin.part", Made(30, 5));
        Add("b.bin");

        await SendAsync(CopyRig.Opl);

        var copy = Assert.Single(_rig.Copies.Versions("hdd0:+OPL/b.bin.part", Key, PlaceMark.None));
        Assert.True(_rig.Store.AnyUsed([copy.Id], []));
    }

    [Fact]
    public async Task ACancelDoesNotWaitForAFileThatGivesNothing()
    {
        var old = Made(10, 3);
        Put("hdd0:+OPL/a.bin", old);
        var bytes = Add("a.bin", 3 * Chunk, 4);
        using var goes = new ManualResetEventSlim();
        using var cancel = new CancellationTokenSource();
        _open = _ => new Slow(bytes, 2 * Chunk, () =>
        {
            Stop(cancel);
            goes.Wait(Limit);
        });

        var result = await SendAsync(await PlanAsync(CopyRig.Opl), ct: cancel.Token);

        Assert.False(goes.IsSet);
        goes.Set();
        Assert.Equal((CardNewsKind.Warn, "Copy stopped", "Nothing was copied. The one being copied when you stopped, a.bin, is as it was."), Said(result));
        Assert.Equal(old, OnPs2("hdd0:+OPL/a.bin"));
        Assert.Null(OnPs2("hdd0:+OPL/a.bin.part"));
        Assert.Empty(Open);
    }

    [Fact]
    public async Task AConnectionLostWhileTheFileIsSilentIsTheConnectionsFailure()
    {
        var bytes = Add("a.bin", 3 * Chunk, 4);
        using var goes = new ManualResetEventSlim();
        _open = _ => new Slow(bytes, 2 * Chunk, () => goes.Wait(Limit));
        var plan = await PlanAsync(CopyRig.Opl);
        _rig.Bay.HangUpOn = (BayWire.CommandHello, 2);

        var sending = SendAsync(plan);
        await AdvanceAsync(sending);

        goes.Set();
        Assert.Equal(Lost, (await sending).News.Headline);
        Assert.Empty(Open);
    }

    // Time passes, a second at a time, until the copy ends.
    private async Task AdvanceAsync(Task until)
    {
        while (!until.IsCompleted)
        {
            _rig.Clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(20);
        }
    }

    // ---- Cancel (never on the fake PS2's own thread, which goes on serving) ----

    [Theory]
    [InlineData("hdd0:+OPL/")]
    [InlineData("mass0:/")]
    [InlineData("mc0:/")]
    public async Task ACancelAtAnyMomentLeavesWhatTheNewsSays(string root)
    {
        for (var n = 1; ; n++)
        {
            var (olds, news) = Scene(root);
            var plan = await PlanAsync(PlaceOf(root));
            using var cancel = new CancellationTokenSource();
            var seen = 0;
            _rig.Bay.BeforeCommand = command =>
            {
                if (command != BayWire.CommandHello && ++seen == n)
                {
                    Stop(cancel);
                }
            };

            var result = await SendAsync(plan, ct: cancel.Token);

            _rig.Bay.BeforeCommand = null;

            // The fake takes what a cut copy left away on its own thread, as the connection ends: the next one is answered only after that.
            using (await _rig.ConnectAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10)))
            {
            }

            Assert.Empty(Open);
            var there = Arrived(root, olds, news, partsStay: false);

            // A copy here whose file was never begun is taken back.
            Assert.All(olds, old => Assert.Equal(_rig.Bay.PathRequests.Any(request => request.Command == BayWire.CommandPathWrite && Is(request.Path, old.Key)), IsKeptHere(old.Value)));
            if (seen < n)
            {
                Assert.Equal((CardNewsKind.Ok, 3), (result.News.Kind, there));
                Assert.True(n > 12);
                return;
            }

            // The last file's commit is past stopping.
            if (there < 3)
            {
                Assert.Equal((CardNewsKind.Warn, "Copy stopped"), (result.News.Kind, result.News.Headline));
                Assert.StartsWith(
                    there == 0 ? "Nothing was copied." : there + " of 3 files were copied to " + PlaceOf(root).InWords + ".", result.News.Detail, StringComparison.Ordinal);
            }
            else
            {
                Assert.Equal(CardNewsKind.Ok, result.News.Kind);
            }
        }
    }

    // ---- The PS2 off, or the connection lost ----

    [Theory]
    [InlineData("hdd0:+OPL/")]
    [InlineData("mass0:/")]
    [InlineData("mc0:/")]
    public async Task ThePs2OffAtAnyStepLosesNothingAndLeavesTheRecordOfACommitOnly(string root)
    {
        for (var steps = 1; ; steps++)
        {
            var (olds, news) = Scene(root);
            var plan = await PlanAsync(PlaceOf(root));
            string? committing = null;
            _rig.Bay.BeforePathRequest = (command, path) => committing = command == BayWire.CommandPathCommit ? path : null;
            _rig.Bay.CutAfterSteps(steps);

            var result = await SendAsync(plan);

            _rig.Bay.BeforePathRequest = null;
            if (result.News.Kind == CardNewsKind.Ok)
            {
                Assert.Equal(3, Arrived(root, olds, news, partsStay: true));
                Assert.True(steps > 8);
                return;
            }

            var there = Arrived(root, olds, news, partsStay: true, committing);
            Assert.Equal((CardNewsKind.Error, Lost), (result.News.Kind, result.News.Headline));
            Assert.StartsWith(
                there > 0 ? there + " of 3 files were copied. " : committing is null ? "Nothing was copied. " : "Loadout doesn't know whether a.bin was copied. ",
                result.News.Detail, StringComparison.Ordinal);
            Assert.EndsWith("Connect again to see what's there.", result.News.Detail, StringComparison.Ordinal);
            Assert.Equal(committing is null ? [] : new[] { committing }, Open.Select(record => record.Ps2Path));
            Assert.Equal(committing is not null, result.News.Detail.Contains("Loadout doesn't know whether ", StringComparison.Ordinal));
            Assert.True(result.ReadAgain);
            Forget();
        }
    }

    [Theory]
    [InlineData(BayWire.CommandPathWrite, false, 0)]
    [InlineData(BayWire.CommandPathCommit, false, 1)]
    [InlineData(BayWire.CommandPathCommit, true, 1)]
    [InlineData(BayWire.CommandPathRead, false, 0)]
    public async Task ALostAnswerLeavesARecordOnlyForACommit(uint command, bool done, int open)
    {
        var old = Made(10, 3);
        Put("hdd0:+OPL/a.bin", old);
        var sent = Add("a.bin", 3 * Chunk);
        var plan = await PlanAsync(CopyRig.Opl);
        _rig.Bay.HangUpOn = (command, 1);
        _rig.Bay.HangUpAfterDoing = done;

        var result = await SendAsync(plan);

        Assert.Equal(open, Open.Count);
        Assert.Equal(
            open == 1 ? "Loadout doesn't know whether a.bin was copied. Connect again to see what's there."
                : "Nothing was copied. The one being copied, a.bin, is as it was on the PS2. Connect again to see what's there.",
            result.News.Detail);
        Assert.Equal(done ? sent : old, OnPs2("hdd0:+OPL/a.bin"));
        Assert.Equal(command != BayWire.CommandPathRead, IsKeptHere(old));
    }

    // Row 18: between two files nothing is open.
    [Fact]
    public async Task TheConnectionLostBetweenTwoFilesLeavesNoRecord()
    {
        Add("a.bin");
        Add("b.bin");
        var plan = await PlanAsync(Place.Stick);
        var commits = 0;
        var before = 0u;
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            commits += command == BayWire.CommandPathCommit ? 1 : 0;
            Assert.True(before != BayWire.CommandPathCommit || Open.Count == 0);
            before = command;
        };
        _rig.Bay.HangUpOn = (BayWire.CommandPathWrite, 2);

        var result = await SendAsync(plan);

        Assert.Equal(1, commits);
        Assert.Equal("1 of 2 files were copied. The one being copied, b.bin, isn't on the PS2. Connect again to see what's there.", result.News.Detail);
        Assert.Empty(Open);
    }

    // ---- The stick or card pulled or swapped ----

    [Theory]
    [InlineData("mass0:/", true)]
    [InlineData("mc0:/", true)]
    [InlineData("mass0:/", false)]
    [InlineData("mc0:/", false)]
    public async Task AStickOrCardOutOrAnotherInAtAnyMoment(string root, bool swapped)
    {
        for (var n = 1; ; n++)
        {
            var (olds, news) = Scene(root);
            var plan = await PlanAsync(PlaceOf(root));
            var card = _rig.Bay.Cards[0];
            var other = new FakeCard();
            var (seen, committing) = (0, false);
            _rig.Bay.BeforePathRequest = (command, _) =>
            {
                if (++seen != n)
                {
                    return;
                }

                committing = command == BayWire.CommandPathCommit;
                if (card is not null && swapped)
                {
                    _rig.Bay.SwapCard(0, other);
                }
                else if (card is not null)
                {
                    card.TakenOut = true;
                }
                else if (swapped)
                {
                    _rig.PutIn(CopyRig.AnotherStick);
                }
                else
                {
                    _rig.Bay.Guard = (_, _) => (BayWire.StatusNoDevice, string.Empty);
                    _rig.Bay.PathListStatus = _ => BayWire.StatusNoDevice;
                }
            };

            var result = await SendAsync(plan);

            _rig.Bay.BeforePathRequest = null;
            _rig.Bay.Guard = (_, _) => (0, string.Empty);
            _rig.Bay.PathListStatus = null;
            _rig.PutIn(CopyRig.Stick);
            if (card is not null)
            {
                Assert.Empty(other.Names(string.Empty));
                card.TakenOut = false;
                _rig.Bay.Cards[0] = card;
            }

            var there = Arrived(root, olds, news, partsStay: true);
            if (seen < n)
            {
                Assert.Equal((CardNewsKind.Ok, 3), (result.News.Kind, there));
                Assert.True(n > 8);
                return;
            }

            Assert.True(there < 3);
            Assert.Equal(
                swapped ? (card is not null ? "Memory card 1" : "The USB stick in the PS2") + Changed
                    : (card is not null ? "Memory card 1" : "The USB stick") + " isn't in the PS2 any more",
                result.News.Headline);
            Assert.StartsWith(
                there > 0 ? there + (swapped ? " of 3 files went to the " + (card is not null ? "card" : "stick") + " that was in before." : " of 3 files were copied") : committing ? "Loadout doesn't know whether a.bin was copied. " : "Nothing was copied. ",
                result.News.Detail, StringComparison.Ordinal);
            Assert.Equal(committing ? 1 : 0, Open.Count);
            Forget();
        }
    }

    // In the bytes of a chunk, where Loadout Bay answers with the driver's error, whichever chunk of the three files it is.
    [Theory]
    [InlineData("mass0:/", 1)]
    [InlineData("mass0:/", 2)]
    [InlineData("mass0:/", 4)]
    [InlineData("mc0:/", 1)]
    [InlineData("mc0:/", 2)]
    [InlineData("mc0:/", 4)]
    public async Task AStickOrCardTakenOutInTheMiddleOfAChunkIsOutAndNotFull(string root, int request)
    {
        Ready(root);
        Add("a.bin", 20, 1);
        var old = Made(30, 9);
        Put(root + "b.bin", old);
        Add("b.bin", 3 * Chunk, 2);
        var plan = await PlanAsync(PlaceOf(root));
        _rig.Bay.TakenOutIn = (BayWire.CommandPathWrite, request);

        var result = await SendAsync(plan);

        Assert.Equal((root == "mc0:/" ? "Memory card 1" : "The USB stick") + " isn't in the PS2 any more", result.News.Headline);
        Assert.Equal(CardNewsKind.Error, result.News.Kind);
        Assert.StartsWith(request == 1 ? "Nothing was copied. " : "1 of 2 files were copied", result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(old, OnPs2(root + "b.bin"));
        Assert.Empty(Open);

        // In again, the half-written .part shows as an unfinished copy of Loadout's.
        _rig.Bay.StickOut = false;
        if (_rig.Bay.Cards[0] is { } card)
        {
            card.TakenOut = false;
        }

        var part = OnPs2(root + (request == 1 ? "a.bin" : "b.bin") + ".part");
        Assert.NotNull(part);
        Assert.True(_rig.Copies.Unfinished(plan.Into.Place, Key!, plan.Into.Mark).Shows((request == 1 ? "a.bin" : "b.bin") + ".part", part.Length));
    }

    // ---- What the PS2 answers ----

    [Theory]
    [InlineData(
        BayWire.StatusNoSpace, "There isn't room on the USB stick",
        "1 of 3 files were copied; the rest weren't. The one being copied, b.bin, is as it was on the PS2.")]
    [InlineData(BayWire.StatusReadOnly, "The USB stick in the PS2 is write-protected", "1 of 3 files were copied. Slide its lock off, then Connect again.")]
    public async Task AFullOrLockedStickEndsTheCopy(int status, string headline, string detail)
    {
        var old = Made(10, 3);
        Put("mass0:/b.bin", old);
        Add("a.bin");
        Add("b.bin", 3 * Chunk);
        Add("c.bin");
        var plan = await PlanAsync(Place.Stick);
        var writes = 0;
        _rig.Bay.PathWriteStatus = path => Is(path, "b.bin") && ++writes == 2 ? status : 0;

        var result = await SendAsync(plan);

        Assert.Equal((CardNewsKind.Error, headline, detail), Said(result));
        Assert.Equal(old, OnPs2("mass0:/b.bin"));
        Assert.DoesNotContain(Changes(), change => change.Path == "mass0:/c.bin");
        Assert.Empty(Open);
        Assert.NotNull(OnPs2("mass0:/a.bin"));
    }

    [Fact]
    public async Task AWriteErrorIsOneFilesAndTheOthersGoOn()
    {
        Add("a.bin");
        Add("b.bin");
        Add("c.bin");
        var plan = await PlanAsync(Place.Stick);
        _rig.Bay.PathWriteStatus = path => Is(path, "b.bin") ? BayWire.StatusIo : 0;

        Assert.Equal(
            (CardNewsKind.Error, "Loadout Bay couldn't copy b.bin", "The USB stick gave an error at this file. The other files were copied."),
            Said(await SendAsync(plan)));
        Assert.NotNull(OnPs2("mass0:/c.bin"));
        Assert.Empty(Open);
    }

    // -EBUSY has two causes. Loadout Bay that still lists the stick installs nothing: a file there has two names.
    [Fact]
    public async Task AFileOfTwoNamesIsNoInstall()
    {
        Add("a.bin");
        Add("b.bin");
        var plan = await PlanAsync(Place.Stick);
        _rig.Bay.PathWriteStatus = path => Is(path, "a.bin") ? BayWire.StatusBusy : 0;

        Assert.Equal(
            (CardNewsKind.Error, "Loadout Bay couldn't copy a.bin",
                "The USB stick lists it, or its older copy, under two names, which can happen when the PS2 goes off during a change. "
                + "Plug the stick into this PC, right-click it in File Explorer, then Properties, Tools, Check. The other file was copied."),
            Said(await SendAsync(plan)));
        Assert.Empty(Open);
    }

    // Refused as its commit came, which changed nothing: the older copy on the stick is known to be there still, whatever its size.
    [Fact]
    public async Task ACommitRefusedForTwoNamesLeavesTheOlderFile()
    {
        Put("mass0:/a.bin", Made(20, 3));
        Add("a.bin", 20);
        var plan = await PlanAsync(Place.Stick);
        _rig.Bay.BeforePathRequest = (command, _) => _rig.Bay.Guard = (_, _) => (command == BayWire.CommandPathCommit ? BayWire.StatusBusy : 0, string.Empty);

        var result = await SendAsync(plan);

        Assert.Equal((CardNewsKind.Error, "Loadout Bay couldn't copy a.bin"), (result.News.Kind, result.News.Headline));
        Assert.StartsWith("The USB stick lists it, or its older copy, under two names", result.News.Detail, StringComparison.Ordinal);
        Assert.Empty(Open);
    }

    // Two names of one file on the stick are that file's trouble; nothing waits for an install.
    [Fact]
    public void TwoNamesStopNothingButTheirFile()
    {
        static LoadoutBayException Busy(BayBusyWith with) => new("x", BayWire.StatusBusy) { BusyWith = with };
        Assert.Equal(CopyStop.None, CopyToPcEnd.StopOf(Busy(BayBusyWith.TwoNames)));
        Assert.Equal(CopyStop.Busy, CopyToPcEnd.StopOf(Busy(BayBusyWith.Install)));
        Assert.Equal(CopyStop.Waits, CopyToPcEnd.StopOf(Busy(BayBusyWith.OplJob)));
    }

    [Fact]
    public async Task ACopyIntoAPartitionThatIsAboutToGoStopsAtItsFirstFile()
    {
        Add("a.bin");
        Add("b.bin");
        var plan = await PlanAsync(Place.Of("hdd0:+OPL/")!.Value.Place);
        var asked = 0;
        _rig.Bay.PathWriteStatus = _ => asked++ == 0 ? BayWire.StatusChangeHeld : 0;

        var result = await SendAsync(plan);

        Assert.Equal((CardNewsKind.Warn, "This has to wait"), (result.News.Kind, result.News.Headline));
        Assert.Contains("writes nothing in it. Start Loadout Bay again, then connect.", result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(1, asked);
        Assert.Empty(Open);
    }

    [Theory]
    [InlineData("mass0:/")]
    [InlineData("hdd0:+OPL/")]
    public async Task AnInstallThatBeganEndsTheCopy(string root)
    {
        Add("a.bin");
        Add("b.bin");
        Add("c.bin");
        var plan = await PlanAsync(PlaceOf(root));
        _rig.Bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathWrite && Is(path, "b.bin"))
            {
                _rig.Bay.InstallOpen = true;
            }
        };

        var result = await SendAsync(plan);

        Assert.Equal(
            (CardNewsKind.Warn, "Loadout Bay is installing a game",
                "1 of 3 files were copied. The one being copied, b.bin, isn't on the PS2. Files can be copied when it's done."),
            Said(result));
        Assert.Empty(Open);
    }

    // ---- A commit that is answered with an error ----

    [Fact]
    public async Task ACommitRefusedWithNothingChangedIsClosed()
    {
        var old = Made(10, 3);
        Put("hdd0:+OPL/a.bin", old);
        Add("a.bin", 20);
        var plan = await PlanAsync(CopyRig.Opl);
        _rig.Bay.BeforePathRequest = (command, _) => _rig.Bay.Guard = (_, _) => (command == BayWire.CommandPathCommit ? BayWire.StatusNoSpace : 0, string.Empty);

        var result = await SendAsync(plan);

        Assert.Equal(
            (CardNewsKind.Error, "There isn't room in +OPL",
                "Nothing was copied. The one being copied, a.bin, is as it was on the PS2. To make room, delete memory cards no game uses, or apps."),
            Said(result));
        Assert.Equal(CopyRig.Opl, result.Full);
        Assert.Empty(Open);
    }

    // The stick tells no dates, so of two files as long as each other nobody can say which one has the name.
    [Fact]
    public async Task ACommitOfAsManyBytesThatFailedOnTheStickLeavesItsRecord()
    {
        Put("mass0:/a.bin", Made(20, 3));
        Add("a.bin", 20);
        var plan = await PlanAsync(Place.Stick);
        _rig.Bay.BeforePathRequest = (command, _) => _rig.Bay.Guard = (_, _) => (command == BayWire.CommandPathCommit ? BayWire.StatusIo : 0, string.Empty);

        var result = await SendAsync(plan);

        Assert.Single(Open);
        Assert.Equal(
            (CardNewsKind.Error, "Loadout Bay couldn't copy a.bin",
                "The USB stick gave an error at this file. Loadout doesn't know whether a.bin was copied. Connect again to see what's there."),
            Said(result));
    }

    // Of a file as long as the old one its date tells, and a folder that doesn't list tells nothing.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACommitThatFailedIsClosedOnlyWhereTheOldFileIsSeenAsItWas(bool lists)
    {
        Put("hdd0:+OPL/a.bin", Made(20, 3));
        Add("a.bin", 20);
        var plan = await PlanAsync(CopyRig.Opl);
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathCommit)
            {
                _rig.Bay.Guard = (_, _) => (BayWire.StatusIo, string.Empty);
                _rig.Bay.PathClock = _rig.Bay.PathClock.AddDays(lists ? 1 : 0);
                _rig.Bay.PathListStatus = lists ? null : _ => BayWire.StatusIo;
            }
        };

        await SendAsync(plan);

        Assert.Single(Open);
    }

    [Theory]
    [InlineData("hdd0:+OPL/")]
    [InlineData("mass0:/")]
    [InlineData("mc0:/")]
    public async Task ACommitThatFailedPartWayLeavesItsRecordAndEndsTheCopy(string root)
    {
        Ready(root);
        Put(root + "a.bin", Made(10, 3));
        Add("a.bin", 20);
        Add("b.bin");
        var plan = await PlanAsync(PlaceOf(root));
        _rig.Bay.BeforePathRequest = (command, path) =>
        {
            if (command != BayWire.CommandPathCommit)
            {
                return;
            }

            // The old file lost its name, and the new one didn't get it.
            Put(path + ".bak", OnPs2(path)!);
            if (root == "mc0:/")
            {
                _rig.Bay.Cards[0]!.Remove("a.bin");
                _rig.Bay.Cards[0]!.Remove("a.bin.part");
            }
            else
            {
                _rig.Bay.PathFiles.Remove(path);
                _rig.Bay.Guard = (_, _) => (BayWire.StatusIo, string.Empty);
            }
        };

        var result = await SendAsync(plan);

        Assert.Equal((CardNewsKind.Error, "Loadout Bay couldn't copy a.bin"), (result.News.Kind, result.News.Headline));
        Assert.EndsWith(
            " a.bin on the PS2 may be unfinished or missing. Nothing else was copied. Connect again to see what's there.", result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(root + "a.bin", Assert.Single(Open).Ps2Path);
        Assert.DoesNotContain(Changes(), change => change.Path == root + "b.bin");
    }

    // ---- Names ----

    // The stick finds a name in any case: the copy here is of the file there, under the name it has.
    [Fact]
    public async Task AnOldFileOnTheStickIsCopiedByItsOwnName()
    {
        var old = Made(10, 3);
        Put("mass0:/boot.elf", old);
        Add("BOOT.ELF", 20);

        var result = await SendAsync(Place.Stick);

        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        Assert.Equal("boot.elf", Path.GetFileName(Assert.Single(KeptHere())));
        Assert.True(IsKeptHere(old));
    }

    [Fact]
    public async Task TheNewsCountsWhatTheQuestionLeftOutAndMoreFailuresThanItNames()
    {
        for (var i = 0; i < 5; i++)
        {
            Add("bad" + i + ".bin");
        }

        Add("good.bin");
        _rig.Bay.Verdicts = path => Is(path, "good.bin") ? new(BayPathClass.Free, string.Empty) : new(BayPathClass.Never, "No.");
        Assert.Equal((CardNewsKind.Warn, "Copied 1 of 6 files to +OPL", "The other 5 can't go there, as the question said."), Said(await SendAsync(CopyRig.Opl)));

        _rig.Bay.Verdicts = _ => new(BayPathClass.Free, string.Empty);
        _rig.Bay.PathWriteStatus = path => Is(path, "good.bin") ? 0 : BayWire.StatusIo;
        _rig.Bay.PathFiles.Clear();
        const string Error = " · The hard disk gave an error at this file. ";
        Assert.Equal(
            (CardNewsKind.Error, "Loadout couldn't copy 5 files",
                "Not copied: bad0.bin" + Error + "Not copied: bad1.bin" + Error + "Not copied: bad2.bin" + Error + "Logs has 2 more. 1 of 6 files were copied."),
            Said(await SendAsync(CopyRig.Opl)));
    }

    // ---- Folders ----

    [Fact]
    public async Task AFolderThatCannotBeMadeTakesItsFilesAndTheOthersGoOn()
    {
        var bad = AddFolder("BAD");
        Add("x.bin", 10, 1, AddFolder("deep", bad));
        Add("y.bin", 10, 1, bad);
        Add("z.bin");
        var plan = await PlanAsync(CopyRig.Opl);
        _rig.Bay.Guard = (path, _) => (Is(path, "BAD") ? BayWire.StatusIo : 0, string.Empty);

        var result = await SendAsync(plan);

        Assert.Equal(
            (CardNewsKind.Error, "Loadout couldn't copy 2 files", "Not copied: BAD · The hard disk gave an error at this folder. 1 of 3 files were copied."),
            Said(result));
        Assert.Equal(["hdd0:+OPL/BAD", "hdd0:+OPL/z.bin"], Changes().Select(change => change.Path).Distinct());
    }

    [Fact]
    public async Task ACancelAfterTheFoldersSaysTheyAreThere()
    {
        AddFolder("A");
        AddFolder("B");
        Add("a.bin");
        var plan = await PlanAsync(CopyRig.Opl);
        using var cancel = new CancellationTokenSource();
        _rig.Bay.BeforePathRequest = (_, path) =>
        {
            if (Is(path, "B"))
            {
                Stop(cancel);
            }
        };

        var result = await SendAsync(plan, ct: cancel.Token);

        Assert.Equal("No file was copied. 2 new folders were made.", result.News.Detail);
        Assert.True(result.ReadAgain);
    }

    // ---- The last way to start Loadout Bay ----

    [Fact]
    public async Task ASettingsFileIsJudgedAgainByWhatWasReallyWritten()
    {
        const string Hosd = "hdd0:__sysconf/osdmenu/OSDMENU.CNF";
        var old = Latin1(OsdMenu("Loadout Bay|" + BayItem));
        var opl = Latin1(OsdMenu("OPL|" + OplItem));
        Put(Hosd, old);
        _rig.Put("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf");
        _setup = _rig.Bay.Holding(Snapshot(
            LaunchersInfo("1", "fmcb|" + FreeHdBootCnf, "fmcb|" + Hosd),
            new SetupFile(FreeHdBootCnf, null, false, false, null),
            FileOf(Hosd, OsdMenu("Loadout Bay|" + BayItem))) with { Apps = [BayInApps()] });
        Add("OSDMENU.CNF", opl, AddFolder("osdmenu"));
        Add("FREEHDB.CNF", Latin1(MenuText("Loadout Bay|" + BayItem)), AddFolder("FMCB"));
        var plan = await PlanAsync(new Place(PlaceKind.Partition, "__sysconf"));
        Assert.Equal(["FMCB/FREEHDB.CNF", "osdmenu/OSDMENU.CNF"], plan.Files.Select(file => file.Inner));

        // The file with the new way fails, so the other would take the last one.
        _rig.Bay.PathWriteStatus = path => path == FreeHdBootCnf ? BayWire.StatusIo : 0;
        var result = await SendAsync(plan);

        Assert.Contains(
            "Not copied: osdmenu\\OSDMENU.CNF · Loadout Bay could no longer be started: keep this file, or add Loadout Bay to a start-up menu first.",
            result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(old, OnPs2(Hosd));
        Assert.DoesNotContain(Changes(), change => change.Path == Hosd);

        // With it, both go, and what goes are the bytes that were judged.
        _rig.Bay.PathWriteStatus = null;
        File.WriteAllText(Path.Combine(_pc, "osdmenu", "OSDMENU.CNF"), "something else");
        _rig.Bay.PathFolders.Remove("hdd0:__sysconf/FMCB");
        result = await SendAsync(plan);
        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        Assert.Equal(opl, OnPs2(Hosd));
    }

    // An OSDMenu file of these items, each "name|path".
    private static string OsdMenu(params string[] items) => string.Concat(items.Select((item, at) =>
        "name_OSDSYS_ITEM_" + (at + 1) + " = " + item.Split('|')[0] + "\r\npath1_OSDSYS_ITEM_" + (at + 1) + " = " + item.Split('|')[1] + "\r\n"));

    // ---- What it tells ----

    [Fact]
    public async Task ItTellsHowFarItIsAndLearnsTheSpeed()
    {
        Put("mass0:/a.bin", Made(20 * Chunk, 3));
        Add("a.bin", 100 * Chunk);
        var plan = await PlanAsync(Place.Stick);
        _rig.Bay.Takes = (command, _) => command is BayWire.CommandPathWrite or BayWire.CommandPathRead ? TimeSpan.FromSeconds(0.3) : TimeSpan.Zero;

        await SendAsync(plan);

        Assert.All(_told, news => Assert.Equal((CardNewsKind.Busy, "Copying a.bin to the USB stick"), (news.Kind, news.Headline)));
        Assert.Contains(_told, news => news.Detail.StartsWith("First the old a.bin to this PC · ", StringComparison.Ordinal));
        var last = _told[^1];
        Assert.EndsWith(" left", last.Detail, StringComparison.Ordinal);
        Assert.InRange(last.Percent!.Value, 95, 100);

        // 100 pieces at 0.3 s, without the old file's.
        Assert.InRange(_rig.Time.Of(TransferWay.ToStick, 100 * Chunk, 1).TotalSeconds, 29, 32);
        Assert.Contains(_rig.Log.Recent, entry => entry.Contains("Copied a.bin to the USB stick", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ACopyWithAFailureTeachesNoSpeed()
    {
        Add("bad.bin");
        Add("good.bin", 40 * Chunk);
        var plan = await PlanAsync(Place.Stick);
        _rig.Bay.Takes = (command, _) => command == BayWire.CommandPathWrite ? TimeSpan.FromSeconds(0.3) : TimeSpan.Zero;
        _rig.Bay.PathWriteStatus = path => Is(path, "bad.bin") ? BayWire.StatusIo : 0;
        var before = _rig.Time.Of(TransferWay.ToStick, 40 * Chunk, 1);

        await SendAsync(plan);

        Assert.Equal(before, _rig.Time.Of(TransferWay.ToStick, 40 * Chunk, 1));
    }

    [Fact]
    public async Task NoConnectionAndACancelBeforeItSendNothing()
    {
        Add("a.bin");
        var plan = await PlanAsync(CopyRig.Opl);
        _rig.ConnectFails = new LoadoutBayException("Loadout Bay didn't answer.") { Unreachable = true };
        Assert.Equal((CardNewsKind.Error, "Nothing was copied", "Loadout Bay didn't answer."), Said(await SendAsync(plan)));

        _rig.ConnectFails = null;
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();
        Assert.Equal((CardNewsKind.Warn, "Copy stopped", "Nothing was copied."), Said(await SendAsync(plan, ct: cancel.Token)));
    }

    // ---- The scenes of the cuts ----

    // Three files, the first and last in place of old ones with an older .bak, all as fresh as before the first copy.
    private (Dictionary<string, byte[]> Olds, Dictionary<string, byte[]> News) Scene(string root)
    {
        _items.Clear();
        foreach (var path in _rig.Bay.PathFiles.Keys.Where(path => path.StartsWith(root, StringComparison.Ordinal)).ToList())
        {
            _rig.Bay.PathFiles.Remove(path);
        }

        Ready(root);
        if (Directory.Exists(_rig.Kept))
        {
            Directory.Delete(_rig.Kept, recursive: true);
        }

        var olds = new Dictionary<string, byte[]> { ["a.bin"] = Made(Chunk + 1, 11), ["c.bin"] = Made(12, 12) };
        foreach (var (name, bytes) in olds)
        {
            Put(root + name, bytes);
            Put(root + name + ".bak", Made(9, 13));
        }

        return (olds, new() { ["a.bin"] = Add("a.bin", (2 * Chunk) + 1, 21), ["b.bin"] = Add("b.bin", 30, 22), ["c.bin"] = Add("c.bin", 31, 23) });
    }

    // How many files arrived, for certain: all in order, whole. Of the others the old one has its name, and one that lost it is
    // whole on this PC. The one being committed may be anything between, and isn't counted.
    private int Arrived(string root, Dictionary<string, byte[]> olds, Dictionary<string, byte[]> news, bool partsStay, string? committing = null)
    {
        var there = 0;
        var ended = false;
        foreach (var (name, bytes) in news)
        {
            var now = OnPs2(root + name);
            var old = olds.GetValueOrDefault(name);
            if (root + name == committing)
            {
                ended = true;
            }
            else if (Same(now, bytes))
            {
                Assert.False(ended, name + " arrived after one that didn't.");
                there++;
            }
            else
            {
                ended = true;
                Assert.Equal(old, now);
            }

            Assert.True(old is null || Same(now, old) || IsKeptHere(old), "The old " + name + " is lost.");
            Assert.True(partsStay || OnPs2(root + name + ".part") is null, name + ".part was left.");
        }

        Assert.DoesNotContain(KeptHere(), file => file.EndsWith(BackupFiles.Partial, StringComparison.Ordinal));
        return there;
    }

    private static void Stop(CancellationTokenSource source)
    {
        _ = source.CancelAsync();
    }

    private void Forget()
    {
        foreach (var record in Open)
        {
            _rig.Records.Close(record);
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

    // A file whose bytes from an offset on wait for something.
    private sealed class Slow(byte[] bytes, int at, Action waits) : MemoryStream(bytes)
    {
        private bool _waited;

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (!_waited && Position + buffer.Length > at)
            {
                _waited = true;
                waits();
            }

            // The array's read: the span's asks this one again.
            var read = new byte[buffer.Length];
            var count = base.Read(read, 0, read.Length);
            read.AsSpan(0, count).CopyTo(buffer);
            return count;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => ValueTask.FromResult(Read(buffer.Span));
    }

    // A drive that takes nothing.
    private sealed class FullDrive : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer) => throw new IOException("There is not enough space on the disk.", unchecked((int)0x80070070));
    }

    // ---- The older .bak of a save ----

    // It is whole on this PC before the first byte, as it goes from the PS2 with the replace.
    [Theory]
    [InlineData("hdd0:+OPL/", "Mcd001.ps2")]
    [InlineData("mass0:/", "SLOT0.VMC")]
    public async Task TheOlderBakOfASaveIsWholeOnThisPcBeforeTheFirstByte(string root, string name)
    {
        var (old, older) = (Made(30, 5), Made(Chunk + 9, 6));
        Put(root + name, old);
        Put(root + name + ".bak", older);
        var sent = Add(name);
        var (seen, kept) = (0, 0);
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command is BayWire.CommandPathWrite or BayWire.CommandPathCommit)
            {
                seen++;
                kept += IsKeptHere(older) && IsKeptHere(old) && Open.Count == 1 ? 1 : 0;
            }
        };

        var result = await SendAsync(PlaceOf(root));

        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        Assert.True(seen > 0);
        Assert.Equal(seen, kept);
        Assert.Equal(sent, OnPs2(root + name));
        Assert.Equal(old, OnPs2(root + name + ".bak"));
        var copy = Assert.Single(_rig.Copies.Versions(root + name + ".bak", Key, root == "mass0:/" ? PlaceMark.Of(CopyRig.Stick) : PlaceMark.None));
        Assert.True(_rig.Store.AnyUsed([copy.Id], []));
    }

    // One that can't be read to its end, or whose copy on this PC isn't whole by the first byte, keeps the save as it is.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithoutACopyOfTheOlderBakTheSaveStays(bool reads)
    {
        var (old, older) = (Made(30, 5), Made(40, 6));
        Put("hdd0:+OPL/Mcd001.ps2", old);
        Put("hdd0:+OPL/Mcd001.ps2.bak", older);
        Add("Mcd001.ps2");
        var plan = await PlanAsync(CopyRig.Opl);
        _rig.Bay.PathReadStatus = path => !reads && path == "hdd0:+OPL/Mcd001.ps2.bak" ? BayWire.StatusIo : 0;
        _whole = copy => !copy.File.EndsWith(".bak", StringComparison.Ordinal);

        var result = await SendAsync(plan, OnPs2Already.ReplaceWithCopy);

        Assert.NotEqual(CardNewsKind.Ok, result.News.Kind);
        Assert.Equal(reads, result.News.Detail.Contains(FilesTexts.CopyHereChanged("Mcd001.ps2.bak"), StringComparison.Ordinal));
        Assert.Equal(old, OnPs2("hdd0:+OPL/Mcd001.ps2"));
        Assert.Equal(older, OnPs2("hdd0:+OPL/Mcd001.ps2.bak"));
        Assert.Empty(KeptHere());
        Assert.Empty(Open);
    }
}
