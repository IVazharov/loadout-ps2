using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>Make partition…: what may be made on a hard disk, and the question.</summary>
public static class PartitionMaking
{
    /// <summary>The most characters a partition's name has.</summary>
    internal const int NameLength = 32;

    // The size the question starts on, where it fits.
    private const int Usual = 1024;

    private const string FirstName = "+FILES";

    // Loadout Bay's disk test makes and removes a partition of this name.
    private const string TestName = "LOADOUT.SPEEDTEST";

    /// <summary>
    /// Why no partition can be made, the line a control that is off says; null when one can. None is made where Loadout couldn't remove it again, on a
    /// disk whose <c>__common</c> can't be read for good (<see cref="FilesTexts.OplSettingHasNoPlace"/>); where a switch off and on may help, one is.
    /// </summary>
    public static string? Off(BayPartitions disk, SetupSnapshot setup)
    {
        ArgumentNullException.ThrowIfNull(disk);
        ArgumentNullException.ThrowIfNull(setup);
        return disk.ApaJail ? FilesTexts.SharedDisk
            : OplMovePlans.Unsure(setup, disk) == FilesTexts.OplSettingHasNoPlace ? FilesTexts.OplSettingHasNoPlace
            : disk.FitsMegabytes.Count > 0 ? null
            : IsLimited(disk) ? FilesTexts.NoRoomForPartitionBefore(disk.LimitBytes, IsSonys(disk, null))
            : FilesTexts.NoRoomForPartition;
    }

    /// <summary>
    /// The question: a name, which starts as one the disk hasn't, and a size, only those that fit in one piece now
    /// (<see cref="BayPartitions.FitsMegabytes"/>), <see cref="FileAnswer.Option"/> of them. Its yes is the confirmed flag.
    /// </summary>
    public static FileQuestion Ask(BayPartitions disk, SetupSnapshot setup)
    {
        ArgumentNullException.ThrowIfNull(disk);
        ArgumentNullException.ThrowIfNull(setup);
        if (Off(disk, setup) is not null)
        {
            throw new InvalidOperationException("No partition can be made.");
        }

        var sizes = disk.FitsMegabytes;
        var usual = sizes.ToList().IndexOf(Usual);
        return new FileQuestion("Make a partition", FilesTexts.MakePartitionBody, CardQuestionKind.Question, false, "_Make partition", "Cancel")
        {
            Text = new FileQuestionText("Name", FreeName(disk), NameLength, name => Check(disk, name)) { Takes = IsTaken, NotTaken = FilesTexts.PartitionNameTakes },
            Picker = new CardPicker("Size", [.. sizes.Select(FilesTexts.PartitionSize)], [.. sizes.Select(_ => true)], usual >= 0 ? usual : sizes.Count - 1),
            Note = FilesTexts.FreeForPartitions(disk, IsLimited(disk), IsSonys(disk, setup)),
        };
    }

    /// <summary>What a name typed gets: a note, whether it warns, and whether it can be made. By Loadout Bay's own rules (guard_partition_name).</summary>
    internal static (string Note, bool Warns, bool Ok) Check(BayPartitions disk, string name)
    {
        var why = name.Length == 0 ? string.Empty
            : name.Length > NameLength || !name.All(IsTaken) ? FilesTexts.PartitionNameTakes
            : name.StartsWith("__", StringComparison.Ordinal) ? "Names that start with __ are the PS2's own partitions."
            : name.StartsWith("PP.", StringComparison.OrdinalIgnoreCase) ? "Names that start with PP. are games' partitions."
            : name.Equals(TestName, StringComparison.OrdinalIgnoreCase) ? "Loadout uses this name for its own test of the hard disk."
            : name[^1] == '.' ? "A name can't end with a dot."
            : disk.Partitions.FirstOrDefault(partition => partition.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } there
                ? FilesTexts.HasPartition(BayWire.NameText(there.Name))
            : null;
        return why is null ? (FilesTexts.FoundAs(name), false, true) : (why, why.Length > 0, false);
    }

    private static bool IsTaken(char c) => char.IsAsciiLetterOrDigit(c) || c is '+' or '_' or '.' or '-';

    private static string FreeName(BayPartitions disk)
    {
        var name = FirstName;
        for (var number = 2; !Check(disk, name).Ok; number++)
        {
            name = FirstName + number.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return name;
    }

    /// <summary>Whether new partitions must end before the disk does.</summary>
    private static bool IsLimited(BayPartitions disk) => disk.LimitBytes > 0 && disk.LimitBytes < disk.DiskBytes;

    // Whose limit it is: what Loadout Bay told of the setup, else by where Sony's driver ends.
    internal static bool IsSonys(BayPartitions disk, SetupSnapshot? setup) =>
        setup?.Info.Limit is { } limit && (long)limit.Sectors * 512 == disk.LimitBytes ? limit.Sony : disk.LimitBytes == (long)BayDiskLimit.SonySectors * 512;
}
