using System.Globalization;
using Loadout.Cards;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>The words of the removal of a partition OPL left (<see cref="OldOplRemoval"/>).</summary>
public static partial class FilesTexts
{
    internal const string RemoveOldOpl = "Remove the old partition…";

    internal const string KeepOldOpl = "Keep it";

    private const string OldOplStays = "The old partition wasn't removed";

    // ---- The offer ----

    /// <summary>X14, once, a week after the change at the earliest.</summary>
    internal static CardNews OldOplMayGo(string partition, int megabytes) => new(
        CardNewsKind.Info, "OPL's old partition can go, if you like",
        "First check on the PS2 that your games find their saves. The old partition, " + partition + ", takes " + PartitionSize(megabytes) + ", and without it OPL can't be switched back.");

    /// <summary>X14b, after "Keep it".</summary>
    internal static CardNews OldOplKept(string partition) => new(
        CardNewsKind.Info, "The old partition stays", "You can remove it on this tab at any time: right-click " + partition + ".");

    // ---- Off ----

    /// <summary>X22: what a change of OPL's partition left to do in the start-up menus is still to do.</summary>
    internal const string MenuStartsFromOld = "The start-up menu still starts programs from this partition.";

    /// <summary>For the only OPL a start-up menu starts, as <see cref="LastWayPartition"/> for Loadout Bay.</summary>
    internal static string LastOplPartition(string name) => "OPL could no longer be started: keep " + name + ", or add OPL to a start-up menu first.";

    // ---- The question ----

    internal static string AskRemoveOldOpl(string partition) => "Remove OPL's old partition, " + partition + "?";

    /// <summary>X20's first sentences: what stays, before what goes.</summary>
    internal static string RemoveOldOplBody(string partition, string now) =>
        "Your games stay, and so do the saves OPL uses now, in " + now + ". This deletes the old partition, " + partition + ".";

    /// <summary>The first line of its box, where OPL could be switched back to it.</summary>
    internal static string NoWayBackTo(string partition) => "OPL can't be switched back to " + partition + " any more.";

    /// <summary>Its sentence where all of it is copied, and how long that takes where it isn't short.</summary>
    internal static string EverythingCopiedFirst(TimeSpan takes) =>
        "Loadout copies everything in it to this PC first" + (takes < TellFrom ? "." : ", which takes " + TransferTime.Words(takes) + ".");

    internal const string FolderNotLookedInto = "Loadout can't look into a folder in it, which may hold OPL's memory cards.";

    /// <summary>"Only in +OPL: 3 files, such as APPS\NHDDL\nhddl.elf"</summary>
    internal static string OnlyInOld(string partition, IReadOnlyList<string> files) => "Only in " + partition + ": " + SuchAs(files);

    /// <summary>"Different in +OPL2: 2 files, such as CFG\SLUS_200.62.cfg"</summary>
    internal static string OtherInNew(string now, IReadOnlyList<string> files) => "Different in " + now + ": " + SuchAs(files);

    private static string SuchAs(IReadOnlyList<string> files) => Files(files.Count) + (files.Count == 1 ? ", " : ", such as ") + PathIn(files[0]);

    /// <summary>Its memory cards, where OPL left it without a copy of them, or nothing tells how: the saves OPL uses now may be the older ones.</summary>
    internal static string SavesOnlyInOld(string partition) => "Saves you made while OPL used " + partition + " may be only there.";

    /// <summary>"Free HDBoot's menu no longer looks in +OPL"</summary>
    internal static string NoLongerLooks(StartupMenu menu, string partition) => MenuNamed(menu) + (menu.IsButtons ? " no longer look in " : " no longer looks in ") + partition;

    /// <summary>For the start-up file of OSDMenu's MBR, <paramref name="file"/>, which Loadout never changes.</summary>
    internal static string FileStopsStarting(string file, string partition) => file + " still starts programs from " + partition + ", so those stop working.";

