using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using Loadout.Artwork;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Images;
using Loadout.Library;
using Loadout.Metadata;
using Loadout.Persistence;
using Loadout.Vmc;

namespace Loadout.App;

/// <summary>
/// The Installed Games page. Connect reads the game list from Loadout Bay at the address in Settings;
/// until then it shows the list saved from the last Connect, with the cached cover or icon for each game.
/// Remove takes the selected games off the PS2 after the user confirms, and the editor below the
/// list changes the selected game's title and disc type in its header, and its compatibility modes
/// and transfer mode in its settings file in OPL's CFG folder, where OPL reads them. When Connect finds
/// a Loadout Bay of another version, it offers to send the one built with this Loadout.
/// </summary>
public sealed partial class InstalledGamesViewModel : ObservableObject, IFindsGames
{
    private readonly ArtworkCache _artwork;
    private readonly Func<string> _hostFor;
    private readonly Action<BayLibrary> _onRead;
    private readonly OperationLog _log;
    private readonly Func<Question, bool> _confirm;
    private readonly Func<Question, int?> _choose;
    private readonly BayFinder _finder;
    private readonly IDiscTitleCatalog _titles;
    private readonly Func<byte[]?> _bundledBay;
    private readonly Func<bool> _sendOlderBay;
    private readonly BayTurn _turn;
    private Loadout.Files.FilesPutRights? _filesPutRights;
    private Loadout.Files.OplMoveLook? _oplLook;
    private readonly Loadout.Files.FindsLine<PageStatus> _findsLine = new();

    // Where new partitions must end on each PS2's disk, asked at each Connect until its Loadout Bay tells it, then kept:
    // the free-space line says why it counts only part of the disk, and partitions already past it are told once.
    private readonly BayDiskLimits _limits = new();
    private InstalledGameRow? _selected;
    private InstalledGameRow[] _selection = [];
    private bool _connecting;
    private bool _puttingBay;

    // What PS2 Setup's rule for "Put Loadout Bay on the hard disk…" goes by (OffersPutBay): the PS2 as this page's Connect read it after the
    // list, only where Loadout Bay wasn't started from its place on the hard disk; null else.
    private Loadout.Setup.SetupSnapshot? _start;
    private int _connectRuns;
    private bool _connected;
    private bool _finding;
    private bool _everConnected;
    private BayOnStick? _onStick;

    // The news of a stick as the panel shows it; Status is another once anything took its place.
    private PageStatus? _stickStatus;
    private CancellationTokenSource? _searchRun;

    // The Connect as Loadout starts, until it has read the list: its Cancel. Null otherwise.
    private CancellationTokenSource? _startRun;
    private CancellationTokenSource? _pressedRun;
    private bool _afterChange;

    // The page's waits for Loadout Bay's turn, oldest first (its own and the check after Connect may overlap), which Cancel
    // stops; the selected game's settings read's own, which the next selection stops.
    private readonly List<CancellationTokenSource> _turnWaits = [];

    // Their "Waiting for Loadout Bay" lines in the status: which one shows, and what comes back as each wait ends.
    private readonly WaitLines<PageStatus> _waitLines;
    private CancellationTokenSource? _settingsWait;
    private PageStatus _status;

    // The header after the count of the games: the free room, or that it is a saved list; empty before a list.
    private string _afterCount = "";
    private string _editorTitle = "";
    private byte _editorDiscType;
    private DiscTypeChoice[] _discTypeChoices = DiscTypeChoicesFor(null);
    private string _editStatus = "";
    private bool _editFailed;
    private OplGameSettings? _settings;

    // The PS2 the list was read from, which alone Remove, Give memory cards… and Save change; null before a list, and for a saved
    // one an older Loadout kept, which names none.
    private ListedPs2? _listed;

    // After a Connect that failed at the PS2's list of games: that PS2.
    private ListedPs2? _listNotRead;

    // Nothing in the Transfer box, as nothing is known.
    private const int NoDma = -1;

    private const string Wait = "Wait for the current task to finish.";

    private const string ConnectFirst = "Connect first: this list is from the last time, and doesn't say which PS2 it is of.";

    // The editor's changes a Save didn't write, over a new read of the list (HeldGameEdits), and those of the modes, which wait
    // for the game's settings to be read again.
    private HeldGameEdits? _held;
    private HeldGameEdits? _heldSettings;
    private HeldSettingsChange? _heldSeveral;

    // What was typed for one game and not saved, while several are selected or selected again: it waits for that game to be selected alone, by the
    // person and not by the page's own replacing and selecting of rows.
    private HeldGameEdits? _typed;
    private bool _selectingSeveral;
    private bool _editsSaved;
    private int _editorDma = NoDma;
    private string _settingsStatus = "";
    private bool _settingsFailed;
    private bool _readingSettings;
    private int _settingsRead;

    public InstalledGamesViewModel(
        ArtworkCache artwork,
        Func<string> hostFor,
        Action<BayLibrary> onRead,
        OperationLog log,
        Func<Question, bool> confirm,
        Func<Question, int?> choose,
        Action<FoundBay> useBay,
        IDiscTitleCatalog titles,
        Func<byte[]?> bundledBay,
        Func<bool> sendOlderBay,
        BayTurn turn)
    {
        _turn = turn ?? throw new ArgumentNullException(nameof(turn));
        _waitLines = new WaitLines<PageStatus>(() => Status, status => Status = status);
        _choose = choose ?? throw new ArgumentNullException(nameof(choose));
        ArgumentNullException.ThrowIfNull(useBay);
        _titles = titles ?? throw new ArgumentNullException(nameof(titles));
        _bundledBay = bundledBay ?? throw new ArgumentNullException(nameof(bundledBay));
        _sendOlderBay = sendOlderBay ?? throw new ArgumentNullException(nameof(sendOlderBay));
        _artwork = artwork ?? throw new ArgumentNullException(nameof(artwork));
        _hostFor = hostFor ?? throw new ArgumentNullException(nameof(hostFor));
        _onRead = onRead ?? throw new ArgumentNullException(nameof(onRead));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _confirm = confirm ?? throw new ArgumentNullException(nameof(confirm));
        _finder = new BayFinder(hostFor, confirm, choose, useBay, _log);
        ConnectCommand = new AsyncRelayCommand(ConnectAsync);
        ReadAgainCommand = new AsyncRelayCommand(ReadAgainAsync);
        ReadUnderNewsCommand = new AsyncRelayCommand(ReadUnderNewsAsync);
        ConnectAtStartCommand = new AsyncRelayCommand(ConnectAtStartAsync);
        FindBayCommand = new AsyncRelayCommand(FindBayAsync);
        CancelSearchCommand = new RelayCommand(() =>
        {
            _searchRun?.Cancel();
            _startRun?.Cancel();
            _pressedRun?.Cancel();
            foreach (var wait in _turnWaits.ToArray())
            {
                wait.Cancel();
            }

            if (_filesPutRights?.Line is not null)
            {
                _filesPutRights.Cancel();
            }
        });
        RemoveCommand = new AsyncRelayCommand(RemoveAsync);
        GiveCardsCommand = new AsyncRelayCommand(GiveCardsAsync);
        ShowSavesCommand = new RelayCommand(() =>
        {
            if (CanShowSaves)
            {
                ShowSavesOf?.Invoke(_selection[0]);
            }
        });
        PutBayCommand = new AsyncRelayCommand(PutBayAsync);
        SaveEditCommand = new AsyncRelayCommand(SaveEditAsync);
        Several = new SeveralGamesViewModel(hasTransfer: true, SaveSeveralAsync);
        RevertCommand = new RelayCommand(Revert);
        for (var mode = 1; mode <= 8; mode++)
        {
            var choice = new CompatibilityModeChoice(mode);
            choice.PropertyChanged += (_, _) => OnEdited();
            CompatibilityModes.Add(choice);
        }

        Games.CollectionChanged += (_, _) => OnListChanged();
        Find = new FindGameViewModel(Games, NamesOf, GamesTexts.FindTip, OnFound, () => Several.IsDirty ? _selection : UnsavedEdits() is null ? [] : [_selected!]);
        _status = NotConnected();
    }

    /// <summary>Every game of the list, whatever <see cref="Find"/> hides.</summary>
    public ObservableCollection<InstalledGameRow> Games { get; } = new();

    /// <summary>Find a game, over this list. What it hides leaves the selection, so Remove… and Give memory cards… never reach it.</summary>
    public FindGameViewModel Find { get; }

    private static FindableGame NamesOf(object row) => row is InstalledGameRow game ? new(game.PartitionName, game.Title, game.DiscId) : new(string.Empty, null, null);

    // With the window's list the hidden rows have left the selection already, and it has told the page.
    private void OnFound()
    {
        var shown = Find.Among(_selection);
        if (shown.Length != _selection.Length)
        {
            SetSelection(shown);
        }

        if (_selected is { } game && !Find.Shows(game))
        {
            SelectedGame = shown.FirstOrDefault();
        }

        OnPropertyChanged(nameof(Summary));
    }

    public ICommand ConnectCommand { get; }

    /// <summary>The empty state's Find the PS2: the Settings search, with its result in the empty state's detail line.</summary>
    public ICommand FindBayCommand { get; }

    /// <summary>Stops the search that runs after Connect got no answer, or the page's wait for Loadout Bay.</summary>
    public ICommand CancelSearchCommand { get; }

    public ICommand RemoveCommand { get; }

    /// <summary>Gives the selected games that have no memory card, or a missing one, a new card in OPL's VMC folder.</summary>
    public ICommand GiveCardsCommand { get; }

    /// <summary>The line's "Put Loadout Bay on the hard disk…", which the Apps page asks about and does.</summary>
    public ICommand PutBayCommand { get; }

    /// <summary>The game's menu: the memory card it saves on, on PS2 Setup (<see cref="ShowSavesOf"/>).</summary>
    public ICommand ShowSavesCommand { get; }

    /// <summary>The Apps page's flow of it for the PS2 listed, with its busy lines; set by MainViewModel.</summary>
    public Func<Action<PageStatus>, Task<PutBayOutcome?>>? PutBayOnDisk { get; set; }

    /// <summary>
    /// True while the page offers to put Loadout Bay on the hard disk, by PS2 Setup's own rule and with its line and button
    /// (<see cref="Loadout.Setup.SetupTexts.OffersPutBay"/>).
    /// </summary>
    public bool OffersPutBay => _connected && _start is not null && Loadout.Setup.SetupTexts.OffersPutBay(_start);

    /// <summary>The line beside the button: where Loadout Bay runs from, and what it gains there.</summary>
    public string PutBayLine => _start is null ? string.Empty : Loadout.Setup.SetupTexts.PutBayLine(Loadout.Apps.PsApps.WhereBayRuns(_start.Info));

    public string PutBayLabel => _start is null ? string.Empty : Loadout.Setup.SetupTexts.PutBayButton(Loadout.Apps.PsApps.WhereBayRuns(_start.Info));

    /// <summary>Why that button is off though the page itself is free: what keeps Loadout Bay busy for the Apps page, which does it; null for nothing.</summary>
    public Func<string?>? PutBayWaits { get; set; }

    /// <summary>Whether the button is on: the page is free, and so is Loadout Bay for the Apps page, whose "is busy" would stay here after it.</summary>
    public bool CanPutBay => CanConnect && PutBayTip is null;

    /// <summary>The button's tooltip while it is off for that; null, for none, while it isn't.</summary>
    public string? PutBayTip => PutBayWaits?.Invoke();

    /// <summary>What keeps Loadout Bay busy changed, which MainViewModel tells.</summary>
    public void BayBusyChanged()
    {
        OnPropertyChanged(nameof(CanPutBay));
        OnPropertyChanged(nameof(PutBayTip));
        if (WaitsForOpl)
        {
            OnPropertyChanged(nameof(EmptyDetail));
        }
    }

    /// <summary>True while the Apps page puts Loadout Bay on the hard disk for this page, which reads nothing itself then.</summary>
    public bool IsPuttingBay => _puttingBay;

    /// <summary>Where the Loadout Bay of the last Connect was started from; null when it didn't say.</summary>
    public Loadout.Apps.BayPlace? BayRunsFrom { get; private set; }

    public ICommand SaveEditCommand { get; }

    /// <summary>Puts back the selected game's values as they were read.</summary>
    public ICommand RevertCommand { get; }

    /// <summary>The game the editor shows: the one the user selected last.</summary>
    public InstalledGameRow? SelectedGame
    {
        get => _selected;
        set
        {
            if (SetField(ref _selected, value))
            {
                LoadEditor(value);
                OnEditorChanged();
            }
        }
    }

    public PageStatus Status
    {
        get => _status;
        private set
        {
            var was = _status;
            SetField(ref _status, value);
            _findsLine.Now(value, value.Kind == StatusKind.Busy);
            OnPropertyChanged(nameof(ShownStatus));
            OnPropertyChanged(nameof(ShowsStatus));
            if ((was?.OplRuns, was?.LinkIsNext) != (value.OplRuns, value.LinkIsNext))
            {
                OnPropertyChanged(nameof(ConnectIsPrimary));
                OnListChanged();
            }
        }
    }

    /// <summary>The look for the Files tab's changes cut short after a Connect, which this page shows and cancels; set by MainViewModel.</summary>
    public Loadout.Files.FilesPutRights? FilesPutRights
    {
        get => _filesPutRights;
        set
        {
            _filesPutRights = value;
            if (value is not null)
            {
                value.LineChanged += (_, _) => OnLookChanged();
                value.Looked += (_, _) => _findsLine.Came(Status, Status.Kind == StatusKind.Busy);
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
                value.Looked += (_, _) => _findsLine.Came(Status, Status.Kind == StatusKind.Busy);
                value.Found += (_, _) => OnLookChanged();
            }
        }
    }

    /// <summary>
    /// What the status panel shows: <see cref="Status"/>, or a look's line over it (<see cref="PageStatus.Under"/>), or then what the Connect
    /// found of OPL's partition (<see cref="PageStatus.UnderOpl"/>), or that changes wait on the Files tab (<see cref="PageStatus.UnderFinds"/>),
    /// where Core's <see cref="Loadout.Files.FindsLine{T}"/> lets it.
    /// </summary>
    public PageStatus ShownStatus => Status.Under(_filesPutRights?.Line).Under(_oplLook?.Line)
        .UnderOpl(IsConnected && _findsLine.MayCover(Status) ? _oplLook?.FindingOf(ConsoleKey) : null)
        .UnderFinds(_findsLine.MayCover(Status) ? _filesPutRights?.Finds : null);

