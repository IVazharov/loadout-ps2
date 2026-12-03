using Loadout.Drives;

namespace Loadout.Apps;

/// <summary>
/// A file of a release whose SHA-256 Loadout carries itself, as GitHub gives none for that release's files: its
/// <see cref="Name"/> and <see cref="Size"/>, its <see cref="Sha256"/>, and <see cref="ElfSha256"/>, the SHA-256 of the
/// ELF in it, by which Loadout also knows that ELF on the PS2. Each was checked against a download of the file.
/// </summary>
public sealed record PinnedAsset(string Name, long Size, string Sha256, string ElfSha256);

/// <summary>
/// An app Loadout knows and downloads from its GitHub releases for OPL's <c>APPS</c> folder on the PS2: one Loadout
/// carries (<see cref="KnownApps.All"/>), or a GitHub project it follows (<see cref="IsFollowed"/>, made by
/// <see cref="FollowedApps"/>). <see cref="Id"/> names it in Loadout's data; <see cref="Folder"/> is its folder in
/// <c>APPS</c> and <see cref="ElfName"/> the ELF there, as its <c>title.cfg</c> names it for OPL's Apps tab.
/// <see cref="Repository"/> is the GitHub repository (owner/name), <see cref="Tag"/> the release's tag, null for the
/// latest release, and <see cref="AssetPattern"/> the release's file to take, with <c>*</c> for any letters: the ELF
/// itself, or a <c>.zip</c> or <c>.7z</c> archive holding it; for a followed project, the file it was installed from,
/// found again in a newer release by <see cref="ReleaseFiles.Match"/>.
/// </summary>
public sealed record KnownApp(string Id, string Title, string Folder, string ElfName, string Repository, string? Tag, string AssetPattern)
{
    /// <summary>
    /// For a GitHub project Loadout follows, how its copies follow its releases unless their <c>loadout.cfg</c> says
    /// otherwise; null for the apps Loadout carries, whose ways <see cref="AppVersions.DefaultFollow"/> gives.
    /// </summary>
    public FollowMode? Follows { get; init; }

    /// <summary>For a followed project, the program's path in <see cref="AssetPattern"/>'s archive, empty for a bare ELF.</summary>
    public string Program { get; init; } = string.Empty;

    /// <summary>True for a GitHub project Loadout follows, rather than an app it carries.</summary>
    public bool IsFollowed => Follows is not null;

    /// <summary>
    /// The app's name without a version, such as <c>Open PS2 Loader</c> for both OPLs: what a copy on the PS2 is
    /// called when Loadout knows the app only by its folder's or its ELF's name, not its version.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>The release's file with the SHA-256 Loadout carries for it, for a release GitHub gives no SHA-256 for; null when GitHub's is used.</summary>
    public PinnedAsset? Pinned { get; init; }

    /// <summary>The ELF's name in an archive: <see cref="ElfName"/> with any letters before its extension, such as <c>OPNPS2LD*.ELF</c>.</summary>
    public string ElfPattern => Path.GetFileNameWithoutExtension(ElfName) + "*" + Path.GetExtension(ElfName);
}

/// <summary>The apps Loadout offers to put on the PS2.</summary>
public static class KnownApps
{
    private const string OplName = "Open PS2 Loader";

    /// <summary>wLaunchELF's rolling build of its latest changes, which GitHub keeps under the tag <c>latest</c>.</summary>
    public static readonly KnownApp WLaunchElf = new("wlaunchelf", "wLaunchELF", "wLaunchELF", "BOOT.ELF", "ps2homebrew/wLaunchELF", "latest", "BOOT.ELF")
    {
        Name = "wLaunchELF",
    };

    /// <summary>NHDDL, which comes with Neutrino: <see cref="NhddlPackage"/> fetches both.</summary>
    public static readonly KnownApp Nhddl = new("nhddl", "NHDDL", "NHDDL", "nhddl.elf", "pcm720/nhddl", null, "nhddl-*.zip")
    {
        Name = "NHDDL",
    };

    /// <summary>OPL's rolling build towards 1.2, a beta, under the tag <c>latest</c>, whose release has the ELF itself.</summary>
    public static readonly KnownApp Opl12Beta = new(
        "opl-1.2-beta", "OPL 1.2 beta", "OPL-1.2-beta", "OPNPS2LD.ELF", "ps2homebrew/Open-PS2-Loader", "latest", "OPNPS2LD.ELF")
    {
        Name = OplName,
    };

