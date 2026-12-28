using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;

namespace Loadout.Files;

// The removal of a partition OPL left: first a copy of it on this PC, then every start-up menu without it, and only once the PS2 reads back so the
// partition itself. Whatever goes wrong before that leaves it whole, and the menus start from the partition OPL uses.
public sealed partial class FilesRunner
{
    /// <summary>
    /// Whether a partition that OPL left can go (<see cref="OldOplRemoval"/>), and the question, on a connection of its own, closed when this returns,
    /// and changing nothing. Past 128 GiB only the person knows how the PS2 was started: then <see cref="OldOplPlan.StartQuestion"/> comes first, with
    /// no connection open, and this is called again with that plan, <paramref name="asked"/>, and its <paramref name="answer"/>, which counts by a read
    /// made after it. Only where the PS2's clock tells no time is the connection kept meanwhile, as nothing else shows that the PS2 wasn't started
    /// again: that plan is to be disposed of. <paramref name="before"/> is what an earlier remove's copy couldn't read, null for none.
    /// </summary>
    public async Task<OldOplPlan> PlanRemoveOldOplAsync(
        Place partition, FilesContext context, IProgress<CardNews> progress, CancellationToken cancellationToken, RemovalAgain? before = null,
        OldOplPlan? asked = null, FileAnswer? answer = null)
    {
        ArgumentNullException.ThrowIfNull(partition);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(progress);
        var opl = Opl ?? throw new InvalidOperationException("This runner has nothing to change OPL's partition with.");
        var none = new OldOplPlan(new RemovalPlan(partition), OplMenuPlan.None, OldOplDiffers.None);
        OldOplPlan Refused(FilesResult result) => none with { Removal = none.Removal with { Refusal = result } };
        if (asked is not null)
        {
            ArgumentNullException.ThrowIfNull(answer);
            if (asked.StartQuestion is null || asked.Asked is not { } then || asked.Run is not { } run)
            {
                throw new ArgumentException("This plan asked nothing.", nameof(asked));
            }

            if (!OplStartQuestion.IsYes(answer))
            {
                asked.Dispose();
                opl.Look?.NotStarted(then, run);
                return Refused(new FilesResult(FilesTexts.OldPartitionStays(OplStarts.ByButton(context.Setup))) { Answers = OplFindingAct.RemoveOld });
            }
        }

        try
        {
            // An error of the disk's at one of its folders is told only once it came twice, as for any partition.
            var plan = await OnceAsync(null, asked).ConfigureAwait(false);
            return plan.Removal is { Refusal: not null, Look: { Unread.Count: > 0 } seen } ? await OnceAsync(seen, null).ConfigureAwait(false) : plan;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Refused(new FilesResult(FilesTexts.RemoveStoppedBefore));
        }
        catch (AnotherPs2Exception ex)
        {
            return Refused(ex.Refusal);
        }
        catch (PartitionChangedException)
        {
            return Refused(new FilesResult(FilesTexts.PartitionChanged(partition.InWords, copied: false)) { ReadAgain = true });
        }
        catch (LoadoutBayException ex)
        {
            return Refused(new FilesResult(FilesTexts.NothingRemoved(ex.Message)));
        }

        async Task<OldOplPlan> OnceAsync(PartitionLook? seen, OldOplPlan? yes)
        {
            Task<BayAgain> Connects() => ConnectToAsync(context.Setup, () => ConnectAsync(progress, cancellationToken), cancellationToken);
            using var stays = yes?.Stay;
            using var again = stays is null ? await Connects().ConfigureAwait(false)
                : new BayAgain(await stays.GoOnAsync().ConfigureAwait(false), async () => (await Connects().ConfigureAwait(false)).Bay);
            var plan = await PlanOldAsync(opl, again, none, context, progress, seen, before, yes?.Run, cancellationToken).ConfigureAwait(false);

            // The start asked about is told from the next one by this connection alone.
            return plan is { StartQuestion: not null, Run: { } run } && run.StartsWith('|') ? plan with { Stay = new OldOplStay(again.GiveUp()) } : plan;
        }
    }

