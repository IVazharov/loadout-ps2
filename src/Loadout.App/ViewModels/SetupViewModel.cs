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
/// A tab of PS2 Setup as its frame sees it (OPL's settings, the Start-up menu, Memory cards): the changes it keeps on this
/// PC until Save, for the amber dot after its name and the questions before they are left, read over or dropped (Memory
/// cards keeps none). It raises PropertyChanged for <see cref="Changes"/> whenever they change.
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
/// The PS2 Setup page's frame (the spec's "The frame", "Reading" and "Edits stay on the PC until Save"): the summary, the
/// tabs, Connect and Cancel, the status, the line that offers to put Loadout Bay on the hard disk, the Restore of a save
/// cut short (P12), and the empty states (P1, P2, P7). One read of the PS2 (<see cref="SetupReader.ReadAsync"/>) feeds
/// the tabs through <see cref="Snapshot"/>; OPL's settings and the Start-up menu save and restore through
/// <see cref="SaveAsync"/>, which reads the PS2 again afterwards. The three tabs always show, as Memory cards lists this
/// PC's cards without a PS2; OPL's settings and the Start-up menu show the empty state's card inside the tab until a read
/// is shown (<see cref="HasRead"/>). Loadout Bay serves one connection at a time, so the page holds none while it is idle
/// and reads nothing while a game installs or Installed Games reads (P8, P9). <see cref="SetupTexts"/> holds the words.
/// </summary>
public sealed class SetupViewModel : ObservableObject, IDisposable
{
    private const int TabCount = 3;

    // The Memory cards tab's place; OPL's settings is 0, the Start-up menu 1.
    private const int CardsIndex = 2;

    private const string UnsavedHelp = "Has changes that aren't saved yet";

    private readonly Func<string> _hostFor;
    private readonly Func<Question, int?> _choose;
    private readonly OperationLog _log;
    private readonly LoaderFileStore _hashes;
    private readonly FollowedAppStore _followed;
    private readonly Func<bool> _installing;
    private readonly Func<bool> _reading;
    private readonly Func<bool> _appsBusy;
    private readonly Func<Task> _updateBay;
    private readonly Func<Action<PageStatus>, Task<PutBayOutcome?>> _putBayOnDisk;
    private readonly Action<FoundBay> _useBay;
    private readonly Action<string, BayConsoleInfo> _connected;
    private readonly BayTurn _turn;
    private ElfHashCache _elfHashes = new();
    private string _elfHashesHost = string.Empty;
    private CancellationTokenSource? _work;

    // The wait for Loadout Bay's turn, while the page waits with Cancel, which stops it.
    private CancellationTokenSource? _turnWait;
    private PageStatus _before = PageStatus.Idle(string.Empty);
    private bool _noCancel;
    private Mode _mode = Mode.NotConnected;
    private SetupSnapshot? _snapshot;
    private StartupMenuSet? _menus;
    private string _emptyNote = string.Empty;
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

    // The read after the last save or restore failed: the news shown next says the page is from before.
    private bool _stale;

    // The OPL tab's words for its changes a read dropped (OplTexts.Dropped), which the status after that read says once.
    private string? _dropped;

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
    private ISetupTab? _oplTab;
    private ISetupTab? _menuTab;
    private ISetupTab? _cardsTab;

    // Whose news the status shows now: the page's own (NoOwner), a tab's news (its place), or the automatic backup's
    // (AutoOwner), from when it is shown until anything else is: a token, as Status is set by value, so its reference can't
    // tell (C15-8); whose the status a run of the page's own began over was; and whether the backup's run is under way,
    // which Cancel stops while nothing of the page's own runs.
    private const int NoOwner = -1;
    private const int AutoOwner = TabCount;
    private int _owner = NoOwner;
    private int _beforeOwner = NoOwner;
    private bool _autoRuns;

    // The news the automatic backup's last warning went after (M2), and the status that made; null before any.
    private (PageStatus Kept, PageStatus Shown)? _appended;

    // The page's own busy line (P8, P9, the Apps page's), left in the status by a refusal while Loadout Bay is busy, and what
    // it stands for: it goes once that ends (Tester H's H5, BayBusyChanged). A page's own warning all the same.
    private const int BusyOwner = TabCount + 1;
    private Loadout.Setup.BayBusy _busyShown;

