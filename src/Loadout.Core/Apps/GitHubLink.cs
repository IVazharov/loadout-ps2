using System.Text.RegularExpressions;

namespace Loadout.Apps;

/// <summary>
/// What the link dialog shows for the text typed: the project when Next goes on (and <see cref="Known"/>, the app
/// Loadout knows it as, whose versions Next opens), the note, and whether the note is amber.
/// </summary>
public sealed record LinkCheck(string? Repository, string Note, bool Warns, KnownApp? Known);

/// <summary>A GitHub project's link as the user pastes it for From GitHub…, and what the link dialog says about it as it is typed.</summary>
public static partial class GitHubLink
{
    /// <summary>Loadout's own project, whose app on the PS2 is Loadout Bay.</summary>
    public const string OwnRepository = "IVazharov/loadout-ps2";

    /// <summary>
    /// The project (<c>owner/repo</c>) a link names: <c>github.com/owner/repo</c> with or without <c>https://</c> or
    /// <c>www.</c>, with anything after it (<c>/releases</c>, <c>/releases/tag/x</c>, a query), with or without
    /// <c>.git</c>; or a bare <c>owner/repo</c>. Null for anything else.
    /// </summary>
    public static string? TryParse(string? link)
    {
        var text = link?.Trim() ?? string.Empty;
        var match = Link().Match(text);
        if (!match.Success)
        {
            match = Bare().Match(text);
        }

        if (!match.Success)
        {
            return null;
        }

        var owner = match.Groups["owner"].Value;
        var repo = match.Groups["repo"].Value;
        if (repo.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
        {
            repo = repo[..^4];
        }

        return Owner().IsMatch(owner) && Repo().IsMatch(repo) && repo is not ("." or "..") ? owner + "/" + repo : null;
    }

    /// <summary>
    /// The release a link to a release's page names (<c>github.com/owner/repo/releases/tag/v1.2.2</c>), its tag unescaped;
    /// null for any other link, or text that isn't a GitHub project's link.
    /// </summary>
    public static string? Tag(string? link)
    {
        var text = link?.Trim() ?? string.Empty;
        if (TryParse(text) is null || ReleaseTag().Match(text) is not { Success: true } match)
        {
            return null;
        }

        var tag = Uri.UnescapeDataString(match.Groups["tag"].Value);
        return tag.Length > 0 ? tag : null;
    }

    /// <summary>
    /// What the link box starts with when From GitHub… opens: the clipboard's text when it is a github.com project's
    /// address (a bare owner/repo isn't), trimmed; else nothing. The dialog shows it selected, so typing replaces it.
    /// </summary>
    public static string FromClipboard(string? text)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        return Link().IsMatch(trimmed) && TryParse(trimmed) is not null ? trimmed : string.Empty;
    }

    /// <summary>
    /// The link dialog's check as the link is typed: the project, with no note, when Next can go on; for an app Loadout
    /// knows already (one it carries or one of <paramref name="followed"/>), the project and that app, Next opening its
    /// versions (or showing it, for one with none to choose), with a muted note; else no project and why: nothing typed yet (no note), not a GitHub project's
    /// address (muted, as it shows while the address is typed), or Loadout's own project (amber).
    /// </summary>
    public static LinkCheck Check(string? link, IEnumerable<KnownApp> followed)
    {
        ArgumentNullException.ThrowIfNull(followed);
        if (string.IsNullOrWhiteSpace(link))
        {
            return new LinkCheck(null, string.Empty, false, null);
        }

        if (TryParse(link) is not { } repository)
        {
            return new LinkCheck(null, "That isn't a GitHub project's address. Open the app's page on github.com and copy the address from the browser.", false, null);
        }

        if (string.Equals(repository, OwnRepository, StringComparison.OrdinalIgnoreCase))
        {
            return new LinkCheck(null, "That's Loadout's own project. Loadout Bay is already on this page.", true, null);
        }

        // An app with no versions to choose, as wLaunchELF: Next shows it on the page instead.
        return KnownApps.All.Concat(followed).FirstOrDefault(app => string.Equals(app.Repository, repository, StringComparison.OrdinalIgnoreCase)) is { } known
            ? new LinkCheck(
                repository,
                "Loadout already knows this app as " + known.Name + (AppVersions.HasChoice(known) ? ". Next opens its versions." : ". It has no versions to choose; Next shows it on the page."),
                false,
                known)
            : new LinkCheck(repository, string.Empty, false, null);
    }

    [GeneratedRegex(@"^(?:https?://)?(?:www\.)?github\.com/(?<owner>[^/?#\s]+)/(?<repo>[^/?#\s]+)(?:[/?#].*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Link();

    [GeneratedRegex(@"^(?<owner>[^/?#\s:\\]+)/(?<repo>[^/?#\s:\\]+)$", RegexOptions.CultureInvariant)]
    private static partial Regex Bare();

    [GeneratedRegex(@"^(?:https?://)?(?:www\.)?github\.com/[^/?#\s]+/[^/?#\s]+/releases/tag/(?<tag>[^/?#\s]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReleaseTag();

    // GitHub's names: an owner of letters, digits and single hyphens, not at either end, up to 39; a repository of
    // letters, digits, '.', '_' and '-', up to 100.
    [GeneratedRegex(@"^[A-Za-z0-9](?:[A-Za-z0-9]|-(?=[A-Za-z0-9])){0,38}$", RegexOptions.CultureInvariant)]
    private static partial Regex Owner();

    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,100}$", RegexOptions.CultureInvariant)]
    private static partial Regex Repo();
}