    // One look at the PS2, and what it comes to.
    private async Task<OldOplPlan> PlanOldAsync(
        OplRunParts opl, BayAgain again, OldOplPlan plan, FilesContext context, IProgress<CardNews> progress, PartitionLook? seen, RemovalAgain? before, string? run,
        CancellationToken cancellationToken)
    {
        var partition = plan.Removal.Partition;
        var name = partition.InWords;
        progress.Report(FilesTexts.Counting(name, 0));

        // Read anew, not only looked over: what the start proves goes by this read, and so does the person's answer.
        var (setup, start) = await opl.ReadAsync(again.Bay, context.Setup.Host, run, cancellationToken).ConfigureAwait(false);
        var disk = await again.Bay.ListPartitionsAsync(cancellationToken).ConfigureAwait(false);
        OldOplPlan With(RemovalPlan removal) => plan with { Removal = removal };
        if (disk.Partitions.FirstOrDefault(each => each.Name == partition.Name) is not { } listed)
        {
            return With(plan.Removal with { Refusal = new FilesResult(FilesTexts.PartitionGone(name)) { ReadAgain = true, DiskChanged = true } });
        }

        plan = With(plan.Removal with { Setup = setup });
        if (!OldOplRemoval.IsOld(partition.Name, setup.Info))
        {
            return PartitionRemoval.Off(listed, setup, disk) is { } now ? With(plan.Removal with { Off = now, OffByNow = true })
                : With(plan.Removal with { Refusal = new FilesResult(FilesTexts.OplChanged) { ReadAgain = true, SetupOld = true } });
        }

        var judged = await OldOplRemoval.JudgeAsync(again.Bay, listed, setup, start, null, cancellationToken).ConfigureAwait(false);
        if (judged.Off is { } off)
        {
            return With(plan.Removal with { Off = off, OffByNow = OldOplRemoval.Off(listed, context, context.Start) != off });
        }

        plan = plan with { Menus = judged.Menus, Proof = judged.NeedsProof ? start?.Verdict : null, StartsOpl = judged.StartsOpl };
        if (judged.NeedsProof && start is { MenuRun: { } asks } && OplStartQuestion.Of(start) is { } question)
        {
            return plan with { StartQuestion = question, Run = asks, Asked = setup };
        }

        // What only the old one has can be told only where the new one lists to its end; and where it doesn't, the old one may be the better copy.
        var to = new Place(PlaceKind.Partition, setup.Info.OplPartition);
        PartitionLook now2;
        try
        {
            now2 = await PartitionLook.TakeAsync(again, to, pastErrors: false, progress, cancellationToken).ConfigureAwait(false) is { Opens: true } whole ? whole : throw new PartitionChangedException();
        }
        catch (LoadoutBayException ex) when (BayAgain.IsDisksError(ex))
        {
            return With(plan.Removal with { Refusal = new FilesResult(FilesTexts.PartitionNotCounted(to.InWords, ex.Message)) { ReadAgain = true } });
        }

        var exits = await ExitsFromAsync(again.Bay, setup.Info, partition.Name, cancellationToken).ConfigureAwait(false);
        var left = OldOplRemoval.HowLeft(setup.Info, opl.Look?.NotesOf(setup.Info.ConsoleKey ?? string.Empty) ?? OplNotes.None, partition.Name);
        var removal = await PartitionRemoval.LookAsync(
            again, plan.Removal, context with { Setup = setup }, copies, time, TitleOf, clock, progress, FreeBytes, seen, before,
            (old, cards) => OldOplRemoval.Words(old, cards, setup, start, judged.Menus, OldOplRemoval.Differ(old, now2), left, exits), cancellationToken).ConfigureAwait(false);
        return With(removal) with { Differs = removal.Look is { } look ? OldOplRemoval.Differ(look, now2) : OldOplDiffers.None };
    }

    // Whether the Exit of the Loadout Bay that runs starts a program in the partition: a line of the settings beside its file, where the last one counts.
    private static async Task<bool> ExitsFromAsync(LoadoutBayClient bay, BayConsoleInfo info, string partition, CancellationToken cancellationToken)
    {
        if (info.BayPath?.LastIndexOf('/') is not (> 0 and { } slash))
        {
            return false;
        }

        try
        {
            return await WholeFile.ReadAsync(bay, info.BayPath[..slash] + "/loadout-bay.cfg", cancellationToken).ConfigureAwait(false) is { } content
                && LauncherLines.Read(content).Lines.LastOrDefault(line => "exit".Equals(line.Key, StringComparison.OrdinalIgnoreCase)) is { Value: { } exit } && MenuTargets.IsOn(exit.Trim(), partition);
        }
        catch (LoadoutBayException ex) when (ex.Status != 0)
        {
            return false;
        }
    }

