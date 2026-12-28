using Loadout.Cards;

namespace Loadout.Files;

/// <summary>The jobs on the partition OPL uses.</summary>
public sealed partial class FilesJobs
{
    /// <summary>
    /// Told of each result that changed which partition OPL uses, or may have, or removed one, with the console key of the PS2
    /// (<see cref="OplMoveLook.Ran"/>); null for nobody.
    /// </summary>
    public Action<string?, FilesResult>? OplChanged { get; init; }

    /// <summary>What the removal of a partition OPL left needs beside a connection; null where there is none.</summary>
    public OplRunParts? Opl { get; init; }

    /// <summary>
    /// "Choose the partition…": which partition has OPL's files, while its setting is lost, and the setting written again.
    /// <paramref name="last"/> gives the one OPL used by what this PC knows of the PS2 with a console key.
    /// </summary>
    public Task ChooseOplAsync(Func<string?, string?> last)
    {
        ArgumentNullException.ThrowIfNull(last);
        return RunAsync(FilesJobKind.ChooseOpl, async job =>
        {
            job.Worded = OfDisk(job);
            var key = job.Context.Setup.Info.ConsoleKey;
            if (page.Unsaved.Any)
            {
                // They are of the settings in the partition Loadout goes by now.
                return new FilesResult(FilesTexts.OplNotChanged(FilesTexts.OplUndoSetupFirst));
            }

            var plan = await DoAsync(job, lines => job.Runner.PlanChooseOplAsync(job.Context, last(key), lines, job.Token)).ConfigureAwait(true);
            if (plan.Refusal is { } refusal)
            {
                return Ran(job, refusal);
            }

            if (!Yes(job, plan.Question, out var answer) || answer is null)
            {
                return null;
            }

            job.Runs([]);
            return Ran(job, await DoAsync(job, lines => job.Runner.ChooseOplAsync(job.Context, plan, plan.PartitionOf(answer), lines, job.Token)).ConfigureAwait(true));
        });
    }

    // Remove partition… of one that OPL left: first, only where the PS2 can't show it, how it was started.
    private async Task<FilesResult?> RemoveOldOplAsync(Job job, Place partition)
    {
        OldOplPlan? asked = null;
        FileAnswer? said = null;
        try
        {
            while (true)
            {
                var (before, answered) = (asked, said);
                var plan = await DoAsync(job, lines => job.Runner.PlanRemoveOldOplAsync(partition, job.Context, lines, job.Token, Before(partition), before, answered)).ConfigureAwait(true);
                if (plan.StartQuestion is not { } question)
                {
                    return NotAsked(plan.Removal) is { } not ? Ran(job, not) : await RemoveAsync(
                        job, plan.Removal, OldOplRemoval.Files(plan.Menus), (answer, lines) => job.Runner.RemoveOldOplAsync(plan, answer, lines, job.Token)).ConfigureAwait(true);
                }

                asked = plan;
                if (!Yes(job, question, out said) || said is null)
                {
                    return null;
                }
            }
        }
        finally
        {
            asked?.Dispose();
        }
    }
}
