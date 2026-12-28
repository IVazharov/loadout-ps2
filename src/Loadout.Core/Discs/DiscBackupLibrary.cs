using System.Globalization;
using Loadout.Persistence;

namespace Loadout.Discs;

public enum DiscBackupResult
{
    /// <summary>Sectors are still missing; the copy can go on.</summary>
    Incomplete,

    /// <summary>Complete, but Redump's list could not be had yet.</summary>
    NotCheckedYet,

    MatchesRedump,

    DoesNotMatchRedump,

    NotInRedump,
}

/// <summary>How a copy is kept on the PC.</summary>
public enum DiscBackupFormat
{
    /// <summary>A DVD's 2048-byte sectors, as Redump keeps them.</summary>
    Iso,

    /// <summary>A CD's raw 2352-byte sectors and a cue sheet, as Redump keeps them.</summary>
    BinCue,

    /// <summary>Compressed as a chd, which reads back as the iso or the bin exactly.</summary>
    Chd,
}

/// <summary>
/// A copy whose conversion was under way, or waiting, when Loadout last closed: to a chd (<see cref="DiscBackupFormat.Chd"/>)
/// or back to an iso or a CD's bin and cue. An interim one is a new copy that was kept as an iso or bin only until its chd
/// was made.
/// </summary>
public sealed record PendingConversion(DiscBackup Backup, DiscBackupFormat To, bool Interim);

/// <summary>One backed-up disc as its files say.</summary>
public sealed record DiscBackup(
    DiscBackupFiles Files,
    DiscIdentity? Identity,
    long Sectors,
    long ReadSectors,
    int Cleanings,
    DiscBackupResult Result,
    DateTime ModifiedUtc)
{
    /// <summary>The copy's size: 2048 bytes a sector for a DVD, 2352 for a CD kept raw.</summary>
    public long Bytes => Sectors * (Files.IsCd ? 2352 : DiscSectors.Size);

    /// <summary>How the copy is kept: an .iso, a CD's .bin and .cue, or a .chd.</summary>
    public DiscBackupFormat Format { get; init; } = Files.IsCd ? DiscBackupFormat.BinCue : DiscBackupFormat.Iso;

    /// <summary>
    /// True when a copy that had begun has neither its chd nor a whole image any more, only its map: nothing of the disc is
    /// copied, whatever the map says, and backing it up starts from the beginning.
    /// </summary>
    public bool ImageGone { get; init; }

    /// <summary>What the copy takes on its drive: the chd, or the image (and a CD's cue).</summary>
    public long BytesOnDisk { get; init; }
}

/// <summary>
/// A copy that waited for Redump's list matches it and has its name there now, but the result couldn't be written, as on a full disk: it goes on
/// waiting, under that name.
/// </summary>
public sealed class CopyRenamedException(DiscBackup copy, Exception why) : IOException(why?.Message, why)
{
    /// <summary>The copy as it is now.</summary>
    public DiscBackup Copy { get; } = copy;
}

/// <summary>
/// The backups in a folder. The folder is the truth: each copy's map names its disc and says how far the copy got, and its
/// hashes file says what Redump's list made of it. Nothing about them is kept anywhere else.
/// </summary>
public static class DiscBackupLibrary
{
    private const string MapExtension = ".map";

    /// <summary>What a chd's pending mark holds when the user asked for the chd; an empty mark is an interim one.</summary>
    public const string ConvertMark = "convert";

