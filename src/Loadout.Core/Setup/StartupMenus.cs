using Loadout.Apps;
using Loadout.Bay;

namespace Loadout.Setup;

/// <summary>
/// A start-up menu the Start-up menu tab shows: a launcher's menu (Free HDBoot, FreeMcBoot, FunTuna, OSDMenu, HOSDMenu)
/// or PS2BBL's buttons (<see cref="IsButtons"/>), read from one file, or from several that Save writes alike when Loadout
/// can't tell which one the launcher reads and they have the same items (<see cref="Paths"/>, in the launcher's order).
/// </summary>
/// <param name="Id">The menu's files, which tell it from the others on the same PS2.</param>
/// <param name="Launcher">The launcher's name: "Free HDBoot", "FreeMcBoot", "FunTuna", "OSDMenu", "HOSDMenu", "PS2BBL".</param>
/// <param name="Title">The heading's name: "Free HDBoot's menu", "HOSDMenu's menu", "PS2BBL's buttons".</param>
/// <param name="Paths">The files, by their path in the PATH commands' form.</param>
/// <param name="IsButtons">True for PS2BBL's buttons, which <see cref="Buttons"/> reads.</param>
/// <param name="Family">The rules <see cref="Menu"/> reads the file by; null for PS2BBL.</param>
/// <param name="Menu">The first file as its menu; null for PS2BBL, and for a file Loadout Bay couldn't read.</param>
/// <param name="Buttons">The first file as PS2BBL's buttons; null for a menu, and for a file Loadout Bay couldn't read.</param>
/// <param name="ComboText">
/// The Menu row's entry: "Free HDBoot's menu, on the hard disk", with " · shown at start-up" or " · used when the USB stick
/// is out" after it.
/// </param>
/// <param name="ShownAtStartup">True for the menu the PS2 shows when it starts, when Loadout can tell.</param>
/// <param name="FileLine">The line under the heading: "FREEHDB.CNF on the hard disk. Only its menu items change here."</param>
/// <param name="ReadOnly">
/// Why nothing in it can be changed (L4 to L7, a file Loadout Bay couldn't read, one without the version line its
/// launcher's own files start with, Loadout Bay's settings it couldn't read), shown in its place under the heading; null
/// when it can be.
/// </param>
/// <param name="ReadOnlyIsWarning">True when <see cref="ReadOnly"/> is a warning (AppWarn); false for PSBBN's menu (L4).</param>
/// <param name="Notes">The muted lines under the heading: the USB stick's, a menu switched off (L15), files with different items (L17).</param>
/// <param name="Tip">The heading's (i) tip for a menu on a memory card, about card emulators' images; empty off a card.</param>
public sealed record StartupMenu(
    string Id,
    string Launcher,
    string Title,
    IReadOnlyList<string> Paths,
    bool IsButtons,
    MenuFamily? Family,
    MenuFile? Menu,
    Ps2bblFile? Buttons,
    string ComboText,
    bool ShownAtStartup,
    string FileLine,
    string? ReadOnly,
    bool ReadOnlyIsWarning,
    IReadOnlyList<string> Notes,
    string Tip)
{
    /// <summary>
    /// True when its items and buttons can start something at all: false for a menu switched off in its launcher's
    /// settings, one without the version line its launcher's own files start with (FreeMcBoot 1.8 skips such a file), and
    /// a file Loadout Bay couldn't read; for several files, each of them counts.
    /// </summary>
    public bool CountsAsWay { get; init; }

    /// <summary>
    /// True for a FreeMcBoot or OSDMenu that a PS2BBL entry starts (G5's chains), whose items count only while a PS2BBL
    /// button that starts it remains.
    /// </summary>
    public bool IsChained { get; init; }

    /// <summary>
    /// True for the menu its launcher reads only while the USB stick is out (the file after the stick's), whose
    /// <see cref="ComboText"/> ends " · used when the USB stick is out"; false for the one it reads first.
    /// </summary>
    public bool UsedWhenStickIsOut { get; init; }

    /// <summary>
    /// True for a menu Loadout leaves as it is (<see cref="ReadOnly"/>) only because a file fails the strict parse (L5) or
    /// lacks the version line its launcher's own files start with, so Restore previous menu… can still bring back an
    /// earlier version, whose strict parse the picker and the save judge; false for one any file of which couldn't be
    /// read, is PSBBN's menu, is on a multi-install card or in a place the guard never changes, while Loadout Bay couldn't
    /// read the launchers' settings, and for a menu Loadout changes.
    /// </summary>
    public bool Restorable { get; init; }
}

