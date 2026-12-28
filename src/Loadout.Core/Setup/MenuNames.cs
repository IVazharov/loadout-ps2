using System.Globalization;
using System.Text;

namespace Loadout.Setup;

/// <summary>
/// A menu item's name as the PS2's launchers show it: printable ASCII, up to <see cref="MaxLength"/> characters, never
/// starting with <c>$</c>. Names are fitted as they are typed or pasted, and a note says what changed.
/// </summary>
public static class MenuNames
{
    /// <summary>The longest name: OSDMenu's (NAME_LEN 80 with its end), safe for every launcher, as FreeMcBoot's has no limit found.</summary>
    public const int MaxLength = 79;

    private const string Arrow = " \u2192 ";

    /// <summary>
    /// The name fitted for the PS2's menu, and a note of what changed ("Changed for the PS2's menu: é → e."), empty when
    /// nothing did. A letter with an accent becomes its plain letter, by Unicode decomposition (é → e, Å → A); any other
    /// character outside printable ASCII goes ("★ left out"), with a space it leaves at an end or beside another; white
    /// space of another kind (a tab, a no-break space) becomes a space; a longer name is cut to <see cref="MaxLength"/>
    /// ("cut to 79 characters"). Each change in the name is named once, in the order they come; one only in the part cut
    /// off isn't. A space typed at the end stays, so a name can be typed word by word. A box that fits a name as it is
    /// typed keeps what was typed with it (<see cref="TypedName"/>).
    /// </summary>
    public static (string Name, string Note) Fit(string typed)
    {
        ArgumentNullException.ThrowIfNull(typed);
        var fitted = Fitted(Clean(typed));
        return (fitted.Name, Phrase(fitted.Changes, fitted.Cut));
    }

    /// <summary>
    /// Why a name can't be used, or null: one starting with <c>$</c> (after any spaces, which the launchers skip), which
    /// the launchers read as a command (FreeMcBoot's <c>$CDVD</c>, OSDMenu's <c>$!</c> separator).
    /// </summary>
    public static string? Refusal(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.TrimStart(' ', '\t').StartsWith('$') ? "A name can't start with $, which the launcher reads as a command." : null;
    }

    // Text as fitting reads it: half of a surrogate pair on its own as U+FFFD, which normalization takes and fitting
    // leaves out, then composed, so a letter and its accent typed apart are one letter.
    internal static string Clean(string typed)
    {
        var valid = new StringBuilder(typed.Length);
        foreach (var rune in typed.EnumerateRunes())
        {
            valid.Append(rune.ToString());
        }

        return valid.ToString().Normalize(NormalizationForm.FormC);
    }

    // The name fitted from clean text (Fit's rules), each of its characters with where in that text it came from: the
    // start and end of the character it was typed as.
    internal static Fitting Fitted(string clean)
    {
        var name = new StringBuilder(clean.Length);
        var starts = new List<int>(clean.Length);
        var ends = new List<int>(clean.Length);
        var changes = new List<(string Change, int At)>();
        var dropped = false;
        var at = 0;
        foreach (var rune in clean.EnumerateRunes())
        {
            var start = at;
            at += rune.Utf16SequenceLength;
            string? kept;
            if (rune.Value is >= 0x20 and <= 0x7E)
            {
                kept = rune.ToString();
            }
            else if (Rune.IsWhiteSpace(rune))
            {
                kept = " ";
            }
            else if (Plain(rune) is { } plain)
            {
                kept = plain;
                Note(changes, rune + Arrow + plain, start);
            }
            else
            {
                kept = null;
                if (Visible(rune))
                {
                    Note(changes, rune + " left out", start);
                }
            }

            if (kept is null)
            {
                dropped = true;
                continue;
            }

            foreach (var letter in kept)
            {
                // A space after a character that went, where it would start the name or stand beside another space.
                if (dropped && letter == ' ' && (name.Length == 0 || name[^1] == ' '))
                {
                    dropped = false;
                    continue;
                }

                dropped = false;
                name.Append(letter);
                starts.Add(start);
                ends.Add(at);
            }
        }

        if (dropped && name.Length > 0 && name[^1] == ' ')
        {
            name.Length--;
            starts.RemoveAt(starts.Count - 1);
            ends.RemoveAt(ends.Count - 1);
        }

        // A change only in the part cut off isn't in the name shown.
        var cut = name.Length > MaxLength;
        if (cut)
        {
            var limit = ends[MaxLength - 1];
            name.Length = MaxLength;
            starts.RemoveRange(MaxLength, starts.Count - MaxLength);
            ends.RemoveRange(MaxLength, ends.Count - MaxLength);
            changes.RemoveAll(change => change.At >= limit);
        }

        return new Fitting(name.ToString(), [.. changes.Select(change => change.Change)], cut, starts, ends);
    }

