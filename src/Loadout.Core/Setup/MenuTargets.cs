using Loadout.Apps;
using Loadout.Bay;

namespace Loadout.Setup;

/// <summary>
/// What a menu item or a PS2BBL button starts, in plain words, as the Start-up menu tab's STARTS column shows it: an app
/// in OPL's <c>APPS</c> on the hard disk by its title and place ("wLaunchELF, on the hard disk"), any other file by its
/// name and place ("BOOT.ELF on either memory card"), a launcher a PS2BBL entry starts by what it does ("FreeMcBoot,
/// which shows its menu"), and the values the launchers run as commands by their meaning ("The PS2's own menu"). A value
/// with no meaning of its own, on a device that holds no file Loadout knows (<c>cdrom0:</c>, <c>pfs0:</c>,
/// <c>host:</c>…), shows as written.
/// </summary>
/// <remarks>
/// The commands' meanings are the launchers' own: PS2BBL's src/main.c CheckPath (israpps/PlayStation2-Basic-BootLoader,
/// commit d2e81fa: <c>$CDVD</c>, <c>$CDVD_NO_PS2LOGO</c>, <c>$HDDCHECKER</c>, <c>$CREDITS</c> its own credits screen,
/// <c>$OSDSYS</c> the PS2's menu without its update, <c>$RUNKELF:</c> a path run as a KELF); FreeMcBoot 1.8's
/// launcher2.c (<c>OSDSYS</c>, <c>FASTBOOT</c>, <c>POWEROFF</c>); OSDMenu's (pcm720/OSDMenu, commit f0b6989:
/// patcher/README.md's special paths <c>cdrom</c>, <c>OSDSYS</c> and <c>POWEROFF</c>, launcher/README.md's
/// <c>-nologo</c>, mbr/README.md's <c>$HOSDSYS</c>, <c>$PSBBN</c>, <c>$XOSD</c> and <c>dvd</c>).
/// </remarks>
public static class MenuTargets
{
    private const string RunKelf = "$RUNKELF:";

    private const string OwnMenu = "The PS2's own menu";

    private const string Disc = "The disc in the drive";

    private const string NoLogo = ", without the PS2 logo";

    private const string NoLogoArgument = "-nologo";

    private const string Cdrom = "cdrom";

    private const string OwnConfigurator = "FMCB_CFG.ELF";

    // FreeMcBoot 1.966's FREEMCB.CNF and FREEHDB.CNF as their installer writes them: uLaunchELF, ESR, HDLoader, SMS and OPL, each in these places.
    private static readonly string[] OwnPlaces = ["mass:/BOOT/", "mc?:/BOOT/", "mc?:/B?DATA-SYSTEM/", "mc?:/SYS-CONF/", "hdd0:__sysconf:pfs:/FMCB/"];

    private static readonly string[] OwnPrograms = ["BOOT.ELF", "ESR.ELF", "HDLOADER.ELF", "SMS.ELF", "OPNPS2LD.ELF"];

    // The values the launchers run as commands, not files ("cdrom" is read with its arguments).
    private static readonly Dictionary<string, string> Commands = new(StringComparer.OrdinalIgnoreCase)
    {
        ["OSDSYS"] = OwnMenu,
        ["$OSDSYS"] = OwnMenu,
        ["$CDVD"] = Disc,
        ["$CDVD_NO_PS2LOGO"] = Disc + NoLogo,
        ["FASTBOOT"] = Disc + ", at once",
        ["dvd"] = "The DVD player",
        ["$CREDITS"] = "PS2BBL's credits",
        ["$HDDCHECKER"] = "The hard disk check",
        ["POWEROFF"] = "Turns the PS2 off",
        ["$PSBBN"] = "PSBBN",
        ["$HOSDSYS"] = "The hard disk's own menu",
        ["$XOSD"] = "The PSX's own menu",
    };

    /// <summary>
    /// An item's or a button's STARTS text: its first path in words (<see cref="Words"/>), the others after ", or ", each
    /// phrase once (two paths that read the same, as <c>mc?:/BOOT/X.ELF</c> and <c>mc?:/B?DATA-SYSTEM/X.ELF</c>, say it
    /// once); a file in another partition than OPL's with that partition ("OPNPS2LD.ELF in +OPL"), but not where it only
    /// repeats a path before it in a partition OPL left, as a change of OPL's partition leaves an item (the row's tooltip has
    /// it); and when Loadout can tell that none of its paths is there (<see cref="ShownThere"/>), " · missing", or for
    /// FreeMcBoot, Free HDBoot and FunTuna, which hide such an item, " · missing: FreeMcBoot doesn't show it" with
    /// <paramref name="launcher"/>'s name. Empty for no path.
    /// </summary>
    public static string Starts(IReadOnlyList<string> paths, IReadOnlyList<string> args, SetupSnapshot snapshot, string launcher)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(launcher);
        if (paths.Count == 0)
        {
            return string.Empty;
        }

        var text = PathsInWords(paths, args, snapshot);
        if (!Missing(paths, snapshot))
        {
            return text;
        }