    public static IReadOnlyList<DiscBackup> List(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        var backups = new List<DiscBackup>();
        foreach (var mapPath in Directory.EnumerateFiles(folder, "*" + MapExtension))
        {
            if (Read(new DiscBackupFiles(folder, Path.GetFileNameWithoutExtension(mapPath))) is { } backup)
            {
                backups.Add(backup);
            }
        }

        return [.. backups.OrderBy(b => b.Files.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>The backup whose files have this name, or null when its map is missing or can't be read.</summary>
    public static DiscBackup? Read(DiscBackupFiles files)
    {
        // A CD copy is a .bin with a .cue, or a chd that says it is a CD; the name alone doesn't say which.
        if (!files.IsCd && !File.Exists(files.Image)
            && (File.Exists((files with { IsCd = true }).Image) || File.Exists(files.Cue) || IsCdChd(files.Chd)))
        {
            files = files with { IsCd = true };
        }

        DiscCopyMap map;
        try
        {
            map = DiscCopyMap.Load(files.Map);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }

        var identity = DiscIdentity.TryParse(map.Identity, out var parsed) ? parsed : null;
        var image = new FileInfo(files.Image);

        // A chd is only ever given its name once it reads back the same, so it is the copy even while the image it
        // replaces waits to be removed; an image converted back from a chd likewise, while the chd waits.
        var chd = new FileInfo(files.Chd);
        var cue = new FileInfo(files.Cue);
        var chdIsTheCopy = files.ChdIsTheCopy();
        var gone = !chd.Exists && !files.HasWholeImage(map.Sectors);
        return new DiscBackup(
            files,
            identity,
            map.Sectors,
            gone ? 0 : map.ReadSectors,
            map.Cleanings,
            map.IsComplete && !gone ? ResultFrom(files.Hashes) : DiscBackupResult.Incomplete,
            chdIsTheCopy ? chd.LastWriteTimeUtc : image.Exists ? image.LastWriteTimeUtc : File.GetLastWriteTimeUtc(files.Map))
        {
            ImageGone = gone && map.ReadSectors > 0,
            Format = chdIsTheCopy ? DiscBackupFormat.Chd : files.IsCd ? DiscBackupFormat.BinCue : DiscBackupFormat.Iso,
            BytesOnDisk = chdIsTheCopy ? chd.Length : image.Exists ? image.Length + (files.IsCd && cue.Exists ? cue.Length : 0) : 0,
        };
    }

    /// <summary>
    /// The copies whose conversion was under way or waiting when Loadout last closed, oldest mark first: each has a mark
    /// that it is to become a chd (.chd.pending), or an iso or bin again (.iso.pending, .bin.pending). A file half written
    /// is removed by the caller; it is written again from the start.
    /// </summary>
    public static IReadOnlyList<PendingConversion> PendingConversions(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        var pending = new List<(DateTime Marked, PendingConversion Conversion)>();
        foreach (var mark in Directory.EnumerateFiles(folder, "*.pending"))
        {
            var file = Path.GetFileName(mark);
            var (suffix, to) = file.EndsWith(DiscBackupFiles.ChdExtension + ".pending", StringComparison.OrdinalIgnoreCase)
                ? (DiscBackupFiles.ChdExtension + ".pending", DiscBackupFormat.Chd)
                : file.EndsWith(DiscBackupFiles.ImageExtension + ".pending", StringComparison.OrdinalIgnoreCase)
                    ? (DiscBackupFiles.ImageExtension + ".pending", DiscBackupFormat.Iso)
                    : file.EndsWith(DiscBackupFiles.CdImageExtension + ".pending", StringComparison.OrdinalIgnoreCase)
                        ? (DiscBackupFiles.CdImageExtension + ".pending", DiscBackupFormat.BinCue)
                        : (string.Empty, DiscBackupFormat.Iso);
            if (suffix.Length == 0 || Read(new DiscBackupFiles(folder, file[..^suffix.Length])) is not { } backup)
            {
                continue;
            }

            var interim = to == DiscBackupFormat.Chd && !IsConvertMark(mark);
            pending.Add((File.GetLastWriteTimeUtc(mark), new PendingConversion(backup, to, interim)));
        }

        return [.. pending.OrderBy(p => p.Marked).Select(p => p.Conversion)];
    }

    private static bool IsConvertMark(string path)
    {
        try
        {
            return File.ReadAllText(path).Trim() == ConvertMark;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsCdChd(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            using var chd = Images.ChdFile.Open(path);
            return chd.Kind == Images.ChdImageKind.Cd;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// The backup of the same disc, if the folder has one: its newest copy, so a second copy that was stopped is the one
    /// to resume; a complete one first when they are as new, and one whose image is gone only when there is no other.
    /// </summary>
    public static DiscBackup? FindSameDisc(IEnumerable<DiscBackup> backups, DiscIdentity identity) =>
        backups
            .Where(b => b.Identity is { } known && known.IsSameDisc(identity))
            .OrderBy(b => b.ImageGone)
            .ThenByDescending(b => b.ModifiedUtc)
            .ThenBy(b => b.Result == DiscBackupResult.Incomplete)
            .FirstOrDefault();

    /// <summary>
    /// Ends a complete copy: hashes it, checks it against Redump's list when there is one, gives it Redump's name when it
    /// matches, and writes its hashes file. Returns the backup as it now is.
    /// </summary>
    public static async Task<DiscBackup> FinishAsync(DiscBackupFiles files, RedumpDat? redump, IProgress<long>? progress, CancellationToken cancellationToken)
    {
        DiscImageHashes hashes;
        await using (var image = new FileStream(files.Image, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, useAsync: true))
        {
            hashes = await DiscImageHashes.ComputeAsync(image, progress, cancellationToken).ConfigureAwait(false);
        }

        if (files.IsCd)
        {
            files.WriteCue(CdMode(files.Image));
        }

        return Record(files, hashes, redump);
    }

    /// <summary>
    /// Whether a copy only waits for Redump's list: complete, not checked, and with the hashes of its file. One whose check was stopped as it was
    /// hashed has none, and one whose file was changed since, as by a translation patched into it, has another file's: nothing is known of those.
    /// </summary>
    public static bool Waits(DiscBackup backup)
    {
        ArgumentNullException.ThrowIfNull(backup);
        return HashesToCheck(backup) is not null;
    }

    private static DiscImageHashes? HashesToCheck(DiscBackup backup) =>
        backup.Result == DiscBackupResult.NotCheckedYet && ReadHashes(backup.Files.Hashes) is { } hashes && IsAsHashed(backup.Files, hashes) ? hashes : null;

    // Whether the copy's file is still the one its hashes are of, as far as can be told without reading all of it: it is as long, and an iso or bin was
    // not written after them. A chd always is, as it is made from the copy later, and was compared with them then; one that was cut short, as by a copy
    // to another drive that stopped, lacks its map, which stands at its end.
    private static bool IsAsHashed(DiscBackupFiles files, DiscImageHashes hashes)
    {
        try
        {
            if (!files.ChdIsTheCopy())
            {
                return new FileInfo(files.Image) is var image && image.Length == hashes.Size && image.LastWriteTimeUtc <= File.GetLastWriteTimeUtc(files.Hashes);
            }

            using var chd = Images.ChdFile.Open(files.Chd);
            chd.ReadMap();
            using var read = Images.ChdImageStream.Open(chd);
            return read.Length == hashes.Size;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// An iso or bin was made again from the copy's chd, with the hashes the copy has: they are of this file from now on, though it was written after them.
    /// </summary>
    internal static void HashesAreOf(DiscBackupFiles files)
    {
        try
        {
            File.SetLastWriteTimeUtc(files.Hashes, File.GetLastWriteTimeUtc(files.Image));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Another program has them open: a copy that waits for Redump's list goes on waiting.
        }
    }

    /// <summary>
    /// Checks a complete copy that waited for Redump's list, from the hashes it has already. Null where it doesn't wait, and where it matches but can't
    /// take Redump's name now, as something goes by the one it has (<paramref name="mayRename"/>) or another program has one of its files open: then
    /// nothing is changed, and it waits for the next time. Throws <see cref="CopyRenamedException"/> where it has that name but the result couldn't be
    /// written, and an <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> where that is all that went wrong.
    /// </summary>
    public static DiscBackup? CheckLater(DiscBackup backup, RedumpDat redump, bool mayRename = true)
    {
        ArgumentNullException.ThrowIfNull(backup);
        ArgumentNullException.ThrowIfNull(redump);
        if (HashesToCheck(backup) is not { } hashes)
        {
            return null;
        }

        var files = backup.Files;
        var check = redump.Check(hashes.Size, hashes.Sha1);
        if (check is { Verdict: RedumpVerdict.Matches, Game: { } game } && DiscBackupFiles.NameFor(game) is var name
            && !string.Equals(name, files.Name, StringComparison.OrdinalIgnoreCase))
        {
            if (!mayRename)
            {
                return null;
            }

            try
            {
                files = files.RenameTo(name);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        try
        {
            return Write(files, hashes, check, redump.Version);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && files != backup.Files)
        {
            if (Read(files) is not { } renamed)
            {
                throw;
            }

            throw new CopyRenamedException(renamed, ex);
        }
    }

    private static DiscBackup Record(DiscBackupFiles files, DiscImageHashes hashes, RedumpDat? redump)
    {
        var check = redump?.Check(hashes.Size, hashes.Sha1);
        if (check is { Verdict: RedumpVerdict.Matches, Game: { } game })
        {
            try
            {
                files = files.RenameTo(DiscBackupFiles.NameFor(game));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Another program has one of its files open: the copy matches all the same, and keeps the name it has.
            }
        }

        return Write(files, hashes, check, redump?.Version);
    }

    private static DiscBackup Write(DiscBackupFiles files, DiscImageHashes hashes, RedumpCheck? check, string? version)
    {
        var temporary = files.Hashes + ".new";
        DiskFlush.WriteAllText(temporary, hashes.Format(Path.GetFileName(files.Image), check, version));
        PutInPlace.Move(temporary, files.Hashes);
        return Read(files) ?? throw new IOException($"The map of {files.Name} could not be read back.");
    }

    /// <summary>The mode of a raw CD copy's data sectors, from the header of its volume descriptor: 1 or 2 (PS2 CDs).</summary>
    internal static int CdMode(string bin)
    {
        using var file = File.OpenRead(bin);
        file.Position = (DiscSectors.VolumeDescriptor * 2352) + 15;
        return file.ReadByte() == 1 ? 1 : 2;
    }

    private static DiscBackupResult ResultFrom(string hashesPath)
    {
        string? line;
        try
        {
            line = File.ReadLines(hashesPath).FirstOrDefault(l => l.StartsWith("Redump: ", StringComparison.Ordinal));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return DiscBackupResult.NotCheckedYet;
        }

        return line switch
        {
            null => DiscBackupResult.NotCheckedYet,
            _ when line.StartsWith("Redump: matches", StringComparison.Ordinal) => DiscBackupResult.MatchesRedump,
            _ when line.StartsWith("Redump: doesn't match", StringComparison.Ordinal) => DiscBackupResult.DoesNotMatchRedump,
            _ when line.StartsWith("Redump: not in the list", StringComparison.Ordinal) => DiscBackupResult.NotInRedump,
            _ => DiscBackupResult.NotCheckedYet,
        };
    }

    internal static DiscImageHashes? ReadHashes(string path)
    {
        try
        {
            // The first line is the copy's file name; the fields follow.
            var fields = File.ReadLines(path)
                .Skip(1)
                .Select(l => l.Split(' ', 2, StringSplitOptions.TrimEntries))
                .Where(p => p.Length == 2)
                .GroupBy(p => p[0])
                .ToDictionary(g => g.Key, g => g.First()[1].Trim(), StringComparer.Ordinal);
            return fields.TryGetValue("Size", out var size) && long.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out var bytes)
                && fields.TryGetValue("CRC-32", out var crc) && fields.TryGetValue("MD5", out var md5) && fields.TryGetValue("SHA-1", out var sha1)
                ? new DiscImageHashes(bytes, crc, md5, sha1)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
