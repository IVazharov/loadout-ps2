using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using System.Text;

namespace Loadout.Cards;

/// <summary>
/// Synthetic <c>icon.sys</c> and save icon files, and the stills the renderer is compared with as small PNGs. Nothing
/// here comes from a game.
/// </summary>
internal static class IconFixtures
{
    public const int Uncompressed = 0x07;

    public const int Compressed = 0x0F;

    public const int Untextured = 0x03;

    /// <summary>An uncompressed texture, each triangle in one colour.</summary>
    public const int Flat = 0x06;

    private const int TextureSize = 128;

    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(932)!;

    /// <summary>The lights of the committed stills: a white one from the top left in front, a weak amber one from the right (each direction is the way it shines, y down), and a grey ambient.</summary>
    public static byte[] StillSys() => Sys(
        Wide("LOADOUT TEST"),
        breakAt: 14,
        lightDirections: [new(0.4f, 0.8f, 0.6f), new(-1f, 0f, 0.2f), Vector3.Zero],
        lightColours: [new(0.6f, 0.6f, 0.6f), new(0.3f, 0.2f, 0f), Vector3.Zero],
        ambient: new(0.45f, 0.45f, 0.45f));

    /// <summary>Shift-JIS bytes of <paramref name="text"/> in full-width letters, two bytes each, as games write titles.</summary>
    public static byte[] Wide(string text)
        => ShiftJis.GetBytes(string.Concat(text.Select(letter => letter == ' ' ? (char)0x3000 : (char)(letter + 0xFEE0))));

