using System.Globalization;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>How a run of the automatic backup ended (<see cref="AutoBackup.RunAsync"/>).</summary>
public enum AutoBackupState
{
    /// <summary>
    /// Every card was gone through. What it saw is recorded, unless a card failed as a whole, a card's own read failed, or
    /// every save that needed copying failed on this PC (none copied, one or more that this PC couldn't keep): the next
    /// Connect then runs it again.
    /// </summary>
    Done,

    /// <summary>Something else asked for Loadout Bay: it stopped between two saves, keeping what it did, and goes on later.</summary>
    GaveWay,

    /// <summary>Cancel stopped it: what it did stays, nothing is recorded, and the rest is copied at the next Connect.</summary>
    Cancelled,
}

/// <summary>How a run of the automatic backup ended, and its news: none when it was cancelled, which the page tells.</summary>
public sealed record AutoBackupEnd(AutoBackupState State, CardNews? News);

/// <summary>
/// One automatic backup of a PS2 in this session: its console key, Loadout Bay's start and each slot's card sign as the
/// Connect found them (<see cref="BayConsoleInfo.BayStarted"/>, <see cref="Ps2CardReader.SignsAsync"/>), recorded once it
/// finished; and what it went through already, so going on after it gave way reads no save twice: each save done, each
/// card gone through whole, how many were copied, and those that couldn't be backed up. Its text holds no key.
/// </summary>
public sealed class AutoBackupRun
{
    public AutoBackupRun(string consoleKey, string? bayStarted, string? card1Sign, string? card2Sign)
    {
        ArgumentException.ThrowIfNullOrEmpty(consoleKey);
        ConsoleKey = consoleKey;
        BayStarted = bayStarted;
        Card1Sign = card1Sign;
        Card2Sign = card2Sign;
    }

    internal string ConsoleKey { get; }

    internal string? BayStarted { get; }

    internal string? Card1Sign { get; }

    internal string? Card2Sign { get; }

    /// <summary>The saves gone through, by their card's kind and key and their folder: backed up, the same, or told as failed.</summary>
    internal HashSet<(CardSourceKind Kind, string Key, string Folder)> Done { get; } = [];

    /// <summary>
    /// The cards whose saves were all gone through, by their kind and key, with how many saves they listed: a card the run
    /// reads itself (OPL's, read whole) isn't listed or read again when the run goes on.
    /// </summary>
    internal Dictionary<(CardSourceKind Kind, string Key), int> CardsDone { get; } = [];

    /// <summary>The saves backed up anew.</summary>
    internal int Copied { get; set; }

    /// <summary>
    /// The saves known to be incomplete that were backed up marked so, or found backed up so already, kept apart from their
    /// whole backups: the news says so once, and never that all are backed up.
    /// </summary>
    internal int KeptApart { get; set; }

    /// <summary>
    /// The saves that couldn't be backed up on their own, in the order met, each with its card's sentence name and why. A
    /// card that failed as a whole isn't among them: it is told once, by the leg it failed in, and tried again when the run
    /// goes on.
    /// </summary>
    internal List<Failure> Failed { get; } = [];

    /// <summary>A save that couldn't be backed up: its title, its card's sentence name and why; <paramref name="OnPc"/> when this PC couldn't keep it.</summary>
    internal sealed record Failure(string Title, string Card, string Message, bool OnPc);
}

