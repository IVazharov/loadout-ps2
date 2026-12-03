using System.Buffers.Binary;

namespace Loadout.Images.Zso;

/// <summary>
/// LZ4 blocks, after LZ4's block format description (lz4_Block_format.md, Yann Collet): sequences of a token, literals
/// and a match (a 2-byte offset back and a length from 4), the last sequence literals only. As every LZ4 decoder needs,
/// the last 5 bytes are literals and the last match starts 12 bytes or more before the end. A block stands alone (no
/// dictionary), as a ZSO keeps each 2048-byte sector.
/// </summary>
public static class Lz4Block
{
    /// <summary>The shortest match.</summary>
    internal const int MinMatch = 4;

    /// <summary>The last bytes of a block are always literals.</summary>
    internal const int LastLiterals = 5;

    /// <summary>A match starts at least this many bytes before the end of a block.</summary>
    internal const int MatchFindLimit = 12;

    /// <summary>
    /// Decodes a block into <paramref name="destination"/>, which it fills exactly, and returns how many bytes of
    /// <paramref name="source"/> it took (anything after them is not read: a ZSO pads blocks to its alignment). The block
    /// must keep LZ4's end rules, as OPL's <c>LZ4_decompress_fast</c> needs them.
    /// </summary>
    /// <exception cref="InvalidDataException">The block is not a whole LZ4 block of that size.</exception>
    public static int Decode(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        var size = destination.Length;
        var ip = 0;
        var op = 0;
        while (true)
        {
            if (ip >= source.Length)
            {
                throw Bad("it ends before its output is whole");
            }

            var token = source[ip++];
            var literals = Length(source, ref ip, token >> 4);
            if (literals > source.Length - ip || literals > size - op)
            {
                throw Bad("its literals run past its end");
            }

            source.Slice(ip, literals).CopyTo(destination[op..]);
            ip += literals;
            op += literals;
            if (op == size)
            {
                return ip;
            }

            if (op > size - MatchFindLimit)
            {
                throw Bad("a match starts within its last 12 bytes");
            }

            if (source.Length - ip < 2)
            {
                throw Bad("it ends inside a match");
            }

            var offset = source[ip] | (source[ip + 1] << 8);
            ip += 2;
            if (offset == 0 || offset > op)
            {
                throw Bad("a match points outside it");
            }

            var match = Length(source, ref ip, token & 15) + MinMatch;
            if (match > size - LastLiterals - op)
            {
                throw Bad("a match runs into its last 5 bytes");
            }

            if (offset >= match)
            {
                destination.Slice(op - offset, match).CopyTo(destination[op..]);
            }
            else
            {
                // Overlapping: each byte may be one this match has just written.
                for (var i = 0; i < match; i++)
                {
                    destination[op + i] = destination[op - offset + i];
                }
            }

            op += match;
        }
    }

    // A token's 4-bit length, with its extra bytes when it is 15: each adds up to 255, the last one less than 255.
    private static int Length(ReadOnlySpan<byte> source, ref int ip, int length)
    {
        if (length != 15)
        {
            return length;
        }

        byte more;
        do
        {
            if (ip >= source.Length)
            {
                throw Bad("it ends inside a length");
            }

            more = source[ip++];
            length += more;
            if (length > 1 << 24)
            {
                throw Bad("a length is too large");
            }
        }
        while (more == 255);
        return length;
    }

    private static InvalidDataException Bad(string why) => new("The LZ4 block is damaged: " + why + ".");
}

/// <summary>
/// Encodes LZ4 blocks of up to <see cref="MaxInput"/> bytes, looking for the longest match through hash chains with lazy
/// matching (a match is put off while the next position has a longer one), much like LZ4's HC mode. One encoder per
/// thread: it keeps its tables between blocks.
/// </summary>
public sealed class Lz4BlockEncoder
{
    private const int HashLog = 12;

    private readonly int[] _head = new int[1 << HashLog];
    private readonly int[] _chain;
    private readonly int _attempts;

