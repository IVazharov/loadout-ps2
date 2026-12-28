namespace Loadout.Files;

/// <summary>What can be dragged from this PC over the Files tab.</summary>
[Flags]
public enum PcDrag
{
    /// <summary>Something else than files and folders.</summary>
    Other = 0,
    Files = 1,
    Folders = 2,

    /// <summary>Files that are on none of this PC's drives: in a zip File Explorer shows, on a phone, in a mail.</summary>
    Elsewhere = 4,

    /// <summary>Nothing but shortcuts.</summary>
    Shortcuts = 8,

    /// <summary>A whole drive.</summary>
    Drive = 16,
}

/// <summary>Where a drop goes: a folder of a place on the PS2, by its path there (<see cref="Place.PathOf"/>).</summary>
public sealed record DropInto(Place Place, string Inner);

/// <summary>What is dragged, by what Windows tells of it.</summary>
public static class PcDrop
{
    // Of a drag of thousands of files, how many are looked at on their drive, which may be a slow network's: the pointer waits for it.
    private const int LookedAt = 20;

    /// <summary>
    /// The kind of what is dragged: <paramref name="paths"/> are the files and folders on this PC, null for none, and
    /// <paramref name="contents"/> tells whether files come as contents alone, without a path. A drag of files and folders among which are
    /// shortcuts or a drive is one of files and folders: the copy's question names what isn't copied (<see cref="PcItems.Walk"/>).
    /// </summary>
    public static PcDrag Of(IReadOnlyList<string>? paths, bool contents)
    {
        if (paths is not { Count: > 0 })
        {
            return contents ? PcDrag.Elsewhere : PcDrag.Other;
        }

        var kinds = PcDrag.Other;
        foreach (var (at, path) in paths.Index())
        {
            // After those the names alone tell, and only where nothing to copy was among them.
            if (at >= LookedAt && (kinds & (PcDrag.Files | PcDrag.Folders)) != PcDrag.Other)
            {
                break;
            }

            kinds |= IsDrive(path) ? PcDrag.Drive : at < LookedAt && Directory.Exists(path) ? PcDrag.Folders : IsShortcut(path) ? PcDrag.Shortcuts : PcDrag.Files;
            if (kinds.HasFlag(PcDrag.Files | PcDrag.Folders))
            {
                break;
            }
        }

        return (kinds & (PcDrag.Files | PcDrag.Folders)) is var copied and not PcDrag.Other ? copied : kinds.HasFlag(PcDrag.Drive) ? PcDrag.Drive : kinds;
    }

    /// <summary>A file that only opens another one, or a page on the web: nothing on the PS2 can follow it.</summary>
    internal static bool IsShortcut(string path) =>
        path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".url", StringComparison.OrdinalIgnoreCase);

    private static bool IsDrive(string path) => string.Equals(Path.GetPathRoot(path), path, StringComparison.OrdinalIgnoreCase);
}
