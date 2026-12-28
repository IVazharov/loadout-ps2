using System.Globalization;
using Loadout.Apps;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>The words of the runs that change OPL's partition: how far one is, how it ended, and the question before a switch without a copy.</summary>
public static partial class FilesTexts
{
    private const string OplRail = "OPL's partition";

    private const string OplAsBefore = "OPL works as before.";

    private const string OplBackUpSaves = "Back up your saves on Memory cards";

    /// <summary>The label of the link the news of a run offer; null for none.</summary>
    internal static string? OplNextLabel(OplNext next) => next switch
    {
        OplNext.TryAgain => "Try again…",
        OplNext.ChooseSize => "Choose another size…",
        OplNext.Finish => "Finish",
        _ => null,
    };

    // ---- While it runs ----

    /// <summary>The tooltip of Cancel while a move can be stopped.</summary>
    public const string OplCancelTip = "Stops and removes the new partition. OPL stays as it was.";

    internal static CardNews OplWaiting(BayUse holder) => new(CardNewsKind.Busy, BayTurn.Waiting, BayTurn.UsingIt(holder, BayUse.OplMove)) { MayLeave = true };

    /// <summary>A move's headline, by whether the new partition is bigger; null where that isn't known, as of a job found running.</summary>
    internal static string OplMoving(bool? bigger) => bigger switch
    {
        true => "Making OPL's partition bigger",
        false => "Changing OPL's partition size",
        _ => "Changing OPL's partition",
    };

    internal static string OplSwitchingTo(string to, bool back) => "Switching OPL " + (back ? "back " : string.Empty) + "to " + to;

    internal const string OplFinishing = "Changing the start-up menu";

    internal const string OplMaking = "Making the new partition. " + LeavePs2On;

    /// <summary>A switch without a copy, and what is left after one: neither takes long.</summary>
    internal const string OplLeaveOn = LeavePs2On;

    internal const string OplSwitchingNow = "Switching OPL to the new partition. This can't be stopped now.";

    internal const string OplRestarting = "Loadout Bay starts again on the PS2. The TV may go dark for a moment: leave the PS2 on.";

    /// <summary>
    /// A busy line of a run: <paramref name="headline"/>, <paramref name="detail"/>, how much of the copy and its check is done in percent,
    /// null outside them, and whether Cancel can still stop it. The PS2 goes on with all of it by itself. The page has a place of its own for the
    /// percentage, the rail none.
    /// </summary>
    internal static CardNews OplLine(string headline, string detail, bool stops, double? percent = null)
    {
        var part = percent is { } done ? " · " + Math.Min(99, (int)done).ToString(CultureInfo.InvariantCulture) + "%" : string.Empty;
        return new(CardNewsKind.Busy, headline, detail)
        {
            RailLine = OplRail + part, Percent = percent is { } known ? Math.Min(99, known) : null, NoStop = stops ? null : CloseOnceDone("changing OPL's partition"), MayLeave = true,
        };
    }

    /// <summary>While it copies: <paramref name="left"/> is for the copy and its check, as the percentage is, so no MB stand beside it that would be done halfway.</summary>
    internal static string OplCopying(TimeSpan left) => "Copying OPL's files, then checking them · " + TransferTime.Words(left) + " left. Leave the PS2 on.";

    internal static string OplChecking(TimeSpan left) => "Checking the copy · " + TransferTime.Words(left) + " left. Leave the PS2 on.";

    internal static string OplUpdatingBay(string version) =>
        "Saving Loadout Bay " + version + " in the new partition. The TV may go dark for a moment: leave the PS2 on.";

    // The memory card or the USB stick a menu is on; null for one on the hard disk.
    private static Place? PlaceOff(StartupMenu menu) => menu.Paths.Select(path => Place.Of(path)?.Place).FirstOrDefault(place => place is { Kind: not PlaceKind.Partition });

    /// <summary>One start-up menu's save, which Loadout itself does: neither a Cancel nor closing Loadout stops it halfway.</summary>
    internal static CardNews OplChangingMenu(string headline, StartupMenu menu)
    {
        var place = PlaceOff(menu);
        return new(
            CardNewsKind.Busy, headline,
            "Changing " + MenuNamed(menu) + ". Leave the PS2 on" + (place is null ? string.Empty : ", and " + place.InWords + " in it") + ".")
        {
            RailLine = OplRail, NoStop = CloseOnceDone("changing the PS2's start-up menu"),
        };
    }

