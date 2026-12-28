using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Drives;
using Loadout.Persistence;
using Loadout.Setup;

namespace Loadout.App;

/// <summary>
/// PS2 Setup's tab "Memory cards", after "Start-up menu": the card list,
/// its groups and their items as Core's <see cref="CardList"/> builds them, folding, and the card selected; and the reading.
/// Nothing on it waits to be saved, as each action asks its own question and runs at once, so it
/// never has changes: no save bar, no unsaved dot, and leaving or closing never asks for it. It shows even while the PS2 isn't
/// connected, as drive cards and PCSX2's need no PS2.
/// <para>
/// The PS2's cards come with the page's one read (<see cref="ShowRead"/>), on its connection: memory card 1 and 2 as
/// <see cref="Ps2CardReader.ReadAsync"/> read them with the PS2's setup, so every card's facts and every write's last read
/// come from that read (C15-2: a memory card's <see cref="RealCard"/> is given it, never a fresh read without facts), and
/// OPL's cards on the hard disk by name and size. Then, without blocking, Core's <see cref="CardContentsReader"/> reads in
/// Loadout Bay's background turn what OPL's cards hold, the one shown first, the installed games when Installed Games hasn't
/// them, and the saves' icons, giving way to anything else, a write's own connection included. This PC's cards (the drives'
/// OPL and NHDDL cards, PCSX2's, Backups on this PC and the whole-card backups) are read when the tab opens and at Connect,
/// Connect again and F5, through one path (<see cref="Opening"/>, <see cref="Connecting"/>), and a drive's group follows it
/// being plugged in or out by itself. A drive just plugged in has its cut writes put right
/// (<see cref="DriveCard.PutRightOnAsync"/>), whether or not the tab was opened, before its cards are read, the news in PS2
/// Setup's status. The selected card's heading, its links, its right-click menu and the empty states are Core's
/// <see cref="CardPane"/>'s (CardsTabViewModel.Heading.cs); its save list, toolbar and SAVE DETAILS are Core's
/// <see cref="SaveList"/>'s and <see cref="SavePane"/>'s (CardsTabViewModel.Saves.cs); what their buttons, links and menu
/// items do, CardsTabViewModel.Actions.cs's.
/// </para>
/// </summary>
public sealed partial class CardsTabViewModel : ObservableObject, ISetupTab, IDisposable
{
    // Where the folded groups are kept between sessions, as a JSON list of their keys.
    private const string FoldedKey = "cards.folded";

    private readonly SetupViewModel _setup;
    private readonly CardsTabServices _services;
    private readonly HashSet<string> _folded;
    private readonly SaveDrag _drag;

    // The list's objects by key, kept from one build to the next, so a row the keyboard is on stays the same object.
    private readonly Dictionary<string, CardGroup> _groupsByKey = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CardItem> _itemsByKey = new(StringComparer.Ordinal);

    // The save list's icons, by the card's key and the save's folder: the background read's, and this PC's cards' read here.
    private readonly Dictionary<(string CardKey, string Folder), byte[]> _icons = [];

    // Counts the reads that give the cards' objects: an item's card is made again after one, as its address or drive may differ.
    private int _made;

    // The groups as last built; whether the tab has asked for this PC's cards this session, and whether its first card was
    // picked, once they were read; the card the user chose (or the first pick), kept for the session and selected again
    // whenever it is listed; and the card selected now, in its place while it isn't.
    private IReadOnlyList<CardListGroup> _built = [];
    private bool _pcWanted;
    private bool _pcOwed;
    private bool _opened;
    private string? _chosenKey;
    private string? _selectedKey;
    private CardItem? _selectedCard;
    private bool _disposed;

    // What the list was last built from, and the saves known to be incomplete as of then.
    private CardListInput _input = new();
    private IncompleteSaves _incomplete = IncompleteSaves.None;

    // "Open Memory cards" on another page: the first card no game uses is to be selected once that is known, unless the user selects one
    // first; and its row to get the keyboard once the list shows.
    private bool _wantsUnused;

