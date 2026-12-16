using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// Saves dragged out of the list to File Explorer as <c>.psu</c> files (fix round 7b's D7), under the names Export… gives
/// them. Windows takes files that are there when the drag starts, so only saves whose bytes are on this PC go this way:
/// Backups on this PC, a whole-card backup, PCSX2's cards and OPL's cards on a drive; a card of the PS2 would have to be read
/// over the network first, and has Export….
/// <para>
/// Each drag's files are in a folder of its own under <paramref name="root"/>, Loadout's alone. File Explorer copies them
/// after the drop: on its own thread they stay until it says its copy ended, then go (<see cref="Ended"/>); else they stay
/// <see cref="Keep"/>, and go at the next drag or start after that. A drag that dropped nothing leaves none.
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

    // The folders, by name, of drops a program still copies on its own thread, which no clean-up takes.
    private readonly HashSet<string> _copying = new(StringComparer.OrdinalIgnoreCase);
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
    /// The drag of these files is over: with nothing dropped they go at once; dropped on a program that copies them on its own
    /// thread (Windows' asynchronous drop, <see cref="AsyncDrop"/>), they stay until that copy ended (<paramref name="copying"/>),
    /// however long it asks "Replace or Skip Files", no clean-up taking them meanwhile, and go then (Tester I's I1); dropped on
    /// another, once <see cref="Keep"/> is over (<see cref="Clean"/>). The task completes as they went, or were left for later.
    /// </summary>
    public Task Ended(IReadOnlyList<string> files, bool dropped, Task? copying = null)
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

        if (copying is null)
        {
            return Task.CompletedTask;
        }

        lock (_lock)
        {
            _copying.Add(Path.GetFileName(folder));
        }

        return GoneAsync();

        // A copy that failed ended too.
        async Task GoneAsync()
        {
            await Task.WhenAny(copying).ConfigureAwait(false);
            lock (_lock)
            {
                _copying.Remove(Path.GetFileName(folder));
            }

            Remove(folder);
        }
    }

    /// <summary>
    /// Deletes the folders of drags that began longer than <see cref="Keep"/> ago: at each start of Loadout, before each drag,
    /// and once a drop's time is over; only folders with a name Loadout gives them, never another one somebody made there. One
    /// whose file another program still holds waits for the next time.
    /// </summary>
    public void Clean()
    {
        try
        {
            var old = clock.GetUtcNow() - Keep;
            foreach (var folder in new DirectoryInfo(root) is { Exists: true } there ? there.GetDirectories() : [])
            {
                if (Guid.TryParseExact(folder.Name, "N", out _) && folder.CreationTimeUtc <= old && !Copying(folder.Name))
                {
                    Remove(folder.FullName);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left for the next time.
        }
    }

    // True while the drop of the drag with this folder is copied on the target's own thread.
    private bool Copying(string name)
    {
        lock (_lock)
        {
            return _copying.Contains(name);
        }
    }

    private static void Remove(string folder)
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
            // Left for the next time.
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
