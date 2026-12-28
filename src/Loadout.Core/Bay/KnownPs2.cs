using System.Text;

namespace Loadout.Bay;

/// <summary>
/// A PS2 Loadout has connected to, told by its console key (<see cref="BayConsoleInfo.ConsoleKey"/>): <paramref name="Host"/> is only where
/// it was last. <paramref name="Name"/> is the person's, null while it is the only one; one <paramref name="Forgotten"/> isn't listed, and
/// keeps its records and its name for when Loadout connects to it again.
/// </summary>
public sealed record KnownPs2(string Key, string Host, DateTimeOffset LastConnected, string? Name, bool Forgotten)
{
    /// <summary>Its name, or where it was last while it has none.</summary>
    public string Called => Name ?? "The PS2 at " + Host;

    internal bool Is(string? key) => string.Equals(Key, key, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The PS2s Loadout knows, where they are more than one, for the lists of copies and backups on this PC a person picks from: a row says whose it is, or that
/// this isn't known. With one PS2 alone such a list has none of it.
/// </summary>
/// <param name="NameOf">What the PS2 with a console key is called in a sentence, a forgotten one and one Loadout hasn't met too.</param>
public sealed record SeveralPs2s(Func<string, string> NameOf)
{
    /// <summary>
    /// What the row of a copy kept from the PS2 with <paramref name="copyKey"/> ends with on the PS2 with <paramref name="consoleKey"/>, where it can't be told
    /// that this is the one: a copy without a key, or a PS2 whose Loadout Bay gives none. Null where it is known to be.
    /// </summary>
    public string? Doubt(string? copyKey, string? consoleKey) =>
        string.IsNullOrEmpty(copyKey) ? " · not known which PS2 it's from" : string.IsNullOrEmpty(consoleKey) ? " · from " + NameOf(copyKey) : null;
}

/// <summary>The names of PS2s, from the second one on: 1 to 24 characters, no two listed ones alike.</summary>
public static class Ps2Names
{
    public const int Longest = 24;

    /// <summary>A name as it is kept: without spaces at its ends or characters no line of text has, and cut at <see cref="Longest"/>; empty for none.</summary>
    public static string Clean(string? typed)
    {
        var name = new StringBuilder();
        foreach (var letter in (typed ?? string.Empty).Where(letter => !char.IsControl(letter)))
        {
            name.Append(letter);
        }

        var clean = name.ToString().Trim();
        return clean.Length <= Longest ? clean : clean[..Longest].TrimEnd();
    }

    /// <summary>The name offered for a PS2 without one: "PS2 1", or the first number free.</summary>
    public static string Next(IEnumerable<string?> taken)
    {
        var names = taken.OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Enumerable.Range(1, names.Count + 1).Select(number => "PS2 " + number).First(name => !names.Contains(name));
    }

    /// <summary>
    /// "Bedroom has that name already.", when a listed PS2 other than <paramref name="key"/>'s is called what was typed; null when none is.
    /// </summary>
    public static string? Taken(string? typed, IEnumerable<KnownPs2> known, string? key)
    {
        var name = Clean(typed);
        return known.FirstOrDefault(ps2 => !ps2.Forgotten && !ps2.Is(key) && string.Equals(ps2.Name, name, StringComparison.OrdinalIgnoreCase)) is { } other
            ? other.Name + " has that name already."
            : null;
    }
}

/// <summary>What a Connect does with the PS2 that answers it (<see cref="Ps2Rule.Meets"/>).</summary>
public enum Ps2Meeting
{
    /// <summary>It is the PS2 picked, or the one meant: go on.</summary>
    GoOn,

    /// <summary>The address was typed or found, and Loadout hasn't met the PS2 there while it knows another: it asks for its name first.</summary>
    Unmet,

    /// <summary>It is another PS2 than the one picked, which is looked for first.</summary>
    NotThePicked,
}

/// <summary>What the search for the PS2 picked found (<see cref="Ps2Rule.Finds"/>).</summary>
public enum Ps2FoundKind
{
    None,

    /// <summary>The PS2 picked, at whatever address: Loadout connects to it unasked.</summary>
    Picked,

    /// <summary>Only another one it has met, also one it forgot.</summary>
    Known,

    /// <summary>Only one it hasn't met.</summary>
    Unmet,

    /// <summary>Only one that didn't say which PS2 it is.</summary>
    Untold,

    /// <summary>Several, the one picked not among them.</summary>
    Several,
}

/// <summary>A Loadout Bay the search found, with the key of the console it runs on; null when it didn't say.</summary>
public sealed record AnsweringPs2(FoundBay Bay, string? Key);

/// <summary>
/// The rule of several PS2s: Loadout never goes to another PS2 than the one picked without a yes. A PS2 is its console key, and its address
/// only where it was last; one that gives no key works by its address, as every PS2 did before.
/// </summary>
public static class Ps2Rule
{
    /// <summary>
    /// What to do with the PS2 whose key is <paramref name="answers"/>, at the address in Settings. <paramref name="picked"/> is the key kept
    /// with that address; none is, once an address was typed or taken from a search: what answers there is then the one meant, and only one
    /// Loadout hasn't met gets a name first, where it knows another.
    /// </summary>
    public static Ps2Meeting Meets(string? picked, string? answers, IReadOnlyList<KnownPs2> known)
    {
        ArgumentNullException.ThrowIfNull(known);
        return string.IsNullOrEmpty(answers) ? Ps2Meeting.GoOn
            : !string.IsNullOrEmpty(picked) ? string.Equals(picked, answers, StringComparison.OrdinalIgnoreCase) ? Ps2Meeting.GoOn : Ps2Meeting.NotThePicked
            : known.Any(ps2 => ps2.Is(answers)) || known.All(ps2 => ps2.Forgotten) ? Ps2Meeting.GoOn
            : Ps2Meeting.Unmet;
    }

    /// <summary>
    /// What the search for the PS2 with the key <paramref name="picked"/> found, and the one it is about: the picked one wherever it is,
    /// else the only one there; none of several.
    /// </summary>
    public static (Ps2FoundKind Kind, AnsweringPs2? One) Finds(string picked, IReadOnlyList<AnsweringPs2> found, IReadOnlyList<KnownPs2> known)
    {
        ArgumentException.ThrowIfNullOrEmpty(picked);
        ArgumentNullException.ThrowIfNull(found);
        ArgumentNullException.ThrowIfNull(known);
        if (found.FirstOrDefault(ps2 => string.Equals(ps2.Key, picked, StringComparison.OrdinalIgnoreCase)) is { } there)
        {
            return (Ps2FoundKind.Picked, there);
        }

        return found switch
        {
            [] => (Ps2FoundKind.None, null),
            [{ Key: null or "" } one] => (Ps2FoundKind.Untold, one),
            [var one] => (known.Any(ps2 => ps2.Is(one.Key)) ? Ps2FoundKind.Known : Ps2FoundKind.Unmet, one),
            _ => (Ps2FoundKind.Several, null),
        };
    }
}
