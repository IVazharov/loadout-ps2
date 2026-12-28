using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>What a row says in Changed in place of a date.</summary>
public enum FileRowState
{
    None,

    /// <summary>A <c>.part</c> a copy of Loadout's left (<see cref="UnfinishedParts"/>): the row is muted.</summary>
    Unfinished,

    /// <summary>A change to it was cut short and isn't answered (<see cref="FilesPutRights"/>): AppWarn.</summary>
    DidntFinish,
}

/// <summary>A file or folder of the list: <paramref name="Shown"/> is what a person reads of its name.</summary>
public sealed record FolderRow(BayBrowseEntry Entry, string Shown, string Size, string Changed, string? Tip)
{
    /// <summary>The name a selection goes by, as <see cref="BayBrowseEntry.Name"/> has it.</summary>
    public string Name => Entry.Name;

    public bool IsFolder => Entry.IsFolder;

    /// <summary>True for one Loadout Bay never lets change: a lock before its name.</summary>
    public bool Locked => Entry.Verdict.Class == BayPathClass.Never;

    public FileRowState State { get; init; }

    /// <summary>What a screen reader says after the name: what the row's glyphs, size and day show.</summary>
    public string Spoken => string.Join(", ", new[] { IsFolder ? "Folder" : string.Empty, Locked ? FilesTexts.ReadOnly : string.Empty, Size, Changed }.Where(part => part.Length > 0));
}

/// <summary>A part of the path above the list: its name, and the folder it opens (<see cref="Place.PathOf"/>); the last is the one shown.</summary>
public sealed record FolderCrumb(string Label, string Inner, bool IsLast);

/// <summary>Where the link of a folder's note goes.</summary>
public enum FolderNoteLink
{
    None,
    MemoryCards,
    OplSettings,
    StartupMenu,
    InstalledGames,
    Apps,

    /// <summary>What a change of OPL's partition left to do (<see cref="OplPane.Finish"/>), off with <see cref="FolderNote.LinkOff"/>.</summary>
    FinishOpl,

    /// <summary>What <see cref="FolderNote.Find"/> offers: the first of its buttons (<see cref="FindsBar.ButtonsOf"/>).</summary>
    Find,
}

/// <summary>
/// The one line under the path, muted, or AppWarn with <paramref name="Warns"/>, with a lock before it with <paramref name="Locked"/>.
/// </summary>
public sealed record FolderNote(string Text, bool Warns = false, bool Locked = false)
{
    public FolderNoteLink Link { get; init; }

    /// <summary>The link's text; empty for none.</summary>
    public string LinkText { get; init; } = string.Empty;

    /// <summary>The link's tooltip while it is on, and why it is off; null for none.</summary>
    public string? LinkTip { get; init; }

    public string? LinkOff { get; init; }

    public FilesFind? Find { get; init; }
}

/// <summary>What the list shows a folder by that isn't in its listing.</summary>
public sealed record FolderKnown
{
    /// <summary>Of a folder before anything of it is known.</summary>
    public static FolderKnown Nothing { get; } = new();

    /// <summary>The session's sort, the same in every folder.</summary>
    public FolderSort Sort { get; init; } = FolderSort.First;

    /// <summary>The finds of the PS2 shown (<see cref="FilesPutRights.FindsOf"/>).</summary>
    public IReadOnlyList<FilesFind> Finds { get; init; } = [];

    /// <summary>The <c>.part</c> files there that are unfinished copies of Loadout's.</summary>
    public UnfinishedParts Unfinished { get; init; } = UnfinishedParts.None;

    /// <summary>Why nothing changes an item a rename cut short on the USB stick holds (<see cref="PcCopies.HeldBy"/>), by its name.</summary>
    public IReadOnlyDictionary<string, string> Held { get; init; } = new Dictionary<string, string>();

    /// <summary>In a memory card's folder that is not at its top, the listing of the top folder it is in, where <see cref="FolderPane.NeedsTop"/> asks for it.</summary>
    public BayBrowse? Top { get; init; }

    /// <summary>True while Loadout runs as administrator, when Windows brings it no drops.</summary>
    public bool Administrator { get; init; }

    public TransferTime Time { get; init; } = new();

    /// <summary>Why a program at a path on the PS2 can't be added to the start-up menu shown; null where it can.</summary>
    public Func<string, string?> MenuOff { get; init; } = _ => null;

