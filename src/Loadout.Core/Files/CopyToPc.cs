using Loadout.Bay;
using Loadout.Cards;

namespace Loadout.Files;

/// <summary>What happens to a file that is on this PC already, in the order the question offers it (<see cref="FileAnswer.Option"/>).</summary>
public enum OnPcAlready
{
    /// <summary>The old one goes, once the new one is whole.</summary>
    Replace,

    /// <summary>The copy gets the first free number in its name.</summary>
    KeepBoth,

    /// <summary>It isn't copied.</summary>
    Skip,
}

/// <summary>
/// A file or folder a copy to this PC brings. <paramref name="Parent"/> is the folder it goes in, by its place in
/// <see cref="CopyToPcPlan.Entries"/>, always before it, and -1 for the folder copied to; <paramref name="Name"/> its name's
/// bytes on the PS2 (Latin-1) and <paramref name="PcName"/> the name it gets here, no other's in that folder;
/// <paramref name="There"/> says that a file of that name is there already.
/// </summary>
public sealed record PcEntry(int Parent, string Ps2Path, string Name, string PcName, bool IsFolder, long Size, DateTime? Modified, bool There)
{
    /// <summary>Its path from the folder it was selected in, as a person reads it: <c>CFG\a.cfg</c>.</summary>
    public string Shown { get; init; } = string.Empty;

    /// <summary>With <see cref="There"/>, the file the question asks about; another one at its path is never replaced.</summary>
    internal PcOld? Old { get; init; }

    /// <summary>For a file, the folder whose drive it goes to: the one copied to, or a link to another below it.</summary>
    internal string Room { get; init; } = string.Empty;
}

