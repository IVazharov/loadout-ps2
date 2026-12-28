using System.Security.Cryptography;
using System.Text;
using Loadout.Apps;
using Loadout.Bay;

namespace Loadout.Setup;

/// <summary>What is known of a start of Loadout Bay from the partition OPL uses, through the PS2's own start-up menu.</summary>
public enum OplStart
{
    /// <summary>None was seen.</summary>
    NotSeen,

    /// <summary>
    /// It was started from there as a start-up menu does it, past 128 GiB, where that isn't a proof: wLaunchELF's builds of June 2018
    /// to May 2026 start a program the same way, with a hard disk driver of their own. Only the person knows (<see cref="OplStarts.Answered"/>).
    /// </summary>
    Started,

    /// <summary>A start-up menu started it from there.</summary>
    Proven,

    /// <summary>
    /// The copy in a partition OPL left was started again, while every item names the new one first: as by a start-up menu that
    /// passed the new one by, but also as by wLaunchELF, so nothing says for certain that the menu can't.
    /// </summary>
    NotWorking,

    /// <summary>A start-up menu started it from there, but one of the PS2's start-up menus may not be able to.</summary>
    CantTell,
}

/// <summary>
/// What this PC keeps of a PS2's starts, by its key: the partition OPL uses, told from one of the same name made anew by where it
/// lies; the menus as they were when all of them were last read (<paramref name="MenusHash"/>); the first run of Loadout Bay seen
/// with them so (<see cref="BayConsoleInfo.BayStarted"/>, null where none told), which may have begun before they changed; and what is
/// known.
/// </summary>
public sealed record OplStartSeen(string Partition, long FirstSector, string MenusHash, string? FirstRun, OplStart Verdict)
{
    /// <summary>The sector after the partition: one made anew at the same place may reach further than a launcher reads.</summary>
    public long EndSector { get; init; }

    /// <summary>The run judged last. Each is judged once: the menus may have changed since it began.</summary>
    public string? LastRun { get; init; }

    /// <summary>
    /// A run first seen while a start-up file couldn't be read, then all of them, a line each: it is judged again once all of them are
    /// read, but not by menus that changed since, nor without one that isn't there any more.
    /// </summary>
    public string? HalfRead { get; init; }

    /// <summary>
    /// The start from the partition that <see cref="Verdict"/> goes by, null for none: for <see cref="OplStart.Started"/> the one the
    /// person is asked about, afterwards the one their yes was given for. Where the PS2's clock tells no time, with the connection it was
    /// seen on, as nothing else tells it from the next one.
    /// </summary>
    public string? MenuRun { get; init; }

    /// <summary>
    /// The partition OPL left that Loadout Bay was started from again, for <see cref="OplStart.NotWorking"/>, and for an
    /// <see cref="OplStart.Started"/> after it with the same menus: the question then says so first, and a no puts that verdict back.
    /// </summary>
    public string? FromOld { get; init; }

    /// <summary>
    /// The launchers that start's menu may have been, one that may be on each memory card twice. Past 128 GiB one alone did it, and of
    /// more, one did; within it each of them reaches the partition.
    /// </summary>
    public IReadOnlyList<string> Launchers { get; init; } = [];

    /// <summary>
    /// Within 128 GiB, all that may have made such a start, where one that asks for the file isn't known to have a driver for the hard disk
    /// at all: one of them has. One that may be on each memory card is there twice.
    /// </summary>
    public IReadOnlyList<string> SomeOf { get; init; } = [];

    /// <summary>
    /// By what PS2BBL started each of <see cref="Launchers"/> at that start, a line each (<see cref="BayWays.ChainOf"/>); null for none.
    /// </summary>
    public string? Chain { get; init; }

    /// <summary>The proof there was before an <see cref="OplStart.Started"/>, which comes back where the answer is no; null for none.</summary>
    public OplStartSeen? Known { get; init; }

    /// <summary>The read this was judged by last: an answer goes by a later one.</summary>
    public SetupRead? Read { get; init; }
}

/// <summary>A launcher that was seen to start Loadout Bay from a partition of the hard disk, by the partition's name and place.</summary>
public sealed record ProvenLauncher(string Launcher, string Partition, long FirstSector, long EndSector)
{
    /// <summary>True when only one of those marked so did it, and which isn't known.</summary>
    public bool OneOf { get; init; }

