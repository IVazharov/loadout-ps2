using System.Buffers.Binary;
using System.Numerics;
using Loadout.Setup;

namespace Loadout.Cards;

public sealed class IconRendererTests
{
    private static readonly Rgba Plain = new(128, 128, 128, 128);

    [Theory]
    [InlineData(IconFixtures.Uncompressed, 1, 40)]
    [InlineData(IconFixtures.Uncompressed, 1, 96)]
    [InlineData(IconFixtures.Compressed, 1, 40)]
    [InlineData(IconFixtures.Compressed, 1, 96)]
    [InlineData(IconFixtures.Compressed, 4, 96)]
    public void TheBoxLooksAsItsStill(int textureType, int shapes, int size)
    {
        var icon = Ps2Icon.Parse(IconFixtures.Box(textureType, shapes))!;

        var still = IconRenderer.Render(icon, IconSys.Parse(IconFixtures.StillSys()), size);

        AssertLooksAs(IconFixtures.ReadStill($"box-{size}.png"), still);
    }

    [Fact]
    public void AnIconWithoutATextureAndWithoutIconSysLooksAsItsStill()
    {
        var icon = Ps2Icon.Parse(IconFixtures.Box(IconFixtures.Untextured))!;

        AssertLooksAs(IconFixtures.ReadStill("box-untextured-40.png"), IconRenderer.Render(icon, null, 40));
    }

    [Fact]
    public void TheIconsPartsRead()
    {
        var icon = Ps2Icon.Parse(IconFixtures.Box(IconFixtures.Compressed, shapes: 2))!;

        Assert.Equal(2, icon.Shapes.Count);
        Assert.Equal(72, icon.Shapes[0].Length);
        Assert.Equal(icon.Shapes[0][5] * 0.25f, icon.Shapes[1][5], Close);
        Assert.Equal(new Vector2(0.75f, 0.75f), icon.TextureCoordinates[0]);
        Assert.Equal(new Rgba(255, 64, 64, 128), icon.Colours[0]);
        Assert.True(icon.Smooth);
        Assert.Equal(new IconAnimation(60, 0.5f, 2, 2), icon.Animation);
        Assert.Equal(IconFixtures.Pixel(16, 48, 160), icon.Texture![0]);
        Assert.Equal(Ps2Icon.Parse(IconFixtures.Box())!.Texture, icon.Texture);
        Assert.Null(Ps2Icon.Parse(IconFixtures.Box(IconFixtures.Untextured))!.Texture);
    }

    [Fact]
    public void APlaceIsInThe1024thsAndANormalInThe4096ths()
    {
        var icon = Ps2Icon.Parse(IconFixtures.Square(0, Plain))!;

        Assert.Equal(new Vector3(-8f, -18f, 0f), icon.Shapes[0][0]);
        Assert.Equal(-Vector3.UnitZ, icon.Normals[0]);
    }

    [Theory]
    [InlineData(0x03, false)] // no texture
    [InlineData(0x0B, false)] // packed means nothing without one
    [InlineData(0x05, true)]
    [InlineData(0x06, true)]
    [InlineData(0x0C, true)]
    public void BitTwoOfTheTypeIsTheTexture(int textureType, bool textured)
        => Assert.Equal(textured, Ps2Icon.Parse(IconFixtures.Box(textureType))!.Texture is not null);

    [Theory]
    [InlineData(IconFixtures.Uncompressed)]
    [InlineData(IconFixtures.Compressed)]
    [InlineData(IconFixtures.Untextured)]
    public void AnIconCutShortAnywhereIsntOne(int textureType)
    {
        var file = IconFixtures.Box(textureType, shapes: 2);

        for (var length = 0; length < file.Length; length += length < 5_000 ? 1 : 97)
        {
            Assert.Null(Ps2Icon.Parse(file.AsSpan(0, length)));
        }

        Assert.Null(Ps2Icon.Parse(file.AsSpan(0, file.Length - 1)));
        Assert.NotNull(Ps2Icon.Parse(file));
        Assert.NotNull(Ps2Icon.Parse([.. file, 0, 0, 0])); // games leave bytes after it
    }

