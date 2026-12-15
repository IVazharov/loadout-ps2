using Loadout.Persistence;
using Loadout.Setup;

namespace Loadout.Cards;

/// <summary>
/// What a link of the card's heading, an item of its right-click menu, a button of its toolbar or SAVE DETAILS, or an item
/// of the save list's right-click menu does.
/// </summary>
public enum CardCommand
{
    /// <summary>Back up the whole card.</summary>
    BackUpWholeCard,

    /// <summary>Format….</summary>
    Format,

    /// <summary>Eject, on a drive's card: the drive.</summary>
    Eject,

    /// <summary>Open the folder, on Backups on this PC.</summary>
    OpenFolder,

    /// <summary>Show in folder, on a whole-card backup and on a card that is a file or folder on this PC.</summary>
    ShowInFolder,

    /// <summary>Delete this backup…, on a whole-card backup.</summary>
    DeleteThisBackup,

    /// <summary>The toolbar's Back up: the saves selected, to this PC.</summary>
    BackUp,

    /// <summary>The toolbar's Copy to….</summary>
    CopyTo,

    /// <summary>The toolbar's and SAVE DETAILS' Restore….</summary>
    Restore,

    /// <summary>The toolbar's Delete….</summary>
    Delete,

    /// <summary>The toolbar's Add from a file…, on a card.</summary>
    AddFromFile,

    /// <summary>The toolbar's Delete backups…, on Backups on this PC.</summary>
    DeleteBackups,

    /// <summary>SAVE DETAILS' Show the backups.</summary>
    ShowTheBackups,

    /// <summary>The save list's right-click menu's Export…: the saves selected, as files where the user chooses.</summary>
    Export,

    /// <summary>The save list's right-click menu's Keep a backup…: which backup of the save selected stays for good.</summary>
    KeepBackup,

    /// <summary>
    /// C17-4: the way out of a change that didn't finish, on its card: "Use the card as it is…" on OPL's card or a drive's card
    /// only read for it, "Leave a change as it is…" on a memory card whose record waits.
    /// </summary>
    WayOut,
}

/// <summary>
/// A link of the card's heading or an item of its right-click menu: what it does, its label with its access key, its tooltip,
/// whether it is on, and why not: the muted line under a menu item, and its tooltip then (the refusal at the control); null
/// while it is on.
/// </summary>
public sealed record CardCommandState(CardCommand Command, string Label, string? Tip, bool IsEnabled, string? Reason);

/// <summary>Which of Appendix A's empty states the card's side shows.</summary>
public enum CardEmptyKind
{
    /// <summary>M1: not connected, "The PS2" selected (also P4's "Couldn't be reached"), with Connect and Find Bay.</summary>
    NotConnected,

    /// <summary>M3: a Loadout Bay too old, with Update Loadout Bay.</summary>
    TooOld,

    /// <summary>M5: no card in the slot.</summary>
    NoCard,

    /// <summary>M6: a PlayStation card in the slot.</summary>
    PlayStation,

    /// <summary>M7: a card that isn't formatted, with Format….</summary>
    NotFormatted,

    /// <summary>M8: a memory card that can't be read, with no button; also PCSX2's folder card PCSX2 holds while it runs (H1).</summary>
    CantRead,

    /// <summary>PCSX2's card read as PCSX2 was saving to it (G1), with Read it again (the UX review's UX-006).</summary>
    CantReadNow,

    /// <summary>M9: a card image Loadout can't read, with Back up the whole card.</summary>
    CantReadImage,

    /// <summary>M20: the saves backups folder can't be opened, with Settings.</summary>
    NoSavesFolder,

    /// <summary>A whole-card backup that doesn't read as a card, under its heading (wording for the UX review).</summary>
    CantReadBackup,

    /// <summary>A whole-card backup kept as the card's raw file, as it wasn't a card Loadout knows, with Show in folder (the UX review's UX-019).</summary>
    RawBackup,
}

/// <summary>An empty state of the card's side: which, and its card (title, detail and buttons).</summary>
public sealed record CardEmpty(CardEmptyKind Kind, SetupCard Card);

