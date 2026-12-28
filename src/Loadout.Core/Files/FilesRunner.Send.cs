using System.Security.Cryptography;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>How a copy to the PS2 ended, for <see cref="FilesTexts.SentToPs2"/>.</summary>
internal sealed record SendEnd(CopyToPs2Plan Plan)
{
    public CopyStop Stop { get; init; }

    /// <summary>Why it stopped, in words; for <see cref="CopyStop.PcFull"/> the path on this PC there was no room for.</summary>
    public string Reason { get; init; } = string.Empty;

    /// <summary>The files that were to be sent, without those skipped.</summary>
    public int Files { get; init; }

    /// <summary>How many of them arrived.</summary>
    public int Copied { get; init; }

    /// <summary>The new folders made.</summary>
    public int Folders { get; init; }

    /// <summary>How many of the files that arrived replaced one, which the PS2 keeps as <c>.bak</c>.</summary>
    public int Replaced { get; init; }

    /// <summary>The file it was at when it stopped, by its path from what was added; null for none.</summary>
    public string? Half { get; init; }

    public bool HalfReplaces { get; init; }

    /// <summary>True when that file's commit began and what the PS2 made of it isn't known: it is never said to be as it was.</summary>
    public bool Unsure { get; init; }

    /// <summary>True when the PS2 lists that file after its failed commit as long as the one sent: whichever it is, it is whole.</summary>
    public bool HalfWhole { get; init; }

    /// <summary>For <see cref="CopyStop.Swapped"/>, true when the place is still the same, and what is in it changed.</summary>
    public bool SamePlace { get; init; }

    public IReadOnlyList<CopyFailure> Failures { get; init; } = [];

    /// <summary>The files that weren't copied while the others went on, those of a folder that couldn't be made too.</summary>
    public int NotCopied { get; init; }

    public TimeSpan Took { get; init; }
}

