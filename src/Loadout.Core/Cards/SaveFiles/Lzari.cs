namespace Loadout.Cards;

/// <summary>
/// LZARI's decoder: LZSS, its bytes and matches coded by an adaptive arithmetic coder. Ported from Haruhiko Okumura's LZARI.C
/// of 4/7/1989 and altered: it is C#, and it bounds what it reads and gives. See ThirdParty/Lzari.
/// </summary>
internal ref struct Lzari
{
    // The ring buffer, which starts as spaces but for its last positions, and the longest match. The shortest is one more
    // than the threshold.
    private const int BufferBytes = 4096;
    private const int LongestMatch = 60;
    private const int Threshold = 2;

    // Characters: a byte, or a match of a length.
    private const int Characters = 256 - Threshold + LongestMatch;

    private const int ValueBits = 15;
    private const uint Quarter1 = 1 << ValueBits;
    private const uint Quarter2 = 2 * Quarter1;
    private const uint Quarter3 = 3 * Quarter1;
    private const uint Quarter4 = 4 * Quarter1;
    private const uint MostCumulative = Quarter1 - 1;

    // The decoder reads ahead of what it needs, so past a whole stream's end, by less than this.
    private const int MostBitsPastEnd = 64;

    // How far positions are from what they copy to: fixed, and more likely when near.
    private static readonly uint[] Positions = PositionTable();

    private readonly ReadOnlySpan<byte> _stream;
    private readonly int[] _characters = new int[Characters + 1];
    private readonly uint[] _frequencies = new uint[Characters + 1];
    private readonly uint[] _cumulative = new uint[Characters + 1];
    private long _bit;
    private uint _low;
    private uint _high = Quarter4;
    private uint _value;

    private Lzari(ReadOnlySpan<byte> stream)
    {
        _stream = stream;
        for (var symbol = Characters; symbol >= 1; symbol--)
        {
            _characters[symbol] = symbol - 1;
            _frequencies[symbol] = 1;
            _cumulative[symbol - 1] = _cumulative[symbol] + 1;
        }

        for (var i = 0; i < ValueBits + 2; i++)
        {
            _value = (2 * _value) + NextBit();
        }
    }

    /// <summary>
    /// What a stream unpacks to; it starts with that many bytes as 32 bits little-endian. Bytes after its end are left. Throws
    /// <see cref="InvalidDataException"/> for one that ends early or would give more than
    /// <see cref="SaveFileReader.MostBytes"/>; it can't tell other damage.
    /// </summary>
    internal static byte[] Decode(ReadOnlySpan<byte> stream)
    {
        var size = SaveFileReader.Word(stream, 0);
        if (size > SaveFileReader.MostBytes)
        {
            throw SaveFileReader.Damaged("its unpacked size");
        }

        // The size may lie, so the room for it is made as bytes come.
        var output = new byte[Math.Min(size, 1 << 16)];
        var decoder = new Lzari(stream[4..]);
        Span<byte> buffer = new byte[BufferBytes];
        var at = BufferBytes - LongestMatch;
        buffer[..at].Fill((byte)' ');
        for (var count = 0; count < size;)
        {
            if (output.Length - count < LongestMatch && output.Length < size)
            {
                Array.Resize(ref output, (int)Math.Min(size, output.Length * 2L));
            }

            var character = decoder.NextCharacter();
            var length = character < 256 ? 1 : character - 255 + Threshold;
            var from = character < 256 ? 0 : at - decoder.NextPosition() - 1;
            for (var i = 0; i < length && count < size; i++)
            {
                var value = character < 256 ? (byte)character : buffer[(from + i) & (BufferBytes - 1)];
                buffer[at] = value;
                at = (at + 1) & (BufferBytes - 1);
                output[count++] = value;
            }
        }

        return output;
    }

    private int NextCharacter()
    {
        var symbol = Next(_cumulative);
        var character = _characters[symbol];
        Update(symbol);
        return character;
    }

    private int NextPosition() => Next(Positions) - 1;

    // The symbol whose part of the range the value is in (cumulative[symbol - 1] is more than its place, cumulative[symbol]
    // isn't), then the range narrowed to that part.
    private int Next(uint[] cumulative)
    {
        var (first, last) = (1, cumulative.Length - 1);
        var range = _high - _low;
        var place = (((_value - _low + 1) * cumulative[0]) - 1) / range;
        while (first < last)
        {
            var middle = (first + last) / 2;
            if (cumulative[middle] > place)
            {
                first = middle + 1;
            }
            else
            {
                last = middle;
            }
        }

        _high = _low + (range * cumulative[first - 1] / cumulative[0]);
        _low += range * cumulative[first] / cumulative[0];
        while (true)
        {
            uint less;
            if (_low >= Quarter2)
            {
                less = Quarter2;
            }
            else if (_low >= Quarter1 && _high <= Quarter3)
            {
                less = Quarter1;
            }
            else if (_high <= Quarter2)
            {
                less = 0;
            }
            else
            {
                return first;
            }

            _low = 2 * (_low - less);
            _high = 2 * (_high - less);
            _value = (2 * (_value - less)) + NextBit();
        }
    }

    // Counts the symbol, which stays in its place by how often it came; all are halved when they add up to the most.
    private readonly void Update(int symbol)
    {
        if (_cumulative[0] >= MostCumulative)
        {
            var sum = 0u;
            for (var i = Characters; i > 0; i--)
            {
                _cumulative[i] = sum;
                _frequencies[i] = (_frequencies[i] + 1) >> 1;
                sum += _frequencies[i];
            }

            _cumulative[0] = sum;
        }

        // The entry before the first has a frequency of 0, which no symbol has.
        var at = symbol;
        while (_frequencies[at] == _frequencies[at - 1])
        {
            at--;
        }

        (_characters[at], _characters[symbol]) = (_characters[symbol], _characters[at]);
        _frequencies[at]++;
        for (var i = at - 1; i >= 0; i--)
        {
            _cumulative[i]++;
        }
    }

    private uint NextBit()
    {
        var at = _bit++;
        if (at >= (8L * _stream.Length) + MostBitsPastEnd)
        {
            throw SaveFileReader.Damaged("its stream ends early");
        }

        return at < 8L * _stream.Length ? (uint)(_stream[(int)(at / 8)] >> (7 - (int)(at % 8))) & 1 : 0;
    }

    private static uint[] PositionTable()
    {
        var table = new uint[BufferBytes + 1];
        for (var i = BufferBytes; i >= 1; i--)
        {
            table[i - 1] = table[i] + (uint)(10000 / (i + 200));
        }

        return table;
    }
}
