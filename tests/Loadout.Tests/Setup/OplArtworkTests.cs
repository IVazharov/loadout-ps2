using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

/// <summary>OPL shows no artwork until its Cover Art is on: said only where the file OPL reads says so.</summary>
public sealed class OplArtworkTests
{
    private const string OnDisk = "hdd0:+OPL/conf_opl.cfg";

    [Theory]
    [InlineData("enable_coverart=0\r\n", true)]
    [InlineData("enable_coverart=1\r\n", false)]
    [InlineData("enable_coverart=0\r\nenable_coverart=1\r\n", false)]
    [InlineData("scrolling=1\r\n", true)]
    [InlineData("scrolling=1\r\nenable_coverart=\r\n", true)]
    public void ByTheFileOplReads(string text, bool off) => Assert.Equal(off, OplArtwork.IsOff(Snapshot(FileOf(OnDisk, text))));

    [Fact]
    public void ByOplsOwnDefaults()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "Setup", "SetupFixtures");
        foreach (var name in new[] { "conf_opl-1.1.cfg", "conf_opl-1.2.cfg" })
        {
            Assert.True(OplArtwork.IsOff(Snapshot(new SetupFile(OnDisk, File.ReadAllBytes(Path.Combine(folder, name)), false, false, null))), name);
        }
    }

    // The memory card's file comes first: the one on the disk says nothing then.
    [Fact]
    public void TheMemoryCardsFileComesFirst() =>
        Assert.False(OplArtwork.IsOff(Snapshot(FileOf(OnDisk, "enable_coverart=0\r\n"), FileOf("mc0:/OPL/conf_opl.cfg", "enable_coverart=1\r\n")) with { Card1 = true, Card1HasOplFolder = true }));

    [Fact]
    public void WithoutAFileLoadoutCanReadNothingIsSaid()
    {
        Assert.False(OplArtwork.IsOff(Snapshot()));
        Assert.False(OplArtwork.IsOff(Snapshot(new SetupFile(OnDisk, null, false, false, "The disk couldn't read it."))));
    }
}
