using System.IO;
using Loadout.Cards;

namespace Loadout.App;

/// <summary>
/// The Memory cards tab's side of a change to a card that didn't finish: the put-right at a Connect, which PS2 Setup's read
/// runs (<see cref="CardPutRights"/>) and after which the PS2's cards are read again; and the ways out at the card (C17-4,
/// <see cref="CardActions.WaysOutAsync"/>): "Use the card as it is…" on OPL's card or a drive's card only read for such a
/// change, "Leave it as it is…" on a memory card whose record waits, each asked and run as a job of its own.
/// </summary>
public sealed partial class CardsTabViewModel
{
    // C17-4: the ways out of each card's change that didn't finish, by its key, with the read they were found for; and the
    // cards whose ways out are being looked for.
    private readonly Dictionary<string, (CardRead? Read, IReadOnlyList<CardChoice>? Ways)> _waysOut = new(StringComparer.Ordinal);
    private readonly HashSet<string> _waysReading = new(StringComparer.Ordinal);

    /// <summary>The put-right at a Connect, which PS2 Setup's read runs on its connection.</summary>
    internal CardPutRights PutRights => _services.PutRights;

    /// <summary>
    /// A put-right at a Connect closed or answered records of the PS2's cards: they are read again, and their ways out looked
    /// for again.
    /// </summary>
    public void PutRightDone()
    {
        _waysOut.Clear();
        ShowPane();
        _ = SafelyAsync(ReadPs2AgainAsync(Ps2Again.ReadAsync));
    }

    // True when a change to the card that didn't finish has a way out (CardActions.WaysOutAsync): OPL's card or a drive's card
    // only read for it, or a memory card whose record waits. Looked for off the UI thread for the card as read now, never
    // while a card job runs, whose own record of a memory card's write is open meanwhile; meanwhile as last found.
    private bool HasWayOut(CardItem card)
    {
        if (card.Kind is not (CardItemKind.MemoryCard or CardItemKind.OplOnHdd or CardItemKind.OplOnDrive) || card.Card is null)
        {
            return false;
        }

        var known = _waysOut.GetValueOrDefault(card.Key);
        if (_job is null && (known.Ways is null || !ReferenceEquals(known.Read, card.Read)) && _waysReading.Add(card.Key))
        {
            _ = ReadWaysOutAsync(card);
        }

        return known.Ways is { Count: > 0 };
    }

    // The records of a memory card's changes that wait, as its ways out were found: the line under its toolbar names them, and the list
    // marks their saves.
    private IReadOnlyList<Loadout.Persistence.CardJobRecord> WaitingOn(string key) =>
        _waysOut.GetValueOrDefault(key).Ways is { Count: > 0 } ways ? [.. ways.OfType<LeaveRecordChoice>().Select(way => way.Job)] : [];

    private async Task ReadWaysOutAsync(CardItem card)
    {
        var read = card.Read;
        try
        {
            IReadOnlyList<CardChoice> ways = [];
            if (TargetOf(card) is { } target)
            {
                try
                {
                    var open = await Task.Run(() => _services.Jobs.OpenFor(target.Card.Source));
                    ways = await CardActions.WaysOutAsync(target, _services.Jobs, open, CancellationToken.None);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
                {
                    _services.Log.Add("Loadout couldn't read the records of card changes that didn't finish: " + ex.Message);
                }
            }

            _waysOut[card.Key] = (read, ways);
            if (WaitingOn(card.Key).Count > 0)
            {
                // Its saves whose change waits are marked in the list; the ways out stand for the read so marked too.
                Rebuild();
                _waysOut[card.Key] = (card.Read, ways);
            }
            else if (_selectedCard?.Key == card.Key)
            {
                ShowPane();
                ShowSavePane();
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Unexpected(ex);
        }
        finally
        {
            _waysReading.Remove(card.Key);
        }
    }

    // The way out chosen: each of the card's ways out in turn, begun as a job (which changes only this PC) before its
    // question (Use the card as it is, Leave it as it is); then the card is read again. On the PS2's cards it needs Loadout
    // Bay's turn at its press (CardBay.AtPress), so M21's line comes before the question while another page uses Loadout Bay
    // or puts its cards right.
    private async Task WayOutAsync()
    {
        if (_selectedCard is not { } item || _waysOut.GetValueOrDefault(item.Key).Ways is not { Count: > 0 } ways)
        {
            return;
        }

        foreach (var way in ways)
        {
            var question = way switch
            {
                AbandonChoice abandon => CardActions.QuestionFor(abandon),
                LeaveRecordChoice leave => CardActions.QuestionFor(leave),
                _ => null,
            };
            if (question is null)
            {
                continue;
            }

            if (Begin(CardBay.AtPress(CardCommand.WayOut, TargetOf(item)), item.Key, cancels: false) is not { } job)
            {
                return;
            }

            job.UsesBay = item.Kind is CardItemKind.MemoryCard or CardItemKind.OplOnHdd;
            await LiveAsync(job, CardWork.Delete, 0, null, async () =>
            {
                _setup.CardJobAsks();
                return _setup.Confirm(CardQuestions.ToQuestion(question)) ? await RunAsync(job, way, CardCancelKind.Reading, null) : null;
            });
        }
    }
}
