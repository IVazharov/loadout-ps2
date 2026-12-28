using Loadout.Apps;
using Loadout.Bay;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>
/// What the partition OPL left has that the one it uses doesn't, by its files' paths in it: <paramref name="OnlyInOld"/>, and
/// <paramref name="Other"/>, those of another size or date there. A game that saves on a memory card changes neither of its card's file, so
/// nothing here says that nothing in the old one is newer.
/// </summary>
public sealed record OldOplDiffers(IReadOnlyList<string> OnlyInOld, IReadOnlyList<string> Other)
{
    public static OldOplDiffers None { get; } = new([], []);
}

/// <summary>
/// The removal of a partition OPL left, as the question put it: <paramref name="Removal"/> has the partition with its files, the question, or why
/// there is none; <paramref name="Menus"/> what becomes of the start-up menus before it goes.
/// </summary>
public sealed record OldOplPlan(RemovalPlan Removal, OplMenuPlan Menus, OldOplDiffers Differs) : IDisposable
{
    /// <summary>
    /// The question that comes first, how the PS2 was started this time (<see cref="OplStartQuestion"/>): with its answer the plan is made again.
    /// Null for none.
    /// </summary>
    public FileQuestion? StartQuestion { get; init; }

    /// <summary>The start that is asked about (<see cref="OplStartSeen.MenuRun"/>), and the read it was seen in.</summary>
    internal string? Run { get; init; }

    internal SetupSnapshot? Asked { get; init; }

    /// <summary>With <see cref="StartQuestion"/>, where the PS2's clock tells no time: the connection, which only shows that the same start still runs.</summary>
    internal OldOplStay? Stay { get; init; }

    /// <summary>What was known of the PS2's start as it was asked, where a start-up menu names the partition: the PS2 must have been seen to start without it. Null where none does.</summary>
    internal OplStart? Proof { get; init; }

    /// <summary>Whether a start-up menu started an OPL.</summary>
    internal bool StartsOpl { get; init; }

    public void Dispose() => Stay?.Dispose();
}

/// <summary>What the question of <see cref="OldOplRemoval"/> says in place of a partition's own (<see cref="PartitionRemoval"/>).</summary>
internal sealed record OldOplWords(string Title, string Body, IReadOnlyList<string> Lines, string Note);

/// <summary>A connection that is kept while a question stands.</summary>
internal sealed class OldOplStay : IDisposable
{
    private readonly TaskCompletionSource<bool> _over = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly LoadoutBayClient _bay;
    private readonly Task<bool> _stays;

    public OldOplStay(LoadoutBayClient bay)
    {
        _bay = bay;
        _stays = bay.StayWhileAsync(_over.Task, CancellationToken.None);
        _ = _stays.ContinueWith(stays => stays.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
    }

    /// <summary>The connection, for the next command.</summary>
    /// <exception cref="LoadoutBayException">It was lost meanwhile.</exception>
    public async Task<LoadoutBayClient> GoOnAsync()
    {
        _over.TrySetResult(true);
        await _stays.ConfigureAwait(false);
        return _bay;
    }

    public void Dispose()
    {
        _over.TrySetResult(true);
        _bay.Dispose();
    }
}

/// <summary>
/// Remove partition… on one that OPL left: whether it may go. It may hold the only way to start OPL or Loadout Bay, and saves nobody has anywhere
/// else, so it goes only once the PS2 was seen to start without it, after it is out of every start-up menu, and never by itself.
/// </summary>
public static class OldOplRemoval
{
    // The files of a move at the top of a partition it made, which are no user's.
    private static readonly string[] Marks = ["loadout-move.cfg", "loadout-move-whole.cfg"];

    // The items a question names before it counts the rest.
    private const int ItemsNamed = 3;

