using System.Text;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Files;
using Loadout.Persistence;
using DeletePlan = Loadout.Files.DeletePlan;

namespace Loadout.Apps;

/// <summary>Remove… on the Apps page (<see cref="AppRemoval"/>): an app's folder goes as the Files tab deletes one, so no save in it goes without a copy on this PC.</summary>
public sealed class AppRemovalTests : IDisposable
{
    private const string Apps = "hdd0:+OPL/APPS/";

    private const string Snes = Apps + "SNES";

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    private readonly CopyRig _rig = new();
    private readonly string _data = Directory.CreateTempSubdirectory("loadout-app-removal-").FullName;

    public AppRemovalTests() => _rig.Bay.PlaceSpaces["hdd0:+OPL"] = new(64L << 30, 4L << 30, 8192, true, 0);

    public void Dispose()
    {
        _rig.Dispose();
        TempDirectory.Delete(_data);
    }

    private FilesRunner Runner => new(_rig.Turn, _rig.ConnectAsync, _rig.Copies, _rig.Records, _rig.Time, FilesLimits.Default, _ => { }, _ => true, _rig.Log, _rig.Clock)
    {
        FreeBytes = _ => _rig.Free,
        Use = BayUse.Apps,
        PutsBack = false,
    };

    private void App(string folder, string title, string boot = "BOOT.ELF")
    {
        _rig.Put(Apps + folder + "/" + boot, 3000, folder.Length);
        AppFixtures.Elf(3000, folder.Length).CopyTo(_rig.Bay.PathFiles[Apps + folder + "/" + boot], 0);
        _rig.Bay.PathFiles[Apps + folder + "/title.cfg"] = Encoding.ASCII.GetBytes("title=" + title + "\nboot=" + boot + "\n");
    }

    private LoaderFileStore Hashes => new(Path.Combine(_data, "loadout.sqlite"));

    private async Task<IReadOnlyList<PsApp>> ReadAsync()
    {
        using var bay = await _rig.ConnectAsync();
        return await PsApps.ReadAsync(bay, await bay.GetConsoleInfoAsync(), Hashes, CancellationToken.None);
    }

    private async Task<PsApp> TheAppAsync(string folder) => (await ReadAsync()).Single(app => app.Folder == folder);

    private Task<DeletePlan?> PlanAsync(PsApp app, DeleteAgain? before = null, CancellationToken ct = default) =>
        AppRemoval.PlanAsync(Runner, app, "127.0.0.1", Hashes, null, null, before, new Progress<CardNews>(), ct).WaitAsync(Limit, CancellationToken.None);

    private Task<FilesResult> RemoveAsync(DeletePlan plan, DeleteWay way = DeleteWay.CopyFirst) =>
        Runner.DeleteAsync(plan, new FileAnswer(0, plan.Answers.ToList().IndexOf(way), string.Empty), new Progress<CardNews>(), CancellationToken.None).WaitAsync(Limit, CancellationToken.None);

    private Dictionary<string, byte[]> Copied() => !Directory.Exists(_rig.Kept) ? []
        : Directory.GetFiles(_rig.Kept, "*", SearchOption.AllDirectories).ToDictionary(file => file[(file.IndexOf(@"\SNES", StringComparison.Ordinal) + 1)..].Replace('\\', '/'), File.ReadAllBytes);

    private Dictionary<string, byte[]> OnPs2(string folder) =>
        _rig.Bay.PathFiles.Where(file => file.Key.StartsWith(Apps + folder + "/", StringComparison.Ordinal)).ToDictionary(file => file.Key[Apps.Length..], file => file.Value);

