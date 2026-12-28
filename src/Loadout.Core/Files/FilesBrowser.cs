using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>
/// What the Files tab shows and reads, without a window: the places, the folder shown, what is selected in
/// it, and the bar of finds, each as the panes' rules say it (<see cref="PlacesPane"/>, <see cref="FolderPane"/>, <see cref="FindsBar"/>);
/// the tab's view only draws it.
/// <para>
/// It reads only once the tab is shown (<see cref="Show"/>) after a read of PS2 Setup's (<see cref="ShowRead"/>), as counting a stick's
/// free room may take a minute, which nobody waits for who came for OPL's settings. Then: the partitions and card slots in Loadout
/// Bay's turn, the folder of the place to open on a connection of its own, and each place's room in the background turn, which gives
/// way to whatever a person starts, on any page, and goes on after it. Each folder opened is one connection; a click while one is read
/// stops that read, and only the last click's folder shows. From the click on nothing shows of the folder left, so no button acts on
/// its rows.
/// </para>
/// Use it on one thread, the window's: it raises its events there.
/// </summary>
public sealed class FilesBrowser : IDisposable
{
    /// <summary>How long a place reached with the arrow keys waits before it is read, so that those passed on the way aren't.</summary>
    public static readonly TimeSpan KeyWait = TimeSpan.FromMilliseconds(300);

    /// <summary>How long a read lasts before it says that it reads: a shorter one's line would only flash.</summary>
    public static readonly TimeSpan SaidAfter = TimeSpan.FromMilliseconds(300);

    /// <summary>How long a read lasts before the page offers Cancel for it, for the same reason.</summary>
    public static readonly TimeSpan CancelAfter = TimeSpan.FromSeconds(1);

    // How long a selection stands before the file's earlier versions are looked for: a key held down passes many files.
    private static readonly TimeSpan VersionsAfter = TimeSpan.FromMilliseconds(150);

    private readonly BayTurn _turn;
    private readonly Func<string, CancellationToken, Task<LoadoutBayClient>> _connect;
    private readonly PcCopies _copies;
    private readonly FilesPutRights _putRights;
    private readonly OperationLog _log;
    private readonly string _ourVersion;
    private readonly bool _administrator;
    private readonly TimeProvider _clock;

    // A job of the tab runs.
    private bool _jobRuns;

    // After a job, the read of its folder that comes next selects by it: the rows before, what was selected, and how it ended.
    private (FilesShown Shown, FilesResult? Result)? _after;

    // What the last job's news said, where it found that another PS2 answers; null for any other end.
    private CardNews? _otherToldBy;

    // The partition OPL used as the page's last read came; _context may be of the next one already (Knows).
    private string? _opl;

    // After a job on the hard disk the places are read again whole, by its end or with the page's read: the place to open then, the partition
    // that went with the places that were there, and what a look at the disk's list found. Their news stay out of the status, which has the job's.
    private bool _diskChanged;
    private (Place? Opens, Place? Removed, IReadOnlyList<Place> Before, BayPartitionCheck? List)? _disk;

    // The file another tab asked to be shown: the footer says where it isn't there.
    private (Place Place, string Inner, string Name)? _asked;

    // The page's read, null for none, and the places read by it, null until they are. _owed: they are still to be read, once the tab is
    // shown. _notRead: nothing reads them, as Cancel stopped that or it failed, so no row says that it is read. _consoleKey: the PS2 the page's last read was of, kept while it shows none. _another: the read is of another one than the place
    // shown before it.
    private FilesContext? _context;
    private PlacesRead? _places;
    private bool _owed;
    private bool _notRead;
    private string? _consoleKey;
    private bool _another;
    private bool _shown;

    // The folder shown is to be read again as the tab is shown next: a job of another tab may have changed it.
    private bool _touched;

    // The place shown and its folder, or, for the hard disk's list, its row's key; the folder as it was read and what is known of it,
    // or why none is shown.
    private Place? _place;
    private string _inner = string.Empty;
    private string? _rowKey;
    private FolderRead? _folder;
    private NoFolder _none = NoFolder.NotConnected;
    private FolderKnown _known = FolderKnown.Nothing;
    private FolderSort _sort = FolderSort.First;
    private bool _ownOpen;

    // The USB stick a folder was read from last, null for none: another one has other files and other room.
    private PlaceMark? _stick;

    private IReadOnlyList<string> _selected = [];
    private KnownVersions? _versions;
    private bool _busy;

    // The names in the folder shown that jobs of the tab changed since it was read, whether anything else of Loadout's did, and the end of the
    // folder's read under way.
    private readonly HashSet<string> _ownChanges = new(StringComparer.Ordinal);
    private bool _othersChanged;
    private TaskCompletionSource? _folderOver;
    private string? _said;
    private bool _saidOfDrop;

    // The reads under way, each null once it ended or was stopped: the partitions and slots, a folder, the rooms, the versions of the
    // file selected. Then what a read a person waits for shows by now.
    private CancellationTokenSource? _listRun;
    private CancellationTokenSource? _folderRun;
    private CancellationTokenSource? _roomsRun;
    private CancellationTokenSource? _versionsRun;
    private bool _slow;
    private bool _long;
    private BayUse? _waitsFor;

    // The look at the hard disk's list a person asked for (CheckList), null for none: whether Loadout Bay was asked by now, which then
    // finishes it whatever happens here; whether Cancel let it go on alone; and what it waits for before that.
    private CancellationTokenSource? _look;
    private bool _lookAsked;
    private bool _lookLeft;
    private BayUse? _lookWaits;
    private bool _closed;
    private readonly CancellationTokenSource _closing = new();

    // What a read of the page's own stopped, to go on with where that read came to nothing.
    private bool _pageStopped;
    private bool _pageStoppedFolder;

    /// <param name="turn">Loadout Bay's one owner.</param>
    /// <param name="connect">Connects to Loadout Bay at an address.</param>
    /// <param name="copies">The copies on this PC, whose records say what is unfinished, held, and kept as an earlier version.</param>
    /// <param name="putRights">The changes that were cut short.</param>
    /// <param name="log">The log, which gets each read that failed.</param>
    /// <param name="ourVersion">The Loadout Bay this Loadout sends, for the card of one too old.</param>
    /// <param name="administrator">True while Loadout runs as administrator, when Windows brings it no drops.</param>
    /// <param name="time">The session's speeds.</param>
    /// <param name="clock">Times the waits; the system's when null.</param>
    public FilesBrowser(
        BayTurn turn, Func<string, CancellationToken, Task<LoadoutBayClient>> connect, PcCopies copies, FilesPutRights putRights, OperationLog log, string ourVersion,
        bool administrator = false, TransferTime? time = null, TimeProvider? clock = null)
    {
        _turn = turn ?? throw new ArgumentNullException(nameof(turn));
        _connect = connect ?? throw new ArgumentNullException(nameof(connect));
        _copies = copies ?? throw new ArgumentNullException(nameof(copies));
        _putRights = putRights ?? throw new ArgumentNullException(nameof(putRights));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _ourVersion = ourVersion ?? throw new ArgumentNullException(nameof(ourVersion));
        _administrator = administrator;
        Time = time ?? new TransferTime();
        _clock = clock ?? TimeProvider.System;
        Pane = FolderPane.Without(_none);
        Actions = Pane.Select([], busy: false);
        Heading = PlacesPane.Heading(null);
        _putRights.Found += OnFound;
    }

    /// <summary>Raised when the places, the folder, the bar or a read's line changed.</summary>
    public event EventHandler? Changed;

    /// <summary>Raised when only <see cref="Actions"/>, <see cref="Footer"/> or <see cref="Selected"/> changed.</summary>
    public event EventHandler? ActionsChanged;

    /// <summary>
    /// News of the folder shown for the page's status, once (<see cref="FilesTexts.FolderNews"/>): another one is gone, or it is of another
    /// stick. They say nothing any more once a person opens another folder (<see cref="Left"/>).
    /// </summary>
    public event EventHandler<CardNews>? FolderSaid;

