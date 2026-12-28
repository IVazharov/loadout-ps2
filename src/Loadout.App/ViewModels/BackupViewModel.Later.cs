using System.IO;
using System.Windows.Interop;
using System.Windows.Threading;
using Loadout.Core;
using Loadout.Discs;

namespace Loadout.App;

/// <summary>
/// The copies that were made without Redump's list: they are checked, from the hashes they have, as soon as Loadout has it. Until now nothing did that,
/// though the page said so, and they stayed "Not checked yet" for good.
/// </summary>
public sealed partial class BackupViewModel
{
    // The list was asked for as the page was shown with a copy that waits for it: once a start, whether it came or not.
    private bool _askedForWaiting;

    // The copies being looked at for an install, by name: each counts among the installs that wait (Sending), and is in Install's queue right after.
    private readonly List<string> _sending = [];

    /// <summary>
    /// The page is shown and its list read: copies that wait for Redump's list are checked, the list being asked for as a backup asks for it. Without the
    /// internet nothing is said, and the next backup or start tries again.
    /// </summary>
    public void CheckWaiting()
    {
        if (_askedForWaiting || FolderHeld?.Invoke(_settings.BackupFolder) is not null || !Backups.Any(row => DiscBackupLibrary.Waits(row.Backup)))
        {
            return;
        }

        _askedForWaiting = true;
        _ = AskAndCheckAsync();
    }