    [Fact]
    public async Task ItAllGoesOnceItIsOnThisPcAndTheQuestionNamesTheSaves()
    {
        App("SNES", "SNESticle");
        App("SMS", "SMS");
        _rig.Put(Snes + "/BOOT.ELF.bak", 2000, 9);
        _rig.Put(Snes + "/saves/Zelda.srm", 8192, 5);
        _rig.Put(Snes + "/saves/Metroid.sav", 8192, 6);
        var app = await TheAppAsync("SNES");
        var there = OnPs2("SNES");

        var plan = await PlanAsync(app);

        var question = AppsPage.Remove(app, [app], plan!);
        Assert.Equal("Remove SNESticle from the PS2?", question.Title);
        Assert.Equal(
            "Loadout copies it to this PC first, then deletes it from APPS in +OPL. SNES/saves/Metroid.sav and SNES/saves/Zelda.srm may hold saves. Its previous version goes too.", question.Body);
        Assert.Equal((CardQuestionKind.Question, true, "_Remove", "Cancel", false), (question.Kind, question.CancelIsDefault, question.Confirm, question.Cancel, question.Destructive));
        Assert.Equal(["SNES · a folder, 5 files, 21 KB"], question.Items);
        Assert.StartsWith("The copies go to ", question.Note, StringComparison.Ordinal);
        Assert.Equal(there, OnPs2("SNES"));

        _rig.Bay.PathRequests.Clear();
        var result = await RemoveAsync(plan!);

        Assert.Empty(OnPs2("SNES"));
        Assert.DoesNotContain(Snes, _rig.Bay.PathFolders);
        Assert.Equal(2, OnPs2("SMS").Count);
        Assert.Equal(there.OrderBy(file => file.Key, StringComparer.Ordinal), Copied().OrderBy(file => file.Key, StringComparer.Ordinal));

        // The one delete, after the last read.
        var asked = _rig.Bay.PathRequests.Select(request => request.Command).ToList();
        Assert.Single(asked, BayWire.CommandPathDelete);
        Assert.True(asked.IndexOf(BayWire.CommandPathDelete) > asked.LastIndexOf(BayWire.CommandPathRead));

        var news = AppsPage.Removed(app, [app], DeleteWay.CopyFirst, result);
        Assert.Equal((CardNewsKind.Ok, "SNESticle is no longer on the PS2"), (news.Kind, news.Headline));
        Assert.Matches(@"^Its copy is on this PC, in .*PS2 Files.*\.$", news.Detail);
        Assert.True(Directory.Exists(result.ShowOnPc));
        Assert.DoesNotContain(await ReadAsync(), each => each.Folder == "SNES");
    }

    // As on the Files tab, a folder of less than 1 GB is copied whatever is in it: an emulator may keep saves under a name Loadout doesn't know.
    [Fact]
    public async Task AnAppWithoutAKnownSaveIsCopiedToo()
    {
        App("wLaunchELF", "wLaunchELF");
        var app = await TheAppAsync("wLaunchELF");
        Assert.NotNull(app.Known);

        var plan = await PlanAsync(app);

        Assert.Equal([DeleteWay.CopyFirst], plan!.Answers);
        Assert.Equal(
            "Loadout copies it to this PC first, then deletes it from APPS in +OPL. You can install it again from MORE APPS.", AppsPage.Remove(app, [app], plan).Body);
        var result = await RemoveAsync(plan);
        Assert.Empty(OnPs2("wLaunchELF"));
        Assert.Equal(2, Directory.GetFiles(_rig.Kept, "*", SearchOption.AllDirectories).Length);
        Assert.EndsWith(". You can install it again from MORE APPS.", AppsPage.Removed(app, [app], DeleteWay.CopyFirst, result).Detail, StringComparison.Ordinal);
    }

