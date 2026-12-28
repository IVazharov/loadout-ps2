using Loadout.Bay;
using Loadout.Cards;

namespace Loadout.Files;

/// <summary>The words of Make partition… and Remove partition…, and of the look at the disk's list before a repair.</summary>
public static partial class FilesTexts
{
    /// <summary>Make partition…'s text: that nobody needs one for games comes first.</summary>
    internal const string MakePartitionBody =
        "You don't need one for games or for OPL. A partition is a part of the hard disk for files of other PS2 programs, such as wLaunchELF, and it leaves less room for games. "
            + LeavePs2On;

    /// <summary>Loadout Bay's own words for an APA-Jail disk (guard.c).</summary>
    internal const string SharedDisk =
        "This hard disk is shared with a PC's partitions, as PSBBN sets it up, so Loadout doesn't make or remove partitions on it.";

    internal const string NoRoomForPartition = "The hard disk has no room for a new partition.";

    /// <summary>For a partition Loadout Bay doesn't remove without giving a reason.</summary>
    internal const string BayKeepsIt = "Loadout keeps this partition.";

    /// <summary>Loadout Bay's own words for a partition a launcher starts a program from, while where it was started from isn't known (guard.c).</summary>
    internal const string MayRunFromIt =
        "Loadout Bay can't tell where it was started from, and a launcher starts a program from this partition, so Loadout keeps it.";

    /// <summary>Loadout Bay's own words while it couldn't read a launcher's file, or OPL's setting (guard.c).</summary>
    internal const string NeedsNotRead = "Loadout couldn't read which partitions the PS2 needs, so it removes none.";

    /// <summary>
    /// Loadout Bay's reason for keeping a partition (guard.c) with what to do about it, or that nothing needs doing; any other as it is.
    /// </summary>
    internal static string WhyKept(string reason) => reason + reason switch
    {
        NeedsNotRead => " Connect again. If this stays, look at the Start-up menu tab.",
        MayRunFromIt or "Loadout Bay can't tell which partition it was started from, so Loadout removes none." => StartFromTheMenu,

        // Not "from the menu": the menu may be what starts it from there.
        "Loadout Bay runs from this partition, so Loadout keeps it." => " To remove it, start Loadout Bay from another place, such as the USB stick, then connect.",
        "A launcher loads a driver from this partition when the PS2 starts, so Loadout keeps it."
            or "A launcher reads its settings from this partition, so Loadout keeps it." => " Everything works as it is.",
        _ => string.Empty,
    };

    /// <summary>What to do where Loadout Bay can't tell what started it.</summary>
    internal const string StartFromTheMenu = " Start Loadout Bay from the PS2's menu, then connect.";

    internal const string PartitionNameTakes = "A partition's name has up to 32 letters, digits and + _ . -";

    private const string RemovingRail = "Removing a partition";

    // ---- Make partition… ----

    // The part of the disk new partitions stay in; whose is "its" or "the", of what comes after the size.
    private static string FirstPart(string whose, string of, long limit, bool sony) => sony
        ? whose + " first " + FileSize.Text(limit) + of + ", the part Sony's HDD Browser can read" : "the PS2's part of " + (of.Length == 0 ? "it" : "the hard disk");

    internal static string NoRoomForPartitionBefore(long limit, bool sony) => "The hard disk has no room for a new partition in " + FirstPart("its", string.Empty, limit, sony) + ".";

    internal static string PartitionSize(int megabytes) => FileSize.Text((long)megabytes << 20);

    internal static string HasPartition(string name) => "The hard disk has a partition named " + name + " already.";

    internal static string FoundAs(string name) => "PS2 programs find it as hdd0:" + name + ".";

    /// <summary>What is free, why the sizes stop where they do, and why some of the room isn't offered.</summary>
    internal static string FreeForPartitions(BayPartitions disk, bool limited, bool sony)
    {
        var most = disk.FitsMegabytes.Max();
        var largest = (long)most << 20;
        return Text(
            FileSize.Text(disk.FreeBytes) + " of the hard disk is free" + (limited ? " for new partitions." : "."),
            disk.FreeBytes <= largest ? string.Empty
                : most >= disk.MaxPieceMegabytes
                    ? "Loadout makes partitions of up to " + FileSize.Text(largest) + " on this hard disk: bigger ones are made of pieces, which some PS2 disk tools damage."
                    : "The largest partition that fits is " + FileSize.Text(largest) + ".",
            limited ? "On this PS2, new partitions stay in " + FirstPart("the", " of the hard disk", disk.LimitBytes, sony) + "." : string.Empty);
    }

