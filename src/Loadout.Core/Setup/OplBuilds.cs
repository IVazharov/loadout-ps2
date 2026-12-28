using System.Globalization;
using Loadout.Apps;

namespace Loadout.Setup;

/// <summary>
/// An OPL on the PS2: its name (by the version inside its file, such as "OPL 1.2 beta 2271", else the known one's
/// title, such as "OPL 1.2 beta", else the app's name without a version), whether Loadout knows its build, whether it is
/// OPL 1.1, whether it numbers Default Menu the new way (BDM's five devices before ETH), and whether it has HDD
/// (GPT/MBR). An OPL Loadout doesn't know has neither.
/// </summary>
public sealed record OplBuild(string Name, bool Known, bool Is11, bool NewNumbering, bool HasBdmHdd)
{
    /// <summary>
    /// For a 1.2 beta Loadout knows only by the SHA-256 of its own download, the day its rolling build was published,
    /// which its words name ("OPL 1.2 beta built 26 Dec 2024"); null for any other.
    /// </summary>
    public DateOnly? Built { get; init; }

    /// <summary>
    /// For the copy in a partition OPL left that a start-up menu starts until Finish on the Files tab (<see cref="OldStarts"/>); null for any other.
    /// Its file isn't read, and after an update of OPL it may be another build than the one in use.
    /// </summary>
    internal OldStart? Old { get; init; }
}

/// <summary>
/// The OPLs on the PS2 (<see cref="Of"/>), and what they tell the PS2 Setup page: which settings all of them know, how
/// they number Default Menu, and their labels.
/// </summary>
public sealed record OplBuilds(IReadOnlyList<OplBuild> All)
{
    /// <summary>
    /// The day OPL's master got HDD (GPT/MBR), <c>enable_bdm_hdd</c>: the merge a626d98 of ps2homebrew/Open-PS2-Loader,
    /// Beta-2194 (<see cref="OplVersion.BdmHddFrom"/>), not 15 Dec 2024, the day of its branch's commit 626e5e4, which a
    /// rolling build published before the merge doesn't have.
    /// </summary>
    public static readonly DateOnly BdmHddSince = new(2024, 12, 27);

    /// <summary>
    /// The day OPL's master numbered Default Menu anew (BDM's five devices before ETH): the merge 90cb644, Beta-2109
    /// (<see cref="OplVersion.NewNumberingFrom"/>), not 6 Aug 2024, the day of its branch's commit b390bb8.
    /// </summary>
    public static readonly DateOnly NewNumberingSince = new(2024, 8, 15);

    // The word each OPL's name starts with, which the summary says once.
    private const string OplWord = "OPL ";

    /// <summary>True when any OPL is on the PS2.</summary>
    public bool Any => All.Count > 0;

    /// <summary>True when an OPL on the PS2 is one whose build Loadout doesn't know.</summary>
    public bool AnyUnknown => All.Any(build => !build.Known);

    /// <summary>True when every OPL on the PS2 has HDD (GPT/MBR): there is one, and each is known and has it.</summary>
    public bool KnowsBdmHdd => Any && All.All(build => build.Known && build.HasBdmHdd);

    /// <summary>
    /// How the OPLs on the PS2 number Default Menu: <see cref="OplNumbering.New"/> when each is known and numbers it the
    /// new way, <see cref="OplNumbering.Old"/> when each is known and numbers it the old way (1.1, a beta before
    /// Beta-2109), else (both kinds, an unknown one, or none) <see cref="OplNumbering.Mixed"/>.
    /// </summary>
    public OplNumbering Numbering =>
        !Any || AnyUnknown ? OplNumbering.Mixed
        : All.All(build => build.NewNumbering) ? OplNumbering.New
        : All.All(build => !build.NewNumbering) ? OplNumbering.Old
        : OplNumbering.Mixed;

    /// <summary>True when the OPLs on the PS2 are only 1.1s, whose TV labels the page then uses.</summary>
    public bool Labels11 => Any && All.All(build => build.Known && build.Is11);

    /// <summary>
    /// The known OPLs, for the page's summary, 1.1 first and each name once: "OPL 1.2 beta 2271", "OPL 1.1 + 1.2 beta",
    /// "OPL 1.1 + 1.2 beta 2169 + 1.2 beta 2271"; empty when none is known.
    /// </summary>
    public string Summary
    {
        get
        {
            var parts = All.Where(build => build.Known)
                .OrderBy(build => build.Is11 ? 0 : 1)
                .Select(build => build.Name.StartsWith(OplWord, StringComparison.Ordinal) ? build.Name[OplWord.Length..] : build.Name)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            return parts.Count == 0 ? string.Empty : OplWord + string.Join(" + ", parts);
        }
    }

