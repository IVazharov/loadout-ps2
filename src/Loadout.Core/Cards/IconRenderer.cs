using System.Numerics;

namespace Loadout.Cards;

/// <summary>
/// Draws a save's icon as a still: its first shape, straight from the front and from where the PS2's browser looks at a
/// chosen save, each vertex lit by <c>icon.sys</c>'s lights and the texture coloured by it as the PS2's graphics chip
/// does.
/// </summary>
public static class IconRenderer
{
    // The camera and the default lights. An icon stands on the ground at 0 and is at most 20 tall. The browser's eye
    // looks along z, with no tilt, from this far in front of the ground's middle and this high above it: far enough
    // away that no vertex is beside or behind it.
    private const float EyeDistance = 112f;
    private const float EyeHeight = 12f;

    // The still shows this many units around the icon's middle: Loadout's choice, as the browser shows more.
    private const float Shown = 24f;
    private const float Middle = 10f;

    private static readonly Vector3 Eye = new(0f, -EyeHeight, -EyeDistance);
    private static readonly Vector3[] DefaultDirections = [new(0.5f, 0.5f, 0.5f), new(0f, -0.4f, -0.1f), new(-0.5f, -0.5f, 0.5f)];
    private static readonly Vector3[] DefaultColours = [new(0.3f), new(0.4f), new(0.5f)];
    private static readonly Vector3 DefaultAmbient = new(0.5f);

    // Each pixel is the mean of 4 x 4 samples.
    private const int Samples = 4;

    /// <summary>
    /// The still, <paramref name="size"/> pixels wide and tall, as BGRA32 with the colour premultiplied, on a
    /// transparent ground. An icon keeps its size in it, and one that is too large is made to fit. Without
    /// <paramref name="sys"/> it is lit by the PS2 SDK example's lights.
    /// </summary>
    public static byte[] Render(Ps2Icon icon, IconSys? sys, int size)
    {
        ArgumentNullException.ThrowIfNull(icon);
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 1);
        var grid = size * Samples;
        var corners = Project(icon, grid);
        Shade(icon, sys, corners);
        var colours = new Vector3[grid * grid];
        var depths = new float[grid * grid];
        for (var first = 0; first + 2 < corners.Length; first += 3)
        {
            var (a, b, c) = (corners[first], corners[first + 1], corners[first + 2]);
            if (!icon.Smooth)
            {
                a.Colour = b.Colour = c.Colour;
            }

            // A triangle's corners run counter-clockwise on the screen when it is seen from in front. Seen from behind it
            // is left out: a cartoon's outline is a black shell turned inside out.
            var area = Cross(b.At - a.At, c.At - a.At);
            if (area < 0f)
            {
                Fill(a, b, c, area, icon.Texture, grid, colours, depths);
            }
        }

