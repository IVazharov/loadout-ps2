using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;

namespace Loadout.Files;

/// <summary>
/// The jobs on the hard disk's partitions and on its list: they are about a partition, or the disk, never about the folder shown. Each asks
/// by what the disk is right before its question, and after a change the places are read again whole.
/// </summary>
public sealed partial class FilesJobs
{
    // The files the last remove's copy couldn't read, for the next question about that partition.
    private RemovalAgain? _removeAgain;

    /// <summary>A game's title by its disc's ID, as the Memory cards tab names OPL's cards; null where it isn't known.</summary>
    public Func<DiscId, string?> TitleOf { get; init; } = _ => null;

    /// <summary>Make partition…: the sizes offered are those that fit now.</summary>
    public Task MakePartitionAsync() => RunAsync(FilesJobKind.MakePartition, async job =>
    {
        job.Worded = OfDisk(job);
        BayPartitions disk;
        try
        {
            disk = await DoAsync(job, lines => job.Runner.LookAsync((bay, ct) => bay.ListPartitionsAsync(ct), lines, job.Token)).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (job.Token.IsCancellationRequested)
        {
            return new FilesResult(FilesTexts.MakeStopped);
        }
        catch (LoadoutBayException ex)
        {
            // Its list was read as the tab opened: now it can't be, or there is no disk any more.
            return new FilesResult(FilesTexts.NoneMade(CardNewsKind.Error, ex.Message)) { ReadAgain = true, DiskChanged = ex.Status != 0 };
        }

        if (PartitionMaking.Off(disk, job.Context.Setup) is { } off)
        {
            return new FilesResult(FilesTexts.NoneMade(CardNewsKind.Warn, off)) { ReadAgain = true, DiskChanged = true };
        }

        if (!Yes(job, PartitionMaking.Ask(disk, job.Context.Setup), out var answer) || answer is null)
        {
            return null;
        }

        job.Runs([new Place(PlaceKind.Partition, answer.Text).Root]);
        return await DoAsync(job, lines => job.Runner.MakePartitionAsync(disk, job.Context.Setup, answer, lines, job.Token)).ConfigureAwait(true);
    });

    /// <summary>Remove partition…, of <paramref name="partition"/>, whatever is shown; one that OPL left goes its own way (FilesJobs.Opl.cs).</summary>
    public Task RemovePartitionAsync(Place partition)
    {
        ArgumentNullException.ThrowIfNull(partition);
        return RunAsync(FilesJobKind.RemovePartition, async job =>
        {
            job.Worded = OfDisk(job);
            if (OldOplRemoval.IsOld(partition.Name, job.Context.Setup.Info))
            {
                return await RemoveOldOplAsync(job, partition).ConfigureAwait(true);
            }

            var plan = await DoAsync(
                job, lines => job.Runner.PlanRemovePartitionAsync(partition, job.Context, lines, job.Token, Before(partition))).ConfigureAwait(true);
            return NotAsked(plan) ?? await RemoveAsync(job, plan, new Dictionary<string, byte[]?>(), (answer, lines) => job.Runner.RemovePartitionAsync(plan, answer, lines, job.Token)).ConfigureAwait(true);
        });
    }

    // Why there is no question. Off by now: the menu says so once the disk, or the setup, is read again.
    private static FilesResult? NotAsked(RemovalPlan plan) => plan.Refusal
        ?? (plan.Off is { } off ? new FilesResult(FilesTexts.NothingRemoved(off) with { Kind = CardNewsKind.Warn }) { ReadAgain = true, DiskChanged = true, SetupOld = plan.OffByNow } : null);

    // The question of a remove, and the remove, before which the PS2's settings files in menus get their new content.
    private async Task<FilesResult?> RemoveAsync(Job job, RemovalPlan plan, IReadOnlyDictionary<string, byte[]?> menus, Func<FileAnswer, IProgress<CardNews>, Task<FilesResult>> remove)
    {
        var drops = Drops(job, [plan.Partition.Root], menus.Select(file => (file.Key, file.Value)));
        if (!Yes(job, FilesTexts.WithLine(plan.Question!, _ => drops), out var answer) || answer is null)
        {
            return null;
        }

        job.Runs([plan.Partition.Root, .. menus.Keys]);
        job.Removes = plan.Partition;
        var result = await DoAsync(job, lines => remove(answer, lines)).ConfigureAwait(true);
        _removeAgain = result.AgainRemove ?? (result.News.Kind == CardNewsKind.Ok ? null : Before(plan.Partition));
        Last(() => OplChanged?.Invoke(job.Context.Setup.Info.ConsoleKey, result));
        return result;
    }

    /// <summary>Repair…: a look at the hard disk's list, its question where it can be mended, and the repair; asked again where the list is another by then.</summary>
    public Task RepairListAsync() => RunAsync(FilesJobKind.Repair, async job =>
    {
        job.Worded = OfDisk(job);
        var plan = await DoAsync(job, lines => job.Runner.PlanRepairAsync(job.Context.Setup.Host, lines, job.Token)).ConfigureAwait(true);
        while (true)
        {
            job.List = plan.Check;
            if (plan.Question is null)
            {
                return plan.Result;
            }

            if (!Yes(job, plan.Question, out var answer) || answer is null)
            {
                return null;
            }

            job.Runs([]);
            var asked = plan;
            var result = await DoAsync(job, lines => job.Runner.RepairListAsync(asked, answer, lines, job.Token)).ConfigureAwait(true);
            if (result.AgainRepair is not { } again)
            {
                // What the look found isn't so any more.
                job.List = null;
                return result;
            }

            plan = again;
        }
    });

    private RemovalAgain? Before(Place partition) => _removeAgain?.Partition == partition ? _removeAgain : null;

    // Another PS2's news speak of a copy, which none of these is.
    private static Func<CardNews, CardNews> OfDisk(Job job) => news =>
        job.Other is { Told: true, Headline: var answers } && news == FilesTexts.AnotherPs2(answers) ? FilesTexts.AnotherPs2ForDisk(answers) : news;

    // Whether PS2 Setup's read is old after a change of the disk: what its launchers start may have gone with a partition, a repair may have
    // brought OPL's partition back, and a new one may be the first that OPL can use.
    private static bool MadeSetupOld(Job job, FilesResult? result) => result is { DiskChanged: true } && job.Logged && job.Kind switch
    {
        FilesJobKind.Repair => true,
        FilesJobKind.RemovePartition => job.Removes is { } gone && (PartitionRemoval.IsStartedFrom(job.Context.Setup, gone) || !job.Context.Setup.HasOplPartition),
        _ => !job.Context.Setup.HasOplPartition,
    };
}
