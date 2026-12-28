using Loadout.Apps;
using Loadout.Bay;
using static Loadout.Apps.LauncherNames;

namespace Loadout.Setup;

/// <summary>
/// The ways Loadout Bay can be started on a PS2, read twice, for the PS2 as
/// read and for the PS2 as it would be after a change, so that PS2 Setup refuses a change that could take away the last
/// one (<see cref="Refuses"/>): <see cref="Sure"/>, whether Loadout Bay can be started for certain, every doubt read as no
/// way; and the ways that may be real, every doubt read as a way (<see cref="Of"/>, <see cref="Any"/>).
/// </summary>
/// <remarks>
/// <para>
/// A way is (a) Loadout Bay's own item or button: in a file a launcher reads (<see cref="StartupMenus.Of"/>), a menu item,
/// a PS2BBL button, a FreeMcBoot, Free HDBoot or FunTuna button (<c>LK_</c>, <see cref="MenuFile.Buttons"/>) or an OSDMenu
/// MBR button (<c>boot_…</c>) with a path that names a copy of Loadout Bay: its file in OPL's <c>APPS/Loadout-Bay</c> on
/// the hard disk (<see cref="LauncherConfigs.BayEntryPath"/>), the file the running Loadout Bay started from
/// (<see cref="BayConsoleInfo.BayPath"/>), one in a partition OPL left that was looked at for a version of a menu to be put back
/// (<see cref="SetupSnapshot.Found"/>), or, only as a way that may be real, any other <c>loadout-bay.elf</c>, on any device
/// or partition, that Loadout doesn't see missing. Or (b) OPL's Apps tab: such a path that starts an OPL (by its ELF's name, or an
/// app in OPL's <c>APPS</c> Loadout knows as OPL), while the <c>conf_opl.cfg</c> that this OPL reads, by OPL's order from
/// the device it is started from, has Applications Start Mode and HDD (APA) Start Mode not Off (HDD always Auto for a file
/// on the hard disk), and Loadout Bay is in OPL's Apps (<see cref="BayIsInOplsApps"/>). With no settings file OPL's
/// defaults are Off. A way is known by what it starts, the file it is in (for OPL's Apps tab, also the file OPL reads), the
/// path it names and its button, never an item's number or name, which a move or a rename changes. An OSDMenu separator,
/// a FunTuna path on the hard disk (FunTuna has no driver for it) and one behind <c>$RUNKELF:</c>, which runs a KELF, start
/// nothing.
/// </para>
/// <para>
/// Sure: in every situation the PS2 may start in (with the USB stick in, when it is, and with it out, the stick's files
/// then gone), some launcher surely starts Loadout Bay whichever of the files it may read there it reads; each situation
/// has its own way. A file surely has a way when the launcher reads it (<see cref="StartupMenu.CountsAsWay"/>: not switched
/// off, with its version line, not a file Loadout Bay couldn't read), Loadout reads every line of it (strict), and an item
/// or button starts it at its first path, or at a later one behind paths Loadout sees missing in OPL's <c>APPS</c>
/// (<see cref="MenuTargets.IsThere"/>, never the folders the read listed, which STARTS's " · missing" alone takes); a
/// FreeMcBoot, Free HDBoot or FunTuna menu's items only while the menu is surely shown (FreeMcBoot 1.8's launcher2.c: its
/// <c>LK_Auto</c> entry Loadout surely reaches is <c>OSDSYS</c>, or none starts and <c>Debug_Screen</c> is off); a path on
/// the hard disk, from a launcher that doesn't start from there (all but Free HDBoot and HOSDMenu) and whose file is on a
/// memory card or the USB stick, only with a path to another file on the hard disk in that file, the proof
/// <see cref="LauncherConfigs.AddBayEntry"/> asks for that it starts programs from there (the same file in two partitions, as
/// a change of OPL's partition leaves an item, is one), or where that launcher was seen to start Loadout Bay from that very
/// partition (<see cref="SetupSnapshot.ProvenLaunchers"/>); where OPL left a partition, a path in one that ends past 128 GiB,
/// from any launcher, only with that very proof, as an old hard disk driver may pass it by, but the same file's path right
/// after it, within 128 GiB, is then sure, as either copy starts; written in that launcher's own
/// forms (FreeMcBoot's, Free HDBoot's and PS2BBL's <c>mass:</c>, <c>mc0:</c>, <c>mc1:</c>, <c>mc?:</c> and
/// <c>hdd0:&lt;partition&gt;:pfs:</c>, PS2BBL Extended's <c>usb:</c> too, FunTuna's without the hard disk, OSDMenu's
/// <c>mass</c> or <c>usb</c> with <c>0</c>,
/// <c>?</c> or nothing, the cards and both hard disk forms) and in the name's own case where the device tells cases apart
/// (the memory cards and the hard disk, as <see cref="SetupReader"/> takes it); <c>mc?:</c> as memory card 1, which the
/// launchers try first; an OPL only one Loadout knows (an <c>OPNPS2LD*</c> name, or an app known as OPL) where it sees it
/// in OPL's <c>APPS</c>, with a settings file Loadout read and Loadout Bay's file in OPL's Apps in its own case; a copy of
/// Loadout Bay on the USB stick only while the stick is in. On a PS2 with PS2BBL, FreeMcBoot and OSDMenu (G5's chained
/// launchers) count only where every file PS2BBL may read surely starts their program, which Loadout sees only in OPL's
/// <c>APPS</c>, or where that launcher was seen to start Loadout Bay past 128 GiB, with the person's word that a start-up menu did
/// it: it was reached then, and is while the entries that start it are as they were, each at the first path it tries or behind ones
/// seen missing, and name nothing in a partition OPL left (<see cref="ProvenLauncher.Chain"/>). Nothing is sure when Loadout can't
/// see the start-up (no launcher's file it knows, or
/// <see cref="BayConsoleInfo.ConfigUnparsed"/>). Where one of several launchers was seen to start it from a partition past 128 GiB
/// and which isn't known (<see cref="ProvenLauncher.OneOf"/>), it is sure while each of them would be if it alone were the one, and one
/// that was on both memory cards still is.
/// </para>
/// <para>
/// Maybe: every way that may be real: any file a launcher may read, any of an item's paths, the forms of every launcher
/// in any case, an OPL Loadout doesn't see missing, an ELF whose name or folder holds "OPL" as an OPL too, a settings file
/// Loadout Bay couldn't read or Loadout can't read as on, Loadout Bay's file on the hard disk unless Loadout sees its folder
/// without it, the chain presumed (and PS2BBL's entries that start a chained launcher are ways too), a switched-off menu's
/// buttons (FreeMcBoot may read them whatever that setting says), a file without the version line, OSDMenu MBR's buttons;
/// with a launcher's file CONSOLE_INFO names that Loadout Bay couldn't read or the read didn't find (its memory card or
/// the USB stick out), or when Loadout can't see the start-up, OPL's Apps tab by OPL's settings alone, through each file
/// OPL may read. Whether Loadout can see the start-up is decided on the PS2 as it is, for the PS2 after the change too.
/// </para>
/// </remarks>
public static class BayWays
{
    /// <summary>The label of OPL's Apps tab as a way to start Loadout Bay (<see cref="Of"/>).</summary>
    internal const string OplsApps = "OPL's Apps tab";

