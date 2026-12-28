using System.Globalization;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Images;
using Loadout.Library;
using Loadout.Persistence;
using Loadout.Vmc;

namespace Loadout.Bay;

public enum MemoryCardState
{
    /// <summary>No card of the game's name in OPL's VMC folder, and its settings name none.</summary>
    None,

    /// <summary>A card of the name OPL would give the game's card is already in the VMC folder.</summary>
    CardThere,

    /// <summary>The game's settings file already names a card in slot 1, and it is in the VMC folder (or its name is one Loadout Bay can't write).</summary>
    SettingsNameACard,

    /// <summary>The game's settings name a card in slot 1 that is not in the VMC folder: a new card of that name takes its place.</summary>
    CardMissing,
}

/// <param name="DiscId">The game's disc ID, canonical.</param>
/// <param name="Card">The card the game gets in slot 1, without <c>.bin</c>: the name OPL would give it, or for <see cref="MemoryCardState.CardMissing"/> the name its settings hold.</param>
/// <param name="SettingsCard">The card the game's settings name, or null.</param>
public sealed record MemoryCardPlan(string DiscId, string Card, MemoryCardState State, string? SettingsCard)
{
    public string FileName => Card + ".bin";
}

/// <summary>What a game's OPL settings say, as <see cref="BayMemoryCards.ReadStatusAsync"/> read them: its memory cards, and its modes and transfer.</summary>
public sealed record GameSettingsRead(MemoryCardStatus Cards, OplModes Opl);

/// <param name="ReplaceExisting">True when the user chose to replace the cards already there with empty ones.</param>
public sealed record MemoryCardRequest(int SizeMegabytes, IReadOnlyList<MemoryCardPlan> Plans, bool ReplaceExisting)
{
    /// <summary>
    /// The cards already there that a new one of <see cref="SizeMegabytes"/> can't replace, as OPL's partition hasn't the room
    /// (<see cref="BayMemoryCards.ReplaceableAsync"/>): never asked about, each stays, with its saves, as its game's, and the result says
    /// why, as where the room runs out at the game's turn.
    /// </summary>
    public IReadOnlySet<string> KeptForRoom { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The PS2 whose cards the plans name and the user was asked about: the install goes to no other. Null where none was asked.</summary>
    public ListedPs2? Ps2 { get; init; }
}

/// <summary>
/// Gives installed games a virtual memory card in OPL's VMC folder, named as OPL names it, and sets it
/// in slot 1 of the game's settings file. A card that is already there may hold saves: it is kept and
/// used unless the user chose to replace it, and a card the settings already name is left alone.
/// </summary>
public static class BayMemoryCards
{
    /// <summary>
    /// As the other, with the PS2 it read them from, and why no card can be given now, null where one can (<see cref="LoadoutBayClient.WhyOplWaitsAsync"/>):
    /// an install then asks nothing about the cards there, and each game's result says why it got none. Told on the same connection.
    /// </summary>
    public static async Task<(IReadOnlyList<MemoryCardPlan> Plans, ListedPs2 Ps2, string? Waits)> PlanWithPs2Async(
        string host, IEnumerable<QueuePreviewItem> items, int port = BayWire.Port, CancellationToken cancellationToken = default)
    {
        using var bay = await LoadoutBayClient.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);

        // What is in the partition at hand tells nothing of the game's card then, and Loadout Bay may not even read it.
        var waits = await bay.WhyOplWaitsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var plans = waits is null ? await PlanAsync(bay, IdsOf(items), cancellationToken).ConfigureAwait(false)
            : [.. IdsOf(items).DistinctBy(id => id.Canonical).Select(id => new MemoryCardPlan(id.Canonical, OplVmcGroups.CardName(id), MemoryCardState.None, null))];
        return (plans, ListedPs2.Of(host, await BayLibrary.ConsoleInfoAsync(bay, cancellationToken).ConfigureAwait(false)), waits);
    }

    private static List<DiscId> IdsOf(IEnumerable<QueuePreviewItem> items) =>
        items.Select(item => DiscId.TryParse(item.DiscId, out var id) ? id : (DiscId?)null).OfType<DiscId>().ToList();