    [Theory]
    [InlineData(0, 0x010001u)] // magic
    [InlineData(4, 0u)] // shapes: 1, 2, 4, 6 or 8, as the PS2 takes
    [InlineData(4, 3u)]
    [InlineData(4, uint.MaxValue)]
    [InlineData(16, 0u)] // vertices, three to a triangle
    [InlineData(16, 71u)]
    [InlineData(16, 100_000u)]
    [InlineData(16, uint.MaxValue)]
    [InlineData(1748, 0u)] // the animation's tag, after 72 vertices of 24 bytes
    [InlineData(1764, uint.MaxValue)] // its frames
    [InlineData(1772, uint.MaxValue)] // the first frame's keys
    [InlineData(1792, uint.MaxValue)] // the packed texture's size
    [InlineData(1792, 100u)] // a packed texture that ends before 128 x 128 pixels
    [InlineData(1792, 101u)]
    public void AFileThatLiesIsntAnIcon(int offset, uint value)
    {
        var file = IconFixtures.Box(IconFixtures.Compressed);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(offset), value);

        Assert.Null(Ps2Icon.Parse(file));
    }

    [Fact]
    public void OnlyTheCountsThePs2TakesMakeAnIcon()
    {
        foreach (var shapes in (int[])[1, 2, 4, 6, 8])
        {
            Assert.NotNull(Ps2Icon.Parse(IconFixtures.Box(shapes: shapes)));
        }

        foreach (var shapes in (int[])[3, 5, 7, 9, 16])
        {
            Assert.Null(Ps2Icon.Parse(IconFixtures.Box(shapes: shapes)));
        }

        Assert.Null(Ps2Icon.Parse(IconFixtures.Icon([.. Triangle(Plain, Plain, Plain), .. Triangle(Plain, Plain, Plain).Take(1)], 1, IconFixtures.Untextured, Array.Empty<ushort>())));
    }

    [Fact]
    public void MoreVerticesThanAnyIconHasIsntOne()
    {
        var vertex = new IconFixtures.Vertex(Vector3.Zero, Vector3.UnitY, Vector2.Zero, Plain);

        Assert.NotNull(Ps2Icon.Parse(IconFixtures.Icon([.. Enumerable.Repeat(vertex, Ps2Icon.MaxVertices)], 1, IconFixtures.Untextured, Array.Empty<ushort>())));
        Assert.Null(Ps2Icon.Parse(IconFixtures.Icon([.. Enumerable.Repeat(vertex, Ps2Icon.MaxVertices + 3)], 1, IconFixtures.Untextured, Array.Empty<ushort>())));
    }

    [Fact]
    public void APackedTextureMustUnpackToExactlyItsPixels()
    {
        // A run of 16,384; with a code of 0 pixels after it; the same pixels as a run and as two long copies.
        Assert.NotNull(Unpacked(0x4000, 0x1234));
        Assert.NotNull(Unpacked(0x4000, 0x1234, 0x0000));
        Assert.NotNull(Unpacked(0x0000, 0x4000, 0x1234));
        Assert.Equal([0x1111, 0x2222, 0x2222], Unpacked([0xFFFE, 0x1111, 0x2222, 0x3FFE, 0x2222])!.Take(3));

        // A code from 0x8000 on is 0x10000 less it as they are: here 512 pixels as they are, which a threshold of 0xFF00 misses.
        var copied = Enumerable.Range(0, 512).Select(pixel => (ushort)pixel).ToArray();
        var unpacked = Unpacked([(ushort)0xFE00, .. copied, (ushort)(0x4000 - 512), (ushort)7])!;
        Assert.Equal(copied, unpacked.Take(512));
        Assert.Equal(7, unpacked[16_383]);

        // Too many, too few, a copy past the end of the file, and a run without its pixel.
        Assert.Null(Unpacked(0x4001, 0x1234));
        Assert.Null(Unpacked(0x4000, 0x1234, 0x0001, 0x1234));
        Assert.Null(Unpacked(0x3FFF, 0x1234));
        Assert.Null(Unpacked(0x3FFE, 0x1234, 0xFFFE, 0x1111));
        Assert.Null(Unpacked(0x4000));
    }

    [Fact]
    public void APackedTextureOfHalfAUnitIsntOne()
    {
        byte[] packed = [0x00, 0x40, 0x34, 0x12, 0x00];

        Assert.Null(Ps2Icon.Parse(IconFixtures.Icon(Triangle(Plain, Plain, Plain), 1, IconFixtures.Compressed, packed)));
    }

    [Fact]
    public void AStillIsPremultipliedOnATransparentGround()
    {
        var still = IconRenderer.Render(Ps2Icon.Parse(IconFixtures.Box())!, IconSys.Parse(IconFixtures.StillSys()), 40);

        Assert.Equal(40 * 40 * 4, still.Length);
        Assert.Equal(0, still[3]);
        Assert.Equal(255, Middle(still).A);
        for (var at = 0; at < still.Length; at += 4)
        {
            Assert.True(still[at] <= still[at + 3] && still[at + 1] <= still[at + 3] && still[at + 2] <= still[at + 3]);
        }
    }

    [Theory]
    [InlineData(0f, 16f, 16f, 80f, 80f)] // 24 units fill the still's 96 pixels: 16 take 64, around its middle
    [InlineData(10f, 18.6f, 18f, 77.4f, 76.7f)] // further away, and nearer the eye's height, which is 2 above the middle
    [InlineData(-10f, 12.9f, 13.6f, 83.1f, 83.9f)]
    public void ASurfaceIsWhereThePs2sCameraSeesIt(float z, float left, float top, float right, float bottom)
    {
        var (minX, minY, maxX, maxY) = Covered(IconRenderer.Render(
            Ps2Icon.Parse(IconFixtures.Square(IconFixtures.Pixel(255, 255, 255), Plain, z: z))!, null, 96));

        Assert.InRange(minX, left - 1f, left + 1f);
        Assert.InRange(minY, top - 1f, top + 1f);
        Assert.InRange(maxX + 1, right - 1f, right + 1f);
        Assert.InRange(maxY + 1, bottom - 1f, bottom + 1f);
    }

    [Fact]
    public void AnIconLargerThanTheStillIsMadeToFit()
    {
        var (minX, minY, maxX, maxY) = Covered(IconRenderer.Render(
            Ps2Icon.Parse(IconFixtures.Square(IconFixtures.Pixel(255, 255, 255), Plain, scale: 2.5f))!, null, 96));

        Assert.Equal((0, 0, 95, 95), (minX, minY, maxX, maxY));
    }

    [Theory]
    [InlineData(IconFixtures.Uncompressed)]
    [InlineData(0x05)]
    public void ASurfaceSeenFromBehindIsLeftOut(int textureType)
    {
        var front = Ps2Icon.Parse(IconFixtures.Square(IconFixtures.Pixel(128, 128, 128), Plain, textureType))!;
        var back = Ps2Icon.Parse(IconFixtures.Square(IconFixtures.Pixel(128, 128, 128), Plain, textureType, fromBehind: true))!;

        Assert.Equal(255, Middle(IconRenderer.Render(front, null, 40)).A);
        Assert.Equal(0, Middle(IconRenderer.Render(back, null, 40)).A);
    }

    [Fact]
    public void AFlatTriangleTakesItsLastVertexsColour()
    {
        var sys = IconSys.Parse(IconFixtures.Sys(IconFixtures.Wide("SAVE"), 8, ambient: Vector3.One));
        Rgba red = new(255, 0, 0, 0), green = new(0, 255, 0, 0), blue = new(0, 0, 255, 0);
        var flat = Ps2Icon.Parse(IconFixtures.Icon(Triangle(red, green, blue), 1, IconFixtures.Flat & ~4, Array.Empty<ushort>()))!;
        var smooth = Ps2Icon.Parse(IconFixtures.Icon(Triangle(red, green, blue), 1, IconFixtures.Untextured, Array.Empty<ushort>()))!;

        Assert.False(flat.Smooth);
        Assert.Equal((255, 0, 0, 255), Middle(IconRenderer.Render(flat, sys, 40)));
        Assert.All(new[] { Middle(IconRenderer.Render(smooth, sys, 40)) }, pixel => Assert.True(pixel is { B: > 0, G: > 0, R: > 0 }));
    }

    [Theory]
    [InlineData(128, 128)] // as it is
    [InlineData(64, 64)]
    [InlineData(255, 255)] // brighter, up to white
    public void AVertexColourOf128LeavesTheTextureAsItIs(int colour, int expected)
    {
        var icon = Ps2Icon.Parse(IconFixtures.Square(IconFixtures.Pixel(128, 128, 128), new((byte)colour, (byte)colour, (byte)colour, 0)))!;
        var sys = IconSys.Parse(IconFixtures.Sys(IconFixtures.Wide("SAVE"), 8, ambient: Vector3.One));

        Assert.InRange(Middle(IconRenderer.Render(icon, sys, 40)).G, expected - 2, expected + 2);
    }

    [Theory]
    [InlineData(0f, -1f, 0f, 0f, 1f, 0f)] // a face that looks up is lit by a light that shines down
    [InlineData(0f, 0f, -1f, 0f, 0f, 1f)] // one that looks at the viewer, by a light that shines away from them
    [InlineData(1f, 0f, 0f, -1f, 0f, 0f)] // one that looks right, by a light that shines left
    public void ALightShinesItsWay(float x, float y, float z, float lightX, float lightY, float lightZ)
    {
        var icon = Ps2Icon.Parse(IconFixtures.Square(IconFixtures.Pixel(128, 128, 128), Plain, normal: new(x, y, z)))!;

        Assert.InRange(Lit(new(lightX, lightY, lightZ)).R, 126, 130);
        Assert.Equal((0, 0, 0, 255), Lit(new(-lightX, -lightY, -lightZ)));

        (int B, int G, int R, int A) Lit(Vector3 direction) => Middle(IconRenderer.Render(
            icon,
            IconSys.Parse(IconFixtures.Sys(
                IconFixtures.Wide("SAVE"),
                8,
                lightDirections: [direction * 10, Vector3.Zero, Vector3.Zero],
                lightColours: [Vector3.One, Vector3.One, Vector3.One],
                ambient: Vector3.Zero)),
            40));
    }

    [Theory]
    [InlineData(0f, 0f, 1f, 248)] // towards the face: 0.5 and 0.5 leave the white as it is
    [InlineData(0f, 0f, -1f, 124)] // away from it: the ambient light alone
    [InlineData(0f, 0f, 0f, 124)] // no direction, no light
    public void ALightAddsToTheAmbientOne(float x, float y, float z, int expected)
    {
        var icon = Ps2Icon.Parse(IconFixtures.Square(IconFixtures.Pixel(255, 255, 255), Plain))!;
        var sys = IconSys.Parse(IconFixtures.Sys(
            IconFixtures.Wide("SAVE"),
            8,
            lightDirections: [new(x, y, z), Vector3.Zero, Vector3.Zero],
            lightColours: [new(0.5f), Vector3.Zero, Vector3.Zero]));

        Assert.InRange(Middle(IconRenderer.Render(icon, sys, 40)).G, expected - 1, expected + 1);
    }

    [Fact]
    public void WithoutIconSysTheDefaultLightsAreUsed()
    {
        var icon = Ps2Icon.Parse(IconFixtures.Square(IconFixtures.Pixel(128, 128, 128), Plain))!;

        Assert.InRange(Middle(IconRenderer.Render(icon, null, 40)).G, 64, 160);

        // An icon.sys whose lights are all 0 is a real one (a black shape on the PS2 too).
        var dark = IconSys.Parse(IconFixtures.Sys(IconFixtures.Wide("SAVE"), 8, ambient: Vector3.Zero));
        Assert.Equal((0, 0, 0, 255), Middle(IconRenderer.Render(icon, dark, 40)));
    }

    [Fact]
    public void AnIconWithNothingToDrawIsTransparent()
    {
        var vertex = new IconFixtures.Vertex(Vector3.Zero, Vector3.UnitY, Vector2.Zero, Plain);
        var point = Ps2Icon.Parse(IconFixtures.Icon([vertex, vertex, vertex], 1, IconFixtures.Untextured, Array.Empty<ushort>()))!;

        Assert.DoesNotContain(IconRenderer.Render(point, null, 16), value => value != 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => IconRenderer.Render(point, null, 0));
    }

    [Fact]
    public void OplsOwnIconReadsAndDraws()
    {
        var icon = Ps2Icon.Parse(OplFiles.OplIcn)!;
        var still = IconRenderer.Render(icon, IconSys.Parse(OplFiles.IconSys), 96);

        Assert.Equal(792, Assert.Single(icon.Shapes).Length);
        Assert.Equal(128 * 128, icon.Texture!.Length);
        Assert.InRange(Enumerable.Range(0, 96 * 96).Count(at => still[(at * 4) + 3] > 0), 500, 8_000);
    }

    // One big triangle seen from in front, with a colour at each corner.
    private static IconFixtures.Vertex[] Triangle(Rgba a, Rgba b, Rgba c) =>
    [
        new(new(0f, -20f, 0f), -Vector3.UnitZ, Vector2.Zero, a),
        new(new(-10f, 0f, 0f), -Vector3.UnitZ, Vector2.Zero, b),
        new(new(10f, 0f, 0f), -Vector3.UnitZ, Vector2.Zero, c),
    ];

    private static ushort[]? Unpacked(params ushort[] units)
    {
        var packed = new byte[units.Length * 2];
        for (var unit = 0; unit < units.Length; unit++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(packed.AsSpan(unit * 2), units[unit]);
        }

        return Ps2Icon.Parse(IconFixtures.Icon(Triangle(Plain, Plain, Plain), 1, IconFixtures.Compressed, packed))?.Texture;
    }

    private static (int MinX, int MinY, int MaxX, int MaxY) Covered(byte[] still)
    {
        var size = (int)Math.Sqrt(still.Length / 4);
        var covered = Enumerable.Range(0, size * size).Where(at => still[(at * 4) + 3] > 0).ToList();
        return (covered.Min(at => at % size), covered.Min(at => at / size), covered.Max(at => at % size), covered.Max(at => at / size));
    }

    private static bool Close(Vector3 expected, Vector3 actual) => Vector3.Distance(expected, actual) < 0.001f;

    private static (int B, int G, int R, int A) Middle(byte[] still)
    {
        var size = (int)Math.Sqrt(still.Length / 4);
        var at = (((size / 2) * size) + (size / 2)) * 4;
        return (still[at], still[at + 1], still[at + 2], still[at + 3]);
    }

    private static void AssertLooksAs(byte[] expected, byte[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        var differences = expected.Zip(actual, (left, right) => Math.Abs(left - right)).ToList();

        Assert.True(differences.Average() <= 4, $"The mean difference is {differences.Average():0.0}.");
        Assert.True(differences.Max() <= 48, $"The largest difference is {differences.Max()}.");
    }
}
