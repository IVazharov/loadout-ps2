using Loadout.Bay;
using Loadout.Files;

namespace Loadout.Setup;

/// <summary>A path of a start-up menu's item or button that starts a file from the partition <paramref name="Partition"/>, which OPL left.</summary>
internal sealed record OldStart(StartupMenu Menu, string Partition, string Value);

/// <summary>
/// What the start-up menus still start from a partition OPL left, though the one it uses has the same file: what Finish, on the Files tab,
/// points there. Until then OPL's settings and the rule about the last way to start Loadout Bay go by a copy they don't know.
/// </summary>
internal static class OldStarts
{
    /// <summary>Those paths, as far as the read tells them; none while a change of OPL's partition isn't over.</summary>
    public static IReadOnlyList<OldStart> Of(SetupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var info = snapshot.Info;
        if (info is not { OplSetting: OplSetting.Named, OplMove.Now: OplMoveNow.Ended, OplLeft.Count: > 0, OplPartition.Length: > 0 })
        {
            return [];
        }

        List<string> left = [.. info.OplLeft.Select(each => each.Name).Where(name => name != info.OplPartition).Distinct(StringComparer.Ordinal)];
        return [.. OplMenus.PlanAsRead(snapshot, left, info.OplPartition, drops: false).Changes.SelectMany(change =>
        {
            var after = MenuTargets.StartsFrom(snapshot.With(change.Files), info.OplPartition).Where(start => start.Launcher == change.Menu.Launcher).ToList();
            return left.SelectMany(name => MenuTargets.StartsFrom(snapshot, name)
                .Where(start => start.Launcher == change.Menu.Launcher)
                .SelectMany(start => start.Values.Where(value => after.Exists(then => then.Item == start.Item && then.Values.Any(path => MenuTargets.SameFile(path, value, anyCase: true)))))
                .Select(value => new OldStart(change.Menu, name, value)));
        })];
    }

    /// <summary>
    /// Whether a path is only the next choice of each item and button that has it: they start the same file from another partition first, as
    /// Finish leaves them, so nothing starts this one while that file is there. False for a path no menu Loadout reads has.
    /// </summary>
    public static bool IsOnlySecond(SetupSnapshot snapshot, string path)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(path);
        var naming = StartupMenus.Of(snapshot).Menus
            .SelectMany(menu => (menu.Menu?.Items.Where(item => !item.IsSeparator).Select(item => item.Paths) ?? [])
                .Concat((menu.Menu?.Buttons ?? []).Concat(menu.Buttons?.Entries ?? []).Select(button => button.Paths)))
            .Select(paths => (Paths: paths, At: Enumerable.Range(0, paths.Count).Where(at => IsThis(paths[at])).DefaultIfEmpty(-1).First()))
            .Where(each => each.At >= 0)
            .ToList();
        return naming.Count > 0 && naming.TrueForAll(each => MenuTargets.OnlyRepeats(each.Paths[each.At], each.Paths.Take(each.At), snapshot));

        bool IsThis(string value) => string.Equals(MenuTargets.HardDiskPath(MenuTargets.WithoutRunKelf(value)), MenuTargets.HardDiskPath(path) ?? path, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Why the last way to start Loadout Bay stays, while a menu still starts the one in a partition OPL left: Finish makes it a way that counts.
    /// Null where that isn't so.
    /// </summary>
    public static string? KeepsBay(SetupSnapshot snapshot) =>
        Of(snapshot).FirstOrDefault(start => BayWays.NamesBay(snapshot, MenuTargets.WithoutRunKelf(start.Value))) is { } old
            ? FilesTexts.BayStartsFromOld(old.Menu.Title, old.Menu.IsButtons, BayWire.NameText(old.Partition))
            : null;
}
