using System.Security.Cryptography;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Setup;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>Delete… and its Restore (<see cref="DeleteFiles"/>, <see cref="FilesRunner.DeleteAsync"/>), against a PS2 that can be cut off at every step.</summary>
public sealed partial class DeleteFilesTests : IDisposable
{
    private const string Disk = "hdd0:+OPL/";
    private const string Stick = "mass0:/";
    private const string Card = "mc0:/";
    private const string Lost = "Deleting stopped: the connection to Loadout Bay was lost";
    private const string Launcher = "The PS2's start-up menu starts this file.";

    // A run that waits for ever fails instead.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    private readonly CopyRig _rig = new();
    private readonly List<CardNews> _told = [];
    private SetupSnapshot _setup;
    private Func<FileCopy, bool>? _whole;

    public DeleteFilesTests()
    {
        _setup = Snapshot(_rig.Bay.ConsoleInfo);
        _rig.Bay.PlaceSpaces["hdd0:+OPL"] = new(64L << 30, 4L << 30, 8192, true, 0);
    }

    public void Dispose() => _rig.Dispose();

    // ---- The scene ----

    private string Key => _setup.Info.ConsoleKey!;

    private FilesRunner Runner => new(_rig.Turn, _rig.ConnectAsync, _rig.Copies, _rig.Records, _rig.Time, FilesLimits.Default, _ => { }, _ => true, _rig.Log, _rig.Clock)
    {
        FreeBytes = _ => _rig.Free,
        StillWhole = _whole ?? PcCopies.StillWhole,
    };

    private IReadOnlyList<FilesRecord> Open => [.. _rig.Store.Changes(Key)];

    private void Ready(string root)
    {
        if (root == Card)
        {
            _rig.Bay.Cards[0] = new FakeCard();
        }
    }

    private byte[] Put(string path, int size = 10, int seed = 1)
    {
        var bytes = new byte[size];
        new Random(seed).NextBytes(bytes);
        if (path.StartsWith(Card, StringComparison.Ordinal))
        {
            Folder(path[..path.LastIndexOf('/')]);
            _rig.Bay.Cards[0]!.WithFile(path[Card.Length..], bytes);
        }
        else
        {
            _rig.Folder(path[..path.LastIndexOf('/')]);
            _rig.Bay.PathFiles[path] = bytes;
        }

        return bytes;
    }

