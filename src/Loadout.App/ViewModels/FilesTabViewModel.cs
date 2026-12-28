using System.Collections.ObjectModel;
using System.Windows.Input;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Files;
using Loadout.Setup;

namespace Loadout.App;

/// <summary>A button of the card in place of the file list, or of the bar of finds: off with why as its tooltip.</summary>
public sealed record FilesButton(string Label, ICommand Run, string? Tip = null, bool IsEnabled = true, bool IsPrimary = false)
{
    public string Name => AccessLabel.Spoken(Label);

    /// <summary>What a screen reader calls the item of the list it is in.</summary>
    public override string ToString() => Name;
}

/// <summary>
/// PS2 Setup's tab "Files": the USB stick in the PS2, its memory cards and its hard disk's partitions, as files and folders. What it
/// shows, reads and says is Core's (<see cref="FilesBrowser"/>); this gives it to the view, and the page's news, Cancel and other tabs to it.
/// It changes things at once, each action asking its own question, so it never has changes to save.
/// </summary>
public sealed partial class FilesTabViewModel : ObservableObject, ISetupTab, IDisposable
{
    private readonly SetupViewModel _setup;
    private readonly FilesBrowser _files;
    private readonly OperationLog _log;
    private readonly FilesTabServices _services;
    private readonly PlacesHeading _heading = new();
    private readonly Dictionary<string, PlaceItem> _items = new(StringComparer.Ordinal);

    // News that came while the page ran something, shown once it is idle; and the news of the last folder, which leave with it.
    private CardNews? _held;
    private CardNews? _folderNews;
    private FindsBar? _bar;
    private bool _barIsOn;
    private bool _barUnsaved;
    private bool _barInstalls;

    // The names selected in the view's list, as it told them or was told.
    private IReadOnlyList<string> _shownSelected = [];

    // The address of the read shown, and the news that its hard disk's list can't be read, which leaves with that read.
    private string _host = string.Empty;
    private string? _consoleKey;

    // What the bar shows of OPL's partition, and what of the page's state keeps a change of it waiting, as Core was told it.
    private OplFinding? _opl;
    private OplHeld _oplHeld;

    // Whether this Loadout has its own Loadout Bay with it, which doesn't change while it is open; null until a PS2 with an older one is read.
    private bool? _bringsBay;

    // What was asked for on another page, or while the tab had no read to go by, and whether it needs one: done once the page is idle. With a way back
    // where it came from a message about missing room.
    private (Action Ask, bool NeedsRead, OplTrip? Trip)? _asked;
    private PageStatus? _listNews;
    private bool _connecting;

    // A file another tab asked for, whose row no panel has given the keyboard yet.
    private bool _fileAsked;

