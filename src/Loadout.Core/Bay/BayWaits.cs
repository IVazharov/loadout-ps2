namespace Loadout.Bay;

/// <summary>
/// How long Loadout waits for Loadout Bay's answer to a change, so that a slow one isn't taken for a lost connection: the
/// figures in one place, each to change here alone. A memory card has no rename: Loadout Bay copies a file there to its new
/// name, before it answers. The console's card writes 45,000 bytes a second and reads 70,000.
/// </summary>
public static class BayWaits
{
    /// <summary>The wait for any answer, and what every other wait starts from.</summary>
    public static readonly TimeSpan Reply = TimeSpan.FromSeconds(30);

    /// <summary>
    /// For a chunk of a file on the hard disk that may have a bad sector: a drive may look for one for about 30 s, and ps2sdk's driver
    /// appears to ask it three times (read in its sources, not measured) before Loadout Bay answers with the error.
    /// </summary>
    public static readonly TimeSpan BadSector = TimeSpan.FromMinutes(3);

    /// <summary>
    /// For an answer while Loadout Bay may be making OPL's new partition: the disk's driver makes it in one call, which answers
    /// nothing until it is done.
    /// </summary>
    public static readonly TimeSpan OplMake = TimeSpan.FromSeconds(60);

    /// <summary>
    /// How long a connection may have nothing to send, whatever this PC is busy with, before it sends a HELLO: Loadout Bay closes one after
    /// 30 s without a request.
    /// </summary>
    public static readonly TimeSpan Silence = TimeSpan.FromSeconds(10);

    /// <summary>The bytes a second a memory card is taken to copy a file at: under half of what it does.</summary>
    public const int CardBytesPerSecond = 20_000;

    /// <summary>
    /// What each file and folder adds to a folder's delete in one go. On the USB stick PCSX2 deleted 2,000 files in 203 s, 4,000 in
    /// 866 s (0.22 s each, the slowest) and 10,000 in 1,393 s.
    /// </summary>
    public static readonly TimeSpan DeletedItem = TimeSpan.FromSeconds(0.5);

    /// <summary>
    /// The bytes a second one file's delete on the USB stick is taken to free: its clusters are taken out of both FATs a sector
    /// at a time, so a file of 4 GB takes some thousands of USB 1.1's transfers, the more the smaller the stick's clusters.
    /// Estimated, not measured; a hard disk's partition and a memory card free a file in one go.
    /// </summary>
    public const int StickFreedBytesPerSecond = 10_000_000;

    /// <summary>
    /// How long a connection says nothing before TCP asks whether the PS2 is still there (its keep-alive), then how long each
    /// probe waits, and how many go without an answer before it is given up: 45 s in all. A PS2 that is switched off never
    /// answers. One that is only busy does, as its network runs beside Loadout Bay's work, but a driver that holds the PS2's
    /// second processor for a while holds up its answer too, so many go unanswered before Loadout takes it for off.
    /// </summary>
    public static readonly TimeSpan FirstProbe = TimeSpan.FromSeconds(10);

    /// <summary>As <see cref="FirstProbe"/> says.</summary>
    public static readonly TimeSpan ProbeInterval = TimeSpan.FromSeconds(5);

    /// <summary>As <see cref="FirstProbe"/> says.</summary>
    public const int Probes = 7;

    /// <summary>
    /// For the commit of a file of <paramref name="size"/> bytes, in place of one of <paramref name="oldSize"/> (0 for none): a
    /// memory card copies the old one to its <c>.bak</c>, then the new one to its name.
    /// </summary>
    public static TimeSpan Commit(string path, long size, long oldSize) => Copying(path, size + oldSize);

    /// <summary>For the rename of a file of <paramref name="size"/> bytes.</summary>
    public static TimeSpan Rename(string path, long size) => Copying(path, size);

    /// <summary>
    /// For the rename of a folder: Loadout Bay looks through all in it first, to judge it, and answers once. 500 files on the USB
    /// stick took 0.4 s; a listing there of 10,000 takes a minute. A PS2 that is off is found by the probes long before.
    /// </summary>
    public static readonly TimeSpan RenameFolder = TimeSpan.FromMinutes(10);

    /// <summary>
    /// For a new Loadout Bay that saves itself (ELF_SAVE): it writes and reads back its whole file, about 5 MB, and on a full USB stick its driver reads
    /// the whole FAT, up to 16 MB at 0.4 to 0.5 MB/s, for a free place and to count the free room, up to four times. A PS2 that
    /// is off is found by the probes long before.
    /// </summary>
    public static readonly TimeSpan SaveElf = TimeSpan.FromMinutes(10);

    /// <summary>
    /// For one answer of a delete in steps, however many files the folder holds: Loadout Bay answers within some seconds, once the
    /// one file it is at is gone. That may be a file of up to <paramref name="biggestFile"/> bytes on the USB stick, or on a memory
    /// card a launcher's file, no bigger than a card of 8 MB, copied to its <c>.bak</c>. The deletes take up to 10 seconds, and on
    /// the stick the reads of a folder of many thousands of files some more, so there it is never less than
    /// <see cref="StickStepLeast"/>, however small the biggest file.
    /// </summary>
    public static TimeSpan DeleteStep(string path, long biggestFile)
    {
        var wait = DeleteFile(path, biggestFile) + Copying(path, 8 << 20) - Reply;
        return path.StartsWith("mass", StringComparison.OrdinalIgnoreCase) && wait < StickStepLeast ? StickStepLeast : wait;
    }

    /// <summary>The least one answer of a delete in steps is waited for on the USB stick.</summary>
    internal static readonly TimeSpan StickStepLeast = TimeSpan.FromSeconds(90);

    /// <summary>
    /// For the one answer of a Loadout Bay before 0.12.0-dev.300, which deletes a folder in one go: a delete of a file, or of a
    /// folder with <paramref name="items"/> files and folders in it, of which
    /// <paramref name="keptBytes"/> bytes are files kept as <c>.bak</c>.
    /// </summary>
    public static TimeSpan Delete(string path, long items, long keptBytes) => Copying(path, keptBytes) + (items * DeletedItem);

    /// <summary>For a read of a file in <paramref name="place"/>: on the hard disk its driver may try a bad spot for minutes; null for the usual.</summary>
    internal static TimeSpan? Read(Files.Place place) => place.Kind == Files.PlaceKind.Partition ? BadSector : null;

    /// <summary>For the delete of one file of <paramref name="size"/> bytes, nothing of it kept.</summary>
    public static TimeSpan DeleteFile(string path, long size)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentOutOfRangeException.ThrowIfNegative(size);
        return path.StartsWith("mass", StringComparison.OrdinalIgnoreCase) ? Reply + TimeSpan.FromSeconds((double)size / StickFreedBytesPerSecond) : Reply;
    }

    // The wait for a change that copies so many bytes where the path is on a memory card.
    private static TimeSpan Copying(string path, long bytes)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        return path.StartsWith("mc", StringComparison.OrdinalIgnoreCase) ? Reply + TimeSpan.FromSeconds((double)bytes / CardBytesPerSecond) : Reply;
    }
}
