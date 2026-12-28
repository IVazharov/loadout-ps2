using System.Text;
using Loadout.Core;
using Loadout.Images;

namespace Loadout.Drives;

/// <summary>
/// Where a game goes on a drive and what its file is called, by the drive's loader: OPL's form
/// (<c>DVD\SLUS_208.18.Title.iso</c>, which every OPL lists), or for NHDDL alone the disc's Redump name
/// (<c>DVD\Bionicle (USA).iso</c>). Names keep only what FAT32 and exFAT allow.
/// </summary>
public static class DriveGameNames
{
    /// <summary>The longest title part of a name, in characters (OPL's game name limit).</summary>
    public const int TitleMax = 160;

    /// <summary>The largest file FAT32 holds: 4 GB less one byte.</summary>
    public const long Fat32FileMax = uint.MaxValue;

    private static readonly char[] Forbidden = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];

    /// <summary>The folder a disc's file goes in: <c>CD</c> for a CD, <c>DVD</c> for anything else.</summary>
    public static string FolderOf(MediaKind media) => media is MediaKind.Cd or MediaKind.CdMultiTrack ? "CD" : "DVD";

    /// <summary>
    /// The size Redump lists for a disc whose iso on the drive has the given size: the iso itself for a DVD; for a CD,
    /// whose iso holds 2048 bytes of each sector, the raw .bin of 2352-byte sectors that Redump lists.
    /// </summary>
    public static long RedumpBytes(long isoBytes, bool cd) => cd ? isoBytes / 2048 * 2352 : isoBytes;

    /// <summary>The Redump name of the only disc Redump lists at that size, or null when none or several are.</summary>
    /// <remarks>
    /// Only a disc of the right kind counts: for a CD, one whose single .bin is that size (not another disc's audio
    /// track); for a DVD, one whose .iso is.
    /// </remarks>
    public static string? RedumpNameBySize(Loadout.Discs.RedumpDat? redump, long isoBytes, bool cd)
    {
        var size = RedumpBytes(isoBytes, cd);
        var extension = cd ? ".bin" : ".iso";
        var discs = redump?.OfSize(size)
            .Where(game => game.Roms.Count(rom => rom.Name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) == 1
                && game.Roms.Any(rom => rom.Size == size && rom.Name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        return discs is [var only] ? only.Name : null;
    }

    /// <summary>
    /// The file name for a game: OPL's form for <see cref="DriveLoader.Opl"/> and <see cref="DriveLoader.Both"/>; for
    /// NHDDL, <paramref name="redumpName"/> when there is one, else the title.
    /// </summary>
    public static string FileName(DriveLoader loader, DiscId discId, string title, string? redumpName)
    {
        ArgumentNullException.ThrowIfNull(title);
        return Name(loader, discId, title, redumpName, ".iso");
    }

    /// <summary>The file name for a game compressed as ZSO, which only OPL reads: OPL's form with <c>.zso</c>.</summary>
    public static string ZsoFileName(DiscId discId, string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        return Name(DriveLoader.Opl, discId, title, null, ".zso");
    }

    private static string Name(DriveLoader loader, DiscId discId, string title, string? redumpName, string extension)
    {
        if (loader == DriveLoader.Nhddl)
        {
            var name = Safe(redumpName ?? string.Empty, 240);
            return (name.Length > 0 ? name : Safe(title, TitleMax) is { Length: > 0 } fromTitle ? fromTitle : discId.OplFileStem) + extension;
        }

        var part = Safe(title, TitleMax);
        return discId.OplFileStem + "." + (part.Length > 0 ? part : "Game") + extension;
    }

    /// <summary>
    /// A name FAT32 and exFAT allow: no <c>\ / : * ? " &lt; &gt; |</c> or control characters, spaces run together,
    /// no dot or space at either end, at most <paramref name="max"/> characters.
    /// </summary>
    public static string Safe(string name, int max)
    {
        ArgumentNullException.ThrowIfNull(name);
        var text = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            var ch = char.IsControl(c) || Forbidden.Contains(c) ? ' ' : c;
            if (ch == ' ' && (text.Length == 0 || text[^1] == ' '))
            {
                continue;
            }

            text.Append(ch);
        }

        var safe = text.ToString().Trim(' ', '.');
        if (safe.Length > max)
        {
            // Not between the halves of a surrogate pair.
            var cut = char.IsLowSurrogate(safe[max]) ? max - 1 : max;
            safe = safe[..cut].TrimEnd(' ', '.');
        }

        return safe;
    }

    /// <summary>The signs in a title that a file's name can't hold, each once, as they come.</summary>
    public static string SignsIn(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        return string.Concat(title.Where(sign => Forbidden.Contains(sign)).Distinct());
    }

    /// <summary>True when the file system can't hold a game of <paramref name="bytes"/> in one file.</summary>
    public static bool TooLargeFor(string fileSystem, long bytes) =>
        string.Equals(fileSystem, "FAT32", StringComparison.OrdinalIgnoreCase) && bytes > Fat32FileMax;
}
