using Loadout.Bay;
using Loadout.Files;

namespace Loadout.Setup;

/// <summary>
/// "Add to the start-up menu…" of a program on the Files tab: whether the menu the Start-up menu tab shows can take it, and what the tab's
/// dialogs start with. The item itself is made there, by that tab's own rules.
/// </summary>
public static class MenuFromFile
{
    /// <summary>
    /// Why the menu shown can't get an item for the program at <paramref name="wirePath"/>; null where it can. <paramref name="set"/> are
    /// the PS2's menus and <paramref name="session"/> the one shown, both null before a read.
    /// </summary>
    public static string? Off(StartupMenuSet? set, MenuSession? session, SetupSnapshot? snapshot, string wirePath)
    {
        ArgumentNullException.ThrowIfNull(wirePath);
        if (set is null || snapshot is null || (session is null && set.Menus.Count > 0))
        {
            return FilesTexts.NoMenuYet;
        }

        if (session is null)
        {
            return (set.Card ?? FilesTexts.NoMenuYet).TrimEnd('.') + ".";
        }

        return RowOf(wirePath) is not { } row ? FilesTexts.NoLauncherPath
            : !session.CanEdit ? session.Menu.ReadOnly ?? FilesTexts.NoMenuYet
            : session.AddWhy.Length > 0 ? session.AddWhy
            : new MenuPaths(session.Edited, snapshot) is var paths && !paths.Devices.Contains(row.Device) ? paths.DevicesNote
            : null;
    }

    /// <summary>The program as a row of the paths dialog; null for a path no launcher's settings can hold.</summary>
    public static PathRow? RowOf(string wirePath) =>
        Ps2PathText.Of(wirePath) is null || Place.Of(wirePath) is not { } at ? null : new PathRow(Ps2PathText.DeviceOf(at.Place), at.Place.Name, at.Inner);

    /// <summary>
    /// Which of Add item…'s <paramref name="choices"/> is the program itself, as an app in OPL's <c>APPS</c> is, with its name; null for
    /// none, where the paths dialog takes it.
    /// </summary>
    public static int? ChoiceOf(IReadOnlyList<AddChoice> choices, string wirePath)
    {
        ArgumentNullException.ThrowIfNull(choices);
        ArgumentNullException.ThrowIfNull(wirePath);
        var at = choices.ToList().FindIndex(choice => !choice.IsAnotherProgram && choice is { Paths: [var only], Args.Count: 0 }
            && string.Equals(MenuTargets.HardDiskPath(only), wirePath, StringComparison.OrdinalIgnoreCase));
        return at < 0 ? null : at;
    }

    /// <summary>
    /// The name a new item starts with, as a menu takes it: the file's without its ending, or for a <c>BOOT.ELF</c>, as most programs' is,
    /// that of the folder it is in.
    /// </summary>
    public static string NameOf(string wirePath)
    {
        ArgumentNullException.ThrowIfNull(wirePath);
        var names = (Place.Of(wirePath)?.Inner ?? string.Empty).Split('/').Select(name => BayWire.NameText(BayWire.UnescapeName(name))).ToList();
        var file = Path.GetFileNameWithoutExtension(names[^1]);
        return MenuNames.Fit(file.Equals("BOOT", StringComparison.OrdinalIgnoreCase) && names.Count > 1 ? names[^2] : file).Name;
    }
}
