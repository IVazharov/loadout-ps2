namespace Loadout.Artwork;

/// <summary>Brings a part of a picture to a size: each new pixel is made of all the old ones it covers, so that a photo made small stays smooth.</summary>
internal static class PictureScaler
{
    // Pixels as PicturePixels has them, in and out.
    public static byte[] Scale(PicturePixels picture, double x, double y, double partWidth, double partHeight, int width, int height)
    {
        var (columns, rows) = (Weights(x, partWidth, width, picture.Width), Weights(y, partHeight, height, picture.Height));
        var (firstRow, lastRow) = (rows[0].First, rows[^1].First + rows[^1].Shares.Length);

        // Across first, only for the rows that show, then down.
        var across = new float[width * (lastRow - firstRow) * 4];
        for (var row = firstRow; row < lastRow; row++)
        {
            var from = picture.Pixels.AsSpan(row * picture.Width * 4, picture.Width * 4);
            for (var column = 0; column < width; column++)
            {
                var (first, shares) = columns[column];
                float blue = 0, green = 0, red = 0, alpha = 0;
                for (var i = 0; i < shares.Length; i++)
                {
                    var at = (first + i) * 4;
                    blue += from[at] * shares[i];
                    green += from[at + 1] * shares[i];
                    red += from[at + 2] * shares[i];
                    alpha += from[at + 3] * shares[i];
                }

                var to = (((row - firstRow) * width) + column) * 4;
                (across[to], across[to + 1], across[to + 2], across[to + 3]) = (blue, green, red, alpha);
            }
        }

        var scaled = new byte[width * height * 4];
        for (var row = 0; row < height; row++)
        {
            var (first, shares) = rows[row];
            for (var column = 0; column < width; column++)
            {
                float blue = 0, green = 0, red = 0, alpha = 0;
                for (var i = 0; i < shares.Length; i++)
                {
                    var at = (((first + i - firstRow) * width) + column) * 4;
                    blue += across[at] * shares[i];
                    green += across[at + 1] * shares[i];
                    red += across[at + 2] * shares[i];
                    alpha += across[at + 3] * shares[i];
                }

                var to = ((row * width) + column) * 4;
                var whole = Math.Clamp((int)MathF.Round(alpha), 0, 255);

                // A sharp edge may overshoot, and no colour is more than its see-through allows.
                scaled[to] = (byte)Math.Clamp((int)MathF.Round(blue), 0, whole);
                scaled[to + 1] = (byte)Math.Clamp((int)MathF.Round(green), 0, whole);
                scaled[to + 2] = (byte)Math.Clamp((int)MathF.Round(red), 0, whole);
                scaled[to + 3] = (byte)whole;
            }
        }

        return scaled;
    }

    // For each new pixel, the old ones it is made of and the share of each, by the bicubic curve, wider the smaller the picture gets.
    private static (int First, float[] Shares)[] Weights(double start, double length, int size, int available)
    {
        var step = length / size;
        var spread = Math.Max(1, step);
        var weights = new (int, float[])[size];
        for (var i = 0; i < size; i++)
        {
            var centre = start + ((i + 0.5) * step);
            var first = Math.Clamp((int)Math.Floor(centre - (2 * spread)), 0, available - 1);
            var last = Math.Clamp((int)Math.Ceiling(centre + (2 * spread)), first + 1, available);
            var shares = new float[last - first];
            double sum = 0;
            for (var j = 0; j < shares.Length; j++)
            {
                var share = Curve((first + j + 0.5 - centre) / spread);
                shares[j] = (float)share;
                sum += share;
            }

            for (var j = 0; j < shares.Length; j++)
            {
                shares[j] = (float)(shares[j] / sum);
            }

            weights[i] = (first, shares);
        }

        return weights;
    }

    private static double Curve(double distance)
    {
        var x = Math.Abs(distance);
        return x < 1 ? (((1.5 * x) - 2.5) * x * x) + 1 : x < 2 ? (((((-0.5 * x) + 2.5) * x) - 4) * x) + 2 : 0;
    }
}
