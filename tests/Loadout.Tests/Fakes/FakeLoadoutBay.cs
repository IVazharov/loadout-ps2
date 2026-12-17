using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Vmc;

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
        Cards = new FakeCardSlots(this);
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

    /// <summary>
    /// What FILE_RUNS answers for a file; 2 (its inode and one run of data) when not set. A card in OPL's <c>VMC</c> folder
    /// that <see cref="PathFiles"/> holds (<c>hdd0:+OPL/VMC/&lt;name&gt;.bin</c>) is counted as one in <see cref="Files"/>.
    /// </summary>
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

    // The files FailReads made fail, each with where its reads end and how many of them still do.
    private readonly Dictionary<string, (int At, int Times)> _readFaults = new(StringComparer.Ordinal);

    /// <summary>
    /// Makes the next <paramref name="times"/> reads of a file (its path as requests carry it, or "Vmc/name.bin" for one of
    /// <see cref="Files"/> read by its name) end after <paramref name="at"/> bytes with no error, though it lists at its whole size: what fileXio makes of a read the card's
    /// driver failed partway, as on an unreadable page or a dirty contact. A read begins at offset 0.
    /// </summary>
    public void FailReads(string path, int at, int times = int.MaxValue) => _readFaults[path] = (at, times);

    // How far a read of a file of so many bytes gives them: to its end, or only to where FailReads ends it.
    private int ReadsTo(string path, uint offset, int length)
    {
        if (!_readFaults.TryGetValue(path, out var fault))
        {
            return length;
        }

        if (offset == 0)
        {
            if (fault.Times == 0)
            {
                _readFaults.Remove(path);
                return length;
            }

            _readFaults[path] = (fault.At, fault.Times - 1);
        }

        return Math.Min(fault.At, length);
    }

    /// <summary>
    /// Asked before each PATH_WRITE of a path is served: a status to answer instead, such as -ENOSPC for a full card, or 0
    /// to write it. The .part goes, as Loadout Bay deletes it.
    /// </summary>
    public Func<string, int>? PathWriteStatus { get; set; }

    /// <summary>Asked before each PATH_DELETE on a fake memory card is served: a status to answer instead, nothing deleted, or 0.</summary>
    public Func<string, int>? PathDeleteStatus { get; set; }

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

    /// <summary>Each PATH_READ request taken: its path, offset and the bytes it asked for.</summary>
    public List<(string Path, uint Offset, uint Length)> PathReads { get; } = [];

    /// <summary>
    /// The memory cards in the two slots as file systems (<see cref="FakeCard"/>): a slot that holds one serves the PATH
    /// commands on its device (<c>mc0:/</c>, <c>mc1:/</c>) from it, and once either holds one, CARD_INFO tells both from
    /// them (a slot without one has no card), else it answers <see cref="CardSlots"/>. A slot's card and
    /// <see cref="PathFiles"/> or <see cref="PathFolders"/> under its device are never both set: setting one with the
    /// other there throws.
    /// </summary>
    public FakeCardSlots Cards { get; }

    /// <summary>A status CARD_INFO answers instead of its slots, such as -EIO for a look that failed; 0 answers.</summary>
    public int CardInfoStatus { get; set; }

    /// <summary>A reply CARD_INFO gives instead of its slots, such as one of the wrong size; null answers.</summary>
    public byte[]? CardInfoPayload { get; set; }

    /// <summary>Asked before PATH_LIST of a path is served: a status to answer instead, such as -EIO, or 0 to serve it.</summary>
    public Func<string, int>? PathListStatus { get; set; }

    /// <summary>
    /// What a test set up that the fake can't serve, such as a slot with both a fake card and <see cref="PathFiles"/>: the
    /// request fails with -EINVAL, and <see cref="Dispose"/> fails the test with these.
    /// </summary>
    public List<string> Misuses { get; } = [];

    /// <summary>
    /// Called with each PATH request's command and path (CONSOLE_INFO aside) as it is taken, before it is served: a test
    /// swaps a card, takes one out or cancels at that request.
    /// </summary>
    public Action<uint, string>? BeforePathRequest { get; set; }

    /// <summary>Called with each command as it is taken, before it is served: a test changes a card at a CARD_FORMAT.</summary>
    public Action<uint>? BeforeCommand { get; set; }

    /// <summary>
    /// Asked after a PATH command on a fake card was served with 0: a status to answer instead, as when the card's driver
    /// answered an error for a change it made (PCSX2's MCMAN once answered -51 so), or 0 to answer as served.
    /// </summary>
    public Func<uint, string, int>? StatusAfterDoing { get; set; }

    private readonly (FakeCard? Card, int After)?[] _swaps = new (FakeCard?, int)?[2];

    // A slot whose card the driver will tell was swapped, at the next look; and one this connection holds as swapped, whose
    // changes get -ESTALE until the connection ends. Only a look after the connection found its setup signs a swap.
    private readonly bool[] _swapPending = new bool[2];
    private readonly bool[] _swapSign = new bool[2];
    private bool _setupFound;

    // The file on a fake card the connection's PATH_WRITE with the new card file flag is writing, and the .part a plain
    // PATH_WRITE is, until their commits: the connection's end removes them, as Loadout Bay does.
    private (FakeCard Card, string Path)? _cardNewFile;
    private (FakeCard Card, string Path)? _cardPart;

    /// <summary>
    /// Puts <paramref name="card"/> in <paramref name="slot"/> (0 or 1) in place of the card there, or takes the card out
    /// (null), now or once <paramref name="afterRequests"/> more requests on that slot are served. The card's driver tells the
    /// swap once, to the next look at the slot (a command on its card, CARD_INFO), and Loadout Bay signs it as paths.c does:
    /// only when that connection had found its setup (a PATH command or CONSOLE_INFO) before, so from that request until
    /// the connection ends every change on the slot gets -ESTALE and CARD_INFO shows the swap. A swap a look takes before
    /// the setup is found, the setup's own looks, and one made between connections (Loadout Bay forgets the slots when a
    /// connection ends) are that connection's own card, with no sign.
    /// </summary>
    public void SwapCard(int slot, FakeCard? card, int afterRequests = 0)
    {
        if (afterRequests > 0)
        {
            _swaps[slot] = (card, afterRequests);
            return;
        }

        Cards.Put(slot, card ?? new FakeCard(BayCardKind.None));
        _swapPending[slot] = true;
    }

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

        // What the test set up that the fake couldn't serve fails the test, once everything is stopped.
        Assert.Empty(Misuses);
    }

    private async Task ServeAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            using var client = await _listener.AcceptTcpClientAsync(_stop.Token);

            // Loadout Bay forgot the slots when the last connection ended: a card swapped since is this connection's own.
            Array.Clear(_swapPending);
            _setupFound = false;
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

                // So does one on a fake card, and a .part, unless the card was taken out or swapped meanwhile.
                foreach (var left in new[] { _cardNewFile, _cardPart })
                {
                    if (left is { } file && file.Card.IsIn && Cards.Holds(file.Card))
                    {
                        file.Card.Remove(file.Path);
                    }
                }

                _cardNewFile = null;
                _cardPart = null;
                Array.Clear(_swapSign);
                _setupFound = false;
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
            BeforeCommand?.Invoke(command);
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

            // The new copy is recorded as started before ELF_RUN's answer goes, so a test that has the answer sees it.
            var started = _pendingTag;
            if (started is not null && !NewCopyNeverStarts)
            {
                StartedElfs.Add(_elf!);
                RunTag = started;
            }

            await stream.WriteAsync(reply, _stop.Token);
            if (started is not null)
            {
                // Like Loadout Bay: the connection closes and the new copy answers the next one.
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

        var asked = BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(BayWire.FileFieldsBytes));
        var end = ReadsTo(key.Folder + "/" + key.Name, asked, content.Length);
        var offset = (int)Math.Min(asked, end);
        var length = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(BayWire.FileFieldsBytes + 4)), BayWire.FileChunkMaxBytes);
        return (0, content.AsSpan(offset, Math.Min(length, end - offset)).ToArray());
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

        // OPL's cards the PATH commands keep, in the VMC folder of OPL's partition, count too.
        if (!Files.ContainsKey(key)
            && !(key.Folder == BayFolder.Vmc && PathFiles.Keys.Any(path => path.StartsWith("hdd0:", StringComparison.Ordinal) && path.EndsWith("/VMC/" + key.Name, StringComparison.Ordinal))))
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
        // The connection's first PATH command or CONSOLE_INFO finds the setup.
        FindSetup();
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
        BeforePathRequest?.Invoke(command, path);
        var confirmed = (flags & BayWire.PathFlagConfirmed) != 0;
        var newCardFile = (flags & BayWire.PathFlagNewCardFile) != 0;
        var extra = request.AsSpan(BayWire.PathFieldsBytes);
        if (command == BayWire.CommandPathRead)
        {
            PathReads.Add((path, BinaryPrimitives.ReadUInt32LittleEndian(extra), BinaryPrimitives.ReadUInt32LittleEndian(extra[4..])));
        }

        if (CardSlotOf(path) is { } slot)
        {
            if (Misused(slot))
            {
                return (BayWire.StatusInvalid, []);
            }

            if (CardRequest(slot) is { } card)
            {
                var served = CardCommand(slot, card, command, path, flags, extra);
                return served.Status == 0 && StatusAfterDoing?.Invoke(command, path) is { } after and not 0 ? (after, []) : served;
            }
        }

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

        // A mode only where the place, and everything a folder holds, is nothing but the card's question: the Guard's
        // Confirm by itself (a launcher's or settings file) or Never gets -EACCES with its reason, the yes or not.
        if (mode != 0)
        {
            foreach (var place in PathFiles.Keys.Concat(PathFolders).Where(key => key.StartsWith(path + "/", StringComparison.Ordinal)).Prepend(path))
            {
                if (Guard(place, false) is { Status: not 0 } judged && judged.Reason != FakeCard.CardQuestion)
                {
                    return Refusal(BayWire.StatusAccessDenied, judged.Reason);
                }
            }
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

    // The slots: from the fake cards when a test put one in (a slot without one has none), else CardSlots; a status or a
    // reply a test sets instead.
    private (int Status, byte[] Payload) CardInfo(byte[] request)
    {
        if (request.Length != 0)
        {
            return (BayWire.StatusInvalid, []);
        }

        Look(0);
        Look(1);
        if (CardInfoStatus != 0)
        {
            return (CardInfoStatus, []);
        }

        if (CardInfoPayload is { } given)
        {
            return (0, given);
        }

        var slots = Cards.AnySet
            ? [.. Enumerable.Range(0, 2).Select(i => Cards[i] is { } card
                ? new BayCardSlot(card.Shown, card.Shown == BayCardKind.Ps2 ? card.FreeKb : 0, 0, _swapSign[i])
                : new BayCardSlot(BayCardKind.None, 0, 0, _swapSign[i]))]
            : CardSlots;
        var payload = new byte[BayWire.CardInfoReplyBytes];
        for (var i = 0; i < 2; i++)
        {
            var slot = payload.AsSpan(i * 16);
            BinaryPrimitives.WriteUInt32LittleEndian(slot, (uint)slots[i].Kind);
            BinaryPrimitives.WriteUInt32LittleEndian(slot[4..], (uint)slots[i].FreeKb);
            BinaryPrimitives.WriteUInt32LittleEndian(slot[8..], (uint)slots[i].SizeKb);
            BinaryPrimitives.WriteUInt32LittleEndian(slot[12..], slots[i].Swapped ? BayWire.CardFlagSwapped : 0);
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

        FindSetup();
        CardFormats.Add((flags, slot));
        if (Misused((int)slot))
        {
            return (BayWire.StatusInvalid, []);
        }

        var card = CardRequest((int)slot);
        if (card is not null && !(card.Shown is BayCardKind.Ps2 or BayCardKind.Ps2Unformatted))
        {
            return (BayWire.StatusNoDevice, []);
        }

        if (card is not null && _swapSign[slot])
        {
            return (BayWire.StatusStale, []);
        }

        var (status, reason) = FormatStatus;
        if (status == 0 && (flags & BayWire.PathFlagConfirmed) == 0)
        {
            (status, reason) = (BayWire.StatusCancelled, FakeCard.CardQuestion);
        }

        if (status != 0)
        {
            return Refusal(status, reason);
        }

        if (card is not null)
        {
            card.Format();
            return (0, []);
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
        return status == 0 ? null : Refusal(status, reason);
    }

    // A refusal's reply: the guard's (Never, Confirm) carries its reason, NUL-padded; any other status nothing.
    private static (int Status, byte[] Payload) Refusal(int status, string reason)
    {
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

        var end = ReadsTo(path, offset, content.Length);
        var start = (int)Math.Min(offset, (uint)end);
        return (0, content.AsSpan(start, (int)Math.Min(Math.Min(length, (uint)BayWire.FileChunkMaxBytes), (uint)(end - start))).ToArray());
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

        return TreeReply();
    }

    // The count's next reply: two places more, and done once all are counted.
    private (int Status, byte[] Payload) TreeReply()
    {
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

    // The slot a path's device is (mc0: 0, mc1: 1), in any case, or null off the memory cards.
    private static int? CardSlotOf(string path) =>
        path.StartsWith("mc0:", StringComparison.OrdinalIgnoreCase) ? 0 : path.StartsWith("mc1:", StringComparison.OrdinalIgnoreCase) ? 1 : null;

    // A path on a card as the card names it: its names' bytes (escapes decoded), from its root, "" for the root.
    private static string CardPath(string path) => string.Join('/', path[4..].Split('/', StringSplitOptions.RemoveEmptyEntries).Select(BayWire.UnescapeName));

    /// <summary>True when <see cref="PathFiles"/> or <see cref="PathFolders"/> hold anything on the slot's device.</summary>
    internal bool HasPathFilesOn(int slot)
    {
        var device = slot == 0 ? "mc0:" : "mc1:";
        return PathFiles.Keys.Concat(PathFolders).Any(path => path.Equals(device, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(device + "/", StringComparison.OrdinalIgnoreCase));
    }

    // The fake card serving a request on a slot, after the swap and the taking out a test asked for after so many requests,
    // or null for a slot PathFiles serves.
    private FakeCard? CardRequest(int slot)
    {
        // So many requests are served by the card there; the one after them meets the other.
        if (_swaps[slot] is { } swap)
        {
            _swaps[slot] = swap.After == 0 ? null : swap with { After = swap.After - 1 };
            if (swap.After == 0)
            {
                SwapCard(slot, swap.Card);
            }
        }

        Look(slot);
        var card = Cards[slot];
        card?.CountRequest();
        return card;
    }

    // A request on a slot a test gave both a fake card and PathFiles or PathFolders: recorded for Dispose, and answered
    // -EINVAL, so the fake goes on serving.
    private bool Misused(int slot)
    {
        if (Cards[slot] is null || !HasPathFilesOn(slot))
        {
            return false;
        }

        Misuses.Add("A test set both a fake card and PathFiles or PathFolders on memory card " + (slot + 1).ToString(CultureInfo.InvariantCulture) + ".");
        return true;
    }

    // The setup, found at a connection's first PATH command or CONSOLE_INFO: its looks at both slots take a swap the driver
    // tells them without a sign, as they have nothing to compare with yet (paths.c's baseline look).
    private void FindSetup()
    {
        if (!_setupFound)
        {
            Array.Clear(_swapPending);
            _setupFound = true;
        }
    }

    // A look at a slot (a command on its card, CARD_INFO): it takes a swap the driver tells, signed until the connection ends
    // only once the setup was found (paths.c paths_card_seen).
    private void Look(int slot)
    {
        _swapSign[slot] |= _swapPending[slot] && _setupFound;
        _swapPending[slot] = false;
    }

    // A PATH command on a fake card, as Loadout Bay serves one through the card's driver.
    private (int Status, byte[] Payload) CardCommand(int slot, FakeCard card, uint command, string path, uint flags, ReadOnlySpan<byte> extra)
    {
        var at = CardPath(path);
        var confirmed = (flags & BayWire.PathFlagConfirmed) != 0;
        var newCardFile = (flags & BayWire.PathFlagNewCardFile) != 0;
        if (command == BayWire.CommandPathClass)
        {
            // PATH_CLASS goes to no device: every change on a card is its question, or the place's own class.
            var (placeClass, placeReason) = card.Strictest(at, inside: false);
            var payload = new byte[BayWire.PathClassReplyBytes];
            BinaryPrimitives.WriteUInt32LittleEndian(payload, (uint)(placeClass == BayPathClass.Free ? BayPathClass.Confirm : placeClass));
            Encoding.UTF8.GetBytes(placeClass == BayPathClass.Free ? FakeCard.CardQuestion : placeReason).CopyTo(payload, 4);
            return (0, payload);
        }

        if (!card.IsIn)
        {
            // A card taken out keeps what was being written on it: Loadout Bay can't remove it.
            _cardNewFile = _cardNewFile?.Card == card ? null : _cardNewFile;
            _cardPart = _cardPart?.Card == card ? null : _cardPart;
            return (BayWire.StatusNoDevice, []);
        }

        var first = extra.Length >= 4 ? BinaryPrimitives.ReadUInt32LittleEndian(extra) : 0;
        var second = extra.Length >= 8 ? BinaryPrimitives.ReadUInt32LittleEndian(extra[4..]) : 0;
        return command switch
        {
            BayWire.CommandPathList => CardList(card, at, path, (flags & BayWire.PathFlagAllNames) != 0, first),
            BayWire.CommandPathRead => CardRead(card, at, path, first, second),
            BayWire.CommandPathWrite when newCardFile => CardNewFileWrite(slot, card, at, path, confirmed, first, extra[4..].ToArray()),
            BayWire.CommandPathWrite => CardPartWrite(slot, card, at, path, confirmed, first, extra[4..].ToArray()),
            BayWire.CommandPathCommit when newCardFile => CardNewFileCommit(slot, card, at, path, confirmed, first),
            BayWire.CommandPathCommit => CardPartCommit(slot, card, at, confirmed, first),
            BayWire.CommandPathMkdir => CardMkdir(slot, card, at, confirmed),
            BayWire.CommandPathDelete => CardDelete(slot, card, at, path, confirmed),
            BayWire.CommandPathTree => CardTree(card, at, path, first),
            BayWire.CommandPathSetInfo => CardSetInfo(slot, card, at, path, flags, first, second, extra.Length >= 12 ? BinaryPrimitives.ReadUInt32LittleEndian(extra[8..]) : 0),
            _ => PathText(extra) is { } to && IsMadeName(to) ? CardRename(slot, card, at, to, confirmed) : (BayWire.StatusInvalid, []),
        };
    }

    // A change on the card in slot: null to go on, or Loadout Bay's refusal: -ESTALE while the slot holds a swap, the
    // guard's Never (-EACCES) for the place or, with inside, anything in it, and without the yes the card's question or the
    // place's own (-ECANCELED).
    private (int Status, byte[] Payload)? CardChange(int slot, FakeCard card, string at, bool confirmed, bool inside)
    {
        if (_swapSign[slot])
        {
            return (BayWire.StatusStale, []);
        }

        var (placeClass, reason) = card.Strictest(at, inside);
        return placeClass == BayPathClass.Never ? Refusal(BayWire.StatusAccessDenied, reason)
            : confirmed ? null
            : Refusal(BayWire.StatusCancelled, placeClass == BayPathClass.Confirm ? reason : FakeCard.CardQuestion);
    }

    // A folder's entries in the card's order, their modes in the flags' upper half (0 when the card gives none), a name a
    // path can't carry as it is only with allNames, and then marked odd.
    private (int Status, byte[] Payload) CardList(FakeCard card, string at, string path, bool allNames, uint first)
    {
        if (PathListStatus?.Invoke(path) is { } status and not 0)
        {
            return (status, []);
        }

        if (!card.IsFolder(at))
        {
            return (card.IsFile(at) ? BayWire.StatusBadOplPartition : BayWire.StatusNotFound, []);
        }

        var all = card.Children(at)
            .Where(entry => BayWire.IsPathName(entry.Name) || (allNames && entry.Name.Length is > 0 and < BayWire.PathNameBytes && entry.Name is not ("." or "..")))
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
                | (card.GivesModes ? (uint)page[i].Mode << BayWire.PathEntryModeShift : 0));
            BinaryPrimitives.WriteUInt32LittleEndian(entry[(BayWire.PathNameBytes + 4)..], (uint)(page[i].Listed ?? page[i].Data.Length));
            BinaryPrimitives.WriteUInt32LittleEndian(entry[(BayWire.PathNameBytes + 8)..], Seconds(page[i].Modified));
        }

        return (0, payload);
    }

    // At most 64 KiB of a file from an offset; fewer at its end.
    private (int Status, byte[] Payload) CardRead(FakeCard card, string at, string path, uint offset, uint length)
    {
        if (PathReadStatus?.Invoke(path) is { } status and not 0)
        {
            return (status, []);
        }

        if (card.IsFolder(at))
        {
            return (BayWire.StatusIsFolder, []);
        }

        if (card.Find(at) is not { } file)
        {
            return (BayWire.StatusNotFound, []);
        }

        var end = ReadsTo(path, offset, file.Data.Length);
        var start = (int)Math.Min(offset, (uint)end);
        return (0, file.Data.AsSpan(start, (int)Math.Min(Math.Min(length, (uint)BayWire.FileChunkMaxBytes), (uint)(end - start))).ToArray());
    }

    // The new card file flag: a new file in a folder (not at the card's root), in a place that is only the card's question,
    // written straight to its name; offset 0 starts it, or starts again this connection's own; a failed chunk, one at another
    // offset and a full card remove it.
    private (int Status, byte[] Payload) CardNewFileWrite(int slot, FakeCard card, string at, string path, bool confirmed, uint offset, byte[] chunk)
    {
        if (CardNewFileRefusal(slot, card, at, confirmed) is { } refusal)
        {
            return refusal;
        }

        var ours = _cardNewFile is { } own && own.Card == card && own.Path == at;
        if (offset == 0 && !ours)
        {
            if (_cardNewFile is { } other)
            {
                other.Card.Remove(other.Path);
                _cardNewFile = null;
            }

            if (card.Find(at) is not null)
            {
                return (BayWire.StatusExists, []);
            }
        }
        else if (!ours)
        {
            return (BayWire.StatusInvalid, []);
        }

        var held = offset == 0 ? [] : card.Find(at)!.Data;
        var status = PathWriteStatus?.Invoke(path) ?? 0;
        if (status == 0 && (chunk.Length is 0 or > BayWire.FileChunkMaxBytes || held.Length != offset))
        {
            status = BayWire.StatusInvalid;
        }

        if (status == 0 && !card.TakeRoom(chunk.Length))
        {
            status = BayWire.StatusNoSpace;
        }

        if (status == 0)
        {
            card.Put(at, [.. held, .. chunk], PathClock);
            status = card.FreeKb < 0 ? BayWire.StatusNoSpace : 0;
        }

        if (status != 0)
        {
            card.Remove(at);
            _cardNewFile = null;
            return (status, []);
        }

        _cardNewFile = (card, at);
        return (0, []);
    }

    // The file this connection wrote with the flag must hold exactly size bytes; one of 0 bytes is made by its commit alone.
    private (int Status, byte[] Payload) CardNewFileCommit(int slot, FakeCard card, string at, string path, bool confirmed, uint size)
    {
        if (CardNewFileRefusal(slot, card, at, confirmed) is { } refusal)
        {
            return refusal;
        }

        if (_cardNewFile is not { } own || own.Card != card || own.Path != at)
        {
            if (size != 0)
            {
                return (BayWire.StatusNotFound, []);
            }

            if (card.Find(at) is not null)
            {
                return (BayWire.StatusExists, []);
            }

            card.Put(at, [], PathClock);
            if (card.FreeKb < 0)
            {
                card.Remove(at);
                return (BayWire.StatusNoSpace, []);
            }
        }
        else if (card.Find(at)!.Data.Length != size)
        {
            card.Remove(at);
            _cardNewFile = null;
            return (BayWire.StatusBrokenPipe, []);
        }

        _cardNewFile = null;
        NewCardFiles.Add(path);
        return (0, []);
    }

    // What refuses the new card file flag: a file at the card's root (-EINVAL), a name of more than 31 bytes, a swap, the
    // guard's Never, a place that is more than the card's question (-EINVAL), no yes, a folder that isn't there.
    private (int Status, byte[] Payload)? CardNewFileRefusal(int slot, FakeCard card, string at, bool confirmed)
    {
        var slash = at.LastIndexOf('/');
        if (slash < 0)
        {
            return (BayWire.StatusInvalid, []);
        }

        if (at.Length - slash - 1 > McLayout.MostNameBytes)
        {
            return (BayWire.StatusNameTooLong, []);
        }

        if (_swapSign[slot])
        {
            return (BayWire.StatusStale, []);
        }

        var (placeClass, reason) = card.Strictest(at, inside: false);
        if (placeClass == BayPathClass.Never)
        {
            return Refusal(BayWire.StatusAccessDenied, reason);
        }

        if (placeClass == BayPathClass.Confirm)
        {
            return (BayWire.StatusInvalid, []);
        }

        if (!confirmed)
        {
            return Refusal(BayWire.StatusCancelled, FakeCard.CardQuestion);
        }

        return card.IsFolder(at[..slash]) ? null : (BayWire.StatusNotFound, []);
    }

    // A plain write on a card goes into <name>.part, a name of at most 26 bytes.
    private (int Status, byte[] Payload) CardPartWrite(int slot, FakeCard card, string at, string path, bool confirmed, uint offset, byte[] chunk)
    {
        if (at.Length - at.LastIndexOf('/') - 1 > 26)
        {
            return (BayWire.StatusNameTooLong, []);
        }

        if (CardChange(slot, card, at, confirmed, inside: false) is { } refusal)
        {
            return refusal;
        }

        if (card.IsFolder(at))
        {
            return (BayWire.StatusIsFolder, []);
        }

        var slash = at.LastIndexOf('/');
        if (!card.IsFolder(slash < 0 ? string.Empty : at[..slash]))
        {
            return (BayWire.StatusNotFound, []);
        }

        var part = at + ".part";
        var held = offset == 0 ? [] : card.Find(part)?.Data ?? [];
        var status = PathWriteStatus?.Invoke(path) ?? 0;
        if (status == 0 && (chunk.Length is 0 or > BayWire.FileChunkMaxBytes || held.Length != offset))
        {
            status = BayWire.StatusInvalid;
        }

        if (status == 0 && !card.TakeRoom(chunk.Length))
        {
            status = BayWire.StatusNoSpace;
        }

        if (status == 0)
        {
            card.Put(part, [.. held, .. chunk], PathClock);
            status = card.FreeKb < 0 ? BayWire.StatusNoSpace : 0;
        }

        if (status != 0)
        {
            card.Remove(part);
            _cardPart = null;
            return (status, []);
        }

        _cardPart = (card, part);
        return (0, []);
    }

    // The old file becomes <name>.bak, replacing an older one, and the .part takes its name.
    private (int Status, byte[] Payload) CardPartCommit(int slot, FakeCard card, string at, bool confirmed, uint size)
    {
        if (CardChange(slot, card, at, confirmed, inside: false) is { } refusal)
        {
            return refusal;
        }

        var part = at + ".part";
        if (card.Find(part) is not { } written)
        {
            return (BayWire.StatusNotFound, []);
        }

        card.Remove(part);
        _cardPart = null;
        if (written.Data.Length != size)
        {
            return (BayWire.StatusBrokenPipe, []);
        }

        if (card.Find(at) is { } old)
        {
            card.Remove(at + ".bak");
            card.Put(at + ".bak", old.Data, PathClock);
        }

        card.Put(at, written.Data, PathClock);
        return (0, []);
    }

    // One folder, whose parent is there, named in at most 31 bytes; one there already gives 0.
    private (int Status, byte[] Payload) CardMkdir(int slot, FakeCard card, string at, bool confirmed)
    {
        if (at.Length == 0)
        {
            return (BayWire.StatusInvalid, []);
        }

        var slash = at.LastIndexOf('/');
        if (at.Length - slash - 1 > McLayout.MostNameBytes)
        {
            return (BayWire.StatusNameTooLong, []);
        }

        if (CardChange(slot, card, at, confirmed, inside: false) is { } refusal)
        {
            return refusal;
        }

        if (card.IsFolder(at))
        {
            return (0, []);
        }

        if (card.IsFile(at))
        {
            return (BayWire.StatusExists, []);
        }

        if (!card.IsFolder(slash < 0 ? string.Empty : at[..slash]))
        {
            return (BayWire.StatusNotFound, []);
        }

        card.PutFolder(at, PathClock);
        if (card.FreeKb < 0)
        {
            card.Remove(at);
            return (BayWire.StatusNoSpace, []);
        }

        return (0, []);
    }

    // A file, or a folder with everything in it, judged by the strictest place inside; a file that is the guard's Confirm by
    // itself (a launcher's or settings file) is kept as <name>.bak, and so are the folders that hold one. The connection's
    // own new card file and .part go without the yes.
    private (int Status, byte[] Payload) CardDelete(int slot, FakeCard card, string at, string path, bool confirmed)
    {
        if (at.Length == 0)
        {
            return (BayWire.StatusInvalid, []);
        }

        if (PathDeleteStatus?.Invoke(path) is { } status and not 0)
        {
            return (status, []);
        }

        if ((_cardNewFile is { } file && file.Card == card && file.Path == at) || (_cardPart is { } part && part.Card == card && part.Path == at))
        {
            card.Remove(at);
            _cardNewFile = _cardNewFile?.Path == at ? null : _cardNewFile;
            _cardPart = _cardPart?.Path == at ? null : _cardPart;
            PathDeletes.Add(path);
            return (0, []);
        }

        if (card.Find(at) is null)
        {
            return (BayWire.StatusNotFound, []);
        }

        if (CardChange(slot, card, at, confirmed, inside: true) is { } refusal)
        {
            return refusal;
        }

        card.Delete(at);
        PathDeletes.Add(path);
        return (0, []);
    }

    // Counts under a path as Loadout Bay does, its class the strictest of the path and everything in it: on a card at least
    // the card's question.
    private (int Status, byte[] Payload) CardTree(FakeCard card, string at, string path, uint goOn)
    {
        if (goOn > 1 || (goOn == 1 && _tree?.Path != path))
        {
            _tree = null;
            return (BayWire.StatusInvalid, []);
        }

        if (goOn == 0)
        {
            if (at.Length > 0 && card.Find(at) is null)
            {
                _tree = null;
                return (BayWire.StatusNotFound, []);
            }

            var places = card.IsFile(at)
                ? [card.Find(at)!.Data.Length]
                : card.Under(at).Select(entry => entry.IsFolder ? (long?)null : entry.Data.Length).ToList();
            var (placeClass, reason) = card.Strictest(at, inside: true);
            _tree = placeClass == BayPathClass.Free
                ? new TreeCount(path, places, BayPathClass.Confirm, FakeCard.CardQuestion)
                : new TreeCount(path, places, placeClass, reason);
        }

        return TreeReply();
    }

    // Times (seconds since 2000, 0 to leave) and the permission bits, merged into the mode (0 to leave), judged as a write;
    // a mode only where the place, and all a folder holds, is nothing but the card's question (-EACCES otherwise).
    private (int Status, byte[] Payload) CardSetInfo(int slot, FakeCard card, string at, string path, uint flags, uint created, uint modified, uint mode)
    {
        if (at.Length == 0 || (mode & ~BayWire.CardPermissionBits) != 0)
        {
            return (BayWire.StatusInvalid, []);
        }

        if (_swapSign[slot])
        {
            return (BayWire.StatusStale, []);
        }

        if (card.Find(at) is not { } entry)
        {
            return (BayWire.StatusNotFound, []);
        }

        var (ownClass, ownReason) = card.Strictest(at, inside: false);
        if (ownClass == BayPathClass.Never)
        {
            return Refusal(BayWire.StatusAccessDenied, ownReason);
        }

        if (mode != 0 && card.Strictest(at, inside: true) is { Class: not BayPathClass.Free } more)
        {
            return Refusal(BayWire.StatusAccessDenied, more.Reason);
        }

        if ((flags & BayWire.PathFlagConfirmed) == 0)
        {
            return Refusal(BayWire.StatusCancelled, ownClass == BayPathClass.Confirm ? ownReason : FakeCard.CardQuestion);
        }

        PathInfos.Add((path, flags, created, modified, mode));
        entry.Created = created == 0 ? entry.Created : BayWire.PathEpoch.AddSeconds(created);
        entry.Modified = modified == 0 ? entry.Modified : BayWire.PathEpoch.AddSeconds(modified);
        entry.Mode = mode == 0 ? entry.Mode : (ushort)((entry.Mode & ~BayWire.CardPermissionBits) | mode);
        return (0, []);
    }

    // A file within its folder, copied to its new name once the card has room, then deleted; a folder gets -ENOTSUP.
    private (int Status, byte[] Payload) CardRename(int slot, FakeCard card, string from, string toPath, bool confirmed)
    {
        if (CardSlotOf(toPath) != slot)
        {
            return (BayWire.StatusOtherFolder, []);
        }

        var to = CardPath(toPath);
        var fromSlash = from.LastIndexOf('/');
        var toSlash = to.LastIndexOf('/');
        if (from.Length == 0 || to.Length == 0)
        {
            return (BayWire.StatusInvalid, []);
        }

        if ((fromSlash < 0 ? string.Empty : from[..fromSlash]) != (toSlash < 0 ? string.Empty : to[..toSlash]))
        {
            return (BayWire.StatusOtherFolder, []);
        }

        if ((CardChange(slot, card, from, confirmed, inside: true) ?? CardChange(slot, card, to, confirmed, inside: false)) is { } refusal)
        {
            return refusal;
        }

        if (card.IsFolder(from))
        {
            return (BayWire.StatusNotSupported, []);
        }

        if (card.Find(from) is not { } file)
        {
            return (BayWire.StatusNotFound, []);
        }

        if (card.Find(to) is not null)
        {
            return (BayWire.StatusExists, []);
        }

        card.Put(to, file.Data, PathClock);
        if (card.FreeKb < 0)
        {
            card.Remove(to);
            return (BayWire.StatusNoSpace, []);
        }

        card.Remove(from);
        return (0, []);
    }

    // A time as a listing gives it: seconds since 2000, 0 for none.
    private static uint Seconds(DateTime time) =>
        time > BayWire.PathEpoch ? (uint)Math.Min((time.ToUniversalTime() - BayWire.PathEpoch).TotalSeconds, uint.MaxValue) : 0;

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

/// <summary>
/// The two memory card slots of a <see cref="FakeLoadoutBay"/> (<see cref="FakeLoadoutBay.Cards"/>): 0 for memory card 1,
/// 1 for memory card 2, each a <see cref="FakeCard"/> or null. Putting a card in a slot whose device the bay's
/// <see cref="FakeLoadoutBay.PathFiles"/> or <see cref="FakeLoadoutBay.PathFolders"/> already serve throws.
/// </summary>
public sealed class FakeCardSlots(FakeLoadoutBay bay)
{
    private readonly FakeCard?[] _cards = new FakeCard?[2];

    public FakeCard? this[int slot]
    {
        get => _cards[slot];
        set
        {
            if (value is not null && bay.HasPathFilesOn(slot))
            {
                throw new InvalidOperationException("Memory card " + (slot + 1) + " is in PathFiles or PathFolders already: a test sets one or the other.");
            }

            _cards[slot] = value;
        }
    }

    /// <summary>True once a test put a card in either slot: CARD_INFO then tells both from them.</summary>
    internal bool AnySet => _cards.Any(card => card is not null);

    /// <summary>True while <paramref name="card"/> is in a slot.</summary>
    internal bool Holds(FakeCard card) => _cards.Contains(card);

    internal void Put(int slot, FakeCard card) => this[slot] = card;
}

/// <summary>
/// A memory card in a slot of <see cref="FakeLoadoutBay"/> (<see cref="FakeLoadoutBay.Cards"/>): a folder tree, made empty
/// or from a card image (<see cref="From"/>), which the PATH commands on its slot list, read and change as Loadout Bay does
/// through the card's driver. Names are their bytes, one character each (Latin-1), paths are relative to the card's root
/// ("BASLUS-21005KH2S00/icon.sys"), the entries keep the card's order, their modes (<see cref="GivesModes"/>) and times,
/// and the free room is the driver's count. Every change needs the user's yes (the card's question); <see cref="Places"/>
/// gives the guard's own class of a place beyond it, such as a launcher's file.
/// </summary>
public sealed class FakeCard
{
    /// <summary>The mode a save's folder usually has.</summary>
    public const ushort FolderMode = 0x8427;

    /// <summary>The mode a save's file usually has.</summary>
    public const ushort FileMode = 0x8417;

    /// <summary>The guard's reason for every change on a memory card: it needs the user's yes.</summary>
    public const string CardQuestion = "Loadout asks before it changes a memory card.";

    // The room an empty card of each size has, as the card's driver counts it.
    private static readonly ConcurrentDictionary<int, int> EmptyKb = new();

    private readonly List<Entry> _entries = [];
    private int? _takeOutIn;
    private long? _roomBytes;

    /// <summary>An empty card of <paramref name="kind"/>, of 8, 16, 32 or 64 MB.</summary>
    public FakeCard(BayCardKind kind = BayCardKind.Ps2, int megabytes = 8)
    {
        Kind = kind;
        Megabytes = megabytes;
    }

    /// <summary>What CARD_INFO says the card is: a formatted PS2 card is read and changed; any other kind is no card to the PATH commands (-ENODEV).</summary>
    public BayCardKind Kind { get; set; }

    public int Megabytes { get; }

    /// <summary>False lists every entry's mode as 0, as a Loadout Bay before 0.12.0-dev.136, or one MCSERV didn't give, does.</summary>
    public bool GivesModes { get; set; } = true;

    /// <summary>True once the card was taken out of its slot: the slot has no card, and the card keeps what it holds.</summary>
    public bool TakenOut { get; set; }

    /// <summary>
    /// The guard's own class of a place on the card (a path from its root), beyond the card's question: Never with its
    /// reason for a place Loadout Bay never changes, Confirm with its reason for a launcher's or settings file, else Free.
    /// </summary>
    public Func<string, (BayPathClass Class, string Reason)> Places { get; set; } = _ => (BayPathClass.Free, string.Empty);

    /// <summary>The room an empty card of this size has, in KB, as the card's driver counts it.</summary>
    public int TotalKb => EmptyKb.GetOrAdd(Megabytes, size => McImage.Open(VmcImage.Create(size, DateTimeOffset.UnixEpoch)).TotalKb);

    /// <summary>The free room in KB: each file in whole clusters, each folder's entries two to a cluster.</summary>
    public int FreeKb
    {
        get
        {
            var used = Clusters(2 + Children(string.Empty).Count()) - 1;
            foreach (var entry in _entries)
            {
                used += entry.IsFolder ? Clusters(2 + Children(entry.Path).Count()) : (entry.Data.Length + McLayout.ClusterBytes - 1) / McLayout.ClusterBytes;
            }

            return TotalKb - used;
        }
    }

    /// <summary>What the slot shows: <see cref="Kind"/>, or no card once taken out.</summary>
    internal BayCardKind Shown => TakenOut ? BayCardKind.None : Kind;

    /// <summary>True while the PATH commands can read and change it.</summary>
    internal bool IsIn => Shown == BayCardKind.Ps2;

    /// <summary>A formatted card holding every folder and file of a card image, with their modes and times.</summary>
    public static FakeCard From(byte[] image)
    {
        var read = McImage.Open(image);
        var card = new FakeCard(BayCardKind.Ps2, read.Megabytes);
        void Add(string folder)
        {
            foreach (var entry in read.List(folder))
            {
                var path = folder.Length == 0 ? entry.Name : folder + "/" + entry.Name;
                card._entries.Add(new Entry(path, entry.IsFolder, entry.Mode, entry.Created, entry.Modified, entry.IsFolder ? [] : read.ReadFile(path)));
                if (entry.IsFolder)
                {
                    Add(path);
                }
            }
        }

        Add(string.Empty);
        return card;
    }

    /// <summary>A folder at <paramref name="path"/>, after the entries there.</summary>
    public FakeCard WithFolder(string path, DateTime? time = null, ushort mode = FolderMode)
    {
        _entries.Add(new Entry(path, true, mode, time ?? BayWire.PathEpoch, time ?? BayWire.PathEpoch, []));
        return this;
    }

    /// <summary>A file at <paramref name="path"/>, in a folder that is there, after the entries there.</summary>
    public FakeCard WithFile(string path, byte[] data, DateTime? time = null, ushort mode = FileMode)
    {
        _entries.Add(new Entry(path, false, mode, time ?? BayWire.PathEpoch, time ?? BayWire.PathEpoch, data));
        return this;
    }

    /// <summary>A save in the card's root: its folder, files and the folders in it, with their modes and times.</summary>
    public FakeCard WithSave(SaveContent save, string folder = "")
    {
        var path = folder.Length == 0 ? save.Folder : folder + "/" + save.Folder;
        _entries.Add(new Entry(path, true, save.Mode, save.Created, save.Modified, []));
        foreach (var file in save.Files)
        {
            _entries.Add(new Entry(path + "/" + file.Name, false, file.Mode, file.Created, file.Modified, file.Data));
        }

        foreach (var inside in save.Folders)
        {
            WithSave(inside, path);
        }

        return this;
    }

    /// <summary>Takes the card out once so many more requests on its slot are served: the next one finds no card.</summary>
    public void TakeOutAfter(int requests)
    {
        TakenOut = requests == 0;
        _takeOutIn = requests == 0 ? null : requests;
    }

    /// <summary>Makes the card full once so many more bytes of files are written to it: the chunk past them gets -ENOSPC.</summary>
    public void FullAfter(int bytes) => _roomBytes = bytes;

    /// <summary>The names in a folder ("" for the root), in the card's order.</summary>
    public IReadOnlyList<string> Names(string folder) => [.. Children(folder).Select(entry => entry.Name)];

    /// <summary>A file's bytes, or null for none there.</summary>
    public byte[]? File(string path) => Find(path) is { IsFolder: false } file ? file.Data : null;

    /// <summary>An entry's mode and times, or null for none there.</summary>
    public (ushort Mode, DateTime Created, DateTime Modified)? Info(string path) => Find(path) is { } entry ? (entry.Mode, entry.Created, entry.Modified) : null;

    /// <summary>Everything on the card, as a card image's reader gives it.</summary>
    public CardContents Contents()
    {
        SaveContent Save(Entry folder) => new(
            folder.Name,
            folder.Mode,
            folder.Created,
            folder.Modified,
            [.. Children(folder.Path).Where(entry => !entry.IsFolder).Select(File)])
        {
            Folders = [.. Children(folder.Path).Where(entry => entry.IsFolder).Select(Save)],
        };
        SaveFile File(Entry file) => new(file.Name, file.Data, file.Mode, file.Created, file.Modified);
        var root = Children(string.Empty).ToList();
        return new CardContents([.. root.Where(entry => entry.IsFolder).Select(Save)], [.. root.Where(entry => !entry.IsFolder).Select(File)]);
    }

    internal Entry? Find(string path) => _entries.Find(entry => entry.Path == path);

    internal bool IsFolder(string path) => path.Length == 0 || Find(path) is { IsFolder: true };

    internal bool IsFile(string path) => Find(path) is { IsFolder: false };

    internal IEnumerable<Entry> Children(string folder) => _entries.Where(entry => ParentOf(entry.Path) == folder);

    internal IEnumerable<Entry> Under(string folder) =>
        _entries.Where(entry => folder.Length == 0 || entry.Path.StartsWith(folder + "/", StringComparison.Ordinal));

    /// <summary>A file's bytes, made after the entries there or changed where it is.</summary>
    internal void Put(string path, byte[] data, DateTime now)
    {
        if (Find(path) is { } file)
        {
            file.Data = data;
            file.Modified = now;
            file.Listed = null;
        }
        else
        {
            _entries.Add(new Entry(path, false, FileMode, now, now, data));
        }
    }

    /// <summary>
    /// A file whose write the PS2's going off cut with its size on the card before all its bytes: listed at
    /// <paramref name="listed"/> bytes, of which only <paramref name="reads"/> read, with no error, as the card's driver gives
    /// it through fileXio.
    /// </summary>
    internal void PutUnreadable(string path, int listed, byte[] reads, DateTime now)
    {
        Put(path, reads, now);
        Find(path)!.Listed = listed;
    }

    internal void PutFolder(string path, DateTime now) => _entries.Add(new Entry(path, true, FolderMode, now, now, []));

    /// <summary>An entry, and everything in it.</summary>
    internal void Remove(string path) => _entries.RemoveAll(entry => entry.Path == path || entry.Path.StartsWith(path + "/", StringComparison.Ordinal));

    /// <summary>
    /// Deletes as Loadout Bay does: a file the guard holds Confirm by itself is kept as <c>&lt;name&gt;.bak</c> (replacing an
    /// older one), and the folders that hold one stay; everything else goes.
    /// </summary>
    internal void Delete(string path)
    {
        var kept = new List<Entry>();
        foreach (var file in _entries.Where(entry => !entry.IsFolder && (entry.Path == path || entry.Path.StartsWith(path + "/", StringComparison.Ordinal))).ToList())
        {
            if (Places(file.Path).Class == BayPathClass.Confirm)
            {
                Remove(file.Path + ".bak");
                kept.Add(file);
                file.Path += ".bak";
            }
            else
            {
                _entries.Remove(file);
            }
        }

        _entries.RemoveAll(entry => entry.IsFolder && (entry.Path == path || entry.Path.StartsWith(path + "/", StringComparison.Ordinal))
            && !kept.Exists(file => file.Path.StartsWith(entry.Path + "/", StringComparison.Ordinal)));
    }

    /// <summary>Empties the card, as a formatted one.</summary>
    internal void Format()
    {
        _entries.Clear();
        Kind = BayCardKind.Ps2;
    }

    /// <summary>The strictest class of a place and, with <paramref name="inside"/>, of everything in it.</summary>
    internal (BayPathClass Class, string Reason) Strictest(string path, bool inside)
    {
        var places = inside ? Under(path).Select(entry => entry.Path).Prepend(path) : [path];
        return places.Select(Places).OrderByDescending(place => place.Class).First();
    }

    /// <summary>Counts a request on the card's slot, which takes it out when a test asked for that.</summary>
    internal void CountRequest()
    {
        if (_takeOutIn is { } left)
        {
            _takeOutIn = left == 0 ? null : left - 1;
            TakenOut |= left == 0;
        }
    }

    /// <summary>Takes room for so many bytes of a file; false once the card is full (<see cref="FullAfter"/>).</summary>
    internal bool TakeRoom(int bytes)
    {
        if (_roomBytes is { } left)
        {
            if (bytes > left)
            {
                _roomBytes = 0;
                return false;
            }

            _roomBytes = left - bytes;
        }

        return true;
    }

    private static string ParentOf(string path)
    {
        var slash = path.LastIndexOf('/');
        return slash < 0 ? string.Empty : path[..slash];
    }

    private static int Clusters(int entries) => (entries + McLayout.EntriesPerCluster - 1) / McLayout.EntriesPerCluster;

    /// <summary>A file or folder on the card: its path from the root, mode, times (UTC) and a file's bytes.</summary>
    internal sealed class Entry(string path, bool isFolder, ushort mode, DateTime created, DateTime modified, byte[] data)
    {
        public string Path { get; set; } = path;

        public bool IsFolder { get; } = isFolder;

        public ushort Mode { get; set; } = mode;

        public DateTime Created { get; set; } = created;

        public DateTime Modified { get; set; } = modified;

        public byte[] Data { get; set; } = data;

        /// <summary>The size the card lists for it when that isn't how far it reads (<see cref="PutUnreadable"/>); else null.</summary>
        public int? Listed { get; set; }

        public string Name => Path[(Path.LastIndexOf('/') + 1)..];
    }
}
