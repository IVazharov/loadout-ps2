using System.IO;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Drives;
using Loadout.Persistence;

namespace Loadout.App;

/// <summary>
/// The Memory cards tab's side of this PC: the drives plugged in and their cut writes put right, each drive's OPL and
/// NHDDL cards, PCSX2's cards, Backups on this PC and the whole-card backups, read off the UI thread.
/// </summary>
public sealed partial class CardsTabViewModel
{
    // This PC: the put-right of each drive plugged in (kept while it stays plugged in) and each drive's cards.
    private readonly Dictionary<string, Task> _putRights = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DriveCards> _drives = new(StringComparer.Ordinal);

    // This PC: the drives plugged in, PCSX2's cards, Backups on this PC and the whole-card backups; whether a read of them
    // runs, and whether another was asked for meanwhile; and the background read of the drives' cards.
    private HashSet<string> _plugged = new(StringComparer.Ordinal);
    private IReadOnlyList<DriveTarget> _driveTargets = [];
    private List<Pcsx2Shown> _pcsx2 = [];
    private bool _running;

    // PCSX2 closing or starting, seen while the tab is shown: a check every two seconds, one at a time.
    private readonly Pcsx2Watch _pcsx2Watch = new();
    private System.Windows.Threading.DispatcherTimer? _pcsx2Timer;
    private bool _pcsx2Checking;
    private SaveBackupTotals? _totals;
    private string? _folderProblem;
    private IReadOnlyList<WholeCardRecord> _wholeCards = [];
    private bool _pcBusy;
    private bool _pcAgain;
    private CancellationTokenSource? _driveStop;

    // The background read of the drives' cards, and for each drive taken out the reads that were stopped then, which the
    // drive's put-right waits for if it is plugged in again; each read goes on only once the one it replaced has ended, so
    // the last one ends after all those before it.
    private readonly Dictionary<string, Task> _stoppedReads = new(StringComparer.Ordinal);
    private Task _driveLoop = Task.CompletedTask;
    private string? _drivePreferred;

    // The drive being ejected: nothing of the tab reads it until the eject ends (F4); and the read of this PC under way, which
    // the eject waits for (C17-13).
    private string? _ejecting;
    private Task _pcRead = Task.CompletedTask;

    // Each whole-card backup's read, by its key; those being read; and those to read again when next shown, as this PC was
    // read since (their read shows meanwhile).
    private readonly Dictionary<string, CardRead> _wholeReads = new(StringComparer.Ordinal);
    private readonly HashSet<string> _wholeReading = new(StringComparer.Ordinal);
    private readonly HashSet<string> _wholeStale = new(StringComparer.Ordinal);

    /// <summary>
    /// The drives plugged into this PC, as the target picker read them again: a drive just plugged in has its cut writes put
    /// right (whether or not the tab was opened); once the tab has opened, the drives' groups follow by themselves.
    /// </summary>
    public void DrivesChanged(IReadOnlyList<DriveTarget> drives)
    {
        ArgumentNullException.ThrowIfNull(drives);
        var keys = drives.Select(drive => drive.Key).ToHashSet(StringComparer.Ordinal);
        var added = drives.Where(drive => !_plugged.Contains(drive.Key)).ToList();
        var removed = _plugged.Where(key => !keys.Contains(key)).ToList();
        _plugged = keys;

        // A drive taken out stops the read of the drives' cards at once (the next read of this PC starts it again for the
        // others), and the read of its card's icons, and if it is plugged in again, its put-right waits for those reads' last
        // card to end before it writes.
        foreach (var key in removed)
        {
            _putRights.Remove(key);
            _drives.Remove(key);
            _stoppedReads[key] = _iconCard is { } shown && shown.StartsWith(CardList.DriveGroup(key) + "|", StringComparison.Ordinal)
                ? Task.WhenAll(_driveLoop, StopIconsAsync(), _dragReads)
                : Task.WhenAll(_driveLoop, _dragReads);
        }

        if (removed.Count > 0)
        {
            _driveStop?.Cancel();
            _driveStop = null;
        }

        foreach (var drive in added)
        {
            _putRights[drive.Key] = PutRightAsync(drive, _stoppedReads.Remove(drive.Key, out var stopped) ? stopped : Task.CompletedTask);
        }

        if (_pcWanted && (added.Count > 0 || removed.Count > 0))
        {
            _ = ReadThisPcAsync();
        }
    }

