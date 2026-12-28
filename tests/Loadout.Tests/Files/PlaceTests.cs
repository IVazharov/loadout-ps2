using Loadout.Bay;

namespace Loadout.Files;

public sealed class PlaceTests
{
    private static BayPartition Partition(string name) => new(name, true, 128, 1, true, true, string.Empty);

    [Fact]
    public void EachPlaceHasItsRootAndItsWords()
    {
        Assert.Equal(("mass0:/", "the USB stick"), (Place.Stick.Root, Place.Stick.InWords));
        Assert.Equal(("mc0:/", "memory card 1", 0), (Place.Card(0).Root, Place.Card(0).InWords, Place.Card(0).Slot));
        Assert.Equal(("mc1:/", "memory card 2", 1), (Place.Card(1).Root, Place.Card(1).InWords, Place.Card(1).Slot));
        var opl = Place.OfPartition(Partition("+OPL"))!;
        Assert.Equal(("hdd0:+OPL", "+OPL", null), (opl.Root, opl.InWords, opl.Slot));

        // A name another tool made, its bytes UTF-8.
        var odd = Place.OfPartition(Partition("+Pok\u00C3\u00A9"))!;
        Assert.Equal(("hdd0:+Pok%C3%A9", "+Pok\u00E9"), (odd.Root, odd.InWords));
    }

    [Fact]
    public void APartitionWithoutANameIsNoPlace()
    {
        Assert.Null(Place.OfPartition(Partition(string.Empty)));
        Assert.Equal("A partition without a name", Place.NoName);
    }

    [Theory]
    [InlineData("mass0:/", "mass0:/", "")]
    [InlineData("MASS0:/APPS/boot.elf", "mass0:/", "APPS/boot.elf")]
    [InlineData("mc0:/SYS-CONF/", "mc0:/", "SYS-CONF")]
    [InlineData("mc1://A//B", "mc1:/", "A/B")]
    [InlineData("hdd0:+OPL", "hdd0:+OPL", "")]
    [InlineData("hdd0:+OPL/", "hdd0:+OPL", "")]
    [InlineData("hdd0:+Pok%c3%a9/A%23", "hdd0:+Pok%C3%A9", "A%23")]
    public void APathIsItsPlaceAndTheRest(string path, string root, string inner)
    {
        var at = Place.Of(path)!.Value;

        Assert.Equal((root, inner), (at.Place.Root, at.Inner));
        Assert.Equal(at, Place.Of(at.Place.PathOf(at.Inner)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("mass0:")]
    [InlineData("host:/X")]
    [InlineData("hdd0:")]
    [InlineData("mass0:/A/../B")]
    [InlineData("mc0:/%4")]
    public void APathLoadoutBayDoesntTakeIsNoPlace(string path) => Assert.Null(Place.Of(path));

    [Theory]
    [InlineData("mass0:/APPS/BOOT.ELF", "BOOT.ELF")]
    [InlineData("hdd0:+OPL/APPS/", "APPS")]
    [InlineData("mc0:/Pok%C3%A9mon", "Pok\u00E9mon")]
    [InlineData("mc1:/", "memory card 2")]
    [InlineData("hdd0:__common", "__common")]
    [InlineData("the list", null)]
    public void APathIsNamedInWords(string path, string? words) => Assert.Equal(words, Place.Named(path));

    [Theory]
    [InlineData("mass0:/APPS/BOOT.ELF", "APPS/BOOT.ELF on the USB stick")]
    [InlineData("hdd0:+OPL/APPS/", "APPS in +OPL")]
    [InlineData("mc0:/Pok%C3%A9mon/x", "Pok\u00E9mon/x on memory card 1")]
    [InlineData("mc1:/", "memory card 2")]
    [InlineData("the list", null)]
    public void APathIsNamedWithWhereItIs(string path, string? words) => Assert.Equal(words, Place.Located(path));
}
