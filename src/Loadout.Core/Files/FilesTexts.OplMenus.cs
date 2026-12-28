using Loadout.Bay;

namespace Loadout.Files;

/// <summary>The words of the start-up menus pointed at OPL's partition.</summary>
public static partial class FilesTexts
{
    /// <summary>
    /// X18, for what a launcher goes on starting from the partition OPL left: "Free HDBoot's item HDLGameInstaller still starts
    /// from the old partition. That works." <paramref name="buttons"/> are in <c>MenuTargets.ButtonWords</c>' form.
    /// </summary>
    internal static string StillStartsFromOld(string launcher, IReadOnlyList<string> items, IReadOnlyList<string> buttons)
    {
        List<string> what = [.. items.Count == 0 ? [] : new[] { (items.Count == 1 ? "item " : "items ") + MenuItemsNamed(items) }, .. buttons];
        return launcher + "'s " + MenuItemsNamed(what) + (items.Count + buttons.Count == 1 ? " still starts" : " still start") + " from the old partition. That works.";
    }

    /// <summary>For items whose program is told a file in the partition OPL left, wherever the item itself starts from: "OSDMenu's item NHDDL still uses a file in the old partition. That works."</summary>
    internal static string StillUsesOld(string launcher, IReadOnlyList<string> items) =>
        launcher + "'s " + (items.Count == 1 ? "item " : "items ") + MenuItemsNamed(items) + (items.Count == 1 ? " still uses" : " still use") + " a file in the old partition. That works.";

    /// <summary>
    /// On the Start-up menu tab, beside <see cref="StartThemFrom"/>: "2 items start programs from +OPL, which OPL no longer uses.", by the partition each
    /// one's first path is in, and whether it is a button.
    /// </summary>
    internal static string MenuStartsFromLeft(IReadOnlyList<(string Partition, bool Button)> firsts)
    {
        var buttons = firsts.Count(first => first.Button);
        var items = firsts.Count - buttons;
        List<string> what = [.. items == 0 ? [] : new[] { items == 1 ? "1 item" : Number(items) + " items" }, .. buttons == 0 ? [] : new[] { buttons == 1 ? "1 button" : Number(buttons) + " buttons" }];
        return string.Join(" and ", what) + (firsts.Count == 1 ? " starts a program" : " start programs") + " from "
            + Named([.. firsts.Select(first => BayWire.NameText(first.Partition)).Distinct(StringComparer.Ordinal)]) + ", which OPL no longer uses.";
    }

    /// <summary>For the start-up file of OSDMenu's MBR, which no tab shows as a menu and Loadout never changes.</summary>
    internal static string FileStillStartsFromOld(string file) => file + " still starts programs from the old partition. That works.";

    /// <summary>What a start-up file goes on starting, where only its text tells that it names the old partition.</summary>
    internal const string SomePrograms = "programs";

    /// <summary>
    /// Items and buttons by name, those that change and those that stay alike: a fourth by its name too, as "and 1 more" says no
    /// less. Empty for none.
    /// </summary>
    internal static string MenuItemsNamed(IReadOnlyList<string> names) =>
        names.Count == 0 ? string.Empty : names.Count == 4 ? string.Join(", ", names.Take(3)) + " and " + names[3] : Named(names);

    /// <summary>
    /// For a menu whose file would pass the length Loadout Bay reads (<c>SetupSaver.MaxMenuBytes</c>). <paramref name="works"/>: each item and
    /// button that was to change starts a file that is there from the partition OPL left last; else no more is said than that it stays.
    /// </summary>
    internal static string MenuWouldBeTooLong(string file, bool buttons, bool works) => works
        ? file + " is too long to change, so its " + (buttons ? "buttons" : "items") + " go on starting from the old partition. That works."
        : file + " would be longer than the 32 KB Loadout Bay reads, so it stays as it is.";
}