    /// <summary>
    /// Removes the partition OPL left that <paramref name="plan"/> is of, all of it in one turn of Loadout Bay: everything has to be as the question
    /// told, then the files are copied to this PC, as for any partition (<see cref="RemovePartitionAsync"/>); then it goes out of every start-up menu
    /// that can be changed, each by a save of its own that keeps the old one; then the PS2 is read again and has to start OPL and Loadout Bay without it;
    /// and then, on another connection and by one more such read, it is removed. A Cancel stops it between two of these steps until the last.
    /// </summary>
    public async Task<FilesResult> RemoveOldOplAsync(OldOplPlan plan, FileAnswer answer, IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(progress);
        if (plan.Removal.Refusal is { } refusal)
        {
            return refusal;
        }

        if (plan.Removal.Setup is not { } setup || plan.StartQuestion is not null)
        {
            throw new InvalidOperationException("This remove has no question yet.");
        }

        var opl = Opl ?? throw new InvalidOperationException("This runner has nothing to change OPL's partition with.");
        var started = clock.GetTimestamp();
        await Task.Run(copies.Sweep, CancellationToken.None).ConfigureAwait(false);
        FilesResult result;
        using (var held = await turn.TakeOrNullAsync(BayUse.OplRemoval, new Waits(progress, BayUse.OplRemoval), cancellationToken).ConfigureAwait(false))
        {
            if (held is null)
            {
                result = new FilesResult(FilesTexts.OldOplNotRemoved(FilesTexts.YouStoppedIt));
            }
            else
            {
                // The turn is held, so what connects here takes none of its own.
                Task<LoadoutBayClient> Connects() => connect(cancellationToken);
                var steps = new OldOplSteps(
                    opl, plan, plan.Removal.Choice(answer) == DeleteWay.CopyFirst || plan.Removal.Cards.Lost.Any(), Held, Begins, () => ConnectToAsync(setup, Connects, cancellationToken),
                    (now, files) => SetupSaver.SaveAsync(
                        setup.Host, now, new SaveRequest(files, NewCardFolder: false, Restore: false), opl.Copies, opl.CopiesRoot(), clock.GetUtcNow, log, CancellationToken.None, opl.Port, copies),
                    progress, cancellationToken);
                var run = RunOf(plan.Removal, answer, Connects, steps.Lines, steps, cancellationToken);
                result = await run.RunAsync().ConfigureAwait(false);
                result = steps.HasSaved ? result with { ReadAgain = true, DiskChanged = true, SetupOld = true } : result;
                result = steps.Saved.Count > 0 && !run.MayBeGone
                    ? result with { News = result.News with { Detail = FilesTexts.Text(result.News.Detail, FilesTexts.MenusNoLongerLook(steps.Saved, steps.Saved.Count == plan.Menus.Changes.Count, plan.Removal.Partition.InWords)) } }
                    : result;
                result = result.Removed is null ? run.MayBeGone ? result with { MayBeRemoved = plan.Removal.Partition.Name } : result
                    : result with { News = FilesTexts.OldOplRemoved(result.ShowOnPc, IsPlain(plan.Removal, setup) && result.ShowOnPc is not null ? string.Empty : result.News.Detail), SetupOld = true };
            }
        }

        Log(result.News, clock.GetElapsedTime(started));
        return result;
    }

    // Whether everything in the partition is in its copy.
    private static bool IsPlain(RemovalPlan plan, SetupSnapshot setup) => !plan.Cards.ForGood && plan.Look!.Lost == 0 && !MenuTargets.StartsHeader(setup, plan.Partition.Name);

    // What a partition OPL left needs around the copy and the remove of any partition: its own rule at each look, and the start-up menus between them.
    private sealed class OldOplSteps
    {
        private readonly OplRunParts _opl;
        private readonly OldOplPlan _plan;
        private readonly Func<Task> _held;
        private readonly Func<CardNews, bool> _begins;
        private readonly Func<Task<BayAgain>> _connect;
        private readonly Func<SetupSnapshot, IReadOnlyDictionary<string, byte[]?>, Task<SaveResult>> _save;
        private readonly IProgress<CardNews> _progress;
        private readonly CancellationToken _ct;
        private readonly SetupSnapshot _asked;
        private readonly string _name;
        private readonly int _steps;
        private int _step = 1;
        private bool _menusDone;

        // The PS2 as the last look read it.
        private SetupSnapshot _now;

        public OldOplSteps(
            OplRunParts opl, OldOplPlan plan, bool copies, Func<Task> held, Func<CardNews, bool> begins, Func<Task<BayAgain>> connect,
            Func<SetupSnapshot, IReadOnlyDictionary<string, byte[]?>, Task<SaveResult>> save, IProgress<CardNews> progress, CancellationToken cancellationToken)
        {
            (_opl, _plan, _held, _begins, _connect, _save, _progress, _ct) = (opl, plan, held, begins, connect, save, progress, cancellationToken);
            _asked = _now = plan.Removal.Setup!;
            _name = plan.Removal.Partition.InWords;
            _steps = 1 + (copies ? 1 : 0) + (plan.Menus.Changes.Count > 0 ? 1 : 0);
            Lines = new Rail(this);
        }

        /// <summary>The run's busy lines, the rail's telling which step it is at.</summary>
        public IProgress<CardNews> Lines { get; }

        /// <summary>The start-up menus that no longer name the partition.</summary>
        public List<StartupMenu> Saved { get; } = [];

