using Loadout.Bay;
using Loadout.Cards;

namespace Loadout.Files;

/// <summary>
/// The jobs that change which partition OPL uses, from a press to their end. The PS2 does each by itself once it is asked for it: a Cancel stops a move
/// until its switch, closing Loadout stops none (<see cref="Leave"/>). Each looks itself whether the PS2 is the one shown, by its key.
/// </summary>
public sealed partial class FilesJobs
{
    /// <summary>
    /// "Change size…": the question with the sizes that fit now, and the move. <paramref name="wanted"/> is the room missing for what didn't fit, 0 for
    /// none; <paramref name="fromMessage"/>, that a message about missing room led here; <paramref name="asked"/>, the size a try again is about.
    /// </summary>
    public Task ChangeOplSizeAsync(long wanted = 0, bool fromMessage = false, OplSizeAsked? asked = null) => RunAsync(FilesJobKind.MoveOpl, async job =>
    {
        if (page.Unsaved.Any)
        {
            return new FilesResult(FilesTexts.OplNotChanged(FilesTexts.OplSaveSetupFirst));
        }

        if (HeldByFiles(job) is { } first)
        {
            return new FilesResult(FilesTexts.OplNotChanged(first));
        }

        var plan = await DoAsync(job, lines => job.Runner.PlanMoveOplAsync(job.Context, wanted, fromMessage, lines, job.Token, asked)).ConfigureAwait(true);
        if (plan.Refusal is { } refusal)
        {
            return Ran(job, refusal);
        }

        if (!Yes(job, plan.Question, out var answer) || answer is null)
        {
            return null;
        }

        job.Runs([]);
        var result = await DoAsync(job, lines => job.Runner.MoveOplAsync(plan, answer, lines, job.Token)).ConfigureAwait(true);
        return Ran(job, result.Next == OplNext.TryAgain ? result with { SizeAsked = plan.AskedOf(answer) } : result);
    });

    /// <summary>
    /// First, where "Loadout Bay wasn't updated" for want of room: the PS2 at the address of <paramref name="ps2"/> starts the Loadout Bay this Loadout
    /// brings from memory (<see cref="FilesRunner.StartBayAsync"/>). The page may have no read of it, as an older one tells too little; it reads it then.
    /// </summary>
    public Task StartBayAsync(ListedPs2 ps2)
    {
        ArgumentNullException.ThrowIfNull(ps2);
        return RunAsync(
            FilesJobKind.StartBay,
            async job =>
            {
                if (page.Unsaved.Any)
                {
                    return new FilesResult(FilesTexts.OplNotChanged(FilesTexts.OplSaveSetupFirst));
                }

                var result = await DoAsync(job, lines => job.Runner.StartBayAsync(ps2, lines, job.Token)).ConfigureAwait(true);
                job.Logged = true;
                return result;
            },
            ofFolder: false, host: ps2.Host);
    }

    /// <summary>"Switch OPL back to +OPL…", and on to a newer one: the question, which says what isn't there, and the switch.</summary>
    public Task SwitchOplAsync(string to)
    {
        ArgumentException.ThrowIfNullOrEmpty(to);
        return RunAsync(FilesJobKind.SwitchOpl, async job =>
        {
            if (page.Unsaved.Any)
            {
                return new FilesResult(FilesTexts.OplNotBegun(FilesTexts.OplStill(job.Context.Setup.Info.OplPartition), FilesTexts.OplSaveSetupFirst));
            }

            if (HeldByFiles(job) is { } first)
            {
                return new FilesResult(FilesTexts.OplNotBegun(FilesTexts.OplStill(job.Context.Setup.Info.OplPartition), first));
            }

            var plan = await DoAsync(job, lines => job.Runner.PlanSwitchOplAsync(job.Context, to, lines, job.Token)).ConfigureAwait(true);
            if (plan.Refusal is { } refusal)
            {
                return Ran(job, refusal);
            }

            if (!Yes(job, plan.Question, out _))
            {
                return null;
            }

            job.Runs([]);
            return Ran(job, await DoAsync(job, lines => job.Runner.SwitchOplAsync(plan, lines, job.Token)).ConfigureAwait(true));
        });
    }

    /// <summary>"Finish": what a change left to do, Loadout Bay's restart and the start-up menus, without a question: each menu's old file is kept.</summary>
    public Task FinishOplAsync() => RunAsync(FilesJobKind.FinishOpl, async job =>
    {
        if (page.Unsaved.Any)
        {
            return new FilesResult(FilesTexts.OplNotBegun(FilesTexts.OplMenuStill, FilesTexts.OplSaveSetupFirst));
        }

        if (HeldByFiles(job) is { } first)
        {
            return new FilesResult(FilesTexts.OplNotBegun(FilesTexts.OplMenuStill, first));
        }

        var plan = await DoAsync(job, lines => job.Runner.PlanFinishOplAsync(job.Context, lines, job.Token)).ConfigureAwait(true);
        if (plan.Refusal is { } refusal)
        {
            return Ran(job, refusal);
        }

        job.Runs([]);
        return Ran(job, await DoAsync(job, lines => job.Runner.FinishOplAsync(plan, lines, job.Token)).ConfigureAwait(true));
    });

    /// <summary>
    /// "Show its progress": a change found running on the PS2 at <paramref name="host"/>, to its end. The PS2 tells nothing else meanwhile, so the page
    /// may have no read of it.
    /// </summary>
    public Task WatchOplAsync(string host)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        return RunAsync(
            FilesJobKind.WatchOpl,
            async job =>
            {
                job.Runs([]);
                return Ran(job, await DoAsync(job, lines => job.Runner.WatchOplAsync(host, lines, job.Token)).ConfigureAwait(true));
            },
            host: host);
    }

    // Every way to a change of OPL's partition comes through here. A change to a file there that was cut short comes first, found already or still looked for: OPL's
    // next partition would leave the file behind, and what puts it right would then write into the one OPL left. Null for none.
    private string? HeldByFiles(Job job) =>
        files.FindsInOpl ? files.Bar is null ? FilesTexts.OplAnswerOnFiles : FilesTexts.OplAnswerBelow
        : putRights.LooksIn(job.Context.Setup.Info.ConsoleKey, place => PlacesPane.IsOpl(place, job.Context)) ? FilesTexts.OplFilesLooked
        : null;

    // What the next Connect needn't tell any more, before the page reads anything again.
    private FilesResult Ran(Job job, FilesResult result)
    {
        Last(() => OplChanged?.Invoke(result.ConsoleKey ?? job.Context.Setup.Info.ConsoleKey, result));
        return result;
    }
}
