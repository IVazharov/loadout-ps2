using Loadout.Bay;

namespace Loadout.Files;

/// <summary>Which files are OPL's memory cards (<see cref="SavesRule"/>).</summary>
public sealed class SavesRuleTests
{
    [Theory]
    [InlineData("hdd0:+OPL", "VMC", true, true)]
    [InlineData("hdd0:+OPL2", "vmc", true, true)]
    [InlineData("hdd0:__common", "OPL/VMC", true, true)]
    [InlineData("mass0:/", "VMC", true, true)]
    [InlineData("mass0:/", "VMC/SLUS_200.02.bin", false, true)]
    [InlineData("hdd0:+OPL", "VMC/old/A.BIN", false, true)]
    [InlineData("hdd0:+MEDIA", "backup/VMC/A.bin", false, true)]
    [InlineData("hdd0:+OPL", "VMC/readme.txt", false, false)]
    [InlineData("hdd0:+OPL", "VMC", false, false)]
    [InlineData("hdd0:+OPL", "ART", true, false)]
    [InlineData("hdd0:+OPL", "A.bin", false, false)]
    [InlineData("hdd0:+MEDIA", "a/VMC", true, false)]
    [InlineData("mc0:/", "VMC", true, false)]
    [InlineData("mc0:/", "VMC/A.bin", false, false)]
    public void ByItsPath(string place, string inner, bool folder, bool holds) =>
        Assert.Equal(holds, SavesRule.Holds(Place.Of(place)!.Value.Place, inner, folder ? [] : null));

    // Where a name is left out: what is in a VMC folder anywhere, off the cards.
    [Theory]
    [InlineData("hdd0:+OPL", "old/VMC", true, true)]
    [InlineData("mass0:/", "a/vmc/sub", true, true)]
    [InlineData("hdd0:+OPL", "VMC/readme.txt", false, true)]
    [InlineData("hdd0:+OPL", "old/VMC", false, false)]
    [InlineData("hdd0:+OPL", "VMC2/sub", true, false)]
    [InlineData("mc0:/", "VMC", true, false)]
    public void WhereANameLeftOutMayBeACard(string place, string inner, bool folder, bool hides) =>
        Assert.Equal(hides, SavesRule.MayHide(Place.Of(place)!.Value.Place, inner, folder));

    [Theory]
    [InlineData("", "VMC", true, true)]
    [InlineData("OPL", "VMC", true, true)]
    [InlineData("backup/VMC", "A.bin", false, true)]
    [InlineData("backup/VMC", "A.txt", false, false)]
    [InlineData("", "ART", true, false)]
    public void ByWhatIsInIt(string inner, string name, bool folder, bool holds) =>
        Assert.Equal(holds, SavesRule.Holds(CopyRig.Opl, inner, [new BayBrowseEntry(name, folder, 0, null)]));

    // What never goes without a copy: a memory card or a save by its name, its older version, its unfinished copy, and all in a VMC folder.
    [Theory]
    [InlineData("saves/Mcd001.ps2", true)]
    [InlineData("POPS/Crash/SLOT0.VMC", true)]
    [InlineData("ff.PSU", true)]
    [InlineData("a.max", true)]
    [InlineData("a.cbs", true)]
    [InlineData("a.mcd", true)]
    [InlineData("Mcd001.ps2.bak", true)]
    [InlineData("Mcd001.ps2.part", true)]
    [InlineData("Mcd001.ps2.PART.bak.Bak", true)]
    [InlineData("a/VMC/x.txt", true)]
    [InlineData("a/VMC/x/y", true)]
    [InlineData("ps2", false)]
    [InlineData("Mcd001.ps2.txt", false)]
    [InlineData("film.mkv.bak", false)]
    [InlineData("card.bin", false)]
    [InlineData("VMC", false)]
    public void ByItsNameOrItsFolder(string inner, bool may)
    {
        Assert.Equal(may, SavesRule.MayBeSaves(CopyRig.Opl, inner, 10, new HashSet<string>()));
        Assert.Equal(may, SavesRule.MayBeSaves(Place.Stick, inner, 10, new HashSet<string>()));
        Assert.Equal(inner, SavesRule.NamedBy(CopyRig.Opl, inner, 10, may ? "elsewhere" : inner.Contains('/', StringComparison.Ordinal) ? "a" : string.Empty));
    }

