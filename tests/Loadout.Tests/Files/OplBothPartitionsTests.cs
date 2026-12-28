using System.Text;
using Loadout.Apps;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Persistence;
using Loadout.Setup;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>
/// The Files tab in both of OPL's partitions, after a change of them that Loadout Bay finished or that was cut short: no save goes without a
/// copy in the one OPL left or in the one it moved to, and what has to wait for a cut change says so.
/// </summary>
public sealed class OplBothPartitionsTests : IDisposable
{
    private const string Id = "0123456789abcdef";
    private const string Held = "The last change of OPL's partition was cut short. Connect again: Loadout clears that up first.";

    private const string Unfinished = "+OPL2 is the unfinished copy of a change that was cut short. Connect again: Loadout removes it.";
    private const int EightMb = 8 << 20;

    private static readonly DateOnly Day = new(2026, 12, 24);

    // A run that waits for ever fails instead.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    private readonly CopyRig _rig = new(OplDisk.Bay());
    private readonly List<CardNews> _told = [];
    private SetupSnapshot? _setup;

    public OplBothPartitionsTests()
    {
        foreach (var partition in new[] { "+OPL", "+OPL2" })
        {
            _rig.Bay.PlaceSpaces["hdd0:" + partition] = new(64L << 30, 4L << 30, 8192, true, 0);
        }
    }

    public void Dispose() => _rig.Dispose();

    // ---- The scene ----

    private FilesContext Context => new(_setup!, null, null);

    // OPL moved to +OPL2 and left +OPL.
    private async Task MovedAsync()
    {
        using (var bay = await _rig.ConnectAsync())
        {
            await bay.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier);
        }

        while (_rig.Bay.StepOplJob())
        {
        }

