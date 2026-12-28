using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;
using static Loadout.Files.PanesScene;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>The Files tab's panes: drops, whose finds mark a row, Restore…, one read of the records, and the faults no test told.</summary>
public sealed class FolderPaneMoreTests
{
    private const string Keeps = "Loadout Bay keeps itself in this folder.";
    private const string SaveOff = "Saves are deleted on the Memory cards tab, which keeps a backup you can restore.";

    private static readonly BayVerdict Locked = new(BayPathClass.Never, Keeps);
    private static readonly PlaceMark AnotherStick = PlaceMark.Of(CopyRig.AnotherStick);

    private static FolderPane Pane(FolderRead folder, FilesContext? context = null, FolderKnown? known = null, PlacesRead? places = null) =>
        FolderPane.Of(folder, places ?? Places(), context ?? Context(), known);

    private static FolderKnown With(params FilesFind[] finds) => new() { Finds = finds };

    private static string? Off(FolderActions actions, FileCommand command) => Assert.Single(actions.Buttons, button => button.Command == command).Reason;

    // ---- Drops go by what may be made in the folder (I1) ----

    // Loadout Bay never lets APPS be deleted or renamed, on any disk: that is what its row's verdict says, not what goes into it.
    [Theory]
    [InlineData(PcDrag.Files)]
    [InlineData(PcDrag.Folders)]
    [InlineData(PcDrag.Files | PcDrag.Folders)]
    public void AFolderThatIsNeverDeletedStillTakesWhatIsDroppedOnIt(PcDrag dragged)
    {
        Assert.Equal(new DropAnswer(true, "Copy to APPS"), Pane(Folder(Opl, string.Empty, Dir("APPS", Locked), Dir("ART"))).Drop("APPS", dragged, busy: false));
        Assert.Equal(new DropAnswer(true, "Copy to OPL"), Pane(Folder(Common, string.Empty, Dir("OPL", Locked))).Drop("OPL", dragged, busy: false));
        Assert.Equal(new DropAnswer(true, "Copy to TOOLS"), Pane(Folder(Place.Card(0), string.Empty, Dir("TOOLS", Locked))).Drop("TOOLS", dragged, busy: false));
    }

    // In a partition that is only read nothing goes into its folders either; where only files, or only folders, are refused, a folder there may take both.
    [Fact]
    public void AFolderInOneThatTakesNothingTakesNothing()
    {
        var folder = Folder(Opl, "X", Dir("d"));

        Assert.Equal(new DropAnswer(false, "Can't copy here: " + Keeps), Pane(folder.ReadOnly(Keeps)).Drop("d", PcDrag.Files, busy: false));
        Assert.True(Pane(folder.ReadOnly(Keeps, folders: false)).Drop("d", PcDrag.Files, busy: false).Takes);
        Assert.True(Pane(folder.ReadOnly(Keeps, files: false)).Drop("d", PcDrag.Folders, busy: false).Takes);
    }

    // Files and folders have reasons of their own.
    [Theory]
    [InlineData(PcDrag.Files, "No files.")]
    [InlineData(PcDrag.Folders, "No folders.")]
    [InlineData(PcDrag.Files | PcDrag.Folders, "No files.")]
    public void ADropThatIsntTakenHasTheReasonOfWhatIsDragged(PcDrag dragged, string reason)
    {
        var folder = Folder(Opl, "X", Dir("d"));
        folder = folder with { Browse = folder.Browse with { NewFile = new(BayPathClass.Never, "No files."), NewFolder = new(BayPathClass.Never, "No folders.") } };

        Assert.Equal(new DropAnswer(false, "Can't copy here: " + reason), Pane(folder).Drop(null, dragged, busy: false));
        Assert.Equal(new DropAnswer(false, "Can't copy here: " + reason), Pane(folder).Drop("d", dragged, busy: false));
    }

    // ---- Whose find marks a row (I3, M5) ----

