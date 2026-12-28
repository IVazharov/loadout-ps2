using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;

namespace Loadout.Files;

// The runs that change which partition OPL uses: the move to a new one, the switch to one that is there, what either left to do, and the watch
// over one found running. The PS2 does the change by itself and goes on without this PC, so nothing here says that nothing was changed once it was
// asked for, unless the PS2 said so. The start-up menus are Loadout's own part, and come last: each only once the Loadout Bay it will name was
// seen to run, or runs from where it always did.
public sealed partial class FilesRunner
{
    /// <summary>What the runs of OPL's partition need beside a connection; null for a runner that does none.</summary>
    public OplRunParts? Opl { get; init; }

    /// <summary>
    /// Cancelled as Loadout closes: a change of OPL's partition then ends here and goes on in the PS2, which no Cancel does. A start-up menu
    /// being saved is saved first, and none is begun after it. Every busy line says whether this may be (<see cref="CardNews.MayLeave"/>).
    /// </summary>
    internal CancellationToken Leaves { get; init; }

    private enum OplRunKind
    {
        Move,
        Switch,
        Finish,

        // One found running, of which no question told anything.
        Watch,
    }

    // What a run was asked to do, and what its question told.
    private sealed record OplAsked(OplRunKind Kind, string Host, SetupSnapshot? Setup, string From, string To, string Headline, string Still)
    {
        public int Megabytes { get; init; }

        public int OldMegabytes { get; init; }

        // What was in OPL's partition; null where nothing is copied.
        public BayTreeCount? Inside { get; init; }

        public OplMenuPlan Menus { get; init; } = OplMenuPlan.None;

        // Whether Loadout Bay runs from a partition OPL has left then.
        public bool RestartsBay { get; init; }

        public string? UpdatesBayTo { get; init; }

        public bool Back { get; init; }

        public bool Again { get; init; }

        // How things stand once OPL is switched.
        public string Now => Kind switch
        {
            OplRunKind.Move => FilesTexts.OplIsNow(Megabytes),
            OplRunKind.Switch => FilesTexts.OplUses(To, Again),
            OplRunKind.Finish => FilesTexts.OplUsesPlain(To),
            _ => FilesTexts.OplIsChanged,
        };
    }

    // How the job on the PS2 ended, as far as it was seen: its last status, null once the connection was lost; whether Loadout left it; what to
    // say of a new partition that isn't gone, and its size where no question told it, 0 where that isn't known.
    private sealed record OplEnd(OplMoveStatus? Status)
    {
        public bool Left { get; init; }

        public string NewPartition { get; init; } = string.Empty;

        public int Megabytes { get; init; }

        // Of a job found running, the PS2 it ran on, where that was read after it.
        public string? ConsoleKey { get; init; }

        // What it still took as it was last seen.
        public TimeSpan Takes { get; init; }

        // Whether somebody pressed Cancel, and nobody knows whether the PS2 heard it.
        public bool Stopped { get; init; }
    }

    // ---- The runs ----

    /// <summary>
    /// Whether OPL's partition can be changed, and the question (<see cref="OplMovePlans.PlanAsync"/>), on a connection of its own, closed when this
    /// returns, and changing nothing.
    /// </summary>
    public async Task<OplMovePlan> PlanMoveOplAsync(
        FilesContext context, long wanted, bool fromMessage, IProgress<CardNews> progress, CancellationToken cancellationToken, OplSizeAsked? asked = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(progress);
        OplMovePlan Refused(FilesResult refusal) => new(
            context.Setup.Info.OplPartition, string.Empty, new BayPartitions(0, 0, 0, false, 0, [], 0, []),
            new BayTreeCount(0, 0, 0, 0, 0, null, BayPathClass.Free, string.Empty, false)) { Refusal = refusal };
        try
        {
            progress.Report(FilesTexts.ReadingOplPartition);
            using var bay = await ConnectAsync(progress, cancellationToken).ConfigureAwait(false);
            return await OplMovePlans.PlanAsync(bay, context, wanted, fromMessage, OplMovePlans.LookAtMenus, progress, cancellationToken, asked: asked).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Refused(new FilesResult(FilesTexts.OplStoppedBefore));
        }
        catch (LoadoutBayException ex)
        {
            return Refused(new FilesResult(ex.BusyWith == BayBusyWith.OplJob ? FilesTexts.OplChangesNow : FilesTexts.OplNotRead(ex.Message)));
        }
    }

    /// <summary>
    /// Starts the Loadout Bay this Loadout brings from memory, where the PS2 at the address of <paramref name="ps2"/> has no room to keep it: only it can
    /// make OPL's partition bigger. It is saved nowhere, so the PS2 starts its own again from its menu, whatever comes next; once OPL is moved, it is
    /// saved in the new partition (<see cref="AfterOplAsync"/>). Nothing is started where it runs already, and on another PS2 than the one read.
    /// </summary>
    public async Task<FilesResult> StartBayAsync(ListedPs2 ps2, IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ps2);
        ArgumentNullException.ThrowIfNull(progress);
        var opl = Opl ?? throw new InvalidOperationException("This runner has nothing to change OPL's partition with.");
        var elf = opl.BayElf() ?? throw new InvalidOperationException("This Loadout brings no Loadout Bay.");
        var started = clock.GetTimestamp();
        FilesResult result;
        try
        {
            using var held = await turn.TakeAsync(BayUse.OplMove, new OplWaits(new OplLines(progress)), cancellationToken).ConfigureAwait(false);
            result = await StartAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            result = new FilesResult(FilesTexts.OplStoppedBefore);
        }
        catch (LoadoutBayException ex)
        {
            log.Add(ex.LogText);
            result = new FilesResult(FilesTexts.OplNotChanged(ex.Message)) { ReadAgain = true };
        }

        Log(result.News, clock.GetElapsedTime(started));
        return result;

        async Task<FilesResult> StartAsync()
        {
            BayConsoleInfo? info;
            using (var bay = await connect(cancellationToken).ConfigureAwait(false))
            {
                info = await BayLibrary.ConsoleInfoAsync(bay, cancellationToken).ConfigureAwait(false);

                // One that tells no key, as a Loadout Bay 0.11, can't be told from another PS2: what was asked for is done.
                if (ps2.Other(ListedPs2.Of(ps2.Host, info)) is { Told: true } other)
                {
                    return new FilesResult(new CardNews(CardNewsKind.Warn, other.Headline, other.Detail)) { OtherPs2 = true };
                }

                if (bay.Hello.Version == opl.BayVersion)
                {
                    return Runs(opl.BayVersion);
                }
            }

            progress.Report(FilesTexts.StartingNewBay);
            if (opl.Look is { } look)
            {
                await look.JudgeBeforeUpdateAsync(ps2.Host, info, cancellationToken).ConfigureAwait(false);
            }

            return Runs((await BayUpgrade.RunAsync(ps2.Host, elf, save: false, port: opl.Port, restartTimeout: opl.RestartWait, cancellationToken: cancellationToken).ConfigureAwait(false)).Version);
        }

