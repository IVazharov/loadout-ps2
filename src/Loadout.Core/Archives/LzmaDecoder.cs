using System.Runtime.CompilerServices;

namespace Loadout.Archives;

/// <summary>
/// An LZMA decoder after the LZMA specification and SDK (Igor Pavlov, public domain), for 7z's LZMA and LZMA2 coders:
/// it decodes into one buffer as large as the whole output, which is also its dictionary, so a stream of any dictionary
/// size decodes the same. <see cref="DecodeLzma"/> takes a whole LZMA stream (7z's coder 03 01 01), <see
/// cref="DecodeLzmaUpTo"/> one that may end before its stated size (a packed OPL's sections, <see
/// cref="Apps.OplElf"/>), <see cref="DecodeLzma2"/> an LZMA2 stream (coder 21): chunks of LZMA, each starting its
/// range coder afresh, and stored chunks, with the state, the properties and the position resetting where a chunk says.
/// </summary>
internal sealed class LzmaDecoder
{
    private const int ProbabilityInitial = 1024;
    private const int States = 12;
    private const int MatchMinimum = 2;
    private const int EndPositionModel = 14;
    private const int FullDistances = 128;

    private const int IsMatch = 0;
    private const int IsRep = IsMatch + (States << 4);
    private const int IsRepG0 = IsRep + States;
    private const int IsRepG1 = IsRepG0 + States;
    private const int IsRepG2 = IsRepG1 + States;
    private const int IsRep0Long = IsRepG2 + States;
    private const int PositionSlot = IsRep0Long + (States << 4);
    private const int PositionDecoders = PositionSlot + (4 << 6);
    private const int Align = PositionDecoders + 1 + FullDistances - EndPositionModel;
    private const int LengthCoder = Align + 16;
    private const int LengthProbabilities = 2 + (16 << 3) + (16 << 3) + 256;
    private const int RepLengthCoder = LengthCoder + LengthProbabilities;
    private const int Literal = RepLengthCoder + LengthProbabilities;

    private readonly byte[] _output;
    private int _written;

    // Where the dictionary was last reset: the position bits (lp, pb) count from here.
    private int _start;

    private int _literalContextBits;
    private int _literalPositionMask;
    private int _positionMask;
    private ushort[] _probabilities = [];

    private int _state;
    private uint _rep0;
    private uint _rep1;
    private uint _rep2;
    private uint _rep3;

    private byte[] _source = [];
    private int _position;
    private int _end;
    private uint _range;
    private uint _code;

    private LzmaDecoder(byte[] output) => _output = output;

    /// <summary>Decodes a whole LZMA stream with its 5 property bytes into exactly <paramref name="size"/> bytes.</summary>
    public static byte[] DecodeLzma(ReadOnlySpan<byte> properties, byte[] source, int offset, int length, int size)
    {
        if (properties.Length < 5)
        {
            throw Damaged();
        }

        var decoder = new LzmaDecoder(new byte[size]);
        decoder.SetProperties(properties[0]);
        decoder.ResetState();
        decoder.DecodeChunk(source, offset, length, size, endMarkerAllowed: true);
        return decoder._output;
    }

    /// <summary>
    /// Decodes a whole LZMA stream with its 5 property bytes into <paramref name="size"/> bytes, as <see
    /// cref="DecodeLzma"/> does, but the stream may also end with its end mark before that size: the rest of the
    /// output is then zeroes, and <paramref name="decoded"/> tells how many bytes the stream gave. ps2-packer before its
    /// commit dca7c50 wrote a section's size 1 to 5 bytes bigger than the bytes it packed.
    /// </summary>
    public static byte[] DecodeLzmaUpTo(ReadOnlySpan<byte> properties, byte[] source, int offset, int length, int size, out int decoded)
    {
        if (properties.Length < 5)
        {
            throw Damaged();
        }

        var decoder = new LzmaDecoder(new byte[size]);
        decoder.SetProperties(properties[0]);
        decoder.ResetState();
        decoder.DecodeChunk(source, offset, length, size, endMarkerAllowed: true, mayEndEarly: true);
        decoded = decoder._written;
        return decoder._output;
    }