    /// <summary>
    /// OPL 1.1.0, the last release that isn't a beta. Its release has the ELF in a 7z archive and gives no SHA-256 for
    /// it, so Loadout carries the archive's and the ELF's.
    /// </summary>
    public static readonly KnownApp Opl11 = new("opl-1.1", "OPL 1.1", "OPL-1.1", "OPNPS2LD.ELF", "ps2homebrew/Open-PS2-Loader", "v1.1.0", "OPNPS2LD-v*.7z")
    {
        Name = OplName,
        Pinned = new PinnedAsset(
            "OPNPS2LD-v1.1.0.7z",
            1_238_940,
            "869b51f2c9c442c79f9545a57d65ed1a28a47b19fb82ac7d307ad6cb30ddd4ed",
            "dd6036a06a5c3ec6482625f2e4687af76448fe46a1b58049c00ea35741499520"),
    };

    public static IReadOnlyList<KnownApp> All { get; } = [WLaunchElf, Nhddl, Opl12Beta, Opl11];

    /// <summary>True for OPL 1.1 and the 1.2 beta.</summary>
    public static bool IsOpl(KnownApp? app) => app is not null && (app.Id == Opl11.Id || app.Id == Opl12Beta.Id);

    /// <summary>The known app with this <see cref="KnownApp.Id"/>, or null.</summary>
    public static KnownApp? ForId(string? id) => All.FirstOrDefault(app => string.Equals(app.Id, id, StringComparison.Ordinal));

    /// <summary>
    /// The known app whose ELF has this SHA-256 by the file Loadout carries the SHA-256 of, with its release's version,
    /// such as OPL 1.1's <c>1.1.0</c>; null for any other.
    /// </summary>
    public static (KnownApp App, string Version)? ForPinnedElf(string? sha256)
    {
        var app = sha256 is null ? null : All.FirstOrDefault(known => string.Equals(known.Pinned?.ElfSha256, sha256, StringComparison.OrdinalIgnoreCase));
        return app is null ? null : (app, LoaderVersion.Parse(app.Tag)?.Text ?? app.Tag ?? string.Empty);
    }

    /// <summary>
    /// The known app an ELF's name tells, in any case: <c>OPNPS2LD*.ELF</c> is OPL (1.1 when the name says
    /// <c>v1.1</c>, else the 1.2 beta, which an update puts in its place), <c>nhddl*.elf</c> NHDDL, <c>WLE*.ELF</c> and
    /// <c>wLaunchELF*.ELF</c> wLaunchELF. A name doesn't tell the version. Null for a name such as <c>BOOT.ELF</c>,
    /// which many apps use.
    /// </summary>
    public static KnownApp? ForElfName(string? elfName)
    {
        if (elfName is null || !elfName.EndsWith(".elf", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (elfName.StartsWith("OPNPS2LD", StringComparison.OrdinalIgnoreCase))
        {
            return elfName.Contains("v1.1", StringComparison.OrdinalIgnoreCase) ? Opl11 : Opl12Beta;
        }

        return elfName.StartsWith("nhddl", StringComparison.OrdinalIgnoreCase) ? Nhddl
            : elfName.StartsWith("WLE", StringComparison.OrdinalIgnoreCase) || elfName.StartsWith("wLaunchELF", StringComparison.OrdinalIgnoreCase) ? WLaunchElf
            : null;
    }

    /// <summary>
    /// The known app in an <c>APPS</c> folder, and how its name tells it: a known app's own folder, else its ELF's name,
    /// else a folder named <c>wLaunchELF…</c> or <c>WLE…</c>; null when none tells.
    /// </summary>
    public static (KnownApp App, AppKnownBy By)? For(string folder, string elfName)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (All.FirstOrDefault(app => string.Equals(app.Folder, folder, StringComparison.OrdinalIgnoreCase)) is { } own)
        {
            return (own, AppKnownBy.Folder);
        }

        if (ForElfName(elfName) is { } named)
        {
            return (named, AppKnownBy.ElfName);
        }

        return folder.StartsWith("wLaunchELF", StringComparison.OrdinalIgnoreCase) || folder.StartsWith("WLE", StringComparison.OrdinalIgnoreCase)
            ? (WLaunchElf, AppKnownBy.Folder)
            : null;
    }

    /// <summary>True when <paramref name="name"/> matches <paramref name="pattern"/>, where <c>*</c> stands for any letters.</summary>
    public static bool Matches(string pattern, string name, StringComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(name);
        var parts = pattern.Split('*');
        if (parts.Length == 1)
        {
            return string.Equals(pattern, name, comparison);
        }

        if (!name.StartsWith(parts[0], comparison) || !name.EndsWith(parts[^1], comparison) || name.Length < parts[0].Length + parts[^1].Length)
        {
            return false;
        }

        var at = parts[0].Length;
        var end = name.Length - parts[^1].Length;
        foreach (var part in parts[1..^1])
        {
            var found = name.IndexOf(part, at, end - at, comparison);
            if (found < 0)
            {
                return false;
            }

            at = found + part.Length;
        }

        return true;
    }
}
