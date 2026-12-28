using System.Buffers.Binary;
using System.Text;
using Loadout.Discs;

namespace Loadout.Archives;

/// <summary>A file or folder in a 7z archive, its path with <c>/</c> between folders.</summary>
public sealed record SevenZipEntry(string Name, bool IsDirectory, byte[] Data);

/// <summary>
/// Reads a small 7z archive in memory, after 7-Zip's <c>7zFormat.txt</c>: its header (packed or not), its blocks of
/// one coder each (stored, LZMA or LZMA2, as 7-Zip makes them for files that aren't programs for Windows), and every
/// file's and block's CRC. Archives made otherwise (filters such as BCJ, encryption, several coders in a block) are
/// refused with <see cref="NotSupportedException"/>; a path that would leave the folder it is unpacked into is refused
/// as damage.
/// </summary>
public static class SevenZipArchive
{
    /// <summary>The most an archive may unpack to.</summary>
    public const int MaxUnpackedBytes = 64 << 20;

    private const byte End = 0x00;
    private const byte Header = 0x01;
    private const byte ArchiveProperties = 0x02;
    private const byte MainStreamsInfo = 0x04;
    private const byte FilesInfo = 0x05;
    private const byte PackInfo = 0x06;
    private const byte UnpackInfo = 0x07;
    private const byte SubStreamsInfo = 0x08;
    private const byte Size = 0x09;
    private const byte Crc = 0x0A;
    private const byte Folder = 0x0B;
    private const byte CodersUnpackSize = 0x0C;
    private const byte NumUnpackStream = 0x0D;
    private const byte EmptyStream = 0x0E;
    private const byte EmptyFile = 0x0F;
    private const byte Name = 0x11;
    private const byte WinAttributes = 0x15;
    private const byte EncodedHeader = 0x17;

    private static ReadOnlySpan<byte> Signature => [(byte)'7', (byte)'z', 0xBC, 0xAF, 0x27, 0x1C];

    public static IReadOnlyList<SevenZipEntry> Read(byte[] archive)
    {
        ArgumentNullException.ThrowIfNull(archive);
        if (archive.Length < 32 || !archive.AsSpan(0, 6).SequenceEqual(Signature))
        {
            throw new InvalidDataException("This is not a 7z archive.");
        }

        if (CrcOf(archive.AsSpan(12, 20)) != BinaryPrimitives.ReadUInt32LittleEndian(archive.AsSpan(8)))
        {
            throw Damaged();
        }

        var nextOffset = BinaryPrimitives.ReadUInt64LittleEndian(archive.AsSpan(12));
        var nextSize = BinaryPrimitives.ReadUInt64LittleEndian(archive.AsSpan(20));
        var after = (ulong)archive.Length - 32;
        if (nextOffset > after || nextSize == 0 || nextSize > after - nextOffset)
        {
            throw Damaged();
        }

        var header = archive.AsSpan(32 + (int)nextOffset, (int)nextSize).ToArray();
        if (CrcOf(header) != BinaryPrimitives.ReadUInt32LittleEndian(archive.AsSpan(28)))
        {
            throw Damaged();
        }

        var reader = new Reader(header);
        var id = reader.Byte();
        if (id == EncodedHeader)
        {
            var packed = ReadStreamsInfo(reader);
            header = [.. packed.Folders.SelectMany((_, index) => Unpack(archive, packed, index))];
            reader = new Reader(header);
            id = reader.Byte();
        }

        if (id != Header)
        {
            throw Damaged();
        }

        return ReadHeader(archive, reader);
    }