    [Fact]
    public void AFindOfAnotherStickMarksNoRow()
    {
        var find = Find("mass0:/BOOT.ELF");
        var folder = Folder(Place.Stick, string.Empty, File("BOOT.ELF"));
        FolderRow Row(FolderRead read, FilesFind with) => Assert.Single(Pane(read, known: With(with)).Rows);

        Assert.Equal(FileRowState.DidntFinish, Row(folder, find).State);
        var other = Row(folder with { Mark = AnotherStick }, find);
        Assert.Equal((FileRowState.None, string.Empty, null), (other.State, other.Changed, other.Tip));

        // Of one with the same serial number but another size, and of none that could be told, it isn't known to be the stick's.
        Assert.Equal(FileRowState.None, Row(folder with { Mark = Mark with { Total = Mark.Total + 1 } }, find).State);
        Assert.Equal(FileRowState.None, Row(folder with { Mark = PlaceMark.None }, find with { Record = find.Record with { Mark = PlaceMark.None } }).State);
        Assert.False(Pane(folder with { Mark = AnotherStick }, known: With(find)).ShowsChanged);
    }

    [Fact]
    public void AFindOfAnotherPs2MarksNoRow()
    {
        var find = Find("hdd0:+OPL/BOOT.ELF");
        FileRowState State(FilesFind with, PlacesRead places) => Assert.Single(Pane(Folder(Opl, string.Empty, File("BOOT.ELF")), known: With(with), places: places).Rows).State;

        Assert.Equal(FileRowState.DidntFinish, State(find, Places()));
        Assert.Equal(FileRowState.None, State(find with { Record = find.Record with { ConsoleKey = "another" } }, Places()));
        Assert.Equal(FileRowState.None, State(find with { Record = find.Record with { ConsoleKey = null } }, Places() with { ConsoleKey = null }));
    }

    // Nothing tells whether it is this card's file: the row doesn't say that it is, its tooltip what is known.
    [Fact]
    public void AFindOfACardNobodyCanTellDoesntCallItsFileUnfinished()
    {
        var find = Find("mc0:/BOOT.ELF", CardNewsKind.Info, "BOOT.ELF on memory card 1 may not be whole") with { Unsure = true };
        var row = Assert.Single(Pane(Folder(Place.Card(0), string.Empty, File("BOOT.ELF", modified: Day)), known: With(find)).Rows);

        Assert.Equal((FileRowState.None, "26 Nov 2026, 09:15", "BOOT.ELF on memory card 1 may not be whole"), (row.State, row.Changed, row.Tip));
    }

    // A check that found it whole is news to read, not a file to delete.
    [Fact]
    public void AFileACheckFoundWholeIsNotUnfinished()
    {
        var row = Assert.Single(Pane(Folder(Opl, string.Empty, File("BOOT.ELF", modified: Day)), known: With(Find("hdd0:+OPL/BOOT.ELF", CardNewsKind.Ok, "BOOT.ELF is whole"))).Rows);

        Assert.Equal((FileRowState.None, "26 Nov 2026, 09:15", null), (row.State, row.Changed, row.Tip));
    }

    // One found whole doesn't hide another change of the same file that isn't.
    [Fact]
    public void TheOldestFindThatIsStillOpenMarksTheRow()
    {
        var row = Assert.Single(Pane(
            Folder(Opl, string.Empty, File("BOOT.ELF")),
            known: With(Find("hdd0:+OPL/BOOT.ELF", CardNewsKind.Ok, "whole"), Find("hdd0:+OPL/BOOT.ELF", headline: "second"), Find("hdd0:+OPL/BOOT.ELF", headline: "third"))).Rows);

        Assert.Equal((FileRowState.DidntFinish, "second"), (row.State, row.Tip));
    }

    // One more rule.
    [Fact]
    public void ALockedFilesTooltipIsLoadoutBaysReason()
    {
        var row = Assert.Single(Pane(Folder(Opl, string.Empty, File("BOOT.ELF", verdict: Locked)), known: With(Find("hdd0:+OPL/BOOT.ELF"))).Rows);

        Assert.Equal((FileRowState.DidntFinish, Keeps), (row.State, row.Tip));
    }

    // ---- One folder, many selections (M1) ----