    /// <summary>
    /// News of the hard disk's list for the page's status, as its row goes unseen while the stick is shown: once a read that it couldn't be
    /// read (<see cref="FilesTexts.ListNotRead"/>, with <see cref="FilesTexts.CheckList"/> beside it), and what the look a person asked for came to.
    /// </summary>
    public event EventHandler<CardNews>? ListSaid;

    /// <summary>Loadout Bay answered a read of the tab's, by its version, or with null couldn't be reached or was lost: what the page says of it follows that.</summary>
    public event EventHandler<string?>? Answered;

    /// <summary>A person opens another folder or place.</summary>
    public event EventHandler? Left;

    /// <summary>An error nothing here handles, in a read nobody waits for.</summary>
    public event EventHandler<Exception>? Unexpected;

    /// <summary>The rows of the places; none while no read of the PS2 is shown, and with a Loadout Bay too old.</summary>
    public IReadOnlyList<PlaceRow> Places { get; private set; } = [];

    /// <summary>The heading above the partitions.</summary>
    public DiskHeading Heading { get; private set; }

    /// <summary>
    /// The row of what is shown, to be shown as selected; null for none. For a partition while the hard disk's list can't be read, or no disk is there,
    /// it is the row that says so: nothing tells whether the partition is gone, and once the list reads again it is shown again.
    /// </summary>
    public PlaceRow? ShownRow =>
        _place is not { } place ? Places.FirstOrDefault(row => row.Key == _rowKey)
        : PlacesPane.RowOf(Places, place)
            ?? (place.Kind == PlaceKind.Partition && _places is { Disk: null } ? Places.FirstOrDefault(row => row is { Kind: PlaceRowKind.DiskList or PlaceRowKind.NoDisk, Card: not null }) : null);

    /// <summary>The folder shown, or why none.</summary>
    public FolderPane Pane { get; private set; }

    /// <summary>True once the folder asked for was read; false while it is, and where a card stands in its place.</summary>
    public bool ShowsFolder => _folder is not null;

    /// <summary>
    /// What stands in place of the list's rows: that the folder is empty; or, once a read lasts <see cref="SaidAfter"/>, that it is read, or
    /// for what Loadout Bay is waited for. Empty for nothing.
    /// </summary>
    public string Line => _folder is not null ? Pane.Empty
        : _waitsFor is BayUse.Files && _look is not null ? BayTurn.Waiting + ". " + FilesTexts.LooksAtListNow
        : _waitsFor is { } holder ? BayTurn.Waiting + ". " + BayTurn.UsingIt(holder, BayUse.Files)
        : _slow ? Pane.Empty
        : string.Empty;

    /// <summary>The buttons, menus and footer for what is selected.</summary>
    public FolderActions Actions { get; private set; }

    /// <summary>
    /// The footer: while something is dragged over the tab where it goes, or why nowhere; else what is selected, or, until something else is
    /// selected or opened, why a key or a drop did nothing (<see cref="Say"/>).
    /// </summary>
    public string Footer => Drag?.Line ?? _said ?? Actions.Footer;

    /// <summary>The names selected: a person's, those the folder still has after it was read again, or the folder left after Up.</summary>
    public IReadOnlyList<string> Selected => _selected;

    /// <summary>Where the one item selected is on the PS2, as Loadout Bay takes it; null without one.</summary>
    public string? SelectedPath => _folder is { } folder && _selected is [var name] && folder.Browse.Entries.FirstOrDefault(entry => entry.Name == name) is { } entry
        ? RenameFiles.PathOf(folder, entry.Wire) : null;

    /// <summary>The bar of changes that were cut short; null for none.</summary>
    public FindsBar? Bar { get; private set; }

    /// <summary>Whether the page gave a read of the PS2 to go by; without one no job of the tab begins.</summary>
    public bool HasRead => _context is not null;

    /// <summary>The menu beside HARD DISK.</summary>
    public IReadOnlyList<FileCommandState> DiskMenu => _context is null ? [] : PlaceMenu.Items(_places, _context, ShownRow, _busy, Held);

    /// <summary>A row's own menu (<see cref="PlaceMenu.OfRow"/>).</summary>
    public IReadOnlyList<FileCommandState> MenuOf(PlaceRow row) => _context is { } context && _places is { } places ? PlaceMenu.OfRow(row, places, context, _busy, Held) : [];

    /// <summary>
    /// The link behind the room of the place shown, at its top: "Change size…" of the partition OPL uses, "Switch OPL back to +OPL…" of the one it left
    /// last; null for none. Off with why.
    /// </summary>
    public FileCommandState? HeaderLink =>
        _context is not { } context || _places is not { } places || _place is not { Kind: PlaceKind.Partition } place || _inner.Length > 0 || Pane.Room.Length == 0 || Pane.Card is not null ? null
        : PlacesPane.IsOpl(place, context) ? OplPane.ChangeSize(FilesTexts.ChangeOplSizeLink, places, context, Held, _busy)
        : OplPane.SwitchTo(place, places, context) is { } to
            ? OplPane.Switch(FilesTexts.SwitchOplHeader(place.InWords, FilesTexts.IsBack(to, context.Setup.Info.OplPartition)), to, places, context, Held, _busy)
        : null;

    /// <summary>
    /// How OPL's partition is, for who follows a message about the partition <paramref name="was"/>, where OPL uses another one by now; null where nothing
    /// changed (<see cref="OplWays.ChangedSince"/>).
    /// </summary>
    public CardNews? OplSince(string? was) => _context is { } context ? OplWays.ChangedSince(was, context.Setup.Info, _places?.Disk) : null;

    /// <summary>What only the page knows of why a change of OPL's partition waits; <see cref="OplHeldChanged"/> once it is another.</summary>
    public Func<OplHeld> OplHeld { get; set; } = () => default;

