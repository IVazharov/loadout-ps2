using Loadout.Bay;
using Loadout.Library;

namespace Loadout.Cards;

/// <summary>What the Memory cards tab's background read found: one card's contents, the installed games, or a save's icon.</summary>
public abstract record CardContentsFound;

/// <summary>OPL's game card <paramref name="Name"/> on the PS2's hard disk, as listed from its superblock, FAT and folders.</summary>
public sealed record OplCardFound(string Name, CardRead Read) : CardContentsFound;

/// <summary>The PS2's installed games, with the card each one's OPL settings name, which name OPL's cards.</summary>
public sealed record GamesFound(IReadOnlyList<CardGame> Games) : CardContentsFound
{
    /// <summary>The titles of those whose OPL settings couldn't be read, so whose cards aren't known (<see cref="CardGames.Unread"/>).</summary>
    public IReadOnlyList<string> Unread { get; init; } = [];

    /// <summary>The games as this read found them, each with its cards, by which Installed Games' rows follow it (<see cref="CardGames.Followed"/>).</summary>
    public IReadOnlyList<InstalledGameRow> Rows { get; init; } = [];
}

/// <summary>A save's list icon, drawn as a still of <see cref="CardContentsReader.IconSize"/> pixels, on the card <paramref name="CardKey"/> (<see cref="CardList"/>'s key).</summary>
public sealed record IconFound(string CardKey, string Folder, byte[] Still) : CardContentsFound;

/// <summary>
/// A save on the card <paramref name="CardKey"/> whose list icon can't be had: none, a file that isn't an icon, or one Loadout
/// Bay can't read or name. The list shows no icon for it, as for a save without one.
/// </summary>
public sealed record NoIconFound(string CardKey, string Folder) : CardContentsFound;

/// <summary>
/// What the background read reads after the page's read: OPL's cards in <paramref name="VmcFolder"/> by name, in this order
/// but the shown one first; the memory cards' saves as the page's read listed them (memory card 1's, then 2's), for their
/// icons; and whether the installed games are read (<see cref="ReadsGames"/>).
/// </summary>
public sealed record CardContentsWork(string? VmcFolder, IReadOnlyList<string> OplCards, IReadOnlyList<IReadOnlyList<SaveRow>> MemoryCards, bool ReadGames)
{
    /// <summary>
    /// Whether the installed games are read, with the cards their OPL settings name: only for <paramref name="oplCards"/> cards of
    /// OPL's to tell by them, at a Connect of the page (<paramref name="connect"/>) always, as OPL may have changed the settings
    /// since Installed Games read them, and after a job only while Installed Games hasn't them (<paramref name="known"/>).
    /// </summary>
    public static bool ReadsGames(int oplCards, bool connect, bool known) => oplCards > 0 && (connect || !known);
}

/// <summary>
/// The Memory cards tab's background read of the PS2's cards, once the page's read is shown and without
/// blocking anything: the shown OPL card's contents first (<see cref="Ps2CardReader.ReadOplCardAsync"/>), then the installed
/// games when asked (<see cref="BayMemoryCards.ReadStatusAsync"/>, which name OPL's cards and order them), then the other OPL
/// cards, then each save's list icon, memory card 1's, 2's, then OPL's cards' (<see cref="Ps2CardReader.ReadIconAsync(LoadoutBayClient, int, SaveRow, int, IconCache, CancellationToken)"/>),
/// kept on this PC so a kept one isn't asked for again, and looked up there off the caller's thread, one at a time.
/// <para>
/// It reads in Loadout Bay's background turn (<see cref="BayTurn.TakeInBackgroundAsync"/>, as <see cref="BayUse.CardContents"/>),
/// which gives way to anything else that asks for it, a card job's write included: <see cref="BayBackgroundTurn.Wanted"/> is
/// only polled, between two requests (each card's listing, the games, each icon), never a callback. Once it is wanted, the
/// read stops there, disposes its connection and then the turn, and goes on by itself on a new connection once the turn is
/// free again, the cards and icons already told not read again. Its awaits keep the caller's context, so in the App each find
/// comes on the UI thread. A lost connection fails it (its <see cref="LoadoutBayException"/>), as does a Loadout Bay too old
/// for the cards; stopping it throws <see cref="OperationCanceledException"/>.
/// </para>
/// </summary>
public sealed class CardContentsReader
{
    /// <summary>The save list's icons are drawn this many pixels wide and high.</summary>
    public const int IconSize = 40;

    private readonly BayTurn _turn;
    private readonly Func<CancellationToken, Task<LoadoutBayClient>> _connect;
    private readonly IconCache _icons;
    private readonly string? _vmc;

    // What is left to read, which Prefer reorders from another thread.
    private readonly Lock _gate = new();
    private readonly List<string> _oplCards;
    private readonly Queue<(string CardKey, int? Slot, string? OplCard, SaveRow Row)> _iconsLeft = new();
    private string? _preferred;
    private bool _gamesLeft;
    private bool _firstCardRead;

