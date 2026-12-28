using Loadout.Bay;

namespace Loadout.Files;

/// <summary>A folder of the Files tab as it is read, and whether it is still what was seen before a change goes by it.</summary>
public sealed class FolderReadTests
{
    private static FakeLoadoutBay Bay()
    {
        var bay = new FakeLoadoutBay(version: LoadoutBayClient.StickMarkBayVersion);
        bay.PathFolders.UnionWith(["mass0:", "mass0:/APPS", "mass0:/APPS/OPL", "hdd0:+OPL"]);
        bay.PathFiles["mass0:/APPS/BOOT.ELF"] = [1, 2, 3];
        bay.PathFiles["mass0:/APPS/OPL/a"] = [1];
        return bay;
    }

    private static Task<LoadoutBayClient> ConnectAsync(FakeLoadoutBay bay) => LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

    private static Task<FolderRead> ReadAsync(LoadoutBayClient client, Place place, string inner) =>
        FilesReader.ReadFolderAsync(client, place, inner, CancellationToken.None);

    [Fact]
    public async Task AFolderOnTheStickOpensWithItsMarkAndNoCountOfItsRoom()
    {
        using var bay = Bay();
        using var client = await ConnectAsync(bay);

        var read = await ReadAsync(client, Place.Stick, "APPS");

        Assert.Equal(["BOOT.ELF", "OPL"], read.Browse.Entries.Select(entry => entry.Name));
        Assert.Equal(new PlaceMark(0x5A3C1E07, 1953124L * 8192), read.Mark);
        Assert.Equal((Place.Stick, "APPS", false, false), (read.Place, read.Inner, read.Moved, read.Swapped));
        Assert.DoesNotContain(BayWire.CommandPlaceSpace, bay.Commands);
    }

    [Fact]
    public async Task AFolderOnTheHardDiskOrACardHasNoMark()
    {
        using var bay = Bay();
        bay.Cards[1] = new FakeCard().WithFolder("SAVE").WithFile("SAVE/icon.sys", [1, 2]);
        using var client = await ConnectAsync(bay);

        Assert.Same(PlaceMark.None, (await ReadAsync(client, Place.Of("hdd0:+OPL")!.Value.Place, string.Empty)).Mark);
        var card = await ReadAsync(client, Place.Card(1), "SAVE");
        Assert.Same(PlaceMark.None, card.Mark);
        var file = Assert.Single(card.Browse.Entries);
        Assert.Equal(("icon.sys", 2u, FakeCard.FileMode), (file.Name, file.Size, file.Mode));
        Assert.Equal(new BayVerdict(BayPathClass.Confirm, FakeCard.CardQuestion), file.Verdict);
        Assert.Equal(file.Verdict, card.Browse.NewFile);
    }

    [Theory]
    [InlineData("APPS/OPL/CFG/X", "APPS/OPL")]
    [InlineData("APPS/NHDDL", "APPS")]
    [InlineData("GONE/X", "")]
    [InlineData("APPS/BOOT.ELF", "APPS")]
    public async Task AFolderThatIsGoneIsTheNearestOneThatIsThere(string asked, string found)
    {
        using var bay = Bay();
        using var client = await ConnectAsync(bay);

        var read = await ReadAsync(client, Place.Stick, asked);

        Assert.Equal((found, true), (read.Inner, read.Moved));
        Assert.Equal((await client.BrowseAsync("mass0:/" + found)).Entries.Select(entry => entry.Name), read.Browse.Entries.Select(entry => entry.Name));
    }

    [Fact]
    public async Task APlaceThatIsGoneIsAnError()
    {
        using var bay = new FakeLoadoutBay(version: LoadoutBayClient.StickMarkBayVersion);
        using var client = await ConnectAsync(bay);

        var stick = await Assert.ThrowsAsync<LoadoutBayException>(() => ReadAsync(client, Place.Stick, "APPS"));
        Assert.Equal((BayWire.StatusNoDevice, "Loadout Bay found no USB stick in the PS2.", "mass0:/"), (stick.Status, stick.Message, stick.Path));
        var gone = await Assert.ThrowsAsync<LoadoutBayException>(() => ReadAsync(client, Place.Of("hdd0:+GONE")!.Value.Place, "APPS"));
        Assert.Equal((BayWire.StatusNotFound, "Loadout Bay found nothing at +GONE, or its folder isn't there."), (gone.Status, gone.Message));
    }