/// <summary>
/// The selected card's side above its toolbar (the spec's "The card's heading", Appendix A): its heading (empty while it is
/// hidden, behind an empty state that names the card itself), the muted line under it, in AppWarn when
/// <see cref="LineIsWarn"/>, their tooltip, M24's muted note (null for none), the links at its right, the empty state (null
/// for none), and the items of the card's right-click menu (none for "The PS2" and Backups on this PC, so it doesn't open).
/// </summary>
public sealed record CardPaneView(
    string Heading,
    string Line,
    bool LineIsWarn,
    string? Tip,
    string? Note,
    IReadOnlyList<CardCommandState> Links,
    CardEmpty? Empty,
    IReadOnlyList<CardCommandState> Menu);

/// <summary>Everything the selected card's side is shown from (<see cref="CardPane.Of"/>).</summary>
public sealed record CardPaneInput
{
    /// <summary>What the selected item is.</summary>
    public CardItemKind Kind { get; init; }

    /// <summary>Its name as the list shows it ("Memory card 1", "Kingdom Hearts II", "Mcd001", "Memory card 1, 27 Nov 2026").</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>For "The PS2": why no read is shown.</summary>
    public Ps2Shown Ps2 { get; init; }

    /// <summary>True when Settings has the PS2's address (M1's detail).</summary>
    public bool HasAddress { get; init; }

    /// <summary>The version of Loadout Bay this Loadout sends (M3's detail).</summary>
    public string OurVersion { get; init; } = string.Empty;

    /// <summary>A memory card's slot: 0 for memory card 1, 1 for memory card 2.</summary>
    public int Slot { get; init; }

    /// <summary>The card; null for "The PS2" and Backups on this PC.</summary>
    public ICard? Card { get; init; }

    /// <summary>The card as the page's or the background read last read it; null while it is read.</summary>
    public CardRead? Read { get; init; }

    /// <summary>OPL's card's name, its file's without <c>.bin</c> ("SLUS_210.05_0"), on the PS2 or a drive.</summary>
    public string? CardName { get; init; }

    /// <summary>True for OPL's card on the PS2's hard disk that only an open record of a change that didn't finish lists (C15-3).</summary>
    public bool Missing { get; init; }

    /// <summary>The drive an OPL card on a drive is on, "USBSTICK (X:)".</summary>
    public string? Drive { get; init; }

    /// <summary>The card's tooltip in the list (<see cref="CardListItem.Tip"/>), which its heading has too; null for none.</summary>
    public string? RowTip { get; init; }

    /// <summary>The full path of a card that is a file or folder on this PC (<see cref="CardListItem.Path"/>); null for the others.</summary>
    public string? Path { get; init; }

    /// <summary>A PCSX2 card's slot, as its settings give it ("Slot 1", "Folder card · slot 2").</summary>
    public string? SlotText { get; init; }

    /// <summary>A card image's file name, as M9 names it ("SLUS_210.05_0.bin", "Mcd001.ps2").</summary>
    public string? FileName { get; init; }

    /// <summary>Backups on this PC's saves, backups and bytes; null while they are read.</summary>
    public SaveBackupTotals? Totals { get; init; }

    /// <summary>How many whole-card backups are on this PC, which Backups on this PC's line counts (the owner's call 5).</summary>
    public int WholeCards { get; init; }

    /// <summary>The saves folder as the tab names it ("Documents\PS2 Saves").</summary>
    public string FolderShown { get; init; } = string.Empty;

    /// <summary>Why the saves folder can't be opened (M20); null when it can.</summary>
    public string? SavesFolderProblem { get; init; }

    /// <summary>A whole-card backup's record.</summary>
    public WholeCardRecord? WholeCard { get; init; }

    /// <summary>True while the OPL tab's settings have MX4SIO on (M5's sentence for slot 2).</summary>
    public bool Mx4sio { get; init; }

    /// <summary>The PS2's setup, as the page's read found it, by which a memory card's Format… is judged.</summary>
    public SetupSnapshot? Setup { get; init; }

    /// <summary>For a drive's card: whether its drive can be ejected now; null when Eject isn't offered.</summary>
    public bool? CanEject { get; init; }

    /// <summary>For a drive's card: Eject's tooltip, the target bar's, which says why it is off while Loadout writes there.</summary>
    public string EjectTip { get; init; } = string.Empty;

    /// <summary>
    /// Why the card's changes and backups are off while PS2 Setup runs something (a card job, M22; a read; a save):
    /// <see cref="CardTexts.WaitForPage"/>; null while it runs nothing.
    /// </summary>
    public string? Busy { get; init; }

    /// <summary>
    /// True when a change to the card that didn't finish has a way out (<see cref="CardActions.WaysOutAsync"/>): its link and
    /// menu item show (C17-4).
    /// </summary>
    public bool WayOut { get; init; }
}