    /// <summary>What <see cref="Of"/> puts after the label of a way that may be real but isn't sure.</summary>
    internal const string NotSure = " · not sure";

    // The launchers that start from the hard disk, wherever their file is.
    private const string FreeHdBoot = "Free HDBoot";

    private const string HosdMenu = "HOSDMenu";

    // OSDMenu MBR (OSDMBR.CNF), which no StartupMenu shows.
    private const string OsdMenuMbr = "OSDMenu MBR";

    // The launchers a PS2BBL entry may start and that show their own menu (G5).
    private static readonly string[] Chained = [FreeMcBoot, OsdMenu];

    // Every form of the USB stick a launcher's path may take, which the ways that may be real count in any case (Loadout
    // Bay's guard, guard.c usb_rest, takes these, and the stick for any other letter but 1 to 9 too).
    private static readonly string[] StickDevices = ["mass:", "mass0:", "mass?:", "usb:", "usb0:", "usb?:"];

    private static readonly Forms FreeMcBootForms = new(["mass:", "mc0:", "mc1:", "mc?:"], Pfs: true, Slash: false);

    private static readonly Forms FunTunaForms = new(["mass:", "mc0:", "mc1:", "mc?:"], Pfs: false, Slash: false);

    private static readonly Forms OsdMenuForms = new(["mass:", "mass0:", "mass?:", "usb:", "usb0:", "usb?:", "mc0:", "mc1:", "mc?:"], Pfs: true, Slash: true);

    private static readonly Forms Ps2bblForms = new(["mass:", "mc0:", "mc1:", "mc?:"], Pfs: true, Slash: false);

    private static readonly Forms Ps2bblExtendedForms = new(["mass:", "usb:", "mc0:", "mc1:", "mc?:"], Pfs: true, Slash: false);

    // The order Of lists the ways in.
    private enum WayKind
    {
        Bay,
        Chain,
        OplApps,
    }

    /// <summary>
    /// The ways that may be real on the PS2 <paramref name="snapshot"/> holds (see the remarks), one plain label each, for
    /// the tests and the log: "Free HDBoot's menu", "Free HDBoot's buttons", "PS2BBL's buttons", "OSDMenu's start-up",
    /// "PS2BBL's button that starts FreeMcBoot", then "OPL's Apps tab", each with " · not sure" when its file doesn't surely
    /// have it; none when there is no way yet.
    /// </summary>
    public static IReadOnlyList<string> Of(SetupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return [.. Maybe(snapshot, CantSee(snapshot))
            .OrderBy(found => found.Way.Kind)
            .Select(found => found.Sure ? found.Label : found.Label + NotSure)
            .Distinct(StringComparer.Ordinal)];
    }

    /// <summary>True when the PS2 <paramref name="snapshot"/> holds has a way that may be real to start Loadout Bay.</summary>
    public static bool Any(SetupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return Maybe(snapshot, CantSee(snapshot)).Count > 0;
    }

    /// <summary>
    /// True when Loadout Bay can be started for certain on the PS2 <paramref name="snapshot"/> holds, in every situation it
    /// may start in (see the remarks).
    /// </summary>
    public static bool Sure(SetupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return Sure(snapshot, CantSee(snapshot));
    }

    /// <summary>
    /// True when a change could take away the last way to start Loadout Bay, or leave it in doubt: with
    /// <paramref name="after"/>'s files (null for a file gone, <see cref="SetupSnapshot.With"/>) Loadout Bay could no longer
    /// be started for certain, and either it can be now, or a way that may be real now would be gone. So with no way yet
    /// nothing is refused, nor a change that keeps a sure way in every situation, nor, where nothing is sure, one that takes
    /// no way away; a change that turns a sure way into one that may be real (a file without its version line, settings
    /// Loadout can't read, Loadout Bay's path behind another) is refused, and so is one that takes away a way that may be
    /// real unless a sure way is left. A later path to the file an item or button names before it is no loss where its launcher surely
    /// reads that one: whatever starts the later starts the earlier (<see cref="OplStarts.Reaches"/>).
    /// </summary>
    public static bool Refuses(SetupSnapshot now, IReadOnlyDictionary<string, byte[]?> after)
    {
        ArgumentNullException.ThrowIfNull(now);
        ArgumentNullException.ThrowIfNull(after);
        return RefusesLater(now, now.With(after), CantSee(now));
    }

    /// <summary>
    /// Whether formatting the memory card in <paramref name="slot"/> (0 for memory card 1, 1 for memory card 2) could take
    /// away the last way to start Loadout Bay, or leave it in doubt, by <see cref="Refuses"/>' rule against the PS2 as it
    /// would be with that card empty: its files read gone (<see cref="SetupSnapshot.With"/>), OPL's <c>OPL</c> folder not on
    /// it, the folders listed on it unlisted, Loadout Bay's own file not running from it, CONSOLE_INFO's launchers' files,
    /// the files they start, the pairs naming either and the markers on it left out, and a file a launcher's path names on
    /// it missing in both readings, the sure and the may-be (<see cref="MenuTargets.IsHeldGone"/>), where an <c>mc?:</c>
    /// path stays unknown for an item's next path but takes the program a way runs through, an OPL or a launcher that shows
    /// its menu, with either card (<see cref="MenuTargets.MayBeHeldGone"/>). <see cref="BayErase.Gone"/> labels the
    /// ways it takes, as <see cref="Of"/> labels them now: those not left, and the sure ones left only as ways that may be
    /// real.
    /// </summary>
    public static BayErase Erasing(SetupSnapshot now, int slot)
    {
        ArgumentNullException.ThrowIfNull(now);
        if (slot is not (0 or 1))
        {
            throw new ArgumentOutOfRangeException(nameof(slot), slot, "A memory card slot is 0 or 1.");
        }

        return Removing(now, [slot == 0 ? "mc0:/" : "mc1:/"]);
    }

    /// <summary>
    /// Whether deleting what is at <paramref name="roots"/> (paths in the PATH commands' form; a file, or a folder, card or
    /// partition with all in it) could take away the last way to start Loadout Bay, or leave it in doubt, by the rule
    /// <see cref="Erasing"/> has for a whole card: the PS2 with every one of them gone. An app in OPL's <c>APPS</c> without its
    /// folder or its <c>title.cfg</c> isn't in OPL's Apps, and a file of one that goes isn't there. Loadout Bay's own app without
    /// its <c>title.cfg</c> is only maybe there, as one the read doesn't list. <paramref name="files"/> are written before it
    /// (<see cref="SetupSnapshot.With"/>), so both changes are judged as one, against the PS2 as it is.
    /// </summary>
    public static BayErase Removing(SetupSnapshot now, IReadOnlyList<string> roots, IReadOnlyDictionary<string, byte[]?>? files = null)
    {
        ArgumentNullException.ThrowIfNull(now);
        ArgumentNullException.ThrowIfNull(roots);
        var cantSee = CantSee(now);
        var later = Without(files is null ? now : now.With(files), roots);
        var left = Maybe(later, cantSee).ToLookup(found => found.Way);
        var gone = Maybe(now, cantSee)
            .Where(found => !left.Contains(found.Way) || (found.Sure && !left[found.Way].Any(each => each.Sure)))
            .OrderBy(found => found.Way.Kind)
            .ToList();
        return new BayErase(RefusesLater(now, later, cantSee), [.. gone.Select(found => found.Sure ? found.Label : found.Label + NotSure).Distinct(StringComparer.Ordinal)])
        {
            OplOnCard = gone.Exists(found => found.Way is { Kind: WayKind.OplApps, Target: { } opl } && MenuTargets.MayBeHeldGone(opl, later)),
            Chained = gone.Find(found => found.Way.Kind == WayKind.Chain)?.Way.Via,
        };
    }

