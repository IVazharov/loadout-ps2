using Loadout.Bay;
using Loadout.Cards;
using Loadout.Persistence;
using Loadout.Setup;

namespace Loadout.App;

/// <summary>
/// The Memory cards tab's PS2 side: the page's read and its cards, "The PS2" while no read is shown, and the background
/// read of what OPL's cards hold, the installed games and the saves' icons (<see cref="CardContentsReader"/>).
/// </summary>
public sealed partial class CardsTabViewModel
{
    private static readonly CardRead NotRead = new(CardState.CantRead, null, null, [], null, null, null);

    // The PS2, as the page's read found it: what the list shows of it, whether the page reads it now, its setup (by which a
    // memory card's Format… is judged), both slots' reads, OPL's cards on its hard disk with their sizes and times, the
    // installed games naming them, and where it was read.
    private Ps2Shown _ps2 = Ps2Shown.NotConnected;
    private SetupSnapshot? _snapshot;
    private bool _reading;
    private CardRead?[] _slots = [null, null];
    private RealCard?[] _slotCards = [null, null];
    private List<OplCardShown> _oplCards = [];
    private IReadOnlyList<CardGame> _games = [];

    // What has told OPL's cards of one name apart since the Connect that read them (CardNames.ToldApart), which each keeps.
    private IReadOnlyDictionary<string, string> _apart = new Dictionary<string, string>();

    // The installed games whose OPL settings couldn't be read; null while the games of this PS2 aren't read.
    private IReadOnlyList<string>? _gamesUnread;

    // A Connect of the page whose own read of the installed games and their OPL settings is still to come: until
    // then who uses a card isn't known, whatever Installed Games read before.
    private bool _gamesOwed;
    private string? _host;
    private string? _consoleKey;

    // The PS2 may have been played on since this tab's read: Installed Games connected after it, the page connects again, or Show its saves would
    // say of it that a game has no save. What a game has on the cards is then only said of cards read again (ShowSavesOf), and what OPL's cards
    // were found to hold isn't kept, as OPL may write into one without a new time.
    private bool _mayBeOld;

    // Whether the tab is shown now, so what another page changes on the PS2's cards is read at once.
    private bool _shown;

    // Whether OPL's cards were listed, so one that isn't among them isn't on the PS2 any more.
    private bool _oplListed;
    private string? _vmc;

    // Why it isn't known which partition OPL uses (Ps2CardsRead.OplWaits), or null.
    private string? _oplWaits;
    private CardContentsReader? _reader;
    private CancellationTokenSource? _readerStop;

    /// <summary>The page reads the PS2 (P3), or stopped: while it reads, memory card 1 and 2 say "Reading…".</summary>
    public void Reading(bool reading)
    {
        if (_reading != reading)
        {
            _reading = reading;
            Rebuild();
        }
    }

    /// <summary>
    /// The page shows no read: "The PS2" says why (not connected, couldn't be reached, or a Loadout Bay too old); the PS2's
    /// cards and their background read go.
    /// </summary>
    public void ShowPs2(Ps2Shown shown)
    {
        if (shown == Ps2Shown.Read)
        {
            throw new ArgumentOutOfRangeException(nameof(shown), shown, "A read comes with ShowRead.");
        }

        StopContents();
        _ps2 = shown;
        _snapshot = null;
        _reading = false;
        (_wantsUnused, _wantsSaves) = (false, null);
        Rebuild();
        ConnectShown();
    }

    /// <summary>Another PS2 is picked: this one's cards, games and icons go, so that a read of the next one shows none of them while it runs.</summary>
    internal void ClearPs2()
    {
        (_consoleKey, _host, _vmc, _oplWaits) = (null, null, null, null);
        (_games, _gamesUnread, _oplCards, _oplListed) = ([], null, [], false);
        (_slots, _slotCards) = ([null, null], [null, null]);
        (_gamesOwed, _mayBeOld, _unusedToShow, _saveToShow) = (false, false, false, null);
        _made++;
        _putBackOffers.Ps2Changed();
        ForgetPs2Icons();
        ShowPs2(Ps2Shown.NotConnected);
    }

    /// <summary>
    /// The page's read, with the PS2's cards read on its connection (<see cref="Ps2CardReader.ReadAsync"/>); null cards for a
    /// Loadout Bay too old for this tab (M3) while the other tabs work. OPL's cards show at once by name and size, a card
    /// whose file didn't change keeping what it was found to hold, but not over a Connect of the user's (<paramref name="connect"/>), and a
    /// card missing from OPL's folder with an open record of a change to it that didn't finish shows from that record (C15-3). Then the
    /// background read starts. That Connect reads the installed games again too, with the cards their OPL settings name now, though Installed
    /// Games has them.
    /// </summary>
    public void ShowRead(SetupSnapshot read, Ps2CardsRead? cards, bool connect)
    {
        ArgumentNullException.ThrowIfNull(read);
        Ps2Again.Read();
        if (connect)
        {
            _putBackOffers.Ps2Changed();
            _gamesOwed = true;
            _gamesUnread = null;
            _mayBeOld = true;
        }

        List(read, cards);
        ConnectShown();
    }

