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

/// <param name="ReplaceExisting">True when the user chose to replace the cards already there with empty ones.</param>
public sealed record MemoryCardRequest(int SizeMegabytes, IReadOnlyList<MemoryCardPlan> Plans, bool ReplaceExisting);

/// <summary>
/// Gives installed games a virtual memory card in OPL's VMC folder, named as OPL names it, and sets it
/// in slot 1 of the game's settings file. A card that is already there may hold saves: it is kept and
/// used unless the user chose to replace it, and a card the settings already name is left alone.
/// </summary>
public static class BayMemoryCards
{
    /// <summary>Reads OPL's VMC folder and the games' settings files over a connection of its own.</summary>
    public static async Task<IReadOnlyList<MemoryCardPlan>> PlanAsync(
        string host, IEnumerable<QueuePreviewItem> items, int port = BayWire.Port, CancellationToken cancellationToken = default)
    {
        var ids = items.Select(item => DiscId.TryParse(item.DiscId, out var id) ? id : (DiscId?)null).OfType<DiscId>().ToList();
        using var bay = await LoadoutBayClient.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
        return await PlanAsync(bay, ids, cancellationToken).ConfigureAwait(false);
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
    /// Each whole game's memory card as OPL sees it, by canonical disc ID: the card slot 1 of its
    /// settings names, and whether that card is in OPL's VMC folder. A game whose settings the PS2 can't
    /// read to their end is left out, as its card isn't known.
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, MemoryCardStatus>> ReadStatusAsync(
        LoadoutBayClient bay, IReadOnlyList<InstalledGameRow> games, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(games);
        var cards = (await bay.ListFilesAsync(BayFolder.Vmc, cancellationToken).ConfigureAwait(false))
            .ToDictionary(file => file.Name, file => (long)file.Size, StringComparer.Ordinal);
        var settingsFiles = (await bay.ListFilesAsync(BayFolder.Cfg, cancellationToken).ConfigureAwait(false)).ToDictionary(file => file.Name, StringComparer.Ordinal);
        var named = new List<(string Key, string Title, string? Card)>();
        foreach (var game in games.Where(game => !game.Incomplete))
        {
            if (!DiscId.TryParse(game.DiscId, out var id) || named.Any(entry => entry.Key == id.Canonical))
            {
                continue;
            }

            try
            {
                var card = settingsFiles.TryGetValue(OplGameSettings.FileName(id), out var listed)
                    ? OplGameSettings.Parse(await WholeFile.ReadAsync(bay, BayFolder.Cfg, listed, cancellationToken).ConfigureAwait(false)).MemoryCard
                    : null;
                named.Add((id.Canonical, game.Title, card));
            }
            catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusIo)
            {
                // Its settings can't be read to their end, so this game's card isn't known. This only shows things: the other
                // games' cards still are, while PlanAsync and GiveCardAsync, which write, go on refusing.
            }
        }

        var statuses = new Dictionary<string, MemoryCardStatus>(StringComparer.Ordinal);
        foreach (var (key, _, card) in named)
        {
            if (card is null)
            {
                statuses[key] = MemoryCardStatus.None;
            }
            else if (!cards.TryGetValue(card + ".bin", out var bytes))
            {
                statuses[key] = new MemoryCardStatus(MemoryCardKind.Missing, card);
            }
            else
            {
                var others = named.Where(entry => entry.Card == card && entry.Key != key).Select(entry => entry.Title).ToList();
                statuses[key] = new MemoryCardStatus(MemoryCardKind.Present, card, bytes, others.Count > 0 ? others : null);
            }
        }

        return statuses;
    }

    /// <summary>
    /// Gives one game the card its plan names and returns a sentence saying what was done.
    /// <paramref name="madeThisRun"/> holds the cards made earlier in the same queue, so two discs that
    /// share a card get one. A new card that OPL would refuse as fragmented is deleted again. With
    /// <paramref name="backUpReplaced"/>, a card about to be replaced is first read whole and handed to it with its name
    /// (<see cref="BackUpReplaced"/> backs it up on this PC); when that throws, the card and the game's settings stay as
    /// they were and <see cref="MemoryCardBackupException"/> says why, while a cancellation is thrown as it is.
    /// </summary>
    public static async Task<string> GiveCardAsync(
        LoadoutBayClient bay,
        MemoryCardPlan plan,
        int sizeMegabytes,
        bool replaceExisting,
        ISet<string> madeThisRun,
        DateTimeOffset now,
        Func<string, byte[], CancellationToken, Task>? backUpReplaced = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(madeThisRun);
        if (plan.State == MemoryCardState.SettingsNameACard)
        {
            return "Its OPL settings already name a memory card, " + plan.SettingsCard + ", which was left as it is.";
        }

        string done;
        if (madeThisRun.Contains(plan.Card))
        {
            done = "It shares the memory card made for an earlier game in the queue, VMC/" + plan.FileName + ".";
        }
        else if (plan.State == MemoryCardState.CardThere && !replaceExisting)
        {
            done = "It uses the memory card already on the PS2, VMC/" + plan.FileName + ", with its saves.";
        }
        else
        {
            if (plan.State == MemoryCardState.CardThere)
            {
                if (backUpReplaced is not null)
                {
                    await BackUpBeforeDeleteAsync(bay, plan, backUpReplaced, cancellationToken).ConfigureAwait(false);
                }

                await bay.DeleteFileAsync(BayFolder.Vmc, plan.FileName, cancellationToken).ConfigureAwait(false);
            }

            await bay.WriteFileAsync(BayFolder.Vmc, plan.FileName, VmcImage.Create(sizeMegabytes, now), cancellationToken: cancellationToken).ConfigureAwait(false);
            var runs = await bay.GetFileRunsAsync(BayFolder.Vmc, plan.FileName, cancellationToken).ConfigureAwait(false);
            if (runs >= BayWire.VmcMaxRuns)
            {
                await bay.DeleteFileAsync(BayFolder.Vmc, plan.FileName, cancellationToken).ConfigureAwait(false);
                throw new LoadoutBayException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"The new card landed in {runs - 1} pieces on the PS2's disk, and OPL takes a card in at most {BayWire.VmcMaxRuns - 2}, so it was deleted again. The free space in OPL's partition is too scattered."),
                    BayWire.StatusNoSpace);
            }