    [Fact]
    public void ASelectionLeavesTheRowsAsTheyAre()
    {
        var pane = Pane(Folder(Opl, "X", File("b", 10), File("a", 20), Dir("c")));
        var rows = pane.Rows;

        Assert.Equal("1 of 3 selected \u00B7 20 bytes", pane.Select(["a"], busy: false).Footer);
        Assert.Equal("2 of 3 selected \u00B7 30 bytes", pane.Select(["a", "b", "a"], busy: false).Footer);
        Assert.Equal("3 items", pane.Select([], busy: false).Footer);
        Assert.Same(rows, pane.Rows);

        // Whatever order they were selected in, the first in the list that never goes is named.
        var two = Pane(Folder(Opl, "X", File("x", verdict: Locked), File("y", verdict: Locked)));
        Assert.Equal("x can't be deleted: " + Keeps, Off(two.Select(["y", "x"], busy: false), FileCommand.Delete));
    }

    // ---- A damaged listing (M2) ----

    [Fact]
    public async Task AFolderThatListsANameTwiceIsShown()
    {
        using var rig = new PutRightRig();
        rig.Set("mass0:/a.elf", [1]);
        rig.Rig.Records.Open(Record("mass0:/a.elf", "mass0:/z.elf", FilesChange.Rename) with { ConsoleKey = rig.Key });
        var read = await rig.Rig.ReadAsync(Place.Stick);
        var twice = read with { Browse = read.Browse with { Entries = [.. read.Browse.Entries, .. read.Browse.Entries] } };

        var known = FolderKnown.Read(twice, rig.Context, rig.Rig.Copies);

        Assert.Equal(["a.elf"], known.Held.Keys);
        var pane = Pane(twice, known: known);
        Assert.Equal(2, pane.Rows.Count);
        Assert.Equal("1 of 2 selected \u00B7 1 byte", pane.Select(["a.elf"], busy: false).Footer);
    }

    // ---- What a rename holds, by one read of the records (M8) ----

    [Fact]
    public async Task EachNameARenameHoldsIsTold()
    {
        using var rig = new PutRightRig();
        rig.Set("mass0:/APPS/a.elf", [1]);
        rig.Set("mass0:/b.elf", [1]);
        rig.Set("mass0:/c.elf", [1]);
        rig.Set("mass0:/free.elf", [1]);
        void Cut(string from, string to) => rig.Rig.Records.Open(Record(from, to, FilesChange.Rename) with { ConsoleKey = rig.Key });
        Cut("mass0:/APPS/a.elf", "mass0:/APPS/z.elf");
        Cut("mass0:/B.ELF", "mass0:/y.elf");
        Cut("mass0:/x.elf", "mass0:/c.elf.bak");

        var read = await rig.Rig.ReadAsync(Place.Stick);
        read = read with { Browse = read.Browse with { Entries = [.. read.Browse.Entries.Select(entry => entry with { KeptAsBak = entry.Name == "c.elf" })] } };
        var held = FolderKnown.Read(read, rig.Context, rig.Rig.Copies).Held;

        // The folder one is in, the name in any case, and the .bak that goes with a file.
        Assert.Equal(["APPS", "b.elf", "c.elf"], held.Keys.Order(StringComparer.Ordinal));
        Assert.StartsWith("Renaming a.elf to z.elf didn't finish", held["APPS"], StringComparison.Ordinal);
        Assert.StartsWith("Renaming B.ELF to y.elf didn't finish", held["b.elf"], StringComparison.Ordinal);
        Assert.StartsWith("Renaming x.elf to c.elf.bak didn't finish", held["c.elf"], StringComparison.Ordinal);
    }

    // ---- Restore… (M3, M4) ----

    // Where Rename and Delete are off in a save, so is Restore…, and nothing is looked for.
    [Fact]
    public void DeepInASaveNothingIsRestored()
    {
        var context = Context(card1: Card1(null, ("STUFF", ["a.txt"])));
        var file = File("x");
        var folder = Folder(Place.Card(0), "BASLUS-9/sub", file);
        var top = Folder(Place.Card(0), "BASLUS-9", File("icon.sys"), Dir("sub")).Browse;
        FolderActions Selected(FolderRead read, FolderKnown known) => Pane(read, context, known).Select(["x"], busy: false, new KnownVersions(read, "x", new VersionsPlan(read, file)));

        var actions = Selected(folder, new FolderKnown { Top = top });
        Assert.Equal(SaveOff, Off(actions, FileCommand.Restore));
        Assert.Equal((false, SaveOff), Assert.Single(actions.RowMenu, item => item.Command == FileCommand.Restore) is var item ? (item.IsEnabled, item.Reason) : default);
        Assert.Equal(SaveOff, Off(Pane(folder, context, new FolderKnown { Top = top }).Select(["x"], busy: false), FileCommand.Restore));
        Assert.Null(Pane(folder, context, new FolderKnown { Top = top }).Select(["x"], busy: false).LooksFor);
        Assert.Null(Off(Selected(folder with { Inner = "STUFF/sub" }, FolderKnown.Nothing), FileCommand.Restore));
    }

