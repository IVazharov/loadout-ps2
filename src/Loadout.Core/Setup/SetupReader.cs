using Loadout.Apps;
using Loadout.Bay;
using Loadout.Persistence;
using Loadout.Updates;

namespace Loadout.Setup;

/// <summary>
/// The one read of the PS2's setup that PS2 Setup's tabs share (<see cref="SetupSnapshot"/>): CONSOLE_INFO, the apps,
/// both memory cards and the USB stick, OPL's settings files wherever OPL may read them, and the launchers' settings
/// files, each with whether its backup is beside it and how Loadout Bay's guard judges changing it.
/// </summary>
public static class SetupReader
{
    /// <summary>
    /// The oldest Loadout Bay PS2 Setup works with: the first whose guard asks a yes before OPL's settings on the USB
    /// stick change and keeps their backup.
    /// </summary>
    public const string MinBayVersion = "0.12.0-dev.70";

    private const string Card1Root = "mc0:/";

    private const string Card2Root = "mc1:/";

    private const string StickRoot = "mass0:/";

    // OPL's legacy network file, and where OPL looks for it on a memory card.
    internal const string IpConfigName = "IPCONFIG.DAT";

    internal const string IpConfigInCard = "SYS-CONF/" + IpConfigName;

    // OPL's settings files in each of its folders, in the order they are read.
    private static readonly string[] OplFileNames = ["conf_opl.cfg", "conf_network.cfg"];

    /// <summary>True for a Loadout Bay older than <see cref="MinBayVersion"/>, which PS2 Setup doesn't use.</summary>
    public static bool TooOld(BayHello hello) => BayVersions.IsOlder(hello, MinBayVersion);

    /// <summary>
    /// The folders OPL may read its settings from, as OPL looks in them: <c>OPL</c> on memory card 1 and 2, the USB stick's
    /// root, and on the hard disk the folder <see cref="SetupSnapshot.HardDiskOplFolder"/> names, when OPL has a partition.
    /// </summary>
    public static IReadOnlyList<string> OplFolders(BayConsoleInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        return HardDiskOplFolder(info) is { } disk ? [Card1Root + "OPL", Card2Root + "OPL", StickRoot, disk] : [Card1Root + "OPL", Card2Root + "OPL", StickRoot];
    }

    /// <summary>
    /// The <c>IPCONFIG.DAT</c> files OPL may take the PS2's address from when it reads no <c>conf_network.cfg</c>
    /// (src/config.c configInit and configReadLegacyIP, at tag v1.1.0 and commit b3a2199): <c>SYS-CONF/IPCONFIG.DAT</c>
    /// on memory card 1 and 2 (OPL starts with <c>mc?:SYS-CONF/IPCONFIG.DAT</c>, on the card it picks for its
    /// settings), and <c>IPCONFIG.DAT</c> in the folder of each other device's <c>conf_opl.cfg</c> (<c>%s/IPCONFIG.DAT</c>
    /// after OPL's prefix there): the USB stick's root (<c>mass0:</c>, bdmsupport.c bdmFindPartition) and, with OPL's
    /// partition, <see cref="SetupSnapshot.HardDiskOplFolder"/> (opl.c's <c>pfs0:</c>, or hddsupport.c's
    /// <c>pfs0:OPL/</c> in <c>__common</c>). Loadout only reads them.
    /// </summary>
    public static IReadOnlyList<string> IpConfigFiles(BayConsoleInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        string[] files = [Card1Root + IpConfigInCard, Card2Root + IpConfigInCard, StickRoot + IpConfigName];
        return HardDiskOplFolder(info) is { } disk ? [.. files, disk + "/" + IpConfigName] : files;
    }

    /// <summary>
    /// Reads the PS2's setup through <paramref name="bay"/>, in this order: CONSOLE_INFO (without <see cref="BayConsoleInfo.BayPath"/>
    /// where that file isn't there any more, asked once the devices are known); the apps (none without OPL's
    /// partition); CARD_INFO (<see cref="SetupSnapshot.CardSlots"/>, none when it fails with a status); the roots of memory
    /// card 1 and 2 and of the USB stick (a card or stick that isn't in is no error); in each of <see cref="OplFolders"/>
    /// on a device that is in, <c>conf_opl.cfg</c> and <c>conf_network.cfg</c>; each of <see cref="IpConfigFiles"/> on a
    /// device that is in; and every launcher's settings file CONSOLE_INFO names. Each file's folder is listed once, for
    /// whether it, its backup and its <c>.part</c> are there, and each settings file is judged by the guard (PATH_CLASS),
    /// there or not; an <c>IPCONFIG.DAT</c>, which Loadout only reads, isn't. A file Loadout Bay fails to read gets its
    /// message as <see cref="SetupFile.Error"/> and the read goes on, so one tab's file never fails the other tab. A
    /// failure on this PC's side (the connection lost, no answer), and the guard not answering, fail the read. The folders
    /// it listed go with the snapshot (<see cref="SetupSnapshot.Listings"/>).
    /// </summary>
    public static async Task<SetupSnapshot> ReadAsync(
        LoadoutBayClient bay,
        string host,
        LoaderFileStore hashes,
        CancellationToken cancellationToken,
        ElfHashCache? cache = null,
        IReadOnlyList<FollowedApp>? followed = null)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ArgumentNullException.ThrowIfNull(hashes);
        var read = SetupRead.On(bay.Id);
        var info = await bay.GetConsoleInfoAsync(cancellationToken).ConfigureAwait(false);
        var apps = info.OplPartition.Length > 0
            ? await PsApps.ReadAsync(bay, info, hashes, cancellationToken, cache, followed).ConfigureAwait(false)
            : [];

