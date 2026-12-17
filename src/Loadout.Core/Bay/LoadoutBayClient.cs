using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Loadout.Bay;

/// <summary>A failure Loadout Bay reported, or a reply that was not Loadout Bay's.</summary>
public class LoadoutBayException : Exception
{
    public LoadoutBayException(string message, int status = 0, Exception? inner = null)
        : base(message, inner)
    {
        Status = status;
    }

    /// <summary>Loadout Bay's status (a negative errno value), or 0 when the failure was on the PC's side.</summary>
    public int Status { get; }

    /// <summary>True when an install failed and Loadout Bay could not remove what it had copied.</summary>
    public bool PartialCopyLeft { get; init; }

    /// <summary>True when nothing took the connection: refused, unreachable, or no answer in time.</summary>
    public bool Unreachable { get; init; }

    /// <summary>The greeting of a Loadout Bay that speaks another protocol: its version and protocol.</summary>
    public BayHello? Theirs { get; init; }

    /// <summary>True when Loadout Bay doesn't know a command Loadout sent, as one older than 0.12.0 doesn't know the PATH commands.</summary>
    public bool NeedsNewerBay { get; init; }

    /// <summary>True when a reply didn't come in time, so the PS2 may be off or no longer run Loadout Bay.</summary>
    public bool TimedOut { get; init; }
}

/// <summary>
/// A change Loadout Bay's never-brick guard refused: <see cref="BayPathClass.Never"/> always, or
/// <see cref="BayPathClass.Confirm"/> without the user's yes. <see cref="Reason"/> is the guard's, in plain English,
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

/// <summary>An install cancelled after it began. Loadout Bay removes what it had copied, which <see cref="PartialCopyRemoved"/> says worked.</summary>
public sealed class BayInstallCancelledException(bool partialCopyRemoved, CancellationToken token)
    : OperationCanceledException(token)
{
    public bool PartialCopyRemoved { get; } = partialCopyRemoved;
}

