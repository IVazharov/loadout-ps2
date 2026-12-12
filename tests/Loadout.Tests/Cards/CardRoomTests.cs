namespace Loadout.Cards;

public sealed class CardRoomTests
{
    private static readonly DateTime Time = new(2026, 11, 20, 10, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// CardFixtureBuilder's three saves, as the PS2's card driver keeps them: each file in whole clusters of 1 KB, and the
    /// folder's entries with "." and "..", two to a cluster.
    /// </summary>
    [Fact]
    public void ASaveTakesItsFilesClustersAndItsFoldersEntries()
    {
        Assert.Equal(5, CardRoom.SaveKb([("list.ico", 1000), ("data.bin", 1025)]));
        Assert.Equal(5, CardRoom.SaveKb([("empty.dat", 0), ("ABCDEFGHIJKLMNOPQRSTUVWXYZ0123", 3000)]));
        Assert.Equal(14, CardRoom.SaveKb([.. Enumerable.Range(1, 5).Select(n => ($"f{n}.bin", 2000L))]));

        // The same from the saves themselves.
        Assert.Equal([5, 5, 14], CardFixtureBuilder.TheSaves.Select(CardRoom.SaveKb));
    }

    [Fact]
    public void TheRootGrowsByTheClustersItsNewEntriesNeed()
    {
        // The root of an empty card holds its "." and "..": three saves need two more clusters, so the three take the
        // 26 KB CARD_INFO measured on PCSX2's empty card (8,000 KB free, 7,974 KB with them).
        Assert.Equal(2, CardRoom.RootKb(0, 3));
        Assert.Equal(26, CardFixtureBuilder.TheSaves.Sum(CardRoom.SaveKb) + CardRoom.RootKb(0, 3));
        Assert.Equal(8000 - 7974, CardFixtureBuilder.TheSaves.Sum(CardRoom.SaveKb) + CardRoom.RootKb(0, 3));

        // Counted once for a plan: a slot in a cluster the root has already costs nothing.
        Assert.Equal(0, CardRoom.RootKb(1, 1));
        Assert.Equal(1, CardRoom.RootKb(2, 1));
        Assert.Equal(1, CardRoom.RootKb(2, 2));
        Assert.Equal(0, CardRoom.RootKb(5, 0));
    }

    [Fact]
    public void ARealCardNeedsOneClusterMore()
    {
        // Loadout Bay's room rule: a write to a memory card in the PS2 keeps one cluster free beside the save.
        (string, long)[] files = [("list.ico", 1000), ("data.bin", 1025)];
        Assert.Equal(5, CardRoom.NeededKb(files, realCard: false));
        Assert.Equal(6, CardRoom.NeededKb(files, realCard: true));
    }

    [Fact]
    public void AFileOfNoBytesCountsItsEntryOnly()
    {
        Assert.Equal(1, CardRoom.SaveKb([]));
        Assert.Equal(2, CardRoom.SaveKb([("a", 0)]));
        Assert.Equal(2, CardRoom.SaveKb([("a", 0), ("b", 0)]));
        Assert.Equal(3, CardRoom.SaveKb([("a", 0), ("b", 0), ("c", 0)]));
        Assert.Equal(3, CardRoom.SaveKb([("a", 1)]));
        Assert.Equal(3, CardRoom.SaveKb([("a", 1024)]));
        Assert.Equal(4, CardRoom.SaveKb([("a", 1025)]));
    }

    [Fact]
    public void ASaveWithAFolderInsideCountsThatFoldersFilesAndEntries()
    {
        // The save's entries, ".", "..", a.bin and SUB, take two clusters, and SUB's, its "." and ".." and its two files',
        // two more; a.bin takes 1 KB, b.bin 2 and c.bin none.
        var inner = new SaveContent("SUB", 0x8427, Time, Time, [File("b.bin", 2000), File("c.bin", 0)]);
        var save = new SaveContent("BASLUS-99909LOADOUT9", 0x8427, Time, Time, [File("a.bin", 10)]) { Folders = [inner] };
        Assert.Equal(2 + 1 + 2 + 2, CardRoom.SaveKb(save));
        Assert.Equal(McChange.Room(save), CardRoom.SaveKb(save));
    }

    private static SaveFile File(string name, int size) => new(name, new byte[size], 0x8417, Time, Time);
}