    /// <summary>Decodes a whole LZMA2 stream into exactly <paramref name="size"/> bytes.</summary>
    public static byte[] DecodeLzma2(byte[] source, int offset, int length, int size)
    {
        var decoder = new LzmaDecoder(new byte[size]);
        var position = offset;
        var end = offset + length;
        var needProperties = true;
        while (true)
        {
            if (position >= end)
            {
                throw Damaged();
            }

            int control = source[position++];
            if (control == 0)
            {
                break;
            }

            if (control is 1 or 2)
            {
                if (position + 2 > end)
                {
                    throw Damaged();
                }

                var stored = ((source[position] << 8) | source[position + 1]) + 1;
                position += 2;
                if (control == 1)
                {
                    decoder._start = decoder._written;
                }

                if (position + stored > end || decoder._written + stored > size)
                {
                    throw Damaged();
                }

                source.AsSpan(position, stored).CopyTo(decoder._output.AsSpan(decoder._written));
                decoder._written += stored;
                position += stored;
                continue;
            }

            if (control < 0x80 || position + 4 > end)
            {
                throw Damaged();
            }

            var unpacked = ((control & 0x1F) << 16) + (source[position] << 8) + source[position + 1] + 1;
            var packed = (source[position + 2] << 8) + source[position + 3] + 1;
            position += 4;
            var reset = (control >> 5) & 3;
            if (reset == 3)
            {
                decoder._start = decoder._written;
            }

            if (reset >= 2)
            {
                if (position >= end)
                {
                    throw Damaged();
                }

                decoder.SetProperties(source[position++]);
                needProperties = false;
            }
            else if (needProperties)
            {
                throw Damaged();
            }

            if (reset >= 1)
            {
                decoder.ResetState();
            }

            if (position + packed > end || decoder._written + unpacked > size)
            {
                throw Damaged();
            }

            decoder.DecodeChunk(source, position, packed, decoder._written + unpacked, endMarkerAllowed: false);
            position += packed;
        }

        if (decoder._written != size)
        {
            throw Damaged();
        }

        return decoder._output;
    }

    private static InvalidDataException Damaged() => new("The archive is damaged: part of its data does not make sense.");

    private void SetProperties(int properties)
    {
        if (properties >= 9 * 5 * 5)
        {
            throw Damaged();
        }

        _literalContextBits = properties % 9;
        properties /= 9;
        var literalPositionBits = properties % 5;
        var positionBits = properties / 5;
        _literalPositionMask = (1 << literalPositionBits) - 1;
        _positionMask = (1 << positionBits) - 1;
        _probabilities = new ushort[Literal + (0x300 << (_literalContextBits + literalPositionBits))];
    }

    private void ResetState()
    {
        Array.Fill(_probabilities, (ushort)ProbabilityInitial);
        _state = 0;
        _rep0 = _rep1 = _rep2 = _rep3 = 0;
    }

    // Decodes until the output reaches limit (or, where allowed, the end marker comes first, which ends the output
    // there only when mayEndEarly allows it).
    private void DecodeChunk(byte[] source, int offset, int length, int limit, bool endMarkerAllowed, bool mayEndEarly = false)
    {
        _source = source;
        _position = offset;
        _end = offset + length;
        _range = 0xFFFFFFFF;
        _code = 0;
        if (NextByte() != 0)
        {
            throw Damaged();
        }

        for (var index = 0; index < 4; index++)
        {
            _code = (_code << 8) | NextByte();
        }

        var destination = _output;
        var output = _written;
        while (output < limit)
        {
            var positionState = (output - _start) & _positionMask;
            if (DecodeBit(IsMatch + (_state << 4) + positionState) == 0)
            {
                destination[output] = DecodeLiteral(output);
                output++;
                _state = _state < 4 ? 0 : _state < 10 ? _state - 3 : _state - 6;
                continue;
            }

            int matchLength;
            if (DecodeBit(IsRep + _state) != 0)
            {
                if (output == _start)
                {
                    throw Damaged();
                }

                if (DecodeBit(IsRepG0 + _state) == 0)
                {
                    if (DecodeBit(IsRep0Long + (_state << 4) + positionState) == 0)
                    {
                        _state = _state < 7 ? 9 : 11;
                        if (_rep0 >= output - _start)
                        {
                            throw Damaged();
                        }

                        destination[output] = destination[output - (int)_rep0 - 1];
                        output++;
                        continue;
                    }
                }
                else
                {
                    uint distance;
                    if (DecodeBit(IsRepG1 + _state) == 0)
                    {
                        distance = _rep1;
                    }
                    else
                    {
                        if (DecodeBit(IsRepG2 + _state) == 0)
                        {
                            distance = _rep2;
                        }
                        else
                        {
                            distance = _rep3;
                            _rep3 = _rep2;
                        }

                        _rep2 = _rep1;
                    }

                    _rep1 = _rep0;
                    _rep0 = distance;
                }

                matchLength = DecodeLength(RepLengthCoder, positionState);
                _state = _state < 7 ? 8 : 11;
            }
            else
            {
                _rep3 = _rep2;
                _rep2 = _rep1;
                _rep1 = _rep0;
                matchLength = DecodeLength(LengthCoder, positionState);
                _state = _state < 7 ? 7 : 10;
                _rep0 = DecodeDistance(matchLength);
                if (_rep0 == 0xFFFFFFFF)
                {
                    if (!endMarkerAllowed)
                    {
                        throw Damaged();
                    }

                    break;
                }
            }

            if (_rep0 >= output - _start)
            {
                throw Damaged();
            }

            matchLength += MatchMinimum;
            if (output + matchLength > limit)
            {
                throw Damaged();
            }

            var distanceBack = (int)_rep0 + 1;
            var stop = output + matchLength;
            while (output < stop)
            {
                destination[output] = destination[output - distanceBack];
                output++;
            }
        }

        if (output != limit && !mayEndEarly)
        {
            throw Damaged();
        }

        _written = output;
    }