/// <summary>
/// The start-up menus of a PS2 (<see cref="StartupMenus.Of"/>), in the order the tab lists them, and when there is none,
/// the tab's card: <see cref="Card"/> its headline (L2 or L3) and <see cref="CardDetail"/> its detail.
/// </summary>
public sealed record StartupMenuSet(IReadOnlyList<StartupMenu> Menus, string? Card, string? CardDetail);

/// <summary>
/// Which start-up menus a PS2 shows, from the launchers' files PS2 Setup's read found: the files each launcher reads, in
/// its own order, named and placed in words, and which of them Loadout leaves as they are, and why.
/// </summary>
/// <remarks>
/// <para>
/// A launcher whose order is known shows the file it reads first, and when that is on the USB stick, the next one too
/// ("used when the USB stick is out"); a file below those is never read and isn't shown. Free HDBoot reads the stick's
/// file, the hard disk's, then memory card 1's and 2's (<see cref="LauncherConfigs.FreeHdbootRank"/>); PS2BBL the
/// hard disk's, the stick's, memory card 2's and 1's (<see cref="LauncherConfigs.Ps2bblRank"/>), 1.2.0's
/// <c>PS2BBL/CONFIG.INI</c> with the same card's <c>SYS-CONF/PS2BBL.INI</c>, and with PS2BBL Extended's keys in any of
/// its files, the stick's after the cards', as Extended reads a device's <c>PS2BBL/CONFIG.INI</c> only when it started
/// from there; FunTuna the stick's, then the card it starts from.
/// </para>
/// <para>
/// Where Loadout can't tell which file a launcher reads (FreeMcBoot's on the stick and the cards, FunTuna's and OSDMenu's
/// two cards, PS2BBL's <c>BOOT/CONFIG.INI</c> and the file after it, 1.2.0's two files on a card), the files with the
/// same items are one menu that Save writes alike; files whose items differ show apart, each with L17's note.
/// </para>
/// <para>
/// FreeMcBoot 1.8 skips its whole file when a key comes before a <c>CNF_version</c> line with a number (TnA-Plastic/FreeMcBoot,
/// commit 2e4eef9, launcher2/launcher2.c loadConfig lines 440-447: "Refuse unidentified CNF"), and FunTuna's launcher is
/// the same. Free HDBoot's and FreeMcBoot 1.9x's loaders are closed source, so whether they do is unknown; their own
/// files start with that line too. On the safe side, such a file of any of them is left as it is, its items count for
/// nothing, and its line says only that it doesn't start with the version line its launcher's own files start with.
/// </para>
/// <para>
/// The menu shown at start-up, when Loadout can tell: with the PS2 starting from its hard disk, the first menu of its only
/// hard disk launcher (Free HDBoot or HOSDMenu; behind OSDMenu MBR's start-up, HOSDMenu's only when that starts it with no
/// button held); with the PS2 starting from elsewhere and no PS2BBL, the first menu of its only memory card launcher;
/// else the first menu of the launcher whose program comes first in PS2BBL's entry for no button. A menu that counts for
/// nothing is never the one.
/// </para>
/// </remarks>
public static class StartupMenus
{
    private const string FreeHdBoot = "Free HDBoot";

    private const string FreeMcBoot = "FreeMcBoot";

