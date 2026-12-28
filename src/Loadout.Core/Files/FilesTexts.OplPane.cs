using System.Globalization;
using Loadout.Cards;

namespace Loadout.Files;

/// <summary>What the Files tab says of the partition OPL uses and of those it left: their rows, notes, links and menu items.</summary>
public static partial class FilesTexts
{
    // ---- What can be done ----

    /// <summary>The link behind the room of OPL's partition: "3.8 MB free of 128 MB · Change size…".</summary>
    internal const string ChangeOplSizeLink = "Change size…";

    internal const string ChangeOplSizeItem = "Change OPL's partition _size…";

    internal const string ChangeOplSizeTip = "Loadout shows the sizes that fit, and what it copies, before anything is changed.";

    /// <summary>The same where the PS2's Loadout Bay is too old for it (<see cref="OplPane.StartsBay"/>).</summary>
    internal const string ChangeOplSizeStartsBayTip =
        "Loadout first starts its own Loadout Bay on the PS2, from memory, as the one there is too old for this. Then it shows the sizes that fit, before anything is changed.";

    /// <summary>Whether a switch from the partition OPL uses, <paramref name="now"/>, goes back to an older one, as its question then says it.</summary>
    internal static bool IsBack(string to, string now) => OplNumber(to) < OplNumber(now);

    /// <summary>"Switch OPL back to +OPL…", and on to a newer one "Switch OPL to +OPL2…", as its question then says it.</summary>
    internal static string SwitchOplLink(string to, bool back) => "Switch OPL " + (back ? "back " : string.Empty) + "to " + to + "…";

    /// <summary>The same behind the room of the partition <paramref name="to"/> itself: a long name, which stands at the start of that line, would be cut.</summary>
    internal static string SwitchOplHeader(string to, bool back) => SwitchOplLink(to.Length > 14 ? "this one" : to, back);

    /// <summary>The same as a menu's item, with its access key; a name's own underscores stay.</summary>
    internal static string SwitchOplItem(string to, bool back) =>
        (back ? "Switch OPL _back to " : "_Switch OPL to ") + to.Replace("_", "__", StringComparison.Ordinal) + "…";

    internal static string SwitchOplTip(string to) => "OPL then uses what is in " + to + ". Loadout first says what isn't in it.";

    /// <summary>What a change left to do, in a menu; its tooltip is <see cref="OplFinishTip"/>.</summary>
    internal const string FinishOplItem = "_Finish the change of OPL's partition";

    /// <summary>X22's button, beside <see cref="MenuStartsFromOld"/>, and the Start-up menu tab's, for <paramref name="one"/> item or button "Start it from +OPL2".</summary>
    internal static string StartThemFrom(string partition, bool one = false) => (one ? "Start it from " : "Start them from ") + partition;

    /// <summary>The link that shows a change of OPL's partition that runs, to its end.</summary>
    public const string OplWatchLink = "Show its progress";

    // ---- The rows ----

    /// <summary>X8: the partition OPL left last, before its size.</summary>
    internal const string OldOplHolds = "OPL's old partition, kept as a backup";

    /// <summary>The same for one it left before that.</summary>
    internal const string OlderOplHolds = "An older backup";

    /// <summary>X8's tooltip; <paramref name="until"/> is null where the day isn't known, and <paramref name="switches"/> the label of what goes back to it.</summary>
    internal static string OldOplTip(DateOnly? until, string switches) => Used(until) + ". It's a backup: " + switches + " goes back to it, without the saves made since.";

    /// <summary>The tooltip of an older one; <paramref name="removes"/> where it can go now.</summary>
    internal static string OlderOplTip(bool removes) => removes ? OlderOplHolds + ". You can remove it." : OlderOplHolds + ".";

    /// <summary>The one OPL used last, where it uses an older one again (<see cref="OplLeftAs.Before"/>).</summary>
    internal const string OplBeforeHolds = "OPL used this one before";

    internal static string OplBeforeTip(DateOnly? until, string switches) => Used(until) + ". " + switches + " goes back to it, without the saves made since.";

    /// <summary>The whole copy of a move that was cut at its last step (<see cref="OplLeftAs.Copy"/>).</summary>
    internal const string OplCopyHolds = "A copy from the last change of OPL's partition";

    internal static string OplCopyTip(string switches) => "The change was cut short at its last step. This copy is ready: " + switches + " goes on with it.";

    private static string Used(DateOnly? until) =>
        "OPL used this partition " + (until is { } day ? "until " + day.ToString("d MMM yyyy", CultureInfo.InvariantCulture) : "before");

    // ---- The notes ----

    /// <summary>At the top of a partition OPL doesn't use, while it uses <paramref name="now"/>.</summary>
    internal static string OldOplNote(OplLeftAs what, string now) => what switch
    {
        OplLeftAs.Before => "OPL used this partition before. It uses " + now + " now.",
        OplLeftAs.Copy => "A copy from the last change: OPL uses " + now + ", not this one.",
        _ => "A backup: OPL uses " + now + " now, and doesn't see what changes here.",
    };

    /// <summary>At the top of the partition Loadout Bay goes by, while it isn't known which one OPL uses (<see cref="OplPane.NoWrites"/>).</summary>
    internal const string MayNotBeOpls = "OPL may use another partition, so nothing is changed here.";

    /// <summary>At the top of OPL's own, while a start-up menu still starts programs from one it left.</summary>
    internal const string MenuStillStartsFromOld = "The start-up menu still starts programs from the old partition.";

    /// <summary>
    /// Why the last way to start Loadout Bay stays while <paramref name="menu"/> ("Free HDBoot's menu", "PS2BBL's buttons") still starts the one in
    /// a partition OPL left.
    /// </summary>
    internal static string BayStartsFromOld(string menu, bool isButtons, string partition) =>
        "Loadout Bay could no longer be started. " + menu + (isButtons ? " still start" : " still starts") + " the Loadout Bay in " + partition + ". Press Finish on the Files tab first.";

    /// <summary>
    /// The same beside that menu itself, in a narrow line: what comes first. <paramref name="link"/> is the button of the line above it that does it
    /// (<see cref="StartThemFrom"/>), null where that menu has none.
    /// </summary>
    internal static string FinishFirst(string? link) => link is null ? "Loadout Bay could no longer be started. Press Finish on the Files tab first." : "First: " + link + ", above.";

    /// <summary>Why OPL's settings show less until Finish: the menu starts an OPL whose file Loadout didn't read.</summary>
    internal static string OplStartsFromOld(string menu, bool isButtons, string partition) =>
        menu + (isButtons ? " still start" : " still starts") + " the old copy of OPL in " + partition + ". After Finish, on the Files tab, all settings show.";

    /// <summary>The same where only Loadout Bay still runs from there.</summary>
    internal const string BayStillRunsFromOld = "Loadout Bay still runs from the old partition.";
}
