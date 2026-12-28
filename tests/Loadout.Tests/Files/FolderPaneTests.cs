using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;
using static Loadout.Files.PanesScene;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>A folder as the Files tab shows it (<see cref="FolderPane"/>): its rows, path, note, footer, buttons, menus and drops.</summary>
public sealed class FolderPaneTests
{
    private const string FmcbCnf = "mc0:/SYS-CONF/FREEMCB.CNF";
    private const string SaveOff = "Saves are deleted on the Memory cards tab, which keeps a backup you can restore.";
    private const string AddOff = "Saves are added on the Memory cards tab.";
    private const string OplOff = "OPL keeps its settings in this folder. The OPL's settings tab changes them.";
    private const string LauncherOff = "FreeMcBoot's menu starts BOOT.ELF from this folder. Take it out of the menu on the Start-up menu tab first.";
    private const string LastWay = "Loadout Bay could no longer be started: keep this file, or add Loadout Bay to a start-up menu first.";

    private static readonly SetupSnapshot Fmcb = Snapshot(
        LaunchersInfo("1", "fmcb|" + FmcbCnf) + "launch=mc0:/BOOT/BOOT.ELF\nlaunch_by=" + FmcbCnf + "|mc0:/BOOT/BOOT.ELF\n", FileOf(FmcbCnf, MenuText("wLE|mc0:/BOOT/BOOT.ELF")));

    // A card with a save, FreeMcBoot's menu folder, OPL's, and one of somebody's files.
    private static readonly FilesContext OnCard = Context(
        Fmcb, Card1(Fmcb, ("BASLUS-1", ["icon.sys", "data"]), ("OPL", ["conf_opl.cfg"]), ("BOOT", ["BOOT.ELF"]), ("STUFF", ["a.txt"])));

    private static readonly FolderRead Stuff = Folder(Opl, "APPS", File("b.elf", 300), Dir("CFG"), File("a.txt", 100));

    // A folder and what is selected in it, as the view has the two.
    private sealed record Both(FolderPane Pane, FolderActions Actions)
    {
        public IReadOnlyList<FolderRow> Rows => Pane.Rows;

        public IReadOnlyList<FolderCrumb> Crumbs => Pane.Crumbs;

        public string Room => Pane.Room;

        public FolderNote? Note => Pane.Note;

        public string Empty => Pane.Empty;

        public bool ShowsChanged => Pane.ShowsChanged;

        public string? ChangedTip => Pane.ChangedTip;

        public string Footer => Actions.Footer;

        public string? UpOff => Actions.UpOff;

        public IReadOnlyList<FileCommandState> Buttons => Actions.Buttons;

        public IReadOnlyList<FileCommandState> AddMenu => Actions.AddMenu;

        public IReadOnlyList<FileCommandState> RowMenu => Actions.RowMenu;

        public IReadOnlyList<FileCommandState> AreaMenu => Actions.AreaMenu;
    }

    private static Both Pane(
        FolderRead folder, string[]? selected = null, FolderKnown? known = null, FilesContext? context = null, bool busy = false, PlacesRead? places = null, KnownVersions? versions = null)
    {
        var pane = FolderPane.Of(folder, places ?? Places(), context ?? Context(), known);
        return new Both(pane, pane.Select(selected ?? [], busy, versions));
    }

    private static FileCommandState Button(Both pane, FileCommand command) => Assert.Single(pane.Buttons, button => button.Command == command);

    private static string? Why(FolderRead folder, FileCommand command, string[] selected, FilesContext? context = null, FolderKnown? known = null, KnownVersions? versions = null)
    {
        var button = Button(Pane(folder, selected, known, context, versions: versions), command);
        Assert.Equal(button.IsEnabled, button.Reason is null);
        return button.Reason;
    }

    private static string[] Names(Both pane) => [.. pane.Rows.Select(row => row.Name)];

    // ---- The list ----

    [Theory]
    [InlineData(FileColumn.Name, false, "a|C|x.elf|y.ELF|Z.txt")]
    [InlineData(FileColumn.Name, true, "C|a|Z.txt|y.ELF|x.elf")]
    [InlineData(FileColumn.Size, false, "a|C|Z.txt|x.elf|y.ELF")]
    [InlineData(FileColumn.Size, true, "a|C|x.elf|y.ELF|Z.txt")]
    [InlineData(FileColumn.Changed, false, "a|C|x.elf|y.ELF|Z.txt")]
    [InlineData(FileColumn.Changed, true, "C|a|Z.txt|x.elf|y.ELF")]
    public void FoldersAreFirstInEachSort(FileColumn by, bool descending, string names)
    {
        var folder = Folder(
            Opl, string.Empty, File("y.ELF", 20, modified: Day), Dir("C", modified: Day.AddDays(1)), File("Z.txt", 10, modified: Day.AddDays(2)), File("x.elf", 20, modified: Day),
            Dir("a", modified: Day));

        Assert.Equal(names, string.Join('|', Names(Pane(folder, known: new FolderKnown { Sort = new(by, descending) }))));
    }

    [Fact]
    public void ARowHasItsSizeAndItsDayInThisPcsTime()
    {
        var rows = Pane(Folder(Opl, string.Empty, Dir("d", modified: Day), File("e", 40, modified: Day), File("f", 1_258_291), File("g", uint.MaxValue))).Rows;

        Assert.Equal(["|26 Nov 2026, 09:15", "40 bytes|26 Nov 2026, 09:15", "1.2 MB|", "4 GB or more|"], rows.Select(row => row.Size + "|" + row.Changed));
        Assert.Equal([null, null, null, "Loadout copies only files under 4 GB."], rows.Select(row => row.Tip));
    }

    [Fact]
    public void ANameIsShownAsAPersonReadsItAndALockIsOnlyForWhatNeverChanges()
    {
        var rows = Pane(Folder(Opl, string.Empty, File("Pok\u00C3\u00A9[1].bak"), File("never", verdict: new(BayPathClass.Never, Never)), File("asks", verdict: new(BayPathClass.Confirm, Asks)))).Rows;

        Assert.Equal([("asks", false, null), ("never", true, Never)], rows.Take(2).Select(row => (row.Shown, row.Locked, row.Tip)));
        Assert.Equal(("Pok\u00E9[1].bak", "Pok\u00C3\u00A9[1].bak", "The PS2 uses names ending in .bak for older versions of files."), (rows[2].Shown, rows[2].Name, rows[2].Tip));
    }

