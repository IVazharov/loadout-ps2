using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Loadout.Drives;

/// <summary>A partition in a disk's table: where it starts, its size, and what its type says it is (empty when that says little).</summary>
public sealed record DiskPartition(long Offset, long Bytes, string Kind)
{
    /// <summary>True for the reserved partition Windows makes on GPT disks, which holds nothing of anybody's.</summary>
    public bool HoldsNothing { get; init; }
}

/// <summary>
/// A volume as Windows sees it: where it starts on the disk (null when Windows won't say), its size, its label and serial (empty
/// and 0 when it can't be read), and the drive letters (<c>E:\</c>) and folders it is reached through; none for a hidden one.
/// </summary>
public sealed record DiskVolume(long? Offset, long Bytes, string Label, uint Serial, bool Readable, IReadOnlyList<string> Mounts)
{
    public bool IsMounted => Mounts.Count > 0;

    public bool IsAt(string letter) => Mounts.Any(mount => string.Equals(mount.TrimEnd('\\'), letter.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// What Windows says of one volume before it is known whether it is on the disk asked about: its pieces, its disk's number (null
/// when not told), whether it is a CD or DVD drive's, and its letters and folders (null when they can't be had).
/// </summary>
public sealed record VolumeAnswer(
    string Name, IReadOnlyList<(int Disk, long Offset, long Bytes)> Extents, int? DiskNumber, bool IsDisc, IReadOnlyList<string>? Mounts);

/// <summary>
/// What a whole disk holds, as Prepare for PS2 must know before it erases it all: its size and sectors, the partitions in its
/// table, the volumes on it, and the volumes Windows didn't place on any disk, which may be on this one.
/// </summary>
public sealed record DiskContents(
    long DiskBytes,
    int SectorBytes,
    IReadOnlyList<DiskPartition> Partitions,
    IReadOnlyList<DiskVolume> Volumes,
    IReadOnlyList<DiskVolume> Unplaced)
{
    /// <summary>
    /// The ID in the disk's table (<see cref="DiskAnswers.TableId"/>): a card swapped in a reader for one of the same size and
    /// partitions differs by it, while the reader keeps its number and its handle.
    /// </summary>
    public string TableId { get; init; } = string.Empty;

    /// <summary>
    /// Sorts this PC's volumes: those with a piece on the disk, or known by its number alone, are on it; those Windows places
    /// elsewhere are left out; those it places nowhere are kept apart, as they may be on it. Null when a volume on the disk may have
    /// a letter Windows doesn't tell. <paramref name="inside"/> gives a volume's label and serial, null when it can't be read; it is
    /// asked only for the volumes kept.
    /// </summary>
    public static DiskContents? From(
        int disk, long diskBytes, int sectorBytes, string tableId, IReadOnlyList<DiskPartition> partitions, IEnumerable<VolumeAnswer> answers, Func<string, (string Label, uint Serial)?> inside)
    {
        ArgumentNullException.ThrowIfNull(answers);
        ArgumentNullException.ThrowIfNull(inside);
        var volumes = new List<DiskVolume>();
        var unplaced = new List<DiskVolume>();
        foreach (var answer in answers)
        {
            var here = answer.Extents.Where(extent => extent.Disk == disk).ToList();
            var known = answer.Extents.Count > 0 || answer.DiskNumber is not null || answer.IsDisc;
            if (known && here.Count == 0 && answer.DiskNumber != disk)
            {
                continue;
            }

            if (answer.Mounts is null && known)
            {
                return null;
            }

            var read = inside(answer.Name);
            var volume = new DiskVolume(
                here.Count > 0 ? here[0].Offset : null,
                here.Sum(extent => extent.Bytes),
                read?.Label ?? string.Empty,
                read?.Serial ?? 0,
                read is not null,
                answer.Mounts ?? []);
            (known ? volumes : unplaced).Add(volume);
        }

        return new DiskContents(diskBytes, sectorBytes, partitions, volumes, unplaced) { TableId = tableId };
    }

    /// <summary>
    /// The volumes a person reaches by a letter or a folder that Prepare would erase besides the one at <paramref name="letter"/>;
    /// one Windows can't read counts.
    /// </summary>
    public IReadOnlyList<DiskVolume> OthersThan(string letter)
    {
        ArgumentNullException.ThrowIfNull(letter);
        return [.. Volumes.Where(volume => volume.IsMounted && !volume.IsAt(letter))];
    }

    /// <summary>
    /// The volumes with a letter or folder that Windows places on no disk and that may be on this one: only while it has a partition
    /// no known volume is on.
    /// </summary>
    public IReadOnlyList<DiskVolume> MaybeHere(string letter)
    {
        ArgumentNullException.ThrowIfNull(letter);
        return Partitions.Any(partition => !partition.HoldsNothing && Volumes.All(volume => volume.Offset != partition.Offset))
            ? [.. Unplaced.Where(volume => volume.IsMounted && !volume.IsAt(letter))]
            : [];
    }

    /// <summary>The partitions no letter or folder shows, with their labels where Windows can read them.</summary>
    public IReadOnlyList<(DiskPartition Partition, string Label)> Hidden() =>
    [
        .. Partitions
            .Where(partition => !partition.HoldsNothing && !Volumes.Any(volume => volume.IsMounted && volume.Offset == partition.Offset))
            .Select(partition => (partition, Volumes.FirstOrDefault(volume => volume.Offset == partition.Offset)?.Label ?? string.Empty)),
    ];

    /// <summary>The bytes of the disk in no partition: free, or kept by a system whose partitions Windows doesn't know, as a PS2's.</summary>
    public long OutsidePartitions =>
        Math.Max(0, DiskBytes - Math.Max(Partitions.Sum(partition => partition.Bytes), Volumes.Sum(volume => volume.Bytes)));

    /// <summary>
    /// Tells these contents from others, for the process with admin rights to see that nothing changed since the question: the
    /// disk's size, its table's ID, its partitions, and each volume with a letter or folder and its serial. A hidden volume's serial is left out,
    /// as Windows tells it only with admin rights.
    /// </summary>
    public string Fingerprint() => Fingerprint(serials: true);

    /// <summary>The same without the serials, which Windows doesn't tell of a volume Loadout has locked.</summary>
    internal string FingerprintWithoutSerials() => Fingerprint(serials: false);

    private string Fingerprint(bool serials)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{DiskBytes} {SectorBytes} {TableId}\n");
        foreach (var partition in Partitions.OrderBy(partition => partition.Offset))
        {
            text.Append(CultureInfo.InvariantCulture, $"p {partition.Offset} {partition.Bytes}\n");
        }

        foreach (var line in Volumes.Where(volume => volume.IsMounted)
            .Select(volume => string.Create(CultureInfo.InvariantCulture, $"v {volume.Offset} {(serials ? volume.Serial : 0):X8} ")
                + string.Join('|', volume.Mounts.Select(mount => mount.ToUpperInvariant()).Order(StringComparer.Ordinal)))
            .Order(StringComparer.Ordinal))
        {
            text.Append(line).Append('\n');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..16];
    }
}

/// <summary>
/// The rules and words for what Prepare for PS2 may erase, held twice: before its question, and again by the Loadout with admin
/// rights right before it writes. It erases a whole disk, so it never runs while another volume a person can reach is on it.
/// </summary>
public static class PrepareCheck
{
    private const long Gigabyte = 1L << 30;

    /// <summary>What follows "X (F:) is" for a drive nothing can be written to, as the dialog that puts Loadout Bay on a stick says it.</summary>
    public const string WriteProtected = "write-protected. Slide the small switch on its side if it has one, or use another drive.";

    /// <summary>Why the disk can't be prepared, in a sentence without what to do about it; null when it can.</summary>
    public static string? Refusal(DiskContents? contents, string letter)
    {
        ArgumentNullException.ThrowIfNull(letter);
        if (contents is null)
        {
            return "Windows didn't say what else is on its disk, and Prepare for PS2 erases the whole disk.";
        }

        if (contents.OthersThan(letter) is { Count: > 0 } others)
        {
            return Names(others) + (others.Count == 1 ? " is" : " are") + " on the same disk as " + letter
                + ", and Prepare for PS2 erases the whole disk, so " + (others.Count == 1 ? "it" : "they") + " would be erased too.";
        }

        if (contents.MaybeHere(letter) is { Count: > 0 } unsure)
        {
            return Names(unsure) + " may be on the same disk as " + letter + ", as Windows doesn't say where "
                + (unsure.Count == 1 ? "it is" : "they are") + ", and Prepare for PS2 erases the whole disk.";
        }

        if (!contents.Volumes.Any(volume => volume.IsAt(letter)))
        {
            return "Windows no longer shows " + letter + " on its disk.";
        }

        return contents.SectorBytes == DiskLayout.SectorBytes
            ? null
            : string.Create(CultureInfo.InvariantCulture, $"Loadout prepares only drives with sectors of 512 bytes, and this one's have {contents.SectorBytes:N0}.");
    }

    /// <summary>What to do about a refusal: how the other volumes go, when they are why.</summary>
    public static string WhatToDo(DiskContents? contents, string letter)
    {
        ArgumentNullException.ThrowIfNull(letter);
        if (contents is null)
        {
            return "Unplug the drive, plug it in again, and try again.";
        }

        var others = contents.OthersThan(letter);
        if (others.Count == 0)
        {
            return contents.MaybeHere(letter) is { Count: > 0 } unsure
                ? "Unplug or close " + string.Join(" and ", unsure.Select(Place)) + " and prepare " + letter + " again. Or use another drive."
                : string.Empty;
        }

        // Disk Management lists a volume opened through a folder by its label, never by the folder.
        return "Copy what you want to keep from " + string.Join(" and ", others.Select(Place)) + " to another disk, then delete "
            + string.Join(" and ", others.Select(volume => Letter(volume)
                ?? "the volume " + (volume.Label.Length > 0 ? volume.Label + " (" + Size(volume.Bytes) + ")" : "of " + Size(volume.Bytes))))
            + " in Windows' Disk Management (right-click the Start button to find it) and prepare " + letter + " again. Or use another drive.";
    }

    /// <summary>
    /// What the question says goes besides the files on the drive's own volume: the partitions without a letter, and much room
    /// in no partition, where another system may keep its own, as a PS2 does. Empty when the volume is all there is.
    /// </summary>
    public static string AlsoErased(DiskContents contents)
    {
        ArgumentNullException.ThrowIfNull(contents);
        var hidden = contents.Hidden();
        var text = string.Empty;
        if (hidden.Count > 0)
        {
            var list = string.Join(", ", hidden.Select(entry =>
                (entry.Label.Length > 0 ? entry.Label + ", " : entry.Partition.Kind.Length > 0 ? entry.Partition.Kind + ", " : string.Empty) + Size(entry.Partition.Bytes))
                .Select(entry => "(" + entry + ")"));
            text = hidden.Count == 1
                ? " The disk's other partition " + list + ", which has no drive letter, is erased too."
                : string.Create(CultureInfo.InvariantCulture, $" The disk's {hidden.Count} other partitions {list}, which have no drive letter, are erased too.");
        }

        if (contents.OutsidePartitions >= Gigabyte)
        {
            // A sentence that stands by itself: the one before it may be what Windows can't read, and this is the one that warns of a PS2's own disk.
            text += " The rest of the disk is erased too, " + Size(contents.OutsidePartitions) + " in no partition Windows shows, with anything a PS2 or another system keeps there.";
        }

        return text;
    }

    /// <summary>The question's title: which drive (<paramref name="where"/>, its name and letter), and that it is erased.</summary>
    public static string Title(string where) => "Erase " + where + " and prepare it for the PS2?";

    /// <summary>
    /// The question's body: first that everything goes for good, with what there is, on the drive (<see cref="Deleted"/>) and elsewhere on its
    /// disk (<see cref="AlsoErased"/>); then, on a line of its own, what the drive becomes. <paramref name="asks"/> is whether Windows may still
    /// ask: not where Loadout has admin rights already, and then nothing comes after this question. A drive Windows can't read
    /// (<paramref name="bytes"/> 0) goes by its disk's size.
    /// </summary>
    public static string Body(DiskContents contents, int games, int cards, int? files, bool formatted, long bytes, bool asks)
    {
        ArgumentNullException.ThrowIfNull(contents);
        return Deleted(games, cards, files, formatted, bytes > 0 ? bytes : contents.DiskBytes) + AlsoErased(contents)
            + "\nThen it gets one partition, formatted as chosen below, as OPL and NHDDL read it." + (asks ? " Windows may ask for permission first." : string.Empty);
    }

    /// <summary>
    /// The size a person knows a drive by, for <see cref="Body"/>: its volume's, <paramref name="bytes"/>, or its partition's where that volume fills
    /// less than half of it. The small one Prepare leaves until Windows has formatted the drive (<see cref="DiskLayout"/>) says "31.9 MB" of a
    /// 64 GB stick, and who looks for that stick would take another. 0 where Windows gives none.
    /// </summary>
    public static long SizeOf(DiskContents contents, string letter, long bytes)
    {
        ArgumentNullException.ThrowIfNull(contents);
        var partition = contents.Volumes.FirstOrDefault(volume => volume.IsAt(letter))?.Bytes ?? 0;
        return bytes > 0 && bytes < partition / 2 ? partition : bytes;
    }

    /// <summary>
    /// What the question says goes from the drive's own volume; <paramref name="files"/> is null when they couldn't be counted, and
    /// <paramref name="bytes"/>, the drive's size, 0 where Windows gives none. The <paramref name="cards"/> OPL keeps for its games are named, with
    /// that nothing keeps their saves, as everywhere else Loadout copies those to this PC before it deletes them.
    /// </summary>
    public static string Deleted(int games, int cards, int? files, bool formatted, long bytes)
    {
        var gone = "Everything on " + (bytes > 0 ? "this " + Size(bytes) + " drive" : "it") + " is deleted for good";
        if (!formatted)
        {
            return gone + ". Windows can't read what is on it: it is new, damaged, or another system wrote it.";
        }

        List<string> named = [];
        if (games > 0)
        {
            named.Add(Count(games, "game"));
        }

        if (cards > 0)
        {
            named.Add(cards == 1 ? "1 memory card with its saves" : Count(cards, "memory card") + " with their saves");
        }

        var others = Math.Max((files ?? 0) - games - cards, 0);
        if (files is null && named.Count > 0)
        {
            named.Add("files Loadout couldn't count");
        }
        else if (files is > 0 && (named.Count == 0 || others > 0))
        {
            named.Add((files >= DriveFileCount.Most ? "at least " : string.Empty) + Count(others, named.Count > 0 ? "other file" : "file"));
        }

        return gone + (named.Count > 0 ? ": " + (named.Count == 1 ? named[0] : string.Join(", ", named.SkipLast(1)) + " and " + named[^1]) : files is null ? ". Loadout couldn't count its files" : ". It holds no files now")
            + "." + (cards > 0 ? " Loadout makes no copy first." : string.Empty);
    }

    private static string Count(int count, string what) =>
        count.ToString("N0", CultureInfo.InvariantCulture) + " " + what + (count == 1 ? string.Empty : "s");

    /// <summary>The volumes by letter or folder, each with its label and size: "F: (Photos, 812.00 GB)".</summary>
    public static string Names(IReadOnlyList<DiskVolume> volumes)
    {
        ArgumentNullException.ThrowIfNull(volumes);
        var names = volumes.Select(volume => Place(volume) + " (" + string.Join(", ", new[]
        {
            volume.Label,
            volume.Bytes > 0 ? Size(volume.Bytes) : string.Empty,
            volume.Readable ? string.Empty : "Windows can't read what is on it",
        }.Where(part => part.Length > 0)) + ")").Select(name => name.Replace(" ()", string.Empty, StringComparison.Ordinal)).ToList();
        return names.Count < 2 ? string.Concat(names) : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];
    }

    /// <summary>Why the work stops at a volume on the disk that couldn't be opened to lock it; null for one with no letter or folder.</summary>
    public static string? NotLocked(IReadOnlyList<string>? mounts) => mounts switch
    {
        null => "Windows didn't let Loadout lock a volume on the drive's disk.",
        [] => null,
        _ => "Windows didn't let Loadout lock " + mounts[0].TrimEnd('\\') + ".",
    };

    /// <summary>
    /// What the last look before the first write must still find, now that everything on the disk is locked: the same partitions,
    /// letters and folders. Null when it does.
    /// </summary>
    public static string? ChangedSince(DiskContents before, DiskContents? now, string letter)
    {
        ArgumentNullException.ThrowIfNull(before);
        return Refusal(now is null ? null : AsReadBefore(before, now), letter)
            ?? (now!.FingerprintWithoutSerials() == before.FingerprintWithoutSerials() ? null : "What is on the drive's disk changed just now.");
    }

    // Windows reads no volume that Loadout holds locked, and by the last look that is all of them. So each is named by what the look before the locks read,
    // and of one that wasn't there then it isn't said that Windows can't read it. For the words alone: what is refused stays as it is.
    private static DiskContents AsReadBefore(DiskContents before, DiskContents now) => now with
    {
        Volumes =
        [
            .. now.Volumes.Select(volume => volume.Readable ? volume
                : volume.Offset is { } at && before.Volumes.FirstOrDefault(was => was.Offset == at && was.Bytes == volume.Bytes) is { } was
                    ? volume with { Label = was.Label, Readable = was.Readable }
                    : volume with { Readable = true }),
        ],
    };

    private static string? Letter(DiskVolume volume) => volume.Mounts.FirstOrDefault(mount => mount.Length == 3)?.TrimEnd('\\');

    // A drive letter as F:, a folder as its path.
    private static string Place(DiskVolume volume) => Letter(volume) ?? volume.Mounts[0].TrimEnd('\\');

    private static string Size(long bytes) => bytes >= Gigabyte
        ? string.Create(CultureInfo.InvariantCulture, $"{bytes / (double)Gigabyte:0.00} GB")
        : string.Create(CultureInfo.InvariantCulture, $"{bytes / (double)(1L << 20):0.#} MB");
}

/// <summary>The steps of Prepare for PS2 over a disk's volumes, with Windows' part of each given.</summary>
internal static class PrepareSteps
{
    /// <summary>
    /// Locks each volume with <paramref name="lockOne"/>, which gives null for one it couldn't open: that ends the work, with nothing
    /// changed, when a person reaches the volume by a letter or folder, or when that can't be told.
    /// </summary>
    public static IReadOnlyDictionary<string, T> LockAll<T>(IEnumerable<string> volumes, Func<string, T?> lockOne, Func<string, IReadOnlyList<string>?> mounts)
        where T : class
    {
        var locked = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
        foreach (var volume in volumes)
        {
            if (lockOne(volume) is { } held)
            {
                locked[volume] = held;
            }
            else if (PrepareCheck.NotLocked(mounts(volume)) is { } why)
            {
                throw new PrepareException(why + " Nothing was changed.", true);
            }
        }

        return locked;
    }

