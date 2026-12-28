using System.Globalization;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;
using Loadout.Setup;

namespace Loadout.Cards;

/// <summary>
/// The tab's own texts: the design's states (the card list's items, the empty states), the card's heading, the toolbar,
/// the save list and SAVE DETAILS, with their tooltips.
/// </summary>
public static partial class CardTexts
{
    /// <summary>The card list's group of the PS2's memory cards.</summary>
    public const string OnThePs2 = "ON THE PS2";

    /// <summary>The tooltip of the group of OPL's game cards on the PS2.</summary>
    public const string OplCardsGroupTip = "The memory card OPL gives each game, on the PS2's hard disk.";

    /// <summary>The tooltip of a group of OPL's game cards on a drive.</summary>
    public const string OplDriveGroupTip = "The memory cards OPL and NHDDL give the games on this drive, plugged into this PC.";

    /// <summary>The card list's group of PCSX2's cards.</summary>
    public const string Pcsx2Group = "PCSX2'S CARDS";

    /// <summary>
    /// That group while PCSX2 runs, which says it once rather than on each card (M12):
    /// "PCSX2'S CARDS · PCSX2 IS RUNNING".
    /// </summary>
    public const string Pcsx2GroupRunning = Pcsx2Group + " · PCSX2 IS RUNNING";

    /// <summary>The detail of a card whose change didn't finish that only its record lists (C15-3, K1).</summary>
    public const string ChangeDidntFinish = "A change didn't finish";

    /// <summary>A card's save list while a job writes to it, never an invitation to copy there.</summary>
    public const string WritingToCard = "Loadout is writing to this card.";

    /// <summary>The card list's group of what is on this PC.</summary>
    public const string OnThisPc = "ON THIS PC";

    /// <summary>The one item of ON THE PS2 while not connected (M1).</summary>
    public const string ThePs2 = "The PS2";

    /// <summary>The PS2's item while not connected (P1, P2).</summary>
    public const string NotConnected = "Not connected";

    /// <summary>The PS2's item while a game installs on it and nothing of it is read yet, so never that it isn't connected.</summary>
    public const string InstallsAGame = "Installing a game";

    /// <summary>The same while the PS2 changes OPL's partition.</summary>
    public const string ChangesOpl = "Changing OPL's partition";

    /// <summary>The PS2's item when Loadout Bay couldn't be reached (P4).</summary>
    public const string CouldntBeReached = "Couldn't be reached";

    /// <summary>The PS2's item when Loadout Bay took the connection and didn't answer.</summary>
    public const string DoesntAnswer = "Doesn't answer";

    /// <summary>The PS2's item with a Loadout Bay too old for the tab (M3, P7).</summary>
    public const string NeedsNewerBay = "Needs a newer Loadout Bay";

    /// <summary>A slot's item with no card in it (M5, M14).</summary>
    public const string NoCard = "No card";

    /// <summary>A slot's item with a card that isn't formatted (M7).</summary>
    public const string NotFormatted = "Not formatted";

    /// <summary>A slot's item with a PlayStation card in it (M6).</summary>
    public const string PlayStationCard = "A PlayStation card";

    /// <summary>A card's item, or Backups on this PC's, when it can't be read (M8, M20).</summary>
    public const string CantBeRead = "Can't be read";

    /// <summary>A card's item while it is read, with the small Spinner at its right (M4).</summary>
    public const string Reading = "Reading…";

    /// <summary>The item of Backups on this PC, and the heading's link to it.</summary>
    public const string BackupsOnThisPc = "Backups on this PC";

    /// <summary>The news link after a delete of one save: Restore… of its newest backup.</summary>
    public const string PutItBackLink = "Put it back";

    /// <summary>
    /// The news link after a delete of several saves: each put back from the backup the delete made, after one question.
    /// </summary>
    public const string PutThemBackLink = "Put them back";

    /// <summary>The news link after a copy or a move, naming the card the saves went to: "Show memory card 2".</summary>
    public static string ShowCardLink(string card) => "Show " + card;

    /// <summary>The news link after a format: the whole-card backup made first.</summary>
    public const string OpenTheBackupLink = "Open the backup";

    /// <summary>The news link after a whole-card backup: File Explorer at its file.</summary>
    public const string ShowInFolderNewsLink = "Show in folder";

    /// <summary>The for-good delete's third button.</summary>
    public const string BackUpWholeFirst = "Back up the _whole card first";

    /// <summary>The splitter beside the card list, as a screen reader names it.</summary>
    public const string CardListSplitterName = "Card list width";

    /// <summary>The splitter's tooltip: dragged, or Left and Right with the keyboard on it.</summary>
    public const string CardListSplitterTip = "Drag, or press Left and Right, to make the card list wider or narrower.";

    /// <summary>
    /// The line in AppWarn under the heading of a PCSX2 card in one of its slots while PCSX2 runs (M12); a card in no slot is
    /// changed then and keeps its own line.
    /// </summary>
    public const string Pcsx2RunningLine = "PCSX2 is running, so Loadout only reads the cards in its slots. Save your game and close PCSX2 to change this one.";

    /// <summary>The tooltip of a multi-install card's heading line.</summary>
    public const string MultiInstallTip =
        "A FreeMcBoot multi-install: its files are shared between the copies for each PS2 model, so Loadout never changes FreeMcBoot's folders on this card. Saves can be added and deleted as on any card.";

    /// <summary>The tooltip of "Back up the whole card", in the heading and the right-click menu.</summary>
    public const string BackUpWholeCardTip = "Copies the whole card to this PC as one .ps2 file, which PCSX2 can also use as a memory card.";

    /// <summary>The same for a card file Loadout can't read as a card, which is kept as it is.</summary>
    public const string BackUpRawFileTip = "Copies the card's file to this PC as it is.";

    /// <summary>The tooltip of the right-click menu's "Format…".</summary>
    public const string FormatTip = "Erases the card and makes it an empty PS2 memory card, after backing up the whole card to this PC.";

    /// <summary>The tooltip of "Open the folder" and "Show in folder".</summary>
    public const string OpenFolderTip = "Opens it in File Explorer.";

    /// <summary>The right-click menu's Back up the whole card, on any card.</summary>
    public const string BackUpWholeCardItem = "_Back up the whole card";

    /// <summary>The right-click menu's Format…, on any card; also the button of a card that isn't formatted (M7).</summary>
    public const string FormatItem = "_Format…";

