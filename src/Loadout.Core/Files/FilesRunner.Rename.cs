using System.Security.Cryptography;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>How a rename or a new folder that failed ended, for <see cref="FilesTexts.NotRenamed"/>.</summary>
internal sealed record NameEnd(NamePlan Plan, string Name, CopyStop Stop, string Reason)
{
    /// <summary>True when what became of it isn't known: it is never said to be as it was.</summary>
    public bool Unsure { get; init; }

    /// <summary>True when the PS2 lists both names after a rename that failed.</summary>
    public bool Both { get; init; }
}

public sealed partial class FilesRunner
{
    /// <summary>
    /// Gives the item of <paramref name="plan"/> the name typed, on a connection of its own. Nothing is changed unless it is to
    /// the PS2 the plan is of, the folder still has the item as the question knew it, it is no name of a rename cut short on the stick, and nothing there has the
    /// new name in any case. Loadout Bay judges the new name first: a reason to ask that the question didn't tell gives that question
    /// (<see cref="FilesResult.Again"/>), and nothing is renamed. A settings file is judged by its bytes under the new name, so
    /// that the last way to start Loadout Bay stays, and a folder's longer name must leave every path in it one Loadout Bay
    /// lists. A memory card's file is read whole first, which the news follow: only its SHA-256 tells the copy there from a part of
    /// one. The change is recorded with both names, and the record closes on the answer: one that didn't come, or that failed with the names not as they were, stays for the next Connect. Once asked for,
    /// a rename isn't stopped by a Cancel. It is asked for only while closing's question doesn't stand, and what is looked at before it is looked at again after that.
    /// </summary>
    public Task<FilesResult> RenameAsync(NamePlan plan, FileAnswer answer, IProgress<CardNews> progress, CancellationToken cancellationToken) =>
        NameAsync(plan, answer, rename: true, progress, cancellationToken);

    /// <summary>
    /// Makes the folder typed in the folder of <paramref name="plan"/>, by the same rules as <see cref="RenameAsync"/>. It is one
    /// step, with no record. A folder that got the name meanwhile isn't said to be made.
    /// </summary>
    public Task<FilesResult> MakeFolderAsync(NamePlan plan, FileAnswer answer, IProgress<CardNews> progress, CancellationToken cancellationToken) =>
        NameAsync(plan, answer, rename: false, progress, cancellationToken);

    private async Task<FilesResult> NameAsync(NamePlan plan, FileAnswer answer, bool rename, IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(progress);
        if (plan.Refusal is { } refusal)
        {
            return refusal;
        }

        if (plan.Off is not null || plan.Question?.Text is not { } text || rename != (plan.Item is not null))
        {
            throw new InvalidOperationException("This question isn't asked.");
        }

        if (!text.Check(answer.Text).Ok)
        {
            throw new ArgumentException("The question doesn't take this name.", nameof(answer));
        }

        var started = clock.GetTimestamp();
        FilesResult result;
        try
        {
            using var bay = await ConnectAsync(progress, cancellationToken).ConfigureAwait(false);
            result = await new NameRun(bay, plan, answer.Text, copies, records, Held, Begins, progress, clock, cancellationToken).RunAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            result = new FilesResult(FilesTexts.NameStopped(plan));
        }
        catch (LoadoutBayException ex)
        {
            result = new FilesResult(FilesTexts.NotNamed(plan, CardNewsKind.Error, ex.Message)) { ReadAgain = true };
        }

        if (result.Again is null)
        {
            Log(result.News, clock.GetElapsedTime(started));
        }

        return result;
    }

