using Loadout.Bay;

namespace Loadout.Apps;

public sealed class AppTitleConfigTests
{
    [Theory]
    [InlineData("title=wLaunchELF\nboot=BOOT.ELF\n")]
    [InlineData("title=wLaunchELF\r\nboot=BOOT.ELF\r\n")]
    [InlineData("boot=BOOT.ELF\ntitle=wLaunchELF")]
    public void TheTitleAndTheElfAreRead(string text) => Assert.Equal(("wLaunchELF", "BOOT.ELF"), AppTitleConfig.Read(text));

    [Theory]
    [InlineData("title=wLaunchELF\n")]
    [InlineData("boot=BOOT.ELF\n")]
    [InlineData("title=\nboot=BOOT.ELF\n")]
    [InlineData("")]
    public void WithoutBothThereIsNoApp(string text) => Assert.Null(AppTitleConfig.Read(text));

    [Fact]
    public void ItIsWrittenAsOplReadsLoadoutBays() =>
        Assert.Equal(BayUpgrade.HardDiskTitleConfig, AppTitleConfig.Write("Loadout Bay for PS2", BayUpgrade.HardDiskElfName));

    [Theory]
    [InlineData("")]
    [InlineData("Two\nlines")]
    [InlineData("A title far too long for OPL's Apps tab to show, at more than sixty-four letters")]
    public void ATitleOplCantShowIsRefused(string title) =>
        Assert.Throws<ArgumentException>(() => AppTitleConfig.Write(title, "BOOT.ELF"));

    [Fact]
    public void AnElfNameAPathCantCarryIsRefused() =>
        Assert.Throws<ArgumentException>(() => AppTitleConfig.Write("wLaunchELF", "sub/BOOT.ELF"));
}