    /// <summary>What only the page knows of why a change of OPL's partition waits.</summary>
    public OplHeld Opl { get; init; }

    /// <summary>
    /// Why nothing is written into the folder, whatever it holds: it isn't known which partition OPL uses (<see cref="OplPane.NoWrites"/>); null where
    /// something may be. The pane finds it itself.
    /// </summary>
    internal string? NoWrites { get; init; }

    /// <summary>
    /// What this PC's records say of a folder: its <see cref="Unfinished"/> and <see cref="Held"/>. Reads the records: not for the
    /// window's thread. Throws <see cref="PcCopyException"/> when they can't be read.
    /// </summary>
    public static FolderKnown Read(FolderRead folder, FilesContext context, PcCopies copies)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(copies);
        var key = context.Setup.Info.ConsoleKey;
        var held = new Dictionary<string, string>();
        var renames = copies.RenamesCut(key, folder.Mark);
        foreach (var entry in renames.Count == 0 ? [] : folder.Browse.Entries)
        {
            // A damaged disk may list a name twice.
            if (PcCopies.Holding(renames, [.. DeleteFiles.PathsOf(folder, entry)]) is { } rename)
            {
                held.TryAdd(entry.Name, FilesTexts.HeldByRename(rename));
            }
        }

        return new FolderKnown { Unfinished = copies.Unfinished(folder.Place, key, folder.Mark), Held = held };
    }
}

/// <summary>What the footer says while something is dragged over a target: AppAccent where it <paramref name="Takes"/> it, else AppWarn.</summary>
public sealed record DropAnswer(bool Takes, string Line);

/// <summary>
/// What the Files tab shows at the right of the places: a folder of the PS2, or why none (<see cref="Without"/>). It is made once for each
/// read, sort and change of what is known; a selection makes only its <see cref="FolderActions"/> (<see cref="Select"/>).
/// </summary>
public sealed class FolderPane
{
    private readonly FolderRead? _folder;
    private readonly NoFolder? _none;
    private readonly FilesContext? _context;
    private readonly FolderKnown _known = FolderKnown.Nothing;
    private readonly (string? Files, string? Folders) _addOff;
    private readonly string? _newFolderOff;

    // Where each name is in the listing. A damaged disk may list one twice: the first counts.
    private readonly Dictionary<string, int> _at = new(StringComparer.Ordinal);

    private FolderPane(NoFolder none, PlacesRead? places)
    {
        _none = none;
        Card = none.Card;
        Empty = none.Text;
        if (none.Place is { } place)
        {
            Crumbs = Path(place, none.Inner);
            Room = places?.Spaces.ContainsKey(place.Root) == true && none.Card is null ? PlacesPane.Room(place, places) : string.Empty;
        }
    }

    private FolderPane(FolderRead folder, PlacesRead places, FilesContext context, FolderKnown known)
    {
        known = known with { NoWrites = OplPane.NoWrites(folder.Place, places, context) };
        (_folder, _context, _known, _addOff) = (folder, context, known, AddOff(folder, context, known));
        _newFolderOff = known.NoWrites ?? NotAdded(folder, context, known) ?? RenameFiles.NewFolder(folder, context).Off;
        for (var i = 0; i < folder.Browse.Entries.Count; i++)
        {
            if (!IsWindows(folder, folder.Browse.Entries[i]))
            {
                _at.TryAdd(folder.Browse.Entries[i].Name, i);
            }
        }

        List<string> windows = [.. folder.Browse.Entries.Where(entry => IsWindows(folder, entry)).Select(entry => entry.Name)];
        FooterTip = windows.Count == 0 ? null : FilesTexts.WindowsFolders(windows);

        var finds = FindsIn(folder, places, known);
        var marks = Marks(folder, finds);
        var stick = folder.Place == Place.Stick;
        Sort = known.Sort.In(folder.Place);
        Rows = Sorted(folder.Browse.Entries.Where(entry => !IsWindows(folder, entry)).Select(entry => Row(folder, entry, known, marks)), Sort);
        Crumbs = Path(folder.Place, folder.Inner);
        Room = folder.Browse.NewFile.Class == BayPathClass.Never && !places.Spaces.ContainsKey(folder.Place.Root) ? string.Empty : PlacesPane.Room(folder.Place, places);
        Note = NoteOf(folder, places, context, known, finds);
        Empty = Rows.Count > 0 ? string.Empty
            : folder.Browse.LeftOut > 0 ? FilesTexts.NothingShown
            : _addOff.Files is null ? FilesTexts.EmptyFolder(known.Administrator) : FilesTexts.FolderIsEmpty;
        ShowsChanged = !stick || Rows.Any(row => row.Changed.Length > 0);
        ChangedTip = stick && ShowsChanged ? FilesTexts.StickTellsNoDates : null;
    }