    private async Task AskAndCheckAsync()
    {
        RedumpDatResult list;
        try
        {
            // Away from the window: reading the list takes a moment.
            list = await Task.Run(() => _redump.GetAsync(refresh: false, CancellationToken.None)).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        await CheckWaitingAsync(list.Dat).ConfigureAwait(true);
    }

    // One after another on the window's thread, which nothing can come between: a copy is never renamed while something begins to use it.
    private async Task CheckWaitingAsync(RedumpDat? list)
    {
        if (list is null)
        {
            return;
        }

        var done = new List<string>();
        foreach (var name in Backups.Where(row => row.Result == DiscBackupResult.NotCheckedYet).Select(row => row.Name).ToList())
        {
            await Dispatcher.Yield(DispatcherPriority.Background);
            if (_closed)
            {
                return;
            }

            // The list may have been read again meanwhile, or the copy checked by the other one of two such runs.
            if (Backups.FirstOrDefault(row => Same(row.Name, name)) is { Result: DiscBackupResult.NotCheckedYet } row && CheckOne(row, list) is { } now)
            {
                done.Add(now);
            }
        }

        if (done.Count > 0)
        {
            SayChecked(done);
        }
    }

    // Its name once it is checked; null where it goes on waiting.
    private string? CheckOne(BackupRow row, RedumpDat list)
    {
        var was = row.Backup.Files;
        if (FolderHeld?.Invoke(was.Folder) is not null)
        {
            return null;
        }

        var started = DateTime.Now;
        DiscBackup found;
        try
        {
            // As its files are now: they may have gone since the list was read, with their drive too.
            if (DiscBackupLibrary.Read(was with { IsCd = false }) is not { } now || DiscBackupLibrary.CheckLater(now, list, !IsUsed(now)) is not { } then)
            {
                return null;
            }

            found = then;
        }
        catch (CopyRenamedException ex)
        {
            row.Update(ex.Copy);
            Renamed(was, ex.Copy.Files);
            _log.Add($"{was.Name} is named {ex.Copy.Files.Name} now, as in Redump's list, but its result could not be written: {UserFacingText.FirstLine(ex.Message)}");
            RefreshList();
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Add($"{was.Name} could not be checked against Redump's list: {UserFacingText.FirstLine(ex.Message)}");
            RefreshList();
            return null;
        }

        row.Update(found);
        Renamed(was, found.Files);
        var named = Same(was.Name, found.Files.Name) ? string.Empty : ", and is named " + found.Files.Name + " now";
        var result = ResultWords(found.Result) + named;
        _log.Add($"Checked {was.Name}, which waited for Redump's list: {result}.");
        AppendReport(found.Files, started, "Checking against Redump's list", char.ToUpperInvariant(result[0]) + result[1..] + ".");
        return found.Files.Name;
    }

    /// <summary>Whether PS2 Setup's Files tab copies one of these files to the PS2 now.</summary>
    public Func<IReadOnlyCollection<string>, bool>? IsSent { get; set; }

    // Whether something goes by the copy's name, or will once a question that is open is answered.
    private bool IsUsed(DiscBackup backup)
    {
        var name = backup.Files.Name;
        return Busy(backup)
            || (_replacing is { } old && Same(old.Files.Name, name))
            || _sending.Exists(sent => Same(sent, name))
            || _ps2.Exists(install => Same(install.Copy, name))
            || _installer.GoesBy(backup.Files.All)
            || IsSent?.Invoke(backup.Files.All) == true
            || ComponentDispatcher.IsThreadModal;
    }

    // Whatever knows the copy by its name goes on finding it.
    private void Renamed(DiscBackupFiles was, DiscBackupFiles now)
    {
        CopyIsNamed(was.Name, now.Name);
        foreach (var marked in new[] { _markedToChd, _markedToImage })
        {
            if (marked.Remove(was.Name))
            {
                marked.Add(now.Name);
            }
        }

        if (_detailsReport == was.Report)
        {
            SetDetails(now.Report);
        }
    }

    // A copy that matches has its row's word for it. One that doesn't is a warning like a backup's: the status where nothing else is said, or where that
    // was that this copy isn't checked yet, else the line under it.
    private void SayChecked(IReadOnlyList<string> copies)
    {
        UpdateSummary();
        UpdateSameDisc();
        var waited = _warnings.FindAll(news => news.Kind == DiscNewsKind.Copy && copies.Contains(news.Copy, StringComparer.OrdinalIgnoreCase));
        var ours = _warnings.Exists(news => (news.FoundLater || waited.Contains(news)) && news.Status == _status);
        _warnings.RemoveAll(news => waited.Contains(news) || (news.FoundLater && news.IsSeen));
        var bad = Backups.Where(row => row.Result == DiscBackupResult.DoesNotMatchRedump && copies.Contains(row.Name, StringComparer.OrdinalIgnoreCase)).ToList();
        _warnings.AddRange(bad.Select(row => new DiscNews(DiscNewsKind.Copy, row.Name, _status, string.Empty) { FoundLater = true }));
        SayFoundLater();
        if (_working || _cleaning is not null)
        {
            SayEarlier();
        }
        else if (bad.Count > 0 && (ours || _status == InsertDisc))
        {
            Status = _warnings[^1].Status;
        }
        else if (ours)
        {
            Status = _warnings.LastOrDefault(news => !news.IsSeen)?.Status ?? NoDisc;
            ShowReady();
        }
        else
        {
            SayBackedUp();
            SayEarlier();
        }
    }

    // Those say it together: one line, however many there are, and fewer once one of them is backed up again.
    private void SayFoundLater()
    {
        var found = _warnings.FindAll(news => news.FoundLater);
        if (found.Count == 0)
        {
            return;
        }

        var names = found.ConvertAll(news => news.Copy);
        var said = BackupTexts.DontMatch(names);
        foreach (var news in found)
        {
            (news.Status, news.Short) = (PageStatus.Warn(said, BackupTexts.FoundLater(names.Count)), said);
            news.Which = names.Count == 1 ? string.Empty : string.Join("\n", names) + "\n";
        }
    }

    // A copy being looked at for an install, which also counts among those that wait, until this is let go.
    private Sent Sending(DiscBackup backup, Loadout.Drives.InstallTarget target) => new(_sending, backup.Files.Name, _installer.Coming(target));

    private sealed class Sent : IDisposable
    {
        private readonly List<string> _sending;
        private readonly string _name;
        private readonly IDisposable _coming;

        public Sent(List<string> sending, string name, IDisposable coming)
        {
            (_sending, _name, _coming) = (sending, name, coming);
            _sending.Add(name);
        }

        public void Dispose()
        {
            _sending.Remove(_name);
            _coming.Dispose();
        }
    }
}