        var slots = await CardSlotsAsync(bay, cancellationToken).ConfigureAwait(false);
        var listings = new Dictionary<string, Listing>(StringComparer.OrdinalIgnoreCase);
        var card1 = await DeviceAsync(bay, Card1Root, listings, cancellationToken).ConfigureAwait(false);
        var card2 = await DeviceAsync(bay, Card2Root, listings, cancellationToken).ConfigureAwait(false);
        var stick = await DeviceAsync(bay, StickRoot, listings, cancellationToken).ConfigureAwait(false);
        var card1Opl = card1 && HasOplFolder(listings[Card1Root]);
        var card2Opl = card2 && HasOplFolder(listings[Card2Root]);
        if (card1 && !card1Opl)
        {
            listings[Card1Root + "OPL"] = Listing.NotThere;
        }

        if (card2 && !card2Opl)
        {
            listings[Card2Root + "OPL"] = Listing.NotThere;
        }

        bool IsIn(string path) =>
            path.StartsWith(Card1Root, StringComparison.OrdinalIgnoreCase) ? card1
            : path.StartsWith(Card2Root, StringComparison.OrdinalIgnoreCase) ? card2
            : !path.StartsWith(StickRoot, StringComparison.OrdinalIgnoreCase) || stick;

        // Loadout Bay names the file it was started from out of its memory. Where that went, no way to start Loadout Bay goes by it: not
        // in the Start-up menu's Save, nor where a memory card is formatted. One on a device that is out, or that can't be looked at, stays.
        if (info.BayPath is { } started && BayWire.IsPath(started) && IsIn(started) && await IsGoneAsync(bay, started, cancellationToken).ConfigureAwait(false))
        {
            info = info with { BayPath = null };
        }

