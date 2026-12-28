using System.Buffers.Binary;
using System.IO.Compression;

namespace Loadout.Artwork;

/// <summary>
/// Writes a picture as a PNG with a palette of at most 256 colours, see-through ones among them, as nearly every downloaded file is: a quarter of the
/// room full colour takes on the PS2, and the form OPL reads fastest.
/// </summary>
internal static class PalettePng
{
    private const int Most = 256;

    // How much a difference counts, by what the eye sees: blue, green, red, see-through.
    private static readonly int[] Counts = [3, 4, 2, 6];

    /// <param name="pixels">Row by row, each 0xAARRGGBB, with the colours as they are.</param>
    public static byte[] Write(uint[] pixels, int width, int height)
    {
        var palette = PaletteOf(pixels);

        // The see-through ones first, as the file lists how see-through each is only up to the last that is.
        Array.Sort(palette, (a, b) => (a >> 24).CompareTo(b >> 24));
        var rows = Indexed(pixels, width, height, palette);
        var colours = new byte[palette.Length * 3];
        for (var i = 0; i < palette.Length; i++)
        {
            (colours[i * 3], colours[(i * 3) + 1], colours[(i * 3) + 2]) = ((byte)(palette[i] >> 16), (byte)(palette[i] >> 8), (byte)palette[i]);
        }

        var seeThrough = palette.TakeWhile(colour => colour >> 24 != 255).Select(colour => (byte)(colour >> 24)).ToArray();
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        (header[8], header[9]) = (8, 3);
        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            zlib.Write(rows);
        }

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Chunk(png, "IHDR"u8, header);
        Chunk(png, "PLTE"u8, colours);
        if (seeThrough.Length > 0)
        {
            Chunk(png, "tRNS"u8, seeThrough);
        }