    /// <summary>The right-click menu's Eject, on a drive's card.</summary>
    public const string EjectItem = "_Eject";

    /// <summary>The right-click menu's Show in folder, on a whole-card backup and a card that is a file or folder on this PC.</summary>
    public const string ShowInFolderItem = "_Show in folder";

    /// <summary>The menu item that shows a save's folder, or OPL's game card, on PS2 Setup's Files tab.</summary>
    public const string ShowInFilesItem = "_Show in Files";

    /// <summary>Its tooltip.</summary>
    public const string ShowInFilesTip = "Opens the Files tab where this is on the PS2.";

    /// <summary>Where nothing else on the row shows that it has that item: a line of its tooltip, and of its name for a screen reader.</summary>
    public const string ShowInFilesHint = "Right-click: Show in Files";

    /// <summary>The right-click menu's Delete this backup…, on a whole-card backup.</summary>
    public const string DeleteThisBackupItem = "_Delete this backup…";

    /// <summary>The heading's Back up the whole card, its access key clear of the toolbar's Back up.</summary>
    public const string BackUpWholeCardLink = "Back up the _whole card";

    /// <summary>The heading's Eject, on a drive's card.</summary>
    public const string EjectLink = "_Eject";

    /// <summary>The heading's Open the folder, on Backups on this PC.</summary>
    public const string OpenFolderLink = "_Open the folder";

    /// <summary>The heading's Show in folder, on a whole-card backup.</summary>
    public const string ShowInFolderLink = "_Show in folder";

    /// <summary>The heading's Delete this backup…, on a whole-card backup.</summary>
    public const string DeleteThisBackupLink = "_Delete this backup…";

    /// <summary>The toolbar's Back up.</summary>
    public const string BackUpButton = "_Back up";

    /// <summary>The toolbar's Copy to…, its access key clear of the page's Connect and of the tab's other keys.</summary>
    public const string CopyToButton = "Co_py to…";

    /// <summary>The toolbar's Restore….</summary>
    public const string RestoreButton = "_Restore…";

    /// <summary>The toolbar's Delete….</summary>
    public const string DeleteButton = "_Delete…";

    /// <summary>The toolbar's Add from a file….</summary>
    public const string AddButton = "_Add from a file…";

    /// <summary>The toolbar's Delete backups…, on Backups on this PC.</summary>
    public const string DeleteBackupsButton = "Delete _backups…";

    /// <summary>G7: Delete backups…'s tooltip.</summary>
    public const string DeleteBackupsTip = "Deletes every backup of the selected saves from this PC, for good. The saves on their cards stay as they are.";

    /// <summary>Back up's tooltip.</summary>
    public const string BackUpTip = "Copies the selected saves to this PC now. A save that hasn't changed since its last backup isn't copied again.";

    /// <summary>Copy to…'s tooltip.</summary>
    public const string CopyToTip =
        "Copies the selected saves to another card: a memory card in the PS2, an OPL game card or a PCSX2 card. To move them, tick its box that deletes them once copied.";

    /// <summary>Restore…'s tooltip.</summary>
    public const string RestoreTip = "Puts an earlier backup of the save back on the card it came from.";

    /// <summary>Why Restore… is off with several saves selected.</summary>
    public const string RestoreOneSave = "Select one save to choose which backup goes back.";

    /// <summary>Why Restore… is off when no backup of the save differs from it.</summary>
    public const string RestoreNoneDiffers = "No backup of this save differs from the one on the card.";

    /// <summary>
    /// Why Restore… is off for a save with no backup from its card: SAVE DETAILS' own words, true
    /// also for one backed up from another card, as after a move.
    /// </summary>
    public const string RestoreNoBackup = "No backup from this card yet.";

    /// <summary>
    /// Why Restore… is off when the only backup that differs from the save on the card is of a save known to be incomplete,
    /// which never goes back; of several such, "The other backups may be
    /// incomplete, so Loadout doesn't offer them.".
    /// </summary>
    public static string RestoreOnlyIncomplete(int count) => count == 1
        ? "The only other backup may be incomplete, so Loadout doesn't offer it."
        : "The other backups may be incomplete, so Loadout doesn't offer them.";

    /// <summary>Why Restore… is off for a backup whose card Loadout doesn't know.</summary>
    public const string RestoreSourceUnknown = "Loadout doesn't know which card this came from: use Copy to…";

    /// <summary>Delete…'s tooltip.</summary>
    public const string DeleteTip = "Deletes the selected saves from this card, after backing up those it can to this PC.";

    /// <summary>The save list's right-click menu's Export…, which has no button.</summary>
    public const string ExportItem = "_Export…";

    /// <summary>Export…'s tooltip.</summary>
    public const string ExportTip =
        "Saves each selected save as a .psu file where you choose, to keep or to share. It isn't a backup: Backups on this PC doesn't list it.";

    /// <summary>The save list's right-click menu's Keep a backup….</summary>
    public const string KeepItem = "_Keep a backup…";

    /// <summary>Keep a backup…'s tooltip.</summary>
    public const string KeepTip = "Chooses a backup of this save that Loadout never deletes by itself, or lets one go again.";

    /// <summary>Add from a file…'s tooltip, with .psv.</summary>
    public const string AddTip =
        "Puts PS2 saves from this PC on this card: .psu, .max, .cbs, .sps, .xps or .psv files, as save sites share them. Dropping the files on the list does the same.";

    /// <summary>The tooltip of the command bar's Cancel while a card job can be stopped.</summary>
    public const string CancelTip = "Stops after removing the save being copied; the saves before it are done.";

    /// <summary>
    /// Why the tab's actions that change a card or back up are off while PS2 Setup runs something: a card job (M22), a read,
    /// a save.
    /// </summary>
    public const string WaitForPage = "Wait until what PS2 Setup is doing now is done.";

    /// <summary>C17-4: the way out on OPL's card or a drive's card only read for a change that didn't finish.</summary>
    public const string UseAsItIsLink = "_Use the card as it is…";

    /// <summary>Its tooltip.</summary>
    public const string UseAsItIsTip =
        "A change to this card didn't finish, and Loadout can't undo it: it only reads the card until you choose to use it as it is.";

    /// <summary>C17-4: the way out on a memory card whose change that didn't finish waits at each Connect, which the line under its toolbar names (<see cref="ChangesWait"/>).</summary>
    public const string LeaveAsItIsLink = "_Leave it as it is…";

