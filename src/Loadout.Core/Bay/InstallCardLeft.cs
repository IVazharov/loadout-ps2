namespace Loadout.Bay;

/// <summary>Why an install gave a game no new memory card.</summary>
public enum InstallCardWhy
{
    /// <summary>Anything but the room: Loadout Bay's failure, or a backup that failed.</summary>
    Other,

    /// <summary>OPL's partition has no room for it.</summary>
    NoRoom,

    /// <summary>OPL's partition has no room for a card of the size chosen, but for one of the smallest.</summary>
    SmallerFits,

    /// <summary>OPL's partition has no room for it, so the game's old card, which it was to replace, stays.</summary>
    OldStays,
}

/// <summary>What memory card a game has after such an install.</summary>
public enum InstallCardHas
{
    /// <summary>None.</summary>
    None,

    /// <summary>Its old one.</summary>
    Old,

    /// <summary>Not known for sure: its old one, which the new one was to replace, may be there still.</summary>
    NotKnown,
}

/// <summary>
/// Why an install gave a game no new memory card, though one was asked for: <paramref name="Row"/>, the sentence the game's row has in
/// its Detail column, and Logs; and what it has instead. The result's line says it by what the games share
/// (<see cref="InstallQueueSummary.Installed"/>).
/// </summary>
public sealed record InstallCardLeft(InstallCardWhy Why, InstallCardHas Has, string Row)
{
    /// <summary>The size chosen, in MB.</summary>
    public int SizeMb { get; init; }

    /// <summary>For want of room, what the result's line says of one such game or of several: the row's sentence without its start; null where only the row can say it.</summary>
    public string? Room { get; init; }

    /// <summary>The same where Loadout can make OPL's partition bigger, which the result then has the link for; null where <see cref="Room"/> says it all.</summary>
    public string? Grows { get; init; }

    /// <summary>True where that names PS2 Setup's Memory cards tab, where cards no game uses can be deleted, which the result's button then opens.</summary>
    public bool OpensCards { get; init; }

    /// <summary>Where the old card's backup is, for one that was deleted, or may be, for a new one that then didn't come; null otherwise.</summary>
    public string? OldGone { get; init; }
}
