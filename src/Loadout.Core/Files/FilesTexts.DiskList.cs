using Loadout.Bay;
using Loadout.Cards;

namespace Loadout.Files;

/// <summary>
/// The words for a hard disk's list of games and partitions that is damaged (<see cref="BayPartitionCheck"/>), the same on the Files tab,
/// Installed Games and Install: the news, the one question before a repair, and what came of it. Nothing here asks unasked.
/// </summary>
public static partial class FilesTexts
{
    /// <summary>The link beside <see cref="ListDamaged"/>'s news of a list that can be repaired.</summary>
    public const string RepairLink = "Repair…";

    /// <summary>Its tooltip.</summary>
    public const string RepairTip = "Loadout looks at the list once more and asks before it changes anything.";

    /// <summary>Why Install is off meanwhile.</summary>
    public const string RepairFirst = "Repair the hard disk's list of games first.";

    /// <summary>On Installed Games, whose list of games the disk's own error kept from being read, with <see cref="OpenFiles"/> beside it.</summary>
    public const string FilesChecksList = "PS2 Setup's Files tab can check the disk's list of games, and repair it where that's safe.";

    /// <summary>Beside the games Installed Games still shows from its last read.</summary>
    public const string ListFromBefore = "The list is from before.";

    /// <summary>The row under HARD DISK in place of the partitions, and its second line (<see cref="ListRowState"/>).</summary>
    public const string ListRow = "Can't be listed";

    private const string TheList = "The hard disk's list of games";
    private const string UntilRepaired = "Until it's repaired, Loadout can't list, install or delete games.";
    private const string LeavePs2On = "Leave the PS2 on until it's done.";

    public static string ListRowState(BayPartitionCheck check) => IsRepairable(check) ? "Its list needs a repair" : "Its list is damaged";