    // The Memory cards tab's news that came by itself (a drive's card put right as it was plugged in): kept as that tab's
    // news through the page's reads until it was shown while PS2 Setup was the page shown, or newer news of that tab
    // replaces it, and whether it was shown so yet. Once seen, it is that tab's news as any other's (C15-10).
    private bool _cardNewsKept;
    private bool _cardNewsSeen = true;
    private bool _pageShown;

    // A wait for the moment of the Memory cards tab's news before what was held follows it (AfterCardNews), how long that news
    // has been on screen, and the timer that counts it, which runs only while one waits.
    private (PageStatus? Follows, TimeSpan Moment, Action Then)? _after;
    private TimeSpan _afterShown;
    private DispatcherTimer? _afterTimer;
    private static readonly TimeSpan AfterTick = TimeSpan.FromMilliseconds(250);

    // The Memory cards tab, which the page's read also reads the PS2's cards for.
    private readonly CardsTabViewModel _cards;

    /// <summary>
    /// The page, wired as the Apps page is: the PS2's address in Settings; the questions (a yes or no, a picker with its
    /// text, a line of text, an item of a list); the log; the stores of the apps' ELF hashes, of the GitHub projects this
    /// PC follows, and of the copies on this PC and the notes of writes; whether a game installs on the PS2, Installed
    /// Games reads, or the Apps page uses Loadout Bay; Installed Games' Connect, which offers this Loadout's Loadout Bay;
    /// the Apps page's Put Loadout Bay on the hard disk…, given a way to show its busy lines and giving how it ended (null
    /// when it stopped at its question); the count of the hard disk's games once Installed Games has it; Find Bay's way to
    /// set the address; the way to the Apps page; and what follows a Connect's read, given its address and the console's
    /// setup (the automatic backup); and what the Memory cards tab is made with.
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
        Func<Task> updateBay,
        Func<Action<PageStatus>, Task<PutBayOutcome?>> putBayOnDisk,
        Func<int?> gamesOnHardDisk,
        Action<FoundBay> useBay,
        Action showApps,
        Action<string, BayConsoleInfo> connected,
        BayTurn turn,
        CardsTabServices cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        _turn = turn ?? throw new ArgumentNullException(nameof(turn));
        _connected = connected ?? throw new ArgumentNullException(nameof(connected));
        _hostFor = hostFor ?? throw new ArgumentNullException(nameof(hostFor));
        Confirm = confirm ?? throw new ArgumentNullException(nameof(confirm));
        Answer = answer ?? throw new ArgumentNullException(nameof(answer));
        AskText = askText ?? throw new ArgumentNullException(nameof(askText));
        _choose = choose ?? throw new ArgumentNullException(nameof(choose));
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
        _useBay = useBay ?? throw new ArgumentNullException(nameof(useBay));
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
        MenuTab = new MenuTabViewModel(this);
        CardsTab = _cards = new CardsTabViewModel(this, cards);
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

    /// <summary>The empty state's Find Bay, as on the Apps page.</summary>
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

    /// <summary>Where the copies on this PC go: <c>Documents\PS2 Files\Settings</c>.</summary>
    public string CopiesRoot { get; } = SetupCopies.DefaultRoot;

    /// <summary>
    /// The Restore dialog's link for a version (<see cref="SetupRestore.FolderLink"/>): Explorer with the version's copy
    /// selected, or the folder of copies opened; only ever under <see cref="CopiesRoot"/>, and never a file itself. Null
    /// when the folder isn't there.
    /// </summary>
    public QuestionLink? CopyLink(RestoreVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        if (SetupRestore.FolderLink(version, CopiesRoot) is not { } link)
        {
            return null;
        }

        return new QuestionLink(link.Text, () =>
        {
            if (link.Select)
            {
                ShellFolder.ShowFiles([link.Path]);
            }
            else
            {
                System.Diagnostics.Process.Start("explorer.exe", "\"" + link.Path + "\"")?.Dispose();
            }
        });
    }

    /// <summary>The indexes of a Restore list's headings ("In conf_opl.cfg:"), which the dialog sets in the headings' weight.</summary>
    public static IReadOnlySet<int> Headings(IReadOnlyList<PreviewLine> lines) =>
        lines.Select((line, at) => (line.Kind, at)).Where(line => line.Kind == PreviewKind.Heading).Select(line => line.at).ToHashSet();

    /// <summary>The PS2 as the last read the page shows found it, which OPL's settings and the Start-up menu show and save over; null before one.</summary>
    public SetupSnapshot? Snapshot => _snapshot;

