using System.Text.Json;
using Loadout.Updates;

namespace Loadout.Apps;

public sealed class ReleaseProgramsTests
{
    private const string Repository = "israpps/PlayStation2-Basic-BootLoader";

    private static ListedRelease Release(string json, string tag)
    {
        using var document = JsonDocument.Parse(json);
        return AppVersions.List(Repository, document.RootElement, FollowedApps.ForProject(Repository)).ForTag(tag)!;
    }

    [Fact]
    public async Task EveryProgramInTheReleasesElfsAndArchivesIsFoundAndNoneChosenWhenThereAreSeveral()
    {
        var zip = AppProgramsTests.Ps2bbl();
        var elf = AppFixtures.Elf(2000, 77);
        var json = AppFixtures.Releases(Repository, ("latest", "2026-02-11T15:58:48Z", true, [("PS2BBL.zip", zip, true), ("EXTRA.ELF", elf, true), ("notes.txt", [1], true)]));
        var github = new AppFixtures.GitHub();
        github.Answers[AppFixtures.AssetUrl(Repository, "latest", "PS2BBL.zip")] = zip;
        github.Answers[AppFixtures.AssetUrl(Repository, "latest", "EXTRA.ELF")] = elf;
        using var http = new HttpClient(github);

        var found = await ReleasePrograms.FindAsync(http, "0.12.0", Release(json, "latest"), null, null, CancellationToken.None);

        Assert.Null(found.Chosen);
        Assert.Equal(6, found.Programs.Count);
        Assert.Equal(("EXTRA.ELF", string.Empty), (found.Programs[0].Source, found.Programs[0].Path));
        Assert.Equal("PS2BBL.zip", found.Programs[4].Source);
        Assert.Equal("PS2BBL.zip", found.Programs[4].Asset!.Name);
        Assert.False(found.Programs[4].Unchecked);
        // The text file isn't one Loadout looks in.
        Assert.Equal(2, github.Asked.Count);
    }

    [Fact]
    public async Task TheOnlyProgramIsChosen()
    {
        var elf = AppFixtures.Elf(2000, 77);
        var json = AppFixtures.Releases(Repository, ("v1.0.0", "2026-01-01T00:00:00Z", false, [("APP.ELF", elf, true)]));
        var github = new AppFixtures.GitHub();
        github.Answers[AppFixtures.AssetUrl(Repository, "v1.0.0", "APP.ELF")] = elf;
        using var http = new HttpClient(github);

        var found = await ReleasePrograms.FindAsync(http, "0.12.0", Release(json, "v1.0.0"), null, null, CancellationToken.None);

        Assert.Same(found.Programs[0], found.Chosen);
        Assert.Equal(elf, found.Chosen!.Elf);
    }

    [Fact]
    public async Task AFileWithoutGitHubsSha256IsTakenWhenItDownloadsWholeAndIsAPs2Program()
    {
        var elf = AppFixtures.Elf(2000, 77);
        var json = AppFixtures.Releases(Repository, ("v1.2.0", "2023-10-05T16:29:09Z", false, [("APP.ELF", elf, false)]));
        var github = new AppFixtures.GitHub();
        github.Answers[AppFixtures.AssetUrl(Repository, "v1.2.0", "APP.ELF")] = elf;
        using var http = new HttpClient(github);
        var release = Release(json, "v1.2.0");

        var found = await ReleasePrograms.FindAsync(http, "0.12.0", release, null, null, CancellationToken.None);

        Assert.True(found.Chosen!.Unchecked);
        Assert.True(release.Unchecked);

        // A download of another size than GitHub's isn't taken.
        github.Answers[AppFixtures.AssetUrl(Repository, "v1.2.0", "APP.ELF")] = elf[..1999];
        var error = await Assert.ThrowsAsync<GitHubFileCheckException>(() => ReleasePrograms.FindAsync(http, "0.12.0", release, null, null, CancellationToken.None));
        Assert.Equal(("APP.ELF", true), (error.FileName, error.BySize));
    }

    [Fact]
    public async Task AFileThatDoesntMatchGitHubsSha256IsNeverTaken()
    {
        var elf = AppFixtures.Elf(2000, 77);
        var json = AppFixtures.Releases(Repository, ("v1.0.0", "2026-01-01T00:00:00Z", false, [("APP.ELF", elf, true)]));
        var github = new AppFixtures.GitHub();
        github.Answers[AppFixtures.AssetUrl(Repository, "v1.0.0", "APP.ELF")] = AppFixtures.Elf(2000, 78);
        using var http = new HttpClient(github);

        var error = await Assert.ThrowsAsync<GitHubFileCheckException>(() => ReleasePrograms.FindAsync(http, "0.12.0", Release(json, "v1.0.0"), null, null, CancellationToken.None));

        Assert.Equal(("APP.ELF", false), (error.FileName, error.BySize));
    }

