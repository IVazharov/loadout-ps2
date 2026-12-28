using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Setup;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>Rename… and New folder… (<see cref="RenameFiles"/>, <see cref="FilesRunner.RenameAsync"/>), against a PS2 that can be cut off at every step.</summary>
public sealed partial class RenameFilesTests : IDisposable
{
    private const string Disk = "hdd0:+OPL/";
    private const string Stick = "mass0:/";
    private const string Card = "mc0:/";
    private const string Launcher = "The PS2's start-up menu starts this file.";
    private const string LeaveCard = "Leave the card in the PS2, and the PS2 on, until it's done.";

    // A run that waits for ever fails instead.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    private readonly CopyRig _rig = new();
    private readonly List<CardNews> _told = [];
    private SetupSnapshot _setup;

    public RenameFilesTests() => _setup = Snapshot(_rig.Bay.ConsoleInfo);

    public void Dispose() => _rig.Dispose();

    // ---- The scene ----

    private FilesContext Context => new(_setup, null, null);

    private IReadOnlyList<FilesRecord> Open => [.. _rig.Store.Changes(Snapshot(_rig.Bay.ConsoleInfo).Info.ConsoleKey!)];

    private byte[] Put(string path, int size = 10, int seed = 1)
    {
        var bytes = new byte[size];
        new Random(seed).NextBytes(bytes);
        if (!path.StartsWith(Card, StringComparison.Ordinal))
        {
            _rig.Folder(path[..path.LastIndexOf('/')]);
            _rig.Bay.PathFiles[path] = bytes;
            return bytes;
        }

        var card = _rig.Bay.Cards[0] ??= new FakeCard();
        var names = path[Card.Length..].Split('/');
        for (var i = 1; i < names.Length; i++)
        {
            var folder = string.Join('/', names.Take(i));
            if (card.Info(folder) is null)
            {
                card.WithFolder(folder);
            }
        }

        card.WithFile(path[Card.Length..], bytes);
        return bytes;
    }

    private byte[]? OnPs2(string path) =>
        path.StartsWith(Card, StringComparison.Ordinal) ? _rig.Bay.Cards[0]!.File(path[Card.Length..]) : _rig.Bay.PathFiles.GetValueOrDefault(path);

    private bool FolderIsThere(string path) =>
        path.StartsWith(Card, StringComparison.Ordinal) ? _rig.Bay.Cards[0]!.Info(path[Card.Length..]) is not null : _rig.Bay.PathFolders.Contains(path);

    private static Place PlaceOf(string root) => Place.Of(root)!.Value.Place;

    private async Task<NamePlan> AskAsync(string root, string inner, string name) => RenameFiles.Ask(await _rig.ReadAsync(PlaceOf(root), inner), name, Context, _rig.Time);

    private async Task<NamePlan> AskFolderAsync(string root, string inner = "") => RenameFiles.NewFolder(await _rig.ReadAsync(PlaceOf(root), inner), Context);

    private Task<FilesResult> RunAsync(NamePlan plan, string name, CancellationToken ct = default)
    {
        Assert.Null(plan.Off);
        Assert.Null(plan.Refusal);
        _told.Clear();
        _rig.Bay.PathRequests.Clear();
        var answer = new FileAnswer(0, 0, name);
        return (plan.Item is null ? _rig.Runner.MakeFolderAsync(plan, answer, new Hears(_told), ct) : _rig.Runner.RenameAsync(plan, answer, new Hears(_told), ct))
            .WaitAsync(Limit, CancellationToken.None);
    }

    private static (CardNewsKind, string, string) Said(FilesResult result) => (result.News.Kind, result.News.Headline, result.News.Detail);

    private (string Path, uint Flags)[] Changes() =>
        [.. _rig.Bay.PathRequests.Where(request => request.Command is BayWire.CommandPathRename or BayWire.CommandPathMkdir).Select(request => (request.Path, request.Flags))];

    private void AssertNothingRenamed(FilesResult result)
    {
        Assert.Contains("Nothing was renamed", result.News.Headline + result.News.Detail, StringComparison.Ordinal);
        Assert.Empty(Changes());
        Assert.Empty(Open);
        Assert.Null(result.Select);
    }

    private void AsksOf(string path, string reason) =>
        _rig.Bay.Verdicts = each => each == path ? new(BayPathClass.Confirm, reason) : new(BayPathClass.Free, string.Empty);

    // ---- The question ----

