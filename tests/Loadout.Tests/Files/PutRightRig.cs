using System.Security.Cryptography;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Setup;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>A fake PS2 whose files change through Loadout's own jobs, each of which can be cut short, and what the next Connect finds.</summary>
internal sealed class PutRightRig : IDisposable
{
    public const string Disk = "hdd0:+OPL/";
    public const string Stick = "mass0:/";
    public const string Card = "mc0:/";

    // A run that waits for ever fails instead.
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    private readonly string _pc;

    public PutRightRig(BayFreeSpace? disk = null)
    {
        Rig = new CopyRig(new FakeLoadoutBay(version: LoadoutBayClient.CutCopyBayVersion, disk: disk));
        _pc = Rig.Beside("pc");
        Setup = Snapshot(Rig.Bay.ConsoleInfo);
        Rig.Bay.PlaceSpaces["hdd0:+OPL"] = new(64L << 30, 4L << 30, 8192, true, 0);
    }

    public CopyRig Rig { get; }

    public FakeLoadoutBay Bay => Rig.Bay;

    public SetupSnapshot Setup { get; }

    public FilesContext Context => new(Setup, null, null);

    public string Key => Setup.Info.ConsoleKey!;

    public List<CardNews> Told { get; } = [];

    /// <summary>A delete the engine turns off gives why, and doesn't fail the test.</summary>
    public bool MayBeOff { get; set; }

    public IReadOnlyList<FilesRecord> Open => [.. Rig.Store.Changes(Key)];

    public FilesRunner Runner => new(Rig.Turn, Rig.ConnectAsync, Rig.Copies, Rig.Records, Rig.Time, FilesLimits.Default, _ => { }, _ => true, Rig.Log, Rig.Clock)
    {
        FreeBytes = _ => Rig.Free,
        StillWhole = StillWhole,
    };

    /// <summary>What a copy on this PC reads as once more, right before a change.</summary>
    public Func<FileCopy, bool> StillWhole { get; set; } = PcCopies.StillWhole;

    public FakeCard TheCard => Bay.Cards[0] ??= new FakeCard();

    public void Dispose() => Rig.Dispose();

