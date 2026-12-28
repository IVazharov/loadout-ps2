using Loadout.Bay;
using Loadout.Core;

namespace Loadout.Cards;

/// <summary>What the save list sorts by: its Name, Size, Saved or Folder column.</summary>
public enum SaveSortKey
{
    Name,

    Size,

    Saved,

    /// <summary>The folder's name, whose column shows once the user shows it.</summary>
    Folder,
}

/// <summary>
/// A row of the save list: its key in the list, the save's folder, its name (line 1) and line 2
/// (null when it says nothing; in AppWarn when <see cref="Line2IsWarn"/>), the KB it takes and their text, when it was saved
/// (UTC) with its text and tooltip, the row's tooltip, whether it is in the LOCKED group, the disc ID its cover is found by,
/// and whether it has a list icon to read (an empty square until it is read); with the save row of a card it is
/// (<see cref="Row"/>, its lock <see cref="Lock"/>), or the save of Backups on this PC (<see cref="Backup"/>).
/// </summary>
public sealed record SaveListRow(
    string Key,
    string Folder,
    string Name,
    string? Line2,
    bool Line2IsWarn,
    int Kb,
    string SizeText,
    DateTime? Saved,
    string SavedText,
    string? SavedTip,
    string Tooltip,
    bool IsLocked,
    DiscId? Disc,
    bool HasIcon)
{
    /// <summary>The save's folder name as SAVE DETAILS shows it (<see cref="BayWire.NameText"/>), which the Folder column holds.</summary>
    public string FolderName => BayWire.NameText(Folder);

    /// <summary>
    /// Loadout's title for the save's disc ID, as line 2 and SAVE DETAILS show it, which the filter box finds the save by too;
    /// null for none.
    /// </summary>
    public string? Game { get; init; }

    /// <summary>The card's save row; null on Backups on this PC.</summary>
    public SaveRow? Row { get; init; }

    /// <summary>The row's lock on its card; null on Backups on this PC.</summary>
    public SaveLock? Lock { get; init; }

    /// <summary>The save of Backups on this PC; null on a card.</summary>
    public BackedUpSave? Backup { get; init; }
}

/// <summary>
/// The save list's rows: each save's name, line 2, size, when it was saved and its tooltips, the
/// locked rows in their own group at the end, sorted by Name, Size or Saved inside each group; and the list's name and
/// empty text.
/// </summary>
public static class SaveList
{
    private const string IconSysName = "icon.sys";

