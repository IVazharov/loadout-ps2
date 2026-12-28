using System.Globalization;
using System.Text;
using Loadout.Core;
using Loadout.Library;

namespace Loadout.Bay;

/// <summary>
/// A game's settings file in OPL's CFG folder, <c>&lt;startup&gt;.cfg</c>: <c>key=value</c> lines ending
/// in CRLF, as OPL's <c>configWrite</c> writes them. Loadout changes only <c>$Compatibility</c> (one bit
/// per compatibility mode), <c>$DMA</c> (the transfer mode), and <c>$VMC_0</c> (the memory card in slot 1);
/// it also reads <c>$VMC_1</c> (the one in slot 2). Every other line stays as it was. Like OPL's own game settings, it leaves <c>$Compatibility</c> out at 0
/// and <c>$DMA</c> out at UDMA 4. A line is read as OPL reads it: after a UTF-8 byte order mark at the file's start
/// (<c>util.c openFileBuffer</c>), and after spaces or tabs before its key (<c>config.c splitAssignment</c>).
/// </summary>
public sealed class OplGameSettings
{
    private const string Extension = ".cfg";

    // OPL keeps a game's startup text in startup[8 + 1 + 3 + 1], its last character the NUL (include/hddsupport.h).
    private const int StartupMost = 12;

    public const string CompatibilityKey = "$Compatibility";

    public const string DmaKey = "$DMA";

    /// <summary>The virtual memory card in slot 1, named without <c>.bin</c>.</summary>
    public const string MemoryCardKey = "$VMC_0";

    /// <summary>The one in slot 2.</summary>
    public const string MemoryCard2Key = "$VMC_1";

    /// <summary>OPL's transfer mode when the file names none: UDMA 4.</summary>
    public const int DefaultDma = 7;

    // The file's lines, their bytes one character each (Latin-1), so one that isn't text stays as it was too.
    private readonly IReadOnlyList<string> _lines;

    private readonly bool _mark;

    private OplGameSettings(IReadOnlyList<string> lines, bool mark, byte compatibilityModes, int dma, string? memoryCard, string? memoryCard2)
    {
        _lines = lines;
        _mark = mark;
        CompatibilityModes = compatibilityModes;
        Dma = dma;
        MemoryCard = memoryCard;
        MemoryCard2 = memoryCard2;
    }

    /// <summary>Compatibility modes 1 to 8, mode 1 in bit 0.</summary>
    public byte CompatibilityModes { get; }

    /// <summary>The transfer mode: 0 to 2 for MDMA 0 to 2, 3 to 7 for UDMA 0 to 4.</summary>
    public int Dma { get; }

    /// <summary>The card in slot 1, such as <c>SLUS_202.97_0</c>, or null when the game uses none.</summary>
    public string? MemoryCard { get; }

    /// <summary>The card in slot 2, such as <c>SLUS_202.97_1</c>, or null when the game uses none.</summary>
    public string? MemoryCard2 { get; }

    public static OplGameSettings Empty { get; } = new([], false, 0, DefaultDma, null, null);

    /// <summary>The UTF-8 byte order mark OPL skips at the start of a settings file.</summary>
    internal static ReadOnlySpan<byte> Mark => [0xEF, 0xBB, 0xBF];

    /// <summary>The settings file's name for a disc ID: <c>SLUS_202.97.cfg</c>.</summary>
    public static string FileName(DiscId discId) => discId.OplFileStem + Extension;

    /// <summary>
    /// The settings file OPL opens for an installed game: the first 12 characters of its header's startup text, as OPL takes them
    /// (<c>hdd.c hddGetHDLGameInfo</c>, <c>hddsupport.c hddGetConfig</c>), so <c>SLUS_210.05;.cfg</c> for a header that keeps the
    /// startup file's <c>;1</c>, and <c>slus_210.05.cfg</c> for one in small letters, which the hard disk tells apart. A game whose
    /// startup text isn't known, as in a saved list, has the usual one (<see cref="FileName(DiscId)"/>). Null for a game without a
    /// disc ID, or whose file's name doesn't tell it (<see cref="TryIdOf"/>): its settings aren't known.
    /// </summary>
    public static string? FileOf(InstalledGameRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!DiscId.TryParse(row.DiscId, out var id))
        {
            return null;
        }

