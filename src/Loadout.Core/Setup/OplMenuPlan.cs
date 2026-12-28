namespace Loadout.Setup;

/// <summary>
/// What becomes of the start-up menus when OPL goes to another partition: those whose items are pointed at the new one, and what
/// stays as it is, which goes on starting the programs in the partition OPL leaves.
/// </summary>
public sealed record OplMenuPlan(IReadOnlyList<OplMenuChange> Changes, IReadOnlyList<OplMenuStays> Stays)
{
    /// <summary>No menu starts anything from the partition OPL leaves.</summary>
    public static OplMenuPlan None { get; } = new([], []);

    /// <summary>
    /// What starts a file from the partition OPL leaves that the one it goes to doesn't have, so that it stays as it is. None for a move,
    /// which takes every file along; an item whose file is in neither is among them too.
    /// </summary>
    public IReadOnlyList<OplMenuNotThere> NotThere { get; init; } = [];
}

/// <summary>The items and buttons of a menu that start a file the partition OPL goes to doesn't have, by name.</summary>
public sealed record OplMenuNotThere(StartupMenu Menu, IReadOnlyList<string> Items);

/// <summary>
/// A menu that is changed: every file of it with its new content, by path, and the names of the items that are, in the menu's
/// order; a button is named by what it starts, with the button after it.
/// </summary>
public sealed record OplMenuChange(StartupMenu Menu, IReadOnlyDictionary<string, byte[]?> Files, IReadOnlyList<string> Items)
{
    /// <summary>
    /// What tells <see cref="Items"/> in a later read of the menu, where a button's name may be another, as it is made of what it starts.
    /// </summary>
    internal IReadOnlyList<string> Keys { get; init; } = [];

    /// <summary>Of those that start a file from a partition OPL left by their first path, that partition, and whether it is a button.</summary>
    internal IReadOnlyList<(string Partition, bool Button)> Firsts { get; init; } = [];
}

/// <summary>
/// A menu, or items of one, that stays as it is: what of it names the partition OPL leaves, in words (empty where a start-up file
/// couldn't be read), and why it stays, in whole sentences. Null for a menu Loadout has no name for.
/// </summary>
public sealed record OplMenuStays(StartupMenu? Menu, string Items, string Why)
{
    /// <summary>
    /// Whether <see cref="Items"/> are known to start from the partition OPL leaves, and so go on working: items without a free place, in a
    /// menu Loadout reads whole. False for one it can't change or can't read every line of, where <see cref="Why"/> says all there is.
    /// </summary>
    public bool StartsFromOld { get; init; }

    /// <summary>For a start-up file that is no menu, OSDMenu's MBR's, which Loadout never changes: its path. Null for a menu.</summary>
    internal string? File { get; init; }
}