    private byte DecodeLiteral(int output)
    {
        var previous = output > _start ? _output[output - 1] : 0;
        var context = (((output - _start) & _literalPositionMask) << _literalContextBits) + (previous >> (8 - _literalContextBits));
        var probabilities = Literal + (0x300 * context);
        var symbol = 1;
        if (_state >= 7)
        {
            if (_rep0 >= output - _start)
            {
                throw Damaged();
            }

            int match = _output[output - (int)_rep0 - 1];
            do
            {
                var matchBit = (match >> 7) & 1;
                match <<= 1;
                var bit = DecodeBit(probabilities + ((1 + matchBit) << 8) + symbol);
                symbol = (symbol << 1) | bit;
                if (matchBit != bit)
                {
                    break;
                }
            }
            while (symbol < 0x100);
        }

        while (symbol < 0x100)
        {
            symbol = (symbol << 1) | DecodeBit(probabilities + symbol);
        }

        return (byte)symbol;
    }

    private int DecodeLength(int coder, int positionState)
    {
        if (DecodeBit(coder) == 0)
        {
            return DecodeTree(coder + 2 + (positionState << 3), 3);
        }

        if (DecodeBit(coder + 1) == 0)
        {
            return 8 + DecodeTree(coder + 2 + (16 << 3) + (positionState << 3), 3);
        }

        return 16 + DecodeTree(coder + 2 + (16 << 3) + (16 << 3), 8);
    }

    private uint DecodeDistance(int matchLength)
    {
        var lengthState = Math.Min(matchLength, 3);
        var slot = DecodeTree(PositionSlot + (lengthState << 6), 6);
        if (slot < 4)
        {
            return (uint)slot;
        }

        var directBits = (slot >> 1) - 1;
        var distance = (uint)(2 | (slot & 1)) << directBits;
        if (slot < EndPositionModel)
        {
            return distance + DecodeReverseTree(PositionDecoders + (int)distance - slot, directBits);
        }

        distance += DecodeDirectBits(directBits - 4) << 4;
        return distance + DecodeReverseTree(Align, 4);
    }

    private int DecodeTree(int probabilities, int bits)
    {
        var symbol = 1;
        for (var index = 0; index < bits; index++)
        {
            symbol = (symbol << 1) | DecodeBit(probabilities + symbol);
        }

        return symbol - (1 << bits);
    }

    private uint DecodeReverseTree(int probabilities, int bits)
    {
        var symbol = 1;
        uint result = 0;
        for (var index = 0; index < bits; index++)
        {
            var bit = DecodeBit(probabilities + symbol);
            symbol = (symbol << 1) | bit;
            result |= (uint)bit << index;
        }

        return result;
    }

    private uint DecodeDirectBits(int bits)
    {
        uint result = 0;
        for (; bits > 0; bits--)
        {
            _range >>= 1;
            _code -= _range;
            var mask = 0 - (_code >> 31);
            _code += _range & mask;
            result = (result << 1) + mask + 1;
            Normalize();
        }

        return result;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int DecodeBit(int index)
    {
        ref var probability = ref _probabilities[index];
        var value = (uint)probability;
        var bound = (_range >> 11) * value;
        int bit;
        if (_code < bound)
        {
            _range = bound;
            probability = (ushort)(value + ((2048 - value) >> 5));
            bit = 0;
        }
        else
        {
            _code -= bound;
            _range -= bound;
            probability = (ushort)(value - (value >> 5));
            bit = 1;
        }

        Normalize();
        return bit;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Normalize()
    {
        if (_range < 1u << 24)
        {
            _range <<= 8;
            _code = (_code << 8) | NextByte();
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private byte NextByte()
    {
        if (_position >= _end)
        {
            throw Damaged();
        }

        return _source[_position++];
    }
}
