using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;

namespace Loadout.Files;

public sealed partial class FilesRunner
{
    // ---- Make partition… ----

    /// <summary>
    /// Makes the partition <paramref name="answer"/> asks for, of <see cref="PartitionMaking.Ask"/>'s question about
    /// <paramref name="disk"/>, on a connection of its own; the answer is the yes. A cancel ends only what comes before. The next read of
    /// the disk tells what became of one whose answer didn't come: nothing here is recorded.
    /// </summary>
    public async Task<FilesResult> MakePartitionAsync(
        BayPartitions disk, SetupSnapshot setup, FileAnswer answer, IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(disk);
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(progress);
        var name = answer.Text;
        if (PartitionMaking.Off(disk, setup) is not null || !PartitionMaking.Check(disk, name).Ok || answer.Option < 0 || answer.Option >= disk.FitsMegabytes.Count)
        {
            throw new ArgumentException("The question doesn't take this answer.", nameof(answer));
        }

        var started = clock.GetTimestamp();
        FilesResult result;
        try
        {
            using var bay = await ConnectAsync(progress, cancellationToken).ConfigureAwait(false);
            if (await IsAnotherAsync(bay, setup.Host, setup.Info.ConsoleKey, cancellationToken).ConfigureAwait(false) is { } another)
            {
                result = another;
            }
            else
            {
                // Whatever changed while closing's question stood Loadout Bay finds itself: a name taken by then, or no room.
                var line = FilesTexts.MakingPartition(name);
                do
                {
                    await WhileHeldAsync(Held, bay, cancellationToken).ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();
                }
                while (!Begins(line));

                progress.Report(line);
                result = await MakeAsync(bay, disk, setup, name, disk.FitsMegabytes[answer.Option]).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            result = new FilesResult(FilesTexts.MakeStopped);
        }
        catch (LoadoutBayException ex)
        {
            result = new FilesResult(FilesTexts.NotMade(name, ex.Message)) { ReadAgain = true };
        }

        Log(result.News, clock.GetElapsedTime(started));
        return result;
    }

    // From here on the partition may be made.
    private async Task<FilesResult> MakeAsync(LoadoutBayClient bay, BayPartitions disk, SetupSnapshot setup, string name, int megabytes)
    {
        FilesResult After(CardNews news) => new(news) { ReadAgain = true, DiskChanged = true };
        try
        {
            await bay.MakePartitionAsync(name, megabytes, confirmed: true, CancellationToken.None).ConfigureAwait(false);
            return After(FilesTexts.PartitionMade(name, megabytes)) with { Opens = new Place(PlaceKind.Partition, name) };
        }
        catch (LoadoutBayException ex) when (CopyToPcEnd.StopOf(ex) == CopyStop.Lost)
        {
            return After(FilesTexts.NotKnownWhether(name, made: true));
        }
        catch (LoadoutBayException ex) when (ex.ChangeHeld)
        {
            // It may come yet, whatever the list says now: no look decides that.
            return After(FilesTexts.MayStillAppear(name, ex.Message));
        }
        catch (LoadoutBayException ex) when (ex.DiskChangeFailed)
        {
            // Loadout Bay removes one it couldn't prepare, where the disk lets it.
            var (check, there, opens) = await AfterErrorAsync(bay, name).ConfigureAwait(false);
            return After(there is not null ? FilesTexts.HalfMade(name, unopened: opens == false)
                : check?.State == BayPartitionListState.Whole ? FilesTexts.NotMade(name, FilesTexts.ChangeNotTaken(ex.Message, check))
                : FilesTexts.NotKnownAfterError(name, made: true, check));
        }
        catch (LoadoutBayException ex)
        {
            return After(ex switch
            {
                BayGuardException { Reason.Length: > 0 } refused => FilesTexts.NotMade(name, refused.Reason),
                { Status: BayWire.StatusNoSpace or BayWire.StatusTooLarge } =>
                    FilesTexts.NoRoomToMake(megabytes, ex.Status == BayWire.StatusTooLarge, disk.LimitBytes, PartitionMaking.IsSonys(disk, setup)),
                { Status: BayWire.StatusExists } => FilesTexts.NameTaken(name),
                _ => FilesTexts.NotMade(name, ex.Message),
            });
        }
    }

    // After a change the disk didn't take: what its list is now, as only a whole one tells whether the partition is in it, and means that
    // the disk may be failing; and whether it opens. Nulls for what can't be told: a list looked at but not read is null too.
    private async Task<(BayPartitionCheck? Check, BayPartition? There, bool? Opens)> AfterErrorAsync(LoadoutBayClient bay, string name)
    {
        BayPartitionCheck? check = null;
        BayPartition? there = null;
        try
        {
            check = LogList(await bay.CheckPartitionsAsync(CancellationToken.None).ConfigureAwait(false));
            if (check.State != BayPartitionListState.Whole)
            {
                return (check, null, null);
            }

            there = (await bay.ListPartitionsAsync(CancellationToken.None).ConfigureAwait(false)).Partitions.FirstOrDefault(each => each.Name == name);
            var root = new Place(PlaceKind.Partition, name).Root;
            return (check, there, there is null ? null : BayWire.IsPath(root) && (await bay.GetPlaceSpaceAsync(root, CancellationToken.None).ConfigureAwait(false)).Opens);
        }
        catch (LoadoutBayException)
        {
            // A list that couldn't be read doesn't tell that the partition is gone, nor one that wasn't looked into that it doesn't open.
            return (there is null ? null : check, there, null);
        }
    }

    // The refusal where the PS2 isn't the one read, or can't be told from another: by the one rule of every page's changes.
    // The connection knows OPL's partition from its page already (FilesJobs.ConnectAsync).
    private static async Task<FilesResult?> IsAnotherAsync(LoadoutBayClient bay, string host, string? consoleKey, CancellationToken cancellationToken)
    {
        try
        {
            await ListedPs2.WithoutOpl(host, consoleKey).CheckAsync(bay, host, cancellationToken).ConfigureAwait(false);
            return null;
        }
        catch (OtherPs2Exception other)
        {
            return new FilesResult(other.Told ? FilesTexts.AnotherPs2ForDisk(other.Headline) : FilesTexts.MaybeAnotherPs2(other, host)) { ReadAgain = true, OtherPs2 = true };
        }
    }

    // ---- Remove partition… ----

    /// <summary>
    /// <see cref="PartitionRemoval.PlanAsync"/> on a connection of its own, closed when this returns, and where the disk's own error keeps a
    /// folder from being listed once more on another: only an error that comes again is told. A connection that can't be made is a refusal,
    /// too. <paramref name="before"/> is what an earlier remove's copy couldn't read (<see cref="FilesResult.AgainRemove"/>), null for none.
    /// </summary>
    /// <exception cref="ArgumentException">OPL left the partition: that one goes by <see cref="PlanRemoveOldOplAsync"/> only.</exception>
    public async Task<RemovalPlan> PlanRemovePartitionAsync(
        Place partition, FilesContext context, IProgress<CardNews> progress, CancellationToken cancellationToken, RemovalAgain? before = null)
    {
        ArgumentNullException.ThrowIfNull(partition);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(progress);
        if (OldOplRemoval.IsOld(partition.Name, context.Setup.Info))
        {
            throw new ArgumentException("OPL left this partition: first it goes out of the start-up menus.", nameof(partition));
        }

        RemovalPlan Refused(FilesResult result) => new(partition) { Refusal = result };
        try
        {
            var plan = await OnceAsync(null).ConfigureAwait(false);
            return plan is { Refusal: not null, Look: { Unread.Count: > 0 } seen } ? await OnceAsync(seen).ConfigureAwait(false) : plan;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Refused(new FilesResult(FilesTexts.RemoveStoppedBefore));
        }
        catch (AnotherPs2Exception ex)
        {
            return Refused(ex.Refusal);
        }
        catch (LoadoutBayException ex)
        {
            return Refused(new FilesResult(FilesTexts.NothingRemoved(ex.Message)));
        }

        async Task<RemovalPlan> OnceAsync(PartitionLook? seen)
        {
            using var again = await ConnectToAsync(context.Setup, () => ConnectAsync(progress, cancellationToken), cancellationToken).ConfigureAwait(false);
            return await PartitionRemoval.PlanAsync(again, partition, context, copies, time, TitleOf, clock, progress, cancellationToken, FreeBytes, seen, before).ConfigureAwait(false);
        }
    }

    // A connection to the PS2 of the setup that is made anew after an error of the disk's, each time to that PS2.
    private static async Task<BayAgain> ConnectToAsync(SetupSnapshot setup, Func<Task<LoadoutBayClient>> connects, CancellationToken cancellationToken)
    {
        return new BayAgain(await SameAsync().ConfigureAwait(false), SameAsync);

        async Task<LoadoutBayClient> SameAsync()
        {
            var bay = await connects().ConfigureAwait(false);
            try
            {
                return await IsAnotherAsync(bay, setup.Host, setup.Info.ConsoleKey, cancellationToken).ConfigureAwait(false) is { } another ? throw new AnotherPs2Exception(another) : bay;
            }
            catch
            {
                bay.Dispose();
                throw;
            }
        }
    }

    // The PS2 connected to isn't the one read; with its refusal.
    private sealed class AnotherPs2Exception(FilesResult refusal) : Exception
    {
        public FilesResult Refusal { get; } = refusal;
    }

    /// <summary>
    /// Removes the partition <paramref name="plan"/> is of. With a copy, one connection copies every file a copy can take to this PC, the
    /// partition being what the question told; then another, its own, removes it. On that one the copies are read once more, then the
    /// partition is looked at again: unless the disk lists it as before, and in it is all that was told or copied and nothing else,
    /// nothing is removed. All of that waits while closing's question stands, and is done again where it came up meanwhile. Then the copies are marked used, so that nothing takes them away, and only then is the remove asked for; no
    /// Cancel is heard from there on. A file the question named as one that can't be read is tried again, a memory card also where the rest
    /// isn't copied, and goes without a copy only where the disk's own error stops it again. Where that error stops any other, the copy
    /// goes on to its end to find all of those, and nothing is removed: <see cref="FilesResult.AgainRemove"/> has them for the next
    /// question.
    /// <paramref name="answer"/> is the answer to <see cref="RemovalPlan.Question"/>, and the yes.
    /// </summary>
    public async Task<FilesResult> RemovePartitionAsync(RemovalPlan plan, FileAnswer answer, IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(progress);
        if (plan.Refusal is { } refusal)
        {
            return refusal;
        }

        var started = clock.GetTimestamp();
        await Task.Run(copies.Sweep, CancellationToken.None).ConfigureAwait(false);
        var result = await RunOf(plan, answer, () => ConnectAsync(progress, cancellationToken), progress, null, cancellationToken).RunAsync().ConfigureAwait(false);
        Log(result.News, clock.GetElapsedTime(started));
        return result;
    }

    private RemovalRun RunOf(
        RemovalPlan plan, FileAnswer answer, Func<Task<LoadoutBayClient>> connects, IProgress<CardNews> progress, OldOplSteps? old, CancellationToken cancellationToken)
    {
        if (plan.Off is not null || plan.Question is null || plan.Look is not { } look || plan.Setup is not { } setup)
        {
            throw new InvalidOperationException("This remove is off.");
        }

        return new RemovalRun(
            plan.Partition, look, plan.Cards, setup, plan.Choice(answer), plan.Answers.Count == 1, copies, records, time, StillWhole, Held, Begins,
            () => ConnectToAsync(setup, connects, cancellationToken), AfterErrorAsync, progress, clock, old, cancellationToken);
    }

    // One remove as it runs.
    private sealed class RemovalRun(
        Place place, PartitionLook look, RemovalCards cards, SetupSnapshot setup, DeleteWay way, bool only, PcCopies copies, FilesRecords records, TransferTime time, Func<FileCopy, bool> stillWhole,
        Func<Task> held, Func<CardNews, bool> begins, Func<Task<BayAgain>> connect, Func<LoadoutBayClient, string, Task<(BayPartitionCheck? Check, BayPartition? There, bool? Opens)>> afterError,
        IProgress<CardNews> progress, TimeProvider clock, OldOplSteps? old, CancellationToken ct)
    {
        private readonly string _name = place.InWords;
        private readonly List<DeleteEntry> _toCopy = [.. PartitionRemoval.ToCopy(look, cards, way, only)];
        private readonly List<FileCopy> _files = [];

        // The files the question named that couldn't be read this time either, and those it didn't name that can't be.
        private readonly List<DeleteEntry> _given = [];
        private readonly List<DeleteEntry> _failed = [];
        private int _done;
        private long _bytes;
        private PcCopyTarget? _kept;
        private bool _copying = PartitionRemoval.ToCopy(look, cards, way, only).Any();

        // Whether the remove was asked for, or is about to be: the copies stay.
        private bool _begun;
        private string? _at;

        /// <summary>Whether the partition is gone or may be, for all that is known: the remove was asked for and not refused.</summary>
        public bool MayBeGone { get; private set; }

        public async Task<FilesResult> RunAsync()
        {
            try
            {
                if (_copying)
                {
                    using var from = await connect().ConfigureAwait(false);
                    if (await CopyAsync(from).ConfigureAwait(false) is { } refused)
                    {
                        return refused;
                    }

                    _copying = false;
                }
                else if (old is not null)
                {
                    // Before anything is changed, as it is with a copy.
                    using var first = await connect().ConfigureAwait(false);
                    if (await LookAsync(first).ConfigureAwait(false) is { } refused)
                    {
                        return refused;
                    }
                }

                if (old is not null && await old.BetweenAsync().ConfigureAwait(false) is { } stopped)
                {
                    return stopped;
                }

                using var last = await connect().ConfigureAwait(false);
                return await RemoveAsync(last).ConfigureAwait(false);
            }
            catch (AnotherPs2Exception ex)
            {
                return ex.Refusal;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return new FilesResult(Not(_copying ? FilesTexts.NotCopiedToRemove(_name, CopyStop.Cancelled, null, string.Empty) : FilesTexts.RemoveStoppedBefore, FilesTexts.YouStoppedIt));
            }
            catch (WayNotSeenException ex)
            {
                return Again(Not(FilesTexts.NothingRemoved(ex.Message), ex.Message));
            }
            catch (PartitionChangedException)
            {
                var changed = FilesTexts.PartitionChanged(_name, copied: _kept is not null);
                return Again(Not(changed, changed.Headline));
            }
            catch (PcCopyException ex)
            {
                var (stop, why) = (ex.DiskFull ? CopyStop.PcFull : CopyStop.PcFailed, ex.DiskFull ? ex.Path : ex.Message);
                return new FilesResult(Not(FilesTexts.NotCopiedToRemove(_name, stop, _at, why), FilesTexts.WhyNotCopied(stop, _at, why)));
            }
            catch (LoadoutBayException ex)
            {
                return Again(_copying
                    ? Not(FilesTexts.NotCopiedToRemove(_name, CopyToPcEnd.StopOf(ex), _at, ex.Message), FilesTexts.WhyNotCopied(CopyToPcEnd.StopOf(ex), _at, ex.Message))
                    : Not(FilesTexts.NothingRemoved(ex.Message), ex.Message));
            }
            finally
            {
                if (_kept is { } kept && !_begun)
                {
                    await Task.Run(() => copies.Drop(kept), CancellationToken.None).ConfigureAwait(false);
                }
            }
        }

        private static FilesResult Again(CardNews news) => new(news) { ReadAgain = true, DiskChanged = true };

        // What to say of a remove that wasn't asked for: the usual, or for a partition OPL left why, in its own words.
        private CardNews Not(CardNews usual, string why) => old is null ? usual : FilesTexts.OldOplNotRemoved(why);

        // The partition on this connection must be the one the question told of, with all that was in it; else why it stays.
        private async Task<FilesResult?> LookAsync(BayAgain again)
        {
            // A folder that couldn't be listed for the question must fail again; any other that fails ends it.
            var now = await PartitionLook.TakeAsync(again, place, pastErrors: look.Unread.Count > 0, null, ct).ConfigureAwait(false);
            if (old is not null)
            {
                // Its own rule, by the PS2 as it is read for it, right after the look: nothing of it is older.
                return now is null || !now.IsAs(look) ? throw new PartitionChangedException() : await old.JudgeAsync(again.Bay, now.Listed).ConfigureAwait(false);
            }

            // The last way to start Loadout Bay, by the PS2 as it is now: it may have changed since the question.
            var ways = now is null ? setup : await BayFilesNow.AskAsync(again.Bay, setup, [place.Root], ct).ConfigureAwait(false);
            return now is not null && PartitionRemoval.Off(now.Listed, ways) is { } off
                ? Again(FilesTexts.BayKeepsPartition(_name, off)) with { SetupOld = PartitionRemoval.Off(now.Listed, setup) is null }
                : now is not null && now.IsAs(look) ? null
                : throw new PartitionChangedException();
        }

        // ---- The copy ----

        private async Task<FilesResult?> CopyAsync(BayAgain from)
        {
            var headline = way == DeleteWay.CopyFirst ? FilesTexts.CopyingBeforeRemove(_name) : FilesTexts.TryingAgain(_name);
            progress.Report(new CardNews(CardNewsKind.Busy, headline, string.Empty) { RailLine = FilesTexts.CopyingRail(0, _toCopy.Count) });
            if (await LookAsync(from).ConfigureAwait(false) is { } refused)
            {
                return refused;
            }

            var here = new PcWork(from.Bay);
            var meter = new CopyMeter(headline, time, TransferWay.FromHardDisk, _toCopy.Count, _toCopy.Sum(file => (long)file.Listed.Size), progress, clock);
            meter.Begin();

            // Known to the job as it is made: its folder goes too where the connection is lost meanwhile.
            var kept = await here.DoAsync(
                () => _kept = copies.Start(PcCopyKind.Deleted, place, string.Empty, folder: true, setup.Info.ConsoleKey, PlaceMark.None)).ConfigureAwait(false);

            // A folder that can't be listed isn't made: it would look as if it were empty.
            foreach (var folder in look.Inside.Where(entry => way == DeleteWay.CopyFirst && entry.Listed.IsFolder && !look.Unread.Contains(entry.Inner)))
            {
                ct.ThrowIfCancellationRequested();
                await here.DoAsync(() =>
                {
                    copies.AddFolder(kept, folder.Inner);
                    return true;
                }).ConfigureAwait(false);
            }

            foreach (var entry in _toCopy)
            {
                ct.ThrowIfCancellationRequested();
                _at = FilesTexts.PathIn(entry.Inner);
                try
                {
                    if (_failed.Count == 0)
                    {
                        _files.Add(await from.ReadAsync(bay => KeepAsync(bay, kept, entry, meter)).ConfigureAwait(false));
                    }
                    else if (!cards.IsNamed(entry))
                    {
                        // Nothing is removed any more: the rest is only read, to find every other one that fails.
                        await from.ReadAsync(async bay =>
                        {
                            await ReadAsync(bay, entry, Stream.Null, meter).ConfigureAwait(false);
                            return true;
                        }).ConfigureAwait(false);
                    }
                }
                catch (LoadoutBayException ex) when (BayAgain.IsDisksError(ex))
                {
                    (cards.IsNamed(entry) ? _given : _failed).Add(entry);
                }

                _done++;
                _bytes += entry.Listed.Size;
                meter.Tell(_done, _bytes);
            }

            _at = null;
            if (_failed.Count > 0)
            {
                return Again(FilesTexts.NotReadToRemove(_name, [.. _failed.Select(file => FilesTexts.PathIn(file.Inner))])) with
                {
                    AgainRemove = new RemovalAgain(place) { ConsoleKey = setup.Info.ConsoleKey, Files = [.. _failed, .. cards.Others] },
                };
            }

            if (_given.Count == 0)
            {
                time.Learn(TransferWay.FromHardDisk, _bytes, _files.Count, meter.Elapsed);
            }
            else if (_files.Count == 0)
            {
                // No copy came of it: nothing is left of the try.
                _kept = null;
                await new PcWork(from.Bay).ToTheEndAsync(() => copies.Drop(kept)).ConfigureAwait(false);
            }

            return null;
        }

        private async Task<FileCopy> KeepAsync(LoadoutBayClient bay, PcCopyTarget kept, DeleteEntry entry, CopyMeter meter)
        {
            var here = new PcWork(bay);
            var file = await here.DoAsync(() => copies.Add(kept, entry.Inner, entry.Listed.Size, entry.Listed.Modified)).ConfigureAwait(false);
            await using var to = here.Write(file);
            await ReadAsync(bay, entry, to, meter).ConfigureAwait(false);
            return await here.DoAsync(() => copies.KeepAsync(file)).ConfigureAwait(false);
        }

        private Task ReadAsync(LoadoutBayClient bay, DeleteEntry entry, Stream to, CopyMeter meter) => bay.ReadPathToAsync(
            place.PathOf(entry.Inner), entry.Listed.Size, to, new Bytes(read => meter.Tell(_done, _bytes + read)), ct, BayWaits.BadSector);

        // ---- The remove ----

        private async Task<FilesResult> RemoveAsync(BayAgain last)
        {
            progress.Report(FilesTexts.CheckingBeforeRemove(_name));
            if (_failed.Count > 0 || _files.Count + _given.Count != _toCopy.Count || (_files.Count > 0 && _kept is null))
            {
                throw new InvalidOperationException("The partition has no whole copy.");
            }

            // Nothing goes while closing's question stands, as it says so. That may be for hours: all that is looked at is looked at after it, and once
            // more where it came up meanwhile.
            var line = FilesTexts.RemovingPartition(_name);
            do
            {
                await WhileHeldAsync(held, last.Bay, ct).ConfigureAwait(false);
                await SameCopiesAsync(last.Bay).ConfigureAwait(false);
                if (await LookAsync(last).ConfigureAwait(false) is { } refused)
                {
                    return refused;
                }

                ct.ThrowIfCancellationRequested();
            }
            while (!begins(line));

            progress.Report(line);
            var bay = last.Bay;
            var here = new PcWork(bay);
            if (_kept is { } kept)
            {
                await here.DoAsync(() =>
                {
                    copies.MarkUsed(kept);
                    return true;
                }).ConfigureAwait(false);
            }

            (_begun, MayBeGone) = (true, true);
            try
            {
                await bay.RemovePartitionAsync(place.Name, confirmed: true, CancellationToken.None).ConfigureAwait(false);
            }
            catch (LoadoutBayException ex) when (CopyToPcEnd.StopOf(ex) == CopyStop.Lost)
            {
                return Stays(FilesTexts.NotKnownWhether(_name, made: false));
            }
            catch (LoadoutBayException ex) when (ex.ChangeHeld)
            {
                // It may go yet, whatever the list says now: no look decides that.
                return Stays(FilesTexts.MayStillGo(_name, ex.Message));
            }
            catch (LoadoutBayException ex) when (ex.DiskChangeFailed)
            {
                var (check, there, opens) = await afterError(bay, place.Name).ConfigureAwait(false);
                if (there is not null)
                {
                    return Stays(look.Opens && opens == false ? FilesTexts.HalfRemoved(_name) : FilesTexts.NotRemovedWhole(_name, FilesTexts.ChangeNotTaken(ex.Message, check)));
                }

                if (check?.State != BayPartitionListState.Whole)
                {
                    return Stays(FilesTexts.NotKnownAfterError(_name, made: false, check));
                }

                // The error came after it: the list is whole, and without it.
            }
            catch (LoadoutBayException ex)
            {
                MayBeGone = false;
                return Stays(ex is BayGuardException { Reason.Length: > 0 } refusal
                    ? Not(FilesTexts.BayKeepsPartition(_name, refusal.Reason), FilesTexts.WhyKept(refusal.Reason)) : Not(FilesTexts.NotRemoved(_name, ex.Message), ex.Message));
            }

            await here.ToTheEndAsync(() => records.CloseIn(setup.Info.ConsoleKey, place)).ConfigureAwait(false);
            var header = MenuTargets.StartsHeader(setup, place.Name);
            var largest = await LargestAsync(bay).ConfigureAwait(false);
            var lost = _given.Intersect(cards.All).Concat(cards.Big).ToList();
            var files = _given.Except(cards.All).Select(file => FilesTexts.PathIn(file.Inner)).ToList();
            return Again(cards.ForGood
                ? FilesTexts.PartitionRemovedForGood(
                    _name, largest, _kept?.Path, _files.Count, [.. lost.Select(cards.NameOf)], lost.TrueForAll(RemovalCards.IsCard), files,
                    look.Files.Count() - _files.Count - lost.Count - files.Count + look.LeftOut, way, look.Unread.Count, header)
                : FilesTexts.PartitionRemoved(_name, largest, _kept?.Path, _files.Count, look.Lost, header)) with { ShowOnPc = _kept?.Path, Removed = place.Name };
        }

        // The copies are what was written, looked at before the partition as reading them may take minutes: only their mark comes between that look and the remove.
        private async Task SameCopiesAsync(LoadoutBayClient bay)
        {
            var here = new PcWork(bay);
            foreach (var copy in _files)
            {
                ct.ThrowIfCancellationRequested();
                if (!await here.DoAsync(() => stillWhole(copy)).ConfigureAwait(false))
                {
                    throw new PcCopyException(FilesTexts.CopyChangedBeforeDelete(Place.Named(copy.Ps2Path)!), copy.File);
                }
            }
        }

        // It isn't known to be gone: its copies stay on this PC all the same, and the news say where.
        private FilesResult Stays(CardNews news) => Again(FilesTexts.WithCopies(news, _kept?.Path, cards.ForGood ? _files.Count : null)) with { ShowOnPc = _kept?.Path };

        // The largest partition that fits now, in MB; null where that can't be told.
        private static async Task<int?> LargestAsync(LoadoutBayClient bay)
        {
            try
            {
                return (await bay.ListPartitionsAsync(CancellationToken.None).ConfigureAwait(false)).FitsMegabytes is { Count: > 0 } fits ? fits.Max() : null;
            }
            catch (LoadoutBayException)
            {
                return null;
            }
        }
    }
}
