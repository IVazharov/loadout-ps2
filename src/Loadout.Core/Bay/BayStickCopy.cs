using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Loadout.Drives;
using Loadout.Persistence;

namespace Loadout.Bay;

/// <summary>How putting Loadout Bay on a stick ended.</summary>
public enum BayStickOutcome
{
    /// <summary>It is there, read back whole.</summary>
    Copied,

    /// <summary>The same file was there already: nothing was written.</summary>
    Already,

    Cancelled,

    WriteProtected,

    /// <summary>The stick is gone, or another one is at its letter.</summary>
    PulledOut,

    Full,

    /// <summary>It read back as something else.</summary>
    NotKept,

    /// <summary>Anything else, with Windows' own sentence.</summary>
    Failed,
}

/// <summary>How a copy ended, and for a failure Windows' own sentence, empty where it gave none.</summary>
public sealed record BayStickResult(BayStickOutcome Outcome, string Why = "")
{
    public bool IsThere => Outcome is BayStickOutcome.Copied or BayStickOutcome.Already;
}

/// <summary>
/// Puts loadout-bay.elf on a stick, in its root. The new file is written under a name of this PC's own and read back from the stick before the names
/// change: the old one becomes loadout-bay.elf.bak, as when Loadout Bay updates itself, and the new one takes its place. So whatever cuts it short,
/// loadout-bay.elf is a whole file or not there, and then the old one is the .bak; and a second try ends well. Nothing else on the stick changes.
/// </summary>
public static class BayStickCopy
{
    /// <summary>
    /// The PC's own name for the file until it is whole. Not .part, Loadout Bay's: after an update of the PS2's cut short, that name may share its data
    /// with loadout-bay.elf (docs/bay-protocol.md, "A rename cut on the stick").
    /// </summary>
    internal const string OwnName = BayUpgrade.HardDiskElfName + ".tmp";

    private const string Damaged =
        "two of Loadout Bay's files there share their data, as when a stick goes out during an update. "
        + "Let Windows repair it first: right-click it in File Explorer, then Properties, Tools, Check.";

    /// <summary>Copies the file; it waits for the stick, so off the window.</summary>
    /// <param name="chosen">The stick the person chose, by its letter and the volume in it: nothing is written to any other.</param>
    /// <param name="plugged">The drives plugged in, read as it is asked: before the first byte, and after a failure.</param>
    public static BayStickResult Run(DriveTarget chosen, Func<IReadOnlyList<DriveTarget>> plugged, ReadOnlyMemory<byte> elf, CancellationToken cancellationToken) =>
        Run(chosen, plugged, elf, new StickFiles(), cancellationToken);

    internal static BayStickResult Run(
        DriveTarget chosen, Func<IReadOnlyList<DriveTarget>> plugged, ReadOnlyMemory<byte> elf, StickFiles files, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(chosen);
        ArgumentNullException.ThrowIfNull(plugged);
        ArgumentNullException.ThrowIfNull(files);
        if (BayStick.Now(chosen, BayStick.Listed(plugged())) is null)
        {
            return new BayStickResult(BayStickOutcome.PulledOut);
        }

        var name = Path.Combine(chosen.Root, BayUpgrade.HardDiskElfName);
        var (old, own) = (name + ".bak", Path.Combine(chosen.Root, OwnName));
        var hash = Hash(elf.Span);
        var wrote = false;
        try
        {
            if (IsTheSame(files, name, elf.Length, hash))
            {
                return new BayStickResult(BayStickOutcome.Already);
            }

            // The two files that go here, the .bak before the last and what an earlier try left, may share their data with one that stays.
            if (files.ShareData(old, name) || files.ShareData(old, name + ".part") || files.ShareData(own, name) || files.ShareData(own, old))
            {
                return new BayStickResult(BayStickOutcome.Failed, Damaged);
            }

            cancellationToken.ThrowIfCancellationRequested();
            wrote = true;
            files.Write(own, elf, cancellationToken);
            if (files.ReadBack(own) != hash)
            {
                Remove(files, own);
                return new BayStickResult(BayStickOutcome.NotKept);
            }

            cancellationToken.ThrowIfCancellationRequested();
            TakeItsPlace(files, own, name, old);
            files.Flush(chosen.Root);

            // A stick that went before the last of it was on it takes nothing of the flush, which says nothing.
            return files.Length(name) == elf.Length ? new BayStickResult(BayStickOutcome.Copied) : new BayStickResult(BayStickOutcome.PulledOut);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            if (wrote)
            {
                Remove(files, own);
            }

            return ex is OperationCanceledException ? new BayStickResult(BayStickOutcome.Cancelled) : Of(ex, chosen, plugged);
        }
    }

