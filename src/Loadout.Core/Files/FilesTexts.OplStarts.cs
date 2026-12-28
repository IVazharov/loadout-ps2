using Loadout.Cards;

namespace Loadout.Files;

/// <summary>The words of the partitions OPL left.</summary>
public static partial class FilesTexts
{
    /// <summary>What goes with the partition OPL left last, first in Remove partition…'s question.</summary>
    internal static string NoSwitchBack(string left, string next) => "OPL used " + left + " until it moved to " + next + ". Without " + left + ", OPL can't be switched back.";

    /// <summary>The same for a new partition that OPL may have used: kept after a move was cut, or left by OPL without a switch back.</summary>
    internal static string NoSwitchToKept(string kept) => "OPL may have used " + kept + " for a while, so saves may be in it.";

    // ---- Which start it was ----

    /// <summary>
    /// What the person is asked where a start from the new partition looks like a start-up menu's (<see cref="OplStartQuestion"/>). It says
    /// what a wrong answer costs, and gives none away.
    /// </summary>
    internal const string AskHowStarted = "How did you start Loadout Bay this time?";

    internal const string AskHowStartedBody =
        "The old partition can go only if the PS2 starts without it. If you aren't sure, say so: otherwise OPL and Loadout Bay may be gone from the PS2's menu afterwards.";

    /// <summary>After it, where the one start-up menu in the PS2 now is <paramref name="launcher"/>'s: that is the one the answer is about.</summary>
    internal static string AboutThisMenu(string launcher) =>
        "This is about " + launcher + ", as that is in the PS2 now. If you started the PS2 with a memory card that is out, choose \"" + StartNotSure.Replace(' ', '\u00A0') + "\".";

    internal const string StartNotSure = "I'm not sure";

    /// <summary>The yes: an item of the menu, a button of PS2BBL's or FreeMcBoot's, or no button at all. OPL's Apps are a menu too, but never the first one.</summary>
    internal const string StartedAsThePs2Started = "From the first menu, before OPL (or with a button held, or by itself)";

    /// <summary>OPL and wLaunchELF are themselves items of that menu.</summary>
    internal const string StartedFromAProgram = "From OPL's Apps, wLaunchELF or another program";

    /// <summary>The question's note where, with the menus as they are, the old copy was started before (<c>OplStartSeen.FromOld</c>), by whomever.</summary>
    internal const string AlsoStartedFromOld =
        "With the same start-up menu, Loadout Bay was also started from the old partition once. So perhaps the menu can't reach the new one.";

    // How a start tells that the PS2 does without the old partition, in the same words wherever it is asked for; byButton where only PS2BBL's buttons start
    // Loadout Bay, which has no menu.
    private static string StartAnew(bool byButton) => byButton
        ? "switch the PS2 off and on, and hold the button that starts Loadout Bay. Then connect."
        : "switch the PS2 off and on. In the first menu that comes up, before OPL, choose Loadout Bay. Then connect.";

    /// <summary>The news after an answer that is no yes; <paramref name="byButton"/> as in <see cref="OplStarts.ByButton"/>.</summary>
    internal static CardNews OldPartitionStays(bool byButton) => new(CardNewsKind.Info, "The old partition stays for now", "To find out: " + StartAnew(byButton));

    // ---- Why the partition OPL left stays ----

    // After what is to be done, which comes first: a menu shows only the beginning of the line.
    private const string HasToSee = " Loadout has to see that the PS2 starts without this partition.";

    /// <summary>The same where no menu starts Loadout Bay and none can be given an item for it, so that no start will ever show it.</summary>
    internal const string NoStartCanShow =
        "Keep this one: Loadout can't tell whether the PS2 starts without it, as it can't add Loadout Bay to a start-up menu here. Everything works as it is.";

    /// <summary>
    /// The same where no launcher's settings are in the PS2: the memory card or the USB stick that starts it is out, or nothing does that Loadout knows,
    /// as a chip in the PS2, and then no card can be put back in.
    /// </summary>
    internal const string PutTheCardBack =
        "Put the memory card or USB stick you start the PS2 with back in, if it's out, then connect again. If none is, keep this partition: Loadout can't tell here whether the PS2 starts without it.";

    /// <summary>The same where such a menu, <paramref name="title"/>, only has no place left for an item of it.</summary>
    internal static string NoPlaceForAnItem(string title, bool isButtons) =>
        (isButtons ? "Free a button on the Start-up menu tab first: every one starts something already."
            : "Take an item off on the Start-up menu tab first: " + title + " holds as many as it can.") + HasToSee;

    /// <summary>
    /// X17: why it stays while no start by the start-up menu was seen (<c>OplStart.NotSeen</c>); <paramref name="stickOut"/> where the USB
    /// stick is in and its copy comes first, and <paramref name="byButton"/> as in <see cref="OplStarts.ByButton"/>.
    /// </summary>
    internal static string StartFromTheMenuFirst(bool stickOut, bool byButton) =>
        (stickOut ? "Take the USB stick out, " + StartAnew(byButton) : string.Concat("S", StartAnew(byButton).AsSpan(1))) + HasToSee;

    /// <summary>X23: the same where no item or button would start the copy in the partition OPL uses, <paramref name="now"/>.</summary>
    internal static string StartFromAnItemFirst(string now) =>
        "On the Start-up menu tab, add an item for the Loadout Bay in " + now + ". Start that one on the PS2, then connect." + HasToSee;

    /// <summary>
    /// X16: why it stays after <c>OplStart.NotWorking</c>. What was seen, and never that the menu can't start programs from the new one:
    /// wLaunchELF may have started the old copy. <paramref name="left"/> names the partition it was in, null for the very one that stays.
    /// </summary>
    internal static string StartedFromOldAgain(string? left, string now, bool byButton) =>
        "Keep this one: with the start-up menu as it is, Loadout Bay was started from " + (left ?? "it") + ", not from " + now
        + ". Everything works as it is. Only if you used wLaunchELF: " + StartAnew(byButton);

    /// <summary>
    /// For a partition that PS2BBL starts a launcher from, whose menu starts Loadout Bay; <paramref name="ownHelps"/> where a button of
    /// PS2BBL's own for Loadout Bay would surely start it, which past 128 GiB isn't known.
    /// </summary>
    internal static string Ps2bblStartsFromIt(string launcher, bool ownHelps) => ownHelps
        ? "PS2BBL can start " + launcher + " from this partition. Add Loadout Bay to PS2BBL's buttons on the Start-up menu tab first."
        : "Keep this one: PS2BBL may need it to start " + launcher + ". Everything works as it is.";

    /// <summary>Where Loadout Bay would surely start with one of the two cards out.</summary>
    internal static string OnBothCards(string launcher) =>
        launcher + " is on both memory cards, and Loadout can't tell which one starts Loadout Bay. Take out the one you don't start the PS2 with, then Connect again.";

    // ---- What its removal's question says ----

    /// <summary>X19: for <c>OplStart.CantTell</c>, before the items of the menus.</summary>
    internal const string OneOfSeveralMenus =
        "This PS2 has more than one start-up menu, and Loadout saw only one of them start from the new partition. If you use more than one, keep the old partition: from a menu that can't reach the new one, these items disappear:";

    /// <summary>In X20's note: a card pulled before the look, or another one in its place, can't be seen.</summary>
    internal static string OnlyTheseCards(string left) =>
        "Loadout looked only at the memory cards that are in the PS2 now. If you also start the PS2 with another card, keep " + left + ".";
}