    /// <summary>
    /// Whether a partition is one that OPL left, by a change that is over: its removal goes this way (<see cref="FilesRunner.PlanRemoveOldOplAsync"/>).
    /// While a change isn't settled, or OPL's setting isn't known, no partition of OPL's goes, and one that OPL left by itself is told as such.
    /// </summary>
    public static bool IsOld(string partition, BayConsoleInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        return info is { OplSetting: OplSetting.Named, OplMove.Now: OplMoveNow.Ended } && partition != info.OplPartition && info.OplLeft.Any(left => left.Name == partition);
    }

    /// <summary>
    /// Whether a week has gone since <paramref name="moved"/>, the day of the change by this PC's date, as <paramref name="today"/> is. False where
    /// no day is known, and for one that is still to come: the date was changed since.
    /// </summary>
    public static bool WeekPassed(DateOnly? moved, DateOnly today) => moved is { } day && day.DayNumber + 7 <= today.DayNumber;

    /// <summary>
    /// Why it can't be removed, the line a control that is off says, by the page's read and <paramref name="start"/>, what is known of how the PS2
    /// starts; null when it can, where the look at the PS2 may still find a reason. In this order: a change of the menus is still to do; no start shows
    /// that the PS2 does without it (<see cref="OplStartQuestion.WhyItStays"/>); the last way to start Loadout Bay, with the menus as they will be;
    /// Loadout Bay's own reasons. A start that waits for its question counts as if the answer were yes: only where that helps is anybody asked.
    /// </summary>
    public static string? Off(BayPartition partition, FilesContext context, OplStartSeen? start)
    {
        ArgumentNullException.ThrowIfNull(partition);
        ArgumentNullException.ThrowIfNull(context);
        var (setup, to) = (context.Setup, context.Setup.Info.OplPartition);
        return Place.OfPartition(partition) is null ? PartitionRemoval.KeptBy(partition, setup, null)
            : OffBy(partition, setup, start, OplMenus.PlanAsRead(setup, partition.Name, to, drops: false), OplMenus.PlanAsRead(setup, partition.Name, to, drops: true));
    }

    // left is what a change of OPL's partition left to do in the menus, and menus what becomes of them before the partition goes.
    private static string? OffBy(BayPartition partition, SetupSnapshot setup, OplStartSeen? start, OplMenuPlan left, OplMenuPlan menus) =>
        setup.Info.ConfigUnparsed ? PartitionRemoval.KeptBy(partition, setup, null) ?? FilesTexts.WhyKept(FilesTexts.NeedsNotRead)
        : left.Changes.Count > 0 ? FilesTexts.MenuStartsFromOld
        : NeedsAStart(setup, partition, menus) && OplStartQuestion.WhyItStays(setup, start, partition.Name) is { } why ? why
        : PartitionRemoval.LastWayOf(Place.OfPartition(partition)!, AsIfYes(setup, start), Files(menus)) ?? PartitionRemoval.KeptBy(partition, setup, null);

    // Whether only a start shows that the PS2 does without the partition: where a menu names it; and where nothing Loadout sees surely starts Loadout
    // Bay once it is gone, as with the memory card out whose menu starts the PS2: that nothing in sight names it doesn't say that nothing does.
    private static bool NeedsAStart(SetupSnapshot setup, BayPartition partition, OplMenuPlan menus) =>
        IsNamed(setup, partition.Name) || !BayWays.Sure(BayWays.Without(setup.With(Files(menus)), [Place.OfPartition(partition)!.Root]));

    // The PS2 with what its start would prove, were the question about it answered with yes.
    private static SetupSnapshot AsIfYes(SetupSnapshot setup, OplStartSeen? start) =>
        start is { Verdict: OplStart.Started } ? setup with { ProvenLaunchers = OplStarts.Proven(start with { Verdict = OplStart.Proven }) } : setup;

    /// <summary>What a look at the PS2 says of the removal: why it is off, null for nothing, and what becomes of the menus before it.</summary>
    internal sealed record Judgement(string? Off, OplMenuPlan Menus, bool NeedsProof, bool StartsOpl);