    /// <summary>FunTuna's name as a <see cref="StartupMenu.Launcher"/>.</summary>
    internal const string FunTuna = "FunTuna";

    private const string OsdMenu = "OSDMenu";

    private const string HosdMenu = "HOSDMenu";

    private const string Ps2bbl = "PS2BBL";

    private const string StickNote = "The menu is there while this USB stick is in the PS2.";

    private const string DifferentTwo = "These two files have different items, so Loadout changes them one at a time.";

    private const string Different = "These files have different items, so Loadout changes them one at a time.";

    private const string CardTip = "With an SD2PSX or MemCard PRO 2, this is the card image in use now; other images keep their own menus.";

    private const string ShownSuffix = " · shown at start-up";

    private const string StickOutSuffix = " · used when the USB stick is out";

    // The tab's order of the launchers.
    private static readonly string[] Launchers = [FreeHdBoot, HosdMenu, FreeMcBoot, FunTuna, OsdMenu, Ps2bbl];

    /// <summary>The PS2's start-up menus by the files <paramref name="snapshot"/> read (see the remarks), or the tab's card: L3 for PSBBN's start-up alone, else L2.</summary>
    public static StartupMenuSet Of(SetupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var info = snapshot.Info;
        var files = info.Launchers
            .Where(launcher => launcher.Kind != LauncherConfigs.OsdmbrKind)
            .DistinctBy(launcher => launcher.ConfigPath, StringComparer.OrdinalIgnoreCase)
            .Select((launcher, order) => Read(snapshot, launcher, order))
            .OfType<Found>()
            .ToList();
        var extended = files.Any(file => file.Buttons?.Extended == true);
        var built = new List<Built>();
        foreach (var launcher in Launchers)
        {
            var tiers = Tiers(launcher, [.. files.Where(file => file.Launcher == launcher)], extended);
            if (tiers.Count == 0)
            {
                continue;
            }

            built.AddRange(MenusOf(snapshot, tiers[0], first: true, stickOut: false));
            if (tiers.Count > 1 && tiers[0].All(file => OnStick(file.Path)))
            {
                built.AddRange(MenusOf(snapshot, tiers[1], first: false, stickOut: true));
            }
        }

        if (built.Count == 0)
        {
            return info.Launchers.Any(launcher => launcher.Kind == LauncherConfigs.OsdmbrKind)
                ? new StartupMenuSet([], "OSDMenu's start-up, as PSBBN sets it up, has no menu Loadout can change", "Loadout leaves it as it is.")
                : new StartupMenuSet(
                    [],
                    "Loadout doesn't know how this PS2 starts its programs",
                    "So it leaves its start-up as it is. If your PS2 starts from a memory card or a USB stick, put it in and Connect again.");
        }

        var chained = built.Where(each => each.Menu.IsButtons)
            .SelectMany(each => each.Menu.Buttons?.Entries ?? [])
            .SelectMany(entry => entry.Paths)
            .Select(MenuTargets.ChainedLauncher)
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        var shown = Shown(snapshot, built);
        return new StartupMenuSet(
            [.. built.Select(each => each.Menu with
            {
                ShownAtStartup = ReferenceEquals(each, shown),
                ComboText = ReferenceEquals(each, shown) ? each.Menu.ComboText + ShownSuffix : each.Menu.ComboText,
                IsChained = (each.Menu.Launcher is FreeMcBoot or OsdMenu) && chained.Contains(each.Menu.Launcher),
            })],
            null,
            null);
    }

