using System.Globalization;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>The words of the change of OPL's partition: why it is off, its question, and why there is none.</summary>
public static partial class FilesTexts
{
    // ---- Off ----

    internal const string OplWaitForJob = "Wait until the job that runs is done.";

    internal const string OplNeedsNewerBay = "The Loadout Bay on the PS2 is too old for this. Update it first.";

    /// <summary>It can't be read which partition OPL uses (X13).</summary>
    internal const string OplSettingUnread =
        "Loadout can't tell where OPL keeps its files. Switch the PS2 off and on, start Loadout Bay, then connect.";

    /// <summary>
    /// The same where nothing names another partition than +OPL that may be OPL's (<see cref="OplHold.Unread"/>): as on a disk prepared on a PC, whose
    /// <c>__common</c> was never formatted. OPL uses +OPL there whatever its setting says, and no switch off and on would change that.
    /// </summary>
    internal const string OplSettingHasNoPlace =
        "Loadout can't read __common, where OPL's setting would be, so it leaves the hard disk's partitions as they are. OPL works as before.";

    /// <summary>
    /// The same as news at Connect (X13). Loadout Bay goes by +OPL meanwhile, which after a change is the old partition, so nobody is sent
    /// to Memory cards for a copy of the saves. <paramref name="again"/>: at the second Connect in a row. <paramref name="last"/> is the partition OPL used
    /// by Loadout's record or this PC's own note, null for neither. <paramref name="shows"/> is false where the old partition, +OPL, was removed: Loadout
    /// then shows nothing of OPL's.
    /// </summary>
    internal static CardNews OplPartitionNotRead(bool again, string? last, bool shows = true) => new(
        CardNewsKind.Warn, "Loadout can't tell where OPL keeps its files",
        Text(
            "Loadout changes nothing. Switch the PS2 off and on, start Loadout Bay, then connect.",
            shows ? "Until then Loadout shows what is in +OPL, which may be older." : string.Empty,
            !again ? string.Empty
                : "If this comes back, the hard disk may be failing: open " + (last ?? "each partition whose name begins with +OPL")
                    + " on the Files tab and copy its VMC folder to this PC. Your saves are in " + (last is null ? "one of them." : "it.")));

    /// <summary>OPL's setting was read, and names no partition that Loadout Bay is sure of: no switch off and on helps.</summary>
    internal const string OplSettingUnsure =
        "OPL's setting on the hard disk isn't written as Loadout knows it, so Loadout leaves OPL's partitions as they are.";

    /// <summary>Loadout's record of the last change tells nothing for sure, so OPL isn't switched back.</summary>
    internal const string OplLeftUnsure = "Loadout can't tell which partitions OPL used before, so it doesn't switch OPL to another one.";

    /// <summary>Loadout Bay told something of OPL's partition that this Loadout doesn't know.</summary>
    internal const string OplLoadoutTooOld = "This Loadout is older than the PS2's Loadout Bay: update Loadout.";

    /// <summary>The hard disk's list couldn't be read, with Loadout Bay's reason, as the Files tab says it; empty for none.</summary>
    internal static string OplListUnread(string reason) => Text(
        "Loadout couldn't read the hard disk's list of games.", reason.Length > 0 ? Ended(reason) : string.Empty, "Connect again to try once more.");

    internal const string OplWaitForInstall = "Loadout Bay is installing a game. OPL's partition can be changed when it's done.";

    internal const string OplSaveSetupFirst = "First save or undo your changes in PS2 Setup.";

    /// <summary>For the choice of a lost setting: until it is made, a save of OPL's settings waits for it (<see cref="OplChooseFirst"/>).</summary>
    internal const string OplUndoSetupFirst = "First undo your changes in PS2 Setup.";

    internal const string OplNoHardDisk = "Loadout found no hard disk in the PS2 that it can use.";