    /// <summary>
    /// The same as <see cref="Off"/> by a look at the PS2 <paramref name="setup"/> was read from just now, changing nothing; and that a start-up menu, or
    /// HDD-OSD's own icon of OPL, still starts OPL afterwards, unless none does now. <paramref name="started"/> is whether one did as it was asked
    /// first, null for as it is now.
    /// </summary>
    internal static async Task<Judgement> JudgeAsync(
        LoadoutBayClient bay, BayPartition partition, SetupSnapshot setup, OplStartSeen? start, bool? started, CancellationToken cancellationToken)
    {
        var (gone, to) = (partition.Name, setup.Info.OplPartition);
        var left = await OplMenus.PlanAsync(bay, setup, [gone], to, _ => false, cancellationToken).ConfigureAwait(false);
        var menus = await OplMenus.PlanWithoutAsync(bay, setup, gone, to, cancellationToken).ConfigureAwait(false);
        var starts = started ?? await AnyIsThereAsync(bay, StartedOpls(setup, null), cancellationToken).ConfigureAwait(false);
        var off = OffBy(partition, setup, start, left, menus);
        if (off is null && starts
            && !await AnyIsThereAsync(bay, StartedOpls(AsIfYes(setup, start).With(Files(menus)), gone).Append("hdd0:" + to + ":pfs:/OPNPS2LD.ELF"), cancellationToken).ConfigureAwait(false))
        {
            off = FilesTexts.LastOplPartition(Place.OfPartition(partition)!.InWords);
        }

        return new Judgement(off, menus, NeedsAStart(setup, partition, menus), starts);
    }

    /// <summary>Whether a start-up menu's file, as Loadout Bay reads it, names the partition, or can't be read: then only a start shows that the PS2 does without it.</summary>
    internal static bool IsNamed(SetupSnapshot setup, string partition) => setup.Info.Launchers
        .Where(launcher => LauncherConfigs.LauncherName(launcher.Kind, launcher.ConfigPath) != StartupMenus.FunTuna)
        .Select(launcher => setup.File(launcher.ConfigPath))
        .Any(file => file.Content is { } content ? MenuTargets.GuardValues(content).Any(value => MenuTargets.IsOn(value, partition)) : file.Error is not null);

    // What the menus' items and buttons start that is an OPL, in another partition than the one that goes, and in the one OPL uses only where the
    // launcher is known to reach that one, or to be one of those of which one does.
    private static IEnumerable<string> StartedOpls(SetupSnapshot setup, string? gone) => StartupMenus.Of(setup).Menus.SelectMany(menu => Values(menu).Where(value =>
        BayWays.MaybeIsOpl(setup, value)
        && (MenuTargets.PartitionOf(MenuTargets.WithoutRunKelf(value)) is not { } on
            || (menu.Launcher != StartupMenus.FunTuna && !on.Equals(gone, StringComparison.OrdinalIgnoreCase)
                && (!on.Equals(setup.Info.OplPartition, StringComparison.OrdinalIgnoreCase)
                    || OplStarts.Reaches(setup, setup.Info.OplPartition, menu.Launcher) || OplStarts.IsOneOf(setup, menu.Launcher, setup.Info.OplPartition))))));

    private static IEnumerable<string> Values(StartupMenu menu) =>
        (menu.Menu is not { SwitchedOff: false } shown ? [] : shown.Items.Where(item => !item.IsSeparator).SelectMany(item => item.Paths))
            .Concat((menu.Menu?.Buttons ?? []).Concat(menu.Buttons?.Entries ?? []).SelectMany(button => button.Paths));

