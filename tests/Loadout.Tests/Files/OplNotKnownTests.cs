using System.Text;
using Loadout.Apps;
using Loadout.Artwork;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Fakes;
using Loadout.Images;
using Loadout.Persistence;
using Loadout.Setup;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>
/// Page by page: every job of Loadout's that writes into OPL's partition, while Loadout Bay can't tell which one that is. Where OPL moved, so that
/// another partition may be OPL's, each waits with the reason and changes nothing; on a PS2 that never moved OPL each does what it always did.
/// </summary>
public sealed class OplNotKnownTests : IDisposable
{
    private const string Lost = "OPL's setting is lost. First choose the partition that has OPL's files.";
    private const string Unread = "Loadout can't tell where OPL keeps its files. Switch the PS2 off and on, start Loadout Bay, then connect.";
    private const string NoPlace =
        "Loadout can't read __common, where OPL's setting would be, so it leaves the hard disk's partitions as they are. OPL works as before.";

    private const string Vmc = "hdd0:+OPL/VMC";
    private const string Card = "SLUS_210.05_0";

    private static readonly byte[] Four = [1, 2, 3, 4];

    // A run that waits for ever fails instead.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    private readonly CopyRig _rig = new(OplDisk.Bay());
    private readonly List<CardNews> _told = [];

    public void Dispose() => _rig.Dispose();

    private FakeLoadoutBay Bay => _rig.Bay;

    private SetupSnapshot Setup => Snapshot(Bay.ConsoleInfo);

    /// <summary>What is wrong with OPL's setting: it is lost, can't be read, or has no place, as <c>__common</c> was never formatted.</summary>
    public enum Setting
    {
        Lost,
        Unread,
        NoPlace,
    }

    /// <summary>Whether the disk has another partition of OPL's, what is wrong with its setting, and the reason each job then waits with; null for none.</summary>
    public static TheoryData<bool, Setting, string?> Ps2s => new()
    {
        { true, Setting.Lost, Lost }, { true, Setting.Unread, Unread }, { true, Setting.NoPlace, Unread },
        { false, Setting.Lost, null }, { false, Setting.Unread, null }, { false, Setting.NoPlace, null },
    };

    // The PS2, and what is in +OPL before the job.
    private IReadOnlyList<string> Scene(bool moved, Setting setting)
    {
        Bay.PlaceSpaces["hdd0:+OPL"] = new(64L << 30, 4L << 30, 8192, true, 0);
        if (moved)
        {
            Bay.Partitions!.Add(new("+OPL2", 1024));
            Bay.PathFolders.Add("hdd0:+OPL2");
        }

        (Bay.OplSettingUnreadable, Bay.CommonHasNoFiles) = (setting == Setting.Unread, setting == Setting.NoPlace);
        if (setting == Setting.Lost)
        {
            Bay.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("nothing here\r\n");
        }

        return OplDisk.Of(Bay, "+OPL");
    }

    // Loadout Bay's folder commands know no +OPL while its setting can't be read, as ever; nothing of that is this wait's.
    private static void AsEver(bool unread, Exception? failure) => Assert.Equal(unread, failure is LoadoutBayException { Status: BayWire.StatusIo, WaitsForOpl: false });

    private static async Task<LoadoutBayException> WaitsAsync(string why, Func<Task> job)
    {
        var waits = await Assert.ThrowsAnyAsync<LoadoutBayException>(job);
        Assert.Equal((why, true), (waits.Message, waits.WaitsForOpl));
        return waits;
    }

    private static (CardNewsKind Kind, string Headline, string Detail) Said(CardNews news) => (news.Kind, news.Headline, news.Detail);

    private ArtworkCache Artwork()
    {
        var cache = new ArtworkCache(_rig.Beside("artwork"));
        cache.Store(DiscId.TryParse("SLUS-20297", out var id) ? id : default, OplArtKind.Cover, TinyImages.Png((1, 2, 3), (4, 5, 6)));
        return cache;
    }

    // ---- Artwork, Install, Installed Games ----