/// <summary>
/// The automatic backups of the PS2's saves: asked once per PS2,
/// run at a Connect when Loadout Bay was started again or a card changed, and giving way to Loadout Bay's other users. It
/// only reads; its news names cards by their sentence name and saves by their title, never the console's key, and it logs
/// nothing itself: the App shows and logs its news.
/// </summary>
public static class AutoBackup
{
    /// <summary>
    /// True when the App asks "Back up this PS2's saves at each Connect?" (<see cref="CardTexts.AutoBackupQuestion"/>) after
    /// this Connect: the PS2 gives its console key, it has no answer yet (<paramref name="answer"/> is
    /// <see cref="SaveBackupStore.Answer"/> for that key, null for one never seen), a memory card holds a save or
    /// <paramref name="oplCardHoldsSave"/> (the App reads OPL's cards, <see cref="Ps2CardReader.ReadOplCardAsync"/>, until
    /// the first that holds one, and only when the memory cards hold none), and Loadout Bay isn't installing.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="answer"/> or <paramref name="read"/> is another PS2's.</exception>
    public static bool ShouldAsk(ConsoleAnswer? answer, BayConsoleInfo info, Ps2CardsRead read, bool oplCardHoldsSave, bool installing)
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(read);
        if (string.IsNullOrEmpty(info.ConsoleKey))
        {
            return false;
        }

        if (answer is not null && !string.Equals(answer.ConsoleKey, info.ConsoleKey, StringComparison.Ordinal))
        {
            throw new ArgumentException("The answer is another PS2's.", nameof(answer));
        }

        if (!string.Equals(read.ConsoleKey, info.ConsoleKey, StringComparison.Ordinal))
        {
            throw new ArgumentException("The memory cards read are another PS2's.", nameof(read));
        }

