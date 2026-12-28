using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>
/// Which partition OPL is given again while its setting is lost: the ones it can be given, the likeliest first, and the question; or
/// why there is none.
/// </summary>
public sealed record OplChoicePlan(IReadOnlyList<string> Partitions)
{
    /// <summary>Why there is nothing to ask; null with a question.</summary>
    public FilesResult? Refusal { get; init; }

    /// <summary>The question, whose picker has <see cref="Partitions"/>; null with a refusal.</summary>
    public FileQuestion? Question { get; init; }

    /// <summary>The partition an answer chose, for <see cref="LoadoutBayClient.ChooseOplAsync"/>.</summary>
    public string PartitionOf(FileAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        return Partitions[Question?.Picker is null ? 0 : answer.Option];
    }
}

/// <summary>Giving OPL its lost setting again (<see cref="OplSetting.Lost"/>): when it is offered, and the question.</summary>
public static class OplChoices
{
    /// <summary>Whether the choice is shown at all: only for a setting that is lost, never for one that can't be read, which may be whole.</summary>
    public static bool IsOffered(BayConsoleInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        return info.OplSetting == OplSetting.Lost;
    }

    /// <summary>Whether a reason is that OPL's setting is lost: beside it a page has the way to the choice (<see cref="FilesTexts.OplChooseLink"/>).</summary>
    public static bool LeadsHere(string reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        return reason.Contains(FilesTexts.OplChooseFirst, StringComparison.Ordinal);
    }

    /// <summary>
    /// The line the choice shows while it is off, the first that holds; null when it is on. The parameters are
    /// <see cref="OplMovePlans.Off"/>'s.
    /// </summary>
    public static string? Off(BayPartitions? disk, SetupSnapshot setup, bool installing, bool busy, bool unsaved, bool mustRepair = false, string? listError = null)
    {
        ArgumentNullException.ThrowIfNull(setup);
        return busy ? FilesTexts.OplWaitForJob
            : installing ? FilesTexts.OplWaitForInstall
            : unsaved ? FilesTexts.OplUndoSetupFirst
            : disk is null && !mustRepair ? OplMovePlans.NoList(setup, listError)
            : disk?.ApaJail ?? setup.Info.ApaJail ? FilesTexts.OplSharedDisk
            : mustRepair ? FilesTexts.RepairFirst
            : null;
    }

    /// <summary>
    /// Looks on <paramref name="bay"/> at every partition whose name starts with "+", and asks Loadout Bay of each whether OPL can be
    /// given it, changing nothing. <paramref name="last"/> is the partition OPL used by what this PC knows, null for nothing: it comes
    /// first, then the one Loadout's record names. One without OPL's files isn't told; a copy that isn't whole, or one that can't be
    /// chosen for another reason, is, with the reason.
    /// </summary>
    public static async Task<OplChoicePlan> PlanAsync(
        LoadoutBayClient bay, FilesContext context, string? last, IProgress<CardNews>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(context);
        var setup = context.Setup;
        OplChoicePlan Refused(CardNews news, bool readAgain = false) => new([]) { Refusal = new FilesResult(news) { ReadAgain = readAgain } };

        // Also after a choice whose answer was lost, and that was written: what the pages show is of the partition Loadout Bay went by before.
        OplChoicePlan There() => new([]) { Refusal = new FilesResult(FilesTexts.OplSettingThere) { ReadAgain = true, DiskChanged = true, SetupOld = true, OplMoved = true } };
        try
        {
            progress?.Report(FilesTexts.LookingForOplsFiles);
            var info = await bay.GetConsoleInfoAsync(cancellationToken).ConfigureAwait(false);
            if (ListedPs2.Of(setup.Host, setup.Info).Other(ListedPs2.Of(setup.Host, info)) is { } other)
            {
                return Refused(new CardNews(CardNewsKind.Warn, other.Headline, other.Detail), readAgain: true);
            }

            if (!IsOffered(info))
            {
                return info.OplSetting is not (OplSetting.Unread or OplSetting.Unknown) ? There() : Refused(
                    info.OplSetting switch
                    {
                        OplSetting.Unread => FilesTexts.OplNotChanged(OplHold.Unread(info, await bay.ListPartitionsAsync(cancellationToken).ConfigureAwait(false))),
                        _ => FilesTexts.OplNotChanged(FilesTexts.OplLoadoutTooOld),
                    },
                    readAgain: true);
            }

            var disk = await bay.ListPartitionsAsync(cancellationToken).ConfigureAwait(false);
            if (Off(disk, setup with { Info = info }, installing: false, busy: false, unsaved: false) is { } off)
            {
                return Refused(FilesTexts.OplNotChanged(off), readAgain: true);
            }

            var likely = new[] { last, info.OplWhole };
            var names = disk.Partitions.Where(partition => partition.HoldsFiles && partition.Name.StartsWith('+')).Select(partition => partition.Name).ToList();
            var chosen = new List<string>();
            var notOffered = new List<string>();
            foreach (var name in likely.OfType<string>().Where(names.Contains).Concat(names).Distinct(StringComparer.Ordinal))
            {
                try
                {
                    await bay.CheckOplChoiceAsync(name, cancellationToken).ConfigureAwait(false);
                    chosen.Add(name);
                }
                catch (LoadoutBayException ex) when (ex.Status is BayWire.StatusNotFound or BayWire.StatusInvalid && ex is not BayGuardException)
                {
                    // Somebody's own partition, or a name OPL can't have.
                }
                catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusStale)
                {
                    return There();
                }
                catch (LoadoutBayException ex) when (ex.Status is not (0 or BayWire.StatusBusy or BayWire.StatusNoDevice))
                {
                    notOffered.Add(FilesTexts.OplNotOffered(BayWire.NameText(name), ex is BayGuardException { Reason.Length: > 0 } refused ? refused.Reason : ex.Message));
                }
            }

            if (chosen.Count == 0)
            {
                return Refused(FilesTexts.OplNothingToChoose(notOffered));
            }

            var first = likely.OfType<string>().FirstOrDefault();
            var options = chosen.Select(name => FilesTexts.OplChoiceOption(
                BayWire.NameText(name), disk.Partitions.First(partition => partition.Name == name).Megabytes, name == first)).ToList();
            return new OplChoicePlan(chosen)
            {
                Question = FilesTexts.AskOplChoice(options, BayWire.NameText(chosen[0])) with { Items = notOffered },
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Refused(FilesTexts.OplStoppedBefore);
        }
        catch (LoadoutBayException ex)
        {
            return Refused(ex.BusyWith == BayBusyWith.OplJob ? FilesTexts.OplChangesNow : FilesTexts.OplNotRead(ex.Message));
        }
    }
}