    /// <param name="maxInput">The largest block this encoder takes, at most 65,536 bytes (offsets are 16 bits).</param>
    /// <param name="attempts">How many earlier positions with the same hash it tries at each position.</param>
    public Lz4BlockEncoder(int maxInput = 2048, int attempts = 64)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxInput, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxInput, 65536);
        ArgumentOutOfRangeException.ThrowIfLessThan(attempts, 1);
        MaxInput = maxInput;
        _chain = new int[maxInput];
        _attempts = attempts;
    }

    /// <summary>The largest block this encoder takes.</summary>
    public int MaxInput { get; }

    /// <summary>
    /// Encodes <paramref name="source"/> as one block into <paramref name="destination"/> and returns its length, or -1
    /// when it doesn't fit there (a ZSO then keeps the sector as it is).
    /// </summary>
    public int Encode(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(source.Length, MaxInput);
        Array.Clear(_head);
        var size = source.Length;
        var op = 0;
        var anchor = 0;

        // A block shorter than 13 bytes is all literals; else matches start at most 12 bytes before its end and end at
        // most 5 bytes before it.
        if (size > Lz4Block.MatchFindLimit)
        {
            var startLimit = size - Lz4Block.MatchFindLimit;
            var endLimit = size - Lz4Block.LastLiterals;
            var inserted = 0;
            var at = 0;
            while (at <= startLimit)
            {
                var (length, offset) = Find(source, at, endLimit, ref inserted);
                if (length < Lz4Block.MinMatch)
                {
                    at++;
                    continue;
                }

                // Lazy: a longer match one byte on wins, the byte here going out as a literal.
                while (at + 1 <= startLimit && length < endLimit - at)
                {
                    var (next, nextOffset) = Find(source, at + 1, endLimit, ref inserted);
                    if (next <= length)
                    {
                        break;
                    }

                    at++;
                    length = next;
                    offset = nextOffset;
                }

                op = Sequence(source[anchor..at], offset, length, destination, op);
                if (op < 0)
                {
                    return -1;
                }

                at += length;
                anchor = at;
            }
        }

        return Sequence(source[anchor..], 0, 0, destination, op);
    }

    // The longest earlier match for the bytes at `at`, ending by `endLimit`, after adding the positions before it to the
    // chains. Returns length 0 when there is none of 4 bytes or more.
    private (int Length, int Offset) Find(ReadOnlySpan<byte> source, int at, int endLimit, ref int inserted)
    {
        for (; inserted < at; inserted++)
        {
            var hash = Hash(source, inserted);
            _chain[inserted] = _head[hash];
            _head[hash] = inserted + 1;
        }

        var most = endLimit - at;
        var first = BinaryPrimitives.ReadUInt32LittleEndian(source[at..]);
        var best = 0;
        var bestOffset = 0;
        var candidate = _head[Hash(source, at)];
        for (var tries = _attempts; candidate != 0 && tries > 0; tries--)
        {
            var from = candidate - 1;
            candidate = _chain[from];
            if (source[from + best] != source[at + best] || BinaryPrimitives.ReadUInt32LittleEndian(source[from..]) != first)
            {
                continue;
            }

            var length = Lz4Block.MinMatch + source.Slice(from + Lz4Block.MinMatch, most - Lz4Block.MinMatch)
                .CommonPrefixLength(source.Slice(at + Lz4Block.MinMatch, most - Lz4Block.MinMatch));
            if (length > best)
            {
                best = length;
                bestOffset = at - from;
                if (best == most)
                {
                    break;
                }
            }
        }

        return best >= Lz4Block.MinMatch ? (best, bestOffset) : (0, 0);
    }

    private static int Hash(ReadOnlySpan<byte> source, int at) =>
        (int)((BinaryPrimitives.ReadUInt32LittleEndian(source[at..]) * 2654435761u) >> (32 - HashLog));

    // Writes one sequence: the literals, then the match unless its length is 0 (the last sequence). Returns the new
    // output length, or -1 when it doesn't fit.
    private static int Sequence(ReadOnlySpan<byte> literals, int offset, int match, Span<byte> destination, int op)
    {
        var extraMatch = match == 0 ? 0 : match - Lz4Block.MinMatch;
        var need = 1 + Extra(literals.Length) + literals.Length + (match == 0 ? 0 : 2 + Extra(extraMatch));
        if (need > destination.Length - op)
        {
            return -1;
        }

        destination[op++] = (byte)((Math.Min(literals.Length, 15) << 4) | (match == 0 ? 0 : Math.Min(extraMatch, 15)));
        op = More(literals.Length, destination, op);
        literals.CopyTo(destination[op..]);
        op += literals.Length;
        if (match != 0)
        {
            destination[op++] = (byte)offset;
            destination[op++] = (byte)(offset >> 8);
            op = More(extraMatch, destination, op);
        }

        return op;
    }

    // How many bytes a length takes after its token's 4 bits.
    private static int Extra(int length) => length < 15 ? 0 : 1 + ((length - 15) / 255);

    private static int More(int length, Span<byte> destination, int op)
    {
        if (length < 15)
        {
            return op;
        }

        var rest = length - 15;
        for (; rest >= 255; rest -= 255)
        {
            destination[op++] = 255;
        }

        destination[op++] = (byte)rest;
        return op;
    }
}
