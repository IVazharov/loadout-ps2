using Loadout.Persistence;

namespace Loadout.Files;

/// <summary>A change on the PS2 that can be cut short.</summary>
public enum FilesChange
{
    /// <summary>A new file sent.</summary>
    Write,

    /// <summary>A file sent in place of one there.</summary>
    Replace,

    /// <summary>A file or folder deleted.</summary>
    Delete,

    /// <summary>A file or folder renamed.</summary>
    Rename,
}

/// <summary>
/// Core's note of one change on the PS2, opened right before its first byte or its delete and closed when its end was seen, so
/// the next Connect finds one cut short. <paramref name="Ps2Path"/> is the file or folder, <paramref name="NewPath"/> its new
/// name for a rename; the sizes and SHA-256 (lower-case hex) are those of the file before and after, where known.
/// <paramref name="Files"/> is a folder's number of files, also for a delete without a copy, where no batch holds it, and
/// <paramref name="Batch"/> the copies on this PC made for the change (<see cref="FileCopy.Batch"/>). <paramref name="Id"/> is
/// given by <see cref="FilesRecords.Open"/>. <paramref name="ConsoleKey"/> is null for a PS2 whose Loadout Bay gives no ID, and
/// <paramref name="Mark"/> tells the USB stick the change is on, <see cref="PlaceMark.None"/> for another place.
/// </summary>
public sealed record FilesRecord(
    long Id, string? ConsoleKey, FilesChange Change, string Ps2Path, string? NewPath, long? OldSize, string? OldSha256, long? NewSize, string? NewSha256,
    int? Files, string? Batch, DateTimeOffset Started, PlaceMark Mark)
{
    /// <summary>
    /// True once a Connect found the change cut short and could restore the version before it, or found two names on one cluster
    /// chain: a Restore cut short itself, or a send Loadout Bay refused, may have taken away what told the cut at first. For a folder's
    /// delete, once a later one of the same folder was found cut short too: nothing in the folder may tell of the earlier one any more.
    /// </summary>
    public bool Found { get; init; }
}

/// <summary>The records of the changes under way on the PS2s. Every one but <see cref="Close"/> throws <see cref="PcCopyException"/> when the database can't be used.</summary>
public sealed class FilesRecords(FilesStore store)
{
    /// <summary>
    /// Records a change that is about to begin, and gives it with its number. Two for one path stay two. From here on
    /// <see cref="PcCopies.Drop"/> leaves the copies made for it alone. When it throws, the change must not begin: also where
    /// its batch has no copies in the records, or it is a delete or a replace without a batch and not said, by
    /// <paramref name="withoutCopy"/>, to be without a copy. It doesn't look at the copies themselves: right before it,
    /// <see cref="PcCopies.StillWhole"/> does.
    /// <para>
    /// The content a change gives a file on a memory card was read whole, on this PC or for a rename on the card, so it is whole
    /// wherever it is met later: from here on it is never taken for a part-written one of that path, not by an older change that
    /// is still recorded either (<see cref="PcCopies.IsPart"/>).
    /// </para>
    /// </summary>
    public FilesRecord Open(FilesRecord record, bool withoutCopy = false)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentException.ThrowIfNullOrEmpty(record.Ps2Path);
        ArgumentNullException.ThrowIfNull(record.Mark);
        if (record is { Batch: null, Change: FilesChange.Delete or FilesChange.Replace } && !withoutCopy)
        {
            throw new ArgumentException("What is deleted or replaced has a copy on this PC first, or is said to have none.", nameof(record));
        }

