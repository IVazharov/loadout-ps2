using Loadout.Bay;

namespace Loadout.Cards;

/// <summary>
/// The read of the PS2's memory cards that follows a job of the Memory cards tab (C17-1), for the links of the job's news
/// that go by what a card holds now: Put it back and Put them back (the calls review's I1). The news shows, its link with it,
/// as that read begins, and until it lands the tab lists the cards as they were before the job: a plan made of that would say
/// of each save just deleted that it is on the card again. So the link's job first gets its card as it is now, behind its busy
/// line from the click on: a memory card waits for that read; any other card, OPL's on the PS2's hard disk above all, which
/// the tab reads only after the memory cards (on a console it lists "Reading…" for about 7 seconds after the news), is read by
/// the job itself. The link isn't held back instead: it would come some seconds after the news it belongs to, and never when
/// that read fails. A read that failed is made once more, its failure then the job's, so no plan is ever made of a read from
/// before the change.
/// </summary>
/// <param name="read">Reads the cards and lists them; throws when they can't be read.</param>
public sealed class CardsReadAgain(Func<Task> read)
{
    private Task _last = Task.CompletedTask;

    /// <summary>Reads the cards again, as a job ended: a link clicked from now on goes by this read.</summary>
    public Task ReadAsync() => _last = read();

    /// <summary>
    /// The card a link goes back to, as it is now; null when <paramref name="listed"/> gives none. A memory card in the PS2 is
    /// the one listed once the cards are read again (<see cref="ThenAsync"/>), as its rules need the PS2's setup that read has;
    /// any other card is read by <paramref name="readNow"/>, whatever was read of it. <paramref name="reads"/> is told before
    /// either takes any time.
    /// </summary>
    public async Task<CardTarget?> CardAsync(Func<CardTarget?> listed, Func<CardTarget, Task<CardTarget?>> readNow, Action reads, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(listed);
        ArgumentNullException.ThrowIfNull(readNow);
        ArgumentNullException.ThrowIfNull(reads);
        if (listed() is { Card.Kind: not CardKind.Ps2Slot } card)
        {
            reads();
            return await readNow(card).ConfigureAwait(true);
        }

        return await ThenAsync(listed, reads, ct).ConfigureAwait(true);
    }

    /// <summary>
    /// What <paramref name="listed"/> gives once the cards listed are those after the last job: at once when they are, else
    /// after <paramref name="waits"/> was told and the read landed. Throws what a second read that failed threw, and
    /// <see cref="OperationCanceledException"/> when <paramref name="ct"/> stops the wait; the read itself goes on.
    /// </summary>
    public async Task<T> ThenAsync<T>(Func<T> listed, Action waits, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(listed);
        ArgumentNullException.ThrowIfNull(waits);
        if (!_last.IsCompletedSuccessfully)
        {
            waits();
            try
            {
                await _last.WaitAsync(ct).ConfigureAwait(true);
            }
            catch (LoadoutBayException)
            {
                var again = ReadAsync();

                // Cancel leaves it without anyone to wait for it: a failure of it then is nobody's, no error of Loadout's own.
                _ = again.ContinueWith(
                    static ended => _ = ended.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                await again.WaitAsync(ct).ConfigureAwait(true);
            }
        }

        return listed();
    }
}
