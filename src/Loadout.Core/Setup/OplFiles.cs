using System.Text.RegularExpressions;
using Loadout.Apps;
using Loadout.Bay;
using Loadout.Cards;

namespace Loadout.Setup;

/// <summary>Where OPL's settings file is: on memory card 1 or 2, on the USB stick or on the hard disk.</summary>
public enum OplPlace
{
    /// <summary>OPL's folder on memory card 1, <c>mc0:/OPL</c>.</summary>
    Card1,

    /// <summary>OPL's folder on memory card 2, <c>mc1:/OPL</c>.</summary>
    Card2,

    /// <summary>The USB stick's root, <c>mass0:/</c>.</summary>
    Stick,

    /// <summary>OPL's partition on the hard disk (<c>+OPL</c>), or its <c>OPL</c> folder in <c>__common</c>.</summary>
    HardDisk,
}

/// <summary>The start mode that OPL turns to Auto when it reads its settings from where the file is, which the tab shows locked.</summary>
public enum OplLock
{
    /// <summary>A file on a memory card, or none: nothing is locked.</summary>
    None,

    /// <summary>A file on the hard disk: HDD (APA) Start Mode is always Auto.</summary>
    HddAuto,

    /// <summary>A file on the USB stick: BDM Start Mode is always Auto.</summary>
    BdmAuto,
}

/// <summary>
/// The settings file PS2 Setup's OPL tab shows and changes (<see cref="OplFiles.Choose"/>). <see cref="Path"/> is the
/// <c>conf_opl.cfg</c> OPL reads, null when there is none yet; <see cref="NewPath"/> is where Save makes one then (null
/// when a file is there, and when there is no place for one, the spec's O3, which the save bar says), with
/// <see cref="NewFolder"/> true when that is an <c>OPL</c> folder Loadout makes on a memory card, with OPL's icon.
/// <see cref="Place"/> and <see cref="Lock"/> follow the file, or the one Save makes. <see cref="Row"/> is the Settings
/// file row, <see cref="Tip"/> its (i) tip (why OPL reads that file, and the copies it doesn't read), and
/// <see cref="Notes"/> the lines under the row. <see cref="Blocked"/> says why nothing in <c>conf_opl.cfg</c> can be
/// changed (a file Loadout can't read safely, one Loadout Bay couldn't read, a multi-install memory card, a place the
/// guard never changes), null when the tab can be edited; <see cref="BlockedIsWarning"/> is true whenever it is set.
/// <see cref="NetworkPath"/> is the <c>conf_network.cfg</c> OPL reads, or the one Save makes (<see cref="NetworkIsNew"/>),
/// on another device than <c>conf_opl.cfg</c> when <see cref="NetworkElsewhere"/>; <see cref="NetworkNote"/> is the line
/// under NETWORK SETTINGS, empty when the file is beside <c>conf_opl.cfg</c>; <see cref="NetworkBlocked"/> says why the
/// network settings alone can't be changed (that file, or the <c>IPCONFIG.DAT</c> OPL takes them from, couldn't be
/// read), null when they can; and <see cref="NetworkValues"/> are the network values OPL uses now, which the tab shows:
/// the file's, those of the <c>IPCONFIG.DAT</c> OPL falls back on, or OPL's defaults.
/// </summary>
public sealed record OplChoice(
    string? Path,
    OplPlace? Place,
    string? NewPath,
    bool NewFolder,
    OplLock Lock,
    string Row,
    string Tip,
    IReadOnlyList<string> Notes,
    string? Blocked,
    bool BlockedIsWarning,
    string? NetworkPath,
    bool NetworkIsNew,
    bool NetworkElsewhere,
    string NetworkNote,
    string? NetworkBlocked,
    OplNetValues NetworkValues)
{
    /// <summary>
    /// True when <see cref="NewPath"/> is a place chosen in "Where should OPL's settings go?" (<see cref="OplFiles.Places"/>),
    /// not Loadout's own: Save's question then names it, and its O2 note says when OPL reads it.
    /// </summary>
    public bool Chosen { get; init; }

    /// <summary>
    /// The place asked for in "Where should OPL's settings go?" while it is still offered, also when it is Loadout's own
    /// place for this read (memory card 2 while memory card 1 is out for one read), which then isn't <see cref="Chosen"/>
    /// and counts as no change; null for none. A new read keeps asking for it (<see cref="OplForm.Rebase"/>).
    /// </summary>
    public OplPlace? Wanted { get; init; }
}

/// <summary>
/// A place "Where should OPL's settings go?" offers for OPL's first settings file: the place, the file Save makes there
/// (in the PATH commands' form), the picker's label ("Memory card 2 (mc1:/OPL)", Loadout's own place with
/// " · recommended"), the line that says when OPL reads it, and whether it is Loadout's own place.
/// </summary>
public sealed record OplPlaceOffer(OplPlace Place, string Path, string Label, string Line, bool Recommended);

/// <summary>
/// The places for OPL's first settings file (<see cref="OplFiles.Places"/>): those offered, Loadout's own first, then in
/// OPL's order; and why each other place OPL looks at isn't offered, in OPL's order. Both are empty while OPL reads a
/// file anywhere it looks.
/// </summary>
public sealed record OplPlaces(IReadOnlyList<OplPlaceOffer> Offered, IReadOnlyList<string> NotOffered)
{
    /// <summary>True with two places or more, when the tab offers "Choose another place…".</summary>
    public bool Any => Offered.Count >= 2;

    /// <summary>Each of <see cref="NotOffered"/> by its place: "The USB stick isn't offered: it isn't in the PS2.".</summary>
    internal IReadOnlyDictionary<OplPlace, string> WhyNot { get; init; } = new Dictionary<OplPlace, string>();
}

