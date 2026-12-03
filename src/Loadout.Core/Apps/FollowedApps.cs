using System.Text.RegularExpressions;
using Loadout.Drives;

namespace Loadout.Apps;

/// <summary>
/// A GitHub project Loadout follows on this PC, beside the apps it carries: the project, the name it goes by, how it
/// follows its releases (the release's tag when it is kept), and the release file and the program's path in it, by
/// which a newer release's are found. MORE APPS offers it on any console it isn't on; a copy's <c>loadout.cfg</c>
/// teaches it to another PC.
/// </summary>
public sealed record FollowedApp(string Repository, string Name, FollowMode Mode, string File, string Program)
{
    /// <summary>The app it stands as in MORE APPS, for its releases and for its copies.</summary>
    public KnownApp Preset => FollowedApps.Preset(Repository, Name, Mode, File, Program);
}

/// <summary>The GitHub projects Loadout follows: the app each stands as, what a copy's <c>loadout.cfg</c> teaches, and how a copy is compared with a release.</summary>
public static partial class FollowedApps
{
    /// <summary>What a followed project's <see cref="KnownApp.Id"/> starts with, before its repository in lower case.</summary>
    public const string IdPrefix = "github:";

    public static string IdFor(string repository)
    {
        ArgumentException.ThrowIfNullOrEmpty(repository);
        return IdPrefix + repository.ToLowerInvariant();
    }

    /// <summary>
    /// The app a followed project stands as: named <paramref name="name"/>, in a folder named after it, its program
    /// the file name of <paramref name="program"/> (or of the release file, a bare ELF), followed in <paramref name="mode"/>.
    /// </summary>
    public static KnownApp Preset(string repository, string name, FollowMode mode, string file, string program)
    {
        ArgumentException.ThrowIfNullOrEmpty(repository);
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(mode);
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(program);
        var elf = program.Length > 0 ? program[(program.LastIndexOf('/') + 1)..] : file.Length > 0 ? file : AppInstaller.DefaultElfName;
        return new KnownApp(IdFor(repository), name, AppInstaller.FolderFor(name), elf, repository, null, file)
        {
            Name = name,
            Follows = mode,
            Program = program,
        };
    }

    /// <summary>
    /// A project read from a link, before anything of it is installed: named after its repository, following its
    /// stable releases (the version dialog offers the newest build instead when it has none), with no file yet.
    /// </summary>
    public static KnownApp ForProject(string repository)
    {
        ArgumentException.ThrowIfNullOrEmpty(repository);
        var name = repository[(repository.IndexOf('/') + 1)..];
        return Preset(repository, name.Length > AppTitleConfig.TitleMaxLength ? name[..AppTitleConfig.TitleMaxLength] : name, FollowMode.Stable, string.Empty, string.Empty);
    }

    /// <summary>
    /// A project read from a link (<see cref="ForProject"/>); when the link names a release (<paramref name="tag"/>,
    /// <see cref="GitHubLink.Tag"/>) whose file is known, as its only file, that file is the app's, so following its
    /// builds stays on that file: PS2BBL's <c>latest</c> link follows PS2BBL.7z, not the installer published after it.
    /// </summary>
    public static KnownApp ForLink(string repository, AppReleaseList list, string? tag)
    {
        ArgumentNullException.ThrowIfNull(list);
        return Preset(repository, ShortName(repository, list), FollowMode.Stable, list.ForTag(tag) is { Usable: { FileKnown: true } usable } ? usable.Asset.Name : string.Empty, string.Empty);
    }