    public PageStatus Status
    {
        get => _status;
        private set
        {
            // Whatever is shown now is the page's own, but where a tab's news or the automatic backup's says it is theirs.
            _owner = NoOwner;
            SetField(ref _status, value);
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

    /// <summary>Amber before the first read; a plain button after it, and while P7's Update Loadout Bay is the thing to do.</summary>
    public bool ConnectIsPrimary => _snapshot is null && _mode != Mode.NeedsNewerBay;

    public bool ConnectIsPlain => !ConnectIsPrimary;

    /// <summary>
    /// True while a read of the PS2 is shown (not P1, P2 or P7): OPL's settings and the Start-up menu show it, and their Save
    /// and Restore go over it.
    /// </summary>
    public bool HasRead => _mode == Mode.Connected && _snapshot is not null;

    /// <summary>
    /// The empty state's card (P1, P2, P4 with no read shown, P7), inside OPL's settings and the Start-up menu while no read
    /// is shown; never on Memory cards, which lists this PC's cards then, and says itself what the PS2's cards need (M1, M3).
    /// </summary>
    public bool ShowsEmpty => !HasRead && _tab != CardsIndex;

    /// <summary>True while the Loadout Bay that answers is too old for PS2 Setup (P7): the card offers to update it.</summary>
    public bool NeedsNewerBay => _mode == Mode.NeedsNewerBay;

    /// <summary>True when Settings has the PS2's address, which M1's card on the Memory cards tab says to set otherwise.</summary>
    internal bool HasAddress => _hostFor().Trim().Length > 0;

    public string EmptyHeadline => Card.Headline;

    /// <summary>The card's detail, or what Find Bay found while the page isn't connected.</summary>
    public string EmptyDetail => !NeedsNewerBay && _emptyNote.Length > 0 ? _emptyNote : Card.Detail;

    /// <summary>
    /// True while P7's Update Loadout Bay runs and the page then reads the PS2: the status is the one busy place
    /// (SetupTexts.Updating), and the card shows neither Connect and Find Bay nor Update Loadout Bay.
    /// </summary>
    public bool ShowsUpdating => _afterUpdate;

    /// <summary>The card's Update Loadout Bay (P7), but while it runs.</summary>
    public bool ShowsUpdateButton => NeedsNewerBay && !ShowsUpdating;

    /// <summary>The card's Connect and Find Bay (P1, P2), but while Update Loadout Bay and the read after it run.</summary>
    public bool ShowsConnectButtons => !NeedsNewerBay && !ShowsUpdating;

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
    /// automatic backup's run.
    /// </summary>
    public bool CanCancel => _work is not null ? !_noCancel || _turnWait is not null : _autoRuns && IsIdle;

    /// <summary>Cancel's tooltip: what it stops, the page's read, the Memory cards tab's card job, or the automatic backup.</summary>
    public string CancelTip =>
        _work is null && _autoRuns ? Loadout.Cards.CardTexts.AutoBackupCancelTip
        : _cardWork ? _cards.JobCancelTip
        : "Stops reading the PS2's setup.";

    /// <summary>
    /// True while nothing runs on the page: a read, a save, the Memory cards tab's card job, Find Bay, Update Loadout Bay or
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
            _pageShown = value;
            _cards.Watching(value && _tab == CardsIndex);
        }
    }

    public bool IsFinding => _finding;

    public string FindLabel => _finding ? "Searching…" : "_Find Bay";