    /// <summary>What <see cref="OplHeld"/> tells is another now: the note, the links and the menus go by it.</summary>
    public void OplHeldChanged()
    {
        if (_context is not null)
        {
            MakePane();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Whether changes to files in OPL's partition that were cut short wait for their answer: until then OPL stays there, as its next partition would leave them
    /// behind, and the tab's bar shows them first.
    /// </summary>
    public bool FindsInOpl => _context is { } context && _putRights.WaitIn(context.Setup.Info.ConsoleKey, place => PlacesPane.IsOpl(place, context));

    // With the changes to files in OPL's partition that were cut short and wait for their answer: a move would leave them behind.
    private OplHeld Held
    {
        get
        {
            var (held, finds) = (OplHeld(), FindsInOpl);
            return held with { Waits = held.Waits || finds, Finds = finds };
        }
    }

    /// <summary>
    /// True once a read a person waits for has lasted <see cref="CancelAfter"/>, and while the look at the hard disk's list is waited for: the
    /// page's Cancel stops that (<see cref="Cancel"/>).
    /// </summary>
    public bool CanCancel => _long || (_look is not null && !_lookLeft);

    /// <summary>What Cancel does now, its tooltip: Loadout Bay finishes a look it was asked for.</summary>
    public string CancelTip => _folderRun is null && _listRun is null && _look is not null && _lookAsked ? FilesTexts.CancelLookTip : FilesTexts.CancelReadTip;

    /// <summary>
    /// What the look at the hard disk's list does now, for the page's status over all it says: what it waits for, that it looks, or after
    /// Cancel that Loadout Bay finishes it; null while none runs.
    /// </summary>
    public CardNews? Look => _look is null ? null
        : _lookLeft ? FilesTexts.LookGoesOn
        : _lookWaits is { } holder ? new CardNews(CardNewsKind.Busy, BayTurn.Waiting, BayTurn.UsingIt(holder, BayUse.Files))
        : FilesTexts.LookingAtList;

    /// <summary>True where the disk's own error kept its list from being read and nobody has looked at it yet (<see cref="CheckList"/>).</summary>
    public bool CanCheckList => _places is { ListUnread: true } && _look is null;

    /// <summary>True while the hard disk's list can't be read, or needs a repair: nothing new is to be written to that disk before.</summary>
    public bool ListIsBroken => _places is { ListUnread: true } or { BrokenList: not null };

    /// <summary>Why a program at a path on the PS2 can't be added to the start-up menu shown on its tab; null where it can.</summary>
    public Func<string, string?> MenuOff { get; set; } = _ => null;

    /// <summary>What reads the earlier versions of a file; a test's own.</summary>
    internal Func<FolderRead, string, FilesContext, PcCopies, TransferTime, KnownVersions> ReadVersions { get; set; } = KnownVersions.Read;

    /// <summary>How long copies take, as this session measured it for the PS2 shown: another one's stick and network have speeds of their own.</summary>
    public TransferTime Time { get; private set; }

    /// <summary>True where the PS2's Loadout Bay is new enough for the page but not for this tab.</summary>
    public bool TooOld { get; private set; }

    /// <summary>True while the page runs something: all that changes or copies is off.</summary>
    public bool Busy
    {
        get => _busy;
        set
        {
            if (_busy != value)
            {
                _busy = value;
                SelectAgain();
            }
        }
    }

    // ---- What the page tells ----

    /// <summary>
    /// A read of PS2 Setup's is shown, after a Connect or a save of another tab: the places and the folder shown are read again, now or
    /// once the tab is shown.
    /// </summary>
    public void ShowRead(FilesContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        StopReads();
        var key = context.Setup.Info.ConsoleKey;
        var another = !string.Equals(_consoleKey, key, StringComparison.OrdinalIgnoreCase);
        if (another && _consoleKey is not null)
        {
            Time = new TransferTime();
        }

        if (_place is not null && another)
        {
            (_another, _inner, _selected, _ownOpen, _after) = (true, string.Empty, [], false, null);
        }

        if (_context is { } was && ListedPs2.WithoutOpl(was.Setup.Host, _consoleKey).Other(ListedPs2.Of(context.Setup.Host, context.Setup.Info)) is not null)
        {
            // What a job left for the read after it, and the file asked for, are the last PS2's.
            (_disk, _asked) = (null, null);
        }

        if (!another && _opl is { Length: > 0 } last && _place is { Kind: PlaceKind.Partition } shown && shown.Name == last
            && context.Setup.Info is { OplSetting: OplSetting.Named, OplPartition: { Length: > 0 } now } && now != last)
        {
            // OPL's files were shown, and OPL uses another partition since: that one is shown, not the one it left.
            (_place, _inner, _selected, _after) = (new Place(PlaceKind.Partition, now), string.Empty, [], null);
        }

        _opl = context.Setup.Info.OplPartition;
        (_context, _consoleKey) = (context, key);
        (_places, _notRead) = (null, false);
        (_pageStopped, _pageStoppedFolder, _touched, _diskChanged) = (false, false, false, false);
        TooOld = false;
        _owed = true;
        ShowNone(Awaited);
        if (_shown)
        {
            Begin(ReadPlacesAsync());
        }
    }

    /// <summary>The page shows no read: not connected, or a Loadout Bay too old for PS2 Setup.</summary>
    public void ShowNoRead(NoFolder none)
    {
        ArgumentNullException.ThrowIfNull(none);
        StopReads();
        (_context, _after, _disk, _diskChanged) = (null, null, null, false);
        (_places, _notRead) = (null, false);
        (_pageStopped, _pageStoppedFolder, _touched, _owed) = (false, false, false, false);
        ShowNone(none);
    }

    /// <summary>
    /// The page begins a read of its own, which never waits for this tab's: those stop, and <see cref="PageReadEnded"/> goes on with them
    /// where the page's read came to nothing.
    /// </summary>
    public void PageReads()
    {
        _pageStopped = _listRun is not null || _folderRun is not null || _roomsRun is not null;
        _pageStoppedFolder = _folderRun is not null;
        StopReads();
    }

    /// <summary>The page's read ended. Where it shows no new one (<see cref="ShowRead"/>), what it stopped is read after all.</summary>
    public void PageReadEnded()
    {
        if (!_pageStopped || _context is null)
        {
            return;
        }

        var folder = _pageStoppedFolder;
        (_pageStopped, _pageStoppedFolder) = (false, false);
        if (_places is null)
        {
            Begin(ReadPlacesAsync());
            return;
        }

        if (folder && _place is { } place)
        {
            Begin(OpenAsync(place, _inner, _selected, TimeSpan.Zero, keep: _folder is not null));
        }

        Begin(ReadRoomsAsync());
    }

    /// <summary>The tab is shown, or not any more. What is owed is read as it is shown; a read under way goes on.</summary>
    public void Show(bool shown)
    {
        var opens = shown && !_shown;
        _shown = shown;
        if (!opens || _context is null)
        {
            return;
        }

        // The Start-up menu tab, which one of the rows' items goes by, may be another by now.
        SelectAgain();

        if (_owed)
        {
            Begin(ReadPlacesAsync());
        }
        else if (_touched)
        {
            ReadTouched();
        }
    }

    /// <summary>
    /// The connection to this PS2 is back, as a Connect on another page found: where the tab says that it was lost, it reads its places again, now or
    /// as it is shown next.
    /// </summary>
    public void ConnectionIsBack()
    {
        if (_context is not null && _folder is null && _listRun is null && _folderRun is null && _none.Card is { } card && FilesTexts.IsConnectionLost(card))
        {
            ReadAllAgain();
        }
    }

    /// <summary>
    /// Another page found that the disk's own error keeps its list from being read, where this tab may still show the partitions of an earlier read:
    /// it reads them again, now or as it is shown next, and then offers a look at the list (<see cref="CanCheckList"/>).
    /// </summary>
    public void ListCantBeRead()
    {
        if (_context is not null && _listRun is null && _places is not ({ ListUnread: true } or { BrokenList: not null }))
        {
            ReadAllAgain();
        }
    }

    private void ReadAllAgain()
    {
        (_owed, _notRead) = (true, false);
        if (_shown)
        {
            Begin(ReadPlacesAsync());
        }
    }

    /// <summary>What the page knows of the PS2 is newer, such as the memory cards' folders after a job on one: the rules go by it, without a read.
    /// Of another PS2 it says nothing: <see cref="ShowRead"/> follows.</summary>
    public void Knows(FilesContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_context is not null && context.Setup.Info.ConsoleKey == _consoleKey)
        {
            _context = context;
            ShowPlaces();
            MakePane();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// A job of another tab or page changed a memory card or OPL's partition: the folder shown and their rooms are read again, now or
    /// once the tab is shown.
    /// </summary>
    public void Touched()
    {
        if (_places is not null)
        {
            (_touched, _othersChanged) = (true, true);
            if (_shown && !_jobRuns)
            {
                ReadTouched();
            }
        }
    }

    // ---- The tab's jobs ----

    /// <summary>
    /// A job of the tab (<see cref="FilesJobs"/>) begins: what it is about, or null while another runs or no PS2 is shown. Until
    /// <see cref="JobEnded"/> no place or folder opens, as the job is about the one shown; the list stays, to be looked at. A read of the
    /// folder again, under way beside its rows, waits for the job's end.
    /// </summary>
    /// <param name="ofFolder">Whether the job is about the folder shown. One on a memory card, which only its listing tells from another, waits for a
    /// read of the folder that is to come (<see cref="AgainAsync"/>): what is shown is from before the last change.</param>
    /// <param name="host">For a job that needs no read of the PS2, the address it goes to, whichever PS2 the tab shows; null for any other.</param>
    public FilesShown? JobBegins(bool ofFolder = false, string? host = null)
    {
        var shows = host is null || string.Equals(_context?.Setup.Host.Trim(), host.Trim(), StringComparison.OrdinalIgnoreCase);
        if (_jobRuns || _closed || (shows ? _context : NoReadOf(host!)) is not { } context)
        {
            return null;
        }

        _jobRuns = true;
        _otherToldBy = null;
        DragEnds();
        var old = ofFolder && _folder is { Place.Slot: not null } && (_folderRun is not null || _touched);
        if (!old && _folderRun is not null && _folder is not null)
        {
            StopFolder();
            _touched = true;
        }

        return new FilesShown(context, _folder, _selected, Pane.Rows) { HasDisk = _places?.Disk is not null, Stick = _stick, OwnChanges = old ? _ownChanges.ToHashSet(StringComparer.Ordinal) : null, OthersChanged = _othersChanged };
    }

    // A PS2 of which nothing is known but where it answers.
    private static FilesContext NoReadOf(string host) => new(
        new SetupSnapshot(
            host, string.Empty, new BayConsoleInfo(string.Empty, null, string.Empty, 0, ApaJail: false, [], []), [], Card1: false, Card2: false, Card1HasOplFolder: false,
            Card2HasOplFolder: false, Stick: false, new Dictionary<string, SetupFile>()),
        null, null);

    /// <summary>
    /// For a job that began on a memory card's folder from before the last change (<see cref="FilesShown.OwnChanges"/>): what it is about once the
    /// folder is read again, with those of the names selected that are still there. <c>IsAnother</c> where more changed than Loadout did: that is
    /// another card, or somebody else's change. Null where the folder can't be shown any more, which the tab then says.
    /// </summary>
    internal async Task<(FilesShown Shown, bool IsAnother)?> AgainAsync(FilesShown shown, CancellationToken cancellationToken)
    {
        if (_folderRun is null && _places is not null && _folder is not null)
        {
            ReadTouched();
        }

        while (_folderRun is not null && _folderOver is { } over)
        {
            await over.Task.WaitAsync(cancellationToken).ConfigureAwait(true);
        }

        var (was, own) = (shown.Folder!, shown.OwnChanges!);
        if (_folder is not { } now || (now.Place, now.Inner) != (was.Place, was.Inner))
        {
            return null;
        }

        // What another tab or page changed isn't known by name: then only what is selected must be as it was.
        var there = now.Browse.Entries.Select(entry => entry.Name).ToHashSet(StringComparer.Ordinal);
        var same = shown.OthersChanged ? FolderStale.Find(was, now, shown.Selected.Where(name => !own.Contains(name))) is null : FolderStale.SameBut(was, now, own);
        return same ? (new FilesShown(shown.Context, now, [.. shown.Selected.Where(there.Contains)], Pane.Rows) { HasDisk = shown.HasDisk }, false) : (shown, true);
    }

    /// <summary>
    /// The next read of the folder in <paramref name="shown"/> selects what <paramref name="result"/> names, else the row after those that went,
    /// as the list is sorted (<see cref="FolderPane.SelectAfter"/>); what is still selected in it stays. Its own news, such as that the folder is
    /// gone, stay out of the status, which has the job's.
    /// </summary>
    public void SelectAfter(FilesShown shown, FilesResult? result)
    {
        ArgumentNullException.ThrowIfNull(shown);
        _after = shown.Folder is null ? null : (shown, result);
        _otherToldBy = result is { OtherPs2: true } ? result.News : null;
    }

    /// <summary>
    /// A job changed the hard disk's partitions or its list, or may have: with its end, or the page's read before that, the places are read
    /// again. <paramref name="opens"/> is the place that opens then, null for the one shown; where <paramref name="removed"/> was shown and is
    /// gone, the one after it opens, else the one before. <paramref name="list"/> is what a look found wrong with the disk's list, so that
    /// nobody has to look again.
    /// </summary>
    public void DiskChanged(Place? opens, Place? removed, BayPartitionCheck? list)
    {
        _diskChanged = true;
        _disk = (opens, removed, [.. Places.Where(row => row is { Place: not null, Indented: false }).Select(row => row.Place!)], list);
    }

    /// <summary>Whether the hard disk's list is known to be one a repair can mend: the page's news offer it.</summary>
    public bool CanRepair => _places is { BrokenList: { } broken } && FilesTexts.IsRepairable(broken);

    /// <summary>Whether <paramref name="news"/> are of such a list, beside which the repair is offered.</summary>
    public bool OffersRepair(CardNews news) => CanRepair && news == FilesTexts.ListDamaged(_places!.BrokenList!);

    /// <summary>The job is over: the folder shown and the rooms of <paramref name="changed"/> are read again, none for a job that changed nothing.</summary>
    /// <param name="paths">What the job may have changed.</param>
    public void JobEnded(IReadOnlyList<Place> changed, IReadOnlyList<string>? paths = null)
    {
        ArgumentNullException.ThrowIfNull(changed);
        _jobRuns = false;
        if (_said == CardTexts.WaitForPage)
        {
            // What it told to wait for is over.
            _said = null;
            ActionsChanged?.Invoke(this, EventArgs.Empty);
        }
        foreach (var path in _folder is null ? [] : paths ?? [])
        {
            NoteOwn(path);
        }

        if (_diskChanged && _context is not null)
        {
            (_diskChanged, _touched) = (false, false);
            if (_shown)
            {
                Begin(ReadPlacesAsync());
            }
            else
            {
                _owed = true;
            }

            return;
        }

        if (_places is null || !_shown)
        {
            _touched |= changed.Count > 0 && _places is not null;
            return;
        }

        if (_touched)
        {
            ReadTouched(changed);
        }
        else if (changed.Count > 0)
        {
            ReadAgain(changed);
        }
    }

    // A path a job of the tab changed: the name in the folder shown it is, or is below, with the files Loadout Bay keeps beside it.
    private void NoteOwn(string path)
    {
        if (Place.Of(path) is not { } at || at.Place != _folder!.Place)
        {
            return;
        }

        var above = _folder.Inner.Length == 0 ? string.Empty : _folder.Inner + "/";
        if (at.Inner.Length > above.Length && at.Inner.StartsWith(above, StringComparison.Ordinal))
        {
            var name = BayWire.UnescapeName(at.Inner[above.Length..].Split('/')[0]);
            _ownChanges.UnionWith([name, name + ".bak", name + ".part"]);
        }
    }

    // Nothing opens while a job of the tab runs; the footer says so, as the places and the path aren't off themselves.
    private bool JobHolds()
    {
        if (_jobRuns)
        {
            Say(CardTexts.WaitForPage);
        }

        return _jobRuns;
    }

    // ---- Drops ----

    /// <summary>What the footer says of the drag over the tab now; null while there is none.</summary>
    public DropAnswer? Drag { get; private set; }

    /// <summary>True while the footer says why what is dragged can't be dropped, and after it was let go there, until the footer says something else.</summary>
    public bool DropRefused => Drag is { } drag ? !drag.Takes : _saidOfDrop && _said is not null;

    /// <summary>
    /// Something is dragged over the list: <paramref name="onRow"/> is the row's name under the pointer, null beside the rows.
    /// <paramref name="asks"/> while a question of Loadout's stands over the window.
    /// </summary>
    public DropAnswer DragOver(string? onRow, PcDrag dragged, bool asks = false) =>
        Dragged(asks ? new DropAnswer(false, FilesTexts.AnswerFirst) : Pane.Drop(onRow, dragged, _busy || _jobRuns));

    /// <summary>The same over the places: a row, or with null their heading or the space under them.</summary>
    public DropAnswer DragOverPlace(PlaceRow? row, PcDrag dragged, bool asks = false) =>
        asks || _places is not { } places || _context is not { } context ? DragOver(null, dragged, asks)
            : Dragged(FolderPane.Drop(row, places, context, dragged, _busy || _jobRuns));

    /// <summary>The drag left the tab. With <paramref name="letGo"/> the button was let go over a target that takes nothing: the footer keeps why.</summary>
    public void DragEnds(bool letGo = false)
    {
        var was = Drag;
        Drag = null;
        if (was is { Takes: false } && letGo)
        {
            Say(was.Line, ofDrop: true);
        }
        else if (was is not null)
        {
            ActionsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Where a drop on a row of the list goes, or with null beside the rows; null where no folder is shown.</summary>
    public DropInto? DropOn(string? onRow) => _folder is not { } folder ? null
        : folder.Browse.Entries.FirstOrDefault(entry => entry.IsFolder && entry.Name == onRow) is { } row
            ? new DropInto(folder.Place, folder.Inner.Length == 0 ? row.Wire : folder.Inner + "/" + row.Wire)
        : new DropInto(folder.Place, folder.Inner);

    // Told once for each other answer: the pointer moves over a row many times.
    private DropAnswer Dragged(DropAnswer answer)
    {
        if (Drag != answer)
        {
            Drag = answer;
            ActionsChanged?.Invoke(this, EventArgs.Empty);
        }

        return answer;
    }

    // ---- What a person does ----

    /// <summary>
    /// Selects a row of the places that shows something: its top folder, read now, or with <paramref name="byKey"/> after
    /// <see cref="KeyWait"/>, or its card. The other rows leave what is shown (<see cref="PlaceRow.ShowsSomething"/>).
    /// </summary>
    public void Open(PlaceRow row, bool byKey = false)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (_context is null || !row.ShowsSomething || JobHolds())
        {
            return;
        }

        if (row is { Place: { } place, Card: null })
        {
            Go(place, string.Empty, [], byKey ? KeyWait : TimeSpan.Zero);
            return;
        }

        Left?.Invoke(this, EventArgs.Empty);
        StopFolder();
        AskedFor();
        (_place, _inner, _rowKey, _selected, _another) = (row.Place, string.Empty, row.Key, [], false);
        if (row.Card is null && _listRun is null)
        {
            // The row in place of partitions nobody reads: they are read, and it leads to a folder or a card.
            Begin(ReadPlacesAsync());
            return;
        }

        ShowNone(NoFolder.Of(row));
    }

    /// <summary>
    /// "Show in Files" on another tab: the folder that what is at <paramref name="path"/> is in opens, with that selected; the footer says where
    /// it isn't there. False where nothing of the PS2 is shown, or a job runs, which the footer says.
    /// </summary>
    public bool ShowFile(string path)
    {
        if (_context is null || Place.Of(path) is not { } at || JobHolds())
        {
            return false;
        }

        var slash = at.Inner.LastIndexOf('/');
        var name = BayWire.UnescapeName(at.Inner[(slash + 1)..]);
        Go(at.Place, at.Inner[..Math.Max(slash, 0)], name.Length == 0 ? [] : [name], TimeSpan.Zero);
        _asked = name.Length == 0 ? null : (at.Place, at.Inner[..Math.Max(slash, 0)], name);
        return true;
    }

    /// <summary>
    /// Opens a folder of the place shown, by its path there (<see cref="FolderCrumb.Inner"/>). Where the one left is below it, the folder on
    /// the way there is selected.
    /// </summary>
    public void Open(string inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        if (_context is not null && _place is { } place && !JobHolds())
        {
            Go(place, inner, ChildOnTheWay(inner, _inner) is { } child ? [child] : [], TimeSpan.Zero);
        }
    }

    /// <summary>A double-click or Enter on a row: a folder opens; a file doesn't, and the footer says why.</summary>
    public void Open(FolderRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (_folder is not { } folder)
        {
            return;
        }

        if (row.IsFolder)
        {
            Open(folder.Inner.Length == 0 ? row.Entry.Wire : folder.Inner + "/" + row.Entry.Wire);
        }
        else
        {
            Say(FolderPane.OpenFile(row));
        }
    }

    /// <summary>Up, Backspace and Alt+Up: the folder above, or the footer says why there is none.</summary>
    public void Up()
    {
        if (Actions.UpOff is { } off)
        {
            Say(off);
        }
        else
        {
            Open(_inner[..Math.Max(_inner.LastIndexOf('/'), 0)]);
        }
    }

    /// <summary>Opens or folds the row of the PS2's own partitions.</summary>
    public void Fold(bool open)
    {
        if (_ownOpen != open)
        {
            _ownOpen = open;
            ShowPlaces();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>A header or a Sort by item (<see cref="FolderSort.Choose"/>).</summary>
    public void SortBy(FileColumn column)
    {
        _sort = _sort.Choose(column, _place);
        MakePane();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The names selected in the list now.</summary>
    public void Select(IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        _selected = names;
        _said = null;
        SelectAgain();
    }

    /// <summary>A line in the footer until something else is selected or opened: why a key did nothing, as a tooltip is no help to the keyboard.</summary>
    public void Say(string line) => Say(line, ofDrop: false);

    private void Say(string line, bool ofDrop)
    {
        (_said, _saidOfDrop) = (line, ofDrop);
        ActionsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Stops the read a person waits for; the rooms are read on. The rows of a folder that was read again stay, said to be from before, and
    /// are read again as the tab is shown next. Without such a read it stops waiting for the look at the hard disk's list
    /// (<see cref="CheckList"/>).
    /// </summary>
    public void Cancel()
    {
        var (list, folder) = (_listRun is not null, _folderRun is not null);
        if (!list && !folder && _look is not null)
        {
            LeaveLook();
            Changed?.Invoke(this, EventArgs.Empty);
            return;
        }

        StopList();
        StopFolder();
        _owed |= list;
        _notRead |= list;
        if ((list || folder) && _folder is null)
        {
            ShowNone(NoFolder.Cancelled(_place, _inner));
            return;
        }

        if (folder)
        {
            _touched = true;
            Say(FilesTexts.RowsFromBefore);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// "Check it…": looks at the hard disk's list of games, which its own error kept from being read (<see cref="CanCheckList"/>). It may take
    /// minutes, and once asked Loadout Bay answers nobody else until it is done, so it keeps Loadout Bay's turn until then, also after
    /// <see cref="Cancel"/> and beside a Connect. Only its answer says whether the list can be repaired. Loadout never looks unasked.
    /// </summary>
    public void CheckList()
    {
        if (CanCheckList)
        {
            Begin(LookAtListAsync());
        }
    }

    /// <summary>The bar's buttons that only close it: OK on news that were read, Not now on a card nobody can tell. False for one that needs a job.</summary>
    public bool Answer(FilesFind find, FindAction action)
    {
        ArgumentNullException.ThrowIfNull(find);
        switch (action)
        {
            case FindAction.Ok:
                _putRights.Answered(find);
                return true;
            case FindAction.NotNow:
                _putRights.Declined(find);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Closing Loadout: every read stops.</summary>
    public void Dispose()
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        _putRights.Found -= OnFound;
        StopReads();
        _closing.Cancel();
        _closing.Dispose();
        _context = null;
    }

    // ---- The reads ----

    // A person asked for a place, a folder or a file: that goes before the place a job on the hard disk would open once the places are read, and
    // before a file asked for earlier. What the job found out of the disk's list stays.
    private void AskedFor()
    {
        _asked = null;
        if (_disk is { } disk)
        {
            _disk = disk with { Opens = null, Removed = null };
        }
    }

    // Without the places nothing is read: they are read first, now if nothing reads them, and the place asked for last opens then.
    private void Go(Place place, string inner, IReadOnlyList<string> select, TimeSpan wait)
    {
        Left?.Invoke(this, EventArgs.Empty);
        _after = null;
        AskedFor();
        if (_places is not null)
        {
            Begin(OpenAsync(place, inner, select, wait, keep: false));
            return;
        }

        (_place, _inner, _rowKey, _selected, _another) = (place, inner, null, select, false);
        if (_listRun is null)
        {
            Begin(ReadPlacesAsync());
        }
        else
        {
            ShowNone(Awaited);
        }
    }

    // The partitions and card slots; then the folder to open, and each place's room.
    private async Task ReadPlacesAsync()
    {
        StopReads();
        (_owed, _notRead, _stick) = (false, false, null);
        using var run = new CancellationTokenSource();
        _listRun = run;
        ShowNone(Awaited);
        Begin(TellSlowAsync(run));
        var context = _context!;
        PlacesRead read;
        try
        {
            using var held = await _turn.TakeAsync(BayUse.Files, Waits(run), run.Token).ConfigureAwait(true);
            using var bay = await ConnectAsync(context, run.Token).ConfigureAwait(true);
            read = await FilesReader.ReadListAsync(bay, context.Setup, null, run.Token).ConfigureAwait(true);
        }
        catch (Exception) when (_listRun != run)
        {
            return;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Stop(ref _listRun);
            _notRead = true;
            Failed("the PS2's places", ex);
            if (!IsOfAnotherPs2(ex))
            {
                ShowNone(NotRead(ex, NoFolder.PlacesNotRead));
            }

            return;
        }

        if (_listRun != run)
        {
            return;
        }

        Stop(ref _listRun);
        var disk = _disk;
        _disk = null;
        if (read.ListUnread && disk is { List: { State: not BayPartitionListState.Whole } list })
        {
            read = read with { ListUnread = false, BrokenList = list };
        }

        _places = read;
        Bar = FindsBar.Of(_putRights.FindsOf(read.ConsoleKey));
        ShowPlaces();
        GoAfterDisk(read, disk);
        OpenFirst(read);
        Begin(ReadRoomsAsync());
        if (read.ListUnread && _after is null && disk is null)
        {
            ListSaid?.Invoke(this, FilesTexts.ListNotRead);
        }
    }

    // After a job on the hard disk: its new partition, or in place of the one that went the next place there is.
    private void GoAfterDisk(PlacesRead read, (Place? Opens, Place? Removed, IReadOnlyList<Place> Before, BayPartitionCheck? List)? disk)
    {
        if (disk is not { } now)
        {
            return;
        }

        var opens = now.Opens;
        if (opens is null && now.Removed is { } gone && _place == gone && ShownRow is null)
        {
            var at = now.Before.ToList().IndexOf(gone);
            bool Is(Place place) => Places.Any(row => row.Place == place && row.Card is null);
            opens = now.Before.Skip(at + 1).FirstOrDefault(Is) ?? now.Before.Take(Math.Max(at, 0)).LastOrDefault(Is) ?? PlacesPane.Opens(read, _context!, null);
        }

        if (opens is not null)
        {
            (_place, _inner, _rowKey, _selected, _another) = (opens, string.Empty, null, [], false);
        }
    }

    // The place shown before the places were read again, or asked for meanwhile, and where it is gone or empty by now its card; else the
    // place the tab opens.
    private void OpenFirst(PlacesRead read)
    {
        if (_another || (_place is null && _rowKey is null))
        {
            var opens = PlacesPane.Opens(read, _context!, _place);
            (_another, _place, _inner, _rowKey, _selected) = (false, opens, string.Empty, null, []);
        }

        switch (ShownRow)
        {
            case null when _place is { } gone:
                ShowNone(NoFolder.Gone(gone));
                break;
            case null:
                // It was the row in place of the partitions, which are listed now.
                _rowKey = null;
                OpenFirst(read);
                break;
            case { Card: not null } row:
                ShowNone(NoFolder.Of(row));
                break;
            default:
                // Its own row, or the folded one it is in.
                Begin(OpenAsync(_place!, _inner, _selected, TimeSpan.Zero, keep: false));
                break;
        }
    }

    // One folder, in place of the one shown, or with keep beside it until it is read. Only the last one asked for shows.
    private async Task OpenAsync(Place place, string inner, IReadOnlyList<string> select, TimeSpan wait, bool keep)
    {
        StopFolder();
        using var run = new CancellationTokenSource();
        var over = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        (_folderRun, _folderOver) = (run, over);
        try
        {
            await OpenAsync(run, place, inner, select, wait, keep).ConfigureAwait(true);
        }
        finally
        {
            over.TrySetResult();
        }
    }

    private async Task OpenAsync(CancellationTokenSource run, Place place, string inner, IReadOnlyList<string> select, TimeSpan wait, bool keep)
    {
        var context = _context!;
        if (!keep)
        {
            (_place, _inner, _rowKey, _selected, _another) = (place, inner, null, select, false);
            _ownOpen = PlacesPane.OwnOpen(_places, context, place, _ownOpen);
            ShowNone(NoFolder.Reading(place, inner));
        }

        FolderRead folder;
        FolderKnown known;
        try
        {
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, _clock, run.Token).ConfigureAwait(true);
            }

            Begin(TellSlowAsync(run));
            BayBrowse? top = null;
            using (await _turn.TakeAsync(BayUse.Files, Waits(run), run.Token).ConfigureAwait(true))
            using (var bay = await ConnectAsync(context, run.Token).ConfigureAwait(true))
            {
                folder = await FilesReader.ReadFolderAsync(bay, place, inner, run.Token).ConfigureAwait(true);
                if (FolderPane.NeedsTop(folder, context))
                {
                    top = (await FilesReader.ReadFolderAsync(bay, place, folder.Inner.Split('/')[0], run.Token).ConfigureAwait(true)).Browse;
                }
            }

            known = await KnownOfAsync(folder, context).ConfigureAwait(true) with { Top = top };
        }
        catch (Exception) when (_folderRun != run)
        {
            // Another folder was opened, or the page reads the PS2 again.
            return;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Stop(ref _folderRun);
            Failed(FilesTexts.FolderName(place, inner), ex);
            if (IsOfAnotherPs2(ex))
            {
                return;
            }

            ShowNone(NotRead(ex, failure => NoFolder.NotRead(place, inner, failure)));
            if (ex is LoadoutBayException { Status: BayWire.StatusNoDevice })
            {
                // Its row still tells the room of a stick or card that isn't there any more.
                ReadRoomsAgain([place]);
            }

            return;
        }

        if (_folderRun != run)
        {
            return;
        }

        Stop(ref _folderRun);

        // A name another tab has may be in another case than the stick's own.
        var there = folder.Browse.Entries.Select(entry => entry.Name).ToHashSet(FileNames.Same(folder.Place));
        (_folder, _inner, _known, _versions, _said) = (folder, folder.Inner, known, null, null);
        _ownChanges.Clear();
        _othersChanged = false;
        _selected = [.. _selected.Select(name => there.TryGetValue(name, out var its) ? its : null).OfType<string>()];
        var another = folder.Swapped || (_stick is { } last && place == Place.Stick && folder.Mark != PlaceMark.None && folder.Mark != last);
        _stick = place == Place.Stick && folder.Mark != PlaceMark.None ? folder.Mark : _stick;
        if (another)
        {
            // The room its row has is the last stick's.
            _places = _places!.Without(place);
            ShowPlaces();
        }

        MakePane();
        var job = _after;
        _after = null;
        if (job is { Shown: { Folder: { } was } shown, Result: var result } && (was.Place, was.Inner) == (folder.Place, folder.Inner)
            && (_selected.Count == 0 || (result?.Select is { } named && there.Contains(named))))
        {
            _selected = FolderPane.SelectAfter(shown.Rows, shown.Selected, Pane.Rows, result) is { } next ? [next] : [];
            SelectAgain();
        }

        if (_asked is { } asked)
        {
            // Of another folder than the one it was asked for in, this says nothing.
            _asked = null;
            if ((asked.Place, asked.Inner) == (place, inner) && !there.Contains(asked.Name))
            {
                Say(FilesTexts.NotThere(BayWire.NameText(asked.Name), folder.Place, folder.Inner));
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
        if (job is null && FilesTexts.FolderNews(folder) is { } news)
        {
            FolderSaid?.Invoke(this, news);
        }

        if (another)
        {
            Begin(ReadRoomsAsync());
        }
    }

    // A connection for a read of the page's PS2: another one that answers at its address by now has none of its files, so nothing of it is
    // read. One that can't tell which it is, as while it installs a game, is read: what is asked of it next says what there is to say. A change is
    // stricter (FilesJobs.ConnectAsync, by ListedPs2), as a read of the wrong PS2 costs nothing there.
    private async Task<LoadoutBayClient> ConnectAsync(FilesContext context, CancellationToken cancellationToken)
    {
        var bay = await _connect(context.Setup.Host, cancellationToken).ConfigureAwait(true);
        try
        {
            Answered?.Invoke(this, bay.Hello.Version);
            if (context.Setup.Info.ConsoleKey is { Length: > 0 } key && await KeyOfAsync(bay, cancellationToken).ConfigureAwait(true) is { Length: > 0 } now
                && !string.Equals(key, now, StringComparison.OrdinalIgnoreCase))
            {
                throw new AnotherPs2Exception(Ps2Texts.AnswersAt(context.Setup.Host, now, key));
            }

            return bay;
        }
        catch
        {
            bay.Dispose();
            throw;
        }
    }

    private static async Task<string?> KeyOfAsync(LoadoutBayClient bay, CancellationToken cancellationToken)
    {
        try
        {
            return (await bay.GetConsoleInfoAsync(cancellationToken).ConfigureAwait(true)).ConsoleKey;
        }
        catch (LoadoutBayException ex) when (!Ps2CardReader.Lost(ex))
        {
            return null;
        }
    }

    // Another PS2 answered: nothing read of the last one stands for it, until the page connects to it. A job that found it out has said so already, in
    // the page's news: the page says the same.
    private bool IsOfAnotherPs2(Exception ex)
    {
        if (ex is not AnotherPs2Exception other)
        {
            return false;
        }

        StopReads();
        (_places, _notRead, _touched) = (null, true, false);
        ShowNone(NoFolder.AnotherPs2(_otherToldBy ?? FilesTexts.AnotherPs2ForDisk(other.Answers)));
        return true;
    }

    private sealed class AnotherPs2Exception(string answers) : LoadoutBayException(answers + ".")
    {
        public string Answers { get; } = answers;
    }

    // ---- The look at the hard disk's list ----

    private async Task LookAtListAsync()
    {
        using var run = new CancellationTokenSource();
        (_look, _lookAsked, _lookLeft, _lookWaits) = (run, false, false, null);
        Changed?.Invoke(this, EventArgs.Empty);
        CardNews? news = null;
        try
        {
            using var held = await _turn.TakeAsync(BayUse.Files, LookWaits(run), run.Token).ConfigureAwait(true);
            using var bay = await ConnectAsync(_context!, run.Token).ConfigureAwait(true);

            // From here on nothing stops it: a connection closed now would leave Loadout Bay looking, and answering nobody.
            (_lookAsked, _lookWaits) = (true, null);
            Changed?.Invoke(this, EventArgs.Empty);
            var check = await FilesReader.LookAtListAsync(bay, _closing.Token).ConfigureAwait(true);
            if (check.Reason.Length > 0)
            {
                _log.Add("The hard disk's list of games and partitions: " + check.Reason);
            }

            // Taken in the turn, before the rooms go on from the places as they are.
            news = Looked(check);
        }
        catch (Exception) when (_look != run || _closed)
        {
            return;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Failed("the hard disk's list of games", ex);
            news = IsOfAnotherPs2(ex) ? null : FilesTexts.LookFailed(ex as LoadoutBayException ?? new LoadoutBayException(ex.Message, inner: ex));
        }
        finally
        {
            if (_look == run)
            {
                (_look, _lookWaits) = (null, null);
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }

        // Without places the page shows another read, or none.
        if (news is not null && _places is not null)
        {
            ListSaid?.Invoke(this, news);
        }
    }

    // The look's answer in the places, and the news of a list that is whole: a damaged one's come with its row (TakePlaces).
    private CardNews? Looked(BayPartitionCheck check)
    {
        if (_places is not { ListUnread: true } places)
        {
            return null;
        }

        var whole = check.State == BayPartitionListState.Whole;
        TakePlaces(places with { ListUnread = false, BrokenList = whole ? null : check });
        return whole ? FilesTexts.ListIsWhole : null;
    }

    private TurnWait LookWaits(CancellationTokenSource run) => new(
        null,
        holder =>
        {
            if (_look == run)
            {
                _lookWaits = holder;
                Changed?.Invoke(this, EventArgs.Empty);
            }
        },
        _clock);

    // Cancel, or a read of the page's own: a look Loadout Bay wasn't asked for yet is none; one it was asked for goes on alone.
    private void LeaveLook()
    {
        if (_lookAsked)
        {
            _lookLeft = true;
        }
        else
        {
            var look = _look;
            _look = null;
            look?.Cancel();
        }
    }

    // What this PC's records say of the folder, off this thread. Records that can't be read cost only their marks.
    private async Task<FolderKnown> KnownOfAsync(FolderRead folder, FilesContext context)
    {
        try
        {
            return await Task.Run(() => FolderKnown.Read(folder, context, _copies)).ConfigureAwait(true);
        }
        catch (PcCopyException ex)
        {
            _log.Add("Loadout couldn't read its records of the files on the PS2: " + ex.Message);
            return FolderKnown.Nothing;
        }
    }

    // Each place's room as it comes: whoever wants Loadout Bay meanwhile has it at once, and this goes on after it with what is left.
    private async Task ReadRoomsAsync()
    {
        StopRooms();
        if (_places is null)
        {
            return;
        }

        using var run = new CancellationTokenSource();
        _roomsRun = run;
        var context = _context!;
        var progress = new Progress<PlacesRead>(read =>
        {
            if (_roomsRun == run)
            {
                TakePlaces(read);
            }
        });
        while (_roomsRun == run)
        {
            PlacesRead? read;
            try
            {
                read = await ReadRoomsOnceAsync(run, context, progress).ConfigureAwait(true);
            }
            catch (Exception) when (_roomsRun != run)
            {
                return;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Failed("the free room of the PS2's places", ex);
                if (IsOfAnotherPs2(ex))
                {
                    return;
                }

                read = _places!.GivenUp();
            }

            if (read is not null && _roomsRun == run)
            {
                // First, so that a line of its progress still on its way comes too late.
                Stop(ref _roomsRun);
                TakePlaces(read);
            }
        }
    }

    // The rest in one turn; null when it gave way.
    private async Task<PlacesRead?> ReadRoomsOnceAsync(CancellationTokenSource run, FilesContext context, IProgress<PlacesRead> progress)
    {
        using var held = await _turn.TakeInBackgroundAsync(BayUse.Files, run.Token).ConfigureAwait(true);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(run.Token, held.Wanted);
        try
        {
            using var bay = await ConnectAsync(context, stop.Token).ConfigureAwait(true);
            return await FilesReader.ReadRoomsAsync(bay, context.Setup, _places!, progress, stop.Token).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is OperationCanceledException or LoadoutBayException && held.Wanted.IsCancellationRequested && !run.IsCancellationRequested)
        {
            return null;
        }
    }

    private void ReadRoomsAgain(IReadOnlyList<Place> places)
    {
        _places = _places!.Again(places);
        Begin(ReadRoomsAsync());
    }

    private void ReadTouched(IReadOnlyList<Place>? changed = null)
    {
        var opl = (_places!.Disk?.Partitions ?? []).Select(Place.OfPartition).OfType<Place>().Where(place => PlacesPane.IsOpl(place, _context!));
        ReadAgain([.. new[] { Place.Card(0), Place.Card(1) }.Concat(opl).Union(changed ?? [])]);
    }

    // The folder shown, its rows standing until it is read, and the rooms of these places.
    private void ReadAgain(IReadOnlyList<Place> places)
    {
        _touched = false;
        if (_folder is { } folder)
        {
            Begin(OpenAsync(folder.Place, folder.Inner, _selected, TimeSpan.Zero, keep: true));
        }

        ReadRoomsAgain(places);
    }

    // The places as far as they are read by now.
    private void TakePlaces(PlacesRead read)
    {
        var (before, row) = (_places!, ShownRow);
        _places = read;
        ShowPlaces();
        var reads = _folderRun is not null || _folder is not null;
        if (!reads && row is { Card: { } card } && Same(card, _none.Card) && ShownRow is { } now && !Same(card, now.Card))
        {
            // The row whose card is shown says something else now: the disk's list was looked at, or a stick is there after all.
            OpenFirst(read);
        }
        else if (_place is { } place && PlacesPane.Room(place, before) != PlacesPane.Room(place, read))
        {
            MakePane();
        }

        Changed?.Invoke(this, EventArgs.Empty);
        if (before.BrokenList is null && read.BrokenList is { } broken)
        {
            ListSaid?.Invoke(this, FilesTexts.ListDamaged(broken));
        }
    }

    private static bool Same(SetupCard card, SetupCard? other) => other is not null && (card.Headline, card.Detail) == (other.Headline, other.Detail);

    // Says that it reads once that takes a while, and lets Cancel stop it once it takes longer.
    private async Task TellSlowAsync(CancellationTokenSource run)
    {
        var token = run.Token;
        try
        {
            await Task.Delay(SaidAfter, _clock, token).ConfigureAwait(true);
            if (IsAwaited(run))
            {
                _slow = true;
                Changed?.Invoke(this, EventArgs.Empty);
            }

            await Task.Delay(CancelAfter - SaidAfter, _clock, token).ConfigureAwait(true);
            if (IsAwaited(run))
            {
                _long = true;
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (OperationCanceledException)
        {
            // It ended.
        }
    }

    private TurnWait Waits(CancellationTokenSource run) => new(
        null,
        holder =>
        {
            if (IsAwaited(run))
            {
                _waitsFor = holder;
                Changed?.Invoke(this, EventArgs.Empty);
            }
        },
        _clock);

    // Whether a read is one a person waits for now.
    private bool IsAwaited(CancellationTokenSource run) => _listRun == run || _folderRun == run;

    private void StopReads()
    {
        StopList();
        StopFolder();
        StopRooms();
        if (!_lookAsked)
        {
            LeaveLook();
        }
    }

    private void StopList() => Stop(ref _listRun);

    private void StopFolder()
    {
        Stop(ref _versionsRun);
        Stop(ref _folderRun);
    }

    private void StopRooms() => Stop(ref _roomsRun);

    // A read is stopped, or is over: its field is empty before it hears of it, so whatever it still says comes too late.
    private void Stop(ref CancellationTokenSource? run)
    {
        var stopped = run;
        run = null;
        if (_listRun is null && _folderRun is null)
        {
            (_slow, _long, _waitsFor) = (false, false, null);
        }

        stopped?.Cancel();
    }

    // A read on its own: what it doesn't handle is told, never lost.
    private async void Begin(Task read)
    {
        try
        {
            await read.ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Unexpected?.Invoke(this, ex);
        }
    }

    // ---- What is shown ----

    // What stands there while the places are read: the folder that opens then, or none is known yet.
    private NoFolder Awaited => _place is { } place && !_another ? NoFolder.Reading(place, _inner) : NoFolder.ReadingPlaces;

    // Why nothing was read; for a Loadout Bay too old, the card that updates it, in place of the whole tab.
    private NoFolder NotRead(Exception ex, Func<LoadoutBayException, NoFolder> card)
    {
        TooOld = ex is LoadoutBayException { NeedsNewerBay: true };
        return TooOld ? NoFolder.TooOld(_ourVersion) : card(ex as LoadoutBayException ?? new LoadoutBayException(ex.Message, inner: ex));
    }

    private void ShowNone(NoFolder none)
    {
        _none = none;
        (_folder, _versions, _said) = (null, null, null);
        if (_places is null)
        {
            Bar = null;
        }

        ShowPlaces();
        MakePane();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void ShowPlaces()
    {
        Places = _context is null || TooOld ? [] : PlacesPane.Rows(_places, _context, _ownOpen, Time, reading: !_notRead);
        Heading = PlacesPane.Heading(_places, reading: !_notRead);
    }

    private void MakePane()
    {
        Pane = _folder is { } folder
            ? FolderPane.Of(
                folder, _places!, _context!, _known with { Sort = _sort, Finds = _putRights.FindsOf(_places!.ConsoleKey), Administrator = _administrator, Time = Time, MenuOff = path => MenuOff(path), Opl = Held })
            : FolderPane.Without(_none, _places);
        SelectAgain();
    }

    private void SelectAgain()
    {
        Stop(ref _versionsRun);
        Actions = Pane.Select([.. _selected], _busy, _versions);
        ActionsChanged?.Invoke(this, EventArgs.Empty);
        if (Actions.LooksFor is { } name && _folder is { } folder)
        {
            Begin(LookForVersionsAsync(folder, name));
        }
    }

    // The earlier versions of the one file selected, looked for off this thread once the selection stands.
    private async Task LookForVersionsAsync(FolderRead folder, string name)
    {
        using var run = new CancellationTokenSource();
        _versionsRun = run;
        try
        {
            await Task.Delay(VersionsAfter, _clock, run.Token).ConfigureAwait(true);
            var context = _context!;
            var versions = await Task.Run(() => ReadVersions(folder, name, context, _copies, Time)).ConfigureAwait(true);
            if (_versionsRun == run)
            {
                _versions = versions;
                SelectAgain();
            }
        }
        catch (OperationCanceledException)
        {
            // Something else is selected.
        }
        finally
        {
            // However it ended: nothing may stop a run that is over.
            _versionsRun = _versionsRun == run ? null : _versionsRun;
        }
    }

    private void OnFound(object? sender, EventArgs e)
    {
        if (_places is { } places)
        {
            Bar = FindsBar.Of(_putRights.FindsOf(places.ConsoleKey));
            MakePane();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    // The name of the folder in `inner` through which `from` is reached; null where that isn't below it.
    private static string? ChildOnTheWay(string inner, string from)
    {
        var above = inner.Length == 0 ? string.Empty : inner + "/";
        return from.Length > above.Length && from.StartsWith(above, StringComparison.Ordinal) ? BayWire.UnescapeName(from[above.Length..].Split('/')[0]) : null;
    }

    private void Failed(string what, Exception ex)
    {
        _log.Add("Loadout couldn't read " + what + ": " + LoadoutBayException.LogTextOf(ex));
        if (ex is LoadoutBayException { NeedsNewerBay: false } failure and not AnotherPs2Exception && Ps2CardReader.Lost(failure))
        {
            Answered?.Invoke(this, null);
        }
    }
}

/// <summary>What the Files tab shows as a job of it begins: the page's read, the folder (null for none) with the names selected in it, and its rows in the list's order.</summary>
public sealed record FilesShown(FilesContext Context, FolderRead? Folder, IReadOnlyList<string> Selected, IReadOnlyList<FolderRow> Rows)
{
    /// <summary>True where the PS2 has a hard disk whose list of partitions Loadout could read: one a game can be installed on.</summary>
    internal bool HasDisk { get; init; }

    /// <summary>The USB stick a folder was read from last, whatever is shown now; null for none since the places were read.</summary>
    internal PlaceMark? Stick { get; init; }

    /// <summary>Where the folder is from before the last change of a memory card: the names in it the tab's jobs changed since; null where it is as read last.</summary>
    internal IReadOnlySet<string>? OwnChanges { get; init; }

    /// <summary>Whether another tab or page changed the card since, too.</summary>
    internal bool OthersChanged { get; init; }
}