    /// <summary>
    /// Whether the panel stands there: not while the first page's card does and it would only say "Not connected" and what the card says too.
    /// </summary>
    public bool ShowsStatus => !(OffersGuide && ShownStatus is { Kind: StatusKind.Idle } shown && (shown == NotConnected(hasAddress: false) || shown == NotConnected(hasAddress: true)))

        // Nor while the list's place says the same from two PS2s on.
        && !(Games.Count == 0 && !NoGamesOnPs2 && Named is { } named && ShownStatus == PageStatus.Idle(named.Headline, named.Detail));

    // What stands in the list's place from two PS2s on: where Loadout is going, else that the PS2 picked isn't connected, and what to do.
    private (string Headline, string Detail)? Named => Going() ?? (Ps2Name is { } name ? (Ps2Texts.IsntConnected(name), Ps2Texts.StartIt) : null);

    private void OnLookChanged()
    {
        OnPropertyChanged(nameof(ShownStatus));
        OnPropertyChanged(nameof(ShowsStatus));
        OnPropertyChanged(nameof(IsSearching));
    }

    /// <summary>What the PS2 said of its setup at this page's last read; null before one, and for a list kept from before.</summary>
    internal BayConsoleInfo? ReadInfo { get; private set; }

    // Why nothing could be changed in OPL's partition at that read (BayLibrary.OplWaits), or null.
    private string? _oplWaits;

    /// <summary>The PS2's key as this page's list was read with it; null before a read, and for a PS2 whose Loadout Bay gives none.</summary>
    public string? ConsoleKey => _listed?.ConsoleKey;

    /// <summary>
    /// Connect once more by itself, after a change another page made to the hard disk or one that the PS2 cleared up, without the search on the
    /// network where nothing answers, and without a question (<see cref="ConnectedByItself"/>).
    /// </summary>
    public System.Windows.Input.ICommand ReadAgainCommand { get; }

    /// <summary>The same with this page on the screen: what it has just said of a job of its own, such as a save, stays once the games are read.</summary>
    public System.Windows.Input.ICommand ReadUnderNewsCommand { get; }

    // What the last Connect left in the status: anything else there is of a job, or came by itself.
    private PageStatus? _connectSaid;

    /// <summary>The Connect as Loadout starts (<see cref="ConnectAtStartAsync"/>).</summary>
    public System.Windows.Input.ICommand ConnectAtStartCommand { get; }

    /// <summary>
    /// The PS2 the list is of; null for a list saved without it. A page that only takes the games from it, as Artwork does, goes by the partition OPL
    /// used at this list's read (<see cref="ListedPs2.OplPartition"/>) until Loadout itself changed that (<see cref="DiskChanged"/>).
    /// </summary>
    public ListedPs2? Listed => _oplMayBeElsewhere ? _listed!.WithoutOpl() : _listed;

    // Loadout changed the hard disk's partitions since this list was read, OPL's maybe among them: what is no news to it is no reason to refuse the
    // other pages. This page's own changes still go by its list, which is read again as it is shown.
    private bool _oplMayBeElsewhere;

    /// <summary>Loadout, or what a Connect of another page read, says that the hard disk of <paramref name="ps2"/> isn't as this list was read.</summary>
    internal void DiskChanged(ListedPs2 ps2)
    {
        ArgumentNullException.ThrowIfNull(ps2);
        _oplMayBeElsewhere |= _listed?.MayBe(ps2) == true;
    }

    /// <summary>The PS2 this page's last Connect read, or whose list of games it couldn't; null before one, and where no PS2 answered it.</summary>
    internal ListedPs2? Reached => IsConnected ? _listed : _listNotRead;

    /// <summary>The version of the Loadout Bay this page's last Connect read from; null before one.</summary>
    public string? BayVersion { get; private set; }

    /// <summary>The page header's summary: "42 GAMES · 812.4 GB FREE OF 931.5 GB", or "42 GAMES · SAVED LIST"; "3 OF 42 GAMES · …" while Find a game holds text.</summary>
    public string Summary => _afterCount.Length == 0 ? "" : GamesTexts.Games(Games.Count, Find.Found) + " · " + _afterCount;

    /// <summary>"Connect", or "Connect again" once a list has been read.</summary>
    public string ConnectLabel => _connected ? "_Connect again" : "_Connect";

    /// <summary>
    /// Amber until the PS2's list is read, as while the one shown is from before; then a plain button, and while the PS2 changes OPL's partition or the
    /// status has what comes first (<see cref="PageStatus.LinkIsNext"/>). Plain too beside the empty state's own amber Connect: one of them is; and on the way
    /// to another PS2, where nothing is to be pressed.
    /// </summary>
    public bool ConnectIsPrimary => !_connected && !Status.OplRuns && !Status.LinkIsNext && Going() is null && !(!HasGames && ShowsConnectButtons);

    /// <summary>Whether the list on screen was read from Loadout Bay in this session; an update reconnects after its restart.</summary>
    public bool IsConnected => _connected;

    /// <summary>False while there is no list to show: the page shows its empty state and no details panel.</summary>
    public bool HasGames => Games.Count > 0;

    /// <summary>True when Connect read a list with no games in it, so the empty state points to Install.</summary>
    public bool NoGamesOnPs2 => _connected && Games.Count == 0;

    /// <summary>
    /// Whether a PS2 was ever connected with this Loadout's data: until then the empty state says what Loadout Bay is and how it gets onto the
    /// PS2 (<see cref="EmptyGames"/>). MainViewModel sets it from what is stored, and at each Connect.
    /// </summary>
    public bool EverConnected
    {
        get => _everConnected;
        set
        {
            _everConnected = value;
            OnListChanged();
        }
    }

    /// <summary>
    /// The empty state's Connect and Find the PS2: not where Install comes next, nor while the PS2 changes OPL's partition, as it is on then and at work, nor
    /// on the way to another PS2, which connects by itself.
    /// </summary>
    public bool ShowsConnectButtons => !NoGamesOnPs2 && !WaitsForOpl && Going() is null;

    // On the way to another PS2 the page says that one: it connects by itself, so nobody is told to do so once this one is done.
    private bool WaitsForOpl => !_connected && Status.OplRuns && Going() is null;

    public string EmptyHeadline => Empty.Headline;

    public string EmptyDetail => Empty.Detail;

    /// <summary>The empty state's link to the README's Get started.</summary>
    public bool OffersGuide => Empty.OffersGuide;

    /// <summary>The empty state's link "Put Loadout Bay on a USB stick…" between the text and the buttons, before the first copy.</summary>
    public bool OffersStick => Empty is { OffersStick: true, Steps.Count: 0 };

    /// <summary>The same link after the first copy, among the ones below the buttons.</summary>
    public bool OffersStickAgain => Empty is { OffersStick: true, Steps.Count: > 0 };

    /// <summary>The first page's last line: where to go with a PS2 that has no hard disk.</summary>
    public string WithoutHardDisk => Empty.WithoutHardDisk;

    public bool HasWithoutHardDisk => WithoutHardDisk.Length > 0;

    /// <summary>What to do on the PS2, once Loadout Bay is on a stick.</summary>
    public IReadOnlyList<BayStep> EmptySteps => Empty.Steps;

    public bool HasEmptySteps => EmptySteps.Count > 0;

    /// <summary>Whether this Loadout has a loadout-bay.elf inside; <see cref="BayStickOffer"/> sets it.</summary>
    public Func<bool> CarriesBay { get; set; } = () => false;

    /// <summary>What Loadout Bay was put on from here, now or before a restart; null before.</summary>
    public BayOnStick? OnStick
    {
        get => _onStick;
        set
        {
            _onStick = value;
            OnListChanged();
        }
    }

    /// <summary>How putting Loadout Bay on a stick ended, unless something runs here, whose own news the panel then shows.</summary>
    internal void ShowOnStick(PageStatus done)
    {
        if (Status.Kind != StatusKind.Busy)
        {
            Status = _stickStatus = done;
        }
    }

    /// <summary>"Eject E:" beside that news while it stands there; null takes it away.</summary>
    internal void ShowStickEject(Loadout.Drives.DriveTarget? drive) => ChangeStick(status => status with { Eject = drive, Link = drive is null ? "" : (status with { Eject = drive }).EjectLabel });

    /// <summary>That news with another second line, such as why Windows didn't eject the stick.</summary>
    internal void ShowStickLine(string line) => ChangeStick(status => status with { Detail = line });

    // Only while the panel still shows it: any other news of the page is left alone.
    private void ChangeStick(Func<PageStatus, PageStatus> change)
    {
        if (_stickStatus is { } mine && Status == mine)
        {
            Status = _stickStatus = change(mine);
        }
    }

    private Loadout.Setup.SetupCard OplChanges => Loadout.Files.FilesTexts.OplChangesCard("its games", ReadsAfterOpl?.Invoke() == true);

    /// <summary>Whether this Loadout runs the change of OPL's partition, or follows it to its end: the games are read by themselves then.</summary>
    public Func<bool>? ReadsAfterOpl { get; set; }

    // The ELF is only read where the answer needs it.
    private EmptyGames Empty => WaitsForOpl ? new EmptyGames(OplChanges.Headline, OplChanges.Detail, OffersGuide: false)
        : Named is { } named && !NoGamesOnPs2 ? new EmptyGames(named.Headline, named.Detail, OffersGuide: false) : EmptyGames.Of(NoGamesOnPs2, _everConnected, !NoGamesOnPs2 && !_everConnected && CarriesBay(), _onStick);

    /// <summary>
    /// True from a Connect's start to its end, Loadout Bay's update and the Connect after it included: the Apps page
    /// waits for it, as Loadout Bay serves one connection at a time.
    /// </summary>
    public bool IsConnectRunning => _connectRuns > 0;

    /// <summary>False while a Connect is running, so the button cannot start a second one, and while Loadout goes to another PS2, which connects.</summary>
    public bool CanConnect => IsFree && !LeavesPs2();

    /// <summary>Whether nothing of this page uses Loadout Bay.</summary>
    internal bool IsFree => !_connecting && !_finding && !_puttingBay;

    /// <summary>
    /// True while the search for the PS2 runs, for a Connect or Find the PS2, while the page waits for Loadout Bay's turn, while Loadout
    /// connects, pressed or by itself as it starts, until the list is read, or while files are checked after a change that didn't finish, so Cancel shows.
    /// </summary>
    public bool IsSearching => _searchRun is not null || _startRun is not null || _pressedRun is not null || _turnWaits.Count > 0 || _filesPutRights?.Line is not null;

    /// <summary>
    /// True when the last Connect's Cancel stopped it as Loadout started, or stopped its wait for Loadout Bay, or it had no address and its search
    /// ended without a PS2 to connect to: nothing was read, so nothing follows it (the check for saves cut short, the read of Apps or PS2 Setup).
    /// False again at the next Connect.
    /// </summary>
    public bool ConnectCancelled { get; private set; }

    /// <summary>
    /// True after a Connect that nobody pressed, as Loadout starts or to read the games again (<see cref="ReadAgainCommand"/>), until the next
    /// one: nothing that follows it asks. Somebody may be typing on any page by then, whose Enter would answer.
    /// </summary>
    public bool ConnectedByItself { get; private set; }

    public bool IsFinding => _finding;

    public bool CanFind => CanConnect && WhyAddressStays() is null;

    public string FindLabel => _finding ? BaySearch.Searching : BaySearch.ButtonLabel;

    public string FindStatus => _finding ? "Searching" : "";

    /// <summary>True when every selected game is one Loadout Bay can remove, in a list that says which PS2 it is of.</summary>
    public bool CanRemove => _listed is not null && !IsSilent && !_connecting && !_puttingBay && !LeavesPs2() && _selection.Length > 0 && _selection.All(BayGameChanges.CanRemove);

    /// <summary>True when the list was read from the PS2 and a selected game has no memory card, or a missing one.</summary>
    public bool CanGiveCards => !_connecting && !_puttingBay && !LeavesPs2() && _connected && _selection.Any(game => game.CanGetMemoryCard);

    /// <summary>What Give memory cards… does, or why it is off.</summary>
    public string GiveCardsTip => CanGiveCards ? GamesTexts.GiveCardsTip
        : _connecting || _puttingBay ? Wait
        : !_connected ? GamesTexts.GiveCardsConnectFirst
        : _selection.Length == 0 ? GamesTexts.GiveCardsSelectFirst
        : GamesTexts.NoneNeedsACard(_selection);

    /// <summary>True while the list is the connected PS2's and one whole game of it is selected, whose saves the menu can show.</summary>
    public bool CanShowSaves => _connected && !_connecting && !_puttingBay && !LeavesPs2() && _selection is [{ Incomplete: false } game] && DiscId.TryParse(game.DiscId, out _);

    /// <summary>True when one whole game is selected, so the editor has a header to change.</summary>
    public bool CanEdit => _listed is not null && !_connecting && !_puttingBay && _selection.Length == 1 && _selected is not null && BayGameChanges.CanEdit(_selected);

    /// <summary>True once the selected game's settings file has been read, so its modes can be changed.</summary>
    public bool CanEditSettings => CanEdit && _settings is not null;

    /// <summary>GAME DETAILS with several games selected.</summary>
    public SeveralGamesViewModel Several { get; }

    /// <summary>True while the details panel has fields to change: one game's, or those of several (<see cref="Several"/>).</summary>
    public bool HasFields => CanEdit || Several.IsShown;

    /// <summary>True while one game is selected, also one that can't be changed, or several that can: the details panel's heading then says which, or how many.</summary>
    public bool NamesGame => (_selection.Length == 1 && _selected is not null) || Several.IsShown;

    /// <summary>
    /// That game in the heading, its disc and its partition (<see cref="GamesTexts.GameLine"/>); for several how many, and which of them are left out,
    /// as an unfinished install is, or a game whose settings OPL keeps under another name.
    /// </summary>
    public string GameLine => _selection.Length > 1 ? GamesTexts.Count(_selection.Length) + (LeftOut() is { Count: > 0 } left ? " · " + GamesTexts.NotFor(left) : string.Empty)
        : _selected is { } game ? GamesTexts.GameLine(game.DiscId, game.PartitionName) : string.Empty;

