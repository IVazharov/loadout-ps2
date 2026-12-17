using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// Saves dragged out of the list to File Explorer as <c>.psu</c> files (fix round 7b's D7), under the names Export… gives
/// them. Windows takes files that are there when the drag starts, so only saves whose bytes are on this PC go this way:
/// Backups on this PC, a whole-card backup, PCSX2's cards and OPL's cards on a drive; a card of the PS2 would have to be read
/// over the network first, and has Export….
/// <para>
/// Each drag's files are in a folder of its own under <paramref name="root"/>, Loadout's alone. File Explorer copies them
/// after the drop: on its own thread they stay until it says its copy ended, then go at once (<see cref="Ended"/>); else they
/// stay <see cref="Keep"/>, and go at the next clean-up after that, unless a copy of them is under way or another program
/// holds one open (<see cref="Clean"/>). A drag that dropped nothing leaves none.
/// </para>
/// </summary>
/// <param name="root">The folder of the drags' folders, Loadout's own, in this PC's temporary folder.</param>
/// <param name="backups">Backups on this PC, read for their saves, and what is known to be incomplete.</param>
/// <param name="clock">Tells how old a drag's folder is, and this PC's time zone for the files' names.</param>
public sealed class SaveDrag(string root, SaveBackups backups, TimeProvider clock)
{
    /// <summary>The name of the drags' folder in this PC's temporary folder.</summary>
    public const string FolderName = "loadout-drag";

    /// <summary>How long a drag's files stay after its drop: File Explorer copies them meanwhile, or asks about one there already.</summary>
    public static TimeSpan Keep { get; } = TimeSpan.FromMinutes(10);

    // The folders, by name, of the drops made, with what their target says of its copy on its own thread; no clean-up takes
    // one while that copy is under way.
    private readonly Dictionary<string, AsyncDrop> _drops = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _lock = new();

    /// <summary>True for a list whose saves can be dragged out: their bytes are on this PC, not on the PS2.</summary>
    public static bool CanDrag(CardItemKind kind) => kind is CardItemKind.Backups or CardItemKind.WholeCard or CardItemKind.Pcsx2 or CardItemKind.OplOnDrive;

    /// <summary>
    /// The rows of those selected that a drag takes: none from a card of the PS2; not a save that can't be read whole
    /// (<see cref="CardFailure.WhyNot"/>), nor a backup of one known to be incomplete. With none, no drag starts.
    /// </summary>
    public static IReadOnlyList<SaveListRow> Rows(CardItemKind kind, IReadOnlyList<SaveListRow> selected)
    {
        ArgumentNullException.ThrowIfNull(selected);
        return CanDrag(kind)
            ? [.. selected.Where(row => row.Backup is { } save ? !save.Newest.Incomplete : row.Row is { } on && CardFailure.WhyNot(on) is null)]
            : [];
    }

    /// <summary>
    /// Writes the rows' saves (<see cref="Rows"/>) as files of a new drag's folder, read from <paramref name="card"/>, or each
    /// from its newest backup, and gives their paths, ready to be dropped. A save that doesn't read whole, or is known to be
    /// incomplete, is left out; with none left, no folder. Folders of drags long over go first. Throws
    /// <see cref="OperationCanceledException"/>, the folder gone, when the mouse was let go meanwhile.
    /// </summary>
    public async Task<IReadOnlyList<string>> WriteAsync(ICard? card, IReadOnlyList<SaveListRow> rows, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(rows);
        Clean();
        var folder = Path.Combine(root, Guid.NewGuid().ToString("N"));
        var files = new List<string>();
        try
        {
            foreach (var save in rows.Select(row => row.Backup).OfType<BackedUpSave>())
            {
                ct.ThrowIfCancellationRequested();
                Add(Read(save.Newest));
            }

            var folders = rows.Select(row => row.Row).OfType<SaveRow>().Select(row => row.Folder).Distinct(StringComparer.Ordinal).ToList();
            if (card is not null && folders.Count > 0)
            {
                await card.ReadSavesAsync(
                    folders,
                    read =>
                    {
                        ct.ThrowIfCancellationRequested();
                        Add(read.Save);
                        return Task.CompletedTask;
                    },
                    ct).ConfigureAwait(false);
            }

            ct.ThrowIfCancellationRequested();
            return files;
        }
        catch
        {
            Remove(folder);
            throw;
        }

        void Add(SaveContent? save)
        {
            if (save is not { Folders.Count: 0 } || backups.IsIncomplete(save))
            {
                return;
            }

            byte[] psu;
            try
            {
                psu = SaveExport.PsuOf(save);
            }
            catch (SaveBackupException)
            {
                // A save a .psu can't hold is left out.
                return;
            }

            Directory.CreateDirectory(folder);
            files.Add(SaveExport.Write(new ExportPlace(folder, IsFolder: true), SaveExport.StemOf(save.Folder, save.Modified, clock.LocalTimeZone), psu, null));
        }
    }