    [Theory]
    [InlineData(Disk, "BOOT.ELF", 4)]
    [InlineData(Disk, "BOOT.ELF.bak", 8)]
    [InlineData(Stick, "none", null)]
    [InlineData(Stick, ".hidden", null)]
    public async Task TheNameIsThereWithThePartBeforeTheExtensionSelected(string root, string name, int? selected)
    {
        Put(root + "X/" + name);

        var question = (await AskAsync(root, "X", name)).Question!;

        Assert.Equal(("Rename " + name, string.Empty, "_Rename", "Cancel"), (question.Title, question.Body, question.Confirm, question.Cancel));
        Assert.Equal((CardQuestionKind.Question, false, string.Empty), (question.Kind, question.CancelIsDefault, question.Note));
        Assert.Equal(("New name", name, selected, 59), (question.Text!.Label, question.Text.Initial, question.Text.Selected, question.Text.MaxLength));
        Assert.True(question.Text.Takes('(') && !question.Text.Takes('['));
        Assert.Equal("Names on the PS2 take letters, digits, spaces and _ . - + ( ) only.", question.Text.NotTaken);
    }

    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    [InlineData(Card)]
    public async Task ATakenNameIsToldInAnyCaseButNotTheItemsOwn(string root)
    {
        Put(root + "BOOT.ELF");
        Put(root + "wLE.ELF");
        Put(root + "APPS/x");
        var check = (await AskAsync(root, string.Empty, "BOOT.ELF")).Question!.Text!.Check;

        Assert.Equal(("There's a file named wLE.ELF here already.", true, false), check("wLE.ELF"));
        Assert.Equal(("There's a file named wLE.ELF here already.", true, false), check("WLE.elf"));
        Assert.Equal(("There's a folder named APPS here already.", true, false), check("apps"));
        Assert.Equal((string.Empty, false, true), check("boot.elf"));
        Assert.Equal((string.Empty, false, true), check("other.ELF"));
        Assert.Equal((string.Empty, false, false), check("BOOT.ELF"));
        Assert.Equal((string.Empty, false, false), check(string.Empty));
        Assert.Equal(("A name can't end with a dot or a space.", true, false), check("a."));
        Assert.Equal(("A name can't end with a dot or a space.", true, false), check("a "));
        Assert.Equal(("Names on the PS2 take letters, digits, spaces and _ . - + ( ) only.", true, false), check("a[b"));
    }

    // Two files there that differ only in case: the other one keeps its name to itself, in any case.
    [Fact]
    public async Task OfTwoFilesInTwoCasesNeitherTakesACaseOfTheOthers()
    {
        Put(Disk + "BOOT.ELF");
        Put(Disk + "boot.elf");

        Assert.Equal(("There's a file named BOOT.ELF here already.", true, false), (await AskAsync(Disk, string.Empty, "boot.elf")).Question!.Text!.Check("Boot.elf"));
    }

    [Theory]
    [InlineData(Disk, false, 59)]
    [InlineData(Disk, true, 64)]
    [InlineData(Stick, true, 64)]
    [InlineData(Card, false, 26)]
    public async Task ANameHasThePlacesLength(string root, bool folder, int most)
    {
        Put(root + (folder ? "it/x" : "it"));
        var text = (await AskAsync(root, string.Empty, "it")).Question!.Text!;

        Assert.Equal(most, text.MaxLength);
        Assert.True(text.Check(new string('a', most)).Ok);
        Assert.False(text.Check(new string('a', most + 1)).Ok);
    }

    [Fact]
    public async Task ANewFoldersNameHas31LettersOnACardAndAPathHas255()
    {
        Put(Card + "x");
        var card = (await AskFolderAsync(Card)).Question!.Text!;
        Assert.Equal((31, true, false), (card.MaxLength, card.Check(new string('a', 31)).Ok, card.Check(new string('a', 32)).Ok));

        var deep = string.Join('/', Enumerable.Repeat(new string('d', 60), 3));
        Put(Disk + deep + "/x");
        var check = (await AskAsync(Disk, deep, "x")).Question!.Text!.Check;
        var room = 255 - Disk.Length - deep.Length - 1;
        Assert.Equal((string.Empty, false, true), check(new string('a', Math.Min(room, 59))));
        var deeper = deep + "/" + new string('e', room - 10);
        Put(Disk + deeper + "/x");
        Assert.Equal(("Its path is too long for the PS2.", true, false), (await AskAsync(Disk, deeper, "x")).Question!.Text!.Check(new string('a', 20)));
    }

    [Fact]
    public async Task ANameLoadoutBayCouldntMakeStartsAsTheOneItCan()
    {
        const string Odd = "PS2BBL[05-10-2023]";
        Put(Stick + BayWire.EscapeName(Odd) + "/x");
        var question = (await AskAsync(Stick, string.Empty, Odd)).Question!;
        Assert.Equal(("PS2BBL(05-10-2023)", "The PS2 takes letters, digits, spaces and _ . - + ( ) in new names."), (question.Text!.Initial, question.Note));
        Assert.True(question.Text.Check(question.Text.Initial).Ok);

        // Taken in another case: numbered, on a card too.
        Put(Stick + "ps2bbl(05-10-2023)/x");
        Assert.Equal("PS2BBL(05-10-2023) (2)", (await AskAsync(Stick, string.Empty, Odd)).Question!.Text!.Initial);
        Put(Card + "A[1].BIN");
        Put(Card + "a(1).bin");
        Assert.Equal("A(1) (2).BIN", (await AskAsync(Card, string.Empty, "A[1].BIN")).Question!.Text!.Initial);
        var letters = BayWire.EscapeName("Pok\u00C3\u00A9mon.bin");
        Put(Disk + letters);
        var accented = (await AskAsync(Disk, string.Empty, "Pok\u00C3\u00A9mon.bin")).Question!;
        Assert.Equal(("Rename Pok\u00E9mon.bin", "Pokemon.bin", 7), (accented.Title, accented.Text!.Initial, accented.Text.Selected));
    }