    /// <summary>X24: Loadout Bay's own <c>exit=</c> names it.</summary>
    internal static string ExitStartsFrom(string partition) => "Loadout Bay's Exit starts a program in " + partition + ". Without it, Exit opens the PS2's menu.";

    internal const string RemoveOldButton = "_Remove old partition";

    // ---- While it runs, and its end ----

    /// <summary>
    /// The rail's line; <paramref name="step"/> of <paramref name="steps"/> where there is more than one, but not <paramref name="beside"/> a
    /// percentage, for which there is no room then.
    /// </summary>
    internal static string RemovingOldRail(int step, int steps, bool beside = false) => "OPL's old partition"
        + (steps == 1 || beside ? string.Empty : " · " + step.ToString(CultureInfo.InvariantCulture) + " of " + steps.ToString(CultureInfo.InvariantCulture));

    /// <summary>The headline while the start-up menus are changed.</summary>
    internal static string TakingOutOfMenus(string partition) => "Taking " + partition + " out of the start-up menus";

    /// <summary>X15: it stopped before the partition; <paramref name="reason"/> in whole sentences.</summary>
    internal static CardNews OldOplNotRemoved(string reason) => new(
        CardNewsKind.Warn, OldOplStays, Text(Ended(reason), "Nothing in it was deleted. You can try again on this tab."));

    /// <summary>
    /// What a stop leaves in the start-up menus, which is no longer as it was: <paramref name="saved"/> were changed by then, all there were with
    /// <paramref name="all"/>.
    /// </summary>
    internal static string MenusNoLongerLook(IReadOnlyList<StartupMenu> saved, bool all, string partition) =>
        (saved.Count == 1 ? NoLongerLooks(saved[0], partition) : (all ? "The start-up menus" : Named([.. saved.Select(MenuNamed)])) + " no longer look in " + partition)
        + ": Restore previous menu… puts that back.";

    /// <summary>The connection or a menu's memory card went while the menu was changed, or nobody can tell what it holds: it is to be looked at before the PS2 goes off.</summary>
    internal static CardNews OldOplMenuCut(StartupMenu menu, SaveResult saved) => OplMenuCut(OldOplStays, menu, saved, "and");

    internal static CardNews OldOplMenuInDoubt(StartupMenu menu, IReadOnlyList<string> inDoubt, string why) => OplMenuInDoubt(OldOplStays, menu, inDoubt, why, "and");

    internal const string YouStoppedIt = "You stopped it.";

    internal const string OtherSinceAsked = "Something on the PS2 changed since Loadout asked.";

    /// <summary>Why the copy to this PC didn't come to its end, for <see cref="OldOplNotRemoved"/>, as <see cref="NotCopiedToRemove"/> has it.</summary>
    internal static string WhyNotCopied(CopyStop stop, string? at, string reason) => stop switch
    {
        CopyStop.Cancelled => YouStoppedIt,
        CopyStop.PcFull => "There isn't room on " + Drive(reason) + " for the copy on this PC. " + MakeRoomForCopies,
        CopyStop.Lost => "The connection to Loadout Bay was lost while Loadout copied its files.",
        _ => at is null || stop == CopyStop.PcFailed ? Ended(reason) : "Loadout couldn't copy " + at + " to this PC: " + Ended(reason),
    };

    /// <summary>X21; <paramref name="folder"/> has the copies, null for none, and <paramref name="other"/> is what else there is to say then.</summary>
    internal static CardNews OldOplRemoved(string? folder, string other) => new(
        CardNewsKind.Ok, "OPL's old partition is removed", folder is null || other.Length > 0 ? other : "Its files are" + InFolder(folder));

    // ---- Restore previous menu… afterwards ----

    /// <summary>X25: a version of a menu that names a partition of OPL's the disk doesn't have any more.</summary>
    internal static string FromBeforeTheRemoval(IReadOnlyList<string> partitions) =>
        "This version is from before the old partition was removed. Items that start only from " + Named(partitions) + " won't work.";
}
