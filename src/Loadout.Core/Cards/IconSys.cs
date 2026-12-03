using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace Loadout.Cards;

/// <summary>A colour as the PS2 keeps it, a byte a channel.</summary>
public readonly record struct Rgba(byte R, byte G, byte B, byte A);

/// <summary>
/// A save's <c>icon.sys</c>: its title, how the PS2's browser shows it, and the names of its icon files.
/// </summary>
/// <param name="Line1">The title's first line, its full-width letters made plain.</param>
/// <param name="Line2">The title's second line, or empty.</param>
/// <param name="Background">The browser's background at the top left, top right, bottom left and bottom right, each channel 0 to 255.</param>
/// <param name="BackgroundAlpha">How opaque that background is, 0 to 1.</param>
/// <param name="LightDirections">The way the three lights shine, not scaled to length 1: x right, y down, z away from the viewer.</param>
/// <param name="LightColours">The three lights' colours, with 128 for 1.0 as the PS2 scales a colour, so that a light may be brighter than that.</param>
/// <param name="Ambient">The light on every surface, scaled as <paramref name="LightColours"/>.</param>
/// <param name="ListIcon">The icon shown in the list: a file of the save, its name's bytes one char each.</param>
/// <param name="CopyIcon">The icon shown while the save is copied.</param>
/// <param name="DeleteIcon">The icon shown while the save is deleted.</param>
public sealed record IconSys(
    string Line1,
    string Line2,
    Rgba[] Background,
    float BackgroundAlpha,
    Vector3[] LightDirections,
    Rgba[] LightColours,
    Rgba Ambient,
    string ListIcon,
    string CopyIcon,
    string DeleteIcon)
{
    /// <summary>The bytes of an <c>icon.sys</c> that are read: all of a save's. The PS2's own system folder's holds more.</summary>
    public const int FileBytes = 964;

    private const int BreakOffset = 6;
    private const int AlphaOffset = 12;
    private const int BackgroundOffset = 16;
    private const int DirectionsOffset = 80;
    private const int ColoursOffset = 128;
    private const int AmbientOffset = 176;
    private const int TitleOffset = 192;
    private const int TitleBytes = 68;
    private const int NamesOffset = 260;
    private const int NameBytes = 64;
    private const int VectorBytes = 16;
    private const float Opaque = 128f;

    // Code page 932 is in .NET's own library; it is taken from its provider rather than registered for the whole
    // process, where it would also change what code page 0 means.
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(
        932, EncoderFallback.ReplacementFallback, new DecoderReplacementFallback("\uFFFD"))!;

    /// <summary>The title's two lines, joined by a space.</summary>
    public string Title => Line2.Length == 0 ? Line1 : Line1 + " " + Line2;

    /// <summary>Reads an <c>icon.sys</c>; null for a shorter file or another magic.</summary>
    public static IconSys? Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < FileBytes || !bytes.StartsWith("PS2D"u8))
        {
            return null;
        }

        var title = Text(bytes.Slice(TitleOffset, TitleBytes));
        if (CharacterEnd(title, title.Length) > title.Length)
        {
            title = title[..^1];
        }

        var lineBreak = CharacterEnd(title, BinaryPrimitives.ReadUInt16LittleEndian(bytes[BreakOffset..]));
        var line1 = Plain(title[..lineBreak]);
        var line2 = Plain(title[lineBreak..]);
        if (line1.Length == 0)
        {
            (line1, line2) = (line2, string.Empty);
        }

        var background = new Rgba[4];
        for (var corner = 0; corner < background.Length; corner++)
        {
            var at = bytes[(BackgroundOffset + (corner * VectorBytes))..];
            background[corner] = new Rgba(Channel(at), Channel(at[4..]), Channel(at[8..]), Channel(at[12..]));
        }

        var directions = new Vector3[3];
        var colours = new Rgba[3];
        for (var light = 0; light < directions.Length; light++)
        {
            var at = bytes[(DirectionsOffset + (light * VectorBytes))..];
            directions[light] = new Vector3(Number(at), Number(at[4..]), Number(at[8..]));
            colours[light] = Light(bytes[(ColoursOffset + (light * VectorBytes))..]);
        }

        return new IconSys(
            line1,
            line2,
            background,
            Math.Min(BinaryPrimitives.ReadUInt16LittleEndian(bytes[AlphaOffset..]) / Opaque, 1f),
            directions,
            colours,
            Light(bytes[AmbientOffset..]),
            Encoding.Latin1.GetString(Text(bytes.Slice(NamesOffset, NameBytes))),
            Encoding.Latin1.GetString(Text(bytes.Slice(NamesOffset + NameBytes, NameBytes))),
            Encoding.Latin1.GetString(Text(bytes.Slice(NamesOffset + (2 * NameBytes), NameBytes))));
    }

    // A field's text ends at its first 0 byte, which no Shift-JIS character holds.
    private static ReadOnlySpan<byte> Text(ReadOnlySpan<byte> field)
    {
        var end = field.IndexOf((byte)0);
        return end < 0 ? field : field[..end];
    }

    // Where the character at a place ends, or the last one of a shorter title; past the title's end when that one's
    // second byte is missing.
    private static int CharacterEnd(ReadOnlySpan<byte> title, int place)
    {
        var end = 0;
        while (end < place && end < title.Length)
        {
            end += title[end] is >= 0x81 and <= 0x9F or >= 0xE0 and <= 0xFC ? 2 : 1;
        }

        return end;
    }

    // Control characters are left out; a user-defined one is nothing this PC can show.
    private static string Plain(ReadOnlySpan<byte> shiftJis)
    {
        var characters = ShiftJis.GetString(shiftJis).Normalize(NormalizationForm.FormKC)
            .Where(character => !char.IsControl(character))
            .Select(character => char.GetUnicodeCategory(character) == UnicodeCategory.PrivateUse ? '\uFFFD' : character);
        return string.Concat(characters).Trim();
    }

    private static byte Channel(ReadOnlySpan<byte> at)
        => (byte)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(at), 255);

    private static Rgba Light(ReadOnlySpan<byte> at) => new(Level(Number(at)), Level(Number(at[4..])), Level(Number(at[8..])), 0);

    private static byte Level(float value) => (byte)Math.Clamp(MathF.Round(value * 128f), 0f, 255f);

    // A few games leave numbers here that aren't.
    private static float Number(ReadOnlySpan<byte> at)
    {
        var value = BinaryPrimitives.ReadSingleLittleEndian(at);
        return float.IsFinite(value) ? value : 0f;
    }
}