    /// <summary>
    /// From a Cancel on, until the PS2 has taken the new partition away. Loadout may be closed only once the PS2 has the stop: until then
    /// closing would leave the job to go on (<see cref="CardNews.MayLeave"/>).
    /// </summary>
    internal static CardNews OplStopping { get; } = new(CardNewsKind.Busy, "Stopping", "Removing the new partition. This can take a few minutes. Leave the PS2 on.")
    {
        RailLine = OplRail, NoStop = CloseOnceDone("stopping the change of OPL's partition"),
    };

    /// <summary>Closing Loadout's question once the PS2 was asked for a change: it goes on by itself, so closing stops nothing.</summary>
    internal static ClosingWords OplClosing { get; } = new(
        "Close Loadout while OPL's partition changes?", "The PS2 goes on by itself. Leave it on, and connect again later: one step may be left for the start-up menu.")
    {
        Close = "_Close Loadout", LosesNothing = true,
    };

    /// <summary>The same after a Cancel that the PS2 has: it takes the new partition away by itself.</summary>
    internal static ClosingWords OplClosingStopped { get; } = OplClosing with
    {
        Title = "Close Loadout while the change is stopping?",
        Body = "The PS2 removes the new partition by itself, and OPL stays where it is. Leave it on for a few minutes.",
    };

    /// <summary>The same while Finish does what a change left, a start-up menu as a rule: Loadout does that itself, and what is left stays for the next Connect.</summary>
    internal static ClosingWords OplClosingFinish { get; } = OplClosing with
    {
        Title = "Close Loadout before this is finished?", Body = "Nothing is lost. What is left to do, Loadout offers again when you connect.",
    };

    // ---- Nothing was changed ----

    /// <summary>How things stand after a move that didn't come about.</summary>
    internal const string OplMoveStill = OplUnchanged;

    /// <summary>The same after a switch without a copy.</summary>
    internal static string OplStill(string uses) => "OPL still uses " + uses;

    internal const string OplMenuStill = "The start-up menu wasn't changed";

    /// <summary>A run that didn't begin, with why; <paramref name="still"/> says how things stand.</summary>
    internal static CardNews OplNotBegun(string still, string reason) => new(CardNewsKind.Warn, still, Ended(reason));

    internal const string OplStoppedFirst = "You stopped it before anything was changed.";

    /// <summary>The copy on this PC of OPL's setting couldn't be kept.</summary>
    internal static string OplSettingNotKept(string why) => "Loadout first keeps a copy of OPL's setting on this PC, and that didn't work: " + Ended(why);

    /// <summary>The disk has no place for the size any more.</summary>
    internal static string OplNoPlace(int megabytes) =>
        "The hard disk has no free place for " + (megabytes > 0 ? PartitionSize(megabytes) : "the new partition") + " in one piece any more.";

    /// <summary>
    /// A change that was cut short came up as the run began, and was settled in its place; <paramref name="left"/> is what to say of its new
    /// partition, empty for nothing.
    /// </summary>
    internal static string OplEarlierSettled(OplMoveDoubt doubt, string left) => Text(
        "The last change of OPL's partition was cut short, and that is cleared up now.", left, OplDoubt(doubt), "Try again.");

    // ---- It isn't known, or not yet ----

    /// <summary>
    /// X3: the connection went while the PS2 changes OPL's partition; <paramref name="left"/> is what it still takes, and
    /// <paramref name="stopped"/> says that somebody pressed Cancel, which it may not know.
    /// </summary>
    internal static CardNews OplLost(TimeSpan left, bool stopped = false) => OplGone(left, stopped ? OplStopUnheard : "If the PS2 is still on, it goes on by itself");

    /// <summary>The change was asked for and no answer came, so whether it runs isn't known.</summary>
    internal static CardNews OplMayRun(TimeSpan left, bool stopped = false) => OplGone(left, stopped ? OplStopUnheard : "The PS2 may be changing OPL's partition by itself");

    private const string OplStopUnheard = "The PS2 may not have heard that you stopped it, so it may go on by itself";