    /// <summary>
    /// Writes to the disk with <paramref name="lay"/>. A write that fails ends the work, and says that nothing was changed where that is sure: the
    /// first one was refused whole, by a write-protected drive or by Windows. Any other may have written a part of itself.
    /// </summary>
    public static void Write(IDiskWriter disk, Action<IDiskWriter> lay)
    {
        const int WriteProtected = unchecked((int)0x80070013);
        ArgumentNullException.ThrowIfNull(lay);
        var writes = new CountedWrites(disk);
        try
        {
            lay(writes);
        }
        catch (IOException ex) when (writes.Done == 0 && ex.HResult == WriteProtected)
        {
            throw new PrepareException("it is " + PrepareCheck.WriteProtected + " Nothing was changed.", true);
        }
        catch (UnauthorizedAccessException ex) when (writes.Done == 0)
        {
            throw new PrepareException("Windows didn't let Loadout write to the drive: " + ex.Message + " Nothing was changed.", true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new PrepareException("Writing to the drive failed: " + ex.Message + " Prepare it again before using it.", false);
        }
    }

    // How many writes the disk took.
    private sealed class CountedWrites(IDiskWriter disk) : IDiskWriter
    {
        public int Done { get; private set; }

        public void Write(long offset, ReadOnlySpan<byte> data)
        {
            disk.Write(offset, data);
            Done++;
        }
    }

    /// <summary>
    /// The volume of the partition just made: at its start, on the disk of that number, and only while that disk has the signature
    /// just written, as another may have taken its number and the volume found is formatted next. Null when it isn't there yet.
    /// </summary>
    public static string? NewVolume(int disk, uint signature, Func<uint?> signatureNow, IEnumerable<string> volumes, Func<string, (int Disk, long Offset)?> place) =>
        signatureNow() == signature
            ? volumes.FirstOrDefault(volume => place(volume) == (disk, DiskLayout.PartitionStartSector * DiskLayout.SectorBytes))
            : null;
}

/// <summary>Windows' answers about a disk, taken apart: what DeviceIoControl writes into its buffers.</summary>
internal static class DiskAnswers
{
    private const int LayoutHeader = 48;
    private const int LayoutEntry = 144;
    private const int Gpt = 1;

