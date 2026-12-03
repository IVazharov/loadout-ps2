using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Loadout.Archives;
using Loadout.Drives;
using Loadout.Persistence;
using Loadout.Updates;
using Microsoft.Data.Sqlite;

namespace Loadout.Apps;

/// <summary>
/// A known app's release on GitHub and the file of it Loadout takes. <see cref="Version"/> is the tag's version
/// (<c>1.1.0</c>), or for a rolling build (the tag <c>latest</c>) the day it was published, <c>yyyy-MM-dd</c>.
/// </summary>
public sealed record AppRelease(KnownApp App, string Version, DateTimeOffset Published, LoaderAsset Asset)
{
    /// <summary>
    /// False for a followed project's release whose file Loadout must look for: it has several it could open and none is
    /// the app's own (<see cref="ReleaseFiles.Match"/>), so <see cref="Asset"/> is only the first of them and the program
    /// picker chooses after the download.
    /// </summary>
    public bool FileKnown { get; init; } = true;

    /// <summary>
    /// True when GitHub gives no SHA-256 for the file and Loadout carries none: only its size and that it holds a PS2
    /// program are checked, after the owner's note (<see cref="AddApp.NoChecksum"/>).
    /// </summary>
    public bool Unchecked => FileKnown && !Pinned && Asset.Sha256 is null;

    /// <summary>
    /// True when the file's size and SHA-256 are the ones Loadout carries (<see cref="KnownApp.Pinned"/>), as GitHub
    /// gives no SHA-256 for that release's files.
    /// </summary>
    public bool Pinned { get; init; }

    /// <summary>True when the file is the ELF itself, so its SHA-256 is the ELF's; false for an archive.</summary>
    public bool AssetIsElf => !AppArchives.IsArchive(Asset.Name);

    /// <summary>
    /// The ELF's SHA-256 before it is downloaded: the file's when it is the ELF, the one Loadout carries for the ELF in
    /// a pinned archive; null when only the download tells it, or the file isn't known to be the app's.
    /// </summary>
    public string? ElfSha256 => !FileKnown ? null : AssetIsElf ? Asset.Sha256 : Pinned ? App.Pinned?.ElfSha256 : null;
}

/// <summary>
/// Reads the known apps' releases on GitHub and downloads their ELFs, each checked against GitHub's SHA-256, or the one
/// Loadout carries for a release GitHub gives none for, or for a file of neither, by its size and as a PS2 program
/// (the owner's rule). A GitHub project Loadout follows comes through <see cref="ReleasePrograms"/> instead.
/// </summary>
public static class AppReleases
{
    /// <summary>The largest ELF Loadout takes out of an archive.</summary>
    public const int MaxElfBytes = 16 << 20;

    /// <summary>
    /// The app's release (<see cref="KnownApp.Tag"/>) and its file. A file GitHub gives no SHA-256 for, as older
    /// releases lack, is taken by its size (<see cref="AppRelease.Unchecked"/>), unless Loadout carries its SHA-256
    /// itself (<see cref="KnownApp.Pinned"/>, as for OPL 1.1). NHDDL comes with Neutrino through
    /// <see cref="NhddlPackage"/> instead.
    /// </summary>
    public static async Task<AppRelease> LatestAsync(HttpClient http, string clientVersion, KnownApp app, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(app);
        RefuseNhddl(app);
        RefuseFollowed(app);
        using var release = await GitHubReleases.GetJsonAsync(
            http, clientVersion, GitHubReleases.ReleaseUrl(app.Repository, app.Tag), app.Title + "'s release", cancellationToken).ConfigureAwait(false);
        return Read(app, release.RootElement);
    }

