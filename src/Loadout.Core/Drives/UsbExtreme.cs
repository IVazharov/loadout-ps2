using System.Text;
using Loadout.Core;

namespace Loadout.Drives;

/// <summary>
/// USBExtreme (USB Advance), the split format every OPL reads, for games over FAT32's 4 GB: the game in 1 GiB parts at
/// the drive's root, <c>ul.&lt;checksum of its name&gt;.&lt;startup&gt;.&lt;part, two hex digits&gt;</c>, listed in
/// <c>ul.cfg</c> by 64-byte entries (name of up to 32 characters, "ul.", startup, part count, media, 0x08 at byte
/// 53). The checksum is OPL's <c>USBA_crc32</c> (src/system.c), ported as it is, quirks included: its table is
/// reversed, its start value is what building the table left behind, and the name's closing zero is counted. NHDDL
/// doesn't read this format.
/// </summary>
public static class UsbExtreme
{
    public const string ListName = "ul.cfg";
    public const long PartBytes = 1L << 30;
    public const int EntryBytes = 64;
    public const int NameMax = 32;

    private const byte MediaCd = 0x12;
    private const byte MediaDvd = 0x14;

    private static readonly (uint[] Table, int Start) Crc = BuildTable();

    /// <summary>A game listed in <c>ul.cfg</c>.</summary>
    public sealed record Game(string Name, string Startup, int Parts, bool IsCd);

    /// <summary>The name OPL lists: printable ASCII (dashes made plain, other characters left out), up to 32 characters.</summary>
    public static string Name(string title)
    {
        var kept = new StringBuilder();
        foreach (var raw in title ?? string.Empty)
        {
            var c = raw is '‐' or '‑' or '‒' or '–' or '—' or '―' ? '-' : raw;
            if (c is >= ' ' and <= '~' && kept.Length < NameMax && !(c == ' ' && (kept.Length == 0 || kept[^1] == ' ')))
            {
                kept.Append(c);
            }
        }

        return kept.ToString().Trim();
    }

    public static int Parts(long bytes) => (int)((bytes + PartBytes - 1) / PartBytes);

    /// <summary>A part's file name, such as <c>ul.F769A168.SLUS_208.18.00</c>.</summary>
    public static string PartFile(string name, DiscId discId, int part) =>
        "ul." + NameChecksum(name).ToString("X8", System.Globalization.CultureInfo.InvariantCulture) + "." + discId.OplFileStem + "."
        + part.ToString("x2", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// A split game's part files at the drive's root, first to last: by its name's checksum, or, when a name another tool
    /// wrote into ul.cfg checksums differently here (spaces or letters that <see cref="Name"/> tidies), the one set of
    /// parts at the root for its startup. Empty when there is none, or several sets that can't be told apart.
    /// </summary>
    public static IReadOnlyList<string> FindParts(string root, string name, DiscId discId)
    {
        ArgumentNullException.ThrowIfNull(root);
        var parts = new List<string>();
        for (var part = 0; part < 256 && File.Exists(Path.Combine(root, PartFile(name, discId, part))); part++)
        {
            parts.Add(PartFile(name, discId, part));
        }

        if (parts.Count > 0 || !Directory.Exists(root))
        {
            return parts;
        }

        var pattern = new System.Text.RegularExpressions.Regex(
            "^ul\\.([0-9A-Fa-f]{8})\\." + System.Text.RegularExpressions.Regex.Escape(discId.OplFileStem) + "\\.[0-9A-Fa-f]{2}$",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        var sets = Directory.EnumerateFiles(root, "ul.*")
            .Select(Path.GetFileName)
            .Where(file => file is not null && pattern.IsMatch(file))
            .GroupBy(file => file![3..11], StringComparer.OrdinalIgnoreCase)
            .ToList();
        return sets.Count == 1 ? [.. sets[0].Select(file => file!).Order(StringComparer.OrdinalIgnoreCase)] : [];
    }

    /// <summary>OPL's <c>USBA_crc32</c> of a name of printable ASCII.</summary>
    public static uint NameChecksum(string name)
    {
        var bytes = new byte[NameMax + 1];
        Encoding.ASCII.GetBytes(Name(name)).CopyTo(bytes, 0);
        var (table, crc) = Crc;
        var count = 0;
        unchecked
        {
            do
            {
                int value = bytes[count++];
                crc = (int)table[value ^ ((crc >> 24) & 0xFF)] ^ (int)((uint)(crc << 8) & 0xFFFFFF00);
            }
            while (bytes[count - 1] != 0 && count <= NameMax);
        }

        return (uint)crc;
    }

    /// <summary>A game's entry in <c>ul.cfg</c>.</summary>
    public static byte[] Entry(string name, DiscId discId, int parts, bool isCd)
    {
        var entry = new byte[EntryBytes];
        Encoding.ASCII.GetBytes(Name(name)).CopyTo(entry, 0);
        "ul."u8.CopyTo(entry.AsSpan(32));
        Encoding.ASCII.GetBytes(discId.OplFileStem).AsSpan(0, Math.Min(12, discId.OplFileStem.Length)).CopyTo(entry.AsSpan(35));
        entry[47] = (byte)parts;
        entry[48] = isCd ? MediaCd : MediaDvd;
        entry[53] = 0x08;
        return entry;
    }

    /// <summary>The games a <c>ul.cfg</c> lists; a short last entry is left out.</summary>
    public static IReadOnlyList<Game> Read(ReadOnlySpan<byte> list)
    {
        var games = new List<Game>();
        for (var at = 0; at + EntryBytes <= list.Length; at += EntryBytes)
        {
            var entry = list.Slice(at, EntryBytes);
            games.Add(new Game(Text(entry[..32]), Text(entry.Slice(35, 12)), entry[47], entry[48] == MediaCd));
        }

        return games;
    }

    private static string Text(ReadOnlySpan<byte> field)
    {
        var end = field.IndexOf((byte)0);
        return Encoding.ASCII.GetString(end < 0 ? field : field[..end]);
    }

    private static (uint[] Table, int Start) BuildTable()
    {
        var table = new uint[256];
        var crc = 0;
        unchecked
        {
            for (var index = 0; index < 256; index++)
            {
                crc = index << 24;
                for (var count = 8; count > 0; count--)
                {
                    crc = crc < 0 ? crc << 1 : (crc << 1) ^ 0x04C11DB7;
                }

                table[255 - index] = (uint)crc;
            }
        }

        return (table, crc);
    }
}