    /// <summary>
    /// True when Loadout Bay's item can be added to <paramref name="menu"/>, a menu of <paramref name="snapshot"/>'s PS2, so
    /// that the item would start it: a menu Loadout changes (not <see cref="StartupMenu.ReadOnly"/>), whose items count
    /// (<see cref="StartupMenu.CountsAsWay"/>), with room (a free item, or for PS2BBL a free button), on a PS2 with OPL's
    /// partition (where Loadout Bay's item points, <see cref="LauncherConfigs.BayEntryPath"/>), of a launcher that may start
    /// an app on the hard disk: Free HDBoot and HOSDMenu wherever their file is, a file on the hard disk, or a file that
    /// names a path there (<see cref="LauncherConfigs.AddBayEntry"/>'s proof); never FunTuna, which has no hard disk driver.
    /// </summary>
    /// <remarks>
    /// The Apps page's <see cref="LauncherConfigs.PlanAsync"/> answers another question: whether one click can add the
    /// item to every file the launchers read at once, so a file that blocks one (the guard, a file it can't read) makes
    /// all <see cref="BayEntryState.CantAdd"/>, while here each menu is judged alone, as the Start-up menu tab adds to one
    /// menu at a time. Where they judge one file differently, this is the rule PS2 Setup takes: PlanAsync would add to a
    /// menu switched off in its launcher's settings, where the item starts nothing, and refuses a Free HDBoot file on the
    /// USB stick or a memory card that names no hard disk path, though Free HDBoot starts from the hard disk wherever its
    /// file is (as <see cref="BayWays"/> counts it); it offers PS2BBL only its five buttons (L2, R2, L1, L3, R3), here any
    /// free one counts.
    /// </remarks>
    public static bool CanTakeBay(StartupMenu menu, SetupSnapshot snapshot) => MayTakeBay(menu, snapshot) && HasPlace(menu);

    /// <summary>
    /// Whether the PS2 has the settings of any launcher that starts files from the hard disk, FunTuna's being none. Without one Loadout sees nothing
    /// of how it starts: they may be on a memory card or a stick that is out.
    /// </summary>
    internal static bool AnyInSight(SetupSnapshot snapshot) => snapshot.Info.Launchers.Any(launcher => LauncherConfigs.LauncherName(launcher.Kind, launcher.ConfigPath) != FunTuna);

    /// <summary>
    /// Whether a change of what is at one of <paramref name="paths"/> takes Loadout Bay's own file in OPL's Apps away, or another name, while no start-up
    /// menu is in sight that would tell what starts it, as the memory card with the menu may be out. The question then says which cards were looked at.
    /// </summary>
    internal static bool BayWithoutAMenu(SetupSnapshot? snapshot, IReadOnlyList<string> paths) =>
        snapshot is not null && !AnyInSight(snapshot)
        && snapshot.Apps.Where(app => app.IsLoadoutBay).Any(app => paths.Any(path =>
            app.ElfPath.Equals(path, StringComparison.OrdinalIgnoreCase) || app.ElfPath.StartsWith(path.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase)));

    /// <summary>True when only want of a place keeps <paramref name="menu"/> from <see cref="CanTakeBay"/>: it holds as many items as it can, or every button starts something.</summary>
    internal static bool IsFullForBay(StartupMenu menu, SetupSnapshot snapshot) => MayTakeBay(menu, snapshot) && !HasPlace(menu);

    private static bool MayTakeBay(StartupMenu menu, SetupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(menu);
        ArgumentNullException.ThrowIfNull(snapshot);
        return snapshot.HasOplPartition && menu.ReadOnly is null && menu.CountsAsWay && StartsFromHardDisk(menu) && (menu.Buttons is not null || menu.Menu is not null);
    }

    private static bool HasPlace(StartupMenu menu) => menu.Buttons is { } buttons ? buttons.FreeKeys.Count > 0 : !menu.Menu!.IsFull;

