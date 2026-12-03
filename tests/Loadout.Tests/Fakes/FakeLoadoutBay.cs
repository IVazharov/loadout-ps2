using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Loadout.Bay;

namespace Loadout.Fakes;

/// <summary>
/// Loadout Bay's control port on loopback, answering the way <c>ps2/src/control.c</c> does:
/// one connection at a time, nothing but HELLO before a matching HELLO.
/// </summary>
public sealed class FakeLoadoutBay : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly TcpListener _dataListener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _serveTask;

    public FakeLoadoutBay(
        uint protocolVersion = BayWire.ProtocolVersion,
        string version = "0.1.0",
        BayFreeSpace? disk = null,
        uint? replyMagic = null,
        IReadOnlyList<(string Partition, byte[] Header)>? games = null)
    {
        Games = games ?? [];
        ProtocolVersion = protocolVersion;
        Version = version;
        Disk = disk;
        ReplyMagic = replyMagic ?? BayWire.Magic;
        _listener.Start();
        _dataListener.Start();
        _serveTask = Task.Run(ServeAsync);
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public int DataPort => ((IPEndPoint)_dataListener.LocalEndpoint).Port;

    /// <summary>The INSTALL_BEGIN payloads the fake was sent.</summary>
    public List<byte[]> InstallRequests { get; } = [];

    /// <summary>The bytes the last install's data connection carried.</summary>
    public byte[] Installed => _installed.ToArray();

    /// <summary>INSTALL_BEGIN's status, so a test can refuse an install.</summary>
    public int InstallBeginStatus { get; set; }

    /// <summary>A byte of the installed copy to spoil before a check, as if the disk held something else there.</summary>
    public long? CorruptByteAt { get; set; }

    /// <summary>How many installs passed the check.</summary>
    public int Checked { get; private set; }

    /// <summary>Whether removing a failed install works, as INSTALL_END's failure reply says.</summary>
    public bool RemovesFailedInstalls { get; set; } = true;

    /// <summary>How many failed or abandoned installs the fake removed.</summary>
    public int RemovedInstalls { get; private set; }

    /// <summary>False answers INSTALL_FINISH as a Loadout Bay before 0.11.0: it doesn't know it.</summary>
    public bool KnowsInstallFinish { get; set; } = true;

    /// <summary>How many CHECK_STATUS answers a check that INSTALL_FINISH started stays running for.</summary>
    public int CheckRunningReplies { get; set; }

    /// <summary>The CHECK_STOP requests: true to keep the game, false to cancel its install.</summary>
    public List<bool> CheckStops { get; } = [];

    private readonly MemoryStream _installed = new();
    private bool _checkRunning;
    private int _checkRepliesLeft;
    private (int Status, uint BadBlock, bool Removed, bool Skipped)? _checkEnd;
    private bool _checking;
    private byte[] _checksums = [];
    private Task? _dataTask;
    private long _installTotal;

    public uint ProtocolVersion { get; }

    public string Version { get; }

    /// <summary>The disk the fake reports, or null for a PS2 without a usable hard disk.</summary>
    public BayFreeSpace? Disk { get; }

    public uint ReplyMagic { get; }

    /// <summary>The game partitions the fake lists, in order, each with its raw 1024-byte header.</summary>
    public IReadOnlyList<(string Partition, byte[] Header)> Games { get; set; }

    /// <summary>Called after each LIST_GAMES page, so a test can change <see cref="Games"/> mid-list.</summary>
    public Action? AfterListPage { get; set; }

    public List<uint> Commands { get; } = [];

    /// <summary>A command, and which of its requests closes the connection unanswered, as if Loadout Bay stopped answering there.</summary>
    public (uint Command, int Request)? HangUpOn { get; set; }

    /// <summary>With <see cref="HangUpOn"/>: the command is carried out before the connection closes unanswered, as when Loadout Bay did it and its reply was lost.</summary>
    public bool HangUpAfterDoing { get; set; }

    /// <summary>The files in OPL's folders, by folder and name, including <c>.part</c> files.</summary>
    public Dictionary<(BayFolder Folder, string Name), byte[]> Files { get; } = [];

    /// <summary>False for a disk without OPL's partition: every file command is refused with -ENOENT.</summary>
    public bool HasOplPartition { get; set; } = true;

    /// <summary>True for a <c>conf_hdd.cfg</c> Loadout Bay won't use: every file command is refused with -ENOTDIR.</summary>
    public bool BadOplPartitionName { get; set; }

    /// <summary>What FILE_RUNS answers for a file; 2 (its inode and one run of data) when not set.</summary>
    public Dictionary<(BayFolder Folder, string Name), int> FileRuns { get; } = [];

    /// <summary>What FILE_SPACE answers: the free bytes in OPL's partition. Files written here don't change it.</summary>
    public long OplFreeBytes { get; set; } = 512L << 20;

    /// <summary>The tag the running copy names in its greeting; ELF_RUN sets it, as a restart would.</summary>
    public string RunTag { get; set; } = string.Empty;

    /// <summary>The ELFs ELF_RUN started, in order.</summary>
    public List<byte[]> StartedElfs { get; } = [];

    /// <summary>The file ELF_SAVE wrote, or null.</summary>
    public byte[]? SavedElf { get; private set; }

    /// <summary>
    /// False for a copy not started from its own file on a USB drive or the hard disk, or from one the guard never
    /// lets it change: ELF_SAVE is refused with -EPERM.
    /// </summary>
    public bool StartedFromUsb { get; set; } = true;

    /// <summary>False answers the PATH commands and CONSOLE_INFO as a Loadout Bay before 0.12.0: it doesn't know them.</summary>
    public bool KnowsPaths { get; set; } = true;

    /// <summary>The files the PATH commands see, by path, including <c>.part</c> and <c>.bak</c> files.</summary>
    public Dictionary<string, byte[]> PathFiles { get; } = new(StringComparer.Ordinal);

    /// <summary>The folders the PATH commands see, by path, partition roots (<c>hdd0:+OPL</c>) included.</summary>
    public HashSet<string> PathFolders { get; } = new(StringComparer.Ordinal);
    /// <summary>Each path PATH_DELETE took away, in order.</summary>
    public List<string> PathDeletes { get; } = [];

    /// <summary>
    /// The guard: for a path to change and whether the request carries the user's yes, 0 to allow it, or
    /// -EACCES (Never) or -ECANCELED (Confirm) and the reason. PATH_CLASS asks it without the yes.
    /// </summary>
    public Func<string, bool, (int Status, string Reason)> Guard { get; set; } = (_, _) => (0, string.Empty);

    /// <summary>What CONSOLE_INFO answers: by default a console that gives its ID (console_id=) and Loadout Bay's start (bay_started=).</summary>
    public string ConsoleInfo { get; set; } =
        "romver=0160EC20020319\nhdd_boot=unknown\nopl_partition=+OPL\nopl_free=66756608\napa_jail=0\nconsole_id=0123456789ABCDEF\nbay_started=849098096\n";

    /// <summary>When every file the PATH commands list was last changed; folders have no time.</summary>
    public DateTime PathClock { get; set; } = new(2026, 11, 26, 12, 34, 56, DateTimeKind.Utc);

    /// <summary>True for an ELF_RUN that closes the connection but leaves the old copy answering, as if the new one never started.</summary>
    public bool NewCopyNeverStarts { get; set; }

    /// <summary>A status ELF_SAVE answers instead of saving, such as -ENOSPC for a full partition; 0 saves.</summary>
    public int ElfSaveStatus { get; set; }

    /// <summary>A status FILE_WRITE answers instead of writing, such as -ENOSPC; the .part goes, as Loadout Bay deletes it.</summary>
    public int FileWriteStatus { get; set; }

    /// <summary>Asked before PATH_READ of a path is served: a status to answer instead, such as -EIO, or 0 to serve it.</summary>
    public Func<string, int>? PathReadStatus { get; set; }

    /// <summary>
    /// Asked before each PATH_WRITE of a path is served: a status to answer instead, such as -ENOSPC for a full card, or 0
    /// to write it. The .part goes, as Loadout Bay deletes it.
    /// </summary>
    public Func<string, int>? PathWriteStatus { get; set; }

    /// <summary>False answers CARD_INFO and CARD_FORMAT as a Loadout Bay before 0.12.0-dev.134: it doesn't know them.</summary>
    public bool KnowsCards { get; set; } = true;

    /// <summary>What CARD_INFO answers: memory card 1's slot, then memory card 2's.</summary>
    public IReadOnlyList<BayCardSlot> CardSlots { get; set; } =
        [new BayCardSlot(BayCardKind.None, 0, 0, false), new BayCardSlot(BayCardKind.None, 0, 0, false)];

    /// <summary>
    /// What CARD_FORMAT answers to a request it takes: 0, or a status such as -EACCES (Never) with the reason, or -ESTALE.
    /// With 0, a request without the yes gets -ECANCELED, as Loadout Bay's, and one with it formats: the card's files and
    /// folders in PathFiles and PathFolders go.
    /// </summary>
    public (int Status, string Reason) FormatStatus { get; set; }

    /// <summary>Each CARD_FORMAT request taken: its flags and its slot.</summary>
    public List<(uint Flags, uint Slot)> CardFormats { get; } = [];

    /// <summary>
    /// False answers PATH_SETINFO and the new card file flag as a Loadout Bay before 0.12.0-dev.136: it doesn't know the
    /// command (-ENOSYS), and refuses the flag (-EINVAL).
    /// </summary>
    public bool KnowsCardWrites { get; set; } = true;

    /// <summary>Each PATH request taken (CONSOLE_INFO aside), in order: its command, its path and its flags.</summary>
    public List<(uint Command, string Path, uint Flags)> PathRequests { get; } = [];

    /// <summary>The files a PATH_WRITE with the new card file flag made, by path, once committed.</summary>
    public List<string> NewCardFiles { get; } = [];

    /// <summary>The mode PATH_LIST gives an entry on a memory card, by path, in its flags' upper half; PATH_SETINFO changes it.</summary>
    public Dictionary<string, ushort> PathModes { get; } = new(StringComparer.Ordinal);

    /// <summary>Each PATH_SETINFO request taken: its path, flags, created and modified times (seconds since 2000, 0 to leave) and mode.</summary>
    public List<(string Path, uint Flags, uint Created, uint Modified, uint Mode)> PathInfos { get; } = [];

    private byte[]? _elf;
    private int _elfReceived;
    private string? _pendingTag;
    private TreeCount? _tree;
    // The file the connection's PATH_WRITE with the new card file flag is writing, until its commit: as Loadout Bay, the
    // connection's end and a PATH_DELETE of it without the yes remove it.
    private string? _newCardFile;

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        _dataListener.Stop();
        try
        {
            _serveTask.Wait(TimeSpan.FromSeconds(5));
        }
        catch (AggregateException)
        {
            // Stopping the listener ends the loop with an error. That is the expected way out.
        }

        _stop.Dispose();
    }

    private async Task ServeAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            using var client = await _listener.AcceptTcpClientAsync(_stop.Token);
            try
            {
                await ServeSessionAsync(client.GetStream());
            }
            finally
            {
                // A new card file the connection left without its commit goes, as Loadout Bay removes it.
                if (_newCardFile is not null)
                {
                    PathFiles.Remove(_newCardFile);
                    _newCardFile = null;
                }
            }
        }
    }

    private async Task ServeSessionAsync(NetworkStream stream)
    {
        var greeted = false;
        var helloSeen = false;
        var header = new byte[BayWire.HeaderBytes];
        while (true)
        {
            try
            {
                await stream.ReadExactlyAsync(header, _stop.Token);
            }
            catch (EndOfStreamException)
            {
                return;
            }

            var command = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4));
            var length = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(8));
            // A Loadout Bay before 0.12.0 took requests of at most 64 KiB + 128.
            if (BinaryPrimitives.ReadUInt32LittleEndian(header) != BayWire.Magic
                || length > (KnowsPaths ? BayWire.MaxRequestBytes : BayWire.FileChunkMaxBytes + 128))
            {
                return;
            }

            var request = new byte[length];
            await stream.ReadExactlyAsync(request, _stop.Token);
            Commands.Add(command);
            // Any other command ends PATH_TREE's count, as Loadout Bay's.
            if (command != BayWire.CommandPathTree)
            {
                _tree = null;
            }

            var hangsUp = HangUpOn is { } hangUp && hangUp.Command == command && Commands.Count(seen => seen == command) == hangUp.Request;
            if (hangsUp && !HangUpAfterDoing)
            {
                return;
            }

            var (status, payload) = command switch
            {
                _ when command is >= BayWire.CommandElfBegin and <= BayWire.CommandElfRun && helloSeen && !greeted && ProtocolVersion < 5 =>
                    (BayWire.StatusProtocol, []),
                _ when command != BayWire.CommandHello && !greeted && !(helloSeen && command is >= BayWire.CommandElfBegin and <= BayWire.CommandElfRun) =>
                    (BayWire.StatusProtocol, []),
                BayWire.CommandHello => Hello(request),
                BayWire.CommandFreeSpace => FreeSpace(request),
                BayWire.CommandListGames => ListGames(request),
                BayWire.CommandReadEntry => ReadEntry(request),
                BayWire.CommandInstallBegin => InstallBegin(request),
                BayWire.CommandInstallStatus => InstallStatus(),
                BayWire.CommandInstallEnd => await InstallEndAsync(),
                BayWire.CommandInstallFinish => await InstallFinishAsync(),
                BayWire.CommandCheckStatus => CheckStatus(),
                BayWire.CommandCheckStop => request.Length == 4 ? CheckStop(request) : (BayWire.StatusInvalid, []),
                BayWire.CommandRemoveIncomplete => RemoveIncomplete(request),
                BayWire.CommandDeleteGame => DeleteGame(request),
                BayWire.CommandUpdateGame => UpdateGame(request),
                BayWire.CommandFileList => FileList(request),
                BayWire.CommandFileRead => FileRead(request),
                BayWire.CommandFileWrite => FileWrite(request),
                BayWire.CommandFileCommit => FileCommit(request),
                BayWire.CommandFileDelete => FileDelete(request),
                BayWire.CommandElfBegin => ElfBegin(request),
                BayWire.CommandElfData => ElfData(request),
                BayWire.CommandElfRun => ElfRun(request),
                BayWire.CommandElfSave => ElfSave(request),
                BayWire.CommandFileRuns => FileRunsOf(request),
                BayWire.CommandFileSpace => FileSpace(request),
                >= BayWire.CommandConsoleInfo and <= BayWire.CommandPathTree when KnowsPaths => PathCommand(command, request),
                BayWire.CommandCardInfo when KnowsPaths && KnowsCards => CardInfo(request),
                BayWire.CommandCardFormat when KnowsPaths && KnowsCards => CardFormat(request),
                BayWire.CommandPathSetInfo when KnowsPaths && KnowsCardWrites => PathCommand(command, request),
                _ => (BayWire.StatusNotImplemented, Array.Empty<byte>()),
            };
            if (hangsUp)
            {
                return;
            }

            greeted |= command == BayWire.CommandHello && status == 0;
            helloSeen |= command == BayWire.CommandHello;

            var reply = new byte[BayWire.HeaderBytes + payload.Length];
            BinaryPrimitives.WriteUInt32LittleEndian(reply, ReplyMagic);
            BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(4), status);
            BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(8), (uint)payload.Length);
            payload.CopyTo(reply, BayWire.HeaderBytes);
            await stream.WriteAsync(reply, _stop.Token);
            if (_pendingTag is not null)
            {
                // Like Loadout Bay: the connection closes and the new copy answers the next one.
                if (!NewCopyNeverStarts)
                {
                    StartedElfs.Add(_elf!);
                    RunTag = _pendingTag;
                }

                _pendingTag = null;
                return;
            }
        }
    }

    private (int Status, byte[] Payload) Hello(byte[] request)
    {
        if (request.Length != 4)
        {
            return (BayWire.StatusInvalid, []);
        }

        var payload = new byte[ProtocolVersion < 5 ? BayWire.HelloBaseBytes : BayWire.HelloReplyBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, ProtocolVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4), Disk is null ? 0 : BayWire.HelloFlagDisk);
        Encoding.UTF8.GetBytes(Version).CopyTo(payload, 8);
        if (ProtocolVersion >= 5)
        {
            Encoding.ASCII.GetBytes(RunTag).CopyTo(payload, BayWire.HelloBaseBytes);
        }

        var matches = BinaryPrimitives.ReadUInt32LittleEndian(request) == ProtocolVersion;
        return (matches ? 0 : BayWire.StatusProtocolMismatch, payload);
    }

    private (int Status, byte[] Payload) ElfBegin(byte[] request)
    {
        _elf = null;
        _elfReceived = 0;
        var size = request.Length == 4 ? BinaryPrimitives.ReadUInt32LittleEndian(request) : 0;
        if (size is 0 or > BayWire.ElfMaxBytes)
        {
            return (BayWire.StatusInvalid, []);
        }

        _elf = new byte[size];
        return (0, []);
    }

    private (int Status, byte[] Payload) ElfData(byte[] request)
    {
        if (_elf is null)
        {
            return (BayWire.StatusNotFound, []);
        }

        if (request.Length <= 4 || BinaryPrimitives.ReadUInt32LittleEndian(request) != _elfReceived || request.Length - 4 > _elf.Length - _elfReceived)
        {
            return (BayWire.StatusInvalid, []);
        }

        request.AsSpan(4).CopyTo(_elf.AsSpan(_elfReceived));
        _elfReceived += request.Length - 4;
        return (0, []);
    }

    // The whole ELF is here and starts with the ELF magic, standing in for ps2sdk's checks.
    private int CheckElf() =>
        _elf is null ? BayWire.StatusNotFound
        : _elfReceived != _elf.Length ? BayWire.StatusInvalid
        : _elf.AsSpan().StartsWith("\u007FELF"u8) ? 0
        : BayWire.StatusNotExecutable;

    private (int Status, byte[] Payload) ElfRun(byte[] request)
    {
        var status = request.Length == BayWire.RunTagBytes ? CheckElf() : BayWire.StatusInvalid;
        if (status == 0)
        {
            _pendingTag = Encoding.ASCII.GetString(request).TrimEnd('\0');
        }

        return (status, []);
    }

    private (int Status, byte[] Payload) ElfSave(byte[] request)
    {
        var status = request.Length == 0 ? CheckElf() : BayWire.StatusInvalid;
        if (status == 0 && !StartedFromUsb)
        {
            status = BayWire.StatusNotPermitted;
        }

        if (status == 0 && ElfSaveStatus != 0)
        {
            status = ElfSaveStatus;
        }

        if (status == 0)
        {
            SavedElf = _elf;
        }

        return (status, []);
    }

    private (int Status, byte[] Payload) ListGames(byte[] request)
    {
        if (request.Length != 4)
        {
            return (BayWire.StatusInvalid, []);
        }

        if (Disk is null)
        {
            return (BayWire.StatusNoDevice, []);
        }

        var first = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(request), int.MaxValue);
        var page = Games.Skip(first).Take(BayWire.ListPageGames).ToList();
        var payload = new byte[BayWire.ListReplyHeaderBytes + (page.Count * BayWire.EntryBytes)];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, (uint)Games.Count);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4), (uint)page.Count);
        for (var i = 0; i < page.Count; i++)
        {
            WriteEntry(payload.AsSpan(BayWire.ListReplyHeaderBytes + (i * BayWire.EntryBytes)), page[i]);
        }

        AfterListPage?.Invoke();
        return (0, payload);
    }

    private (int Status, byte[] Payload) ReadEntry(byte[] request)
    {
        if (request.Length is 0 or > BayWire.PartitionNameMaxBytes)
        {
            return (BayWire.StatusInvalid, []);
        }

        var name = Encoding.UTF8.GetString(request);
        var game = Games.FirstOrDefault(g => g.Partition == name);
        if (game.Partition is null)
        {
            return (BayWire.StatusNotFound, []);
        }

        var payload = new byte[BayWire.EntryBytes];
        WriteEntry(payload, game);
        return (0, payload);
    }

    // Removes a listed game only when its header is all zeros, as Loadout Bay does.
    private (int Status, byte[] Payload) RemoveIncomplete(byte[] request)
    {
        var name = Encoding.UTF8.GetString(request);
        var game = Games.FirstOrDefault(g => g.Partition == name);
        if (game.Partition is null)
        {
            return (BayWire.StatusNotFound, []);
        }

        if (game.Header.AsSpan().ContainsAnyExcept((byte)0) || BayGame.DiscIdOfName(name) is null)
        {
            return (BayWire.StatusNotPermitted, []);
        }

        Games = Games.Where(g => g.Partition != name).ToList();
        return (0, []);
    }

    // Deletes a listed game only when it is a game's name with the HDLoader magic, as Loadout Bay does.
    private (int Status, byte[] Payload) DeleteGame(byte[] request)
    {
        var name = Encoding.UTF8.GetString(request);
        var (status, _) = WholeGame(name);
        if (status == 0)
        {
            Games = Games.Where(g => g.Partition != name).ToList();
        }

        return (status, []);
    }

    // Writes the edit's fields into the listed header and keeps every other byte, as Loadout Bay does.
    private (int Status, byte[] Payload) UpdateGame(byte[] request)
    {
        if (request.Length != BayWire.UpdateGameRequestBytes || request[BayWire.EntryNameBytes - 1] != 0)
        {
            return (BayWire.StatusInvalid, []);
        }

        var name = Encoding.UTF8.GetString(request, 0, BayWire.EntryNameBytes).TrimEnd('\0');
        var (status, header) = WholeGame(name);
        var title = request.AsSpan(BayWire.EntryNameBytes, BayWire.TitleBytes);
        var fields = request.AsSpan(BayWire.EntryNameBytes + BayWire.TitleBytes);
        if (status == 0 && (title[0] == 0 || !title.Contains((byte)0)
            || (fields[3] != BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(236)) && fields[3] is not (0x12 or 0x13 or 0x14))))
        {
            status = BayWire.StatusInvalid;
        }

        if (status != 0)
        {
            return (status, []);
        }

        var edited = header.ToArray();
        title.CopyTo(edited.AsSpan(8));
        edited[169] = fields[0];
        edited[170] = fields[1];
        edited[171] = fields[2];
        BinaryPrimitives.WriteUInt32LittleEndian(edited.AsSpan(236), fields[3]);
        Games = Games.Select(g => g.Partition == name ? (name, edited) : g).ToList();
        var payload = new byte[BayWire.EntryBytes];
        WriteEntry(payload, (name, edited));
        return (0, payload);
    }

    private (int Status, byte[] Payload) FileList(byte[] request)
    {
        if (request.Length != 8)
        {
            return (BayWire.StatusInvalid, []);
        }

        if (BadOplPartitionName)
        {
            return (BayWire.StatusBadOplPartition, []);
        }

        if (!HasOplPartition)
        {
            return (BayWire.StatusNotFound, []);
        }

        var folder = (BayFolder)BinaryPrimitives.ReadUInt32LittleEndian(request);
        var all = Files.Where(f => f.Key.Folder == folder).OrderBy(f => f.Key.Name, StringComparer.Ordinal).ToList();
        var page = all.Skip((int)BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(4))).Take(BayWire.FileListPage).ToList();
        var payload = new byte[8 + (page.Count * BayWire.FileEntryBytes)];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, (uint)all.Count);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4), (uint)page.Count);
        for (var i = 0; i < page.Count; i++)
        {
            var entry = payload.AsSpan(8 + (i * BayWire.FileEntryBytes));
            Encoding.ASCII.GetBytes(page[i].Key.Name).CopyTo(entry);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[BayWire.FileNameBytes..], (uint)page[i].Value.Length);
        }

        return (0, payload);
    }

    private (int Status, byte[] Payload) FileRead(byte[] request)
    {
        var (status, key) = FileKey(request, 8, exact: true);
        if (status != 0)
        {
            return (status, []);
        }

        if (!Files.TryGetValue(key, out var content))
        {
            return (BayWire.StatusNotFound, []);
        }

        var offset = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(BayWire.FileFieldsBytes)), content.Length);
        var length = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(BayWire.FileFieldsBytes + 4)), BayWire.FileChunkMaxBytes);
        return (0, content.AsSpan(offset, Math.Min(length, content.Length - offset)).ToArray());
    }

    // Chunks go into <name>.part in order; offset 0 starts it again, as Loadout Bay does.
    private (int Status, byte[] Payload) FileWrite(byte[] request)
    {
        var (status, key) = FileKey(request, 5, exact: false);
        if (status != 0)
        {
            return (status, []);
        }

        var part = (key.Folder, key.Name + ".part");
        if (FileWriteStatus != 0)
        {
            Files.Remove(part);
            return (FileWriteStatus, []);
        }

        var offset = BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(BayWire.FileFieldsBytes));
        var held = offset == 0 ? [] : Files.GetValueOrDefault(part, []);
        if (held.Length != offset)
        {
            return (BayWire.StatusInvalid, []);
        }

        Files[part] = [.. held, .. request.AsSpan(BayWire.FileFieldsBytes + 4)];
        return (0, []);
    }

    private (int Status, byte[] Payload) FileCommit(byte[] request)
    {
        var (status, key) = FileKey(request, 4, exact: true);
        if (status != 0)
        {
            return (status, []);
        }

        var part = (key.Folder, key.Name + ".part");
        if (!Files.TryGetValue(part, out var content))
        {
            return (BayWire.StatusNotFound, []);
        }

        if (content.Length != BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(BayWire.FileFieldsBytes)))
        {
            return (BayWire.StatusBrokenPipe, []);
        }

        if (key.Folder == BayFolder.Vmc && Files.ContainsKey(key))
        {
            return (BayWire.StatusExists, []);
        }

        Files.Remove(part);
        Files[key] = content;
        return (0, []);
    }

    private (int Status, byte[] Payload) FileDelete(byte[] request)
    {
        var (status, key) = FileKey(request, 0, exact: true);
        return status != 0 ? (status, []) : Files.Remove(key) ? (0, []) : (BayWire.StatusNotFound, []);
    }

    private (int Status, byte[] Payload) FileRunsOf(byte[] request)
    {
        var (status, key) = FileKey(request, 0, exact: true);
        if (status != 0)
        {
            return (status, []);
        }

        if (!Files.ContainsKey(key))
        {
            return (BayWire.StatusNotFound, []);
        }

        var payload = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, (uint)FileRuns.GetValueOrDefault(key, 2));
        return (0, payload);
    }

    private (int Status, byte[] Payload) FileSpace(byte[] request)
    {
        if (request.Length != 0)
        {
            return (BayWire.StatusInvalid, []);
        }

        if (!HasOplPartition)
        {
            return (BayWire.StatusNotFound, []);
        }

        var payload = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(payload, (ulong)OplFreeBytes);
        return (0, payload);
    }

    private (int Status, byte[] Payload) PathCommand(uint command, byte[] request)
    {
        if (command == BayWire.CommandConsoleInfo)
        {
            return request.Length == 0 ? (0, Encoding.UTF8.GetBytes(ConsoleInfo)) : (BayWire.StatusInvalid, []);
        }

        var fields = command switch
        {
            BayWire.CommandPathList or BayWire.CommandPathCommit or BayWire.CommandPathTree => 4,
            BayWire.CommandPathRead => 8,
            BayWire.CommandPathWrite => 5,
            BayWire.CommandPathRename => BayWire.PathFieldBytes,
            BayWire.CommandPathSetInfo => BayWire.PathSetInfoFieldsBytes,
            _ => 0,
        };
        // "All names" is PATH_LIST's own flag, and the new card file flag PATH_WRITE's and PATH_COMMIT's; every other
        // command takes only the user's yes.
        var exact = command != BayWire.CommandPathWrite;
        var known = command switch
        {
            BayWire.CommandPathList => BayWire.PathFlagConfirmed | BayWire.PathFlagAllNames,
            BayWire.CommandPathWrite or BayWire.CommandPathCommit when KnowsCardWrites => BayWire.PathFlagConfirmed | BayWire.PathFlagNewCardFile,
            _ => BayWire.PathFlagConfirmed,
        };
        if ((exact ? request.Length != BayWire.PathFieldsBytes + fields : request.Length < BayWire.PathFieldsBytes + fields)
            || (BinaryPrimitives.ReadUInt32LittleEndian(request) & ~known) != 0
            || PathText(request.AsSpan(4, BayWire.PathFieldBytes)) is not { } path
            || (command is BayWire.CommandPathWrite or BayWire.CommandPathCommit or BayWire.CommandPathMkdir
                && !IsMadeName(path, command == BayWire.CommandPathMkdir || (BinaryPrimitives.ReadUInt32LittleEndian(request) & BayWire.PathFlagNewCardFile) != 0)))
        {
            return (BayWire.StatusInvalid, []);
        }

        var flags = BinaryPrimitives.ReadUInt32LittleEndian(request);
        PathRequests.Add((command, path, flags));
        var confirmed = (flags & BayWire.PathFlagConfirmed) != 0;
        var newCardFile = (flags & BayWire.PathFlagNewCardFile) != 0;
        var extra = request.AsSpan(BayWire.PathFieldsBytes);
        return command switch
        {
            BayWire.CommandPathList => PathList(path, (flags & BayWire.PathFlagAllNames) != 0, BinaryPrimitives.ReadUInt32LittleEndian(extra)),
            BayWire.CommandPathClass => PathClass(path),
            BayWire.CommandPathRead => PathRead(path, BinaryPrimitives.ReadUInt32LittleEndian(extra), BinaryPrimitives.ReadUInt32LittleEndian(extra[4..])),
            BayWire.CommandPathWrite when newCardFile =>
                NewCardFileRefusal(path) ?? Judge(path, confirmed) ?? NewCardFileWrite(path, BinaryPrimitives.ReadUInt32LittleEndian(extra), extra[4..].ToArray()),
            BayWire.CommandPathWrite => Judge(path, confirmed) ?? PathWrite(path, BinaryPrimitives.ReadUInt32LittleEndian(extra), extra[4..].ToArray()),
            BayWire.CommandPathCommit when newCardFile =>
                NewCardFileRefusal(path) ?? Judge(path, confirmed) ?? NewCardFileCommit(path, BinaryPrimitives.ReadUInt32LittleEndian(extra)),
            BayWire.CommandPathCommit => Judge(path, confirmed) ?? PathCommit(path, BinaryPrimitives.ReadUInt32LittleEndian(extra)),
            BayWire.CommandPathMkdir => Judge(path, confirmed) ?? PathMkdir(path),
            BayWire.CommandPathDelete when path == _newCardFile => DeleteNewCardFile(path),
            BayWire.CommandPathDelete => Judge(path, confirmed) ?? PathDelete(path),
            BayWire.CommandPathTree => PathTree(path, BinaryPrimitives.ReadUInt32LittleEndian(extra)),
            BayWire.CommandPathSetInfo => PathSetInfo(
                path, flags, BinaryPrimitives.ReadUInt32LittleEndian(extra), BinaryPrimitives.ReadUInt32LittleEndian(extra[4..]),
                BinaryPrimitives.ReadUInt32LittleEndian(extra[8..])),
            _ => PathText(extra) is { } to && IsMadeName(to) ? Judge(path, confirmed) ?? Judge(to, confirmed) ?? PathRename(path, to) : (BayWire.StatusInvalid, []),
        };
    }

    // The new card file flag takes a file on a memory card (not its root) whose name has at most 31 bytes, in a folder
    // that is there: null to go on, or the refusal.
    private (int Status, byte[] Payload)? NewCardFileRefusal(string path)
    {
        if (!IsCardPath(path) || ParentOf(path) is not { } folder)
        {
            return (BayWire.StatusInvalid, []);
        }

        if (BayWire.UnescapeName(path[(folder.Length + 1)..]).Length > 31)
        {
            return (BayWire.StatusNameTooLong, []);
        }

        return PathFolders.Contains(folder) ? null : (BayWire.StatusNotFound, []);
    }

    // Chunks go straight to the name of a file that isn't there, or that this connection is writing; offset 0 starts it again,
    // and a failed chunk or one at another offset removes it.
    private (int Status, byte[] Payload) NewCardFileWrite(string path, uint offset, byte[] chunk)
    {
        var ours = path == _newCardFile;
        if (offset == 0 && !ours)
        {
            if (_newCardFile is not null)
            {
                PathFiles.Remove(_newCardFile);
                _newCardFile = null;
            }

            if (PathFiles.ContainsKey(path) || PathFolders.Contains(path))
            {
                return (BayWire.StatusExists, []);
            }
        }
        else if (!ours)
        {
            return (BayWire.StatusInvalid, []);
        }

        var held = offset == 0 ? [] : PathFiles.GetValueOrDefault(path, []);
        var status = PathWriteStatus?.Invoke(path) ?? 0;
        if (status == 0 && (chunk.Length is 0 or > BayWire.FileChunkMaxBytes || held.Length != offset))
        {
            status = BayWire.StatusInvalid;
        }

        if (status != 0)
        {
            PathFiles.Remove(path);
            _newCardFile = null;
            return (status, []);
        }

        PathFiles[path] = [.. held, .. chunk];
        _newCardFile = path;
        return (0, []);
    }

    // The file this connection wrote must hold exactly size bytes; a file of 0 bytes is made by its commit alone.
    private (int Status, byte[] Payload) NewCardFileCommit(string path, uint size)
    {
        if (path != _newCardFile)
        {
            if (size != 0)
            {
                return (BayWire.StatusNotFound, []);
            }

            if (PathFiles.ContainsKey(path) || PathFolders.Contains(path))
            {
                return (BayWire.StatusExists, []);
            }

            PathFiles[path] = [];
        }
        else if (PathFiles[path].Length != size)
        {
            PathFiles.Remove(path);
            _newCardFile = null;
            return (BayWire.StatusBrokenPipe, []);
        }

        _newCardFile = null;
        NewCardFiles.Add(path);
        return (0, []);
    }

    // The file this connection's PATH_WRITE with the flag is writing goes without the yes, as Loadout Bay's.
    private (int Status, byte[] Payload) DeleteNewCardFile(string path)
    {
        PathFiles.Remove(path);
        PathDeletes.Add(path);
        _newCardFile = null;
        return (0, []);
    }

    // On a memory card only, judged as a write of the path; the permission bits alone, merged into the entry's mode.
    private (int Status, byte[] Payload) PathSetInfo(string path, uint flags, uint created, uint modified, uint mode)
    {
        if (!IsCardPath(path))
        {
            return (BayWire.StatusNotSupported, []);
        }

        if (ParentOf(path) is null || (mode & ~BayWire.CardPermissionBits) != 0)
        {
            return (BayWire.StatusInvalid, []);
        }

        if (Judge(path, (flags & BayWire.PathFlagConfirmed) != 0) is { } refusal)
        {
            return refusal;
        }

        if (!PathFiles.ContainsKey(path) && !PathFolders.Contains(path))
        {
            return (BayWire.StatusNotFound, []);
        }

        PathInfos.Add((path, flags, created, modified, mode));
        if (mode != 0)
        {
            PathModes[path] = (ushort)((PathModes.GetValueOrDefault(path) & ~BayWire.CardPermissionBits) | mode);
        }

        return (0, []);
    }

    private (int Status, byte[] Payload) CardInfo(byte[] request)
    {
        if (request.Length != 0)
        {
            return (BayWire.StatusInvalid, []);
        }

        var payload = new byte[BayWire.CardInfoReplyBytes];
        for (var i = 0; i < 2; i++)
        {
            var slot = payload.AsSpan(i * 16);
            BinaryPrimitives.WriteUInt32LittleEndian(slot, (uint)CardSlots[i].Kind);
            BinaryPrimitives.WriteUInt32LittleEndian(slot[4..], (uint)CardSlots[i].FreeKb);
            BinaryPrimitives.WriteUInt32LittleEndian(slot[8..], (uint)CardSlots[i].SizeKb);
            BinaryPrimitives.WriteUInt32LittleEndian(slot[12..], CardSlots[i].Swapped ? BayWire.CardFlagSwapped : 0);
        }

        return (0, payload);
    }

    // The flags (the yes only) and the slot (0 or 1), as Loadout Bay takes them.
    private (int Status, byte[] Payload) CardFormat(byte[] request)
    {
        var flags = request.Length == BayWire.CardFormatRequestBytes ? BinaryPrimitives.ReadUInt32LittleEndian(request) : uint.MaxValue;
        var slot = request.Length == BayWire.CardFormatRequestBytes ? BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(4)) : uint.MaxValue;
        if ((flags & ~BayWire.PathFlagConfirmed) != 0 || slot > 1)
        {
            return (BayWire.StatusInvalid, []);
        }

        CardFormats.Add((flags, slot));
        var (status, reason) = FormatStatus;
        if (status == 0 && (flags & BayWire.PathFlagConfirmed) == 0)
        {
            (status, reason) = (BayWire.StatusCancelled, "Loadout asks before it changes a memory card.");
        }

        if (status != 0)
        {
            var payload = new byte[BayWire.PathReasonBytes];
            Encoding.UTF8.GetBytes(reason).AsSpan(0, Math.Min(Encoding.UTF8.GetByteCount(reason), BayWire.PathReasonBytes - 1)).CopyTo(payload);
            return (status, status is BayWire.StatusAccessDenied or BayWire.StatusCancelled ? payload : []);
        }

        var root = "mc" + slot.ToString(CultureInfo.InvariantCulture) + ":/";
        foreach (var path in PathFiles.Keys.Where(path => path.StartsWith(root, StringComparison.Ordinal)).ToList())
        {
            PathFiles.Remove(path);
        }

        PathFolders.RemoveWhere(path => path.StartsWith(root, StringComparison.Ordinal));
        return (0, []);
    }

    // A path field's text, or null for one without a NUL or a path Loadout Bay doesn't take. Its names may be escaped
    // (BayWire.EscapeName), as the keys of PathFiles and PathFolders may be.
    private static string? PathText(ReadOnlySpan<byte> field)
    {
        var end = field.IndexOf((byte)0);
        var path = end < 0 ? null : Encoding.ASCII.GetString(field[..end]);
        return BayWire.IsPath(path) ? path : null;
    }

    // Whether the last name of a path a command makes (a write's, a new folder's, a rename's new one) is one Loadout Bay
    // makes: no escape, as BayWire.IsPathName takes it; on a memory card, with oddOnCard (PATH_MKDIR, or the new card file
    // flag), also an odd one (escaped, or ending in '.' or a space) within the card's rules, which BayWire.IsPath checked. A
    // partition's or device's root is the command's own refusal.
    private static bool IsMadeName(string path, bool oddOnCard = false)
    {
        var trimmed = path.TrimEnd('/');
        return ParentOf(trimmed) is null || BayWire.IsPathName(trimmed[(trimmed.LastIndexOf('/') + 1)..]) || (oddOnCard && IsCardPath(trimmed));
    }

    private static bool IsCardPath(string path) =>
        path.StartsWith("mc0:/", StringComparison.Ordinal) || path.StartsWith("mc1:/", StringComparison.Ordinal);

    // The guard's answer: null to go on, or its refusal with the reason, NUL-padded.
    private (int Status, byte[] Payload)? Judge(string path, bool confirmed)
    {
        var (status, reason) = Guard(path, confirmed);
        if (status == 0)
        {
            return null;
        }

        var payload = new byte[BayWire.PathReasonBytes];
        Encoding.UTF8.GetBytes(reason).AsSpan(0, Math.Min(Encoding.UTF8.GetByteCount(reason), BayWire.PathReasonBytes - 1)).CopyTo(payload);
        return (status, status is BayWire.StatusAccessDenied or BayWire.StatusCancelled ? payload : []);
    }

    // The folder a path is in, or null for a partition's root.
    private static string? ParentOf(string path)
    {
        var slash = path.LastIndexOf('/');
        return slash < 0 ? null : path[..slash];
    }

    // A card's or the stick's root (mc0:/, mass0:/) lists what is directly on the device (paths whose parent is mc0:).
    // The device is there while its root (mc0:) or anything on it is in PathFolders or PathFiles; with nothing there,
    // the answer is -ENODEV, as Loadout Bay's for no card or stick. Each name is sent as its bytes (an escaped key
    // decoded): one a path can't carry as it is only with allNames, then marked odd, and one of 68 bytes or more never.
    private (int Status, byte[] Payload) PathList(string listed, bool allNames, uint first)
    {
        var root = listed.EndsWith(":/", StringComparison.Ordinal);
        var folder = root ? listed[..^1] : listed;
        if (root && !PathFolders.Contains(folder) && !PathFolders.Concat(PathFiles.Keys).Any(path => path.StartsWith(listed, StringComparison.Ordinal)))
        {
            return (BayWire.StatusNoDevice, []);
        }

        if (!root && !PathFolders.Contains(folder))
        {
            return (PathFiles.ContainsKey(folder) ? BayWire.StatusBadOplPartition : BayWire.StatusNotFound, []);
        }

        var all = PathFiles.Keys.Where(path => ParentOf(path) == folder).Select(path => (Path: path, IsFolder: false))
            .Concat(PathFolders.Where(path => ParentOf(path) == folder).Select(path => (Path: path, IsFolder: true)))
            .Select(entry => (entry.Path, entry.IsFolder, Name: BayWire.UnescapeName(entry.Path[(folder.Length + 1)..])))
            .Where(entry => BayWire.IsPathName(entry.Name)
                || (allNames && entry.Name.Length is > 0 and < BayWire.PathNameBytes && entry.Name is not ("." or "..")))
            .OrderBy(entry => entry.Path, StringComparer.Ordinal)
            .ToList();
        var page = all.Skip((int)Math.Min(first, int.MaxValue)).Take(BayWire.PathListPage).ToList();
        var payload = new byte[8 + (page.Count * BayWire.PathEntryBytes)];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, (uint)all.Count);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4), (uint)page.Count);
        for (var i = 0; i < page.Count; i++)
        {
            var entry = payload.AsSpan(8 + (i * BayWire.PathEntryBytes));
            Encoding.Latin1.GetBytes(page[i].Name).CopyTo(entry);
            BinaryPrimitives.WriteUInt32LittleEndian(
                entry[BayWire.PathNameBytes..],
                (page[i].IsFolder ? BayWire.PathEntryFolder : 0) | (BayWire.IsPathName(page[i].Name) ? 0 : BayWire.PathEntryOddName)
                | ((uint)PathModes.GetValueOrDefault(page[i].Path) << BayWire.PathEntryModeShift));
            BinaryPrimitives.WriteUInt32LittleEndian(entry[(BayWire.PathNameBytes + 4)..], page[i].IsFolder ? 0 : (uint)PathFiles[page[i].Path].Length);
            BinaryPrimitives.WriteUInt32LittleEndian(
                entry[(BayWire.PathNameBytes + 8)..], page[i].IsFolder ? 0 : (uint)(PathClock - BayWire.PathEpoch).TotalSeconds);
        }

        return (0, payload);
    }

    private (int Status, byte[] Payload) PathClass(string path)
    {
        var (status, reason) = Guard(path, false);
        var payload = new byte[BayWire.PathClassReplyBytes];
        var pathClass = status switch
        {
            BayWire.StatusAccessDenied => BayPathClass.Never,
            BayWire.StatusCancelled => BayPathClass.Confirm,
            _ => BayPathClass.Free,
        };
        BinaryPrimitives.WriteUInt32LittleEndian(payload, (uint)pathClass);
        Encoding.UTF8.GetBytes(pathClass == BayPathClass.Free ? string.Empty : reason).CopyTo(payload, 4);
        return (0, payload);
    }

    private (int Status, byte[] Payload) PathRead(string path, uint offset, uint length)
    {
        if (PathReadStatus?.Invoke(path) is { } status and not 0)
        {
            return (status, []);
        }

        if (PathFolders.Contains(path))
        {
            return (BayWire.StatusIsFolder, []);
        }

        if (!PathFiles.TryGetValue(path, out var content))
        {
            return (BayWire.StatusNotFound, []);
        }

        var start = (int)Math.Min(offset, (uint)content.Length);
        return (0, content.AsSpan(start, (int)Math.Min(Math.Min(length, (uint)BayWire.FileChunkMaxBytes), (uint)(content.Length - start))).ToArray());
    }

    // Chunks go into <name>.part in order; offset 0 starts it again, and a chunk at another offset deletes it.
    private (int Status, byte[] Payload) PathWrite(string path, uint offset, byte[] chunk)
    {
        if (PathFolders.Contains(path))
        {
            return (BayWire.StatusIsFolder, []);
        }

        if (ParentOf(path) is not { } folder || !PathFolders.Contains(folder))
        {
            return (BayWire.StatusNotFound, []);
        }

        if (path.Length - folder.Length - 1 > BayWire.PathWriteNameMaxBytes)
        {
            return (BayWire.StatusNameTooLong, []);
        }

        var part = path + ".part";
        if (PathWriteStatus?.Invoke(path) is { } status and not 0)
        {
            PathFiles.Remove(part);
            return (status, []);
        }

        var held = offset == 0 ? [] : PathFiles.GetValueOrDefault(part, []);
        if (chunk.Length is 0 or > BayWire.FileChunkMaxBytes || held.Length != offset)
        {
            PathFiles.Remove(part);
            return (BayWire.StatusInvalid, []);
        }

        PathFiles[part] = [.. held, .. chunk];
        return (0, []);
    }

    // The old file becomes <name>.bak, replacing an older one, and the .part takes its name.
    private (int Status, byte[] Payload) PathCommit(string path, uint size)
    {
        if (!PathFiles.Remove(path + ".part", out var content))
        {
            return (BayWire.StatusNotFound, []);
        }

        if (content.Length != size)
        {
            return (BayWire.StatusBrokenPipe, []);
        }

        if (PathFiles.Remove(path, out var old))
        {
            PathFiles[path + ".bak"] = old;
        }

        PathFiles[path] = content;
        return (0, []);
    }

    private (int Status, byte[] Payload) PathMkdir(string path)
    {
        if (ParentOf(path) is not { } parent)
        {
            return (BayWire.StatusInvalid, []);
        }

        // A memory card keeps names of at most 31 bytes.
        if (IsCardPath(path) && BayWire.UnescapeName(path[(parent.Length + 1)..]).Length > 31)
        {
            return (BayWire.StatusNameTooLong, []);
        }

        if (PathFiles.ContainsKey(path))
        {
            return (BayWire.StatusExists, []);
        }

        if (!PathFolders.Contains(parent))
        {
            return (BayWire.StatusNotFound, []);
        }

        PathFolders.Add(path);
        return (0, []);
    }

    // A file, or a folder with everything in it.
    private (int Status, byte[] Payload) PathDelete(string path)
    {
        if (ParentOf(path) is null)
        {
            return (BayWire.StatusInvalid, []);
        }

        if (PathFiles.Remove(path))
        {
            PathDeletes.Add(path);
            return (0, []);
        }

        if (!PathFolders.Remove(path))
        {
            return (BayWire.StatusNotFound, []);
        }

        PathDeletes.Add(path);

        foreach (var inside in PathFiles.Keys.Where(key => key.StartsWith(path + "/", StringComparison.Ordinal)).ToList())
        {
            PathFiles.Remove(inside);
        }

        PathFolders.RemoveWhere(key => key.StartsWith(path + "/", StringComparison.Ordinal));
        return (0, []);
    }

    // Within one folder: a file, or a folder with everything in it.
    private (int Status, byte[] Payload) PathRename(string from, string to)
    {
        if (ParentOf(from) is null || ParentOf(to) is null)
        {
            return (BayWire.StatusInvalid, []);
        }

        if (ParentOf(from) != ParentOf(to))
        {
            return (BayWire.StatusOtherFolder, []);
        }

        if (PathFiles.ContainsKey(to) || PathFolders.Contains(to))
        {
            return (BayWire.StatusExists, []);
        }

        if (PathFiles.Remove(from, out var content))
        {
            PathFiles[to] = content;
            return (0, []);
        }

        if (!PathFolders.Remove(from))
        {
            return (BayWire.StatusNotFound, []);
        }

        PathFolders.Add(to);
        foreach (var inside in PathFiles.Keys.Where(key => key.StartsWith(from + "/", StringComparison.Ordinal)).ToList())
        {
            PathFiles.Remove(inside, out var moved);
            PathFiles[to + inside[from.Length..]] = moved!;
        }

        foreach (var inside in PathFolders.Where(key => key.StartsWith(from + "/", StringComparison.Ordinal)).ToList())
        {
            PathFolders.Remove(inside);
            PathFolders.Add(to + inside[from.Length..]);
        }

        return (0, []);
    }

    // Counts the files and folders under a path (a file counts itself), two places a reply, so a count takes several
    // requests; "go on" goes on with the count of the same path, and without one, or after any other command, gets
    // -EINVAL. The class is the guard's for the path, as PATH_CLASS asks it; no name is left out and no file is 4 GiB.
    private (int Status, byte[] Payload) PathTree(string path, uint goOn)
    {
        if (goOn > 1 || (goOn == 1 && _tree?.Path != path))
        {
            _tree = null;
            return (BayWire.StatusInvalid, []);
        }

        if (goOn == 0)
        {
            var folder = path.EndsWith(":/", StringComparison.Ordinal) ? path[..^1] : path;
            var under = PathFiles.Where(file => file.Key.StartsWith(folder + "/", StringComparison.Ordinal)).Select(file => (file.Key, Size: (long?)file.Value.Length))
                .Concat(PathFolders.Where(key => key.StartsWith(folder + "/", StringComparison.Ordinal)).Select(key => (Key: key, Size: (long?)null)))
                .OrderBy(place => place.Key, StringComparer.Ordinal)
                .Select(place => place.Size)
                .ToList();
            if (PathFiles.TryGetValue(path, out var content))
            {
                under = [content.Length];
            }
            else if (!PathFolders.Contains(folder) && under.Count == 0)
            {
                _tree = null;
                return (BayWire.StatusNotFound, []);
            }

            var (status, reason) = Guard(path, false);
            var pathClass = status switch
            {
                BayWire.StatusAccessDenied => BayPathClass.Never,
                BayWire.StatusCancelled => BayPathClass.Confirm,
                _ => BayPathClass.Free,
            };
            _tree = new TreeCount(path, under, pathClass, pathClass == BayPathClass.Free ? string.Empty : reason);
        }

        var tree = _tree!;
        tree.Counted = Math.Min(tree.Counted + 2, tree.Places.Count);
        var counted = tree.Places.Take(tree.Counted).ToList();
        var done = tree.Counted == tree.Places.Count;
        var payload = new byte[BayWire.PathTreeReplyBytes];
        BinaryPrimitives.WriteUInt64LittleEndian(payload, (ulong)counted.Count(size => size is not null));
        BinaryPrimitives.WriteUInt64LittleEndian(payload.AsSpan(8), (ulong)counted.Count(size => size is null));
        BinaryPrimitives.WriteUInt64LittleEndian(payload.AsSpan(16), (ulong)counted.Sum(size => size ?? 0));
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(32), done ? 1u : 0u);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(36), (uint)tree.Class);
        Encoding.UTF8.GetBytes(tree.Reason).AsSpan(0, Math.Min(Encoding.UTF8.GetByteCount(tree.Reason), BayWire.PathReasonBytes - 1)).CopyTo(payload.AsSpan(40));
        if (done)
        {
            _tree = null;
        }

        return (0, payload);
    }

    // A PATH_TREE count the fake goes on with: its path, the places under it (null for a folder, else a file's bytes), the
    // class a delete gets with its reason, and how many places the replies so far counted.
    private sealed class TreeCount(string path, IReadOnlyList<long?> places, BayPathClass pathClass, string reason)
    {
        public string Path { get; } = path;

        public IReadOnlyList<long?> Places { get; } = places;

        public BayPathClass Class { get; } = pathClass;

        public string Reason { get; } = reason;

        public int Counted { get; set; }
    }

    private (int Status, (BayFolder Folder, string Name) Key) FileKey(byte[] request, int fields, bool exact)
    {
        if ((exact ? request.Length != BayWire.FileFieldsBytes + fields : request.Length < BayWire.FileFieldsBytes + fields)
            || request[BayWire.FileFieldsBytes - 1] != 0)
        {
            return (BayWire.StatusInvalid, default);
        }

        var folder = (BayFolder)BinaryPrimitives.ReadUInt32LittleEndian(request);
        var name = Encoding.ASCII.GetString(request, 4, BayWire.FileNameBytes).TrimEnd('\0');
        if (folder is not (BayFolder.Art or BayFolder.Cfg or BayFolder.Vmc or BayFolder.App))
        {
            return (BayWire.StatusInvalid, default);
        }

        return !BayWire.IsFileName(name) || (folder == BayFolder.Vmc && (name.Length < 5 || !name.EndsWith(".bin", StringComparison.Ordinal)))
            ? (BayWire.StatusNotPermitted, default)
            : !HasOplPartition ? (BayWire.StatusNotFound, default)
            : (0, (folder, name));
    }

    private (int Status, byte[] Header) WholeGame(string name)
    {
        var game = Games.FirstOrDefault(g => g.Partition == name);
        if (game.Partition is null)
        {
            return (BayWire.StatusNotFound, []);
        }

        return HdlGameHeader.TryRead(game.Header) is null || BayGame.DiscIdOfName(name) is null
            ? (BayWire.StatusNotPermitted, [])
            : (0, game.Header);
    }

    private (int Status, byte[] Payload) InstallBegin(byte[] request)
    {
        if (request.Length != BayWire.InstallBeginRequestBytes)
        {
            return (BayWire.StatusInvalid, []);
        }

        InstallRequests.Add(request);
        if (InstallBeginStatus != 0)
        {
            return (InstallBeginStatus, []);
        }

        // An incomplete install of the same disc is replaced, as Loadout Bay does.
        var discId = Encoding.UTF8.GetString(request, 0, 16).TrimEnd('\0');
        Games = Games.Where(g => BayGame.DiscIdOfName(g.Partition) != discId || g.Header.AsSpan().ContainsAnyExcept((byte)0)).ToList();

        _installTotal = ((long)BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(236)) + BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(240))) * 2048;
        _checking = (BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(248)) & BayWire.InstallFlagCheck) != 0;
        _checksums = new byte[_checking ? (int)((_installTotal + BayWire.CheckBlockBytes - 1) / BayWire.CheckBlockBytes) * 4 : 0];
        _installed.SetLength(0);
        _dataTask = ReceiveDataAsync();
        var payload = new byte[BayWire.InstallBeginReplyBytes];
        Encoding.UTF8.GetBytes("PP." + Encoding.UTF8.GetString(request, 0, 16).TrimEnd('\0') + ".HDL.FAKE").CopyTo(payload, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(BayWire.EntryNameBytes), 1);
        return (0, payload);
    }

    // Takes one data connection and keeps what it carries, up to the game's size.
    private async Task ReceiveDataAsync()
    {
        using var data = await _dataListener.AcceptTcpClientAsync(_stop.Token);
        var stream = data.GetStream();
        var buffer = new byte[64 * 1024];
        while (_installed.Length < _installTotal)
        {
            var count = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, _installTotal - _installed.Length)), _stop.Token);
            if (count == 0)
            {
                return;
            }

            lock (_installed)
            {
                _installed.Write(buffer, 0, count);
            }
        }

        // A checked install's checksums follow its last byte.
        await stream.ReadExactlyAsync(_checksums, _stop.Token);
    }

    private (int Status, byte[] Payload) InstallStatus()
    {
        if (_dataTask is null)
        {
            return (BayWire.StatusNotFound, []);
        }

        long received;
        lock (_installed)
        {
            received = _installed.Length;
        }

        var payload = new byte[BayWire.InstallStatusReplyBytes];
        BinaryPrimitives.WriteUInt64LittleEndian(payload, (ulong)_installTotal);
        BinaryPrimitives.WriteUInt64LittleEndian(payload.AsSpan(8), (ulong)received);
        BinaryPrimitives.WriteUInt64LittleEndian(payload.AsSpan(16), (ulong)received);
        return (0, payload);
    }

    private async Task<(int Status, byte[] Payload)> InstallEndAsync()
    {
        if (_dataTask is null)
        {
            return (BayWire.StatusNotFound, []);
        }

        if (!await DataArrivedAsync())
        {
            return (BayWire.StatusBrokenPipe, Failure(0));
        }

        if (!_checking)
        {
            return (0, []);
        }

        var (status, badBlock) = CheckCopy();
        return status == 0 ? (0, []) : (status, Failure(badBlock));
    }

    // Waits for the data connection to end; false when the copy came short.
    private async Task<bool> DataArrivedAsync()
    {
        try
        {
            await _dataTask!.WaitAsync(TimeSpan.FromSeconds(10));
        }
        catch (Exception ex) when (ex is IOException or SocketException or TimeoutException or EndOfStreamException)
        {
            // The data connection broke or never came: the copy is short, as checked below.
        }

        _dataTask = null;
        return _installed.Length == _installTotal;
    }

    // Checked the way Loadout Bay reads the game back: one CRC-32C per MiB of what it holds.
    private (int Status, uint BadBlock) CheckCopy()
    {
        var held = _installed.ToArray();
        if (CorruptByteAt is long at)
        {
            held[at] ^= 0xFF;
        }

        for (var block = 0; block * (long)BayWire.CheckBlockBytes < held.Length; block++)
        {
            var start = block * BayWire.CheckBlockBytes;
            var sum = Crc32C.Of(held.AsSpan(start, (int)Math.Min(BayWire.CheckBlockBytes, held.Length - start)));
            if (sum != BinaryPrimitives.ReadUInt32LittleEndian(_checksums.AsSpan(block * 4)))
            {
                return (BayWire.StatusCopyDiffers, (uint)block);
            }
        }

        Checked++;
        return (0, 0);
    }

    // As Loadout Bay 0.11.0: with a check, the reply comes before it, and CHECK_STATUS follows it.
    private async Task<(int Status, byte[] Payload)> InstallFinishAsync()
    {
        if (!KnowsInstallFinish)
        {
            return (BayWire.StatusNotImplemented, []);
        }

        if (_dataTask is null)
        {
            return (BayWire.StatusNotFound, []);
        }

        if (!await DataArrivedAsync())
        {
            return (BayWire.StatusBrokenPipe, Failure(0));
        }

        var payload = new byte[4];
        if (_checking)
        {
            _checkRunning = true;
            _checkEnd = null;
            _checkRepliesLeft = CheckRunningReplies;
            BinaryPrimitives.WriteUInt32LittleEndian(payload, 1);
        }

        return (0, payload);
    }

    // The check runs for CheckRunningReplies answers, each a step further, and ends at the next.
    private (int Status, byte[] Payload) CheckStatus()
    {
        if (_checkRunning && _checkRepliesLeft-- <= 0)
        {
            var (status, badBlock) = CheckCopy();
            EndCheck(status, badBlock, skipped: false);
        }

        return CheckReply();
    }

    private (int Status, byte[] Payload) CheckStop(byte[] request)
    {
        var keep = BinaryPrimitives.ReadUInt32LittleEndian(request) != 0;
        CheckStops.Add(keep);
        if (_checkRunning)
        {
            EndCheck(keep ? 0 : BayWire.StatusCancelled, 0, skipped: keep);
        }

        return CheckReply();
    }

    private void EndCheck(int status, uint badBlock, bool skipped)
    {
        _checkRunning = false;
        var removed = status != 0 && RemovesFailedInstalls;
        RemovedInstalls += removed ? 1 : 0;
        _checkEnd = (status, badBlock, removed, skipped);
    }

    private (int Status, byte[] Payload) CheckReply()
    {
        if (!_checkRunning && _checkEnd is null)
        {
            return (BayWire.StatusNotFound, []);
        }

        var payload = new byte[BayWire.CheckStatusReplyBytes];
        var steps = CheckRunningReplies + 1;
        var done = CheckRunningReplies - Math.Max(_checkRepliesLeft, 0);
        BinaryPrimitives.WriteUInt64LittleEndian(payload, (ulong)_installTotal);
        BinaryPrimitives.WriteUInt64LittleEndian(payload.AsSpan(8), _checkRunning ? (ulong)(_installTotal * done / steps) : (ulong)_installTotal);
        if (_checkEnd is { } end)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(16), 1);
            BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(20), end.Status);
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(24), end.BadBlock);
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(28), end.Removed ? 1u : 0u);
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(32), end.Skipped ? 1u : 0u);
        }

        return (0, payload);
    }

    // A failed install is removed, and the reply says whether that worked.
    private byte[] Failure(uint badBlock)
    {
        RemovedInstalls += RemovesFailedInstalls ? 1 : 0;
        var payload = new byte[BayWire.InstallEndFailureBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, badBlock);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4), RemovesFailedInstalls ? 1u : 0u);
        return payload;
    }

    private static void WriteEntry(Span<byte> entry, (string Partition, byte[] Header) game)
    {
        Encoding.UTF8.GetBytes(game.Partition).CopyTo(entry);
        game.Header.CopyTo(entry[BayWire.EntryNameBytes..]);
    }

    private (int Status, byte[] Payload) FreeSpace(byte[] request)
    {
        if (request.Length != 0)
        {
            return (BayWire.StatusInvalid, []);
        }

        if (Disk is null)
        {
            return (BayWire.StatusNoDevice, []);
        }

        var payload = new byte[BayWire.FreeSpaceReplyBytes];
        BinaryPrimitives.WriteUInt64LittleEndian(payload, Disk.TotalSectors);
        BinaryPrimitives.WriteUInt64LittleEndian(payload.AsSpan(8), Disk.FreeSectors);
        return (0, payload);
    }
}
