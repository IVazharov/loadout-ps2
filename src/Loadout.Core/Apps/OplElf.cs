using System.Buffers.Binary;
using System.Text;
using Loadout.Archives;

namespace Loadout.Apps;

/// <summary>
/// What an OPL's ELF holds that tells which OPL it is (<see cref="OplElf.Read"/>): its version, OPL_VERSION as OPL's
/// Makefile builds it (<c>v1.1.0</c>, <c>v1.2.0-Beta-2271-b3a2199</c>, a fork's own), and whether it holds the strings
/// of two features: <c>enable_bdm_hdd</c>, the key of HDD (GPT/MBR), and <c>BdmIndex</c>, the theme element that came
/// with the new Default Menu numbering. <see cref="OplVersion.Of"/> tells what Loadout knows from them.
/// </summary>
public sealed record OplElfFacts(string Version, bool ReadsBdmHdd, bool HasBdmIndex);

/// <summary>
/// Reads an OPL's ELF for its <see cref="OplElfFacts"/>: packed as OPL's builds are, by ps2-packer with its default LZMA
/// packer (https://github.com/ps2dev/ps2-packer), or not packed, as OPL's VARIANTS are. A packed ELF has one PT_LOAD
/// holding the packed header { entry; section count }, each section's header { original size; zero bytes; address;
/// packed size } with its 5 LZMA property bytes and its stream, each at the next 4-byte boundary, and the stub, whose
/// signature ("LZMA") and pointer to that header stand 28 bytes before the entry; an older stub, whose entry is its
/// first byte, has the header at the PT_LOAD's start. ps2-packer before its commit dca7c50 wrote each original size
/// 1 to 5 bytes too big, so a stream may end early (<see cref="LzmaDecoder.DecodeLzmaUpTo"/>). Bounded for any file:
/// one larger than <see cref="MaxBytes"/>, counts or sizes that don't fit, another packer or a damaged stream give null;
/// the headers tried share one budget of <see cref="MaxBytes"/> decoded, only the first two that look like an older
/// stub's are tried, and the versions looked at end at the second one that differs.
/// </summary>
public static class OplElf
{
    /// <summary>The largest file read: the PS2's main memory, which an ELF has to fit in.</summary>
    public const int MaxBytes = 32 << 20;

    private const uint LzmaSignature = 0x414D5A4C;
    private const int MaxSegments = 64;
    private const int MaxSections = 16;
    private const int MaxImageBytes = 32 << 20;
    private const uint LowestAddress = 0x0008_0000;
    private const uint HighestAddress = 0x0200_0000;
    private const int MaxVersionLength = 65;

    // The PT_LOADs whose start looks like an older stub's packed header that are tried: ps2-packer writes the packed
    // data in its one PT_LOAD, or with -b in the second of two after the stub's, so a real file's header is at the start
    // of the first or the second PT_LOAD that looks packed.
    private const int MaxOlderHeaders = 2;

    // The "\0OPL/v" looked at in one part: OPL holds "OPL/" OPL_VERSION once (OPL_USER_AGENT, its network user agent),
    // so a few leave room for a build that holds it more often; past them more copies of one text tell nothing new.
    private const int MaxVersionMatches = 16;

    // ps2-packer's other packers' signatures: ZLIB, NULL, LZO1 and LZ4. OPL's builds don't use them.
    private static readonly uint[] OtherSignatures = [0x42494C5A, 0x4C4C554E, 0x314F5A4C, 0x314FFFFF];

    private static readonly byte[] ElfMagic = [0x7F, (byte)'E', (byte)'L', (byte)'F'];

    /// <summary>
    /// The file's version and feature strings, or null when it isn't an ELF Loadout can read this way or doesn't hold
    /// exactly one version: every <c>"OPL/" OPL_VERSION</c> (OPL's network user agent) looked at the same text, which
    /// also stands alone (the text OPL shows as "Open PS2 Loader %s"). Never throws for the file's bytes.
    /// </summary>
    public static OplElfFacts? Read(byte[] elf)
    {
        ArgumentNullException.ThrowIfNull(elf);
        if (elf.Length > MaxBytes)
        {
            return null;
        }

        try
        {
            return Segments(elf) is { } segments && Image(elf, segments) is { } image ? Facts(image) : null;
        }
        catch (InvalidDataException)
        {
            // A damaged LZMA stream.
            return null;
        }
    }

