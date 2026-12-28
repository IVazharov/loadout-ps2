using System.Text;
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

    // H-I2: only what changes is written, in the file's own bytes.
    [Theory]
    [InlineData("title=NHDDL\r\nargv1=-mode=mmce\r\nboot=old.elf\r\nDeveloper=pcm720", "NHDDL 1.2.2", false, "nhddl.elf", "title=NHDDL 1.2.2\r\nargv1=-mode=mmce\r\nboot=nhddl.elf\r\nDeveloper=pcm720")]
    [InlineData("# mine\nboot = nhddl.elf \n\n  title=NHDDL\nno equals here\n", "NHDDL", false, "nhddl.elf", "# mine\nboot = nhddl.elf \n\n  title=NHDDL\nno equals here\n")]
    [InlineData("title=Caf\u00E9\nboot=A.ELF\n", "Another", true, "B.ELF", "title=Caf\u00E9\nboot=B.ELF\n")]
    [InlineData("\u00EF\u00BB\u00BFtitle=X\nboot=A.ELF\n", "X", false, "B.ELF", "\u00EF\u00BB\u00BFtitle=X\nboot=B.ELF\n")]
    [InlineData("title=1\ntitle=2\nboot=A.ELF", "3", false, "A.ELF", "title=1\ntitle=3\nboot=A.ELF")]
    [InlineData("developer=me\r\nboot=A.ELF", "New", true, "A.ELF", "developer=me\r\nboot=A.ELF\r\ntitle=New\r\n")]
    [InlineData("", "New", false, "A.ELF", "title=New\nboot=A.ELF\n")]
    public void AnUpdateChangesOnlyTheTitleAndTheProgram(string old, string title, bool keepTitle, string boot, string now) =>
        Assert.Equal(now, Encoding.Latin1.GetString(AppTitleConfig.Update(Encoding.Latin1.GetBytes(old), title, keepTitle, boot)));

    [Fact]
    public void ANewTitleIsWrittenInUtf8()
    {
        var now = AppTitleConfig.Update("title=A\nboot=A.ELF\n"u8.ToArray(), "\u00C9tude \u65E5", false, "A.ELF");

        Assert.Equal("title=\u00C9tude \u65E5\nboot=A.ELF\n", Encoding.UTF8.GetString(now));
        Assert.Throws<ArgumentException>(() => AppTitleConfig.Update("title=A\nboot=A.ELF\n"u8.ToArray(), "two\nlines", false, "A.ELF"));
    }

    // H-M2: OPL skips a UTF-8 byte order mark, as Notepad writes one.
    [Fact]
    public void AByteOrderMarkHidesNoApp() => Assert.Equal(("wLaunchELF", "BOOT.ELF"), AppTitleConfig.Read("\uFEFFtitle=wLaunchELF\nboot=BOOT.ELF\n"));
}