    /// <summary>
    /// The tab shown: 0 OPL's settings, 1 the Start-up menu, 2 Memory cards; kept for the session, so the page opens on the
    /// last one, and on OPL's settings the first time.
    /// </summary>
    public int Tab
    {
        get => _tab;
        set
        {
            var was = _tab;
            if (SetField(ref _tab, Math.Clamp(value, 0, TabCount - 1)))
            {
                OnPropertyChanged(nameof(ShowsOplTab));
                OnPropertyChanged(nameof(ShowsMenuTab));
                OnPropertyChanged(nameof(ShowsCardsTab));
                OnPropertyChanged(nameof(TabContent));
                OnPropertyChanged(nameof(ShowsEmpty));

                // Memory cards opens: this PC's cards are read, and PCSX2 is watched while it is shown.
                if (_tab == CardsIndex)
                {
                    _cards.Opening();
                }

                _cards.Watching(IsPageShown && _tab == CardsIndex);

                // Each tab's news is its own: the tab shown says its own, or the page's while it has none; Memory cards' news
                // that came by itself as the automatic backup's does.
                if (_status.Kind != StatusKind.Busy)
                {
                    if (_tab == CardsIndex && _cardNewsKept)
                    {
                        if (_news[was] is not null && _owner == was)
                        {
                            Status = BaseStatus();
                        }

                        ShowKeptCardNews();
                    }
                    else if (_news[_tab] is { } news)
                    {
                        Status = news;
                        _owner = _tab;
                    }
                    else if (_news[was] is not null && _owner == was)
                    {
                        Status = BaseStatus();
                    }
                }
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

    /// <summary>The first tab's name.</summary>
    public static string OplTabLabel => "OPL's settings";

    /// <summary>The second tab's name.</summary>
    public static string MenuTabLabel => "Start-up menu";

    /// <summary>The third tab's name.</summary>
    public static string CardsTabLabel => "Memory cards";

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

    /// <summary>The Memory cards tab, as the composition root tells it of the drives plugged in and of the installed games.</summary>
    public CardsTabViewModel MemoryCards => _cards;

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
    public bool OffersPutBay => HasRead && SetupTexts.OffersPutBay(_snapshot!);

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
        _ => CardsTab,
    };

    // The menu tab's changes as the questions word them: its count decides whether there are any, its menus only name them.
    private IReadOnlyList<(string Menu, int Changes)> MenuChanges => SetupTexts.MenuChanges(MenuTab?.Changes ?? 0, MenuTab?.ChangesByMenu ?? []);

    private SetupCard Card => NeedsNewerBay ? SetupTexts.TooOldCard(ProductInfo.Version, _theirVersion) : SetupTexts.NotConnectedCard();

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
        _work?.Cancel();
        foreach (var command in new[] { ConnectCommand, FindBayCommand, UpdateBayCommand, PutBayCommand, RestoreCutShortCommand })
        {
            (command as IDisposable)?.Dispose();
        }

        (OplTab as IDisposable)?.Dispose();
        (MenuTab as IDisposable)?.Dispose();
        (CardsTab as IDisposable)?.Dispose();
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
        }

        // While Installed Games still reads (covers after Connect), the read waits for its end, when this is called again.
        if (connected && _snapshot is null && _mode != Mode.NeedsNewerBay && IsIdle && !_reading() && !_installing() && !_appsBusy())
        {
            // The Connect reads this PC's cards too, as Memory cards hears of it (Connecting), so only once.
            ConnectCommand.Execute(null);
            return;
        }

        if (!connected && IsIdle)
        {
            // No read comes after Update Loadout Bay without a connection: the card is P2's again.
            SetAfterUpdate(false);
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

    /// <summary>Ctrl+Tab and Ctrl+Shift+Tab: the next tab, or the one before, round the three.</summary>
    public void SwitchTab(bool back) => Tab = (_tab + (back ? TabCount - 1 : 1)) % TabCount;

    /// <summary>
    /// Leaving the page while a tab has changes: "Leave PS2 Setup?", with Stay the confirm button and the default; null
    /// without changes, and while they are being saved, which goes on when the page is left.
    /// </summary>
    public Question? LeaveQuestion() => HasUnsavedEdits && !_saving ? AsQuestion(SetupTexts.Leave(OplChanges, MenuChanges)) : null;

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
    /// A card job's news link, clicked in the status (the owner's call 4): the Memory cards tab is shown, and follows it.
    /// </summary>
    public void FollowCardLink(Loadout.Cards.CardNewsLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        Tab = CardsIndex;
        _cards.FollowNewsLink(link);
    }

    /// <summary>
    /// The automatic backup's news (the spec's "PS2 Setup's status while it is the latest news"), on whichever tab is shown,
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
        var backups = _owner == AutoOwner;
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
        // whatever its kind (the UX review's G-96): shown as that tab's, or as the page's status on another tab; with a backup's
        // warning after it (M2), still that news.
        var appended = _appended is { } after && _status.Equals(after.Shown) ? after : ((PageStatus Kept, PageStatus Shown)?)null;
        var cardNews = _owner == CardsIndex || (_news[CardsIndex] is { } kept && (_status.Equals(kept) || appended?.Kept.Equals(kept) == true));
        var warns = status.Kind is StatusKind.Warn or StatusKind.Error;
        switch (Loadout.Cards.AutoBackupSession.InPs2Setup(IsIdle, CutShort is not null, own, backups, cardNews, warns))
        {
            case Loadout.Cards.AutoBackupInSetup.Show:
                Status = status;
                _owner = AutoOwner;
                break;
            case Loadout.Cards.AutoBackupInSetup.Base:
                Status = BaseStatus();
                break;
            case Loadout.Cards.AutoBackupInSetup.Append:
                // The fix 6 review's M2: the backup's warning or error after the news kept, which stays whose it was; a second
                // one goes after that news in place of the first.
                var owner = _owner;
                var under = appended?.Kept ?? _status;
                var shown = under with
                {
                    Kind = status.Kind == StatusKind.Error || under.Kind == StatusKind.Error ? StatusKind.Error : StatusKind.Warn,
                    Detail = Loadout.Cards.CardTexts.AfterKeptNews(under.Detail, status.Headline),
                };
                Status = shown;
                _owner = owner;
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
    /// joined to another (Tester J's J5); and shown as news that came by itself is (<see cref="ShowCardNews"/>): never over a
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
        var own = (_owner is NoOwner or BusyOwner) && _status.Kind is StatusKind.Warn or StatusKind.Error;
        switch (Loadout.Cards.AutoBackupSession.InPs2Setup(IsIdle, CutShort is not null, own, _owner == CardsIndex))
        {
            case Loadout.Cards.AutoBackupInSetup.Show:
                Status = news;
                _owner = CardsIndex;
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
        _owner = BusyOwner;
        _busyShown = busy;
        return true;
    }

    /// <summary>
    /// What keeps Loadout Bay busy changed (a game's install, Installed Games' read or the Apps page's work began or ended;
    /// MainViewModel tells it): a busy line <see cref="BayIsBusy"/> left in the status gives way to the line of what keeps
    /// Loadout Bay busy now, or, once nothing does, to the page's own status, so "Loadout Bay is installing a game" never
    /// outlasts the install (Tester H's H5; Core's rule, <see cref="SetupBusy.After"/>). Any other status stays.
    /// </summary>
    public void BayBusyChanged()
    {
        if (_owner != BusyOwner)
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
                break;
        }
    }

    /// <summary>
    /// P8's or P9's words while a game installs, Installed Games reads or the Apps page uses Loadout Bay; null while nothing
    /// does. Copy to… on the Memory cards tab lists the PS2's cards off with them meanwhile (Tester H's H4).
    /// </summary>
    internal (string Headline, string Detail)? BayBusyWords() => SetupBusy.Words(BusyNow());

    // What keeps Loadout Bay busy now, as P8 and P9 say it.
    private BayBusy BusyNow() => SetupBusy.Of(_installing(), _reading(), _appsBusy());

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
                return await SetupRestore.VersionsInTurnAsync(_turn, waiting, read.Host, read, paths, Copies, readable, stop.Token);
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
        catch (LoadoutBayException)
        {
            return (null, PathsTrouble.Unreachable);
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

        if (index == _tab)
        {
            Status = status;
            _owner = index;
        }
        else if (_status.Kind == StatusKind.Busy)
        {
            Status = BaseStatus();
        }
    }

    // The tab a status belongs to: 0 OPL's settings, 1 the Start-up menu, 2 Memory cards.
    private int IndexOf(ISetupTab tab) =>
        ReferenceEquals(tab, OplTab) ? 0
        : ReferenceEquals(tab, MenuTab) ? 1
        : ReferenceEquals(tab, CardsTab) ? CardsIndex
        : throw new ArgumentException("The tab isn't one of PS2 Setup's.", nameof(tab));

    // A read of the page's own: the tabs' earlier news gives way to what it finds, but a tab's that keeps its news while
    // it lasts, as a running card job's.
    private void ClearNews()
    {
        foreach (var tab in new[] { OplTab, MenuTab, CardsTab })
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
        : _snapshot is { } read && HasRead ? ReadStatus(read)
        : NotConnectedStatus();

    private static PageStatus ReadStatusOf(SetupSnapshot read, StartupMenuSet menus)
    {
        var builds = OplBuilds.Of(read);
        var choice = OplFiles.Choose(read, builds);
        var (headline, detail) = SetupTexts.Read(menus, choice, builds, read);
        return SetupTexts.ReadIsOk(menus, choice, builds) ? PageStatus.Ok(headline, detail) : PageStatus.Idle(headline, detail);
    }

    private PageStatus ReadStatus(SetupSnapshot read) => ReadStatusOf(read, _menus ?? StartupMenus.Of(read));

    private PageStatus NotConnectedStatus()
    {
        var (headline, detail) = SetupTexts.NotConnected(_hostFor().Trim().Length > 0);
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

    private async Task ConnectAsync()
    {
        if (!IsIdle)
        {
            return;
        }

        // P11: Read again drops the tabs' changes, once the new read has come; Stay reads nothing, this PC's cards included.
        var host = ReadyToRead();
        var drop = host is not null && HasUnsavedEdits;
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

        await ReadAsync(host, drop);
    }

    // The address to read through, or null, the status saying why not: no address (P1), or Loadout Bay busy (P8, P9).
    private string? ReadyToRead()
    {
        if (!IsIdle)
        {
            return null;
        }

        var host = _hostFor().Trim();
        if (host.Length == 0)
        {
            Status = NotConnectedStatus();
            return null;
        }

        return BayIsBusy() ? null : host;
    }

    // One read of the PS2's setup (P3), then on the same connection the check for saves cut short; a Loadout Bay too
    // old for PS2 Setup gets P7.
    private async Task ReadAsync(string host, bool drop)
    {
        // The put-right runs here unless Installed Games' Connect, which this read follows, has just run it (F6).
        IReadOnlyList<Loadout.Cards.CardFinding> found = [];
        var putRight = _cards.PutRights.ShouldFind(host);
        using var work = Begin(canCancel: true);
        var (headline, detail) = SetupTexts.Reading(host);
        Status = PageStatus.Busy(headline, detail);
        _dropped = null;

        // A read of the page's own: the tabs' earlier news gives way to what it finds. Memory card 1 and 2 say "Reading…".
        ClearNews();
        _cards.Reading(true);
        try
        {
            using var turn = await TakeTurnAsync(work.Token);
            using var bay = await LoadoutBayClient.ConnectAsync(host, cancellationToken: work.Token);
            if (SetupReader.TooOld(bay.Hello))
            {
                ShowTooOld(bay.Hello.Version);
                return;
            }

            SetupSnapshot read;
            Loadout.Cards.Ps2CardsRead? cards;
            try
            {
                read = await ReadSnapshotAsync(bay, host, work.Token);
                cards = await ReadCardsAsync(bay, read, work.Token);
            }
            catch (LoadoutBayException ex) when (ex.NeedsNewerBay)
            {
                ShowTooOld(bay.Hello.Version);
                return;
            }

            // The OPL tab's changes this read dropped, as it chose another settings file, are said once: as the read's
            // status, or after P12's words.
            Show(read, drop, bay.Hello, cards);
            var dropped = _dropped;
            _dropped = null;
            Status = dropped is null ? ReadStatus(read) : PageStatus.Warn(OplTexts.DroppedHeadline, dropped);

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
            ShowTooOld(theirs.Version);
        }
        catch (LoadoutBayException ex)
        {
            // P4 and P5 say so when the page shown is from an earlier read; P6 too. P4 links to Settings' PS2 address. With no
            // read shown, Memory cards' "The PS2" says it couldn't be reached.
            if (ex.Unreachable && !HasRead)
            {
                _cards.ShowPs2(Loadout.Cards.Ps2Shown.Unreachable);
            }

            var shown = _snapshot is not null ? _readAt : null;
            Status = ex.Unreachable
                ? PageStatus.Error(SetupTexts.CantReach(host, ex.Message, shown).Headline, SetupTexts.CantReach(host, ex.Message, shown).Detail) with { Link = SetupTexts.SettingsLink }
                : PageStatus.Error(SetupTexts.ReadFailed(ex.Message, shown).Headline, SetupTexts.ReadFailed(ex.Message, shown).Detail);
        }
        catch (OperationCanceledException)
        {
            var (cancelled, again) = SetupTexts.Cancelled(_snapshot is not null ? _readAt : null);
            Status = PageStatus.Warn(cancelled, again);
        }
        finally
        {
            _cards.Reading(false);
            End();
            SetAfterUpdate(false);
            _log.AddOnce(Status.LogLine);

            // Memory cards' news that came by itself and wasn't seen yet comes after the read's own, by its rule.
            if (!_cardNewsSeen)
            {
                ShowKeptCardNews();
            }
        }

        // The questions about saves that may not be whole come once the read is on screen and the turn is released.
        if (found.Count > 0)
        {
            await AnswerPutRightAsync(host, found);
        }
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
        if (!string.Equals(host, _elfHashesHost, StringComparison.OrdinalIgnoreCase))
        {
            _elfHashes = new ElfHashCache();
            _elfHashesHost = host;
        }

        return await SetupReader.ReadAsync(bay, host, _hashes, cancellationToken, _elfHashes, Followed());
    }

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
            _log.Add("Loadout couldn't check whether a save of PS2 Setup was cut short: " + ex.Message);
            return null;
        }
    }

    // Shows a read: with drop, the tabs' changes go first (P11's Read again); the tabs then hear of the read, Memory cards
    // with the PS2's cards read on its connection (null for a Loadout Bay too old for that tab alone). Such a Loadout Bay
    // (hello, the read's) has its version noted for that tab's Update Loadout Bay, whose words name what it replaces.
    private void Show(SetupSnapshot read, bool drop, BayHello hello, Loadout.Cards.Ps2CardsRead? cards)
    {
        if (drop)
        {
            OplTab?.DropChanges();
            MenuTab?.DropChanges();
        }

        if (Loadout.Cards.Ps2CardReader.TooOld(hello))
        {
            _theirVersion = read.BayVersion;
        }

        _snapshot = read;
        _readAt = DateTimeOffset.Now;
        _menus = StartupMenus.Of(read);
        _mode = Mode.Connected;
        _emptyNote = string.Empty;
        _stale = false;
        Summary = SetupTexts.Summary(_menus, OplBuilds.Of(read)).ToUpper(CultureInfo.InvariantCulture);
        OnModeChanged();
        _cards.ShowRead(read, cards);
        SnapshotChanged?.Invoke(this, EventArgs.Empty);
    }

    // P7: the card offers to update Loadout Bay, and no read is shown.
    private void ShowTooOld(string version)
    {
        _mode = Mode.NeedsNewerBay;
        _theirVersion = version;
        ClearNews();
        var hadRead = _snapshot is not null;
        _snapshot = null;
        _menus = null;
        Summary = string.Empty;
        var (headline, detail) = SetupTexts.TooOld(version, ProductInfo.Version);
        Status = PageStatus.Warn(headline, detail);
        OnModeChanged();
        if (hadRead)
        {
            SnapshotChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnModeChanged()
    {
        // With no read shown, Memory cards' "The PS2" says why: P7's Loadout Bay too old, or not connected.
        if (!HasRead)
        {
            _cards.ShowPs2(NeedsNewerBay ? Loadout.Cards.Ps2Shown.NeedsNewerBay : Loadout.Cards.Ps2Shown.NotConnected);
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
                        _turn, waiting, () => _saving = true, read.Host, read, request, Copies, CopiesRoot, () => DateTimeOffset.Now, _log, stop.Token, BayWire.Port);
                }
                finally
                {
                    _saving = false;
                }
            }

            _stale = result.Outcome is not (SaveOutcome.CopyFailed or SaveOutcome.Cancelled) && !await ReadAgainAsync(read.Host, saving.Headline, check);
            return result;
        }
        finally
        {
            End();
        }
    }

    // Reads the PS2 again after a change, on a connection of its own, under the change's headline; it can't be
    // cancelled. With check, the saves cut short are looked for again too. True when it read; Loadout Bay's failures
    // and the stores' are only logged, and End() keeps the page from staying busy whatever else goes wrong.
    private async Task<bool> ReadAgainAsync(string host, string headline, bool check)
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
            var cards = await ReadCardsAsync(bay, read, CancellationToken.None);
            var finds = check ? await CheckCutShortAsync(bay, host) : null;
            Show(read, drop: false, bay.Hello, cards);
            if (finds is not null)
            {
                SetCutShort(finds, host, fromRead: true);
            }

            return true;
        }
        catch (Exception ex) when (ex is LoadoutBayException or Microsoft.Data.Sqlite.SqliteException or System.IO.IOException)
        {
            _log.Add("PS2 Setup didn't read the PS2 again: " + ex.Message);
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

        if (!_cutShortFromRead || !HasRead)
        {
            if (ReadyToRead() is not { } host)
            {
                return;
            }

            await ReadAsync(host, drop: false);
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
            var stopped = result.Outcome is SaveOutcome.ChangedOnPs2 or SaveOutcome.PlaceGone or SaveOutcome.Cancelled ? PageStatus.Warn(headline, detail) : PageStatus.Error(headline, detail);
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
            Show(PageStatus.Warn(next.Headline, next.Detail));
            return;
        }

        var (done, then) = SetupTexts.CutShortRestored(asked, _menus ?? new StartupMenuSet([], null, null), result);
        if (tab is null)
        {
            Show(PageStatus.Ok(done, then));
        }
        else
        {
            Show(tab, PageStatus.Ok(done, then));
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

        var host = _snapshot?.Host ?? _hostFor().Trim();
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

    private async Task FindBayAsync()
    {
        if (!IsIdle)
        {
            return;
        }

        SetFinding(true);
        SetEmptyNote(BaySearch.Asking);
        BaySearchResult result;
        try
        {
            result = await BaySearch.RunAsync(SetEmptyNote, CancellationToken.None);
        }
        finally
        {
            SetFinding(false);
        }

        var chosen = result.Found.Count switch
        {
            0 => null,
            1 => result.Found[0],
            _ => _choose(new Question(
                    string.Create(CultureInfo.CurrentCulture, $"Found {result.Found.Count} Loadout Bays"),
                    "Choose the one Loadout connects to:",
                    "_Use this one",
                    "_Cancel",
                    Items: result.Found.Select(BaySearch.Line).ToList(),
                    ChooseItem: true)) is { } index ? result.Found[index] : null,
        };
        if (chosen is not null)
        {
            _useBay(chosen);
        }

        SetEmptyNote(
            result.Off ? NetworkSearch.OffLine
            : result.NoNetwork ? BaySearch.NoNetwork
            : chosen is not null ? "Found Loadout Bay " + chosen.Version + " at " + chosen.Address + ". Connect reads the PS2's setup."
            : result.Found.Count > 0 ? "Start Loadout Bay on the PS2, then Connect."
            : "No Loadout Bay answered. Check that it runs on the PS2, that the PS2 and this PC are on the same network, and that Windows Firewall lets Loadout through.");
        if (_mode == Mode.NotConnected && _snapshot is null && _status.Kind == StatusKind.Idle)
        {
            Status = NotConnectedStatus();
        }

        _log.Add("Find Bay: " + EmptyDetail);
    }

    // P7's Update Loadout Bay: Installed Games' Connect offers the update (or sends it, with the update check on), and
    // says how it went there; then the page reads. The busy card stays until the read after it ends (ReadAsync), or,
    // while another page uses Loadout Bay, until the read once that is done (Opened); when no read follows (no address,
    // or the update failed), it goes as the update ends, and a failed update puts the page's status back, which
    // UpdateBayFailed then turns into an Error that says so.
    private async Task UpdateBayAsync()
    {
        if (!IsIdle)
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
            await _updateBay();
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

        _log.Add(SetupTexts.UpdateFailedLog(ex.Message));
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
        OnPropertyChanged(nameof(EmptyHeadline));
        OnPropertyChanged(nameof(EmptyDetail));
    }

    private void SetEmptyNote(string note)
    {
        _emptyNote = note;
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
                if (_owner == IndexOf(tab))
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

    /// <summary>Cancel shows only while the card job can be stopped: never at a format or a card image's one write (C17-6).</summary>
    internal void CardJobCanStop(bool can) => SetCanCancel(can);

    /// <summary>The card job's kind changed: Cancel's tooltip says what stopping it does now (F10).</summary>
    internal void CardJobKindChanged() => OnPropertyChanged(nameof(CancelTip));

    /// <summary>
    /// While the card job asks a question: the status shows what it showed before the job, as nothing runs until the answer;
    /// the job's busy lines take it again once it goes on.
    /// </summary>
    internal void CardJobAsks()
    {
        if (_cardWork && Status.Kind == StatusKind.Busy)
        {
            Status = _before;
            _owner = _beforeOwner;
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
        _beforeOwner = _owner;
        _work = new CancellationTokenSource();
        _noCancel = !canCancel;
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
                    shownOwner = _owner;
                }

                Status = holder is { } other ? PageStatus.WaitingFor(other, BayUse.Setup) : shown;

                // What was shown comes back as it was, still whoever's it was; a busy line only while it is still true (H5).
                _owner = holder is null ? shownOwner : NoOwner;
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
            if (_beforeOwner == AutoOwner)
            {
                Status = BaseStatus();
            }
            else
            {
                Status = _before;
                _owner = _beforeOwner;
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
        OnPropertyChanged(nameof(CanCancel));
        OnPropertyChanged(nameof(CancelTip));
    }
}