/// <summary>
/// The selected card's side of the Memory cards tab above its toolbar: the heading, its line and links (the spec's "The card's
/// heading"), the empty states M1 to M9 and M20 (Appendix A; M23 is the save list's empty text, <see cref="SaveList.EmptyText"/>),
/// and the card's right-click menu ("_Back up the whole card" and "_Format…" on any card, "_Eject" added on a drive's card,
/// "_Show in folder" last on a card that is a file or folder on this PC, "_Show in folder" and "_Delete this backup…" on a
/// whole-card backup), each with whether it is on and why not.
/// </summary>
public static class CardPane
{
    // OPL's game cards are files of this extension in its VMC folder.
    private const string OplExtension = ".bin";

    // MX4SIO is an adapter in memory card slot 2.
    private const int Mx4sioSlot = 1;

    /// <summary>
    /// The selected card's side, from what is known of it. "The PS2" shows M1 (also while Loadout Bay couldn't be reached) or
    /// M3 alone. A memory card shows its heading and line (a launcher on it, or a multi-install, first; "Reading…" while the
    /// page reads it) with Back up the whole card, or M5 to M8 alone. OPL's and PCSX2's cards show where they are, their
    /// saves and room, PCSX2's warning while it runs (M12), M24's note, and M9 under the heading for an image Loadout can't
    /// read; a drive's card adds Eject. Backups on this PC shows what it holds and where, with Open the folder (M23, no backups
    /// yet, is the save list's empty text), or M20 alone. A whole-card backup shows when and why it was made, with Show in
    /// folder and Delete this backup…, and under its heading that Loadout can't read it when it doesn't read as a card.
    /// </summary>
    public static CardPaneView Of(CardPaneInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input.Kind switch
        {
            CardItemKind.ThePs2 => Alone(input.Ps2 == Ps2Shown.NeedsNewerBay
                ? new CardEmpty(CardEmptyKind.TooOld, CardTexts.TooOldCard(input.OurVersion))
                : new CardEmpty(CardEmptyKind.NotConnected, CardTexts.NotConnectedCard(input.HasAddress)), []),
            CardItemKind.MemoryCard => MemoryCard(input),
            CardItemKind.OplOnHdd or CardItemKind.OplOnDrive or CardItemKind.Pcsx2 => Image(input),
            CardItemKind.Backups => Backups(input),
            CardItemKind.WholeCard => WholeCard(input),
            _ => throw new ArgumentOutOfRangeException(nameof(input), input.Kind, "Not an item of the card list."),
        };
    }

    // A memory card in the PS2: its heading, or M5 to M8 alone while it holds nothing Loadout reads.
    private static CardPaneView MemoryCard(CardPaneInput input)
    {
        var heading = CardTexts.Heading(input.Name);
        var backUp = BackUpWholeCard(input);
        var wayOut = WayOut(input, CardTexts.LeaveAsItIsLink, CardTexts.LeaveAsItIsTip);
        CardCommandState[] menu = [backUp, Format(input), .. wayOut];
        CardCommandState[] links = [backUp with { Label = CardTexts.BackUpWholeCardLink }, .. wayOut];
        if (input.Read is not { } read)
        {
            return new CardPaneView(heading, CardTexts.Reading, false, null, null, links, null, menu);
        }

        var empty = read.State switch
        {
            CardState.NoCard => new CardEmpty(CardEmptyKind.NoCard, CardTexts.NoCardIn(input.Slot, input.Mx4sio && input.Slot == Mx4sioSlot)),
            CardState.PlayStation => new CardEmpty(CardEmptyKind.PlayStation, CardTexts.PlayStationCardIn(input.Slot)),
            CardState.NotFormatted => new CardEmpty(CardEmptyKind.NotFormatted, CardTexts.NotFormattedCard(input.Slot)),
            CardState.CantRead => new CardEmpty(CardEmptyKind.CantRead, CardTexts.CantReadCard(input.Slot, read.Problem ?? CardTexts.CantBeRead)),
            _ => null,
        };
        if (empty is not null)
        {
            return Alone(empty, menu);
        }

        // A multi-install before the PCSX2 check passes reads as the adviser gave it, without the tooltip that says its saves
        // can be changed; a launcher found on the card goes first.
        var facts = read.Facts;
        var onlyRead = read.ReadOnlyReason == CardTexts.MultiInstall;
        var lead = onlyRead || facts?.MultiInstall == true ? CardTexts.MultiInstallLead(onlyRead)
            : facts is { Launchers: [var launcher, ..] } ? CardTexts.LauncherLead(launcher)
            : null;
        var tip = facts?.MultiInstall == true && !onlyRead ? CardTexts.MultiInstallTip : null;
        return new CardPaneView(
            heading,
            CardTexts.HeadingLine(lead, read.Saves.Count, read.FreeKb, read.TotalKb),
            false,
            tip,
            null,
            links,
            null,
            menu);
    }

