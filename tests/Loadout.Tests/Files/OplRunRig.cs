using System.Text;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Persistence;
using Loadout.Setup;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>
/// A PS2 with OPL in <c>+OPL</c>, Free HDBoot's menu that starts OPL and Loadout Bay from there, and the runs that change OPL's partition, each
/// with its question before it.
/// </summary>
internal sealed class OplRunRig : IDisposable
{
    public const string CardMenu = "mc0:/SYS-CONF/FREEMCB.CNF";
    public const string OplItem = "Open PS2 Loader|hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF";
    public const string BayItem = "Loadout Bay|hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf";
    public const string BayPath = "/APPS/Loadout-Bay/loadout-bay.elf";
    public const string Old = "hdd0:+OPL:pfs:";
    public const string New = "hdd0:+OPL2:pfs:";

    // A run that waits for ever fails instead.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    private readonly LoaderFileStore _hashes;

    public OplRunRig(bool fromStick = false, string version = "0.12.0")
    {
        BayUpgrade.FirstWait = TimeSpan.Zero;
        BayUpgrade.RetryInterval = TimeSpan.FromMilliseconds(20);
        Rig = new CopyRig(OplDisk.Bay(fromStick, version));
        Bay.OplStepsPerStatus = 8;
        Bay.Partitions!.Insert(1, new("__sysconf", 128));
        foreach (var partition in new[] { "+OPL", "+OPL2", "+OPL3" })
        {
            Bay.PlaceSpaces["hdd0:" + partition] = new(128L << 20, 4_000_000, 8192, true, 0);
        }

        Bay.WithFile("hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF", [0x7F, (byte)'E', (byte)'L', (byte)'F', 1]);
        Bay.WithLauncher("fmcb", FreeHdBootCnf, Latin1(MenuText(OplItem, BayItem)));
        CopiesRoot = Path.Combine(Rig.Beside("Files backups"), "Settings");
        var data = Rig.Beside("setup data");
        Store = new SetupCopyStore(TestDatabase.At(Path.Combine(data, "loadout.sqlite")));
        _hashes = new LoaderFileStore(TestDatabase.At(Path.Combine(data, "loadout.sqlite")));

        // What the PS2 was asked for, once it runs a job or a menu is written, in order.
        Bay.BeforePathRequest = (command, path) =>
        {
            BeforePath?.Invoke(command, path);
            if (command == BayWire.CommandPathWrite)
            {
                lock (Events)
                {
                    Events.Add("write " + path + " by " + (Bay.RunTag.Length > 0 && Bay.RunTag == Tag ? "the new Loadout Bay" : "the old one") + (Bay.OplJobRuns ? " in the job" : string.Empty));
                }
            }
        };
    }

    public CopyRig Rig { get; }

    public FakeLoadoutBay Bay => Rig.Bay;

    public SetupCopyStore Store { get; }

    public string CopiesRoot { get; set; }

    public List<string> Events { get; } = [];

    public Action<uint, string>? BeforePath { get; set; }

    public byte[]? Elf { get; set; }

    /// <summary>What keeps how the PS2 was seen to start, as the App's runs have it; null for nothing.</summary>
    public OplMoveLook? Look { get; set; }

    public TimeSpan RestartWait { get; set; } = TimeSpan.FromSeconds(20);

    public CancellationToken Leaves { get; set; }

    public Func<Task> Held { get; set; } = () => Task.CompletedTask;

    public Func<CardNews, bool> Begins { get; set; } = _ => true;

    /// <summary>What the page heard, each line once in a row.</summary>
    public List<CardNews> Told { get; } = [];

    /// <summary>Hears each line as it comes, on the run's thread.</summary>
    public Action<CardNews>? Hears { get; set; }

    /// <summary>The tag of the last job asked for.</summary>
    public string Tag => Bay.OplRequests.Count == 0 ? string.Empty : Bay.OplRequests[^1].Tag;

    /// <summary>The PS2 as PS2 Setup read it last.</summary>
    public SetupSnapshot? Setup { get; set; }

    public FilesContext Context => new(Setup!, null, null) { Start = Look?.StartOf(Setup!.Info.ConsoleKey) };

    public FilesRunner Runner => new(Rig.Turn, Rig.ConnectAsync, Rig.Copies, Rig.Records, Rig.Time, FilesLimits.Default, _ => { }, _ => true, Rig.Log, Rig.Clock)
    {
        Opl = new OplRunParts(Store, () => CopiesRoot, (bay, host, ct) => SetupReader.ReadAsync(bay, host, _hashes, ct), () => Elf is null ? null : new ReadOnlyMemory<byte>(Elf))
        {
            Port = Bay.Port, AskEvery = TimeSpan.Zero, RestartWait = RestartWait, Look = Look, BayVersion = "0.12.0",
        },
        Leaves = Leaves,
        Held = () => Held(),
        Begins = line => Begins(line),
    };

    public string Menu => Encoding.Latin1.GetString(Bay.PathFiles[FreeHdBootCnf]);

    public string Setting => Encoding.ASCII.GetString(Bay.PathFiles[FakeLoadoutBay.OplSettingPath]);

    public void Dispose() => Rig.Dispose();

    /// <summary>Changes the menu on the PS2.</summary>
    public void PutMenu(params string[] items) => Bay.PathFiles[FreeHdBootCnf] = Latin1(MenuText(items));

