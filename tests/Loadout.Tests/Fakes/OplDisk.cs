using System.Text;
using Loadout.Bay;

namespace Loadout.Fakes;

/// <summary>A PS2 whose hard disk has OPL's partition with a few files of each kind, for the tests of its move.</summary>
internal static class OplDisk
{
    public const string Setting = "# Loadout's test\r\nhdd_partition=+OPL\r\nother=1\r\n";

    /// <summary>For a job begun where no earlier one waits.</summary>
    public static readonly Action<OplMoveRecord> NoEarlier = earlier => Assert.Fail("An earlier change was settled: " + earlier);

    /// <summary>OPL's files, by their paths in the partition, and the bytes of each.</summary>
    public static readonly IReadOnlyList<(string Path, int Bytes)> Files =
    [
        ("OPNPS2LD.ELF", 3000), ("ART/SLUS_200.01_COV.png", 700), ("VMC/SLUS_200.01_0.bin", (256 * 1024) + 1), ("VMC/Card%7E1.bin", 256 * 1024),
        ("APPS/Loadout-Bay/title.cfg", 40), ("CFG/SLUS_200.01.cfg.part", 20), ("empty", 0),
    ];

    /// <summary>
    /// A 40 GB disk with <c>__common</c> and OPL's settings, <c>+OPL</c> of 128 MB, somebody's <c>+MEDIA</c>, and Loadout Bay
    /// started by a launcher from <c>+OPL</c>, or from the USB stick.
    /// </summary>
    public static FakeLoadoutBay Bay(bool fromStick = true, string version = "0.12.0")
    {
        var bay = new FakeLoadoutBay(version: version, disk: new BayFreeSpace(80418240, 0))
        {
            Partitions = [new("__mbr", 128, FakePartitionKind.Mbr), new("__common", 128), new("+OPL", 128), new("+MEDIA", 128)],
        };
        bay.ConsoleInfo += "bay=" + (fromStick ? "mass0:/loadout-bay.elf" : "hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf") + "\n";
        foreach (var folder in new[] { "__common", "__common/OPL", "+MEDIA", "+OPL", "+OPL/ART", "+OPL/CFG", "+OPL/THM", "+OPL/VMC" })
        {
            bay.PathFolders.Add("hdd0:" + folder);
        }

        bay.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes(Setting);
        bay.PathFiles["hdd0:+MEDIA/a.txt"] = [1, 2, 3];
        bay.PutBay("+OPL", version);
        foreach (var (path, bytes) in Files)
        {
            bay.PathFiles["hdd0:+OPL/" + path] = FakeLoadoutBay.MadeBytes(path.Length * 1000L, bytes);
        }

        return bay;
    }

    /// <summary>What a partition holds, but for the marks of a move: each folder, and each file with its bytes.</summary>
    public static IReadOnlyList<string> Of(FakeLoadoutBay bay, string partition)
    {
        var root = "hdd0:" + partition + "/";
        return [.. bay.PathFolders.Where(path => path.StartsWith(root, StringComparison.Ordinal)).Select(path => path[root.Length..] + "/")
            .Concat(bay.PathFiles.Where(file => file.Key.StartsWith(root, StringComparison.Ordinal) && file.Key != root + FakeLoadoutBay.OplMark && file.Key != root + FakeLoadoutBay.OplWholeMark)
                .Select(file => file.Key[root.Length..] + " " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file.Value))))
            .Order(StringComparer.Ordinal)];
    }
}