            madeThisRun.Add(plan.Card);
            var size = sizeMegabytes.ToString(CultureInfo.InvariantCulture);
            done = plan.State switch
            {
                MemoryCardState.CardThere => "Its memory card VMC/" + plan.FileName + " was replaced with a new, empty " + size + " MB card.",
                MemoryCardState.CardMissing => "Its OPL settings name VMC/" + plan.FileName + ", which was missing, so it got a new, empty " + size + " MB card of that name.",
                _ => "It got a new " + size + " MB memory card, VMC/" + plan.FileName + ".",
            };
        }

        // Read again, as an earlier game of the queue may have written the same settings file.
        var name = OplGameSettings.FileName(DiscId.TryParse(plan.DiscId, out var id) ? id : throw new ArgumentException("The plan's disc ID does not parse.", nameof(plan)));
        var files = await bay.ListFilesAsync(BayFolder.Cfg, cancellationToken).ConfigureAwait(false);
        var settings = files.FirstOrDefault(file => file.Name == name) is { } listed
            ? OplGameSettings.Parse(await WholeFile.ReadAsync(bay, BayFolder.Cfg, listed, cancellationToken).ConfigureAwait(false))
            : OplGameSettings.Empty;
        if (settings.MemoryCard is null)
        {
            await bay.WriteFileAsync(BayFolder.Cfg, name, settings.WithMemoryCard(plan.Card), cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        return done;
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
    /// <paramref name="backingUp"/> hears of each card just before its backup is written. It runs on a worker thread, and
    /// throws <see cref="SaveBackupException"/> when the backup fails.
    /// </summary>
    public static Func<string, byte[], CancellationToken, Task> BackUpReplaced(
        SaveBackups backups, Func<string, CardSource> sourceOf, Action<CardSource>? backingUp = null)
    {
        ArgumentNullException.ThrowIfNull(backups);
        ArgumentNullException.ThrowIfNull(sourceOf);
        return (card, bytes, cancellationToken) => Task.Run(
            () =>
            {
                if (SavesToKeep(bytes) is not { } saves)
                {
                    return;
                }

                var source = sourceOf(card);
                backingUp?.Invoke(source);
                backups.BackUpWholeCard(bytes, source, saves, WholeCardReason.BeforeInstall);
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

    // Reads the card whole and hands it over before anything on the PS2 changes. A backup that fails stops the replace there.
    private static async Task BackUpBeforeDeleteAsync(
        LoadoutBayClient bay, MemoryCardPlan plan, Func<string, byte[], CancellationToken, Task> backUpReplaced, CancellationToken cancellationToken)
    {
        // One that reads less far than it lists is a failure, never the card.
        var listed = (await bay.ListFilesAsync(BayFolder.Vmc, cancellationToken).ConfigureAwait(false)).FirstOrDefault(file => file.Name == plan.FileName);
        var card = await WholeFile.ReadAsync(bay, BayFolder.Vmc, listed ?? new BayFile(plan.FileName, 0), cancellationToken).ConfigureAwait(false);

        try
        {
            await backUpReplaced(plan.Card, card, cancellationToken).ConfigureAwait(false);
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

/// <summary>
/// The backup on this PC of a card Install was about to replace failed (the spec's M18), so the card, its saves and the game's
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
    /// <summary>Room PFS takes beyond a card's own bytes: its inode and the rounding to whole zones.</summary>
    public const long OverheadBytesPerCard = 64 * 1024;

    /// <summary>True when the batch would change something: a new card, or a card already there set in a game's settings.</summary>
    public bool DoesAnything => GamesGettingNew + UseCardThere > 0;

    public bool Fits(long freeBytes) => NeededBytes <= freeBytes;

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