    /// <summary>With <see cref="OneOf"/>, true when it was on both memory cards: the one on either did it.</summary>
    public bool Twice { get; init; }

    /// <summary>
    /// By what PS2BBL started it then (<see cref="BayWays.ChainOf"/>), where the person said that a start-up menu did it, so that it was
    /// surely reached; null for a launcher PS2BBL doesn't start, and within 128 GiB, where nobody is asked.
    /// </summary>
    public string? Chain { get; init; }
}

/// <summary>
/// Whether the PS2's own start-up menu can start programs from the partition OPL uses, by the starts of Loadout Bay that were seen:
/// a launcher with an old hard disk driver can't read past the first 128 GiB, and none says so. OPL's old partition may go only once
/// such a start was seen, so every doubt is no proof.
/// </summary>
public static class OplStarts
{
    // OSDMenu's MBR, which StartupMenus shows no menu of.
    private const string OsdMenuMbr = "OSDMenu MBR";

    // On the hard disk itself, so that its settings on two cards are still one launcher's.
    private const string FreeHdBoot = "Free HDBoot";

    private static readonly string[] Cards = ["mc0:", "mc1:"];

    /// <summary>
    /// What is known after a Connect that read <paramref name="setup"/>, with what was known <paramref name="before"/>.
    /// <para>
    /// A start that tells of the partition OPL uses is one in the launchers' own form, of the very file an item or button of a menu
    /// Loadout reads whole asks for before any copy in another partition. Within 128 GiB it is <see cref="OplStart.Proven"/>, as every
    /// launcher with a hard disk driver reads that far; of several, for each that is known to have one (<see cref="OplStartSeen.SomeOf"/>).
    /// Past it wLaunchELF may have done it: <see cref="OplStart.Started"/>, until the person says that the menu did
    /// (<see cref="Answered"/>). Then can't tell: more than one launcher may have done it, or another than the one that did starts
    /// anything from the partition now. Started by OPL, by Loadout or by itself it tells nothing: every OPL goes by
    /// <c>conf_hdd.cfg</c>, wherever it is itself.
    /// </para>
    /// <para>
    /// The person is asked about the start that runs, so any other one ends the question as a no does, whatever that one started and
    /// however little the read tells: a yes given late would be for a start that may have run the old copy.
    /// </para>
    /// <para>
    /// Not working: it was started so from a partition OPL left, while every item for it names the new partition's first, and in another
    /// run than the first one seen with the menus so. Changed menus begin anew. Past 128 GiB a later start from the new partition with
    /// the same menus is asked about too, as wLaunchELF may have made either, and with what was seen before it.
    /// </para>
    /// <para>
    /// Anything else keeps what was known, and a read that doesn't tell which partition OPL uses, where it lies or what the menus
    /// hold changes nothing. Another partition, also one of the same name in another place, begins anew.
    /// </para>
    /// </summary>
    public static OplStartSeen Judge(SetupSnapshot setup, OplStartSeen? before)
    {
        ArgumentNullException.ThrowIfNull(setup);
        var info = setup.Info;

        // A PS2 whose clock begins again at each start may tell the same time twice, and one whose clock stopped tells none.
        var started = info.BayStarted;
        var run = RunOf(info);
        if (before is { Verdict: OplStart.Started } && before.MenuRun != run
            && (started is not null || before.MenuRun?.StartsWith(run + "|", StringComparison.Ordinal) != true))
        {
            before = Unasked(before);
        }

        if (info.OplMove?.Now is OplMoveNow.Unread or OplMoveNow.Unknown || info.OplSetting != OplSetting.Named || info.ConfigUnparsed || info.OplAt.FirstOrDefault(at => at.Name == info.OplPartition) is not { } place)
        {
            return before ?? new OplStartSeen(info.OplPartition, 0, string.Empty, null, OplStart.NotSeen);
        }

        var files = FilesOf(setup);
        var whole = setup.Info.Launchers.All(launcher => NameOf(launcher) == StartupMenus.FunTuna || setup.File(launcher.ConfigPath).Content is not null);
        var menus = HashOf(files);
        var seen = before is not null && IsOf(before, place)
            ? before
            : new OplStartSeen(place.Name, place.FirstSector, menus, null, OplStart.NotSeen) { EndSector = place.EndSector, LastRun = before?.HalfRead?.Split('\n')[0] ?? before?.LastRun };
        var sameMenus = seen.MenusHash == menus;
        var asked = AskedAs(setup, run);
        if (seen.Verdict == OplStart.Started && seen.MenuRun != asked)
        {
            // It may be another start that looks the same: that one is asked about by the same menus, and by others where the same launchers may
            // have made either, reached in the same way. Else the next one from the menu, which looks the same, would never be asked about.
            seen = sameMenus || SameStarters(setup, seen, place) ? seen with { MenuRun = asked } : Unasked(seen);
        }

        if (whole && !sameMenus)
        {
            seen = seen with { Verdict = seen.Verdict == OplStart.NotWorking ? OplStart.NotSeen : seen.Verdict, FromOld = null };
        }

        if (info.Start == BayStart.Launcher && run != seen.LastRun && !ChangedSince(seen, run, files)
            && info.BayPath is { } bay && MenuTargets.PartitionOf(bay) is { } from)
        {
            if (from == place.Name)
            {
                seen = Reached(setup, seen, bay, place, run, asked);
            }
            else if (sameMenus && started is not null && seen.FirstRun is { } first && first != started
                && info.OplLeft.Any(left => left.Name == from) && PassedBy(setup, bay, from, place.Name))
            {
                seen = seen with { Verdict = OplStart.NotWorking, Launchers = [], SomeOf = [], Chain = null, MenuRun = null, FromOld = from };
            }
        }

        seen = whole
            ? seen with { MenusHash = menus, FirstRun = sameMenus ? seen.FirstRun ?? started : started, LastRun = run, HalfRead = null }
            : seen with { HalfRead = SeenHalf(seen, run) ? seen.HalfRead : run + "\n" + string.Join('\n', files.Select(LineOf)) };
        return Settled(setup, seen with { Read = setup.Read }, place);
    }