    /// <summary>
    /// True when <paramref name="menu"/>'s launcher may start an app on the hard disk, the rule <see cref="CanTakeBay"/> and
    /// the Start-up menu tab's Add item… share: Free HDBoot and HOSDMenu wherever their file is, a file on the hard disk, or
    /// a file that names a path there (<see cref="MenuFile.NamesHardDisk"/>; for PS2BBL, an entry's), the proof
    /// <see cref="LauncherConfigs.AddBayEntry"/> asks for; never FunTuna, which has no hard disk driver.
    /// </summary>
    internal static bool StartsFromHardDisk(StartupMenu menu) =>
        menu.Launcher != FunTuna
        && (menu.Launcher is FreeHdBoot or HosdMenu
            || menu.Paths.All(path => path.StartsWith("hdd0:", StringComparison.OrdinalIgnoreCase))
            || (menu.Buttons is { } buttons
                ? buttons.Entries.Any(entry => entry.Paths.Any(path => path.Contains("hdd0:", StringComparison.OrdinalIgnoreCase)))
                : menu.Menu?.NamesHardDisk == true));

    /// <summary>
    /// The launchers whose menus <paramref name="set"/> holds, for the page's status: "Free HDBoot", "Free HDBoot or
    /// FreeMcBoot", "Free HDBoot, FreeMcBoot or PS2BBL"; empty when there is none.
    /// </summary>
    public static string LaunchersLine(StartupMenuSet set)
    {
        ArgumentNullException.ThrowIfNull(set);
        return Join([.. set.Menus.Select(menu => menu.Launcher).Distinct(StringComparer.Ordinal)], "or");
    }

    // A launcher's file the read found, there or one Loadout Bay couldn't read, as its launcher reads it; null for one that
    // isn't there or whose launcher Loadout doesn't know.
    private static Found? Read(SetupSnapshot snapshot, BayLauncher launcher, int order)
    {
        var file = snapshot.File(launcher.ConfigPath);
        if (LauncherConfigs.LauncherName(launcher.Kind, launcher.ConfigPath) is not { } name || (file.Content is null && file.Error is null))
        {
            return null;
        }

        var family = FamilyOf(name);
        var content = file.Content;
        return new Found(
            launcher,
            name,
            file,
            order,
            content is null || family is not { } rules ? null : MenuFile.Parse(rules, content),
            content is null || family is not null ? null : Ps2bblFile.Parse(content),
            content is not null && (family is MenuFamily.FreeMcBoot or MenuFamily.FreeHdBoot or MenuFamily.FunTuna) && Skipped(content));
    }

    // A launcher's files in the tiers it reads them in: each tier the files Loadout can't tell apart, in the launcher's
    // order (the USB stick, the hard disk, memory card 1, memory card 2 within one).
    private static List<List<Found>> Tiers(string launcher, List<Found> files, bool extended)
    {
        var ranked = files
            .Select(file => (File: file, Rank: Rank(launcher, file.Path, extended)))
            .Where(each => each.Rank is not null)
            .GroupBy(each => each.Rank!.Value)
            .OrderBy(group => group.Key)
            .Select(group => (Rank: group.Key, Files: group.Select(each => each.File).OrderBy(file => DeviceOrder(file.Path)).ThenBy(file => file.Order).ToList()))
            .ToList();

        // A BOOT/CONFIG.INI is read when PS2BBL runs from its folder, else the file after it is: Loadout can't tell which.
        if (launcher == Ps2bbl && ranked.Count > 1 && ranked[0].Rank == 0)
        {
            ranked[0].Files.AddRange(ranked[1].Files);
            ranked.RemoveAt(1);
        }

        return [.. ranked.Select(each => each.Files)];
    }

    private static int? Rank(string launcher, string path, bool extended) => launcher switch
    {
        FreeHdBoot => LauncherConfigs.FreeHdbootRank(path),
        FunTuna => OnStick(path) ? 0 : 1,
        Ps2bbl => LauncherConfigs.Ps2bblRank(path) is { } rank ? (extended && OnStick(path) ? 5 : rank) : null,
        _ => 0,
    };