    /// <summary>What is wrong with a list that isn't whole; with <see cref="RepairLink"/> beside it where <see cref="IsRepairable"/>.</summary>
    public static CardNews ListDamaged(BayPartitionCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);
        return ListDamaged(check, asked: check.Repaired);
    }

    // With asked, after a repair was asked for: that nothing was changed isn't known then.
    private static CardNews ListDamaged(BayPartitionCheck check, bool asked) =>
        IsRepairable(check) ? new(CardNewsKind.Warn, TheList + " needs a repair", RepairableDetail(check))
            : new(
                CardNewsKind.Error, "Loadout can't use the hard disk's list of games",
                BrokenDetail(check.Reason) + (asked ? string.Empty : " Loadout changed nothing.")
                    + " OPL may still play your games; don't install or delete any on this disk, in OPL either.");

    public static bool IsRepairable(BayPartitionCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);
        return check.State == BayPartitionListState.Repairable;
    }

    /// <summary>The question before a repair, by a look at the list right before it. Only its yes sends one.</summary>
    public static FileQuestion AskRepair(BayPartitionCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);
        var back = Counted(check.GamesBack, check.PartitionsBack);
        return new FileQuestion(
            "Repair the hard disk's list of games?",
            Text(
                back.Length == 0 ? check.Games == 0 ? "Loadout mends only the list." : (check.Games == 1 ? "Your game stays as it is" : "Your " + Games(check.Games) + " stay as they are") + ": Loadout mends only the list."
                    : "This brings back " + back + ". " + (check.Games == 0 ? "Loadout mends only the list." : "The other " + (check.Games == 1 ? "game stays as it is." : Games(check.Games) + " stay as they are.")),
                "A list can break like this when the PS2 goes off during an install or a delete.",
                LeavePs2On),
            CardQuestionKind.Warn, true, "_Repair", "Not now")
        {
            Note = check.Kind != BayPartitionRepairKind.Gap ? "If there is a game Loadout can't see past the list's end, it stays hidden, and a later install may write over it."
                : check.Warning.Contains("shows signs of a game", StringComparison.Ordinal)
                    ? "There may be a game or files in the gap itself, perhaps deleted earlier. They don't come back, and a later install may write over them."
                : "A game that was in the gap itself doesn't come back, and a later install may write over it.",
            NoteWarns = true,
        };
    }

    public static CardNews Repairing { get; } = new(CardNewsKind.Busy, "Repairing the hard disk's list of games", LeavePs2On) { RailLine = "Repairing the list of games", NoStop = CloseOnceDone("repairing the hard disk's list of games") };

    /// <summary>
    /// At Connect, before anything is asked for: the hard disk waits with an earlier change of the list
    /// (<see cref="BayConsoleInfo.DiskChangeHeld"/>). Null when nothing waits.
    /// </summary>
    public static CardNews? ChangeWaits(BayConsoleInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        return info.DiskChangeHeld
            ? new(
                CardNewsKind.Warn, "The hard disk still can't finish an earlier change",
                "The games OPL lists still work, but nothing can be installed or removed until it can. Switch the PS2 off and on, start Loadout Bay, then connect. "
                    + "If this comes back, the hard disk is probably failing: back up your saves.")
            : null;
    }

    /// <summary>A repair whose end didn't come, or that the disk failed.</summary>
    public static CardNews RepairNotFinished { get; } =
        new(CardNewsKind.Error, "The repair didn't finish", "Start Loadout Bay on the PS2 again, then Connect again: Loadout looks at the list once more.");

    /// <summary>What a repair's answer says: repaired, whole before it, or a list Loadout Bay leaves as it is.</summary>
    public static CardNews RepairAnswered(BayPartitionCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);
        var back = Counted(check.GamesBack, check.PartitionsBack);
        return check.State != BayPartitionListState.Whole ? ListDamaged(check, asked: true)
            : !check.Repaired ? new(CardNewsKind.Info, "The list doesn't need a repair any more", "Nothing was changed.")
            : new(
                CardNewsKind.Ok, TheList + " is repaired",
                back.Length > 0 ? back + (check.GamesBack + check.PartitionsBack == 1 ? " is back." : " are back.")
                    : check.Games == 0 ? string.Empty : check.Games == 1 ? "Your game is there." : "All " + Games(check.Games) + " are there.");
    }

    /// <summary>
    /// After a change the hard disk didn't take (<see cref="LoadoutBayException.DiskChangeFailed"/>), whose message says what wasn't
    /// done: with the look at the list after it, only a whole one means that the disk may be failing, and a damaged one is what to say.
    /// Null where that look couldn't be made.
    /// </summary>
    public static string ChangeNotTaken(string message, BayPartitionCheck? look) => Text(
        message,
        look is null ? string.Empty
            : look.State == BayPartitionListState.Whole ? "The disk may be failing."
            : ListDamaged(look).Headline + ".");

    private static string RepairableDetail(BayPartitionCheck check)
    {
        var back = Counted(check.GamesBack, check.PartitionsBack);
        var one = check.GamesBack + check.PartitionsBack == 1;
        return check.Kind == BayPartitionRepairKind.Gap
            ? back.Length == 0 ? "No game is missing. " + UntilRepaired
                : back + (one ? " doesn't show, in OPL either. It's still on the hard disk, and the repair brings it back." : " don't show, in OPL either. They're still on the hard disk, and the repair brings them back.")
            : Text(
                check.Games == 0 ? string.Empty
                    : check.Kind == BayPartitionRepairKind.Last ? "The " + Games(check.Games) + " before the last entry" + (check.Games == 1 ? " is there." : " are there.")
                    : check.Games == 1 ? "The 1 game in the list is there."
                    : "All " + Games(check.Games) + " in the list are there.",
                UntilRepaired);
    }

    // The reasons that leave a game or a piece of one out of the list.
    private static readonly string[] LosesOne = ["stops before its last entry", "goes on past the place", "is missing from"];

    // By Loadout Bay's own sentences (parts.c), which Logs has whole; any other is a damage it can't repair safely.
    private static string BrokenDetail(string reason) =>
        reason.Contains("can't be read", StringComparison.Ordinal) ? "A part of it can't be read. Try once more; if it stays so, the hard disk may be failing: copy what you want to keep."
        : reason.Contains("PSBBN", StringComparison.Ordinal) ? "This disk is shared with a PC's partitions, as PSBBN sets it up, so Loadout doesn't repair it."
        : LosesOne.Any(words => reason.Contains(words, StringComparison.Ordinal)) ? "A game may be missing from it, and a repair could lose that game for good."
        : "It's damaged in a way Loadout can't repair safely.";

    private static string Games(int count) => Number(count) + (count == 1 ? " game" : " games");

    // "12 games and 1 partition", without what is none; empty for neither.
    private static string Counted(int games, int partitions) => string.Join(
        " and ", new[] { games == 0 ? null : Games(games), partitions == 0 ? null : Number(partitions) + (partitions == 1 ? " partition" : " partitions") }.OfType<string>());
}