    // Only a .part Loadout's records name is an unfinished copy; a person's own is a file.
    [Fact]
    public void AnUnfinishedCopyOfLoadoutsSaysSo()
    {
        var parts = new UnfinishedParts(Opl, ["APPS/a"], [("APPS/b", 100), ("APPS/d", 0)]);
        var folder = Folder(Opl, "APPS", File("a.part", 7, modified: Day), File("b.part", 100, modified: Day), File("c.part", 7, modified: Day), Dir("d.part", modified: Day), File("b.PART2", 100));

        var rows = Pane(folder, known: new FolderKnown { Unfinished = parts }).Rows.Where(row => !row.IsFolder).ToList();

        Assert.Equal([FileRowState.Unfinished, FileRowState.Unfinished, FileRowState.None, FileRowState.None], rows.OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase).Select(row => row.State).Order().Reverse());
        Assert.All(rows.Where(row => row.Name is "a.part" or "b.part"), row =>
            Assert.Equal(("Unfinished copy", "A copy that stopped part-way. Delete it to free its room."), (row.Changed, row.Tip)));
        Assert.Equal("26 Nov 2026, 09:15", rows.Single(row => row.Name == "c.part").Changed);
        Assert.Equal(FileRowState.None, Pane(folder, known: new FolderKnown { Unfinished = parts }).Rows[0].State);
    }

    [Theory]
    [InlineData("mass0:/APPS/BOOT.ELF", true)]
    [InlineData("mass0:/apps/boot.elf", true)]
    [InlineData("mass0:/BOOT.ELF", false)]
    [InlineData("mass0:/APPS/BOOT.ELF.bak", false)]
    [InlineData("hdd0:+OPL/APPS/BOOT.ELF", false)]
    public void AFileWhoseChangeDidntFinishSaysSoWhileItsFindIsOpen(string path, bool said)
    {
        var row = Assert.Single(Pane(Folder(Place.Stick, "APPS", File("BOOT.ELF")), known: new FolderKnown { Finds = [Find(path)] }).Rows);

        Assert.Equal(said ? (FileRowState.DidntFinish, "Didn't finish", "Copying it didn't finish") : (FileRowState.None, string.Empty, null), (row.State, row.Changed, row.Tip));
    }

    [Fact]
    public void BothNamesOfARenameThatDidntFinishSaySo()
    {
        var find = new FilesFind(Record("mass0:/a.elf", "mass0:/b.elf", FilesChange.Rename), new CardNews(CardNewsKind.Warn, "The stick may need a check", string.Empty), null);

        Assert.Equal(
            [FileRowState.DidntFinish, FileRowState.DidntFinish, FileRowState.None],
            Pane(Folder(Place.Stick, string.Empty, File("a.elf"), File("b.elf"), File("c.elf")), known: new FolderKnown { Finds = [find] }).Rows.Select(row => row.State));
    }

    // The hard disk tells cases apart.
    [Fact]
    public void AnotherCaseIsAnotherFileOnTheHardDisk() => Assert.Equal(
        FileRowState.None, Assert.Single(Pane(Folder(Opl, string.Empty, File("boot.elf")), known: new FolderKnown { Finds = [Find("hdd0:+OPL/BOOT.ELF")] }).Rows).State);

    // ---- Changed on the stick ----

    [Fact]
    public void TheSticksFoldersHaveNoColumnOfDatesButForAStateToTell()
    {
        var folder = Folder(Place.Stick, string.Empty, File("a.elf"), Dir("b"));

        Assert.Equal((false, null), Pane(folder) is var plain ? (plain.ShowsChanged, plain.ChangedTip) : default);
        var told = Pane(folder, known: new FolderKnown { Finds = [Find("mass0:/a.elf")] });
        Assert.Equal((true, "The USB stick doesn't tell when its files changed."), (told.ShowsChanged, told.ChangedTip));
        Assert.Equal((true, null), Pane(Stuff) is var disk ? (disk.ShowsChanged, disk.ChangedTip) : default);
        Assert.True(Pane(Folder(Place.Card(0), string.Empty)).ShowsChanged);
    }

    // ---- The path and the room ----

    [Fact]
    public void ThePathHasThePlaceThenEachFolder()
    {
        var pane = Pane(Folder(Opl, "APPS/Pok%C3%A9"));

        Assert.Equal([new FolderCrumb("+OPL", string.Empty, false), new("APPS", "APPS", false), new("Pok\u00E9", "APPS/Pok%C3%A9", true)], pane.Crumbs);
        Assert.Null(pane.UpOff);
        Assert.Equal([new FolderCrumb("USB stick in the PS2", string.Empty, true)], Pane(Folder(Place.Stick, string.Empty)).Crumbs);
        Assert.Equal("Memory card 2", Pane(Folder(Place.Card(1), "X")).Crumbs[0].Label);
        Assert.Equal("This is the top folder of +OPL.", Pane(Folder(Opl, string.Empty)).UpOff);
        Assert.Equal(CardTexts.WaitForPage, Pane(Stuff, busy: true).UpOff);
    }

    [Fact]
    public void TheRoomIsThePlaces()
    {
        Assert.Equal("3.8 MB free of 128 MB", Pane(Stuff).Room);
        Assert.Equal("2.1 MB free", Pane(Folder(Place.Card(0), string.Empty)).Room);
        var none = Places() with { Spaces = new Dictionary<string, BayPlaceSpace>() };
        Assert.Equal("Reading\u2026", Pane(Stuff, places: none).Room);
        Assert.Equal("Not read", Pane(Stuff, places: none with { SpacesUnread = new HashSet<string> { "hdd0:+OPL" } }).Room);

        // Nobody asks the room of one Loadout only reads.
        Assert.Equal(string.Empty, Pane(Folder(new Place(PlaceKind.Partition, "__net"), string.Empty).ReadOnly(Never)).Room);
    }

    // ---- The note ----

    [Fact]
    public void ALockedFolderSaysWhyBeforeAnythingElse()
    {
        var folder = Folder(Common, string.Empty, Dir("x")).LeavesOut(2);

        Assert.Equal(new FolderNote("Read only. " + Never, Locked: true), Pane(folder.ReadOnly(Never)).Note);

        // Not one that still takes files, or folders.
        Assert.False(Pane(folder.ReadOnly(Never, folders: false)).Note!.Locked);
        Assert.False(Pane(folder.ReadOnly(Never, files: false)).Note!.Locked);
        Assert.Equal("Read only.", Pane(folder.ReadOnly(string.Empty)).Note!.Text);
    }

    [Theory]
    [InlineData("hdd0:+OPL", "", 1, "1 item here doesn't show: Loadout can't use its name (it may end in a space) or its long path.")]
    [InlineData("hdd0:+OPL", "X", 2, "2 items here don't show: Loadout can't use their names (they may end in a space) or their long paths. So this folder can't be deleted here.")]
    [InlineData("mc0:/", "STUFF", 1, "1 item here doesn't show: Loadout can't use its name (it may end in a space) or its long path. So this folder can't be deleted here.")]
    public void NamesLeftOutAreCountedAndWhatTheyKeep(string root, string inner, int count, string text)
    {
        var place = Place.Of(root)!.Value.Place;

        Assert.Equal(new FolderNote(text, Warns: true), Pane(Folder(place, inner, File("a", 100)).LeavesOut(count), context: OnCard).Note);
    }

    // From 1 GB on, or what takes 10 minutes from the stick, a delete may go without a copy, so the names don't keep the folder.
    [Fact]
    public void WhereADeleteMayGoWithoutACopyTheNamesDontKeepTheFolder()
    {
        const string Kept = "can't be deleted here.";
        string Note(Place place, params BayBrowseEntry[] entries) => Pane(Folder(place, "X", entries).LeavesOut(1), context: OnCard).Note!.Text;

        Assert.EndsWith(Kept, Note(Opl, File("a", (uint)Gb - 1)), StringComparison.Ordinal);
        Assert.DoesNotContain(Kept, Note(Opl, File("a", (uint)Gb)), StringComparison.Ordinal);
        Assert.EndsWith(Kept, Note(Place.Stick, File("a", 200_000_000)), StringComparison.Ordinal);
        Assert.DoesNotContain(Kept, Note(Place.Stick, File("a", 320_000_000)), StringComparison.Ordinal);

        // A folder in it may hold more; on a card nothing does.
        Assert.DoesNotContain(Kept, Note(Opl, Dir("d")), StringComparison.Ordinal);
        Assert.EndsWith(Kept, Note(Place.Card(0), Dir("d")), StringComparison.Ordinal);

        // OPL's memory cards, and what may be a card or a save, are always copied first.
        Assert.EndsWith(Kept, Pane(Folder(Opl, "VMC", File("a.bin", (uint)Gb)).LeavesOut(1)).Note!.Text, StringComparison.Ordinal);
        Assert.EndsWith(Kept, Note(Opl, File("a", (uint)Gb), File("Mcd001.ps2")), StringComparison.Ordinal);
        Assert.EndsWith(Kept, Note(Place.Stick, File("a", 320_000_000), File("icon.sys")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("BASLUS-1")]
    [InlineData("BASLUS-1/sub")]
    public void ASaveSendsToMemoryCards(string inner)
    {
        var note = Pane(Folder(Place.Card(0), inner, File("icon.sys")), context: OnCard).Note!;

        Assert.Equal("This folder is a save. You can copy it to this PC here; to delete or restore it, use Memory cards.", note.Text);
        Assert.Equal((FolderNoteLink.MemoryCards, "Go to Memory cards", false, false), (note.Link, note.LinkText, note.Warns, note.Locked));

        // It can't be deleted anyway.
        Assert.DoesNotContain("can't be deleted here", Pane(Folder(Place.Card(0), inner, File("icon.sys")).LeavesOut(1), context: OnCard).Note!.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("OPL", OplOff, FolderNoteLink.OplSettings, "Go to OPL's settings")]
    [InlineData("BOOT", LauncherOff, FolderNoteLink.StartupMenu, "Go to Start-up menu")]
    [InlineData("STUFF", null, FolderNoteLink.None, null)]
    public void AFolderAnotherTabOwnsSendsThere(string inner, string? text, FolderNoteLink link, string? label)
    {
        var note = Pane(Folder(Place.Card(0), inner, File("BOOT.ELF")), context: OnCard).Note;

        Assert.Equal((text, link, label), (note?.Text, note?.Link ?? FolderNoteLink.None, note?.LinkText));
    }

    [Fact]
    public void ACardsTopFolderTellsWhereItsSavesShow()
    {
        var saves = Context(card1: Card1(null, ("BASLUS-1", ["icon.sys"]), ("BASLUS-2", ["icon.sys"])));
        string? Note(FilesContext context, params BayBrowseEntry[] entries) => Pane(Folder(Place.Card(0), string.Empty, entries), context: context).Note?.Text;

        var note = Pane(Folder(Place.Card(0), string.Empty, Dir("BASLUS-1"), Dir("BASLUS-2")), context: saves).Note!;
        Assert.Equal(("Each folder here is a save. Memory cards shows them with their names and icons.", FolderNoteLink.MemoryCards, "Go to Memory cards"), (note.Text, note.Link, note.LinkText));

        const string Some = "Saves show with their names and icons on Memory cards.";
        Assert.Equal(Some, Note(saves, Dir("BASLUS-1"), File("x")));
        Assert.Equal(Some, Note(OnCard, Dir("BASLUS-1"), Dir("OPL")));
        Assert.Equal(Some, Note(Context(), Dir("BASLUS-1")));
        Assert.Null(Note(OnCard, Dir("OPL"), Dir("STUFF")));
        Assert.Null(Note(saves));
    }

    [Fact]
    public void TheTwoPartitionsThatPuzzleHaveALineAtTheirTop()
    {
        var note = Pane(Folder(Opl, string.Empty)).Note!;
        Assert.Equal(("OPL's own files. Games aren't here: they're on Installed Games.", FolderNoteLink.InstalledGames, "Installed Games"), (note.Text, note.Link, note.LinkText));
        Assert.Equal(new FolderNote("Settings of OPL and other programs. Change them with care."), Pane(Folder(Common, string.Empty)).Note);
        Assert.Null(Pane(Folder(Common, "OPL")).Note);
        Assert.Null(Pane(Stuff with { Inner = "APPS/OPL" }).Note);
        Assert.Null(Pane(Folder(Media, string.Empty)).Note);
        Assert.Null(Pane(Folder(Place.Stick, string.Empty)).Note);

        // OPL's folder in __common: its games aren't the question there.
        var common = Context(Snapshot(PlusOplInfo.Replace("opl_partition=+OPL", "opl_partition=__common", StringComparison.Ordinal)));
        Assert.StartsWith("Settings of OPL", Pane(Folder(Common, string.Empty), context: common).Note!.Text, StringComparison.Ordinal);
        Assert.Null(Pane(Folder(Opl, string.Empty), context: common).Note);
    }

    // The folder opens like any other; what is done with it is the Apps page's.
    [Fact]
    public void OplsAppsFolderLeadsToTheAppsPage()
    {
        var note = Pane(Folder(Opl, "APPS", Dir("OPL"))).Note!;
        Assert.Equal(("Apps are installed and removed on the Apps page.", "Go to Apps", false), (note.Text, note.LinkText, note.Locked));
        var locked = Pane(Folder(Opl, "APPS").ReadOnly("Loadout Bay is in it.")).Note!;
        Assert.Equal(("Read only. Loadout Bay is in it.", "Go to Apps", true), (locked.Text, locked.LinkText, locked.Locked));
        Assert.Null(Pane(Folder(Opl, "APPS/OPL")).Note);
        Assert.Null(Pane(Folder(Media, "APPS")).Note);
    }

    // Windows makes them on every stick it writes to; they are nobody's to copy or delete.
    [Fact]
    public void WindowsOwnFoldersOnTheStickArentListedNorCounted()
    {
        var pane = Pane(Folder(Place.Stick, string.Empty, Dir("$RECYCLE.BIN"), Dir("System Volume Information"), Dir("APPS"), File("a.txt")));
        Assert.Equal(["APPS", "a.txt"], pane.Rows.Select(row => row.Name));
        Assert.Equal("2 items", pane.Pane.Select([], false).Footer);
        Assert.Equal("1 of 2 selected \u00B7 40 bytes", pane.Pane.Select(["$RECYCLE.BIN", "a.txt"], false).Footer);
        Assert.Equal(["$RECYCLE.BIN"], Pane(Folder(Place.Stick, "APPS", Dir("$RECYCLE.BIN"))).Rows.Select(row => row.Name));
        Assert.Equal(["System Volume Information"], Pane(Folder(Media, string.Empty, Dir("System Volume Information"))).Rows.Select(row => row.Name));
        Assert.Equal(["$Recycle.Bin"], Pane(Folder(Place.Stick, string.Empty, File("$Recycle.Bin"))).Rows.Select(row => row.Name));

        var bare = Pane(Folder(Place.Stick, string.Empty, Dir("$Recycle.Bin")));
        Assert.StartsWith("This folder is empty.", bare.Empty, StringComparison.Ordinal);

        // The footer says so, also where there is nothing else.
        Assert.Equal("Not listed: $RECYCLE.BIN and System Volume Information, which Windows keeps on the stick for itself.", pane.Pane.FooterTip);
        Assert.Equal(("0 items", "Not listed: $Recycle.Bin, which Windows keeps on the stick for itself."), (bare.Footer, bare.Pane.FooterTip));
        Assert.Null(Pane(Stuff).Pane.FooterTip);
    }

    // The glyphs, the size and the day are no words of their own to a screen reader.
    [Fact]
    public void ARowSaysWhatItsGlyphsShow()
    {
        var rows = Pane(Folder(Opl, "X", Dir("CFG"), Dir("APPS", new(BayPathClass.Never, "Kept.")), File("a.txt", 40, modified: Day), File("b.elf", 40, new(BayPathClass.Never, "Kept.")))).Rows;
        Assert.Equal(["Folder, Read only", "Folder", "40 bytes, 26 Nov 2026, 09:15", "Read only, 40 bytes"], rows.Select(row => row.Spoken));
    }

    // Of a card that can't be told from another, no row says that its file didn't finish: that is a line in its folder, but not beside
    // the bar with the same news.
    [Fact]
    public void AFindOfACardNobodyCanTellIsALineInItsFolder()
    {
        var find = Find("mc0:/STUFF/a.txt", CardNewsKind.Info, "a.txt on memory card 1 may not be whole", "Stop asking\u2026") with { Unsure = true };
        FolderKnown After(FilesFind next) => new() { Finds = [Find("mc0:/first"), next] };
        var known = After(find);
        FolderNote? Note(string inner, FolderKnown with, int leftOut = 0) => Pane(Folder(Place.Card(0), inner, File("a.txt")).LeavesOut(leftOut), context: OnCard, known: with).Note;

        var note = Note("STUFF", known)!;
        Assert.Equal(("a.txt on memory card 1 may not be whole. Detail.", FolderNoteLink.Find, "Stop asking\u2026", find), (note.Text, note.Link, note.LinkText, note.Find));
        Assert.Null(Note("STUFF", new FolderKnown { Finds = [find] }));
        Assert.Null(Note("OTHER", known)?.Find);
        Assert.Null(Note("STUFF", After(find with { Unsure = false })));
        Assert.True(Note("STUFF", known, leftOut: 1)!.Warns);
        Assert.Equal((FolderNoteLink.None, string.Empty), Note("STUFF", After(find with { News = find.News with { Link = null } })) is var plain ? (plain!.Link, plain.LinkText) : default);
    }

    // ---- The footer, and the texts of a folder without rows ----

    [Fact]
    public void TheFooterCountsAndAddsUpTheFilesSelected()
    {
        var folder = Folder(Opl, "X", File("a", 1_048_576), File("b", 1_048_576), Dir("c"), File("big", uint.MaxValue));
        string Footer(params string[] selected) => Pane(folder, selected).Footer;

        Assert.Equal(("4 items", "1 item", string.Empty), (Footer(), Pane(Folder(Opl, "X", File("a"))).Footer, Pane(Folder(Opl, "X")).Footer));
        Assert.Equal(("1 of 4 selected \u00B7 1 MB", "2 of 4 selected \u00B7 2 MB"), (Footer("a"), Footer("a", "b")));
        Assert.Equal(("2 of 4 selected", "2 of 4 selected"), (Footer("a", "c"), Footer("a", "big")));

        // A name selected before and gone since isn't counted.
        Assert.Equal("1 of 4 selected \u00B7 1 MB", Footer("a", "gone"));
    }

    [Fact]
    public void AnEmptyFolderSaysWhatCanBeDone()
    {
        var folder = Folder(Opl, "X");

        Assert.Equal("This folder is empty. Drop files from this PC here, or choose Add from this PC.", Pane(folder).Empty);
        Assert.Equal("This folder is empty.", Pane(folder.ReadOnly(Never)).Empty);
        Assert.Equal("This folder is empty.", Pane(Folder(Place.Card(0), "OPL"), context: OnCard).Empty);
        Assert.Equal("Nothing in this folder can be shown.", Pane(folder.LeavesOut(1)).Empty);
        Assert.Equal(string.Empty, Pane(Stuff).Empty);
        Assert.StartsWith("This folder is empty. Drop", Pane(folder, busy: true).Empty, StringComparison.Ordinal);
    }

    // ---- The buttons ----

    [Fact]
    public void TheToolbarHasSixButtons()
    {
        var pane = Pane(Stuff, ["a.txt"], versions: new(Stuff, "a.txt", new VersionsPlan(Stuff, Stuff.Browse.Entries[2])));

        Assert.Equal(
            ["Cop_y to this PC\u2026", "_Add from this PC", "Ne_w folder\u2026", "Re_name\u2026", "Re_store\u2026", "_Delete\u2026"], pane.Buttons.Select(button => button.Label));
        Assert.Equal(
            [FileCommand.CopyToPc, FileCommand.Add, FileCommand.NewFolder, FileCommand.Rename, FileCommand.Restore, FileCommand.Delete], pane.Buttons.Select(button => button.Command));
        Assert.All(pane.Buttons, button => Assert.Equal((true, null, true), (button.IsEnabled, button.Reason, button.Tip!.Length > 0)));
        Assert.Equal("Copies what you select to this PC. It stays on the PS2 too.", Button(pane, FileCommand.CopyToPc).Tip);
        Assert.Equal([(FileCommand.AddFiles, "_Files\u2026", true), (FileCommand.AddFolder, "A f_older\u2026", true)], pane.AddMenu.Select(item => (item.Command, item.Label, item.IsEnabled)));
    }

    [Fact]
    public void WithNothingSelectedEachSaysWhatToSelect()
    {
        Assert.Equal("Select files or folders to copy to this PC.", Why(Stuff, FileCommand.CopyToPc, []));
        Assert.Equal("Select one file or folder.", Why(Stuff, FileCommand.Rename, []));
        Assert.Equal("Select one file to restore an earlier version of it.", Why(Stuff, FileCommand.Restore, []));
        Assert.Equal("Select files or folders to delete.", Why(Stuff, FileCommand.Delete, []));
        Assert.Null(Why(Stuff, FileCommand.Add, []));
        Assert.Null(Why(Stuff, FileCommand.NewFolder, []));

        // What is gone since isn't selected.
        Assert.Equal("Select files or folders to delete.", Why(Stuff, FileCommand.Delete, ["gone"]));
    }

    [Fact]
    public void AllIsOffWhileSomethingRuns()
    {
        var pane = Pane(Stuff, ["a.txt"], busy: true);

        Assert.All(
            pane.Buttons.Concat(pane.AddMenu).Concat(pane.RowMenu).Concat(pane.AreaMenu.Take(3)), item => Assert.Equal((false, CardTexts.WaitForPage), (item.IsEnabled, item.Reason)));
        Assert.Equal(3, pane.Rows.Count);
    }

    [Fact]
    public void CopyingTakesAnythingButOnlyFilesOf4Gb()
    {
        var folder = Folder(Opl, "X", File("big", uint.MaxValue), File("more", uint.MaxValue), File("a"), Dir("d"), File("never", verdict: new(BayPathClass.Never, Never)));

        Assert.Equal("Loadout copies only files under 4 GB.", Why(folder, FileCommand.CopyToPc, ["big"]));
        Assert.Equal("Loadout copies only files under 4 GB.", Why(folder, FileCommand.CopyToPc, ["big", "more"]));
        Assert.Null(Why(folder, FileCommand.CopyToPc, ["big", "a"]));
        Assert.Null(Why(folder, FileCommand.CopyToPc, ["d"]));
        Assert.Null(Why(folder.ReadOnly(Never), FileCommand.CopyToPc, ["never"]));
    }

    [Fact]
    public void AddingIsOffWhereLoadoutBayNeverMakesAnything()
    {
        Assert.Equal(Never, Why(Stuff.ReadOnly(Never), FileCommand.Add, []));
        Assert.Equal("Files can't be added here.", Why(Stuff.ReadOnly(string.Empty), FileCommand.Add, []));
        Assert.Equal(Never, Why(Stuff.ReadOnly(Never), FileCommand.NewFolder, []));

        // Files alone, or folders alone.
        Assert.Equal([Never, null], Pane(Stuff.ReadOnly(Never, folders: false)).AddMenu.Select(item => item.Reason));
        Assert.Equal([null, Never], Pane(Stuff.ReadOnly(Never, files: false)).AddMenu.Select(item => item.Reason));
        Assert.Null(Why(Stuff.ReadOnly(Never, folders: false), FileCommand.Add, []));
        Assert.Null(Why(Stuff.ReadOnly(Never, files: false), FileCommand.Add, []));
        Assert.Null(Why(Stuff.ReadOnly(Never, folders: false), FileCommand.NewFolder, []));
    }

    // Only copied to this PC: a save, and the folders other tabs own.
    [Theory]
    [InlineData("BASLUS-1", AddOff, SaveOff)]
    [InlineData("BASLUS-1/sub", AddOff, SaveOff)]
    [InlineData("OPL", OplOff, OplOff)]
    [InlineData("BOOT", LauncherOff, LauncherOff)]
    [InlineData("STUFF", null, null)]
    public void InACardsSaveOrAnotherTabsFolderOnlyCopyingIsOn(string inner, string? add, string? change)
    {
        var folder = Folder(Place.Card(0), inner, File("BOOT.ELF"), File("icon.sys"));
        folder = inner == "STUFF" ? Folder(Place.Card(0), inner, File("BOOT.ELF")) : folder;

        Assert.Null(Why(folder, FileCommand.CopyToPc, ["BOOT.ELF"], OnCard));
        Assert.Equal(add, Why(folder, FileCommand.Add, ["BOOT.ELF"], OnCard));
        Assert.Equal(add, Why(folder, FileCommand.NewFolder, ["BOOT.ELF"], OnCard));
        Assert.Equal(change, Why(folder, FileCommand.Rename, ["BOOT.ELF"], OnCard));
        Assert.Equal(change, Why(folder, FileCommand.Delete, ["BOOT.ELF"], OnCard));
        Assert.All(Pane(folder, context: OnCard).AddMenu, item => Assert.Equal(add, item.Reason));
    }

    [Theory]
    [InlineData("BASLUS-1", SaveOff)]
    [InlineData("OPL", OplOff)]
    [InlineData("BOOT", LauncherOff)]
    [InlineData("STUFF", null)]
    [InlineData("file", null)]
    public void AtACardsTopTheyCantBeDeletedAndNoFolderRenamed(string name, string? delete)
    {
        var folder = Folder(Place.Card(0), string.Empty, Dir("BASLUS-1"), Dir("OPL"), Dir("BOOT"), Dir("STUFF"), File("file"));

        Assert.Equal(delete, Why(folder, FileCommand.Delete, [name], OnCard));
        var rename = name switch
        {
            "file" => null,
            "BASLUS-1" => "This folder is a save, which keeps its name. Back it up, copy it or delete it on the Memory cards tab.",
            _ => "A memory card can't rename a folder.",
        };
        Assert.Equal(rename, Why(folder, FileCommand.Rename, [name], OnCard));
        Assert.Null(Why(folder, FileCommand.CopyToPc, [name], OnCard));
        Assert.Null(Why(folder, FileCommand.NewFolder, [name], OnCard));
    }

    // A selection goes by a name's very bytes: the hard disk has both.
    [Fact]
    public void ANameOfAnotherCaseIsAnotherFile()
    {
        var folder = Folder(Opl, "X", File("a", 10), File("A", 20));

        Assert.Equal("1 of 2 selected \u00B7 20 bytes", Pane(folder, ["A"]).Footer);
    }

    // Deeper in a card whose top folder the page's read doesn't know, that folder's listing tells.
    [Fact]
    public void AFolderOfACardThatWasntReadIsJudgedByItsTopFoldersListing()
    {
        var folder = Folder(Place.Card(0), "BASLUS-9/sub", File("x"));
        var top = Folder(Place.Card(0), "BASLUS-9", File("icon.sys"), Dir("sub")).Browse;

        Assert.True(FolderPane.NeedsTop(folder, OnCard));
        Assert.False(FolderPane.NeedsTop(folder with { Inner = "BASLUS-1/sub" }, OnCard));
        Assert.False(FolderPane.NeedsTop(folder with { Inner = "BASLUS-9" }, OnCard));
        Assert.False(FolderPane.NeedsTop(Folder(Opl, "a/b"), OnCard));
        var known = new FolderKnown { Top = top };
        Assert.Equal(SaveOff, Why(folder, FileCommand.Delete, ["x"], OnCard, known));
        Assert.Equal(SaveOff, Why(folder, FileCommand.Rename, ["x"], OnCard, known));
        Assert.Equal(AddOff, Why(folder, FileCommand.Add, [], OnCard, known));
        Assert.Equal(AddOff, Why(folder, FileCommand.NewFolder, [], OnCard, known));
        Assert.Equal(FolderNoteLink.MemoryCards, Pane(folder, context: OnCard, known: known).Note!.Link);
    }

    [Fact]
    public void RenamingTakesExactlyOneThatMayBeRenamed()
    {
        var folder = Folder(Opl, "X", File("a"), File("b"), Dir("d"), File("never", verdict: new(BayPathClass.Never, Never)), File("silent", verdict: new(BayPathClass.Never, string.Empty)));

        Assert.Null(Why(folder, FileCommand.Rename, ["a"]));
        Assert.Null(Why(folder, FileCommand.Rename, ["d"]));
        Assert.Equal("Select one file or folder.", Why(folder, FileCommand.Rename, ["a", "b"]));
        Assert.Equal(Never, Why(folder, FileCommand.Rename, ["never"]));
        Assert.Equal("silent can't be renamed.", Why(folder, FileCommand.Rename, ["silent"]));
    }

    [Fact]
    public void AMongSeveralOnlyCopyingWorksForWhatNeverChanges()
    {
        var folder = Folder(Opl, "X", File("a"), File("b"), File("never", verdict: new(BayPathClass.Never, Never)), File("asks", verdict: new(BayPathClass.Confirm, Asks)));

        Assert.Equal("never can't be deleted: " + Never, Why(folder, FileCommand.Delete, ["a", "never", "b"]));
        Assert.Equal(Never, Why(folder, FileCommand.Delete, ["never"]));
        Assert.Null(Why(folder, FileCommand.CopyToPc, ["a", "never", "b"]));
        Assert.Null(Why(folder, FileCommand.Delete, ["a", "asks"]));
        var card = Folder(Place.Card(0), string.Empty, Dir("STUFF"), Dir("BASLUS-1"));
        Assert.Equal("BASLUS-1 can't be deleted: " + SaveOff, Why(card, FileCommand.Delete, ["STUFF", "BASLUS-1"], OnCard));
    }

    // The last way to start Loadout Bay stays, also where only two of them together would take it.
    [Fact]
    public void TheLastWayToStartLoadoutBayStays()
    {
        const string Cnf = "hdd0:__sysconf/FMCB/FREEHDB.CNF";
        var context = Context(Snapshot(LaunchersInfo("1", "fmcb|" + Cnf), FileOf(Cnf, MenuText("Loadout Bay|hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf"))) with { Apps = [BayInApps()] });
        var apps = Folder(Opl, "APPS", Dir("Loadout-Bay"), Dir("other"));

        Assert.Equal(LastWay, Why(apps, FileCommand.Delete, ["Loadout-Bay"], context));
        Assert.Equal(LastWay, Why(apps, FileCommand.Delete, ["other", "Loadout-Bay"], context));
        Assert.Equal(LastWay, Why(apps, FileCommand.Rename, ["Loadout-Bay"], context));
        Assert.Null(Why(apps, FileCommand.Delete, ["other"], context));
    }

    [Fact]
    public void WhatARenameCutShortHoldsStaysAsItIs()
    {
        var folder = Folder(Place.Stick, string.Empty, File("a"), File("b"));
        var known = new FolderKnown { Held = new Dictionary<string, string> { ["a"] = "Renaming a to c didn't finish." } };
        var versions = new KnownVersions(folder, "a", new VersionsPlan(folder, folder.Browse.Entries[0]));

        Assert.Equal("Renaming a to c didn't finish.", Why(folder, FileCommand.Rename, ["a"], known: known));
        Assert.Equal("Renaming a to c didn't finish.", Why(folder, FileCommand.Delete, ["a", "b"], known: known));
        Assert.Equal("Renaming a to c didn't finish.", Why(folder, FileCommand.Restore, ["a"], known: known, versions: versions));
        Assert.Null(Why(folder, FileCommand.CopyToPc, ["a"], known: known));
        Assert.Null(Why(folder, FileCommand.Delete, ["b"], known: known));
    }

    [Fact]
    public void RestoringNeedsOneFileWithAnEarlierVersion()
    {
        var file = Stuff.Browse.Entries[0];
        string? Restore(KnownVersions? versions, params string[] selected) => Why(Stuff, FileCommand.Restore, selected, versions: versions);

        Assert.Null(Restore(new(Stuff, "b.elf", new VersionsPlan(Stuff, file)), "b.elf"));
        Assert.Equal("No earlier version of this file is kept.", Restore(new(Stuff, "b.elf", null), "b.elf"));
        Assert.Equal("Why not.", Restore(new(Stuff, "b.elf", new VersionsPlan(Stuff, file) { Off = "Why not." }), "b.elf"));
        Assert.Equal("Loadout is still looking for earlier versions of it.", Restore(null, "b.elf"));
        Assert.Equal("Loadout is still looking for earlier versions of it.", Restore(new(Stuff, "a.txt", null), "b.elf"));
        Assert.Equal("Select one file to restore an earlier version of it.", Restore(new(Stuff, "b.elf", new VersionsPlan(Stuff, file)), "b.elf", "a.txt"));
        Assert.Equal("Select one file to restore an earlier version of it.", Restore(null, "CFG"));
    }

    // ---- The menus ----

    [Fact]
    public void ARowsMenuIsTheToolbarsWithOpenForAFolder()
    {
        var item = Pane(Stuff, ["CFG"]).RowMenu;
        Assert.Equal(["_Open", "Cop_y to this PC\u2026", "Re_name\u2026", "_Delete\u2026", "Copy PS2 _path"], item.Select(each => each.Label));
        Assert.All(item, each => Assert.True(each.IsEnabled));
        Assert.Equal([FileCommand.CopyToPc, FileCommand.Rename, FileCommand.Delete, FileCommand.CopyPath], Pane(Stuff, ["a.txt"]).RowMenu.Select(each => each.Command));
        Assert.Equal([FileCommand.CopyToPc, FileCommand.Rename, FileCommand.Delete], Pane(Stuff, ["CFG", "a.txt"]).RowMenu.Select(each => each.Command));
        Assert.Equal("Select one file or folder.", Pane(Stuff, ["CFG", "a.txt"]).RowMenu[1].Reason);
        Assert.Empty(Pane(Stuff).RowMenu);
    }

    [Fact]
    public void AFileWithEarlierVersionsHasThemInItsMenu()
    {
        IReadOnlyList<FileCommandState> Menu(VersionsPlan? plan) => Pane(Stuff, ["b.elf"], versions: new(Stuff, "b.elf", plan)).RowMenu;
        var file = Stuff.Browse.Entries[0];

        Assert.Equal(["Cop_y to this PC\u2026", "Re_name\u2026", "Restore earlier _version\u2026", "_Delete\u2026", "Copy PS2 _path", "Add to the start-_up menu\u2026"], Menu(new VersionsPlan(Stuff, file)).Select(each => each.Label));
        Assert.Equal((false, "Why not."), Menu(new VersionsPlan(Stuff, file) { Off = "Why not." }).Single(each => each.Command == FileCommand.Restore) is var off ? (off.IsEnabled, off.Reason) : default);
        Assert.DoesNotContain(Menu(null), each => each.Command == FileCommand.Restore);
    }

    [Fact]
    public void TheEmptyAreasMenuAddsMakesAFolderAndSorts()
    {
        var menu = Pane(Folder(Opl, "X"), known: new FolderKnown { Sort = new(FileColumn.Size, false) }).AreaMenu;

        Assert.Equal(["Add _files from this PC\u2026", "Add a f_older from this PC\u2026", "Ne_w folder\u2026", "Sort by _name", "Sort by _size \u00B7 Smallest first", "Sort by _changed"], menu.Select(each => each.Label));
        Assert.Equal([false, false, false, true, false, false], menu.Select(each => each.StartsGroup));
        Assert.Equal([false, false, false, false, true, false], menu.Select(each => each.Checked));
        Assert.All(menu, each => Assert.True(each.IsEnabled));

        // Nothing to sort by where the stick tells no dates; the reasons stand at each item.
        Assert.DoesNotContain(Pane(Folder(Place.Stick, string.Empty)).AreaMenu, each => each.Command == FileCommand.SortByChanged);
        Assert.Equal([Never, Never, Never, null, null, null], Pane(Folder(Opl, "X").ReadOnly(Never)).AreaMenu.Select(each => each.Reason));
        Assert.All(Pane(Stuff, busy: true).AreaMenu.Skip(3), each => Assert.True(each.IsEnabled));
    }

    // ---- Keys, and what is selected after a job ----

    [Fact]
    public void AFileOpenedSaysToCopyItFirst() => Assert.Equal("To open Pok\u00E9, copy it to this PC first.", FolderPane.OpenFile(Pane(Folder(Opl, "X", File("Pok\u00C3\u00A9"))).Rows[0]));

    [Theory]
    [InlineData("b", "a,c,d,e", "c")]
    [InlineData("b,c", "a,d,e", "d")]
    [InlineData("e", "a,b,c,d", "d")]
    [InlineData("d,e", "a,b,c", "c")]
    [InlineData("b,d", "a,c,e", "e")]
    [InlineData("a,b,c,d,e", "", null)]
    [InlineData("b", "a,b,c,d,e", "b")]
    [InlineData("b,c", "a,c,d,e", "c")]
    [InlineData("", "a,b", null)]
    public void AfterAJobTheNextRowIsSelected(string selected, string now, string? then)
    {
        IReadOnlyList<FolderRow> Rows(string names) => Pane(Folder(Opl, "X", [.. names.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(name => File(name))])).Rows;

        Assert.Equal(then, FolderPane.SelectAfter(Rows("a,b,c,d,e"), selected.Split(',', StringSplitOptions.RemoveEmptyEntries), Rows(now), null));
    }

    [Fact]
    public void WhatTheJobNamesIsSelectedWhereItIsThere()
    {
        var rows = Pane(Stuff).Rows;
        FilesResult Named(string? name) => new(new CardNews(CardNewsKind.Ok, "x", string.Empty)) { Select = name };

        Assert.Equal("b.elf", FolderPane.SelectAfter(rows, ["a.txt"], rows, Named("b.elf")));
        Assert.Equal("a.txt", FolderPane.SelectAfter(rows, ["a.txt"], rows, Named("gone")));
        Assert.Equal("a.txt", FolderPane.SelectAfter(rows, ["a.txt"], rows, Named(null)));
    }

    // ---- The ways out: a path, and the start-up menu ----

    [Fact]
    public void OneSelectedHasItsPathAndAProgramTheMenu()
    {
        FileCommandState? Item(FolderRead folder, FileCommand command, Func<string, string?>? off = null, FilesContext? context = null, bool busy = false, params string[] selected) =>
            FolderPane.Of(folder, Places(), context ?? Context(), FolderKnown.Nothing with { MenuOff = off ?? (_ => null) }).Select(selected, busy).RowMenu.SingleOrDefault(item => item.Command == command);

        var apps = Folder(Opl, "APPS/x", File("BOOT.ELF"), File("read me.txt"), Dir("CFG"), File("a[1].elf"));
        var path = Item(apps, FileCommand.CopyPath, selected: "BOOT.ELF")!;
        Assert.Equal(("Copy PS2 _path", true, true), (path.Label, path.IsEnabled, path.StartsGroup));
        Assert.True(Item(apps, FileCommand.CopyPath, selected: "CFG")!.IsEnabled);
        Assert.Equal("This name has characters the PS2's launchers can't use.", Item(apps, FileCommand.CopyPath, selected: "a[1].elf")!.Reason);
        Assert.Null(Item(apps, FileCommand.CopyPath, selected: ["BOOT.ELF", "CFG"]));

        string? asked = null;
        var add = Item(apps, FileCommand.AddToMenu, wire => (asked = wire) is null ? null : "The menu is full.", selected: "BOOT.ELF")!;
        Assert.Equal(("Add to the start-_up menu\u2026", "The menu is full.", "hdd0:+OPL/APPS/x/BOOT.ELF"), (add.Label, add.Reason, asked));
        Assert.True(Item(apps, FileCommand.AddToMenu, selected: "BOOT.ELF")!.IsEnabled);
        Assert.Equal("This name has characters the PS2's launchers can't use.", Item(apps, FileCommand.AddToMenu, selected: "a[1].elf")!.Reason);
        Assert.Null(Item(apps, FileCommand.AddToMenu, selected: "read me.txt"));
        Assert.Null(Item(apps, FileCommand.AddToMenu, selected: "CFG"));
        Assert.Equal((CardTexts.WaitForPage, CardTexts.WaitForPage), (Item(apps, FileCommand.CopyPath, busy: true, selected: "BOOT.ELF")!.Reason, Item(apps, FileCommand.AddToMenu, busy: true, selected: "BOOT.ELF")!.Reason));

        // A file in a save isn't a program of its own.
        var save = Folder(Place.Card(0), "BASLUS-1", File("icon.sys"), File("GAME.ELF"));
        Assert.Equal("This file is part of a save.", Item(save, FileCommand.AddToMenu, context: OnCard, selected: "GAME.ELF")!.Reason);
        Assert.True(Item(save, FileCommand.CopyPath, context: OnCard, selected: "GAME.ELF")!.IsEnabled);
    }

    // ---- Drops ----

    // Windows brings no drop to a Loadout that runs as administrator: nothing promises one, and the footer says what to use.
    [Fact]
    public void AnAdministratorIsToldToAddFiles()
    {
        const string use = "Use Add from this PC: Windows doesn't let files be dropped into Loadout while it runs as administrator.";
        var known = FolderKnown.Nothing with { Administrator = true };
        var (empty, one) = (Folder(Place.Stick, string.Empty), Folder(Place.Stick, string.Empty, File("a.txt")));
        string Footer(FolderRead folder, FolderKnown by, params string[] selected) => FolderPane.Of(folder, Places(), Context(), by).Select(selected, busy: false).Footer;

        Assert.Equal("This folder is empty. " + use, FolderPane.Of(empty, Places(), Context(), known).Empty);
        Assert.Equal(string.Empty, Footer(empty, known));
        Assert.Equal("1 item. " + use, Footer(one, known));
        Assert.Equal("1 item", Footer(one, FolderKnown.Nothing));
        Assert.StartsWith("1 of 1 selected", Footer(one, known, "a.txt"), StringComparison.Ordinal);
        Assert.Equal("1 item", Footer(one.ReadOnly("Kept."), known));
    }

    private static DropAnswer Over(FolderRead folder, string? row = null, PcDrag dragged = PcDrag.Files, bool busy = false, FilesContext? context = null) =>
        FolderPane.Of(folder, Places(), context ?? OnCard).Drop(row, dragged, busy);

    private static DropAnswer OverPlace(string key, PlacesRead? places = null, PcDrag dragged = PcDrag.Files, bool busy = false) =>
        FolderPane.Drop(PlacesPane.Rows(places ?? Places(), Context(), true).Single(row => row.Key == key), places ?? Places(), Context(), dragged, busy);

    [Fact]
    public void ADropSaysWhereItGoes()
    {
        Assert.Equal(new DropAnswer(true, "Copy to APPS"), Over(Stuff));
        Assert.Equal(new DropAnswer(true, "Copy to CFG"), Over(Stuff, "CFG"));

        // Onto a file it goes into the folder shown.
        Assert.Equal(new DropAnswer(true, "Copy to APPS"), Over(Stuff, "a.txt"));
        Assert.Equal(new DropAnswer(true, "Copy to the USB stick"), Over(Folder(Place.Stick, string.Empty)));
        Assert.Equal(new DropAnswer(true, "Copy to memory card 1"), Over(Folder(Place.Card(0), string.Empty)));
        Assert.Equal(new DropAnswer(true, "Copy to STUFF"), Over(Folder(Place.Card(0), string.Empty, Dir("STUFF")), "STUFF", PcDrag.Folders));
    }

    [Theory]
    [InlineData(PcDrag.Files, true, false, false)]
    [InlineData(PcDrag.Files, false, true, true)]
    [InlineData(PcDrag.Folders, true, false, true)]
    [InlineData(PcDrag.Folders, false, true, false)]
    [InlineData(PcDrag.Files | PcDrag.Folders, true, false, true)]
    [InlineData(PcDrag.Files | PcDrag.Folders, true, true, false)]
    public void ALockedFolderTakesNoDropOfWhatItNeverHas(PcDrag dragged, bool files, bool folders, bool takes)
    {
        var folder = Stuff.ReadOnly(Never, files, folders);

        Assert.Equal(takes ? new DropAnswer(true, "Copy to APPS") : new DropAnswer(false, "Can't copy here: " + Never), Over(folder, dragged: dragged));
    }

    [Fact]
    public void ASaveOrAnotherTabsFolderTakesNoDrop()
    {
        var top = Folder(Place.Card(0), string.Empty, Dir("BASLUS-1"), Dir("OPL"));

        Assert.Equal(new DropAnswer(false, "Can't copy here: " + AddOff), Over(top, "BASLUS-1"));
        Assert.Equal(new DropAnswer(false, "Can't copy here: " + OplOff), Over(top, "OPL"));
        Assert.Equal(new DropAnswer(false, "Can't copy here: " + AddOff), Over(Folder(Place.Card(0), "BASLUS-1", File("icon.sys"))));
        Assert.Equal(new DropAnswer(false, "Can't copy here: " + AddOff), Over(Folder(Place.Card(0), "BASLUS-1/sub", Dir("in")), "in"));
        Assert.True(Over(Folder(Opl, "X", Dir("d", new(BayPathClass.Confirm, Asks))), "d").Takes);
    }

    [Fact]
    public void WhileSomethingRunsOrWithoutFilesNothingIsTaken()
    {
        Assert.Equal(new DropAnswer(false, CardTexts.WaitForPage), Over(Stuff, busy: true));
        Assert.Equal(new DropAnswer(false, CardTexts.WaitForPage), OverPlace("mass0:/", busy: true));
        Assert.Equal(new DropAnswer(false, "Can't copy here: only files and folders can be copied to the PS2."), Over(Stuff, dragged: PcDrag.Other));
        Assert.Equal(new DropAnswer(false, "Can't copy here: only files and folders can be copied to the PS2."), OverPlace("mass0:/", dragged: PcDrag.Other));
    }

    [Theory]
    [InlineData("mass0:/", "Copy to the USB stick", true)]
    [InlineData("mc0:/", "Copy to memory card 1", true)]
    [InlineData("mc1:/", "Can't copy here: no formatted PS2 memory card is in slot 2.", false)]
    [InlineData("hdd0:+MEDIA", "Copy to +MEDIA", true)]
    [InlineData("hdd0:+DATA", "Can't copy here: It isn't set up for PS2 files.", false)]
    [InlineData("hdd0:__net", "Can't copy here: Loadout only reads this partition.", false)]
    [InlineData("own", "Can't copy here: Loadout only reads these partitions.", false)]
    [InlineData("games", "Can't copy here: drop files onto a partition, a memory card or the USB stick.", false)]
    public void APlaceTakesADropOrSaysWhyNot(string key, string line, bool takes) => Assert.Equal(new DropAnswer(takes, line), OverPlace(key));

    [Fact]
    public void AnEmptyPortAndAnEmptyDiskTakeNone()
    {
        Assert.Equal(new DropAnswer(false, "Can't copy here: no USB stick is in the PS2."), OverPlace("mass0:/", Places() with { StickIn = false }));
        Assert.Equal(new DropAnswer(false, "Can't copy here: drop files onto a partition, a memory card or the USB stick."), OverPlace("disk", Places(noDisk: true)));
        var jail = Places(Disk(Part("+OPL"), Part("+MEDIA", false, false)) with { ApaJail = true });
        Assert.Equal(
            new DropAnswer(false, "Can't copy here: This hard disk is shared with a PC's partitions, as PSBBN sets it up, so Loadout changes files only in OPL's partition."),
            OverPlace("hdd0:+MEDIA", jail));
    }

    // ---- What reading a folder came to ----

    [Fact]
    public void AFolderThatMovedOrCameFromAnotherStickSaysSo()
    {
        Assert.Null(FilesTexts.FolderNews(Stuff));
        Assert.Equal(new CardNews(CardNewsKind.Warn, "That folder isn't on the PS2 any more", "Loadout opened the nearest folder that is."), FilesTexts.FolderNews(Stuff with { Moved = true }));
        Assert.Equal(
            new CardNews(CardNewsKind.Warn, "The USB stick in the PS2 changed since Loadout read it", "Loadout read it again and changed nothing. Check the files and try again."),
            FilesTexts.FolderNews(Folder(Place.Stick, string.Empty) with { Swapped = true, Moved = true }));
    }

    [Theory]
    [InlineData("mass0:/", BayWire.StatusNoDevice, CardNewsKind.Error, "The USB stick isn't in the PS2 any more", "Put it back, then Connect again.")]
    [InlineData("mc0:/", BayWire.StatusNoDevice, CardNewsKind.Error, "Memory card 1 isn't in the PS2 any more", "Put it back, then Connect again.")]
    [InlineData("hdd0:+OPL", BayWire.StatusNoDevice, CardNewsKind.Error, "Loadout Bay couldn't read what's in CFG", "It failed.")]
    [InlineData("hdd0:+OPL", BayWire.StatusBusy, CardNewsKind.Warn, "Loadout Bay is installing a game", "The PS2's files can be shown when it's done.")]
    [InlineData("hdd0:+OPL", BayWire.StatusChangeHeld, CardNewsKind.Warn, "This has to wait", "It failed.")]
    [InlineData("hdd0:+OPL", BayWire.StatusIo, CardNewsKind.Error, "Loadout Bay couldn't read what's in CFG", "It failed.")]
    public void AFolderThatCantBeReadSaysWhy(string root, int status, CardNewsKind kind, string headline, string detail)
    {
        var news = FilesTexts.FolderNotRead(Place.Of(root)!.Value.Place, "APPS/CFG", new LoadoutBayException("It failed", status));

        Assert.Equal((kind, headline, detail), (news.Kind, news.Headline, news.Detail));
    }

    [Fact]
    public void AStickSwappedWhileItIsReadTwiceSaysSo()
    {
        var news = FilesTexts.FolderNotRead(Place.Stick, string.Empty, new BayStickSwappedException("x", BayWire.StatusStale));

        Assert.Equal((CardNewsKind.Warn, "The USB stick in the PS2 changed while Loadout read it", "Nothing was changed. Connect again to see what's there."), (news.Kind, news.Headline, news.Detail));
    }

    // ---- What the records on this PC say ----

    [Fact]
    public async Task TheRecordsTellTheUnfinishedCopiesAndWhatARenameHolds()
    {
        using var rig = new PutRightRig();
        rig.Set("mass0:/a.elf", [1]);
        rig.Set("mass0:/b.elf.part", [1, 2]);
        rig.Set("mass0:/c.elf", [1]);
        rig.Rig.Records.Open(Record("mass0:/a.elf", "mass0:/z.elf", FilesChange.Rename) with { ConsoleKey = rig.Key });
        rig.Rig.Records.Open(Record("mass0:/b.elf", change: FilesChange.Write) with { ConsoleKey = rig.Key });
        var folder = await rig.Rig.ReadAsync(Place.Stick);

        var known = FolderKnown.Read(folder, rig.Context, rig.Rig.Copies);

        Assert.Equal(["a.elf"], known.Held.Keys);
        Assert.StartsWith("Renaming a.elf to z.elf didn't finish", known.Held["a.elf"], StringComparison.Ordinal);
        Assert.True(known.Unfinished.Has("b.elf.part", 2));
        Assert.Empty(FolderKnown.Read(folder with { Mark = PlaceMark.Of(CopyRig.AnotherStick) }, rig.Context, rig.Rig.Copies).Held);
    }
}