    // Every ending by a list of this test's own: none drops out of the rule's, or comes into it, without a word here.
    [Fact]
    public void ByEachEnding()
    {
        string[] endings =
        [
            ".cbs", ".gme", ".max", ".mc2", ".mcd", ".mcr", ".mcs", ".npo", ".ps2", ".psu", ".psv", ".sav", ".sps", ".srm", ".vm1", ".vm2", ".vmc", ".vme", ".vmp", ".xps",
        ];
        Assert.All(endings, ending => Assert.All(
            ["a" + ending, "x/A" + ending.ToUpperInvariant(), "a" + ending + ".bak", "a" + ending + ".part"],
            inner => Assert.True(SavesRule.MayBeSaves(Place.Stick, inner, 10, new HashSet<string>()), inner)));
        Assert.Equal(endings, SavesRule.SaveFiles.Order(StringComparer.Ordinal));
    }

    // OPL's cards wherever they were put, by a length no CD's image has; not a byte more or less.
    [Theory]
    [InlineData(8, 512)]
    [InlineData(8, 528)]
    [InlineData(16, 512)]
    [InlineData(16, 528)]
    [InlineData(32, 512)]
    [InlineData(32, 528)]
    [InlineData(64, 512)]
    [InlineData(64, 528)]
    public void ABinAsLongAsACardIsOne(int mb, int page)
    {
        var size = ((long)mb << 20) / 512 * page;
        Assert.NotEqual(0, size % 2352);
        foreach (var inner in new[] { "VMC old/SLES_544.39_0.bin", "a.BIN", "a.bin.bak", "x/a.bin.BAK.bak" })
        {
            Assert.True(SavesRule.MayBeSaves(Place.Stick, inner, size, new HashSet<string>()), inner);
            Assert.True(SavesRule.MayBeSaves(CopyRig.Opl, inner, size, new HashSet<string>()), inner);
            Assert.False(SavesRule.MayBeSaves(CopyRig.Opl, inner, size - 1, new HashSet<string>()), inner);
            Assert.False(SavesRule.MayBeSaves(CopyRig.Opl, inner, size + 1, new HashSet<string>()), inner);
            Assert.Equal(inner, SavesRule.NamedBy(CopyRig.Opl, inner, size, "elsewhere"));
        }

        Assert.False(SavesRule.MayBeSaves(CopyRig.Opl, "film.mkv", size, new HashSet<string>()));
        Assert.False(SavesRule.MayBeSaves(CopyRig.Opl, "a.bin.txt", size, new HashSet<string>()));
        Assert.True(SavesRule.MayHold(CopyRig.Opl, "VMC old", [new BayBrowseEntry("a.bin", false, (uint)size, null)]));
        Assert.False(SavesRule.MayHold(CopyRig.Opl, "VMC old", [new BayBrowseEntry("a.bin", false, (uint)size + 1, null)]));
    }

    // Nothing tells how long the whole of an unfinished copy was, so one of a .bin counts up to the length of the longest card, 64 MB with ECC.
    [Theory]
    [InlineData("SLES_544.39_0.bin.part", true)]
    [InlineData("a.BIN.PART", true)]
    [InlineData("x/a.bin.part.bak", true)]
    [InlineData("a.bin.bak.part", true)]
    [InlineData("film.mkv.part", false)]
    [InlineData("a.part.bin", false)]
    public void AnUnfinishedCopyOfABinIsOneUpToACardsLength(string inner, bool may)
    {
        const long Most = 66L << 20;
        Assert.All([0, 5 << 20, Most - 1], size => Assert.Equal(may, SavesRule.MayBeSaves(Place.Stick, inner, size, new HashSet<string>())));
        Assert.False(SavesRule.MayBeSaves(Place.Stick, inner, Most + 1, new HashSet<string>()));
    }