/// <summary>
/// One connection to Loadout Bay's control port. <see cref="ConnectAsync"/> connects and greets;
/// a connection that does not get past the greeting is closed again.
/// </summary>
public sealed class LoadoutBayClient : IDisposable
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan ReplyTimeout = TimeSpan.FromSeconds(30);

    // A memory card's format answers only once the card's driver has written the card's file system anew, more of it on a
    // bigger card, so it may take longer than any other reply.
    private static readonly TimeSpan CardFormatTimeout = TimeSpan.FromMinutes(5);

    // How often a running check is asked how far it is. Tests make it shorter.
    internal static TimeSpan CheckPollInterval { get; set; } = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan StatusInterval = TimeSpan.FromSeconds(1);

    private const int SendBufferBytes = 1024 * 1024;

    private readonly TcpClient _client;

    private readonly NetworkStream _stream;

    // What the connection holds until it closes: Loadout Bay's turn of the call that opened it (BayTurn.ConnectInTurnAsync).
    private IDisposable? _held;

    private LoadoutBayClient(TcpClient client, BayHello hello)
    {
        _client = client;
        _stream = client.GetStream();
        Hello = hello;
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

    private static async Task<LoadoutBayClient> ConnectAsync(string host, int port, bool anyVersion, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        var client = new TcpClient { NoDelay = true };
        try
        {
            using (var connect = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                connect.CancelAfter(ConnectTimeout);
                try
                {
                    await client.ConnectAsync(host, port, connect.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new LoadoutBayException(Unreachable(host, port, "it did not answer within 5 seconds")) { Unreachable = true };
                }
                catch (SocketException ex)
                {
                    throw new LoadoutBayException(Unreachable(host, port, ex.Message), inner: ex) { Unreachable = true };
                }
            }

            var request = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(request, BayWire.ProtocolVersion);
            var (status, payload) = await ExchangeAsync(client.GetStream(), BayWire.CommandHello, request, cancellationToken).ConfigureAwait(false);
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

    public async Task<BayFreeSpace> GetFreeSpaceAsync(CancellationToken cancellationToken = default)
    {
        var (status, payload) = await ExchangeAsync(_stream, BayWire.CommandFreeSpace, [], cancellationToken).ConfigureAwait(false);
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
            var (status, payload) = await ExchangeAsync(_stream, BayWire.CommandListGames, request, cancellationToken).ConfigureAwait(false);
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
        var (status, payload) = await ExchangeAsync(_stream, BayWire.CommandReadEntry, NameRequest(partitionName), cancellationToken).ConfigureAwait(false);
        ThrowIfFailed(status);
        return ReadEntry(payload);
    }

    /// <summary>
    /// Removes an incomplete install. Loadout Bay reads the partition's header again and removes
    /// it only when it is a game's name with a header area of zeros; otherwise nothing changes.
    /// </summary>
    public async Task RemoveIncompleteAsync(string partitionName, CancellationToken cancellationToken = default)
    {
        var (status, _) = await ExchangeAsync(_stream, BayWire.CommandRemoveIncomplete, NameRequest(partitionName), cancellationToken).ConfigureAwait(false);
        ThrowIfFailed(status);
    }

    /// <summary>
    /// Deletes a whole game with its sub-partitions. Loadout Bay reads the partition's header again
    /// and deletes it only when it is a game's name with an HDLoader header; otherwise nothing changes.
    /// The game's artwork and settings in <c>+OPL</c> stay.
    /// </summary>
    public async Task DeleteGameAsync(string partitionName, CancellationToken cancellationToken = default)
    {
        var (status, _) = await ExchangeAsync(_stream, BayWire.CommandDeleteGame, NameRequest(partitionName), cancellationToken).ConfigureAwait(false);
        if (status == BayWire.StatusNotPermitted)
        {
            throw new LoadoutBayException("That partition is not a whole game named like one, so Loadout Bay left it alone.", status);
        }

        ThrowIfFailed(status);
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

        var (status, payload) = await ExchangeAsync(_stream, BayWire.CommandUpdateGame, BayWire.WriteUpdateGame(partitionName, edit), cancellationToken).ConfigureAwait(false);
        if (status == BayWire.StatusNotPermitted)
        {
            throw new LoadoutBayException("That partition is not a whole game named like one, so Loadout Bay left it alone.", status);
        }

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
            var (status, payload) = await ExchangeAsync(_stream, BayWire.CommandFileList, request, cancellationToken).ConfigureAwait(false);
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
            var (status, payload) = await ExchangeAsync(_stream, BayWire.CommandFileRead, request, cancellationToken).ConfigureAwait(false);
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
            var (status, _) = await ExchangeAsync(_stream, BayWire.CommandFileWrite, request, cancellationToken).ConfigureAwait(false);
            ThrowIfFileFailed(status, folder, name);
            offset += chunk.Length;
            progress?.Report(offset);
        }

        var commit = BayWire.WriteFileRequest(folder, name, 4);
        BinaryPrimitives.WriteUInt32LittleEndian(commit.AsSpan(BayWire.FileFieldsBytes), (uint)content.Length);
        var (commitStatus, _) = await ExchangeAsync(_stream, BayWire.CommandFileCommit, commit, cancellationToken).ConfigureAwait(false);
        ThrowIfFileFailed(commitStatus, folder, name);
    }

    /// <summary>
    /// The block runs a file's PFS inode lists, its own block included. OPL refuses a VMC as
    /// fragmented when this is <see cref="BayWire.VmcMaxRuns"/> or more.
    /// </summary>
    public async Task<int> GetFileRunsAsync(BayFolder folder, string name, CancellationToken cancellationToken = default)
    {
        var (status, payload) = await ExchangeAsync(_stream, BayWire.CommandFileRuns, BayWire.WriteFileRequest(folder, name, 0), cancellationToken).ConfigureAwait(false);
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
        var (status, payload) = await ExchangeAsync(_stream, BayWire.CommandFileSpace, [], cancellationToken).ConfigureAwait(false);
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
        var (beginStatus, _) = await ExchangeAsync(_stream, BayWire.CommandElfBegin, begin, cancellationToken).ConfigureAwait(false);
        ThrowIfElfFailed(beginStatus);
        for (var offset = 0; offset < elf.Length;)
        {
            var chunk = elf.Slice(offset, Math.Min(BayWire.FileChunkMaxBytes, elf.Length - offset));
            var request = new byte[4 + chunk.Length];
            BinaryPrimitives.WriteUInt32LittleEndian(request, (uint)offset);
            chunk.Span.CopyTo(request.AsSpan(4));
            var (status, _) = await ExchangeAsync(_stream, BayWire.CommandElfData, request, cancellationToken).ConfigureAwait(false);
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
        var (status, _) = await ExchangeAsync(_stream, BayWire.CommandElfRun, request, cancellationToken).ConfigureAwait(false);
        ThrowIfElfFailed(status);
    }

    /// <summary>Writes the ELF sent with <see cref="SendElfAsync"/> over the file the running Loadout Bay was started from.</summary>
    public async Task SaveElfAsync(CancellationToken cancellationToken = default)
    {
        var (status, _) = await ExchangeAsync(_stream, BayWire.CommandElfSave, [], cancellationToken).ConfigureAwait(false);
        ThrowIfElfFailed(status);
    }

    /// <summary>Deletes a file from one of OPL's folders.</summary>
    public async Task DeleteFileAsync(BayFolder folder, string name, CancellationToken cancellationToken = default)
    {
        var (status, _) = await ExchangeAsync(_stream, BayWire.CommandFileDelete, BayWire.WriteFileRequest(folder, name, 0), cancellationToken).ConfigureAwait(false);
        ThrowIfFileFailed(status, folder, name);
    }

    // The PATH commands (new in 0.12.0) take a path such as hdd0:+OPL/APPS/wLaunchELF/BOOT.ELF, and since
    // 0.12.0-dev.130 a name already on the console in its wire form (BayWire.EscapeName, BayPathEntry.Wire). Loadout Bay's
    // never-brick guard judges every change: one it never allows, or one it allows only with the user's yes that
    // the request doesn't carry, throws BayGuardException with the guard's reason. A Loadout Bay older than
    // 0.12.0 doesn't know them: LoadoutBayException.NeedsNewerBay. Only paths on the hard disk are read or
    // changed yet.

    /// <summary>
    /// How the console starts, as Loadout Bay finds it: ROMVER, OPL's partition and its free space, whether the disk
    /// is APA-Jail, the launchers' settings files, and what they start.
    /// </summary>
    public async Task<BayConsoleInfo> GetConsoleInfoAsync(CancellationToken cancellationToken = default)
    {
        var (status, payload) = await ExchangeAsync(_stream, BayWire.CommandConsoleInfo, [], cancellationToken).ConfigureAwait(false);
        ThrowIfPathFailed(status, payload, null);
        return BayConsoleInfo.Parse(Encoding.UTF8.GetString(payload));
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
            var (status, payload) = await ExchangeAsync(_stream, BayWire.CommandPathList, request, cancellationToken).ConfigureAwait(false);
            ThrowIfPathFailed(status, payload, folder);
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
                throw new LoadoutBayException("The files in " + folder + " changed while they were listed. Try again.");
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
        var (status, payload) = await ExchangeAsync(_stream, BayWire.CommandPathClass, request, cancellationToken).ConfigureAwait(false);
        ThrowIfPathFailed(status, payload, path);
        try
        {
            return BayWire.ReadPathClass(payload);
        }
        catch (InvalidDataException ex)
        {
            throw new LoadoutBayException(ex.Message, inner: ex);
        }
    }

    /// <summary>A whole file on the console, read in chunks.</summary>
    public Task<byte[]> ReadPathAsync(string path, CancellationToken cancellationToken = default) => ReadPathAsync(path, null, cancellationToken);

    /// <summary>
    /// A whole file on the console, read in chunks of <see cref="BayWire.FileReadChunkBytes"/>; <paramref name="progress"/> gets
    /// the bytes read so far after each.
    /// </summary>
    public async Task<byte[]> ReadPathAsync(string path, IProgress<long>? progress, CancellationToken cancellationToken = default)
    {
        var request = BayWire.WritePathRequest(path, confirmed: false, 8);
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.PathFieldsBytes + 4), BayWire.FileReadChunkBytes);
        using var content = new MemoryStream();
        while (true)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.PathFieldsBytes), (uint)content.Length);
            var (status, payload) = await ExchangeAsync(_stream, BayWire.CommandPathRead, request, cancellationToken).ConfigureAwait(false);
            ThrowIfPathFailed(status, payload, path);
            content.Write(payload);
            progress?.Report(content.Length);
            if (payload.Length < BayWire.FileReadChunkBytes)
            {
                return content.ToArray();
            }
        }
    }

    /// <summary>
    /// <paramref name="length"/> bytes of a file on the console from <paramref name="offset"/>, asked for in chunks of
    /// <see cref="BayWire.FileReadChunkBytes"/> as <see cref="ReadPathAsync(string, CancellationToken)"/> does: fewer bytes
    /// back means the file ends there. PATH_READ's offset has 4 bytes, so the range ends before 4 GiB
    /// (<see cref="ArgumentOutOfRangeException"/> otherwise).
    /// </summary>
    public async Task<byte[]> ReadPathRangeAsync(string path, long offset, int length, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(offset + length, uint.MaxValue, nameof(length));
        var request = BayWire.WritePathRequest(path, confirmed: false, 8);
        var content = new byte[length];
        var read = 0;
        while (read < length)
        {
            var asked = Math.Min(BayWire.FileReadChunkBytes, length - read);
            BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.PathFieldsBytes), (uint)(offset + read));
            BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.PathFieldsBytes + 4), (uint)asked);
            var (status, payload) = await ExchangeAsync(_stream, BayWire.CommandPathRead, request, cancellationToken).ConfigureAwait(false);
            ThrowIfPathFailed(status, payload, path);
            if (payload.Length > asked)
            {
                throw new LoadoutBayException("Loadout Bay sent more of " + path + " than was asked for.");
            }

            payload.CopyTo(content, read);
            read += payload.Length;
            if (payload.Length < asked)
            {
                break;
            }
        }

        return read == length ? content : content[..read];
    }

    /// <summary>
    /// Writes a whole file on the console, into a folder that is there (<see cref="MakeFolderAsync"/>).
    /// <paramref name="confirmed"/> is the user's yes to the guard's warning, and only that. The chunks go into
    /// <c>&lt;name&gt;.part</c>, which replaces the file only once all of it is there, and Loadout Bay keeps the old
    /// file as <c>&lt;name&gt;.bak</c>. <paramref name="progress"/> gets the bytes sent so far. Cancelling takes effect
    /// between chunks, so the connection stays in step, and throws <see cref="OperationCanceledException"/>.
    /// A write cut short, cancelled or failed, leaves the file itself whole. After a cancel Loadout Bay is asked to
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
        if (content.IsEmpty)
        {
            throw new ArgumentException("Loadout Bay does not write empty files.", nameof(content));
        }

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
    /// <see cref="BayWire.StatusInvalid"/>. <paramref name="confirmed"/> is the user's yes, which every change on a memory card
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
    /// is), the others staying the card's. Judged as a write of the path, so <paramref name="confirmed"/> is the user's yes
    /// every change on a memory card needs. Off a memory card Loadout Bay answers <see cref="BayWire.StatusNotSupported"/>.
    /// </summary>
    public async Task SetPathInfoAsync(
        string path, DateTime? created, DateTime? modified, ushort mode, bool confirmed, CancellationToken cancellationToken = default)
    {
        var request = BayWire.WritePathRequest(path, confirmed, BayWire.PathSetInfoFieldsBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.PathFieldsBytes), CardSeconds(created));
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.PathFieldsBytes + 4), CardSeconds(modified));
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.PathFieldsBytes + 8), mode & BayWire.CardPermissionBits);
        var (status, payload) = await ExchangeAsync(_stream, BayWire.CommandPathSetInfo, request, cancellationToken).ConfigureAwait(false);
        switch (status)
        {
            case BayWire.StatusNotImplemented:
                throw new LoadoutBayException("This Loadout Bay is too old to set the dates of a memory card's files. Update Loadout Bay.", status)
                {
                    NeedsNewerBay = true,
                };
            case BayWire.StatusNotSupported:
                throw new LoadoutBayException("Loadout Bay sets dates only on a memory card's files, and " + path + " isn't on one.", status);
            default:
                ThrowIfPathFailed(status, payload, path);
                return;
        }
    }

    // A PATH_WRITE's chunks and its PATH_COMMIT, with flags: the user's yes, and the new card file flag.
    private async Task SendFileAsync(
        string path, ReadOnlyMemory<byte> content, uint flags, IProgress<long>? progress, Action? committing, CancellationToken cancellationToken)
    {
        var newCardFile = (flags & BayWire.PathFlagNewCardFile) != 0;
        var commit = PathRequest(path, flags, 4);
        BinaryPrimitives.WriteUInt32LittleEndian(commit.AsSpan(BayWire.PathFieldsBytes), (uint)content.Length);
        for (var offset = 0; offset < content.Length;)
        {
            await AbandonIfCancelledAsync(Leftover(path, newCardFile, offset), cancellationToken).ConfigureAwait(false);
            var chunk = content.Slice(offset, Math.Min(BayWire.PathChunkMaxBytes(offset), content.Length - offset));
            var request = PathRequest(path, flags, 4 + chunk.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.PathFieldsBytes), (uint)offset);
            chunk.Span.CopyTo(request.AsSpan(BayWire.PathFieldsBytes + 4));
            var (status, payload) = await ExchangeAsync(_stream, BayWire.CommandPathWrite, request, CancellationToken.None).ConfigureAwait(false);
            ThrowIfPathFailed(status, payload, path, newCardFile: newCardFile);
            offset += chunk.Length;
            progress?.Report(offset);
        }

        await AbandonIfCancelledAsync(Leftover(path, newCardFile, content.Length), cancellationToken).ConfigureAwait(false);
        committing?.Invoke();
        var (commitStatus, commitPayload) = await ExchangeAsync(_stream, BayWire.CommandPathCommit, commit, CancellationToken.None).ConfigureAwait(false);
        ThrowIfPathFailed(commitStatus, commitPayload, path, newCardFile: newCardFile);
    }

    // A PATH request with these flags (BayWire.WritePathRequest's checks).
    private static byte[] PathRequest(string path, uint flags, int extraBytes)
    {
        var request = BayWire.WritePathRequest(path, confirmed: false, extraBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(request, flags);
        return request;
    }

    // What a transfer cancelled after written bytes leaves on the console: its .part, or a new card file's name itself once a
    // chunk made it.
    private static string? Leftover(string path, bool newCardFile, int written) =>
        !newCardFile ? path + ".part" : written > 0 ? path : null;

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
        var (status, payload) = await ExchangeAsync(_stream, BayWire.CommandPathMkdir, request, cancellationToken).ConfigureAwait(false);
        ThrowIfPathFailed(status, payload, path);
    }

    /// <summary>
    /// Deletes a file, or a folder with everything in it, which removes an app. A file a launcher or OPL depends on
    /// is kept as <c>&lt;name&gt;.bak</c> instead (with the user's yes), and so are those in a folder.
    /// </summary>
    public async Task DeletePathAsync(string path, bool confirmed, CancellationToken cancellationToken = default)
    {
        var request = BayWire.WritePathRequest(path, confirmed, 0);
        var (status, payload) = await ExchangeAsync(_stream, BayWire.CommandPathDelete, request, cancellationToken).ConfigureAwait(false);
        ThrowIfPathFailed(status, payload, path);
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
        for (var goOn = 0u; ; goOn = 1)
        {
            cancellationToken.ThrowIfCancellationRequested();
            BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(BayWire.PathFieldsBytes), goOn);
            var (status, payload) = await ExchangeAsync(_stream, BayWire.CommandPathTree, request, CancellationToken.None).ConfigureAwait(false);
            ThrowIfPathFailed(status, payload, path);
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
        var (status, payload) = await ExchangeAsync(_stream, BayWire.CommandCardInfo, [], cancellationToken).ConfigureAwait(false);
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
    /// everything on it. <paramref name="confirmed"/> is the user's yes, and only that. Loadout Bay lists the card's top
    /// folder again and refuses a card the PS2 starts from (<see cref="BayGuardException"/>, Never, with its reason), and
    /// one swapped since this connection's setup was found (<see cref="BayCardSwappedException"/>).
    /// </summary>
    public async Task FormatCardAsync(int slot, bool confirmed, CancellationToken cancellationToken = default)
    {
        var request = BayWire.WriteCardFormatRequest(slot, confirmed);
        var (status, payload) = await ExchangeAsync(_stream, BayWire.CommandCardFormat, request, cancellationToken, CardFormatTimeout)
            .ConfigureAwait(false);
        ThrowIfCardFailed(status, payload, slot);
    }

    /// <summary>Renames a file or a folder within its folder; <paramref name="to"/> is the whole new path.</summary>
    public async Task RenamePathAsync(string from, string to, bool confirmed, CancellationToken cancellationToken = default)
    {
        var request = BayWire.WritePathRequest(from, confirmed, BayWire.PathFieldBytes);
        if (!BayWire.IsPath(to))
        {
            throw new ArgumentException("The new path breaks the rules every path keeps.", nameof(to));
        }

        Encoding.ASCII.GetBytes(to).CopyTo(request, BayWire.PathFieldsBytes);
        var (status, payload) = await ExchangeAsync(_stream, BayWire.CommandPathRename, request, cancellationToken).ConfigureAwait(false);
        ThrowIfPathFailed(status, payload, from, to);
    }

    // A transfer cancelled between chunks: Loadout Bay is asked, as a best effort, to delete what it left (its .part, or
    // a new card file), which would only take room. The yes the user gave was for writing the file, so the delete goes
    // without it: Loadout Bay takes the .part of its own write without one (since 0.12.0-dev.37), and the new card file
    // its write is writing; an older one may refuse it (outside an app's folder in OPL's partition, or where it never
    // changes anything) and keep the .part, as it does when the connection is lost meanwhile. The cancel is what the
    // caller hears either way.
    private async Task AbandonIfCancelledAsync(string? leftover, CancellationToken cancellationToken)
    {
        if (!cancellationToken.IsCancellationRequested)
        {
            return;
        }

        if (BayWire.IsPath(leftover))
        {
            try
            {
                var request = BayWire.WritePathRequest(leftover!, confirmed: false, 0);
                await ExchangeAsync(_stream, BayWire.CommandPathDelete, request, CancellationToken.None).ConfigureAwait(false);
            }
            catch (LoadoutBayException)
            {
                // The connection was lost or the reply didn't come: the .part stays for the next write of that name.
            }
            catch (IOException)
            {
                // As above.
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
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
        var (status, payload) = await ExchangeAsync(_stream, BayWire.CommandReadSectors, request, cancellationToken).ConfigureAwait(false);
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
        var (status, payload) = await ExchangeAsync(_stream, BayWire.CommandChecksumSectors, request, cancellationToken).ConfigureAwait(false);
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
        var (status, payload) = await ExchangeAsync(_stream, BayWire.CommandInstallBegin, BayWire.WriteInstallBegin(game), cancellationToken).ConfigureAwait(false);
        ThrowIfFailed(status);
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
        IOException? readFailure = null;
        try
        {
            using var data = new TcpClient();
            using (var connect = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                connect.CancelAfter(ConnectTimeout);
                await data.ConnectAsync(((IPEndPoint)_client.Client.RemoteEndPoint!).Address, dataPort, connect.Token).ConfigureAwait(false);
            }

            using var polling = new CancellationTokenSource();
            var poll = PollInstallAsync(progress, polling.Token);
            try
            {
                imageEnded = !await SendSectorsAsync(data.GetStream(), sectors, game.TotalBytes, checksums, cancellationToken).ConfigureAwait(false);
                if (!imageEnded && checksums is not null)
                {
                    var table = new byte[checksums.Count * 4];
                    for (var i = 0; i < checksums.Count; i++)
                    {
                        BinaryPrimitives.WriteUInt32LittleEndian(table.AsSpan(i * 4), i == SpoilChecksumAt ? ~checksums[i] : checksums[i]);
                    }

                    await data.GetStream().WriteAsync(table, cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                await polling.CancelAsync().ConfigureAwait(false);
                await poll.ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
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
            var (finishStatus, finishPayload) = await ExchangeAsync(_stream, BayWire.CommandInstallFinish, [], CancellationToken.None).ConfigureAwait(false);
            if (finishStatus != BayWire.StatusNotImplemented)
            {
                return await FollowCheckAsync(game, start, finishStatus, finishPayload, progress, skipCheck, cancellationToken).ConfigureAwait(false);
            }
        }

        var endWait = checking ? ReplyTimeout + TimeSpan.FromSeconds(game.TotalBytes / (double)BayWire.CheckBlockBytes) : ReplyTimeout;
        var (endStatus, endPayload) = await ExchangeAsync(_stream, BayWire.CommandInstallEnd, [], CancellationToken.None, endWait).ConfigureAwait(false);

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
                ? await ExchangeAsync(_stream, BayWire.CommandCheckStatus, [], CancellationToken.None).ConfigureAwait(false)
                : await ExchangeAsync(_stream, BayWire.CommandCheckStop, request, CancellationToken.None).ConfigureAwait(false);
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
            catch (IOException ex)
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
    // runs to its reply, so the control connection stays in step.
    private async Task PollInstallAsync(IProgress<BayInstallStatus>? progress, CancellationToken stop)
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

            var (_, payload) = await ExchangeAsync(_stream, BayWire.CommandInstallStatus, [], CancellationToken.None).ConfigureAwait(false);
            if (payload.Length == BayWire.InstallStatusReplyBytes)
            {
                progress?.Report(BayWire.ReadInstallStatus(payload));
            }
        }
    }

    private static async Task<(int Status, byte[] Payload)> ExchangeAsync(
        NetworkStream stream, uint command, byte[] request, CancellationToken cancellationToken, TimeSpan? wait = null)
    {
        var timeout = wait ?? ReplyTimeout;
        using var reply = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        reply.CancelAfter(timeout);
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
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new LoadoutBayException(string.Create(CultureInfo.InvariantCulture, $"Loadout Bay did not answer within {timeout.TotalSeconds:0} seconds.")) { TimedOut = true };
        }
        catch (Exception ex) when (ex is IOException or SocketException or EndOfStreamException)
        {
            throw new LoadoutBayException("The connection to Loadout Bay was lost.", inner: ex);
        }
        catch (InvalidDataException ex)
        {
            throw new LoadoutBayException(ex.Message, inner: ex);
        }
    }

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

    // File commands give their own statuses a file's meaning.
    private static void ThrowIfFileFailed(int status, BayFolder folder, string? name)
    {
        var path = folder == BayFolder.App ? "APPS/Loadout-Bay" : folder.ToString().ToUpperInvariant();
        var place = name is null ? "OPL's " + path + " folder" : path + "/" + name;
        switch (status)
        {
            case 0:
                return;
            case BayWire.StatusNotFound:
                throw new LoadoutBayException(
                    name is null
                        ? "Loadout Bay found no OPL partition on the PS2's hard disk. OPL makes it the first time it lists games from the hard disk."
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
        switch (status)
        {
            case 0:
                return;
            case BayWire.StatusProtocol or BayWire.StatusNotImplemented:
                throw new LoadoutBayException(
                    "This Loadout Bay is older than protocol 5 and cannot take a new version over the network. Copy loadout-bay.elf to its USB drive once.",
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
                    "There isn't room for the new Loadout Bay beside the old one, on the USB drive or in OPL's partition it was started from.",
                    status);
            default:
                ThrowIfFailed(status);
                return;
        }
    }

    /// <summary>The failure of a read or write of <paramref name="path"/> that its device's driver reported, in the device's words.</summary>
    internal static LoadoutBayException ReadFailed(string? path) => new(
        path?.StartsWith("mc", StringComparison.OrdinalIgnoreCase) == true ? "The PS2's memory card driver reported an error with memory card " + (path[2] == '1' ? "2." : "1.")
        : path?.StartsWith("mass", StringComparison.OrdinalIgnoreCase) == true ? "The PS2's USB stick driver reported an error."
        : BayWire.DescribeStatus(BayWire.StatusIo),
        BayWire.StatusIo);

    // PATH commands give their own statuses a path's meaning, to the path and, for a rename, the new path; newCardFile for a
    // write with BayWire.PathFlagNewCardFile, whose name has no .part to keep room for. The guard's refusals carry its reason.
    private static void ThrowIfPathFailed(int status, byte[] payload, string? path, string? to = null, bool newCardFile = false)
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
            var change = to is null ? "changes " + path : "renames " + path + " to " + to;
            var refusal = never ? "Loadout Bay never " + change + "." : "Loadout Bay " + change + " only after a yes.";
            throw new BayGuardException(
                never ? BayPathClass.Never : BayPathClass.Confirm, reason, reason.Length > 0 ? refusal + " " + reason : refusal, status);
        }

        var card = path?.StartsWith("mc", StringComparison.OrdinalIgnoreCase) == true;
        var stick = path?.StartsWith("mass", StringComparison.OrdinalIgnoreCase) == true;
        if (status == BayWire.StatusStale)
        {
            throw new BayCardSwappedException(card ? Swapped(path![2] == '1' ? 1 : 0) : BayWire.DescribeStatus(status), status);
        }

        var message = status switch
        {
            BayWire.StatusNoDevice when card => "Loadout Bay found no formatted PS2 memory card in slot " + (path![2] == '1' ? "2." : "1."),
            BayWire.StatusNoDevice when stick => "Loadout Bay found no USB stick in the PS2.",
            BayWire.StatusNoDevice => "Loadout Bay found no usable hard disk.",
            BayWire.StatusNotSupported when to is not null =>
                "Loadout Bay renames only files on a memory card, and " + path + " is a folder.",
            BayWire.StatusNotFound => "Loadout Bay found nothing at " + path + ", or its folder isn't there.",
            BayWire.StatusBadOplPartition => "Part of " + path + " is a file where a folder should be.",
            BayWire.StatusExists => "Something named " + (to ?? path) + " is already on the PS2.",
            BayWire.StatusOtherFolder => "Loadout Bay renames only within one folder, and " + to + " is in another.",
            BayWire.StatusIsFolder => path + " is a folder.",
            BayWire.StatusNameTooLong when card && newCardFile =>
                "A name in " + path + " is too long for a memory card: a name there has at most 31 letters.",
            BayWire.StatusNameTooLong when card =>
                "A name in " + path + " is too long for a memory card: a name there has at most 31 letters, and a file Loadout Bay writes at most 26.",
            BayWire.StatusNameTooLong => "A name in " + path + " is too long for the PS2: a file Loadout Bay writes has at most 59 letters in its name.",
            BayWire.StatusBusy => "Loadout Bay is installing a game, so " + path + " has to wait.",
            BayWire.StatusNoSpace when card => "There isn't room for " + path + " on the memory card.",
            BayWire.StatusNoSpace when stick => "There isn't room for " + path + " on the USB stick.",
            BayWire.StatusNoSpace => "There isn't room for " + path + " in its partition on the PS2.",
            BayWire.StatusBrokenPipe => "Part of " + path + " did not arrive, so the file on the PS2 was left as it was.",
            BayWire.StatusInvalid => "Loadout Bay can't do that with " + path + ".",
            BayWire.StatusIo => ReadFailed(path).Message,
            _ => BayWire.DescribeStatus(status),
        };
        throw new LoadoutBayException(message, status);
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

    // A change Loadout Bay refused with -ESTALE: the card in slot (0 or 1) isn't the one Loadout read.
    private static string Swapped(int slot) =>
        "Memory card " + (slot + 1).ToString(CultureInfo.InvariantCulture) + " changed since Loadout read it, so Loadout left it as it was.";

    // The image could not be read while it was sent: the PC's own failure, told apart from the network's.
    private sealed class ImageReadException(IOException failure) : Exception(failure.Message, failure)
    {
        public IOException Failure { get; } = failure;
    }

    private static void ThrowIfFailed(int status)
    {
        if (status != 0)
        {
            throw new LoadoutBayException(BayWire.DescribeStatus(status), status);
        }
    }

    private static string Unreachable(string host, int port, string reason) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"Loadout Bay could not be reached at {host}, port {port}: {reason.TrimEnd('.')}. Check that Loadout Bay is running on the PS2 and that the address in Settings matches its screen.");
}