    /// <summary>
    /// The drag of these files is over: with nothing dropped they go at once; dropped, they stay for the target, which may
    /// copy them on its own thread (Windows' asynchronous drop, <paramref name="drop"/>): once it says that copy ended, they go
    /// at once (Tester I's I1, Tester K's K1), whenever it started it, however long it asked "Replace or Skip Files" meanwhile;
    /// a target that never says it leaves them to <see cref="Clean"/>, once <see cref="Keep"/> is over. The task completes as
    /// they went, never for a target that doesn't say its copy ended.
    /// </summary>
    public Task Ended(IReadOnlyList<string> files, bool dropped, AsyncDrop? drop = null)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (files.Count == 0)
        {
            return Task.CompletedTask;
        }

        var folder = Path.GetDirectoryName(files[0])!;
        if (!dropped)
        {
            Remove(folder);
            return Task.CompletedTask;
        }

        if (drop is null)
        {
            return Task.CompletedTask;
        }

        var name = Path.GetFileName(folder);
        lock (_lock)
        {
            _drops[name] = drop;
        }

        return GoneAsync();

        // A copy that failed, or was skipped, ended too. A program may still hold a file a moment after (File Explorer closing
        // it, a scanner): tried again each second for a while, then left for the next clean-up.
        async Task GoneAsync()
        {
            await drop.Ended.ConfigureAwait(false);
            lock (_lock)
            {
                _drops.Remove(name);
            }

            for (var tries = 1; !Remove(folder) && tries < 30; tries++)
            {
                await Task.Delay(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Deletes the folders of drags that began longer than <see cref="Keep"/> ago: at each start of Loadout, before each drag,
    /// and once a drop's time is over; only folders with a name Loadout gives them, never another one somebody made there. One
    /// whose drop is still copied on its target's own thread, or whose file another program has open (a Loadout started again
    /// doesn't know what File Explorer still copies), waits for the next time.
    /// </summary>
    public void Clean()
    {
        try
        {
            var old = clock.GetUtcNow() - Keep;
            foreach (var folder in new DirectoryInfo(root) is { Exists: true } there ? there.GetDirectories() : [])
            {
                if (Guid.TryParseExact(folder.Name, "N", out _) && folder.CreationTimeUtc <= old && !Copying(folder.Name) && !Held(folder))
                {
                    Remove(folder.FullName);
                    lock (_lock)
                    {
                        _drops.Remove(folder.Name);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left for the next time.
        }
    }

    // True while the drop of the drag with this folder is copied on the target's own thread, also one it started after the
    // drag was over (Minor 4 of round 10b's review).
    private bool Copying(string name)
    {
        lock (_lock)
        {
            return _drops.TryGetValue(name, out var drop) && drop.InOperation;
        }
    }

    // True when another program has a file of this folder open: opening it with no sharing fails (Minor 5 of round 10b's
    // review), also for a program that would let it be deleted.
    private static bool Held(DirectoryInfo folder)
    {
        foreach (var file in folder.EnumerateFiles("*", SearchOption.AllDirectories))
        {
            try
            {
                using var handle = File.OpenHandle(file.FullName, FileMode.Open, FileAccess.Read, FileShare.None);
            }
            catch (IOException ex) when (ex is not FileNotFoundException and not DirectoryNotFoundException)
            {
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                return true;
            }
        }

        return false;
    }

    // Deletes a drag's folder; false when it is still there.
    private static bool Remove(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left for the next time.
            return false;
        }
    }

    // The save a backup holds; null for one whose file changed or went since.
    private SaveContent? Read(SaveBackupRecord record)
    {
        try
        {
            return backups.Read(record);
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }
}