    // One rename or new folder as it runs.
    private sealed class NameRun(
        LoadoutBayClient bay, NamePlan plan, string name, PcCopies copies, FilesRecords records, Func<Task> held, Func<CardNews, bool> begins, IProgress<CardNews> progress,
        TimeProvider clock, CancellationToken ct)
    {
        private readonly FolderRead _in = plan.In;
        private readonly Place _place = plan.In.Place;
        private readonly FilesContext _context = plan.Context!;
        private readonly string _to = RenameFiles.PathOf(plan.In, name);
        private readonly IReadOnlyList<string> _told = plan.Told(name);
        private readonly PlaceWatch _watch = new(
            bay, plan.In.Place, plan.In.Mark, [(plan.In.Place.PathOf(plan.In.Inner), plan.In.Browse.Entries.Count + plan.In.Browse.LeftOut)], ct);

        private string? _consoleKey;

        // The page's read of the setup, with the ways to start Loadout Bay as they are now.
        private SetupSnapshot _setup = plan.Context!.Setup;

        // Of a memory card's file, its SHA-256.
        private string? _sha256;

        // Whether the change goes with the question's yes: on a memory card, and for the reasons it told.
        private bool Confirmed => _place.Slot is not null || _told.Count > 0;

        public async Task<FilesResult> RunAsync()
        {
            // Nothing gets a name while closing's question stands, as it says so. That may be for hours: all that is looked at is looked at after it, and
            // once more where it came up meanwhile. Only the change itself is no step of Cancel's.
            var line = FilesTexts.Naming(plan, name);
            progress.Report(line with { NoStop = null });
            do
            {
                await WhileHeldAsync(held, bay, ct).ConfigureAwait(false);
                if (await NotAsAskedAsync().ConfigureAwait(false) is { } not)
                {
                    return not;
                }

                // Loadout Bay tells of another card for as long as this connection lasts, so the file read once is still that one.
                if (plan.Item is { } file && _place.Slot is not null && _sha256 is null)
                {
                    try
                    {
                        _sha256 = await HashAsync(file).ConfigureAwait(false);
                    }
                    catch (LoadoutBayException ex)
                    {
                        return Failed(StopOf(ex), ex is BayReadStoppedException || ex.Status == BayWire.StatusIo ? FilesTexts.NotToItsEnd : ex.Message);
                    }
                }

                ct.ThrowIfCancellationRequested();
            }
            while (!begins(line));

            progress.Report(line);
            return plan.Item is { } item ? await RenameAsync(item).ConfigureAwait(false) : await MakeAsync().ConfigureAwait(false);
        }

        private async Task<FilesResult?> NotAsAskedAsync()
        {
            try
            {
                return await NotNowAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is PcCopyException or WayNotSeenException)
            {
                return new FilesResult(FilesTexts.NotNamed(plan, CardNewsKind.Error, ex.Message));
            }
            catch (LoadoutBayException ex)
            {
                return new FilesResult(FilesTexts.NotNamed(
                    plan, FilesTexts.NotPlanned(_place, CopyToPcEnd.StopOf(ex), FilesTexts.FolderName(_place, _in.Inner), ex.Message))) { ReadAgain = true };
            }
        }

        private async Task<string> HashAsync(BayBrowseEntry file)
        {
            using var sha = SHA256.Create();
            await using var to = new CryptoStream(Stream.Null, sha, CryptoStreamMode.Write);
            var told = clock.GetTimestamp();
            var reads = new Bytes(read =>
            {
                if (clock.GetElapsedTime(told) >= CopyMeter.Between)
                {
                    told = clock.GetTimestamp();
                    progress.Report(FilesTexts.Naming(plan, name, read, file.Size));
                }
            });
            await bay.ReadPathToAsync(RenameFiles.PathOf(_in, file.Wire), file.Size, to, reads, ct).ConfigureAwait(false);
            await to.FlushFinalBlockAsync(ct).ConfigureAwait(false);
            await _watch.SameAsync().ConfigureAwait(false);
            return Convert.ToHexStringLower(sha.Hash!);
        }

        // Why nothing is changed: it isn't as the question knew it, or Loadout Bay, or the way to start it, doesn't let it. Null for nothing.
        private async Task<FilesResult?> NotNowAsync()
        {
            _consoleKey = (await bay.GetConsoleInfoAsync(ct).ConfigureAwait(false)).ConsoleKey;
            if (_context.Setup.Info.ConsoleKey is { Length: > 0 } key && key != _consoleKey)
            {
                return new FilesResult(FilesTexts.NotNamed(plan, FilesTexts.AnotherPs2(Ps2Texts.AnswersAt(_context.Setup.Host, _consoleKey, key)))) { ReadAgain = true };
            }

            if (plan.Item is { } named
                && await new PcWork(bay).DoAsync(() => copies.HeldBy(_consoleKey, _in.Mark, RenameFiles.PathOf(_in, named.Wire), _to)).ConfigureAwait(false) is { } held)
            {
                return Refused(FilesTexts.HeldByRename(held)) with { ReadAgain = true };
            }

            BayBrowse browse;
            try
            {
                browse = await bay.BrowseAsync(_place.PathOf(_in.Inner), ct).ConfigureAwait(false);
            }
            catch (LoadoutBayException ex) when (ex.Status is BayWire.StatusNotFound or BayWire.StatusBadOplPartition)
            {
                return Changed();
            }

            var now = _in with { Browse = browse, Mark = PlaceMark.Of(browse.Stick) };
            if (FolderStale.Find(_in, now, plan.Item is null ? [] : [plan.Item.Name]) is not null || RenameFiles.Taken(now, plan.Item, name) is not null)
            {
                return Changed();
            }

            if (_place.Slot is not null)
            {
                await _watch.SameAsync().ConfigureAwait(false);
                if (!RenameFiles.KnowsTop(_in, _context)
                    && RenameFiles.Owned(_in, _context, await bay.BrowseAsync(_place.PathOf(_in.Inner.Split('/')[0]), ct).ConfigureAwait(false)) is { } owned)
                {
                    return Refused(owned);
                }
            }

            // By this listing, not the question's: a launcher may start it since.
            var item = plan.Item is null ? null : browse.Entries.First(entry => entry.Name == plan.Item.Name);
            if (item?.Verdict.Class == BayPathClass.Never)
            {
                return Refused(FilesTexts.NeverRenamed(BayWire.NameText(item.Name), item.Verdict.Reason));
            }

            if (item is not null && RenameFiles.AsksBy(_place, item.Verdict) is { } asks && !_told.Contains(asks))
            {
                return Refused(asks) with { Again = RenameFiles.Again(plan, name, now, item) };
            }

            // The question judged it by the page's read, before this connection.
            if (item is not null)
            {
                var from = RenameFiles.PathOf(_in, item.Wire);
                _setup = await BayFilesNow.AskAsync(bay, _setup, [from, _to], ct).ConfigureAwait(false);
                if (BayWays.Removing(_setup, [from]).Refused)
                {
                    return new FilesResult(FilesTexts.KeepsItsName(BayWire.NameText(item.Name), DeleteFiles.WhyLastWay(_setup, from)));
                }
            }

            var verdict = (await bay.ClassifyPathsAsync(_place.PathOf(_in.Inner), [(name, plan.Item?.IsFolder ?? true)], ct).ConfigureAwait(false))[0];
            return verdict.Class == BayPathClass.Never ? Refused(verdict.Reason)
                : RenameFiles.AsksBy(_place, verdict) is { } reason && !_told.Contains(reason) ? Again(reason)
                : item is null ? null
                : await InsideAsync(item, now).ConfigureAwait(false) ?? await SettingsAsync(item).ConfigureAwait(false);
        }

        // For a folder, what is in it: a reason to ask that its listing doesn't look for, and that Loadout Bay's own no hides
        // behind the name's; and the paths a longer name makes too long, which takes a listing of each folder in it.
        private async Task<FilesResult?> InsideAsync(BayBrowseEntry item, FolderRead now)
        {
            if (!item.IsFolder)
            {
                return null;
            }

            var inner = _in.Inner.Length == 0 ? item.Wire : _in.Inner + "/" + item.Wire;
            var count = await bay.CountTreeAsync(_place.PathOf(inner), null, ct).ConfigureAwait(false);
            if (count.DeleteClass == BayPathClass.Confirm && count.Reason != FilesTexts.OutsideApps && !_told.Contains(count.Reason))
            {
                return Again(count.Reason);
            }

            if (name.Length <= item.Wire.Length)
            {
                return null;
            }

            var inside = await new DeleteWalk(bay, now, ct).InsideAsync(inner).ConfigureAwait(false);
            var tooLong = inside.Count(entry => !BayWire.IsPath(_to + entry.Inner[inner.Length..]));
            return tooLong > 0 ? Refused(FilesTexts.PathsInItTooLong(tooLong)) : null;
        }

        // The settings files the PS2's start-up is read from that the item, or what is in it, becomes: judged by their bytes, so
        // that none takes the last way to start Loadout Bay.
        private async Task<FilesResult?> SettingsAsync(BayBrowseEntry item)
        {
            var from = RenameFiles.PathOf(_in, item.Wire);
            var after = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in _setup.Files.Keys.Where(path =>
                item.IsFolder ? path.StartsWith(_to + "/", StringComparison.OrdinalIgnoreCase) : path.Equals(_to, StringComparison.OrdinalIgnoreCase)))
            {
                var was = from + path[_to.Length..];
                try
                {
                    if ((await bay.CountTreeAsync(was, null, ct).ConfigureAwait(false)).Bytes > CopyToPs2.SettingsMax)
                    {
                        return Refused(FilesTexts.TooBigForSettings);
                    }

                    after[path] = await bay.ReadPathAsync(was, ct).ConfigureAwait(false);
                }
                catch (LoadoutBayException ex) when (item.IsFolder && ex.Status == BayWire.StatusNotFound)
                {
                    // The folder has none of that name.
                }
            }

            if (after.Count == 0)
            {
                return null;
            }

            // The settings files that go with their old names; not one that is the same path in another case.
            foreach (var path in _setup.Files.Keys.Where(path => MenuTargets.IsAtOrUnder(path, from, anyCase: false)))
            {
                after.TryAdd(path, null);
            }

            return BayWays.Refuses(_setup, after) ? new FilesResult(FilesTexts.KeepsItsName(BayWire.NameText(item.Name), DeleteFiles.WhyLastWay(_setup, from))) : null;
        }

