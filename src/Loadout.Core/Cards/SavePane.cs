using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>Which of the toolbar's three layouts shows, or none.</summary>
public enum SaveToolbarLayout
{
    /// <summary>No toolbar: "The PS2", or an empty state that stands for the card.</summary>
    None,

    /// <summary>Any card: Back up, Copy to…, Restore…, Delete…, and Add from a file… at the right.</summary>
    Card,

    /// <summary>Backups on this PC: Restore…, Copy to…, Delete backups….</summary>
    Backups,

    /// <summary>A whole-card backup: Copy to….</summary>
    WholeCard,
}

/// <summary>
/// The toolbar under the card's heading: its layout, the buttons at its left, the one at its right (Add from a file…, a
/// card's only), each with whether it is on and why not, and its middle: the selection's count, or why a button is off, in
/// AppWarn when <see cref="MiddleIsWarn"/> (the whole card can't be changed).
/// </summary>
public sealed record SaveToolbarView(
    SaveToolbarLayout Layout,
    IReadOnlyList<CardCommandState> Left,
    CardCommandState? Right,
    string? Middle,
    bool MiddleIsWarn)
{
    /// <summary>
    /// True when <see cref="Middle"/> is a reason, which shows on a line of its own under the toolbar, at full width; false for
    /// the count, which stays in the toolbar.
    /// </summary>
    public bool MiddleIsReason { get; init; }

    /// <summary>
    /// On a memory card with a change that didn't finish and waits, the line under the toolbar, in AppWarn, that says which one the
    /// heading's "Leave it as it is…" is of; null for none.
    /// </summary>
    public string? Note { get; init; }
}

/// <summary>What SAVE DETAILS shows.</summary>
public enum SaveDetailsKind
{
    /// <summary>No save selected.</summary>
    None,

    /// <summary>One save.</summary>
    One,

    /// <summary>One locked row.</summary>
    Locked,

    /// <summary>Several saves.</summary>
    Several,
}

/// <summary>
/// SAVE DETAILS: what it shows, the title's first line (the count and KB with several), its
/// second line, the muted lines under them, a locked row's reason in full, the background colours of the save's
/// <c>icon.sys</c> behind its icon (null without one), and whether "Show the backups" and "Restore…" show.
/// </summary>
public sealed record SaveDetailsView(
    SaveDetailsKind Kind,
    string Title,
    string? Title2,
    IReadOnlyList<string> Lines,
    string? Reason,
    IconSys? Sys,
    bool ShowsBackups,
    bool ShowsRestore)
{
    /// <summary>
    /// The lines in a low window (<see cref="SaveDetailsRoom"/>), the first of them its name on one line: of a save on a card, its folder
    /// (the list has its size and time) and its backups before its game, as three fit without scrolling.
    /// </summary>
    public IReadOnlyList<string> Low { get; init; } = [];

    /// <summary>
    /// What stands at the left: the save's icon over its background once the icon is there, and until then, and when it never
    /// comes, the plain card icon, as in the list; the background is never shown alone, as its four colours look like a picture
    /// that didn't come out.
    /// </summary>
    public SaveDetailsPicture PictureWith(bool iconThere) =>
        Kind is not (SaveDetailsKind.One or SaveDetailsKind.Locked) ? SaveDetailsPicture.None
        : iconThere ? SaveDetailsPicture.Icon
        : SaveDetailsPicture.PlainCard;
}

/// <summary>
/// SAVE DETAILS in a low window: lower than <see cref="LowWindow"/>, it is <see cref="LowHeight"/>
/// high, with no heading and no picture, so the list above keeps room for saves; by the window's height alone, never by what is
/// selected, so the list never moves.
/// </summary>
public static class SaveDetailsRoom
{
    /// <summary>A window lower than this has the low panel.</summary>
    public const double LowWindow = 800;

    /// <summary>The panel's height.</summary>
    public const double Height = 200;

    /// <summary>Its height in a low window: three lines of text.</summary>
    public const double LowHeight = 96;

    /// <summary>Between it and the list.</summary>
    public const double Gap = 12;

    /// <summary>The panel's most room with the gap, by the window's height: it gives way only where the list would show fewer than three saves.</summary>
    public const double Room = Height + Gap;

    /// <summary>The same in a low window.</summary>
    public const double LowRoom = LowHeight + Gap;