    /// <summary>For a disk PSBBN shares with a PC, or one whose mark for that couldn't be read.</summary>
    internal const string OplSharedDisk =
        "This hard disk may be shared with a PC's partitions, as PSBBN sets it up, so Loadout doesn't change OPL's partition on it.";

    internal const string OplNoPartition =
        "OPL has no partition on this hard disk yet. It makes one the first time it lists games from the hard disk. Open that list once, then connect.";

    /// <summary>OPL's setting names a partition that is gone, or OPL had one of that name.</summary>
    internal static string OplPartitionGone(string partition) =>
        "OPL's partition, " + partition + ", isn't on this hard disk any more. OPL makes a new, empty one the next time it lists games from the hard disk.";

    internal static string OplInAFolder(string partition) =>
        "OPL keeps its files in a folder of " + partition + ", which other programs share, so Loadout doesn't move them.";

    internal static string OplPartitionUnread(string partition) => "Loadout couldn't read OPL's partition, " + partition + ".";

    /// <summary>A change that didn't finish waits for its answer at the top of the Files tab (X7): only while that message is there.</summary>
    internal const string OplAnswerFirst = "First answer the message above.";

    /// <summary>The same in the news over that message.</summary>
    internal const string OplAnswerBelow = "First answer the message below.";

    /// <summary>The same where that message isn't in view, as for the Start-up menu tab's button.</summary>
    internal const string OplAnswerOnFiles = "First answer the message on the Files tab.";

    /// <summary>A file of its partition is still looked at after a change that didn't finish: what that finds comes first.</summary>
    internal const string OplFilesLooked = "Loadout is still checking a file there after a change that didn't finish. Try again in a moment.";

    /// <summary>A change was cut short and isn't settled: there may be no message to answer. Connect settles it.</summary>
    internal const string OplCutShort = "The last change of OPL's partition was cut short. Connect again: Loadout clears that up first.";

    /// <summary>The same for what was to be written in its new partition, which the settle takes away.</summary>
    internal static string OplUnfinishedCopy(string partition) =>
        partition + " is the unfinished copy of a change that was cut short. Connect again: Loadout removes it.";

    /// <summary>The same for a new partition of that name.</summary>
    internal static string OplNameHeld(string name) =>
        "The last change of OPL's partition was cut short, and " + name + " is its name. Connect again: Loadout clears that up first.";

    /// <summary>OPL's setting is lost (<see cref="OplSetting.Lost"/>): the choice comes first (<see cref="OplChoices"/>).</summary>
    internal const string OplChooseFirst = "OPL's setting is lost. First choose the partition that has OPL's files.";

    /// <summary>OPL uses another partition than as the page read the PS2 (<see cref="Loadout.Bay.LoadoutBayClient.OplWas"/>): what stands before it says that nothing was written.</summary>
    internal const string OplElsewhere = "OPL switched to another partition since this was read. Connect again.";

    /// <summary>The same on a page without a Connect, which goes by the list of Installed Games.</summary>
    public const string OplElsewhereOnGames = "OPL switched to another partition since the games were read. Connect again on Installed Games.";

    /// <summary>
    /// What a message about OPL's partition offered, pressed where the page connected to another PS2 first, <paramref name="other"/>, or
    /// to one that can't be told from it: that one is shown by now, and nothing of the message's is asked or done there.
    /// </summary>
    public static CardNews OplOfAnotherPs2(OtherPs2Exception other) => new(
        CardNewsKind.Warn, (other ?? throw new ArgumentNullException(nameof(other))).Headline,
        other.Told ? "The message was about the other one, so nothing was changed on this one." : "Loadout can't tell whether the message was about this one, so nothing was changed on it.");

    // ---- The question ----

    /// <summary>The partition OPL uses without a setting, and makes where there is none.</summary>
    internal const string OplFirstPartition = "+OPL";

    internal static string OplPartitionNamed(int number) => "+OPL" + number.ToString(CultureInfo.InvariantCulture);

