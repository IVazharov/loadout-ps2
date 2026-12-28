using System.Globalization;
using System.Text;
using Loadout.Bay;
using Loadout.Cards;

namespace Loadout.Files;

/// <summary>
/// Names on their way between this PC and the PS2: a name from this PC as one Loadout Bay makes (<see cref="BayWire.IsPathName"/>),
/// a name on the PS2 as one Windows keeps, and what a name typed for the PS2 lacks. Names on the PS2 are their bytes, one
/// character each (Latin-1), as <see cref="BayBrowseEntry.Name"/> has them.
/// </summary>
public static class FileNames
{
    /// <summary>The note for a character no name Loadout Bay makes may have.</summary>
    internal const string CharsTaken = "Names on the PS2 take letters, digits, spaces and _ . - + ( ) only.";

    // The most characters of a file's name on a memory card: room for the ".part" it is written under.
    private const int CardFileMax = McLayout.MostNameBytes - 5;

    // The most characters Windows keeps in a name are 255; a copy still being written has an ending of its own.
    private static readonly int WindowsMax = 255 - BackupFiles.Partial.Length;

    // Two names a person takes for one on the hard disk: in any case of their ASCII letters.
    private static readonly IEqualityComparer<string> OnDisk = new ByForm(name => string.Create(name.Length, name, (to, from) =>
    {
        for (var i = 0; i < to.Length; i++)
        {
            to[i] = char.IsAsciiLetterLower(from[i]) ? (char)(from[i] - 'a' + 'A') : from[i];
        }
    }));

    // Two names the stick's FAT takes for one: in any case, whatever the letters, and without the dots and spaces at their end.
    private static readonly IEqualityComparer<string> OnStick = new ByForm(name => BayWire.NameText(name.TrimEnd('.', ' ')).ToUpperInvariant());

    /// <summary>
    /// The most characters of a name Loadout Bay makes in <paramref name="place"/>: 59 for a file and 64 for a folder, on a
    /// memory card 26 and 31.
    /// </summary>
    public static int MaxLength(Place place, bool folder)
    {
        ArgumentNullException.ThrowIfNull(place);
        return place.Slot is null
            ? folder ? BayWire.PathSegmentMaxBytes : BayWire.PathWriteNameMaxBytes
            : folder ? McLayout.MostNameBytes : CardFileMax;
    }

    /// <summary>
    /// When a name Loadout makes in a folder of <paramref name="place"/> is taken by another: on the stick when they are one
    /// file (<see cref="Same"/>); on the hard disk in any case of their letters, so that Loadout never makes two that differ in
    /// nothing else, though they would be two files; on a memory card only by the same bytes. For the set
    /// <see cref="Fit"/> takes: one made with another comparer is copied at each call.
    /// </summary>
    public static IEqualityComparer<string> Comparer(Place place)
    {
        ArgumentNullException.ThrowIfNull(place);
        return place.Kind switch
        {
            PlaceKind.Stick => OnStick,
            PlaceKind.Partition => OnDisk,
            _ => StringComparer.Ordinal,
        };
    }

    /// <summary>
    /// When two names in a folder of <paramref name="place"/> are one file there: by the same bytes where the place tells
    /// cases apart (<see cref="Place.TellsCase"/>), on the stick in any case and without the dots and spaces they end in.
    /// </summary>
    public static IEqualityComparer<string> Same(Place place)
    {
        ArgumentNullException.ThrowIfNull(place);
        return place.TellsCase ? StringComparer.Ordinal : OnStick;
    }

    /// <summary>
    /// When a name a person types for a file or folder of <paramref name="place"/> is one another item there has: on the stick
    /// when they are one file, elsewhere in any case of their letters, on a memory card too, as two such files confuse a person
    /// and meet on Windows.
    /// </summary>
    public static IEqualityComparer<string> AnyCase(Place place)
    {
        ArgumentNullException.ThrowIfNull(place);
        return place.Kind == PlaceKind.Stick ? OnStick : OnDisk;
    }

    /// <summary>
    /// A name from this PC as one Loadout Bay makes in <paramref name="place"/>, and none of <paramref name="taken"/> as the
    /// place compares names: <c>[</c> and <c>{</c> as <c>(</c>, <c>]</c> and <c>}</c> as <c>)</c>, an accented letter as its
    /// plain one, any other letter or sign as one <c>_</c>; without the dots and spaces it ends in; shortened to
    /// <see cref="MaxLength"/> before its extension; and " (2)", " (3)" and on for a taken one, within that length. A name
    /// that needs none of it stays as it is.
    /// </summary>
    public static string Fit(string pcName, Place place, bool folder, IReadOnlySet<string> taken)
    {
        ArgumentNullException.ThrowIfNull(pcName);
        ArgumentNullException.ThrowIfNull(taken);
        return Free(Plain(pcName), MaxLength(place, folder), folder, SetOf(taken, Comparer(place)).Contains);
    }

    /// <summary>The same, and none of <paramref name="there"/> as <see cref="AnyCase"/> compares names: what a rename or a new folder starts with.</summary>
    internal static string FitAnyCase(string name, Place place, bool folder, IEnumerable<string> there) =>
        Free(Plain(name), MaxLength(place, folder), folder, SetOf(there, AnyCase(place)).Contains);

