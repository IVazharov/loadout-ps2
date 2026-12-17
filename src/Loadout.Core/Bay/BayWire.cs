using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Loadout.Core;

namespace Loadout.Bay;

/// <summary>
/// Loadout Bay's control protocol (<c>ps2/src/control.c</c>). Every number is little-endian.
/// <c>docs/bay-protocol.md</c> describes it.
/// </summary>
public static class BayWire
{
    public const int Port = 45060;

    /// <summary>The port a game's sectors are sent to after INSTALL_BEGIN.</summary>
    public const int DataPort = 45061;

    public const uint ProtocolVersion = 8;

    public const uint Magic = 0x3143424C; // "LBC1"

    public const int HeaderBytes = 12;

    /// <summary>
    /// A FILE_WRITE or PATH_WRITE carries a 64 KiB chunk after its fields. Loadout Bay takes 64 KiB + 512 from
    /// 0.12.0 on, 64 KiB + 128 before, and closes the connection on a longer request.
    /// </summary>
    public const int MaxRequestBytes = FileChunkMaxBytes + 512;

    public const uint CommandHello = 1;

    public const uint CommandFreeSpace = 2;

    /// <summary>The greeting up to the version text, which is all of it before protocol 5.</summary>
    public const int HelloBaseBytes = 24;

    /// <summary>From protocol 5 on, the greeting ends with the run tag the copy was started with.</summary>
    public const int HelloReplyBytes = HelloBaseBytes + RunTagBytes;

    public const uint HelloFlagDisk = 0x1;

    public const int VersionBytes = 16;

    public const int FreeSpaceReplyBytes = 16;

    public const uint CommandListGames = 3;

    public const uint CommandReadEntry = 4;

    /// <summary>The most games one LIST_GAMES reply carries.</summary>
    public const int ListPageGames = 64;

    public const int ListReplyHeaderBytes = 8;

    public const int EntryNameBytes = 40;

    public const int EntryBytes = EntryNameBytes + HdlGameHeader.Bytes;

    /// <summary>The longest APA partition name.</summary>
    public const int PartitionNameMaxBytes = 32;

    public const uint CommandInstallBegin = 5;

    public const uint CommandInstallStatus = 6;

    public const uint CommandInstallEnd = 7;

    public const uint CommandRemoveIncomplete = 8;

    /// <summary>
    /// As INSTALL_END, but a check runs after the reply, between requests, so Loadout can follow it, skip it or
    /// cancel the install. New in 0.11.0 without a new protocol version: an older Loadout Bay answers
    /// <see cref="StatusNotImplemented"/>, and the install ends with INSTALL_END.
    /// </summary>
    public const uint CommandInstallFinish = 24;

    /// <summary>How far the check INSTALL_FINISH started has got, or how it ended.</summary>
    public const uint CommandCheckStatus = 25;

    /// <summary>Stops that check: keeps the game without the rest of it (a u32 1), or cancels the install (0).</summary>
    public const uint CommandCheckStop = 26;

    public const int CheckStatusReplyBytes = 40;

    /// <summary>Reads sectors of a game partition back, for finding out what the disk holds.</summary>
    public const uint CommandReadSectors = 9;

    public const int ReadSectorsMax = 128;

    /// <summary>Takes the CRC-32C of sectors of a game partition, read back in chunks of a given size.</summary>
    public const uint CommandChecksumSectors = 10;

    /// <summary>Deletes a whole game: its main partition and sub-partitions.</summary>
    public const uint CommandDeleteGame = 11;

    /// <summary>Rewrites a game's title, compatibility modes, transfer mode, and disc type.</summary>
    public const uint CommandUpdateGame = 12;

    public const int UpdateGameRequestBytes = EntryNameBytes + TitleBytes + 4;

    public const uint CommandFileList = 13;

    public const uint CommandFileRead = 14;

    public const uint CommandFileWrite = 15;

    public const uint CommandFileCommit = 16;

    public const uint CommandFileDelete = 17;

    // ELF_BEGIN, ELF_DATA, and ELF_RUN keep their form in every protocol version from 5 on, and
    // Loadout Bay takes them after any HELLO, so a newer Loadout can always send a newer Loadout Bay.

    /// <summary>Makes room for a new Loadout Bay ELF of the given size.</summary>
    public const uint CommandElfBegin = 18;

    /// <summary>Carries the next chunk of the ELF, at its offset.</summary>
    public const uint CommandElfData = 19;

    /// <summary>Starts the ELF from memory with a run tag; the connection then closes.</summary>
    public const uint CommandElfRun = 20;

    /// <summary>Writes the ELF over the file the running copy was started from, keeping a .bak.</summary>
    public const uint CommandElfSave = 21;

    /// <summary>Counts the block runs a file's PFS inode lists; OPL refuses a VMC with 11 or more.</summary>
    public const uint CommandFileRuns = 22;

    /// <summary>The free bytes in OPL's partition, where new memory cards go.</summary>
    public const uint CommandFileSpace = 23;

    /// <summary>OPL takes a VMC on the hard disk only when its inode lists fewer block runs than this.</summary>
    public const int VmcMaxRuns = 11;

    // Commands 27 to 36 read and change files on the console by path, through Loadout Bay's never-brick guard.
    // New in 0.12.0 without a new protocol version: an older Loadout Bay answers StatusNotImplemented.

    /// <summary>The console's setup, as <c>key=value</c> lines: <see cref="BayConsoleInfo"/>.</summary>
    public const uint CommandConsoleInfo = 27;

    /// <summary>A folder's entries, a page at a time.</summary>
    public const uint CommandPathList = 28;

    /// <summary>The class a write of a path gets (Free, Confirm or Never), with the guard's reason.</summary>
    public const uint CommandPathClass = 29;

    public const uint CommandPathRead = 30;

    /// <summary>Carries the next chunk of a file, which goes into <c>&lt;name&gt;.part</c>.</summary>
    public const uint CommandPathWrite = 31;

    /// <summary>Puts the <c>.part</c> in the file's place, keeping the old file as <c>&lt;name&gt;.bak</c>.</summary>
    public const uint CommandPathCommit = 32;

    public const uint CommandPathMkdir = 33;

    /// <summary>Deletes a file, or a folder with everything in it.</summary>
    public const uint CommandPathDelete = 34;

    /// <summary>Renames a file or a folder within its folder.</summary>
    public const uint CommandPathRename = 35;

    /// <summary>
    /// What is under a path (since 0.12.0-dev.132): its files, folders and bytes, the names left out, the files of 4 GiB or
    /// more, and the class a delete gets, counted over several requests, each answered after about a second
    /// (<see cref="BayTreeCount"/>). The request is the path's fields and "go on" (4 bytes: 0 starts the count, 1 goes on
    /// with the count of the same path); any other command ends the count.
    /// </summary>
    public const uint CommandPathTree = 36;

    /// <summary>
    /// PATH_TREE's reply: the files, the folders and the bytes (8 bytes each), the names left out, the files of 4 GiB or
    /// more, whether the count is done, the class a delete gets (4 bytes each), its reason, then the first file of 4 GiB or
    /// more's path in the wire form, NUL-padded.
    /// </summary>
    public const int PathTreeReplyBytes = 40 + PathReasonBytes + PathFieldBytes;

    // Commands 37 and 38 (since 0.12.0-dev.134) read and format the memory cards in the PS2's slots, and 39 (since
    // 0.12.0-dev.136) sets a card entry's times and permission bits; an older Loadout Bay answers StatusNotImplemented.

    /// <summary>
    /// What is in each memory card slot (<see cref="BayCardSlot"/>, <see cref="ReadCardInfo"/>): no request payload, a
    /// <see cref="CardInfoReplyBytes"/> reply.
    /// </summary>
    public const uint CommandCardInfo = 37;

    /// <summary>
    /// Formats the memory card in a slot (<see cref="WriteCardFormatRequest"/>), which Loadout Bay refuses with
    /// <see cref="StatusAccessDenied"/> and a reason for a card the PS2 starts from, with <see cref="StatusCancelled"/>
    /// without the user's yes, and with <see cref="StatusStale"/> for a card swapped since the connection's setup was found.
    /// </summary>
    public const uint CommandCardFormat = 38;

    /// <summary>CARD_INFO's reply: for slot 1, then slot 2, the kind, the free KB, the size in KB (0 when not known) and the flags, 4 bytes each.</summary>
    public const int CardInfoReplyBytes = 32;

    /// <summary>A CARD_INFO slot flag: another card was put in, or a card where there was none, since the connection's setup was found.</summary>
    public const uint CardFlagSwapped = 0x1;

