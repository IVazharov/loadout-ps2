using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Loadout.Images.Zso;
using Loadout.Persistence;
using Microsoft.Win32.SafeHandles;

namespace Loadout.Drives;

/// <summary>A ZSO written to a drive: the SHA-1 of the image it holds, and its size.</summary>
public sealed record ZsoWritten(string ImageSha1, long FileBytes);

/// <summary>A ZSO would be larger than the drive holds in one file, so its writing stopped.</summary>
public sealed class ZsoTooLargeException : Exception
{
    public ZsoTooLargeException()
    {
    }

    public ZsoTooLargeException(string message)
        : base(message)
    {
    }

    public ZsoTooLargeException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public ZsoTooLargeException(long fileMax, long imageBytesRead)
        : base("Compressed as ZSO, it is still larger than the " + fileMax + " bytes the drive holds in one file.")
    {
        FileMax = fileMax;
        ImageBytesRead = imageBytesRead;
    }

    /// <summary>The largest file the drive holds.</summary>
    public long FileMax { get; }

    /// <summary>How much of the image had been read when the ZSO reached that size.</summary>
    public long ImageBytesRead { get; }
}

/// <summary>
/// Writes a file to a drive so that what the progress says is on the drive: the whole size is reserved first (one run of
/// clusters, which OPL and NHDDL need), then 8 MiB pieces go straight to the device, past Windows' cache, the last one
/// padded to whole sectors and the file cut back to its size. The copy is read back the same way, from the device.
/// Measured: reserving is instant on FAT32 and exFAT and gives one run.
/// </summary>
public static class DriveFileWriter
{
    /// <summary>How much is written or read at a time.</summary>
    public const int PieceBytes = 8 << 20;

    // Unbuffered writes are whole sectors; 4096 covers drives with 512- and 4096-byte sectors.
    private const int SectorBytes = 4096;
    private const FileOptions NoBuffering = (FileOptions)0x20000000;

    /// <summary>
    /// Writes exactly <paramref name="length"/> bytes of <paramref name="source"/> to <paramref name="path"/> (created or
    /// replaced), reporting the bytes written. Returns the SHA-1 of what was written.
    /// </summary>
    /// <exception cref="EndOfStreamException">The source ends before <paramref name="length"/> bytes.</exception>
    public static string Write(Stream source, string path, long length, IProgress<long>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        using (var handle = File.OpenHandle(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None, FileOptions.WriteThrough | NoBuffering))
        {
            RandomAccess.SetLength(handle, length);
            var buffer = new AlignedBuffer(PieceBytes);
            long written = 0;
            while (written < length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var want = (int)Math.Min(PieceBytes, length - written);
                var span = buffer.Span;
                var filled = 0;
                while (filled < want)
                {
                    var read = source.Read(span[filled..want]);
                    if (read == 0)
                    {
                        throw new EndOfStreamException("The image ended early.");
                    }

                    filled += read;
                }

                sha1.AppendData(span[..want]);
                var padded = (want + SectorBytes - 1) & ~(SectorBytes - 1);
                span[want..padded].Clear();
                RandomAccess.Write(handle, span[..padded], written);
                written += want;
                progress?.Report(written);
            }

            // The padding of the last piece is cut off.
            RandomAccess.SetLength(handle, length);
        }

        return Convert.ToHexString(sha1.GetHashAndReset()).ToLowerInvariant();
    }

    /// <summary>
    /// Writes <paramref name="imageBytes"/> of <paramref name="source"/> to <paramref name="path"/> as a ZSO for OPL 1.2
    /// (<see cref="ZsoFormat"/>): reserved first as large as it can get (one run of clusters), each sector encoded as LZ4 on
    /// several threads and kept as it is when that doesn't save 5%, written in order past Windows' cache after a gap for
    /// the header and index, which go in last; the file is then cut to its size. Reports the image's bytes read.
    /// </summary>
    /// <param name="fileMax">The largest file the drive holds (FAT32: 4 GB less one byte).</param>
    /// <exception cref="ZsoTooLargeException">The ZSO would be larger than <paramref name="fileMax"/>.</exception>
    /// <exception cref="EndOfStreamException">The source ends before <paramref name="imageBytes"/> bytes.</exception>
    public static ZsoWritten WriteZso(Stream source, string path, long imageBytes, long fileMax, IProgress<long>? progress, CancellationToken cancellationToken) =>
        WriteZso(source, path, imageBytes, fileMax, progress, align: null, cancellationToken);