    // The note: "Changed for the PS2's menu: é → e, ★ left out, cut to 79 characters.", empty for no change.
    internal static string Phrase(IReadOnlyList<string> changes, bool cut)
    {
        IEnumerable<string> all = cut ? [.. changes, "cut to " + MaxLength.ToString(CultureInfo.InvariantCulture) + " characters"] : changes;
        var list = all.ToList();
        return list.Count == 0 ? string.Empty : "Changed for the PS2's menu: " + string.Join(", ", list) + ".";
    }

    // A change named once, where it first comes.
    private static void Note(List<(string Change, int At)> changes, string change, int at)
    {
        if (!changes.Exists(each => string.Equals(each.Change, change, StringComparison.Ordinal)))
        {
            changes.Add((change, at));
        }
    }

    // A letter's plain letters by Unicode decomposition, its accents left out (é → e), when that is printable ASCII; else null.
    private static string? Plain(Rune rune)
    {
        var letters = new string([.. rune.ToString().Normalize(NormalizationForm.FormD)
            .Where(letter => CharUnicodeInfo.GetUnicodeCategory(letter) != UnicodeCategory.NonSpacingMark)]);
        return letters.Length > 0 && letters != rune.ToString() && letters.All(letter => letter is >= ' ' and <= '~') ? letters : null;
    }

    // A character a note can name: one that shows, not a control, a format character or an accent on its own.
    private static bool Visible(Rune rune) => Rune.GetUnicodeCategory(rune) is not (
        UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark
        or UnicodeCategory.EnclosingMark or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned);
}

/// <summary>
/// A name as Add item…'s and Rename…'s box fits it while it is typed or pasted (<see cref="MenuNames.Fit"/>): the name
/// shown (<see cref="Name"/>, which the box then holds) and the note of every change that made it from what was typed
/// (<see cref="Note"/>), empty when nothing was changed. Each change of the box gives the next one (<see cref="Edit"/>):
/// the characters the box kept keep what they were typed as, so "ó → o" is named while that "o" is in the name and goes
/// with it, and what the change brings is fitted as typed. A name cut to 79 characters says so until its end is edited.
/// </summary>
public sealed class TypedName
{
    // What was typed, as fitting reads it (MenuNames.Clean); whether it was cut before and its end not edited since.
    private readonly string _typed;
    private readonly bool _cut;
    private readonly Fitting _fitted;

    private TypedName(string typed, bool cut)
    {
        _typed = typed;
        _cut = cut;
        _fitted = MenuNames.Fitted(typed);
    }

    /// <summary>An empty box.</summary>
    public static TypedName Empty { get; } = new(string.Empty, cut: false);

    /// <summary>The name fitted, as the box shows it.</summary>
    public string Name => _fitted.Name;

    /// <summary>"Changed for the PS2's menu: ó → o, é → e, ™ left out.": every change in the name shown; empty for none.</summary>
    public string Note => MenuNames.Phrase(_fitted.Changes, _cut || _fitted.Cut);

    /// <summary>
    /// The name after the box changed from <see cref="Name"/> to <paramref name="box"/> (a character typed, taken out, a
    /// paste, the whole text replaced): the part the box kept at each end keeps what it was typed as; a character left
    /// out between two the box kept stays with them when the change only adds; the rest is <paramref name="box"/>'s.
    /// This one when the box holds the name shown.
    /// </summary>
    public TypedName Edit(string box)
    {
        ArgumentNullException.ThrowIfNull(box);
        var shown = Name;
        if (string.Equals(box, shown, StringComparison.Ordinal))
        {
            return this;
        }

        var prefix = 0;
        while (prefix < shown.Length && prefix < box.Length && shown[prefix] == box[prefix])
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < shown.Length - prefix && suffix < box.Length - prefix && shown[^(suffix + 1)] == box[^(suffix + 1)])
        {
            suffix++;
        }

        // Where what was typed for the part kept at each end begins and ends.
        var after = suffix == 0 ? _typed.Length : _fitted.Starts[shown.Length - suffix];
        var before = prefix + suffix == shown.Length ? after : Math.Min(prefix == 0 ? 0 : _fitted.Ends[prefix - 1], after);
        var text = MenuNames.Clean(_typed[..before] + box[prefix..(box.Length - suffix)] + _typed[after..]);
        var fitted = MenuNames.Fitted(text);
        return fitted.Cut
            ? new TypedName(text[..fitted.Ends[^1]], cut: true)
            : new TypedName(text, _cut && suffix > 0 && fitted.Name.Length > 0);
    }
}

/// <summary>A name fitted (<see cref="MenuNames.Fit"/>): its text, the changes named, whether it was cut, and where each character came from in what was typed.</summary>
internal sealed record Fitting(string Name, IReadOnlyList<string> Changes, bool Cut, IReadOnlyList<int> Starts, IReadOnlyList<int> Ends);