    // The bytes to look in: the sections a packed file unpacks to, else the PT_LOADs' own bytes. Every header tried
    // shares one budget of MaxBytes (left), so no file makes Loadout decode more than the PS2's memory in all; a header
    // that would pass it ends the read.
    private static List<ArraySegment<byte>>? Image(byte[] elf, List<Segment> segments)
    {
        long left = MaxBytes;
        var entry = U32(elf, 24);
        var signature = entry >= 28 ? OffsetOf(segments, entry - 28, 8) : -1;
        if (signature >= 0 && U32(elf, signature) == LzmaSignature)
        {
            var header = OffsetOf(segments, U32(elf, signature + 4), 8);
            return header < 0 ? null : Unpack(elf, header, ref left);
        }

        if (signature >= 0 && OtherSignatures.Contains(U32(elf, signature)))
        {
            return null;
        }

        foreach (var segment in segments.Where(segment => Plausible(elf, segment.Offset)).Take(MaxOlderHeaders))
        {
            try
            {
                if (Unpack(elf, segment.Offset, ref left) is { } older)
                {
                    return older;
                }
            }
            catch (InvalidDataException)
            {
                // Not a packed header after all: the PT_LOADs' own bytes are read below.
            }

            if (left < 0)
            {
                return null;
            }
        }

        return [.. segments.Select(segment => new ArraySegment<byte>(elf, (int)segment.Offset, (int)segment.Size))];
    }

    // The header's sections unpacked, or null when they don't fit; left is what the read may still decode, each section
    // taken from it at its stated size, which the decoder makes room for and writes no more than, before it is decoded,
    // and -1 once a section would pass it.
    private static List<ArraySegment<byte>>? Unpack(byte[] elf, long header, ref long left)
    {
        if (header + 8 > elf.Length)
        {
            return null;
        }

        var count = U32(elf, header + 4);
        if (count is 0 or > MaxSections)
        {
            return null;
        }

        var sections = new List<ArraySegment<byte>>();
        var total = 0L;
        var at = header + 8;
        for (var index = 0; index < count; index++)
        {
            if (at + 16 > elf.Length)
            {
                return null;
            }

            var original = U32(elf, at);
            var packed = U32(elf, at + 12);
            at += 16;
            total += original;
            if (original == 0 || total > MaxImageBytes || packed < 5 || packed > elf.Length - at)
            {
                return null;
            }

            if (original > left)
            {
                left = -1;
                return null;
            }

            left -= original;
            var bytes = LzmaDecoder.DecodeLzmaUpTo(elf.AsSpan((int)at, 5), elf, (int)at + 5, (int)packed - 5, (int)original, out var decoded);
            sections.Add(new ArraySegment<byte>(bytes, 0, decoded));
            at = (at + packed + 3) & ~3L;
        }

        return sections;
    }

    // An older stub's packed header at a PT_LOAD's start: a few sections, addresses in the PS2's memory, a first
    // section that fits the file and starts with the LZMA properties ps2-packer writes (lc 3, lp 0, pb 2).
    private static bool Plausible(byte[] elf, long at)
    {
        if (at + 8 + 16 + 1 > elf.Length)
        {
            return false;
        }

        var entry = U32(elf, at);
        var count = U32(elf, at + 4);
        var original = U32(elf, at + 8);
        var address = U32(elf, at + 16);
        var packed = U32(elf, at + 20);
        return count is > 0 and <= MaxSections
            && InMemory(entry) && InMemory(address)
            && original is > 0 and < HighestAddress
            && packed > 0 && packed <= elf.Length - (at + 24)
            && elf[at + 24] == 0x5D;
    }

