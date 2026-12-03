using System.Globalization;
using System.Text.RegularExpressions;

namespace Loadout.Apps;

/// <summary>
/// An OPL that Loadout knows by what its file holds (<see cref="OplElfFacts"/>, <see cref="Of"/>): its name for the
/// PS2 Setup page ("OPL 1.1", "OPL 1.2 beta 2271"), its version in the Apps page's words ("1.1.0", "1.2 beta 2271"),
/// whether it is OPL 1.1, whether it numbers Default Menu the new way (BDM's five devices before ETH), and whether it
/// has HDD (GPT/MBR).
/// </summary>
public sealed partial record OplVersion(string Name, string Words, bool Is11, bool NewNumbering, bool HasBdmHdd)
{
    /// <summary>
    /// The first build of OPL's master with the new Default Menu numbering: Beta-2109, from the merge 90cb644
    /// (2024-08-15) of commit b390bb8.
    /// </summary>
    public const int NewNumberingFrom = 2109;

    /// <summary>The last build of OPL's master with the old numbering, Beta-2104 (d0d9f26); master had none between.</summary>
    public const int OldNumberingTo = 2104;

    /// <summary>The first build of OPL's master with HDD (GPT/MBR): Beta-2194, from the merge a626d98 (2024-12-27) of commit 626e5e4.</summary>
    public const int BdmHddFrom = 2194;

    /// <summary>The last build of OPL's master without HDD (GPT/MBR), Beta-2189 (43c2718); master had none between.</summary>
    public const int NoBdmHddTo = 2189;

    /// <summary>
    /// What Loadout knows of the OPL whose file holds <paramref name="facts"/>, or null when it is an OPL Loadout doesn't
    /// know. Only these versions, each as a whole, are known: <c>v1.1.0</c>, OPL 1.1, with neither feature's string; a
    /// beta of OPL's master, <c>v1.2.0-Beta-&lt;revision&gt;-&lt;7 hex digits&gt;</c>, whose numbering and HDD (GPT/MBR) go by
    /// its revision (<see cref="NewNumberingFrom"/>, <see cref="BdmHddFrom"/>) when the file's strings agree, and is
    /// unknown at a revision master never built between them; and a release from <c>v1.2.0</c> on, new numbering by its
    /// <c>BdmIndex</c>, HDD (GPT/MBR) by its <c>enable_bdm_hdd</c>. A release candidate, OPL 1.0, a daily build
    /// (<c>-Beta-DB-</c>), a fork's own version (<c>-dirty</c>, a suffix), or strings that disagree with the version are
    /// unknown.
    /// </summary>
    public static OplVersion? Of(OplElfFacts? facts)
    {
        if (facts is null)
        {
            return null;
        }

        if (BetaPattern().Match(facts.Version) is { Success: true } beta)
        {
            var revision = int.Parse(beta.Groups[1].Value, CultureInfo.InvariantCulture);
            var numbering = revision >= NewNumberingFrom ? true : revision <= OldNumberingTo ? false : (bool?)null;
            var bdmHdd = revision >= BdmHddFrom ? true : revision <= NoBdmHddTo ? false : (bool?)null;
            return numbering is { } isNew && bdmHdd is { } hasBdmHdd && isNew == facts.HasBdmIndex && hasBdmHdd == facts.ReadsBdmHdd
                ? new OplVersion("OPL 1.2 beta " + revision, "1.2 beta " + revision, Is11: false, isNew, hasBdmHdd)
                : null;
        }

        if (ReleasePattern().Match(facts.Version) is not { Success: true } release)
        {
            return null;
        }

        var major = int.Parse(release.Groups[1].Value, CultureInfo.InvariantCulture);
        var minor = int.Parse(release.Groups[2].Value, CultureInfo.InvariantCulture);
        var patch = int.Parse(release.Groups[3].Value, CultureInfo.InvariantCulture);
        var words = major + "." + minor + "." + patch;
        if ((major, minor, patch) == (1, 1, 0))
        {
            return !facts.HasBdmIndex && !facts.ReadsBdmHdd ? new OplVersion(KnownApps.Opl11.Title, words, Is11: true, NewNumbering: false, HasBdmHdd: false) : null;
        }

        return (major, minor) is ( > 1, _) or (1, >= 2) && facts.HasBdmIndex
            ? new OplVersion("OPL " + (patch == 0 ? major + "." + minor : words), words, Is11: false, NewNumbering: true, facts.ReadsBdmHdd)
            : null;
    }

    [GeneratedRegex(@"\Av1\.2\.0-Beta-([1-9][0-9]{0,5})-[0-9a-f]{7}\z", RegexOptions.CultureInvariant)]
    private static partial Regex BetaPattern();

    [GeneratedRegex(@"\Av(0|[1-9][0-9]{0,2})\.(0|[1-9][0-9]{0,2})\.(0|[1-9][0-9]{0,2})\z", RegexOptions.CultureInvariant)]
    private static partial Regex ReleasePattern();
}