    /// <summary>The question's title and yes, with <paramref name="smaller"/> where only smaller sizes are offered.</summary>
    internal static (string Title, string Confirm) AskOplMove(bool fromMessage, bool smaller) => fromMessage ? ("Make OPL's partition bigger?", "_Make it bigger")
        : smaller ? ("Make OPL's partition smaller?", "_Make it smaller")
        : ("Change OPL's partition size?", "_Change size");

    /// <summary>First in the question where only smaller sizes are offered; <paramref name="couldBe"/> where a bigger one has only no room now.</summary>
    internal static string OplOnlySmaller(bool couldBe) => couldBe ? "It can't be bigger now: the hard disk has no free piece for that." : "It can't be bigger on this hard disk.";

    /// <summary>A size in the picker: "1 GB (recommended)", "2 GB".</summary>
    internal static string OplSize(int megabytes, bool recommended) => PartitionSize(megabytes) + (recommended ? " (recommended)" : string.Empty);

    // First in the question after a change that left a doubt, never more than is known: only the person knows whether the PS2 went off.
    private static string OplDoubtBefore(OplMoveDoubt doubt) => doubt switch
    {
        OplMoveDoubt.None => string.Empty,
        OplMoveDoubt.MayNotLast => "The hard disk refused a write the last time OPL's partition was changed, and may be failing. Back up your saves on Memory cards first.",
        OplMoveDoubt.CantTell =>
            "The last change of OPL's partition was cut short while a setting was saved. If the PS2 wasn't switched off just then, the hard disk may be failing: back up your saves on Memory cards first.",
        _ => "Something went wrong the last time OPL's partition was changed, and the hard disk may be failing. Back up your saves on Memory cards first.",
    };

    /// <summary>The question's text; <paramref name="doubt"/> is the last change's, and <paramref name="limit"/> <see cref="OplOnlySmaller"/>'s, or empty.</summary>
    internal static string OplMoveBody(OplMenuPlan menus, TimeSpan time, bool bigger, OplMoveDoubt doubt, string limit) => Text(
        OplDoubtBefore(doubt),
        limit,
        "Your games and saves stay. Loadout copies OPL's apps, artwork, settings and memory cards into a new, " + (bigger ? "bigger" : "smaller")
            + " partition, checks the copy, then switches OPL to it.",
        "This takes " + TransferTime.Words(time) + ".",
        LeaveOnWith(menus),
        time >= TimeSpan.FromMinutes(10) ? "You can't play until it's done." : string.Empty,
        OtherWayToStart(menus));

    // Where a start-up menu changes: at the worst it doesn't come up on a real PS2, or an item doesn't start (a launcher that can't read past 128 GiB),
    // and then only something else starts the PS2. A card whose own menu changes is no other way.
    private static string OtherWayToStart(OplMenuPlan menus) => menus.Changes.Count == 0 ? string.Empty
        : "The PS2's start-up menu then starts its programs from the new partition. That hasn't been tried on a real PS2 yet, so have another way to start the PS2 at hand, such as "
            + (menus.Changes.Any(change => change.Files.Keys.Any(path => path.StartsWith("mc", StringComparison.OrdinalIgnoreCase))) ? "a second" : "a") + " memory card with FreeMcBoot.";

    // "Leave the PS2 on until it's done.", with the cards and the stick whose menu is changed.
    private static string LeaveOnWith(OplMenuPlan menus)
    {
        var paths = menus.Changes.SelectMany(change => change.Files.Keys).ToList();
        bool On(string device) => paths.Exists(path => path.StartsWith(device, StringComparison.OrdinalIgnoreCase));
        List<string> inside = (On("mc0:"), On("mc1:")) switch
        {
            (true, true) => ["both memory cards"],
            (true, false) => ["memory card 1"],
            (false, true) => ["memory card 2"],
            _ => [],
        };
        if (On("mass"))
        {
            inside.Add("the USB stick");
        }

        return inside.Count == 0 ? LeavePs2On : "Leave the PS2 on, and " + string.Join(" and ", inside) + " in it, until it's done.";
    }

