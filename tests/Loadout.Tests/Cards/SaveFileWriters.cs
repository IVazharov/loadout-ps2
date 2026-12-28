using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Loadout.Discs;

namespace Loadout.Cards;

/// <summary>What a save file says that isn't so; what is left out is as it should be.</summary>
internal sealed record SaveFileLie
{
    /// <summary>The size given for the last file, which has the bytes it has.</summary>
    public uint? LastSize { get; init; }

    /// <summary>How many files (a folder's entries less its own two) the file says it holds.</summary>
    public uint? Count { get; init; }

    /// <summary>False leaves the checksum 0, which says there is none.</summary>
    public bool Checksum { get; init; } = true;

    /// <summary>The state CodeBreaker's RC4 starts from, in place of its own.</summary>
    public byte[]? State { get; init; }
}

/// <summary>
/// Writes saves in the formats people share, as their tools do, by the layouts Loadout's readers were written after. Tests
/// only: it made the committed fixtures (CardFixtures\SaveFiles). It writes any name, so the files can lie.
/// </summary>
internal static class SaveFileWriters
{
    public static readonly IReadOnlyList<string> Formats = ["psu", "max", "cbs", "sps", "xps", "psv"];

    public static byte[] Write(string format, SaveContent save, SaveFileLie? lie = null) => format switch
    {
        "psu" => Psu(save, lie ?? new SaveFileLie()),
        "max" => Max(save, lie ?? new SaveFileLie()),
        "cbs" => Cbs(save, lie ?? new SaveFileLie()),
        "sps" or "xps" => SharkPort(save, lie ?? new SaveFileLie()),
        "psv" => Psv(save, lie ?? new SaveFileLie()),
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
    };

    /// <summary>A .psu: a 512-byte header for each entry, each file's bytes after its own, to a whole 1 KiB.</summary>
    public static byte[] Psu(SaveContent save, SaveFileLie lie)
    {
        var file = new Bytes();
        Entry(file, save.Mode, (lie.Count ?? (uint)save.Files.Count) + 2, save.Created, save.Modified, save.Folder);
        Entry(file, 0x8427, 0, save.Created, save.Modified, ".");
        Entry(file, 0x8427, 0, save.Created, save.Modified, "..");
        foreach (var (of, size) in Sizes(save, lie))
        {
            Entry(file, of.Mode, size, of.Created, of.Modified, of.Name);
            file.Add(of.Data);
            file.Fill(0xFF, (1024 - (of.Data.Length % 1024)) % 1024);
        }

        return file.ToArray();
    }

    /// <summary>A .max of the save.</summary>
    public static byte[] Max(SaveContent save, SaveFileLie lie) =>
        Max(save.Folder, lie.Count ?? (uint)save.Files.Count, MaxContent(save, lie), lie.Checksum);

