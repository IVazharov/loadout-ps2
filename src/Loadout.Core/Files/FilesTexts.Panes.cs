using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>The words of the Files tab's panes: the places, the folder shown, its buttons, notes and empty states, and the bar of finds.</summary>
public static partial class FilesTexts
{
    /// <summary>The button of a card that reads the PS2 again.</summary>
    public const string ConnectAgain = "Connect again";

    /// <summary>The links of a folder's note and of the cards, each to where the thing is done.</summary>
    public const string GoToMemoryCards = "Go to Memory cards";
    public const string GoToOplSettings = "Go to OPL's settings";
    public const string GoToStartupMenu = "Go to Start-up menu";
    public const string GoToInstalledGames = "Installed Games";
    public const string GoToApps = "Go to Apps";

    /// <summary>The link beside another page's line of what waits on the Files tab (<see cref="FindsBar.Line"/>).</summary>
    public const string OpenFiles = "Open Files";

    /// <summary>What stands in the list while a folder is read, once that takes 300 ms (F4).</summary>
    public const string ReadingFolder = "Reading the folder…";

    /// <summary>The same while the places are read for the first time.</summary>
    internal const string ReadingPlaces = "Reading the PS2's files…";

    /// <summary>Why the buttons are off while something is read.</summary>
    internal const string StillReadsFolder = "Loadout is still reading this folder.";
    internal const string StillReadsPlaces = "Loadout is still reading the PS2's files.";

    /// <summary>The Changed column's tooltip where the USB stick's folder has it, for a file whose change didn't finish.</summary>
    public const string StickTellsNoDates = "The USB stick doesn't tell when its files changed.";

    // --- The places ---

    internal const string Reading = "Reading…";
    internal const string RoomNotRead = "Not read";
    internal const string NoStick = "No stick";
    /// <summary>The second line of a slot without a formatted PS2 memory card.</summary>
    internal static string CardDetail(BayCardKind kind) => kind switch
    {
        BayCardKind.Ps2Unformatted => "Not formatted",
        BayCardKind.PlayStation => "PlayStation card",
        BayCardKind.Other => "Not a PS2 card",
        _ => "No card",
    };

    internal const string CantBeOpened = "Can't be opened";
    internal const string ReadOnly = "Read only";
    internal const string NoneFound = "None found";
    internal const string OnInstalledGames = "On Installed Games";
    internal const string OplHolds = "OPL's apps, artwork and settings";
    internal const string CommonHolds = "Settings of OPL and other programs";

    /// <summary>A partition with a folder of OPL's while its setting is lost: nobody can tell which one it used.</summary>
    internal const string OplLostHolds = "Has OPL's files";

    internal const string HardDisk = "HARD DISK";

    /// <summary>Between what a place holds and its room.</summary>
    internal const string Between = " · ";

    internal const string FreeForAll = "Free for games and new partitions.";

    internal const string FreeForGames = "Free for games.";

    internal const string FilesInPartitions = "Files go into a partition, each with its own free room.";

    internal const string StillReadsDisk = "Loadout is still reading the hard disk's partitions.";

    internal const string DiskNotRead = "Loadout hasn't read the hard disk's partitions.";

    private const string StartAgain = "If this PS2 has a hard disk, start Loadout Bay on the PS2 again, then Connect again.";

    internal const string NoDiskTip = StartAgain;

    internal const string OwnPartitionsTip = "Partitions the PS2's own system and other programs keep. Loadout only reads them.";

    internal const string GamesTip = "Games are installed and removed on Installed Games.";

    private const string PortsAreSlow = "The PS2's USB ports are an old, slow kind: ";

    // Loadout Bay's own words for a file off OPL's partition on such a disk (guard.h).
    internal const string SharedDiskFiles =
        "This hard disk is shared with a PC's partitions, as PSBBN sets it up, so Loadout changes files only in OPL's partition.";

    /// <summary>"3.8 MB free".</summary>
    internal static string FreeRoom(long free) => FileSize.Text(free) + " free";

    /// <summary>"12 GB free of 16 GB"; a memory card's size isn't known to its driver, so that ends at "free".</summary>
    internal static string FreeRoom(BayPlaceSpace space) => FreeRoom(space.Free) + (space.Total > 0 ? " of " + FileSize.Text(space.Total) : string.Empty);

