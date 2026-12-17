using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Loadout.Vmc;

namespace Loadout.Cards;

/// <summary>
/// PCSX2's folder memory card (<see cref="CardKind.Pcsx2Folder"/>), as PCSX2 2.8.2 lays it out on this PC: a folder holding
/// <c>_pcsx2_superblock</c> (the card's first erase block; formatted once 8,192 bytes long with the format's mark) and a real
/// folder for each save, its files under their host names, an <c>_pcsx2_index</c> giving the folder's own times (<c>$ROOT</c>)
/// and each file's <c>order</c> and times as Japan-time seconds (<see cref="Pcsx2FolderIndex"/>), and a <c>_pcsx2_meta</c>
/// entry (the card's 512-byte entry)
/// for a file whose mode or name PCSX2's defaults don't give (<c>_pcsx2_meta_directory</c> for the folder), which wins over
/// the index. Every host name starting with <c>_pcsx2_</c> is PCSX2's own and no file or save of the card; the files at the
/// card's root aren't PCSX2's and are left alone. A save is written into a <c>_pcsx2_loadout_&lt;n&gt;</c> folder, read back,
/// then moved in by name, so PCSX2 sees it whole or not at all; a replace moves the old save aside
/// (<c>_pcsx2_loadout_old_&lt;name&gt;</c>) only once the new one is whole, puts it back if the new one can't take its place,
/// and deletes it after. A write cut short leaves only such folders: the next read deletes them, and puts back an old save
/// whose place is empty; so does a format cut short, its saves being moved aside the same way. Its room is what PCSX2 loads
/// for a game (<see cref="RoomFor"/>): that game's folders and the PS2's own, up to 7,999 clusters, the root's first among
/// them, so 7,998 KB; a card holding more than that on this PC has no single free figure (<see cref="CardRead.OnThisPcKb"/>).
/// Names are PCSX2's: a card name's bytes as UTF-8, with <c>\ % : | " &lt; &gt;</c> and the dots and spaces
/// it ends in made <c>_</c> on this PC, its true name in its meta entry (<see cref="CantHold"/> says which it can't hold).
/// PCSX2 is GPL: this follows the facts of its layout, none of its code.
/// </summary>
/// <param name="folder">The card's folder.</param>
/// <param name="source">The card, as backups and card jobs name it.</param>
/// <param name="pcsx2Running">True while PCSX2 runs, which keeps the cards in its slots open: asked before a write and again before its saves take their place.</param>
public sealed class Pcsx2FolderCard(string folder, CardSource source, Func<bool> pcsx2Running) : ICard
{
    // PCSX2's own names: every host name starting with the prefix is skipped as a file or save of the card.
    private const string Pcsx2Prefix = "_pcsx2_";
    private const string SuperblockName = "_pcsx2_superblock";
    private const string IndexName = "_pcsx2_index";
    private const string MetaFolderName = "_pcsx2_meta";
    private const string MetaDirectoryName = "_pcsx2_meta_directory";

    // Loadout's own: a save written or deleted, or a formatted card's (deleted at the next read); a save a replace or a format
    // moved aside (put back at the next read when its place is empty); and a format's new superblock.
    private const string LoadoutPrefix = "_pcsx2_loadout_";
    private const string AsidePrefix = "_pcsx2_loadout_old_";
    private const string NewSuperblockName = "_pcsx2_loadout_superblock";

    // PCSX2's modes for an entry without a meta file.
    private const ushort DefaultFolderMode = 0x8427;
    private const ushort DefaultFileMode = 0x8497;

    // The superblock file: the card's first erase block, formatted when the format's mark (the second "o" of "Format") is
    // there; its alloc_end, from which PCSX2 counts the clusters it loads saves into.
    private const int SuperblockBytes = McLayout.PagesPerBlock * McLayout.PageBytes;
    private const int FormatMarkAt = 0x16;
    private const byte FormatMark = (byte)'o';
    private const int AllocEndAt = 0x38;

    // The most clusters PCSX2 loads into an 8 MB card (its only size for folder cards), the root's first among them.
    private const int MostClusters = 7999;

    // A file of a save no card holds, which isn't read whole.
    private const long MostFileBytes = 8L * 1024 * 1024;

    // Folders are read this many levels down from the card's root, as a card file's are (McListing): a save holds folders
    // 62 deep.
    private const int MostLevels = 64;

    // Windows' moves and deletes of a folder a virus scanner holds for a moment are tried again for up to a second.
    private const int MoveTries = 50;
    private const int DeleteTries = 10;

    // Windows' errors for a file another program holds open, sharing it with none (H1).
    private const int SharingViolation = unchecked((int)0x80070020);
    private const int LockViolation = unchecked((int)0x80070021);

    private const string CardGone = "PCSX2's folder card isn't there.";
    private const string CantOpen = "Windows didn't let Loadout open PCSX2's folder card.";
    private const string Unformatted = "PCSX2's folder card isn't formatted.";
    private const string NotThere = "A save the change deletes isn't on the card.";
    private const string ThereAlready = "A save the change writes is on the card already.";
    private const string ChangedSince = "A save the change deletes isn't the one backed up.";
    private const string CardChangedSince = "The card isn't the one backed up.";
    private const string NotOnCard = "The save isn't on the card.";
    private const string TwoOfName = "Two saves on the card have that name.";
    private const string FolderInside = "A save with a folder inside is copied only with its whole card.";
    private const string CantHoldName = "PCSX2's folder card can't hold a save of that name.";
    private const string NotWritten = "A save Loadout wrote to the card's folder didn't read back as written.";
    private const string ChangedMeanwhile = "The card's folder changed while Loadout wrote to it.";

    private static readonly TimeSpan JapanTime = McLayout.JapanTime;

    // The folders PCSX2's filter gives every game, whose names hold these: the PS2's own (case-sensitive, as Tester E found).
    private static readonly string[] EveryGames = ["DATA-SYSTEM", "BWNETCNF"];

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    // Windows' device names, which no file or folder takes, whatever follows a dot after them.
    private static readonly string[] DeviceNames =
    [
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        .. Enumerable.Range(0, 10).SelectMany(n => new[] { "COM" + n.ToString(CultureInfo.InvariantCulture), "LPT" + n.ToString(CultureInfo.InvariantCulture) }),
        "COM\u00B9", "COM\u00B2", "COM\u00B3", "LPT\u00B9", "LPT\u00B2", "LPT\u00B3",
    ];

    // One read or change of a card folder at a time in Loadout, so a read never meets a write's own folders halfway.
    private static readonly ConcurrentDictionary<string, object> Gates = new(StringComparer.OrdinalIgnoreCase);

    private readonly string _folder = folder;

    private readonly Func<bool> _pcsx2Running = pcsx2Running;

    private readonly object _gate = Gates.GetOrAdd(Path.TrimEndingDirectorySeparator(folder), _ => new object());

    public CardSource Source { get; } = source;

    public CardKind Kind => CardKind.Pcsx2Folder;

    /// <summary>The clock a format's superblock and a whole-card backup's card take their time from.</summary>
    internal TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>True for a card in one of PCSX2's slots (<see cref="Pcsx2Card.InSlot"/>).</summary>
    public bool InSlot { get; init; }