    /// <param name="turn">Loadout Bay's one turn.</param>
    /// <param name="connect">Opens a new connection to the PS2 the page read.</param>
    /// <param name="icons">Where drawn icons are kept on this PC.</param>
    /// <param name="work">What to read.</param>
    public CardContentsReader(BayTurn turn, Func<CancellationToken, Task<LoadoutBayClient>> connect, IconCache icons, CardContentsWork work)
    {
        _turn = turn ?? throw new ArgumentNullException(nameof(turn));
        _connect = connect ?? throw new ArgumentNullException(nameof(connect));
        _icons = icons ?? throw new ArgumentNullException(nameof(icons));
        ArgumentNullException.ThrowIfNull(work);
        _vmc = work.VmcFolder;
        _oplCards = _vmc is null ? [] : [.. work.OplCards];
        _gamesLeft = work.ReadGames;
        for (var slot = 0; slot < work.MemoryCards.Count && slot < 2; slot++)
        {
            foreach (var row in work.MemoryCards[slot])
            {
                _iconsLeft.Enqueue((CardList.SlotKey(slot), slot, null, row));
            }
        }
    }

    private enum Step
    {
        None,
        OplCard,
        Games,
        Icon,
    }

    /// <summary>The OPL card shown now, read before the others while it waits; null for none.</summary>
    public void Prefer(string? oplCard)
    {
        lock (_gate)
        {
            _preferred = oplCard;
        }
    }

    /// <summary>
    /// Reads everything, in Loadout Bay's background turn, giving each find to <paramref name="found"/> as it comes; ends once
    /// all is read. With nothing to read it takes no turn.
    /// </summary>
    public async Task RunAsync(Action<CardContentsFound> found, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(found);
        while (Next().Step != Step.None)
        {
            using var turn = await _turn.TakeInBackgroundAsync(BayUse.CardContents, stop).ConfigureAwait(true);
            using var bay = await _connect(stop).ConfigureAwait(true);
            while (!turn.Wanted.IsCancellationRequested)
            {
                stop.ThrowIfCancellationRequested();
                if (!await ReadOneAsync(bay, found, stop).ConfigureAwait(true))
                {
                    return;
                }
            }
        }
    }

    // One request's read and its find; false when nothing is left.
    private async Task<bool> ReadOneAsync(LoadoutBayClient bay, Action<CardContentsFound> found, CancellationToken stop)
    {
        var (step, card) = Next();
        switch (step)
        {
            case Step.OplCard:
                var read = await Ps2CardReader.ReadOplCardAsync(bay, _vmc!, card!, stop).ConfigureAwait(true);
                lock (_gate)
                {
                    _oplCards.Remove(card!);
                    _firstCardRead = true;
                    foreach (var row in read.Saves)
                    {
                        _iconsLeft.Enqueue((CardList.OplKey(card!), null, card, row));
                    }
                }

                found(new OplCardFound(card!, read));
                return true;
            case Step.Games:
                var rows = await GamesAsync(bay, stop).ConfigureAwait(true);
                lock (_gate)
                {
                    _gamesLeft = false;
                }

                var games = CardGames.Of(rows);
                found(new GamesFound(games.Games) { Unread = games.Unread, Rows = rows });
                return true;
            case Step.Icon:
                (string CardKey, int? Slot, string? OplCard, SaveRow Row) icon;
                lock (_gate)
                {
                    icon = _iconsLeft.Dequeue();
                }

                // On the thread pool, as an icon kept on this PC is read from its file before any request: kept icons never
                // run one after the other on the caller's thread, which gets its turn back between two.
                var still = await Task.Run(
                    () => icon.Slot is { } slot
                        ? Ps2CardReader.ReadIconAsync(bay, slot, icon.Row, IconSize, _icons, stop)
                        : Ps2CardReader.ReadIconAsync(bay, _vmc!, icon.OplCard!, icon.Row, IconSize, _icons, stop),
                    stop).ConfigureAwait(true);
                found(still is null ? new NoIconFound(icon.CardKey, icon.Row.Folder) : new IconFound(icon.CardKey, icon.Row.Folder, still));

                return true;
            default:
                return false;
        }
    }

    // What comes next: the first OPL card (the one shown, else the first left), the games, the other cards, then the icons.
    private (Step Step, string? Card) Next()
    {
        lock (_gate)
        {
            var card = _preferred is { } shown && _oplCards.Contains(shown) ? shown : _oplCards.FirstOrDefault();
            return card is not null && (!_gamesLeft || !_firstCardRead) ? (Step.OplCard, (string?)card)
                : _gamesLeft ? (Step.Games, null)
                : _iconsLeft.Count > 0 ? (Step.Icon, null)
                : (Step.None, null);
        }
    }

    // The installed games, each with the cards its OPL settings name (none for a game they don't name, and no game at all without
    // a hard disk), and those whose settings couldn't be read.
    private static async Task<IReadOnlyList<InstalledGameRow>> GamesAsync(LoadoutBayClient bay, CancellationToken stop) =>
        bay.Hello.HasHardDisk ? await BayMemoryCards.ReadGameRowsAsync(bay, stop).ConfigureAwait(true) : [];
}