        return answer?.AutoBackup is null
            && !installing
            && (oplCardHoldsSave || read.Cards.Any(card => card.State == CardState.Ready && card.Saves.Count > 0));
    }

    /// <summary>
    /// True when the automatic backup runs at this Connect: the PS2 gives its console key, its answer is yes, and Loadout Bay
    /// was started again since the last run (<see cref="BayConsoleInfo.BayStarted"/>), or a slot's card sign
    /// (<see cref="Ps2CardReader.SignsAsync"/>) differs from the last run's: a card put in, swapped or taken out. A start or
    /// a sign that is null now is "can't tell", and runs; so does a PS2 never backed up. An F5 within the same run of Loadout
    /// Bay, with the same cards, doesn't.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="answer"/> is another PS2's.</exception>
    public static bool ShouldRun(ConsoleAnswer answer, BayConsoleInfo info, (string? Card1, string? Card2) signs)
    {
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(info);
        if (string.IsNullOrEmpty(info.ConsoleKey))
        {
            return false;
        }

        if (!string.Equals(answer.ConsoleKey, info.ConsoleKey, StringComparison.Ordinal))
        {
            throw new ArgumentException("The answer is another PS2's.", nameof(answer));
        }

        return answer.AutoBackup == true
            && (Differs(info.BayStarted, answer.BayStarted) || Differs(signs.Card1, answer.Card1Sign) || Differs(signs.Card2, answer.Card2Sign));
    }

    /// <summary>
    /// Backs up the PS2's saves that are new or changed since their last backup (<see cref="SaveBackups.BackUp"/>, which
    /// skips a save whose newest backup is the same), from <paramref name="cards"/>: the two slots' and OPL's cards on the
    /// hard disk, made by the App with a <c>connect</c> on its background turn of Loadout Bay
    /// (<see cref="BayTurn.TakeInBackgroundAsync"/>), each with its read, or null for one the run reads itself
    /// (<see cref="ICard.ReadAsync"/>: OPL's cards, which the page's read only names). Every save each card lists is read
    /// (<see cref="ICard.ReadSavesAsync"/>, over one connection a card), locked parts included: the run never takes locks from
    /// a card's facts. A card without a PS2 card, or that isn't one, is passed by; one that can't be read is told.
    /// <para>
    /// <paramref name="wanted"/> (<see cref="BayBackgroundTurn.Wanted"/>) is only polled, never given a callback: before
    /// each card is connected to, and, on a memory card in a slot, whose saves each take requests, between two saves, so
    /// the save being copied is kept whole and no request is cut. OPL's card on the hard disk is read whole over its own
    /// connection before any save is handed over, so its saves are copied through once it is read, and a card the run read
    /// itself and went through isn't read again. The run then ends as <see cref="AutoBackupState.GaveWay"/> with
    /// <see cref="CardTexts.AutoBackupGaveWay"/>, and the same <paramref name="run"/> goes on later without reading the
    /// saves it went through again. <paramref name="cancel"/> (PS2 Setup's Cancel) stops it at once, also in a save's read,
    /// as <see cref="AutoBackupState.Cancelled"/>, with no news.
    /// </para>
    /// <para>
    /// A save that can't be read whole, or that this PC can't keep, is told in a Warn and the others go on; a card that
    /// fails as a whole (a lost connection, a card swapped) or that can't be read is told once
    /// (<see cref="CardTexts.AutoBackupNotAll"/>), the saves it didn't reach counted, and tried again when the run goes on.
    /// Done with nothing failed, its news is <see cref="CardTexts.AutoBackedUp"/>, by the last run's time when nothing was
    /// new. It records Loadout Bay's start and the signs (<see cref="SaveBackupStore.Ran"/>) only once it went through every
    /// card with none failing as a whole or unread, and unless every save that needed copying failed on this PC, so the
    /// next Connect runs it again otherwise. <paramref name="progress"/> hears the busy line
    /// (<see cref="CardTexts.AutoBackupBusy"/>) of each save it reads.
    /// </para>
    /// </summary>
    /// <exception cref="ArgumentException">A card isn't one of <paramref name="run"/>'s PS2.</exception>
    /// <exception cref="OtherPs2Exception">Another PS2 answered as a card was connected to: nothing more is read, and no run is recorded.</exception>
    public static async Task<AutoBackupEnd> RunAsync(
        AutoBackupRun run,
        IReadOnlyList<(ICard Card, CardRead? Read)> cards,
        SaveBackups backups,
        SaveBackupStore store,
        Func<DiscId, string?> titleOf,
        TimeProvider clock,
        IProgress<CardNews> progress,
        CancellationToken wanted,
        CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(backups);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(titleOf);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(progress);
        foreach (var (card, _) in cards)
        {
            if (card is null || !OfThePs2(card.Source, run.ConsoleKey))
            {
                throw new ArgumentException("Only the PS2's memory cards and OPL's cards on its hard disk are backed up with its saves.", nameof(cards));
            }
        }

        try
        {
            return await GoAsync(run, cards, backups, store, titleOf, clock, progress, wanted, cancel).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            return new AutoBackupEnd(AutoBackupState.Cancelled, null);
        }
        catch (OperationCanceledException) when (wanted.IsCancellationRequested)
        {
            return new AutoBackupEnd(AutoBackupState.GaveWay, CardTexts.AutoBackupGaveWay(null));
        }
    }

    private static async Task<AutoBackupEnd> GoAsync(
        AutoBackupRun run,
        IReadOnlyList<(ICard Card, CardRead? Read)> cards,
        SaveBackups backups,
        SaveBackupStore store,
        Func<DiscId, string?> titleOf,
        TimeProvider clock,
        IProgress<CardNews> progress,
        CancellationToken wanted,
        CancellationToken cancel)
    {
        // Each card's saves, from its read, each with its key; the cards that couldn't be read or failed as a whole, each told
        // once after the saves, in the cards' order, with the saves they didn't reach. A card the run read itself and went
        // through in an earlier leg isn't read again: its saves count as done.
        var listed = new List<(int At, ICard Card, IReadOnlyList<(SaveRow Row, (CardSourceKind, string, string) Key)> Rows)>();
        var notRead = new List<(int At, string Sentence, int Saves)>();
        var whole = true;
        var gone = 0;
        for (var at = 0; at < cards.Count; at++)
        {
            var (card, given) = cards[at];
            Poll(wanted, cancel);
            if (given is null && run.CardsDone.TryGetValue(CardKey(card), out var saves))
            {
                gone += saves;
                continue;
            }

            var read = given;
            if (read is null)
            {
                try
                {
                    read = await card.ReadAsync(cancel).ConfigureAwait(false);
                }
                catch (Exception ex) when (CardFailure.Is(ex) && ex is not OtherPs2Exception)
                {
                    notRead.Add((at, CardTexts.CardNotRead(card.Source.SentenceName, ex), 0));
                    whole = false;
                    continue;
                }
            }

            if (read.State == CardState.CantRead && !string.IsNullOrWhiteSpace(read.Problem))
            {
                notRead.Add((at, CardTexts.CardNotRead(card.Source.SentenceName, read.Problem), 0));
            }
            else if (read.State == CardState.Ready)
            {
                listed.Add((at, card, Keyed(card, read.Saves)));
            }
        }

        var of = gone + listed.Sum(each => each.Rows.Count);
        var handled = gone + listed.Sum(each => each.Rows.Count(row => run.Done.Contains(row.Key)));
        foreach (var (at, card, rows) in listed)
        {
            var name = card.Source.SentenceName;
            var titles = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (row, key) in rows.Where(row => !run.Done.Contains(row.Key)))
            {
                if (CardFailure.WhyNot(row) is { } why)
                {
                    // Only listed, never read: told as it is.
                    run.Failed.Add(new AutoBackupRun.Failure(Title(row, titleOf), name, why, OnPc: false));
                    run.Done.Add(key);
                    handled++;
                }
                else
                {
                    titles.Add(row.Folder, Title(row, titleOf));
                }
            }

            if (titles.Count > 0)
            {
                // Before the card is connected to. Between two saves only a memory card in a slot gives way, as each of its
                // saves takes requests; OPL's card is read whole before any save is handed over.
                Poll(wanted, cancel);
                var inSlot = card.Kind == CardKind.Ps2Slot;
                progress.Report(CardTexts.AutoBackupBusy(name, Math.Min(handled + 1, of), of));
                var left = titles.Count;
                try
                {
                    await card.ReadSavesAsync(
                        [.. titles.Keys],
                        read =>
                        {
                            var title = titles.GetValueOrDefault(read.Folder) ?? BayWire.NameText(read.Folder);
                            if (backups.ToKeep(read) is not { Folders.Count: 0 } save)
                            {
                                run.Failed.Add(new AutoBackupRun.Failure(title, name, read.Save is null ? read.Problem ?? string.Empty : CardTexts.HoldsFolder, OnPc: false));
                            }
                            else
                            {
                                // What a copy cut short left is backed up too, marked as it may be incomplete (BackUpSave marks
                                // it), so it never pushes out a whole backup nor is offered back, and is told apart (I1).
                                var incomplete = backups.IsIncomplete(save);
                                try
                                {
                                    var same = backups.BackUpUnlessKept(save, card.Source, null).Same;
                                    if (incomplete)
                                    {
                                        run.KeptApart++;
                                    }
                                    else if (!same)
                                    {
                                        run.Copied++;
                                    }
                                }
                                catch (SaveBackupException ex)
                                {
                                    run.Failed.Add(new AutoBackupRun.Failure(title, name, ex.Message, OnPc: true));
                                }
                            }

                            run.Done.Add(Key(card, read.Folder));
                            handled++;
                            if (--left > 0)
                            {
                                // Between two saves: the one read is kept whole, and the next isn't asked for.
                                if (inSlot)
                                {
                                    Poll(wanted, cancel);
                                }
                                else
                                {
                                    cancel.ThrowIfCancellationRequested();
                                }

                                progress.Report(CardTexts.AutoBackupBusy(name, Math.Min(handled + 1, of), of));
                            }

                            return Task.CompletedTask;
                        },
                        cancel).ConfigureAwait(false);
                }
                catch (Exception ex) when (CardFailure.Is(ex) && ex is not OtherPs2Exception)
                {
                    // The card failed as a whole: told once with the saves it didn't reach, and tried again when the run goes on.
                    whole = false;
                    var unreached = titles.Keys.Count(folder => !run.Done.Contains(Key(card, folder)));
                    notRead.Add((at, CardTexts.CardNotRead(name, ex), unreached));
                    handled += unreached;
                    continue;
                }
            }

            run.CardsDone[CardKey(card)] = rows.Count;
        }

        // Recorded once every card was gone through, unless every save that needed copying failed on this PC (its saves
        // folder gone or full), so the next Connect tries again; a save's own problem doesn't stop the record.
        var now = clock.GetUtcNow();
        var since = store.Answer(run.ConsoleKey)?.LastRun;
        if (whole && (run.Copied > 0 || !run.Failed.Exists(failure => failure.OnPc)))
        {
            store.Ran(run.ConsoleKey, run.BayStarted, run.Card1Sign, run.Card2Sign, now);
        }

        var sentences = notRead.OrderBy(each => each.At).Select(each => each.Sentence).ToList();
        var failed = run.Failed.Count + notRead.Sum(each => each.Saves);
        CardNews news;
        if (failed > 0)
        {
            news = CardTexts.AutoBackupNotAll(
                [.. run.Failed.Select(failure => (failure.Title, failure.Card, failure.Message))],
                sentences,
                failed,
                othersDone: run.Done.Count > run.Failed.Count,
                run.KeptApart);
        }
        else
        {
            news = CardTexts.AutoBackedUp(run.Copied, now, since, run.KeptApart, others: of > run.KeptApart);
            if (sentences.Count > 0)
            {
                news = news with { Kind = CardNewsKind.Warn, Detail = news.Detail + " " + string.Join(" ", sentences) };
            }
        }

        return new AutoBackupEnd(AutoBackupState.Done, news);
    }

    // Gives way, or stops, between two requests: Cancel first, as nothing is recorded either way.
    private static void Poll(CancellationToken wanted, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        wanted.ThrowIfCancellationRequested();
    }

    // Changed since the last run, or can't tell now.
    private static bool Differs(string? now, string? last) => now is null || !string.Equals(now, last, StringComparison.Ordinal);

    // One of the PS2's memory cards, or OPL's cards on its hard disk, by the console key that starts its source's key.
    private static bool OfThePs2(CardSource source, string consoleKey) =>
        source.Kind is CardSourceKind.Ps2Slot or CardSourceKind.OplOnHdd && source.Key.StartsWith(consoleKey + "|", StringComparison.Ordinal);

    private static (CardSourceKind Kind, string Key) CardKey(ICard card) => (card.Source.Kind, card.Source.Key);

    private static (CardSourceKind Kind, string Key, string Folder) Key(ICard card, string folder) => (card.Source.Kind, card.Source.Key, folder);

    // A card's rows, each with its key among the saves gone through: from the second folder of one name on (SaveRow.SharesName),
    // which is only told, the name and how many came before it, with a character no folder's name has, so that telling it never
    // marks the first as gone through.
    private static List<(SaveRow Row, (CardSourceKind Kind, string Key, string Folder) Key)> Keyed(ICard card, IReadOnlyList<SaveRow> saves)
    {
        var before = new Dictionary<string, int>(StringComparer.Ordinal);
        var rows = new List<(SaveRow Row, (CardSourceKind Kind, string Key, string Folder) Key)>();
        foreach (var row in saves)
        {
            var count = before.GetValueOrDefault(row.Folder);
            before[row.Folder] = count + 1;
            rows.Add((row, Key(card, count == 0 ? row.Folder : string.Create(CultureInfo.InvariantCulture, $"{row.Folder}/{count}"))));
        }

        return rows;
    }

    private static string Title(SaveRow row, Func<DiscId, string?> titleOf) => SaveNames.Title(row.Sys, row.Folder, titleOf);
}
