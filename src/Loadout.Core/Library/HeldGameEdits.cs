using Loadout.Bay;

namespace Loadout.Library;

/// <summary>
/// The changes in Installed Games' editor that weren't saved, held over a new read of the list, as a refused Save asks for one:
/// the PS2 the game's list was read from, the game's partition, and each value the user changed (null for one they didn't).
/// </summary>
public sealed record HeldGameEdits(ListedPs2? Ps2, string PartitionName, string? Title, byte? DiscType, byte? CompatibilityModes, int? Dma)
{
    /// <summary>These changes over <paramref name="game"/> as a list shows it now, without a title or disc type it has already; null when none is left.</summary>
    public HeldGameEdits? Over(InstalledGameRow game)
    {
        ArgumentNullException.ThrowIfNull(game);
        var left = this with { Title = Title == game.Title ? null : Title, DiscType = DiscType == game.DiscType ? null : DiscType };
        return left is { Title: null, DiscType: null, CompatibilityModes: null, Dma: null } ? null : left;
    }

    /// <summary>These changes with the modes and transfer mode of <paramref name="older"/>, held before of the same game, where these have none, as when its settings couldn't be read since.</summary>
    public HeldGameEdits With(HeldGameEdits? older) =>
        older is not null && older.PartitionName == PartitionName && IsOf(older.Ps2)
            ? this with { CompatibilityModes = CompatibilityModes ?? older.CompatibilityModes, Dma = Dma ?? older.Dma }
            : this;

    /// <summary>
    /// The game these changes are of in a list just read from <paramref name="ps2"/>, for the editor to show them again; null when
    /// the list is another PS2's, whose game of that name is another, or no longer has the game. Without both keys the address
    /// tells, as showing them writes nothing: the user's next Save does.
    /// </summary>
    public InstalledGameRow? In(ListedPs2 ps2, IEnumerable<InstalledGameRow> games)
    {
        ArgumentNullException.ThrowIfNull(ps2);
        ArgumentNullException.ThrowIfNull(games);
        return IsOf(ps2) ? games.FirstOrDefault(game => game.PartitionName == PartitionName) : null;
    }

    private bool IsOf(ListedPs2? ps2) => Same(Ps2, ps2);

    internal static bool Same(ListedPs2? held, ListedPs2? ps2) =>
        held is null || ps2 is null
        || (string.IsNullOrEmpty(held.ConsoleKey) || string.IsNullOrEmpty(ps2.ConsoleKey)
            ? string.Equals(held.Host.Trim(), ps2.Host.Trim(), StringComparison.OrdinalIgnoreCase)
            : held.Other(ps2) is null);
}

/// <summary>
/// The same for several games selected together: a change of their OPL settings that wasn't saved, or not for all of them, as when the PS2 stopped
/// answering in the middle, held over the Connect after it.
/// </summary>
public sealed record HeldSettingsChange(ListedPs2? Ps2, IReadOnlyList<string> PartitionNames, SettingsChange Change)
{
    /// <summary>These games in a list just read from <paramref name="ps2"/>, without those no longer there; null when the list is another PS2's.</summary>
    public IReadOnlyList<InstalledGameRow>? In(ListedPs2? ps2, IEnumerable<InstalledGameRow> games)
    {
        ArgumentNullException.ThrowIfNull(games);
        return HeldGameEdits.Same(Ps2, ps2) ? [.. games.Where(game => PartitionNames.Contains(game.PartitionName, StringComparer.Ordinal))] : null;
    }
}
