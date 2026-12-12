using Loadout.Apps;
using Loadout.Bay;
using Loadout.Setup;
using static Loadout.Apps.LauncherNames;

namespace Loadout.Cards;

/// <summary>What a card is, which decides the rules that apply to it (<see cref="CardRules"/>).</summary>
public enum CardKind
{
    /// <summary>A memory card in one of the PS2's slots, changed through Loadout Bay.</summary>
    Ps2Slot,

    /// <summary>OPL's game card (a VMC) on the PS2's hard disk.</summary>
    OplOnHdd,

    /// <summary>OPL's game card on a USB stick or SD card on this PC.</summary>
    OplOnDrive,

    /// <summary>A PCSX2 memory card file.</summary>
    Pcsx2File,

    /// <summary>A PCSX2 folder memory card.</summary>
    Pcsx2Folder,

    /// <summary>A whole-card backup on this PC.</summary>
    WholeBackup,
}

/// <summary>
/// What the rules (<see cref="CardRules"/>) know of a card: its kind and slot (0 for memory card 1, 1 for memory card 2;
/// null off the PS2), its top folders with their files' names and the files at its root (names as the card holds them, a
/// byte a character), the files on it a launcher starts (<see cref="LaunchPaths"/>, such as <c>BOOT/BOOT.ELF</c>) and the
/// drivers a launcher's settings load from it (<see cref="LockedPaths"/>, such as <c>DRV/USBD.IRX</c>), both relative to
/// the card's root, the launchers found on it by their files' names ("FreeMcBoot", "PS2BBL", "OSDMenu", "OpenTuna",
/// "FunTuna", "FortuNa"), and whether it holds a FreeMcBoot multi-install.
/// </summary>
public sealed record CardFacts(
    CardKind Kind,
    int? Slot,
    IReadOnlyDictionary<string, IReadOnlyList<string>> TopFolders,
    IReadOnlyList<string> RootFiles,
    IReadOnlyList<string> LaunchPaths,
    IReadOnlyList<string> LockedPaths,
    IReadOnlyList<string> Launchers,
    bool MultiInstall)
{
    /// <summary>
    /// What Loadout Bay's guard answers for a card's BOOT on a card with a system-update folder (guard.c's ancestor_class,
    /// CARD_BOOT_FILE: DEV1 modchips and LoadBOOTer may start BOOT/BOOT.ELF there), which <see cref="OfImage"/> mirrors.
    /// </summary>
    internal const string SystemUpdateBoot = "The PS2 can start from a file inside this folder on this memory card.";

    // The name a launcher's settings file goes by when Loadout can't tell the launcher.
    private const string SomeLauncher = "A launcher";

    // The launchers' settings files a card may hold, relative to its root ("" for the root itself), in the order
    // LauncherFilesOn names them, each with its launcher: Loadout Bay's setup.c card_files, and PS2BBL.INI at the root.
    private static readonly (string Folder, string Name, string Launcher)[] SettingsFiles =
    [
        ("SYS-CONF", "FREEMCB.CNF", FreeMcBoot),
        ("SYS-CONF", "FREEHDB.CNF", "Free HDBoot"),
        ("SYS-CONF", "OSDMENU.CNF", OsdMenu),
        ("SYS-CONF", "PS2BBL.INI", Ps2bbl),
        (string.Empty, "PS2BBL.INI", Ps2bbl),
        ("PS2BBL", "CONFIG.INI", Ps2bbl),
        ("BOOT", "CONFIG.INI", Ps2bbl),
        ("BOOT", "FUNTUNA.CNF", FunTuna),
    ];

    /// <summary>
    /// True when Loadout Bay couldn't read a launcher's settings file (<see cref="BayConsoleInfo.ConfigUnparsed"/>), so it
    /// puts no program or driver on a memory card in the PS2; false off the PS2.
    /// </summary>
    public bool ConfigUnparsed { get; init; }

    /// <summary>
    /// The top folders Loadout Bay's guard never lets change, each with the guard's reason: on a memory card in the PS2,
    /// filled by the card's reader from PATH_CLASS; on a card image, BOOT where a system-update folder is
    /// (<see cref="SystemUpdateBoot"/>), as the guard would answer on a memory card.
    /// </summary>
    public IReadOnlyDictionary<string, string> GuardNever { get; init; } = new Dictionary<string, string>();

    /// <summary>The launcher whose settings name each of <see cref="LaunchPaths"/> ("FreeMcBoot"), where Loadout can tell.</summary>
    public IReadOnlyDictionary<string, string> LaunchedBy { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The launchers' settings files on the card, relative to its root, each with its launcher's name ("PS2BBL", or "A
    /// launcher" when Loadout can't tell): those <see cref="LauncherFilesOn"/> finds, and on a memory card in the PS2 those
    /// CONSOLE_INFO names on it.
    /// </summary>
    public IReadOnlyDictionary<string, string> LauncherSettings { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>The room each top folder takes, in KB (<see cref="CardRoom"/>), where the card's reader knows it.</summary>
    public IReadOnlyDictionary<string, int> FolderKb { get; init; } = new Dictionary<string, int>();

    /// <summary>
    /// The facts of the memory card in <paramref name="slot"/> of the PS2 <paramref name="ps2"/> holds, with the top folders
    /// and root files its reader listed: the files CONSOLE_INFO says a launcher starts from it (an <c>mc?:</c> path on both
    /// cards), with the launcher whose settings name each; the drivers the launchers' settings files the read found load from
    /// it (CONSOLE_INFO has no line for them; <c>mc?:</c> on both cards); the launchers' settings files on it, found by name
    /// and named by CONSOLE_INFO; the launchers found on it, by its files and by CONSOLE_INFO's settings files on it; a
    /// multi-install by its record, on the card or among Loadout Bay's markers; and whether Loadout Bay could read the
    /// launchers' settings.
    /// </summary>
    public static CardFacts OfPs2Slot(int slot, SetupSnapshot ps2, IReadOnlyDictionary<string, IReadOnlyList<string>> topFolders, IReadOnlyList<string> rootFiles)
    {
        ArgumentNullException.ThrowIfNull(ps2);
        ArgumentNullException.ThrowIfNull(topFolders);
        ArgumentNullException.ThrowIfNull(rootFiles);
        if (slot is not (0 or 1))
        {
            throw new ArgumentOutOfRangeException(nameof(slot), slot, "A memory card slot is 0 or 1.");
        }

        var device = slot == 0 ? "mc0:" : "mc1:";
        var info = ps2.Info;
        var launchPaths = info.LaunchPaths.Select(path => OnCard(path, [device])).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var launchedBy = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in info.LaunchBy)
        {
            if (OnCard(pair.TargetPath, [device]) is { } path && LauncherOf(info, pair.ConfigPath) is { } launcher)
            {
                launchedBy.TryAdd(path, launcher);
            }
        }

        // From a Loadout Bay that names no pairs, a PS2 with one launcher's settings: that launcher's.
        if (info.LaunchBy.Count == 0 && info.Launchers.Select(each => LauncherOf(info, each.ConfigPath)).Distinct().ToList() is [{ } only])
        {
            launchPaths.ForEach(path => launchedBy.TryAdd(path, only));
        }

        var drivers = info.Launchers
            .SelectMany(launcher => ps2.File(launcher.ConfigPath).Content is { } content ? MenuTargets.GuardDrivers(content) : [])
            .SelectMany(MenuTargets.GuardTargets)
            .OfType<string>()
            .Select(path => OnCard(path, [device]))
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var settings = SettingsOn(topFolders, rootFiles);
        foreach (var launcher in info.Launchers)
        {
            if (OnCard(launcher.ConfigPath, [device]) is { } path)
            {
                settings.TryAdd(path, LauncherConfigs.LauncherName(launcher.Kind, launcher.ConfigPath) ?? SomeLauncher);
            }
        }

        var multiInstall = HasMultiInstallRecord(topFolders)
            || info.Markers.Any(marker => marker.StartsWith(device + "/", StringComparison.OrdinalIgnoreCase) && IsMultiInstallRecord(marker));
        var named = info.Launchers
            .Where(launcher => launcher.ConfigPath.StartsWith(device, StringComparison.OrdinalIgnoreCase))
            .Select(launcher => LauncherConfigs.LauncherName(launcher.Kind, launcher.ConfigPath))
            .OfType<string>();
        return new CardFacts(CardKind.Ps2Slot, slot, topFolders, rootFiles, launchPaths, drivers, Found(topFolders, rootFiles, multiInstall, named), multiInstall)
        {
            ConfigUnparsed = info.ConfigUnparsed,
            LaunchedBy = launchedBy,
            LauncherSettings = settings,
        };
    }

    /// <summary>
    /// The facts of a card image of <paramref name="kind"/> (not a memory card in the PS2), from its top folders and root
    /// files, and the bytes of its launchers' settings files (<paramref name="launcherFiles"/>, by the paths
    /// <see cref="LauncherFilesOn"/> names, read by the caller): the files they start and the drivers they load from a
    /// memory card (<c>mc0:</c>, <c>mc1:</c> or <c>mc?:</c>, all this card), as Loadout Bay's guard reads them; the
    /// launchers' settings files and the launchers found on it; a multi-install by <paramref name="multiInstall"/> (the
    /// card's check) or its record; and, with a system-update folder on it, BOOT as the guard never lets it change on a
    /// memory card (<see cref="GuardNever"/>).
    /// </summary>
    public static CardFacts OfImage(
        CardKind kind,
        IReadOnlyDictionary<string, IReadOnlyList<string>> topFolders,
        IReadOnlyList<string> rootFiles,
        IReadOnlyDictionary<string, byte[]> launcherFiles,
        bool multiInstall)
    {
        ArgumentNullException.ThrowIfNull(topFolders);
        ArgumentNullException.ThrowIfNull(rootFiles);
        ArgumentNullException.ThrowIfNull(launcherFiles);
        if (kind == CardKind.Ps2Slot)
        {
            throw new ArgumentException("A memory card in the PS2 takes its facts from the PS2's setup (OfPs2Slot).", nameof(kind));
        }

        string[] cards = ["mc0:", "mc1:"];
        var launchPaths = new List<string>();
        var drivers = new List<string>();
        var launchedBy = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (file, content) in launcherFiles)
        {
            var launcher = LauncherOfFile(file);
            foreach (var path in MenuTargets.GuardValues(content).SelectMany(MenuTargets.GuardTargets).OfType<string>().Select(target => OnCard(target, cards)).OfType<string>())
            {
                launchPaths.Add(path);
                if (launcher is not null)
                {
                    launchedBy.TryAdd(path, launcher);
                }
            }

            drivers.AddRange(MenuTargets.GuardDrivers(content).SelectMany(MenuTargets.GuardTargets).OfType<string>().Select(target => OnCard(target, cards)).OfType<string>());
        }

        // Loadout Bay's guard: on a card with a system-update folder, BOOT holds the BOOT.ELF it may start, a BOOT not yet
        // there too.
        var guardNever = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (topFolders.Keys.Any(folder => CardRules.NameIs(folder, "B?EXEC-SYSTEM")))
        {
            foreach (var boot in topFolders.Keys.Where(folder => CardRules.NameIs(folder, "BOOT")).Append("BOOT"))
            {
                guardNever.TryAdd(boot, SystemUpdateBoot);
            }
        }

        var multi = multiInstall || HasMultiInstallRecord(topFolders);
        return new CardFacts(
            kind,
            null,
            topFolders,
            rootFiles,
            [.. launchPaths.Distinct(StringComparer.OrdinalIgnoreCase)],
            [.. drivers.Distinct(StringComparer.OrdinalIgnoreCase)],
            Found(topFolders, rootFiles, multi, []),
            multi)
        {
            GuardNever = guardNever,
            LaunchedBy = launchedBy,
            LauncherSettings = SettingsOn(topFolders, rootFiles),
        };
    }

    /// <summary>
    /// The launchers' settings files on a card, relative to its root and in the card's own case, for the caller to read
    /// for <see cref="OfImage"/>: <c>SYS-CONF/FREEMCB.CNF</c>, <c>SYS-CONF/FREEHDB.CNF</c>, <c>SYS-CONF/OSDMENU.CNF</c>,
    /// <c>SYS-CONF/PS2BBL.INI</c>, <c>PS2BBL.INI</c>, <c>PS2BBL/CONFIG.INI</c>, <c>BOOT/CONFIG.INI</c> and
    /// <c>BOOT/FUNTUNA.CNF</c>, in that order, those found, their names in any case.
    /// </summary>
    public static IReadOnlyList<string> LauncherFilesOn(IReadOnlyDictionary<string, IReadOnlyList<string>> topFolders, IReadOnlyList<string> rootFiles)
    {
        ArgumentNullException.ThrowIfNull(topFolders);
        ArgumentNullException.ThrowIfNull(rootFiles);
        var found = new List<string>();
        foreach (var (folder, name, _) in SettingsFiles)
        {
            if (folder.Length == 0)
            {
                found.AddRange(rootFiles.Where(file => Same(file, name)));
                continue;
            }

            foreach (var (top, files) in topFolders.Where(pair => Same(pair.Key, folder)))
            {
                found.AddRange(files.Where(file => Same(file, name)).Select(file => top + "/" + file));
            }
        }

        return found;
    }

    // The launchers' settings files a card holds by their names, each with its launcher.
    private static Dictionary<string, string> SettingsOn(IReadOnlyDictionary<string, IReadOnlyList<string>> topFolders, IReadOnlyList<string> rootFiles)
    {
        var settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in LauncherFilesOn(topFolders, rootFiles))
        {
            settings.TryAdd(file, LauncherOfFile(file) ?? SomeLauncher);
        }

        return settings;
    }

    // A path in the PATH commands' form (mc0:/DRV/USBD.IRX, or a launcher's mc?:/...) relative to the root of a card it is
    // on by one of devices; null for one on another device, or the root itself.
    private static string? OnCard(string path, string[] devices)
    {
        var device = devices.Append("mc?:").FirstOrDefault(each => path.StartsWith(each, StringComparison.OrdinalIgnoreCase));
        var inner = device is null ? string.Empty : path[device.Length..].TrimStart('/');
        return inner.Length > 0 ? inner : null;
    }

    // The launcher a settings file CONSOLE_INFO names belongs to.
    private static string? LauncherOf(BayConsoleInfo info, string configPath) =>
        info.Launchers.FirstOrDefault(launcher => Same(launcher.ConfigPath, configPath)) is { } found
            ? LauncherConfigs.LauncherName(found.Kind, found.ConfigPath)
            : null;

    // The launcher a settings file on a card belongs to, by its place.
    private static string? LauncherOfFile(string file)
    {
        var slash = file.IndexOf('/', StringComparison.Ordinal);
        var (folder, name) = slash < 0 ? (string.Empty, file) : (file[..slash], file[(slash + 1)..]);
        return SettingsFiles.Where(each => Same(each.Folder, folder) && Same(each.Name, name)).Select(each => each.Launcher).FirstOrDefault();
    }

    // The launchers found on a card by its files' names (and a multi-install's FreeMcBoot, and those settings found on it
    // name), each once, in the order of the names' list.
    private static List<string> Found(
        IReadOnlyDictionary<string, IReadOnlyList<string>> topFolders, IReadOnlyList<string> rootFiles, bool multiInstall, IEnumerable<string> settings)
    {
        bool In(string folder, params string[] names) =>
            topFolders.Any(pair => CardRules.NameIs(pair.Key, folder) && pair.Value.Any(file => names.Any(name => CardRules.NameIs(file, name))));
        bool Folder(string name) => topFolders.Keys.Any(top => CardRules.NameIs(top, name));
        var named = settings.ToHashSet(StringComparer.Ordinal);
        var found = new List<string>();
        void Add(string launcher, bool there)
        {
            if (there || named.Contains(launcher))
            {
                found.Add(launcher);
            }
        }

        Add(FreeMcBoot, multiInstall || In("SYS-CONF", "FREEMCB.CNF"));
        Add(Ps2bbl, In("SYS-CONF", "PS2BBL.INI") || rootFiles.Any(file => CardRules.NameIs(file, "PS2BBL.INI")) || Folder("PS2BBL") || In("BOOT", "CONFIG.INI"));
        Add(OsdMenu, In("SYS-CONF", "OSDMENU.CNF", "osdsys.bin"));
        Add(OpenTuna, Folder("OPENTUNA") || Folder("BXEXEC-OPENTUNA"));
        Add(FunTuna, Folder("BXEXEC-FUNTUNA") || In("BOOT", "FUNTUNA.CNF"));
        Add(FortuNa, Folder("FORTUNA"));
        return found;
    }

    // FreeMcBoot's multi-install records in SYS-CONF (Loadout Bay's setup.c: FMCBUINST.dat, uninstall.dat).
    private static bool HasMultiInstallRecord(IReadOnlyDictionary<string, IReadOnlyList<string>> topFolders) =>
        topFolders.Any(pair => CardRules.NameIs(pair.Key, "SYS-CONF") && pair.Value.Any(file => CardRules.NameIs(file, "FMCBUINST.dat") || CardRules.NameIs(file, "uninstall.dat")));

    private static bool Same(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);
}
