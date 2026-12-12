using Loadout.Apps;
using Loadout.Bay;
using static Loadout.Apps.LauncherNames;

namespace Loadout.Setup;

/// <summary>
/// The ways Loadout Bay can be started on a PS2 (the spec's "Loadout Bay stays reachable"), read twice, for the PS2 as
/// read and for the PS2 as it would be after a change, so that PS2 Setup refuses a change that could take away the last
/// one (<see cref="Refuses"/>): <see cref="Sure"/>, whether Loadout Bay can be started for certain, every doubt read as no
/// way; and the ways that may be real, every doubt read as a way (<see cref="Of"/>, <see cref="Any"/>).
/// </summary>
/// <remarks>
/// <para>
/// A way is (a) Loadout Bay's own item or button: in a file a launcher reads (<see cref="StartupMenus.Of"/>), a menu item,
/// a PS2BBL button, a FreeMcBoot, Free HDBoot or FunTuna button (<c>LK_</c>, <see cref="MenuFile.Buttons"/>) or an OSDMenu
/// MBR button (<c>boot_…</c>) with a path that names a copy of Loadout Bay: its file in OPL's <c>APPS/Loadout-Bay</c> on
/// the hard disk (<see cref="LauncherConfigs.BayEntryPath"/>), or the file the running Loadout Bay started from
/// (<see cref="BayConsoleInfo.BayPath"/>). Or (b) OPL's Apps tab: such a path that starts an OPL (by its ELF's name, or an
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
/// memory card or the USB stick, only with another path on the hard disk in that file, the proof
/// <see cref="LauncherConfigs.AddBayEntry"/> asks for that it starts programs from there; written in that launcher's own
/// forms (FreeMcBoot's, Free HDBoot's and PS2BBL's <c>mass:</c>, <c>mc0:</c>, <c>mc1:</c>, <c>mc?:</c> and
/// <c>hdd0:&lt;partition&gt;:pfs:</c>, PS2BBL Extended's <c>usb:</c> too, FunTuna's without the hard disk, OSDMenu's
/// <c>mass</c> or <c>usb</c> with <c>0</c>,
/// <c>?</c> or nothing, the cards and both hard disk forms) and in the name's own case where the device tells cases apart
/// (the memory cards and the hard disk, as <see cref="SetupReader"/> takes it); <c>mc?:</c> as memory card 1, which the
/// launchers try first; an OPL only one Loadout knows (an <c>OPNPS2LD*</c> name, or an app known as OPL) where it sees it
/// in OPL's <c>APPS</c>, with a settings file Loadout read and Loadout Bay's file in OPL's Apps in its own case; a copy of
/// Loadout Bay on the USB stick only while the stick is in. On a PS2 with PS2BBL, FreeMcBoot and OSDMenu (G5's chained
/// launchers) count only where every file PS2BBL may read surely starts their program, which Loadout sees only in OPL's
/// <c>APPS</c>. Nothing is sure when Loadout can't see the start-up (no launcher's file it knows, or
/// <see cref="BayConsoleInfo.ConfigUnparsed"/>).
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
    /// real unless a sure way is left.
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
    /// it missing in both readings, the sure and the may-be (<see cref="MenuTargets.OnErasedCard"/>), where an <c>mc?:</c>
    /// path stays unknown for an item's next path but takes the program a way runs through, an OPL or a launcher that shows
    /// its menu, with either card (<see cref="MenuTargets.MayBeOnErasedCard"/>). <see cref="BayErase.Gone"/> labels the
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

        var cantSee = CantSee(now);
        var later = Erased(now, slot);
        var left = Maybe(later, cantSee).ToLookup(found => found.Way);
        var gone = Maybe(now, cantSee)
            .Where(found => !left.Contains(found.Way) || (found.Sure && !left[found.Way].Any(each => each.Sure)))
            .OrderBy(found => found.Way.Kind)
            .ToList();
        return new BayErase(RefusesLater(now, later, cantSee), [.. gone.Select(found => found.Sure ? found.Label : found.Label + NotSure).Distinct(StringComparer.Ordinal)])
        {
            OplOnCard = gone.Exists(found => found.Way is { Kind: WayKind.OplApps, Target: { } opl } && MenuTargets.MayBeOnErasedCard(opl, later)),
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
    /// OPL's <c>APPS</c>, in any of the launchers' forms (as <see cref="MayMatter"/> reads it).
    /// </summary>
    internal static bool NamesBay(SetupSnapshot snapshot, string value)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(value);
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
        return Maybe(now, cantSee).Exists(found => !kept.Contains(found.Way));
    }

    // The PS2 with the memory card in slot empty (Erasing).
    private static SetupSnapshot Erased(SetupSnapshot now, int slot)
    {
        var device = slot == 0 ? "mc0:" : "mc1:";
        bool On(string path) => path.StartsWith(device, StringComparison.OrdinalIgnoreCase);
        var info = now.Info with
        {
            Launchers = [.. now.Info.Launchers.Where(launcher => !On(launcher.ConfigPath))],
            LaunchPaths = [.. now.Info.LaunchPaths.Where(path => !On(path))],
            LaunchBy = [.. now.Info.LaunchBy.Where(pair => !On(pair.ConfigPath) && !On(pair.TargetPath))],
            Markers = [.. now.Info.Markers.Where(marker => !On(marker))],
            BayPath = now.Info.BayPath is { } bay && On(bay) ? null : now.Info.BayPath,
        };
        var later = now.With(now.Files.Keys.Where(On).ToDictionary(path => path, _ => (byte[]?)null, StringComparer.OrdinalIgnoreCase));
        return later with
        {
            Info = info,
            Card1HasOplFolder = later.Card1HasOplFolder && slot != 0,
            Card2HasOplFolder = later.Card2HasOplFolder && slot != 1,
            Listings = now.Listings.Where(pair => !On(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase),
            ErasedCard = slot,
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

    // Some launcher whose every file it may read in this situation surely starts Loadout Bay.
    private static bool SureIn(Context context) =>
        context.Menus
            .Where(menu => !menu.UsedWhenStickIsOut)
            .GroupBy(menu => menu.Launcher, StringComparer.Ordinal)
            .Any(launcher => launcher.All(menu => SureMenu(context, menu)
                && menu.Paths.All(path => InFile(context, menu, path, sure: true).Any(found => found.Sure))));

    // A menu whose files the launcher surely reads as they are, and surely gets to.
    private static bool SureMenu(Context context, StartupMenu menu) =>
        !context.CantSee && menu.CountsAsWay && (!context.HasPs2bbl || !Chained.Contains(menu.Launcher) || ChainSure(context, menu.Launcher));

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
        var hardDisk = OnHardDisk(path) || (menu.Launcher is FreeHdBoot or HosdMenu) ? null : HardDiskPaths(content);
        foreach (var (key, paths, label, isItem) in Groups(menu, file, buttons))
        {
            var reach = sure && (!isItem || shown);
            foreach (var value in paths)
            {
                // FunTuna can't open a file on the hard disk, and tries the next.
                if (menu.Launcher == FunTuna && OnHardDisk(value))
                {
                    continue;
                }

                var started = reach && StartsFromHardDisk(hardDisk, value);
                if (MaybeBay(context, value))
                {
                    yield return new Found(new Way(WayKind.Bay, path, value, key, null), label, menu.Launcher, started && SureBay(context, value, forms));
                }

                if (MaybeOpl(context, value) is { } via)
                {
                    yield return new Found(new Way(WayKind.OplApps, path, value, key, via), OplsApps, menu.Launcher, started && SureOpl(context, value, forms, via));
                }

                reach &= MenuTargets.IsThere(value, context.Snapshot) == false;
            }
        }
    }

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

    // A path the launcher surely can start: off the hard disk, from a launcher on it (hardDisk null), or with another path
    // on the hard disk in the same file.
    private static bool StartsFromHardDisk(List<string>? hardDisk, string value) =>
        hardDisk is null || !OnHardDisk(value) || hardDisk.Exists(other => !string.Equals(other, value, StringComparison.Ordinal));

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
                        .Where(value => MenuTargets.ChainedLauncher(value) == launcher && !MenuTargets.MayBeOnErasedCard(value, context.Snapshot))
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
            && file.Entries.Any(entry => Reaches(context, entry.Paths, value =>
                MenuTargets.ChainedLauncher(value) == launcher
                && SurePath(value, file.Extended ? Ps2bblExtendedForms : Ps2bblForms) is { } program
                && program.StartsWith("hdd0:", StringComparison.Ordinal)
                && SeenExactly(context, program)
                && StartsFromHardDisk(OnHardDisk(path) ? null : HardDiskPaths(content), value)))));

    // Whether a launcher trying these paths in turn surely gets to one that test holds for: those before it seen missing.
    private static bool Reaches(Context context, IReadOnlyList<string> paths, Func<string, bool> test)
    {
        foreach (var value in paths)
        {
            if (test(value))
            {
                return true;
            }

            if (MenuTargets.IsThere(value, context.Snapshot) != false)
            {
                return false;
            }
        }

        return false;
    }

    // A menu launcher's own forms of a path (PS2BBL's follow its file).
    private static Forms FormsOf(string launcher) => launcher switch
    {
        FunTuna => FunTunaForms,
        OsdMenu or HosdMenu => OsdMenuForms,
        _ => FreeMcBootForms,
    };

    private static bool MaybeBay(Context context, string value) => Files(value).Any(context.MaybeBay.Contains);

    private static bool SureBay(Context context, string value, Forms forms) =>
        SurePath(value, forms) is { } file
        && (OnStick(file)
            ? context.StickIn && context.SureBay.Any(bay => OnStick(bay) && Same(bay, file))
            : context.SureBay.Contains(file, StringComparer.Ordinal));

    // The file OPL reads for an OPL a path may start (MaybeIsOpl; not Loadout Bay's own file, nor one Loadout sees
    // missing, nor one that may be on a card held as erased), with its Apps tab perhaps on; null for none.
    private static string? MaybeOpl(Context context, string value)
    {
        var snapshot = context.Snapshot;
        if (!context.InApps || value.StartsWith('$') || MaybeBay(context, value) || MenuTargets.IsThere(value, snapshot) == false
            || MenuTargets.MayBeOnErasedCard(value, snapshot) || !MaybeIsOpl(snapshot, value))
        {
            return null;
        }

        return OplFiles.ReadBy(snapshot, value) is { } via && MaybeOn(snapshot, via) ? via : null;
    }

    // An OPL by OplFiles.IsOpl (an OPNPS2LD* name, or an app in OPL's APPS Loadout knows as OPL), or, as it may be one,
    // any ELF whose name or folder holds "OPL" in any case (UMCS's APP_OPL/OPL.ELF, uOPL's UOPL.ELF, OPL-093.ELF, an OPL
    // in a renamed folder of OPL's APPS) that KnownApps doesn't name as another app (wLaunchELF, NHDDL); never by the
    // hard disk's partition (+OPL). The Start-up menu tab takes it too, for an item that starts OPL.
    internal static bool MaybeIsOpl(SetupSnapshot snapshot, string value)
    {
        var path = MenuTargets.HardDiskPath(value) ?? value;
        if (OplFiles.IsOpl(snapshot, path))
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

    // A file in OPL's APPS on the hard disk, as Loadout Bay listed it, in its case.
    private static bool SeenExactly(Context context, string file) =>
        context.Snapshot.Apps.Any(app => app.Files.Any(each => string.Equals(each.Path, file, StringComparison.Ordinal)));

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

    private static bool Same(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    // A launcher's own forms of a path: the devices it names files on, and the hard disk as hdd0:<partition>:pfs:/… and as
    // OSDMenu's hdd0:<partition>/….
    private sealed record Forms(string[] Devices, bool Pfs, bool Slash);

    // A way, known by what it starts, the file it is in, the path it names, its button (null for a menu item), and for OPL's
    // Apps tab the settings file OPL reads (for a chain, the launcher it starts).
    private sealed record Way(WayKind Kind, string? File, string? Target, string? Key, string? Via);

    // A way that may be real: its label, the launcher whose file has it, and whether that file surely has it.
    private sealed record Found(Way Way, string Label, string Launcher, bool Sure);

    // One reading of a PS2: the snapshot, whether the USB stick is in, whether Loadout can see the start-up, whether the
    // PS2 has PS2BBL, its menus and PS2BBL's files read first, Loadout Bay's copies (those that may be real, in any case;
    // those that surely are, in their case), and whether Loadout Bay is in OPL's Apps, in any case and in its own.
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
            if (entry is not null && (elf is not null || bayApps.Count == 0))
            {
                maybe.Add(entry);
            }

            if (elf is not null)
            {
                sure.Add(elf.Path);
            }

            return new Context(
                snapshot,
                stickIn,
                cantSee,
                ps2bbl ?? menus.Any(menu => menu.IsButtons),
                menus,
                [.. menus.Where(menu => menu.IsButtons && !menu.UsedWhenStickIsOut)],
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
}
