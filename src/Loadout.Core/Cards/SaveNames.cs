using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>What a save's folder name and title say about its game.</summary>
public static class SaveNames
{
    private const int DiscIdOffset = 2;
    private const int DiscIdLength = 10;

    /// <summary>
    /// The disc ID in a save's folder name, such as <c>SLUS-21005</c> in <c>BASLUS-21005KH2S00</c>: after a <c>B</c> and
    /// a region's letter. Null for any other name.
    /// </summary>
    public static DiscId? DiscIdOf(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return folder.Length >= DiscIdOffset + DiscIdLength
            && folder[0] == 'B'
            && char.IsAsciiLetterUpper(folder[1])
            && DiscId.TryParse(folder.Substring(DiscIdOffset, DiscIdLength), out var discId)
                ? discId
                : null;
    }

    /// <summary>
    /// Loadout's title for a save's second line, or null when there is none or the first line,
    /// <paramref name="title"/>, already starts with it, whatever its case, spaces and signs.
    /// </summary>
    public static string? SecondLine(string title, string? loadoutTitle)
    {
        ArgumentNullException.ThrowIfNull(title);
        return string.IsNullOrWhiteSpace(loadoutTitle)
            || LettersAndDigits(title).StartsWith(LettersAndDigits(loadoutTitle), StringComparison.OrdinalIgnoreCase)
                ? null
                : loadoutTitle;
    }

    /// <summary>
    /// A save row's first line: the title in its <c>icon.sys</c>, else Loadout's title for the disc ID in its folder's name
    /// (<paramref name="titleOf"/>), else the folder's name as a person reads it (<see cref="BayWire.NameText"/>).
    /// </summary>
    public static string Title(IconSys? sys, string folder, Func<DiscId, string?> titleOf)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(titleOf);
        if (!string.IsNullOrWhiteSpace(sys?.Title))
        {
            return sys.Title;
        }

        return DiscIdOf(folder) is { } disc && titleOf(disc) is { } title && !string.IsNullOrWhiteSpace(title) ? title : BayWire.NameText(folder);
    }

    /// <summary>
    /// A save on a card, by its row: its <c>icon.sys</c>' title; else, of one known to be incomplete, the title it had when its change was
    /// cut (<see cref="SaveRow.NotedTitle"/>); else as <see cref="Title(IconSys?, string, Func{DiscId, string?})"/> names it.
    /// </summary>
    public static string Title(SaveRow row, Func<DiscId, string?> titleOf)
    {
        ArgumentNullException.ThrowIfNull(row);
        return string.IsNullOrWhiteSpace(row.Sys?.Title) && !string.IsNullOrWhiteSpace(row.NotedTitle) ? row.NotedTitle : Title(row.Sys, row.Folder, titleOf);
    }

    /// <summary>
    /// Restore…'s name for a save: the title in its <c>icon.sys</c> on the card, or the one it had when its
    /// change was cut (<see cref="SaveRow.NotedTitle"/>); for one not on
    /// the card, the first backup's title (<paramref name="backups"/>, newest first); else Loadout's title for the disc ID in
    /// its folder's name, else the first backup's title other than the folder's name. The folder's name only when none has
    /// another (an incomplete save kept on the card has no <c>icon.sys</c>).
    /// </summary>
    public static string RestoreTitle(SaveRow? row, IReadOnlyList<SaveBackupRecord> backups, Func<DiscId, string?> titleOf)
    {
        ArgumentNullException.ThrowIfNull(backups);
        ArgumentNullException.ThrowIfNull(titleOf);
        if (!string.IsNullOrWhiteSpace(row?.Sys?.Title))
        {
            return row.Sys.Title;
        }

        if (!string.IsNullOrWhiteSpace(row?.NotedTitle))
        {
            return row.NotedTitle;
        }

        var folder = row?.Folder ?? backups[0].Folder;
        var text = BayWire.NameText(folder);
        bool Named(string? title) => !string.IsNullOrWhiteSpace(title) && title != text;
        return row is null && Named(backups[0].Title) ? backups[0].Title
            : DiscIdOf(folder) is { } disc && titleOf(disc) is { } game && Named(game) ? game
            : backups.Select(backup => backup.Title).FirstOrDefault(Named) ?? text;
    }

    private static string LettersAndDigits(string text) => string.Concat(text.Where(char.IsLetterOrDigit));
}