        await LookAsync();
        Assert.Equal(("+OPL2", OplMoveNow.Ended, "+OPL"), (_setup!.Info.OplPartition, _setup.Info.OplMove!.Now, Assert.Single(_setup.Info.OplLeft).Name));
    }

    // The same change, cut in its copy: OPL is where it was, and +OPL2 is unfinished.
    private async Task CutAsync()
    {
        using (var bay = await _rig.ConnectAsync())
        {
            await bay.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier);
        }

        _rig.Bay.CutOplJobAfter(20);
        _rig.Bay.StepOplJob(100_000);
        Assert.True(_rig.Bay.WasCut);
        await LookAsync();
        Assert.Equal(("+OPL", OplMoveNow.Stopped, "+OPL2"), (_setup!.Info.OplPartition, _setup.Info.OplMove!.Now, _setup.Info.OplMove.To));
    }

    private async Task LookAsync()
    {
        using var bay = await _rig.ConnectAsync();
        _setup = Snapshot(_rig.Bay.ConsoleInfo) with { Info = await bay.GetConsoleInfoAsync() };
    }

    private Task<RemovalPlan> RemovalAsync(string partition) =>
        _rig.Runner.PlanRemovePartitionAsync(new Place(PlaceKind.Partition, partition), Context, new Hears(_told), CancellationToken.None, null).WaitAsync(Limit);

    private async Task<DeletePlan> DeletionAsync(string partition, string inner, string name) => await _rig.Runner.PlanDeleteAsync(
        await _rig.ReadAsync(new Place(PlaceKind.Partition, partition), inner), [name], Context, new Hears(_told), CancellationToken.None, null).WaitAsync(Limit);

    private static (CardNewsKind Kind, string Headline, string Detail) Said(FilesResult result) => (result.News.Kind, result.News.Headline, result.News.Detail);

    private static byte[] Copied(FilesResult result, string inner) => File.ReadAllBytes(Path.Combine(result.ShowOnPc!, inner.Replace('/', '\\')));

    // What may hold saves, outside OPL's own VMC folder too: a card by its length, and an older version, by its own.
    private Dictionary<string, byte[]> Saves(string partition) => new[] { ("VMC/SLES_544.39_0.bin", 70_000), ("Cards/Old.bin", EightMb), ("Cards/Old2.bin.bak", EightMb), ("Cards/ff.psu", 900) }
        .ToDictionary(save => save.Item1, save => _rig.Put("hdd0:" + partition + "/" + save.Item1, save.Item2, save.Item1.Length));

    // ---- No save without a copy ----

    // Remove partition… of the one OPL left goes a way of its own (OldOplRemovalTests), and never this one, which knows nothing of the start-up menus.
    [Fact]
    public async Task TheOldPartitionGoesOnlyItsOwnWay()
    {
        await MovedAsync();

        await Assert.ThrowsAsync<ArgumentException>(() => RemovalAsync("+OPL"));

        Assert.Empty(_rig.Bay.PartitionsRemoved);
    }

    // The one OPL uses now is Loadout Bay's to keep, as +OPL was before.
    [Fact]
    public async Task ThePartitionOplMovedToStays()
    {
        await MovedAsync();

        var plan = await RemovalAsync("+OPL2");

        Assert.NotNull(plan.Off);
        Assert.Null(plan.Question);
        Assert.Empty(_rig.Bay.PartitionsRemoved);
    }

    // Delete… in either: a folder with such a file beside a film long enough to ask goes with a copy, or not at all.
    [Theory]
    [InlineData("+OPL", "Old.bin", EightMb)]
    [InlineData("+OPL2", "Old.bin", EightMb)]
    [InlineData("+OPL", "Old2.bin.bak", EightMb)]
    [InlineData("+OPL2", "Old2.bin.bak", EightMb)]
    [InlineData("+OPL", "VMC/notes.txt", 10)]
    [InlineData("+OPL2", "VMC/notes.txt", 10)]
    public async Task ADeleteInEitherTakesNoSaveWithoutACopy(string partition, string save, int size)
    {
        await MovedAsync();
        _rig.PutSize("hdd0:" + partition + "/Cards/film.mkv", 3L << 30);
        Assert.Equal(2, (await DeletionAsync(partition, string.Empty, "Cards")).Answers.Count);

        _rig.PutSize("hdd0:" + partition + "/Cards/" + save, size);
        var plan = await DeletionAsync(partition, string.Empty, "Cards");

        Assert.Equal([DeleteWay.CopyFirst], plan.Answers);
        Assert.Contains(" Cards/" + save + " may hold saves, so nothing here is deleted without a copy.", plan.Question!.Body, StringComparison.Ordinal);
    }

    // Remove… on the Apps page takes the app OPL lists, by its path and not by its folder's name: from the page's list of before the move it takes
    // nothing, and from the one after it the app in +OPL2, with a copy. The one in the partition OPL left stays, as the way back.
    [Fact]
    public async Task AnAppInThePartitionOplLeftStays()
    {
        App("+OPL");
        var before = await TheAppAsync();
        Assert.Equal("hdd0:+OPL/APPS/SNES", before.Path);
        await MovedAsync();
        var (left, now) = (OplDisk.Of(_rig.Bay, "+OPL"), OplDisk.Of(_rig.Bay, "+OPL2"));

        Assert.Null(await RemovalOfAsync(before));

        Assert.Equal(left, OplDisk.Of(_rig.Bay, "+OPL"));
        Assert.Equal(now, OplDisk.Of(_rig.Bay, "+OPL2"));
        var after = await TheAppAsync();
        Assert.Equal("hdd0:+OPL2/APPS/SNES", after.Path);
        var plan = await RemovalOfAsync(after);
        Assert.Contains("then deletes it from APPS in +OPL2.", AppsPage.Remove(after, [after], plan!).Body, StringComparison.Ordinal);
        var result = await _rig.Runner.DeleteAsync(plan!, new FileAnswer(0, 0, string.Empty), new Hears(_told), CancellationToken.None).WaitAsync(Limit);
        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        Assert.Equal(left, OplDisk.Of(_rig.Bay, "+OPL"));
        Assert.Equal(now.Where(each => !each.StartsWith("APPS/SNES/", StringComparison.Ordinal)), OplDisk.Of(_rig.Bay, "+OPL2"));
        Assert.Equal(_rig.Bay.PathFiles["hdd0:+OPL/APPS/SNES/saves/Zelda.srm"], Copied(result, "saves/Zelda.srm"));
    }

    // Without its setting Loadout Bay lists +OPL's apps, which after a move is the partition OPL left: no app goes, and the reason is the one a
    // change of OPL's partition gives.
    [Theory]
    [InlineData(false, "OPL's setting is lost. First choose the partition that has OPL's files.")]
    [InlineData(true, "Loadout can't tell where OPL keeps its files. Switch the PS2 off and on, start Loadout Bay, then connect.")]
    public async Task NoAppGoesWhereOplsPartitionIsntKnown(bool unread, string why)
    {
        App("+OPL");
        await MovedAsync();
        if (unread)
        {
            _rig.Bay.OplSettingUnreadable = true;
        }
        else
        {
            _rig.Bay.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("nothing here\r\n");
        }

        await LookAsync();
        var app = await TheAppAsync();
        Assert.Equal("hdd0:+OPL/APPS/SNES", app.Path);
        var (left, now) = (OplDisk.Of(_rig.Bay, "+OPL"), OplDisk.Of(_rig.Bay, "+OPL2"));

        var plan = await RemovalOfAsync(app);

        Assert.Null(plan!.Question);
        var news = AppsPage.NotRemoved("SNESticle", plan);
        Assert.Equal((CardNewsKind.Error, "SNESticle wasn't removed", why), (news.Kind, news.Headline, news.Detail));
        Assert.Equal(why, OplMovePlans.Off(null, _setup!, installing: false, busy: false, unsaved: false));
        Assert.Equal(left, OplDisk.Of(_rig.Bay, "+OPL"));
        Assert.Equal(now, OplDisk.Of(_rig.Bay, "+OPL2"));
    }

    // While the PS2 changes OPL's partition nothing is asked, and the news says for what it waits.
    [Fact]
    public async Task NoAppGoesWhileOplsPartitionChanges()
    {
        App("+OPL");
        var app = await TheAppAsync();
        using (var bay = await _rig.ConnectAsync())
        {
            await bay.MoveOplAsync("+OPL2", 1024, "+OPL", Day, Id, OplDisk.NoEarlier);
        }

        var waits = await Assert.ThrowsAnyAsync<LoadoutBayException>(() => RemovalOfAsync(app));

        Assert.Equal("Loadout Bay is changing OPL's partition. Try again when it's done.", waits.Message);
        Assert.Contains("hdd0:+OPL/APPS/SNES/saves/Zelda.srm", _rig.Bay.PathFiles.Keys);
    }

    private void App(string partition)
    {
        var folder = "hdd0:" + partition + "/APPS/SNES/";
        _rig.Put(folder + "saves/Zelda.srm", 8192, 5);
        _rig.Bay.PathFiles[folder + "BOOT.ELF"] = AppFixtures.Elf(3000, 4);
        _rig.Bay.PathFiles[folder + "title.cfg"] = Encoding.ASCII.GetBytes("title=SNESticle\nboot=BOOT.ELF\n");
    }

    private LoaderFileStore Hashes => new(Path.Combine(_rig.Beside("hashes"), "loadout.sqlite"));

    // As the page lists it.
    private async Task<PsApp> TheAppAsync()
    {
        using var bay = await _rig.ConnectAsync();
        return (await PsApps.ReadAsync(bay, await bay.GetConsoleInfoAsync(), Hashes, CancellationToken.None)).Single(app => app.Folder == "SNES");
    }

    private Task<DeletePlan?> RemovalOfAsync(PsApp app) =>
        AppRemoval.PlanAsync(_rig.Runner, app, "127.0.0.1", Hashes, null, null, null, new Hears(_told), CancellationToken.None).WaitAsync(Limit);

    // ---- What a cut change holds ----

    // Nothing is copied into the unfinished partition, and the news says why: no game installs.
    [Fact]
    public async Task AFileForTheUnfinishedPartitionHasToWait()
    {
        await CutAsync();
        var pc = Path.Combine(_rig.Beside("pc"), "a.cfg");
        File.WriteAllBytes(pc, [1, 2, 3]);
        var plan = await _rig.Runner.PlanCopyToPs2Async(
            await _rig.ReadAsync(new Place(PlaceKind.Partition, "+OPL2")), new PcItems([new PcItem(-1, pc, "a.cfg", false, 3, File.GetLastWriteTimeUtc(pc))], []), Context,
            new Hears(_told), CancellationToken.None).WaitAsync(Limit);
        Assert.Null(plan.Refusal);

        var result = await _rig.Runner.SendAsync(plan, plan.Question is null ? null : FileAnswer.Yes, new Hears(_told), CancellationToken.None).WaitAsync(Limit);

        Assert.Equal((CardNewsKind.Warn, "This has to wait"), (result.News.Kind, result.News.Headline));
        Assert.StartsWith(Unfinished, result.News.Detail, StringComparison.Ordinal);
        Assert.False(_rig.Bay.PathFiles.ContainsKey("hdd0:+OPL2/a.cfg"));
        Assert.Empty(_rig.Store.Changes(_setup!.Info.ConsoleKey!));
    }

    // Nor is a folder made there.
    [Fact]
    public async Task AFolderForTheUnfinishedPartitionHasToWait()
    {
        await CutAsync();
        var plan = RenameFiles.NewFolder(await _rig.ReadAsync(new Place(PlaceKind.Partition, "+OPL2")), Context);
        Assert.Equal((null, null), (plan.Off, plan.Refusal));

        var result = await _rig.Runner.MakeFolderAsync(plan, new FileAnswer(0, 0, "New"), new Hears(_told), CancellationToken.None).WaitAsync(Limit);

        Assert.Equal((CardNewsKind.Warn, "This has to wait"), (result.News.Kind, result.News.Headline));
        Assert.StartsWith(Unfinished, result.News.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("hdd0:+OPL2/New", _rig.Bay.PathFolders);
    }

    // Neither partition of a cut change goes: OPL's is Loadout Bay's to keep, and the unfinished one waits for the change to be ended, with
    // all that is in it. Remove partition… says so at once: nothing is asked, and nothing copied to this PC first.
    [Fact]
    public async Task NeitherPartitionOfACutChangeGoes()
    {
        await CutAsync();
        Saves("+OPL2");
        var there = OplDisk.Of(_rig.Bay, "+OPL2");

        Assert.NotNull((await RemovalAsync("+OPL")).Off);
        Assert.Equal((Held, null), ((await RemovalAsync("+OPL2")).Off, (await RemovalAsync("+OPL2")).Question));

        Assert.Contains(_rig.Bay.Partitions!, each => each.Name == "+OPL2");
        Assert.Equal(there, OplDisk.Of(_rig.Bay, "+OPL2"));
        Assert.DoesNotContain(BayWire.CommandPartRemove, _rig.Bay.Commands);
    }

    // With OPL's setting lost or unreadable neither goes: OPL starts from +OPL again, and what it saved
    // since the move is in +OPL2. Nor does any other partition, as Loadout Bay doesn't know then which ones the PS2 needs.
    [Theory]
    [InlineData(false, "OPL's setting is lost. First choose the partition that has OPL's files.")]
    [InlineData(true, "Loadout can't tell where OPL keeps its files. Switch the PS2 off and on, start Loadout Bay, then connect.")]
    public async Task WhileOplsPartitionIsntKnownNeitherGoes(bool unread, string why)
    {
        await MovedAsync();
        Saves("+OPL");
        var there = OplDisk.Of(_rig.Bay, "+OPL");
        if (unread)
        {
            _rig.Bay.OplSettingUnreadable = true;
        }
        else
        {
            _rig.Bay.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("nothing here\r\n");
        }

        await LookAsync();

        foreach (var name in new[] { "+OPL", "+OPL2", "+MEDIA" })
        {
            Assert.Equal((why, null), ((await RemovalAsync(name)).Off, (await RemovalAsync(name)).Question));
        }

        Assert.Equal(["+OPL", "+OPL2"], _rig.Bay.Partitions!.Select(each => each.Name).Where(name => name.StartsWith("+OPL", StringComparison.Ordinal)).Order());
        Assert.Equal(there, OplDisk.Of(_rig.Bay, "+OPL"));
    }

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