    /// <summary>A .max of what its stream holds; <paramref name="size"/> is the size it gives for it.</summary>
    public static byte[] Max(string folder, uint count, byte[] content, bool checksum = true, uint? size = null)
    {
        var stream = LzariEncoder.Encode(content);
        BinaryPrimitives.WriteUInt32LittleEndian(stream, size ?? (uint)content.Length);
        var file = new Bytes();
        file.Add("Ps2PowerSave"u8);
        file.Word(0);
        file.Text(folder, 32);
        file.Text("Loadout test 27", 32);
        file.Word((uint)content.Length); // the "compressed size", as Action Replay's own software gives it
        file.Word(count);
        file.Add(stream);
        file.Fill(0, 68); // as the real ones end
        var bytes = file.ToArray();
        if (checksum)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(12), Crc32Ieee.Finish(Crc32Ieee.Append(Crc32Ieee.Start, bytes)));
        }

        return bytes;
    }

    /// <summary>What a .max's stream holds: each file's size, name and bytes, the next at 8 past a multiple of 16.</summary>
    public static byte[] MaxContent(SaveContent save, SaveFileLie lie)
    {
        var content = new Bytes();
        foreach (var (of, size) in Sizes(save, lie))
        {
            content.Word(size);
            content.Text(of.Name, 32);
            content.Add(of.Data);
            content.Fill(0, ((content.Length + 8 + 15) / 16 * 16) - 8 - content.Length);
        }

        return content.ToArray();
    }

    /// <summary>A .cbs of the save.</summary>
    public static byte[] Cbs(SaveContent save, SaveFileLie lie) => Cbs(save, CbsContent(save, lie), lie.State);

    /// <summary>A .cbs of what its stream holds.</summary>
    public static byte[] Cbs(SaveContent save, byte[] content, byte[]? state = null)
    {
        using var zlib = new MemoryStream();
        using (var deflate = new ZLibStream(zlib, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            deflate.Write(content);
        }

        var body = Rc4(zlib.ToArray(), state ?? CbsFile.InitialState.ToArray());
        var file = new Bytes();
        file.Add("CFU\0"u8);
        file.Word(0x1F40);
        file.Word(0x128);
        file.Word((uint)content.Length);
        file.Word((uint)(0x128 + body.Length));
        file.Text(save.Folder, 32);
        file.Time(save.Created);
        file.Time(save.Modified);
        file.Word(0);
        file.Word(save.Mode);
        file.Fill(0, 16);
        file.Text("Loadout test 27", 72);
        file.Fill(0, 0x128 - file.Length);
        file.Add(body);
        return file.ToArray();
    }

    /// <summary>What a .cbs's stream holds: a 64-byte header for each file, then its bytes.</summary>
    public static byte[] CbsContent(SaveContent save, SaveFileLie lie)
    {
        var content = new Bytes();
        foreach (var (of, size) in Sizes(save, lie))
        {
            content.Time(of.Created);
            content.Time(of.Modified);
            content.Word(size);
            content.Word(of.Mode);
            content.Fill(0, 8);
            content.Text(of.Name, 32);
            content.Add(of.Data);
        }

        return content.ToArray();
    }

    /// <summary>An .sps or .xps, which are the same.</summary>
    public static byte[] SharkPort(SaveContent save, SaveFileLie lie)
    {
        var body = new Bytes();
        Descriptor(body, save.Folder, (lie.Count ?? (uint)save.Files.Count) + 2, save.Mode, save.Created, save.Modified);
        foreach (var (of, size) in Sizes(save, lie))
        {
            Descriptor(body, of.Name, size, of.Mode, of.Created, of.Modified);
            body.Add(of.Data);
        }

        var file = new Bytes();
        file.Word(13);
        file.Add("SharkPortSave"u8);
        file.Word(0);
        foreach (var text in new[] { "Loadout test 27", "02/12/2026", "" })
        {
            file.Word((uint)text.Length);
            file.Text(text, text.Length);
        }

        file.Word((uint)body.Length);
        file.Add(body.ToArray());
        file.Word(lie.Checksum ? SharkPortChecksum(body.ToArray()) : 0);
        return file.ToArray();
    }

    /// <summary>The checksum an .sps or .xps ends with.</summary>
    public static uint SharkPortChecksum(ReadOnlySpan<byte> body)
    {
        var sum = 0u;
        foreach (var value in body)
        {
            sum += (uint)value << (int)(sum % 24);
        }

        return sum;
    }

    /// <summary>A .psv, as Apollo writes it, its signature left out; the folder's name has junk after its 0.</summary>
    public static byte[] Psv(SaveContent save, SaveFileLie lie)
    {
        var file = new Bytes();
        file.Add("\0VSP"u8);
        file.Word(0);
        file.Fill(0x53, 20); // the salt
        file.Fill(0xA5, 20); // the signature
        file.Fill(0, 8);
        file.Word(0x2C);
        file.Word(2);
        file.Word((uint)save.Bytes);
        file.Fill(0, 32); // where icon.sys and the icons are
        file.Word(lie.Count ?? (uint)save.Files.Count);
        file.Time(save.Created);
        file.Time(save.Modified);
        file.Word((uint)save.Files.Count + 2);
        file.Word(save.Mode);
        file.Text(save.Folder.Length < 28 ? save.Folder + "\0junk" : save.Folder, 32);
        var position = (uint)(0xA0 + (60 * save.Files.Count));
        foreach (var (of, size) in Sizes(save, lie))
        {
            file.Time(of.Created);
            file.Time(of.Modified);
            file.Word(size);
            file.Word(of.Mode);
            file.Text(of.Name, 32);
            file.Word(position);
            position += (uint)of.Data.Length;
        }

        foreach (var of in save.Files)
        {
            file.Add(of.Data);
        }

        return file.ToArray();
    }

    private static IEnumerable<(SaveFile File, uint Size)> Sizes(SaveContent save, SaveFileLie lie) =>
        save.Files.Select((of, index) => (of, index == save.Files.Count - 1 && lie.LastSize is { } size ? size : (uint)of.Data.Length));

    private static void Entry(Bytes file, ushort mode, uint length, DateTime created, DateTime modified, string name)
    {
        var start = file.Length;
        file.Word(mode);
        file.Word(length);
        file.Time(created);
        file.Fill(0, 8);
        file.Time(modified);
        file.Fill(0, 32);
        file.Text(name, 32);
        file.Fill(0, 512 - (file.Length - start));
    }

    private static void Descriptor(Bytes body, string name, uint length, ushort mode, DateTime created, DateTime modified)
    {
        var start = body.Length;
        body.Add([250, 0]);
        body.Text(name, 64);
        body.Word(length);
        body.Fill(0, 8);
        body.Add([(byte)(mode >> 8), (byte)mode, 0, 0]); // the one field that is big-endian
        body.Time(created);
        body.Time(modified);
        body.Fill(0, 16);
        body.Text("Loadout test 27", 64);
        body.Fill(0, 250 - (body.Length - start));
    }

    // CodeBreaker's RC4: the state is given, not made from a key.
    private static byte[] Rc4(byte[] bytes, byte[] state)
    {
        var s = (byte[])state.Clone();
        var (i, j) = (0, 0);
        return [.. bytes.Select(value =>
        {
            i = (i + 1) & 255;
            j = (j + s[i]) & 255;
            (s[i], s[j]) = (s[j], s[i]);
            return (byte)(value ^ s[(s[i] + s[j]) & 255]);
        })];
    }

    private sealed class Bytes
    {
        private readonly List<byte> _bytes = [];

        public int Length => _bytes.Count;

        public byte[] ToArray() => [.. _bytes];

        public void Add(ReadOnlySpan<byte> bytes) => _bytes.AddRange(bytes);

        public void Fill(byte value, int count) => Add(Enumerable.Repeat(value, count).ToArray());

        public void Word(uint value)
        {
            Span<byte> field = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(field, value);
            Add(field);
        }

        // A name or text in a field: its bytes, then zeros; one longer than the field is cut, so it has no 0 at its end.
        public void Text(string text, int field)
        {
            var bytes = new byte[field];
            Encoding.Latin1.GetBytes(text.Length > field ? text[..field] : text).CopyTo(bytes, 0);
            Add(bytes);
        }

        // A time as a card keeps it: Japan's, its year last.
        public void Time(DateTime utc)
        {
            var time = utc.AddHours(9);
            Add([0, (byte)time.Second, (byte)time.Minute, (byte)time.Hour, (byte)time.Day, (byte)time.Month, (byte)time.Year, (byte)(time.Year >> 8)]);
        }
    }
}

