using Loadout.Apps;
using Loadout.Bay;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>What else Loadout shows that a change of the Files tab made old, by the paths on the PS2 it changed.</summary>
public static class FilesTouched
{
    /// <summary>
    /// Whether PS2 Setup's read is old, and the Apps page's, which lists the apps by the same folder and settings files: a settings file of a launcher or of OPL it looked at, there or not, or anything in OPL's
    /// <c>APPS</c> or a memory card's <c>OPL</c> folder, is one of <paramref name="paths"/>, in one, or holds one. So is the file Loadout Bay was started from, which that read knows to be there, each copy of it a menu names, there or not, and any in a
    /// folder that read listed, or such a folder itself: the rule about the last way to start it goes by those lists (<see cref="BayWays"/>).
    /// </summary>
    public static bool Setup(SetupSnapshot setup, IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(paths);
        IReadOnlyList<string> read = [.. setup.Files.Keys, .. setup.Info.BayPath is { } bay ? [bay] : Array.Empty<string>(), .. BayWays.NamedCopies(setup), "mc0:/OPL", "mc1:/OPL", .. setup.HasOplPartition ? [PsApps.AppsFolder(setup.Info)] : Array.Empty<string>()];
        return Meet(read, paths) || paths.Any(path => MeetsAListing(setup, path));
    }

    private static bool MeetsAListing(SetupSnapshot setup, string path)
    {
        var (name, slash) = (path[(path.LastIndexOf('/') + 1)..], path.LastIndexOf('/'));
        var bay = slash > 0 && name.Equals(BayUpgrade.HardDiskElfName, StringComparison.OrdinalIgnoreCase);
        return setup.Listings.Keys.Any(listed =>
            MenuTargets.IsAtOrUnder(listed, path, anyCase: true) || (bay && MenuTargets.IsAtOrUnder(path[..slash], listed, anyCase: true)));
    }

    /// <summary>Whether the Memory cards tab's read is old: something on a memory card, or in OPL's <c>VMC</c> folder on the hard disk.</summary>
    public static bool Cards(SetupSnapshot setup, IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(paths);
        return paths.Any(path => Place.Of(path) is { Place.Slot: not null }) || (setup.HardDiskOplFolder is { } opl && Meet([opl + "/VMC"], paths));
    }

    /// <summary>
    /// What a question says where its yes drops changes another tab of PS2 Setup hasn't saved, by those tabs' own rules for a new read
    /// (<see cref="OplForm.Rebase"/>, <see cref="MenuSession.Rebase"/>): null where they are kept. <paramref name="goes"/> are the paths that go,
    /// with all in them, and <paramref name="comes"/> the files that come or are replaced, each with its new bytes, null where those aren't known.
    /// </summary>
    internal static string? Drops(SetupSnapshot setup, UnsavedSetup unsaved, IReadOnlyList<string> goes, IReadOnlyDictionary<string, byte[]?> comes)
    {
        var files = setup.Files.Keys.Where(path => goes.Any(gone => MenuTargets.IsAtOrUnder(path, gone, anyCase: true)))
            .ToDictionary(path => path, _ => (byte[]?)null, StringComparer.OrdinalIgnoreCase);
        foreach (var (path, content) in comes.Where(file => setup.Files.ContainsKey(file.Key)))
        {
            // Bytes no settings file has, where the new ones aren't known.
            files[path] = content ?? [0];
        }

        if (files.Count == 0)
        {
            return null;
        }

        var after = setup.With(files);
        var menus = StartupMenus.Of(after).Menus;
        return FilesTexts.ChangesGo(
            unsaved.Opl is { } form && OplTexts.Dropped(form, form.Rebase(after)) is not null,
            unsaved.Menus.Any(session => session.Changes > 0
                && !menus.Any(menu => menu.Id.Equals(session.Menu.Id, StringComparison.OrdinalIgnoreCase) && session.Rebase(menu, after).Changes > 0)));
    }

    private static bool Meet(IReadOnlyList<string> read, IReadOnlyList<string> paths) =>
        read.Any(one => paths.Any(path => MenuTargets.IsAtOrUnder(path, one, anyCase: true) || MenuTargets.IsAtOrUnder(one, path, anyCase: true)));
}

/// <summary>What the other tabs of PS2 Setup have changed and not saved: OPL's settings (null for nothing) and the Start-up menu's menus.</summary>
public sealed record UnsavedSetup(OplForm? Opl, IReadOnlyList<MenuSession> Menus)
{
    public static UnsavedSetup None { get; } = new(null, []);

    /// <summary>Whether there is any.</summary>
    public bool Any => Opl is not null || Menus.Count > 0;
}
