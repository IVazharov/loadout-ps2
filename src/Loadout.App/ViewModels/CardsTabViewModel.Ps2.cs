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
    private string? _host;
    private string? _consoleKey;
    private string? _vmc;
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
        Rebuild();
    }

    /// <summary>
    /// The page's read, with the PS2's cards read on its connection (<see cref="Ps2CardReader.ReadAsync"/>); null cards for a
    /// Loadout Bay too old for this tab (M3) while the other tabs work. OPL's cards show at once by name and size, a card
    /// whose file didn't change keeping what it was found to hold, and a card missing from OPL's folder with an open record of
    /// a change to it that didn't finish shows from that record (C15-3). Then the background read starts.
    /// </summary>
    public void ShowRead(SetupSnapshot read, Ps2CardsRead? cards)
    {
        ArgumentNullException.ThrowIfNull(read);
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
            _oplCards = [];
            ForgetPs2Icons();
        }

        _ps2 = Ps2Shown.Read;
        _snapshot = read;
        _made++;
        _consoleKey = cards.ConsoleKey;
        _vmc = Ps2CardReader.VmcFolderOf(read.Info);
        _slots = [cards.Cards.ElementAtOrDefault(0), cards.Cards.ElementAtOrDefault(1)];
        // A memory card's every connection is a card job's, in its own turn of Loadout Bay (C17-5); its last read is the page's
        // latest read of it, with the facts the rules judge by (C17-1).
        var host = read.Host;
        var key = _consoleKey;
        _slotCards = [.. Enumerable.Range(0, 2).Select(slot => new RealCard(ct => ConnectInTurnAsync(host, ct), slot, CardSource.OfSlot(key, slot), _services.Jobs, () => _slots[slot] ?? NotRead))];
        _oplCards = [.. CardList.OplCardsOf(cards, OpenChanges(cards.ConsoleKey), _oplCards)];
        if (_services.InstalledGames() is { } games)
        {
            _games = games;
        }

        Rebuild();
        StartContents(cards);
    }

    /// <summary>Installed Games read the PS2's games: they name OPL's cards from now on, and the list is sorted again.</summary>
    public void InstalledGamesRead()
    {
        if (_services.InstalledGames() is { } games)
        {
            _games = games;
            Rebuild();
        }
    }

    private static Task<LoadoutBayClient> Connect(string host, CancellationToken ct) => LoadoutBayClient.ConnectAsync(host, BayWire.Port, ct);

    // The changes to this PS2's cards that didn't finish, whose records list OPL's card a cut write left deleted (C15-3), so
    // its way out (Task 17) can be offered there; none when the records can't be read, which is logged.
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
        var work = new CardContentsWork(_vmc, oplCards, rows, ReadGames: _services.InstalledGames() is null && oplCards.Count > 0);
        var host = _host!;
        var reader = new CardContentsReader(_services.Turn, ct => Connect(host, ct), _services.Icons, work);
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
            _services.Log.Add("Loadout couldn't read what the PS2's cards hold: " + ex.Message + " Connect again reads them again.");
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
                _games = games.Games;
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
