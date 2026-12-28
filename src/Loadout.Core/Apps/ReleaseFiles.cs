using System.Text.RegularExpressions;
using Loadout.Drives;
using Loadout.Updates;

namespace Loadout.Apps;

/// <summary>
/// Which of a release's files Loadout looks in for a PS2 program, and how it finds an app's file again in a newer
/// release: "the same name except the numbers".
/// </summary>
public static partial class ReleaseFiles
{
    /// <summary>
    /// The release's files Loadout looks for a PS2 program in, its ELFs first, then the archives it opens, each in
    /// GitHub's order: an ELF of at most <see cref="AppReleases.MaxElfBytes"/>, an archive of at most
    /// <see cref="GitHubReleases.MaxDownloadBytes"/>. Only release files: GitHub's "Source code" archives
    /// (<c>zipball_url</c>, <c>tarball_url</c>) aren't among them. Each keeps GitHub's SHA-256, or none.
    /// </summary>
    public static IReadOnlyList<LoaderAsset> Candidates(IEnumerable<GitHubAsset> assets)
    {
        ArgumentNullException.ThrowIfNull(assets);
        var files = assets.Where(asset => asset.Size > 0).ToList();
        return [.. files.Where(asset => AppArchives.IsProgram(asset.Name) && asset.Size <= AppReleases.MaxElfBytes)
            .Concat(files.Where(asset => AppArchives.IsArchive(asset.Name) && asset.Size <= GitHubReleases.MaxDownloadBytes))
            .Select(asset => new LoaderAsset(asset.Name, asset.Url, asset.Size, asset.Sha256))];
    }

    /// <summary>
    /// The one name among <paramref name="names"/> that is the app's file in a newer release: the same name as before,
    /// else the one that differs only in its parts with digits. Names are split at <c>-</c>, <c>_</c> and spaces; the
    /// parts without digits and the extension must be the same, and so must the number of parts, so
    /// <c>nhddl-v1.2.0.zip</c> finds <c>nhddl-v1.2.2.zip</c> but not <c>nhddl-mmce-v1.2.2.zip</c>. Null when none or
    /// several do.
    /// </summary>
    public static string? Match(string previous, IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(names);
        return One(previous, names, (a, b) => SameButNumbers(a, b, hasExtension: true));
    }

    /// <summary>
    /// <see cref="Match"/> for a program's path inside an archive: the same path, else the one whose every folder and
    /// whose file name are the same but for their parts with digits, so a wrapper folder named after the build
    /// (<c>PS2BBL[11-02-2026]-[d2e81fa]</c>) finds the next one. Null when none or several do.
    /// </summary>
    public static string? MatchPath(string previous, IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(paths);
        return One(previous, paths, (a, b) =>
        {
            var before = a.Split('/');
            var after = b.Split('/');
            return before.Length == after.Length
                && before.Zip(after).Select((pair, at) => SameButNumbers(pair.First, pair.Second, hasExtension: at == before.Length - 1)).All(same => same);
        });
    }

    private static string? One(string previous, IEnumerable<string> names, Func<string, string, bool> same)
    {
        var all = names.ToList();
        if (all.Contains(previous, StringComparer.Ordinal))
        {
            return previous;
        }

        var found = all.Where(name => same(previous, name)).Distinct(StringComparer.Ordinal).ToList();
        return found.Count == 1 ? found[0] : null;
    }

    // Two names that are the same but for their parts with digits, with the same separators, parts without digits and
    // (for a file's name) extension.
    private static bool SameButNumbers(string a, string b, bool hasExtension)
    {
        if (string.Equals(a, b, StringComparison.Ordinal))
        {
            return true;
        }

        var (stemA, extensionA) = hasExtension ? (Path.GetFileNameWithoutExtension(a), Path.GetExtension(a)) : (a, string.Empty);
        var (stemB, extensionB) = hasExtension ? (Path.GetFileNameWithoutExtension(b), Path.GetExtension(b)) : (b, string.Empty);
        if (!string.Equals(extensionA, extensionB, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var partsA = Separators().Split(stemA);
        var partsB = Separators().Split(stemB);
        return partsA.Length == partsB.Length
            && partsA.Zip(partsB).All(pair => string.Equals(pair.First, pair.Second, StringComparison.Ordinal)
                || (pair.First.Any(char.IsAsciiDigit) && pair.Second.Any(char.IsAsciiDigit) && !Separators().IsMatch(pair.First) && !Separators().IsMatch(pair.Second)));
    }

    // Splits at -, _ and spaces, keeping each separator as a part of its own, so the separators must match too.
    [GeneratedRegex("([-_ ])", RegexOptions.CultureInvariant)]
    private static partial Regex Separators();
}