    /// <summary>
    /// Whether PCSX2's settings put the card in one of its slots now (<see cref="Pcsx2Cards.InSlotNow"/>), asked at each read
    /// and again before and during each write, as they may change while PCSX2 runs; null takes <see cref="InSlot"/>.
    /// </summary>
    public Func<bool>? InSlotNow { get; init; }

    /// <summary>Called between a read and the second look at the card's files: tests change them there.</summary>
    internal Action? BetweenReads { get; init; }

    /// <summary>
    /// The card as its folder holds it now, once what a write cut short left is put right (an old save put back only while
    /// PCSX2 isn't running). While PCSX2 runs it is read, and only read; a card in its slot (<see cref="InSlot"/>) stands
    /// only when its files are the same after the read as before it, else it is one for now (<see cref="CardRead.ForNow"/>,
    /// H1), as are its saves' and its whole read. A card in its slot whose files PCSX2 holds while it runs, sharing them with
    /// none (PCSX2 2.8.2; Tester H's H1), is one PCSX2 is using (<see cref="CardRead.InUse"/>), with no saves listed, its
    /// saves for a copy and its whole read refused alike. A card PCSX2 hasn't formatted is
    /// <see cref="CardState.NotFormatted"/>, and a folder that is gone can't be read; a save holding a file another program
    /// has open is listed with why it can't be read.
    /// </summary>
    public Task<CardRead> ReadAsync(CancellationToken ct) => Task.Run(Read, ct);

    public async Task ReadSavesAsync(IReadOnlyList<string> folders, Func<SaveRead, Task> eachSave, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(eachSave);
        var reads = await Task.Run(() => ReadSaves(folders), ct).ConfigureAwait(false);
        foreach (var read in reads)
        {
            ct.ThrowIfCancellationRequested();
            await eachSave(read).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The card built as a <c>.ps2</c> with ECC (<see cref="McChange.BuildPs2"/>) holding every save on this PC's folder, those
    /// with a folder inside too, as PCSX2 shows them; a save that can't be read is left out and named with why. What a write
    /// cut short left is put right first, as a format does, so the backup a format makes holds what it formats. Also of a card
    /// that isn't formatted, so a format keeps what its folder holds. <paramref name="progress"/> gets each save.
    /// </summary>
    public Task<WholeRead> ReadWholeAsPs2Async(IProgress<CardStep>? progress, CancellationToken ct) => Task.Run(() => Whole(progress, ct), ct);

    /// <summary>
    /// Makes the changes, a <see cref="DeleteSave"/> followed by a <see cref="WriteSave"/> of the same folder being one replace:
    /// each save to write is written into a folder of Loadout's and read back, then, PCSX2 asked again to be closed and the
    /// card's saves found as they were read (each folder's files, index and meta entries, with their sizes and times), each
    /// change takes its place in order, <paramref name="progress"/> getting each as it does. Throws, nothing changed:
    /// <see cref="CardChangedException"/> while PCSX2 runs, for a card not formatted or gone, a save to delete that isn't there
    /// or one to write that is, and a save changed meanwhile; <see cref="McChangeException"/> (an
    /// <see cref="InvalidOperationException"/>) for a save with a folder inside or a name the card can't hold
    /// (<see cref="CantHold"/>); <see cref="CardNoRoomException"/> for a save that doesn't fit in the room of a game that sees
    /// it (<see cref="RoomFor"/>), with that game's figures; an <see cref="IOException"/> for a save that doesn't read back. Throws an <see cref="IOException"/> (<see cref="CardTexts.FolderCardCantChange"/>)
    /// when Windows won't make a change, the saves before it done and a replaced save put back. Cancelling stops it only
    /// before anything is written.
    /// </summary>
    public Task ApplyAsync(IReadOnlyList<CardOp> ops, IProgress<CardStep>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ops);
        return Task.Run(() => Apply(ops, progress, ct), ct);
    }

    /// <summary>
    /// Makes the card an empty one, when <see cref="CardRules.Format"/> allows it for the card as it is now: PCSX2's 8 MB
    /// superblock as <see cref="VmcImage"/> formats a card, and every save on this PC's folder gone, those of a card that wasn't
    /// formatted too: moved aside first, so a failure puts them back and a format cut short leaves them for the next read to put
    /// back, and deleted once the superblock is in place; what PCSX2 deleted and the files at the root stay.
    /// <paramref name="backupFile"/> isn't needed. Throws <see cref="CardChangedException"/> while PCSX2 runs (asked again
    /// before the superblock takes its place), for a card gone, and with the reason when it can't be formatted now.
    /// </summary>
    public Task FormatAsync(string? backupFile, CancellationToken ct) => FormatAsync(backupFile, null, ct);

    /// <summary>As the other, only while the card's files are as its whole read listed them in <paramref name="sign"/> (final review A's I1).</summary>
    public Task FormatAsync(string? backupFile, string? sign, CancellationToken ct) => Task.Run(() => Format(sign), ct);

    /// <summary>
    /// Why PCSX2's folder card can't hold a save named <paramref name="folder"/> with <paramref name="files"/> (names a byte a
    /// character), as the text after "left out: ", or null when it can: a name whose bytes aren't UTF-8 (PCSX2 loses them),
    /// that Windows refuses (<c>/ ? *</c>, a byte below 0x20, one of its device names) or PCSX2 skips (<c>_pcsx2_</c>), or
    /// one this PC takes for another, as two files of the save or the save and another of <paramref name="onCard"/> differ
    /// only in case or in what PCSX2 changes in a name.
    /// </summary>
    internal static string? CantHold(string folder, IReadOnlyList<string> files, IEnumerable<string> onCard)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(onCard);
        if (HostName(folder) is not { } host
            || onCard.Any(other => other != folder && string.Equals(HostName(other), host, StringComparison.OrdinalIgnoreCase)))
        {
            return CardTexts.FolderCardCantHold(folder);
        }

        var hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return files.FirstOrDefault(file => HostName(file) is not { } fileHost || !hosts.Add(fileHost)) is { } refused
            ? CardTexts.FolderCardCantHoldFile(refused)
            : null;
    }