    internal static CardNews MakingPartition(string name) => new(CardNewsKind.Busy, "Making the partition " + name, LeavePs2On) { RailLine = "Making a partition", NoStop = CloseOnceDone("making " + name) };

    internal static CardNews PartitionMade(string name, int megabytes) =>
        new(CardNewsKind.Ok, name + " is on the hard disk", PartitionSize(megabytes) + ", ready for files. " + FoundAs(name));

    internal static CardNews MakeStopped { get; } = new(CardNewsKind.Warn, "No partition was made", "You stopped it before anything was changed.");

    /// <summary>Nothing was asked: the disk, looked at again, takes no new partition.</summary>
    internal static CardNews NoneMade(CardNewsKind kind, string reason) => new(kind, "No partition was made", Ended(reason));

    internal static CardNews NotMade(string name, string reason) => new(CardNewsKind.Error, name + " wasn't made", Ended(reason));

    internal static CardNews NoRoomToMake(int megabytes, bool pastLimit, long limit, bool sony)
    {
        var size = PartitionSize(megabytes);
        return new(
            CardNewsKind.Error, "There isn't room for " + (size.StartsWith('8') ? "an " : "a ") + size + " partition",
            (pastLimit ? "New partitions stay in " + FirstPart("the", " of the hard disk", limit, sony) + "." : "The hard disk's free space is in smaller pieces.")
                + " Choose a smaller size.");
    }

    internal static CardNews NameTaken(string name) => new(CardNewsKind.Error, HasPartition(name)[..^1], "Nothing was changed.");

    /// <summary>After an error of the disk's, a partition that is there; <paramref name="unopened"/> where it is known not to open.</summary>
    internal static CardNews HalfMade(string name, bool unopened) => new(
        CardNewsKind.Error, "Making " + name + " didn't finish",
        "It is on the hard disk, but " + (unopened ? "it can't be opened" : "the disk gave an error before it was ready") + ". Remove it, then make it again.");

    /// <summary>The hard disk took only a part of a change (<see cref="LoadoutBayException.ChangeHeld"/>): neither made nor surely not made.</summary>
    internal static CardNews MayStillAppear(string name, string message) => new(CardNewsKind.Warn, name + " may still appear", Ended(message));

    /// <summary>The same of a remove: neither gone nor surely kept.</summary>
    internal static CardNews MayStillGo(string name, string message) => new(CardNewsKind.Warn, name + " isn't removed yet", Ended(message));

    /// <summary>The answer to a change of the partitions didn't come (W17).</summary>
    internal static CardNews NotKnownWhether(string name, bool made) => new(
        CardNewsKind.Warn, "Loadout doesn't know whether " + name + " was " + (made ? "made" : "removed"),
        "The connection to Loadout Bay was lost. Connect again to see what's there.");

    /// <summary>
    /// After an error of the disk's, where the look at its list didn't tell what became of the partition: <paramref name="check"/> is a list
    /// that isn't whole, null where that look failed.
    /// </summary>
    internal static CardNews NotKnownAfterError(string name, bool made, BayPartitionCheck? check) => NotKnownWhether(name, made) with
    {
        Detail = "The hard disk gave an error" + (check is null ? ", and Loadout couldn't look at it after that." : ". " + ListDamaged(check).Headline + ".") + " Connect again to see what's there.",
    };

    /// <summary>As <see cref="AnotherPs2"/>, for what copies nothing.</summary>
    internal static CardNews AnotherPs2ForDisk(string answers) => new(CardNewsKind.Warn, answers, "Nothing was changed. Connect again to see what's there.");

    // ---- Remove partition…: off ----

    internal static string LastWayPartition(string name) => "Loadout Bay could no longer be started: keep " + name + ", or add Loadout Bay to a start-up menu first.";

    private static string FolderOrTop(string folder, string name) => folder.Length == 0 ? "top folder of " + name : "folder " + folder;

    // ---- Remove partition…: the question ----

