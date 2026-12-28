using Loadout.Bay;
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

    /// <summary>Delete this card…, on OPL's game cards on the PS2's hard disk.</summary>
    DeleteCard,

    /// <summary>Eject, on a drive's card: the drive.</summary>
    Eject,

    /// <summary>Open the folder, on Backups on this PC.</summary>
    OpenFolder,

    /// <summary>Show in folder, on a whole-card backup and on a card that is a file or folder on this PC.</summary>
    ShowInFolder,

    /// <summary>Delete this backup…, on a whole-card backup.</summary>
    DeleteThisBackup,

    /// <summary>Put it back…, on a whole-card backup of OPL's card that isn't on the PS2's hard disk any more.</summary>
    PutCardBack,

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

    /// <summary>Show in Files: a save on a memory card, or OPL's game card itself, on PS2 Setup's Files tab.</summary>
    ShowInFiles,
}

/// <summary>
/// A link of the card's heading or an item of its right-click menu: what it does, its label with its access key, its tooltip,
/// whether it is on, and why not: the muted line under a menu item, and its tooltip then (the refusal at the control); null
/// while it is on.
/// </summary>
public sealed record CardCommandState(CardCommand Command, string Label, string? Tip, bool IsEnabled, string? Reason)
{
    /// <summary>True for the menu item a thin line stands above: Format…, the first of those that take saves away.</summary>
    public bool StartsGroup { get; init; }
}

/// <summary>Which of the design's empty states the card's side shows.</summary>
public enum CardEmptyKind
{
    /// <summary>M1: not connected, "The PS2" selected (also P4's "Couldn't be reached"), with Connect and Find the PS2.</summary>
    NotConnected,

    /// <summary>M3: a Loadout Bay too old, with Update Loadout Bay.</summary>
    TooOld,

    /// <summary>A game installs on the PS2, of which nothing is read yet: no button, as there is nothing to do but wait.</summary>
    Installing,

    /// <summary>M5: no card in the slot.</summary>
    NoCard,

    /// <summary>M6: a PlayStation card in the slot.</summary>
    PlayStation,

    /// <summary>M7: a card that isn't formatted, with Format….</summary>
    NotFormatted,

    /// <summary>M8: a memory card that can't be read, with no button; also PCSX2's folder card PCSX2 holds while it runs (H1).</summary>
    CantRead,

    /// <summary>PCSX2's card read as PCSX2 was saving to it (G1), with Read it again.</summary>
    CantReadNow,

    /// <summary>M9: a card image Loadout can't read, with Back up the whole card.</summary>
    CantReadImage,

    /// <summary>M20: the saves backups folder can't be opened, with Settings.</summary>
    NoSavesFolder,

    /// <summary>A whole-card backup that doesn't read as a card, under its heading.</summary>
    CantReadBackup,

    /// <summary>A whole-card backup kept as the card's raw file, as it wasn't a card Loadout knows, with Show in folder.</summary>
    RawBackup,
}

/// <summary>An empty state of the card's side: which, and its card (title, detail and buttons).</summary>
public sealed record CardEmpty(CardEmptyKind Kind, SetupCard Card);

/// <summary>
/// The selected card's side above its toolbar: its heading (empty while it is
/// hidden, behind an empty state that names the card itself), the muted line under it, in AppWarn when
/// <see cref="LineIsWarn"/>, their tooltip, the links at its right, the empty state (null
/// for none), and the items of the card's right-click menu (none for "The PS2" and Backups on this PC, so it doesn't open).
/// </summary>
public sealed record CardPaneView(
    string Heading,
    string Line,
    bool LineIsWarn,
    string? Tip,
    IReadOnlyList<CardCommandState> Links,
    CardEmpty? Empty,
    IReadOnlyList<CardCommandState> Menu);

/// <summary>OPL's cards on the hard disk of the PS2 connected to, as listed, with the key that tells the PS2 (null for one that gives none).</summary>
public sealed record OplCardsHere(string? ConsoleKey, IReadOnlyList<OplCardShown> Cards);

/// <summary>Everything the selected card's side is shown from (<see cref="CardPane.Of"/>).</summary>
public sealed record CardPaneInput
{
    /// <summary>What the selected item is.</summary>
    public CardItemKind Kind { get; init; }

    /// <summary>Its name as the list shows it ("Memory card 1", "Kingdom Hearts II", "Mcd001", "Memory card 1, 27 Nov 2026").</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>For "The PS2": why no read is shown.</summary>
    public Ps2Shown Ps2 { get; init; }

    /// <summary>For "The PS2", with no read shown: a game installs on it.</summary>
    public bool Installing { get; init; }