    private static List<SevenZipEntry> ReadHeader(byte[] archive, Reader reader)
    {
        var id = reader.Byte();
        if (id == ArchiveProperties)
        {
            while (reader.Byte() != End)
            {
                reader.Skip(reader.Number());
            }

            id = reader.Byte();
        }

        var streams = new StreamsInfo();
        if (id == MainStreamsInfo)
        {
            streams = ReadStreamsInfo(reader);
            id = reader.Byte();
        }
        else if (id != FilesInfo && id != End)
        {
            throw new NotSupportedException("This 7z archive is made in a way Loadout can't unpack.");
        }

        var entries = new List<SevenZipEntry>();
        if (id != FilesInfo)
        {
            return entries;
        }

        var count = reader.Count();
        var names = new string[count];
        bool[]? emptyStream = null;
        bool[]? emptyFile = null;
        var attributes = new uint?[count];
        while (true)
        {
            var property = reader.Byte();
            if (property == End)
            {
                break;
            }

            var data = new Reader(reader.Bytes(reader.Count()));
            switch (property)
            {
                case EmptyStream:
                    emptyStream = data.Bits(count);
                    break;
                case EmptyFile:
                    emptyFile = data.Bits(emptyStream?.Count(empty => empty) ?? 0);
                    break;
                case Name:
                    if (data.Byte() != 0)
                    {
                        throw new NotSupportedException("This 7z archive is made in a way Loadout can't unpack.");
                    }

                    for (var index = 0; index < count; index++)
                    {
                        names[index] = data.Utf16String();
                    }

                    break;
                case WinAttributes:
                    var defined = data.Defined(count);
                    if (data.Byte() != 0)
                    {
                        throw new NotSupportedException("This 7z archive is made in a way Loadout can't unpack.");
                    }

                    for (var index = 0; index < count; index++)
                    {
                        attributes[index] = defined[index] ? data.UInt32() : null;
                    }

                    break;
            }
        }

        var unpacked = new byte[streams.Folders.Count][];
        var folder = 0;
        var inFolder = 0;
        var offset = 0;
        var emptyIndex = 0;
        for (var index = 0; index < count; index++)
        {
            var name = SafeName(names[index] ?? throw Damaged());
            if (emptyStream?[index] == true)
            {
                var isFile = emptyFile is not null && emptyFile[emptyIndex];
                emptyIndex++;
                var isDirectory = !isFile || (attributes[index] is { } attribute && (attribute & 0x10) != 0);
                entries.Add(new SevenZipEntry(name, isDirectory, []));
                continue;
            }

            while (folder < streams.Folders.Count && inFolder >= streams.Folders[folder].Streams)
            {
                folder++;
                inFolder = 0;
                offset = 0;
            }

            if (folder >= streams.Folders.Count)
            {
                throw Damaged();
            }

            unpacked[folder] ??= Unpack(archive, streams, folder);
            var stream = streams.Folders[folder].StreamSizes[inFolder];
            var bytes = unpacked[folder].AsSpan(offset, stream).ToArray();
            if (streams.Folders[folder].StreamCrcs[inFolder] is { } expected && CrcOf(bytes) != expected)
            {
                throw Damaged();
            }

            entries.Add(new SevenZipEntry(name, false, bytes));
            offset += stream;
            inFolder++;
        }

        return entries;
    }

    private static StreamsInfo ReadStreamsInfo(Reader reader)
    {
        var info = new StreamsInfo();
        while (true)
        {
            var id = reader.Byte();
            switch (id)
            {
                case End:
                    return info;
                case PackInfo:
                    info.PackPosition = reader.Number();
                    var packStreams = reader.Count();
                    while ((id = reader.Byte()) != End)
                    {
                        if (id == Size)
                        {
                            info.PackSizes = [.. Enumerable.Range(0, packStreams).Select(_ => reader.Number())];
                        }
                        else if (id == Crc)
                        {
                            reader.Digests(packStreams);
                        }
                        else
                        {
                            throw Damaged();
                        }
                    }

                    break;
                case UnpackInfo:
                    ReadUnpackInfo(reader, info);
                    break;
                case SubStreamsInfo:
                    ReadSubStreams(reader, info);
                    break;
                default:
                    throw Damaged();
            }
        }
    }

