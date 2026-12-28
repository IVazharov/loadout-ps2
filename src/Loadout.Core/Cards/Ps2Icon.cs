using System.Buffers.Binary;
using System.Numerics;

namespace Loadout.Cards;

/// <summary>An icon's animation header: how long it is and how fast it plays, where it starts, and how many frames it has.</summary>
public readonly record struct IconAnimation(uint Length, float Speed, uint PlayOffset, uint Frames);

/// <summary>
/// A save's icon (<c>.ico</c> or <c>.icn</c>): triangles, each vertex with a place for each of the icon's shapes, a
/// normal, texture coordinates and a colour; an animation that moves between the shapes; and a 128 x 128 texture.
/// The axes are the file's: x right, y down with the ground at 0, and the viewer at -z. An icon is at most 20 tall.
/// </summary>
public sealed class Ps2Icon
{
    /// <summary>The texture's width and height.</summary>
    public const int TextureSize = 128;

    /// <summary>The most vertices the PS2's browser takes, in an icon of one shape.</summary>
    public const int MaxVertices = 1_800;

    private const uint Magic = 0x010000;
    private const uint AnimationTag = 1;
    private const int HeaderBytes = 20;
    private const int PlaceBytes = 8;
    private const int RestBytes = 16;
    private const int FrameBytes = 8;
    private const int KeyBytes = 8;
    private const uint IsSmooth = 1;
    private const uint HasTexture = 4;
    private const uint IsPacked = 8;
    private const float PlaceScale = 1024f;
    private const float Scale = 4096f;

    private Ps2Icon(IReadOnlyList<Vector3[]> shapes, int vertices, bool smooth)
    {
        Shapes = shapes;
        Smooth = smooth;
        Normals = new Vector3[vertices];
        TextureCoordinates = new Vector2[vertices];
        Colours = new Rgba[vertices];
    }

    /// <summary>Each shape's vertices; three make a triangle.</summary>
    public IReadOnlyList<Vector3[]> Shapes { get; }

    /// <summary>Whether a triangle's colour goes smoothly from corner to corner; otherwise it has its last vertex's.</summary>
    public bool Smooth { get; }

    /// <summary>Each vertex's normal.</summary>
    public Vector3[] Normals { get; }

    /// <summary>Each vertex's place in the texture, 0 to 1; past those the texture repeats.</summary>
    public Vector2[] TextureCoordinates { get; }

    /// <summary>Each vertex's colour. On a texture, 128 leaves it as it is.</summary>
    public Rgba[] Colours { get; }

    public IconAnimation Animation { get; private set; }

    /// <summary>The texture's pixels from the top left, RGB5A1 with red in the low bits; null for an icon without one.</summary>
    public ushort[]? Texture { get; private set; }