    /// <summary>The list's least room in a low window: its headers and three of its low rows, 38 each on screen (small fixes 7, with news over the tab).</summary>
    public const double LowList = 34 + (3 * (LowRow + 1));

    /// <summary>The least height of a save's row in a low window, whose cover is smaller; two lines of text take no more.</summary>
    public const double LowRow = 37;

    /// <summary>True for a window this high, to the nearest pixel, as Windows' own rounding at 125 % or 175 % never makes one of 800 low.</summary>
    public static bool IsLow(double windowHeight) => Math.Round(windowHeight) < LowWindow;
}

/// <summary>What SAVE DETAILS shows at its left (<see cref="SaveDetailsView.PictureWith"/>).</summary>
public enum SaveDetailsPicture
{
    /// <summary>Nothing: no save selected, or several.</summary>
    None,

    /// <summary>The plain card icon, over no colours.</summary>
    PlainCard,

    /// <summary>The save's icon over the background its <c>icon.sys</c> gives.</summary>
    Icon,
}

/// <summary>Everything the toolbar and SAVE DETAILS are shown from (<see cref="SavePane.Of"/>).</summary>
public sealed record SavePaneInput
{
    /// <summary>What the selected card is.</summary>
    public CardItemKind Kind { get; init; }

    /// <summary>The card; null for Backups on this PC and a card Loadout can't read yet.</summary>
    public ICard? Card { get; init; }

    /// <summary>The card as last read; null while it is read.</summary>
    public CardRead? Read { get; init; }

    /// <summary>The drive an OPL card on a drive is on, or a PCSX2 card's slot, as <see cref="CardActions.Target"/> takes them.</summary>
    public string? Where { get; init; }

    /// <summary>The rows selected, in the list's order.</summary>
    public IReadOnlyList<SaveListRow> Selected { get; init; } = [];

    /// <summary>
    /// With one save of a card selected, its backups from that card (<see cref="SaveBackups.Of"/>, newest first and its first
    /// last); null while they are read.
    /// </summary>
    public IReadOnlyList<SaveBackupRecord>? Backups { get; init; }

    /// <summary>Why the saves folder can't be opened (M20); null when it can.</summary>
    public string? SavesFolderProblem { get; init; }

    /// <summary>
    /// Why every button is off while PS2 Setup runs something (a card job, M22; a read; a save): <see cref="CardTexts.WaitForPage"/>;
    /// null while it runs nothing.
    /// </summary>
    public string? Busy { get; init; }

    /// <summary>True for OPL's card on the PS2's hard disk that only an open record of a change that didn't finish lists (C15-3).</summary>
    public bool Missing { get; init; }

    /// <summary>Loadout's title for a disc ID.</summary>
    public Func<DiscId, string?> TitleOf { get; init; } = _ => null;

    /// <summary>The PS2s Loadout knows, which a backup's card is then named with; null for one alone.</summary>
    public SeveralPs2s? Several { get; init; }

    /// <summary>On a memory card, the records of its changes that didn't finish and wait, for which its heading has the way out (<see cref="CardActions.WaysOutAsync"/>).</summary>
    public IReadOnlyList<CardJobRecord> Waiting { get; init; } = [];
}

/// <summary>The toolbar and SAVE DETAILS of the card selected.</summary>
public sealed record SavePaneView(SaveToolbarView Toolbar, SaveDetailsView Details)
{
    /// <summary>
    /// The items of the save list's right-click menu that have no button in the toolbar, as they are extras:
    /// Export…, and with one save selected that has backups, Keep a backup…, each with whether it is on and
    /// why not.
    /// </summary>
    public IReadOnlyList<CardCommandState> MenuOnly { get; init; } = [];
}

/// <summary>
/// The selected card's toolbar and SAVE DETAILS: plain buttons, disabled and never
/// hidden, each off with its reason, and the middle's count or the reason a button is off as
/// <see cref="CardActions.ToolbarReason(CardTarget, IReadOnlyList{SaveRow}, string?, Func{DiscId, string?})"/> gives it;
/// SAVE DETAILS for one save, a locked row, several, none, and a save of Backups on this PC.
/// </summary>
public static class SavePane
{
    private static readonly SaveToolbarView NoToolbar = new(SaveToolbarLayout.None, [], null, null, false);

