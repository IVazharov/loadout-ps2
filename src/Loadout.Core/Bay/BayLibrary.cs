using Loadout.Core;
using Loadout.Library;

namespace Loadout.Bay;

/// <summary>
/// What one Connect read from Loadout Bay: its greeting, the hard disk's space, and the games as Installed Games rows,
/// each with its memory card. <see cref="MemoryCardError"/> says why the cards were not read, when they weren't:
/// the list is whole without them.
/// </summary>
public sealed record BayLibrary(BayHello Hello, BayFreeSpace Space, IReadOnlyList<InstalledGameRow> Games, string? MemoryCardError = null)
{
    /// <summary>
    /// Where new partitions must end on the hard disk, when it was asked for (<c>readLimit</c>) and Loadout Bay could say;
    /// else null, as for a limit past the disk's end (<see cref="BayDiskLimit.OnDisk"/>). <see cref="Space"/> counts only
    /// the room within it.
    /// </summary>
    public BayDiskLimit? Limit { get; init; }

    /// <summary>
    /// True when Loadout Bay told where new partitions must end, a limit or none; false when it wasn't asked or couldn't
    /// say (one before 0.12.0-dev.62), so <see cref="Limit"/> being null tells nothing.
    /// </summary>
    public bool LimitTold { get; init; }

    /// <summary>
    /// Connects, reads the hard disk's space, every game and its memory card, and closes the connection again.
    /// Loadout Bay serves one connection at a time, so holding this one open would keep the speed test waiting.
    /// <paramref name="connected"/> hears when the connection is up and the slow part, reading the games, begins.
    /// With <paramref name="readLimit"/>, it also asks where new partitions must end (<see cref="Limit"/>), which reads
    /// how the console starts, so it is asked once in a while, not at every read.
    /// </summary>
    public static async Task<BayLibrary> ReadAsync(
        string host,
        int port = BayWire.Port,
        IProgress<BayHello>? connected = null,
        bool readLimit = false,
        CancellationToken cancellationToken = default)
    {
        using var bay = await LoadoutBayClient.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
        if (!bay.Hello.HasHardDisk)
        {
            throw new LoadoutBayException(BayWire.DescribeStatus(BayWire.StatusNoDevice), BayWire.StatusNoDevice);
        }

        connected?.Report(bay.Hello);
        var space = await bay.GetFreeSpaceAsync(cancellationToken).ConfigureAwait(false);
        var games = await bay.ListGamesAsync(cancellationToken).ConfigureAwait(false);
        var library = await WithMemoryCardsAsync(bay, space, games, cancellationToken).ConfigureAwait(false);
        if (!readLimit)
        {
            return library;
        }

        var info = await ConsoleInfoAsync(bay, cancellationToken).ConfigureAwait(false);
        return library with { Limit = BayDiskLimit.OnDisk(info?.Limit, space), LimitTold = info?.LimitTold ?? false };
    }

    /// <summary>
    /// How the console starts, from CONSOLE_INFO, with where new partitions must end; null when this Loadout Bay can't
    /// say (one before 0.12.0, or one busy installing).
    /// </summary>
    internal static async Task<BayConsoleInfo?> ConsoleInfoAsync(LoadoutBayClient bay, CancellationToken cancellationToken)
    {
        try
        {
            return await bay.GetConsoleInfoAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (ex.Status != 0)
        {
            return null;
        }
    }

    /// <summary>
    /// The library of these games, each with the memory card OPL's settings give it, read over this connection: after
    /// Connect and after installs alike. When the cards can't be read, the games come without them and
    /// <see cref="MemoryCardError"/> says why.
    /// </summary>
    internal static async Task<BayLibrary> WithMemoryCardsAsync(
        LoadoutBayClient bay,
        BayFreeSpace space,
        IEnumerable<BayGame> games,
        CancellationToken cancellationToken)
    {
        var rows = games.Select(game => game.ToInstalledGameRow()).ToList();
        try
        {
            var cards = await BayMemoryCards.ReadStatusAsync(bay, rows, cancellationToken).ConfigureAwait(false);
            rows = rows
                .Select(row => !row.Incomplete && DiscId.TryParse(row.DiscId, out var id) && cards.TryGetValue(id.Canonical, out var card)
                    ? row with { MemoryCard = card }
                    : row)
                .ToList();
        }
        catch (LoadoutBayException ex)
        {
            return new BayLibrary(bay.Hello, space, rows, ex.Message);
        }

        return new BayLibrary(bay.Hello, space, rows);
    }
}
