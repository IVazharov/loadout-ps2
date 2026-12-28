using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Fakes;
using Loadout.Persistence;
using Microsoft.Win32.SafeHandles;

namespace Loadout.Files;

/// <summary>
/// A fake PS2 with files, a folder of the test's own to copy them to, and a Recycle Bin that is a list: nothing here touches the
/// user's folders or Windows' own bin.
/// </summary>
internal sealed class CopyRig : IDisposable
{
    /// <summary>The mark of the stick in the PS2, and of another as big.</summary>
    public static readonly BayStickMark Stick = new(1_953_124, 8192, 0x5A3C1E07);
    public static readonly BayStickMark AnotherStick = new(1_953_124, 8192, 0x11112222);

    public static readonly Place Opl = new(PlaceKind.Partition, "+OPL");

    // A run that waits for ever fails instead.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-copy-").FullName;
    private readonly ManualResetEventSlim _over = new();

    public CopyRig(BayFreeSpace? disk = null)
        : this(new FakeLoadoutBay(version: LoadoutBayClient.DeleteStepsBayVersion, disk: disk))
    {
    }

    /// <summary>With a PS2 of the test's own.</summary>
    public CopyRig(FakeLoadoutBay bay)
    {
        To = Path.Combine(_root, "to");
        Directory.CreateDirectory(To);
        Bay = bay;
        Bay.Clock = Clock;
        Bay.PathFolders.Add("hdd0:+OPL");
        Bay.PathFolders.Add("mass0:");
        PutIn(Stick);
        Recycle = files => Recycled.AddRange(files.Select(file =>
        {
            var old = File.ReadAllText(file);
            File.Delete(file);
            return (Path.GetFileName(file), old);
        }));
    }

    public FakeClock Clock { get; } = new();

    public FakeLoadoutBay Bay { get; }

    /// <summary>The folder copied to.</summary>
    public string To { get; }

    /// <summary>Which PC this is: each has records and copies of its own, and connects to the same PS2.</summary>
    public int Pc { get; set; }

    /// <summary>The folder of the copies Loadout keeps on this PC, not made yet.</summary>
    public string Kept => KeptOn(Pc);

    public string KeptOn(int pc) => Path.Combine(_root, pc == 0 ? "PS2 Files" : "PS2 Files of PC " + pc);

    /// <summary>Makes a folder beside the one copied to.</summary>
    public string Beside(string name) => Directory.CreateDirectory(Path.Combine(_root, name)).FullName;

    public TransferTime Time { get; } = new();

    public BayTurn Turn { get; } = new();

    public OperationLog Log { get; } = new();

    public List<CardNews> Told { get; } = [];

    /// <summary>What went to the Recycle Bin: the file's name and what was in it.</summary>
    public List<(string Name, string Text)> Recycled { get; } = [];

    public Action<IReadOnlyList<string>> Recycle { get; set; }

    public bool HasRecycleBin { get; set; } = true;

    /// <summary>Whether a folder's drive has a Recycle Bin, where not all are as <see cref="HasRecycleBin"/> says.</summary>
    public Func<string, bool>? Bins { get; set; }

    public long? Free { get; set; } = 1L << 40;

    /// <summary>A folder's free room, where a test looks at which is asked for.</summary>
    public Func<string, long?>? FreeIn { get; set; }

    /// <summary>What makes each file of a copy on this PC.</summary>
    public Func<string, FileStream> Create { get; set; } = PcFile.Create;

    public Func<FileStream, Stream> Through { get; set; } = file => file;

    /// <summary>What gives a copy on this PC its name.</summary>
    public Func<SafeFileHandle, string, bool> Rename { get; set; } = PcFile.TryRename;

    /// <summary>What a connection fails with; null connects.</summary>
    public LoadoutBayException? ConnectFails { get; set; }

    /// <summary>How many connections were made.</summary>
    public int Connections { get; private set; }

    public FilesRunner Runner => new(
        Turn, ConnectAsync, Copies, Records, Time,
        FilesLimits.Default, files => Recycle(files), folder => Bins?.Invoke(folder) ?? HasRecycleBin, Log, Clock)
    {
        FreeBytes = folder => FreeIn is null ? Free : FreeIn(folder),
        Create = file => Create(file),
        Through = file => Through(file),
        Rename = (file, path) => Rename(file, path),
    };