    /// <summary>"Remove +OPL2 and its 214 files?", "Remove the empty partition +OPL2?"; for one with only folders, "Remove the partition +OPL2?".</summary>
    internal static string AskRemovePartition(string name, int files, bool empty) =>
        files > 0 ? "Remove " + name + " and its " + Files(files) + "?" : "Remove the " + (empty ? "empty " : string.Empty) + "partition " + name + "?";

    /// <summary>The title where nothing in it can be copied first.</summary>
    internal static string AskRemoveForGood(string name, int files) => "Remove " + name + (files == 0 ? string.Empty : " and its " + Files(files)) + " for good?";

    /// <summary>The question's text, <paramref name="more"/> before its last sentence.</summary>
    internal static string RemovePartitionBody(string name, int files, long bytes, long partitionBytes, params string[] more) => Text(
        [
            files == 0 ? "The partition " + name + " is deleted from the PS2, and its " + FileSize.Text(partitionBytes) + " become free."
                : "This deletes everything in the partition " + name + " from the PS2: " + Files(files) + ", " + FileSize.Text(bytes) + ".",
            .. more,
            LeavePs2On,
        ]);

    /// <summary>For a partition whose files are always copied, and how long that takes where it isn't short.</summary>
    internal static string CopiedFirst(int copied, TimeSpan takes) =>
        "Loadout copies " + (copied == 1 ? "it" : "them") + " to this PC first" + (takes < TellFrom ? "." : ", which takes " + TransferTime.Words(takes) + ".");

    internal static string SavesInPartition(int cards) =>
        "Its VMC folder holds OPL's memory cards" + (cards == 0 ? "." : ": the saves of " + (cards == 1 ? "1 game." : Number(cards) + " games."));

    // ---- Remove partition…: with memory cards no copy can have ----

    /// <summary>While the question's memory cards are read to their end.</summary>
    internal static string ReadingCards(string name) => "Reading " + name + "'s memory cards";

    internal const string ReadingCardsRail = "Reading cards";

    /// <summary>The same for a partition without cards, whose copy couldn't read some files before.</summary>
    internal static string ReadingFilesAgain(string name) => "Trying again to read what failed in " + name;

    internal const string ReadingFilesRail = "Reading files";

    /// <summary>While a remove without a copy only tries again what couldn't be read for the question.</summary>
    internal static string TryingAgain(string name) => ReadingFilesAgain(name) + " before removing it";

    /// <summary>
    /// The question's text, <paramref name="more"/> before its last sentences; <paramref name="atLeast"/> where a folder can't be listed,
    /// and <paramref name="tryFirst"/> where Copy to this PC… may still save something.
    /// </summary>
    internal static string RemoveForGoodBody(string name, int files, long bytes, long partitionBytes, bool atLeast, bool tryFirst, params string[] more) => Text(
        [
            files == 0 ? "The partition " + name + " is deleted from the PS2, and its " + FileSize.Text(partitionBytes) + " become free."
                : "This deletes everything in the partition " + name + " from the PS2: " + (atLeast ? "at least " : string.Empty) + Files(files) + ", " + FileSize.Text(bytes) + ".",
            .. more,
            tryFirst ? "To try Copy to this PC… first, cancel." : string.Empty,
            LeavePs2On,
        ]);

    /// <summary>The folders that can't be listed, <paramref name="folder"/> the first, in a partition with a <c>VMC</c> folder.</summary>
    internal static string UnreadBesideCards(string name, string folder, int folders) =>
        ErrorAtFolder(name, folder, folders) + ", so Loadout can't tell what's in there: any memory cards there are gone for good.";

    private static string ErrorAtFolder(string name, string folder, int folders) =>
        "The PS2's hard disk gives an error at the " + FolderOrTop(folder, name) + (folders == 1 ? string.Empty : " and " + Number(folders - 1) + " more")
            + (folder.Length == 0 ? string.Empty : " in " + name);

