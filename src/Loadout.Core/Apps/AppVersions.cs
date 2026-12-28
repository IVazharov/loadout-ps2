using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Loadout.Drives;
using Loadout.Updates;

namespace Loadout.Apps;

/// <summary>How a copy of an app follows its project's releases: each stable release, every new build, or one release kept.</summary>
public enum FollowWay
{
    Stable,
    Every,
    Keep,
}

/// <summary>
/// How a copy of an app follows its project's releases (<see cref="Way"/>), with the release's tag when it is kept
/// (<see cref="FollowWay.Keep"/>). It goes into the copy's <c>loadout.cfg</c> as <c>follow=</c> and <c>release=</c>.
/// </summary>
public sealed record FollowMode(FollowWay Way, string? Tag = null)
{
    public static FollowMode Stable { get; } = new(FollowWay.Stable);

    public static FollowMode Every { get; } = new(FollowWay.Every);

    /// <summary>The key in <c>loadout.cfg</c>: <c>stable</c>, <c>every</c> or <c>keep</c>.</summary>
    public string Key => Way switch
    {
        FollowWay.Stable => "stable",
        FollowWay.Every => "every",
        _ => "keep",
    };

    public static FollowMode Keep(string tag)
    {
        ArgumentException.ThrowIfNullOrEmpty(tag);
        return new FollowMode(FollowWay.Keep, tag);
    }

    /// <summary>The mode a <c>loadout.cfg</c> names by its key, with its release's tag for a kept one; null for anything else.</summary>
    public static FollowMode? Parse(string? key, string? tag) => key switch
    {
        "stable" => Stable,
        "every" => Every,
        "keep" when !string.IsNullOrEmpty(tag) => Keep(tag),
        _ => null,
    };
}

/// <summary>
/// One release of a project as GitHub's list of its releases gives it: its tag, its version (<see cref="AppVersions.ReleaseVersion"/>),
/// when it was published, whether it is a test build (GitHub's pre-release), and its page. <see cref="IsRolling"/> marks a
/// build GitHub publishes again under the same tag, such as <c>latest</c>: a tag that isn't a version. <see cref="Usable"/>
/// is the file Loadout takes from it, with the known app whose file it is, and null when it has none Loadout can use;
/// for NHDDL, <see cref="Neutrino"/> is the Neutrino the release ships, null when NHDDL's latest Neutrino goes with it.
/// <see cref="Files"/> are the files Loadout looks in for a PS2 program (<see cref="ReleaseFiles.Candidates"/>).
/// </summary>
public sealed record ListedRelease(string Tag, string Version, DateTimeOffset Published, bool IsTest, Uri Page)
{
    public bool IsRolling { get; init; }

    /// <summary>
    /// For a rolling build of a project that publishes several (<see cref="AppVersions.List"/>): what tells it from the
    /// others, its release's title on GitHub ("Latest development build"), else its tag; empty otherwise.
    /// </summary>
    public string BuildName { get; init; } = string.Empty;

    /// <summary>
    /// For OPL's rolling build, the version its files' names carry ("OPNPS2LD-v1.2.0-Beta-2271-b3a2199.7z"):
    /// <c>v1.2.0-Beta-2271-b3a2199</c>, so the Apps page names the build by its number; null when none names one.
    /// </summary>
    public string? BuildVersion { get; init; }

    public AppRelease? Usable { get; init; }

    public IReadOnlyList<LoaderAsset> Files { get; init; } = [];

    /// <summary>
    /// True when the file Loadout takes has no SHA-256 on GitHub and none Loadout carries (<see cref="AppRelease.Unchecked"/>),
    /// or, while the file isn't known before the download (<see cref="AppRelease.FileKnown"/>), when any file it could
    /// be has none: the note then goes with the release, as no picker may come up to say it.
    /// </summary>
    public bool Unchecked => Usable is { } usable && (usable.Unchecked || (!usable.FileKnown && Files.Any(file => file.Sha256 is null)));

    public (LoaderVersion Version, LoaderAsset Asset)? Neutrino { get; init; }

    /// <summary>
    /// For an NHDDL release that ships no Neutrino while a newer NHDDL is out: when it was published, as the Neutrino
    /// that goes with it is Neutrino's newest release from then, never today's (<see cref="NhddlPackage.NeutrinoBefore"/>);
    /// null when Neutrino's latest goes with it.
    /// </summary>
    public DateTimeOffset? NeutrinoBy { get; init; }

    /// <summary>Neither a test build nor a rolling build.</summary>
    public bool IsStable => !IsTest && !IsRolling;

    /// <summary>The ELF's SHA-256 before a download, when the release tells it (<see cref="AppRelease.ElfSha256"/>).</summary>
    public string? ElfSha256 => Usable?.ElfSha256;
}