    // OPL's card on the PS2's hard disk or on a drive, or a PCSX2 card: where it is, its saves and room, or M9 under it.
    private static CardPaneView Image(CardPaneInput input)
    {
        var heading = CardTexts.Heading(input.Name);
        var lead = input.Kind == CardItemKind.Pcsx2
            ? CardTexts.Pcsx2Place(input.SlotText ?? string.Empty)
            : CardTexts.OplLead(input.Kind == CardItemKind.OplOnDrive ? input.Drive : null);

        // OPL's card is named by its game, its file in the heading's tooltip, the row's own (the UX review).
        var tip = input.RowTip;

        // A card the tab has no card for (a PCSX2 card it no longer lists) is only named.
        if (input.Card is null)
        {
            return new CardPaneView(heading, lead, false, null, null, [], null, []);
        }

        var backUp = BackUpWholeCard(input);
        var eject = input.CanEject is { } can ? new CardCommandState(CardCommand.Eject, CardTexts.EjectLink, input.EjectTip, can, can ? null : input.EjectTip) : null;
        List<CardCommandState> links = [backUp with { Label = CardTexts.BackUpWholeCardLink }];
        List<CardCommandState> menu = [backUp, Format(input)];
        if (eject is not null)
        {
            links.Add(eject);
            menu.Add(eject with { Label = CardTexts.EjectItem });
        }

        // C17-4: a change to it that didn't finish, which its put-right keeps, has its way out here.
        var wayOut = WayOut(input, CardTexts.UseAsItIsLink, CardTexts.UseAsItIsTip);
        links.AddRange(wayOut);
        menu.AddRange(wayOut);

        // Its file or folder in File Explorer, last in the menu and no link: a read, so always on (fix round 7b's B1).
        if (input is { Kind: CardItemKind.Pcsx2 or CardItemKind.OplOnDrive, Path: not null })
        {
            menu.Add(new CardCommandState(CardCommand.ShowInFolder, CardTexts.ShowInFolderItem, CardTexts.OpenFolderTip, true, null));
        }

        if (input.Read is not { } read)
        {
            return new CardPaneView(heading, lead, false, tip, null, links, null, menu);
        }

        // PCSX2's folder card PCSX2 hasn't formatted yet (Task 11b), or its card file of erased bytes (G15): M7, with Format….
        if (read.State == CardState.NotFormatted && input.Card.Kind is CardKind.Pcsx2Folder or CardKind.Pcsx2File)
        {
            return new CardPaneView(heading, lead, false, tip, null, links, new CardEmpty(CardEmptyKind.NotFormatted, CardTexts.NotFormattedCard(input.Card.Source.SentenceName)), menu);
        }

        if (read.State != CardState.Ready)
        {
            // G1: a read PCSX2 was writing as Loadout read it is one for now, not a file that isn't a card (M9); a folder card
            // PCSX2 holds while it runs says so once (Tester H's H1).
            var file = input.FileName ?? (input.CardName ?? input.Name) + OplExtension;
            var empty = read.InUse ? new CardEmpty(CardEmptyKind.CantRead, CardTexts.Pcsx2UsingCardCard)
                : read.ForNow ? new CardEmpty(CardEmptyKind.CantReadNow, CardTexts.CantReadNowCard)
                : new CardEmpty(CardEmptyKind.CantReadImage, CardTexts.CantReadImage(file));

            // M9 has Back up the whole card once, on its empty state, never also as the heading's link (the UX review's UX-012).
            List<CardCommandState> shown = empty.Kind == CardEmptyKind.CantReadImage ? [.. links.Where(link => link.Command != CardCommand.BackUpWholeCard)] : links;
            return new CardPaneView(heading, lead, false, tip, null, shown, empty, menu);
        }

        // While PCSX2 runs, its warning stands for the line of a card in its slots (M12), as one in no slot is changed then (the
        // owner's call 7); a folder card holding more than one game sees says what it holds in all (task 11b's F1).
        var running = Holds(input);
        var line = read.OnThisPcKb is { } all
            ? CardTexts.HeadingLine(lead, read.Saves.Count, null, null) + " · " + CardTexts.FolderCardInAll(all)
            : CardTexts.HeadingLine(lead, read.Saves.Count, read.FreeKb, read.TotalKb);
        return new CardPaneView(
            heading,
            running ? CardTexts.Pcsx2RunningLine : line,
            running,
            tip,
            read.ReadOnlyReason == CardTexts.FilesDontAddUp ? CardTexts.FilesDontAddUp : null,
            links,
            null,
            menu);
    }