        static FilesResult Runs(string version) => new(FilesTexts.NewBayRuns(version)) { BayRuns = true, SetupOld = true };
    }

    /// <summary>
    /// Moves OPL to the new partition of <paramref name="plan"/>, in the size <paramref name="answer"/> picked, all of it in one turn of
    /// Loadout Bay: the PS2 has to be what the question told, then a copy of OPL's setting is kept on this PC, and Loadout Bay is asked for the
    /// move, which it does by itself. Once OPL is switched and Loadout Bay started again from the new partition, the start-up menus' items the
    /// question named are pointed there. A Cancel stops the move until the switch; the PS2 then removes the new partition.
    /// </summary>
    public Task<FilesResult> MoveOplAsync(OplMovePlan plan, FileAnswer answer, IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(progress);
        if (plan.Refusal is { } refusal)
        {
            return Task.FromResult(refusal);
        }

        var setup = plan.Setup ?? throw new ArgumentException("This change asks first.", nameof(plan));
        var (megabytes, old) = (plan.SizeOf(answer), OplSizes.SizeOf(plan.Disk, plan.From));
        return RunOplAsync(
            new OplAsked(OplRunKind.Move, setup.Host, setup, plan.From, plan.To, FilesTexts.OplMoving(megabytes > old), FilesTexts.OplMoveStill)
            {
                Megabytes = megabytes, OldMegabytes = old, Inside = plan.Inside, Menus = plan.Menus, RestartsBay = plan.RestartsBay, UpdatesBayTo = plan.UpdatesBayTo,
            },
            progress, cancellationToken);
    }

    /// <summary>
    /// Whether OPL can be switched to the partition <paramref name="to"/>, one it left or the copy of a move cut short right before its switch,
    /// and the question, which tells what isn't there; on a connection of its own, closed when this returns, and changing nothing.
    /// </summary>
    public async Task<OplSwitchPlan> PlanSwitchOplAsync(FilesContext context, string to, IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrEmpty(to);
        ArgumentNullException.ThrowIfNull(progress);
        var from = context.Setup.Info.OplPartition;
        var plan = new OplSwitchPlan(from, to);
        try
        {
            progress.Report(FilesTexts.ReadingOplPartition);
            using var bay = await ConnectAsync(progress, cancellationToken).ConfigureAwait(false);
            var (refusal, now) = await LookAtOplAsync(bay, context, FilesTexts.OplStill(from), cancellationToken).ConfigureAwait(false);
            if (refusal is not null)
            {
                return plan with { Refusal = refusal };
            }

            var info = now.Info;
            var disk = await bay.ListPartitionsAsync(cancellationToken).ConfigureAwait(false);
            var left = info.OplLeft.FirstOrDefault(each => each.Name == to);
            if (to == from || (left is null && info.OplWhole != to) || !disk.Partitions.Any(partition => partition.Name == to))
            {
                return plan with { Refusal = NotBegun(FilesTexts.OplStill(from), FilesTexts.OplNoneToSwitchTo(to)) };
            }

            if (!(await bay.GetPlaceSpaceAsync(new Place(PlaceKind.Partition, to).Root, cancellationToken).ConfigureAwait(false)).Opens)
            {
                return plan with { Refusal = NotBegun(FilesTexts.OplStill(from), FilesTexts.OplPartitionUnread(to)) };
            }

            // The copy that never became OPL's partition holds nothing newer, and what is asked is to go on to it.
            var kept = info.OplMove is { NewOne: OplNewPartition.Kept, End: not OplMoveEnd.Done } move && move.To == to;
            plan = plan with
            {
                Setup = now,
                Back = !kept && FilesTexts.IsBack(to, from),
                Again = !kept,
                RestartsBay = OplMovePlans.RunsFromLeft(info, to),
                Menus = await OplMenus.PlanAsync(
                    bay, now, [from, .. info.OplLeft.Select(each => each.Name).Where(name => name != to && name != from)], to, menu => OplStarts.Reaches(now, to, menu.Launcher), cancellationToken)
                    .ConfigureAwait(false),
            };
            return plan with { Question = FilesTexts.AskOplSwitch(plan, left?.Until) };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return plan with { Refusal = NotBegun(FilesTexts.OplStill(from), FilesTexts.OplStoppedFirst) };
        }
        catch (LoadoutBayException ex)
        {
            return plan with { Refusal = CantBegin(FilesTexts.OplStill(from), ex) };
        }
    }

    /// <summary>
    /// Switches OPL to the other partition of <paramref name="plan"/>, with no copy, then does what <see cref="MoveOplAsync"/> does after its
    /// switch. No Cancel stops it.
    /// </summary>
    public Task<FilesResult> SwitchOplAsync(OplSwitchPlan plan, IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(progress);
        if (plan.Refusal is { } refusal)
        {
            return Task.FromResult(refusal);
        }

        var setup = plan.Setup ?? throw new ArgumentException("This change asks first.", nameof(plan));
        return RunOplAsync(
            new OplAsked(OplRunKind.Switch, setup.Host, setup, plan.From, plan.To, FilesTexts.OplSwitchingTo(plan.To, plan.Back), FilesTexts.OplStill(plan.From))
            {
                Menus = plan.Menus, RestartsBay = plan.RestartsBay, Back = plan.Back, Again = plan.Again,
            },
            progress, cancellationToken);
    }

    /// <summary>
    /// What a change of OPL's partition left to do, on a connection of its own, changing nothing: a start-up menu that still starts programs
    /// from a partition OPL left, and Loadout Bay that still runs from there while OPL's has its file.
    /// </summary>
    public async Task<OplFinishPlan> PlanFinishOplAsync(FilesContext context, IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(progress);
        var plan = new OplFinishPlan(context.Setup.Info.OplPartition);
        try
        {
            using var bay = await ConnectAsync(progress, cancellationToken).ConfigureAwait(false);
            var (refusal, now) = await LookAtOplAsync(bay, context, FilesTexts.OplMenuStill, cancellationToken).ConfigureAwait(false);
            if (refusal is not null)
            {
                return plan with { Refusal = refusal };
            }

            plan = plan with
            {
                Setup = now,
                RestartsBay = OplMovePlans.RunsFromLeft(now.Info, plan.To) && await HasBayAsync(bay, now.Info, plan.To, cancellationToken).ConfigureAwait(false),
                Menus = await PlanWhatIsLeftAsync(bay, now, plan.To, null, cancellationToken).ConfigureAwait(false),
            };
            return plan.RestartsBay || plan.Menus.Changes.Count > 0 ? plan : plan with { Refusal = new FilesResult(FilesTexts.OplNothingLeft(plan.To, plan.Menus.Stays)) { SetupOld = true, Answers = OplFindingAct.Finish } };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return plan with { Refusal = NotBegun(FilesTexts.OplMenuStill, FilesTexts.OplStoppedFirst) };
        }
        catch (LoadoutBayException ex)
        {
            return plan with { Refusal = CantBegin(FilesTexts.OplMenuStill, ex) };
        }
    }

    /// <summary>Does what <paramref name="plan"/> says is left, in <see cref="MoveOplAsync"/>'s order: Loadout Bay's restart, then the menus.</summary>
    public Task<FilesResult> FinishOplAsync(OplFinishPlan plan, IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(progress);
        if (plan.Refusal is { } refusal)
        {
            return Task.FromResult(refusal);
        }

        var setup = plan.Setup ?? throw new ArgumentException("This change is planned first.", nameof(plan));
        return RunOplAsync(
            new OplAsked(OplRunKind.Finish, setup.Host, setup, plan.To, plan.To, FilesTexts.OplFinishing, FilesTexts.OplMenuStill)
            {
                Menus = plan.Menus, RestartsBay = plan.RestartsBay,
            },
            progress, cancellationToken);
    }

    /// <summary>
    /// Shows a change of OPL's partition found running on the PS2 at <paramref name="host"/> until its end, and tells that. A Cancel stops it as
    /// in <see cref="MoveOplAsync"/>. No start-up menu is changed, as no question named any: what is left is offered (<see cref="OplNext.Finish"/>).
    /// </summary>
    public Task<FilesResult> WatchOplAsync(string host, IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ArgumentNullException.ThrowIfNull(progress);
        return RunOplAsync(
            new OplAsked(OplRunKind.Watch, host, null, string.Empty, string.Empty, FilesTexts.OplMoving(null), FilesTexts.OplMoveStill) { RestartsBay = true },
            progress, cancellationToken);
    }

    // ---- One run ----

    // The turn is held from the first look to the last menu's save, so that nothing else of Loadout's writes to the PS2 in between: what connects by
    // itself in it, as a menu's save does, takes none of its own.
    private async Task<FilesResult> RunOplAsync(OplAsked asked, IProgress<CardNews> progress, CancellationToken cancel)
    {
        var opl = Opl ?? throw new InvalidOperationException("This runner has nothing to change OPL's partition with.");
        var started = clock.GetTimestamp();
        var lines = new OplLines(progress);

        // Until the change is asked for, closing Loadout is a Cancel. One found running goes on whatever is pressed: a Cancel waits until its id is known.
        var runs = asked.Kind == OplRunKind.Watch;
        using var before = CancellationTokenSource.CreateLinkedTokenSource(runs ? CancellationToken.None : cancel, Leaves);
        using var stopping = runs ? cancel.Register(lines.Stop) : default;
        FilesResult result;
        using (var held = await turn.TakeOrNullAsync(BayUse.OplMove, new OplWaits(lines), before.Token).ConfigureAwait(false))
        {
            result = held is null ? LeftFirst(asked) : await ChangeOplAsync(opl, asked, lines, cancel, before.Token).ConfigureAwait(false);
        }

        Log(result.News, clock.GetElapsedTime(started));
        return result.Next != OplNext.TryAgain ? result
            : asked.Kind == OplRunKind.Switch ? result with { SwitchTo = asked.To, SwitchesBack = asked.Back }
            : asked.Kind == OplRunKind.Finish ? result with { Next = OplNext.Finish }
            : result;
    }

    // Cancelled, or Loadout closed, before a change was asked for, or before one found running could be looked at.
    private static FilesResult LeftFirst(OplAsked asked) =>
        asked.Kind == OplRunKind.Watch ? Moved(FilesTexts.OplGoesOn) : NotBegun(asked.Still, FilesTexts.OplStoppedFirst);

    private async Task<FilesResult> ChangeOplAsync(OplRunParts opl, OplAsked asked, OplLines lines, CancellationToken cancel, CancellationToken before)
    {
        var id = BayUpgrade.NewTag();
        var comes = asked.RestartsBay;
        OplEnd? end = null;
        try
        {
            lines.Tell(asked.Inside is not null ? FilesTexts.ReadingOplPartition with { MayLeave = true } : FilesTexts.OplLine(asked.Headline, FilesTexts.OplLeaveOn, stops: true));
            using var bay = await connect(before).ConfigureAwait(false);
            if (asked.Setup is { } setup)
            {
                var line = FilesTexts.OplLine(asked.Headline, asked.Kind == OplRunKind.Move ? FilesTexts.OplMaking : FilesTexts.OplLeaveOn, stops: asked.Kind == OplRunKind.Move);
                do
                {
                    await WhileHeldAsync(Held, bay, before).ConfigureAwait(false);
                    before.ThrowIfCancellationRequested();
                    if (await IsNotAsAskedAsync(bay, asked, setup, before).ConfigureAwait(false) is { } changed)
                    {
                        return changed;
                    }
                }
                while (!Begins(line));

                // Without its file in the partition OPL goes to, Loadout Bay stays where it is and answers again at once.
                comes = asked.RestartsBay && await HasBayAsync(bay, setup.Info, asked.Kind == OplRunKind.Move ? asked.From : asked.To, before).ConfigureAwait(false);
                if (asked.Kind != OplRunKind.Finish || comes)
                {
                    if (asked.Kind != OplRunKind.Finish && await KeepSettingAsync(opl, bay, setup, before).ConfigureAwait(false) is { } notKept)
                    {
                        return NotBegun(asked.Still, FilesTexts.OplSettingNotKept(notKept));
                    }

                    lines.Tell(line);
                    if (await BeginOplAsync(bay, asked, id, lines, cancel, before).ConfigureAwait(false) is { } notBegun)
                    {
                        return notBegun;
                    }

                    end = await FollowOplAsync(opl, bay, asked, id, lines, cancel).ConfigureAwait(false);
                }
            }
            else
            {
                end = await FollowOplAsync(opl, bay, asked, null, lines, cancel).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (before.IsCancellationRequested && end is null)
        {
            // Never once the change was asked for: neither BeginOplAsync's request nor FollowOplAsync ends so.
            return LeftFirst(asked);
        }
        catch (LoadoutBayException ex) when (end is null && asked.Kind == OplRunKind.Watch)
        {
            // The PS2 goes on with it, or is over with it and starts Loadout Bay again.
            log.Add(ex.LogText);
            return Moved(FilesTexts.OplLost(TimeSpan.Zero));
        }
        catch (LoadoutBayException ex) when (end is null)
        {
            return CantBegin(asked.Still, ex) with { ReadAgain = true };
        }

        lines.IsOver();
        var result = await AfterOplAsync(opl, asked, end?.Status?.Id ?? id, comes, end, lines).ConfigureAwait(false);

        // How it ended is told by this: the next Connect doesn't say it again (OplMoveLook.Ran). One found running was asked for elsewhere, and
        // Finish is no change of OPL's partition.
        return end?.Status switch
        {
            { NeedsNewerLoadout: false, End: OplMoveEnd.Done } done => result with
            {
                OplRan = asked.Kind == OplRunKind.Finish ? null
                    : new OplJobNoted(done.Id, done.IsSwitch, asked.From, asked.To, asked.Kind == OplRunKind.Watch ? null : DateOnly.FromDateTime(clock.GetLocalNow().DateTime)),
                OplUses = asked.To.Length > 0 ? asked.To : result.OplUses,
            },
            { NeedsNewerLoadout: false, Running: false, End: OplMoveEnd.Cancelled or OplMoveEnd.Failed } over => result with
            {
                OplRan = new OplJobNoted(over.Id, over.IsSwitch, asked.From, asked.To, null), ConsoleKey = end.ConsoleKey,
            },
            null => result with { OplAsked = AskedFor(asked) },
            _ => result,
        };
    }

    // For the next Connect, which says it where nothing of that came to the disk: only this run knows that it was asked for.
    private static OplAskedFor? AskedFor(OplAsked asked) =>
        asked is { Kind: OplRunKind.Move or OplRunKind.Switch, Setup.Info.OplMove: { } before } ? new OplAskedFor(asked.From, asked.Kind == OplRunKind.Switch ? asked.To : null, before) : null;

    // The PS2 is the one the question was about, and so are OPL's partition, what is in it, the partitions it left and how the last change of it
    // stands, a doubt about the disk among that; else what to say, nothing being sent.
    private static async Task<FilesResult?> IsNotAsAskedAsync(LoadoutBayClient bay, OplAsked asked, SetupSnapshot setup, CancellationToken cancellationToken)
    {
        if (await IsAnotherAsync(bay, setup.Host, setup.Info.ConsoleKey, cancellationToken).ConfigureAwait(false) is { } another)
        {
            return another;
        }

        var (then, now) = (setup.Info, await bay.GetConsoleInfoAsync(cancellationToken).ConfigureAwait(false));
        var same = now.OplPartition == then.OplPartition && now.OplSetting == then.OplSetting && now.OplMove == then.OplMove && now.OplWhole == then.OplWhole
            && now.OplLeft.SequenceEqual(then.OplLeft) && now.OplAt.SequenceEqual(then.OplAt) && now.BayPath == then.BayPath && now.ApaJail == then.ApaJail
            && now.DiskChangeHeld == then.DiskChangeHeld;
        if (same && asked.Inside is { } inside)
        {
            var count = await bay.CountTreeAsync(new Place(PlaceKind.Partition, asked.From).Root, null, cancellationToken).ConfigureAwait(false);
            same = (count.Files, count.Folders, count.Bytes, count.LeftOut, count.FirstBig) == (inside.Files, inside.Folders, inside.Bytes, inside.LeftOut, inside.FirstBig);
        }

        return same ? null : new FilesResult(FilesTexts.OplChanged) { ReadAgain = true, SetupOld = true, Next = OplNext.TryAgain };
    }

    // OPL's own setting, which the switch changes: null once a copy is on this PC, or where there is none yet, else why not.
    private async Task<string?> KeepSettingAsync(OplRunParts opl, LoadoutBayClient bay, SetupSnapshot setup, CancellationToken cancellationToken)
    {
        const string Folder = "hdd0:__common/OPL";
        const string Name = "conf_hdd.cfg";
        if ((await SetupSaver.ListAsync(bay, Folder, deviceRoot: false, cancellationToken).ConfigureAwait(false)).File(Name) is not { } listed
            || await SetupSaver.ReadOrNullAsync(bay, Folder + "/" + Name, listed.Size, whole: true, cancellationToken).ConfigureAwait(false) is not { } content)
        {
            return null;
        }

        return new SaveCopies(opl.Copies, opl.CopiesRoot(), clock.GetUtcNow(), setup.Info.ConsoleKey).Keep(Folder + "/" + Name, content);
    }

    // Whether a partition has the file Loadout Bay was started from, which is in another.
    internal static async Task<bool> HasBayAsync(LoadoutBayClient bay, BayConsoleInfo info, string partition, CancellationToken cancellationToken)
    {
        if (Place.Of(info.BayPath ?? string.Empty) is not { Place.Kind: PlaceKind.Partition, Inner.Length: > 0 } at)
        {
            return false;
        }

        try
        {
            return await bay.CountTreeAsync(new Place(PlaceKind.Partition, partition).PathOf(at.Inner), null, cancellationToken).ConfigureAwait(false) is { Files: 1, Folders: 0 };
        }
        catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusNotFound)
        {
            return false;
        }
    }

    // Asks Loadout Bay for the change: null once it runs, else how it stands. A cancel that comes while the request is out waits for its answer,
    // which can take minutes, so the page says at once that it is stopping.
    private async Task<FilesResult?> BeginOplAsync(LoadoutBayClient bay, OplAsked asked, string id, OplLines lines, CancellationToken cancel, CancellationToken before)
    {
        var date = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        try
        {
            before.ThrowIfCancellationRequested();
            using var stopping = cancel.Register(lines.Stop);

            // What a change that was cut short leaves to tell stays in its record on the PS2, unless this one begins.
            static void Told(OplMoveRecord record)
            {
            }

            var settled = asked.Kind == OplRunKind.Move
                ? await bay.MoveOplAsync(asked.To, asked.Megabytes, asked.From, date, id, Told, before).ConfigureAwait(false)
                : await bay.SwitchOplAsync(asked.To, asked.From, date, id, Told, before).ConfigureAwait(false);
            return settled is null ? null
                : Reads(NotBegun(asked.Still, FilesTexts.OplEarlierSettled(settled.Doubt, (await NewPartitionAsync(bay, settled).ConfigureAwait(false)).Left))) with { Next = OplNext.TryAgain };
        }
        catch (LoadoutBayException ex) when (ex.OplMayRun)
        {
            log.Add(ex.LogText);
            return Moved(FilesTexts.OplMayRun(Takes(asked), stopped: asked.Kind == OplRunKind.Move && cancel.IsCancellationRequested)) with { OplAsked = AskedFor(asked) };
        }
        catch (LoadoutBayException ex)
        {
            return await NotTakenAsync(bay, asked, ex).ConfigureAwait(false);
        }
    }

    // Loadout Bay refused, and none of it is done.
    private static async Task<FilesResult> NotTakenAsync(LoadoutBayClient bay, OplAsked asked, LoadoutBayException refusal)
    {
        if (refusal.BusyWith is BayBusyWith.OplJob or BayBusyWith.Install)
        {
            return Reads(CantBegin(asked.Still, refusal));
        }

        if (refusal.Status == BayWire.StatusStale || (refusal.Status == BayWire.StatusExists && asked.Kind == OplRunKind.Move))
        {
            return Reads(new FilesResult(FilesTexts.OplChanged)) with { Next = OplNext.TryAgain };
        }

        var (reason, next) = (refusal.NeedsNewerBay ? FilesTexts.OplNeedsNewerBay : refusal.Message, OplNext.None);
        try
        {
            if (refusal.Status == BayWire.StatusTooLarge
                && !(await bay.ListPartitionsAsync(CancellationToken.None).ConfigureAwait(false)).FitsMegabytes.Contains(asked.Megabytes))
            {
                (reason, next) = (FilesTexts.OplNoPlace(asked.Megabytes), OplNext.ChooseSize);
            }
            else if (refusal.BusyWith == BayBusyWith.OplNotSettled && (await bay.GetConsoleInfoAsync(CancellationToken.None).ConfigureAwait(false)).OplMove?.To == asked.To)
            {
                reason = FilesTexts.OplNameHeld(asked.To);
            }
        }
        catch (LoadoutBayException)
        {
            // Loadout Bay's own words then.
        }

        return Reads(NotBegun(asked.Still, reason)) with { Next = next };
    }

    // Asks the job how far it is until it is over or Loadout Bay starts again, and never throws: whatever goes wrong here, the job may go on.
    // A null id is a job found running, whose own is taken.
    private async Task<OplEnd> FollowOplAsync(OplRunParts opl, LoadoutBayClient bay, OplAsked asked, string? id, OplLines lines, CancellationToken cancel)
    {
        var meter = new OplMeter(asked.Headline, Takes(asked), time, clock);
        using var stopping = cancel.Register(lines.Stop);
        using var wakes = CancellationTokenSource.CreateLinkedTokenSource(cancel, Leaves);
        var asksToStop = true;
        OplMoveStatus? last = null;

        // Not before the first answer where the job's id isn't known: another's is never stopped.
        bool StopIsDue() => cancel.IsCancellationRequested && asksToStop && id is not null && last?.MayCancel != false;
        OplEnd Lost() => new(null)
        {
            Takes = meter.Left, Stopped = asked.Kind is OplRunKind.Move or OplRunKind.Watch && cancel.IsCancellationRequested && last?.MayCancel != false,
        };
        try
        {
            while (true)
            {
                if (StopIsDue())
                {
                    asksToStop = false;
                    await StopOplAsync(bay, id!).ConfigureAwait(false);
                    lines.StopIsOut();
                }

                // Only leaving cuts a request: the connection is out of step then, and nothing asks on it again.
                last = await bay.GetOplMoveStatusAsync(Leaves).ConfigureAwait(false);
                id ??= last.Id;
                if (last.NeedsNewerLoadout)
                {
                    return new OplEnd(last);
                }

                if (last.Id != id)
                {
                    log.Add("Loadout Bay told of another change of OPL's partition than the one Loadout asked for.");
                    return Lost() with { Stopped = false };
                }

                if (!last.Running || last.Step == OplMoveStep.Restart)
                {
                    if (last.End == OplMoveEnd.Done)
                    {
                        // A Cancel came too late here as well, however fast the switch was.
                        lines.GoesOn();
                        return new OplEnd(last);
                    }

                    var (left, megabytes, key) = await NewPartitionAsync(bay, Record(asked, last)).ConfigureAwait(false);
                    return new OplEnd(last) { NewPartition = left, Megabytes = megabytes, ConsoleKey = key };
                }

                if (last.Step >= OplMoveStep.Switch)
                {
                    // A Cancel came too late: the job goes on, and the page with it.
                    lines.GoesOn();
                }

                lines.Tell(meter.Line(last));
                if (StopIsDue())
                {
                    continue;
                }

                try
                {
                    await Task.Delay(opl.AskEvery, cancel.IsCancellationRequested ? Leaves : wakes.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!Leaves.IsCancellationRequested)
                {
                    // Cancel: it is sent at once.
                }
            }
        }
        catch (OperationCanceledException) when (Leaves.IsCancellationRequested)
        {
            return new OplEnd(last) { Left = true };
        }
        catch (LoadoutBayException ex)
        {
            log.Add(ex.LogText);
            return Lost();
        }
    }

    // A stop that comes too late, or finds the job over, changes nothing: its next status tells how it ends.
    private static async Task StopOplAsync(LoadoutBayClient bay, string id)
    {
        try
        {
            await bay.StopOplMoveAsync(id, CancellationToken.None).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (ex.Status is BayWire.StatusBusy or BayWire.StatusNotFound or BayWire.StatusStale)
        {
        }
    }

    // What the question said it takes, by the same reckoning.
    private static TimeSpan Takes(OplAsked asked) => asked.Inside is { } inside ? TransferTime.OfOplMove(inside.Bytes, inside.Files) : TimeSpan.FromMinutes(1);

    // The end a job told, as the record of it has it.
    private static OplMoveRecord Record(OplAsked asked, OplMoveStatus status) => new(
        OplMoveNow.Ended, status.IsSwitch, asked.From, asked.To, asked.Megabytes, null, status.End, status.Why, status.Status, status.NewOne, status.Id);

    // What to say of a move's new partition that isn't gone, empty for one that is, or where there was none; and its size. The record of a job
    // found running is the PS2's own.
    private static async Task<(string Left, int Megabytes, string? ConsoleKey)> NewPartitionAsync(LoadoutBayClient bay, OplMoveRecord record)
    {
        var held = false;
        string? key = null;
        BayPartitions? disk = null;
        try
        {
            var info = await bay.GetConsoleInfoAsync(CancellationToken.None).ConfigureAwait(false);
            held = info.DiskChangeHeld;
            key = info.ConsoleKey;
            record = record.To.Length == 0 && info.OplMove is { } own && own.Id == record.Id ? own : record;
            disk = await bay.ListPartitionsAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (LoadoutBayException)
        {
            // What the job itself says is told then.
        }

        return (record.NewNow(held, disk) == OplNewNow.Gone ? string.Empty : FilesTexts.OplNewPartitionNow(record, held, disk), record.Megabytes, key);
    }

    // ---- After the PS2's part ----

    // end is null where nothing was asked of the PS2, as Loadout Bay needn't start again.
    private async Task<FilesResult> AfterOplAsync(OplRunParts opl, OplAsked asked, string id, bool comes, OplEnd? end, OplLines lines)
    {
        if (end is { Left: true })
        {
            return Moved(FilesTexts.OplGoesOn);
        }

        if (end is { Status: null })
        {
            return Moved(FilesTexts.OplLost(end.Takes, end.Stopped));
        }

        if (end?.Status is { } status)
        {
            if (status.NeedsNewerLoadout)
            {
                return Moved(FilesTexts.OplJobTooNew);
            }

            if (status is { Running: false, End: not OplMoveEnd.Done })
            {
                return NotSwitched(asked, status, end);
            }

            // Nothing more is changed on a disk that refuses writes; what was told once isn't told by Finish again.
            if (status.Doubt == OplMoveDoubt.MayNotLast && asked.Kind != OplRunKind.Finish)
            {
                return Moved(FilesTexts.OplDoneRefused(asked.Now));
            }
        }

        var notSaved = string.Empty;
        LoadoutBayClient bay;
        try
        {
            if (end?.Status is { Running: true } && comes)
            {
                lines.Tell(FilesTexts.OplLine(asked.Headline, FilesTexts.OplRestarting, stops: false));
                try
                {
                    bay = await BayUpgrade.WaitForAsync(asked.Host, id, opl.RestartWait, opl.Port, Leaves).ConfigureAwait(false);
                }
                catch (LoadoutBayException ex)
                {
                    log.Add(ex.LogText);
                    return Moved(FilesTexts.OplNotStarted(asked.Now));
                }

                // One that ran from memory (StartBayAsync) is there in the version the PS2 had: the restart started that one from the new partition.
                var updates = asked.UpdatesBayTo ?? (asked.Setup?.BayVersion == opl.BayVersion && bay.Hello.Version != opl.BayVersion ? opl.BayVersion : null);
                if (updates is { } version && opl.BayElf() is { } elf)
                {
                    bay.Dispose();
                    lines.Tell(FilesTexts.OplLine(asked.Headline, FilesTexts.OplUpdatingBay(version), stops: false));
                    try
                    {
                        notSaved = FilesTexts.OplBayNotSaved(
                            await BayUpgrade.RunAsync(asked.Host, elf, save: true, port: opl.Port, restartTimeout: opl.RestartWait, cancellationToken: Leaves).ConfigureAwait(false));
                    }
                    catch (LoadoutBayException ex)
                    {
                        log.Add(ex.LogText);
                        return Moved(FilesTexts.OplBayNotUpdated(asked.Now, ex.Message));
                    }

                    bay = await connect(Leaves).ConfigureAwait(false);
                }
            }
            else if (end is not null && comes && asked.Kind != OplRunKind.Watch)
            {
                return Moved(FilesTexts.OplNotRestarted(asked.Now, FilesTexts.OplRunsFrom(asked.Setup!.Info.BayPath)), OplNext.Finish);
            }
            else
            {
                bay = await connect(Leaves).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (Leaves.IsCancellationRequested)
        {
            return Moved(FilesTexts.OplGoesOn);
        }
        catch (LoadoutBayException ex)
        {
            return MenusWait(asked, ex);
        }

        // As it is now, on the connection of the Loadout Bay that runs now.
        SetupSnapshot now;
        OplMenuPlan menus;
        SetupSnapshot? back = null;
        using (bay)
        {
            try
            {
                if (asked.Setup is { } setup && await IsAnotherAsync(bay, asked.Host, setup.Info.ConsoleKey, Leaves).ConfigureAwait(false) is { } another)
                {
                    return Moved(FilesTexts.OplMenusWait(asked.Now, another.News.Headline));
                }

                now = await opl.ReadAsync(bay, asked.Host, Leaves).ConfigureAwait(false);
                if (now.Info.OplSetting != OplSetting.Named || (asked.To.Length > 0 && now.Info.OplPartition != asked.To))
                {
                    return Moved(FilesTexts.OplPartitionNotRead(again: false, last: null));
                }

                if (asked.Kind == OplRunKind.Watch)
                {
                    return await WatchedAsync(bay, now, end!.Status!).ConfigureAwait(false) with { ConsoleKey = now.Info.ConsoleKey, OplUses = now.Info.OplPartition };
                }

                menus = asked.Kind == OplRunKind.Finish
                    ? await PlanWhatIsLeftAsync(bay, now, asked.To, asked.Menus.Changes, Leaves).ConfigureAwait(false)
                    : await OplMenus.PlanAsync(
                        bay, now, [.. now.Info.OplLeft.Select(left => left.Name)], asked.To, menu => OplStarts.Reaches(now, asked.To, menu.Launcher), Leaves, asked.Menus.Changes)
                        .ConfigureAwait(false);
                if (asked.Kind == OplRunKind.Finish)
                {
                    // What Restore previous menu… will see of the menus this changes, for the news that name it.
                    back = await SetupRestore.LookedAtAsync(bay, now, menus.Changes.SelectMany(change => change.Files.Keys).Select(path => now.File(path).Content), Leaves).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (Leaves.IsCancellationRequested)
            {
                return Moved(FilesTexts.OplGoesOn);
            }
            catch (LoadoutBayException ex)
            {
                return MenusWait(asked, ex);
            }
        }

        return await ChangeMenusAsync(opl, asked, now, back ?? now, menus, notSaved, end?.Status?.Doubt ?? OplMoveDoubt.None, lines).ConfigureAwait(false);
    }

    // Finish leaves what a menu's launcher has no next choice for to the removal of the old partition, so that nothing is left for it to do again.
    internal static Task<OplMenuPlan> PlanWhatIsLeftAsync(LoadoutBayClient bay, SetupSnapshot now, string to, IReadOnlyList<OplMenuChange>? asked, CancellationToken cancellationToken) =>
        OplMenus.PlanAsync(bay, now, [.. now.Info.OplLeft.Select(left => left.Name)], to, _ => false, cancellationToken, asked);

    // It ended, and OPL uses the partition it used; or, by an end that says neither, that isn't known.
    private static FilesResult NotSwitched(OplAsked asked, OplMoveStatus status, OplEnd end)
    {
        // One that ended in its list or its make left none to remove.
        var made = !status.IsSwitch && status.Step > OplMoveStep.Make;
        return status switch
        {
            { End: OplMoveEnd.Moving, Why: OplMoveWhy.Refused } => Reads(new FilesResult(FilesTexts.OplRefusedWrite(asked.Still, end.NewPartition))),
            { End: OplMoveEnd.Cancelled } => Reads(new FilesResult(FilesTexts.OplCancelled(asked.Still, made || status.Step == OplMoveStep.Make, end.NewPartition, status.Doubt))),
            { End: OplMoveEnd.Failed } => Reads(new FilesResult(FilesTexts.OplFailed(asked.Still, status, end.Megabytes, made, end.NewPartition)))
                with { Next = asked.Kind == OplRunKind.Watch ? OplNext.None : FilesTexts.NextAfter(status) },
            _ => Moved(FilesTexts.OplPartitionNotRead(again: false, last: null)),
        };
    }

    // The new Loadout Bay was seen, or runs from where it did, and the PS2 couldn't be read then: no menu was touched.
    private FilesResult MenusWait(OplAsked asked, LoadoutBayException failure)
    {
        log.Add(failure.LogText);
        return asked.Kind != OplRunKind.Watch && asked.Menus.Changes.Count == 0
            ? Moved(Done(asked, null, string.Empty, OplMoveDoubt.None, []))
            : Moved(FilesTexts.OplMenusWait(asked.Now, failure.Message), OplNext.Finish);
    }

    // Each menu by a save of its own, which keeps its old file on the PS2 and on this PC; one that fails doesn't stop the next.
    private async Task<FilesResult> ChangeMenusAsync(
        OplRunParts opl, OplAsked asked, SetupSnapshot now, SetupSnapshot back, OplMenuPlan menus, string notSaved, OplMoveDoubt doubt, OplLines lines)
    {
        var notChanged = new List<(StartupMenu Menu, string Why)>();
        var changed = new List<StartupMenu>();
        var partly = false;
        CardNews? look = null;
        foreach (var change in menus.Changes)
        {
            var line = FilesTexts.OplChangingMenu(asked.Headline, change.Menu);
            if (!await MayChangeMenuAsync(line).ConfigureAwait(false))
            {
                return Moved(FilesTexts.OplGoesOn);
            }

            lines.Tell(line);
            var saved = await SetupSaver.SaveAsync(
                asked.Host, now, new SaveRequest(change.Files, NewCardFolder: false, Restore: false), opl.Copies, opl.CopiesRoot(), clock.GetUtcNow, log, CancellationToken.None, opl.Port, copies)
                .ConfigureAwait(false);
            if (saved.Outcome == SaveOutcome.Saved || (saved.InDoubt.Count == 0 && saved.Written.Count == change.Files.Count))
            {
                // Also where the PS2 told an error, and every file of it reads back as it was sent.
                changed.Add(change.Menu);
                continue;
            }

            var why = FilesTexts.OplMenuNotSaved(change.Menu, saved);
            look ??= saved.Outcome == SaveOutcome.ConnectionLost ? FilesTexts.OplMenuCut(asked.Now, change.Menu, saved)
                : saved.InDoubt.Count > 0 ? FilesTexts.OplMenuInDoubt(asked.Now, change.Menu, saved.InDoubt, why)
                : null;
            partly |= saved.Written.Count > 0;
            notChanged.Add((change.Menu, why));
        }

        // What the question named and isn't there any more, or can't be changed now.
        var there = StartupMenus.Of(now).Menus;
        foreach (var named in asked.Menus.Changes.Select(change => change.Menu).Where(menu => !notChanged.Exists(each => each.Menu.Id == menu.Id)))
        {
            var found = there.Where(menu => menu.Paths.Intersect(named.Paths, StringComparer.OrdinalIgnoreCase).Any()).ToList();
            var why = named.Paths.FirstOrDefault(path => !found.Exists(menu => menu.Paths.Contains(path, StringComparer.OrdinalIgnoreCase))) is { } gone ? FilesTexts.OplMenuOut(gone)
                : found.Find(menu => menu.ReadOnly is not null)?.ReadOnly;
            if (why is not null)
            {
                notChanged.Add((named, why));
                partly |= found.Exists(menu => changed.Exists(each => each.Id == menu.Id));
            }
        }

        // What such a menu holds shows only at the next Connect, which looks at each file whose note stayed.
        if (look is not null)
        {
            return Moved(look);
        }

        if (notChanged.Count > 0)
        {
            var from = asked.Kind == OplRunKind.Finish ? now.Info.OplLeft.Select(left => left.Name).FirstOrDefault(asked.From) : asked.From;
            return Moved(FilesTexts.OplMenusNotChanged(asked.Now, notChanged, from, partly), OplNext.Finish);
        }

        // Another Loadout changed them since this page read the PS2.
        if (asked is { Kind: OplRunKind.Finish, RestartsBay: false } && changed.Count == 0)
        {
            return Moved(FilesTexts.OplNothingLeft(asked.To, menus.Stays));
        }

        // What the question told already isn't told again.
        var stays = menus.Stays.Where(each => each.Menu is { ReadOnly: null }).Select(each => each.Why).Except(asked.Menus.Stays.Select(each => each.Why), StringComparer.Ordinal);
        return Moved(asked.Kind == OplRunKind.Finish ? FilesTexts.OplFinished(changed, asked.To, GoBack(back, menus.Changes), stays) : Done(asked, now.Info.OplFreeBytes, notSaved, doubt, stays));
    }

    // Whether each menu as it was can be put back once all are changed, by the rule about the last way to start Loadout Bay, as Restore previous menu… goes by it.
    private static bool GoBack(SetupSnapshot back, IReadOnlyList<OplMenuChange> changes)
    {
        var after = back.With(changes.SelectMany(change => change.Files).DistinctBy(file => file.Key, StringComparer.OrdinalIgnoreCase).ToDictionary());
        return changes.All(change => !BayWays.Refuses(after, change.Files.Keys.ToDictionary(path => path, path => back.File(path).Content)));
    }

    private static CardNews Done(OplAsked asked, long? free, string notSaved, OplMoveDoubt doubt, IEnumerable<string> stays) => FilesTexts.OplDone(
        asked.Now,
        asked.Kind switch
        {
            OplRunKind.Move => FilesTexts.OplMadeDetail(free, asked.From, asked.OldMegabytes),
            OplRunKind.Switch => FilesTexts.OplSwitchedDetail(free, asked.From, asked.Back),
            _ => string.Empty,
        },
        notSaved, doubt, stays);

    // Waits while closing's question stands. False once Loadout closes: the menu stays as it is, for the next Connect.
    private async Task<bool> MayChangeMenuAsync(CardNews line)
    {
        do
        {
            if (Held() is { IsCompleted: false } stands)
            {
                try
                {
                    await stands.WaitAsync(Leaves).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (Leaves.IsCancellationRequested)
                {
                    return false;
                }
            }

            if (Leaves.IsCancellationRequested)
            {
                return false;
            }
        }
        while (!Begins(line));

        return true;
    }

    // The end of a job no question of this Loadout told of, by the PS2's own record of it.
    private async Task<FilesResult> WatchedAsync(LoadoutBayClient bay, SetupSnapshot now, OplMoveStatus status)
    {
        var info = now.Info;
        var record = info.OplMove is { } own && own.Id == status.Id ? own : null;
        var from = record?.From ?? info.OplLeft.Select(left => left.Name).FirstOrDefault(string.Empty);
        var asked = new OplAsked(status.IsSwitch ? OplRunKind.Switch : OplRunKind.Move, now.Host, now, from, info.OplPartition, FilesTexts.OplMoving(null), FilesTexts.OplMoveStill)
        {
            Megabytes = record?.Megabytes ?? 0,
            Back = FilesTexts.OplNumber(info.OplPartition) < FilesTexts.OplNumber(from),
        };
        var menus = await PlanWhatIsLeftAsync(bay, now, info.OplPartition, null, Leaves).ConfigureAwait(false);
        var restart = OplMovePlans.RunsFromLeft(info, info.OplPartition) && await HasBayAsync(bay, info, info.OplPartition, Leaves).ConfigureAwait(false);
        return menus.Changes.Count > 0 || restart
            ? Moved(FilesTexts.OplFinishLeft(info.OplPartition, status.IsSwitch && from.Length > 0 ? from : null, menus.Changes, status.Doubt), OplNext.Finish)
            : Moved(asked.Megabytes == 0 && !status.IsSwitch ? FilesTexts.OplDone(FilesTexts.OplIsChanged, string.Empty, string.Empty, status.Doubt, [])
                : Done(asked, info.OplFreeBytes, string.Empty, status.Doubt, []));
    }

    // The PS2 as it is now for a plan without a move, or why nothing can be planned.
    private static async Task<(FilesResult? Refusal, SetupSnapshot Now)> LookAtOplAsync(
        LoadoutBayClient bay, FilesContext context, string still, CancellationToken cancellationToken)
    {
        var setup = context.Setup;
        if (await IsAnotherAsync(bay, setup.Host, setup.Info.ConsoleKey, cancellationToken).ConfigureAwait(false) is { } another)
        {
            return (another, setup);
        }

        var info = await bay.GetConsoleInfoAsync(cancellationToken).ConfigureAwait(false);
        var now = setup with { Info = info, BayVersion = bay.Hello.Version };

        // Its list tells only why a setting can't be read.
        var disk = OplMovePlans.Unsure(now, null) == FilesTexts.OplSettingUnread ? await bay.ListOrNullAsync(cancellationToken).ConfigureAwait(false) : null;
        var reason = info.OplSetting == OplSetting.Lost ? FilesTexts.OplChooseFirst
            : OplMovePlans.Unsure(now, disk) is { } unsure ? unsure
            : info.OplMove is null ? FilesTexts.OplNeedsNewerBay
            : info.ApaJail ? FilesTexts.OplSharedDisk
            : !now.HasOplPartition ? FilesTexts.OplNoPartition
            : info.OplMove.Now is OplMoveNow.Stopped or OplMoveNow.Switched ? FilesTexts.OplCutShort
            : null;
        return (reason is not null ? NotBegun(still, reason) with { ReadAgain = true }
            : info.OplPartition != setup.Info.OplPartition ? new FilesResult(FilesTexts.OplChanged) { ReadAgain = true, SetupOld = true }
            : null, now);
    }

    // ---- What a run ends with ----

    // Nothing was asked of the PS2, or it refused.
    private static FilesResult NotBegun(string still, string reason) => new(FilesTexts.OplNotBegun(still, reason));

    // The same by what Loadout Bay says: another's change of OPL's partition that runs is never told as one that didn't come about.
    private static FilesResult CantBegin(string still, LoadoutBayException refusal) =>
        refusal.BusyWith == BayBusyWith.OplJob ? new FilesResult(FilesTexts.OplChangesNow)
        : NotBegun(still, refusal.BusyWith == BayBusyWith.Install ? FilesTexts.OplWaitForInstall : refusal.Message);

    // OPL's partition is what it was, but the disk was worked on, or isn't as it was read.
    private static FilesResult Reads(FilesResult result) => result with { ReadAgain = true, DiskChanged = true, SetupOld = true };

    // OPL uses another partition, or that isn't known.
    private static FilesResult Moved(CardNews news, OplNext next = OplNext.None) => Reads(new FilesResult(news)) with { OplMoved = true, Next = next };

    // ---- What it shows meanwhile ----

    private sealed class OplWaits(OplLines lines) : IProgress<BayUse?>
    {
        public void Report(BayUse? value)
        {
            if (value is { } holder)
            {
                lines.Tell(FilesTexts.OplWaiting(holder));
            }
        }
    }

    // The run's busy lines. From a Cancel that can still stop it on, only that it is stopping shows, whatever the job tells meanwhile; Loadout
    // may be closed over that once the PS2 has the stop, as it does the rest by itself.
    private sealed class OplLines(IProgress<CardNews> progress)
    {
        private readonly Lock _gate = new();
        private CardNews? _last;
        private bool _stopping;
        private bool _over;

        public void Tell(CardNews line)
        {
            lock (_gate)
            {
                _last = line;
                if (!_stopping)
                {
                    progress.Report(line);
                }
            }
        }

        // On the thread of whoever pressed Cancel.
        public void Stop()
        {
            lock (_gate)
            {
                if (!_stopping && !_over && _last?.NoStop is null)
                {
                    _stopping = true;
                    progress.Report(FilesTexts.OplStopping);
                }
            }
        }

        public void StopIsOut()
        {
            lock (_gate)
            {
                if (_stopping)
                {
                    progress.Report(FilesTexts.OplStopping with { MayLeave = true });
                }
            }
        }

        public void GoesOn()
        {
            lock (_gate)
            {
                _stopping = false;
            }
        }

        // The PS2 is done with its part, or isn't watched any more: there is nothing a Cancel could stop.
        public void IsOver()
        {
            lock (_gate)
            {
                _over = true;
            }
        }
    }

    // How far the job is: one bar over the copy and its check, which take about as long as each other, and the time both still take, told by the
    // job itself once it ran a few seconds.
    private sealed class OplMeter(string headline, TimeSpan takes, TransferTime time, TimeProvider clock)
    {
        private long? _began;
        private double _from;

        /// <summary>What the job still took as it was last seen, to its end.</summary>
        public TimeSpan Left { get; private set; } = takes;

        public CardNews Line(OplMoveStatus status)
        {
            if (status.Step is not (OplMoveStep.Copy or OplMoveStep.Compare))
            {
                Left = status.Step >= OplMoveStep.Switch ? TimeSpan.Zero : Left;
                return FilesTexts.OplLine(
                    headline, status.IsSwitch ? FilesTexts.OplLeaveOn : status.Step >= OplMoveStep.Switch ? FilesTexts.OplSwitchingNow : FilesTexts.OplMaking, status.MayCancel);
            }

            var whole = time.Of(TransferWay.InsideHardDisk, status.Bytes, status.Files);
            var part = whole <= TimeSpan.Zero ? 0 : Math.Min(1, time.Of(TransferWay.InsideHardDisk, status.BytesDone, status.FilesDone) / whole);
            var done = (status.Step == OplMoveStep.Compare ? 1 + part : part) / 2;
            if (_began is not { } began)
            {
                (_began, _from) = (began = clock.GetTimestamp(), done);
            }

            var elapsed = clock.GetElapsedTime(began);
            var left = elapsed >= CopyMeter.MeasuredAfter && done > _from ? elapsed * ((1 - done) / (done - _from)) : whole * (1 - done);
            Left = left + TransferTime.OfOplMove(0, 0);
            return FilesTexts.OplLine(
                headline, status.Step == OplMoveStep.Copy ? FilesTexts.OplCopying(left) : FilesTexts.OplChecking(left), status.MayCancel, 100 * done);
        }
    }
}