/// <summary>
/// A project's releases, newest first, as one call to GitHub's list gives them: what each way of following compares a
/// copy with. A followed GitHub project gets its list the same way, with its own <see cref="ListedRelease.Usable"/>.
/// </summary>
public sealed record AppReleaseList(string Repository, IReadOnlyList<ListedRelease> Releases)
{
    /// <summary>The project's releases page, every release's notes, newest first.</summary>
    public Uri ReleasesPage => AppVersions.GitHubPage(Repository, "/releases");

    /// <summary>
    /// The newest stable release Loadout can install, or null: the highest version, as a fix for an older line may be published
    /// after it; by the day where a stable release's tag is no version Loadout can compare (<see cref="VersionOf"/>).
    /// </summary>
    public ListedRelease? NewestStable
    {
        get
        {
            var stable = Releases.Where(release => release.Usable is not null && release.IsStable).ToList();
            return stable.TrueForAll(release => VersionOf(release.Version) is not null)
                ? stable.OrderByDescending(release => VersionOf(release.Version)).ThenByDescending(release => release.Published).FirstOrDefault()
                : stable.MaxBy(release => release.Published);
        }
    }

    /// <summary>
    /// A version that tells which of two is newer: numbers alone, and none that counts by the year, which a project may leave
    /// for smaller ones. Null for any other, whose day tells it.
    /// </summary>
    internal static LoaderVersion? VersionOf(string? version) => LoaderVersion.Parse(version) is { Major: < 1000 } parsed ? parsed : null;

    /// <summary>
    /// The newest release of any kind Loadout can install, rolling builds too, or null. Of a project's rolling builds,
    /// only the one tagged <c>latest</c> counts while it has one: its other tags, as PS2BBL's
    /// OpenTuna installer published after its latest build, are chosen only on purpose.
    /// </summary>
    public ListedRelease? NewestAny => NewestWhere(release => !release.IsRolling || release.Tag == AppVersions.LatestTag || !HasLatest);

    public ListedRelease? ForTag(string? tag) => Releases.FirstOrDefault(release => string.Equals(release.Tag, tag, StringComparison.Ordinal));

    /// <summary>
    /// What a copy that follows its releases this way is compared with: the newest stable release, the newest of any
    /// kind, or for a kept release, the newest of its kind (a stable one with stable releases, a test build with all).
    /// </summary>
    public ListedRelease? Newest(FollowMode mode)
    {
        ArgumentNullException.ThrowIfNull(mode);
        return mode.Way switch
        {
            FollowWay.Stable => NewestStable,
            FollowWay.Every => NewestAny,
            _ => KeptIsStable(mode.Tag) ? NewestStable : NewestAny,
        };
    }

    // A kept release not in the list (older than its 30) is stable when its tag is a version without a suffix.
    private bool KeptIsStable(string? tag) =>
        ForTag(tag) is { } kept ? kept.IsStable : AppVersions.TagVersion(tag) is { } version && !version.Contains('-', StringComparison.Ordinal);

    private bool HasLatest => Releases.Any(release => release.IsRolling && release.Usable is not null && release.Tag == AppVersions.LatestTag);

    private ListedRelease? NewestWhere(Func<ListedRelease, bool> kind) =>
        Releases.Where(release => release.Usable is not null && kind(release)).MaxBy(release => release.Published);
}

/// <summary>Reading a project's releases from GitHub, and how each known app follows them unless its copy says otherwise.</summary>
public static partial class AppVersions
{
    /// <summary>The releases one call reads: the version dialog lists these, and an "Older releases on GitHub" link the rest.</summary>
    public const int PerPage = 30;

    // Those asked for when an answer with PerPage is too big to read.
    private const int FewerPerPage = 5;

    /// <summary>The tag of a project's main rolling build, as PS2BBL's, OPL's and wLaunchELF's: "Newest build" takes it.</summary>
    public const string LatestTag = "latest";

    public static Uri ListUrl(string repository) => ListUrl(repository, PerPage);

