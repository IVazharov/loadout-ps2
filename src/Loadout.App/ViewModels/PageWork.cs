namespace Loadout.App;

/// <summary>
/// What a page's work with the PS2 is, which it has to say as it begins: closing Loadout asks about a change by its name, and stops a
/// read unasked.
/// </summary>
/// <param name="Change">What changes on the PS2, by name; null for a read.</param>
internal readonly record struct PageWork(string? Change)
{
    /// <summary>It only reads the PS2, or searches for it.</summary>
    public static PageWork Reads => new((string?)null);

    /// <summary>It changes this on the PS2, now or before it ends.</summary>
    public static PageWork Changes(string what) => new(what);

    /// <summary>It takes this from the PS2, a copy made first.</summary>
    public static PageWork Removes(string what) => new(what) { IsRemoval = true };

    /// <summary>True where <see cref="Change"/> goes from the PS2, which leaves nothing half new and half old.</summary>
    public bool IsRemoval { get; private init; }
}