    // Backups on this PC: what it holds and where, with Open the folder, or M20 alone; M23 is the save list's (C16-7).
    private static CardPaneView Backups(CardPaneInput input)
    {
        if (input.SavesFolderProblem is { } problem)
        {
            return Alone(new CardEmpty(CardEmptyKind.NoSavesFolder, CardTexts.NoSavesFolderCard(problem)), []);
        }

        var heading = CardTexts.Heading(CardTexts.BackupsOnThisPc);
        if (input.Totals is not { } totals)
        {
            return new CardPaneView(heading, CardTexts.Reading, false, null, null, [new CardCommandState(CardCommand.OpenFolder, CardTexts.OpenFolderLink, CardTexts.OpenFolderTip, false, CardTexts.Reading)], null, []);
        }

        return new CardPaneView(
            heading,
            CardTexts.BackupsLine(totals.Saves, totals.Backups, totals.Bytes, input.FolderShown, input.WholeCards),
            false,
            null,
            null,
            [new CardCommandState(CardCommand.OpenFolder, CardTexts.OpenFolderLink, CardTexts.OpenFolderTip, true, null)],
            null,
            []);
    }

    // A whole-card backup: when and why it was made, with Show in folder and Delete this backup…; one that doesn't read as a
    // card (a file kept as it was, or one changed or deleted outside Loadout) says so under its heading.
    private static CardPaneView WholeCard(CardPaneInput input)
    {
        var record = input.WholeCard ?? throw new ArgumentException("A whole-card backup is shown with its record.", nameof(input));
        var show = new CardCommandState(CardCommand.ShowInFolder, CardTexts.ShowInFolderLink, CardTexts.OpenFolderTip, true, null);
        var delete = new CardCommandState(CardCommand.DeleteThisBackup, CardTexts.DeleteThisBackupLink, null, input.Busy is null, input.Busy);
        var unread = input.Read is not { State: not CardState.Ready } read ? null
            : record.IsRaw ? new CardEmpty(CardEmptyKind.RawBackup, CardTexts.RawBackupCard)
            : new CardEmpty(CardEmptyKind.CantReadBackup, CardTexts.CantReadBackupCard(read.Problem ?? CardTexts.CantBeRead));

        // A raw one has Show in folder once, on its empty state, as M9 has its button (UX-012, UX-019).
        return new CardPaneView(
            CardTexts.Heading(input.Name),
            CardTexts.WholeCardLine(record.Made, record is { IsRaw: true, Saves: 0 } ? null : record.Saves, record.Reason),
            false,
            input.RowTip,
            null,
            unread?.Kind == CardEmptyKind.RawBackup ? [delete] : [show, delete],
            unread,
            [show with { Label = CardTexts.ShowInFolderItem }, delete with { Label = CardTexts.DeleteThisBackupItem }]);
    }

    // An empty state that names the card itself: no heading, no links.
    private static CardPaneView Alone(CardEmpty empty, IReadOnlyList<CardCommandState> menu) =>
        new(string.Empty, string.Empty, false, null, null, [], empty, menu);

    // Back up the whole card, labelled as the menu's item: off while the card is read, for OPL's card that only a record
    // lists, for a memory card that holds nothing Loadout reads (a card image that can't be read is copied as it is), for a
    // folder card PCSX2 holds while it runs, with M12's reason (Tester H's H1), and while the saves folder can't be opened
    // (M20), as it backs up to it.
    private static CardCommandState BackUpWholeCard(CardPaneInput input)
    {
        var reason = input.Busy
            ?? (input.Missing ? CardTexts.DriveNotPutRight
            : input.Read is not { } read ? CardTexts.Reading
            : input.Kind == CardItemKind.MemoryCard && read.State != CardState.Ready ? CardTexts.NotReady(Sentence(input), read.State, read.Problem)
            : read.InUse ? CardTexts.Pcsx2Running
            : input.SavesFolderProblem is not null ? CardTexts.NoSavesFolder
            : null);

        // A card image that isn't a card is kept as its raw file, which PCSX2 can't use (the UX review's UX-019).
        var tip = input.Kind != CardItemKind.MemoryCard && input.Read is { State: CardState.CantRead, InUse: false, ForNow: false } ? CardTexts.BackUpRawFileTip : CardTexts.BackUpWholeCardTip;
        return new CardCommandState(CardCommand.BackUpWholeCard, CardTexts.BackUpWholeCardItem, tip, reason is null, reason);
    }

