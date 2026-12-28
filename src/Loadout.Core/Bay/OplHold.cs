using System.Collections.Concurrent;
using Loadout.Files;

namespace Loadout.Bay;

/// <summary>
/// What Loadout writes into OPL's partition waits while which one that is isn't known. Loadout Bay then goes by <c>+OPL</c>, as OPL does
/// (<c>ps2/src/files.c</c>), and after a move that is the partition OPL left: a save, an app or a picture written there would be where
/// nobody looks. Only where something names another partition OPL may use; on any other PS2 nothing changes.
/// </summary>
internal static class OplHold
{
    private static readonly ConcurrentDictionary<string, string> Noted = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>This PC's own note: the partition OPL was last seen to use on the PS2 with this console key.</summary>
    public static void Note(string consoleKey, string partition)
    {
        ArgumentException.ThrowIfNullOrEmpty(consoleKey);
        ArgumentException.ThrowIfNullOrEmpty(partition);
        Noted[consoleKey] = partition;
    }

    /// <summary>The partition of <see cref="Note"/>; null for none.</summary>
    public static string? NoteOf(string? consoleKey) => consoleKey is { Length: > 0 } key && Noted.TryGetValue(key, out var partition) ? partition : null;

    /// <summary>
    /// Why it isn't known which partition OPL uses, in the words of what can be done about it; null where it is known. A record of the last change
    /// that can't be read is no reason by itself where Loadout Bay tells of OPL's setting too (<see cref="LoadoutBayClient.OplSettingBayVersion"/>).
    /// </summary>
    public static string? Unknown(BayConsoleInfo info, bool tellsOfSetting) => info.OplSetting switch
    {
        OplSetting.Lost => FilesTexts.OplChooseFirst,
        OplSetting.Unread => FilesTexts.OplSettingUnread,
        OplSetting.Unknown => FilesTexts.OplLoadoutTooOld,
        _ => info.OplMove?.Now == OplMoveNow.Unread && !tellsOfSetting ? FilesTexts.OplSettingUnread : null,
    };

    /// <summary>
    /// Why OPL's partitions stay as they are while its setting can't be read: switching the PS2 off and on is told only where another partition may be
    /// OPL's, or the disk's list isn't at hand to rule that out (<paramref name="disk"/> null). Else OPL uses <c>+OPL</c>, as it does for good on a disk
    /// whose <c>__common</c> was never formatted.
    /// </summary>
    public static string Unread(BayConsoleInfo info, BayPartitions? disk) =>
        disk is not null && !NamesAnother(info, disk) ? FilesTexts.OplSettingHasNoPlace : FilesTexts.OplSettingUnread;

    /// <summary>
    /// Whether another partition than the one Loadout Bay goes by may be OPL's: one that the record of the last change or this PC names, or that
    /// has a name Loadout gives OPL's partitions. <paramref name="disk"/> is the disk's list, on which it has to be; null where that can't be read.
    /// </summary>
    public static bool NamesAnother(BayConsoleInfo info, BayPartitions? disk) => Another(info, disk) is not null;

    /// <summary>That partition, the likeliest first: this PC's note, what the record says OPL used last, then the newest by its name; null for none.</summary>
    public static string? Another(BayConsoleInfo info, BayPartitions? disk)
    {
        var record = info.OplMove is { To.Length: > 0 } move ? new[] { move.End == OplMoveEnd.Done ? move.To : move.From, move.To, move.From } : [];
        var named = new[] { NoteOf(info.ConsoleKey) }.Concat(record).Append(info.OplWhole).Concat(info.OplLeft.Select(left => left.Name));
        var listed = disk?.Partitions.Select(partition => partition.Name).ToList();
        return named.Where(name => name is { Length: > 0 } && listed?.Contains(name) != false)
            .Concat((listed ?? []).Where(name => FilesTexts.OplNumber(name) > 0).OrderByDescending(FilesTexts.OplNumber))
            .FirstOrDefault(name => name != info.OplPartition);
    }
}
