using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>What a Connect says of the last change of OPL's partition (<see cref="OplMoveLook"/>), and of a setting of OPL's that is lost.</summary>
public static partial class FilesTexts
{
    /// <summary>The link and the button that ask which partition has OPL's files (<see cref="OplChoices"/>).</summary>
    public const string OplChooseLink = "Choose the partition…";

    /// <summary>The label of a finding's button; null for one that only tells.</summary>
    internal static string? OplFindingLabel(OplFinding finding) => finding.Act switch
    {
        OplFindingAct.TryAgain => OplNextLabel(OplNext.TryAgain),
        OplFindingAct.Finish => OplNextLabel(OplNext.Finish),
        OplFindingAct.SwitchTo => "Switch OPL to " + finding.To + "…",
        OplFindingAct.Choose => OplChooseLink,
        OplFindingAct.RemoveOld => RemoveOldOpl,
        OplFindingAct.Watch => OplWatchLink,
        OplFindingAct.ShowOnPc => ShowOnPcLink,
        _ => null,
    };

    /// <summary>The busy line while a change that was cut short is cleared up on the PS2.</summary>
    internal static CardNews OplClearingUp { get; } = new(
        CardNewsKind.Busy, "Clearing up an unfinished change", "The last change of OPL's partition was cut short. " + LeavePs2On)
    {
        RailLine = OplRail,
    };

    // ---- A change that was cut before OPL was switched ----

    /// <summary>
    /// W1 and W2: a move that ended before its copy was done, and its new partition as it is now. <paramref name="cut"/>, that Loadout found it
    /// cut short; else somebody stopped it, or another Loadout cleared it up, which its record doesn't tell apart.
    /// </summary>
    internal static CardNews OplCutInTheCopy(OplMoveRecord record, bool cut, bool held, BayPartitions? disk)
    {
        var left = OplNewPartitionNow(record, held, disk);
        return record.Doubt == OplMoveDoubt.MayNotLast ? OplRefusedWrite(OplUnchanged, left)
            : new(
                CardNewsKind.Warn, OplUnchanged,
                Text(
                    cut ? "It was cut short before the copy was done, as when the PS2 goes off." : "It was stopped before the copy was done.",
                    record.NewNow(held, disk) == OplNewNow.Gone ? "OPL works as before, and the unfinished copy is gone." : OplAsBefore + " " + left,
                    OplDoubt(record.Doubt)));
    }

    /// <summary>A switch without a copy that was cut before OPL was switched; <paramref name="uses"/> is the partition OPL still uses.</summary>
    internal static CardNews OplSwitchCut(string uses, OplMoveDoubt doubt) =>
        doubt == OplMoveDoubt.MayNotLast ? OplRefusedWrite(OplStill(uses), string.Empty)
        : new(CardNewsKind.Warn, OplStill(uses), Text("The switch was cut short, and nothing else was changed.", OplDoubt(doubt)));

    /// <summary>The next Connect after a change that the PS2 was asked for and that never came to its hard disk; <paramref name="still"/> as <see cref="OplStill"/> has it.</summary>
    internal static CardNews OplNeverBegan(string still) => new(
        CardNewsKind.Warn, still, "The connection was lost before the PS2 changed anything. OPL works as before.");

    /// <summary>A cut change the PS2 couldn't clear up: OPL uses what it used, and the next Connect tries again.</summary>
    internal static CardNews OplNotClearedUp(string still, string why) => new(
        CardNewsKind.Warn, still, "It was cut short, and Loadout couldn't clear that up: " + Ended(why) + " OPL works as before. Connect again to try once more.");

    /// <summary>What to add of a change that ended with something in doubt; empty for nothing.</summary>
    internal static string OplDoubtAfter(OplMoveDoubt doubt) => OplDoubt(doubt);

    // ---- OPL uses another partition than Loadout left it on ----

    /// <summary>W3. <paramref name="now"/> is the partition OPL uses, <paramref name="whole"/> the one it used before that is still there, null for none.</summary>
    internal static CardNews OplFellBack(string now, string? whole, bool isOld) => new(
        CardNewsKind.Warn, isOld ? "OPL is back on its old partition" : OplUses(now, again: false),
        Text(
            "Something other than Loadout changed that.",
            whole is null ? string.Empty : "Saves made while OPL used " + whole + " aren't lost: they are in " + whole + "."));

    // ---- Finish left as it is ----

    /// <summary>
    /// X5b, after "Leave it", with where Finish stays: the note at the top of <paramref name="uses"/>, the partition OPL uses.
    /// <paramref name="restarts"/> where only Loadout Bay's restart from there was left, and no menu.
    /// </summary>
    internal static CardNews OplMenuLeft(string uses, bool restarts) => new(
        CardNewsKind.Info, restarts ? "Loadout Bay stays where it is" : "The start-up menu stays as it is",
        "Everything works. To change it later, open " + uses + " on this tab and press Finish. The old partition can't be removed before that.");

    // ---- OPL's setting is lost ----

    internal static CardNews OplSettingLost { get; } = new(
        CardNewsKind.Warn, "OPL's setting is lost",
        "OPL may show no apps, artwork or saves, or older ones. Your files are still there. Before you start OPL, choose the partition that has them.");

    /// <summary>The same on a disk shared as PSBBN shares it, where Loadout Bay writes none (<see cref="OplSharedDisk"/>).</summary>
    internal static CardNews OplSettingLostShared { get; } = new(
        CardNewsKind.Warn, "OPL's setting is lost",
        "OPL may show no apps, artwork or saves, or older ones. Your files are still there. Loadout can't write this setting on a hard disk that may be shared with a PC, as PSBBN sets it up.");

    /// <summary>OPL has its setting again.</summary>
    internal static CardNews OplChosen(string partition) => new(
        CardNewsKind.Ok, OplUses(partition, again: true), "If this happens again, the hard disk may be failing: back up your saves on Memory cards.");

    internal static CardNews OplChoosing(string partition) => new(CardNewsKind.Busy, "Writing OPL's setting", "OPL uses " + partition + " after that. " + LeavePs2On)
    {
        RailLine = OplRail, NoStop = CloseOnceDone("writing OPL's setting"),
    };

    /// <summary>The PS2 took the choice, and its setting reads otherwise.</summary>
    internal static CardNews OplChoiceUnsure { get; } = new(
        CardNewsKind.Warn, "OPL's setting may not be right", "The hard disk may be failing. Connect again before you start OPL, and back up your saves on Memory cards.");

    /// <summary>The connection went while the setting was written.</summary>
    internal static CardNews OplChoiceUnknown { get; } = new(
        CardNewsKind.Warn, "The connection to the PS2 was lost", "OPL's setting may not be written yet. Connect again before you start OPL: if it isn't, Loadout asks again.");
}