    // The way out for a file that is no card is another name: told only where that helps.
    [Theory]
    [InlineData("fw.bin", 8 << 20, true)]
    [InlineData("fw.BIN.bak", 8 << 20, true)]
    [InlineData("fw.bin", 5 << 20, false)]
    [InlineData("fw.bin.part", 8 << 20, false)]
    [InlineData("a.ps2", 8 << 20, false)]
    [InlineData("VMC/a.bin", 8 << 20, false)]
    [InlineData("SAVE/a.bin", 8 << 20, false)]
    public void ItsLengthAloneMakesItOne(string inner, long size, bool alone) =>
        Assert.Equal(alone, SavesRule.CountsByLength(Place.Stick, inner, size, SavesRule.SaveFolders(["SAVE/icon.sys"])));

    // Beside an icon.sys a file is a save's only where it could have come off a card, the largest of which has 64 MB.
    [Theory]
    [InlineData(64L << 20, true)]
    [InlineData((64L << 20) + 1, false)]
    [InlineData(uint.MaxValue, false)]
    public void BesideAnIconSysOnlyWhatFitsOnACardCounts(long size, bool may)
    {
        Assert.Equal(may, SavesRule.MayBeSaves(Place.Stick, "SMS/film.mkv", size, SavesRule.SaveFolders(["SMS/icon.sys"])));

        // A name that tells counts at any length.
        Assert.True(SavesRule.MayBeSaves(Place.Stick, "SMS/a.ps2", size, SavesRule.SaveFolders(["SMS/icon.sys"])));
    }

    // A save as a folder of its own, by its icon.sys; not on a card, where the Files tab deletes none and apps have one too.
    [Fact]
    public void ByAnIconSysBesideIt()
    {
        var folders = SavesRule.SaveFolders(["SAVE/ICON.SYS", "SAVE/data", "SAVE/sub/deep", "other/icon.sys.txt", "top"]);
        Assert.Equal(["SAVE"], folders);
        Assert.True(SavesRule.MayBeSaves(Place.Stick, "SAVE/data", 10, folders));
        Assert.True(SavesRule.MayBeSaves(CopyRig.Opl, "save/ICON.SYS", 10, folders));
        Assert.False(SavesRule.MayBeSaves(Place.Stick, "SAVE/sub/deep", 10, folders));
        Assert.False(SavesRule.MayBeSaves(Place.Stick, "other/a", 10, folders));
        Assert.False(SavesRule.MayBeSaves(Place.Stick, "top", 10, folders));
        Assert.True(SavesRule.MayBeSaves(Place.Stick, "top", 10, SavesRule.SaveFolders(["icon.sys"])));
        Assert.False(SavesRule.MayBeSaves(Place.Of("mc0:/")!.Value.Place, "SAVE/data", 10, folders));

        // Its folder names it, unless that is the one looked at, or its own name tells.
        Assert.Equal(("SAVE", "SAVE/data", "SAVE/a.psu"), (SavesRule.NamedBy(Place.Stick, "SAVE/data", 10, string.Empty), SavesRule.NamedBy(Place.Stick, "SAVE/data", 10, "SAVE"), SavesRule.NamedBy(Place.Stick, "SAVE/a.psu", 10, string.Empty)));
    }

    [Theory]
    [InlineData("saves", "Mcd001.ps2", true)]
    [InlineData("BESLES-50330RESI", "icon.sys", true)]
    [InlineData("backup/VMC", "A.bin", true)]
    [InlineData("backup", "A.bin", false)]
    public void ByWhatAFolderLists(string inner, string name, bool holds) =>
        Assert.Equal(holds, SavesRule.MayHold(CopyRig.Opl, inner, [new BayBrowseEntry("x", false, 0, null), new BayBrowseEntry(name, false, 0, null)]));
}