/// <summary>
/// Which settings file OPL reads, and why, by OPL's own order (opl.c <c>_loadConfig</c> and <c>tryAlternateDevice</c>,
/// util.c <c>checkMC</c>, at commit b3a2199 and in 1.1.0); where a first one must go; the network file; the locks; and
/// OPL's own memory card icon, for an <c>OPL</c> folder Loadout makes.
/// </summary>
public static partial class OplFiles
{
    /// <summary>OPL's settings file.</summary>
    public const string SettingsName = "conf_opl.cfg";

    /// <summary>OPL's network settings file, read from the folder of the <c>conf_opl.cfg</c> OPL found.</summary>
    public const string NetworkName = "conf_network.cfg";

    private const string StickFile = "mass0:/" + SettingsName;

    /// <summary>
    /// True for one of OPL's own settings files (<see cref="SettingsName"/>, <see cref="NetworkName"/>), by its name in
    /// any case; every other file PS2 Setup writes is a start-up menu's.
    /// </summary>
    internal static bool IsOplsFile(string path)
    {
        var name = LauncherConfigs.FileName(path);
        return string.Equals(name, SettingsName, StringComparison.OrdinalIgnoreCase) || string.Equals(name, NetworkName, StringComparison.OrdinalIgnoreCase);
    }

    // A memory card keeps files in clusters of 1 KB.
    private const int ClusterBytes = 1024;

    private const string CardNote = ", where OPL looks first.";

    private const string NoCardNote = ", which OPL reads when no memory card holds its settings.";

    private const string Card2Note = ", which OPL reads first while memory card 1 has no OPL folder.";

    private const string Defaults = "OPL uses its own defaults, shown here. Save makes ";

    private const string StickNote = "The settings are there while this USB stick is in the PS2.";

    private const string NetworkDefaults = "OPL uses its own network defaults, shown here. Save adds conf_network.cfg beside conf_opl.cfg.";

    // A directory entry on a memory card: two in each cluster.
    private const int EntryBytes = 512;

    private static readonly Lazy<byte[]> IconSysBytes = new(() => Resource("Loadout.Setup.icon.sys"));

    private static readonly Lazy<byte[]> OplIcnBytes = new(() => Resource("Loadout.Setup.opl.icn"));

    /// <summary>OPL's <c>gfx/icon.sys</c> (964 bytes), which it writes into the <c>OPL</c> folder it makes on a memory card; a copy of its own each time.</summary>
    public static byte[] IconSys => (byte[])IconSysBytes.Value.Clone();

    /// <summary>OPL's <c>gfx/opl.icn</c> (21,744 bytes), the icon that <c>icon.sys</c> names; a copy of its own each time.</summary>
    public static byte[] OplIcn => (byte[])OplIcnBytes.Value.Clone();

    /// <summary>
    /// The room a new <c>OPL</c> folder with OPL's icon and <c>conf_opl.cfg</c> takes on a memory card, in whole 1 KB
    /// clusters, as a card keeps its files: <c>icon.sys</c> 1 KB, <c>opl.icn</c> 22 KB, <c>conf_opl.cfg</c> 1 KB, the
    /// folder's five entries of 512 bytes (".", "..", and the three files) 3 KB, and 1 KB for the folder's own entry in
    /// the card's root: 28 KB. A new <c>conf_network.cfg</c> in the same save takes 1 KB more, which this leaves out.
    /// </summary>
    public static long NewFolderBytes =>
        Clusters(IconSysBytes.Value.Length) + Clusters(OplIcnBytes.Value.Length) + Clusters(1) + Clusters(5 * EntryBytes) + ClusterBytes;

    /// <summary>
    /// The room OPL's icon and its folder still take on a memory card for a write of a file at <paramref name="path"/>
    /// into <c>mc0:/OPL</c> or <c>mc1:/OPL</c>, in whole clusters, beside the file's own, as the PS2's card driver counts
    /// it (<see cref="CardRoom"/>): while the folder isn't there as <paramref name="snapshot"/> read it and
    /// <paramref name="done"/> (<see cref="SaveResult.Prepared"/>) doesn't hold it, <see cref="NewFolderBytes"/> less a
    /// settings file's cluster; else each of OPL's icon files the folder's listing lacks and <paramref name="done"/>
    /// doesn't hold, and the clusters the folder's entries grow by (<see cref="CardRoom.RootKb"/>'s rule on that folder)
    /// with an entry for each of them and for the file when it is new there. None for another place, or a folder the read
    /// has no listing of.
    /// </summary>
    internal static long IconRoom(SetupSnapshot snapshot, string path, IReadOnlyCollection<string> done)
    {
        var folder = SetupSaver.FolderOf(path);
        if (folder is not ("mc0:/OPL" or "mc1:/OPL"))
        {
            return 0;
        }

        bool Done(string item) => done.Contains(item, StringComparer.OrdinalIgnoreCase);
        var there = folder == "mc0:/OPL" ? snapshot.Card1HasOplFolder : snapshot.Card2HasOplFolder;
        if (!there && !Done(folder))
        {
            return NewFolderBytes - ClusterBytes;
        }

        // A folder the save made holds only "." and "..", which no listing names.
        IReadOnlyList<BayPathEntry> entries = [];
        if (there)
        {
            if (!snapshot.Listings.TryGetValue(folder, out var listed) || listed is null)
            {
                return 0;
            }

            entries = listed;
        }

        bool Listed(string name) => entries.Any(entry => !entry.IsFolder && string.Equals(entry.Name, name, StringComparison.Ordinal));
        (string Name, int Bytes)[] icons = [("icon.sys", IconSysBytes.Value.Length), ("opl.icn", OplIcnBytes.Value.Length)];
        var missing = icons.Where(icon => !Listed(icon.Name) && !Done(folder + "/" + icon.Name)).ToList();
        var made = icons.Count(icon => !Listed(icon.Name) && Done(folder + "/" + icon.Name));
        var added = missing.Count + (Listed(SetupSaver.NameOf(path)) ? 0 : 1);
        return missing.Sum(icon => Clusters(icon.Bytes)) + (long)CardRoom.RootKb(entries.Count + made, added) * ClusterBytes;
    }

