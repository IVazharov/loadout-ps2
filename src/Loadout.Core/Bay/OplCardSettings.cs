using System.Text;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Library;
using Loadout.Vmc;

namespace Loadout.Bay;

/// <summary>
/// A settings file in OPL's CFG folder that names one of OPL's game cards: the file's name (<c>SLUS_210.05.cfg</c>, or the one OPL
/// opens for a game whose header says it otherwise, <see cref="OplGameSettings.FileOf"/>), the slots it names the card in (0 for slot 1, 1 for slot 2), and its installed game's title, null for a game no longer installed, whose
/// settings the user left on the PS2.
/// </summary>
public sealed record OplCardNamed(string File, IReadOnlyList<int> Slots, string? Title);

/// <summary>
/// What taking a card out of a settings file changes, for Put it back: the file as it was, and as it is left, null where
/// nothing but the card's line was in it, so it is deleted, as OPL reads a missing file the same way.
/// </summary>
public sealed record OplCardSettingsChange(string File, IReadOnlyList<int> Slots, string? Title, byte[] Before, byte[]? After);

/// <summary>
/// Who names one of OPL's game cards now, by OPL's own files: the installed games and the slots, the titles of those whose
/// settings can't be read, every settings file that names it, and what taking its line out of each changes.
/// </summary>
public sealed record OplCardNaming(CardUse Use, IReadOnlyList<OplCardNamed> Files, IReadOnlyList<OplCardSettingsChange> Changes);

/// <summary>
/// What Put it back finds of the games that used a deleted card: the installed one, by title, whose settings name another card now
/// (<paramref name="OtherCard"/>); the users that can use the card again (<paramref name="Again"/>), their games installed and their
/// settings' lines there or to be put back; and the settings files of the installed games (<paramref name="Installed"/>).
/// </summary>
internal sealed record OplCardUsersNow(string? OtherCard, IReadOnlyList<CardUser> Again, IReadOnlySet<string> Installed);

/// <summary>
/// The line of a game's OPL settings that names a memory card, for a card that is deleted (Delete this card…) or put back: read
/// for who uses it, taken out of the slot that names it, and put back, each other line of the file staying as it is, byte for
/// byte. A file that the PS2 doesn't read to its end is never written (<see cref="WholeFile"/>), nor one whose name Loadout Bay
/// makes no file of, such as <c>SLUS_210.05;.cfg</c> (<see cref="OplSettingsFolder"/>): that one is deleted when nothing but the
/// card's line is in it, and else stays as it is, as a settings file that can't be changed. Each call is given OPL's <c>VMC</c>
/// folder, beside which <c>CFG</c> is.
/// </summary>
internal static class OplCardSettings
{
    /// <summary>
    /// With more files than this in OPL's CFG folder, as a pack of settings for every game has thousands of, those of games not
    /// installed are read only when the card is theirs by its name: reading each would take minutes.
    /// </summary>
    internal const int MostRead = 500;

    /// <summary>
    /// Who names the card <paramref name="cardName"/> (its file's name without <c>.bin</c>) now: the PS2's games and each one's
    /// settings read anew over <paramref name="bay"/>, with the settings files of games no longer installed. A settings file the
    /// PS2 can't read to its end gives its game as <see cref="CardUse.Unread"/>, as does a game without a disc ID, or one installed
    /// twice with two settings files, as <see cref="BayMemoryCards.ReadStatusAsync"/> has it; any other failure is thrown.
    /// </summary>
    public static async Task<OplCardNaming> ReadAsync(LoadoutBayClient bay, string vmcFolder, string cardName, CancellationToken ct)
    {
        var rows = (await bay.ListGamesAsync(ct).ConfigureAwait(false)).Select(game => game.ToInstalledGameRow()).Where(row => !row.Incomplete).ToList();
        var games = new Dictionary<string, (DiscId Id, InstalledGameRow Row)>(StringComparer.Ordinal);
        var unread = new List<string>();
        foreach (var row in rows)
        {
            if (OplGameSettings.FileOf(row) is { } file && DiscId.TryParse(row.DiscId, out var id))
            {
                games.TryAdd(file, (id, row));
            }
            else
            {
                unread.Add(CardGames.NameOf(row));
            }
        }

        var twice = games.Values.GroupBy(game => game.Id).Where(copies => copies.Count() > 1).Select(copies => copies.Key).ToHashSet();
        unread.AddRange(games.Values.Where(game => twice.Contains(game.Id)).Select(game => game.Row.Title));

        var folder = await OplSettingsFolder.ListAsync(bay, vmcFolder, ct).ConfigureAwait(false);
        var files = folder.Files;
        var group = CardNames.GroupOf(cardName);
        var known = new List<CardGame>();
        var named = new List<OplCardNamed>();
        var changes = new List<OplCardSettingsChange>();
        foreach (var file in files)
        {
            var installed = games.TryGetValue(file, out var game);
            if (!installed && files.Count > MostRead && !IsOfGroup(file, group))
            {
                continue;
            }

            byte[] content;
            try
            {
                content = await folder.ReadAsync(file, ct).ConfigureAwait(false) ?? [];
            }
            catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusIo)
            {
                if (installed)
                {
                    unread.Add(game.Row.Title);
                }

                continue;
            }

            var settings = OplGameSettings.Parse(content);
            if (installed && !twice.Contains(game.Id))
            {
                known.Add(CardGames.Of(game.Id, game.Row, settings.MemoryCard, settings.MemoryCard2));
            }

            var slots = Slots(settings, cardName);
            if (slots.Count > 0)
            {
                var title = installed ? game.Row.Title : null;
                named.Add(new OplCardNamed(file, slots, title));
                changes.Add(new OplCardSettingsChange(file, slots, title, content, Left(content, slots)));
            }
        }