    /// <summary>The copies on this PC of what is replaced, in <see cref="Kept"/>.</summary>
    public PcCopies Copies => new(() => KeptIn ?? Kept, Store, Clock)
    {
        Through = file => ThroughKept(file), FlushToDisk = file => FlushKept(file), MakesFolder = folder => MakeKeptFolder(folder),
        DeletesFile = (file, ours) =>
        {
            BeforeKeptGoes();
            return PcFile.Delete(file, FileShare.Read | FileShare.Delete, ours);
        },
        DeletesFolder = folder =>
        {
            BeforeKeptGoes();
            Directory.Delete(folder);
        },
    };

    /// <summary>Comes before each of those copies and their folders is taken back.</summary>
    public Action BeforeKeptGoes { get; set; } = () => { };

    /// <summary>What makes each folder of the copies of what is replaced or deleted.</summary>
    public Func<string, bool> MakeKeptFolder { get; set; } = PcFile.TryMakeFolder;

    /// <summary>What brings the copies of what is replaced to the disk; nothing here.</summary>
    public Action<FileStream> FlushKept { get; set; } = _ => { };

    /// <summary>Another folder for <see cref="Copies"/> than <see cref="Kept"/>.</summary>
    public string? KeptIn { get; set; }

    /// <summary>What the copies of what is replaced go through.</summary>
    public Func<FileStream, Stream> ThroughKept { get; set; } = file => file;

    public FilesRecords Records => new(Store);

    public FilesStore Store => new(DatabaseIsFile ? DatabaseFile : TestDatabase.At(DatabaseFile));

    /// <summary>The records are in a file on the disk, for a test about that file; set before anything is in them.</summary>
    public bool DatabaseIsFile { get; set; }

    private string DatabaseFile => Path.Combine(_root, Pc == 0 ? "data" : "data of PC " + Pc, "loadout.sqlite");

    /// <summary>This PC's records can't be read any more: the table of the changes under way is gone.</summary>
    public void BreakRecords() => Sql("DROP TABLE files_changes;");

    /// <summary>All that is in the folder of the copies Loadout keeps on this PC, the folders too.</summary>
    public string[] AllKept() => Directory.Exists(Kept) ? Directory.GetFileSystemEntries(Kept, "*", SearchOption.AllDirectories) : [];

    /// <summary>How many of those copies and their folders are recorded.</summary>
    public long KeptRecords()
    {
        _ = Store.Changes(string.Empty);
        return (long)Sql("SELECT (SELECT COUNT(*) FROM files_copies) + (SELECT COUNT(*) FROM files_folders);")!;
    }

