using System.Buffers.Binary;
using System.IO.Compression;

namespace Loadout.Fakes;

/// <summary>Reads back a PNG that Loadout wrote with a palette (colour type 3, a byte a pixel, no filter), as a second pair of eyes on it.</summary>
internal sealed class PngPixels
{
    public PngPixels(byte[] png)
    {
        using var packed = new MemoryStream();
        for (var at = 8; at < png.Length;)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
            var data = png.AsSpan(at + 8, length);
            var type = System.Text.Encoding.ASCII.GetString(png, at + 4, 4);
            Chunks.Add(type);
            if (type == "IHDR")
            {
                (Width, Height) = (BinaryPrimitives.ReadInt32BigEndian(data), BinaryPrimitives.ReadInt32BigEndian(data[4..]));
                (Depth, ColourType, Interlace) = (data[8], data[9], data[12]);
            }
            else if (type == "PLTE")
            {
                Palette = data.ToArray();
            }
            else if (type == "tRNS")
            {
                SeeThrough = data.ToArray();
            }
            else if (type == "IDAT")
            {
                packed.Write(data);
            }

            at += 12 + length;
        }

        packed.Position = 0;
        using var zlib = new ZLibStream(packed, CompressionMode.Decompress);
        using var rows = new MemoryStream();
        zlib.CopyTo(rows);
        _rows = rows.ToArray();
    }

    private readonly byte[] _rows;

    public List<string> Chunks { get; } = [];

    public int Width { get; }

    public int Height { get; }

    public byte Depth { get; }

    public byte ColourType { get; }

    public byte Interlace { get; }

    public byte[] Palette { get; } = [];

    public byte[] SeeThrough { get; } = [];

    public int Colours => Palette.Length / 3;

    public (byte R, byte G, byte B, byte A) this[int x, int y]
    {
        get
        {
            Assert.Equal(0, _rows[y * (Width + 1)]);
            var index = _rows[(y * (Width + 1)) + 1 + x];
            return (Palette[index * 3], Palette[(index * 3) + 1], Palette[(index * 3) + 2], index < SeeThrough.Length ? SeeThrough[index] : (byte)255);
        }
    }
}