    private static void ReadUnpackInfo(Reader reader, StreamsInfo info)
    {
        if (reader.Byte() != Folder)
        {
            throw Damaged();
        }

        var folders = reader.Count();
        if (reader.Byte() != 0)
        {
            throw new NotSupportedException("This 7z archive is made in a way Loadout can't unpack.");
        }

        for (var index = 0; index < folders; index++)
        {
            if (reader.Number() != 1)
            {
                throw new NotSupportedException("This 7z archive uses several coders in a block, which Loadout can't unpack.");
            }

            var flags = reader.Byte();
            if ((flags & 0x80) != 0 || (flags & 0x10) != 0)
            {
                throw new NotSupportedException("This 7z archive uses a coder Loadout can't unpack.");
            }

            var coder = reader.Bytes(flags & 0x0F);
            var properties = (flags & 0x20) != 0 ? reader.Bytes(reader.Count()) : [];
            info.Folders.Add(new FolderInfo(coder, properties));
        }

        if (reader.Byte() != CodersUnpackSize)
        {
            throw Damaged();
        }

        foreach (var folder in info.Folders)
        {
            var size = reader.Number();
            if (size > MaxUnpackedBytes)
            {
                throw new InvalidDataException("This 7z archive unpacks to more than Loadout expects of it.");
            }

            folder.Size = (int)size;
            folder.StreamSizes = [folder.Size];
            folder.StreamCrcs = [null];
        }

        var id = reader.Byte();
        if (id == Crc)
        {
            var crcs = reader.Digests(info.Folders.Count);
            for (var index = 0; index < crcs.Length; index++)
            {
                info.Folders[index].Crc = crcs[index];
                info.Folders[index].StreamCrcs = [crcs[index]];
            }

            id = reader.Byte();
        }

        if (id != End)
        {
            throw Damaged();
        }

        if (info.Folders.Sum(folder => (long)folder.Size) > MaxUnpackedBytes)
        {
            throw new InvalidDataException("This 7z archive unpacks to more than Loadout expects of it.");
        }
    }

    private static void ReadSubStreams(Reader reader, StreamsInfo info)
    {
        var id = reader.Byte();
        if (id == NumUnpackStream)
        {
            foreach (var folder in info.Folders)
            {
                folder.Streams = reader.Count();
            }

            id = reader.Byte();
        }

        foreach (var folder in info.Folders)
        {
            if (folder.Streams == 0)
            {
                folder.StreamSizes = [];
                continue;
            }

            if (folder.Streams > 1 && id != Size)
            {
                throw Damaged();
            }

            var sizes = new int[folder.Streams];
            long sum = 0;
            for (var index = 0; index < folder.Streams - 1 && id == Size; index++)
            {
                var size = reader.Number();
                sum += (long)size;
                if (sum > folder.Size)
                {
                    throw Damaged();
                }

                sizes[index] = (int)size;
            }

            sizes[^1] = folder.Size - (int)sum;
            folder.StreamSizes = sizes;
            folder.StreamCrcs = folder.Streams == 1 && folder.Crc is { } crc ? [crc] : new uint?[folder.Streams];
        }

        if (id == Size)
        {
            id = reader.Byte();
        }

        if (id == Crc)
        {
            var unknown = info.Folders.Where(folder => !(folder.Streams == 1 && folder.Crc is not null)).ToList();
            var crcs = reader.Digests(unknown.Sum(folder => folder.Streams));
            var next = 0;
            foreach (var folder in unknown)
            {
                for (var index = 0; index < folder.Streams; index++)
                {
                    folder.StreamCrcs[index] = crcs[next++];
                }
            }

            id = reader.Byte();
        }

        if (id != End)
        {
            throw Damaged();
        }
    }

    private static byte[] Unpack(byte[] archive, StreamsInfo info, int index)
    {
        var folder = info.Folders[index];
        if (index >= info.PackSizes.Length)
        {
            throw Damaged();
        }

        var start = 32 + info.PackPosition;
        for (var before = 0; before < index; before++)
        {
            start += info.PackSizes[before];
        }

        var length = info.PackSizes[index];
        if (start > (ulong)archive.Length || length > (ulong)archive.Length - start)
        {
            throw Damaged();
        }

        var coder = Convert.ToHexString(folder.Coder);
        var output = coder switch
        {
            "00" => Stored(archive, (int)start, (int)length, folder.Size),
            "030101" => LzmaDecoder.DecodeLzma(folder.Properties, archive, (int)start, (int)length, folder.Size),
            "21" => LzmaDecoder.DecodeLzma2(archive, (int)start, (int)length, folder.Size),
            _ => throw new NotSupportedException("This 7z archive uses a coder Loadout can't unpack (" + coder + ")."),
        };
        if (folder.Crc is { } expected && CrcOf(output) != expected)
        {
            throw Damaged();
        }

        return output;
    }

