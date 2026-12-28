using Loadout.Bay;
using Loadout.Cards;

namespace Loadout.Files;

/// <summary>
/// The look at the hard disk's list of games and partitions before a repair (<see cref="FilesRunner.PlanRepairAsync"/>): the
/// <see cref="Question"/> where it can be repaired, else what to tell, <see cref="Result"/>.
/// </summary>
public sealed record RepairPlan
{
    public FileQuestion? Question { get; init; }

    public FilesResult? Result { get; init; }

    /// <summary>What Loadout Bay found, for the row under HARD DISK; null where it couldn't look.</summary>
    public BayPartitionCheck? Check { get; init; }

    internal string? ConsoleKey { get; init; }

    internal string Host { get; init; } = string.Empty;

    internal static RepairPlan Of(BayPartitionCheck check, string host, string? consoleKey) => FilesTexts.IsRepairable(check)
        ? new RepairPlan { Check = check, Host = host, ConsoleKey = consoleKey, Question = FilesTexts.AskRepair(check) }
        : new RepairPlan
        {
            Check = check,
            Host = host,
            ConsoleKey = consoleKey,
            Result = new FilesResult(check.State == BayPartitionListState.Whole ? FilesTexts.RepairAnswered(check) : FilesTexts.ListDamaged(check)) { ReadAgain = true, DiskChanged = true },
        };
}

public sealed partial class FilesRunner
{
    /// <summary>
    /// Looks at the hard disk's list on a connection of its own, changing nothing: the question before a repair where Loadout Bay can make
    /// one, else what to tell. For a page whose read of the disk failed, once the person asks. <paramref name="host"/> is the PS2's address,
    /// for the news where another answers at it later.
    /// </summary>
    public async Task<RepairPlan> PlanRepairAsync(string host, IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(progress);
        try
        {
            using var bay = await ConnectAsync(progress, cancellationToken).ConfigureAwait(false);
            progress.Report(FilesTexts.LookingAtList);
            var key = (await bay.GetConsoleInfoAsync(cancellationToken).ConfigureAwait(false)).ConsoleKey;
            return RepairPlan.Of(LogList(await bay.CheckPartitionsAsync(cancellationToken).ConfigureAwait(false)), host, key);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new RepairPlan { Result = new FilesResult(FilesTexts.RepairStopped) };
        }
        catch (LoadoutBayException ex)
        {
            return new RepairPlan { Result = new FilesResult(FilesTexts.ListNotLookedAt(ex.Message)) };
        }
    }

    /// <summary>
    /// Repairs the list <paramref name="plan"/> asked about, on a connection of its own; <paramref name="answer"/> is the person's yes to
    /// that question, without which nothing may call this. The list is looked at again first: unless it is, in every number, what the
    /// question said, nothing is sent, and <see cref="FilesResult.AgainRepair"/> has the question as it is now, where there is one. No
    /// Cancel is heard once the repair is asked for. After it all that was read of the disk is read again (<see cref="FilesResult.DiskChanged"/>).
    /// </summary>
    public async Task<FilesResult> RepairListAsync(RepairPlan plan, FileAnswer answer, IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(progress);
        if (plan.Question is null || plan.Check is not { } asked)
        {
            throw new InvalidOperationException("There is nothing to repair.");
        }

        var started = clock.GetTimestamp();
        var sent = false;
        FilesResult result;
        try
        {
            using var bay = await ConnectAsync(progress, cancellationToken).ConfigureAwait(false);
            progress.Report(FilesTexts.LookingAtList);
            if (await IsAnotherAsync(bay, plan.Host, plan.ConsoleKey, cancellationToken).ConfigureAwait(false) is { } another)
            {
                result = another;
            }
            else
            {
                // Nothing is repaired while closing's question stands: the look comes after it, and once more where it came up meanwhile.
                BayPartitionCheck now;
                do
                {
                    await WhileHeldAsync(Held, bay, cancellationToken).ConfigureAwait(false);
                    now = await bay.CheckPartitionsAsync(cancellationToken).ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();
                }
                while (now == asked && !Begins(FilesTexts.Repairing));

                if (now != asked)
                {
                    var again = RepairPlan.Of(LogList(now), plan.Host, plan.ConsoleKey);
                    result = again.Result ?? new FilesResult(FilesTexts.ListDamaged(now)) { AgainRepair = again };
                }
                else
                {
                    progress.Report(FilesTexts.Repairing);
                    sent = true;
                    var after = LogList(await bay.RepairPartitionsAsync(confirmed: true, CancellationToken.None).ConfigureAwait(false));
                    result = new FilesResult(FilesTexts.RepairAnswered(after)) { ReadAgain = true, DiskChanged = true };
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            result = new FilesResult(FilesTexts.RepairStopped);
        }
        catch (LoadoutBayException ex)
        {
            // One the disk failed or took only a part of, or whose answer didn't come or can't be read; one Loadout Bay refused wasn't begun.
            var unsure = sent && (ex.DiskChangeFailed || ex.ChangeHeld || ex.Status == 0);
            result = new FilesResult(unsure ? FilesTexts.RepairNotFinished : FilesTexts.ListNotLookedAt(ex.Message)) { ReadAgain = sent, DiskChanged = sent };
        }

        Log(result.News, clock.GetElapsedTime(started));
        return result;
    }

    // Loadout Bay's own reason goes to the Logs page: the news say it in fewer words.
    private BayPartitionCheck LogList(BayPartitionCheck check)
    {
        if (check.Reason.Length > 0)
        {
            log.Add("The hard disk's list of games and partitions: " + check.Reason);
        }

        return check;
    }
}
