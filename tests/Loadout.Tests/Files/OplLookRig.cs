using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Persistence;
using Loadout.Setup;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>A PS2 whose OPL partition Loadout changes, and the look at it after each Connect (<see cref="OplMoveLook"/>), as the App's three pages share it.</summary>
internal sealed class OplLookRig : IDisposable
{
    // A look that waits for ever fails instead.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    private readonly OneThread _window = new();
    private readonly LoaderFileStore _hashes;

    private string _id = "0123456789ABCDEF";

    public OplLookRig(bool fromStick = false, string version = "0.12.0", UiStateStore? store = null)
    {
        Opl = new OplRunRig(fromStick, version);

        // The hold's note of the partition is the process's (OplHold.Note): another test's PS2 must not find this one's.
        IsAnotherPs2();
        var data = Opl.Rig.Beside("ui state");
        Store = store ?? new UiStateStore(TestDatabase.At(Path.Combine(data, "loadout.sqlite")));
        _hashes = new LoaderFileStore(TestDatabase.At(Path.Combine(data, "loadout.sqlite")));
        Look = Another();
    }

    public OplRunRig Opl { get; }

    public FakeLoadoutBay Bay => Opl.Bay;

    public UiStateStore Store { get; }

    public OplMoveLook Look { get; private set; }

    /// <summary>The connections the look made itself.</summary>
    public int Connections { get; private set; }

    /// <summary>The PS2 as the last Connect's look read it.</summary>
    public SetupSnapshot? Read { get; private set; }

    /// <summary>What it told the pages to read again, by PS2.</summary>
    public List<ListedPs2> Settled { get; } = [];

    /// <summary>What it said it was doing.</summary>
    public List<CardNews> Lines { get; } = [];

    /// <summary>Before each connection of the look's.</summary>
    public Action? Connecting { get; set; }

    public string Key => Opl.Setup!.Info.ConsoleKey!;

    public void Dispose()
    {
        Look.Dispose();
        _window.Dispose();
        Opl.Dispose();
    }

    /// <summary>From now on another PS2 answers, whose ID no other test has.</summary>
    public void IsAnotherPs2()
    {
        var next = Guid.NewGuid().ToString("N")[..16].ToUpperInvariant();
        Bay.ConsoleInfo = Bay.ConsoleInfo.Replace(_id, next, StringComparison.Ordinal);
        _id = next;
    }

    /// <summary>Loadout is closed and started again.</summary>
    public void Restart()
    {
        Look.Dispose();
        Look = Another();
    }

    /// <summary>A page's Connect: it reads which PS2 it is and lets go, then the look. What it found first; null for nothing.</summary>
    public async Task<OplFinding?> ConnectAsync()
    {
        BayConsoleInfo info;
        using (var bay = await Opl.Rig.ConnectAsync())
        {
            info = await bay.GetConsoleInfoAsync();
        }

        return await LookAsync(info);
    }

    public async Task<OplFinding?> LookAsync(BayConsoleInfo info)
    {
        await _window.Run(() => Look.LookAsync(Host, info)).WaitAsync(Limit);
        Assert.Null(Opl.Rig.Turn.Holder);
        Assert.Null(Look.Line);
        var found = Look.FindingOf(info.ConsoleKey);

        // Nothing names the PS2, a file of OPL's setting, or has a gap where a word was left out.
        Assert.DoesNotContain(
            Opl.Rig.Log.Recent.Concat(new[] { found?.News.Headline, found?.News.Detail, found?.Tip }.OfType<string>()),
            text => (info.ConsoleKey is { Length: > 0 } key && text.Contains(key, StringComparison.OrdinalIgnoreCase)) || text.Contains("  ", StringComparison.Ordinal)
                || (text == found?.News.Detail && text.Contains("conf_hdd", StringComparison.Ordinal)));
        return found;
    }

    public async Task<BayConsoleInfo> InfoAsync()
    {
        using var bay = await Opl.Rig.ConnectAsync();
        return await bay.GetConsoleInfoAsync();
    }

    /// <summary>A move begun by a PC that went away: the PS2 goes on until its end, or until it is cut after so many steps.</summary>
    public async Task MoveAloneAsync(string from = "+OPL", string to = "+OPL2", int megabytes = 1024, int? cutAfter = null, string? id = null, DateOnly? date = null, bool dated = true)
    {
        using (var bay = await Opl.Rig.ConnectAsync())
        {
            await bay.MoveOplAsync(to, megabytes, from, dated ? date ?? new DateOnly(2026, 12, 25) : null, id ?? BayUpgrade.NewTag(), OplDisk.NoEarlier);
        }

        End(cutAfter);
    }

    public async Task SwitchAloneAsync(string from, string to, int? cutAfter = null)
    {
        using (var bay = await Opl.Rig.ConnectAsync())
        {
            await bay.SwitchOplAsync(to, from, new DateOnly(2026, 12, 26), BayUpgrade.NewTag(), OplDisk.NoEarlier);
        }

        End(cutAfter);
    }

    // Every command that changes something on the PS2, but for the settle (OPL_CANCEL).
    private static readonly uint[] Changing =
    [
        BayWire.CommandPathWrite, BayWire.CommandPathCommit, BayWire.CommandPathMkdir, BayWire.CommandPathDelete, BayWire.CommandPathRename,
        BayWire.CommandFileWrite, BayWire.CommandFileCommit, BayWire.CommandFileDelete,
        BayWire.CommandPartMake, BayWire.CommandPartRemove, BayWire.CommandPartRepair, BayWire.CommandOplMove, BayWire.CommandOplSwitch,
    ];

    /// <summary>What was asked of the PS2 since that changes something on it, without the settles.</summary>
    public uint[] Changes() => [.. Bay.Commands.Where(command => Changing.Contains(command))];

    /// <summary>The settles asked for since, by their ids.</summary>
    public string[] Settles() => [.. Bay.OplCancels.Where(cancel => cancel.Settles).Select(cancel => cancel.Id)];

    public void Clear()
    {
        Opl.Clear();
        Bay.OplCancels.Clear();
        Connections = 0;
        Lines.Clear();
        Settled.Clear();
    }

    private void End(int? cutAfter)
    {
        if (cutAfter is { } cut)
        {
            Bay.CutOplJobAfter(cut);
        }

        Bay.StepOplJob(100_000);
        Clear();
    }

    private OplMoveLook Another()
    {
        var look = new OplMoveLook(
            Opl.Rig.Turn,
            (_, ct) =>
            {
                Connections++;
                Connecting?.Invoke();
                return Opl.Rig.ConnectAsync(ct);
            },
            async (bay, host, ct) => Read = await SetupReader.ReadAsync(bay, host, _hashes, ct),
            Store, Opl.Rig.Log, Opl.Rig.Clock);
        look.LineChanged += (_, _) =>
        {
            if (look.Line is { } line)
            {
                Lines.Add(line);
            }
        };
        look.Settled += (_, ps2) => Settled.Add(ps2);
        Opl.Look = look;
        return look;
    }
}