    // With an alignment of the tests' choosing, as a small image would never need one.
    internal static ZsoWritten WriteZso(Stream source, string path, long imageBytes, long fileMax, IProgress<long>? progress, int? align, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (imageBytes <= 0 || imageBytes % ZsoFormat.BlockBytes != 0 || imageBytes / ZsoFormat.BlockBytes >= int.MaxValue / 4)
        {
            throw new ArgumentOutOfRangeException(nameof(imageBytes), "A ZSO holds a whole number of 2048-byte sectors.");
        }

        var sectors = (int)(imageBytes / ZsoFormat.BlockBytes);
        var reserve = Math.Min(ZsoFormat.MostBytes(imageBytes), fileMax);
        var shift = align ?? ZsoFormat.AlignFor(reserve);
        var unit = (1L << shift) - 1;
        var headBytes = ZsoFormat.HeaderBytes + ZsoFormat.IndexBytes(imageBytes);
        var index = new uint[sectors + 1];
        var input = new byte[ZsoBatch * ZsoFormat.BlockBytes];
        var encoded = new byte[ZsoBatch * ZsoFormat.CompressedMax];
        var lengths = new int[ZsoBatch];
        var padding = new byte[1 << shift];
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2), CancellationToken = cancellationToken };
        using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        using var handle = File.OpenHandle(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None, FileOptions.WriteThrough | NoBuffering);
        RandomAccess.SetLength(handle, reserve);
        var output = new PieceWriter(handle, headBytes);
        var place = headBytes;
        for (var first = 0; first < sectors; first += ZsoBatch)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = Math.Min(ZsoBatch, sectors - first);
            source.ReadExactly(input, 0, count * ZsoFormat.BlockBytes);
            sha1.AppendData(input, 0, count * ZsoFormat.BlockBytes);
            Parallel.For(
                0,
                count,
                parallel,
                () => new Lz4BlockEncoder(ZsoFormat.BlockBytes),
                (i, _, encoder) =>
                {
                    lengths[i] = encoder.Encode(input.AsSpan(i * ZsoFormat.BlockBytes, ZsoFormat.BlockBytes), encoded.AsSpan(i * ZsoFormat.CompressedMax, ZsoFormat.CompressedMax));
                    return encoder;
                },
                _ => { });
            for (var i = 0; i < count; i++)
            {
                var gap = (int)(-place & unit);
                output.Append(padding.AsSpan(0, gap));
                place += gap;
                var kept = lengths[i] < 0;
                var bytes = kept ? input.AsSpan(i * ZsoFormat.BlockBytes, ZsoFormat.BlockBytes) : encoded.AsSpan(i * ZsoFormat.CompressedMax, lengths[i]);
                if (place + bytes.Length > reserve)
                {
                    throw new ZsoTooLargeException(fileMax, (long)(first + i) * ZsoFormat.BlockBytes);
                }

                index[first + i] = (uint)(place >> shift) | (kept ? ZsoFormat.Stored : 0);
                output.Append(bytes);
                place += bytes.Length;
            }

            progress?.Report((long)(first + count) * ZsoFormat.BlockBytes);
        }

        // The end's place is aligned too, so the last sector's size is exact.
        var end = (int)(-place & unit);
        output.Append(padding.AsSpan(0, end));
        place += end;
        if (place > reserve)
        {
            throw new ZsoTooLargeException(fileMax, imageBytes);
        }

        index[sectors] = (uint)(place >> shift);
        output.Finish();

        // The header and index, over the gap left for them, with the start of the data that shares their last sector.
        var head = new byte[(headBytes + SectorBytes - 1) & ~(long)(SectorBytes - 1)];
        ZsoFormat.WriteHeader(head, imageBytes, shift);
        for (var i = 0; i <= sectors; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(ZsoFormat.HeaderBytes + (i * 4)), index[i]);
        }

        if (output.SharedSector is { } shared)
        {
            var within = (int)(headBytes % SectorBytes);
            shared.AsSpan(within).CopyTo(head.AsSpan((int)headBytes));
        }

        output.WriteAt(head, 0);
        RandomAccess.SetLength(handle, place);
        return new ZsoWritten(Convert.ToHexString(sha1.GetHashAndReset()).ToLowerInvariant(), place);
    }

    /// <summary>
    /// Reads a ZSO back from the device, past Windows' cache, checking it as OPL reads it, and returns the SHA-1 of the
    /// image it holds, reporting the image's bytes read.
    /// </summary>
    /// <exception cref="InvalidDataException">The ZSO is damaged.</exception>
    public static string ReadBackZso(string path, IProgress<long>? progress, CancellationToken cancellationToken)
    {
        using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        using var file = new UnbufferedReader(path);
        using var image = new ZsoImageStream(file, leaveOpen: true);
        var buffer = new byte[PieceBytes];
        long done = 0;
        int read;
        while ((read = image.Read(buffer)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            sha1.AppendData(buffer.AsSpan(0, read));
            done += read;
            progress?.Report(done);
        }

        return Convert.ToHexString(sha1.GetHashAndReset()).ToLowerInvariant();
    }

    // Sectors encoded at a time.
    private const int ZsoBatch = 2048;

    /// <summary>Writes small contents (a memory card, artwork, settings) the same way.</summary>
    public static void WriteAll(string path, ReadOnlySpan<byte> content)
    {
        using var source = new MemoryStream(content.ToArray(), writable: false);
        Write(source, path, content.Length, null, CancellationToken.None);
    }

    /// <summary>
    /// Writes small contents under a name nothing reads (.part) until they are whole, then in place of any old file: a drive
    /// pulled out in the middle keeps no half memory card or artwork that is later taken for whole, and no half settings file in
    /// place of the old one.
    /// </summary>
    public static void WriteWhole(string path, ReadOnlySpan<byte> content)
    {
        try
        {
            WriteAll(path + ".part", content);
            PutInPlace.Move(path + ".part", path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try
            {
                File.Delete(path + ".part");
            }
            catch (Exception stuck) when (stuck is IOException or UnauthorizedAccessException)
            {
                // The drive is gone, or another program holds it: the next write of this name goes over it.
            }

            throw;
        }
    }

    /// <summary>Reads a file back from the device, past Windows' cache, and returns its SHA-1, reporting the bytes read.</summary>
    public static string ReadBack(string path, IProgress<long>? progress, CancellationToken cancellationToken)
    {
        using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, NoBuffering);
        var buffer = new AlignedBuffer(PieceBytes);
        long done = 0;
        int read;
        while ((read = RandomAccess.Read(handle, buffer.Span, done)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            sha1.AppendData(buffer.Span[..read]);
            done += read;
            progress?.Report(done);
        }

        return Convert.ToHexString(sha1.GetHashAndReset()).ToLowerInvariant();
    }

    /// <summary>
    /// How many runs of clusters the file is in (FSCTL_GET_RETRIEVAL_POINTERS): 1 when it is in one piece, 0 when empty.
    /// Null when the file system doesn't say.
    /// </summary>
    public static int? Runs(string path)
    {
        using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var input = new byte[8];
        var output = new byte[16 + (16 * 512)];
        while (true)
        {
            if (DeviceIoControl(handle, 0x00090073, input, input.Length, output, output.Length, out _, IntPtr.Zero))
            {
                return BitConverter.ToInt32(output, 0);
            }

            var error = Marshal.GetLastWin32Error();
            if (error == 38)
            {
                return 0; // ERROR_HANDLE_EOF: no clusters.
            }

            if (error == 234)
            {
                output = new byte[output.Length * 4]; // ERROR_MORE_DATA: more runs than fit.
                if (output.Length > (16 << 20))
                {
                    return null;
                }

                continue;
            }

            return null;
        }
    }

    /// <summary>
    /// Where on its volume a file's data begins (the first cluster of FSCTL_GET_RETRIEVAL_POINTERS); null for a file that isn't there or is
    /// empty, and when the file system doesn't say. Two names with one place share one data, as a rename cut short leaves them on FAT: deleting
    /// either then takes the other's data too.
    /// </summary>
    public static long? FirstCluster(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var output = new byte[16 + 16];
        if (!DeviceIoControl(handle, 0x00090073, new byte[8], 8, output, output.Length, out _, IntPtr.Zero) && Marshal.GetLastWin32Error() != 234)
        {
            return null;
        }

        // The first run: where the next one begins, then its cluster, -1 for none.
        return BitConverter.ToInt32(output, 0) > 0 && BitConverter.ToInt64(output, 24) is var cluster and >= 0 ? cluster : null;
    }

    /// <summary>
    /// Sends what Windows still holds for a drive to it: the volume, when Windows lets this user open it for writing,
    /// and each folder an install writes to (their entries: names, sizes). The games' data went straight to the drive.
    /// </summary>
    public static void Flush(string root)
    {
        ArgumentNullException.ThrowIfNull(root);
        var folders = InstallFolders.Select(folder => Path.Combine(root, folder)).Prepend(root);
        foreach (var folder in folders.Where(Directory.Exists))
        {
            using var handle = CreateFile(folder, GenericWrite, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics, IntPtr.Zero);
            if (!handle.IsInvalid)
            {
                FlushFileBuffers(handle);
            }
        }

        // A drive's root such as X:\ (not a simulated drive's folder): the volume itself.
        if (root.Length <= 3 && root.Length >= 2 && root[1] == ':')
        {
            using var volume = CreateFile(@"\\.\" + root[..2], GenericWrite, ShareAll, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
            if (!volume.IsInvalid)
            {
                FlushFileBuffers(volume);
            }
        }
    }

    // The folders an install writes to.
    private static readonly string[] InstallFolders = ["DVD", "CD", "ART", "VMC", "CFG", NhddlGameSettings.Folder, "neutrino", "APPS"];

    private const uint GenericWrite = 0x40000000;
    private const uint ShareAll = 0x7;
    private const uint OpenExisting = 3;
    private const uint BackupSemantics = 0x02000000;

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FlushFileBuffers(SafeFileHandle file);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputSize, byte[] output, int outputSize, out int returned, IntPtr overlapped);

    /// <summary>
    /// Writes a file in order from <c>start</c> on, past Windows' cache, in whole pieces at whole sectors: the bytes
    /// before <c>start</c> in its first sector are zeros until <see cref="WriteAt"/> writes them, and that sector's data
    /// is kept (<see cref="SharedSector"/>) for it.
    /// </summary>
    private sealed class PieceWriter
    {
        private readonly SafeFileHandle _handle;
        private readonly AlignedBuffer _buffer = new(PieceBytes);
        private readonly bool _startsInSector;
        private long _at;
        private int _filled;

        public PieceWriter(SafeFileHandle handle, long start)
        {
            _handle = handle;
            _at = start & ~(long)(SectorBytes - 1);
            _filled = (int)(start - _at);
            _startsInSector = _filled != 0;
            _buffer.Span[.._filled].Clear();
        }

        /// <summary>The first sector written, when <c>start</c> is inside it.</summary>
        public byte[]? SharedSector { get; private set; }

        public void Append(ReadOnlySpan<byte> bytes)
        {
            while (bytes.Length > 0)
            {
                var take = Math.Min(bytes.Length, PieceBytes - _filled);
                bytes[..take].CopyTo(_buffer.Span[_filled..]);
                _filled += take;
                bytes = bytes[take..];
                if (_filled == PieceBytes)
                {
                    Flush();
                }
            }
        }

        /// <summary>Writes what is left, padded to whole sectors.</summary>
        public void Finish()
        {
            if (_filled > 0)
            {
                Flush();
            }
        }

        /// <summary>Writes <paramref name="bytes"/>, whole sectors, at <paramref name="offset"/>, a sector's start.</summary>
        public void WriteAt(ReadOnlySpan<byte> bytes, long offset)
        {
            while (bytes.Length > 0)
            {
                var take = Math.Min(bytes.Length, PieceBytes);
                bytes[..take].CopyTo(_buffer.Span);
                RandomAccess.Write(_handle, _buffer.Span[..take], offset);
                offset += take;
                bytes = bytes[take..];
            }
        }

        private void Flush()
        {
            var padded = (_filled + SectorBytes - 1) & ~(SectorBytes - 1);
            _buffer.Span[_filled..padded].Clear();
            if (_startsInSector && SharedSector is null)
            {
                SharedSector = _buffer.Span[..SectorBytes].ToArray();
            }

            RandomAccess.Write(_handle, _buffer.Span[..padded], _at);
            _at += padded;
            _filled = 0;
        }
    }

    /// <summary>A file read in order from the device, past Windows' cache.</summary>
    private sealed class UnbufferedReader(string path) : Stream
    {
        private readonly SafeFileHandle _handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, NoBuffering);
        private readonly AlignedBuffer _buffer = new(PieceBytes);
        private long _next;
        private int _start;
        private int _end;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => _next - (_end - _start);
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (_start == _end)
            {
                _end = RandomAccess.Read(_handle, _buffer.Span, _next);
                _start = 0;
                _next += _end;
            }

            var take = Math.Min(buffer.Length, _end - _start);
            _buffer.Span.Slice(_start, take).CopyTo(buffer);
            _start += take;
            return take;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _handle.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// Memory aligned to a sector, as unbuffered reads and writes need: a window into an array on the pinned heap, which
    /// never moves.
    /// </summary>
    private sealed class AlignedBuffer
    {
        private readonly byte[] _array;
        private readonly int _offset;
        private readonly int _length;

        public AlignedBuffer(int length)
        {
            _array = GC.AllocateUninitializedArray<byte>(length + SectorBytes, pinned: true);
            var address = Marshal.UnsafeAddrOfPinnedArrayElement(_array, 0).ToInt64();
            _offset = (int)((SectorBytes - (address % SectorBytes)) % SectorBytes);
            _length = length;
        }

        public Span<byte> Span => _array.AsSpan(_offset, _length);
    }
}
