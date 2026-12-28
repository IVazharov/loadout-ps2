using Loadout.Apps;
using Loadout.Bay;
using Loadout.Setup;

namespace Loadout.Files;

public sealed class PlaceRoomTests
{
    private const int Zone = 8192;
    private const long Mb = 1L << 20;
    private const string Folder = "hdd0:+OPL/APPS";

    private static readonly Place Opl = new(PlaceKind.Partition, "+OPL");
    private static readonly Dictionary<string, int> NoEntries = [];

    private static BayPlaceSpace Space(long free, int unit = Zone, bool opens = true) => new(128 * Mb, free, unit, opens, 0);

    private static RoomItem File(long size, long? old = null, long? olderBak = null) => new(Folder, false, size, old, olderBak);

    private static long Need(params RoomItem[] items) => PlaceRoom.Need(Opl, Space(0), items, NoEntries);

    private static long Units(BayPlaceSpace space, long bytes) => (bytes + space.Unit - 1) / space.Unit;

    // On the hard disk a file takes its size in zones and one more for its own record, and the folder it goes into one for
    // its entry and the .part's.
    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 3)]
    [InlineData(Zone, 3)]
    [InlineData(Zone + 1, 4)]
    public void AFileOnTheHardDiskTakesWholeZonesOneMoreAndItsEntry(long size, int zones) => Assert.Equal(zones * (long)Zone, Need(File(size)));

    // FAT keeps no record of a file but its entry in the folder.
    [Theory]
    [InlineData(32768, 0, 1)]
    [InlineData(32768, 1, 2)]
    [InlineData(32768, 32769, 3)]
    [InlineData(4096, 4096, 2)]
    [InlineData(512, 1025, 4)]
    public void AFileOnTheStickTakesWholeClustersAndItsEntry(int cluster, long size, int clusters) =>
        Assert.Equal(clusters * (long)cluster, PlaceRoom.Need(Place.Stick, Space(0, cluster), [File(size)], NoEntries));

    [Fact]
    public void AFolderTakesTwoZonesOrOneCluster()
    {
        RoomItem folder = new("hdd0:+OPL", true, 0, null, null);
        Assert.Equal(3 * Zone, Need(folder));
        Assert.Equal(6 * Zone, Need(folder, File(1)));
        Assert.Equal(2 * Zone, PlaceRoom.Need(Place.Stick, Space(0), [folder], NoEntries));
        Assert.Equal(4 * Zone, PlaceRoom.Need(Place.Stick, Space(0), [folder, File(1)], NoEntries));
        Assert.Equal(0, Need());
    }

    // 10,000 files of 1,000 bytes: what they take at most, by FAT32's 192 and exFAT's 224 bytes for a name of 64 characters.
    [Theory]
    [InlineData(4096, 192)]
    [InlineData(32768, 192)]
    [InlineData(131072, 224)]
    public void ManySmallFilesOnTheStickAskLittleMoreThanTheyTake(int cluster, int entry)
    {
        var space = Space(0, cluster);
        var need = PlaceRoom.Need(Place.Stick, space, Enumerable.Repeat(File(1000), 10_000).ToArray(), NoEntries);
        var takes = (10_000 + Units(space, 10_001 * entry)) * cluster;
        Assert.InRange(need, takes, takes * 102 / 100);
    }

    // PFS: a zone for each file's record, and entries of 8 bytes and the name, in fours, none over a 512-byte sector's end.
    [Theory]
    [InlineData(12)]
    [InlineData(59)]
    public void ManyFilesOnTheHardDiskNeverAskTooLittle(int name)
    {
        long inASector = 512 / ((8 + name + 3) / 4 * 4);
        var folder = Units(Space(0), (10_000 + inASector) / inASector * 512);
        var need = Need(Enumerable.Repeat(File(1000), 10_000).ToArray());
        Assert.InRange(need, (20_000 + folder) * Zone, (20_000 + folder + 300) * Zone);
    }

    [Fact]
    public void EachFolderWrittenIntoGrowsOnItsOwn()
    {
        static RoomItem In(string folder) => new(folder, false, 0, null, null);

        // 31 entries and one more are a zone of 256-byte places; the 32nd takes another, and so does another folder.
        Assert.Equal((31 + 1) * Zone, Need([.. Enumerable.Repeat(In(Folder), 31)]));
        Assert.Equal((32 + 2) * Zone, Need([.. Enumerable.Repeat(In(Folder), 32)]));
        Assert.Equal((2 + 2) * Zone, Need(In(Folder), In(Folder + "/A")));
        Assert.Equal((2 + 1) * Zone, Need(In(Folder), In(Folder)));

        // A folder made is one of its parent's entries too.
        Assert.Equal((31 + 2 + 2) * Zone, Need([.. Enumerable.Repeat(In(Folder), 31), new RoomItem(Folder, true, 0, null, null)]));
    }

    [Fact]
    public void AReplaceNeedsItsNewSizeAsTheOldFileStays()
    {
        Assert.Equal(12 * Zone, Need(File(10 * Zone, old: 50 * Zone)));

        // The older .bak goes only at the commit, with the new file whole beside it.
        Assert.Equal(12 * Zone, Need(File(10 * Zone, old: 50 * Zone, olderBak: 50 * Zone)));

        // A new file's commit leaves a .bak that is there alone.
        Assert.Equal(23 * Zone, Need(File(10 * Zone, olderBak: 50 * Zone), File(10 * Zone)));
    }

    [Fact]
    public void AnOlderPartGivesItsRoomBackAsItsFileIsBegun()
    {
        static RoomItem After(long size, long part) => new(Folder, false, size, null, null, part);

        // The .part of a copy cut short: its zones and its record.
        Assert.Equal((10 + 1 + 1 - 5) * Zone, Need(After(10 * Zone, 4 * Zone)));
        Assert.Equal(0, Need(After(Zone, 50 * Zone)));
        Assert.Equal((10 + 1 - 4) * Zone, PlaceRoom.Need(Place.Stick, Space(0), [After(10 * Zone, 4 * Zone)], NoEntries));

        // Not before: the file sent first has none of it, and the one after has all.
        Assert.Equal(12 * Zone, Need(File(10 * Zone), After(Zone, 50 * Zone)));
        Assert.Equal(0, Need(After(Zone, 50 * Zone), File(10 * Zone)));

        // On a memory card a file needs its size twice, 5 KB here, while it is committed.
        var entries = new Dictionary<string, int> { ["mc0:/GAME"] = 3 };
        Assert.Equal((11 - 3) * 1024, PlaceRoom.Need(Place.Card(0), Space(0, 1024), [new("mc0:/GAME", false, 5000, null, null, 2049)], entries));

        // Not before there either: the first file's commit takes its 11 KB while the second's .part of 50 KB is still there.
        RoomItem first = new("mc0:/GAME", false, 5000, null, null);
        RoomItem second = new("mc0:/GAME", false, 1000, null, null, 50 * 1024);
        Assert.Equal(11 * 1024, PlaceRoom.Need(Place.Card(0), Space(0, 1024), [first, second], entries));
        Assert.Equal(0, PlaceRoom.Need(Place.Card(0), Space(0, 1024), [second, first], entries));
    }

    [Fact]
    public void TheMostAnyMomentTakesIsTheNeedNotWhatTheCopyLeaves()
    {
        // The three leave 3 units more taken; while the second is sent, 2 + 21, so in 22 only that one doesn't fit; and one
        // for their entries.
        RoomItem[] items = [File(Zone), File(20 * Zone, 30 * Zone, 19 * Zone), File(1, 1, 1)];
        Assert.Equal(24 * Zone, Need(items));
        Assert.Equal(3 * Zone, Need(items[0]));
        Assert.Equal(5 * Zone, Need(items[0], File(1, 1, 1), items[2], items[0]));

        // In another order the same files need less: what an older .bak gives back is there for the next.
        Assert.Equal(22 * Zone, Need(items[1], items[2], items[0]));

        // On the stick a file has no record of its own, so its older .bak gives none back.
        Assert.Equal((1 + 20 + 1) * Zone, PlaceRoom.Need(Place.Stick, Space(0), items, NoEntries));
        Assert.Equal((5 - 1 + 6 + 1) * Zone, PlaceRoom.Need(Place.Stick, Space(0), [File(5 * Zone, 1, 1), File(6 * Zone)], NoEntries));
    }

    [Fact]
    public void AFileSentAgainGivesBackAllItsOlderBakTook()
    {
        // The second copy of a folder of small files onto itself: each .bak goes with its own record.
        var again = Enumerable.Repeat(File(100, 100, 100), 31).ToArray();
        Assert.Equal((2 + 1) * Zone, Need(again));
        Assert.Equal((1 + 1) * Zone, PlaceRoom.Need(Place.Stick, Space(0), again, NoEntries));
    }

    [Fact]
    public void BigFilesAreCountedWhole()
    {
        const long Big = uint.MaxValue - 1L;
        var units = (Big + Zone - 1) / Zone;
        Assert.Equal(((3 * (units + 1)) + 1) * Zone, Need(File(Big), File(Big), File(Big)));
    }

    [Fact]
    public void AMemoryCardIsCountedAsLoadoutBayWritesIt()
    {
        const string Save = "mc0:/GAME";
        var entries = new Dictionary<string, int> { [Save] = 3 };
        RoomItem[] items =
        [
            new("mc0:/", true, 0, null, null),
            new(Save, false, 1024, 1024, null),
            new(Save, false, 5000, null, null),
            new(Save, false, 700, 600, 500),
        ];
        var kb = SetupSaver.CardNeedKb(
            1, entries, [new(Save, 1024, 1024, null), new(Save, 5000, null, null), new(Save, 700, 600, 500)]);
        Assert.Equal(kb * 1024L, PlaceRoom.Need(Place.Card(0), Space(0, 1024), items, entries));
        Assert.Equal(kb * 1024L, PlaceRoom.Need(Place.Card(1), Space(0, 1024), items, entries));

        // The folder's entries count: with none the .part's takes a cluster more, with three it doesn't.
        Assert.Equal(11 * 1024, PlaceRoom.Need(Place.Card(0), Space(0, 1024), [items[2]], entries));
        Assert.Equal(12 * 1024, PlaceRoom.Need(Place.Card(0), Space(0, 1024), [items[2]], NoEntries));
    }

    [Fact]
    public void AFolderFarTooBigForAnyCardIsStillCounted()
    {
        var items = Enumerable.Repeat(new RoomItem("mc0:/A", false, uint.MaxValue - 1L, null, null), 1000).ToArray();
        Assert.True(PlaceRoom.Need(Place.Card(0), Space(0, 1024), items, NoEntries) >= 1000 * (uint.MaxValue - 1L));

        // The last size counted as a card's file, and the first that is only its bytes.
        static long Of(long size) => PlaceRoom.Need(Place.Card(0), Space(0, 1024), [new("mc0:/A", false, size, null, null)], NoEntries);
        Assert.True(Of(1L << 39) > 1L << 39);
        Assert.Equal((1L << 39) + 1, Of((1L << 39) + 1));
        Assert.Equal(3L << 39, Of(3L << 39));
    }

    [Fact]
    public void AFileOnACardIsCountedBesideALargerOneItReplaces()
    {
        // Its .bak is made of the old file's ten clusters, whatever the new one takes.
        var entries = new Dictionary<string, int> { ["mc0:/GAME"] = 3 };
        long Of(long? old) => PlaceRoom.Need(Place.Card(0), Space(0, 1024), [new("mc0:/GAME", false, 1024, old, null)], entries);
        Assert.Equal(12 * 1024, Of(10 * 1024));
        Assert.Equal(4 * 1024, Of(1024));
    }

    [Fact]
    public void TwoFoldersOfACardThatDifferInCaseAreTwo()
    {
        static long Of(Dictionary<string, int> entries, params string[] folders) => PlaceRoom.Need(
            Place.Card(0), Space(0, 1024), [.. folders.Select(folder => new RoomItem(folder, false, 700, null, null))], entries);
        var both = new Dictionary<string, int> { ["mc0:/A"] = 2, ["mc0:/a"] = 3 };
        var apart = new Dictionary<string, int> { ["mc0:/A"] = 2, ["mc0:/B"] = 3 };
        Assert.Equal(Of(apart, "mc0:/B"), Of(both, "mc0:/a"));
        Assert.Equal(Of(apart, "mc0:/A"), Of(both, "mc0:/A"));
        Assert.Equal(Of(apart, "mc0:/A", "mc0:/B"), Of(both, "mc0:/A", "mc0:/a"));
        Assert.NotEqual(Of(both, "mc0:/A"), Of(both, "mc0:/a"));
    }

    [Fact]
    public void TheFreeRoomIsThePlaces()
    {
        var setup = SetupScenes.Snapshot();
        Assert.Equal(50 * Mb, PlaceRoom.Free(Opl, Space(50 * Mb), setup));
        Assert.Equal(50 * Mb, PlaceRoom.Free(Place.Stick, Space(50 * Mb), setup));

        // A partition that doesn't open takes nothing.
        Assert.Equal(0, PlaceRoom.Free(new(PlaceKind.Partition, "+BAD"), new(128 * Mb, 0, 0, false, 0), setup));
        Assert.Equal(0, PlaceRoom.Free(new(PlaceKind.Partition, "+BAD"), Space(5, opens: false), setup));
        Assert.True(PlaceRoom.Need(new(PlaceKind.Partition, "+BAD"), new(128 * Mb, 0, 0, false, 0), [File(1)], NoEntries) > 0);
    }

    [Fact]
    public void OplsPartitionKeepsTheRoomForLoadoutBaysNextUpdate()
    {
        const long Elf = 4 * Mb;
        const long Overhead = 64 * 1024;
        var with = SetupScenes.Snapshot() with { Apps = [Bay(Elf)] };
        Assert.Equal((50 * Mb) - Elf - Overhead, PlaceRoom.Free(Opl, Space(50 * Mb), with));
        Assert.Equal((50 * Mb) - Elf - Overhead, PlaceRoom.Free(new(PlaceKind.Partition, "+opl"), Space(50 * Mb), with));

        // An older one kept as its .bak goes first, so it is room too; and what is free is never below nothing.
        var backedUp = SetupScenes.Snapshot() with { Apps = [Bay(Elf, 3 * Mb)] };
        Assert.Equal((49 * Mb) - Overhead, PlaceRoom.Free(Opl, Space(50 * Mb), backedUp));
        Assert.Equal(0, PlaceRoom.Free(Opl, Space(Mb), with));

        // Only OPL's partition, and only while Loadout Bay is in it.
        Assert.Equal(50 * Mb, PlaceRoom.Free(new(PlaceKind.Partition, "+OPL2"), Space(50 * Mb), with));
        Assert.Equal(50 * Mb, PlaceRoom.Free(Place.Stick, Space(50 * Mb), with));
        Assert.Equal(50 * Mb, PlaceRoom.Free(Opl, Space(50 * Mb), SetupScenes.Snapshot()));
    }

    private static PsApp Bay(long elf, long? bak = null)
    {
        const string Path = "hdd0:+OPL/APPS/Loadout-Bay";
        List<PsAppFile> files = [new(Path + "/loadout-bay.elf", elf)];
        if (bak is { } size)
        {
            files.Add(new(Path + "/loadout-bay.elf.bak", size));
        }

        return new PsApp("Loadout-Bay", "Loadout Bay for PS2", "loadout-bay.elf", elf, null, null, null, bak is not null, true, []) { Path = Path, Files = files };
    }
}