    /// <summary>
    /// The question's box: what is made, copied, changed and kept, what stays as it is, and last <paramref name="left"/>, what the last
    /// change left (<see cref="OplStillThere"/>), empty for nothing. <paramref name="cards"/> is how many more memory cards the new
    /// partition has room for.
    /// </summary>
    internal static IReadOnlyList<string> OplMoveBox(OplMovePlan plan, int megabytes, long free, long freeNow, long cards, string left) =>
    [
        "New: " + plan.To + ", " + PartitionSize(megabytes) + ", with about " + RoomLeft(free) + " free (now " + FileSize.Text(freeNow) + ")"
            + (cards == 0 ? string.Empty : ". Room for " + (cards == 1 ? "1 more memory card" : "about " + Number(TwoFigures(cards)) + " more memory cards") + " of 8 MB."),
        "Copied: " + Files((int)Math.Min(plan.Inside.Files, int.MaxValue)) + ", " + FileSize.Text(plan.Inside.Bytes),
        .. plan.Menus.Changes.Select(change => "Changed: " + MenuNamed(change.Menu) + (change.Menu.IsButtons ? " start " : " starts ") + ItemsNamed(change.Items) + " from " + plan.To),
        "Kept: " + plan.From + ", the old partition, as a backup",
        .. plan.Menus.Stays.Select(stays => "Not changed: " + (stays.Menu is { } menu ? MenuNamed(menu) : "a start-up menu") + ". " + StaysAsItIs(stays, plan.From)),
        .. left.Length == 0 ? [] : new[] { left },
    ];

    // That it goes on starting its items from the partition OPL leaves, and that this works, is said only where it is known; else why it stays.
    private static string StaysAsItIs(OplMenuStays stays, string from) =>
        stays.StartsFromOld && stays.Items.Length > 0
            ? (stays.Menu?.IsButtons == true ? "They go" : "It goes") + " on starting " + stays.Items + " from " + from + ", which works."
            : Ended(stays.Why);

    /// <summary>
    /// The new partition of the last change where it is still there (<see cref="OplMoveRecord.NewNow"/>), a line of the box; empty for none.
    /// The new change's record takes that one's place, so it is said here for the last time.
    /// </summary>
    internal static string OplStillThere(OplMoveRecord record, bool held, BayPartitions? disk) => record.NewNow(held, disk) switch
    {
        OplNewNow.There => "Still there: " + record.To + ", the unfinished copy from the last change",
        OplNewNow.Kept => "Still there: " + record.To + ", from the last change that didn't finish",
        OplNewNow.Waits => "Perhaps still there: " + record.To + ", the unfinished copy from the last change",
        _ => string.Empty,
    };

    /// <summary>"Free HDBoot's menu", and for one that isn't on the hard disk its place: "FreeMcBoot's menu on memory card 1".</summary>
    internal static string MenuNamed(StartupMenu menu)
    {
        var place = menu.Paths.Count == 0 ? null : Place.Of(menu.Paths[0])?.Place;
        return menu.Title + (place is null or { Kind: PlaceKind.Partition } ? string.Empty : " on " + place.InWords);
    }

    // Up to four names whole; of more, the first three.
    private static string ItemsNamed(IReadOnlyList<string> items) =>
        items.Count == 4 ? string.Join(", ", items.Take(3)) + " and " + items[3] : Named(items);

    /// <summary>
    /// Why no bigger size than <paramref name="largest"/> is offered: on a disk of this size the PS2 makes none bigger in one piece, or no free piece
    /// takes one now; empty with the biggest Loadout makes for OPL.
    /// </summary>
    internal static string OplWhyNoBigger(int largest, BayPartitions disk) =>
        !OplSizes.All.Any(megabytes => megabytes > largest) ? string.Empty
            : OplSizes.All.Any(megabytes => megabytes > largest && OplSizes.CanBe(disk, megabytes)) ? "Bigger sizes don't fit on this hard disk now."
            : "Loadout makes partitions of up to " + PartitionSize(largest) + " on this hard disk.";

