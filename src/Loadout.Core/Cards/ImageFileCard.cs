using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// A card image in a file on this PC: a PCSX2 card (<see cref="CardKind.Pcsx2File"/>), or, only read
/// (<paramref name="readOnly"/>), a whole-card backup. A change is made on a copy in memory (<see cref="McChange"/>), then
/// written once: to <c>&lt;path&gt;.loadout-new</c>, read back, the card's file checked to be as it was read and PCSX2 to be
/// still closed, then swapped in (<see cref="File.Replace(string, string, string?)"/>), the old file kept beside it until the
/// new one has the card's name; anything that fails before the swap leaves the card as it was and deletes the new file, and a
/// new file left by a write cut short is deleted at the next read. After a swap that fails, the old and the new file
/// are deleted only once the file under the card's name holds one of the two (<see cref="AfterFailedSwap"/>).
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

    // The old files good writes left because another program had them open, each with the time it was written last, as another
    // Loadout may give its name to a file of its own once it is gone.
    private static readonly ConcurrentDictionary<string, DateTime> NotNeeded = new(StringComparer.OrdinalIgnoreCase);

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

    /// <summary>
    /// Puts a write's new file (the first path) in the card's place (the second), the old file under the third name. With no
    /// name for it, Windows may delete the card and then fail to give the new file its name (ERROR_UNABLE_TO_MOVE_REPLACEMENT).
    /// Windows writes the whole new file to the disk as it does, so most tests, whose card lives a moment, move it there instead.
    /// </summary>
    internal Action<string, string, string> Swap { get; set; } = (file, card, old) => File.Replace(file, card, old);

    private string NewFile => path + ".loadout-new";

    // The end of the old file's name while a write swaps the new one in; "Mcd001.ps2.loadout-old".
    private const string OldEnd = ".loadout-old";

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

    /// <summary>As the other, only while the file is still the one <paramref name="sign"/> was made of.</summary>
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
            if (!readOnly && File.Exists(path))
            {
                BackupFiles.TryDeleteLeft(NewFile, Clock.GetUtcNow());
                DeleteOldFiles();
            }

            // A backup is never changed; PCSX2 holding the card passes, so the lasting reasons of the card itself come before
            // it. PCSX2 holds only a card its settings put in a slot.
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
    // in no slot is read and changed while PCSX2 runs as when it is closed.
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
            string? kept = null;
            var put = false;
            try
            {
                File.Delete(NewFile);
                using (var stream = new FileStream(NewFile, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(changed);
                    DiskFlush.ToDisk(stream);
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
                kept = FreeOldFile();
                NotNeeded.TryRemove(kept, out _);
                Swap(NewFile, path, kept);
                put = true;
            }
            catch (Exception ex) when (kept is not null && ex is IOException or UnauthorizedAccessException)
            {
                if (AfterFailedSwap(kept, old, changed, ex))
                {
                    return;
                }

                throw;
            }
            finally
            {
                if (put)
                {
                    BackupFiles.TryDelete(NewFile);
                    if (!BackupFiles.TryDelete(kept!))
                    {
                        // Another program has it open: the next read of the card deletes it.
                        NotNeeded[kept!] = WrittenAt(kept!);
                    }
                }
                else if (kept is null && File.Exists(path))
                {
                    // Stopped before the swap: the card is as it was.
                    BackupFiles.TryDelete(NewFile);
                }
            }
        }
    }

    // After a swap that failed, by what the file under the card's name holds, never by its being there, as another program may
    // have made one: false with the old card there, so the write didn't happen; true with the new one, so it did. A name no
    // file has goes to the old card, else to the new one. Else the whole card stays beside it, and the error names its file.
    private bool AfterFailedSwap(string kept, byte[] old, byte[] changed, Exception why)
    {
        var there = Bytes(path);
        if (there is null && !File.Exists(path))
        {
            _ = TryMove(kept, path) || TryMove(NewFile, path);
            there = Bytes(path);
        }

        if (there is not null && (there.AsSpan().SequenceEqual(old) || there.AsSpan().SequenceEqual(changed)))
        {
            BackupFiles.TryDelete(NewFile);
            BackupFiles.TryDelete(kept);
            return !there.AsSpan().SequenceEqual(old);
        }

        if (File.Exists(path) && !File.Exists(kept))
        {
            // Windows moves the card to its old file's name before anything else, so with none there the card never left: another
            // program holds it, or a game saved to it just now. It stays as it is, and a later read deletes the new file.
            return false;
        }

        // A later read deletes a new file once a card is there again, as PCSX2 makes an empty one: it gets a name that stays.
        var whole = File.Exists(kept) || TryMove(NewFile, kept) ? kept : NewFile;
        throw new IOException(CardTexts.CardFileMoved(Path.GetFileName(path), whole, another: File.Exists(path)), why);
    }

    // A file's bytes, or null when it isn't there or can't be read.
    private static byte[]? Bytes(string file)
    {
        try
        {
            return CardImage.ReadShared(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // Deletes the old files left beside the card that nobody needs: one a good write of this run couldn't delete, and one that
    // holds the card as it is. Any other may be the only copy of a card, so it stays.
    private void DeleteOldFiles()
    {
        foreach (var file in OldFiles())
        {
            var known = NotNeeded.TryGetValue(file, out var written) && written == WrittenAt(file);
            if ((known || (Bytes(file) is { } left && Bytes(path) is { } own && left.AsSpan().SequenceEqual(own))) && BackupFiles.TryDelete(file))
            {
                NotNeeded.TryRemove(file, out _);
            }
        }
    }

    // The old files beside the card, as FreeOldFile names them, whichever numbers are gone.
    private List<string> OldFiles()
    {
        var full = Path.GetFullPath(path);
        try
        {
            return [.. Directory.EnumerateFiles(Path.GetDirectoryName(full)!, "*" + OldEnd)
                .Where(file => file.StartsWith(full, StringComparison.OrdinalIgnoreCase) && IsNumber(file.AsSpan(full.Length, file.Length - full.Length - OldEnd.Length)))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }

        // Nothing, or " (2)" and on.
        static bool IsNumber(ReadOnlySpan<char> text) =>
            text.IsEmpty || (text.StartsWith(" (") && text.EndsWith(")") && int.TryParse(text[2..^1], NumberStyles.None, CultureInfo.InvariantCulture, out _));
    }

    private static DateTime WrittenAt(string file)
    {
        try
        {
            return File.GetLastWriteTimeUtc(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return DateTime.MinValue;
        }
    }

    // A name beside the card for its old file that no file has, as one left there may be the only copy of a card.
    private string FreeOldFile() =>
        BackupFiles.FreePath(Path.GetDirectoryName(Path.GetFullPath(path))!, Path.GetFileName(path), OldEnd);

    private static bool TryMove(string from, string to)
    {
        try
        {
            File.Move(from, to, overwrite: false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