    internal static string OwnPartitions(int count) => "PS2's own partitions · " + Number(count);

    internal static string GamesRow(int games) => games == 0 ? "No games" : Games(games);

    /// <summary>The USB stick's tooltip (W19), with the time <paramref name="aGigabyte"/> a copy of 1 GB to it takes.</summary>
    internal static string StickTip(BayPlaceSpace? space, TimeSpan aGigabyte) =>
        "The USB stick in the PS2" + (space is null ? ". " : ": " + FreeRoom(space) + ". ") + PortsAreSlow + "1 GB takes " + TransferTime.Words(aGigabyte) + " to copy.";

    internal static string CardTip(Place card, BayPlaceSpace? space) => Capital(card.InWords) + (space is null ? "." : ": " + FreeRoom(space) + ".");

    /// <summary>A partition's tooltip: its name, what it holds where that is known, and its room.</summary>
    internal static string PartitionTip(Place partition, string holds, string room) => partition.InWords + ": " + Text(holds, room);

    internal const string OplTip = "OPL keeps its apps, artwork, game settings and memory cards here.";

    internal const string OplLostTip =
        "OPL's setting is lost, so Loadout can't tell which partition OPL used. Until you choose it, Loadout doesn't remove this one, and doesn't delete or rename OPL's folders in it.";

    internal const string CommonTip = "OPL and other programs keep settings here.";

    /// <summary>Why a partition's row can't be opened: its name, or what it is.</summary>
    internal static string CantOpenWhy(bool byName) => byName ? "Its name has characters Loadout can't use." : "It isn't set up for PS2 files.";

    /// <summary>After "Read only. ", a place's or a folder's reason.</summary>
    internal static string ReadOnlyFor(string reason) => Text(ReadOnly + ".", Ended(reason));

    // --- The cards in place of a folder's list ---

    /// <summary>F1: not connected, with what the tab shows; the status alone says what to do.</summary>
    public static SetupCard NotConnectedCard() => new(
        "Connect to see the PS2's files", "The USB stick in the PS2, its hard disk and both memory cards, as files and folders.",
        [CardTexts.ConnectButton, CardTexts.FindBayButton]);

    /// <summary>While a game installs and the page has no read: nothing to do but wait.</summary>
    internal static SetupCard InstallingCard => SetupTexts.InstallingCard;

    /// <summary>F2: a Loadout Bay without the Files commands, with the version Loadout sends.</summary>
    public static SetupCard TooOldCard(string ourVersion) => new(
        "Update Loadout Bay to see the PS2's files", "Loadout sends Loadout Bay " + ourVersion + " to the PS2, then reads its files.", [CardTexts.UpdateBayName]);

    /// <summary>F6.</summary>
    internal static SetupCard NoStickCard { get; } =
        new("No USB stick is in the PS2", "Plug one into a USB port on the front of the PS2, then Connect again.", [ConnectAgain]);

    /// <summary>F7, for each kind of card that isn't a formatted PS2 memory card.</summary>
    internal static SetupCard NoCardCard(int slot, BayCardKind kind) => kind switch
    {
        BayCardKind.Ps2Unformatted => new("Memory card " + Number(slot + 1) + " isn't formatted", "Format it on Memory cards to keep files on it.", [GoToMemoryCards]),
        BayCardKind.PlayStation => CardTexts.PlayStationCardIn(slot),
        BayCardKind.Other => new("The card in slot " + Number(slot + 1) + " isn't a PS2 memory card", "Loadout reads PS2 memory cards only.", []),
        _ => new("No PS2 memory card in slot " + Number(slot + 1), "Loadout Bay finds no formatted PS2 memory card there. Put one in, then Connect again.", [ConnectAgain]),
    };

    /// <summary>A partition that can't be opened; <paramref name="removes"/> where it can be removed.</summary>
    internal static SetupCard CantOpenCard(string name, bool byName, bool removes) => new(
        "Loadout can't open " + name,
        Text(
            CantOpenWhy(byName), byName ? string.Empty : "Another program may use it, or making it didn't finish.",
            removes ? "You can remove it with ▾ beside HARD DISK." : string.Empty),
        []);

    internal static SetupCard NoDiskCard { get; } = new("No hard disk was found", StartAgain, [ConnectAgain]);