    internal static string OplMoveNote(int megabytes, string whyNoBigger) => Text(
        whyNoBigger,
        PartitionSize(megabytes) + " less is free for games until you remove the old partition.",
        "If this PC goes off, the PS2 goes on by itself.",
        "If the PS2 goes off, connect again: Loadout says what is left to do.");

    /// <summary>Free room as a promise, rounded down to two figures: "3.8 MB", "890 MB", "7.4 GB".</summary>
    internal static string RoomLeft(long bytes)
    {
        var (unit, name) = bytes >= 1L << 30 ? (1L << 30, " GB") : bytes >= 1L << 20 ? (1L << 20, " MB") : (1L << 10, " KB");
        var tenths = bytes * 10 / unit;
        return tenths < 100 ? (tenths / 10m).ToString("0.#", CultureInfo.InvariantCulture) + name : Number(TwoFigures(tenths / 10)) + name;
    }

    private static long TwoFigures(long count)
    {
        var step = 1L;
        while (count / step >= 100)
        {
            step *= 10;
        }

        return count / step * step;
    }

    // ---- Before the question ----

    internal static CardNews ReadingOplPartition { get; } = new(CardNewsKind.Busy, "Reading OPL's partition", "Counting OPL's files.");

    /// <summary>The news while a Loadout Bay the PS2 has no room to keep starts from this PC, before the question (W10).</summary>
    internal static CardNews StartingNewBay { get; } = new(
        CardNewsKind.Busy, "Starting the new Loadout Bay", "It runs until the PS2 is switched off; then it's saved in the bigger partition.");

    /// <summary>A change of OPL's partition runs on the PS2, begun by another Loadout or before a connection was lost.</summary>
    internal static CardNews OplChangesNow { get; } = new(CardNewsKind.Info, "The PS2 is changing OPL's partition", "Wait until it's done, and leave the PS2 on.");

    /// <summary>
    /// The card of a page that has read nothing meanwhile, with nothing to press: <paramref name="what"/>, such as "its apps", shows there after a Connect
    /// once that is done; by itself only where the page reads the PS2 as that ends (<paramref name="readsAgain"/>), as this Loadout runs it or follows it.
    /// </summary>
    public static SetupCard OplChangesCard(string what, bool readsAgain = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(what);
        return new(OplChangesNow.Headline, readsAgain ? char.ToUpperInvariant(what[0]) + what[1..] + " show here once it's done." : "Connect once it's done to see " + what + ".", []);
    }

    /// <summary>The same on every tab of PS2 Setup.</summary>
    public static SetupCard OplChangesSetup(bool readsAgain) => OplChangesCard("its settings, memory cards and files", readsAgain);

    /// <summary>It changed since the question, or since the page read it (X6).</summary>
    internal static CardNews OplChanged { get; } = new(CardNewsKind.Warn, "Something in OPL's partition changed meanwhile", "Loadout changed nothing. Try again.");

    /// <summary>After "Try again…", where OPL's partition has the size asked for by now, or more than that.</summary>
    internal static CardNews OplIsThatSize(int megabytes) => new(CardNewsKind.Info, OplIsNow(megabytes), "It was changed meanwhile, so there is nothing left to do.");

    private const string OplUnchanged = "OPL's partition wasn't changed";

    internal static CardNews OplStoppedBefore { get; } = new(CardNewsKind.Warn, OplUnchanged, "You stopped it before anything was changed.");

    internal static CardNews OplNotChanged(string reason) => new(CardNewsKind.Warn, OplUnchanged, Ended(reason));

    internal static CardNews OplNotRead(string message) => new(CardNewsKind.Error, "Couldn't read OPL's partition", Ended(message) + " Nothing was changed.");

    internal static CardNews OplCantCopy(string path) => OplNotChanged(
        "Loadout Bay can't copy " + (Place.Of(path) is { } at ? PathIn(at.Inner) : path) + ": it is 4 GB or more. If you don't need it, delete it on the Files tab, then try again.");