    public static byte[] Made(int size, int seed)
    {
        var bytes = new byte[size];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    public static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    public static Place PlaceOf(string root) => Place.Of(root)!.Value.Place;

    public PlaceMark Mark(string path) => path.StartsWith(Stick, StringComparison.Ordinal) ? PlaceMark.Of(Bay.StickMark) : PlaceMark.None;

    public void Set(string path, byte[] bytes)
    {
        Folder(path[..path.LastIndexOf('/')]);
        if (path.StartsWith(Card, StringComparison.Ordinal))
        {
            TheCard.Put(path[Card.Length..], bytes, Bay.PathClock);
        }
        else
        {
            Bay.PathFiles[path] = bytes;
        }
    }

    public void Folder(string path)
    {
        if (!path.StartsWith("mc0:", StringComparison.Ordinal))
        {
            Rig.Folder(path);
        }
        else if (path.Length > Card.Length && TheCard.Info(path[Card.Length..]) is null)
        {
            TheCard.WithFolder(path[Card.Length..]);
        }
    }

    public byte[]? Get(string path) =>
        path.StartsWith(Card, StringComparison.Ordinal) ? Bay.Cards[0]?.File(path[Card.Length..]) : Bay.PathFiles.GetValueOrDefault(path);

    public void Remove(string path)
    {
        if (path.StartsWith(Card, StringComparison.Ordinal))
        {
            TheCard.Remove(path[Card.Length..]);
        }
        else
        {
            Bay.PathFiles.Remove(path);
        }
    }

    /// <summary>Every file of a place, by its path.</summary>
    public Dictionary<string, byte[]> All(string root) => root == Card
        ? Under(string.Empty).ToDictionary(path => Card + path, path => TheCard.File(path)!)
        : Bay.PathFiles.Where(file => file.Key.StartsWith(root, StringComparison.Ordinal)).ToDictionary();

    /// <summary>
    /// A record left open as a change was cut: with this PC's copy of the old file, but without <paramref name="copy"/>, and with
    /// the hashes Loadout gives it, a new file's only on a memory card.
    /// </summary>
    public FilesRecord Cut(FilesChange change, string path, byte[]? old, byte[]? sent, string? to = null, bool copy = true, int? files = null)
    {
        var card = path.StartsWith(Card, StringComparison.Ordinal);
        var batch = old is not null && copy && change is FilesChange.Replace or FilesChange.Delete && files is null
            ? Keep(path, old!, change == FilesChange.Delete ? PcCopyKind.Deleted : PcCopyKind.Replaced) : null;
        return Rig.Records.Open(
            new FilesRecord(
                0, Key, change, path, to, old?.Length, old is not null && (batch is not null || (card && change == FilesChange.Rename)) ? Hash(old) : null,
                sent?.Length, card && sent is not null ? Hash(sent) : null, files, batch, Rig.Clock.GetUtcNow(), Mark(path)),
            withoutCopy: batch is null);
    }

    /// <summary>A copy on this PC, and its batch.</summary>
    public string Keep(string path, byte[] bytes, PcCopyKind kind)
    {
        var (place, inner) = Place.Of(path)!.Value;
        var copies = Rig.Copies;
        var target = copies.Start(kind, place, inner, folder: false, Key, Mark(path));
        var file = copies.Add(target, string.Empty, bytes.Length, null);
        file.Write(bytes);
        copies.KeepAsync(file).GetAwaiter().GetResult();
        return target.Batch;
    }

    /// <summary>What a Connect finds.</summary>
    public async Task<IReadOnlyList<FilesFind>> FindAsync(CancellationToken ct = default)
    {
        Told.Clear();
        Bay.PathRequests.Clear();
        using var bay = await Rig.ConnectAsync(CancellationToken.None);
        var info = await bay.GetConsoleInfoAsync(CancellationToken.None);
        return await FilesPutRight.FindAsync(bay, info, Rig.Records, Rig.Copies, ct, new Hears(Told)).WaitAsync(Limit, CancellationToken.None);
    }

    public Task<FilesResult> RestoreAsync(FilesFind find, CancellationToken ct = default)
    {
        Told.Clear();
        Bay.PathRequests.Clear();
        return Runner.RestoreFindAsync(find, find.Question is null ? null : FileAnswer.Yes, new Hears(Told), ct).WaitAsync(Limit, CancellationToken.None);
    }

    public Task<FilesFind> CheckAsync(FilesFind find, CancellationToken ct = default) =>
        Runner.CheckFindAsync(find, new Hears(Told), ct).WaitAsync(Limit, CancellationToken.None);

    /// <summary>Puts back what a folder's delete took, by the find's own Restore.</summary>
    public async Task<FilesResult> PutBackAsync(FilesFind find)
    {
        return await PutBackAsync(await PlanPutBackAsync(find));
    }

    public async Task<CopyToPs2Plan> PlanPutBackAsync(FilesFind find)
    {
        var plan = await Runner.PlanRestoreAsync(find.Restore!, Context, new Hears(Told), CancellationToken.None).WaitAsync(Limit);
        Assert.True(plan.Refusal is null, plan.Refusal?.News.Detail);
        return plan;
    }

    public Task<FilesResult> PutBackAsync(CopyToPs2Plan plan) =>
        Runner.RestoreAsync(plan, plan.Question is null ? null : FileAnswer.Yes, new Hears(Told), CancellationToken.None).WaitAsync(Limit);

    /// <summary>Sends a file, in place of one there or new, as Add from this PC does.</summary>
    public async Task<FilesResult> SendAsync(string path, byte[] bytes)
    {
        var (root, inner, name) = Parts(path);
        var file = Path.Combine(_pc, name);
        await File.WriteAllBytesAsync(file, bytes);
        var items = new PcItems([new PcItem(-1, file, name, false, bytes.Length, null)], []);
        var plan = await Runner.PlanCopyToPs2Async(await Rig.ReadAsync(PlaceOf(root), inner), items, Context, new Hears(Told), CancellationToken.None).WaitAsync(Limit);
        Assert.True(plan.Refusal is null, plan.Refusal?.News.Detail);
        return await Runner.SendAsync(plan, plan.Question is null ? null : FileAnswer.Yes, new Hears(Told), CancellationToken.None).WaitAsync(Limit);
    }

    public async Task<FilesResult> DeleteAsync(string path)
    {
        var (root, inner, name) = Parts(path);
        var plan = await Runner.PlanDeleteAsync(await Rig.ReadAsync(PlaceOf(root), inner), [name], Context, new Hears(Told), CancellationToken.None).WaitAsync(Limit);
        if (plan.Off is { } off && MayBeOff)
        {
            return new FilesResult(new CardNews(CardNewsKind.Error, "Off", off));
        }

        Assert.True(plan.Off is null && plan.Refusal is null, plan.Off ?? plan.Refusal?.News.Detail);
        return await Runner.DeleteAsync(plan, FileAnswer.Yes, new Hears(Told), CancellationToken.None).WaitAsync(Limit);
    }

    public async Task<FilesResult> RenameAsync(string path, string to)
    {
        var (root, inner, name) = Parts(path);
        var plan = RenameFiles.Ask(await Rig.ReadAsync(PlaceOf(root), inner), name, Context, Rig.Time);
        Assert.True(plan.Off is null && plan.Refusal is null, plan.Off);
        return await Runner.RenameAsync(plan, new FileAnswer(0, 0, to), new Hears(Told), CancellationToken.None).WaitAsync(Limit);
    }

    /// <summary>The PS2 stays on from here: a cut asked for that didn't come yet doesn't.</summary>
    public void NoCut() => Bay.CutAfterSteps(int.MaxValue);

    /// <summary>Whether two names of the stick share their clusters.</summary>
    public bool IsTwin(string one, string other) =>
        one != other && Bay.PathFiles.TryGetValue(one, out var a) && Bay.PathFiles.TryGetValue(other, out var b) && ReferenceEquals(a, b);

    public string[] KeptHere() => KeptOn(Rig.Pc);

    public string[] KeptOn(int pc) => Directory.Exists(Rig.KeptOn(pc)) ? Directory.GetFiles(Rig.KeptOn(pc), "*", SearchOption.AllDirectories) : [];

    public bool IsKeptHere(byte[] bytes) =>
        KeptHere().Any(file => !file.EndsWith(BackupFiles.Partial, StringComparison.Ordinal) && File.ReadAllBytes(file).AsSpan().SequenceEqual(bytes));

    /// <summary>The changes Loadout asked the PS2 for since the last run began.</summary>
    public int Changes() => Bay.PathRequests.Count(request => request.Command is BayWire.CommandPathWrite or BayWire.CommandPathCommit
        or BayWire.CommandPathDelete or BayWire.CommandPathRename or BayWire.CommandPathMkdir);

    public string[] Reads() => [.. Bay.PathRequests.Where(request => request.Command == BayWire.CommandPathRead).Select(request => request.Path).Distinct()];

    public static (CardNewsKind Kind, string Headline, string Detail) Said(CardNews news) => (news.Kind, news.Headline, news.Detail);

    private static (string Root, string Inner, string Name) Parts(string path)
    {
        var root = path[..(path.IndexOf('/', StringComparison.Ordinal) + 1)];
        var inner = path[root.Length..];
        var slash = inner.LastIndexOf('/');
        return (root, slash < 0 ? string.Empty : inner[..slash], inner[(slash + 1)..]);
    }

    private IEnumerable<string> Under(string folder) => TheCard.Names(folder).Select(name => folder.Length == 0 ? name : folder + "/" + name)
        .SelectMany(path => TheCard.File(path) is null ? Under(path) : [path]);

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