    /// <summary>The same list until the folder is made again: a selection leaves it, its scroll and the keyboard's place alone.</summary>
    public IReadOnlyList<FolderRow> Rows { get; } = [];

    /// <summary>The sort the rows have, for the headers: <see cref="FolderKnown.Sort"/>, but on the USB stick never by its missing dates.</summary>
    public FolderSort Sort { get; } = FolderSort.First;

    public IReadOnlyList<FolderCrumb> Crumbs { get; } = [];

    /// <summary>The place's room, at the right of the path.</summary>
    public string Room { get; } = string.Empty;

    public FolderNote? Note { get; }

    /// <summary>What stands in the list of a folder without rows; empty for one with some, and where a <see cref="Card"/> stands there.</summary>
    public string Empty { get; } = string.Empty;

    /// <summary>The card in place of the list; null where a folder is shown or read.</summary>
    public SetupCard? Card { get; }

    /// <summary>Whether the Changed column shows: not where no row has anything there, as on the USB stick.</summary>
    public bool ShowsChanged { get; }

    /// <summary>The Changed column's tooltip; null for none.</summary>
    public string? ChangedTip { get; }

    /// <summary>The footer's tooltip: which folders of Windows' own aren't among the rows; null for none.</summary>
    public string? FooterTip { get; }