    /// <summary>
    /// The device that OPL is started from, as a launcher's file that its launcher reads starts it: the USB stick for a
    /// file on <c>mass…</c>, the hard disk for one on <c>hdd…</c>, and the hard disk when two OPLs start from both. Null
    /// when no launcher starts an OPL, or only from a memory card, which OPL doesn't look at for that.
    /// </summary>
    public static OplPlace? StartDevice(SetupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var devices = StartedOpls(snapshot).Select(opl => opl.Device).ToList();
        return devices.Contains(OplPlace.HardDisk) ? OplPlace.HardDisk
            : devices.Contains(OplPlace.Stick) ? OplPlace.Stick
            : null;
    }

    /// <summary>
    /// The settings file the tab edits, by the spec's "Which file, and why that one" and "No settings file yet". For
    /// the OPL a launcher starts, OPL reads the <c>conf_opl.cfg</c> in the <c>OPL</c> folder of the memory card it picks
    /// (memory card 1 if it has an <c>OPL</c> folder, else memory card 2 if it has one, else memory card 1 if it is in,
    /// else memory card 2), else the one on the device it was started from, else the stick's, else the hard disk's.
    /// With no launcher that starts an OPL it is the file OPL reads when started from the hard disk; when two OPLs read
    /// different files, the one the hard disk's OPL reads, and the tip names the other. A file Loadout Bay listed but
    /// couldn't read counts as there, and blocks the tab. With none, Save makes one on the hard disk (OPL's partition),
    /// else on the USB stick a launcher starts OPL from, else in the <c>OPL</c> folder of the card OPL picks.
    /// </summary>
    public static OplChoice Choose(SetupSnapshot snapshot, OplBuilds builds) => Choose(snapshot, builds, null);

    /// <summary>
    /// The settings file the tab edits (<see cref="Choose(SetupSnapshot, OplBuilds)"/>), with Save's new file in
    /// <paramref name="newPlace"/> while OPL has no settings file anywhere it looks and that place is offered
    /// (<see cref="Places"/>) and isn't Loadout's own (<see cref="OplChoice.Chosen"/>): the new file, its folder, the lock,
    /// O2's note ("Save makes conf_opl.cfg on memory card 2, which OPL reads first while memory card 1 has no OPL
    /// folder."), the tip and the network file follow it. Null, Loadout's own place, a place not offered and any place
    /// while OPL reads a file give what <see cref="Choose(SetupSnapshot, OplBuilds)"/> gives.
    /// </summary>
    public static OplChoice Choose(SetupSnapshot snapshot, OplBuilds builds, OplPlace? newPlace)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(builds);
        var started = StartedOpls(snapshot);
        IReadOnlyList<Started> opls = started.Count > 0 ? started : [new Started(null, null, string.Empty, OplPlace.HardDisk, Assumed: true)];
        var reads = opls.Select(opl => new Reading(opl, Order(snapshot, opl.Device).FirstOrDefault(path => There(snapshot, path)))).ToList();
        var device = ChosenDevice(started);
        var chosen = reads.FirstOrDefault(read => read.Opl.Device == device) ?? reads[0];
        var other = chosen.File is { } read ? reads.FirstOrDefault(opl => opl.File is { } its && !Same(its, read)) : null;

        var path = chosen.File;
        var own = path is null ? NewFile(snapshot, started) : null;
        var wanted = path is null && newPlace is { } asked
            ? Candidates(snapshot, device).FirstOrDefault(place => place.Place == asked && place.Path is not null)?.Path
            : null;
        var picked = wanted is not null && !(own is not null && Same(wanted, own)) ? wanted : null;
        var newPath = picked ?? own;
        var at = path ?? newPath;
        var place = at is null ? (OplPlace?)null : PlaceOf(at);
        var newFolder = newPath is not null
            && ((place == OplPlace.Card1 && !snapshot.Card1HasOplFolder) || (place == OplPlace.Card2 && !snapshot.Card2HasOplFolder));
        var locked = place switch
        {
            OplPlace.HardDisk => OplLock.HddAuto,
            OplPlace.Stick => OplLock.BdmAuto,
            _ => OplLock.None,
        };

        var notes = new List<string>();
        if (newPath is not null)
        {
            notes.Add(Defaults + Named(SettingsName, newPath) + (picked is not null && place == OplPlace.Card2 ? Card2Note : IsCard(newPath) ? CardNote : ReadsWhen(snapshot, newPath, picked is not null)));
        }
        else if (place == OplPlace.Stick)
        {
            notes.Add(StickNote);
        }

        if (Also(snapshot, chosen, other) is { } also)
        {
            notes.Add(also);
        }