    private static byte[] Stored(byte[] archive, int start, int length, int size) =>
        length == size ? archive.AsSpan(start, length).ToArray() : throw Damaged();

    private static string SafeName(string name)
    {
        var parts = name.Replace('\\', '/').Split('/');
        if (name.Length == 0 || parts.Any(part => part.Length == 0 || part is "." or ".." || part.Contains(':', StringComparison.Ordinal)))
        {
            throw Damaged();
        }

        return string.Join('/', parts);
    }

    private static uint CrcOf(ReadOnlySpan<byte> data) => Crc32Ieee.Finish(Crc32Ieee.Append(Crc32Ieee.Start, data));

    private static InvalidDataException Damaged() => new("The 7z archive is damaged.");

    private sealed class StreamsInfo
    {
        public ulong PackPosition { get; set; }

        public ulong[] PackSizes { get; set; } = [];

        public List<FolderInfo> Folders { get; } = [];
    }

    private sealed class FolderInfo(byte[] coder, byte[] properties)
    {
        public byte[] Coder { get; } = coder;

        public byte[] Properties { get; } = properties;

        public int Size { get; set; }

        public uint? Crc { get; set; }

        public int Streams { get; set; } = 1;

        public int[] StreamSizes { get; set; } = [];

        public uint?[] StreamCrcs { get; set; } = [];
    }

    private sealed class Reader(byte[] data)
    {
        private int _position;

        public byte Byte() => _position < data.Length ? data[_position++] : throw Damaged();

        public byte[] Bytes(int count)
        {
            if (count < 0 || count > data.Length - _position)
            {
                throw Damaged();
            }

            var bytes = data.AsSpan(_position, count).ToArray();
            _position += count;
            return bytes;
        }

        public void Skip(ulong count) => Bytes(count > int.MaxValue ? throw Damaged() : (int)count);

        public uint UInt32() => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));

        // 7z's variable-length number: the first byte's leading ones say how many bytes follow.
        public ulong Number()
        {
            var first = Byte();
            ulong value = 0;
            var mask = 0x80;
            for (var index = 0; index < 8; index++)
            {
                if ((first & mask) == 0)
                {
                    return value | ((ulong)(first & (mask - 1)) << (8 * index));
                }

                value |= (ulong)Byte() << (8 * index);
                mask >>= 1;
            }

            return value;
        }

        public int Count()
        {
            var value = Number();
            return value <= int.MaxValue / 2 ? (int)value : throw Damaged();
        }

        public bool[] Bits(int count)
        {
            var bits = new bool[count];
            var mask = 0;
            var current = 0;
            for (var index = 0; index < count; index++)
            {
                if (mask == 0)
                {
                    current = Byte();
                    mask = 0x80;
                }

                bits[index] = (current & mask) != 0;
                mask >>= 1;
            }

            return bits;
        }

        public bool[] Defined(int count) => Byte() != 0 ? Enumerable.Repeat(true, count).ToArray() : Bits(count);

        public uint?[] Digests(int count)
        {
            var defined = Defined(count);
            return [.. defined.Select(isDefined => isDefined ? UInt32() : (uint?)null)];
        }

        public string Utf16String()
        {
            var start = _position;
            while (true)
            {
                if (_position + 1 >= data.Length)
                {
                    throw Damaged();
                }

                if (data[_position] == 0 && data[_position + 1] == 0)
                {
                    var text = Encoding.Unicode.GetString(data, start, _position - start);
                    _position += 2;
                    return text;
                }

                _position += 2;
            }
        }
    }
}