/// <summary>
/// LZARI's encoder, ported from Haruhiko Okumura's LZARI.C of 4/7/1989 ("Use, distribute, and modify this program freely."),
/// for the tests' .max files. Its streams start with the size they give.
/// </summary>
internal sealed class LzariEncoder
{
    private const int N = 4096;
    private const int F = 60;
    private const int Threshold = 2;
    private const int Nil = N;
    private const int Characters = 256 - Threshold + F;
    private const uint Q1 = 1 << 15;
    private const uint Q2 = 2 * Q1;
    private const uint Q3 = 3 * Q1;
    private const uint Q4 = 4 * Q1;

    private readonly List<byte> _output = [];
    private readonly byte[] _text = new byte[N + F - 1];
    private readonly int[] _left = new int[N + 1];
    private readonly int[] _right = new int[N + 257];
    private readonly int[] _parent = new int[N + 1];
    private readonly int[] _symbols = new int[Characters];
    private readonly int[] _characters = new int[Characters + 1];
    private readonly uint[] _frequency = new uint[Characters + 1];
    private readonly uint[] _cumulative = new uint[Characters + 1];
    private readonly uint[] _positions = new uint[N + 1];
    private int _matchPosition;
    private int _matchLength;
    private uint _low;
    private uint _high = Q4;
    private int _shifts;
    private int _buffer;
    private int _mask = 128;