    /// <summary>
    /// Reads a release as GitHub's API gives it: its version and the file <see cref="KnownApp.AssetPattern"/> names, with
    /// GitHub's SHA-256 or none (one with a SHA-256 first), or the file whose SHA-256 Loadout carries
    /// (<see cref="KnownApp.Pinned"/>), which must have the size Loadout knows and, when GitHub gives one, the same SHA-256.
    /// </summary>
    public static AppRelease Read(KnownApp app, JsonElement release)
    {
        ArgumentNullException.ThrowIfNull(app);
        var tag = GitHubReleases.Text(release, "tag_name");
        if (tag is null || !DateTimeOffset.TryParse(GitHubReleases.Text(release, "published_at"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var published))
        {
            throw new GitHubDownloadException("GitHub's answer about " + app.Title + "'s release could not be read.");
        }

        var version = AppVersions.ReleaseVersion(tag, published);
        if (app.Pinned is { } pinned)
        {
            var file = GitHubReleases.AllAssets(release).FirstOrDefault(asset => string.Equals(asset.Name, pinned.Name, StringComparison.Ordinal))
                ?? throw new GitHubDownloadException(app.Title + "'s release on GitHub has no " + pinned.Name + " to download.");
            if (file.Size != pinned.Size || (file.Sha256 is not null && !string.Equals(file.Sha256, pinned.Sha256, StringComparison.OrdinalIgnoreCase)))
            {
                throw new GitHubDownloadException(app.Title + "'s " + pinned.Name + " on GitHub isn't the file Loadout knows, so Loadout doesn't take it.");
            }

            return new AppRelease(app, version, published, new LoaderAsset(pinned.Name, file.Url, pinned.Size, pinned.Sha256)) { Pinned = true };
        }

        var asset = GitHubReleases.AllAssets(release)
            .Where(file => KnownApps.Matches(app.AssetPattern, file.Name, StringComparison.Ordinal))
            .OrderBy(file => file.Sha256 is null ? 1 : 0)
            .FirstOrDefault()
            ?? throw new GitHubDownloadException(app.Title + "'s release on GitHub has no " + app.AssetPattern + " to download.");
        return new AppRelease(app, version, published, new LoaderAsset(asset.Name, asset.Url, asset.Size, asset.Sha256));
    }

    /// <summary>
    /// Downloads the release's file, checks its size and SHA-256 against GitHub's (or the ones Loadout carries, or only
    /// its size where neither is there), takes the ELF out of it when it is an archive, and checks that the ELF is a PS2
    /// program. The ELF's own SHA-256 is remembered in <paramref name="hashes"/> with the app and the version, so the
    /// app is known by it on the PS2 later.
    /// </summary>
    public static async Task<byte[]> DownloadElfAsync(
        HttpClient http, string clientVersion, AppRelease release, LoaderFileStore hashes, CancellationToken cancellationToken) =>
        (await DownloadProgramAsync(http, clientVersion, release, hashes, cancellationToken).ConfigureAwait(false)).Elf;

    /// <summary><see cref="DownloadElfAsync"/>, with the ELF's path in the release's archive, empty for a bare ELF.</summary>
    public static async Task<(byte[] Elf, string Program)> DownloadProgramAsync(
        HttpClient http, string clientVersion, AppRelease release, LoaderFileStore hashes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(release);
        ArgumentNullException.ThrowIfNull(hashes);
        RefuseNhddl(release.App);
        RefuseFollowed(release.App);
        var file = await GitHubReleases.DownloadAsync(http, clientVersion, release.Asset, release.Pinned, cancellationToken).ConfigureAwait(false);
        var elf = ElfOf(release, file, out var program);
        try
        {
            hashes.Remember(Convert.ToHexStringLower(SHA256.HashData(elf)), release.App.Id, release.Version);
        }
        catch (Exception ex) when (ex is SqliteException or IOException)
        {
            // The ELF is good either way; the app on the PS2 then shows no version.
        }

        return (elf, program);
    }

    /// <summary>
    /// The ELF in a downloaded file: the file itself, or the one in its archive that matches
    /// <see cref="KnownApp.ElfPattern"/>, checked to be a PS2 program, and for a pinned archive, to be the ELF whose
    /// SHA-256 Loadout carries.
    /// </summary>
    public static byte[] ElfOf(AppRelease release, byte[] file) => ElfOf(release, file, out _);

    /// <summary>
    /// <see cref="ElfOf(AppRelease, byte[])"/>, with the ELF's path in the archive (<paramref name="program"/>), empty
    /// when the file is the ELF itself: what a copy's <c>loadout.cfg</c> names as <c>program=</c>.
    /// </summary>
    public static byte[] ElfOf(AppRelease release, byte[] file, out string program)
    {
        ArgumentNullException.ThrowIfNull(release);
        ArgumentNullException.ThrowIfNull(file);
        var name = release.Asset.Name;
        program = string.Empty;
        var elf = !AppArchives.IsArchive(name) ? file
            : name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? FromZip(release, file, out program)
            : From7z(release, file, out program);
        if (!PsElf.IsPs2Elf(elf))
        {
            throw new GitHubDownloadException(release.App.Title + "'s " + name + " isn't a PS2 program, so it wasn't used.");
        }

        if (release.ElfSha256 is { } expected && !string.Equals(Convert.ToHexStringLower(SHA256.HashData(elf)), expected, StringComparison.OrdinalIgnoreCase))
        {
            throw new GitHubDownloadException(
                release.App.Title + "'s " + name + " holds another ELF than the one Loadout knows, so it wasn't used.");
        }

        return elf;
    }

    /// <summary>
    /// True when <paramref name="latest"/> is another build of the app on the PS2: when the latest ELF's SHA-256 is
    /// known before the download (<see cref="AppRelease.ElfSha256"/>), when it differs from the ELF's on the PS2; else
    /// when the version Loadout remembers for the ELF on the PS2 differs, or is not known. Another build isn't always a
    /// newer one: an app known only by its name (<see cref="PsApp.KnownBy"/>) may be anything. Never for Loadout Bay,
    /// another app, or an app without its ELF.
    /// </summary>
    public static bool OffersUpdate(PsApp app, AppRelease latest)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(latest);
        if (app.IsLoadoutBay || app.Known is null || app.Known.Id != latest.App.Id || app.Sha256 is null)
        {
            return false;
        }

        return latest.ElfSha256 is { } elf
            ? !string.Equals(app.Sha256, elf, StringComparison.OrdinalIgnoreCase)
            : !string.Equals(app.Version, latest.Version, StringComparison.Ordinal);
    }