    /// <summary>What the heading's tooltip says: what a partition is, or of several games those left out and why; null for none.</summary>
    public string? GameLineTip => _selection.Length > 1 ? GamesTexts.NotForTip(LeftOut()) : GamesTexts.PartitionTip;

    /// <summary>The details panel's (i), with the name of OPL's settings file of the one game selected.</summary>
    public string DetailsTip => GamesTexts.DetailsTip(_selection.Length > 1 || _selected is not { } game ? null : OplGameSettings.FileOf(game));

    /// <summary>Why the details panel shows no editor, in the line it shows instead; empty while it can edit.</summary>
    public string EditorHint =>
        _listed is null ? ConnectFirst
        : _selection.Length == 0 || _selected is null ? GamesTexts.SelectAGame
        : _selection.Length > 1 ? SeveralHint()
        : !BayGameChanges.CanEdit(_selected) ? GamesTexts.WhyNotChanged(GamesTexts.WhyNot(_selected) ?? WhyLeftOut.OtherName, several: false)
        : _connecting || _puttingBay ? Wait
        : "";

    /// <summary>Remove's tooltip: what it does, or why it is off for a list that names no PS2.</summary>
    public string RemoveTip => _listed is null && Games.Count > 0 ? ConnectFirst : IsSilent ? GamesTexts.RemoveNoAnswer : "Deletes the selected games, whole or incomplete, from the PS2's hard disk.";

    /// <summary>True when a value in the editor differs from what was read.</summary>
    public bool IsDirty =>
        _selected is { } game
        && (TitleText.FitFullTitle(EditorTitle.Trim()) != game.Title
            || EditorDiscType != game.DiscType
            || (_settings is not null && (EditorModes() != _settings.CompatibilityModes || EditorDma != _settings.Dma)));

    public bool TitleIsBlank => EditorTitle.Trim().Length == 0;

    /// <summary>Save changes is enabled only when there is a change to save and the game keeps a title.</summary>
    public bool CanSave => CanEdit && IsDirty && !TitleIsBlank && !LeavesPs2();

    public string EditorTitle
    {
        get => _editorTitle;
        set
        {
            if (SetField(ref _editorTitle, value ?? ""))
            {
                OnPropertyChanged(nameof(TitleIsBlank));
                OnEdited();
            }
        }
    }

    /// <summary>OPL's compatibility modes 1 to 8, one bit each of <c>$Compatibility</c>.</summary>
    public ObservableCollection<CompatibilityModeChoice> CompatibilityModes { get; } = new();

    /// <summary>OPL's transfer modes, in the order of its game settings: the index is <c>$DMA</c>.</summary>
    public IReadOnlyList<string> DmaChoices { get; } = OplGameSettings.DmaLabels;

    /// <summary>The transfer chosen; <see cref="NoDma"/> while neither the game's settings nor the list say it.</summary>
    public int EditorDma
    {
        get => _editorDma;
        set
        {
            if (SetField(ref _editorDma, value))
            {
                OnEdited();
            }
        }
    }

    public DiscTypeChoice[] DiscTypeChoices
    {
        get => _discTypeChoices;
        private set => SetField(ref _discTypeChoices, value);
    }

    public byte EditorDiscType
    {
        get => _editorDiscType;
        set
        {
            if (SetField(ref _editorDiscType, value))
            {
                OnEdited();
            }
        }
    }

    /// <summary>True while the selected game's OPL settings are being read.</summary>
    public bool IsReadingSettings
    {
        get => _readingSettings;
        private set => SetField(ref _readingSettings, value);
    }

    /// <summary>The details panel's help line: the last save's result, or else whether the OPL settings were read.</summary>
    public string DetailsHelp => _editStatus.Length > 0 ? _editStatus : _settingsStatus;

    public bool DetailsHelpIsError => _editStatus.Length > 0 ? _editFailed : _settingsFailed;

    /// <summary>Every game selected in the list, for Remove; none that Find a game hides.</summary>
    public void SetSelection(IReadOnlyList<InstalledGameRow> selected)
    {
        ArgumentNullException.ThrowIfNull(selected);
        _selection = Find.Among(selected);
        ShowSeveral();
        OnPropertyChanged(nameof(CanRemove));
        OnPropertyChanged(nameof(CanGiveCards));
        OnPropertyChanged(nameof(GiveCardsTip));
        OnPropertyChanged(nameof(CanShowSaves));
        OnEditorChanged();
        if (!_selectingSeveral && _selection is [var alone])
        {
            var typed = _typed;
            _typed = null;
            if (typed?.PartitionName == alone.PartitionName)
            {
                ShowEditsAgain(typed);
                if (_settings is not null)
                {
                    // Read already: no read brings them.
                    ShowSettingsEditsAgain();
                }
            }
        }
    }