    // What is left of an app Loadout Bay kept the previous version of.
    [Fact]
    public async Task WhatIsLeftOfAnAppIsCopiedToo()
    {
        var bytes = _rig.Put(Apps + "SMS/SMS.ELF.bak", 2000, 9);
        AppFixtures.Elf(2000, 9).CopyTo(bytes, 0);
        var app = await TheAppAsync("SMS");
        Assert.True(app.IsRemoved);

        var plan = await PlanAsync(app);

        var question = AppsPage.Remove(app, [app], plan!);
        Assert.Equal(("Remove what's left of SMS?", "Loadout copies it to this PC first, then deletes it from APPS in +OPL."), (question.Title, question.Body));
        Assert.Equal(CardNewsKind.Ok, (await RemoveAsync(plan!)).News.Kind);
        Assert.Equal(bytes, File.ReadAllBytes(Assert.Single(Directory.GetFiles(_rig.Kept, "SMS.ELF.bak", SearchOption.AllDirectories))));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FromOneGigabyteOnItAsksWhetherToCopyUnlessASaveIsInIt(bool save)
    {
        App("SNES", "SNESticle");
        _rig.PutSize(Snes + "/roms.zip", 1200L << 20);
        if (save)
        {
            _rig.Put(Snes + "/Zelda.srm", 8192, 5);
        }

        var app = await TheAppAsync("SNES");

        var plan = await PlanAsync(app);

        var question = AppsPage.Remove(app, [app], plan!);
        Assert.Equal("Remove SNESticle from the PS2?", question.Title);
        if (save)
        {
            // Said once.
            Assert.Equal([DeleteWay.CopyFirst], plan!.Answers);
            Assert.Contains("Zelda.srm may hold saves, so nothing here is deleted without a copy.", question.Body, StringComparison.Ordinal);
            Assert.DoesNotContain("may hold saves. ", question.Body + " ", StringComparison.Ordinal);
            return;
        }

        Assert.Equal([DeleteWay.CopyFirst, DeleteWay.WithoutCopy], plan!.Answers);
        var (first, without) = (question.Show!(new FileAnswer(0, 0, "")), question.Show(new FileAnswer(0, 1, "")));
        Assert.Equal(("_Remove", false, "_Remove for good", true), (first.Confirm, first.Destructive, without.Confirm, without.Destructive));
        Assert.Equal(first.Body, question.Body);

        var result = await RemoveAsync(plan, DeleteWay.WithoutCopy);

        Assert.Empty(OnPs2("SNES"));
        Assert.Empty(Copied());
        var news = AppsPage.Removed(app, [app], DeleteWay.WithoutCopy, result);
        Assert.Equal((CardNewsKind.Ok, "SNESticle is no longer on the PS2", "It was deleted for good."), (news.Kind, news.Headline, news.Detail));
    }

    // A save's file the PS2 can't read never goes, and nothing with it.
    [Fact]
    public async Task ASaveThatCantBeReadKeepsTheApp()
    {
        App("SNES", "SNESticle");
        _rig.Put(Snes + "/Zelda.srm", 8192, 5);
        var app = await TheAppAsync("SNES");
        var there = OnPs2("SNES");
        _rig.Bay.PathReadStatus = path => path.EndsWith("Zelda.srm", StringComparison.Ordinal) ? BayWire.StatusIo : 0;

        var result = await RemoveAsync((await PlanAsync(app))!);

        Assert.Equal(there, OnPs2("SNES"));
        Assert.Null(result.AgainDelete);
        Assert.True(result.CouldntCopy);
        var news = AppsPage.Removed(app, [app], DeleteWay.CopyFirst, result);
        Assert.Equal((CardNewsKind.Error, "Loadout couldn't copy SNES/Zelda.srm to this PC"), (news.Kind, news.Headline));
        Assert.EndsWith("Nothing was deleted.", news.Detail, StringComparison.Ordinal);
        Assert.Empty(Copied());
    }

    // Any other file that can't be read may go without a copy, once a question has named it.
    [Fact]
    public async Task AFileThatCantBeReadIsNamedBeforeItGoesForGood()
    {
        App("SNES", "SNESticle");
        _rig.Put(Snes + "/readme.txt", 100, 5);
        var app = await TheAppAsync("SNES");
        _rig.Bay.PathReadStatus = path => path.EndsWith("readme.txt", StringComparison.Ordinal) ? BayWire.StatusIo : 0;

        var first = await RemoveAsync((await PlanAsync(app))!);

        Assert.Equal(3, OnPs2("SNES").Count);
        Assert.True(first.CouldntCopy);
        var stays = AppsPage.NotRemoved("SNESticle", first.News);
        Assert.Equal((CardNewsKind.Error, "SNESticle wasn't removed"), (stays.Kind, stays.Headline));
        Assert.StartsWith("The PS2 can't read SNES/readme.txt to its end", stays.Detail, StringComparison.Ordinal);

        var plan = (await PlanAsync(app, first.AgainDelete))!;
        var question = AppsPage.Remove(app, [app], plan);
        Assert.Equal("SNES/readme.txt can't be read: gone for good", question.Items[0]);
        var result = await RemoveAsync(plan);

        Assert.Empty(OnPs2("SNES"));
        Assert.Equal(2, Copied().Count);
        Assert.Contains("couldn't be read and is gone for good.", AppsPage.Removed(app, [app], DeleteWay.CopyFirst, result).Detail, StringComparison.Ordinal);
    }

    // A name Loadout Bay can't list can't be copied, so the app stays, for the Files tab's reason.
    [Fact]
    public async Task ANameThatCantBeListedKeepsTheApp()
    {
        App("SNES", "SNESticle");
        var app = await TheAppAsync("SNES");
        _rig.Bay.PathFiles[Snes + "/Zelda "] = new byte[10];

        var plan = (await PlanAsync(app))!;

        Assert.Null(plan.Question);
        var news = AppsPage.NotRemoved("SNESticle", plan);
        Assert.Equal("SNESticle wasn't removed", news.Headline);
        Assert.Equal(
            "This folder can't be deleted here: Loadout can't copy 1 item in it to this PC first, as its name or path is one it can't use.", news.Detail);
    }

    [Fact]
    public async Task WhatStayedOnThePageStaysOnThePs2()
    {
        App("SNES", "SNESticle");
        var app = await TheAppAsync("SNES");
        await Assert.ThrowsAsync<ArgumentException>(() => PlanAsync(app with { Folder = "Loadout-Bay", IsLoadoutBay = true }));

        // Loadout Bay asks a yes of its own for a file a launcher may start, which this page doesn't give.
        _rig.Bay.Guard = (path, confirmed) => !confirmed && path.StartsWith(Snes, StringComparison.Ordinal) ? (BayWire.StatusCancelled, "It might start the PS2.") : (0, string.Empty);
        var kept = await Assert.ThrowsAsync<BayGuardException>(() => PlanAsync(app));
        Assert.Equal((BayPathClass.Confirm, "It might start the PS2."), (kept.Class, kept.Reason));
        _rig.Bay.Guard = (_, _) => (0, string.Empty);

        // A launcher's menu starts it since the page read it.
        var info = _rig.Bay.ConsoleInfo;
        _rig.Bay.ConsoleInfo += "launcher=fmcb|hdd0:__sysconf/FMCB/FREEHDB.CNF\nlaunch=" + Snes + "/BOOT.ELF\n";
        await Assert.ThrowsAsync<AppRefusedException>(() => PlanAsync(app));
        _rig.Bay.ConsoleInfo = info;

        // Gone since, there is nothing to ask about.
        foreach (var file in OnPs2("SNES").Keys)
        {
            _rig.Bay.PathFiles.Remove(Apps + file);
        }

        _rig.Bay.PathFolders.Remove(Snes);
        Assert.Null(await PlanAsync(app));
        Assert.DoesNotContain(BayWire.CommandPathDelete, _rig.Bay.Commands);
    }

    [Fact]
    public void NewsOfWhatIsHalfGoneKeepsItsOwnWords()
    {
        var half = new CardNews(CardNewsKind.Error, "Deleting stopped: the connection to Loadout Bay was lost", "2 of the 5 files in SNES are gone.");
        Assert.Same(half, AppsPage.NotRemoved("SNESticle", half));
        Assert.Equal("SNESticle wasn't removed", AppsPage.NotRemoved("SNESticle", FilesTexts.CopiesDriveBusy("it is being ejected")).Headline);
        var lost = new CardNews(CardNewsKind.Error, "Nothing was deleted: the connection to Loadout Bay was lost", "Loadout was still copying to this PC.");
        Assert.Equal(lost with { Headline = "SNESticle wasn't removed: the connection to Loadout Bay was lost" }, AppsPage.NotRemoved("SNESticle", lost));
    }
}