    /// <summary>CARD_FORMAT's request: the flags (<see cref="PathFlagConfirmed"/> only) and the slot (0 or 1), 4 bytes each.</summary>
    public const int CardFormatRequestBytes = 8;

    /// <summary>
    /// Sets a memory card entry's created and modified times and its permission bits (since 0.12.0-dev.136; an older Loadout
    /// Bay answers <see cref="StatusNotImplemented"/>): the path's fields, then the created and modified times (seconds since
    /// <see cref="PathEpoch"/>, 0 to leave one as it is) and the mode (<see cref="CardPermissionBits"/> only, 0 to leave it),
    /// 4 bytes each. Judged as a write of the path; any other device answers <see cref="StatusNotSupported"/>.
    /// </summary>
    public const uint CommandPathSetInfo = 39;

    /// <summary>PATH_SETINFO's own fields after the path's: created, modified and mode, 4 bytes each.</summary>
    public const int PathSetInfoFieldsBytes = 12;

    /// <summary>
    /// The bits of a memory card entry's mode PATH_SETINFO sets: read (0x1), write (0x2), execute (0x4), protected from
    /// copying (0x8) and hidden (0x2000). The others, such as a file's or a folder's, stay the card's.
    /// </summary>
    public const uint CardPermissionBits = 0x200F;

    /// <summary>The path field of a PATH request: the path, NUL-padded, with at least one NUL.</summary>
    public const int PathFieldBytes = 256;

    /// <summary>Every PATH request starts with the flags word and the path field.</summary>
    public const int PathFieldsBytes = 4 + PathFieldBytes;

    /// <summary>A PATH request flag: the user's yes to a change the guard allows only with one (Confirm).</summary>
    public const uint PathFlagConfirmed = 0x1;

    /// <summary>
    /// PATH_WRITE's and PATH_COMMIT's own flag (since 0.12.0-dev.136): a new file on a memory card, in a place that is only
    /// the card's question (no launcher's or settings file, nothing Loadout Bay never changes), goes straight to its name, with
    /// no <c>.part</c>, no <c>.bak</c> and no copy at the commit, so its name may have 31 bytes and it needs its own room only.
    /// Since 0.12.0-dev.137 the name may also be odd, escaped, within the card's rules, as PATH_MKDIR's on a card may (see
    /// <see cref="IsPath"/>). A file that is there gets <see cref="StatusExists"/>; another device or place
    /// <see cref="StatusInvalid"/>, as does an older Loadout Bay. A failed chunk, a Cancel's delete of the name and the
    /// connection's end before the commit remove the file.
    /// </summary>
    public const uint PathFlagNewCardFile = 0x2;

    /// <summary>
    /// PATH_LIST's own flag (since 0.12.0-dev.130): every name the folder holds of 1 to 67 bytes but <c>.</c> and <c>..</c>,
    /// as its bytes, one a path can't carry as it is marked <see cref="PathEntryOddName"/>. Any other command, and an
    /// older Loadout Bay, answers it <see cref="StatusInvalid"/>.
    /// </summary>
    public const uint PathFlagAllNames = 0x4;

    /// <summary>The longest path, in bytes.</summary>
    public const int PathMaxBytes = 255;

    /// <summary>The most bytes PATH_WRITE's chunk at <paramref name="offset"/> of a file carries, as Loadout sends it.</summary>
    public static int PathChunkMaxBytes(int offset) => offset == 0 ? PathFirstChunkMaxBytes : FileChunkMaxBytes;

    /// <summary>
    /// The sizes below its own, in order, that a new file of <paramref name="size"/> bytes on a memory card may have when its
    /// write is cut short by the PS2 going off or the card being taken out (with the PS2 on and the card there, Loadout Bay
    /// removes the file). The card's driver writes a file's size in its folder at each write it gets and at the close, and each
    /// chunk is a file opened, written and closed: 0 as it is made, then the end of each write of each chunk
    /// (<see cref="CardFirstPieceBytes"/>, <see cref="CardPieceBytes"/>), each chunk's own end among them. A size there says
    /// nothing of the bytes: the driver may put it on the card before all of them, and then can't read the file that far.
    /// </summary>
    public static IReadOnlyList<int> CardFileCuts(int size)
    {
        var cuts = new List<int>();
        for (var start = 0; start < size;)
        {
            var end = (int)Math.Min((long)start + PathChunkMaxBytes(start), size);
            cuts.Add(start);
            for (var at = start + CardFirstPieceBytes; at < end; at += CardPieceBytes)
            {
                cuts.Add(at);
            }

            start = end;
        }

        return cuts;
    }

    /// <summary>The longest name between two <c>/</c> of a path Loadout Bay makes.</summary>
    public const int PathSegmentMaxBytes = 64;

    /// <summary>The longest name of a file or folder already on the console a path may name, in bytes, as PFS keeps them.</summary>
    public const int PathExistingNameMaxBytes = 255;

    /// <summary>
    /// The first PATH_WRITE chunk of a file is smaller than the rest, so that its request fits a Loadout Bay older
    /// than 0.12.0, which closes the connection on one over 64 KiB + 128; such a Bay then answers that it doesn't
    /// know the command, which tells Loadout that it needs a newer one.
    /// </summary>
    public const int PathFirstChunkMaxBytes = FileChunkMaxBytes + 128 - PathFieldsBytes - 4;

    /// <summary>
    /// The bytes of a chunk a memory card gets first, in a write of their own: the PS2's fileXio gives the card's driver what
    /// stands before the next 64-byte boundary of Loadout Bay's memory by itself, and Loadout Bay holds a chunk so that those
    /// are 56 (since 0.12.0-dev.235; before, a multiple of 8 that came out otherwise at each build).
    /// </summary>
    public const int CardFirstPieceBytes = 56;

    /// <summary>The most bytes of each write after it that a chunk makes on a memory card: fileXio's buffer.</summary>
    public const int CardPieceBytes = 16 * 1024;

    /// <summary>The longest name of a file PATH_WRITE makes, so its <c>.part</c> and <c>.bak</c> names are paths too.</summary>
    public const int PathWriteNameMaxBytes = 59;

    /// <summary>The guard's reason, NUL-padded, that a refusal (Never or Confirm) carries.</summary>
    public const int PathReasonBytes = 128;

    /// <summary>PATH_CLASS's reply: the class, then the reason.</summary>
    public const int PathClassReplyBytes = 4 + PathReasonBytes;

    /// <summary>One PATH_LIST entry: the name, the flags, the size, and when it was last changed.</summary>
    public const int PathEntryBytes = 80;

    public const int PathNameBytes = 68;

    /// <summary>A PATH_LIST entry flag: the entry is a folder.</summary>
    public const uint PathEntryFolder = 0x1;

    /// <summary>
    /// A PATH_LIST entry's flags carry its mode in their upper 16 bits on a memory card (since 0.12.0-dev.136):
    /// <see cref="BayPathEntry.Mode"/>.
    /// </summary>
    public const int PathEntryModeShift = 16;

    /// <summary>
    /// A PATH_LIST entry flag, with <see cref="PathFlagAllNames"/>: a name <see cref="IsPathName"/> doesn't take, which a
    /// path carries escaped (<see cref="EscapeName"/>, the name itself when it only ends in '.' or a space), and which
    /// Loadout Bay reads, renames away and deletes, but makes only on a memory card (<see cref="IsPath"/>).
    /// </summary>
    public const uint PathEntryOddName = 0x2;

    /// <summary>The most entries one PATH_LIST reply carries.</summary>
    public const int PathListPage = 512;

    /// <summary>
    /// A PATH_LIST entry's time counts seconds from here. The PS2's clock keeps Japan's time, and Loadout Bay
    /// takes its 9 hours off, so the times are UTC.
    /// </summary>
    public static readonly DateTime PathEpoch = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    // The devices whose paths start with a '/' after the device: the memory cards and the USB stick.
    private static readonly string[] OtherDevices = ["mc0:", "mc1:", "mass0:"];

    public const int RunTagBytes = 16;

    public const int ElfMaxBytes = 8 * 1024 * 1024;

    /// <summary>The longest file name in OPL's folders Loadout Bay accepts.</summary>
    public const int FileNameMaxBytes = 64;

    public const int FileNameBytes = 68;

    /// <summary>A file request's folder and name, before its own fields.</summary>
    public const int FileFieldsBytes = 4 + FileNameBytes;

    public const int FileEntryBytes = FileNameBytes + 4;

