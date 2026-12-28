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

    /// <summary>The address the PS2 answered at.</summary>
    public string Host { get; init; } = string.Empty;

    /// <summary>The PS2's key (<see cref="BayConsoleInfo.ConsoleKey"/>); null when Loadout Bay couldn't say.</summary>
    public string? ConsoleKey { get; init; }

    /// <summary>What the PS2 said of its setup at this read; null for a list that wasn't read from it just now, and where it couldn't say.</summary>
    public BayConsoleInfo? Info { get; init; }

    /// <summary>Why nothing can be changed in OPL's partition, as it isn't known which one that is; null where it can (<see cref="LoadoutBayClient.WhyOplWaitsAsync"/>).</summary>
    public string? OplWaits { get; init; }

    /// <summary>
    /// Where the Loadout Bay that answered was started from; null when it couldn't say. From its place in OPL's Apps tab it is on the hard disk,
    /// so only from elsewhere does the page read more, to offer to put it there (<see cref="Setup.SetupTexts.OffersPutBay"/>).
    /// </summary>
    public Apps.BayPlace? BayRunsFrom { get; init; }

    /// <summary>The PS2 this list was read from, which alone a change made from it goes to.</summary>
    public ListedPs2 Ps2 => ListedPs2.Of(Host, ConsoleKey, OplPartition);

    /// <summary>The partition OPL used at this read; null where the PS2 couldn't say.</summary>
    public string? OplPartition { get; init; }

    /// <summary>
    /// Connects, reads the hard disk's space, every game and its memory card, and closes the connection again.
    /// Loadout Bay serves one connection at a time, so holding this one open would keep the speed test waiting.
    /// <paramref name="connected"/> hears when the connection is up and the slow part, reading the games, begins.
    /// It always asks which PS2 it is (<see cref="ConsoleKey"/>), as a change made from the list goes to that PS2 alone, and with
    /// <paramref name="readLimit"/> it gives where new partitions must end (<see cref="Limit"/>) from the same answer.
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
            throw new LoadoutBayException(BayWire.NoHardDiskForGames, BayWire.StatusNoDevice);
        }

        connected?.Report(bay.Hello);
        BayFreeSpace space;
        IReadOnlyList<BayGame> games;
        try
        {
            space = await bay.GetFreeSpaceAsync(cancellationToken).ConfigureAwait(false);
            games = await bay.ListGamesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex)
        {
            // Whose list it is, so that the page can read it again once it is mended. A connection that was lost says nothing more.
            ex.ListOf = await WhoseAsync(bay, host, cancellationToken).ConfigureAwait(false);
            throw;
        }

        var library = await WithMemoryCardsAsync(bay, space, games, cancellationToken).ConfigureAwait(false);
        library = await library.WithPs2Async(bay, host, cancellationToken).ConfigureAwait(false);
        var info = library.Info;
        return !readLimit ? library : library with { Limit = BayDiskLimit.OnDisk(info?.Limit, space), LimitTold = info?.LimitTold ?? false };
    }

    /// <summary>This list with which PS2 at <paramref name="host"/> it is of and all that the pages go by of that one: for every read that shows games.</summary>
    internal async Task<BayLibrary> WithPs2Async(LoadoutBayClient bay, string host, CancellationToken cancellationToken)
    {
        var info = await ConsoleInfoAsync(bay, cancellationToken).ConfigureAwait(false);
        return this with
        {
            Host = host, ConsoleKey = info?.ConsoleKey, OplPartition = info?.OplPartition, Info = info, BayRunsFrom = info is null ? null : Apps.PsApps.WhereBayRuns(info),
            OplWaits = info is null ? null : await bay.WhyOplWaitsAsync(cancellationToken: cancellationToken).ConfigureAwait(false),
        };
    }

    // The PS2 at the end of a connection; null where that can't be asked any more.
    private static async Task<ListedPs2?> WhoseAsync(LoadoutBayClient bay, string host, CancellationToken cancellationToken)
    {
        try
        {
            return ListedPs2.Of(host, await ConsoleInfoAsync(bay, cancellationToken).ConfigureAwait(false));
        }
        catch (LoadoutBayException)
        {
            return null;
        }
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
    /// The library of these games, each with the memory card, the modes and the transfer OPL's settings give it, read over this connection:
    /// after Connect and after installs alike. When those can't be read, the games come without them and
    /// <see cref="MemoryCardError"/> says why.
    /// </summary>
    internal static async Task<BayLibrary> WithMemoryCardsAsync(
        LoadoutBayClient bay,
        BayFreeSpace space,
        IEnumerable<BayGame> games,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<InstalledGameRow> rows = games.Select(game => game.ToInstalledGameRow()).ToList();
        try
        {
            rows = await BayMemoryCards.WithSettingsAsync(bay, rows, cancellationToken).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex)
        {
            return new BayLibrary(bay.Hello, space, rows, ex.Message);
        }

        return new BayLibrary(bay.Hello, space, rows);
    }
}