    /// <summary>
    /// How many of OPL's memory cards no copy can have; without <paramref name="onlyCards"/> other files are in OPL's <c>VMC</c> folder too, and without
    /// <paramref name="inVmc"/> some are elsewhere, which only may hold saves.
    /// </summary>
    internal static string CardsLost(int lost, int all, bool onlyCards, bool inVmc)
    {
        var some = lost < all ? Number(lost) + " of the " + Number(all) : all == 1 ? "the" : "the " + Number(all);
        var kind = onlyCards ? (all == 1 ? " memory card in it" : " memory cards in it") : (all == 1 ? " file" : " files") + (inVmc ? " in its VMC folder" : " that may hold saves");
        return "Loadout can't copy " + some + kind + " to this PC: "
            + (onlyCards ? (lost == 1 ? "its" : "their") + " saves are gone for good."
                : lost == 1 ? "it's gone for good, with any saves in it." : "they're gone for good, with any saves in them.");
    }

    /// <summary>One of those, a line of its own.</summary>
    internal static string LostCard(string card, bool big) => card + (big ? " is 4 GB or more" : " can't be read to its end");

    /// <summary>How many files that aren't cards can't be read.</summary>
    internal static string FilesLost(int count, bool besideCards) =>
        "Loadout can't copy " + Number(count) + (besideCards ? " other" : string.Empty) + (count == 1 ? " file" : " files") + " in it to this PC: " + (count == 1 ? "it's" : "they're") + " gone for good.";

    /// <summary>What an item Loadout can't name may be: in a <c>VMC</c> folder a card, else a folder with cards.</summary>
    internal static string UnnamedMayBeCards(bool inVmc, bool folder) =>
        inVmc ? "In a VMC folder, where OPL keeps memory cards, such an item may be a card with saves." : folder ? "Such an item may be a folder with OPL's memory cards." : string.Empty;

    // Those of a partition's files a copy takes: "files", "other 3 files", "other file".
    private static string ItsFiles(int copied, int files) => copied < files ? copied == 1 ? "other file" : "other " + Files(copied) : files == 1 ? "file" : "files";

    /// <summary>For cards that read whole, which are always copied, with the other files.</summary>
    internal static string OthersCopiedFirst(int copied, int files, TimeSpan takes) =>
        "Loadout copies its " + ItsFiles(copied, files) + " to this PC first"
            + (takes < TellFrom ? "." : ", which takes " + TransferTime.Words(takes) + ".");

    /// <summary>What goes with the partition and no copy can have: the files of 4 GB or more by their paths, and how many items can't be named.</summary>
    internal static string LostWithPartition(IReadOnlyList<string> big, int leftOut) =>
        "Loadout can't copy " + (big.Count == 0 ? string.Empty : Named(big) + " (4 GB or more)" + (leftOut == 0 ? string.Empty : " or "))
            + (leftOut == 0 ? string.Empty : LeftOutItems(leftOut) + " with a name or path it can't use")
            + " to this PC: " + (big.Count + leftOut == 1 ? "it's" : "they're") + " gone for good.";

    /// <summary>A program a menu item starts from the partition's own header, which is in no file.</summary>
    internal static string HeaderIsLost(string name) => "The program in " + name + "'s own header can't be copied to this PC: it's gone for good.";

    /// <summary>
    /// What a remove's choices do; the folder the copies go to is in the note (<see cref="DeleteCopiesGoTo"/>). <paramref name="copied"/> of
    /// the partition's <paramref name="files"/> can be copied, <paramref name="bytes"/> of them.
    /// </summary>
    internal static string RemoveChoice(DeleteWay way, int files, int copied, long bytes, TimeSpan takes) => way == DeleteWay.CopyFirst
        ? "Copy its " + ItsFiles(copied, files) + " to this PC first (" + FileSize.Text(bytes) + ", " + TransferTime.Words(takes) + ")"
        : "Remove it without a copy: its " + (files == 1 ? "file is" : "files are") + " gone for good";

    internal static string RemoveButton(DeleteWay way) => way == DeleteWay.CopyFirst ? "_Remove partition" : "_Remove for good";

    /// <summary>The same for a partition Loadout Bay can't open: nobody can tell what goes with it.</summary>
    internal static string AskRemoveUnread(string name) => "Remove " + name + " without knowing what's in it?";

    internal static string RemoveUnreadBody(long partitionBytes, string header = "") => Text(
        "Loadout can't open it, so it can't copy anything from it first. If another program keeps files there, they're gone for good. Its " + FileSize.Text(partitionBytes)
            + " become free.",
        header,
        LeavePs2On);