        private FilesResult Changed() => new(FilesTexts.NotNamed(plan, FilesTexts.ChangedSinceRead(_place))) { ReadAgain = true };

        private FilesResult Refused(string reason) => new(FilesTexts.NotNamed(plan, CardNewsKind.Warn, reason));

        private FilesResult Again(string reason) => Refused(reason) with { Again = RenameFiles.Again(plan, name, reason) };

        // Loadout Bay's own no to the change: the first yes it asks for is asked for, once.
        private FilesResult Guarded(BayGuardException no) =>
            no.Class == BayPathClass.Confirm && !Confirmed ? Again(no.Reason) : Refused(no.Reason.Length > 0 ? no.Reason : no.Message);

        private FilesResult Failed(CopyStop stop, string reason, bool unsure = false, bool both = false) =>
            new(FilesTexts.NotRenamed(new NameEnd(plan, name, stop, reason) { Unsure = unsure, Both = both })) { ReadAgain = true, Full = stop == CopyStop.Ps2Full ? _place : null };

        private FilesResult Done() => new(FilesTexts.Renamed(plan, name)) { Select = name, ReadAgain = true };

        private async Task<FilesResult> MakeAsync()
        {
            try
            {
                await bay.MakeFolderAsync(_to, Confirmed, CancellationToken.None).ConfigureAwait(false);
                return Done();
            }
            catch (BayGuardException ex)
            {
                return Guarded(ex);
            }
            catch (LoadoutBayException ex)
            {
                return ex.Status == BayWire.StatusExists ? Changed() : Failed(StopOf(ex), ex.Message, unsure: StopOf(ex) == CopyStop.Lost);
            }
        }

