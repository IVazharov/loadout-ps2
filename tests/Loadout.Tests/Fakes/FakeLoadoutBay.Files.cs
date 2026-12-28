using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text;
using Loadout.Bay;
using Loadout.Files;

namespace Loadout.Fakes;

/// <summary>
/// The commands PS2 Setup's Files tab adds (PATH_BROWSE, PATH_CLASSES, PLACE_SPACE, PART_LIST), served from <see cref="PathFiles"/> and
/// <see cref="PathFolders"/> as <c>ps2/src/browse.c</c> answers them, with the guard's answers a test sets in
/// <see cref="Verdicts"/>, and the places' room in <see cref="PlaceSpaces"/>.
/// </summary>
public sealed partial class FakeLoadoutBay
{
    // The file whose .part this connection's last PATH_WRITE wrote, until its commit or a failed chunk: a commit of 0 bytes
    // never takes it for an empty file.
    private string? _pathPart;

    /// <summary>
    /// False answers PATH_BROWSE and PATH_CLASSES as a Loadout Bay before 0.12.0-dev.257 (-ENOSYS), and a PATH_COMMIT of 0
    /// bytes with no <c>.part</c> -ENOENT, as such a Loadout Bay did.
    /// </summary>
    public bool KnowsBrowse { get; set; } = true;

    /// <summary>
    /// The guard's class of a change to a path, with its reason: PATH_BROWSE asks it for each entry (a folder's path ending in
    /// '/'), and for a new file and a new folder made in a folder with the folder's path and <c>/*</c> or <c>/*/</c>;
    /// PATH_CLASSES for each item's path (a folder's ending in '/'). Free by default.
    /// </summary>
    public Func<string, BayVerdict> Verdicts { get; set; } = _ => new BayVerdict(BayPathClass.Free, string.Empty);

    /// <summary>Whether a delete keeps the file at a path as its <c>.bak</c>; none by default.</summary>
    public Func<string, bool> KeepsAsBak { get; set; } = _ => false;

    /// <summary>Each PATH_CLASSES request's paths, as sent (a folder's ending in '/').</summary>
    public Recorded<IReadOnlyList<string>> ClassesRequests { get; } = new();

    /// <summary>The most paths one PATH_CLASSES reply answers, as Loadout Bay's reply room or table may end it early.</summary>
    public int ClassesAnswered { get; set; } = int.MaxValue;

    /// <summary>Values a PATH_CLASSES reply carries past the paths it was sent, as a Loadout Bay with a fault would: none by default.</summary>
    public int ClassesExtra { get; set; }

    /// <summary>
    /// The entry a PATH_BROWSE page starts from, given the one asked for: that one by default; a Loadout Bay with a fault
    /// starts elsewhere.
    /// </summary>
    public Func<uint, uint> BrowseFrom { get; set; } = first => first;

    /// <summary>False answers PLACE_SPACE as a Loadout Bay before 0.12.0-dev.265 (-ENOSYS); <see cref="KnowsBrowse"/> false does too.</summary>
    public bool KnowsPlaceSpace { get; set; } = true;

    /// <summary>
    /// The USB stick in the PS2 as PATH_BROWSE's header tells it on <c>mass0:/</c>: its clusters, bytes in a cluster and serial.
    /// Another one while a connection is open is another stick put in: from the next command on the stick, every change there
    /// gets -ESTALE until the connection ends, and so does a PATH_READ that goes on with a file read on the one before.
    /// </summary>
    public BayStickMark StickMark { get; set; } = new(1953124, 8192, 0x5A3C1E07);

    /// <summary>True when the stick was swapped since the connection's setup was found, whatever <see cref="StickMark"/> says: every change on <c>mass0:/</c> gets -ESTALE.</summary>
    public bool StickSwapped { get; set; }

    /// <summary>Whether no stick is in the PS2: every command on <c>mass0:/</c> that goes to it gets -ENODEV, and what is on it stays.</summary>
    public bool StickOut { get; set; }

    /// <summary>
    /// The PATH_READ or PATH_WRITE, counted from 1 among those on a stick or card, in whose bytes the stick or card is taken out, as
    /// the PS2 answers it: a read with the bytes it had got; a write with the driver's error (-EIO), its <c>.part</c> or new card file
    /// left as the driver had noted it. From then on it is out (<see cref="StickOut"/>, <see cref="FakeCard.TakenOut"/>).
    /// </summary>
    public (uint Command, int Request)? TakenOutIn { get; set; }