    /// <summary>
    /// The same for a partition that opens, of which <paramref name="folders"/> folders, <paramref name="folder"/> the first (empty for the
    /// top one), can't be listed: what is known to be in it, that nothing at all is copied, and with <paramref name="saves"/> how to keep
    /// what still can be read.
    /// </summary>
    internal static string RemoveUnlistedBody(
        string name, string folder, int folders, int files, long bytes, int leftOut, bool saves, string header, long partitionBytes) => Text(
        ErrorAtFolder(name, folder, folders) + ", so Loadout can't tell what's in there: OPL's memory cards may be, too.",
        files + leftOut == 0 ? string.Empty
            : "Loadout can see at least " + (files == 0 ? string.Empty : Files(files) + " (" + FileSize.Text(bytes) + ")" + (leftOut == 0 ? string.Empty : " and "))
                + (leftOut == 0 ? string.Empty : LeftOutItems(leftOut) + " with a name or path it can't use, which may be " + (leftOut == 1 ? "a folder" : "folders") + " with OPL's memory cards") + ".",
        "Nothing is copied to this PC first, not even what can be read: everything in the partition is gone for good.",
        header,
        saves ? "To keep what still opens, cancel, and use Copy to this PC… first." : string.Empty,
        "Its " + FileSize.Text(partitionBytes) + " become free.",
        LeavePs2On);

    /// <summary>What stops working with the partition: "Free HDBoot's menu item wLaunchELF starts its program from +MEDIA, so it stops working."</summary>
    internal static string StopsWorking(string item, string partition, bool only) =>
        item + (only ? " starts its program from " + partition + ", so it stops working." : " looks for its program in " + partition + " too, so it may stop working.");

    internal static string LauncherStarts(string file, string partition) => "A launcher starts " + file + " from " + partition + ", so that stops working.";

    internal static string AndMore(int count) => "And " + Number(count) + " more.";

    /// <summary>A path in a place on the PS2 as a person reads it: <c>CFG/a.cfg</c>, with the <c>/</c> its launchers write; the paths of this PC's copies keep their <c>\</c>.</summary>
    internal static string PathIn(string inner) => string.Join('/', inner.Split('/').Select(name => BayWire.NameText(BayWire.UnescapeName(name))));

    // ---- Remove partition…: refused before it starts ----

    internal static CardNews RemoveStoppedBefore { get; } = new(CardNewsKind.Warn, "Nothing was removed", "You stopped it before anything was removed. " + AllThere);

    internal static CardNews NothingRemoved(string reason) => new(CardNewsKind.Error, "Nothing was removed", Ended(reason));

    internal static CardNews PartitionGone(string name) => new(CardNewsKind.Warn, name + " isn't on the hard disk any more", "Nothing was removed.");

    internal static CardNews PartitionNotCounted(string name, string message) =>
        new(CardNewsKind.Error, "Loadout couldn't count what's in " + name, Text(Ended(message), "Nothing was removed."));

    internal static CardNews NoRoomForRemove(string folder, long need, long free) => new(
        CardNewsKind.Error, "There isn't room on " + Drive(folder),
        "The copy needs " + FileSize.Text(need) + ", and " + FileSize.Text(free) + " is free there. Nothing was removed. " + MakeRoomForCopies);

    /// <summary>For one none of whose files is expected to be copied: what couldn't be read is tried once more.</summary>
    internal static CardNews NoRoomToTryAgain(string folder, long need, long free) => new(
        CardNewsKind.Error, "There isn't room on " + Drive(folder),
        "Loadout tries once more to copy what couldn't be read. That needs " + FileSize.Text(need) + ", and " + FileSize.Text(free) + " is free there. Nothing was removed. " + MakeRoomForCopies);

    // ---- Remove partition…: busy, and its end ----

    internal static string CopyingBeforeRemove(string name) => "Copying " + name + "'s files to this PC before removing it";

    internal static CardNews CheckingBeforeRemove(string name) => new(CardNewsKind.Busy, "Checking " + name + " before removing it", string.Empty) { RailLine = RemovingRail };

    internal static CardNews RemovingPartition(string name) => new(CardNewsKind.Busy, "Removing the partition " + name, LeavePs2On) { RailLine = RemovingRail, NoStop = CloseOnceDone("removing " + name) };