    /// <summary>True while nothing of the PS2 is read as it changes OPL's partition.</summary>
    public bool ChangesOpl { get; init; }

    /// <summary>True where the page reads the PS2 by itself once that is done.</summary>
    public bool ReadsAfterOpl { get; init; }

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

    /// <summary>The PS2s Loadout knows, which a whole-card backup then says its own of; null for one alone.</summary>
    public SeveralPs2s? Several { get; init; }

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

    /// <summary>How many whole-card backups are on this PC, which Backups on this PC's line counts.</summary>
    public int WholeCards { get; init; }

    /// <summary>The saves folder as the tab names it ("Documents\PS2 Saves").</summary>
    public string FolderShown { get; init; } = string.Empty;

    /// <summary>Why the saves folder can't be opened (M20); null when it can.</summary>
    public string? SavesFolderProblem { get; init; }

    /// <summary>A whole-card backup's record.</summary>
    public WholeCardRecord? WholeCard { get; init; }

    /// <summary>For a whole-card backup: OPL's cards of the PS2 connected to, as listed; null while none is, or they couldn't be listed.</summary>
    public OplCardsHere? OplCards { get; init; }

    /// <summary>For a whole-card backup: true once its Put it back was refused as it can't work (<see cref="PutBackOffers"/>).</summary>
    public bool PutBackRefused { get; init; }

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

    /// <summary>For OPL's card on the PS2's hard disk: who uses it (<see cref="CardUse.Of"/>), which Delete this card… and its link go by; null for the others.</summary>
    public CardUse? Use { get; init; }

    /// <summary>True while the installed games are being read, so who uses the card isn't known yet.</summary>
    public bool GamesReading { get; init; }

    /// <summary>
    /// True when a change to the card that didn't finish has a way out (<see cref="CardActions.WaysOutAsync"/>): its link and
    /// menu item show (C17-4).
    /// </summary>
    public bool WayOut { get; init; }
}