        return text + (HidesMissing(launcher) ? " · missing: " + launcher + " doesn't show it" : " · missing");
    }

    /// <summary>An item's paths in words, as <see cref="Starts"/> says them, without " · missing".</summary>
    internal static string PathsInWords(IReadOnlyList<string> paths, IReadOnlyList<string> args, SetupSnapshot snapshot) =>
        string.Join(", or ", paths.Where((path, at) => !OnlyRepeats(path, paths.Take(at), snapshot)).Select(path => InItsPartition(path, args, snapshot)).Distinct(StringComparer.Ordinal));

    // A path in words, a file in another partition than OPL's by that partition: "OPNPS2LD.ELF in +OPL".
    private static string InItsPartition(string value, IReadOnlyList<string> args, SetupSnapshot snapshot) =>
        snapshot.HasOplPartition && PartitionOf(WithoutRunKelf(value)) is { } partition && !Same(partition, snapshot.Info.OplPartition)
            && Named(value, args, snapshot) is { Kind: TargetKind.File } file
            ? file.Name + " in " + BayWire.NameText(partition)
            : Words(value, args, snapshot);

    /// <summary>Whether a path names, in a partition OPL left, the file one before it names in another, which isn't seen missing.</summary>
    internal static bool OnlyRepeats(string value, IEnumerable<string> before, SetupSnapshot snapshot) =>
        PartitionOf(value) is { } partition && !Same(partition, snapshot.Info.OplPartition) && snapshot.Info.OplLeft.Any(left => Same(left.Name, partition))
        && before.Any(path => SameFile(path, value, anyCase: true) && ShownThere(path, snapshot) != false);

    /// <summary>
    /// True when Loadout can tell that none of an item's <paramref name="paths"/> is there (<see cref="Starts"/>'s
    /// " · missing"), so the row is in AppWarn with <see cref="MissingAdvice"/>.
    /// </summary>
    public static bool Missing(IReadOnlyList<string> paths, SetupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(snapshot);
        return paths.Count > 0 && paths.All(path => ShownThere(path, snapshot) == false);
    }

    /// <summary>STARTS for a <see cref="IsLaunchersOwn"/> item whose program isn't there: nothing is wrong, and nothing is to be done.</summary>
    public const string OwnNotThere = "Not on the PS2, so the menu doesn't show it";

    /// <summary>What such an item is, first in its row's tooltip.</summary>
    public static string OwnAdvice(string launcher) =>
        launcher + " comes with this item, and hides it while its program isn't on the PS2. You can leave it.";

    /// <summary>
    /// True for an item FreeMcBoot, Free HDBoot or FunTuna has in every menu it installs, such as LaunchELF or ESR: it looks for one program of
    /// <see cref="OwnPrograms"/> in several of <see cref="OwnPlaces"/>, or for its own configurator in one. Whoever adds an item gives it the one
    /// place its program is in.
    /// </summary>
    public static bool IsLaunchersOwn(IReadOnlyList<string> paths, string launcher)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(launcher);
        if (!HidesMissing(launcher) || paths.Count == 0)
        {
            return false;
        }

        var programs = paths.Select(path => OwnPlaces.FirstOrDefault(place => path.StartsWith(place, StringComparison.OrdinalIgnoreCase)) is { } place
            ? path[place.Length..].ToUpperInvariant() : string.Empty).Distinct().ToList();
        return programs is [var program] && (program == OwnConfigurator || (paths.Count > 1 && OwnPrograms.Contains(program)));
    }

    // They leave an item whose program isn't there out of the menu.
    private static bool HidesMissing(string launcher) => launcher is "FreeMcBoot" or "Free HDBoot" or "FunTuna";

    /// <summary>
    /// What to do about an item whose program is missing, first in its row's tooltip: "Free HDBoot hides this item:
    /// remove it, or put the program back." for FreeMcBoot, Free HDBoot and FunTuna, which hide it; else "Its program
    /// isn't on the PS2: remove it, or put the program back.".
    /// </summary>
    public static string MissingAdvice(string launcher)
    {
        ArgumentNullException.ThrowIfNull(launcher);
        return (HidesMissing(launcher) ? launcher + " hides this item" : "Its program isn't on the PS2")
            + ": remove it, or put the program back.";
    }

    /// <summary>
    /// One value a launcher starts, in words: a command by its meaning (<c>cdrom</c> with <c>-nologo</c> among
    /// <paramref name="args"/> adds ", without the PS2 logo", its other arguments follow as written), <c>rom0:</c> "A
    /// program in the PS2's own memory", <c>$RUNKELF:</c> as its path, a launcher that shows its menu
    /// (<see cref="ChainedLauncher"/>), an app the snapshot lists in OPL's <c>APPS</c> by its title, a file by its name, both
    /// with their place (<see cref="LauncherConfigs.Place"/>); anything else as written.
    /// </summary>
    public static string Words(string value, IReadOnlyList<string> args, SetupSnapshot snapshot)
    {
        var target = Named(value, args, snapshot);
        return target.Kind switch
        {
            TargetKind.Launcher => target.Name + ", which shows its menu",
            TargetKind.App => target.Name + ", " + target.Place,
            TargetKind.File => target.Name + " " + target.Place,
            _ => target.Name,
        };
    }

    /// <summary>
    /// What one value starts, in the parts <see cref="Words"/> puts together: a command's meaning, a launcher's name, an
    /// app's title or a file's name with its place, or the value as written. The Start-up menu tab names a PS2BBL button's
    /// entry by the name alone ("wLaunchELF", "BOOT.ELF", "FreeMcBoot").
    /// </summary>
    internal static TargetName Named(string value, IReadOnlyList<string> args, SetupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(snapshot);
        if (value.StartsWith(RunKelf, StringComparison.OrdinalIgnoreCase))
        {
            return Named(value[RunKelf.Length..], args, snapshot);
        }

        if (value.Equals(Cdrom, StringComparison.OrdinalIgnoreCase))
        {
            var others = args.Where(arg => arg != NoLogoArgument).ToList();
            return new TargetName(
                TargetKind.Command,
                Disc + (others.Count < args.Count ? NoLogo : string.Empty) + (others.Count > 0 ? ", " + string.Join(" ", others) : string.Empty),
                string.Empty);
        }

        if (Commands.TryGetValue(value, out var words))
        {
            return new TargetName(TargetKind.Command, words, string.Empty);
        }

        if (IsRom(value))
        {
            return new TargetName(TargetKind.Command, "A program in the PS2's own memory", string.Empty);
        }

        if (ChainedLauncher(value) is { } launcher)
        {
            return new TargetName(TargetKind.Launcher, launcher, string.Empty);
        }

        var slash = value.LastIndexOf('/');
        if (!IsFileDevice(value) || slash < 0 || slash == value.Length - 1)
        {
            return new TargetName(TargetKind.AsWritten, value, string.Empty);
        }

        var place = LauncherConfigs.Place(value);
        return HardDiskPath(value) is { } onDisk && snapshot.Apps.FirstOrDefault(app => Same(app.ElfPath, onDisk)) is { } app
            ? new TargetName(TargetKind.App, app.IsLoadoutBay ? "Loadout Bay" : app.Title, place)
            : new TargetName(TargetKind.File, value[(slash + 1)..], place);
    }

    /// <summary>
    /// Whether the file a value names is on the PS2, only for a file in OPL's <c>APPS</c> on the hard disk: true when an
    /// app's folder the snapshot lists holds it, false when that folder doesn't, or when no app's folder is the file's
    /// and a launcher's settings Loadout Bay read name it as a program (whose folder the snapshot would list as an app
    /// if it were there); null for every other value, which Loadout doesn't read the place of. The rule that Loadout Bay
    /// stays startable (<see cref="BayWays"/>) takes this one alone; STARTS's " · missing" takes
    /// <see cref="ShownThere"/>, which reads the folders the read listed too. On a PS2 with paths held as gone
    /// (<see cref="SetupSnapshot.Gone"/>), false for a file there (<see cref="IsHeldGone"/>).
    /// </summary>
    public static bool? IsThere(string value, SetupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(snapshot);
        if (value.StartsWith(RunKelf, StringComparison.OrdinalIgnoreCase))
        {
            return IsThere(value[RunKelf.Length..], snapshot);
        }

        if (IsHeldGone(value, snapshot))
        {
            return false;
        }

        if (!snapshot.HasOplPartition || HardDiskPath(value) is not { } path)
        {
            return null;
        }

        var apps = PsApps.AppsFolder(snapshot.Info) + "/";
        var slash = path.StartsWith(apps, StringComparison.OrdinalIgnoreCase) ? path.IndexOf('/', apps.Length) : -1;
        if (slash <= apps.Length)
        {
            return null;
        }

        if (snapshot.Apps.Any(app => app.Files.Any(file => Same(file.Path, path))))
        {
            return true;
        }

        if (snapshot.Apps.Any(app => Same(app.Path, path[..slash])))
        {
            return false;
        }

        var name = path[(slash + 1)..];
        var named = snapshot.Info.LaunchPaths.Concat(snapshot.Info.LaunchBy.Select(pair => pair.TargetPath)).Any(target => Same(target.TrimEnd('/'), path));
        return named && name.EndsWith(".elf", StringComparison.OrdinalIgnoreCase) && BayWire.IsPathName(name) ? false : null;
    }

    /// <summary>
    /// True when <paramref name="value"/> names a file <paramref name="snapshot"/> holds as gone
    /// (<see cref="SetupSnapshot.Gone"/>), at that path or under it, by its device's own name (<c>mc0:</c>, <c>mass:</c> or
    /// <c>usb:</c> in their forms, <c>hdd0:&lt;partition&gt;</c>, in any case, after a <c>$RUNKELF:</c>) and the names' own case
    /// where the device tells cases apart: a launcher finds it missing and tries the item's next path. An <c>mc?:</c> path isn't
    /// one: the launchers try memory card 1 and then memory card 2, so the other card may still hold its file (and the copy that
    /// goes is gone with Loadout Bay's own path, and with the program a way runs through, <see cref="MayBeHeldGone"/>).
    /// </summary>
    internal static bool IsHeldGone(string value, SetupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(snapshot);
        return snapshot.Gone.Count > 0 && DevicePath(value) is { } path && snapshot.Gone.Any(gone => IsAtOrUnder(path, gone, anyCase: false));
    }

    /// <summary>
    /// True when <paramref name="value"/> may name a file <paramref name="snapshot"/> holds as gone: as
    /// <see cref="IsHeldGone"/> has it but in any case, or an <c>mc?:</c> path that finds it on either card. A way that runs
    /// through such a program (an OPL, a launcher that shows its menu) counts as gone, as the one held as gone may be it;
    /// <see cref="IsHeldGone"/> alone decides whether a launcher goes on to an item's next path.
    /// </summary>
    internal static bool MayBeHeldGone(string value, SetupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Gone.Count == 0)
        {
            return false;
        }

        var plain = WithoutRunKelf(value);
        IEnumerable<string> forms = plain.StartsWith("mc?:", StringComparison.OrdinalIgnoreCase) ? ["mc0:" + plain[4..], "mc1:" + plain[4..]] : [plain];
        return forms.Select(DevicePath).OfType<string>().Any(path => snapshot.Gone.Any(gone => IsAtOrUnder(path, gone, anyCase: true)));
    }

    /// <summary>
    /// True when a path in the PATH commands' form is <paramref name="gone"/>, or under it. A partition's and a device's name
    /// match in any case, and so do the names under them on the USB stick, and with <paramref name="anyCase"/> everywhere.
    /// <paramref name="path"/> may be a launcher's, which writes a name's bytes as they are.
    /// </summary>
    internal static bool IsAtOrUnder(string path, string gone, bool anyCase)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(gone);
        var (names, taken) = (Names(path), Names(gone));
        var inside = anyCase || taken[0].StartsWith("mass", StringComparison.OrdinalIgnoreCase) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return names.Length >= taken.Length && Enumerable.Range(0, taken.Length).All(at =>
        {
            var comparison = at == 0 ? StringComparison.OrdinalIgnoreCase : inside;
            var name = Unescaped(taken[at]);
            return string.Equals(names[at], name, comparison) || string.Equals(Unescaped(names[at]), name, comparison);
        });

        static string[] Names(string path) => path.Split('/', StringSplitOptions.RemoveEmptyEntries);

        // A launcher's name may hold a % of its own.
        static string Unescaped(string name)
        {
            try
            {
                return BayWire.UnescapeName(name);
            }
            catch (FormatException)
            {
                return name;
            }
        }
    }

    /// <summary>
    /// The menu items and buttons of the launchers Loadout knows that start something from the hard disk's partition
    /// <paramref name="partition"/> (its bytes one character each, in any case): a file in it, or the program in the partition's own
    /// header (<c>hdd0:&lt;partition&gt;:PATINFO</c>), which Loadout Bay's guard takes for no file, so that CONSOLE_INFO's launch
    /// paths don't have it. Each with its launcher's name, and the item in words: "menu item wLaunchELF", "Cross button".
    /// </summary>
    public static IReadOnlyList<(string Launcher, string Item)> ItemsStartingFrom(SetupSnapshot snapshot, string partition) =>
        [.. StartsFrom(snapshot, partition).Select(start => (start.Launcher, start.Item))];

    /// <summary>The same, with whether the item has no other place to start from, as far as Loadout can tell, and its paths in the partition.</summary>
    internal static IReadOnlyList<MenuStart> StartsFrom(SetupSnapshot snapshot, string partition)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentException.ThrowIfNullOrEmpty(partition);
        var found = new List<MenuStart>();
        foreach (var menu in StartupMenus.Of(snapshot).Menus)
        {
            foreach (var item in menu.Menu?.Items.Where(item => !item.IsSeparator) ?? [])
            {
                Add(menu.Launcher, "menu item " + item.Name, item.Paths);
            }

            foreach (var button in (menu.Menu?.Buttons ?? []).Concat(menu.Buttons?.Entries ?? []))
            {
                Add(menu.Launcher, ButtonWords(menu.IsButtons, button.Key), button.Paths);
            }
        }

        return found;

        void Add(string launcher, string item, IReadOnlyList<string> paths)
        {
            var from = paths.Where(path => IsOn(path, partition)).ToList();
            if (from.Count > 0 && !found.Exists(start => start.Launcher == launcher && start.Item == item))
            {
                found.Add(new MenuStart(launcher, item, paths.All(path => from.Contains(path) || ShownThere(path, snapshot) == false), from));
            }
        }
    }

    /// <summary>A button in a sentence, after its launcher's name: "Cross button", "entry for no button".</summary>
    internal static string ButtonWords(bool ps2bbl, string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return key.Equals("AUTO", StringComparison.OrdinalIgnoreCase) ? "entry for no button" : (ps2bbl ? Ps2bblFile.ButtonName(key) : key) + " button";
    }

    /// <summary>
    /// Whether a menu item or button starts the program in the partition's own header (<c>hdd0:&lt;partition&gt;:PATINFO</c>), which is
    /// in none of its files.
    /// </summary>
    internal static bool StartsHeader(SetupSnapshot snapshot, string partition) => StartsFrom(snapshot, partition)
        .Any(start => start.Values.Any(value => WithoutRunKelf(value)[5..].TrimStart(' ')[partition.Length..].Equals(":PATINFO", StringComparison.OrdinalIgnoreCase)));

    /// <summary>Whether a launcher's value names the partition, whatever it starts there. The disk's driver skips spaces before a name.</summary>
    internal static bool IsOn(string value, string partition) => NamedIn(value)?.Equals(partition, StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>The partition a launcher's value names, whatever it starts there, as <see cref="IsOn"/> reads it; null for any other device.</summary>
    internal static string? NamedIn(string value)
    {
        var plain = WithoutRunKelf(value);
        if (!plain.StartsWith("hdd0:", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var name = plain[5..].TrimStart(' ');
        var end = name.IndexOfAny([':', '/']);
        return end < 0 ? name : name[..end];
    }

    // A launcher's path on a memory card, the USB stick or the hard disk in the PATH commands' form, its names as written; null
    // for any other value, and for mc?:. Any one letter or none after mass and usb is the stick, but a digit from 1 on.
    private static string? DevicePath(string value)
    {
        var plain = WithoutRunKelf(value);
        var colon = plain.IndexOf(':', StringComparison.Ordinal);
        var device = colon <= 0 ? string.Empty : plain[..colon].ToLowerInvariant();
        var root = device switch
        {
            "hdd0" => null,
            "mc0" or "mc1" => device + ":",
            _ when (device.StartsWith("mass", StringComparison.Ordinal) && device.Length <= 5 && device[4..] is not [>= '1' and <= '9'])
                || (device.StartsWith("usb", StringComparison.Ordinal) && device.Length <= 4 && device[3..] is not [>= '1' and <= '9']) => "mass0:",
            _ => null,
        };
        return root is null ? HardDiskPath(plain) : root + "/" + plain[(colon + 1)..].TrimStart('/');
    }

    // A value without the $RUNKELF: before its path.
    internal static string WithoutRunKelf(string value) => value.StartsWith(RunKelf, StringComparison.OrdinalIgnoreCase) ? value[RunKelf.Length..] : value;

    /// <summary>
    /// The files Loadout Bay's guard keeps track of for a value of a launcher's settings (launchers.c's handle_pair and
    /// guard.c's guard_from_launcher), by their path in the PATH commands' form as CONSOLE_INFO lists them
    /// (<c>hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF</c>, <c>mc0:/BOOT/BOOT.ELF</c>, <c>mass0:/BOOT/BOOT.ELF</c>; <c>mc?:</c> both
    /// cards'), after a <c>$RUNKELF:</c>; none for a value that names no file (<c>OSDSYS</c>, <c>$CDVD</c>,
    /// <c>FASTBOOT</c>, <c>rom0:</c>, a name, a number); and a null for each file Loadout can't name so (another device,
    /// a <c>pfs0:</c> or <c>$</c> value), which the guard may keep, so a count of them is never short.
    /// </summary>
    internal static IEnumerable<string?> GuardTargets(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var trimmed = value.Trim(' ', '\t', '\r');
        if (trimmed.StartsWith(RunKelf, StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[RunKelf.Length..];
        }

        var lower = trimmed.ToLowerInvariant();
        string[] specials = ["$cdvd", "$cdvd_no_ps2logo", "$credits", "$osdsys", "$hddchecker", "$hosdsys", "$psbbn", "$xosd", "$osdmenu", "dvd", "fastboot", "osdmenu"];
        string[] notFiles = ["rom0:", "cdrom", "osdsys", "poweroff", "$!"];
        if (trimmed.Length == 0 || specials.Contains(lower) || notFiles.Any(prefix => lower.StartsWith(prefix, StringComparison.Ordinal)))
        {
            return [];
        }

        var colon = lower.IndexOf(':', StringComparison.Ordinal);
        var device = colon < 0 ? lower : lower[..colon];
        var usb = (device.StartsWith("mass", StringComparison.Ordinal) && device.Length <= 5) || (device.StartsWith("usb", StringComparison.Ordinal) && device.Length <= 4);
        var launchLike = lower.StartsWith('$') || (colon > 0 && (usb || device is "hdd0" or "mc?" or "mc0" or "mc1" or "pfs0"));
        if (!launchLike)
        {
            return [];
        }

        if (HardDiskPath(trimmed) is { } disk)
        {
            return [disk];
        }

        var inner = colon < 0 ? string.Empty : "/" + trimmed[(colon + 1)..].TrimStart('/');
        return device switch
        {
            "mc0" or "mc1" => [device + ":" + inner],
            "mc?" => ["mc0:" + inner, "mc1:" + inner],
            "mass" or "mass0" or "usb" or "usb0" => ["mass0:" + inner],
            _ => [null],
        };
    }

    /// <summary>
    /// True when the files Loadout Bay's guard keeps track of as ones a launcher starts would pass
    /// <see cref="MenuSession.GuardListMax"/> (GUARD_LIST_MAX: launchers.c's add_value refuses one more, which leaves the
    /// PS2's whole start-up unread to it) with <paramref name="values"/> added to those <paramref name="info"/> lists
    /// (<see cref="BayConsoleInfo.LaunchPaths"/>): each file once in any case; a value counted as the guard reads it
    /// (<see cref="GuardTargets"/>), or, where Loadout can't tell how it does, as one more file (a <c>mc?:</c> path as
    /// two), so the count is never short; a value in a place the guard never lets change
    /// (<see cref="LauncherValue.NeverPlace"/>) not at all, as add_value leaves it out. Never while Loadout Bay couldn't
    /// read the launchers' settings (<see cref="BayConsoleInfo.ConfigUnparsed"/>), when it names no such list (the page's
    /// menus are read-only then, and <see cref="SetupSaver.SaveAsync"/> refuses a menu's file with
    /// <see cref="SetupSaver.CantCount"/> before it asks). The one count of Add item…, PS2BBL's Add… and the Start-up menu
    /// tab's Save (<see cref="MenuSession.GuardRefusal"/>), and of <see cref="SetupSaver.SaveAsync"/> on the PS2 as it is
    /// at Save.
    /// </summary>
    internal static bool GuardOver(BayConsoleInfo info, IEnumerable<string> values)
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(values);
        if (info.ConfigUnparsed)
        {
            return false;
        }

        var targets = new HashSet<string>(info.LaunchPaths, StringComparer.OrdinalIgnoreCase);
        var unknown = 0;
        foreach (var value in values.Where(value => !LauncherValue.NeverPlace(value)))
        {
            foreach (var target in GuardTargets(value))
            {
                if (target is null)
                {
                    unknown++;
                }
                else
                {
                    targets.Add(target);
                }
            }
        }

        return targets.Count + unknown > MenuSession.GuardListMax;
    }

    /// <summary>
    /// The values of a launcher's settings file that Loadout Bay's guard reads for the files a launcher starts, as
    /// launchers.c's parse_lines and handle_pair read them, the text as Latin-1: each line's (ended at an LF or a CR) value
    /// after its first <c>=</c>, with the spaces, tabs and CRs around it taken off; none of a blank line, a comment (its
    /// first byte after spaces, tabs and BELs a <c>#</c> or a <c>;</c>), a line with no <c>=</c>, a menu item's name
    /// (<c>name_OSDSYS_ITEM_</c>, which no launcher runs) or a driver (<c>LOAD_IRX_E</c>, which the guard keeps apart and
    /// never lets change). Every other value, a plain setting too: <see cref="GuardTargets"/> gives it no file.
    /// </summary>
    internal static IEnumerable<string> GuardValues(byte[] content) =>
        GuardPairs(content)
            .Where(pair => !pair.Key.StartsWith("name_OSDSYS_ITEM_", StringComparison.OrdinalIgnoreCase) && !IsDriver(pair.Key))
            .Select(pair => pair.Value);

    /// <summary>
    /// The drivers a launcher's settings file loads, which Loadout Bay's guard never lets change (launchers.c's handle_pair):
    /// the values of the lines whose key starts with <c>LOAD_IRX_E</c>, in any case, read as <see cref="GuardValues"/> reads
    /// a line, which leaves them out.
    /// </summary>
    internal static IEnumerable<string> GuardDrivers(byte[] content) => GuardPairs(content).Where(pair => IsDriver(pair.Key)).Select(pair => pair.Value);

    // The key = value lines of a launcher's settings file as launchers.c's parse_lines reads them, the text as Latin-1: each
    // line (ended at an LF or a CR) with an '=', its key and value with the spaces, tabs and CRs around them taken off; none
    // of a blank line or a comment (its first byte after spaces, tabs and BELs a '#' or a ';').
    private static IEnumerable<(string Key, string Value)> GuardPairs(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var text = System.Text.Encoding.Latin1.GetString(content);
        foreach (var raw in text.Split('\n', '\r'))
        {
            // BELs before a key are skipped as spaces are, as the launchers' CNF reader skips them (launchers.c's skip_to_key).
            var line = raw.TrimStart(' ', '\t', '\a');
            var equals = line.IndexOf('=', StringComparison.Ordinal);
            if (line.Length == 0 || line[0] is '#' or ';' || equals < 0)
            {
                continue;
            }

            yield return (line[..equals].Trim(' ', '\t', '\r'), line[(equals + 1)..].Trim(' ', '\t', '\r'));
        }
    }

    private static bool IsDriver(string key) => key.StartsWith("LOAD_IRX_E", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether the file a value names is there, as STARTS's " · missing" shows it. Beside that only <see cref="BayWays"/> takes it, for one
    /// question: whether another copy of Loadout Bay a menu names is missing, and so no way that may be real. Nothing else that decides a
    /// save, a refusal, whether a way is sure, or a restore may take it (those take <see cref="IsThere"/>). For a file in a folder of OPL's <c>APPS</c> on the hard disk, as
    /// <see cref="IsThere"/> tells it. For any other file on the hard disk, a memory card or the USB stick, by the folders
    /// the read listed (<see cref="SetupSnapshot.Listings"/>): true when its folder holds it, false when its folder, or
    /// one above it, was listed without it, for <c>mc?:</c> on both cards. A name is found in any case, and a listing of
    /// a memory card's or the hard disk's folder counts only in the case the value names it in (they tell cases apart, so
    /// a folder in another case may be another folder), so Loadout never sees missing a file that a launcher could find.
    /// Null for a value with a name Loadout Bay's folder list can't carry (as its guard_name_ok: a character but letters,
    /// digits, space and <c>_ . - + ( )</c>, more than 64, a last '.' or space, which leaves out "." and ".."; FreeMcBoot's
    /// region folder <c>B?DATA-SYSTEM</c> is read with its ? for the letter the launcher fills in), with a '\', for
    /// <c>mass?:</c> and <c>usb?:</c> (any USB device), and for every other value, which Loadout doesn't read the place of.
    /// </summary>
    internal static bool? ShownThere(string value, SetupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(snapshot);
        if (value.StartsWith(RunKelf, StringComparison.OrdinalIgnoreCase))
        {
            return ShownThere(value[RunKelf.Length..], snapshot);
        }

        return IsThere(value, snapshot) ?? (InAppsFolder(value, snapshot) ? null : Listed(value, snapshot));
    }

    /// <summary>
    /// The launcher a value starts, which then shows its own menu (G5's chains, as on FreeMcTuna, UMCS and store cards):
    /// "FreeMcBoot" for a file in a folder <c>FMCBD-*</c> or <c>SYS_FMCBD-*</c>, "OSDMenu" for one in <c>OSDMENU</c> or
    /// <c>SYS_OSDMENU</c> (memory card names, in their case) or named <c>osdmenu.elf</c> or <c>patcher.elf</c>; else null.
    /// </summary>
    public static string? ChainedLauncher(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.StartsWith(RunKelf, StringComparison.OrdinalIgnoreCase))
        {
            value = value[RunKelf.Length..];
        }

        if (!IsFileDevice(value))
        {
            return null;
        }

        var parts = value[(value.IndexOf(':', StringComparison.Ordinal) + 1)..].Split('/');
        var folders = parts[..^1];
        var file = parts[^1];
        return folders.Any(folder => folder.StartsWith("FMCBD-", StringComparison.Ordinal) || folder.StartsWith("SYS_FMCBD-", StringComparison.Ordinal))
            ? "FreeMcBoot"
            : folders.Any(folder => folder is "OSDMENU" or "SYS_OSDMENU")
                || file.Equals("osdmenu.elf", StringComparison.OrdinalIgnoreCase) || file.Equals("patcher.elf", StringComparison.OrdinalIgnoreCase)
            ? "OSDMenu"
            : null;
    }

    /// <summary>
    /// The value a launcher's own default file starts the PS2's own menu with: <c>OSDSYS</c> for FreeMcBoot, Free HDBoot
    /// and FunTuna (their default files' "Restart System"), and for OSDMenu (one of its special paths, patcher/README.md);
    /// <c>$OSDSYS</c> for PS2BBL (<paramref name="family"/> null; its v1.2.0 default CONFIG.INI's LK_DOWN_E3).
    /// </summary>
    public static string OwnMenuValue(MenuFamily? family) => family is null ? "$OSDSYS" : "OSDSYS";

    /// <summary>
    /// The value a launcher's own default file starts the disc in the drive with: <c>FASTBOOT</c> for FreeMcBoot, Free
    /// HDBoot and FunTuna (their default files' "Launch disc"), <c>cdrom</c> for OSDMenu (its example OSDMENU.CNF's "Launch
    /// Disc"), <c>$CDVD</c> for PS2BBL (<paramref name="family"/> null; its v1.2.0 default CONFIG.INI's LK_CROSS_E1).
    /// </summary>
    public static string DiscValue(MenuFamily? family) => family switch
    {
        null => "$CDVD",
        MenuFamily.OsdMenu => Cdrom,
        _ => "FASTBOOT",
    };

    // A file in a folder of OPL's APPS on the hard disk, which IsThere alone tells (PsApps lists those folders).
    private static bool InAppsFolder(string value, SetupSnapshot snapshot)
    {
        if (!snapshot.HasOplPartition || HardDiskPath(value) is not { } path)
        {
            return false;
        }

        var apps = PsApps.AppsFolder(snapshot.Info) + "/";
        return path.StartsWith(apps, StringComparison.OrdinalIgnoreCase) && path.IndexOf('/', apps.Length) > apps.Length;
    }

    // Whether a file on the hard disk, a memory card or the USB stick is there by the folders the read listed: for mc?:,
    // there when it is on either card, missing only when it is missing on both. Nothing for a value with a '\' or a name
    // Loadout Bay's folder list can't carry (the Bay leaves such a name out of a folder's listing, so a folder listed
    // without it may hold it).
    private static bool? Listed(string value, SetupSnapshot snapshot)
    {
        if (value.Contains('\\', StringComparison.Ordinal))
        {
            return null;
        }

        var places = WirePaths(value);
        if (places.Count == 0 || !places[0].Parts.All(Listable))
        {
            return null;
        }

        var found = places.Select(place => ListedAt(place, snapshot.Listings)).ToList();
        return found.Contains(true) ? true : found.TrueForAll(one => one == false) ? false : null;
    }

    // A launcher's path as the PATH commands name it, its device's root and the names under it, and whether the device
    // tells a name's case apart (as SetupReader takes it): hdd0:<partition> and mc0:/ and mc1:/ (both for mc?:) do,
    // the USB stick's mass0:/, for mass:, usb: and their first device, doesn't. None for a value on another device,
    // mass?: and usb?: (any USB device, not only the stick Loadout Bay lists), or one that names a folder.
    private static List<WirePath> WirePaths(string value)
    {
        if (value.EndsWith('/'))
        {
            return [];
        }

        if (HardDiskPath(value) is { } disk)
        {
            var slash = disk.IndexOf('/', StringComparison.Ordinal);
            var inner = disk[(slash + 1)..].Split('/', StringSplitOptions.RemoveEmptyEntries);
            return inner.Length == 0 ? [] : [new WirePath(disk[..slash], inner, ExactCase: true)];
        }

        var colon = value.IndexOf(':', StringComparison.Ordinal);
        if (colon <= 0)
        {
            return [];
        }

        string[] roots = value[..colon].ToLowerInvariant() switch
        {
            "mc0" => ["mc0:/"],
            "mc1" => ["mc1:/"],
            "mc?" => ["mc0:/", "mc1:/"],
            "mass" or "mass0" or "usb" or "usb0" => ["mass0:/"],
            _ => [],
        };
        var parts = value[(colon + 1)..].Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 0 ? [] : [.. roots.Select(root => new WirePath(root, parts, ExactCase: root.StartsWith("mc", StringComparison.Ordinal)))];
    }

    // A name Loadout Bay's folder list carries (BayWire.IsPathName, as guard_name_ok), FreeMcBoot's region folder B?…
    // with the letter its ? stands for; a ? anywhere else is a character the list never carries.
    private static bool Listable(string name) =>
        BayWire.IsPathName(name.Length > 1 && name[0] == 'B' && name[1] == '?' ? "BA" + name[2..] : name);

    // Whether the file at a path is there: from the deepest folder above it the read listed, the next name looked up in it
    // in any case (? standing for any one character, as in FreeMcBoot's B?DATA-SYSTEM, whose letter is the PS2's region).
    // The file in its folder's listing is there; a name the listing doesn't hold, or a folder that isn't there, is
    // missing; a folder below that wasn't listed, or no folder listed, says nothing. On a device that tells cases apart,
    // a folder's listing counts only in the path's own case: the read checks a folder in one case (OPL's OPL, SYS-CONF),
    // and a folder in another case may be another one, so the folder above it judges.
    private static bool? ListedAt(WirePath place, IReadOnlyDictionary<string, IReadOnlyList<BayPathEntry>?> listings)
    {
        var (root, parts, exactCase) = place;
        for (var depth = parts.Length - 1; depth >= 0; depth--)
        {
            var folder = depth == 0 ? root : (root.EndsWith('/') ? root : root + "/") + string.Join("/", parts[..depth]);
            if (!TryListing(listings, folder, exactCase, out var entries))
            {
                continue;
            }

            if (entries is null)
            {
                return false;
            }

            var file = depth == parts.Length - 1;
            var name = parts[depth];
            if (!entries.Any(entry => entry.IsFolder != file && NameMatches(entry.Name, name)))
            {
                return false;
            }

            return file ? true : null;
        }

        return null;
    }

    // The read's listing of a folder, by its path in any case, or only in its own case.
    private static bool TryListing(
        IReadOnlyDictionary<string, IReadOnlyList<BayPathEntry>?> listings, string folder, bool exactCase, out IReadOnlyList<BayPathEntry>? entries)
    {
        var comparison = exactCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        foreach (var (path, listed) in listings)
        {
            if (string.Equals(path, folder, comparison))
            {
                entries = listed;
                return true;
            }
        }

        entries = null;
        return false;
    }

    // A name in a listing against one a launcher names, in any case, a ? in it standing for any one character.
    private static bool NameMatches(string listed, string named)
    {
        if (listed.Length != named.Length)
        {
            return false;
        }

        for (var at = 0; at < named.Length; at++)
        {
            if (named[at] != '?' && char.ToUpperInvariant(named[at]) != char.ToUpperInvariant(listed[at]))
            {
                return false;
            }
        }

        return true;
    }

    // rom0: to rom9:, the PS2's own memory.
    private static bool IsRom(string value) =>
        value.StartsWith("rom", StringComparison.OrdinalIgnoreCase) && value.Length > 4 && char.IsAsciiDigit(value[3]) && value[4] == ':';

    // A device that holds files a launcher starts, and that LauncherConfigs.Place names: the hard disks, the memory cards
    // and their emulators, the hard disk's exFAT part, MX4SIO, the USB stick, the PSX's own memory.
    private static bool IsFileDevice(string value)
    {
        var colon = value.IndexOf(':', StringComparison.Ordinal);
        if (colon <= 0)
        {
            return false;
        }

        var device = value[..colon].ToLowerInvariant();
        return device is "hdd0" or "hdd1" or "mc0" or "mc1" or "mc?" or "mx4sio" or "xfrom"
            || Numbered(device, "mmce") || Numbered(device, "ata") || Numbered(device, "mass") || Numbered(device, "usb");

        // A device's name with nothing or one character after it: its number, ? for any, or PS2BBL's massX.
        static bool Numbered(string device, string name) => device.StartsWith(name, StringComparison.Ordinal) && device.Length <= name.Length + 1;
    }

    // A file on the hard disk in the PATH commands' form: hdd0:<partition>:pfs:/<path> and OSDMenu's hdd0:<partition>/<path>
    // as hdd0:<partition>/<path>; null for any other value.
    internal static string? HardDiskPath(string value)
    {
        if (!value.StartsWith("hdd0:", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var rest = value[5..];
        var end = rest.IndexOfAny([':', '/']);
        if (end <= 0)
        {
            return null;
        }

        var inner = rest[end] == '/' ? rest[end..]
            : rest[end..].StartsWith(":pfs:", StringComparison.OrdinalIgnoreCase) ? rest[(end + 5)..]
            : null;
        return inner is null ? null : "hdd0:" + rest[..end] + (inner.StartsWith('/') ? inner : "/" + inner);
    }

    /// <summary>
    /// The hard disk's partition a file is in, for a launcher's path or one in the PATH commands' form, as it is written there without
    /// the spaces before it, which the disk's driver skips; null for any other value.
    /// </summary>
    internal static string? PartitionOf(string value) => HardDiskPath(value) is { } path ? path[5..path.IndexOf('/', StringComparison.Ordinal)].TrimStart(' ') : null;

    /// <summary>Whether two paths on the hard disk name the same file in their partitions, whichever those are: the file and a copy of it.</summary>
    internal static bool SameFile(string one, string other, bool anyCase)
    {
        return Inner(one) is { } first && Inner(other) is { } second && IsAtOrUnder(first, second, anyCase) && IsAtOrUnder(second, first, anyCase);

        static string? Inner(string value) => HardDiskPath(value) is { } path ? "hdd0:" + path[path.IndexOf('/', StringComparison.Ordinal)..] : null;
    }

    // Paths compared as Loadout Bay names them, in any case.
    private static bool Same(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    // A file as the PATH commands name it: its device's root (hdd0:<partition>, mc0:/, mass0:/), the names under it, and
    // whether the device tells a name's case apart.
    private readonly record struct WirePath(string Root, string[] Parts, bool ExactCase);
}

/// <summary>A menu item or button that starts something from a partition (<see cref="MenuTargets.StartsFrom"/>).</summary>
internal sealed record MenuStart(string Launcher, string Item, bool Only, IReadOnlyList<string> Values);

/// <summary>What <see cref="MenuTargets.Named"/> finds a value to start.</summary>
internal enum TargetKind
{
    /// <summary>A value a launcher runs as a command, or a program in the PS2's own memory.</summary>
    Command,

    /// <summary>A launcher that shows its own menu.</summary>
    Launcher,

    /// <summary>An app in OPL's <c>APPS</c> on the hard disk.</summary>
    App,

    /// <summary>Any other file, on a device Loadout names.</summary>
    File,

    /// <summary>A value with no meaning of its own, shown as written.</summary>
    AsWritten,
}

/// <summary>A value's target in parts: what it is, its name in words, and for an app or a file its place ("on the hard disk"), else empty.</summary>
internal readonly record struct TargetName(TargetKind Kind, string Name, string Place);
