using System.Globalization;
using System.IO.Compression;
using System.Net.Http.Headers;

namespace Loadout.Updates;

/// <summary>A release's files unpacked and checked, waiting to replace this Loadout's.</summary>
public sealed record PreparedUpdate(AppVersion Version, string Folder, IReadOnlyList<string> Files)
{
    /// <summary>What else the download held, by name: never unpacked.</summary>
    public IReadOnlyList<string> LeftOut { get; init; } = [];
}

/// <summary>Why an update stopped, in words for the user. Nothing of Loadout's has changed when it is thrown.</summary>
public sealed class UpdateInstallException : Exception
{
    public UpdateInstallException()
    {
    }

    public UpdateInstallException(string message)
        : base(message)
    {
    }

    public UpdateInstallException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Updates Loadout in its own folder: download the release's zip into the work folder, unpack and check it
/// (<see cref="IExecutableCheck"/>), then swap the files. Each replaced file is kept with <c>.old</c> added until the
/// new Loadout has started and calls <see cref="CleanUp"/>; if a swap fails part way, the files already swapped are
/// put back. Windows lets a running program's file be renamed, which is what lets Loadout replace itself.
/// </summary>
public sealed class UpdateInstaller
{
    public const string ExecutableName = "LoadoutPS2.exe";
    public const string BackupSuffix = ".old";

    /// <summary>
    /// The files of a release's zip, by their exact names, as every release since 0.11.0 has them (release.yml puts them in). Only the
    /// program is signed, so only these are ever unpacked: anything else in the zip, folders too, is left out, and the new Loadout's Logs name it. A
    /// file that a later release adds therefore reaches only the Loadouts that know its name here when they update, so a new release
    /// must also start without it; or the file goes into the program.
    /// </summary>
    public static IReadOnlyList<string> ReleaseFiles { get; } = [ExecutableName, "README.md"];

    // Held in the work folder from the download to the swap, for another Loadout started from the same folder.
    private const string LockName = "in-use.lock";

    // A release zip is a few MB; this is far above any real one.
    private const long MaxUnpackedBytes = 512L * 1024 * 1024;
    private const string ReplacedList = "replaced.txt";
    private const string LeftOutList = "left-out.txt";
    private const int NameLength = 99;

    private readonly HttpClient _http;
    private readonly string _clientVersion;
    private readonly IExecutableCheck _check;

    // One update at a time in the work folder: a second one begun as a cancelled one still lets go of its files waits for it.
    private readonly Lock _gate = new();
    private Task _work = Task.CompletedTask;

    public UpdateInstaller(HttpClient http, string clientVersion, string appFolder, string workFolder, IExecutableCheck check)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        ArgumentException.ThrowIfNullOrWhiteSpace(clientVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(appFolder);
        ArgumentException.ThrowIfNullOrWhiteSpace(workFolder);
        _clientVersion = clientVersion;
        // The app passes AppContext.BaseDirectory, which ends with a separator: kept as is, CleanUp's "inside the app
        // folder" check compared against "folder\\" and every update kept its .old files.
        AppFolder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(appFolder));
        WorkFolder = Path.GetFullPath(workFolder);
        _check = check ?? throw new ArgumentNullException(nameof(check));
    }

    public string AppFolder { get; }

    public string WorkFolder { get; }

    private string DownloadFolder => Path.Combine(WorkFolder, "download");

    private string StagingFolder => Path.Combine(WorkFolder, "staging");