    [Theory]
    [MemberData(nameof(Ps2s))]
    public async Task ArtworkPage(bool moved, Setting setting, string? why)
    {
        var unread = setting == Setting.Unread;
        Scene(moved, setting);
        var games = new[] { new ArtworkGame(DiscId.TryParse("SLUS-20297", out var id) ? id : default, "Game") };
        Task Send() => BayArtwork.SendAsync("127.0.0.1", games, Artwork(), replaceExisting: true, port: Bay.Port, ps2: Bay.Listed);

        if (why is not null)
        {
            // The question before pictures are replaced is asked for nothing then, so what it counts waits too.
            await WaitsAsync(why, () => BayArtwork.CountReplacedAsync("127.0.0.1", games, Artwork(), Bay.Port, Bay.Listed));
            await WaitsAsync(why, Send);
            Assert.Empty(Bay.Files);
            return;
        }

        AsEver(unread, await Record.ExceptionAsync(Send));
        Assert.Equal(!unread, Bay.Files.ContainsKey((BayFolder.Art, "SLUS_202.97_COV.png")));
    }

    // The game goes into a partition of its own; its memory card and artwork wait, and its result says why.
    [Theory]
    [MemberData(nameof(Ps2s))]
    public async Task Install(bool moved, Setting setting, string? why)
    {
        var unread = setting == Setting.Unread;
        Scene(moved, setting);
        var iso = Path.Combine(_rig.Beside("isos"), "game.iso");
        File.WriteAllBytes(iso, new byte[2 * 2048]);
        var item = new QueuePreviewItem
        {
            SourceFile = iso, DataFile = iso, DiscId = "SLUS-20297", DetectedTitle = "Game", Layer0Sectors = 2, HdlDiscType = HdlDiscTypes.Ps2Dvd, Status = QueueItemStatus.Ready,
        };
        if (!unread || why is not null)
        {
            var planned = await BayMemoryCards.PlanWithPs2Async("127.0.0.1", [item], Bay.Port);
            Assert.Equal((why, "SLUS_202.97_0"), (planned.Waits, Assert.Single(planned.Plans).Card));
        }

        var cards = new MemoryCardRequest(8, [new MemoryCardPlan("SLUS-20297", "SLUS_202.97_0", MemoryCardState.None, null)], ReplaceExisting: false);

        var run = await BayQueueInstaller.RunAsync("127.0.0.1", [item], port: Bay.Port, dataPort: Bay.DataPort, artwork: Artwork(), memoryCards: cards);

        var result = Assert.Single(run.Results);
        Assert.Equal(BayInstallOutcome.Installed, result.Outcome);
        if (why is not null)
        {
            Assert.Equal(InstallCardHas.None, result.CardLeftOut!.Has);
            Assert.Contains("Its memory card could not be made: " + why, result.Message, StringComparison.Ordinal);
            Assert.Contains("Its artwork could not be sent: " + why, result.Message, StringComparison.Ordinal);
            Assert.Equal(("Its artwork wasn't sent: " + why, true), (result.ArtworkWhy, result.ArtworkWaitsForOpl));
            Assert.Empty(Bay.Files);
            return;
        }

        Assert.Equal(!unread, result.CardLeftOut is null);
        Assert.Equal(unread ? [] : ["SLUS_202.97.cfg", "SLUS_202.97_0.bin", "SLUS_202.97_COV.png"], Bay.Files.Keys.Select(key => key.Name).Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Ps2s))]
    public async Task GiveMemoryCards(bool moved, Setting setting, string? why)
    {
        var unread = setting == Setting.Unread;
        Scene(moved, setting);
        var copied = false;
        var plan = new MemoryCardPlan("SLUS-20297", "SLUS_202.97_0", MemoryCardState.CardThere, null);
        Bay.Files[(BayFolder.Vmc, "SLUS_202.97_0.bin")] = Four;
        using var client = await _rig.ConnectAsync();
        Task Give() => BayMemoryCards.GiveCardAsync(
            client, plan, 8, replaceExisting: true, new HashSet<string>(), DateTimeOffset.UnixEpoch, (_, _, _) =>
            {
                copied = true;
                return Task.FromResult<WholeCardRecord?>(null);
            });

        if (why is not null)
        {
            // Before its question the page asks the same.
            await WaitsAsync(why, () => client.ThrowIfOplWaitsAsync());
            await WaitsAsync(why, Give);
            Assert.False(copied);
            Assert.Equal(Four, Bay.Files[(BayFolder.Vmc, "SLUS_202.97_0.bin")]);
            return;
        }

        await client.ThrowIfOplWaitsAsync();
        AsEver(unread, await Record.ExceptionAsync(Give));
    }

    [Theory]
    [MemberData(nameof(Ps2s))]
    public async Task AGamesSettings(bool moved, Setting setting, string? why)
    {
        var unread = setting == Setting.Unread;
        Scene(moved, setting);
        Bay.Files[(BayFolder.Cfg, "SLUS_202.97.cfg")] = Encoding.ASCII.GetBytes("$DMA=3\r\n");
        var disc = DiscId.TryParse("SLUS-20297", out var id) ? id : default;
        Task Save() => BayGameChanges.SaveSettingsAsync(Bay.Listed, "127.0.0.1", disc, 2, 5, Bay.Port);
        Task CleanUp() => BayGameChanges.RemoveOplFilesAsync(Bay.Listed, "127.0.0.1", [disc], Bay.Port);

        if (why is not null)
        {
            // Unread, Loadout Bay refuses to read them already.
            var refused = await Assert.ThrowsAnyAsync<LoadoutBayException>(Save);
            Assert.True(unread ? refused.Status == BayWire.StatusIo : refused.Message == why);
            await WaitsAsync(why, CleanUp);
            Assert.Equal("$DMA=3\r\n", Encoding.ASCII.GetString(Assert.Single(Bay.Files).Value));
            return;
        }

        AsEver(unread, await Record.ExceptionAsync(Save));
        AsEver(unread, await Record.ExceptionAsync(CleanUp));
        Assert.Equal(unread, Bay.Files.Count > 0);
    }

    // What a Connect clears away by itself stays, with no word of it: another Connect does it.
    [Theory]
    [MemberData(nameof(Ps2s))]
    public async Task UnfinishedFiles(bool moved, Setting setting, string? why)
    {
        var unread = setting == Setting.Unread;
        Scene(moved, setting);
        Bay.Files[(BayFolder.Art, "SLUS_202.97_COV.png")] = Four;
        Bay.Files[(BayFolder.Art, "SLUS_202.97_COV.png.part")] = Four;
        Bay.Files[(BayFolder.Cfg, "SLUS_202.97.cfg.part")] = Encoding.ASCII.GetBytes("$DMA=3\r\n");
        Task<IReadOnlyList<BayLeftover>> Clear() => BayLeftovers.ClearAsync("127.0.0.1", Bay.Port);

        if (why is not null)
        {
            Assert.Empty(await Clear());
            Assert.Equal(3, Bay.Files.Count);
            return;
        }

        AsEver(unread, await Record.ExceptionAsync(Clear));
        Assert.Equal(unread ? 3 : 2, Bay.Files.Count);
    }

    // ---- Apps ----

    [Theory]
    [MemberData(nameof(Ps2s))]
    public async Task AppsTab(bool moved, Setting setting, string? why)
    {
        var unread = setting == Setting.Unread;
        const string Folder = "hdd0:+OPL/APPS/SNES/";
        Bay.PathFolders.UnionWith(["hdd0:+OPL/APPS", "hdd0:+OPL/APPS/SNES"]);
        Bay.PathFiles[Folder + "BOOT.ELF"] = AppFixtures.Elf(3000, 4);
        Bay.PathFiles[Folder + "BOOT.ELF.bak"] = AppFixtures.Elf(3000, 5);
        Bay.PathFiles[Folder + "title.cfg"] = Encoding.ASCII.GetBytes("title=SNESticle\nboot=BOOT.ELF\n");
        var there = Scene(moved, setting);
        var hashes = new LoaderFileStore(Path.Combine(_rig.Beside("hashes"), "loadout.sqlite"));
        var client = await _rig.ConnectAsync();
        var info = await client.GetConsoleInfoAsync();
        var app = (await PsApps.ReadAsync(client, info, hashes, CancellationToken.None)).Single(each => each.Folder == "SNES");
        var scene = new AppsScene([app], info, new BayEntryPlan(BayEntryState.CantAdd, [], string.Empty), Bay.Version) { OplWaits = await client.WhyOplWaitsAsync() };

        // The controls, before anything is asked or downloaded.
        Assert.Equal(why, AppsPage.CantInstall(scene));
        Assert.Equal(why, AppsPage.PutBayRefusal(scene)?.Detail);
        Assert.Equal(why is null ? null : new CardNews(CardNewsKind.Warn, "SNESticle wasn't updated", why), AppsPage.NotNow(scene, "SNESticle wasn't updated"));

        // And the changes themselves, for a page that was read before.
        var elf = AppFixtures.Elf(2000, 6);
        var plan = AppInstaller.Plan([app], info, KnownApps.Nhddl, "NHDDL", elf.Length, bayHasLauncherEntry: false);
        var changes = new (string Name, Func<Task> Do)[]
        {
            ("install", () => AppInstaller.InstallAsync(client, plan, elf, "NHDDL", confirmed: true, null, CancellationToken.None)),
            ("restore", () => AppInstaller.RestoreAsync(client, app, confirmed: true, CancellationToken.None)),
            ("put Loadout Bay", () =>
            {
                client.Dispose();
                return BayUpgrade.PutOnHardDiskAsync(Bay.Listed, "127.0.0.1", elf, port: Bay.Port);
            }),
        };
        foreach (var (name, change) in changes)
        {
            if (why is not null)
            {
                await WaitsAsync(why, change);
                Assert.Equal(there, OplDisk.Of(Bay, "+OPL"));
                Assert.Empty(Bay.Files);
            }
            else
            {
                AsEver(unread && name == "put Loadout Bay", await Record.ExceptionAsync(change));
            }
        }

        var removal = await AppRemoval.PlanAsync(_rig.Runner, app, "127.0.0.1", hashes, null, null, null, new Hears(_told), CancellationToken.None).WaitAsync(Limit);
        Assert.Equal(why is null, removal!.Question is not null);
        Assert.Equal(why, removal.Refusal?.News.Detail);
    }

    // ---- PS2 Setup ----

    [Theory]
    [MemberData(nameof(Ps2s))]
    public async Task OplsSettings(bool moved, Setting setting, string? why)
    {
        var unread = setting == Setting.Unread;
        const string Settings = "hdd0:+OPL/conf_opl.cfg";
        Bay.PathFiles[Settings] = Encoding.ASCII.GetBytes("scrolling=1\r\n");
        Scene(moved, setting);
        var hashes = new LoaderFileStore(TestDatabase.At(Path.Combine(_rig.Beside("hashes"), "loadout.sqlite")));
        SetupSnapshot read;
        using (var client = await _rig.ConnectAsync())
        {
            read = await SetupReader.ReadAsync(client, "127.0.0.1", hashes, CancellationToken.None);
        }

        var copies = new SetupCopyStore(TestDatabase.At(Path.Combine(_rig.Beside("setup"), "loadout.sqlite")));
        var wanted = Encoding.ASCII.GetBytes("scrolling=2\r\n");
        var saved = await SetupSaver.SaveAsync(
            "127.0.0.1", read, new SaveRequest(new Dictionary<string, byte[]?> { [Settings] = wanted }, NewCardFolder: false, Restore: false), copies, _rig.Beside("backups"),
            () => DateTimeOffset.UnixEpoch, _rig.Log, CancellationToken.None, Bay.Port);

        Assert.Equal(why is null ? (SaveOutcome.Saved, string.Empty) : (SaveOutcome.Failed, why), (saved.Outcome, saved.Detail));
        Assert.Equal(why is null ? "scrolling=2\r\n" : "scrolling=1\r\n", Encoding.ASCII.GetString(Bay.PathFiles[Settings]));

        // Nothing was kept or noted for it.
        Assert.Equal(why is null, Directory.EnumerateFiles(_rig.Beside("backups"), "*", SearchOption.AllDirectories).Any());
    }

    [Theory]
    [MemberData(nameof(Ps2s))]
    public async Task MemoryCards(bool moved, Setting setting, string? why)
    {
        var unread = setting == Setting.Unread;
        var card = OplHddCardTests.Old;
        Bay.PathFiles[Vmc + "/" + Card + ".bin"] = card;
        Scene(moved, setting);
        var store = new SaveBackupStore(TestDatabase.At(Path.Combine(_rig.Beside("saves"), "loadout.sqlite")));
        var jobs = new CardJobs(store, _rig.Beside("saves"));
        var backups = new SaveBackups(store, jobs, () => _rig.Beside("PS2 Saves"), _ => null, TimeProvider.System);
        var source = BayMemoryCards.SourceOf(Setup.Info.ConsoleKey!, Card, "Kingdom Hearts II");
        var opl = new OplHddCard(_rig.ConnectAsync, Vmc, Card, source, jobs, backups);

        // The page: the card is there to read, its changes are off with why, and so is Delete this card….
        var read = await opl.ReadAsync(CancellationToken.None);
        Assert.Equal((CardState.Ready, why, why is not null), (read.State, read.ReadOnlyReason, read.WaitsForOpl));
        Assert.NotEmpty(read.Saves);

        // The changes themselves, on a page read before.
        if (why is not null)
        {
            var refused = await Assert.ThrowsAsync<CardChangedException>(() => opl.ApplyAsync(OplHddCardTests.AddKh2, null, CancellationToken.None));
            Assert.Equal((why, true), (refused.Message, refused.Held));
            Assert.Equal(CardNewsKind.Warn, CardTexts.CardHeld(source.SentenceName, why).Kind);
            var kept = await opl.DeleteAsync(new DeleteCardChoice(CardActions.Target(opl, read, []), card.LongLength, null, new CardUse(true, [], []), Empty: false), "PS2 Saves", _told.Add, _ => { }, CancellationToken.None);
            Assert.Equal((CardNewsKind.Warn, why), (kept.Kind, kept.Detail));
            Assert.EndsWith(" wasn't deleted", kept.Headline, StringComparison.Ordinal);
            Assert.Equal(card, Bay.PathFiles[Vmc + "/" + Card + ".bin"]);
            Assert.Empty(jobs.OpenFor(source));
            Assert.Empty(Directory.EnumerateFiles(_rig.Beside("PS2 Saves"), "*", SearchOption.AllDirectories));
            return;
        }

        var failure = await Record.ExceptionAsync(() => opl.ApplyAsync(OplHddCardTests.AddKh2, null, CancellationToken.None));
        Assert.False(failure is CardChangedException);
        Assert.True(unread || failure is null, failure?.ToString());
    }

    // A change to OPL's card that was cut short is put right only in OPL's partition: its record waits, and says nothing.
    [Theory]
    [MemberData(nameof(Ps2s))]
    public async Task ACardsChangeCutShort(bool moved, Setting setting, string? why)
    {
        var unread = setting == Setting.Unread;
        Scene(moved, setting);
        var store = new SaveBackupStore(TestDatabase.At(Path.Combine(_rig.Beside("saves"), "loadout.sqlite")));
        var jobs = new CardJobs(store, _rig.Beside("saves"));
        var backups = new SaveBackups(store, jobs, () => _rig.Beside("PS2 Saves"), _ => null, TimeProvider.System);
        var source = BayMemoryCards.SourceOf(Setup.Info.ConsoleKey!, Card, "Kingdom Hearts II");
        var old = OplHddCardTests.Old;
        jobs.Open(
            new CardJobRecord(0, CardJobKind.WriteOplHdd, source, Card, string.Empty, string.Empty, false, OplHddCardTests.Sha256(old), OplHddCardTests.Sha256(OplHddCardTests.New), null, [], [], DateTimeOffset.UnixEpoch), old, null);
        using var client = await _rig.ConnectAsync();

        var found = await CardPutRight.FindAsync(client, await client.GetConsoleInfoAsync(), jobs, backups, CancellationToken.None);

        Assert.Equal(why is null, found.Count > 0);
        Assert.Equal(why is null, Bay.PathFiles.ContainsKey(Vmc + "/" + Card + ".bin"));
        Assert.Equal(why is not null || unread, jobs.OpenFor(source).Count > 0);
    }

    // The Files tab shows +OPL, and changes nothing in it.
    [Theory]
    [MemberData(nameof(Ps2s))]
    public async Task FilesTab(bool moved, Setting setting, string? why)
    {
        var unread = setting == Setting.Unread;
        var there = Scene(moved, setting);
        var context = new FilesContext(Setup, null, null);
        var opl = await _rig.ReadAsync(CopyRig.Opl, "ART");
        Assert.NotEmpty(opl.Browse.Entries);

        var delete = await _rig.Runner.PlanDeleteAsync(opl, ["SLUS_200.01_COV.png"], context, new Hears(_told), CancellationToken.None, null).WaitAsync(Limit);
        Assert.Equal<(CardNewsKind, string, string)?>(why is null ? null : (CardNewsKind.Error, "Nothing was deleted", why), delete.Refusal is { } refusal ? Said(refusal.News) : null);

        var pc = Path.Combine(_rig.Beside("pc"), "a.png");
        File.WriteAllBytes(pc, Four);
        var send = await _rig.Runner.PlanCopyToPs2Async(
            opl, new PcItems([new PcItem(-1, pc, "a.png", false, 4, File.GetLastWriteTimeUtc(pc))], []), context, new Hears(_told), CancellationToken.None).WaitAsync(Limit);
        Assert.Equal<(CardNewsKind, string, string)?>(why is null ? null : (CardNewsKind.Warn, "This has to wait", why + " Nothing was copied."), send.Refusal is { } not ? Said(not.News) : null);

        var folder = await _rig.Runner.MakeFolderAsync(RenameFiles.NewFolder(opl, context), new FileAnswer(0, 0, "New"), new Hears(_told), CancellationToken.None).WaitAsync(Limit);
        Assert.Equal(why is null ? CardNewsKind.Ok : CardNewsKind.Warn, folder.News.Kind);
        Assert.Equal(why is not null, folder.News.Detail.StartsWith(why ?? "no reason", StringComparison.Ordinal));
        Assert.Equal(why is null, there.Count != OplDisk.Of(Bay, "+OPL").Count);
        Assert.Equal(why is null, Bay.PathFolders.Contains("hdd0:+OPL/ART/New"));
    }

    // What the Files tab says beside the change of OPL's partition and beside each partition's Remove partition…, and what each other job of
    // OPL's partition is refused with: on a disk that has no place for the setting nothing is told to switch off and on, or to be failing.
    [Theory]
    [MemberData(nameof(Ps2s))]
    public async Task ThePartitionsLines(bool moved, Setting setting, string? why)
    {
        Bay.Partitions!.Add(new("+MEDIA", 1024));
        Scene(moved, setting);
        var line = why ?? (setting == Setting.Lost ? Lost : NoPlace);
        SetupSnapshot read;
        BayPartitions disk;
        using (var client = await _rig.ConnectAsync())
        {
            read = Setup with { Info = await client.GetConsoleInfoAsync(), BayVersion = Bay.Version };
            disk = await client.ListPartitionsAsync();
            var refused = await Assert.ThrowsAsync<BayGuardException>(() => client.MoveOplAsync("+OPL9", 1024, "+OPL", new DateOnly(2026, 12, 25), "ab", OplDisk.NoEarlier));
            Assert.Equal(line, refused.Reason);
        }

        Assert.Equal(line, OplMovePlans.Off(disk, read, installing: false, busy: false, unsaved: false));
        var places = new PlacesRead(read.Host, read.Info.ConsoleKey, disk, null, null, false, new Dictionary<string, BayPlaceSpace>(), DateTimeOffset.UnixEpoch);
        var context = new FilesContext(read, null, null);
        Assert.All(
            PlacesPane.Rows(places, context, ownOpen: true).Where(row => row.Partition is not null),
            row => Assert.Equal(line, PlaceMenu.OfRow(row, places, context, busy: false)[0].Reason));

        // And the questions of a page read before.
        var choice = await _rig.Runner.PlanChooseOplAsync(context, null, new Hears(_told), CancellationToken.None).WaitAsync(Limit);
        Assert.Equal(setting == Setting.Lost, choice.Refusal is null);
        FilesResult? move;
        using (var client = await _rig.ConnectAsync())
        {
            move = (await OplMovePlans.PlanAsync(client, context, 0, false, OplMovePlans.LookAtMenus, null, CancellationToken.None).WaitAsync(Limit)).Refusal;
        }

        var refusals = new[]
        {
            move,
            (await _rig.Runner.PlanSwitchOplAsync(context, "+OPL2", new Hears(_told), CancellationToken.None).WaitAsync(Limit)).Refusal,
            choice.Refusal,
        };
        Assert.All(refusals.OfType<FilesResult>(), refusal => Assert.Contains(line, refusal.News.Detail, StringComparison.Ordinal));

        // Beside each of them, and beside whatever waits on another page, the way to the choice shows where the setting is lost, and only there.
        Assert.Equal(setting == Setting.Lost, OplChoices.LeadsHere(line));
        Assert.All(refusals.OfType<FilesResult>(), refusal => Assert.Equal(setting == Setting.Lost, OplChoices.LeadsHere(refusal.News.Detail)));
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