    /// <summary>It isn't as the question said (W16), or not as it was copied (W25).</summary>
    internal static CardNews PartitionChanged(string name, bool copied) => new(
        CardNewsKind.Warn, name + (copied ? " changed while Loadout copied it" : " changed since Loadout counted it"), "Nothing was removed. Try again.");

    /// <summary>The copy to this PC didn't come to its end, so that the partition stays.</summary>
    internal static CardNews NotCopiedToRemove(string name, CopyStop stop, string? at, string reason) => stop switch
    {
        CopyStop.Cancelled => new(CardNewsKind.Warn, "Nothing was removed", "You stopped the copy to this PC before it finished. " + AllThere),
        CopyStop.PcFull => new(CardNewsKind.Error, "There isn't room on " + Drive(reason), "Loadout copies the partition's files to this PC first. Nothing was removed. " + MakeRoomForCopies),
        CopyStop.Lost => new(CardNewsKind.Error, name + " is still on the hard disk", "The connection to Loadout Bay was lost while Loadout copied its files. Nothing was removed."),
        _ => new(
            CardNewsKind.Error, name + " is still on the hard disk",
            Text(at is null || stop == CopyStop.PcFailed ? Ended(reason) : "Loadout couldn't copy " + at + " to this PC: " + Ended(reason), "Nothing was removed.")),
    };

    /// <summary>The copy to this PC met files that can't be read and that the question didn't name: how to be asked about them.</summary>
    internal static CardNews NotReadToRemove(string name, IReadOnlyList<string> files) => new(
        CardNewsKind.Error, name + " is still on the hard disk",
        "Loadout couldn't read " + Named(files) + " to " + (files.Count == 1 ? "its" : "their") + " end. Nothing was removed. Choose Remove partition… again: Loadout then asks about removing it without "
            + (files.Count == 1 ? "that file." : "those files."));

    internal static CardNews BayKeepsPartition(string name, string reason) =>
        new(CardNewsKind.Error, "Loadout Bay keeps " + name, Text(Ended(WhyKept(reason)), "Nothing was changed."));

    internal static CardNews NotRemoved(string name, string reason) => new(CardNewsKind.Error, name + " wasn't removed", Ended(reason));

    /// <summary>After an error of the disk's in the middle of it: a piece of it may be gone.</summary>
    internal static CardNews NotRemovedWhole(string name, string reason) => new(CardNewsKind.Error, name + " wasn't removed whole", Ended(reason));

    /// <summary>After an error of the disk's: it is in the list, and what was in it can't be read any more.</summary>
    internal static CardNews HalfRemoved(string name) => new(
        CardNewsKind.Error, "Removing " + name + " didn't finish", "It is still on the hard disk, but it can't be opened any more. Remove it again.");

    /// <summary>
    /// It is gone. <paramref name="largest"/> is the size, in MB, of the largest partition that fits now, null where that isn't known;
    /// <paramref name="lost"/> how many items couldn't be copied, and <paramref name="header"/> whether a program in its header couldn't
    /// either, for a remove with a copy.
    /// </summary>
    internal static CardNews PartitionRemoved(string name, int? largest, string? folder, int copied, int lost, bool header) => new(
        CardNewsKind.Ok, name + " is removed",
        Text(
            folder is null || lost == 0 ? string.Empty : lost == 1 ? "1 item that couldn't be copied is gone." : Number(lost) + " items that couldn't be copied are gone.",
            folder is null || !header ? string.Empty : "The program in its own header is gone.",
            RoomNow(largest),
            folder is null ? string.Empty : "Its " + (lost == 0 ? string.Empty : "other ") + (copied == 1 ? "file is" : "files are") + InFolder(folder)));

    private static string RoomNow(int? largest) => largest is { } size ? "The hard disk has room for a new partition of up to " + PartitionSize(size) + "." : string.Empty;