    // A PCSX2 card as the tab reads and changes it: a card file, or a folder card; one in a slot is read twice and
    // only read while PCSX2 runs (H1), and one in no slot is changed then as when PCSX2 is closed, PCSX2's settings asked
    // again at each read and write whether it is in a slot now.
    private ICard Pcsx2CardOf(Pcsx2Card card)
    {
        var documents = _services.DocumentsFolder;
        bool InSlotNow() => Pcsx2Cards.InSlotNow(documents, card.Path);
        return card.IsFolder
            ? new Pcsx2FolderCard(card.Path, CardSource.OfPcsx2(card), Pcsx2Cards.IsRunning) { InSlot = card.InSlot, InSlotNow = InSlotNow }
            : new ImageFileCard(card.Path, CardSource.OfPcsx2(card), CardKind.Pcsx2File, Pcsx2Cards.IsRunning, readOnly: false) { InSlot = card.InSlot, InSlotNow = InSlotNow };
    }

    // The games on a drive with the card each one's settings name; none when they can't be read.
    private static IReadOnlyList<CardGame> DriveGames(string root)
    {
        try
        {
            return
            [
                .. DriveMemoryCards.NamedCards(root)
                    .Select(named => DiscId.TryParse(named.Game.DiscId, out var id) ? new CardGame(id, named.Game.Title, named.Card) : null)
                    .OfType<CardGame>(),
            ];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    // --- This PC's cards ---

    // A drive just plugged in: its cut writes put right before its cards are read, once a read of its cards from before it
    // was taken out has ended; the news in PS2 Setup's status.
    private async Task PutRightAsync(DriveTarget drive, Task after)
    {
        try
        {
            await after;

            // Meanwhile Loadout writes to the drive: its Eject and Prepare for PS2 are off (C17-11).
            _puttingRight.Add(drive.Key);
            _puttingRightNames[drive.Key] = drive.Name + " (" + drive.Letter + ")";
            _services.WritesChanged();
            if (await DriveCard.PutRightOnAsync(drive, _services.Jobs, _services.Backups, CancellationToken.None) is { } news)
            {
                _setup.ShowCardNews(PageStatus.Of(news));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException or SaveBackupException)
        {
            _services.Log.Add("Loadout couldn't check the cards on " + drive.Name + " (" + drive.Letter + ") for a change that didn't finish: " + ex.Message);
        }
        finally
        {
            _puttingRightNames.Remove(drive.Key);
            if (_puttingRight.Remove(drive.Key))
            {
                _services.WritesChanged();
            }
        }
    }

    /// <summary>
    /// The tab is shown, or no longer (PS2 Setup the page shown, and Memory cards its tab): while it is, whether PCSX2 runs is
    /// checked every <see cref="Pcsx2Watch.Every"/> off the UI thread, and once PCSX2 closed or started, this PC's cards are
    /// read again, so PCSX2's slot cards become writable, or only read, without another tab opened. While a card
    /// job runs, its end reads them.
    /// </summary>
    public void Watching(bool shown)
    {
        var opens = shown && !_shown;
        _shown = shown;
        if (!shown || _disposed)
        {
            _wantsSaves = null;
            _pcsx2Timer?.Stop();
            return;
        }

        // What another page changed on the PS2's cards meanwhile is read now.
        if (opens)
        {
            _ = SafelyAsync(ReadPs2AgainAsync(Ps2Again.ShownAsync));
        }

        _pcsx2Timer ??= new System.Windows.Threading.DispatcherTimer(
            Pcsx2Watch.Every,
            System.Windows.Threading.DispatcherPriority.Background,
            (_, _) => _ = CheckPcsx2Async(),
            System.Windows.Threading.Dispatcher.CurrentDispatcher);
        _pcsx2Timer.Start();
    }

    private async Task CheckPcsx2Async()
    {
        if (_pcsx2Checking || _disposed || !_pcWanted)
        {
            return;
        }

        _pcsx2Checking = true;
        try
        {
            var running = await Task.Run(Pcsx2Cards.IsRunning);
            if (_disposed || !_pcsx2Watch.Changed(running))
            {
                return;
            }

            if (_job is not null)
            {
                _pcOwed = true;
            }
            else
            {
                await ReadThisPcAsync();
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Windows couldn't list its programs this time: the next check asks again.
        }
        finally
        {
            _pcsx2Checking = false;
        }
    }

    // This PC's cards read again, once each drive's put-right is over; one read at a time, and one more when another was
    // asked for meanwhile.
    private async Task ReadThisPcAsync()
    {
        if (_pcBusy)
        {
            _pcAgain = true;
            return;
        }

        _pcBusy = true;

        // Eject waits for this read, as it may still be listing the drive it ejects (C17-13).
        var read = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _pcRead = read.Task;
        try
        {
            do
            {
                _pcAgain = false;
                var drives = _services.Drives();
                foreach (var drive in drives.Where(drive => !_putRights.ContainsKey(drive.Key)))
                {
                    _putRights[drive.Key] = PutRightAsync(drive, Task.CompletedTask);
                }

                await Task.WhenAll(drives.Select(drive => _putRights[drive.Key]));

                // A drive being ejected isn't read: its cards are listed as they were (F4).
                var ejecting = _ejecting;
                var kept = ejecting is not null ? _drives.GetValueOrDefault(ejecting) : null;
                var found = await Task.Run(() => ReadPcAsync(drives, ejecting, kept));
                if (_disposed)
                {
                    return;
                }

                Apply(drives, found);
                _opened = true;

                // Whatever the list does, the drives' cards are read (F1).
                try
                {
                    Rebuild();
                }
                finally
                {
                    ReadDriveCards();
                }
            }
            while (_pcAgain && !_disposed);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Unexpected(ex);
        }
        finally
        {
            _pcBusy = false;

            // A read that failed still lets the first card be picked from what is known.
            if (!_opened && !_disposed)
            {
                _opened = true;
                Rebuild();
            }

            read.TrySetResult();
        }
    }

    // Read on the thread pool: each drive's cards and the games naming them, PCSX2's cards (each card file read), whether
    // PCSX2 runs, and Backups on this PC: its saves, backups and bytes, each save by its newest backup, and its whole-card
    // backups. The drive being ejected (<paramref name="ejecting"/>) isn't read: its cards stay as they were listed.
    private async Task<PcFound> ReadPcAsync(IReadOnlyList<DriveTarget> drives, string? ejecting, DriveCards? kept)
    {
        var driveCards = new Dictionary<string, (IReadOnlyList<(string Name, long Size, DateTime Modified)> Cards, IReadOnlyList<CardGame> Games)>(StringComparer.Ordinal);
        var driveRecords = new Dictionary<string, IReadOnlyList<CardJobRecord>>(StringComparer.Ordinal);
        foreach (var drive in drives)
        {
            if (drive.Key == ejecting)
            {
                driveCards[drive.Key] = kept is null ? ([], []) : (kept.Files, kept.Games);
                driveRecords[drive.Key] = kept?.Open ?? [];
                continue;
            }

            var cards = DriveCard.CardsOn(drive.Root);
            driveCards[drive.Key] = (cards, cards.Count > 0 ? DriveGames(drive.Root) : []);
            driveRecords[drive.Key] = OpenForDrive(drive);
        }

        var running = Pcsx2Cards.IsRunning();
        var pcsx2 = new List<Pcsx2Shown>();
        if (Pcsx2Cards.Find(_services.DocumentsFolder) is { } setup)
        {
            foreach (var card in setup.Cards)
            {
                var read = await Pcsx2CardOf(card).ReadAsync(CancellationToken.None).ConfigureAwait(false);
                pcsx2.Add(new Pcsx2Shown(card, read, false));
            }
        }

        string? problem;
        SaveBackupTotals? totals = null;
        IReadOnlyList<BackedUpSave>? saves = null;
        IReadOnlyList<WholeCardRecord> whole = [];
        try
        {
            problem = _services.Backups.FolderProblem();
            if (problem is null)
            {
                totals = _services.Backups.Totals();
                saves = _services.Backups.AllSaves();
                whole = _services.Backups.WholeCards();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            problem = ex.Message;
        }

        return new PcFound(driveCards, pcsx2, running, totals, saves, problem, whole) { DriveRecords = driveRecords };
    }

    // What the read found, kept: a drive card whose file didn't change keeps what it was found to hold until it is read again.
    // A drive taken out during the read has no put-right any more, and isn't put back into the list from it (M-3); the read
    // its taking out started again lists the others.
    private void Apply(IReadOnlyList<DriveTarget> drives, PcFound found)
    {
        _made++;
        drives = [.. drives.Where(drive => _putRights.ContainsKey(drive.Key))];
        _driveTargets = drives;
        foreach (var drive in drives)
        {
            var (cards, games) = found.Drives[drive.Key];
            var was = _drives.GetValueOrDefault(drive.Key);
            var reads = new Dictionary<string, CardRead>(StringComparer.OrdinalIgnoreCase);
            foreach (var card in cards)
            {
                if (was?.Reads.GetValueOrDefault(card.Name) is { } read && was.Files.Contains(card))
                {
                    reads[card.Name] = read;
                }
            }

            _drives[drive.Key] = new DriveCards(drive, cards, reads, games) { Open = found.DriveRecords.GetValueOrDefault(drive.Key) ?? [] };
        }

        foreach (var key in _drives.Keys.Where(key => !drives.Any(drive => drive.Key == key)).ToList())
        {
            _drives.Remove(key);
        }

        _pcsx2 = found.Pcsx2;
        _running = found.Running;
        _pcsx2Watch.Listed(found.Running);
        _totals = found.Totals;
        _backupSaves = found.BackupSaves;
        _backupsOf.Clear();
        _folderProblem = found.Problem;
        _wholeCards = found.WholeCards;

        // A whole-card backup is read again when it is next shown, as its file may have changed (F3).
        foreach (var gone in _wholeReads.Keys.Where(key => !_wholeCards.Any(card => CardList.WholeCardKey(card.File) == key)).ToList())
        {
            _wholeReads.Remove(gone);
        }

        _wholeStale.UnionWith(_wholeReads.Keys);
    }

    // Each drive card read on the thread pool, the one shown first, each find shown as it comes, once the read it replaces
    // has ended (C15-11).
    private void ReadDriveCards()
    {
        _driveStop?.Cancel();
        var stop = new CancellationTokenSource();
        _driveStop = stop;
        _driveLoop = ReadDriveCardsAsync(stop, _driveLoop);
    }

    // The tab's own reads of this PC's cards, each of which has a card's file open for a moment, stopped and over, as before an eject: the
    // job's run writes such a card. What they hadn't come to is read at the job's end.
    private async Task StopReadsAsync(CardJob job)
    {
        // It begins the read of the drives' cards at its end.
        await _pcRead;
        if (!ReferenceEquals(_job, job))
        {
            // Cancelled meanwhile: that read has just begun, and nothing would begin it again.
            return;
        }

        job.ReadAgain |= !_driveLoop.IsCompleted || !_iconRead.IsCompleted;
        _driveStop?.Cancel();
        _driveStop = null;
        await Task.WhenAll(_driveLoop, StopIconsAsync()).ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
    }

    // No card of a drive is read before that drive's put-right has ended (C15-11): the put-right writes the cards whose change
    // was cut short, so a read meanwhile could meet its write. A drive taken out meanwhile stops this read.
    private async Task ReadDriveCardsAsync(CancellationTokenSource stop, Task before)
    {
        try
        {
            // The read this one replaced was stopped, but may still be reading its card: a put-right waits for this one, so it
            // waits for that one. How that one ended was told there.
            await before.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
            var left = _drives.Values.SelectMany(drive => drive.Files.Select(file => (Drives: drive, file.Name))).ToList();
            while (left.Count > 0 && !stop.IsCancellationRequested)
            {
                var at = Math.Max(0, left.FindIndex(card => CardList.DriveCardKey(card.Drives.Drive.Key, card.Name) == _drivePreferred));
                var (cards, name) = left[at];
                left.RemoveAt(at);
                var drive = cards.Drive;

                // Every drive plugged in has its put-right: one without is a drive taken out meanwhile, never read (M-3); nor
                // is a drive being ejected (F4).
                if (_putRights.GetValueOrDefault(drive.Key) is not { } putRight || drive.Key == _ejecting)
                {
                    continue;
                }

                // The card a job writes is read at its end.
                if (_job is { WritesCard: { } written } job && written == CardSource.OfDrive(drive, name, name).Key)
                {
                    job.ReadAgain = true;
                    continue;
                }

                // However it ended; a failure of its own is told where it runs.
                await putRight.WaitAsync(stop.Token).ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
                if (stop.IsCancellationRequested)
                {
                    break;
                }

                CardRead read;
                try
                {
                    read = await new DriveCard(drive, name, CardSource.OfDrive(drive, name, name), _services.Jobs, _services.Backups).ReadAsync(stop.Token);
                }
                catch (CardTakenOutException)
                {
                    // Its drive was taken out (H7): its group goes once the drives are read again; its other cards aren't read.
                    left.RemoveAll(other => other.Drives.Drive.Key == drive.Key);
                    continue;
                }

                if (!stop.IsCancellationRequested && _drives.TryGetValue(drive.Key, out var now) && ReferenceEquals(now, cards))
                {
                    cards.Reads[name] = read;
                    Rebuild();
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Read again, or closing Loadout.
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
        {
            Unexpected(ex);
        }
        finally
        {
            if (ReferenceEquals(_driveStop, stop))
            {
                _driveStop = null;
            }

            stop.Dispose();
        }
    }

    // A whole-card backup is read when it is shown, the first time and after each read of this PC, off the UI thread.
    private void ReadWholeCard(CardItem card)
    {
        if (card.Kind == CardItemKind.WholeCard && (card.Read is null || _wholeStale.Contains(card.Key))
            && card.Card is { } source && _wholeReading.Add(card.Key))
        {
            _ = ReadWholeCardAsync(card.Key, source);
        }
    }

    private async Task ReadWholeCardAsync(string key, ICard source)
    {
        try
        {
            var read = await source.ReadAsync(CancellationToken.None);
            if (!_disposed)
            {
                _wholeReads[key] = read;
                _wholeStale.Remove(key);
                Rebuild();
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Unexpected(ex);
        }
        finally
        {
            _wholeReading.Remove(key);
        }
    }

    // What one read of this PC found: Backups on this PC's saves, backups and bytes, and its saves each by its newest backup,
    // null when its folder can't be opened.
    private sealed record PcFound(
        Dictionary<string, (IReadOnlyList<(string Name, long Size, DateTime Modified)> Cards, IReadOnlyList<CardGame> Games)> Drives,
        List<Pcsx2Shown> Pcsx2,
        bool Running,
        SaveBackupTotals? Totals,
        IReadOnlyList<BackedUpSave>? BackupSaves,
        string? Problem,
        IReadOnlyList<WholeCardRecord> WholeCards)
    {
        // K1: each drive's open records of writes to its cards, read with them.
        public IReadOnlyDictionary<string, IReadOnlyList<CardJobRecord>> DriveRecords { get; init; } = new Dictionary<string, IReadOnlyList<CardJobRecord>>();
    }

    // A drive's cards: their files, what each was found to hold, and the games naming them; and the open records of writes to
    // them, by which a card only they name is listed too, never read (K1, CardList.DriveCardsOf).
    private sealed record DriveCards(
        DriveTarget Drive,
        IReadOnlyList<(string Name, long Size, DateTime Modified)> Files,
        Dictionary<string, CardRead> Reads,
        IReadOnlyList<CardGame> Games)
    {
        public IReadOnlyList<CardJobRecord> Open { get; init; } = [];

        public DriveShown Shown() => new(Drive.Key, Drive.Letter, Drive.Name, CardList.DriveCardsOf(Drive.Key, Files, Reads, Open), Games) { Root = Drive.Root };

        // The cards only an open record names.
        public IEnumerable<string> MissingNames() => CardList.DriveCardsOf(Drive.Key, Files, Reads, Open).Where(card => card.Missing).Select(card => card.Name);

        // Every card listed, by name: its files', then those only an open record names.
        public IEnumerable<string> Names() => CardList.DriveCardsOf(Drive.Key, Files, Reads, Open).Select(card => card.Name);
    }

    // K1: the open records of writes to a drive's cards, off the UI thread; none when the records can't be read now (logged),
    // as before them.
    private IReadOnlyList<CardJobRecord> OpenForDrive(DriveTarget drive)
    {
        try
        {
            return _services.Jobs.OpenForDrive(drive.Key);
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            _services.Log.Add("Loadout couldn't read the records of card changes that didn't finish: " + ex.Message);
            return [];
        }
    }
}