    // With so many releases.
    private static Uri ListUrl(string repository, int releases)
    {
        ArgumentException.ThrowIfNullOrEmpty(repository);
        return new Uri("https://api.github.com/repos/" + repository + "/releases?per_page=" + releases.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// The app's project's releases, test builds and rolling builds too, in one call: never <c>/releases/latest</c>,
    /// which leaves out pre-releases, and OPL's and wLaunchELF's current builds are pre-releases. A followed project's
    /// releases are told usable by its own file (<see cref="List"/>). A project GitHub doesn't have throws
    /// <see cref="GitHubNotFoundException"/>.
    /// </summary>
    public static async Task<AppReleaseList> ListAsync(HttpClient http, string clientVersion, KnownApp app, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(app);
        JsonDocument read;
        try
        {
            read = await GitHubReleases.GetJsonAsync(http, clientVersion, ListUrl(app.Repository), app.Name + "'s releases", cancellationToken).ConfigureAwait(false);
        }
        catch (GitHubTooBigException)
        {
            // A project with very many files in each release: its newest few say what is out.
            read = await GitHubReleases.GetJsonAsync(http, clientVersion, ListUrl(app.Repository, FewerPerPage), app.Name + "'s releases", cancellationToken).ConfigureAwait(false);
        }

        using var json = read;
        return List(app.Repository, json.RootElement, app.IsFollowed ? app : null);
    }

    /// <summary>
    /// One of NHDDL's releases with the Neutrino that goes with it: the one it ships, else for an older NHDDL the newest
    /// Neutrino of its time (<see cref="ListedRelease.NeutrinoBy"/>), else Neutrino's latest
    /// (<see cref="NhddlPackage.WithNeutrinoAsync"/>), ready for <see cref="NhddlPackage.DownloadAsync"/>.
    /// </summary>
    public static Task<NhddlRelease> NhddlAsync(HttpClient http, string clientVersion, ListedRelease release, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(release);
        if (release.Usable is not { } usable || usable.App.Id != KnownApps.Nhddl.Id || LoaderVersion.Parse(release.Tag) is not { } version)
        {
            throw new GitHubDownloadException("NHDDL's " + release.Tag + " on GitHub has no file Loadout can use.");
        }

        return NhddlPackage.WithNeutrinoAsync(http, clientVersion, version, usable.Asset, release.Neutrino, cancellationToken, release.NeutrinoBy);
    }

    /// <summary>
    /// Reads GitHub's list of a project's releases, drafts left out, newest first. Each release's file is the first known
    /// app's of the project that <see cref="AppReleases.Read"/> takes from it (OPL's bare ELF for its builds, the 7z
    /// whose SHA-256 Loadout carries for 1.1), or none; for a GitHub project Loadout follows (<paramref name="followed"/>),
    /// the followed app's own file among those Loadout can look in, or another of them for the program picker
    /// (<see cref="FollowedApps"/>), or none when it has none.
    /// </summary>
    public static AppReleaseList List(string repository, JsonElement releases, KnownApp? followed = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(repository);
        if (releases.ValueKind != JsonValueKind.Array)
        {
            throw new GitHubDownloadException("GitHub's answer about " + repository + "'s releases could not be read.");
        }

        var presets = KnownApps.All.Where(app => string.Equals(app.Repository, repository, StringComparison.OrdinalIgnoreCase)).ToList();
        var listed = new List<ListedRelease>();
        foreach (var release in releases.EnumerateArray())
        {
            var tag = GitHubReleases.Text(release, "tag_name");
            if (tag is null || Flag(release, "draft")
                || !DateTimeOffset.TryParse(GitHubReleases.Text(release, "published_at"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var published))
            {
                continue;
            }

            var page = Uri.TryCreate(GitHubReleases.Text(release, "html_url"), UriKind.Absolute, out var html) && html.Scheme == Uri.UriSchemeHttps
                ? html
                : GitHubPage(repository, "/releases/tag/" + Uri.EscapeDataString(tag));
            var version = ReleaseVersion(tag, published);
            var files = ReleaseFiles.Candidates(GitHubReleases.AllAssets(release));
            var usable = presets.Count > 0 ? presets.Select(app => TryRead(app, release)).FirstOrDefault(found => found is not null)
                : followed is { IsFollowed: true } ? FollowedApps.Usable(followed, version, published, files)
                : null;
            if (usable?.App.Id == KnownApps.Nhddl.Id && LoaderVersion.Parse(tag) is null)
            {
                // NHDDL comes with the Neutrino of its version (NhddlAsync), so a tag that names none, as the test
                // build mmce-hdl-4, can't be installed.
                usable = null;
            }
            listed.Add(new ListedRelease(tag, version, published, Flag(release, "prerelease"), page)
            {
                IsRolling = TagVersion(tag) is null,
                BuildName = GitHubReleases.Text(release, "name")?.Trim() is { Length: > 0 } title ? title : tag,
                Usable = usable,
                BuildVersion = usable?.App.Id == KnownApps.Opl12Beta.Id && TagVersion(tag) is null ? OplBuildIn(GitHubReleases.AllAssets(release)) : null,
                Files = files,
                Neutrino = usable?.App.Id == KnownApps.Nhddl.Id ? NhddlPackage.NeutrinoIn(GitHubReleases.Assets(release)) : null,
            });
        }

        // An older NHDDL that ships no Neutrino goes with the Neutrino of its time. Rolling builds keep a name to tell them
        // apart only while the project has several.
        var newestNhddl = listed.Where(release => release.Usable?.App.Id == KnownApps.Nhddl.Id).Select(release => (DateTimeOffset?)release.Published).Max();
        var severalBuilds = listed.Count(release => release.IsRolling && release.Usable is not null) > 1;
        return new AppReleaseList(repository, [.. listed
            .Select(release => release.Usable?.App.Id == KnownApps.Nhddl.Id && release.Neutrino is null && release.Published < newestNhddl
                ? release with { NeutrinoBy = release.Published }
                : release)
            .Select(release => release.IsRolling && severalBuilds ? release : release with { BuildName = string.Empty })
            .OrderByDescending(release => release.Published)]);
    }

    /// <summary>The OPL build version an asset's name carries ("OPNPS2LD-v1.2.0-Beta-2271-b3a2199.7z"), the first found; null for none.</summary>
    internal static string? OplBuildIn(IReadOnlyList<GitHubAsset> assets) =>
        assets.Select(asset => OplBuildPattern().Match(asset.Name)).FirstOrDefault(match => match.Success)?.Groups[1].Value;

    [System.Text.RegularExpressions.GeneratedRegex(@"\AOPNPS2LD-(v1\.2\.0-Beta-[1-9][0-9]{0,5}-[0-9a-f]{7})\.7z\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex OplBuildPattern();

    /// <summary>The build number of an OPL beta's version text (<c>v1.2.0-Beta-2271-b3a2199</c> → 2271); null for any other.</summary>
    internal static int? OplBetaRevision(string? version) =>
        version is not null && OplRevisionPattern().Match(version) is { Success: true } match ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : null;

    [System.Text.RegularExpressions.GeneratedRegex(@"\Av1\.2\.0-Beta-([1-9][0-9]{0,5})-[0-9a-f]{7}\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex OplRevisionPattern();

    /// <summary>
    /// The version a tag names, without its <c>v</c>: numbers with dots, and any suffix after them (<c>v2.0.0-beta.3</c>
    /// is <c>2.0.0-beta.3</c>); null for a tag that isn't a version, such as <c>latest</c>.
    /// </summary>
    public static string? TagVersion(string? tag)
    {
        var match = tag is null ? null : TagPattern().Match(tag.Trim());
        return match is { Success: true } ? match.Groups[1].Value : null;
    }

    /// <summary>
    /// A page of a project on GitHub that the user's browser opens, such as What's new or a release's page; Loadout
    /// itself downloads nothing from it.
    /// </summary>
    public static Uri GitHubPage(string repository, string path, string? query = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(repository);
        ArgumentNullException.ThrowIfNull(path);
        return new UriBuilder(Uri.UriSchemeHttps, "github.com") { Path = repository + path, Query = query ?? string.Empty }.Uri;
    }

    /// <summary>A release's version: its tag's, or for a tag that isn't a version, the day it was published, <c>yyyy-MM-dd</c>.</summary>
    public static string ReleaseVersion(string tag, DateTimeOffset published) =>
        TagVersion(tag) ?? published.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>
    /// How a copy of a known app follows its releases when its <c>loadout.cfg</c> doesn't say: NHDDL each stable release,
    /// OPL 1.1 kept on 1.1.0, wLaunchELF and the OPL 1.2 beta every new build (all they publish is a rolling build); a
    /// followed GitHub project as this PC follows it (<see cref="KnownApp.Follows"/>).
    /// </summary>
    public static FollowMode DefaultFollow(KnownApp app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.Follows is { } followed ? followed
            : app.Id == KnownApps.Nhddl.Id ? FollowMode.Stable
            : app.Id == KnownApps.Opl11.Id ? FollowMode.Keep(app.Tag!)
            : FollowMode.Every;
    }

    /// <summary>False for a project with only its rolling build to offer, wLaunchELF: its copies get no choice of version.</summary>
    public static bool HasChoice(KnownApp app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.Id != KnownApps.WLaunchElf.Id;
    }

    /// <summary>
    /// False for a project with only rolling builds to offer: wLaunchELF, and a followed GitHub project whose releases,
    /// once read (<paramref name="list"/>), are all rolling builds, as GitHub keeps only the newest of each. Its copies
    /// get no choice of version; before its releases are read, a followed project has one.
    /// </summary>
    public static bool HasChoice(KnownApp app, AppReleaseList? list)
    {
        ArgumentNullException.ThrowIfNull(app);
        return HasChoice(app)
            && !(app.IsFollowed && list is not null && list.Releases.Where(release => release.Usable is not null).All(release => release.IsRolling));
    }

    private static AppRelease? TryRead(KnownApp app, JsonElement release)
    {
        try
        {
            return AppReleases.Read(app, release);
        }
        catch (GitHubDownloadException)
        {
            return null;
        }
    }

    private static bool Flag(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    [GeneratedRegex(@"^[vV]?(\d{1,6}(?:\.\d{1,6})+(?:[-+][0-9A-Za-z.+-]+)?)$", RegexOptions.CultureInvariant)]
    private static partial Regex TagPattern();
}
