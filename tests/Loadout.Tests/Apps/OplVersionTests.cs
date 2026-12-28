namespace Loadout.Apps;

/// <summary>
/// The rule from what an OPL's file holds to what Loadout knows of it: a strict version (OPL 1.1, a 1.2 beta of OPL's
/// own master, a later release), with the new Default Menu numbering from Beta-2109 and HDD (GPT/MBR) from Beta-2194,
/// the strings of those features in the file agreeing; any other OPL Loadout doesn't know.
/// </summary>
public sealed class OplVersionTests
{
    private static OplVersion? Of(string version, bool readsBdmHdd = false, bool hasBdmIndex = false) =>
        OplVersion.Of(new OplElfFacts(version, readsBdmHdd, hasBdmIndex));

    private static string Beta(int revision) => "v1.2.0-Beta-" + revision + "-b3a2199";

    [Fact]
    public void OplOnePointOneIsKnownWithTheOldNumberingAndNoBdmHdd()
    {
        Assert.Equal(new OplVersion("OPL 1.1", "1.1.0", Is11: true, NewNumbering: false, HasBdmHdd: false), Of("v1.1.0"));

        // Strings of features 1.1 doesn't have tell another OPL that took its version.
        Assert.Null(Of("v1.1.0", readsBdmHdd: true));
        Assert.Null(Of("v1.1.0", hasBdmIndex: true));
    }

    [Fact]
    public void ABetaIsKnownByItsRevision()
    {
        Assert.Equal(new OplVersion("OPL 1.2 beta 2271", "1.2 beta 2271", Is11: false, NewNumbering: true, HasBdmHdd: true), Of(Beta(2271), true, true));
        Assert.Equal(new OplVersion("OPL 1.2 beta 2169", "1.2 beta 2169", Is11: false, NewNumbering: true, HasBdmHdd: false), Of("v1.2.0-Beta-2169-5a3ef8a", hasBdmIndex: true));
        Assert.Equal(new OplVersion("OPL 1.2 beta 2050", "1.2 beta 2050", Is11: false, NewNumbering: false, HasBdmHdd: false), Of(Beta(2050)));
    }

    [Theory]
    // The old numbering up to Beta-2104, the last build of OPL's master without it; the new from Beta-2109, the first
    // with it (2105 to 2108 were never built on master); the file's BdmIndex agreeing.
    [InlineData(2104, false, false)]
    [InlineData(2109, true, true)]
    public void TheNumberingGoesByTheRevisionWhenTheFileAgrees(int revision, bool hasBdmIndex, bool newNumbering)
    {
        Assert.Equal(newNumbering, Of(Beta(revision), hasBdmIndex: hasBdmIndex)!.NewNumbering);
    }

    [Theory]
    [InlineData(2104, true)]
    [InlineData(2105, false)]
    [InlineData(2108, false)]
    [InlineData(2108, true)]
    [InlineData(2109, false)]
    public void ARevisionNoMasterBuildHasOrAFileThatDisagreesOnTheNumberingIsUnknown(int revision, bool hasBdmIndex)
    {
        Assert.Null(Of(Beta(revision), hasBdmIndex: hasBdmIndex));
    }

    [Theory]
    // Without HDD (GPT/MBR) up to Beta-2189, the last build of master without it; with it from Beta-2194, the first
    // with it (2190 to 2193 were never built on master); the file's enable_bdm_hdd agreeing.
    [InlineData(2189, false, false)]
    [InlineData(2194, true, true)]
    public void BdmHddGoesByTheRevisionWhenTheFileAgrees(int revision, bool readsBdmHdd, bool hasBdmHdd)
    {
        Assert.Equal(hasBdmHdd, Of(Beta(revision), readsBdmHdd, hasBdmIndex: true)!.HasBdmHdd);
    }

    [Theory]
    [InlineData(2189, true)]
    [InlineData(2190, false)]
    [InlineData(2193, false)]
    [InlineData(2193, true)]
    [InlineData(2194, false)]
    public void ARevisionNoMasterBuildHasOrAFileThatDisagreesOnBdmHddIsUnknown(int revision, bool readsBdmHdd)
    {
        Assert.Null(Of(Beta(revision), readsBdmHdd, hasBdmIndex: true));
    }

    [Theory]
    [InlineData("v1.2.0-Beta-1996-b6717a8-dirty")]
    [InlineData("v1.2.0-Beta-DB-2203-aa531a8")]
    [InlineData("v1.1.0-Beta-DB-2045-7394c75")]
    [InlineData("v1.2.0-Beta-2271-b3a2199-foobar")]
    [InlineData("v1.2.0-Beta-2271-B3A2199")]
    [InlineData("v1.2.0-Beta-2271-b3a219")]
    [InlineData("v1.2.0-Beta-2271-b3a21990")]
    [InlineData("v1.2.0-Beta-02271-b3a2199")]
    [InlineData("v1.2.0-beta-2271-b3a2199")]
    [InlineData("v1.3.0-Beta-2271-b3a2199")]
    [InlineData("v1.0.0")]
    [InlineData("v1.0.0-rc1")]
    [InlineData("v1.1.1")]
    [InlineData("v1.2")]
    [InlineData("1.2.0")]
    [InlineData("v01.2.0")]
    [InlineData("")]
    public void AForkADailyBuildOrAnyOtherVersionIsUnknown(string version)
    {
        // A fork's -dirty or own suffix, a daily build's "Beta-DB-", a hash of another shape, OPL 1.0, a release candidate.
        Assert.Null(Of(version, true, true));
        Assert.Null(Of(version));
    }

    [Fact]
    public void AReleaseFromOnePointTwoOnNumbersNewAndHasBdmHddByItsFile()
    {
        Assert.Equal(new OplVersion("OPL 1.2", "1.2.0", Is11: false, NewNumbering: true, HasBdmHdd: true), Of("v1.2.0", true, true));
        Assert.Equal(new OplVersion("OPL 1.3.1", "1.3.1", Is11: false, NewNumbering: true, HasBdmHdd: false), Of("v1.3.1", hasBdmIndex: true));
        Assert.Null(Of("v1.2.0", readsBdmHdd: true));
    }

    [Fact]
    public void NoFactsGiveNone() => Assert.Null(OplVersion.Of(null));
}