    public string[] Paths(string item, string file = FreeHdBootCnf)
    {
        var menu = MenuFile.Parse(file == FreeHdBootCnf ? MenuFamily.FreeHdBoot : MenuFamily.FreeMcBoot, Bay.PathFiles[file]);
        return [.. menu.Items.Single(each => each.Name == item).Paths];
    }

    /// <summary>The PS2 as a Connect reads it.</summary>
    public async Task<SetupSnapshot> ReadAsync()
    {
        using var bay = await Rig.ConnectAsync();
        return Setup = await SetupReader.ReadAsync(bay, Host, _hashes, CancellationToken.None);
    }

    /// <summary>The question of a move, as the Files tab asks it.</summary>
    public async Task<OplMovePlan> PlanMoveAsync(string? updates = null)
    {
        await ReadAsync();
        using var bay = await Rig.ConnectAsync();
        var plan = await OplMovePlans.PlanAsync(bay, Context, 0, false, OplMovePlans.LookAtMenus, null, CancellationToken.None, updates);
        Assert.True(plan.Refusal is null, plan.Refusal?.News.ToString());
        return plan;
    }

    /// <summary>The answer of so many MB.</summary>
    public static FileAnswer Size(OplMovePlan plan, int megabytes = 1024)
    {
        Assert.Contains(megabytes, plan.Sizes);
        return new FileAnswer(plan.Sizes.ToList().IndexOf(megabytes), 0, string.Empty);
    }

    /// <param name="turnIsFree">Whether nobody else waits for the turn, so that it is free after the run.</param>
    public Task<FilesResult> MoveAsync(OplMovePlan plan, int megabytes = 1024, bool turnIsFree = true, CancellationToken ct = default) =>
        RunAsync(progress => Runner.MoveOplAsync(plan, Size(plan, megabytes), progress, ct), turnIsFree);

    public async Task<FilesResult> MoveAsync(CancellationToken ct = default) => await MoveAsync(await PlanMoveAsync(), ct: ct);

    /// <summary>OPL moved, and everything went as it should.</summary>
    public async Task MovedAsync()
    {
        var result = await MoveAsync();
        Assert.True(result.News.Kind == CardNewsKind.Ok, result.News.ToString());
        Clear();
    }

    public async Task<OplSwitchPlan> PlanSwitchAsync(string to)
    {
        await ReadAsync();
        return await Runner.PlanSwitchOplAsync(Context, to, new InlineProgress<CardNews>(_ => { }), CancellationToken.None).WaitAsync(Limit);
    }

    public Task<FilesResult> SwitchAsync(OplSwitchPlan plan, CancellationToken ct = default) => RunAsync(progress => Runner.SwitchOplAsync(plan, progress, ct));

    public async Task<OplFinishPlan> PlanFinishAsync()
    {
        await ReadAsync();
        return await Runner.PlanFinishOplAsync(Context, new InlineProgress<CardNews>(_ => { }), CancellationToken.None).WaitAsync(Limit);
    }

    public Task<FilesResult> FinishAsync(OplFinishPlan plan, CancellationToken ct = default) => RunAsync(progress => Runner.FinishOplAsync(plan, progress, ct));

    /// <summary>Remove partition… of one that OPL left, as the Files tab begins it: by the page's read, which was judged.</summary>
    public async Task<OldOplPlan> PlanRemoveOldAsync(string name = "+OPL", OldOplPlan? asked = null, FileAnswer? answer = null, CancellationToken ct = default)
    {
        if (asked is null)
        {
            await ReadAsync();
            Setup = Look?.Judged(Setup!) ?? Setup;
        }

        return await Runner.PlanRemoveOldOplAsync(new Place(PlaceKind.Partition, name), Context, new InlineProgress<CardNews>(_ => { }), ct, null, asked, answer).WaitAsync(Limit, CancellationToken.None);
    }

    public Task<FilesResult> RemoveOldAsync(OldOplPlan plan, CancellationToken ct = default) =>
        RunAsync(progress => Runner.RemoveOldOplAsync(plan, new FileAnswer(0, 0, string.Empty), progress, ct));

    public Task<FilesResult> WatchAsync(CancellationToken ct = default) => RunAsync(progress => Runner.WatchOplAsync(Host, progress, ct));

    /// <summary>Forgets what was asked and told so far.</summary>
    public void Clear()
    {
        Told.Clear();
        Events.Clear();
        Bay.Commands.Clear();
        Bay.PathRequests.Clear();
        Bay.OplRequests.Clear();
    }

    private async Task<FilesResult> RunAsync(Func<IProgress<CardNews>, Task<FilesResult>> run, bool turnIsFree = true)
    {
        var result = await run(new InlineProgress<CardNews>(line =>
        {
            lock (Told)
            {
                if (Told.Count == 0 || Told[^1] != line)
                {
                    Told.Add(line);
                }
            }

            Hears?.Invoke(line);
        })).WaitAsync(Limit);

        // Whatever happened, the turn is free again, no news holds what nobody may read, and nothing was sent that the fake doesn't know.
        Assert.True(!turnIsFree || Rig.Turn.Holder is null);
        var texts = Told.Append(result.News).SelectMany(news => new[] { news.Headline, news.Detail, news.RailLine ?? string.Empty, news.NoStop ?? string.Empty }).Concat(Rig.Log.Recent).ToList();
        Assert.DoesNotContain(texts, text => Setup?.Info.ConsoleKey is { } key && text.Contains(key, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(texts.Take(texts.Count - Rig.Log.Recent.Count), text => text.Contains("conf_hdd", StringComparison.Ordinal) || text.Contains("  ", StringComparison.Ordinal));
        return result;
    }
}