    private static CardNews OplGone(TimeSpan left, string how) => new(
        CardNewsKind.Warn, "The connection to the PS2 was lost",
        how + ": leave it on, and connect again in " + TransferTime.Words(left < TimeSpan.FromMinutes(1) ? TimeSpan.FromMinutes(1) : left) + ". Loadout then says how it ended.");

    /// <summary>Loadout was closed while the PS2 went on with it; only the Logs page has this.</summary>
    internal static CardNews OplGoesOn { get; } = new(
        CardNewsKind.Info, "The PS2 goes on by itself", "Loadout was closed while OPL's partition was changed. Connect again: Loadout then says how it ended.");

    /// <summary>The PS2 tells of a job, or of an end, this Loadout doesn't know.</summary>
    internal static CardNews OplJobTooNew { get; } = new(CardNewsKind.Warn, "Loadout can't tell how OPL's partition is", OplLoadoutTooOld);

    // ---- It ended before the switch ----

    /// <summary>
    /// What follows why it ended: that OPL works as before, and what became of the new partition, <paramref name="made"/> being whether there
    /// was one. <paramref name="left"/> is what to say of one that isn't gone (<see cref="OplNewPartitionNow"/>), empty for one that is.
    /// </summary>
    private static string OplAsItWas(bool made, string left) =>
        left.Length > 0 ? OplAsBefore + " " + left : made ? "OPL works as before, and the new partition is removed." : OplAsBefore;

    internal static CardNews OplCancelled(string still, bool made, string left, OplMoveDoubt doubt) =>
        doubt == OplMoveDoubt.MayNotLast ? OplRefusedWrite(still, left) : new(CardNewsKind.Warn, still, Text("You stopped it.", OplAsItWas(made, left), OplDoubt(doubt)));

    internal static CardNews OplFailed(string still, OplMoveStatus status, int megabytes, bool made, string left) =>
        status.Doubt == OplMoveDoubt.MayNotLast ? OplRefusedWrite(still, left)
        : new(CardNewsKind.Warn, still, Text(WhyOplFailed(status, megabytes), OplAsItWas(made, left), OplDoubt(status.Doubt)));

    /// <summary>The hard disk refused a write before OPL was switched.</summary>
    internal static CardNews OplRefusedWrite(string still, string left) => new(
        CardNewsKind.Warn, still, Text("The hard disk refused a write, and may be failing.", OplAsBefore, left, OplBackUpSaves + "."));

    // What is said once after the usual news, where nobody knows whether the disk refused a write or the power went.
    private static string OplDoubt(OplMoveDoubt doubt) => doubt switch
    {
        OplMoveDoubt.CantTell or OplMoveDoubt.Unknown => "If the PS2 wasn't switched off just then, the hard disk may be failing: back up your saves.",
        OplMoveDoubt.MayNotLast => "The hard disk refused a write, and may be failing. " + OplBackUpSaves + ".",
        _ => string.Empty,
    };

    private static string WhyOplFailed(OplMoveStatus status, int megabytes)
    {
        var path = status.Path.Length > 0 ? PathIn(status.Path) : null;
        return status.Why switch
        {
            OplMoveWhy.Read when path is not null =>
                "The hard disk gave an error at " + path + ". If this comes back and you can do without that file, delete it on the Files tab.",
            OplMoveWhy.Read => "The hard disk gave an error while OPL's files were read.",
            OplMoveWhy.Write => "The hard disk gave an error while the copy was written, and may be failing.",
            OplMoveWhy.Differs => path is null ? "The copy wasn't the same as OPL's files." : "The copy of " + path + " wasn't the same as the file.",
            OplMoveWhy.Pieces => "The hard disk's free room is too scattered for OPL's memory card" + (path is null ? "s." : " " + path[(path.LastIndexOf('/') + 1)..] + "."),
            OplMoveWhy.CantCopy when status.Status == BayWire.StatusTooLarge && path is not null =>
                "Loadout Bay can't copy " + path + ": it is 4 GB or more. If you don't need it, delete it on the Files tab, then try again.",
            OplMoveWhy.CantCopy =>
                "Loadout Bay can't copy " + (path ?? "a file of OPL's") + ", because of its name. Rename or delete it on the PS2, with wLaunchELF, then try again.",
            OplMoveWhy.Room => "OPL's files need more room than " + (megabytes > 0 ? PartitionSize(megabytes) : "the new partition has") + ". Choose a bigger size.",
            OplMoveWhy.Make when IsNoPlace(status.Status) => OplNoPlace(megabytes),
            OplMoveWhy.Make => "The hard disk gave an error while the new partition was made, and may be failing.",
            OplMoveWhy.Setting or OplMoveWhy.Record when status.Status == BayWire.StatusNoSpace =>
                "Loadout Bay couldn't change OPL's setting: the hard disk's partition __common is full. Deleting files there on the Files tab makes room.",
            OplMoveWhy.Setting or OplMoveWhy.Record => "Loadout Bay couldn't change OPL's setting.",
            _ => "Loadout Bay couldn't finish it.",
        };
    }

