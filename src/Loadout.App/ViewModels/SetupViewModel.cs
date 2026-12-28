using System.ComponentModel;
using System.Globalization;
using System.Windows.Input;
using System.Windows.Threading;
using Loadout.Apps;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;
using Loadout.Setup;

namespace Loadout.App;

/// <summary>
/// A tab of PS2 Setup as its frame sees it (OPL's settings, the Start-up menu, Memory cards, Files): the changes it keeps on this
/// PC until Save, for the amber dot after its name and the questions before they are left, read over or dropped (Memory
/// cards and Files keep none). It raises PropertyChanged for <see cref="Changes"/> whenever they change.
/// </summary>
public interface ISetupTab : INotifyPropertyChanged
{
    /// <summary>
    /// Its changes not saved yet; 0 for none. This count alone decides whether the tab has changes: the dot, and whether
    /// leaving, closing or reading again asks first.
    /// </summary>
    int Changes { get; }

    /// <summary>
    /// The Start-up menu tab's changes by menu, each with its title ("Free HDBoot's menu", 2), which only name them in
    /// the questions (none named, the changes count as "the start-up menu"'s); none for OPL's settings.
    /// </summary>
    IReadOnlyList<(string Menu, int Changes)> ChangesByMenu => [];

    /// <summary>
    /// True while a read of the page's own keeps this tab's news, which a read otherwise gives way to: the Memory cards
    /// tab's while a card job runs; false for the others.
    /// </summary>
    bool KeepsNews => false;

    /// <summary>
    /// Drops its changes: the user chose Read again (P11) and the new read came. <see cref="SetupViewModel.SnapshotChanged"/>
    /// follows, with that read.
    /// </summary>
    void DropChanges();

    /// <summary>
    /// Connect, Connect again or F5 with this tab shown, before the page reads the PS2, and also when it reads nothing (no
    /// address, Loadout Bay busy): the Memory cards tab reads this PC's cards again then; the others need nothing.
    /// </summary>
    void Connecting()
    {
    }
}

/// <summary>
/// The PS2 Setup page's frame: the summary, the
/// tabs, Connect and Cancel, the status, the line that offers to put Loadout Bay on the hard disk, the Restore of a save
/// cut short (P12), and the empty states (P1, P2, P7). One read of the PS2 (<see cref="SetupReader.ReadAsync"/>) feeds
/// the tabs through <see cref="Snapshot"/>; OPL's settings and the Start-up menu save and restore through
/// <see cref="SaveAsync"/>, which reads the PS2 again afterwards. Files reads on connections of its own, once it is shown
/// (<see cref="FilesTabViewModel"/>). The four tabs always show, as Memory cards lists this PC's cards without a PS2; OPL's settings and the Start-up menu show the empty state's card inside the tab until a read
/// is shown (<see cref="HasRead"/>). Loadout Bay serves one connection at a time, so the page holds none while it is idle
/// and reads nothing while a game installs or Installed Games reads (P8, P9). <see cref="SetupTexts"/> holds the words.
/// </summary>
public sealed partial class SetupViewModel : ObservableObject, IDisposable
{
    private const int TabCount = 4;

    // The Memory cards tab's place and the Files tab's; OPL's settings is 0, the Start-up menu 1.
    private const int CardsIndex = 2;
    private const int FilesIndex = 3;

    private const string UnsavedHelp = "Has changes that aren't saved yet";

    private readonly Func<string> _hostFor;
    private readonly OperationLog _log;
    private readonly LoaderFileStore _hashes;
    private readonly FollowedAppStore _followed;
    private readonly Func<bool> _installing;
    private readonly Func<bool> _reading;
    private readonly Func<bool> _appsBusy;
    private readonly Func<Task<PageStatus?>> _updateBay;

    // What the last Update Loadout Bay came to where it wasn't updated or not saved, for the read after it; null for nothing.
    private PageStatus? _updateNews;
    private readonly Func<Action<PageStatus>, Task<PutBayOutcome?>> _putBayOnDisk;
    private readonly BayFinder _finder;
    private readonly Action<string, BayConsoleInfo> _connected;
    private readonly BayTurn _turn;
    private Loadout.Files.FilesPutRights? _filesPutRights;
    private Loadout.Files.OplMoveLook? _oplLook;
    private ElfHashCache _elfHashes = new();

    // The PS2 the hashes are of: another at the same address has files of its own under the same paths.
    private ListedPs2? _elfHashesPs2;
    private CancellationTokenSource? _work;

    // The wait for Loadout Bay's turn, while the page waits with Cancel, which stops it.
    private CancellationTokenSource? _turnWait;
    private PageStatus _before = PageStatus.Idle(string.Empty);
    private bool _noCancel;
    private Mode _mode = Mode.NotConnected;
    private SetupSnapshot? _snapshot;
    private StartupMenuSet? _menus;
    private bool _finding;
    private bool _updatingBay;
    private bool _puttingBay;

    // True from P7's Update Loadout Bay until the read after it ends, or no read is to come: the card says Loadout Bay
    // is being updated, with no button, in place of P2's or P7's.
    private bool _afterUpdate;

    // True while a save or a restore writes to the PS2 (SetupSaver.SaveAsync), which closing Loadout would cut short.
    private bool _saving;

    // True while the page's work is the Memory cards tab's card job (BeginCardJob), whose Cancel has its own tooltip.
    private bool _cardWork;

    // The same for the Files tab's job (BeginFilesJob).
    private bool _filesWork;

    // A job of the Files tab changed OPL's partition, and the PS2 couldn't be read after it.
    private bool _forgetsRead;

    // The page reads the PS2 again by itself (ReadOplAgainAsync): a warning of the automatic backup's comes back after it.
    private bool _keepsBefore;

    // The page opens and connects by itself, right after another page did (Opened).
    private bool _opens;

    // The read after the last save or restore failed: the news shown next says the page is from before.
    private bool _stale;

    // OPL's partition changed after the read shown was made, or a change of it was cleared up (OplChanged).
    private bool _oplIsOld;

    // The OPL tab's words for its changes a read dropped (OplTexts.Dropped), which the status after that read says once.
    private string? _dropped;

    // The PS2 of the last read shown, whose the tabs' changes are, also once a Loadout Bay too old for the page took that read away.
    private ListedPs2? _madeFor;

    // When the read the page shows was made, for "The page shows what Loadout read at 10:12".
    private DateTimeOffset? _readAt;

    // The version of the Loadout Bay too old for PS2 Setup (P7), or for the Memory cards tab while the other tabs work
    // (its M3), which Update Loadout Bay replaces.
    private string _theirVersion = string.Empty;

    // Each tab's last news (a save, a restore and how it ended, a card job), by the tab's place: the status shows the news
    // of the tab shown, so one tab never shows another's; none after a read of the page's own (but a tab's that keeps its
    // news, ISetupTab.KeepsNews), or once a new edit came after Ok news.
    private readonly PageStatus?[] _news = new PageStatus?[TabCount];

    // The saves cut short found at a Connect, oldest first; the address they were found through; and whether this page's
    // own read found them (on its connection, so they are of the PS2 the page shows) or another page's Connect did.
    private List<CutShortFind> _cutShort = [];
    private string _cutShortHost = string.Empty;
    private bool _cutShortFromRead;
    private PageStatus _status;
    private string _summary = string.Empty;
    private int _tab;

    // Memory cards or Files have shown something of their own in the status since the tab was opened, so the panel keeps its room.
    private bool _statusStays;

    private ISetupTab? _oplTab;
    private ISetupTab? _menuTab;
    private ISetupTab? _cardsTab;
    private ISetupTab? _filesTab;

    // Whose news the status shows now: the page's own (NoOwner), a tab's news (its place), or the automatic backup's
    // (AutoOwner), from when it is shown until anything else is: a token, as Status is set by value, so its reference can't
    // tell (C15-8); whose the status a run of the page's own began over was; and whether the backup's run is under way,
    // which Cancel stops while nothing of the page's own runs.
    private const int NoOwner = -1;
    private const int AutoOwner = TabCount;
    private int _ownerNow = NoOwner;
    private int _beforeOwner = NoOwner;
    private bool _autoRuns;

    // The news the automatic backup's last warning went after (M2), and the status that made; null before any.
    private (PageStatus Kept, PageStatus Shown)? _appended;

    // The page's own busy line (P8, P9, the Apps page's), left in the status by a refusal while Loadout Bay is busy, and what
    // it stands for: it goes once that ends. A page's own warning all the same.
    private const int BusyOwner = TabCount + 1;
    private Loadout.Setup.BayBusy _busyShown;

    // The Loadout Bay that answered since the page's read, on any page, by its version, null for the read's own; and whether the last thing
    // that asked it found it gone (BayAnswered). What the page says of its read goes by both.
    private string? _bayVersion;
    private bool _bayLost;

    // That this page's last read got no answer: while it stands, going back to the page asks nothing by itself.
    private NoAnswerAt? _noAnswer;

    // The last read found the PS2 changing OPL's partition, while the page shows no read.
    private bool _oplRuns;

    // Whether the cards say so as they stand (ReadsAfterOplMayChange).
    private bool _readsAfterOpl;

    // When the line that changes wait on the Files tab may stand over the status.
    private readonly Loadout.Files.FindsLine<PageStatus> _findsLine = new();

    // The Memory cards tab's news that came by itself (a drive's card put right as it was plugged in): kept as that tab's
    // news through the page's reads until it was shown while PS2 Setup was the page shown, or newer news of that tab
    // replaces it, and whether it was shown so yet. Once seen, it is that tab's news as any other's (C15-10).
    private bool _cardNewsKept;
    private bool _cardNewsSeen = true;

    // Whether the Files tab's news were on the screen yet.
    private bool _filesNewsSeen;
    private bool _pageShown;

    // A wait for the moment of the Memory cards tab's news before what was held follows it (AfterCardNews), how long that news
    // has been on screen, and the timer that counts it, which runs only while one waits.
    private (PageStatus? Follows, TimeSpan Moment, Action Then)? _after;
    private TimeSpan _afterShown;
    private DispatcherTimer? _afterTimer;
    private static readonly TimeSpan AfterTick = TimeSpan.FromMilliseconds(250);

    // The Memory cards tab, which the page's read also reads the PS2's cards for.
    private readonly CardsTabViewModel _cards;

    // The Files tab, which reads by itself what the page's read tells it of.
    private readonly FilesTabViewModel _files;

    // What "Show in Files" asked for before the page read that PS2.
    private (string Path, ListedPs2? Ps2)? _toShowInFiles;

