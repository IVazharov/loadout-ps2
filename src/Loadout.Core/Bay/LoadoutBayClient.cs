using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Loadout.Files;
using Loadout.Updates;

namespace Loadout.Bay;

/// <summary>A failure Loadout Bay reported, or a reply that was not Loadout Bay's.</summary>
public class LoadoutBayException : Exception
{
    public LoadoutBayException(string message, int status = 0, Exception? inner = null)
        : base(message, inner)
    {
        Status = status;
    }

    /// <summary>
    /// Loadout Bay's status (a negative errno value), or 0 when the failure was on the PC's side, but for a file that changed
    /// (<see cref="BayFileChangedException.FileChanged"/>).
    /// </summary>
    public int Status { get; }

    /// <summary>True when an install failed and Loadout Bay could not remove what it had copied.</summary>
    public bool PartialCopyLeft { get; init; }

    /// <summary>True when nothing took the connection: refused, unreachable, or no answer in time.</summary>
    public bool Unreachable { get; init; }

    /// <summary>
    /// True when Loadout Bay's port took the connection and its greeting got no answer in time, or the PS2 ended the connection before one: it is on, and
    /// serves another PC, ends what it was at, or hangs. The message says what to do (<see cref="BaySearch.OnButSilent"/>), and the failure inside it what happened.
    /// </summary>
    public bool OnButSilent { get; init; }

    /// <summary>The greeting of a Loadout Bay that speaks another protocol: its version and protocol.</summary>
    public BayHello? Theirs { get; init; }

    /// <summary>True when Loadout Bay doesn't know a command Loadout sent, as one older than 0.12.0 doesn't know the PATH commands.</summary>
    public bool NeedsNewerBay { get; init; }

    /// <summary>True when a reply didn't come in time, so the PS2 may be off or no longer run Loadout Bay.</summary>
    public bool TimedOut { get; init; }

    /// <summary>For a hard disk whose list of games couldn't be read (<see cref="BayLibrary.ReadAsync"/>): the PS2 it is in. Null for any other failure.</summary>
    public ListedPs2? ListOf { get; internal set; }

    /// <summary>
    /// True when a request went out, and its answer didn't come, came too late or can't be told from anything else: whether it was
    /// done isn't known. False for a refusal, which has a <see cref="Status"/>, and where nothing was sent.
    /// </summary>
    public bool NoAnswer { get; init; }

    /// <summary>
    /// True when a change of OPL's partition was asked for and no answer came (<see cref="NoAnswer"/>), so that it may run on the
    /// PS2, and goes on by itself then. False for every other failure of <see cref="LoadoutBayClient.MoveOplAsync"/> and
    /// <see cref="LoadoutBayClient.SwitchOplAsync"/>: that change doesn't run.
    /// </summary>
    public bool OplMayRun { get; init; }

    /// <summary>
    /// The path on the PS2 the failure is about, as Loadout sent it (<c>mass0:/APPS/BOOT.ELF</c>), where it is about one: the
    /// message, which a person may read, names the file alone.
    /// </summary>
    public string? Path { get; init; }

    /// <summary>
    /// What the Logs page alone keeps of a connection nothing took, or whose greeting got no answer: the address and port, and Windows' own words, in
    /// Windows' language, how long Loadout waited, or that the PS2 ended the connection. The message says in plain words what to look at. Null for any other failure.
    /// </summary>
    public string? Technical { get; init; }

    /// <summary>What a line of the Logs page adds in brackets: the <see cref="Path"/>, or what is <see cref="Technical"/>; null for neither.</summary>
    public string? LogNote => Path ?? Technical;

    /// <summary>The message for the Logs page, with the path beside the words that name the file alone, as many files share a name.</summary>
    public string LogText => WithPath(Message, LogNote);

    /// <summary>What a line of the Logs page says of a failure of any kind: Loadout Bay's with its <see cref="LogNote"/>, any other's message.</summary>
    public static string LogTextOf(Exception failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return failure is LoadoutBayException bay ? bay.LogText : failure.Message;
    }

    /// <summary>A line of the Logs page with the path on the PS2 it is about, if any: "… didn't fit. (mass0:/APPS/BOOT.ELF)".</summary>
    public static string WithPath(string line, string? path) => string.IsNullOrEmpty(path) ? line : line + " (" + path + ")";

    /// <summary>
    /// True when a command that changes the hard disk's list of games and partitions ended in the disk's own error (-EIO):
    /// Loadout Bay couldn't read the list, or the disk didn't take the note it makes before each change (its journal), so what
    /// was asked for wasn't done, or not all of it (a game or partition of several pieces stays listed until all of them are
    /// gone), and a list that was whole still is. The disk may be failing; <see cref="LoadoutBayClient.CheckPartitionsAsync"/>
    /// tells a broken list from it. A read that fails doesn't set it.
    /// </summary>
    public bool DiskChangeFailed { get; init; }

    /// <summary>
    /// True when the hard disk took only a part of a change of its list of games and partitions, so that it may still be made, by
    /// the next change or at the next start of Loadout Bay (<see cref="BayWire.StatusChangeHeld"/>): the change asked for, or an
    /// earlier one that refuses it; or when such a change takes away the partition that was to be written in. Neither done nor
    /// surely not made: never <see cref="DiskChangeFailed"/>, and no look at the list tells which.
    /// </summary>
    public bool ChangeHeld => Status == BayWire.StatusChangeHeld;

    /// <summary>
    /// What Loadout Bay is busy with, for <see cref="BayWire.StatusBusy"/>. A file of two names on the USB stick has the same status
    /// (<see cref="BayBusyWith.TwoNames"/>).
    /// </summary>
    public BayBusyWith BusyWith
    {
        get => _busyWith ?? (Status == BayWire.StatusBusy ? BayBusyWith.Install : BayBusyWith.None);
        init => _busyWith = value;
    }

    /// <summary>True when it has to wait for OPL's partition, and no install runs.</summary>
    public bool WaitsForOpl => BusyWith is BayBusyWith.OplJob or BayBusyWith.OplNotSettled or BayBusyWith.OplNotKnown or BayBusyWith.OplElsewhere;

    private readonly BayBusyWith? _busyWith;
}

/// <summary>What keeps Loadout Bay from a command (<see cref="LoadoutBayException.BusyWith"/>).</summary>
public enum BayBusyWith
{
    None,

    /// <summary>It installs a game.</summary>
    Install,

    /// <summary>
    /// Nothing: the USB stick lists the file to change, its <c>.bak</c> or its <c>.part</c> under two names, as a rename cut short
    /// leaves it, and Loadout Bay changes neither.
    /// </summary>
    TwoNames,

    /// <summary>It changes OPL's partition now.</summary>
    OplJob,

    /// <summary>
    /// A change of OPL's partition was cut short and isn't settled (<see cref="LoadoutBayClient.SettleOplMoveAsync"/>): until then
    /// nothing is written in <c>__common</c>, and no partition its record names is removed.
    /// </summary>
    OplNotSettled,

    /// <summary>
    /// Which partition OPL uses isn't known, or this Loadout doesn't know what Loadout Bay says of it: none its record names is removed or
    /// made, and nothing is written in its unfinished one.
    /// </summary>
    OplNotKnown,

    /// <summary>Nothing: OPL uses another partition than as the page read the PS2 (<see cref="LoadoutBayClient.OplWas"/>), which a Connect mends.</summary>
    OplElsewhere,
}

/// <summary>
/// A file on the console that is longer than its folder listed it when it was read: it changed since, so what was read isn't
/// the file. The connection stays in step, so its status isn't 0, as a lost connection's is, nor one Loadout Bay gives
/// (<see cref="FileChanged"/>).
/// </summary>
public sealed class BayFileChangedException(string message) : LoadoutBayException(message, FileChanged)
{
    /// <summary>The status of this exception alone: above 0, where Loadout Bay's are below.</summary>
    public const int FileChanged = 1;
}

/// <summary>
/// The PC's side of a file being sent failed (<see cref="LoadoutBayClient.WritePathFromAsync"/>): it ended before the size it
/// was to have, goes on past it, or couldn't be read, as <see cref="Exception.InnerException"/> then says. The file on the PS2
/// is as it was, its <c>.part</c> is deleted, and the connection stays in step for the next file; where that delete's answer
/// never came, the next command says that the connection was lost.
/// </summary>
public sealed class BaySourceException(string message, Exception? inner = null) : IOException(message, inner);

/// <summary>
/// A change Loadout Bay's never-brick guard refused: <see cref="BayPathClass.Never"/> always, or
/// <see cref="BayPathClass.Confirm"/> without a yes from the user. <see cref="Reason"/> is the guard's, in plain English,
/// for the warning that asks.
/// </summary>
public sealed class BayGuardException(BayPathClass pathClass, string reason, string message, int status)
    : LoadoutBayException(message, status)
{
    public BayPathClass Class { get; } = pathClass;

    public string Reason { get; } = reason;
}

/// <summary>
/// A change to a memory card Loadout Bay refused (<see cref="BayWire.StatusStale"/>) because another card was put in its
/// slot, or a card where there was none, since the connection's setup was found: what Loadout read may be another card's.
/// Loadout reads the card again on a new connection.
/// </summary>
public sealed class BayCardSwappedException(string message, int status) : LoadoutBayException(message, status);

/// <summary>A folder's delete was cancelled between two of its steps: what is <see cref="Reached"/> is gone, the rest is whole.</summary>
public sealed class BayDeleteStoppedException(BayDeleteProgress reached, CancellationToken token)
    : OperationCanceledException("The delete was stopped.", token)
{
    /// <summary>How far the delete was.</summary>
    public BayDeleteProgress Reached { get; } = reached;
}

/// <summary>
/// A change on the USB stick in the PS2 Loadout Bay refused (<see cref="BayWire.StatusStale"/>) because another stick was
/// put in, or a stick where there was none, since the connection's setup was found (Loadout Bay 0.12.0-dev.265 and later):
/// what Loadout read may be another stick's. Loadout reads the stick again on a new connection. PLACE_SPACE answers it too
/// for a stick swapped while its free room was counted.
/// </summary>
public sealed class BayStickSwappedException(string message, int status) : LoadoutBayException(message, status);

/// <summary>
/// A file's read that came short of what was asked twice in a row (since 0.12.0-dev.272), as the device's driver fails it
/// at a bad spot on a USB stick, the hard disk or a memory card, where fileXio gives the bytes before the failed piece with
/// no error: a file's real end is a short reply and then an empty one, never two short ones. <see cref="Reached"/> is the
/// offset in the file the read reached, which its message names, with the size the file's folder lists where the reader
/// has it. Its status is <see cref="BayWire.StatusIo"/>.
/// </summary>
public sealed class BayReadStoppedException(string message, long reached, byte[] part) : LoadoutBayException(message, BayWire.StatusIo)
{
    /// <summary>The offset in the file the read reached; the bytes before it were read.</summary>
    public long Reached { get; } = reached;

    /// <summary>What the read got before it stopped, for a memory card's reader, which judges a file the card reads no further by its part.</summary>
    internal byte[] Part { get; } = part;
}

/// <summary>An install cancelled after it began. Loadout Bay removes what it had copied, which <see cref="PartialCopyRemoved"/> says worked.</summary>
public sealed class BayInstallCancelledException(bool partialCopyRemoved, CancellationToken token)
    : OperationCanceledException(token)
{
    public bool PartialCopyRemoved { get; } = partialCopyRemoved;
}

/// <summary>
/// One connection to Loadout Bay's control port. <see cref="ConnectAsync"/> connects and greets;
/// a connection that does not get past the greeting is closed again. Replies carry no number, so once an exchange didn't end
/// whole (no answer in time, a cancel in the middle of it, a broken reply, a lost connection) an answer may still be to come,
/// which the next command would take for its own: from then on every command fails at once as a lost connection, also when
/// whoever made the first one passed over its error.
/// <para>
/// A connection keeps itself: where no command goes over it for <see cref="BayWaits.Silence"/>, whatever this PC is busy with meanwhile, one long
/// step or thousands of short ones, it sends a HELLO, as Loadout Bay closes one it hears nothing on. Loadout Bay serves one connection at a time, so
/// each is closed as soon as its work is done.
/// </para>
/// </summary>
public sealed class LoadoutBayClient : IDisposable
{
    /// <summary>The first Loadout Bay that makes an empty file by its commit alone, and knows PATH_BROWSE and PATH_CLASSES.</summary>
    public const string EmptyFileBayVersion = "0.12.0-dev.257";

    /// <summary>
    /// The first Loadout Bay whose PATH_BROWSE header carries the USB stick's mark, 32 bytes (<see cref="BayWire.BrowseHeaderBytes"/>),
    /// where dev.257 to dev.264's had 20: <see cref="BrowseAsync"/> reads only such a one.
    /// </summary>
    public const string StickMarkBayVersion = "0.12.0-dev.265";

    /// <summary>The first Loadout Bay that deletes a folder in steps (<see cref="DeletePathAsync(string, bool, TimeSpan, IProgress{BayDeleteProgress}, long, CancellationToken)"/>).</summary>
    public const string DeleteStepsBayVersion = "0.12.0-dev.300";

    /// <summary>
    /// The first Loadout Bay whose commit leaves the <c>.bak</c> beside a copy cut short alone (<see cref="BayWire.PathFlagCutCopy"/>): the first
    /// build joined with the rest, as a lower number may also be of a build without it.
    /// </summary>
    public const string CutCopyBayVersion = "0.12.0-dev.376";

    /// <summary>
    /// The first Loadout Bay that changes OPL's partition (<see cref="MoveOplAsync"/>), and tells how the last change stands
    /// (<see cref="BayConsoleInfo.OplMove"/>) wherever it can use the hard disk: the first build joined with the rest, as numbers
    /// from dev.339 on are also those of builds without it.
    /// </summary>
    public const string OplMoveBayVersion = "0.12.0-dev.353";

    /// <summary>
    /// The first Loadout Bay that tells by itself that OPL's own setting is lost or can't be read (<see cref="BayConsoleInfo.OplSetting"/>):
    /// where it tells neither, the setting was read, also while the record of the last change can't be (<see cref="OplMoveNow.Unread"/>).
    /// </summary>
    public const string OplSettingBayVersion = OplMoveBayVersion;