    private LzariEncoder()
    {
        for (var symbol = Characters; symbol >= 1; symbol--)
        {
            _symbols[symbol - 1] = symbol;
            _characters[symbol] = symbol - 1;
            _frequency[symbol] = 1;
            _cumulative[symbol - 1] = _cumulative[symbol] + 1;
        }

        for (var i = N; i >= 1; i--)
        {
            _positions[i - 1] = _positions[i] + (uint)(10000 / (i + 200));
        }

        Array.Fill(_right, Nil, N + 1, 256);
        Array.Fill(_parent, Nil, 0, N);
    }

    public static byte[] Encode(byte[] input)
    {
        var encoder = new LzariEncoder();
        encoder._output.AddRange(BitConverter.GetBytes((uint)input.Length));
        if (input.Length > 0)
        {
            encoder.EncodeAll(input);
        }

        return [.. encoder._output];
    }

    private void EncodeAll(byte[] input)
    {
        var read = 0;
        var s = 0;
        var r = N - F;
        _text.AsSpan(0, r).Fill((byte)' ');
        var length = 0;
        while (length < F && read < input.Length)
        {
            _text[r + length++] = input[read++];
        }

        for (var i = 1; i <= F; i++)
        {
            Insert(r - i);
        }

        Insert(r);
        do
        {
            _matchLength = Math.Min(_matchLength, length);
            if (_matchLength <= Threshold)
            {
                _matchLength = 1;
                EncodeCharacter(_text[r]);
            }
            else
            {
                EncodeCharacter(255 - Threshold + _matchLength);
                EncodePosition(_matchPosition - 1);
            }

            var last = _matchLength;
            var taken = 0;
            for (; taken < last && read < input.Length; taken++)
            {
                Delete(s);
                _text[s] = input[read];
                if (s < F - 1)
                {
                    _text[s + N] = input[read];
                }

                read++;
                s = (s + 1) & (N - 1);
                r = (r + 1) & (N - 1);
                Insert(r);
            }

            for (; taken < last; taken++)
            {
                Delete(s);
                s = (s + 1) & (N - 1);
                r = (r + 1) & (N - 1);
                if (--length > 0)
                {
                    Insert(r);
                }
            }
        }
        while (length > 0);

        _shifts++;
        Output(_low < Q1 ? 0 : 1);
        for (var i = 0; i < 7; i++)
        {
            PutBit(0);
        }
    }

