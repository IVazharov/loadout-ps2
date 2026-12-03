using Loadout.Drives;
using Loadout.Updates;

namespace Loadout.Apps;

/// <summary>The PS2 programs found in a release's files, and the one chosen without asking (<see cref="Chosen"/>), null when the user chooses.</summary>
public sealed record ReleaseProgramsFound(IReadOnlyList<AppProgram> Programs, AppProgram? Chosen);

/// <summary>
/// Downloads a GitHub project's release files and finds the PS2 programs in them, for From GitHub… and for the
/// Install and Update… of a project Loadout follows. Each file is checked by GitHub's SHA-256, or without one, by its
/// size (the owner's rule), before anything is opened.
/// </summary>
public static class ReleasePrograms
{
    /// <summary>The most Loadout downloads from one release while it looks for its programs.</summary>
    public const long MaxBytes = 64L << 20;

    /// <summary>
    /// The programs in the release's files (<see cref="ListedRelease.Files"/>), each listed once, each with the release
    /// file it came from. For an app installed before (<paramref name="file"/> and <paramref name="program"/>, as its
    /// <c>loadout.cfg</c> names them), first only the file of the same name but for its numbers: when it holds the
    /// program at the same place by the same rule, or holds only one, that one is chosen. Else every file is looked in,
    /// archives over 32 MB left out and none past 64 MB in all, and a single program found is chosen, or the one at the
    /// same place by the same rule. An archive that can't be opened holds none; a download that isn't GitHub's file
    /// throws <see cref="GitHubFileCheckException"/>.
    /// </summary>
    public static async Task<ReleaseProgramsFound> FindAsync(
        HttpClient http, string clientVersion, ListedRelease release, string? file, string? program, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(release);
        var files = release.Files;
        var read = new Dictionary<string, IReadOnlyList<AppProgram>>(StringComparer.Ordinal);
        long downloaded = 0;

        async Task<IReadOnlyList<AppProgram>> InAsync(LoaderAsset asset)
        {
            if (!read.TryGetValue(asset.Name, out var found))
            {
                var bytes = await GitHubReleases.DownloadAsync(http, clientVersion, asset, cancellationToken).ConfigureAwait(false);
                downloaded += bytes.Length;
                found = Opened(asset, bytes);
                read[asset.Name] = found;
            }

            return found;
        }

        if (file is { Length: > 0 } && ReleaseFiles.Match(file, files.Select(asset => asset.Name)) is { } name)
        {
            var own = await InAsync(files.First(asset => asset.Name == name)).ConfigureAwait(false);
            var chosen = own.Count == 1 ? own[0]
                : ReleaseFiles.MatchPath(program ?? string.Empty, own.Select(found => found.Path)) is { } path ? own.First(found => found.Path == path)
                : null;
            if (chosen is not null)
            {
                return new ReleaseProgramsFound(own, chosen);
            }
        }

        foreach (var asset in files)
        {
            if (!read.ContainsKey(asset.Name) && downloaded + asset.Size <= MaxBytes)
            {
                await InAsync(asset).ConfigureAwait(false);
            }
        }

        var programs = AppPrograms.Distinct(files.Where(asset => read.ContainsKey(asset.Name)).SelectMany(asset => read[asset.Name]));
        return new ReleaseProgramsFound(programs, programs.Count == 1 ? programs[0] : AtTheSamePlace(programs, program));
    }

    // The one program, in any of the files, at the place of the one installed before by the same rule, as when the
    // release's file was renamed (PS2BBL-v1.2.0.7z to PS2BBL.7z) but the program's folder wasn't; null when none or
    // several are.
    private static AppProgram? AtTheSamePlace(IReadOnlyList<AppProgram> programs, string? program)
    {
        if (program is not { Length: > 0 } || ReleaseFiles.MatchPath(program, programs.Select(found => found.Path)) is not { } path)
        {
            return null;
        }

        var there = programs.Where(found => found.Path == path).ToList();
        return there.Count == 1 ? there[0] : null;
    }

    // The programs in a downloaded file, each knowing the release file it came from; none in an archive that can't be opened.
    private static IReadOnlyList<AppProgram> Opened(LoaderAsset asset, byte[] bytes)
    {
        try
        {
            return [.. AppPrograms.In(asset.Name, bytes).Select(found => found with { Asset = asset })];
        }
        catch (AppArchiveException)
        {
            return [];
        }
    }
}