    /// <summary>
    /// The name a GitHub project is followed under once its first copy is on the PS2, from the name that copy was given
    /// (<paramref name="title"/>) and its release's version: without the build or version the version dialog names a
    /// kept copy after (<see cref="AppsPage.VersionName"/>: "PS2BBL build of 11 Feb 2026" and "PS2BBL 1.2.0 (2)" are
    /// PS2BBL), else without a version at its end (<see cref="WithoutVersion"/>); the name as given when nothing else
    /// is left of it. MORE APPS offers the project under it, and a later copy is named after it.
    /// </summary>
    public static string NameFor(KnownApp app, string title, string version)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(version);
        var typed = title.Trim();
        // " build of 11 Feb 2026" or " 1.2.0", as a copy kept on this release is named after its app.
        var words = AppsPage.VersionName(app, version)[AppsPage.Family(app).Length..];
        var numbered = TrailingNumber().Match(typed);
        var plain = numbered.Success ? numbered.Groups["name"].Value : typed;
        var name = plain.Length > words.Length && plain.EndsWith(words, StringComparison.OrdinalIgnoreCase)
            ? plain[..^words.Length].TrimEnd()
            : WithoutVersion(typed);
        return AppTitleConfig.IsTitle(name) ? name : typed;
    }

    /// <summary>
    /// The name an app added from GitHub starts with: its short name when its releases make it clear, else its
    /// project's (<see cref="ForProject"/>). It is clear when the files Loadout can look in, in every release it can
    /// use, share one name. The short name is the shortest file name of all those releases, each taken without
    /// extension or version (<see cref="WithoutVersion"/>), the newest release's among names as short; the files share
    /// it when every other name starts with it, before a character that is no letter or digit, whatever their case, as
    /// PS2BBL of PS2BBL.7z, PS2BBL_KELF.7z and PS2BBL-v1.2.0.7z. A name of fewer than three characters, one with no
    /// letter, one OPL couldn't show, or one any program may have, as BOOT of wLaunchELF_ISR's BOOT.ELF, names nothing;
    /// one that is the project's but for its case is written as the project's.
    /// </summary>
    public static string ShortName(string repository, AppReleaseList list)
    {
        ArgumentNullException.ThrowIfNull(list);
        var project = ForProject(repository).Name;
        var names = list.Releases
            .Where(release => release.Usable is not null)
            .SelectMany(release => release.Files)
            .Select(file => WithoutVersion(Path.GetFileNameWithoutExtension(file.Name)))
            .ToList();
        // The newest release's, of the shortest.
        var name = names.OrderBy(each => each.Length).FirstOrDefault();
        if (name is null || names.Any(each => !each.StartsWith(name, StringComparison.OrdinalIgnoreCase) || (each.Length > name.Length && char.IsLetterOrDigit(each[name.Length]))))
        {
            return project;
        }

        return name.Length < 3 || !name.Any(char.IsLetter) || !AppTitleConfig.IsTitle(name) || AnyProgramsNames.Contains(name)
            || string.Equals(name, project, StringComparison.OrdinalIgnoreCase)
            ? project
            : name;
    }

    // File names that say nothing of the app: what a program is called to be started by a menu or from a folder.
    private static readonly HashSet<string> AnyProgramsNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "BOOT", "MAIN", "START", "LAUNCHER", "APP", "RUN", "PS2", "ELF", "RELEASE", "BUILD", "LATEST", "PACKAGE", "BIN", "DIST",
    };

    /// <summary>
    /// The app a copy is, by its <c>loadout.cfg</c> that names a GitHub project and no app Loadout carries: as this PC
    /// names the project when it follows it (<paramref name="followed"/>), else as the copy's title without a version.
    /// </summary>
    public static KnownApp ForCopy(AppFollowRecord record, string title, IReadOnlyList<FollowedApp>? followed)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(title);
        var mine = followed?.FirstOrDefault(app => string.Equals(app.Repository, record.Repository, StringComparison.OrdinalIgnoreCase));
        return Preset(record.Repository, mine?.Name ?? NameOf(title, record.Repository), mine?.Mode ?? record.Mode, record.File, record.Program);
    }

    /// <summary>
    /// What a copy on the PS2 teaches this PC: the project its <c>loadout.cfg</c> names when it names no app Loadout
    /// carries, named after the copy's title without a version, followed as the copy is; null for any other copy, and
    /// for a project of an app Loadout carries or Loadout's own.
    /// </summary>
    public static FollowedApp? Learned(PsApp app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app is { IsRemoved: false, IsLoadoutBay: false, Follow: { AppId: null } record }
            && !KnownApps.All.Any(known => string.Equals(known.Repository, record.Repository, StringComparison.OrdinalIgnoreCase))
            && !string.Equals(record.Repository, GitHubLink.OwnRepository, StringComparison.OrdinalIgnoreCase)
            ? new FollowedApp(record.Repository, NameOf(app.Title, record.Repository), record.Mode, record.File, record.Program)
            : null;
    }

    /// <summary>
    /// A name without a version at its end, as Loadout names an app from its archive or a copy beside another:
    /// <c>nhddl-v1.2.2</c> is <c>nhddl</c>, <c>PS2BBL 1.2.0</c> is <c>PS2BBL</c>; a name that is only a version stays.
    /// </summary>
    public static string WithoutVersion(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var match = TrailingVersion().Match(name.Trim());
        return match.Success ? match.Groups["name"].Value : name.Trim();
    }

    /// <summary>
    /// True when a followed project's copy is this release: by the program's SHA-256 when the release tells it
    /// (<see cref="ElfSha256"/>); else for a rolling build, whose tag is no identity, by its tag and when it was
    /// published, as the copy's <c>loadout.cfg</c> records them while it still describes the ELF (a build published
    /// again the same day is another, and so is another rolling tag's); else by its version.
    /// </summary>
    public static bool Same(PsApp app, ListedRelease release)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(release);
        if (ElfSha256(app, release) is { } sha)
        {
            return string.Equals(app.Sha256, sha, StringComparison.OrdinalIgnoreCase);
        }

        var described = app.Follow is { } record && string.Equals(record.Sha256, app.Sha256, StringComparison.OrdinalIgnoreCase);
        if (release.IsRolling && described && !string.Equals(app.Follow!.Release, release.Tag, StringComparison.Ordinal))
        {
            // Another rolling tag's build, though published the same day, as PS2BBL's "opentuna" beside its "latest".
            return false;
        }

        return release.IsRolling && described && app.Follow!.Published > DateTimeOffset.MinValue
            ? app.Follow.Published == release.Published
            : string.Equals(app.Version, release.Version, StringComparison.Ordinal);
    }

    /// <summary>
    /// The newest release of <paramref name="mode"/>'s kind among those with the app's own file in them
    /// (<see cref="ReleaseFiles.Match"/> on <paramref name="file"/>: a copy's <see cref="FileOf"/>, or a followed
    /// project's <see cref="KnownApp.AssetPattern"/>), so a copy of ISR's BOOT.ELF that follows every new build isn't
    /// moved to its arcade variants because they were rebuilt later; of all releases only when none of that kind has
    /// the file, or no file is known yet (From GitHub…).
    /// </summary>
    public static ListedRelease? Newest(AppReleaseList list, FollowMode mode, string file)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(mode);
        ArgumentNullException.ThrowIfNull(file);
        if (file.Length > 0
            && (list with { Releases = [.. list.Releases.Where(release => ReleaseFiles.Match(file, release.Files.Select(asset => asset.Name)) is not null)] }).Newest(mode) is { } own)
        {
            return own;
        }

        return list.Newest(mode);
    }

    /// <summary>The release file a followed project's copy was made from: its <c>loadout.cfg</c>'s, else its app's.</summary>
    public static string FileOf(PsApp app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.Follow?.File is { Length: > 0 } own ? own : app.Known?.AssetPattern ?? string.Empty;
    }

    /// <summary>
    /// True when putting this release in a followed copy's place may take a file GitHub gives no SHA-256 for: its own
    /// file in it has none, or, when the release has no file of its own, any file it could take has none. The update's
    /// question then carries the owner's note.
    /// </summary>
    public static bool Unchecked(PsApp app, ListedRelease release)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(release);
        return ReleaseFiles.Match(FileOf(app), release.Files.Select(asset => asset.Name)) is { } name
            ? release.Files.First(asset => asset.Name == name).Sha256 is null
            : release.Files.Any(asset => asset.Sha256 is null);
    }

    /// <summary>
    /// The release's program SHA-256 for this copy before a download: GitHub's for the release's file that is the
    /// copy's own (<see cref="ReleaseFiles.Match"/> on its <c>loadout.cfg</c>'s file) when that file is a bare ELF; null
    /// when only a download tells it. Another copy of the project, made from another file, is compared with its own.
    /// </summary>
    public static string? ElfSha256(PsApp app, ListedRelease release)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(release);
        return ReleaseFiles.Match(FileOf(app), release.Files.Select(asset => asset.Name)) is { } name
            && release.Files.First(asset => asset.Name == name) is { } asset && AppArchives.IsProgram(asset.Name)
            ? asset.Sha256
            : null;
    }

    /// <summary>
    /// The release of a followed project Loadout can use: when it has a file to look in, the app's own file in it
    /// (<see cref="ReleaseFiles.Match"/>), else its only file; with several and none the app's, the first, not known to
    /// be the app's (<see cref="AppRelease.FileKnown"/>), so the program picker chooses after the download.
    /// </summary>
    internal static AppRelease? Usable(KnownApp app, string version, DateTimeOffset published, IReadOnlyList<LoaderAsset> files)
    {
        if (files.Count == 0)
        {
            return null;
        }

        var match = app.AssetPattern.Length == 0 ? null : ReleaseFiles.Match(app.AssetPattern, files.Select(file => file.Name));
        var asset = files.FirstOrDefault(file => file.Name == match) ?? files[0];
        return new AppRelease(app, version, published, asset) { FileKnown = match is not null || files.Count == 1 };
    }

    private static string NameOf(string title, string repository)
    {
        var name = WithoutVersion(title);
        return AppTitleConfig.IsTitle(name) ? name : repository[(repository.IndexOf('/') + 1)..];
    }

    [GeneratedRegex(@"^(?<name>.*\S) \(\d+\)$", RegexOptions.CultureInvariant)]
    private static partial Regex TrailingNumber();

    [GeneratedRegex(@"^(?<name>.*?\S)[\s_-]+[vV]?\d+(?:\.\d+)+(?:[-+.][0-9A-Za-z.+-]*)?$", RegexOptions.CultureInvariant)]
    private static partial Regex TrailingVersion();
}