        // A game without a settings file uses no card.
        var listed = files.ToHashSet(StringComparer.Ordinal);
        known.AddRange(games.Where(game => !listed.Contains(game.Key) && !twice.Contains(game.Value.Id)).Select(game => CardGames.Of(game.Value.Id, game.Value.Row, null, null)));
        return new OplCardNaming(CardUse.Of(cardName, new CardGames(known, [.. unread.Distinct(StringComparer.Ordinal)])), named, changes);
    }

    /// <summary>
    /// Takes the card's line out of each of <paramref name="files"/>, in the slots that name it there still, so it is safe to
    /// repeat. A file the PS2 can't read or write gives its failure, and the others go on, and so does each when their folder can't
    /// be listed; a lost connection throws.
    /// </summary>
    public static async Task<IReadOnlyList<(OplCardNamed File, LoadoutBayException Why)>> TakeOutAsync(
        LoadoutBayClient bay, string vmcFolder, string cardName, IReadOnlyList<OplCardNamed> files, CancellationToken ct)
    {
        var failed = new List<(OplCardNamed File, LoadoutBayException Why)>();
        if (files.Count == 0)
        {
            return failed;
        }

        OplSettingsFolder folder;
        try
        {
            folder = await OplSettingsFolder.ListAsync(bay, vmcFolder, ct).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (ex.Status != 0)
        {
            return [.. files.Select(file => (file, ex))];
        }

        foreach (var file in files)
        {
            try
            {
                if (await folder.ReadAsync(file.File, ct).ConfigureAwait(false) is not { } before)
                {
                    continue;
                }

                var slots = Slots(OplGameSettings.Parse(before), cardName).Where(file.Slots.Contains).ToList();
                if (slots.Count == 0)
                {
                    continue;
                }

                await (Left(before, slots) is { } after ? folder.WriteAsync(file.File, after, ct) : folder.DeleteAsync(file.File, ct)).ConfigureAwait(false);
            }
            catch (LoadoutBayException ex) when (ex.Status != 0)
            {
                failed.Add((file, ex));
            }
        }

        return failed;
    }

    /// <summary>
    /// The games that used the card, before it is put back (<see cref="OplCardUsersNow"/>): an installed game whose settings name
    /// another card now in a slot that named this one; and who of <paramref name="users"/> can use it again: none whose game was
    /// removed since, or whose settings file went since, can't be read now (the card comes back all the same, as it would be kept away for
    /// good by that file), or is one Loadout Bay can't write again.
    /// </summary>
    public static async Task<OplCardUsersNow> LookAsync(
        LoadoutBayClient bay, string vmcFolder, string cardName, IReadOnlyList<CardUser> users, IReadOnlyList<OplCardSettingsChange> changes, CancellationToken ct)
    {
        if (users.Count == 0 && changes.All(change => change.Title is null))
        {
            return new OplCardUsersNow(null, [], new HashSet<string>());
        }

        var installed = (await bay.ListGamesAsync(ct).ConfigureAwait(false))
            .Select(game => game.ToInstalledGameRow())
            .Where(row => !row.Incomplete)
            .Select(OplGameSettings.FileOf)
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        var again = users.Where(user => installed.Any(file => OplGameSettings.IsFileOf(file, user.Id))).ToList();
        var folder = await OplSettingsFolder.ListAsync(bay, vmcFolder, ct).ConfigureAwait(false);
        foreach (var change in changes.Where(change => change.Title is not null))
        {
            byte[]? there;
            var unread = false;
            try
            {
                there = await folder.ReadAsync(change.File, ct).ConfigureAwait(false);
            }
            catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusIo)
            {
                (there, unread) = (null, true);
            }

            if (there is null)
            {
                if (unread || IsGone(change) || !OplSettingsFolder.CanWrite(change.File))
                {
                    again.RemoveAll(user => OplGameSettings.IsFileOf(change.File, user.Id) && change.Slots.Contains(user.Slot));
                }
            }
            else if (installed.Contains(change.File) && change.Slots.Any(slot => CardIn(OplGameSettings.Parse(there), slot) is { } now && !CardNames.IsNamed(now, cardName)))
            {
                return new OplCardUsersNow(change.Title, [], installed);
            }
        }

        return new OplCardUsersNow(null, again, installed);
    }

    /// <summary>
    /// Puts the lines <paramref name="changes"/> took out back: a file as it was left gets its bytes from before; one changed
    /// since gets the card in the slots that name none now, and no other line of it changes; one that went since, as with its game,
    /// stays gone, also one the delete took, as it held the card's line alone, once its game isn't among the <paramref name="installed"/>
    /// games' settings files (<see cref="OplCardUsersNow.Installed"/>). A file the PS2 can't read or write gives its failure, and the others go on; a lost connection throws.
    /// </summary>
    public static async Task<IReadOnlyList<(OplCardNamed File, LoadoutBayException Why)>> PutBackAsync(
        LoadoutBayClient bay, string vmcFolder, string cardName, IReadOnlyList<OplCardSettingsChange> changes, IReadOnlySet<string> installed, CancellationToken ct)
    {
        var failed = new List<(OplCardNamed File, LoadoutBayException Why)>();
        if (changes.Count == 0)
        {
            return failed;
        }

        var folder = await OplSettingsFolder.ListAsync(bay, vmcFolder, ct).ConfigureAwait(false);
        foreach (var change in changes)
        {
            try
            {
                var now = await folder.ReadAsync(change.File, ct).ConfigureAwait(false);
                if (now is null && (IsGone(change) || (change.Title is not null && !installed.Contains(change.File))))
                {
                    continue;
                }

                var asLeft = change.After is null ? now is null : now is not null && now.AsSpan().SequenceEqual(change.After);
                var back = asLeft ? change.Before
                    : change.Slots.Aggregate(now ?? [], (content, slot) => CardIn(OplGameSettings.Parse(content), slot) is null ? With(content, slot, cardName) : content);
                if (now is null || !back.AsSpan().SequenceEqual(now))
                {
                    await folder.WriteAsync(change.File, back, ct).ConfigureAwait(false);
                }
            }
            catch (LoadoutBayException ex) when (ex.Status != 0)
            {
                failed.Add((new OplCardNamed(change.File, change.Slots, change.Title), ex));
            }
        }

        return failed;
    }

    /// <summary>
    /// The file without its line for the card in <paramref name="slot"/>, every other byte as it was, also in a file with other line
    /// ends or bytes that aren't text, and a byte order mark at its start. Each line OPL reads as that slot's goes
    /// (<see cref="OplGameSettings.Sets"/>), also a second one, which names another card: OPL takes the last, so the one left would
    /// set the game to a card it didn't use.
    /// </summary>
    internal static byte[] Without(byte[] content, int slot)
    {
        var mark = content.AsSpan().StartsWith(OplGameSettings.Mark) ? OplGameSettings.Mark.Length : 0;
        var lines = new List<string>();
        for (var at = mark; at < content.Length;)
        {
            var end = Array.IndexOf(content, (byte)'\n', at);
            var next = end < 0 ? content.Length : end + 1;
            lines.Add(Encoding.Latin1.GetString(content, at, next - at));
            at = next;
        }

        var sets = OplGameSettings.Sets(lines, KeyOf(slot));
        return [.. content.AsSpan(0, mark), .. Encoding.Latin1.GetBytes(string.Concat(lines.Where((_, at) => !sets[at])))];
    }

    /// <summary>The file with a line for the card in <paramref name="slot"/> after its others, which stay as they are.</summary>
    internal static byte[] With(byte[] content, int slot, string cardName)
    {
        var line = KeyOf(slot) + "=" + cardName + "\r\n";
        return [.. content, .. Encoding.Latin1.GetBytes(content.Length == 0 || content[^1] == (byte)'\n' ? line : "\r\n" + line)];
    }

    // The file without the card's lines; null where nothing is left: a byte order mark alone is nothing to OPL either.
    private static byte[]? Left(byte[] before, IReadOnlyList<int> slots)
    {
        var after = slots.Aggregate(before, (content, slot) => Without(content, slot));
        return after.Length == 0 || after.AsSpan().SequenceEqual(OplGameSettings.Mark) ? null : after;
    }

    // For a file that isn't there now: true when the delete left it there, so it went since.
    private static bool IsGone(OplCardSettingsChange change) => change.After is not null;

    // Whether a settings file is of the game, or of OPL's group of games that share cards, a card's name says.
    private static bool IsOfGroup(string file, string? group) =>
        CardNames.Same(Path.GetFileNameWithoutExtension(file), group)
        || (OplGameSettings.TryIdOf(file, out var id) && (CardNames.Same(id.OplFileStem, group) || CardNames.Same(OplVmcGroups.GroupOf(id.OplFileStem), group)));

    // A card named in another case than its file counts as named, though the hard disk tells case apart and OPL then finds no card:
    // the safe side, as the game is said to use it, and its line, which asks for a card, goes with the card.
    private static List<int> Slots(OplGameSettings settings, string cardName) => [.. Enumerable.Range(0, 2).Where(slot => CardNames.IsNamed(CardIn(settings, slot), cardName))];

    private static string? CardIn(OplGameSettings settings, int slot) => slot == 0 ? settings.MemoryCard : settings.MemoryCard2;

    private static string KeyOf(int slot) => slot == 0 ? OplGameSettings.MemoryCardKey : OplGameSettings.MemoryCard2Key;
}