    private object? Sql(string text)
    {
        using var database = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = Store.DatabasePath, Pooling = false }.ToString());
        database.Open();
        using var command = database.CreateCommand();
        command.CommandText = text;
        return command.ExecuteScalar();
    }

    public void Dispose()
    {
        _over.Dispose();
        Bay.Dispose();
        TempDirectory.Delete(_root);
    }

    /// <summary>Puts a stick in the PS2: its mark in every answer that has one.</summary>
    public void PutIn(BayStickMark stick)
    {
        Bay.StickMark = stick;
        Bay.PlaceSpaces["mass0:/"] = new((long)stick.Clusters * stick.ClusterBytes, 1L << 30, (int)stick.ClusterBytes, true, stick.Serial);
    }

    /// <summary>A file on the PS2, with the folders it is in.</summary>
    public byte[] Put(string path, int length = 10, int seed = 1)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        Folder(path[..path.LastIndexOf('/')]);
        Bay.PathFiles[path] = bytes;
        return bytes;
    }

    /// <summary>A file on the PS2 that only lists its size, its bytes made as they are read.</summary>
    public void PutSize(string path, long size)
    {
        Folder(path[..path.LastIndexOf('/')]);
        Bay.PathSizes[path] = size;
    }

    public void Folder(string path)
    {
        for (var at = path; at.Contains('/', StringComparison.Ordinal); at = at[..at.LastIndexOf('/')])
        {
            Bay.PathFolders.Add(at);
        }
    }

    /// <summary>A file in the folder copied to, there before the copy.</summary>
    public void OnPc(string relative, string text = "old")
    {
        var file = Path.Combine(To, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    /// <summary>
    /// This PC is busy for this long, as with a disk that wakes up. Whenever Loadout Bay heard nothing for 10 s, the connection has a moment to say
    /// something, and a long one before the 30 s are over, as this PC may be busy with other tests: a real one has all of those seconds.
    /// </summary>
    public void IsBusyFor(TimeSpan time)
    {
        while (time > TimeSpan.Zero)
        {
            var step = time < BayWaits.Silence ? time : BayWaits.Silence;
            time -= step;
            Clock.Advance(step);
            var isLast = Clock.GetUtcNow() - Bay.Heard >= 2 * BayWaits.Silence;
            SpinWait.SpinUntil(() => Clock.GetUtcNow() - Bay.Heard < BayWaits.Silence, TimeSpan.FromSeconds(isLast ? 10 : 0.3));
        }
    }

    /// <summary>
    /// For a step of a job on this PC: nothing went over the connection for 10 s meanwhile, and Loadout Bay hangs up on the HELLO that comes due. The
    /// step then goes on for a moment, in which a job that doesn't wait for it ends (<see cref="EndedBeside"/>).
    /// </summary>
    public void LosesTheBay()
    {
        int Hellos() => Bay.Commands.Count(command => command == BayWire.CommandHello);
        var hellos = Hellos();
        Bay.HangUpOn = (BayWire.CommandHello, hellos + 1);
        Clock.Advance(BayWaits.Silence);
        Assert.True(SpinWait.SpinUntil(() => Hellos() > hellos, Limit));
        EndedBeside |= _over.Wait(TimeSpan.FromSeconds(0.3));
    }

    /// <summary>The same as the first copy kept on this PC is written ("write"), or brought to the disk ("flush").</summary>
    public void LosesTheBayAt(string step)
    {
        var lost = 0;
        void Loses()
        {
            if (Interlocked.Exchange(ref lost, 1) == 0)
            {
                LosesTheBay();
            }
        }

        if (step == "write")
        {
            ThroughKept = file => new SlowDrive(file, Loses);
        }
        else
        {
            FlushKept = _ => Loses();
        }
    }

    /// <summary>A job to its end, which <see cref="LosesTheBay"/> hears.</summary>
    public async Task<FilesResult> EndsAsync(Task<FilesResult> job)
    {
        try
        {
            return await job;
        }
        finally
        {
            _over.Set();
        }
    }

    /// <summary>Whether a job ended while a step of it on this PC still went on.</summary>
    public bool EndedBeside { get; private set; }

    public async Task<LoadoutBayClient> ConnectAsync(CancellationToken ct = default)
    {
        if (ConnectFails is not null)
        {
            throw ConnectFails;
        }

        Connections++;
        var bay = await TestConnections.ConnectAsync(Bay, ct);
        bay.Clock = Clock;
        return bay;
    }

    public async Task<FolderRead> ReadAsync(Place place, string inner = "")
    {
        using var bay = await ConnectAsync();
        return await FilesReader.ReadFolderAsync(bay, place, inner, CancellationToken.None);
    }

    /// <summary>The plan of a copy of these names, all the folder has when none is given.</summary>
    public async Task<CopyToPcPlan> PlanAsync(Place place, string inner = "", string[]? names = null, CancellationToken ct = default) =>
        await PlanAsync(await ReadAsync(place, inner), names, ct);

    public Task<CopyToPcPlan> PlanAsync(FolderRead from, string[]? names = null, CancellationToken ct = default) =>
        Runner.PlanCopyToPcAsync(from, names ?? [.. from.Browse.Entries.Select(entry => entry.Name)], To, new Hears(Told), ct).WaitAsync(Limit, CancellationToken.None);

    public Task<FilesResult> RunAsync(CopyToPcPlan plan, OnPcAlready? already = null, CancellationToken ct = default)
    {
        Assert.Null(plan.Refusal);
        Told.Clear();
        Bay.PathRequests.Clear();
        Bay.Commands.Clear();
        return Runner.CopyToPcAsync(plan, already is { } option ? new FileAnswer((int)option, 0, string.Empty) : plan.Question is null ? null : FileAnswer.Yes, new Hears(Told), ct)
            .WaitAsync(Limit, CancellationToken.None);
    }

    /// <summary>Everything in the folder copied to, a folder with a \ at its end.</summary>
    public string[] OnDisk() =>
    [
        .. Directory.EnumerateFileSystemEntries(To, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(To, path) + (Directory.Exists(path) ? "\\" : string.Empty))
            .Order(StringComparer.Ordinal),
    ];

    public byte[] Bytes(string relative) => File.ReadAllBytes(Path.Combine(To, relative));

    public string Text(string relative) => File.ReadAllText(Path.Combine(To, relative));

    /// <summary>The PS2's files that were read, each once, in order.</summary>
    public string[] Read() => [.. Bay.PathRequests.Where(request => request.Command == BayWire.CommandPathRead).Select(request => request.Path).Distinct()];

    private sealed class Hears(List<CardNews> told) : IProgress<CardNews>
    {
        public void Report(CardNews value)
        {
            lock (told)
            {
                told.Add(value);
            }
        }
    }
}

/// <summary>A file on a drive that takes its time over each write.</summary>
internal sealed class SlowDrive(FileStream file, Action writes) : MemoryStream
{
    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        writes();
        file.Write(buffer);
    }
}