    /// <summary>Its tooltip.</summary>
    public const string LeaveAsItIsTip =
        "A change to a save on this card didn't finish, and Loadout can't tell what it left: it checks it at each Connect until you leave it as it is.";

    /// <summary>
    /// The line under a memory card's toolbar, in AppWarn, while changes to it that didn't finish wait: which one "Leave it as it is…" is
    /// of: "A change to Loadout test 44 didn't finish, so it may be incomplete."; of several, "Changes to … and
    /// … didn't finish, so they may be incomplete."; a format's, in its question's words.
    /// </summary>
    public static string ChangesWait(IReadOnlyList<string> titles, bool format)
    {
        ArgumentNullException.ThrowIfNull(titles);
        return format ? "Formatting this card didn't finish, and Loadout can't tell what it left."
            : titles.Count == 1 ? "A change to " + titles[0] + " didn't finish, so it may be incomplete."
            : "Changes to " + Join(titles) + " didn't finish, so they may be incomplete.";
    }

    /// <summary>The Apps page's status when it would use Loadout Bay while a card job runs.</summary>
    public static (string Headline, string Detail) CardJobBusy { get; } = ("Loadout Bay is busy", "PS2 Setup is copying saves. Try again when it's done.");

    /// <summary>The tooltip of the rail's line of a card job.</summary>
    public const string RailTip = "Go to PS2 Setup";

    /// <summary>The tooltip of a locked row's lock.</summary>
    public const string LockedTip = "Locked: the PS2 may not start without it.";

    /// <summary>The heading of the locked rows' group, at the end of the save list.</summary>
    public const string LockedGroup = "LOCKED";

    /// <summary>The tooltip of the locked rows' heading.</summary>
    public const string LockedGroupTip =
        "The PS2 starts with these or keeps its own data in them, so Loadout never changes, moves or deletes them. They're copied to this PC with the card.";

    /// <summary>Line 2, in AppWarn, of a folder with no <c>icon.sys</c>, which a program may still use.</summary>
    public const string CorruptedData = "The PS2's browser shows it as Corrupted Data; a program may still use it";

    /// <summary>
    /// Line 2, in AppWarn, of a save Loadout knows may be incomplete (<see cref="SaveRow.Incomplete"/>), in place of
    /// <see cref="CorruptedData"/>.
    /// </summary>
    public const string MayBeIncompleteLine = "May be incomplete: a change to it didn't finish";

    /// <summary>The empty list of Backups on this PC (M23).</summary>
    public const string NoBackups = "No save backups yet. Back up copies saves here.";

    /// <summary>The filter box of the save list, its placeholder and its name for a screen reader.</summary>
    public const string FindSave = "Find a save";

    /// <summary>The filter box's tooltip.</summary>
    public const string FindSaveTip = "Shows only the saves whose title, folder name or disc ID holds what you type. Ctrl+F comes here; Esc clears it.";

    /// <summary>The link beside <see cref="NoSaveMatches"/>, which clears the filter box, as a screen reader names it.</summary>
    public const string ShowAllName = "Show all";

    /// <summary>
    /// That link, with its access key L, clear of a whole-card backup's "_Show in folder" beside it.
    /// </summary>
    public const string ShowAllLink = "S_how all";

    /// <summary>The link's tooltip.</summary>
    public const string ShowAllTip = "Clears Find a save and shows every save.";

    /// <summary>The save list's right-click menu's Columns, with the header's check items, for the keyboard.</summary>
    public const string ColumnsItem = "_Columns";