    private void Insert(int r)
    {
        var compared = 1;
        var p = N + 1 + _text[r];
        _right[r] = _left[r] = Nil;
        _matchLength = 0;
        while (true)
        {
            var children = compared >= 0 ? _right : _left;
            if (children[p] == Nil)
            {
                children[p] = r;
                _parent[r] = p;
                return;
            }

            p = children[p];
            var i = 1;
            for (; i < F; i++)
            {
                compared = _text[r + i] - _text[p + i];
                if (compared != 0)
                {
                    break;
                }
            }

            if (i > Threshold)
            {
                if (i > _matchLength)
                {
                    _matchPosition = (r - p) & (N - 1);
                    _matchLength = i;
                    if (i >= F)
                    {
                        break;
                    }
                }
                else if (i == _matchLength)
                {
                    _matchPosition = Math.Min(_matchPosition, (r - p) & (N - 1));
                }
            }
        }

        _parent[r] = _parent[p];
        _left[r] = _left[p];
        _right[r] = _right[p];
        _parent[_left[p]] = r;
        _parent[_right[p]] = r;
        Replace(p, r);
    }

    private void Delete(int p)
    {
        if (_parent[p] == Nil)
        {
            return;
        }

        int q;
        if (_right[p] == Nil)
        {
            q = _left[p];
        }
        else if (_left[p] == Nil)
        {
            q = _right[p];
        }
        else
        {
            q = _left[p];
            if (_right[q] != Nil)
            {
                do
                {
                    q = _right[q];
                }
                while (_right[q] != Nil);
                _right[_parent[q]] = _left[q];
                _parent[_left[q]] = _parent[q];
                _left[q] = _left[p];
                _parent[_left[p]] = q;
            }

            _right[q] = _right[p];
            _parent[_right[p]] = q;
        }

        _parent[q] = _parent[p];
        Replace(p, q);
    }

    // The node takes p's place under p's parent, and p leaves the tree.
    private void Replace(int p, int node)
    {
        if (_right[_parent[p]] == p)
        {
            _right[_parent[p]] = node;
        }
        else
        {
            _left[_parent[p]] = node;
        }

        _parent[p] = Nil;
    }

    private void EncodeCharacter(int character)
    {
        var symbol = _symbols[character];
        Narrow(_cumulative[symbol - 1], _cumulative[symbol], _cumulative[0]);
        if (_cumulative[0] >= Q1 - 1)
        {
            var sum = 0u;
            for (var i = Characters; i > 0; i--)
            {
                _cumulative[i] = sum;
                sum += _frequency[i] = (_frequency[i] + 1) >> 1;
            }

            _cumulative[0] = sum;
        }

        var at = symbol;
        while (_frequency[at] == _frequency[at - 1])
        {
            at--;
        }

        if (at < symbol)
        {
            (_characters[at], _characters[symbol]) = (_characters[symbol], _characters[at]);
            _symbols[_characters[at]] = at;
            _symbols[_characters[symbol]] = symbol;
        }

        _frequency[at]++;
        while (--at >= 0)
        {
            _cumulative[at]++;
        }
    }

    private void EncodePosition(int position) => Narrow(_positions[position], _positions[position + 1], _positions[0]);

    private void Narrow(uint above, uint below, uint total)
    {
        var range = _high - _low;
        _high = _low + (range * above / total);
        _low += range * below / total;
        while (true)
        {
            if (_high <= Q2)
            {
                Output(0);
            }
            else if (_low >= Q2)
            {
                Output(1);
                _low -= Q2;
                _high -= Q2;
            }
            else if (_low >= Q1 && _high <= Q3)
            {
                _shifts++;
                _low -= Q1;
                _high -= Q1;
            }
            else
            {
                return;
            }

            _low += _low;
            _high += _high;
        }
    }

    private void Output(int bit)
    {
        PutBit(bit);
        for (; _shifts > 0; _shifts--)
        {
            PutBit(1 - bit);
        }
    }

    private void PutBit(int bit)
    {
        _buffer |= bit == 0 ? 0 : _mask;
        _mask >>= 1;
        if (_mask == 0)
        {
            _output.Add((byte)_buffer);
            _buffer = 0;
            _mask = 128;
        }
    }
}