    public static byte[] Sys(
        byte[] title,
        int breakAt,
        Vector3[]? lightDirections = null,
        Vector3[]? lightColours = null,
        Vector3? ambient = null)
    {
        var file = new byte[964];
        "PS2D"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(6), (ushort)breakAt);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(12), 0x60);

        // The background's corners: top left, top right, bottom left, bottom right.
        uint[][] corners = [[10, 20, 30, 0], [40, 50, 60, 0], [70, 80, 90, 0], [100, 110, 300, 128]];
        for (var corner = 0; corner < 4; corner++)
        {
            for (var channel = 0; channel < 4; channel++)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(16 + (corner * 16) + (channel * 4)), corners[corner][channel]);
            }
        }

        for (var light = 0; light < 3; light++)
        {
            WriteVector(file.AsSpan(80 + (light * 16)), (lightDirections ?? [Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ])[light]);
            WriteVector(file.AsSpan(128 + (light * 16)), (lightColours ?? [Vector3.Zero, Vector3.Zero, Vector3.Zero])[light]);
        }

        WriteVector(file.AsSpan(176), ambient ?? new Vector3(0.5f));
        title.CopyTo(file, 192);
        Encoding.Latin1.GetBytes("list.ico").CopyTo(file, 260);
        Encoding.Latin1.GetBytes("copy.ico").CopyTo(file, 324);
        Encoding.Latin1.GetBytes("delete.ico").CopyTo(file, 388);
        return file;
    }

    /// <summary>
    /// A box turned to show three sides, with a white "L" on its blue front, an amber top and green sides and back, and a
    /// small white box coloured by its vertices in front of it, which comes first in the file, so the main box hides it
    /// unless the nearest surface wins. <paramref name="shapes"/> past the first hold other places, so reading the wrong
    /// one shows.
    /// </summary>
    public static byte[] Box(int textureType = Uncompressed, int shapes = 1)
    {
        var vertices = new List<Vertex>();
        var white = new Vector2(0.75f, 0.75f);
        AddBox(vertices, new(1f, 2f, -9f), new(6f, 7f, -6.2f), [white, white, white, white, white, white], cell: 0.1f, [
            new(255, 64, 64, 128), new(64, 64, 255, 128)]);
        AddBox(
            vertices,
            new(-6f, -7f, -6f),
            new(6f, 7f, 6f),
            [new(0f, 0f), new(0.5f, 0f), new(0f, 0.5f), new(0f, 0.5f), new(0f, 0.5f), new(0f, 0.5f)],
            cell: 0.5f,
            [new(128, 128, 128, 128), new(128, 128, 128, 128)]);
        var turn = Matrix4x4.CreateRotationY(0.5f) * Matrix4x4.CreateRotationX(0.4f);
        return Icon(
            [.. vertices.Select(vertex => vertex with
            {
                Position = Vector3.Transform(vertex.Position, turn) + new Vector3(0f, -10f, 0f),
                Normal = Vector3.Transform(vertex.Normal, turn),
            })],
            shapes,
            textureType,
            BoxTexture());
    }

    /// <summary>
    /// One flat square, 16 wide and 16 tall around the icon's middle, with a texture of one colour and one vertex colour,
    /// seen from in front or from behind; <paramref name="z"/> takes it away from the viewer and <paramref name="scale"/>
    /// makes it larger around that middle.
    /// </summary>
    public static byte[] Square(
        ushort pixel, Rgba colour, int textureType = Uncompressed, Vector3? normal = null, bool fromBehind = false, float z = 0f, float scale = 1f)
    {
        var vertices = new List<Vertex>();
        AddFace(
            vertices,
            fromBehind
                ? [new(8, -18, 0), new(-8, -18, 0), new(-8, -2, 0), new(8, -2, 0)]
                : [new(-8, -18, 0), new(8, -18, 0), new(8, -2, 0), new(-8, -2, 0)],
            normal ?? -Vector3.UnitZ,
            Vector2.Zero,
            1f,
            [colour, colour, colour, colour]);
        var texture = new ushort[TextureSize * TextureSize];
        Array.Fill(texture, pixel);
        var middle = new Vector3(0f, -10f, 0f);
        return Icon(
            [.. vertices.Select(vertex => vertex with { Position = ((vertex.Position - middle) * scale) + middle + new Vector3(0f, 0f, z) })],
            1,
            textureType,
            texture);
    }

    /// <summary>The whole icon file, from its vertices.</summary>
    public static byte[] Icon(IReadOnlyList<Vertex> vertices, int shapes, int textureType, ushort[] texture)
        => Icon(vertices, shapes, textureType, (textureType & 8) != 0 ? Pack(texture) : Raw(texture));

    /// <summary>The whole icon file, with a texture's bytes as they stand in it: packed when the type says so.</summary>
    public static byte[] Icon(IReadOnlyList<Vertex> vertices, int shapes, int textureType, byte[] texture)
    {
        using var file = new MemoryStream();
        using var writer = new BinaryWriter(file);
        writer.Write(0x010000u);
        writer.Write((uint)shapes);
        writer.Write((uint)textureType);
        writer.Write(1f);
        writer.Write((uint)vertices.Count);
        foreach (var vertex in vertices)
        {
            for (var shape = 0; shape < shapes; shape++)
            {
                WriteFixed(writer, vertex.Position * (shape == 0 ? 1f : 0.25f), 1024);
            }

            WriteFixed(writer, vertex.Normal, 4096);
            writer.Write((short)MathF.Round(vertex.Texture.X * 4096));
            writer.Write((short)MathF.Round(vertex.Texture.Y * 4096));
            writer.Write([vertex.Colour.R, vertex.Colour.G, vertex.Colour.B, vertex.Colour.A]);
        }

        // The animation: one frame for each shape, each with two keys (the count takes in the first one).
        writer.Write(1u);
        writer.Write(60u);
        writer.Write(0.5f);
        writer.Write(2u);
        writer.Write((uint)shapes);
        for (var shape = 0; shape < shapes; shape++)
        {
            writer.Write((uint)shape);
            writer.Write(2u);
            writer.Write(0f);
            writer.Write(1f);
            writer.Write(30f);
            writer.Write(0f);
        }

        if ((textureType & 12) == 12)
        {
            writer.Write((uint)texture.Length);
        }

        if ((textureType & 4) != 0)
        {
            writer.Write(texture);
        }

        writer.Flush();
        return file.ToArray();
    }

    public static ushort Pixel(int r, int g, int b) => (ushort)((r >> 3) | (g >> 3 << 5) | (b >> 3 << 10) | 0x8000);

    /// <summary>The texture's run-length packing: a count and the pixel it repeats, or 0x10000 less a count of pixels as they are.</summary>
    public static byte[] Pack(ushort[] pixels)
    {
        using var packed = new MemoryStream();
        using var writer = new BinaryWriter(packed);
        var at = 0;
        while (at < pixels.Length)
        {
            var run = Run(pixels, at);
            if (run >= 3)
            {
                writer.Write((ushort)run);
                writer.Write(pixels[at]);
                at += run;
                continue;
            }

            var count = 0;
            while (at + count < pixels.Length && count < 0x100 && Run(pixels, at + count) < 3)
            {
                count++;
            }

            writer.Write((ushort)(0x10000 - count));
            for (var i = 0; i < count; i++)
            {
                writer.Write(pixels[at + i]);
            }

            at += count;
        }

        writer.Flush();
        return packed.ToArray();
    }

    /// <summary>A still as the renderer gives it (BGRA32, premultiplied), from a committed PNG.</summary>
    public static byte[] ReadStill(string name)
        => FromPng(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Cards", "CardFixtures", "Icons", name)));

    /// <summary>The still as a PNG of 8-bit RGBA, not premultiplied, one filter-0 row after another.</summary>
    public static byte[] ToPng(byte[] still, int size)
    {
        var raw = new byte[size * ((size * 4) + 1)];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var from = still.AsSpan(((y * size) + x) * 4, 4);
                var to = raw.AsSpan((y * ((size * 4) + 1)) + 1 + (x * 4), 4);
                for (var channel = 0; channel < 3 && from[3] > 0; channel++)
                {
                    to[channel] = (byte)Math.Min(255, ((from[2 - channel] * 255) + (from[3] / 2)) / from[3]);
                }

                to[3] = from[3];
            }
        }

        return TinyImages.EncodePng(size, size, raw, colourType: 6);
    }

    private static byte[] FromPng(byte[] png)
    {
        var size = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16));
        using var data = new MemoryStream();
        for (var at = 8; at < png.Length;)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
            if (png.AsSpan(at + 4, 4).SequenceEqual("IDAT"u8))
            {
                data.Write(png, at + 8, length);
            }

            at += length + 12;
        }

        data.Position = 0;
        using var zlib = new ZLibStream(data, CompressionMode.Decompress);
        var raw = new byte[size * ((size * 4) + 1)];
        zlib.ReadExactly(raw);
        var still = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
        {
            var row = raw.AsSpan(y * ((size * 4) + 1), (size * 4) + 1);
            Assert.Equal(0, row[0]);
            for (var x = 0; x < size; x++)
            {
                var from = row.Slice(1 + (x * 4), 4);
                var to = still.AsSpan(((y * size) + x) * 4, 4);
                for (var channel = 0; channel < 3; channel++)
                {
                    to[2 - channel] = (byte)(((from[channel] * from[3]) + 127) / 255);
                }

                to[3] = from[3];
            }
        }

        return still;
    }

    private static byte[] Raw(ushort[] pixels)
    {
        var raw = new byte[pixels.Length * 2];
        for (var i = 0; i < pixels.Length; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(i * 2), pixels[i]);
        }

        return raw;
    }

    private static int Run(ushort[] pixels, int at)
    {
        var run = 1;
        while (at + run < pixels.Length && pixels[at + run] == pixels[at] && run < 0x7FFF)
        {
            run++;
        }

        return run;
    }

    private static ushort[] BoxTexture()
    {
        var pixels = new ushort[TextureSize * TextureSize];
        for (var y = 0; y < TextureSize; y++)
        {
            for (var x = 0; x < TextureSize; x++)
            {
                var letter = (x is >= 14 and < 26 && y is >= 10 and < 54) || (x is >= 14 and < 50 && y is >= 42 and < 54);
                pixels[(y * TextureSize) + x] = (x < 64, y < 64) switch
                {
                    (true, true) => letter ? Pixel(255, 255, 255) : Pixel(16, 48, 160),
                    (false, true) => Pixel(224, 152 + (x / 4), 24),
                    (true, false) => Pixel(32, 160, 48),
                    _ => Pixel(255, 255, 255),
                };
            }
        }

        return pixels;
    }

    // Front, top, left, right, bottom, then back; the colours go from the top two corners to the bottom two.
    private static void AddBox(List<Vertex> vertices, Vector3 min, Vector3 max, Vector2[] cells, float cell, Rgba[] colours)
    {
        Rgba[] shades = [colours[0], colours[0], colours[1], colours[1]];
        AddFace(vertices, [new(min.X, min.Y, min.Z), new(max.X, min.Y, min.Z), new(max.X, max.Y, min.Z), new(min.X, max.Y, min.Z)], -Vector3.UnitZ, cells[0], cell, shades);
        AddFace(vertices, [new(min.X, min.Y, max.Z), new(max.X, min.Y, max.Z), new(max.X, min.Y, min.Z), new(min.X, min.Y, min.Z)], -Vector3.UnitY, cells[1], cell, shades);
        AddFace(vertices, [new(min.X, min.Y, max.Z), new(min.X, min.Y, min.Z), new(min.X, max.Y, min.Z), new(min.X, max.Y, max.Z)], -Vector3.UnitX, cells[2], cell, shades);
        AddFace(vertices, [new(max.X, min.Y, min.Z), new(max.X, min.Y, max.Z), new(max.X, max.Y, max.Z), new(max.X, max.Y, min.Z)], Vector3.UnitX, cells[3], cell, shades);
        AddFace(vertices, [new(min.X, max.Y, min.Z), new(max.X, max.Y, min.Z), new(max.X, max.Y, max.Z), new(min.X, max.Y, max.Z)], Vector3.UnitY, cells[4], cell, shades);
        AddFace(vertices, [new(max.X, min.Y, max.Z), new(min.X, min.Y, max.Z), new(min.X, max.Y, max.Z), new(max.X, max.Y, max.Z)], Vector3.UnitZ, cells[5], cell, shades);
    }

    // The corners run top left, top right, bottom right, bottom left, as the texture's cell does; each triangle runs the
    // other way around, as a surface seen from in front does in games' icons.
    private static void AddFace(List<Vertex> vertices, Vector3[] corners, Vector3 normal, Vector2 at, float cell, Rgba[] colours)
    {
        Vector2[] texture = [at, at + new Vector2(cell, 0), at + new Vector2(cell), at + new Vector2(0, cell)];
        foreach (var corner in (int[])[0, 2, 1, 0, 3, 2])
        {
            vertices.Add(new Vertex(corners[corner], normal, texture[corner], colours[corner]));
        }
    }

    private static void WriteFixed(BinaryWriter writer, Vector3 value, float one)
    {
        writer.Write((short)MathF.Round(value.X * one));
        writer.Write((short)MathF.Round(value.Y * one));
        writer.Write((short)MathF.Round(value.Z * one));
        writer.Write((ushort)0x0400);
    }

    private static void WriteVector(Span<byte> at, Vector3 value)
    {
        BinaryPrimitives.WriteSingleLittleEndian(at, value.X);
        BinaryPrimitives.WriteSingleLittleEndian(at[4..], value.Y);
        BinaryPrimitives.WriteSingleLittleEndian(at[8..], value.Z);
    }

    /// <summary>One vertex of a synthetic icon, its place and normal in the file's axes (y down, the viewer at -z), an icon being at most 20 tall.</summary>
    internal readonly record struct Vertex(Vector3 Position, Vector3 Normal, Vector2 Texture, Rgba Colour);
}
