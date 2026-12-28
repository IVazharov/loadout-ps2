using System.Text;
using Loadout.Apps;
using Loadout.Artwork;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Fakes;
using Loadout.Images;
using Loadout.Library;
using Loadout.Persistence;
using Loadout.Setup;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>
/// Page by page: every job of Loadout's that writes a card, a save or a settings file into OPL's partition, where OPL uses another one than as the page
/// read the PS2, as another PC, uLaunchELF or a change whose end Loadout didn't see left it. Each compares the two before its first byte: nothing goes
/// into the partition OPL left, nor by its folders into the one it uses now, of which that read says nothing. Where OPL still uses the same, each does
/// what it always did.
/// </summary>
public sealed class OplElsewhereTests : IDisposable
{
    private const string Why = "OPL switched to another partition since this was read. Connect again.";

    private const string Vmc = "hdd0:+OPL/VMC";
    private const string Card = "SLUS_210.05_0";
    private const string GameCard = "SLUS_202.97_0";

    private static readonly byte[] Four = [1, 2, 3, 4];

    // A run that waits for ever fails instead.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    private readonly CopyRig _rig = new(OplDisk.Bay());
    private readonly List<CardNews> _told = [];

    public OplElsewhereTests()
    {
        foreach (var partition in new[] { "+OPL", "+OPL2" })
        {
            Bay.PlaceSpaces["hdd0:" + partition] = new(64L << 30, 4L << 30, 8192, true, 0);
        }
    }

    public void Dispose() => _rig.Dispose();

    private FakeLoadoutBay Bay => _rig.Bay;

    private static DiscId Disc => DiscId.TryParse("SLUS-20297", out var id) ? id : default;

    // The PS2 as Installed Games lists it: every page's changes go by such a read.
    private async Task<ListedPs2> ReadAsync()
    {
        var read = (await BayLibrary.ReadAsync(Host, Bay.Port)).Ps2;
        Assert.Equal("+OPL", read.OplPartition);
        return read;
    }

    // Not by this Loadout: OPL uses +OPL2 from now on, which has the same folders, and files of the same names.
    private void Elsewhere(bool moved)
    {
        if (!moved)
        {
            return;
        }

        Bay.Partitions!.Add(new("+OPL2", 1024));
        Bay.PathFolders.UnionWith(Bay.PathFolders.Where(path => path.StartsWith("hdd0:+OPL/", StringComparison.Ordinal)).Select(path => "hdd0:+OPL2" + path["hdd0:+OPL".Length..]).ToList());
        Bay.PathFolders.Add("hdd0:+OPL2");
        foreach (var (path, bytes) in Bay.PathFiles.Where(file => file.Key.StartsWith("hdd0:+OPL/", StringComparison.Ordinal)).ToList())
        {
            Bay.PathFiles["hdd0:+OPL2" + path["hdd0:+OPL".Length..]] = [.. bytes, 9];
        }

        Bay.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("hdd_partition=+OPL2\r\n");
    }

    // Everything a job could have changed: both partitions, OPL's folders as the folder commands see them, and the disk's list.
    private IReadOnlyList<string> Disk() =>
    [
        .. OplDisk.Of(Bay, "+OPL"), "--", .. OplDisk.Of(Bay, "+OPL2"), "--",
        .. Bay.Files.Select(file => file.Key.Folder + "/" + file.Key.Name + " " + Convert.ToHexString(file.Value)).Order(StringComparer.Ordinal), "--",
        .. Bay.Partitions!.Select(partition => partition.Name),
    ];

    // The job on a page read before: it says so where OPL went elsewhere, with nothing changed; else it does its work.
    private async Task GoesByItsReadAsync(bool moved, Func<Task> job)
    {
        var before = Disk();
        if (moved)
        {
            var refused = await Assert.ThrowsAnyAsync<LoadoutBayException>(job);
            Assert.Equal((Why, BayBusyWith.OplElsewhere, true), (refused.Message, refused.BusyWith, refused.WaitsForOpl));
            Assert.Equal(before, Disk());
            return;
        }

        await job();
        Assert.NotEqual(before, Disk());
    }