    /// <summary>Reads OPL's VMC folder and the games' settings files over a connection of its own.</summary>
    public static async Task<IReadOnlyList<MemoryCardPlan>> PlanAsync(
        string host, IEnumerable<QueuePreviewItem> items, int port = BayWire.Port, CancellationToken cancellationToken = default)
    {
        using var bay = await LoadoutBayClient.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
        return await PlanAsync(bay, IdsOf(items), cancellationToken).ConfigureAwait(false);
    }

    public static async Task<IReadOnlyList<MemoryCardPlan>> PlanAsync(LoadoutBayClient bay, IReadOnlyList<DiscId> games, CancellationToken cancellationToken = default)
    {
        var cards = (await bay.ListFilesAsync(BayFolder.Vmc, cancellationToken).ConfigureAwait(false)).Select(file => file.Name).ToHashSet(StringComparer.Ordinal);
        var settingsFiles = (await bay.ListFilesAsync(BayFolder.Cfg, cancellationToken).ConfigureAwait(false)).ToDictionary(file => file.Name, StringComparer.Ordinal);
        var plans = new List<MemoryCardPlan>();
        foreach (var id in games.DistinctBy(id => id.Canonical))
        {
            var settings = settingsFiles.TryGetValue(OplGameSettings.FileName(id), out var listed)
                ? OplGameSettings.Parse(await WholeFile.ReadAsync(bay, BayFolder.Cfg, listed, cancellationToken).ConfigureAwait(false))
                : OplGameSettings.Empty;
            var card = OplVmcGroups.CardName(id);
            var state = MemoryCardState.None;
            if (settings.MemoryCard is { } named)
            {
                var missing = !cards.Contains(named + ".bin") && BayWire.IsFileName(named + ".bin");
                state = missing ? MemoryCardState.CardMissing : MemoryCardState.SettingsNameACard;
                card = missing ? named : card;
            }
            else if (cards.Contains(card + ".bin"))
            {
                state = MemoryCardState.CardThere;
            }

            plans.Add(new MemoryCardPlan(id.Canonical, card, state, settings.MemoryCard));
        }

        return plans;
    }

    /// <summary>
    /// What each whole game's OPL settings say, by canonical disc ID: its modes and transfer, and its memory card as OPL sees it, the card
    /// slot 1 names, and whether that card is in OPL's VMC folder, with the card slot 2 names. A game whose
    /// settings the PS2 can't read to their end has no status, as neither is known
    /// (<see cref="CardGames.Unread"/>). Each is read from the file OPL opens for it, by its header's startup text
    /// (<see cref="OplGameSettings.FileOf"/>); a game installed twice, whose headers give two such files, has no status either.
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, GameSettingsRead>> ReadStatusAsync(
        LoadoutBayClient bay, IReadOnlyList<InstalledGameRow> games, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(games);
        var cards = (await bay.ListFilesAsync(BayFolder.Vmc, cancellationToken).ConfigureAwait(false))
            .ToDictionary(file => file.Name, file => (long)file.Size, StringComparer.Ordinal);
        var whole = games.Where(game => !game.Incomplete).ToList();
        var folder = await OplSettingsFolder.ListForAsync(bay, whole.Select(OplGameSettings.FileOf), cancellationToken).ConfigureAwait(false);
        var named = new List<(string Key, string Title, string? Card, string? Card2, OplModes Opl)>();
        foreach (var copies in whole.Where(game => DiscId.TryParse(game.DiscId, out _)).GroupBy(game => DiscId.TryParse(game.DiscId, out var id) ? id.Canonical : string.Empty))
        {
            if (copies.Select(OplGameSettings.FileOf).Distinct(StringComparer.Ordinal).ToList() is not [{ } file])
            {
                continue;
            }

            try
            {
                var settings = await folder.ReadAsync(file, cancellationToken).ConfigureAwait(false) is { } content ? OplGameSettings.Parse(content) : OplGameSettings.Empty;
                named.Add((copies.Key, copies.First().Title, settings.MemoryCard, settings.MemoryCard2, OplModes.Of(settings)));
            }
            catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusIo)
            {
                // Its settings can't be read to their end, so this game's cards and modes aren't known, and it has no status. This only
                // shows things: the other games' cards still are, while PlanAsync and GiveCardAsync, which write, go on refusing.
            }
        }

