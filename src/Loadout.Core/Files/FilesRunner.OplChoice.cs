using Loadout.Bay;
using Loadout.Cards;

namespace Loadout.Files;

// OPL's setting is lost: the look for the partitions that have OPL's files, and the write of the one chosen.
public sealed partial class FilesRunner
{
    /// <summary>
    /// Which partition OPL can be given again, and the question (<see cref="OplChoices.PlanAsync"/>), on a connection of its own.
    /// <paramref name="last"/> is the one it used by what this PC knows (<see cref="OplMoveLook.LastOf"/>).
    /// </summary>
    public async Task<OplChoicePlan> PlanChooseOplAsync(FilesContext context, string? last, IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(progress);
        try
        {
            using var bay = await ConnectAsync(progress, cancellationToken).ConfigureAwait(false);
            return await OplChoices.PlanAsync(bay, context, last, progress, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new OplChoicePlan([]) { Refusal = new FilesResult(FilesTexts.OplStoppedBefore) };
        }
        catch (LoadoutBayException ex)
        {
            return new OplChoicePlan([]) { Refusal = new FilesResult(FilesTexts.OplNotRead(ex.Message)) };
        }
    }

    /// <summary>
    /// Writes OPL's setting for <paramref name="partition"/>, one of <paramref name="plan"/>'s. The PS2 has to be the one asked about, and its
    /// setting still lost, which Loadout Bay looks at itself. A Cancel ends only what comes before.
    /// </summary>
    public async Task<FilesResult> ChooseOplAsync(FilesContext context, OplChoicePlan plan, string partition, IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(progress);
        if (!plan.Partitions.Contains(partition))
        {
            throw new ArgumentException("The question didn't offer this partition.", nameof(partition));
        }

        var started = clock.GetTimestamp();
        FilesResult result;
        var asked = false;
        try
        {
            using var bay = await ConnectAsync(progress, cancellationToken).ConfigureAwait(false);
            if (await IsAnotherAsync(bay, context.Setup.Host, context.Setup.Info.ConsoleKey, cancellationToken).ConfigureAwait(false) is { } another)
            {
                result = another;
            }
            else
            {
                var line = FilesTexts.OplChoosing(BayWire.NameText(partition));
                do
                {
                    await WhileHeldAsync(Held, bay, cancellationToken).ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();
                }
                while (!Begins(line));

                progress.Report(line);
                asked = true;
                var now = await bay.ChooseOplAsync(partition, CancellationToken.None).ConfigureAwait(false);
                result = now.OplSetting == OplSetting.Named && now.OplPartition == partition
                    ? Moved(FilesTexts.OplChosen(BayWire.NameText(partition))) with { OplUses = partition }
                    : Moved(FilesTexts.OplChoiceUnsure) with { OplLost = now.OplSetting == OplSetting.Lost };
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested && !asked)
        {
            result = new FilesResult(FilesTexts.OplStoppedBefore);
        }
        catch (LoadoutBayException ex)
        {
            result = !asked ? new FilesResult(FilesTexts.OplNotChanged(ex.Message))
                : ex.Status == BayWire.StatusStale ? Moved(FilesTexts.OplSettingThere)
                : Moved(ex.Status == 0 ? FilesTexts.OplChoiceUnknown : FilesTexts.OplNotChanged(ex is BayGuardException { Reason.Length: > 0 } refused ? refused.Reason : ex.Message))
                    with { OplLost = true };
        }

        Log(result.News, clock.GetElapsedTime(started));
        return result;
    }
}
