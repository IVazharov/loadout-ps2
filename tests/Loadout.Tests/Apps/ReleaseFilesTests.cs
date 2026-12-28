using System.Text.Json;
using Loadout.Updates;

namespace Loadout.Apps;

public sealed class ReleaseFilesTests
{
    [Theory]
    // The same name as before.
    [InlineData("BOOT.ELF", "BOOT.ELF|BOOT-EXFAT.ELF|BOOT-MMCE.ELF", "BOOT.ELF")]
    [InlineData("OPNPS2LD.7z", "OPNPS2LD.7z|OPNPS2LD-v1.2.0-Beta-2271-b3a2199.7z", "OPNPS2LD.7z")]
    // Else the one that differs only in its parts with digits.
    [InlineData("OPNPS2LD-v1.2.0-Beta-2271-b3a2199.7z", "OPNPS2LD-LANGS-v1.2.0-Beta-2280-1f0e9d8.7z|OPNPS2LD-v1.2.0-Beta-2280-1f0e9d8.7z|OPNPS2LD.7z", "OPNPS2LD-v1.2.0-Beta-2280-1f0e9d8.7z")]
    [InlineData("nhddl-v1.2.0.zip", "nhddl-v1.2.2.zip|neutrino_v1.8.0-35-g7b6e14b.7z", "nhddl-v1.2.2.zip")]
    [InlineData("PS2BBL-v1.2.0.7z", "PS2BBL-v1.3.0.7z|PS2BBL_KELF-v1.3.0.7z|PS2BBL_OpenTuna_Installer-v1.3.0.7z", "PS2BBL-v1.3.0.7z")]
    [InlineData("app_1.0 final.elf", "app_1.1 final.elf", "app_1.1 final.elf")]
    // A part without digits must stay; the extension and the number of parts must be the same.
    [InlineData("nhddl-v1.2.0.zip", "nhddl-mmce-v1.2.2.zip", null)]
    [InlineData("nhddl-v1.2.0.zip", "nhddl-v1.2.2.7z", null)]
    [InlineData("PS2BBL-v1.2.0.7z", "PS2BBL-v1.3.0.7z|PS2BBL-v1.3.1.7z", null)]
    [InlineData("BOOT.ELF", "BOOT-EXFAT.ELF|BOOT-MMCE.ELF", null)]
    [InlineData("PS2BBL.ELF", "PSXBBL.ELF", null)]
    [InlineData("app-1.0.elf", "app_1.1.elf", null)]
    public void ANewerReleasesFileIsTheOneWithTheSameNameExceptTheNumbers(string previous, string names, string? match) =>
        Assert.Equal(match, ReleaseFiles.Match(previous, names.Split('|')));

    [Theory]
    [InlineData("PS2BBL[11-02-2026]-[d2e81fa]/PS2_HDD/PS2BBL.ELF", "PS2BBL[20-03-2026]-[e1f2a3b]/PS2_HDD/PS2BBL.ELF")]
    [InlineData("OPNPS2LD-v1.2.0-Beta-2271-b3a2199/OPNPS2LD-v1.2.0-Beta-2271-b3a2199.ELF", "OPNPS2LD-v1.2.0-Beta-2280-1f0e9d8/OPNPS2LD-v1.2.0-Beta-2280-1f0e9d8.ELF")]
    [InlineData("nhddl.elf", "nhddl.elf")]
    public void InsideAnArchiveTheSameRuleFindsTheProgramsPath(string previous, string match)
    {
        string[] paths =
        [
            "PS2BBL[20-03-2026]-[e1f2a3b]/PS2/PS2BBL.ELF",
            "PS2BBL[20-03-2026]-[e1f2a3b]/PS2_HDD/COMPRESSED_PS2BBL.ELF",
            "PS2BBL[20-03-2026]-[e1f2a3b]/PS2_HDD/PS2BBL.ELF",
            "PS2BBL[20-03-2026]-[e1f2a3b]/PSX/PSXBBL.ELF",
            "OPNPS2LD-v1.2.0-Beta-2280-1f0e9d8/OPNPS2LD-v1.2.0-Beta-2280-1f0e9d8.ELF",
            "nhddl.elf",
        ];

        Assert.Equal(match, ReleaseFiles.MatchPath(previous, paths));
    }

    [Fact]
    public void AProgramWhosePathNoLongerMatchesIsNotGuessed() =>
        Assert.Null(ReleaseFiles.MatchPath("PS2BBL/PS2_HDD/PS2BBL.ELF", ["PS2BBL/PS2_MMCE/PS2BBL.ELF", "PS2BBL/HDD/PS2BBL.ELF", "PS2_HDD/PS2BBL.ELF"]));

    [Fact]
    public void AReleasesCandidatesAreItsElfsThenItsArchivesNeverItsSourceCodeOrOtherFiles()
    {
        using var json = JsonDocument.Parse("""
            {
              "tag_name": "v1.0", "published_at": "2026-01-01T00:00:00Z",
              "zipball_url": "https://api.github.com/repos/someone/app/zipball/v1.0",
              "tarball_url": "https://api.github.com/repos/someone/app/tarball/v1.0",
              "assets": [
                { "name": "app-v1.0.7z", "size": 1000, "digest": "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "browser_download_url": "https://github.com/someone/app/releases/download/v1.0/app-v1.0.7z" },
                { "name": "APP.ELF", "size": 900, "digest": null, "browser_download_url": "https://github.com/someone/app/releases/download/v1.0/APP.ELF" },
                { "name": "app-v1.0.rar", "size": 800, "digest": null, "browser_download_url": "https://github.com/someone/app/releases/download/v1.0/app-v1.0.rar" },
                { "name": "ENG.LNG", "size": 12, "digest": null, "browser_download_url": "https://github.com/someone/app/releases/download/v1.0/ENG.LNG" },
                { "name": "huge.zip", "size": 40000000, "digest": null, "browser_download_url": "https://github.com/someone/app/releases/download/v1.0/huge.zip" },
                { "name": "huge.elf", "size": 20000000, "digest": null, "browser_download_url": "https://github.com/someone/app/releases/download/v1.0/huge.elf" }
              ]
            }
            """);

        var files = ReleaseFiles.Candidates(GitHubReleases.AllAssets(json.RootElement));

        // An ELF over 16 MB is no PS2 program, and an archive over 32 MB isn't downloaded.
        Assert.Equal(["APP.ELF", "app-v1.0.7z"], files.Select(file => file.Name));
        Assert.Null(files[0].Sha256);
        Assert.Equal("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", files[1].Sha256);
    }
}
