using System.Buffers.Binary;
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using Loadout.Bay;

namespace Loadout.Fakes;

/// <summary>
/// The commands that change OPL's partition (OPL_MOVE, OPL_SWITCH, OPL_STATUS, OPL_CANCEL) and CONSOLE_INFO's lines of them,
/// as <c>ps2/src/oplmove.c</c> and <c>oplrec.c</c> have them: the job runs over <see cref="PathFiles"/>,
/// <see cref="PathFolders"/> and <see cref="Partitions"/> in elementary steps, each at most one change of the disk, in Loadout
/// Bay's order, so that it can be cut, dropped or stopped between any two. The record and OPL's setting are files on the fake
/// disk (<see cref="OplRecordPath"/>, <see cref="OplSettingPath"/>), and everything told is read from them.
/// </summary>
public sealed partial class FakeLoadoutBay
{
    public const string OplSettingPath = "hdd0:__common/OPL/conf_hdd.cfg";

    public const string OplRecordPath = "hdd0:__common/OPL/loadout-opl.cfg";

    /// <summary>The record as a settle ended it where <c>__common/OPL</c> is too big for a rename.</summary>
    public const string OplEndedPath = "hdd0:__common/loadout-opl.cfg.end";

    /// <summary>The first name a lost setting is kept under, a digit from 2 to 9 after it for the next ones.</summary>
    public const string OplLostPath = OplSettingPath + ".lost";

    /// <summary>The file at the root of a partition a move made that holds the job's id.</summary>
    public const string OplMark = "loadout-move.cfg";

    /// <summary>The one beside it once the copy was found whole, the id its text too.</summary>
    public const string OplWholeMark = "loadout-move-whole.cfg";

    private const int OplChunk = 256 * 1024;

    // In a fake Loadout Bay's own file: what is after it is its version.
    // The version stands in it as in the real one's ELF.
    private const string BayMagic = "\u007FELF Loadout Bay \0v";

    // The job, or the last one since Loadout Bay's start; what ends a job is the lock's too, as a test moves it from its own thread.
    private readonly object _oplLock = new();
    private OplJob? _oplJob;
    private int? _oplCutIn;
    private (OplMoveStep Step, int Status, string Path, OplMoveWhy? Why)? _oplFault;
    private string _oplPartition = "+OPL";

    // The Loadout Bay that runs: where from (null for what ConsoleInfo says), how started, which start.
    private string? _bayPath;
    private BayStart _bayStart;
    private int _bayStarts;
    private DateTime _bayDownUntil = DateTime.MinValue;

    // The connection: the one served, and whether it asked OPL_STATUS.
    private TcpClient? _served;

    // True once the fake itself ended the connection served now.
    private volatile bool _dropped;
    private bool _oplAsked;
    private bool _closeAfterReply;

    /// <summary>False answers as a Loadout Bay before OPL_MOVE: the commands are unknown, and CONSOLE_INFO says nothing of them.</summary>
    public bool KnowsOplMove { get; set; } = true;

    /// <summary>The partition of <see cref="Partitions"/> OPL uses, which can't be removed: what conf_hdd.cfg names once there is one, else the name set.</summary>
    public string OplPartitionName
    {
        get => PathFiles.TryGetValue(OplSettingPath, out var setting) && FakeOplRules.Partition(setting) is { } named ? named : _oplPartition;
        set => _oplPartition = value;
    }

    /// <summary>True while conf_hdd.cfg's sectors can't be read: which partition OPL uses isn't known.</summary>
    public bool OplSettingUnreadable { get; set; }

    /// <summary>
    /// <c>__common</c> was never formatted, as on a disk prepared on a PC: it doesn't open, so OPL's setting can't be read, ever, nor can one be
    /// there. OPL uses <c>+OPL</c> then, and Loadout Bay's folder commands do too (<c>opl_partition</c> in files.c).
    /// </summary>
    public bool CommonHasNoFiles { get; set; }

    // Whether OPL's setting can't be read, for either cause.
    private bool OplSettingUnread => OplSettingUnreadable || CommonHasNoFiles;

    // The guard's opl_unknown (setup_opl_unknown): the setting can't be read, or is there and names no partition for sure. A missing one is +OPL's.
    private bool OplUnknown => OplSettingUnread || (PathFiles.TryGetValue(OplSettingPath, out var setting) && (setting.Length >= 512 || FakeOplRules.Partition(setting) is null));

    /// <summary><see cref="OplSettingUnreadable"/> becomes true right after the job's rename of conf_hdd.cfg.</summary>
    public bool OplSettingBreaksAtSwitch { get; set; }

    /// <summary>
    /// The hard disk refuses a write in the middle of the job's rename of conf_hdd.cfg: true, and the setting names the new
    /// partition all the same; false, and it names the old one. Nothing more is written or removed then, and why says so
    /// (<see cref="OplMoveWhy.Refused"/>).
    /// </summary>
    public bool? OplSwitchRefused { get; set; }

    /// <summary>The hard disk refuses another write beside OPL's setting, which harms nothing yet: every job and settle ends as it would, with that as its reason.</summary>
    public bool OplWritesRefused { get; set; }

    /// <summary>No zone of <c>__common</c> is free: what a settle or a choice writes there ends in <c>-ENOSPC</c>, after what it did before.</summary>
    public bool CommonIsFull { get; set; }

    /// <summary><c>__common/OPL</c> once held so many files that it stayed over 1,024 bytes, whatever was deleted since.</summary>
    public bool OplFolderGrew { get; set; }

    /// <summary>
    /// The hard disk waits with a change of its list of partitions that it took only a part of: CONSOLE_INFO's <c>apa_held=1</c>, and
    /// nothing is surely gone meanwhile. A command's own answer is set as ever (<see cref="PartMakeStatus"/> and the like).
    /// </summary>
    public bool DiskChangeWaits { get; set; }

    /// <summary>The partition that change takes away: nothing can be written in it.</summary>
    public string? DiskTakes { get; set; }

    /// <summary>What every command of OPL's partition fails with as it looks at the hard disk; 0 for nothing.</summary>
    public int OplFailsWith { get; set; }

    /// <summary>True for refusals of OPL_MOVE and OPL_SWITCH that carry no reason.</summary>
    public bool OplReasonsLeftOut { get; set; }

    /// <summary>True for a Loadout Bay that can't read where new partitions are safe on this hard disk: it makes none, and OPL_MOVE says why.</summary>
    public bool SafeLimitUnknown { get; set; }

    /// <summary>True for a Loadout Bay started from the hard disk that can't tell from where: it refuses to change OPL's partition.</summary>
    public bool BayPlaceUnknown { get; set; }

    /// <summary>The elementary steps the job goes on by with each OPL_STATUS, before its answer; 0 leaves it to <see cref="StepOplJob"/>.</summary>
    public int OplStepsPerStatus { get; set; } = 1;

    /// <summary>
    /// The free 8 KB zones a new partition has once its mark is in it, by its MB. By default all but 1/256 of it and 8 MB, as
    /// Loadout reckons (<c>OplSizes.FreshFree</c>) until it is measured.
    /// </summary>
    public Func<int, long> OplFreshZones { get; set; } = megabytes => (((long)megabytes << 20) - ((long)megabytes << 12) - (8L << 20)) / 8192;

    /// <summary>The pieces a memory card's copy lies in, its own block counted, by its path in the partition: 2 by default.</summary>
    public Func<string, int> OplCopyPieces { get; set; } = _ => 2;

    /// <summary>The files an older partition left where the next one is made: a cut between its entry in the disk's list and its format finds them.</summary>
    public IReadOnlyList<string> OplOldFiles { get; set; } = [];

    /// <summary>Called after each elementary step of a job, with the step it is in.</summary>
    public Action<OplMoveStep>? AfterOplStep { get; set; }

    /// <summary>How long the next Loadout Bay takes to answer after a job's restart; connections until then are closed at once.</summary>
    public TimeSpan OplRestartTakes { get; set; }

    /// <summary>True for a Loadout Bay that never comes back from a job's restart, until <see cref="StartedBy"/>.</summary>
    public bool NeverRestarts { get; set; }

    /// <summary>Whether a job runs, or its restart is still to come.</summary>
    public bool OplJobRuns
    {
        get
        {
            lock (_oplLock)
            {
                return _oplJob is { Running: true };
            }
        }
    }

    /// <summary>The request each OPL_MOVE and OPL_SWITCH taken carried: its command, the partition to go to, its MB, OPL's, the date and the tag.</summary>
    public Recorded<(uint Command, string To, int Megabytes, string From, string Date, string Tag)> OplRequests { get; } = new();

    /// <summary>Each OPL_CANCEL that came: whether it is a settle, and the job it names.</summary>
    public Recorded<(bool Settles, string Id)> OplCancels { get; } = new();

    public void RestartsAfter(TimeSpan time) => OplRestartTakes = time;

    /// <summary>A Loadout Bay of this version in the partition's <c>APPS/Loadout-Bay</c>: the one that runs once it is started from there.</summary>
    public void PutBay(string partition, string version)
    {
        var folder = "hdd0:" + partition;
        foreach (var name in new[] { string.Empty, "/APPS", "/APPS/Loadout-Bay" })
        {
            PathFolders.Add(folder + name);
        }

        PathFiles[BayIn(partition)] = BayElf(version);
    }

    /// <summary>
    /// The PS2 is started again and somebody, or something, starts Loadout Bay: from <paramref name="partition"/>'s
    /// <c>APPS/Loadout-Bay</c>, or for null from where <see cref="ConsoleInfo"/> says. It does nothing by itself.
    /// </summary>
    public void StartedBy(BayStart how, string? partition = null)
    {
        lock (_oplLock)
        {
            _oplJob = null;
            Start(how, partition is null ? null : BayIn(partition), string.Empty);
        }

        DropConnection();
    }