    /// <summary>The button of a list the disk's own error kept from being read, which looks at it: on the row's card, and beside <see cref="ListNotRead"/>.</summary>
    public const string CheckList = "Check it…";

    // On the card in place of the files while the page's panel above says why, with the button for it.
    public const string NothingUntilChecked = "Nothing to show until it's checked.";
    public const string NothingUntilRepaired = "Nothing to show until it's repaired.";
    public const string NothingUntilConnected = "Connect again to see what's there.";

    /// <summary><see cref="CheckList"/>'s tooltip.</summary>
    public const string CheckListTip = "Loadout Bay looks at the list and changes nothing.";

    /// <summary>What Loadout Bay does meanwhile: why the button is off, and what a folder waits for.</summary>
    public const string LooksAtListNow = "It is looking at the hard disk's list of games.";

    /// <summary>The news of such a list, once a read: Loadout looks at it only when asked.</summary>
    public static CardNews ListNotRead => new(CardNewsKind.Warn, "Loadout can't read the hard disk's list of games", "Loadout Bay can check what's wrong with it. That changes nothing.");

    internal static SetupCard CheckListCard => new(ListNotRead.Headline, ListNotRead.Detail + " " + LookingAtList.Detail, [CheckList]);

    /// <summary>After Cancel: a look Loadout Bay was asked for goes on.</summary>
    internal static CardNews LookGoesOn => new(CardNewsKind.Info, "Loadout Bay finishes looking at the list first", "Until then nothing else on the PS2 can be read.");

    /// <summary>Cancel's tooltip while Loadout Bay looks.</summary>
    internal const string CancelLookTip = "Stops waiting for it. Loadout Bay finishes looking at the list first.";

    /// <summary>The look found nothing wrong.</summary>
    internal static CardNews ListIsWhole => new(CardNewsKind.Info, "The hard disk's list of games is whole", "Loadout couldn't read it before. Connect again to try once more.");

    /// <summary>A look that came to nothing.</summary>
    internal static CardNews LookFailed(LoadoutBayException failure) => CopyToPcEnd.StopOf(failure) == CopyStop.Lost ? LostOf(failure) : ListNotLookedAt(failure.Message);

    /// <summary>A list of games and partitions that couldn't be read: what is wrong with it, or <paramref name="error"/> where that isn't known.</summary>
    internal static SetupCard ListCard(BayPartitionCheck? broken, string error)
    {
        if (broken is null)
        {
            return new SetupCard("Loadout couldn't read the hard disk's list of games", Text(Ended(error), "Connect again to try once more."), [ConnectAgain]);
        }

        var news = ListDamaged(broken);
        return new SetupCard(news.Headline, news.Detail, IsRepairable(broken) ? [RepairLink] : []);
    }

    /// <summary>A place that isn't among the places any more: a partition somebody removed.</summary>
    internal static SetupCard PlaceGoneCard(Place place) => new(Capital(place.InWords) + " isn't on the PS2 any more", "Select another place.", []);

    // --- The folder shown ---

    internal const string FolderIsEmpty = "This folder is empty.";

    /// <summary>Instead of a drop, which Windows never brings to a program that runs as administrator (W22).</summary>
    internal const string DropsNeedNoAdministrator = "Use Add from this PC: Windows doesn't let files be dropped into Loadout while it runs as administrator.";

    /// <summary>A folder that takes files; a read-only one says only that it is empty.</summary>
    internal static string EmptyFolder(bool administrator) =>
        FolderIsEmpty + " " + (administrator ? DropsNeedNoAdministrator : "Drop files from this PC here, or choose Add from this PC.");

    /// <summary>A folder with nothing but names its listing left out.</summary>
    internal const string NothingShown = "Nothing in this folder can be shown.";

    internal const string DidntFinish = "Didn't finish";

    internal const string UnfinishedCopy = "Unfinished copy";

    internal const string UnfinishedTip = "A copy that stopped part-way. Delete it to free its room.";

    /// <summary>A listing's size for a file that is no size (<see cref="BayBrowseEntry.Size"/>).</summary>
    internal const string FourGigabytes = "4 GB or more";

    internal const string OnlySmaller = "Loadout copies only files under 4 GB.";

