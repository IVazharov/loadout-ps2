using System.Globalization;

namespace Loadout.Files;

/// <summary>Sizes in the Files tab's words.</summary>
public static class FileSize
{
    private const double Kb = 1024;
    private const double Mb = 1024 * Kb;
    private const double Gb = 1024 * Mb;

    /// <summary>
    /// A size as the Files tab shows it, 1 KB being 1,024 bytes: "40 bytes", "512 KB", "1.2 MB", "3.4 GB". Rounded to the
    /// nearest: KB whole, MB and GB to a tenth below 10 and whole from there on, a whole one without its ".0" ("1 GB"); from
    /// 1,000 of a unit on in the next one, so no size below a terabyte has a comma ("1,020 MB" reads as 1 MB where a comma is the decimal's). A
    /// listing's size for a file of 4 GiB or more (<see cref="Loadout.Bay.BayBrowseEntry.Size"/>) isn't a size: the caller
    /// has words for it.
    /// </summary>
    public static string Text(long bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        return bytes == 1 ? "1 byte"
            : bytes < 1000 ? bytes.ToString("N0", CultureInfo.InvariantCulture) + " bytes"
            : Whole(bytes / Kb) < 1000 ? Whole(bytes / Kb).ToString("N0", CultureInfo.InvariantCulture) + " KB"
            : Whole(bytes / Mb) < 1000 ? Number(bytes / Mb) + " MB"
            : Number(bytes / Gb) + " GB";
    }

    private static double Whole(double value) => Math.Round(value, MidpointRounding.AwayFromZero);

    private static string Number(double value) => Math.Round(value, 1, MidpointRounding.AwayFromZero) is var tenths && tenths < 10
        ? tenths.ToString("0.#", CultureInfo.InvariantCulture)
        : Whole(value).ToString("N0", CultureInfo.InvariantCulture);
}
