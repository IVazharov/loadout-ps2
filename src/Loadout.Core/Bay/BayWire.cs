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

    /// <summary>A HELLO flag: Loadout Bay is changing OPL's partition, and does nothing else until that is over (since OPL_MOVE).</summary>
    public const uint HelloFlagOplJob = 0x2;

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
    /// without a yes from the user, and with <see cref="StatusStale"/> for a card swapped since the connection's setup was found.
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

    /// <summary>
    /// A folder as PS2 Setup's Files tab shows it (since 0.12.0-dev.257; an older Loadout Bay answers
    /// <see cref="StatusNotImplemented"/>): the path's fields (no flag), then the first entry wanted (4 bytes). The reply
    /// (<see cref="ReadPathBrowse"/>) gives a page of its entries, each with the class a change to it gets and its reason,
    /// the names left out, and the class a new file or folder made there would get.
    /// </summary>
    public const uint CommandPathBrowse = 40;

    /// <summary>
    /// The classes a copy's items would get, settled before anything is sent (since 0.12.0-dev.257; an older Loadout Bay
    /// answers <see cref="StatusNotImplemented"/>): the path's fields naming a folder (no flag), then paths under it,
    /// escaped, each ending in a NUL, a folder's in '/' (<see cref="WritePathClassesRequest"/>). The reply
    /// (<see cref="ReadPathClasses"/>) answers them in order, maybe not all: the rest is asked again.
    /// </summary>
    public const uint CommandPathClasses = 41;

    /// <summary>
    /// A place's free room (since 0.12.0-dev.265; an older Loadout Bay answers <see cref="StatusNotImplemented"/>): the path's
    /// fields naming a place's root, <c>mass0:/</c>, <c>mc0:/</c>, <c>mc1:/</c> or <c>hdd0:&lt;partition&gt;</c> (no flag).
    /// The reply (<see cref="ReadPlaceSpace"/>) gives its total and free bytes, the unit room is counted in, whether it opens,
    /// and the USB stick's serial. The stick's free clusters are counted by its driver, which may take a minute or two the
    /// first time on a big FAT32 stick that keeps no count of its own (<see cref="LoadoutBayClient.PlaceSpaceTimeout"/>).
    /// </summary>
    public const uint CommandPlaceSpace = 42;

    /// <summary>
    /// The hard disk's partitions (since 0.12.0-dev.274; an older Loadout Bay answers <see cref="StatusNotImplemented"/>): no
    /// request payload. The reply is text, <c>key=value</c> lines (<see cref="BayPartitions.Parse"/>): the disk's size, what no
    /// partition holds, where new partitions must end, the sizes that fit now, the number of games, and each other partition.
    /// </summary>
    public const uint CommandPartList = 43;

    /// <summary>
    /// Makes a partition prepared for files on the hard disk, in one piece (since 0.12.0-dev.276; an older Loadout Bay answers
    /// <see cref="StatusNotImplemented"/>), by <see cref="WritePartMakeRequest"/>. Loadout Bay refuses it with
    /// <see cref="StatusAccessDenied"/> and a reason on an APA-Jail disk, and with <see cref="StatusCancelled"/> without the
    /// user's yes.
    /// </summary>
    public const uint CommandPartMake = 44;

    /// <summary>
    /// Removes a partition with everything in it (since 0.12.0-dev.276; an older Loadout Bay answers
    /// <see cref="StatusNotImplemented"/>), by <see cref="WritePartRemoveRequest"/>. Loadout Bay refuses it with
    /// <see cref="StatusAccessDenied"/> and a reason for one the PS2, OPL, a launcher or a game needs, and with
    /// <see cref="StatusCancelled"/> without a yes from the user.
    /// </summary>
    public const uint CommandPartRemove = 45;

    /// <summary>
    /// Looks at the hard disk's list of games and partitions and says whether it is whole, and with a yes from the user repairs one
    /// that lost its end, or since 0.12.0-dev.283 an entry (since 0.12.0-dev.280; an older Loadout Bay answers
    /// <see cref="StatusNotImplemented"/>), by <see cref="WritePartRepairRequest"/>. What it finds isn't an error: the reply is
    /// text, <c>key=value</c> lines (<see cref="BayPartitionCheck.Parse"/>).
    /// </summary>
    public const uint CommandPartRepair = 46;

    /// <summary>
    /// Begins the move of OPL to a new, bigger or smaller partition (an older Loadout Bay answers
    /// <see cref="StatusNotImplemented"/>), by <see cref="WriteOplMoveRequest"/>: everything in the partition OPL uses is copied
    /// into the new one and compared, then OPL is switched to it. The reply comes as the job begins; from then on Loadout Bay
    /// goes on by itself, with a PC or without, and <see cref="CommandOplStatus"/> tells how far it is. Refused with
    /// <see cref="StatusAccessDenied"/> and a reason where OPL's partition isn't Loadout's to change, and with
    /// <see cref="StatusStale"/> when OPL uses another partition than the question said.
    /// </summary>
    public const uint CommandOplMove = 47;

    /// <summary>
    /// Switches OPL to a partition it left, with no copy, by <see cref="WriteOplSwitchRequest"/>; to the one it uses already,
    /// only Loadout Bay's own restart from there. Its answers are <see cref="CommandOplMove"/>'s.
    /// </summary>
    public const uint CommandOplSwitch = 48;

    /// <summary>How the job of <see cref="CommandOplMove"/> or <see cref="CommandOplSwitch"/> stands, or how the last one ended (<see cref="ReadOplStatus"/>).</summary>
    public const uint CommandOplStatus = 49;

    /// <summary>Stops the job, or settles one that was cut short, by <see cref="WriteOplCancelRequest"/>: never the one for the other.</summary>
    public const uint CommandOplCancel = 50;

    /// <summary>A date such as <c>2027-01-04</c> in OPL_MOVE's and OPL_SWITCH's requests, NUL-padded; empty for none.</summary>
    public const int OplDateBytes = 12;

    /// <summary>
    /// OPL_MOVE's request: the flags (<see cref="PathFlagConfirmed"/> only) and the new partition's MiB, 4 bytes each, its name and
    /// that of the partition OPL uses, the date, and the run tag, which is the job's id.
    /// </summary>
    public const int OplMoveRequestBytes = 8 + (2 * PartNameFieldBytes) + OplDateBytes + RunTagBytes;

    /// <summary>OPL_SWITCH's request: as OPL_MOVE's without the size, the first name the partition to go to.</summary>
    public const int OplSwitchRequestBytes = OplMoveRequestBytes - 4;

    /// <summary>OPL_SWITCH's flag for a setting of OPL's that is lost (<see cref="OplSetting.Lost"/>), since 0.12.0-dev.344: <see cref="WriteOplChoiceRequest"/>.</summary>
    public const uint OplFlagChosen = 2;

    /// <summary>
    /// OPL_STATUS's reply: running, the job, the step, whether it can be stopped, the files done and all, 4 bytes each; the bytes
    /// done and all, 8 bytes each; the record's state, why, status and removed, 4 bytes each; the job's id; and the path why is about.
    /// </summary>
    public const int OplStatusReplyBytes = 56 + RunTagBytes + PathFieldBytes;

    /// <summary>OPL_CANCEL's request: what (0 stops the job, 1 settles one that was cut short), 4 bytes, and the job's id.</summary>
    public const int OplCancelRequestBytes = 4 + RunTagBytes;

    /// <summary>PART_REPAIR's request: the flags (<see cref="PathFlagConfirmed"/> only).</summary>
    public const int PartRepairRequestBytes = 4;

    /// <summary>A partition's name in PART_MAKE's and PART_REMOVE's requests: its bytes, NUL-padded, at least one NUL.</summary>
    public const int PartNameFieldBytes = 36;

    /// <summary>PART_MAKE's request: the flags (<see cref="PathFlagConfirmed"/> only) and the size in MiB, 4 bytes each, and the name.</summary>
    public const int PartMakeRequestBytes = 8 + PartNameFieldBytes;

    /// <summary>PART_REMOVE's request: the flags (<see cref="PathFlagConfirmed"/> only), 4 bytes, and the name.</summary>
    public const int PartRemoveRequestBytes = 4 + PartNameFieldBytes;

    /// <summary>PLACE_SPACE's reply: total and free bytes (8 bytes each), the unit, the flags, the stick's serial and 0 (4 bytes each).</summary>
    public const int PlaceSpaceReplyBytes = 32;

    /// <summary>A PLACE_SPACE flag: the place can be opened (a partition PFS mounts; every stick and card that answered).</summary>
    public const uint PlaceFlagOpens = 0x1;

    /// <summary>
    /// PATH_BROWSE's reply header: total, count, names left out, a new file's class and reason index and a new folder's (1
    /// byte each), the number of reasons, then on the USB stick its mark, clusters, bytes in a cluster and serial (4 bytes
    /// each, all 0 off the stick; since 0.12.0-dev.265, whose header has 32 bytes where dev.257 to dev.264's had 20).
    /// </summary>
    public const int BrowseHeaderBytes = 32;

    /// <summary>The reasons a PATH_BROWSE or PATH_CLASSES reply's table holds at most, <see cref="PathReasonBytes"/> each; an entry names one by its index, 1 on, 0 for none.</summary>
    public const int BrowseReasons = 15;

    /// <summary>The entries a PATH_BROWSE reply holds at most; it ends earlier when it has no room for the next one, or its table no index for its reason.</summary>
    public const int BrowsePage = 512;

    /// <summary>The bytes a PATH_BROWSE or PATH_CLASSES reply has at most.</summary>
    public const int BrowseReplyMaxBytes = 64 * 1024;

    /// <summary>A PATH_BROWSE entry's bytes before its name: flags, size, modified (4 bytes each) and the name's length (2 bytes). The name follows, padded to 4 bytes.</summary>
    public const int BrowseEntryFixedBytes = 14;

    /// <summary>A PATH_BROWSE entry's flag: a folder.</summary>
    public const uint BrowseFlagFolder = 0x1;

    /// <summary>A PATH_BROWSE entry's flags hold the class a change to it gets in bits 1 and 2.</summary>
    public const int BrowseClassShift = 1;

    /// <summary>A PATH_BROWSE entry's flag: a delete keeps the file as <c>&lt;name&gt;.bak</c>, as it is Confirm by itself.</summary>
    public const uint BrowseFlagKeepsBak = 0x8;

    /// <summary>A PATH_BROWSE entry's flags hold its reason's index in bits 8 to 15.</summary>
    public const int BrowseReasonShift = 8;

    /// <summary>A PATH_BROWSE entry's flags hold a memory card entry's mode in bits 16 to 31, as PATH_LIST's.</summary>
    public const int BrowseModeShift = 16;

    /// <summary>PATH_CLASSES' reply header: the number of paths answered, and the number of reasons.</summary>
    public const int ClassesHeaderBytes = 8;

    /// <summary>The path field of a PATH request: the path, NUL-padded, with at least one NUL.</summary>
    public const int PathFieldBytes = 256;

    /// <summary>Every PATH request starts with the flags word and the path field.</summary>
    public const int PathFieldsBytes = 4 + PathFieldBytes;

    /// <summary>A PATH request flag: a yes from the user to a change the guard allows only with one (Confirm).</summary>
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
    /// PATH_DELETE's own flag (since 0.12.0-dev.300; an older Loadout Bay answers <see cref="StatusInvalid"/>): a folder's delete
    /// answers after a few seconds with how far it is (<see cref="ReadPathDelete"/>), and goes on when asked to.
    /// </summary>
    public const uint PathFlagSteps = 0x8;

    /// <summary>
    /// With <see cref="PathFlagSteps"/>: goes on with the delete of the same path, with the same yes, that this connection's last
    /// command left not done. What the folder holds was judged as the delete began, and nothing else is deleted.
    /// </summary>
    public const uint PathFlagGoOn = 0x10;

    /// <summary>
    /// PATH_COMMIT's own flag (since 0.12.0-dev.376; an older Loadout Bay answers <see cref="StatusInvalid"/>): what has the name on a memory card is a
    /// copy cut short, as a commit whose last copy was cut leaves it. It goes, and the <c>.bak</c>, the last whole version, stays as it is. Another place,
    /// where a file has its name only once it is whole, and <see cref="PathFlagNewCardFile"/> with it get <see cref="StatusInvalid"/>.
    /// </summary>
    public const uint PathFlagCutCopy = 0x20;

    /// <summary>PATH_DELETE's reply with <see cref="PathFlagSteps"/>: five fields of 4 bytes.</summary>
    public const int PathDeleteReplyBytes = 20;

    /// <summary>
    /// PATH_LIST's own flag (since 0.12.0-dev.130): every name the folder holds of 1 to 67 bytes but <c>.</c> and <c>..</c>,
    /// as its bytes, one a path can't carry as it is marked <see cref="PathEntryOddName"/>. Any other command, and an
    /// older Loadout Bay, answers it <see cref="StatusInvalid"/>.
    /// </summary>
    public const uint PathFlagAllNames = 0x4;

    /// <summary>The longest path, in bytes.</summary>
    public const int PathMaxBytes = 255;

    /// <summary>The most bytes PATH_WRITE's chunk at <paramref name="offset"/> of a file carries, as Loadout sends it.</summary>
    public static int PathChunkMaxBytes(long offset) => offset == 0 ? PathFirstChunkMaxBytes : FileChunkMaxBytes;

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
    /// know the command, which tells Loadout that it needs a newer one. It is the most whole sectors
    /// (<see cref="PathSectorBytes"/>) that fit there, 65,024 bytes, so that every chunk, 64 KiB after it, starts on a sector
    /// (since 0.12.0-dev.271; before, 65,400, and each chunk ended 376 bytes into a sector). A chunk that starts inside a
    /// sector makes the hard disk's file system read that sector back to add its bytes, and PCSX2's hard disk answered that
    /// read from its image before the chunk before was in it, so up to 376 bytes of that chunk were lost; a PS2's drive
    /// reads it right, but still reads and writes the sector once more.
    /// </summary>
    public const int PathFirstChunkMaxBytes = (FileChunkMaxBytes + 128 - PathFieldsBytes - 4) / PathSectorBytes * PathSectorBytes;

    /// <summary>A sector of the PS2's hard disk, and of most USB sticks: every PATH_WRITE chunk starts on one.</summary>
    public const int PathSectorBytes = 512;

    /// <summary>
    /// The bytes of a chunk a memory card gets first, in a write of their own: the PS2's fileXio gives the card's driver what
    /// stands before the next 64-byte boundary of Loadout Bay's memory by itself, and Loadout Bay holds a chunk so that those
    /// are 56 (since 0.12.0-dev.235; before, a multiple of 8 that came out otherwise at each build).
    /// </summary>
    public const int CardFirstPieceBytes = 56;

    /// <summary>The most bytes of each write after it that a chunk makes on a memory card: fileXio's buffer.</summary>
    public const int CardPieceBytes = 16 * 1024;

    /// <summary>
    /// Loadout Bay closes the <c>.part</c> it writes on the USB stick, and opens it again, each time so many bytes went in since it was
    /// opened: the stick's driver notes a file's size only as it is closed.
    /// </summary>
    public const int StickStretchBytes = 16 << 20;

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

    /// <summary>
    /// -ENXIO: on the hard disk, a folder's entry or a file's list of blocks points outside the partition, as in a damaged file system
    /// (near the partition's start PFS answers <see cref="StatusInvalid"/>).
    /// </summary>
    public const int StatusNoAddress = -6;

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
    public const int StatusReadOnly = -30;
    public const int StatusBrokenPipe = -32;
    public const int StatusCopyDiffers = -138;
    public const int StatusProtocol = -71;
    public const int StatusNotImplemented = -88;
    public const int StatusProtocolMismatch = -123;

    /// <summary>
    /// <c>__common/OPL</c>, OPL's settings folder on the hard disk, holds too many files for OPL's setting to be replaced in one step
    /// (<c>EOVERFLOW</c>); OPL_MOVE's and OPL_SWITCH's replies carry the reason.
    /// </summary>
    public const int StatusFolderFull = -139;

    /// <summary>
    /// The hard disk took only a part of a change of its list of games and partitions, which may still be made: this one, or an
    /// earlier one that refuses every other (<c>EINPROGRESS</c>, since 0.12.0-dev.345). To a write in a partition: that change takes
    /// the partition away, and nothing was written.
    /// </summary>
    public const int StatusChangeHeld = -119;

    /// <summary>
    /// An install cancelled during its check (<c>ECANCELED</c>). To a PATH command: the guard allows the change
    /// only with a yes from the user (Confirm), which the request didn't carry; the reply carries the reason.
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
            payload.Length >= HelloReplyBytes ? Text(payload.Slice(HelloBaseBytes, RunTagBytes)) : string.Empty,
            (BinaryPrimitives.ReadUInt32LittleEndian(payload[4..]) & HelloFlagOplJob) != 0);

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

    /// <summary>True for a character a name keeps as it is in a path: letters, digits, space and <c>_ . - + ( )</c>.</summary>
    internal static bool IsNameChar(char c) => char.IsAsciiLetterOrDigit(c) || c is ' ' or '_' or '.' or '-' or '+' or '(' or ')';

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

    /// <summary>Reads PATH_DELETE's reply with <see cref="PathFlagSteps"/> (<see cref="PathDeleteReplyBytes"/>).</summary>
    public static BayDeleteProgress ReadPathDelete(ReadOnlySpan<byte> payload)
    {
        if (payload.Length != PathDeleteReplyBytes)
        {
            throw new InvalidDataException("Loadout Bay's answer about a delete has the wrong size.");
        }

        var filesGone = BinaryPrimitives.ReadUInt32LittleEndian(payload);
        var foldersGone = BinaryPrimitives.ReadUInt32LittleEndian(payload[4..]);
        var files = BinaryPrimitives.ReadUInt32LittleEndian(payload[8..]);
        var folders = BinaryPrimitives.ReadUInt32LittleEndian(payload[12..]);
        var done = BinaryPrimitives.ReadUInt32LittleEndian(payload[16..]);
        if (filesGone > files || foldersGone > folders || done > 1)
        {
            throw new InvalidDataException("Loadout Bay's answer about a delete has the wrong form.");
        }

        return new BayDeleteProgress(filesGone, foldersGone, files, folders, done == 1);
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
    /// Reads a PATH_BROWSE page: the folder's entries a path can name (its total), those of this page with the class a
    /// change to each gets and its reason, the names left out, and the class a new file and a new folder made there would
    /// get. Each name is its bytes one character each (Latin-1), from its wire form.
    /// </summary>
    public static BayBrowsePage ReadPathBrowse(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < BrowseHeaderBytes || payload.Length > BrowseReplyMaxBytes)
        {
            throw new InvalidDataException("Loadout Bay's list of a folder has the wrong size.");
        }

        var total = BinaryPrimitives.ReadUInt32LittleEndian(payload);
        var count = BinaryPrimitives.ReadUInt32LittleEndian(payload[4..]);
        var leftOut = BinaryPrimitives.ReadUInt32LittleEndian(payload[8..]);
        var reasons = BinaryPrimitives.ReadUInt32LittleEndian(payload[16..]);
        var stick = new BayStickMark(
            BinaryPrimitives.ReadUInt32LittleEndian(payload[20..]),
            BinaryPrimitives.ReadUInt32LittleEndian(payload[24..]),
            BinaryPrimitives.ReadUInt32LittleEndian(payload[28..]));
        if (total > int.MaxValue || leftOut > int.MaxValue || count > BrowsePage || count > total || reasons > BrowseReasons
            || payload.Length < BrowseHeaderBytes + ((int)reasons * PathReasonBytes))
        {
            throw new InvalidDataException("Loadout Bay's list of a folder has the wrong form.");
        }

        var table = ReadTable(payload.Slice(BrowseHeaderBytes, (int)reasons * PathReasonBytes), (int)reasons);
        var newFile = Verdict(payload[12], payload[13], table);
        var newFolder = Verdict(payload[14], payload[15], table);
        var entries = new BayBrowseEntry[count];
        var at = BrowseHeaderBytes + ((int)reasons * PathReasonBytes);
        for (var i = 0; i < entries.Length; i++)
        {
            if (payload.Length - at < BrowseEntryFixedBytes)
            {
                throw new InvalidDataException("Loadout Bay's list of a folder has the wrong size.");
            }

            var flags = BinaryPrimitives.ReadUInt32LittleEndian(payload[at..]);
            var length = BinaryPrimitives.ReadUInt16LittleEndian(payload[(at + 12)..]);
            var bytes = (BrowseEntryFixedBytes + length + 3) & ~3;
            if (length is 0 or > PathMaxBytes || payload.Length - at < bytes)
            {
                throw new InvalidDataException("Loadout Bay's list of a folder has the wrong form.");
            }

            var wire = Encoding.Latin1.GetString(payload.Slice(at + BrowseEntryFixedBytes, length));
            string name;
            try
            {
                name = UnescapeName(wire);
            }
            catch (FormatException ex)
            {
                throw new InvalidDataException("Loadout Bay's list of a folder has a name of the wrong form.", ex);
            }

            if (name.Length == 0 || !wire.All(char.IsAscii) || name.Contains('/', StringComparison.Ordinal) || name.Contains('\0', StringComparison.Ordinal))
            {
                throw new InvalidDataException("Loadout Bay's list of a folder has a name of the wrong form.");
            }

            var seconds = BinaryPrimitives.ReadUInt32LittleEndian(payload[(at + 8)..]);
            entries[i] = new BayBrowseEntry(
                name,
                (flags & BrowseFlagFolder) != 0,
                BinaryPrimitives.ReadUInt32LittleEndian(payload[(at + 4)..]),
                seconds == 0 ? null : PathEpoch.AddSeconds(seconds))
            {
                Wire = wire,
                Mode = (ushort)(flags >> BrowseModeShift),
                Verdict = Verdict((byte)((flags >> BrowseClassShift) & 0x3), (byte)(flags >> BrowseReasonShift), table),
                KeptAsBak = (flags & BrowseFlagKeepsBak) != 0,
            };
            at += bytes;
        }

        if (at != payload.Length)
        {
            throw new InvalidDataException("Loadout Bay's list of a folder has the wrong size.");
        }

        return new BayBrowsePage((int)total, (int)leftOut, newFile, newFolder, entries)
        {
            Stick = stick.Clusters == 0 && stick.ClusterBytes == 0 && stick.Serial == 0 ? null : stick,
        };
    }

    /// <summary>
    /// Reads PLACE_SPACE's reply: a place's total bytes (0 when Loadout Bay can't tell, as on a memory card), its free bytes,
    /// the unit room is counted in (a PFS zone, a card's 1 KiB cluster, the stick's cluster; 0 for a partition that doesn't
    /// open), whether it opens, and the USB stick's serial (0 elsewhere). Flags it doesn't know are left alone.
    /// </summary>
    public static BayPlaceSpace ReadPlaceSpace(ReadOnlySpan<byte> payload)
    {
        if (payload.Length != PlaceSpaceReplyBytes)
        {
            throw new InvalidDataException("Loadout Bay's answer about a place's free room has the wrong size.");
        }

        var total = BinaryPrimitives.ReadUInt64LittleEndian(payload);
        var free = BinaryPrimitives.ReadUInt64LittleEndian(payload[8..]);
        var unit = BinaryPrimitives.ReadUInt32LittleEndian(payload[16..]);
        var flags = BinaryPrimitives.ReadUInt32LittleEndian(payload[20..]);
        if (total > long.MaxValue || free > long.MaxValue || unit > int.MaxValue || (total != 0 && free > total))
        {
            throw new InvalidDataException("Loadout Bay's answer about a place's free room has the wrong form.");
        }

        return new BayPlaceSpace(
            (long)total, (long)free, (int)unit, (flags & PlaceFlagOpens) != 0, BinaryPrimitives.ReadUInt32LittleEndian(payload[24..]));
    }

    /// <summary>
    /// PATH_CLASSES' request for the folder and its items from <paramref name="start"/> on, as many as one request holds
    /// (<see cref="MaxRequestBytes"/>), each its path relative to the folder in the wire form (escaped names joined by '/'),
    /// a folder's ending in '/'. <paramref name="taken"/> is how many it holds. A relative path that isn't one (empty,
    /// starting with '/' or with an empty name, or holding a character a wire path can't) throws
    /// <see cref="ArgumentException"/>.
    /// </summary>
    public static byte[] WritePathClassesRequest(string folder, IReadOnlyList<(string Relative, bool IsFolder)> items, int start, out int taken)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(start, items.Count);
        var bytes = PathFieldsBytes;
        var end = start;
        for (; end < items.Count; end++)
        {
            var (relative, _) = items[end];
            if (string.IsNullOrEmpty(relative) || relative[0] == '/' || relative[^1] == '/' || relative.Contains("//", StringComparison.Ordinal)
                || !relative.All(c => char.IsAscii(c) && c != '\0') || relative.Length > PathMaxBytes)
            {
                throw new ArgumentException("A copy's item is a path under its folder in the wire form, such as APPS/wLaunchELF or a%5Bb.txt: \"" + relative + "\".", nameof(items));
            }

            var length = relative.Length + (items[end].IsFolder ? 1 : 0) + 1;
            if (bytes + length > MaxRequestBytes)
            {
                break;
            }

            bytes += length;
        }

        var request = WritePathRequest(folder, confirmed: false, bytes - PathFieldsBytes);
        var at = PathFieldsBytes;
        for (var i = start; i < end; i++)
        {
            var text = items[i].IsFolder ? items[i].Relative + "/" : items[i].Relative;
            at += Encoding.ASCII.GetBytes(text, request.AsSpan(at)) + 1;
        }

        taken = end - start;
        return request;
    }

    /// <summary>Reads PATH_CLASSES' reply: the class each path answered would get, in order, with its reason.</summary>
    public static IReadOnlyList<BayVerdict> ReadPathClasses(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < ClassesHeaderBytes || payload.Length > BrowseReplyMaxBytes)
        {
            throw new InvalidDataException("Loadout Bay's answer about a copy's classes has the wrong size.");
        }

        var count = BinaryPrimitives.ReadUInt32LittleEndian(payload);
        var reasons = BinaryPrimitives.ReadUInt32LittleEndian(payload[4..]);
        if (reasons > BrowseReasons || count > BrowseReplyMaxBytes / 4
            || payload.Length != ClassesHeaderBytes + ((int)reasons * PathReasonBytes) + ((int)count * 4))
        {
            throw new InvalidDataException("Loadout Bay's answer about a copy's classes has the wrong size.");
        }

        var table = ReadTable(payload.Slice(ClassesHeaderBytes, (int)reasons * PathReasonBytes), (int)reasons);
        var verdicts = new BayVerdict[count];
        var at = ClassesHeaderBytes + ((int)reasons * PathReasonBytes);
        for (var i = 0; i < verdicts.Length; i++, at += 4)
        {
            var value = BinaryPrimitives.ReadUInt32LittleEndian(payload[at..]);
            if (value >> 16 != 0)
            {
                throw new InvalidDataException("Loadout Bay's answer about a copy's classes has the wrong form.");
            }

            verdicts[i] = Verdict((byte)value, (byte)(value >> 8), table);
        }

        return verdicts;
    }

    // A reply's reasons, each a NUL-padded field: none may be empty, as index 0 stands for no reason.
    private static string[] ReadTable(ReadOnlySpan<byte> fields, int reasons)
    {
        var table = new string[reasons];
        for (var i = 0; i < reasons; i++)
        {
            table[i] = NulText(fields.Slice(i * PathReasonBytes, PathReasonBytes));
            if (table[i].Length == 0)
            {
                throw new InvalidDataException("Loadout Bay's table of reasons has an empty one.");
            }
        }

        return table;
    }

    // A class and its reason's index in the table (1 on, 0 for none).
    private static BayVerdict Verdict(byte pathClass, byte reason, string[] table)
    {
        if (pathClass > (byte)BayPathClass.Never || reason > table.Length)
        {
            throw new InvalidDataException("Loadout Bay's answer about a path's class has the wrong form.");
        }

        return new BayVerdict((BayPathClass)pathClass, reason == 0 ? string.Empty : table[reason - 1]);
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

    /// <summary>CARD_FORMAT's request for slot 0 (memory card 1) or 1, with a yes from the user when <paramref name="confirmed"/>.</summary>
    public static byte[] WriteCardFormatRequest(int slot, bool confirmed)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(slot);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(slot, 1);
        var request = new byte[CardFormatRequestBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(request, confirmed ? PathFlagConfirmed : 0);
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(4), (uint)slot);
        return request;
    }

    /// <summary>
    /// PART_MAKE's request: a partition of <paramref name="megabytes"/> MiB, its name's bytes one character each, with the
    /// user's yes when <paramref name="confirmed"/>. Loadout Bay judges the name and the size.
    /// </summary>
    public static byte[] WritePartMakeRequest(string latin1Name, int megabytes, bool confirmed)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(megabytes);
        var request = new byte[PartMakeRequestBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(request, confirmed ? PathFlagConfirmed : 0);
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(4), (uint)megabytes);
        WritePartName(latin1Name, request.AsSpan(8));
        return request;
    }

    /// <summary>
    /// PART_REMOVE's request: the partition whose name's bytes are <paramref name="latin1Name"/>'s characters, as
    /// <see cref="BayPartition.Name"/> gives them, with a yes from the user when <paramref name="confirmed"/>.
    /// </summary>
    public static byte[] WritePartRemoveRequest(string latin1Name, bool confirmed)
    {
        var request = new byte[PartRemoveRequestBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(request, confirmed ? PathFlagConfirmed : 0);
        WritePartName(latin1Name, request.AsSpan(4));
        return request;
    }

    /// <summary>PART_REPAIR's request: a look at the list, or its repair with a yes from the user when <paramref name="confirmed"/>.</summary>
    public static byte[] WritePartRepairRequest(bool confirmed)
    {
        var request = new byte[PartRepairRequestBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(request, confirmed ? PathFlagConfirmed : 0);
        return request;
    }

    /// <summary>
    /// OPL_MOVE's request, with a yes from the user: OPL goes from the partition <paramref name="from"/>, as the question said, to a new
    /// one of <paramref name="megabytes"/> MiB named <paramref name="to"/>. <paramref name="tag"/> is the job's id, and what a
    /// Loadout Bay that starts again names in its greeting: 1 to 16 letters and digits.
    /// </summary>
    public static byte[] WriteOplMoveRequest(string to, int megabytes, string from, DateOnly? date, string tag)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(megabytes);
        var request = new byte[OplMoveRequestBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(request, PathFlagConfirmed);
        BinaryPrimitives.WriteUInt32LittleEndian(request.AsSpan(4), (uint)megabytes);
        WriteOplFields(request.AsSpan(8), to, from, date, tag);
        return request;
    }

    /// <summary>OPL_SWITCH's request, with a yes from the user: as <see cref="WriteOplMoveRequest"/>'s, to a partition that is there.</summary>
    public static byte[] WriteOplSwitchRequest(string to, string from, DateOnly? date, string tag)
    {
        var request = new byte[OplSwitchRequestBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(request, PathFlagConfirmed);
        WriteOplFields(request.AsSpan(4), to, from, date, tag);
        return request;
    }

    /// <summary>
    /// OPL_SWITCH's request that gives OPL its lost setting again (<see cref="OplFlagChosen"/>): <paramref name="name"/> is the
    /// partition the user chose, twice, with no date and no tag. Without a yes from the user it only asks whether that one can be chosen.
    /// </summary>
    public static byte[] WriteOplChoiceRequest(string name, bool confirmed)
    {
        var request = new byte[OplSwitchRequestBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(request, OplFlagChosen | (confirmed ? PathFlagConfirmed : 0));
        WritePartName(name, request.AsSpan(4, PartNameFieldBytes));
        WritePartName(name, request.AsSpan(4 + PartNameFieldBytes, PartNameFieldBytes));
        return request;
    }

    /// <summary>
    /// OPL_CANCEL's request for the job <paramref name="id"/>: to settle one that was cut short, or to stop it, where an empty id
    /// stops whichever runs.
    /// </summary>
    public static byte[] WriteOplCancelRequest(bool settle, string id)
    {
        var request = new byte[OplCancelRequestBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(request, settle ? 1u : 0u);
        if (settle || id.Length > 0)
        {
            WriteOplId(request.AsSpan(4), id);
        }

        return request;
    }

    private static void WriteOplFields(Span<byte> fields, string to, string from, DateOnly? date, string tag)
    {
        WritePartName(to, fields[..PartNameFieldBytes]);
        WritePartName(from, fields.Slice(PartNameFieldBytes, PartNameFieldBytes));
        if (date is { } day)
        {
            Encoding.ASCII.GetBytes(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), fields[(2 * PartNameFieldBytes)..]);
        }

        WriteOplId(fields[((2 * PartNameFieldBytes) + OplDateBytes)..], tag);
    }

    private static void WriteOplId(Span<byte> field, string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        if (id.Length is 0 or > RunTagBytes || !id.All(char.IsAsciiLetterOrDigit))
        {
            throw new ArgumentException("A job's id is 1 to 16 letters and digits.", nameof(id));
        }

        Encoding.ASCII.GetBytes(id, field);
    }

    /// <summary>Reads OPL_STATUS's reply.</summary>
    public static OplMoveStatus ReadOplStatus(ReadOnlySpan<byte> payload)
    {
        if (payload.Length != OplStatusReplyBytes)
        {
            throw new InvalidDataException("Loadout Bay's answer about the change of OPL's partition has the wrong size.");
        }

        var job = BinaryPrimitives.ReadUInt32LittleEndian(payload[4..]);
        var step = (OplMoveStep)BinaryPrimitives.ReadUInt32LittleEndian(payload[8..]);
        return new OplMoveStatus(
            BinaryPrimitives.ReadUInt32LittleEndian(payload) != 0,
            job == 2,
            Enum.IsDefined(step) ? step : OplMoveStep.None,
            BinaryPrimitives.ReadUInt32LittleEndian(payload[12..]) != 0,
            BinaryPrimitives.ReadInt32LittleEndian(payload[16..]),
            BinaryPrimitives.ReadInt32LittleEndian(payload[20..]),
            BinaryPrimitives.ReadInt64LittleEndian(payload[24..]),
            BinaryPrimitives.ReadInt64LittleEndian(payload[32..]),
            OplMoveRecord.EndOf(BinaryPrimitives.ReadUInt32LittleEndian(payload[40..])),
            OplMoveRecord.Reason(BinaryPrimitives.ReadInt32LittleEndian(payload[44..])),
            BinaryPrimitives.ReadInt32LittleEndian(payload[48..]),
            OplMoveRecord.NewPartition(BinaryPrimitives.ReadUInt32LittleEndian(payload[52..])),
            NulText(payload.Slice(56, RunTagBytes)),
            NulText(payload.Slice(56 + RunTagBytes, PathFieldBytes)))
        {
            JobUnknown = job > 2,
        };
    }

    // Only what the field can't carry is refused here, never a byte changed: another name would be another partition.
    private static void WritePartName(string latin1Name, Span<byte> field)
    {
        ArgumentNullException.ThrowIfNull(latin1Name);
        if (latin1Name.Length is 0 or >= PartNameFieldBytes || latin1Name.Any(c => c is '\0' or > '\u00FF'))
        {
            throw new ArgumentException("That isn't the name of a partition on the PS2's hard disk.", nameof(latin1Name));
        }

        Encoding.Latin1.GetBytes(latin1Name, field);
    }

    /// <summary>The text of a NUL-padded field, up to its first NUL.</summary>
    public static string NulText(ReadOnlySpan<byte> field)
    {
        var end = field.IndexOf((byte)0);
        return Encoding.UTF8.GetString(end >= 0 ? field[..end] : field);
    }

    /// <summary>
    /// What a Connect and an install, from Install or Back up discs, say of a PS2 whose hard disk isn't there, or isn't one Loadout Bay can use:
    /// what to do. Loadout Bay answers the same of a disk that sits loose, one over 2 TB and one full of games in exFAT, so only an empty one is
    /// to be formatted, and that comes after the others.
    /// </summary>
    public const string NoHardDiskForGames =
        "Loadout Bay found no hard disk it can use. Is the disk firmly in the PS2? If it has games on it, don't format it. "
        + "A new, empty one is formatted with wLaunchELF's HDD Manager. Or pick a USB stick at the top of Install.";

    /// <summary>What a negative status means, in a sentence for the user.</summary>
    public static string DescribeStatus(int status) => status switch
    {
        StatusNotPermitted => "That partition holds a game header, or is not named like a game, so Loadout Bay left it alone.",
        StatusNotFound => "Loadout Bay found no game partition with that name.",
        StatusIo or StatusNoAddress => "The PS2's hard disk driver reported an error.",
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
        StatusFolderFull => "OPL's settings folder on the hard disk, __common/OPL, has no safe room for a change of OPL's partition.",
        StatusChangeHeld => "The hard disk didn't finish a change. Loadout Bay tries again at the next change, and when it next starts.",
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

    /// <summary>Allowed only with a yes from the user, as a launcher or OPL may depend on it; the old file is kept as a backup.</summary>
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

/// <summary>
/// How far a delete is (<see cref="LoadoutBayClient.DeletePathAsync(string, bool, TimeSpan, IProgress{BayDeleteProgress}, long, CancellationToken)"/>):
/// the files and folders gone, and those there were in the folder as Loadout Bay judged it, the folder itself not counted. A
/// file is one of one. Until the first is gone, Loadout Bay may still be judging, and the totals grow. A file kept as its
/// <c>.bak</c> isn't gone, nor is a folder that holds one, so a delete that is <see cref="Done"/> may tell fewer than all.
/// </summary>
public sealed record BayDeleteProgress(long FilesGone, long FoldersGone, long Files, long Folders, bool Done);

/// <summary>How Loadout Bay's guard judges a change: its class, and its reason (empty for Free).</summary>
public readonly record struct BayVerdict(BayPathClass Class, string Reason);

/// <summary>
/// A file or folder in a folder on the console as PATH_BROWSE gives it (<see cref="LoadoutBayClient.BrowseAsync"/>).
/// <see cref="Name"/> holds the name's bytes one character each (Latin-1; <see cref="BayWire.NameText"/> is what a person
/// reads). <see cref="Size"/> is 0xFFFFFFFF for a file of 4 GiB or more and 0 for a folder; <see cref="Modified"/> is in UTC,
/// or null when Loadout Bay doesn't know it, as on the USB stick.
/// </summary>
public sealed record BayBrowseEntry(string Name, bool IsFolder, uint Size, DateTime? Modified)
{
    /// <summary>The name as a path carries it (<see cref="BayWire.EscapeName"/>), as Loadout Bay sent it.</summary>
    public string Wire { get; init; } = Name;

    /// <summary>The entry's mode bits as a memory card keeps them, such as 0x8427 for a save's folder; 0 off a memory card.</summary>
    public ushort Mode { get; init; }

    /// <summary>
    /// The class a change to it gets, the strictest of replacing, deleting and renaming it (a folder's contents not looked
    /// at), with the guard's reason; Never shows a lock, Confirm asks first.
    /// </summary>
    public BayVerdict Verdict { get; init; } = new(BayPathClass.Free, string.Empty);

    /// <summary>True for a file a delete keeps as <c>&lt;name&gt;.bak</c>, as it is Confirm by itself (a launcher's file, OPL's settings, Loadout Bay's own).</summary>
    public bool KeptAsBak { get; init; }
}

/// <summary>
/// A whole folder on the console (<see cref="LoadoutBayClient.BrowseAsync"/>): its entries a path can name, the number of
/// names left out (a name a path can't carry, or a path over 255 bytes once escaped), and the class a new file and a new
/// folder made there would get.
/// </summary>
public sealed record BayBrowse(IReadOnlyList<BayBrowseEntry> Entries, int LeftOut, BayVerdict NewFile, BayVerdict NewFolder)
{
    /// <summary>
    /// On the USB stick, the stick the folder was read from (Loadout Bay 0.12.0-dev.265 and later): a change Loadout makes
    /// later on another stick is refused (<see cref="BayStickSwappedException"/>). Null off the stick.
    /// </summary>
    public BayStickMark? Stick { get; init; }
}

/// <summary>One PATH_BROWSE reply (<see cref="BayWire.ReadPathBrowse"/>): the folder's total, its names left out, a new file's and a new folder's class, and this page's entries.</summary>
public sealed record BayBrowsePage(int Total, int LeftOut, BayVerdict NewFile, BayVerdict NewFolder, IReadOnlyList<BayBrowseEntry> Entries)
{
    /// <summary>On the USB stick, its mark as this page was read; null off the stick.</summary>
    public BayStickMark? Stick { get; init; }
}

/// <summary>
/// What tells one USB stick from another, as Loadout Bay reads it from the stick's FAT without counting anything: its
/// clusters, the bytes in a cluster, and the volume's serial number, which a PC's format writes.
/// </summary>
public sealed record BayStickMark(uint Clusters, uint ClusterBytes, uint Serial);

/// <summary>
/// A place's free room (<see cref="LoadoutBayClient.GetPlaceSpaceAsync"/>): its total bytes (0 when Loadout Bay can't tell,
/// as on a memory card), its free bytes, the unit room is counted in (a PFS zone, a card's 1 KiB cluster, the stick's
/// cluster; 0 for a partition that doesn't open), whether it opens (false for a partition that isn't prepared for files,
/// with only its total known), and the USB stick's serial (0 elsewhere).
/// </summary>
public sealed record BayPlaceSpace(long Total, long Free, int Unit, bool Opens, uint Serial);

/// <summary>
/// A partition on the PS2's hard disk that isn't a game, as PART_LIST lists it: its name, its bytes one character each
/// (Latin-1; empty for a partition without one), whether it is one for files (any other kind, such as another system's, isn't),
/// its size with its sub-partitions and how many pieces it is in, whether Loadout Bay lets files in it change, asked first or
/// not, and whether it lets the partition be removed, with why when not (empty when it doesn't say).
/// </summary>
public sealed record BayPartition(string Name, bool HoldsFiles, int Megabytes, int Pieces, bool MayChange, bool MayRemove, string Reason);

/// <summary>
/// The PS2's hard disk as PART_LIST tells it (<see cref="LoadoutBayClient.ListPartitionsAsync"/>): its size; what no partition
/// holds, in gaps between partitions and after the last, within <paramref name="LimitBytes"/>, where new partitions must end
/// (0 for anywhere), so with a limit more than FREE_SPACE tells, which counts only the room after the last; whether it is
/// shared with a PC's partitions (APA-Jail); the largest partition in one piece, and the sizes of 128 MB to 32 GB that fit in
/// one piece now; how many games it holds; and its other partitions, in the disk's order.
/// </summary>
public sealed record BayPartitions(
    long DiskBytes,
    long FreeBytes,
    long LimitBytes,
    bool ApaJail,
    int MaxPieceMegabytes,
    IReadOnlyList<int> FitsMegabytes,
    int Games,
    IReadOnlyList<BayPartition> Partitions)
{
    private const long SectorBytes = 512;

    private const long SectorsPerMegabyte = 2048;

    // A partition's fields, separated by '|': name, kind, MB, pieces, may change, may remove, the number of its reason among
    // the reason lines before it (0 for none).
    private const int PartitionFields = 7;

    /// <summary>
    /// Reads PART_LIST's text. A key it doesn't know, a line without a <c>=</c>, and a partition's fields past the seven it
    /// knows are left out, so a newer Loadout Bay can add some; a value that isn't there or isn't one throws
    /// <see cref="InvalidDataException"/>, so nothing is offered by a list read in part.
    /// </summary>
    public static BayPartitions Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        long? disk = null;
        long? free = null;
        long? limit = null;
        bool? apaJail = null;
        long? maxPiece = null;
        int[]? fits = null;
        int? games = null;
        var reasons = new List<string>();
        var partitions = new List<BayPartition>();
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
                case "disk":
                    disk = Sectors(value);
                    break;
                case "free":
                    free = Sectors(value);
                    break;
                case "limit":
                    limit = Sectors(value);
                    break;
                case "apa_jail":
                    apaJail = Flag(value);
                    break;
                case "max_piece":
                    maxPiece = Sectors(value);
                    break;
                case "fits":
                    fits = value.Length == 0 ? [] : value.Split(',').Select(Number).ToArray();
                    break;
                case "games":
                    games = Number(value);
                    break;
                case "reason":
                    reasons.Add(value.Length > 0 ? value : throw WrongForm());
                    break;
                case "part":
                    partitions.Add(Partition(value, reasons));
                    break;
            }
        }

        if (disk is null || free is null || limit is null || apaJail is null || maxPiece is null || fits is null || games is null || free > disk)
        {
            throw WrongForm();
        }

        return new BayPartitions(
            disk.Value * SectorBytes,
            free.Value * SectorBytes,
            limit.Value * SectorBytes,
            apaJail.Value,
            (int)(maxPiece.Value / SectorsPerMegabyte),
            fits,
            games.Value,
            partitions);
    }

    private static BayPartition Partition(string value, List<string> reasons)
    {
        var fields = value.Split('|');
        if (fields.Length < PartitionFields)
        {
            throw WrongForm();
        }

        string name;
        try
        {
            name = BayWire.UnescapeName(fields[0]);
        }
        catch (FormatException ex)
        {
            throw WrongForm(ex);
        }

        var reason = Number(fields[6]);
        if (reason > reasons.Count)
        {
            throw WrongForm();
        }

        return new BayPartition(
            name, fields[1] == "files", Number(fields[2]), Number(fields[3]), Flag(fields[4]), Flag(fields[5]), reason == 0 ? string.Empty : reasons[reason - 1]);
    }

    // The disk's driver counts sectors in 32 bits.
    private static long Sectors(string value) =>
        uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var sectors) ? sectors : throw WrongForm();

    private static int Number(string value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : throw WrongForm();

    private static bool Flag(string value) => value switch { "1" => true, "0" => false, _ => throw WrongForm() };

    private static InvalidDataException WrongForm(Exception? inner = null) =>
        new("Loadout Bay's list of the hard disk's partitions has the wrong form.", inner);
}

/// <summary>What the hard disk's list of games and partitions is, as PART_REPAIR tells it.</summary>
public enum BayPartitionListState
{
    /// <summary>Right in every link up to its end.</summary>
    Whole,

    /// <summary>
    /// Not right, but Loadout Bay can repair it and lose nothing that is in it (<see cref="BayPartitionCheck.Kind"/>).
    /// </summary>
    Repairable,

    /// <summary>Wrong in a way Loadout Bay leaves as it is, whether the PS2 can still use the list or not.</summary>
    Broken,
}

/// <summary>Which repair a <see cref="BayPartitionListState.Repairable"/> list needs, or had.</summary>
public enum BayPartitionRepairKind
{
    /// <summary>None: the list is whole and wasn't repaired now, or Loadout Bay leaves it as it is.</summary>
    None,

    /// <summary>
    /// The last entry didn't end the list. One further on that Loadout Bay can't see could be left out
    /// (<see cref="BayPartitionCheck.Warning"/>).
    /// </summary>
    End,

    /// <summary>
    /// The last entry isn't there: the list is ended before it. One there or further on that Loadout Bay can't see could be left out
    /// (<see cref="BayPartitionCheck.Warning"/>).
    /// </summary>
    Last,

    /// <summary>
    /// An entry in the middle isn't there, which hides those after it: they come back
    /// (<see cref="BayPartitionCheck.GamesBack"/>, <see cref="BayPartitionCheck.PartitionsBack"/>).
    /// </summary>
    Gap,
}

/// <summary>
/// PART_REPAIR's answer (<see cref="LoadoutBayClient.CheckPartitionsAsync"/>, <see cref="LoadoutBayClient.RepairPartitionsAsync"/>):
/// what the hard disk's list is now, whether this request repaired it, how many games and other partitions the part of it that
/// can be read holds, and what is wrong with it, in words for the user (empty for a whole one).
/// </summary>
public sealed record BayPartitionCheck(BayPartitionListState State, bool Repaired, int Games, int Partitions, string Reason)
{
    /// <summary>
    /// Which repair a repairable list needs, or the one this request made. <see cref="BayPartitionRepairKind.End"/> from a Loadout
    /// Bay before 0.12.0-dev.283, which knows no other.
    /// </summary>
    public BayPartitionRepairKind Kind { get; init; }

    /// <summary>For <see cref="BayPartitionRepairKind.Gap"/>, the games the repair brings back, or brought back; else 0.</summary>
    public int GamesBack { get; init; }

    /// <summary>As <see cref="GamesBack"/>, the other partitions.</summary>
    public int PartitionsBack { get; init; }

    /// <summary>
    /// What a repair may leave out, in words for the question before it. Never empty for a repairable list, but of the kind
    /// <see cref="BayPartitionRepairKind.End"/> from a Loadout Bay before 0.12.0-dev.286; empty for any other list.
    /// </summary>
    public string Warning { get; init; } = string.Empty;

    /// <summary>
    /// Reads PART_REPAIR's text. A key it doesn't know and a line without a <c>=</c> are left out, so a newer Loadout Bay can add
    /// some; a value that isn't there or isn't one throws <see cref="InvalidDataException"/>, so no repair is offered by an
    /// answer read in part.
    /// </summary>
    public static BayPartitionCheck Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        BayPartitionListState? state = null;
        bool? repaired = null;
        int? games = null;
        int? partitions = null;
        BayPartitionRepairKind? kind = null;
        int? gamesBack = null;
        int? partitionsBack = null;
        var reason = string.Empty;
        var warning = string.Empty;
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
                case "list":
                    state = value switch
                    {
                        "whole" => BayPartitionListState.Whole,
                        "repairable" => BayPartitionListState.Repairable,
                        "broken" => BayPartitionListState.Broken,
                        _ => throw WrongForm(),
                    };
                    break;
                case "repaired":
                    repaired = value switch { "1" => true, "0" => false, _ => throw WrongForm() };
                    break;
                case "games":
                    games = Number(value);
                    break;
                case "partitions":
                    partitions = Number(value);
                    break;
                case "kind":
                    // A repair this Loadout doesn't know is none it can ask about.
                    kind = value switch
                    {
                        "end" => BayPartitionRepairKind.End,
                        "last" => BayPartitionRepairKind.Last,
                        "gap" => BayPartitionRepairKind.Gap,
                        _ => throw WrongForm(),
                    };
                    break;
                case "games_back":
                    gamesBack = Number(value);
                    break;
                case "partitions_back":
                    partitionsBack = Number(value);
                    break;
                case "reason":
                    reason = value;
                    break;
                case "warning":
                    warning = value;
                    break;
            }
        }

        // A kind goes with a repair, a gap's with what comes back, and what a repair may leave out is told before it.
        var repairable = state == BayPartitionListState.Repairable;
        var repair = kind ?? (repairable || repaired == true ? BayPartitionRepairKind.End : BayPartitionRepairKind.None);
        var gap = repair == BayPartitionRepairKind.Gap;
        if ((repair != BayPartitionRepairKind.None) != (repairable || repaired == true)
            || (gap && (gamesBack is null || partitionsBack is null))
            || (warning.Length > 0 ? !repairable : repairable && repair != BayPartitionRepairKind.End))
        {
            throw WrongForm();
        }

        // Only a whole list has nothing to say, and only a whole one was repaired.
        return state is { } found && repaired is { } done && games is { } gameCount && partitions is { } partitionCount
            && (found == BayPartitionListState.Whole) == (reason.Length == 0) && !(done && found != BayPartitionListState.Whole)
            ? new BayPartitionCheck(found, done, gameCount, partitionCount, reason)
            {
                Kind = repair,
                GamesBack = gap ? gamesBack ?? 0 : 0,
                PartitionsBack = gap ? partitionsBack ?? 0 : 0,
                Warning = warning,
            }
            : throw WrongForm();
    }

    private static int Number(string value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : throw WrongForm();

    private static InvalidDataException WrongForm() => new("Loadout Bay's answer about the hard disk's list of games and partitions has the wrong form.");
}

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
    /// True when Loadout Bay couldn't read a launcher's settings file, so any ELF, KELF (.KELF, .XLF; since
    /// 0.12.0-dev.256) or IRX might be one the PS2 starts (Loadout Bay then asks a yes for each). False when it read them all, and from a Loadout Bay before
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
    /// The largest block of the PS2's IOP memory free as Loadout Bay read the setup (<c>iop_free=</c>, since
    /// 0.12.0-dev.265), in bytes: what is left for the drivers and buffers to come. Null when Loadout Bay doesn't give it.
    /// </summary>
    public long? IopFree { get; init; }

    /// <summary>
    /// What Loadout's record of OPL's last change of partition and OPL's own setting say together (<c>opl_move=</c>). Null from a
    /// Loadout Bay that doesn't know OPL_MOVE.
    /// </summary>
    public OplMoveRecord? OplMove { get; init; }

    /// <summary>Whether OPL's own setting names its partition (<c>opl_setting=</c>, since 0.12.0-dev.344; one that is missing where OPL never wrote one counts as named).</summary>
    public OplSetting OplSetting { get; init; }

    /// <summary>Whether Loadout Bay tells something of OPL's partition that this Loadout doesn't know, so that nothing may be done by it: it takes a newer Loadout.</summary>
    public bool OplNeedsNewerLoadout => OplMove?.Now == OplMoveNow.Unknown || OplSetting == OplSetting.Unknown;

    /// <summary>
    /// True while the hard disk waits with a change of its list of games and partitions that it took only a part of
    /// (<c>apa_held=1</c>, since 0.12.0-dev.345): it may still be made, and until then nothing can be installed or removed.
    /// </summary>
    public bool DiskChangeHeld { get; init; }

    /// <summary>
    /// The partition to offer when OPL uses another one than the record says (<see cref="OplMoveNow.Elsewhere"/>): one that was
    /// whole, never the unfinished copy of a move (<c>opl_whole=</c>). Since 0.12.0-dev.349 that is the new partition of a move that was
    /// cut once its copy was whole, as OPL may have used that one last; nobody can tell whether it did. Null when there is none.
    /// </summary>
    public string? OplWhole { get; init; }

    /// <summary>The partitions OPL has left, newest first (<c>opl_left=</c>); one another tool removed since is still among them.</summary>
    public IReadOnlyList<OplLeft> OplLeft { get; init; } = [];

    /// <summary>Where OPL's partition and those it left that are on the disk lie (<c>opl_at=</c>).</summary>
    public IReadOnlyList<OplPlace> OplAt { get; init; } = [];

    /// <summary>How this Loadout Bay was started (<c>bay_start=</c>): <see cref="BayStart.Unknown"/> where it can't tell or doesn't say.</summary>
    public BayStart Start { get; init; }

    /// <summary>
    /// Whether the partition ends past the first 128 GiB, where a launcher with an old disk driver can't read; true for one whose
    /// place Loadout Bay doesn't tell. Names are compared as the disk's driver does, byte for byte.
    /// </summary>
    public bool EndsPastOld(string partition) => OplAt.FirstOrDefault(place => place.Name == partition)?.PastOld ?? true;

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
        long? iopFree = null;
        OplMoveRecord? oplMove = null;
        string? oplWhole = null;
        var oplLeft = new List<OplLeft>();
        var oplAt = new List<OplPlace>();
        var start = BayStart.Unknown;
        var oplSetting = OplSetting.Named;
        var changeHeld = false;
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
                case "iop_free":
                    iopFree = long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var iop) ? iop : null;
                    break;
                case "opl_move":
                    oplMove = OplMoveRecord.Parse(value);
                    break;
                case "opl_setting":
                    oplSetting = value switch { "lost" => OplSetting.Lost, "unread" => OplSetting.Unread, _ => OplSetting.Unknown };
                    break;
                case "apa_held":
                    changeHeld = value == "1";
                    break;
                case "opl_whole":
                    oplWhole = value.Length > 0 ? value : null;
                    break;
                case "opl_left" when OplLeftOf(value) is { } left:
                    oplLeft.Add(left);
                    break;
                case "opl_at" when OplPlaceOf(value) is { } place:
                    oplAt.Add(place);
                    break;
                case "bay_start":
                    start = value switch
                    {
                        "tag" => BayStart.Tag,
                        "restarted" => BayStart.Restarted,
                        "opl" => BayStart.Opl,
                        "launcher" => BayStart.Launcher,
                        _ => BayStart.Unknown,
                    };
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
            IopFree = iopFree,
            Limit = apaLimit == 0 ? null : new BayDiskLimit(apaLimit, Sony: !apaJail && apaLimit == BayDiskLimit.SonySectors, pastLimit),
            LimitTold = limitTold,
            OplMove = oplMove,
            OplSetting = oplSetting,
            DiskChangeHeld = changeHeld,
            OplWhole = oplMove?.Now == OplMoveNow.Elsewhere ? oplWhole : null,
            OplLeft = oplLeft,
            OplAt = oplAt,
            Start = start,
        };
    }

    // <name>|<date>, the date empty where it isn't known.
    private static OplLeft? OplLeftOf(string value) =>
        value.Split('|') is [{ Length: > 0 } name, var until, ..] ? new OplLeft(name, OplMoveRecord.Day(until)) : null;

    // <name>|<first sector>|<the one after its last>.
    private static OplPlace? OplPlaceOf(string value) =>
        value.Split('|') is [{ Length: > 0 } name, var first, var end, ..]
        && uint.TryParse(first, NumberStyles.None, CultureInfo.InvariantCulture, out var from)
        && uint.TryParse(end, NumberStyles.None, CultureInfo.InvariantCulture, out var to) && from < to
            ? new OplPlace(name, from, to)
            : null;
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
/// <param name="ChangesOpl">True while Loadout Bay moves or switches OPL's partition: every other command waits until it is done.</param>
public sealed record BayHello(uint ProtocolVersion, string Version, bool HasHardDisk, string RunTag = "", bool ChangesOpl = false);

/// <summary>
/// Hard disk size and free space, in 512-byte sectors: what no partition holds, counted by Loadout Bay over the disk's partition
/// list since 0.12.0-dev.274 (before, Sony's estimate, which could be a few GB short).
/// </summary>
public sealed record BayFreeSpace(ulong TotalSectors, ulong FreeSectors)
{
    public ulong TotalBytes => TotalSectors * FreeSpace.ApaSectorSizeBytes;

    public ulong FreeBytes => FreeSectors * FreeSpace.ApaSectorSizeBytes;
}