    /// <summary>
    /// What is known once the person answered <see cref="OplStartQuestion"/>. <paramref name="run"/> is the
    /// <see cref="OplStartSeen.MenuRun"/> the question was opened with, and <paramref name="setup"/> is read once the answer is there.
    /// <para>
    /// Yes: the launcher that alone can have done it is proven, or it can't be told which did. It counts only while the start asked about
    /// still runs, as a person who comes back to the question has often started the PS2 again, from its menu: so by a read made since
    /// <paramref name="seen"/> was judged, of the same time, kind and place, and where the PS2's clock tells no time, on the same connection.
    /// Else nothing changes, and the look at that read (<see cref="Judge"/>) ends the question or asks it again.
    /// </para>
    /// <para>
    /// No, whatever runs now: as if that start hadn't been seen, with what was known before it. An answer about another start than the one
    /// <paramref name="seen"/> waits for, or for a partition that isn't there any more, changes nothing.
    /// </para>
    /// </summary>
    public static OplStartSeen Answered(SetupSnapshot setup, OplStartSeen seen, string run, bool byTheMenu)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(seen);
        ArgumentNullException.ThrowIfNull(run);
        if (seen.Verdict != OplStart.Started || seen.MenuRun != run || setup.Info.OplAt.FirstOrDefault(at => IsOf(seen, at)) is not { } place)
        {
            return seen;
        }

        if (!byTheMenu)
        {
            // Where the clock tells no time, the menu's next start looks like this one, so it is asked about again.
            return Unasked(seen) with { LastRun = run.StartsWith('|') ? null : run };
        }