    /// <summary>
    /// What is marked read-only on the stick, by its path: a delete of it, or of a folder that holds it, gets -EACCES with the
    /// reason, and PATH_TREE's class of a delete is Never.
    /// </summary>
    public HashSet<string> MarkedReadOnly { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What PLACE_SPACE answers for each root, as sent (<c>mass0:/</c>, <c>mc0:/</c>, <c>hdd0:+OPL</c>); a root not here has no device (-ENODEV).</summary>
    public Dictionary<string, BayPlaceSpace> PlaceSpaces { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A status PLACE_SPACE answers instead of its room, such as -ESTALE for a stick swapped while it was counted; 0 answers.</summary>
    public int PlaceSpaceStatus { get; set; }

    /// <summary>How long PLACE_SPACE takes to answer, as the stick's driver counting a big FAT32 stick does.</summary>
    public TimeSpan PlaceSpaceDelay { get; set; }

    /// <summary>A reply PLACE_SPACE gives instead of its room, such as one of the wrong size; null answers.</summary>
    public byte[]? PlaceSpacePayload { get; set; }

    /// <summary>False answers PART_LIST as a Loadout Bay before 0.12.0-dev.274 (-ENOSYS); <see cref="KnowsBrowse"/> false does too.</summary>
    public bool KnowsPartList { get; set; } = true;

    /// <summary>
    /// Files the PATH commands see at a size, 4 GiB and more too, whose bytes are made from their offsets
    /// (<see cref="MadeBytes"/>), so that none are held: listed, counted, read, renamed, kept as <c>.bak</c> and deleted as
    /// those of <see cref="PathFiles"/>. A path is in one of the two.
    /// </summary>
    public Dictionary<string, long> PathSizes { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The clock the fake's answers take time on (<see cref="Takes"/>), which the client under test waits by
    /// (<see cref="LoadoutBayClient.Clock"/>); null answers at once.
    /// </summary>
    public FakeClock? Clock { get; set; }

    /// <summary>True for one that hangs up on a Loadout it heard nothing of for 30 s of <see cref="Clock"/>, as Loadout Bay does.</summary>
    public bool HangsUpWhenIdle { get; set; }

    /// <summary>When it last heard a command, by <see cref="Clock"/>.</summary>
    public DateTimeOffset Heard => new(Interlocked.Read(ref _heard), TimeSpan.Zero);

    private long _heard;

    // The time without a command counts from the answer to the last one.
    private bool IsIdleTooLong() => HangsUpWhenIdle && Clock is { } clock && clock.GetUtcNow() - Heard >= TimeSpan.FromSeconds(30);

    private void Hears() => Interlocked.Exchange(ref _heard, Clock?.GetUtcNow().UtcTicks ?? 0);

    /// <summary>How long each PATH command takes to answer on <see cref="Clock"/>, by its command and path: nothing by default.</summary>
    public Func<uint, string, TimeSpan> Takes { get; set; } = (_, _) => TimeSpan.Zero;

    /// <summary>True once <see cref="CutAfterSteps"/> cut a change.</summary>
    public bool WasCut { get; private set; }

    // The steps left to CutAfterSteps' cut, the entries before FailListingAfter's error, and what runs before the next
    // command, each null for none; and the path the last PATH command named.
    private int? _cutIn;
    private int? _failListingAfter;
    private Action? _beforeNext;
    private string _pathAsked = string.Empty;

    // The stick the connection's setup found, and whether another was seen since (paths_stick_swapped); and the file on it the
    // last PATH_READ keeps open, with where it read to and on which stick, as a short read, or any other command, closes it.
    private BayStickMark? _stickFound;
    private bool _stickSign;
    private (string Path, long Offset, BayStickMark Stick)? _readOn;

    // The names a rename on the stick left both of when it was cut between FatFs's two writes, on one cluster chain; and the
    // names left of such a pair once the other went, whose clusters are free then: the next bytes written to the stick go over them.
    private readonly List<(string From, string To)> _twins = [];
    private readonly HashSet<string> _freed = new(StringComparer.Ordinal);

    /// <summary>
    /// The PS2 goes off after so many more elementary steps of any change by a PATH command, PART_MAKE or PART_REMOVE: a chunk
    /// written into a <c>.part</c>, a file's rename on the hard disk, the two writes of one on the stick (after the first both
    /// names are there, on one cluster chain: Loadout Bay refuses a change of a name and its own <c>.part</c> or <c>.bak</c>
    /// with -EBUSY, and finds no other pair), a piece of a file's copy on a memory card
    /// (<see cref="BayWire.CardFileCuts"/>, then the whole file), a folder made, and a file or folder removed, each of those a
    /// folder's delete takes too, and an older <c>.part</c> before a first chunk. That step is done, the connection drops with no answer, and what is there stays, a
    /// <c>.part</c> too, as the next connection finds it. A connection that is only lost is <see cref="HangUpOn"/>'s.
    /// </summary>
    public void CutAfterSteps(int steps)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(steps, 1);
        _cutIn = steps;
    }

    /// <summary>
    /// Once, the next listing (PATH_LIST, PATH_BROWSE, PATH_TREE, or the look PATH_DELETE takes through a folder first) that
    /// reaches so many entries ends there with -EIO, as Loadout Bay answers a read the device's driver fails part-way. A
    /// folder's delete reads the folder again as it goes, so past the entries of its look the count goes on with each it is
    /// about to take: the folder's own number and one more fails before the first goes, and two more after it went.
    /// </summary>
    public void FailListingAfter(int entries) => _failListingAfter = entries;

    /// <summary>Runs <paramref name="change"/> once, right before the next command is served: a change made between two of Loadout's commands.</summary>
    public void BeforeNextCommand(Action change) => _beforeNext = change;

    /// <summary>The bytes from an offset of a file of <see cref="PathSizes"/>: another offset's bytes differ.</summary>
    public static byte[] MadeBytes(long offset, int count)
    {
        var bytes = new byte[count];
        for (var i = 0; i < count; i++)
        {
            var at = offset + i;
            bytes[i] = (byte)((at * 31) ^ (at >> 8) ^ (at >> 16) ^ (at >> 24));
        }

        return bytes;
    }

    private void RunBeforeNext(uint command)
    {
        if (command != BayWire.CommandHello && _beforeNext is { } change)
        {
            _beforeNext = null;
            change();
        }
    }

    // The time a PATH command takes passes before its answer goes.
    private void TakeTime(uint command)
    {
        if (Clock is not null && (command is >= BayWire.CommandPathList and <= BayWire.CommandPathTree || command == BayWire.CommandPathBrowse))
        {
            Clock.Advance(Takes(command, _pathAsked));
        }
    }

    // An elementary step of a change was done.
    private void Step()
    {
        if (_cutIn is { } left)
        {
            _cutIn = left > 1 ? left - 1 : null;
            if (left == 1)
            {
                throw new CutException();
            }
        }
    }

    // Whether the listing that reached so many entries is the one FailListingAfter fails.
    private bool ListingFails(long reached)
    {
        if (_failListingAfter is not { } after || reached < after)
        {
            return false;
        }

        _failListingAfter = null;
        return true;
    }

    private static bool OnStick(string path) => path.StartsWith("mass", StringComparison.OrdinalIgnoreCase);

    private (int Status, byte[] Payload) PathCommandOrTakenOut(uint command, byte[] request)
    {
        if (TakenOutIn is not { } at || at.Command != command || PathText(request.AsSpan(4, BayWire.PathFieldBytes)) is not { } path
            || !(OnStick(path) || CardSlotOf(path) is not null))
        {
            return PathCommand(command, request);
        }

        TakenOutIn = at.Request > 1 ? (command, at.Request - 1) : null;
        var (status, payload) = PathCommand(command, request);
        if (at.Request > 1 || status != 0)
        {
            return (status, payload);
        }

        var isWrite = command == BayWire.CommandPathWrite;
        if (CardSlotOf(path) is { } slot && Cards[slot] is { } card)
        {
            if (isWrite && (_cardNewFile ?? _cardPart) is { } file)
            {
                // The card's driver notes the size at each piece it writes: here at the chunk's first one.
                var cut = BayWire.CardFileCuts((int)PathWrites[^1].Offset + PathWrites[^1].Length).Where(size => size >= PathWrites[^1].Offset).Take(2).Last();
                card.Put(file.Path, card.Find(file.Path)!.Data[..cut], PathClock);
            }

            card.TakenOut = true;
        }
        else
        {
            if (isWrite)
            {
                NotedOnly(_pathPart + ".part", PathWrites[^1].Offset + PathWrites[^1].Length);
            }

            _pathPart = null;
            StickOut = true;
        }

        return isWrite ? (BayWire.StatusIo, []) : (0, payload[..(payload.Length / 2)]);
    }

    // The .part is open on the stick, whose driver notes its size only as it is closed: each 16 MiB, and at the commit.
    private void NotedOnly(string part, long written)
    {
        var end = written - BayWire.PathChunkMaxBytes(0);
        PathFiles[part] = PathFiles[part][..(end < 16 << 20 ? 0 : (int)(BayWire.PathChunkMaxBytes(0) + (end / (16 << 20) * (16 << 20))))];
    }

    // Loadout Bay's reason (paths.h, PATHS_MARKED_ITSELF and PATHS_MARKED_INSIDE) not to delete what is marked read-only, or null.
    private string? MarkRefusal(string path)
    {
        const string Off = " Take the mark off on a PC, then try again.";
        return MarkedReadOnly.Contains(path) ? "It's marked read-only on the USB stick, so the PS2 can't delete it." + Off
            : MarkedReadOnly.FirstOrDefault(marked => marked.StartsWith(path + "/", StringComparison.OrdinalIgnoreCase)) is { } inside
                ? BayWire.NameText(BayWire.UnescapeName(inside[(path.Length + 1)..])) + " in it is marked read-only." + Off
            : null;
    }

    // A command on the stick looks at which one is in: another than the setup found is a swap until the connection ends.
    private void LookAtStick() => _stickSign |= _stickFound is { } found && found != StickMark;

    private bool StickIsAnother => StickSwapped || _stickSign || (_stickFound is { } found && found != StickMark);

    // Whether a name shares its clusters with its own .part or .bak, as a rename cut short left them (paths_twin_busy): neither is
    // deleted. Of a pair with any other name, as a person's own rename leaves it, Loadout Bay knows nothing.
    private bool HasTwin(string path) => _twins.Exists(twin => (twin.From == path || twin.To == path) && Shares(twin) && IsOwn(twin.From, twin.To));

    private bool Shares((string From, string To) twin) =>
        PathFiles.TryGetValue(twin.From, out var content) ? PathFiles.TryGetValue(twin.To, out var other) && ReferenceEquals(content, other)
            : PathSizes.ContainsKey(twin.From) && PathSizes.ContainsKey(twin.To);

    private static bool IsOwn(string one, string other) => Is(one, other) || Is(other, one);

    private static bool Is(string longer, string name) =>
        longer.Equals(name + ".part", StringComparison.OrdinalIgnoreCase) || longer.Equals(name + ".bak", StringComparison.OrdinalIgnoreCase);

    // A pair's name that is renamed stays on its chain.
    private void Renamed(string from, string to)
    {
        for (var i = 0; i < _twins.Count; i++)
        {
            _twins[i] = (_twins[i].From == from ? to : _twins[i].From, _twins[i].To == from ? to : _twins[i].To);
        }

        if (_freed.Remove(from))
        {
            _freed.Add(to);
        }
    }

    // New bytes on the stick take the clusters that are free, among them those of a name whose twin was deleted.
    private void OverwriteFreed()
    {
        foreach (var name in _freed.Where(PathFiles.ContainsKey))
        {
            PathFiles[name] = [.. PathFiles[name].Select(each => (byte)~each)];
        }

        _freed.Clear();
    }

    private IEnumerable<string> FilePaths => PathFiles.Keys.Concat(PathSizes.Keys);

    // A path on the stick with each name as the folder has it, whose FAT finds a name in any case (Place.TellsCase); the
    // name of the file this connection writes, too. One that isn't there stays as it is asked.
    private string AsNamed(string path)
    {
        var there = FilePaths.Concat(PathFolders).Concat(_pathPart is null ? [] : new[] { _pathPart }).ToList();
        if (there.Contains(path) || path.EndsWith('/'))
        {
            return path;
        }

        var same = FileNames.Same(Place.Stick);
        var names = path.Split('/');
        var at = names[0];
        foreach (var name in names.Skip(1))
        {
            var folder = at;
            at = there.Where(key => key.Length > folder.Length && key[folder.Length] == '/' && key.StartsWith(folder, StringComparison.Ordinal))
                .Select(key => key.IndexOf('/', folder.Length + 1) is > 0 and var end ? key[..end] : key)
                .FirstOrDefault(key => same.Equals(BayWire.UnescapeName(key[(folder.Length + 1)..]), BayWire.UnescapeName(name))) ?? folder + "/" + name;
        }

        return at;
    }

    private bool HasFile(string path) => PathFiles.ContainsKey(path) || PathSizes.ContainsKey(path);

    private long FileSize(string path) => PathSizes.TryGetValue(path, out var size) ? size : PathFiles[path].Length;

    // A size as a listing gives it: 0xFFFFFFFF from 4 GiB on.
    private uint ListedSize(string path) => (uint)Math.Min(FileSize(path), uint.MaxValue);

    private void RemoveFile(string path)
    {
        foreach (var twin in _twins.Where(twin => (twin.From == path || twin.To == path) && Shares(twin)).ToList())
        {
            _freed.Add(twin.From == path ? twin.To : twin.From);
            _twins.Remove(twin);
        }

        _freed.Remove(path);
        PathFiles.Remove(path);
        PathSizes.Remove(path);
    }

    private void MoveFile(string from, string to)
    {
        Renamed(from, to);
        if (PathFiles.Remove(from, out var content))
        {
            PathFiles[to] = content;
        }
        else if (PathSizes.Remove(from, out var size))
        {
            PathSizes[to] = size;
        }
    }

    // A file's move to a name nothing has (paths_move): a rename, but a copy and a delete on a memory card.
    private void Move(string from, string to)
    {
        if (IsCardPath(from) && PathFiles.TryGetValue(from, out var content))
        {
            CopyThenDelete(content, bytes => PathFiles[to] = bytes, () => PathFiles.Remove(from));
        }
        else if (OnStick(from) && _cutIn is not null)
        {
            // FatFs writes the new name, then takes the old one away.
            if (PathFiles.TryGetValue(from, out var both))
            {
                PathFiles[to] = both;
            }
            else
            {
                PathSizes[to] = PathSizes[from];
            }

            _twins.Add((from, to));
            Step();
            _twins.Remove((from, to));
            Renamed(from, to);
            PathFiles.Remove(from);
            PathSizes.Remove(from);
            Step();
        }
        else
        {
            MoveFile(from, to);
            Step();
        }
    }

    private void MoveOnCard(FakeCard card, string from, string to) =>
        CopyThenDelete(card.Find(from)!.Data, bytes => card.Put(to, bytes, PathClock), () => card.Remove(from));

    // The pieces are made only while a cut is counted down to: nothing else can see them.
    private void CopyThenDelete(byte[] content, Action<byte[]> put, Action delete)
    {
        foreach (var size in _cutIn is null ? [] : BayWire.CardFileCuts(content.Length))
        {
            put(content[..size]);
            Step();
        }

        put(content);
        Step();
        delete();
        Step();
    }

    // The file becomes its .bak, an older one deleted first (paths_keep_as_backup).
    private void KeepAsBak(string path)
    {
        if (HasFile(path + ".bak"))
        {
            RemoveFile(path + ".bak");
            Step();
        }

        Move(path, path + ".bak");
    }

    private void KeepAsBak(FakeCard card, string at)
    {
        if (card.Find(at + ".bak") is not null)
        {
            card.Remove(at + ".bak");
            Step();
        }

        MoveOnCard(card, at, at + ".bak");
    }

    // A file a delete reaches: false when it is kept as its .bak.
    private bool RemoveOrKeep(string path)
    {
        if (KeepsAsBak(path))
        {
            KeepAsBak(path);
            return false;
        }

        RemoveFile(path);
        Step();
        return true;
    }

    private static bool IsBak(string path) => path.EndsWith(".bak", StringComparison.OrdinalIgnoreCase);

    // A folder's delete, an entry at a time by name, a folder after what is in it; one that holds a file that stays stays
    // (false). With keep, as something in the folder deleted is kept, every .bak stays (paths_walk_delete). reaches hears each
    // entry before it is taken.
    private bool RemoveFolder(string path, bool keep, Action reaches)
    {
        var goes = true;
        foreach (var inside in FilePaths.Concat(PathFolders).Where(key => ParentOf(key) == path).Order(StringComparer.Ordinal).ToList())
        {
            reaches();
            if (PathFolders.Contains(inside))
            {
                goes &= RemoveFolder(inside, keep, reaches);
            }
            else if (HasFile(inside))
            {
                goes &= !(keep && IsBak(inside)) && RemoveOrKeep(inside);
            }
        }

        if (goes)
        {
            PathFolders.Remove(path);
            Step();
        }

        return goes;
    }

    /// <summary>False answers PATH_DELETE as a Loadout Bay before 0.12.0-dev.300: it doesn't know the flags of a delete in steps.</summary>
    public bool KnowsDeleteSteps { get; set; } = true;

    /// <summary>
    /// How many places a folder's delete in steps takes before it answers: many, so that a small folder is one exchange, as on
    /// the PS2, where the time decides.
    /// </summary>
    public int DeletePlacesAReply { get; set; } = 50;

    private Dictionary<string, long?> PlacesUnder(string folder) =>
        FilePaths.Select(key => (Key: key, Size: (long?)FileSize(key))).Concat(PathFolders.Select(key => (Key: key, Size: (long?)null)))
            .Where(place => place.Key.StartsWith(folder + "/", StringComparison.Ordinal))
            .ToDictionary(place => place.Key, place => place.Size, StringComparer.Ordinal);

    // PATH_DELETE's "go on": with the delete of that path and those flags that paused, on the card or stick it began on.
    private (int Status, byte[] Payload) DeleteGoesOn(string path, uint flags)
    {
        if (_delete is not { } delete || delete.Path != path || (flags & BayWire.PathFlagSteps) == 0 || delete.Flags != (flags & ~BayWire.PathFlagGoOn))
        {
            _delete = null;
            return (BayWire.StatusInvalid, []);
        }

        var status = 0;
        if (delete.Slot is { } slot)
        {
            var card = CardRequest(slot);
            status = card is not { IsIn: true } ? BayWire.StatusNoDevice
                : CardChange(slot, card, string.Empty, confirmed: true, inside: false) is { Status: BayWire.StatusStale } ? BayWire.StatusStale : 0;
        }

        if (status != 0)
        {
            _delete = null;
            return (status, delete.Reply(done: true));
        }

        return DeleteStep();
    }

    // A step of the folder's delete under way, judged whole as it began: only what was there then goes, and one that finds
    // another place ends with -ESTALE. Without steps it goes to its end.
    private (int Status, byte[] Payload) DeleteStep()
    {
        var delete = _delete!;
        var before = delete.Missing;
        var status = 0;
        try
        {
            if (delete.FindsAnother)
            {
                status = BayWire.StatusStale;
            }
            else
            {
                delete.Walk(() =>
                {
                    if (delete.InSteps && delete.Missing - before >= DeletePlacesAReply)
                    {
                        throw new PauseException();
                    }

                    if (ListingFails(++delete.Reached))
                    {
                        throw new ListingException();
                    }
                });
                PathDeletes.Add(delete.Path);
            }
        }
        catch (PauseException)
        {
            return (0, delete.Reply(done: false));
        }
        catch (ListingException)
        {
            status = BayWire.StatusIo;
        }

        _delete = null;
        return (status, delete.InSteps ? delete.Reply(done: true) : []);
    }

    // A file's delete, answered in one go: one of one, unless it stays as its .bak.
    private static (int Status, byte[] Payload) FileDeleted((int Status, byte[] Payload) answer, uint flags, bool kept) =>
        answer.Status == 0 && (flags & BayWire.PathFlagSteps) != 0 ? (0, DeleteReply(kept ? 0 : 1, 0, 1, 0, done: true)) : answer;

    private static byte[] DeleteReply(int filesGone, int foldersGone, int files, int folders, bool done)
    {
        var payload = new byte[BayWire.PathDeleteReplyBytes];
        var fields = new[] { filesGone, foldersGone, files, folders, done ? 1 : 0 };
        for (var i = 0; i < fields.Length; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(4 * i), fields[i]);
        }

        return payload;
    }

    // A folder's delete, over several requests with the steps flag: what the judging found in it, each place with its bytes
    // (null for a folder), and how it goes on over what is left.
    private sealed class FolderDelete(
        string path, uint flags, bool keep, Func<string, bool> keeps, Func<Dictionary<string, long?>> now, Action<Action> walk)
    {
        private readonly Dictionary<string, long?> _judged = now();

        public string Path => path;

        public uint Flags => flags;

        public bool InSteps => (flags & BayWire.PathFlagSteps) != 0;

        public int? Slot { get; init; }

        // The entries read, for FailListingAfter.
        public long Reached { get; set; }

        // The places judged that are gone, or kept as their .bak.
        public int Missing => Gone().Count;

        public bool FindsAnother => now().Any(place => !(keep && place.Value is not null && IsBak(place.Key))
            && !(_judged.TryGetValue(place.Key, out var size) && size == place.Value));

        public void Walk(Action reaches) => walk(reaches);

        public byte[] Reply(bool done)
        {
            var gone = Gone();
            return DeleteReply(
                gone.Count(place => place.Value is not null && !keeps(place.Key)), gone.Count(place => place.Value is null),
                _judged.Count(place => place.Value is not null), _judged.Count(place => place.Value is null), done);
        }

        private List<KeyValuePair<string, long?>> Gone()
        {
            var left = now();
            return [.. _judged.Where(place => !left.ContainsKey(place.Key))];
        }
    }

    // A folder's delete in steps answers before it goes on.
    private sealed class PauseException : Exception;

    // The PS2 went off in a change (CutAfterSteps).
    private sealed class CutException : Exception;

    // A folder's delete whose listing failed half-way (FailListingAfter): what went is gone.
    private sealed class ListingException : Exception;

    /// <summary>
    /// The hard disk's partition list, in disk order from <c>__mbr</c>, gaps and sub-partitions included; null for a disk whose
    /// list no test needs. FREE_SPACE's free sectors and PART_LIST are then counted over it as <c>ps2/src/parts.c</c> counts them,
    /// and <see cref="Disk"/> gives only the disk's size.
    /// </summary>
    public List<FakePartition>? Partitions { get; set; }

    /// <summary>Where new partitions must end on <see cref="Partitions"/>' disk, in sectors; 0 for anywhere.</summary>
    public ulong PartitionLimit { get; set; }

    /// <summary>Whether <see cref="Partitions"/>' disk is an APA-Jail one, where no size fits.</summary>
    public bool PartitionsOnApaJail { get; set; }

    /// <summary>A status PART_LIST answers instead of its list, as Loadout Bay answers a disk error in the middle of it; 0 answers.</summary>
    public int PartListStatus { get; set; }

    /// <summary>A text PART_LIST gives instead of its list, such as one of a newer Loadout Bay; null answers.</summary>
    public string? PartListText { get; set; }

    /// <summary>False answers PART_MAKE and PART_REMOVE as a Loadout Bay before 0.12.0-dev.276 (-ENOSYS); <see cref="KnowsPartList"/> false does too.</summary>
    public bool KnowsPartChanges { get; set; } = true;

    /// <summary>
    /// The class a remove of the partition with this name (Latin-1) gets when it isn't a game, on a disk that isn't APA-Jail,
    /// with the guard's reason: by default the names Loadout Bay keeps whatever a launcher uses. A test gives others a reason.
    /// </summary>
    public Func<string, BayVerdict> PartitionVerdicts { get; set; }

    /// <summary>Statuses the disk's driver answers once PART_MAKE or PART_REMOVE is allowed, with nothing changed; 0 does it.</summary>
    public int PartMakeStatus { get; set; }

    /// <summary>As <see cref="PartMakeStatus"/>, for PART_REMOVE.</summary>
    public int PartRemoveStatus { get; set; }

    /// <summary>Each PART_MAKE taken: its flags, its MB and its name.</summary>
    public ConcurrentQueue<(uint Flags, int Megabytes, string Name)> PartitionsMade { get; } = new();

    /// <summary>Each PART_REMOVE taken: its flags and the name.</summary>
    public ConcurrentQueue<(uint Flags, string Name)> PartitionsRemoved { get; } = new();

    /// <summary>
    /// What the hard disk's list of games and partitions is. For any but a whole one the commands that read it to its end answer
    /// -EIO, and PART_REPAIR says what it is; a repair with the yes makes a repairable one whole, but not on an APA-Jail disk.
    /// Simpler than a real one, which may still list the games of a broken list (a wrong link back, say), and of a repairable
    /// one whose last link leads to an old free entry: there those commands answer 0 as before.
    /// </summary>
    public BayPartitionListState PartitionListState { get; set; }

    /// <summary>What PART_REPAIR says of a broken list that can't be repaired.</summary>
    public string BrokenPartitionListReason { get; set; } =
        "The hard disk's list of games and partitions is damaged in a way Loadout can't repair safely, so it leaves it as it is.";

    /// <summary>
    /// Which repair a repairable list needs. The fake's games and partitions are all of them, so for a gap those hidden after it
    /// (<see cref="PartitionsAfterTheGap"/>) are left out of the counts until the repair.
    /// </summary>
    public BayPartitionRepairKind PartitionRepairKind { get; set; } = BayPartitionRepairKind.End;

    /// <summary>For a gap, the games and the other partitions after it.</summary>
    public (int Games, int Partitions) PartitionsAfterTheGap { get; set; }

    /// <summary>False answers PART_REPAIR as a Loadout Bay before 0.12.0-dev.280 (-ENOSYS); <see cref="KnowsPartList"/> false does too.</summary>
    public bool KnowsPartRepair { get; set; } = true;

    /// <summary>A status PART_REPAIR answers, with nothing changed; 0 does it.</summary>
    public int PartRepairStatus { get; set; }

    /// <summary>How long PART_REPAIR takes to answer, as the many entries of a big disk's list do.</summary>
    public TimeSpan PartRepairDelay { get; set; }

    /// <summary>A text PART_REPAIR answers instead of its own, by whether it came with the yes; null answers.</summary>
    public Func<bool, string?>? PartRepairAnswer { get; set; }

    /// <summary>Each PART_REPAIR taken: its flags.</summary>
    public ConcurrentQueue<uint> PartitionRepairs { get; } = new();

    /// <summary>A status LIST_GAMES answers instead of its page, as Loadout Bay answers a disk error in the middle of the partition list; 0 serves it.</summary>
    public int ListGamesStatus { get; set; }

    /// <summary>A status FILE_LIST answers instead of its page, as Loadout Bay answers a disk error in the middle of the folder; 0 serves it.</summary>
    public int FileListStatus { get; set; }

    // PATH_BROWSE and PATH_CLASSES, whose path is a folder's, and PLACE_SPACE, whose path is a root: from the slot's fake card
    // where it has one.
    private (int Status, byte[] Payload) FilesCommand(uint command, string path, ReadOnlySpan<byte> extra)
    {
        FakeCard? card = null;
        if (CardSlotOf(path) is { } slot)
        {
            if (Misused(slot))
            {
                return (BayWire.StatusInvalid, []);
            }

            card = CardRequest(slot);
        }

        return command switch
        {
            BayWire.CommandPathClasses => PathClasses(path, extra, card is null ? Verdicts : item => CardVerdict(card, CardPath(item))),
            _ when card is { IsIn: false } => (BayWire.StatusNoDevice, []),
            BayWire.CommandPlaceSpace => PlaceSpace(path, card),
            _ when card is not null => CardBrowse(card, path, BinaryPrimitives.ReadUInt32LittleEndian(extra)),
            _ => PathBrowse(path, BinaryPrimitives.ReadUInt32LittleEndian(extra)),
        };
    }

    // A change to a place on a fake card: the place's own class, else the card's question.
    private static BayVerdict CardVerdict(FakeCard card, string at)
    {
        var (placeClass, reason) = card.Strictest(at, inside: false);
        return placeClass == BayPathClass.Free && card.AsksAll ? new(BayPathClass.Confirm, FakeCard.CardQuestion) : new(placeClass, reason);
    }

    // A folder of a fake card, in the card's order; what is made in it is judged as the folder itself.
    private (int Status, byte[] Payload) CardBrowse(FakeCard card, string path, uint first)
    {
        if (PathListStatus?.Invoke(path) is { } status and not 0)
        {
            return (status, []);
        }

        var at = CardPath(path);
        if (!card.IsFolder(at))
        {
            return (card.IsFile(at) ? BayWire.StatusBadOplPartition : BayWire.StatusNotFound, []);
        }

        var root = path.TrimEnd('/') + "/";
        var children = card.Children(at).ToList();
        var made = CardVerdict(card, at);
        return BrowseReply(
            path,
            first,
            children.Where(entry => BayWire.IsPath(root + BayWire.EscapeName(entry.Name))).Select(entry => new Browsed(
                BayWire.EscapeName(entry.Name),
                entry.IsFolder,
                entry.IsFolder ? 0 : (uint)(entry.Listed ?? entry.Data.Length),
                Seconds(entry.Modified),
                card.GivesModes ? entry.Mode : (ushort)0,
                () => CardVerdict(card, entry.Path),
                !entry.IsFolder && card.Places(entry.Path).Class == BayPathClass.Confirm)).ToList(),
            children.Count,
            made,
            made);
    }

    // An entry of a PATH_BROWSE reply, its verdict asked only once a page takes it.
    private sealed record Browsed(string Wire, bool IsFolder, uint Size, uint Modified, ushort Mode, Func<BayVerdict> Verdict, bool KeptAsBak);

    // PLACE_SPACE, after its delay: the request as every PATH request is taken (the setup found, the path checked).
    private async Task<(int Status, byte[] Payload)> PlaceSpaceAsync(byte[] request)
    {
        if (PlaceSpaceDelay > TimeSpan.Zero)
        {
            await Task.Delay(PlaceSpaceDelay, _stop.Token);
        }

        return PathCommand(BayWire.CommandPlaceSpace, request);
    }

    // The disk's list as the driver's: where it ends, the sectors in its gaps within the limit, and the first gap of each length.
    private (ulong End, ulong Unused, SortedDictionary<ulong, ulong> Gaps) PartitionMap()
    {
        var end = 0UL;
        var unused = 0UL;
        var gaps = new SortedDictionary<ulong, ulong>();
        foreach (var partition in Partitions ?? [])
        {
            var length = (ulong)partition.Megabytes * FakePartition.SectorsPerMegabyte;
            if (partition.Kind == FakePartitionKind.Gap)
            {
                unused += PartitionLimit == 0 ? length : Math.Min(length, PartitionLimit - Math.Min(PartitionLimit, end));
                gaps.TryAdd(length, end);
            }

            end += length;
        }

        return (end, unused, gaps);
    }

    // What lies between the list's end and the disk's, or the limit before it: nothing where the driver adds nothing.
    private ulong AfterTheList(ulong end)
    {
        var last = PartitionLimit == 0 ? Disk!.TotalSectors : Math.Min(PartitionLimit, Disk!.TotalSectors);
        return end % FakePartition.SmallestSectors == 0 && end < last ? last - end : 0;
    }

    // FREE_SPACE's total and free sectors: with a limit both count only the disk before it, and only the room after the list.
    private (ulong Total, ulong Free) PartitionRoom()
    {
        var (end, unused, _) = PartitionMap();
        return PartitionLimit == 0
            ? (Disk!.TotalSectors, unused + AfterTheList(end))
            : (Math.Min(PartitionLimit, Disk!.TotalSectors), AfterTheList(end));
    }

    // PART_LIST: the text Loadout Bay makes (parts_text), each partition's change judged by Verdicts as a new file's at its top.
    private (int Status, byte[] Payload) PartList(byte[] request)
    {
        if (request.Length != 0)
        {
            return (BayWire.StatusInvalid, []);
        }

        if (Disk is null || PartListStatus != 0)
        {
            return (Disk is null ? BayWire.StatusNoDevice : PartListStatus, []);
        }

        if (PartListText is { } given)
        {
            return (0, Encoding.UTF8.GetBytes(given));
        }

        var list = Partitions ?? [];
        var (end, unused, _) = PartitionMap();
        var free = SafeLimitUnknown ? 0UL : Partitions is null ? Disk.FreeSectors : unused + AfterTheList(end);
        var fits = new List<int>();
        for (var megabytes = 128; !PartitionsOnApaJail && megabytes <= 32768; megabytes *= 2)
        {
            if (PartitionFit(megabytes).Status == 0)
            {
                fits.Add(megabytes);
            }
        }

        var text = new StringBuilder();
        text.Append("disk=").Append(Disk.TotalSectors).Append("\nfree=").Append(free).Append("\nlimit=").Append(PartitionLimit)
            .Append("\napa_jail=").Append(PartitionsOnApaJail ? 1 : 0).Append("\nmax_piece=").Append(LargestPiece)
            .Append("\nfits=").AppendJoin(',', fits).Append("\ngames=").Append(list.Count(p => p is { Kind: FakePartitionKind.Game, Sub: false })).Append('\n');
        var reasons = new List<string>();
        foreach (var partition in list.Where(p => !p.Sub && p.Kind is FakePartitionKind.Files or FakePartitionKind.Other))
        {
            var pieces = list.Where(p => ReferenceEquals(p, partition) || (p.Sub && p.Name == partition.Name)).ToList();
            var name = BayWire.EscapeName(partition.Name);
            var changes = partition.Name.Length > 0 && Verdicts("hdd0:" + name + "/*").Class != BayPathClass.Never;
            var remove = PartitionVerdict(partition.Name, partition.Kind);
            var kept = remove.Class == BayPathClass.Never;
            if (kept && !reasons.Contains(remove.Reason))
            {
                reasons.Add(remove.Reason);
                text.Append("reason=").Append(remove.Reason).Append('\n');
            }

            text.Append("part=").Append(name).Append('|').Append(partition.Kind == FakePartitionKind.Files ? "files" : "other").Append('|')
                .Append(pieces.Sum(p => p.Megabytes)).Append('|').Append(pieces.Count).Append('|').Append(changes ? 1 : 0);
            text.Append(kept ? "|0|" : "|1|").Append(kept ? reasons.IndexOf(remove.Reason) + 1 : 0).Append('\n');
        }

        return (0, Encoding.UTF8.GetBytes(text.ToString()));
    }

    // HDIOC_MAXSECTOR.
    private ulong LargestPiece => 1UL << (64 - System.Numerics.BitOperations.LeadingZeroCount((Disk!.TotalSectors >> 6) - 1));

    // Where the driver would put a new partition (parts_fit): 0 and its first sector, or the status.
    private (int Status, ulong Start) PartitionFit(int megabytes)
    {
        var (end, _, gaps) = PartitionMap();
        var size = (ulong)megabytes * FakePartition.SectorsPerMegabyte;
        var gap = gaps.Where(found => found.Key >= size && System.Numerics.BitOperations.IsPow2(found.Key)).Select(found => (ulong?)found.Value).FirstOrDefault();
        var start = gap ?? (end + size - 1) / size * size;
        return SafeLimitUnknown ? (BayWire.StatusTooLarge, 0)
            : size > LargestPiece ? (BayWire.StatusInvalid, 0)
            : gap is null && (end % FakePartition.SmallestSectors != 0 || start + size > Disk!.TotalSectors) ? (BayWire.StatusNoSpace, 0)
            : PartitionLimit != 0 && start + size > PartitionLimit ? (BayWire.StatusTooLarge, 0)
            : (0, start);
    }

    // The guard's rules by name (guard_classify_partition), as far as a fake disk tells them.
    private BayVerdict DefaultPartitionVerdict(string name)
    {
        static BayVerdict Never(string reason) => new(BayPathClass.Never, reason);
        bool Starts(string start) => name.StartsWith(start, StringComparison.OrdinalIgnoreCase);
        bool Is(string other) => name.Equals(other, StringComparison.OrdinalIgnoreCase);
        return OplUnknown ? Never("Loadout couldn't read which partitions the PS2 needs, so it removes none.")
            : name.Length == 0 ? Never("This partition has no name, so Loadout leaves it as it is.")
            : name[0] == ' ' || name.Contains(',', StringComparison.Ordinal)
                ? Never("The PS2 mixes this partition's name up with another one, so Loadout leaves it as it is.")
            : Is(OplPartitionName) ? Never("OPL keeps its apps, artwork, game settings and memory cards in this partition, so Loadout keeps it.")
            : Is("__common") ? Never("OPL and other programs keep settings in __common, so Loadout keeps it.")
            : Is("__system") || Is("__sysconf") ? Never("The PS2 starts from these files, and changing them can stop it from starting.")
            : Starts("__linux.") ? Never("Another system lives here, and Loadout leaves it alone.")
            : Starts("__") ? Never("The PS2's own system keeps its data here.")
            : Starts("PP.") ? Never("HDD-OSD lists this partition among its games and apps, and Loadout leaves it as it is.")
            : AskedPartition;
    }

    private static readonly BayVerdict AskedPartition = new(BayPathClass.Confirm, "Loadout asks before it changes the hard disk's partitions.");

    private BayVerdict PartitionVerdict(string name, FakePartitionKind kind) =>
        PartitionsOnApaJail ? ApaJailVerdict
        : kind == FakePartitionKind.Game ? new(BayPathClass.Never, "Games are removed on Installed Games.")
        : PartitionVerdicts(name);

    private static readonly BayVerdict ApaJailVerdict = new(
        BayPathClass.Never,
        "This hard disk is shared with a PC's partitions, as PSBBN sets it up, so Loadout doesn't make or remove partitions on it.");

    // A name field: its bytes, then only NULs; null for any other.
    private static string? PartName(ReadOnlySpan<byte> field)
    {
        var length = field.IndexOf((byte)0);
        return length < 0 || field[length..].ContainsAnyExcept((byte)0) ? null : Encoding.Latin1.GetString(field[..length]);
    }

    private static (int Status, byte[] Payload) PartRefusal(int status, string reason)
    {
        var payload = new byte[128];
        Encoding.UTF8.GetBytes(reason).CopyTo(payload, 0);
        return (status, payload);
    }

    // PART_MAKE, in parts_make's order; the partition goes where the driver puts it, the gap it splits or the ones before it kept.
    private (int Status, byte[] Payload) PartMake(byte[] request)
    {
        var name = request.Length == BayWire.PartMakeRequestBytes ? PartName(request.AsSpan(8)) : null;
        if (name is null)
        {
            return (BayWire.StatusInvalid, []);
        }

        if (Disk is null)
        {
            return (BayWire.StatusNoDevice, []);
        }

        var flags = BinaryPrimitives.ReadUInt32LittleEndian(request);
        var megabytes = BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(4));
        PartitionsMade.Enqueue((flags, (int)megabytes, name));
        if ((flags & ~BayWire.PathFlagConfirmed) != 0 || megabytes is < 128 or > 32768 || !System.Numerics.BitOperations.IsPow2(megabytes)
            || name.Length is 0 or > 32 || name.Any(c => !char.IsAsciiLetterOrDigit(c) && !"+_.-".Contains(c, StringComparison.Ordinal)) || name[^1] == '.'
            || name.StartsWith("__", StringComparison.Ordinal) || name.StartsWith("PP.", StringComparison.OrdinalIgnoreCase)
            || name.Equals("LOADOUT.SPEEDTEST", StringComparison.OrdinalIgnoreCase))
        {
            return (BayWire.StatusInvalid, []);
        }

        if (PartitionsOnApaJail)
        {
            return PartRefusal(BayWire.StatusAccessDenied, ApaJailVerdict.Reason);
        }

        var list = Partitions ??= [];
        var fit = PartitionFit((int)megabytes);
        if (list.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) || fit.Status != 0)
        {
            return (list.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ? BayWire.StatusExists : fit.Status, []);
        }