    private static readonly SaveDetailsView NoneSelected = new(SaveDetailsKind.None, string.Empty, null, [CardTexts.DetailsNone], null, null, false, false) { Low = [CardTexts.DetailsNone] };

    /// <summary>
    /// The toolbar and SAVE DETAILS, from what is known of the card and the rows selected. Any card: Back up, Copy to…,
    /// Restore… and Delete… on the selection, off without one, and Add from a file… at the right; while the card is read,
    /// all off ("Reading…"); none while it isn't ready (M5 to M9). Backups on this PC: Restore…, Copy to…, Delete backups….
    /// A whole-card backup: Copy to…. Each button is off with its reason, the middle as
    /// <see cref="CardActions.ToolbarReason(CardTarget, IReadOnlyList{SaveRow}, string?, Func{DiscId, string?})"/> gives it,
    /// else the count of several selected ("2 selected · 596 KB", "2 selected" on a backup).
    /// </summary>
    public static SavePaneView Of(SavePaneInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        // Backups of this card under its folder's name are of the other save of that name.
        if (input.Selected is [{ Row.SharesName: true }])
        {
            input = input with { Backups = [] };
        }

        var view = input.Kind switch
        {
            CardItemKind.Backups => new SavePaneView(BackupsToolbar(input), BackupsDetails(input)),
            CardItemKind.MemoryCard or CardItemKind.OplOnHdd or CardItemKind.OplOnDrive or CardItemKind.Pcsx2 or CardItemKind.WholeCard
                when input.Card is not null && input.Read is not { State: not CardState.Ready } => new(CardToolbar(input), CardDetails(input)),
            _ => new(NoToolbar, NoneSelected),
        };
        return view.Toolbar.Layout == SaveToolbarLayout.None ? view : view with { MenuOnly = [Export(input, view.Toolbar), .. Keep(input), .. InFiles(input)] };
    }

    // Show in Files: the save selected on a memory card in the PS2; on OPL's game card on its hard disk the card, as its saves are in that one file.
    private static CardCommandState[] InFiles(SavePaneInput input) =>
        input is { Kind: CardItemKind.OplOnHdd, Missing: false, Card: not null } or { Kind: CardItemKind.MemoryCard, Card: not null, Selected: [{ Row: not null }] }
            ? [new CardCommandState(CardCommand.ShowInFiles, CardTexts.ShowInFilesItem, CardTexts.ShowInFilesTip, true, null)] : [];

    // Keep a backup…, in the list's right-click menu alone: with one save of Backups on this PC selected, or one of a card that
    // has backups from that card; off while a job runs, and with why when none of them can be kept for good.
    private static CardCommandState[] Keep(SavePaneInput input)
    {
        var (has, off) = input.Selected switch
        {
            [{ Backup: { } save }] => (true, save.KeepOff),
            [{ Row: not null }] when input.Kind != CardItemKind.WholeCard && input.Card is { } card && input.Backups is { Count: > 0 } backups => (true, CardActions.KeepOff(backups, card.Source)),
            _ => (false, null),
        };
        return has ? [Button(CardCommand.KeepBackup, false, input.Busy ?? off)] : [];
    }

    // Export…, in the list's right-click menu alone: on and off as Back up is, with its reason, as it reads the card the same
    // way; on a list without Back up (Backups on this PC, a whole-card backup), on with a selection while no job runs.
    private static CardCommandState Export(SavePaneInput input, SaveToolbarView toolbar) =>
        toolbar.Left.FirstOrDefault(button => button.Command == CardCommand.BackUp) is { } backUp
            ? backUp with { Command = CardCommand.Export, Label = CardTexts.ExportItem, Tip = CardTexts.ExportTip }
            : input.Kind == CardItemKind.WholeCard && input.Read is null ? Off(CardCommand.Export, CardTexts.Reading)
            : Button(CardCommand.Export, input.Selected.Count == 0, input.Busy);