    /// <summary>
    /// A name on the PS2 as one Windows keeps, and none of <paramref name="taken"/> in any case, to which it is added: a
    /// character Windows can't keep becomes <c>_</c>; a name Windows keeps for a device (<c>AUX</c>, <c>con.txt</c>) gets
    /// <c>_</c> in front, and so does one ending in a dot or a space, which goes, as Windows would drop it; a taken one gets
    /// " (2)", " (3)" and on before its extension. At most 243 characters. Make the set with
    /// <see cref="StringComparer.OrdinalIgnoreCase"/>: any other is copied at each call.
    /// </summary>
    public static string ForWindows(string latin1Name, ISet<string> taken)
    {
        ArgumentNullException.ThrowIfNull(latin1Name);
        ArgumentNullException.ThrowIfNull(taken);
        var text = string.Concat(BayWire.NameText(latin1Name)
            .Select(c => c < ' ' || BackupFiles.NotOnWindows.Contains(c, StringComparison.Ordinal) ? '_' : c));
        var kept = text.TrimEnd('.', ' ');
        if (kept.Length != text.Length || BackupFiles.IsDeviceName(Shortened(kept, string.Empty, WindowsMax, folder: false)))
        {
            kept = "_" + kept;
        }

        var name = Free(kept, WindowsMax, folder: false, SetOf(taken, StringComparer.OrdinalIgnoreCase).Contains);
        taken.Add(name);
        return name;
    }

    /// <summary>
    /// What keeps a name typed for a new file or folder, or a new name, from being one Loadout Bay makes in
    /// <paramref name="place"/>, as the note to show; empty for nothing typed, which needs no note, and null for a name that
    /// can be made. It doesn't look whether the name is taken.
    /// </summary>
    public static string? IsNew(string name, Place place, bool folder)
    {
        ArgumentNullException.ThrowIfNull(name);
        var most = MaxLength(place, folder);
        return name.Length == 0 ? string.Empty
            : !name.All(BayWire.IsNameChar) ? CharsTaken
            : name[^1] is '.' or ' ' ? "A name can't end with a dot or a space."
            : name.Length > most ? (folder ? "A folder's" : "A file's") + " name here has at most " + most.ToString(CultureInfo.InvariantCulture) + " characters."
            : null;
    }

    // The name in the characters Loadout Bay makes names of, at any length: what a person sees as one letter or sign is one
    // character, so an emoji of several is one '_'.
    internal static string Plain(string pcName)
    {
        // Windows keeps halves of a surrogate pair in names, which Normalize refuses, as it may U+FFFE and U+FFFF.
        var whole = new StringBuilder(pcName.Length);
        foreach (var rune in pcName.EnumerateRunes())
        {
            whole.Append((rune.Value & 0xFFFE) == 0xFFFE ? Rune.ReplacementChar : rune);
        }

        var name = new StringBuilder(pcName.Length);
        for (var signs = StringInfo.GetTextElementEnumerator(whole.ToString()); signs.MoveNext();)
        {
            var first = Rune.GetRuneAt(signs.GetTextElement(), 0);
            var letter = first.Value switch
            {
                '[' or '{' => "(",
                ']' or '}' => ")",
                _ => string.Concat(first.ToString().Normalize(NormalizationForm.FormD).Where(c => !IsMark(c))),
            };
            name.Append(letter.Length > 0 && letter.All(BayWire.IsNameChar) ? letter : "_");
        }

        return name.ToString().TrimEnd('.', ' ') is { Length: > 0 } plain ? plain : "_";
    }

    private static bool IsMark(char c) =>
        CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

    // The name in most characters, with the first number that makes it one that isn't taken, or none.
    private static string Free(string name, int most, bool folder, Func<string, bool> taken)
    {
        var free = Shortened(name, string.Empty, most, folder);
        for (var number = 2; taken(free); number++)
        {
            free = Shortened(name, " (" + number.ToString(CultureInfo.InvariantCulture) + ")", most, folder);
        }

        return free;
    }

    // The name with the number before its extension, in most characters: what doesn't fit goes from before both. What follows
    // the last dot is a file's extension only where it leaves the name the larger part.
    internal static string Shortened(string name, string number, int most, bool folder)
    {
        var dot = folder ? -1 : name.LastIndexOf('.');
        var stem = dot > 0 && name.Length - dot <= most / 2 ? name[..dot] : name;
        var extension = name[stem.Length..];
        var room = most - number.Length - extension.Length;
        if (stem.Length > room)
        {
            stem = stem[..(char.IsHighSurrogate(stem[room - 1]) ? room - 1 : room)].TrimEnd('.', ' ');
        }

        return (stem.Length == 0 ? "_" : stem) + number + extension;
    }

    // The names in a set that compares them so: the set itself when it was made to, which a large copy needs.
    private static HashSet<string> SetOf(IEnumerable<string> names, IEqualityComparer<string> comparer) =>
        names is HashSet<string> set && ReferenceEquals(set.Comparer, comparer) ? set : new(names, comparer);

    // Names that are one when their forms are.
    private sealed class ByForm(Func<string, string> form) : IEqualityComparer<string>
    {
        public bool Equals(string? x, string? y) => x is null || y is null ? x is null && y is null : form(x).Equals(form(y), StringComparison.Ordinal);

        public int GetHashCode(string obj) => form(obj).GetHashCode(StringComparison.Ordinal);
    }
}