    /// <summary>For a name Loadout Bay can't use, in <paramref name="folder"/>, empty for the top folder, null where it isn't found any more.</summary>
    internal static CardNews OplOddName(string partition, string? folder) => OplNotChanged(
        "Loadout Bay can't copy a file or folder in " + (folder is null ? partition : folder.Length == 0 ? "the top folder of " + partition : PathIn(folder))
            + ", because of its name. Rename or delete it on the PS2, with wLaunchELF, then try again.");

    /// <summary>The hard disk has no piece of the least size that would do (W8).</summary>
    internal static CardNews OplNoPiece(BayPartitions disk, int least, bool sony)
    {
        var largest = disk.FitsMegabytes.DefaultIfEmpty(0).Max();
        var limited = disk.LimitBytes > 0 && disk.LimitBytes < disk.DiskBytes;
        return new(
            CardNewsKind.Warn, "There isn't room for a new OPL partition",
            Text(
                "The hard disk has no free piece of " + PartitionSize(least) + (limited ? " in " + FirstPart("its", string.Empty, disk.LimitBytes, sony) : string.Empty)
                    + (largest > 0 ? "; the largest that fits is " + PartitionSize(largest) + "." : "."),
                "Removing games you don't play, on Installed Games, can make room."));
    }

    // What helps wherever no size does.

    /// <summary>
    /// For who came for more room, where OPL's partition of <paramref name="megabytes"/> has the most it can have, or more, made by
    /// another program: what the PS2 makes in one piece on a disk of this size, or the biggest Loadout makes for OPL.
    /// </summary>
    internal static CardNews OplLargest(int megabytes, BayPartitions disk)
    {
        var (most, onDisk) = (OplSizes.All[^1], disk.MaxPieceMegabytes);
        return new(
            CardNewsKind.Warn, "OPL's partition can't be bigger",
            Text(
                onDisk < most ? "Loadout makes partitions of up to " + PartitionSize(onDisk) + " on this hard disk, and OPL has " + (megabytes > onDisk ? "a bigger one already." : "one that big.")
                    : "It is " + PartitionSize(megabytes) + (megabytes > most ? ", and the biggest Loadout makes for OPL is " + PartitionSize(most) + "." : ", the biggest Loadout makes for OPL."),
                MakeRoomInIt));
    }

    /// <summary>The same from the Files tab, where a smaller size is what doesn't fit: <paramref name="inUse"/> bytes are in it.</summary>
    internal static CardNews OplNoOtherSize(long inUse) => new(
        CardNewsKind.Warn, "No other size fits OPL's files",
        Text("A smaller partition wouldn't hold the " + FileSize.Text(inUse) + " in it, and Loadout makes no bigger one for OPL.", MakeRoomInIt));

    /// <summary>OPL's partition can be bigger, but no size this hard disk can have holds it all: <paramref name="least"/> would.</summary>
    internal static CardNews OplNeedsMoreThanFits(int least, BayPartitions disk) => OplNotBigEnough(
        "OPL's files need " + PartitionSize(least) + ", and Loadout makes partitions of up to " + PartitionSize(disk.MaxPieceMegabytes) + " on this hard disk.");

    /// <summary>The largest one has <paramref name="missing"/> bytes too little: said by itself, as both figures can read the same.</summary>
    internal static CardNews OplNeedsTooMuch(long missing)
    {
        const long Megabyte = 1L << 20;
        return OplNotBigEnough("The biggest Loadout makes for OPL, " + PartitionSize(OplSizes.All[^1]) + ", is "
            + FileSize.Text((missing + Megabyte - 1) / Megabyte * Megabyte) + " too small for its files.");
    }

    private static CardNews OplNotBigEnough(string why) => new(CardNewsKind.Warn, "OPL's partition can't be made big enough", Text(why, MakeRoomInIt));