        var files = new Dictionary<string, SetupFile>(StringComparer.OrdinalIgnoreCase);
        var onlyRead = IpConfigFiles(info).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in SettingsPaths(info).Where(IsIn))
        {
            if (!files.ContainsKey(path))
            {
                files[path] = await FileAsync(bay, path, listings, !onlyRead.Contains(path), cancellationToken).ConfigureAwait(false);
            }
        }

        return new SetupSnapshot(host, bay.Hello.Version, info, apps, card1, card2, card1Opl, card2Opl, stick, files)
        {
            Listings = listings.Where(listing => listing.Value.Error is null)
                .ToDictionary(listing => listing.Key, listing => listing.Value.Entries, StringComparer.OrdinalIgnoreCase),
            CardSlots = slots,
            Read = read,
        };
    }

    private static async Task<bool> IsGoneAsync(LoadoutBayClient bay, string path, CancellationToken cancellationToken)
    {
        try
        {
            await bay.CountTreeAsync(path, null, cancellationToken).ConfigureAwait(false);
            return false;
        }
        catch (LoadoutBayException ex) when (ex.Status != 0)
        {
            return ex.Status is BayWire.StatusNotFound or BayWire.StatusBadOplPartition;
        }
    }

    // CARD_INFO: what is in each memory card slot. A Loadout Bay without it (-ENOSYS), one whose look at a slot failed
    // (-EIO, which fails both), one that is busy, and a reply Loadout can't read give none, and the read goes on: the
    // slots' listings still say which cards can be used. Only a lost connection fails the read.
    private static async Task<IReadOnlyList<BayCardSlot>?> CardSlotsAsync(LoadoutBayClient bay, CancellationToken cancellationToken)
    {
        try
        {
            return await bay.GetCardInfoAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (ex.Status != 0 || ex.InnerException is InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>
    /// Every file the read looks at, on every device, in the order it reads them: <c>conf_opl.cfg</c> and
    /// <c>conf_network.cfg</c> in each of <see cref="OplFolders"/>, each of <see cref="IpConfigFiles"/>, then each
    /// launcher's settings file CONSOLE_INFO names. The read takes those on a device that is in; a save's second read
    /// (<see cref="SetupSaver.SaveAsync"/>) takes them too.
    /// </summary>
    internal static IEnumerable<string> SettingsPaths(BayConsoleInfo info) =>
        OplFolders(info).SelectMany(folder => OplFileNames.Select(name => Join(folder, name)))
            .Concat(IpConfigFiles(info))
            .Concat(info.Launchers.Select(launcher => launcher.ConfigPath));

    /// <summary>Where OPL keeps its settings on the hard disk (<see cref="SetupSnapshot.HardDiskOplFolder"/>).</summary>
    internal static string? HardDiskOplFolder(BayConsoleInfo info) =>
        info.OplPartition.Length == 0 ? null
        : info.OplPartition.StartsWith('+') ? "hdd0:" + info.OplPartition
        : "hdd0:" + info.OplPartition + "/OPL";

    // Lists a card's or the stick's root: false when Loadout Bay finds no card or stick there.
    private static async Task<bool> DeviceAsync(LoadoutBayClient bay, string root, Dictionary<string, Listing> listings, CancellationToken cancellationToken)
    {
        try
        {
            listings[root] = new Listing(await bay.ListPathAsync(root, cancellationToken).ConfigureAwait(false), null);
            return true;
        }
        catch (LoadoutBayException ex) when (ex.Status is BayWire.StatusNotFound or BayWire.StatusNoDevice or BayWire.StatusIo)
        {
            return false;
        }
    }

    // OPL's folder on a memory card, named as OPL names it: a card's names are told apart by case.
    private static bool HasOplFolder(Listing root) =>
        root.Entries?.Any(entry => entry.IsFolder && string.Equals(entry.Name, "OPL", StringComparison.Ordinal)) == true;

    // A file as its folder's listing shows it, read when it is there; judged by the guard when Loadout may change it.
    private static async Task<SetupFile> FileAsync(
        LoadoutBayClient bay, string path, Dictionary<string, Listing> listings, bool judged, CancellationToken cancellationToken)
    {
        var slash = path.LastIndexOf('/');
        var folder = path[..slash].EndsWith(':') ? path[..(slash + 1)] : path[..slash];
        var name = path[(slash + 1)..];
        if (!listings.TryGetValue(folder, out var listing))
        {
            listing = await ListAsync(bay, folder, cancellationToken).ConfigureAwait(false);
            listings[folder] = listing;
        }

        // The stick's FAT finds a name in any case; the cards and the hard disk only in its own.
        var comparison = path.StartsWith(StickRoot, StringComparison.OrdinalIgnoreCase) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        BayPathEntry? Listed(string file) => listing.Entries?.FirstOrDefault(entry => !entry.IsFolder && string.Equals(entry.Name, file, comparison));

        byte[]? content = null;
        var error = listing.Error;
        if (error is null && Listed(name) is { } there)
        {
            try
            {
                content = await WholeFile.ReadAsync(bay, path, there.Size, cancellationToken).ConfigureAwait(false);
            }
            catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusNotFound)
            {
                // Gone since its folder was listed: not there.
            }
            catch (LoadoutBayException ex) when (ex.Status != 0)
            {
                error = ex.Message;
            }
        }

        var file = new SetupFile(path, content, Listed(name + ".bak") is not null, Listed(name + ".part") is not null, error);
        if (!judged)
        {
            return file;
        }

        // The guard judges any path Loadout Bay takes, so only a Loadout Bay that can't answer at all fails here.
        var (pathClass, reason) = await bay.ClassifyPathAsync(path, cancellationToken).ConfigureAwait(false);
        return file with { Class = pathClass, Reason = reason };
    }

    // A folder's listing: a folder that isn't there lists nothing; one Loadout Bay fails to list gives its message.
    private static async Task<Listing> ListAsync(LoadoutBayClient bay, string folder, CancellationToken cancellationToken)
    {
        try
        {
            return new Listing(await bay.ListPathAsync(folder, cancellationToken).ConfigureAwait(false), null);
        }
        catch (LoadoutBayException ex) when (ex.Status is BayWire.StatusNotFound or BayWire.StatusNoDevice)
        {
            return Listing.NotThere;
        }
        catch (LoadoutBayException ex) when (ex.Status != 0)
        {
            return new Listing(null, ex.Message);
        }
    }

    // A file in a folder: the stick's root (mass0:/) already ends in its slash.
    internal static string Join(string folder, string name) => folder.EndsWith('/') ? folder + name : folder + "/" + name;

    // What a folder's listing found: its entries, none for a folder that isn't there, or Loadout Bay's failure.
    private sealed record Listing(IReadOnlyList<BayPathEntry>? Entries, string? Error)
    {
        public static Listing NotThere { get; } = new(null, null);
    }
}