    private static bool InMemory(uint address) => address is >= LowestAddress and < HighestAddress;

    private static OplElfFacts? Facts(List<ArraySegment<byte>> image)
    {
        byte[]? found = null;
        foreach (var part in image)
        {
            if (!Versions(part, ref found))
            {
                return null;
            }
        }

        if (found is null)
        {
            return null;
        }

        var version = Encoding.ASCII.GetString(found);
        var alone = Encoding.ASCII.GetBytes("\0" + version + "\0");
        return image.Any(part => part.AsSpan().IndexOf(alone) >= 0)
            ? new OplElfFacts(version, Holds(image, "\0enable_bdm_hdd\0"u8), Holds(image, "\0BdmIndex\0"u8))
            : null;
    }

    // Each "\0OPL/v<digit><letters, digits, '.' or '-'>\0" in the part, at most MaxVersionLength long, against the
    // version found before (null for none yet): false at the first that differs, as the file then doesn't hold one
    // version and nothing more needs looking at. Only the first MaxVersionMatches "\0OPL/v" of the part are looked at.
    private static bool Versions(ReadOnlySpan<byte> part, ref byte[]? found)
    {
        var from = 0;
        for (var looked = 0; looked < MaxVersionMatches && part[from..].IndexOf("\0OPL/v"u8) is var match && match >= 0; looked++)
        {
            var start = from + match + 5;
            from = start;
            var end = start + 1;
            if (end >= part.Length || !char.IsAsciiDigit((char)part[end]))
            {
                continue;
            }

            while (end < part.Length && end - start < MaxVersionLength && IsVersionByte(part[end]))
            {
                end++;
            }

            if (end < part.Length && part[end] == 0)
            {
                if (found is null)
                {
                    found = part[start..end].ToArray();
                }
                else if (!part[start..end].SequenceEqual(found))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool IsVersionByte(byte value) => char.IsAsciiLetterOrDigit((char)value) || value is (byte)'.' or (byte)'-';

    private static bool Holds(List<ArraySegment<byte>> image, ReadOnlySpan<byte> text)
    {
        foreach (var part in image)
        {
            if (part.AsSpan().IndexOf(text) >= 0)
            {
                return true;
            }
        }

        return false;
    }

    // The file's PT_LOADs, when it is a 32-bit little-endian ELF whose program headers and PT_LOADs fit in it.
    private static List<Segment>? Segments(byte[] elf)
    {
        if (elf.Length < 52 || !elf.AsSpan(0, 4).SequenceEqual(ElfMagic) || elf[4] != 1 || elf[5] != 1)
        {
            return null;
        }

        long table = U32(elf, 28);
        var size = BinaryPrimitives.ReadUInt16LittleEndian(elf.AsSpan(42));
        var count = BinaryPrimitives.ReadUInt16LittleEndian(elf.AsSpan(44));
        if (size < 32 || count is 0 or > MaxSegments || table + ((long)count * size) > elf.Length)
        {
            return null;
        }

        var segments = new List<Segment>();
        for (var index = 0; index < count; index++)
        {
            var at = table + ((long)index * size);
            if (U32(elf, at) != 1)
            {
                continue;
            }

            long offset = U32(elf, at + 4);
            long length = U32(elf, at + 16);
            if (offset + length > elf.Length)
            {
                return null;
            }

            segments.Add(new Segment(offset, U32(elf, at + 8), length));
        }

        return segments.Count == 0 ? null : segments;
    }

    // The file offset of count bytes at a memory address inside a PT_LOAD's bytes, or -1.
    private static long OffsetOf(List<Segment> segments, uint address, int count)
    {
        foreach (var segment in segments)
        {
            if (address >= segment.Address && (long)address + count <= segment.Address + segment.Size)
            {
                return segment.Offset + (address - segment.Address);
            }
        }

        return -1;
    }

    private static uint U32(byte[] elf, long at) => BinaryPrimitives.ReadUInt32LittleEndian(elf.AsSpan((int)at, 4));

    private sealed record Segment(long Offset, uint Address, long Size);
}
