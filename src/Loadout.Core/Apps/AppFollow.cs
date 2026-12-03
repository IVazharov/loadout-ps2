using System.Globalization;
using System.Text;

namespace Loadout.Apps;

/// <summary>
/// What a copy's <c>loadout.cfg</c> says: the GitHub project (<c>github=</c>), how the copy follows its releases
/// (<c>follow=</c>, with <c>release=</c> as the kept release's tag), the release installed, its file and the program's
/// path in it (empty for a bare ELF), the file's size, and the program's SHA-256, by which the record is known to
/// still describe the ELF beside it. <see cref="AppId"/> names the known app (<c>app=</c>); a GitHub project Loadout
/// follows (<see cref="FollowedApp"/>) has none, and any PC that reads the record knows the copy as that project's.
/// </summary>
public sealed record AppFollowRecord(
    string Repository,
    FollowMode Mode,
    string Release,
    DateTimeOffset Published,
    string File,
    string Program,
    long Size,
    string Sha256)
{
    public string? AppId { get; init; }

    /// <summary>The release's version, as <see cref="AppVersions.ReleaseVersion"/> gives it.</summary>
    public string Version => AppVersions.ReleaseVersion(Release, Published);
}

/// <summary>
/// The <c>loadout.cfg</c> Loadout writes into each app's folder it installs or changes, beside its <c>title.cfg</c>
/// (which OPL and other tools read, so it is never put there): plain <c>key=value</c> lines that let any PC tell the
/// copy's release and how it follows its project. Loadout Bay keeps its previous copy when it is replaced, so a restore
/// puts it back with the program.
/// </summary>
public static class AppFollow
{
    public const string FileName = "loadout.cfg";

    /// <summary>The largest <c>loadout.cfg</c> Loadout reads.</summary>
    public const int MaxBytes = 4096;

    /// <summary>
    /// A <c>loadout.cfg</c> that names no release, for a program put in a folder from this PC (Add from a file…, From
    /// a folder…): written in place of a record, so Loadout Bay keeps that as <c>loadout.cfg.bak</c>, which Restore
    /// previous version puts back with the program it describes, and the folder is no longer the project's.
    /// </summary>
    public static string WriteNone() => "# Added from a PC: Loadout follows no release of this app.\n";

    public static string Write(AppFollowRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var text = new StringBuilder();
        void Line(string key, string value)
        {
            if (value.Contains('\n', StringComparison.Ordinal) || value.Contains('\r', StringComparison.Ordinal))
            {
                throw new ArgumentException(key + " can't be written on one line.", nameof(record));
            }

            text.Append(key).Append('=').Append(value).Append('\n');
        }

        Line("github", record.Repository);
        if (record.AppId is { } id)
        {
            Line("app", id);
        }

        Line("follow", record.Mode.Key);
        Line("release", record.Release);
        Line("published", record.Published.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
        Line("file", record.File);
        Line("program", record.Program);
        Line("size", record.Size.ToString(CultureInfo.InvariantCulture));
        Line("sha256", record.Sha256);
        return text.ToString();
    }

    /// <summary>
    /// The record a <c>loadout.cfg</c> holds; null without a GitHub project (<c>owner/name</c>, by GitHub's names: never
    /// <c>../..</c>), a way of following, a release or a SHA-256. Keys it doesn't know are passed over, as are lines
    /// without <c>=</c>.
    /// </summary>
    public static AppFollowRecord? Read(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in text.Split('\n'))
        {
            var at = line.IndexOf('=', StringComparison.Ordinal);
            if (at > 0)
            {
                values.TryAdd(line[..at].Trim(), line[(at + 1)..].TrimEnd('\r').Trim());
            }
        }

        var repository = values.GetValueOrDefault("github");
        var release = values.GetValueOrDefault("release");
        var sha256 = values.GetValueOrDefault("sha256");
        if (repository is null || !string.Equals(GitHubLink.TryParse(repository), repository, StringComparison.Ordinal)
            || string.IsNullOrEmpty(release)
            || sha256 is not { Length: 64 } || !sha256.All(Uri.IsHexDigit)
            || FollowMode.Parse(values.GetValueOrDefault("follow"), release) is not { } mode)
        {
            return null;
        }

        var published = DateTimeOffset.TryParse(values.GetValueOrDefault("published"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time)
            ? time
            : DateTimeOffset.MinValue;
        var size = long.TryParse(values.GetValueOrDefault("size"), NumberStyles.None, CultureInfo.InvariantCulture, out var bytes) ? bytes : 0;
        return new AppFollowRecord(
            repository,
            mode,
            release,
            published,
            values.GetValueOrDefault("file") ?? string.Empty,
            values.GetValueOrDefault("program") ?? string.Empty,
            size,
            sha256.ToLowerInvariant())
        {
            AppId = values.GetValueOrDefault("app") is { Length: > 0 } id ? id : null,
        };
    }

    /// <summary>
    /// The record for a release of a known app put on the PS2 with its tag, followed in <paramref name="mode"/>. A kept
    /// copy keeps the release it has: a kept mode with another tag throws <see cref="ArgumentException"/>, as the file
    /// would read back as kept on the release put there.
    /// </summary>
    public static AppFollowRecord For(AppRelease release, string tag, FollowMode mode, string program, string elfSha256)
    {
        ArgumentNullException.ThrowIfNull(release);
        ArgumentException.ThrowIfNullOrEmpty(tag);
        ArgumentNullException.ThrowIfNull(mode);
        ArgumentNullException.ThrowIfNull(program);
        ArgumentException.ThrowIfNullOrEmpty(elfSha256);
        if (mode.Way == FollowWay.Keep && !string.Equals(mode.Tag, tag, StringComparison.Ordinal))
        {
            throw new ArgumentException("A copy kept on " + mode.Tag + " can't be given " + tag + ".", nameof(mode));
        }

        return new AppFollowRecord(release.App.Repository, mode, tag, release.Published, release.Asset.Name, program, release.Asset.Size, elfSha256.ToLowerInvariant())
        {
            AppId = release.App.IsFollowed ? null : release.App.Id,
        };
    }

    /// <summary>
    /// The record for a program found in a release (<see cref="ReleasePrograms"/>) put on the PS2: the release file it
    /// came from, its path in it and its SHA-256; a followed GitHub project's names no known app (no <c>app=</c>).
    /// </summary>
    public static AppFollowRecord For(AppRelease release, string tag, FollowMode mode, AppProgram program)
    {
        ArgumentNullException.ThrowIfNull(release);
        ArgumentNullException.ThrowIfNull(program);
        var file = program.Asset ?? throw new ArgumentException("The program came from no release file.", nameof(program));
        return For(release with { Asset = file, FileKnown = true }, tag, mode, program.Path, program.Sha256);
    }
}