    // A tier's menus: the files with the same items as one, else each apart with L17's note, which counts the files that
    // differ; a file Loadout Bay couldn't read apart, without it.
    private static IEnumerable<Built> MenusOf(SetupSnapshot snapshot, List<Found> tier, bool first, bool stickOut)
    {
        var readable = tier.Where(file => file.File.Content is not null).ToList();
        var same = readable.Count < 2 || readable.Skip(1).All(file => SameItems(readable[0], file));
        var groups = tier.Where(file => file.File.Content is null).Select(file => (Files: new List<Found> { file }, Different: 0)).ToList();
        if (same && readable.Count > 0)
        {
            groups.Add((readable, 0));
        }
        else
        {
            groups.AddRange(readable.Select(file => (new List<Found> { file }, readable.Count)));
        }

        foreach (var (files, different) in groups.OrderBy(group => tier.IndexOf(group.Files[0])))
        {
            yield return new Built(Build(snapshot, files, different, stickOut), first);
        }
    }

    // different: how many files of the tier have different items (L17), 0 for none.
    private static StartupMenu Build(SetupSnapshot snapshot, List<Found> files, int different, bool stickOut)
    {
        var head = files[0];
        var launcher = head.Launcher;
        var isButtons = launcher == Ps2bbl;
        var title = isButtons ? "PS2BBL's buttons" : launcher + "'s menu";
        List<string> paths = [.. files.Select(file => file.Path)];
        var notes = new List<string>();
        if (paths.All(OnStick))
        {
            notes.Add(StickNote);
        }

        if (files.Any(file => file.Menu?.SwitchedOff == true))
        {
            notes.Add(title + " is switched off in its settings, so the PS2 doesn't show it. Loadout leaves that setting as it is.");
        }

        if (different > 0)
        {
            notes.Add(different == 2 ? DifferentTwo : Different);
        }

        var reasons = files.Select(file => ReadOnly(snapshot, file, title)).ToList();
        var (readOnly, warning, _) = reasons.FirstOrDefault(reason => reason.Text is not null);
        return new StartupMenu(
            string.Join("|", paths),
            launcher,
            title,
            paths,
            isButtons,
            FamilyOf(launcher),
            head.Menu,
            head.Buttons,
            title + ", " + Places(paths) + (stickOut ? StickOutSuffix : string.Empty),
            false,
            Named(paths) + (isButtons ? ". PS2BBL starts these when you hold a button while the PS2 starts. Only these change here." : ". Only its menu items change here."),
            readOnly,
            readOnly is not null && warning,
            notes,
            paths.Any(OnCard) ? CardTip : string.Empty)
        {
            CountsAsWay = files.All(file => file.File.Content is not null && file.Menu?.SwitchedOff != true && !file.Skipped),
            UsedWhenStickIsOut = stickOut,
            Restorable = readOnly is not null && !snapshot.Info.ConfigUnparsed && reasons.TrueForAll(reason => reason.Text is null || reason.Restorable),
        };
    }

    // Why nothing in a file can be changed, whether that is a warning, and whether Restore can still bring back an earlier
    // version of it (a file the strict parse refuses, or without its version line); (null, false, false) when it can be.
    private static (string? Text, bool Warning, bool Restorable) ReadOnly(SetupSnapshot snapshot, Found file, string title)
    {
        var info = snapshot.Info;
        var name = LauncherConfigs.FileName(file.Path);
        var place = LauncherConfigs.Place(file.Path);
        if (file.File.Error is { } error)
        {
            var detail = OplFiles.Plainly(error, file.Path);
            return ("Loadout couldn't read " + name + " " + place + (detail.Length > 0 ? ": " + detail : string.Empty) + ".", true, false);
        }

        if (LauncherConfigs.IsPsbbnMenu(info, file.Source))
        {
            return (LauncherConfigs.PsbbnMenu, false, false);
        }

        if (LauncherConfigs.OnMultiInstallCard(info, file.Path))
        {
            return (MenuTexts.MultiInstallCard(LauncherConfigs.MultiInstallCardName(file.Path)), true, false);
        }

        if (file.File.Class == BayPathClass.Never)
        {
            return (file.File.Reason.Length > 0 ? file.File.Reason : "Loadout Bay never changes " + file.Launcher + "'s settings " + place + ".", true, false);
        }

        if (file.Menu?.Strict == false || file.Buttons?.Strict == false)
        {
            return ("Loadout can't read every line of " + name + ", so it changes nothing in " + title + ".", true, true);
        }

        if (file.Skipped)
        {
            return (name + " doesn't start with the version line " + file.Launcher + "'s own files start with, so Loadout leaves it as it is.", true, true);
        }

        return info.ConfigUnparsed ? (LauncherConfigs.CouldntReadSettings(info), true, false) : (null, false, false);
    }