    /// <summary>The most bytes one FILE_READ or FILE_WRITE carries.</summary>
    public const int FileChunkMaxBytes = 64 * 1024;

    /// <summary>
    /// What Loadout asks for per FILE_READ and PATH_READ: the most one carries. Loadout asked for 16 KiB while in PCSX2 a
    /// reply of three full frames or more could wait 1.5 s of the PS2's time (250 ms at 6x), and every one of 16 KiB or more
    /// did: its emulated network adapter never raises TXDNV after a send, and ps2sdk's driver put the frame that didn't fit
    /// its 4 KiB transmit FIFO out only then or with the next frame, lwIP's retransmission. Loadout Bay 0.12.0 refills the
    /// FIFO at every event (ps2/third_party/ps2sdk-smap), so 64 KiB reads an 8 MB OPL card in under a second in PCSX2 at 6x,
    /// where 16 KiB took 128 s (both measured in PCSX2 at 6x). An older Loadout Bay is still slow in PCSX2, but no slower
    /// than with 16 KiB. A console's adapter raises TXDNV, so the wait shouldn't happen there.
    /// </summary>
    public const int FileReadChunkBytes = FileChunkMaxBytes;

    /// <summary>The most files one FILE_LIST reply carries.</summary>
    public const int FileListPage = 512;

    /// <summary>The last byte of an entry's name field holds the entry's flags.</summary>
    public const int EntryFlagsOffset = 39;

    /// <summary>The entry's header could not be read, so its zeros say nothing about the game.</summary>
    public const byte EntryFlagUnreadable = 0x1;

    public const int InstallBeginRequestBytes = 252;

    /// <summary>INSTALL_BEGIN flag: read the game back and compare it before the header is written.</summary>
    public const uint InstallFlagCheck = 0x1;

    /// <summary>The check takes one CRC-32C per MiB of the game.</summary>
    public const int CheckBlockBytes = 1024 * 1024;

    public const int InstallBeginReplyBytes = EntryNameBytes + 4;

    public const int InstallStatusReplyBytes = 24;

    /// <summary>
    /// A failed INSTALL_END's reply: the first MiB the check found different (0 when it found none), then 1 when
    /// Loadout Bay removed the game's partitions, as it does with every install that fails.
    /// </summary>
    public const int InstallEndFailureBytes = 8;

    public const int DiscIdBytes = 16;

    public const int StartupBytes = 60;

    public const int TitleBytes = 160;

    // PS2 newlib errno values, from sys/errno.h in the ps2dev toolchain.
    public const int StatusNotPermitted = -1;
    public const int StatusNotFound = -2;
    public const int StatusIo = -5;
    public const int StatusNotExecutable = -8;
    public const int StatusNoMemory = -12;
    public const int StatusBusy = -16;
    public const int StatusExists = -17;
    public const int StatusNoDevice = -19;
    public const int StatusInvalid = -22;

    /// <summary>The guard never allows this change (<c>EACCES</c>, Never); the reply carries its reason.</summary>
    public const int StatusAccessDenied = -13;

    /// <summary>PATH_RENAME's new path is in another folder (<c>EXDEV</c>).</summary>
    public const int StatusOtherFolder = -18;

    /// <summary>A folder has the name of the file to read or write (<c>EISDIR</c>).</summary>
    public const int StatusIsFolder = -21;

    /// <summary>A file to write has a name over 59 bytes, or a folder holds paths too long for PFS (<c>ENAMETOOLONG</c>).</summary>
    public const int StatusNameTooLong = -91;

    /// <summary>A path on a memory card or the USB stick, which Loadout Bay doesn't read or change yet (<c>ENOTSUP</c>).</summary>
    public const int StatusNotSupported = -134;

    /// <summary>
    /// OPL's <c>conf_hdd.cfg</c> names a partition Loadout Bay won't use, or a folder in a path is a file
    /// (<c>ENOTDIR</c>).
    /// </summary>
    public const int StatusBadOplPartition = -20;
    public const int StatusTooLarge = -27;
    public const int StatusNoSpace = -28;
    public const int StatusBrokenPipe = -32;
    public const int StatusCopyDiffers = -138;
    public const int StatusProtocol = -71;
    public const int StatusNotImplemented = -88;
    public const int StatusProtocolMismatch = -123;

    /// <summary>
    /// An install cancelled during its check (<c>ECANCELED</c>). To a PATH command: the guard allows the change
    /// only with the user's yes (Confirm), which the request didn't carry; the reply carries the reason.
    /// </summary>
    public const int StatusCancelled = -140;

    /// <summary>
    /// A change to a memory card whose slot had another card put in, or a card where there was none, since the
    /// connection's setup was found (<c>ESTALE</c>, since 0.12.0-dev.134): refused until the connection ends.
    /// </summary>
    public const int StatusStale = -133;