    internal static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);

    // A memory card's format answers only once the card's driver has written the card's file system anew, more of it on a
    // bigger card, so it may take longer than any other reply.
    private static readonly TimeSpan CardFormatTimeout = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How long PLACE_SPACE's reply may take: the USB stick's driver counts the free clusters of a FAT32 stick that keeps no
    /// count of its own the first time it is asked, its whole FAT read at the PS2's 0.4 MB/s, about 20 seconds for a 16 GB
    /// stick and 80 for a 256 GB one of 32 KB clusters, and keeps the count, so every later ask is answered at once, from
    /// any connection, until the stick is swapped or taken out. A count that takes longer stops soon after Loadout stops
    /// waiting, and the next ask goes on from there.
    /// </summary>
    public static readonly TimeSpan PlaceSpaceTimeout = TimeSpan.FromMinutes(2);

    /// <summary>
    /// How long PART_MAKE's and PART_REMOVE's replies may take: Loadout Bay finds the setup again, reads the disk's partition
    /// list, and a big partition's file system is written before it answers.
    /// </summary>
    public static readonly TimeSpan PartitionChangeTimeout = TimeSpan.FromMinutes(2);

    /// <summary>
    /// How long PART_REPAIR's reply may take: a repair reads up to 14 headers for each entry of the disk's list, none of them
    /// from memory: Loadout Bay's look, the driver's own before and after it writes, the list as every command reads it, and the
    /// free room its screen shows. By an estimated 12 ms a read that is 6 minutes for 2,000 entries, and this is enough for 5,000.
    /// </summary>
    public static readonly TimeSpan PartitionRepairTimeout = TimeSpan.FromMinutes(15);

    // How long a connection that was taken waits for its greeting's answer. Tests make it shorter, each for the connections it makes itself.
    internal static AsyncLocal<TimeSpan?> GreetingWait { get; } = new();

    // A connection that is reset ends in a few milliseconds. What is said of it comes this long after it was asked for, so that a page's "Reading…" is seen:
    // the same words over the same words would look as if the press did nothing.
    private static readonly TimeSpan EndedShows = TimeSpan.FromMilliseconds(500);

    // How often a running check is asked how far it is. Tests make it shorter.
    internal static TimeSpan CheckPollInterval { get; set; } = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan StatusInterval = TimeSpan.FromSeconds(1);

    private const int SendBufferBytes = 1024 * 1024;

    private readonly TcpClient _client;

    private readonly NetworkStream _stream;

    // True while Loadout Bay changes OPL's partition, as its greeting, its last OPL_STATUS or a job begun here says; and the step it was at.
    private bool _changesOpl;
    private OplMoveStep _oplStep;

    // One exchange at a time: a command's, or the HELLO that keeps the connection.
    private readonly SemaphoreSlim _one = new(1, 1);

    // True for good once an exchange didn't end whole.
    private bool _outOfStep;

    // Comes due once nothing went over the connection for a while (GreetAsync): begun by the end of each exchange, and stopped by the next. Not
    // between the steps of a folder's delete or count, whose place in the folder any other command would end, and between which this PC does nothing.
    private readonly Lock _silenceGate = new();
    private ITimer? _silence;
    private TimeProvider _clock = TimeProvider.System;
    private bool _inSteps;
    private bool _closed;

    // The HELLO that found the connection lost.
    private readonly TaskCompletionSource<LoadoutBayException> _lost = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // CONSOLE_INFO as this connection last read it, and by it why OPL's partition can't be written (null once that was looked at: it can).
    private BayConsoleInfo? _info;
    private bool _oplLooked;
    private string? _oplWaits;

    // What the connection holds until it closes: Loadout Bay's turn of the call that opened it (BayTurn.ConnectInTurnAsync).
    private IDisposable? _held;

    private LoadoutBayClient(TcpClient client, BayHello hello)
    {
        _client = client;
        _stream = client.GetStream();
        Hello = hello;
        _changesOpl = hello.ChangesOpl;
        ListenForSilence();
    }

    /// <summary>
    /// Something the connection holds while it is open, disposed right after it closes (<see cref="Dispose"/>): Loadout Bay's
    /// turn of the call that opened it (<see cref="BayTurn.ConnectInTurnAsync"/>).
    /// </summary>
    public void HoldUntilClosed(IDisposable held)
    {
        ArgumentNullException.ThrowIfNull(held);
        _held = held;
    }

    public BayHello Hello { get; }

    /// <summary>Which connection this is, of all that any Loadout made: it is never opened again.</summary>
    internal Guid Id { get; } = Guid.NewGuid();

    // How long this connection waits for PLACE_SPACE's reply (PlaceSpaceTimeout); tests make it shorter.
    internal TimeSpan PlaceSpaceWait { get; set; } = PlaceSpaceTimeout;

    // The same for PART_REPAIR's (PartitionRepairTimeout).
    internal TimeSpan PartitionRepairWait { get; set; } = PartitionRepairTimeout;

    // What the waits for replies go by; tests set one that moves as they say.
    internal TimeProvider Clock
    {
        get => _clock;
        set
        {
            lock (_silenceGate)
            {
                _silence?.Dispose();
                (_silence, _clock) = (null, value);
            }

            ListenForSilence();
        }
    }

    // False while a command or a HELLO is under way, which tests wait for.
    internal bool IsIdle => _one.CurrentCount == 1;

    // The connection's socket, whose keep-alive tests look at.
    internal Socket Socket => _client.Client;

    /// <summary>
    /// For testing the check on a real Loadout Bay: the checksum of this MiB goes out wrong, so the
    /// check must refuse the copy. Never set by the app.
    /// </summary>
    internal int? SpoilChecksumAt { get; set; }

    public static Task<LoadoutBayClient> ConnectAsync(string host, int port = BayWire.Port, CancellationToken cancellationToken = default) =>
        ConnectAsync(host, port, anyVersion: false, cancellationToken);

    /// <summary>
    /// Connects for sending a new Loadout Bay only. The greeting may name any protocol version from 5
    /// on, since ELF_BEGIN, ELF_DATA, and ELF_RUN are the same in all of them.
    /// </summary>
    public static Task<LoadoutBayClient> ConnectForUpgradeAsync(string host, int port = BayWire.Port, CancellationToken cancellationToken = default) =>
        ConnectAsync(host, port, anyVersion: true, cancellationToken);

    // One connection for each press of Connect and each job, never another by itself. A Loadout Bay at work leaves new connections waiting, also those of a
    // Connect that gave up since; with as many waiting as the PS2's network keeps, it takes the next one and resets it at once. That is no connection lost but the
    // same one that doesn't answer, and what helps is on the TV. Asked again each second, as dev.391 to dev.398 did, an install from another PC lost its connection.
    private static async Task<LoadoutBayClient> ConnectAsync(string host, int port, bool anyVersion, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        var asked = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            return await ConnectOnceAsync(host, port, anyVersion, cancellationToken).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (ex is { Unreachable: false } && (ex.TimedOut || ex.Message == ConnectionLost))
        {
            var why = ex.TimedOut ? ex.Message.TrimEnd('.') : "the PS2 ended the connection before Loadout Bay answered";
            if (EndedShows - asked.Elapsed is { Ticks: > 0 } left)
            {
                await Task.Delay(left, cancellationToken).ConfigureAwait(false);
            }

            throw new LoadoutBayException(BaySearch.OnButSilent, inner: ex)
            {
                TimedOut = true, NoAnswer = true, OnButSilent = true, Technical = string.Create(CultureInfo.InvariantCulture, $"{host}, port {port}: {why}"),
            };
        }
    }

    /// <summary>For a wait that asks again by itself, at its own pace: what fails says only what it was, and nothing of the TV.</summary>
    internal static Task<LoadoutBayClient> ConnectOnceAsync(string host, int port, CancellationToken cancellationToken) =>
        ConnectOnceAsync(host, port, anyVersion: false, cancellationToken);

    private static async Task<LoadoutBayClient> ConnectOnceAsync(string host, int port, bool anyVersion, CancellationToken cancellationToken)
    {
        var client = new TcpClient { NoDelay = true };
        try
        {
            using (var connect = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                connect.CancelAfter(ConnectTimeout);
                try
                {
                    await client.ConnectAsync(host, port, connect.Token).ConfigureAwait(false);
                    KeepAlive(client.Client);
                }
                catch (Exception ex) when (Stopped(ex, cancellationToken))
                {
                    throw new OperationCanceledException(ex.Message, ex, cancellationToken);
                }
                catch (Exception ex) when (Stopped(ex, connect.Token))
                {
                    throw Unreachable(host, port, "it did not answer within 5 seconds");
                }
                catch (SocketException ex)
                {
                    throw Unreachable(host, port, ex.Message, ex);
                }
            }

            var request = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(request, BayWire.ProtocolVersion);
            NetworkStream stream;
            try
            {
                stream = client.GetStream();
            }
            catch (InvalidOperationException ex)
            {
                // Reset so soon that an option of the connection, above, found it gone.
                throw new LoadoutBayException(ConnectionLost, inner: ex) { NoAnswer = true };
            }

            var (status, payload) = await ExchangeAsync(stream, BayWire.CommandHello, request, cancellationToken, GreetingWait.Value).ConfigureAwait(false);
            NoAnswerAt.Answered(host);
            if (anyVersion && status == BayWire.StatusProtocolMismatch && payload.Length >= BayWire.HelloBaseBytes)
            {
                return new LoadoutBayClient(client, BayWire.ReadHello(payload));
            }

            if (status == BayWire.StatusProtocolMismatch && payload.Length >= BayWire.HelloBaseBytes)
            {
                var theirs = BayWire.ReadHello(payload);
                throw new LoadoutBayException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Loadout Bay {theirs.Version} speaks protocol {theirs.ProtocolVersion}, and this Loadout speaks protocol {BayWire.ProtocolVersion}. Use Loadout and Loadout Bay from the same release."),
                    status)
                {
                    Theirs = theirs,
                };
            }

            ThrowIfFailed(status);
            var hello = BayWire.ReadHello(payload);
            if (hello.ProtocolVersion != BayWire.ProtocolVersion)
            {
                throw new LoadoutBayException("Loadout Bay accepted the greeting but named another protocol version.");
            }

            return new LoadoutBayClient(client, hello);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    // A PS2 that is switched off says nothing, and a Loadout that only waits for its answer sends nothing that could fail: the
    // probes of TCP's keep-alive tell, so that no wait of minutes goes on for a PS2 that isn't there (BayWaits).
    private static void KeepAlive(Socket socket)
    {
        try
        {
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, (int)BayWaits.FirstProbe.TotalSeconds);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, (int)BayWaits.ProbeInterval.TotalSeconds);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, BayWaits.Probes);
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        }
        catch (SocketException)
        {
            // A Windows 10 before 1709 doesn't know them all: its waits end by their time alone.
        }
    }

    public async Task<BayFreeSpace> GetFreeSpaceAsync(CancellationToken cancellationToken = default)
    {
        var (status, payload) = await ExchangeAsync(BayWire.CommandFreeSpace, [], cancellationToken).ConfigureAwait(false);
        ThrowIfFailed(status);
        return BayWire.ReadFreeSpace(payload);
    }

    /// <summary>
    /// Every game partition on the PS2, in the disk's partition order, read a page at a time.
    /// The list is refused if the number of games changes while it is read.
    /// </summary>
    public async Task<IReadOnlyList<BayGame>> ListGamesAsync(CancellationToken cancellationToken = default)
    {
        var games = new List<BayGame>();
        var request = new byte[4];
        int? total = null;
        while (total is null || games.Count < total)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(request, (uint)games.Count);
            var (status, payload) = await ExchangeAsync(BayWire.CommandListGames, request, cancellationToken).ConfigureAwait(false);
            if (ListUnread(status))
            {
                throw new LoadoutBayException("Loadout Bay couldn't read the whole list of games on the PS2's hard disk. " + BayWire.DescribeStatus(status), status);
            }

            ThrowIfFailed(status);
            var page = ReadPage(payload);
            if ((total is not null && page.Total != total) || (page.Games.Count == 0 && games.Count < page.Total))
            {
                throw new LoadoutBayException("The games on the PS2 changed while the list was read. Refresh again.");
            }

            total = page.Total;
            games.AddRange(page.Games);
        }

        return games;
    }

    /// <summary>One game partition by name.</summary>
    public async Task<BayGame> ReadGameAsync(string partitionName, CancellationToken cancellationToken = default)
    {
        var (status, payload) = await ExchangeAsync(BayWire.CommandReadEntry, NameRequest(partitionName), cancellationToken).ConfigureAwait(false);
        ThrowIfFailed(status);
        return ReadEntry(payload);
    }

    /// <summary>
    /// Removes an incomplete install. Loadout Bay reads the partition's header again and removes
    /// it only when it is a game's name with a header area of zeros; otherwise nothing changes.
    /// </summary>
    public async Task RemoveIncompleteAsync(string partitionName, CancellationToken cancellationToken = default)
    {
        var (status, _) = await ExchangeAsync(BayWire.CommandRemoveIncomplete, NameRequest(partitionName), cancellationToken).ConfigureAwait(false);
        ThrowIfListChangeFailed(
            status, "the incomplete install wasn't removed", "the incomplete install isn't removed yet. It may still go when Loadout Bay next starts.");
    }

    /// <summary>
    /// Deletes a whole game with its sub-partitions. Loadout Bay reads the partition's header again
    /// and deletes it only when it is a game's name with an HDLoader header; otherwise nothing changes.
    /// The game's artwork and settings in <c>+OPL</c> stay.
    /// </summary>
    public async Task DeleteGameAsync(string partitionName, CancellationToken cancellationToken = default)
    {
        var (status, _) = await ExchangeAsync(BayWire.CommandDeleteGame, NameRequest(partitionName), cancellationToken).ConfigureAwait(false);
        if (status == BayWire.StatusNotPermitted)
        {
            throw new LoadoutBayException("That partition is not a whole game named like one, so Loadout Bay left it alone.", status);
        }

        ThrowIfListChangeFailed(status, "the game wasn't deleted whole", "the game isn't deleted yet. It may still go when Loadout Bay next starts.");
    }

    /// <summary>
    /// Rewrites a game's title, compatibility modes, transfer mode, and disc type. Loadout Bay keeps
    /// every other byte of the header and returns the game as its disk now holds it.
    /// </summary>
    public async Task<BayGame> UpdateGameAsync(string partitionName, BayGameEdit edit, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(edit);
        _ = NameRequest(partitionName);
        if (string.IsNullOrWhiteSpace(edit.Title) || edit.Title.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException("A title needs at least one character and no NUL.", nameof(edit));
        }

        var (status, payload) = await ExchangeAsync(BayWire.CommandUpdateGame, BayWire.WriteUpdateGame(partitionName, edit), cancellationToken).ConfigureAwait(false);
        if (status == BayWire.StatusNotPermitted)
        {
            throw new LoadoutBayException("That partition is not a whole game named like one, so Loadout Bay left it alone.", status);
        }

        ThrowIfHeld(status, "This game");
        ThrowIfFailed(status);
        return ReadEntry(payload);
    }

    /// <summary>Every file in one of OPL's folders, read a page at a time. A folder OPL has not made yet is empty.</summary>
    public async Task<IReadOnlyList<BayFile>> ListFilesAsync(BayFolder folder, CancellationToken cancellationToken = default)
    {
        var files = new List<BayFile>();
        var request = new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(request, (uint)folder);
        int? total = null;
        while (total is null || files.Count < total)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(4), (uint)files.Count);
            var (status, payload) = await ExchangeAsync(BayWire.CommandFileList, request, cancellationToken).ConfigureAwait(false);
            if (ListUnread(status))
            {
                throw new LoadoutBayException(
                    "Loadout Bay couldn't read the whole list of files in OPL's " + FolderName(folder) + " folder. " + BayWire.DescribeStatus(status), status);
            }

            ThrowIfFileFailed(status, folder, null);
            (int Total, IReadOnlyList<BayFile> Files) page;
            try
            {
                page = BayWire.ReadFilePage(payload);
            }
            catch (InvalidDataException ex)
            {
                throw new LoadoutBayException(ex.Message, inner: ex);
            }

            if ((total is not null && page.Total != total) || (page.Files.Count == 0 && files.Count < page.Total))
            {
                throw new LoadoutBayException("The files on the PS2 changed while they were listed. Try again.");
            }

            total = page.Total;
            files.AddRange(page.Files);
        }

        return files;
    }

    /// <summary>A whole file from one of OPL's folders, read in chunks.</summary>
    public async Task<byte[]> ReadFileAsync(BayFolder folder, string name, CancellationToken cancellationToken = default)
    {
        using var content = new MemoryStream();
        while (true)
        {
            var request = BayWire.WriteFileRequest(folder, name, 8);
            BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.FileFieldsBytes), (uint)content.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.FileFieldsBytes + 4), BayWire.FileReadChunkBytes);
            var (status, payload) = await ExchangeAsync(BayWire.CommandFileRead, request, cancellationToken).ConfigureAwait(false);
            ThrowIfFileFailed(status, folder, name);
            content.Write(payload);
            if (payload.Length < BayWire.FileReadChunkBytes)
            {
                return content.ToArray();
            }
        }
    }

    /// <summary>
    /// Writes a whole file into one of OPL's folders. The chunks go into <c>&lt;name&gt;.part</c>, which
    /// replaces the file only once all of it is there, so a transfer cut short leaves the old file whole.
    /// <paramref name="progress"/> gets the bytes sent so far.
    /// </summary>
    public async Task WriteFileAsync(
        BayFolder folder, string name, ReadOnlyMemory<byte> content, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        if (content.IsEmpty)
        {
            throw new ArgumentException("Loadout Bay does not write empty files.", nameof(content));
        }

        for (var offset = 0; offset < content.Length;)
        {
            var chunk = content.Slice(offset, Math.Min(BayWire.FileChunkMaxBytes, content.Length - offset));
            var request = BayWire.WriteFileRequest(folder, name, 4 + chunk.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.FileFieldsBytes), (uint)offset);
            chunk.Span.CopyTo(request.AsSpan(BayWire.FileFieldsBytes + 4));
            var (status, _) = await ExchangeAsync(BayWire.CommandFileWrite, request, cancellationToken).ConfigureAwait(false);
            ThrowIfFileFailed(status, folder, name);
            offset += chunk.Length;
            progress?.Report(offset);
        }

        await CommitFileAsync(folder, name, content.Length, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Gives <c>&lt;name&gt;.part</c>, which must hold exactly <paramref name="size"/> bytes, the file's name, in place of an older
    /// file: the end of <see cref="WriteFileAsync"/>, or of a write that was cut short just before it.
    /// </summary>
    internal async Task CommitFileAsync(BayFolder folder, string name, int size, CancellationToken cancellationToken = default)
    {
        var commit = BayWire.WriteFileRequest(folder, name, 4);
        BinaryPrimitives.WriteUInt32LittleEndian(commit.AsSpan(BayWire.FileFieldsBytes), (uint)size);
        var (commitStatus, _) = await ExchangeAsync(BayWire.CommandFileCommit, commit, cancellationToken).ConfigureAwait(false);
        ThrowIfFileFailed(commitStatus, folder, name);
    }

    /// <summary>
    /// The block runs a file's PFS inode lists, its own block included. OPL refuses a VMC as
    /// fragmented when this is <see cref="BayWire.VmcMaxRuns"/> or more.
    /// </summary>
    public async Task<int> GetFileRunsAsync(BayFolder folder, string name, CancellationToken cancellationToken = default)
    {
        var (status, payload) = await ExchangeAsync(BayWire.CommandFileRuns, BayWire.WriteFileRequest(folder, name, 0), cancellationToken).ConfigureAwait(false);
        ThrowIfFileFailed(status, folder, name);
        if (payload.Length != 4)
        {
            throw new LoadoutBayException("Loadout Bay's answer about " + name + " has the wrong size.");
        }

        return (int)BinaryPrimitives.ReadUInt32LittleEndian(payload);
    }

    /// <summary>The free bytes in OPL's partition, where memory cards go. It is often far smaller than the hard disk's free space.</summary>
    public async Task<long> GetOplFreeBytesAsync(CancellationToken cancellationToken = default)
    {
        var (status, payload) = await ExchangeAsync(BayWire.CommandFileSpace, [], cancellationToken).ConfigureAwait(false);
        ThrowIfFileFailed(status, BayFolder.Vmc, null);
        if (payload.Length != 8)
        {
            throw new LoadoutBayException("Loadout Bay's answer about the space in OPL's partition has the wrong size.");
        }

        return (long)BinaryPrimitives.ReadUInt64LittleEndian(payload);
    }

    /// <summary>Sends a new Loadout Bay ELF, which waits in memory for <see cref="RunElfAsync"/> or <see cref="SaveElfAsync"/>.</summary>
    public async Task SendElfAsync(ReadOnlyMemory<byte> elf, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        if (elf.IsEmpty || elf.Length > BayWire.ElfMaxBytes)
        {
            throw new ArgumentException("A Loadout Bay ELF is 1 byte to 8 MiB.", nameof(elf));
        }

        var begin = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(begin, (uint)elf.Length);
        var (beginStatus, _) = await ExchangeAsync(BayWire.CommandElfBegin, begin, cancellationToken).ConfigureAwait(false);
        ThrowIfElfFailed(beginStatus);
        for (var offset = 0; offset < elf.Length;)
        {
            var chunk = elf.Slice(offset, Math.Min(BayWire.FileChunkMaxBytes, elf.Length - offset));
            var request = new byte[4 + chunk.Length];
            BinaryPrimitives.WriteUInt32LittleEndian(request, (uint)offset);
            chunk.Span.CopyTo(request.AsSpan(4));
            var (status, _) = await ExchangeAsync(BayWire.CommandElfData, request, cancellationToken).ConfigureAwait(false);
            ThrowIfElfFailed(status);
            offset += chunk.Length;
            progress?.Report(offset);
        }
    }

    /// <summary>
    /// Starts the ELF sent with <see cref="SendElfAsync"/> in place of the running Loadout Bay, which
    /// closes this connection. The new copy names <paramref name="tag"/> in its greeting.
    /// </summary>
    public async Task RunElfAsync(string tag, CancellationToken cancellationToken = default)
    {
        if (tag.Length is 0 or > BayWire.RunTagBytes || !tag.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
        {
            throw new ArgumentException("A run tag is 1 to 16 letters, digits, or dashes.", nameof(tag));
        }

        var request = new byte[BayWire.RunTagBytes];
        Encoding.ASCII.GetBytes(tag, request);
        var (status, _) = await ExchangeAsync(BayWire.CommandElfRun, request, cancellationToken).ConfigureAwait(false);
        ThrowIfElfFailed(status);
    }

    /// <summary>Writes the ELF sent with <see cref="SendElfAsync"/> over the file the running Loadout Bay was started from.</summary>
    public async Task SaveElfAsync(CancellationToken cancellationToken = default)
    {
        var (status, _) = await ExchangeAsync(BayWire.CommandElfSave, [], cancellationToken, BayWaits.SaveElf).ConfigureAwait(false);
        ThrowIfElfFailed(status);
    }

    /// <summary>Deletes a file from one of OPL's folders.</summary>
    public async Task DeleteFileAsync(BayFolder folder, string name, CancellationToken cancellationToken = default)
    {
        var (status, _) = await ExchangeAsync(BayWire.CommandFileDelete, BayWire.WriteFileRequest(folder, name, 0), cancellationToken).ConfigureAwait(false);
        ThrowIfFileFailed(status, folder, name);
    }

    // The PATH commands (new in 0.12.0) take a path such as hdd0:+OPL/APPS/wLaunchELF/BOOT.ELF, and since
    // 0.12.0-dev.130 a name already on the console in its wire form (BayWire.EscapeName, BayPathEntry.Wire). Loadout Bay's
    // never-brick guard judges every change: one it never allows, or one it allows only with a yes from the user that
    // the request doesn't carry, throws BayGuardException with the guard's reason. A Loadout Bay older than
    // 0.12.0 doesn't know them: LoadoutBayException.NeedsNewerBay. Only paths on the hard disk are read or
    // changed yet.

    /// <summary>
    /// How the console starts, as Loadout Bay finds it: ROMVER, OPL's partition and its free space, whether the disk
    /// is APA-Jail, the launchers' settings files, and what they start.
    /// </summary>
    public async Task<BayConsoleInfo> GetConsoleInfoAsync(CancellationToken cancellationToken = default)
    {
        var (status, payload) = await ExchangeAsync(BayWire.CommandConsoleInfo, [], cancellationToken).ConfigureAwait(false);
        ThrowIfPathFailed(status, payload, null);
        (_info, _oplLooked) = (BayConsoleInfo.Parse(Encoding.UTF8.GetString(payload)), false);
        return _info;
    }

    /// <summary>
    /// The partition OPL used as the read was made that this connection's changes go by, a page's; null where they go by none. Where OPL uses another
    /// one by now, nothing is written into either: not a file of the one it left, which OPL no longer reads, nor by its folders into the other, of which
    /// that read says nothing (<see cref="WhyOplWaitsAsync"/>).
    /// </summary>
    internal string? OplWas { get; set; }

    /// <summary>
    /// Why something can't be written into OPL's partition now, null where it can: it isn't known which partition that is, and another one than
    /// Loadout Bay goes by may be OPL's (<see cref="OplHold"/>), or it is another one than the page read (<see cref="OplWas"/>). Every write waits for it by itself (<see cref="LoadoutBayException.WaitsForOpl"/>);
    /// a job asks before its question, so that nothing is asked, downloaded or copied first. <paramref name="path"/> is what is to be written, by
    /// its path; null for one of OPL's folders (<see cref="BayFolder"/>). It costs a connection one CONSOLE_INFO at most, and PART_LIST only
    /// where the partition isn't known.
    /// </summary>
    public async Task<string?> WhyOplWaitsAsync(string? path = null, CancellationToken cancellationToken = default)
    {
        // The system's partitions (__common and its like) are never OPL's, and an older Loadout Bay tells nothing of OPL's setting, nor moved it.
        var tells = !BayVersions.IsOlder(Hello, OplSettingBayVersion);
        if (!Hello.HasHardDisk || (!tells && OplWas is null)
            || (path is not null && (!path.StartsWith("hdd0:", StringComparison.Ordinal) || path.StartsWith("hdd0:__", StringComparison.Ordinal))))
        {
            return null;
        }

        if (_info is null)
        {
            try
            {
                await GetConsoleInfoAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (LoadoutBayException ex) when (ex.Status != 0)
            {
                // What Loadout Bay answers to the write itself is told then.
                return null;
            }
        }

        var elsewhere = OplWas is { } was && was != _info!.OplPartition;
        if (path is not null && !IsIn(path, _info!.OplPartition) && !(elsewhere && IsIn(path, OplWas!)))
        {
            return null;
        }

        if (tells && !_oplLooked)
        {
            _oplWaits = OplHold.Unknown(_info!, tellsOfSetting: true) is { } why && OplHold.NamesAnother(_info!, await ListOrNullAsync(cancellationToken).ConfigureAwait(false)) ? why : null;
            _oplLooked = true;
        }

        return (tells ? _oplWaits : null) ?? (elsewhere ? FilesTexts.OplElsewhere : null);
    }

    /// <summary>The hard disk's list, for what may still be said without it: null where it can't be read, and the connection goes on.</summary>
    internal async Task<BayPartitions?> ListOrNullAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await ListPartitionsAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (ex.Status != 0)
        {
            return null;
        }
    }

    /// <summary>Throws what a write into OPL's partition would, before anything is asked or sent for it (<see cref="WhyOplWaitsAsync"/>).</summary>
    /// <exception cref="LoadoutBayException">It has to wait (<see cref="LoadoutBayException.WaitsForOpl"/>).</exception>
    public async Task ThrowIfOplWaitsAsync(string? path = null, CancellationToken cancellationToken = default)
    {
        if (await WhyOplWaitsAsync(path, cancellationToken).ConfigureAwait(false) is { } why)
        {
            throw new LoadoutBayException(why, BayWire.StatusBusy) { BusyWith = why == FilesTexts.OplElsewhere ? BayBusyWith.OplElsewhere : BayBusyWith.OplNotKnown };
        }
    }

    /// <summary>
    /// Every file and folder in a folder on the console, or in a partition's root, read a page at a time, whose name a
    /// path can carry as it is (<see cref="BayWire.IsPathName"/>).
    /// </summary>
    public Task<IReadOnlyList<BayPathEntry>> ListPathAsync(string folder, CancellationToken cancellationToken = default) =>
        ListPathAsync(folder, allNames: false, cancellationToken);

    /// <summary>
    /// Every file and folder in a folder on the console, as the other overload lists them; with
    /// <paramref name="allNames"/> also those whose names a path can't carry as they are
    /// (<see cref="BayWire.PathFlagAllNames"/>: any name of 1 to 67 bytes), each with <see cref="BayPathEntry.OddName"/>
    /// and its <see cref="BayPathEntry.Wire"/> form, which reads, renames away and deletes it. A Loadout Bay before
    /// 0.12.0-dev.130 refuses the flag (<see cref="BayWire.StatusInvalid"/>).
    /// </summary>
    public async Task<IReadOnlyList<BayPathEntry>> ListPathAsync(string folder, bool allNames, CancellationToken cancellationToken = default)
    {
        var request = BayWire.WritePathRequest(folder, confirmed: false, 4);
        BinaryPrimitives.WriteUInt32LittleEndian(request, allNames ? BayWire.PathFlagAllNames : 0);
        var entries = new List<BayPathEntry>();
        int? total = null;
        while (total is null || entries.Count < total)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.PathFieldsBytes), (uint)entries.Count);
            var (status, payload) = await ExchangeAsync(BayWire.CommandPathList, request, cancellationToken).ConfigureAwait(false);
            ThrowIfPathFailed(status, payload, folder, reading: true);
            (int Total, IReadOnlyList<BayPathEntry> Entries) page;
            try
            {
                page = BayWire.ReadPathPage(payload);
            }
            catch (InvalidDataException ex)
            {
                throw new LoadoutBayException(ex.Message, inner: ex);
            }

            if ((total is not null && page.Total != total) || (page.Entries.Count == 0 && entries.Count < page.Total))
            {
                throw new LoadoutBayException("The files in " + Named(folder) + " changed while they were listed. Try again.") { Path = folder };
            }

            total = page.Total;
            entries.AddRange(page.Entries);
        }

        return entries;
    }

    /// <summary>
    /// The class a write of <paramref name="path"/> gets, and the guard's reason, empty for Free. Any device's path
    /// is judged. Deleting or renaming may be stricter, and those commands answer for themselves.
    /// </summary>
    public async Task<(BayPathClass Class, string Reason)> ClassifyPathAsync(string path, CancellationToken cancellationToken = default)
    {
        var request = BayWire.WritePathRequest(path, confirmed: false, 0);
        var (status, payload) = await ExchangeAsync(BayWire.CommandPathClass, request, cancellationToken).ConfigureAwait(false);
        ThrowIfPathFailed(status, payload, path, reading: true);
        try
        {
            return BayWire.ReadPathClass(payload);
        }
        catch (InvalidDataException ex)
        {
            throw new LoadoutBayException(ex.Message, inner: ex);
        }
    }

    /// <summary>
    /// A whole folder on the console as PS2 Setup's Files tab shows it (PATH_BROWSE, Loadout Bay 0.12.0-dev.257 and later),
    /// read a page at a time: every entry a path can name, with the class a change to it gets and the guard's reason, the
    /// names left out, and the class a new file and a new folder made there would get. A folder whose entries change while
    /// they are listed throws <see cref="LoadoutBayException"/>, and another stick put in meanwhile
    /// <see cref="BayStickSwappedException"/>, so no two sticks' pages meet; so does one whose listing fails part-way, with the driver's
    /// error. A Loadout Bay older than <see cref="StickMarkBayVersion"/>, whose reply has a shorter header, isn't asked:
    /// <see cref="LoadoutBayException.NeedsNewerBay"/>.
    /// </summary>
    public async Task<BayBrowse> BrowseAsync(string folder, CancellationToken cancellationToken = default)
    {
        // Told by the version, as dev.257 to dev.264 answer PATH_BROWSE with a 20-byte header, which read as 32 would be
        // read 12 bytes off.
        if (BayVersions.IsOlder(Hello, StickMarkBayVersion))
        {
            throw new LoadoutBayException("This Loadout Bay is too old to show the PS2's files. Update Loadout Bay.")
            {
                NeedsNewerBay = true,
            };
        }

        var request = BayWire.WritePathRequest(folder, confirmed: false, 4);
        var entries = new List<BayBrowseEntry>();
        BayBrowsePage? first = null;
        while (first is null || entries.Count < first.Total)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.PathFieldsBytes), (uint)entries.Count);
            var (status, payload) = await ExchangeAsync(BayWire.CommandPathBrowse, request, cancellationToken).ConfigureAwait(false);
            ThrowIfNewPathFailed(status, payload, folder);
            BayBrowsePage page;
            try
            {
                page = BayWire.ReadPathBrowse(payload);
            }
            catch (InvalidDataException ex)
            {
                throw new LoadoutBayException(ex.Message, inner: ex);
            }

            if (first is not null && page.Stick != first.Stick)
            {
                throw new BayStickSwappedException(StickSwappedInRead, BayWire.StatusStale) { Path = folder };
            }

            // A page from another listing than the first: the folder changed meanwhile.
            if ((first is not null && (page.Total != first.Total || page.LeftOut != first.LeftOut))
                || (page.Entries.Count == 0 && entries.Count < page.Total) || entries.Count + page.Entries.Count > page.Total)
            {
                throw new LoadoutBayException("The files in " + Named(folder) + " changed while they were listed. Try again.") { Path = folder };
            }

            first ??= page;
            entries.AddRange(page.Entries);
        }

        return new BayBrowse(entries, first.LeftOut, first.NewFile, first.NewFolder) { Stick = first.Stick };
    }

    /// <summary>
    /// A place's free room (PLACE_SPACE, Loadout Bay 0.12.0-dev.265 and later): <paramref name="root"/> is <c>mass0:/</c>,
    /// <c>mc0:/</c>, <c>mc1:/</c> or <c>hdd0:&lt;partition&gt;</c>. The USB stick's free clusters may be counted by its driver
    /// first, so the reply may take up to <see cref="PlaceSpaceTimeout"/>. A partition that isn't prepared for files answers
    /// with its total and <see cref="BayPlaceSpace.Opens"/> false. A stick swapped while it was counted:
    /// <see cref="BayStickSwappedException"/>. An older Loadout Bay: <see cref="LoadoutBayException.NeedsNewerBay"/>.
    /// </summary>
    public async Task<BayPlaceSpace> GetPlaceSpaceAsync(string root, CancellationToken cancellationToken = default)
    {
        var request = BayWire.WritePathRequest(root, confirmed: false, 0);
        var (status, payload) = await ExchangeAsync(BayWire.CommandPlaceSpace, request, cancellationToken, PlaceSpaceWait)
            .ConfigureAwait(false);
        if (status == BayWire.StatusStale)
        {
            throw new BayStickSwappedException(
                "The USB stick in the PS2 changed while Loadout Bay counted its free room.", status) { Path = root };
        }

        ThrowIfNewPathFailed(status, payload, root);
        try
        {
            return BayWire.ReadPlaceSpace(payload);
        }
        catch (InvalidDataException ex)
        {
            throw new LoadoutBayException(ex.Message, inner: ex);
        }
    }

    /// <summary>
    /// The hard disk's partitions with what no partition holds and the sizes that fit now (PART_LIST, Loadout Bay
    /// 0.12.0-dev.274 and later). A list the disk's driver can't read to its end throws, never a shorter one. An older Loadout
    /// Bay: <see cref="LoadoutBayException.NeedsNewerBay"/>.
    /// </summary>
    public async Task<BayPartitions> ListPartitionsAsync(CancellationToken cancellationToken = default)
    {
        var (status, payload) = await ExchangeAsync(BayWire.CommandPartList, [], cancellationToken).ConfigureAwait(false);
        if (status == BayWire.StatusNoSpace)
        {
            throw new LoadoutBayException("The PS2's hard disk has more partitions than Loadout Bay can list.", status);
        }

        ThrowIfNewPathFailed(status, payload, "the list of the hard disk's partitions");
        try
        {
            return BayPartitions.Parse(Encoding.UTF8.GetString(payload));
        }
        catch (InvalidDataException ex)
        {
            throw new LoadoutBayException(ex.Message, inner: ex);
        }
    }

    /// <summary>
    /// Makes the partition <paramref name="name"/> of <paramref name="megabytes"/> MB (128 to 32768, doubled) in one piece on
    /// the hard disk, prepared for files (PART_MAKE, Loadout Bay 0.12.0-dev.276 and later). <paramref name="confirmed"/> is the
    /// user's yes, and only that. Loadout Bay refuses it on a disk shared with a PC's partitions (<see cref="BayGuardException"/>,
    /// Never), a name against the rules (<see cref="BayWire.StatusInvalid"/>), one the disk has in any case
    /// (<see cref="BayWire.StatusExists"/>), and a size with no room in one piece (<see cref="BayWire.StatusNoSpace"/>) or only
    /// past where new partitions must end (<see cref="BayWire.StatusTooLarge"/>). One that can't be prepared is removed again.
    /// An older Loadout Bay: <see cref="LoadoutBayException.NeedsNewerBay"/>.
    /// </summary>
    public async Task MakePartitionAsync(string name, int megabytes, bool confirmed, CancellationToken cancellationToken = default)
    {
        var request = BayWire.WritePartMakeRequest(name, megabytes, confirmed);
        var (status, payload) = await ExchangeAsync(BayWire.CommandPartMake, request, cancellationToken, PartitionChangeTimeout)
            .ConfigureAwait(false);
        ThrowIfPartitionFailed(status, payload, name, megabytes);
    }

    /// <summary>
    /// Removes the partition with exactly this name, its bytes one character each as <see cref="BayPartition.Name"/> gives them,
    /// and everything in it (PART_REMOVE, Loadout Bay 0.12.0-dev.276 and later). <paramref name="confirmed"/> is a yes from the user,
    /// and only that. Loadout Bay finds the setup again and refuses a partition the PS2, OPL, a launcher or Loadout Bay needs,
    /// and a game (<see cref="BayGuardException"/>, Never, with its reason). An older Loadout Bay:
    /// <see cref="LoadoutBayException.NeedsNewerBay"/>.
    /// </summary>
    public async Task RemovePartitionAsync(string latin1Name, bool confirmed, CancellationToken cancellationToken = default)
    {
        var request = BayWire.WritePartRemoveRequest(latin1Name, confirmed);
        var (status, payload) = await ExchangeAsync(BayWire.CommandPartRemove, request, cancellationToken, PartitionChangeTimeout)
            .ConfigureAwait(false);
        ThrowIfPartitionFailed(status, payload, latin1Name, null);
    }

    /// <summary>
    /// Looks at the hard disk's list of games and partitions, changing nothing (PART_REPAIR without the yes, Loadout Bay
    /// 0.12.0-dev.280 and later): whether it is whole, or can be repaired and how (<see cref="BayPartitionCheck.Kind"/>). For a
    /// disk whose list, room or games answer <see cref="BayWire.StatusIo"/>. An older Loadout Bay:
    /// <see cref="LoadoutBayException.NeedsNewerBay"/>.
    /// </summary>
    public Task<BayPartitionCheck> CheckPartitionsAsync(CancellationToken cancellationToken = default) =>
        RepairPartitionsAsync(confirmed: false, cancellationToken);

    /// <summary>
    /// Repairs a list that lost its end, or since 0.12.0-dev.283 an entry, in one change that keeps every game and partition in
    /// it and brings back those a gap hid (PART_REPAIR, Loadout Bay 0.12.0-dev.280 and later). <paramref name="confirmed"/> is
    /// a yes from the user, and only that; without it this is <see cref="CheckPartitionsAsync"/>. Loadout Bay looks at the list again
    /// first and leaves any but a <see cref="BayPartitionListState.Repairable"/> one as it is, which isn't an error:
    /// <see cref="BayPartitionCheck.Repaired"/> says whether it did. An older Loadout Bay:
    /// <see cref="LoadoutBayException.NeedsNewerBay"/>.
    /// </summary>
    public async Task<BayPartitionCheck> RepairPartitionsAsync(bool confirmed, CancellationToken cancellationToken = default)
    {
        var request = BayWire.WritePartRepairRequest(confirmed);
        var (status, payload) = await ExchangeAsync(BayWire.CommandPartRepair, request, cancellationToken, PartitionRepairWait)
            .ConfigureAwait(false);
        if (status != 0)
        {
            var message = status switch
            {
                BayWire.StatusNotImplemented => "This Loadout Bay is too old to check the PS2's hard disk. Update Loadout Bay.",
                BayWire.StatusBusy => "Loadout Bay is installing a game, so the check of the hard disk has to wait.",
                BayWire.StatusIo or BayWire.StatusChangeHeld when confirmed =>
                    FilesTexts.RepairNotFinished.Headline + ". " + FilesTexts.RepairNotFinished.Detail,
                _ => BayWire.DescribeStatus(status),
            };
            throw new LoadoutBayException(message, status)
            {
                NeedsNewerBay = status == BayWire.StatusNotImplemented,
                DiskChangeFailed = confirmed && status == BayWire.StatusIo,
            };
        }

        try
        {
            return BayPartitionCheck.Parse(Encoding.UTF8.GetString(payload));
        }
        catch (InvalidDataException ex)
        {
            throw new LoadoutBayException(ex.Message, inner: ex);
        }
    }

    /// <summary>
    /// Begins the move of OPL from the partition <paramref name="from"/>, as the question named it, to a new one of
    /// <paramref name="megabytes"/> MiB named <paramref name="to"/> (OPL_MOVE). The call is a yes from the user.
    /// <paramref name="date"/> is this PC's, kept with the partition OPL leaves; <paramref name="tag"/> is the job's id, and the tag
    /// of the Loadout Bay that starts again from the new partition. It ends in one of four ways:
    /// <list type="bullet">
    /// <item>Null: the job runs, and Loadout Bay goes on by itself. <see cref="GetOplMoveStatusAsync"/> tells how far it is and how it
    /// ends, what it finds in OPL's partition too.</item>
    /// <item>A record: nothing was begun, as an earlier change that was cut short was settled first and there is something to tell of it
    /// before another begins, which this record is (<see cref="OplMoveRecord.EndedClean"/> is false): the user is asked anew.</item>
    /// <item>A <see cref="LoadoutBayException"/> with <see cref="LoadoutBayException.OplMayRun"/>: the request went out and no answer
    /// came, or a late one. <b>The job may run</b>, and goes on by itself then: nobody may be told that nothing was changed.</item>
    /// <item>Any other exception: this change wasn't begun, and none of it is done. <see cref="BayGuardException"/> has the reason
    /// where OPL's partition isn't Loadout's to change; <see cref="BayWire.StatusStale"/>: OPL uses another one than
    /// <paramref name="from"/>; <see cref="BayWire.StatusFolderFull"/>: OPL's settings folder has no safe room;
    /// <see cref="BayWire.StatusTooLarge"/>: the disk has no place for the size (since 0.12.0-dev.349);
    /// <see cref="LoadoutBayException.NeedsNewerBay"/>: an older Loadout Bay. A cancel is among them: one that comes once the request
    /// is out waits for its answer, and then this returns as without it, so the caller stops the job.</item>
    /// </list>
    /// <para>
    /// An earlier change that was cut short is settled whatever comes after it, and that may remove its unfinished partition.
    /// <paramref name="earlier"/> gets its record as the settle left it, before this change is asked for again, so also where this
    /// then ends in an exception: it is the caller's to keep and to tell. One whose <see cref="OplMoveRecord.Now"/> is still
    /// <see cref="OplMoveNow.Stopped"/> or <see cref="OplMoveNow.Switched"/> is the record as it was before: how the settle ended wasn't
    /// read. A settle that Loadout Bay refuses ends this with that refusal: <paramref name="earlier"/> gets nothing, as the record stays for
    /// the next look. Whatever <paramref name="earlier"/> throws ends this with nothing begun.
    /// </para>
    /// <para>
    /// After <see cref="LoadoutBayException.OplMayRun"/> never ask for it again on this connection: it is out of step, so a second call says
    /// that nothing was begun, while the first one's job may run. Connect again and look (<see cref="GetOplMoveStatusAsync"/>).
    /// </para>
    /// </summary>
    public Task<OplMoveRecord?> MoveOplAsync(
        string to, int megabytes, string from, DateOnly? date, string tag, Action<OplMoveRecord> earlier, CancellationToken cancellationToken = default) =>
        BeginOplAsync(BayWire.CommandOplMove, BayWire.WriteOplMoveRequest(to, megabytes, from, date, tag), to, stays: false, earlier, cancellationToken);

    /// <summary>
    /// Switches OPL from <paramref name="from"/> to <paramref name="to"/>, a partition it left, with no copy (OPL_SWITCH). It ends in
    /// the ways of <see cref="MoveOplAsync"/>, with <paramref name="earlier"/> and <see cref="LoadoutBayException.OplMayRun"/> too. With
    /// the partition OPL uses already as both, Loadout Bay settles what a cut change left by itself, and only starts itself again from
    /// there. Refused with <see cref="BayGuardException"/> for a partition that isn't known to be whole.
    /// </summary>
    public Task<OplMoveRecord?> SwitchOplAsync(
        string to, string from, DateOnly? date, string tag, Action<OplMoveRecord> earlier, CancellationToken cancellationToken = default) =>
        BeginOplAsync(BayWire.CommandOplSwitch, BayWire.WriteOplSwitchRequest(to, from, date, tag), to, stays: to == from, earlier, cancellationToken);

    private async Task<OplMoveRecord?> BeginOplAsync(
        uint command, byte[] request, string to, bool stays, Action<OplMoveRecord> earlier, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(earlier);
        var (status, payload) = await AskToBeginOplAsync(command, request, cancellationToken).ConfigureAwait(false);
        if (status == BayWire.StatusBusy && await SettleEarlierAsync(earlier, cancellationToken).ConfigureAwait(false) is { } settled)
        {
            // The new job's record would take its place, and with it what is to be told of it.
            if (!settled.EndedClean)
            {
                return settled;
            }

            (status, payload) = await AskToBeginOplAsync(command, request, cancellationToken).ConfigureAwait(false);
            if (status == BayWire.StatusBusy)
            {
                throw new LoadoutBayException(FilesTexts.OplCutShort, status) { BusyWith = BayBusyWith.OplNotSettled };
            }
        }

        if (await UnsureOfOplAsync(status, payload, stays).ConfigureAwait(false) is { } unsure)
        {
            throw unsure;
        }

        ThrowIfOplFailed(status, payload, stays ? OplAsk.Restart : OplAsk.Begin, to);
        _changesOpl = true;
        _oplStep = OplMoveStep.List;
        return null;
    }

    // OPL_MOVE's or OPL_SWITCH's request and its answer. Once it is out a cancel waits for the answer, which tells whether the job runs:
    // a job that runs is stopped by OPL_CANCEL, on a connection that is still in step.
    private async Task<(int Status, byte[] Payload)> AskToBeginOplAsync(uint command, byte[] request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            // Loadout Bay looks at the whole setup first, as for a partition made or removed.
            return await ExchangeAsync(command, request, CancellationToken.None, PartitionChangeTimeout).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (ex.NoAnswer)
        {
            throw new LoadoutBayException(ex.Message + " The PS2 may be changing OPL's partition all the same: leave it on, and connect again.", inner: ex)
            {
                NoAnswer = true, OplMayRun = true, TimedOut = ex.TimedOut,
            };
        }
    }

    // Settles a change that was cut short, if that is what Loadout Bay is busy with: its record after that, which earlier has got, or
    // null for none.
    private async Task<OplMoveRecord?> SettleEarlierAsync(Action<OplMoveRecord> earlier, CancellationToken cancellationToken)
    {
        // An install open is another matter, and answers this so too.
        var (status, payload) = await ExchangeAsync(BayWire.CommandConsoleInfo, [], cancellationToken).ConfigureAwait(false);
        var info = status == 0 ? BayConsoleInfo.Parse(Encoding.UTF8.GetString(payload)) : null;
        if (info?.OplNeedsNewerLoadout == true)
        {
            throw new LoadoutBayException(FilesTexts.OplLoadoutTooOld, BayWire.StatusBusy) { BusyWith = BayBusyWith.OplNotKnown };
        }

        var cut = info?.OplMove;
        if (cut is not { Now: OplMoveNow.Stopped or OplMoveNow.Switched })
        {
            return null;
        }

        // What the settle did is known only by its answer and the look after it, so a cancel waits for both.
        var settled = cut;
        var done = false;
        try
        {
            await SettleOplMoveAsync(cut.Id, CancellationToken.None).ConfigureAwait(false);
            done = true;
            settled = (await GetConsoleInfoAsync(CancellationToken.None).ConfigureAwait(false)).OplMove ?? cut;
        }
        catch (LoadoutBayException ex) when (done || ex.NoAnswer)
        {
            earlier(cut);
            throw;
        }

        earlier(settled);
        return settled;
    }

    // Loadout Bay gives one reason for a setting of OPL's that can't be read, one that is lost, and one that was read and isn't sure: its
    // text isn't one that the record of a cut change knows, or names no partition for sure. CONSOLE_INFO tells them apart, and each has
    // its own way out. For a switch the record is what it goes by, which can also be the one that can't be read.
    private async Task<LoadoutBayException?> UnsureOfOplAsync(int status, byte[] payload, bool stays)
    {
        var reason = status == BayWire.StatusAccessDenied ? BayWire.NulText(payload) : string.Empty;
        var failed = stays && status == BayWire.StatusIo;
        if ((reason != OplUnknownReason && reason != OplTargetReason && !failed) || BayVersions.IsOlder(Hello, OplSettingBayVersion))
        {
            return null;
        }

        BayConsoleInfo info;
        try
        {
            info = await GetConsoleInfoAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (LoadoutBayException)
        {
            return null;
        }

        var unsure = info is { OplMove.Now: OplMoveNow.Unread, OplSetting: OplSetting.Named };
        var truth = reason == OplTargetReason ? unsure ? FilesTexts.OplLeftUnsure : null
            : unsure ? FilesTexts.OplSettingUnsure
            : failed ? null
            : info.OplSetting == OplSetting.Lost ? FilesTexts.OplChooseFirst
            : info.OplSetting == OplSetting.Unread ? OplHold.Unread(info, await ListOrNullAsync(CancellationToken.None).ConfigureAwait(false))
            : null;
        return truth is null ? null
            : failed ? new LoadoutBayException(truth, status)
            : new BayGuardException(BayPathClass.Never, truth, truth, status);
    }

    /// <summary>
    /// Asks whether OPL can be given the partition <paramref name="name"/> while its setting is lost (<see cref="OplSetting.Lost"/>;
    /// OPL_SWITCH's choice without the yes, Loadout Bay 0.12.0-dev.353 and later), changing nothing: it returns when it can. Else it
    /// throws: <see cref="BayGuardException"/> with the reason for a copy that isn't whole, <see cref="BayWire.StatusNotFound"/> for
    /// one that isn't there or holds none of OPL's files, <see cref="LoadoutBayException.ChangeHeld"/> for one that is about to go,
    /// <see cref="BayWire.StatusStale"/> when the setting isn't lost.
    /// </summary>
    public async Task CheckOplChoiceAsync(string name, CancellationToken cancellationToken = default)
    {
        var (status, payload) = await ExchangeAsync(BayWire.CommandOplSwitch, BayWire.WriteOplChoiceRequest(name, confirmed: false), cancellationToken, PartitionChangeTimeout)
            .ConfigureAwait(false);
        if (status == BayWire.StatusCancelled)
        {
            return;
        }

        ThrowIfOplFailed(status, payload, OplAsk.Choice, name);
        throw new LoadoutBayException("Loadout Bay's answer about OPL's partition can't be read.");
    }

    /// <summary>
    /// Gives OPL its lost setting again, naming <paramref name="name"/>, the partition the user chose: the call is the yes. No job
    /// begins, and no partition is removed or changed; the lost file is kept beside the new one. It returns CONSOLE_INFO as it is
    /// after it: a change of OPL's partition that was cut short is over then, and its record there, with what is in doubt
    /// (<see cref="OplMoveRecord.Doubt"/>) and what became of its new partition, is to be told. Refused as
    /// <see cref="CheckOplChoiceAsync"/>, with nothing changed. After any other failure, one without a <see cref="LoadoutBayException.Status"/>
    /// and a cancel among them, the choice may be made or not: CONSOLE_INFO tells which, and the same choice can be made again
    /// (<see cref="BayWire.StatusStale"/> once it is).
    /// </summary>
    public async Task<BayConsoleInfo> ChooseOplAsync(string name, CancellationToken cancellationToken = default)
    {
        var (status, payload) = await ExchangeAsync(BayWire.CommandOplSwitch, BayWire.WriteOplChoiceRequest(name, confirmed: true), cancellationToken, PartitionChangeTimeout)
            .ConfigureAwait(false);
        ThrowIfOplFailed(status, payload, OplAsk.Choice, name);
        return await GetConsoleInfoAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// How the change of OPL's partition stands, or how the last one ended (OPL_STATUS): from any connection. While the new
    /// partition may be made, it waits for the answer up to <see cref="BayWaits.OplMake"/>.
    /// </summary>
    public async Task<OplMoveStatus> GetOplMoveStatusAsync(CancellationToken cancellationToken = default)
    {
        // The step last seen may be over by now: of a job that wasn't past its make, or whose step isn't known, this may be the make.
        var making = _changesOpl && _oplStep <= OplMoveStep.Make;
        var (status, payload) = await ExchangeAsync(BayWire.CommandOplStatus, [], cancellationToken, making ? BayWaits.OplMake : null).ConfigureAwait(false);
        ThrowIfOplFailed(status, payload, OplAsk.Status);
        try
        {
            var told = BayWire.ReadOplStatus(payload);
            (_changesOpl, _oplStep) = (told.Running, told.Step);
            return told;
        }
        catch (InvalidDataException ex)
        {
            throw new LoadoutBayException(ex.Message, inner: ex);
        }
    }

    /// <summary>
    /// Asks Loadout Bay to stop the job <paramref name="id"/>, or whichever runs for an empty one (OPL_CANCEL): the new partition
    /// goes, and OPL stays as it was. <see cref="BayWire.StatusBusy"/> once it can't be stopped any more,
    /// <see cref="BayWire.StatusStale"/> for another job, <see cref="BayWire.StatusNotFound"/> when none runs: nothing is settled then.
    /// Without an answer (<see cref="LoadoutBayException.NoAnswer"/>, or a cancel) the job may be stopped or go on.
    /// </summary>
    public Task StopOplMoveAsync(string id, CancellationToken cancellationToken = default) => CancelOplAsync(settle: false, id, cancellationToken);

    /// <summary>
    /// Settles the job <paramref name="id"/> that something cut short (OPL_CANCEL): what it left behind is removed, or, once OPL
    /// was switched, its record brought up to date. <see cref="BayWire.StatusBusy"/> while a job runs, which this never stops,
    /// <see cref="BayWire.StatusStale"/> for another id than the record's, <see cref="BayWire.StatusNotFound"/> when there is
    /// nothing to settle: nothing is changed then. After any other failure, without an answer too
    /// (<see cref="LoadoutBayException.NoAnswer"/>, or a cancel), it may be settled, in part or whole: CONSOLE_INFO tells, and it is
    /// settled again while that says so.
    /// </summary>
    public Task SettleOplMoveAsync(string id, CancellationToken cancellationToken = default) => CancelOplAsync(settle: true, id, cancellationToken);

    private async Task CancelOplAsync(bool settle, string id, CancellationToken cancellationToken)
    {
        // A settle may remove a partition; a stop may meet the make.
        var request = BayWire.WriteOplCancelRequest(settle, id);
        var (status, payload) = await ExchangeAsync(BayWire.CommandOplCancel, request, cancellationToken, settle ? PartitionChangeTimeout : BayWaits.OplMake)
            .ConfigureAwait(false);
        var message = status switch
        {
            BayWire.StatusBusy when settle => _changesOpl ? OplJobRuns : "Loadout Bay is installing a game, so OPL's partition has to wait.",
            BayWire.StatusBusy => "Loadout Bay is switching OPL to the other partition, and that can't be stopped now.",
            BayWire.StatusStale => "Loadout Bay's last change of OPL's partition is another one than Loadout read.",
            BayWire.StatusNotFound when settle => "No change of OPL's partition is left unfinished.",
            BayWire.StatusNotFound => "Loadout Bay isn't changing OPL's partition any more.",
            BayWire.StatusFolderFull => "Loadout Bay couldn't finish this. " + BayWire.DescribeStatus(status) + " " + FolderFullWayOut,
            _ => null,
        };
        if (message is not null)
        {
            throw new LoadoutBayException(message, status)
            {
                BusyWith = status != BayWire.StatusBusy ? BayBusyWith.None : !settle || _changesOpl ? BayBusyWith.OplJob : BayBusyWith.Install,
            };
        }

        ThrowIfOplFailed(status, payload, settle ? OplAsk.Settle : OplAsk.Stop);
    }

    /// <summary>
    /// The class each of a copy's items would get under <paramref name="folder"/>, in order (PATH_CLASSES, Loadout Bay
    /// 0.12.0-dev.257 and later): a file's as a write of it with its <c>.part</c> and <c>.bak</c>, a folder's as a new
    /// folder. Each item is its path relative to the folder in the wire form (escaped names joined by '/'). As many requests
    /// as the items need. An older Loadout Bay: <see cref="LoadoutBayException.NeedsNewerBay"/>.
    /// </summary>
    public async Task<IReadOnlyList<BayVerdict>> ClassifyPathsAsync(
        string folder, IReadOnlyList<(string Relative, bool IsFolder)> items, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);
        var verdicts = new List<BayVerdict>(items.Count);
        while (verdicts.Count < items.Count)
        {
            var request = BayWire.WritePathClassesRequest(folder, items, verdicts.Count, out var sent);
            var (status, payload) = await ExchangeAsync(BayWire.CommandPathClasses, request, cancellationToken).ConfigureAwait(false);
            ThrowIfNewPathFailed(status, payload, folder);
            IReadOnlyList<BayVerdict> answered;
            try
            {
                answered = BayWire.ReadPathClasses(payload);
            }
            catch (InvalidDataException ex)
            {
                throw new LoadoutBayException(ex.Message, inner: ex);
            }

            // Loadout Bay answers the first of them, at least one; the rest are asked again.
            if (answered.Count == 0 || answered.Count > sent)
            {
                throw new LoadoutBayException("Loadout Bay's answer about a copy's classes has the wrong form.");
            }

            verdicts.AddRange(answered);
        }

        return verdicts;
    }

    /// <summary>A whole file on the console, read in chunks (<see cref="ReadPathAsync(string, IProgress{long}?, CancellationToken)"/>).</summary>
    public Task<byte[]> ReadPathAsync(string path, CancellationToken cancellationToken = default) => ReadPathAsync(path, null, cancellationToken);

    /// <summary>
    /// A whole file on the console, read in chunks of <see cref="BayWire.FileReadChunkBytes"/>; <paramref name="progress"/> gets
    /// the bytes read so far after each. A reply shorter than asked is asked again at the offset it reached, and only an empty
    /// one ends the file (since 0.12.0-dev.271): fileXio gives a read the device's driver failed partway as the bytes it had,
    /// with no error, as when a USB stick is taken out mid-read, and the next ask then gets the stick's -ENODEV, thrown, or
    /// the rest once it is back. A second short reply in a row is the driver failing at the same place again, at a bad spot
    /// on the stick, the hard disk or a card, and ends the read with <see cref="BayReadStoppedException"/> (since
    /// 0.12.0-dev.272), as a file's end is a short reply and then an empty one, never two short ones: a few requests, where
    /// asking on would read 52 bytes a request past the spot. A driver that fails where the ask again starts gives an empty
    /// reply there, ending the file with no error: a caller that must have the whole file compares it with the size its
    /// folder lists (<see cref="WholeFile"/>).
    /// </summary>
    public Task<byte[]> ReadPathAsync(string path, IProgress<long>? progress, CancellationToken cancellationToken = default) =>
        ReadPathAsync(path, null, progress, cancellationToken);

    /// <summary>
    /// The same, for a caller that has the size the file's folder lists (<paramref name="listed"/>): a shorter reply that
    /// reaches it ends the file with no request more, so a small file takes one request; one before it is asked again, and
    /// the error of a second one in a row says how far of that size the read came.
    /// </summary>
    internal async Task<byte[]> ReadPathAsync(string path, long? listed, IProgress<long>? progress, CancellationToken cancellationToken)
    {
        using var content = new MemoryStream();
        var (reached, stopped) = await ReadToAsync(path, listed, content, progress, askAtEmpty: false, cancellationToken, CancellationToken.None)
            .ConfigureAwait(false);
        return stopped ? throw ReadStopped(path, reached, listed, content.ToArray()) : content.ToArray();
    }

    /// <summary>
    /// A whole file of <paramref name="listed"/> bytes, as its folder lists it, copied into <paramref name="to"/> as it comes,
    /// so none is held: up to 4 GiB less a byte, as PATH_READ's offset has 4 bytes (<see cref="ArgumentOutOfRangeException"/>
    /// past it). A reply that comes short of what the listing says is there, an empty one too, is asked for once more from
    /// where it ended, which gives the rest or the device's error; short again, it throws <see cref="BayReadStoppedException"/>,
    /// or where nothing came an error that says the file changed or couldn't be read to its end, as one that got shorter gives
    /// the same (<see cref="BayWire.StatusIo"/>). A file longer than listed throws
    /// <see cref="BayFileChangedException"/>. So when this returns, <paramref name="to"/> got exactly that many bytes. Cancelling
    /// takes effect between chunks, so the connection stays in step. <paramref name="progress"/> gets the bytes so far, and
    /// <paramref name="wait"/> is how long each chunk is waited for, without it as any reply.
    /// </summary>
    public async Task ReadPathToAsync(string path, long listed, Stream to, IProgress<long>? progress, CancellationToken cancellationToken, TimeSpan? wait = null)
    {
        ArgumentNullException.ThrowIfNull(to);
        ArgumentOutOfRangeException.ThrowIfNegative(listed);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(listed, uint.MaxValue);
        var (reached, stopped) = await ReadToAsync(path, listed, to, progress, askAtEmpty: true, CancellationToken.None, cancellationToken, wait)
            .ConfigureAwait(false);
        if (stopped)
        {
            throw ReadStopped(path, reached, listed, []);
        }

        if (reached < listed)
        {
            throw new LoadoutBayException(Named(path) + " changed on the PS2 since Loadout listed it, or couldn't be read to its end.", BayWire.StatusIo)
            {
                Path = path,
            };
        }

        if (reached > listed)
        {
            throw new BayFileChangedException(Named(path) + " changed on the PS2 since Loadout listed it.") { Path = path };
        }
    }

    // A file's chunks into a stream until its end, by the size listed where the caller has it: how far they reach, and whether
    // a second short reply in a row stopped them. askAtEmpty asks once more at an empty reply short of that size too. The first
    // token stops a request under way, the second only what comes between two.
    private async Task<(long Reached, bool Stopped)> ReadToAsync(
        string path, long? listed, Stream to, IProgress<long>? progress, bool askAtEmpty, CancellationToken inRequest, CancellationToken between, TimeSpan? wait = null)
    {
        var request = BayWire.WritePathRequest(path, confirmed: false, 8);
        var reached = 0L;
        var shortBefore = false;
        while (true)
        {
            between.ThrowIfCancellationRequested();
            var asked = (int)Math.Min(BayWire.FileReadChunkBytes, uint.MaxValue - reached);
            BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.PathFieldsBytes), (uint)reached);
            BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.PathFieldsBytes + 4), (uint)asked);
            var (status, payload) = await ExchangeAsync(BayWire.CommandPathRead, request, inRequest, wait).ConfigureAwait(false);
            ThrowIfPathFailed(status, payload, path, reading: true);
            if (payload.Length == 0 && (!askAtEmpty || shortBefore || reached >= listed))
            {
                return (reached, false);
            }

            await to.WriteAsync(payload, between).ConfigureAwait(false);
            reached += payload.Length;
            if (askAtEmpty && reached > listed)
            {
                // Longer than listed already: the rest of it is of no use.
                return (reached, false);
            }

            if (payload.Length > 0)
            {
                progress?.Report(reached);
            }

            if (payload.Length >= asked)
            {
                shortBefore = false;
            }
            else if (reached >= listed)
            {
                return (reached, false);
            }
            else if (shortBefore)
            {
                return (reached, true);
            }
            else
            {
                shortBefore = true;
            }
        }
    }

    /// <summary>
    /// <paramref name="length"/> bytes of a file on the console from <paramref name="offset"/>, asked for in chunks of
    /// <see cref="BayWire.FileReadChunkBytes"/>; <paramref name="progress"/>, when given, gets the bytes of the range read so far
    /// after each. As <see cref="ReadPathAsync(string, IProgress{long}?, CancellationToken)"/> does, a reply shorter than asked
    /// is asked again at the offset it reached, a second one in a row is <see cref="BayReadStoppedException"/>, which names the
    /// offset in the file the read reached, and only an empty one ends the range early: at the file's end, or where the
    /// device's driver fails the read where the ask again starts. PATH_READ's offset has 4 bytes, so the range ends before
    /// 4 GiB (<see cref="ArgumentOutOfRangeException"/> otherwise).
    /// </summary>
    public Task<byte[]> ReadPathRangeAsync(string path, long offset, int length, CancellationToken cancellationToken = default) =>
        ReadPathRangeAsync(path, offset, length, null, cancellationToken);

    /// <inheritdoc cref="ReadPathRangeAsync(string, long, int, CancellationToken)"/>
    public async Task<byte[]> ReadPathRangeAsync(string path, long offset, int length, IProgress<long>? progress, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(offset + length, uint.MaxValue, nameof(length));
        var request = BayWire.WritePathRequest(path, confirmed: false, 8);
        var content = new byte[length];
        var read = 0;
        var shortBefore = false;
        while (read < length)
        {
            var asked = Math.Min(BayWire.FileReadChunkBytes, length - read);
            BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.PathFieldsBytes), (uint)(offset + read));
            BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.PathFieldsBytes + 4), (uint)asked);
            var (status, payload) = await ExchangeAsync(BayWire.CommandPathRead, request, cancellationToken).ConfigureAwait(false);
            ThrowIfPathFailed(status, payload, path, reading: true);
            if (payload.Length > asked)
            {
                throw new LoadoutBayException("Loadout Bay sent more of " + Named(path) + " than was asked for.") { Path = path };
            }

            if (payload.Length == 0)
            {
                break;
            }

            payload.CopyTo(content, read);
            read += payload.Length;
            progress?.Report(read);
            if (payload.Length == asked)
            {
                shortBefore = false;
            }
            else if (shortBefore)
            {
                throw ReadStopped(path, offset + read, null, content[..read]);
            }
            else
            {
                shortBefore = true;
            }
        }

        return read == length ? content : content[..read];
    }

    /// <summary>
    /// Writes a whole file on the console, into a folder that is there (<see cref="MakeFolderAsync"/>).
    /// <paramref name="confirmed"/> is a yes from the user to the guard's warning, and only that. The chunks go into
    /// <c>&lt;name&gt;.part</c>, which replaces the file only once all of it is there, and Loadout Bay keeps the old
    /// file as <c>&lt;name&gt;.bak</c>. <paramref name="progress"/> gets the bytes sent so far. Cancelling takes effect
    /// between chunks, so the connection stays in step, and throws <see cref="OperationCanceledException"/>.
    /// A write cut short, cancelled or failed, leaves the file itself whole. An empty file is made by the commit alone
    /// (Loadout Bay 0.12.0-dev.257 and later; an older one needs a newer one: <see cref="LoadoutBayException.NeedsNewerBay"/>).
    /// After a cancel Loadout Bay is asked to
    /// delete <c>&lt;name&gt;.part</c>, without the yes; since 0.12.0-dev.37 it deletes the <c>.part</c> its own write
    /// started without one, and one a connection leaves when it ends. An older Loadout Bay refuses that delete outside
    /// an app's folder in OPL's partition and in places it never changes, and keeps a <c>.part</c> a lost connection
    /// leaves, until the next write of the same name replaces it.
    /// </summary>
    public Task WritePathAsync(
        string path, ReadOnlyMemory<byte> content, bool confirmed, IProgress<long>? progress = null, CancellationToken cancellationToken = default) =>
        WritePathAsync(path, content, confirmed, progress, null, cancellationToken);

    /// <summary>
    /// Writes a whole file on the console, as the other overload does. <paramref name="committing"/> is called right
    /// before the last request, which makes the file the new one, is sent: from then on the file may be replaced even
    /// when the call fails, as Loadout Bay may make it although its reply never comes.
    /// </summary>
    public async Task WritePathAsync(
        string path, ReadOnlyMemory<byte> content, bool confirmed, IProgress<long>? progress, Action? committing, CancellationToken cancellationToken = default)
    {
        await SendFileAsync(path, content, confirmed ? BayWire.PathFlagConfirmed : 0, progress, committing, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Writes a new file on a memory card straight to its name (<see cref="BayWire.PathFlagNewCardFile"/>, Loadout Bay
    /// 0.12.0-dev.136 and later), into a folder that is there: no <c>.part</c> and no <c>.bak</c>, so the name may have 31
    /// bytes and the file needs its own room only. Since 0.12.0-dev.137 the name may also carry odd bytes as <c>%XX</c>
    /// (<see cref="BayWire.EscapeName"/>) within the card's rules: no <c>? * : " &lt; &gt; | \</c>, no byte below 0x20, not
    /// '.' or '..', as a save's own names may, and since 0.12.0-dev.142 end in '.' or a space, as GTA III's do. A file or
    /// folder of that name gets <see cref="BayWire.StatusExists"/>, and
    /// a place that isn't only the memory card's question (a launcher's or settings file, or one Loadout Bay never changes)
    /// <see cref="BayWire.StatusInvalid"/>. <paramref name="confirmed"/> is a yes from the user, which every change on a memory card
    /// needs. <paramref name="progress"/> gets the bytes sent so far; an empty file is made by its commit alone. Cancelling
    /// takes effect between chunks, so the connection stays in step, and throws <see cref="OperationCanceledException"/>
    /// once Loadout Bay was asked to delete what was written of the file, which it does without the yes; Loadout Bay also
    /// removes it when a chunk fails or the connection ends before the commit.
    /// </summary>
    public async Task WriteNewCardFileAsync(
        string path, ReadOnlyMemory<byte> content, bool confirmed, IProgress<long>? progress, CancellationToken cancellationToken = default)
    {
        if (!path.StartsWith("mc0:/", StringComparison.OrdinalIgnoreCase) && !path.StartsWith("mc1:/", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("A new card file goes on memory card 1 (mc0:/) or memory card 2 (mc1:/).", nameof(path));
        }

        var flags = (confirmed ? BayWire.PathFlagConfirmed : 0) | BayWire.PathFlagNewCardFile;
        await SendFileAsync(path, content, flags, progress, null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sets a file's or folder's times and permission bits on a memory card (PATH_SETINFO, Loadout Bay 0.12.0-dev.136 and
    /// later), so a save copied there keeps its own: <paramref name="created"/> and <paramref name="modified"/> (null, or a
    /// time a card can't hold, before 2000 or after 2136, leaves that one as it is), and the bits of <paramref name="mode"/>
    /// in <see cref="BayWire.CardPermissionBits"/> (read, write, execute, protected, hidden; none of them leaves the mode as it
    /// is), the others staying the card's. Judged as a write of the path, so <paramref name="confirmed"/> is a yes from the user
    /// every change on a memory card needs. Off a memory card Loadout Bay answers <see cref="BayWire.StatusNotSupported"/>.
    /// </summary>
    public async Task SetPathInfoAsync(
        string path, DateTime? created, DateTime? modified, ushort mode, bool confirmed, CancellationToken cancellationToken = default)
    {
        var request = BayWire.WritePathRequest(path, confirmed, BayWire.PathSetInfoFieldsBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.PathFieldsBytes), CardSeconds(created));
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.PathFieldsBytes + 4), CardSeconds(modified));
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.PathFieldsBytes + 8), mode & BayWire.CardPermissionBits);
        var (status, payload) = await ExchangeAsync(BayWire.CommandPathSetInfo, request, cancellationToken).ConfigureAwait(false);
        switch (status)
        {
            case BayWire.StatusNotImplemented:
                throw new LoadoutBayException("This Loadout Bay is too old to set the dates of a memory card's files. Update Loadout Bay.", status)
                {
                    NeedsNewerBay = true,
                };
            case BayWire.StatusNotSupported:
                throw new LoadoutBayException("Loadout Bay sets dates only on a memory card's files, and " + Named(path) + " isn't on one.", status) { Path = path };
            default:
                ThrowIfPathFailed(status, payload, path);
                return;
        }
    }

    /// <summary>
    /// Writes a whole file of <paramref name="length"/> bytes read in order from <paramref name="content"/>, as
    /// <see cref="WritePathAsync(string, ReadOnlyMemory{byte}, bool, IProgress{long}?, CancellationToken)"/> writes one from
    /// memory: for the speed test's files of 2 GiB and more, which no byte array holds, up to 4 GiB less a byte, as
    /// PATH_WRITE's offset and PATH_COMMIT's size have 4 bytes (<see cref="ArgumentOutOfRangeException"/> past it). A stream
    /// that ends before <paramref name="length"/> throws <see cref="EndOfStreamException"/> before that chunk is sent.
    /// </summary>
    internal Task WritePathAsync(
        string path, Stream content, long length, bool confirmed, IProgress<long>? progress, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, uint.MaxValue);
        var buffer = new byte[BayWire.FileChunkMaxBytes];
        return SendFileAsync(
            path,
            length,
            async (count, token) =>
            {
                await content.ReadExactlyAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                return buffer.AsMemory(0, count);
            },
            confirmed ? BayWire.PathFlagConfirmed : 0,
            length,
            progress,
            null,
            cancellationToken);
    }

    /// <summary>
    /// Writes a file of <paramref name="size"/> bytes read in order from <paramref name="from"/>, as
    /// <see cref="WritePathAsync(string, ReadOnlyMemory{byte}, bool, IProgress{long}?, Action?, CancellationToken)"/> writes one
    /// from memory, up to 4 GiB less a byte. <paramref name="oldSize"/> is the size of the file it replaces, 0 for none, which
    /// the wait for the commit goes by (<see cref="BayWaits.Commit"/>). When the stream ends before that size, goes on after it
    /// or can't be read, nothing is replaced, the <c>.part</c> is deleted and <see cref="BaySourceException"/> is thrown; a
    /// cancel, which also stops a read of the stream, does the same and throws <see cref="OperationCanceledException"/>. The
    /// connection stays in step for the next file, but for a delete of the <c>.part</c> whose answer never came
    /// (<see cref="BayWaits.DeleteFile"/>): the next command then says that the connection was lost. A stream that gives nothing
    /// for a while, as a file a cloud is still bringing, doesn't cost the connection (<see cref="StayWhileAsync"/>), and a cancel
    /// doesn't wait for it. <paramref name="last"/> runs between two commands once all of the file is in its <c>.part</c>, right
    /// before the commit: when it throws, nothing is replaced and the <c>.part</c> is deleted. <paramref name="overCut"/> says that what has the
    /// name on a memory card is a copy cut short, which goes, and the <c>.bak</c> stays (<see cref="BayWire.PathFlagCutCopy"/>): only for a Loadout
    /// Bay from <see cref="CutCopyBayVersion"/> on.
    /// </summary>
    public async Task WritePathFromAsync(
        string path,
        Stream from,
        long size,
        long oldSize,
        bool confirmed,
        IProgress<long>? progress,
        Action? committing,
        CancellationToken cancellationToken,
        Func<Task>? last = null,
        bool overCut = false)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentOutOfRangeException.ThrowIfNegative(size);
        ArgumentOutOfRangeException.ThrowIfNegative(oldSize);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(size, uint.MaxValue);
        var buffer = new byte[BayWire.FileChunkMaxBytes];
        var sent = 0L;

        // The stream's next count bytes, or what is wrong with it.
        async ValueTask<ReadOnlyMemory<byte>> Next(int count)
        {
            try
            {
                // On a thread of its own: Windows may hold up even the call for a file a cloud is still bringing.
                var got = await StayWhileAsync(
                    Task.Run(() => from.ReadAtLeastAsync(buffer.AsMemory(0, count), count, throwOnEndOfStream: false, cancellationToken).AsTask(), CancellationToken.None),
                    cancellationToken).ConfigureAwait(false);
                return got == count ? buffer.AsMemory(0, count) : throw new BaySourceException("The file on this PC is shorter than it was.");
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or BaySourceException or LoadoutBayException))
            {
                throw new BaySourceException(ex.Message, ex);
            }
        }

        async ValueTask End()
        {
            int more;
            try
            {
                more = await StayWhileAsync(Task.Run(() => from.ReadAsync(buffer.AsMemory(0, 1), cancellationToken).AsTask(), CancellationToken.None), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or LoadoutBayException))
            {
                throw new BaySourceException(ex.Message, ex);
            }

            if (more > 0)
            {
                throw new BaySourceException("The file on this PC is longer than it was.");
            }

            if (last is null)
            {
                return;
            }

            try
            {
                await last().ConfigureAwait(false);
            }
            catch (LoadoutBayException)
            {
                await AbandonAsync(Leftover(path, newCardFile: false, sent), sent).ConfigureAwait(false);
                throw;
            }
        }

        try
        {
            await SendFileAsync(
                path, size, (count, _) => Next(count), confirmed ? BayWire.PathFlagConfirmed : 0, oldSize, new Sent(bytes =>
                {
                    sent = bytes;
                    progress?.Report(bytes);
                }), committing, cancellationToken, End, overCut ? BayWire.PathFlagCutCopy : 0)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is BaySourceException or OperationCanceledException)
        {
            // Also after a cancel between chunks, which asked for it already: then there is none.
            await AbandonAsync(Leftover(path, newCardFile: false, sent), sent).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Throws the <see cref="LoadoutBayException"/> of a connection found lost while nobody used it.</summary>
    internal void ThrowIfLost()
    {
        if (_lost.Task.IsCompletedSuccessfully)
        {
            throw _lost.Task.Result;
        }
    }

    /// <summary>
    /// Waits for work on this PC between two commands, the connection keeping itself meanwhile. A cancel throws
    /// <see cref="OperationCanceledException"/> at once, and a connection that is lost meanwhile <see cref="LoadoutBayException"/>; the work then
    /// goes on by itself, unheard. Work that shares anything with the job goes through <see cref="Files.PcWork"/>, which waits for it.
    /// </summary>
    internal async Task<T> StayWhileAsync<T>(Task<T> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        try
        {
            await Task.WhenAny(work, _lost.Task).WaitAsync(cancellationToken).ConfigureAwait(false);
            if (!work.IsCompleted)
            {
                throw await _lost.Task.ConfigureAwait(false);
            }
        }
        catch
        {
            _ = work.ContinueWith(ended => ended.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            throw;
        }

        return await work.ConfigureAwait(false);
    }

    // A PATH_WRITE's chunks and its PATH_COMMIT, with flags: a yes from the user, and the new card file flag.
    private Task SendFileAsync(
        string path, ReadOnlyMemory<byte> content, uint flags, IProgress<long>? progress, Action? committing, CancellationToken cancellationToken)
    {
        var offset = 0;
        return SendFileAsync(
            path,
            content.Length,
            (count, _) =>
            {
                var chunk = content.Slice(offset, count);
                offset += count;
                return ValueTask.FromResult(chunk);
            },
            flags,
            content.Length,
            progress,
            committing,
            cancellationToken);
    }

    // The same, the file's next count bytes given by next in order, each chunk copied into its request before the next is
    // asked for, and end asked before the commit whether that was all of it. oldSize is the size of the file it replaces, for
    // the commit's wait; a caller that doesn't know it takes it for as big as the new one. commitFlags are the commit's alone.
    private async Task SendFileAsync(
        string path,
        long length,
        Func<int, CancellationToken, ValueTask<ReadOnlyMemory<byte>>> next,
        uint flags,
        long oldSize,
        IProgress<long>? progress,
        Action? committing,
        CancellationToken cancellationToken,
        Func<ValueTask>? end = null,
        uint commitFlags = 0)
    {
        var newCardFile = (flags & BayWire.PathFlagNewCardFile) != 0;
        var commit = PathRequest(path, flags | commitFlags, 4);
        BinaryPrimitives.WriteUInt32LittleEndian(commit.AsSpan(BayWire.PathFieldsBytes), (uint)length);
        for (long offset = 0; offset < length;)
        {
            await AbandonIfCancelledAsync(Leftover(path, newCardFile, offset), offset, cancellationToken).ConfigureAwait(false);
            var chunk = await next((int)Math.Min(BayWire.PathChunkMaxBytes(offset), length - offset), CancellationToken.None).ConfigureAwait(false);
            var request = PathRequest(path, flags, 4 + chunk.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.PathFieldsBytes), (uint)offset);
            chunk.Span.CopyTo(request.AsSpan(BayWire.PathFieldsBytes + 4));
            var (status, payload) = await ExchangeAsync(BayWire.CommandPathWrite, request, CancellationToken.None).ConfigureAwait(false);
            ThrowIfPathFailed(status, payload, path, newCardFile: newCardFile);
            offset += chunk.Length;
            progress?.Report(offset);
        }

        if (end is not null)
        {
            await end().ConfigureAwait(false);
        }

        await AbandonIfCancelledAsync(Leftover(path, newCardFile, length), length, cancellationToken).ConfigureAwait(false);
        committing?.Invoke();
        // A new card file is written straight to its name: its commit copies nothing.
        var wait = newCardFile ? BayWaits.Reply : BayWaits.Commit(path, length, oldSize);
        var (commitStatus, commitPayload) = await ExchangeAsync(BayWire.CommandPathCommit, commit, CancellationToken.None, wait).ConfigureAwait(false);
        // A Loadout Bay before 0.12.0-dev.257 answers a commit of 0 bytes, which has no .part, -ENOENT; so does a newer one
        // whose folder is gone: the version tells them apart.
        if (length == 0 && !newCardFile && commitStatus == BayWire.StatusNotFound && BayVersions.IsOlder(Hello, EmptyFileBayVersion))
        {
            throw new LoadoutBayException("This Loadout Bay is too old to make an empty file on the PS2. Update Loadout Bay.", commitStatus)
            {
                NeedsNewerBay = true,
            };
        }

        ThrowIfPathFailed(commitStatus, commitPayload, path, newCardFile: newCardFile);
    }

    // A PATH request with these flags (BayWire.WritePathRequest's checks).
    private static byte[] PathRequest(string path, uint flags, int extraBytes)
    {
        var request = BayWire.WritePathRequest(path, confirmed: false, extraBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(request, flags);
        return request;
    }

    // What a transfer cancelled after written bytes leaves on the console: its .part, or a new card file's name itself. Nothing
    // before its first chunk: a .part there then is another's, and stays.
    private static string? Leftover(string path, bool newCardFile, long written) =>
        written == 0 ? null : newCardFile ? path : path + ".part";

    // Seconds since BayWire.PathEpoch, as a memory card holds a time: 0, which leaves the time as it is, for none, or one a
    // card can't hold.
    private static uint CardSeconds(DateTime? time)
    {
        if (time is not { } value)
        {
            return 0;
        }

        var seconds = Math.Floor((value.ToUniversalTime() - BayWire.PathEpoch).TotalSeconds);
        return seconds >= 1 && seconds <= uint.MaxValue ? (uint)seconds : 0;
    }

    /// <summary>
    /// Makes a folder, whose parent must be there. A folder already there is fine. On a memory card (Loadout Bay
    /// 0.12.0-dev.137 and later) its name may carry odd bytes as <c>%XX</c> within the card's rules, at most 31 bytes, as a
    /// save's folder may, and (0.12.0-dev.142 and later) end in '.' or a space; elsewhere a new name keeps to
    /// <see cref="BayWire.IsPathName"/>.
    /// </summary>
    public async Task MakeFolderAsync(string path, bool confirmed, CancellationToken cancellationToken = default)
    {
        var request = BayWire.WritePathRequest(path, confirmed, 0);
        var (status, payload) = await ExchangeAsync(BayWire.CommandPathMkdir, request, cancellationToken).ConfigureAwait(false);
        ThrowIfPathFailed(status, payload, path);
    }

    /// <summary>
    /// Deletes a file, or a folder with everything in it, which removes an app. A file a launcher or OPL depends on
    /// is kept as <c>&lt;name&gt;.bak</c> instead (with a yes from the user), and so are those in a folder.
    /// </summary>
    public Task DeletePathAsync(string path, bool confirmed, CancellationToken cancellationToken = default) =>
        DeletePathAsync(path, confirmed, BayWaits.Reply, cancellationToken);

    /// <summary>The same, with the wait for a Loadout Bay that deletes a folder in one go: <see cref="BayWaits.Delete"/>.</summary>
    public Task DeletePathAsync(string path, bool confirmed, TimeSpan wait, CancellationToken cancellationToken = default) =>
        DeletePathAsync(path, confirmed, wait, null, cancellationToken: cancellationToken);

    /// <summary>
    /// The same, telling how far it is: Loadout Bay (0.12.0-dev.300 and later) judges the whole folder, then deletes for a few
    /// seconds at a time and is asked to go on until it is done, which this returns; <paramref name="progress"/> gets each answer,
    /// that of a delete that failed part-way too, before the exception. Each is waited for as long as one step may take
    /// (<see cref="BayWaits.DeleteStep"/> with <paramref name="biggestFile"/>, the bytes of the biggest file it may delete).
    /// Cancelling stops between two answers: nothing more is deleted, the connection stays in step, and
    /// <see cref="BayDeleteStoppedException"/> tells how many are gone. A folder that holds something it didn't as it was judged,
    /// as a USB stick changed on a PC meanwhile may, is left as it is from there (<see cref="BayWire.StatusStale"/>).
    /// <para>An older Loadout Bay deletes in one go: its answer is waited for as long as <paramref name="wait"/> says, a Cancel
    /// meanwhile gives up the connection while Loadout Bay goes on, no progress is told, and null is returned.</para>
    /// </summary>
    public async Task<BayDeleteProgress?> DeletePathAsync(
        string path, bool confirmed, TimeSpan wait, IProgress<BayDeleteProgress>? progress, long biggestFile = 1L << 32,
        CancellationToken cancellationToken = default)
    {
        var request = BayWire.WritePathRequest(path, confirmed, 0);
        var flags = BinaryPrimitives.ReadUInt32LittleEndian(request);
        var stepWait = BayWaits.DeleteStep(path, biggestFile);
        var reached = new BayDeleteProgress(0, 0, 0, 0, false);
        using var steps = new Steps(this);
        for (var goOn = 0u; ; goOn = BayWire.PathFlagGoOn)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                throw new BayDeleteStoppedException(reached, cancellationToken);
            }

            BinaryPrimitives.WriteUInt32LittleEndian(request, flags | BayWire.PathFlagSteps | goOn);
            var (status, payload) = await ExchangeAsync(BayWire.CommandPathDelete, request, CancellationToken.None, stepWait).ConfigureAwait(false);
            if (status == BayWire.StatusInvalid && goOn == 0 && payload.Length == 0 && BayVersions.IsOlder(Hello, DeleteStepsBayVersion))
            {
                break;
            }

            if (status == 0 || payload.Length == BayWire.PathDeleteReplyBytes)
            {
                try
                {
                    reached = BayWire.ReadPathDelete(payload);
                }
                catch (InvalidDataException ex)
                {
                    throw new LoadoutBayException(ex.Message, inner: ex);
                }

                progress?.Report(reached);
            }

            if (status == BayWire.StatusStale && path.StartsWith("hdd", StringComparison.OrdinalIgnoreCase))
            {
                throw new LoadoutBayException("What is plugged into the PS2 changed during the delete, so Loadout Bay stopped it.", status);
            }

            ThrowIfPathFailed(status, payload, path);
            if (reached.Done)
            {
                return reached;
            }
        }

        // A Loadout Bay from before the steps, which refuses their flags: nothing was deleted yet.
        BinaryPrimitives.WriteUInt32LittleEndian(request, flags);
        var (oldStatus, oldPayload) = await ExchangeAsync(BayWire.CommandPathDelete, request, cancellationToken, wait).ConfigureAwait(false);
        ThrowIfPathFailed(oldStatus, oldPayload, path);
        return null;
    }

    /// <summary>
    /// Counts what is under <paramref name="path"/> (a file, a folder, or a partition's or device's root) with PATH_TREE:
    /// Loadout Bay answers after about a second with what it has counted so far, which <paramref name="progress"/> gets, and
    /// is asked to go on until the count is done, which this returns. Cancelling stops between replies, so the connection
    /// stays in step, and throws <see cref="OperationCanceledException"/>. A Loadout Bay before 0.12.0-dev.132 doesn't know
    /// the command: <see cref="LoadoutBayException.NeedsNewerBay"/>.
    /// </summary>
    public async Task<BayTreeCount> CountTreeAsync(string path, IProgress<BayTreeCount>? progress, CancellationToken cancellationToken = default)
    {
        var request = BayWire.WritePathRequest(path, confirmed: false, 4);
        using var steps = new Steps(this);
        for (var goOn = 0u; ; goOn = 1)
        {
            cancellationToken.ThrowIfCancellationRequested();
            BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.PathFieldsBytes), goOn);
            var (status, payload) = await ExchangeAsync(BayWire.CommandPathTree, request, CancellationToken.None).ConfigureAwait(false);
            ThrowIfPathFailed(status, payload, path, reading: true);
            BayTreeCount count;
            try
            {
                count = BayWire.ReadPathTree(payload);
            }
            catch (InvalidDataException ex)
            {
                throw new LoadoutBayException(ex.Message, inner: ex);
            }

            progress?.Report(count);
            if (count.Done)
            {
                return count;
            }
        }
    }

    /// <summary>
    /// What is in each memory card slot: memory card 1's, then memory card 2's (<see cref="BayCardSlot"/>). A Loadout Bay
    /// before 0.12.0-dev.134 doesn't know the command: <see cref="LoadoutBayException.NeedsNewerBay"/>.
    /// </summary>
    public async Task<IReadOnlyList<BayCardSlot>> GetCardInfoAsync(CancellationToken cancellationToken = default)
    {
        var (status, payload) = await ExchangeAsync(BayWire.CommandCardInfo, [], cancellationToken).ConfigureAwait(false);
        ThrowIfCardFailed(status, payload, null);
        try
        {
            return BayWire.ReadCardInfo(payload);
        }
        catch (InvalidDataException ex)
        {
            throw new LoadoutBayException(ex.Message, inner: ex);
        }
    }

    /// <summary>
    /// Formats the memory card in slot <paramref name="slot"/> (0 for memory card 1, 1 for memory card 2), which erases
    /// everything on it. <paramref name="confirmed"/> is a yes from the user, and only that. Loadout Bay lists the card's top
    /// folder again and refuses a card the PS2 starts from (<see cref="BayGuardException"/>, Never, with its reason), and
    /// one swapped since this connection's setup was found (<see cref="BayCardSwappedException"/>).
    /// </summary>
    public async Task FormatCardAsync(int slot, bool confirmed, CancellationToken cancellationToken = default)
    {
        var request = BayWire.WriteCardFormatRequest(slot, confirmed);
        var (status, payload) = await ExchangeAsync(BayWire.CommandCardFormat, request, cancellationToken, CardFormatTimeout)
            .ConfigureAwait(false);
        ThrowIfCardFailed(status, payload, slot);
    }

    /// <summary>Renames a file or a folder within its folder; <paramref name="to"/> is the whole new path.</summary>
    public Task RenamePathAsync(string from, string to, bool confirmed, CancellationToken cancellationToken = default) =>
        RenamePathAsync(from, to, confirmed, BayWaits.Reply, cancellationToken);

    /// <summary>The same, waiting so long for the answer: <see cref="BayWaits.Rename"/> for a file on a memory card, which is copied.</summary>
    public async Task RenamePathAsync(string from, string to, bool confirmed, TimeSpan wait, CancellationToken cancellationToken = default)
    {
        var request = BayWire.WritePathRequest(from, confirmed, BayWire.PathFieldBytes);
        if (!BayWire.IsPath(to))
        {
            throw new ArgumentException("The new path breaks the rules every path keeps.", nameof(to));
        }

        Encoding.ASCII.GetBytes(to).CopyTo(request, BayWire.PathFieldsBytes);
        var (status, payload) = await ExchangeAsync(BayWire.CommandPathRename, request, cancellationToken, wait).ConfigureAwait(false);
        ThrowIfPathFailed(status, payload, from, to);
    }

    // A transfer cancelled between chunks: Loadout Bay is asked, as a best effort, to delete what it left (its .part, or
    // a new card file), which would only take room. The yes the user gave was for writing the file, so the delete goes
    // without it: Loadout Bay takes the .part of its own write without one (since 0.12.0-dev.37), and the new card file
    // its write is writing; an older one may refuse it (outside an app's folder in OPL's partition, or where it never
    // changes anything) and keep the .part, as it does when the connection is lost meanwhile. The cancel is what the
    // caller hears either way.
    private async Task AbandonIfCancelledAsync(string? leftover, long written, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            await AbandonAsync(leftover, written).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    // Asks Loadout Bay to delete what a transfer that won't go on left, of written bytes; none, or one that is gone, is fine.
    private async Task AbandonAsync(string? leftover, long written)
    {
        if (!BayWire.IsPath(leftover))
        {
            return;
        }

        try
        {
            var request = BayWire.WritePathRequest(leftover!, confirmed: false, 0);
            await ExchangeAsync(BayWire.CommandPathDelete, request, CancellationToken.None, BayWaits.DeleteFile(leftover!, written)).ConfigureAwait(false);
        }
        catch (LoadoutBayException)
        {
            // The connection was lost or the reply didn't come: the .part stays for the next write of that name, and the
            // next command on this connection says that it was lost.
        }
    }

    /// <summary>
    /// Reads 512-byte sectors of part <paramref name="part"/> (0 is the main partition) of a game
    /// partition, from <paramref name="sector"/> on, the way the install check reads a game back.
    /// For finding out what the PS2's disk holds; nothing is written.
    /// </summary>
    public async Task<byte[]> ReadSectorsAsync(string partitionName, uint part, uint sector, int count, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(partitionName);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, BayWire.ReadSectorsMax);
        var request = new byte[BayWire.EntryNameBytes + 12];
        var name = Encoding.UTF8.GetBytes(partitionName);
        if (name.Length > BayWire.PartitionNameMaxBytes)
        {
            throw new ArgumentException("A partition name has at most 32 bytes.", nameof(partitionName));
        }

        name.CopyTo(request, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.EntryNameBytes), part);
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.EntryNameBytes + 4), sector);
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.EntryNameBytes + 8), (uint)count);
        var (status, payload) = await ExchangeAsync(BayWire.CommandReadSectors, request, cancellationToken).ConfigureAwait(false);
        ThrowIfFailed(status);
        return payload;
    }

    /// <summary>
    /// The CRC-32C of <paramref name="count"/> 512-byte sectors of a game partition's part, which
    /// Loadout Bay reads back <paramref name="chunk"/> sectors at a time, the way the install check does.
    /// </summary>
    public async Task<uint> ChecksumSectorsAsync(string partitionName, uint part, uint sector, uint count, uint chunk, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(partitionName);
        var request = new byte[BayWire.EntryNameBytes + 16];
        var name = Encoding.UTF8.GetBytes(partitionName);
        if (name.Length > BayWire.PartitionNameMaxBytes)
        {
            throw new ArgumentException("A partition name has at most 32 bytes.", nameof(partitionName));
        }

        name.CopyTo(request, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.EntryNameBytes), part);
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.EntryNameBytes + 4), sector);
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.EntryNameBytes + 8), count);
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.EntryNameBytes + 12), chunk);
        var (status, payload) = await ExchangeAsync(BayWire.CommandChecksumSectors, request, cancellationToken).ConfigureAwait(false);
        ThrowIfFailed(status);
        if (payload.Length != 4)
        {
            throw new LoadoutBayException("Loadout Bay's checksum reply has the wrong size.");
        }

        return BinaryPrimitives.ReadUInt32LittleEndian(payload);
    }

    /// <summary>
    /// Installs one game. INSTALL_BEGIN creates its partitions, the sectors go to the data port,
    /// and INSTALL_STATUS reports how much is on the PS2's disk while they do. INSTALL_END follows
    /// in every case, and Loadout Bay writes the game's header only when every sector is on its
    /// disk. A copy that stops early, fails, or is cancelled is removed, and the exception says
    /// whether that worked: cancelling throws <see cref="BayInstallCancelledException"/>.
    /// With <see cref="BayInstallRequest.CheckCopy"/>, a CRC-32C of each MiB follows the data, and
    /// Loadout Bay reads the game back and compares them before it writes the header.
    /// <paramref name="sectors"/> must hold the game's 2048-byte sectors from the first.
    /// From 0.11.0, Loadout Bay checks after INSTALL_FINISH's reply and reports how far it is, and
    /// <paramref name="skipCheck"/> then keeps the game without the rest of its check
    /// (<see cref="BayInstallStart.CheckSkipped"/>); an older one checks before INSTALL_END's reply.
    /// </summary>
    public async Task<BayInstallStart> InstallAsync(
        BayInstallRequest game,
        Stream sectors,
        IProgress<BayInstallStatus>? progress = null,
        int dataPort = BayWire.DataPort,
        CancellationToken cancellationToken = default,
        CancellationToken skipCheck = default)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(sectors);
        cancellationToken.ThrowIfCancellationRequested();

        // Its answer is waited for whatever is asked meanwhile: a cancel then ends the install below, with INSTALL_END, on a
        // connection that is still in step.
        var (status, payload) = await ExchangeAsync(BayWire.CommandInstallBegin, BayWire.WriteInstallBegin(game), CancellationToken.None).ConfigureAwait(false);
        ThrowIfListChangeFailed(
            status, "nothing was installed", "the game isn't installed. An entry for it may still appear when Loadout Bay next starts: delete it then.");
        BayInstallStart start;
        try
        {
            start = BayWire.ReadInstallBegin(payload);
        }
        catch (InvalidDataException ex)
        {
            throw new LoadoutBayException(ex.Message, inner: ex);
        }

        var cancelled = false;
        var imageEnded = false;
        var checksums = game.CheckCopy ? new List<uint>() : null;
        Exception? dataFailure = null;
        Exception? readFailure = null;
        try
        {
            using var data = new TcpClient();
            using (var connect = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                connect.CancelAfter(ConnectTimeout);
                await data.ConnectAsync(((IPEndPoint)_client.Client.RemoteEndPoint!).Address, dataPort, connect.Token).ConfigureAwait(false);
            }

            using var polling = new CancellationTokenSource();

            // Ends with the user's cancel, and once a progress request fails: a Loadout Bay that hangs while the PS2's network still
            // runs takes no more data and never closes the data connection, so sending would wait for good.
            using var sending = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var poll = PollInstallAsync(progress, sending, polling.Token);
            try
            {
                imageEnded = !await SendSectorsAsync(data.GetStream(), sectors, game.TotalBytes, checksums, sending.Token).ConfigureAwait(false);
                if (!imageEnded && checksums is not null)
                {
                    var table = new byte[checksums.Count * 4];
                    for (var i = 0; i < checksums.Count; i++)
                    {
                        BinaryPrimitives.WriteUInt32LittleEndian(table.AsSpan(i * 4), i == SpoilChecksumAt ? ~checksums[i] : checksums[i]);
                    }

                    await data.GetStream().WriteAsync(table, sending.Token).ConfigureAwait(false);
                }
            }
            finally
            {
                await polling.CancelAsync().ConfigureAwait(false);
                await poll.ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested || ex is Discs.DiscCopyFeedBrokenException)
        {
            cancelled = true;
        }
        catch (ImageReadException ex)
        {
            readFailure = ex.Failure;
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException)
        {
            dataFailure = ex;
        }

        // Not cancellable: the install must be closed either way, and a reply cut short would
        // leave the control connection out of step. A check reads the whole game back first, so
        // its reply may take minutes: Loadout Bay is allowed one MiB a second, plus the usual wait.
        var checking = checksums is not null && !cancelled && !imageEnded && dataFailure is null && readFailure is null;
        if (checking)
        {
            progress?.Report(new BayInstallStatus((ulong)game.TotalBytes, (ulong)game.TotalBytes, (ulong)game.TotalBytes, Checking: true));

            // From 0.11.0, Loadout Bay checks between requests, so the check can be followed, skipped or cancelled.
            var (finishStatus, finishPayload) = await ExchangeAsync(BayWire.CommandInstallFinish, [], CancellationToken.None).ConfigureAwait(false);
            if (finishStatus != BayWire.StatusNotImplemented)
            {
                return await FollowCheckAsync(game, start, finishStatus, finishPayload, progress, skipCheck, cancellationToken).ConfigureAwait(false);
            }
        }

        var endWait = checking ? BayWaits.Reply + TimeSpan.FromSeconds(game.TotalBytes / (double)BayWire.CheckBlockBytes) : BayWaits.Reply;
        var (endStatus, endPayload) = await ExchangeAsync(BayWire.CommandInstallEnd, [], CancellationToken.None, endWait).ConfigureAwait(false);

        // Loadout Bay removes an install that fails, and says whether that worked.
        var removed = endStatus != 0 && endPayload.Length == BayWire.InstallEndFailureBytes
            && BinaryPrimitives.ReadUInt32LittleEndian(endPayload.AsSpan(4)) != 0;
        var leftover = removed ? " Its partial copy was removed from the PS2."
            : " Its partial copy could not be removed from the PS2. The next install of this game replaces it.";
        // Cancelled after the last byte, the game is whole and installed.
        if ((cancelled || cancellationToken.IsCancellationRequested) && endStatus != 0)
        {
            throw new BayInstallCancelledException(removed, cancellationToken);
        }

        if (readFailure is not null)
        {
            throw new LoadoutBayException("Its image could not be read, so the game was not installed. " + readFailure.Message + leftover, endStatus, readFailure) { PartialCopyLeft = !removed };
        }

        if (imageEnded)
        {
            throw new LoadoutBayException("The image ended before the last sector it declares, so the game was not installed." + leftover, endStatus) { PartialCopyLeft = !removed };
        }

        if (endStatus == BayWire.StatusBrokenPipe && dataFailure is not null)
        {
            throw new LoadoutBayException("The data connection to Loadout Bay was lost, so the game was not installed." + leftover, endStatus, dataFailure) { PartialCopyLeft = !removed };
        }

        if (endStatus != 0)
        {
            var block = endPayload.Length == BayWire.InstallEndFailureBytes ? BinaryPrimitives.ReadUInt32LittleEndian(endPayload) : 0;
            throw EndFailure(endStatus, block, removed);
        }

        progress?.Report(new BayInstallStatus((ulong)game.TotalBytes, (ulong)game.TotalBytes, (ulong)game.TotalBytes));
        return start;
    }

    // The install failed at its end: its check found a MiB that differs, or something else went wrong.
    private static LoadoutBayException EndFailure(int status, uint badBlock, bool removed)
    {
        var leftover = removed ? " Its partial copy was removed from the PS2."
            : " Its partial copy could not be removed from the PS2. The next install of this game replaces it.";
        var message = status == BayWire.StatusCopyDiffers
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"The check found that the copy on the PS2 differs from the image at {badBlock} MiB, so the game was not installed.{leftover}")
            : BayWire.DescribeStatus(status) + leftover;
        return new LoadoutBayException(message, status) { PartialCopyLeft = !removed };
    }

    // The check INSTALL_FINISH started, followed about once a second until it ends: skipCheck keeps the game
    // without the rest of it, cancellationToken cancels the install, and Loadout Bay removes the game.
    private async Task<BayInstallStart> FollowCheckAsync(
        BayInstallRequest game,
        BayInstallStart start,
        int finishStatus,
        byte[] finishPayload,
        IProgress<BayInstallStatus>? progress,
        CancellationToken skipCheck,
        CancellationToken cancellationToken)
    {
        var total = (ulong)game.TotalBytes;
        if (finishStatus != 0)
        {
            // It failed before the check began, and answered as INSTALL_END.
            var failed = finishPayload.Length == BayWire.InstallEndFailureBytes;
            throw EndFailure(finishStatus, 0, failed && BinaryPrimitives.ReadUInt32LittleEndian(finishPayload.AsSpan(4)) != 0);
        }

        if (finishPayload.Length != 4)
        {
            throw new LoadoutBayException("Loadout Bay's answer to the end of the install has the wrong size.", BayWire.StatusProtocol);
        }

        if (BinaryPrimitives.ReadUInt32LittleEndian(finishPayload) == 0)
        {
            progress?.Report(new BayInstallStatus(total, total, total));
            return start;
        }

        BayCheckStatus check;
        while (true)
        {
            // Not cancellable either: the reply keeps the control connection in step.
            var stop = cancellationToken.IsCancellationRequested ? 0u : skipCheck.IsCancellationRequested ? 1u : (uint?)null;
            var request = new byte[4];
            if (stop is { } keep)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(request, keep);
            }

            var (status, payload) = stop is null
                ? await ExchangeAsync(BayWire.CommandCheckStatus, [], CancellationToken.None).ConfigureAwait(false)
                : await ExchangeAsync(BayWire.CommandCheckStop, request, CancellationToken.None).ConfigureAwait(false);
            ThrowIfFailed(status);
            try
            {
                check = BayWire.ReadCheckStatus(payload);
            }
            catch (InvalidDataException ex)
            {
                throw new LoadoutBayException(ex.Message, BayWire.StatusProtocol, ex);
            }

            if (check.Ended)
            {
                break;
            }

            progress?.Report(new BayInstallStatus(total, total, total, Checking: true) { CheckedBytes = check.CheckedBytes });
            using var wake = CancellationTokenSource.CreateLinkedTokenSource(skipCheck, cancellationToken);
            try
            {
                await Task.Delay(CheckPollInterval, wake.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Asked to skip or cancel: the next request says so.
            }
        }

        if (check.Result == BayWire.StatusCancelled)
        {
            throw new BayInstallCancelledException(check.Removed, cancellationToken);
        }

        if (check.Result != 0)
        {
            throw EndFailure(check.Result, check.BadBlock, check.Removed);
        }

        progress?.Report(new BayInstallStatus(total, total, total));
        return start with { CheckSkipped = check.Skipped };
    }

    public void Dispose()
    {
        lock (_silenceGate)
        {
            _closed = true;
            _silence?.Dispose();
        }

        _stream.Dispose();
        _client.Dispose();

        // Closed: what it held goes, once however often it is disposed.
        Interlocked.Exchange(ref _held, null)?.Dispose();
    }

    // Returns false when the image ran out before totalBytes. Adds a CRC-32C for each MiB sent to
    // checksums, when given.
    private static async Task<bool> SendSectorsAsync(
        NetworkStream data, Stream sectors, long totalBytes, List<uint>? checksums, CancellationToken cancellationToken)
    {
        var buffer = new byte[SendBufferBytes];
        var crc = Crc32C.Start;
        long inBlock = 0;
        for (long sent = 0; sent < totalBytes;)
        {
            int count;
            try
            {
                count = await sectors.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, totalBytes - sent)), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new ImageReadException(ex);
            }

            if (count == 0)
            {
                return false;
            }

            if (checksums is not null)
            {
                for (var at = 0; at < count;)
                {
                    var take = (int)Math.Min(count - at, BayWire.CheckBlockBytes - inBlock);
                    crc = Crc32C.Update(crc, buffer.AsSpan(at, take));
                    at += take;
                    inBlock += take;
                    if (inBlock == BayWire.CheckBlockBytes)
                    {
                        checksums.Add(Crc32C.Finish(crc));
                        crc = Crc32C.Start;
                        inBlock = 0;
                    }
                }
            }

            await data.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
            sent += count;
        }

        if (checksums is not null && inBlock > 0)
        {
            checksums.Add(Crc32C.Finish(crc));
        }

        return true;
    }

    // Asks for the install's progress once a second until stopped. A request that has started
    // runs to its reply, so the control connection stays in step. One that fails ends the sending too.
    private async Task PollInstallAsync(IProgress<BayInstallStatus>? progress, CancellationTokenSource sending, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(StatusInterval, stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            byte[] payload;
            try
            {
                (_, payload) = await ExchangeAsync(BayWire.CommandInstallStatus, [], CancellationToken.None).ConfigureAwait(false);
            }
            catch (LoadoutBayException)
            {
                await sending.CancelAsync().ConfigureAwait(false);
                throw;
            }

            if (payload.Length == BayWire.InstallStatusReplyBytes)
            {
                progress?.Report(BayWire.ReadInstallStatus(payload));
            }
        }
    }

    // The time in which nothing goes over the connection begins, or ends with a command.
    private void ListenForSilence(bool ends = false)
    {
        lock (_silenceGate)
        {
            if (!_closed)
            {
                _silence ??= _clock.CreateTimer(_ => _ = GreetAsync(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                _silence.Change(ends || _inSteps || _outOfStep ? Timeout.InfiniteTimeSpan : BayWaits.Silence, Timeout.InfiniteTimeSpan);
            }
        }
    }

    // While it stands, no HELLO comes between two commands.
    private readonly struct Steps : IDisposable
    {
        private readonly LoadoutBayClient _bay;

        public Steps(LoadoutBayClient bay)
        {
            _bay = bay;
            bay._inSteps = true;
        }

        public void Dispose()
        {
            _bay._inSteps = false;
            _bay.ListenForSilence();
        }
    }

    // Nothing went over the connection for a while, and Loadout Bay closes one after 30 s of that. A command that began at this moment is heard as well.
    private async Task GreetAsync()
    {
        if (!await _one.WaitAsync(0).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            if (!_outOfStep && !_inSteps && !_closed)
            {
                var hello = new byte[4];
                BinaryPrimitives.WriteUInt32LittleEndian(hello, BayWire.ProtocolVersion);
                await InStepAsync(BayWire.CommandHello, hello, null, CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (LoadoutBayException ex)
        {
            // Whoever waits for this PC's work hears it now (StayWhileAsync), and the next command that the connection is lost.
            _lost.TrySetResult(ex);
        }
        catch (ObjectDisposedException)
        {
            // Closed at this moment.
        }
        finally
        {
            LetGo();
        }
    }

    // The silence begins once the connection is free: one that came due before that would find it in use, and no other would follow.
    private void LetGo()
    {
        _one.Release();
        ListenForSilence();
    }

    // One exchange, by whoever has the connection to itself.
    private async Task<(int Status, byte[] Payload)> InStepAsync(uint command, byte[] request, TimeSpan? wait, CancellationToken cancellationToken)
    {
        ListenForSilence(ends: true);
        try
        {
            return await ExchangeAsync(_stream, command, request, cancellationToken, wait, Clock).ConfigureAwait(false);
        }
        catch
        {
            _outOfStep = true;
            throw;
        }
    }

    // A command on this connection, its reply waited for by its clock. One that doesn't get its whole reply is the last: the
    // reply may still come, and the next command would take it for its own.
    internal async Task<(int Status, byte[] Payload)> ExchangeAsync(uint command, byte[] request, CancellationToken cancellationToken, TimeSpan? wait = null)
    {
        if (_outOfStep)
        {
            throw new LoadoutBayException(ConnectionLost);
        }

        // Cancelled before anything was sent, it is in step.
        cancellationToken.ThrowIfCancellationRequested();
        if (command is BayWire.CommandFileWrite or BayWire.CommandFileCommit or BayWire.CommandFileDelete)
        {
            await ThrowIfOplWaitsAsync(null, cancellationToken).ConfigureAwait(false);
        }
        else if (WritesPath(command))
        {
            await ThrowIfOplWaitsAsync(PathOf(request), cancellationToken).ConfigureAwait(false);
        }
        else if (command is BayWire.CommandOplMove or BayWire.CommandOplSwitch or BayWire.CommandOplCancel)
        {
            _info = null;
        }

        (int Status, byte[] Payload) reply;
        await _one.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            reply = _outOfStep ? throw new LoadoutBayException(ConnectionLost) : await InStepAsync(command, request, wait, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            LetGo();
        }

        // OPL_CANCEL gives that status its own meaning; to any other command it says that Loadout Bay does nothing else meanwhile.
        if (reply.Status != BayWire.StatusBusy || command == BayWire.CommandOplCancel)
        {
            return reply;
        }

        return _changesOpl ? throw new LoadoutBayException(OplJobRuns, reply.Status) { BusyWith = BayBusyWith.OplJob }
            : MayWaitForOpl(command, request) && await OplHoldsAsync(command, request).ConfigureAwait(false) is { } held ? throw held
            : reply;
    }

    // Whether a change of OPL's partition that isn't settled can be what a command has to wait for: one that writes on the hard disk, or
    // makes or removes a partition. The status alone doesn't tell it from an install.
    private static bool MayWaitForOpl(uint command, byte[] request) =>
        command is BayWire.CommandPartRemove or BayWire.CommandPartMake or BayWire.CommandElfSave
        || (WritesPath(command) && PathOf(request).StartsWith("hdd0:", StringComparison.Ordinal));

    private static bool WritesPath(uint command) => command is BayWire.CommandPathWrite or BayWire.CommandPathCommit or BayWire.CommandPathMkdir
        or BayWire.CommandPathRename or BayWire.CommandPathDelete or BayWire.CommandPathSetInfo;

    // The path a PATH request is about; of a rename the old one, whose partition is the new one's too.
    private static string PathOf(byte[] request) => BayWire.NulText(request.AsSpan(4, BayWire.PathFieldBytes));

    private static bool IsIn(string path, string partition) => (path + "/").StartsWith("hdd0:" + partition + "/", StringComparison.Ordinal);

    // What of OPL's partition a refused command waits for, or null where it is an install after all, a file of two names on the USB
    // stick, or that can't be told.
    private async Task<LoadoutBayException?> OplHoldsAsync(uint command, byte[] request)
    {
        static LoadoutBayException Waits(BayBusyWith with, string message) => new(message, BayWire.StatusBusy) { BusyWith = with };

        // Of a partition as a whole there is no path.
        var removes = command == BayWire.CommandPartRemove;
        var whole = removes || command == BayWire.CommandPartMake;
        BayConsoleInfo info;
        try
        {
            var (status, payload) = await ExchangeAsync(BayWire.CommandConsoleInfo, [], CancellationToken.None).ConfigureAwait(false);
            if (status != 0)
            {
                return null;
            }

            info = BayConsoleInfo.Parse(Encoding.UTF8.GetString(payload));
        }
        catch (LoadoutBayException)
        {
            return null;
        }

        // A Loadout Bay that saves itself writes beside the file it was started from.
        var path = whole ? string.Empty : command == BayWire.CommandElfSave ? info.BayPath ?? string.Empty : PathOf(request);
        if (!whole && !path.StartsWith("hdd0:", StringComparison.Ordinal))
        {
            return null;
        }

        if (info.OplNeedsNewerLoadout)
        {
            return Waits(BayBusyWith.OplNotKnown, FilesTexts.OplLoadoutTooOld);
        }

        // Files wait in __common, where OPL's setting is, and in the new partition of a move stopped before its switch, which the settle takes
        // away with all that is in it; a new partition, under a name the change's record has.
        var common = IsIn(path, "__common");
        if (info.OplMove is { Now: OplMoveNow.Stopped or OplMoveNow.Switched } cut)
        {
            return command == BayWire.CommandPartMake && MadeName(request) == cut.To ? Waits(BayBusyWith.OplNotSettled, FilesTexts.OplNameHeld(cut.To))
                : whole || common ? Waits(BayBusyWith.OplNotSettled, FilesTexts.OplCutShort)
                : cut is { Now: OplMoveNow.Stopped, IsSwitch: false } && IsIn(path, cut.To) ? Waits(BayBusyWith.OplNotSettled, FilesTexts.OplUnfinishedCopy(cut.To))
                : null;
        }

        // Without knowing which partition OPL uses, Loadout Bay holds the same but __common.
        var unread = info.OplMove?.Now == OplMoveNow.Unread;
        return common || (info.OplSetting == OplSetting.Named && !unread) ? null
            : Waits(
                BayBusyWith.OplNotKnown,
                info.OplSetting == OplSetting.Lost ? FilesTexts.OplChooseFirst
                    : info.OplSetting == OplSetting.Named && !BayVersions.IsOlder(Hello, OplSettingBayVersion) ? FilesTexts.OplSettingUnsure
                    : (removes ? "Loadout Bay can't tell which partition OPL uses, so it removes none that OPL may need." : "Loadout Bay can't tell which partition OPL uses.")
                        + " Switch the PS2 off and on, start Loadout Bay, then connect.");
    }

    // The name PART_MAKE's request asks for.
    private static string MadeName(byte[] request) => BayWire.NulText(request.AsSpan(8));

    // Loadout Bay's reasons (ps2/src/opljob.c). Those for a setting or a record it can't be sure of also stand for more than they say.
    internal const string OplUnknownReason = "Loadout couldn't read which partition OPL uses, so it leaves OPL's partitions as they are.";

    internal const string OplTargetReason = "OPL goes back only to a partition it used before, or to one that Loadout finished copying.";

    internal const string OplStartReason = "Loadout Bay can't tell which partition it was started from, so Loadout leaves OPL's partitions as they are.";

    internal const string OplStuckReason =
        "OPL's settings folder, __common/OPL, grew too big to change OPL's partition safely. Deleting files there no longer helps.";

    internal const string ChangesOpl = "Loadout Bay is changing OPL's partition.";

    private const string OplJobRuns = ChangesOpl + " Try again when it's done.";

    private const string ConnectionLost = "The connection to Loadout Bay was lost.";

    private static async Task<(int Status, byte[] Payload)> ExchangeAsync(
        NetworkStream stream, uint command, byte[] request, CancellationToken cancellationToken, TimeSpan? wait = null, TimeProvider? clock = null)
    {
        var timeout = wait ?? BayWaits.Reply;
        using var late = new CancellationTokenSource(timeout, clock ?? TimeProvider.System);
        using var reply = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, late.Token);
        try
        {
            // Header and payload in one write, the way Loadout Bay answers.
            var message = new byte[BayWire.HeaderBytes + request.Length];
            BayWire.WriteHeader(message, command, request.Length);
            request.CopyTo(message, BayWire.HeaderBytes);
            await stream.WriteAsync(message, reply.Token).ConfigureAwait(false);

            var header = new byte[BayWire.HeaderBytes];
            await stream.ReadExactlyAsync(header, reply.Token).ConfigureAwait(false);
            var (status, length) = BayWire.ReadReplyHeader(header);
            var payload = new byte[length];
            await stream.ReadExactlyAsync(payload, reply.Token).ConfigureAwait(false);
            return (status, payload);
        }
        catch (Exception ex) when (Stopped(ex, cancellationToken))
        {
            throw new OperationCanceledException(ex.Message, ex, cancellationToken);
        }
        catch (Exception ex) when (Stopped(ex, late.Token))
        {
            throw new LoadoutBayException(string.Create(CultureInfo.InvariantCulture, $"Loadout Bay did not answer within {timeout.TotalSeconds:0} seconds.")) { TimedOut = true, NoAnswer = true };
        }
        catch (Exception ex) when (ex is IOException or SocketException or EndOfStreamException)
        {
            throw new LoadoutBayException(ConnectionLost, inner: ex) { NoAnswer = true };
        }
        catch (InvalidDataException ex)
        {
            // Not a reply's header, so nothing after it can be told: as good as lost, and never taken for an answer in a form
            // Loadout doesn't know, which an InvalidDataException inside is (Ps2CardReader.Lost).
            throw new LoadoutBayException(ex.Message, inner: new IOException(ex.Message, ex)) { NoAnswer = true };
        }
    }

    // Ended by this token: Windows may tell a read that is stopped just as it begins by an error of the socket (995) and not as a cancel, and a
    // connect may fail by itself at that moment.
    private static bool Stopped(Exception ex, CancellationToken by) =>
        by.IsCancellationRequested && ex is OperationCanceledException or IOException or SocketException;

    // A request that is only a partition name, refused here when Loadout Bay would refuse it.
    private static byte[] NameRequest(string partitionName)
    {
        ArgumentException.ThrowIfNullOrEmpty(partitionName);
        var request = Encoding.UTF8.GetBytes(partitionName);
        if (request.Length > BayWire.PartitionNameMaxBytes || partitionName.Contains(',', StringComparison.Ordinal))
        {
            throw new ArgumentException("A partition name has at most 32 bytes and no comma.", nameof(partitionName));
        }

        return request;
    }

    private static BayGame ReadEntry(byte[] payload)
    {
        try
        {
            return BayWire.ReadGame(payload);
        }
        catch (InvalidDataException ex)
        {
            throw new LoadoutBayException(ex.Message, inner: ex);
        }
    }

    private static (int Total, IReadOnlyList<BayGame> Games) ReadPage(byte[] payload)
    {
        try
        {
            return BayWire.ReadGamePage(payload);
        }
        catch (InvalidDataException ex)
        {
            throw new LoadoutBayException(ex.Message, inner: ex);
        }
    }

    // A list the disk's driver failed to read, at its start or part-way: Loadout Bay 0.12.0-dev.257 and later answer an error
    // in the middle of a list so, where an older one took it for the list's end. Any status but those the list commands
    // answer for themselves.
    private static bool ListUnread(int status) =>
        status is not (0 or BayWire.StatusNoDevice or BayWire.StatusBusy or BayWire.StatusNotFound or BayWire.StatusBadOplPartition
            or BayWire.StatusInvalid or BayWire.StatusProtocol or BayWire.StatusNotImplemented or BayWire.StatusProtocolMismatch);

    // One of OPL's folders as its path in OPL's partition reads.
    private static string FolderName(BayFolder folder) => folder == BayFolder.App ? "APPS/Loadout-Bay" : folder.ToString().ToUpperInvariant();

    // PATH_BROWSE and PATH_CLASSES give their statuses a path's meaning, as the other PATH commands do; a Loadout Bay without
    // them is older than 0.12.0-dev.257.
    private static void ThrowIfNewPathFailed(int status, byte[] payload, string folder)
    {
        if (status == BayWire.StatusNotImplemented)
        {
            throw new LoadoutBayException("This Loadout Bay is too old to show the PS2's files. Update Loadout Bay.", status)
            {
                NeedsNewerBay = true,
            };
        }

        ThrowIfPathFailed(status, payload, folder, reading: true);
    }

    // File commands give their own statuses a file's meaning.
    private static void ThrowIfFileFailed(int status, BayFolder folder, string? name)
    {
        ThrowIfHeld(status, "OPL's partition");
        var path = FolderName(folder);
        var place = name is null ? "OPL's " + path + " folder" : path + "/" + name;
        switch (status)
        {
            case 0:
                return;
            case BayWire.StatusNotFound:
                throw new LoadoutBayException(
                    name is null
                        ? "Loadout Bay didn't find OPL's partition on the PS2's hard disk. OPL makes it the first time it lists games from the hard disk."
                        : "Loadout Bay found no " + place + " on the PS2, or no OPL partition.",
                    status);
            case BayWire.StatusBadOplPartition:
                throw new LoadoutBayException(
                    "OPL's conf_hdd.cfg names a partition Loadout Bay can't use, so nothing was read or written. A name can only have letters, digits, +, _, . and -.",
                    status);
            case BayWire.StatusNotPermitted:
                throw new LoadoutBayException("Loadout Bay refused the file name " + place + ".", status);
            case BayWire.StatusBusy:
                throw new LoadoutBayException("Loadout Bay is installing a game, so " + place + " has to wait.", status);
            case BayWire.StatusBrokenPipe:
                throw new LoadoutBayException("Part of " + place + " did not arrive, so the file on the PS2 was left as it was.", status);
            case BayWire.StatusExists:
                throw new LoadoutBayException(place + " is already on the PS2, and Loadout Bay does not replace a memory card.", status);
            case BayWire.StatusNoSpace:
                throw new LoadoutBayException("OPL's partition on the PS2 has no room for " + place + ".", status);
            default:
                ThrowIfFailed(status);
                return;
        }
    }

    private static void ThrowIfElfFailed(int status)
    {
        ThrowIfHeld(status, "The partition Loadout Bay was started from");
        switch (status)
        {
            case 0:
                return;
            case BayWire.StatusProtocol or BayWire.StatusNotImplemented:
                throw new LoadoutBayException(
                    "This Loadout Bay is too old to take a new version over the network. In Settings, put the new one on a USB stick and start it from there once.",
                    status);
            case BayWire.StatusNotExecutable:
                throw new LoadoutBayException("Loadout Bay refused the file: it is not an ELF that it can start.", status);
            case BayWire.StatusNoMemory:
                throw new LoadoutBayException("Loadout Bay has no room in memory for the new version.", status);
            case BayWire.StatusNotPermitted:
                throw new LoadoutBayException(
                    "Loadout Bay saves its update only over its own file, loadout-bay.elf, on the hard disk or a USB stick, so the new version wasn't saved.",
                    status);
            case BayWire.StatusNoSpace:
                throw new LoadoutBayException(
                    "There isn't room for the new Loadout Bay beside the old one, on the USB stick or in OPL's partition it was started from.",
                    status);
            case BayWire.StatusBusy:
                // An update cut short in a rename; a Loadout Bay just started has no install open, its other meaning.
                throw new LoadoutBayException(FilesTexts.BayTwoNames, status) { BusyWith = BayBusyWith.TwoNames };
            case BayWire.StatusNotFound:
                throw new LoadoutBayException("The folder Loadout Bay was started from isn't on the PS2 any more.", status);
            case BayWire.StatusAccessDenied:
                // Since 0.12.0-dev.353.
                throw new LoadoutBayException(
                    "loadout-bay.elf.bak, the copy it keeps of the old Loadout Bay, is marked read-only on the USB stick, so the PS2 can't replace it. "
                        + "Take the mark off on a PC, then try again.",
                    status);
            case BayWire.StatusNameTooLong:
                // Since 0.12.0-dev.353; before, the PS2 stopped until it was started again.
                throw new LoadoutBayException(
                    "The path of the folder Loadout Bay was started from is too long for it to start a new version. Move it to a folder with a shorter path, then try again.",
                    status);
            case BayWire.StatusStale:
                // Saved on the USB stick (since 0.12.0-dev.265): another stick than the one it started from is in the PS2.
                throw new BayStickSwappedException(StickSwapped, status);
            default:
                ThrowIfFailed(status);
                return;
        }
    }

    /// <summary>The failure of a read or write of <paramref name="path"/> that its device's driver reported, in the device's words.</summary>
    internal static LoadoutBayException ReadFailed(string? path) => new(
        path?.StartsWith("mc", StringComparison.OrdinalIgnoreCase) == true ? "The PS2's memory card driver reported an error with memory card " + (path[2] == '1' ? "2." : "1.")
        : path?.StartsWith("mass", StringComparison.OrdinalIgnoreCase) == true ? "The PS2's USB stick gave an error. Check that it's pushed in well, then try again."
        : BayWire.DescribeStatus(BayWire.StatusIo),
        BayWire.StatusIo)
    {
        Path = path,
    };

    // What a message calls the path it is about: the file's or folder's own name, or the place's for its top folder. A text
    // that is no path, as a list's own name, is itself.
    private static string Named(string path) => Place.Named(path) ?? path;

    /// <summary>
    /// A read of <paramref name="path"/> that stopped at <paramref name="reached"/> bytes, short twice in a row, with
    /// <paramref name="part"/>, what it got: how far it read, of the size its folder lists where the reader has it
    /// (<paramref name="listed"/>), then the device's words.
    /// </summary>
    internal static BayReadStoppedException ReadStopped(string path, long reached, long? listed, byte[] part)
    {
        static string Bytes(long count) => count.ToString("N0", CultureInfo.InvariantCulture);
        var far = listed is { } size
            ? "Loadout Bay could read only " + Bytes(reached) + " of the " + Bytes(size) + " bytes of " + Named(path) + "."
            : "Loadout Bay could read " + Named(path) + " only up to byte " + Bytes(reached) + ".";
        return new BayReadStoppedException(far + " " + ReadFailed(path).Message, reached, part) { Path = path };
    }

    // PATH commands give their own statuses a path's meaning, to the path and, for a rename, the new path; newCardFile for a
    // write with BayWire.PathFlagNewCardFile, whose name has no .part to keep room for. The guard's refusals carry its reason.
    // A command that only reads (reading) tells another stick as one.
    private static void ThrowIfPathFailed(int status, byte[] payload, string? path, string? to = null, bool newCardFile = false, bool reading = false)
    {
        if (status == 0)
        {
            return;
        }

        if (status == BayWire.StatusNotImplemented)
        {
            throw new LoadoutBayException(
                "This Loadout Bay is older than 0.12.0 and can't read or change the PS2's files by path. Update Loadout Bay.", status)
            {
                NeedsNewerBay = true,
            };
        }

        if (path is null)
        {
            ThrowIfFailed(status);
        }

        if (status is BayWire.StatusAccessDenied or BayWire.StatusCancelled)
        {
            var reason = BayWire.NulText(payload);
            var never = status == BayWire.StatusAccessDenied;
            if (never && FilesTexts.MarkedReadOnly(Named(path!), reason) is { } marked)
            {
                // The stick keeps it, not a rule of Loadout Bay's.
                throw new BayGuardException(BayPathClass.Never, marked, marked, status) { Path = path };
            }

            var change = to is null ? "changes " + Named(path!) : "renames " + Named(path!) + " to " + Named(to);
            var refusal = never ? "Loadout Bay never " + change + "." : "Loadout Bay " + change + " only after a yes.";
            throw new BayGuardException(
                never ? BayPathClass.Never : BayPathClass.Confirm, reason, reason.Length > 0 ? refusal + " " + reason : refusal, status)
            {
                Path = path,
            };
        }

        ThrowIfHeld(status, path is not null && Place.Of(path) is { Place: { Kind: PlaceKind.Partition } partition } ? partition.InWords : "That partition", path);
        var card = path?.StartsWith("mc", StringComparison.OrdinalIgnoreCase) == true;
        var stick = path?.StartsWith("mass", StringComparison.OrdinalIgnoreCase) == true;
        if (status == BayWire.StatusStale && stick)
        {
            throw new BayStickSwappedException(reading ? StickSwappedInRead : StickSwapped, status) { Path = path };
        }

        if (status == BayWire.StatusStale)
        {
            throw new BayCardSwappedException(card ? Swapped(path![2] == '1' ? 1 : 0) : BayWire.DescribeStatus(status), status) { Path = path };
        }

        // Where the fault may be in a folder's name on the way, the whole way is named.
        var name = Named(path!);
        if (status == BayWire.StatusBusy && stick && !reading)
        {
            // Never an install: Loadout Bay serves one connection at a time and ends an install with its own, which changes nothing here.
            throw new LoadoutBayException(FilesTexts.StickTwoNames(name), status) { BusyWith = BayBusyWith.TwoNames, Path = path };
        }

        var whole = Place.Located(path) ?? name;
        var message = status switch
        {
            BayWire.StatusNoDevice when card => "Loadout Bay found no formatted PS2 memory card in slot " + (path![2] == '1' ? "2." : "1."),
            BayWire.StatusNoDevice when stick => "Loadout Bay found no USB stick in the PS2.",
            BayWire.StatusNoDevice => "Loadout Bay found no usable hard disk.",
            BayWire.StatusNotSupported when to is not null =>
                "Loadout Bay renames only files on a memory card, and " + name + " is a folder.",
            BayWire.StatusNotFound => "Loadout Bay found nothing at " + name + ", or its folder isn't there.",
            BayWire.StatusBadOplPartition => "Part of " + whole + " is a file where a folder should be.",
            BayWire.StatusExists => "Something named " + Named(to ?? path!) + " is already on the PS2.",
            BayWire.StatusOtherFolder => "Loadout Bay renames only within one folder, and " + (Place.Located(to) ?? Named(to!)) + " is in another.",
            BayWire.StatusIsFolder => name + " is a folder.",
            BayWire.StatusNameTooLong when card && newCardFile =>
                "A name in " + whole + " is too long for a memory card: a name there has at most 31 letters.",
            BayWire.StatusNameTooLong when card =>
                "A name in " + whole + " is too long for a memory card: a name there has at most 31 letters, and a file Loadout Bay writes at most 26.",
            BayWire.StatusNameTooLong => "A name in " + whole + " is too long for the PS2: a file Loadout Bay writes has at most 59 letters in its name.",
            BayWire.StatusBusy => "Loadout Bay is installing a game, so " + name + " has to wait.",
            BayWire.StatusNoSpace when card => "There isn't room for " + name + " on the memory card.",
            BayWire.StatusNoSpace when stick => "There isn't room for " + name + " on the USB stick.",
            BayWire.StatusNoSpace => "There isn't room for " + name + " in its partition on the PS2.",
            BayWire.StatusBrokenPipe => "Part of " + name + " did not arrive, so the file on the PS2 was left as it was.",
            BayWire.StatusInvalid => "Loadout Bay can't do that with " + name + ".",
            BayWire.StatusIo => ReadFailed(path).Message,
            _ => BayWire.DescribeStatus(status),
        };
        throw new LoadoutBayException(message, status) { Path = path };
    }

    // How the disk's error is told after a change of its list, before what wasn't done. What may have lost a piece by then, a game or a
    // partition deleted, "wasn't deleted whole": it is never said to be as it was.
    private const string NotTaken = "The hard disk didn't take the change, so ";

    // PART_MAKE and PART_REMOVE: megabytes is the new partition's size, null for a remove. The guard's refusals carry its reason.
    private static void ThrowIfPartitionFailed(int status, byte[] payload, string name, int? megabytes)
    {
        if (status == 0)
        {
            return;
        }

        name = BayWire.NameText(name);
        if (status is BayWire.StatusAccessDenied or BayWire.StatusCancelled)
        {
            var reason = BayWire.NulText(payload);
            var never = status == BayWire.StatusAccessDenied;
            var change = (megabytes is null ? "removes" : "makes") + " the partition " + name;
            var refusal = never ? "Loadout Bay never " + change + "." : "Loadout Bay " + change + " only after a yes.";
            throw new BayGuardException(
                never ? BayPathClass.Never : BayPathClass.Confirm, reason, reason.Length > 0 ? refusal + " " + reason : refusal, status);
        }

        var size = megabytes is { } wanted ? "a partition of " + FileSize.Text((long)wanted << 20) : string.Empty;
        var message = status switch
        {
            BayWire.StatusNotImplemented => "This Loadout Bay is too old to make or remove partitions on the PS2's hard disk. Update Loadout Bay.",
            BayWire.StatusBusy => "Loadout Bay is installing a game, so the hard disk's partitions have to wait.",
            BayWire.StatusInvalid when megabytes is not null => "Loadout couldn't make " + size + " named " + name + ".",
            BayWire.StatusInvalid => "Loadout couldn't remove a partition named " + name + ".",
            BayWire.StatusExists => "The hard disk has a partition named " + name + " already.",
            BayWire.StatusNotFound => "The PS2's hard disk has no partition named " + name + ".",
            BayWire.StatusNoSpace when megabytes is not null => "There isn't room for " + size + " in one piece on the PS2's hard disk.",
            BayWire.StatusTooLarge when megabytes is not null => "There isn't room for " + size + " in the PS2's part of this disk.",
            BayWire.StatusIo => NotTaken + "the partition " + name + (megabytes is null ? " wasn't removed whole." : " wasn't made."),
            BayWire.StatusChangeHeld => TakenInPart + "the partition " + name + (megabytes is null
                ? " isn't removed yet. It may still go when Loadout Bay next starts: put nothing in it."
                : " isn't ready. It may still appear when Loadout Bay next starts: remove it then.") + MayBeFailing,
            _ => BayWire.DescribeStatus(status),
        };
        throw new LoadoutBayException(message, status)
        {
            NeedsNewerBay = status == BayWire.StatusNotImplemented,
            DiskChangeFailed = status == BayWire.StatusIo,
        };
    }

    // PFS makes a folder smaller only from its end, where the newest names are, and not always then: no more than "can" is promised. To a
    // begin Loadout Bay itself says what there is to do, or that nothing helps any more.
    private const string FolderFullWayOut = "Deleting files there on PS2 Setup's Files tab can help, the newest first.";

    // What Loadout Bay was asked of OPL's partition: the same status has another meaning to each.
    private enum OplAsk
    {
        // OPL_MOVE, and OPL_SWITCH to another partition.
        Begin,

        // OPL_SWITCH to where OPL is: a settle, and Loadout Bay's own restart.
        Restart,

        // OPL_SWITCH's choice for a lost setting.
        Choice,
        Status,
        Stop,
        Settle,
    }

    // A reason of Loadout Bay's that says only why, with what to do, or that nothing needs doing.
    private static string WithWayOut(string reason, OplAsk ask) => reason + reason switch
    {
        OplStartReason => FilesTexts.StartFromTheMenu,
        OplStuckReason when ask == OplAsk.Choice => " Loadout can't write OPL's setting on this PS2. Your files are still there.",
        OplStuckReason => " OPL works as before, but Loadout can't change its partition on this PS2.",
        _ => string.Empty,
    };

    // The commands of OPL's partition, with the partition to go to where there is one. The guard's refusals carry its reason.
    private static void ThrowIfOplFailed(int status, byte[] payload, OplAsk ask, string? to = null)
    {
        if (status == 0)
        {
            return;
        }

        if (status is BayWire.StatusAccessDenied or BayWire.StatusCancelled)
        {
            // That OPL's partition stays as it is a headline says, so the message is the reason alone.
            var reason = WithWayOut(BayWire.NulText(payload), ask);
            var never = status == BayWire.StatusAccessDenied;
            throw new BayGuardException(
                never ? BayPathClass.Never : BayPathClass.Confirm, reason,
                !never ? ("Loadout Bay changes OPL's partition only after a yes. " + reason).TrimEnd() : reason.Length > 0 ? reason : "Loadout Bay left OPL's partition as it is.", status);
        }

        // Neither is the guard's never: OPL's settings folder without safe room, and a size the disk has no place for. The PS2's own
        // words say which of its causes it is, and what can help.
        if (status is BayWire.StatusFolderFull or BayWire.StatusTooLarge)
        {
            var reason = WithWayOut(BayWire.NulText(payload), ask);
            throw new LoadoutBayException(
                reason.Length > 0 ? reason
                    : status == BayWire.StatusTooLarge ? "The hard disk has no place for a partition of that size."
                    : BayWire.DescribeStatus(status),
                status);
        }

        var name = to is null ? "the new partition" : BayWire.NameText(to);
        var message = status switch
        {
            BayWire.StatusNotImplemented => "This Loadout Bay is too old to change OPL's partition. Update Loadout Bay.",
            BayWire.StatusBusy => "Loadout Bay is installing a game, so OPL's partition has to wait.",
            BayWire.StatusStale when ask == OplAsk.Choice => "OPL's setting isn't lost any more, so nothing was changed.",
            BayWire.StatusStale => "OPL uses another partition than Loadout read, so Loadout Bay left OPL's partitions as they are.",
            BayWire.StatusExists when ask == OplAsk.Choice => "OPL's setting was lost nine times on this hard disk, so it is probably failing. Copy what you want to keep to this PC, on the Files tab.",
            BayWire.StatusExists => "The hard disk has a partition named " + name + " already.",
            BayWire.StatusNotFound => "The PS2's hard disk has no partition named " + name + " with OPL's files in it.",
            BayWire.StatusInvalid => "Loadout Bay can't change OPL's partition to " + name + ".",
            BayWire.StatusNoMemory => "The PS2 has no memory free for this. Switch it off and on, start Loadout Bay, then try again.",
            BayWire.StatusNoSpace when ask == OplAsk.Begin => "OPL's settings on the hard disk have no room for the name of another partition.",
            BayWire.StatusNoSpace =>
                "The hard disk's partition __common, where OPL's setting is, is full, so Loadout Bay couldn't finish this. Deleting files there on PS2 Setup's Files tab makes room.",
            BayWire.StatusChangeHeld when to is not null =>
                "The hard disk still has an earlier change to finish, which may take " + name + " away, so OPL can't go there." + MayBeFailing,
            BayWire.StatusIo when ask == OplAsk.Status => "Loadout Bay can't tell how the last change of OPL's partition stands.",

            // It couldn't read which partition OPL uses, or a write failed on the way: nobody can say what is done.
            BayWire.StatusIo when ask is OplAsk.Settle or OplAsk.Restart =>
                "The hard disk gave an error, so " + (ask == OplAsk.Settle ? "the last change of OPL's partition isn't finished yet" : "Loadout Bay couldn't start again from " + name)
                + ". Switch the PS2 off and on, start Loadout Bay, then connect.",
            _ => BayWire.DescribeStatus(status),
        };
        throw new LoadoutBayException(message, status) { NeedsNewerBay = status == BayWire.StatusNotImplemented };
    }

    // CARD_INFO (slot null) and CARD_FORMAT give their statuses a memory card's meaning. The guard's refusals carry its reason.
    private static void ThrowIfCardFailed(int status, byte[] payload, int? slot)
    {
        if (status == 0)
        {
            return;
        }

        var card = slot is { } index ? "memory card " + (index + 1).ToString(CultureInfo.InvariantCulture) : "the memory cards";
        switch (status)
        {
            case BayWire.StatusNotImplemented:
                throw new LoadoutBayException(
                    "This Loadout Bay is too old to read the PS2's memory card slots or format a card. Update Loadout Bay.", status)
                {
                    NeedsNewerBay = true,
                };
            case BayWire.StatusAccessDenied or BayWire.StatusCancelled:
                var reason = BayWire.NulText(payload);
                var never = status == BayWire.StatusAccessDenied;
                var refusal = never ? "Loadout Bay never formats " + card + "." : "Loadout Bay formats " + card + " only after a yes.";
                throw new BayGuardException(
                    never ? BayPathClass.Never : BayPathClass.Confirm, reason, reason.Length > 0 ? refusal + " " + reason : refusal, status);
            case BayWire.StatusStale:
                throw new BayCardSwappedException(slot is { } swapped ? Swapped(swapped) : BayWire.DescribeStatus(status), status);
            case BayWire.StatusNoDevice:
                throw new LoadoutBayException(
                    slot is { } empty
                        ? "Loadout Bay found no PS2 memory card in slot " + (empty + 1).ToString(CultureInfo.InvariantCulture) + "."
                        : "Loadout Bay couldn't use the PS2's memory card slots.",
                    status);
            case BayWire.StatusBusy:
                throw new LoadoutBayException("Loadout Bay is installing a game, so " + card + " has to wait.", status);
            case BayWire.StatusIo:
                throw new LoadoutBayException("The PS2's memory card driver reported an error with " + card + ".", status);
            default:
                ThrowIfFailed(status);
                return;
        }
    }

    // A change Loadout Bay refused with -ESTALE on the USB stick: it isn't the one Loadout read.
    private const string StickSwapped = "The USB stick in the PS2 changed since Loadout read it, so Loadout left it as it was.";

    // The same while Loadout only read, which changes nothing.
    private const string StickSwappedInRead = "The USB stick in the PS2 changed while Loadout read it.";

    // A change Loadout Bay refused with -ESTALE: the card in slot (0 or 1) isn't the one Loadout read.
    private static string Swapped(int slot) =>
        "Memory card " + (slot + 1).ToString(CultureInfo.InvariantCulture) + " changed since Loadout read it, so Loadout left it as it was.";

    // Hears how much of a file was sent, at once and on the sender's thread.
    private sealed class Sent(Action<long> hear) : IProgress<long>
    {
        public void Report(long value) => hear(value);
    }

    // The image could not be read while it was sent: the PC's own failure, told apart from the network's.
    private sealed class ImageReadException(Exception failure) : Exception(failure.Message, failure)
    {
        public Exception Failure { get; } = failure;
    }

    private const string MayBeFailing = " The disk may be failing.";

    // What the hard disk took only a part of may still be made, now or later, and may be an earlier change: what is said is never
    // that it was done, nor that nothing comes of it.
    private const string TakenInPart = "The hard disk didn't finish a change, so ";

    // A write in a partition that a change the disk still waits with takes away: nothing was written.
    private static void ThrowIfHeld(int status, string partition, string? path = null)
    {
        if (status == BayWire.StatusChangeHeld)
        {
            throw new LoadoutBayException(
                partition + " is about to be removed or changed by an earlier change the hard disk didn't finish, so Loadout Bay writes nothing in it. "
                    + "Start Loadout Bay again, then connect.",
                status)
            {
                Path = path,
            };
        }
    }

    private static void ThrowIfFailed(int status)
    {
        if (status != 0)
        {
            throw new LoadoutBayException(BayWire.DescribeStatus(status), status);
        }
    }

    // A game's command that changes the hard disk's list of games and partitions: what the disk's error says of what was asked for.
    // That the disk may be failing isn't known before a look at the list (FilesTexts.ChangeNotTaken), nor that nothing at all was
    // changed: a game of several pieces may have lost some, and stays listed.
    private static void ThrowIfListChangeFailed(int status, string outcome, string held)
    {
        if (status == BayWire.StatusChangeHeld)
        {
            throw new LoadoutBayException(TakenInPart + held + MayBeFailing, status);
        }

        if (status == BayWire.StatusIo)
        {
            throw new LoadoutBayException(NotTaken + outcome + ".", status) { DiskChangeFailed = true };
        }

        ThrowIfFailed(status);
    }

    private static LoadoutBayException Unreachable(string host, int port, string reason, Exception? inner = null) =>
        new(BaySearch.NoAnswer(host), inner: inner)
        {
            Unreachable = true,
            Technical = string.Create(CultureInfo.InvariantCulture, $"{host}, port {port}: {reason.TrimEnd('.')}"),
        };
}