    // The menu the PS2 shows when it starts, when Loadout can tell: with the PS2 starting from its hard disk, the only hard
    // disk launcher's (Free HDBoot or HOSDMenu; with OSDMenu MBR's start-up, HOSDMenu's only when it starts HOSDMenu with no
    // button held); with it starting from elsewhere and no PS2BBL, the only memory card launcher's; else the launcher
    // PS2BBL's entry for no button starts first. Only a launcher's first menu that counts, the only one where it reads first.
    private static Built? Shown(SetupSnapshot snapshot, List<Built> built)
    {
        Built? FirstOf(string? launcher)
        {
            var first = built.Where(each => each.First && each.Menu.Launcher == launcher).ToList();
            return first is [{ Menu.CountsAsWay: true } one] ? one : null;
        }

        string? Only(params string[] launchers) =>
            built.Select(each => each.Menu.Launcher).Where(name => launchers.Contains(name)).Distinct().ToList() is [{ } one] ? one : null;

        var info = snapshot.Info;
        var mbr = OsdMbrAuto(snapshot);
        var byDisk = info.HardDiskBoot != true ? null
            : mbr is null ? FirstOf(Only(FreeHdBoot, HosdMenu))
            : string.Equals(mbr, "$HOSDSYS", StringComparison.OrdinalIgnoreCase) ? FirstOf(HosdMenu)
            : null;
        var byCard = info.HardDiskBoot == false && built.All(each => !each.Menu.IsButtons) ? FirstOf(Only(FreeMcBoot, FunTuna, OsdMenu)) : null;
        var chains = built.Where(each => each.First && each.Menu.IsButtons)
            .Select(each => each.Menu.Buttons?.Entries.FirstOrDefault(entry => entry.Key == "AUTO") is { Paths: [var path, ..] } ? MenuTargets.ChainedLauncher(path) : null)
            .Distinct()
            .ToList();
        return byDisk ?? byCard ?? (chains is [{ } chain] ? FirstOf(chain) : null);
    }

    // What OSDMenu MBR's start-up (OSDMBR.CNF) starts when no button is held (its boot_auto), empty when Loadout can't
    // read it; null on a PS2 without it.
    private static string? OsdMbrAuto(SetupSnapshot snapshot)
    {
        if (snapshot.Info.Launchers.FirstOrDefault(launcher => launcher.Kind == LauncherConfigs.OsdmbrKind) is not { } mbr)
        {
            return null;
        }

        if (snapshot.File(mbr.ConfigPath).Content is not { } content)
        {
            return string.Empty;
        }

        var lines = LauncherLines.Read(content);
        return lines.Lines.Take(lines.Stop).Where(line => line.Key == "boot_auto").Select(line => line.Value).LastOrDefault() ?? string.Empty;
    }