    private static readonly Guid Reserved = new("e3c9e316-0b5c-4db8-817d-f92df00215ae");

    private static readonly Dictionary<Guid, string> GptKinds = new()
    {
        [new("c12a7328-f81f-11d2-ba4b-00a0c93ec93b")] = "EFI",
        [new("de94bba4-06d1-4d40-a16a-bfd50179d6ac")] = "recovery",
        [new("0fc63daf-8483-4772-8e79-3d69d8477de4")] = "Linux",
        [new("48465300-0000-11aa-aa11-00306543ecac")] = "Mac",
        [new("7c3457ef-0000-11aa-aa11-00306543ecac")] = "Mac",
    };

    /// <summary>
    /// DRIVE_LAYOUT_INFORMATION_EX: each partition with its number, hidden ones included; an extended partition, which only holds
    /// others, and an empty entry have none and are left out.
    /// </summary>
    public static IReadOnlyList<(int Number, DiskPartition Partition)> Layout(byte[] answer, int length)
    {
        var partitions = new List<(int, DiskPartition)>();
        if (length < LayoutHeader)
        {
            return partitions;
        }

        var count = BitConverter.ToInt32(answer, 4);
        for (var index = 0; index < count && LayoutHeader + ((index + 1) * LayoutEntry) <= length; index++)
        {
            var at = LayoutHeader + (index * LayoutEntry);
            var number = BitConverter.ToInt32(answer, at + 24);
            var bytes = BitConverter.ToInt64(answer, at + 16);
            if (number <= 0 || bytes <= 0)
            {
                continue;
            }

            var gpt = BitConverter.ToInt32(answer, at) == Gpt;
            var type = gpt ? new Guid(answer.AsSpan(at + 32, 16)) : Guid.Empty;
            var kind = gpt
                ? GptKinds.GetValueOrDefault(type, string.Empty)
                : answer[at + 32] switch { 0xEF => "EFI", 0x27 => "recovery", 0x82 or 0x83 or 0x8E => "Linux", 0xAF => "Mac", _ => string.Empty };
            partitions.Add((number, new DiskPartition(BitConverter.ToInt64(answer, at + 8), bytes, kind) { HoldsNothing = gpt && type == Reserved }));
        }

        return partitions;
    }