        // A card whose file's name FILE_LIST leaves out, such as SLUS_210.05;_0.bin, is there by its path; one that can't be
        // looked for so counts as missing, as any card the listing doesn't have.
        if (named.SelectMany(entry => new[] { entry.Card, entry.Card2 }).Any(card => card is not null && !BayWire.IsFileName(card + ".bin")))
        {
            foreach (var (name, size) in await CardsByPathAsync(bay, cancellationToken).ConfigureAwait(false))
            {
                cards.TryAdd(BayWire.NameText(name), size);
            }
        }

        var statuses = new Dictionary<string, GameSettingsRead>(StringComparer.Ordinal);
        foreach (var (key, _, card, card2, opl) in named)
        {
            MemoryCardStatus status;
            if (card is null)
            {
                status = MemoryCardStatus.None;
            }
            else if (!cards.TryGetValue(card + ".bin", out var bytes))
            {
                status = new MemoryCardStatus(MemoryCardKind.Missing, card);
            }
            else
            {
                var others = named.Where(entry => entry.Card == card && entry.Key != key).Select(entry => entry.Title).ToList();
                status = new MemoryCardStatus(MemoryCardKind.Present, card, bytes, others.Count > 0 ? others : null);
            }

            statuses[key] = new GameSettingsRead(
                card2 is null ? status : status with { Card2 = card2, Card2There = cards.TryGetValue(card2 + ".bin", out var bytes2), Card2Bytes = bytes2 },
                opl);
        }