    public void ShowSavedList(SavedInstalledGames saved)
    {
        ArgumentNullException.ThrowIfNull(saved);
        if (saved.Games.Count == 0)
        {
            return;
        }

        (_listed, _oplMayBeElsewhere) = (saved.Ps2, false);
        ShowGames(saved.Games);
        OnPropertyChanged(nameof(RemoveTip));
        SavedList = "Showing the list from the last Connect, " + saved.SavedAt.ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture) + ".";
        Status = PageStatus.Idle(Ps2Name is { } name ? Ps2Texts.IsntConnected(name) : "Not connected", SavedList + (_listed is null ? " Connect to change its games." : string.Empty));
        SetHeader(SavedListHeader);
    }

    /// <summary>What a page's header says of a list from an earlier run.</summary>
    internal const string SavedListHeader = "SAVED LIST";

    /// <summary>What the list shown is until a Connect or an install reads it: "Showing the list from the last Connect, 27 Nov 2026, 10:42."; null once one did, and for none.</summary>
    internal string? SavedList { get; private set; }

    private PageStatus NotConnected() => Going() is { } going ? PageStatus.Idle(going.Headline, going.Detail) : NotConnectedYet();

    private PageStatus NotConnectedYet() =>
        Ps2Name is { } name ? PageStatus.Idle(Ps2Texts.IsntConnected(name), Ps2Texts.StartIt) : NotConnected(hasAddress: !BayFinder.ConnectLooks(_hostFor()));

    private static PageStatus NotConnected(bool hasAddress) => PageStatus.Idle("Not connected", BaySearch.Start(hasAddress));

    private void SetHeader(string afterCount)
    {
        _afterCount = afterCount;
        OnPropertyChanged(nameof(Summary));
    }

    private void ShowGames(IReadOnlyList<InstalledGameRow> games)
    {
        SavedList = null;
        Find.Read(games);
        Games.Clear();
        foreach (var game in GameListSort.ByTitle(games, game => game.Title))
        {
            Games.Add(game with { ArtPath = _artwork.CoverOrIconPath(game.DiscId) });
        }
    }

    // The list is on screen by now, and the covers fill in as they arrive. It is whole without them,
    // so a failure here is only logged.
    private async Task ReadCoversAsync(string host, CancellationToken stop)
    {
        var discs = Games
            .Where(game => game.ArtPath is null && BayGameChanges.CanEdit(game))
            .Select(game => DiscId.TryParse(game.DiscId, out var disc) ? disc : (DiscId?)null)
            .OfType<DiscId>()
            .ToList();
        if (discs.Count == 0)
        {
            return;
        }

        var shown = Status;
        var progress = new Progress<CoverReadProgress>(step =>
        {
            ShowCover(step.ReadDiscId);
            Status = PageStatus.Busy(
                "Reading covers from the PS2",
                string.Create(CultureInfo.InvariantCulture, $"{step.Done} of {step.Total}"),
                step.Done * 100.0 / step.Total);
        });
        try
        {
            using var turn = await TakeTurnAsync();
            if (turn is null)
            {
                _log.Add("Covers weren't read from the PS2: " + BayTurn.Cancelled);
            }
            else
            {
                var read = await BayArtwork.ReadCoversAsync(host, discs, _artwork, progress, cancellationToken: stop);
                _log.Add(string.Create(CultureInfo.InvariantCulture, $"Read {read} of {discs.Count} covers from the PS2."));
            }
        }
        catch (Exception ex) when (ex is LoadoutBayException or IOException or UnauthorizedAccessException)
        {
            _log.Add("Covers weren't read from the PS2: " + LoadoutBayException.LogTextOf(ex));
        }

        Status = shown;
    }

    // Files that writes cut short left in OPL's partition only take room there, which a Loadout Bay update and cards need.
    private async Task ClearLeftoversAsync(string host)
    {
        try
        {
            using var turn = await TakeTurnAsync();
            if (turn is null)
            {
                _log.Add("Unfinished files in OPL's partition on the PS2 weren't deleted: " + BayTurn.Cancelled);
                return;
            }

            var leftovers = await BayLeftovers.ClearAsync(host);
            foreach (var file in leftovers.Where(file => file.PutBack))
            {
                _log.Add("Put a game's OPL settings back on the PS2, which a write cut short had left as " + file.Path + ".");
            }

            foreach (var file in leftovers.Where(file => file.Problem is not null))
            {
                _log.Add("The unfinished file " + file.Path + " in OPL's partition on the PS2 stays. " + file.Problem);
            }

            foreach (var file in leftovers.Where(file => file.Stays))
            {
                _log.Add(file.StaysLine);
            }

            var cleared = leftovers.Where(file => file is { PutBack: false, Stays: false, Problem: null }).ToList();
            if (cleared.Count > 0)
            {
                _log.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"Deleted {cleared.Count} unfinished {(cleared.Count == 1 ? "file" : "files")} from OPL's partition on the PS2, left by writes cut short: ")
                    + string.Join(", ", cleared.Select(file => file.Path + " (" + BackupViewModel.Size(file.Bytes) + ")")) + ".");
            }

            if (leftovers.Any(file => file.PutBack))
            {
                await ReadSettingsPutBackAsync(host);
            }
        }
        catch (LoadoutBayException ex)
        {
            _log.Add("Unfinished files in OPL's partition on the PS2 weren't deleted: " + ex.LogText);
        }
    }

    // The list was read while these games' settings had no name: its rows say now what is in them. The caller holds Loadout Bay's turn.
    private async Task ReadSettingsPutBackAsync(string host)
    {
        try
        {
            using var bay = await ListRead().ConnectAsync(host);
            var read = await BayMemoryCards.WithSettingsAsync(bay, [.. Games]);
            ChangeRows(row => Loadout.Cards.CardGames.Followed(row, read));
        }
        catch (LoadoutBayException ex)
        {
            _log.Add("The settings put back weren't read for the list: " + ex.LogText);
        }
    }

    /// <summary>
    /// Loadout Bay's turn (<see cref="BayTurn"/>) for one call or connection of this page, or of the check after its
    /// Connect, to dispose right after it: at once while nothing else uses Loadout Bay; else Cancel shows, and once the wait
    /// has lasted about a second (<see cref="TurnWait"/>) the status says "Waiting for Loadout Bay" and for what, and what it
    /// said before comes back once the wait ends. Two waits at once
    /// (the check after Connect, and Remove…) never clear each other's line, nor bring back the line of one that is over
    /// (<see cref="WaitLines{T}"/>). Null when Cancel stopped the wait.
    /// </summary>
    public async Task<IDisposable?> TakeTurnAsync()
    {
        using var wait = new CancellationTokenSource();
        var waiting = new TurnWait(
            holder =>
            {
                if (holder is null)
                {
                    _turnWaits.Remove(wait);
                    _waitLines.Ended(wait);
                }
                else if (!_turnWaits.Contains(wait))
                {
                    _turnWaits.Add(wait);
                    _waitLines.Waits(wait);
                }

                OnPropertyChanged(nameof(IsSearching));
            },
            holder =>
            {
                // Null once the wait has ended, which its line knows already.
                if (holder is { } other)
                {
                    _waitLines.Says(wait, PageStatus.WaitingFor(other, BayUse.InstalledGames));
                }
            });
        return await _turn.TakeOrNullAsync(BayUse.InstalledGames, waiting, wait.Token);
    }

    // Replacing a row would drop it from the selection, so a selected row gets its cover from the next list.
    private void ShowCover(string? discId)
    {
        for (var i = 0; discId is not null && i < Games.Count; i++)
        {
            var game = Games[i];
            if (game.DiscId == discId && game.ArtPath is null && game != _selected && !_selection.Contains(game))
            {
                Games[i] = game with { ArtPath = _artwork.CoverOrIconPath(discId) };
            }
        }
    }

    /// <summary>A game's picture on this PC is another one now, as the person's own: the list shows it, and none where there is none any more.</summary>
    public void CoverChanged(DiscId disc)
    {
        var path = _artwork.CoverOrIconPath(disc.Canonical);
        ChangeRows(row => row.DiscId == disc.Canonical ? row with { ArtPath = path } : row);
    }

    /// <summary>
    /// One of OPL's game cards was deleted or put back (PS2 Setup's Memory cards tab, or a Connect that finished such a delete): the
    /// rows of the games that named it, or name it again, say so at once, so Give memory cards… is offered for one left without.
    /// </summary>
    public void OplCardChanged(Loadout.Cards.OplCardNow card)
    {
        ArgumentNullException.ThrowIfNull(card);
        ChangeRows(card.Of);
    }

    /// <summary>
    /// PS2 Setup's Connect read the installed games again, with the cards their OPL settings name now: the rows here
    /// follow, so the two pages never say two things of one game's card. Nothing for a list that isn't a Connect's own.
    /// </summary>
    public void CardsRead(IReadOnlyList<InstalledGameRow> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (IsConnected)
        {
            ChangeRows(row => Loadout.Cards.CardGames.Followed(row, read));
        }
    }

    /// <summary>
    /// PS2 Setup listed OPL's cards on the hard disk, <paramref name="there"/>, as after a change of their folder on its Files tab: the rows say
    /// which of their games' cards are there. Nothing for a list that isn't a Connect's own.
    /// </summary>
    public void CardFilesRead(IReadOnlyList<(string Name, long Size, DateTime? Modified)> there, ListedPs2 ps2)
    {
        ArgumentNullException.ThrowIfNull(there);
        ArgumentNullException.ThrowIfNull(ps2);

        // Another PS2 at the address has other cards: they say nothing of these games.
        if (IsConnected && _listed?.Other(ps2) is null)
        {
            var (before, now) = (Games.ToList(), Loadout.Cards.CardGames.WithCards([.. Games], there));
            ChangeRows(row => now[before.IndexOf(row)]);
        }
    }

    // The rows as change gives them. One that is replaced drops out of the list's selection: several games selected are selected again, with their change.
    private void ChangeRows(Func<InstalledGameRow, InstalledGameRow> change)
    {
        if (_selection.Length < 2)
        {
            ReplaceRows(change);
            return;
        }

        var (several, pending, before) = (_selection, Several.Change, Games.ToList());
        HoldTyped();
        _selectingSeveral = true;
        try
        {
            ReplaceRows(change);
        }
        finally
        {
            _selectingSeveral = false;
        }

        if (!before.SequenceEqual(Games))
        {
            SelectSeveral(RowsOf(several), pending);
        }
    }

    // Each row as change gives it; one that stays the same isn't replaced, which would drop it from the selection.
    private void ReplaceRows(Func<InstalledGameRow, InstalledGameRow> change)
    {
        var (shown, edits) = (_selection.Length <= 1 ? _selected : null, UnsavedEdits());
        for (var i = 0; i < Games.Count; i++)
        {
            var now = change(Games[i]);
            if (now == Games[i])
            {
                continue;
            }

            var wasShown = shown is not null && ReferenceEquals(Games[i], shown);
            Games[i] = now;

            // The one in the editor stays there, with what was typed and not saved.
            if (wasShown && edits is not null)
            {
                ShowEditsAgain(edits);
            }
            else if (wasShown)
            {
                SelectedGame = now;
            }
        }
    }

    // Games selected before, as their rows are now.
    private InstalledGameRow[] RowsOf(IReadOnlyList<InstalledGameRow> games) => [.. Games.Where(row => games.Any(game => game.PartitionName == row.PartitionName))];

    private void HoldTyped() => _typed = UnsavedEdits()?.With(_heldSettings) ?? _heldSettings ?? _typed;

    /// <summary>Opens PS2 Setup's Memory cards tab on the first card no game uses: the button of Give memory cards… without room; null for none.</summary>
    public Action? OpenMemoryCards { get; init; }

    /// <summary>The way to a bigger OPL partition for something of that many bytes that had no room in it; null where Loadout can't make it bigger.</summary>
    public Func<long, OplWay?> Bigger { get; init; } = _ => null;

    /// <summary>"Make OPL's partition bigger…" of Give memory cards…, whose question it closes; null where nothing leads there.</summary>
    public Action<OplWay>? ChangeOplSize { get; init; }

    /// <summary>Opens that tab on the card a game saves on.</summary>
    public Action<InstalledGameRow>? ShowSavesOf { get; init; }

    /// <summary>Keeps the titles of the games removed, by disc ID, so the memory cards they leave keep their names on PS2 Setup's Memory cards tab.</summary>
    public Action<IEnumerable<(string DiscId, string Title)>>? KeepTitles { get; init; }

    /// <summary>
    /// Give memory cards… gave a game a card, or a game was removed, and the list was read again after it: PS2 Setup's Memory cards tab,
    /// which lists OPL's cards by their games, reads them again.
    /// </summary>
    public event EventHandler? Ps2CardsChanged;

    // GAME DETAILS for the games selected: those of them whose settings Loadout writes.
    private void ShowSeveral() =>
        Several.Show(_selection.Length > 1 ? [.. _selection.Where(CanChange).Select(game => new SelectedGameSettings(game.PartitionName, game.Opl))] : []);

    private static bool CanChange(InstalledGameRow game) => GamesTexts.WhyNot(game) is null;

    // The others of them, which Ctrl+A takes too: left out by themselves, and named.
    private List<LeftOutGame> LeftOut() =>
        [.. _selection.Select(game => GamesTexts.WhyNot(game) is { } why ? new LeftOutGame(game.Title, why) : null).OfType<LeftOutGame>()];

    // Why several games have no fields.
    private string SeveralHint() =>
        _selection.Any(game => BayGameChanges.CanEdit(game) && game.Startup is null) ? GamesTexts.SeveralConnectFirst
        : !_selection.Any(CanChange) ? GamesTexts.NoneCanBeChanged(LeftOut())
        : _connecting || _puttingBay ? Wait
        : string.Empty;

    /// <summary>Selects these rows in the list, which SelectedItems can't be bound for; the list on the screen sets it, null while there is none.</summary>
    public Action<IReadOnlyList<InstalledGameRow>>? SelectInList { get; set; }

    /// <summary>Selects the several games selected before in a list just made with its page, their change with them; false where there were none or one.</summary>
    public bool SelectSeveralAgain()
    {
        if (_selection.Length < 2 || RowsOf(_selection) is not { Length: > 1 } several)
        {
            return false;
        }

        SelectSeveral(several, Several.Change);
        return true;
    }

    // Several games selected again, whose rows were read or written again, and the change of theirs that wasn't saved.
    private void SelectSeveral(IReadOnlyList<InstalledGameRow> games, SettingsChange change)
    {
        HoldTyped();
        foreach (var game in games)
        {
            Find.MustShow(game);
        }

        _selectingSeveral = true;
        try
        {
            SelectInList?.Invoke(games);
        }
        finally
        {
            _selectingSeveral = false;
        }

        if (!_selection.SequenceEqual(games))
        {
            SelectedGame = games[0];
            SetSelection(games);
        }

        Several.Hold(change);
    }

    private Task ConnectAsync() => LeavesPs2() ? Task.CompletedTask : ConnectAsync(searchIfUnreachable: true);

    /// <summary>
    /// Connect, for "Update Loadout Bay" on another page: reads the game list and offers to update Loadout Bay, or with the
    /// update check on sends the update, as Connect here does. What that page then says too, in the words and with the link
    /// this one has: why Loadout Bay wasn't updated, or that it wasn't saved. Null where it was, where the person said no,
    /// and where there was nothing to send.
    /// </summary>
    public async Task<PageStatus?> ConnectAndOfferUpdateAsync()
    {
        _notUpdated = null;
        if (CanConnect)
        {
            await ConnectAsync(searchIfUnreachable: true);
        }

        return _notUpdated;
    }

    // What the last Connect came to where it couldn't update Loadout Bay, or not save it.
    private PageStatus? _notUpdated;

    /// <summary>
    /// The Connect as Loadout starts, for Settings' <see cref="BaySearch.ConnectsAtStart"/>. Nobody pressed anything, so it goes only to the
    /// address there and never looks on the network; a PS2 that is off is said in grey, over the list from before; another version of Loadout Bay
    /// that a Connect would ask about is said and asked about at the next one. Cancel stops it until the list is read, and a game selected
    /// meanwhile stays selected.
    /// </summary>
    private async Task ConnectAtStartAsync()
    {
        if (!CanConnect || _hostFor().Trim().Length == 0)
        {
            return;
        }

        using var run = new CancellationTokenSource();
        _startRun = run;
        try
        {
            await RunConnectAsync(() => ConnectOnceAsync(searchIfUnreachable: false, run), byItself: true);
        }
        finally
        {
            EndStartRun();
        }
    }

    // The Cancel of a Connect, pressed or as Loadout starts, ends with it, or once the list is read.
    private void EndStartRun()
    {
        if (_startRun is not null || _pressedRun is not null)
        {
            (_startRun, _pressedRun) = (null, null);
            OnPropertyChanged(nameof(IsSearching));
        }
    }

    // Without an address in Settings, or an answer there, Loadout looks for the PS2 on the network once for this click.
    private Task ConnectAsync(bool searchIfUnreachable) => RunConnectAsync(() => ConnectOnceAsync(searchIfUnreachable));

    // The list read again after a change of this page's, whose news come back once it is. Nobody pressed this one, so it has no Cancel, which would leave its own
    // words in their place, over a list from before the change.
    private async Task ReadAfterChangeAsync(Func<Task> connect)
    {
        _afterChange = true;
        try
        {
            await connect();
        }
        finally
        {
            _afterChange = false;
        }
    }

    // The whole of a Connect, the search before it, the update of Loadout Bay it may send and the Connect after it included.
    private async Task RunConnectAsync(Func<Task> connect, bool byItself = false)
    {
        ConnectedByItself = byItself;
        _connectRuns++;
        OnPropertyChanged(nameof(IsConnectRunning));
        try
        {
            await connect();
        }
        finally
        {
            _connectSaid = Status;
            _connectRuns--;
            OnPropertyChanged(nameof(IsConnectRunning));
        }
    }

    private Task ReadAgainAsync() => RunConnectAsync(() => ConnectOnceAsync(searchIfUnreachable: false), byItself: true);

    private async Task ReadUnderNewsAsync()
    {
        var news = Status.Equals(_connectSaid) ? null : Status;
        await ReadAgainAsync();
        if (news is not null && Status.Kind == StatusKind.Ok && Status.Equals(_connectSaid))
        {
            Status = news;
        }
    }

    // start is the Connect as Loadout starts, by its Cancel; null for every other.
    private async Task ConnectOnceAsync(bool searchIfUnreachable, CancellationTokenSource? start = null)
    {
        var host = _hostFor().Trim();
        if (host.Length == 0)
        {
            if (searchIfUnreachable && BayFinder.ConnectLooks(host))
            {
                await FindAndConnectAsync();
                return;
            }

            Status = PageStatus.NoAddress;
            return;
        }

        BeginWork(PageWork.Reads);
        Status = PageStatus.Busy(Ps2Name is { } name ? Ps2Texts.Connecting(name) : "Connecting to Loadout Bay", host);
        var otherVersion = false;
        var unreachable = false;
        (ListedPs2 Ps2, string Version)? another = null;
        BayHello? answered = null;
        ConnectCancelled = false;
        var turn = await TakeTurnAsync();
        if (turn is null)
        {
            // Cancel while it waited for Loadout Bay: nothing was read, and nothing follows (ConnectCancelled).
            Status = Cancelled();
            SetConnecting(false);
            _log.Add(Status.LogLine);
            return;
        }

        // A pick of another PS2 stops it, as the Cancel of the Connect as Loadout starts does.
        using var reads = CancellationTokenSource.CreateLinkedTokenSource(start?.Token ?? CancellationToken.None);
        _reads = reads;
        if (!ConnectedByItself && !_afterChange)
        {
            _pressedRun = reads;
            OnPropertyChanged(nameof(IsSearching));
        }

        try
        {
            var reading = new Progress<BayHello>(hello =>
                Status = PageStatus.Busy("Reading the game list", "Connected to Loadout Bay " + hello.Version + " at " + host + "."));
            BayLibrary read;
            using (turn)
            {
                read = await BayLibrary.ReadAsync(host, connected: reading, readLimit: _limits.ShouldAsk(host), cancellationToken: reads.Token);
            }

            EndStartRun();
            if (!GoesOn(host, read.Ps2.ConsoleKey))
            {
                throw new AnotherPs2Answered(read.Ps2, read.Hello.Version);
            }

            GoBy(read);
            ShowPutBay(null);

            var library = await TitleIncompleteAsync(read);
            reads.Token.ThrowIfCancellationRequested();
            _limits.Learn(host, library);

            // What is selected stays, one game or several, unless another PS2 answered, or a list from before said not whose it is; also once a new Loadout Bay tells
            // the PS2's key, which an older one didn't. Several with a change not saved the read selects again itself.
            var stays = _listed?.MayBe(library.Ps2) ?? ConnectedByItself;
            var (picked, together) = stays ? (_selected?.PartitionName, _selection) : (null, []);
            ShowRead(library, host);
            if (together.Length > 1)
            {
                if (_selection.Length < 2 && RowsOf(together) is { Length: > 0 } left)
                {
                    if (left.Length > 1)
                    {
                        SelectSeveral(left, SettingsChange.None);
                    }
                    else
                    {
                        SelectedGame = left[0];
                    }
                }
            }
            else if (picked is not null && Games.FirstOrDefault(game => game.PartitionName == picked) is { } again && Find.Shows(again))
            {
                SelectedGame = again;
            }

            _log.Add(Count(library.Games.Count) + " on the PS2 at " + host + ", " + Gb(library.Space.FreeBytes) + " of " + Gb(library.Space.TotalBytes) + " GB free.");
            _onRead(library);
            otherVersion = library.Hello.Version != ProductInfo.Version;
            answered = library.Hello;
            await ClearLeftoversAsync(host);
            reads.Token.ThrowIfCancellationRequested();
            await ReadCoversAsync(host, reads.Token);
        }
        catch (AnotherPs2Answered ex)
        {
            another = (ex.Ps2, ex.Version);
        }
        catch (OperationCanceledException) when (reads.IsCancellationRequested)
        {
            Status = Cancelled();
        }
        catch (LoadoutBayException ex) when (start is not null && ex.Unreachable)
        {
            NotAnswered(ex, host);
            Status = PageStatus.Idle("Not connected", Ps2Name is { } off ? Ps2Texts.NoAnswerAtStart(off, host) : BaySearch.NoAnswerAtStart(host)) with { LogPath = ex.LogNote, NotReached = true };
        }
        catch (LoadoutBayException ex) when (start is not null && ex.Status == BayWire.StatusProtocolMismatch && _bundledBay() is not null && !SendsUnasked(ex.Theirs))
        {
            _listNotRead = ex.ListOf;
            Status = AnotherBay() with { LogPath = ex.LogNote };
        }
        catch (LoadoutBayException ex)
        {
            SetConnected(false);
            _listNotRead = ex.ListOf;
            NotAnswered(ex, host);
            (ReadInfo, _oplWaits) = (null, null);

            // The disk's own error kept the list from being read: PS2 Setup's Files tab looks what is wrong with it, and mends it where it can.
            var atList = ex is { ListOf: not null, Status: BayWire.StatusIo };
            Status = PageStatus.NotRead(ex, PageStatus.Error(
                ex.Unreachable ? Ps2Texts.CantReach(Ps2Name)
                    : ex.OnButSilent ? BaySearch.DoesntAnswer
                    : ex.Status == BayWire.StatusProtocolMismatch ? "Loadout Bay at " + host + " is another version"
                    : "Couldn't read the game list",
                WithOldList(ex.Unreachable ? BaySearch.NoAnswerCheckAddress(host) : atList ? ex.Message + " " + Loadout.Files.FilesTexts.FilesChecksList : ex.Message)) with
            {
                Link = ex.Unreachable ? Loadout.Setup.SetupTexts.SettingsLink : atList ? Loadout.Files.FilesTexts.OpenFiles : string.Empty,
                LogPath = ex.LogNote,
            });
            otherVersion = ex.Status == BayWire.StatusProtocolMismatch;
            answered = ex.Theirs;
            unreachable = ex.Unreachable;
        }
        finally
        {
            (_reads, _pressedRun) = (null, null);
            SetConnecting(false);
        }

        if (another is { } met)
        {
            await MeetAsync(met.Ps2, met.Version, searchIfUnreachable);
            return;
        }

        _log.Add(Status.LogLine);
        if (unreachable && searchIfUnreachable)
        {
            // With the search off for testing, no answer stays no answer, as when the search finds nothing.
            if (StartOptions.Current.Search.Off)
            {
                _log.Add(NetworkSearch.OffLine);
                PickedIsOff();
                return;
            }

            await SearchAfterNoAnswerAsync(host);
            return;
        }

        if (otherVersion && _bundledBay() is { } elf)
        {
            // With the update check on, a Loadout Bay that answered and is older follows this Loadout without a question.
            // A newer one, or one whose version is unknown, is never replaced unasked.
            var unasked = SendsUnasked(answered);
            if (ConnectedByItself && !unasked)
            {
                Status = AnotherBay();
                _log.Add(Status.LogLine);
                return;
            }

            // A new Loadout Bay that couldn't save itself would run only until the PS2 is switched off, so none is sent then.
            // A Loadout Bay of another protocol can't say what room there is; a failed save says why afterwards.
            BayUpgradeRoom? room = null;
            if (answered?.ProtocolVersion == BayWire.ProtocolVersion)
            {
                using var checking = await TakeTurnAsync();
                if (checking is null)
                {
                    _log.Add("Loadout Bay wasn't updated: " + BayTurn.Cancelled);
                    _notUpdated = PageStatus.Warn(NotUpdated, BayTurn.Cancelled);
                    return;
                }

                room = await BayUpgrade.CheckRoomAsync(host, elf.Length);
            }

            if (LeavesPs2())
            {
                // Another PS2 was picked by now: this one's Loadout Bay stays as it is until the next Connect to it, and nobody is asked.
                return;
            }

            if (room is not null)
            {
                // An older one can't make OPL's partition bigger, or not by all this Loadout knows: this one's is started first, from memory.
                var way = Loadout.Updates.BayVersions.IsOlder(answered!)
                    ? Loadout.Files.OplWays.CanGrowOnceUpdated(ReadInfo) && _oplLook?.FindingOf(ReadInfo?.ConsoleKey) is not { ComesFirst: true } ? new OplWay(room.NeededBytes, _listed, StartsBay: true) : null
                    : Bigger(room.NeededBytes);
                var (detail, opens) = Loadout.Updates.BayUpdateTexts.NoRoom(room, answered!.Version, bigger: way is not null);
                Status = (PageStatus.Warn(NotUpdated, detail) with { Link = opens ? Loadout.Cards.CardTexts.OpenMemoryCards : string.Empty, LinkIsNext = way is not null }).WithWay(way);
                _notUpdated = Status;
                _log.Add(Status.LogLine);
                return;
            }

            if (unasked)
            {
                _log.Add("Loadout Bay " + answered!.Version + " is older than this Loadout; sending " + ProductInfo.Version + " (Settings, Updates).");
            }

            if (unasked || _confirm(CardQuestions.ToQuestion(Loadout.Updates.BayUpdateTexts.Question(answered, ProductInfo.Version)) with { Over = Ps2Name }))
            {
                await UpdateBayAsync(host, elf, searchAfter: !ConnectedByItself);
            }
        }
    }

    private const string NotUpdated = "Loadout Bay wasn't updated";

    private bool SendsUnasked(BayHello? answered) => answered is not null && Loadout.Updates.BayVersions.IsOlder(answered) && _sendOlderBay();

    private static PageStatus AnotherBay() => PageStatus.Warn(Loadout.Updates.BayUpdateTexts.AnotherHeadline, Loadout.Updates.BayUpdateTexts.AnotherDetail);

    // What Cancel leaves: nothing was read, and nothing follows (ConnectCancelled).
    private PageStatus Cancelled()
    {
        ConnectCancelled = true;
        return PageStatus.Warn("Connect cancelled", Games.Count > 0 ? BayTurn.Cancelled + " The list is from before." : BayTurn.Cancelled);
    }

    private async Task SearchAfterNoAnswerAsync(string host)
    {
        var failed = Status;
        if (await SearchAsync("No answer at " + host + ".") is not { } result)
        {
            return;
        }

        // The PS2 picked may have another address by now: it is told by its key, and none is gone to in its place without a yes.
        if (Ps2s?.PickedKey is not null && result.Found.Any(bay => !BaySearch.IsAt(bay, host))
            && (await AskAsync(result.Found) is not { } asked || await OfferAsync(asked, host)))
        {
            return;
        }

        if (result.Found.Any(bay => BaySearch.IsAt(bay, host)))
        {
            // It was still starting: it answers the search at the same address, so Connect tries once more.
            _log.Add("Loadout Bay answered the search at " + host + ". Connecting again.");
            await ConnectAsync(searchIfUnreachable: false);
            return;
        }

        if (result.Found.Count == 0)
        {
            _log.Add(Join("The search found no Loadout Bay on the network.", result.CutNote));
            Status = failed with { Detail = WithOldList(BaySearch.NoAnswerNorFound(host, result)) };
            PickedIsOff();
            return;
        }

        if (_finder.Use(result, noAnswerAt: host))
        {
            await ConnectAsync(searchIfUnreachable: false);
        }
    }

    /// <summary>The PS2 as read for the offer to put Loadout Bay on the hard disk, or null for none.</summary>
    internal void ShowPutBay(Loadout.Setup.SetupSnapshot? read)
    {
        _start = read;
        OnPropertyChanged(nameof(OffersPutBay));
        OnPropertyChanged(nameof(PutBayLine));
        OnPropertyChanged(nameof(PutBayLabel));
    }

    // The Apps page's question and flow, its busy lines shown here, then how it ended, which that page logged. What was shown comes back when
    // it stopped at its question.
    private async Task PutBayAsync()
    {
        if (!CanPutBay || !OffersPutBay || PutBayOnDisk is not { } put)
        {
            return;
        }

        var before = Status;
        PutBayOutcome? outcome;
        SetPuttingBay(true);
        try
        {
            outcome = await put(busy => Status = busy);
        }
        finally
        {
            if (Status.Kind == StatusKind.Busy)
            {
                Status = before;
            }

            SetPuttingBay(false);
        }

        // Something else began meanwhile and nothing was done: the button is off for it, and says why.
        if (outcome is { AppsBusy: false })
        {
            Status = outcome.Status;
        }
    }

    private void SetPuttingBay(bool value)
    {
        _puttingBay = value;
        SetConnecting(_connecting);
    }

    // The empty state's Find the PS2.
    private Task FindBayAsync() => CanFind ? RunConnectAsync(FindAndConnectAsync) : Task.CompletedTask;

    // Looks for the PS2 on the network, as Settings has no address or Find the PS2 was pressed, and connects to the one found.
    private async Task FindAndConnectAsync()
    {
        ConnectCancelled = false;
        var result = await SearchAsync();
        if (result is { Found.Count: 0 })
        {
            Status = BayFinder.NoneFound(result);
            _log.Add(Status.LogLine);
        }

        if (result is not null && await GoesToFoundAsync(result))
        {
            return;
        }

        if (result is not null && _finder.Use(result))
        {
            await ConnectAsync(searchIfUnreachable: false);
            return;
        }

        ConnectCancelled = true;
    }

    // The search, in the page's status, which says after it what it said before; null when Cancel stopped it.
    private async Task<BaySearchResult?> SearchAsync(string before = "")
    {
        var shown = Status;
        var run = new CancellationTokenSource();
        _searchRun = run;
        BeginWork(PageWork.Reads);
        SetFinding(true);
        try
        {
            return await _finder.SearchAsync(status => Status = status, run.Token, before);
        }
        finally
        {
            _searchRun = null;
            run.Dispose();
            Status = shown;
            SetFinding(false);
            SetConnecting(false);
        }
    }

    // A failure's line, saying of a list still shown that it is from before.
    private string WithOldList(string line) => Games.Count > 0 ? line + " The list is from before." : line;

    private void SetFinding(bool value)
    {
        _finding = value;
        OnPropertyChanged(nameof(IsFinding));
        OnPropertyChanged(nameof(CanFind));
        OnPropertyChanged(nameof(CanConnect));
        OnPropertyChanged(nameof(CanPutBay));
        OnPropertyChanged(nameof(FindLabel));
        OnPropertyChanged(nameof(FindStatus));
    }

    // searchAfter: whether the Connect after it looks on the network for a PS2 that doesn't answer, as a press of Connect does.
    private async Task UpdateBayAsync(string host, byte[] elf, bool searchAfter)
    {
        BeginWork(PageWork.Changes("updating Loadout Bay on the PS2"));
        var before = ReadInfo;
        const string Updating = "Updating Loadout Bay";
        var stages = new Progress<BayUpgradeStage>(stage => Status = PageStatus.Busy(Updating, stage switch
        {
            BayUpgradeStage.Sending => "Sending " + ProductInfo.Version + " to the PS2…",
            BayUpgradeStage.Starting => "Starting it on the PS2…",
            BayUpgradeStage.WaitingForRestart => "Waiting for it to start…",
            _ => "Saving it where the PS2 started the old one from…",
        }));
        Status = PageStatus.Busy(Updating, "Sending " + ProductInfo.Version + " to the PS2…");
        PageStatus? notSaved = null;
        var (noRoom, finishes) = (false, false);
        var turn = await TakeTurnAsync();
        if (turn is null)
        {
            Status = _notUpdated = PageStatus.Warn(NotUpdated, BayTurn.Cancelled);
            SetConnecting(false);
            _log.Add(Status.LogLine);
            return;
        }

        try
        {
            BayUpgradeResult result;
            using (turn)
            {
                // How the PS2 started the one that runs is known only now: the new one is started by Loadout.
                await (_oplLook?.JudgeBeforeUpdateAsync(host, before, CancellationToken.None) ?? Task.CompletedTask);
                result = await BayUpgrade.RunAsync(host, elf, save: true, stages);
                finishes = result.FullOld is { } old && _oplLook is { } look && await look.FinishesAsync(host, old, CancellationToken.None);
            }

            // Full is the partition OPL left, and OPL's own has room: a bigger one is no help, Finish is.
            Status = result.Saved
                ? PageStatus.Ok("Loadout Bay " + result.Version + " runs on the PS2", "It is saved where it was started from; an older one there is kept as loadout-bay.elf.bak.")
                : PageStatus.Warn(
                    "Loadout Bay " + result.Version + " runs, but wasn't saved",
                    finishes ? Loadout.Updates.BayUpdateTexts.OldIsFull(result.FullOld!) : Join(result.NotSaved ?? string.Empty, result.NextStart).TrimEnd()) with
                {
                    Link = finishes ? Loadout.Files.FilesTexts.OpenFiles : string.Empty,
                    OpensAt = finishes ? PageStatus.OplsPartition : null,
                };
            (notSaved, noRoom) = (result.Saved ? null : Status, result.NoRoom);
        }
        catch (LoadoutBayException ex)
        {
            Status = PageStatus.Error(NotUpdated, ex.Message);
        }
        finally
        {
            SetConnecting(false);
        }

        _log.Add(Status.LogLine);
        _notUpdated = Status.Kind == StatusKind.Ok ? null : Status;
        if (Status.Kind != StatusKind.Error)
        {
            // Part of the Connect that led to it: after one nobody pressed, this one asks nothing either.
            await RunConnectAsync(() => ConnectOnceAsync(searchAfter), ConnectedByItself);

            // The list is read again, but that the new one wasn't saved matters more.
            if (notSaved is not null && Status.Kind == StatusKind.Ok)
            {
                Status = _notUpdated = noRoom ? notSaved.WithWay(Bigger(elf.Length + BayUpgrade.SaveOverheadBytes)) : notSaved;
            }
        }
    }

    // What the user changed in the editor and no Save wrote; null for nothing.
    private HeldGameEdits? UnsavedEdits()
    {
        if (_editsSaved || !IsDirty || _selected is not { } game)
        {
            return null;
        }

        var title = TitleText.FitFullTitle(EditorTitle.Trim());
        return new HeldGameEdits(
            _listed,
            game.PartitionName,
            title.Length == 0 || title == game.Title ? null : title,
            EditorDiscType == game.DiscType ? null : EditorDiscType,
            _settings is null || EditorModes() == _settings.CompatibilityModes ? null : EditorModes(),
            _settings is null || EditorDma == _settings.Dma ? null : EditorDma);
    }

    // The changes no Save wrote, over the list just read: back in the editor with their game, on their PS2; else held until its
    // list shows again.
    private void ShowEditsAgain(HeldGameEdits? edits)
    {
        _held = edits?.With(_held) ?? _held;
        if (_held?.In(_listed!, Games) is not { } game)
        {
            return;
        }

        // Those the game has by now were saved, though the list couldn't be read after it.
        var left = _held.Over(game);
        _held = null;
        if (left is not { } held)
        {
            return;
        }

        Find.MustShow(game);
        SelectedGame = game;
        EditorTitle = held.Title ?? EditorTitle;
        EditorDiscType = held.DiscType ?? EditorDiscType;
        _heldSettings = held.CompatibilityModes is null && held.Dma is null ? null : held;
        SetEditStatus("Your changes are still here, not saved yet.", failed: false);
    }

    // The modes and the transfer mode the user had changed, once the settings they go over are read.
    private void ShowSettingsEditsAgain()
    {
        if (_heldSettings is not { } held || _selected?.PartitionName != held.PartitionName)
        {
            return;
        }

        _heldSettings = null;
        for (var i = 0; held.CompatibilityModes is { } modes && i < CompatibilityModes.Count; i++)
        {
            CompatibilityModes[i].IsSet = (modes & (1 << i)) != 0;
        }

        EditorDma = held.Dma ?? EditorDma;
        if (!IsDirty)
        {
            // The PS2 has them already.
            SetEditStatus("", failed: false);
        }
    }

    // Where nothing answered this page last, as the PS2 was off; null once something did.
    private string? _silentAt;

    // Whether the PS2 at Settings' address is off, as far as this page knows: nobody is asked about a change it couldn't make.
    private bool IsSilent => string.Equals(_silentAt, _hostFor().Trim(), StringComparison.OrdinalIgnoreCase);

    private void Silent(string? at)
    {
        if (_silentAt != at)
        {
            _silentAt = at;
            OnPropertyChanged(nameof(CanRemove));
            OnPropertyChanged(nameof(RemoveTip));
        }
    }

    // That this page's last read got no answer: while it stands, a game selected asks nothing by itself, as the arrow key goes through a long list.
    private NoAnswerAt? _noAnswer;

    private void NotAnswered(LoadoutBayException ex, string host)
    {
        Silent(ex.Unreachable ? host : null);
        _noAnswer = NoAnswerAt.After(ex, host);
    }

    /// <summary>
    /// The page is opened, or a Connect on another one went well: the settings of the game selected, which weren't read for want of an answer, are read if there was one
    /// since, to whatever page or job.
    /// </summary>
    internal void Opened()
    {
        if (_noAnswer is { } none && !none.Stands(_hostFor()))
        {
            _noAnswer = null;
            ReadSettingsAgain();
        }
    }

    // The PS2 the list was read from; a saved list may name none, so no PS2 passes for it but by connecting again.
    private ListedPs2 ListRead() => _listed ?? ListedPs2.None;

    // The status for a change another PS2 than the list's would have got; null for any other failure.
    private static PageStatus? AnotherPs2(LoadoutBayException ex) => ex is OtherPs2Exception other ? PageStatus.Warn(other.Headline, other.Detail) : null;

    private async Task RemoveAsync()
    {
        var games = _selection;
        var host = _hostFor().Trim();
        if (!CanRemove || host.Length == 0 || !_confirm(RemoveQuestion(games) with { Over = Ps2Name }))
        {
            return;
        }

        BeginWork(PageWork.Changes("removing games from the PS2"));
        Status = PageStatus.Busy(games.Length == 1 ? "Removing " + games[0].Title : "Removing " + Count(games.Length));
        var removed = 0;
        var wholeGames = new List<InstalledGameRow>();
        string? cardsStay = null;
        var turn = await TakeTurnAsync();
        if (turn is null)
        {
            Status = PageStatus.Warn("Nothing was removed", BayTurn.Cancelled);
            _log.Add(Status.LogLine);
            SetConnecting(false);
            return;
        }

        try
        {
            BayRemoval removal;
            using (turn)
            {
                removal = await BayGameChanges.RemoveAsync(ListRead(), host, games);
            }

            removed = removal.Removed.Count;
            wholeGames.AddRange(removal.Removed.Where(game => !game.Incomplete));
            KeepTitles?.Invoke(wholeGames.Select(game => (game.DiscId, game.Title)));
            cardsStay = Loadout.Cards.CardTexts.CardsStay(wholeGames, Games.Where(game => !removal.Removed.Contains(game)), removal.CardsCanBeDeleted);
            foreach (var game in removal.Removed)
            {
                _log.Add("Removed " + Describe(game) + " (" + game.PartitionName + ") from the PS2's hard disk.");
            }

            foreach (var failure in removal.Failed)
            {
                _log.Add(failure.Game.Title + " was not removed. " + failure.Reason);
            }

            Status = removal.Failed.Count == 0
                ? PageStatus.Ok("Removed " + Count(removed))
                : PageStatus.Warn(
                    "Removed " + removed.ToString(CultureInfo.InvariantCulture) + " of " + Count(games.Length),
                    removal.NotRemoved);
        }
        catch (LoadoutBayException ex)
        {
            Status = AnotherPs2(ex) ?? PageStatus.Error("Nothing was removed", ex.Message);
            _log.Add(Status.LogLine);
        }
        finally
        {
            SetConnecting(false);
        }

        if (wholeGames.Count > 0)
        {
            if (_confirm(CleanUpQuestion(wholeGames, cardsStay) with { Over = Ps2Name }))
            {
                await CleanUpAsync(host, wholeGames);
            }
            else
            {
                Status = Status with { Detail = Join(Status.Detail, (wholeGames.Count == 1 ? "Its" : "Their") + " artwork and OPL settings stay on the PS2.") };
            }
        }

        // The list is read again, so it shows what is on the disk now. The removal stays the news unless that read fails.
        if (removed > 0)
        {
            var status = Status;
            await ReadAfterChangeAsync(ConnectAsync);
            if (Status.Kind == StatusKind.Ok)
            {
                Status = status;
            }

            Ps2CardsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    // The cards and settings are read again first, so the question says what is on the PS2 now, with the
    // free space in OPL's partition. A card already there is used and never replaced: it may hold saves.
    private async Task GiveCardsAsync()
    {
        var games = _selection.Where(game => game.CanGetMemoryCard && OplGameSettings.HasUsualFile(game)).ToList();
        var host = _hostFor().Trim();
        if (!CanGiveCards || host.Length == 0)
        {
            return;
        }

        if (games.Count == 0)
        {
            // Every game selected keeps its settings where Loadout doesn't write them.
            Status = PageStatus.Warn("No memory card was given", OplGameSettings.OtherFile);
            _log.Add(Status.LogLine);
            return;
        }

        var titles = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var game in games)
        {
            if (DiscId.TryParse(game.DiscId, out var id))
            {
                titles.TryAdd(id.Canonical, game.Title);
            }
        }

        var shown = Status;
        BeginWork(PageWork.Reads);
        Status = PageStatus.Busy("Reading the memory cards on the PS2", "And the free space in OPL's partition, where new cards go.");
        IReadOnlyList<MemoryCardPlan> plans;
        long free;
        OplCardsInUse? use = null;
        var turn = await TakeTurnAsync();
        if (turn is null)
        {
            Status = PageStatus.Warn("No memory card was given", BayTurn.Cancelled);
            _log.Add(Status.LogLine);
            SetConnecting(false);
            return;
        }

        try
        {
            using (turn)
            {
                using var bay = await ListRead().ConnectAsync(host);
                await bay.ThrowIfOplWaitsAsync();
                plans = await BayMemoryCards.PlanAsync(bay, titles.Keys.Select(key => DiscId.TryParse(key, out var id) ? id : default).ToList());
                free = await bay.GetOplFreeBytesAsync();

                // Without room for even the smallest cards, the question says whether cards no game uses could make some.
                if (!MemoryCardBatch.Of(plans, VmcImage.Sizes.Min()).Fits(free))
                {
                    use = await BayMemoryCards.ReadUseAsync(bay, plans);
                }
            }
        }
        catch (LoadoutBayException ex)
        {
            Status = AnotherPs2(ex) ?? (ex.WaitsForOpl ? PageStatus.Warn("No memory card was given", ex.Message) : PageStatus.Error("Couldn't read the memory cards", ex.Message));
            _log.Add(Status.LogLine);
            return;
        }
        finally
        {
            SetConnecting(false);
        }

        Status = shown;
        var sizes = VmcImage.Sizes;
        // The selected games that have a card stay as they are; the question names them, so none goes unmentioned.
        var having = _selection
            .Where(game => !game.Incomplete && game.MemoryCard is { Kind: MemoryCardKind.Present })
            .Select(game => (game.Title + ": already has its card", (string?)("VMC/" + game.MemoryCard!.Card + ".bin")))
            .Concat(_selection.Where(game => game.CanGetMemoryCard && !OplGameSettings.HasUsualFile(game)).Select(game => (game.Title + ": gets none. " + OplGameSettings.OtherFile, (string?)null)))
            .ToList();

        // For the size picked, whichever that is as the button is pressed.
        OplWay? way = null;
        var grows = ChangeOplSize is not null && Bigger(0) is not null;
        var question = CardsQuestion(games, plans, titles, having, free, sizes, use, grows ? wanted => way = Bigger(wanted) : null) with
        {
            Over = Ps2Name,
            OpenButton = grows ? new QuestionLink(Loadout.Files.FilesTexts.MakeOplBiggerButton, () => ChangeOplSize!(way ?? new OplWay(0, _listed)))
                : OpenMemoryCards is { } open ? new QuestionLink("_" + Loadout.Cards.CardTexts.OpenMemoryCards, open) : null,

            // That button is longer: Cancel was cut beside it.
            IsWide = grows,
        };
        if (_choose(question) is not { } choice)
        {
            return;
        }

        await GiveCardsAsync(host, plans, titles, sizes[choice]);
    }

    private async Task GiveCardsAsync(string host, IReadOnlyList<MemoryCardPlan> plans, Dictionary<string, string> titles, int size)
    {
        var work = plans.Where(plan => plan.State != MemoryCardState.SettingsNameACard).ToList();
        var given = new List<string>();
        var failed = new List<(string Title, string Why)>();
        BeginWork(PageWork.Changes("giving games memory cards on the PS2"));
        Status = PageStatus.Busy("Giving memory cards", string.Create(CultureInfo.InvariantCulture, $"0 of {work.Count}"), 0);
        var turn = await TakeTurnAsync();
        if (turn is null)
        {
            Status = PageStatus.Warn("No memory card was given", BayTurn.Cancelled);
            _log.Add(Status.LogLine);
            SetConnecting(false);
            return;
        }

        try
        {
            using var held = turn;
            using var bay = await ListRead().ConnectAsync(host);
            await bay.ThrowIfOplWaitsAsync();
            var made = new HashSet<string>(StringComparer.Ordinal);
            var now = DateTimeOffset.Now;
            foreach (var plan in work)
            {
                var title = titles.GetValueOrDefault(plan.DiscId, plan.DiscId);
                try
                {
                    _log.Add(title + ": " + await BayMemoryCards.GiveCardAsync(bay, plan, size, replaceExisting: false, made, now));
                    given.Add(title);
                }
                catch (LoadoutBayException ex) when (ex.Status != 0)
                {
                    // Loadout Bay answered, so the connection is still good for the next game, unless the partition is full.
                    failed.Add((title, ex.Status == BayWire.StatusNoSpace ? GamesTexts.OplIsFull : ex.Message));
                    _log.Add(title + " got no memory card. " + LoadoutBayException.LogTextOf(ex));
                    if (ex.Status == BayWire.StatusNoSpace)
                    {
                        failed.AddRange(work.Skip(given.Count + failed.Count).Select(next => (titles.GetValueOrDefault(next.DiscId, next.DiscId), GamesTexts.OplIsFull)));
                        break;
                    }
                }

                var done = given.Count + failed.Count;
                Status = PageStatus.Busy("Giving memory cards", string.Create(CultureInfo.InvariantCulture, $"{done} of {work.Count}"), done * 100.0 / work.Count);
            }

            Status = failed.Count == 0
                ? PageStatus.Ok(given.Count == 1 ? given[0] + " has a memory card" : Count(given.Count) + " have a memory card")
                : PageStatus.Warn(
                    string.Create(CultureInfo.InvariantCulture, $"{given.Count} of {Count(work.Count)} have a memory card"),
                    "No card for: " + string.Join(", ", failed.Select(each => each.Title)) + ". " + GamesTexts.Why(failed.Select(each => each.Why)));
        }
        catch (OtherPs2Exception ex)
        {
            // Checked before the first card: the list and what it shows stay, for the user to connect again.
            Status = AnotherPs2(ex)!;
            _log.Add(Status.LogLine);
            return;
        }
        catch (LoadoutBayException ex) when (ex.WaitsForOpl && given.Count == 0)
        {
            Status = PageStatus.Warn("No memory card was given", ex.Message);
            _log.Add(Status.LogLine);
            return;
        }
        catch (LoadoutBayException ex)
        {
            Status = PageStatus.Error(
                given.Count == 0 ? "No memory card was given" : string.Create(CultureInfo.InvariantCulture, $"{given.Count} of {Count(work.Count)} have a memory card"),
                ex.Message);
        }
        finally
        {
            SetConnecting(false);
        }

        _log.Add(Status.LogLine);

        // The list is read again, so the column shows the cards. The cards stay the news unless that read fails.
        var status = Status;
        await ReadAfterChangeAsync(() => ConnectAsync(searchIfUnreachable: false));
        if (Status.Kind == StatusKind.Ok)
        {
            Status = status;
        }

        // Also when none was given for sure: a connection lost may have left a card.
        Ps2CardsChanged?.Invoke(this, EventArgs.Empty);
    }

    private static Question CardsQuestion(
        List<InstalledGameRow> games,
        IReadOnlyList<MemoryCardPlan> plans,
        Dictionary<string, string> titles,
        List<(string Text, string? Tip)> having,
        long free,
        IReadOnlyList<int> sizes,
        OplCardsInUse? use,
        Action<long>? grow)
    {
        var one = games.Count == 1;
        return new Question(
            one ? "Give " + games[0].Title + " a memory card?" : "Give " + Count(games.Count) + " a memory card?",
            Loadout.Cards.CardTexts.GiveCardsBody(one, "the PS2's hard disk", inSlot1: true),
            one ? "_Give it a card" : "_Give memory cards",
            "_Cancel",
            Picker: new QuestionPicker(
                "Card size",
                sizes.Select(size => size.ToString(CultureInfo.InvariantCulture) + " MB").ToList(),
                Math.Max(0, sizes.ToList().IndexOf(VmcImage.DefaultSize)),
                index => CardsView(plans, titles, having, free, sizes[index], sizes[index] == sizes.Min(), use, grow)));
    }

    // One line a game, and the space the new cards need against the free space in OPL's partition; without it, what makes room. grow is told of the bytes a bigger
    // partition must have room for, null where Loadout can't make it bigger.
    private static QuestionView CardsView(
        IReadOnlyList<MemoryCardPlan> plans, Dictionary<string, string> titles, List<(string Text, string? Tip)> having, long free, int size, bool smallest, OplCardsInUse? use,
        Action<long>? grow)
    {
        var batch = MemoryCardBatch.Of(plans, size);
        grow?.Invoke(batch.NeededBytes);
        var mb = size.ToString(CultureInfo.InvariantCulture) + " MB";
        var first = new Dictionary<string, string>(StringComparer.Ordinal);
        var items = new List<(string Text, string? Tip)>();
        foreach (var plan in plans)
        {
            var title = titles.GetValueOrDefault(plan.DiscId, plan.DiscId);
            string? owner = null;
            var card = plan.State switch
            {
                MemoryCardState.SettingsNameACard => GivenCard.KeptAsSet,
                MemoryCardState.CardThere => GivenCard.Kept,
                _ when first.TryGetValue(plan.Card, out owner) => GivenCard.Shared,
                MemoryCardState.CardMissing => GivenCard.NewForOneGone,
                _ => GivenCard.New,
            };
            items.Add((Loadout.Cards.CardTexts.GiveCardsItem(title, card, mb, "OPL", owner), "VMC/" + (card == GivenCard.KeptAsSet ? plan.SettingsCard + ".bin" : plan.FileName)));
            if (plan.State is MemoryCardState.None or MemoryCardState.CardMissing)
            {
                first.TryAdd(plan.Card, title);
            }
        }

        items.AddRange(having);
        QuestionView View(string note, bool warns, bool can) => new([.. items.Select(item => item.Text)], note, warns, can) { ItemTips = [.. items.Select(item => item.Tip)] };

        // The cards' own MB (three 8 MB cards need 24), and the room they can take by Core's one figure for it, the free
        // bytes less each card's room in PFS, so the figures agree with the check, which uses the bytes.
        var needed = (batch.NewCards * size).ToString(CultureInfo.InvariantCulture) + " MB";
        var room = MemoryCardBatch.FreeForCards(free, batch.NewCards);
        if (!batch.DoesAnything)
        {
            return View("Each of these games already has a memory card.", warns: false, can: false);
        }

        return batch.Fits(free)
            ? View(batch.NewCards == 0 ? "No new card is needed." : "Needs " + needed + " · OPL's partition has " + room + " free", warns: false, can: true)
            : View(Loadout.Cards.CardTexts.GiveCardsNoRoom(needed, room, smallest, batch.NewCards == 1, MemoryCardBatch.OneFits(free), use), warns: true, can: false) with
            {
                OffersOpen = grow is not null || Loadout.Cards.CardTexts.GiveCardsOpensCards(smallest, batch.NewCards == 1, MemoryCardBatch.OneFits(free), use),
            };
    }

    private static string Join(string detail, string more) => detail.Length == 0 ? more : detail + " " + more;

    // With their memory cards that stay, as no game left uses them (cardsStay; null for none).
    private static Question CleanUpQuestion(List<InstalledGameRow> games, string? cardsStay) =>
        new(games.Count == 1 ? "Also delete the artwork and OPL settings of " + games[0].Title + "?" : "Also delete their artwork and OPL settings?",
            Join("They stay on the PS2 after a game is removed, and are used again if the game is installed again.", cardsStay ?? string.Empty).TrimEnd(),
            "_Delete artwork and settings",
            "_Leave them on the PS2",
            Destructive: true,
            Items: games.Count == 1 ? null : games.Select(game => game.Title).ToList());

    // Deletes the removed games' files in OPL's partition. A failure is reported, and the games stay removed.
    private async Task CleanUpAsync(string host, List<InstalledGameRow> games)
    {
        BeginWork(PageWork.Changes("deleting the removed games' artwork and settings on the PS2"));
        var status = Status;
        Status = PageStatus.Busy("Deleting artwork and OPL settings", Count(games.Count));
        var turn = await TakeTurnAsync();
        if (turn is null)
        {
            Status = new PageStatus(StatusKind.Warn, status.Headline, Join(status.Detail, (games.Count == 1 ? "Its" : "Their") + " artwork and OPL settings were not deleted. " + BayTurn.Cancelled));
            _log.Add(Status.LogLine);
            SetConnecting(false);
            return;
        }

        try
        {
            BayFileRemoval removal;
            using (turn)
            {
                var discs = games.Select(game => DiscId.TryParse(game.DiscId, out var discId) ? discId : (DiscId?)null).OfType<DiscId>().ToList();
                removal = await BayGameChanges.RemoveOplFilesAsync(ListRead(), host, discs);
            }

            foreach (var name in removal.Deleted)
            {
                _log.Add("Deleted " + name + " from OPL's partition.");
            }

            foreach (var (name, reason) in removal.Failed)
            {
                _log.Add(name + " was not deleted. " + reason);
            }

            var deleted = string.Create(CultureInfo.InvariantCulture, $"Deleted {removal.Deleted.Count} artwork and settings files.");
            Status = removal.Failed.Count == 0
                ? status with { Detail = Join(status.Detail, deleted) }
                : new PageStatus(StatusKind.Warn, status.Headline, Join(status.Detail, deleted + " Some could not be deleted: see Logs."));
        }
        catch (LoadoutBayException ex)
        {
            Status = new PageStatus(StatusKind.Warn, status.Headline, Join(status.Detail, (games.Count == 1 ? "Its" : "Their") + " artwork and OPL settings were not deleted. " + ex.Message))
            {
                LogPath = ex.LogNote,
            };
            _log.Add(Status.LogLine);
        }
        finally
        {
            SetConnecting(false);
        }
    }

    private static Question RemoveQuestion(InstalledGameRow[] games)
    {
        var one = games.Length == 1;
        return new(
            one ? "Remove " + Describe(games[0]) + " from the PS2?" : "Remove " + Count(games.Length) + " from the PS2?",
            GamesTexts.RemoveBody(one, games.Any(game => !game.Incomplete)),
            one ? "_Remove the game" : "_Remove " + Count(games.Length),
            one ? "_Keep it" : "_Keep them",
            QuestionKind.Warn,
            Destructive: true,
            Items: one ? null : games.Select(Describe).ToList());
    }

    private static string Describe(InstalledGameRow game) => game.Incomplete ? "the incomplete install of " + game.Title : game.Title;

    private async Task SaveEditAsync()
    {
        var game = _selected;
        var host = _hostFor().Trim();
        if (game is null || !CanSave || host.Length == 0)
        {
            return;
        }

        var title = TitleText.FitFullTitle(EditorTitle.Trim());
        var discType = EditorDiscType;
        var settings = _settings;
        var modes = EditorModes();
        var dma = EditorDma;
        var headerChanged = title != game.Title || discType != game.DiscType;
        var settingsChanged = settings is not null && (modes != settings.CompatibilityModes || dma != settings.Dma);

        // Only what the user changed is written over the header as the PS2 holds it now.
        BayGameEdit Change(BayGameEdit edit)
        {
            edit = title == game.Title ? edit : edit with { Title = title };
            return discType == game.DiscType ? edit : edit with { DiscType = discType };
        }

        BeginWork(PageWork.Changes("saving the changes to a game on the PS2"));
        Status = PageStatus.Busy("Saving the changes to " + game.Title);
        var saved = false;

        // One turn for both writes: no question comes between them.
        var turn = await TakeTurnAsync();
        if (turn is null)
        {
            SetEditStatus("Not saved. " + BayTurn.Cancelled, failed: true);
            Status = PageStatus.Warn("The changes to " + game.Title + " weren't saved", BayTurn.Cancelled);
            _log.Add(Status.LogLine);
            SetConnecting(false);
            return;
        }

        try
        {
            using var held = turn;
            if (headerChanged)
            {
                var row = await BayGameChanges.EditAsync(ListRead(), host, game.PartitionName, Change, settingsToo: settingsChanged);
                saved = true;
                _log.Add("Saved the details of " + row.Title + " (" + row.PartitionName + "): disc type " + row.DiscTypeLabel + ".");
            }

            if (settingsChanged && DiscId.TryParse(game.DiscId, out var discId))
            {
                var written = await BayGameChanges.SaveSettingsAsync(ListRead(), host, discId, modes, dma);
                _settings = written;
                saved = true;
                _log.Add("Saved the OPL settings of " + game.Title + " (" + OplGameSettings.FileName(discId) + "): modes "
                    + ModesLabel(written.CompatibilityModes) + ", transfer " + OplGameSettings.DmaLabels[written.Dma] + ".");
            }

            SetEditStatus("Saved " + title + ".", failed: false);
            _editsSaved = true;
        }
        catch (LoadoutBayException ex)
        {
            SetEditStatus("Not saved. " + ex.Message, failed: true);
            Status = AnotherPs2(ex) ?? PageStatus.Error("Couldn't save the changes to " + game.Title, ex.Message).WithWay(ex.Status == BayWire.StatusNoSpace ? Bigger(0) : null);
            _log.Add(game.Title + " was not saved. " + LoadoutBayException.LogTextOf(ex));
        }
        finally
        {
            SetConnecting(false);
        }

        if (saved)
        {
            var (status, failed) = (_editStatus, _editFailed);
            try
            {
                await ReadAfterChangeAsync(ConnectAsync);
            }
            finally
            {
                _editsSaved = false;
            }

            var now = Games.FirstOrDefault(row => row.PartitionName == game.PartitionName);
            if (now is not null)
            {
                // Its new title may not be what is typed in Find a game.
                Find.MustShow(now);
            }

            SelectedGame = now;
            SetEditStatus(status, failed);
        }
    }

    // The modes and the transfer of the games selected, those the user changed, over each game's own file.
    private async Task SaveSeveralAsync()
    {
        var host = _hostFor().Trim();
        if (!Several.CanSave || host.Length == 0)
        {
            return;
        }

        var (selected, change) = (_selection, Several.Change);
        var games = selected.Where(CanChange).ToArray();
        if ((_oplWaits is not null || IsSilent) && await CantChangeNowAsync(host))
        {
            return;
        }

        var (title, body, confirm) = GamesTexts.ChangeQuestion(change, games.Length, LeftOut());
        if (!_confirm(new Question(title, body, confirm, "_Cancel", Items: [.. games.Select(game => game.Title)]) { Over = Ps2Name }))
        {
            return;
        }

        BeginWork(PageWork.Changes("changing the settings of games on the PS2"));
        void Tell(int over) => Status = PageStatus.Busy(
            "Changing " + GamesTexts.Count(games.Length), string.Create(CultureInfo.InvariantCulture, $"{over} of {games.Length}"), over * 100.0 / games.Length);
        Tell(0);
        var turn = await TakeTurnAsync();
        if (turn is null)
        {
            Status = PageStatus.Warn(GamesTexts.NoneChanged, BayTurn.Cancelled);
            _log.Add(Status.LogLine);
            SetConnecting(false);
            return;
        }

        SettingsChanged<InstalledGameRow> result;
        var over = false;
        try
        {
            using var held = turn;
            result = await BayGameChanges.ChangeSettingsAsync(ListRead(), host, games, change, new Progress<int>(count =>
            {
                if (!over)
                {
                    Tell(count);
                }
            }));
        }
        catch (LoadoutBayException ex)
        {
            SayNoneChanged(ex);
            return;
        }
        finally
        {
            over = true;
            SetConnecting(false);
        }

        foreach (var (game, now) in result.Done)
        {
            _log.Add("Saved the OPL settings of " + game.Title + " (" + OplGameSettings.FileOf(game) + "): modes " + ModesLabel(now.Modes) + ", transfer " + OplGameSettings.DmaLabels[now.Dma] + ".");
        }

        foreach (var (game, reason) in result.Failed)
        {
            _log.Add(game.Title + " was not changed. " + reason);
        }

        var (all, headline, detail) = GamesTexts.Changed(result, change, games.Length, game => game.Title, GamesTexts.Ps2Stopped);
        Status = all ? PageStatus.Ok(headline, detail) : PageStatus.Warn(headline, detail);
        _log.Add(Status.LogLine + (result.Stopped is { } stopped ? " " + LoadoutBayException.LogTextOf(stopped) : string.Empty));

        // The list says what the files say now, for a copy of the disc that wasn't selected too; the games stay selected, and with them a change that
        // didn't reach them all, which can be saved again.
        var written = result.Done.ToLookup(done => OplGameSettings.FileOf(done.Game), done => done.Now, StringComparer.Ordinal);
        ChangeRows(row => OplGameSettings.FileOf(row) is { } file && written[file].FirstOrDefault() is { } now && !HasTwoFiles(row) ? row with { Opl = now } : row);
        SelectSeveral(RowsOf(selected), all ? SettingsChange.None : change);
        if (_typed is { } typed && result.Done.Any(done => done.Game.PartitionName == typed.PartitionName))
        {
            // Over what its file has now.
            _typed = typed with { CompatibilityModes = typed.CompatibilityModes is { } modes ? change.ModesOver(modes) : null, Dma = change.Dma is null ? typed.Dma : null };
        }
    }

    private void SayNoneChanged(LoadoutBayException ex)
    {
        Status = AnotherPs2(ex) ?? (ex.WaitsForOpl ? PageStatus.Warn(GamesTexts.NoneChanged, ex.Message) : PageStatus.Error(GamesTexts.NoneChanged, ex.Message));
        _log.Add(GamesTexts.NoneChanged + ". " + LoadoutBayException.LogTextOf(ex));
    }

    // At the last Connect it wasn't known which partition OPL uses, or nothing answered: asked again before the question, as OPL's may have been chosen
    // since and the PS2 turned on. True, said, where the change can't be made now.
    private async Task<bool> CantChangeNowAsync(string host)
    {
        BeginWork(PageWork.Reads);
        var before = Status;
        try
        {
            using var turn = await TakeTurnAsync();
            if (turn is null)
            {
                Status = PageStatus.Warn(GamesTexts.NoneChanged, BayTurn.Cancelled);
                _log.Add(Status.LogLine);
                return true;
            }

            using var bay = await ListRead().ConnectAsync(host);
            Silent(null);
            await bay.ThrowIfOplWaitsAsync();
            _oplWaits = null;
            Status = before;
            return false;
        }
        catch (LoadoutBayException ex)
        {
            NotAnswered(ex, host);
            SayNoneChanged(ex);
            return true;
        }
        finally
        {
            SetConnecting(false);
        }
    }

    // A game there twice whose copies OPL opens two files for: its modes aren't known, whatever one of them says.
    private bool HasTwoFiles(InstalledGameRow row) => Games.Any(other => other.DiscId == row.DiscId && OplGameSettings.FileOf(other) != OplGameSettings.FileOf(row));

    private void Revert()
    {
        if (_selected is not { } game)
        {
            return;
        }

        EditorTitle = game.Title;
        EditorDiscType = game.DiscType;
        ShowSettings(_settings);
        SetEditStatus("", failed: false);
    }

    private void LoadEditor(InstalledGameRow? game)
    {
        // A settings read still waiting for Loadout Bay is for a game no longer selected.
        _settingsWait?.Cancel();
        _heldSettings = null;
        EditorTitle = game?.Title ?? "";
        DiscTypeChoices = DiscTypeChoicesFor(game?.DiscType);
        EditorDiscType = game?.DiscType ?? HdlDiscTypes.Ps2Dvd;
        SetEditStatus("", failed: false);
        ShowSettings(null);
        SetSettingsStatus("", failed: false);
        IsReadingSettings = false;
        if (game is not null && BayGameChanges.CanEdit(game) && !OplGameSettings.HasUsualFile(game))
        {
            // Its modes stay off, at what the list has for it; no read still under way shows another game's.
            _settingsRead++;
            SetSettingsStatus(OplGameSettings.OtherFile, failed: true);
        }
        else if (game is not null && BayGameChanges.CanEdit(game) && DiscId.TryParse(game.DiscId, out var discId) && _hostFor().Trim().Length > 0)
        {
            _ = ReadSettingsAsync(game, discId);
        }
    }

    // The settings of the game selected weren't read at the address left: at the one of the list they are read again, and the changes typed stay.
    private void ReadSettingsAgain()
    {
        if (_settings is null && _settingsFailed && _selected is { } game && _selection.Length == 1 && BayGameChanges.CanEdit(game) && OplGameSettings.HasUsualFile(game)
            && DiscId.TryParse(game.DiscId, out var discId))
        {
            _ = ReadSettingsAsync(game, discId);
        }
    }

    // Reads the selected game's settings file, in Loadout Bay's turn: once it has waited about a second (TurnWait), its line
    // says for what, and the next selection stops the wait. A read that a newer selection overtook is dropped. Where the page's last read got no answer, also one
    // that this one waited for, nothing is asked.
    private async Task ReadSettingsAsync(InstalledGameRow game, DiscId discId)
    {
        var read = ++_settingsRead;
        var host = _hostFor().Trim();
        if (_noAnswer?.Stands(host) == true)
        {
            SetSettingsStatus(GamesTexts.SettingsNoAnswer, failed: true);

            // Whoever selected the game may have changes to them still to bring.
            await Task.Yield();
            SayNoAnswer();
            return;
        }

        void SayNoAnswer()
        {
            if (read == _settingsRead)
            {
                // The changes to them wait for the next list.
                _held ??= _heldSettings;
                SetSettingsStatus(GamesTexts.SettingsNoAnswer, failed: true);
            }
        }

        using var wait = new CancellationTokenSource();
        _settingsWait = wait;
        IsReadingSettings = true;
        const string Reading = "Reading OPL's settings…";
        SetSettingsStatus(Reading, failed: false);
        var waiting = new TurnWait(null, holder =>
        {
            if (read == _settingsRead)
            {
                SetSettingsStatus(holder is { } other ? BayTurn.WaitingLine(other) : Reading, failed: false);
            }
        });
        try
        {
            OplGameSettings? settings;
            using (await _turn.TakeAsync(BayUse.InstalledGames, waiting, wait.Token))
            {
                if (_noAnswer?.Stands(host) == true)
                {
                    // The read this one waited for got none.
                    SayNoAnswer();
                    return;
                }

                settings = await BayGameChanges.ReadSettingsAsync(ListRead(), host, game);
            }

            Silent(null);
            if (read == _settingsRead && settings is null)
            {
                SetSettingsStatus(OplGameSettings.OtherFile, failed: true);
            }
            else if (read == _settingsRead && settings is not null)
            {
                ShowSettings(settings);
                ShowSettingsEditsAgain();
                SetSettingsStatus(
                    GamesTexts.SettingsRead(
                        OplGameSettings.FileName(discId),
                        !ReferenceEquals(settings, OplGameSettings.Empty),
                        OplModes.Of(settings),
                        _selected?.Opl,
                        _selected?.CompatibilityModeFlags ?? 0),
                    failed: false);
            }
        }
        catch (LoadoutBayException ex)
        {
            NotAnswered(ex, host);
            if (read == _settingsRead)
            {
                // The changes to them wait for the next list.
                _held ??= _heldSettings;
                SetSettingsStatus(ex.Unreachable ? GamesTexts.SettingsNoAnswer : GamesTexts.SettingsNotRead + " " + ex.Message, failed: true);
            }
        }
        catch (OperationCanceledException) when (wait.IsCancellationRequested)
        {
            // Another game was selected while it waited.
        }
        finally
        {
            if (ReferenceEquals(_settingsWait, wait))
            {
                _settingsWait = null;
            }

            if (read == _settingsRead)
            {
                IsReadingSettings = false;
            }
        }
    }

    // The game's settings as they were read; with null, until they are, the grey boxes show what the list has from the last Connect, or nothing
    // where it doesn't know: never "no modes", which may be untrue.
    private void ShowSettings(OplGameSettings? settings)
    {
        _settings = settings;
        var known = settings is null ? _selected?.Opl : OplModes.Of(settings);
        for (var i = 0; i < CompatibilityModes.Count; i++)
        {
            CompatibilityModes[i].IsSet = known is not null && (known.Modes & (1 << i)) != 0;
        }

        EditorDma = known?.Dma ?? NoDma;
        OnPropertyChanged(nameof(CanEditSettings));
        OnEdited();
    }

    private void SetEditStatus(string text, bool failed)
    {
        _editStatus = text;
        _editFailed = failed;
        OnPropertyChanged(nameof(DetailsHelp));
        OnPropertyChanged(nameof(DetailsHelpIsError));
    }

    private void SetSettingsStatus(string text, bool failed)
    {
        _settingsStatus = text;
        _settingsFailed = failed;
        OnPropertyChanged(nameof(DetailsHelp));
        OnPropertyChanged(nameof(DetailsHelpIsError));
    }

    private byte EditorModes()
    {
        var modes = 0;
        for (var i = 0; i < CompatibilityModes.Count; i++)
        {
            modes |= CompatibilityModes[i].IsSet ? 1 << i : 0;
        }

        return (byte)modes;
    }

    private static string ModesLabel(byte modes) => modes == 0 ? "none" : InstalledGameRow.Modes(modes);

    // CD, CDDA, and DVD, plus the game's own disc type when it is none of those, so saving can keep it.
    private static DiscTypeChoice[] DiscTypeChoicesFor(byte? current)
    {
        DiscTypeChoice[] choices =
        [
            new(HdlDiscTypes.Ps2Cd, "CD"),
            new(HdlDiscTypes.Ps2CdDa, "CDDA"),
            new(HdlDiscTypes.Ps2Dvd, "DVD"),
        ];
        return current is byte value && choices.All(choice => choice.Value != value)
            ? [new DiscTypeChoice(value, "Current (0x" + value.ToString("X2", CultureInfo.InvariantCulture) + ")"), .. choices]
            : choices;
    }

    /// <summary>
    /// The library with a title for each incomplete install, which has no header to give one:
    /// the title database's, or what its partition name keeps of it.
    /// </summary>
    public async Task<BayLibrary> TitleIncompleteAsync(BayLibrary library)
    {
        ArgumentNullException.ThrowIfNull(library);
        return library.Games.Any(game => game.Incomplete)
            ? library with { Games = await IncompleteTitleLookup.ApplyAsync(library.Games, _titles) }
            : library;
    }

    // What the pages go by of the PS2 a list was read from, whichever read it was: its Loadout Bay, and how OPL's partition is.
    private void GoBy(BayLibrary read) => (BayVersion, BayRunsFrom, ReadInfo, _oplWaits) = (read.Hello.Version, read.BayRunsFrom, read.Info, read.OplWaits);

    /// <summary>Shows a list just read from Loadout Bay, by Connect or after an install.</summary>
    public void ShowRead(BayLibrary library, string host)
    {
        ArgumentNullException.ThrowIfNull(library);
        GoBy(library);
        SetConnected(true);
        Silent(null);
        EverConnected = true;
        var edits = UnsavedEdits();
        _heldSeveral = Several.IsDirty ? new HeldSettingsChange(_listed, [.. _selection.Select(game => game.PartitionName)], Several.Change) : _heldSeveral;
        (_listed, _oplMayBeElsewhere) = (library.Ps2, false);
        TakeHeld(_listed);
        ShowGames(library.Games);
        OnPropertyChanged(nameof(RemoveTip));
        ShowEditsAgain(edits);
        if (_heldSeveral?.In(_listed, Games) is { } several)
        {
            var change = _heldSeveral.Change;
            _heldSeveral = null;
            if (several.Count > 1)
            {
                SelectSeveral(several, change);
            }
        }

        var free = Gb(library.Space.FreeBytes);
        var total = Gb(library.Space.TotalBytes);
        // On a disk with a limit the header's free space counts only the part within it, and the line says so.
        var limit = library.Limit ?? _limits.For(host);
        var connected = Ps2Texts.Connected(Ps2s?.NameOf(_listed.ConsoleKey));
        Status = PageStatus.Ok(connected, GamesTexts.ConnectedDetail(library.Hello.Version, limit));
        // Partitions already past where new ones must end (from Loadout 0.11 or another tool): told once, moved never.
        if (library.Limit?.PastNotice is { } past)
        {
            Status = PageStatus.Warn(connected, past);
        }

        SetHeader(GamesTexts.Room(free + " GB", total + " GB"));
        if (library.MemoryCardError is { } error)
        {
            _log.Add("Memory cards weren't read from the PS2: " + error);
        }
    }

    /// <summary>
    /// A save of PS2 Setup that was cut short, found after this page's Connect (P12 on another page): the status says so,
    /// with the link "Open PS2 Setup", where it can be restored.
    /// </summary>
    public void ShowCutShort(Loadout.Setup.CutShortFind find)
    {
        ArgumentNullException.ThrowIfNull(find);
        var (headline, detail) = Loadout.Setup.SetupTexts.CutShortElsewhere(find);
        Status = PageStatus.Warn(headline, detail) with { Link = Loadout.Setup.SetupTexts.CutShortLink };
        _log.AddOnce(Status.LogLine);
    }

    /// <summary>
    /// A save of PS2 Setup once cut short, found whole after all after this page's Connect: the status says so, once
    /// (<see cref="Loadout.Setup.SetupTexts.SavedWhole"/>), so the check the save promised is never silent.
    /// </summary>
    public void ShowSavedWhole(string headline, string detail)
    {
        ArgumentNullException.ThrowIfNull(headline);
        ArgumentNullException.ThrowIfNull(detail);
        Status = PageStatus.Ok(headline, detail);
        _log.AddOnce(Status.LogLine);
    }

    /// <summary>
    /// After this page's Connect, the put-right of the PS2's card changes cut short (C17-2): its busy line while an answer
    /// changes a card, then its news, logged once.
    /// </summary>
    public void ShowCardNews(PageStatus status, bool log = true)
    {
        ArgumentNullException.ThrowIfNull(status);
        Status = status;
        if (log && status.Kind != StatusKind.Busy)
        {
            _log.AddOnce(status.LogLine);
        }
    }

    /// <summary>What the page changes on the PS2 now, as "Loadout is …" goes on: closing Loadout asks; null while it only reads.</summary>
    public string? Changing { get; private set; }

    // The page's work begins, and says what it is; SetConnecting(false) ends it.
    private void BeginWork(PageWork work)
    {
        Changing = work.Change;
        SetConnecting(true);
    }

    private void SetConnecting(bool value)
    {
        _connecting = value;
        Changing = value ? Changing : null;
        OnPropertyChanged(nameof(CanConnect));
        OnPropertyChanged(nameof(CanPutBay));
        OnPropertyChanged(nameof(CanFind));
        OnPropertyChanged(nameof(IsSearching));
        OnPropertyChanged(nameof(CanRemove));
        OnPropertyChanged(nameof(CanGiveCards));
        OnPropertyChanged(nameof(GiveCardsTip));
        OnPropertyChanged(nameof(CanShowSaves));
        OnEditorChanged();
    }

    private void SetConnected(bool value)
    {
        _connected = value;
        OnPropertyChanged(nameof(ConnectLabel));
        OnPropertyChanged(nameof(ConnectIsPrimary));
        OnPropertyChanged(nameof(CanGiveCards));
        OnPropertyChanged(nameof(GiveCardsTip));
        OnPropertyChanged(nameof(CanShowSaves));
        OnPropertyChanged(nameof(OffersPutBay));
        OnListChanged();
    }

    private void OnListChanged()
    {
        OnPropertyChanged(nameof(HasGames));
        OnPropertyChanged(nameof(NoGamesOnPs2));
        OnPropertyChanged(nameof(ShowsConnectButtons));
        OnPropertyChanged(nameof(ListNote));
        OnPropertyChanged(nameof(HasListNote));
        OnPropertyChanged(nameof(EmptyHeadline));
        OnPropertyChanged(nameof(EmptyDetail));
        OnPropertyChanged(nameof(OffersGuide));
        OnPropertyChanged(nameof(ShowsStatus));
        OnPropertyChanged(nameof(WithoutHardDisk));
        OnPropertyChanged(nameof(HasWithoutHardDisk));
        OnPropertyChanged(nameof(OffersStick));
        OnPropertyChanged(nameof(OffersStickAgain));
        OnPropertyChanged(nameof(EmptySteps));
        OnPropertyChanged(nameof(HasEmptySteps));
        OnPropertyChanged(nameof(ConnectIsPrimary));
    }

    private void OnEditorChanged()
    {
        Several.IsShown = _listed is not null && !_connecting && !_puttingBay && _selection.Length > 1 && SeveralHint().Length == 0;
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(CanEditSettings));
        OnPropertyChanged(nameof(HasFields));
        OnPropertyChanged(nameof(NamesGame));
        OnPropertyChanged(nameof(GameLine));
        OnPropertyChanged(nameof(GameLineTip));
        OnPropertyChanged(nameof(DetailsTip));
        OnPropertyChanged(nameof(EditorHint));
        OnEdited();
    }

    private void OnEdited()
    {
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(CanSave));
    }

    private static string Count(int games) => games == 1 ? "1 game" : games.ToString(CultureInfo.InvariantCulture) + " games";

    private static string Gb(ulong bytes) => (bytes / (double)(1L << 30)).ToString("0.0", CultureInfo.InvariantCulture);
}

/// <summary>One of OPL's compatibility modes, a check box in the editor labelled with its number.</summary>
public sealed class CompatibilityModeChoice : ObservableObject
{
    private bool _isSet;

    public CompatibilityModeChoice(int number)
    {
        Label = number.ToString(CultureInfo.InvariantCulture);
        Name = "Mode " + Label;
    }

    public string Label { get; }

    /// <summary>"Mode 3", for its tooltip and for UI Automation.</summary>
    public string Name { get; }

    // What a screen reader names the item: its words, not the class's.
    public override string ToString() => Label;

    public bool IsSet
    {
        get => _isSet;
        set => SetField(ref _isSet, value);
    }
}

public sealed record DiscTypeChoice(byte Value, string Label)
{
    // What a screen reader names the item: its words, not the record's.
    public override string ToString() => Label;
}