    /// <summary>A folder as it was read. <paramref name="known"/> is what isn't in its listing; without it nothing of that shows.</summary>
    public static FolderPane Of(FolderRead folder, PlacesRead places, FilesContext context, FolderKnown? known = null)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(places);
        ArgumentNullException.ThrowIfNull(context);
        return new FolderPane(folder, places, context, known ?? FolderKnown.Nothing);
    }

    /// <summary>What shows while there is no folder to show, also from the click on another one until that is read.</summary>
    public static FolderPane Without(NoFolder none, PlacesRead? places = null)
    {
        ArgumentNullException.ThrowIfNull(none);
        return new FolderPane(none, places);
    }

    /// <summary>
    /// The buttons, menus and footer with these names selected, what the folder doesn't have left out. With <paramref name="busy"/> all
    /// that changes or copies is off. Without <paramref name="versions"/> of the one file selected, Restore… waits for them.
    /// </summary>
    public FolderActions Select(IReadOnlyCollection<string> selected, bool busy, KnownVersions? versions = null)
    {
        ArgumentNullException.ThrowIfNull(selected);
        if (_folder is null)
        {
            return FolderActions.Of(_none!, busy);
        }

        List<BayBrowseEntry> chosen = [.. selected.Select(name => _at.GetValueOrDefault(name, -1)).Where(at => at >= 0).Distinct().Order().Select(at => _folder.Browse.Entries[at])];
        return FolderActions.Of(_folder, _context!, _known, chosen, _addOff, _newFolderOff, busy, versions, Rows.Count);
    }

    /// <summary>
    /// Whether what may change in a memory card's folder is told only by the listing of the card's top folder it is in, which the
    /// page's read doesn't have: list that first (<see cref="FolderKnown.Top"/>). Without it the buttons are on, and the job asks.
    /// </summary>
    public static bool NeedsTop(FolderRead folder, FilesContext context)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(context);
        return !RenameFiles.KnowsTop(folder, context);
    }

    /// <summary>The footer's line for a double-click or Enter on a file, which nothing on this PC can open there.</summary>
    public static string OpenFile(FolderRow file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return FilesTexts.CopyItFirst(file.Shown);
    }

    /// <summary>
    /// The row selected once a job is done, by its name: the one the job names (<see cref="FilesResult.Select"/>), else the first still there of those
    /// <paramref name="selected"/> before, else the one after them, else the one before; null for none. <paramref name="before"/> and
    /// <paramref name="now"/> are in the list's order.
    /// </summary>
    public static string? SelectAfter(IReadOnlyList<FolderRow> before, IReadOnlyCollection<string> selected, IReadOnlyList<FolderRow> now, FilesResult? result)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(selected);
        ArgumentNullException.ThrowIfNull(now);
        var there = now.Select(row => row.Name).ToHashSet(StringComparer.Ordinal);
        if (result?.Select is { } named && there.Contains(named))
        {
            return named;
        }

        var names = before.Select(row => row.Name).ToList();
        var last = names.FindLastIndex(selected.Contains);
        return last < 0 ? null
            : names.Find(name => selected.Contains(name) && there.Contains(name)) ?? names.Skip(last + 1).FirstOrDefault(there.Contains) ?? names.Take(last).LastOrDefault(there.Contains);
    }

    /// <summary>
    /// What the footer says while something is dragged over the list: onto the folder shown, or with <paramref name="onRow"/>, a row's
    /// name, into that folder; a file's row stands for the folder shown. A folder that takes only a part of what is dragged takes it: the
    /// question names the rest. Where a card stands in place of the list, or a folder is still read, it says why nothing goes there.
    /// </summary>
    public DropAnswer Drop(string? onRow, PcDrag dragged, bool busy)
    {
        if (Before(dragged, busy) is { } no)
        {
            return no;
        }

        if (_folder is null)
        {
            return Answer(_none!.DropOff ?? _none.Reason, string.Empty);
        }

        var (files, folders) = _addOff;
        if (onRow is not null && _at.TryGetValue(onRow, out var at) && _folder.Browse.Entries[at] is { IsFolder: true } into)
        {
            // Its own verdict is of deleting or renaming it, which APPS never is, and says nothing of what goes into it: that the job asks.
            var off = files is not null && folders is not null ? dragged.HasFlag(PcDrag.Files) ? files : folders
                : _folder.Place.Slot is not null && _folder.Inner.Length == 0 ? CardRules.NotAdded(RenameFiles.Facts(_folder.Place, _context!), into.Name)
                : null;
            return Answer(off, BayWire.NameText(into.Name));
        }

        var takes = (dragged.HasFlag(PcDrag.Files) && files is null) || (dragged.HasFlag(PcDrag.Folders) && folders is null);
        return Answer(takes ? null : dragged.HasFlag(PcDrag.Files) ? files : folders, FilesTexts.FolderName(_folder.Place, _folder.Inner));
    }

    /// <summary>The same over a row of the places: into its top folder. Null for their heading, or the space under them.</summary>
    public static DropAnswer Drop(PlaceRow? row, PlacesRead places, FilesContext context, PcDrag dragged, bool busy)
    {
        ArgumentNullException.ThrowIfNull(places);
        ArgumentNullException.ThrowIfNull(context);
        if (Before(dragged, busy) is { } no)
        {
            return no;
        }

        if (row?.Place is not { } place)
        {
            return Answer(row?.Kind == PlaceRowKind.OwnPartitions ? FilesTexts.OnlyRead(several: true) : FilesTexts.NotAPlaceForFiles, string.Empty);
        }

        var off = row.Card is not null ? CardOff(place) : !row.Locked ? null : places.Disk is { ApaJail: true } ? FilesTexts.SharedDiskFiles : FilesTexts.OnlyRead(several: false);
        return Answer(off, place.InWords);
    }

    /// <summary>Why nothing is dropped into a place whose row has a card.</summary>
    internal static string CardOff(Place place) => place.Kind == PlaceKind.Stick ? FilesTexts.NoStickThere
        : place.Slot is { } slot ? FilesTexts.NoCardThere(slot)
        : FilesTexts.CantOpenWhy(!BayWire.IsPath(place.Root));

    private static DropAnswer? Before(PcDrag dragged, bool busy) =>
        busy ? new DropAnswer(false, CardTexts.WaitForPage) : FilesTexts.NotCopiedAtAll(dragged) is { } not ? Answer(not, string.Empty) : null;

    private static DropAnswer Answer(string? off, string folder) => off is null ? new(true, FilesTexts.CopyTo(folder)) : new(false, FilesTexts.CantCopyHere(off));

    // ---- The rows ----

    // The finds of the PS2 and the place shown that are still open: on the USB stick only this stick's, by its mark; another one's whole
    // file may have the same name. One a check found whole is only news.
    private static List<FilesFind> FindsIn(FolderRead folder, PlacesRead places, FolderKnown known) => string.IsNullOrEmpty(places.ConsoleKey) ? []
        : [.. known.Finds.Where(find => find.News.Kind != CardNewsKind.Ok
            && string.Equals(find.Record.ConsoleKey, places.ConsoleKey, StringComparison.OrdinalIgnoreCase)
            && (folder.Place != Place.Stick || (folder.Mark != PlaceMark.None && find.Record.Mark == folder.Mark)))];

    // The find of each name in the folder, the oldest first.
    private static Dictionary<string, FilesFind> Marks(FolderRead folder, List<FilesFind> finds)
    {
        var marks = new Dictionary<string, FilesFind>(FileNames.Same(folder.Place));
        foreach (var find in finds)
        {
            foreach (var path in new[] { find.Record.Ps2Path, find.Record.NewPath }.OfType<string>())
            {
                if (NameIn(path, folder) is { } name)
                {
                    marks.TryAdd(name, find);
                }
            }
        }

        return marks;
    }

    // The name a path has in the folder; null for one that isn't right in it.
    private static string? NameIn(string path, FolderRead folder)
    {
        if (Place.Of(path) is not { Inner.Length: > 0 } at || at.Place != folder.Place)
        {
            return null;
        }

        var last = at.Inner.LastIndexOf('/');
        return FileNames.Same(folder.Place).Equals(BayWire.UnescapeName(at.Inner[..Math.Max(last, 0)]), BayWire.UnescapeName(folder.Inner))
            ? BayWire.UnescapeName(at.Inner[(last + 1)..])
            : null;
    }

    private static FolderRow Row(FolderRead folder, BayBrowseEntry entry, FolderKnown known, Dictionary<string, FilesFind> marks)
    {
        // Of a memory card nobody can tell, only the tooltip says something: the file may be another card's, and whole.
        var about = marks.GetValueOrDefault(entry.Name);
        var find = about is { Unsure: true } ? null : about;
        var unfinished = find is null && !entry.IsFolder && known.Unfinished.Shows(Inner(folder, entry), entry.Size);
        return new FolderRow(
            entry, BayWire.NameText(entry.Name), entry.IsFolder ? string.Empty : IsBig(entry) ? FilesTexts.FourGigabytes : FileSize.Text(entry.Size),
            find is not null ? FilesTexts.DidntFinish : unfinished ? FilesTexts.UnfinishedCopy : entry.Modified is { } day ? FilesTexts.Changed(day) : string.Empty,
            entry.Verdict is { Class: BayPathClass.Never, Reason.Length: > 0 } never ? never.Reason
                : about is not null ? about.News.Headline
                : unfinished ? FilesTexts.UnfinishedTip
                : IsBig(entry) ? FilesTexts.OnlySmaller
                : !entry.IsFolder && entry.Name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase) ? FilesTexts.EndsAsThePs2s(entry.Name)
                : null)
        {
            State = find is not null ? FileRowState.DidntFinish : unfinished ? FileRowState.Unfinished : FileRowState.None,
        };
    }

    // Folders first whatever the column, and by name what is the same in it; folders have no size.
    private static List<FolderRow> Sorted(IEnumerable<FolderRow> rows, FolderSort sort)
    {
        var folders = rows.OrderBy(row => !row.IsFolder);
        var sorted = (sort.By, sort.Descending) switch
        {
            (FileColumn.Name, true) => folders.ThenByDescending(row => row.Shown, StringComparer.OrdinalIgnoreCase),
            (FileColumn.Size, false) => folders.ThenBy(row => row.IsFolder ? 0 : row.Entry.Size),
            (FileColumn.Size, true) => folders.ThenByDescending(row => row.IsFolder ? 0 : row.Entry.Size),
            (FileColumn.Changed, false) => folders.ThenBy(row => row.Entry.Modified),
            (FileColumn.Changed, true) => folders.ThenByDescending(row => row.Entry.Modified),
            _ => folders,
        };
        return [.. sorted.ThenBy(row => row.Shown, StringComparer.OrdinalIgnoreCase).ThenBy(row => row.Name, StringComparer.Ordinal)];
    }

    // Windows makes the two at the top of each stick it writes to. They aren't listed, so nothing here selects, counts, copies or deletes them.
    private static bool IsWindows(FolderRead folder, BayBrowseEntry entry) => entry.IsFolder && folder.Place == Place.Stick && folder.Inner.Length == 0
        && (entry.Name.Equals("$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase) || entry.Name.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase));

    internal static bool IsBig(BayBrowseEntry entry) => !entry.IsFolder && entry.Size == uint.MaxValue;

    private static string Inner(FolderRead folder, BayBrowseEntry entry) => folder.Inner.Length == 0 ? entry.Wire : folder.Inner + "/" + entry.Wire;

    private static List<FolderCrumb> Path(Place place, string inner)
    {
        var names = inner.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return
        [
            new FolderCrumb(PlacesPane.Name(place), string.Empty, names.Length == 0),
            .. names.Select((name, at) => new FolderCrumb(BayWire.NameText(BayWire.UnescapeName(name)), string.Join('/', names.Take(at + 1)), at == names.Length - 1)),
        ];
    }

    // ---- The note: the first that says something ----

    // What the bar shows already isn't said again beside it.
    private static FolderNote? NoteOf(FolderRead folder, PlacesRead places, FilesContext context, FolderKnown known, List<FilesFind> finds)
    {
        var (place, browse) = (folder.Place, folder.Browse);
        if (browse is { NewFile.Class: BayPathClass.Never, NewFolder.Class: BayPathClass.Never })
        {
            var only = new FolderNote(FilesTexts.ReadOnlyFor(browse.NewFile.Reason), Locked: true);
            return IsApps(folder, context) ? only with { Link = FolderNoteLink.Apps, LinkText = FilesTexts.GoToApps } : only;
        }

        if (browse.LeftOut > 0)
        {
            return new FolderNote(FilesTexts.NamesLeftOut(browse.LeftOut, NamesKeep(folder, context, known)), Warns: true);
        }

        var barred = FindsBar.Of(known.Finds)?.Find;
        if (finds.Find(find => find.Unsure && find != barred && NameIn(find.Record.Ps2Path, folder) is not null) is { } unsure)
        {
            var label = unsure.News.Link?.Label ?? string.Empty;
            return new FolderNote(unsure.News.Headline + ". " + unsure.News.Detail)
            {
                Link = label.Length == 0 ? FolderNoteLink.None : FolderNoteLink.Find, LinkText = label, Find = unsure,
            };
        }

        if (RenameFiles.TopFolder(folder, context, known.Top) is { } top)
        {
            var text = CardRules.NotDeleted(top.Facts, top.Name) ?? string.Empty;
            return CardRules.OwnerOf(top.Facts, top.Name) switch
            {
                CardFolderOwner.None => null,
                CardFolderOwner.Save => ToMemoryCards(FilesTexts.SaveNote),
                CardFolderOwner.OplSettings => new FolderNote(text) { Link = FolderNoteLink.OplSettings, LinkText = FilesTexts.GoToOplSettings },
                CardFolderOwner.StartupMenu => new FolderNote(text) { Link = FolderNoteLink.StartupMenu, LinkText = FilesTexts.GoToStartupMenu },
                _ => new FolderNote(text, Locked: true),
            };
        }

        return IsApps(folder, context) ? new FolderNote(FilesTexts.AppsNote) { Link = FolderNoteLink.Apps, LinkText = FilesTexts.GoToApps }
            : folder.Inner.Length > 0 ? null
            : place.Slot is not null ? SavesNote(folder, context)
            : PlacesPane.IsCommon(place) ? new FolderNote(FilesTexts.CommonNote)
            : known.NoWrites is not null ? new FolderNote(FilesTexts.MayNotBeOpls)
            : OplNote(place, places, context, known) is { } opl ? opl
            : PlacesPane.IsOpl(place, context) ? new FolderNote(FilesTexts.OplTopNote) { Link = FolderNoteLink.InstalledGames, LinkText = FilesTexts.GoToInstalledGames }
            : null;
    }

    // The folder the Apps page keeps its apps in.
    private static bool IsApps(FolderRead folder, FilesContext context) => folder.Inner == "APPS" && PlacesPane.IsOpl(folder.Place, context);

    private static FolderNote ToMemoryCards(string text) => new(text) { Link = FolderNoteLink.MemoryCards, LinkText = FilesTexts.GoToMemoryCards };

    // At a card's top: whether each folder is a save, as far as the page's read of the card knows.
    private static FolderNote? SavesNote(FolderRead folder, FilesContext context)
    {
        var folders = folder.Browse.Entries.Where(entry => entry.IsFolder).ToList();
        if (context.Card(folder.Place) is not { } card)
        {
            return folders.Count == 0 ? null : ToMemoryCards(FilesTexts.SomeSavesNote);
        }

        var saves = folders.Count(entry => CardRules.OwnerOf(card, entry.Name) == CardFolderOwner.Save);
        return saves == 0 ? null : ToMemoryCards(saves == folder.Browse.Entries.Count ? FilesTexts.OnlySavesNote : FilesTexts.SomeSavesNote);
    }

    // Whether the names left out surely keep the folder from being deleted: what no copy can take goes only with a delete that may be
    // without one (DeleteFiles). A folder in it may hold more than is known here.
    private static bool NamesKeep(FolderRead folder, FilesContext context, FolderKnown known)
    {
        var (place, entries) = (folder.Place, folder.Browse.Entries);
        if (folder.Inner.Length == 0 || RenameFiles.Owned(folder, context, known.Top) is not null)
        {
            return false;
        }

        if (place.Slot is not null || SavesRule.MayHide(place, folder.Inner, isFolder: true) || SavesRule.MayHold(place, folder.Inner, entries))
        {
            return true;
        }

        var bytes = entries.Sum(entry => (long)entry.Size);
        return !entries.Any(entry => entry.IsFolder) && bytes < FilesLimits.Default.ChoiceFrom
            && (place != Place.Stick || known.Time.Of(TransferWay.FromStick, bytes, entries.Count) < FilesLimits.Default.StickChoiceFrom);
    }

    // ---- What may be added ----

    private static string Reason(BayVerdict verdict) => verdict.Reason.Length > 0 ? verdict.Reason : FilesTexts.NothingAdded;

    // Why nothing is put in a card's save or another tab's folder.
    private static string? NotAdded(FolderRead folder, FilesContext context, FolderKnown known) =>
        RenameFiles.TopFolder(folder, context, known.Top) is { } top ? CardRules.NotAdded(top.Facts, top.Name) : null;

    // At the top of the partition OPL uses and of those it left: what a change of it left to do, but where the message at the tab's top has that button, and
    // of one it left that it is a backup. Null for nothing.
    private static FolderNote? OplNote(Place place, PlacesRead places, FilesContext context, FolderKnown known)
    {
        var to = context.Setup.Info.OplPartition;
        var left = OplPane.Left(place, places, context) is not null;
        if ((left || PlacesPane.IsOpl(place, context)) && !known.Opl.Finishes
            && OplPane.Finish(left ? FilesTexts.StartThemFrom(BayWire.NameText(to)) : FilesTexts.OplNextLabel(OplNext.Finish)!, places, context, known.Opl, busy: false, left ? place.Name : null) is { } finish)
        {
            // Off while the page runs something is its button's own (FilesTabViewModel.NoteLinkIsOn).
            var bay = OplPane.OnlyRestarts(places, context, left ? place.Name : null);
            return new FolderNote(bay ? FilesTexts.BayStillRunsFromOld : left ? FilesTexts.MenuStartsFromOld : FilesTexts.MenuStillStartsFromOld)
            {
                Link = FolderNoteLink.FinishOpl, LinkText = bay ? FilesTexts.OplNextLabel(OplNext.Finish)! : finish.Label, LinkTip = finish.Tip, LinkOff = finish.Reason,
            };
        }

        return OplPane.AsWhat(place, places, context) is not OplLeftAs.None and var what ? new FolderNote(FilesTexts.OldOplNote(what, BayWire.NameText(to))) : null;
    }

    private static (string? Files, string? Folders) AddOff(FolderRead folder, FilesContext context, FolderKnown known)
    {
        var owned = known.NoWrites ?? NotAdded(folder, context, known);
        return (owned ?? Never(folder.Browse.NewFile), owned ?? Never(folder.Browse.NewFolder));

        static string? Never(BayVerdict verdict) => verdict.Class == BayPathClass.Never ? Reason(verdict) : null;
    }
}