        // Of the name a cut change's record has, the settle would take the new partition for its own.
        if (OplHolds(name))
        {
            return (BayWire.StatusBusy, []);
        }

        if (flags == 0)
        {
            return PartRefusal(BayWire.StatusCancelled, AskedPartition.Reason);
        }

        if (PartMakeStatus != 0)
        {
            return (PartMakeStatus, []);
        }

        FindSetup();
        AddPartition(name, (int)megabytes, fit.Start, opens: false);
        OpenPartition(name, (int)megabytes);
        Step();
        return (0, []);
    }

    // A new partition's entry in the disk's list, from its first sector on: not prepared for files yet, but where an older one's
    // files lie there still.
    private void AddPartition(string name, int megabytes, ulong first, bool opens)
    {
        var list = Partitions ??= [];
        var start = (int)(first / FakePartition.SectorsPerMegabyte);
        var at = 0;
        var before = 0;
        while (at < list.Count && before < start)
        {
            before += list[at++].Megabytes;
        }

        if (at < list.Count)
        {
            // Halved until it is the size, the halves after it left as gaps.
            var left = list[at].Megabytes;
            list.RemoveAt(at);
            for (; left > megabytes; left /= 2)
            {
                list.Insert(at, FakePartition.Gap(left / 2));
            }
        }

        for (; before < start; at++)
        {
            // Gaps up to a multiple of the size, each on a multiple of its own.
            var gap = before & -before;
            list.Insert(at, FakePartition.Gap(gap));
            before += gap;
        }

        list.Insert(at, new FakePartition(name, megabytes));
        Holds(name).ToList().ForEach(Forget);
        PlaceSpaces["hdd0:" + name] = new((long)megabytes << 20, 0, opens ? 8192 : 0, opens, 0);
        if (opens)
        {
            PathFolders.Add("hdd0:" + name);
        }
    }

    // The new partition's file system: empty.
    private void OpenPartition(string name, int megabytes)
    {
        Holds(name).ToList().ForEach(Forget);
        PathFolders.Add("hdd0:" + name);
        PlaceSpaces["hdd0:" + name] = new((long)megabytes << 20, (long)megabytes << 20, 8192, true, 0);
    }

    // PART_REMOVE, in parts_remove's order; its pieces become gaps, and gaps at the list's end leave it.
    private (int Status, byte[] Payload) PartRemove(byte[] request)
    {
        var name = request.Length == BayWire.PartRemoveRequestBytes ? PartName(request.AsSpan(4)) : null;
        if (name is null)
        {
            return (BayWire.StatusInvalid, []);
        }

        if (Disk is null)
        {
            return (BayWire.StatusNoDevice, []);
        }

        FindSetup();
        var flags = BinaryPrimitives.ReadUInt32LittleEndian(request);
        PartitionsRemoved.Enqueue((flags, name));
        if ((flags & ~BayWire.PathFlagConfirmed) != 0 || name.Length is 0 or > 32 || name[0] == ' ' || name.Contains(',', StringComparison.Ordinal))
        {
            return (BayWire.StatusInvalid, []);
        }

        var list = Partitions ??= [];
        var found = list.Find(p => !p.Sub && p.Kind != FakePartitionKind.Gap && p.Name == name);
        if (found is null)
        {
            // One the disk took only a part of may still come.
            return (DiskChangeWaits ? BayWire.StatusChangeHeld : BayWire.StatusNotFound, []);
        }

        var verdict = PartitionVerdict(name, found.Kind);
        if (verdict.Class == BayPathClass.Never)
        {
            return PartRefusal(BayWire.StatusAccessDenied, verdict.Reason);
        }

        if (OplHolds(name))
        {
            return (BayWire.StatusBusy, []);
        }

        if (flags == 0)
        {
            return PartRefusal(BayWire.StatusCancelled, verdict.Reason);
        }

        if (PartRemoveStatus != 0)
        {
            return (PartRemoveStatus, []);
        }

        TakePartition(name);
        Step();
        ForgetOplLeft(name);
        return (0, []);
    }

    private void TakePartition(string name)
    {
        var list = Partitions!;
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i].Name == name && list[i].Kind != FakePartitionKind.Gap)
            {
                list[i] = FakePartition.Gap(list[i].Megabytes);
            }
        }

        while (list[^1].Kind == FakePartitionKind.Gap)
        {
            list.RemoveAt(list.Count - 1);
        }

        Holds(name).ToList().ForEach(Forget);
        PlaceSpaces.Remove("hdd0:" + BayWire.EscapeName(name));
    }

    // All that is in a partition, and its own top folder.
    private IEnumerable<string> Holds(string name)
    {
        var root = "hdd0:" + BayWire.EscapeName(name);
        return FilePaths.Concat(PathFolders).Where(path => path == root || path.StartsWith(root + "/", StringComparison.Ordinal));
    }

    private void Forget(string path)
    {
        PathFiles.Remove(path);
        PathSizes.Remove(path);
        PathFolders.Remove(path);
    }

    // The commands that read the disk's list to its end, or for a game, before they answer.
    private bool StopsAtTheLostEnd(uint command) =>
        PartitionListState != BayPartitionListState.Whole && Disk is not null
        && command is BayWire.CommandListGames or BayWire.CommandFreeSpace or BayWire.CommandInstallBegin or BayWire.CommandDeleteGame
            or BayWire.CommandRemoveIncomplete or BayWire.CommandPartList or BayWire.CommandPartMake or BayWire.CommandPartRemove;

    // PART_REPAIR, after its delay.
    private async Task<(int Status, byte[] Payload)> PartRepairAsync(byte[] request)
    {
        if (PartRepairDelay > TimeSpan.Zero)
        {
            await Task.Delay(PartRepairDelay, _stop.Token);
        }

        return PartRepair(request);
    }

    // PART_REPAIR (parts_repair): the list's state, and its repair with the yes.
    private (int Status, byte[] Payload) PartRepair(byte[] request)
    {
        var flags = request.Length == BayWire.PartRepairRequestBytes ? BinaryPrimitives.ReadUInt32LittleEndian(request) : uint.MaxValue;
        if (request.Length != BayWire.PartRepairRequestBytes || Disk is null)
        {
            return (request.Length != BayWire.PartRepairRequestBytes ? BayWire.StatusInvalid : BayWire.StatusNoDevice, []);
        }

        PartitionRepairs.Enqueue(flags);
        if (PartRepairAnswer?.Invoke(flags != 0) is { } answer)
        {
            return (0, Encoding.UTF8.GetBytes(answer));
        }

        if ((flags & ~BayWire.PathFlagConfirmed) != 0 || PartRepairStatus != 0)
        {
            return (PartRepairStatus != 0 ? PartRepairStatus : BayWire.StatusInvalid, []);
        }

        var repairs = PartitionListState == BayPartitionListState.Repairable && !PartitionsOnApaJail && flags != 0;
        PartitionListState = repairs ? BayPartitionListState.Whole : PartitionListState;
        var (state, reason) = PartitionListState switch
        {
            BayPartitionListState.Whole => ("whole", string.Empty),
            BayPartitionListState.Repairable when PartitionsOnApaJail => (
                "broken",
                "This hard disk is shared with a PC's partitions, as PSBBN sets it up, so Loadout doesn't repair its list of games and partitions."),
            BayPartitionListState.Repairable when PartitionRepairKind == BayPartitionRepairKind.Last => (
                "repairable",
                "The last entry of the hard disk's list of games and partitions isn't there, as the PS2 going off during an install or a delete can leave it. "
                    + "The games and partitions before it are all there, and Loadout can repair the list's end."),
            BayPartitionListState.Repairable when PartitionRepairKind == BayPartitionRepairKind.Gap && PartitionsAfterTheGap == (0, 0) => (
                "repairable",
                "The hard disk's list of games and partitions has a gap, as the PS2 going off during an install or a delete can leave it. "
                    + "No game and no partition comes after it, but Loadout can't list, install or delete games until it is closed. Loadout can close it."),
            BayPartitionListState.Repairable when PartitionRepairKind == BayPartitionRepairKind.Gap => (
                "repairable",
                "The hard disk's list of games and partitions has a gap, as the PS2 going off during an install or a delete can leave it. "
                    + "The games and partitions after the gap are still on the hard disk, but nothing shows them, OPL included. "
                    + "Loadout can close the gap and bring them back."),
            BayPartitionListState.Repairable => (
                "repairable",
                "The end of the hard disk's list of games and partitions is damaged, as the PS2 going off during an install or a delete can leave it. "
                    + "The games and partitions in the list are all there, and Loadout can repair its end."),
            _ => ("broken", BrokenPartitionListReason),
        };
        var list = Partitions ?? [];
        var games = list.Count(p => p is { Kind: FakePartitionKind.Game, Sub: false });
        var others = list.Count(p => !p.Sub && p.Kind is FakePartitionKind.Files or FakePartitionKind.Other);
        var gap = PartitionRepairKind == BayPartitionRepairKind.Gap;
        var (hiddenGames, hiddenOthers) = gap && PartitionListState != BayPartitionListState.Whole ? PartitionsAfterTheGap : (0, 0);
        var text = $"list={state}\nrepaired={(repairs ? 1 : 0)}\ngames={games - hiddenGames}\npartitions={others - hiddenOthers}\n";
        if (repairs || state == "repairable")
        {
            text += $"kind={PartitionRepairKind.ToString().ToLowerInvariant()}\n"
                + (gap ? $"games_back={PartitionsAfterTheGap.Games}\npartitions_back={PartitionsAfterTheGap.Partitions}\n" : string.Empty);
        }

        text += reason.Length > 0 ? "reason=" + reason + "\n" : string.Empty;
        text += (state, PartitionRepairKind) switch
        {
            ("repairable", BayPartitionRepairKind.Last) =>
                "warning=Loadout found no game and no PS2 files where the last entry should be. If one that Loadout can't see is there or further on, it would stay out of the list for good, and a later install may write over it.\n",
            ("repairable", BayPartitionRepairKind.Gap) =>
                "warning=If a game or a partition was in the gap itself, the repair doesn't bring that one back, and a later install may write over it.\n",
            ("repairable", _) =>
                "warning=If a game or a partition that Loadout can't see lies further on, it would stay out of the list for good, and a later install may write over it.\n",
            _ => string.Empty,
        };
        return (0, Encoding.UTF8.GetBytes(text));
    }

    // A place's root: its room, as Loadout Bay's PLACE_SPACE lays it out; a path that isn't a root is -EINVAL.
    private (int Status, byte[] Payload) PlaceSpace(string root, FakeCard? card)
    {
        var partition = root.StartsWith("hdd0:", StringComparison.OrdinalIgnoreCase);
        var isRoot = partition ? root.Length > 5 && !root.Contains('/', StringComparison.Ordinal) : root.EndsWith(":/", StringComparison.Ordinal);
        if (!isRoot)
        {
            return (BayWire.StatusInvalid, []);
        }

        if (PlaceSpaceStatus != 0)
        {
            return (PlaceSpaceStatus, []);
        }

        if (PlaceSpacePayload is { } given)
        {
            return (0, given);
        }

        if (!PlaceSpaces.TryGetValue(root, out var room) && card is not null)
        {
            // What the card's driver tells: the free room, and no total.
            room = new BayPlaceSpace(0, card.FreeKb * 1024L, 1024, true, 0);
        }

        if (room is null)
        {
            return (BayWire.StatusNoDevice, []);
        }

        return PlaceSpaceReply(room);
    }

    private static (int Status, byte[] Payload) PlaceSpaceReply(BayPlaceSpace room)
    {
        var payload = new byte[BayWire.PlaceSpaceReplyBytes];
        BinaryPrimitives.WriteUInt64LittleEndian(payload, (ulong)room.Total);
        BinaryPrimitives.WriteUInt64LittleEndian(payload.AsSpan(8), (ulong)room.Free);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(16), (uint)room.Unit);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(20), room.Opens ? BayWire.PlaceFlagOpens : 0);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(24), room.Serial);
        return (0, payload);
    }

    // A page of the folder's entries in name order, each with its verdict: up to 512, ending early when the reply has no room
    // for the next one or its table no index for its reason. A name a path can't carry is left out.
    private (int Status, byte[] Payload) PathBrowse(string listed, uint first)
    {
        if (PathListStatus?.Invoke(listed) is { } status and not 0)
        {
            return (status, []);
        }

        var root = listed.EndsWith(":/", StringComparison.Ordinal);
        var folder = root ? listed[..^1] : listed;
        if (root && !PathFolders.Contains(folder) && !PathFolders.Concat(FilePaths).Any(path => path.StartsWith(listed, StringComparison.Ordinal)))
        {
            return (BayWire.StatusNoDevice, []);
        }

        if (!root && !PathFolders.Contains(folder))
        {
            return (HasFile(folder) ? BayWire.StatusBadOplPartition : BayWire.StatusNotFound, []);
        }

        var children = FilePaths.Where(path => ParentOf(path) == folder).Select(path => (Path: path, IsFolder: false))
            .Concat(PathFolders.Where(path => ParentOf(path) == folder).Select(path => (Path: path, IsFolder: true)))
            .OrderBy(entry => entry.Path, StringComparer.Ordinal)
            .ToList();
        return BrowseReply(
            folder,
            first,
            children.Where(entry => BayWire.IsPath(entry.Path)).Select(entry => new Browsed(
                entry.Path[(folder.Length + 1)..],
                entry.IsFolder,
                entry.IsFolder ? 0 : ListedSize(entry.Path),
                // The stick's driver gives no dates.
                entry.IsFolder || OnStick(folder) ? 0 : (uint)(PathDates.GetValueOrDefault(entry.Path, PathClock) - BayWire.PathEpoch).TotalSeconds,
                PathModes.GetValueOrDefault(entry.Path),
                () => Verdicts(entry.IsFolder ? entry.Path + "/" : entry.Path),
                !entry.IsFolder && KeepsAsBak(entry.Path))).ToList(),
            children.Count,
            Verdicts(folder + "/*"),
            Verdicts(folder + "/*/"));
    }

    // PATH_BROWSE's reply for a folder of so many children, those a path can name given: the page from the entry asked for.
    private (int Status, byte[] Payload) BrowseReply(
        string folder, uint first, List<Browsed> named, int children, BayVerdict newFile, BayVerdict newFolder)
    {
        var table = new List<string>();
        var newFileReason = Index(table, newFile.Reason);
        var newFolderReason = Index(table, newFolder.Reason);
        var entries = new MemoryStream();
        var count = 0;
        foreach (var browsed in named.Skip((int)Math.Min(BrowseFrom(first), int.MaxValue)))
        {
            var bytes = (BayWire.BrowseEntryFixedBytes + browsed.Wire.Length + 3) & ~3;
            var verdict = browsed.Verdict();
            if (count == BayWire.BrowsePage
                || BayWire.BrowseHeaderBytes + (BayWire.BrowseReasons * BayWire.PathReasonBytes) + entries.Length + bytes > BayWire.BrowseReplyMaxBytes
                || (verdict.Reason.Length > 0 && !table.Contains(verdict.Reason) && table.Count == BayWire.BrowseReasons))
            {
                break;
            }

            var entry = new byte[bytes];
            var flags = (browsed.IsFolder ? BayWire.BrowseFlagFolder : 0) | ((uint)verdict.Class << BayWire.BrowseClassShift)
                | (browsed.KeptAsBak ? BayWire.BrowseFlagKeepsBak : 0)
                | ((uint)Index(table, verdict.Reason) << BayWire.BrowseReasonShift)
                | ((uint)browsed.Mode << BayWire.BrowseModeShift);
            BinaryPrimitives.WriteUInt32LittleEndian(entry, flags);
            BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(4), browsed.Size);
            BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(8), browsed.Modified);
            BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(12), (ushort)browsed.Wire.Length);
            Encoding.ASCII.GetBytes(browsed.Wire).CopyTo(entry, BayWire.BrowseEntryFixedBytes);
            entries.Write(entry);
            count++;
        }

        if (ListingFails(first + count))
        {
            return (BayWire.StatusIo, []);
        }

        var payload = new byte[BayWire.BrowseHeaderBytes + (table.Count * BayWire.PathReasonBytes) + entries.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, (uint)named.Count);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4), (uint)count);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(8), (uint)(children - named.Count));
        payload[12] = (byte)newFile.Class;
        payload[13] = (byte)newFileReason;
        payload[14] = (byte)newFolder.Class;
        payload[15] = (byte)newFolderReason;
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(16), (uint)table.Count);
        if (folder.StartsWith("mass0:", StringComparison.OrdinalIgnoreCase))
        {
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(20), StickMark.Clusters);
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(24), StickMark.ClusterBytes);
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(28), StickMark.Serial);
        }

        WriteTable(payload.AsSpan(BayWire.BrowseHeaderBytes), table);
        entries.ToArray().CopyTo(payload, BayWire.BrowseHeaderBytes + (table.Count * BayWire.PathReasonBytes));
        return (0, payload);
    }

    // The paths under the folder, each ending in a NUL: every one checked first (-EINVAL for the request), then answered in
    // order, at most ClassesAnswered of them and as many as the table has indexes for.
    private (int Status, byte[] Payload) PathClasses(string folder, ReadOnlySpan<byte> list, Func<string, BayVerdict> verdicts)
    {
        if (list.Length > 0 && list[^1] != 0)
        {
            return (BayWire.StatusInvalid, []);
        }

        var paths = list.Length == 0 ? [] : Encoding.ASCII.GetString(list[..^1]).Split('\0');
        ClassesRequests.Add(paths);
        var full = new List<string>();
        foreach (var relative in paths)
        {
            var path = (folder.EndsWith('/') ? folder : folder + "/") + relative;
            if (relative.Length == 0 || relative[0] == '/' || relative.Contains("//", StringComparison.Ordinal) || !BayWire.IsPath(path.TrimEnd('/')))
            {
                return (BayWire.StatusInvalid, []);
            }

            full.Add(path);
        }

        var table = new List<string>();
        var values = new List<uint>();
        foreach (var path in full.Take(ClassesAnswered))
        {
            var verdict = verdicts(path);
            if (verdict.Reason.Length > 0 && !table.Contains(verdict.Reason) && table.Count == BayWire.BrowseReasons)
            {
                break;
            }

            values.Add((uint)verdict.Class | ((uint)Index(table, verdict.Reason) << 8));
        }

        values.AddRange(Enumerable.Repeat(0u, ClassesExtra));

        var payload = new byte[BayWire.ClassesHeaderBytes + (table.Count * BayWire.PathReasonBytes) + (values.Count * 4)];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, (uint)values.Count);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4), (uint)table.Count);
        WriteTable(payload.AsSpan(BayWire.ClassesHeaderBytes), table);
        for (var i = 0; i < values.Count; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(BayWire.ClassesHeaderBytes + (table.Count * BayWire.PathReasonBytes) + (i * 4)), values[i]);
        }

        return (0, payload);
    }

    // A reason's index in a reply's table (1 on), which takes it: 0 for none.
    private static int Index(List<string> table, string reason)
    {
        if (reason.Length == 0)
        {
            return 0;
        }

        if (!table.Contains(reason))
        {
            table.Add(reason);
        }

        return table.IndexOf(reason) + 1;
    }

    private static void WriteTable(Span<byte> at, List<string> table)
    {
        for (var i = 0; i < table.Count; i++)
        {
            var text = Encoding.UTF8.GetBytes(table[i]);
            text.AsSpan(0, Math.Min(text.Length, BayWire.PathReasonBytes - 1)).CopyTo(at[(i * BayWire.PathReasonBytes)..]);
        }
    }
}

/// <summary>What an entry of <see cref="FakeLoadoutBay.Partitions"/> is, by its type.</summary>
public enum FakePartitionKind
{
    /// <summary>One prepared for files (PFS).</summary>
    Files,

    /// <summary>A game's (HDLoader's type).</summary>
    Game,

    /// <summary>Another system's, such as Linux's.</summary>
    Other,

    /// <summary><c>__mbr</c>, the first of every disk.</summary>
    Mbr,

    /// <summary>A gap, listed as <c>__empty</c>.</summary>
    Gap,
}

/// <summary>
/// An entry of a fake hard disk's partition list: a main partition, a sub-partition under its main partition's name, or a gap.
/// Its name is its bytes one character each (Latin-1).
/// </summary>
public sealed record FakePartition(string Name, int Megabytes, FakePartitionKind Kind = FakePartitionKind.Files, bool Sub = false)
{
    public const ulong SectorsPerMegabyte = 2048;

    /// <summary>128 MB, the smallest partition the PS2's driver makes, in sectors.</summary>
    public const ulong SmallestSectors = 128 * SectorsPerMegabyte;

    public static FakePartition Gap(int megabytes) => new("__empty", megabytes, FakePartitionKind.Gap);
}
