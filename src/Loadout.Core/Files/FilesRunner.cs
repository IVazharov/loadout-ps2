using System.Globalization;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Microsoft.Win32.SafeHandles;

namespace Loadout.Files;

/// <summary>
/// Runs the Files tab's jobs, each on a connection of its own in Loadout Bay's turn, which it holds for exactly that connection
/// and never across a question, and gives the news each ends with; it never throws for what the PS2, the connection, this
/// PC's drive or a Cancel does. One job at a time.
/// </summary>
/// <param name="turn">Loadout Bay's one owner.</param>
/// <param name="connect">Connects to Loadout Bay.</param>
/// <param name="copies">The copies on this PC, whose unfinished ones each job clears away once they are a day old.</param>
/// <param name="records">The notes of the changes under way on the PS2.</param>
/// <param name="time">How long copies take, for the PS2 connected to; each copy that ran well teaches it.</param>
/// <param name="limits">From where on a job asks.</param>
/// <param name="recycle">
/// Sends files on this PC to the Recycle Bin, or deletes them for good where <paramref name="hasRecycleBin"/> says a folder's
/// drive has none; throws when one stays.
/// </param>
/// <param name="hasRecycleBin">Whether Windows keeps what is deleted in a folder in a Recycle Bin.</param>
/// <param name="log">The Logs page, which gets a line for each job's end and for the files it couldn't copy.</param>
/// <param name="clock">What times a copy.</param>
public sealed partial class FilesRunner(
    BayTurn turn, Func<CancellationToken, Task<LoadoutBayClient>> connect, PcCopies copies, FilesRecords records, TransferTime time, FilesLimits limits,
    Action<IReadOnlyList<string>> recycle, Func<string, bool> hasRecycleBin, OperationLog log, TimeProvider clock)
{
    // The most lines one job adds to the log for files it couldn't copy.
    private const int FailuresLogged = 20;

    /// <summary>A folder's free room on this PC (<see cref="CopyToPc.PlanAsync"/>); null for Windows' own figure.</summary>
    internal Func<string, long?>? FreeBytes { get; init; }

    /// <summary>What a delete waits for before its next item, and a rename, a new folder or a change of the hard disk's partitions before it goes: done, but while closing's question stands (<see cref="FilesJobs.Hold"/>).</summary>
    internal Func<Task> Held { get; init; } = () => Task.CompletedTask;

    /// <summary>
    /// A step no Cancel stops is about to begin, with its busy line: true, and closing waits for its end from here on, though the window may not have the line
    /// yet. False while closing's question, which says that nothing is changed, stands: then it doesn't begin.
    /// </summary>
    internal Func<CardNews, bool> Begins { get; init; } = _ => true;

    /// <summary>The address of the PS2 shown, for what a new connection says that reaches another one there.</summary>
    internal string Host { get; init; } = "its address";

    /// <summary>Whose work it is, for whoever waits for Loadout Bay behind it, and for what its own wait says.</summary>
    internal BayUse Use { get; init; } = BayUse.FilesJob;

    /// <summary>False where the page's news of a delete has no Put it back, so that its question doesn't promise one.</summary>
    internal bool PutsBack { get; init; } = true;

    /// <summary>The title of a game by its disc's ID, for a memory card's name; null where it isn't known.</summary>
    public Func<DiscId, string?> TitleOf { get; init; } = _ => null;

    /// <summary>What a copy's bytes go through on their way to its file on this PC; a test makes it a full drive.</summary>
    internal Func<FileStream, Stream> Through { get; init; } = file => file;

    /// <summary>What makes a copy's file on this PC under its unfinished name; a test makes it fail.</summary>
    internal Func<string, FileStream> Create { get; init; } = PcFile.Create;

    /// <summary>What gives a copy's open file another name (<see cref="PcFile.TryRename"/>); a test makes it fail.</summary>
    internal Func<SafeFileHandle, string, bool> Rename { get; init; } = PcFile.TryRename;

    /// <summary>
    /// <see cref="CopyToPc.PlanAsync"/> on a connection of its own, closed when this returns, so that its question is asked
    /// without one. A connection that can't be made is a refusal, too.
    /// </summary>
    public async Task<CopyToPcPlan> PlanCopyToPcAsync(
        FolderRead from, IReadOnlyList<string> names, string toFolder, IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(progress);
        CopyToPcPlan Refused(CardNews news) =>
            new(from, [.. names.Select(BayWire.NameText)], toFolder, []) { Refusal = new FilesResult(news) };

        try
        {
            using var bay = await ConnectAsync(progress, cancellationToken).ConfigureAwait(false);
            return await CopyToPc.PlanAsync(bay, from, names, toFolder, time, limits, hasRecycleBin, progress, cancellationToken, FreeBytes)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Refused(FilesTexts.StoppedBefore);
        }
        catch (LoadoutBayException ex)
        {
            return Refused(FilesTexts.NotConnected(ex.Message));
        }
    }

    /// <summary>
    /// Copies what <paramref name="plan"/> says to this PC, each file under an unfinished name until it is as long as the PS2
    /// lists it and was read from the stick the plan is of; then it gets its name, and its date on the PS2 where that has one.
    /// Nothing on this PC is replaced but the files the question named, as they were then, and those only once the new one is
    /// whole: a name taken since gives the copy a number, and so does an old file that can't go.
    /// A file the PS2 can't read or this PC doesn't take is named in the news, and the others go on; a lost connection, a stick or
    /// card taken out or swapped, this PC's drive full or gone and a Cancel end the copy, the finished files staying.
    /// <paramref name="answer"/> is the answer to <see cref="CopyToPcPlan.Question"/>, null for a plan without one. A refused plan
    /// gives its refusal.
    /// </summary>
    public async Task<FilesResult> CopyToPcAsync(CopyToPcPlan plan, FileAnswer? answer, IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(progress);
        if (plan.Refusal is { } refusal)
        {
            return refusal;
        }

        if (plan.Question is not null && answer is null)
        {
            throw new ArgumentNullException(nameof(answer), "This copy asks first.");
        }

        var started = clock.GetTimestamp();
        await Task.Run(copies.Sweep, CancellationToken.None).ConfigureAwait(false);
        FilesResult result;
        IReadOnlyList<CopyFailure> failures = [];
        try
        {
            using var line = await ConnectAgainAsync(plan.From.Place, progress, cancellationToken).ConfigureAwait(false);
            var run = new PcRun(line, plan, (OnPcAlready)(answer?.Option ?? 0), time, recycle, Through, Create, Rename, log, progress, clock, cancellationToken);
            var end = await run.RunAsync().ConfigureAwait(false);
            failures = end.Failures;
            result = run.Result(end);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            result = new FilesResult(FilesTexts.StoppedBefore);
        }
        catch (LoadoutBayException ex)
        {
            result = new FilesResult(FilesTexts.NotConnected(ex.Message)) { ReadAgain = true };
        }

        LogFailures(failures);
        Log(result.News, clock.GetElapsedTime(started));
        return result;
    }

    /// <summary>Connects as every job here does, and asks nothing: before a question that needs no plan of the PS2 (<see cref="FilesJobs"/>).</summary>
    internal Task LookAsync(IProgress<CardNews> progress, CancellationToken cancellationToken) =>
        LookAsync((_, _) => Task.FromResult(true), progress, cancellationToken);

    /// <summary>The same, reading something on that connection.</summary>
    internal async Task<T> LookAsync<T>(Func<LoadoutBayClient, CancellationToken, Task<T>> read, IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        using var bay = await ConnectAsync(progress, cancellationToken).ConfigureAwait(false);
        return await read(bay, cancellationToken).ConfigureAwait(false);
    }

    // A connection in Loadout Bay's turn, given back as it closes; while it waits, what holds the turn is told.
    private Task<LoadoutBayClient> ConnectAsync(IProgress<CardNews> progress, CancellationToken cancellationToken) =>
        turn.ConnectInTurnAsync(Use, new Waits(progress, Use), connect, cancellationToken);

    // Waits while closing's question stands, the connection kept meanwhile; a Cancel, as closing gives, ends it.
    private static async Task WhileHeldAsync(Func<Task> held, LoadoutBayClient bay, CancellationToken cancellationToken)
    {
        while (held() is { IsCompleted: false } stands)
        {
            await bay.StayWhileAsync(EndsAsync(stands), cancellationToken).ConfigureAwait(false);
        }

        async Task<bool> EndsAsync(Task wait)
        {
            await wait.WaitAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
    }

    // The connection of a copy from a place. On the hard disk an error makes another (BayAgain), which must be to the same PS2: a second one at
    // that address has files of the same names. What the job goes by of OPL's partition the connection has from its page (FilesJobs.ConnectAsync).
    private async Task<BayAgain> ConnectAgainAsync(Place place, IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        var first = await ConnectAsync(progress, cancellationToken).ConfigureAwait(false);
        try
        {
            var ps2 = place.Kind == PlaceKind.Partition
                ? ListedPs2.WithoutOpl(Host, (await first.GetConsoleInfoAsync(cancellationToken).ConfigureAwait(false)).ConsoleKey) : null;
            return new BayAgain(first, async () =>
            {
                var next = await ConnectAsync(progress, cancellationToken).ConfigureAwait(false);
                try
                {
                    await (ps2?.CheckAsync(next, Host, cancellationToken) ?? Task.CompletedTask).ConfigureAwait(false);
                    return next;
                }
                catch
                {
                    next.Dispose();
                    throw;
                }
            });
        }
        catch
        {
            first.Dispose();
            throw;
        }
    }

    private void LogFailures(IReadOnlyList<CopyFailure> failures)
    {
        foreach (var failure in failures.Take(FailuresLogged))
        {
            log.Add(failure.Log);
        }

        if (failures.Count > FailuresLogged)
        {
            log.Add("And " + (failures.Count - FailuresLogged).ToString("N0", CultureInfo.InvariantCulture) + " more that weren't copied.");
        }
    }

    private void Log(CardNews news, TimeSpan took) =>
        log.Add(news.Headline + (news.Detail.Length == 0 ? "." : ". " + news.Detail) + " (" + Math.Round(took.TotalSeconds).ToString(CultureInfo.InvariantCulture) + " s)");

    private sealed class Waits(IProgress<CardNews> progress, BayUse waiting) : IProgress<BayUse?>
    {
        public void Report(BayUse? value)
        {
            if (value is { } holder)
            {
                progress.Report(FilesTexts.Waiting(holder, waiting));
            }
        }
    }

    private sealed class Bytes(Action<long> hear) : IProgress<long>
    {
        public void Report(long value) => hear(value);
    }

    // This PC's drive failed, which ends the copy: its files all go there.
    private sealed class PcStopException(CopyStop stop, Exception failure) : Exception(failure.Message, failure)
    {
        public CopyStop Stop { get; } = stop;
    }

    // One copy to this PC as it runs.
    private sealed class PcRun(
        BayAgain line, CopyToPcPlan plan, OnPcAlready already, TransferTime time, Action<IReadOnlyList<string>> recycle,
        Func<FileStream, Stream> through, Func<string, FileStream> create, Func<SafeFileHandle, string, bool> rename, OperationLog log, IProgress<CardNews> progress, TimeProvider clock, CancellationToken ct)
    {
        private readonly List<string> _copied = [];
        private readonly List<CopyFailure> _failures = [];
        private readonly List<(string From, string To)> _renamed = [];

        // By a folder's place among the entries: where it is on this PC, null for one that couldn't be made, and the names its
        // items have. The folder copied to is -1's.
        private readonly Dictionary<int, string?> _folders = [];
        private readonly Dictionary<int, HashSet<string>> _names = [];

        private readonly List<(string From, string To, bool OldStays)> _beside = [];

        // The folders that are the ones the plan looked at: what is in any other wasn't asked about.
        private readonly HashSet<int> _planned = [-1];

        private readonly CopyMeter _meter = new(
            FilesTexts.CopyingToPc(plan.Names), time, plan.Way, plan.Copied(already).Count(), plan.Copied(already).Sum(entry => entry.Size), progress, clock);

        // Another stick or card reads on without a word, also in the middle of a card's file, so each file is only kept once this
        // has looked.
        private readonly PlaceWatch _watch = new(line.Bay, plan.From.Place, plan.From.Mark, plan.Listed, ct);

        private int _files = plan.Copied(already).Count();
        private int _behind;
        private long _bytesBehind;
        private int _notCopied;
        private string? _half;

        // Whether the unfinished copy went.
        private bool _deleted;

        // Whether the PS2 has something else than was listed, and what one item came to be on this PC.
        private bool _changed;
        private string? _made;

        public async Task<CopyToPcEnd> RunAsync()
        {
            _meter.Begin();
            var (stop, reason, other) = (CopyStop.None, string.Empty, string.Empty);
            try
            {
                await _meter.AsideAsync(SameAsReadAsync).ConfigureAwait(false);
                MakeTop();
                for (var i = 0; i < plan.Entries.Count; i++)
                {
                    var entry = plan.Entries[i];
                    if (entry.IsFolder)
                    {
                        ct.ThrowIfCancellationRequested();
                        MakeFolder(i, entry);
                    }
                    else if (!(Asked(entry) && already == OnPcAlready.Skip))
                    {
                        ct.ThrowIfCancellationRequested();
                        if (entry.There && already == OnPcAlready.Skip)
                        {
                            // Its folder is another now, where nothing is there to skip.
                            _files++;
                            _meter.OneMore(entry.Size);
                        }

                        await CopyAsync(entry).ConfigureAwait(false);
                        _behind++;
                        _bytesBehind += entry.Size;
                        _meter.Tell(_behind, _bytesBehind);
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                stop = CopyStop.Cancelled;
            }
            catch (LoadoutBayException ex) when (CopyToPcEnd.StopOf(ex) != CopyStop.None)
            {
                (stop, reason, other) = (CopyToPcEnd.StopOf(ex), ex.Message, FilesTexts.OtherAnswers(ex));
            }
            catch (PcStopException ex)
            {
                (stop, reason) = (ex.Stop, FilesTexts.PcFailure(ex.InnerException!, plan.ToFolder));
            }

            // A file that failed took the time of asking again, and one a cancel stopped isn't in the bytes.
            if (stop == CopyStop.None && _failures.Count == 0)
            {
                time.Learn(plan.Way, _bytesBehind, _behind, _meter.Elapsed);
            }

            return new CopyToPcEnd(plan)
            {
                Stop = stop,
                Reason = reason,
                Other = other,
                Files = _files,
                Copied = _copied,
                Half = stop != CopyStop.None && _deleted ? _half : null,
                Skipped = plan.Files - _files,
                Failures = _failures,
                NotCopied = _notCopied,
                Renamed = _renamed,
                Beside = _beside,
            };
        }

        public FilesResult Result(CopyToPcEnd end)
        {
            var made = _copied.Count > 0 || _folders.Any(folder => folder.Key >= 0 && folder.Value is not null);
            return new FilesResult(FilesTexts.CopiedToPc(end))
            {
                ShowOnPc = !made ? null : plan.Names.Count == 1 && _made is not null ? _made : plan.ToFolder,
                ReadAgain = _changed || end.Stop is CopyStop.Lost or CopyStop.Gone or CopyStop.Swapped,
            };
        }

        // Whether the question asked about a file: it was there, in the folder it goes to now.
        private bool Asked(PcEntry entry) => entry.There && _planned.Contains(entry.Parent);

        // The stick or card must be the one the plan was made of. The stick has a mark; of a card Loadout Bay tells a swap only
        // while a connection is open, so between the plan's and this one the items' own names, sizes and dates tell.
        private async Task SameAsReadAsync()
        {
            if (plan.From.Place.Kind == PlaceKind.Stick)
            {
                await _watch.SameAsync().ConfigureAwait(false);
            }
            else if (plan.From.Place.Slot is not null)
            {
                var names = plan.Entries.Where(entry => entry.Parent < 0).Select(entry => entry.Name);
                FolderRead now;
                try
                {
                    now = await FilesReader.ReadFolderAsync(line.Bay, plan.From.Place, plan.From.Inner, ct).ConfigureAwait(false);
                }
                catch (LoadoutBayException ex) when (CopyToPcEnd.StopOf(ex) == CopyStop.None)
                {
                    // Each file tells its own error.
                    return;
                }

                if (FolderStale.Find(plan.From, now, names) is not null)
                {
                    throw PlaceWatch.AnotherCard();
                }
            }
        }

        private void MakeTop()
        {
            try
            {
                Directory.CreateDirectory(plan.ToFolder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new PcStopException(CopyStop.PcFailed, ex);
            }

            Uses(-1, plan.ToFolder);
        }

        // A folder the copy puts files in: what an unfinished copy left there long ago goes.
        private void Uses(int index, string folder)
        {
            _folders[index] = folder;
            _names[index] = new HashSet<string>(
                plan.Entries.Where(entry => entry.Parent == index).Select(entry => entry.PcName), StringComparer.OrdinalIgnoreCase);
            PcCopies.SweepOnly(folder, clock.GetUtcNow());
        }

        private void MakeFolder(int index, PcEntry entry)
        {
            if (_folders[entry.Parent] is not { } above)
            {
                _folders[index] = null;
                return;
            }

            try
            {
                var name = entry.PcName;
                while (!PcFile.TryMakeFolder(Path.Combine(above, name)) && !Directory.Exists(Path.Combine(above, name)))
                {
                    // A file got the name since.
                    name = PcCopies.WindowsName(entry.Name, _names[entry.Parent]);
                }

                Uses(index, Path.Combine(above, name));
                if (_planned.Contains(entry.Parent) && name == entry.PcName)
                {
                    _planned.Add(index);
                }

                Made(entry, name, _folders[index]!, asked: false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Fails(entry, ex);
                _folders[index] = null;
            }
        }

        private async Task CopyAsync(PcEntry entry)
        {
            if (_folders[entry.Parent] is not { } folder)
            {
                _notCopied++;
                return;
            }

            FileStream file;
            var unfinished = Guid.NewGuid().ToString("N") + BackupFiles.Partial;
            try
            {
                file = create(Path.Combine(folder, unfinished));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _notCopied++;
                Fails(entry, ex);
                return;
            }

            var kept = false;
            (_half, _deleted) = (entry.Shown, false);
            try
            {
                await ReadAsync(entry, file).ConfigureAwait(false);
                await _meter.AsideAsync(_watch.SameAsync).ConfigureAwait(false);
                kept = Keep(entry, file, folder);
                _notCopied += kept ? 0 : 1;
            }
            catch (LoadoutBayException ex) when (CopyToPcEnd.StopOf(ex) == CopyStop.None)
            {
                var device = false;
                await _meter.AsideAsync(async () =>
                {
                    await StillInAsync().ConfigureAwait(false);
                    device = await IsDevicesErrorAsync(entry, ex).ConfigureAwait(false);
                }).ConfigureAwait(false);
                _notCopied++;
                Fails(entry, ex, device);
            }
            finally
            {
                if (!kept)
                {
                    _deleted = PcFile.TryDelete(file.SafeFileHandle);
                }

                Close(file);
            }

            _half = null;
        }

        // On the hard disk a file that fails is read once more on a new connection; a stick or card would be another one's to a new one.
        private Task ReadAsync(PcEntry entry, FileStream file) => plan.From.Place.Kind != PlaceKind.Partition ? OnceAsync(line.Bay, entry, file)
            : line.ReadAsync(async bay =>
            {
                await OnceAsync(bay, entry, file).ConfigureAwait(false);
                return true;
            });

        private async Task OnceAsync(LoadoutBayClient bay, PcEntry entry, FileStream file)
        {
            try
            {
                file.SetLength(0);
                await bay.ReadPathToAsync(entry.Ps2Path, entry.Size, through(file), new Bytes(read => _meter.Tell(_behind, _bytesBehind + read)), ct, BayWaits.Read(plan.From.Place))
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Of the file's own writes: the connection's failures are the client's.
                throw new PcStopException(PcFile.DriveFull(ex) ? CopyStop.PcFull : CopyStop.PcFailed, ex);
            }
        }

        private static void Date(FileStream file, DateTime modified)
        {
            try
            {
                File.SetLastWriteTimeUtc(file.SafeFileHandle, modified);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // Whole without it.
            }
        }

        // Gives a file that is whole its date and its name; false when it can't have it, which is told.
        private bool Keep(PcEntry entry, FileStream file, string folder)
        {
            if (entry.Modified is { } modified)
            {
                Date(file, modified);
            }

            // The old file as the question knew it, or none: one that came or was changed since is nobody's to replace.
            var old = Path.Combine(folder, entry.PcName);
            var replaces = already == OnPcAlready.Replace && Asked(entry) && entry.Old is { } asked && PcOld.At(old) == asked;
            string name;
            try
            {
                // In place of an old file the new one has a number first, a name no sweep takes: whatever ends the copy from
                // here on, one of the two is there whole.
                name = Named(entry, file, folder, replaces ? PcCopies.WindowsName(entry.Name, _names[entry.Parent]) : entry.PcName);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Fails(entry, ex);
                return false;
            }

            if (replaces)
            {
                Recycle(old);
                name = Takes(file, old) ? entry.PcName : name;
            }

            var path = Path.Combine(folder, name);
            _copied.Add(entry.Shown);
            if (replaces && name != entry.PcName)
            {
                var stays = File.Exists(old);
                _beside.Add((entry.Shown, name, stays));
                _made ??= path;
                log.Add(entry.Shown + " is " + path + ": " + old + (stays ? " couldn't be replaced." : " went, and its name couldn't be given."));
            }
            else
            {
                Made(entry, name, path, asked: Asked(entry) && already == OnPcAlready.KeepBoth);
            }

            return true;
        }

        // Gives the file the name, or its first free number. Windows gives no name something has, so an old file that is kept
        // stays, as does what came since the question.
        private string Named(PcEntry entry, FileStream file, string folder, string name)
        {
            while (!rename(file.SafeFileHandle, Path.Combine(folder, name)))
            {
                name = PcCopies.WindowsName(entry.Name, _names[entry.Parent]);
            }

            return name;
        }

        // Gives the file the name of the old one it replaces; false, and it keeps its number, where that one stays, goes only as
        // another program closes it, or its drive went with it.
        private bool Takes(FileStream file, string old)
        {
            try
            {
                return rename(file.SafeFileHandle, old);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.Add(old + " couldn't be given to its new copy: " + ex.Message);
                return false;
            }
        }

        // Whether the old file went is seen by its name after it, so no failure of the shell's ends the copy, and Windows' own
        // "cancelled" is no Cancel of the copy's.
        private void Recycle(string file)
        {
            try
            {
                recycle([file]);
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException))
            {
                log.Add(file + " couldn't be deleted: " + ex.Message);
            }
        }

        // What an item is on this PC; a name that is another here is told, but for the number "Keep both" gave.
        private void Made(PcEntry entry, string name, string path, bool asked)
        {
            _made ??= path;
            var ps2 = BayWire.NameText(entry.Name);
            if (!name.Equals(ps2, StringComparison.Ordinal) && !(asked && entry.PcName.Equals(ps2, StringComparison.Ordinal)))
            {
                _renamed.Add((entry.Shown, name));
            }
        }

        // One item's failure on the PS2's side; the others go on.
        private void Fails(PcEntry entry, LoadoutBayException ex, bool device)
        {
            _changed |= !device;
            var read = IsReads(ex);
            var reason = device ? FilesTexts.ErrorAtFile(plan.From.Place) : read ? FilesTexts.Changed(entry.Name) : ex.Message;
            _failures.Add(new CopyFailure(
                entry.Shown, reason, Reads: read, OnPc: false,
                entry.Shown + " wasn't copied: " + ex.LogText));
        }

        // Whether a file didn't read. On the hard disk PFS has two more answers for a damaged one, by the one rule (BayAgain.IsDisksError).
        private bool IsReads(LoadoutBayException ex) =>
            ex.Status == BayWire.StatusIo || (plan.From.Place.Kind == PlaceKind.Partition && BayAgain.IsDisksError(ex));

        // Whether a failure is the device's, and not of a file that changed. One that gives nothing at a bad spot looks like one
        // that got shorter: its folder, listed again, tells. A folder that doesn't list has the device's error too.
        private async Task<bool> IsDevicesErrorAsync(PcEntry entry, LoadoutBayException ex)
        {
            if (ex is BayReadStoppedException || ex.Status != BayWire.StatusIo || ex.Message == LoadoutBayClient.ReadFailed(ex.Path).Message)
            {
                return ex is BayReadStoppedException || IsReads(ex);
            }

            try
            {
                var folder = entry.Parent < 0 ? plan.From.Place.PathOf(plan.From.Inner) : plan.Entries[entry.Parent].Ps2Path;
                var now = await line.Bay.BrowseAsync(folder, ct).ConfigureAwait(false);
                return now.Entries.Any(each => each.Name == entry.Name && !each.IsFolder && each.Size == entry.Size);
            }
            catch (LoadoutBayException failure) when (CopyToPcEnd.StopOf(failure) == CopyStop.None)
            {
                return IsReads(failure);
            }
        }

        // One item's failure on this PC; the others go on, but where the drive is full or the folder copied to is gone.
        private void Fails(PcEntry entry, Exception ex)
        {
            EndsIfDriveFailed(ex);
            _failures.Add(new CopyFailure(
                entry.Shown, FilesTexts.PcFailure(ex, plan.ToFolder), Reads: false, OnPc: true, entry.Shown + " wasn't copied: " + ex.Message));
        }

        private void EndsIfDriveFailed(Exception ex)
        {
            if (PcFile.DriveFull(ex) || PcFile.DriveGone(ex) || !Directory.Exists(plan.ToFolder))
            {
                throw new PcStopException(PcFile.DriveFull(ex) ? CopyStop.PcFull : CopyStop.PcFailed, ex);
            }
        }

        // After a file that couldn't be read: a stick or card that came out, or another one, ends the copy, and is what is told.
        private async Task StillInAsync()
        {
            try
            {
                await _watch.SameAsync().ConfigureAwait(false);
            }
            catch (LoadoutBayException ex) when (CopyToPcEnd.StopOf(ex) == CopyStop.None)
            {
                // It is in, and has an error of its own.
            }
        }

        private static void Close(FileStream file)
        {
            try
            {
                file.Dispose();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The drive is gone; nothing was left to write.
            }
        }
    }
}
