using System.Globalization;
using Loadout.Bay;

namespace Loadout.Files;

/// <summary>
/// The names the items of one copy to the PS2 get in one folder of <paramref name="place"/>, by <see cref="FileNames.Fit"/>'s
/// rules. <paramref name="onPs2"/> is every name that folder holds, as its listing has them: two that differ only in case
/// are two files on the hard disk and on a memory card.
/// </summary>
public sealed class CopyNames(Place place, IEnumerable<string> onPs2)
{
    // The folder's names, and by the name they take each other for (FileNames.Comparer) the first of them.
    private readonly HashSet<string> _exact = [.. onPs2];
    private readonly Dictionary<string, string> _there = FirstOf(onPs2, FileNames.Comparer(place));

    // The names this copy gave, and the number to try next for each name that was taken: the ones below it stay taken.
    private readonly HashSet<string> _given = new(FileNames.Comparer(place));
    private readonly Dictionary<string, int> _next = new(FileNames.Comparer(place));

    /// <summary>
    /// The name for <paramref name="pcName"/>, which no other item of the copy then gets. One that needs no change may be one
    /// of the folder's, which the copy then replaces once asked: it is answered as the PS2 has it, also where only its case
    /// differs, so that the file is replaced and no second one is made beside it. One that had to change never is one of the
    /// folder's, in any case of its letters off a memory card.
    /// </summary>
    public string For(string pcName, bool folder)
    {
        ArgumentNullException.ThrowIfNull(pcName);
        var (name, most) = (FileNames.Plain(pcName), FileNames.MaxLength(place, folder));
        var plain = FileNames.Shortened(name, string.Empty, most, folder);
        if (plain.Equals(pcName, StringComparison.Ordinal) && _given.Add(plain))
        {
            // A name Loadout Bay couldn't make isn't answered, though the place takes the two for one.
            return !_exact.Contains(plain) && _there.TryGetValue(plain, out var there) && BayWire.IsPathName(there) ? there : plain;
        }

        var number = _next.GetValueOrDefault(plain, 1);
        string free;
        do
        {
            free = number == 1 ? plain : FileNames.Shortened(name, " (" + number.ToString(CultureInfo.InvariantCulture) + ")", most, folder);
            number++;
        }
        while (_there.ContainsKey(free) || !_given.Add(free));

        _next[plain] = number;
        return free;
    }

    private static Dictionary<string, string> FirstOf(IEnumerable<string> names, IEqualityComparer<string> comparer)
    {
        var first = new Dictionary<string, string>(comparer);
        foreach (var name in names)
        {
            first.TryAdd(name, name);
        }

        return first;
    }
}