    /// <summary>Writes a request header for <paramref name="command"/> with a payload of <paramref name="payloadBytes"/>.</summary>
    public static void WriteHeader(Span<byte> header, uint command, int payloadBytes)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(header, Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..], command);
        BinaryPrimitives.WriteUInt32LittleEndian(header[8..], (uint)payloadBytes);
    }

    /// <summary>Reads a reply header: the status and the payload length that follows.</summary>
    public static (int Status, int PayloadBytes) ReadReplyHeader(ReadOnlySpan<byte> header)
    {
        if (BinaryPrimitives.ReadUInt32LittleEndian(header) != Magic)
        {
            throw new InvalidDataException("The reply did not come from Loadout Bay.");
        }

        var length = BinaryPrimitives.ReadUInt32LittleEndian(header[8..]);
        if (length > int.MaxValue)
        {
            throw new InvalidDataException("Loadout Bay announced a reply too large to read.");
        }

        return (BinaryPrimitives.ReadInt32LittleEndian(header[4..]), (int)length);
    }

    public static BayHello ReadHello(ReadOnlySpan<byte> payload)
    {
        if (payload.Length != HelloBaseBytes && payload.Length < HelloReplyBytes)
        {
            throw new InvalidDataException("Loadout Bay's greeting has the wrong size.");
        }

        return new BayHello(
            BinaryPrimitives.ReadUInt32LittleEndian(payload),
            Text(payload.Slice(8, VersionBytes)),
            (BinaryPrimitives.ReadUInt32LittleEndian(payload[4..]) & HelloFlagDisk) != 0,
            payload.Length >= HelloReplyBytes ? Text(payload.Slice(HelloBaseBytes, RunTagBytes)) : string.Empty);

        static string Text(ReadOnlySpan<byte> field)
        {
            var end = field.IndexOf((byte)0);
            return Encoding.UTF8.GetString(end >= 0 ? field[..end] : field);
        }
    }

    public static BayFreeSpace ReadFreeSpace(ReadOnlySpan<byte> payload)
    {
        if (payload.Length != FreeSpaceReplyBytes)
        {
            throw new InvalidDataException("Loadout Bay's free space reply has the wrong size.");
        }

        return new BayFreeSpace(
            BinaryPrimitives.ReadUInt64LittleEndian(payload),
            BinaryPrimitives.ReadUInt64LittleEndian(payload[8..]));
    }

    /// <summary>Reads one game entry: the partition name, then the raw HDLoader header.</summary>
    public static BayGame ReadGame(ReadOnlySpan<byte> entry)
    {
        if (entry.Length != EntryBytes)
        {
            throw new InvalidDataException("A game entry from Loadout Bay has the wrong size.");
        }

        var name = entry[..EntryNameBytes];
        var end = name.IndexOf((byte)0);
        var header = entry[EntryNameBytes..];
        var partition = Encoding.UTF8.GetString(end >= 0 ? name[..end] : name);
        // A header area of zeros, read without error, is where a copy that stopped early left off.
        var blank = (entry[EntryFlagsOffset] & EntryFlagUnreadable) == 0 && !header.ContainsAnyExcept((byte)0);
        return new BayGame(
            partition,
            HdlGameHeader.TryRead(header),
            blank && BayGame.DiscIdOfName(partition) is not null);
    }

    /// <summary>Reads a LIST_GAMES page: the total number of games and the entries in this page.</summary>
    public static (int Total, IReadOnlyList<BayGame> Games) ReadGamePage(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < ListReplyHeaderBytes)
        {
            throw new InvalidDataException("Loadout Bay's game list reply is too short.");
        }

        var total = BinaryPrimitives.ReadUInt32LittleEndian(payload);
        var count = BinaryPrimitives.ReadUInt32LittleEndian(payload[4..]);
        if (count > ListPageGames || total > int.MaxValue
            || payload.Length != ListReplyHeaderBytes + ((int)count * EntryBytes))
        {
            throw new InvalidDataException("Loadout Bay's game list reply has the wrong size.");
        }

        var games = new BayGame[count];
        for (var i = 0; i < games.Length; i++)
        {
            games[i] = ReadGame(payload.Slice(ListReplyHeaderBytes + (i * EntryBytes), EntryBytes));
        }

        return ((int)total, games);
    }

    /// <summary>The INSTALL_BEGIN payload for <paramref name="game"/>.</summary>
    public static byte[] WriteInstallBegin(BayInstallRequest game)
    {
        ArgumentNullException.ThrowIfNull(game);
        var payload = new byte[InstallBeginRequestBytes];
        WriteText(payload.AsSpan(0, DiscIdBytes - 1), game.DiscId);
        WriteText(payload.AsSpan(16, StartupBytes - 1), game.StartupFileName);
        WriteText(payload.AsSpan(76, TitleBytes), game.Title);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(236), game.Layer0Sectors);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(240), game.Layer1Sectors);
        payload[244] = game.DiscType;
        payload[245] = game.CompatibilityModeFlags;
        payload[246] = game.TransferType;
        payload[247] = game.TransferMode;
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(248), game.CheckCopy ? InstallFlagCheck : 0);
        return payload;
    }

    /// <summary>
    /// The UPDATE_GAME payload: the partition name, the title (at most 159 bytes, so it ends in a
    /// NUL), then the compatibility flags, the transfer type and mode, and the disc type.
    /// </summary>
    public static byte[] WriteUpdateGame(string partitionName, BayGameEdit edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        var payload = new byte[UpdateGameRequestBytes];
        WriteText(payload.AsSpan(0, EntryNameBytes - 1), partitionName);
        WriteText(payload.AsSpan(EntryNameBytes, TitleBytes - 1), edit.Title);
        var fields = payload.AsSpan(EntryNameBytes + TitleBytes);
        fields[0] = edit.CompatibilityModeFlags;
        fields[1] = edit.TransferType;
        fields[2] = edit.TransferMode;
        fields[3] = edit.DiscType;
        return payload;
    }

    public static BayInstallStart ReadInstallBegin(ReadOnlySpan<byte> payload)
    {
        if (payload.Length != InstallBeginReplyBytes)
        {
            throw new InvalidDataException("Loadout Bay's install reply has the wrong size.");
        }

        var name = payload[..EntryNameBytes];
        var end = name.IndexOf((byte)0);
        return new BayInstallStart(
            Encoding.UTF8.GetString(end >= 0 ? name[..end] : name),
            (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(payload[EntryNameBytes..]), int.MaxValue));
    }

    public static BayCheckStatus ReadCheckStatus(ReadOnlySpan<byte> payload)
    {
        if (payload.Length != CheckStatusReplyBytes)
        {
            throw new InvalidDataException("Loadout Bay's check status has the wrong size.");
        }

        return new BayCheckStatus(
            BinaryPrimitives.ReadUInt64LittleEndian(payload),
            BinaryPrimitives.ReadUInt64LittleEndian(payload[8..]),
            BinaryPrimitives.ReadUInt32LittleEndian(payload[16..]) != 0,
            BinaryPrimitives.ReadInt32LittleEndian(payload[20..]),
            BinaryPrimitives.ReadUInt32LittleEndian(payload[24..]),
            BinaryPrimitives.ReadUInt32LittleEndian(payload[28..]) != 0,
            BinaryPrimitives.ReadUInt32LittleEndian(payload[32..]) != 0);
    }

    public static BayInstallStatus ReadInstallStatus(ReadOnlySpan<byte> payload)
    {
        if (payload.Length != InstallStatusReplyBytes)
        {
            throw new InvalidDataException("Loadout Bay's install status has the wrong size.");
        }

        return new BayInstallStatus(
            BinaryPrimitives.ReadUInt64LittleEndian(payload),
            BinaryPrimitives.ReadUInt64LittleEndian(payload[8..]),
            BinaryPrimitives.ReadUInt64LittleEndian(payload[16..]));
    }

    // UTF-8, cut at a character boundary so the field never ends inside a character.
    private static void WriteText(Span<byte> field, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var length = Math.Min(bytes.Length, field.Length);
        while (length < bytes.Length && length > 0 && (bytes[length] & 0xC0) == 0x80)
        {
            length--;
        }

        bytes.AsSpan(0, length).CopyTo(field);
    }

    /// <summary>
    /// The fields every file request starts with: the folder, and the name, NUL-padded. A name
    /// Loadout Bay would refuse is refused here.
    /// </summary>
    public static byte[] WriteFileRequest(BayFolder folder, string name, int extraBytes)
    {
        if (!IsFileName(name))
        {
            throw new ArgumentException("A file name has 1 to 64 letters, digits, '_', '.' or '-'.", nameof(name));
        }

        var request = new byte[FileFieldsBytes + extraBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(request, (uint)folder);
        Encoding.ASCII.GetBytes(name).CopyTo(request, 4);
        return request;
    }

    /// <summary>True for a name Loadout Bay accepts in OPL's folders.</summary>
    public static bool IsFileName(string? name) =>
        !string.IsNullOrEmpty(name) && name.Length <= FileNameMaxBytes && name is not ("." or "..")
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-');

    /// <summary>Reads a FILE_LIST page: the total number of files and the files in this page.</summary>
    public static (int Total, IReadOnlyList<BayFile> Files) ReadFilePage(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 8)
        {
            throw new InvalidDataException("Loadout Bay's file list reply is too short.");
        }

        var total = BinaryPrimitives.ReadUInt32LittleEndian(payload);
        var count = BinaryPrimitives.ReadUInt32LittleEndian(payload[4..]);
        if (count > FileListPage || total > int.MaxValue || payload.Length != 8 + ((int)count * FileEntryBytes))
        {
            throw new InvalidDataException("Loadout Bay's file list reply has the wrong size.");
        }

        var files = new BayFile[count];
        for (var i = 0; i < files.Length; i++)
        {
            var entry = payload.Slice(8 + (i * FileEntryBytes), FileEntryBytes);
            var name = entry[..FileNameBytes];
            var end = name.IndexOf((byte)0);
            files[i] = new BayFile(
                Encoding.ASCII.GetString(end >= 0 ? name[..end] : name),
                BinaryPrimitives.ReadUInt32LittleEndian(entry[FileNameBytes..]));
        }

        return ((int)total, files);
    }

    /// <summary>
    /// The fields every PATH request starts with: the flags (<see cref="PathFlagConfirmed"/> when the user said
    /// yes) and the path, NUL-padded, then <paramref name="extraBytes"/> for the command's own fields. A path
    /// Loadout Bay would refuse is refused here.
    /// </summary>
    public static byte[] WritePathRequest(string path, bool confirmed, int extraBytes)
    {
        if (!IsPath(path))
        {
            throw new ArgumentException(
                "A path is hdd0:<partition>/<path>, mc0:/<path>, mc1:/<path> or mass0:/<path>, at most 255 bytes, each name in it letters, digits, spaces, '_', '.', '-', '+', '(' or ')' and any other byte as %XX, never '.' or '..', and off a memory card never ending in '.' or a space.",
                nameof(path));
        }

        var request = new byte[PathFieldsBytes + extraBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(request, confirmed ? PathFlagConfirmed : 0);
        Encoding.ASCII.GetBytes(path).CopyTo(request, 4);
        return request;
    }

    /// <summary>
    /// True for a path Loadout Bay takes, as its guard parses one: <c>hdd0:&lt;partition&gt;</c> (a name of at most 32
    /// bytes, without a ',') with an optional <c>/&lt;path&gt;</c>, or <c>mc0:/</c>, <c>mc1:/</c> or <c>mass0:/</c> and a path; the
    /// device in any case, empty names (<c>//</c>, a trailing <c>/</c>) skipped, at most 255 bytes in all. Each name is
    /// in the wire form of a name already on the console (<see cref="EscapeName"/>): the characters
    /// <see cref="IsPathName"/> takes and any other byte as <c>%XX</c>, 1 to 255 bytes once decoded, with no NUL or
    /// <c>/</c>, never '.' or '..', and never ending in '.' or a space but on a memory card, whose driver keeps such names
    /// (GTA III's saves have them) where a USB stick's FAT drops their ends (Loadout Bay takes them since 0.12.0-dev.142, and
    /// an older one answers <see cref="StatusInvalid"/>), though not a name of nothing but dots and spaces, which would be
    /// '.' or '..', or no name, if the card's driver dropped them; on a memory card or the USB stick also with none of
    /// <c>? * " &lt; &gt; | \</c> and no byte below 0x20, and on the USB stick no <c>:</c>, which a memory card's driver
    /// keeps inside a name, as games make such files (Loadout Bay takes it there since 0.12.0-dev.234, and an older one
    /// answers <see cref="StatusInvalid"/>). A name Loadout Bay makes (the last one of a write, a new
    /// folder or a new name) keeps to <see cref="IsPathName"/>, and Loadout Bay answers any other
    /// <see cref="StatusInvalid"/>; but on a memory card (since 0.12.0-dev.137) a new folder's name, and a file's written
    /// with <see cref="PathFlagNewCardFile"/>, may be any name of 1 to 31 bytes the card's rules above allow, as real saves
    /// have such names.
    /// </summary>
    public static bool IsPath(string? path)
    {
        if (string.IsNullOrEmpty(path) || path.Length > PathMaxBytes || !path.All(char.IsAscii))
        {
            return false;
        }

        string rest;
        var cardOrStick = !path.StartsWith("hdd0:", StringComparison.OrdinalIgnoreCase);
        var card = false;
        if (!cardOrStick)
        {
            rest = path["hdd0:".Length..];
            var slash = rest.IndexOf('/', StringComparison.Ordinal);
            var partition = slash < 0 ? rest : rest[..slash];
            // The disk's driver reads a ',' in a partition's name as the start of its password: another partition's name.
            if (!IsWireName(partition, cardOrStick: false, card: false, PartitionNameMaxBytes) || UnescapeName(partition).Contains(',', StringComparison.Ordinal))
            {
                return false;
            }

            rest = slash < 0 ? string.Empty : rest[(slash + 1)..];
        }
        else
        {
            var device = Array.Find(OtherDevices, prefix => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            if (device is null || path.Length == device.Length || path[device.Length] != '/')
            {
                return false;
            }

            card = device.StartsWith("mc", StringComparison.Ordinal);
            rest = path[(device.Length + 1)..];
        }

        return rest.Split('/').All(name => name.Length == 0 || IsWireName(name, cardOrStick, card, PathExistingNameMaxBytes));
    }

    /// <summary>
    /// True for a name between two <c>/</c> of a path Loadout Bay makes: 1 to 64 letters, digits, spaces, '_', '.', '-',
    /// '+', '(' or ')', not ending in '.' or a space (a USB stick's FAT drops them, so <c>RESCUE.ELF.</c> would make
    /// <c>RESCUE.ELF</c>), which also leaves out '.' and '..'. Its wire form is itself.
    /// </summary>
    public static bool IsPathName(string? name) =>
        !string.IsNullOrEmpty(name) && name.Length <= PathSegmentMaxBytes && name[^1] is not ('.' or ' ') && name.All(IsNameChar);

    /// <summary>
    /// A name on the console, its bytes one character each (Latin-1), in the wire form a path carries it in: every byte
    /// but letters, digits, space and <c>_ . - + ( )</c>, and <c>%</c> itself, as <c>%XX</c> with upper-case hex. A name
    /// <see cref="IsPathName"/> takes is itself. Throws <see cref="ArgumentException"/> for a character past U+00FF.
    /// </summary>
    public static string EscapeName(string latin1Name)
    {
        ArgumentNullException.ThrowIfNull(latin1Name);
        var wire = new StringBuilder(latin1Name.Length);
        foreach (var c in latin1Name)
        {
            if (c > '\u00FF')
            {
                throw new ArgumentException("A name on the console holds its bytes one character each, U+0000 to U+00FF.", nameof(latin1Name));
            }

            if (IsNameChar(c))
            {
                wire.Append(c);
            }
            else
            {
                wire.Append('%').Append(((int)c).ToString("X2", CultureInfo.InvariantCulture));
            }
        }

        return wire.ToString();
    }

    /// <summary>
    /// A name's bytes, one character each (Latin-1), from its wire form (<see cref="EscapeName"/>): each <c>%XX</c>, in
    /// either case, is that byte. Throws <see cref="FormatException"/> for a <c>%</c> without two hex digits after it, or
    /// for a character past U+00FF.
    /// </summary>
    public static string UnescapeName(string segment)
    {
        ArgumentNullException.ThrowIfNull(segment);
        var name = new StringBuilder(segment.Length);
        for (var i = 0; i < segment.Length; i++)
        {
            var c = segment[i];
            if (c == '%')
            {
                if (i + 2 >= segment.Length || !char.IsAsciiHexDigit(segment[i + 1]) || !char.IsAsciiHexDigit(segment[i + 2]))
                {
                    throw new FormatException("A '%' in a name's wire form is followed by two hex digits: \"" + segment + "\".");
                }

                c = (char)byte.Parse(segment.AsSpan(i + 1, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
                i += 2;
            }
            else if (c > '\u00FF')
            {
                throw new FormatException("A name's wire form holds no character past U+00FF: \"" + segment + "\".");
            }

            name.Append(c);
        }

        return name.ToString();
    }

    /// <summary>
    /// What a person reads for a name on the console, its bytes one character each (Latin-1): the bytes as UTF-8 when
    /// they are valid UTF-8, as PCs and newer PS2 programs write names, else as Latin-1.
    /// </summary>
    public static string NameText(string latin1Name)
    {
        var bytes = Encoding.Latin1.GetBytes(latin1Name);
        return System.Text.Unicode.Utf8.IsValid(bytes) ? Encoding.UTF8.GetString(bytes) : latin1Name;
    }

    // The characters a name keeps as they are in a path: letters, digits, space and _ . - + ( ).
    private static bool IsNameChar(char c) => char.IsAsciiLetterOrDigit(c) || c is ' ' or '_' or '.' or '-' or '+' or '(' or ')';

    // A name in the wire form of an existing one, as Loadout Bay's guard_decode takes it (IsPath).
    private static bool IsWireName(string segment, bool cardOrStick, bool card, int maxBytes)
    {
        for (var i = 0; i < segment.Length; i++)
        {
            if (segment[i] == '%')
            {
                i += 2;
            }
            else if (!IsNameChar(segment[i]))
            {
                return false;
            }
        }

        string name;
        try
        {
            name = UnescapeName(segment);
        }
        catch (FormatException)
        {
            return false;
        }

        // A memory card keeps the dots and spaces a name ends in, which the stick's FAT drops; but a name of nothing else
        // would be "." or "..", or no name, if the card's driver dropped them. A memory card's and the stick's drivers read
        // the characters below as patterns, or refuse them; a ':' only the stick refuses, as a card's driver keeps it inside
        // a name (games make such files) and finds the device by the path's first ':'.
        return name.Length is > 0 && name.Length <= maxBytes && !name.All(c => c is '.' or ' ') && (card || name[^1] is not ('.' or ' '))
            && !name.Contains('\0', StringComparison.Ordinal)
            && !name.Contains('/', StringComparison.Ordinal)
            && (!cardOrStick || !name.Any(c => c < ' ' || c is '?' or '*' or '"' or '<' or '>' or '|' or '\\' || (c == ':' && !card)));
    }

    /// <summary>
    /// Reads a PATH_LIST page: the folder's number of entries and the entries in this page, each name its bytes one
    /// character each (Latin-1) with its wire form (<see cref="EscapeName"/>).
    /// </summary>
    public static (int Total, IReadOnlyList<BayPathEntry> Entries) ReadPathPage(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 8)
        {
            throw new InvalidDataException("Loadout Bay's folder list reply is too short.");
        }

        var total = BinaryPrimitives.ReadUInt32LittleEndian(payload);
        var count = BinaryPrimitives.ReadUInt32LittleEndian(payload[4..]);
        if (count > PathListPage || total > int.MaxValue || payload.Length != 8 + ((int)count * PathEntryBytes))
        {
            throw new InvalidDataException("Loadout Bay's folder list reply has the wrong size.");
        }

        var entries = new BayPathEntry[count];
        for (var i = 0; i < entries.Length; i++)
        {
            var entry = payload.Slice(8 + (i * PathEntryBytes), PathEntryBytes);
            var field = entry[..PathNameBytes];
            var end = field.IndexOf((byte)0);
            var name = Encoding.Latin1.GetString(end >= 0 ? field[..end] : field);
            var flags = BinaryPrimitives.ReadUInt32LittleEndian(entry[PathNameBytes..]);
            var seconds = BinaryPrimitives.ReadUInt32LittleEndian(entry[(PathNameBytes + 8)..]);
            entries[i] = new BayPathEntry(
                name,
                (flags & PathEntryFolder) != 0,
                BinaryPrimitives.ReadUInt32LittleEndian(entry[(PathNameBytes + 4)..]),
                seconds == 0 ? null : PathEpoch.AddSeconds(seconds))
            {
                Wire = EscapeName(name),
                OddName = (flags & PathEntryOddName) != 0,
                Mode = (ushort)(flags >> PathEntryModeShift),
            };
        }

        return ((int)total, entries);
    }

    /// <summary>Reads PATH_CLASS's reply: the class a write of the path gets, and the guard's reason (empty for Free).</summary>
    public static (BayPathClass Class, string Reason) ReadPathClass(ReadOnlySpan<byte> payload)
    {
        var pathClass = payload.Length == PathClassReplyBytes ? BinaryPrimitives.ReadUInt32LittleEndian(payload) : uint.MaxValue;
        if (pathClass > (uint)BayPathClass.Never)
        {
            throw new InvalidDataException("Loadout Bay's answer about a path's class has the wrong form.");
        }

        return ((BayPathClass)pathClass, NulText(payload[4..]));
    }

    /// <summary>Reads PATH_TREE's reply (<see cref="PathTreeReplyBytes"/>): the count so far.</summary>
    public static BayTreeCount ReadPathTree(ReadOnlySpan<byte> payload)
    {
        if (payload.Length != PathTreeReplyBytes)
        {
            throw new InvalidDataException("Loadout Bay's count of a folder has the wrong size.");
        }

        var files = BinaryPrimitives.ReadUInt64LittleEndian(payload);
        var folders = BinaryPrimitives.ReadUInt64LittleEndian(payload[8..]);
        var bytes = BinaryPrimitives.ReadUInt64LittleEndian(payload[16..]);
        var leftOut = BinaryPrimitives.ReadUInt32LittleEndian(payload[24..]);
        var bigFiles = BinaryPrimitives.ReadUInt32LittleEndian(payload[28..]);
        var done = BinaryPrimitives.ReadUInt32LittleEndian(payload[32..]);
        var pathClass = BinaryPrimitives.ReadUInt32LittleEndian(payload[36..]);
        if (files > long.MaxValue || folders > long.MaxValue || bytes > long.MaxValue || leftOut > int.MaxValue
            || bigFiles > int.MaxValue || done > 1 || pathClass > (uint)BayPathClass.Never)
        {
            throw new InvalidDataException("Loadout Bay's count of a folder has the wrong form.");
        }

        var firstBig = NulText(payload.Slice(40 + PathReasonBytes, PathFieldBytes));
        return new BayTreeCount(
            (long)files,
            (long)folders,
            (long)bytes,
            (int)leftOut,
            (int)bigFiles,
            firstBig.Length > 0 ? firstBig : null,
            (BayPathClass)pathClass,
            NulText(payload.Slice(40, PathReasonBytes)),
            done == 1);
    }

    /// <summary>
    /// Reads CARD_INFO's reply (<see cref="CardInfoReplyBytes"/>): slot 1's card, then slot 2's. A kind this Loadout doesn't
    /// know is <see cref="BayCardKind.Other"/>, a card it can't use, and flag bits it doesn't know are left alone.
    /// </summary>
    public static IReadOnlyList<BayCardSlot> ReadCardInfo(ReadOnlySpan<byte> payload)
    {
        if (payload.Length != CardInfoReplyBytes)
        {
            throw new InvalidDataException("Loadout Bay's answer about the memory cards has the wrong size.");
        }

        var slots = new BayCardSlot[2];
        for (var i = 0; i < slots.Length; i++)
        {
            var slot = payload.Slice(i * 16, 16);
            var kind = BinaryPrimitives.ReadUInt32LittleEndian(slot);
            var freeKb = BinaryPrimitives.ReadUInt32LittleEndian(slot[4..]);
            var sizeKb = BinaryPrimitives.ReadUInt32LittleEndian(slot[8..]);
            if (freeKb > int.MaxValue || sizeKb > int.MaxValue)
            {
                throw new InvalidDataException("Loadout Bay's answer about the memory cards has the wrong form.");
            }

            slots[i] = new BayCardSlot(
                kind <= (uint)BayCardKind.Other ? (BayCardKind)kind : BayCardKind.Other,
                (int)freeKb,
                (int)sizeKb,
                (BinaryPrimitives.ReadUInt32LittleEndian(slot[12..]) & CardFlagSwapped) != 0);
        }

        return slots;
    }

    /// <summary>CARD_FORMAT's request for slot 0 (memory card 1) or 1, with the user's yes when <paramref name="confirmed"/>.</summary>
    public static byte[] WriteCardFormatRequest(int slot, bool confirmed)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(slot);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(slot, 1);
        var request = new byte[CardFormatRequestBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(request, confirmed ? PathFlagConfirmed : 0);
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(4), (uint)slot);
        return request;
    }

    /// <summary>The text of a NUL-padded field, up to its first NUL.</summary>
    public static string NulText(ReadOnlySpan<byte> field)
    {
        var end = field.IndexOf((byte)0);
        return Encoding.UTF8.GetString(end >= 0 ? field[..end] : field);
    }

    /// <summary>What a negative status means, in a sentence for the user.</summary>
    public static string DescribeStatus(int status) => status switch
    {
        StatusNotPermitted => "That partition holds a game header, or is not named like a game, so Loadout Bay left it alone.",
        StatusNotFound => "Loadout Bay found no game partition with that name.",
        StatusIo => "The PS2's hard disk driver reported an error.",
        StatusBusy => "Loadout Bay is already installing a game.",
        StatusExists => "A game with this disc ID, or a partition with this name, is already on the PS2's hard disk.",
        StatusNoDevice => "Loadout Bay found no usable hard disk.",
        StatusInvalid => "Loadout Bay did not understand the request.",
        StatusTooLarge => "There isn't room in the PS2's part of this disk for this game.",
        StatusNoSpace => "The game does not fit in the free space on the PS2's hard disk.",
        StatusBrokenPipe => "The game's data stopped before the last sector arrived, so it was not installed.",
        StatusCopyDiffers => "The check found that the copy on the PS2 differs from the image, so the game was not installed.",
        StatusProtocol => "Loadout Bay expected a greeting first.",
        StatusNotImplemented => "This Loadout Bay does not know that command. Update Loadout Bay.",
        StatusProtocolMismatch => "Loadout and Loadout Bay speak different protocol versions.",
        StatusAccessDenied => "Loadout Bay never makes this change, so that the PS2 keeps starting.",
        StatusOtherFolder => "Loadout Bay renames a file or folder only within its folder.",
        StatusIsFolder => "That is a folder, not a file.",
        StatusNameTooLong => "A name is too long for the PS2: a file Loadout Bay writes has at most 59 letters in its name.",
        StatusNotSupported => "This Loadout Bay reads and changes files only on the PS2's hard disk, not on memory cards or a USB stick.",
        StatusStale => "A memory card changed since Loadout read it, so Loadout Bay left it as it was.",
        _ => "Loadout Bay failed with error " + status.ToString(CultureInfo.InvariantCulture) + ".",
    };
}

/// <summary>
/// A game to install: what INSTALL_BEGIN tells Loadout Bay. Sectors are 2048 bytes; layer 1 is
/// empty except on a DVD9. The transfer defaults are HDLGameInstaller's (UDMA mode 4).
/// </summary>
public sealed record BayInstallRequest(
    string DiscId,
    string StartupFileName,
    string Title,
    uint Layer0Sectors,
    uint Layer1Sectors,
    byte DiscType,
    byte CompatibilityModeFlags = 0,
    byte TransferType = 0x40,
    byte TransferMode = 4,
    bool CheckCopy = false)
{
    public long TotalBytes => ((long)Layer0Sectors + Layer1Sectors) * 2048;
}

/// <summary>The folders in OPL's partition that Loadout Bay reads and writes.</summary>
public enum BayFolder : uint
{
    /// <summary>Artwork: <c>ART/&lt;startup&gt;_&lt;kind&gt;.png</c>.</summary>
    Art = 0,

    /// <summary>Per-game settings: <c>CFG/&lt;startup&gt;.cfg</c>.</summary>
    Cfg = 1,

    /// <summary>
    /// Virtual memory cards: <c>VMC/&lt;name&gt;.bin</c>. Loadout Bay never replaces a card on a
    /// commit; replacing one takes a delete first.
    /// </summary>
    Vmc = 2,

    /// <summary>
    /// Loadout Bay as an OPL app: <c>APPS/Loadout-Bay</c>, with the ELF and the <c>title.cfg</c> that
    /// lists it in OPL's Apps menu.
    /// </summary>
    App = 3,
}

/// <summary>A file in one of OPL's folders, with its size in bytes.</summary>
public sealed record BayFile(string Name, uint Size);

/// <summary>How Loadout Bay's never-brick guard judges a change to a path.</summary>
public enum BayPathClass
{
    /// <summary>Allowed.</summary>
    Free = 0,

    /// <summary>Allowed only with the user's yes, as a launcher or OPL may depend on it; the old file is kept as a backup.</summary>
    Confirm = 1,

    /// <summary>Never allowed: changing it could stop the PS2 from starting.</summary>
    Never = 2,
}

/// <summary>
/// What PATH_TREE has counted under a path so far (<see cref="LoadoutBayClient.CountTreeAsync"/>): the files, folders and
/// bytes Loadout can name, the names left out (outside the rules a path keeps for a name on the console, or in a path too
/// long once escaped, with everything in such a folder), the files of 4 GiB or more (counted in the files and bytes too)
/// with the first one's path in the wire form, and the class a delete of the path gets with the guard's reason (empty for
/// Free). <see cref="Done"/> is true once the count is whole.
/// </summary>
public sealed record BayTreeCount(
    long Files, long Folders, long Bytes, int LeftOut, int BigFiles, string? FirstBig, BayPathClass DeleteClass, string Reason, bool Done);

/// <summary>What is in a memory card slot, as CARD_INFO tells it.</summary>
public enum BayCardKind
{
    None = 0,

    /// <summary>A formatted PS2 memory card.</summary>
    Ps2 = 1,

    /// <summary>A PS2 memory card that isn't formatted.</summary>
    Ps2Unformatted = 2,

    /// <summary>A PlayStation memory card, which Loadout Bay doesn't read or change.</summary>
    PlayStation = 3,

    /// <summary>Another kind of card, such as a PocketStation, which Loadout Bay doesn't read or change.</summary>
    Other = 4,
}

/// <summary>
/// A memory card slot (<see cref="LoadoutBayClient.GetCardInfoAsync"/>): the card's kind, its free room in KB (0 but on a
/// formatted PS2 card), its size in KB (0 when Loadout Bay can't tell it, as the PS2's own card driver doesn't), and
/// whether another card was put in, or a card where there was none, since the connection's setup was found: then Loadout
/// Bay changes nothing on it until the connection ends.
/// </summary>
public sealed record BayCardSlot(BayCardKind Kind, int FreeKb, int SizeKb, bool Swapped);

/// <summary>
/// A file or folder in a folder on the console. <see cref="Name"/> holds the name's bytes one character each (Latin-1;
/// <see cref="BayWire.NameText"/> is what a person reads). <see cref="Size"/> is 0xFFFFFFFF for a file of 4 GiB or more;
/// <see cref="Modified"/> is in UTC, or null when Loadout Bay doesn't know it.
/// </summary>
public sealed record BayPathEntry(string Name, bool IsFolder, uint Size, DateTime? Modified)
{
    /// <summary>The name as a path carries it (<see cref="BayWire.EscapeName"/>): <see cref="Name"/> itself for a name <see cref="BayWire.IsPathName"/> takes.</summary>
    public string Wire { get; init; } = Name;

    /// <summary>
    /// True for a name <see cref="BayWire.IsPathName"/> doesn't take, which only a listing with all names gives
    /// (<see cref="BayWire.PathFlagAllNames"/>): Loadout Bay reads, renames away and deletes it, but makes such a name only
    /// on a memory card (<see cref="BayWire.IsPath"/>).
    /// </summary>
    public bool OddName { get; init; }

    /// <summary>
    /// The entry's mode bits as a memory card keeps them, such as 0x8427 for a save's folder (Loadout Bay 0.12.0-dev.136 and
    /// later); 0 when Loadout Bay doesn't give them, as off a memory card.
    /// </summary>
    public ushort Mode { get; init; }
}

/// <summary>
/// A launcher's settings file Loadout Bay found on the console. <see cref="Kind"/> is <c>fmcb</c> (FreeMcBoot's,
/// Free HDBoot's and OSDMenu's <c>.CNF</c>), <c>ps2bbl</c> (PS2BBL's <c>.INI</c>), <c>osdmbr</c> (OSDMenu's
/// <c>OSDMBR.CNF</c>) or <c>funtuna</c>; <see cref="ConfigPath"/> is its path.
/// </summary>
public sealed record BayLauncher(string Kind, string ConfigPath);

/// <summary>
/// A file a launcher starts (<see cref="TargetPath"/>, one of <see cref="BayConsoleInfo.LaunchPaths"/>) and a launcher's
/// settings file that names it (<see cref="ConfigPath"/>, one of <see cref="BayConsoleInfo.Launchers"/>). A file two
/// settings files name comes in two of these.
/// </summary>
public sealed record BayLaunchBy(string ConfigPath, string TargetPath);

/// <summary>
/// How the console starts, as Loadout Bay found it at the first PATH command of a connection: the BIOS's ROMVER
/// (such as <c>0160EC20020319</c>), whether the PS2 starts from its hard disk (null when Loadout Bay can't tell),
/// OPL's partition and its free bytes, whether the disk is APA-Jail (PSBBN Definitive's layout) and where new
/// partitions must end on it, the launchers' settings files and the files they start. Paths are in the PATH commands'
/// form.
/// </summary>
public sealed record BayConsoleInfo(
    string RomVersion,
    bool? HardDiskBoot,
    string OplPartition,
    long OplFreeBytes,
    bool ApaJail,
    IReadOnlyList<BayLauncher> Launchers,
    IReadOnlyList<string> LaunchPaths)
{
    /// <summary>
    /// Files and folders that show how the PS2 starts but hold no settings: the boot files of Free HDBoot,
    /// HDD-OSD, HOSDMenu, PSBBN and SoftDev2, a memory card's system-update and icon-exploit folders, and
    /// FreeMcBoot's multi-install records.
    /// </summary>
    public IReadOnlyList<string> Markers { get; init; } = [];

    /// <summary>
    /// True when Loadout Bay couldn't read a launcher's settings file, so any ELF or IRX might be one the PS2 starts
    /// (Loadout Bay then asks a yes for each). False when it read them all, and from a Loadout Bay before
    /// 0.12.0-dev.37, which doesn't say.
    /// </summary>
    public bool ConfigUnparsed { get; init; }

    /// <summary>
    /// Which launcher's settings file names each of <see cref="LaunchPaths"/>. Empty from a Loadout Bay before
    /// 0.12.0-dev.43, which doesn't say, and when the pairs didn't fit in CONSOLE_INFO's text: Loadout then counts every
    /// launcher found for each file.
    /// </summary>
    public IReadOnlyList<BayLaunchBy> LaunchBy { get; init; } = [];

    /// <summary>
    /// The file Loadout Bay was started from, such as <c>hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf</c> or
    /// <c>mass0:/loadout-bay.elf</c>; a Loadout Bay that Loadout sent and that runs from memory tells the file of the copy
    /// that started it. Null when Loadout Bay can't tell (a disc, a PC), and from one before 0.12.0-dev.43.
    /// </summary>
    public string? BayPath { get; init; }

    /// <summary>
    /// Where new partitions must end on the hard disk, and why (Loadout Bay refuses a game that would end past it); null
    /// when they may go anywhere, and from a Loadout Bay before 0.12.0-dev.62, which doesn't say.
    /// </summary>
    public BayDiskLimit? Limit { get; init; }

    /// <summary>
    /// True when Loadout Bay told where new partitions must end, a limit or none (<c>apa_limit</c>, since 0.12.0-dev.62);
    /// false when it didn't say, so <see cref="Limit"/> being null tells nothing.
    /// </summary>
    public bool LimitTold { get; init; }

    /// <summary>
    /// The SHA-256 of the console's ID (<c>console_id=</c>, the drive controller's i.LINK ID or the network adapter's MAC), in
    /// lower-case hex: what tells one PS2 from another. The ID itself is kept nowhere. Null when Loadout Bay doesn't give it,
    /// as one before 0.12.0-dev.136 doesn't.
    /// </summary>
    public string? ConsoleKey { get; init; }

    /// <summary>
    /// When Loadout Bay started, by the PS2's clock (<c>bay_started=</c>), to be compared only with another of these: a
    /// different one means Loadout Bay was started again since. Null when Loadout Bay doesn't give it.
    /// </summary>
    public string? BayStarted { get; init; }

    /// <summary>
    /// Reads CONSOLE_INFO's text: <c>key=value</c> lines. Keys it doesn't know, and lines without a <c>=</c>, are
    /// left out, so a newer Loadout Bay can add keys. The console's ID is hashed at once (<see cref="ConsoleKey"/>).
    /// </summary>
    public static BayConsoleInfo Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var romVersion = string.Empty;
        bool? hardDiskBoot = null;
        var oplPartition = string.Empty;
        long oplFree = 0;
        var apaJail = false;
        ulong apaLimit = 0;
        var limitTold = false;
        var pastLimit = false;
        var configUnparsed = false;
        string? bayPath = null;
        string? consoleKey = null;
        string? bayStarted = null;
        var launchers = new List<BayLauncher>();
        var launchPaths = new List<string>();
        var launchBy = new List<BayLaunchBy>();
        var markers = new List<string>();
        foreach (var line in text.Split('\n'))
        {
            var equals = line.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0)
            {
                continue;
            }

            var value = line[(equals + 1)..].TrimEnd('\r');
            switch (line[..equals])
            {
                case "romver":
                    romVersion = value;
                    break;
                case "hdd_boot":
                    hardDiskBoot = value switch { "1" => true, "0" => false, _ => null };
                    break;
                case "opl_partition":
                    oplPartition = value;
                    break;
                case "opl_free":
                    oplFree = ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var free)
                        ? (long)Math.Min(free, (ulong)long.MaxValue)
                        : 0;
                    break;
                case "apa_jail":
                    apaJail = value == "1";
                    break;
                case "apa_limit":
                    limitTold = ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var limit);
                    apaLimit = limitTold ? limit : 0;
                    break;
                case "apa_past_limit":
                    pastLimit = value == "1";
                    break;
                case "config_unparsed":
                    configUnparsed = value == "1";
                    break;
                case "bay":
                    bayPath = value.Length > 0 ? value : null;
                    break;
                case "console_id":
                    consoleKey = value.Length > 0 ? Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value))) : null;
                    break;
                case "bay_started":
                    bayStarted = value.Length > 0 ? value : null;
                    break;
                case "launcher" when value.IndexOf('|', StringComparison.Ordinal) is > 0 and var bar:
                    launchers.Add(new BayLauncher(value[..bar], value[(bar + 1)..]));
                    break;
                case "launch":
                    launchPaths.Add(value);
                    break;
                case "launch_by" when value.IndexOf('|', StringComparison.Ordinal) is > 0 and var bar:
                    launchBy.Add(new BayLaunchBy(value[..bar], value[(bar + 1)..]));
                    break;
                case "marker":
                    markers.Add(value);
                    break;
            }
        }

        return new BayConsoleInfo(romVersion, hardDiskBoot, oplPartition, oplFree, apaJail, launchers, launchPaths)
        {
            Markers = markers,
            ConfigUnparsed = configUnparsed,
            LaunchBy = launchBy,
            BayPath = bayPath,
            ConsoleKey = consoleKey,
            BayStarted = bayStarted,
            Limit = apaLimit == 0 ? null : new BayDiskLimit(apaLimit, Sony: !apaJail && apaLimit == BayDiskLimit.SonySectors, pastLimit),
            LimitTold = limitTold,
        };
    }
}