    // ---- The new partition of a move that ended without its switch ----

    /// <summary>
    /// What to say of it now (<see cref="OplMoveRecord.NewNow"/>), after how the move ended; empty where there is nothing to say. Never
    /// that it is gone while the hard disk still waits with a change, nor of one that is there.
    /// </summary>
    internal static string OplNewPartitionNow(OplMoveRecord record, bool held, BayPartitions? disk) => record.NewNow(held, disk) switch
    {
        OplNewNow.Gone => "The unfinished copy is gone.",
        OplNewNow.There => "The unfinished copy, " + record.To + ", is still there: " + OnItsRow + ".",
        OplNewNow.Kept => OplCopyIsReady(record.To),
        OplNewNow.Waits => "The hard disk didn't finish a change, so the new partition, " + record.To
            + ", may still appear or go when Loadout Bay next starts. If it's there then, " + OnItsRow + ". The disk may be failing.",
        _ => string.Empty,
    };

    /// <summary>
    /// The news of a change that was cut once its copy was whole, and settled (<see cref="OplNewNow.Kept"/>). That saves made since aren't
    /// in the new partition belongs in the question of the switch to it.
    /// </summary>
    internal static CardNews OplCutAtItsLastStep(OplMoveRecord record) => new(
        CardNewsKind.Warn, "OPL still uses its old partition", "The change was cut short at its last step. " + OplCopyIsReady(record.To));

    private static string OplCopyIsReady(string to) => "The new partition, " + to + ", is ready: switch OPL to it, or " + OnItsRow + ".";

    // Said on the Files tab, where its row is; the other pages say that tab (OplOnAnotherPage).
    private const string OnItsRow = "right-click it to remove it";

    // ---- A setting of OPL's that is lost ----

    internal static CardNews LookingForOplsFiles { get; } = new(CardNewsKind.Busy, "Looking for OPL's files", "Loadout looks at the hard disk's partitions.");

    /// <summary>
    /// The question. OPL itself never asks, and has nothing to choose there: with its setting's file gone it uses +OPL, and makes that one
    /// where there is none; with a file that holds nothing it has no partition at all. So nothing is said of which it uses now, and saves
    /// are backed up only after the choice, as Memory cards shows +OPL's before it.
    /// </summary>
    internal static FileQuestion AskOplChoice(IReadOnlyList<string> options, string only) => new(
        options.Count == 1 ? "Switch OPL to " + only + " again?" : "Which partition has OPL's files?",
        "Your games are still there, and so are OPL's files. But OPL's setting, which says where they are, is lost, so OPL may show no apps, artwork or saves, or older ones. "
            + "Loadout writes it again, and changes nothing else. Do this before you start OPL.",
        CardQuestionKind.Warn, true, options.Count == 1 ? "_Use " + only.Replace("_", "__", StringComparison.Ordinal) : "_Use this partition", "Cancel")
    {
        Note = "The hard disk may be failing. When this is done, back up your saves on Memory cards.",
        NoteWarns = true,
        Picker = options.Count == 1 ? null : new CardPicker("OPL's partition", [.. options], [.. options.Select(_ => true)], 0),
    };

    internal static string OplChoiceOption(string name, int megabytes, bool likeliest) =>
        name + (megabytes > 0 ? ", " + PartitionSize(megabytes) : string.Empty) + (likeliest ? " (most likely)" : string.Empty);

    /// <summary>A partition with OPL's files that can't be chosen, a line of the box.</summary>
    internal static string OplNotOffered(string name, string reason) => "Not offered: " + name + ". " + Ended(reason);

    internal static CardNews OplNothingToChoose(IReadOnlyList<string> notOffered) => new(
        CardNewsKind.Warn, "No partition with OPL's files was found",
        Text(string.Join(' ', notOffered), "Nothing was changed."));

    internal static CardNews OplSettingThere { get; } = new(CardNewsKind.Info, "OPL's setting is there again", "Loadout changed nothing.");
}
