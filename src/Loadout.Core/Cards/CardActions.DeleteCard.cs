using Loadout.Bay;
using Loadout.Core;

namespace Loadout.Cards;

/// <summary>Delete this card…'s plan and the one of Put it back, after it or from a whole-card backup.</summary>
public static partial class CardActions
{
    /// <summary>
    /// Delete this card…'s plan for OPL's game card on the PS2's hard disk, its file <paramref name="size"/> bytes and
    /// <paramref name="modified"/> as listed, used as <paramref name="use"/> says: one question, whoever uses it,
    /// its items the first 8 saves, each with its day, and "and 3 more", as Format…'s; and the choice, which keeps what the
    /// question said, so the job stops at anything else. It works on a card that is only read for its file's name or its files that
    /// don't add up, and on one that can't be read as a card; what keeps it off is the pane's (<see cref="CardPane"/>).
    /// </summary>
    public static DeleteCardPlan PlanDeleteCard(CardTarget card, CardUse use, long size, DateTime? modified, Func<DiscId, string?> titleOf)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(use);
        ArgumentNullException.ThrowIfNull(titleOf);
        if (card.Card.Kind != CardKind.OplOnHdd)
        {
            throw new ArgumentException("Only OPL's game card on the PS2's hard disk is deleted.", nameof(card));
        }

        // Its one user as the list names the card, with its region where another card reads alike.
        var games = use.Games;
        var shown = card.Card.Source.Name.EndsWith(CardNames.SlotTwoSuffix, StringComparison.Ordinal) ? card.Card.Source.Name[..^CardNames.SlotTwoSuffix.Length] : card.Card.Source.Name;
        if (games is [var only] && shown.StartsWith(only.Title + " (", StringComparison.Ordinal))
        {
            use = use with { Users = [.. use.Users.Select(user => user with { Title = shown })] };
        }

        var read = card.Read;
        var saves = read.State == CardState.Ready ? SavesOf(read) : [];
        var items = Items([.. saves.Take(FormatItemsShown)], titleOf);
        if (saves.Count > FormatItemsShown)
        {
            items.Add(CardTexts.AndMore(saves.Count - FormatItemsShown));
        }

        var question = CardTexts.DeleteCardQuestion(new CardDeleteAsk(
            card.Card.Source.SentenceName, CardImage.SizeMb(size), use.Users, use.Unread, use.Installed, read.IsEmpty, saves.Count > 0, read.State != CardState.Ready, items)
        {
            Unlisted = read.Unlisted,
            CanGoBack = card.Card.Source.OplCardName is not { } name || BayWire.IsFileName(name + ".bin"),
        });
        return new DeleteCardPlan(question, new DeleteCardChoice(card, size, modified, use, read.IsEmpty));
    }

    /// <summary>
    /// Put it back's plan, from a look at the PS2 over a connection of its own: the question, or a message (OK only) saying why the
    /// card can't go back now, Loadout Bay's failure among them, which <paramref name="note"/> is told for the log. Throws <see cref="OperationCanceledException"/> when cancelled.
    /// </summary>
    public static async Task<PutCardBackPlan> PlanPutCardBackAsync(OplHddCard card, OplCardBack back, CancellationToken ct, Action<Exception>? note = null)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(back);
        try
        {
            var (refusal, later, users, bytes) = await card.LookToPutBackAsync(back, ct).ConfigureAwait(false);
            return refusal is not null
                ? new PutCardBackPlan(refusal, null) { Refused = card.RefusedNews(refusal, back, later), NoRoom = later == OplHddCard.PutBackLater.WithRoom, Bytes = bytes }
                : new PutCardBackPlan(CardTexts.PutCardBackQuestion(card.Source.SentenceName, back.Saves, users), new PutCardBackChoice(card, back));
        }
        catch (LoadoutBayException ex)
        {
            note?.Invoke(ex);
            var news = card.NotStartedNews(ex, back);
            return new PutCardBackPlan(CardTexts.Refused(news.Headline, news.Detail), null) { Refused = news };
        }
    }

    // The saves a question of a whole card lists and counts: the rows neither locked nor owned by another tab.
    private static List<SaveRow> SavesOf(CardRead read) =>
        [.. read.Saves.Where(row => read.Facts is not { } facts || CardRules.Lock(facts, row.Folder).Kind == SaveLockKind.None)];
}
