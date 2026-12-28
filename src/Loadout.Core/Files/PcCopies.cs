using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.Win32.SafeHandles;

namespace Loadout.Files;

/// <summary>Why a copy on this PC is made, which is also the folder it goes in.</summary>
public enum PcCopyKind
{
    /// <summary>Before a delete, or a partition's removal.</summary>
    Deleted,

    /// <summary>Before a file is replaced.</summary>
    Replaced,
}

/// <summary>
/// A whole copy on this PC of a file on the PS2: <paramref name="File"/> is its full path, <paramref name="Size"/> and
/// <paramref name="Sha256"/> (lower-case hex) those of the bytes copied, <paramref name="Modified"/> the file's date on the
/// PS2 (UTC), null where it has none. <paramref name="Batch"/> is shared by all that one job kept (<see cref="PcCopies.Batch"/>).
/// <paramref name="ConsoleKey"/> is the PS2's (<see cref="BayConsoleInfo.ConsoleKey"/>), null from one that gives no ID, and
/// <paramref name="Mark"/> the USB stick's the file was on, <see cref="PlaceMark.None"/> for another place or a stick not known.
/// </summary>
public sealed record FileCopy(
    long Id, PcCopyKind Kind, string Ps2Path, string? ConsoleKey, string File, long Size, string Sha256, DateTime? Modified, DateTimeOffset Copied, string Batch, PlaceMark Mark);

/// <summary>A rename on the USB stick that was cut short, with the names, from the stick's top folder, of its two paths.</summary>
internal sealed record CutRename(FilesRecord Record, IReadOnlyList<string[]> Names);

/// <summary>A file or folder a job copied by itself, as the user selected it.</summary>
public sealed record PcCopyItem(string Ps2Path, bool IsFolder);

/// <summary>
/// What one job kept: its items, every folder by its path on the PS2, a folder before those in it (an empty one, and one whose
/// name this PC changed, are only here), and every file's copy. <paramref name="Mark"/> tells the USB stick it is of, as a
/// <see cref="FileCopy"/>'s does.
/// </summary>
public sealed record PcCopyBatch(
    string Id, PcCopyKind Kind, string? ConsoleKey, IReadOnlyList<PcCopyItem> Items, IReadOnlyList<string> Folders, IReadOnlyList<FileCopy> Files,
    PlaceMark Mark);

/// <summary>
/// A copy on this PC couldn't be made, or its record not written. The message says why in plain words; <see cref="Path"/> is
/// the file or folder on this PC it is about, never an unfinished copy's own name.
/// </summary>
public sealed class PcCopyException(string message, string path, Exception? innerException = null) : Exception(message, innerException)
{
    // The folder in Settings' own word for it.
    private const string Folder = "the files backups folder";

    /// <summary>What on this PC the failure is about: the copy, a folder of the copies, or Loadout's database.</summary>
    public string Path { get; } = path;

    /// <summary>True when the drive is full.</summary>
    public bool DiskFull { get; init; }

    /// <summary>Windows' failure to write <paramref name="path"/> in words; one that is in words already stays.</summary>
    internal static PcCopyException Of(Exception failure, string path)
    {
        if (failure is PcCopyException told)
        {
            return told;
        }

        var root = System.IO.Path.GetPathRoot(path);
        var words = PcFile.DriveGone(failure) ? "The drive " + Folder + " is on isn't there any more. Choose another folder in Settings"
            : CardTexts.WindowsFailure(failure, Folder, root is [_, ':', ..] ? "This PC's drive " + root[..2] : null, folder: true)
                ?? "Loadout couldn't write to " + Folder;
        return new PcCopyException(words + ".", path, failure) { DiskFull = PcFile.DriveFull(failure) };
    }

    /// <summary>A change's copies aren't in the records, so nothing would keep them from being dropped.</summary>
    internal static PcCopyException NotRecorded(FilesStore store) =>
        new("The copies on this PC for this change aren't in Loadout's records any more.", store.DatabasePath);

    /// <summary>What <paramref name="use"/> gives, its failure to use the database in words.</summary>
    internal static T Told<T>(FilesStore store, Func<T> use)
    {
        try
        {
            return use();
        }
        catch (SqliteException ex)
        {
            throw new PcCopyException(
                "Loadout couldn't use its database on this PC: it may be read-only, open in another program or damaged, or its drive full.", store.DatabasePath, ex);
        }
    }
}

/// <summary>
/// One item, a file or a folder with all in it, on its way into the copies (<see cref="PcCopies.Start"/>). For one job on one
/// thread at a time.
/// </summary>
public sealed class PcCopyTarget
{
    internal PcCopyTarget(PcCopyKind kind, Place place, string inner, bool folder, string? consoleKey, PlaceMark mark, string batch, string root, string day)
    {
        (Kind, Place, Inner, IsFolder, ConsoleKey, Mark, Batch, Root, Day) = (kind, place, inner, folder, consoleKey, mark, batch, root, day);
    }

    public PcCopyKind Kind { get; }

    public Place Place { get; }

    /// <summary>The item's path in its place, as <see cref="Files.Place.PathOf"/> takes it.</summary>
    public string Inner { get; }

    public bool IsFolder { get; }

    public string? ConsoleKey { get; }

    /// <summary>The USB stick the item is on, or <see cref="PlaceMark.None"/>.</summary>
    public PlaceMark Mark { get; }

    /// <summary>What every item of one job shares.</summary>
    public string Batch { get; }

    /// <summary>The folder on this PC the item goes in, which the question and the result name.</summary>
    public string Folder { get; internal set; } = string.Empty;

    /// <summary>The item's own path on this PC: a folder's from the start, a file's once its copy is whole, null until then.</summary>
    public string? Path { get; internal set; }

    // The copies' folder and the day this job began with, which its later items keep.
    internal string Root { get; }

    internal string Day { get; }

    // For a folder: itself, with the folders in it as they come.
    internal PcFolder? Top { get; set; }

    // What Drop takes back: the folders made for the item, the outer ones first, the files kept and those still written.
    internal List<string> Made { get; } = [];