    // FreeMcBoot 1.8's loadConfig: a key read while no CNF_version line has given a number skips the whole file. Taken
    // for the whole family, on the safe side (see the remarks).
    private static bool Skipped(byte[] content)
    {
        var lines = LauncherLines.Read(content);
        long version = 0;
        foreach (var line in lines.Lines.Take(lines.Stop))
        {
            if (line.Key is not { } key)
            {
                continue;
            }

            if (key == "CNF_version")
            {
                version = LauncherLines.Atoi(line.Value);
            }
            else if (version == 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool SameItems(Found one, Found other) =>
        one.Menu is { } menu && other.Menu is { } otherMenu ? menu.SameItems(otherMenu)
        : one.Buttons is { } buttons && other.Buttons is { } otherButtons && buttons.Entries.Count == otherButtons.Entries.Count
            && buttons.Entries.Zip(otherButtons.Entries).All(pair =>
                pair.First.Key == pair.Second.Key && pair.First.Name == pair.Second.Name
                && pair.First.Paths.SequenceEqual(pair.Second.Paths, StringComparer.Ordinal)
                && pair.First.Args.SequenceEqual(pair.Second.Args, StringComparer.Ordinal));

    /// <summary>
    /// The rules a launcher's menu file is read by, by the launcher's name (<see cref="LauncherConfigs.LauncherName"/>):
    /// Free HDBoot's, FreeMcBoot's, FunTuna's, OSDMenu's for OSDMenu and HOSDMenu; null for PS2BBL and any other.
    /// </summary>
    internal static MenuFamily? FamilyOf(string launcher) => launcher switch
    {
        FreeHdBoot => MenuFamily.FreeHdBoot,
        FreeMcBoot => MenuFamily.FreeMcBoot,
        FunTuna => MenuFamily.FunTuna,
        OsdMenu or HosdMenu => MenuFamily.OsdMenu,
        _ => null,
    };

    // "on the hard disk", "on the USB stick and memory card 1".
    private static string Places(IReadOnlyList<string> paths)
    {
        var places = paths.Select(LauncherConfigs.Place).Distinct(StringComparer.Ordinal).ToList();
        return Join([places[0], .. places.Skip(1).Select(place => place.StartsWith("on ", StringComparison.Ordinal) ? place[3..] : place)], "and");
    }

    // The files by name and place: "FREEMCB.CNF on the USB stick and memory card 1", "CONFIG.INI and PS2BBL.INI on memory card 2".
    private static string Named(IReadOnlyList<string> paths)
    {
        var names = paths.Select(LauncherConfigs.FileName).Distinct(StringComparer.Ordinal).ToList();
        var places = paths.Select(LauncherConfigs.Place).Distinct(StringComparer.Ordinal).ToList();
        return names.Count == 1 ? names[0] + " " + Places(paths)
            : places.Count == 1 ? Join(names, "and") + " " + places[0]
            : Join([.. paths.Select(path => LauncherConfigs.FileName(path) + " " + LauncherConfigs.Place(path))], "and");
    }

    // "a", "a and b", "a, b and c".
    private static string Join(List<string> words, string last) =>
        words.Count <= 1 ? string.Concat(words) : string.Join(", ", words.Take(words.Count - 1)) + " " + last + " " + words[^1];

    private static bool OnStick(string path) => path.StartsWith("mass", StringComparison.OrdinalIgnoreCase);

    private static bool OnCard(string path) =>
        path.StartsWith("mc0:", StringComparison.OrdinalIgnoreCase) || path.StartsWith("mc1:", StringComparison.OrdinalIgnoreCase);

    // The order files Loadout can't tell apart are listed in: the USB stick, the hard disk, memory card 1, memory card 2.
    private static int DeviceOrder(string path) =>
        OnStick(path) ? 0
        : path.StartsWith("hdd", StringComparison.OrdinalIgnoreCase) ? 1
        : path.StartsWith("mc0:", StringComparison.OrdinalIgnoreCase) ? 2
        : 3;

    // A launcher's file the read found: its launcher, the launcher's name, the file, its place in CONSOLE_INFO, the file
    // read as a menu or as PS2BBL's buttons, and whether it lacks the version line FreeMcBoot 1.8 skips a file without.
    private sealed record Found(BayLauncher Source, string Launcher, SetupFile File, int Order, MenuFile? Menu, Ps2bblFile? Buttons, bool Skipped)
    {
        public string Path => Source.ConfigPath;
    }

    // A menu as built, and whether it holds the file its launcher reads first.
    private sealed record Built(StartupMenu Menu, bool First);
}