    private ArtworkCache Artwork()
    {
        var cache = new ArtworkCache(_rig.Beside("artwork"));
        cache.Store(Disc, OplArtKind.Cover, TinyImages.Png((1, 2, 3), (4, 5, 6)));
        return cache;
    }

    // ---- What says it ----

    // It is the same PS2 all the same: what is held for it, and whether another one answers, goes by its address and its key alone.
    [Fact]
    public async Task TheSamePs2WithOplElsewhereIsTheSamePs2()
    {
        var before = await ReadAsync();
        Elsewhere(true);
        var after = (await BayLibrary.ReadAsync(Host, Bay.Port)).Ps2;

        Assert.Equal(("+OPL", "+OPL2"), (before.OplPartition, after.OplPartition));
        Assert.Equal(before, after);
        Assert.Equal(before.GetHashCode(), after.GetHashCode());
        Assert.Null(before.Other(after));
    }

    // A read that doesn't say which partition OPL used, such as a list kept from an earlier start, refuses nothing; nor does a Loadout Bay that moved it.
    [Fact]
    public async Task AReadThatDoesntSayRefusesNothing()
    {
        var read = await ReadAsync();
        Elsewhere(true);
        using var bay = await read.WithoutOpl().ConnectAsync(Host, Bay.Port);

        Assert.Null(await bay.WhyOplWaitsAsync());
        await bay.ThrowIfOplWaitsAsync();
    }

    // OPL had no partition as the page read the PS2, and made one since, as its list was opened: nothing the page shows is in another.
    [Fact]
    public async Task APartitionOplMadeSinceTheReadRefusesNothing()
    {
        var read = ListedPs2.Of(Host, (await ReadAsync()).ConsoleKey, string.Empty);

        await BayGameChanges.SaveSettingsAsync(read, Host, Disc, 2, 5, Bay.Port);

        Assert.True(Bay.Files.ContainsKey((BayFolder.Cfg, "SLUS_202.97.cfg")));
    }

    // A Loadout Bay from before it told of OPL's setting is compared too: the same PS2 saves, and one whose OPL was sent elsewhere by hand doesn't.
    [Theory]
    [InlineData("0.11.0", false)]
    [InlineData("0.11.0", true)]
    [InlineData("0.12.0-dev.200", false)]
    [InlineData("0.12.0-dev.200", true)]
    public async Task AnOlderLoadoutBayIsComparedToo(string version, bool moved)
    {
        using var rig = new CopyRig(OplDisk.Bay(version: version));
        var read = (await BayLibrary.ReadAsync(Host, rig.Bay.Port)).Ps2;
        Assert.Equal("+OPL", read.OplPartition);
        if (moved)
        {
            rig.Bay.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("hdd_partition=+MEDIA\r\n");
            rig.Bay.ConsoleInfo = rig.Bay.ConsoleInfo.Replace("opl_partition=+OPL\n", "opl_partition=+MEDIA\n", StringComparison.Ordinal);
        }

        var failure = await Record.ExceptionAsync(() => BayGameChanges.SaveSettingsAsync(read, Host, Disc, 2, 5, rig.Bay.Port));

        Assert.Equal(moved ? Why : null, failure?.Message);
        Assert.Equal(!moved, rig.Bay.Files.ContainsKey((BayFolder.Cfg, "SLUS_202.97.cfg")));
    }