    // BOOT.ELF's versions in one folder are not those of BOOT.ELF in another, nor another file's.
    [Fact]
    public void VersionsAreOfOneFileInOneFolder()
    {
        var (a, b) = (Folder(Opl, "A", File("BOOT.ELF"), File("x")), Folder(Opl, "B", File("BOOT.ELF"), File("x")));
        KnownVersions Of(FolderRead folder) => new(folder, "BOOT.ELF", new VersionsPlan(folder, folder.Browse.Entries[0]));

        var right = Pane(a).Select(["BOOT.ELF"], busy: false, Of(a));
        Assert.Equal((null, null), (Off(right, FileCommand.Restore), right.LooksFor));
        Assert.Contains(right.RowMenu, item => item.Command == FileCommand.Restore);
        foreach (var (selected, versions) in new[] { ("BOOT.ELF", Of(b)), ("x", Of(a)) })
        {
            var actions = Pane(a).Select([selected], busy: false, versions);
            Assert.Equal(("Loadout is still looking for earlier versions of it.", selected), (Off(actions, FileCommand.Restore), actions.LooksFor));
            Assert.DoesNotContain(actions.RowMenu, item => item.Command == FileCommand.Restore);
        }
    }

    [Fact]
    public void TheVersionsLookedForAreTheOneFilesSelected()
    {
        var folder = Folder(Opl, "A", File("x"), File("y"), Dir("d"));
        string? Looks(params string[] selected) => Pane(folder).Select(selected, busy: false).LooksFor;

        Assert.Equal("x", Looks("x"));
        Assert.Null(Looks());
        Assert.Null(Looks("x", "y"));
        Assert.Null(Looks("d"));
        Assert.Null(Pane(folder).Select(["x"], busy: false, new KnownVersions(folder, "x", null)).LooksFor);

        // While something runs they can still be looked for.
        Assert.Equal("x", Pane(folder).Select(["x"], busy: true).LooksFor);
    }

    [Fact]
    public async Task TheVersionsAreReadFromTheRecordsAndAFailureIsTheReason()
    {
        using var rig = new PutRightRig();
        rig.Set("mass0:/a.elf", [1]);
        rig.Set("mass0:/a.elf.bak", [2, 2]);
        var folder = await rig.Rig.ReadAsync(Place.Stick);
        KnownVersions Read(string name) => KnownVersions.Read(folder, name, rig.Context, rig.Rig.Copies, new TransferTime());

        Assert.Equal(("a.elf", folder, true, null), Read("a.elf") is var known ? (known.Name, known.Folder, known.Plan is not null, known.Error) : default);
        Assert.Null(Read("a.elf.bak").Plan);

        var failed = new KnownVersions(folder, "a.elf", null) { Error = "Loadout couldn't use its database." };
        var actions = Pane(folder).Select(["a.elf"], busy: false, failed);
        Assert.Equal(("Loadout couldn't use its database.", null), (Off(actions, FileCommand.Restore), actions.LooksFor));
    }

    // ---- The other faults no test told ----

    // (a): the room of a place that is known shows in a locked folder too.
    [Fact]
    public void ALockedFolderOfAPlaceWithKnownRoomShowsIt() => Assert.Equal("3.8 MB free of 128 MB", Pane(Folder(Opl, "X").ReadOnly(Keeps)).Room);

    // (g): the rule of a card's folders isn't asked of a file at its top, whatever its name.
    [Fact]
    public void AFileAtACardsTopIsNoFolderOfAnotherTab()
    {
        FolderActions Selected(BayBrowseEntry entry) => Pane(Folder(Place.Card(0), string.Empty, entry)).Select(["OPL"], busy: false);

        Assert.Null(Off(Selected(File("OPL")), FileCommand.Delete));
        Assert.NotNull(Off(Selected(Dir("OPL")), FileCommand.Delete));
    }
}
