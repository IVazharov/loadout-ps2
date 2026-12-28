using Loadout.Images;

namespace Loadout.Core;

public class UserFacingTextTests
{
    [Fact]
    public void KnownFailuresUseOneSentenceAndDropAStack()
    {
        Assert.Equal(UserFacingText.UnsupportedMultiTrack, UserFacingText.Describe(ImageLimits.MultiTrack));

        var log = new OperationLog();
        log.Add("System.IO.IOException: Unsupported multi-track image.\n   at Loadout.Images.Scan.Run()\n   at Scan.Run()");
        var line = Assert.Single(log.Recent);
        Assert.Equal(UserFacingText.UnsupportedMultiTrack, line);
        Assert.DoesNotContain("at ", line, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", line, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnknownFailureKeepsItsFirstLineUpTo300Characters()
    {
        Assert.Equal("The operation finished with no detail.", UserFacingText.Describe("  "));
        Assert.Equal("Disk full.", UserFacingText.Describe("Disk full.\r\nsecond line"));
        Assert.Equal(300, UserFacingText.Describe(new string('x', 400)).Length);
    }

    // "That frees 8 / MB": a number and its unit stay on one line wherever Loadout shows them.
    [Fact]
    public void ANumberAndItsUnitStayOnOneLine()
    {
        Assert.Equal("That frees 8\u00A0MB for other games' cards. 1.40\u00A0GB, 184\u00A0KB.", UserFacingText.KeepPathsWhole("That frees 8 MB for other games' cards. 1.40 GB, 184 KB."));
        Assert.Equal("4 GBs, no MB and 3 KBX", UserFacingText.KeepPathsWhole("4 GBs, no MB and 3 KBX"));
    }

    [Fact]
    public void APathOrALinkInATextIsNotBrokenAfterASlash()
    {
        // U+2060 WORD JOINER after each slash: "PS2_HDD/" and "PS2BBL.ELF" stay on one line.
        Assert.Equal("in place of PS2_HDD/\u2060PS2BBL.ELF; Restore", UserFacingText.KeepPathsWhole("in place of PS2_HDD/PS2BBL.ELF; Restore"));
        Assert.Equal("https:/\u2060/\u2060github.com/\u2060owner/\u2060app.", UserFacingText.KeepPathsWhole("https://github.com/owner/app."));
        Assert.Equal("No path here.", UserFacingText.KeepPathsWhole("No path here."));
        // Done once only, and a slash before a space or at the end is left as it is.
        Assert.Equal("a/\u2060b", UserFacingText.KeepPathsWhole(UserFacingText.KeepPathsWhole("a/b")));
        Assert.Equal("this / that/", UserFacingText.KeepPathsWhole("this / that/"));
        Assert.Equal(string.Empty, UserFacingText.KeepPathsWhole(string.Empty));
    }
}