        var path = record.Ps2Path;
        var to = record.NewPath ?? path;
        var wholeAt = record is { ConsoleKey.Length: > 0, NewSha256: not null } && Place.Of(to) is { Place.Slot: not null } ? PcCopies.OneSpelling(to) : null;
        return PcCopyException.Told(store, () => store.Open(record, wholeAt, LeftAt(record))) ?? throw PcCopyException.NotRecorded(store);
    }

    // The files whose .part a closed change left (PcCopies.KeepAsLeft) and this one takes, writes or gives a new place: what comes to
    // such a name later is a person's. A send's own .part, and for a delete or a rename each one at its names or in its folder.
    private IReadOnlyList<string> LeftAt(FilesRecord record)
    {
        var taken = new[] { record.Ps2Path, record.NewPath }.OfType<string>().Select(Place.Of).OfType<(Place Place, string Inner)>().ToList();
        if (string.IsNullOrEmpty(record.ConsoleKey) || taken.Count == 0)
        {
            return [];
        }

        return record.Change is FilesChange.Write or FilesChange.Replace ? [PcCopies.OneSpelling(record.Ps2Path)]
            : [
                .. store.Left(record.ConsoleKey).Where(left => left.Mark == record.Mark).Select(left => left.Ps2Path).Distinct(StringComparer.Ordinal)
                    .Where(left => taken.Exists(at => Takes(at.Place, at.Inner, left))),
            ];
    }

    // Whether the .part of the file at a path is what is at a place's inner path, or in it.
    private static bool Takes(Place place, string inner, string file)
    {
        if (Place.Of(file) is not { } left || left.Place != place)
        {
            return false;
        }

        var (at, part) = (PcCopies.Unescaped(inner), PcCopies.Unescaped(left.Inner));
        part[^1] += ".part";
        return part.Take(at.Length).SequenceEqual(at, FileNames.Same(place));
    }

    /// <summary>
    /// Closes what was noted of a partition that is gone with all that was in it: its open changes, and the <c>.part</c> files left there.
    /// Another partition of that name later has none of it.
    /// </summary>
    internal void CloseIn(string? consoleKey, Place partition)
    {
        if (string.IsNullOrEmpty(consoleKey))
        {
            return;
        }

        try
        {
            foreach (var record in store.Changes(consoleKey).Where(record => Place.Of(record.Ps2Path)?.Place == partition))
            {
                Close(record);
            }

            store.ForgetLeft(consoleKey, PlaceMark.None, [.. store.Left(consoleKey).Select(left => left.Ps2Path).Where(path => Place.Of(path)?.Place == partition)]);
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            // Left for the next Connect, which finds nothing there.
        }
    }

    /// <summary>
    /// Closes a change whose end was seen. One that can't be taken from the records now stays, and the next Connect finds the
    /// change whole and closes it then; false for that.
    /// </summary>
    public bool Close(FilesRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        try
        {
            store.Close(record.Id);
            return true;
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            // Left for the next Connect.
            return false;
        }
    }

    /// <summary>Whether a Connect has anything to look for (<see cref="FilesPutRight.FindAsync"/>), on whichever PS2; false when that can't be read.</summary>
    public bool AnyOpen()
    {
        try
        {
            return store.AnyChange();
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            return false;
        }
    }

    /// <summary>The same for one PS2: whether it has an open change, on whichever stick or card. False when that can't be read.</summary>
    public bool AnyOpenOn(string? consoleKey)
    {
        try
        {
            return !string.IsNullOrEmpty(consoleKey) && store.Changes(consoleKey).Count > 0;
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            return false;
        }
    }

    /// <summary>
    /// Closes the deletes whose copies a Restore put back whole (<see cref="FilesRunner.RestoreAsync"/>): what is there from now on is
    /// the user's and the PS2's own, and no part of a delete.
    /// </summary>
    internal void CloseRestored(string? consoleKey, FilesRestore restored)
    {
        if (string.IsNullOrEmpty(consoleKey))
        {
            return;
        }

        try
        {
            foreach (var record in store.Changes(consoleKey).Where(record =>
                record.Change == FilesChange.Delete && record.Batch == restored.Batch && restored.Items.Contains(record.Ps2Path, StringComparer.Ordinal)))
            {
                Close(record);
            }
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            // Left for the next Connect, which finds every file there.
        }
    }

    /// <summary>Notes that a change was found cut short and what is there may change before it is answered (<see cref="FilesRecord.Found"/>).</summary>
    internal void MarkFound(FilesRecord record) => PcCopyException.Told(store, () =>
    {
        store.MarkFound(record.Id);
        return true;
    });

    /// <summary>Whether a change of this PS2 on a USB stick, whichever, is still recorded.</summary>
    internal bool AnyOnStick(string consoleKey) =>
        PcCopyException.Told(store, () => store.Changes(consoleKey)).Any(record => Place.Of(record.Ps2Path)?.Place == Place.Stick);

    /// <summary>
    /// The changes of this PS2 whose end wasn't seen, oldest first; none for a PS2 without a key, which can't be told from
    /// another. <paramref name="stick"/> is the USB stick that is in, <see cref="PlaceMark.None"/> without one: a change on
    /// another stick waits until that one is in again, and one on a stick that wasn't known is never given.
    /// </summary>
    public IReadOnlyList<FilesRecord> OpenFor(string? consoleKey, PlaceMark stick) =>
        string.IsNullOrEmpty(consoleKey) ? []
        : [
            .. PcCopyException.Told(store, () => store.Changes(consoleKey))
                .Where(record => Place.Of(record.Ps2Path)?.Place != Place.Stick || (record.Mark != PlaceMark.None && record.Mark == stick)),
        ];
}
