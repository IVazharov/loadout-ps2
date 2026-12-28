using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Setup;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>A fake PS2 with a 500 GB hard disk whose partitions the Files tab makes and removes, on connections that can be cut at every step.</summary>
internal sealed class PartitionRig : IDisposable
{
    public const string Name = "+OPL2";
    public const string Root = "hdd0:+OPL2";

    // A run that waits for ever fails instead.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    public PartitionRig()
    {
        Setup = Snapshot(Bay.ConsoleInfo);
        Bay.Partitions =
        [
            new("__mbr", 128, FakePartitionKind.Mbr), new("__net", 128), new("__common", 1024), new("+OPL", 4096), new("PP.SLUS-20312..GAME", 4096, FakePartitionKind.Game),
            new(Name, 2048), new("+MEDIA", 8192),
        ];
        Bay.PathFolders.Add(Root);
        Bay.KeepsFirstError = true;
        Opens(Name);
        Opens("+MEDIA");
        Bay.PathFolders.Add("hdd0:+MEDIA");
    }

    public CopyRig Rig { get; } = new(new BayFreeSpace(976_773_168, 0));

    public FakeLoadoutBay Bay => Rig.Bay;

    public SetupSnapshot Setup { get; set; }

    public FilesContext Context => new(Setup, null, null);

    public List<CardNews> Told { get; } = [];

    public Func<FileCopy, bool> StillWhole { get; set; } = PcCopies.StillWhole;

    public FilesRunner Runner => new(Rig.Turn, Rig.ConnectAsync, Rig.Copies, Rig.Records, Rig.Time, FilesLimits.Default, _ => { }, _ => true, Rig.Log, Rig.Clock)
    {
        FreeBytes = folder => Rig.FreeIn is null ? Rig.Free : Rig.FreeIn(folder),
        StillWhole = copy => StillWhole(copy),
        TitleOf = id => id.Canonical == "SLUS-20818" ? "Bionicle" : null,
    };

    public void Dispose() => Rig.Dispose();

    public void Opens(string name, bool opens = true) => Bay.PlaceSpaces["hdd0:" + name] = new(2L << 30, opens ? 1L << 30 : 0, opens ? 8192 : 0, opens, 0);

    /// <summary>The disk's own error at these folders of the partition, each time one of them is listed or the partition is counted.</summary>
    public void Unlisted(params string[] folders) => Unlisted(folders, BayWire.StatusIo);

    /// <summary>The same with another status, and with <paramref name="counts"/> the count works all the same.</summary>
    public void Unlisted(string[] folders, int status, bool counts = false)
    {
        var paths = folders.Select(folder => folder.Length == 0 ? Root : Root + "/" + folder).ToHashSet(StringComparer.Ordinal);
        Bay.PathListStatus = path => paths.Contains(path) ? status : 0;
        Bay.PathTreeStatus = path => path == Root && !counts ? status : 0;
    }

    /// <summary>Every folder lists from here on.</summary>
    public void Listed() => (Bay.PathListStatus, Bay.PathTreeStatus) = (null, null);

    /// <summary>Two files in APPS, one of 0 bytes, and an empty folder.</summary>
    public Dictionary<string, byte[]> Scene()
    {
        var files = new Dictionary<string, byte[]>
        {
            ["APPS/x.elf"] = Rig.Put(Root + "/APPS/x.elf", BayWire.FileChunkMaxBytes + 9, 1),
            ["APPS/sub/none"] = Rig.Put(Root + "/APPS/sub/none", 0, 2),
            ["readme.txt"] = Rig.Put(Root + "/readme.txt", 30, 3),
        };
        Rig.Folder(Root + "/empty");
        return files;
    }

    public BayPartitions Disk()
    {
        using var bay = Rig.ConnectAsync().GetAwaiter().GetResult();
        return bay.ListPartitionsAsync().GetAwaiter().GetResult();
    }

    public bool IsListed(string name = Name) => Bay.Partitions!.Exists(each => each.Name == name);

    public Task<RemovalPlan> PlanAsync(string name = Name, RemovalAgain? before = null, CancellationToken ct = default)
    {
        Told.Clear();
        return Runner.PlanRemovePartitionAsync(new Place(PlaceKind.Partition, name), Context, new Hears(Told), ct, before).WaitAsync(Limit, CancellationToken.None);
    }

    public async Task<RemovalPlan> AskedAsync(string name = Name)
    {
        var plan = await PlanAsync(name);
        Assert.True(plan.Off is null && plan.Refusal is null, plan.Off ?? plan.Refusal?.News.ToString());
        Assert.NotNull(plan.Question);
        Assert.Empty(Bay.PartitionsRemoved);
        return plan;
    }

    public Task<FilesResult> RemoveAsync(RemovalPlan plan, DeleteWay way = DeleteWay.CopyFirst, CancellationToken ct = default)
    {
        Told.Clear();
        Bay.PathRequests.Clear();
        Bay.Commands.Clear();
        return Runner.RemovePartitionAsync(plan, new FileAnswer(0, plan.Answers.ToList().IndexOf(way), string.Empty), new Hears(Told), ct).WaitAsync(Limit, CancellationToken.None);
    }

    public Task<FilesResult> MakeAsync(BayPartitions disk, string name, int megabytes, CancellationToken ct = default)
    {
        Told.Clear();
        Bay.Commands.Clear();
        return Runner.MakePartitionAsync(disk, Setup, new FileAnswer(disk.FitsMegabytes.ToList().IndexOf(megabytes), 0, name), new Hears(Told), ct).WaitAsync(Limit, CancellationToken.None);
    }

    public Task<RepairPlan> PlanRepairAsync(CancellationToken ct = default) => Runner.PlanRepairAsync(Setup.Host, new Hears(Told), ct).WaitAsync(Limit, CancellationToken.None);

    public Task<FilesResult> RepairAsync(RepairPlan plan, CancellationToken ct = default)
    {
        Told.Clear();
        return Runner.RepairListAsync(plan, FileAnswer.Yes, new Hears(Told), ct).WaitAsync(Limit, CancellationToken.None);
    }

    /// <summary>The files on this PC in the copies' folder, by their paths under the day's.</summary>
    public string[] OnPc() => !Directory.Exists(Rig.Kept) ? []
        : [.. Directory.EnumerateFiles(Rig.Kept, "*", SearchOption.AllDirectories).Select(path => string.Join('/', Path.GetRelativePath(Rig.Kept, path).Split('\\').Skip(2))).Order(StringComparer.Ordinal)];

    public static byte[] Copied(FilesResult result, string inner) => File.ReadAllBytes(Path.Combine(result.ShowOnPc!, inner.Replace('/', '\\')));

    public static (CardNewsKind Kind, string Headline, string Detail) Said(FilesResult result) => (result.News.Kind, result.News.Headline, result.News.Detail);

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