    // Any card's toolbar, or a whole-card backup's.
    private static SaveToolbarView CardToolbar(SavePaneInput input)
    {
        var whole = input.Kind == CardItemKind.WholeCard;
        var layout = whole ? SaveToolbarLayout.WholeCard : SaveToolbarLayout.Card;
        if (input.Missing || input.Read is null)
        {
            // While the card is read, or OPL's card that a change that didn't finish left out of its folder: all off.
            var why = input.Missing ? CardTexts.DriveNotPutRight : CardTexts.Reading;
            var off = whole ? [Off(CardCommand.CopyTo, why)]
                : new[] { CardCommand.BackUp, CardCommand.CopyTo, CardCommand.Restore, CardCommand.Delete }.Select(command => Off(command, why)).ToList();
            return new SaveToolbarView(layout, off, whole ? null : Off(CardCommand.AddFromFile, why), input.Missing ? why : null, input.Missing) { MiddleIsReason = input.Missing };
        }

        var read = input.Read;

        var selected = input.Selected.Select(row => row.Row).OfType<SaveRow>().ToList();
        var target = CardActions.Target(input.Card!, read, [], input.Where);
        var middle = CardActions.ToolbarReason(target, selected, input.SavesFolderProblem, input.TitleOf);
        var none = selected.Count == 0;
        var locked = input.Selected.FirstOrDefault(row => row.IsLocked) is { } lockedRow ? CardTexts.LockedSelected(lockedRow.Name) : null;
        // While PS2 Setup runs something (a card job, M22), every button is off with why, before any reason of the card's.
        var busy = input.Busy;
        if (whole)
        {
            return new SaveToolbarView(layout, [Button(CardCommand.CopyTo, none, busy ?? locked)], null, middle ?? Several(input.Selected, kb: false), false) { MiddleIsReason = middle is not null };
        }

        // Why the whole card can't be changed now: the card's own reason, else a saves backups folder that
        // can't be used (M20), as each action that changes the card backs up first. Delete…'s reason is the middle's, in
        // ToolbarReason's one order (the card, M20, a locked row, a save Loadout can't delete, a folder another tab owns).
        var wholeCard = CardActions.ToolbarReason(target, [], input.SavesFolderProblem, input.TitleOf);
        var folder = input.SavesFolderProblem is null ? null : CardTexts.NoSavesFolder;

        // Restore… goes by one save's backups: off with no reason while they are read.
        var restore = busy ?? wholeCard ?? locked
            ?? (selected.Count > 1 ? CardTexts.RestoreOneSave
            : none || input.Backups is null || Differs(selected[0], input.Backups) ? null
            : input.Backups.Count == 0 ? CardTexts.RestoreNoBackup
            : OnlyIncomplete(selected[0], input.Backups) is > 0 and var marked ? CardTexts.RestoreOnlyIncomplete(marked)
            : CardTexts.RestoreNoneDiffers);

        // M12's line under PCSX2's card's heading says it already, and the list of a damaged card without saves that its files don't add up:
        // the middle leaves it out, the buttons keep it (Top 5).
        var shown = (read.Pcsx2Holds && middle == CardTexts.Pcsx2Running) || (read.Unlisted && middle == CardTexts.FilesDontAddUp) ? null : middle;
        return new SaveToolbarView(
            layout,
            [
                Button(CardCommand.BackUp, none, busy ?? folder),
                Button(CardCommand.CopyTo, none, busy ?? locked),
                Button(CardCommand.Restore, none || (restore is null && input.Backups is null), restore),
                Button(CardCommand.Delete, none, busy ?? middle),
            ],
            Button(CardCommand.AddFromFile, false, busy ?? wholeCard),
            shown ?? Several(input.Selected, kb: true),
            shown is not null && shown == wholeCard)
        {
            MiddleIsReason = shown is not null,
            Note = Waits(input.Waiting),
        };
    }

    // The changes of a memory card that wait, as the line under the toolbar names them: each save once, a format alone, as it erases all.
    private static string? Waits(IReadOnlyList<CardJobRecord> waiting) =>
        waiting.Count == 0 ? null
        : CardTexts.ChangesWait([.. waiting.Select(job => job.Title).Distinct(StringComparer.Ordinal)], waiting.Any(job => job.Kind == CardJobKind.FormatRealCard));