/// <summary>
/// The selected card's side of the Memory cards tab above its toolbar: the heading, its line and links,
/// the empty states M1 to M9 and M20 (M23 is the save list's empty text, <see cref="SaveList.EmptyText"/>),
/// and the card's right-click menu ("_Back up the whole card" and "_Format…" on any card, "_Delete this card…" on OPL's on the
/// PS2's hard disk, with a link of the heading's on one no game uses, "_Eject" added on a drive's card,
/// "_Show in folder" last on a card that is a file or folder on this PC, "_Show in folder" and "_Delete this backup…" on a
/// whole-card backup, with "Put it _back…" first on one of OPL's card that isn't on the PS2's hard disk any more), each with whether
/// it is on and why not.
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
    /// saves and room, PCSX2's warning while it runs (M12), and M9 under the heading for an image Loadout can't
    /// read; a drive's card adds Eject. Backups on this PC shows what it holds and where, with Open the folder (M23, no backups
    /// yet, is the save list's empty text), or M20 alone. A whole-card backup shows when and why it was made, with Put it back… for
    /// OPL's card that isn't on the PS2, Show in folder and Delete this backup…, and under its heading that Loadout can't read it when it doesn't read as a card.
    /// </summary>
    public static CardPaneView Of(CardPaneInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input.Kind switch
        {
            CardItemKind.ThePs2 => Alone(input.Installing ? new CardEmpty(CardEmptyKind.Installing, SetupTexts.InstallingCard)
                : input.ChangesOpl ? new CardEmpty(CardEmptyKind.Installing, Loadout.Files.FilesTexts.OplChangesSetup(input.ReadsAfterOpl))
                : input.Ps2 == Ps2Shown.NeedsNewerBay
                ? new CardEmpty(CardEmptyKind.TooOld, CardTexts.TooOldCard(input.OurVersion))
                : new CardEmpty(CardEmptyKind.NotConnected, CardTexts.NotConnectedCard()), []),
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
            return new CardPaneView(heading, CardTexts.Reading, false, null, links, null, menu);
        }

        var empty = read.State switch
        {
            CardState.NoCard => new CardEmpty(CardEmptyKind.NoCard, CardTexts.NoCardIn(input.Slot, input.Mx4sio && input.Slot == Mx4sioSlot)),
            CardState.PlayStation => new CardEmpty(CardEmptyKind.PlayStation, CardTexts.PlayStationCardIn(input.Slot)),
            CardState.NotFormatted => NotFormatted(input, CardTexts.NotFormattedCard(input.Slot)),
            CardState.CantRead => new CardEmpty(CardEmptyKind.CantRead, CardTexts.CantReadCard(input.Slot, read.Problem ?? CardTexts.CantBeRead)),
            _ => null,
        };
        if (empty is not null)
        {
            return Alone(empty, menu);
        }

        // A multi-install before the PCSX2 check passes reads without the tooltip that says its saves
        // can be changed; a launcher found on the card goes first.
        var facts = read.Facts;
        var onlyRead = read.ReadOnlyReason == CardTexts.MultiInstall;
        var lead = onlyRead || facts?.MultiInstall == true ? CardTexts.MultiInstallLead(onlyRead)
            : facts is { Launchers: [var launcher, ..] } ? CardTexts.LauncherLead(launcher)
            : null;
        var tip = facts?.MultiInstall == true && !onlyRead ? CardTexts.MultiInstallTip : null;
        return new CardPaneView(
            heading,
            read.Unlisted ? CardTexts.HeadingLineUnlisted(lead, SizeMb(read)) : CardTexts.HeadingLine(lead, read.Saves.Count, read.FreeKb, read.TotalKb),
            false,
            tip,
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

        // OPL's card is named by its game, its file in the heading's tooltip, the row's own.
        var tip = input.RowTip;

        // A card the tab has no card for (a PCSX2 card it no longer lists) is only named.
        if (input.Card is null)
        {
            return new CardPaneView(heading, lead, false, null, [], null, []);
        }

        var backUp = BackUpWholeCard(input);
        var eject = input.CanEject is { } can ? new CardCommandState(CardCommand.Eject, CardTexts.EjectLink, input.EjectTip, can, can ? null : input.EjectTip) : null;
        List<CardCommandState> links = [backUp with { Label = CardTexts.BackUpWholeCardLink }];
        List<CardCommandState> menu = [backUp, Format(input)];
        if (input.Kind == CardItemKind.OplOnHdd)
        {
            var delete = DeleteCard(input);
            menu.Add(delete);
            if (!input.Missing)
            {
                menu.Add(new CardCommandState(CardCommand.ShowInFiles, CardTexts.ShowInFilesItem, CardTexts.ShowInFilesTip, true, null) { StartsGroup = true });
            }

            if (input.Use is { NoGame: true })
            {
                links.Add(delete with { Label = CardTexts.DeleteCardLink });
            }
        }

        if (eject is not null)
        {
            links.Add(eject);
            menu.Add(eject with { Label = CardTexts.EjectItem });
        }

        // C17-4: a change to it that didn't finish, which its put-right keeps, has its way out here.
        var wayOut = WayOut(input, CardTexts.UseAsItIsLink, CardTexts.UseAsItIsTip);
        links.AddRange(wayOut);
        menu.AddRange(wayOut);

        // Its file or folder in File Explorer, last in the menu and no link: a read, so always on.
        if (input is { Kind: CardItemKind.Pcsx2 or CardItemKind.OplOnDrive, Path: not null })
        {
            menu.Add(new CardCommandState(CardCommand.ShowInFolder, CardTexts.ShowInFolderItem, CardTexts.OpenFolderTip, true, null));
        }

        if (input.Read is not { } read)
        {
            return new CardPaneView(heading, lead, false, tip, links, null, menu);
        }

        // PCSX2's folder card PCSX2 hasn't formatted yet, or its card file of erased bytes (G15): M7, with Format….
        if (read.State == CardState.NotFormatted && input.Card.Kind is CardKind.Pcsx2Folder or CardKind.Pcsx2File)
        {
            return new CardPaneView(heading, lead, false, tip, links, NotFormatted(input, CardTexts.NotFormattedCard(input.Card.Source.SentenceName)), menu);
        }

        if (read.State != CardState.Ready)
        {
            // G1: a read PCSX2 was writing as Loadout read it is one for now, not a file that isn't a card (M9); a folder card
            // PCSX2 holds while it runs says so once.
            var file = input.FileName ?? (input.CardName ?? input.Name) + OplExtension;
            var empty = read.InUse ? new CardEmpty(CardEmptyKind.CantRead, CardTexts.Pcsx2UsingCardCard)
                : read.ForNow ? new CardEmpty(CardEmptyKind.CantReadNow, CardTexts.CantReadNowCard)
                : new CardEmpty(CardEmptyKind.CantReadImage, CardTexts.CantReadImage(file));

            // M9 has Back up the whole card once, on its empty state, never also as the heading's link.
            List<CardCommandState> shown = empty.Kind == CardEmptyKind.CantReadImage ? [.. links.Where(link => link.Command != CardCommand.BackUpWholeCard)] : links;
            return new CardPaneView(heading, lead, false, tip, shown, empty, menu);
        }

        // While PCSX2 runs, its warning stands for the line of a card in its slots (M12), as one in no slot is changed then;
        // a folder card holding more than one game sees says what it holds in all.
        var running = Holds(input);
        var line = read.Unlisted ? CardTexts.HeadingLineUnlisted(lead, SizeMb(read))
            : read.OnThisPcKb is { } all
            ? CardTexts.HeadingLine(lead, read.Saves.Count, null, null) + " · " + CardTexts.FolderCardInAll(all)
            : CardTexts.HeadingLine(lead, read.Saves.Count, read.FreeKb, read.TotalKb);
        return new CardPaneView(
            heading,
            running ? CardTexts.Pcsx2RunningLine : line,
            running,
            tip,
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
            return new CardPaneView(heading, CardTexts.Reading, false, null, [new CardCommandState(CardCommand.OpenFolder, CardTexts.OpenFolderLink, CardTexts.OpenFolderTip, false, CardTexts.Reading)], null, []);
        }

        return new CardPaneView(
            heading,
            CardTexts.BackupsLine(totals.Saves, totals.Backups, totals.Bytes, input.FolderShown, input.WholeCards),
            false,
            null,
            [new CardCommandState(CardCommand.OpenFolder, CardTexts.OpenFolderLink, CardTexts.OpenFolderTip, true, null)],
            null,
            []);
    }

    // A whole-card backup: when and why it was made, with Put it back… where it is offered, Show in folder and Delete this backup…; one that doesn't read as a
    // card (a file kept as it was, or one changed or deleted outside Loadout) says so under its heading.
    private static CardPaneView WholeCard(CardPaneInput input)
    {
        var record = input.WholeCard ?? throw new ArgumentException("A whole-card backup is shown with its record.", nameof(input));
        var show = new CardCommandState(CardCommand.ShowInFolder, CardTexts.ShowInFolderLink, CardTexts.OpenFolderTip, true, null);
        var delete = new CardCommandState(CardCommand.DeleteThisBackup, CardTexts.DeleteThisBackupLink, null, input.Busy is null, input.Busy);
        var unread = input.Read is not { State: not CardState.Ready } read ? null
            : record.IsRaw ? new CardEmpty(CardEmptyKind.RawBackup, CardTexts.RawBackupCard)
            : new CardEmpty(CardEmptyKind.CantReadBackup, CardTexts.CantReadBackupCard(read.Problem ?? CardTexts.CantBeRead));

        var putBack = PutCardBack(input, record);

        // A raw one has Show in folder once, on its empty state, as M9 has its button.
        return new CardPaneView(
            CardTexts.Heading(input.Name),
            CardTexts.WholeCardLine(record.Made, input.Read?.Unlisted == true ? null : record.SavesShown, record.Reason, record.Source.Ps2Of(input.Several)),
            false,
            input.RowTip,
            unread?.Kind == CardEmptyKind.RawBackup ? [.. putBack, delete] : [.. putBack, show, delete],
            unread,
            [.. putBack, show with { Label = CardTexts.ShowInFolderItem }, delete with { Label = CardTexts.DeleteThisBackupItem }]);
    }

    /// <summary>True for a card Delete this card… is for: OPL's on the hard disk of a PS2 Loadout can tell from another.</summary>
    public static bool CanDelete(ICard? card) => card is { Kind: CardKind.OplOnHdd } && !CardActions.UnknownPs2(card);

    /// <summary>True for a whole-card backup of OPL's card that isn't on the PS2 connected to any more, by what is listed there.</summary>
    public static bool IsGone(CardPaneInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input.WholeCard is { } record && Listed(input, record) is { } there && there.All(card => card.Missing);
    }

    // Put it back…, on a backup of OPL's card on the PS2's hard disk, whatever made it: none while a card of its name is there, or
    // once it was refused as it can't work. Off while PS2 Setup runs something; for a name Loadout Bay makes no file of, whatever
    // is connected; without the PS2 the card was on, or with its cards not listed; with a change to the card that didn't finish,
    // whose record lists it still; and while the saves folder can't be opened (M20).
    private static CardCommandState[] PutCardBack(CardPaneInput input, WholeCardRecord record)
    {
        var there = Listed(input, record);
        if (OplCardBack.Of(record) is not { } back || input.PutBackRefused || there?.Any(card => !card.Missing) == true)
        {
            return [];
        }

        var reason = input.Busy
            ?? (!back.CanBeMade ? CardTexts.PutCardBackName
            : input.Ps2 == Ps2Shown.NeedsNewerBay ? OplHddCard.TooOld
            : there is null ? CardTexts.PutCardBackConnect
            : there.Count > 0 ? CardTexts.DeleteCardChangeFirst(wayOut: false)
            : input.SavesFolderProblem is not null ? CardTexts.NoSavesFolder
            : null);
        return [new CardCommandState(CardCommand.PutCardBack, CardTexts.PutCardBackItem, CardTexts.PutCardBackTip, reason is null, reason)];
    }

    // The cards listed under the name of a backup's card, in any case, as Put it back looks for them; null when that isn't known:
    // for a backup of another kind of card, without the PS2 it was on, or with its cards not listed.
    private static List<OplCardShown>? Listed(CardPaneInput input, WholeCardRecord record) =>
        record.Source.OplCardName is { } name && input.OplCards is { } here && CardActions.IsGoneFrom(record.Source, here.ConsoleKey, oplListed: true)
            ? [.. here.Cards.Where(card => string.Equals(card.Name, name, StringComparison.OrdinalIgnoreCase))]
            : null;

    // A card's size as its name has it, "8 MB", by its room when empty; null while that isn't known.
    private static int? SizeMb(CardRead read) => read.TotalKb is { } total ? CardRoom.SizeMb(total) : null;

    // An empty state that names the card itself: no heading, no links.
    private static CardPaneView Alone(CardEmpty empty, IReadOnlyList<CardCommandState> menu) =>
        new(string.Empty, string.Empty, false, null, [], empty, menu);

    // Back up the whole card, labelled as the menu's item: off while the card is read, for OPL's card that only a record
    // lists, for a memory card that holds nothing Loadout reads (a card image that can't be read is copied as it is), for a
    // folder card PCSX2 holds while it runs, with M12's reason, and while the saves folder can't be opened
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

        // A card image that isn't a card is kept as its raw file, which PCSX2 can't use.
        var tip = input.Kind != CardItemKind.MemoryCard && input.Read is { State: CardState.CantRead, InUse: false, ForNow: false } ? CardTexts.BackUpRawFileTip : CardTexts.BackUpWholeCardTip;
        return new CardCommandState(CardCommand.BackUpWholeCard, CardTexts.BackUpWholeCardItem, tip, reason is null, reason);
    }

    // M7, whose one button is Format…: where the rules keep it off, that stands under the headline in place of "Format it…", as nothing else on the page
    // says it. Not while the page only waits for a job.
    private static CardEmpty NotFormatted(CardPaneInput input, SetupCard card) =>
        new(CardEmptyKind.NotFormatted, input.Busy is null && Format(input).Reason is { } why ? card with { Detail = why } : card);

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

        return new CardCommandState(CardCommand.Format, CardTexts.FormatItem, CardTexts.FormatTip, reason is null, reason) { StartsGroup = true };
    }

    // Delete this card…, labelled as the menu's item: off while PS2 Setup runs something; with a change to the card that didn't
    // finish, its way out first; while the card or the games are read, or the games couldn't be; on a PS2 Loadout can't tell, as a
    // delete cut short there couldn't be finished; and while the saves folder can't be opened (M20), but for an empty card, which
    // isn't backed up; and while it isn't known which partition OPL uses. Never off for a card only read for its file's name or its files that don't add up, or one that can't be
    // read: such leftovers are what it was made for. One game whose settings can't be read doesn't turn it off; the question says so.
    private static CardCommandState DeleteCard(CardPaneInput input)
    {
        var reason = input.Busy
            ?? (input.Missing || input.Read?.ReadOnlyReason == CardTexts.DriveNotPutRight ? CardTexts.DeleteCardChangeFirst(input.WayOut)
            : input.Read is { WaitsForOpl: true } held ? held.ReadOnlyReason
            : input.Read is not { } read || (input.GamesReading && input.Use is not { Known: true }) ? CardTexts.Reading
            : input.Use is not { Known: true } ? CardTexts.DeleteCardGamesUnread
            : input.Card is { } card && CardActions.UnknownPs2(card) ? CardTexts.UnknownPs2(Sentence(input))
            : input.SavesFolderProblem is not null && !read.IsEmpty ? CardTexts.NoSavesFolder
            : null);
        return new CardCommandState(CardCommand.DeleteCard, CardTexts.DeleteCardItem, CardTexts.DeleteCardTip, reason is null, reason);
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
    // closed. As the card's read found it, which asks PCSX2's settings again, not as the list found it, so
    // the pane and the toolbar agree after a slot change; a fact of the read, whatever
    // lasting reason it has first, so a held card is never offered Format….
    private static bool Holds(CardPaneInput input) => input.Read?.Pcsx2Holds == true;

    // The card in a sentence: "memory card 2".
    private static string Sentence(CardPaneInput input) => input.Card?.Source.SentenceName ?? input.Name;
}