    private static void TakeItsPlace(StickFiles files, string own, string name, string old)
    {
        var before = files.Length(name) is not null;
        if (before)
        {
            // A read-only .bak would stop this, and the PS2's next update.
            files.ClearReadOnly(old);
            files.Move(name, old);
        }

        try
        {
            files.Move(own, name);
        }
        catch (Exception ex) when (before && ex is IOException or UnauthorizedAccessException)
        {
            PutBack(files, old, name);
            throw;
        }

        try
        {
            files.ClearReadOnly(old);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The new one is in its place; a stick that is gone is seen next.
        }
    }

    // The old file gets its name again. Another program may hold it for a moment, such as a virus scanner.
    private static void PutBack(StickFiles files, string old, string name)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                files.Move(old, name);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(200);
            }
        }
    }

    private static bool IsTheSame(StickFiles files, string name, long bytes, string hash)
    {
        if (files.Length(name) != bytes)
        {
            return false;
        }

        try
        {
            return files.ReadBack(name) == hash;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // One that can't be read is replaced like any other.
            return false;
        }
    }

    private static void Remove(StickFiles files, string own)
    {
        try
        {
            files.Delete(own);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The stick is gone, most likely: the next try writes over it.
        }
    }

    private static BayStickResult Of(Exception failure, DriveTarget chosen, Func<IReadOnlyList<DriveTarget>> plugged)
    {
        // Windows' error number, where the exception has one.
        var code = (uint)failure.HResult >> 16 == 0x8007 ? failure.HResult & 0xFFFF : 0;
        var why = Sentence(code == 0 ? failure.Message : Marshal.GetPInvokeErrorMessage(code));
        return new BayStickResult(
            code switch
            {
                19 => BayStickOutcome.WriteProtected,
                39 or 112 => BayStickOutcome.Full,

                // Not ready; no such drive; no such device; the volume went under an open file; no medium, or another one; not connected; removed.
                15 or 21 or 55 or 433 or 1006 or 1110 or 1112 or 1167 or 1617 => BayStickOutcome.PulledOut,
                _ => BayStick.Now(chosen, plugged()) is null ? BayStickOutcome.PulledOut : BayStickOutcome.Failed,
            },
            why);
    }

    private static string Sentence(string text) => text.TrimEnd() is { Length: > 0 } said ? said.EndsWith('.') ? said : said + "." : "Windows gave no reason.";

    private static string Hash(ReadOnlySpan<byte> data)
    {
        // The same sum the drive's own writer and reader give: it tells a file that didn't keep, and secures nothing.
        using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        sha1.AppendData(data);
        return Convert.ToHexStringLower(sha1.GetHashAndReset());
    }

    /// <summary>What the copy does on the stick, one step at a time; the tests cut it short after each.</summary>
    internal class StickFiles
    {
        /// <summary>A file's size; null when it isn't there.</summary>
        public virtual long? Length(string path) => new FileInfo(path) is { Exists: true } file ? file.Length : null;

        /// <summary>Writes it past Windows' cache, in place of one of the same name.</summary>
        public virtual void Write(string path, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
        {
            using var source = new MemoryStream(content.ToArray(), writable: false);
            DriveFileWriter.Write(source, path, content.Length, null, cancellationToken);
        }

        /// <summary>The SHA-1 of what the stick itself holds.</summary>
        public virtual string ReadBack(string path) => DriveFileWriter.ReadBack(path, null, CancellationToken.None);

        /// <summary>Renames it, over one of the new name; tried again for a moment while another program has either open (<see cref="PutInPlace"/>).</summary>
        public virtual void Move(string from, string to) => PutInPlace.Move(from, to);

        public virtual void Delete(string path) => File.Delete(path);

        public virtual void ClearReadOnly(string path)
        {
            if (File.Exists(path) && File.GetAttributes(path) is var attributes && attributes.HasFlag(FileAttributes.ReadOnly))
            {
                File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
            }
        }

        /// <summary>Whether two names are of one file's data (<see cref="DriveFileWriter.FirstCluster"/>).</summary>
        public virtual bool ShareData(string one, string other) => DriveFileWriter.FirstCluster(one) is { } first && first == DriveFileWriter.FirstCluster(other);

        public virtual void Flush(string root) => DriveFileWriter.Flush(root);
    }
}