    /// <summary>
    /// The ways to start Loadout Bay left on the PS2 <paramref name="now"/> holds once <paramref name="after"/>'s files
    /// are written, as <see cref="Of"/> labels them ("Free HDBoot's menu", "OPL's Apps tab"), for the words that say which
    /// way remains: those that surely start it, else those that may, each with " · not sure", so none is said as certain
    /// that isn't; none when none is left.
    /// </summary>
    public static IReadOnlyList<string> Remaining(SetupSnapshot now, IReadOnlyDictionary<string, byte[]?> after)
    {
        ArgumentNullException.ThrowIfNull(now);
        ArgumentNullException.ThrowIfNull(after);
        var found = Maybe(now.With(after), CantSee(now));
        var sure = found.Where(each => each.Sure).ToList();
        return [.. (sure.Count > 0 ? sure : found).OrderBy(each => each.Way.Kind).Select(each => each.Sure ? each.Label : each.Label + NotSure).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>
    /// True when a launcher's path <paramref name="value"/> may name a copy of Loadout Bay: the one running, or its file in
    /// OPL's <c>APPS</c>, in any of the launchers' forms, or another <c>loadout-bay.elf</c> Loadout doesn't see missing (as
    /// <see cref="MayMatter"/> reads it).
    /// </summary>
    internal static bool NamesBay(SetupSnapshot snapshot, string value)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(value);
        if (IsBayFile(snapshot, value))
        {
            return true;
        }

        var info = snapshot.Info;
        var bay = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (info.BayPath is { } running)
        {
            bay.Add(running);
        }

        if (LauncherConfigs.BayEntryPath(info) is { } launcherPath && MenuTargets.HardDiskPath(launcherPath) is { } entry)
        {
            bay.Add(entry);
        }

        return Files(value).Any(bay.Contains);
    }

    /// <summary>
    /// The files the menus' items and buttons name that are or would be a copy of Loadout Bay, there or not, in the PATH commands' form: a
    /// change at one of these paths, or of a folder above it, makes the read of this snapshot old for the rule about the last way.
    /// </summary>
    internal static IReadOnlyList<string> NamedCopies(SetupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return [.. StartupMenus.Of(snapshot).Menus.SelectMany(Values)
            .Where(value => LauncherConfigs.FileName(value).Equals(BayUpgrade.HardDiskElfName, StringComparison.OrdinalIgnoreCase) || NamesBay(snapshot, value))
            .SelectMany(Files).Distinct(StringComparer.OrdinalIgnoreCase)];

        IEnumerable<string> Values(StartupMenu menu) => menu.Paths.Select(path => snapshot.File(path).Content).OfType<byte[]>().SelectMany(content =>
        {
            var file = menu.Family is { } family ? MenuFile.Parse(family, content) : null;
            return Groups(menu, file, file is null ? Ps2bblFile.Parse(content) : null).SelectMany(group => group.Paths);
        });
    }

    /// <summary>
    /// True when turning OPL's Applications Start Mode Off in the settings file the OPL tab shows
    /// (<see cref="OplFiles.Choose"/>) would be refused (<see cref="Refuses"/>), as OPL's Apps tab is then the way to start
    /// Loadout Bay that a sure way doesn't back; false when there is no such file, or one the tab can't change.
    /// </summary>
    public static bool OnlyOplApps(SetupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var path = OplFiles.Choose(snapshot, OplBuilds.Of(snapshot)).Path;
        return path is not null
            && snapshot.File(path).Content is { } content
            && OplConfigText.Parse(content) is { } text
            && Refuses(snapshot, new Dictionary<string, byte[]?> { [path] = text.With([KeyValuePair.Create(OplSettings.AppsKey, "0")]) });
    }

    /// <summary>
    /// True when Loadout Bay is in OPL's Apps on the hard disk: its folder in <c>APPS</c> as OPL lists it, with the file its
    /// title.cfg names in it, in any case. The sure reading takes OPL's Apps tab as a way only with that file in its own
    /// case, as the hard disk tells cases apart.
    /// </summary>
    public static bool BayIsInOplsApps(SetupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return snapshot.Apps.Any(app => app.IsLoadoutBay && app.Files.Any(file => Same(file.Path, app.ElfPath)));
    }

    // No launcher's file Loadout knows, or settings Loadout Bay couldn't read.
    private static bool CantSee(SetupSnapshot snapshot) => snapshot.Info.ConfigUnparsed || StartupMenus.Of(snapshot).Menus.Count == 0;

    // Refuses' rule for the PS2 as it would be later, with whether Loadout can see the start-up decided on the PS2 as it is.
    private static bool RefusesLater(SetupSnapshot now, SetupSnapshot later, bool cantSee)
    {
        if (Sure(later, cantSee))
        {
            return false;
        }

        if (Sure(now, cantSee))
        {
            return true;
        }

        var kept = Maybe(later, cantSee).Select(found => found.Way).ToHashSet();
        return Maybe(now, cantSee).Exists(found => !kept.Contains(found.Way) && !found.Repeats);
    }

    /// <summary>
    /// By what PS2BBL starts each of <paramref name="launchers"/>, as text to compare: a line for every entry of the files it may read that
    /// starts one, with the launcher first and which memory cards are in, as its paths may name either. Null where it starts none of them,
    /// or a file of its can't be read whole.
    /// </summary>
    internal static string? ChainOf(SetupSnapshot snapshot, IReadOnlyList<string> launchers)
    {
        var chained = launchers.Intersect(Chained, StringComparer.Ordinal).ToList();
        var entries = chained.Count == 0 ? [] : ChainEntries(StartupMenus.Of(snapshot).Menus.Where(IsPs2bbl), snapshot);
        var lines = chained.SelectMany(launcher => (entries ?? [])
            .Where(each => each.Entry.Paths.Any(value => MenuTargets.ChainedLauncher(value) == launcher))
            .Select(each => string.Join('|', [launcher, snapshot.Card1.ToString(), snapshot.Card2.ToString(), each.File, each.Entry.Key, .. each.Entry.Paths]))).ToList();
        return lines.Count == 0 ? null : string.Join('\n', lines);
    }

    /// <summary>The lines of <see cref="ChainOf"/>'s text that are one launcher's; null for none.</summary>
    internal static string? ChainIn(string? chain, string launcher) =>
        chain?.Split('\n').Where(line => line.StartsWith(launcher + "|", StringComparison.Ordinal)).ToList() is { Count: > 0 } lines ? string.Join('\n', lines) : null;

    /// <summary>Whether a launcher starts from the hard disk itself, or its settings file does, so that it has a driver for it.</summary>
    internal static bool StartsFromDisk(string launcher, string file) => OnHardDisk(file) || (launcher is FreeHdBoot or HosdMenu);

    /// <summary>
    /// Whether a settings file names another file on the hard disk than <paramref name="file"/>, in whichever partition that one is: the
    /// proof that its launcher can start programs from there.
    /// </summary>
    internal static bool NamesAnother(byte[] content, string file) => NamesAnother(HardDiskPaths(content), file);

    private static bool NamesAnother(List<string> hardDisk, string file) =>
        hardDisk.Exists(other => !string.Equals(other, file, StringComparison.Ordinal) && !MenuTargets.SameFile(MenuTargets.WithoutRunKelf(other), file, anyCase: true));

    private static bool IsPs2bbl(StartupMenu menu) => menu.IsButtons && !menu.UsedWhenStickIsOut;

    // The entries of the files PS2BBL may read, each with its file; null where one of them can't be read whole.
    private static List<(string File, ButtonEntry Entry)>? ChainEntries(IEnumerable<StartupMenu> ps2bbl, SetupSnapshot snapshot)
    {
        var entries = new List<(string File, ButtonEntry Entry)>();
        foreach (var (menu, path) in ps2bbl.SelectMany(menu => menu.Paths.Select(path => (menu, path))))
        {
            if (!menu.CountsAsWay || snapshot.File(path).Content is not { } content || Ps2bblFile.Parse(content) is not { Strict: true } file)
            {
                return null;
            }

            entries.AddRange(file.Entries.Select(entry => (path, entry)));
        }

        return entries;
    }

    // The PS2 with what is at the roots gone, and all under them (Removing). Where a launcher's file, or a path it names, only may
    // be one of them (its case is another), it is taken as gone too.
    internal static SetupSnapshot Without(SetupSnapshot now, IReadOnlyList<string> roots)
    {
        bool Goes(string path) => roots.Any(root => MenuTargets.IsAtOrUnder(path, root, anyCase: true));
        var info = now.Info with
        {
            Launchers = [.. now.Info.Launchers.Where(launcher => !Goes(launcher.ConfigPath))],
            LaunchPaths = [.. now.Info.LaunchPaths.Where(path => !Goes(path))],
            LaunchBy = [.. now.Info.LaunchBy.Where(pair => !Goes(pair.ConfigPath) && !Goes(pair.TargetPath))],
            Markers = [.. now.Info.Markers.Where(marker => !Goes(marker))],
            BayPath = now.Info.BayPath is { } bay && Goes(bay) ? null : now.Info.BayPath,
        };
        var later = now.With(now.Files.Keys.Where(Goes).ToDictionary(path => path, _ => (byte[]?)null, StringComparer.OrdinalIgnoreCase));
        return later with
        {
            Info = info,
            Apps = [.. now.Apps.Where(app => !Goes(app.Path) && !Goes(app.Path + "/title.cfg")).Select(app => app with { Files = [.. app.Files.Where(file => !Goes(file.Path))] })],
            Card1HasOplFolder = later.Card1HasOplFolder && !Goes("mc0:/OPL"),
            Card2HasOplFolder = later.Card2HasOplFolder && !Goes("mc1:/OPL"),
            Listings = now.Listings.Where(pair => !Goes(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase),
            Gone = [.. now.Gone, .. roots],
            Found = [.. now.Found.Where(file => !Goes(file))],
        };
    }

    // Sure in each situation: with the USB stick out, and with it in when it is.
    private static bool Sure(SetupSnapshot snapshot, bool cantSee)
    {
        if (cantSee)
        {
            return false;
        }

        var ps2bbl = StartupMenus.Of(snapshot).Menus.Any(menu => menu.IsButtons);
        var stickOut = snapshot.With(snapshot.Files.Keys.Where(OnStick).ToDictionary(path => path, _ => (byte[]?)null)) with { Stick = false };
        return SureIn(Context.Of(stickOut, stickIn: false, cantSee: false, ps2bbl))
            && (!snapshot.Stick || SureIn(Context.Of(snapshot, stickIn: true, cantSee: false, ps2bbl)));
    }

    // Some launcher whose every file it may read in this situation surely starts Loadout Bay; or each of those of which one was
    // seen to, were it the one: its proof is none for another. One seen alone that is on both memory cards now is one of two as well,
    // and one that was then and isn't any more may have been the one on the other card.
    private static bool SureIn(Context context)
    {
        var some = context.Snapshot.ProvenLaunchers.Where(proof => proof.OneOf || OplStarts.OnTwoCards(context.Snapshot, proof.Launcher)).ToList();
        return SureLaunchers(context).Count > 0
            || (some.Count > 0 && some.TrueForAll(one => (!one.Twice || OplStarts.OnTwoCards(context.Snapshot, one.Launcher))
                && SureLaunchers(context with { DidIt = one.Launcher }).Contains(one.Launcher)));
    }

    private static List<string> SureLaunchers(Context context) =>
        [.. context.Menus
            .Where(menu => !menu.UsedWhenStickIsOut)
            .GroupBy(menu => menu.Launcher, StringComparer.Ordinal)
            .Where(launcher => launcher.All(menu => SureMenu(context, menu)
                && menu.Paths.All(path => InFile(context, menu, path, sure: true).Any(found => found.Sure))))
            .Select(launcher => launcher.Key)];

    // A menu whose files the launcher surely reads as they are, and surely gets to.
    private static bool SureMenu(Context context, StartupMenu menu) =>
        !context.CantSee && menu.CountsAsWay
        && (!context.HasPs2bbl || !Chained.Contains(menu.Launcher) || ChainSure(context, menu.Launcher) || ChainSeen(context, menu.Launcher));

    // The ways that may be real, each with whether its file surely has it.
    private static List<Found> Maybe(SetupSnapshot snapshot, bool cantSee)
    {
        var context = Context.Of(snapshot, snapshot.Stick, cantSee, ps2bbl: null);
        var found = new List<Found>();
        foreach (var menu in context.Menus)
        {
            var sure = SureMenu(context, menu);
            foreach (var path in menu.Paths)
            {
                found.AddRange(InFile(context, menu, path, sure));
            }
        }

        found.AddRange(Chains(context, found));
        foreach (var mbr in snapshot.Info.Launchers.Where(launcher => launcher.Kind == LauncherConfigs.OsdmbrKind).DistinctBy(launcher => launcher.ConfigPath, StringComparer.OrdinalIgnoreCase))
        {
            found.AddRange(MbrButtons(context, mbr.ConfigPath));
        }

        // A launcher's file CONSOLE_INFO names that Loadout Bay couldn't read, or that the read didn't find (its memory card
        // or the USB stick out), may start OPL: its Apps tab then counts by its settings alone.
        var unread = snapshot.Info.Launchers.Any(launcher => snapshot.File(launcher.ConfigPath).Content is null);
        if ((cantSee || unread) && context.InApps)
        {
            var reads = new[] { OplFiles.ReadFrom(snapshot, OplPlace.HardDisk), OplFiles.ReadFrom(snapshot, OplPlace.Stick) };
            found.AddRange(reads.OfType<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(via => MaybeOn(snapshot, via))
                .Select(via => new Found(new Way(WayKind.OplApps, null, null, null, via), OplsApps, string.Empty, false)));
        }

        return found;
    }

    // The ways in a launcher's file: each item's or button's paths in turn, the first one surely reached, a later one only
    // behind paths Loadout sees missing. Sure needs the file to count (SureMenu) and Loadout to read every line of it, a
    // FreeMcBoot-family menu's items its menu surely shown, and a path on the hard disk in a file on a memory card or the
    // USB stick another path there as proof that the launcher starts programs from the hard disk.
    private static IEnumerable<Found> InFile(Context context, StartupMenu menu, string path, bool sure)
    {
        if (context.Snapshot.File(path).Content is not { } content)
        {
            yield break;
        }

        var file = menu.Family is { } family ? MenuFile.Parse(family, content) : null;
        var buttons = file is null ? Ps2bblFile.Parse(content) : null;
        sure &= file?.Strict ?? buttons!.Strict;
        var forms = buttons is null ? FormsOf(menu.Launcher) : buttons.Extended ? Ps2bblExtendedForms : Ps2bblForms;
        var shown = file is null || file.Family == MenuFamily.OsdMenu || MenuShown(context, file, content);
        var hardDisk = StartsFromDisk(menu.Launcher, path) ? null : HardDiskPaths(content);
        foreach (var (key, paths, label, isItem) in Groups(menu, file, buttons))
        {
            // Its ways through a file seen there, in a partition the launcher surely reads.
            var first = new List<Way>();
            Found Next(Way way, string name, bool isSure)
            {
                var repeats = first.Exists(each => each.Kind == way.Kind && MenuTargets.SameFile(each.Target!, way.Target!, anyCase: false));
                if (SurePath(way.Target!, forms) is { } there && SeenExactly(context, there) && MenuTargets.PartitionOf(there) is { } partition
                    && OplStarts.Reaches(context.Snapshot, partition, menu.Launcher))
                {
                    first.Add(way);
                }

                return new Found(way, name, menu.Launcher, isSure) { Repeats = repeats };
            }

            // FunTuna can't open a file on the hard disk, and tries the next.
            foreach (var tried in InTurn(context, menu.Launcher, paths.Where(value => menu.Launcher != FunTuna || !OnHardDisk(value))))
            {
                var value = tried.Value;
                var started = sure && (!isItem || shown) && StartsFromHardDisk(context, menu.Launcher, hardDisk, value) && SurePath(value, forms) is not null;
                if (MaybeBay(context, value))
                {
                    yield return Next(new Way(WayKind.Bay, path, value, key, null), label, started && tried.Starts(file => SureBay(context, file, forms)));
                }

                if (MaybeOpl(context, value) is { } via)
                {
                    yield return Next(new Way(WayKind.OplApps, path, value, key, via), OplsApps, started && tried.Starts(file => SureOpl(context, file, forms, via)));
                }
            }
        }
    }

    // The paths a launcher tries in turn, each with whether it surely gets to it: those before it seen missing. One in a partition
    // it may pass by doesn't end the search: the same file right after it, within 128 GiB and not seen missing, is started where that
    // one isn't, and is as sure as that one's file (CopyOf).
    private static IEnumerable<TriedPath> InTurn(Context context, string launcher, IEnumerable<string> paths)
    {
        var reach = true;
        string? passed = null;
        foreach (var value in paths)
        {
            var same = passed is not null && MenuTargets.SameFile(value, passed, anyCase: false);
            yield return new TriedPath(value, reach, same && PlaceOf(context, value) is { PastOld: false } && MenuTargets.ShownThere(value, context.Snapshot) != false && !IsUnseen(context, value) ? passed : null);
            passed = same ? passed : reach && MayPassBy(context, launcher, value) ? value : null;
            reach &= MenuTargets.IsThere(value, context.Snapshot) == false;
        }
    }

    // Whether the file a path names couldn't be looked at right before a change.
    private static bool IsUnseen(Context context, string value) =>
        MenuTargets.HardDiskPath(MenuTargets.WithoutRunKelf(value)) is { } file && context.Snapshot.Unseen.Contains(file, StringComparer.OrdinalIgnoreCase);

    // Where the partition a path is in lies, of those OPL uses or left.
    private static Bay.OplPlace? PlaceOf(Context context, string value) =>
        MenuTargets.PartitionOf(MenuTargets.WithoutRunKelf(value)) is { } partition ? context.Snapshot.Info.OplAt.FirstOrDefault(at => Same(at.Name, partition)) : null;

    // Whether a launcher may pass by a path on the hard disk: only once OPL left a partition, as someone whose only one always lay
    // past 128 GiB knows what starts, in one that ends there, unless the launcher was seen to start Loadout Bay from it.
    private static bool MayPassBy(Context context, string launcher, string value) =>
        context.Snapshot.Info.OplLeft.Count > 0 && PlaceOf(context, value) is { PastOld: true } && !Proven(context, launcher, value);

    private static bool Proven(Context context, string launcher, string value) =>
        MenuTargets.PartitionOf(value) is { } partition
        && IsProven(context, launcher, partition);

    private static bool IsProven(Context context, string launcher, string partition) =>
        OplStarts.IsProven(context.Snapshot, launcher, partition) || (context.DidIt == launcher && OplStarts.IsOneOf(context.Snapshot, launcher, partition));

    // A file's items (a separator's none, a switched-off menu's none) and buttons: each with its button, its paths in the
    // order the launcher tries them, its way's label, and whether it is a menu item.
    private static IEnumerable<(string? Key, IReadOnlyList<string> Paths, string Label, bool IsItem)> Groups(StartupMenu menu, MenuFile? file, Ps2bblFile? buttons)
    {
        if (file is null)
        {
            foreach (var entry in buttons!.Entries)
            {
                yield return (entry.Key, entry.Paths, menu.Title, false);
            }

            yield break;
        }

        if (!file.SwitchedOff)
        {
            foreach (var item in file.Items.Where(item => !item.IsSeparator))
            {
                yield return (null, item.Paths, menu.Title, true);
            }
        }

        foreach (var button in file.Buttons)
        {
            yield return (button.Key, button.Paths, menu.Launcher + "'s buttons", false);
        }
    }

    // FreeMcBoot 1.8 (TnA-Plastic/FreeMcBoot, commit 2e4eef9, launcher2/launcher2.c check_exec_paths lines 2336-2356 and
    // check_path lines 1991-2000): with no button held it tries LK_Auto's E1 to E3 in turn, OSDSYS showing its menu,
    // FASTBOOT starting the disc in the drive, a file when it is there, and when none starts, shows its menu unless
    // Debug_Screen is on (a green screen). Surely shown: LK_Auto's entry Loadout surely reaches is OSDSYS, or every entry
    // is seen missing (none, too) with Debug_Screen off. Taken for Free HDBoot and FunTuna, the same family.
    private static bool MenuShown(Context context, MenuFile file, byte[] content)
    {
        foreach (var value in file.Buttons.FirstOrDefault(button => button.Key == "Auto")?.Paths ?? [])
        {
            if (value == "OSDSYS")
            {
                return true;
            }

            if (MenuTargets.IsThere(value, context.Snapshot) != false)
            {
                return false;
            }
        }

        var lines = LauncherLines.Read(content);
        return lines.Lines.Take(lines.Stop).LastOrDefault(line => line.Key == "Debug_Screen") is not { Key: not null } debug
            || LauncherLines.Atoi(debug.Value) == 0;
    }

    /// <summary>
    /// True when taking a menu item or a PS2BBL button out of its file may change a way to start Loadout Bay, in either
    /// reading, so <see cref="Refuses"/> is worth asking: one of its <paramref name="paths"/> may name a copy of Loadout Bay
    /// (as MaybeBay reads a path, by its file in any of its forms), start a launcher that shows its menu (Chains) or an OPL
    /// (MaybeIsOpl), or a value of any of its lines, its <paramref name="paths"/> or its <paramref name="others"/> (its
    /// name, its arguments), names the hard disk, as HardDiskPaths reads the proof that a launcher on a memory card or the
    /// USB stick starts programs from there. Any other item's lines count in no reading, so taking it out changes nothing
    /// <see cref="Refuses"/> judges. Kept beside the readers it follows, so that they change together.
    /// </summary>
    internal static bool MayMatter(SetupSnapshot snapshot, IReadOnlyList<string> paths, IEnumerable<string> others)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(others);
        if (paths.Concat(others).Any(NamesHardDisk))
        {
            return true;
        }

        // Every copy of Loadout Bay a path may name, on the safe side: the one running, and its file in OPL's APPS.
        return paths.Any(value => NamesBay(snapshot, value) || MenuTargets.ChainedLauncher(value) is not null || MaybeIsOpl(snapshot, value));
    }

    // The values of a file's key = value lines that name the hard disk (LauncherConfigs' proof that a launcher on a memory
    // card or the USB stick can start programs from there).
    private static List<string> HardDiskPaths(byte[] content) =>
        [.. LauncherLines.Read(content).Lines.Where(line => line.Key is not null && NamesHardDisk(line.Value)).Select(line => line.Value)];

    private static bool NamesHardDisk(string value) => value.Contains("hdd0:", StringComparison.OrdinalIgnoreCase);

    // A path the launcher surely can start: off the hard disk, from a launcher on it (hardDisk null), with a path to another
    // file on the hard disk in the same settings (not the same file in another partition, whether or not OPL's record tells
    // of that one), or in the very partition the launcher was seen to start Loadout Bay from; one it may pass by isn't.
    private static bool StartsFromHardDisk(Context context, string launcher, List<string>? hardDisk, string value) =>
        !OnHardDisk(value)
        || (!MayPassBy(context, launcher, value)
            && (hardDisk is null || NamesAnother(hardDisk, value) || Proven(context, launcher, value)));

    // PS2BBL's entries that start a chained launcher with a way that may be real, as ways of their own: taking such an
    // entry away takes that launcher's menu with it.
    private static List<Found> Chains(Context context, List<Found> found) =>
        Chained
            .Where(launcher => found.Exists(each => each.Launcher == launcher))
            .SelectMany(launcher => context.Menus
                .Where(menu => menu.IsButtons)
                .SelectMany(menu => menu.Paths)
                .SelectMany(path => context.Snapshot.File(path).Content is { } content
                    ? Ps2bblFile.Parse(content).Entries.SelectMany(entry => entry.Paths
                        .Where(value => MenuTargets.ChainedLauncher(value) == launcher && !MenuTargets.MayBeHeldGone(value, context.Snapshot))
                        .Select(value => new Found(
                            new Way(WayKind.Chain, path, value, entry.Key, launcher),
                            "PS2BBL's button that starts " + launcher,
                            Ps2bbl,
                            !context.CantSee && ChainSure(context, launcher))))
                    : []))
            .ToList();

    // OSDMenu MBR's buttons (boot_<button>, not their _arg lines), never sure.
    private static IEnumerable<Found> MbrButtons(Context context, string path)
    {
        if (context.Snapshot.File(path).Content is not { } content)
        {
            yield break;
        }

        var lines = LauncherLines.Read(content);
        foreach (var line in lines.Lines.Take(lines.Stop))
        {
            if (line.Key is not { } key || !key.StartsWith("boot_", StringComparison.OrdinalIgnoreCase) || IsArgument(key) || line.Value.Length == 0)
            {
                continue;
            }

            if (MaybeBay(context, line.Value))
            {
                yield return new Found(new Way(WayKind.Bay, path, line.Value, key, null), "OSDMenu's start-up", OsdMenuMbr, false);
            }

            if (MaybeOpl(context, line.Value) is { } via)
            {
                yield return new Found(new Way(WayKind.OplApps, path, line.Value, key, via), OplsApps, OsdMenuMbr, false);
            }
        }
    }

    // OSDMenu MBR's boot_<button>_arg and boot_<button>_arg<n> (guard.c boot_argument).
    private static bool IsArgument(string key)
    {
        var end = key.Length;
        while (end > 0 && char.IsAsciiDigit(key[end - 1]))
        {
            end--;
        }

        return end > "boot_".Length + "_arg".Length && key[..end].EndsWith("_arg", StringComparison.OrdinalIgnoreCase);
    }

    // A FreeMcBoot or OSDMenu that an entry surely starts in every file PS2BBL may read here (none Loadout Bay couldn't
    // read, each one Loadout reads every line of): its program at the path PS2BBL surely reaches, which Loadout sees only in
    // OPL's APPS, from a PS2BBL that surely starts programs from the hard disk.
    private static bool ChainSure(Context context, string launcher) =>
        context.Ps2bbl.Count > 0
        && context.Ps2bbl.All(menu => menu.CountsAsWay && menu.Paths.All(path =>
            context.Snapshot.File(path).Content is { } content
            && Ps2bblFile.Parse(content) is { Strict: true } file
            && file.Entries.Any(entry => InTurn(context, Ps2bbl, entry.Paths).Any(tried =>
                MenuTargets.ChainedLauncher(tried.Value) == launcher
                && StartsFromHardDisk(context, Ps2bbl, OnHardDisk(path) ? null : HardDiskPaths(content), tried.Value)
                && SurePath(tried.Value, file.Extended ? Ps2bblExtendedForms : Ps2bblForms) is not null
                && tried.Starts(value =>
                    SurePath(value, file.Extended ? Ps2bblExtendedForms : Ps2bblForms) is { } program
                    && program.StartsWith("hdd0:", StringComparison.Ordinal)
                    && SeenExactly(context, program))))));

    // Whether a launcher PS2BBL starts was seen to be reached: it started Loadout Bay from the partition OPL uses, by the person's word (a
    // proof without one has no Chain), and PS2BBL starts it by the very entries of then. Which of them did it isn't known, so each still
    // has to get to it, and none by a path that isn't there now or may go: one in a partition OPL left, on a stick that is out, held as gone.
    private static bool ChainSeen(Context context, string launcher)
    {
        var snapshot = context.Snapshot;
        var partition = snapshot.Info.OplPartition;
        bool Stays(string value) =>
            !MenuTargets.MayBeHeldGone(value, snapshot)
            && (context.StickIn || !OnAnyStick(value))
            && !snapshot.Info.OplLeft.Any(left => MenuTargets.PartitionOf(MenuTargets.WithoutRunKelf(value)) is { } named && Same(left.Name, named));
        return IsProven(context, launcher, partition)
            && snapshot.ProvenLaunchers.Any(proof => proof.Launcher == launcher && proof.Partition == partition && proof.Chain is { } chain && chain == ChainOf(snapshot, [launcher]))
            && ChainEntries(context.Ps2bbl, snapshot)?.TrueForAll(each =>
            {
                var starts = InTurn(context, Ps2bbl, each.Entry.Paths).Where(tried => MenuTargets.ChainedLauncher(tried.Value) == launcher).ToList();
                return starts.Count == 0 || (starts[0].Reached && starts.TrueForAll(tried => Stays(tried.Value)));
            }) == true;
    }

    // A menu launcher's own forms of a path (PS2BBL's follow its file).
    private static Forms FormsOf(string launcher) => launcher switch
    {
        FunTuna => FunTunaForms,
        OsdMenu or HosdMenu => OsdMenuForms,
        _ => FreeMcBootForms,
    };

    private static bool MaybeBay(Context context, string value) => Files(value).Any(context.MaybeBay.Contains) || IsBayFile(context.Snapshot, value);

    // A path to a file of Loadout Bay's name on any device or partition, as a copy in a place Loadout doesn't read (a partition
    // of its own, a memory card) starts as well as the one running; not one Loadout sees missing, in OPL's APPS or in
    // the folders the read listed (which this third kind of way alone takes, so an old item of a copy long gone can go), nor one that may be held as
    // gone, nor one behind a command such as $RUNKELF:, which starts nothing here.
    private static bool IsBayFile(SetupSnapshot snapshot, string value) =>
        !value.StartsWith('$')
        && value.Contains(':', StringComparison.Ordinal)
        && LauncherConfigs.FileName(value).Equals(BayUpgrade.HardDiskElfName, StringComparison.OrdinalIgnoreCase)
        && MenuTargets.ShownThere(value, snapshot) != false
        && !MenuTargets.MayBeHeldGone(value, snapshot);

    private static bool SureBay(Context context, string value, Forms forms) =>
        SurePath(value, forms) is { } file
        && (OnStick(file)
            ? context.StickIn && context.SureBay.Any(bay => OnStick(bay) && Same(bay, file))
            : context.SureBay.Contains(file, StringComparer.Ordinal));

    // The file OPL reads for an OPL a path may start (MaybeIsOpl; not Loadout Bay's own file, nor one Loadout sees
    // missing, nor one that may be held as gone), with its Apps tab perhaps on; null for none.
    private static string? MaybeOpl(Context context, string value)
    {
        var snapshot = context.Snapshot;
        if (!context.InApps || value.StartsWith('$') || MaybeBay(context, value) || MenuTargets.IsThere(value, snapshot) == false
            || MenuTargets.MayBeHeldGone(value, snapshot) || !MaybeIsOpl(snapshot, value))
        {
            return null;
        }

        return OplFiles.ReadBy(snapshot, value) is { } via && MaybeOn(snapshot, via) ? via : null;
    }

    // An OPL by OplFiles.IsOpl (an OPNPS2LD* name, or an app in OPL's APPS Loadout knows as OPL), or, as it may be one,
    // any ELF whose name or folder holds "OPL" in any case (UMCS's APP_OPL/OPL.ELF, uOPL's UOPL.ELF, OPL-093.ELF, an OPL
    // in a renamed folder of OPL's APPS) that KnownApps doesn't name as another app (wLaunchELF, NHDDL); never by the
    // hard disk's partition (+OPL). A file in another partition is one where the same file in OPL's is: the copy in a
    // partition OPL left reads the settings and lists the apps of the one it uses. The Start-up menu tab takes it too, for an
    // item that starts OPL.
    internal static bool MaybeIsOpl(SetupSnapshot snapshot, string value)
    {
        var path = MenuTargets.HardDiskPath(value) ?? value;
        if (OplFiles.IsOpl(snapshot, path) || snapshot.Apps.Any(app => MenuTargets.SameFile(app.ElfPath, path, anyCase: true) && OplFiles.IsOpl(snapshot, app.ElfPath)))
        {
            return true;
        }

        var name = LauncherConfigs.FileName(path);
        if (!name.EndsWith(".elf", StringComparison.OrdinalIgnoreCase) || KnownApps.ForElfName(name) is not null)
        {
            return false;
        }

        var parts = path[(path.IndexOf(':', StringComparison.Ordinal) + 1)..].Split('/');
        var folders = !OnHardDisk(path) ? parts[..^1] : parts.Length > 1 ? parts[1..^1] : [];
        return name.Contains("OPL", StringComparison.OrdinalIgnoreCase) || (folders.Length > 0 && folders[^1].Contains("OPL", StringComparison.OrdinalIgnoreCase));
    }

    // An OPL Loadout knows (OplFiles.IsOpl) and sees at the path in OPL's APPS, in the path's own case, whose settings file
    // Loadout read has its Apps tab on, with Loadout Bay's file in OPL's Apps in its own case.
    private static bool SureOpl(Context context, string value, Forms forms, string via) =>
        context.SurelyInApps
        && SurePath(value, forms) is { } file
        && file.StartsWith("hdd0:", StringComparison.Ordinal)
        && SeenExactly(context, file)
        && OplFiles.IsOpl(context.Snapshot, file)
        && context.Snapshot.File(via).Content is { } content
        && OplConfigText.Parse(content) is { } text
        && AppsOn(text, via);

    // A settings file whose Apps tab may be on: one Loadout Bay couldn't read or Loadout can't read counts as on.
    private static bool MaybeOn(SetupSnapshot snapshot, string path) =>
        snapshot.File(path).Content is not { } content || OplConfigText.Parse(content) is not { } text || AppsOn(text, path);

    // Applications Start Mode and HDD (APA) Start Mode not Off, HDD Auto for a file on the hard disk. Default Menu's
    // numbering doesn't matter here.
    private static bool AppsOn(OplConfigText text, string path)
    {
        var values = OplSettings.Read(text, OplNumbering.Mixed);
        return values.Apps != OplStartMode.Off && (OnHardDisk(path) || values.Hdd != OplStartMode.Off);
    }

    // A file in OPL's APPS on the hard disk, as Loadout Bay listed it, in its case, that could be looked at since.
    private static bool SeenExactly(Context context, string file) =>
        !context.Snapshot.Unseen.Contains(file, StringComparer.OrdinalIgnoreCase)
        && context.Snapshot.Apps.Any(app => app.Files.Any(each => string.Equals(each.Path, file, StringComparison.Ordinal)));

    // The files a launcher's path may name, in the PATH commands' form, every launcher's forms in any case: one on the hard
    // disk, a memory card's (both for mc?:), the USB stick's; none for another device, a command, or $RUNKELF:.
    private static IEnumerable<string> Files(string value)
    {
        if (MenuTargets.HardDiskPath(value) is { } disk)
        {
            return [disk];
        }

        if (value.StartsWith("mc?:/", StringComparison.OrdinalIgnoreCase))
        {
            return ["mc0:" + value[4..], "mc1:" + value[4..]];
        }

        if (value.StartsWith("mc0:/", StringComparison.OrdinalIgnoreCase) || value.StartsWith("mc1:/", StringComparison.OrdinalIgnoreCase))
        {
            return [value];
        }

        return StickDevices.FirstOrDefault(device => value.StartsWith(device + "/", StringComparison.OrdinalIgnoreCase)) is { } stick
            ? ["mass0:" + value[stick.Length..]]
            : [];
    }

    // The file a launcher's path surely names, in the PATH commands' form: only in that launcher's own forms, in their case;
    // mc?: as memory card 1, which it tries first. Null for any other.
    private static string? SurePath(string value, Forms forms)
    {
        if (value.StartsWith("hdd0:", StringComparison.Ordinal))
        {
            var end = value.IndexOfAny([':', '/'], 5);
            if (end <= 5)
            {
                return null;
            }

            var pfs = value.AsSpan(end).StartsWith(":pfs:", StringComparison.Ordinal);
            return (pfs && forms.Pfs) || (value[end] == '/' && forms.Slash) ? MenuTargets.HardDiskPath(value) : null;
        }

        var device = forms.Devices.FirstOrDefault(device => value.StartsWith(device + "/", StringComparison.Ordinal));
        return device switch
        {
            null => null,
            "mc?:" => "mc0:" + value[4..],
            _ when device.StartsWith("mc", StringComparison.Ordinal) => value,
            _ => "mass0:" + value[device.Length..],
        };
    }

    private static bool OnHardDisk(string path) => path.StartsWith("hdd", StringComparison.OrdinalIgnoreCase);

    private static bool OnStick(string path) => path.StartsWith("mass", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a launcher's path names a file on a USB stick, in any form and by any number.</summary>
    internal static bool OnAnyStick(string value) =>
        MenuTargets.WithoutRunKelf(value) is var plain && (OnStick(plain) || plain.StartsWith("usb", StringComparison.OrdinalIgnoreCase));

    private static bool Same(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    // A launcher's own forms of a path: the devices it names files on, and the hard disk as hdd0:<partition>:pfs:/… and as
    // OSDMenu's hdd0:<partition>/….
    private sealed record Forms(string[] Devices, bool Pfs, bool Slash);

    // A path a launcher tries: whether it surely gets to it, and the path before it that it may pass by, for the same file in another
    // partition.
    private sealed record TriedPath(string Value, bool Reached, string? CopyOf)
    {
        // Whether it surely starts a file that sure tells of.
        public bool Starts(Func<string, bool> sure) => (Reached && sure(Value)) || (CopyOf is not null && sure(CopyOf));
    }

    // A way, known by what it starts, the file it is in, the path it names, its button (null for a menu item), and for OPL's
    // Apps tab the settings file OPL reads (for a chain, the launcher it starts).
    private sealed record Way(WayKind Kind, string? File, string? Target, string? Key, string? Via);

    // A way that may be real: its label, the launcher whose file has it, and whether that file surely has it.
    private sealed record Found(Way Way, string Label, string Launcher, bool Sure)
    {
        // Whether the same item or button has a way before it through the same file in another partition, which its launcher surely reads:
        // whatever starts this one starts that one, so only that one's end is a loss.
        public bool Repeats { get; init; }
    }

    // One reading of a PS2: the snapshot, whether the USB stick is in, whether Loadout can see the start-up, whether the
    // PS2 has PS2BBL, its menus and PS2BBL's files read first, Loadout Bay's copies (those that may be real, in any case;
    // those that surely are, in their case), and whether Loadout Bay is in OPL's Apps, in any case and in its own; and the
    // launcher that is read as the one that did it, of those of which one was seen to start Loadout Bay.
    private sealed record Context(
        SetupSnapshot Snapshot,
        bool StickIn,
        bool CantSee,
        bool HasPs2bbl,
        IReadOnlyList<StartupMenu> Menus,
        IReadOnlyList<StartupMenu> Ps2bbl,
        HashSet<string> MaybeBay,
        IReadOnlyList<string> SureBay,
        bool InApps,
        bool SurelyInApps)
    {
        public string? DidIt { get; init; }

        // ps2bbl: whether the PS2 as read has PS2BBL, for a situation without some of its files; null to take it from these menus.
        public static Context Of(SetupSnapshot snapshot, bool stickIn, bool cantSee, bool? ps2bbl)
        {
            var menus = StartupMenus.Of(snapshot).Menus;
            var info = snapshot.Info;
            var entry = LauncherConfigs.BayEntryPath(info) is { } launcherPath ? MenuTargets.HardDiskPath(launcherPath) : null;
            var bayApps = snapshot.Apps.Where(app => app.IsLoadoutBay).ToList();
            var elf = entry is null ? null : bayApps.SelectMany(app => app.Files).FirstOrDefault(file => Same(file.Path, entry));
            var maybe = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var sure = new List<string>();
            if (info.BayPath is { } running)
            {
                maybe.Add(running);
                sure.Add(running);
            }

            // Loadout lists Loadout Bay's folder only with its title.cfg: unlisted, its file may be there.
            if (entry is not null && (elf is not null || bayApps.Count == 0) && !MenuTargets.MayBeHeldGone(entry, snapshot))
            {
                maybe.Add(entry);
            }

            if (elf is not null)
            {
                sure.Add(elf.Path);
            }

            sure.AddRange(snapshot.Found.Where(file => !MenuTargets.MayBeHeldGone(file, snapshot)));
            return new Context(
                snapshot,
                stickIn,
                cantSee,
                ps2bbl ?? menus.Any(menu => menu.IsButtons),
                menus,
                [.. menus.Where(IsPs2bbl)],
                maybe,
                sure,
                BayIsInOplsApps(snapshot),
                snapshot.Apps.Any(app => app.IsLoadoutBay && app.Files.Any(file => string.Equals(file.Path, app.ElfPath, StringComparison.Ordinal))));
        }
    }
}

/// <summary>
/// What formatting a memory card would do to the ways to start Loadout Bay (<see cref="BayWays.Erasing"/>): whether
/// <see cref="BayWays.Refuses"/>' rule refuses it, and the labels of the ways it takes, as <see cref="BayWays.Of"/> gives
/// them ("Free HDBoot's menu", "OPL's Apps tab", each with " · not sure" when it isn't sure now).
/// </summary>
public sealed record BayErase(bool Refused, IReadOnlyList<string> Gone)
{
    /// <summary>
    /// True when a way through OPL's Apps tab it takes starts an OPL that is, or may be, on the card (its program, not the
    /// settings OPL reads there).
    /// </summary>
    public bool OplOnCard { get; init; }

    /// <summary>The launcher that a button of PS2BBL's it takes starts, whose menu starts Loadout Bay; null for none.</summary>
    public string? Chained { get; init; }
}