    /// <summary>
    /// The room a change to a folder card needs and has, as PCSX2 loads the card (F1): the card's saves
    /// (<paramref name="onCard"/>, a card name and its KB each) less those deleted or replaced (<paramref name="gone"/>), and
    /// those written (<paramref name="writes"/>), against <paramref name="totalKb"/>. When all of them fit in it, as one card,
    /// the room is the card's. Otherwise PCSX2 loads for each game only its own folders and the PS2's (names holding the
    /// game's disc ID, as <c>SLUS-21005</c> in <c>BASLUS-21005KH2S00</c>, or <c>DATA-SYSTEM</c> or <c>BWNETCNF</c>; a folder
    /// without a disc ID is its own game, its name standing for one), so each game a written save is seen by is counted
    /// alone, and the room is that of the game left with the least, <see cref="FolderRoom.PerGame"/> unless that game sees
    /// every save on the card and every one written. With nothing written the room is the card's, and fits (0 free on a card
    /// past what a game sees).
    /// </summary>
    internal static FolderRoom RoomFor(IEnumerable<(string Folder, int Kb)> onCard, int totalKb, IReadOnlyList<(string Folder, int Kb)> writes, IReadOnlyCollection<string> gone)
    {
        ArgumentNullException.ThrowIfNull(onCard);
        ArgumentNullException.ThrowIfNull(writes);
        ArgumentNullException.ThrowIfNull(gone);
        var kept = onCard.Where(save => !gone.Contains(save.Folder) && !writes.Any(write => write.Folder == save.Folder)).ToList();
        var keptKb = kept.Sum(save => (long)save.Kb);
        var needed = writes.Sum(write => (long)write.Kb) + CardRoom.RootKb(kept.Count, writes.Count);
        var free = totalKb - keptKb - CardRoom.RootKb(0, kept.Count);

        // Nothing written needs nothing (G2), also on a card past what a game sees, which then has no room to name: 0 free.
        if (needed <= free || writes.Count == 0)
        {
            return new FolderRoom(Clamp(needed), Clamp(free), PerGame: false);
        }

        FolderRoom? least = null;
        var leastLeft = long.MaxValue;
        foreach (var game in kept.Concat(writes).Select(save => GameOf(save.Folder)).Distinct(StringComparer.Ordinal))
        {
            var written = writes.Where(write => Sees(game, write.Folder)).ToList();
            if (written.Count == 0)
            {
                continue;
            }

            var there = kept.Where(save => Sees(game, save.Folder)).ToList();
            var gameNeeds = written.Sum(write => (long)write.Kb) + CardRoom.RootKb(there.Count, written.Count);
            var gameHas = totalKb - there.Sum(save => (long)save.Kb) - CardRoom.RootKb(0, there.Count);

            // A game that sees every save on the card and every save written is the card: its figures are the card's own. One
            // that doesn't see them all is a game's room (G1), also when it sees every save there now.
            if (gameHas - gameNeeds < leastLeft)
            {
                leastLeft = gameHas - gameNeeds;
                least = new FolderRoom(Clamp(gameNeeds), Clamp(gameHas), PerGame: there.Count < kept.Count || written.Count < writes.Count);
            }
        }

        // Each save written is seen by its own game at least, so there is one.
        return least ?? throw new InvalidOperationException("A save written is seen by no game.");

        // A figure as the news say it: none below 0, as a game whose own folders already pass the room has none free.
        static int Clamp(long kb) => (int)Math.Clamp(kb, 0, int.MaxValue);
    }

    // The game a folder is seen by on its own: the disc ID in its name, else its whole name.
    private static string GameOf(string folder) => SaveNames.DiscIdOf(folder) is not null ? folder.Substring(2, 10) : folder;

    // Whether PCSX2 loads a folder for a game: its name holds the game's disc ID (or name), or is the PS2's own.
    private static bool Sees(string game, string folder) =>
        folder.Contains(game, StringComparison.Ordinal) || EveryGames.Any(each => folder.Contains(each, StringComparison.Ordinal));

    // The name a card name takes on this PC, as PCSX2 makes it; null for one it can't hold (CantHold).
    private static string? HostName(string name)
    {
        if (name.Length is 0 or > McLayout.MostNameBytes || name is "." or ".." || name.Any(character => character is < ' ' or > (char)0xFF or '/' or '?' or '*'))
        {
            return null;
        }

        string text;
        try
        {
            text = StrictUtf8.GetString(Encoding.Latin1.GetBytes(name));
        }
        catch (DecoderFallbackException)
        {
            return null;
        }

        var host = text.ToCharArray();
        for (var i = 0; i < host.Length; i++)
        {
            if (host[i] is '\\' or '%' or ':' or '|' or '"' or '<' or '>')
            {
                host[i] = '_';
            }
        }

        for (var i = host.Length - 1; i >= 0 && host[i] is '.' or ' '; i--)
        {
            host[i] = '_';
        }

        var cleaned = new string(host);
        var dot = cleaned.IndexOf('.', StringComparison.Ordinal);
        var stem = (dot < 0 ? cleaned : cleaned[..dot]).TrimEnd(' ');
        return cleaned.StartsWith(Pcsx2Prefix, StringComparison.OrdinalIgnoreCase) || DeviceNames.Contains(stem, StringComparer.OrdinalIgnoreCase) ? null : cleaned;
    }

    // Whether a card name is changed on this PC: its host name isn't its bytes as UTF-8.
    private static bool Cleaned(string name, string host) => !string.Equals(StrictUtf8.GetString(Encoding.Latin1.GetBytes(name)), host, StringComparison.Ordinal);

    // A host name as the card names it, PCSX2's way: its UTF-8 bytes, cut at 31.
    private static string CardName(string host)
    {
        var bytes = Encoding.UTF8.GetBytes(host);
        return Encoding.Latin1.GetString(bytes, 0, Math.Min(bytes.Length, McLayout.MostNameBytes));
    }

