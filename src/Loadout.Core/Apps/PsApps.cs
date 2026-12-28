using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Loadout.Bay;
using Loadout.Persistence;

namespace Loadout.Apps;

/// <summary>A file in an app's folder on the PS2: its path, as the PATH commands take it, and its size in bytes.</summary>
public sealed record PsAppFile(string Path, long Size);

/// <summary>How Loadout tells which known app an app on the PS2 is.</summary>
public enum AppKnownBy
{
    /// <summary>It isn't a known app.</summary>
    NotKnown,

    /// <summary>
    /// By its ELF's SHA-256: a file Loadout downloaded, or one whose SHA-256 Loadout carries, such as OPL 1.1's. Only then
    /// is its version known.
    /// </summary>
    Hash,

    /// <summary>By its folder's name, such as <c>OPL-1.1</c>; its version isn't known.</summary>
    Folder,

    /// <summary>
    /// By its ELF's name, such as <c>OPNPS2LD.ELF</c>: the known app is the one an update puts in its place, and the copy
    /// on the PS2 may be any version of it, older or not.
    /// </summary>
    ElfName,

    /// <summary>
    /// By the GitHub project its <c>loadout.cfg</c> names, whose SHA-256 is no longer the ELF's: the copy is still that
    /// project's, but its version isn't known.
    /// </summary>
    Project,
}

/// <summary>
/// A launcher's settings file that names an app's ELF: the launcher's kind (as <see cref="BayLauncher.Kind"/>), the
/// file, and whether the launcher reads it. A PS2BBL file that another of PS2BBL's files comes before isn't read
/// (<see cref="LauncherConfigs"/>), but still counts: Loadout Bay's guard asks a yes for the ELF anyway.
/// </summary>
public sealed record AppLauncher(string Kind, string ConfigPath, bool IsRead)
{
    /// <summary>
    /// The launcher's name, such as "Free HDBoot" or "FreeMcBoot", from its settings file
    /// (<see cref="LauncherConfigs.LauncherName"/>); null when Loadout doesn't know it.
    /// </summary>
    public string? Name => LauncherConfigs.LauncherName(Kind, ConfigPath);

    /// <summary>The settings file's name, such as <c>FREEMCB.CNF</c>.</summary>
    public string FileName => LauncherConfigs.FileName(ConfigPath);

    /// <summary>Where the settings file is, in words: "on the hard disk", "on memory card 1", "on the USB stick".</summary>
    public string Place => LauncherConfigs.Place(ConfigPath);
}

/// <summary>Where the Loadout Bay that answers was started from (<see cref="BayConsoleInfo.BayPath"/>).</summary>
public enum BayPlace
{
    /// <summary>Loadout Bay doesn't say (one before 0.12.0-dev.43), or it was started from a disc or a PC.</summary>
    Unknown,

    /// <summary>OPL's <c>APPS/Loadout-Bay</c> on the hard disk: the copy OPL's Apps tab starts and Loadout keeps up to date.</summary>
    HardDisk,

    /// <summary>Another place on the hard disk, such as a file wLaunchELF started from <c>__common</c>.</summary>
    HardDiskElsewhere,

    /// <summary>The USB stick.</summary>
    UsbStick,

    /// <summary>A memory card.</summary>
    MemoryCard,
}