    [Fact]
    public async Task AnUpdateTakesTheFileWithTheSameNameExceptTheNumbersAndTheProgramAtTheSamePlace()
    {
        var zip = AppProgramsTests.Ps2bbl("PS2BBL[20-03-2026]-[e1f2a3b]", seed: 10);
        var json = AppFixtures.Releases(Repository, ("v1.3.0", "2026-03-20T00:00:00Z", false,
            [("PS2BBL-v1.3.0.zip", zip, true), ("PS2BBL_KELF-v1.3.0.zip", AppFixtures.Zip(("x", [1])), true), ("OTHER.ELF", AppFixtures.Elf(900, 3), true)]));
        var github = new AppFixtures.GitHub();
        github.Answers[AppFixtures.AssetUrl(Repository, "v1.3.0", "PS2BBL-v1.3.0.zip")] = zip;
        using var http = new HttpClient(github);

        var found = await ReleasePrograms.FindAsync(
            http, "0.12.0", Release(json, "v1.3.0"), "PS2BBL-v1.2.0.zip", "PS2BBL[05-10-2023]-[a063bb3]/PS2_HDD/PS2BBL.ELF", CancellationToken.None);

        Assert.Equal("PS2BBL[20-03-2026]-[e1f2a3b]/PS2_HDD/PS2BBL.ELF", found.Chosen!.Path);
        // Only the matching file was downloaded.
        Assert.Equal([AppFixtures.AssetUrl(Repository, "v1.3.0", "PS2BBL-v1.3.0.zip")], github.Asked);
    }

    [Fact]
    public async Task AnUpdateWhoseFileOrProgramIsntFoundLooksInEveryFileAndLetsTheUserChoose()
    {
        var zip = AppProgramsTests.Ps2bbl("PS2BBL-new", seed: 10);
        var json = AppFixtures.Releases(Repository, ("v2.0.0", "2026-03-20T00:00:00Z", false, [("PS2BBL-v2.0.0.zip", zip, true), ("OTHER.ELF", AppFixtures.Elf(900, 3), true)]));
        var github = new AppFixtures.GitHub();
        github.Answers[AppFixtures.AssetUrl(Repository, "v2.0.0", "PS2BBL-v2.0.0.zip")] = zip;
        github.Answers[AppFixtures.AssetUrl(Repository, "v2.0.0", "OTHER.ELF")] = AppFixtures.Elf(900, 3);
        using var http = new HttpClient(github);

        // The file matches, but the program's folder was renamed.
        var found = await ReleasePrograms.FindAsync(
            http, "0.12.0", Release(json, "v2.0.0"), "PS2BBL-v1.2.0.zip", "PS2BBL[05-10-2023]-[a063bb3]/PS2_HDD/PS2BBL.ELF", CancellationToken.None);

        Assert.Null(found.Chosen);
        Assert.Equal(6, found.Programs.Count);
        Assert.Equal(2, github.Asked.Distinct().Count());
    }

    [Fact]
    public async Task AnUpdateWhoseFileWasRenamedStillFindsTheProgramAtTheSamePlace()
    {
        // PS2BBL 1.2.0 shipped PS2BBL-v1.2.0.7z; its rolling build ships PS2BBL.7z, with the same folders.
        var zip = AppProgramsTests.Ps2bbl(seed: 10);
        var json = AppFixtures.Releases(Repository, ("latest", "2026-02-11T15:58:48Z", true, [("PS2BBL.zip", zip, true)]));
        var github = new AppFixtures.GitHub();
        github.Answers[AppFixtures.AssetUrl(Repository, "latest", "PS2BBL.zip")] = zip;
        using var http = new HttpClient(github);

        var found = await ReleasePrograms.FindAsync(
            http, "0.12.0", Release(json, "latest"), "PS2BBL-v1.2.0.zip", "PS2BBL[05-10-2023]-[a063bb3]/PS2_HDD/PS2BBL.ELF", CancellationToken.None);

        Assert.Equal("PS2BBL[11-02-2026]-[d2e81fa]/PS2_HDD/PS2BBL.ELF", found.Chosen!.Path);
        Assert.Equal(5, found.Programs.Count);
    }

    [Fact]
    public async Task AnUpdateOfABareElfTakesItsNamesake()
    {
        var elf = AppFixtures.Elf(2000, 77);
        var json = AppFixtures.Releases(Repository, ("latest", "2026-01-14T03:21:46Z", false, [("BOOT-EXFAT.ELF", AppFixtures.Elf(2100, 1), true), ("BOOT.ELF", elf, true)]));
        var github = new AppFixtures.GitHub();
        github.Answers[AppFixtures.AssetUrl(Repository, "latest", "BOOT.ELF")] = elf;
        using var http = new HttpClient(github);

        var found = await ReleasePrograms.FindAsync(http, "0.12.0", Release(json, "latest"), "BOOT.ELF", string.Empty, CancellationToken.None);

        Assert.Equal(("BOOT.ELF", string.Empty), (found.Chosen!.Source, found.Chosen.Path));
        Assert.Single(github.Asked);
    }

    [Fact]
    public async Task LookingForProgramsStopsAt64MbInAll()
    {
        // Three archives of 30 MB that aren't archives Loadout can open: the third would go past 64 MB, so it isn't downloaded.
        var big = new byte[30 << 20];
        var json = AppFixtures.Releases(Repository, ("v1.0.0", "2026-01-01T00:00:00Z", false, [("a.zip", big, false), ("b.zip", big, false), ("c.zip", big, false)]));
        var github = new AppFixtures.GitHub();
        foreach (var name in new[] { "a.zip", "b.zip", "c.zip" })
        {
            github.Answers[AppFixtures.AssetUrl(Repository, "v1.0.0", name)] = big;
        }

        using var http = new HttpClient(github);

        var found = await ReleasePrograms.FindAsync(http, "0.12.0", Release(json, "v1.0.0"), null, null, CancellationToken.None);

        Assert.Empty(found.Programs);
        Assert.Equal([AppFixtures.AssetUrl(Repository, "v1.0.0", "a.zip"), AppFixtures.AssetUrl(Repository, "v1.0.0", "b.zip")], github.Asked);
    }
}