    [Fact]
    public async Task OnACardAFileIsCopiedAndAFolderKeepsItsName()
    {
        Put(Card + "BOOT.ELF", 1_258_291);
        Put(Card + "MINE/x");

        var question = (await AskAsync(Card, string.Empty, "BOOT.ELF")).Question!;

        Assert.Equal(
            "Loadout copies it to the new name, then deletes the old one, so the card needs 1.2 MB free. " + LeaveCard,
            question.Body);
        Assert.Equal((CardQuestionKind.Question, false), (question.Kind, question.CancelIsDefault));
        Assert.Equal("A memory card can't rename a folder.", (await AskAsync(Card, string.Empty, "MINE")).Off);
    }

    [Fact]
    public async Task InACardsSaveNothingIsRenamedOrMade()
    {
        const string Off = "Saves are deleted on the Memory cards tab, which keeps a backup you can restore.";
        Put(Card + "BASLUS/icon.sys");
        Put(Card + "BASLUS/sub/x");
        Put(Card + "MINE/sub/x");

        Assert.Equal(Off, (await AskAsync(Card, "BASLUS", "icon.sys")).Off);
        Assert.Equal(Off, (await AskFolderAsync(Card, "BASLUS")).Off);

        // Deeper the page's read tells, or else the card itself, before anything is changed.
        AssertNothingRenamed(await RunAsync(await AskAsync(Card, "BASLUS/sub", "x"), "y"));
        var result = await RunAsync(await AskFolderAsync(Card, "BASLUS/sub"), "New");
        Assert.Equal((CardNewsKind.Warn, "No folder was made", Off), Said(result));
        Assert.Empty(Changes());
        var known = CardFacts.OfPs2Slot(0, _setup, new Dictionary<string, IReadOnlyList<string>> { ["BASLUS"] = ["icon.sys"] }, []);
        Assert.Equal(Off, RenameFiles.Ask(await _rig.ReadAsync(PlaceOf(Card), "BASLUS/sub"), "x", new FilesContext(_setup, known, null), _rig.Time).Off);
        Assert.Equal("Renamed x to y", (await RunAsync(await AskAsync(Card, "MINE/sub", "x"), "y")).News.Headline);
    }

    [Theory]
    [InlineData(Launcher, "Under a new name, its menu item no longer finds it.")]
    [InlineData("OPL keeps its settings in this file.", "Under a new name, OPL no longer finds it.")]
    [InlineData("You start Loadout Bay from this file.", "Under a new name, the menu item that starts it no longer finds it.")]
    [InlineData("Loadout Bay reads its network settings from this file.", "Under a new name, Loadout Bay no longer finds it.")]
    [InlineData("A launcher starts a file inside this folder.", "Under a new name, it is no longer found.")]
    [InlineData("You start Loadout Bay from a file inside this folder.", "Under a new name, it is no longer found.")]
    public async Task WhatAsksFirstSaysWhyAndWhatStops(string reason, string stops)
    {
        Put(Disk + "it");
        AsksOf(Disk + "it", reason);

        var plan = await AskAsync(Disk, string.Empty, "it");

        Assert.Equal((reason + " " + stops, CardQuestionKind.Warn, true), (plan.Question!.Body, plan.Question.Kind, plan.Question.CancelIsDefault));
        Assert.Equal(CardNewsKind.Ok, (await RunAsync(plan, "other")).News.Kind);
        Assert.Equal([(Disk + "it", BayWire.PathFlagConfirmed)], Changes());
    }

    [Fact]
    public async Task WhatLoadoutBayNeverChangesIsOffWithItsReason()
    {
        Put(Disk + "it");
        _rig.Bay.Verdicts = _ => new(BayPathClass.Never, "OPL finds its partition through this file, so Loadout leaves it as it is.");

        Assert.Equal("OPL finds its partition through this file, so Loadout leaves it as it is.", (await AskAsync(Disk, string.Empty, "it")).Off);
        Assert.Equal("OPL finds its partition through this file, so Loadout leaves it as it is.", (await AskFolderAsync(Disk)).Off);
    }

    [Theory]
    [InlineData("APPS/Loadout-Bay", "loadout-bay.elf")]
    [InlineData("APPS", "Loadout-Bay")]
    public async Task TheLastWayToStartLoadoutBayKeepsItsName(string inner, string name)
    {
        _setup = _rig.Bay.Holding(Snapshot(
            LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, MenuText("Loadout Bay|hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf"))) with
        {
            Apps = [BayInApps()],
        });
        Put(Disk + "APPS/Loadout-Bay/loadout-bay.elf");
        Put(Disk + "APPS/other/x.elf");

        var plan = await AskAsync(Disk, inner, name);

