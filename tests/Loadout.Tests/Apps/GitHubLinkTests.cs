namespace Loadout.Apps;

public sealed class GitHubLinkTests
{
    [Theory]
    [InlineData("https://github.com/israpps/PlayStation2-Basic-BootLoader", "israpps/PlayStation2-Basic-BootLoader")]
    [InlineData("https://github.com/israpps/PlayStation2-Basic-BootLoader/", "israpps/PlayStation2-Basic-BootLoader")]
    [InlineData("https://github.com/israpps/PlayStation2-Basic-BootLoader/releases", "israpps/PlayStation2-Basic-BootLoader")]
    [InlineData("https://github.com/israpps/PlayStation2-Basic-BootLoader/releases/tag/v1.2.0", "israpps/PlayStation2-Basic-BootLoader")]
    [InlineData("https://github.com/israpps/wLaunchELF_ISR/releases/download/latest/BOOT.ELF", "israpps/wLaunchELF_ISR")]
    [InlineData("https://github.com/pcm720/nhddl.git", "pcm720/nhddl")]
    [InlineData("https://www.github.com/pcm720/nhddl", "pcm720/nhddl")]
    [InlineData("http://github.com/pcm720/nhddl?tab=readme-ov-file#nhddl", "pcm720/nhddl")]
    [InlineData("HTTPS://GitHub.com/pcm720/nhddl", "pcm720/nhddl")]
    [InlineData("github.com/pcm720/nhddl", "pcm720/nhddl")]
    [InlineData("www.github.com/pcm720/nhddl/tree/main", "pcm720/nhddl")]
    [InlineData("  pcm720/nhddl  ", "pcm720/nhddl")]
    [InlineData("ps2homebrew/Open-PS2-Loader", "ps2homebrew/Open-PS2-Loader")]
    [InlineData("sync-on-luma/xebplus-neutrino-loader-plugin", "sync-on-luma/xebplus-neutrino-loader-plugin")]
    [InlineData("glampert/quake2-ps2.git", "glampert/quake2-ps2")]
    public void ALinkInAnyCommonFormNamesItsProject(string link, string repository) =>
        Assert.Equal(repository, GitHubLink.TryParse(link));

    [Theory]
    [InlineData("")]
    [InlineData("nhddl")]
    [InlineData("https://github.com/pcm720")]
    [InlineData("https://gitlab.com/pcm720/nhddl")]
    [InlineData("https://github.com.evil.example/pcm720/nhddl")]
    [InlineData("https://notgithub.com/pcm720/nhddl")]
    [InlineData("pcm720/nhddl/releases")]
    [InlineData("-bad/nhddl")]
    [InlineData("pcm720/..")]
    [InlineData("pcm 720/nhddl")]
    [InlineData("C:\\PS2\\nhddl")]
    public void AnythingElseIsNoProject(string link) =>
        Assert.Null(GitHubLink.TryParse(link));

    [Theory]
    [InlineData("https://github.com/israpps/PlayStation2-Basic-BootLoader/releases/tag/latest", "latest")]
    [InlineData("github.com/pcm720/nhddl/releases/tag/v1.2.2?expanded=true", "v1.2.2")]
    [InlineData("https://www.github.com/pcm720/nhddl/releases/tag/v1.0%2Bbuild/", "v1.0+build")]
    [InlineData("https://github.com/pcm720/nhddl/releases", null)]
    [InlineData("https://github.com/pcm720/nhddl", null)]
    [InlineData("pcm720/nhddl", null)]
    [InlineData("https://gitlab.com/pcm720/nhddl/releases/tag/v1.2.2", null)]
    public void ALinkToAReleaseNamesItsTag(string link, string? tag) =>
        Assert.Equal(tag, GitHubLink.Tag(link));

    [Fact]
    public void TheLinksNoteSaysWhatIsWrongAsItIsTyped()
    {
        KnownApp[] followed = [FollowedApps.Preset("israpps/PlayStation2-Basic-BootLoader", "PS2BBL", FollowMode.Every, "PS2BBL.7z", "PS2BBL/PS2_HDD/PS2BBL.ELF")];

        Assert.Equal(new LinkCheck(null, string.Empty, false, null), GitHubLink.Check("  ", followed));
        // Muted while it is typed.
        Assert.Equal(
            new LinkCheck(null, "That isn't a GitHub project's address. Open the app's page on github.com and copy the address from the browser.", false, null),
            GitHubLink.Check("nhddl", followed));
        // An app Loadout knows: Next opens its versions.
        Assert.Equal(new LinkCheck("PCM720/NHDDL", "Loadout already knows this app as NHDDL. Next opens its versions.", false, KnownApps.Nhddl), GitHubLink.Check("https://github.com/PCM720/NHDDL", followed));
        Assert.Equal("Loadout already knows this app as Open PS2 Loader. Next opens its versions.", GitHubLink.Check("ps2homebrew/Open-PS2-Loader", followed).Note);
        // One with no versions to choose: Next shows it.
        Assert.Equal(
            new LinkCheck("ps2homebrew/wLaunchELF", "Loadout already knows this app as wLaunchELF. It has no versions to choose; Next shows it on the page.", false, KnownApps.WLaunchElf),
            GitHubLink.Check("https://github.com/ps2homebrew/wLaunchELF", followed));
        Assert.Equal(
            new LinkCheck("israpps/PlayStation2-Basic-BootLoader", "Loadout already knows this app as PS2BBL. Next opens its versions.", false, followed[0]),
            GitHubLink.Check("github.com/israpps/PlayStation2-Basic-BootLoader/releases", followed));
        // Loadout's own: amber, and Next off.
        Assert.Equal(new LinkCheck(null, "That's Loadout's own project. Loadout Bay is already on this page.", true, null), GitHubLink.Check("https://github.com/IVazharov/loadout-ps2/releases", followed));
        Assert.Equal(new LinkCheck("israpps/wLaunchELF_ISR", string.Empty, false, null), GitHubLink.Check("https://github.com/israpps/wLaunchELF_ISR", followed));
    }

    [Theory]
    [InlineData("https://github.com/israpps/wLaunchELF_ISR", "https://github.com/israpps/wLaunchELF_ISR")]
    [InlineData("  github.com/pcm720/nhddl/releases/tag/v1.2.2\r\n", "github.com/pcm720/nhddl/releases/tag/v1.2.2")]
    [InlineData("pcm720/nhddl", "")]
    [InlineData("https://gitlab.com/pcm720/nhddl", "")]
    [InlineData("Some notes about https://github.com/pcm720/nhddl", "")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void TheLinkBoxStartsWithAGitHubProjectsAddressFromTheClipboardOnly(string? clipboard, string start) =>
        Assert.Equal(start, GitHubLink.FromClipboard(clipboard));
}