/// <summary>A file that was on this PC when a copy was planned, as its size and time tell it from another.</summary>
internal sealed record PcOld(long Size, DateTime Written)
{
    /// <summary>The file at a path; null where there is none, or Windows doesn't tell.</summary>
    public static PcOld? At(string path)
    {
        try
        {
            var file = new FileInfo(path);
            return file.Exists ? new PcOld(file.Length, file.LastWriteTimeUtc) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>
/// What a copy to this PC would bring, or why there is none (<see cref="Refusal"/>, the news as it stands). With a
/// <see cref="Question"/> it needs a yes first; without one it starts at once. <see cref="Files"/>, <see cref="Bytes"/> and
/// <see cref="Time"/> are of everything it can copy; <see cref="Big"/> are the files of 4 GiB or more, which it can't.
/// </summary>
public sealed record CopyToPcPlan(FolderRead From, IReadOnlyList<string> Names, string ToFolder, IReadOnlyList<PcEntry> Entries)
{
    public FilesResult? Refusal { get; init; }

    public FileQuestion? Question { get; init; }

    public TimeSpan Time { get; init; }

    /// <summary>The files of 4 GiB or more, as <see cref="PcEntry.Shown"/> has them.</summary>
    public IReadOnlyList<string> Big { get; init; } = [];

    /// <summary>How many files and folders in the folders copied have a name or a path Loadout Bay can't use.</summary>
    public int LeftOut { get; init; }

    /// <summary>The folders on the PS2 the plan listed, as Loadout Bay takes them, and how many entries each has.</summary>
    internal IReadOnlyList<(string Path, int Entries)> Listed { get; init; } = [];

    public int Files { get; } = Entries.Count(entry => !entry.IsFolder);

    public int Folders { get; } = Entries.Count(entry => entry.IsFolder);

    public long Bytes { get; } = Entries.Sum(entry => entry.Size);

    internal TransferWay Way => From.Place.Kind switch
    {
        PlaceKind.Stick => TransferWay.FromStick,
        PlaceKind.Partition => TransferWay.FromHardDisk,
        _ => TransferWay.FromCard,
    };

    // The files an answer copies.
    internal IEnumerable<PcEntry> Copied(OnPcAlready there) => Entries.Where(entry => !entry.IsFolder && !(entry.There && there == OnPcAlready.Skip));
}

/// <summary>Why a copy ended before its last file.</summary>
internal enum CopyStop
{
    None,
    Cancelled,

    /// <summary>The connection to Loadout Bay was lost, or an answer didn't come.</summary>
    Lost,

    /// <summary>The stick or card was taken out, or the hard disk doesn't answer.</summary>
    Gone,

    /// <summary>Another stick or card is in.</summary>
    Swapped,

    /// <summary>Loadout Bay is installing a game.</summary>
    Busy,

    /// <summary>
    /// It has to wait for something else of the hard disk's, in the failure's own words: a change of OPL's partition that runs or isn't
    /// settled, or a change of the partition list the disk took only a part of. Nothing was changed.
    /// </summary>
    Waits,

    /// <summary>This PC's drive is full.</summary>
    PcFull,

    /// <summary>This PC's drive is gone, or didn't take what was written.</summary>
    PcFailed,

    /// <summary>The place on the PS2 is full.</summary>
    Ps2Full,

    /// <summary>The stick is write-protected.</summary>
    Protected,

    /// <summary>A file's commit failed, and the file may not be as it was.</summary>
    Failed,
}

/// <summary>
/// A file or folder that couldn't be copied while the others went on: <paramref name="Reads"/> for one that didn't read to its end,
/// <paramref name="OnPc"/> for one of this PC's; <paramref name="Log"/> is what Logs keeps.
/// </summary>
internal sealed record CopyFailure(string Name, string Reason, bool Reads, bool OnPc, string Log);

/// <summary>How a copy to this PC ended, for <see cref="FilesTexts.CopiedToPc"/>.</summary>
internal sealed record CopyToPcEnd(CopyToPcPlan Plan)
{
    public CopyStop Stop { get; init; }

    /// <summary>For <see cref="CopyStop.Gone"/> and <see cref="CopyStop.PcFailed"/>, why, in words.</summary>
    public string Reason { get; init; } = string.Empty;

    /// <summary>For <see cref="CopyStop.Lost"/>, that another PS2 answered as Loadout connected again; empty for none.</summary>
    public string Other { get; init; } = string.Empty;

    /// <summary>The files that were to be copied, without those skipped.</summary>
    public int Files { get; init; }

    /// <summary>The files that are whole on this PC, as <see cref="PcEntry.Shown"/> has them.</summary>
    public IReadOnlyList<string> Copied { get; init; } = [];

    /// <summary>The file it was at when it stopped, whose unfinished copy was deleted; null between two, and for one that stays.</summary>
    public string? Half { get; init; }

    public int Skipped { get; init; }

    public IReadOnlyList<CopyFailure> Failures { get; init; } = [];

    /// <summary>The files <see cref="Failures"/> stand for: a folder that couldn't be made is one failure and all its files.</summary>
    public int NotCopied { get; init; }

    public IReadOnlyList<(string From, string To)> Renamed { get; init; } = [];

    /// <summary>The copies that didn't get the name of the old file they were to replace, the name each has, and whether the old one is still there.</summary>
    public IReadOnlyList<(string From, string To, bool OldStays)> Beside { get; init; } = [];

    /// <summary>
    /// What ends a whole copy at a failure of Loadout Bay's; <see cref="CopyStop.None"/> for one that is a single file's, as a file of two
    /// names on the USB stick (<see cref="BayBusyWith.TwoNames"/>) is, though its status is an install's.
    /// </summary>
    public static CopyStop StopOf(LoadoutBayException failure) => failure switch
    {
        BayStickSwappedException or BayCardSwappedException => CopyStop.Swapped,
        _ when Ps2CardReader.Lost(failure) => CopyStop.Lost,
        { Status: BayWire.StatusNoDevice } => CopyStop.Gone,
        { ChangeHeld: true } or { WaitsForOpl: true } => CopyStop.Waits,
        { BusyWith: BayBusyWith.TwoNames } => CopyStop.None,
        { Status: BayWire.StatusBusy } => CopyStop.Busy,
        _ => CopyStop.None,
    };
}

/// <summary>Copy to this PC…: what is selected, folders whole, into a folder of the user's.</summary>
public static class CopyToPc
{
    // A file takes whole units of its drive: NTFS's, and FAT32's on most sticks and cards.
    private const long DriveUnit = 4096;

    /// <summary>
    /// Looks at what a copy of <paramref name="names"/> (names in <paramref name="from"/>, as <see cref="BayBrowseEntry.Name"/>
    /// has them) into <paramref name="toFolder"/> would bring, changing nothing on this PC or the PS2: every folder is listed to
    /// its end, each file gets the name it has here, and what is there already is found. A folder that is there takes what is in
    /// the one copied, as in File Explorer; a file never goes in place of a folder, or the other way round, but gets a number.
    /// It asks when files are there already, or when a copy from the USB stick takes <see cref="FilesLimits.AskFrom"/> or longer.
    /// A cancel and a failed read are refusals too. The connection isn't needed after it. <paramref name="freeBytes"/> gives a
    /// folder's free room, null where that isn't known; without it, Windows does.
    /// </summary>
    public static async Task<CopyToPcPlan> PlanAsync(
        LoadoutBayClient bay, FolderRead from, IReadOnlyList<string> names, string toFolder, TransferTime time, FilesLimits limits,
        Func<string, bool> hasRecycleBin, IProgress<CardNews>? progress, CancellationToken cancellationToken, Func<string, long?>? freeBytes = null)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentException.ThrowIfNullOrEmpty(toFolder);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(hasRecycleBin);
        var wanted = names.ToHashSet(StringComparer.Ordinal);
        var items = from.Browse.Entries.Where(entry => wanted.Contains(entry.Name)).ToList();
        if (items.Count == 0 || items.DistinctBy(item => item.Name).Count() != wanted.Count)
        {
            throw new ArgumentException("Only what the folder lists can be copied.", nameof(names));
        }

        toFolder = Path.GetFullPath(toFolder);
        IReadOnlyList<string> shown = [.. items.DistinctBy(item => item.Name).Select(item => BayWire.NameText(item.Name))];
        var walk = new Walk(bay, from, progress, cancellationToken);
        FilesResult? refusal = null;
        try
        {
            await walk.AddAsync(-1, from.Inner, string.Empty, items, toFolder, toFolder).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            refusal = new FilesResult(FilesTexts.StoppedBefore);
        }
        catch (LoadoutBayException ex)
        {
            var end = new CopyToPcEnd(new CopyToPcPlan(from, shown, toFolder, [])) { Stop = CopyToPcEnd.StopOf(ex), Reason = ex.Message };
            refusal = new FilesResult(end.Stop is CopyStop.None or CopyStop.Lost ? FilesTexts.NotCounted(walk.At, ex.Message) : FilesTexts.CopiedToPc(end))
            {
                ReadAgain = true,
            };
        }

        var plan = new CopyToPcPlan(from, shown, toFolder, walk.Entries) { Big = walk.Big, LeftOut = walk.LeftOut, Listed = walk.Listed };
        plan = plan with { Time = time.Of(plan.Way, plan.Bytes, plan.Files) };
        if (refusal is null && plan.Entries.Count == 0)
        {
            refusal = new FilesResult(FilesTexts.OnlyBig(plan.Big));
        }

        return refusal is not null ? plan with { Refusal = refusal }
            : Asked(plan, time, limits, Drives(plan, hasRecycleBin, freeBytes ?? FreeBytes));
    }

    // A drive files of the copy go to: a folder on it, its free room, null where that isn't known, and whether it has a
    // Recycle Bin.
    private sealed record PcDrive(string Folder, long? Free, bool Bin, IReadOnlyList<PcEntry> Files)
    {
        // The most room an answer needs there at any moment. A file that replaces one is whole beside it first; then the old
        // one's room is free again, but where a Recycle Bin keeps it.
        public long Need(OnPcAlready there)
        {
            var (now, most) = (0L, 0L);
            foreach (var entry in Files.Where(entry => !(entry.There && there == OnPcAlready.Skip)))
            {
                now += OnDrive(entry.Size);
                most = Math.Max(most, now);
                now -= there == OnPcAlready.Replace && !Bin && entry.Old is { } old ? OnDrive(old.Size) : 0;
            }

            return most;
        }

        public bool Fits(OnPcAlready there) => !(Need(there) > Free);
    }

    // The drives the files go to: the folder's copied to, and those that links to folders in it lead to.
    private static List<PcDrive> Drives(CopyToPcPlan plan, Func<string, bool> hasRecycleBin, Func<string, long?> freeBytes) =>
    [
        .. plan.Entries.Where(entry => !entry.IsFolder)
            .GroupBy(entry => entry.Room)
            .Select(room => (Room: room.Key, Final: PcFile.Final(Nearest(room.Key)), Files: room))
            .GroupBy(room => Path.GetPathRoot(room.Final), StringComparer.OrdinalIgnoreCase)
            .Select(drive => (First: drive.First(), Files: drive.SelectMany(room => room.Files)))
            .Select(drive => new PcDrive(
                drive.First.Room == plan.ToFolder ? plan.ToFolder : drive.First.Final, freeBytes(drive.First.Room), hasRecycleBin(drive.First.Final),
                [.. drive.Files])),
    ];

    // A folder, or the first above it that is there.
    private static string Nearest(string folder)
    {
        var at = folder;
        while (!Directory.Exists(at))
        {
            if (Path.GetDirectoryName(at) is not { } above)
            {
                return folder;
            }

            at = above;
        }

        return at;
    }

    // The plan with its question where it needs one, or refused where there is no room.
    private static CopyToPcPlan Asked(CopyToPcPlan plan, TransferTime time, FilesLimits limits, List<PcDrive> drives)
    {
        var there = plan.Entries.Where(entry => entry.There).Select(entry => entry.Shown).ToList();
        var recycleBin = drives.Where(drive => drive.Files.Any(entry => entry.There)).All(drive => drive.Bin);
        // Where skipping leaves nothing to copy, that answer is none.
        var least = there.Count == plan.Files ? OnPcAlready.Replace : OnPcAlready.Skip;
        if (drives.Find(drive => !drive.Fits(least)) is { } full)
        {
            return plan with { Refusal = new FilesResult(FilesTexts.NoRoomOnPc(full.Folder, full.Need(least), full.Free!.Value)) };
        }

        if (there.Count == 0)
        {
            return plan.Way != TransferWay.FromStick || plan.Files == 0 || plan.Time < limits.AskFrom ? plan : plan with
            {
                Question = new FileQuestion(
                    FilesTexts.AskCopyToPc(plan.Names), FilesTexts.SlowStick(plan.Bytes, plan.Time), CardQuestionKind.Question, false, "_Copy", "Cancel"),
            };
        }

        var items = FilesTexts.Listed(there);
        var folder = FilesTexts.Shown(plan.ToFolder);
        var views = Enum.GetValues<OnPcAlready>().Select(View).ToList();
        return plan with
        {
            Question = new FileQuestion(FilesTexts.AskReplaceOnPc(there), views[0].Body!, CardQuestionKind.Question, false, "_Copy", "Cancel")
            {
                Items = items,
                Note = views[0].Note,
                NoteWarns = views[0].NoteWarns,
                Picker = FilesTexts.AlreadyOnPc(there.Count, recycleBin),
                Show = answer => views[answer.Option],
            },
        };

        // What a choice copies, how long that takes, and whether it fits.
        CardView View(OnPcAlready choice)
        {
            var (bytes, files) = (plan.Copied(choice).Sum(entry => entry.Size), plan.Copied(choice).Count());
            var takes = time.Of(plan.Way, bytes, files);
            var body = FilesTexts.AreThere(there.Count, folder)
                + (takes < limits.AskFrom ? string.Empty
                    : " " + (plan.Way == TransferWay.FromStick ? FilesTexts.SlowStick(bytes, takes) : FilesTexts.Takes(bytes, takes)));
            var note = drives.Find(drive => !drive.Fits(choice)) is { } small
                ? FilesTexts.NoRoomNote(small.Folder, small.Need(choice), small.Free!.Value) : string.Empty;
            return new CardView(items, note, note.Length > 0, note.Length == 0, "_Copy", null, body, CardQuestionKind.Question, false);
        }
    }

    /// <summary>The room a file of so many bytes takes on this PC's drive.</summary>
    internal static long OnDrive(long size) => (size + DriveUnit - 1) / DriveUnit * DriveUnit;

    /// <summary>What Windows says is free for this user where a folder is, or will be made; null where it doesn't tell.</summary>
    internal static long? FreeBytes(string folder) => PcFile.FreeBytes(Nearest(folder));

    // Lists the folders copied, and names everything in them for this PC.
    private sealed class Walk(LoadoutBayClient bay, FolderRead from, IProgress<CardNews>? progress, CancellationToken cancellationToken)
    {
        private int _files;

        public List<PcEntry> Entries { get; } = [];

        public List<string> Big { get; } = [];

        public int LeftOut { get; private set; }

        public List<(string Path, int Entries)> Listed { get; } = [(from.Place.PathOf(from.Inner), from.Browse.Entries.Count + from.Browse.LeftOut)];

        /// <summary>The folder it read last, as a person reads its name.</summary>
        public string At { get; private set; } = from.Place.InWords;

        // The entries of the folder at inner (its path in the place) and shown (from the folder they were selected in), into
        // pcFolder, null where nothing is there yet, on the drive of the folder room.
        public async Task AddAsync(int parent, string inner, string shown, IReadOnlyList<BayBrowseEntry> entries, string? pcFolder, string room)
        {
            // A damaged folder may list a name twice: Loadout Bay reads the first.
            entries = [.. entries.DistinctBy(entry => entry.Name)];

            // A size of 4 GiB or more isn't listed, and such a file can't be read.
            var small = entries.Where(entry => entry.IsFolder || entry.Size != uint.MaxValue).ToList();
            Big.AddRange(entries.Where(entry => !entry.IsFolder && entry.Size == uint.MaxValue).Select(entry => Beside(shown, entry)));
            var there = There(pcFolder);
            var named = Named(small, there);
            foreach (var entry in small)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var name = named[entry.Name];
                var wire = inner.Length == 0 ? entry.Wire : inner + "/" + entry.Wire;
                var on = pcFolder is not null && there.ContainsKey(name) ? Path.Combine(pcFolder, name) : null;
                Entries.Add(new PcEntry(
                    parent, from.Place.PathOf(wire), entry.Name, name, entry.IsFolder, entry.IsFolder ? 0 : entry.Size, entry.Modified,
                    !entry.IsFolder && on is not null)
                {
                    Shown = Beside(shown, entry),
                    Old = entry.IsFolder || on is null ? null : PcOld.At(on),
                    Room = room,
                });
                if (!entry.IsFolder)
                {
                    _files++;
                    continue;
                }

                var index = Entries.Count - 1;
                At = BayWire.NameText(entry.Name);
                progress?.Report(FilesTexts.Counting(At, _files));
                var browse = await bay.BrowseAsync(from.Place.PathOf(wire), cancellationToken).ConfigureAwait(false);
                if (PlaceMark.Of(browse.Stick) != from.Mark)
                {
                    throw PlaceWatch.AnotherStick();
                }

                LeftOut += browse.LeftOut;
                Listed.Add((from.Place.PathOf(wire), browse.Entries.Count + browse.LeftOut));
                await AddAsync(index, wire, Beside(shown, entry), browse.Entries, on, on is not null && LeadsAway(on) ? on : room).ConfigureAwait(false);
            }
        }

        private static bool LeadsAway(string folder)
        {
            try
            {
                return PcFile.IsLink(folder);
            }
            catch (IOException)
            {
                return false;
            }
        }

        private static string Beside(string shown, BayBrowseEntry entry) =>
            (shown.Length == 0 ? string.Empty : shown + "\\") + BayWire.NameText(entry.Name);

        // The name each gets here, by its name on the PS2, no two the same: those that need no change first, so that they keep
        // it. A file never gets the name of a folder that is there, nor a folder that of a file.
        private static Dictionary<string, string> Named(List<BayBrowseEntry> entries, Dictionary<string, bool> there)
        {
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var named = new Dictionary<string, string>(StringComparer.Ordinal);
            var changed = new List<BayBrowseEntry>();
            foreach (var entry in entries)
            {
                var name = PcCopies.WindowsName(entry.Name, NoNames());
                if (name.Equals(BayWire.NameText(entry.Name), StringComparison.Ordinal) && Fits(name, entry) && taken.Add(name))
                {
                    named.Add(entry.Name, name);
                }
                else
                {
                    changed.Add(entry);
                }
            }

            foreach (var entry in changed)
            {
                // Its first number where the name itself is another's. One a copy before this gave is asked about as any other.
                var name = PcCopies.WindowsName(entry.Name, NoNames());
                if (!Fits(name, entry) || !taken.Add(name))
                {
                    var all = NoNames();
                    all.UnionWith(taken);
                    all.UnionWith(there.Where(each => each.Value != entry.IsFolder).Select(each => each.Key));
                    name = PcCopies.WindowsName(entry.Name, all);
                    taken.Add(name);
                }

                named.Add(entry.Name, name);
            }

            return named;

            static HashSet<string> NoNames() => new(StringComparer.OrdinalIgnoreCase);

            bool Fits(string name, BayBrowseEntry entry) => !there.TryGetValue(name, out var folder) || folder == entry.IsFolder;
        }

        // What a folder on this PC holds, by name, and whether each is a folder; nothing where it isn't there or doesn't open.
        private static Dictionary<string, bool> There(string? folder)
        {
            var there = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var each in folder is not null && Directory.Exists(folder) ? new DirectoryInfo(folder).EnumerateFileSystemInfos() : [])
                {
                    there[each.Name] = each.Attributes.HasFlag(FileAttributes.Directory);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The copy finds a taken name itself, and gives the file a number then.
            }

            return there;
        }
    }
}