    /// <summary>What the memory card in a slot is known to hold, as this tab read it last, for the rules of the Files tab; null for a slot without a card that reads.</summary>
    internal CardFacts? FactsOf(int slot) => _ps2 == Ps2Shown.Read ? _slots[slot]?.Facts : null;

    /// <summary>
    /// The Files tab's "Go to Memory cards": the PS2's card in <paramref name="slot"/> is selected, and on it the save in
    /// <paramref name="folder"/> where it has one; its row gets the keyboard once the tab shows (<see cref="TakeSaveToShow"/>).
    /// </summary>
    internal void ShowSlot(int slot, string? folder)
    {
        if (_itemsByKey.GetValueOrDefault(CardList.SlotKey(slot)) is not { } item)
        {
            return;
        }

        (_wantsUnused, _wantsSaves) = (false, null);
        Select(item);
        OnPropertyChanged(nameof(SelectedRow));
        (_unusedToShow, _saveToShow) = (true, folder);
        UnusedSelected?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The save such a link asked for, once; null for none, or one the card doesn't list.</summary>
    internal SaveItem? TakeSaveToShow()
    {
        var folder = _saveToShow;
        _saveToShow = null;
        return folder is null ? null : Saves.FirstOrDefault(save => string.Equals(save.FolderName, folder, StringComparison.Ordinal));
    }

    private string? _saveToShow;

    // A read of the PS2's cards, the page's or one after a change, listed.
    private void List(SetupSnapshot read, Ps2CardsRead? cards)
    {
        StopContents();
        _reading = false;
        _host = read.Host;
        if (cards is null)
        {
            _ps2 = Ps2Shown.NeedsNewerBay;
            _snapshot = null;
            Rebuild();
            return;
        }

        if (!string.Equals(_consoleKey, cards.ConsoleKey, StringComparison.Ordinal))
        {
            // Another PS2's games, cards and icons say nothing here.
            _games = [];
            _gamesUnread = null;
            _oplCards = [];
            ForgetPs2Icons();
        }

        // A new Connect names the cards anew; the same one's cards read again, after a job, keep what told them apart.
        if (!ReferenceEquals(_snapshot, read))
        {
            _apart = new Dictionary<string, string>();
        }

        _ps2 = Ps2Shown.Read;
        _snapshot = read;
        _made++;
        _consoleKey = cards.ConsoleKey;
        (_vmc, _oplWaits) = (Ps2CardReader.VmcFolderOf(read.Info), cards.OplWaits);
        _oplListed = cards.OplListed;
        _slots = [cards.Cards.ElementAtOrDefault(0), cards.Cards.ElementAtOrDefault(1)];
        // A memory card's every connection is a card job's, in its own turn of Loadout Bay (C17-5); its last read is the page's
        // latest read of it, with the facts the rules judge by (C17-1).
        var ps2 = Listed!;
        _slotCards = [.. Enumerable.Range(0, 2).Select(slot => new RealCard(ct => ConnectInTurnAsync(ps2, ct), slot, CardSource.OfSlot(ps2.ConsoleKey, slot), _services.Jobs, () => _slots[slot] ?? NotRead))];
        _oplCards = [.. CardList.OplCardsOf(cards, OpenChanges(cards.ConsoleKey), _mayBeOld ? [] : _oplCards)];
        _mayBeOld = false;
        if (cards.OplListed)
        {
            // Installed Games says which of its games' cards are there, also after a change of OPL's VMC folder on the Files tab.
            _services.OplCardsRead(cards.OplCards, ps2);
        }

        TakeInstalledGames();
        Rebuild();
        _setup.CardsKnown();
        StartContents(cards);
    }

    /// <summary>Installed Games read the PS2's games: they name OPL's cards from now on, and the list is sorted again.</summary>
    public void InstalledGamesRead()
    {
        _mayBeOld |= _ps2 == Ps2Shown.Read;
        if (_services.InstalledGames() is not null)
        {
            _gamesOwed = false;
            TakeInstalledGames();
            Rebuild();
        }
    }

    // The installed games as Installed Games has them, once it read them; who uses a card only where no newer read of them is to come.
    private void TakeInstalledGames()
    {
        if (_services.InstalledGames() is { } games)
        {
            (_games, _gamesUnread) = (games.Games, _gamesOwed ? null : games.Unread);
        }
    }

    /// <summary>
    /// Installed Games gave a memory card or removed a game, or an install gave one, so OPL's cards are no longer as this tab lists them:
    /// the PS2's cards are read again as after a job of the tab, at once while it is shown, else when it is next, in
    /// Loadout Bay's turn after whatever page has it.
    /// </summary>
    public void Ps2CardsChanged()
    {
        if (!_disposed)
        {
            _putBackOffers.Ps2Changed();
            _setup.CardsTouched();
            _roomChanged = true;
            TellRoomChanged();
            _ = SafelyAsync(ReadPs2AgainAsync(() => Ps2Again.ChangedAsync(_shown)));
        }
    }

    // The PS2 whose cards the tab shows, by its read: a job made from the list keeps it from its press, whatever answers or is read later.
    private ListedPs2? Listed => _host is { } host ? ListedPs2.Of(host, _consoleKey, _snapshot?.Info.OplPartition) : null;

    // Every connection of the tab, a job's or a read's: only to the PS2 the list was read from, as another one at its address has cards of
    // the same names (small fixes 7; ListedPs2.CheckAsync).
    private static Task<LoadoutBayClient> Connect(ListedPs2 ps2, CancellationToken ct) => ps2.ConnectAsync(ps2.Host, BayWire.Port, ct);

    // The changes to this PS2's cards that didn't finish, whose records list OPL's card a cut write left deleted (C15-3), so
    // its way out can be offered there; none when the records can't be read, which is logged.
    private IReadOnlyList<CardJobRecord> OpenChanges(string? consoleKey)
    {
        try
        {
            return string.IsNullOrEmpty(consoleKey) ? [] : _services.Jobs.OpenForConsole(consoleKey);
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            _services.Log.Add("Loadout couldn't read the records of card changes that didn't finish: " + ex.Message);
            return [];
        }
    }

    // --- The background read of the PS2's cards ---

    private void StartContents(Ps2CardsRead cards)
    {
        var rows = cards.Cards.Select(card => card.State == CardState.Ready ? card.Saves : []).ToList();
        var oplCards = _oplCards.Where(card => !card.Missing).Select(card => card.Name).ToList();
        var work = new CardContentsWork(_vmc, oplCards, rows, CardContentsWork.ReadsGames(oplCards.Count, _gamesOwed, _services.InstalledGames() is not null));
        var ps2 = Listed!;
        var reader = new CardContentsReader(_services.Turn, ct => Connect(ps2, ct), _services.Icons, work);
        reader.Prefer(_selectedCard is { Kind: CardItemKind.OplOnHdd } shown ? shown.CardName : null);
        var stop = new CancellationTokenSource();
        _reader = reader;
        _readerStop = stop;
        _ = RunContentsAsync(reader, stop);
    }

    private void StopContents()
    {
        _readerStop?.Cancel();
        _readerStop = null;
        _reader = null;
    }

    // The background read, its finds on the UI thread; a lost connection is only logged, and the next read reads again.
    private async Task RunContentsAsync(CardContentsReader reader, CancellationTokenSource stop)
    {
        try
        {
            await reader.RunAsync(
                found =>
                {
                    if (!stop.IsCancellationRequested)
                    {
                        Found(found);
                    }
                },
                stop.Token);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // A new read, no read shown any more, or closing Loadout.
        }
        catch (LoadoutBayException ex)
        {
            _services.Log.Add("Loadout couldn't read what the PS2's cards hold: " + ex.LogText + " Connect again reads them again.");
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
        {
            Unexpected(ex);
        }
        finally
        {
            if (ReferenceEquals(_readerStop, stop))
            {
                _readerStop = null;
                _reader = null;
            }

            stop.Dispose();
        }
    }

    private void Found(CardContentsFound found)
    {
        switch (found)
        {
            case OplCardFound card:
                var at = _oplCards.FindIndex(shown => !shown.Missing && shown.Name == card.Name);
                if (at >= 0)
                {
                    // A card with a change to it that didn't finish is only read, as OplHddCard reads it.
                    _oplCards[at] = _oplCards[at] with { Read = HasOpenChange(card.Name) ? card.Read with { ReadOnlyReason = CardTexts.DriveNotPutRight } : card.Read };
                    Rebuild();
                }

                break;
            case GamesFound games:
                // Installed Games' rows follow, so the next read after a job takes these from there.
                _gamesOwed = false;
                _services.GamesRead(games.Rows);
                (_games, _gamesUnread) = (games.Games, games.Unread);
                Rebuild();
                break;
            case IconFound icon:
                IconRead((icon.CardKey, icon.Folder), icon.Still);
                if (_selectedCard?.Key == icon.CardKey)
                {
                    ShowIcons();
                }

                break;
            case NoIconFound none:
                // No square left for it: it shows no icon, as a save without one (F7).
                IconRead((none.CardKey, none.Folder), null);
                if (_selectedCard?.Key == none.CardKey)
                {
                    ShowIcons();
                }

                break;
        }
    }

    // True while a change to OPL's card on the PS2's hard disk that didn't finish has its record open; a record that can't be
    // read counts as one, so the card is only read.
    private bool HasOpenChange(string cardName)
    {
        try
        {
            return _services.Jobs.OpenFor(BayMemoryCards.SourceOf(_consoleKey, cardName, cardName)).Count > 0;
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            return true;
        }
    }
}