    // Format…, labelled as the menu's item: off while PS2 Setup runs something; as Format…'s plan refuses it (the rules, a PS2
    // Loadout can't tell, a card that can't be changed), for a memory card with no card or a PlayStation card in its slot,
    // while the card is read, and, as it backs up the whole card first, while the saves folder can't be opened (M20), but for
    // a card that isn't formatted, which holds nothing to back up.
    private static CardCommandState Format(CardPaneInput input)
    {
        string? reason;
        if (input.Busy is { } busy)
        {
            reason = busy;
        }
        else if (input.Missing)
        {
            reason = CardTexts.DriveNotPutRight;
        }
        else if (input.Read is not { } read || input.Card is not { } card || (card.Kind == CardKind.Ps2Slot && input.Setup is null))
        {
            reason = CardTexts.Reading;
        }
        else if (card.Kind == CardKind.Ps2Slot && read.State is CardState.NoCard or CardState.PlayStation)
        {
            reason = CardTexts.NotReady(Sentence(input), read.State, read.Problem);
        }
        else
        {
            reason = CardActions.FormatRefusal(CardActions.Target(card, read, [], input.Drive ?? input.SlotText), FormatVerdictOf(input)!)
                ?? (read.State != CardState.NotFormatted && input.SavesFolderProblem is not null ? CardTexts.NoSavesFolder : null);
        }

        return new CardCommandState(CardCommand.Format, CardTexts.FormatItem, CardTexts.FormatTip, reason is null, reason);
    }

    // C17-4: the way out of a change that didn't finish, when the card has one, off while PS2 Setup runs something; none else.
    private static CardCommandState[] WayOut(CardPaneInput input, string label, string tip) =>
        input.WayOut ? [new CardCommandState(CardCommand.WayOut, label, tip, input.Busy is null, input.Busy)] : [];

    /// <summary>
    /// The rules' verdict on Format… for the card shown (<see cref="CardRules.Format"/>), by the card's facts as read (a
    /// memory card's from the page's read of the PS2's setup when its read has none); the one its menu item judges by and the
    /// tab's Format… plans with. Null while it can't be judged: OPL's card that only a record lists, a card not read yet, a
    /// memory card before the page's read, or with no card or a PlayStation card in its slot.
    /// </summary>
    public static FormatVerdict? FormatVerdictOf(CardPaneInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Missing || input.Read is not { } read || input.Card is not { } card)
        {
            return null;
        }

        var ps2 = card.Kind == CardKind.Ps2Slot;
        if (ps2 && (input.Setup is null || read.State is CardState.NoCard or CardState.PlayStation))
        {
            return null;
        }

        var empty = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        var facts = read.Facts ?? (ps2 ? CardFacts.OfPs2Slot(input.Slot, input.Setup!, empty, []) : new CardFacts(card.Kind, null, empty, [], [], [], [], false));
        return CardRules.Format(
            facts,
            ps2 ? input.Setup : null,
            unformatted: read.State == CardState.NotFormatted,
            unlistable: read.State == CardState.CantRead,
            pcsx2Running: Holds(input));
    }

    // True for PCSX2's card in one of its slots while PCSX2 runs, which PCSX2 holds; one in no slot is changed as when PCSX2 is
    // closed (the owner's call 7). As the card's read found it, which asks PCSX2's settings again, not as the list found it, so
    // the pane and the toolbar agree after a slot change (the review of fix round 7a's M5); a fact of the read, whatever
    // lasting reason it has first, so a held card is never offered Format… (the review of fix round 8's M4).
    private static bool Holds(CardPaneInput input) => input.Read?.Pcsx2Holds == true;

    // The card in a sentence: "memory card 2".
    private static string Sentence(CardPaneInput input) => input.Card?.Source.SentenceName ?? input.Name;
}
