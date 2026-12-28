using Loadout.Bay;

namespace Loadout.Files;

/// <summary>
/// What tells the USB stick a folder was read from: its serial number and its size in bytes, which a folder's listing gives
/// without a count (<see cref="BayBrowse.Stick"/>). Nothing (<see cref="None"/>) for a memory card or a partition: Loadout Bay
/// tells a card's swap itself, while it runs. The copies and records on this PC keep it (<see cref="FileCopy.Mark"/>,
/// <see cref="FilesRecord.Mark"/>).
/// </summary>
public sealed record PlaceMark(uint Serial, long Total)
{
    /// <summary>The mark of a place that isn't the stick.</summary>
    public static PlaceMark None { get; } = new(0, 0);

    /// <summary>The mark of the stick <paramref name="stick"/>, or <see cref="None"/>.</summary>
    public static PlaceMark Of(BayStickMark? stick) => stick is null ? None : new(stick.Serial, (long)stick.Clusters * stick.ClusterBytes);
}

/// <summary>
/// A folder as <see cref="FilesReader.ReadFolderAsync"/> read it: its place, its path from the place's top folder
/// (<see cref="Place.PathOf"/>), what is in it, and the stick it was read from.
/// </summary>
public sealed record FolderRead(Place Place, string Inner, BayBrowse Browse, PlaceMark Mark)
{
    /// <summary>True when the folder asked for isn't on the PS2 any more, and this is the nearest one above it that is (F12).</summary>
    public bool Moved { get; init; }

    /// <summary>True when another stick was put in while the folder was read, and this is the folder read again from it (F8).</summary>
    public bool Swapped { get; init; }
}

/// <summary>Whether what a person saw in a folder is still what is there, before a change goes by it.</summary>
public static class FolderStale
{
    /// <summary>
    /// The first of <paramref name="names"/> (names in the folder, as <see cref="BayBrowseEntry.Name"/> has them) that is gone
    /// since <paramref name="was"/>, is there now though it wasn't, or is of another kind, size or date; null when none is. For
    /// another stick, or another folder than the one asked for, the place's words: nothing in it is what was seen.
    /// </summary>
    public static string? Find(FolderRead was, FolderRead now, IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(was);
        ArgumentNullException.ThrowIfNull(now);
        ArgumentNullException.ThrowIfNull(names);

        // The stick's FAT finds a name in any case, so BOOT.ELF put there by a PC is what boot.elf would replace.
        var compare = FileNames.Same(was.Place);
        if (was.Place != now.Place || was.Mark != now.Mark || !compare.Equals(BayWire.UnescapeName(was.Inner), BayWire.UnescapeName(now.Inner)))
        {
            return was.Place.InWords;
        }

        var (before, after) = (ByName(was, compare), ByName(now, compare));
        return names.FirstOrDefault(name => !Same(before.GetValueOrDefault(name), after.GetValueOrDefault(name)));
    }

    /// <summary>
    /// Whether a folder lists as it did, all of it: that is all there is to tell one memory card from another by, as a card has no mark.
    /// </summary>
    internal static bool Same(FolderRead was, FolderRead now) =>
        was.Browse.LeftOut == now.Browse.LeftOut && Find(was, now, was.Browse.Entries.Concat(now.Browse.Entries).Select(entry => entry.Name)) is null;

    /// <summary>The same for all but <paramref name="names"/>, which Loadout changed itself since: another card has others in some other way too.</summary>
    internal static bool SameBut(FolderRead was, FolderRead now, IReadOnlyCollection<string> names)
    {
        var compare = FileNames.Same(was.Place);
        return was.Browse.LeftOut == now.Browse.LeftOut
            && Find(was, now, was.Browse.Entries.Concat(now.Browse.Entries).Select(entry => entry.Name).Where(name => !names.Contains(name, compare))) is null;
    }

    private static Dictionary<string, BayBrowseEntry> ByName(FolderRead folder, IEqualityComparer<string> compare)
    {
        var entries = new Dictionary<string, BayBrowseEntry>(compare);
        foreach (var entry in folder.Browse.Entries)
        {
            entries.TryAdd(entry.Name, entry);
        }

        return entries;
    }

    private static bool Same(BayBrowseEntry? was, BayBrowseEntry? now) =>
        was is null || now is null ? was is null && now is null
        : (was.Name, was.IsFolder, was.Size, was.Modified) == (now.Name, now.IsFolder, now.Size, now.Modified);
}
