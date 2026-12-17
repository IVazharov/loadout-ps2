using System.Buffers.Binary;
using System.Collections.Concurrent;

namespace Loadout.Cards;

/// <summary>
/// A card image in a file on this PC: a PCSX2 card (<see cref="CardKind.Pcsx2File"/>), or, only read
/// (<paramref name="readOnly"/>), a whole-card backup. A change is made on a copy in memory (<see cref="McChange"/>), then
/// written once: to <c>&lt;path&gt;.loadout-new</c>, read back, the card's file checked to be as it was read and PCSX2 to be
/// still closed, then swapped in (<see cref="File.Replace(string, string, string?)"/>); anything that fails before the swap
/// leaves the card as it was and deletes the new file, and a new file left by a write cut short is deleted at the next read.
/// A card with ECC, as PCSX2 keeps one, also gets new checksum bytes in page 1 (<see cref="ChangeChecksum"/>), so a PCSX2
/// savestate from before ejects the card instead of writing its old copy over the change.
/// </summary>
/// <param name="path">The card's file.</param>
/// <param name="source">The card, as backups and card jobs name it.</param>
/// <param name="kind">What the card is.</param>
/// <param name="pcsx2Running">True while PCSX2 runs, which keeps the cards in its slots open: asked before a write and again before the swap.</param>
/// <param name="readOnly">True for a whole-card backup, which is never changed.</param>
public sealed class ImageFileCard(string path, CardSource source, CardKind kind, Func<bool> pcsx2Running, bool readOnly) : ICard
{
    // PCSX2's checksum: the first 8 bytes of page 1's data.
    private const int ChecksumAt = 0x210;

    private const string NotWritten = "The card's new file didn't read back as Loadout wrote it.";

    private const string ChangedMeanwhile = "The card's file changed while Loadout wrote its new copy.";

    // Windows' "the file is in use" errors, as HRESULTs.
    private const int SharingViolation = unchecked((int)0x80070020);
    private const int LockViolation = unchecked((int)0x80070021);

    // One read or change of a card file at a time in Loadout, whichever object reads it, as Pcsx2FolderCard's per-folder
    // gate: a read never deletes a write's new file between its read-back and the swap (H3).
    private static readonly ConcurrentDictionary<string, object> Gates = new(StringComparer.OrdinalIgnoreCase);

    public CardSource Source { get; } = source;

    public CardKind Kind { get; } = kind;

    /// <summary>The clock a format takes its time from.</summary>
    internal TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>True for a card in one of PCSX2's slots (<see cref="Pcsx2Card.InSlot"/>).</summary>
    public bool InSlot { get; init; }

    /// <summary>
    /// Whether PCSX2's settings put the card in one of its slots now (<see cref="Pcsx2Cards.InSlotNow"/>), asked at each read
    /// and again before and during each write, as they may change while PCSX2 runs; null takes <see cref="InSlot"/>.
    /// </summary>
    public Func<bool>? InSlotNow { get; init; }

    /// <summary>Called between a read's two reads of the card's file: tests change it there.</summary>
    internal Action? BetweenReads { get; init; }

    /// <summary>Called once a write's new file read back, before it takes the card's place: tests read the card there.</summary>
    internal Action? BeforeSwap { get; init; }

    private string NewFile => path + ".loadout-new";

    // This card file's gate in Gates.
    private object Gate => Gates.GetOrAdd(path, _ => new object());

    /// <summary>
    /// The card as its file holds it now; a new file a write left is deleted first, never while a write is under way (H3).
    /// While PCSX2 runs it is read, also as PCSX2 holds it open, and only read; a card in its slot (<see cref="InSlot"/>) is
    /// read twice then, and two reads that differ are one for now (<see cref="CardRead.ForNow"/>, H1), as PCSX2 wrote it
    /// meanwhile; two the same are the card as it is. A whole-card backup is only read; a card whose check fails too, and a
    /// multi-install only while <see cref="CardRules.MultiInstallWritable"/> is false (<see cref="CardImage.Read"/>). PCSX2's
    /// file of erased bytes is a card that isn't formatted (G15).
    /// </summary>
    public Task<CardRead> ReadAsync(CancellationToken ct) => Task.Run(Read, ct);