    /// <summary>Whether Loadout may create and replace files in its folder (not so under Program Files, for one).</summary>
    public bool CanWriteAppFolder()
    {
        var probe = Path.Combine(AppFolder, "update-write-test-" + Environment.ProcessId + ".tmp");
        try
        {
            File.WriteAllBytes(probe, []);
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private const string BrokeOff = "The download from GitHub broke off. Check that this PC is online and try again.";

    /// <summary>The work folder for one update, to dispose at its end: after the one before it, which may still be stopping.</summary>
    internal async Task<IDisposable> TakeWorkFolderAsync(CancellationToken cancellationToken)
    {
        var over = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task before;
        lock (_gate)
        {
            (before, _work) = (_work, over.Task);
        }

        try
        {
            await before.WaitAsync(cancellationToken).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Those after this one still wait for the one before it.
            _ = before.ContinueWith(_ => over.TrySetResult(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            throw;
        }

        FileStream held;
        try
        {
            Directory.CreateDirectory(WorkFolder);
            held = HoldWorkFolder();
        }
        catch (IOException ex) when (ex.HResult == SharingViolation)
        {
            over.TrySetResult();
            throw new UpdateInstallException("Another Loadout started from this folder is updating it. Close that one, or let it finish.", ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            over.TrySetResult();
            throw new UpdateInstallException("The download could not be saved in " + WorkFolder + ": " + ex.Message, ex);
        }

        return new Work(over, held);
    }

    private const int SharingViolation = unchecked((int)0x80070020);

    private FileStream HoldWorkFolder() =>
        new(Path.Combine(WorkFolder, LockName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);

    private sealed class Work(TaskCompletionSource over, FileStream held) : IDisposable
    {
        public void Dispose()
        {
            held.Dispose();
            over.TrySetResult();
        }
    }

    /// <summary>Downloads the offered zip; <paramref name="progress"/> gets the bytes so far.</summary>
    public async Task<string> DownloadAsync(UpdateOffer offer, IProgress<long>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(offer);
        var target = Path.Combine(DownloadFolder, Path.GetFileName(offer.Download.Name));
        var part = target + ".part";
        using var request = new HttpRequestMessage(HttpMethod.Get, offer.Download.DownloadUrl);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("LoadoutPS2", _clientVersion));
        try
        {
            Directory.CreateDirectory(DownloadFolder);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new UpdateInstallException("GitHub answered the download with an error (" + (int)response.StatusCode + "). Try again later.");
            }

            long done = 0;
            await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var file = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                while (true)
                {
                    int read;
                    try
                    {
                        read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                    }
                    catch (IOException ex)
                    {
                        // The line, not this PC's disk.
                        throw new UpdateInstallException(BrokeOff, ex);
                    }

                    if (read == 0)
                    {
                        break;
                    }

                    await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    done += read;
                    if (offer.Download.Size > 0 && done > offer.Download.Size)
                    {
                        throw new UpdateInstallException("The download is larger than GitHub said it would be.");
                    }

                    progress?.Report(done);
                }
            }

            if (offer.Download.Size > 0 && done != offer.Download.Size)
            {
                throw new UpdateInstallException("The download ended early. Try again.");
            }

            File.Move(part, target, overwrite: true);
            return target;
        }
        catch (HttpRequestException ex)
        {
            throw new UpdateInstallException(BrokeOff, ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new UpdateInstallException("The download from GitHub stopped answering. Try again.", ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new UpdateInstallException("The download could not be saved in " + WorkFolder + ": " + ex.Message, ex);
        }
        finally
        {
            TryDelete(part);
        }
    }

    /// <summary>
    /// Unpacks the zip into the work folder and checks that its Loadout is signed and of the version offered. A cancel stops it at
    /// the next file, or as the check ends.
    /// </summary>
    public PreparedUpdate Prepare(string zip, AppVersion version, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zip);
        ArgumentNullException.ThrowIfNull(version);
        var staging = StagingFolder;
        try
        {
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }

            Directory.CreateDirectory(staging);
            var files = new List<string>();
            List<string> leftOut;
            long total = 0;
            using (var archive = ZipFile.OpenRead(zip))
            {
                // Before anything is unpacked: each of the two own names once, whatever its letter case, as Windows would take two for one file.
                if (archive.Entries.Where(entry => ReleaseFiles.Contains(entry.FullName, StringComparer.OrdinalIgnoreCase))
                    .GroupBy(entry => entry.FullName, StringComparer.OrdinalIgnoreCase).FirstOrDefault(same => same.Count() > 1) is { } twice)
                {
                    throw new UpdateInstallException("The download holds " + twice.Last().FullName + " twice. Nothing was changed.");
                }

                // Only a release's own files ever lie beside the program, here and in Loadout's folder: Windows may load a DLL from there. The
                // rest is never written anywhere, so its names, with a folder or a way out of one, don't matter.
                leftOut = [.. archive.Entries.Select(entry => entry.FullName).Except(ReleaseFiles, StringComparer.Ordinal).Select(Shown)];
                foreach (var entry in archive.Entries.Where(entry => ReleaseFiles.Contains(entry.FullName, StringComparer.Ordinal)))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var destination = Path.Combine(staging, entry.FullName);

                    total += entry.Length;
                    if (total > MaxUnpackedBytes)
                    {
                        throw new UpdateInstallException("The download unpacks to far more than a Loadout release.");
                    }

                    entry.ExtractToFile(destination, overwrite: true);
                    files.Add(Path.GetRelativePath(staging, destination));
                }
            }

            var executable = Path.Combine(staging, ExecutableName);
            if (!File.Exists(executable))
            {
                throw new UpdateInstallException("The download has no " + ExecutableName + ".");
            }

            cancellationToken.ThrowIfCancellationRequested();
            var found = _check.Problem(executable, version);
            cancellationToken.ThrowIfCancellationRequested();
            if (found is { } problem)
            {
                throw new UpdateInstallException(problem + " Nothing was changed.");
            }

            return new PreparedUpdate(version, staging, files) { LeftOut = leftOut };
        }
        catch (InvalidDataException ex)
        {
            throw new UpdateInstallException("The download is not a readable zip. Try again.", ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new UpdateInstallException("The download could not be unpacked in " + WorkFolder + ": " + ex.Message, ex);
        }
    }

    /// <summary>
    /// Puts the prepared files in place of this Loadout's, keeping each replaced one with <c>.old</c> added.
    /// On any failure the swapped files are put back and nothing has changed.
    /// </summary>
    public void Apply(PreparedUpdate update)
    {
        ArgumentNullException.ThrowIfNull(update);
        var done = new List<(string Target, string? Backup)>();
        try
        {
            // The executable last: everything else is in place before the file that matters most changes.
            foreach (var relative in update.Files.OrderBy(file => string.Equals(file, ExecutableName, StringComparison.OrdinalIgnoreCase)))
            {
                var source = Path.Combine(update.Folder, relative);
                var target = Path.Combine(AppFolder, relative);
                string? backup = null;
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (File.Exists(target))
                {
                    backup = target + BackupSuffix;
                    if (File.Exists(backup))
                    {
                        File.Delete(backup);
                    }

                    File.Move(target, backup);
                }

                done.Add((target, backup));
                File.Move(source, target);
            }

            Directory.CreateDirectory(WorkFolder);
            File.WriteAllLines(
                Path.Combine(WorkFolder, ReplacedList),
                done.Where(step => step.Backup is not null).Select(step => step.Backup!));

            // For the new Loadout's Logs, as this one's go with it.
            File.WriteAllLines(Path.Combine(WorkFolder, LeftOutList), update.LeftOut);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            foreach (var (target, backup) in Enumerable.Reverse(done))
            {
                try
                {
                    if (backup is null)
                    {
                        TryDelete(target);
                    }
                    else
                    {
                        if (File.Exists(target))
                        {
                            File.Delete(target);
                        }

                        File.Move(backup, target);
                    }
                }
                catch (Exception undo) when (undo is IOException or UnauthorizedAccessException)
                {
                    // Keep putting back the rest; the .old file is still there to restore by hand.
                }
            }

            throw new UpdateInstallException("Loadout couldn't replace its files (" + ex.Message + "). It is unchanged.", ex);
        }
    }

    // A name of the zip's for one line on Logs.
    private static string Shown(string name)
    {
        var line = string.Concat(name.Take(NameLength).Select(c => char.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.Format
            or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.Surrogate ? '?' : c));
        return name.Length > NameLength ? line + "…" : line;
    }

    /// <summary>For the new Loadout's Logs, once: what the update that brought it left out of its download; empty for nothing.</summary>
    public IReadOnlyList<string> TakeLeftOut()
    {
        var list = Path.Combine(WorkFolder, LeftOutList);
        try
        {
            if (!File.Exists(list))
            {
                return [];
            }

            var names = File.ReadAllLines(list);
            File.Delete(list);
            return names;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// The new Loadout's tidy-up: deletes the replaced files and the work folder's download. A file still in use
    /// stays listed for next time. Returns whether everything is gone.
    /// </summary>
    public bool CleanUp()
    {
        // Another Loadout started from this folder may be updating it now: its files stay, and are looked at next time.
        if (Directory.Exists(WorkFolder))
        {
            try
            {
                HoldWorkFolder().Dispose();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        var list = Path.Combine(WorkFolder, ReplacedList);
        var left = new List<string>();
        if (File.Exists(list))
        {
            foreach (var backup in File.ReadAllLines(list))
            {
                var full = Path.GetFullPath(backup);
                // Only files of ours: inside the app folder, ending in .old.
                if (!full.StartsWith(AppFolder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    || !full.EndsWith(BackupSuffix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!TryDelete(full))
                {
                    left.Add(full);
                }
            }

            try
            {
                if (left.Count > 0)
                {
                    File.WriteAllLines(list, left);
                }
                else
                {
                    File.Delete(list);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                left.Add(list);
            }
        }

        // Before 0.11.2 the list's files were never deleted (see the constructor) and the list was, so the two files
        // every update replaces can still be here under their .old names. Only those two names: they are Loadout's own.
        foreach (var name in new[] { ExecutableName + BackupSuffix, "README.md" + BackupSuffix })
        {
            var stale = Path.Combine(AppFolder, name);
            if (File.Exists(stale) && !TryDelete(stale))
            {
                left.Add(stale);
            }
        }

        foreach (var folder in new[] { DownloadFolder, StagingFolder })
        {
            try
            {
                if (Directory.Exists(folder))
                {
                    Directory.Delete(folder, recursive: true);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                left.Add(folder);
            }
        }

        return left.Count == 0;
    }

    private static bool TryDelete(string file)
    {
        try
        {
            if (File.Exists(file))
            {
                File.Delete(file);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