        return statuses;
    }

    /// <summary>These rows of Installed Games with what the games' OPL settings say (<see cref="ReadStatusAsync"/>): neither card nor modes where that isn't known.</summary>
    public static async Task<IReadOnlyList<InstalledGameRow>> WithSettingsAsync(LoadoutBayClient bay, IReadOnlyList<InstalledGameRow> rows, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var read = await ReadStatusAsync(bay, rows, cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(row => !row.Incomplete && DiscId.TryParse(row.DiscId, out var id) && read.TryGetValue(id.Canonical, out var settings)
            ? row with { MemoryCard = settings.Cards, Opl = settings.Opl }
            : row)];
    }

    /// <summary>
    /// The PS2's installed games with the cards each one's OPL settings name, read over <paramref name="bay"/>, as the Memory cards tab
    /// tells who uses a card by them (<see cref="CardUse"/>).
    /// </summary>
    internal static async Task<CardGames> ReadGamesAsync(LoadoutBayClient bay, CancellationToken cancellationToken) =>
        CardGames.Of(await ReadGameRowsAsync(bay, cancellationToken).ConfigureAwait(false));

    /// <summary>The PS2's installed games as Installed Games lists them, each with its cards and modes (<see cref="WithSettingsAsync"/>).</summary>
    internal static async Task<IReadOnlyList<InstalledGameRow>> ReadGameRowsAsync(LoadoutBayClient bay, CancellationToken cancellationToken) =>
        await WithSettingsAsync(bay, [.. (await bay.ListGamesAsync(cancellationToken).ConfigureAwait(false)).Select(game => game.ToInstalledGameRow())], cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// How OPL's game cards on the PS2's hard disk are used now, for Give memory cards… when there is no room: the ones no installed
    /// game's settings name counted, but not one that <paramref name="plans"/> is about to give its game. Null when that isn't known
    /// for certain: a game whose settings or disc ID can't be read, or cards that can't be listed; and where the tab that deletes them
    /// can't (<see cref="CardsCanBeDeletedAsync"/>). A lost connection throws.
    /// </summary>
    public static async Task<OplCardsInUse?> ReadUseAsync(LoadoutBayClient bay, IReadOnlyList<MemoryCardPlan> plans, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(plans);
        if (!await CardsCanBeDeletedAsync(bay, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        try
        {
            var (cards, listed) = await Ps2CardReader.OplCardsAsync(bay, await bay.GetConsoleInfoAsync(cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
            var games = await ReadGamesAsync(bay, cancellationToken).ConfigureAwait(false);
            if (!listed || games.Unread.Count > 0)
            {
                return null;
            }

            var unused = cards.Where(card => CardUse.Of(card.Name, games).NoGame).ToList();
            return new OplCardsInUse(
                unused.Count(card => !plans.Any(plan => plan.State == MemoryCardState.CardThere && CardNames.Same(plan.Card, card.Name))),
                cards.Count > 0 && unused.Count == 0);
        }
        catch (LoadoutBayException ex) when (ex.Status != 0)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether PS2 Setup's Memory cards tab can delete this PS2's OPL game cards, so that a text may send the user there: not with a
    /// Loadout Bay too old for the tab, nor on a PS2 that gives no console key, where Delete this card… is off. False too when that
    /// can't be asked now.
    /// </summary>
    public static async Task<bool> CardsCanBeDeletedAsync(LoadoutBayClient bay, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bay);
        try
        {
            return !Ps2CardReader.TooOld(bay.Hello) && !string.IsNullOrEmpty((await bay.GetConsoleInfoAsync(cancellationToken).ConfigureAwait(false)).ConsoleKey);
        }
        catch (LoadoutBayException)
        {
            return false;
        }
    }

    // Every file of OPL's VMC folder by its path, whatever its name; none when it can't be listed so.
    private static async Task<IReadOnlyList<(string Name, long Size)>> CardsByPathAsync(LoadoutBayClient bay, CancellationToken cancellationToken)
    {
        try
        {
            return Ps2CardReader.VmcFolderOf(await bay.GetConsoleInfoAsync(cancellationToken).ConfigureAwait(false)) is { } folder
                ? [.. (await bay.ListPathAsync(folder, allNames: true, cancellationToken).ConfigureAwait(false)).Where(entry => !entry.IsFolder).Select(entry => (entry.Name, (long)entry.Size))]
                : [];
        }
        catch (LoadoutBayException ex) when (ex.Status != 0)
        {
            return [];
        }
    }

    /// <summary>
    /// Gives one game the card its plan names and returns a sentence saying what was done.
    /// <paramref name="madeThisRun"/> holds the cards made earlier in the same queue, so two discs that
    /// share a card get one. A new card that OPL would refuse as fragmented is deleted again. With
    /// <paramref name="backUpReplaced"/>, a card about to be replaced is first read whole and handed to it with its name
    /// (<see cref="BackUpReplaced"/> backs it up on this PC); when that throws, the card and the game's settings stay as
    /// they were and <see cref="MemoryCardBackupException"/> says why, while a cancellation is thrown as it is. Once such a card is
    /// deleted, and before the new one is made, <paramref name="replacedGone"/> is told of its backup, so that a new card that then
    /// doesn't come is never the end of the story; told false when the connection was lost
    /// before the delete was answered, as the card may be gone then. Before any of that OPL's partition is asked for its free room: where the
    /// new card doesn't fit in it and the old one's together, the old one is the game's as if the user had kept it, and
    /// <see cref="MemoryCardKeptException"/> says so; so too, unasked and with nothing looked at, for a card the install
    /// found it can't replace before it asked (<paramref name="keptForRoom"/>).
    /// </summary>
    public static async Task<string> GiveCardAsync(
        LoadoutBayClient bay,
        MemoryCardPlan plan,
        int sizeMegabytes,
        bool replaceExisting,
        ISet<string> madeThisRun,
        DateTimeOffset now,
        Func<string, byte[], CancellationToken, Task<WholeCardRecord?>>? backUpReplaced = null,
        Action<WholeCardRecord, bool>? replacedGone = null,
        bool keptForRoom = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(madeThisRun);
        if (plan.State == MemoryCardState.SettingsNameACard)
        {
            return "Its OPL settings already name a memory card, " + plan.SettingsCard + ", which was left as it is.";
        }

        // Before the old card is copied to this PC, which may be one that OPL no longer uses.
        await bay.ThrowIfOplWaitsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        string done;
        var stays = false;
        if (madeThisRun.Contains(plan.Card))
        {
            done = "It shares the memory card made for an earlier game in the queue, VMC/" + plan.FileName + ".";
        }
        else if (plan.State == MemoryCardState.CardThere
            && ((stays = keptForRoom) || !replaceExisting || (stays = !await FitsInPlaceAsync(bay, plan, sizeMegabytes, cancellationToken).ConfigureAwait(false))))
        {
            done = "It uses the memory card already on the PS2, VMC/" + plan.FileName + ", with its saves.";
        }
        else
        {
            if (plan.State == MemoryCardState.CardThere)
            {
                var backup = backUpReplaced is null ? null : await BackUpBeforeDeleteAsync(bay, plan, backUpReplaced, cancellationToken).ConfigureAwait(false);
                try
                {
                    await bay.DeleteFileAsync(BayFolder.Vmc, plan.FileName, cancellationToken).ConfigureAwait(false);
                }
                catch (LoadoutBayException ex) when (backup is not null && ex.Status == 0)
                {
                    replacedGone?.Invoke(backup, false);
                    throw;
                }

                if (backup is not null)
                {
                    replacedGone?.Invoke(backup, true);
                }
            }

            await bay.WriteFileAsync(BayFolder.Vmc, plan.FileName, VmcImage.Create(sizeMegabytes, now), cancellationToken: cancellationToken).ConfigureAwait(false);
            var runs = await bay.GetFileRunsAsync(BayFolder.Vmc, plan.FileName, cancellationToken).ConfigureAwait(false);
            if (runs >= BayWire.VmcMaxRuns)
            {
                await bay.DeleteFileAsync(BayFolder.Vmc, plan.FileName, cancellationToken).ConfigureAwait(false);
                throw new MemoryCardInPiecesException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"The new card landed in {runs - 1} pieces on the PS2's disk, and OPL takes a card in at most {BayWire.VmcMaxRuns - 2}, so it was deleted again. The free space in OPL's partition is too scattered."));
            }

            madeThisRun.Add(plan.Card);
            var size = sizeMegabytes.ToString(CultureInfo.InvariantCulture);
            done = plan.State switch
            {
                MemoryCardState.CardThere => "Its memory card VMC/" + plan.FileName + " was replaced with a new, empty " + size + " MB card.",
                MemoryCardState.CardMissing => "Its OPL settings name VMC/" + plan.FileName + ", which was missing, so it got a new, empty " + size + " MB memory card of that name.",
                _ => "It got a new " + size + " MB memory card, VMC/" + plan.FileName + ".",
            };
        }

        // Read again, as an earlier game of the queue may have written the same settings file.
        var name = OplGameSettings.FileName(DiscId.TryParse(plan.DiscId, out var id) ? id : throw new ArgumentException("The plan's disc ID does not parse.", nameof(plan)));
        var files = await bay.ListFilesAsync(BayFolder.Cfg, cancellationToken).ConfigureAwait(false);
        var settings = await BayLeftovers.SettingsAsync(bay, name, files, cancellationToken).ConfigureAwait(false);
        if (settings.MemoryCard is null)
        {
            await bay.WriteFileAsync(BayFolder.Cfg, name, settings.WithMemoryCard(plan.Card), cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        return stays ? throw new MemoryCardKeptException(CardTexts.InstallOldCardStays(sizeMegabytes)) : done;
    }

    // Whether a new card of this size fits in OPL's partition once the one it replaces is deleted; true where that can't be told, or
    // that card isn't there any more, as what follows then tells it.
    /// <summary>
    /// The plans whose card already there a new one of <paramref name="sizeMegabytes"/> MB can replace by the room in OPL's partition,
    /// as the install's own check judges each at its turn (<see cref="GiveCardAsync"/>): the install asks only about those.
    /// One that can't be looked at counts as one that can, as the install's check then looks again.
    /// </summary>
    public static async Task<IReadOnlyList<MemoryCardPlan>> ReplaceableAsync(string host, IReadOnlyList<MemoryCardPlan> plans, int sizeMegabytes, int port = BayWire.Port, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plans);
        var there = plans.Where(plan => plan.State == MemoryCardState.CardThere).ToList();
        if (there.Count == 0)
        {
            return [];
        }

        using var bay = await LoadoutBayClient.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
        var fit = new List<MemoryCardPlan>();
        foreach (var plan in there)
        {
            if (await FitsInPlaceAsync(bay, plan, sizeMegabytes, cancellationToken).ConfigureAwait(false))
            {
                fit.Add(plan);
            }
        }

        return fit;
    }

    private static async Task<bool> FitsInPlaceAsync(LoadoutBayClient bay, MemoryCardPlan plan, int sizeMegabytes, CancellationToken cancellationToken)
    {
        try
        {
            if ((await bay.ListFilesAsync(BayFolder.Vmc, cancellationToken).ConfigureAwait(false)).FirstOrDefault(file => file.Name == plan.FileName) is not { } old)
            {
                return true;
            }

            // Either card takes the partition's own room beside its bytes, so that counts on neither side.
            return (long)sizeMegabytes << 20 <= await bay.GetOplFreeBytesAsync(cancellationToken).ConfigureAwait(false) + old.Size;
        }
        catch (LoadoutBayException ex) when (ex.Status != 0)
        {
            return true;
        }
    }

    /// <summary>
    /// OPL's card <paramref name="card"/> (its name without <c>.bin</c>) on the PS2's hard disk, the card of the game titled
    /// <paramref name="title"/>, as the source of its backups: told again by the console's key and the card's name, and named
    /// "Kingdom Hearts II", "OPL SLUS_210.05_0" and "OPL's card for Kingdom Hearts II". A PS2 that gives no console key gives
    /// a card Loadout can't tell again (<see cref="CardSourceKind.Unknown"/>, no key), under the same names.
    /// </summary>
    public static CardSource SourceOf(string? consoleKey, string card, string title)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(title);
        return string.IsNullOrEmpty(consoleKey)
            ? new CardSource(CardSourceKind.Unknown, string.Empty, title, "OPL " + card, InSentence(title))
            : new CardSource(CardSourceKind.OplOnHdd, consoleKey + "|" + card, title, "OPL " + card, InSentence(title));
    }

    /// <summary>
    /// What Install gives the queue as its <c>backUpReplaced</c>: a card it is about to replace that holds anything, or that
    /// isn't whole or isn't a card at all, is backed up whole on this PC and read back
    /// (<see cref="SaveBackups.BackUpWholeCard"/>, <see cref="WholeCardReason.BeforeInstall"/>), named by the source
    /// <paramref name="sourceOf"/> gives for the card's name; an empty card that passes its check isn't backed up.
    /// <paramref name="backingUp"/> hears of each card just before its backup is written. It runs on a worker thread, gives that
    /// backup, null for a card that isn't backed up, and throws <see cref="SaveBackupException"/> when the backup fails.
    /// </summary>
    public static Func<string, byte[], CancellationToken, Task<WholeCardRecord?>> BackUpReplaced(
        SaveBackups backups, Func<string, CardSource> sourceOf, Action<CardSource>? backingUp = null)
    {
        ArgumentNullException.ThrowIfNull(backups);
        ArgumentNullException.ThrowIfNull(sourceOf);
        return (card, bytes, cancellationToken) => Task.Run(
            () =>
            {
                if (SavesToKeep(bytes) is not { } saves)
                {
                    return null;
                }

                var source = sourceOf(card);
                backingUp?.Invoke(source);
                return (WholeCardRecord?)backups.BackUpWholeCard(bytes, source, saves, WholeCardReason.BeforeInstall);
            },
            cancellationToken);
    }

    /// <summary>
    /// The PS2's console key (<see cref="BayConsoleInfo.ConsoleKey"/>), the hash that tells its cards' backups apart, over a
    /// connection of its own; null when Loadout Bay doesn't give one.
    /// </summary>
    public static async Task<string?> ConsoleKeyAsync(string host, int port = BayWire.Port, CancellationToken cancellationToken = default)
    {
        using var bay = await LoadoutBayClient.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
        return (await BayLibrary.ConsoleInfoAsync(bay, cancellationToken).ConfigureAwait(false))?.ConsoleKey;
    }

    /// <summary>OPL's card of a game in a sentence: "OPL's card for Kingdom Hearts II".</summary>
    internal static string InSentence(string title) => "OPL's card for " + title;

    // Reads the card whole and hands it over before anything on the PS2 changes; gives its backup. A backup that fails stops the replace there.
    private static async Task<WholeCardRecord?> BackUpBeforeDeleteAsync(
        LoadoutBayClient bay, MemoryCardPlan plan, Func<string, byte[], CancellationToken, Task<WholeCardRecord?>> backUpReplaced, CancellationToken cancellationToken)
    {
        // One that reads less far than it lists is a failure, never the card.
        var listed = (await bay.ListFilesAsync(BayFolder.Vmc, cancellationToken).ConfigureAwait(false)).FirstOrDefault(file => file.Name == plan.FileName);
        var card = await WholeFile.ReadAsync(bay, BayFolder.Vmc, listed ?? new BayFile(plan.FileName, 0), cancellationToken).ConfigureAwait(false);

        try
        {
            return await backUpReplaced(plan.Card, card, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new MemoryCardBackupException(ex.Message, ex);
        }
    }

    // The saves on a card to back up before it is replaced (the folders in its top folder); null for an empty card that passes
    // its check, which isn't backed up. A card that doesn't open, or whose top folder doesn't read, is backed up with none.
    private static int? SavesToKeep(byte[] card)
    {
        try
        {
            var image = McImage.Open(card);
            var top = image.List(string.Empty);
            return image.Check.Ok && top.Count == 0 ? null : top.Count(entry => entry.IsFolder);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException)
        {
            return 0;
        }
    }
}

/// <summary>OPL's game cards on the PS2's hard disk as the installed games use them: how many no game uses, and whether there are some and every one is used.</summary>
public sealed record OplCardsInUse(int Unused, bool AllUsed);

/// <summary>A new card landed in more pieces than OPL takes, so it was deleted again: there is room, but too scattered.</summary>
public sealed class MemoryCardInPiecesException(string message) : LoadoutBayException(message, BayWire.StatusNoSpace);

/// <summary>
/// A card the user chose to replace stays, with its saves, and is the game's, as OPL's partition has no room for the new one in its
/// place: the message is the result's sentence.
/// </summary>
public sealed class MemoryCardKeptException(string message) : Exception(message);

/// <summary>
/// The backup on this PC of a card Install was about to replace failed, so the card, its saves and the game's
/// settings were left as they were. The message is the backup's own reason; the backup's exception is inside.
/// </summary>
public sealed class MemoryCardBackupException(string message, Exception innerException) : Exception(message, innerException);

/// <summary>
/// What giving memory cards to a set of games does at one card size: how many games get a new card,
/// how many cards that makes (games OPL groups share one), and the space they need in OPL's partition.
/// Games whose settings already name a card there are left alone.
/// </summary>
public sealed record MemoryCardBatch(int GamesGettingNew, int NewCards, int Remade, int UseCardThere, int Kept, long NeededBytes)
{
    /// <summary>The size in MB of the smallest card, Sony's.</summary>
    public static int SmallestMb { get; } = VmcImage.Sizes.Min();

    /// <summary>Room PFS takes beyond a card's own bytes: its inode and the rounding to whole zones.</summary>
    public const long OverheadBytesPerCard = 64 * 1024;

    /// <summary>True when the batch would change something: a new card, or a card already there set in a game's settings.</summary>
    public bool DoesAnything => GamesGettingNew + UseCardThere > 0;

    public bool Fits(long freeBytes) => NeededBytes <= freeBytes;

    /// <summary>
    /// OPL's free room as Loadout shows it wherever it does (the news after Delete this card…, Give memory cards…, Put it back's
    /// refusal): what <paramref name="cards"/> new cards can take, the free bytes less each one's room in PFS beside its
    /// bytes (<see cref="OverheadBytesPerCard"/>), in MB rounded down to a tenth: "7.9 MB". So cards of N MB in all fit exactly where the
    /// figure is N.0 MB or more, and no figure promises room a check then says isn't there. The room Loadout Bay's next update needs is
    /// not kept from it, as no memory card's check keeps it (only the Apps page does, for apps).
    /// </summary>
    public static string FreeForCards(long freeBytes, int cards = 1)
    {
        var room = Math.Max(0, freeBytes - (Math.Max(1, cards) * OverheadBytesPerCard));
        return (room * 10 / (1L << 20) / 10.0).ToString("N1", CultureInfo.InvariantCulture) + " MB";
    }

    /// <summary>True when one new card of the smallest size fits in OPL's partition: only then a smaller card, or fewer games, help.</summary>
    public static bool OneFits(long freeBytes) => ((long)SmallestMb << 20) + OverheadBytesPerCard <= freeBytes;

    public static MemoryCardBatch Of(IReadOnlyList<MemoryCardPlan> plans, int sizeMegabytes)
    {
        ArgumentNullException.ThrowIfNull(plans);
        var made = new HashSet<string>(StringComparer.Ordinal);
        int gettingNew = 0, remade = 0, there = 0, kept = 0;
        foreach (var plan in plans)
        {
            switch (plan.State)
            {
                case MemoryCardState.SettingsNameACard:
                    kept++;
                    break;
                case MemoryCardState.CardThere:
                    there++;
                    break;
                default:
                    gettingNew++;
                    if (made.Add(plan.Card) && plan.State == MemoryCardState.CardMissing)
                    {
                        remade++;
                    }

                    break;
            }
        }

        var needed = made.Count * (((long)sizeMegabytes << 20) + OverheadBytesPerCard);
        return new MemoryCardBatch(gettingNew, made.Count, remade, there, kept, needed);
    }
}