/// <summary>
/// An app in OPL's <c>APPS</c> folder on the PS2: its folder, the title and the ELF its <c>title.cfg</c> names (or that a
/// launcher starts, <see cref="LauncherOnly"/>), the bytes of everything in its folder, the ELF's SHA-256 (null when the
/// ELF isn't there, and for Loadout Bay), the known app it is and its version (null unless
/// Loadout knows the ELF by its SHA-256, see <see cref="KnownBy"/>; for Loadout Bay the one its file holds, where that was asked for), whether a backup of the ELF (<c>&lt;ELF&gt;.bak</c>)
/// is there to restore, whether it is Loadout Bay's own folder, and the launchers' settings files that name its ELF (see
/// <see cref="StartedByGuessed"/>).
/// </summary>
public sealed record PsApp(
    string Folder,
    string Title,
    string Boot,
    long Size,
    string? Sha256,
    KnownApp? Known,
    string? Version,
    bool HasBackup,
    bool IsLoadoutBay,
    IReadOnlyList<AppLauncher> StartedBy)
{
    /// <summary>The folder's path, such as <c>hdd0:+OPL/APPS/wLaunchELF</c>.</summary>
    public required string Path { get; init; }

    /// <summary>Every file in the folder and in its folders, <c>.bak</c> files too.</summary>
    public IReadOnlyList<PsAppFile> Files { get; init; } = [];

    /// <summary>How Loadout tells that the app is <see cref="Known"/>.</summary>
    public AppKnownBy KnownBy { get; init; }

    /// <summary>
    /// True for a folder that holds no <c>title.cfg</c> but the ELF's backup, as Loadout Bay leaves an app it removed
    /// whose ELF it kept: OPL's Apps tab doesn't list it, <see cref="Title"/> is the known app's name or the folder's,
    /// and restoring it puts the ELF and its <c>title.cfg</c> back.
    /// </summary>
    public bool IsRemoved { get; init; }

    /// <summary>
    /// True for a folder with no <c>title.cfg</c> whose ELF a launcher's menu starts, as Free HDBoot's starts the OPL in
    /// <c>APPS/OPL</c>: OPL's Apps tab doesn't list it, <see cref="Title"/> is the known app's name or the folder's, and
    /// Loadout never gives it a <c>title.cfg</c>, which would put it in OPL's Apps tab.
    /// </summary>
    public bool LauncherOnly { get; init; }

    /// <summary>
    /// True when a launcher starts the ELF but Loadout Bay didn't tell which one (one before 0.12.0-dev.43, or pairs
    /// that didn't fit in CONSOLE_INFO's text): <see cref="StartedBy"/> then lists every launcher found.
    /// </summary>
    public bool StartedByGuessed { get; init; }

    /// <summary>
    /// False for Loadout Bay and for an app a launcher starts (<see cref="StartedBy"/>): removing that would leave the
    /// launcher's entry starting nothing, so Loadout doesn't.
    /// </summary>
    public bool CanRemove => !IsLoadoutBay && StartedBy.Count == 0;

    /// <summary>The ELF's path, which a launcher's settings name when it starts the app.</summary>
    public string ElfPath => Path + "/" + Boot;

    /// <summary>
    /// What the copy's <c>loadout.cfg</c> says (<see cref="AppFollow"/>): how it follows its releases, and its release
    /// while the record's SHA-256 is the ELF's; null without one.
    /// </summary>
    public AppFollowRecord? Follow { get; init; }

    /// <summary>
    /// What the app's ELF holds as an OPL: the version inside it and its features' strings (<see cref="OplElf.Read"/>),
    /// which <see cref="OplVersion.Of"/> tells OPL by, read for every ELF whose bytes are read for its SHA-256, so an OPL
    /// under any name is told (Add an app → From a file… stores it as BOOT.ELF); null for a file without one version. <see cref="Version"/> stays the one Loadout knows
    /// by the SHA-256, which the Apps page's updates go by.
    /// </summary>
    public OplElfFacts? ElfFacts { get; init; }

    /// <summary>The <c>.bak</c> files Loadout Bay kept in the folder when it replaced or deleted a file.</summary>
    public IEnumerable<PsAppFile> Backups => Files.Where(file => file.Path.EndsWith(".bak", StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// The SHA-256s of ELFs read already, by path, size and the time Loadout Bay gives for the file, so that reading the
/// apps again doesn't read an ELF that didn't change, with what an ELF that may be OPL holds (<see
/// cref="PsApp.ElfFacts"/>), read for every ELF. A file without a time is always read. An ELF Loadout has just written (<see
/// cref="Written"/>) isn't read back either: the next read takes its SHA-256 while its size matches. One for each
/// console, used by one thing at a time (a page's reads and writes, one after another), not from two threads at once.
/// </summary>
public sealed class ElfHashCache
{
    private readonly Dictionary<(string Path, long Size, DateTime Modified), ElfRead> _known = [];
    private readonly Dictionary<string, (long Size, ElfRead Read)> _written = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Notes an ELF sent whole to <paramref name="path"/>, for the next read of the apps. It hashes the ELF and looks into
    /// it as an OPL, whatever its name (<see cref="OplElf.Read"/>, which may unpack it), so it is called off the UI thread.
    /// </summary>
    public void Written(string path, byte[] content)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(content);
        _written[path] = (content.LongLength, ElfRead.Of(content));
    }

    internal bool TryGet(string path, long size, DateTime? modified, out string sha256)
    {
        var found = TryRead(path, size, modified, out var read);
        sha256 = found ? read.Sha256 : string.Empty;
        return found;
    }

    internal bool TryRead(string path, long size, DateTime? modified, out ElfRead read)
    {
        if (_written.Remove(path, out var written) && written.Size == size)
        {
            read = written.Read;
            Add(path, size, modified, read);
            return true;
        }

        read = null!;
        return modified is { } time && _known.TryGetValue((path, size, time), out read!);
    }

    internal void Add(string path, long size, DateTime? modified, ElfRead read)
    {
        if (modified is { } time)
        {
            _known[(path, size, time)] = read;
        }
    }
}

/// <summary>
/// An ELF read: its SHA-256, and what it holds as an OPL (<see cref="OplElf.Read"/>, bounded for any file; null for a
/// file without one version).
/// </summary>
internal sealed record ElfRead(string Sha256, OplElfFacts? Facts)
{
    // As Loadout Bay's ELF holds its version, "v0.12.0" between two NULs, once in each since 0.11.2.
    private static readonly Regex BayVersions = new(@"\0v([0-9]+\.[0-9]+\.[0-9]+(?:-[0-9A-Za-z.]+)?)\0", RegexOptions.CultureInvariant);

    /// <summary>The version a Loadout Bay's ELF holds; null for one of any other program.</summary>
    public string? BayVersion { get; init; }

    /// <summary>What is told of Loadout Bay's own ELF: its version.</summary>
    public static ElfRead OfBay(byte[] content) => new(Convert.ToHexStringLower(SHA256.HashData(content)), null)
    {
        BayVersion = BayVersions.Matches(Encoding.Latin1.GetString(content)) is [var only] ? only.Groups[1].Value : null,
    };

    /// <summary>The ELF's SHA-256, and what it holds as an OPL.</summary>
    public static ElfRead Of(byte[] content) => new(Convert.ToHexStringLower(SHA256.HashData(content)), OplElf.Read(content));
}

/// <summary>Reads the apps in OPL's <c>APPS</c> folder on the PS2 through Loadout Bay.</summary>
public static class PsApps
{
    /// <summary>Loadout Bay's own folder in <c>APPS</c>, which only its update changes.</summary>
    public const string LoadoutBayFolder = "Loadout-Bay";

    // Deeper folders than this in an app are left out of its size.
    private const int MaxDepth = 8;

    /// <summary>
    /// OPL's <c>APPS</c> folder: at the root of OPL's partition when its name starts with <c>+</c>, else in its
    /// <c>OPL</c> folder, as OPL keeps its folders.
    /// </summary>
    /// <exception cref="AppRefusedException">The PS2 has no OPL partition, so no app can go there; its words are for the user, as the Apps page shows them.</exception>
    public static string AppsFolder(BayConsoleInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        if (info.OplPartition.Length == 0)
        {
            throw new AppRefusedException(AppsPage.NoHardDisk, needsBayEntry: false);
        }

        return "hdd0:" + info.OplPartition + (info.OplPartition.StartsWith('+') ? "/APPS" : "/OPL/APPS");
    }

    /// <summary>True for Loadout Bay's own folder, in any case.</summary>
    public static bool IsLoadoutBayFolder(string folder) => string.Equals(folder, LoadoutBayFolder, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Where the Loadout Bay that answers was started from: its file directly in <c>APPS/Loadout-Bay</c> in OPL's
    /// partition is <see cref="BayPlace.HardDisk"/>, any other file on the hard disk <see cref="BayPlace.HardDiskElsewhere"/>.
    /// </summary>
    public static BayPlace WhereBayRuns(BayConsoleInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        var path = info.BayPath;
        if (path is null)
        {
            return BayPlace.Unknown;
        }

        if (path.StartsWith("mass0:", StringComparison.OrdinalIgnoreCase))
        {
            return BayPlace.UsbStick;
        }

        if (path.StartsWith("mc0:", StringComparison.OrdinalIgnoreCase) || path.StartsWith("mc1:", StringComparison.OrdinalIgnoreCase))
        {
            return BayPlace.MemoryCard;
        }

        if (!path.StartsWith("hdd0:", StringComparison.OrdinalIgnoreCase))
        {
            return BayPlace.Unknown;
        }

        var folder = info.OplPartition.Length > 0 ? AppsFolder(info) + "/" + LoadoutBayFolder + "/" : null;
        return folder is not null && path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && path.IndexOf('/', folder.Length) < 0
            ? BayPlace.HardDisk
            : BayPlace.HardDiskElsewhere;
    }

    /// <summary>
    /// Every folder in <c>APPS</c> with a <c>title.cfg</c> that names a title and an ELF, as OPL's Apps tab lists them;
    /// every folder without one that holds an ELF a launcher starts (<see cref="PsApp.LauncherOnly"/>); and every other
    /// folder without one that holds an ELF's backup (<c>*.elf.bak</c>), as a removed app (<see cref="PsApp.IsRemoved"/>),
    /// by title. Each app's ELF is read to tell its SHA-256, which
    /// <paramref name="hashes"/> may know, as Loadout knows OPL 1.1's; with <paramref name="cache"/>, only when its size
    /// or time changed since it was last read. A copy whose <c>loadout.cfg</c> names a GitHub project and no app Loadout
    /// carries is that project's on any PC, named as this PC's <paramref name="followed"/> names it. None without OPL's
    /// partition or its <c>APPS</c> folder. With <paramref name="savedBay"/> Loadout Bay's own file tells its version too
    /// (<see cref="PsApp.Version"/>): it is another than the running one's where the new one couldn't be saved.
    /// </summary>
    public static async Task<IReadOnlyList<PsApp>> ReadAsync(
        LoadoutBayClient bay,
        BayConsoleInfo info,
        LoaderFileStore hashes,
        CancellationToken cancellationToken,
        ElfHashCache? cache = null,
        IReadOnlyList<FollowedApp>? followed = null,
        bool savedBay = false)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(hashes);
        if (info.OplPartition.Length == 0)
        {
            return [];
        }

        var apps = AppsFolder(info);
        IReadOnlyList<BayPathEntry> folders;
        try
        {
            folders = await bay.ListPathAsync(apps, cancellationToken).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusNotFound)
        {
            return [];
        }

        var found = new List<PsApp>();
        foreach (var folder in folders.Where(entry => entry.IsFolder))
        {
            if (await ReadAppAsync(bay, info, hashes, cache, followed, savedBay, apps + "/" + folder.Name, folder.Name, cancellationToken).ConfigureAwait(false) is { } app)
            {
                found.Add(app);
            }
        }

        return [.. found.OrderBy(app => app.Title, StringComparer.OrdinalIgnoreCase).ThenBy(app => app.Folder, StringComparer.Ordinal)];
    }

    /// <summary>Every file in an app's folder and in its folders, as <see cref="PsApp.Files"/> lists them.</summary>
    internal static async Task<IReadOnlyList<PsAppFile>> ListFilesAsync(LoadoutBayClient bay, string path, CancellationToken cancellationToken)
    {
        var files = new List<PsAppFile>();
        await ListAsync(bay, path, 0, files, cancellationToken).ConfigureAwait(false);
        return files;
    }

    private static async Task<PsApp?> ReadAppAsync(
        LoadoutBayClient bay,
        BayConsoleInfo info,
        LoaderFileStore hashes,
        ElfHashCache? cache,
        IReadOnlyList<FollowedApp>? followed,
        bool savedBay,
        string path,
        string folder,
        CancellationToken cancellationToken)
    {
        var files = new List<PsAppFile>();
        var times = new Dictionary<string, DateTime?>(StringComparer.Ordinal);
        await ListAsync(bay, path, 0, files, cancellationToken, times).ConfigureAwait(false);
        var isBay = IsLoadoutBayFolder(folder);
        var titleFile = path + "/" + AppTitleConfig.FileName;
        string? title = null;
        var launcherOnly = false;
        string boot;
        // Each file is read with the size its folder lists, so one that size takes one request, and one that reads short of it
        // is a read error (-EIO), never taken for the file (WholeFile). Such a file is that file unread, never the list's
        // failure, as PS2 Setup reads the apps first of all: a title.cfg's leaves the app out, as one that names no program;
        // an ELF's leaves it with no SHA-256, its part never hashed or kept in the cache; a loadout.cfg's leaves no record.
        if (files.FirstOrDefault(file => file.Path == titleFile) is { } titleListed)
        {
            (string Title, string Boot)? config;
            try
            {
                config = AppTitleConfig.Read(Encoding.UTF8.GetString(
                    await WholeFile.ReadAsync(bay, titleFile, titleListed.Size, cancellationToken).ConfigureAwait(false)));
            }
            catch (LoadoutBayException ex) when (ex.Status is BayWire.StatusNotFound or BayWire.StatusIo)
            {
                return null;
            }

            if (config is not { } named)
            {
                return null;
            }

            (title, boot) = named;
        }
        else if (!isBay && LaunchedElf(info, path, files) is { } launched)
        {
            boot = launched;
            launcherOnly = true;
        }
        else if (!isBay && RemovedElf(path, files) is { } removed)
        {
            boot = removed;
        }
        else
        {
            return null;
        }

        var elfPath = path + "/" + boot;
        var elf = files.FirstOrDefault(file => file.Path == elfPath)
            ?? files.FirstOrDefault(file => string.Equals(file.Path, elfPath, StringComparison.OrdinalIgnoreCase));
        string? sha256 = null;
        OplElfFacts? facts = null;
        if (!isBay && (title is not null || launcherOnly) && elf is not null)
        {
            // Every ELF is looked into for an OPL's version, as its bytes are read for its SHA-256 anyway: an OPL may be
            // under any name.
            var time = times.GetValueOrDefault(elf.Path);
            ElfRead? read;
            if (cache is not null && cache.TryRead(elf.Path, elf.Size, time, out var cached))
            {
                read = cached;
            }
            else
            {
                try
                {
                    read = ElfRead.Of(await WholeFile.ReadAsync(bay, elf.Path, elf.Size, cancellationToken).ConfigureAwait(false));
                    cache?.Add(elf.Path, elf.Size, time, read);
                }
                catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusIo)
                {
                    // Not read whole: no SHA-256, and nothing kept, so the next read reads it again.
                    read = null;
                }
            }

            sha256 = read?.Sha256;
            facts = read?.Facts;
        }

        var follow = isBay ? null : await FollowAsync(bay, path, files, cancellationToken).ConfigureAwait(false);
        var saved = isBay && savedBay && elf is not null ? await SavedBayAsync(bay, info, cache, elf, times.GetValueOrDefault(elf.Path), cancellationToken).ConfigureAwait(false) : null;
        var (known, knownBy, version) = isBay ? (null, AppKnownBy.NotKnown, saved) : Identify(hashes, sha256, folder, title ?? folder, boot, follow, followed);
        var (startedBy, guessed) = StartedBy(info, elfPath);
        return new PsApp(
            folder,
            title ?? known?.Name ?? folder,
            boot,
            files.Sum(file => file.Size),
            sha256,
            known,
            version,
            files.Any(file => string.Equals(file.Path, elfPath + ".bak", StringComparison.OrdinalIgnoreCase)),
            isBay,
            startedBy)
        {
            Path = path,
            Files = files,
            KnownBy = knownBy,
            IsRemoved = title is null && !launcherOnly,
            LauncherOnly = launcherOnly,
            StartedByGuessed = guessed,
            Follow = follow,
            ElfFacts = facts,
        };
    }

    // The version of Loadout Bay's own file. OPL or a launcher starts what is in it, so the one that runs is it; one Loadout started may run from memory only.
    // One that doesn't say where it was started from is older than any that can.
    private static async Task<string?> SavedBayAsync(LoadoutBayClient bay, BayConsoleInfo info, ElfHashCache? cache, PsAppFile elf, DateTime? time, CancellationToken cancellationToken)
    {
        if (info.BayPath is not { } running)
        {
            return null;
        }

        if (info.Start is BayStart.Opl or BayStart.Launcher && SamePath(running, elf.Path))
        {
            return bay.Hello.Version;
        }

        if (cache is not null && cache.TryRead(elf.Path, elf.Size, time, out var cached))
        {
            return cached.BayVersion;
        }

        try
        {
            var read = ElfRead.OfBay(await WholeFile.ReadAsync(bay, elf.Path, elf.Size, cancellationToken).ConfigureAwait(false));
            cache?.Add(elf.Path, elf.Size, time, read);
            return read.BayVersion;
        }
        catch (LoadoutBayException ex) when (ex.Status is BayWire.StatusNotFound or BayWire.StatusIo)
        {
            return null;
        }
    }

    // The copy's loadout.cfg, when it has one Loadout can read whole.
    private static async Task<AppFollowRecord?> FollowAsync(LoadoutBayClient bay, string path, List<PsAppFile> files, CancellationToken cancellationToken)
    {
        var file = path + "/" + AppFollow.FileName;
        if (files.FirstOrDefault(entry => string.Equals(entry.Path, file, StringComparison.OrdinalIgnoreCase)) is not { Size: > 0 and <= AppFollow.MaxBytes } found)
        {
            return null;
        }

        try
        {
            return AppFollow.Read(Encoding.UTF8.GetString(await WholeFile.ReadAsync(bay, found.Path, found.Size, cancellationToken).ConfigureAwait(false)));
        }
        catch (LoadoutBayException ex) when (ex.Status is BayWire.StatusNotFound or BayWire.StatusIo)
        {
            return null;
        }
    }

    // The launchers' settings files that name the ELF, as Loadout Bay pairs them. Without a pair for an ELF that a
    // launcher starts (a Loadout Bay before 0.12.0-dev.43, or pairs that didn't fit), every launcher found counts, as
    // they all did before: guessed.
    private static (IReadOnlyList<AppLauncher> Launchers, bool Guessed) StartedBy(BayConsoleInfo info, string elfPath)
    {
        var named = info.LaunchBy
            .Where(pair => SamePath(pair.TargetPath, elfPath))
            .Select(pair => pair.ConfigPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (named.Count > 0)
        {
            return ([.. named.Select(path => Started(info, info.Launchers.FirstOrDefault(launcher => SamePath(launcher.ConfigPath, path))
                ?? new BayLauncher("launcher", path)))], false);
        }

        if (!info.LaunchPaths.Any(launch => SamePath(launch, elfPath)))
        {
            return ([], false);
        }

        return ([.. info.Launchers.DefaultIfEmpty(new BayLauncher("launcher", string.Empty)).Select(launcher => Started(info, launcher))], true);
    }

    private static AppLauncher Started(BayConsoleInfo info, BayLauncher launcher) =>
        new(launcher.Kind, launcher.ConfigPath, LauncherConfigs.IsRead(info, launcher));

    // The known app an ELF is: by the SHA-256 Loadout remembers for a download or carries itself, or that the copy's
    // loadout.cfg names, which tells the version too, else by its folder's or its ELF's name. A loadout.cfg that names a
    // GitHub project and no app Loadout carries makes the copy that project's even when its SHA-256 is no longer the
    // ELF's (then its version isn't known), before any name, as the copy is still followed.
    private static (KnownApp? Known, AppKnownBy By, string? Version) Identify(
        LoaderFileStore hashes, string? sha256, string folder, string title, string boot, AppFollowRecord? follow, IReadOnlyList<FollowedApp>? followed)
    {
        var same = sha256 is not null && follow is not null && string.Equals(follow.Sha256, sha256, StringComparison.OrdinalIgnoreCase);
        if (sha256 is not null)
        {
            if (hashes.Find(sha256) is { } remembered && KnownApps.ForId(remembered.Loader) is { } downloaded)
            {
                return (downloaded, AppKnownBy.Hash, remembered.Version);
            }

            if (KnownApps.ForPinnedElf(sha256) is { } pinned)
            {
                return (pinned.App, AppKnownBy.Hash, pinned.Version);
            }

            if (same && follow is { AppId: { } id } && KnownApps.ForId(id) is { } recorded)
            {
                return (recorded, AppKnownBy.Hash, follow.Version);
            }
        }

        if (follow is { AppId: null } project && !KnownApps.All.Any(known => string.Equals(known.Repository, project.Repository, StringComparison.OrdinalIgnoreCase)))
        {
            var app = FollowedApps.ForCopy(project, title, followed);
            return same ? (app, AppKnownBy.Hash, project.Version) : (app, AppKnownBy.Project, null);
        }

        return KnownApps.For(folder, boot) is { } named ? (named.App, named.By, null) : (null, AppKnownBy.NotKnown, null);
    }

    // The ELF in a folder without a title.cfg that a launcher starts, by CONSOLE_INFO's launch targets (with a Loadout
    // Bay that doesn't pair them with settings files, every target): a file in the folder itself, named *.elf. The first
    // by name when there are several. An ELF that is missing while its backup (<name>.elf.bak) is there counts too, as
    // when a power cut came between the two renames of a replace: the folder stays the launcher's. A target in a partition
    // OPL left tells of the same file in the one it uses: that one starts it once Finish on the Files tab is done, and
    // the program is there meanwhile.
    private static string? LaunchedElf(BayConsoleInfo info, string path, List<PsAppFile> files)
    {
        var targets = info.LaunchPaths.Concat(info.LaunchBy.Select(pair => pair.TargetPath)).ToList();
        targets.AddRange([.. info.OplLeft.Select(left => "hdd0:" + left.Name + "/").SelectMany(old =>
            targets.Where(target => target.StartsWith(old, StringComparison.OrdinalIgnoreCase)).Select(target => "hdd0:" + info.OplPartition + "/" + target[old.Length..]))]);
        return files
            .Where(file => file.Path.Length > path.Length + 1 && file.Path.IndexOf('/', path.Length + 1) < 0)
            .Select(file => file.Path.EndsWith(".elf.bak", StringComparison.OrdinalIgnoreCase) ? file.Path[..^4] : file.Path)
            .Where(elf => targets.Any(target => SamePath(target, elf)))
            .Select(elf => elf[(path.Length + 1)..])
            .Where(name => name.EndsWith(".elf", StringComparison.OrdinalIgnoreCase) && BayWire.IsPathName(name))
            .Order(StringComparer.Ordinal)
            .FirstOrDefault();
    }

    // The ELF a folder without a title.cfg held, told by its backup in the folder itself (<name>.elf.bak): what Loadout
    // Bay keeps when it deletes an ELF a launcher might start, counted only when the ELF itself is missing (an updated
    // app keeps its backup beside its ELF). The first by name when there are several.
    private static string? RemovedElf(string path, List<PsAppFile> files) =>
        files
            .Where(file => file.Path.Length > path.Length + 1 && file.Path.IndexOf('/', path.Length + 1) < 0)
            .Select(file => file.Path[(path.Length + 1)..])
            .Where(name => name.EndsWith(".elf.bak", StringComparison.OrdinalIgnoreCase) && BayWire.IsPathName(name[..^4]))
            .Select(name => name[..^4])
            .Where(name => !files.Any(file => string.Equals(file.Path, path + "/" + name, StringComparison.OrdinalIgnoreCase)))
            .Order(StringComparer.Ordinal)
            .FirstOrDefault();

    private static async Task ListAsync(
        LoadoutBayClient bay, string folder, int depth, List<PsAppFile> files, CancellationToken cancellationToken, Dictionary<string, DateTime?>? times = null)
    {
        foreach (var entry in await bay.ListPathAsync(folder, cancellationToken).ConfigureAwait(false))
        {
            var path = folder + "/" + entry.Name;
            if (!entry.IsFolder)
            {
                files.Add(new PsAppFile(path, entry.Size));
                times?.TryAdd(path, entry.Modified);
            }
            else if (depth < MaxDepth && BayWire.IsPath(path))
            {
                await ListAsync(bay, path, depth + 1, files, cancellationToken, times).ConfigureAwait(false);
            }
        }
    }

    // The launchers' paths come in the PATH commands' form; the guard matches names in any case.
    private static bool SamePath(string launch, string path) => string.Equals(launch.TrimEnd('/'), path, StringComparison.OrdinalIgnoreCase);
}