    // A listing the stick's driver fails part-way, in the first page and the second, is an error, never a shorter folder, nor
    // the folder above it.
    [Theory]
    [InlineData(1)]
    [InlineData(600)]
    [InlineData(700)]
    public async Task AListingThatFailsPartWayIsAnErrorAndNotTheFoldersEnd(int after)
    {
        using var bay = Bay();
        bay.PathFolders.Add("mass0:/MANY");
        for (var i = 0; i < 700; i++)
        {
            bay.PathFiles["mass0:/MANY/" + i] = [1];
        }

        using var client = await ConnectAsync(bay);
        bay.FailListingAfter(after);
        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => ReadAsync(client, Place.Stick, "MANY"));
        Assert.Equal(BayWire.StatusIo, error.Status);

        // Once: the next is whole. The count a delete goes by, and the look a delete takes, fail the same way.
        Assert.Equal(700, (await ReadAsync(client, Place.Stick, "MANY")).Browse.Entries.Count);
        bay.FailListingAfter(after);
        Assert.Equal(BayWire.StatusIo, (await Assert.ThrowsAsync<LoadoutBayException>(() => client.CountTreeAsync("mass0:/MANY", null))).Status);
        bay.FailListingAfter(after);
        Assert.Equal(BayWire.StatusIo, (await Assert.ThrowsAsync<LoadoutBayException>(() => client.DeletePathAsync("mass0:/MANY", true))).Status);
        Assert.Equal(700, bay.PathFiles.Keys.Count(path => path.StartsWith("mass0:/MANY/", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task AStickSwappedBetweenTwoPagesIsReadAgainFromItsStartOnce(int swaps)
    {
        using var bay = Bay();
        bay.PathFolders.Add("mass0:/MANY");
        for (var i = 0; i < 700; i++)
        {
            bay.PathFiles["mass0:/MANY/old" + i.ToString("D3", System.Globalization.CultureInfo.InvariantCulture)] = [1];
        }

        // The other stick's folder has as many files, so that its count tells nothing.
        var pages = 0;
        bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathBrowse && ++pages % 2 == 0 && pages <= 2 * swaps)
            {
                bay.StickMark = bay.StickMark with { Serial = bay.StickMark.Serial + 1 };
                foreach (var path in bay.PathFiles.Keys.Where(path => path.StartsWith("mass0:/MANY/", StringComparison.Ordinal)).ToList())
                {
                    bay.PathFiles.Remove(path);
                    bay.PathFiles[path.Replace("/old", "/new", StringComparison.Ordinal)] = [2];
                }
            }
        };
        using var client = await ConnectAsync(bay);

        if (swaps == 2)
        {
            var error = await Assert.ThrowsAsync<BayStickSwappedException>(() => ReadAsync(client, Place.Stick, "MANY"));
            Assert.Equal((BayWire.StatusStale, "The USB stick in the PS2 changed while Loadout read it."), (error.Status, error.Message));
            return;
        }

        var read = await ReadAsync(client, Place.Stick, "MANY");
        Assert.True(read.Swapped);
        Assert.Equal(0x5A3C1E08u, read.Mark.Serial);
        Assert.Equal(700, read.Browse.Entries.Count);
        Assert.All(read.Browse.Entries, entry => Assert.StartsWith("new", entry.Name, StringComparison.Ordinal));
    }

    // Two sticks may have one serial number, as an image written to both gives them.
    [Fact]
    public async Task AStickIsToldByItsSizeTooWhereTheSerialIsTheSame()
    {
        using var bay = Bay();
        for (var i = 0; i < 700; i++)
        {
            bay.PathFiles["mass0:/APPS/OPL/" + i] = [1];
        }

        var pages = 0;
        bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathBrowse && ++pages == 2)
            {
                bay.StickMark = bay.StickMark with { Clusters = 1000 };
            }
        };
        using var client = await ConnectAsync(bay);

        var read = await ReadAsync(client, Place.Stick, "APPS/OPL");