        Chunk(png, "IDAT"u8, packed.ToArray());
        Chunk(png, "IEND"u8, []);
        return png.ToArray();
    }

    private static void Chunk(MemoryStream png, ReadOnlySpan<byte> type, byte[] data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        png.Write(number);
        byte[] whole = [.. type, .. data];
        png.Write(whole);
        BinaryPrimitives.WriteUInt32BigEndian(number, ArtworkImages.Crc32(whole));
        png.Write(number);
    }

    // The picture's own colours where 256 are enough; else those that stand best for all of them.
    private static uint[] PaletteOf(uint[] pixels)
    {
        var exact = new HashSet<uint>();
        foreach (var pixel in pixels)
        {
            if (exact.Add(pixel) && exact.Count > Most)
            {
                return Chosen(pixels);
            }
        }

        return [.. exact];
    }

    // Colours that are nearly alike are counted together, then parted where they differ most until there are 256 groups; each group's mean is a
    // colour of the palette, moved twice to the middle of the colours that are nearest to it.
    private static uint[] Chosen(uint[] pixels)
    {
        var alike = new Dictionary<uint, long[]>();
        foreach (var pixel in pixels)
        {
            var key = pixel & 0xF0FCFCFC;
            if (!alike.TryGetValue(key, out var sum))
            {
                alike.Add(key, sum = new long[5]);
            }

            for (var channel = 0; channel < 4; channel++)
            {
                sum[channel] += Channel(pixel, channel);
            }

            sum[4]++;
        }

        var cells = alike.Values.Select(sum => new Cell(sum)).ToArray();
        var boxes = new List<Box> { new(cells, 0, cells.Length) };
        while (boxes.Count < Most && boxes.MaxBy(box => box.Spread) is { Spread: > 0 } widest)
        {
            boxes.Remove(widest);
            boxes.AddRange(widest.Parted(cells));
        }

        var means = boxes.Select(box => box.Mean).ToArray();
        for (var round = 0; round < 2; round++)
        {
            var sums = new double[means.Length][];
            foreach (var cell in cells)
            {
                var nearest = Nearest(means, cell.Mean);
                var sum = sums[nearest] ??= new double[5];
                for (var channel = 0; channel < 4; channel++)
                {
                    sum[channel] += cell.Mean[channel] * cell.Count;
                }

                sum[4] += cell.Count;
            }

            for (var i = 0; i < means.Length; i++)
            {
                if (sums[i] is { } sum)
                {
                    means[i] = [.. sum.Take(4).Select(each => each / sum[4])];
                }
            }
        }

        return [.. means.Select(mean => mean[3] < 0.5 ? 0 : (uint)(((int)Math.Round(mean[3]) << 24) | ((int)Math.Round(mean[2]) << 16) | ((int)Math.Round(mean[1]) << 8) | (int)Math.Round(mean[0]))).Distinct()];
    }

    private static int Nearest(double[][] means, double[] colour)
    {
        var (nearest, least) = (0, double.MaxValue);
        for (var i = 0; i < means.Length; i++)
        {
            double far = 0;
            for (var channel = 0; channel < 4; channel++)
            {
                var difference = means[i][channel] - colour[channel];
                far += difference * difference * Counts[channel];
            }

            if (far < least)
            {
                (nearest, least) = (i, far);
            }
        }

        return nearest;
    }

    // Each row with its filter, none, then a byte a pixel. What a pixel's colour is off by goes to its neighbours, so that a sky has no steps; never
    // from or to a see-through one, whose edge would fray.
    private static byte[] Indexed(uint[] pixels, int width, int height, uint[] palette)
    {
        int[] blues = [.. palette.Select(colour => Channel(colour, 0))], greens = [.. palette.Select(colour => Channel(colour, 1))],
            reds = [.. palette.Select(colour => Channel(colour, 2))], alphas = [.. palette.Select(colour => Channel(colour, 3))];
        var exact = palette.Index().ToDictionary(colour => colour.Item, colour => (byte)colour.Index);
        var rows = new byte[(width + 1) * height];
        var (here, below) = (new float[(width + 2) * 3], new float[(width + 2) * 3]);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var pixel = pixels[(y * width) + x];
                var alpha = Channel(pixel, 3);
                var at = (x + 1) * 3;
                var solid = alpha == 255;
                if (exact.TryGetValue(pixel, out var same) && (!solid || (here[at] == 0 && here[at + 1] == 0 && here[at + 2] == 0)))
                {
                    rows[(y * (width + 1)) + 1 + x] = same;
                    continue;
                }

                var blue = Math.Clamp(Channel(pixel, 0) + (solid ? (int)MathF.Round(here[at]) : 0), 0, 255);
                var green = Math.Clamp(Channel(pixel, 1) + (solid ? (int)MathF.Round(here[at + 1]) : 0), 0, 255);
                var red = Math.Clamp(Channel(pixel, 2) + (solid ? (int)MathF.Round(here[at + 2]) : 0), 0, 255);
                var (nearest, least) = (0, int.MaxValue);
                for (var i = 0; i < blues.Length; i++)
                {
                    var (b, g, r, a) = (blues[i] - blue, greens[i] - green, reds[i] - red, alphas[i] - alpha);
                    var far = (b * b * 3) + (g * g * 4) + (r * r * 2) + (a * a * 6);
                    if (far < least)
                    {
                        (nearest, least) = (i, far);
                    }
                }

                rows[(y * (width + 1)) + 1 + x] = (byte)nearest;
                if (solid)
                {
                    Spread(blue - blues[nearest], 0);
                    Spread(green - greens[nearest], 1);
                    Spread(red - reds[nearest], 2);
                }

                void Spread(int off, int channel)
                {
                    here[at + 3 + channel] += off * 7 / 16f;
                    below[at - 3 + channel] += off * 3 / 16f;
                    below[at + channel] += off * 5 / 16f;
                    below[at + 3 + channel] += off * 1 / 16f;
                }
            }

            (here, below) = (below, here);
            Array.Clear(below);
        }

        return rows;
    }

    // 0 blue, 1 green, 2 red, 3 see-through.
    private static int Channel(uint pixel, int channel) => (int)(pixel >> (channel * 8)) & 0xFF;

    // Colours nearly alike: their mean, and how many pixels have them.
    private sealed class Cell(long[] sum)
    {
        public double[] Mean { get; } = [.. sum.Take(4).Select(each => (double)each / sum[4])];

        public long Count { get; } = sum[4];
    }

    // A run of the cells that becomes one colour, and how far its colours are apart where they are most.
    private sealed class Box
    {
        private readonly int _from;
        private readonly int _to;
        private readonly int _channel;

        public Box(Cell[] cells, int from, int to)
        {
            (_from, _to) = (from, to);
            Mean = new double[4];
            for (var channel = 0; channel < 4; channel++)
            {
                double count = 0, sum = 0, squares = 0;
                for (var i = from; i < to; i++)
                {
                    var (value, weight) = (cells[i].Mean[channel], cells[i].Count);
                    count += weight;
                    sum += value * weight;
                    squares += value * value * weight;
                }

                Mean[channel] = sum / count;
                var spread = to - from < 2 ? 0 : (squares - (sum * sum / count)) * Counts[channel];
                if (spread > Spread)
                {
                    (Spread, _channel) = (spread, channel);
                }
            }
        }

        public double[] Mean { get; }

        public double Spread { get; }

        public Box[] Parted(Cell[] cells)
        {
            Array.Sort(cells, _from, _to - _from, Comparer<Cell>.Create((a, b) => a.Mean[_channel].CompareTo(b.Mean[_channel])));
            var at = _from + 1;
            while (at < _to - 1 && cells[at].Mean[_channel] <= Mean[_channel])
            {
                at++;
            }

            return [new Box(cells, _from, at), new Box(cells, at, _to)];
        }
    }
}