public sealed partial class FilesRunner
{
    /// <summary>Opens a file of this PC to be sent, by its full path as <see cref="PcFile.Extended"/> has it; a test makes it slow or fail.</summary>
    internal Func<string, Stream> OpenSource { get; init; } = path =>
        new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.Asynchronous | FileOptions.SequentialScan);

    /// <summary>Reads a copy on this PC once more (<see cref="PcCopies.StillWhole"/>); a test makes it slow.</summary>
    internal Func<FileCopy, bool> StillWhole { get; init; } = PcCopies.StillWhole;

    /// <summary>
    /// <see cref="CopyToPs2.PlanAsync"/> on a connection of its own, closed when this returns, so that its question is asked
    /// without one. A connection that can't be made is a refusal, too.
    /// </summary>
    public async Task<CopyToPs2Plan> PlanCopyToPs2Async(
        FolderRead into, PcItems items, FilesContext context, IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(into);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(progress);
        CopyToPs2Plan Refused(CardNews news) => new(into, items, [], []) { Refusal = new FilesResult(news) };

        try
        {
            using var bay = await ConnectAsync(progress, cancellationToken).ConfigureAwait(false);
            if (await bay.WhyOplWaitsAsync(into.Place.Root, cancellationToken).ConfigureAwait(false) is { } waits)
            {
                return Refused(FilesTexts.NothingCopiedYet(waits));
            }

            return await CopyToPs2.PlanAsync(bay, into, items, context, copies, time, limits, progress, cancellationToken, FreeBytes, Unfinished(into, context))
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
    /// Why nothing can be copied to <paramref name="into"/> now, as it isn't known which partition OPL uses; null where it can, and where the
    /// PS2 doesn't answer, which the plan tells. Only a partition of the hard disk is asked about.
    /// </summary>
    public async Task<CardNews?> WhyItWaitsAsync(Place into, IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(into);
        ArgumentNullException.ThrowIfNull(progress);
        if (!into.Root.StartsWith("hdd0:", StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            using var bay = await ConnectAsync(progress, cancellationToken).ConfigureAwait(false);
            return await bay.WhyOplWaitsAsync(into.Root, cancellationToken).ConfigureAwait(false) is { } waits ? FilesTexts.NothingCopiedYet(waits) : null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return FilesTexts.StoppedBefore;
        }
        catch (LoadoutBayException)
        {
            return null;
        }
    }

    // The unfinished copies of Loadout's there, by its records; none where they can't be read, which asks.
    private UnfinishedParts Unfinished(FolderRead into, FilesContext context)
    {
        try
        {
            return copies.Unfinished(into.Place, context.Setup?.Info.ConsoleKey, into.Mark);
        }
        catch (PcCopyException)
        {
            return UnfinishedParts.None;
        }
    }

    /// <summary>
    /// Sends what <paramref name="plan"/> says to the PS2. Nothing is changed there unless the connection is to the PS2 the plan
    /// is of, and every folder it goes by lists now as it did then. A file that takes a name of a rename cut short on the stick isn't sent. The new folders are made first; then each file in turn: the
    /// old one, another program's <c>.part</c> that goes as the new one is written, and a save's older <c>.bak</c> that goes with the replace, are copied to this PC whole and read once more, the stick or card is looked at, the folder is listed again before
    /// its first file, the change is recorded, and only then the first byte goes. The USB stick can be taken out, changed on a PC
    /// and put back while Loadout waits, and its mark is the same then: there the file's own name and its <c>.bak</c> are looked
    /// at too, before the record and again before the commit, and one that isn't as the question knew it ends the copy. The record closes on the commit's answer: one whose answer didn't come, or that failed
    /// with the file not as it was, stays for the next Connect.
    /// A file this PC can't read or the PS2 doesn't take is named in the news, and the others go on; a lost connection, a stick
    /// or card taken out, swapped, full or write-protected, a copy on this PC that can't be made or a change that can't be
    /// recorded, a commit that isn't known to have changed nothing, and a Cancel end the copy, the files already sent staying.
    /// Only what the question named goes with its yes (<see cref="Ps2Entry.Confirmed"/>). <paramref name="answer"/> is the answer
    /// to <see cref="CopyToPs2Plan.Question"/>, null for a plan without one. A refused plan gives its refusal.
    /// </summary>
    public async Task<FilesResult> SendAsync(CopyToPs2Plan plan, FileAnswer? answer, IProgress<CardNews> progress, CancellationToken cancellationToken)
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

        var choice = plan.Choice(answer);
        if (plan.Folders.Count == 0 && !plan.Sent(choice).Any())
        {
            return new FilesResult(Said(FilesTexts.NothingToSend(plan)));
        }

        var started = clock.GetTimestamp();
        await Task.Run(copies.Sweep, CancellationToken.None).ConfigureAwait(false);
        FilesResult result;
        IReadOnlyList<CopyFailure> failures = [];
        try
        {
            using var bay = await ConnectAsync(progress, cancellationToken).ConfigureAwait(false);
            var run = new Ps2Run(bay, plan, choice, copies, records, time, OpenSource, StillWhole, progress, clock, cancellationToken);
            if (await run.NotAsReadAsync().ConfigureAwait(false) is { } stale)
            {
                result = new FilesResult(stale) { ReadAgain = true };
            }
            else
            {
                var end = await run.RunAsync().ConfigureAwait(false);
                failures = end.Failures;
                result = run.Result(end) with { CardAfter = plan.Restores && end.Stop != CopyStop.Lost ? await run.CardAfterAsync().ConfigureAwait(false) : null };
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            result = new FilesResult(FilesTexts.StoppedBefore);
        }
        catch (LoadoutBayException ex)
        {
            result = new FilesResult(FilesTexts.NotConnected(ex.Message)) { ReadAgain = true };
        }

        result = result with { News = Said(result.News) };
        LogFailures(failures);
        Log(result.News, clock.GetElapsedTime(started));
        return result;

        CardNews Said(CardNews news) => plan.Restores ? FilesTexts.AsRestore(news) : news;
    }

    // One copy to the PS2 as it runs.
    private sealed class Ps2Run(
        LoadoutBayClient bay, CopyToPs2Plan plan, OnPs2Already choice, PcCopies copies, FilesRecords records, TransferTime time,
        Func<string, Stream> open, Func<FileCopy, bool> stillWhole, IProgress<CardNews> progress, TimeProvider clock, CancellationToken ct)
    {
        private readonly Place _place = plan.Into.Place;
        private readonly PcWork _here = new(bay);
        private readonly List<Ps2Entry> _sends = [.. plan.Sent(choice)];
        private readonly HashSet<Ps2Entry> _oldFirst = new(plan.OldFirst(choice), ReferenceEqualityComparer.Instance);
        private readonly string _headline = FilesTexts.CopyingToPs2(plan);
        private readonly long _started = clock.GetTimestamp();
        private readonly PlaceWatch _watch = new(
            bay, plan.Into.Place, plan.Into.Mark,
            [.. plan.Listed.Select(folder => (folder.Place.PathOf(folder.Inner), folder.Browse.Entries.Count + folder.Browse.LeftOut))], ct, roomKnown: true);

        // What is sent into each folder, by its path in the place, and the folders whose first file came.
        private readonly ILookup<string, Ps2Entry> _into = plan.Sent(choice).ToLookup(file => Above(file.Inner), StringComparer.Ordinal);
        private readonly HashSet<string> _begun = new(StringComparer.Ordinal);

        private readonly CopyMeter _meter = new(
            FilesTexts.CopyingToPs2(plan), time, plan.Way, plan.Sent(choice).Count(), plan.Sent(choice).Sum(file => file.Size), progress, clock);

        // The settings files that really arrived, by path, with their bytes.
        private readonly Dictionary<string, byte[]?> _settings = new(StringComparer.OrdinalIgnoreCase);

        // The folders that couldn't be made, by their paths in the place.
        private readonly List<string> _unmade = [];
        private readonly List<CopyFailure> _failures = [];
        private string? _consoleKey;

        // The first old file's copy, whose batch the others share.
        private PcCopyTarget? _firstKept = plan.KeptFirst;
        private int _behind;
        private long _bytesBehind;
        private int _copied;
        private int _folders;
        private int _replaced;
        private int _notCopied;
        private Ps2Entry? _half;
        private Ps2Entry? _first;
        private bool _unsure;
        private bool _whole;
        private long _toldOld;

        /// <summary>
        /// Why nothing may be sent: another PS2 answers, or a folder doesn't list as the question knew it, all of it, as that is
        /// also all there is to tell another memory card by. Null when all is as it was.
        /// </summary>
        public async Task<CardNews?> NotAsReadAsync()
        {
            var at = plan.Into;
            try
            {
                _consoleKey = (await bay.GetConsoleInfoAsync(ct).ConfigureAwait(false)).ConsoleKey;
                if (plan.Setup is { Info.ConsoleKey: { Length: > 0 } key } setup && key != _consoleKey)
                {
                    return FilesTexts.AnotherPs2(Ps2Texts.AnswersAt(setup.Host, _consoleKey, key));
                }

                foreach (var was in plan.Listed)
                {
                    at = was;
                    ct.ThrowIfCancellationRequested();
                    var browse = await bay.BrowseAsync(_place.PathOf(was.Inner), ct).ConfigureAwait(false);
                    var now = new FolderRead(_place, was.Inner, browse, PlaceMark.Of(browse.Stick));
                    if (!FolderStale.Same(was, now))
                    {
                        return FilesTexts.ChangedSinceRead(_place);
                    }
                }

                if (_place.Slot is not null)
                {
                    await _watch.SameAsync().ConfigureAwait(false);
                }

                return null;
            }
            catch (LoadoutBayException ex) when (ex.Status is BayWire.StatusNotFound or BayWire.StatusBadOplPartition)
            {
                return FilesTexts.ChangedSinceRead(_place);
            }
            catch (LoadoutBayException ex)
            {
                return FilesTexts.NotPlanned(_place, CopyToPcEnd.StopOf(ex), FilesTexts.FolderName(_place, at.Inner), ex.Message);
            }
        }

        public async Task<SendEnd> RunAsync()
        {
            _meter.Begin();
            var (stop, reason, samePlace) = (CopyStop.None, string.Empty, false);
            try
            {
                foreach (var folder in plan.Folders)
                {
                    ct.ThrowIfCancellationRequested();
                    await MakeFolderAsync(folder).ConfigureAwait(false);
                }

                foreach (var file in _sends)
                {
                    ct.ThrowIfCancellationRequested();
                    await SendAsync(file).ConfigureAwait(false);
                    _behind++;
                    _bytesBehind += file.Size;
                    _meter.Tell(_behind, _bytesBehind);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                stop = CopyStop.Cancelled;
            }
            catch (LoadoutBayException ex)
            {
                samePlace = ex is PlaceChangedException;
                stop = StopOf(ex);
                stop = stop == CopyStop.None ? CopyStop.Failed : stop;
                reason = Reason(ex, folder: false);
            }
            catch (PcCopyException ex)
            {
                (stop, reason) = ex.DiskFull ? (CopyStop.PcFull, ex.Path) : (CopyStop.PcFailed, ex.Message);
            }

            if (stop == CopyStop.None && _failures.Count == 0)
            {
                time.Learn(plan.Way, _bytesBehind, _behind, _meter.Elapsed);
            }

            return new SendEnd(plan)
            {
                Stop = stop,
                Reason = reason,
                Files = _sends.Count,
                Copied = _copied,
                Folders = _folders,
                Replaced = _replaced,
                Half = _half is null ? null : FilesTexts.Shown(plan.Items, _half.Source),
                HalfReplaces = _half?.Replaces is not null,
                Unsure = _unsure,
                HalfWhole = _whole,
                SamePlace = samePlace,
                Failures = _failures,
                NotCopied = _notCopied,
                Took = clock.GetElapsedTime(_started),
            };
        }

        // A memory card's folder as this run left it; null for any other place, for one it changed nothing in, and where it can't be read.
        public async Task<FolderRead?> CardAfterAsync()
        {
            if (_place.Slot is null || _copied + _folders == 0)
            {
                return null;
            }

            try
            {
                var browse = await bay.BrowseAsync(_place.PathOf(plan.Into.Inner), CancellationToken.None).ConfigureAwait(false);
                await new PlaceWatch(bay, _place, plan.Into.Mark, [], CancellationToken.None).SameAsync().ConfigureAwait(false);
                return plan.Into with { Browse = browse };
            }
            catch (LoadoutBayException)
            {
                return null;
            }
        }

        public FilesResult Result(SendEnd end) => new(FilesTexts.SentToPs2(end))
        {
            Select = _first is null ? null : BayWire.UnescapeName(_first.Inner[(plan.Into.Inner.Length == 0 ? 0 : plan.Into.Inner.Length + 1)..].Split('/')[0]),
            Sent = end.Stop == CopyStop.None && _failures.Count == 0,
            Full = end.Stop == CopyStop.Ps2Full ? _place : null,
            ReadAgain = _copied + _folders > 0 || _failures.Count > 0 || end.Stop is not (CopyStop.None or CopyStop.Cancelled),
        };

        // What ends the whole copy at a failure of Loadout Bay's; None for one that is a single file's.
        private static CopyStop StopOf(LoadoutBayException failure) => failure.Status switch
        {
            _ when failure is PlaceChangedException => CopyStop.Swapped,
            BayWire.StatusNoSpace => CopyStop.Ps2Full,
            BayWire.StatusReadOnly => CopyStop.Protected,
            _ => CopyToPcEnd.StopOf(failure),
        };

        private string Reason(LoadoutBayException failure, bool folder) =>
            failure is BayReadStoppedException || (failure.Status == BayWire.StatusIo && failure.Message == LoadoutBayClient.ReadFailed(failure.Path).Message)
                ? FilesTexts.ErrorAtFile(_place, folder) : failure.Message;

        private async Task MakeFolderAsync(Ps2Entry folder)
        {
            if (IsInUnmade(folder))
            {
                return;
            }

            try
            {
                await bay.MakeFolderAsync(_place.PathOf(folder.Inner), folder.Confirmed, CancellationToken.None).ConfigureAwait(false);
                _folders++;
                _first ??= folder;
            }
            catch (LoadoutBayException ex) when (StopOf(ex) == CopyStop.None)
            {
                await StillInAsync().ConfigureAwait(false);
                _unmade.Add(folder.Inner);
                Fails(folder, Reason(ex, folder: true), ex.LogText, reads: false, onPc: false);
            }
        }

        private bool IsInUnmade(Ps2Entry entry) => _unmade.Exists(folder => entry.Inner.StartsWith(folder + "/", StringComparison.Ordinal));

        private async Task SendAsync(Ps2Entry file)
        {
            if (IsInUnmade(file))
            {
                _notCopied++;
                return;
            }

            // The plan judged it by the files before it, which may have failed since.
            var path = _place.PathOf(file.Inner);
            if (file.Judged is { } settings
                && (plan.Setup is null || BayWays.Refuses(plan.Setup, new Dictionary<string, byte[]?>(_settings, StringComparer.OrdinalIgnoreCase) { [path] = settings })))
            {
                var why = plan.Setup is { } then ? DeleteFiles.LastWayOf(then) : FilesTexts.LastWay;
                Fails(file, why, why, reads: false, onPc: true);
                _notCopied++;
                return;
            }

            // Its .bak goes with a replace, and its .part with every send.
            if (await HereAsync(() => copies.HeldBy(_consoleKey, plan.Into.Mark, path, path + ".bak", path + ".part")).ConfigureAwait(false) is { } held)
            {
                Fails(file, FilesTexts.HeldByRename(held), FilesTexts.HeldByRename(held), reads: false, onPc: true);
                _notCopied++;
                return;
            }

            _half = file;
            if (await SentAsync(file, path).ConfigureAwait(false))
            {
                _copied++;
                _first ??= file;
                if (file.Judged is not null)
                {
                    _settings[path] = file.Judged;
                }
            }
            else
            {
                _notCopied++;
            }

            _half = null;
        }

        // Sends one file; false when it alone failed, which is told.
        private async Task<bool> SentAsync(Ps2Entry file, string path)
        {
            Stream from;
            string? hash;
            try
            {
                (from, hash) = await OpenAsync(file).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                FailsHere(file, ex);
                return false;
            }

            PcCopyTarget? target = null;
            PcCopyTarget? beside = null;
            PcCopyTarget? older = null;
            FilesRecord? record = null;
            var reads = true;
            var shown = FilesTexts.Shown(plan.Items, file.Source);
            try
            {
                FileCopy? kept = null;
                if (_oldFirst.Contains(file))
                {
                    // Its path has the old one's own name, also where only the case differs (CopyNames).
                    target = await HereAsync(
                        () => copies.Start(PcCopyKind.Replaced, _place, file.Inner, folder: false, _consoleKey, plan.Into.Mark, _firstKept)).ConfigureAwait(false);
                    _firstKept ??= target;
                    await _meter.AsideAsync(async () => kept = await KeepAsync(file.Replaces!, path, shown, target).ConfigureAwait(false)).ConfigureAwait(false);
                }

                FileCopy? keptPart = null;
                if (file.AnothersPart is { } part)
                {
                    beside = await StartBesideAsync(part).ConfigureAwait(false);
                    await _meter.AsideAsync(async () => keptPart = await KeepBesideAsync(part, ".part", beside).ConfigureAwait(false)).ConfigureAwait(false);
                }

                // Where the .bak is the version put back, this PC has it already.
                FileCopy? keptOlder = null;
                if (file.OlderSave is { } bakThere && plan.KeptFirst is null)
                {
                    older = await StartBesideAsync(bakThere).ConfigureAwait(false);
                    await _meter.AsideAsync(async () => keptOlder = await KeepBesideAsync(bakThere, ".bak", older).ConfigureAwait(false)).ConfigureAwait(false);
                }

                reads = false;
                foreach (var (copy, name) in new[] { (kept, shown), (keptPart, shown + ".part"), (keptOlder, shown + ".bak") })
                {
                    if (copy is not null && !await HereAsync(() => stillWhole(copy)).ConfigureAwait(false))
                    {
                        throw new PcCopyException(FilesTexts.CopyHereChanged(name), copy.File);
                    }
                }

                // What an earlier copy that was cut left under the name on a memory card is no version: it never becomes the .bak, the last whole one, but
                // where the card has only the room the question counted.
                var isPart = _place.Slot is not null && _consoleKey is { } key && kept is { Sha256: { } was }
                    && await HereAsync(() => copies.IsProvenPart(path, key, was)).ConfigureAwait(false);
                var cut = false;
                if (isPart && !Updates.BayVersions.IsOlder(bay.Hello, LoadoutBayClient.CutCopyBayVersion))
                {
                    await _meter.AsideAsync(async () => cut = PlaceRoom.LeavesBak(
                        await bay.GetPlaceSpaceAsync(_place.Root, ct).ConfigureAwait(false), file.Size, file.Replaces!.Size, file.OldPart ?? 0)).ConfigureAwait(false);
                }

                await _meter.AsideAsync(() => AsAskedAsync(file, path)).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                if (plan.KeptFirst is { } bak)
                {
                    // The commit takes the .bak from the PS2 too, and the record is of the file alone.
                    copies.MarkUsed(bak);
                }

                if (beside is not null)
                {
                    // The first byte takes it from the PS2, and the record is of the file alone.
                    copies.MarkUsed(beside);
                }

                if (older is not null)
                {
                    // The commit takes it, as it does the version put back.
                    copies.MarkUsed(older);
                }

                record = records.Open(
                    new FilesRecord(
                        0, _consoleKey, file.Replaces is null ? FilesChange.Write : FilesChange.Replace, path, null, file.Replaces?.Size, kept?.Sha256,
                        file.Size, hash, null, kept?.Batch, clock.GetUtcNow(), plan.Into.Mark),
                    withoutCopy: file.Replaces is not null && (file.OldTooBig || choice == OnPs2Already.ReplaceOnly));
                await WriteAsync(file, path, from, record, cut).ConfigureAwait(false);
                _replaced += file.Replaces is null || isPart ? 0 : 1;
                return true;
            }
            catch (BaySourceException ex)
            {
                FailsHere(file, ex.InnerException ?? new PcChangedException());
                return false;
            }
            catch (LoadoutBayException ex) when (!_unsure && (StopOf(ex) == CopyStop.None || (StopOf(ex) == CopyStop.Busy && _place.Kind == PlaceKind.Stick)))
            {
                // Busy, but it still lists the stick: no install, but a file of two names.
                await _meter.AsideAsync(StillInAsync).ConfigureAwait(false);
                Fails(file, ex.Status == BayWire.StatusBusy ? FilesTexts.TwoNames : Reason(ex, folder: false), ex.LogText, reads, onPc: false);
                return false;
            }
            finally
            {
                await from.DisposeAsync().ConfigureAwait(false);
                // The last one first, as the first made the folders they are all in.
                foreach (var made in new[] { older, beside, target }.OfType<PcCopyTarget>().Where(_ => record is null))
                {
                    await HereToTheEndAsync(() => copies.Drop(made)).ConfigureAwait(false);
                }
            }

            // A file in the same folder that goes with this one.
            async Task<PcCopyTarget> StartBesideAsync(BayBrowseEntry goes)
            {
                var made = await HereAsync(
                    () => copies.Start(PcCopyKind.Replaced, _place, Beside(goes), folder: false, _consoleKey, plan.Into.Mark, _firstKept)).ConfigureAwait(false);
                _firstKept ??= made;
                return made;
            }

            Task<FileCopy> KeepBesideAsync(BayBrowseEntry goes, string ending, PcCopyTarget to) => KeepAsync(goes, _place.PathOf(Beside(goes)), shown + ending, to);

            string Beside(BayBrowseEntry goes) => file.Inner[..Below(Above(file.Inner))] + goes.Wire;
        }

        private Task<T> HereAsync<T>(Func<T> work) => _here.DoAsync(work);

        private Task<T> HereAsync<T>(Func<Task<T>> work) => _here.DoAsync(work);

        private Task HereToTheEndAsync(Action work) => _here.ToTheEndAsync(work);

        // Right before a file's record: the names it takes are as the question knew them. The folder is listed again before its
        // first file, but for a big one of the stick, where that takes a minute and each file's own names are looked at anyway.
        private async Task AsAskedAsync(Ps2Entry file, string path)
        {
            await NamesAsAskedAsync(file, path, file.PartIsOurs ? NamesOf(file) : NamesOf(file).Concat(PartOf(file)), before: true).ConfigureAwait(false);
            var folder = Above(file.Inner);
            if (!_begun.Add(folder) || plan.Listed.FirstOrDefault(listed => listed.Inner == folder) is not { } was
                || (_place.Kind == PlaceKind.Stick && was.Browse.Entries.Count + was.Browse.LeftOut > PlaceWatch.SmallFolder))
            {
                await _watch.SameAsync().ConfigureAwait(false);
                return;
            }

            BayBrowse browse;
            try
            {
                browse = await bay.BrowseAsync(_place.PathOf(folder), ct).ConfigureAwait(false);
            }
            catch (LoadoutBayException ex) when (ex.Status is BayWire.StatusNotFound or BayWire.StatusBadOplPartition)
            {
                await _watch.SameAsync().ConfigureAwait(false);
                throw new PlaceChangedException();
            }

            var now = new FolderRead(_place, was.Inner, browse, PlaceMark.Of(browse.Stick));
            if (now.Mark != was.Mark)
            {
                throw PlaceWatch.AnotherStick();
            }

            if (_place.Slot is not null)
            {
                await _watch.SameAsync().ConfigureAwait(false);
            }

            var names = _into[folder].SelectMany(each => NamesOf(each).Concat(PartOf(each))).Select(name => BayWire.UnescapeName(name.Inner[Below(folder)..]));
            if (FolderStale.Find(was, now, names) is not null)
            {
                throw new PlaceChangedException();
            }
        }

        // The same right before the commit, on the stick alone: nobody else can change the hard disk while Loadout Bay serves
        // this connection, and Loadout Bay tells a card taken out, which it then refuses.
        private async Task StillAsAskedAsync(Ps2Entry file, string path)
        {
            if (_place.Kind == PlaceKind.Stick)
            {
                // A file with bytes has its own .part there by now; one of 0 bytes none, and its commit takes any that is.
                await NamesAsAskedAsync(file, path, file.Size > 0 || file.PartIsOurs ? NamesOf(file) : NamesOf(file).Concat(PartOf(file)), before: false).ConfigureAwait(false);
                await _watch.SameAsync().ConfigureAwait(false);
            }
        }

        // The stick can come back changed, with the same mark. PATH_TREE of a file answers with its size, without a listing of
        // its folder: one look at one name, as Loadout Bay takes several of as it writes the file. Before the first byte it also finds what is marked read-only.
        private async Task NamesAsAskedAsync(Ps2Entry file, string path, IEnumerable<(string Inner, long? Size)> names, bool before)
        {
            if (_place.Kind != PlaceKind.Stick)
            {
                return;
            }

            foreach (var (inner, size) in names)
            {
                // Loadout Bay keeps the .bak of a path of 252 bytes or more too, but no request can name it.
                if (!BayWire.IsPath(path + inner[file.Inner.Length..]))
                {
                    continue;
                }

                long? now;
                try
                {
                    var found = await bay.CountTreeAsync(path + inner[file.Inner.Length..], null, ct).ConfigureAwait(false);
                    if (before && inner.Length > file.Inner.Length)
                    {
                        // The older .bak and another program's .part go for the new file: marked, they don't, and Loadout Bay finds that only once all of it is sent.
                        FilesTexts.ThrowIfMarked(path + inner[file.Inner.Length..], BayWire.NameText(BayWire.UnescapeName(inner[(inner.LastIndexOf('/') + 1)..])), found);
                    }

                    now = found is { Files: 1, Folders: 0, LeftOut: 0 } ? Math.Min(found.Bytes, uint.MaxValue) : -1;
                }
                catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusNotFound)
                {
                    now = null;
                }

                if (now != size)
                {
                    await _watch.SameAsync().ConfigureAwait(false);
                    throw new PlaceChangedException();
                }
            }
        }

        // The names a file takes, with the size the question knew, null for none: its own, and where it replaces one its .bak's.
        // A new file leaves a .bak alone.
        private static IEnumerable<(string Inner, long? Size)> NamesOf(Ps2Entry file) => file.Replaces is null
            ? [(file.Inner, null)]
            : [(file.Inner, file.Replaces.Size), (file.Inner + ".bak", file.OlderBak)];

        // Its .part before its first byte, which takes it: another program's as it was copied, or none.
        private static IEnumerable<(string Inner, long? Size)> PartOf(Ps2Entry file) => [(file.Inner + ".part", file.AnothersPart?.Size)];

        // The folder a path in the place is in, and where the names in a folder begin in their paths.
        private static string Above(string inner) => inner[..Math.Max(inner.LastIndexOf('/'), 0)];

        private static int Below(string folder) => folder.Length == 0 ? 0 : folder.Length + 1;

        // Sends the bytes. The record closes when nothing of the file can have changed yet, or on the commit's answer; after a
        // commit that failed only where the PS2 still has the old file, or none.
        private async Task WriteAsync(Ps2Entry file, string path, Stream from, FilesRecord record, bool cut)
        {
            var (committing, ended, arrived) = (false, false, 0L);
            try
            {
                await bay.WritePathFromAsync(
                    path, from, file.Size, file.Replaces?.Size ?? 0, file.Confirmed, new Bytes(sent =>
                    {
                        arrived = sent;
                        _meter.Tell(_behind, _bytesBehind + sent);
                    }),
                    () => committing = true, ct, () => _meter.AsideAsync(() => StillAsAskedAsync(file, path)), cut).ConfigureAwait(false);
                ended = true;
            }
            catch (LoadoutBayException ex) when (committing)
            {
                ended = await IsAsItWasAsync(file, ex).ConfigureAwait(false);
                _unsure = !ended;
                throw;
            }
            catch (LoadoutBayException ex) when (CopyToPcEnd.StopOf(ex) is CopyStop.Lost or CopyStop.Gone)
            {
                // Its .part may stay where the PS2 or the stick went, with or without the chunk under way.
                Left(record, UnfinishedParts.LeftBy(_place, arrived, file.Size));
                throw;
            }
            catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusIo)
            {
                // A stick or card taken out in the middle of a chunk is the driver's error: it is out, with its .part, or has one of its own.
                try
                {
                    await _meter.AsideAsync(StillInAsync).ConfigureAwait(false);
                }
                catch (LoadoutBayException gone) when (CopyToPcEnd.StopOf(gone) is CopyStop.Lost or CopyStop.Gone)
                {
                    Left(record, UnfinishedParts.LeftBy(_place, arrived, file.Size));
                    throw;
                }

                throw;
            }
            finally
            {
                if (!committing || ended)
                {
                    records.Close(record);
                }
            }
        }

        private void Left(FilesRecord record, IReadOnlyList<long> sizes)
        {
            try
            {
                copies.KeepAsLeft(record, sizes);
            }
            catch (PcCopyException)
            {
                // It counts as somebody's then, and is copied before it goes.
            }
        }

        // Whether a commit that failed changed nothing: refused before it began, or the name is listed as it was. The stick has
        // no dates, so there two files of one size can't be told apart; a stick or card that is out or another tells nothing.
        private async Task<bool> IsAsItWasAsync(Ps2Entry file, LoadoutBayException failure)
        {
            if (failure is BayGuardException || failure.Status == BayWire.StatusBusy || CopyToPcEnd.StopOf(failure) is CopyStop.Busy or CopyStop.Waits)
            {
                return true;
            }

            if (CopyToPcEnd.StopOf(failure) != CopyStop.None)
            {
                return false;
            }

            try
            {
                var folder = Above(file.Inner);
                var browse = await bay.BrowseAsync(_place.PathOf(folder), CancellationToken.None).ConfigureAwait(false);
                var name = file.Inner[Below(folder)..];
                var now = browse.Entries.FirstOrDefault(entry => FileNames.Same(_place).Equals(entry.Name, name));
                _whole = now is { IsFolder: false } && now.Size == file.Size;
                return file.Replaces is not { } old ? now is null
                    : now is not null && (now.IsFolder, now.Size, now.Modified) == (old.IsFolder, old.Size, old.Modified) && (now.Modified is not null || now.Size != file.Size);
            }
            catch (LoadoutBayException)
            {
                return false;
            }
        }

        // The file to be sent, open, its first bytes read, so that a file a cloud still has to bring comes before the PS2 is
        // looked at, and its SHA-256 where all of it is at hand: a settings file is the bytes that were judged,
        // and a memory card's file is read whole first, as the next Connect tells a cut one there by its hash.
        private async Task<(Stream From, string? Hash)> OpenAsync(Ps2Entry file)
        {
            if (file.Judged is { } judged)
            {
                return (new MemoryStream(judged, writable: false), Convert.ToHexStringLower(SHA256.HashData(judged)));
            }

            var opening = Task.Run(() => OpenWhole(file), CancellationToken.None);
            try
            {
                return await bay.StayWhileAsync(opening, ct).ConfigureAwait(false);
            }
            catch
            {
                _ = opening.ContinueWith(
                    opened => opened.Result.From.Dispose(), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
                throw;
            }
        }

        private (Stream From, string? Hash) OpenWhole(Ps2Entry file)
        {
            var from = open(PcFile.Extended(file.Source.Path));
            try
            {
                if (from.CanSeek && from.Length != file.Size)
                {
                    throw new PcChangedException();
                }

                from = new UnchangedFile(from);
                if (_place.Slot is null)
                {
                    var first = new byte[(int)Math.Min(BayWire.PathChunkMaxBytes(0), file.Size)];
                    return from.ReadAtLeast(first, first.Length, throwOnEndOfStream: false) == first.Length
                        ? (new BegunFile(first, from), null) : throw new PcChangedException();
                }

                var bytes = new byte[checked((int)file.Size + 1)];
                if (from.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false) != file.Size)
                {
                    throw new PcChangedException();
                }

                from.Dispose();
                return (new MemoryStream(bytes, 0, (int)file.Size, writable: false), Convert.ToHexStringLower(SHA256.HashData(bytes.AsSpan(0, (int)file.Size))));
            }
            catch
            {
                from.Dispose();
                throw;
            }
        }

        // Copies a file that goes to this PC whole.
        private async Task<FileCopy> KeepAsync(BayBrowseEntry old, string path, string shown, PcCopyTarget target)
        {
            var size = old.Size;
            var to = await HereAsync(() => copies.Add(target, string.Empty, size, old.Modified)).ConfigureAwait(false);
            await using var here = _here.Write(to);
            await bay.ReadPathToAsync(path, size, here, new Bytes(read => TellOld(shown, read, size)), ct, BayWaits.Read(_place)).ConfigureAwait(false);
            return await HereAsync(() => copies.KeepAsync(to)).ConfigureAwait(false);
        }

        private void TellOld(string shown, long read, long size)
        {
            var now = clock.GetTimestamp();
            if (clock.GetElapsedTime(_toldOld, now) >= CopyMeter.Between)
            {
                _toldOld = now;
                progress.Report(new CardNews(
                    CardNewsKind.Busy, _headline, FilesTexts.OldFirst(shown, read, size))
                {
                    Files = (_behind, _sends.Count),
                    RailLine = FilesTexts.CopyingRail(_behind, _sends.Count),
                });
            }
        }

        // After a failure that may be one file's alone: a stick or card that came out, another one, a lost connection or an
        // install ends the copy, and is what is told.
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

        private void FailsHere(Ps2Entry file, Exception failure) => Fails(
            file, failure is PcChangedException ? FilesTexts.ChangedHere : FilesTexts.NotRead(failure), failure.Message, reads: false, onPc: true);

        private void Fails(Ps2Entry entry, string reason, string log, bool reads, bool onPc)
        {
            var shown = FilesTexts.Shown(plan.Items, entry.Source);
            _failures.Add(new CopyFailure(shown, reason, reads, onPc, shown + " wasn't copied: " + log));
        }
    }

    // The place is the one the question was about, and what is in it isn't as it was (F8's words, too).
    private sealed class PlaceChangedException() : LoadoutBayException("The files on the PS2 changed since Loadout read them.", BayWire.StatusStale);

    // A file on this PC isn't what it was when the copy came to it.
    private sealed class PcChangedException() : IOException(FilesTexts.ChangedHere);

    // A file's bytes, once and in order.
    private abstract class ReadOnce : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public abstract override int Read(Span<byte> buffer);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public abstract override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default);

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    // A file whose first bytes are at hand already.
    private sealed class BegunFile(byte[] first, Stream rest) : ReadOnce
    {
        private int _given;

        public override int Read(Span<byte> buffer) => _given < first.Length ? Give(buffer) : rest.Read(buffer);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            _given < first.Length ? ValueTask.FromResult(Give(buffer.Span)) : rest.ReadAsync(buffer, cancellationToken);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                rest.Dispose();
            }

            base.Dispose(disposing);
        }

        private int Give(Span<byte> buffer)
        {
            var count = Math.Min(buffer.Length, first.Length - _given);
            first.AsSpan(_given, count).CopyTo(buffer);
            _given += count;
            return count;
        }
    }

    // A file on this PC as it is read: at its end it must not have been written to since it was opened, or what was read may be
    // half the one and half the other.
    private sealed class UnchangedFile(Stream file) : ReadOnce
    {
        private readonly DateTime? _written = Written(file);

        public override int Read(Span<byte> buffer) => Checked(file.Read(buffer));

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            Checked(await file.ReadAsync(buffer, cancellationToken).ConfigureAwait(false));

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                file.Dispose();
            }

            base.Dispose(disposing);
        }

        private static DateTime? Written(Stream file) => file is FileStream { SafeFileHandle: var handle } ? File.GetLastWriteTimeUtc(handle) : null;

        private int Checked(int read) => read > 0 || Written(file) == _written ? read : throw new PcChangedException();
    }
}
