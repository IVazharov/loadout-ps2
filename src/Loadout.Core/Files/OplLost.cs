using Loadout.Bay;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>
/// While OPL's setting is lost nobody can tell which partition has OPL's files, the newest saves among them: until OPL's partition is chosen
/// (<see cref="OplChoices"/>), its folders are deleted and renamed in none, and no partition that has one is removed. Copying goes on.
/// </summary>
internal static class OplLost
{
    // At the top of the partition OPL uses: its apps, artwork, settings of games and memory cards.
    private static readonly string[] Folders = ["APPS", "ART", "CFG", "VMC"];

    /// <summary>Whether OPL's setting is lost.</summary>
    public static bool Is(SetupSnapshot setup) => setup.Info.OplSetting == OplSetting.Lost;

    /// <summary>Whether a folder of this name at the top of a partition is OPL's.</summary>
    public static bool IsOpls(BayBrowseEntry entry) => entry.IsFolder && Folders.Contains(entry.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Why none of <paramref name="items"/> in the folder at <paramref name="inner"/> of a place is deleted or renamed; null where they may be.</summary>
    public static string? Off(Place place, string inner, IEnumerable<BayBrowseEntry> items, SetupSnapshot setup) =>
        Is(setup) && place.Kind == PlaceKind.Partition && inner.Length == 0 && items.Any(IsOpls) ? FilesTexts.OplChooseFirst : null;

    /// <summary>Why a partition stays, by what is at its top as the places were read; null where that keeps it not.</summary>
    public static string? Off(Place? place, PlacesRead? places, SetupSnapshot setup) => Is(setup) && Holds(place, places) ? FilesTexts.OplChooseFirst : null;

    /// <summary>Whether a partition has one of OPL's folders, which the places tell of only while OPL's setting is lost.</summary>
    public static bool Holds(Place? place, PlacesRead? places) => place is not null && places?.WithOplFolders.Contains(place.Root) == true;
}