    /// <summary>
    /// The page, wired as the Apps page is: the PS2's address in Settings; the questions (a yes or no, a picker with its
    /// text, a line of text, an item of a list); the log; the stores of the apps' ELF hashes, of the GitHub projects this
    /// PC follows, and of the copies on this PC and the notes of writes; whether a game installs on the PS2, Installed
    /// Games reads, or the Apps page uses Loadout Bay; Installed Games' Connect, which offers this Loadout's Loadout Bay;
    /// the Apps page's Put Loadout Bay on the hard disk…, given a way to show its busy lines and giving how it ended (null
    /// when it stopped at its question); the count of the hard disk's games once Installed Games has it; Find the PS2's way to
    /// set the address; the way to the Apps page; and what follows a Connect's read, given its address and the console's
    /// setup (the automatic backup); and what the Memory cards tab and the Files tab are made with.
    /// </summary>
    public SetupViewModel(
        Func<string> hostFor,
        Func<Question, bool> confirm,
        Func<Question, QuestionAnswer?> answer,
        Func<Question, string?> askText,
        Func<Question, int?> choose,
        OperationLog log,
        LoaderFileStore hashes,
        FollowedAppStore followed,
        SetupCopyStore copies,
        Func<bool> installing,
        Func<bool> reading,
        Func<bool> appsBusy,
        Func<Task<PageStatus?>> updateBay,
        Func<Action<PageStatus>, Task<PutBayOutcome?>> putBayOnDisk,
        Func<int?> gamesOnHardDisk,
        Action<FoundBay> useBay,
        Action showApps,
        Action<string, BayConsoleInfo> connected,
        BayTurn turn,
        CardsTabServices cards,
        FilesTabServices files)
    {
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(files);
        _turn = turn ?? throw new ArgumentNullException(nameof(turn));
        _connected = connected ?? throw new ArgumentNullException(nameof(connected));
        _hostFor = hostFor ?? throw new ArgumentNullException(nameof(hostFor));
        Confirm = OnThePs2(confirm ?? throw new ArgumentNullException(nameof(confirm)));
        Answer = OnThePs2(answer ?? throw new ArgumentNullException(nameof(answer)));
        AskText = OnThePs2(askText ?? throw new ArgumentNullException(nameof(askText)));
        ArgumentNullException.ThrowIfNull(choose);
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _hashes = hashes ?? throw new ArgumentNullException(nameof(hashes));
        _followed = followed ?? throw new ArgumentNullException(nameof(followed));
        Copies = copies ?? throw new ArgumentNullException(nameof(copies));
        _installing = installing ?? throw new ArgumentNullException(nameof(installing));
        _reading = reading ?? throw new ArgumentNullException(nameof(reading));
        _appsBusy = appsBusy ?? throw new ArgumentNullException(nameof(appsBusy));
        _updateBay = updateBay ?? throw new ArgumentNullException(nameof(updateBay));
        _putBayOnDisk = putBayOnDisk ?? throw new ArgumentNullException(nameof(putBayOnDisk));
        GamesOnHardDisk = gamesOnHardDisk ?? throw new ArgumentNullException(nameof(gamesOnHardDisk));
        ArgumentNullException.ThrowIfNull(useBay);
        _finder = new BayFinder(hostFor, confirm, choose, useBay, log);
        ShowApps = showApps ?? throw new ArgumentNullException(nameof(showApps));
        ConnectCommand = new AsyncRelayCommand(ConnectAsync);
        CancelCommand = new RelayCommand(() =>
        {
            if (_turnWait is { } wait)
            {
                wait.Cancel();
            }
            else if (_work is { } work)
            {
                work.Cancel();
            }
            else if (FilesReads)
            {
                _files!.Cancel();
            }
            else if (Looks)
            {
                _filesPutRights!.Cancel();
            }
            else if (_autoRuns)
            {
                StopAutoBackup();
            }
        });
        FindBayCommand = new AsyncRelayCommand(FindBayAsync);
        UpdateBayCommand = new AsyncRelayCommand(UpdateBayAsync, UpdateBayFailed);
        PutBayCommand = new AsyncRelayCommand(PutBayAsync);
        RestoreCutShortCommand = new AsyncRelayCommand(RestoreCutShortAsync);
        _status = NotConnectedStatus();
        OplTab = new OplTabViewModel(this);
        var menuTab = new MenuTabViewModel(this);
        MenuTab = menuTab;
        CardsTab = _cards = new CardsTabViewModel(this, cards);
        FilesTab = _files = new FilesTabViewModel(this, files);
        _cards.EmptyState.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CardEmptyState.ShowsConnect))
            {
                ConnectLooksChanged();
            }
        };
        _files.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(FilesTabViewModel.CanCancel) or nameof(FilesTabViewModel.Look))
            {
                OnShownStatusChanged();
                OnPropertyChanged(nameof(CanCancel));
                OnPropertyChanged(nameof(CancelTip));
            }
        };

        // Another menu picked there may have no such line (FindingHere).
        menuTab.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MenuTabViewModel.StartsLeft))
            {
                OnShownStatusChanged();
            }
        };
    }

    /// <summary>Raised after each read the page shows (<see cref="Snapshot"/> is then the new one), and when it shows none any more (P7).</summary>
    public event EventHandler? SnapshotChanged;

    private enum Mode
    {
        NotConnected,
        NeedsNewerBay,
        Connected,
    }

    /// <summary>Connect, Connect again and F5: reads the PS2's setup, asking first while a tab has changes (P11).</summary>
    public ICommand ConnectCommand { get; }

    /// <summary>
    /// Stops a read; never a save or a restore, which aren't stopped halfway. While nothing of the page's own runs, it stops
    /// the automatic backup's run (<see cref="StopAutoBackup"/>).
    /// </summary>
    public ICommand CancelCommand { get; }

    /// <summary>Stops the automatic backup's run, which Cancel does while nothing of the page's own runs; MainViewModel sets it.</summary>
    public Action StopAutoBackup { get; set; } = () => { };

    /// <summary>The empty state's Find the PS2, as on the Apps page.</summary>
    public ICommand FindBayCommand { get; }

    /// <summary>P7's Update Loadout Bay: Installed Games' Connect, which offers this Loadout's Loadout Bay; then the page reads.</summary>
    public ICommand UpdateBayCommand { get; }

    /// <summary>"Put Loadout Bay on the hard disk…": the Apps page's question and flow, then the page reads again.</summary>
    public ICommand PutBayCommand { get; }

    /// <summary>P12's "Restore previous settings" or "Restore previous menu": writes back the file from before the save cut short.</summary>
    public ICommand RestoreCutShortCommand { get; }

    /// <summary>The questions, for the tabs: a yes or no (true for the confirm button).</summary>
    public Func<Question, bool> Confirm { get; }

    /// <summary>A question with a picker (and a line of text), for the tabs.</summary>
    public Func<Question, QuestionAnswer?> Answer { get; }

    /// <summary>A question that asks for a line of text (Rename…), for the tabs.</summary>
    public Func<Question, string?> AskText { get; }

    /// <summary>The count of the games on the hard disk once Installed Games has read them this session, else null.</summary>
    public Func<int?> GamesOnHardDisk { get; }

    /// <summary>Opens the Apps page (O5's "Go to Apps").</summary>
    public Action ShowApps { get; }

    /// <summary>The records of the copies on this PC and of the writes a save notes.</summary>
    public SetupCopyStore Copies { get; }

    /// <summary>Where new copies on this PC go, in Settings' files backups folder (<see cref="SetupCopies.RootIn"/>), asked for at each save.</summary>
    public required Func<string> CopiesRoot { get; init; }

    /// <summary>The Files tab's copies and records on this PC, by which a save leaves a name on the USB stick that a rename cut short holds.</summary>
    public Loadout.Files.PcCopies? PcCopies { get; init; }

    /// <summary>
    /// The Restore dialog's link for a version (<see cref="SetupRestore.FolderLink"/>): Explorer with the version's copy
    /// selected, wherever its record says it is, or the folder new copies go to opened; never a file itself. Null when
    /// neither is there.
    /// </summary>
    public QuestionLink? CopyLink(RestoreVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        if (SetupRestore.FolderLink(version, CopiesRoot()) is not { } link)
        {
            return null;
        }

        return new QuestionLink(link.Text, () =>
        {
            // Asked for, and File Explorer opened, off the UI thread.
            _ = link.Select ? ShellFolder.ShowFilesAsync([link.Path]) : ShellFolder.OpenFolderAsync(link.Path);
        });
    }

    /// <summary>The indexes of a Restore list's headings ("In conf_opl.cfg:"), which the dialog sets in the headings' weight.</summary>
    public static IReadOnlySet<int> Headings(IReadOnlyList<PreviewLine> lines) =>
        lines.Select((line, at) => (line.Kind, at)).Where(line => line.Kind == PreviewKind.Heading).Select(line => line.at).ToHashSet();

    /// <summary>The PS2 as the last read the page shows found it, which OPL's settings and the Start-up menu show and save over; null before one.</summary>
    public SetupSnapshot? Snapshot => _snapshot;

    // Whose the status is; the panel is told, as what may stand over it goes by that (ShownStatus).
    private int Owner
    {
        get => _ownerNow;
        set
        {
            if (_ownerNow != value)
            {
                _ownerNow = value;
                OnShownStatusChanged();
            }
        }
    }

    public PageStatus Status
    {
        get => _status;
        private set
        {
            // Whatever is shown now is the page's own, but where a tab's news or the automatic backup's says it is theirs.
            _ownerNow = NoOwner;
            if (value.Kind == StatusKind.Busy)
            {
                _findsLine.Began();
            }

            SetField(ref _status, value);
            OnShownStatusChanged();
            OnPropertyChanged(nameof(UpdateIsPrimary));
        }
    }

    /// <summary>The summary beside the title, in upper case: "FREE HDBOOT · OPL 1.2 BETA"; empty while nothing was read.</summary>
    public string Summary
    {
        get => _summary;
        private set => SetField(ref _summary, value);
    }

    /// <summary>"Connect" before the first read (and while Loadout Bay is too old, "Connect again"), as on the Apps page.</summary>
    public string ConnectLabel => _snapshot is null && _mode != Mode.NeedsNewerBay ? "_Connect" : "_Connect again";

    /// <summary>
    /// Amber before the first read; a plain button after it, while P7's Update Loadout Bay is the thing to do, on the way to another PS2, and beside the
    /// amber Connect of the card shown: one of them is.
    /// </summary>
    public bool ConnectIsPrimary => (_snapshot is null && _mode != Mode.NeedsNewerBay && !WaitsForOpl && Going() is null && !CardConnects) || (ShowsFilesTab && _files.WaitsForConnect);

    private bool CardConnects => ShowsEmpty ? ShowsConnectButtons : ShowsFilesTab ? _files.CardConnects : ShowsCardsTab && _cards.EmptyState.ShowsConnect && !ShowsUpdating;

    public bool ConnectIsPlain => !ConnectIsPrimary;

    /// <summary>
    /// True while a read of the PS2 is shown (not P1, P2 or P7): OPL's settings and the Start-up menu show it, and their Save
    /// and Restore go over it.
    /// </summary>
    public bool HasRead => _mode == Mode.Connected && _snapshot is not null;

    /// <summary>
    /// The empty state's card (P1, P2, P4 with no read shown, P7), inside OPL's settings and the Start-up menu while no read
    /// is shown; never on Memory cards, which lists this PC's cards then, and says itself what the PS2's cards need (M1, M3), nor on
    /// Files, whose own card says it.
    /// </summary>
    public bool ShowsEmpty => !HasRead && _tab < CardsIndex;

    /// <summary>True while the Loadout Bay that answers is too old for PS2 Setup (P7): the card offers to update it.</summary>
    public bool NeedsNewerBay => _mode == Mode.NeedsNewerBay;

    // False when Connect looks for the PS2 on the network first, as Settings has no address, which the status then says.
    private bool HasAddress => !BayFinder.ConnectLooks(_hostFor());

    public string EmptyHeadline => Card.Headline;

    public string EmptyDetail => Card.Detail;

    /// <summary>
    /// True while P7's Update Loadout Bay runs and the page then reads the PS2: the status is the one busy place
    /// (SetupTexts.Updating), and the card shows neither Connect and Find the PS2 nor Update Loadout Bay.
    /// </summary>
    public bool ShowsUpdating => _afterUpdate;

    // Not on the way to another PS2: this one's stays as it is then.
    private bool OffersNewerBay => NeedsNewerBay && Going() is null;

    /// <summary>The card's Update Loadout Bay (P7), but while it runs, or a game installs.</summary>
    public bool ShowsUpdateButton => OffersNewerBay && !ShowsUpdating && !WaitsForInstall && !WaitsForOpl;

    /// <summary>It is amber, but where the status has what comes first (<see cref="PageStatus.LinkIsNext"/>).</summary>
    public bool UpdateIsPrimary => !Status.LinkIsNext;

    /// <summary>The card's Connect and Find the PS2 (P1, P2), but while Update Loadout Bay and the read after it run, or a game installs.</summary>
    public bool ShowsConnectButtons => !NeedsNewerBay && !ShowsUpdating && !WaitsForInstall && !WaitsForOpl && Going() is null;

    /// <summary>
    /// True while the page shows no read and a game installs on the PS2: its cards say that, not that the PS2 isn't connected, as Loadout Bay serves
    /// one connection at a time.
    /// </summary>
    internal bool WaitsForInstall => !HasRead && _installing();

    /// <summary>
    /// The same while the PS2 changes OPL's partition, as the last read found, and tells nothing else: to start Loadout Bay it would be switched off in the
    /// middle of that. Not on the way to another PS2, which every card says then.
    /// </summary>
    internal bool WaitsForOpl => _oplRuns && !HasRead && !WaitsForInstall && Going() is null;

    /// <summary>Whether the page reads the PS2 by itself once that is done, as the Files tab runs that change or follows it to its end; else only a Connect does.</summary>
    internal bool ReadsAfterOpl => _files.RunsOplChange;

    /// <summary>
    /// Whether the toolbar's Connect or Connect again is on: not while the page runs something, nor while a game installs on the PS2, nor on the way to
    /// another PS2, whose Connect is Installed Games'.
    /// </summary>
    public bool CanConnect => IsIdle && !_installing() && !LeavesPs2() && Going() is null;

    /// <summary>What Connect does, or while a game installs why it is off.</summary>
    public string ConnectTip => _installing()
        ? SetupTexts.Installing.Headline + ". " + SetupTexts.Installing.Detail
        : "Reads the PS2's setup from Loadout Bay at the address in Settings. Without one, it looks for the PS2 on your network.";

    /// <summary>
    /// True while the page runs something of its own: a read, a save, a restore, or the Memory cards tab's card job, which an
    /// update's restart waits for too.
    /// </summary>
    public bool IsBusy => _work is not null;

    /// <summary>
    /// True while a save or a restore writes to the PS2: closing Loadout then asks first, with
    /// <see cref="SetupTexts.ClosingWhileSaving"/>, and not about the changes being saved.
    /// </summary>
    public bool IsSaving => _saving;

    /// <summary>
    /// True while Cancel can stop what runs: a read, never a save, a restore or the read after them once they run; and
    /// any of them while it waits for Loadout Bay's turn, which sends nothing. While nothing of the page's own runs, the
    /// automatic backup's run, the look for the Files tab's changes cut short, or that tab's own read once it lasts.
    /// </summary>
    public bool CanCancel => _work is not null ? !_noCancel || _turnWait is not null : (_autoRuns || Looks || FilesReads) && IsIdle;

    // The Files tab is shown and waits for a read of its own.
    private bool FilesReads => _tab == FilesIndex && _files is { CanCancel: true };

    // The look for the Files tab's changes cut short reads now.
    private bool Looks => _filesPutRights?.Line is not null;

    /// <summary>Cancel's tooltip: what it stops, the search for the PS2, the page's read, the Memory cards tab's card job, or the automatic backup.</summary>
    public string CancelTip =>
        _work is null && FilesReads ? _files.CancelTip
        : _work is null && Looks ? Loadout.Files.FilesPutRights.CancelTip
        : _work is null && _autoRuns ? Loadout.Cards.CardTexts.AutoBackupCancelTip
        : _finding ? "Stops the search for the PS2 on your network."
        : _cardWork ? _cards.JobCancelTip
        : _filesWork ? _files.JobCancelTip
        : "Stops reading the PS2's setup.";

    /// <summary>
    /// True while nothing runs on the page: a read, a save, the Memory cards tab's card job, Find the PS2, Update Loadout Bay or
    /// Put Loadout Bay on the hard disk….
    /// </summary>
    public bool IsIdle => _work is null && !_finding && !_updatingBay && !_puttingBay;

    /// <summary>
    /// True while PS2 Setup is the page shown; MainViewModel sets it as the page changes. Memory cards watches for PCSX2 closing
    /// or starting while it is shown (<see cref="CardsTabViewModel.Watching"/>).
    /// </summary>
    public bool IsPageShown
    {
        get => _pageShown;
        set
        {
            if (_pageShown && !value)
            {
                NewsSeen();
            }

            var opens = value && !_pageShown;
            _pageShown = value;
            if (opens)
            {
                TabOpensAnew();
            }

            _filesNewsSeen |= value && _tab == FilesIndex;
            _cards.Watching(value && _tab == CardsIndex);
            _files.Watching(value && _tab == FilesIndex);
            _ = ReadOplAgainAsync();
        }
    }

    public bool IsFinding => _finding;

    public string FindLabel => _finding ? BaySearch.Searching : BaySearch.ButtonLabel;

    /// <summary>
    /// The tab shown: 0 OPL's settings, 1 the Start-up menu, 2 Memory cards, 3 Files; kept for the session, so the page opens on the
    /// last one, and on OPL's settings the first time.
    /// </summary>
    public int Tab
    {
        get => _tab;
        set
        {
            var was = _tab;
            if (value != was && _pageShown)
            {
                NewsSeen();
            }

            if (SetField(ref _tab, Math.Clamp(value, 0, TabCount - 1)))
            {
                OnPropertyChanged(nameof(ShowsOplTab));
                OnPropertyChanged(nameof(ShowsMenuTab));
                OnPropertyChanged(nameof(ShowsCardsTab));
                OnPropertyChanged(nameof(ShowsFilesTab));
                OnPropertyChanged(nameof(TabContent));
                OnPropertyChanged(nameof(ShowsEmpty));
                ConnectLooksChanged();
                OnPropertyChanged(nameof(CanCancel));
                OnPropertyChanged(nameof(CancelTip));

                // Memory cards opens: this PC's cards are read, and PCSX2 is watched while it is shown.
                if (_tab == CardsIndex)
                {
                    _cards.Opening();
                }

                _filesNewsSeen |= IsPageShown && _tab == FilesIndex;
                _cards.Watching(IsPageShown && _tab == CardsIndex);
                _files.Watching(IsPageShown && _tab == FilesIndex);

                // Each tab's news is its own: the tab shown says its own, or the page's while it has none; Memory cards' news
                // that came by itself as the automatic backup's does.
                if (_status.Kind != StatusKind.Busy)
                {
                    if (_tab == CardsIndex && _cardNewsKept)
                    {
                        if (_news[was] is not null && Owner == was)
                        {
                            Status = BaseStatus();
                        }

                        ShowKeptCardNews();
                    }
                    else if (_news[_tab] is { } news)
                    {
                        Status = news;
                        Owner = _tab;
                    }
                    else if (_news[was] is not null && Owner == was)
                    {
                        Status = BaseStatus();
                    }
                }

                TabOpensAnew();
            }
        }
    }

    /// <summary>The first tab's segment.</summary>
    public bool ShowsOplTab
    {
        get => _tab == 0;
        set
        {
            if (value)
            {
                Tab = 0;
            }
        }
    }

    /// <summary>The second tab's segment.</summary>
    public bool ShowsMenuTab
    {
        get => _tab == 1;
        set
        {
            if (value)
            {
                Tab = 1;
            }
        }
    }

    /// <summary>The third tab's segment.</summary>
    public bool ShowsCardsTab
    {
        get => _tab == CardsIndex;
        set
        {
            if (value)
            {
                Tab = CardsIndex;
            }
        }
    }

    /// <summary>The fourth tab's segment.</summary>
    public bool ShowsFilesTab
    {
        get => _tab == FilesIndex;
        set
        {
            if (value)
            {
                Tab = FilesIndex;
            }
        }
    }

    /// <summary>The first tab's name.</summary>
    public static string OplTabLabel => "OPL's settings";

    /// <summary>The second tab's name.</summary>
    public static string MenuTabLabel => "Start-up menu";

    /// <summary>The third tab's name.</summary>
    public static string CardsTabLabel => "Memory cards";

    /// <summary>The fourth tab's name.</summary>
    public static string FilesTabLabel => "Files";

    /// <summary>The label of the tab at <paramref name="tab"/> (<see cref="Tab"/>).</summary>
    public static string TabLabel(int tab) => tab switch { 0 => OplTabLabel, 1 => MenuTabLabel, CardsIndex => CardsTabLabel, _ => FilesTabLabel };

    /// <summary>OPL's settings tab (<see cref="OplTabViewModel"/>), made with the page.</summary>
    public ISetupTab? OplTab
    {
        get => _oplTab;
        private set => SetTab(ref _oplTab, value);
    }

    /// <summary>The Start-up menu tab (<see cref="MenuTabViewModel"/>), made with the page.</summary>
    public ISetupTab? MenuTab
    {
        get => _menuTab;
        private set => SetTab(ref _menuTab, value);
    }

    /// <summary>The Memory cards tab (<see cref="CardsTabViewModel"/>), made with the page.</summary>
    public ISetupTab? CardsTab
    {
        get => _cardsTab;
        private set => SetTab(ref _cardsTab, value);
    }

    /// <summary>The Files tab (<see cref="FilesTabViewModel"/>), made with the page.</summary>
    public ISetupTab? FilesTab
    {
        get => _filesTab;
        private set => SetTab(ref _filesTab, value);
    }

    /// <summary>The Memory cards tab, as the composition root tells it of the drives plugged in and of the installed games.</summary>
    public CardsTabViewModel MemoryCards => _cards;

    /// <summary>The Files tab, for what closing Loadout asks and for the links of its news.</summary>
    public FilesTabViewModel Files => _files;

    /// <summary>What the frame shows under the status: the tab chosen.</summary>
    public object? TabContent => ShownTab;

    /// <summary>The amber dot after "OPL's settings".</summary>
    public bool OplTabHasChanges => OplChanges > 0;

    /// <summary>The amber dot after "Start-up menu".</summary>
    public bool MenuTabHasChanges => (MenuTab?.Changes ?? 0) > 0;

    /// <summary>What a screen reader says of the dot after "OPL's settings"; empty without it.</summary>
    public string OplTabHelp => OplTabHasChanges ? UnsavedHelp : string.Empty;

    public string MenuTabHelp => MenuTabHasChanges ? UnsavedHelp : string.Empty;

    /// <summary>True while OPL's settings or the Start-up menu has changes not saved yet (Memory cards keeps none).</summary>
    public bool HasUnsavedEdits => OplChanges > 0 || (MenuTab?.Changes ?? 0) > 0;

    /// <summary>
    /// True while the page offers "Put Loadout Bay on the hard disk…": the PS2 has no way yet to start Loadout Bay, it isn't
    /// in OPL's Apps tab on the hard disk, and the hard disk has OPL's partition.
    /// </summary>
    public bool OffersPutBay => HasRead && SetupTexts.OffersPutBay(_snapshot!) && !_files.ListIsBroken;

    // What the Files tab found of the hard disk's list: nothing is offered to be put on a disk whose list needs a repair.
    private bool _listWasBroken;

    internal void DiskListChanged()
    {
        if (_files.ListIsBroken != _listWasBroken)
        {
            _listWasBroken = !_listWasBroken;
            OnPropertyChanged(nameof(OffersPutBay));
        }
    }

    /// <summary>The muted line beside it: the Apps page's words for where Loadout Bay runs.</summary>
    public string PutBayLine => _snapshot is { } read ? SetupTexts.PutBayLine(PsApps.WhereBayRuns(read.Info)) : string.Empty;

    /// <summary>"Put Loadout Bay on the hard disk…", or "Put Loadout Bay in OPL's Apps tab…" when it runs from another folder there.</summary>
    public string PutBayLabel => _snapshot is { } read ? SetupTexts.PutBayButton(PsApps.WhereBayRuns(read.Info)) : string.Empty;

    /// <summary>The oldest save cut short that a Connect found and isn't restored yet (P12); null for none.</summary>
    public CutShortFind? CutShort => _cutShort.Count > 0 ? _cutShort[0] : null;

    public bool ShowsCutShort => CutShort is not null;

    /// <summary>P12's button: "Restore previous settings", or "Restore previous menu".</summary>
    public string CutShortButton => CutShort?.Button ?? string.Empty;

    private int OplChanges => OplTab?.Changes ?? 0;

    // The tab chosen.
    private ISetupTab? ShownTab => _tab switch
    {
        0 => OplTab,
        1 => MenuTab,
        CardsIndex => CardsTab,
        _ => FilesTab,
    };

    // The menu tab's changes as the questions word them: its count decides whether there are any, its menus only name them.
    private IReadOnlyList<(string Menu, int Changes)> MenuChanges => SetupTexts.MenuChanges(MenuTab?.Changes ?? 0, MenuTab?.ChangesByMenu ?? []);

    private SetupCard Card => WaitsForInstall ? SetupTexts.InstallingCard : WaitsForOpl ? Loadout.Files.FilesTexts.OplChangesSetup(ReadsAfterOpl) : OffersNewerBay ? SetupTexts.TooOldCard(ProductInfo.Version, _theirVersion) : NamedCard() ?? SetupTexts.NotConnectedCard();

    /// <summary>A question of PS2 Setup's (<see cref="SetupQuestion"/>) as the dialog asks it: a Warn keeps its default as the question says, and none is red.</summary>
    public static Question AsQuestion(SetupQuestion question)
    {
        ArgumentNullException.ThrowIfNull(question);
        return new Question(
            question.Title,
            question.Body,
            question.Confirm,
            question.Cancel,
            question.Warn ? QuestionKind.Warn : QuestionKind.Question,
            Destructive: false,
            Items: question.Items.Count > 0 ? question.Items : null,
            CancelIsDefault: question.CancelIsDefault);
    }

    /// <summary>Stops a read that still runs. The window calls this when it closes.</summary>
    public void Dispose()
    {
        if (!(_filesWork && _files.LeaveJob()))
        {
            _work?.Cancel();
        }

        foreach (var command in new[] { ConnectCommand, FindBayCommand, UpdateBayCommand, PutBayCommand, RestoreCutShortCommand })
        {
            (command as IDisposable)?.Dispose();
        }

        (OplTab as IDisposable)?.Dispose();
        (MenuTab as IDisposable)?.Dispose();
        (CardsTab as IDisposable)?.Dispose();
        (FilesTab as IDisposable)?.Dispose();
    }

    /// <summary>
    /// The page opened: once Loadout has connected this session, it reads the PS2 without a second Connect (the Apps
    /// page's rule); afterwards Connect again and F5 read it again.
    /// </summary>
    public void Opened(bool connected)
    {
        OnPropertyChanged(nameof(EmptyHeadline));
        OnPropertyChanged(nameof(EmptyDetail));
        if (_mode == Mode.NotConnected && _snapshot is null && IsIdle && _status.Kind == StatusKind.Idle)
        {
            // The address may have been set since.
            Status = NotConnectedStatus();
            FilesWithoutRead();
        }

        // While Installed Games still reads (covers after Connect), the read waits for its end, when this is called again.
        var asks = connected && _noAnswer?.Stands(_hostFor()) != true;
        if (asks && (IsAnotherBay || _afterUpdate) && IsIdle && !_reading() && !_installing() && !_appsBusy() && ReadyToRead() is { } again)
        {
            // Another page updated Loadout Bay, which may do by now what the page says it can't: read again, the tabs' changes kept. So does the read that
            // Update Loadout Bay here still waits for, whatever became of it: also where the page showed a read before.
            _ = ReadAsync(again, drop: false);
            return;
        }

        if (asks && _snapshot is null && _mode != Mode.NeedsNewerBay && IsIdle && !_reading() && !_installing() && !_appsBusy())
        {
            // The Connect reads this PC's cards too, as Memory cards hears of it (Connecting), so only once. The installed games
            // were just read by the page that connected.
            _opens = true;
            try
            {
                ConnectCommand.Execute(null);
            }
            finally
            {
                _opens = false;
            }

            return;
        }

        if (!connected && IsIdle)
        {
            // No read comes after Update Loadout Bay without a connection: the card is P2's again.
            SetAfterUpdate(false);
            _updateNews = null;
        }

        // The page opens on Memory cards: this PC's cards are read, and its news that came by itself while it wasn't shown
        // shows now.
        if (_tab == CardsIndex)
        {
            _cards.Opening();
            if (!_cardNewsSeen)
            {
                ShowKeptCardNews();
            }
        }
    }

    /// <summary>Ctrl+Tab and Ctrl+Shift+Tab: the next tab, or the one before, round the four.</summary>
    public void SwitchTab(bool back) => Tab = (_tab + (back ? TabCount - 1 : 1)) % TabCount;

    /// <summary>
    /// Leaving the page while a tab has changes: "Leave PS2 Setup?", with Stay the default and Esc's answer; null
    /// without changes, and while they are being saved, which goes on when the page is left.
    /// </summary>
    public Question? LeaveQuestion() => HasUnsavedEdits && !_saving ? AsQuestion(SetupTexts.Leave(OplChanges, MenuChanges)) : null;

    /// <summary>The look for the Files tab's changes cut short after a Connect, which this page shows and cancels while it runs nothing itself; set by MainViewModel.</summary>
    public Loadout.Files.FilesPutRights? FilesPutRights
    {
        get => _filesPutRights;
        set
        {
            _filesPutRights = value;
            if (value is not null)
            {
                value.LineChanged += (_, _) => OnLookChanged();
                value.Found += (_, _) => OnLookChanged();
            }
        }
    }

    /// <summary>The look at the last change of OPL's partition after a Connect, whose line and finding this page shows; set by MainViewModel.</summary>
    public Loadout.Files.OplMoveLook? OplLook
    {
        get => _oplLook;
        set
        {
            _oplLook = value;
            if (value is not null)
            {
                value.LineChanged += (_, _) => OnLookChanged();
                value.Found += (_, _) => OnLookChanged();
            }
        }
    }

    /// <summary>
    /// What the status panel shows: <see cref="Status"/>, or a look's line over it (<see cref="PageStatus.Under"/>); on a tab but Files, which
    /// has them itself, and over nothing but what the read says or news the person has seen (Core's <see cref="Loadout.Files.FindsLine{T}"/>), what
    /// the Connect found of OPL's partition, or that changes to the PS2's files wait there. On Files, the look at the hard disk's list a person asked for, while it lasts.
    /// On the way to another PS2, not that this one's Loadout Bay is too old.
    /// </summary>
    public PageStatus ShownStatus => _tab == FilesIndex && IsIdle && _files is { Look: { } look } ? PageStatus.Of(look)
        : NeedsNewerBay && Status.Kind != StatusKind.Busy && Going() is { } going ? PageStatus.Idle(going.Headline, going.Detail)
        : Status.Under(_filesPutRights?.Line).Under(_oplLook?.Line)
            .UnderOpl(ShowsFinds ? FindingHere : null)
            .UnderFinds(ShowsFinds ? _filesPutRights?.Finds : null);

    // What the Connect found of OPL's partition; but the last step isn't told where the Start-up menu tab's own line has the button that does it.
    private Loadout.Files.OplFinding? FindingHere => _oplLook?.FindingOf(_snapshot?.Info.ConsoleKey) is { } finding
        && !(finding.Act == Loadout.Files.OplFindingAct.Finish && ShowsMenuTab && MenuTab is MenuTabViewModel { HasStartsLeft: true }) ? finding : null;

    /// <summary>The card shown has an amber Connect or waits for one, or no longer.</summary>
    internal void ConnectLooksChanged()
    {
        OnPropertyChanged(nameof(ConnectIsPrimary));
        OnPropertyChanged(nameof(ConnectIsPlain));
    }

    // The automatic backup comes after the looks, and its news when all is well are quieter than what those found.
    private bool ShowsFinds => _tab != FilesIndex && CutShort is null && IsIdle
        && (Owner == NoOwner ? _findsLine.MayCover(Status, BaseStatus()) : Owner == AutoOwner);

    /// <summary>
    /// Whether the status panel shows: always on OPL's settings and the Start-up menu. Memory cards and Files leave out the read's own line, how the
    /// PS2 starts, which says nothing of saves or files. Anything else, a job's progress and its news among it, brings the panel, which then stays
    /// until the tab is opened anew, so the list under it moves once at most. Nor does it say again what the page's card says.
    /// </summary>
    public bool ShowsStatus => !SaysTheCard && (_tab < CardsIndex || _statusStays || !IsReadsOwnLine);

    // After a pick of a PS2 that is off nothing is read, and each tab's card says "Bedroom isn't connected" and what to do: once is enough.
    private bool SaysTheCard => !HasRead && NamedCard() is { } named && ShownStatus == PageStatus.Idle(named.Headline, named.Detail);

    // The status is what the page's read says while all is well, with nothing over it.
    private bool IsReadsOwnLine =>
        HasRead && !_bayLost && CutShort is null && Owner == NoOwner && Status.Kind is StatusKind.Idle or StatusKind.Ok && Status.Equals(BaseStatus()) && ShownStatus.Equals(Status);

    private void OnShownStatusChanged()
    {
        OnPropertyChanged(nameof(ShownStatus));
        _statusStays |= _pageShown && _tab >= CardsIndex && !IsReadsOwnLine;
        OnPropertyChanged(nameof(ShowsStatus));
        _files?.StatusShown();
    }

    // Another tab, or this page with its tab: what the status showed before keeps no room any more.
    private void TabOpensAnew()
    {
        _statusStays = false;
        OnShownStatusChanged();
    }

    // The page's own news was on the screen as the person goes to another tab or page.
    private void NewsSeen()
    {
        if (Owner == NoOwner && Status.Kind != StatusKind.Busy && ShownStatus.Equals(Status))
        {
            _findsLine.Seen(Status);
        }
    }

    // Another Loadout Bay answers than the one the page's read is of, or than the one too old for it.
    private bool IsAnotherBay => _bayVersion is { } now && (HasRead ? now != _snapshot!.BayVersion : NeedsNewerBay && now != _theirVersion);

    /// <summary>
    /// Loadout Bay answered at <paramref name="host"/>, by its version, or with null a tab's read found it gone, after the read the page shows:
    /// what the page says of that read follows it, on every tab. Nothing for another address.
    /// </summary>
    internal void BayAnswered(string host, string? version)
    {
        if (!string.Equals(host.Trim(), _snapshot?.Host ?? _hostFor().Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var was = BaseStatus();
        (_bayVersion, _bayLost) = version is null ? (_bayVersion, true) : (version, false);
        var now = BaseStatus();
        _before = _before.Equals(was) ? now : _before;
        if (Owner == NoOwner && Status.Equals(was))
        {
            Status = now;
        }
        else if (_bayLost && Owner == FilesIndex && Status.Kind == StatusKind.Ok && IsIdle)
        {
            // Green above a tab that says the connection was lost: what the job did is in the log.
            _news[FilesIndex] = null;
            Status = now;
        }
    }

    /// <summary>"Check it…" beside the news that the hard disk's list can't be read: the Files tab looks at it.</summary>
    internal void CheckDiskList() => _files.CheckList();

    /// <summary>"Repair…" beside the news that it needs one.</summary>
    internal void RepairDiskList() => _files.Repair();

    /// <summary>
    /// "Choose the partition…" on any page, while OPL's setting is lost: the Files tab asks, once this page has the PS2 read. <paramref name="ps2"/> is the
    /// PS2 that page is connected to, null for none: it is never asked of the one at another address typed since.
    /// </summary>
    internal void ChooseOplPartition(ListedPs2? ps2)
    {
        MustShow(ps2);
        if (ps2 is null || Shows(ps2) || ConnectsTo(ps2))
        {
            _files.ChooseOplPartition(ps2);
        }
    }

    /// <summary>The way to a bigger OPL partition from a message of this page's tabs, for something of that many bytes that had no room in it; null where Loadout can't make it bigger.</summary>
    public Func<long, OplWay?> Bigger { get; init; } = _ => null;

    /// <summary>"Make OPL's partition bigger…" in a question of this page's tabs, which it closed: goes there from the tab shown.</summary>
    public Action<OplWay> ChangeOplSize { get; init; } = _ => { };

    /// <summary>Beside why the page can't go on with "Make OPL's partition bigger…" now, the way back to the page <paramref name="trip"/> began on.</summary>
    internal void OfferBack(OplTrip trip)
    {
        if (IsIdle && _status.Kind != StatusKind.Busy && _status.Back is null)
        {
            var owner = Owner;
            Status = _status.WithBack(trip);
            Owner = owner;
        }
    }

    /// <summary>A page has connected to <paramref name="now"/>: the news keep no way back to a list of another PS2.</summary>
    internal void DropWaysBack(ListedPs2 now)
    {
        for (var i = 0; i < _news.Length; i++)
        {
            _news[i] = _news[i]?.BackFor(now);
        }

        if (_status.BackFor(now) is var status && !ReferenceEquals(status, _status))
        {
            var owner = Owner;
            Status = status;
            Owner = owner;
        }
    }

    /// <summary>
    /// "Show its progress" on any page, while the PS2 changes OPL's partition: the Files tab shows it to its end. <paramref name="host"/> is null on this
    /// page: then it is the PS2 this page's news are of, which a Connect to another address may have found changing over the read of the one before.
    /// </summary>
    internal void WatchOpl(string? host) => _files.WatchOpl(host ?? _connectedTo ?? _snapshot?.Host ?? _hostFor().Trim());

    // Where this page's own Connect went, until something else runs here, which goes to the PS2 of the page's read.
    private string? _connectedTo;

    /// <summary>Connect, or Connect again, for something this page was asked for elsewhere; nothing where that is off. True once it connects.</summary>
    internal bool ConnectAgain()
    {
        if (ConnectCommand.CanExecute(null))
        {
            ConnectCommand.Execute(null);
        }

        return !IsIdle;
    }

    private void OnLookChanged()
    {
        OnShownStatusChanged();
        OnPropertyChanged(nameof(CanCancel));
        OnPropertyChanged(nameof(CancelTip));
        SetField(ref _findsInOpl, FindsInOpl, nameof(FindsInOpl));
    }

    // As told last: what goes by it is made again only where it is another now.
    private bool _findsInOpl;

    /// <summary>Whether a file in OPL's partition waits on the Files tab for its answer (<see cref="Loadout.Files.FilesBrowser.FindsInOpl"/>).</summary>
    internal bool FindsInOpl => _files.FindsInOpl;

    /// <summary>
    /// Closing Loadout (or an update restarting it) while a tab has changes, which are dropped: "Close Loadout?"; null
    /// without changes, and while they are being saved (<see cref="IsSaving"/>), which the close warning speaks of.
    /// </summary>
    public Question? CloseQuestion() => HasUnsavedEdits && !_saving ? AsQuestion(SetupTexts.Close(OplChanges, MenuChanges)) : null;

    /// <summary>
    /// The saves cut short another page's Connect found through <paramref name="host"/> (oldest first): the first shows as
    /// P12 with its Restore, now when the page is idle. Its Restore reads the PS2 first, so it only ever restores what
    /// this page's own read finds. None clears what was found through the same address, never what another one found.
    /// </summary>
    public void ShowCutShort(string host, IReadOnlyList<CutShortFind> finds)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(finds);
        if (finds.Count == 0 && !string.Equals(host.Trim(), _cutShortHost, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var shown = CutShort;
        SetCutShort(finds, host.Trim(), fromRead: false);
        if (!IsIdle)
        {
            return;
        }

        if (CutShort is { } first)
        {
            Status = PageStatus.Warn(first.Headline, first.Detail);
        }
        else if (shown is not null && Status.Headline == shown.Headline)
        {
            Status = _snapshot is { } read ? ReadStatus(read) : NotConnectedStatus();
        }
    }

    /// <summary>
    /// A card job's news link, clicked in the status: the Memory cards tab is shown, and follows it.
    /// </summary>
    public void FollowCardLink(Loadout.Cards.CardNewsLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        Tab = CardsIndex;
        _cards.FollowNewsLink(link);
    }

    /// <summary>The Memory cards tab with the PS2's card in <paramref name="slot"/> selected, and on it the save in <paramref name="folder"/>, if it is one.</summary>
    internal void ShowMemoryCard(int slot, string? folder)
    {
        Tab = CardsIndex;
        _cards.ShowSlot(slot, folder);
    }

    /// <summary>
    /// "Show in Files" on another tab: the Files tab at what is at <paramref name="wirePath"/> on the PS2, with that selected, or in OPL's partition
    /// (<see cref="PageStatus.OplsPartition"/>). <paramref name="ps2"/>
    /// is the PS2 it was listed on. A page that hasn't read that PS2, as the Apps page may lead to, connects to it and shows it then; where it can't, and
    /// shows another PS2, the tab says so and opens nothing.
    /// </summary>
    internal void ShowInFiles(string wirePath, ListedPs2? ps2)
    {
        Tab = FilesIndex;
        var other = _snapshot is { } read ? ps2?.Other(ListedPs2.Of(read.Host, read.Info)) : null;
        _toShowInFiles = _snapshot is null || other is not null ? (wirePath, ps2) : null;
        if (_toShowInFiles is not null && MustShow(ps2) && other is not null)
        {
            return;
        }

        if (other is not null)
        {
            _toShowInFiles = null;
            Show(_files, PageStatus.Warn(other.Headline, other.Detail));
            return;
        }

        if (wirePath != PageStatus.OplsPartition)
        {
            _files.ShowFile(wirePath);
        }
        else if (_snapshot?.Info.OplPartition is { Length: > 0 } opl)
        {
            _files.ShowFile(new Loadout.Files.Place(Loadout.Files.PlaceKind.Partition, opl).PathOf(string.Empty));
        }
    }

    /// <summary>"Add to the start-up menu…" on the Files tab: the Start-up menu tab adds the program at <paramref name="wirePath"/> to the menu it shows, by its own dialogs.</summary>
    internal void AddToStartupMenu(string wirePath)
    {
        Tab = 1;
        (MenuTab as MenuTabViewModel)?.AddProgram(wirePath);
    }

    /// <summary>
    /// A page that lists what is on <paramref name="ps2"/> leads here: where this page shows another PS2, or one that can't be told from another, it
    /// connects again, so nothing of that one is shown for it; where it shows none yet, it connects too. Not to another address than that PS2's, nor
    /// while a game installs, which the page's card says; what else has Loadout Bay, Connect says. True once it connects.
    /// </summary>
    internal bool MustShow(ListedPs2? ps2) =>
        ps2 is not null && IsIdle && !Shows(ps2) && (_snapshot is not null || (_mode != Mode.NeedsNewerBay && !_installing() && ConnectsTo(ps2))) && ConnectAgain();

    // Whether what the page shows is of that PS2.
    private bool Shows(ListedPs2 ps2) => _snapshot is { } read && ps2.Other(ListedPs2.Of(read.Host, read.Info)) is null;

    // Whether a Connect goes to that PS2's address.
    private bool ConnectsTo(ListedPs2 ps2) => string.Equals(ps2.Host.Trim(), _hostFor().Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// <paramref name="tab"/>'s news <paramref name="status"/> say nothing any more: the status goes back to what it says without them. Nothing where the tab
    /// has other news by now.
    /// </summary>
    internal void TakeBack(ISetupTab tab, PageStatus status)
    {
        var index = IndexOf(tab);
        if (!status.Equals(_news[index]))
        {
            return;
        }

        _news[index] = null;
        if (Owner == index)
        {
            Status = BaseStatus();
        }
    }

    /// <summary>
    /// A Connect to <paramref name="ps2"/> on another page went well: news of a tab, or of this page's own read, that the connection to it was lost or that
    /// nothing answered say nothing any more, and the Files tab, where it says so itself, reads again. What became of a job stays, the Files tab's until it
    /// was seen there, and so do news with something to press, such as "Put it back". Of another PS2 it tells nothing.
    /// </summary>
    internal void ConnectionIsBack(ListedPs2 ps2)
    {
        if (!(_snapshot is null ? ConnectsTo(ps2) : Shows(ps2)))
        {
            return;
        }

        foreach (var tab in new[] { OplTab, MenuTab, CardsTab, FilesTab })
        {
            if (tab is not null && !tab.KeepsNews && !(ReferenceEquals(tab, CardsTab) && _cardNewsKept)
                && _news[IndexOf(tab)] is { Kind: StatusKind.Error or StatusKind.Warn, Link: "" } news && SetupTexts.SaysLost(news.Headline, news.Detail)
                && (news.Files is null || _filesNewsSeen))
            {
                TakeBack(tab, news);
            }
        }

        if (Owner == NoOwner && IsIdle && Status.NotReached)
        {
            _bayLost = false;
            Status = NeedsNewerBay ? TooOldStatus() : BaseStatus();
            if (!HasRead)
            {
                OnModeChanged();
            }
        }

        _files.ConnectionIsBack();
    }

    /// <summary>Installed Games couldn't read the list of games of <paramref name="ps2"/> for the disk's own error: where the Files tab shows that PS2, it finds that too.</summary>
    internal void ListCantBeRead(ListedPs2 ps2)
    {
        if (Shows(ps2))
        {
            _files.ListCantBeRead();
        }
    }

    /// <summary>What the Files tab goes by besides the page's read: what the PS2's memory cards hold, as the Memory cards tab read them last.</summary>
    internal void CardsKnown()
    {
        if (_snapshot is { } read && HasRead)
        {
            _files.Knows(FilesContextOf(read));
        }
    }

    /// <summary>A job on the PS2's memory cards, or another page's change of OPL's partition (an app, a game's artwork or card): the Files tab reads what it shows of them again.</summary>
    internal void CardsTouched() => _files.Touched();

    /// <summary>A job of the Files tab changed what the Apps page lists.</summary>
    public event EventHandler? AppsChanged;

    internal void AppsTouched() => AppsChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>A job of the Files tab changed the partitions or the list of the hard disk in this PS2: Installed Games and Install show its games and free room.</summary>
    public event EventHandler<ListedPs2>? DiskChanged;

    internal void DiskTouched(ListedPs2 ps2) => DiskChanged?.Invoke(this, ps2);

    /// <summary>
    /// The look after a Connect had a change of OPL's partition cleared up on <paramref name="ps2"/> (<see cref="Loadout.Files.OplMoveLook.Settled"/>),
    /// or another page's Connect found OPL in another partition than this page's read has: the PS2 is read again, now or once the page is shown and
    /// nothing else uses Loadout Bay.
    /// </summary>
    internal void OplChanged(ListedPs2 ps2)
    {
        ArgumentNullException.ThrowIfNull(ps2);
        _oplIsOld |= _snapshot is { } read && ps2.Other(ListedPs2.Of(read.Host, read.Info)) is null;
        _ = ReadOplAgainAsync();
    }

    /// <summary>What the page shows is from before a change of OPL's partition, and isn't read again yet.</summary>
    internal bool OplIsOld => _oplIsOld;

    // As after a job that changed the disk, but with no news of its own: what the status said before comes back, by the new read.
    private async Task ReadOplAgainAsync()
    {
        if (!_oplIsOld || !IsIdle || !HasRead)
        {
            return;
        }

        // The partition OPL left never stands on the Files tab as OPL's, under a bar that says OPL's files are in another.
        _files.ShowNoRead(_installing() ? Loadout.Files.NoFolder.Installing : Loadout.Files.NoFolder.ReadingPlaces);

        // What ends right now shows its news first.
        await Task.Yield();
        if (!_oplIsOld || !IsPageShown || !IsIdle || !HasRead || BayBusyWords() is not null)
        {
            return;
        }

        _oplIsOld = false;
        var was = BaseStatus();

        // Nobody asked for this read: what the status told a person before it, a backup's warning that saves weren't copied among it, is as true after it.
        var seen = _findsLine.MayCover(Status);
        using var work = Begin(canCancel: false);
        _keepsBefore = true;
        try
        {
            if (!await ReadAgainAsync(_snapshot!.Host, "Reading the PS2's setup", check: false))
            {
                ForgetRead();
            }

            _before = _before.Equals(was) ? BaseStatus() : _before;
            if (_dropped is not null)
            {
                Show(BaseStatus());
            }
        }
        finally
        {
            End();
            _keepsBefore = false;
        }

        if (seen && Owner == NoOwner && Status.Equals(_before))
        {
            // The person has seen these news, and what the Connect found stands over them again.
            _findsLine.Seen(Status);
            OnShownStatusChanged();
        }
    }

    private Loadout.Files.FilesContext FilesContextOf(SetupSnapshot read) =>
        new(read, _cards.FactsOf(0), _cards.FactsOf(1)) { Start = _oplLook?.StartOf(read.Info.ConsoleKey) };

    /// <summary>
    /// The automatic backup's news (the design's "PS2 Setup's status while it is the latest news"), on whichever tab is shown,
    /// as Core's rule says (<see cref="Loadout.Cards.AutoBackupSession.InPs2Setup"/>): not while something of the page's own
    /// runs, nor over a save cut short (P12), whose words its Restore needs, nor over a warning or an error of the page's own,
    /// such as the OPL tab's dropped changes; its own earlier line under P12 goes back to it. <paramref name="runs"/> says
    /// whether its run is under way, which Cancel then stops. Null news (a run that ended with nothing to say) takes its line
    /// away. It isn't logged here: the automatic backup logs what it tells.
    /// </summary>
    public void ShowAutoBackup(PageStatus? status, bool runs)
    {
        _autoRuns = runs;
        OnPropertyChanged(nameof(CanCancel));
        OnPropertyChanged(nameof(CancelTip));
        var backups = Owner == AutoOwner;
        if (status is null)
        {
            if (backups && IsIdle)
            {
                Status = BaseStatus();
            }

            return;
        }

        var own = !backups && _status.Kind is StatusKind.Warn or StatusKind.Error;

        // The Memory cards tab's news that came by itself (a put-right's, a change made after all) stays until it is read,
        // whatever its kind: shown as that tab's, or as the page's status on another tab; with a backup's
        // warning after it (M2), still that news.
        var appended = _appended is { } after && _status.Equals(after.Shown) ? after : ((PageStatus Kept, PageStatus Shown)?)null;
        var cardNews = Owner == CardsIndex || (_news[CardsIndex] is { } kept && (_status.Equals(kept) || appended?.Kept.Equals(kept) == true));
        var warns = status.Kind is StatusKind.Warn or StatusKind.Error;
        switch (Loadout.Cards.AutoBackupSession.InPs2Setup(IsIdle, CutShort is not null, own, backups, cardNews, warns))
        {
            case Loadout.Cards.AutoBackupInSetup.Show:
                Status = status;
                Owner = AutoOwner;
                break;
            case Loadout.Cards.AutoBackupInSetup.Base:
                Status = BaseStatus();
                break;
            case Loadout.Cards.AutoBackupInSetup.Append:
                // The backup's warning or error after the news kept, which stays whose it was; a second
                // one goes after that news in place of the first.
                var owner = Owner;
                var under = appended?.Kept ?? _status;
                var shown = under with
                {
                    Kind = status.Kind == StatusKind.Error || under.Kind == StatusKind.Error ? StatusKind.Error : StatusKind.Warn,
                    Detail = Loadout.Cards.CardTexts.AfterKeptNews(under.Detail, status.Headline),
                };
                Status = shown;
                Owner = owner;
                _appended = (under, shown);
                break;
        }
    }

    /// <summary>
    /// The Memory cards tab's news that came by itself, such as a drive's card put right as the drive was plugged in, whatever
    /// page or tab is shown: logged once, and kept as that tab's news through the page's reads until it was seen on PS2
    /// Setup, or newer news of that tab replaces it; once seen, a read clears it as any tab's news (C15-10). The status shows
    /// it while Memory cards is shown, now, when PS2 Setup opens on it or the tab is chosen, and after a read of the page's own
    /// while it wasn't seen yet, by the rule the automatic backup's news follows
    /// (<see cref="Loadout.Cards.AutoBackupSession.InPs2Setup"/>): not while the page runs something of its own, nor over a
    /// save cut short (P12) or a warning or an error of the page's own.
    /// </summary>
    public void ShowCardNews(PageStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        _log.AddOnce(status.LogLine);
        KeepCardNews(status);
    }

    /// <summary>
    /// The Memory cards tab's news that was held while the page ran something (Core's <see cref="Loadout.Cards.HeldNews"/>, in
    /// the log since), once the page has told how that ended and that news had its moment: on its own, with its own kind, never
    /// joined to another; and shown as news that came by itself is (<see cref="ShowCardNews"/>): never over a
    /// warning or an error of the page's own, such as that Loadout Bay couldn't be reached, nor over a save cut short.
    /// </summary>
    internal void ShowHeldNews(Loadout.Cards.CardNews held)
    {
        ArgumentNullException.ThrowIfNull(held);
        KeepCardNews(PageStatus.Of(held));
    }

    /// <summary>
    /// Once the Memory cards tab's news there is now has been on screen for <paramref name="moment"/> (shown on that tab while
    /// PS2 Setup is the page shown), <paramref name="then"/> runs; at once when other news takes its place first, so what waited
    /// is dropped (Core's <see cref="Loadout.Cards.HeldNews.Next"/> decides). One at a time: a later call takes an earlier's place.
    /// </summary>
    internal void AfterCardNews(TimeSpan moment, Action then)
    {
        ArgumentNullException.ThrowIfNull(then);
        _after = (_news[CardsIndex], moment, then);
        _afterShown = TimeSpan.Zero;
        _afterTimer ??= new DispatcherTimer(AfterTick, DispatcherPriority.Background, (_, _) => AfterTicked(), Dispatcher.CurrentDispatcher);
        _afterTimer.Start();
    }

    // A tick of the wait for a news' moment: it counts while that news is on screen, also with the automatic backup's warning
    // after it, and ends early when other news took its place.
    private void AfterTicked()
    {
        if (_after is not { } after)
        {
            _afterTimer?.Stop();
            return;
        }

        var onScreen = ReferenceEquals(_status, after.Follows) || (_appended is { } appended && ReferenceEquals(appended.Kept, after.Follows) && ReferenceEquals(_status, appended.Shown));
        if (_tab == CardsIndex && IsPageShown && onScreen)
        {
            _afterShown += AfterTick;
        }

        if (ReferenceEquals(_news[CardsIndex], after.Follows) && _afterShown < after.Moment)
        {
            return;
        }

        _after = null;
        _afterTimer?.Stop();
        after.Then();
    }

    /// <summary>The Memory cards tab's own news there is now; null for none.</summary>
    internal PageStatus? CardNewsThere => _news[CardsIndex];

    private void KeepCardNews(PageStatus status)
    {
        _news[CardsIndex] = status;
        _cardNewsKept = true;
        _cardNewsSeen = false;
        ShowKeptCardNews();
    }

    // Memory cards' kept news in the status while that tab is shown, by the automatic backup's rule: Show over the page's
    // read, Keep while the page runs something of its own and over P12 or a warning or an error of the page's own, and Base
    // to put P12 back over its own earlier line. It counts as seen once shown while PS2 Setup is the page shown, and is then
    // kept no more: the next read clears it, and the automatic backup's lines come back on that tab.
    private void ShowKeptCardNews()
    {
        if (_tab != CardsIndex || !_cardNewsKept || _news[CardsIndex] is not { } news)
        {
            return;
        }

        // The page's own warning or error (its busy line too), not another tab's news or the automatic backup's.
        var own = (Owner is NoOwner or BusyOwner) && _status.Kind is StatusKind.Warn or StatusKind.Error;
        switch (Loadout.Cards.AutoBackupSession.InPs2Setup(IsIdle, CutShort is not null, own, Owner == CardsIndex))
        {
            case Loadout.Cards.AutoBackupInSetup.Show:
                Status = news;
                Owner = CardsIndex;
                _cardNewsSeen |= IsPageShown;
                _cardNewsKept = !_cardNewsSeen;
                break;
            case Loadout.Cards.AutoBackupInSetup.Base:
                Status = BaseStatus();
                break;
        }
    }

    /// <summary>
    /// P8 and P9: true, with the status saying why, while a game installs on the PS2, Installed Games reads, or the Apps
    /// page uses Loadout Bay (<see cref="SetupTexts.AppsBusy"/>), as Loadout Bay serves one connection at a time. The tabs
    /// ask it before Save and Restore, and the Memory cards tab before a job that needs Loadout Bay. The line goes once what
    /// it says ends (<see cref="BayBusyChanged"/>).
    /// </summary>
    public bool BayIsBusy()
    {
        var busy = BusyNow();
        if (SetupBusy.Words(busy) is not { } words)
        {
            return false;
        }

        Status = PageStatus.Warn(words.Headline, words.Detail);
        Owner = BusyOwner;
        _busyShown = busy;
        return true;
    }

    /// <summary>
    /// What keeps Loadout Bay busy changed (a game's install, Installed Games' read or the Apps page's work began or ended;
    /// MainViewModel tells it): a busy line <see cref="BayIsBusy"/> left in the status gives way to the line of what keeps
    /// Loadout Bay busy now, or, once nothing does, to the page's own status, so "Loadout Bay is installing a game" never
    /// outlasts the install (Core's rule, <see cref="SetupBusy.After"/>). Any other status stays.
    /// </summary>
    public void BayBusyChanged()
    {
        OnPropertyChanged(nameof(CanConnect));
        OnPropertyChanged(nameof(ConnectTip));
        _files.BayBusyChanged();
        _ = ReadOplAgainAsync();
        if (!HasRead)
        {
            // Every tab's card says "Connect", or that a game installs.
            FilesWithoutRead();
            _cards.InstallChanged();
            OnPropertyChanged(nameof(EmptyHeadline));
            OnPropertyChanged(nameof(EmptyDetail));
            OnPropertyChanged(nameof(ShowsUpdateButton));
            OnPropertyChanged(nameof(ShowsConnectButtons));
            ConnectLooksChanged();
            OnShownStatusChanged();
            if (IsIdle && _status.Kind == StatusKind.Idle && (_status.Headline == SetupTexts.WaitingHeadline || _status.Headline == SetupTexts.NotConnected(HasAddress).Headline || Ps2sViewModel.SaysNoneIsConnected(_status, Ps2Name())))
            {
                Status = NotConnectedStatus();
            }
        }

        if (Owner != BusyOwner)
        {
            return;
        }

        var now = BusyNow();
        switch (SetupBusy.After(_busyShown, now))
        {
            case BusyLine.Replace:
                BayIsBusy();
                break;
            case BusyLine.Clear:
                Status = BaseStatus();
                ShowKeptCardNews();
                if (_tab == FilesIndex && _news[FilesIndex] is { } news)
                {
                    // Whose link, "Put it back", was pressed too early.
                    Status = news;
                    Owner = FilesIndex;
                }

                break;
        }
    }

    /// <summary>
    /// P8's or P9's words while a game installs, Installed Games reads or the Apps page uses Loadout Bay; null while nothing
    /// does. Copy to… on the Memory cards tab lists the PS2's cards off with them meanwhile.
    /// </summary>
    internal (string Headline, string Detail)? BayBusyWords() => SetupBusy.Words(BusyNow());

    // What keeps Loadout Bay busy now, as P8 and P9 say it. What Installed Games reads on the way to another PS2 is its Connect there.
    private BayBusy BusyNow() => LeavesPs2() ? BayBusy.AnotherPs2
        : SetupBusy.Of(_installing(), _reading(), _appsBusy()) is var busy && busy == BayBusy.InstalledGamesReads && Going() is not null ? BayBusy.AnotherPs2 : busy;

    /// <summary>A game installs on the PS2, from Install or Back up discs.</summary>
    internal bool InstallsOnPs2 => _installing();

    /// <summary>
    /// The page's own news in its status, logged once; after a save whose read afterwards failed, with "The page shows
    /// what Loadout read at 10:12; Connect again reads it fresh."
    /// </summary>
    public void Show(PageStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        Present(status, log: true, -1);
    }

    /// <summary>
    /// <paramref name="tab"/>'s news, as <see cref="Show(PageStatus)"/>, kept as that tab's own: the status shows it while
    /// that tab is shown, and another tab's news or the page's while another is; Ok news goes once a new edit comes.
    /// Without <paramref name="log"/> (a save or a restore that stopped, whose line SetupSaver logged), Logs gets no second
    /// line for it.
    /// </summary>
    public void Show(ISetupTab tab, PageStatus status, bool log = true)
    {
        ArgumentNullException.ThrowIfNull(tab);
        ArgumentNullException.ThrowIfNull(status);
        Present(status, log, IndexOf(tab));
    }

    /// <summary>
    /// After another page's link to a save cut short ("Open PS2 Setup"): the page reads the PS2 again, without P11's
    /// question, the tabs' changes kept over the new read as after any read (dropped, with their words, when OPL reads
    /// another settings file now); with no read yet, it reads as it opens.
    /// </summary>
    public void ReadForCutShort()
    {
        if (_snapshot is not null && HasRead && ReadyToRead() is { } host)
        {
            _ = ReadAsync(host, drop: false);
        }
    }

    /// <summary>
    /// The OPL tab's changes were dropped by the read being shown, as it chose another settings file than the one they
    /// were made for (<paramref name="note"/>, <see cref="OplTexts.Dropped"/>'s words): the page's status after that read
    /// says it once, after the read's own news, or as its own Warn when the read brings none.
    /// </summary>
    public void NoteDropped(string note)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(note);
        _dropped = note;
    }

    /// <summary>
    /// Saves or restores <paramref name="request"/>'s files over the PS2 as <see cref="Snapshot"/> read it, in PS2 Setup's
    /// turn of Loadout Bay (<see cref="SetupSaver.SaveInTurnAsync"/>), with <paramref name="saving"/> as the busy status:
    /// while it waits for the turn, the status says so, with Cancel, which stops it before anything is sent
    /// (<see cref="SaveOutcome.Cancelled"/>); once the turn comes, no Cancel. Then, but after
    /// <see cref="SaveOutcome.CopyFailed"/> and <see cref="SaveOutcome.Cancelled"/>, which sent nothing, reads the PS2 again
    /// on a connection of its own (<see cref="SnapshotChanged"/> comes before this returns). The tab then shows the outcome
    /// through <see cref="Show"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The page has no read, or something else runs on it.</exception>
    public Task<SaveResult> SaveAsync(SaveRequest request, (string Headline, string Detail) saving) => SaveCoreAsync(request, saving, check: false);

    /// <summary>
    /// The versions Restore previous settings… and Restore previous menu… offer for <paramref name="paths"/>
    /// (<see cref="SetupRestore.VersionsAsync"/>), with how many saves' copies on this PC they leave out, from the same read
    /// of the copies, read through Loadout Bay on a connection closed again before the question, in PS2 Setup's turn of
    /// Loadout Bay (<see cref="SetupRestore.VersionsInTurnAsync"/>); <paramref name="readable"/> is the files' strict parse.
    /// While it waits for the turn, the status says so, with Cancel: null when Cancel stopped it, nothing read. The tabs ask
    /// <see cref="BayIsBusy"/> first.
    /// </summary>
    /// <exception cref="InvalidOperationException">The page has no read, or something else runs on it.</exception>
    /// <exception cref="LoadoutBayException">Loadout Bay couldn't be reached, or a backup couldn't be read.</exception>
    public async Task<RestoreList?> VersionsAsync(IReadOnlyList<string> paths, Func<byte[], bool> readable)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(readable);
        var read = ReadToChange();
        using var work = Begin(canCancel: false);
        var (headline, detail) = SetupTexts.Reading(read.Host);
        Status = PageStatus.Busy(headline, detail);
        try
        {
            var (waiting, stop) = Waiting(cancel: true, CancellationToken.None);
            using (stop)
            {
                return await SetupRestore.VersionsInTurnAsync(_turn, waiting, read.Host, read, paths, Copies, readable, stop.Token, several: SeveralPs2s());
            }
        }
        finally
        {
            End();
        }
    }

    /// <summary>
    /// Opens the paths dialog of Add item…'s "Another program on the PS2…" (MainWindow sets it): true when it closed with
    /// the values (<see cref="MenuPathsViewModel.Result"/>).
    /// </summary>
    public Func<MenuPathsViewModel, bool> AskPaths { get; set; } = _ => false;

    /// <summary>
    /// The paths dialog's check of <paramref name="rows"/> (<see cref="MenuPaths.CheckAsync"/>) on a connection of its own
    /// to the PS2 the page read, closed again after it; the page counts as busy meanwhile. No check while a game installs,
    /// Installed Games reads or the Apps page uses Loadout Bay (P8, P9), nor when Loadout Bay can't be reached: the trouble
    /// says which. Cancelled through <paramref name="cancellationToken"/> when the dialog closes.
    /// </summary>
    public async Task<(IReadOnlyList<PathCheck>? Checks, PathsTrouble Trouble)> CheckPathsAsync(MenuPaths paths, IReadOnlyList<PathRow> rows, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(rows);
        if (_installing() || _reading() || _appsBusy())
        {
            return (null, _installing() ? PathsTrouble.Installing : _reading() ? PathsTrouble.Reading : PathsTrouble.AppsBusy);
        }

        if (_snapshot is not { } read || !IsIdle)
        {
            return (null, PathsTrouble.Unreachable);
        }

        using var work = Begin(canCancel: true);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(work.Token, cancellationToken);
        try
        {
            // The dialog's closing stops its wait for Loadout Bay too.
            using var turn = await TakeTurnAsync(linked.Token, cancel: false);
            using var bay = await LoadoutBayClient.ConnectAsync(read.Host, cancellationToken: linked.Token);
            return (await paths.CheckAsync(bay, rows, linked.Token), PathsTrouble.None);
        }
        catch (LoadoutBayException ex)
        {
            return (null, ex.OnButSilent ? PathsTrouble.Silent : PathsTrouble.Unreachable);
        }
        finally
        {
            End();
        }
    }

    // News in the status, a tab's (index, its place) or the page's (-1): after a change whose read afterwards failed,
    // saying the page shows an earlier read; after one whose read dropped the OPL tab's changes, saying so, as the OPL
    // tab's own news when the news is another tab's; logged once unless another page logged it already (log false), when
    // the note of the dropped changes, its own, is logged alone.
    private void Present(PageStatus status, bool log, int index)
    {
        if (status.Kind == StatusKind.Busy)
        {
            Status = status;
            return;
        }

        var dropped = _dropped;
        _dropped = null;
        if (dropped is not null && index > 0)
        {
            _news[0] = PageStatus.Warn(OplTexts.DroppedHeadline, dropped);
            _log.AddOnce(dropped);
            dropped = null;
        }

        if (dropped is not null)
        {
            status = status with { Detail = status.Detail.Trim().Length == 0 ? dropped : status.Detail.Trim() + " " + dropped };
        }

        if (_stale && _readAt is { } at)
        {
            status = status with { Detail = SetupTexts.NotReadAgain(status.Detail, at) };
        }

        _stale = false;
        if (log)
        {
            _log.AddOnce(status.LogLine);
        }
        else if (dropped is not null)
        {
            _log.AddOnce(dropped);
        }

        if (index < 0)
        {
            Status = status;
            return;
        }

        _news[index] = status;
        if (index == CardsIndex)
        {
            // Newer news of Memory cards replaces what came by itself, which a read then clears as any tab's.
            _cardNewsKept = false;
        }
        else if (index == FilesIndex)
        {
            _filesNewsSeen = IsPageShown && _tab == FilesIndex;
        }

        if (index == _tab)
        {
            Status = status;
            Owner = index;
        }
        else if (_status.Kind == StatusKind.Busy)
        {
            Status = BaseStatus();
        }
    }

    // The tab a status belongs to: 0 OPL's settings, 1 the Start-up menu, 2 Memory cards, 3 Files.
    private int IndexOf(ISetupTab tab) =>
        ReferenceEquals(tab, OplTab) ? 0
        : ReferenceEquals(tab, MenuTab) ? 1
        : ReferenceEquals(tab, CardsTab) ? CardsIndex
        : ReferenceEquals(tab, FilesTab) ? FilesIndex
        : throw new ArgumentException("The tab isn't one of PS2 Setup's.", nameof(tab));

    // A read of the page's own: the tabs' earlier news gives way to what it finds, but a tab's that keeps its news while
    // it lasts, as a running card job's.
    private void ClearNews()
    {
        foreach (var tab in new[] { OplTab, MenuTab, CardsTab, FilesTab })
        {
            if (tab is not null && !tab.KeepsNews && !(ReferenceEquals(tab, CardsTab) && _cardNewsKept))
            {
                _news[IndexOf(tab)] = null;
            }
        }
    }

    // What the status says with no tab's news: P12's save cut short, the read, or not connected.
    private PageStatus BaseStatus() =>
        CutShort is { } first ? PageStatus.Warn(first.Headline, first.Detail)
        : _snapshot is { } read && HasRead ? _bayLost ? PageStatus.Error(SetupTexts.Lost(_readAt).Headline, SetupTexts.Lost(_readAt).Detail) with { NotReached = true }
            : ReadStatus(_bayVersion is { } version ? read with { BayVersion = version } : read)
        : NotConnectedStatus();

    private static PageStatus ReadStatusOf(SetupSnapshot read, StartupMenuSet menus)
    {
        var builds = OplBuilds.Of(read);
        var choice = OplFiles.Choose(read, builds);
        var (headline, detail) = SetupTexts.Read(menus, choice, builds, read);
        return (SetupTexts.ReadIsOk(menus, choice, builds) ? PageStatus.Ok(headline, detail) : PageStatus.Idle(headline, detail)) with { LogPath = read.Host };
    }

    private PageStatus ReadStatus(SetupSnapshot read) => ReadStatusOf(read, _menus ?? StartupMenus.Of(read));

    private PageStatus NotConnectedStatus()
    {
        if (WaitsForOpl)
        {
            return PageStatus.Of(Loadout.Files.OplFinding.Running.News);
        }

        var (headline, detail) = _installing() ? SetupTexts.Waiting : NamedCard() is { } named ? (named.Headline, named.Detail) : SetupTexts.NotConnected(HasAddress);
        return PageStatus.Idle(headline, detail);
    }

    // The read a save or a restore goes over; none, or another run on the page, is the caller's mistake.
    private SetupSnapshot ReadToChange()
    {
        if (_snapshot is not { } read || !HasRead)
        {
            throw new InvalidOperationException("PS2 Setup has no read of the PS2 to change.");
        }

        return IsIdle ? read : throw new InvalidOperationException("PS2 Setup is busy.");
    }

    // --- Reading ---

    private Task ConnectAsync() => ConnectAsync(looks: true);

    // Connect, which looks for the PS2 on the network first where Settings has no address (looks).
    private async Task ConnectAsync(bool looks)
    {
        var connect = !_opens;
        if (!IsIdle)
        {
            return;
        }

        if (looks && BayFinder.ConnectLooks(_hostFor()))
        {
            if (!await FindAndConnectAsync())
            {
                // No PS2 to read: Memory cards reads this PC's cards again all the same.
                ShownTab?.Connecting();
            }

            return;
        }

        // P11: Read again drops the tabs' changes, once the new read has come; Stay reads nothing, this PC's cards included. With no read shown
        // (ForgetRead) nothing is read again: they stay over the new one, as over a read of the page's own. Where the address is another one since, the PS2
        // they are for keeps them, and another one there is asked about as it answers, by the names of both.
        var host = ReadyToRead();
        var elsewhere = AddressIsNew() && _madeFor is { ConsoleKey.Length: > 0 } made && !string.Equals(made.Host, host, StringComparison.OrdinalIgnoreCase);
        var drop = host is not null && HasRead && HasUnsavedEdits && !elsewhere;
        if (drop && !Confirm(AsQuestion(SetupTexts.ReadAgain(OplChanges, MenuChanges))))
        {
            return;
        }

        // The tab shown hears of it: Memory cards reads this PC's cards again, also when the PS2 isn't read after it (no
        // address, Loadout Bay busy), which ReadyToRead said.
        ShownTab?.Connecting();
        if (host is null)
        {
            return;
        }

        await ReadAsync(host, drop, connect);
    }

    // The address to read through, or null, the status saying why not: no address (and no search for it), or Loadout Bay busy (P8, P9).
    private string? ReadyToRead()
    {
        if (!IsIdle)
        {
            return null;
        }

        var host = _hostFor().Trim();
        if (host.Length == 0)
        {
            Status = PageStatus.NoAddress;
            return null;
        }

        return BayIsBusy() ? null : host;
    }

    // One read of the PS2's setup (P3), then on the same connection the check for saves cut short; a Loadout Bay too
    // old for PS2 Setup gets P7. After the user's own Connect (connect) the Memory cards tab reads the games' OPL settings again.
    // What was changed for another PS2 than the one that answers is dropped too, never saved on this one: what the status says of it is
    // given back, for news that take its place; null when nothing was.
    private async Task<string?> ReadAsync(string host, bool drop, bool connect = false)
    {
        string? lost = null;
        // The put-right runs here unless Installed Games' Connect, which this read follows, has just run it (F6).
        IReadOnlyList<Loadout.Cards.CardFinding> found = [];
        var putRight = _cards.PutRights.ShouldFind(host);
        _pageReads = true;
        using var work = Begin(canCancel: true);
        _connectedTo = host;
        var (headline, detail) = SetupTexts.Reading(host);
        Status = PageStatus.Busy(headline, detail);
        _dropped = null;
        var another = false;

        // A read of the page's own: the tabs' earlier news gives way to what it finds. Memory card 1 and 2 say "Reading…".
        ClearNews();
        _cards.Reading(true);
        _files.PageReads();
        var updateNews = _updateNews;
        _updateNews = null;
        try
        {
            using var turn = await TakeTurnAsync(work.Token);
            using var bay = await LoadoutBayClient.ConnectAsync(host, cancellationToken: work.Token);
            if (SetupReader.TooOld(bay.Hello))
            {
                ShowTooOld(bay.Hello.Version, updateNews);
                return null;
            }

            SetupSnapshot read;
            Loadout.Cards.Ps2CardsRead? cards;
            try
            {
                read = await ReadSnapshotAsync(bay, host, work.Token);
                if (!GoesOn(host, read.Info.ConsoleKey))
                {
                    throw new AnotherPs2Answered(ListedPs2.Of(host, read.Info), read.BayVersion);
                }

                cards = await ReadCardsAsync(bay, read, work.Token);
            }
            catch (LoadoutBayException ex) when (ex.NeedsNewerBay)
            {
                ShowTooOld(bay.Hello.Version, updateNews);
                return null;
            }

            // Another PS2's setup never comes under what this page has changed and not saved: that goes, and each tab it was on says so.
            var unsaved = new[] { OplChanges > 0 || OplTab is OplTabViewModel { CanUndo: true }, (MenuTab?.Changes ?? 0) > 0 };
            var other = drop || !unsaved.Contains(true) ? null : _madeFor?.Other(ListedPs2.Of(host, read.Info));
            lost = other is null ? null : SetupTexts.ChangesForAnotherPs2(other, _madeFor!.Host, host);

            // The OPL tab's changes this read dropped, as it chose another settings file, are said once: as the read's
            // status, or after P12's words.
            Show(read, drop || other is not null, cards, connect);
            var dropped = lost ?? _dropped;
            _dropped = null;
            Status = dropped is null ? updateNews ?? ReadStatus(read) : PageStatus.Warn(other?.Headline ?? OplTexts.DroppedHeadline, dropped);
            for (var i = 0; i < unsaved.Length && lost is not null; i++)
            {
                _news[i] = unsaved[i] ? Status : _news[i];
            }

            // What "Show in Files" asked for before this read; that another PS2 answers is said in place of the read's own line.
            if (_toShowInFiles is { } asked)
            {
                _toShowInFiles = null;
                if (ShowsFilesTab)
                {
                    ShowInFiles(asked.Path, asked.Ps2);
                }
            }

            // The read is shown; the check after it isn't stopped halfway, as it clears the notes it settles. A save once
            // cut short that it finds whole after all is said once.
            SetCanCancel(false);
            var whole = new List<string>();
            if (await CheckCutShortAsync(bay, host, whole) is { } finds)
            {
                SetCutShort(finds, host, fromRead: true);
                if (CutShort is { } first)
                {
                    Status = PageStatus.Warn(first.Headline, dropped is null ? first.Detail : first.Detail + " " + dropped);
                }
                else if (SetupTexts.SavedWhole(whole) is { } saved)
                {
                    Status = PageStatus.Ok(saved.Headline, dropped is null ? saved.Detail : saved.Detail + " " + dropped);
                }
            }

            // A Connect: the card changes cut short are put right first, on this connection, before anything else writes to
            // OPL's partition (C17-2); then the PS2 is noted, and its automatic backup asked or run in Loadout Bay's background
            // turn once this read lets go of it.
            if (putRight)
            {
                found = await _cards.PutRights.FindAsync(bay, read.Info);
            }

            _connected(host, read.Info);
        }
        catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusProtocolMismatch && ex.Theirs is { } theirs)
        {
            ShowTooOld(theirs.Version, updateNews);
        }
        catch (LoadoutBayException ex)
        {
            // First, as it makes the tabs' cards again: where the PS2 no longer says that it changes OPL's partition, "The PS2" is "Not connected" by it.
            SetOplRuns(ex.BusyWith == BayBusyWith.OplJob);

            // P4 and P5 say so when the page shown is from an earlier read; P6 too. P4 links to Settings' PS2 address. With no
            // read shown, Memory cards' "The PS2" says it couldn't be reached, or doesn't answer.
            if ((ex.Unreachable || ex.OnButSilent) && !HasRead)
            {
                _cards.ShowPs2(ex.OnButSilent ? Loadout.Cards.Ps2Shown.Silent : Loadout.Cards.Ps2Shown.Unreachable);
            }

            var shown = _snapshot is not null ? _readAt : null;
            _bayLost |= ex.Unreachable;
            _noAnswer = NoAnswerAt.After(ex, host);
            Status = PageStatus.NotRead(ex, ex.Unreachable
                ? PageStatus.Error(Ps2Name() is { } off ? Ps2Texts.CantReach(off) : SetupTexts.CantReach(host, shown).Headline, SetupTexts.CantReach(host, shown).Detail) with { Link = SetupTexts.SettingsLink, LogPath = ex.LogNote }
                : PageStatus.Error(SetupTexts.ReadFailed(ex, shown).Headline, SetupTexts.ReadFailed(ex, shown).Detail) with { LogPath = ex.LogNote });
        }
        catch (AnotherPs2Answered ex)
        {
            another = true;
            Status = PageStatus.Idle(Ps2Texts.NotConnected, Ps2Texts.AnotherAtItsAddress(Ps2Name(), host, ex.Ps2.ConsoleKey));
        }
        catch (OperationCanceledException)
        {
            var (cancelled, again) = SetupTexts.Cancelled(_snapshot is not null ? _readAt : null);
            Status = PageStatus.Warn(cancelled, again);
        }
        finally
        {
            _cards.Reading(false);
            _pageReads = false;
            End();
            _files.PageReadEnded();
            SetAfterUpdate(false);
            if (!ReferenceEquals(Status, updateNews))
            {
                if (Status.Kind == StatusKind.Error)
                {
                    // Every Connect that failed is there, also the same way as the one before.
                    _log.Add(Status.LogLine);
                }
                else
                {
                    _log.AddOnce(Status.LogLine);
                }
            }

            // Memory cards' news that came by itself and wasn't seen yet comes after the read's own, by its rule.
            if (!_cardNewsSeen)
            {
                ShowKeptCardNews();
            }
        }

        if (another)
        {
            await ConnectForThis(status => Status = status);
            return null;
        }

        // The questions about saves that may not be whole come once the read is on screen and the turn is released.
        if (found.Count > 0)
        {
            await AnswerPutRightAsync(host, found);
        }

        return lost;
    }

    // The put-right's findings at this page's Connect (C17-2): its questions asked and answered, each answer in a turn of its
    // own, the page busy meanwhile with each answer's busy line; then its news as the Memory cards tab's, kept until seen on
    // PS2 Setup, and the PS2's cards read again.
    private async Task AnswerPutRightAsync(string host, IReadOnlyList<Loadout.Cards.CardFinding> found)
    {
        Loadout.Cards.CardNews? news = null;
        try
        {
            using (Begin(canCancel: false))
            {
                try
                {
                    news = await _cards.PutRights.AnswerAsync(host, found, busy => Status = PageStatus.Of(busy));
                }
                finally
                {
                    End();
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // An error nothing handled (F9) skips nothing that follows: the cards are read again all the same.
            ErrorLog.Write("Put right", ex);
            _log.Add("Unexpected error: " + ex.Message + " Details are in " + ErrorLog.FileName + ".");
        }

        if (news is not null)
        {
            // F11: kept as the Memory cards tab's news until seen there, and shown now whichever tab is shown, but never over
            // a save of PS2 Setup cut short (P12), whose words its Restore needs.
            var status = PageStatus.Of(news);
            ShowCardNews(status);
            if (_tab != CardsIndex && CutShort is null && IsIdle)
            {
                Status = status;
            }
        }

        _cards.PutRightDone();
    }

    // The PS2's setup through bay; an ELF whose size and time didn't change since the last read of this address isn't
    // read again, and the GitHub projects this PC follows name their apps.
    private async Task<SetupSnapshot> ReadSnapshotAsync(LoadoutBayClient bay, string host, CancellationToken cancellationToken)
    {
        var ps2 = ListedPs2.Of(host.ToUpperInvariant(), await bay.GetConsoleInfoAsync(cancellationToken));
        if (ps2 != _elfHashesPs2)
        {
            _elfHashes = new ElfHashCache();
            _elfHashesPs2 = ps2;
        }

        var read = await SetupReader.ReadAsync(bay, host, _hashes, cancellationToken, _elfHashes, Followed());
        return _oplLook?.Judged(read) ?? read;
    }

    /// <summary>
    /// After Installed Games' Connect, for its own "Put Loadout Bay on the hard disk…": this page's read of the PS2, on a connection of its own
    /// that nothing here shows; null for a Loadout Bay too old for it. The caller holds Loadout Bay's turn, and this page reads nothing meanwhile.
    /// </summary>
    internal async Task<SetupSnapshot?> ReadForPutBayAsync(string host)
    {
        using var bay = await LoadoutBayClient.ConnectAsync(host, cancellationToken: CancellationToken.None);
        return SetupReader.TooOld(bay.Hello) ? null : await ReadSnapshotAsync(bay, host, CancellationToken.None);
    }

    /// <summary>
    /// The PS2's setup for the look at the last change of OPL's partition, on its connection and off the window's thread, with ELF hashes of its
    /// own, as this page may read meanwhile.
    /// </summary>
    internal async Task<SetupSnapshot> ReadForLookAsync(LoadoutBayClient bay, string host, CancellationToken cancellationToken)
    {
        var ps2 = ListedPs2.Of(host.ToUpperInvariant(), await bay.GetConsoleInfoAsync(cancellationToken).ConfigureAwait(false));
        var hashes = _lookHashes.Ps2 == ps2 ? _lookHashes.Hashes : new ElfHashCache();
        _lookHashes = (ps2, hashes);
        return await SetupReader.ReadAsync(bay, host, _hashes, cancellationToken, hashes, Followed()).ConfigureAwait(false);
    }

    private (ListedPs2? Ps2, ElfHashCache Hashes) _lookHashes = (null, new ElfHashCache());

    // The PS2's memory cards and OPL's cards on its hard disk, on the page's connection, for the Memory cards tab; null for a
    // Loadout Bay too old for that tab (its M3), as the other tabs still work with it.
    private static async Task<Loadout.Cards.Ps2CardsRead?> ReadCardsAsync(LoadoutBayClient bay, SetupSnapshot read, CancellationToken cancellationToken) =>
        Loadout.Cards.Ps2CardReader.TooOld(bay.Hello) ? null : await Loadout.Cards.Ps2CardReader.ReadAsync(bay, read.Info, read, cancellationToken);

    // The GitHub projects this PC follows; none when they can't be read.
    private IReadOnlyList<FollowedApp> Followed()
    {
        try
        {
            return _followed.List();
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            _log.Add("The GitHub projects Loadout follows could not be read: " + ex.Message);
            return [];
        }
    }

    // The saves cut short through host, read through bay after the page's read; null when they couldn't be checked,
    // which only the log says: the notes wait for the next Connect.
    private async Task<IReadOnlyList<CutShortFind>?> CheckCutShortAsync(LoadoutBayClient bay, string host, ICollection<string>? whole = null)
    {
        try
        {
            return await Loadout.Setup.CutShort.CheckAsync(bay, host, Copies, CancellationToken.None, whole);
        }
        catch (Exception ex) when (ex is LoadoutBayException or Microsoft.Data.Sqlite.SqliteException)
        {
            _log.Add("Loadout couldn't check whether a save of PS2 Setup was cut short: " + LoadoutBayException.LogTextOf(ex));
            return null;
        }
    }

    // Shows a read: with drop, the tabs' changes go first (P11's Read again); the tabs then hear of the read, Memory cards
    // with the PS2's cards read on its connection (null for a Loadout Bay too old for that tab alone), and Files. Its Loadout
    // Bay's version is noted for the Update Loadout Bay of those two, whose words name what it replaces.
    private void Show(SetupSnapshot read, bool drop, Loadout.Cards.Ps2CardsRead? cards, bool connect = false)
    {
        if (drop)
        {
            OplTab?.DropChanges();
            MenuTab?.DropChanges();
        }

        _madeFor = ListedPs2.Of(read.Host, read.Info);
        _theirVersion = read.BayVersion;
        (_bayVersion, _bayLost) = (null, false);
        _snapshot = read;
        _readAt = DateTimeOffset.Now;
        _menus = StartupMenus.Of(read);
        _mode = Mode.Connected;
        (_stale, _oplIsOld) = (false, false);
        Summary = SetupTexts.Summary(_menus, OplBuilds.Of(read)).ToUpper(CultureInfo.InvariantCulture);
        OnModeChanged();
        _cards.ShowRead(read, cards, connect);
        _files.ShowRead(FilesContextOf(read));
        SnapshotChanged?.Invoke(this, EventArgs.Empty);
    }

    // P7: the card offers to update Loadout Bay, and no read is shown. With news, what such an update just came to, in place of the card's own line.
    private void ShowTooOld(string version, PageStatus? news)
    {
        _mode = Mode.NeedsNewerBay;
        _theirVersion = version;
        (_bayVersion, _bayLost) = (null, false);
        ClearNews();
        var hadRead = _snapshot is not null;
        _snapshot = null;
        _menus = null;
        Summary = string.Empty;
        Status = news ?? TooOldStatus();
        OnModeChanged();
        if (hadRead)
        {
            SnapshotChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private PageStatus TooOldStatus()
    {
        var (headline, detail) = SetupTexts.TooOld(_theirVersion, ProductInfo.Version);
        return PageStatus.Warn(headline, detail);
    }

    // The Files tab's card while the page shows no read, or none that the tab may go by (ReadOplAgainAsync).
    private void FilesWithoutRead() =>
        _files.ShowNoRead(_installing() ? Loadout.Files.NoFolder.Installing : WaitsForOpl ? Loadout.Files.NoFolder.ChangesOpl(ReadsAfterOpl) : OffersNewerBay ? Loadout.Files.NoFolder.TooOld(ProductInfo.Version) : FilesNotConnected());

    private void SetOplRuns(bool runs)
    {
        if (_oplRuns != runs)
        {
            _oplRuns = runs;
            OnModeChanged();
            _cards.InstallChanged();
        }
    }

    private void OnModeChanged()
    {
        _oplRuns &= _mode == Mode.NotConnected && !HasRead;

        // With no read shown, Memory cards' "The PS2" says why: P7's Loadout Bay too old, or not connected.
        if (!HasRead)
        {
            _cards.ShowPs2(NeedsNewerBay ? Loadout.Cards.Ps2Shown.NeedsNewerBay : Loadout.Cards.Ps2Shown.NotConnected);
            FilesWithoutRead();
        }

        OnPropertyChanged(nameof(Snapshot));
        OnPropertyChanged(nameof(HasRead));
        OnPropertyChanged(nameof(ShowsEmpty));
        OnPropertyChanged(nameof(NeedsNewerBay));
        OnPropertyChanged(nameof(ShowsUpdateButton));
        OnPropertyChanged(nameof(ShowsConnectButtons));
        OnPropertyChanged(nameof(EmptyHeadline));
        OnPropertyChanged(nameof(EmptyDetail));
        OnPropertyChanged(nameof(ConnectLabel));
        OnPropertyChanged(nameof(ConnectIsPrimary));
        OnPropertyChanged(nameof(ConnectIsPlain));
        OnPropertyChanged(nameof(OffersPutBay));
        OnPropertyChanged(nameof(PutBayLine));
        OnPropertyChanged(nameof(PutBayLabel));
    }

    // --- Saving, and the read after it ---

    private async Task<SaveResult> SaveCoreAsync(SaveRequest request, (string Headline, string Detail) saving, bool check)
    {
        ArgumentNullException.ThrowIfNull(request);
        var read = ReadToChange();
        using var work = Begin(canCancel: false);
        Status = PageStatus.Busy(saving.Headline, saving.Detail);
        try
        {
            // Cancel stops only the wait for Loadout Bay's turn. Only once the turn comes is it saving (IsSaving), so closing
            // Loadout while it waits still asks about the changes, as nothing is being saved yet.
            SaveResult result;
            var (waiting, stop) = Waiting(cancel: true, CancellationToken.None);
            using (stop)
            {
                try
                {
                    result = await SetupSaver.SaveInTurnAsync(
                        _turn, waiting, () => _saving = true, read.Host, read, request, Copies, CopiesRoot(), () => DateTimeOffset.Now, _log, stop.Token, BayWire.Port, PcCopies);
                }
                finally
                {
                    _saving = false;
                }
            }

            _stale = result is { OplElsewhere: false, Outcome: not (SaveOutcome.CopyFailed or SaveOutcome.Cancelled or SaveOutcome.OtherPs2) } && !await ReadAgainAsync(read.Host, saving.Headline, check);
            return result;
        }
        finally
        {
            End();
        }
    }

    // Reads the PS2 again after a change, on a connection of its own, under the change's headline; it can't be
    // cancelled. With check, the saves cut short are looked for again too. another: whether it may be another PS2 than the one shown. True when it
    // read; Loadout Bay's failures and the stores' are only logged, and End() keeps the page from staying busy whatever else goes wrong.
    private async Task<bool> ReadAgainAsync(string host, string headline, bool check, bool another = false)
    {
        Status = PageStatus.Busy(headline, "Reading the PS2's setup again…");

        // A note of changes this read drops is said by the news shown next (Present).
        _dropped = null;
        try
        {
            // Only its wait for Loadout Bay can be cancelled.
            using var turn = await TakeTurnAsync(CancellationToken.None);
            using var bay = await LoadoutBayClient.ConnectAsync(host);
            var read = await ReadSnapshotAsync(bay, host, CancellationToken.None);

            // Another PS2 that has the address by now: its setup never comes under what this page has changed and not saved.
            var other = _snapshot is { } shown ? ListedPs2.Of(shown.Host, shown.Info).Other(ListedPs2.Of(host, read.Info)) : null;
            if (other is not null && !another)
            {
                throw other;
            }

            // Nor is one shown that isn't the PS2 picked: which one Loadout goes to is asked as at any Connect, once the job is over.
            if (another && !GoesOn(host, read.Info.ConsoleKey))
            {
                var answers = Ps2Texts.AnotherAtItsAddress(Ps2Name(), host, read.Info.ConsoleKey);
                _log.Add("PS2 Setup didn't show the PS2 again: " + answers);
                _meetsAfterJob = true;
                return false;
            }

            var cards = await ReadCardsAsync(bay, read, CancellationToken.None);
            var finds = check ? await CheckCutShortAsync(bay, host) : null;
            Show(read, drop: other is not null, cards);
            if (finds is not null)
            {
                SetCutShort(finds, host, fromRead: true);
            }

            return true;
        }
        catch (Exception ex) when (ex is LoadoutBayException or Microsoft.Data.Sqlite.SqliteException or System.IO.IOException)
        {
            _log.Add("PS2 Setup didn't read the PS2 again: " + LoadoutBayException.LogTextOf(ex));
            return false;
        }
        catch (OperationCanceledException)
        {
            _log.Add("PS2 Setup didn't read the PS2 again: " + BayTurn.Cancelled);
            return false;
        }
    }

    // --- A save cut short (P12) ---

    // Writes back the file from before the save cut short, which the refuse rule doesn't judge. A find another page's
    // Connect gave is read again first, so only what this page's own read finds, of the PS2 it shows, is restored.
    // After it, the next one found shows.
    private async Task RestoreCutShortAsync()
    {
        if (!IsIdle || CutShort is not { } asked)
        {
            return;
        }

        // What the read before it dropped is said by its news too, which take that read's place.
        string? dropped = null;
        string Then(string detail) => dropped is null ? detail : detail.Trim().Length == 0 ? dropped : detail.Trim() + " " + dropped;
        if (!_cutShortFromRead || !HasRead)
        {
            if (ReadyToRead() is not { } host)
            {
                return;
            }

            dropped = await ReadAsync(host, drop: false);
            if (!_cutShortFromRead || CutShort is not { } found || !string.Equals(found.Ps2Path, asked.Ps2Path, StringComparison.OrdinalIgnoreCase) || !HasRead)
            {
                // The read shows what it found instead.
                return;
            }

            asked = found;
        }
        else if (BayIsBusy())
        {
            return;
        }

        var result = await SaveCoreAsync(new SaveRequest(asked.Restore, NewCardFolder: false, Restore: true) { AfterCutShort = true }, SetupTexts.RestoringCutShort(asked), check: true);

        // Its news is the news of the tab whose file it restored; a stop's line SetupSaver logged, but a Cancel's while it
        // waited for Loadout Bay, which is logged here.
        var tab = IsOplFile(asked.Ps2Path) ? OplTab : MenuTab;
        if (result.Outcome != SaveOutcome.Saved)
        {
            var (headline, detail) = SetupTexts.CutShortNotRestored(asked, result, _snapshot);
            var stopped = result.Outcome is SaveOutcome.ChangedOnPs2 or SaveOutcome.PlaceGone or SaveOutcome.OtherPs2 or SaveOutcome.Cancelled ? PageStatus.Warn(headline, Then(detail)) : PageStatus.Error(headline, Then(detail));
            if (tab is null)
            {
                Show(stopped);
            }
            else
            {
                Show(tab, stopped, log: result.Outcome == SaveOutcome.Cancelled);
            }

            return;
        }

        // Restored: its note is gone, so the check after it no longer finds it; when that check couldn't run, it goes here.
        if (_cutShort.RemoveAll(find => string.Equals(find.Ps2Path, asked.Ps2Path, StringComparison.OrdinalIgnoreCase)) > 0)
        {
            SetCutShort([.. _cutShort], _cutShortHost, _cutShortFromRead);
        }

        if (CutShort is { } next)
        {
            Show(PageStatus.Warn(next.Headline, Then(next.Detail)));
            return;
        }

        var (done, then) = SetupTexts.CutShortRestored(asked, _menus ?? new StartupMenuSet([], null, null), result);
        var restored = PageStatus.Ok(done, Then(then));
        if (tab is null)
        {
            Show(restored);
        }
        else
        {
            Show(tab, restored);
        }
    }

    // OPL's own settings files, whose restore is news of OPL's settings tab.
    private static bool IsOplFile(string path) =>
        LauncherConfigs.FileName(path) is var name
        && (string.Equals(name, OplFiles.SettingsName, StringComparison.OrdinalIgnoreCase) || string.Equals(name, OplFiles.NetworkName, StringComparison.OrdinalIgnoreCase));

    private void SetCutShort(IReadOnlyList<CutShortFind> finds, string host, bool fromRead)
    {
        _cutShort = [.. finds];
        _cutShortHost = host;
        _cutShortFromRead = fromRead;
        OnPropertyChanged(nameof(CutShort));
        OnPropertyChanged(nameof(ShowsCutShort));
        OnPropertyChanged(nameof(CutShortButton));
    }

    // --- Putting Loadout Bay on the hard disk ---

    // The Apps page's question and flow, its busy lines shown here; then, once it went as far as the PS2, the page reads
    // again; and it shows how it ended, which the Apps page logged.
    private async Task PutBayAsync()
    {
        if (!IsIdle || !OffersPutBay || BayIsBusy())
        {
            return;
        }

        var before = Status;
        _puttingBay = true;
        OnIdleChanged();
        PutBayOutcome? outcome;
        try
        {
            outcome = await _putBayOnDisk(busy => Status = busy);
        }
        finally
        {
            _puttingBay = false;
            OnIdleChanged();
        }

        if (outcome is null)
        {
            // It stopped at its question.
            if (Status.Kind == StatusKind.Busy)
            {
                Status = before;
            }

            return;
        }

        // The Apps page was busy and did nothing: this page's own busy line, which goes once that work ends (J5), never the
        // Apps page's status, which would stay; the page no longer busy, what was shown before.
        if (outcome.AppsBusy)
        {
            if (!BayIsBusy() && Status.Kind == StatusKind.Busy)
            {
                Status = before;
            }

            return;
        }

        // Where the Apps page put it, which made sure of the PS2: not the address of this page's read, which it may no longer have.
        var host = _hostFor().Trim();
        if (outcome.Touched)
        {
            using (Begin(canCancel: false))
            {
                try
                {
                    _stale = host.Length == 0 || !await ReadAgainAsync(host, outcome.Status.Headline, check: false);
                }
                finally
                {
                    End();
                }
            }
        }

        Present(outcome.Status, log: false, -1);
    }

    // --- The empty state ---

    private Task FindBayAsync() => CanFind ? FindAndConnectAsync() : Task.CompletedTask;

    // Looks for the PS2 on the network, as Settings has no address or Find the PS2 was pressed, and connects to the one found; false when there is
    // none to connect to. The status says how far the search is, and Cancel stops it.
    private async Task<bool> FindAndConnectAsync()
    {
        BaySearchResult? result;
        using (var work = Begin(canCancel: true))
        {
            SetFinding(true);
            try
            {
                result = await _finder.SearchAsync(status => Status = status, work.Token);
            }
            finally
            {
                SetFinding(false);
                End();
            }
        }

        if (result is { Found.Count: 0 })
        {
            Status = BayFinder.NoneFound(result);
            _log.Add(Status.LogLine);
        }

        if (result is null)
        {
            return false;
        }

        if (await FoundForThis(result, status => Status = status))
        {
            return true;
        }

        if (!_finder.Use(result))
        {
            return false;
        }

        await ConnectAsync(looks: false);
        return true;
    }

    // P7's Update Loadout Bay: Installed Games' Connect offers the update (or sends it, with the update check on); then the page reads,
    // and says as that one does, with the same link, where Loadout Bay wasn't updated or not saved. The busy card stays until the read after it ends (ReadAsync), or,
    // while another page uses Loadout Bay, until the read once that is done (Opened); when no read follows (no address,
    // or the update failed), it goes as the update ends, and a failed update puts the page's status back, which
    // UpdateBayFailed then turns into an Error that says so.
    private async Task UpdateBayAsync()
    {
        if (!IsIdle || (LeavesPs2() && BayIsBusy()))
        {
            return;
        }

        _updatingBay = true;
        SetAfterUpdate(true);
        OnIdleChanged();
        var before = Status;
        var (updating, sends) = SetupTexts.Updating(ProductInfo.Version, _theirVersion);
        Status = PageStatus.Busy(updating, sends);
        string? host = null;
        var updated = false;
        var readFollows = false;
        try
        {
            _updateNews = await _updateBay();
            updated = true;
            _updatingBay = false;
            _mode = Mode.NotConnected;
            OnModeChanged();
            host = ReadyToRead();
            readFollows = host is not null || _installing() || _reading() || _appsBusy();
        }
        finally
        {
            _updatingBay = false;
            if (!readFollows)
            {
                SetAfterUpdate(false);
                _updateNews = null;
            }

            if (!updated)
            {
                Status = before;
            }

            OnIdleChanged();
        }

        if (host is not null)
        {
            await ReadAsync(host, drop: false);
        }
    }

    // An Update Loadout Bay that failed (after UpdateBayAsync put the page's status back): a Logs line, and an Error that
    // says so, never the old status alone. A cancel isn't a failure.
    private void UpdateBayFailed(Exception ex)
    {
        if (ex is OperationCanceledException)
        {
            return;
        }

        _log.Add(SetupTexts.UpdateFailedLog(LoadoutBayException.LogTextOf(ex)));
        var (headline, detail) = SetupTexts.UpdateFailed(ex.Message);
        Status = PageStatus.Error(headline, detail);
    }

    private void SetAfterUpdate(bool value)
    {
        if (_afterUpdate == value)
        {
            return;
        }

        _afterUpdate = value;
        OnPropertyChanged(nameof(ShowsUpdating));
        OnPropertyChanged(nameof(ShowsUpdateButton));
        OnPropertyChanged(nameof(ShowsConnectButtons));
        ConnectLooksChanged();
        OnPropertyChanged(nameof(EmptyHeadline));
        OnPropertyChanged(nameof(EmptyDetail));
    }

    private void SetFinding(bool value)
    {
        _finding = value;
        OnPropertyChanged(nameof(IsFinding));
        OnPropertyChanged(nameof(FindLabel));
        OnIdleChanged();
    }

    // --- The tabs ---

    private void SetTab(ref ISetupTab? field, ISetupTab? tab)
    {
        if (ReferenceEquals(field, tab))
        {
            return;
        }

        if (field is not null)
        {
            field.PropertyChanged -= OnTabChanged;
        }

        field = tab;
        if (tab is not null)
        {
            tab.PropertyChanged += OnTabChanged;
        }

        OnPropertyChanged(nameof(OplTab));
        OnPropertyChanged(nameof(MenuTab));
        OnPropertyChanged(nameof(CardsTab));
        OnPropertyChanged(nameof(FilesTab));
        OnPropertyChanged(nameof(TabContent));
        OnChangesChanged();
    }

    private void OnTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Null or empty is WPF's "every property".
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName is nameof(ISetupTab.Changes) or nameof(ISetupTab.ChangesByMenu))
        {
            OnChangesChanged();

            // A new edit after a tab's good news ("… is saved"): that news goes, so it never stands beside changes it
            // isn't about.
            if (sender is ISetupTab { Changes: > 0 } tab && _news[IndexOf(tab)] is { Kind: StatusKind.Ok } news)
            {
                _news[IndexOf(tab)] = null;
                if (Owner == IndexOf(tab))
                {
                    Status = BaseStatus();
                }
            }
        }
    }

    private void OnChangesChanged()
    {
        OnPropertyChanged(nameof(OplTabHasChanges));
        OnPropertyChanged(nameof(MenuTabHasChanges));
        OnPropertyChanged(nameof(OplTabHelp));
        OnPropertyChanged(nameof(MenuTabHelp));
        OnPropertyChanged(nameof(HasUnsavedEdits));
    }

    // --- Busy ---

    /// <summary>
    /// The Memory cards tab's card job begins (its plan's read, its questions and its run, M22): the page runs it as its own
    /// work, so it isn't idle (the tab's other writes, the other tabs' Save… and Connect are off; an update waits for it,
    /// <see cref="IsBusy"/>), and Cancel stops it while it can be stopped, with <see cref="Loadout.Cards.CardTexts.CancelTip"/>.
    /// Null while the page runs something else.
    /// </summary>
    internal CancellationTokenSource? BeginCardJob()
    {
        if (!IsIdle)
        {
            return null;
        }

        _cardWork = true;
        return Begin(canCancel: true);
    }

    /// <summary>
    /// The Files tab's job begins, as <see cref="BeginCardJob"/>: the page runs it as its own work, so the other tabs' Save… and Connect are off and
    /// an update waits. Null while the page runs something else.
    /// </summary>
    internal CancellationTokenSource? BeginFilesJob()
    {
        if (!IsIdle)
        {
            return null;
        }

        _filesWork = true;
        var stop = Begin(canCancel: true);
        ReadsAfterOplMayChange();
        return stop;
    }

    /// <summary>The Files tab's job ended, as <see cref="EndCardJob"/>.</summary>
    internal void EndFilesJob()
    {
        _filesWork = false;
        End();
        ReadsAfterOplMayChange();
        if (_forgetsRead)
        {
            _forgetsRead = false;
            ForgetRead();
        }

        if (_meetsAfterJob)
        {
            _ = MeetAfterJobAsync();
        }
    }

    // OPL may be in another partition than this page's read has it, and the read after that change failed: no tab goes on with that read, whose files
    // of OPL's, cards among them, are maybe the old ones, and which would be written with a success nobody meets in OPL. The changes made on the tabs
    // stay for the next read, as they do for any.
    private void ForgetRead()
    {
        var hadRead = _snapshot is not null;
        _mode = Mode.NotConnected;
        (_snapshot, _menus, Summary) = (null, null, string.Empty);
        (_bayVersion, _bayLost) = (null, false);
        (_stale, _oplIsOld) = (false, false);
        OnModeChanged();
        if (hadRead)
        {
            SnapshotChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>What the OPL's settings and Start-up menu tabs have changed and not saved, for the Files tab's questions.</summary>
    internal Loadout.Files.UnsavedSetup Unsaved => new((OplTab as OplTabViewModel)?.Form is { CanUndo: true } form ? form : null, (MenuTab as MenuTabViewModel)?.Unsaved ?? []);

    /// <summary>
    /// A job of the Files tab changed a file this page's read is of, a launcher's or OPL's settings or an app: the PS2 is read again before that job
    /// ends, under its headline, as after a save. The tabs' changes are kept, but those of that
    /// very file, which the job's question said go. False where it couldn't be, which the job's news then say.
    /// </summary>
    /// <param name="headline">What the job says it does.</param>
    /// <param name="host">The address of the PS2 the job was on where that isn't the one the page shows, which it then shows if it has no changes to
    /// keep for the one before; null for that of its read.</param>
    /// <param name="changesOpl">Whether OPL may be in another partition now: without a new read the page then shows none (<see cref="ForgetRead"/>).</param>
    internal async Task<bool> ReadAfterFilesAsync(string headline, string? host = null, bool changesOpl = false)
    {
        SetCanCancel(false);

        // What an update of Loadout Bay came to is from before this job, where no read has told it yet.
        _updateNews = null;
        var read = (host ?? _snapshot?.Host) is { } at && await ReadAgainAsync(at, headline, check: false, another: host is not null && !HasUnsavedEdits);
        _stale = !read && !changesOpl && _snapshot is not null;
        _forgetsRead = !read && changesOpl;
        return read;
    }

    /// <summary>Cancel shows only while the tab's job can be stopped: never at a format or a card image's one write (C17-6).</summary>
    internal void CardJobCanStop(bool can) => SetCanCancel(can);

    /// <summary>The card job's kind changed: Cancel's tooltip says what stopping it does now (F10).</summary>
    internal void CardJobKindChanged()
    {
        OnPropertyChanged(nameof(CancelTip));
        ReadsAfterOplMayChange();
    }

    // The cards that wait for OPL's partition say what shows the PS2 once it is done: this Loadout's own read, or a Connect.
    private void ReadsAfterOplMayChange()
    {
        if (_readsAfterOpl == ReadsAfterOpl)
        {
            return;
        }

        _readsAfterOpl = ReadsAfterOpl;
        if (WaitsForOpl)
        {
            OnPropertyChanged(nameof(EmptyDetail));
            FilesWithoutRead();
            _cards.InstallChanged();
        }
    }

    /// <summary>
    /// While a tab's job asks a question: the status shows what it showed before the job, as nothing runs until the answer;
    /// the job's busy lines take it again once it goes on.
    /// </summary>
    internal void CardJobAsks()
    {
        if ((_cardWork || _filesWork) && Status.Kind == StatusKind.Busy)
        {
            Status = _before;
            Owner = _beforeOwner;
            BayBusyChanged();
        }
    }

    /// <summary>The card job ended: its news, shown through <see cref="Show(ISetupTab, PageStatus, bool)"/>, stays; a busy line still shown gives way to what was shown before.</summary>
    internal void EndCardJob()
    {
        _cardWork = false;
        End();
    }

    private CancellationTokenSource Begin(bool canCancel)
    {
        _before = Status;
        _beforeOwner = Owner;
        _work = new CancellationTokenSource();
        _noCancel = !canCancel;
        _connectedTo = null;
        OnIdleChanged();
        return _work;
    }

    // Cancel shows only while it can stop what runs.
    private void SetCanCancel(bool can)
    {
        _noCancel = !can;
        OnPropertyChanged(nameof(CanCancel));
    }

    // Loadout Bay's turn (BayTurn) for one connection or call of the page, to dispose right after it: at once while nothing
    // else uses Loadout Bay; else as Waiting says, Cancel stopping the wait with an OperationCanceledException.
    private async Task<IDisposable> TakeTurnAsync(CancellationToken cancellationToken, bool cancel = true)
    {
        var (waiting, stop) = Waiting(cancel, cancellationToken);
        using (stop)
        {
            return await _turn.TakeAsync(BayUse.Setup, waiting, stop.Token);
        }
    }

    // The page's side of a wait for Loadout Bay's turn: once it has lasted about a second (TurnWait), the status says "Waiting
    // for Loadout Bay" and for what, and what it said before comes back once the wait ends; with cancel, Cancel shows from the
    // wait's first moment and stops it through stop, linked to cancellationToken (the paths dialog's check stops with its
    // dialog instead). The caller disposes stop once the wait is over.
    private (IProgress<BayUse?> Waiting, CancellationTokenSource Stop) Waiting(bool cancel, CancellationToken cancellationToken)
    {
        var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        PageStatus? shown = null;
        var shownOwner = NoOwner;
        var waiting = new TurnWait(
            holder =>
            {
                _turnWait = holder is null || !cancel ? null : stop;
                OnPropertyChanged(nameof(CanCancel));
            },
            holder =>
            {
                if (shown is null)
                {
                    shown = Status;
                    shownOwner = Owner;
                }

                Status = holder is { } other ? PageStatus.WaitingFor(other, BayUse.Setup) : shown;

                // What was shown comes back as it was, still whoever's it was; a busy line only while it is still true (H5).
                Owner = holder is null ? shownOwner : NoOwner;
                if (holder is null)
                {
                    BayBusyChanged();
                }
            });
        return (waiting, stop);
    }

    // A run that ends still showing its busy line stopped at a question or failed unseen: what was shown before comes back,
    // but the automatic backup's line, which gave way to this run and says so again when it goes on, and a line of Loadout
    // Bay being busy that is no longer true (H5).
    private void End()
    {
        if (Status.Kind == StatusKind.Busy)
        {
            if (_beforeOwner == AutoOwner && !(_keepsBefore && _before.Kind is StatusKind.Warn or StatusKind.Error))
            {
                Status = BaseStatus();
            }
            else
            {
                Status = _before;
                Owner = _beforeOwner;
                BayBusyChanged();
            }
        }

        _work = null;
        _noCancel = false;
        OnIdleChanged();
    }

    private void OnIdleChanged()
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(IsIdle));
        OnPropertyChanged(nameof(CanFind));
        OnPropertyChanged(nameof(CanConnect));
        OnPropertyChanged(nameof(CanCancel));
        OnPropertyChanged(nameof(CancelTip));
        OnShownStatusChanged();
        _ = ReadOplAgainAsync();
    }
}