/// <summary>
/// Where new partitions must end on the PS2's hard disk (<see cref="Sectors"/>, 512 bytes each), as Loadout Bay finds it:
/// within an APA-Jail disk's APA area (PSBBN Definitive's layout), or within the first 128 GB (<see cref="Sony"/>) on a
/// disk that Sony's HDD Browser or the original PSBBN reads, as their driver can't reach further and they freeze once a
/// partition lies past it. <see cref="PartitionsPast"/> is true when a partition already ends past it, as Loadout 0.11
/// or another tool could have put it there. A PSBBN Definitive disk is told in APA-Jail's words, as the PS2's part of
/// it is what PSBBN reads.
/// </summary>
public sealed record BayDiskLimit(ulong Sectors, bool Sony, bool PartitionsPast)
{
    /// <summary>128 GiB in 512-byte sectors: the most Sony's 28-bit hard disk driver reaches.</summary>
    public const ulong SonySectors = 268435456;

    /// <summary>
    /// The limit Loadout Bay told, as it holds on the disk whose space FREE_SPACE gave: null when it lies past the disk's
    /// end, where nothing can go. FREE_SPACE's total is at most the limit, so it is below it only on a smaller disk:
    /// Loadout Bay 0.12.0-dev.62 to dev.67 told the 128 GB line on Sony's 40 GB disk too.
    /// </summary>
    public static BayDiskLimit? OnDisk(BayDiskLimit? limit, BayFreeSpace space)
    {
        ArgumentNullException.ThrowIfNull(space);
        return limit is not null && limit.Sectors > space.TotalSectors ? null : limit;
    }

