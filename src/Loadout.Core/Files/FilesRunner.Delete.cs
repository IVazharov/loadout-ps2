using Loadout.Bay;
using Loadout.Cards;

namespace Loadout.Files;

/// <summary>How a delete ended, for <see cref="FilesTexts.Deleted"/>.</summary>
internal sealed record DeleteEnd(DeletePlan Plan)
{
    public CopyStop Stop { get; init; }

    /// <summary>Why it stopped, in words; for <see cref="CopyStop.PcFull"/> the path on this PC there was no room for.</summary>
    public string Reason { get; init; } = string.Empty;

    /// <summary>For <see cref="CopyStop.Lost"/>, that another PS2 answered as Loadout connected again; empty for none.</summary>
    public string Other { get; init; } = string.Empty;

    /// <summary>True for a delete with a copy on this PC first.</summary>
    public bool Copied { get; init; }

    /// <summary>True when it stopped while the copy to this PC was made or checked, before the first delete.</summary>
    public bool Copying { get; init; }

    /// <summary>The names of the items that are gone.</summary>
    public IReadOnlyList<string> Gone { get; init; } = [];

    /// <summary>The item it was at when it stopped, where some of it is gone or may be; null for none.</summary>
    public string? Half { get; init; }

    /// <summary>How many of that item's files are gone, and how many it had; (0, 0) where that isn't known.</summary>
    public (long Gone, long Files) HalfFiles { get; init; }

    /// <summary>The item, or its file, it stopped at with nothing of it deleted; null for none.</summary>
    public string? At { get; init; }

    /// <summary>True when what the PS2 has isn't what was read or copied: the item is <see cref="At"/>, or the place where that is null.</summary>
    public bool Changed { get; init; }

    /// <summary>The files deleted by themselves that the PS2 kept as <c>.bak</c>.</summary>
    public int Kept { get; init; }

    /// <summary>The folders deleted that stay, as the PS2 keeps <c>.bak</c> files in them.</summary>
    public IReadOnlyList<string> Staying { get; init; } = [];

    /// <summary>How many <c>.bak</c> files stay in those.</summary>
    public int BaksInStaying { get; init; }

    /// <summary>Where the copies of what is gone are on this PC; null without any.</summary>
    public string? Folder { get; init; }

    /// <summary>The files that couldn't be read for their copy, so that nothing was deleted, by their paths from the folder shown.</summary>
    public IReadOnlyList<string> Unread { get; init; } = [];

    /// <summary>The name of a file that couldn't be read to its end for its copy and stays only because it is as long as a memory card (<see cref="SavesRule.CountsByLength"/>); null for none.</summary>
    public string? AsLongAsACard { get; init; }

    /// <summary>The same of those that went without a copy, as the question said.</summary>
    public IReadOnlyList<string> Given { get; init; } = [];

    /// <summary>The same of those in <see cref="Half"/>: whether they are gone isn't known, but that they have no copy is.</summary>
    public IReadOnlyList<string> HalfGiven { get; init; } = [];

    /// <summary>Of how many files of the items deleted, or begun, this PC has a copy, and how many files those items had.</summary>
    public (int Here, int Of) Copies { get; init; }
}

public sealed partial class FilesRunner
{
    /// <summary><see cref="DeleteFiles.PlanAsync"/> on a connection of its own, closed when this returns. A connection that can't be made is a refusal, too.
    /// <paramref name="before"/> is what an earlier delete's copy couldn't read (<see cref="FilesResult.AgainDelete"/>), null for none.</summary>
    public async Task<DeletePlan> PlanDeleteAsync(
        FolderRead from, IReadOnlyList<string> names, FilesContext context, IProgress<CardNews> progress, CancellationToken cancellationToken, DeleteAgain? before = null)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(progress);
        DeletePlan Refused(CardNews news) => new(from, [.. names.Select(BayWire.NameText)]) { Refusal = new FilesResult(news) };