        Assert.True(read.Swapped);
        Assert.Equal(new PlaceMark(0x5A3C1E07, 1000L * 8192), read.Mark);
    }

    // ---- FolderStale ----

    private static readonly DateTime Day = new(2026, 11, 26, 9, 15, 0, DateTimeKind.Utc);

    private static readonly PlaceMark Mark = new(7, 1000);

    private static BayBrowseEntry File(string name, uint size = 10, DateTime? modified = null) => new(name, false, size, modified);

    private static FolderRead Folder(params BayBrowseEntry[] entries) => Folder(Place.Card(0), PlaceMark.None, entries);

    private static FolderRead Folder(Place place, PlaceMark mark, params BayBrowseEntry[] entries) =>
        new(place, "APPS", new BayBrowse(entries, 0, new(BayPathClass.Free, string.Empty), new(BayPathClass.Free, string.Empty)), mark);

    [Fact]
    public void AnItemThatIsGoneNewOrAnotherIsStale()
    {
        var was = Folder(File("A", modified: Day), File("B", modified: Day), new BayBrowseEntry("D", true, 0, Day));

        Assert.Null(FolderStale.Find(was, Folder(File("A", modified: Day), File("B", modified: Day), new BayBrowseEntry("D", true, 0, Day)), ["A", "B", "D", "NEW"]));
        Assert.Equal("B", FolderStale.Find(was, Folder(File("A", modified: Day)), ["A", "B"]));
        Assert.Equal("NEW", FolderStale.Find(was, was with { Browse = was.Browse with { Entries = [.. was.Browse.Entries, File("NEW")] } }, ["A", "NEW"]));
        Assert.Equal("A", FolderStale.Find(was, Folder(File("A", size: 11, modified: Day)), ["A"]));
        Assert.Equal("A", FolderStale.Find(was, Folder(File("A", modified: Day.AddSeconds(2))), ["A"]));
        Assert.Equal("D", FolderStale.Find(was, Folder(new BayBrowseEntry("D", false, 0, Day)), ["D"]));
        // What isn't named may change.
        Assert.Null(FolderStale.Find(was, Folder(File("A", modified: Day), File("B", size: 1)), ["A"]));
    }

    [Fact]
    public void AnotherStickOrFolderIsStaleWhateverItHolds()
    {
        var was = Folder(Place.Stick, Mark, File("A"));

        Assert.Null(FolderStale.Find(was, Folder(Place.Stick, Mark, File("A")), ["A"]));
        Assert.Equal("the USB stick", FolderStale.Find(was, Folder(Place.Stick, Mark with { Serial = 8 }, File("A")), ["A"]));
        Assert.Equal("the USB stick", FolderStale.Find(was, Folder(Place.Stick, Mark with { Total = 8 }, File("A")), []));
        // The folder is gone, and the nearest one was read: a file to be added there goes nowhere else.
        Assert.NotNull(FolderStale.Find(was, was with { Inner = string.Empty, Moved = true }, ["NEW"]));
        Assert.NotNull(FolderStale.Find(was, was with { Place = Place.Card(0) }, ["A"]));
    }

    [Fact]
    public void ANameInAnotherCaseIsTheSameOnTheStickAlone()
    {
        Assert.Equal("boot.elf", FolderStale.Find(Folder(Place.Stick, Mark), Folder(Place.Stick, Mark, File("BOOT.ELF")), ["boot.elf"]));
        Assert.Null(FolderStale.Find(Folder(Place.Stick, Mark, File("BOOT.ELF")), Folder(Place.Stick, Mark, File("BOOT.ELF")), ["boot.elf"]));
        Assert.Null(FolderStale.Find(Folder(), Folder(File("BOOT.ELF")), ["boot.elf"]));

        // A letter outside ASCII too, by its UTF-8 bytes, and without the dots FAT drops.
        Assert.Equal("Pok\u00C3\u00A9", FolderStale.Find(Folder(Place.Stick, Mark), Folder(Place.Stick, Mark, File("POK\u00C3\u0089")), ["Pok\u00C3\u00A9"]));
        Assert.Equal("a.", FolderStale.Find(Folder(Place.Stick, Mark), Folder(Place.Stick, Mark, File("A")), ["a."]));

        // On the hard disk they are two files, each itself.
        var disk = Place.Of("hdd0:+OPL")!.Value.Place;
        var one = Folder(disk, PlaceMark.None, File("BOOT.ELF"));
        var both = Folder(disk, PlaceMark.None, File("BOOT.ELF"), File("boot.elf", 20));
        Assert.Null(FolderStale.Find(both, both, ["boot.elf", "BOOT.ELF"]));
        Assert.Null(FolderStale.Find(one, both, ["BOOT.ELF"]));
        Assert.Equal("boot.elf", FolderStale.Find(one, both, ["BOOT.ELF", "boot.elf"]));

        // The folder too; and a file put in place of another, in another case, of its size and date.
        var was = Folder(Place.Stick, Mark, File("BOOT.ELF", modified: Day));
        Assert.Null(FolderStale.Find(was, was with { Inner = "apps" }, ["BOOT.ELF"]));
        Assert.Equal("BOOT.ELF", FolderStale.Find(was, Folder(Place.Stick, Mark, File("Boot.elf", modified: Day)), ["BOOT.ELF"]));
    }

    [Fact]
    public async Task AChangeMadeBetweenTwoCommandsIsSeenByTheNext()
    {
        using var bay = Bay();
        using var client = await ConnectAsync(bay);
        var was = await ReadAsync(client, Place.Stick, "APPS");
        bay.BeforeNextCommand(() => bay.PathFiles["mass0:/APPS/BOOT.ELF"] = [1]);

        Assert.Equal("BOOT.ELF", FolderStale.Find(was, await ReadAsync(client, Place.Stick, "APPS"), ["BOOT.ELF"]));
    }
}