    // What isn't in OPL's partition, the one of now or of the read, isn't held up: the cards in the slots, the stick, the system's partitions.
    [Fact]
    public async Task OnlyOplsPartitionsAreHeldBack()
    {
        var read = await ReadAsync();
        Elsewhere(true);
        using (var bay = await read.ConnectAsync(Host, Bay.Port))
        {
            foreach (var free in new[] { "mc0:/A", "mass0:/a.txt", "hdd0:__sysconf/a", "hdd0:+MEDIA/a.txt", "hdd0:+OPL3/a.txt" })
            {
                Assert.Null(await bay.WhyOplWaitsAsync(free));
            }

            foreach (var held in new[] { "hdd0:+OPL", "hdd0:+OPL/VMC/a.bin", "hdd0:+OPL2", "hdd0:+OPL2/VMC/a.bin" })
            {
                Assert.Equal(Why, await bay.WhyOplWaitsAsync(held));
            }
        }

        // The reason that OPL's setting is lost comes first: its choice is what helps then.
        Bay.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("nothing here\r\n");
        using var lost = await read.ConnectAsync(Host, Bay.Port);
        Assert.Equal(FilesTexts.OplChooseFirst, await lost.WhyOplWaitsAsync());
    }

    // ---- Artwork, Install, Installed Games ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ArtworkAndThePicturesOfOneGame(bool moved)
    {
        var read = await ReadAsync();
        Elsewhere(moved);
        var games = new[] { new ArtworkGame(Disc, "Game") };

        if (moved)
        {
            // Nor is the question before pictures are replaced asked, of a folder the page didn't mean.
            var counted = await Assert.ThrowsAnyAsync<LoadoutBayException>(() => BayArtwork.CountReplacedAsync(Host, games, Artwork(), Bay.Port, read));
            Assert.Equal(Why, counted.Message);
        }

        await GoesByItsReadAsync(moved, () => BayArtwork.SendAsync(Host, games, Artwork(), replaceExisting: true, port: Bay.Port, ps2: read));
    }

    // The card its question asked about, new or to be replaced, is in the partition OPL used then; the game itself goes into one of its own.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnInstallsMemoryCards(bool moved)
    {
        var iso = Path.Combine(_rig.Beside("isos"), "game.iso");
        File.WriteAllBytes(iso, new byte[2 * 2048]);
        var item = new QueuePreviewItem
        {
            SourceFile = iso, DataFile = iso, DiscId = "SLUS-20297", DetectedTitle = "Game", Layer0Sectors = 2, HdlDiscType = HdlDiscTypes.Ps2Dvd, Status = QueueItemStatus.Ready,
        };
        Bay.Files[(BayFolder.Vmc, GameCard + ".bin")] = Four;
        var (plans, ps2, waits) = await BayMemoryCards.PlanWithPs2Async(Host, [item], Bay.Port);
        Assert.Equal((MemoryCardState.CardThere, null, "+OPL"), (Assert.Single(plans).State, waits, ps2.OplPartition));
        Elsewhere(moved);
        var copied = 0;

        var run = await BayQueueInstaller.RunAsync(
            Host, [item], port: Bay.Port, dataPort: Bay.DataPort, memoryCards: new MemoryCardRequest(8, plans, ReplaceExisting: true) { Ps2 = ps2 },
            backUpReplaced: (_, _, _) =>
            {
                copied++;
                return Task.FromResult<WholeCardRecord?>(null);
            });

        var result = Assert.Single(run.Results);
        Assert.Equal((BayInstallOutcome.Installed, moved ? 0 : 1), (result.Outcome, copied));
        Assert.Equal(moved, result.Message.Contains("Its memory card could not be made: " + Why, StringComparison.Ordinal));
        Assert.Equal(moved, Four.SequenceEqual(Bay.Files[(BayFolder.Vmc, GameCard + ".bin")]));

        // The list read back after it says where OPL is now.
        Assert.Equal(moved ? "+OPL2" : "+OPL", run.Library!.Ps2.OplPartition);
    }