    // Backups on this PC's toolbar: none while its folder can't be opened (M20 stands for the list).
    private static SaveToolbarView BackupsToolbar(SavePaneInput input)
    {
        if (input.SavesFolderProblem is not null)
        {
            return NoToolbar;
        }

        var saves = input.Selected.Select(row => row.Backup).OfType<BackedUpSave>().ToList();
        var none = saves.Count == 0;
        var locked = CardActions.LockedBackup(saves);
        var busy = input.Busy;
        var restore = busy ?? locked
            ?? (saves.Count > 1 ? CardTexts.RestoreOneSave
            : saves is [{ Source.Kind: CardSourceKind.Unknown }] ? CardTexts.RestoreSourceUnknown

            // An incomplete backup stands for a save only when it has no whole one.
            : saves is [{ Newest.Incomplete: true } part] ? CardTexts.RestoreOnlyIncomplete(part.Count)
            : null);
        return new SaveToolbarView(
            SaveToolbarLayout.Backups,
            [Button(CardCommand.Restore, none, restore), Button(CardCommand.CopyTo, none, busy ?? locked), Button(CardCommand.DeleteBackups, none, busy)],
            null,
            CardActions.ToolbarReason(saves, input.SavesFolderProblem) ?? Several(input.Selected, kb: false),
            false)
        {
            MiddleIsReason = CardActions.ToolbarReason(saves, input.SavesFolderProblem) is not null,
        };
    }

    // SAVE DETAILS of a card's saves, or a whole-card backup's.
    private static SaveDetailsView CardDetails(SavePaneInput input)
    {
        switch (input.Selected)
        {
            case []:
                return NoneSelected;
            case [var one] when one.Row is { } row:
                var (title, title2) = row.Sys is { Line1.Length: > 0 } sys ? (sys.Line1, sys.Line2.Length > 0 ? sys.Line2 : null) : (one.Name, (string?)null);

                // "Back up makes one" only where it is so: not on a whole-card backup, nor while the saves folder can't be
                // used (M20), nor for the second save of one folder name, which Loadout can't read; a locked row too, as Back up
                // works on it. A newest backup of a save known to be incomplete says so (I1).
                var canBackUp = input.Kind != CardItemKind.WholeCard && input.SavesFolderProblem is null && !row.SharesName;
                var newest = input.Backups?.MaxBy(backup => backup.Made);
                var backups = input.Backups is { } list
                    ? CardTexts.DetailsBackups(list.Count, newest?.Saved, canBackUp, newest?.Incomplete == true)
                    : null;
                if (one.IsLocked)
                {
                    return new SaveDetailsView(SaveDetailsKind.Locked, title, title2, Lines(backups), one.Lock?.Details, row.Sys, input.Backups is { Count: > 0 }, false)
                    {
                        Low = Lines(one.Name, one.Lock?.Details, backups),
                    };
                }

                var differs = input.Kind != CardItemKind.WholeCard && input.Backups is { } known && Differs(row, known);
                var game = Game(one, input.TitleOf);
                var size = CardTexts.DetailsSize(row.Kb, row.Modified, row.Folder);
                return new SaveDetailsView(
                    SaveDetailsKind.One,
                    title,
                    title2,
                    Lines(game, size, backups),
                    null,
                    row.Sys,
                    input.Backups is { Count: > 0 },
                    differs)
                {
                    Low = Lines(one.Name, CardTexts.DetailsFolder(row.Folder), backups, game),
                };
            default:
                var locked = input.Selected.Any(row => row.IsLocked);
                var work = input.Kind == CardItemKind.WholeCard
                    ? (locked ? CardTexts.DetailsSeveralLockedWhole : CardTexts.DetailsSeveralWorkWhole)
                    : (locked ? CardTexts.DetailsSeveralLocked : CardTexts.DetailsSeveralWork);
                var several = CardTexts.DetailsSeveral(input.Selected.Count, input.Selected.Sum(row => row.Kb));
                return new SaveDetailsView(SaveDetailsKind.Several, several, null, [work], null, null, false, false) { Low = [several, work] };
        }
    }