    // The disk's own errors aside: no place in one piece, or none of that size.
    private static bool IsNoPlace(int status) => status is BayWire.StatusNoSpace or BayWire.StatusInvalid or BayWire.StatusTooLarge;

    /// <summary>The link that goes with why a move ended (<see cref="OplFailed"/>).</summary>
    internal static OplNext NextAfter(OplMoveStatus status) => status.Why switch
    {
        OplMoveWhy.Refused => OplNext.None,
        OplMoveWhy.Room => OplNext.ChooseSize,
        OplMoveWhy.Make when IsNoPlace(status.Status) => OplNext.ChooseSize,
        _ => OplNext.TryAgain,
    };

    // ---- OPL is switched ----

    /// <summary>How things stand after a move.</summary>
    internal static string OplIsNow(int megabytes) => "OPL's partition is " + PartitionSize(megabytes) + " now";

    /// <summary>How things stand after a switch; <paramref name="again"/> where OPL used that partition before.</summary>
    internal static string OplUses(string partition, bool again) => "OPL uses " + partition + (again ? " again" : " now");

    internal static string OplUsesPlain(string partition) => "OPL uses " + partition;

    /// <summary>The same for a change of which Loadout knows no more.</summary>
    internal const string OplIsChanged = "OPL's partition is changed";