    /// <summary>The PS2 goes off, and is started again from its menu: the memory is gone, and the disk is as it was.</summary>
    public void PowerOff() => StartedBy(BayStart.Launcher);

    /// <summary>The connection ends, as when the PC or the network goes away; a job goes on.</summary>
    public void DropConnection()
    {
        _dropped = true;
        try
        {
            _served?.Client?.Shutdown(SocketShutdown.Both);
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            // It ended by itself.
        }
    }

    /// <summary>
    /// The PS2 goes off (<see cref="PowerOff"/>) after so many more elementary steps of a job or of a settle, the last of them
    /// done: <see cref="WasCut"/>.
    /// </summary>
    public void CutOplJobAfter(int steps)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(steps, 1);
        _oplCutIn = steps;
    }

    /// <summary>
    /// The job fails once at this step, at the file <paramref name="path"/> (in the partition, wire form) or for an empty one at
    /// the step's first: with <paramref name="why"/>, or for null the reason Loadout Bay most likely gives such a status there.
    /// </summary>
    public void FailOplStep(OplMoveStep step, int status, string path = "", OplMoveWhy? why = null) => _oplFault = (step, status, path, why);

    /// <summary>Moves the job on by so many elementary steps, with no PC asking: whether it still runs.</summary>
    public bool StepOplJob(int steps = 1)
    {
        lock (_oplLock)
        {
            try
            {
                Advance(steps);
            }
            catch (OplCutException)
            {
                GoneOff();
            }

            return _oplJob is { Running: true };
        }
    }

    // The PS2 went off in a job or a settle (CutOplJobAfter).
    private sealed class OplCutException : Exception;

    private static string BayIn(string partition) => "hdd0:" + partition + "/APPS/Loadout-Bay/loadout-bay.elf";

    // A new run of Loadout Bay. Its version is the one of the file it is started from, where that says one.
    private void Start(BayStart how, string? path, string tag)
    {
        _bayPath = path;
        _bayStart = how;
        _bayStarts++;
        _bayDownUntil = DateTime.MinValue;
        RunTag = tag;
        var from = path ?? InfoValue(ConsoleInfo, "bay");
        var file = from is not null && PathFiles.TryGetValue(from, out var bytes) ? Encoding.Latin1.GetString(bytes) : string.Empty;
        Runs(file);
    }

    // The Loadout Bay of this file runs now.
    private void Runs(string file)
    {
        Version = file.StartsWith(BayMagic, StringComparison.Ordinal) ? file[BayMagic.Length..].TrimEnd('\0') : Version;
        Started?.Invoke(Version);
    }

    /// <summary>Told the version of each Loadout Bay that starts, before it answers: an older one knows fewer commands.</summary>
    public Action<string>? Started { get; set; }

    /// <summary>The ELF of a Loadout Bay of this version, as a Loadout brings one: that version runs once it was sent and started.</summary>
    public static byte[] BayElf(string version) => Encoding.Latin1.GetBytes(BayMagic + version + "\0");

    private void GoneOff()
    {
        WasCut = true;
        _oplJob = null;
        Start(BayStart.Launcher, null, string.Empty);
    }

    private bool BayIsDown => DateTime.UtcNow < _bayDownUntil;

    private static string? InfoValue(string info, string key) =>
        info.Split('\n').FirstOrDefault(line => line.StartsWith(key + "=", StringComparison.Ordinal)) is { } found && found.Length > key.Length + 1
            ? found[(key.Length + 1)..]
            : null;

    // ConsoleInfo with what the job and the starts changed, and the lines of OPL's move. A text that has those keeps its own.
    private string ConsoleInfoNow()
    {
        lock (_oplLock)
        {
            var info = ConsoleInfo;
            if (!KnowsOplMove)
            {
                return info;
            }

            var uses = OplUses();
            if (PathFiles.ContainsKey(OplSettingPath) && InfoValue(info, "opl_partition") is { } said && said != (uses ?? "+OPL"))
            {
                info = WithInfo(info, "opl_partition", uses ?? "+OPL");
                info = PlaceSpaces.TryGetValue("hdd0:" + uses, out var room) ? WithInfo(info, "opl_free", room.Free.ToString(CultureInfo.InvariantCulture)) : info;
            }

            info = _bayPath is null ? info : WithInfo(info, "bay", _bayPath);
            info = DiskChangeWaits ? WithInfo(info, "apa_held", "1") : info;
            info = _bayStarts > 0 && InfoValue(info, "bay_started") is { } started
                ? WithInfo(info, "bay_started", (long.Parse(started, CultureInfo.InvariantCulture) + (_bayStarts * 100L)).ToString(CultureInfo.InvariantCulture))
                : info;
            if (InfoValue(info, "opl_move") is not null)
            {
                return info;
            }

            var start = RunTag.Length > 0 ? BayStart.Tag : _bayStart;
            return info + (info.EndsWith('\n') ? string.Empty : "\n") + "bay_start=" + start.ToString().ToLowerInvariant() + "\n"
                + (Disk is null ? string.Empty : OplInfo(uses));
        }
    }

    private static string WithInfo(string info, string key, string value)
    {
        var lines = info.Split('\n').Where(line => line.Length > 0).ToList();
        var at = lines.FindIndex(line => line.StartsWith(key + "=", StringComparison.Ordinal));
        lines.RemoveAll(line => line.StartsWith(key + "=", StringComparison.Ordinal));
        lines.Insert(at < 0 ? lines.Count : at, key + "=" + value);
        return string.Join('\n', lines) + "\n";
    }

    private string OplInfo(string? uses) => OplMoveInfo(uses) + (OplLost() switch { 0 => string.Empty, 1 => "opl_setting=lost\n", _ => "opl_setting=unread\n" });

    // is_lost: 1 where OPL's setting can be read and holds none, or is gone though something tells of one; 0; or -1 where it can't be known.
    private int OplLost()
    {
        if (OplSettingUnread)
        {
            return -1;
        }

        var whole = TryRecord(out var record);
        if (PathFiles.TryGetValue(OplSettingPath, out var setting))
        {
            return setting.Length >= 512 ? -1 : FakeOplRules.Partition(setting) is null && setting.AsSpan().IndexOf("hdd_partition"u8) < 0 ? 1 : 0;
        }

        return !whole || PathFiles.ContainsKey(OplLostPath)
            || (record is not null && (!FakeOplRules.Knows(record, "+OPL", []) || FakeOplRules.Judge(record, "+OPL").Now == OplMoveNow.Elsewhere)) ? 1 : 0;
    }

    // Whether a job that was cut isn't settled (oplmove_unsettled).
    private bool OplUnsettled() =>
        OplUses() is { } uses && TryRecord(out var record) && record is not null && OplKnows(record, uses)
        && FakeOplRules.Judge(record, uses).Now is OplMoveNow.Stopped or OplMoveNow.Switched;

    // oplmove_holds: whether a partition must stay, or its name stay free, until OPL's last change is settled, or its setting is there again.
    private bool OplHolds(string name) =>
        KnowsOplMove && TryRecord(out var record) && record is not null && (record.From == name || record.To == name || record.Left.Any(left => left.Name == name))
        && OplMaySettle(record);

    // may_settle: whether a settle may still have to do with the record's job, also while OPL's setting can't be read or its file is gone.
    private bool OplMaySettle(FakeOplRecord record) =>
        OplUses() is not { } uses || FakeOplRules.Judge(record, uses).Now is OplMoveNow.Stopped or OplMoveNow.Switched
        || (!PathFiles.ContainsKey(OplSettingPath) && FakeOplRules.Judge(record, uses).Now == OplMoveNow.Elsewhere);

    // oplmove_would_remove: whether a settle takes a partition away with whatever is in it, judged as one that finds OPL's setting where the
    // job began.
    private bool OplWouldRemove(string name) =>
        TryRecord(out var record) && record is { End: OplMoveEnd.Moving } && record.To == name && OplUses() != name && OplMaySettle(record) && OplListed(name)
        && FakeOplRules.IsOurs(record, record.From, OplOpens(name), OplMarkOf(name), OplHoldsNothing(name));

    /// <summary>The file Loadout Bay was started from, where CONSOLE_INFO tells it.</summary>
    public string? BayFile => _bayPath ?? InfoValue(ConsoleInfo, "bay");

    // What a change of a path meets once the guard lets it: a partition the disk is about to take away, or, before the settle, __common
    // and the partition that settle would remove, where only the delete of a file that isn't kept goes on.
    private (int Status, byte[] Payload)? HeldBack(string path, bool deletesFile = false)
    {
        if (DiskTakes is { } takes && (path + "/").StartsWith("hdd0:" + takes + "/", StringComparison.Ordinal))
        {
            return (BayWire.StatusChangeHeld, []);
        }

        if (!KnowsOplMove || deletesFile || !path.StartsWith("hdd0:", StringComparison.Ordinal))
        {
            return null;
        }

        var partition = path["hdd0:".Length..].Split('/')[0];
        lock (_oplLock)
        {
            return (partition == "__common" ? OplUnsettled() : OplWouldRemove(partition)) ? (BayWire.StatusBusy, []) : null;
        }
    }

    // oplrec_info.
    private string OplMoveInfo(string? uses)
    {
        if (uses is null || !TryRecord(out var record) || !OplKnows(record, uses))
        {
            return "opl_move=unread\n";
        }

        var (now, whole) = FakeOplRules.Judge(record, uses);
        var text = "opl_move=" + now.ToString().ToLowerInvariant();
        text += record is null ? "\n" : "|" + string.Join('|', record.IsSwitch ? "switch" : "move", record.From, record.To, record.Megabytes, record.Date,
            FakeOplRecord.State(record.End), (int)record.Why, record.Status, record.Removed, record.Id) + "\n";
        text += whole is null ? string.Empty : "opl_whole=" + whole + "\n";
        text += string.Concat((record?.Left ?? []).Select(left => $"opl_left={left.Name}|{left.Date}\n"));
        var first = 0UL;
        foreach (var partition in Partitions ?? [])
        {
            var end = first + ((ulong)partition.Megabytes * FakePartition.SectorsPerMegabyte);
            if (partition is { Sub: false, Kind: not FakePartitionKind.Gap } && (partition.Name == uses || record?.Left.Any(left => left.Name == partition.Name) == true))
            {
                text += $"opl_at={partition.Name}|{first}|{end}\n";
            }

            first = end;
        }

        return text;
    }

    // The partition OPL uses, or null where that can't be known for sure (read_setting).
    private string? OplUses() =>
        OplSettingUnread ? null
        : PathFiles.TryGetValue(OplSettingPath, out var setting) ? setting.Length < 512 ? FakeOplRules.Partition(setting) : null
        : _oplPartition;

    // The record on the disk, null for none: false for a file that isn't one. The end a settle put beside it stands above one that says
    // "moving".
    private bool TryRecord(out FakeOplRecord? record)
    {
        record = null;
        if (!PathFiles.TryGetValue(OplRecordPath, out var text))
        {
            return true;
        }

        record = FakeOplRecord.Parse(text);
        record = OplEndedBeside(record) ?? record;
        return record is not null;
    }

    private FakeOplRecord? OplEndedBeside(FakeOplRecord? record) =>
        record is { End: OplMoveEnd.Moving } && PathFiles.TryGetValue(OplEndedPath, out var text)
            && FakeOplRecord.Parse(text) is { End: not OplMoveEnd.Moving } ended && ended.Id == record.Id ? ended : null;

    // oplrec_knows: whether conf_hdd.cfg's text is one the record of a job that was cut knows.
    private bool OplKnows(FakeOplRecord? record, string uses) =>
        record is null || FakeOplRules.Knows(record, uses, PathFiles.GetValueOrDefault(OplSettingPath, []));

    // The names Loadout puts in __common/OPL.
    private static readonly string[] OplOwnNames = ["conf_hdd.cfg", "conf_hdd.cfg.part", "loadout-opl.cfg", "loadout-opl.cfg.part", "loadout-opl.cfg.bak"];

    private List<string> OplFolderNames()
    {
        const string Folder = "hdd0:__common/OPL/";
        return [.. FilePaths.Concat(PathFolders)
            .Where(path => path.StartsWith(Folder, StringComparison.Ordinal) && !path[Folder.Length..].Contains('/', StringComparison.Ordinal))
            .Select(path => BayWire.UnescapeName(path[Folder.Length..]))];
    }

    // folder_fits: whether __common/OPL is small enough for a rename over a file, and as a move starts also for the names to come.
    private bool OplFolderFits(bool starting)
    {
        if (!PathFolders.Contains("hdd0:__common/OPL"))
        {
            return true;
        }

        var names = OplFolderNames();
        var size = OplFolderGrew ? 1536 : 24;
        foreach (var takes in names.Select(FakeOplRules.NameBytes))
        {
            size = (size % 512) + takes > 512 ? ((size + 511) / 512 * 512) + takes : size + takes;
        }

        var used = 24 + names.Concat(OplOwnNames.Except(names)).Sum(FakeOplRules.NameBytes) + (2 * FakeOplRules.NameBytes("loadout-opl.cfg.part")) + 128;
        return size <= 1024 && !(starting && used > 1024);
    }

    private bool OplListed(string name) =>
        Partitions?.Exists(partition => partition is { Sub: false, Kind: not FakePartitionKind.Gap } && partition.Name == name) ?? PathFolders.Contains("hdd0:" + name);

    private bool OplListedInAnyCase(string name) =>
        OplListed(name) || Partitions?.Exists(partition => partition.Kind is not FakePartitionKind.Gap && partition.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) == true;

    // A partition mounts once its top folder is there, as PATH commands see it.
    private bool OplOpens(string name) => OplListed(name) && PathFolders.Contains("hdd0:" + name);

    // ---- The commands ----

    private const string OplUnknownReason = "Loadout couldn't read which partition OPL uses, so it leaves OPL's partitions as they are.";

    private const string OplTargetReason = "OPL goes back only to a partition it used before, or to one that Loadout finished copying.";

    private const string OplHalfReason = "Loadout didn't finish copying OPL's files to this partition, so choose the one OPL used before.";

    private const string OplChoiceReason = "OPL's setting is lost, so OPL can't find its files. Loadout writes it anew, and OPL then uses this partition.";

    // refuse_full: whether files are there that somebody can delete.
    private (int Status, byte[] Payload) OplFull() => PartRefusal(
        BayWire.StatusFolderFull,
        OplFolderNames().Exists(name => !OplOwnNames.Contains(name) && !name.StartsWith("conf_hdd.cfg.lost", StringComparison.Ordinal))
            ? "OPL's settings folder, __common/OPL, has no safe room for this change. Deleting files there can help, the newest first."
            : "OPL's settings folder, __common/OPL, grew too big to change OPL's partition safely. Deleting files there no longer helps.");

    private static bool PassesOplJob(uint command) => command is BayWire.CommandHello or BayWire.CommandOplStatus or BayWire.CommandOplCancel;

    private (int Status, byte[] Payload) OplCommand(uint command, byte[] request)
    {
        lock (_oplLock)
        {
            return command switch
            {
                _ when OplFailsWith != 0 => (OplFailsWith, []),
                BayWire.CommandOplStatus => OplStatus(request),
                BayWire.CommandOplCancel => OplCancel(request),
                _ when OplReasonsLeftOut => (OplBegin(command == BayWire.CommandOplSwitch, request).Status, []),
                _ => OplBegin(command == BayWire.CommandOplSwitch, request),
            };
        }
    }

    // opljob_move and opljob_switch, in their order.
    private (int Status, byte[] Payload) OplBegin(bool isSwitch, byte[] request)
    {
        var at = isSwitch ? 4 : 8;
        if (request.Length != (isSwitch ? BayWire.OplSwitchRequestBytes : BayWire.OplMoveRequestBytes)
            || PartName(request.AsSpan(at, BayWire.PartNameFieldBytes)) is not { } to
            || PartName(request.AsSpan(at + BayWire.PartNameFieldBytes, BayWire.PartNameFieldBytes)) is not { } from)
        {
            return (BayWire.StatusInvalid, []);
        }

        var flags = BinaryPrimitives.ReadUInt32LittleEndian(request);
        var megabytes = isSwitch ? 0 : BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(4));
        if (isSwitch && (flags & BayWire.OplFlagChosen) != 0)
        {
            return OplChoose(from, to, flags);
        }

        var rest = request.AsSpan(at + (2 * BayWire.PartNameFieldBytes));
        var date = BayWire.NulText(rest[..BayWire.OplDateBytes]);
        var id = BayWire.NulText(rest[BayWire.OplDateBytes..]);
        _oplAsked = true;
        OplRequests.Add((isSwitch ? BayWire.CommandOplSwitch : BayWire.CommandOplMove, to, (int)megabytes, from, date, id));
        var stays = isSwitch && from == to;
        if ((flags & ~BayWire.PathFlagConfirmed) != 0 || (!isSwitch && megabytes is not (512 or 1024 or 2048 or 4096 or 8192))
            || id.Length is 0 or > BayWire.RunTagBytes || !id.All(char.IsAsciiLetterOrDigit)
            || (date.Length > 0 && OplMoveRecord.Day(date) is null)
            || !FakeOplRules.NameOk(to) || !FakeOplRules.NameOk(from) || (from == to && !stays))
        {
            return (BayWire.StatusInvalid, []);
        }

        if (Disk is null)
        {
            return (BayWire.StatusNoDevice, []);
        }

        if (InstallOpen)
        {
            return (BayWire.StatusBusy, []);
        }

        var uses = OplUses();
        var refusal = PartitionsOnApaJail ? ApaJailVerdict.Reason
            : uses is null ? OplUnknownReason
            : uses[0] != '+' ? "OPL keeps its files in a folder of a partition that other programs may share, so Loadout doesn't move them."
            : BayPlaceUnknown ? "Loadout Bay can't tell which partition it was started from, so Loadout leaves OPL's partitions as they are."
            : null;
        if (refusal is not null)
        {
            return PartRefusal(BayWire.StatusAccessDenied, refusal);
        }

        if (uses != from)
        {
            return (BayWire.StatusStale, []);
        }

        // A move's, before the question, as no answer to it helps. First a job that was cut: its unfinished partition may have the only
        // place, or the name.
        if (!isSwitch && (OplUnsettled() || OplListedInAnyCase(to)))
        {
            return (OplUnsettled() ? BayWire.StatusBusy : BayWire.StatusExists, []);
        }

        if (!isSwitch && PartitionFit((int)megabytes).Status is var fit and not 0)
        {
            return PartRefusal(
                BayWire.StatusTooLarge,
                SafeLimitUnknown ? "Loadout couldn't read where new partitions are safe on this hard disk, so it makes none."
                    : fit == BayWire.StatusInvalid ? "This hard disk can't have a partition of that size." : "The hard disk has no free place in one piece for a partition of that size.");
        }

        if (flags == 0)
        {
            return PartRefusal(
                BayWire.StatusCancelled,
                isSwitch ? "This switches OPL to another partition, with the apps, artwork, settings and memory cards that are there."
                    : "This copies everything OPL has into a new partition, then switches OPL to it.");
        }

        if (!isSwitch && (to == "+OPL" || to[0] != '+'))
        {
            return (BayWire.StatusInvalid, []);
        }

        var whole = TryRecord(out var old);
        var record = new FakeOplRecord(id, isSwitch, from, to, (int)megabytes, date, OplMoveEnd.Moving, OplMoveWhy.None, 0, 0, []);
        if (!stays)
        {
            if (!OplKnows(old, uses))
            {
                return PartRefusal(BayWire.StatusAccessDenied, isSwitch ? OplTargetReason : OplUnknownReason);
            }

            var setting = PathFiles.GetValueOrDefault(OplSettingPath, []);
            if (FakeOplRules.Setting(setting, to) is not { } next)
            {
                return (BayWire.StatusNoSpace, []);
            }

            if (!OplFolderFits(starting: !isSwitch))
            {
                return OplFull();
            }

            record = record with { Before = FakeOplRules.Sum(setting), After = FakeOplRules.Sum(next), Left = FakeOplRules.TakeOver(old, uses) };
            if (isSwitch)
            {
                if (OplMayGoTo(old, uses, to) is var refused and not 0)
                {
                    return refused == BayWire.StatusAccessDenied
                        ? PartRefusal(refused, OplTargetReason)
                        : (refused, []);
                }
            }

            // A new record would forget what a cut job left: that one is settled first.
            if (FakeOplRules.Judge(old, uses).Now is OplMoveNow.Stopped or OplMoveNow.Switched)
            {
                return (BayWire.StatusBusy, []);
            }

            record = isSwitch ? record : record with { Left = [.. record.Left.Where(left => left.Name != to)] };
        }
        else if (whole && old is not null)
        {
            // Only what a cut job left is settled; the job is over at once.
            if (!OplKnows(old, uses))
            {
                return (BayWire.StatusIo, []);
            }

            _oplWritten = 0;
            Drain(Settle(old, uses));
            if (_oplWritten != 0)
            {
                return (_oplWritten, []);
            }
        }

        _oplJob = new OplJob(record) { Running = !stays, Step = isSwitch ? OplMoveStep.Switch : OplMoveStep.List };
        if (stays)
        {
            // A warning of the disk outlives the job it was met in.
            var kept = TryRecord(out var settled) && settled is { Why: OplMoveWhy.Refused or OplMoveWhy.RefusedOrCut } ? settled : null;
            _oplJob.Record = record with { End = OplMoveEnd.Done, Why = kept?.Why ?? OplMoveWhy.None, Status = kept?.Status ?? 0 };
            EndOfOplJob(_oplJob);
        }
        else
        {
            _oplJob.Steps = Run(_oplJob, !whole).GetEnumerator();
        }

        return (0, []);
    }

    // opljob_switch with its flag "chosen", and oplmove_choose: all of it is done with the answer.
    private (int Status, byte[] Payload) OplChoose(string from, string to, uint flags)
    {
        if ((flags & ~(BayWire.PathFlagConfirmed | BayWire.OplFlagChosen)) != 0 || from != to || !FakeOplRules.NameOk(to))
        {
            return (BayWire.StatusInvalid, []);
        }

        if (Disk is null || InstallOpen)
        {
            return (Disk is null ? BayWire.StatusNoDevice : BayWire.StatusBusy, []);
        }

        if (PartitionsOnApaJail || OplLost() < 0)
        {
            return PartRefusal(BayWire.StatusAccessDenied, PartitionsOnApaJail ? ApaJailVerdict.Reason : OplUnknownReason);
        }

        if (to[0] != '+' || OplLost() == 0)
        {
            return (to[0] != '+' ? BayWire.StatusInvalid : BayWire.StatusStale, []);
        }

        if (!OplOpens(to) || DiskTakes == to)
        {
            return (!OplListed(to) ? BayWire.StatusNotFound : DiskTakes == to ? BayWire.StatusChangeHeld : BayWire.StatusInvalid, []);
        }

        _ = TryRecord(out var record);
        var (mark, whole) = (OplMarkOf(to), OplMarkOf(to, OplWholeMark));
        if ((record is { IsSwitch: false, End: not OplMoveEnd.Done, Ready: false } && mark == record.Id)
            || (mark is not null && !(record is not null && FakeOplRules.MaySwitch(record, string.Empty, to)) && (mark.Length == 0 || mark != whole)))
        {
            return PartRefusal(BayWire.StatusAccessDenied, OplHalfReason);
        }

        string[] own = ["CFG", "ART", "VMC", "CD", "DVD", "THM", "LNG", "CHT"];
        if (!own.Any(folder => PathFolders.Contains("hdd0:" + to + "/" + folder)) && !HasFile("hdd0:" + to + "/conf_opl.cfg"))
        {
            return (BayWire.StatusNotFound, []);
        }

        if ((flags & BayWire.PathFlagConfirmed) == 0)
        {
            return PartRefusal(BayWire.StatusCancelled, OplChoiceReason);
        }

        if (!OplFolderFits(starting: false))
        {
            return OplFull();
        }

        var lost = Enumerable.Range(1, 9).Select(number => OplLostPath + (number == 1 ? string.Empty : number.ToString(CultureInfo.InvariantCulture)))
            .FirstOrDefault(path => !PathFiles.ContainsKey(path));
        if (PathFiles.ContainsKey(OplSettingPath) && lost is null)
        {
            return (BayWire.StatusExists, []);
        }

        _oplWritten = 0;
        Drain(Choose(record, to, lost));
        if (_oplWritten != 0)
        {
            return _oplWritten == BayWire.StatusFolderFull ? OplFull() : (_oplWritten, []);
        }

        _oplJob = null;
        return (0, []);
    }

    private IEnumerable<bool> Choose(FakeOplRecord? record, string to, string? lost)
    {
        if (record is { End: OplMoveEnd.Moving })
        {
            record = record.Why == OplMoveWhy.Refused ? record : record with { Why = OplMoveWhy.RefusedOrCut, Status = 0 };
            record = (record.IsSwitch || record.Ready) && record.To == to ? FakeOplRules.Switched(record)
                : record.IsSwitch ? record with { End = OplMoveEnd.Cancelled }
                : TellLeft(record, OplGone(record.To)) with { End = OplMoveEnd.Cancelled };
            foreach (var _ in WriteRecord(record, keepsOld: false))
            {
                yield return false;
            }

            if (_oplWritten != 0)
            {
                yield break;
            }
        }

        PathFolders.Add("hdd0:__common");
        if (PathFolders.Add("hdd0:__common/OPL"))
        {
            yield return false;
        }

        if (!OplFolderFits(starting: false))
        {
            _oplWritten = BayWire.StatusFolderFull;
            yield break;
        }

        if (PathFiles.Remove(OplSettingPath, out var old))
        {
            PathFiles[lost!] = old;
            yield return false;
        }

        if (CommonIsFull)
        {
            _oplWritten = BayWire.StatusNoSpace;
            yield break;
        }

        PathFiles[OplSettingPath + ".part"] = [];
        yield return false;
        PathFiles[OplSettingPath + ".part"] = Encoding.ASCII.GetBytes("hdd_partition=" + to + "\r\n");
        yield return false;
        if (!OplFolderFits(starting: false))
        {
            _oplWritten = BayWire.StatusFolderFull;
            yield break;
        }

        PathFiles.Remove(OplSettingPath + ".part", out var text);
        PathFiles[OplSettingPath] = text!;
        yield return false;
    }

    // is_gone: nothing is while the disk waits with a change.
    private bool OplGone(string name) => !OplListed(name) && !DiskChangeWaits;

    // tell_removed.
    private FakeOplRecord TellRemoved(FakeOplRecord record, bool gone) =>
        record with { Removed = gone ? 1 : 0, Status = !gone && record.Status == 0 && DiskChangeWaits ? BayWire.StatusChangeHeld : record.Status };

    // tell_left: a whole copy stays, as OPL may have used it since.
    private FakeOplRecord TellLeft(FakeOplRecord record, bool gone)
    {
        record = TellRemoved(record, gone);
        return gone || !record.Ready || DiskChangeWaits ? record
            : record with { Removed = 2, Left = FakeOplRules.AddLeft(record.Left, record.To, record.Date) };
    }

    // may_go_to: 0, or why OPL isn't switched there.
    private int OplMayGoTo(FakeOplRecord? old, string uses, string to) =>
        !FakeOplRules.MaySwitch(old, uses, to) ? BayWire.StatusAccessDenied
        : !OplListed(to) ? BayWire.StatusNotFound
        : !OplOpens(to) ? BayWire.StatusInvalid
        : DiskTakes == to ? BayWire.StatusChangeHeld
        : old is { IsSwitch: false, End: not OplMoveEnd.Done, Ready: false } && uses != old.To && OplMarkOf(to) == old.Id ? BayWire.StatusAccessDenied
        : OplHoldsNothing(to) ? BayWire.StatusNotFound
        : 0;

    // read_mark: null for none, and empty for a file too long to be one.
    private string? OplMarkOf(string partition, string name = OplMark) =>
        PathFiles.TryGetValue("hdd0:" + partition + "/" + name, out var mark) ? mark.Length > 16 ? string.Empty : Encoding.Latin1.GetString(mark) : null;

    private static bool IsOplMark(string path) => path is OplMark or OplWholeMark;

    private bool OplHoldsNothing(string partition) =>
        !Holds(partition).Any(path => path != "hdd0:" + partition && !IsOplMark(path["hdd0:".Length..][(partition.Length + 1)..]));

    private (int Status, byte[] Payload) OplStatus(byte[] request)
    {
        if (request.Length != 0)
        {
            return (BayWire.StatusInvalid, []);
        }

        _oplAsked = true;
        if (_oplJob is { Running: true, Step: not OplMoveStep.Restart })
        {
            Advance(OplStepsPerStatus);
        }

        var job = _oplJob;
        FakeOplRecord? record = null;
        if (job is null)
        {
            // By the record on the disk, which an install has.
            var status = Disk is null ? BayWire.StatusNoDevice : InstallOpen ? BayWire.StatusBusy : OplUses() is not { } uses || !TryRecord(out record) || !OplKnows(record, uses) ? BayWire.StatusIo : 0;
            if (status != 0)
            {
                return (status, []);
            }
        }

        record = job?.Record ?? record;
        var payload = new byte[BayWire.OplStatusReplyBytes];
        void Put(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(at), value);
        if (record is not null)
        {
            Put(0, job is { Running: true } ? 1 : 0);
            Put(4, record.IsSwitch ? 2 : 1);
            Put(8, (int)(job?.Step ?? OplMoveStep.None));
            Put(12, job is { MayCancel: true } ? 1 : 0);
            Put(16, job?.FilesDone ?? 0);
            Put(20, job?.Files ?? 0);
            BinaryPrimitives.WriteInt64LittleEndian(payload.AsSpan(24), job?.BytesDone ?? 0);
            BinaryPrimitives.WriteInt64LittleEndian(payload.AsSpan(32), job?.Bytes ?? 0);
            Put(40, (int)record.End);
            Put(44, (int)record.Why);
            Put(48, record.Status);
            Put(52, record.Removed);
            Encoding.ASCII.GetBytes(record.Id).CopyTo(payload, 56);
            Encoding.ASCII.GetBytes(job?.Path ?? string.Empty).CopyTo(payload, 56 + BayWire.RunTagBytes);
        }

        // The PC has heard that Loadout Bay starts again: the connection closes, and the new copy names the job's tag.
        _closeAfterReply = job is { Running: true, Step: OplMoveStep.Restart };
        return (0, payload);
    }

    private (int Status, byte[] Payload) OplCancel(byte[] request)
    {
        var what = request.Length == BayWire.OplCancelRequestBytes ? BinaryPrimitives.ReadUInt32LittleEndian(request) : uint.MaxValue;
        if (what > 1)
        {
            return (BayWire.StatusInvalid, []);
        }

        var id = BayWire.NulText(request.AsSpan(4));
        OplCancels.Add((what == 1, id));
        if (what == 0)
        {
            if (_oplJob is not { Running: true } job)
            {
                return (BayWire.StatusNotFound, []);
            }

            if (id.Length > 0 && id != job.Record.Id && job.Step != OplMoveStep.Restart)
            {
                return (BayWire.StatusStale, []);
            }

            job.Cancelled |= job.MayCancel;
            return (job.MayCancel ? 0 : BayWire.StatusBusy, []);
        }

        if (Disk is null || InstallOpen || _oplJob is { Running: true })
        {
            return (Disk is null ? BayWire.StatusNoDevice : BayWire.StatusBusy, []);
        }

        if (OplUses() is not { } uses || !TryRecord(out var record))
        {
            return (BayWire.StatusIo, []);
        }

        if (record is null || record.Id != id)
        {
            return (record is null ? BayWire.StatusNotFound : BayWire.StatusStale, []);
        }

        if (!OplKnows(record, uses))
        {
            return (BayWire.StatusIo, []);
        }

        if (FakeOplRules.Judge(record, uses).Now is not (OplMoveNow.Stopped or OplMoveNow.Switched))
        {
            return (BayWire.StatusNotFound, []);
        }

        Drain(Settle(record, uses));
        _oplJob = _oplWritten == 0 ? null : _oplJob;
        return (_oplWritten, []);
    }

    // ---- The job, step by step: each yield is one elementary step, true where the engine's own step ends and a cancel is taken ----

    private sealed class OplJob(FakeOplRecord record)
    {
        public FakeOplRecord Record { get; set; } = record;

        public IEnumerator<bool>? Steps { get; set; }

        public bool Running { get; set; }

        public OplMoveStep Step { get; set; }

        public bool MayCancel => Running && !Record.IsSwitch && Step < OplMoveStep.Switch;

        public bool Cancelled { get; set; }

        // The last step done ended one of the engine's own.
        public bool AtStep { get; set; } = true;

        public bool Undone { get; set; }

        public bool Made { get; set; }

        public bool Recorded { get; set; }

        public bool Staged { get; set; }

        public int FilesDone { get; set; }

        public int Files { get; set; }

        public long BytesDone { get; set; }

        public long Bytes { get; set; }

        public string Path { get; set; } = string.Empty;
    }

    // One thing of the partition OPL uses: its path in the partition (wire form), its bytes, null for a folder.
    private sealed record OplItem(string Path, long? Size);

    private void Advance(int steps)
    {
        for (; steps > 0 && _oplJob is { Running: true, Step: not OplMoveStep.Restart } job; steps--)
        {
            if (job is { Cancelled: true, AtStep: true, Undone: false, MayCancel: true })
            {
                job.Steps = Undo(job, OplMoveEnd.Cancelled, OplMoveWhy.None, 0).GetEnumerator();
            }

            if (!job.Steps!.MoveNext())
            {
                EndOfOplJob(job);
                return;
            }

            job.AtStep = job.Steps.Current;
            CountOplStep(job.Step);
        }
    }

    // A settle's steps, done in one request.
    private void Drain(IEnumerable<bool> steps)
    {
        foreach (var _ in steps)
        {
            CountOplStep(OplMoveStep.None);
        }
    }

    private void CountOplStep(OplMoveStep step)
    {
        AfterOplStep?.Invoke(step);
        if (_oplCutIn is { } left)
        {
            _oplCutIn = left > 1 ? left - 1 : null;
            if (left == 1)
            {
                throw new OplCutException();
            }
        }
    }

    // The job is over. A Loadout Bay started from a partition OPL left starts again from the one OPL uses: a PC that watches is told
    // first. One whose connection ended counts as gone at once here, not after the real one's 10 seconds.
    private void EndOfOplJob(OplJob job)
    {
        job.Running = false;
        // The switch to where OPL is already has no record of its own.
        var record = job.Record;
        // One that only this copy knows of a refused write isn't lost with a restart.
        if (record.End != OplMoveEnd.Done || (record.From != record.To && record.Why == OplMoveWhy.Refused)
            || (record.From == record.To && (!TryRecord(out record) || record is null)))
        {
            return;
        }

        var bay = BayFile;
        if (!record!.Left.Any(left => left.Name != job.Record.To && bay?.StartsWith("hdd0:" + left.Name + "/", StringComparison.Ordinal) == true))
        {
            return;
        }

        job.Running = true;
        job.Step = OplMoveStep.Restart;
        if (!_oplAsked)
        {
            RestartBay(string.Empty);
        }
    }

    private void RestartBay(string tag)
    {
        DropConnection();
        var bay = BayFile!;
        var next = "hdd0:" + _oplJob!.Record.To + bay[bay.IndexOf('/', StringComparison.Ordinal)..];
        if (!HasFile(next))
        {
            // Read before anything is reset: this one stays where it is, and the job is done all the same.
            _oplJob.Running = false;
            return;
        }

        _oplJob = null;
        Start(tag.Length > 0 ? BayStart.Tag : BayStart.Restarted, next, tag);
        _bayDownUntil = NeverRestarts ? DateTime.MaxValue : DateTime.UtcNow + OplRestartTakes;
    }

    // What the connection's end leaves to the job: with nobody asking any more, a restart that waited comes without a tag.
    private void OplSessionEnds()
    {
        lock (_oplLock)
        {
            _oplAsked = false;
            if (_oplJob is { Running: true, Step: OplMoveStep.Restart } job)
            {
                RestartBay(_closeAfterReply ? job.Record.Id : string.Empty);
            }

            _closeAfterReply = false;
        }
    }

    // Whether FailOplStep's fault comes now, at this path.
    private bool OplFails(OplJob job, string path, out (OplMoveWhy Why, int Status) fault)
    {
        fault = default;
        if (_oplFault is not { } set || set.Step != job.Step || (set.Path.Length > 0 && set.Path != path))
        {
            return false;
        }

        _oplFault = null;
        fault = (set.Why ?? set.Step switch
        {
            OplMoveStep.List => set.Status == BayWire.StatusIo ? OplMoveWhy.Read : OplMoveWhy.CantCopy,
            OplMoveStep.Make => OplMoveWhy.Make,
            OplMoveStep.Copy => OplMoveWhy.Write,
            OplMoveStep.Compare => set.Status == 0 ? OplMoveWhy.Differs : OplMoveWhy.Read,
            _ => OplMoveWhy.Setting,
        }, set.Status);
        return true;
    }

    private IEnumerable<bool> Fail(OplJob job, OplMoveWhy why, int status, string path)
    {
        job.Path = path;
        return Undo(job, OplMoveEnd.Failed, why, status);
    }

    private IEnumerable<bool> Run(OplJob job, bool keepsOld)
    {
        var record = job.Record;
        var root = "hdd0:" + record.From;
        var made = "hdd0:" + record.To;
        var items = new List<OplItem>();
        IEnumerable<bool>? failure = null;
        if (!record.IsSwitch)
        {
            // The list: folder by folder, the ones in it after it.
            items.Add(new OplItem(string.Empty, null));
            failure = PathFolders.Contains(root) ? null : Fail(job, OplMoveWhy.Read, OplListed(record.From) ? BayWire.StatusInvalid : BayWire.StatusNotFound, string.Empty);
            for (var folder = 0; folder < items.Count && failure is null; folder++)
            {
                if (items[folder].Size is not null)
                {
                    continue;
                }

                if (OplFails(job, items[folder].Path, out var fault))
                {
                    failure = Fail(job, fault.Why, fault.Status, items[folder].Path);
                    break;
                }

                foreach (var item in OplFolder(root, items[folder].Path))
                {
                    if (item.Size is not null && IsOplMark(item.Path))
                    {
                        continue;
                    }

                    var status = OplFails(job, item.Path, out fault) ? fault.Status
                        : item.Path.Split('/').Sum(name => BayWire.UnescapeName(name).Length + 1) - 1 > BayWire.PathMaxBytes ? BayWire.StatusNameTooLong
                        : IsOplMark(item.Path) ? BayWire.StatusInvalid
                        : item.Size > uint.MaxValue ? BayWire.StatusTooLarge
                        : 0;
                    if (status != 0)
                    {
                        failure = Fail(job, fault.Why == OplMoveWhy.None ? OplMoveWhy.CantCopy : fault.Why, status, item.Path);
                        break;
                    }

                    items.Add(item);
                    job.Files += item.Size is null ? 0 : 1;
                    job.Bytes += item.Size ?? 0;
                }

                if (failure is null)
                {
                    yield return true;
                }
            }

            foreach (var step in failure ?? [])
            {
                yield return step;
            }

            if (failure is not null)
            {
                yield break;
            }
        }

        foreach (var _ in WriteRecord(job.Record, keepsOld))
        {
            yield return false;
        }

        job.Recorded = _oplWritten == 0;
        if (!job.Recorded)
        {
            foreach (var step in Fail(job, OplMoveWhy.Record, _oplWritten, string.Empty))
            {
                yield return step;
            }

            yield break;
        }

        job.Step = record.IsSwitch ? OplMoveStep.Switch : OplMoveStep.Make;
        yield return true;
        if (!record.IsSwitch)
        {
            // The driver's make: the entry in the disk's list, then the file system.
            var fit = PartitionFit(record.Megabytes);
            var fails = OplFails(job, string.Empty, out var fault) || PartMakeStatus != 0;
            var status = fit.Status != 0 ? fit.Status : fault.Status != 0 ? fault.Status : PartMakeStatus;
            if (fit.Status == 0)
            {
                AddPartition(record.To, record.Megabytes, fit.Start, opens: OplOldFiles.Count > 0);
                foreach (var old in OplOldFiles)
                {
                    PathFiles[made + "/" + old] = [1];
                }

                yield return false;
                if (fails && PartRemoveStatus == 0)
                {
                    TakePartition(record.To);
                    yield return false;
                }
            }

            if (fails || fit.Status != 0)
            {
                foreach (var step in Fail(job, OplMoveWhy.Make, status, string.Empty))
                {
                    yield return step;
                }

                yield break;
            }

            OpenPartition(record.To, record.Megabytes);
            job.Made = true;
            yield return true;

            foreach (var step in Fill(job, items, root, made))
            {
                if (step is null)
                {
                    yield break;
                }

                yield return step.Value;
            }
        }

        // OPL's setting with the new name, beside the old one.
        var uses = OplUses() is { } named && (named != record.From || FakeOplRules.Sum(PathFiles.GetValueOrDefault(OplSettingPath, [])) == record.Before)
            ? OplUses() : OplUses() is null ? null : string.Empty;
        var setting = uses is null ? null : FakeOplRules.Setting(PathFiles.GetValueOrDefault(OplSettingPath, []), record.To);
        if (OplFails(job, string.Empty, out var stop) || uses != record.From || setting is null)
        {
            var status = stop.Status != 0 ? stop.Status : uses is null ? BayWire.StatusIo : uses != record.From ? BayWire.StatusStale : BayWire.StatusNoSpace;
            foreach (var step in Fail(job, stop.Status != 0 ? stop.Why : OplMoveWhy.Setting, status, string.Empty))
            {
                yield return step;
            }

            yield break;
        }

        job.Staged = true;
        PathFiles[OplSettingPath + ".part"] = [];
        yield return false;
        PathFiles[OplSettingPath + ".part"] = setting;
        if (!OplFolderFits(starting: false))
        {
            yield return false;
            foreach (var step in Fail(job, OplMoveWhy.Setting, BayWire.StatusFolderFull, string.Empty))
            {
                yield return step;
            }

            yield break;
        }

        yield return true;
        if (OplSwitchRefused is { } done)
        {
            // Nothing more is written in __common, and nothing removed: the record there goes on saying that the job isn't over.
            if (done)
            {
                PathFiles.Remove(OplSettingPath + ".part");
                PathFiles[OplSettingPath] = setting;
            }

            job.Record = (done ? FakeOplRules.Switched(job.Record) : job.Record) with { Why = OplMoveWhy.Refused, Status = BayWire.StatusIo };
            yield return true;
            yield break;
        }

        // The one rename. From here on only what conf_hdd.cfg names says what became of the job.
        PathFiles.Remove(OplSettingPath + ".part");
        PathFiles[OplSettingPath] = setting;
        OplSettingUnreadable |= OplSettingBreaksAtSwitch;
        if (OplUses() is null)
        {
            job.Record = job.Record with { Why = OplMoveWhy.Setting, Status = BayWire.StatusIo };
            yield return true;
            yield break;
        }

        yield return true;
        job.Record = Refused(FakeOplRules.Switched(job.Record));
        foreach (var _ in WriteRecord(job.Record, keepsOld: false))
        {
            yield return false;
        }

        if (_oplWritten != 0)
        {
            // OPL is switched all the same; the next settle brings the record up to date.
            job.Record = Refused(job.Record with { Why = OplMoveWhy.Record, Status = _oplWritten });
        }
    }

    // From the mark to the last byte compared; null where it failed, and the job is over.
    private IEnumerable<bool?> Fill(OplJob job, List<OplItem> items, string root, string made)
    {
        PathFiles[made + "/" + OplMark] = [];
        yield return false;
        PathFiles[made + "/" + OplMark] = Encoding.ASCII.GetBytes(job.Record.Id);
        yield return false;

        // Each file in its zones and one more, each folder in two, as the mark of a whole copy.
        var free = OplFreshZones(job.Record.Megabytes);
        var need = 2 + items.Skip(1).Sum(item => item.Size is { } size ? ((size + 8191) / 8192) + 1 : 2)
            + (2L * items.Skip(1).Sum(item => FakeOplRules.NameBytes(BayWire.UnescapeName(item.Path[(item.Path.LastIndexOf('/') + 1)..]))) / 8192);
        PlaceSpaces[made] = new((long)job.Record.Megabytes << 20, free * 8192, 8192, true, 0);
        if (need > free)
        {
            foreach (var step in Fail(job, OplMoveWhy.Room, BayWire.StatusNoSpace, string.Empty))
            {
                yield return step;
            }

            yield return null;
            yield break;
        }

        job.Step = OplMoveStep.Copy;
        yield return true;
        (OplMoveWhy Why, int Status) fault;
        foreach (var folder in items.Skip(1).Where(item => item.Size is null))
        {
            PathFolders.Add(made + "/" + folder.Path);
            yield return true;
        }

        yield return true;

        // The memory cards first, so that each lies in one piece.
        foreach (var cards in new[] { true, false })
        {
            foreach (var file in items.Where(item => item.Size is not null && item.Path.StartsWith("VMC/", StringComparison.Ordinal) == cards))
            {
                var (from, to) = (root + "/" + file.Path, made + "/" + file.Path);
                var fails = OplFails(job, file.Path, out fault);
                PathFiles[to] = [];
                yield return false;
                for (var offset = 0L; !fails && offset < file.Size;)
                {
                    var before = offset;
                    offset = Math.Min(offset + OplChunk, file.Size!.Value);
                    if (PathSizes.ContainsKey(from))
                    {
                        PathFiles.Remove(to);
                        PathSizes[to] = offset;
                    }
                    else
                    {
                        PathFiles[to] = PathFiles[from][..(int)offset];
                    }

                    job.BytesDone += offset - before;
                    if (offset < file.Size)
                    {
                        yield return true;
                    }
                }

                if (fails)
                {
                    foreach (var step in Fail(job, fault.Why, fault.Status, file.Path))
                    {
                        yield return step;
                    }

                    yield return null;
                    yield break;
                }

                if (PathDates.TryGetValue(from, out var date))
                {
                    PathDates[to] = date;
                }

                var room = PlaceSpaces[made];
                PlaceSpaces[made] = room with { Free = room.Free - ((((file.Size!.Value + 8191) / 8192) + 1) * 8192) };
                job.FilesDone++;
                yield return true;
            }

            yield return true;
        }

        job.Step = OplMoveStep.Compare;
        (job.FilesDone, job.BytesDone) = (0, 0);
        yield return true;

        // The new partition's folders against the list, then each file's bytes.
        foreach (var folder in items.Where(item => item.Size is null))
        {
            var there = OplFolder(made, folder.Path).Where(item => item.Size is null || !IsOplMark(item.Path)).ToList();
            var asked = items.Skip(1).Where(item => (item.Path.LastIndexOf('/') is >= 0 and var slash ? item.Path[..slash] : string.Empty) == folder.Path).ToList();
            var other = there.Find(item => !asked.Contains(item)) ?? asked.Find(item => !there.Contains(item));
            if (OplFails(job, folder.Path, out fault) || other is not null)
            {
                foreach (var step in Fail(job, other is not null ? OplMoveWhy.Differs : fault.Why, other is not null ? 0 : fault.Status, other?.Path ?? folder.Path))
                {
                    yield return step;
                }

                yield return null;
                yield break;
            }

            yield return true;
        }

        foreach (var file in items.Where(item => item.Size is not null))
        {
            var card = file.Path.StartsWith("VMC/", StringComparison.Ordinal) && file.Path.EndsWith(".bin", StringComparison.Ordinal) && file.Path.LastIndexOf('/') == 3;
            var why = OplFails(job, file.Path, out fault) ? fault.Why
                : card && OplCopyPieces(file.Path) > 10 ? OplMoveWhy.Pieces
                : PathFiles.TryGetValue(root + "/" + file.Path, out var bytes) && !bytes.AsSpan().SequenceEqual(PathFiles.GetValueOrDefault(made + "/" + file.Path, []))
                    ? OplMoveWhy.Differs
                : OplMoveWhy.None;
            if (why != OplMoveWhy.None)
            {
                foreach (var step in Fail(job, why, fault.Status, file.Path))
                {
                    yield return step;
                }

                yield return null;
                yield break;
            }

            for (var left = file.Size!.Value; left > OplChunk; left -= OplChunk)
            {
                job.BytesDone += OplChunk;
                yield return true;
            }

            job.BytesDone += file.Size.Value == 0 ? 0 : ((file.Size.Value - 1) % OplChunk) + 1;
            job.FilesDone++;
            yield return true;
        }

        // From here on a cancel comes too late. The copy says that it is whole, its folders are looked through once more, and the record
        // says that the switch comes next.
        job.Step = OplMoveStep.Switch;
        yield return true;
        PathFiles[made + "/" + OplWholeMark] = [];
        yield return false;
        PathFiles[made + "/" + OplWholeMark] = Encoding.ASCII.GetBytes(job.Record.Id);
        yield return true;

        // A fresh mount.
        yield return true;
        foreach (var _ in items.Where(item => item.Size is null))
        {
            yield return true;
        }

        job.Record = job.Record with { Ready = true };
        foreach (var _ in WriteRecord(job.Record, keepsOld: false))
        {
            yield return false;
        }

        if (_oplWritten != 0)
        {
            foreach (var step in Fail(job, OplMoveWhy.Record, _oplWritten, string.Empty))
            {
                yield return step;
            }

            yield return null;
            yield break;
        }

        yield return true;
    }

    // The files and folders right in a folder of a partition, in name order.
    private List<OplItem> OplFolder(string root, string folder)
    {
        var start = root + "/" + (folder.Length > 0 ? folder + "/" : string.Empty);
        return FilePaths.Select(path => (Path: path, IsFile: true)).Concat(PathFolders.Select(path => (Path: path, IsFile: false)))
            .Where(item => item.Path.StartsWith(start, StringComparison.Ordinal) && item.Path.Length > start.Length && !item.Path[start.Length..].Contains('/', StringComparison.Ordinal))
            .OrderBy(item => item.Path, StringComparer.Ordinal)
            .Select(item => new OplItem(item.Path[(root.Length + 1)..], item.IsFile ? FileSize(item.Path) : null))
            .ToList();
    }

    // undone: what the job made goes, and its record says how it ended.
    private IEnumerable<bool> Undo(OplJob job, OplMoveEnd end, OplMoveWhy why, int status)
    {
        job.Undone = true;
        if (job.Staged && PathFiles.Remove(OplSettingPath + ".part"))
        {
            yield return false;
        }

        // OPL wasn't started meanwhile, so the new partition goes, a whole copy too.
        var record = Refused(job.Record with { End = end, Why = why, Status = status, Ready = false });
        var known = !job.Made || OplUses() is not null;
        if (!record.IsSwitch && job.Made)
        {
            if (OplUses() is { } uses && uses != record.To && PartRemoveStatus == 0)
            {
                TakePartition(record.To);
                yield return false;
            }

            record = TellRemoved(record, known && OplUses() != record.To && OplGone(record.To));
        }
        else if (!record.IsSwitch)
        {
            // One the disk took only a part of isn't in its list, and yet may come.
            record = TellRemoved(record, job.Step != OplMoveStep.Make || (status != BayWire.StatusChangeHeld && OplGone(record.To)));
        }

        // Where OPL's setting can't be read now, the record goes on saying "moving": a settle removes the partition once it can.
        job.Record = Refused(record);
        if (job.Recorded && known)
        {
            foreach (var _ in WriteRecord(job.Record, keepsOld: false))
            {
                yield return false;
            }
        }
    }

    // settle, past its refusals.
    private IEnumerable<bool> Settle(FakeOplRecord record, string uses)
    {
        var now = FakeOplRules.Judge(record, uses).Now;
        if (now is not (OplMoveNow.Stopped or OplMoveNow.Switched))
        {
            yield break;
        }

        // A new text whole beside the setting or the record is a cut right before the rename, or a refused write; the record's may say which.
        var beside = PathFiles.TryGetValue(OplRecordPath + ".part", out var part) && FakeOplRecord.Parse(part) is { } next && next.Id == record.Id ? next : null;
        var cantTell = beside is not null
            || (PathFiles.TryGetValue(OplSettingPath + ".part", out part) && part.Length < 512 && FakeOplRules.Sum(part) == record.After);
        // What the record knows already stands above that. The setting's text beside it goes last where it is a sign.
        var refused = record.Why == OplMoveWhy.Refused || beside?.Why == OplMoveWhy.Refused || _oplJob?.Record is { Why: OplMoveWhy.Refused } known && known.Id == record.Id;
        cantTell |= record.Why == OplMoveWhy.RefusedOrCut;
        record = record with { Why = cantTell ? OplMoveWhy.RefusedOrCut : OplMoveWhy.None, Status = 0 };
        if (!cantTell && PathFiles.Remove(OplSettingPath + ".part"))
        {
            yield return false;
        }

        if (now == OplMoveNow.Switched)
        {
            record = FakeOplRules.Switched(record);
        }
        else
        {
            if (!record.IsSwitch)
            {
                if (OplListed(record.To) && PartRemoveStatus == 0
                    && FakeOplRules.IsOurs(record, uses, OplOpens(record.To), OplMarkOf(record.To), OplHoldsNothing(record.To)))
                {
                    TakePartition(record.To);
                    yield return false;
                }

                record = TellLeft(record, OplGone(record.To));
            }

            record = record with { End = OplMoveEnd.Cancelled };
        }

        foreach (var _ in WriteRecord(refused ? record with { Why = OplMoveWhy.Refused, Status = BayWire.StatusIo } : Refused(record), keepsOld: false))
        {
            yield return false;
        }

        if (cantTell && _oplWritten == 0 && PathFiles.Remove(OplSettingPath + ".part"))
        {
            yield return false;
        }
    }

    private FakeOplRecord Refused(FakeOplRecord record) => OplWritesRefused ? record with { Why = OplMoveWhy.Refused, Status = BayWire.StatusIo } : record;

    // What the last write of the record came to: 0, or that the settings folder holds too many files.
    private int _oplWritten;

    // write_record: a yield after each change of the disk.
    private IEnumerable<bool> WriteRecord(FakeOplRecord record, bool keepsOld)
    {
        _oplWritten = 0;
        PathFolders.Add("hdd0:__common");
        if (PathFolders.Add("hdd0:__common/OPL"))
        {
            yield return false;
        }

        if (!OplFolderFits(starting: false))
        {
            foreach (var step in WriteEnded(record))
            {
                yield return step;
            }

            yield break;
        }

        if (keepsOld && PathFiles.Remove(OplRecordPath, out var old))
        {
            PathFiles[OplRecordPath + ".bak"] = old;
            yield return false;
        }

        if (CommonIsFull)
        {
            _oplWritten = BayWire.StatusNoSpace;
            yield break;
        }

        PathFiles[OplRecordPath + ".part"] = [];
        yield return false;
        PathFiles[OplRecordPath + ".part"] = record.Format();
        yield return false;
        if (!OplFolderFits(starting: false))
        {
            PathFiles.Remove(OplRecordPath + ".part");
            yield return false;
            foreach (var step in WriteEnded(record))
            {
                yield return step;
            }

            yield break;
        }

        PathFiles.Remove(OplRecordPath + ".part", out var text);
        PathFiles[OplRecordPath] = text!;
        yield return false;
    }

    // write_ended: the end of the job that was cut goes beside its record, but not after a write that was refused, or may have been.
    private IEnumerable<bool> WriteEnded(FakeOplRecord record)
    {
        if (record.End == OplMoveEnd.Moving || record.Why is OplMoveWhy.Refused or OplMoveWhy.RefusedOrCut
            || !PathFiles.TryGetValue(OplRecordPath, out var text) || FakeOplRecord.Parse(text) is not { End: OplMoveEnd.Moving } there || there.Id != record.Id)
        {
            _oplWritten = BayWire.StatusFolderFull;
            yield break;
        }

        PathFiles[OplEndedPath] = [];
        yield return false;
        PathFiles[OplEndedPath] = record.Format();
        yield return false;
    }

    // oplmove_forget: a partition PART_REMOVE took away isn't one OPL left any more.
    private void ForgetOplLeft(string name)
    {
        lock (_oplLock)
        {
            if (KnowsOplMove && OplUses() is { } uses && TryRecord(out var record) && record is not null && OplKnows(record, uses)
                && (record.Left.Any(left => left.Name == name) || (record.Ready && record.To == name)))
            {
                Drain(WriteRecord(
                    record with { Left = [.. record.Left.Where(left => left.Name != name)], Ready = record.Ready && (record.To != name || record.End == OplMoveEnd.Moving) },
                    keepsOld: false));
            }
        }
    }
}