    /// <summary>
    /// The OPLs on the PS2: each app in OPL's <c>APPS</c> that is OPL 1.1 or the 1.2 beta and still runs (not one Loadout
    /// Bay removed), known by the version inside its ELF when <see cref="OplVersion.Of"/> knows it (<see
    /// cref="PsApp.ElfFacts"/>), else when Loadout knows its ELF by its SHA-256, 1.1 then (unless its file, read, holds
    /// <c>enable_bdm_hdd</c> or <c>BdmIndex</c>), or a beta whose version is the day its rolling build was published
    /// (<c>yyyy-MM-dd</c>), its numbering and HDD (GPT/MBR) by that day (<see cref="NewNumberingSince"/>, <see
    /// cref="BdmHddSince"/>) where its file, when read, holds the feature's string; any other, and a copy of a GitHub
    /// project Loadout follows whose ELF has OPL's name (a fork of OPL), unknown. Any other app whose ELF holds an OPL's
    /// version text (<see cref="PsApp.ElfFacts"/>), under whatever name, is the OPL that version names, or unknown when
    /// <see cref="OplVersion.Of"/> doesn't know it. Then each file a launcher starts outside
    /// <c>APPS</c> whose name is OPL's, unknown, as its ELF isn't read; without OPL's partition there is no <c>APPS</c>, so
    /// each such file counts. One in a partition OPL left counts while a menu starts it (<see cref="OplBuild.Old"/>), and not where
    /// it is only the next choice after the one in use (<see cref="OldStarts.IsOnlySecond"/>).
    /// A PS2 with OPL's settings file where no OPL was found counts one unknown OPL.
    /// </summary>
    public static OplBuilds Of(SetupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var builds = new List<OplBuild>();
        foreach (var app in snapshot.Apps.Where(app => !app.IsLoadoutBay && !app.IsRemoved))
        {
            if (KnownApps.IsOpl(KnownApps.ForElfName(app.Boot))
                && app.Follow is { } follow
                && !string.Equals(follow.Repository, KnownApps.Opl12Beta.Repository, StringComparison.OrdinalIgnoreCase))
            {
                builds.Add(Unknown(app.Known?.Name ?? app.Title));
            }
            else if (KnownApps.IsOpl(app.Known))
            {
                builds.Add(Build(app));
            }
            else if (app.ElfFacts is { } facts)
            {
                // An OPL under a name of the user's choice (Add an app → From a file… stores it as BOOT.ELF), told by the
                // version inside its file; one whose version Loadout doesn't know is an OPL it doesn't know.
                builds.Add(OplVersion.Of(facts) is { } read ? new OplBuild(read.Name, Known: true, read.Is11, read.NewNumbering, read.HasBdmHdd) : Unknown(app.Title));
            }
        }

        // PsApps.AppsFolder needs OPL's partition, so without one no launch target is in APPS.
        var apps = snapshot.HasOplPartition ? PsApps.AppsFolder(snapshot.Info) + "/" : null;
        var targets = snapshot.Info.LaunchPaths
            .Concat(snapshot.Info.LaunchBy.Select(pair => pair.TargetPath))
            .Where(path => apps is null || !path.StartsWith(apps, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        var old = new Lazy<IReadOnlyList<OldStart>>(() => OldStarts.Of(snapshot));
        foreach (var target in targets)
        {
            if (KnownApps.ForElfName(target[(target.LastIndexOfAny(['/', ':']) + 1)..]) is { } named && KnownApps.IsOpl(named) && !OldStarts.IsOnlySecond(snapshot, target))
            {
                var start = old.Value.FirstOrDefault(each =>
                    string.Equals(MenuTargets.HardDiskPath(MenuTargets.WithoutRunKelf(each.Value)), MenuTargets.HardDiskPath(target), StringComparison.OrdinalIgnoreCase));
                builds.Add(Unknown(named.Name) with { Old = start });
            }
        }

        if (builds.Count == 0 && SetupReader.OplFolders(snapshot.Info).Any(folder => IsThere(snapshot.File(Join(folder, "conf_opl.cfg")))))
        {
            builds.Add(Unknown(KnownApps.Opl12Beta.Name));
        }

        return new OplBuilds(builds);
    }

    // An app known as OPL 1.1 or the beta: known by the version inside its file, else by its SHA-256 only, and a beta
    // only with its build's day. A file that was read vetoes what its SHA-256 would give: a 1.1 whose file holds a
    // feature's string is unknown, and a beta has a feature its day gives only when its file holds that feature's string.
    private static OplBuild Build(PsApp app)
    {
        var facts = app.ElfFacts;
        if (OplVersion.Of(facts) is { } read)
        {
            return new OplBuild(read.Name, Known: true, read.Is11, read.NewNumbering, read.HasBdmHdd);
        }

        if (app.KnownBy != AppKnownBy.Hash)
        {
            return Unknown(app.Known!.Name);
        }

        if (app.Known!.Id == KnownApps.Opl11.Id)
        {
            return facts is { ReadsBdmHdd: true } or { HasBdmIndex: true }
                ? Unknown(app.Known.Name)
                : new OplBuild(KnownApps.Opl11.Title, Known: true, Is11: true, NewNumbering: false, HasBdmHdd: false);
        }

        return DateOnly.TryParseExact(app.Version, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var built)
            ? new OplBuild(
                KnownApps.Opl12Beta.Title,
                Known: true,
                Is11: false,
                NewNumbering: built >= NewNumberingSince && (facts is null || facts.HasBdmIndex),
                HasBdmHdd: built >= BdmHddSince && (facts is null || facts.ReadsBdmHdd)) { Built = built }
            : Unknown(app.Known.Name);
    }

    private static OplBuild Unknown(string name) => new(name, Known: false, Is11: false, NewNumbering: false, HasBdmHdd: false);

    // A file the read found: with its bytes, or one Loadout Bay listed but couldn't read.
    private static bool IsThere(SetupFile file) => file.Content is not null || file.Error is not null;

    private static string Join(string folder, string name) => folder.EndsWith('/') ? folder + name : folder + "/" + name;
}