        Assert.Null(plan.Question);
        Assert.Equal(
            (CardNewsKind.Warn, name + " keeps its name", "Loadout Bay could no longer be started: keep this file, or add Loadout Bay to a start-up menu first."),
            Said(plan.Refusal!));
        Assert.NotNull((await AskAsync(Disk, "APPS", "other")).Question);
    }

    // As the delete says it.
    [Theory]
    [InlineData("APPS/Loadout-Bay", "loadout-bay.elf", true)]
    [InlineData("APPS", "Loadout-Bay", true)]
    [InlineData("APPS", "other", false)]
    public async Task WithNoStartupMenuInSightTheRenameOfLoadoutBaySaysWhichCardsItLookedAt(string inner, string name, bool says)
    {
        const string Said = "Loadout looked only at the memory cards that are in the PS2 now. If you also start the PS2 with another card, keep this name.";
        _setup = _rig.Bay.Holding(Snapshot(LaunchersInfo("1")) with { Apps = [BayInApps()] });
        Put(Disk + "APPS/Loadout-Bay/loadout-bay.elf");
        Put(Disk + "APPS/other/x.elf");

        Assert.Equal(says ? Said : string.Empty, (await AskAsync(Disk, inner, name)).Question!.Note);
    }

    // ---- The rename ----

    [Theory]
    [InlineData(Disk, "wLE.ELF")]
    [InlineData(Stick, "wLE.ELF")]
    [InlineData(Card, "wLE.ELF")]
    [InlineData(Disk, "boot.elf")]
    [InlineData(Stick, "boot.elf")]
    [InlineData(Card, "boot.elf")]
    public async Task AFileGetsItsNewNameWithTheRecordOpenAsItIsAskedFor(string root, string name)
    {
        var bytes = Put(root + "X/BOOT.ELF", 5000, 3);
        var bak = Put(root + "X/BOOT.ELF.bak", 5, 4);
        var plan = await AskAsync(root, "X", "BOOT.ELF");
        FilesRecord? record = null;
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            Assert.Null(record);
            record = command == BayWire.CommandPathRename ? Assert.Single(Open) : null;
        };

        var result = await RunAsync(plan, name);

        Assert.Equal((CardNewsKind.Ok, "Renamed BOOT.ELF to " + name, "In X " + (root == Disk ? "in " : "on ") + PlaceOf(root).InWords + "."), Said(result));
        Assert.Equal((name, true), (result.Select, result.ReadAgain));
        Assert.Equal((bytes, null), (OnPs2(root + "X/" + name), OnPs2(root + "X/BOOT.ELF")));
        Assert.Equal(bak, OnPs2(root + "X/BOOT.ELF.bak"));
        Assert.Equal(
            (FilesChange.Rename, root + "X/BOOT.ELF", root + "X/" + name, 5000, 5000, plan.In.Mark, null),
            (record!.Change, record.Ps2Path, record.NewPath, record.OldSize, record.NewSize, record.Mark, record.Files));
        Assert.Empty(Open);
        Assert.Equal([(root + "X/BOOT.ELF", root == Card ? BayWire.PathFlagConfirmed : 0)], Changes());
        Assert.Equal(("Renaming BOOT.ELF to " + name, root == Card ? LeaveCard : string.Empty), (_told[0].Headline, _told[0].Detail));

        // Cancel and closing stop it until it is asked for, and not after.
        Assert.Equal((null, "Loadout is renaming " + (root == Disk ? "in +OPL" : "on " + PlaceOf(root).InWords) + ". Close it once that is done."), (_told[0].NoStop, _told[^1].NoStop));
    }

    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    public async Task AFolderGoesWithAllInItAlsoWhereLoadoutBayLooksLongAtIt(string root)
    {
        var bytes = Put(root + "A/sub/x");
        _rig.Bay.Takes = (command, _) => command == BayWire.CommandPathRename ? TimeSpan.FromMinutes(4) : TimeSpan.Zero;

        var result = await RunAsync(await AskAsync(root, string.Empty, "A"), "B");

        Assert.Equal((CardNewsKind.Ok, "Renamed A to B"), (result.News.Kind, result.News.Headline));
        Assert.Equal(bytes, OnPs2(root + "B/sub/x"));
        Assert.Empty(Open);
    }

    [Fact]
    public async Task ACardsCopyIsWaitedForByTheFilesSize()
    {
        Put(Card + "a", 4_000_000);
        _rig.Bay.Takes = (command, _) => command == BayWire.CommandPathRename ? TimeSpan.FromSeconds(150) : TimeSpan.Zero;

        Assert.Equal(CardNewsKind.Ok, (await RunAsync(await AskAsync(Card, string.Empty, "a"), "b")).News.Kind);
    }

    // ---- What stops it before ----

    [Theory]
    [InlineData(Disk, "size")]
    [InlineData(Stick, "size")]
    [InlineData(Card, "size")]
    [InlineData(Disk, "gone")]
    [InlineData(Disk, "taken")]
    [InlineData(Stick, "taken")]
    [InlineData(Card, "taken")]
    [InlineData(Disk, "folder")]
    public async Task WhatChangedSinceTheQuestionKeepsItsName(string root, string change)
    {
        Put(root + "X/a");
        var plan = await AskAsync(root, "X", "a");
        if (change == "folder")
        {
            _rig.Bay.PathFiles.Clear();
            _rig.Bay.PathFolders.Remove(root + "X");
        }
        else if (change == "taken")
        {
            Put(root + "X/NEW");
        }
        else if (root == Card)
        {
            _rig.Bay.Cards[0] = null;
            Put(root + "X/a", 11);
        }
        else
        {
            _rig.Bay.PathFiles.Remove(root + "X/a");
            if (change == "size")
            {
                Put(root + "X/a", 11);
            }
        }

        var result = await RunAsync(plan, "new");

        AssertNothingRenamed(result);
        Assert.EndsWith(" changed since Loadout read it", result.News.Headline, StringComparison.Ordinal);
        Assert.Equal((CardNewsKind.Warn, "Nothing was renamed. Check the files and try again.", true), (result.News.Kind, result.News.Detail, result.ReadAgain));
    }

    [Fact]
    public async Task AnotherPs2StickOrCardKeepsItAsItIs()
    {
        Put(Disk + "a");
        Put(Stick + "a");
        Put(Card + "a");
        var another = await AskAsync(Disk, string.Empty, "a");
        another = another with { Context = Context with { Setup = _setup with { Info = _setup.Info with { ConsoleKey = "another" } } } };
        AssertNothingRenamed(await RunAsync(another, "b"));

        var stick = await AskAsync(Stick, string.Empty, "a");
        _rig.PutIn(CopyRig.AnotherStick);
        AssertNothingRenamed(await RunAsync(stick, "b"));

        var card = await AskAsync(Card, string.Empty, "a");
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathBrowse)
            {
                _rig.Bay.SwapCard(0, _rig.Bay.Cards[0]);
            }
        };
        var result = await RunAsync(card, "b");
        AssertNothingRenamed(result);
        Assert.Equal("Memory card 1 changed since Loadout read it", result.News.Headline);
    }

    // The new name is judged too: one Loadout Bay never makes, such as a launcher's settings file in another case, which it
    // answers in general words, and one it asks about, which asks again with that reason.
    [Fact]
    public async Task TheNewNameIsJudgedBeforeAnythingIsAskedFor()
    {
        Put(Disk + "a");
        var plan = await AskAsync(Disk, string.Empty, "a");
        const string Never = "A launcher reads its settings from freehdb.cnf, so Loadout doesn't make it.";
        _rig.Bay.Verdicts = path => path == Disk + "FREEHDB.CNF" ? new(BayPathClass.Never, Never)
            : path.TrimEnd('/') == Disk + "OPL.ELF" ? new(BayPathClass.Confirm, Launcher) : new(BayPathClass.Free, string.Empty);

        var never = await RunAsync(plan, "FREEHDB.CNF");
        AssertNothingRenamed(never);
        Assert.Equal((CardNewsKind.Warn, "Nothing was renamed", Never, null), (never.News.Kind, never.News.Headline, never.News.Detail, never.Again));

        var asks = await RunAsync(plan, "OPL.ELF");
        AssertNothingRenamed(asks);
        var again = asks.Again!.Question!;
        Assert.Equal(
            ("Rename a", "OPL.ELF is a name a launcher starts: this file would start in its place.", "OPL.ELF", CardQuestionKind.Warn, true),
            (again.Title, again.Body, again.Text!.Initial, again.Kind, again.CancelIsDefault));

        // Nothing is started by a folder's name.
        _rig.Folder(Disk + "f");
        Assert.Equal(
            "Loadout asks before it gives the name OPL.ELF: " + Launcher,
            (await RunAsync(await AskAsync(Disk, string.Empty, "f"), "OPL.ELF")).Again!.Question!.Body);

        // Its yes isn't for another name.
        Assert.Equal(CardNewsKind.Ok, (await RunAsync(asks.Again, "b")).News.Kind);
        Assert.Equal([(Disk + "a", 0u)], Changes());
        _rig.Bay.PathFiles[Disk + "a"] = _rig.Bay.PathFiles[Disk + "b"];
        _rig.Bay.PathFiles.Remove(Disk + "b");
        Assert.Equal(CardNewsKind.Ok, (await RunAsync(asks.Again, "OPL.ELF")).News.Kind);
        Assert.Equal([(Disk + "a", BayWire.PathFlagConfirmed)], Changes());
    }

    // What is in a folder is judged only as Loadout Bay renames it.
    [Fact]
    public async Task AFolderWithAFileThatAsksIsRenamedOnceAskedAgain()
    {
        Put(Disk + "A/x.elf");
        _rig.Bay.Guard = (path, confirmed) => path == Disk + "A" && !confirmed ? (BayWire.StatusCancelled, Launcher) : (0, string.Empty);

        var first = await RunAsync(await AskAsync(Disk, string.Empty, "A"), "B");

        Assert.Equal((CardNewsKind.Warn, "Nothing was renamed", Launcher), Said(first));
        Assert.Empty(Open);
        Assert.True(FolderIsThere(Disk + "A"));
        Assert.Equal(CardNewsKind.Ok, (await RunAsync(first.Again!, "B")).News.Kind);
        Assert.True(FolderIsThere(Disk + "B"));

        _rig.Bay.Guard = (path, _) => path == Disk + "B" ? (BayWire.StatusAccessDenied, "Loadout Bay keeps itself here.") : (0, string.Empty);
        var never = await RunAsync(await AskAsync(Disk, string.Empty, "B"), "C");
        Assert.Equal((CardNewsKind.Warn, "Nothing was renamed", "Loadout Bay keeps itself here."), Said(never));
        Assert.Null(never.Again);
        Assert.Empty(Open);
    }

    // A file that becomes a launcher's settings is judged by its bytes, itself or in its folder.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFileThatBecomesALaunchersSettingsLeavesAWayToStartLoadoutBay(bool folder)
    {
        // Free HDBoot reads the USB stick's file while the stick is in, and PS2BBL the stick's before the card's: one there that doesn't start
        // Loadout Bay takes the way the other file has.
        const string Bay = "hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf";
        const string Opl = "hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF";
        const string Buttons = "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\nLK_R2_E1 = " + Opl + "\r\n";
        const string OnCard = "mc0:/SYS-CONF/PS2BBL.INI";
        var (without, with) = folder ? (Buttons, Buttons + "LK_L2_E1 = " + Bay + "\r\n") : (MenuText("A game|" + Opl), MenuText("Mine|" + Opl, "Loadout Bay|" + Bay));
        _rig.Put("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf");
        _setup = _rig.Bay.Holding(Snapshot(
            folder ? LaunchersInfo("0", "ps2bbl|" + OnCard, "ps2bbl|mass0:/PS2BBL/CONFIG.INI") : LaunchersInfo("1", "fmcb|" + FreeHdBootCnf, "fmcb|mass0:/FREEHDB.CNF"),
            FileOf(folder ? OnCard : FreeHdBootCnf, with)) with { Apps = [BayInApps()], Stick = true });
        var (name, to) = folder ? ("mine", "PS2BBL") : ("mine.cnf", "FREEHDB.CNF");
        var at = Stick + (folder ? "mine/CONFIG.INI" : "mine.cnf");
        Put(at);
        _rig.Bay.PathFiles[at] = Latin1(without);
        var plan = await AskAsync(Stick, string.Empty, name);

        var refused = await RunAsync(plan, to);
        Assert.Equal((CardNewsKind.Warn, name + " keeps its name", FilesTexts.LastWay), Said(refused));
        Assert.Empty(Changes());
        Assert.Empty(Open);

        _rig.Bay.PathFiles[at] = new byte[(32 * 1024) + 1];
        plan = await AskAsync(Stick, string.Empty, name);
        Assert.Equal((CardNewsKind.Warn, "Nothing was renamed", "Loadout Bay reads settings files of up to 32 KB, and this one is bigger."), Said(await RunAsync(plan, to)));

        _rig.Bay.PathFiles[at] = Latin1(with);
        plan = await AskAsync(Stick, string.Empty, name);
        Assert.Equal(CardNewsKind.Ok, (await RunAsync(plan, to)).News.Kind);
    }

    [Fact]
    public async Task ACancelBeforeItIsAskedForLeavesItAndOneAfterIsTooLate()
    {
        Put(Disk + "a");
        var plan = await AskAsync(Disk, string.Empty, "a");
        foreach (var at in new[] { BayWire.CommandPathBrowse, BayWire.CommandPathClasses, BayWire.CommandPathRename })
        {
            using var cancel = new CancellationTokenSource();
            _rig.Bay.BeforePathRequest = (command, _) =>
            {
                if (command == at)
                {
                    cancel.Cancel();
                }
            };

            var result = await RunAsync(plan, "b", cancel.Token);

            if (at == BayWire.CommandPathRename)
            {
                Assert.Equal("Renamed a to b", result.News.Headline);
                Assert.Empty(Open);
            }
            else
            {
                AssertNothingRenamed(result);
                Assert.Equal((CardNewsKind.Warn, "Nothing was renamed", "You stopped it before anything was changed."), Said(result));
            }
        }
    }

    [Fact]
    public async Task ARenameThatCantBeRecordedIsNotAskedFor()
    {
        Put(Disk + "a");
        var plan = await AskAsync(Disk, string.Empty, "a");
        var records = new FilesRecords(_rig.Store);
        var runner = new FilesRunner(_rig.Turn, _rig.ConnectAsync, _rig.Copies, records, _rig.Time, FilesLimits.Default, _ => { }, _ => true, _rig.Log, _rig.Clock);
        using var database = new Microsoft.Data.Sqlite.SqliteConnection("Pooling=False;Data Source=" + _rig.Store.DatabasePath);
        database.Open();
        using var drop = database.CreateCommand();
        drop.CommandText = "DROP TABLE files_changes;";
        drop.ExecuteNonQuery();
        _rig.Bay.PathRequests.Clear();

        var result = await runner.RenameAsync(plan, new FileAnswer(0, 0, "b"), new Hears(_told), CancellationToken.None).WaitAsync(Limit);

        Assert.Equal((CardNewsKind.Error, "Nothing was renamed"), (result.News.Kind, result.News.Headline));
        Assert.Contains("database", result.News.Detail, StringComparison.Ordinal);
        Assert.Empty(Changes());
    }

    [Fact]
    public async Task NoConnectionRenamesNothing()
    {
        Put(Disk + "a");
        var plan = await AskAsync(Disk, string.Empty, "a");
        _rig.ConnectFails = new LoadoutBayException("Loadout Bay doesn't answer.");

        Assert.Equal((CardNewsKind.Error, "Nothing was renamed", "Loadout Bay doesn't answer."), Said(await RunAsync(plan, "b")));
    }

    // ---- Cut short, and errors ----

    // Rows 10, 11 and 4a: wherever the PS2 goes off, the file is whole under a name, and the record tells of it.
    [Theory]
    [InlineData(Disk, "b")]
    [InlineData(Stick, "b")]
    [InlineData(Card, "b")]
    [InlineData(Card, "A")]
    public async Task CutAtAnyStepTheFileIsWholeAndItsRecordOpen(string root, string to)
    {
        var both = 0;
        for (var step = 1; ; step++)
        {
            Assert.InRange(step, 1, 30);
            using var test = new RenameFilesTests();
            var bytes = test.Put(root + "a", 5000, 3);
            var plan = await test.AskAsync(root, string.Empty, "a");
            test._rig.Bay.CutAfterSteps(step);

            var result = await test.RunAsync(plan, to);

            if (!test._rig.Bay.WasCut)
            {
                Assert.Equal(CardNewsKind.Ok, result.News.Kind);
                Assert.InRange(both, root == Disk ? 0 : 1, 30);
                return;
            }

            Assert.Equal(
                (CardNewsKind.Error, "The connection to Loadout Bay was lost", "Loadout doesn't know whether a was renamed. Connect again to see what's there."),
                Said(result));
            Assert.True(result.ReadAgain);
            var record = Assert.Single(test.Open);
            Assert.Equal((root + "a", root + to), (record.Ps2Path, record.NewPath));
            Assert.Contains([test.OnPs2(root + "a"), test.OnPs2(root + to)], each => each is not null && each.AsSpan().SequenceEqual(bytes));
            both += test.OnPs2(root + "a") is not null && test.OnPs2(root + to) is not null ? 1 : 0;
        }
    }

    // An error for a rename: what the folder lists then decides.
    [Fact]
    public async Task AnErrorIsToldByWhatTheFolderListsThen()
    {
        Put(Card + "a", 5000);
        _rig.Bay.StatusAfterDoing = (command, _) => command == BayWire.CommandPathRename ? BayWire.StatusIo : 0;
        var done = await RunAsync(await AskAsync(Card, string.Empty, "a"), "b");
        Assert.Equal((CardNewsKind.Ok, "Renamed a to b"), (done.News.Kind, done.News.Headline));
        Assert.Empty(Open);

        // Both names there: the new one may be cut short.
        Put(Card + "x", 5000);
        _rig.Bay.StatusAfterDoing = (command, _) =>
        {
            if (command != BayWire.CommandPathRename)
            {
                return 0;
            }

            Put(Card + "x", 5000);
            return BayWire.StatusIo;
        };
        var both = await RunAsync(await AskAsync(Card, string.Empty, "x"), "c");
        Assert.Equal((CardNewsKind.Error, "Loadout Bay couldn't rename x"), (both.News.Kind, both.News.Headline));
        Assert.EndsWith("x is still there. Delete c beside it, which may be unfinished, then rename again.", both.News.Detail, StringComparison.Ordinal);
        Assert.Single(Open);
    }

    [Theory]
    [InlineData(Disk, BayWire.StatusIo, "Loadout Bay couldn't rename a", true)]
    [InlineData(Stick, BayWire.StatusBusy, "Loadout Bay couldn't rename a", true)]
    [InlineData(Disk, BayWire.StatusBusy, "Loadout Bay is installing a game", true)]
    [InlineData(Disk, BayWire.StatusChangeHeld, "This has to wait", true)]
    [InlineData(Disk, BayWire.StatusExists, "+OPL changed since Loadout read it", true)]
    [InlineData(Disk, BayWire.StatusNotFound, "+OPL changed since Loadout read it", true)]
    [InlineData(Stick, BayWire.StatusStale, "The USB stick in the PS2 changed since Loadout read it", true)]
    [InlineData(Stick, BayWire.StatusNoDevice, "The USB stick isn't in the PS2 any more", true)]
    [InlineData(Disk, BayWire.StatusInvalid, "Loadout Bay couldn't rename a", true)]
    public async Task ARefusedRenameLeavesItAndNoRecord(string root, int status, string headline, bool closed)
    {
        var bytes = Put(root + "a");
        var plan = await AskAsync(root, string.Empty, "a");
        _rig.Bay.Guard = (path, _) => path == root + "a" ? (status, string.Empty) : (0, string.Empty);

        var result = await RunAsync(plan, "b");

        Assert.Equal(headline, result.News.Headline);
        Assert.Contains("Nothing was renamed.", result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(root == Stick && status == BayWire.StatusBusy, result.News.Detail.Contains("under two names", StringComparison.Ordinal));
        Assert.Equal(closed, Open.Count == 0);
        Assert.Equal(bytes, OnPs2(root + "a"));
    }

    // Refused before it began, so nothing has to be looked at: a look that fails leaves nothing in doubt.
    [Theory]
    [InlineData(BayWire.StatusBusy)]
    [InlineData(BayWire.StatusChangeHeld)]
    public async Task ARenameThatHadToWaitIsKnownWithoutALook(int status)
    {
        var bytes = Put(Disk + "a");
        var plan = await AskAsync(Disk, string.Empty, "a");
        _rig.Bay.Guard = (path, _) =>
        {
            _rig.Bay.PathListStatus = _ => BayWire.StatusIo;
            return path == Disk + "a" ? (status, string.Empty) : (0, string.Empty);
        };

        var result = await RunAsync(plan, "b");

        Assert.Contains("Nothing was renamed.", result.News.Detail, StringComparison.Ordinal);
        Assert.Empty(Open);
        Assert.Equal(bytes, OnPs2(Disk + "a"));
    }

    [Fact]
    public async Task AFullCardKeepsTheName()
    {
        Put(Card + "a", 5_000_000);

        var result = await RunAsync(await AskAsync(Card, string.Empty, "a"), "b");

        Assert.Equal((CardNewsKind.Error, "There isn't room on memory card 1", "Nothing was renamed."), Said(result));
        Assert.Empty(Open);
        Assert.Null(OnPs2(Card + "b"));
    }

    // Of a card swapped in the middle of the copy nothing is said that isn't known.
    [Fact]
    public async Task ACardSwappedInTheMiddleLeavesTheRecord()
    {
        Put(Card + "a");
        var plan = await AskAsync(Card, string.Empty, "a");
        _rig.Bay.StatusAfterDoing = (command, _) => command == BayWire.CommandPathRename ? BayWire.StatusStale : 0;

        var result = await RunAsync(plan, "b");

        Assert.Equal("Loadout doesn't know whether a was renamed. Connect again to see what's there.", result.News.Detail);
        Assert.Single(Open);
    }

    // ---- New folder ----

    [Fact]
    public async Task ANewFolderStartsWithAFreeName()
    {
        Put(Stick + "APPS/x");
        var question = (await AskFolderAsync(Stick, "APPS")).Question!;
        Assert.Equal(("New folder in APPS on the USB stick", "Name", "New folder", "_Make folder"), (question.Title, question.Text!.Label, question.Text.Initial, question.Confirm));
        Assert.Equal((null, 64, CardQuestionKind.Question, string.Empty), (question.Text.Selected, question.Text.MaxLength, question.Kind, question.Body));
        Assert.Equal("New folder in +OPL", (await AskFolderAsync(Disk)).Question!.Title);
        Put(Stick + "APPS/NEW FOLDER");
        Assert.Equal("New folder (2)", (await AskFolderAsync(Stick, "APPS")).Question!.Text!.Initial);
    }

    [Fact]
    public async Task OnACardsTopAFolderShowsAmongTheSaves()
    {
        Put(Card + "MINE/x");
        var top = (await AskFolderAsync(Card)).Question!;
        Assert.Equal(("New folder on memory card 1", "A folder here shows among the saves in the PS2's own browser.", LeaveCard), (top.Title, top.Note, top.Body));
        // Enter makes it, as everywhere: a delete undoes it.
        Assert.Equal((CardQuestionKind.Question, false, 31), (top.Kind, top.CancelIsDefault, top.Text!.MaxLength));

        // A name that is another tab's: the folder could never be changed here again.
        Assert.Equal("OPL keeps its settings in this folder. The OPL's settings tab changes them.", top.Text.Check("OPL").Note);
        Assert.False(top.Text.Check("OPL").Ok);
        Assert.Equal(string.Empty, (await AskFolderAsync(Card, "MINE")).Question!.Note);
        Assert.True((await AskFolderAsync(Card, "MINE")).Question!.Text!.Check("OPL").Ok);
    }

    [Theory]
    [InlineData(Disk)]
    [InlineData(Stick)]
    [InlineData(Card)]
    public async Task AFolderIsMadeAndSelectedWithNoRecord(string root)
    {
        Put(root + "X/a");
        _rig.Bay.BeforePathRequest = (_, _) => Assert.Empty(Open);

        var result = await RunAsync(await AskFolderAsync(root, "X"), "Mine");

        Assert.Equal((CardNewsKind.Ok, "Made the folder Mine", "In X " + (root == Disk ? "in " : "on ") + PlaceOf(root).InWords + "."), Said(result));
        Assert.Equal(("Mine", true), (result.Select, result.ReadAgain));
        Assert.True(FolderIsThere(root + "X/Mine"));
        Assert.Equal([(root + "X/Mine", root == Card ? BayWire.PathFlagConfirmed : 0)], Changes());
    }

    [Fact]
    public async Task AFolderThatCameMeanwhileIsntSaidToBeMade()
    {
        var plan = await AskFolderAsync(Disk);
        Put(Disk + "mine/x");

        var result = await RunAsync(plan, "Mine");

        Assert.Equal((CardNewsKind.Warn, "+OPL changed since Loadout read it", "No folder was made. Check the files and try again."), Said(result));
        Assert.Empty(Changes());
    }

    [Fact]
    public async Task AFolderWhoseAnswerNeverCameIsntKnown()
    {
        var plan = await AskFolderAsync(Disk);
        _rig.Bay.CutAfterSteps(1);
        Assert.Equal(
            (CardNewsKind.Error, "The connection to Loadout Bay was lost", "Loadout doesn't know whether Mine was made. Connect again to see what's there."),
            Said(await RunAsync(plan, "Mine")));

        plan = await AskFolderAsync(Disk);
        _rig.Bay.Guard = (path, _) => path == Disk + "New" ? (BayWire.StatusNoSpace, string.Empty) : (0, string.Empty);
        Assert.Equal(
            (CardNewsKind.Error, "There isn't room in +OPL", "No folder was made. To make room, delete memory cards no game uses, or apps."),
            Said(await RunAsync(plan, "New")));
    }

    [Fact]
    public async Task AFolderWhoseNameAsksIsAskedAboutAgain()
    {
        var plan = await AskFolderAsync(Disk);
        AsksOf(Disk + "THM/", "OPL keeps its settings in this folder.");
        _rig.Bay.Verdicts = path => path.TrimEnd('/') == Disk + "THM" ? new(BayPathClass.Confirm, "It asks.") : new(BayPathClass.Free, string.Empty);

        var first = await RunAsync(plan, "THM");

        Assert.Equal((CardNewsKind.Warn, "No folder was made", "It asks."), Said(first));
        Assert.Equal("Loadout asks before it gives the name THM: It asks.", first.Again!.Question!.Body);
        Assert.Equal(CardNewsKind.Ok, (await RunAsync(first.Again, "THM")).News.Kind);
        Assert.Equal([(Disk + "THM", BayWire.PathFlagConfirmed)], Changes());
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