    /// <summary>Reads an icon; null for a file that isn't one, is cut short, or holds counts past its end.</summary>
    public static Ps2Icon? Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < HeaderBytes || Word(bytes, 0) != Magic)
        {
            return null;
        }

        var shapes = Word(bytes, 4);
        var textureType = Word(bytes, 8);
        var vertices = Word(bytes, 16);
        if (shapes is not (1 or 2 or 4 or 6 or 8) || vertices is 0 or > MaxVertices || vertices % 3 != 0 || bytes.Length - HeaderBytes < vertices * ((shapes * (long)PlaceBytes) + RestBytes))
        {
            return null;
        }

        var icon = new Ps2Icon([.. Enumerable.Range(0, (int)shapes).Select(_ => new Vector3[vertices])], (int)vertices, (textureType & IsSmooth) != 0);
        var rest = icon.ReadVertices(bytes[HeaderBytes..]);
        return icon.ReadAnimation(ref rest) && icon.ReadTexture(rest, textureType) ? icon : null;
    }

    private ReadOnlySpan<byte> ReadVertices(ReadOnlySpan<byte> rest)
    {
        for (var vertex = 0; vertex < Normals.Length; vertex++)
        {
            foreach (var shape in Shapes)
            {
                shape[vertex] = new Vector3(Number(rest, 0), Number(rest, 2), Number(rest, 4)) / PlaceScale;
                rest = rest[PlaceBytes..];
            }

            Normals[vertex] = new Vector3(Number(rest, 0), Number(rest, 2), Number(rest, 4)) / Scale;
            TextureCoordinates[vertex] = new Vector2(Number(rest, 8), Number(rest, 10)) / Scale;
            Colours[vertex] = new Rgba(rest[12], rest[13], rest[14], rest[15]);
            rest = rest[RestBytes..];
        }

        return rest;
    }

    private bool ReadAnimation(ref ReadOnlySpan<byte> rest)
    {
        if (rest.Length < HeaderBytes || Word(rest, 0) != AnimationTag)
        {
            return false;
        }

        Animation = new IconAnimation(Word(rest, 4), BinaryPrimitives.ReadSingleLittleEndian(rest[8..]), Word(rest, 12), Word(rest, 16));
        rest = rest[HeaderBytes..];
        for (var frame = 0u; frame < Animation.Frames; frame++)
        {
            // A frame is its shape and how many keys follow, each a time and a value.
            if (rest.Length < FrameBytes || rest.Length - FrameBytes < Word(rest, 4) * (long)KeyBytes)
            {
                return false;
            }

            rest = rest[(FrameBytes + ((int)Word(rest, 4) * KeyBytes))..];
        }

        return true;
    }

    private bool ReadTexture(ReadOnlySpan<byte> rest, uint textureType)
    {
        if ((textureType & HasTexture) == 0)
        {
            return true;
        }

        if ((textureType & IsPacked) != 0)
        {
            if (rest.Length < sizeof(uint) || rest.Length - sizeof(uint) < Word(rest, 0))
            {
                return false;
            }

            Texture = Unpack(rest.Slice(sizeof(uint), (int)Word(rest, 0)));
            return Texture is not null;
        }

        if (rest.Length < TextureSize * TextureSize * sizeof(ushort))
        {
            return false;
        }

        Texture = new ushort[TextureSize * TextureSize];
        ReadPixels(rest, Texture);
        return true;
    }

    // Units of 16 bits: a code under 0x8000 repeats the pixel after it that many times, a code of 0 nothing; from 0x8000
    // on, 0x10000 less the code is how many pixels follow as they are. Icons made to break into a PS2 unpack to more.
    private static ushort[]? Unpack(ReadOnlySpan<byte> packed)
    {
        var pixels = new ushort[TextureSize * TextureSize];
        var left = pixels.AsSpan();
        while (packed.Length >= sizeof(ushort))
        {
            var code = BinaryPrimitives.ReadUInt16LittleEndian(packed);
            packed = packed[sizeof(ushort)..];
            var repeats = code < 0x8000;
            var count = repeats ? code : 0x10000 - code;
            var bytes = (repeats ? Math.Min(count, 1) : count) * sizeof(ushort);
            if (count > left.Length || bytes > packed.Length)
            {
                return null;
            }

            if (!repeats)
            {
                ReadPixels(packed, left[..count]);
            }
            else if (count > 0)
            {
                left[..count].Fill(BinaryPrimitives.ReadUInt16LittleEndian(packed));
            }

            left = left[count..];
            packed = packed[bytes..];
        }

        return left.IsEmpty && packed.IsEmpty ? pixels : null;
    }

    private static void ReadPixels(ReadOnlySpan<byte> bytes, Span<ushort> pixels)
    {
        for (var pixel = 0; pixel < pixels.Length; pixel++)
        {
            pixels[pixel] = BinaryPrimitives.ReadUInt16LittleEndian(bytes[(pixel * sizeof(ushort))..]);
        }
    }

    private static uint Word(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadUInt32LittleEndian(bytes[at..]);

    private static float Number(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadInt16LittleEndian(bytes[at..]);
}