        var network = Network(snapshot, path, at, chosen.Opl.Device);
        var blocked = Blocked(snapshot, at, SettingsName);
        var networkBlocked = (network.IpConfig is { } ipConfig ? CouldntRead(snapshot, ipConfig, SetupReader.IpConfigName) : null)
            ?? Blocked(snapshot, network.Path, NetworkName);
        var values = network.IpConfig is { } legacy
            ? snapshot.File(legacy).Content is { } ipConfigContent ? OplSettings.ReadIpConfig(ipConfigContent) : OplSettings.NetDefaults
            : !network.IsNew && network.Path is { } networkPath && snapshot.File(networkPath).Content is { } content
                ? OplSettings.ReadNet(OplConfigText.Parse(content))
                : OplSettings.NetDefaults;
        return new OplChoice(
            path,
            place,
            newPath,
            newFolder,
            locked,
            path is null ? "None yet" : Named(SettingsName, path),
            Tip(snapshot, chosen, other, newPath),
            notes,
            blocked,
            blocked is not null,
            network.Path,
            network.IsNew,
            network.Elsewhere,
            network.Note,
            networkBlocked,
            values)
        {
            Chosen = picked is not null,
            Wanted = wanted is null ? null : newPlace,
        };
    }

    /// <summary>
    /// How O2's note and Save's question end for a new file on the USB stick or the hard disk: ", which OPL reads when no
    /// memory card holds its settings."; for a stick chosen while OPL starts from the hard disk with OPL's partition, which
    /// OPL looks at first, ", which OPL reads when neither a memory card nor the hard disk holds its settings.", as the
    /// stick's line in "Where should OPL's settings go?" says.
    /// </summary>
    internal static string ReadsWhen(SetupSnapshot snapshot, string newPath, bool chosen) =>
        chosen && PlaceOf(newPath) == OplPlace.Stick && snapshot.HardDiskOplFolder is not null && ChosenDevice(StartedOpls(snapshot)) == OplPlace.HardDisk
            ? ", which OPL reads when neither a memory card nor the hard disk holds its settings."
            : NoCardNote;

    /// <summary>
    /// "Where should OPL's settings go?" (P5): while OPL has no settings file anywhere it looks, the places it would read a
    /// new one from, Loadout's own (where <see cref="Choose(SetupSnapshot, OplBuilds)"/> makes it) first and marked
    /// " · recommended", then the others in OPL's order for the OPL a launcher starts (memory card 1, memory card 2, then
    /// the device it starts from, the stick and the hard disk), each with its label and the line that says when OPL reads
    /// it, Loadout's own starting with why ("Loadout keeps OPL's settings here."); and, in that order, why each other place
    /// isn't offered, all in one form ("Memory card 2 isn't offered: OPL looks only at memory card 1, which has an OPL
    /// folder.", "The USB stick isn't offered: it isn't in the PS2.", the guard's reason or a multi-install card's after the
    /// colon). Both are empty while OPL reads a file anywhere, as a new one elsewhere would change which file OPL reads.
    /// </summary>
    public static OplPlaces Places(SetupSnapshot snapshot, OplBuilds builds)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(builds);
        var started = StartedOpls(snapshot);
        var device = ChosenDevice(started);
        if (ReadFrom(snapshot, device) is not null)
        {
            return new OplPlaces([], []);
        }

        var own = NewFile(snapshot, started);
        var offered = new List<OplPlaceOffer>();
        var notOffered = new List<string>();
        var whyNot = new Dictionary<OplPlace, string>();
        foreach (var candidate in Candidates(snapshot, device))
        {
            if (candidate.Path is not { } path)
            {
                whyNot[candidate.Place] = Subject(candidate.Place) + " isn't offered: " + candidate.Why;
                notOffered.Add(whyNot[candidate.Place]);
                continue;
            }

            var recommended = own is not null && Same(path, own);
            var offer = new OplPlaceOffer(candidate.Place, path, Label(candidate.Place, path) + (recommended ? " · recommended" : string.Empty), Line(snapshot, candidate.Place, device, builds, recommended), recommended);
            offered.Insert(recommended ? 0 : offered.Count, offer);
        }

        return new OplPlaces(offered, notOffered) { WhyNot = whyNot };
    }

    // A place as a sentence starts with it: "Memory card 1", "The USB stick", "The hard disk".
    private static string Subject(OplPlace place) => place switch
    {
        OplPlace.Card1 => "Memory card 1",
        OplPlace.Card2 => "Memory card 2",
        OplPlace.Stick => "The USB stick",
        _ => "The hard disk",
    };

    // Each place OPL looks for its settings, in its order for an OPL started from device (Order's: memory card 1, memory
    // card 2, which OPL looks at only while memory card 1 has no OPL folder, then AfterCard's); each with the file Save
    // would make there, or none and why not, after the colon of "… isn't offered:": its device out (for a card, as
    // CARD_INFO tells it: "it isn't formatted.", "it isn't a PS2 memory card."), or a place Loadout doesn't change (the
    // guard never does, a multi-install card).
    private static List<Candidate> Candidates(SetupSnapshot snapshot, OplPlace? device)
    {
        const string Out = "it isn't in the PS2.";
        string CardOut(int slot) => "it " + snapshot.CardOut(slot) + ".";
        Candidate[] places =
        [
            snapshot.Card1 ? new Candidate(OplPlace.Card1, CardFile(OplPlace.Card1), string.Empty) : new Candidate(OplPlace.Card1, null, CardOut(0)),
            !snapshot.Card2 ? new Candidate(OplPlace.Card2, null, CardOut(1))
                : snapshot.Card1HasOplFolder ? new Candidate(OplPlace.Card2, null, "OPL looks only at memory card 1, which has an OPL folder.")
                : new Candidate(OplPlace.Card2, CardFile(OplPlace.Card2), string.Empty),
            .. AfterCard(snapshot, device).Select(after => after.Path is { } path && (after.Place != OplPlace.Stick || snapshot.Stick)
                ? new Candidate(after.Place, path, string.Empty)
                : new Candidate(after.Place, null, after.Place == OplPlace.Stick ? Out : "Loadout Bay doesn't see a hard disk with OPL's partition.")),
        ];
        return [.. places.Select(place => place.Path is { } path && NotChanged(snapshot, path) is { } why ? place with { Path = null, Why = why } : place)];
    }

    // Why Loadout wouldn't make a settings file at path, after "… isn't offered:": a multi-install card, the guard's
    // reason; null when it would.
    private static string? NotChanged(SetupSnapshot snapshot, string path) =>
        LauncherConfigs.OnMultiInstallCard(snapshot.Info, path) ? "it is a multi-install, for several PS2 models, and Loadout leaves such a card as it is."
        : Blocked(snapshot, path, SettingsName);

    // The device of the OPL whose file the tab shows: the hard disk when an OPL starts from it or none is started (OPL
    // then counts as started from the hard disk), else the first's.
    private static OplPlace? ChosenDevice(List<Started> started) =>
        started.Count == 0 || started.Exists(opl => opl.Device == OplPlace.HardDisk) ? OplPlace.HardDisk : started[0].Device;

    // A place's label in the picker: "Memory card 2 (mc1:/OPL)", "USB stick (mass0:/conf_opl.cfg)", "Hard disk, in OPL's
    // partition (hdd0:+OPL)" (or "folder", in __common).
    private static string Label(OplPlace place, string path) => place switch
    {
        OplPlace.Card1 => "Memory card 1 (mc0:/OPL)",
        OplPlace.Card2 => "Memory card 2 (mc1:/OPL)",
        OplPlace.Stick => "USB stick (" + path + ")",
        _ => "Hard disk, in OPL's " + (path.StartsWith("hdd0:+", StringComparison.OrdinalIgnoreCase) ? "partition" : "folder") + " (" + SetupSaver.FolderOf(path) + ")",
    };

    // When OPL reads a new file there, with no file anywhere else (the critique's shorter lines): for memory card 1 what
    // Loadout makes, and that OPL then leaves memory card 2's OPL folder; the stick and the hard disk with the place OPL
    // looks at before them, and the start mode a file there locks on Auto. Loadout's own place starts with why it is
    // recommended, and its conditions then read as facts, not warnings ("OPL reads them while …; … is then always Auto.").
    private static string Line(SetupSnapshot snapshot, OplPlace place, OplPlace? device, OplBuilds builds, bool recommended)
    {
        var reads = recommended ? "OPL reads them while " : "OPL reads it only while ";
        var then = recommended ? " OPL's settings; " : " OPL's settings. ";
        var line = place switch
        {
            OplPlace.Card1 => "OPL looks here first. "
                + (snapshot.Card1HasOplFolder ? "OPL's folder is here already." : "Loadout makes an OPL folder here, with OPL's icon.")
                + (!snapshot.Card1HasOplFolder && snapshot.Card2HasOplFolder ? " OPL then looks at memory card 1 instead of memory card 2's OPL folder." : string.Empty),
            OplPlace.Card2 => reads + "memory card 1 has no OPL folder.",
            OplPlace.Stick => reads + "this USB stick is in the PS2 and "
                + (device == OplPlace.HardDisk && snapshot.HardDiskOplFolder is not null ? "neither a memory card nor the hard disk holds" : "no memory card holds")
                + then + "BDM Start Mode is then always Auto.",
            _ => reads + (device == OplPlace.HardDisk ? "no memory card holds" : "neither a memory card nor a USB stick holds")
                + then + (builds.Labels11 ? "HDD Device Start Mode" : "HDD (APA) Start Mode") + " is then always Auto.",
        };
        return recommended ? "Loadout keeps OPL's settings here. " + line : line;
    }

    // The OPLs a launcher's file starts, which its launcher reads, each once, in the order CONSOLE_INFO names them. A
    // Loadout Bay that doesn't say which launcher starts which file counts each launcher found for each.
    private static List<Started> StartedOpls(SetupSnapshot snapshot)
    {
        var info = snapshot.Info;
        var read = info.Launchers.Where(launcher => LauncherConfigs.IsRead(info, launcher)).ToList();
        var pairs = info.LaunchBy.Count > 0
            ? info.LaunchBy
                .Select(pair => (Launcher: read.FirstOrDefault(launcher => Same(launcher.ConfigPath, pair.ConfigPath)), Target: pair.TargetPath))
                .Where(pair => pair.Launcher is not null)
            : read.SelectMany(launcher => info.LaunchPaths.Select(target => ((BayLauncher?)launcher, target)));
        var started = new List<Started>();
        foreach (var (launcher, target) in pairs)
        {
            if (IsOpl(snapshot, target) && !started.Exists(opl => Same(opl.Target, target)))
            {
                started.Add(new Started(LauncherConfigs.LauncherName(launcher!.Kind, launcher.ConfigPath), OplName(target), target, DeviceOf(target)));
            }
        }

        return started;
    }

    /// <summary>
    /// The <c>conf_opl.cfg</c> read by the OPL that a launcher starts as <paramref name="target"/>, by OPL's own order as
    /// <see cref="Choose"/> takes it for that OPL: the memory card OPL picks, then the device it was started from, then
    /// the USB stick, then the hard disk; a file Loadout Bay listed but couldn't read counts as there. Null for none.
    /// </summary>
    internal static string? ReadBy(SetupSnapshot snapshot, string target) => ReadFrom(snapshot, DeviceOf(target));

    /// <summary>
    /// The <c>conf_opl.cfg</c> an OPL started from <paramref name="device"/> reads (<see cref="ReadBy"/>); null for none.
    /// Only the hard disk changes OPL's order: from any other device it looks at the USB stick before the hard disk.
    /// </summary>
    internal static string? ReadFrom(SetupSnapshot snapshot, OplPlace? device) =>
        Order(snapshot, device).FirstOrDefault(path => There(snapshot, path));

    // An OPL by its ELF's name, or an app in OPL's APPS that Loadout knows as OPL, also by an OPL's version text inside its
    // file under any name (PsApp.ElfFacts; target in the PATH commands' form).
    internal static bool IsOpl(SetupSnapshot snapshot, string target) =>
        KnownApps.IsOpl(KnownApps.ForElfName(LauncherConfigs.FileName(target)))
        || snapshot.Apps.Any(app => !app.IsLoadoutBay && Same(app.ElfPath, target) && (KnownApps.IsOpl(app.Known) || app.ElfFacts is not null));

    // The name the tip gives an OPL a launcher starts outside OPL's APPS: OPL 1.1 when its ELF's name says so, as
    // OPL 1.1.0's OPNPS2LD-v1.1.0.ELF does; else none, as an ELF named OPNPS2LD.ELF may be any OPL.
    private static string? OplName(string target) =>
        KnownApps.ForElfName(LauncherConfigs.FileName(target))?.Id == KnownApps.Opl11.Id ? KnownApps.Opl11.Title : null;

    // The device an OPL starts from, as OPL tells it from its folder (opl.c tryAlternateDevice: "mass" with its colon
    // fourth or fifth, "hdd" with its colon third or fourth), or a memory card, which OPL doesn't look at for that.
    private static OplPlace? DeviceOf(string target) =>
        StartsOn(target, "mass") ? OplPlace.Stick
        : StartsOn(target, "hdd") ? OplPlace.HardDisk
        : target.StartsWith("mc0:", StringComparison.OrdinalIgnoreCase) ? OplPlace.Card1
        : target.StartsWith("mc1:", StringComparison.OrdinalIgnoreCase) ? OplPlace.Card2
        : null;

    private static bool StartsOn(string target, string name) =>
        target.StartsWith(name, StringComparison.OrdinalIgnoreCase)
        && ((target.Length > name.Length && target[name.Length] == ':') || (target.Length > name.Length + 1 && target[name.Length + 1] == ':'));

    // The memory card OPL keeps its settings on (util.c checkMC): memory card 1 if it has an OPL folder, else memory
    // card 2 if it has one, else memory card 1 if it is in, else memory card 2; none without a card.
    private static OplPlace? Card(SetupSnapshot snapshot) =>
        snapshot.Card1HasOplFolder ? OplPlace.Card1
        : snapshot.Card2HasOplFolder ? OplPlace.Card2
        : snapshot.Card1 ? OplPlace.Card1
        : snapshot.Card2 ? OplPlace.Card2
        : null;

    private static string CardFile(OplPlace card) => (card == OplPlace.Card1 ? "mc0:" : "mc1:") + "/OPL/" + SettingsName;

    // Where OPL looks for conf_opl.cfg, in its order, for an OPL started from a device: its card first, then the rest.
    private static List<string> Order(SetupSnapshot snapshot, OplPlace? startDevice)
    {
        var order = new List<string>();
        if (Card(snapshot) is { } card)
        {
            order.Add(CardFile(card));
        }

        order.AddRange(AfterCard(snapshot, startDevice).Select(after => after.Path).OfType<string>());
        return order;
    }

    // Where OPL looks when its card holds no settings (opl.c tryAlternateDevice): the device it was started from, then
    // the USB stick, then the hard disk, where OPL keeps them only in its partition (no file there without one). The one
    // encoding of that order, for the file OPL reads (Order) and the places offered for a new one (Candidates).
    private static (OplPlace Place, string? Path)[] AfterCard(SetupSnapshot snapshot, OplPlace? startDevice)
    {
        (OplPlace, string?) disk = (OplPlace.HardDisk, snapshot.HardDiskOplFolder is { } folder ? folder + "/" + SettingsName : null);
        (OplPlace, string?) stick = (OplPlace.Stick, StickFile);
        return startDevice == OplPlace.HardDisk ? [disk, stick] : [stick, disk];
    }

    // Where Save makes the first settings file: OPL's partition, else the USB stick a launcher starts OPL from, else the
    // OPL folder of the card OPL picks; null without any of them.
    private static string? NewFile(SetupSnapshot snapshot, List<Started> started) =>
        snapshot.HardDiskOplFolder is { } folder ? folder + "/" + SettingsName
        : snapshot.Stick && started.Exists(opl => opl.Device == OplPlace.Stick) ? StickFile
        : Card(snapshot) is { } card ? CardFile(card)
        : null;

    /// <summary>
    /// A settings file's exact path and its device, for the power user: "mc0:/OPL/conf_opl.cfg, on memory card 1 (mc0:).",
    /// "hdd0:+OPL/conf_opl.cfg, on the hard disk, in OPL's partition (hdd0:+OPL).".
    /// </summary>
    internal static string Exact(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var slash = path.IndexOf('/', StringComparison.Ordinal);
        var device = slash > 0 ? path[..slash] : path;
        return path + ", " + Where(path) + " (" + device + ").";
    }

    // The muted line under the Settings file row that names the copies OPL doesn't read: "Also on the PS2: conf_opl.cfg
    // on the hard disk, in OPL's partition (OPL skips it while this one is there)."; memory card 2's while memory card 1
    // has an OPL folder; null for none.
    private static string? Also(SetupSnapshot snapshot, Reading chosen, Reading? other)
    {
        var (later, hidden) = Skipped(snapshot, chosen, other);
        if (later.Count > 0)
        {
            return "Also on the PS2: " + SettingsName + " " + string.Join(" and ", later)
                + (later.Count == 1 ? " (OPL skips it while this one is there)." : " (OPL skips them while this one is there).");
        }

        return hidden ? "Also on the PS2: " + SettingsName + " on memory card 2 (OPL skips it: it looks only at memory card 1, which has an OPL folder)." : null;
    }

    // The places of the copies OPL doesn't read while the chosen file is there (in OPL's order after it, but the other
    // OPL's file and the stick's that an OPL assumed to start from the hard disk skips), and whether memory card 2 has a
    // copy that OPL skips as memory card 1 has an OPL folder.
    private static (List<string> Later, bool HiddenCard2) Skipped(SetupSnapshot snapshot, Reading chosen, Reading? other)
    {
        var hidden = snapshot.Card1HasOplFolder && There(snapshot, CardFile(OplPlace.Card2));
        if (chosen.File is not { } path)
        {
            return ([], hidden);
        }

        var disk = snapshot.HardDiskOplFolder is { } folder ? folder + "/" + SettingsName : null;
        var both = There(snapshot, StickFile) && disk is not null && There(snapshot, disk);
        var onDisk = disk is not null && Same(path, disk);
        var assumedStick = chosen.Opl.Assumed && onDisk && both;
        var order = Order(snapshot, chosen.Opl.Device);
        var later = order.Skip(order.FindIndex(place => Same(place, path)) + 1)
            .Where(place => There(snapshot, place) && !(other?.File is { } its && Same(place, its)) && !(assumedStick && Same(place, StickFile)))
            .Select(Where)
            .ToList();
        return (later, hidden);
    }

    // The (i) tip: the file's exact path, why OPL reads it, then another OPL that reads another one; with none yet, where
    // Save makes it.
    private static string Tip(SetupSnapshot snapshot, Reading chosen, Reading? other, string? newPath)
    {
        if (chosen.File is not { } path)
        {
            return newPath is null ? string.Empty : "Save makes " + Exact(newPath);
        }

        var hidden = snapshot.Card1HasOplFolder && There(snapshot, CardFile(OplPlace.Card2));
        var parts = new List<string> { Exact(path) };
        var disk = snapshot.HardDiskOplFolder is { } folder ? folder + "/" + SettingsName : null;
        var both = There(snapshot, StickFile) && disk is not null && There(snapshot, disk);
        var onDisk = disk is not null && Same(path, disk);
        if (IsCard(path))
        {
            parts.Add("OPL reads it first.");
        }
        else
        {
            var noCard = hidden ? "memory card 1 doesn't hold its settings" : "no memory card holds its settings";
            parts.Add(
                both && chosen.Opl.Assumed ? "OPL reads it when it starts from the hard disk, as " + noCard + "."
                : both && chosen.Opl.Device is OplPlace.Stick or OplPlace.HardDisk
                    ? "OPL reads it, as " + noCard + " and " + (chosen.Opl.Launcher ?? "a start-up menu") + " starts OPL " + From(chosen.Opl.Device) + "."
                : "OPL reads it, as " + noCard + ".");
        }

        // The copies OPL doesn't read are named by the line under the row (Also); OPL started from the stick reads the
        // stick's copy, which an OPL started from the hard disk doesn't.
        var assumedStick = chosen.Opl.Assumed && onDisk && both;
        if (assumedStick)
        {
            parts.Add("OPL started from the USB stick reads the copy there instead.");
        }

        if (other is { File: { } otherFile })
        {
            var from = From(other.Opl.Device);
            var starts = (other.Opl.Launcher ?? "a start-up menu") + " starts" + (from.Length > 0 ? " " + from : string.Empty);
            var there = PlaceOf(otherFile) == other.Opl.Device ? "there" : LauncherConfigs.Place(otherFile);
            parts.Add(other.Opl.Name is { } name
                ? name + ", which " + starts + ", reads the copy " + there + " instead."
                : "The OPL that " + starts + " reads the copy " + there + " instead.");
        }

        return string.Join(" ", parts);
    }

    // "from the hard disk", as a launcher starts OPL from a device; empty for another place.
    private static string From(OplPlace? device) => device switch
    {
        OplPlace.HardDisk => "from the hard disk",
        OplPlace.Stick => "from the USB stick",
        OplPlace.Card1 => "from memory card 1",
        OplPlace.Card2 => "from memory card 2",
        _ => string.Empty,
    };

    // The conf_network.cfg OPL reads (opl.c _loadConfig and config.c configReadMulti, at tag v1.1.0 and commit b3a2199):
    // the one beside conf_opl.cfg, which OPL reads whatever it holds; else the IPCONFIG.DAT OPL falls back on for that
    // folder (config.c configReadLegacyIP), after which OPL looks nowhere else, and Save adds a conf_network.cfg beside
    // conf_opl.cfg, which comes first; else, for a file on a memory card, the network file beside the conf_opl.cfg OPL
    // finds when it looks again (tryAlternateDevice, which stops at the first device with conf_opl.cfg), or that
    // folder's IPCONFIG.DAT; else a new one beside conf_opl.cfg, with OPL's defaults.
    private static Net Network(SetupSnapshot snapshot, string? path, string? at, OplPlace? startDevice)
    {
        if (at is null)
        {
            return new Net(null, false, false, string.Empty, null);
        }

        var beside = Beside(at, NetworkName);
        if (There(snapshot, beside))
        {
            return new Net(beside, false, false, string.Empty, null);
        }

        if (There(snapshot, IpConfigOf(at)))
        {
            return Legacy(beside, IpConfigOf(at));
        }

        if (path is not null && IsCard(path) && AfterCard(snapshot, startDevice).Select(after => after.Path).OfType<string>().FirstOrDefault(found => There(snapshot, found)) is { } again)
        {
            var network = Beside(again, NetworkName);
            if (There(snapshot, network))
            {
                return new Net(network, false, true, "OPL takes these from conf_network.cfg " + LauncherConfigs.Place(network) + ", as none is beside conf_opl.cfg. Save changes them there.", null);
            }

            if (There(snapshot, IpConfigOf(again)))
            {
                return Legacy(beside, IpConfigOf(again));
            }
        }

        return new Net(beside, true, false, NetworkDefaults, null);

        static Net Legacy(string beside, string ipConfig) => new(
            beside,
            true,
            false,
            "OPL takes the PS2's address from " + SetupReader.IpConfigName + " " + LauncherConfigs.Place(ipConfig)
                + ", and its own defaults for the rest, shown here. Save adds conf_network.cfg beside conf_opl.cfg.",
            ipConfig);
    }

    // The IPCONFIG.DAT OPL reads for a conf_opl.cfg's folder (config.c): SYS-CONF/IPCONFIG.DAT on the card, as OPL
    // keeps mc?:SYS-CONF/IPCONFIG.DAT for the card it picks; IPCONFIG.DAT beside it on the stick and the hard disk.
    private static string IpConfigOf(string path) =>
        IsCard(path) ? path[..4] + "/" + SetupReader.IpConfigInCard : Beside(path, SetupReader.IpConfigName);

    // Why the tab can change nothing in a file, or null: Loadout Bay couldn't read it, it is on a multi-install memory
    // card, the guard never changes it, or Loadout can't read it safely.
    private static string? Blocked(SetupSnapshot snapshot, string? path, string name)
    {
        if (path is null)
        {
            return null;
        }

        var file = snapshot.File(path);
        var named = Named(name, path);
        if (CouldntRead(snapshot, path, name) is { } couldnt)
        {
            return couldnt;
        }

        if (LauncherConfigs.OnMultiInstallCard(snapshot.Info, path))
        {
            return (PlaceOf(path) == OplPlace.Card1 ? "Memory card 1" : "Memory card 2") + " is a multi-install, for several PS2 models, and Loadout leaves such a card as it is.";
        }

        if (file.Class == BayPathClass.Never)
        {
            return file.Reason.Length > 0 ? file.Reason : "Loadout Bay never changes " + named + ".";
        }

        return file.Content is { } content && OplConfigText.Parse(content) is null
            ? "Loadout can't read " + name + " safely, so it changes nothing in it."
            : null;
    }

    // "Loadout couldn't read conf_opl.cfg on memory card 1: <Loadout Bay's message>." for a file Loadout Bay listed but
    // couldn't read, or null.
    private static string? CouldntRead(SetupSnapshot snapshot, string path, string name)
    {
        if (snapshot.File(path).Error is not { } error)
        {
            return null;
        }

        var named = Named(name, path);
        var detail = Plainly(error, path);
        return detail.Length > 0 ? "Loadout couldn't read " + named + ": " + detail + "." : "Loadout couldn't read " + named + ".";
    }

    // Loadout Bay's message about a file, with its path and its folder's in plain words, without its last period; empty
    // when it would still show a place in Loadout Bay's own form. StartupMenus says the same of a launcher's file.
    internal static string Plainly(string error, string path)
    {
        var folder = path[..path.LastIndexOf('/')];
        var text = error.Replace(path, LauncherConfigs.FileName(path), StringComparison.OrdinalIgnoreCase);
        if (!folder.EndsWith(':'))
        {
            var words = path.StartsWith("hdd0:+", StringComparison.OrdinalIgnoreCase) ? "OPL's partition"
                : folder.EndsWith("/OPL", StringComparison.OrdinalIgnoreCase) ? "OPL's folder"
                : "its folder";
            text = text.Replace(folder, words, StringComparison.OrdinalIgnoreCase);
        }

        text = text.Trim().TrimEnd('.');
        return WirePlace().IsMatch(text) ? string.Empty : text;
    }

    /// <summary>
    /// A file by its name and its place, as the Settings file row names it: "conf_opl.cfg on memory card 1", "… on the
    /// hard disk, in OPL's partition" (or "folder", in <c>__common</c>).
    /// </summary>
    internal static string Named(string name, string path) => name + " " + Where(path);

    /// <summary>A file's place as <see cref="Named"/> words it: "on memory card 1", "on the hard disk, in OPL's partition".</summary>
    internal static string Where(string path) =>
        LauncherConfigs.Place(path)
        + (PlaceOf(path) != OplPlace.HardDisk ? string.Empty
            : path.StartsWith("hdd0:+", StringComparison.OrdinalIgnoreCase) ? ", in OPL's partition"
            : ", in OPL's folder");

    /// <summary>The place of a file in the PATH commands' form: a memory card by its device, the USB stick, else the hard disk.</summary>
    internal static OplPlace PlaceOf(string path) =>
        path.StartsWith("mc0:", StringComparison.OrdinalIgnoreCase) ? OplPlace.Card1
        : path.StartsWith("mc1:", StringComparison.OrdinalIgnoreCase) ? OplPlace.Card2
        : path.StartsWith("mass", StringComparison.OrdinalIgnoreCase) ? OplPlace.Stick
        : OplPlace.HardDisk;

    private static bool IsCard(string path) => PlaceOf(path) is OplPlace.Card1 or OplPlace.Card2;

    // A file in the same folder as another: mass0:/conf_opl.cfg's is mass0:/conf_network.cfg.
    private static string Beside(string path, string name) => path[..(path.LastIndexOf('/') + 1)] + name;

    // A file the read found: with its bytes, or one Loadout Bay listed but couldn't read.
    private static bool There(SetupSnapshot snapshot, string path)
    {
        var file = snapshot.File(path);
        return file.Content is not null || file.Error is not null;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Bytes in whole clusters of a memory card, 1 KB each.</summary>
    internal static long Clusters(long bytes) => (bytes + ClusterBytes - 1) / ClusterBytes * ClusterBytes;

    private static byte[] Resource(string name)
    {
        using var stream = typeof(OplFiles).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException("OPL's memory card icon is missing from Loadout.Core.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    // A path in the PATH commands' form, or a launcher's: a device and its colon, as mc0:, mass0: or hdd0:.
    [GeneratedRegex(@"\b(?:mc|mass|hdd|pfs)[0-9?]*:", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WirePlace();

    // An OPL a launcher starts: the launcher's name (null for one Loadout doesn't name), the name the tip gives it, and
    // the device it starts from. Assumed stands for OPL started from the hard disk when no launcher starts an OPL.
    private sealed record Started(string? Launcher, string? Name, string Target, OplPlace? Device, bool Assumed = false);

    // A place for a new settings file: the file Save would make there, or null and why not.
    private sealed record Candidate(OplPlace Place, string? Path, string Why);

    // An OPL and the conf_opl.cfg it reads (null: none).
    private sealed record Reading(Started Opl, string? File);

    // The network file a change goes to, whether Save makes it, whether it is on another device than conf_opl.cfg, the
    // line under NETWORK SETTINGS, and the IPCONFIG.DAT OPL takes the PS2's address from instead (null: none).
    private sealed record Net(string? Path, bool IsNew, bool Elsewhere, string Note, string? IpConfig);
}