    internal List<PcKept> Kept { get; } = [];

    internal List<(string Path, long Id)> Folders { get; } = [];

    internal List<PcCopyFile> Writing { get; } = [];

    internal bool Dropped { get; set; }

    internal string Ps2Path(string relative) => Place.PathOf(Inner.Length == 0 || relative.Length == 0 ? Inner + relative : Inner + "/" + relative);
}

/// <summary>A folder of a folder's copy: its path on this PC, and the folders in it by their names on the PS2.</summary>
internal sealed class PcFolder(string path, IEqualityComparer<string> same)
{
    public string Path { get; } = path;

    public Dictionary<string, PcFolder> Folders { get; } = new(same);
}

/// <summary>A copy as Loadout left it on the disk, so that one changed since is told from it without reading it.</summary>
internal sealed record PcKept(FileCopy Copy, DateTime Written, DateTime Created);

/// <summary>
/// A file on its way to be a copy: a stream to write it to in order, hashed as it is written, under an unfinished name until
/// <see cref="PcCopies.KeepAsync"/>. Disposed before that, it is deleted. A write that fails throws
/// <see cref="PcCopyException"/>, and the file is no copy whatever is written after it.
/// </summary>
[SuppressMessage("Naming", "CA1710:Identifiers should have correct suffix", Justification = "What it is to its users is a file of the copies.")]
public sealed class PcCopyFile : Stream
{
    private readonly FileStream _file;
    private readonly Stream _to;
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private PcCopyException? _failed;
    private long _written;

    internal PcCopyFile(PcCopyTarget target, string folder, string relative, string latin1Name, long listed, DateTime? modified, Func<FileStream, Stream> through)
    {
        (Target, Folder, Relative, Latin1Name, Listed, Modified) = (target, folder, relative, latin1Name, listed, modified);
        Partial = Path.Combine(folder, Guid.NewGuid().ToString("N") + BackupFiles.Partial);
        _file = PcFile.Create(Partial);
        _to = through(_file);
    }

    internal PcCopyTarget Target { get; }

    internal string Folder { get; }

    internal string Relative { get; }

    internal string Latin1Name { get; }

    internal long Listed { get; }

    internal DateTime? Modified { get; }

    // The name it is written under, no other file's.
    internal string Partial { get; }

    // The path it is meant to have, for a failure's words.
    internal string Meant => Path.Combine(Folder, PcCopies.WindowsName(Latin1Name, new HashSet<string>(StringComparer.OrdinalIgnoreCase)));

    internal FileStream OnDisk => _file;

    // Kept or deleted already.
    internal bool Finished { get; private set; }

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => !Finished;

    public override long Length => _written;

    public override long Position
    {
        get => _written;
        set => throw new NotSupportedException();
    }

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(Finished, this);
        if (_failed is not null)
        {
            throw _failed;
        }

        try
        {
            _to.Write(buffer);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _failed = PcCopyException.Of(ex, Meant);
            throw _failed;
        }

        _hash.AppendData(buffer);
        _written += buffer.Length;
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Whole or not at all: a write a cancel stopped half-way couldn't be told from one that went.
        await Task.Run(() => Write(buffer.Span), CancellationToken.None).ConfigureAwait(false);
    }

    // The file is written straight to Windows; KeepAsync brings it to the disk.
    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    // Throws unless every byte written is there, and they are as many as were listed.
    internal void EnsureWhole()
    {
        if (_failed is not null)
        {
            throw _failed;
        }

        if (_written != Listed || _file.Length != Listed)
        {
            throw new PcCopyException(
                string.Create(CultureInfo.InvariantCulture, $"The copy on this PC isn't whole: it has {Math.Min(_written, _file.Length):N0} of {Listed:N0} bytes."), Meant);
        }
    }

    internal string Sha256() => Convert.ToHexStringLower(_hash.GetCurrentHash());

    // Closes the file; one that is no copy goes from the disk, itself, not what may have its name.
    internal void Finish(bool delete)
    {
        if (Finished)
        {
            return;
        }

        Finished = true;
        Target.Writing.Remove(this);
        if (delete)
        {
            PcFile.TryDelete(_file.SafeFileHandle);
        }

        _hash.Dispose();
        try
        {
            _file.Dispose();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The drive is gone; nothing was left to write.
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Finish(delete: true);
        }

        base.Dispose(disposing);
    }
}

/// <summary>
/// The copies on this PC of what Loadout deletes and replaces on the PS2, each made before the change: in the files backups
/// folder (<paramref name="root"/>, <see cref="AppSettings.FilesFolderOrDefault"/>), a folder for the kind, the day and the
/// place, with the PS2's folders below: <c>Deleted\2026-11-27\+OPL\APPS\BOOT.ELF</c>.
/// <para>
/// A copy is the last one there is of what the PS2 then loses, so: it is written under an unfinished name nothing else has,
/// and gets its own only once it is as long as listed and flushed to the disk; no name something has already is ever taken,
/// not even one taken in that moment, but the next number (" (2)"); it counts once it is recorded, and nothing here deletes it
/// after a change on the PS2 was recorded for it (<see cref="FilesRecords.Open"/>). Loadout deletes here only what it wrote:
/// a copy that failed or was stopped, what <see cref="Drop"/> takes back, and unfinished ones (<see cref="Sweep"/>).
/// </para>
/// </summary>
public sealed class PcCopies(Func<string> root, FilesStore store, TimeProvider clock)
{
    // How long an unfinished copy is left alone.
    private static readonly TimeSpan UnfinishedAge = TimeSpan.FromDays(1);

    /// <summary>What a copy's bytes go through on their way to its file; a test makes it a full disk.</summary>
    internal Func<FileStream, Stream> Through { get; init; } = file => file;

    /// <summary>Brings a file to the disk itself.</summary>
    internal Action<FileStream> FlushToDisk { get; init; } = DiskFlush.ToDisk;

    /// <summary>Makes a folder, or false where something has its name; a test makes it a slow disk.</summary>
    internal Func<string, bool> MakesFolder { get; init; } = PcFile.TryMakeFolder;