    private static byte[] FromZip(AppRelease release, byte[] file, out string program)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read);
            var entry = Pick(release, zip.Entries.Where(entry => entry.Name.Length > 0), entry => entry.FullName.Replace('\\', '/'));
            program = entry.FullName.Replace('\\', '/');
            if (entry.Length is <= 0 or > MaxElfBytes)
            {
                throw new GitHubDownloadException(release.App.Title + "'s " + release.Asset.Name + " has an ELF of an unlikely size.");
            }

            using var stream = entry.Open();
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }
        catch (InvalidDataException ex)
        {
            throw new GitHubDownloadException(release.App.Title + "'s " + release.Asset.Name + " is damaged.", ex);
        }
    }

    private static byte[] From7z(AppRelease release, byte[] file, out string program)
    {
        IReadOnlyList<SevenZipEntry> entries;
        try
        {
            entries = SevenZipArchive.Read(file);
        }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException)
        {
            throw new GitHubDownloadException(release.App.Title + "'s " + release.Asset.Name + " could not be unpacked: " + ex.Message, ex);
        }

        var entry = Pick(release, entries.Where(entry => !entry.IsDirectory), entry => entry.Name);
        program = entry.Name;
        return entry.Data.Length is > 0 and <= MaxElfBytes
            ? entry.Data
            : throw new GitHubDownloadException(release.App.Title + "'s " + release.Asset.Name + " has an ELF of an unlikely size.");
    }

    // The ELF nearest the archive's root, and of those the one with the shortest name, as OPNPS2LD.ELF beside a variant.
    private static T Pick<T>(AppRelease release, IEnumerable<T> entries, Func<T, string> path)
        where T : class =>
        entries
            .Where(entry => KnownApps.Matches(release.App.ElfPattern, path(entry).Split('/')[^1], StringComparison.OrdinalIgnoreCase))
            .OrderBy(entry => path(entry).Count(c => c == '/'))
            .ThenBy(entry => path(entry).Length)
            .ThenBy(entry => path(entry), StringComparer.Ordinal)
            .FirstOrDefault()
        ?? throw new GitHubDownloadException(release.App.Title + "'s " + release.Asset.Name + " has no " + release.App.ElfPattern + ".");

    private static void RefuseFollowed(KnownApp app)
    {
        if (app.IsFollowed)
        {
            throw new ArgumentException("A GitHub app Loadout follows comes with the files beside its program: ReleasePrograms finds them.", nameof(app));
        }
    }

    private static void RefuseNhddl(KnownApp app)
    {
        if (app.Id == KnownApps.Nhddl.Id)
        {
            throw new ArgumentException("NHDDL comes with Neutrino: NhddlPackage fetches both.", nameof(app));
        }
    }
}