        return Shrink(colours, depths, grid, size);
    }

    // Each vertex's place in the grid, with one over its depth.
    private static Corner[] Project(Ps2Icon icon, int grid)
    {
        var places = icon.Shapes[0];
        var corners = new Corner[places.Length];
        var middle = new Vector2(0f, (EyeHeight - Middle) / EyeDistance);
        var reach = Shown / 2f / EyeDistance;
        for (var i = 0; i < places.Length; i++)
        {
            var place = places[i] - Eye;
            corners[i].At = (new Vector2(place.X, place.Y) / place.Z) - middle;
            corners[i].OneOverDepth = 1f / place.Z;
            var off = Vector2.Abs(corners[i].At);
            reach = Math.Max(reach, Math.Max(off.X, off.Y));
        }

        for (var i = 0; i < corners.Length; i++)
        {
            corners[i].At = ((corners[i].At / reach) + Vector2.One) * (grid / 2f);
        }

        return corners;
    }

    // The colour of each vertex, lit, as the PS2 keeps it: whole numbers up to 255.
    private static void Shade(Ps2Icon icon, IconSys? sys, Corner[] corners)
    {
        var (directions, lights, ambient) = sys is null
            ? (DefaultDirections, DefaultColours, DefaultAmbient)
            : (sys.LightDirections, [.. sys.LightColours.Select(Level)], Level(sys.Ambient));
        Vector3[] sources = [.. directions.Select(Source)];
        for (var i = 0; i < corners.Length; i++)
        {
            var light = ambient;
            for (var source = 0; source < sources.Length; source++)
            {
                light += lights[source] * Math.Max(0f, Vector3.Dot(icon.Normals[i], sources[source]));
            }

            var colour = icon.Colours[i];
            corners[i].Colour = Vector3.Truncate(Vector3.Min(new Vector3(colour.R, colour.G, colour.B) * light, new Vector3(255f)));
            corners[i].Texture = icon.TextureCoordinates[i] * Ps2Icon.TextureSize;
        }

        // Where a light comes from, which is against the way it shines; one that shines no way gives no light.
        static Vector3 Source(Vector3 direction)
            => direction.Length() is > 0f and < float.PositiveInfinity and var length ? -direction / length : Vector3.Zero;

        static Vector3 Level(Rgba colour) => new Vector3(colour.R, colour.G, colour.B) / 128f;
    }

    private static void Fill(Corner a, Corner b, Corner c, float area, ushort[]? texture, int grid, Vector3[] colours, float[] depths)
    {
        var min = Vector2.Min(a.At, Vector2.Min(b.At, c.At));
        var max = Vector2.Max(a.At, Vector2.Max(b.At, c.At));
        var (left, top) = (Math.Max(0, (int)min.X), Math.Max(0, (int)min.Y));
        var (last, bottom) = (Math.Min(grid - 1, (int)max.X), Math.Min(grid - 1, (int)max.Y));
        for (var y = top; y <= bottom; y++)
        {
            for (var x = left; x <= last; x++)
            {
                // The sample's share of each corner.
                var at = new Vector2(x + 0.5f, y + 0.5f);
                var shareA = Cross(b.At - at, c.At - at) / area;
                var shareB = Cross(c.At - at, a.At - at) / area;
                var shareC = 1f - shareA - shareB;
                if (shareA < 0f || shareB < 0f || shareC < 0f)
                {
                    continue;
                }

                // One over the depth goes straight across the screen, and so does the colour; the texture follows the
                // depth.
                var oneOverDepth = (a.OneOverDepth * shareA) + (b.OneOverDepth * shareB) + (c.OneOverDepth * shareC);
                var sample = (y * grid) + x;
                if (oneOverDepth < depths[sample])
                {
                    continue;
                }

                depths[sample] = oneOverDepth;
                var colour = ((a.Colour * shareA) + (b.Colour * shareB) + (c.Colour * shareC)) / 255f;
                if (texture is not null)
                {
                    // On a texture, 128 is the colour that leaves it as it is.
                    colour *= 255f / 128f * Texel(
                        texture,
                        ((a.Texture * a.OneOverDepth * shareA) + (b.Texture * b.OneOverDepth * shareB) + (c.Texture * c.OneOverDepth * shareC)) / oneOverDepth);
                }

                colours[sample] = Vector3.Min(colour, Vector3.One);
            }
        }
    }

    private static float Cross(Vector2 left, Vector2 right) => (left.X * right.Y) - (left.Y * right.X);

    // The texture around a place, mixed from its four nearest pixels; past its edges it repeats.
    private static Vector3 Texel(ushort[] texture, Vector2 at)
    {
        at -= new Vector2(0.5f);
        var (left, top) = (MathF.Floor(at.X), MathF.Floor(at.Y));
        var (x, y) = ((int)left, (int)top);
        return Vector3.Lerp(
            Vector3.Lerp(Pixel(x, y), Pixel(x + 1, y), at.X - left),
            Vector3.Lerp(Pixel(x, y + 1), Pixel(x + 1, y + 1), at.X - left),
            at.Y - top);

        // Five bits a channel become eight as the PS2 makes them, so white is 248; the top bit isn't used.
        Vector3 Pixel(int column, int row)
        {
            var value = texture[((row & (Ps2Icon.TextureSize - 1)) * Ps2Icon.TextureSize) + (column & (Ps2Icon.TextureSize - 1))];
            return new Vector3(value & 31, (value >> 5) & 31, (value >> 10) & 31) * (8f / 255f);
        }
    }

    private static byte[] Shrink(Vector3[] colours, float[] depths, int grid, int size)
    {
        var still = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var sum = Vector3.Zero;
                var covered = 0;
                for (var sample = 0; sample < Samples * Samples; sample++)
                {
                    var from = (((y * Samples) + (sample / Samples)) * grid) + (x * Samples) + (sample % Samples);
                    if (depths[from] > 0f)
                    {
                        sum += colours[from];
                        covered++;
                    }
                }

                var pixel = still.AsSpan(((y * size) + x) * 4, 4);
                pixel[0] = Share(sum.Z);
                pixel[1] = Share(sum.Y);
                pixel[2] = Share(sum.X);
                pixel[3] = Share(covered);
            }
        }

        return still;

        static byte Share(float sum) => (byte)MathF.Round(sum * 255f / (Samples * Samples));
    }

    private struct Corner
    {
        public Vector2 At;
        public float OneOverDepth;
        public Vector3 Colour;
        public Vector2 Texture;
    }
}