    /// <summary>
    /// The rows of a card as read: line 1 the save's title (<see cref="SaveNames.Title"/>); line 2 a locked row's reason, or
    /// else, in AppWarn, a folder inside it, why it can't be read, that it may be incomplete (<see cref="SaveRow.Incomplete"/>), or a folder
    /// without <c>icon.sys</c> (Corrupted Data), or
    /// else what another tab owns ("OPL's settings"), or else Loadout's title for the disc ID when line 1 doesn't start with
    /// it (<see cref="SaveNames.SecondLine"/>). On a card image (<paramref name="kind"/> not a memory card in the PS2), each
    /// row's tooltip lists its files with their sizes. A card read without facts locks nothing. Each row has a key of its own:
    /// its folder's name, and from the second entry of one name on (a card image can hold two), that name, a '/', which no name on a card
    /// holds, and how many came before it, so such a card is listed as far as it reads; that entry's line 2 says why it can't be read
    /// (<see cref="SaveRow.SharesName"/>).
    /// </summary>
    public static IReadOnlyList<SaveListRow> OfCard(CardRead read, CardKind kind, Func<DiscId, string?> titleOf)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(titleOf);
        var image = kind != CardKind.Ps2Slot;
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var rows = new List<SaveListRow>();
        foreach (var row in read.Saves)
        {
            var before = seen.GetValueOrDefault(row.Folder);
            seen[row.Folder] = before + 1;
            var listed = Row(row, read.Facts, image, titleOf);
            rows.Add(before == 0 ? listed : listed with { Key = row.Folder + "/" + before.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        }

        return rows;
    }

    /// <summary>
    /// The rows of Backups on this PC, one for each save and card it came from, by its newest backup: its title, line 2 where
    /// it came from and how many backups it has ("From memory card 1 · 5 backups"), in the LOCKED group when it is a part no
    /// card takes (<see cref="CardRules.LeftOutOfBackup"/>); <paramref name="titleOf"/> gives its game's title, which the filter
    /// box finds it by. Where Loadout knows <paramref name="several"/> PS2s, line 2 says whose card it is.
    /// </summary>
    public static IReadOnlyList<SaveListRow> OfBackups(IReadOnlyList<BackedUpSave> saves, Func<DiscId, string?>? titleOf = null, SeveralPs2s? several = null)
    {
        ArgumentNullException.ThrowIfNull(saves);
        return
        [
            .. saves.Select(save => new SaveListRow(
                save.Folder + "|" + save.Source.Kind + "|" + save.Source.Key,
                save.Folder,
                save.Title,
                CardTexts.BackupsListLine(save.Source, save.Count, several),
                false,
                save.Newest.Kb,
                CardTexts.Kb(save.Newest.Kb),
                save.Newest.Saved,
                CardTexts.When(save.Newest.Saved),
                CardTexts.When(save.Newest.Saved),
                CardTexts.RowTip(save.Folder, null),
                CardRules.LeftOutOfBackup(save.Folder) is not null,
                save.Newest.Disc ?? SaveNames.DiscIdOf(save.Folder),
                true)
            {
                Backup = save,
                Game = titleOf is not null && (save.Newest.Disc ?? SaveNames.DiscIdOf(save.Folder)) is { } disc ? titleOf(disc) : null,
            }),
        ];
    }

    /// <summary>
    /// The rows sorted by <paramref name="key"/> inside each group, the saves first and the locked rows last: Name by line 1,
    /// whatever its case; Size by the KB; Saved by when, a save without a time first; Folder by its name, whatever its case;
    /// then by name and folder.
    /// </summary>
    public static IReadOnlyList<SaveListRow> Sorted(IEnumerable<SaveListRow> rows, SaveSortKey key, bool descending)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var list = rows.ToList();
        return [.. Group(list.Where(row => !row.IsLocked)), .. Group(list.Where(row => row.IsLocked))];

        IEnumerable<SaveListRow> Group(IEnumerable<SaveListRow> group)
        {
            var sorted = key switch
            {
                SaveSortKey.Size => descending ? group.OrderByDescending(row => row.Kb) : group.OrderBy(row => row.Kb),
                SaveSortKey.Saved => descending ? group.OrderByDescending(row => row.Saved) : group.OrderBy(row => row.Saved),
                SaveSortKey.Folder => descending ? group.OrderByDescending(row => row.FolderName, StringComparer.OrdinalIgnoreCase) : group.OrderBy(row => row.FolderName, StringComparer.OrdinalIgnoreCase),
                _ => descending ? group.OrderByDescending(row => row.Name, StringComparer.OrdinalIgnoreCase) : group.OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase),
            };
            return sorted.ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase).ThenBy(row => row.Key, StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// Whether the filter box shows a row: every word of <paramref name="filter"/> is a part of its title
    /// (line 1, or its game's title), its folder's name as SAVE DETAILS shows it, or its disc ID, by the rule Find a game has too
    /// (<see cref="FindText.Matches"/>). No word shows every row.
    /// </summary>
    public static bool Matches(SaveListRow row, string? filter)
    {
        ArgumentNullException.ThrowIfNull(row);
        return FindText.Matches(filter, row.Disc?.Canonical, row.Name, row.Game, row.FolderName);
    }

    /// <summary>
    /// The list's text while it has no row: a card's "No saves on memory card 2. Copy some here from another card, or choose
    /// Add from a file…", OPL's card that only the record of a change that didn't finish lists (C16-5,
    /// <see cref="CardTexts.MissingCardSaves"/>), Backups on this PC's M23, and a whole-card backup's; a card a job is
    /// <paramref name="writing"/> to says so, never inviting a copy there; and one whose check fails and that lists
    /// none (<paramref name="unlisted"/>, <see cref="CardRead.Unlisted"/>) that its saves can't be listed and what can be done, as far as it
    /// can be deleted (<paramref name="canDelete"/>, <see cref="CardPane.CanDelete"/>), in its backup too.
    /// </summary>
    public static string EmptyText(CardItemKind kind, string sentenceName, bool missing, bool writing = false, bool unlisted = false, bool canDelete = false)
    {
        ArgumentNullException.ThrowIfNull(sentenceName);
        return kind switch
        {
            CardItemKind.Backups => CardTexts.NoBackups,
            CardItemKind.WholeCard => unlisted ? CardTexts.CantListBackup : CardTexts.NoSavesInBackup,
            _ when missing => CardTexts.MissingCardSaves,
            _ when writing => CardTexts.WritingToCard,
            _ when unlisted => CardTexts.CantListCard(canDelete),
            _ => CardTexts.NoSaves(sentenceName),
        };
    }

    /// <summary>
    /// The list's name for a screen reader: "Saves on memory card 1" (<see cref="CardTexts.SavesOn"/>),
    /// <see cref="CardTexts.SavesBackedUp"/>, "Saves in Memory card 1, 27 Nov 2026" (<see cref="CardTexts.SavesIn"/>).
    /// </summary>
    public static string ListName(CardItemKind kind, string sentenceName, string itemName)
    {
        ArgumentNullException.ThrowIfNull(sentenceName);
        ArgumentNullException.ThrowIfNull(itemName);
        return kind switch
        {
            CardItemKind.Backups => CardTexts.SavesBackedUp,
            CardItemKind.WholeCard => CardTexts.SavesIn(itemName),
            _ => CardTexts.SavesOn(sentenceName),
        };
    }

    private static SaveListRow Row(SaveRow row, CardFacts? facts, bool image, Func<DiscId, string?> titleOf)
    {
        // A name Loadout Bay can't take is never shown raw, nor left blank.
        var name = row.Problem == CardTexts.NameUnread && string.IsNullOrWhiteSpace(row.Sys?.Title) ? CardTexts.UnreadName : SaveNames.Title(row, titleOf);
        var disc = SaveNames.DiscIdOf(row.Folder);
        var lockOf = facts is null ? null : CardRules.Lock(facts, row.Folder);
        var locked = lockOf?.Kind == SaveLockKind.Locked;
        (string? Text, bool Warn) line2 =
            locked ? (lockOf!.Line2, false)
            : row.HoldsFolder ? (CardTexts.HoldsFolderLine, true)

            // It says itself that it can't be read.
            : row.SharesName ? (row.Problem, true)
            : row.Problem is { } problem ? (CardTexts.CantBeReadBecause(problem), true)
            : row.Incomplete ? (CardTexts.MayBeIncompleteLine, true)
            : !row.Files.Any(file => file.Name == IconSysName) ? (CardTexts.CorruptedData, true)
            : lockOf?.Kind == SaveLockKind.OtherTab ? (lockOf.Line2, false)
            : (SaveNames.SecondLine(name, disc is { } id ? titleOf(id) : null), false);
        return new SaveListRow(
            row.Folder,
            row.Folder,
            name,
            line2.Text,
            line2.Warn,
            row.Kb,
            CardTexts.Kb(row.Kb),
            row.Modified,
            row.Modified is { } saved ? CardTexts.When(saved) : string.Empty,
            row.Modified is { } time ? CardTexts.When(time) : null,
            CardTexts.RowTip(row.Folder, image ? row.Files : null),
            locked,
            disc,
            SaveIcons.ListIconOf(row) is not null)
        {
            Row = row,
            Lock = lockOf,
            Game = disc is { } game ? titleOf(game) : null,
        };
    }
}