    /// <summary>
    /// The save list's text when the filter box hides every save: "No save here matches "kh2"."; on Backups on this PC, whose
    /// rows don't hold what the whole-card backups do, "Saves in whole-card backups aren't listed here." after it while there
    /// are any (<paramref name="wholeCards"/>).
    /// </summary>
    public static string NoSaveMatches(string filter, CardItemKind kind = CardItemKind.MemoryCard, int wholeCards = 0)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return "No save here matches \"" + filter.Trim() + "\"."
            + (kind == CardItemKind.Backups && wholeCards > 0 ? " Saves in whole-card backups aren't listed here." : string.Empty);
    }

    /// <summary>SAVE DETAILS' heading.</summary>
    public const string DetailsHeading = "SAVE DETAILS";

    /// <summary>SAVE DETAILS' Restore…, shown when a backup differs from the save on the card.</summary>
    public const string RestoreLink = "Restore…";

    /// <summary>SAVE DETAILS' button that opens the Files tab at the save's folder.</summary>
    public const string ShowInFiles = "Show in Files";

    /// <summary>SAVE DETAILS' muted line with several saves selected.</summary>
    public const string DetailsSeveralWork = "Back up, Copy to… and Delete… work on all of them.";

    /// <summary>SAVE DETAILS with no save selected.</summary>
    public const string DetailsNone = "Select a save to see it here.";

    /// <summary>SAVE DETAILS' Show the backups, with its access key clear of the toolbar's.</summary>
    public const string ShowTheBackupsButton = "Show _the backups";

    /// <summary>The tooltip of SAVE DETAILS' Show the backups.</summary>
    public const string ShowTheBackupsTip = "Opens File Explorer at this save's backups, the newest selected.";

    /// <summary>SAVE DETAILS' line with several saves of Backups on this PC selected.</summary>
    public const string DetailsSeveralWorkBackups = "Copy to… and Delete backups… work on all of them.";

    /// <summary>SAVE DETAILS' line with several saves of a whole-card backup selected.</summary>
    public const string DetailsSeveralWorkWhole = "Copy to… works on all of them.";

    /// <summary>The save list's name for a screen reader on Backups on this PC.</summary>
    public const string SavesBackedUp = "Saves backed up on this PC";

    /// <summary>SAVE DETAILS' name for a screen reader.</summary>
    public const string DetailsName = "Save details";

    /// <summary>SAVE DETAILS' line with several saves of a card selected, a locked one among them.</summary>
    public const string DetailsSeveralLocked = "Back up works on all of them. Copy to… and Delete… work once the locked ones are left out.";

    /// <summary>SAVE DETAILS' line with several saves of a whole-card backup selected, a locked one among them.</summary>
    public const string DetailsSeveralLockedWhole = "Copy to… works once the locked ones are left out.";

    /// <summary>SAVE DETAILS' line with several saves of Backups on this PC selected, a locked one among them.</summary>
    public const string DetailsSeveralLockedBackups = "Delete backups… works on all of them. Copy to… works once the locked ones are left out.";

    /// <summary>A lock's name for a screen reader.</summary>
    public const string LockedName = "Locked";

    /// <summary>
    /// Line 2, in AppWarn, of a save with a folder inside, which is listed but never copied: the way out, not the fault.
    /// </summary>
    public const string HoldsFolderLine = "Only a whole-card backup can keep it";

    /// <summary>The save list of a whole-card backup that holds no save.</summary>
    public const string NoSavesInBackup = "No saves in this backup.";

    /// <summary>
    /// The save list of a card whose check fails and that lists no save (<see cref="CardRead.Unlisted"/>): the one place its page says so,
    /// with what can be done: "Loadout can't list the saves on this card: its files don't add up. You can back up the whole card, or
    /// delete it.", the last only where Delete this card… is (<paramref name="canDelete"/>).
    /// </summary>
    public static string CantListCard(bool canDelete) =>
        "Loadout can't list the saves on this card: its files don't add up. You can back up the whole card" + (canDelete ? ", or delete it." : ".");

    /// <summary>The same of such a card's whole-card backup.</summary>
    public const string CantListBackup = "Loadout can't list the saves in this backup: its files don't add up.";

    /// <summary>
    /// C16-5: the save list of OPL's card on the PS2's hard disk that only the record of a change that didn't finish lists, its
    /// file gone from OPL's folder.
    /// </summary>
    public const string MissingCardSaves =
        "A change to this card didn't finish, and its file is gone from the PS2's hard disk. Connect again: Loadout puts it back from its backup under WHOLE-CARD BACKUPS.";

    /// <summary>M1's Connect, the frame's: the command bar's Connect has the access key.</summary>
    public const string ConnectButton = "Connect";

    /// <summary>M1's Connect's tooltip, the frame's.</summary>
    public const string ConnectTip = "Reads the PS2's setup from Loadout Bay at the address in Settings. Without one, it looks for the PS2 on your network.";

    /// <summary>M1's Find the PS2, as a screen reader names it (its label is the page's, which says when it looks).</summary>
    public const string FindBayButton = Loadout.Bay.BaySearch.Button;

    /// <summary>M3's Update Loadout Bay, as M3's card and a screen reader name it.</summary>
    public const string UpdateBayName = "Update Loadout Bay";

    /// <summary>M3's Update Loadout Bay, with its access key.</summary>
    public const string UpdateBayButton = "_" + UpdateBayName;

    /// <summary>M3's Update Loadout Bay's tooltip, the frame's.</summary>
    public const string UpdateBayTip = "Connects as Installed Games does, which offers this Loadout's Loadout Bay, then reads the PS2's setup.";

    /// <summary>M20's Settings, as M20's card and a screen reader name it.</summary>
    public const string SettingsName = "Settings";

    /// <summary>M20's Settings, with its access key.</summary>
    public const string SettingsButton = "_" + SettingsName;

    /// <summary>The save list's name for a screen reader: "Saves on memory card 1".</summary>
    public static string SavesOn(string card) => "Saves on " + card;

    /// <summary>The save list's name for a screen reader on a whole-card backup: "Saves in Memory card 1, 27 Nov 2026".</summary>
    public static string SavesIn(string backup) => "Saves in " + backup;

    /// <summary>
    /// A whole-card backup that doesn't read as a card, under its heading: "Loadout can't read this backup", with why.
    /// </summary>
    public static SetupCard CantReadBackupCard(string message) =>
        new("Loadout can't read this backup", Bare(message) + ". Its saves can't be listed or copied from it.", []);

    /// <summary>
    /// A whole-card backup that is the raw file of a card Loadout didn't know: "Loadout can't list the
    /// saves in this backup" / "It's a copy of the card's file as it was.", with Show in folder; never that PCSX2 can open it.
    /// </summary>
    public static SetupCard RawBackupCard { get; } = new("Loadout can't list the saves in this backup", "It's a copy of the card's file as it was.", ["Show in folder"]);

    /// <summary>A cover's name for a screen reader: "Cover of KINGDOM HEARTS II".</summary>
    public static string CoverOf(string name) => "Cover of " + name;

    /// <summary>A save's icon's name for a screen reader: "Icon of KINGDOM HEARTS II".</summary>
    public static string IconOf(string name) => "Icon of " + name;

    /// <summary>
    /// Why Copy to… and Restore… are off on Backups on this PC with a locked part selected, which goes on no card: "Free
    /// McBoot stays on this PC: Loadout never puts files that start the PS2 on a card. Leave it out of the selection.".
    /// </summary>
    public static string LockedBackupSelected(string title, string leftOut) =>
        title + " stays on this PC: " + Bare(LeftOutReason(leftOut)) + ". Leave it out of the selection.";

    /// <summary>The heading of OPL's game cards on the PS2: "OPL'S GAME CARDS · 14".</summary>
    public static string OplCardsGroup(int count) => "OPL'S GAME CARDS · " + Count(count);

    /// <summary>The heading of OPL's game cards on a drive, by its letter and name: "OPL'S GAME CARDS ON X: (USBSTICK)".</summary>
    public static string OplDriveGroup(string letter, string label) => ("OPL's game cards on " + letter + " (" + label + ")").ToUpperInvariant();

    /// <summary>A memory card's free room in the list: "3,412 KB free", "Full" at 0 (both in AppWarn by <see cref="FreeWarns"/>).</summary>
    public static string MemoryCardFree(int freeKb) => freeKb <= 0 ? "Full" : Free(freeKb);

    /// <summary>True when a card's free room shows in AppWarn: below 100 KB.</summary>
    public static bool FreeWarns(int freeKb) => freeKb < 100;

    /// <summary>A card's detail when Loadout only reads it (M11 before the gate, M24): "3,412 KB free · only read".</summary>
    public static string OnlyRead(string detail) => detail + " · " + OnlyReadWhy;

    /// <summary>
    /// An OPL game card's detail, its state alone: "7,910 KB free"; without its free room, "Can't be read" (M9); its file is
    /// the row's tooltip (<see cref="OplCardTip"/>).
    /// </summary>
    public static string OplItem(int? freeKb) => freeKb is { } kb ? Free(kb) : CantBeRead;

    /// <summary>An OPL game card's detail before its contents are read: "8 MB".</summary>
    public static string OplItemUnread(int sizeMb) => Count(sizeMb) + " MB";

    /// <summary>
    /// The detail of an OPL game card of the hard disk no installed game uses, what is on it first: "3 saves · no game uses it",
    /// "Empty · no game uses it", "8 MB · no game uses it" before its contents are read, "Can't be read · no game uses it".
    /// </summary>
    public static string OplUnused(string holds) => holds + " · no game uses it";

    /// <summary>What such a card without saves holds: nothing at all, "Empty", or only files beside the saves, "No saves".</summary>
    public static string OplHoldsNone(bool files) => files ? "No saves" : "Empty";

    /// <summary>
    /// The line of such a card's tooltip, against deleting it in haste: "No installed game uses this card.", with "Install the
    /// game again with a memory card, and it finds these saves." only of one with saves whose name that install gives it; or
    /// "Bionicle is installed, but OPL isn't set to use this card.", with "Give memory cards… on Installed Games gives it back."
    /// only where it would (<see cref="CardUse.CanBeGivenBack"/>).
    /// </summary>
    public static string OplUnusedTip(CardUse use, bool holdsSaves)
    {
        ArgumentNullException.ThrowIfNull(use);
        return use.Installed is { } game
            ? game + " is installed, but OPL isn't set to use this card." + (use.CanBeGivenBack ? " Give memory cards… on Installed Games gives it back." : string.Empty)
            : "No installed game uses this card." + (use.FoundByAnInstall && holdsSaves ? " Install the game again with a memory card, and it finds these saves." : string.Empty);
    }

    /// <summary>
    /// A PCSX2 card's place in the card list, short, from its <see cref="Pcsx2Card.SlotText"/> (its heading keeps the whole
    /// place, <see cref="Pcsx2Place"/>): "Slot 1", "Multitap 1, slot 2", "Folder · slot 2", "Folder", and nothing for a card
    /// file not in a slot.
    /// </summary>
    public static string Pcsx2ListPlace(string slotText)
    {
        ArgumentNullException.ThrowIfNull(slotText);
        var (folder, slot) = SlotOf(slotText);
        return folder ? (slot.Length == 0 ? "Folder" : "Folder · " + slot) : Sentence(slot);
    }

    /// <summary>
    /// A PCSX2 card's slot alone, after a state in the list: "slot 1", "multitap 1, slot 2", and nothing for a card not in a
    /// slot: "Not formatted · slot 2".
    /// </summary>
    public static string Pcsx2ListSlot(string slotText)
    {
        ArgumentNullException.ThrowIfNull(slotText);
        return SlotOf(slotText).Slot;
    }

    /// <summary>A list item's detail, its parts joined with " · ", the empty ones left out, the first capitalised: "Not formatted · slot 2".</summary>
    public static string ListDetail(params string?[] parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        return Sentence(string.Join(" · ", parts.Where(part => !string.IsNullOrEmpty(part))));
    }

    // A PCSX2 card's slot words as the list says them, lower case, nothing for none, and whether it is a folder card.
    private static (bool Folder, string Slot) SlotOf(string slotText)
    {
        const string FolderCard = "Folder card · ";
        var folder = slotText.StartsWith(FolderCard, StringComparison.Ordinal);
        var slot = folder ? slotText[FolderCard.Length..] : slotText;
        slot = slot.Length == 0 ? slot : char.ToLowerInvariant(slot[0]) + slot[1..];
        return (folder, slot.StartsWith("not ", StringComparison.Ordinal) ? string.Empty : slot);
    }

    /// <summary>G1: a PCSX2 card's detail, after its slot, for a read PCSX2 was writing as Loadout read it.</summary>
    public const string CantBeReadNow = "can't be read right now";

    /// <summary>
    /// The detail of Backups on this PC: "34 saves", or "None yet" (M23), counting the whole-card backups too: "1 whole card",
    /// "16 saves · 2 whole cards".
    /// </summary>
    public static string BackupsItem(int saves, int wholeCards = 0) =>
        saves == 0 && wholeCards == 0 ? "None yet"
        : saves == 0 ? WholeCards(wholeCards)
        : wholeCards == 0 ? Saves(saves)
        : Saves(saves) + " · " + WholeCards(wholeCards);

    /// <summary>
    /// The folding group of the whole-card backups, after ON THIS PC, folded until it is opened: "WHOLE-CARD BACKUPS · 2".
    /// </summary>
    public static string WholeCardsGroup(int count) => "WHOLE-CARD BACKUPS · " + Count(count);

    // "1 whole card", "2 whole cards".
    private static string WholeCards(int count) => Count(count) + (count == 1 ? " whole card" : " whole cards");

    /// <summary>A whole-card backup's item and heading: the card's name and the backup's day, "Memory card 1, 27 Nov 2026".</summary>
    public static string WholeCardItem(string cardName, DateTimeOffset made) => cardName + ", " + Day(made);

    /// <summary>A whole-card backup as the news names it, with its time: "Memory card 2, 11 Dec 2026, 15:24" (G11).</summary>
    public static string WholeCardItemAt(string cardName, DateTimeOffset made) => cardName + ", " + When(made);

    /// <summary>
    /// What a whole-card backup's item has after its card's name, which the list never cuts: ", 11 Dec 2026"; where another of that card
    /// shares the day, with the time, ", 11 Dec, 15:24", or the minute, ", 11 Dec, 15:24:07"; the year stays (<paramref name="year"/>)
    /// where the card has backups of several.
    /// </summary>
    public static string WholeCardEnding(DateTimeOffset made, bool time, bool toTheSecond, bool year) =>
        ", " + made.ToLocalTime().ToString("d MMM" + (year ? " yyyy" : string.Empty) + (toTheSecond ? ", HH:mm:ss" : time ? ", HH:mm" : string.Empty), CultureInfo.InvariantCulture);

    /// <summary>G11: the item of the second and later made in the same second: "Memory card 2, 11 Dec, 15:24:07 (2)".</summary>
    public static string WholeCardItemCounted(string item, int count) => item + " (" + count.ToString(CultureInfo.InvariantCulture) + ")";

    /// <summary>
    /// A whole-card backup's detail: "Whole card · 12 saves"; "Whole card" for a raw file, whose saves can't be listed (null); "Whole card · Living room · 12
    /// saves" where Loadout knows several PS2s and the card is of one (<paramref name="ps2"/>).
    /// </summary>
    public static string WholeCardItemDetail(int? saves, string? ps2 = null) => "Whole card" + (ps2 is null ? string.Empty : " · " + ps2) + (saves is { } count ? " · " + Saves(count) : string.Empty);

    /// <summary>M1, M2: "Connect to see the PS2's memory cards", with what the tab is for and what it shows without the PS2; the status alone says what to do.</summary>
    public static SetupCard NotConnectedCard() => new(
        "Connect to see the PS2's memory cards",
        "Your saves and memory cards. OPL's game cards on a USB stick or SD card, and PCSX2's cards, show here without the PS2.",
        [ConnectButton, FindBayButton]);

    /// <summary>M3: "Update Loadout Bay to see the PS2's memory cards", with the version Loadout sends.</summary>
    public static SetupCard TooOldCard(string ourVersion) => new(
        "Update Loadout Bay to see the PS2's memory cards",
        "Loadout sends Loadout Bay " + ourVersion + " to the PS2, then reads its cards.",
        [UpdateBayName]);

    /// <summary>M4: Busy "Reading memory card 1" / "12 of 18 saves", the count once it is known, never "0 of 0".</summary>
    public static CardNews ReadingCard(string card, int done, int of) => new(CardNewsKind.Busy, "Reading " + card, of > 0 ? Of(done, of) + " saves" : string.Empty);

    /// <summary>
    /// The busy line from a click on Put them back (or Put it back) until its card is read, which takes some seconds on a console:
    /// "Reading memory card 1" / "Loadout asks about the saves once it has read the card." ("the save" for one).
    /// </summary>
    public static CardNews ReadingToPutBack(string card, int saves) =>
        ReadingCard(card, 0, 0) with { Detail = "Loadout asks about the " + (saves == 1 ? "save" : "saves") + " once it has read the card." };

    /// <summary>
    /// The busy line of a job on a memory card pressed while the tab reads the PS2's cards again after the last job:
    /// "Reading the PS2's memory cards" / "Loadout goes on once it has read them again.".
    /// </summary>
    public static CardNews ReadingBeforeJob { get; } = new(CardNewsKind.Busy, "Reading the PS2's memory cards", "Loadout goes on once it has read them again.");

    /// <summary>M5: "No memory card in slot 2", with OPL's MX4SIO setting on adding that such an adapter isn't a memory card.</summary>
    public static SetupCard NoCardIn(int slot, bool mx4sio) => new(
        "No memory card in slot " + Number(slot),
        "Put one in and choose Connect again." + (mx4sio ? " An SD card adapter (MX4SIO) there isn't a memory card." : string.Empty),
        []);

    /// <summary>M6: "A PlayStation memory card is in slot 2".</summary>
    public static SetupCard PlayStationCardIn(int slot) => new("A PlayStation memory card is in slot " + Number(slot), "Loadout reads PS2 memory cards only.", []);

    /// <summary>M7: "Memory card 2 isn't formatted", with Format….</summary>
    public static SetupCard NotFormattedCard(int slot) => new("Memory card " + Number(slot) + " isn't formatted", "Format it to keep PS2 saves on it.", ["Format…"]);

    /// <summary>M7 for PCSX2's folder card, by its sentence name: "PCSX2's Mcd002 isn't formatted", with Format….</summary>
    public static SetupCard NotFormattedCard(string card) => new(Sentence(card) + " isn't formatted", "Format it to keep PS2 saves on it.", ["Format…"]);

    /// <summary>M8: "Loadout can't read memory card 2", with the reason.</summary>
    public static SetupCard CantReadCard(int slot, string message) => new(
        "Loadout can't read memory card " + Number(slot),
        Bare(message) + ". Take it out, put it back and choose Connect again.",
        []);

    /// <summary>M9: "Loadout can't read this card", naming its file, with Back up the whole card.</summary>
    public static SetupCard CantReadImage(string fileName) => new(
        "Loadout can't read this card",
        fileName + " isn't a memory card Loadout knows, so it changes nothing in it.",
        ["Back up the whole card"]);

    /// <summary>
    /// G1: PCSX2's card file read as PCSX2 was writing it (<see cref="CardRead.ForNow"/>): "Loadout can't read this card right
    /// now", with "Read it again", which reads the cards as F5 does.
    /// </summary>
    public static SetupCard CantReadNowCard { get; } = new(
        "Loadout can't read this card right now",
        "PCSX2 was saving to this card as Loadout read it.",
        [ReadAgainName]);

    /// <summary>The button of <see cref="CantReadNowCard"/>, as a screen reader names it.</summary>
    public const string ReadAgainName = "Read it again";

    /// <summary>That button, with its access key.</summary>
    public const string ReadAgainButton = "_" + ReadAgainName;

    /// <summary>That button's tooltip.</summary>
    public const string ReadAgainTip = "Reads the cards again, as F5 does.";

    /// <summary>
    /// PCSX2's folder card in its slot, which PCSX2 holds while it runs (<see cref="CardRead.InUse"/>): "PCSX2 is
    /// using this card while it runs" / "Close PCSX2 to see its saves.", with no button.
    /// </summary>
    public static SetupCard Pcsx2UsingCardCard { get; } = new("PCSX2 is using this card while it runs", "Save your game and close PCSX2 to see its saves.", []);

    /// <summary>
    /// The list's detail for PCSX2's folder card PCSX2 holds while it runs, after its slot: "Folder card · slot 2
    /// · PCSX2 is using it".
    /// </summary>
    public const string Pcsx2UsingIt = "PCSX2 is using it";

    /// <summary>M20: "Loadout can't open the saves backups folder", with the reason and Settings.</summary>
    public static SetupCard NoSavesFolderCard(string message) => new("Loadout can't open the saves backups folder", Bare(message) + ". Choose another in Settings.", [SettingsName]);

    /// <summary>A card's heading: its name in capitals, "MEMORY CARD 1", "MEMORY CARD 1, 27 NOV 2026".</summary>
    public static string Heading(string name) => name.ToUpperInvariant();

    /// <summary>
    /// The muted line under a card's heading: what the card is (<paramref name="lead"/>, none for a plain memory card), its
    /// saves, and its free room, "of 8,000 KB" when its size is known: "12 saves · 3,412 KB free of 8,000 KB". No saves leaves
    /// the count to the list's empty text.
    /// </summary>
    public static string HeadingLine(string? lead, int saves, int? freeKb, int? totalKb)
    {
        var free = freeKb is { } kb ? Free(kb) + (totalKb is { } total ? " of " + Kb(total) : string.Empty) : null;
        return string.Join(" · ", new[] { lead, saves > 0 ? Saves(saves) : null, free }.Where(part => !string.IsNullOrEmpty(part)));
    }

    /// <summary>
    /// The same of a card that lists no save as its files don't add up (<see cref="CardRead.Unlisted"/>): its size, "OPL's card on the
    /// PS2's hard disk · 8 MB", and no free room, which can't be told.
    /// </summary>
    public static string HeadingLineUnlisted(string? lead, int? sizeMb) =>
        string.Join(" · ", new[] { lead, sizeMb is { } mb ? Count(mb) + " MB" : null }.Where(part => !string.IsNullOrEmpty(part)));

    /// <summary>A line as it is shown, so a narrow one never wraps a unit onto a line of its own (<see cref="UserFacingText.KeepUnitsWhole"/>).</summary>
    public static string Unbroken(string line) => UserFacingText.KeepUnitsWhole(line);

    /// <summary>A memory card's heading line's start with a launcher on it: "FreeMcBoot starts the PS2 from this card".</summary>
    public static string LauncherLead(string launcher) => launcher + " starts the PS2 from this card";

    /// <summary>A multi-install card's heading line's start; until the PCSX2 check passes, <paramref name="onlyRead"/>.</summary>
    public static string MultiInstallLead(bool onlyRead) =>
        onlyRead ? "A FreeMcBoot multi-install, for several PS2 models, so Loadout only reads this card" : "FreeMcBoot starts the PS2 from this card, set up for several PS2 models";

    /// <summary>
    /// An OPL game card's heading line's start: "OPL's card on the PS2's hard disk" (or "on USBSTICK (X:)"); the card is named
    /// by its game, its file only in the heading's tooltip (<see cref="OplCardTip"/>).
    /// </summary>
    public static string OplLead(string? drive) => "OPL's card on " + (drive ?? "the PS2's hard disk");

    /// <summary>
    /// The tooltip of OPL's game card's heading: its file, "SLUS_210.05_0.bin", and under it the games that share it when
    /// several do (<paramref name="sharedTip"/>), or that no game uses it (<see cref="OplUnusedTip"/>).
    /// </summary>
    public static string OplCardTip(string cardName, string? sharedTip) => BayWire.NameText(cardName) + ".bin" + (sharedTip is null ? string.Empty : "\n" + sharedTip);

    /// <summary>
    /// A card's tooltip with the full path of its file or folder on this PC as one more line under <paramref name="tip"/>, what
    /// it says otherwise; the path alone when it says nothing else.
    /// </summary>
    public static string? TipWithPath(string? tip, string? path) => tip is null ? path : path is null ? tip : tip + "\n" + path;

    /// <summary>
    /// Show in folder for a card or a whole-card backup whose file or folder is gone: Warn "Mcd001.ps2 isn't there any more",
    /// by its name alone.
    /// </summary>
    public static CardNews NotThereAnyMore(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return new(CardNewsKind.Warn, Path.GetFileName(Path.TrimEndingDirectorySeparator(path)) + " isn't there any more", string.Empty);
    }

    /// <summary>
    /// What a drag out of the list left out, as it ends: Warn "1 save was left out" / "FINAL FANTASY X may be incomplete. Export…
    /// saves it.", or "FINAL FANTASY X can't be read whole."; of several, each in turn.
    /// </summary>
    public static CardNews LeftOutOfDrag(IReadOnlyList<(string Title, bool Incomplete)> saves)
    {
        ArgumentNullException.ThrowIfNull(saves);
        return new(
            CardNewsKind.Warn,
            Saves(saves.Count) + (saves.Count == 1 ? " was left out" : " were left out"),
            string.Join(" ", saves.Select(save => save.Title + (save.Incomplete ? " may be incomplete. " + ExportSavesIt : " can't be read whole."))));
    }

    // Export… saves what a drag leaves out as it may be incomplete, and says so.
    private const string ExportSavesIt = "Export… saves it.";

    /// <summary>
    /// Where a PCSX2 card is, from its <see cref="Pcsx2Card.SlotText"/>, as its heading line and Copy to…'s picker say it:
    /// "PCSX2's card in slot 1"; "PCSX2's card in multitap 1, slot 2", "PCSX2's card, not in a slot" and a folder card's
    /// "PCSX2's folder card in slot 2".
    /// </summary>
    public static string Pcsx2Place(string slotText)
    {
        ArgumentNullException.ThrowIfNull(slotText);
        const string FolderCard = "Folder card · ";
        var folder = slotText.StartsWith(FolderCard, StringComparison.Ordinal);
        var slot = folder ? slotText[FolderCard.Length..] : slotText;
        slot = slot.Length == 0 ? slot : char.ToLowerInvariant(slot[0]) + slot[1..];
        var card = folder ? "PCSX2's folder card" : "PCSX2's card";
        return slot.StartsWith("not ", StringComparison.Ordinal) ? card + ", " + slot : card + " in " + slot;
    }

    /// <summary>
    /// The heading line of Backups on this PC: "34 saves · 61 backups · 12.4 MB in Documents\PS2 Saves", with " · 2 whole
    /// cards" before the size when there are any, and "No save backups yet · 1 whole card, 8.2 MB in Documents\PS2 Saves"
    /// with only whole cards.
    /// </summary>
    public static string BackupsLine(int saves, int backups, long bytes, string folderShown, int wholeCards = 0) =>
        saves == 0 && wholeCards > 0 ? "No save backups yet · " + WholeCards(wholeCards) + ", " + Mb(bytes) + " in " + folderShown
        : Saves(saves) + " · " + Backups(backups) + (wholeCards > 0 ? " · " + WholeCards(wholeCards) : string.Empty) + " · " + Mb(bytes) + " in " + folderShown;

    /// <summary>
    /// A whole-card backup's heading line: "A backup of the whole card, made 27 Nov 2026, 14:05 · 12 saves", with why Loadout
    /// made it after its time: " before formatting", " before a change that didn't finish", " before Give memory cards…
    /// replaced it", " before an install replaced it", and " before deleting it"; without its saves for a raw file, whose
    /// saves can't be listed (null). Where Loadout knows several PS2s, " from Living room" (<paramref name="ps2"/>) comes before the comma.
    /// </summary>
    public static string WholeCardLine(DateTimeOffset made, int? saves, WholeCardReason reason, string? ps2 = null) =>
        "A backup of the whole card" + (ps2 is null ? string.Empty : " from " + ps2) + ", made " + When(made) + reason switch
        {
            WholeCardReason.BeforeFormat => " before formatting",
            WholeCardReason.CutChange => " before a change that didn't finish",
            WholeCardReason.BeforeGiveMemoryCards => " before Give memory cards… replaced it",
            WholeCardReason.BeforeInstall => " before an install replaced it",
            WholeCardReason.BeforeDelete => " before deleting it",
            _ => string.Empty,
        } + (saves is { } count ? " · " + Saves(count) : string.Empty);

    /// <summary>
    /// The saves folder as the tab names it: under <paramref name="documents"/> by its place there, "Documents\PS2 Saves",
    /// else its full path.
    /// </summary>
    public static string FolderShown(string folder, string documents)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(documents);
        var relative = Path.GetRelativePath(documents, folder);
        var outside = relative == "." || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || Path.IsPathRooted(relative);
        return outside ? folder : Path.Combine(Path.GetFileName(Path.TrimEndingDirectorySeparator(documents)), relative);
    }

    /// <summary>The toolbar's middle with several selected: "2 selected · 596 KB", or "2 selected" on Backups on this PC.</summary>
    public static string Selected(int count, int? kb) => Count(count) + " selected" + (kb is { } room ? " · " + Kb(room) : string.Empty);

    /// <summary>Why Copy to…, Restore… and Delete… are off with a locked row selected, naming it.</summary>
    public static string LockedSelected(string name) => name + " must stay on this card as it is. Leave it out of the selection.";

    /// <summary>Line 2, in AppWarn, of a save that can't be read: "Can't be read: &lt;short reason&gt;".</summary>
    public static string CantBeReadBecause(string reason) => "Can't be read: " + Bare(reason);

    /// <summary>A card's empty save list: "No saves on memory card 2. Copy some here from another card, or choose Add from a file…", one ellipsis, no full stop.</summary>
    public static string NoSaves(string card) => "No saves on " + card + ". Copy some here from another card, or choose Add from a file…";

    /// <summary>
    /// A row's tooltip: the save's folder name and, on a card image, each file with its size, a line each, "icon.sys · 1 KB".
    /// </summary>
    public static string RowTip(string folder, IReadOnlyList<SaveRowFile>? files) =>
        string.Join('\n', new[] { BayWire.NameText(folder) }.Concat((files ?? []).Select(file => BayWire.NameText(file.Name) + " · " + Kb((int)((file.Size + 1023) / 1024)))));

    /// <summary>SAVE DETAILS' muted line of the game: "Kingdom Hearts II · SLUS-21005".</summary>
    public static string DetailsGame(string title, string discId) => title + " · " + discId;

    /// <summary>SAVE DETAILS' muted line of the save: "184 KB · saved 27 Nov 2026, 14:05 · folder BASLUS-21005KH2S00".</summary>
    public static string DetailsSize(int kb, DateTime? saved, string folder) =>
        Kb(kb) + (saved is { } time ? " · saved " + When(time) : string.Empty) + " · folder " + BayWire.NameText(folder);

    /// <summary>The same in a low window, where the list beside it has the size and the time: "Folder BASLUS-21005KH2S00" (<see cref="SaveDetailsRoom"/>).</summary>
    public static string DetailsFolder(string folder) => "Folder " + BayWire.NameText(folder);

    /// <summary>
    /// SAVE DETAILS' line of the save's backups: "5 backups on this PC, the newest saved 27 Nov 2026, 14:05", or, as the list
    /// counts this card's alone, "No backup from this card yet: Back up makes one." (without the way where Back up isn't, on a
    /// whole-card backup); one, "1 backup on this PC, saved 27 Nov 2026, 14:05".
    /// When the newest is of a save known to be incomplete (<paramref name="newestIncomplete"/>), backed up marked so, it says
    /// so: "…; it may be incomplete, so Restore… won't use it".
    /// </summary>
    public static string DetailsBackups(int count, DateTime? newestSaved, bool canBackUp = true, bool newestIncomplete = false) =>
        count <= 0 || newestSaved is not { } saved ? (canBackUp ? "No backup from this card yet: Back up makes one." : "No backup from this card yet.")
        : (count == 1 ? "1 backup on this PC, saved " + When(saved) : Backups(count) + " on this PC, the newest saved " + When(saved))
            + (newestIncomplete ? "; " + (count == 1 ? "it" : "that one") + " may be incomplete, so Restore… won't use it" : string.Empty);

    /// <summary>SAVE DETAILS with several selected: "3 saves · 596 KB".</summary>
    public static string DetailsSeveral(int count, int kb) => Saves(count) + " · " + Kb(kb);

    /// <summary>
    /// SAVE DETAILS of a save on Backups on this PC, where it came from: "From memory card 1 of the PS2", "From OPL's card for
    /// Kingdom Hearts II", "From PCSX2's Mcd001", and "From a card Loadout doesn't know" for every source of
    /// <see cref="CardSourceKind.Unknown"/>, whatever names it keeps (a PS2 that gives no console key). Where Loadout knows <paramref name="several"/> PS2s,
    /// by its PS2's name: "From memory card 1 of Living room".
    /// </summary>
    public static string DetailsFrom(CardSource source, SeveralPs2s? several = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        return "From " + FromName(source.On(several)) + (several is null && source.Kind == CardSourceKind.Ps2Slot ? " of the PS2" : string.Empty);
    }

    /// <summary>
    /// Line 2 of a save on Backups on this PC: "From memory card 1 · 5 backups"; from a source of
    /// <see cref="CardSourceKind.Unknown"/>, "From a card Loadout doesn't know · 5 backups"; by its PS2's name where Loadout knows <paramref name="several"/>.
    /// </summary>
    public static string BackupsListLine(CardSource source, int backups, SeveralPs2s? several = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        return "From " + FromName(source.On(several)) + " · " + Backups(backups);
    }

    // A backup's card in a sentence: its own, or for one Loadout can't tell again, "a card Loadout doesn't know".
    private static string FromName(CardSource source) => source.Kind == CardSourceKind.Unknown ? CardSource.Unknown.SentenceName : source.SentenceName;
}
