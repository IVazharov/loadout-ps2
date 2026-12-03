namespace Loadout.Apps;

public sealed class AppFollowTests
{
    private static readonly string Elf = new('c', 64);

    private static AppFollowRecord Kept() =>
        new("pcm720/nhddl", FollowMode.Keep("v1.2.0"), "v1.2.0", new DateTimeOffset(2025, 11, 13, 20, 34, 48, TimeSpan.Zero), "nhddl-v1.2.0.zip", "nhddl.elf", 361_429, Elf)
        {
            AppId = "nhddl",
        };

    [Fact]
    public void ItIsWrittenAsPlainKeyValueLines() =>
        Assert.Equal(
            "github=pcm720/nhddl\napp=nhddl\nfollow=keep\nrelease=v1.2.0\npublished=2025-11-13T20:34:48Z\nfile=nhddl-v1.2.0.zip\nprogram=nhddl.elf\nsize=361429\nsha256=" + Elf + "\n",
            AppFollow.Write(Kept()));

    [Theory]
    [InlineData("../..")]
    [InlineData("a b/c")]
    [InlineData("-x/app")]
    [InlineData("https://github.com/pcm720/nhddl")]
    [InlineData("pcm720/nhddl/releases")]
    public void ARecordWhoseProjectIsntAGitHubProjectIsNoRecord(string github) =>
        Assert.Null(AppFollow.Read(AppFollow.Write(Kept()).Replace("github=pcm720/nhddl", "github=" + github, StringComparison.Ordinal)));

    [Fact]
    public void ACopyPutThereFromThisPcHasALoadoutCfgThatNamesNoRelease()
    {
        Assert.Null(AppFollow.Read(AppFollow.WriteNone()));
        Assert.DoesNotContain("=", AppFollow.WriteNone(), StringComparison.Ordinal);
    }

    [Fact]
    public void WhatIsWrittenIsReadBack()
    {
        var read = AppFollow.Read(AppFollow.Write(Kept()));

        Assert.Equal(Kept(), read);
        Assert.Equal("1.2.0", read!.Version);
        Assert.Equal(FollowMode.Keep("v1.2.0"), read.Mode);
    }

    [Fact]
    public void ARollingBuildsVersionIsTheDayItWasPublished()
    {
        var text = "github=ps2homebrew/Open-PS2-Loader\r\napp=opl-1.2-beta\r\nfollow=every\r\nrelease=latest\r\npublished=2026-11-26T15:02:03Z\r\nfile=OPNPS2LD.ELF\r\nprogram=\r\nsize=1400000\r\nsha256=" + Elf + "\r\n";

        var read = AppFollow.Read(text)!;

        Assert.Equal(FollowMode.Every, read.Mode);
        Assert.Equal("2026-11-26", read.Version);
        Assert.Equal(string.Empty, read.Program);
    }

    [Theory]
    [InlineData("follow=every\nrelease=latest\nsha256=" + "cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc")]
    [InlineData("github=pcm720/nhddl\nfollow=sometimes\nrelease=v1.2.0\nsha256=cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc")]
    [InlineData("github=pcm720/nhddl\nfollow=stable\nrelease=v1.2.0\nsha256=not-a-hash")]
    [InlineData("github=nhddl\nfollow=stable\nrelease=v1.2.0\nsha256=cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc")]
    [InlineData("github=pcm720/nhddl\nfollow=stable\nsha256=cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc")]
    [InlineData("")]
    public void AFileWithoutWhatLoadoutNeedsIsNotRead(string text) => Assert.Null(AppFollow.Read(text));

    [Fact]
    public void UnknownKeysAndMissingDetailsDontStopItBeingRead()
    {
        var read = AppFollow.Read("# kept by Loadout\nflavour=mint\ngithub=pcm720/nhddl\nfollow=stable\nrelease=v1.2.2\nsha256=" + Elf.ToUpperInvariant() + "\n");

        Assert.NotNull(read);
        Assert.Null(read.AppId);
        Assert.Equal(Elf, read.Sha256);
        Assert.Equal(0, read.Size);
        Assert.Equal("1.2.2", read.Version);
    }

    [Fact]
    public void AValueOnTwoLinesCantBeWritten() =>
        Assert.Throws<ArgumentException>(() => AppFollow.Write(Kept() with { File = "a\nb.zip" }));

    [Fact]
    public void ADownloadedReleaseGivesItsRecord()
    {
        var asset = new Loadout.Drives.LoaderAsset("OPNPS2LD-v1.1.0.7z", new Uri("https://github.com/x"), 1_238_940, new string('d', 64));
        var release = new AppRelease(KnownApps.Opl11, "1.1.0", new DateTimeOffset(2021, 9, 9, 19, 8, 6, TimeSpan.Zero), asset);

        var record = AppFollow.For(release, "v1.1.0", FollowMode.Keep("v1.1.0"), "OPNPS2LD-v1.1.0/OPNPS2LD.ELF", Elf);

        Assert.Equal(
            new AppFollowRecord("ps2homebrew/Open-PS2-Loader", FollowMode.Keep("v1.1.0"), "v1.1.0", release.Published, "OPNPS2LD-v1.1.0.7z", "OPNPS2LD-v1.1.0/OPNPS2LD.ELF", 1_238_940, Elf) { AppId = "opl-1.1" },
            record);
    }

    [Fact]
    public void AKeptCopysRecordNeverNamesAnotherReleaseThanTheOneItKeeps()
    {
        var asset = new Loadout.Drives.LoaderAsset("nhddl-v1.2.2.zip", new Uri("https://github.com/x"), 363_443, new string('d', 64));
        var release = new AppRelease(KnownApps.Nhddl, "1.2.2", new DateTimeOffset(2026, 4, 5, 15, 50, 56, TimeSpan.Zero), asset);

        // Kept on 1.2.0 but put on the PS2 as 1.2.2, the file would read back as kept on 1.2.2.
        Assert.Throws<ArgumentException>(() => AppFollow.For(release, "v1.2.2", FollowMode.Keep("v1.2.0"), "nhddl.elf", Elf));
        Assert.Equal(FollowMode.Keep("v1.2.2"), AppFollow.For(release, "v1.2.2", FollowMode.Keep("v1.2.2"), "nhddl.elf", Elf).Mode);
    }
}