        private async Task<FilesResult> RenameAsync(BayBrowseEntry item)
        {
            var from = RenameFiles.PathOf(_in, item.Wire);
            FilesRecord record;
            try
            {
                long? size = item.IsFolder ? null : item.Size;
                if (_sha256 is not null && copies.IsPart(from, _consoleKey, _sha256))
                {
                    // A part of a file is one under its new name too, though this record has its hash.
                    copies.KeepAsPart(_to, _consoleKey!, _sha256);
                }

                record = records.Open(new FilesRecord(0, _consoleKey, FilesChange.Rename, from, _to, size, _sha256, size, _sha256, null, null, clock.GetUtcNow(), _in.Mark));
            }
            catch (PcCopyException ex)
            {
                return new FilesResult(FilesTexts.NotNamed(plan, CardNewsKind.Error, ex.Message));
            }

            var (result, known) = await AskedForAsync(item, from).ConfigureAwait(false);
            if (known)
            {
                records.Close(record);
            }

            return result;
        }

        // Asks for the rename; Known when what became of it is, so that the next Connect has nothing to find.
        private async Task<(FilesResult Result, bool Known)> AskedForAsync(BayBrowseEntry item, string from)
        {
            try
            {
                await bay.RenamePathAsync(
                    from, _to, Confirmed, item.IsFolder ? BayWaits.RenameFolder : BayWaits.Rename(from, item.Size), CancellationToken.None).ConfigureAwait(false);
                return (Done(), true);
            }
            catch (BayGuardException ex)
            {
                return (Guarded(ex), true);
            }
            catch (LoadoutBayException ex)
            {
                var stop = StopOf(ex);
                var stick = _place.Kind == PlaceKind.Stick;
                if (ex.Status is BayWire.StatusExists or BayWire.StatusNotFound)
                {
                    return (Changed(), true);
                }

                // Refused before it began: an install, what has to wait for OPL's partition or the disk's list, or on the stick, whose folder listed just now, a file of two names, or
                // another stick. Of a card another one may be told of in the middle of the copy.
                if (stop == CopyStop.Waits || ex.Status == BayWire.StatusBusy || (stick && ex.Status == BayWire.StatusStale))
                {
                    return (stick && stop == CopyStop.Busy ? Failed(CopyStop.Failed, FilesTexts.TwoNames) : Failed(stop, ex.Message), true);
                }

                return (stop is CopyStop.Lost or CopyStop.Swapped ? null : await ThereAsync(item).ConfigureAwait(false)) switch
                {
                    (true, false) => (Failed(stop, ex.Message), true),
                    (false, true) => (Done(), true),
                    (true, true) => (Failed(stop, ex.Message, unsure: true, both: true), false),
                    _ => (Failed(stop, ex.Message, unsure: true), false),
                };
            }
        }