    // Whether one of these files is on the hard disk, asked of it; one on a memory card or the USB stick counts as there.
    private static async Task<bool> AnyIsThereAsync(LoadoutBayClient bay, IEnumerable<string> values, CancellationToken cancellationToken)
    {
        foreach (var path in values.Select(value => MenuTargets.HardDiskPath(MenuTargets.WithoutRunKelf(value))).Distinct(StringComparer.Ordinal).OrderBy(path => path is null ? 0 : 1).ToList())
        {
            try
            {
                if (path is null || (BayWire.IsPath(path) && await bay.CountTreeAsync(path, null, cancellationToken).ConfigureAwait(false) is { Files: 1, Folders: 0 }))
                {
                    return true;
                }
            }
            catch (LoadoutBayException ex) when (ex.Status is BayWire.StatusNotFound or BayWire.StatusNoDevice or BayWire.StatusBadOplPartition)
            {
                // Not this one.
            }
        }

        return false;
    }

    /// <summary>The new content of every file of the menus that change, by its path.</summary>
    internal static IReadOnlyDictionary<string, byte[]?> Files(OplMenuPlan menus) =>
        menus.Changes.SelectMany(change => change.Files).DistinctBy(file => file.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(file => file.Key, file => file.Value, StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether two looks found the same to do in the menus, to the byte.</summary>
    internal static bool Same(OplMenuPlan one, OplMenuPlan other)
    {
        var (files, others) = (Files(one), Files(other));
        return files.Count == others.Count && files.All(file => others.TryGetValue(file.Key, out var content) && file.Value.AsSpan().SequenceEqual(content));
    }

    // ---- The question ----

    /// <summary>What the partition OPL left has that the one it uses hasn't, a memory card first, by the looks at both.</summary>
    internal static OldOplDiffers Differ(PartitionLook old, PartitionLook now)
    {
        var there = now.Files.ToDictionary(file => file.Inner, StringComparer.Ordinal);
        var files = old.Files.Where(file => !Marks.Contains(file.Inner)).OrderBy(file => file.Inner.StartsWith("VMC/", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(file => file.Inner, StringComparer.Ordinal).ToList();
        return new OldOplDiffers(
            [.. files.Where(file => !there.ContainsKey(file.Inner)).Select(file => file.Inner)],
            [.. files.Where(file => there.TryGetValue(file.Inner, out var other) && PartitionLook.What(file) != PartitionLook.What(other)).Select(file => file.Inner)]);
    }

    /// <summary>
    /// How OPL left a partition: whether with a copy of it, so that what is in it is as it was on <paramref name="Day"/>, or by a switch without one.
    /// Where nothing tells, without one: then its saves may be nowhere else.
    /// </summary>
    internal sealed record LeftBy(bool Copied, DateOnly? Day);

    /// <summary>How OPL left <paramref name="partition"/>, by the PS2's record of the last change, else by what this PC noted of those before.</summary>
    internal static LeftBy HowLeft(BayConsoleInfo info, OplNotes notes, string partition)
    {
        var until = info.OplLeft.FirstOrDefault(left => left.Name == partition)?.Until;
        if (info.OplMove is { End: OplMoveEnd.Done } record && record.From == partition)
        {
            // Nor once OPL went back there by itself, and was set to the new one again.
            return new LeftBy(
                !record.IsSwitch && notes.ToldElsewhere != record.Id + "|" + partition, until ?? record.Date ?? notes.Jobs.FirstOrDefault(job => job.Id == record.Id)?.Day);
        }

        var last = notes.Jobs.FirstOrDefault(job => job.From == partition);
        return new LeftBy(last is { IsSwitch: false } && (until is null || last.Day is null || last.Day == until), until ?? last?.Day);
    }

    /// <summary>The question's words for the partition <paramref name="old"/> looked at; <paramref name="exits"/> where Loadout Bay's own Exit names it.</summary>
    internal static OldOplWords Words(
        PartitionLook old, RemovalCards cards, SetupSnapshot setup, OplStartSeen? start, OplMenuPlan menus, OldOplDiffers differs, LeftBy left, bool exits)
    {
        var (name, now) = (BayWire.NameText(old.Listed.Name), BayWire.NameText(setup.Info.OplPartition));
        IEnumerable<string> lines =
        [
            .. PartitionRemoval.LeftLast(setup.Info, old.Listed.Name).Count == 0 ? Array.Empty<string>() : [FilesTexts.NoWayBackTo(name)],
            .. differs.OnlyInOld.Count == 0 ? Array.Empty<string>() : [FilesTexts.OnlyInOld(name, differs.OnlyInOld)],
            .. differs.Other.Count == 0 ? Array.Empty<string>() : [FilesTexts.OtherInNew(now, differs.Other)],
            .. !cards.HasOpls || left.Copied ? Array.Empty<string>() : [FilesTexts.SavesOnlyInOld(name)],
            .. menus.Changes.Select(change => FilesTexts.NoLongerLooks(change.Menu, name) + "."),
            .. menus.Stays.Select(stays => stays.File).OfType<string>().Select(file => FilesTexts.FileStopsStarting(SetupSaver.Named(file), name)),
            .. StopWorking(setup, menus, old.Listed),
            .. exits ? [FilesTexts.ExitStartsFrom(name)] : Array.Empty<string>(),
            .. OnlyFromOneMenu(setup, start, menus, old.Listed.Name),
        ];
        return new OldOplWords(
            FilesTexts.AskRemoveOldOpl(name), FilesTexts.RemoveOldOplBody(name, now), [.. lines],
            FilesTexts.OnlyTheseCards(name));
    }

    // The items and buttons that name the partition whatever becomes of the menus, as the new one doesn't have their program or Loadout can't change
    // the menu; and what else a launcher starts from there.
    private static List<string> StopWorking(SetupSnapshot setup, OplMenuPlan menus, BayPartition partition)
    {
        var place = Place.OfPartition(partition)!;
        var named = MenuTargets.StartsFrom(setup, partition.Name).SelectMany(start => start.Values).Select(value => MenuTargets.HardDiskPath(MenuTargets.WithoutRunKelf(value))).OfType<string>().ToList();
        List<string> all =
        [
            .. MenuTargets.StartsFrom(setup.With(Files(menus)), partition.Name).Select(start => FilesTexts.StopsWorking(start.Launcher + "'s " + BayWire.NameText(start.Item), place.InWords, start.Only)),
            .. setup.Info.LaunchPaths.Where(path => MenuTargets.IsAtOrUnder(path, place.Root, anyCase: true) && !named.Exists(value => MenuTargets.IsAtOrUnder(value, path, anyCase: true)))
                .Distinct(StringComparer.OrdinalIgnoreCase).Select(path => FilesTexts.LauncherStarts(Place.Named(path) ?? path, place.InWords)),
        ];
        return Short(all);
    }

    // X19: where only one of the PS2's menus was seen to reach the new partition, the items that would go with this one in another.
    private static List<string> OnlyFromOneMenu(SetupSnapshot setup, OplStartSeen? start, OplMenuPlan menus, string partition)
    {
        var later = setup.With(Files(menus));
        if (start is null || OplStarts.VerdictWith(later, start) != OplStart.CantTell || !IsNamed(setup, partition))
        {
            return [];
        }

        var before = MenuTargets.StartsFrom(setup, partition);
        var items = MenuTargets.StartsFrom(later, setup.Info.OplPartition)
            .Where(item => before.Any(each => each.Launcher == item.Launcher && each.Item == item.Item)).Select(item => item.Launcher + "'s " + BayWire.NameText(item.Item)).ToList();
        return items.Count == 0 ? [] : [FilesTexts.OneOfSeveralMenus, .. Short(items)];
    }

    private static List<string> Short(List<string> lines) => lines.Count <= ItemsNamed ? lines : [.. lines.Take(ItemsNamed), FilesTexts.AndMore(lines.Count - ItemsNamed)];
}