        return setup.Read is { } now && seen.Read is { } then && now.Number > then.Number && AskedAs(setup, RunOf(setup.Info)) == run
            ? Settled(setup, seen with { Verdict = OplStart.Proven, FromOld = null, Known = null }, place)
            : seen;
    }

    /// <summary>
    /// The proof <paramref name="seen"/> holds, for <see cref="SetupSnapshot.ProvenLaunchers"/>: each launcher that surely starts programs
    /// from the partition, or those of which one does (<see cref="ProvenLauncher.OneOf"/>); none without one.
    /// </summary>
    public static IReadOnlyList<ProvenLauncher> Proven(OplStartSeen? seen)
    {
        if (seen is not { Verdict: OplStart.Proven or OplStart.CantTell })
        {
            return [];
        }

        var place = new Bay.OplPlace(seen.Partition, seen.FirstSector, seen.EndSector);
        IEnumerable<ProvenLauncher> Each(IReadOnlyList<string> launchers, bool oneOf) =>
            launchers.Distinct(StringComparer.Ordinal).Select(launcher => new ProvenLauncher(launcher, place.Name, place.FirstSector, place.EndSector)
            {
                OneOf = oneOf,
                Twice = oneOf && launchers.Count(each => each == launcher) > 1,
                Chain = BayWays.ChainIn(seen.Chain, launcher),
            });
        return [.. Each(seen.Launchers, seen.Launchers.Count > 1 && place.PastOld), .. Each(seen.SomeOf, oneOf: true)];
    }

    /// <summary>
    /// Whether a start-up menu has an item or button whose start would tell (<see cref="Judge"/>): one that names Loadout Bay's file in the
    /// partition OPL uses before any copy of it.
    /// </summary>
    internal static bool CanBeSeen(SetupSnapshot setup) =>
        LauncherConfigs.BayEntryPath(setup.Info) is { } bay && AskingFor(setup, bay, setup.Info.OplPartition).Count > 0;

    /// <summary>Whether only buttons, as PS2BBL has them, start it: no menu comes up then to choose it in.</summary>
    internal static bool ByButton(SetupSnapshot setup)
    {
        var asking = LauncherConfigs.BayEntryPath(setup.Info) is { } bay ? AskingFor(setup, bay, setup.Info.OplPartition) : [];
        var menus = StartupMenus.Of(setup).Menus.Where(menu => asking.Contains(menu.Launcher)).ToList();
        return menus.Count > 0 && menus.TrueForAll(menu => menu.IsButtons);
    }

    /// <summary>
    /// Whether the USB stick is in and may have its copy started before that one: the PS2 runs it, or an item or button that names the one in
    /// the partition OPL uses tries the stick first.
    /// </summary>
    internal static bool StickComesFirst(SetupSnapshot setup)
    {
        if (!setup.Stick || LauncherConfigs.BayEntryPath(setup.Info) is not { } bay)
        {
            return false;
        }

        return (setup.Info.BayPath is { } running && BayWays.OnAnyStick(running))
            || StartupMenus.Of(setup).Menus.SelectMany(menu => menu.Paths.SelectMany(path => Tried(menu, setup.File(path)) ?? []))
                .Any(paths => paths.Any(value => IsIn(value, setup.Info.OplPartition) && MenuTargets.SameFile(value, bay, anyCase: true))
                    && paths.TakeWhile(value => !MenuTargets.SameFile(value, bay, anyCase: true)).Any(BayWays.OnAnyStick));
    }

    /// <summary>
    /// Whether the PS2 may have a launcher twice, in a version of its own on each memory card: its settings are on both. What one was
    /// seen to do is no proof for the other.
    /// </summary>
    internal static bool OnTwoCards(SetupSnapshot setup, string launcher) =>
        launcher != FreeHdBoot
        && Cards.All(card => setup.Info.Launchers.Any(each => NameOf(each) == launcher && each.ConfigPath.StartsWith(card, StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// Whether <paramref name="launcher"/> surely reaches <paramref name="partition"/>, whose place <paramref name="setup"/> tells: one
    /// that ends within 128 GiB, which every launcher does, or one it was itself seen to start Loadout Bay from.
    /// </summary>
    public static bool Reaches(SetupSnapshot setup, string partition, string launcher)
    {
        ArgumentNullException.ThrowIfNull(setup);
        return setup.Info.OplAt.FirstOrDefault(at => at.Name == partition) is { } place && (!place.PastOld || IsProven(setup, launcher, partition));
    }

    /// <summary>
    /// Whether <paramref name="launcher"/> was seen to start Loadout Bay from this very partition, by its name and its place: one
    /// made anew is another.
    /// </summary>
    internal static bool IsProven(SetupSnapshot setup, string launcher, string? partition) =>
        Proof(setup, launcher, partition, oneOf: false) is { } place && (!place.PastOld || !OnTwoCards(setup, launcher));

    /// <summary>
    /// Whether <paramref name="launcher"/> is one of those of which one was seen to start Loadout Bay from this very partition; also one
    /// seen alone that is on both memory cards now, as the one on either did it.
    /// </summary>
    internal static bool IsOneOf(SetupSnapshot setup, string launcher, string? partition) =>
        Proof(setup, launcher, partition, oneOf: true) is not null || (OnTwoCards(setup, launcher) && Proof(setup, launcher, partition, oneOf: false) is not null);

    // Where the partition lies, by a proof that names the launcher.
    private static Bay.OplPlace? Proof(SetupSnapshot setup, string launcher, string? partition, bool oneOf) =>
        setup.ProvenLaunchers
            .Where(proof => proof.OneOf == oneOf && proof.Launcher == launcher && proof.Partition == partition)
            .Select(proof => new Bay.OplPlace(proof.Partition, proof.FirstSector, proof.EndSector))
            .FirstOrDefault(setup.Info.OplAt.Contains);

    private static bool IsOf(OplStartSeen seen, Bay.OplPlace place) => (seen.Partition, seen.FirstSector, seen.EndSector) == (place.Name, place.FirstSector, place.EndSector);

    // How a run of Loadout Bay is told from another.
    private static string RunOf(BayConsoleInfo info) => info.BayStarted + "|" + info.Start + "|" + info.BayPath;

    // The run as the person is asked about it: where it tells no time, with the connection it was read on, which no other run shares.
    private static string AskedAs(SetupSnapshot setup, string run) => setup.Info.BayStarted is null ? run + "|" + setup.Read?.Connection : run;

    // What is known where a start asked about turns out to be another, or none of the menu's.
    private static OplStartSeen Unasked(OplStartSeen seen) => seen.Known is { } known
        ? known with { MenusHash = seen.MenusHash, FirstRun = seen.FirstRun, LastRun = seen.LastRun, HalfRead = seen.HalfRead, Read = seen.Read }
        : seen with { Verdict = seen.FromOld is null ? OplStart.NotSeen : OplStart.NotWorking, Launchers = [], Chain = null, MenuRun = null };

    // Whether the start that is asked about, or one that looks the same, was made by the same launchers by the menus as they are now.
    private static bool SameStarters(SetupSnapshot setup, OplStartSeen seen, Bay.OplPlace place)
    {
        if (setup.Info.BayPath is not { } bay || AskingFor(setup, bay, place.Name).Count == 0)
        {
            return false;
        }

        var may = MayStart(setup, value => IsIn(value, place.Name) && MenuTargets.SameFile(value, bay, anyCase: true));
        return seen.Launchers.SequenceEqual(may, StringComparer.Ordinal) && seen.Chain == BayWays.ChainOf(setup, may);
    }

    // What a start of the file bay in the launchers' form, from the partition OPL uses, tells.
    private static OplStartSeen Reached(SetupSnapshot setup, OplStartSeen seen, string bay, Bay.OplPlace place, string run, string asked)
    {
        var asking = AskingFor(setup, bay, place.Name);
        if (asking.Count == 0)
        {
            return seen;
        }

        var may = MayStart(setup, value => IsIn(value, place.Name) && MenuTargets.SameFile(value, bay, anyCase: true));
        if (!place.PastOld)
        {
            // Every launcher with a driver for the hard disk reads that far. Of several, one that isn't known to have one may not be it.
            var all = may.Distinct(StringComparer.Ordinal).ToList();
            var unknown = all.Count == 1 ? [] : asking.Where(launcher => !HasDriver(setup, launcher, bay)).ToList();
            return seen with
            {
                Verdict = OplStart.Proven,
                Launchers = [.. seen.Launchers.Union(asking.Except(unknown), StringComparer.Ordinal)],
                SomeOf = unknown.Count == 0 ? seen.SomeOf : [.. seen.SomeOf.Concat(all.SelectMany(launcher =>
                    Enumerable.Repeat(launcher, Math.Max(0, may.Count(each => each == launcher) - seen.SomeOf.Count(each => each == launcher)))))],
                MenuRun = asked,
                FromOld = null,
            };
        }

        var chain = BayWays.ChainOf(setup, may);
        if (seen.Verdict is OplStart.Proven or OplStart.CantTell)
        {
            // The same start, with every menu read now; else one that says nothing new.
            if (seen.MenuRun == asked && SeenHalf(seen, run))
            {
                return seen with { Launchers = may, Chain = chain };
            }

            if ((seen.Launchers is [var proven] ? may.Contains(proven) : seen.Launchers.SequenceEqual(may, StringComparer.Ordinal))
                && seen.Chain == BayWays.ChainOf(setup, seen.Launchers))
            {
                return seen;
            }

            seen = seen with { Known = seen };
        }

        return seen with { Verdict = OplStart.Started, Launchers = may, Chain = chain, MenuRun = asked };
    }

    // Whether a launcher is known to have a driver for the hard disk: it is there itself, or its settings name another file there.
    private static bool HasDriver(SetupSnapshot setup, string launcher, string bay) =>
        setup.Info.Launchers.Where(each => NameOf(each) == launcher).Any(each =>
            BayWays.StartsFromDisk(launcher, each.ConfigPath) || (setup.File(each.ConfigPath).Content is { } content && BayWays.NamesAnother(content, bay)));

    // The verdict of a proof by the menus as they are: past 128 GiB it is one launcher's alone, and every other that starts anything
    // from the partition may not reach it.
    private static OplStartSeen Settled(SetupSnapshot setup, OplStartSeen seen, Bay.OplPlace place) =>
        seen.Verdict is not (OplStart.Proven or OplStart.CantTell) ? seen
            : seen with
            {
                Verdict = !place.PastOld || (seen.Launchers is [var one] && MayStart(setup, value => MenuTargets.IsOn(value, place.Name)) is var starting
                    && (starting is [] || (starting is [var only] && only == one)))
                    ? OplStart.Proven
                    : OplStart.CantTell,
            };

    /// <summary>
    /// The verdict of <paramref name="seen"/> once the start-up menus are as <paramref name="setup"/> has them: a proof may not tell of every launcher that
    /// starts something from the partition then (<see cref="OplStart.CantTell"/>). Any other verdict is as it was.
    /// </summary>
    internal static OplStart VerdictWith(SetupSnapshot setup, OplStartSeen seen) =>
        setup.Info.OplAt.FirstOrDefault(at => IsOf(seen, at)) is { } place ? Settled(setup, seen, place).Verdict : seen.Verdict;

    // The launchers whose menu surely shows an item, or has a button, that names the file in the launcher's own form, before any
    // copy of it.
    private static List<string> AskingFor(SetupSnapshot setup, string bay, string partition) =>
        [.. StartupMenus.Of(setup).Menus.Where(menu => menu.CountsAsWay && menu.Launcher != StartupMenus.FunTuna).Where(menu =>
            menu.Paths.SelectMany(path => Tried(menu, setup.File(path)) ?? []).Any(paths =>
                paths.FirstOrDefault(value => MenuTargets.SameFile(value, bay, anyCase: true)) is { } first
                && MenuTargets.SameFile(first, bay, anyCase: false)
                && (first.StartsWith("hdd0:" + partition + ":pfs:", StringComparison.Ordinal)
                    || (menu.Family == MenuFamily.OsdMenu && first.StartsWith("hdd0:" + partition + "/", StringComparison.Ordinal)))))
            .Select(menu => menu.Launcher)
            .Distinct(StringComparer.Ordinal)];

    // Whether every item that names the file asks for the new partition's first, and one of them also for the copy that was started,
    // in the partition OPL left. Not where a start-up file isn't read whole, nor where the new file is seen missing.
    private static bool PassedBy(SetupSnapshot setup, string bay, string left, string partition)
    {
        var menus = StartupMenus.Of(setup).Menus.Where(menu => menu.Launcher != StartupMenus.FunTuna).ToList();
        foreach (var path in setup.Info.Launchers.Where(launcher => NameOf(launcher) != StartupMenus.FunTuna).Select(launcher => launcher.ConfigPath))
        {
            var shown = menus.Exists(menu => menu.Paths.Contains(path, StringComparer.OrdinalIgnoreCase));
            if (setup.File(path).Content is not { } content || (!shown && Names(content, value => IsIn(value, left) && MenuTargets.SameFile(value, bay, anyCase: true))))
            {
                return false;
            }
        }

        var passed = false;
        foreach (var (menu, path) in menus.SelectMany(menu => menu.Paths.Select(path => (menu, path))))
        {
            if (Tried(menu, setup.File(path)) is not { } items)
            {
                return false;
            }

            foreach (var copies in items.Select(paths => paths.Where(value => MenuTargets.SameFile(value, bay, anyCase: true)).ToList()).Where(copies => copies.Count > 0))
            {
                if (MenuTargets.PartitionOf(copies[0]) != partition || MenuTargets.ShownThere(copies[0], setup) == false)
                {
                    return false;
                }

                passed |= copies.Exists(value => IsIn(value, left));
            }
        }

        return passed;
    }

    // The paths of each item a launcher's file shows and of each button, in the order it tries them; null for a file Loadout
    // couldn't read whole.
    private static IReadOnlyList<IReadOnlyList<string>>? Tried(StartupMenu menu, SetupFile file)
    {
        if (file.Content is not { } content)
        {
            return null;
        }

        if (menu.Family is not { } family)
        {
            var buttons = Ps2bblFile.Parse(content);
            return buttons.Strict ? [.. buttons.Entries.Select(entry => entry.Paths)] : null;
        }

        var items = MenuFile.Parse(family, content);
        return items.Strict
            ? [.. items.SwitchedOff ? [] : items.Items.Where(item => !item.IsSeparator).Select(item => item.Paths), .. items.Buttons.Select(button => button.Paths)]
            : null;
    }

    // The launchers that may start such a file: those whose settings name it, whatever else they say, and those whose settings
    // Loadout couldn't read; twice for one that may be on each memory card.
    private static List<string> MayStart(SetupSnapshot setup, Func<string, bool> names) =>
        [.. setup.Info.Launchers
            .Where(launcher => setup.File(launcher.ConfigPath).Content is not { } content || Names(content, names))
            .Select(NameOf)
            .Where(launcher => launcher != StartupMenus.FunTuna)
            .Distinct(StringComparer.Ordinal)
            .SelectMany(launcher => Enumerable.Repeat(launcher, OnTwoCards(setup, launcher) ? 2 : 1))];

    private static bool Names(byte[] content, Func<string, bool> names) => MenuTargets.GuardValues(content).Any(names);

    private static bool IsIn(string value, string partition) => string.Equals(MenuTargets.PartitionOf(value), partition, StringComparison.OrdinalIgnoreCase);

    private static string NameOf(BayLauncher launcher) =>
        launcher.Kind == LauncherConfigs.OsdmbrKind ? OsdMenuMbr : LauncherConfigs.LauncherName(launcher.Kind, launcher.ConfigPath) ?? launcher.ConfigPath;

    // Whether this run was seen before, and so far only while a start-up file couldn't be read.
    private static bool SeenHalf(OplStartSeen seen, string run) => seen.HalfRead?.StartsWith(run + "\n", StringComparison.Ordinal) == true;

    // Whether a start-up file that was read then is another now, or one of them isn't there any more, read then or not: its launcher may
    // have been the one.
    private static bool ChangedSince(OplStartSeen seen, string run, IReadOnlyList<(string Path, string? Hash)> files) =>
        SeenHalf(seen, run) && seen.HalfRead!.Split('\n').Skip(1).Any(line => line.Length > 0 && !files.Any(file => LineOf(file) == line || LineOf((file.Path, null)) == line));

    // The start-up files as they are, by their paths; no hash for one that couldn't be read.
    private static List<(string Path, string? Hash)> FilesOf(SetupSnapshot setup) =>
        [.. setup.Info.Launchers.Select(launcher => launcher.ConfigPath.ToUpperInvariant()).Distinct().Order(StringComparer.Ordinal)
            .Select(path => (path, setup.File(path).Content is { } content ? Convert.ToHexStringLower(SHA256.HashData(content)) : null))];

    private static string LineOf((string Path, string? Hash) file) => file.Path + "|" + file.Hash;

    private static string HashOf(IEnumerable<(string Path, string? Hash)> files) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', files.Select(LineOf)))));
}