/// <summary>
/// The record of the last change of OPL's partition, <c>hdd0:__common/OPL/loadout-opl.cfg</c>, as <c>ps2/src/oplrec.c</c> writes
/// and reads it: a text is one only when writing it again gives the same bytes.
/// </summary>
public sealed record FakeOplRecord(
    string Id, bool IsSwitch, string From, string To, int Megabytes, string Date, OplMoveEnd End, OplMoveWhy Why, int Status, int Removed,
    IReadOnlyList<(string Name, string Date)> Left)
{
    /// <summary>The CRC-32 of conf_hdd.cfg's text as the job began.</summary>
    public uint Before { get; init; }

    /// <summary>The same of the text that switches OPL.</summary>
    public uint After { get; init; }

    /// <summary>A move whose copy was whole, and whose switch came next.</summary>
    public bool Ready { get; init; }

    public static string State(OplMoveEnd end) => end.ToString().ToLowerInvariant();

    public byte[] Format() => Encoding.ASCII.GetBytes(string.Create(
        CultureInfo.InvariantCulture,
        $"id={Id}\njob={(IsSwitch ? "switch" : "move")}\nfrom={From}\nto={To}\nsize_mb={Megabytes}\ndate={Date}\nbefore={Before:x8}\nafter={After:x8}\nstate={State(End)}\nwhy={(int)Why}\nstatus={Status}\nremoved={Removed}\n{(Ready ? "ready=1\n" : string.Empty)}")
            + string.Concat(Left.Select(left => $"left={left.Name}|{left.Date}\n")) + "end=1\n");

    public static FakeOplRecord? Parse(byte[] text)
    {
        var lines = Encoding.Latin1.GetString(text).Split('\n').Select(line => line.Split('=', 2)).Where(line => line.Length == 2).ToList();
        string Value(string key) => lines.Find(line => line[0] == key)?[1] ?? string.Empty;
        int Number(string key) => int.TryParse(Value(key), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ? number : 0;
        uint Sum(string key) => uint.TryParse(Value(key), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var sum) ? sum : 0;
        var record = new FakeOplRecord(
            Value("id"), Value("job") == "switch", Value("from"), Value("to"), Number("size_mb"), Value("date"),
            Enum.TryParse<OplMoveEnd>(Value("state"), ignoreCase: true, out var end) ? end : OplMoveEnd.None,
            (OplMoveWhy)Number("why"), Number("status"), Number("removed"),
            [.. lines.Where(line => line[0] == "left").Select(line => line[1].Split('|', 2)).Select(left => (left[0], left.ElementAtOrDefault(1) ?? string.Empty))])
        {
            Before = Sum("before"),
            After = Sum("after"),
            Ready = Value("ready") == "1",
        };
        return record.IsWhole && record.Format().AsSpan().SequenceEqual(text) ? record : null;
    }

    // record_ok.
    private bool IsWhole =>
        Id.Length is > 0 and <= 16 && Id.All(char.IsAsciiLetterOrDigit) && FakeOplRules.NameOk(From) && FakeOplRules.NameOk(To) && From != To
        && DateOk(Date) && End != OplMoveEnd.None && Status <= 0 && Removed is >= 0 and <= 2 && !(Ready && IsSwitch) && Left.Count <= FakeOplRules.LeftMax
        && Left.All(left => FakeOplRules.NameOk(left.Name) && DateOk(left.Date)) && Left.DistinctBy(left => left.Name).Count() == Left.Count;

    private static bool DateOk(string date) =>
        date.Length == 0 || (date.Length == 10 && date.Select((c, i) => i is 4 or 7 ? c == '-' : char.IsAsciiDigit(c)).All(ok => ok));
}

/// <summary>The rules of <c>ps2/src/oplrec.c</c>, for the fake's job.</summary>
public static class FakeOplRules
{
    public const int LeftMax = 8;

    public static bool NameOk(string name) =>
        name.Length is > 0 and <= BayWire.PartitionNameMaxBytes && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '_' or '.' or '-');

    /// <summary>
    /// The partition conf_hdd.cfg's text names for OPL, or null where OPL's reading of it isn't sure. Simpler than Loadout Bay's:
    /// a prefix block isn't looked at.
    /// </summary>
    public static string? Partition(byte[] text)
    {
        var named = Lines(text).LastOrDefault(Names)?.TrimEnd('\n').TrimEnd('\r').Split('=', 2)[1];
        return named is not null && NameOk(named) && !named.StartsWith("PP.", StringComparison.OrdinalIgnoreCase)
            && (!named.StartsWith("__", StringComparison.Ordinal) || named == "__common") ? named : null;
    }

    /// <summary>conf_hdd.cfg's text with OPL's partition changed (oplrec_setting), or null when it gets longer than OPL's own reader is sure of.</summary>
    public static byte[]? Setting(byte[] text, string name)
    {
        var lines = Lines(text).ToList();
        var end = lines.Count > 0 && lines[0].EndsWith('\n') && !lines[0].EndsWith("\r\n", StringComparison.Ordinal) ? "\n" : "\r\n";
        var changed = "hdd_partition=" + name + end + string.Concat(lines.Where(line => !Names(line)));
        return changed.Length < 512 ? Encoding.Latin1.GetBytes(changed) : null;
    }

    /// <summary>oplrec_sum: the CRC-32 of conf_hdd.cfg's text, 0 for none.</summary>
    public static uint Sum(byte[] text) => text.Length == 0 ? 0 : Discs.Crc32Ieee.Finish(Discs.Crc32Ieee.Append(Discs.Crc32Ieee.Start, text));

    /// <summary>oplrec_knows.</summary>
    public static bool Knows(FakeOplRecord record, string uses, byte[] text) =>
        record.End != OplMoveEnd.Moving || (uses != record.From && uses != record.To)
        || Sum(text) == (uses == record.From ? record.Before : record.After)
        || Encoding.Latin1.GetString(text) == "hdd_partition=" + uses + "\r\n";

    /// <summary>What a name takes in a PFS folder.</summary>
    public static int NameBytes(string name) => (name.Length + 11) & ~3;

    private static IEnumerable<string> Lines(byte[] text)
    {
        var all = Encoding.Latin1.GetString(text);
        all = all.StartsWith("\u00EF\u00BB\u00BF", StringComparison.Ordinal) ? all[3..] : all;
        for (var at = 0; at < all.Length;)
        {
            var end = all.IndexOf('\n', at) is >= 0 and var found ? found + 1 : all.Length;
            yield return all[at..end];
            at = end;
        }
    }

    private static bool Names(string line) => line.TrimStart(' ', '\t').StartsWith("hdd_partition=", StringComparison.Ordinal);

    /// <summary>oplrec_judge.</summary>
    public static (OplMoveNow Now, string? Whole) Judge(FakeOplRecord? record, string? uses)
    {
        if (uses is null || record is null)
        {
            return (uses is null ? OplMoveNow.Unread : OplMoveNow.None, null);
        }

        if (record.End == OplMoveEnd.Moving && (uses == record.From || uses == record.To))
        {
            return (uses == record.From ? OplMoveNow.Stopped : OplMoveNow.Switched, null);
        }

        if (record.End != OplMoveEnd.Moving && uses == (record.End == OplMoveEnd.Done ? record.To : record.From))
        {
            return (OplMoveNow.Ended, null);
        }

        // A copy that was whole may be the one OPL used last, before its setting was lost.
        return (OplMoveNow.Elsewhere, record.End == OplMoveEnd.Done || record is { End: OplMoveEnd.Moving, Ready: true } ? record.To : record.From);
    }

    /// <summary>oplrec_may_switch.</summary>
    public static bool MaySwitch(FakeOplRecord? record, string? uses, string name) =>
        uses is not null && name.Length > 0
        && (name == uses
            || (record is not null
                && (name == record.To ? record.IsSwitch || record.End == OplMoveEnd.Done || record.Ready
                    : record.Left.Any(left => left.Name == name) || name == record.From)));

    /// <summary>oplrec_is_ours.</summary>
    public static bool IsOurs(FakeOplRecord? record, string? uses, bool opens, string? mark, bool empty) =>
        record is { IsSwitch: false, Ready: false } && Judge(record, uses).Now == OplMoveNow.Stopped && (!opens || empty || mark == record.Id);

    /// <summary>oplrec_take_over.</summary>
    public static IReadOnlyList<(string Name, string Date)> TakeOver(FakeOplRecord? old, string uses)
    {
        if (old is null)
        {
            return [];
        }

        var (now, whole) = Judge(old, uses);
        var left = now == OplMoveNow.Switched ? AddLeft(old.Left, old.From, old.Date)
            : whole == old.To && old.End == OplMoveEnd.Moving ? AddLeft(AddLeft(old.Left, old.From, string.Empty), old.To, old.Date)
            : whole is not null ? AddLeft(old.Left, whole, string.Empty) : old.Left;
        return [.. left.Where(one => one.Name != uses)];
    }

    /// <summary>The record of a job whose switch was made.</summary>
    public static FakeOplRecord Switched(FakeOplRecord record) => record with
    {
        End = OplMoveEnd.Done,
        Removed = 0,
        Ready = false,
        Left = AddLeft([.. record.Left.Where(left => left.Name != record.To)], record.From, record.Date),
    };

    /// <summary>oplrec_add_left.</summary>
    public static IReadOnlyList<(string Name, string Date)> AddLeft(IReadOnlyList<(string Name, string Date)> left, string name, string date) =>
        [(name, date), .. left.Where(one => one.Name != name).Take(LeftMax - 1)];
}