    // Loadout moved OPL while an install waited: its artwork goes by OPL's folders, which its own connection lists, and isn't held back.
    [Fact]
    public async Task AnInstallThatWaitedGoesWhereOplIsNow()
    {
        var target = Loadout.Drives.InstallTarget.Ps2(Host, await ReadAsync());

        Assert.Equal((Host, null), (target.Listed!.Host, target.Listed.OplPartition));
        Assert.NotNull(target.Listed.ConsoleKey);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GiveMemoryCards(bool moved)
    {
        var read = await ReadAsync();
        Elsewhere(moved);
        var plan = new MemoryCardPlan("SLUS-20297", GameCard, MemoryCardState.None, null);

        await GoesByItsReadAsync(moved, async () =>
        {
            using var bay = await read.ConnectAsync(Host, Bay.Port);
            await BayMemoryCards.GiveCardAsync(bay, plan, 8, replaceExisting: false, new HashSet<string>(), DateTimeOffset.UnixEpoch);
        });
    }

    // The modes and the transfer of one game, whose header is written before them, and of several.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheSettingsOfAGameAndOfSeveral(bool moved)
    {
        Bay.Files[(BayFolder.Cfg, "SLUS_202.97.cfg")] = Encoding.ASCII.GetBytes("$DMA=3\r\n");
        var read = await ReadAsync();
        Elsewhere(moved);

        await GoesByItsReadAsync(moved, () => BayGameChanges.SaveSettingsAsync(read, Host, Disc, 2, 5, Bay.Port));
        var row = new InstalledGameRow("PP.SLUS-20297.HDL.Game", "Game", "SLUS-20297", 0, 0x40, 4, 0x14, 1) { Startup = "SLUS_202.97" };
        await GoesByItsReadAsync(moved, () => BayGameChanges.ChangeSettingsAsync(read, Host, [row], new SettingsChange(0, 0, 4), port: Bay.Port));

        // A game's name and its modes saved together wait together; its name alone is in the game's own partition.
        if (moved)
        {
            Task<InstalledGameRow> Rename(bool settingsToo) => BayGameChanges.EditAsync(read, Host, row.PartitionName, edit => edit, Bay.Port, settingsToo: settingsToo);
            Assert.Equal(Why, (await Assert.ThrowsAnyAsync<LoadoutBayException>(() => Rename(true))).Message);
            Assert.NotEqual(Why, (await Record.ExceptionAsync(() => Rename(false)))?.Message);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheFilesOfGamesThatWereRemoved(bool moved)
    {
        Bay.Files[(BayFolder.Cfg, "SLUS_202.97.cfg")] = Encoding.ASCII.GetBytes("$DMA=3\r\n");
        var read = await ReadAsync();
        Elsewhere(moved);

        await GoesByItsReadAsync(moved, () => BayGameChanges.RemoveOplFilesAsync(read, Host, [Disc], Bay.Port));
    }

    // ---- Apps ----

    [Theory]
    [InlineData(false, "install")]
    [InlineData(true, "install")]
    [InlineData(false, "restore")]
    [InlineData(true, "restore")]
    [InlineData(false, "put Loadout Bay")]
    [InlineData(true, "put Loadout Bay")]
    [InlineData(false, "remove")]
    [InlineData(true, "remove")]
    public async Task AppsTab(bool moved, string way)
    {
        const string Folder = "hdd0:+OPL/APPS/SNES/";
        Bay.PathFolders.UnionWith(["hdd0:+OPL/APPS", "hdd0:+OPL/APPS/SNES"]);
        Bay.PathFiles[Folder + "BOOT.ELF"] = AppFixtures.Elf(3000, 4);
        Bay.PathFiles[Folder + "BOOT.ELF.bak"] = AppFixtures.Elf(3000, 5);
        Bay.PathFiles[Folder + "title.cfg"] = Encoding.ASCII.GetBytes("title=SNESticle\nboot=BOOT.ELF\n");
        var hashes = new LoaderFileStore(TestDatabase.At(Path.Combine(_rig.Beside("hashes"), "loadout.sqlite")));
        BayConsoleInfo info;
        PsApp app;
        using (var bay = await _rig.ConnectAsync())
        {
            info = await bay.GetConsoleInfoAsync();
            app = (await PsApps.ReadAsync(bay, info, hashes, CancellationToken.None)).Single(each => each.Folder == "SNES");
        }

        var read = ListedPs2.Of(Host, info);
        var elf = AppFixtures.Elf(2000, 6);
        var plan = AppInstaller.Plan([app], info, KnownApps.Nhddl, "NHDDL", elf.Length, bayHasLauncherEntry: false);
        Elsewhere(moved);
        if (way == "put Loadout Bay")
        {
            await GoesByItsReadAsync(moved, () => BayUpgrade.PutOnHardDiskAsync(read, Host, elf, port: Bay.Port));
            return;
        }

        if (way != "remove")
        {
            await GoesByItsReadAsync(moved, async () =>
            {
                using var bay = await read.ConnectAsync(Host, Bay.Port);
                await (way == "install" ? AppInstaller.InstallAsync(bay, plan, elf, "NHDDL", confirmed: true, null, CancellationToken.None)
                    : AppInstaller.RestoreAsync(bay, app, confirmed: true, CancellationToken.None));
            });
            return;
        }

        // Remove… reads the app's folder and asks: the page's connection says it there already.
        var before = Disk();
        var runner = new FilesRunner(
            _rig.Turn, token => read.ConnectAsync(Host, Bay.Port, token), _rig.Copies, _rig.Records, _rig.Time, FilesLimits.Default, _ => { }, _ => true, _rig.Log, _rig.Clock);
        var removal = await AppRemoval.PlanAsync(runner, app, Host, hashes, null, null, null, new Hears(_told), CancellationToken.None).WaitAsync(Limit);
        Assert.Equal((moved ? Why : null, !moved), (removal!.Refusal?.News.Detail, removal.Question is not null));
        Assert.Equal(before, Disk());
    }

    // ---- PS2 Setup ----

    // Save's news is that nothing was changed; no copy is made for it, and nothing noted.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OplsSettingsAndRestorePrevious(bool moved)
    {
        const string Settings = "hdd0:+OPL/conf_opl.cfg";
        Bay.PathFiles[Settings] = Encoding.ASCII.GetBytes("scrolling=1\r\n");
        var hashes = new LoaderFileStore(TestDatabase.At(Path.Combine(_rig.Beside("hashes"), "loadout.sqlite")));
        SetupSnapshot read;
        using (var client = await _rig.ConnectAsync())
        {
            read = await SetupReader.ReadAsync(client, Host, hashes, CancellationToken.None);
        }

        Elsewhere(moved);
        var before = Disk();
        foreach (var restore in new[] { false, true })
        {
            var saved = await SetupSaver.SaveAsync(
                Host, read, new SaveRequest(new Dictionary<string, byte[]?> { [Settings] = Encoding.ASCII.GetBytes("scrolling=2\r\n") }, NewCardFolder: false, Restore: restore),
                new SetupCopyStore(TestDatabase.At(Path.Combine(_rig.Beside("setup"), "loadout.sqlite"))), _rig.Beside("backups"),
                () => DateTimeOffset.UnixEpoch, _rig.Log, CancellationToken.None, Bay.Port);
            if (!moved)
            {
                Assert.Equal((SaveOutcome.Saved, "scrolling=2\r\n"), (saved.Outcome, Encoding.ASCII.GetString(Bay.PathFiles[Settings])));
                return;
            }

            Assert.Equal((SaveOutcome.Failed, Why, true), (saved.Outcome, saved.Detail, saved.OplElsewhere));
            Assert.Equal(before, Disk());
            Assert.Empty(Directory.EnumerateFiles(_rig.Beside("backups"), "*", SearchOption.AllDirectories));
        }
    }

    // A save written into OPL's card, the card deleted, and put back: the card's folder is the one of the page's read, whatever connection it gets.
    [Theory]
    [InlineData(false, "change")]
    [InlineData(true, "change")]
    [InlineData(false, "delete")]
    [InlineData(true, "delete")]
    [InlineData(false, "put back")]
    [InlineData(true, "put back")]
    public async Task OplsCardsOnTheHardDisk(bool moved, string way)
    {
        var card = OplHddCardTests.Old;
        Bay.PathFiles[Vmc + "/" + Card + ".bin"] = card;
        var info = BayConsoleInfo.Parse(Bay.ConsoleInfo);
        var store = new SaveBackupStore(TestDatabase.At(Path.Combine(_rig.Beside("saves"), "loadout.sqlite")));
        var jobs = new CardJobs(store, _rig.Beside("saves"));
        var backups = new SaveBackups(store, jobs, () => _rig.Beside("PS2 Saves"), _ => null, TimeProvider.System);
        var source = BayMemoryCards.SourceOf(info.ConsoleKey!, Card, "Kingdom Hearts II");
        var opl = new OplHddCard(_rig.ConnectAsync, Vmc, Card, source, jobs, backups);
        var read = await opl.ReadAsync(CancellationToken.None);
        Task<CardNews> Delete() => opl.DeleteAsync(
            new DeleteCardChoice(CardActions.Target(opl, read, []), card.LongLength, null, new CardUse(true, [], []), Empty: false), "PS2 Saves", _told.Add, _ => { }, CancellationToken.None);
        OplCardBack? back = null;
        if (way == "put back")
        {
            Assert.Equal(CardNewsKind.Ok, (await Delete()).Kind);
            back = OplCardBack.Of(Assert.Single(backups.WholeCards()));
            Assert.False(Bay.PathFiles.ContainsKey(Vmc + "/" + Card + ".bin"));
        }

        Elsewhere(moved);
        var before = Disk();

        if (way == "change")
        {
            var failure = await Record.ExceptionAsync(() => opl.ApplyAsync(OplHddCardTests.AddKh2, null, CancellationToken.None));
            if (moved)
            {
                var held = Assert.IsType<CardChangedException>(failure);
                Assert.Equal((Why, true), (held.Message, held.Held));
            }
            else
            {
                Assert.Null(failure);
            }
        }
        else
        {
            var news = way == "delete" ? await Delete() : await opl.PutBackAsync(back!, _told.Add, _ => { });
            Assert.Equal(moved ? CardNewsKind.Warn : CardNewsKind.Ok, news.Kind);
            if (moved)
            {
                Assert.EndsWith(way == "delete" ? " wasn't deleted" : " can't go back now", news.Headline, StringComparison.Ordinal);
                Assert.Contains("onnect again", news.Detail, StringComparison.Ordinal);
            }
        }

        Assert.Equal(moved, before.SequenceEqual(Disk()));
        if (moved)
        {
            // Nothing was kept, noted or left open for it: the next Connect finds no change cut short.
            Assert.Empty(jobs.OpenFor(source));
        }
    }

    // The card is shown for what it was as it was read, and says why nothing on it can be changed.
    [Fact]
    public async Task TheCardOnTheListSaysWhy()
    {
        Bay.PathFiles[Vmc + "/" + Card + ".bin"] = OplHddCardTests.Old;
        var listed = await ReadAsync();
        var store = new SaveBackupStore(TestDatabase.At(Path.Combine(_rig.Beside("saves"), "loadout.sqlite")));
        var jobs = new CardJobs(store, _rig.Beside("saves"));
        var backups = new SaveBackups(store, jobs, () => _rig.Beside("PS2 Saves"), _ => null, TimeProvider.System);
        var opl = new OplHddCard(ct => listed.ConnectAsync(Host, Bay.Port, ct), Vmc, Card, BayMemoryCards.SourceOf(listed.ConsoleKey!, Card, "Kingdom Hearts II"), jobs, backups);
        Elsewhere(true);

        var read = await opl.ReadAsync(CancellationToken.None);

        Assert.Equal((CardState.Ready, Why, true), (read.State, read.ReadOnlyReason, read.WaitsForOpl));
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