    /// <summary>Why Loadout Bay refused a game (<see cref="BayWire.StatusTooLarge"/>), in a sentence for the user.</summary>
    public string TooLarge => Sony
        ? "There isn't room for this game in the first 128 GB of this disk, the part Sony's HDD Browser can read."
        : BayWire.DescribeStatus(BayWire.StatusTooLarge);

    /// <summary>Why the free space counts only part of the disk, for the line that tells it.</summary>
    public string SpaceNote => Sony
        ? "games go only in the first 128 GB of this disk, the part Sony's HDD Browser can read"
        : "games go only in the PS2's part of this disk";

    /// <summary>What Loadout tells once when partitions already end past the limit; null when none does.</summary>
    public string? PastNotice => !PartitionsPast ? null
        : Sony ? "Some partitions on this disk end past its first 128 GB, the part Sony's HDD Browser can read, so it may stop when it lists them. Loadout leaves them where they are, and puts new games in the first 128 GB."
        : "Some partitions on this disk end past the PS2's part of it. Loadout leaves them where they are, and puts new games in the PS2's part.";
}

/// <summary>
/// What UPDATE_GAME writes into a game's header. Loadout Bay keeps every other byte, including the
/// HDL compatibility flags.
/// </summary>
public sealed record BayGameEdit(string Title, byte CompatibilityModeFlags, byte TransferType, byte TransferMode, byte DiscType)
{
    /// <summary>The header's current values, to change only what the user changed.</summary>
    public static BayGameEdit Of(HdlGameHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);
        return new BayGameEdit(header.Title, header.CompatibilityModeFlags, header.TransferType, header.TransferMode, (byte)header.DiscType);
    }
}

