using Loadout.Bay;

namespace Loadout.Cards;

/// <summary>What a Memory cards tab's job is, for the news it ends with when something stops it: its kind of work, how many saves it was for, its Cancel, and its card.</summary>
public sealed record CardJobFrame(CardWork Work, int Of, CancellationToken Stop)
{
    /// <summary>The card the job is about, which names a card failure that isn't a plan's read's; null for none.</summary>
    public CardTarget? Card { get; init; }

    /// <summary>The news link the job follows, Put it back's or Put them back's after a delete of saves, as <see cref="CardChoice.Follows"/>; null for none.</summary>
    public CardNewsLink? Follows { get; init; }

    /// <summary>Told a failure whose own words the news leaves out, for the log; null for nobody.</summary>
    public Action<Exception>? Note { get; init; }
}

/// <summary>
/// A plan's read of a card failed (Copy to…'s or Add from a file…'s, <see cref="CardActions"/>): which card it was reading,
/// and why (<see cref="Exception.InnerException"/>: the card changed, was taken out, or Loadout Bay's failure).
/// </summary>
public sealed class CardReadFailedException(CardTarget card, Exception innerException) : Exception(innerException.Message, innerException)
{
    /// <summary>The card the plan was reading.</summary>
    public CardTarget Card { get; } = card;
}

/// <summary>
/// A Memory cards tab's job, from its start to its one end: whatever its plan, its question
/// or its run throws, the job ends once, with the news it ends with, so PS2 Setup is never left busy and closing Loadout
/// always finishes.
/// </summary>
public static class CardJobLife
{
    /// <summary>
    /// Runs <paramref name="body"/> (the plan, its question and the run, giving the news, or null for a question answered
    /// with Cancel or a message), then <paramref name="end"/> once, with that news or the news of what stopped it
    /// (<see cref="StoppedBy"/>); an error nothing handled goes to <paramref name="unexpected"/> first, for the log.
    /// </summary>
    public static async Task<CardNews?> RunAsync(Func<Task<CardNews?>> body, CardJobFrame frame, Action<Exception> unexpected, Action<CardNews?> end)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(unexpected);
        ArgumentNullException.ThrowIfNull(end);
        CardNews? news;
        try
        {
            news = await body().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            var stopped = StoppedBy(ex, frame);
            if (stopped.Unexpected)
            {
                unexpected(ex);
            }
            else if (frame.Follows is not null && Ps2CardReader.DidntAnswer(ex))
            {
                frame.Note?.Invoke(ex);
            }

            news = stopped.News;
        }

        end(news);
        return news;
    }

    /// <summary>
    /// Runs the part of a job from before its plan, through its question, to its end, while it holds what
    /// <paramref name="hold"/> gives (the backups it may put on a card, <see cref="SaveBackups.Use"/>; null for none), so none
    /// goes while the user chooses. <paramref name="hold"/> runs on the thread pool, as it looks at files, and
    /// <paramref name="body"/> in the caller's context. Given back whatever the body does: its news, a question answered with
    /// Cancel, a refusal, a cancel or an error; on the thread pool too, as that waits while another thread writes or moves a
    /// backup, and before this ends.
    /// </summary>
    public static async Task<CardNews?> HoldingAsync(Func<IDisposable?> hold, Func<Task<CardNews?>> body)
    {
        ArgumentNullException.ThrowIfNull(hold);
        ArgumentNullException.ThrowIfNull(body);
        var held = await Task.Run(hold).ConfigureAwait(true);
        try
        {
            return await body().ConfigureAwait(true);
        }
        finally
        {
            if (held is not null)
            {
                await Task.Run(held.Dispose).ConfigureAwait(true);
            }
        }
    }

    /// <summary>
    /// The news a job ends with when <paramref name="ex"/> stops it outside the runner, and whether it is an error nothing
    /// handled, for the log: the job's own Cancel, none; another PS2 at the address
    /// (<see cref="CardTexts.AnotherPs2"/>); a plan's read of a card (<see cref="CardReadFailedException"/>, or
    /// the frame's card) that found it changed, M13 (<see cref="CardTexts.CardChanged"/>), taken out, M14
    /// (<see cref="CardTexts.TakenOut"/>) or its drive taken out, M19 (<see cref="CardTexts.DriveTakenOut"/>), nothing done;
    /// any other card failure (<see cref="CardFailure.Is"/>) the job's, nothing done (<see cref="CardTexts.JobFailed"/>);
    /// anything else (a cancel not of the job's own, a list of backups that can't be read, a save file's reader that breaks)
    /// <see cref="CardTexts.JobStopped"/>, for the log. A job that follows a news link (<see cref="CardJobFrame.Follows"/>) keeps it,
    /// also when cancelled, as nothing was written (<see cref="CardTexts.NotPutBack"/>).
    /// </summary>
    public static (CardNews? News, bool Unexpected) StoppedBy(Exception ex, CardJobFrame frame)
    {
        ArgumentNullException.ThrowIfNull(ex);
        ArgumentNullException.ThrowIfNull(frame);
        var stopped = Plain(ex, frame);
        return frame.Follows is { } link && !stopped.Unexpected
            ? (CardTexts.NotPutBack(link, stopped.News ?? CardTexts.Stopped(frame.Work, [], frame.Of), ex), false)
            : stopped;
    }

    private static (CardNews? News, bool Unexpected) Plain(Exception ex, CardJobFrame frame)
    {
        var (failure, card) = ex is CardReadFailedException read ? (read.InnerException ?? read, read.Card) : (ex, frame.Card);
        var name = card?.Card.Source.SentenceName;
        return failure switch
        {
            OperationCanceledException when frame.Stop.IsCancellationRequested => (null, false),
            OtherPs2Exception other => (CardTexts.AnotherPs2(other), false),
            CardChangedException when name is not null => (CardTexts.CardChanged(name), false),
            CardTakenOutException when card?.Card.Source.Slot is { } slot => (CardTexts.TakenOut(slot, frame.Work, [], frame.Of, null), false),
            CardTakenOutException when card?.Card.Kind == CardKind.OplOnDrive => (CardTexts.DriveTakenOut(card.Drive ?? name!, frame.Work, 0, frame.Of), false),
            _ when failure is not OperationCanceledException && CardFailure.Is(failure) => (CardTexts.JobFailed(frame.Work, failure.Message, [], frame.Of), false),
            _ => (CardTexts.JobStopped, true),
        };
    }
}