        /// <summary>Whether a start-up menu may be another now.</summary>
        public bool HasSaved { get; private set; }

        /// <summary>
        /// The rule before anything is changed, and before the partition goes, by a read made for it: null where it may, else why it stays. First
        /// all has to be as the question told; then no menu that can be changed may name the partition any more.
        /// </summary>
        public async Task<FilesResult?> JudgeAsync(LoadoutBayClient bay, BayPartition listed)
        {
            var (now, start) = await _opl.ReadAsync(bay, _asked.Host, null, _ct).ConfigureAwait(false);
            _now = now;
            var (then, info) = (_asked.Info, now.Info);
            if (!OldOplRemoval.IsOld(listed.Name, info) || info.OplPartition != then.OplPartition || info.OplMove != then.OplMove || !info.OplLeft.SequenceEqual(then.OplLeft)
                || !info.OplAt.SequenceEqual(then.OplAt))
            {
                return Stays(FilesTexts.OtherSinceAsked);
            }

            var judged = await OldOplRemoval.JudgeAsync(bay, listed, now, start, _plan.StartsOpl, _ct).ConfigureAwait(false);
            if (judged.Off is { } off)
            {
                return Stays(off);
            }

            // The proof the question went by must stand, whatever was started since; and before the menus change, no more may be in doubt than it told.
            if (_plan.Proof is { } proof && (start?.Verdict is not (OplStart.Proven or OplStart.CantTell) || (!_menusDone && start.Verdict != proof)))
            {
                return Stays(OplStartQuestion.WhyItStays(now, start, listed.Name) ?? FilesTexts.OtherSinceAsked);
            }

            return _menusDone ? judged.Menus.Changes.Count > 0 ? Stays(FilesTexts.MenuStartsFromOld) : null
                : judged.NeedsProof != (_plan.Proof is not null) || !OldOplRemoval.Same(judged.Menus, _plan.Menus) ? Stays(FilesTexts.OtherSinceAsked)
                : null;
        }

        /// <summary>The start-up menus, and a look at the PS2 after them. Null to go on with the partition, else why it stays.</summary>
        public async Task<FilesResult?> BetweenAsync()
        {
            _step += _steps > 1 && _steps - (_plan.Menus.Changes.Count > 0 ? 1 : 0) > 1 ? 1 : 0;
            foreach (var change in _plan.Menus.Changes)
            {
                var line = FilesTexts.OplChangingMenu(FilesTexts.TakingOutOfMenus(_name), change.Menu);
                await BeginAsync(line).ConfigureAwait(false);
                Lines.Report(line);
                HasSaved = true;
                var saved = await _save(_now, change.Files).ConfigureAwait(false);
                if (saved.Outcome != SaveOutcome.Saved && (saved.InDoubt.Count > 0 || saved.Written.Count < change.Files.Count))
                {
                    var why = FilesTexts.OplMenuNotSaved(change.Menu, saved);
                    return Again(saved.Outcome == SaveOutcome.ConnectionLost ? FilesTexts.OldOplMenuCut(change.Menu, saved)
                        : saved.InDoubt.Count > 0 ? FilesTexts.OldOplMenuInDoubt(change.Menu, saved.InDoubt, why)
                        : FilesTexts.OldOplNotRemoved(why));
                }

                Saved.Add(change.Menu);
            }

            _menusDone = true;
            _step = _steps;
            var checking = FilesTexts.CheckingBeforeRemove(_name);
            await BeginAsync(checking).ConfigureAwait(false);
            Lines.Report(checking);
            using var again = await _connect().ConfigureAwait(false);
            return (await again.Bay.ListPartitionsAsync(_ct).ConfigureAwait(false)).Partitions.FirstOrDefault(each => each.Name == _plan.Removal.Partition.Name) is { } listed
                ? await JudgeAsync(again.Bay, listed).ConfigureAwait(false)
                : throw new PartitionChangedException();
        }

        // Begins the next step once closing's question is gone; a Cancel comes before it.
        private async Task BeginAsync(CardNews line)
        {
            do
            {
                while (_held() is { IsCompleted: false } stands)
                {
                    await stands.WaitAsync(_ct).ConfigureAwait(false);
                }

                _ct.ThrowIfCancellationRequested();
            }
            while (!_begins(line));
        }

        private static FilesResult Again(CardNews news) => new(news) { ReadAgain = true, DiskChanged = true, SetupOld = true };

        private static FilesResult Stays(string why) => Again(FilesTexts.OldOplNotRemoved(why));

        private sealed class Rail(OldOplSteps steps) : IProgress<CardNews>
        {
            public void Report(CardNews value) => steps._progress.Report(value with { RailLine = FilesTexts.RemovingOldRail(steps._step, steps._steps, beside: value.Percent is not null) });
        }
    }
}