    // A folder and those it is in.
    private void Folder(string path)
    {
        if (!path.StartsWith(Card, StringComparison.Ordinal))
        {
            _rig.Folder(path);
            return;
        }

        var names = path[Card.Length..].Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 1; i <= names.Length; i++)
        {
            var folder = string.Join('/', names.Take(i));
            if (_rig.Bay.Cards[0]!.Info(folder) is null)
            {
                _rig.Bay.Cards[0]!.WithFolder(folder);
            }
        }
    }

    private byte[]? OnPs2(string path) =>
        path.StartsWith(Card, StringComparison.Ordinal) ? _rig.Bay.Cards[0]!.File(path[Card.Length..]) : _rig.Bay.PathFiles.GetValueOrDefault(path);

    private bool FolderIsThere(string path) =>
        path.StartsWith(Card, StringComparison.Ordinal) ? _rig.Bay.Cards[0]!.Info(path[Card.Length..]) is not null : _rig.Bay.PathFolders.Contains(path);

    // CFG with two files and an empty folder in it, and BOOT.ELF beside it.
    private Dictionary<string, byte[]> Scene(string root)
    {
        Ready(root);
        var files = new Dictionary<string, byte[]>
        {
            [root + "BOOT.ELF"] = Put(root + "BOOT.ELF", BayWire.FileChunkMaxBytes + 9, 1),
            [root + "CFG/a.cfg"] = Put(root + "CFG/a.cfg", 20, 2),
            [root + "CFG/sub/none"] = Put(root + "CFG/sub/none", 0, 3),
        };
        Folder(root + "CFG/empty");
        return files;
    }

    // Seven files in CFG, two of them an answer of a delete.
    private void Seven(string root)
    {
        Ready(root);
        for (var i = 0; i < 7; i++)
        {
            Put(root + "CFG/" + i, 10, i);
        }

        _rig.Bay.DeletePlacesAReply = 2;
    }

    // A file the guard asks about, which a delete keeps as its .bak.
    private void Asks(string path)
    {
        _rig.Bay.KeepsAsBak = each => each == path;
        _rig.Bay.Verdicts = each => each == path ? new(BayPathClass.Confirm, Launcher) : new(BayPathClass.Free, string.Empty);
        _rig.Bay.Guard = (each, confirmed) =>
            !confirmed && (each == path || path.StartsWith(each + "/", StringComparison.Ordinal)) ? (BayWire.StatusCancelled, Launcher) : (0, string.Empty);
    }

    private static Place PlaceOf(string root) => Place.Of(root)!.Value.Place;

    private Task<DeletePlan> PlanAsync(string root, string inner, params string[] names) => PlanAsync(null, root, inner, names);

    private async Task<DeletePlan> PlanAsync(DeleteAgain? before, string root, string inner, params string[] names) => await Runner.PlanDeleteAsync(
        await _rig.ReadAsync(PlaceOf(root), inner), names, new FilesContext(_setup, null, null), new Hears(_told), CancellationToken.None, before).WaitAsync(Limit);

    private async Task<DeletePlan> AskedAsync(string root, string inner, params string[] names)
    {
        var plan = await PlanAsync(root, inner, names);
        Assert.Null(plan.Refusal);
        Assert.Null(plan.Off);
        Assert.NotNull(plan.Question);
        return plan;
    }

    private Task<FilesResult> DeleteAsync(DeletePlan plan, int choice = 0, CancellationToken ct = default)
    {
        _told.Clear();
        _rig.Bay.PathRequests.Clear();
        return Runner.DeleteAsync(plan, new FileAnswer(0, choice, string.Empty), new Hears(_told), ct).WaitAsync(Limit, CancellationToken.None);
    }

    private async Task<FilesResult> DeleteAsync(string root, params string[] names) => await DeleteAsync(await AskedAsync(root, string.Empty, names));

    // The PS2 looks a big folder over again before its first file goes, for minutes: each look says so and how far it came, and none stands at "0 of 7 files."
    [Theory]
    [InlineData(Stick)]
    [InlineData(Disk)]
    [InlineData(Card)]
    public async Task EachLookBeforeTheFirstFileGoesSaysWhatItDoes(string root)
    {
        Seven(root);
        Put(root + "CFG/sub/x", 10);
        var plan = await AskedAsync(root, string.Empty, "CFG");
        var said = new List<(string At, string Detail)>();
        int Hear(string what, string path)
        {
            if (path.TrimEnd('/').StartsWith(root + "CFG", StringComparison.Ordinal))
            {
                said.Add((what, _told[^1].Detail));
            }

            return 0;
        }

        _rig.Bay.PathListStatus = path => Hear("list", path);
        _rig.Bay.PathTreeStatus = path => Hear("count", path);
        _rig.Bay.PathDeleteStatus = path => Hear("delete", path);
        var result = await DeleteAsync(plan);

        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        var card = root == Card ? " Leave the card in the PS2, and the PS2 on, until it's done." : string.Empty;
        Assert.All(said.Where(each => each.At != "delete").Append(said.First(each => each.At == "delete")), each => Assert.StartsWith("Looking at the folder on the PS2 once more", each.Detail, StringComparison.Ordinal));
        Assert.Contains(("list", "Looking at the folder on the PS2 once more: 7 files so far." + card), said);
        Assert.Contains(said, each => each.At == "count" && each.Detail == "Looking at the folder on the PS2 once more: 6 files so far." + card);
        Assert.DoesNotContain(_told.Skip(_told.FindLastIndex(news => news.Detail.StartsWith("Looking", StringComparison.Ordinal)) + 1), news => news.Files is (0, _));

        // The bar runs without a figure meanwhile, and the figure comes with the first file.
        Assert.All(_told.Where(news => news.Detail.StartsWith("Looking", StringComparison.Ordinal)), news => Assert.Null(news.Percent));
        Assert.Contains(_told, news => news.Percent is > 0);
    }

    private static (CardNewsKind, string, string) Said(FilesResult result) => (result.News.Kind, result.News.Headline, result.News.Detail);

    private string[] KeptHere() => Directory.Exists(_rig.Kept) ? Directory.GetFiles(_rig.Kept, "*", SearchOption.AllDirectories) : [];

    private bool IsKeptHere(byte[] bytes) =>
        KeptHere().Any(file => !file.EndsWith(BackupFiles.Partial, StringComparison.Ordinal) && File.ReadAllBytes(file).AsSpan().SequenceEqual(bytes));

    private string DayFolder(string root) => _rig.Copies.FolderFor(PcCopyKind.Deleted, PlaceOf(root), "x");

    private int Deletes() => _rig.Bay.PathRequests.Count(request => request.Command == BayWire.CommandPathDelete);

    private void AssertNothingDeleted(FilesResult result, Dictionary<string, byte[]> files)
    {
        Assert.Contains("othing was deleted", result.News.Headline + result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(0, Deletes());
        Assert.All(files, file => Assert.Equal(file.Value, OnPs2(file.Key)));
        Assert.Empty(KeptHere());
        Assert.Empty(Open);
        Assert.Equal((null, null), (result.Restore, result.ShowOnPc));
    }

    // ---- Which choices ----

    [Theory]
    [InlineData((1L << 30) - 1, 1)]
    [InlineData(1L << 30, 2)]
    [InlineData((1L << 30) + 1, 2)]
    public async Task FromAGigabyteOnItMayGoWithoutACopy(long size, int choices)
    {
        _rig.PutSize(Disk + "film.mkv", size);

        var plan = await AskedAsync(Disk, string.Empty, "film.mkv");

        Assert.Equal(choices == 1 ? [DeleteWay.CopyFirst] : new[] { DeleteWay.CopyFirst, DeleteWay.WithoutCopy }, plan.Answers);
        Assert.Equal((choices == 1 ? CardQuestionKind.Question : CardQuestionKind.Warn, true), (plan.Question!.Kind, plan.Question.CancelIsDefault));
        Assert.Equal(
            choices == 1 ? [] : ["Copy it to this PC, then delete it (about 6 minutes)", "Delete it without a copy: it's gone for good"], plan.Question.Choices);
        Assert.Equal(("_Delete", choices == 1), (plan.Question.Confirm, plan.Question.Show is null));
        var note = "The copy goes to " + DayFolder(Disk) + ".";
        Assert.Equal((note, false), (plan.Question.Note, plan.Question.NoteWarns));
        if (plan.Question.Show is { } show)
        {
            Assert.Equal("This is 1 GB. Choose whether Loadout keeps a copy on this PC first.", plan.Question.Body);
            Assert.Equal((note, false, true, "_Delete"), show(FileAnswer.Yes) is var copy ? (copy.Note, copy.NoteWarns, copy.CanConfirm, copy.Confirm) : default);
            Assert.Equal((string.Empty, true, "_Delete for good"), show(new FileAnswer(0, 1, string.Empty)) is var gone ? (gone.Note, gone.CanConfirm, gone.Confirm) : default);
        }
    }

    // 10 minutes from the stick at 485,000 bytes a second and 0.25 s a file.
    [Theory]
    [InlineData(290_878_000L, 1)]
    [InlineData(290_880_000L, 2)]
    public async Task OnTheStickAlsoFromTenMinutesOn(long size, int choices)
    {
        _rig.PutSize(Stick + "film.mkv", size);
        _rig.PutSize(Disk + "film.mkv", size);

        Assert.Equal(choices, (await AskedAsync(Stick, string.Empty, "film.mkv")).Answers.Count);
        Assert.Single((await AskedAsync(Disk, string.Empty, "film.mkv")).Answers);
    }

    [Theory]
    [InlineData(Disk, "VMC", "VMC/A.bin")]
    [InlineData(Disk, "old", "old/VMC/A.bin")]
    [InlineData(Stick, "VMC", "VMC/A.bin")]
    public async Task SavesNeverGoWithoutACopy(string root, string name, string file)
    {
        _rig.PutSize(root + file, 3L << 30);

        var plan = await AskedAsync(root, string.Empty, name);

        Assert.Equal([DeleteWay.CopyFirst], plan.Answers);
        Assert.Empty(plan.Question!.Choices);
    }

    [Fact]
    public async Task WhatCantBeCopiedGoesOnlyWithoutACopyAndNeverWithSaves()
    {
        _rig.PutSize(Disk + "Movies/film.mkv", 5L << 30);
        Put(Disk + "Movies/a.txt");

        var plan = await AskedAsync(Disk, string.Empty, "Movies");

        const string Cant = "Loadout can't copy all of it to this PC first, as Movies/film.mkv is 4 GB or more";
        Assert.Equal([DeleteWay.WithoutCopy], plan.Answers);
        Assert.Empty(plan.Question!.Choices);
        Assert.Equal(("Delete Movies for good?", Cant + ", so nothing brings it back.", "_Delete for good"), (plan.Question.Title, plan.Question.Body, plan.Question.Confirm));
        Assert.Equal((CardQuestionKind.Warn, true), (plan.Question.Kind, plan.Question.Destructive));
        Put(Disk + "Movies/VMC/A.bin");
        Assert.Equal(
            "This folder can't be deleted here: " + Cant + ", and Movies/VMC/A.bin may hold saves. Delete Movies/film.mkv by itself first.",
            (await PlanAsync(Disk, string.Empty, "Movies")).Off);

        // The file by itself, and two items.
        var film = (await AskedAsync(Disk, "Movies", "film.mkv")).Question!;
        Assert.Equal(("Delete film.mkv for good?", "Loadout can't copy it to this PC first, as it is 4 GB or more, so nothing brings it back."), (film.Title, film.Body));
        var both = (await AskedAsync(Disk, "Movies", "film.mkv", "a.txt")).Question!;
        Assert.Equal(
            ("Delete 2 items for good?", "Loadout can't copy all of them to this PC first, as film.mkv is 4 GB or more, so nothing brings them back."), (both.Title, both.Body));
        Assert.StartsWith("These can't be deleted here: Loadout can't copy all of them ", (await PlanAsync(Disk, "Movies", "film.mkv", "VMC")).Off, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheQuestionSaysWhereTheCopyGoesAndWhatIsDeleted()
    {
        Put(Disk + "APPS/wLE/BOOT.ELF", 1_258_291);
        Put(Disk + "APPS/wLE/CFG/a", 100);
        Put(Disk + "APPS/wLE/CFG/b", 100);
        Folder(Disk + "APPS/wLE/none");

        var question = (await AskedAsync(Disk, "APPS/wLE", "BOOT.ELF", "CFG", "none")).Question!;

        Assert.Equal("Delete 3 items from the PS2?", question.Title);
        Assert.Equal(["BOOT.ELF · 1.2 MB", "CFG · a folder, 2 files, 200 bytes", "none · an empty folder"], question.Items.Order(StringComparer.Ordinal));
        Assert.Equal(
            "Loadout copies them to this PC first, then deletes them from wLE in +OPL. Put them back, beside the result, undoes it.", question.Body);
        Assert.Equal(("The copies go to " + Path.Combine(DayFolder(Disk), "APPS", "wLE") + ".", false), (question.Note, question.NoteWarns));
        Assert.Equal((CardQuestionKind.Question, true, "_Delete", "Cancel"), (question.Kind, question.CancelIsDefault, question.Confirm, question.Cancel));
    }

    // Nothing in it to copy, so no copy is promised; Put it back makes the folder again.
    [Theory]
    [InlineData("none", "There are no files in it to copy to this PC first, so Loadout only deletes it from wLE in +OPL. Put it back, beside the result, undoes it.")]
    [InlineData("none,other", "There are no files in them to copy to this PC first, so Loadout only deletes them from wLE in +OPL. Put them back, beside the result, undoes it.")]
    public async Task AnEmptyFoldersQuestionPromisesNoCopy(string names, string body)
    {
        Folder(Disk + "APPS/wLE/none");
        Folder(Disk + "APPS/wLE/other/in");

        var plan = await AskedAsync(Disk, "APPS/wLE", names.Split(','));

        Assert.Equal((body, string.Empty, "_Delete"), (plan.Question!.Body, plan.Question.Note, plan.Question.Confirm));
        Assert.Equal([DeleteWay.CopyFirst], plan.Answers);
    }

    // Where an older .bak goes without a copy, Put it back doesn't undo all of it.
    [Theory]
    [InlineData("x.elf", "Put it back, beside the result, brings back what was copied.")]
    [InlineData("x.elf,x.elf.bak", "Put them back, beside the result, undoes it.")]
    [InlineData("y.elf", "Put it back, beside the result, undoes it.")]
    public async Task WhereAnOlderBakGoesPutItBackIsntSaidToUndoIt(string names, string says)
    {
        foreach (var name in new[] { "x.elf", "x.elf.bak", "y.elf" })
        {
            Put(Disk + "X/" + name);
        }

        Asks(Disk + "X/x.elf");

        Assert.EndsWith(says, (await AskedAsync(Disk, "X", names.Split(','))).Question!.Body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(39_000_000, "undoes it.")]
    [InlineData(100_000_000, "The copy takes about 3 minutes, as the PS2's USB ports are slow.")]
    public async Task OnTheStickTheBodySaysTheTime(long size, string says)
    {
        _rig.PutSize(Stick + "a.bin", size);

        Assert.EndsWith(says, (await AskedAsync(Stick, string.Empty, "a.bin")).Question!.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OplsOwnFoldersSayWhatOplLoses()
    {
        foreach (var file in new[] { "VMC/A.bin", "VMC/B.bin", "ART/A.png", "CFG/A.cfg", "mine/A.cfg" })
        {
            Put(Disk + file);
        }

        var question = (await AskedAsync(Disk, string.Empty, "VMC", "ART", "CFG", "mine")).Question!;

        Assert.Equal(
            ["ART · the covers OPL shows", "CFG · each game's OPL settings", "VMC · OPL's memory cards: the saves of 2 games", "mine · a folder, 1 file, 10 bytes"],
            question.Items.Order(StringComparer.Ordinal));
        Assert.Equal(CardQuestionKind.Warn, question.Kind);

        // On the stick they are folders like any other, but that saves are copied.
        Put(Stick + "ART/A.png");
        var onStick = (await AskedAsync(Stick, string.Empty, "ART")).Question!;
        Assert.Equal((CardQuestionKind.Question, "ART · a folder, 1 file, 10 bytes"), (onStick.Kind, Assert.Single(onStick.Items)));
    }

    [Fact]
    public async Task AFileALauncherStartsAsksFirstAndTellsOfItsBak()
    {
        Put(Disk + "X/OPNPS2LD.ELF");
        Put(Disk + "X/OPNPS2LD.ELF.bak");
        Asks(Disk + "X/OPNPS2LD.ELF");
        const string Kept = "The PS2's start-up menu starts this file. Its menu item stops working; the PS2 keeps the file as OPNPS2LD.ELF.bak.";

        var file = (await AskedAsync(Disk, "X", "OPNPS2LD.ELF")).Question!;
        var folder = (await AskedAsync(Disk, string.Empty, "X")).Question!;

        Assert.Equal(["OPNPS2LD.ELF · 10 bytes · " + Kept, "The older OPNPS2LD.ELF.bak goes without a copy: OPNPS2LD.ELF takes its place"], file.Items);
        Assert.Equal(["X · a folder, 2 files, 20 bytes", "X/OPNPS2LD.ELF · " + Kept], folder.Items);
        Assert.Equal((CardQuestionKind.Warn, CardQuestionKind.Warn), (file.Kind, folder.Kind));
    }

    [Fact]
    public async Task OneItemLoadoutBayNeverChangesTurnsAllOff()
    {
        Put(Disk + "a");
        Put(Disk + "b");
        _rig.Bay.Guard = (path, _) => path.EndsWith("/b", StringComparison.Ordinal) ? (BayWire.StatusAccessDenied, "Loadout Bay keeps itself here.") : (0, string.Empty);

        Assert.Equal("b can't be deleted: Loadout Bay keeps itself here.", (await PlanAsync(Disk, string.Empty, "a", "b")).Off);
        Assert.Equal("Loadout Bay keeps itself here.", (await PlanAsync(Disk, string.Empty, "b")).Off);
        Assert.Null((await PlanAsync(Disk, string.Empty, "a")).Off);
    }

    // What a PC marked read-only on the stick, itself or in a folder: the delete is off before anything goes, and where the mark is
    // is told.
    [Theory]
    [InlineData("a.bin", "a.bin", "a.bin")]
    [InlineData("T", "T/sub/x.bin", "sub/x.bin in T")]
    [InlineData("T", "T/sub", "sub in T")]
    [InlineData("T", "T", "T")]
    [InlineData("T", "T/Pok%C3%A9mon.bin", "Pok\u00E9mon.bin in T")]
    public async Task WhatIsMarkedReadOnlyOnTheStickStaysAndSaysSo(string selected, string marked, string named)
    {
        Put(Stick + "a.bin");
        Put(Stick + "b.bin");
        Put(Stick + "T/sub/x.bin");
        Put(Stick + "T/Pok%C3%A9mon.bin");
        _rig.Bay.MarkedReadOnly.Add(Stick + marked);
        var off = named + " is marked read-only on the USB stick, so the PS2 can't delete it. Take the mark off on a PC, then try again.";

        Assert.Equal(off, (await PlanAsync(Stick, string.Empty, selected)).Off);
        Assert.Equal(off, (await PlanAsync(Stick, string.Empty, "b.bin", selected)).Off);
        Assert.Null((await PlanAsync(Stick, string.Empty, "b.bin")).Off);

        // Marked since the question: Loadout Bay's own refusal, in the same words.
        using var bay = await _rig.ConnectAsync(CancellationToken.None);
        var ex = await Assert.ThrowsAsync<BayGuardException>(() => bay.DeletePathAsync(Stick + selected, confirmed: true, CancellationToken.None));
        Assert.Equal((off, off, BayPathClass.Never), (ex.Message, ex.Reason, ex.Class));
    }

    // Marked on a PC once the question stood: its own words, not that it changed. The size it has is the same.
    [Theory]
    [InlineData("a.bin", "a.bin", "a.bin")]
    [InlineData("T", "T/sub/x.bin", "sub/x.bin in T")]
    public async Task WhatIsMarkedAfterTheQuestionSaysSo(string selected, string marked, string named)
    {
        Put(Stick + "a.bin");
        Put(Stick + "T/sub/x.bin");
        var plan = await AskedAsync(Stick, string.Empty, selected);
        _rig.Bay.MarkedReadOnly.Add(Stick + marked);

        Assert.Equal(
            (CardNewsKind.Error, "Loadout Bay couldn't delete " + selected,
                named + " is marked read-only on the USB stick, so the PS2 can't delete it. Take the mark off on a PC, then try again. Nothing was deleted."),
            Said(await DeleteAsync(plan)));
        Assert.NotNull(OnPs2(Stick + marked));
        Assert.Empty(KeptHere());
        Assert.Empty(Open);
    }

    // Several files, some of which nobody could read: the news says how many have a copy, in a folder too.
    [Fact]
    public async Task TheNewsSaysHowManyHaveACopy()
    {
        foreach (var name in new[] { "a", "b", "c", "T/d", "T/e" })
        {
            Put(Stick + name);
        }

        var end = new DeleteEnd(await PlanAsync(Stick, string.Empty, "a", "b", "c", "T")) { Copied = true, Gone = ["a", "b", "c", "T"], Copies = (5, 5), Folder = @"C:\Copies" };
        Assert.Equal("Their copies are on this PC, in C:\\Copies.", FilesTexts.Deleted(end).Detail);
        Assert.Equal(
            "The copies of 3 of the 5 files are on this PC, in C:\\Copies. a and T/d couldn't be read and are gone for good.", FilesTexts.Deleted(end with { Given = ["a", "T/d"], Copies = (3, 5) }).Detail);
    }

    [Fact]
    public async Task TheLastWayToStartLoadoutBayIsOff()
    {
        _setup = _rig.Bay.Holding(Snapshot(
            LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, MenuText("Loadout Bay|hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf"))) with
        {
            Apps = [BayInApps()],
        });
        Put(Disk + "APPS/Loadout-Bay/loadout-bay.elf");
        Put(Disk + "APPS/other/x.elf");

        Assert.Equal(FilesTexts.LastWay, (await PlanAsync(Disk, "APPS", "Loadout-Bay", "other")).Off);
        Assert.Equal(FilesTexts.LastWay, (await PlanAsync(Disk, string.Empty, "APPS")).Off);
        Assert.Null((await PlanAsync(Disk, "APPS", "other")).Off);
    }

    // The memory card with the menu may be out: what starts it isn't known then, and nothing more is refused.
    [Fact]
    public async Task WithNoStartupMenuInSightTheQuestionAboutLoadoutBaySaysWhichCardsItLookedAt()
    {
        const string Said = "Loadout looked only at the memory cards that are in the PS2 now. If you also start the PS2 with another card, keep Loadout Bay.";
        _setup = _rig.Bay.Holding(Snapshot(LaunchersInfo("1")) with { Apps = [BayInApps()] });
        Put(Disk + "APPS/Loadout-Bay/loadout-bay.elf");
        Put(Disk + "APPS/other/x.elf");

        async Task<string> NoteAsync(string inner, params string[] names) => (await AskedAsync(Disk, inner, names)).Question!.Note;
        Assert.EndsWith(" " + Said, await NoteAsync("APPS", "Loadout-Bay"), StringComparison.Ordinal);
        Assert.StartsWith("The copies go to ", await NoteAsync("APPS", "Loadout-Bay"), StringComparison.Ordinal);
        Assert.EndsWith(Said, await NoteAsync("APPS/Loadout-Bay", "loadout-bay.elf"), StringComparison.Ordinal);
        Assert.EndsWith(Said, await NoteAsync(string.Empty, "APPS"), StringComparison.Ordinal);
        Assert.DoesNotContain(Said, await NoteAsync("APPS", "other"), StringComparison.Ordinal);

        // A menu in sight tells what it starts.
        _setup = _rig.Bay.Holding(Snapshot(
            LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, MenuText("Loadout Bay|mass:/loadout-bay.elf"))) with { Apps = [BayInApps()] });
        Assert.DoesNotContain(Said, await NoteAsync("APPS", "Loadout-Bay"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASaveOnACardIsDeletedOnTheMemoryCardsTab()
    {
        Ready(Card);
        Put(Card + "BASLUS/icon.sys");
        Put(Card + "BASLUS/sub/x");
        Put(Card + "MINE/x");
        const string Off = "Saves are deleted on the Memory cards tab, which keeps a backup you can restore.";

        Assert.Equal(Off, (await PlanAsync(Card, string.Empty, "MINE", "BASLUS")).Off);
        Assert.Equal(Off, (await PlanAsync(Card, "BASLUS", "sub")).Off);
        Assert.Equal(Off, (await PlanAsync(Card, "BASLUS/sub", "x")).Off);
        var mine = (await AskedAsync(Card, string.Empty, "MINE")).Question!;
        Assert.Equal(CardQuestionKind.Warn, mine.Kind);
        Assert.Contains("Leave the card in the PS2", mine.Body, StringComparison.Ordinal);
        Assert.Single(mine.Items);
    }

    [Fact]
    public async Task UnfinishedCopiesGoWithoutACopyAndItSaysSo()
    {
        Put(Disk + "a.part");
        Put(Disk + "X/b.part");
        Sending(Disk + "a");
        Sending(Disk + "X/b");
        var plan = await AskedAsync(Disk, string.Empty, "a.part", "X");

        Assert.Equal("These are only unfinished copies, so Loadout keeps no copy of them.", plan.Question!.Body);
        Assert.Equal((CardNewsKind.Ok, "Deleted 2 items from +OPL", "They're gone from the PS2."), Said(await DeleteAsync(plan)));
        Assert.Empty(KeptHere());

        // With one other file all is copied.
        Put(Disk + "a.part");
        Put(Disk + "b.txt");
        Assert.Equal([DeleteWay.CopyFirst], (await AskedAsync(Disk, string.Empty, "a.part", "b.txt")).Answers);
    }

    [Fact]
    public async Task WithoutRoomOnThisPcOnlyADeleteWithoutACopyGoes()
    {
        _rig.Free = 4096;
        Put(Disk + "a", 4097);
        var refused = (await PlanAsync(Disk, string.Empty, "a")).Refusal!.News;
        Assert.StartsWith("There isn't room on this PC's drive ", refused.Headline, StringComparison.Ordinal);
        Assert.Equal(
            (CardNewsKind.Error, "The copy needs 8 KB, and 4 KB is free there. Nothing was deleted. Make room there, or choose another files backups folder in Settings."),
            (refused.Kind, refused.Detail));

        _rig.PutSize(Disk + "big", 2L << 30);
        var big = (await AskedAsync(Disk, string.Empty, "big")).Question!;
        Assert.Equal((false, true), (big.Show!(new FileAnswer(0, 0, string.Empty)).CanConfirm, big.Show(new FileAnswer(0, 1, string.Empty)).CanConfirm));
        Assert.True(big.NoteWarns);
    }

    // ---- What is deleted ----

    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    [InlineData(Card)]
    public async Task EveryFileIsWholeOnThisPcAndTheRecordOpenBeforeTheFirstDelete(string root)
    {
        var files = Scene(root);
        var plan = await AskedAsync(root, string.Empty, "BOOT.ELF", "CFG");
        var seen = new List<FilesRecord>();
        var before = new List<uint>();
        _rig.Bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathDelete)
            {
                Assert.All(files.Values, bytes => Assert.True(IsKeptHere(bytes)));
                Assert.DoesNotContain(KeptHere(), file => file.EndsWith(BackupFiles.Partial, StringComparison.Ordinal));
                Assert.Equal(BayWire.CommandPathTree, before[^1]);
                var record = Assert.Single(Open);
                Assert.Equal((FilesChange.Delete, path, plan.From.Mark), (record.Change, record.Ps2Path, record.Mark));
                Assert.NotNull(record.Batch);
                seen.Add(record);
            }

            before.Add(command);
        };

        var result = await DeleteAsync(plan);

        Assert.All(files.Keys, path => Assert.Null(OnPs2(path)));
        Assert.False(FolderIsThere(root + "CFG"));
        Assert.Empty(Open);
        var (file, folder) = (seen.Single(record => record.Files is null), seen.Single(record => record.Files is not null));
        var boot = files[root + "BOOT.ELF"];
        Assert.Equal(((long?)boot.Length, Convert.ToHexStringLower(SHA256.HashData(boot))), (file.OldSize, file.OldSha256));
        Assert.Equal((2, null, file.Batch), (folder.Files, folder.OldSize, folder.Batch));
        Assert.Equal((CardNewsKind.Ok, "Deleted 2 items from " + PlaceOf(root).InWords, "Their copies are on this PC, in " + plan.PcFolder + "."), Said(result));
        Assert.Equal((plan.PcFolder, file.Batch, true), (result.ShowOnPc, result.Restore!.Batch, result.ReadAgain));
        Assert.True(Directory.Exists(Path.Combine(plan.PcFolder!, "CFG", "empty")));
        Assert.Equal("Copying to this PC before deleting", _told[0].Headline);
        Assert.Contains(_told, news => news.Headline == "Deleting 2 items from " + PlaceOf(root).InWords);
        var kept = _rig.Copies.Batch(result.Restore!.Batch)!.Files;
        Assert.Equal(files.Keys.Order(StringComparer.Ordinal), kept.Select(copy => copy.Ps2Path).Order(StringComparer.Ordinal));
        Assert.All(kept, copy => Assert.Equal(files[copy.Ps2Path], File.ReadAllBytes(copy.File)));
    }

    [Fact]
    public async Task OneFileShowsItsCopyAndTheNextIsSelected()
    {
        foreach (var name in new[] { "a", "b", "c" })
        {
            Put(Disk + name);
        }

        var result = await DeleteAsync(Disk, "b");
        Assert.Equal((CardNewsKind.Ok, "Deleted b from +OPL", "Its copy is on this PC, in " + DayFolder(Disk) + "."), Said(result));
        Assert.Equal((Path.Combine(DayFolder(Disk), "b"), "c"), (result.ShowOnPc, result.Select));
        Assert.Equal("a", (await DeleteAsync(Disk, "c")).Select);
        Assert.Null((await DeleteAsync(Disk, "a")).Select);
    }

    [Fact]
    public async Task WithoutACopyNothingIsOnThisPcAndTheWordsSaySo()
    {
        _rig.PutSize(Disk + "Movies/film.mkv", 2L << 30);
        Put(Disk + "Movies/a");
        var plan = await AskedAsync(Disk, string.Empty, "Movies");
        var records = new List<FilesRecord>();
        _rig.Bay.BeforePathRequest = (command, _) => records.AddRange(command == BayWire.CommandPathDelete ? Open : []);

        var result = await DeleteAsync(plan, choice: 1);

        Assert.Equal((CardNewsKind.Ok, "Deleted Movies from +OPL", "It's gone from the PS2."), Said(result));
        Assert.Equal((null, null), (result.ShowOnPc, result.Restore));
        Assert.Empty(KeptHere());
        Assert.DoesNotContain(_rig.Bay.PathRequests, request => request.Command == BayWire.CommandPathRead);
        Assert.Equal((null, 2), (Assert.Single(records).Batch, records[0].Files));
        Assert.False(FolderIsThere(Disk + "Movies"));
    }

    [Fact]
    public async Task WithoutACopyAFolderThatChangedStaysToo()
    {
        _rig.PutSize(Disk + "Movies/film.mkv", 2L << 30);
        var plan = await AskedAsync(Disk, string.Empty, "Movies");
        Put(Disk + "Movies/new");

        var result = await DeleteAsync(plan, choice: 1);

        Assert.Equal((CardNewsKind.Warn, "Movies changed since Loadout read it", "Nothing was deleted. Try again."), Said(result));
        Assert.Equal(0, Deletes());
    }

    // What the question says of the older .bak, the result says too.
    [Theory]
    [InlineData("x.elf", "1 file stays on the PS2 as a .bak file, in place of an older one.")]
    [InlineData("x.elf,y.elf", "2 files stay on the PS2 as .bak files, 1 in place of an older one.")]
    [InlineData("y.elf", "1 file stays on the PS2 as a .bak file.")]
    public async Task TheResultSaysThatAnOlderBakWasReplaced(string names, string says)
    {
        foreach (var name in new[] { "x.elf", "x.elf.bak", "y.elf" })
        {
            Put(Disk + name);
        }

        _rig.Bay.KeepsAsBak = path => path.EndsWith(".elf", StringComparison.Ordinal);
        _rig.Bay.Verdicts = path => _rig.Bay.KeepsAsBak(path) ? new(BayPathClass.Confirm, Launcher) : new(BayPathClass.Free, string.Empty);
        _rig.Bay.Guard = (path, confirmed) => !confirmed && _rig.Bay.KeepsAsBak(path) ? (BayWire.StatusCancelled, Launcher) : (0, string.Empty);
        Assert.EndsWith(". " + says, (await DeleteAsync(Disk, names.Split(','))).News.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnEmptyFolderPutBackSaysNothingOfCopies()
    {
        Folder(Disk + "Empty");
        var plan = await RestorePlanAsync((await DeleteAsync(Disk, "Empty")).Restore!);
        Assert.Equal((CardNewsKind.Ok, "Put back Empty in +OPL", string.Empty), Said(await RestoreAsync(plan)));
    }

    // The yes goes only with what the question asked about; a file that asks is kept as its .bak, and its older .bak, selected
    // too, goes before it.
    [Fact]
    public async Task OnlyWhatTheQuestionAskedAboutGoesConfirmedAndAKeptFileIsTold()
    {
        foreach (var root in new[] { Disk, Stick })
        {
            var file = Put(root + "x.elf", 11, 5);
            var bak = Put(root + "x.elf.bak", 12, 6);
            Put(root + "a");
            Asks(root + "x.elf");

            var result = await DeleteAsync(root, "a", "x.elf", "x.elf.bak");

            Assert.EndsWith(" 1 file stays on the PS2 as a .bak file.", result.News.Detail, StringComparison.Ordinal);
            var deletes = _rig.Bay.PathRequests.Where(request => request.Command == BayWire.CommandPathDelete).ToList();
            Assert.Equal(root + "x.elf.bak", deletes[0].Path);
            Assert.Equal(3, deletes.Count);
            Assert.All(deletes, delete => Assert.Equal(delete.Path == root + "x.elf", (delete.Flags & BayWire.PathFlagConfirmed) != 0));
            Assert.Equal(file, OnPs2(root + "x.elf.bak"));
            Assert.True(IsKeptHere(file) && IsKeptHere(bak));
            Assert.Empty(Open);
        }
    }

    // An older .bak the question didn't tell of doesn't go for the file kept as one.
    [Fact]
    public async Task ABakThatCameSinceStays()
    {
        Put(Stick + "x.elf");
        Asks(Stick + "x.elf");
        var plan = await AskedAsync(Stick, string.Empty, "x.elf");
        byte[]? bak = null;
        _whole = _ =>
        {
            bak = Put(Stick + "x.elf.bak", 5, 5);
            return true;
        };

        var result = await DeleteAsync(plan);

        Assert.Equal("x.elf changed while Loadout copied it", result.News.Headline);
        Assert.Equal(bak, OnPs2(Stick + "x.elf.bak"));
        Assert.Equal(0, Deletes());
    }

    [Fact]
    public async Task AllOnACardGoesConfirmed()
    {
        Scene(Card);

        await DeleteAsync(Card, "BOOT.ELF", "CFG");

        Assert.Equal(2, Deletes());
        Assert.All(
            _rig.Bay.PathRequests.Where(request => request.Command == BayWire.CommandPathDelete),
            request => Assert.NotEqual(0u, request.Flags & BayWire.PathFlagConfirmed));
    }

    // ---- What stops it before the first delete ----

    [Theory]
    [InlineData(Disk, "size")]
    [InlineData(Disk, "gone")]
    [InlineData(Disk, "nested")]
    [InlineData(Stick, "size")]
    [InlineData(Stick, "nested")]
    [InlineData(Card, "nested")]
    public async Task WhatChangedSinceTheQuestionIsNotDeleted(string root, string change)
    {
        var files = Scene(root);
        var plan = await AskedAsync(root, string.Empty, "BOOT.ELF", "CFG");
        if (change == "size")
        {
            files[root + "BOOT.ELF"] = Put(root + "BOOT.ELF", 5, 9);
        }
        else if (change == "gone")
        {
            _rig.Bay.PathFiles.Remove(root + "BOOT.ELF");
            files.Remove(root + "BOOT.ELF");
        }
        else
        {
            files[root + "CFG/sub/new"] = Put(root + "CFG/sub/new", 5, 9);
        }

        var result = await DeleteAsync(plan);

        AssertNothingDeleted(result, files);
        Assert.Equal((CardNewsKind.Warn, "Nothing was deleted. Check the files and try again.", true), (result.News.Kind, result.News.Detail, result.ReadAgain));
        Assert.EndsWith(" changed since Loadout read it", result.News.Headline, StringComparison.Ordinal);
        Assert.DoesNotContain(_rig.Bay.PathRequests, request => request.Command == BayWire.CommandPathRead);
    }

    // W25: what changed while the others were copied, seen by the count right before the delete.
    [Theory]
    [InlineData(Disk, "CFG/sub/new", 5)]
    [InlineData(Disk, "CFG/sub/new", 0)]
    [InlineData(Disk, "CFG/a.cfg", 21)]
    [InlineData(Stick, "CFG/sub/new", 5)]
    [InlineData(Card, "CFG/sub/new", 0)]
    public async Task WhatChangedWhileItWasCopiedIsNotDeleted(string root, string path, int size)
    {
        var files = Scene(root);
        var plan = await AskedAsync(root, string.Empty, "CFG");
        _whole = copy =>
        {
            files[root + path] = Put(root + path, size, 9);
            return PcCopies.StillWhole(copy);
        };

        var result = await DeleteAsync(plan);

        AssertNothingDeleted(result, files);
        Assert.Equal((CardNewsKind.Warn, "CFG changed while Loadout copied it", "Nothing was deleted. Try again."), Said(result));
    }

    // The stick changed on a PC, with as many files and bytes as before: the names tell.
    [Fact]
    public async Task OnTheStickTheNamesAreLookedAtOnceMore()
    {
        var files = Scene(Stick);
        var plan = await AskedAsync(Stick, string.Empty, "CFG");
        _whole = copy =>
        {
            if (_rig.Bay.PathFiles.Remove(Stick + "CFG/a.cfg"))
            {
                files.Remove(Stick + "CFG/a.cfg");
                files[Stick + "CFG/other"] = Put(Stick + "CFG/other", 20, 9);
            }

            return PcCopies.StillWhole(copy);
        };

        AssertNothingDeleted(await DeleteAsync(plan), files);
    }

    [Theory]
    [InlineData("before")]
    [InlineData("while copied")]
    [InlineData("once copied")]
    public async Task AnotherStickIsLeftAsItIs(string when)
    {
        var files = Scene(Stick);
        var plan = await AskedAsync(Stick, string.Empty, "BOOT.ELF", "CFG");
        if (when == "before")
        {
            _rig.PutIn(CopyRig.AnotherStick);
        }
        else if (when == "while copied")
        {
            _rig.Bay.BeforePathRequest = (command, _) =>
            {
                if (command == BayWire.CommandPathRead)
                {
                    _rig.PutIn(CopyRig.AnotherStick);
                }
            };
        }
        else
        {
            _whole = _ =>
            {
                _rig.PutIn(CopyRig.AnotherStick);
                return true;
            };
        }

        var result = await DeleteAsync(plan);

        AssertNothingDeleted(result, files);
        Assert.Equal((CardNewsKind.Warn, "The USB stick in the PS2 changed since Loadout read it"), (result.News.Kind, result.News.Headline));
    }

    // Another stick only while a file was read, the first one back before the delete: that copy isn't of the file that would go.
    [Fact]
    public async Task ACopyReadFromAnotherStickIsNone()
    {
        var files = Scene(Stick);
        var plan = await AskedAsync(Stick, string.Empty, "BOOT.ELF", "CFG");
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathRead)
            {
                _rig.PutIn(CopyRig.AnotherStick);
            }
        };
        _whole = _ =>
        {
            _rig.Bay.BeforePathRequest = null;
            _rig.PutIn(CopyRig.Stick);
            return true;
        };

        AssertNothingDeleted(await DeleteAsync(plan), files);
    }

    [Fact]
    public async Task AnotherCardIsLeftAsItIs()
    {
        var files = Scene(Card);
        var plan = await AskedAsync(Card, string.Empty, "BOOT.ELF", "CFG");
        var card = _rig.Bay.Cards[0];
        _whole = _ =>
        {
            _rig.Bay.SwapCard(0, card);
            return true;
        };

        AssertNothingDeleted(await DeleteAsync(plan), files);
    }

    [Fact]
    public async Task OnAnotherPs2NothingIsDeleted()
    {
        var files = Scene(Disk);
        var plan = await AskedAsync(Disk, string.Empty, "CFG");

        AssertNothingDeleted(await DeleteAsync(plan with { Setup = _setup with { Info = _setup.Info with { ConsoleKey = "another" } } }), files);
    }

    [Fact]
    public async Task AFileThatDoesntReadLeavesAllAsItIs()
    {
        var files = Scene(Disk);
        var plan = await AskedAsync(Disk, string.Empty, "BOOT.ELF", "CFG");
        _rig.Bay.FailReads(Disk + "CFG/a.cfg", 0);

        var result = await DeleteAsync(plan);

        AssertNothingDeleted(result, files);
        Assert.Equal((CardNewsKind.Error, "Nothing was deleted", "The PS2 can't read CFG/a.cfg to its end, so Loadout couldn't copy it to this PC first."), Said(result));
    }

    // This PC's copy changed, or went, before the delete.
    [Fact]
    public async Task ACopyThatIsNotWholeAnyMoreStopsIt()
    {
        var files = Scene(Disk);
        var plan = await AskedAsync(Disk, string.Empty, "CFG");
        _whole = copy => !copy.Ps2Path.EndsWith("none", StringComparison.Ordinal);

        var result = await DeleteAsync(plan);

        AssertNothingDeleted(result, files);
        Assert.Equal(
            (CardNewsKind.Error, "Loadout couldn't keep a copy on this PC", "This PC's copy of none changed before it was deleted from the PS2. Nothing was deleted."),
            Said(result));
    }

    [Fact]
    public async Task ThisPcsDriveFullLeavesAllAsItIs()
    {
        var files = Scene(Disk);
        var plan = await AskedAsync(Disk, string.Empty, "BOOT.ELF", "CFG");
        _rig.ThroughKept = _ => new FullDrive();

        var result = await DeleteAsync(plan);

        AssertNothingDeleted(result, files);
        Assert.StartsWith("There isn't room on ", result.News.Headline, StringComparison.Ordinal);
        Assert.EndsWith(" Make room there, or choose another files backups folder in Settings.", result.News.Detail, StringComparison.Ordinal);
    }

    // Row 16: wherever a listing ends early, but in the delete's own, nothing is deleted.
    [Fact]
    public async Task AListingThatEndsEarlyDeletesNothing()
    {
        var files = Scene(Stick);
        var stopped = 0;
        for (var at = 1; at <= 20; at++)
        {
            var plan = await AskedAsync(Stick, string.Empty, "CFG");
            _rig.Bay.FailListingAfter(at);
            var result = await DeleteAsync(plan);
            if (Deletes() > 0)
            {
                break;
            }

            AssertNothingDeleted(result, files);
            stopped++;
        }

        Assert.InRange(stopped, 3, 19);
    }

    // ---- Cancel, cuts and errors ----

    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    public async Task ACancelWhileItCopiesDeletesNothing(string root)
    {
        var files = Scene(root);
        var plan = await AskedAsync(root, string.Empty, "BOOT.ELF", "CFG");
        for (var at = 1; at <= 3; at++)
        {
            using var cancel = new CancellationTokenSource();
            var reads = 0;
            _rig.Bay.BeforePathRequest = (command, _) =>
            {
                if (command == BayWire.CommandPathRead && ++reads == at)
                {
                    cancel.Cancel();
                }
            };

            var result = await DeleteAsync(plan, 0, cancel.Token);

            AssertNothingDeleted(result, files);
            Assert.Equal((CardNewsKind.Warn, "Nothing was deleted", "You stopped the copy to this PC before it finished. Everything is still on the PS2."), Said(result));
        }
    }

    [Fact]
    public async Task ACancelBetweenTwoStepsSaysHowManyAreGone()
    {
        Seven(Disk);
        Put(Disk + "a");
        Put(Disk + "z");
        var plan = await AskedAsync(Disk, string.Empty, "a", "CFG", "z");
        plan = plan with { Items = [.. plan.Items.OrderBy(item => item.Name == "a" ? 0 : item.IsFolder ? 1 : 2)] };
        using var cancel = new CancellationTokenSource();
        var steps = 0;
        _rig.Bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathDelete && path.EndsWith("CFG", StringComparison.Ordinal) && ++steps == 2)
            {
                cancel.Cancel();
            }
        };

        var result = await DeleteAsync(plan, 0, cancel.Token);

        Assert.Equal(
            (CardNewsKind.Warn, "Deleting stopped", "1 of 3 items was deleted. 4 of the 7 files in CFG are gone. Their copies are on this PC, in " + DayFolder(Disk) + "."),
            Said(result));
        Assert.Equal(3, _rig.Bay.PathFiles.Keys.Count(path => path.StartsWith(Disk + "CFG/", StringComparison.Ordinal)));
        Assert.NotNull(OnPs2(Disk + "z"));

        // z's copy went, as nothing was done to it; the record closed, as the news told it all.
        Assert.Equal(8, KeptHere().Length);
        Assert.Empty(Open);
        Assert.Equal(["CFG", "a"], _rig.Copies.Batch(result.Restore!.Batch)!.Items.Select(item => item.Ps2Path[Disk.Length..]).Order(StringComparer.Ordinal));
        Assert.Contains(_told, news => news.Detail == "3 of 9 files.");

        // Put it back beside that news leaves what the delete hadn't come to, as after a Connect.
        var question = (await RestorePlanAsync(result.Restore!)).Question!;
        Assert.StartsWith("5 of the 8 files are missing and go back; the others are still there.", question.Body, StringComparison.Ordinal);
        Assert.Equal("Skip them", question.Picker!.Options[question.Picker.Selected]);
    }

    // The connection lost at a delete: a record stays exactly where what became of it isn't known.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALostConnectionLeavesTheRecordOfTheItemItWasAt(bool afterDoing)
    {
        Put(Disk + "a", 10, 1);
        Put(Disk + "b", 10, 2);
        Put(Disk + "c", 10, 3);
        var plan = await AskedAsync(Disk, string.Empty, "a", "b", "c");
        var (second, third) = (plan.Items[1].Name, plan.Items[2].Name);
        _rig.Bay.HangUpAfterDoing = afterDoing;
        _rig.Bay.HangUpOn = (BayWire.CommandPathDelete, 2);

        var result = await DeleteAsync(plan);

        Assert.Equal(
            (CardNewsKind.Error, Lost, "1 of 3 items was deleted. Loadout doesn't know how much of " + second + " was deleted. Connect again to see what's there. Their copies are on this PC, in "
                + DayFolder(Disk) + "."),
            Said(result));
        Assert.Equal(Disk + second, Assert.Single(Open).Ps2Path);
        Assert.Equal((null, afterDoing, false), (OnPs2(Disk + plan.Items[0].Name), OnPs2(Disk + second) is null, OnPs2(Disk + third) is null));
        Assert.Equal(2, KeptHere().Length);
    }

    // The connection goes while Loadout still copies to this PC: "Deleting stopped" sounded as if some of it was gone.
    [Fact]
    public async Task AConnectionLostWhileItIsStillCopiedDeletedNothing()
    {
        Put(Disk + "a", 10, 1);
        var plan = await AskedAsync(Disk, string.Empty, "a");
        _rig.Bay.HangUpOn = (BayWire.CommandPathRead, _rig.Bay.Commands.Count(each => each == BayWire.CommandPathRead) + 1);

        var result = await DeleteAsync(plan);

        Assert.Equal(
            (CardNewsKind.Error, "Nothing was deleted: the connection to Loadout Bay was lost"), (result.News.Kind, result.News.Headline));
        Assert.EndsWith("Loadout was still copying to this PC. Connect again, then delete again.", result.News.Detail, StringComparison.Ordinal);
        Assert.NotNull(OnPs2(Disk + "a"));
        Assert.DoesNotContain(BayWire.CommandPathDelete, _rig.Bay.Commands);
    }

    // Row 18: between two items there is nothing to find.
    [Fact]
    public async Task AConnectionLostBetweenTwoItemsLeavesNoRecord()
    {
        Put(Disk + "a", 10, 1);
        Put(Disk + "b", 10, 2);
        var plan = await AskedAsync(Disk, string.Empty, "a", "b");
        _rig.Bay.HangUpOn = (BayWire.CommandPathTree, _rig.Bay.Commands.Count(each => each == BayWire.CommandPathTree) + 2);

        var result = await DeleteAsync(plan);

        Assert.Equal(Lost, result.News.Headline);
        Assert.StartsWith("1 of 2 items was deleted. Connect again to see what's there. Its copy is on this PC", result.News.Detail, StringComparison.Ordinal);
        Assert.Empty(Open);
        Assert.NotNull(OnPs2(Disk + plan.Items[1].Name));
        Assert.Single(KeptHere());
    }

    [Fact]
    public async Task ASecondItemThatFailsLeavesTheThird()
    {
        Put(Disk + "a", 10, 1);
        Put(Disk + "b", 10, 2);
        Put(Disk + "c", 10, 3);
        var plan = await AskedAsync(Disk, string.Empty, "a", "b", "c");
        var second = plan.Items[1].Name;
        _rig.Bay.PathDeleteStatus = path => path == Disk + second ? BayWire.StatusIo : 0;

        var result = await DeleteAsync(plan);

        Assert.Equal((CardNewsKind.Error, "Loadout Bay couldn't delete " + second), (result.News.Kind, result.News.Headline));
        Assert.EndsWith("1 of 3 items was deleted. Its copy is on this PC, in " + DayFolder(Disk) + ".", result.News.Detail, StringComparison.Ordinal);
        Assert.Equal((false, false), (OnPs2(Disk + second) is null, OnPs2(Disk + plan.Items[2].Name) is null));
        Assert.Empty(Open);
    }

    // The stick changed in the middle of a folder's delete: part is gone, so it is never said to be as it was, and its record waits.
    [Fact]
    public async Task AStickChangedInTheMiddleOfAFoldersDeleteTellsWhatIsGone()
    {
        Seven(Stick);
        var plan = await AskedAsync(Stick, string.Empty, "CFG");
        var steps = 0;
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathDelete && ++steps == 2)
            {
                Put(Stick + "CFG/new", 10, 99);
            }
        };

        var result = await DeleteAsync(plan);

        Assert.Equal(
            (CardNewsKind.Warn, "The USB stick in the PS2 changed while Loadout deleted from it",
                "2 of the 7 files in CFG are gone. Connect again to see what's there. Its copy is on this PC, in " + DayFolder(Stick) + "."),
            Said(result));
        Assert.NotNull(OnPs2(Stick + "CFG/new"));
        Assert.Equal(Stick + "CFG", Assert.Single(Open).Ps2Path);
        Assert.NotNull(result.Restore);
    }

    [Fact]
    public async Task ARefusalNobodyForesawClosesTheRecordAndNothingIsGone()
    {
        var files = Scene(Disk);
        var plan = await AskedAsync(Disk, string.Empty, "CFG");
        _rig.Bay.PathDeleteStatus = _ => BayWire.StatusBusy;

        var result = await DeleteAsync(plan);

        Assert.All(files, file => Assert.Equal(file.Value, OnPs2(file.Key)));
        Assert.Empty(Open);
        Assert.Equal((CardNewsKind.Warn, "Loadout Bay is installing a game", "Nothing was deleted. Files can be deleted when it's done."), Said(result));
        Assert.Null(result.Restore);
    }

    // The partition is about to go by a change the disk still waits with: nothing was deleted, and the record is closed.
    [Fact]
    public async Task ADeleteInAPartitionThatIsAboutToGoDeletesNothingAndSaysWhy()
    {
        var files = Scene(Disk);
        var plan = await AskedAsync(Disk, string.Empty, "CFG");
        _rig.Bay.PathDeleteStatus = _ => BayWire.StatusChangeHeld;

        var result = await DeleteAsync(plan);

        Assert.All(files, file => Assert.Equal(file.Value, OnPs2(file.Key)));
        Assert.Empty(Open);
        Assert.Equal(
            (CardNewsKind.Warn, "This has to wait",
                "+OPL is about to be removed or changed by an earlier change the hard disk didn't finish, so Loadout Bay writes nothing in it. "
                    + "Start Loadout Bay again, then connect. Nothing was deleted."),
            Said(result));
        Assert.Null(result.Restore);
    }

    // What asks only now is never deleted with a yes nobody gave.
    [Theory]
    [InlineData(BayWire.StatusCancelled)]
    [InlineData(BayWire.StatusAccessDenied)]
    public async Task AnItemThatAsksOnlyNowIsNotDeleted(int status)
    {
        var files = Scene(Disk);
        var plan = await AskedAsync(Disk, string.Empty, "CFG");
        _rig.Bay.Guard = (_, confirmed) => confirmed ? (0, string.Empty) : (status, Launcher);

        AssertNothingDeleted(await DeleteAsync(plan), files);
    }

    // ---- Restore ----

    private Task<CopyToPs2Plan> RestorePlanAsync(FilesRestore batch) =>
        Runner.PlanRestoreAsync(batch, new FilesContext(_setup, null, null), new Hears(_told), CancellationToken.None).WaitAsync(Limit);

    private Task<FilesResult> RestoreAsync(CopyToPs2Plan plan) =>
        Runner.RestoreAsync(plan, plan.Question is null ? null : FileAnswer.Yes, new Hears(_told), CancellationToken.None).WaitAsync(Limit);

    // An app is one folder, of one file or several.
    [Theory]
    [InlineData(1, "From its copy on this PC, which stays there.")]
    [InlineData(3, "From its copies on this PC, which stay there.")]
    public async Task AnAppPutBackIsOneThing(int files, string says)
    {
        for (var i = 0; i < files; i++)
        {
            Put(Disk + "APPS/SNES/" + i, 10, i);
        }

        var deleted = await DeleteAsync(await AskedAsync(Disk, "APPS", "SNES"));
        var result = await RestoreAsync(await RestorePlanAsync(deleted.Restore!));
        Assert.Equal((CardNewsKind.Ok, "Put back SNES in APPS in +OPL", says), Said(result));
    }

    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    [InlineData(Card)]
    public async Task RestorePutsBackAllThatWasDeleted(string root)
    {
        var files = Scene(root);

        // Another name on this PC, its own again on the PS2.
        files[root + "CFG/AUX"] = Put(root + "CFG/AUX", 7, 4);
        var deleted = await DeleteAsync(root, "BOOT.ELF", "CFG");

        var plan = await RestorePlanAsync(deleted.Restore!);
        Assert.Null(plan.Refusal);
        Assert.Equal(root == Card, plan.Question is not null);
        var result = await RestoreAsync(plan);

        Assert.Equal((CardNewsKind.Ok, "Put back 2 items " + (root == Disk ? "in +OPL" : root == Stick ? "on the USB stick" : "on memory card 1"), "From their copies on this PC, which stay there."), Said(result));
        Assert.All(files, file => Assert.Equal(file.Value, OnPs2(file.Key)));
        Assert.True(FolderIsThere(root + "CFG/empty"));
        Assert.All(files.Values, bytes => Assert.True(IsKeptHere(bytes)));
        Assert.Empty(Open);
    }

    // A delete that came to its end took all it was asked to: a file there now came since, and its question stands on what any other Restore's does.
    [Fact]
    public async Task AfterAWholeDeleteTheQuestionStandsOnReplacing()
    {
        Scene(Disk);
        Put(Disk + "CFG/b.cfg", 20, 8);
        var deleted = await DeleteAsync(Disk, "CFG");
        Assert.Equal(CardNewsKind.Ok, deleted.News.Kind);
        Put(Disk + "CFG/b.cfg", 20, 9);

        var question = (await RestorePlanAsync(deleted.Restore!)).Question!;

        Assert.StartsWith("1 of its files is on the PS2 already.", question.Body, StringComparison.Ordinal);
        Assert.Equal((0, "Skip it"), (question.Picker!.Selected, question.Picker.Options[1]));
    }

    [Fact]
    public async Task ACopyChangedOrGoneSinceIsLeftOutAndNamed()
    {
        var files = Scene(Disk);
        Put(Disk + "CFG/b.cfg", 20, 8);
        var deleted = await DeleteAsync(Disk, "BOOT.ELF", "CFG");
        var kept = _rig.Copies.Batch(deleted.Restore!.Batch)!.Files.ToDictionary(copy => copy.Ps2Path, copy => copy.File);
        File.WriteAllBytes(kept[Disk + "CFG/a.cfg"], new byte[20]);
        File.Delete(kept[Disk + "CFG/b.cfg"]);

        var plan = await RestorePlanAsync(deleted.Restore!);

        Assert.Equal(
            ["Not restored: CFG\\a.cfg · Its copy on this PC was changed since then.", "Not restored: CFG\\b.cfg · Its copy isn't on this PC any more."],
            plan.Question!.Items.Order(StringComparer.Ordinal));
        await RestoreAsync(plan);
        Assert.Equal(files[Disk + "BOOT.ELF"], OnPs2(Disk + "BOOT.ELF"));
        Assert.Null(OnPs2(Disk + "CFG/a.cfg"));
        Assert.Null(OnPs2(Disk + "CFG/b.cfg"));
    }

    [Fact]
    public async Task ACopyChangedWhileTheQuestionWaitedSendsNothing()
    {
        Scene(Disk);
        var deleted = await DeleteAsync(Disk, "BOOT.ELF");
        var now = Put(Disk + "BOOT.ELF", 3, 9);
        var plan = await RestorePlanAsync(deleted.Restore!);
        Assert.NotNull(plan.Question);
        File.WriteAllBytes(deleted.ShowOnPc!, new byte[BayWire.FileChunkMaxBytes + 9]);

        Assert.Equal((CardNewsKind.Warn, "Nothing was restored", "A copy on this PC changed since Loadout checked it. Try again."), Said(await RestoreAsync(plan)));
        Assert.Equal(now, OnPs2(Disk + "BOOT.ELF"));
    }

    [Fact]
    public async Task RestoreIsOnlyForTheSamePs2AndStick()
    {
        Scene(Stick);
        var deleted = await DeleteAsync(Stick, "CFG");
        async Task<string?> RefusedAsync(FilesRestore? batch = null) => (await RestorePlanAsync(batch ?? deleted.Restore!)).Refusal?.News.Detail;

        _rig.PutIn(CopyRig.AnotherStick);
        Assert.Equal("These files are from another USB stick. Put that one in the PS2, then Connect again.", await RefusedAsync());
        _rig.PutIn(CopyRig.Stick);
        Assert.Null(await RefusedAsync());
        Assert.Equal("Loadout has no copies of this delete any more.", await RefusedAsync(new FilesRestore("none", [])));
        _setup = _setup with { Info = _setup.Info with { ConsoleKey = "another" } };
        Assert.Equal("These files are from another PS2. Their copies stay on this PC, in " + DayFolder(Stick) + ".", await RefusedAsync());
    }

    // ---- Random mixes ----

    // Whatever cuts, cancels, errors and changes meet a delete with a copy: every file that is gone from its name on the PS2 is
    // whole on this PC, kept there, with a record that finds it, no other is touched, and the news don't claim more than is so.
    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    [InlineData(Card)]
    public async Task WhateverStopsADeleteEveryFileGoneIsWholeOnThisPc(string root)
    {
        for (var seed = 1; seed <= 60; seed++)
        {
            using var test = new DeleteFilesTests();
            await test.RandomMixAsync(root, seed);
        }
    }

    private async Task RandomMixAsync(string root, int seed)
    {
        var random = new Random((seed * 1009) + root.Length);
        Ready(root);
        var (files, tops) = (new Dictionary<string, byte[]>(), new List<string>());
        for (var i = random.Next(2, 6); i > 0; i--)
        {
            var top = (random.Next(3) == 0 ? "f" : "D") + i;
            tops.Add(top);
            if (top[0] == 'f')
            {
                files[root + top] = Put(root + top, random.Next(4) == 0 ? BayWire.FileChunkMaxBytes + 1 : random.Next(0, 40), random.Next());
                continue;
            }

            Folder(root + top);
            for (var j = random.Next(0, 7); j > 0; j--)
            {
                var path = root + top + (random.Next(3) == 0 ? "/sub/" : "/") + "x" + j;
                files[path] = Put(path, random.Next(0, 40), random.Next());
            }
        }

        if (random.Next(3) == 0 && root != Card && files.Count > 0)
        {
            Asks(files.Keys.ElementAt(random.Next(files.Count)));
        }

        _rig.Bay.DeletePlacesAReply = random.Next(1, 4);
        string[] names = [.. tops.Where(_ => random.Next(4) != 0)];
        var plan = await AskedAsync(root, string.Empty, names.Length == 0 ? [tops[0]] : names);
        using var cancel = new CancellationTokenSource();
        var (what, at, seen) = (random.Next(7), random.Next(1, 40), 0);
        if (what == 1)
        {
            _rig.Bay.CutAfterSteps(random.Next(1, 12));
        }
        else if (what == 2)
        {
            _rig.Bay.FailListingAfter(random.Next(1, 25));
        }

        string? added = null;
        string? early = null;
        _rig.Bay.BeforePathRequest = (command, path) =>
        {
            // Kept, not asserted here: this runs on the PS2's side.
            if (command == BayWire.CommandPathDelete
                && (Open.Count != 1 || !plan.Items.SelectMany(item => item.Files).All(file => IsKeptHere(files[root + file.Inner]))))
            {
                early = path;
            }

            // Between the count's start and the delete that follows it nothing comes in here: no stick is changed so quickly.
            if (command is BayWire.CommandPathDelete or BayWire.CommandPathTree && _rig.Bay.PathRequests[^2].Command == BayWire.CommandPathTree && seen + 1 == at)
            {
                at++;
            }

            if (++seen != at)
            {
                return;
            }

            if (what == 3)
            {
                cancel.Cancel();
            }
            else if (what == 4)
            {
                _rig.Bay.HangUpOn = (command, _rig.Bay.Commands.Count(each => each == command));
            }
            else if (what == 5 && plan.Items.FirstOrDefault(item => item.IsFolder) is { } folder && FolderIsThere(root + folder.Entry.Inner))
            {
                added = root + folder.Entry.Inner + "/added";
                Put(added, 6, 77);
            }
            else if (what == 6 && root == Stick)
            {
                _rig.PutIn(CopyRig.AnotherStick);
            }
        };

        var result = await DeleteAsync(plan, 0, cancel.Token);

        var where = root + " seed " + seed + " what " + what + ": " + result.News.Headline + " / " + result.News.Detail;
        Assert.True(early is null, where + " / deleted before all was copied and recorded: " + early);
        var gone = files.Where(file => OnPs2(file.Key) is null).ToList();
        var batch = result.Restore is { } id ? _rig.Copies.Batch(id.Batch)!.Files : [];
        foreach (var (path, bytes) in gone)
        {
            Assert.True(plan.Items.Any(item => path == root + item.Entry.Inner || path.StartsWith(root + item.Entry.Inner + "/", StringComparison.Ordinal)), where);
            Assert.True(batch.Count(copy => copy.Ps2Path == path && PcCopies.StillWhole(copy) && File.ReadAllBytes(copy.File).AsSpan().SequenceEqual(bytes)) == 1, where + " / " + path);
        }

        Assert.All(files.Where(file => OnPs2(file.Key) is not null), file => Assert.Equal(file.Value, OnPs2(file.Key)));
        Assert.True(added is null || OnPs2(added) is not null, where);
        Assert.True(gone.Count == 0 || !result.News.Detail.Contains("othing was deleted", StringComparison.Ordinal), where);
        Assert.True(Open.Count <= 1, where);
        Assert.True(result.News.Kind != CardNewsKind.Ok || plan.Items.All(item => item.Files.All(file => OnPs2(root + file.Inner) is null)), where);

        // Cut in the middle of an item, its record stays.
        Assert.True(!_rig.Bay.WasCut || Open.Count == 1, where);
        Assert.DoesNotContain(KeptHere(), file => file.EndsWith(BackupFiles.Partial, StringComparison.Ordinal));
    }

    private sealed class FullDrive : MemoryStream
    {
        public override void Write(ReadOnlySpan<byte> buffer) => throw new IOException("Full.", unchecked((int)0x80070070));

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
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