    // "Show its saves" on Installed Games: the game whose card and newest save are to be selected once they are read, on the PS2 its list is of.
    // The same way: whatever the person selects first, or leaving the tab, takes its place.
    private (DiscId Game, string Title, ListedPs2? Ps2)? _wantsSaves;

    // A Connect of the tab's whose read isn't shown yet (Connected); and another page changed OPL's partition since the tab's news (TellRoomChanged).
    private bool _connecting;
    private bool _roomChanged;
    private bool _unusedToShow;

    /// <summary>The tab of <paramref name="setup"/>'s page, which shows its news, made with <paramref name="services"/>.</summary>
    public CardsTabViewModel(SetupViewModel setup, CardsTabServices services)
    {
        _setup = setup ?? throw new ArgumentNullException(nameof(setup));
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _folded = ReadFolded(services.UiState);

        // Files of saves dragged out in an earlier run go now.
        _drag = new SaveDrag(Path.Combine(Path.GetTempPath(), SaveDrag.FolderName), services.Backups, TimeProvider.System);
        _ = Task.Run(_drag.Clean);

        // While the page runs something (a card job among them), the actions that change a card or back up are off, with why.
        _setup.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SetupViewModel.IsIdle))
            {
                ShowPane();
                ShowSavePane();
                ShowHeld();
            }
        };
        Rebuild();
    }

    /// <summary>Always 0: nothing on this tab waits to be saved.</summary>
    public int Changes => 0;

    /// <summary>The card list's groups, each with its items, also while it is folded.</summary>
    public ObservableCollection<CardGroup> Groups { get; } = [];

    /// <summary>The card list's rows: each group's heading, then its cards unless it is folded.</summary>
    public ObservableCollection<object> Rows { get; } = [];

    /// <summary>
    /// The right-click menu of the card selected (Shift+F10 and the Menu key too): "_Back up the whole card" and "_Format…" on
    /// any card, "_Eject" added on a drive's card, "_Show in folder" on a card that is a file or folder on this PC, "_Show in
    /// folder" and "_Delete this backup…" on a whole-card backup, and first "Put it _back…" where its card isn't on the PS2, each
    /// with why it is off; none for "The PS2" and Backups on this PC, whose empty menu doesn't open.
    /// </summary>
    public ObservableCollection<CardCommandItem> CardMenu { get; } = [];

    /// <summary>The card selected, shown on the right; null before the tab first opened.</summary>
    public CardItem? SelectedCard => _selectedCard;

    /// <summary>
    /// The list's selection: the card selected. A heading the keyboard is on is never selected, and a row the list drops
    /// (its group folded) leaves the card selected as it is.
    /// </summary>
    public object? SelectedRow
    {
        get => _selectedCard;
        set
        {
            if (value is CardItem item && !ReferenceEquals(item, _selectedCard))
            {
                (_wantsUnused, _wantsSaves) = (false, null);
                Select(item);
            }
        }
    }

    /// <summary>The card "Open Memory cards" asked for is selected: the panel gives its row the keyboard (<see cref="TakeUnusedToShow"/>).</summary>
    public event EventHandler? UnusedSelected;

    /// <summary>
    /// "Open Memory cards" on Install's result or Give memory cards…: the first of OPL's game cards on the
    /// PS2 that no game uses is selected (Core's <see cref="CardList.FirstUnused"/>), now, or once the PS2 and its games are read; with
    /// none, the tab stays as it is.
    /// </summary>
    public void SelectFirstUnused()
    {
        (_wantsUnused, _wantsSaves) = (true, null);
        SelectUnused();
    }

    /// <summary>
    /// "Show its saves" on Installed Games: the card <paramref name="game"/> saves on is selected, on it the newest save of it, with the keyboard
    /// there, now or once the cards of <paramref name="ps2"/> are read; and what there is to say (Core's <see cref="GameSaves"/>). The game may
    /// have been played since this tab's read: that it has no save is only said of cards read after the press, and so is anything where Installed
    /// Games connected since. A save the last read has is shown at once.
    /// </summary>
    public void ShowSavesOf(DiscId game, string title, ListedPs2? ps2)
    {
        (_wantsUnused, _wantsSaves) = (false, (game, title, ps2));
        var again = _ps2 == Ps2Shown.Read && !IsAnother(ps2) && (_mayBeOld || GameSaves.Of(_input, game, title, _oplListed, []) is { News: not null });
        _mayBeOld |= again;
        SelectWantedSaves();
        if (again)
        {
            _ = SafelyAsync(ReadForSavesAsync());
        }
    }

    private bool IsAnother(ListedPs2? ps2) => Listed is { } listed && ps2?.Other(listed) is not null;

    // That read; where it fails, nothing is said of the game's saves but that.
    private async Task ReadForSavesAsync()
    {
        Reading(true);
        try
        {
            await Ps2Again.NowAsync();
        }
        catch (LoadoutBayException ex)
        {
            _services.Log.Add("Loadout couldn't read the PS2's memory cards again: " + ex.LogText);
            if (_wantsSaves is not null)
            {
                _wantsSaves = null;
                Tell(new CardNews(CardNewsKind.Error, "Couldn't read the memory cards", ex.Message));
            }
        }
        finally
        {
            Reading(false);
        }
    }

    private void SelectWantedSaves()
    {
        // Another PS2's cards, until the Connect that follows has read the list's own. Of cards that may be old only the card the
        // game uses is known, not what is on it.
        if (_wantsSaves is not { } wanted
            || IsAnother(wanted.Ps2)
            || GameSaves.Of(_mayBeOld ? Unread(_input) : _input, wanted.Game, wanted.Title, _oplListed, _folderProblem is null ? _backupSaves : []) is not { } shown)
        {
            return;
        }

        if (shown.IsKnown)
        {
            _wantsSaves = null;
        }

        if (shown.CardKey is null || !_itemsByKey.TryGetValue(shown.CardKey, out var item))
        {
            return;
        }

        if (item.Kind == CardItemKind.OplOnHdd && _groupsByKey.GetValueOrDefault(CardList.OplGroup) is { IsFolded: true } group)
        {
            Fold(group, false);
        }

        if (!ReferenceEquals(item, _selectedCard))
        {
            Select(item);
            OnPropertyChanged(nameof(SelectedRow));
        }

        if (!shown.IsKnown)
        {
            return;
        }

        _saveToShow = shown.Folder is { } folder ? BayWire.NameText(folder) : null;
        if (_saveToShow is not null && Saves.All(save => save.FolderName != _saveToShow))
        {
            // Find a save hides it.
            SaveFilter = string.Empty;
        }

        _unusedToShow = true;
        UnusedSelected?.Invoke(this, EventArgs.Empty);
        if (shown.News is { } news)
        {
            Tell(news);
        }
    }

    private static CardListInput Unread(CardListInput input) =>
        input with { Slots = [null, null], OplCards = [.. input.OplCards.Select(card => card with { Read = null })] };

    /// <summary>True once after such a card was selected, for the panel that shows it.</summary>
    internal bool TakeUnusedToShow()
    {
        var show = _unusedToShow;
        _unusedToShow = false;
        return show;
    }

    private void SelectUnused()
    {
        if (!_wantsUnused || CardList.FirstUnused(_input, _built) is not { Known: true } first)
        {
            return;
        }

        _wantsUnused = false;
        if (first.Key is null || !_itemsByKey.TryGetValue(first.Key, out var item))
        {
            return;
        }

        if (_groupsByKey.GetValueOrDefault(CardList.OplGroup) is { IsFolded: true } group)
        {
            Fold(group, false);
        }

        Select(item);
        OnPropertyChanged(nameof(SelectedRow));
        _unusedToShow = true;
        UnusedSelected?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The list icon the background read drew for a save, by its card's key and folder; null until it is read.</summary>
    public byte[]? IconOf(string cardKey, string folder) => _icons.GetValueOrDefault((cardKey, folder));

    /// <summary>Nothing to drop: the tab keeps no changes.</summary>
    public void DropChanges()
    {
    }

    /// <summary>Connect, Connect again or F5 with this tab shown: this PC's cards are read again, as when the tab opens.</summary>
    public void Connecting()
    {
        _connecting = true;
        Opening();
    }

    /// <summary>
    /// The read a Connect, Connect again or F5 on the tab began is shown, or why there is none: the panel gives the selected card's row
    /// the keyboard, which a button pressed with the mouse left on the window as it was off (Core's
    /// <see cref="KeyboardAfterJob.AfterConnect"/>).
    /// </summary>
    public event EventHandler? Connected;

    /// <summary>
    /// The tab opened (shown, or the page opened on it): this PC's cards are read, and the first time, once they are, the card
    /// to select is picked (memory card 1 when connected, else the first card on this PC, else "The PS2"). A Connect at the
    /// same moment reads them through <see cref="Connecting"/>, the same path, so once.
    /// </summary>
    public void Opening()
    {
        _pcWanted = true;
        _ = ReadThisPcAsync();
    }

    /// <summary>
    /// G2: a run of the automatic backup ended (Core's <see cref="AutoBackupSession.BackupsChanged"/>), or Show in folder found a
    /// card's file gone: once the tab has opened, this PC is read again as after a card job, so Backups on this PC lists the
    /// saves it kept. Never while a card job runs (H3): the read is owed then, and the job's end reads this PC again.
    /// </summary>
    public void BackupsChanged()
    {
        if (!_pcWanted || _disposed)
        {
            return;
        }

        if (_job is not null)
        {
            _pcOwed = true;
            return;
        }

        _ = ReadThisPcAsync();
    }

    /// <summary>Stops the background reads. The page calls this when the window closes.</summary>
    public void Dispose()
    {
        _disposed = true;
        _pcsx2Timer?.Stop();
        StopContents();
        _driveStop?.Cancel();
        _driveStop = null;
        _iconStop?.Cancel();
        _iconStop = null;
        _coverStop.Cancel();
    }

    /// <summary>A group's chevron, or Left and Right on its heading: folds or unfolds it, kept between sessions.</summary>
    internal void Fold(CardGroup group, bool folded)
    {
        // The whole-card backups' group is folded until it is opened: its key is kept while it is open.
        var keep = CardList.FoldsByDefault(group.Key) ? !folded : folded;
        if (!group.Folds || (keep ? !_folded.Add(group.Key) : !_folded.Remove(group.Key)))
        {
            return;
        }

        try
        {
            _services.UiState?.Set(FoldedKey, JsonSerializer.Serialize(_folded.Order(StringComparer.Ordinal).ToArray()));
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            // Only the fold state is lost.
        }

        Rebuild();
    }

    private static HashSet<string> ReadFolded(UiStateStore? store)
    {
        try
        {
            return store?.Get(FoldedKey) is { } kept && JsonSerializer.Deserialize<string[]>(kept) is { } keys
                ? keys.ToHashSet(StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or JsonException)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }
    }

    // Keeps a list's items as the new list has them: an item already there stays the same object, moved to its place.
    internal static void SyncList<T>(ObservableCollection<T> list, IReadOnlyList<T> wanted)
        where T : class
    {
        for (var at = 0; at < wanted.Count; at++)
        {
            if (at < list.Count && ReferenceEquals(list[at], wanted[at]))
            {
                continue;
            }

            var from = -1;
            for (var look = at + 1; look < list.Count; look++)
            {
                if (ReferenceEquals(list[look], wanted[at]))
                {
                    from = look;
                    break;
                }
            }

            if (from >= 0)
            {
                list.Move(from, at);
            }
            else
            {
                list.Insert(at, wanted[at]);
            }
        }

        while (list.Count > wanted.Count)
        {
            list.RemoveAt(list.Count - 1);
        }
    }

    // An error nothing else handled, in a read nobody waits for: in the error log and one Logs line.
    private void Unexpected(Exception ex)
    {
        ErrorLog.Write("Memory cards", ex);
        _services.Log.Add("Unexpected error: " + ex.Message + " Details are in " + ErrorLog.FileName + ".");
    }

    // --- The list ---

    // The groups built again from what is known, the card selected picked again (once the tab has opened), and the list's
    // objects kept up to date in place.
    private void Rebuild()
    {
        if (_disposed)
        {
            return;
        }

        // A title is read from the database once a build, however often a card is named by it.
        var titles = new Dictionary<DiscId, string?>();
        string? TitleOf(DiscId disc) => titles.TryGetValue(disc, out var known) ? known : titles[disc] = _services.TitleOf(disc);
        if (_ps2 == Ps2Shown.Read)
        {
            _apart = CardNames.ToldApart([.. _oplCards.Select(card => card.Name)], _games, TitleOf, _apart);
        }

        var input = new CardListInput
        {
            Ps2 = _reading ? Ps2Shown.Read : _ps2,
            Installing = _setup.WaitsForInstall,
            ChangesOpl = _setup.WaitsForOpl,
            Going = _setup.Going()?.Headline,
            Slots = _reading ? [null, null] : _slots,
            OplCards = _ps2 == Ps2Shown.Read ? _oplCards : [],
            OplWaits = _ps2 == Ps2Shown.Read ? _oplWaits : null,
            Games = _games,
            GamesUnread = _gamesUnread,
            TitleOf = TitleOf,
            Apart = _apart,
            Drives = [.. _driveTargets.Where(drive => _drives.ContainsKey(drive.Key)).Select(drive => _drives[drive.Key].Shown())],
            Pcsx2 = _pcsx2,
            Pcsx2Running = _running,
            BackedUpSaves = _totals?.Saves,
            SavesFolderProblem = _folderProblem,
            WholeCards = _wholeCards,
            Several = _setup.SeveralPs2s(),
            Folded = _folded,
            Job = _job is { Key: { } jobKey, Last.RailLine: { } jobLine } ? (jobKey, jobLine) : null,
        };
        _input = input;
        _incomplete = _services.Backups.Incomplete();
        var groups = CardList.Build(input);
        if (_opened)
        {
            _selectedKey = CardList.Pick(groups, _chosenKey, _selectedKey, _built);
            _chosenKey ??= _selectedKey;
        }

        _built = groups;
        var rows = new List<object>();
        var shownGroups = new List<CardGroup>();
        var groupKeys = new HashSet<string>(StringComparer.Ordinal);
        var itemKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var built in groups)
        {
            if (!_groupsByKey.TryGetValue(built.Key, out var group))
            {
                group = new CardGroup(this, built.Key);
                _groupsByKey[built.Key] = group;
            }

            group.Update(built);
            groupKeys.Add(built.Key);
            var items = new List<CardItem>();
            foreach (var shown in built.Items)
            {
                if (!_itemsByKey.TryGetValue(shown.Key, out var item))
                {
                    item = new CardItem(shown.Key, shown.Kind);
                    _itemsByKey[shown.Key] = item;
                }

                // An item's card stays the same object while its name and the read that gave it do.
                var (cardName, read, whole) = What(shown);
                var same = item.Made == _made && item.Name == shown.Name && item.Card is not null;
                item.Update(shown, cardName, read, whole, same ? item.Card : CardOf(shown, cardName, whole), _made);
                itemKeys.Add(shown.Key);
                items.Add(item);
            }

            SyncList(group.Items, items);
            shownGroups.Add(group);
            rows.Add(group);
            if (!group.IsFolded)
            {
                rows.AddRange(items);
            }
        }

        foreach (var key in _groupsByKey.Keys.Where(key => !groupKeys.Contains(key)).ToList())
        {
            _groupsByKey.Remove(key);
        }

        foreach (var key in _itemsByKey.Keys.Where(key => !itemKeys.Contains(key)).ToList())
        {
            _itemsByKey.Remove(key);
        }

        SyncList(Groups, shownGroups);
        SyncList(Rows, rows);
        SetSelected(_selectedKey is { } selected ? _itemsByKey.GetValueOrDefault(selected) : null);
        ShowPane();
        ShowSaves();

        // The list may have dropped the row while its group was folded: it gets it back once it shows again.
        OnPropertyChanged(nameof(SelectedRow));
        SelectUnused();
        SelectWantedSaves();
        TellNewCard();
    }

    // The news that offers to put a deleted card back isn't so any more once its game has a card again, as after Give memory cards… on
    // Installed Games: it says that instead, by Core's rule, in the status of whoever has it. Never while a job runs.
    private void TellNewCard()
    {
        if (_job is null && _ps2 == Ps2Shown.Read && _oplListed && _setup.IsIdle && _setup.CardNewsThere?.CardLink is { } link
            && PutBackOffers.InsteadOf(link, _gamesUnread is null ? [] : _games, _oplCards) is { } news)
        {
            _setup.Show(this, PageStatus.Of(news), log: false);
        }

        TellRoomChanged();
    }

    // Once another page changed OPL's partition (Ps2CardsChanged), the news after Delete this card… no longer says how much room is
    // free for game cards, as that figure may no longer be so; its Put it back looks at the room again as it is pressed.
    // Never while a job runs or the page is busy: then once it is idle and lists the PS2.
    private void TellRoomChanged()
    {
        if (!_roomChanged || _job is not null || !_setup.IsIdle)
        {
            return;
        }

        _roomChanged = false;
        if (_setup.CardNewsThere is { } there && PutBackOffers.WithoutRoom(there.CardLink, there.Detail) is { } detail)
        {
            _setup.Show(this, there with { Detail = detail }, log: false);
        }
    }

    // The read a Connect of the tab's began is shown: the keyboard goes to the selected card's row (Connected).
    private void ConnectShown()
    {
        if (_connecting)
        {
            _connecting = false;
            Connected?.Invoke(this, EventArgs.Empty);
        }
    }

    // What an item is of: OPL's card's name, its read (a whole-card backup's once it is shown), its saves known to be incomplete marked,
    // and a whole-card backup's record.
    private (string? CardName, CardRead? Read, WholeCardRecord? Whole) What(CardListItem shown)
    {
        var (name, read, whole) = AsRead(shown);
        return (name, read is null ? null : _incomplete.Mark(read, [.. WaitingOn(shown.Key).Where(job => job.Folder.Length > 0).Select(job => (job.Folder, job.Title))]), whole);
    }

    private (string? CardName, CardRead? Read, WholeCardRecord? Whole) AsRead(CardListItem shown)
    {
        switch (shown.Kind)
        {
            case CardItemKind.MemoryCard:
                return (null, _reading ? null : _slots[shown.Key == CardList.SlotKey(0) ? 0 : 1], null);
            case CardItemKind.OplOnHdd:
                var opl = _oplCards.First(card => CardList.OplKey(card.Name) == shown.Key);
                return (opl.Name, opl.Read, null);
            case CardItemKind.OplOnDrive:
                foreach (var drive in _drives.Values)
                {
                    foreach (var file in drive.Files.Where(file => CardList.DriveCardKey(drive.Drive.Key, file.Name) == shown.Key))
                    {
                        return (file.Name, drive.Reads.GetValueOrDefault(file.Name), null);
                    }

                    // K1: a card only an open record names, never read.
                    foreach (var name in drive.MissingNames().Where(name => CardList.DriveCardKey(drive.Drive.Key, name) == shown.Key))
                    {
                        return (name, null, null);
                    }
                }

                return (null, null, null);
            case CardItemKind.Pcsx2:
                return (null, _pcsx2.FirstOrDefault(card => CardList.Pcsx2Key(card.Card.Path) == shown.Key)?.Read, null);
            case CardItemKind.WholeCard:
                return (null, _wholeReads.GetValueOrDefault(shown.Key), _wholeCards.FirstOrDefault(card => CardList.WholeCardKey(card.File) == shown.Key));
            default:
                return (null, null, null);
        }
    }

    // The card an item is, named as the list names it now; none for "The PS2" and Backups on this PC.
    private ICard? CardOf(CardListItem shown, string? cardName, WholeCardRecord? whole)
    {
        switch (shown.Kind)
        {
            case CardItemKind.MemoryCard:
                return _slotCards[shown.Key == CardList.SlotKey(0) ? 0 : 1];
            case CardItemKind.OplOnHdd when _vmc is not null && Listed is { } ps2 && cardName is not null:
                return new OplHddCard(ct => ConnectInTurnAsync(ps2, ct), _vmc, cardName, BayMemoryCards.SourceOf(ps2.ConsoleKey, cardName, shown.Name), _services.Jobs, _services.Backups);
            case CardItemKind.OplOnDrive when cardName is not null && DriveOf(shown.Key) is { } drive:
                return new DriveCard(drive, cardName, CardSource.OfDrive(drive, cardName, shown.Name), _services.Jobs, _services.Backups);
            case CardItemKind.Pcsx2:
                return _pcsx2.FirstOrDefault(card => CardList.Pcsx2Key(card.Card.Path) == shown.Key) is { } pcsx2 ? Pcsx2CardOf(pcsx2.Card) : null;
            case CardItemKind.WholeCard when whole is not null:
                return new ImageFileCard(whole.File, whole.Source, CardKind.WholeBackup, () => false, readOnly: true);
            default:
                return null;
        }
    }

    // The card chosen in the list: kept for the session; OPL's card on the PS2 or on a drive is read before the others.
    private void Select(CardItem item)
    {
        _chosenKey = item.Key;
        _selectedKey = item.Key;
        SetSelected(item);
        ShowPane();
        ShowSaves();
        if (item.Kind == CardItemKind.OplOnHdd)
        {
            _reader?.Prefer(item.CardName);
        }
        else if (item.Kind == CardItemKind.OplOnDrive)
        {
            _drivePreferred = item.Key;
        }
    }

    /// <summary>
    /// A card job's news link, clicked in PS2 Setup's status: Show memory card 2 selects the card the
    /// saves went to; Open the backup opens the whole-card backups' group and selects the backup a format made; Show in folder
    /// opens File Explorer at a whole-card backup, or at the files an export wrote; Put it back runs Restore… of the save deleted, with its usual question;
    /// Put them back puts back the saves a delete of several backed up, after one question;
    /// Put it back after Delete this card… puts the whole card back.
    /// A card or backup no longer listed does nothing.
    /// </summary>
    internal void FollowNewsLink(CardNewsLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        switch (link.Kind)
        {
            case CardNewsLinkKind.ShowCard when link.Card is { } card
                && _itemsByKey.Values.FirstOrDefault(item => item.Card is { Kind: not CardKind.WholeBackup } shown && shown.Source.Is(card)) is { } target:
                Select(target);
                break;
            case CardNewsLinkKind.OpenBackup when link.File is { } file:
                if (_groupsByKey.GetValueOrDefault(CardList.WholeCardsGroup) is { IsFolded: true } group)
                {
                    Fold(group, false);
                }

                if (_itemsByKey.GetValueOrDefault(CardList.WholeCardKey(file)) is { } backup)
                {
                    Select(backup);
                }

                break;
            case CardNewsLinkKind.ShowInFolder when link.File is { } shownFile:
                ShowInFolder(link.Files.Count > 0 ? link.Files : [shownFile]);
                break;
            case CardNewsLinkKind.PutBack when link.Card is { } from && link.Folder is { } folder:
                _ = PutBackAsync(from, folder, link);
                break;
            case CardNewsLinkKind.PutThemBack when link.Card is { } deletedFrom && link.Saves.Count > 0:
                _ = PutThemBackAsync(deletedFrom, link);
                break;
            case CardNewsLinkKind.PutCardBack when link.Card is { } deleted && link.CardBack is { } back:
                _ = PutCardBackAsync(deleted, back);
                break;
        }
    }

    private void SetSelected(CardItem? item)
    {
        if (!ReferenceEquals(_selectedCard, item))
        {
            _selectedCard = item;
            OnPropertyChanged(nameof(SelectedCard));
        }
    }
}