        var file = row.Startup is { } startup ? (startup.Length > StartupMost ? startup[..StartupMost] : startup) + Extension : FileName(id);
        return TryIdOf(file, out var named) && named == id ? file : null;
    }

    /// <summary>
    /// False for a game OPL keeps the settings of under another name than Loadout writes (<see cref="FileOf"/> isn't
    /// <see cref="FileName(DiscId)"/>), as its header keeps the startup file's <c>;1</c> or is in small letters: a memory card or
    /// modes Loadout wrote for it, OPL would never read.
    /// </summary>
    public static bool HasUsualFile(InstalledGameRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return !DiscId.TryParse(row.DiscId, out var id) || FileOf(row) == FileName(id);
    }

    /// <summary>Why Loadout gives a game without <see cref="HasUsualFile"/> no memory card and no modes.</summary>
    public const string OtherFile =
        "OPL keeps this game's settings under a name of its own, as another tool installed it, so Loadout can't change them. To change them here, remove the game, then install it with Loadout.";

    /// <summary>The disc ID of the game a settings file is of by its name, as <see cref="FileOf"/> gives them.</summary>
    internal static bool TryIdOf(string file, out DiscId id)
    {
        var stem = file.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) ? file[..^Extension.Length] : file;
        return DiscId.TryParse(stem, out id) || (stem.EndsWith(';') && DiscId.TryParse(stem[..^1], out id));
    }

    /// <summary>True for the settings file of the game <paramref name="id"/>, whichever form of it its header gives.</summary>
    internal static bool IsFileOf(string file, DiscId id) => TryIdOf(file, out var named) && named == id;

    /// <summary>True for a name Loadout itself gives a game's settings file (<see cref="FileName(DiscId)"/>), as Give memory cards… does.</summary>
    internal static bool IsUsualFile(string file) => TryIdOf(file, out var id) && FileName(id) == file;

    /// <summary>The transfer modes OPL's game settings offer, in its order.</summary>
    public static IReadOnlyList<string> DmaLabels { get; } =
        ["MDMA 0", "MDMA 1", "MDMA 2", "UDMA 0", "UDMA 1", "UDMA 2", "UDMA 3", "UDMA 4"];

    /// <summary>Reads a settings file. Values that do not parse count as missing, the way OPL's <c>atoi</c> gives 0.</summary>
    public static OplGameSettings Parse(ReadOnlySpan<byte> content)
    {
        var mark = content.StartsWith(Mark);
        var lines = Encoding.Latin1.GetString(mark ? content[Mark.Length..] : content).Split('\n').Select(line => line.TrimEnd('\r')).ToList();
        if (lines.Count > 0 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        var compatibility = Number(lines, CompatibilityKey) ?? 0;
        var dma = Number(lines, DmaKey) ?? DefaultDma;
        var card = Text(lines, MemoryCardKey);
        var card2 = Text(lines, MemoryCard2Key);
        return new OplGameSettings(
            lines,
            mark,
            (byte)compatibility,
            dma is >= 0 and <= DefaultDma ? dma : DefaultDma,
            string.IsNullOrEmpty(card) ? null : card,
            string.IsNullOrEmpty(card2) ? null : card2);
    }

    /// <summary>The file with these modes and this transfer mode, every other line kept in its place.</summary>
    public byte[] With(byte compatibilityModes, int dma)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(dma);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(dma, DefaultDma);
        var lines = _lines.ToList();
        SetModes(lines, compatibilityModes);
        SetDma(lines, dma);
        return Encode(lines);
    }

    /// <summary>The file with what <paramref name="change"/> touches, every other line as it is: that of the modes too where it touches none, and that of the transfer.</summary>
    public byte[] With(SettingsChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var lines = _lines.ToList();
        if (change.Touched != 0)
        {
            SetModes(lines, change.ModesOver(CompatibilityModes));
        }

        if (change.Dma is { } dma)
        {
            SetDma(lines, dma);
        }

        return Encode(lines);
    }

    /// <summary>The file with this card in slot 1, every other line kept in its place.</summary>
    public byte[] WithMemoryCard(string card)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(card);
        var lines = _lines.ToList();
        Set(lines, MemoryCardKey, card);
        return Encode(lines);
    }

    /// <summary>
    /// Of each line of a settings file, whether it sets <paramref name="key"/> for OPL (its <c>config.c</c>), which skips spaces and
    /// tabs before a key: but a line that starts with one is of the <c>name:</c> line above it, OPL's key <c>name_key</c>, until a line
    /// with <c>=</c> that doesn't, so it sets nothing of the game's. A line that starts with <c>#</c> is a comment, which OPL doesn't
    /// see (<c>util.c</c>), so it neither sets anything nor begins or ends such a block.
    /// </summary>
    internal static IReadOnlyList<bool> Sets(IEnumerable<string> lines, string key)
    {
        var sets = new List<bool>();
        var under = false;
        foreach (var line in lines)
        {
            if (line.StartsWith('#'))
            {
                sets.Add(false);
                continue;
            }

            if (line.Contains('=', StringComparison.Ordinal))
            {
                under = under && line[0] is ' ' or '\t';
            }
            else if (line.IndexOf(':', StringComparison.Ordinal) > 0)
            {
                under = true;
            }

            sets.Add(!under && line.AsSpan().TrimStart(" \t").StartsWith(key + "=", StringComparison.Ordinal));
        }

        return sets;
    }

    // The mark stays, but not alone: nothing is left then.
    private byte[] Encode(List<string> lines) => [.. _mark && lines.Count > 0 ? Mark : [], .. Encoding.Latin1.GetBytes(string.Concat(lines.Select(line => line + "\r\n")))];

    // The value as a person reads it, also where its bytes aren't UTF-8, as a card's name is (BayWire.NameText); OPL takes the last line.
    private static string? Text(List<string> lines, string key) =>
        Sets(lines, key).ToList().LastIndexOf(true) is >= 0 and var at ? BayWire.NameText(lines[at][(lines[at].IndexOf('=', StringComparison.Ordinal) + 1)..]).Trim() : null;

    private static int? Number(List<string> lines, string key) =>
        int.TryParse(Text(lines, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static void SetModes(List<string> lines, byte modes) => Set(lines, CompatibilityKey, modes == 0 ? null : modes.ToString(CultureInfo.InvariantCulture));

    private static void SetDma(List<string> lines, int dma) => Set(lines, DmaKey, dma == DefaultDma ? null : dma.ToString(CultureInfo.InvariantCulture));

    // Replaces the key's line where it is, adds it at the end, or removes it for null.
    private static void Set(List<string> lines, string key, string? value)
    {
        var sets = Sets(lines, key).ToList();
        var at = sets.IndexOf(true);
        for (var line = lines.Count - 1; line >= 0; line--)
        {
            if (sets[line])
            {
                lines.RemoveAt(line);
            }
        }

        if (value is null)
        {
            return;
        }

        lines.Insert(at >= 0 ? at : lines.Count, key + "=" + Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(value)));
    }
}