    /// <summary>
    /// The saves from the card's file as it is now, also while PCSX2 holds it open; while PCSX2 runs, a card in its slot whose
    /// two reads differ gives each save <see cref="CardTexts.Pcsx2WritingIt"/> (H1).
    /// </summary>
    public async Task ReadSavesAsync(IReadOnlyList<string> folders, Func<SaveRead, Task> eachSave, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(eachSave);
        var reads = await Task.Run(() => ReadSaves(folders), ct).ConfigureAwait(false);
        foreach (var read in reads)
        {
            ct.ThrowIfCancellationRequested();
            await eachSave(read).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The card's file as it is (<see cref="CardImage.Whole"/>), also while PCSX2 holds it open; nothing is reported, as it is
    /// read at once. While PCSX2 runs, a card in its slot whose two reads differ throws <see cref="IOException"/> with
    /// <see cref="CardTexts.Pcsx2WritingIt"/>, so no backup keeps a write PCSX2 hadn't finished (H1).
    /// </summary>
    public Task<WholeRead> ReadWholeAsPs2Async(IProgress<CardStep>? progress, CancellationToken ct) => Task.Run(
        () =>
        {
            lock (Gate)
            {
                return SteadyRead() is { } file ? CardImage.Whole(file) with { Sign = CardImage.Sign(file) } : throw new IOException(CardTexts.Pcsx2WritingIt);
            }
        },
        ct);

    /// <summary>
    /// Makes the changes in one write. Throws <see cref="NotSupportedException"/> for a whole-card backup, which is never
    /// changed; <see cref="CardChangedException"/> while PCSX2 runs (asked again just before the swap), for a card that is
    /// only read now or isn't as it was read (a deleted save not there, a written one there already), and when the file
    /// changed during the write; <see cref="CardNoRoomException"/> for a save that doesn't fit; <see cref="McChangeException"/>
    /// (an <see cref="InvalidOperationException"/>) for a change the card's format can't take (a save with a folder inside).
    /// Cancelling stops it only before the write starts.
    /// </summary>
    public Task ApplyAsync(IReadOnlyList<CardOp> ops, IProgress<CardStep>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ops);
        return Task.Run(() => Write(old => CardImage.Change(old, ops).Image, ct), ct);
    }

    /// <summary>
    /// Makes the card an empty one of the same size (<see cref="McChange.Format"/>), as <see cref="ApplyAsync"/> writes, when
    /// <see cref="CardRules.Format"/> allows it for the card as it is now; <paramref name="backupFile"/> isn't needed. Throws
    /// as <see cref="ApplyAsync"/> does: <see cref="NotSupportedException"/> for a whole-card backup,
    /// <see cref="CardChangedException"/> with the reason when the card can't be formatted now.
    /// </summary>
    public Task FormatAsync(string? backupFile, CancellationToken ct) => FormatAsync(backupFile, null, ct);

    /// <summary>As the other, only while the file is still the one <paramref name="sign"/> was made of (final review A's I1).</summary>
    public Task FormatAsync(string? backupFile, string? sign, CancellationToken ct) => Task.Run(() => Write(old => CardImage.Formatted(CardImage.Still(old, sign), Kind, Clock.GetUtcNow()), ct), ct);

    /// <summary>
    /// Changes PCSX2's checksum bytes in <paramref name="after"/> (8 bytes at 0x210, page 1's data, which the card driver
    /// doesn't read) as PCSX2 changes them for its own writes: every other 8-byte word of the file, as a 64-bit
    /// little-endian number, XORed with the same word of <paramref name="before"/>, is XORed into them; when that comes to
    /// nothing, their lowest bit is flipped, so they change whatever was written. Nothing else changes.
    /// </summary>
    internal static void ChangeChecksum(byte[] before, byte[] after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        if (before.Length != after.Length || before.Length < ChecksumAt + sizeof(ulong))
        {
            throw new ArgumentException("A card's file before and after a change is the same size.", nameof(after));
        }

        var change = 0UL;
        for (var at = 0; at + sizeof(ulong) <= before.Length; at += sizeof(ulong))
        {
            if (at != ChecksumAt)
            {
                change ^= BinaryPrimitives.ReadUInt64LittleEndian(before.AsSpan(at)) ^ BinaryPrimitives.ReadUInt64LittleEndian(after.AsSpan(at));
            }
        }

        var checksum = after.AsSpan(ChecksumAt, sizeof(ulong));
        BinaryPrimitives.WriteUInt64LittleEndian(checksum, BinaryPrimitives.ReadUInt64LittleEndian(checksum) ^ (change == 0 ? 1UL : change));
    }

    private CardRead Read()
    {
        lock (Gate)
        {
            // A new file younger than an hour may be another Loadout's, writing this card now.
            if (!readOnly)
            {
                BackupFiles.TryDeleteLeft(NewFile, Clock.GetUtcNow());
            }

            // A backup is never changed; PCSX2 holding the card passes, so the lasting reasons of the card itself come before
            // it. PCSX2 holds only a card its settings put in a slot (the owner's call 7).
            var first = readOnly ? CardTexts.WholeBackup : null;
            var holds = Holds();
            var passing = holds ? CardTexts.Pcsx2Running : null;
            CardRead read;
            try
            {
                read = SteadyRead() is { } file
                    ? CardImage.Read(file, Kind, first, passing)
                    : CardImage.CantRead(CardTexts.Pcsx2WritingIt, first ?? passing) with { ForNow = true };
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                read = CardImage.CantRead(ex.Message, first ?? passing);
            }

            return read with { Pcsx2Holds = holds };
        }
    }

    // The saves for a copy from the card's file as it is now: each one's contents, or why it can't be copied.
    private IReadOnlyList<SaveRead> ReadSaves(IReadOnlyList<string> folders)
    {
        lock (Gate)
        {
            byte[]? file;
            try
            {
                file = SteadyRead();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // I1: Windows' common failures in Loadout's words, any other plainly (10c's Minor 6); Logs keeps Windows' own where
                // the job notes it.
                return [.. folders.Select(folder => SaveRead.CardFileUnread(folder, ex, Source.SentenceName))];
            }

            return file is null ? [.. folders.Select(folder => new SaveRead(folder, null, CardTexts.Pcsx2WritingIt))] : CardImage.ReadSaves(file, folders);
        }
    }

    // The card's file as it is, or null while PCSX2 writes it (H1): a card in PCSX2's slot is read twice while PCSX2 runs, as
    // a game may be saving into it in place, and stands only when both reads are the same, bytes and last-write time; any
    // other card is read once, as PCSX2 doesn't hold it.
    private byte[]? SteadyRead()
    {
        if (!Holds())
        {
            return CardImage.ReadShared(path);
        }

        var before = File.GetLastWriteTimeUtc(path);
        var first = CardImage.ReadShared(path);
        BetweenReads?.Invoke();
        var second = CardImage.ReadShared(path);
        return File.GetLastWriteTimeUtc(path) == before && first.AsSpan().SequenceEqual(second) ? second : null;
    }

    // True while PCSX2 holds the card: PCSX2 runs, and its settings put the card in a slot now (InSlotNow, else InSlot). A card
    // in no slot is read and changed while PCSX2 runs as when it is closed (the owner's call 7).
    private bool Holds() => pcsx2Running() && (InSlotNow?.Invoke() ?? InSlot);

    // The refusal of a write while PCSX2 holds the card: one read in no slot says it is in a slot now.
    private CardChangedException Refused() => new(InSlot ? CardTexts.Pcsx2Running : CardTexts.Pcsx2SlotNow) { Held = true };

    // True when another program has the card's file open, so it can't be opened for writing with no sharing; a file that
    // can't be opened for another reason is left to the swap's own failure.
    private static bool OpenElsewhere(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (IOException ex) when (ex.HResult is SharingViolation or LockViolation)
        {
            return true;
        }
    }

    // The card's file changed by change, written once as the class says, holding the card's gate throughout, so no read of
    // it deletes the new file between its read-back and the swap (H3).
    private void Write(Func<byte[], byte[]> change, CancellationToken ct)
    {
        if (readOnly)
        {
            throw new NotSupportedException(CardTexts.WholeBackup);
        }

        if (Holds())
        {
            throw Refused();
        }

        lock (Gate)
        {
            var old = CardImage.ReadForChange(path);
            var changed = change(old);
            if (McSuperblock.SizeOf(changed.Length).Ecc)
            {
                ChangeChecksum(old, changed);
            }

            ct.ThrowIfCancellationRequested();
            try
            {
                File.Delete(NewFile);
                using (var stream = new FileStream(NewFile, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(changed);
                    stream.Flush(flushToDisk: true);
                }

                if (!File.ReadAllBytes(NewFile).AsSpan().SequenceEqual(changed))
                {
                    throw new IOException(NotWritten);
                }

                if (Holds())
                {
                    throw Refused();
                }

                if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(old))
                {
                    throw new CardChangedException(ChangedMeanwhile);
                }

                // A card in no slot, changed while PCSX2 runs (call 7): never while another program has its file open.
                if (pcsx2Running() && OpenElsewhere(path))
                {
                    throw new CardChangedException(CardTexts.CardFileOpen) { Held = true };
                }

                BeforeSwap?.Invoke();
                File.Replace(NewFile, path, destinationBackupFileName: null);
            }
            finally
            {
                BackupFiles.TryDelete(NewFile);
            }
        }
    }
}