    /// <summary>The number in a name Loadout gives OPL's partitions: 1 for <c>+OPL</c>, 2 for <c>+OPL2</c>, 0 for any other name.</summary>
    internal static int OplNumber(string partition) =>
        partition == OplFirstPartition ? 1
        : partition.StartsWith(OplFirstPartition, StringComparison.Ordinal) && int.TryParse(partition[OplFirstPartition.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number
        : 0;

    /// <summary>X2's detail: "890 MB is free. The old partition, +OPL (128 MB), stays as a backup.", <paramref name="free"/> null where it couldn't be read.</summary>
    internal static string OplMadeDetail(long? free, string from, int megabytes) => Text(
        free is { } room ? FileSize.Text(room) + " is free." : string.Empty,
        "The old partition, " + from + (megabytes > 0 ? " (" + PartitionSize(megabytes) + ")" : string.Empty) + ", stays as a backup.");

    /// <summary>The detail after a switch; <paramref name="back"/> for one to an older partition, whose room is what it was.</summary>
    internal static string OplSwitchedDetail(long? free, string from, bool back) => Text(
        free is { } room ? FileSize.Text(room) + " is free" + (back ? ", as before the change." : ".") : string.Empty,
        from + " stays on the hard disk with what changed since. To have that back, switch OPL to it again.");

    /// <summary>The usual news after the switch, with what there is to add; amber where something of that is to be looked at.</summary>
    internal static CardNews OplDone(string now, string detail, string notSaved, OplMoveDoubt doubt, IEnumerable<string> stays) => new(
        notSaved.Length > 0 || doubt != OplMoveDoubt.None ? CardNewsKind.Warn : CardNewsKind.Ok, now, Text([detail, .. stays, notSaved, OplDoubt(doubt)]));

    /// <summary>OPL is switched, and the hard disk refused a write beside its setting: nothing more is changed there.</summary>
    internal static CardNews OplDoneRefused(string now) => new(
        CardNewsKind.Warn, now + ", but the hard disk has a problem", "It refused a write, and may be failing. " + OplBackUpSaves + " now.");

    internal const string BayDidntStart = "Loadout Bay didn't start again by itself.";

    /// <summary>X4: a restart nobody saw; <paramref name="now"/> as <see cref="OplIsNow"/> has it.</summary>
    internal static CardNews OplNotStarted(string now) => new(
        CardNewsKind.Warn, now, BayDidntStart + " Start it on the PS2 as you always do, then connect. If the TV stays dark, switch the PS2 off and on first.");

    /// <summary>The partition a file Loadout Bay was started from is in.</summary>
    internal static string OplRunsFrom(string? bayPath) => Place.Of(bayPath ?? string.Empty)?.Place.InWords ?? OplFirstPartition;

    /// <summary>Loadout Bay goes on from the partition OPL left, so no menu names the one in the other.</summary>
    internal static CardNews OplNotRestarted(string now, string left) => new(
        CardNewsKind.Warn, now, "Loadout Bay still runs from the old partition, " + left + ", so the start-up menu stays as it is. Both work.");

    /// <summary>
    /// The new Loadout Bay was seen, and then something kept Loadout from the menus: <paramref name="message"/>. None was touched.
    /// </summary>
    internal static CardNews OplMenusWait(string now, string message) => new(
        CardNewsKind.Warn, now + ", but the start-up menu wasn't changed", Text(Ended(message), "Everything works. Connect again, and Loadout offers to finish this."));

    /// <summary>The older Loadout Bay in the new partition wasn't updated, and which one runs now isn't known.</summary>
    internal static CardNews OplBayNotUpdated(string now, string message) => new(
        CardNewsKind.Warn, now + ", but Loadout Bay wasn't updated", Text(Ended(message), message.Contains("Connect again", StringComparison.Ordinal) ? "Then Loadout offers to finish this." : "Connect again, and Loadout offers to finish this."));

    /// <summary>For the usual news: the new Loadout Bay runs, and isn't saved in the new partition.</summary>
    internal static string OplBayNotSaved(BayUpgradeResult update) =>
        update.Saved ? string.Empty : Text("Loadout Bay's update wasn't saved there.", Ended(update.NotSaved ?? string.Empty), update.NextStart);

    /// <summary>
    /// X9: the connection went in a menu's save, or its memory card or USB stick was taken out (<see cref="SaveResult.TakenOut"/>). It names
    /// the place of the file being saved, as one menu can be on both cards.
    /// </summary>
    internal static CardNews OplMenuCut(string now, StartupMenu menu, SaveResult saved, string so = "but")
    {
        var places = PlacesOff([saved.Path ?? menu.Paths[0]]);
        return new(
            CardNewsKind.Warn, now + ", " + so + " the start-up menu needs a look",
            saved.TakenOut && places is [var place]
                ? char.ToUpperInvariant(place[0]) + place[1..] + " was taken out while Loadout changed " + menu.Title + " on it. Put it back in, and connect again before you switch the PS2 off."
                : "The connection was lost while Loadout changed " + menu.Title + OnPlaces(places) + ". " + ConnectWith(places));
    }

    /// <summary>
    /// A menu whose change went out and that doesn't read back, or not as sent (<see cref="SaveResult.InDoubt"/>): it may be damaged, or
    /// changed whole, so nothing is said of what it starts. The memory cards named are those of its files in doubt.
    /// </summary>
    internal static CardNews OplMenuInDoubt(string now, StartupMenu menu, IReadOnlyList<string> inDoubt, string why, string so = "but")
    {
        var places = PlacesOff(inDoubt);
        return new(
            CardNewsKind.Warn, now + ", " + so + " the start-up menu needs a look",
            Text(Ended(why), "Loadout can't tell whether " + menu.Title + OnPlaces(places) + (menu.IsButtons ? " are" : " is") + " whole.", ConnectWith(places)));
    }

    // The memory cards or the USB stick these files are on, in words.
    private static List<string> PlacesOff(IEnumerable<string> paths) =>
        [.. paths.Select(path => Place.Of(path)?.Place).Where(place => place is { Kind: not PlaceKind.Partition }).Select(place => place!.InWords).Distinct(StringComparer.Ordinal)];

    private static string OnPlaces(List<string> places) => places.Count == 0 ? string.Empty : " on " + Named(places);

    private static string ConnectWith(List<string> places) =>
        "Connect again" + (places.Count == 0 ? string.Empty : ", with " + Named(places) + " in the PS2,") + " before you switch the PS2 off.";

    /// <summary>
    /// The menus that weren't changed, each with why; <paramref name="from"/> is the partition OPL left. <paramref name="partly"/>, that a
    /// menu of two files was changed in one of them.
    /// </summary>
    internal static CardNews OplMenusNotChanged(string now, IReadOnlyList<(StartupMenu Menu, string Why)> menus, string from, bool partly) => new(
        CardNewsKind.Warn,
        now + ", but " + (menus.Count == 1 ? MenuNamed(menus[0].Menu) + (partly ? " was only partly changed" : menus[0].Menu.IsButtons ? " weren't changed" : " wasn't changed") : Number(menus.Count) + " start-up menus weren't changed"),
        Text([.. menus.Select(menu => Ended(menu.Why)).Distinct(StringComparer.Ordinal),
            partly ? "What wasn't changed still starts from " + from + ", and that works."
                : (menus.Count == 1 && !menus[0].Menu.IsButtons ? "Its" : "Their") + " items still start the copies in " + from + ", which work as before."]));

    /// <summary>Why a menu's save ended with nothing in it changed (<see cref="SetupSaver.SaveAsync"/>).</summary>
    internal static string OplMenuNotSaved(StartupMenu menu, SaveResult result)
    {
        var path = result.Path ?? menu.Paths[0];
        return result.Outcome switch
        {
            SaveOutcome.ChangedOnPs2 => LauncherConfigs.FileName(path) + " changed on the PS2 since Loadout read it.",
            SaveOutcome.PlaceGone => OplMenuOut(path),
            SaveOutcome.NoRoom => "There isn't room for the new " + LauncherConfigs.FileName(path) + " on " + (Place.Of(path)?.Place.InWords ?? "the PS2") + ".",
            SaveOutcome.CopyFailed => "Loadout first keeps a copy of the old menu on this PC, and that didn't work: " + Ended(result.Detail),
            _ => Ended(result.Detail),
        };
    }

    /// <summary>The place of a menu's file is out: "Memory card 1 isn't in the PS2."</summary>
    internal static string OplMenuOut(string path) => Place.Of(path)?.Place switch
    {
        { Kind: PlaceKind.Partition } or null => LauncherConfigs.FileName(path) + " isn't on the hard disk any more.",
        { } place => char.ToUpperInvariant(place.InWords[0]) + place.InWords[1..] + " isn't in the PS2.",
    };

    // ---- What is left after a switch: Finish ----

    /// <summary>A partition OPL left, where more than one is meant or its name isn't known.</summary>
    internal const string OplOlderPartition = "an older partition";

    /// <summary>
    /// X5's headline and detail, for a job found running whose end leaves the menus, and at a Connect. <paramref name="from"/> is the partition
    /// OPL left, for a switch without a copy, which goes to an older one as well as to a newer; null for a move. <paramref name="doubt"/> is
    /// that change's, where it wasn't told yet.
    /// </summary>
    internal static CardNews OplFinishLeft(string partition, string? from, IReadOnlyList<OplMenuChange> menus, OplMoveDoubt doubt = OplMoveDoubt.None)
    {
        var places = PlacesOff(menus.SelectMany(change => change.Files.Keys));
        return new(
            doubt == OplMoveDoubt.None ? CardNewsKind.Info : CardNewsKind.Warn,
            (from is null ? "OPL uses its new partition" : OplUses(partition, again: false)) + "; one step is left",
            Text(
                menus.Count == 0 ? "Loadout Bay still runs from " + (from ?? "the old partition") + ". Finish starts it again from " + partition + "."
                    : Named([.. menus.Select(change => MenuNamed(change.Menu))]) + (menus.Count == 1 && !menus[0].Menu.IsButtons ? " still starts" : " still start")
                        + " the programs in " + (from ?? "the old one") + ". Finish changes that, and keeps the old menu.",
                places.Count == 0 ? string.Empty : "Leave " + Named(places) + " in the PS2.",
                OplDoubt(doubt)));
    }

    /// <summary>What a Connect found, on another page than the Files tab, which has the button and the partition's row.</summary>
    internal static CardNews OplOnAnotherPage(CardNews news) => news with
    {
        Detail = news.Detail.Replace(". Finish ", ". Finish, on the Files tab, ", StringComparison.Ordinal).Replace(OnItsRow, "remove it on the Files tab", StringComparison.Ordinal),
    };

    /// <summary>What Finish does, for its tooltip: "Free HDBoot's menu starts OPL and Loadout Bay from +OPL2 then."</summary>
    internal static string OplFinishTip(string partition, IReadOnlyList<OplMenuChange> menus) => menus.Count == 0
        ? "Starts Loadout Bay again from " + partition + "."
        : Text([.. menus.Select(change => MenuNamed(change.Menu) + (change.Menu.IsButtons ? " start " : " starts ") + ItemsNamed(change.Items) + " from " + partition + " then.")]);

    /// <summary>Nothing for Finish to do; <paramref name="stays"/> is what goes on starting from the partition OPL left.</summary>
    internal static CardNews OplNothingLeft(string partition, IReadOnlyList<OplMenuStays> stays) => new(
        CardNewsKind.Info, "Nothing is left to do",
        stays.Count == 0 ? "The PS2 starts its programs from " + partition + " already." : Text([.. stays.Select(each => Ended(each.Why)).Distinct(StringComparer.Ordinal)]));

    /// <summary>
    /// Finish did it. <paramref name="goesBack"/>: Restore previous menu… would take the old menus, by its own rule; else nothing promises that.
    /// </summary>
    internal static CardNews OplFinished(IReadOnlyList<StartupMenu> menus, string partition, bool goesBack, IEnumerable<string> stays) => new(
        CardNewsKind.Ok,
        menus.Count == 0 ? "Loadout Bay runs from " + partition + " now"
            : menus.Count == 1 ? MenuNamed(menus[0]) + (menus[0].IsButtons ? " start" : " starts") + " its programs from " + partition + " now"
            : "The start-up menus start their programs from " + partition + " now",
        Text([
            menus.Count == 0 ? string.Empty
                : goesBack ? "The old menu is kept: Restore previous menu… on the Start-up menu tab brings it back."
                : "The old menu is kept on this PC.",
            .. stays]));

    // ---- Switch OPL to another partition, without a copy ----

    /// <summary>The question. <paramref name="since"/> is the day OPL left that partition, or its copy was made; null where that isn't known.</summary>
    internal static FileQuestion AskOplSwitch(OplSwitchPlan plan, DateOnly? since)
    {
        var day = since?.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        var body = plan.Back
            ? "Saves made since " + (day ?? "OPL moved to " + plan.From) + " won't be there: they stay in " + plan.From + ", with apps, artwork and settings changed since. Switch OPL to "
                + plan.From + " again to have them back."
            : plan.To + " has what OPL had " + (day is null ? "before" : "on " + day) + ". Saves made since then stay in " + plan.From + ".";
        return new FileQuestion(
            "Switch OPL " + (plan.Back ? "back " : string.Empty) + "to " + plan.To + "?", body, CardQuestionKind.Warn, true, plan.Back ? "_Switch back" : "_Switch OPL", "Cancel")
        {
            Items =
            [
                .. plan.Menus.Changes.Select(change => "Changed: " + MenuNamed(change.Menu) + (change.Menu.IsButtons ? " start " : " starts ") + ItemsNamed(change.Items) + " from " + plan.To),
                .. plan.Menus.NotThere.Select(menu => "Not changed: " + MenuNamed(menu.Menu) + (menu.Menu.IsButtons ? " go on" : " goes on") + " starting " + ItemsNamed(menu.Items) + " from "
                    + plan.From + ", as " + plan.To + " doesn't have " + (menu.Items.Count == 1 ? "it" : "them")),
                .. plan.Menus.Stays.Select(stays => "Not changed: " + (stays.Menu is { } menu ? MenuNamed(menu) : "a start-up menu") + ". " + StaysAsItIs(stays, plan.From)),
                "Kept: " + plan.From + ", with everything in it",
            ],
            Note = "This takes about a minute. " + LeaveOnWith(plan.Menus),
        };
    }

    /// <summary>The partition to switch to can't be one: it is gone, or OPL never used it.</summary>
    internal static string OplNoneToSwitchTo(string partition) => partition + " isn't on this hard disk any more, or OPL never used it.";
}
