namespace Loadout.Core;

/// <summary>A label with its access key marked by an underscore ("_Format…"), as WPF's AccessText takes it.</summary>
public static class AccessLabel
{
    /// <summary>
    /// The label as it stands on the screen, for a screen reader: without its access key's mark, the first underscore before
    /// another character, and with every other one, as those of a card's name in it, two together being one, as
    /// WPF shows them.
    /// </summary>
    public static string Spoken(string label)
    {
        ArgumentNullException.ThrowIfNull(label);
        var mark = label.IndexOf('_', StringComparison.Ordinal);
        while (mark >= 0 && mark + 1 < label.Length && label[mark + 1] == '_')
        {
            mark = label.IndexOf('_', mark + 2);
        }

        return (mark >= 0 && mark + 1 < label.Length ? label.Remove(mark, 1) : label).Replace("__", "_", StringComparison.Ordinal);
    }
}