    /// <summary>The signature in an MBR disk's layout; null for another kind of table.</summary>
    public static uint? MbrSignature(byte[] answer, int length) =>
        length >= LayoutHeader && BitConverter.ToInt32(answer, 0) == 0 ? BitConverter.ToUInt32(answer, 8) : null;

    /// <summary>The ID of a disk's table: an MBR's signature, or a GPT's own ID; "none" without a table.</summary>
    public static string TableId(byte[] answer, int length) =>
        length < LayoutHeader ? "none"
        : MbrSignature(answer, length) is { } signature ? signature.ToString("X8", CultureInfo.InvariantCulture)
        : BitConverter.ToInt32(answer, 0) == Gpt ? new Guid(answer.AsSpan(8, 16)).ToString("N")
        : "none";

    /// <summary>VOLUME_DISK_EXTENTS: the disk, start and size of each piece of a volume.</summary>
    public static IReadOnlyList<(int Disk, long Offset, long Bytes)> Extents(byte[] answer, int length)
    {
        var extents = new List<(int, long, long)>();
        var count = length >= 4 ? BitConverter.ToInt32(answer, 0) : 0;
        for (var index = 0; index < count && 8 + ((index + 1) * 24) <= length; index++)
        {
            var at = 8 + (index * 24);
            extents.Add((BitConverter.ToInt32(answer, at), BitConverter.ToInt64(answer, at + 8), BitConverter.ToInt64(answer, at + 16)));
        }

        return extents;
    }

    /// <summary>STORAGE_DEVICE_NUMBER: the disk's number, or null for a CD or DVD drive, whose numbers count apart from disks'.</summary>
    public static int? DiskNumber(byte[] answer) =>
        BitConverter.ToInt32(answer, 0) is 0x02 or 0x33 ? null : BitConverter.ToInt32(answer, 4);

    /// <summary>DISK_GEOMETRY_EX: the disk's size and its sectors'.</summary>
    public static (long DiskBytes, int SectorBytes) Geometry(byte[] answer) => (BitConverter.ToInt64(answer, 24), BitConverter.ToInt32(answer, 20));
}
