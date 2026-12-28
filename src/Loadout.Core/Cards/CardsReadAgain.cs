using Loadout.Bay;

namespace Loadout.Cards;

/// <summary>
/// The read of the PS2's memory cards that follows a job of the Memory cards tab (C17-1), for the links of the job's news
/// that go by what a card holds now: Put it back and Put them back. The news shows, its link with it,
/// as that read begins, and until it lands the tab lists the cards as they were before the job: a plan made of that would say
/// of each save just deleted that it is on the card again. So the link's job first gets its card as it is now, behind its busy
/// line from the click on: a memory card waits for that read; any other card, OPL's on the PS2's hard disk above all, which
/// the tab reads only after the memory cards (on a console it lists "Reading…" for about 7 seconds after the news), is read by
/// the job itself. The link isn't held back instead: it would come some seconds after the news it belongs to, and never when
/// that read fails. A read that failed is made once more, its failure then the job's, so no plan is ever made of a read from
/// before the change. A job on a memory card pressed on the tab while that read is under way waits for it the same way, and
/// is pressed again by what it lists (<see cref="PressWaits"/>).
/// <para>
/// While a job of the tab asks or runs, no read that comes due or lands is listed, but one that the job itself waits for
/// (<see cref="ThenAsync"/>): it is owed until the job ends. Else the cards could be swapped and read again between a press and the
/// question's yes, and the yes, said of the old card, would pass the check that the card is as last read;
/// <see cref="ICard.AsRead"/> closes the same gap from the job's side.
/// </para>
/// </summary>
/// <param name="read">Reads the cards and gives what lists them, null when nothing is to be listed any more; throws when they can't be read.</param>
public sealed class CardsReadAgain(Func<Task<Action?>> read)
{
    private Task _last = Task.CompletedTask;

    // The PS2's cards were changed, or read, while the tab wasn't shown or a job of it asked or ran, and not listed since.
    private bool _owed;

    // A job of the tab asks or runs, and whether it waits for the cards' read now.
    private bool _jobRuns;
    private bool _jobWaits;

    /// <summary>Reads the cards again, as a job ended: a link clicked from now on goes by this read. While another job asks or runs, its end does.</summary>
    public Task ReadAsync()
    {
        if (Holds)
        {
            _owed = true;
            return Task.CompletedTask;
        }

        _owed = false;
        return _last = ReadAndListAsync();
    }

    /// <summary>The read that is under way, or one from now on where none is.</summary>
    public Task NowAsync() => _last.IsCompleted ? ReadAsync() : _last;

    /// <summary>A job of the tab begins, before its question: the cards stay listed as they are until it ends.</summary>
    public void JobBegins() => _jobRuns = true;

    /// <summary>The job ended: the cards are read and listed again from now on; <see cref="ShownAsync"/> reads what it left owed.</summary>
    public void JobEnded() => _jobRuns = false;

    private bool Holds => _jobRuns && !_jobWaits;

    private async Task ReadAndListAsync()
    {
        if (await read().ConfigureAwait(true) is not { } list)
        {
            return;
        }

        // It landed while a job asks or runs: read once more at its end, as the job may change the cards too.
        if (Holds)
        {
            _owed = true;
            return;
        }

        list();
    }

    /// <summary>
    /// Another page gave the PS2 a card, or removed a game: the cards listed are from before that, so they are read again, at once
    /// while the tab is <paramref name="shown"/>, else when it is next (<see cref="ShownAsync"/>).
    /// </summary>
    public Task ChangedAsync(bool shown)
    {
        if (shown)
        {
            return ReadAsync();
        }

        _owed = true;
        return Task.CompletedTask;
    }

    /// <summary>The tab is shown, or its job ended while it is: the read owed since another page changed the PS2's cards (<see cref="ChangedAsync"/>), or since one came during the job, if any.</summary>
    public Task ShownAsync() => _owed ? ReadAsync() : Task.CompletedTask;

    /// <summary>The cards were read by a Connect: nothing is owed any more.</summary>
    public void Read() => _owed = false;

    /// <summary>
    /// Whether a job pressed now on the tab first waits for the cards' read, as the news' links do (<see cref="ThenAsync"/>):
    /// <paramref name="command"/> starts a job that reads or changes a card (<see cref="WaitsAs"/>), one of <paramref name="cards"/>
    /// (the card pressed on, and the cards Copy to… or Restore… may go to) is a memory card in the PS2, and the cards listed are
    /// not yet those after the last job: its read is under way, failed, or owed. The job is then
    /// pressed again by what that read lists: its card, its saves by folder, its question; never refused for the change the last
    /// job made, never judged against an older read.
    /// </summary>
    /// <summary>
    /// The news of a job whose wait for the cards' read (<see cref="ThenAsync"/>) its Cancel stopped: its own work's
    /// "… stopped", nothing done ("Deleting stopped" / "Nothing was deleted."), so the news of the job before it never comes back
    /// in its place, as if the save just cancelled was deleted.
    /// </summary>
    public static CardNews Stopped(CardWork work) => CardTexts.Stopped(work, [], 0);

    public bool PressWaits(CardCommand command, IEnumerable<CardKind> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        return (_owed || !_last.IsCompletedSuccessfully) && WaitsAs(command) is not null && cards.Contains(CardKind.Ps2Slot);
    }

    /// <summary>
    /// The work of the job <paramref name="command"/> starts, as a wait for the cards' read before it is told when it stops
    /// (<see cref="PressWaits"/>); null for a command that never waits: one that changes only this PC, a job on OPL's cards
    /// alone, or what opens File Explorer or ejects a drive.
    /// </summary>
    public static CardWork? WaitsAs(CardCommand command) => command switch
    {
        CardCommand.BackUp or CardCommand.BackUpWholeCard => CardWork.BackUp,
        CardCommand.Export => CardWork.Export,
        CardCommand.CopyTo => CardWork.Copy,
        CardCommand.Restore => CardWork.Restore,
        CardCommand.Delete => CardWork.Delete,
        CardCommand.AddFromFile => CardWork.Add,
        CardCommand.Format => CardWork.Format,
        _ => null,
    };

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
    /// For a job of the tab: what <paramref name="listed"/> gives once the cards listed are those after the last job, and after what another page
    /// changed: at once when they are, else after <paramref name="waits"/> was told and the read landed, which is listed though the job runs. Throws what a second read that failed threw, and
    /// <see cref="OperationCanceledException"/> when <paramref name="ct"/> stops the wait; the read itself goes on.
    /// </summary>
    public async Task<T> ThenAsync<T>(Func<T> listed, Action waits, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(listed);
        ArgumentNullException.ThrowIfNull(waits);
        if (_owed || !_last.IsCompletedSuccessfully)
        {
            waits();
            _jobWaits = true;
            try
            {
                await (_owed ? ReadForTheJob() : _last).WaitAsync(ct).ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException && !(ex is OperationCanceledException && ct.IsCancellationRequested))
            {
                // Whatever the read failed with, a job pressed after it never keeps meeting that read (PressWaits).
                await ReadForTheJob().WaitAsync(ct).ConfigureAwait(true);
            }
            finally
            {
                _jobWaits = false;
            }
        }

        return listed();
    }

    // A read only the job waits for. Cancel leaves it without anyone to wait for it: a failure of it then is nobody's, no error
    // of Loadout's own.
    private Task ReadForTheJob()
    {
        var again = ReadAsync();
        _ = again.ContinueWith(
            static ended => _ = ended.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return again;
    }
}