/// <summary>Loadout Bay's answer to INSTALL_BEGIN: the new partition and how many parts it has.</summary>
public sealed record BayInstallStart(string PartitionName, int Parts)
{
    /// <summary>The check was skipped on request, so the game is installed without the rest of it.</summary>
    public bool CheckSkipped { get; init; }
}

/// <summary>
/// How far an install is: the game's size, the bytes Loadout Bay received, and the bytes on its
/// disk. <see cref="Checking"/> is set once every byte is sent and Loadout Bay is reading the game back.
/// </summary>
public sealed record BayInstallStatus(ulong TotalBytes, ulong ReceivedBytes, ulong WrittenBytes, bool Checking = false)
{
    /// <summary>
    /// While checking, the bytes Loadout Bay has read back, or null when it doesn't say (one older than 0.11.0);
    /// only then can the check be skipped.
    /// </summary>
    public ulong? CheckedBytes { get; init; }
}

/// <summary>
/// Loadout Bay's answer to CHECK_STATUS and CHECK_STOP: the game's size, the bytes checked, and once
/// <see cref="Ended"/>, how the install ended: INSTALL_END's status, the first MiB that differs, whether a
/// failed install was removed, and whether the check was skipped.
/// </summary>
public sealed record BayCheckStatus(ulong TotalBytes, ulong CheckedBytes, bool Ended, int Result, uint BadBlock, bool Removed, bool Skipped);

/// <summary>Loadout Bay's answer to HELLO.</summary>
/// <param name="RunTag">The tag Loadout started this copy with over ELF_RUN, or empty when a launcher started it.</param>
public sealed record BayHello(uint ProtocolVersion, string Version, bool HasHardDisk, string RunTag = "");

/// <summary>Hard disk size and free space, in 512-byte sectors as the PS2's driver counts them.</summary>
public sealed record BayFreeSpace(ulong TotalSectors, ulong FreeSectors)
{
    public ulong TotalBytes => TotalSectors * FreeSpace.ApaSectorSizeBytes;

    public ulong FreeBytes => FreeSectors * FreeSpace.ApaSectorSizeBytes;
}
