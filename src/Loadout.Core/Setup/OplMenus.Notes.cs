using Loadout.Bay;
using Loadout.Files;

namespace Loadout.Setup;

/// <summary>
/// A line on the Start-up menu tab about what a menu starts from a partition OPL left; <see cref="Button"/> changes it (<see cref="FilesJobs.FinishOplAsync"/>),
/// with <see cref="Tip"/> as its tooltip. Null for a line that only tells.
/// </summary>
public sealed record OplMenuNote(string Text, string? Button = null, string? Tip = null);

public static partial class OplMenus
{
    /// <summary>
    /// Whether Finish, on the Files tab, points what a menu starts from <paramref name="from"/>, a partition OPL left, at the one OPL uses, as far as this read
    /// tells it: by the rule of <see cref="NotesOf"/>, also after the message about it got its "Leave it".
    /// </summary>
    public static bool CanFinish(SetupSnapshot setup, string from)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentException.ThrowIfNullOrEmpty(from);
        return MayFinish(setup.Info) && setup.Info.OplLeft.Any(left => left.Name == from) && PlanAsRead(setup, from, setup.Info.OplPartition, drops: false).Changes.Count > 0;
    }

    /// <summary>
    /// What <paramref name="menu"/> starts from the partitions OPL left, as far as the page's read tells it: how many of its items and buttons do so by their
    /// first path, with the button that points them at the partition OPL uses, then a line for each that stays for want of a free place. Nothing while OPL's
    /// partition isn't known, on a shared disk, for a menu Loadout doesn't change, and while a change of the partition isn't over.
    /// </summary>
    public static IReadOnlyList<OplMenuNote> NotesOf(SetupSnapshot setup, StartupMenu menu)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(menu);
        var info = setup.Info;
        if (menu.ReadOnly is not null || !MayFinish(info))
        {
            return [];
        }

        // By the rule of Finish, which the button is: what stays there for want of a free place stays in it too.
        var plan = PlanAsRead(setup, [.. info.OplLeft.Select(left => left.Name)], info.OplPartition, drops: false);
        var to = BayWire.NameText(info.OplPartition);
        bool IsThis(StartupMenu? other) => other is not null && other.Launcher == menu.Launcher && other.Paths.SequenceEqual(menu.Paths, StringComparer.Ordinal);
        var firsts = plan.Changes.FirstOrDefault(change => IsThis(change.Menu))?.Firsts ?? [];
        return
        [
            .. firsts.Count == 0 ? [] : new[]
            {
                new OplMenuNote(FilesTexts.MenuStartsFromLeft(firsts), FilesTexts.StartThemFrom(to, firsts.Count == 1), FilesTexts.OplFinishTip(to, plan.Changes)),
            },
            .. plan.Stays.Where(stays => IsThis(stays.Menu)).Select(stays => new OplMenuNote(stays.Why)),
        ];
    }

    private static bool MayFinish(BayConsoleInfo info) => info is { OplSetting: OplSetting.Named, OplMove.Now: OplMoveNow.Ended, OplLeft.Count: > 0, OplPartition.Length: > 0, ApaJail: false };
}
