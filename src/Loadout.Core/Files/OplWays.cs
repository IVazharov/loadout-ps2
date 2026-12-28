using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>Where a message about OPL's partition being too full may lead to a bigger one.</summary>
public static class OplWays
{
    /// <summary>
    /// Whether the PS2 a page read, whose Loadout Bay is <paramref name="bayVersion"/>, can have a bigger one as far as that read tells: by the very rule of
    /// the Files tab's own control (<see cref="OplMovePlans.Off"/>), so not on a hard disk shared with a PC's partitions, for OPL's files in a folder of
    /// another partition, with an older Loadout Bay, nor while which partition OPL uses isn't known or a change of it isn't done. Null for no read.
    /// </summary>
    public static bool CanGrow(string? bayVersion, BayConsoleInfo? info)
    {
        if (info is null)
        {
            return false;
        }

        // The other pages read no list of the hard disk: OPL's partition is in it, as they read what is there.
        var disk = new BayPartitions(0, 0, 0, info.ApaJail, 0, [], 0, [new BayPartition(info.OplPartition, true, 0, 1, true, false, string.Empty)]);
        var setup = new SetupSnapshot(string.Empty, bayVersion ?? string.Empty, info, [], false, false, false, false, false, new Dictionary<string, SetupFile>());
        return OplMovePlans.Off(disk, setup, installing: false, busy: false, unsaved: false) is null;
    }

    /// <summary>
    /// The same once this Loadout's own Loadout Bay runs in place of an older one, <paramref name="info"/> being what that one told: one that tells nothing, or nothing
    /// of a change of OPL's partition, is asked again then.
    /// </summary>
    public static bool CanGrowOnceUpdated(BayConsoleInfo? info) =>
        info is null || (info.OplMove is null ? !info.ApaJail && info.OplPartition.StartsWith('+') : CanGrow(LoadoutBayClient.OplMoveBayVersion, info));

    /// <summary>
    /// For who follows a message about missing room in the partition <paramref name="was"/>: how it is, where OPL uses another one by now, so that nothing is asked.
    /// Null where it is the same, or where one of the two isn't known. <paramref name="disk"/> tells the size, null where it isn't read.
    /// </summary>
    public static CardNews? ChangedSince(string? was, BayConsoleInfo now, BayPartitions? disk)
    {
        ArgumentNullException.ThrowIfNull(now);
        return string.IsNullOrEmpty(was) || now.OplPartition.Length == 0 || now.OplPartition == was || OplHold.Unknown(now, tellsOfSetting: true) is not null ? null
            : FilesTexts.OplSince(now.OplPartition, disk is null ? 0 : OplSizes.SizeOf(disk, now.OplPartition), now.OplFreeBytes);
    }

    /// <summary>
    /// Why the start-up menus can't be pointed at OPL's partition now, as the Files tab's Finish says it; null where they can. <paramref name="finds"/>, that
    /// a file there waits for its answer on that tab (<see cref="FilesBrowser.FindsInOpl"/>).
    /// </summary>
    public static string? MenusOff(bool busy, bool installs, bool unsaved, bool finds) =>
        OplPane.FinishOff(busy, installs, unsaved, finds: false) ?? (finds ? FilesTexts.OplAnswerOnFiles : null);
}