    /// <summary>
    /// It is gone, with saves no copy has, or may: <paramref name="cards"/> are the memory cards that couldn't be copied, or with
    /// <paramref name="onlyCards"/> false files of OPL's <c>VMC</c> folder, <paramref name="files"/> the others that couldn't be read,
    /// <paramref name="others"/> how many more files and items weren't copied, and <paramref name="unread"/> how many folders couldn't be listed.
    /// What is gone comes first, and never takes more than the panel shows in the smallest window (<see cref="GoneShows"/>): else it is in numbers, and
    /// the names at the end.
    /// </summary>
    internal static CardNews PartitionRemovedForGood(
        string name, int? largest, string? folder, int copied, IReadOnlyList<string> cards, bool onlyCards, IReadOnlyList<string> files, int others, DeleteWay way,
        int unread, bool header)
    {
        var gone = Text(
            cards.Count == 0 ? string.Empty
                : onlyCards ? "The saves on " + Named(cards) + " are gone for good."
                : Named(cards) + (cards.Count == 1 ? " is gone for good, with any saves in it." : " are gone for good, with any saves in them."),
            files.Count == 0 ? string.Empty : Named(files) + " couldn't be read and " + (files.Count == 1 ? "is" : "are") + " gone for good.",
            others == 0 ? string.Empty
                : way == DeleteWay.WithoutCopy ? folder is null && cards.Count + files.Count == 0 ? "Nothing in it was copied to this PC." : "What else was in it wasn't copied."
                : Number(others) + " other " + (others == 1 ? "item that couldn't be copied is gone." : "items that couldn't be copied are gone."),
            unread == 0 ? string.Empty : "What was in the " + (unread == 1 ? "folder" : "folders") + " Loadout couldn't read is gone, too.",
            header ? "The program in its own header is gone." : string.Empty);
        IReadOnlyList<string> names = [];
        if (gone.Length > GoneShows)
        {
            names = [.. cards, .. files];
            gone = "Gone for good: " + Named(
            [
                .. cards.Count == 0 ? Array.Empty<string>() : [onlyCards ? "the saves on " + Number(cards.Count) + " memory card" + (cards.Count == 1 ? string.Empty : "s") : Files(cards.Count) + " of OPL's VMC folder"],
                .. files.Count == 0 ? Array.Empty<string>() : [Files(files.Count) + " that couldn't be read"],
                .. others == 0 ? Array.Empty<string>() : [way == DeleteWay.WithoutCopy ? "what else was in it" : Number(others) + " other item" + (others == 1 ? string.Empty : "s")],
                .. unread == 0 ? Array.Empty<string>() : [Number(unread) + " folder" + (unread == 1 ? string.Empty : "s") + " that couldn't be read"],
                .. header ? ["the program in its header"] : Array.Empty<string>(),
            ], all: true) + ".";
        }

        return new CardNews(
            CardNewsKind.Ok, name + " is removed",
            Text(gone, RoomNow(largest), folder is null ? string.Empty : CouldCopy(folder, copied), names.Count == 0 ? string.Empty : "Not on this PC: " + Named(names) + "."));
    }

    // What two lines of the status panel hold beside its button in the smallest window, 960 x 640, in characters.
    private const int GoneShows = 135;

    private static string CouldCopy(string folder, int copied) =>
        "The " + (copied == 1 ? "file Loadout could copy is" : Files(copied) + " Loadout could copy are") + InFolder(folder);

    // Where the copies are, at the end of a news of two lines: of a long path the middle goes, as the panel would cut its end, the partition's name. The whole
    // one is behind "Show on this PC".
    private static string InFolder(string folder) => " on this PC, in " + Short(Shown(folder), FolderShows) + ".";

    // What the two lines have room for after what else such a news says, in characters.
    private const int FolderShows = 60;

    /// <summary>
    /// The same news with where the copies are that a remove made, though the partition may still be there; <paramref name="copied"/> is how
    /// many files they are of where some couldn't be copied, else null.
    /// </summary>
    internal static CardNews WithCopies(CardNews news, string? folder, int? copied) => folder is null ? news : news with
    {
        Detail = Text(news.Detail, copied is { } some ? CouldCopy(folder, some) : "The copies of its files are" + InFolder(folder)),
    };

    // ---- The look at the list, and its repair ----

    internal static CardNews LookingAtList { get; } =
        new(CardNewsKind.Busy, "Looking at the hard disk's list of games", "On a big hard disk this can take a few minutes.") { RailLine = "Reading the list of games" };

    internal static CardNews ListNotLookedAt(string message) => new(CardNewsKind.Error, "Loadout couldn't look at the hard disk's list of games", Text(Ended(message), "Nothing was changed."));

    internal static CardNews RepairStopped { get; } = new(CardNewsKind.Warn, "The list wasn't repaired", "You stopped it before anything was changed.");
}
