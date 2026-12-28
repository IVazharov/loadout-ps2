using Loadout.Bay;
using Loadout.Cards;

namespace Loadout.Files;

/// <summary>
/// Which files are OPL's memory cards (<see cref="Holds"/>), and which may be a memory card or a save at all (<see cref="MayBeSaves"/>): these are never
/// deleted or replaced without a copy on this PC first.
/// </summary>
public static class SavesRule
{
    /// <summary>
    /// True when what is at <paramref name="inner"/> (a path in the place, in the wire form) is OPL's <c>VMC</c> folder, a
    /// <c>.bin</c> in one, or a folder that holds one by <paramref name="inside"/>, its listing where it is a folder and that is
    /// known. OPL keeps the folder at the top of its partition or of the USB stick, or in an <c>OPL</c> folder; a <c>.bin</c> in a
    /// folder of that name anywhere counts, as another OPL may keep one there. False on a memory card, whose saves aren't
    /// deleted by the Files tab at all.
    /// </summary>
    public static bool Holds(Place place, string inner, IReadOnlyList<BayBrowseEntry>? inside)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(inner);
        return place.Slot is null
            && (IsSaves(inner, isFolder: inside is not null) || inside?.Any(entry => IsSaves(inner.Length == 0 ? entry.Wire : inner + "/" + entry.Wire, entry.IsFolder)) == true);
    }

    /// <summary>
    /// True when what is at <paramref name="inner"/> is or is in a folder <c>VMC</c>, wherever that is: a name its listing leaves
    /// out may then be a memory card's. <paramref name="isFolder"/> tells whether it is a folder itself.
    /// </summary>
    internal static bool MayHide(Place place, string inner, bool isFolder)
    {
        var names = inner.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return place.Slot is null && (isFolder ? names : names.SkipLast(1)).Any(IsVmc);
    }

    // The longest file a save can have: the largest memory card's 64 MB.
    private const long MostOfASave = 64L << 20;

    /// <summary>
    /// What saves and memory cards are kept as on a stick or disk: cards of an emulator, of POPS, of a PS3 and of card adapters, exported saves, and
    /// the saves of other consoles' emulators.
    /// </summary>
    internal static IReadOnlyList<string> SaveFiles { get; } =
    [
        ".ps2", ".vmc", ".mcd", ".mc2", ".mcr", ".vme", ".vm1", ".vm2", ".vmp", ".gme",
        ".psu", ".max", ".cbs", ".xps", ".sps", ".psv", ".npo", ".mcs",
        ".srm", ".sav",
    ];

    /// <summary>
    /// True when the file at <paramref name="inner"/> is or may be a memory card or a save: by its name, also as the older version or the unfinished
    /// copy of one (<c>Mcd001.ps2.bak</c>, <c>ff.psu.part</c>); anywhere below a folder <c>VMC</c>; a <c>.bin</c> of exactly a card's
    /// <paramref name="size"/>, as OPL's cards are, in whatever folder they were put; or beside the <c>icon.sys</c> every save of the
    /// PS2's has, as a card's folder copied to a stick or disk does (<paramref name="saveFolders"/>, from <see cref="SaveFolders"/>), and no longer
    /// than a card. On a memory card that last one doesn't count: the Files tab deletes no save there, and an app's folder has an icon too.
    /// Nothing tells how long the whole of an unfinished <c>.bin</c> was, so one no longer than a card counts.
    /// </summary>
    internal static bool MayBeSaves(Place place, string inner, long size, IReadOnlySet<string> saveFolders) =>
        IsSaveItself(place, inner, size) || IsBesideAnIcon(place, inner, size, saveFolders);

    /// <summary>
    /// Whether a file counts as a memory card only because it is a <c>.bin</c> as long as one: under a name without that ending it wouldn't, which is the way out
    /// for one that is none.
    /// </summary>
    internal static bool CountsByLength(Place place, string inner, long size, IReadOnlySet<string> saveFolders) => CardImage.IsCardLength(size)
        && IsSaveItself(place, inner, size) && !IsSaveItself(place, inner, 0) && !IsBesideAnIcon(place, inner, size, saveFolders);

    private static bool IsBesideAnIcon(Place place, string inner, long size, IReadOnlySet<string> saveFolders) =>
        place.Slot is null && size <= MostOfASave && saveFolders.Contains(Above(inner));

    /// <summary>The folders of <paramref name="files"/>, paths in a place, that have an <c>icon.sys</c> among them, for <see cref="MayBeSaves"/>.</summary>
    internal static IReadOnlySet<string> SaveFolders(IEnumerable<string> files) => files
        .Where(file => file[(file.LastIndexOf('/') + 1)..].Equals("icon.sys", StringComparison.OrdinalIgnoreCase)).Select(Above).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether a folder with <paramref name="inside"/> in it is or holds OPL's memory cards, or a file that may be a memory card or a save.</summary>
    internal static bool MayHold(Place place, string inner, IReadOnlyList<BayBrowseEntry> inside)
    {
        var files = inside.Where(entry => !entry.IsFolder).Select(entry => (Inner: inner.Length == 0 ? entry.Wire : inner + "/" + entry.Wire, entry.Size)).ToList();
        var saveFolders = SaveFolders(files.Select(file => file.Inner));
        return Holds(place, inner, inside) || files.Exists(file => MayBeSaves(place, file.Inner, file.Size, saveFolders));
    }

    /// <summary>
    /// What a question names of a file <see cref="MayBeSaves"/> counts: its own path, or its folder's where only the <c>icon.sys</c> there tells,
    /// unless that is <paramref name="shown"/>, the folder the question is asked in.
    /// </summary>
    internal static string NamedBy(Place place, string inner, long size, string shown) => IsSaveItself(place, inner, size) || Above(inner) == shown ? inner : Above(inner);

    private static bool IsSaveItself(Place place, string inner, long size)
    {
        if (MayHide(place, inner, isFolder: false))
        {
            return true;
        }

        var unfinished = false;
        while (inner.EndsWith(".bak", StringComparison.OrdinalIgnoreCase) || inner.EndsWith(".part", StringComparison.OrdinalIgnoreCase))
        {
            unfinished |= inner.EndsWith(".part", StringComparison.OrdinalIgnoreCase);
            inner = inner[..inner.LastIndexOf('.')];
        }

        return SaveFiles.Any(ending => inner.EndsWith(ending, StringComparison.OrdinalIgnoreCase))
            || (inner.EndsWith(".bin", StringComparison.OrdinalIgnoreCase) && (CardImage.IsCardLength(size) || (unfinished && size <= CardImage.MostFileBytes)));
    }

    private static string Above(string inner) => inner[..Math.Max(inner.LastIndexOf('/'), 0)];

    private static bool IsVmc(string name) => name.Equals("VMC", StringComparison.OrdinalIgnoreCase);

    private static bool IsSaves(string inner, bool isFolder)
    {
        var names = inner.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return isFolder ? names is [var top] && IsVmc(top) || (names is [var opl, var under] && opl.Equals("OPL", StringComparison.OrdinalIgnoreCase) && IsVmc(under))
            : names.Length > 1 && names[^1].EndsWith(".bin", StringComparison.OrdinalIgnoreCase) && names[..^1].Any(IsVmc);
    }
}