    // SAVE DETAILS of Backups on this PC: where a save came from in place of its folder line.
    private static SaveDetailsView BackupsDetails(SavePaneInput input)
    {
        switch (input.Selected)
        {
            case []:
                return NoneSelected;
            case [var one] when one.Backup is { } save:
                var (game, from) = (Game(one, input.TitleOf), CardTexts.DetailsFrom(save.Source, input.Several));
                var backups = CardTexts.DetailsBackups(save.Count, save.Newest.Saved, newestIncomplete: save.Newest.Incomplete);
                var why = one.IsLocked && CardRules.LeftOutOfBackup(save.Folder) is { } leftOut ? CardTexts.LeftOutReason(leftOut) : null;
                return new SaveDetailsView(
                    one.IsLocked ? SaveDetailsKind.Locked : SaveDetailsKind.One,
                    save.Title,
                    null,
                    Lines(game, from, backups),
                    why,
                    null,
                    true,
                    !one.IsLocked && save.Source.Kind != CardSourceKind.Unknown && !save.Newest.Incomplete)
                {
                    Low = Lines(save.Title, why, from, backups, game),
                };
            default:
                var (several, work) = (
                    CardTexts.DetailsSeveral(input.Selected.Count, input.Selected.Sum(row => row.Kb)),
                    input.Selected.Any(row => row.IsLocked) ? CardTexts.DetailsSeveralLockedBackups : CardTexts.DetailsSeveralWorkBackups);
                return new SaveDetailsView(SaveDetailsKind.Several, several, null, [work], null, null, false, false) { Low = [several, work] };
        }
    }

    // True when a backup of the save may go back: one whose file still holds what it recorded, of a save not known to be
    // incomplete, and that isn't the save on the card. A save without a
    // hash (a real card's) can't be told by its saved time and size alone, as a save replaced by one of other bytes may keep
    // both (G6): Restore… reads it before it judges (CardActions.PlanRestoreAsync).
    private static bool Differs(SaveRow row, IReadOnlyList<SaveBackupRecord> backups) =>
        backups.Any(backup => backup is { Usable: true, Incomplete: false } && (row.ContentHash is null || !CardActions.IsOnCard(row, backup)));

    // How many backups differ from the save on the card, as far as it can be told, but are of a save known to be incomplete.
    private static int OnlyIncomplete(SaveRow row, IReadOnlyList<SaveBackupRecord> backups) =>
        backups.Count(backup => backup is { Usable: true, Incomplete: true } && !CardActions.IsOnCard(row, backup));

    // "Kingdom Hearts II · SLUS-21005", when Loadout knows the game of the disc ID in the folder's name.
    private static string? Game(SaveListRow row, Func<DiscId, string?> titleOf) =>
        row.Disc is { } disc && titleOf(disc) is { Length: > 0 } title ? CardTexts.DetailsGame(title, disc.Canonical) : null;

    private static List<string> Lines(params string?[] lines) => [.. lines.OfType<string>()];

    // "2 selected · 596 KB" with more than one selected ("2 selected" on a backup); null otherwise.
    private static string? Several(IReadOnlyList<SaveListRow> selected, bool kb) =>
        selected.Count > 1 ? CardTexts.Selected(selected.Count, kb ? selected.Sum(row => row.Kb) : null) : null;

    // A toolbar button with its label and tooltip: off without a selection (no reason then) or with a reason.
    private static CardCommandState Button(CardCommand command, bool none, string? reason)
    {
        var (label, tip) = Texts(command);
        return new CardCommandState(command, label, tip, !none && reason is null, none ? null : reason);
    }

    private static CardCommandState Off(CardCommand command, string reason)
    {
        var (label, tip) = Texts(command);
        return new CardCommandState(command, label, tip, false, reason);
    }

    private static (string Label, string? Tip) Texts(CardCommand command) => command switch
    {
        CardCommand.BackUp => (CardTexts.BackUpButton, CardTexts.BackUpTip),
        CardCommand.CopyTo => (CardTexts.CopyToButton, CardTexts.CopyToTip),
        CardCommand.Restore => (CardTexts.RestoreButton, CardTexts.RestoreTip),
        CardCommand.Delete => (CardTexts.DeleteButton, CardTexts.DeleteTip),
        CardCommand.AddFromFile => (CardTexts.AddButton, CardTexts.AddTip),
        CardCommand.DeleteBackups => (CardTexts.DeleteBackupsButton, CardTexts.DeleteBackupsTip),
        CardCommand.Export => (CardTexts.ExportItem, CardTexts.ExportTip),
        CardCommand.KeepBackup => (CardTexts.KeepItem, CardTexts.KeepTip),
        _ => throw new ArgumentOutOfRangeException(nameof(command), command, "Not a button of the toolbar."),
    };
}