        try
        {
            using var again = await ConnectAgainAsync(from.Place, progress, cancellationToken).ConfigureAwait(false);
            await again.Bay.ThrowIfOplWaitsAsync(from.Place.Root, cancellationToken).ConfigureAwait(false);
            return await DeleteFiles.PlanAsync(
                again.Bay, from, names, context, copies, time, limits, progress, cancellationToken, FreeBytes,
                before is null ? null : plan => StillUnreadAsync(again, plan, before, progress, cancellationToken), PutsBack).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Refused(FilesTexts.DeleteStoppedBefore);
        }
        catch (LoadoutBayException ex)
        {
            return Refused(FilesTexts.NothingDeleted(ex.Message));
        }
    }

    /// <summary>
    /// Deletes what <paramref name="plan"/> says, on one connection. Nothing is deleted unless it is to the PS2 the plan is of,
    /// every item lists as the question knew it, all of it, and none is a name of a rename cut short on the stick. With a copy, every file of every item is then on this PC, as long as
    /// listed and read from that stick or card, before the first item goes; and right before each item its copies are read once
    /// more, and Loadout Bay's count of it must be what was copied. The change is recorded, and only then the delete is asked for.
    /// The record closes on an answer that tells what is gone; one that didn't come stays for the next Connect. A failure, a
    /// Cancel and a lost connection end the delete, what is gone staying gone; the copies of what isn't touched go.
    /// A file the disk's own error keeps from being read, at another try on a new connection too, goes without a copy only where the question
    /// named it. Any other such ordinary file ends the delete before it begins, once the rest was read to find every one
    /// (<see cref="FilesResult.AgainDelete"/>).
    /// <paramref name="answer"/> is the answer to <see cref="DeletePlan.Question"/>.
    /// </summary>
    public async Task<FilesResult> DeleteAsync(DeletePlan plan, FileAnswer answer, IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(progress);
        if (plan.Refusal is { } refusal)
        {
            return refusal;
        }

        if (plan.Off is not null || plan.Question is null)
        {
            throw new InvalidOperationException("This delete is off.");
        }

        var way = plan.Choice(answer);
        var started = clock.GetTimestamp();
        await Task.Run(copies.Sweep, CancellationToken.None).ConfigureAwait(false);
        FilesResult result;
        try
        {
            using var line = await ConnectAgainAsync(plan.From.Place, progress, cancellationToken).ConfigureAwait(false);
            var run = new DeleteRun(line, plan, way, copies, records, time, StillWhole, Held, progress, clock, cancellationToken);
            result = run.Result(await run.RunAsync().ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            result = new FilesResult(FilesTexts.DeleteStoppedBefore);
        }
        catch (LoadoutBayException ex)
        {
            result = new FilesResult(FilesTexts.NothingDeleted(ex.Message)) { ReadAgain = true };
        }

        Log(result.News, clock.GetElapsedTime(started));
        return result;
    }

    // Which of the files a delete's copy couldn't read fail again, each at another try on a new connection as well; one listed with another
    // size or date since is another file.
    private async Task<IReadOnlyList<DeleteEntry>> StillUnreadAsync(
        BayAgain again, DeletePlan plan, DeleteAgain before, IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        var place = plan.From.Place;
        if (before.Place != place || before.Mark != plan.From.Mark || before.ConsoleKey != plan.Setup?.Info.ConsoleKey)
        {
            return [];
        }

        var then = before.Files.Select(PartitionLook.What).ToHashSet();
        var read = plan.Items.SelectMany(item => item.Files).Where(file => then.Contains(PartitionLook.What(file)) && DeleteFiles.MayGoUnread(plan, file)).ToList();
        if (read.Count == 0)
        {
            return [];
        }

        var meter = new CopyMeter(
            FilesTexts.ReadingFilesAgain(place.InWords), time, plan.Way, read.Count, read.Sum(file => (long)file.Listed.Size), progress, clock, FilesTexts.ReadingFilesRail);
        meter.Begin();
        var unread = new List<DeleteEntry>();
        var (behind, bytes) = (0, 0L);
        foreach (var file in read)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (done, bytesDone) = (behind, bytes);
            try
            {
                await again.ReadAsync(async bay =>
                {
                    await bay.ReadPathToAsync(
                        place.PathOf(file.Inner), file.Listed.Size, Stream.Null, new Bytes(reached => meter.Tell(done, bytesDone + reached)), cancellationToken, BayWaits.Read(place))
                        .ConfigureAwait(false);
                    return true;
                }).ConfigureAwait(false);
            }
            catch (LoadoutBayException ex) when (BayAgain.IsDisksError(ex))
            {
                unread.Add(file);
            }

            bytes += file.Listed.Size;
            meter.Tell(++behind, bytes);
        }

        await new PlaceWatch(again.Bay, place, plan.From.Mark, plan.Listed, cancellationToken).SameAsync().ConfigureAwait(false);
        return unread;
    }

    // A rename on the stick, cut short, may have left what is asked for on the clusters of another name.
    private sealed class NameHeldException(FilesRecord rename) : LoadoutBayException(FilesTexts.HeldByRename(rename), BayWire.StatusBusy);

    // Files that couldn't be read, which the question hadn't named: nothing is deleted.
    private sealed class UnreadException : Exception;

    // What the PS2 has isn't what the question or the copy was of.
    private sealed class DeleteChangedException(string? item) : Exception
    {
        public string? Item { get; } = item;
    }

    // One delete as it runs.
    private sealed class DeleteRun(
        BayAgain line, DeletePlan plan, DeleteWay way, PcCopies copies, FilesRecords records, TransferTime time, Func<FileCopy, bool> stillWhole,
        Func<Task> held, IProgress<CardNews> progress, TimeProvider clock, CancellationToken ct)
    {
        private readonly Place _place = plan.From.Place;

        // Of the connection as it is now: an error of the disk's makes another.
        private LoadoutBayClient Bay => line.Bay;

        private PcWork Here => new(Bay);

        private PlaceWatch Watch
        {
            get
            {
                if (_watched?.Of != Bay)
                {
                    _watched = (Bay, new PlaceWatch(Bay, plan.From.Place, plan.From.Mark, plan.Listed, ct));
                }

                return _watched!.Value.Watch;
            }
        }

        private (LoadoutBayClient Of, PlaceWatch Watch)? _watched;

        // The files the disk's own error keeps from being read: those the question named, which go without a copy, and any other, with which
        // nothing is deleted.
        private readonly HashSet<DeleteEntry> _given = new(ReferenceEqualityComparer.Instance);
        private readonly List<DeleteEntry> _failed = [];
        private readonly Dictionary<DeleteItem, (PcCopyTarget Target, List<FileCopy> Files)> _kept = new(ReferenceEqualityComparer.Instance);

        // The items whose delete was recorded: their copies stay.
        private readonly HashSet<DeleteItem> _begun = new(ReferenceEqualityComparer.Instance);
        private readonly List<DeleteItem> _gone = [];
        private readonly int _files = plan.Files;
        private string? _consoleKey;
        private bool _copying = way == DeleteWay.CopyFirst;
        private string? _at;
        private DeleteEntry? _file;
        private string? _asLongAsACard;
        private DeleteItem? _half;
        private (long Gone, long Files) _halfFiles;
        private long _filesGone;
        private FolderRead? _cardAfter;

        public async Task<DeleteEnd> RunAsync()
        {
            var (stop, reason, other, changed) = (CopyStop.None, string.Empty, string.Empty, false);
            try
            {
                await AsReadAsync().ConfigureAwait(false);
                if (way == DeleteWay.CopyFirst)
                {
                    await CopyAsync().ConfigureAwait(false);
                    if (_failed.Count > 0)
                    {
                        throw new UnreadException();
                    }

                    _copying = false;
                }

                _at = null;
                foreach (var item in plan.Items)
                {
                    ct.ThrowIfCancellationRequested();
                    await DeleteAsync(item).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                stop = CopyStop.Cancelled;
            }
            catch (LoadoutBayException ex)
            {
                other = FilesTexts.OtherAnswers(ex);
                stop = CopyToPcEnd.StopOf(ex);
                stop = stop == CopyStop.None || ex is NameHeldException || (stop == CopyStop.Busy && _place.Kind == PlaceKind.Stick && !_copying) ? CopyStop.Failed : stop;
                reason = ex is NameHeldException ? ex.Message
                    : ex.Status == BayWire.StatusBusy && !ex.WaitsForOpl ? FilesTexts.TwoNamesToDelete
                    : ex is BayReadStoppedException || (ex.Status == BayWire.StatusIo && ex.Message == LoadoutBayClient.ReadFailed(ex.Path).Message) ? FilesTexts.ErrorAtFile(_place)
                    : ex.Status == BayWire.StatusIo && _copying ? FilesTexts.NotToItsEnd
                    : ex.Message;
                _asLongAsACard = _copying && BayAgain.IsDisksError(ex) && _file is { } file && SavesRule.CountsByLength(_place, file.Inner, file.Listed.Size, plan.SaveFolders)
                    ? BayWire.NameText(file.Listed.Name) : null;
            }
            catch (UnreadException)
            {
                stop = CopyStop.Failed;
            }
            catch (DeleteChangedException ex)
            {
                (stop, changed, _at) = (CopyStop.Swapped, true, ex.Item);
            }
            catch (PcCopyException ex)
            {
                (stop, reason) = ex.DiskFull ? (CopyStop.PcFull, ex.Path) : (CopyStop.PcFailed, ex.Message);
            }
            finally
            {
                // The last one first, as the first made the folders they are all in; none any more once their drive is gone.
                var isThere = true;
                foreach (var item in plan.Items.Reverse().Where(item => isThere && _kept.ContainsKey(item) && !_begun.Contains(item)))
                {
                    await Here.ToTheEndAsync(() => isThere = copies.Drop(_kept[item].Target)).ConfigureAwait(false);
                }
            }

            _cardAfter = _place.Slot is not null && (_gone.Count > 0 || _half is not null) && stop != CopyStop.Lost ? await CardAfterAsync().ConfigureAwait(false) : null;
            var staying = _gone.Where(item => item.IsFolder && item.Kept > 0).ToList();
            return new DeleteEnd(plan)
            {
                Stop = stop,
                Reason = reason,
                Other = other,
                Copied = way == DeleteWay.CopyFirst,
                Copying = _copying,
                Gone = [.. _gone.Select(item => item.Name)],
                Half = _half?.Name,
                HalfFiles = _halfFiles,
                At = _at,
                AsLongAsACard = _asLongAsACard,
                Unread = [.. _failed.Select(file => FilesTexts.InSelection(plan.From, file.Inner))],
                Given = [.. _gone.SelectMany(item => item.Files).Where(_given.Contains).Select(file => FilesTexts.InSelection(plan.From, file.Inner))],
                HalfGiven = _half is null ? [] : [.. _half.Files.Where(_given.Contains).Select(file => FilesTexts.InSelection(plan.From, file.Inner))],
                Copies = (_begun.SelectMany(item => item.Files).Count(file => !_given.Contains(file)), _begun.Sum(item => item.Files.Count())),
                Changed = changed,
                Kept = _gone.Where(item => !item.IsFolder).Sum(item => item.Kept),
                Staying = [.. staying.Select(item => item.Name)],
                BaksInStaying = staying.Sum(item => item.Stays(_place)),
                // Not the first one begun: that may be one that went without a copy.
                Folder = _begun.FirstOrDefault(_kept.ContainsKey) is { } first ? _kept[first].Target.Folder : null,
            };
        }

        private async Task<FolderRead?> CardAfterAsync()
        {
            try
            {
                var browse = await Bay.BrowseAsync(_place.PathOf(plan.From.Inner), CancellationToken.None).ConfigureAwait(false);
                await new PlaceWatch(Bay, _place, plan.From.Mark, plan.Listed, CancellationToken.None).SameAsync().ConfigureAwait(false);
                return plan.From with { Browse = browse };
            }
            catch (LoadoutBayException)
            {
                return null;
            }
        }

        public FilesResult Result(DeleteEnd end)
        {
            var kept = plan.Items.Where(_begun.Contains).Where(_kept.ContainsKey).Select(item => _kept[item]).ToList();
            var touched = _gone.Count > 0 || _half is not null;
            return new FilesResult(FilesTexts.Deleted(end))
            {
                ShowOnPc = kept.Count == 0 || !touched ? null : kept.Count == 1 ? kept[0].Target.Path ?? kept[0].Files.FirstOrDefault()?.File ?? kept[0].Target.Folder : kept[0].Target.Folder,

                // Another PS2 couldn't be told from one without a key.
                Restore = touched && kept.Count > 0 && !string.IsNullOrEmpty(_consoleKey)
                    ? new FilesRestore(kept[0].Target.Batch, [.. kept.Select(item => item.Target.Ps2Path(string.Empty))]) { AfterCut = end.Stop != CopyStop.None } : null,
                CardAfter = _cardAfter,
                CouldntCopy = end is { Copying: true, Stop: CopyStop.Failed },
                AgainDelete = _failed.Count == 0 ? null
                    : new DeleteAgain(_place) { Mark = plan.From.Mark, ConsoleKey = plan.Setup?.Info.ConsoleKey, Files = [.. _failed, .. plan.Unread] },
                Select = _gone.Count == 0 ? null : After(),
                ReadAgain = touched || end.Stop is not (CopyStop.None or CopyStop.Cancelled),
            };
        }

        // The item after the last one gone in the folder's listing, else the one before the first.
        private string? After()
        {
            var gone = _gone.Select(item => item.Entry.Listed.Name).ToHashSet(StringComparer.Ordinal);
            var names = plan.From.Browse.Entries.Select(entry => entry.Name).ToList();
            var last = names.FindLastIndex(gone.Contains);
            return names.Skip(last + 1).FirstOrDefault() ?? names.Take(last).LastOrDefault(name => !gone.Contains(name));
        }

        // The PS2 and what is selected must be what the question was about. What is copied is what this connection lists.
        private async Task AsReadAsync()
        {
            progress.Report(new CardNews(CardNewsKind.Busy, Headline, string.Empty) { RailLine = FilesTexts.DeletingRail });
            _consoleKey = (await Bay.GetConsoleInfoAsync(ct).ConfigureAwait(false)).ConsoleKey;
            if (plan.Setup is { Info.ConsoleKey: { Length: > 0 } key } && key != _consoleKey)
            {
                throw new DeleteChangedException(null);
            }

            var from = plan.From;
            foreach (var item in plan.Items)
            {
                if (await Here.DoAsync(() => copies.HeldBy(_consoleKey, from.Mark, [.. DeleteFiles.PathsOf(from, item.Entry.Listed)])).ConfigureAwait(false) is { } held)
                {
                    _at = item.Name;
                    throw new NameHeldException(held);
                }
            }

            BayBrowse browse;
            try
            {
                browse = await Bay.BrowseAsync(_place.PathOf(from.Inner), ct).ConfigureAwait(false);
            }
            catch (LoadoutBayException ex) when (ex.Status is BayWire.StatusNotFound or BayWire.StatusBadOplPartition)
            {
                throw new DeleteChangedException(null);
            }

            var now = new FolderRead(_place, from.Inner, browse, PlaceMark.Of(browse.Stick));

            // Also the .bak that goes for a file kept as one.
            var names = plan.Items.Select(item => item.Entry.Listed.Name)
                .Concat(plan.Items.Where(item => !item.IsFolder && item.Entry.Listed.KeptAsBak).Select(item => item.Entry.Listed.Name + ".bak"));
            if (FolderStale.Find(from, now, names) is not null
                || plan.Items.Any(item => !item.IsFolder && item.Entry.Listed.KeptAsBak && item.MayHaveOlderBak != DeleteFiles.HidesBak(now, item.Entry.Inner)))
            {
                throw new DeleteChangedException(null);
            }

            await Watch.SameAsync().ConfigureAwait(false);
            foreach (var item in plan.Items)
            {
                var listed = browse.Entries.First(entry => entry.Name == item.Entry.Listed.Name);
                if (new DeleteEntry(item.Entry.Inner, listed).Identity != item.Entry.Identity
                    || (way == DeleteWay.CopyFirst && item.IsFolder && !await IsAsListedAsync(item, ct).ConfigureAwait(false)))
                {
                    throw new DeleteChangedException(null);
                }
            }
        }

        private async Task<bool> IsAsListedAsync(DeleteItem item, CancellationToken cancel)
        {
            List<DeleteEntry> now;
            try
            {
                now = await new DeleteWalk(Bay, plan.From, cancel) { Found = TellLook }.InsideAsync(item.Entry.Inner).ConfigureAwait(false);
            }
            catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusNotFound)
            {
                return false;
            }

            return now.Count == item.Inside.Count && now.Select(entry => entry.Identity).ToHashSet().SetEquals(item.Inside.Select(entry => entry.Identity));
        }

        private string Headline => _copying ? FilesTexts.CopyingBeforeDelete : FilesTexts.Deleting(plan);

        // ---- The copy ----

        private async Task CopyAsync()
        {
            var bytes = plan.Items.SelectMany(item => item.Files).Sum(file => (long)file.Listed.Size);
            var meter = new CopyMeter(Headline, time, plan.Way, _files, bytes, progress, clock);
            meter.Begin();
            var (behind, bytesBehind) = (0, 0L);
            PcCopyTarget? first = null;
            foreach (var item in plan.Items)
            {
                ct.ThrowIfCancellationRequested();
                var kept = new List<FileCopy>();
                var target = await Here.DoAsync(() =>
                {
                    // Known to the job as it is made: its folder goes too where the connection is lost meanwhile.
                    var made = copies.Start(PcCopyKind.Deleted, _place, item.Entry.Inner, item.IsFolder, _consoleKey, plan.From.Mark, first);
                    _kept.Add(item, (made, kept));
                    return made;
                }).ConfigureAwait(false);
                first ??= target;
                foreach (var entry in item.IsFolder ? item.Inside : [item.Entry])
                {
                    ct.ThrowIfCancellationRequested();
                    var relative = item.IsFolder ? entry.Inner[(item.Entry.Inner.Length + 1)..] : string.Empty;
                    if (entry.Listed.IsFolder)
                    {
                        await Here.DoAsync(() =>
                        {
                            copies.AddFolder(target, relative);
                            return true;
                        }).ConfigureAwait(false);
                        continue;
                    }

                    (_at, _file) = (FilesTexts.InSelection(plan.From, entry.Inner), entry);
                    var (done, bytesDone) = (behind, bytesBehind);
                    try
                    {
                        if (_failed.Count == 0)
                        {
                            kept.Add(await ReadAsync(() => KeepAsync(target, entry, relative, meter, done, bytesDone)).ConfigureAwait(false));
                        }
                        else if (!plan.Unread.Contains(entry))
                        {
                            // Nothing is deleted any more: the rest is only read, to find every other one that fails.
                            await ReadAsync(async () =>
                            {
                                await Bay.ReadPathToAsync(
                                    _place.PathOf(entry.Inner), entry.Listed.Size, Stream.Null, new Bytes(read => meter.Tell(done, bytesDone + read)), ct, BayWaits.Read(_place))
                                    .ConfigureAwait(false);
                                return true;
                            }).ConfigureAwait(false);
                        }
                    }
                    catch (LoadoutBayException ex) when (BayAgain.IsDisksError(ex) && DeleteFiles.MayGoUnread(plan, entry))
                    {
                        // Of the stick or card the plan is of, not of another put in since.
                        await Watch.SameAsync().ConfigureAwait(false);
                        if (plan.Unread.Contains(entry))
                        {
                            _given.Add(entry);
                        }
                        else
                        {
                            _failed.Add(entry);
                        }
                    }

                    behind++;
                    bytesBehind += entry.Listed.Size;
                    meter.Tell(behind, bytesBehind);
                }
            }

            foreach (var item in plan.Items.Reverse().Where(item => _failed.Count == 0 && !HasCopy(item)))
            {
                // Nothing of it reads: it goes without a copy, and nothing is left of the try.
                var target = _kept[item].Target;
                _kept.Remove(item);
                await Here.ToTheEndAsync(() => copies.Drop(target)).ConfigureAwait(false);
            }

            if (_given.Count + _failed.Count == 0)
            {
                time.Learn(plan.Way, bytesBehind, behind, meter.Elapsed);
            }
        }

        // With a file that can't be read, only what else was copied of the item is its copy.
        private bool HasCopy(DeleteItem item) => _kept[item].Files.Count > 0 || !item.Files.Any(_given.Contains);

        // A file that fails is read once more on a new connection, which mounts its partition afresh; a memory card would be another one's to that.
        private Task<T> ReadAsync<T>(Func<Task<T>> read) => _place.Slot is null ? line.ReadAsync(_ => read()) : read();

        // One file whole on this PC, and read from the stick or card the plan is of.
        private async Task<FileCopy> KeepAsync(PcCopyTarget target, DeleteEntry entry, string relative, CopyMeter meter, int behind, long bytesBehind)
        {
            var size = entry.Listed.Size;
            var file = await Here.DoAsync(() => copies.Add(target, relative, size, entry.Listed.Modified)).ConfigureAwait(false);
            await using var to = Here.Write(file);
            await Bay.ReadPathToAsync(_place.PathOf(entry.Inner), size, to, new Bytes(read => meter.Tell(behind, bytesBehind + read)), ct, BayWaits.Read(_place)).ConfigureAwait(false);
            await meter.AsideAsync(Watch.SameAsync).ConfigureAwait(false);
            return await Here.DoAsync(() => copies.KeepAsync(file)).ConfigureAwait(false);
        }

        // ---- The delete ----

        private async Task DeleteAsync(DeleteItem item)
        {
            _at = item.Name;
            var path = _place.PathOf(item.Entry.Inner);
            Tell(0);
            var copied = _kept.TryGetValue(item, out var kept);
            if (!copied && (way == DeleteWay.CopyFirst ? !item.Files.Any(_given.Contains) : item.Files.Any(plan.MayBeSaves)))
            {
                throw new InvalidOperationException("The item has no copy.");
            }

            if (copied)
            {
                foreach (var copy in kept.Files)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!await Here.DoAsync(() => stillWhole(copy)).ConfigureAwait(false))
                    {
                        throw new PcCopyException(FilesTexts.CopyChangedBeforeDelete(BayWire.NameText(copy.Ps2Path[(copy.Ps2Path.LastIndexOf('/') + 1)..])), copy.File);
                    }
                }
            }

            // After its copies, which may take a while to read; all that is looked at below is looked at after the wait.
            await WhileHeldAsync(held, Bay, ct).ConfigureAwait(false);

            // The stick can come back changed on a PC, its mark the same.
            if (copied && item.IsFolder && _place.Kind == PlaceKind.Stick && !await IsAsListedAsync(item, ct).ConfigureAwait(false))
            {
                throw new DeleteChangedException(item.Name);
            }

            await Watch.SameAsync().ConfigureAwait(false);
            await SameBakAsync(item, path).ConfigureAwait(false);
            await SameCountAsync(item, path).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            var record = records.Open(
                new FilesRecord(
                    0, _consoleKey, FilesChange.Delete, path, null, item.IsFolder ? null : item.Count.Bytes, !item.IsFolder && copied ? kept.Files[0].Sha256 : null, null, null,
                    item.IsFolder ? item.Files.Count() : null, copied ? kept.Target.Batch : null, clock.GetUtcNow(), plan.From.Mark),
                withoutCopy: !copied);
            _begun.Add(item);
            await GoAsync(item, path, record).ConfigureAwait(false);
            _gone.Add(item);
            _filesGone += item.Files.Count();
            _at = null;
        }

        // The older .bak that goes for a file the PS2 keeps as one is the one the question named, or gone with the items before.
        private async Task SameBakAsync(DeleteItem item, string path)
        {
            if (item.IsFolder || !item.Entry.Listed.KeptAsBak || _place.Kind != PlaceKind.Stick || !BayWire.IsPath(path + ".bak"))
            {
                return;
            }

            var gone = _gone.Exists(each => FileNames.Same(_place).Equals(each.Entry.Listed.Name, item.Entry.Listed.Name + ".bak"));
            long? now;
            try
            {
                var found = await Bay.CountTreeAsync(path + ".bak", null, ct).ConfigureAwait(false);
                FilesTexts.ThrowIfMarked(path + ".bak", item.Name + ".bak", found);
                now = Math.Min(found.Bytes, uint.MaxValue);
            }
            catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusNotFound)
            {
                now = null;
            }

            if (now != (gone ? null : item.OlderBak))
            {
                throw new DeleteChangedException(item.Name);
            }
        }

        // Loadout Bay's count right before the delete is what was copied, or what the question told, and asks for no yes nobody gave.
        private async Task SameCountAsync(DeleteItem item, string path)
        {
            BayTreeCount now;
            TellLookOver(item);
            try
            {
                now = await Bay.CountTreeAsync(path, item.IsFolder ? new Steps<BayTreeCount>(count => TellLook(count.Files)) : null, ct).ConfigureAwait(false);
            }
            catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusNotFound)
            {
                throw new DeleteChangedException(item.Name);
            }

            // Marked since the question: that is why, not that it changed.
            FilesTexts.ThrowIfMarked(path, item.Name, now);
            var was = item.Count;
            var copied = way == DeleteWay.CopyFirst;
            var listed = (Files: (long)item.Files.Count(), Folders: (long)item.Inside.Count(entry => entry.Listed.IsFolder), Bytes: item.Files.Sum(file => (long)file.Listed.Size));
            if ((now.Files, now.Folders, now.Bytes) != (copied ? listed : (was.Files, was.Folders, was.Bytes))
                || (copied ? now.LeftOut + now.BigFiles > 0 : (now.LeftOut, now.BigFiles) != (was.LeftOut, was.BigFiles))
                || now.DeleteClass == BayPathClass.Never || (now.DeleteClass == BayPathClass.Confirm && !item.Confirmed))
            {
                throw new DeleteChangedException(item.Name);
            }
        }

        // Asks for the delete. The record closes when all that became of it is known: it is gone, or nothing of it is, or how
        // much, from the stick or card that is still in.
        private async Task GoAsync(DeleteItem item, string path, FilesRecord record)
        {
            BayDeleteProgress? last = null;
            TellLookOver(item);
            try
            {
                await Bay.DeletePathAsync(
                    path, item.Confirmed, BayWaits.Delete(path, item.Inside.Count + 1, item.Files.Where(file => file.Listed.KeptAsBak && file.Listed.Size != uint.MaxValue).Sum(file => (long)file.Listed.Size)),
                    new Steps<BayDeleteProgress>(step =>
                    {
                        last = step;

                        // Until the first is gone, Loadout Bay goes over the folder itself.
                        if (item.IsFolder && step is { FilesGone: 0, FoldersGone: 0, Done: false })
                        {
                            TellLook(step.Files);
                        }
                        else
                        {
                            Tell(step.FilesGone);
                        }
                    }),
                    Math.Max(1L << 32, item.Count.BigFiles > 0 ? item.Count.Bytes : 0), ct).ConfigureAwait(false);
                records.Close(record);
            }
            catch (BayDeleteStoppedException ex)
            {
                Reached(item, record, ex.Reached, known: true);
                throw;
            }
            catch (OperationCanceledException)
            {
                // A Loadout Bay that deletes in one go does so though nobody listens any more.
                Reached(item, record, null, known: false);
                throw;
            }
            catch (LoadoutBayException ex)
            {
                var refused = last is null && (ex is BayGuardException
                    || ex.Status is BayWire.StatusBusy or BayWire.StatusChangeHeld or BayWire.StatusStale or BayWire.StatusNotFound or BayWire.StatusInvalid);
                if (refused)
                {
                    Reached(item, record, new BayDeleteProgress(0, 0, 0, 0, true), known: true, untouched: true);
                }
                else if (last is null or { FilesGone: 0, FoldersGone: 0 })
                {
                    // Stopped before a file: nothing is gone. The file an error met isn't counted, and may be: a look tells.
                    var before = last is not null && ex.Status is BayWire.StatusStale or BayWire.StatusBusy or BayWire.StatusChangeHeld;
                    var there = !before && ex.Status != 0 && await IsThereAsync(item, path).ConfigureAwait(false);
                    Reached(item, record, there ? new BayDeleteProgress(0, 0, 0, 0, true) : last, known: before || there, untouched: there);
                }
                else
                {
                    // A stick or card that went in the middle has a part of it gone, which its next Connect tells.
                    Reached(item, record, last, known: ex.Status != 0 && CopyToPcEnd.StopOf(ex) == CopyStop.None);
                }

                throw;
            }
        }

        // What a delete that didn't end left. known: the PS2 has told, so the next Connect has nothing to find.
        private void Reached(DeleteItem item, FilesRecord record, BayDeleteProgress? reached, bool known, bool untouched = false)
        {
            // A file kept as its .bak isn't told as gone, so with one in the folder nothing gone may still be a change.
            var nothing = untouched || (known && reached is { FilesGone: 0, FoldersGone: 0 } && item.Kept == 0);
            if (known)
            {
                records.Close(record);
            }

            if (nothing)
            {
                _begun.Remove(item);
                return;
            }

            _half = item;
            _halfFiles = reached is null || (!known && reached.FilesGone == 0) ? (0, 0) : (reached.FilesGone, Math.Max(reached.Files, item.Files.Count()));
        }

        // Whether an item whose delete failed is there as it was: by its count, which a file kept as its .bak in it doesn't change.
        private async Task<bool> IsThereAsync(DeleteItem item, string path)
        {
            try
            {
                var (now, was) = (await Bay.CountTreeAsync(path, null, CancellationToken.None).ConfigureAwait(false), item.Count);
                return (now.Files, now.Folders, now.Bytes, now.LeftOut) == (was.Files, was.Folders, was.Bytes, was.LeftOut)
                    && (!item.IsFolder || item.Kept == 0 || await IsAsListedAsync(item, CancellationToken.None).ConfigureAwait(false));
            }
            catch (LoadoutBayException)
            {
                return false;
            }
        }

        private void Tell(long goneOfItem)
        {
            var gone = Math.Min(_filesGone + goneOfItem, _files);
            progress.Report(new CardNews(CardNewsKind.Busy, Headline, FilesTexts.DeletedSoFar(gone, _files, _place))
            {
                Files = (gone, _files),
                RailLine = FilesTexts.DeletingRail,
                Percent = _files > 1 ? 100.0 * gone / _files : null,
            });
        }

        // Before a look at an item: a file's takes no time worth a word.
        private void TellLookOver(DeleteItem item)
        {
            if (item.IsFolder)
            {
                TellLook(0);
            }
        }

        // A look over a folder that has yet to go. With nothing gone the bar runs without a figure, as "0%" for minutes reads as a hang.
        private void TellLook(long found) => progress.Report(new CardNews(CardNewsKind.Busy, Headline, FilesTexts.Text(FilesTexts.LooksOnceMore(found), FilesTexts.WhileItWrites(_place)))
        {
            Files = (_filesGone, _files),
            RailLine = FilesTexts.DeletingRail,
            Percent = _filesGone > 0 ? 100.0 * _filesGone / _files : null,
        });
    }

    private sealed class Steps<T>(Action<T> hear) : IProgress<T>
    {
        public void Report(T value) => hear(value);
    }
}