    /// <summary>Deletes a copy that is still what it was, and a folder with nothing in it; a test's drive is gone by then.</summary>
    internal Func<string, Func<SafeFileHandle, bool>, bool> DeletesFile { get; init; } = (file, ours) => PcFile.Delete(file, FileShare.Read | FileShare.Delete, ours);

    internal Action<string> DeletesFolder { get; init; } = folder => Directory.Delete(folder, recursive: false);

    /// <summary>
    /// The folder on this PC a copy of the item at <paramref name="inner"/> would go in now, for the question that names it;
    /// nothing is made. The item's own name may still get a number there.
    /// </summary>
    public string FolderFor(PcCopyKind kind, Place place, string inner)
    {
        ArgumentNullException.ThrowIfNull(place);
        return Above(Root(), kind, Day(), Names(place, Checked(place, inner))[..^1], made: null);
    }

    /// <summary>The same for a whole place: the folder its copy gets now, with the number it has where one is there already that day.</summary>
    internal string FolderForPlace(PcCopyKind kind, Place place)
    {
        var above = FolderFor(kind, place, string.Empty);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string path;
        do
        {
            path = Path.Combine(above, WindowsName(Names(place, string.Empty)[^1], taken));
        }
        while (Path.Exists(path));
        return path;
    }

    /// <summary>
    /// Begins the copy of one item: a file, or with <paramref name="folder"/> a folder or, with an empty
    /// <paramref name="inner"/>, a whole partition. A folder is made here and now, so an empty one is kept by this alone; one
    /// already there that day gets " (2)" on its own name. <paramref name="with"/> is an earlier item of the same job: this one
    /// then shares its batch, its day and its files backups folder, though either changed since. <paramref name="mark"/> is the
    /// USB stick's the item is on (<see cref="FolderRead.Mark"/>), one for all of a job; without it (<see cref="PlaceMark.None"/>)
    /// a stick's copy is kept, but never offered as a version. Throws <see cref="PcCopyException"/>, nothing of the item left.
    /// </summary>
    public PcCopyTarget Start(PcCopyKind kind, Place place, string inner, bool folder, string? consoleKey, PlaceMark mark, PcCopyTarget? with = null)
    {
        ArgumentNullException.ThrowIfNull(place);
        inner = Checked(place, inner);
        if (inner.Length == 0 && !folder)
        {
            throw new ArgumentException("A place is no file.", nameof(inner));
        }

        ArgumentNullException.ThrowIfNull(mark);
        if (with is not null && with.Mark != mark)
        {
            throw new ArgumentException("A job's items are of one USB stick.", nameof(mark));
        }

        var target = new PcCopyTarget(
            kind, place, inner, folder, consoleKey, mark, with?.Batch ?? Guid.NewGuid().ToString("N"), with?.Root ?? Root(), with?.Day ?? Day());
        var names = Names(place, inner);
        try
        {
            target.Folder = Above(target.Root, kind, target.Day, names[..^1], folder ? target.Made : null);
            if (folder)
            {
                target.Path = MakeFolder(target, target.Folder, names[^1], string.Empty);
                target.Top = new PcFolder(target.Path, FileNames.Same(place));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PcCopyException)
        {
            var isThere = true;
            RemoveMade(target, ref isThere);
            throw PcCopyException.Of(ex, target.Folder.Length > 0 ? target.Folder : target.Root);
        }

        return target;
    }

    /// <summary>
    /// Keeps a folder of a folder's copy, and those it is in: <paramref name="relative"/> is its path from the item, in the wire
    /// form. One kept already stays as it is. For an empty folder; a file's <see cref="Add"/> keeps those it is in.
    /// </summary>
    public void AddFolder(PcCopyTarget target, string relative)
    {
        Usable(target);
        FolderOf(target, CheckedIn(target, relative));
    }

    /// <summary>
    /// Opens the stream one file's copy is written to: <paramref name="relative"/> is its path from the item in the wire form,
    /// empty for an item that is a file itself; <paramref name="listed"/> the size its folder lists, which it must have in the
    /// end, and <paramref name="modified"/> its date there (UTC). Throws <see cref="PcCopyException"/>, nothing of it left.
    /// </summary>
    public PcCopyFile Add(PcCopyTarget target, string relative, long listed, DateTime? modified)
    {
        Usable(target);
        ArgumentNullException.ThrowIfNull(relative);
        ArgumentOutOfRangeException.ThrowIfNegative(listed);
        string folder;
        string name;
        if (target.IsFolder)
        {
            var names = CheckedIn(target, relative);
            folder = FolderOf(target, names[..^1]);
            name = names[^1];
            relative = Wire(names);
        }
        else if (relative.Length > 0)
        {
            throw new ArgumentException("The item is a file, with nothing in it.", nameof(relative));
        }
        else
        {
            var names = Names(target.Place, target.Inner);
            try
            {
                folder = target.Folder = Above(target.Root, target.Kind, target.Day, names[..^1], target.Made);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                var isThere = true;
                RemoveMade(target, ref isThere);
                throw PcCopyException.Of(ex, target.Folder);
            }

            name = names[^1];
        }

        try
        {
            var file = new PcCopyFile(target, folder, relative, name, listed, modified, Through);
            target.Writing.Add(file);
            return file;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw PcCopyException.Of(ex, Path.Combine(folder, WindowsName(name, new HashSet<string>(StringComparer.OrdinalIgnoreCase))));
        }
    }

    /// <summary>
    /// Makes a file written whole a copy: its size is the one listed, it is flushed to the disk, gets its name, or the first
    /// free number of it, and its date on the PS2, both flushed too, and is recorded; then it is closed. A date Windows can't
    /// keep is left out. Throws <see cref="PcCopyException"/> when any of it fails, the file deleted and nothing recorded: the
    /// PS2's file must stay as it is then. A file is kept once. Until the change on the PS2 begins, a person or another program
    /// can still change or take away the copy: <see cref="StillWhole"/> right before <see cref="FilesRecords.Open"/> tells.
    /// </summary>
    public Task<FileCopy> KeepAsync(PcCopyFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return file.Finished
            ? Task.FromException<FileCopy>(new InvalidOperationException("The copy was kept, stopped or dropped already."))
            : Task.Run(() => Keep(file));
    }

    /// <summary>
    /// Takes back what an item's copy wrote, for a job that stopped before the PS2 was changed: the files still being written,
    /// the copies kept, the folders made for them once they are empty, and their records. A copy changed since, anything
    /// Loadout didn't put there, and the folders these are in stay, a changed copy and the folders with their records. After a
    /// change on the PS2 was recorded for the item (<see cref="FilesRecords.Open"/>, <see cref="MarkUsed"/>), only the files
    /// still being written go, as also when the records can't be read or haven't all of the item. Where a job made several items,
    /// the last one first: the first made the folders they share. Never throws; nothing is added to the item after. False once the
    /// drive or share with the copies is found gone: it ends there, as each more try could take Windows a minute, and what it
    /// didn't come to stays, with its record.
    /// </summary>
    public bool Drop(PcCopyTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        target.Dropped = true;
        var isThere = true;
        foreach (var file in target.Writing.ToList())
        {
            file.Dispose();
        }

        try
        {
            if (store.AnyUsed(target.Kept.Select(kept => kept.Copy.Id), target.Folders.Select(folder => folder.Id)))
            {
                return true;
            }

            var gone = target.Kept.Where(kept => TakeBack(kept, ref isThere)).ToList();
            var stay = RemoveMade(target, ref isThere);
            store.Remove(gone.Select(kept => kept.Copy.Id), target.Folders.Where(folder => !stay.Contains(folder.Path)).Select(folder => folder.Id));
        }
        catch (SqliteException)
        {
            // What can't be told unused stays; the record of a file that is gone is passed over (Versions).
        }

        return isThere;
    }

    /// <summary>
    /// Says that a change on the PS2 is about to begin that takes what this item was copied from and has no record of its own,
    /// as a partition's removal: from here on <see cref="Drop"/> leaves its copies alone. Throws <see cref="PcCopyException"/>
    /// when that can't be recorded, or a copy isn't in the records any more, and then the change must not begin.
    /// </summary>
    public void MarkUsed(PcCopyTarget target)
    {
        Usable(target);
        if (target.Kept.Count + target.Folders.Count == 0)
        {
            throw new InvalidOperationException("Nothing of the item was kept.");
        }

        if (!PcCopyException.Told(store, () => store.MarkUsed(target.Kept.Select(kept => kept.Copy.Id), target.Folders.Select(folder => folder.Id))))
        {
            throw PcCopyException.NotRecorded(store);
        }
    }

    /// <summary>
    /// The copies on this PC of the file at a path of this PS2, of both kinds, newest first: those whose file is there with the
    /// recorded size. Two names that differ only in case are one file on the USB stick and two elsewhere
    /// (<see cref="FileNames.Same"/>). For the stick <paramref name="mark"/> is the one that is in: a copy of another stick's
    /// file, or of one that wasn't known, is not this file's, and is only in its folder on this PC. None for a PS2 without a
    /// key either, which can't be told from another. Look at one with <see cref="StillWhole"/> before its bytes are used. It
    /// reads the records and looks at each file: not for the window's thread.
    /// </summary>
    public IReadOnlyList<FileCopy> Versions(string ps2Path, string? consoleKey, PlaceMark mark)
    {
        ArgumentNullException.ThrowIfNull(mark);
        return [.. Known(ps2Path, consoleKey, mark).Where(HasSize)];
    }

    /// <summary>
    /// The records of <see cref="Versions"/>, also of copies that aren't on this PC any more: each tells the size and SHA-256 of a
    /// whole version of the file, but for a memory card's part-written ones (<see cref="KeepAsPart"/>). None for a path Loadout Bay
    /// doesn't take.
    /// </summary>
    internal IReadOnlyList<FileCopy> Known(string ps2Path, string? consoleKey, PlaceMark mark)
    {
        if (string.IsNullOrEmpty(consoleKey) || Place.Of(ps2Path) is not { } at || at.Inner.Length == 0 || (at.Place == Place.Stick && mark == PlaceMark.None))
        {
            return [];
        }

        // Where case tells two files apart, the database compares the path, in the one spelling it is kept in.
        var (names, same) = (Unescaped(at.Inner), FileNames.Same(at.Place));
        var path = at.Place.TellsCase ? at.Place.PathOf(Wire(names)) : null;
        var parts = at.Place.Slot is null ? null : Parts(path!, consoleKey);
        return
        [
            .. PcCopyException.Told(store, () => store.Copies(at.Place.Root, consoleKey, path, at.Place == Place.Stick ? mark : null))
                .Where(copy => Unescaped(Place.Of(copy.Ps2Path)!.Value.Inner).SequenceEqual(names, same) && parts?.Contains(copy.Sha256) != true),
        ];
    }

    /// <summary>
    /// Notes that the content with this SHA-256, found at a path of a memory card, is a part-written file: no copy of it is ever a
    /// version of that file (<see cref="Versions"/>), one made already neither. The copies stay on this PC, and a delete's
    /// Restore puts them back. A copy made while the change is still recorded is noted by itself (<see cref="IsPart"/>); whoever
    /// closes the record of a change that left such a file notes its content first, by the name it is at, the <c>.bak</c>'s own too.
    /// One Loadout sent there whole itself (<see cref="FilesRecords.Open"/>) stays a version, whatever is noted.
    /// <paramref name="proven"/> says that it is the beginning of the file that was being written, not only a content nothing
    /// knows as whole (<see cref="IsProvenPart"/>).
    /// </summary>
    internal void KeepAsPart(string ps2Path, string consoleKey, string sha256, bool proven = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(consoleKey);
        PcCopyException.Told(store, () =>
        {
            store.AddPart(consoleKey, OneSpelling(ps2Path), sha256, proven);
            return true;
        });
    }

    /// <summary>Whether <see cref="KeepAsPart"/> noted this content at a path of a memory card, or, for a <c>.bak</c>, at its file's.</summary>
    internal bool IsNotedPart(string ps2Path, string consoleKey, string sha256) => Parts(OneSpelling(ps2Path), consoleKey).Contains(sha256);

    /// <summary>
    /// The same for a content noted as proven. One noted without that may be a whole file of another memory card, copied while a
    /// change of the same name was still recorded.
    /// </summary>
    internal bool IsProvenPart(string ps2Path, string consoleKey, string sha256) => Parts(OneSpelling(ps2Path), consoleKey, proven: true).Contains(sha256);

    /// <summary>
    /// Whether a file read whole from a memory card is, as far as the records tell, a part of one, left by a change that was cut
    /// short: noted as one before (<see cref="KeepAsPart"/>), or at a name a change still recorded was writing, itself, its
    /// <c>.bak</c> or its <c>.part</c>, and neither what was there before nor what was sent, nor any other version known as
    /// whole, by a copy or because Loadout sent it there. Elsewhere Loadout Bay gives a file its name only once it is whole.
    /// </summary>
    internal bool IsPart(string ps2Path, string? consoleKey, string sha256)
    {
        if (string.IsNullOrEmpty(consoleKey) || Place.Of(ps2Path) is not { Place.Slot: not null })
        {
            return false;
        }

        var path = OneSpelling(ps2Path);
        if (Parts(path, consoleKey).Contains(sha256))
        {
            return true;
        }

        var writing = PcCopyException.Told(store, () => store.Changes(consoleKey)).Where(record =>
        {
            var to = OneSpelling(record.NewPath ?? record.Ps2Path);
            return (path == to && record.Change != FilesChange.Delete)
                || (path == to + ".bak" && record.Change is FilesChange.Replace or FilesChange.Delete)
                || (path == to + ".part" && record.Change is FilesChange.Write or FilesChange.Replace);
        }).ToList();
        return writing.Count > 0
            && !writing.SelectMany(record => new[] { record.OldSha256, record.NewSha256 })
                .Concat(Wholes(path, consoleKey))
                .Concat(Known(path, consoleKey, PlaceMark.None).Concat(BakOf(path) is { } file ? Known(file, consoleKey, PlaceMark.None) : []).Select(copy => copy.Sha256))
                .Contains(sha256, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Whether a change still recorded gives a file this name, so that what is there may not be whole.</summary>
    internal bool IsBeingMade(string ps2Path, string? consoleKey, PlaceMark mark)
    {
        if (string.IsNullOrEmpty(consoleKey) || Place.Of(ps2Path) is not { } at)
        {
            return false;
        }

        var (names, same) = (Unescaped(at.Inner), FileNames.Same(at.Place));
        return PcCopyException.Told(store, () => store.Changes(consoleKey)).Any(record =>
            record.Change != FilesChange.Delete && record.Mark == mark && Place.Of(record.NewPath ?? record.Ps2Path) is { } to
            && to.Place == at.Place && Unescaped(to.Inner).SequenceEqual(names, same));
    }

    /// <summary>
    /// The unfinished copies of Loadout's in a place: a <c>.part</c> beside a file its open records say it was sending, and one a change
    /// it closed since left there (<see cref="KeepAsLeft"/>). Any other is a person's or another program's. For the USB stick those
    /// of the one with <paramref name="mark"/>.
    /// </summary>
    internal UnfinishedParts Unfinished(Place place, string? consoleKey, PlaceMark mark) =>
        string.IsNullOrEmpty(consoleKey) || (place == Place.Stick && mark == PlaceMark.None) ? UnfinishedParts.None
        : PcCopyException.Told(store, () => new UnfinishedParts(
            place,
            store.Changes(consoleKey)
                .Where(record => record.Change is FilesChange.Write or FilesChange.Replace && record.Mark == mark && Place.Of(record.Ps2Path)?.Place == place)
                .Select(record => Place.Of(record.Ps2Path)!.Value.Inner),
            store.Left(consoleKey).Where(left => left.Mark == mark && Place.Of(left.Ps2Path)?.Place == place)
                .Select(left => (Place.Of(left.Ps2Path)!.Value.Inner, left.Size))));

    /// <summary>
    /// Notes, as the record of a send is closed, that the <c>.part</c> it left is Loadout's own unfinished copy, by its size: one of
    /// those a send cut between two chunks, or before its commit, leaves (<see cref="UnfinishedParts.IsLeftSize"/>). Another size may be a
    /// person's own file: those aren't noted, and a delete copies them first. So it does on a memory card, which can't be told from another:
    /// what is noted there, by the sizes a cut leaves on one (<see cref="UnfinishedParts.LeftBy"/>), only shows in the list
    /// (<see cref="UnfinishedParts.Shows"/>).
    /// </summary>
    internal void KeepAsLeft(FilesRecord record, params IEnumerable<long> sizes)
    {
        if (string.IsNullOrEmpty(record.ConsoleKey) || record.Change is not (FilesChange.Write or FilesChange.Replace)
            || Place.Of(record.Ps2Path) is not { Place: var place } || (place == Place.Stick && record.Mark == PlaceMark.None))
        {
            return;
        }

        var left = sizes.Where(size => record.NewSize is { } whole && (place.Slot is not null || UnfinishedParts.IsLeftSize(size, whole))).Distinct().ToList();
        if (left.Count == 0)
        {
            return;
        }

        PcCopyException.Told(store, () =>
        {
            store.AddLeft(record.ConsoleKey, record.Mark, OneSpelling(record.Ps2Path), left);
            return true;
        });
    }

    /// <summary>
    /// The rename on the USB stick, cut short and still recorded, that <paramref name="paths"/> touch: one of them is one of its two
    /// names, is in a folder with one, or has one in it. Both names may lie on one cluster chain, and Loadout Bay, which looks only at a
    /// name and its <c>.part</c> and <c>.bak</c>, would free the clusters of the one with the other. Null for none, and off the stick.
    /// </summary>
    internal FilesRecord? HeldBy(string? consoleKey, PlaceMark mark, params IReadOnlyList<string> paths) =>
        paths.Any(path => OnStick(path) is not null) ? Holding(RenamesCut(consoleKey, mark), paths) : null;

    /// <summary>
    /// Why a save of PS2 Setup or the Apps page doesn't write <paramref name="path"/>: a rename cut short on the USB stick now in the PS2
    /// holds it, its <c>.part</c> or its <c>.bak</c> (<see cref="HeldBy"/>). Null for none, off the stick, and with a Loadout Bay that
    /// doesn't tell one stick from another.
    /// </summary>
    internal async Task<string?> WhyHeldAsync(LoadoutBayClient bay, string? consoleKey, string path, CancellationToken cancellationToken)
    {
        if (OnStick(path) is null)
        {
            return null;
        }

        try
        {
            var mark = PlaceMark.Of((await bay.BrowseAsync("mass0:/", cancellationToken).ConfigureAwait(false)).Stick);
            return HeldBy(consoleKey, mark, path, path + ".bak", path + ".part") is { } held ? FilesTexts.HeldByRename(held) : null;
        }
        catch (LoadoutBayException ex) when (ex.NeedsNewerBay || ex.Status == BayWire.StatusNoDevice)
        {
            return null;
        }
        catch (PcCopyException ex)
        {
            return ex.Message;
        }
    }

    /// <summary>The renames on the USB stick with <paramref name="mark"/> that were cut short and are still recorded, by one read of the records.</summary>
    internal IReadOnlyList<CutRename> RenamesCut(string? consoleKey, PlaceMark mark) => string.IsNullOrEmpty(consoleKey) || mark == PlaceMark.None ? []
        : [.. PcCopyException.Told<List<FilesRecord>>(store, () => [.. store.Changes(consoleKey)])
            .Where(record => record.Change == FilesChange.Rename && record.Mark == mark)
            .Select(record => new CutRename(record, [.. new[] { record.Ps2Path, record.NewPath! }.Select(OnStick).OfType<string[]>()]))];

    /// <summary>The first of <paramref name="renames"/> that <paramref name="paths"/> touch, as <see cref="HeldBy"/> says; null for none.</summary>
    internal static FilesRecord? Holding(IReadOnlyList<CutRename> renames, IReadOnlyList<string> paths)
    {
        var same = FileNames.Same(Place.Stick);
        var asked = paths.Select(OnStick).OfType<string[]>().ToList();
        return renames.FirstOrDefault(rename => rename.Names.Any(name => asked.Exists(path => Touch(path, name))))?.Record;

        bool Touch(string[] one, string[] other)
        {
            var count = Math.Min(one.Length, other.Length);
            return one.Take(count).SequenceEqual(other.Take(count), same);
        }
    }

    private static string[]? OnStick(string path) => Place.Of(path) is { } at && at.Place == Place.Stick ? Unescaped(at.Inner) : null;

    // What Loadout sent whole to a path of a memory card, and for a .bak to the name it is the older version of.
    private List<string> Wholes(string path, string consoleKey) => PcCopyException.Told<List<string>>(
        store, () => [.. store.Wholes(consoleKey, path), .. BakOf(path) is { } file ? store.Wholes(consoleKey, file) : new HashSet<string>()]);

    // What was noted as part-written at a path of a memory card, and for a .bak at the name it is the older version of; without
    // what is known as whole, but for the proven ones, which tell a cut change also where a whole version was the same bytes.
    private HashSet<string> Parts(string path, string consoleKey, bool proven = false) => PcCopyException.Told(store, () =>
    {
        var parts = new HashSet<string>(store.Parts(consoleKey, path, proven), StringComparer.OrdinalIgnoreCase);
        if (BakOf(path) is { } file)
        {
            parts.UnionWith(store.Parts(consoleKey, file, proven));
        }

        if (!proven && parts.Count > 0)
        {
            parts.ExceptWith(Wholes(path, consoleKey));
        }

        return parts;
    });

    // The file a .bak is the older version of; null for any other name.
    private static string? BakOf(string path) => path.EndsWith(".bak", StringComparison.Ordinal) ? path[..^4] : null;

    internal static string OneSpelling(string ps2Path) => Place.Of(ps2Path) is { } at ? at.Place.PathOf(Wire(Unescaped(at.Inner)))
        : throw new ArgumentException($"\"{ps2Path}\" is no path on the PS2.", nameof(ps2Path));

    /// <summary>
    /// The folder on this PC with the copy of the file a change replaced, where that copy is there still; null for none, and where the
    /// records can't be read.
    /// </summary>
    internal string? FolderOfReplaced(FilesRecord record)
    {
        try
        {
            return record.Batch is null || record.OldSha256 is not { } old ? null
                : Batch(record.Batch)?.Files.FirstOrDefault(copy => string.Equals(copy.Sha256, old, StringComparison.OrdinalIgnoreCase) && HasSize(copy)) is { } copy
                    ? Path.GetDirectoryName(copy.File) : null;
        }
        catch (PcCopyException)
        {
            return null;
        }
    }

    /// <summary>
    /// The folder on this PC a find that is left has its files in: with the copy of the version before, or a folder's delete's copies, that
    /// folder's own; null for none, and where the records can't be read.
    /// </summary>
    internal string? FolderOf(FilesFind find)
    {
        if (find.Restore is null)
        {
            return find is { RestoresVersion: true, BakIsOld: false } ? FolderOfReplaced(find.Record) : null;
        }

        try
        {
            // The first file's folder, and up from it as far as the file is below what was deleted.
            var file = Batch(find.Restore.Batch)?.Files.FirstOrDefault(copy => copy.Ps2Path.StartsWith(find.Record.Ps2Path + "/", StringComparison.Ordinal) && HasSize(copy));
            var folder = Path.GetDirectoryName(file?.File);
            for (var below = file?.Ps2Path[(find.Record.Ps2Path.Length + 1)..].Count(c => c == '/') ?? 0; below > 0; below--)
            {
                folder = Path.GetDirectoryName(folder);
            }

            return folder;
        }
        catch (PcCopyException)
        {
            return null;
        }
    }

    /// <summary>What one job kept (<see cref="FileCopy.Batch"/>), its files whether they are still there or not; null for one that kept nothing.</summary>
    public PcCopyBatch? Batch(string batch) => PcCopyException.Told(store, () => store.Batch(batch));

    /// <summary>True while a copy's file holds the bytes it was kept with, by its SHA-256: it reads the whole file.</summary>
    public static bool StillWhole(FileCopy copy)
    {
        ArgumentNullException.ThrowIfNull(copy);
        try
        {
            using var file = new FileStream(copy.File, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan);
            return file.Length == copy.Size && string.Equals(Convert.ToHexString(SHA256.HashData(file)), copy.Sha256, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Deletes the unfinished copies a crash left, written last a day ago or longer, at the start of a job. Only files with a
    /// name Loadout gives those, which no copy gets (<see cref="WindowsName"/>), in the days' folders of the files backups
    /// folder as it is now, through no folder link, and none that is still open. Never throws.
    /// </summary>
    public void Sweep()
    {
        var before = clock.GetUtcNow().UtcDateTime - UnfinishedAge;
        try
        {
            foreach (var kind in Enum.GetNames<PcCopyKind>())
            {
                foreach (var day in Below(new DirectoryInfo(Path.Combine(Root(), kind))).Where(folder =>
                    DateTime.TryParseExact(folder.Name, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)))
                {
                    SweepFolder(day, before);
                }
            }
        }
        catch (PcCopyException)
        {
            // No folder to sweep.
        }
    }

    /// <summary>
    /// The name of a file or folder on the PS2 as a copy has it (<see cref="FileNames.ForWindows"/>), never one that ends as an
    /// unfinished copy's does: such a file would be taken for one.
    /// </summary>
    internal static string WindowsName(string latin1Name, ISet<string> taken)
    {
        var name = FileNames.ForWindows(latin1Name, taken);
        return name.EndsWith(BackupFiles.Partial, StringComparison.OrdinalIgnoreCase)
            ? FileNames.ForWindows(latin1Name.TrimEnd('.', ' ') + "_", taken)
            : name;
    }

    private const string DayFormat = "yyyy-MM-dd";

    private string Day() => clock.GetLocalNow().ToString(DayFormat, CultureInfo.InvariantCulture);

    private string Root()
    {
        var folder = root();
        return !string.IsNullOrWhiteSpace(folder) && Path.IsPathFullyQualified(folder) ? Path.GetFullPath(folder)
            : throw new PcCopyException("Loadout has no files backups folder on this PC. Choose one in Settings.", folder ?? string.Empty);
    }

    private FileCopy Keep(PcCopyFile file)
    {
        var target = file.Target;
        try
        {
            file.EnsureWhole();
            FlushToDisk(file.OnDisk);
            var at = Named(file);
            if (file.Modified is { } modified)
            {
                SetDate(file.OnDisk, modified);
            }

            // Its name and date: what the PS2 loses next must be found here after a power cut.
            FlushToDisk(file.OnDisk);
            var (written, created) = (File.GetLastWriteTimeUtc(file.OnDisk.SafeFileHandle), File.GetCreationTimeUtc(file.OnDisk.SafeFileHandle));

            var (path, sha256) = (target.Ps2Path(file.Relative), file.Sha256());
            if (IsPart(path, target.ConsoleKey, sha256))
            {
                KeepAsPart(path, target.ConsoleKey!, sha256);
            }

            // The last step that can fail: a file that goes leaves no record.
            var copy = PcCopyException.Told(store, () => store.AddCopy(
                new FileCopy(
                    0, target.Kind, path, target.ConsoleKey, at, file.Listed, sha256, file.Modified,
                    clock.GetLocalNow(), target.Batch, target.Mark),
                target.Place.Root,
                item: !target.IsFolder));
            target.Kept.Add(new PcKept(copy, written, created));
            if (!target.IsFolder)
            {
                target.Path = at;
            }

            file.Finish(delete: false);
            return copy;
        }
        catch (Exception ex)
        {
            var meant = file.Meant;
            file.Finish(delete: true);
            if (ex is IOException or UnauthorizedAccessException or PcCopyException)
            {
                throw PcCopyException.Of(ex, meant);
            }

            throw;
        }
    }

    // Gives a file written whole its name, or the first number of it that is free, and that path. Windows says what is taken,
    // in the one step that takes it, so nothing that came there meanwhile is written over.
    private static string Named(PcCopyFile file)
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (true)
        {
            var path = Path.Combine(file.Folder, WindowsName(file.Latin1Name, taken));
            if (PcFile.TryRename(file.OnDisk.SafeFileHandle, path))
            {
                return path;
            }
        }
    }

    private static void SetDate(FileStream file, DateTime modified)
    {
        try
        {
            File.SetLastWriteTimeUtc(file.SafeFileHandle, modified);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // The copy is whole without its date, which its record keeps.
        }
    }

    // The folder an item goes in, below the kind's and the day's: each name as Windows keeps it, or its first number that is no
    // file. With a list the folders are made, and those that weren't there are added to it.
    private string Above(string root, PcCopyKind kind, string day, string[] names, List<string>? made)
    {
        if (made is not null)
        {
            Directory.CreateDirectory(root);
        }

        var at = root;
        foreach (var fixedName in new[] { kind.ToString(), day })
        {
            at = Make(Path.Combine(at, fixedName));
        }

        foreach (var name in names)
        {
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string next;
            do
            {
                next = Path.Combine(at, WindowsName(name, taken));
            }
            while (File.Exists(next));
            at = Make(next);
        }

        return at;

        string Make(string folder)
        {
            if (made is not null)
            {
                if (MakesFolder(folder))
                {
                    made.Add(folder);
                }
                else if (File.Exists(folder))
                {
                    throw new PcCopyException(
                        $"There is a file called \"{Path.GetFileName(folder)}\" in the files backups folder, where Loadout needs a folder.", folder);
                }
            }

            return folder;
        }
    }

    // Makes and records a folder of a folder's copy under its name, or the first number of it nothing has.
    private string MakeFolder(PcCopyTarget target, string above, string latin1Name, string relative)
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string path;
        do
        {
            path = Path.Combine(above, WindowsName(latin1Name, taken));
        }
        while (!MakesFolder(path));
        target.Made.Add(path);
        try
        {
            target.Folders.Add((path, PcCopyException.Told(store, () => store.AddFolder(
                target.Kind, target.Ps2Path(relative), target.ConsoleKey, target.Mark, target.Batch, item: relative.Length == 0))));
        }
        catch (PcCopyException)
        {
            var isThere = true;
            RemoveFolder(path, ref isThere);
            target.Made.Remove(path);
            throw;
        }

        return path;
    }

    // The folder of a folder's copy the names lead to, each made when the copy hasn't it yet.
    private string FolderOf(PcCopyTarget target, string[] names)
    {
        var at = target.Top!;
        try
        {
            for (var i = 0; i < names.Length; i++)
            {
                if (!at.Folders.TryGetValue(names[i], out var next))
                {
                    next = new PcFolder(
                        MakeFolder(target, at.Path, names[i], Wire(names.Take(i + 1))), FileNames.Same(target.Place));
                    at.Folders.Add(names[i], next);
                }

                at = next;
            }

            return at.Path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw PcCopyException.Of(ex, at.Path);
        }
    }

    // Deletes a copy when it is still the file Loadout left.
    private bool TakeBack(PcKept kept, ref bool isThere) => Goes(
        () => DeletesFile(
            kept.Copy.File,
            file => RandomAccess.GetLength(file) == kept.Copy.Size
                && File.GetLastWriteTimeUtc(file) == kept.Written
                && File.GetCreationTimeUtc(file) == kept.Created),
        ref isThere);

    // The folders made for an item, the inner ones first; those with anything in them stay, and are given.
    private HashSet<string> RemoveMade(PcCopyTarget target, ref bool isThere)
    {
        var stay = new HashSet<string>(StringComparer.Ordinal);
        foreach (var folder in target.Made.AsEnumerable().Reverse())
        {
            if (!RemoveFolder(folder, ref isThere))
            {
                stay.Add(folder);
            }
        }

        target.Made.Clear();
        return stay;
    }

    // False when it holds something, or can't go now.
    private bool RemoveFolder(string folder, ref bool isThere) => Goes(
        () =>
        {
            DeletesFolder(folder);
            return true;
        },
        ref isThere);

    // False when it stays. isThere is false from the first try on that finds the drive gone, and nothing is tried any more.
    private static bool Goes(Func<bool> deletes, ref bool isThere)
    {
        if (!isThere)
        {
            return false;
        }

        try
        {
            return deletes();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            isThere = !PcFile.DriveGone(ex);
            return false;
        }
    }

    private static void SweepFolder(DirectoryInfo folder, DateTime before)
    {
        foreach (var inner in Below(folder))
        {
            SweepFolder(inner, before);
        }

        SweepFiles(folder, before);
    }

    /// <summary>
    /// Deletes a crash's unfinished copies as <see cref="Sweep"/> does in one folder a copy goes to, which may be any of the user's:
    /// the folders in it aren't looked at. Never throws.
    /// </summary>
    internal static void SweepOnly(string folder, DateTimeOffset now) => SweepFiles(new DirectoryInfo(folder), now.UtcDateTime - UnfinishedAge);

    private static void SweepFiles(DirectoryInfo folder, DateTime before)
    {
        List<FileInfo> left;
        try
        {
            left = [.. folder.EnumerateFiles("*" + BackupFiles.Partial).Where(file => IsUnfinished(file.Name) && file.LastWriteTimeUtc <= before)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        foreach (var file in left)
        {
            // One still written can't be opened so, and stays, for the next job.
            PcFile.TryDelete(file.FullName, FileShare.None, handle => File.GetLastWriteTimeUtc(handle) <= before);
        }
    }

    // A folder's folders, but for links to others; none for one that isn't there or can't be read.
    private static List<DirectoryInfo> Below(DirectoryInfo folder)
    {
        try
        {
            return folder.Exists ? [.. folder.EnumerateDirectories().Where(inner => inner.LinkTarget is null)] : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    // The name PcCopyFile writes under: 32 hex digits and the ending.
    private static bool IsUnfinished(string name) =>
        name.EndsWith(BackupFiles.Partial, StringComparison.Ordinal) && Guid.TryParseExact(name[..^BackupFiles.Partial.Length], "N", out _);

    private static bool HasSize(FileCopy copy)
    {
        try
        {
            var file = new FileInfo(copy.File);
            return file.Exists && file.Length == copy.Size;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void Usable(PcCopyTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.Dropped)
        {
            throw new InvalidOperationException("The item's copy was dropped.");
        }
    }

    // A path in a place as Loadout Bay takes it, in the one spelling the records keep.
    private static string Checked(Place place, string inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        return Place.Of(place.PathOf(inner)) is { } at && at.Place == place
            ? Wire(Unescaped(at.Inner))
            : throw new ArgumentException($"\"{inner}\" is no path on the PS2.", nameof(inner));
    }

    // The names of a path in a folder's copy.
    private static string[] CheckedIn(PcCopyTarget target, string relative)
    {
        ArgumentNullException.ThrowIfNull(relative);
        return !target.IsFolder ? throw new ArgumentException("The item is a file, with nothing in it.", nameof(relative))
            : BayWire.IsPath(target.Ps2Path(relative)) && Unescaped(relative) is { Length: > 0 } names ? names
            : throw new ArgumentException($"\"{relative}\" is no path in the item.", nameof(relative));
    }

    // Names as a path in the wire form, in the one spelling the records keep.
    private static string Wire(IEnumerable<string> names) => string.Join('/', names.Select(BayWire.EscapeName));

    internal static string[] Unescaped(string inner) => [.. inner.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(BayWire.UnescapeName)];

    // The names an item's path on this PC is made of below the day: its place, the folders it is in, and its own last.
    private static string[] Names(Place place, string inner) =>
    [
        place.Kind switch
        {
            PlaceKind.Stick => "USB stick",
            PlaceKind.Card1 => "Memory card 1",
            PlaceKind.Card2 => "Memory card 2",
            _ => place.Name,
        },
        .. Unescaped(inner),
    ];
}