        private static CopyStop StopOf(LoadoutBayException failure) =>
            failure.Status == BayWire.StatusNoSpace ? CopyStop.Ps2Full : CopyToPcEnd.StopOf(failure) is not CopyStop.None and var stop ? stop : CopyStop.Failed;

        // Which of the two names the folder lists after a rename that failed: the old one as it was, the new one, where it is
        // alone, as long. Null for any other listing, and where it can't be told.
        private async Task<(bool Old, bool New)?> ThereAsync(BayBrowseEntry item)
        {
            try
            {
                var browse = await bay.BrowseAsync(_place.PathOf(_in.Inner), CancellationToken.None).ConfigureAwait(false);
                var old = browse.Entries.FirstOrDefault(entry => entry.Name == item.Name);
                var renamed = browse.Entries.FirstOrDefault(entry => entry.Name == name);
                var isIt = old is not null ? (old.IsFolder, old.Size, old.Modified) == (item.IsFolder, item.Size, item.Modified)
                    : renamed is not null && (renamed.IsFolder, renamed.Size) == (item.IsFolder, item.Size);
                return isIt && PlaceMark.Of(browse.Stick) == _in.Mark ? (old is not null, renamed is not null) : null;
            }
            catch (LoadoutBayException)
            {
                return null;
            }
        }
    }
}