    /// <summary>A sort's order: "A to Z", "largest first".</summary>
    internal static string Order(FolderSort sort) => sort.By switch
    {
        FileColumn.Size => sort.Descending ? "largest first" : "smallest first",
        FileColumn.Changed => sort.Descending ? "newest first" : "oldest first",
        _ => sort.Descending ? "Z to A" : "A to Z",
    };

    /// <summary>The tooltip of the column the list is sorted by: what choosing it again does.</summary>
    internal static string OtherOrder(FolderSort then) => "Choose it again for " + Order(then) + ".";

    /// <summary>A date and time in the list: "26 Nov 2026, 09:15", in this PC's time.</summary>
    internal static string Changed(DateTime utc) => Moment(new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)));

    /// <summary>The names a listing leaves out; <paramref name="stays"/> where they keep the folder from being deleted.</summary>
    internal static string NamesLeftOut(int count, bool stays) =>
        LeftOutItems(count) + (count == 1 ? " here doesn't show: Loadout can't use its name (it may end in a space) or its long path."
            : " here don't show: Loadout can't use their names (they may end in a space) or their long paths.")
            + (stays ? " So this folder can't be deleted here." : string.Empty);

    internal const string SaveNote = "This folder is a save. You can copy it to this PC here; to delete or restore it, use Memory cards.";

    internal const string OnlySavesNote = "Each folder here is a save. Memory cards shows them with their names and icons.";

    internal const string SomeSavesNote = "Saves show with their names and icons on Memory cards.";

    internal const string AppsNote = "Apps are installed and removed on the Apps page.";

    /// <summary>The footer's tooltip where Windows' own folders on the USB stick aren't listed, and nothing on the tab touches them.</summary>
    internal static string WindowsFolders(IReadOnlyList<string> names) =>
        "Not listed: " + string.Join(" and ", names) + ", which Windows keeps on the stick for itself.";

    internal const string OplTopNote = "OPL's own files. Games aren't here: they're on Installed Games.";

    internal const string CommonNote = "Settings of OPL and other programs. Change them with care.";

    /// <summary>The footer: "4 items", "3 of 12 selected · 4.2 MB", the size where no folder and no file of 4 GB or more is among them.</summary>
    internal static string Footer(int items, int selected, long? bytes) =>
        selected == 0 ? LeftOutItems(items) : Number(selected) + " of " + Number(items) + " selected" + (bytes is { } size ? " · " + FileSize.Text(size) : string.Empty);

    /// <summary>Backspace at a place's top folder.</summary>
    internal static string AtTheTop(Place place) => "This is the top folder of " + place.InWords + ".";

    /// <summary>A double-click or Enter on a file.</summary>
    internal static string CopyItFirst(string name) => "To open " + name + ", copy it to this PC first.";

    // --- The buttons ---

    internal const string SelectToCopy = "Select files or folders to copy to this PC.";
    internal const string SelectToRename = "Select one file or folder.";
    internal const string SelectToRestore = "Select one file to restore an earlier version of it.";
    internal const string SelectToDelete = "Select files or folders to delete.";
    internal const string NoEarlierVersion = "No earlier version of this file is kept.";
    internal const string LooksForVersions = "Loadout is still looking for earlier versions of it.";
    internal const string NothingAdded = "Files can't be added here.";

    internal const string CopyTip = "Copies what you select to this PC. It stays on the PS2 too.";
    internal const string AddTip = "Copies files or folders from this PC into this folder.";
    internal const string NewFolderTip = "Makes a folder here (Ctrl+Shift+N).";
    internal const string RenameTip = "Gives it another name (F2).";
    internal const string RestoreTip = "Brings back an earlier version of this file.";
    internal const string DeleteTip = "Deletes what you select from the PS2 (Del).";

    internal const string CopyPathTip = "Copies where this is on the PS2, as launchers' settings and wLaunchELF write it.";
    internal const string AddToMenuTip = "Adds this program to the menu on the Start-up menu tab. Nothing changes on the PS2 until you save there.";

    /// <summary>Copy PS2 path and Add to the start-up menu…, off for such a name (W23).</summary>
    internal const string NoLauncherPath = "This name has characters the PS2's launchers can't use.";

    /// <summary>Add to the start-up menu…, off in a save (W24).</summary>
    internal const string PartOfASave = "This file is part of a save.";

    /// <summary>The same before the Start-up menu tab has a menu.</summary>
    internal const string NoMenuYet = "Loadout hasn't read a start-up menu on this PS2 yet.";

    /// <summary>The news once a path is on the clipboard, and where Windows didn't take it.</summary>
    public static CardNews PathCopied(string path) => new(CardNewsKind.Ok, "Copied the PS2 path", path);

    public static CardNews PathNotCopied { get; } = new(CardNewsKind.Warn, "The PS2 path wasn't copied", "Another program is using the clipboard. Try again.");

    /// <summary>Show in Files on another tab, for a file that went since.</summary>
    internal static string NotThere(string name, Place place, string inner) => name + " isn't there any more. This is " + FolderIn(place, inner) + ".";

    // --- The Hard disk menu ---

    /// <summary>The menu button's tooltip.</summary>
    public const string HardDiskMenuTip = "Make or remove partitions";

    internal const string SelectToRemove = "Select a partition on the hard disk to remove it.";

    internal const string NoHardDisk = "Loadout found no hard disk in this PS2.";

    // --- Drops ---

    internal static string CopyTo(string folder) => "Copy to " + folder;

    /// <summary>The footer after a drop whose files the other program didn't give.</summary>
    public const string NothingDropped = "Nothing was copied: these files " + NotInAFolder;

    /// <summary>What files are that another program shows but no folder on this PC holds, as in a zip or on a phone.</summary>
    internal const string NotInAFolder = "aren't in a folder on this PC. Copy or extract them to one first.";

    internal static string CantCopyHere(string reason) => "Can't copy here: " + Ended(reason);

    /// <summary>Why nothing of a drag can be copied to any place; null where something of it can.</summary>
    internal static string? NotCopiedAtAll(PcDrag dragged) => (dragged & (PcDrag.Files | PcDrag.Folders)) != 0 ? null : dragged switch
    {
        PcDrag.Elsewhere => "these files " + NotInAFolder,
        PcDrag.Shortcuts => "these files are only shortcuts. Drop the files they open instead.",
        PcDrag.Drive => "this is a whole drive or network share. Open it, then drop the files or folders you want.",
        _ => "only files and folders can be copied to the PS2.",
    };

    /// <summary>A drag over the tab while a question of Loadout's stands over the window.</summary>
    internal const string AnswerFirst = "Answer the question that is open first.";

    internal const string NoStickThere = "no USB stick is in the PS2.";

    internal static string NoCardThere(int slot) => "no formatted PS2 memory card is in slot " + Number(slot + 1) + ".";

    internal static string OnlyRead(bool several) => "Loadout only reads " + (several ? "these partitions." : "this partition.");

    internal const string NotAPlaceForFiles = "drop files onto a partition, a memory card or the USB stick.";

    // --- What reading a folder comes to ---

    /// <summary>The news of a folder read from another place than asked for (F12) or from another stick (F8); null for neither.</summary>
    public static CardNews? FolderNews(FolderRead folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return folder.Swapped ? ReadFromAnother(folder.Place)
            : folder.Moved ? new CardNews(CardNewsKind.Warn, "That folder isn't on the PS2 any more", "Loadout opened the nearest folder that is.")
            : null;
    }

    private static CardNews ReadFromAnother(Place place) =>
        new(CardNewsKind.Warn, TheDevice(place) + " changed since Loadout read it", "Loadout read it again and changed nothing. Check the files and try again.");

    /// <summary>The news of the places when none of them could be read.</summary>
    public static CardNews PlacesNotRead(LoadoutBayException failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return CopyToPcEnd.StopOf(failure) switch
        {
            CopyStop.Lost => LostOf(failure),
            CopyStop.Busy => InstallsAGame,
            CopyStop.Waits => new(CardNewsKind.Warn, HasToWait, Ended(failure.Message)),
            _ => new(CardNewsKind.Error, "Loadout Bay couldn't read what's on the PS2", Ended(failure.Message)),
        };
    }

    private static CardNews ConnectionLost { get; } = new(CardNewsKind.Error, "The connection to Loadout Bay was lost", "Connect again to see what's there.");

    // Loadout Bay took the connection and didn't answer: nothing was lost, and what to do is another thing.
    private static CardNews DoesntAnswer { get; } = new(CardNewsKind.Error, Loadout.Bay.BaySearch.DoesntAnswer, Loadout.Bay.BaySearch.OnButSilent);

    private static CardNews LostOf(LoadoutBayException failure) => failure.OnButSilent ? DoesntAnswer : ConnectionLost;

    /// <summary>The card in place of a folder or the places whose read found the connection lost, or got no answer.</summary>
    internal static bool IsConnectionLost(SetupCard card) => card.Headline == ConnectionLost.Headline || card.Headline == DoesntAnswer.Headline;

    private static CardNews InstallsAGame { get; } = new(CardNewsKind.Warn, "Loadout Bay is installing a game", "The PS2's files can be shown when it's done.");

    /// <summary>After Cancel while the places or a folder were read.</summary>
    internal static CardNews ReadCancelled { get; } = new(CardNewsKind.Warn, "Reading the PS2's files was cancelled", "Select a place, or Connect again, to read them.");

    /// <summary>Cancel's tooltip while only the Files tab reads.</summary>
    public const string CancelReadTip = "Stops reading the PS2's files.";

    /// <summary>The news of a folder that couldn't be read (F1, F8, F19, F20): <paramref name="inner"/> as <see cref="Place.PathOf"/> takes it.</summary>
    public static CardNews FolderNotRead(Place place, string inner, LoadoutBayException failure)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(failure);
        return CopyToPcEnd.StopOf(failure) switch
        {
            CopyStop.Lost => LostOf(failure),
            CopyStop.Gone when place.Kind != PlaceKind.Partition =>
                new(CardNewsKind.Error, Capital(place.InWords) + " isn't in the PS2 any more", "Put it back, then Connect again."),
            CopyStop.Swapped => new(CardNewsKind.Warn, TheDevice(place) + " changed while Loadout read it", "Nothing was changed. Connect again to see what's there."),
            CopyStop.Busy => InstallsAGame,
            CopyStop.Waits => new(CardNewsKind.Warn, HasToWait, Ended(failure.Message)),
            _ => new(CardNewsKind.Error, "Loadout Bay couldn't read what's in " + FolderName(place, inner), Ended(failure.Message)),
        };
    }

    /// <summary>The footer after Cancel while the folder shown was read again.</summary>
    internal const string RowsFromBefore = "This list may be from before: reading it again was cancelled. F5 reads it.";

    // --- The bar of finds ---

    internal const string LeaveIt = "Leave it";

    internal const string NotNow = "Not now";

    internal const string Ok = "OK";

    internal static string FindOf(int at, int of) => Number(at) + " of " + Number(of);

    /// <summary>The one line another page has for the finds that wait for an answer: the first by its name, and how many more.</summary>
    internal static CardNews FindsWait(string name, Place place, int more) => new(
        CardNewsKind.Warn, "A change to the PS2's files didn't finish", name + " " + At(place) + (more == 0 ? "." : ", and " + Number(more) + " more."));

    /// <summary>After "Leave it": where the version before is, or a delete's copies; nothing where there is none.</summary>
    internal static CardNews LeftAsItIs(FilesFind find, string name, Place place, string? folder)
    {
        var detail = find.Restore is not null ? folder is null ? string.Empty : "The copies of its files are on this PC, in " + Shown(folder) + "."
            : !find.RestoresVersion ? string.Empty
            : find.BakIsOld ? "Its earlier version " + (place.Slot is null ? "should be " : "is ") + name + ".bak, beside it."
            : folder is null ? string.Empty
            : "Its earlier version is on this PC, in " + Shown(folder) + ".";
        return new CardNews(CardNewsKind.Info, name + " is left as it is", detail);
    }

    /// <summary>After "Stop asking" and "It's checked…".</summary>
    internal static CardNews NotAskedAgain(string name) => new(CardNewsKind.Info, "Loadout doesn't ask about " + name + " any more", "Nothing was changed on the PS2.");

    internal static CardNews NamesFree(string name, string to) =>
        new(CardNewsKind.Info, "Loadout lets you change " + name + " and " + to + " again", "Nothing was changed on the PS2.");

    /// <summary>A find whose record couldn't be closed: the next Connect finds it again.</summary>
    internal static CardNews NotLeft(string reason) => new(CardNewsKind.Warn, "Loadout couldn't note that", Text(Ended(reason), "It asks again at the next Connect."));
}