    /// <summary>The tab of <paramref name="setup"/>'s page.</summary>
    public FilesTabViewModel(SetupViewModel setup, FilesTabServices services)
    {
        _setup = setup ?? throw new ArgumentNullException(nameof(setup));
        _services = services ?? throw new ArgumentNullException(nameof(services));
        (_files, _log) = (services.Files, services.Log);
        _jobs = services.Jobs(this, Unexpected);
        _files.MenuOff = path => (_setup.MenuTab as MenuTabViewModel)?.WhyNotAdd(path);
        _files.OplHeld = () => _oplHeld with { BringsBay = _setup.Snapshot is { } read && OplMovePlans.NeedsNewerBay(read) && (_bringsBay ??= _services.BringsBay()) };
        NoteLinkCommand = new RelayCommand(FollowNote);
        HeaderLinkCommand = new RelayCommand(() =>
        {
            if (_files.HeaderLink is { IsEnabled: true } link)
            {
                Run(link.Command, _files.ShownRow?.Place);
            }
        });
        if (services.OplLook is { } look)
        {
            look.Found += (_, _) =>
            {
                SyncBar();

                // How the PS2 was seen to start may be known by now too: whether the partition OPL left can go is by that.
                _setup.CardsKnown();
            };
        }

        _files.Changed += (_, _) =>
        {
            Sync();
            _setup.DiskListChanged();
        };
        _files.ActionsChanged += (_, _) => SyncActions();
        _files.FolderSaid += (_, news) =>
        {
            _folderNews = news;
            Say(news);
        };
        _files.ListSaid += (_, news) => Say(news);
        _files.Answered += (_, version) =>
        {
            if (version is null && _ended is { } ended)
            {
                // What the last job did goes from the status with the connection: the next Connect tells what it removed.
                _services.OplLook?.NotSeen(_consoleKey, ended);
            }

            _ended = null;
            _setup.BayAnswered(_host, version);
        };
        _files.Left += (_, _) => LeaveFolderNews();
        _files.Unexpected += (_, ex) => Unexpected(ex);
        _setup.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SetupViewModel.HasUnsavedEdits))
            {
                SyncBar();
            }

            if (e.PropertyName == nameof(SetupViewModel.IsIdle))
            {
                _files.Busy = !_setup.IsIdle;
                SyncCard();
                SyncBar();
                DoAsked();
                foreach (var name in new[] { nameof(NoteLinkIsOn), nameof(NoteLinkTip), nameof(HeaderLinkIsOn), nameof(HeaderLinkTip) })
                {
                    OnPropertyChanged(name);
                }

                if (_setup.IsIdle && _held is { } held)
                {
                    _held = null;
                    Say(held);
                }
            }
            else if (e.PropertyName is nameof(SetupViewModel.ShowsUpdating) or nameof(SetupViewModel.FindLabel))
            {
                SyncCard();
            }
        };
        Sync();
    }

    /// <summary>The list has other rows, or a card stands in its place: the view shows them, and what is selected in them.</summary>
    public event EventHandler? RowsShown;

    /// <summary>A Connect the tab's own button or F5 began has shown its read, or why there is none (as the Memory cards tab's).</summary>
    public event EventHandler? Connected;

    /// <summary>Another tab asked for a file: the list has the keyboard once it is shown.</summary>
    public event EventHandler? FileAsked;

    /// <summary>The place shown is another row now.</summary>
    public event EventHandler? PlaceShown;

    /// <summary>Always 0: nothing on this tab waits to be saved.</summary>
    public int Changes => 0;

    /// <summary>PS2 Setup's frame.</summary>
    public SetupViewModel Page => _setup;

    // ---- The places ----

    /// <summary>The places' rows, <see cref="PlaceItem"/>s with the heading of the hard disk among them (<see cref="PlacesHeading"/>).</summary>
    public ObservableCollection<object> Rows { get; } = [];

    /// <summary>False where no place is known: the card then has the whole tab.</summary>
    public bool ShowsPlaces => _files.Places.Count > 0;

    /// <summary>The row of what is shown.</summary>
    public PlaceItem? ShownPlace { get; private set; }

    // ---- The folder ----

    /// <summary>The six buttons.</summary>
    public ObservableCollection<FileCommandItem> Toolbar { get; } = [];

    public ObservableCollection<FileCommandItem> RowMenu { get; } = [];

    public ObservableCollection<FileCommandItem> AreaMenu { get; } = [];

    /// <summary>The path above the list, its last part the folder shown.</summary>
    public IReadOnlyList<FolderCrumb> Crumbs { get; private set; } = [];

    public bool CanGoUp => _files.Actions.UpOff is null;

    /// <summary>Up's tooltip: its keys, or why it is off.</summary>
    public string UpTip => _files.Actions.UpOff ?? "Up one folder (Backspace)";

    /// <summary>The place's room, at the path's right end.</summary>
    public string Room => _files.Pane.Room;

    /// <summary>The link behind that room, of OPL's partition and the one it left last (<see cref="FilesBrowser.HeaderLink"/>); empty for none.</summary>
    public string HeaderLinkText => _files.HeaderLink?.Label ?? string.Empty;

    public bool HasHeaderLink => HeaderLinkText.Length > 0;

    public bool HeaderLinkIsOn => _files.HeaderLink?.IsEnabled == true;

    /// <summary>What the link does, or why it is off.</summary>
    public string? HeaderLinkTip => _files.HeaderLink is { } link ? link.Reason ?? link.Tip : null;

    public ICommand HeaderLinkCommand { get; }

    public FolderNote? Note { get; private set; }

    public bool HasNote => Note is not null;

    public bool NoteHasLink => Note is { LinkText.Length: > 0 };

    /// <summary>The note's link goes to where the thing is done; the one of a find, and Finish, are jobs, off while the page runs something.</summary>
    public bool NoteLinkIsOn => Note is { Link: not (FolderNoteLink.Find or FolderNoteLink.FinishOpl) } || (_setup.IsIdle && Note?.LinkOff is null);

    public string? NoteLinkTip => NoteLinkIsOn ? Note?.LinkTip : _setup.IsIdle ? Note?.LinkOff : CardTexts.WaitForPage;

    public ICommand NoteLinkCommand { get; }

    /// <summary>The folder's rows; the same object until they are others.</summary>
    public FileRows Files { get; private set; } = FileRows.None;

    /// <summary>True once the folder is read, also for one without rows.</summary>
    public bool ShowsFolder => _files.ShowsFolder;

    /// <summary>The names selected in them, as Core has them.</summary>
    public IReadOnlyList<string> Selected => _files.Selected;

    /// <summary>Which folder the rows are of: the list keeps its place while it is the same.</summary>
    public string FolderKey => (_files.ShownRow?.Key ?? string.Empty) + "|" + (Crumbs.Count == 0 ? string.Empty : Crumbs[^1].Inner);

    public bool ShowsChanged => _files.Pane.ShowsChanged;

    public string? ChangedTip => _files.Pane.ChangedTip;

    /// <summary>The line in place of the rows: that the folder is empty, or is still read.</summary>
    public string Line => _files.Line;

    public string Footer => _files.Footer;

    /// <summary>The footer's tooltip: Windows' own folders on the stick aren't listed; null for none.</summary>
    public string? FooterTip => _files.Pane.FooterTip;

    // ---- The card in place of the list, and the bar of finds ----

    public bool HasCard => _files.Pane.Card is not null;

    /// <summary>Empty where the panel above has the same news (<see cref="Until"/>).</summary>
    public string CardTitle => _until is null ? _files.Pane.Card?.Headline ?? string.Empty : string.Empty;

    public string CardDetail => _until ?? _files.Pane.Card?.Detail ?? string.Empty;

    /// <summary>The card's buttons; none while Update Loadout Bay runs, as nothing is to be done.</summary>
    public IReadOnlyList<FilesButton> CardButtons { get; private set; } = [];

    /// <summary>The bar at the top: what the Connect found of OPL's partition, and then the changes to files that were cut short.</summary>
    public bool HasBar => _opl is null ? _bar is not null : !_panelChooses;

    public string BarTitle => (_opl?.News ?? _bar?.News)?.Headline ?? string.Empty;

    public string BarDetail => (_opl?.News ?? _bar?.News)?.Detail ?? string.Empty;

    /// <summary>"1 of 3"; empty for a single one, and for OPL's partition.</summary>
    public string BarCount => _opl is not null ? string.Empty : _bar?.Count ?? string.Empty;

    public bool BarWarns => (_opl?.News ?? _bar?.News)?.Kind is CardNewsKind.Warn or CardNewsKind.Error;

    public IReadOnlyList<FilesButton> BarButtons { get; private set; } = [];

    // ---- What the frame tells and asks ----

    /// <summary>True once a read of the tab has lasted a second: the page's Cancel stops it while the page runs nothing itself.</summary>
    public bool CanCancel => _files.CanCancel;

    /// <summary>True where the PS2's Loadout Bay is too old for this tab alone.</summary>
    public bool TooOld => _files.TooOld;

    /// <summary>What that Cancel does.</summary>
    public string CancelTip => _files.CancelTip;

    /// <summary>What the look at the hard disk's list does, over the page's status while it lasts; null while none runs.</summary>
    public CardNews? Look => _files.Look;

    public void Cancel() => _files.Cancel();

    /// <summary>The page's status is another one: what the panel says isn't said on the card too.</summary>
    internal void StatusShown()
    {
        if (_until != Until())
        {
            SyncCard();
        }

        if (_panelChooses != PanelChooses)
        {
            _panelChooses = PanelChooses;
            OnPropertyChanged(nameof(HasBar));
        }
    }

    // While OPL's setting is lost, the panel of a job that had to wait for it says so and has "Choose the partition…": the message under it would say
    // it again, with the same button, so it stands only without that panel.
    private bool _panelChooses;

    private bool PanelChooses => _opl?.Act == OplFindingAct.Choose && _setup.ShownStatus.Link == FilesTexts.OplChooseLink;

    /// <summary>The card has an amber Connect of its own, as before the first one.</summary>
    internal bool CardConnects => CardButtons.Any(button => button.IsPrimary);

    /// <summary>Nothing is shown before the next Connect, whose one button is the page's own.</summary>
    internal bool WaitsForConnect => _until == FilesTexts.NothingUntilConnected;

    // What the card says while the panel above it has its headline, its text and its button: only when there is something to see. Null while it says all itself.
    private string? _until;

    private string? Until() =>
        _files.Pane.Card is not { } card || _setup.ShownStatus.Headline != card.Headline ? null
        : card.Buttons.Contains(FilesTexts.RepairLink) ? FilesTexts.NothingUntilRepaired
        : card.Buttons.Contains(FilesTexts.CheckList) ? FilesTexts.NothingUntilChecked
        : card.Buttons.Contains(FilesTexts.ConnectAgain) ? FilesTexts.NothingUntilConnected
        : null;

    /// <summary>The hard disk's list can't be read, or needs a repair.</summary>
    internal bool ListIsBroken => _files.ListIsBroken;

    /// <summary>"Check it…", on the card of the hard disk's list or beside its news: Loadout Bay looks at it.</summary>
    internal void CheckList() => _files.CheckList();

    /// <summary>"Repair…", on that card or beside its news.</summary>
    internal void Repair() => Press(_jobs.RepairListAsync());

    // The PS2 of the read shown, or of the last one: only told from another.
    private Loadout.Bay.ListedPs2 ReadOf => Loadout.Bay.ListedPs2.WithoutOpl(_host, _consoleKey);

    /// <summary>
    /// "Choose the partition…" on any page, or in the bar: asks at once, or as soon as the page's read is there, and never of another PS2 than
    /// <paramref name="about"/>, the one the message was about; null for this tab's own.
    /// </summary>
    internal void ChooseOplPartition(Loadout.Bay.ListedPs2? about = null)
    {
        about ??= ReadOf;
        AskOnceRead(() =>
        {
            if (about.Other(ReadOf) is { Told: true } other)
            {
                Say(FilesTexts.OplOfAnotherPs2(other));
                return;
            }

            Press(_jobs.ChooseOplAsync(key => _services.OplLook?.LastOf(key)));
        });
    }

    // Asks at once, or where the tab has no read, as the last one failed or there was none, once the page has connected. trip is the way the person is
    // on, which leads back where no read comes.
    private void AskOnceRead(Action ask, OplTrip? trip = null)
    {
        // The page's read is from before OPL's partition changed: where something else keeps Loadout Bay from reading, the status says what.
        if (_setup is { OplIsOld: true, IsIdle: true } && _setup.BayIsBusy())
        {
            _asked = null;
            if (trip is not null)
            {
                _setup.OfferBack(trip);
            }

            return;
        }

        _asked = (ask, true, trip);
        if (_setup is { IsIdle: true, OplIsOld: false } && !_files.HasRead)
        {
            _setup.ConnectAgain();
        }

        DoAsked();
    }

    // What a message about OPL's partition offers, beside a job's news or in the bar: after a change whose end Loadout didn't see, the tab has no read, and
    // the message stands there with its button all the same. Only on the PS2 that the message is about. trip is the way that message was on, caught as its
    // button is pressed: a Connect comes first, and the job takes the way with it.
    private void AskOfOpl(Func<Task> job, OplTrip? trip = null)
    {
        var about = ReadOf;
        AskOnceRead(() =>
        {
            if (about.Other(ReadOf) is { } other)
            {
                Say(FilesTexts.OplOfAnotherPs2(other));
                return;
            }

            Press(trip, job);
        }, trip);
    }

    /// <summary>
    /// "Show its progress" on any page, or in the bar: a change of OPL's partition that runs on the PS2 at <paramref name="host"/>, to its end. The PS2
    /// tells nothing else meanwhile, so no read is waited for.
    /// </summary>
    internal void WatchOpl(string host)
    {
        _asked = (() =>
        {
            _watched = host;
            Press(_jobs.WatchOplAsync(host));
        }, false, null);
        DoAsked();
    }

    /// <summary>Whether the tab's job changes OPL's partition, or follows that on the PS2 to its end.</summary>
    internal bool RunsOplChange => _jobs.Runs is FilesJobKind.MoveOpl or FilesJobKind.SwitchOpl or FilesJobKind.FinishOpl or FilesJobKind.WatchOpl;

    /// <summary>
    /// "Make OPL's partition bigger…" beside a message on any page that something had no room in it: asks for the size as soon as the page's read is there, and only of
    /// the PS2 that message was about; where that one's Loadout Bay is too old, this Loadout's own is started from memory first. <paramref name="trip"/> leads back.
    /// </summary>
    internal void ChangeOplSize(OplTrip trip)
    {
        _asked = null;
        if ((RunsOplChange || _jobs.Runs is FilesJobKind.StartBay)
            && trip.IsFor(Loadout.Bay.ListedPs2.Of(_host, _consoleKey, null)))
        {
            // That is under way, and the tab shows it. No question comes after it: its news lead back to where they came from last.
            _trip = _trip is { } on ? on with { Page = trip.Page, GoBack = trip.GoBack, ShownOn = null } : trip;
            return;
        }

        trip = trip with { Showed = _setup.Snapshot };
        if (trip.Way is { StartsBay: true, Ps2: { } ps2 })
        {
            _watched = ps2.Host;
            Press(trip, () => _jobs.StartBayAsync(ps2));
            return;
        }

        AskOnceRead(() => AskSize(trip), trip);
    }

    // "Change size…" of the tab itself: at once, or by the way of a message without one, where the PS2's Loadout Bay is too old for it.
    private void ChangeOplSize()
    {
        if (_setup.Snapshot is { } read && OplMovePlans.NeedsNewerBay(read))
        {
            ChangeOplSize(new OplTrip(new OplWay(0, Loadout.Bay.ListedPs2.Of(read.Host, read.Info), StartsBay: true), string.Empty, null) { FromMessage = false });
        }
        else
        {
            Press(_jobs.ChangeOplSizeAsync());
        }
    }

    private void AskSize(OplTrip trip)
    {
        var now = Loadout.Bay.ListedPs2.Of(_host, _consoleKey, _setup.Snapshot?.Info.OplPartition);
        if (!_setup.HasUnsavedEdits && !trip.IsFor(now) && trip.Way.Ps2?.Other(now) is { } other)
        {
            var again = trip with { Connects = true };
            if (!ReferenceEquals(trip.Showed, _setup.Snapshot))
            {
                // Nothing leads back to a list of the one that doesn't answer any more.
                _setup.Show(this, PageStatus.Warn(other.Headline, other.Detail));
            }
            else if (!trip.Connects && _setup.ConnectAgain())
            {
                _asked = (() => AskSize(again), true, again);
            }
            else
            {
                _setup.OfferBack(trip);
            }
        }
        else if (_files.OplSince(trip.Way.Ps2?.OplPartition) is { } changed)
        {
            // The message is from before that, and stays where it stands, as it says what happened then.
            _setup.Show(this, PageStatus.Of(changed).WithBack(trip));
        }
        else if (_opl?.ComesFirst == true || _files.FindsInOpl)
        {
            _setup.Show(this, PageStatus.Of(FilesTexts.AnswerOplFirst).WithBack(trip));
        }
        else
        {
            if (trip.GoBack is not null && _setup.Snapshot is { } read)
            {
                // Behind the question, and after it, the partition it is about.
                _files.ShowFile(new Place(PlaceKind.Partition, read.Info.OplPartition).Root);
            }

            Press(trip, () => _jobs.ChangeOplSizeAsync(trip.Way.Wanted, trip.FromMessage));
        }
    }

    // Without a read the status says why there is none, with the way back where the person came by one.
    private void DoAsked()
    {
        if (_asked is not { } asked || _ends || !_setup.IsIdle || _setup.MeetsAfterJob || (asked.NeedsRead && _setup.OplIsOld))
        {
            return;
        }

        _asked = null;
        if (!asked.NeedsRead || _files.HasRead)
        {
            asked.Ask();
        }
        else if (asked.Trip is { } trip)
        {
            _setup.OfferBack(trip);
        }
    }

    /// <summary>
    /// The job before met a PS2 that wasn't the one picked, and Loadout <paramref name="goes"/> there or not: what the job left to ask is asked on that one once
    /// it is read, or not at all.
    /// </summary>
    internal void Met(bool goes)
    {
        (var asked, _asked) = (_asked, null);
        if (goes && asked is { } left)
        {
            AskOnceRead(left.Ask, left.Trip);
        }
    }

    /// <summary>
    /// A page has connected to <paramref name="now"/>, or that one is picked: where that is another PS2, nothing leads back to a page's list of the one before,
    /// and no question that such a way led to comes any more.
    /// </summary>
    internal void ConnectedTo(Loadout.Bay.ListedPs2 now)
    {
        _trip = _trip?.IsFor(now) == false ? null : _trip;
        _asked = _asked?.Trip?.IsFor(now) == false ? null : _asked;
        _setup.DropWaysBack(now);
    }

    /// <summary>
    /// Another PS2 is picked: nothing asked for on the one before waits for it (but by a way that is for this one, <see cref="ConnectedTo"/>), and what the bar said
    /// of its partition of OPL's goes.
    /// </summary>
    internal void ClearPs2()
    {
        (_asked, _watched, _listNews, _fileAsked) = (_asked?.Trip is null ? null : _asked, null, null, false);
        (_host, _consoleKey) = (string.Empty, null);
        SyncBar();
    }

    /// <summary>"Show in Files" on another tab: the folder of what is at <paramref name="path"/>, with that selected.</summary>
    internal void ShowFile(string path)
    {
        if (_files.ShowFile(path))
        {
            _fileAsked = true;
            FileAsked?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>True once for each file another tab asked for: the panel gives its row the keyboard, also a panel made only after that, as the tab is shown.</summary>
    internal bool TakeFileAsked()
    {
        var asked = _fileAsked;
        _fileAsked = false;
        return asked;
    }

    /// <summary>The tab is shown, or not any more.</summary>
    internal void Watching(bool shown) => _files.Show(shown);

    internal void ShowRead(FilesContext context)
    {
        (_host, _consoleKey) = (context.Setup.Host, context.Setup.Info.ConsoleKey);
        SyncBar();
        if (_listNews is { } news)
        {
            _listNews = null;
            _setup.TakeBack(this, news);
        }

        _files.ShowRead(context);
    }

    internal void ShowNoRead(NoFolder none) => _files.ShowNoRead(none);

    /// <summary>Connect, Connect again or F5 with this tab shown.</summary>
    public void Connecting() => _connecting = true;

    internal void Knows(FilesContext context)
    {
        _consoleKey = context.Setup.Info.ConsoleKey;
        SyncBar();
        _files.Knows(context);
    }

    internal void Touched() => _files.Touched();

    internal void ConnectionIsBack() => _files.ConnectionIsBack();

    internal void ListCantBeRead() => _files.ListCantBeRead();

    internal void PageReads() => _files.PageReads();

    internal void PageReadEnded()
    {
        _files.PageReadEnded();
        if (_connecting)
        {
            _connecting = false;
            Connected?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Nothing to drop: the tab keeps no changes.</summary>
    public void DropChanges()
    {
    }

    public void Dispose() => _files.Dispose();

    // ---- What a person does ----

    /// <summary>
    /// A row of the places is selected: its place shows. <paramref name="byKey"/> where the arrow keys came to it, which pass others on
    /// their way.
    /// </summary>
    internal void Open(PlaceItem place, bool byKey) => _files.Open(place.Row, byKey);

    /// <summary>
    /// A click or Enter on a row that shows nothing by being selected, or on the one shown already: the PS2's own partitions open or fold,
    /// the games open Installed Games, and a place shows its top folder again.
    /// </summary>
    internal void Press(PlaceItem place)
    {
        switch (place.Row.Kind)
        {
            case PlaceRowKind.OwnPartitions:
                _files.Fold(!place.IsOpen);
                break;
            case PlaceRowKind.Games:
                _services.ShowInstalledGames();
                break;
            default:
                if (ReferenceEquals(place, ShownPlace) && (HasCard || Crumbs.Count > 1))
                {
                    _files.Open(place.Row);
                }

                break;
        }
    }

    internal void Fold(bool open) => _files.Fold(open);

    /// <summary>A part of the path.</summary>
    internal void Open(FolderCrumb crumb) => _files.Open(crumb.Inner);

    /// <summary>A double-click or Enter on a row.</summary>
    internal void Open(FolderRow row) => _files.Open(row);

    internal void Up() => _files.Up();

    internal void Select(IReadOnlyList<string> names)
    {
        _shownSelected = names;
        _files.Select(names);
    }

    /// <summary>A key of the list's: what it does, or in the footer why it is off, as a tooltip is no help to the keyboard.</summary>
    internal void RunKey(FileCommand command)
    {
        if (Toolbar.FirstOrDefault(item => item.Command == command) is { } item)
        {
            if (item.IsEnabled)
            {
                item.Run.Execute(null);
            }
            else if (item.Reason is { } why)
            {
                _files.Say(why);
            }
        }
    }

    // ---- What is shown ----

    private void Sync()
    {
        var rows = _files.Places.Select(row =>
        {
            if (!_items.TryGetValue(row.Key, out var item))
            {
                _items[row.Key] = item = new PlaceItem(row);
            }

            item.Update(row);
            return item;
        }).ToList();
        _heading.Update(_files.Heading);
        FileCommandItem.Sync(_heading.Menu, _files.DiskMenu, Item);
        List<object> wanted = [.. rows.Where(item => !item.Row.OnDisk)];
        if (rows.Exists(item => item.Row.OnDisk))
        {
            wanted.Add(_heading);
            wanted.AddRange(rows.Where(item => item.Row.OnDisk));
        }

        // The row shown is known before the list hears of its rows: one that goes takes the list's selection with it.
        var shown = _files.ShownRow is { } now ? _items[now.Key] : null;
        var another = !ReferenceEquals(shown, ShownPlace);
        ShownPlace = shown;
        CardsTabViewModel.SyncList(Rows, wanted);
        if (another)
        {
            PlaceShown?.Invoke(this, EventArgs.Empty);
        }

        var pane = _files.Pane;
        if (!Crumbs.SequenceEqual(pane.Crumbs))
        {
            Crumbs = pane.Crumbs;
            OnPropertyChanged(nameof(Crumbs));
        }

        Note = pane.Note;
        SyncCard();
        SyncBar();
        SyncActions();
        foreach (var name in new[]
        {
            nameof(ShowsPlaces), nameof(Room), nameof(HeaderLinkText), nameof(HasHeaderLink), nameof(HeaderLinkIsOn), nameof(HeaderLinkTip), nameof(Note), nameof(HasNote), nameof(NoteHasLink), nameof(NoteLinkIsOn), nameof(NoteLinkTip), nameof(ShowsChanged),
            nameof(ChangedTip), nameof(Line), nameof(CanCancel), nameof(Look), nameof(FooterTip),
        })
        {
            OnPropertyChanged(name);
        }

        // Also where only the selection is another, as after a job that left the rows as they were.
        var others = Files.Sort != pane.Sort || !Files.SequenceEqual(pane.Rows);
        if (others || !(ReferenceEquals(_shownSelected, Selected) || _shownSelected.SequenceEqual(Selected)))
        {
            Files = others ? new FileRows(pane.Rows, pane.Sort, _files.SortBy) : Files;
            _shownSelected = Selected;
            RowsShown?.Invoke(this, EventArgs.Empty);
        }

        OnPropertyChanged(nameof(ShowsFolder));
    }

    private void SyncActions()
    {
        var actions = _files.Actions;
        FileCommandItem.Sync(Toolbar, actions.Buttons, command => Item(command, command == FileCommand.Add ? [] : null));
        if (Toolbar.FirstOrDefault(item => item.HasMenu) is { Menu: { } menu })
        {
            FileCommandItem.Sync(menu, actions.AddMenu, Item);
        }

        FileCommandItem.Sync(RowMenu, actions.RowMenu, Item);
        FileCommandItem.Sync(AreaMenu, actions.AreaMenu, Item);
        OnPropertyChanged(nameof(CanGoUp));
        OnPropertyChanged(nameof(UpTip));
        OnPropertyChanged(nameof(DragTakes));
        OnPropertyChanged(nameof(DragRefused));
        OnPropertyChanged(nameof(Footer));
    }

    /// <summary>The menu of a partition's row, made as it opens; empty for the other rows.</summary>
    internal ObservableCollection<FileCommandItem> MenuOf(PlaceItem place)
    {
        // Its own partition, whatever is shown.
        FileCommandItem.Sync(place.Menu, _files.MenuOf(place.Row), command => new FileCommandItem(command, new RelayCommand(() => Run(command, place.Row.Place))));
        return place.Menu;
    }

    internal void FindMayChange() => SyncCard();

    // The card's buttons, by their labels, which are Core's.
    private void SyncCard()
    {
        var card = _files.Pane.Card;
        var idle = _setup.IsIdle;
        _until = Until();
        CardButtons = card is null || _until is not null || _setup.ShowsUpdating ? [] : [.. card.Buttons.Select(label => label switch
        {
            CardTexts.ConnectButton => new FilesButton(label, _setup.ConnectCommand, CardTexts.ConnectTip, idle, IsPrimary: true),
            CardTexts.FindBayButton => new FilesButton(_setup.FindLabel, _setup.FindBayCommand, _setup.FindTip, _setup.CanFind),
            CardTexts.UpdateBayName => new FilesButton(CardTexts.UpdateBayButton, _setup.UpdateBayCommand, CardTexts.UpdateBayTip, idle),
            FilesTexts.GoToMemoryCards => new FilesButton(label, new RelayCommand(ToMemoryCards)),
            FilesTexts.CheckList => new FilesButton(
                label, new RelayCommand(CheckList), _files.CanCheckList ? FilesTexts.CheckListTip : "Loadout Bay is busy. " + FilesTexts.LooksAtListNow, idle && _files.CanCheckList),
            FilesTexts.ConnectAgain => new FilesButton(label, _setup.ConnectCommand, CardTexts.ConnectTip, idle),
            FilesTexts.RepairLink => new FilesButton(label, new RelayCommand(Repair), idle ? FilesTexts.RepairTip : CardTexts.WaitForPage, idle),
            _ => throw new InvalidOperationException("The card's button " + label + " does nothing."),
        })];
        foreach (var name in new[] { nameof(HasCard), nameof(CardTitle), nameof(CardDetail), nameof(CardButtons) })
        {
            OnPropertyChanged(name);
        }

        _setup.ConnectLooksChanged();
    }

    /// <inheritdoc cref="FilesBrowser.FindsInOpl"/>
    internal bool FindsInOpl => _files.FindsInOpl;

    /// <summary>A game's install on another page began or ended, or that page's reading: the bar's button follows.</summary>
    internal void BayBusyChanged() => SyncBar();

    private void SyncBar()
    {
        var (idle, unsaved, installs) = (_setup.IsIdle, _setup.HasUnsavedEdits, _setup.InstallsOnPs2);
        var opl = _services.OplLook?.FindingOf(_consoleKey);

        // What this finding's button does waits for the answers about files in OPL's partition, so their messages come first here; and before one that nothing
        // waits for, as "First answer the message below." means theirs.
        if (opl is { Act: OplFindingAct.TryAgain or OplFindingAct.SwitchTo or OplFindingAct.Finish } or { ComesFirst: false } && _files is { FindsInOpl: true, Bar: not null })
        {
            opl = null;
        }

        if (ReferenceEquals(_bar?.Find, _files.Bar?.Find) && _bar?.Count == _files.Bar?.Count && ReferenceEquals(opl, _opl)
            && (idle, unsaved, installs) == (_barIsOn, _barUnsaved, _barInstalls))
        {
            return;
        }

        (_bar, _opl, _barIsOn, _barUnsaved, _barInstalls) = (_files.Bar, opl, idle, unsaved, installs);
        _panelChooses = PanelChooses;

        // OK and Not now only close it, whatever runs.
        BarButtons = opl is not null ? OplButtons(opl, idle, unsaved, installs) : _bar is not { } bar ? [] : [.. bar.Buttons.Select(button => idle || button.Action is FindAction.Ok or FindAction.NotNow
            ? new FilesButton(button.Label, new RelayCommand(() => Press(_jobs.AnswerAsync(bar.Find, button.Action))))
            : new FilesButton(button.Label, new RelayCommand(() => { }), CardTexts.WaitForPage, IsEnabled: false))];
        foreach (var name in new[] { nameof(HasBar), nameof(BarTitle), nameof(BarDetail), nameof(BarCount), nameof(BarWarns), nameof(BarButtons) })
        {
            OnPropertyChanged(name);
        }

        // The rows' menus, the note and the header go by it too. This comes back here once, with nothing new.
        var held = new OplHeld(installs, unsaved, Waits: opl?.ComesFirst == true, Finishes: opl?.Act == OplFindingAct.Finish);
        if (held != _oplHeld)
        {
            _oplHeld = held;
            _files.OplHeldChanged();
        }
    }

    // What a finding's button does, and what takes the finding away: first the safe one where the other removes a partition.
    private List<FilesButton> OplButtons(OplFinding finding, bool idle, bool unsaved, bool installs)
    {
        var buttons = new List<FilesButton>();
        if (finding is { Act: not OplFindingAct.RemoveOld, Label: { } label })
        {
            var off = finding.Off(installs, !idle, unsaved);
            buttons.Add(new FilesButton(label, new RelayCommand(() => Follow(finding)), off ?? finding.Tip, off is null));
        }

        if (finding.LeaveLabel is { } leave)
        {
            buttons.Add(new FilesButton(leave, new RelayCommand(() =>
            {
                if (_services.OplLook?.Leave(_consoleKey) is { } news)
                {
                    Say(news);
                }
            })));
        }

        if (finding is { Act: OplFindingAct.RemoveOld, To: { } old, Label: { } remove })
        {
            var off = finding.Off(installs, !idle, unsaved);
            buttons.Add(new FilesButton(remove, new RelayCommand(() => AskOfOpl(() => _jobs.RemovePartitionAsync(new Place(PlaceKind.Partition, old)))), off, off is null));
        }

        return buttons;
    }

    private void Follow(OplFinding finding)
    {
        switch (finding)
        {
            case { Act: OplFindingAct.Choose }:
                ChooseOplPartition();
                break;
            case { Act: OplFindingAct.TryAgain or OplFindingAct.SwitchTo, To: { } to }:
                AskOfOpl(() => _jobs.SwitchOplAsync(to));
                break;
            case { Act: OplFindingAct.TryAgain }:
                AskOfOpl(() => _jobs.ChangeOplSizeAsync());
                break;
            case { Act: OplFindingAct.Finish }:
                AskOfOpl(_jobs.FinishOplAsync);
                break;
            case { Act: OplFindingAct.Watch }:
                WatchOpl(_host);
                break;
            case { Act: OplFindingAct.ShowOnPc, Folder: { } folder }:
                Press(ShowOnPcAsync(folder));
                break;
        }
    }

    private FileCommandItem Item(FileCommand command) => Item(command, null);

    private FileCommandItem Item(FileCommand command, ObservableCollection<FileCommandItem>? menu) => new(command, new RelayCommand(() => Run(command)), menu);

    // ---- The links ----

    private void FollowNote()
    {
        switch (Note?.Link)
        {
            case FolderNoteLink.MemoryCards:
                ToMemoryCards();
                break;
            case FolderNoteLink.OplSettings:
                _setup.ShowsOplTab = true;
                break;
            case FolderNoteLink.StartupMenu:
                _setup.ShowsMenuTab = true;
                break;
            case FolderNoteLink.InstalledGames:
                _services.ShowInstalledGames();
                break;
            case FolderNoteLink.FinishOpl:
                Press(_jobs.FinishOplAsync());
                break;
            case FolderNoteLink.Find when Note is { Find: { } find }:
                Press(_jobs.AnswerAsync(find, FindsBar.ButtonsOf(find)[0].Action));
                break;
            case FolderNoteLink.Apps:
                _setup.ShowApps();
                break;
        }
    }

    // The Memory cards tab with the card shown here, and the save this folder is of.
    private void ToMemoryCards()
    {
        if (_files.ShownRow?.Place?.Slot is { } slot)
        {
            _setup.ShowMemoryCard(slot, Crumbs.Count > 1 ? Crumbs[1].Label : null);
        }
    }

    // ---- The news ----

    private void Say(CardNews news)
    {
        if (!_setup.IsIdle)
        {
            // Never over the busy line of what runs.
            _held = news;
            return;
        }

        var status = PageStatus.Of(news);
        if (news == FilesTexts.ListNotRead)
        {
            _listNews = status = status with { Link = FilesTexts.CheckList };
        }
        else if (_files.OffersRepair(news))
        {
            _listNews = status = status with { Link = FilesTexts.RepairLink };
        }

        _setup.Show(this, status);
    }

    private void LeaveFolderNews()
    {
        if (_folderNews is { } news)
        {
            _folderNews = null;
            _held = ReferenceEquals(_held, news) ? null : _held;
            _setup.TakeBack(this, PageStatus.Of(news));
        }
    }
}