    // A time as the card keeps it: to the second, and as the index can say it (from 1970, Japan time), else the epoch the
    // card's own reader gives for one it can't.
    private static DateTime Normal(DateTime time)
    {
        var utc = time.Kind == DateTimeKind.Local ? time.ToUniversalTime() : DateTime.SpecifyKind(time, DateTimeKind.Utc);
        if (utc > DateTime.MaxValue - JapanTime || utc + JapanTime < DateTime.UnixEpoch)
        {
            return Loadout.Bay.BayWire.PathEpoch;
        }

        return new DateTime(utc.Ticks - (utc.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Utc);
    }

    // A time PCSX2 takes from this PC's file: put on the card as it is, so read 9 hours early.
    private static DateTime HostTime(DateTime utc) => Normal(utc - JapanTime);

    private static DateTime? Shown(DateTime time) => time == Loadout.Bay.BayWire.PathEpoch ? null : time;

    // The KB of files as listed, for a save that doesn't read whole.
    private static int Kb(IReadOnlyList<SaveRowFile> files)
    {
        try
        {
            return CardRoom.SaveKb([.. files.Select(file => (file.Name, file.Size))]);
        }
        catch (OverflowException)
        {
            return int.MaxValue;
        }
    }

    // A file's bytes, also while PCSX2 holds it open for reading and writing, as it keeps a folder card's files while it runs
    // (G1); one another program holds without sharing it still throws.
    internal static byte[] ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0);
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return data;
    }

    // A meta entry: its name (empty when it has none), mode and times; null for none, or one too short to name its file.
    private static MetaEntry? ReadMeta(string path)
    {
        var entry = new byte[McLayout.EntryBytes];
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length < 0x60)
            {
                return null;
            }

            // PCSX2 keeps a folder card's files open while it runs, for reading and writing (G1).
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            stream.ReadAtLeast(entry, entry.Length, throwOnEndOfStream: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        return new MetaEntry(McLayout.ReadName(entry), BinaryPrimitives.ReadUInt16LittleEndian(entry), McLayout.ReadTime(entry.AsSpan(8)), McLayout.ReadTime(entry.AsSpan(0x18)));
    }

    // A save's folder (or a folder in it) as PCSX2 loads it: the name, mode and times from its meta entry, else its host name,
    // PCSX2's mode and its index's times, else this PC's; its files in the index's order (those it doesn't order first, last
    // found first; a second file of one order left out, as PCSX2 leaves it); the folders in it, down to MostLevels from the
    // card's root (a save being level 1), past which the save can't be read; the first problem met; and whether a file in it
    // is held open by another program that shares it with none, as PCSX2 2.8.2 holds a folder card in its slot (H1).
    private static FolderRead ReadFolder(string path, string hostName, int level = 1)
    {
        var info = new DirectoryInfo(path);
        var index = Pcsx2FolderIndex.Read(Path.Combine(path, IndexName));
        var own = ReadMeta(Path.Combine(path, MetaDirectoryName));
        var name = own is { Name.Length: > 0 } ? own.Name : CardName(hostName);
        var created = own?.Created ?? (index?.Root?.Created is { } c ? Pcsx2FolderIndex.Time(c) : HostTime(info.CreationTimeUtc));
        var modified = own?.Modified ?? (index?.Root?.Modified is { } m ? Pcsx2FolderIndex.Time(m) : HostTime(info.LastWriteTimeUtc));

        var files = new List<(int Indexed, ulong Order, FileRead File)>();
        var folders = new List<FolderRead>();
        string? problem = null;
        var held = false;
        try
        {
            var orders = new HashSet<ulong>();
            var unindexed = 0;
            foreach (var file in info.EnumerateFiles())
            {
                if (file.Name.StartsWith(Pcsx2Prefix, StringComparison.Ordinal))
                {
                    continue;
                }

                var entry = index?.Files.GetValueOrDefault(file.Name);
                if (entry?.Order is { } order && !orders.Add(order))
                {
                    continue;
                }

                var meta = ReadMeta(Path.Combine(path, MetaFolderName, file.Name));
                byte[]? data = null;
                try
                {
                    data = file.Length > MostFileBytes ? null : ReadShared(file.FullName);
                    problem ??= data is null ? CardTexts.NotASave : null;
                }
                catch (UnauthorizedAccessException)
                {
                    problem ??= CardTexts.FolderCardFileRefused;
                }
                catch (IOException ex)
                {
                    problem ??= CardTexts.FolderCardFileInUse;
                    held |= HeldOpen(ex);
                }

                var read = new FileRead(
                    meta is { Name.Length: > 0 } ? meta.Name : CardName(file.Name),
                    meta?.Mode ?? DefaultFileMode,
                    meta?.Created ?? (entry?.Created is { } fc ? Pcsx2FolderIndex.Time(fc) : HostTime(file.CreationTimeUtc)),
                    meta?.Modified ?? (entry?.Modified is { } fm ? Pcsx2FolderIndex.Time(fm) : HostTime(file.LastWriteTimeUtc)),
                    file.Length,
                    data);
                files.Add(entry?.Order is { } at ? (1, at, read) : (0, (ulong)(int.MaxValue - ++unindexed), read));
            }

            // A link to a folder elsewhere isn't followed, so a link back to the card can't loop.
            foreach (var inside in info.EnumerateDirectories())
            {
                if (inside.Name.StartsWith(Pcsx2Prefix, StringComparison.Ordinal) || inside.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    continue;
                }

                if (level + 1 >= MostLevels)
                {
                    problem ??= CardTexts.FolderCardTooDeep;
                    break;
                }

                var read = ReadFolder(inside.FullName, inside.Name, level + 1);
                folders.Add(read);
                problem ??= read.Problem;
                held |= read.Held;
            }
        }
        catch (UnauthorizedAccessException)
        {
            problem ??= CardTexts.FolderCardFileRefused;
        }
        catch (IOException ex)
        {
            problem ??= CardTexts.FolderCardFileInUse;
            held |= HeldOpen(ex);
        }

        var ordered = files.OrderBy(file => file.Indexed).ThenBy(file => file.Order).Select(file => file.File).ToList();
        if (ordered.Select(file => file.Name).Concat(folders.Select(inside => inside.Name)).Distinct(StringComparer.Ordinal).Count() != ordered.Count + folders.Count)
        {
            problem ??= CardTexts.NotASave;
        }

        return new FolderRead(path, name, own?.Mode ?? DefaultFolderMode, created, modified, ordered, folders, problem) { Held = held };
    }

    // H1: whether a file couldn't be opened as another program holds it sharing it with none (Windows' sharing or lock
    // violation), as PCSX2 2.8.2 holds the files of a folder card in its slot while it runs.
    private static bool HeldOpen(IOException ex) => ex.HResult is SharingViolation or LockViolation;

    // A top folder's row: what reads of it.
    private static SaveRow Row(FolderRead folder)
    {
        var files = folder.Files.Select(file => new SaveRowFile(file.Name, file.Size, Shown(file.Modified))).ToList();
        var holdsFolder = folder.Folders.Count > 0;
        if (folder.Save is { } save)
        {
            return new SaveRow(folder.Name, folder.Sys, folder.Kb, Shown(folder.Modified), files, holdsFolder ? CardTexts.HoldsFolder : null)
            {
                ContentHash = save.ContentHash,
                HoldsFolder = holdsFolder,
            };
        }

        return new SaveRow(folder.Name, folder.Sys, folder.Kb, Shown(folder.Modified), files, folder.Problem) { HoldsFolder = holdsFolder };
    }

    // The facts of the card by its own launchers' settings, those that read; it has no root files of PCSX2's.
    private static CardFacts Facts(IReadOnlyList<FolderRead> folders, IReadOnlyList<SaveRow> rows)
    {
        var topFolders = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var folder in folders)
        {
            topFolders.TryAdd(folder.Name, [.. folder.Files.Select(file => file.Name)]);
        }

        var launcherFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in CardFacts.LauncherFilesOn(topFolders, []))
        {
            var slash = file.IndexOf('/', StringComparison.Ordinal);
            if (slash > 0
                && folders.FirstOrDefault(folder => folder.Name == file[..slash]) is { } top
                && top.Files.FirstOrDefault(each => each.Name == file[(slash + 1)..])?.Data is { } data)
            {
                launcherFiles.TryAdd(file, data);
            }
        }

        return CardFacts.OfImage(CardKind.Pcsx2Folder, topFolders, [], launcherFiles, multiInstall: false) with
        {
            FolderKb = rows.DistinctBy(row => row.Folder).ToDictionary(row => row.Folder, row => row.Kb, StringComparer.Ordinal),
        };
    }

    // A file written new and flushed to the disk.
    private static void WriteNew(string path, ReadOnlySpan<byte> bytes)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    // A folder moved by name, tried again while something holds it for a moment; never over something there.
    private static void Move(string from, string to)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Move(from, to);
                return;
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < MoveTries && Directory.Exists(from) && !Path.Exists(to))
            {
                Thread.Sleep(20);
            }
        }
    }

    private static void TryMove(string from, string to)
    {
        try
        {
            Move(from, to);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The next read puts it back, or deletes it.
        }
    }

    // A folder of Loadout's deleted, read-only files too; one that stays is deleted at the next read.
    private static void DeleteTree(string path)
    {
        for (var attempt = 1; attempt <= DeleteTries; attempt++)
        {
            try
            {
                if (!Directory.Exists(path))
                {
                    return;
                }

                // A link to a folder elsewhere goes alone, and nothing it links to changes.
                if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                {
                    Directory.Delete(path);
                    return;
                }

                foreach (var file in Directory.EnumerateFiles(path, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }

                Directory.Delete(path, recursive: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(20);
            }
        }
    }

    // The changes as the saves they are: a delete followed by a write of the same folder is one replace.
    private static List<Unit> Units(IReadOnlyList<CardOp> ops)
    {
        var units = new List<Unit>();
        for (var i = 0; i < ops.Count; i++)
        {
            switch (ops[i])
            {
                case DeleteSave delete when i + 1 < ops.Count && ops[i + 1] is WriteSave write && write.Save.Folder == delete.Folder:
                    units.Add(new Unit(TitleOf(write, delete), delete.Folder, write.Save) { DeleteHash = delete.ContentHash });
                    i++;
                    break;
                case DeleteSave delete:
                    units.Add(new Unit(TitleOf(null, delete), delete.Folder, null) { DeleteHash = delete.ContentHash });
                    break;
                case WriteSave write:
                    units.Add(new Unit(TitleOf(write, null), null, write.Save));
                    break;
                default:
                    throw new ArgumentException("A change Loadout doesn't make to a card.", nameof(ops));
            }
        }

        return units;
    }

    // A change's title for its steps and news: the job's, else the written save's icon.sys title, else its folder's name.
    private static string TitleOf(WriteSave? write, DeleteSave? delete)
    {
        if (write is { Title.Length: > 0 })
        {
            return write.Title;
        }

        if (delete is { Title.Length: > 0 })
        {
            return delete.Title;
        }

        if (write is null)
        {
            return delete!.Folder;
        }

        var iconSys = write.Save.Files.FirstOrDefault(file => file.Name == "icon.sys");
        return SaveNames.Title(iconSys is null ? null : IconSys.Parse(iconSys.Data), write.Save.Folder, _ => null);
    }

    // Whether a save read back is the save written, as the card keeps it.
    private static bool SameAsWritten(SaveContent written, SaveContent read) =>
        read.Folder == written.Folder
        && read.Mode == McChange.FolderMode(written.Mode)
        && read.Created == Normal(written.Created)
        && read.Modified == Normal(written.Modified)
        && read.Folders.Count == 0
        && read.Files.Count == written.Files.Count
        && read.Files.Zip(written.Files).All(pair =>
            pair.First.Name == pair.Second.Name
            && pair.First.Mode == McChange.FileMode(pair.Second.Mode)
            && pair.First.Created == Normal(pair.Second.Created)
            && pair.First.Modified == Normal(pair.Second.Modified)
            && pair.First.Data.AsSpan().SequenceEqual(pair.Second.Data));

    // Whether a .ps2 holds a save's names (McChange.BuildPs2's own rule): its own, and those in it and its folders, each
    // once in its folder.
    private static bool Holdable(SaveContent save)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        return PsTwoName(save.Folder)
            && save.Files.Select(file => file.Name).Concat(save.Folders.Select(inside => inside.Folder)).All(name => PsTwoName(name) && names.Add(name))
            && save.Folders.All(Holdable);

        static bool PsTwoName(string name) =>
            name.Length is > 0 and <= McLayout.MostNameBytes && name is not ("." or "..") && !name.Any(character => character is '/' or '\0' or > (char)0xFF);
    }

    // The KB of a folder's files as listed, for one that doesn't read whole.
    private static int ListedKb(IReadOnlyList<FileRead> files) => Kb([.. files.Select(file => new SaveRowFile(file.Name, file.Size, null))]);

    // What this PC's folder holds of the card: whether it is formatted, the room PCSX2 loads saves into, and every save's
    // folder. Throws for a card folder that is gone or can't be opened.
    private CardScan Scan()
    {
        var superblock = new byte[SuperblockBytes];
        var formatted = false;
        var allocEnd = 0u;
        var path = Path.Combine(_folder, SuperblockName);
        if (File.Exists(path))
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.ReadAtLeast(superblock, superblock.Length, throwOnEndOfStream: false) == superblock.Length)
            {
                formatted = superblock[FormatMarkAt] == FormatMark;
                allocEnd = BinaryPrimitives.ReadUInt32LittleEndian(superblock.AsSpan(AllocEndAt));
            }
        }

        var folders = new List<FolderRead>();
        foreach (var save in new DirectoryInfo(_folder).EnumerateDirectories())
        {
            if (!save.Name.StartsWith(Pcsx2Prefix, StringComparison.Ordinal))
            {
                folders.Add(ReadFolder(save.FullName, save.Name));
            }
        }

        // PCSX2 loads saves into (alloc_end / 1000) * 1000 - 1 clusters, the root's first among them.
        var clusters = Math.Min(MostClusters, (long)(allocEnd / 1000 * 1000) - 1);
        return new CardScan(formatted, (int)Math.Max(0, clusters - 1), folders);
    }

    // Why the card's folder can't be read, without naming a folder of this PC.
    private static string Why(Exception ex) => ex is DirectoryNotFoundException ? CardGone : CantOpen;

    // The card's top folders' names on this PC, each by its card name.
    private Dictionary<string, List<string>> TopFolders()
    {
        var tops = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var save in new DirectoryInfo(_folder).EnumerateDirectories())
        {
            if (!save.Name.StartsWith(Pcsx2Prefix, StringComparison.Ordinal))
            {
                var name = ReadMeta(Path.Combine(save.FullName, MetaDirectoryName)) is { Name.Length: > 0 } meta ? meta.Name : CardName(save.Name);
                (tops.TryGetValue(name, out var paths) ? paths : tops[name] = []).Add(save.FullName);
            }
        }

        return tops;
    }

    // A folder of Loadout's not yet there: _pcsx2_loadout_1, _2 and on.
    private string NewPlace()
    {
        for (var n = 1; ; n++)
        {
            var path = Path.Combine(_folder, LoadoutPrefix + n.ToString(CultureInfo.InvariantCulture));
            if (!Path.Exists(path))
            {
                return path;
            }
        }
    }

    // What a write cut short left: Loadout's folders deleted, but a save a replace or a format moved aside, whose place is
    // empty, put back (only with putBack: not while PCSX2 runs, which wouldn't know it), and a format's new superblock deleted.
    private void Tidy(bool putBack)
    {
        try
        {
            if (!Directory.Exists(_folder))
            {
                return;
            }

            foreach (var path in Directory.GetDirectories(_folder, LoadoutPrefix + "*"))
            {
                var name = Path.GetFileName(path);
                if (!name.StartsWith(LoadoutPrefix, StringComparison.Ordinal))
                {
                    continue;
                }

                if (name.StartsWith(AsidePrefix, StringComparison.Ordinal) && name.Length > AsidePrefix.Length
                    && Path.Combine(_folder, name[AsidePrefix.Length..]) is var place && !Path.Exists(place))
                {
                    if (putBack)
                    {
                        TryMove(path, place);
                    }

                    continue;
                }

                DeleteTree(path);
            }

            foreach (var file in Directory.GetFiles(_folder, LoadoutPrefix + "*"))
            {
                if (Path.GetFileName(file).StartsWith(LoadoutPrefix, StringComparison.Ordinal))
                {
                    BackupFiles.TryDelete(file);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // What can't be tidied now is at the next read.
        }
    }

    private CardRead Read()
    {
        lock (_gate)
        {
            // PCSX2 holds only a card its settings put in a slot: one in no slot reads as when it is closed (the owner's call 7).
            var running = Holds();
            Tidy(putBack: !running);
            var reason = running ? CardTexts.Pcsx2Running : null;
            var before = Look(running);
            var read = ReadScan(reason, out var held);

            // Tester H's H1: PCSX2 holds the card in its slot while it runs, sharing its files with none: it says so once.
            return (before is not null && (held || before.Held) ? CardImage.CantRead(CardTexts.Pcsx2UsingCard, reason) with { InUse = true }
                : Changed(before) ? CardImage.CantRead(CardTexts.Pcsx2WritingIt, reason) with { ForNow = true }
                : read) with { Pcsx2Holds = running };
        }
    }

    // The card as its folder holds it now, Read's read, and whether a file of it, its superblock included, is held open by
    // another program that shares it with none.
    private CardRead ReadScan(string? reason, out bool held)
    {
        CardScan scan;
        try
        {
            scan = Scan();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            held = ex is IOException io && HeldOpen(io);
            return CardImage.CantRead(Why(ex), reason);
        }

        held = scan.Folders.Any(folder => folder.Held);

        // What its saves take on this PC, the root's entries among them; a card PCSX2 hasn't formatted loads none of them.
        var used = scan.Folders.Sum(folder => (long)folder.Kb) + CardRoom.RootKb(0, scan.Folders.Count);
        if (!scan.Formatted)
        {
            return new CardRead(CardState.NotFormatted, null, null, [], null, reason, null) { OnThisPcKb = scan.Folders.Count > 0 ? Capped(used) : null };
        }

        // Past what PCSX2 loads for one game, the card has no single free figure: each game sees its own (RoomFor).
        var rows = scan.Folders.Select(Row).ToList();
        var fits = used <= scan.TotalKb;
        return new CardRead(CardState.Ready, fits ? (int)(scan.TotalKb - used) : null, scan.TotalKb, rows, Facts(scan.Folders, rows), reason, null)
        {
            OnThisPcKb = fits ? null : Capped(used),
        };

        static int Capped(long kb) => (int)Math.Min(kb, int.MaxValue);
    }

    // The saves for a copy; while PCSX2 holds the card in its slot (H1), none, each "PCSX2 is using the card while it runs".
    private List<SaveRead> ReadSaves(IReadOnlyList<string> folders)
    {
        lock (_gate)
        {
            var before = Look(Holds());
            Dictionary<string, List<string>> tops;
            try
            {
                tops = TopFolders();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return [.. folders.Select(folder => new SaveRead(folder, null, Why(ex)))];
            }

            List<SaveRead> reads =
            [
                .. folders.Select(folder => tops.GetValueOrDefault(folder) switch
                {
                    null => new SaveRead(folder, null, NotOnCard),
                    [var path] => ReadFolder(path, Path.GetFileName(path)) is var read && read.Save is { } save
                        ? new SaveRead(folder, save.Folders.Count > 0 ? null : save, save.Folders.Count > 0 ? CardTexts.HoldsFolder : null)
                        : new SaveRead(folder, null, read.Problem),
                    _ => new SaveRead(folder, null, CardTexts.NotASave),
                }),
            ];
            return before is { Held: true } ? [.. folders.Select(folder => new SaveRead(folder, null, CardTexts.Pcsx2UsingCard))]
                : Changed(before) ? [.. folders.Select(folder => new SaveRead(folder, null, CardTexts.Pcsx2WritingIt))]
                : reads;
        }
    }

    // H1: while PCSX2 runs, what a card in its slot holds on this PC, every file and folder in its folder in order with each
    // file's size, last-write time and bytes, looked at before a read, and whether PCSX2 holds any of them open, sharing it
    // with none (Tester H's H1); null while a read stands alone (PCSX2 closed, or the card not in a slot, which PCSX2 doesn't
    // hold).
    private Looked? Look(bool holds) => holds ? LookAtFiles() : null;

    // H1: true when the card's files changed since the look before a read, as PCSX2 wrote them meanwhile.
    private bool Changed(Looked? before)
    {
        if (before is null)
        {
            return false;
        }

        BetweenReads?.Invoke();
        return LookAtFiles().Hash != before.Hash;
    }

    // The card folder's files and folders as Look says, bytes too, as one SHA-256: a file that can't be read counts by its
    // size and time, and one held open by another program that shares it with none is noted (H1).
    private Looked LookAtFiles()
    {
        var held = false;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, MaxRecursionDepth = MostLevels };
            foreach (var entry in new DirectoryInfo(_folder).EnumerateFileSystemInfos("*", options).OrderBy(entry => entry.FullName, StringComparer.Ordinal))
            {
                hash.AppendData(Encoding.UTF8.GetBytes(entry.FullName + "\0"));
                if (entry is FileInfo file)
                {
                    hash.AppendData(Encoding.UTF8.GetBytes(file.Length.ToString(CultureInfo.InvariantCulture) + "\0" + file.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture) + "\0"));
                    try
                    {
                        hash.AppendData(file.Length > MostFileBytes ? [] : ReadShared(file.FullName));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        hash.AppendData("\0unread\0"u8);
                        held |= ex is IOException io && HeldOpen(io);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            hash.AppendData(Encoding.UTF8.GetBytes("\0gone\0" + ex.GetType().Name));
        }

        return new Looked(Convert.ToHexString(hash.GetHashAndReset()), held);
    }

    private WholeRead Whole(IProgress<CardStep>? progress, CancellationToken ct)
    {
        lock (_gate)
        {
            // What a write cut short left is put right first, as a format does, so a format's backup holds what it formats.
            var holds = Holds();
            Tidy(putBack: !holds);
            var before = Look(holds);
            CardScan scan;
            try
            {
                scan = Scan();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new IOException(holds && ex is IOException io && HeldOpen(io) ? CardTexts.Pcsx2UsingCard : Why(ex), ex);
            }

            // H1: PCSX2 holds the card in its slot while it runs: no whole read with its saves left out.
            if (holds && (before!.Held || scan.Folders.Any(folder => folder.Held)))
            {
                throw new IOException(CardTexts.Pcsx2UsingCard);
            }

            if (Changed(before))
            {
                throw new IOException(CardTexts.Pcsx2WritingIt);
            }

            var saves = new List<SaveContent>();
            var unread = new List<(string Title, string Why)>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < scan.Folders.Count; i++)
            {
                var folder = scan.Folders[i];
                var title = SaveNames.Title(folder.Sys, folder.Name, _ => null);
                progress?.Report(new CardStep(i, scan.Folders.Count, title));
                ct.ThrowIfCancellationRequested();
                if (folder.Save is { } save && Holdable(save) && names.Add(save.Folder))
                {
                    saves.Add(save);
                }
                else
                {
                    unread.Add((title, folder.Problem ?? CardTexts.NotASave));
                }
            }

            return new WholeRead(McChange.BuildPs2(new CardContents(saves, []), Clock.GetUtcNow()), scan.Folders.Count, unread) { Sign = Fingerprint() };
        }
    }

    private void Apply(IReadOnlyList<CardOp> ops, IProgress<CardStep>? progress, CancellationToken ct)
    {
        if (Holds())
        {
            throw Refused();
        }

        lock (_gate)
        {
            Tidy(putBack: true);
            var units = Units(ops);
            CardScan scan;
            string? read;
            try
            {
                read = Fingerprint();
                scan = Scan();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new CardChangedException(Why(ex), ex);
            }

            if (!scan.Formatted)
            {
                throw new CardChangedException(Unformatted);
            }

            // A card in no slot, changed while PCSX2 runs (call 7): never while a file of it is held open by another program.
            RefuseIfHeld(scan.Folders.Any(folder => folder.Held));
            var places = Check(units, scan);
            ct.ThrowIfCancellationRequested();

            var staged = new string?[units.Count];
            try
            {
                for (var i = 0; i < units.Count; i++)
                {
                    if (units[i].Write is { } write)
                    {
                        staged[i] = NewPlace();
                        Stage(staged[i]!, write);
                    }
                }

                // Checked again right before the saves take their place.
                if (Holds())
                {
                    throw Refused();
                }

                if (read is null || Fingerprint() != read)
                {
                    throw new CardChangedException(ChangedMeanwhile);
                }

                RefuseIfHeld(false);

                for (var i = 0; i < units.Count; i++)
                {
                    progress?.Report(new CardStep(i, units.Count, units[i].Title));
                    try
                    {
                        Commit(units[i], units[i].Delete is { } delete ? places[delete] : null, staged[i]);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        throw new IOException(CardTexts.FolderCardCantChange, ex);
                    }
                }
            }
            finally
            {
                foreach (var path in staged.OfType<string>())
                {
                    DeleteTree(path);
                }
            }
        }
    }

    // True while PCSX2 holds the card: PCSX2 runs, and its settings put the card in a slot now (InSlotNow, else InSlot). A card
    // in no slot is read and changed while PCSX2 runs as when it is closed (the owner's call 7).
    private bool Holds() => _pcsx2Running() && (InSlotNow?.Invoke() ?? InSlot);

    // The refusal of a write while PCSX2 holds the card: one read in no slot says it is in a slot now.
    private CardChangedException Refused() => new(InSlot ? CardTexts.Pcsx2Running : CardTexts.Pcsx2SlotNow) { Held = true };

    // While PCSX2 runs, a write to a card in no slot is refused when a file of it is held open by another program that shares
    // it with none, as PCSX2 holds a card in its slot: as the scan found (heldInScan), or, just before the change takes its
    // place, as a look at every file finds it now (call 7).
    private void RefuseIfHeld(bool heldInScan)
    {
        if (_pcsx2Running() && (heldInScan || LookAtFiles().Held))
        {
            throw new CardChangedException(CardTexts.CardFileOpen) { Held = true };
        }
    }

    // The card's saves as this PC lists them, to tell one changed meanwhile, as a card file is compared byte for byte: each
    // save's folders and files (its index and meta entries among them), each file with its size and time; null when they
    // can't be listed.
    private string? Fingerprint()
    {
        try
        {
            var lines = new List<string>();
            var inside = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, MaxRecursionDepth = MostLevels };
            foreach (var save in new DirectoryInfo(_folder).EnumerateDirectories())
            {
                if (save.Name.StartsWith(Pcsx2Prefix, StringComparison.Ordinal))
                {
                    continue;
                }

                lines.Add(save.Name + "/");
                foreach (var entry in save.EnumerateFileSystemInfos("*", inside))
                {
                    var at = Path.GetRelativePath(_folder, entry.FullName);
                    lines.Add(entry is FileInfo file ? string.Create(CultureInfo.InvariantCulture, $"{at}|{file.Length}|{file.LastWriteTimeUtc.Ticks}") : at + "/");
                }
            }

            lines.Sort(StringComparer.Ordinal);
            return string.Join('\n', lines);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // The card's folder of each save a change deletes, once each change is checked against the card as it is now: a save to
    // delete there and, when the job backed it up, still the one it backed up, one to write not there (but for a replace), with no folder inside, a name the card holds and that no other
    // save there takes on this PC, and room for it.
    private static Dictionary<string, string> Check(List<Unit> units, CardScan scan)
    {
        var present = new Dictionary<string, FolderRead>(StringComparer.Ordinal);
        var twice = new HashSet<string>(StringComparer.Ordinal);
        foreach (var folder in scan.Folders)
        {
            if (!present.TryAdd(folder.Name, folder))
            {
                twice.Add(folder.Name);
            }
        }

        var hosts = scan.Folders.Select(folder => Path.GetFileName(folder.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var onCard = scan.Folders.Select(folder => (folder.Name, folder.Kb)).ToList();
        var places = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var unit in units)
        {
            if (unit.Delete is { } deleted)
            {
                if (twice.Contains(deleted))
                {
                    throw new McChangeException(TwoOfName);
                }

                if (!present.Remove(deleted, out var there))
                {
                    throw new CardChangedException(NotThere);
                }

                // Final review A's I1: the save deleted or replaced must still be the one the job backed up.
                if (unit.DeleteHash is { } hash
                    && !string.Equals(ReadFolder(there.Path, Path.GetFileName(there.Path)).Save?.ContentHash, hash, StringComparison.OrdinalIgnoreCase))
                {
                    throw new CardChangedException(ChangedSince);
                }

                places[deleted] = there.Path;
                hosts.Remove(Path.GetFileName(there.Path));
                onCard.RemoveAt(onCard.FindIndex(save => save.Name == deleted));
            }

            if (unit.Write is not { } save)
            {
                continue;
            }

            if (present.ContainsKey(save.Folder) || twice.Contains(save.Folder))
            {
                throw new CardChangedException(ThereAlready);
            }

            if (save.Folders.Count > 0)
            {
                throw new McChangeException(FolderInside);
            }

            if (CantHold(save.Folder, [.. save.Files.Select(file => file.Name)], []) is not null || !hosts.Add(HostName(save.Folder)!))
            {
                throw new McChangeException(CantHoldName);
            }

            // The room as PCSX2 loads the card for the games that see this save (F1), the changes before it made.
            var kb = CardRoom.SaveKb(save);
            if (RoomFor(onCard, scan.TotalKb, [(save.Folder, kb)], []) is { Fits: false } room)
            {
                throw new CardNoRoomException(unit.Title, room.NeededKb, room.FreeKb) { PerGame = room.PerGame };
            }

            present[save.Folder] = new FolderRead(string.Empty, save.Folder, 0, default, default, [], [], null);
            onCard.Add((save.Folder, kb));
        }

        return places;
    }

    // A save written into a folder of Loadout's, as PCSX2 lays it out, and read back.
    private static void Stage(string path, SaveContent save)
    {
        var folderHost = HostName(save.Folder)!;
        try
        {
            Write(path, save, folderHost);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException(CardTexts.FolderCardCantChange, ex);
        }

        if (ReadFolder(path, folderHost).Save is not { } read || !SameAsWritten(save, read))
        {
            throw new IOException(NotWritten);
        }
    }

    // A save's folder, files, meta entries and index, as PCSX2 lays them out: each file in the save's order, under its host
    // name; a meta entry for a mode PCSX2's default doesn't give or a name it changes (each file's, when the folder's name
    // changes); the index's keys always quoted.
    private static void Write(string path, SaveContent save, string folderHost)
    {
        var folderCleaned = Cleaned(save.Folder, folderHost);
        var folderMode = McChange.FolderMode(save.Mode);
        var (created, modified) = (Normal(save.Created), Normal(save.Modified));
        Directory.CreateDirectory(path);
        if (folderMode != DefaultFolderMode || folderCleaned)
        {
            WriteNew(Path.Combine(path, MetaDirectoryName), McChange.EntryOf(folderMode, (uint)(2 + save.Files.Count), created, modified, 0, 0, save.Folder));
        }

        var indexed = new List<(string Host, DateTime Created, DateTime Modified)>();
        for (var i = 0; i < save.Files.Count; i++)
        {
            var file = save.Files[i];
            var host = HostName(file.Name)!;
            var mode = McChange.FileMode(file.Mode);
            var (fileCreated, fileModified) = (Normal(file.Created), Normal(file.Modified));
            WriteNew(Path.Combine(path, host), file.Data);
            if (mode != DefaultFileMode || folderCleaned || Cleaned(file.Name, host))
            {
                Directory.CreateDirectory(Path.Combine(path, MetaFolderName));
                var first = file.Data.Length == 0 ? McLayout.EndOfChain : 0;
                WriteNew(Path.Combine(path, MetaFolderName, host), McChange.EntryOf(mode, (uint)file.Data.Length, fileCreated, fileModified, first, 0, file.Name));
            }

            indexed.Add((host, fileCreated, fileModified));
        }

        WriteNew(Path.Combine(path, IndexName), Encoding.UTF8.GetBytes(Pcsx2FolderIndex.Text(created, modified, indexed)));
    }

    // One change taking its place: a deleted save moved away, then deleted; a written one moved in; a replaced one moved
    // aside, the new one moved in (the old one put back if it can't be), then the old one deleted.
    private void Commit(Unit unit, string? there, string? staged)
    {
        if (unit.Write is null)
        {
            var away = NewPlace();
            Move(there!, away);
            DeleteTree(away);
            return;
        }

        var place = Path.Combine(_folder, HostName(unit.Write.Folder)!);
        if (there is null)
        {
            Move(staged!, place);
            return;
        }

        var aside = Path.Combine(_folder, AsidePrefix + Path.GetFileName(there));
        Move(there, aside);
        try
        {
            Move(staged!, place);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryMove(aside, there);
            throw;
        }

        DeleteTree(aside);
    }

    private void Format(string? sign)
    {
        if (Holds())
        {
            throw Refused();
        }

        lock (_gate)
        {
            Tidy(putBack: true);
            if (sign is not null && Fingerprint() != sign)
            {
                throw new CardChangedException(CardChangedSince);
            }
            CardScan scan;
            try
            {
                scan = Scan();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new CardChangedException(Why(ex), ex);
            }

            RefuseIfHeld(scan.Folders.Any(folder => folder.Held));
            var facts = Facts(scan.Folders, [.. scan.Folders.Select(Row)]);
            if (CardRules.Format(facts, null, unformatted: !scan.Formatted, unlistable: false, pcsx2Running: false).Refusal is { } refusal)
            {
                throw new CardChangedException(refusal);
            }

            // The saves are moved aside as a replace's old save is (F5): whatever stops the format before its superblock takes
            // its place, even Loadout ending, the next read puts them back, and none is deleted until it has.
            var superblock = Path.Combine(_folder, NewSuperblockName);
            var away = new List<(string From, string To)>();
            try
            {
                BackupFiles.TryDelete(superblock);
                WriteNew(superblock, VmcImage.Create(VmcImage.DefaultSize, Clock.GetUtcNow()).AsSpan(0, SuperblockBytes));
                foreach (var folder in scan.Folders)
                {
                    var to = Path.Combine(_folder, AsidePrefix + Path.GetFileName(folder.Path));
                    Move(folder.Path, to);
                    away.Add((folder.Path, to));
                }

                // Checked again right before the superblock takes its place.
                if (Holds())
                {
                    throw Refused();
                }

                RefuseIfHeld(false);

                File.Move(superblock, Path.Combine(_folder, SuperblockName), overwrite: true);
            }
            catch (CardChangedException)
            {
                PutBack();
                throw;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                PutBack();
                throw new IOException(CardTexts.FolderCardCantChange, ex);
            }

            // Formatted: each save moved aside becomes one of Loadout's to delete, so no read puts it back.
            foreach (var (_, aside) in away)
            {
                var gone = NewPlace();
                TryMove(aside, gone);
                DeleteTree(Directory.Exists(gone) ? gone : aside);
            }

            // The format didn't take place: its saves back where they were, its superblock gone.
            void PutBack()
            {
                foreach (var (from, to) in away)
                {
                    TryMove(to, from);
                }

                BackupFiles.TryDelete(superblock);
            }
        }
    }

    /// <summary>
    /// The room a change to a folder card needs and has (<see cref="RoomFor"/>), in KB: the card's own, or, with
    /// <see cref="PerGame"/>, that of the game left with the least, as the card holds more than one game sees.
    /// </summary>
    internal sealed record FolderRoom(int NeededKb, int FreeKb, bool PerGame)
    {
        public bool Fits => NeededKb <= FreeKb;
    }

    // A meta entry's name (empty for none), mode and times.
    private sealed record MetaEntry(string Name, ushort Mode, DateTime Created, DateTime Modified);

    // A file of a save as PCSX2 loads it, and its bytes; null when they can't be read.
    private sealed record FileRead(string Name, ushort Mode, DateTime Created, DateTime Modified, long Size, byte[]? Data);

    // A folder as PCSX2 loads it (see ReadFolder), and its save when it reads whole.
    private sealed record FolderRead(
        string Path, string Name, ushort Mode, DateTime Created, DateTime Modified, IReadOnlyList<FileRead> Files, IReadOnlyList<FolderRead> Folders, string? Problem)
    {
        /// <summary>True when a file in it is held open by another program that shares it with none (H1).</summary>
        public bool Held { get; init; }

        public SaveContent? Save => Problem is null
            ? new SaveContent(Name, Mode, Created, Modified, [.. Files.Select(file => new SaveFile(file.Name, file.Data!, file.Mode, file.Created, file.Modified))])
            {
                Folders = [.. Folders.Select(inside => inside.Save!)],
            }
            : null;

        // Its icon.sys, when it has one that reads.
        public IconSys? Sys => Files.FirstOrDefault(file => file.Name == "icon.sys")?.Data is { } data ? IconSys.Parse(data) : null;

        // The room it takes: as a save, or its files as listed when it doesn't read whole.
        public int Kb => Save is { } save ? CardRoom.SaveKb(save) : ListedKb(Files);
    }

    // What the card's folder holds: whether it is formatted, its room in KB, and its saves' folders.
    private sealed record CardScan(bool Formatted, int TotalKb, IReadOnlyList<FolderRead> Folders);

    // A look at the card's files before a read (Look): their fingerprint, and whether PCSX2 holds any of them (H1).
    private sealed record Looked(string Hash, bool Held);

    // One save's change: its title, the save it deletes, and the save it writes (both for a replace); the ContentHash the
    // save it deletes must have, as the job backed it up.
    private sealed record Unit(string Title, string? Delete, SaveContent? Write)
    {
        public string? DeleteHash { get; init; }
    }
}
