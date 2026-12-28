namespace Loadout.Apps;

/// <summary>
/// The names Loadout gives the launchers that start the PS2 from a memory card, as its texts say them, and the test for
/// FreeMcBoot's multi-install records: one definition for the rules of the Memory cards tab (CardFacts, CardRules) and
/// the ways to start Loadout Bay (BayWays), so they can't drift apart.
/// </summary>
internal static class LauncherNames
{
    internal const string FreeMcBoot = "FreeMcBoot";

    internal const string Ps2bbl = "PS2BBL";

    internal const string OsdMenu = "OSDMenu";

    internal const string OpenTuna = "OpenTuna";

    internal const string FunTuna = "FunTuna";

    internal const string FortuNa = "FortuNa";

    /// <summary>
    /// True for a path (one of Loadout Bay's markers, <c>mc0:/SYS-CONF/FMCBUINST.dat</c>) to a FreeMcBoot multi-install's
    /// record in SYS-CONF, <c>FMCBUINST.dat</c> or <c>uninstall.dat</c>, in any case.
    /// </summary>
    internal static bool IsMultiInstallRecord(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return path.EndsWith("/SYS-CONF/FMCBUINST.dat", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("/SYS-CONF/uninstall.dat", StringComparison.OrdinalIgnoreCase);
    }
}
