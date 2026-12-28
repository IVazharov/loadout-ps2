using System.Text;
using Loadout.Bay;
using Loadout.Persistence;

namespace Loadout.Apps;

public sealed class PsAppsTests : IDisposable
{
    private const string Apps = "hdd0:+OPL/APPS";

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-psapps-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    [Fact]
    public async Task ACopysLoadoutCfgTellsHowItFollowsAndItsReleaseOnAnyPc()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps]);
        var kept = AppFixtures.Elf(3000, 40);
        var stale = AppFixtures.Elf(3000, 41);
        Put(bay, "NHDDL-1.2.0", "NHDDL 1.2.0", "nhddl.elf", kept);
        bay.PathFiles[Apps + "/NHDDL-1.2.0/loadout.cfg"] = Encoding.ASCII.GetBytes(AppFollow.Write(
            new AppFollowRecord("pcm720/nhddl", FollowMode.Keep("v1.2.0"), "v1.2.0", DateTimeOffset.UnixEpoch, "nhddl-v1.2.0.zip", "nhddl.elf", 361_429, AppFixtures.Sha256(kept)) { AppId = "nhddl" }));
        Put(bay, "NHDDL", "NHDDL", "nhddl.elf", stale);
        bay.PathFiles[Apps + "/NHDDL/loadout.cfg"] = Encoding.ASCII.GetBytes(AppFollow.Write(
            new AppFollowRecord("pcm720/nhddl", FollowMode.Stable, "v1.2.2", DateTimeOffset.UnixEpoch, "nhddl-v1.2.2.zip", "nhddl.elf", 363_443, new string('e', 64)) { AppId = "nhddl" }));
        var info = BayConsoleInfo.Parse("opl_partition=+OPL\nopl_free=4000000\n");
        // Another PC: its store knows neither ELF.
        var hashes = new LoaderFileStore(Path.Combine(_root, "loadout.sqlite"));
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var apps = await PsApps.ReadAsync(client, info, hashes, CancellationToken.None);

        var copy = apps.Single(app => app.Folder == "NHDDL-1.2.0");
        Assert.Same(KnownApps.Nhddl, copy.Known);
        Assert.Equal((AppKnownBy.Hash, "1.2.0"), (copy.KnownBy, copy.Version));
        Assert.Equal(FollowMode.Keep("v1.2.0"), copy.Follow!.Mode);
        // A record whose SHA-256 isn't the ELF's no longer tells the version, but still how the copy follows.
        var other = apps.Single(app => app.Folder == "NHDDL");
        Assert.Equal((AppKnownBy.Folder, (string?)null), (other.KnownBy, other.Version));
        Assert.Equal(FollowMode.Stable, other.Follow!.Mode);
    }

    // An app's title.cfg, ELF and loadout.cfg, as the first test has them.
    private static FakeLoadoutBay NhddlCopy(out byte[] elf)
    {
        var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps]);
        elf = AppFixtures.Elf(3000, 40);
        Put(bay, "NHDDL-1.2.0", "NHDDL 1.2.0", "nhddl.elf", elf);
        bay.PathFiles[Apps + "/NHDDL-1.2.0/loadout.cfg"] = Encoding.ASCII.GetBytes(AppFollow.Write(
            new AppFollowRecord("pcm720/nhddl", FollowMode.Keep("v1.2.0"), "v1.2.0", DateTimeOffset.UnixEpoch, "nhddl-v1.2.0.zip", "nhddl.elf", 361_429, AppFixtures.Sha256(elf)) { AppId = "nhddl" }));
        return bay;
    }

    // The Apps page reads an app's title.cfg, ELF and loadout.cfg with the sizes their folder lists: a reply shorter than
    // asked before that size, as fileXio gives a read the disk's driver failed partway, is asked again and the rest read, so
    // the title, the ELF's SHA-256 and how the copy follows are the whole files'.
    [Fact]
    public async Task AShortReplyInAnAppsFileIsAskedAgainAndTheRestRead()
    {
        using var bay = NhddlCopy(out var elf);
        string[] files = [Apps + "/NHDDL-1.2.0/title.cfg", Apps + "/NHDDL-1.2.0/nhddl.elf", Apps + "/NHDDL-1.2.0/loadout.cfg"];
        var shortOnce = new HashSet<string>(files);
        bay.PathReadLimit = (path, offset) => offset == 0 && shortOnce.Remove(path) ? 10 : null;
        var hashes = new LoaderFileStore(Path.Combine(_root, "loadout.sqlite"));
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var app = (await PsApps.ReadAsync(client, BayConsoleInfo.Parse(bay.ConsoleInfo), hashes, CancellationToken.None)).Single();

        Assert.Equal("NHDDL 1.2.0", app.Title);
        Assert.Equal(AppFixtures.Sha256(elf), app.Sha256);
        Assert.Equal(FollowMode.Keep("v1.2.0"), app.Follow!.Mode);
        Assert.Equal(files.SelectMany(file => new[] { (file, 0u), (file, 10u) }), bay.PathReads.Select(read => (read.Path, read.Offset)));
    }

    // A title.cfg, ELF or loadout.cfg the disk reads short of its listed size every time is a read error, as the disk's driver
    // gives it, never taken for the file, and it costs that file alone, never the other apps (nor PS2 Setup, which reads them
    // first): an ELF's part is never hashed, nor kept in the cache as the whole ELF, so the app is listed with no SHA-256 and,
    // once the ELF reads whole, has its own; a loadout.cfg's leaves the copy no record of how it follows; a title.cfg's leaves
    // the app out, as one whose title.cfg names no program is.
    [Theory]
    [InlineData("title.cfg")]
    [InlineData("nhddl.elf")]
    [InlineData("loadout.cfg")]
    public async Task AnAppsFileThatReadsShortOfItsListedSizeIsThatFileUnreadAndEveryOtherAppIsListed(string file)
    {
        using var bay = NhddlCopy(out var elf);
        var other = AppFixtures.Elf(4000, 20);
        Put(bay, "wLaunchELF", "wLaunchELF", "BOOT.ELF", other);
        var path = Apps + "/NHDDL-1.2.0/" + file;
        bay.FailReads(path, bay.PathFiles[path].Length / 2, times: 2);
        var hashes = new LoaderFileStore(Path.Combine(_root, "loadout.sqlite"));
        var info = BayConsoleInfo.Parse(bay.ConsoleInfo);
        var cache = new ElfHashCache();
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var apps = await PsApps.ReadAsync(client, info, hashes, CancellationToken.None, cache);

        Assert.Equal(AppFixtures.Sha256(other), apps.Single(app => app.Folder == "wLaunchELF").Sha256);
        var copy = apps.SingleOrDefault(app => app.Folder == "NHDDL-1.2.0");
        if (file == "title.cfg")
        {
            Assert.Null(copy);
        }
        else
        {
            Assert.NotNull(copy);
            Assert.Equal("NHDDL 1.2.0", copy.Title);
            Assert.Equal(file == "nhddl.elf" ? null : AppFixtures.Sha256(elf), copy.Sha256);
            Assert.Equal(file == "loadout.cfg" ? null : FollowMode.Keep("v1.2.0"), copy.Follow?.Mode);
        }

        var app = (await PsApps.ReadAsync(client, info, hashes, CancellationToken.None, cache)).Single(app => app.Folder == "NHDDL-1.2.0");
        Assert.Equal(("NHDDL 1.2.0", AppFixtures.Sha256(elf), FollowMode.Keep("v1.2.0")), (app.Title, app.Sha256, app.Follow!.Mode));
    }

    // A bad spot in one app's ELF, read as fileXio reads it, stops that read in three requests (BayReadStoppedException): the
    // app is listed with no SHA-256 and nothing of it kept in the cache, every other app with its own, and once the spot reads
    // again the same cache gives the ELF's own SHA-256, as PS2 Setup's read needs.
    [Fact]
    public async Task ABadSpotInOneAppsElfLeavesThatAppWithNoSha256AndListsEveryOther()
    {
        const string BadElf = Apps + "/BADAPP/bad.elf";
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps]);
        var bad = AppFixtures.Elf(200_000, 30);
        var good = AppFixtures.Elf(4000, 31);
        Put(bay, "BADAPP", "Bad app", "bad.elf", bad);
        Put(bay, "GOOD", "Good app", "good.elf", good);
        bay.PathReadLimit = BayPathTests.BadSector(BadElf, 81_920);
        var info = BayConsoleInfo.Parse("opl_partition=+OPL\nopl_free=4000000\n");
        var hashes = new LoaderFileStore(Path.Combine(_root, "loadout.sqlite"));
        var cache = new ElfHashCache();
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var apps = await PsApps.ReadAsync(client, info, hashes, CancellationToken.None, cache);

        Assert.Equal([("Bad app", (string?)null), ("Good app", AppFixtures.Sha256(good))], apps.Select(app => (app.Title, app.Sha256)));
        Assert.Null(apps[0].ElfFacts);
        Assert.Equal([0u, 65_536u, 65_588u], bay.PathReads.Where(read => read.Path == BadElf).Select(read => read.Offset));
        bay.PathReadLimit = null;
        Assert.Equal(AppFixtures.Sha256(bad), (await PsApps.ReadAsync(client, info, hashes, CancellationToken.None, cache))[0].Sha256);
    }

    // Loadout Bay's own file tells its version where the Apps page asks: the new one may run from memory while the old one is still saved. One started from
    // that file is the running one, and one that can't be told, as a Loadout Bay before 0.12, reads nothing.
    [Theory]
    [InlineData("bay=hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf\nbay_start=tag\n", "0.11.2", 1)]
    [InlineData("bay=mass0:/loadout-bay.elf\nbay_start=launcher\n", "0.11.2", 1)]
    [InlineData("bay=hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf\nbay_start=opl\n", "0.12.0", 0)]
    [InlineData("", null, 0)]
    public async Task LoadoutBaysOwnFileTellsTheVersionSaved(string bayInfo, string? version, int reads)
    {
        const string Elf = Apps + "/Loadout-Bay/loadout-bay.elf";
        using var bay = new FakeLoadoutBay { Version = "0.12.0" };
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps]);
        Put(bay, "Loadout-Bay", "Loadout Bay for PS2", "loadout-bay.elf", FakeLoadoutBay.BayElf("0.11.2"));
        var info = BayConsoleInfo.Parse("opl_partition=+OPL\nopl_free=4000000\n" + bayInfo);
        var hashes = new LoaderFileStore(Path.Combine(_root, "loadout.sqlite"));
        var cache = new ElfHashCache();
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        for (var again = 0; again < 2; again++)
        {
            Assert.Equal(version, (await PsApps.ReadAsync(client, info, hashes, CancellationToken.None, cache, savedBay: true)).Single().Version);
        }

        Assert.Equal(reads, bay.PathReads.Count(read => read.Path == Elf));

        // Only the Apps page asks.
        Assert.Null((await PsApps.ReadAsync(client, info, hashes, CancellationToken.None, cache)).Single().Version);

        // A file with two versions, or none, tells nothing.
        bay.PathFiles[Elf] = [.. FakeLoadoutBay.BayElf("0.11.2"), .. FakeLoadoutBay.BayElf("0.12.0")];
        Assert.Equal(reads == 0 ? version : null, (await PsApps.ReadAsync(client, info, hashes, CancellationToken.None, cache, savedBay: true)).Single().Version);
    }

    private static void Put(FakeLoadoutBay bay, string folder, string title, string boot, byte[]? elf)
    {
        bay.PathFolders.Add(Apps + "/" + folder);
        bay.PathFiles[Apps + "/" + folder + "/title.cfg"] = Encoding.ASCII.GetBytes("title=" + title + "\nboot=" + boot + "\n");
        if (elf is not null)
        {
            bay.PathFiles[Apps + "/" + folder + "/" + boot] = elf;
        }
    }

    [Fact]
    public async Task TheAppsInOplsFolderAreReadWithTheirVersionsAndTheLaunchersThatStartThem()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps]);
        var wle = AppFixtures.Elf(4000, 20);
        var opl = AppFixtures.Elf(6000, 21);
        Put(bay, "wLaunchELF", "wLaunchELF", "BOOT.ELF", wle);
        Put(bay, "OPL", "Open PS2 Loader", "OPNPS2LD.ELF", opl);
        bay.PathFiles[Apps + "/OPL/OPNPS2LD.ELF.bak"] = AppFixtures.Elf(5000, 22);
        Put(bay, "Loadout-Bay", "Loadout Bay for PS2", "loadout-bay.elf", AppFixtures.Elf(3000, 23));
        Put(bay, "NHDDL", "NHDDL", "nhddl.elf", AppFixtures.Elf(2000, 24));
        bay.PathFolders.UnionWith([Apps + "/NHDDL/neutrino", Apps + "/NHDDL/neutrino/modules"]);
        bay.PathFiles[Apps + "/NHDDL/neutrino/modules/x.irx"] = new byte[700];
        Put(bay, "Broken", "Broken", "GONE.ELF", null);
        bay.PathFolders.Add(Apps + "/NoTitle");
        bay.PathFiles[Apps + "/NoTitle/BOOT.ELF"] = AppFixtures.Elf(1000, 25);
        bay.PathFiles[Apps + "/readme.txt"] = [1];
        var info = BayConsoleInfo.Parse(
            "opl_partition=+OPL\nopl_free=4000000\napa_jail=0\nlauncher=fmcb|hdd0:__sysconf/FMCB/FREEHDB.CNF\n"
            + "launcher=ps2bbl|mc0:/SYS-CONF/PS2BBL.INI\nlaunch=hdd0:+opl/apps/OPL/OPNPS2LD.ELF\n");
        var hashes = new LoaderFileStore(Path.Combine(_root, "loadout.sqlite"));
        hashes.Remember(AppFixtures.Sha256(wle), "wlaunchelf", "2026-11-17");
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var apps = await PsApps.ReadAsync(client, info, hashes, CancellationToken.None);

        Assert.Equal(["Broken", "Loadout Bay for PS2", "NHDDL", "Open PS2 Loader", "wLaunchELF"], apps.Select(app => app.Title));
        var wLaunchElf = apps.Single(app => app.Folder == "wLaunchELF");
        Assert.Same(KnownApps.WLaunchElf, wLaunchElf.Known);
        Assert.Equal("2026-11-17", wLaunchElf.Version);
        Assert.Equal(AppFixtures.Sha256(wle), wLaunchElf.Sha256);
        Assert.Equal(4000 + "title=wLaunchELF\nboot=BOOT.ELF\n".Length, wLaunchElf.Size);
        Assert.Equal(Apps + "/wLaunchELF", wLaunchElf.Path);
        Assert.Equal(Apps + "/wLaunchELF/BOOT.ELF", wLaunchElf.ElfPath);
        Assert.False(wLaunchElf.HasBackup);
        Assert.Empty(wLaunchElf.StartedBy);
        Assert.Equal(AppKnownBy.Hash, wLaunchElf.KnownBy);
        Assert.True(wLaunchElf.CanRemove);
        Assert.False(wLaunchElf.IsRemoved);

        var launchers = apps.Single(app => app.Folder == "OPL");
        Assert.Same(KnownApps.Opl12Beta, launchers.Known);
        Assert.Equal(AppKnownBy.ElfName, launchers.KnownBy);
        Assert.Null(launchers.Version);
        Assert.True(launchers.HasBackup);
        // A Loadout Bay before 0.12.0-dev.43 doesn't tell which launcher's settings name the ELF: every launcher counts.
        Assert.Equal(
            [new AppLauncher("fmcb", "hdd0:__sysconf/FMCB/FREEHDB.CNF", true), new AppLauncher("ps2bbl", "mc0:/SYS-CONF/PS2BBL.INI", true)],
            launchers.StartedBy);
        Assert.True(launchers.StartedByGuessed);
        Assert.False(launchers.CanRemove);
        Assert.Contains(new PsAppFile(Apps + "/OPL/OPNPS2LD.ELF.bak", 5000), launchers.Files);

        var loadoutBay = apps.Single(app => app.Folder == "Loadout-Bay");
        Assert.True(loadoutBay.IsLoadoutBay);
        Assert.Null(loadoutBay.Known);
        Assert.Equal(AppKnownBy.NotKnown, loadoutBay.KnownBy);
        Assert.False(loadoutBay.CanRemove);

        var nhddl = apps.Single(app => app.Folder == "NHDDL");
        Assert.Same(KnownApps.Nhddl, nhddl.Known);
        Assert.Equal(AppKnownBy.Folder, nhddl.KnownBy);
        Assert.Contains(new PsAppFile(Apps + "/NHDDL/neutrino/modules/x.irx", 700), nhddl.Files);

        var broken = apps.Single(app => app.Folder == "Broken");
        Assert.Null(broken.Sha256);
        Assert.Null(broken.Known);
        Assert.Equal(AppKnownBy.NotKnown, broken.KnownBy);
    }

    [Fact]
    public async Task OnlyAnElfKnownByItsSha256HasAVersion()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps]);
        var byFolder = AppFixtures.Elf(4000, 26);
        var byHash = AppFixtures.Elf(4000, 27);
        var otherFile = AppFixtures.Elf(4000, 28);
        Put(bay, "OPL-1.1", "OPL 1.1", "OPNPS2LD.ELF", byFolder);
        Put(bay, "OPL-1.2-beta", "OPL", "OPNPS2LD.ELF", byHash);
        Put(bay, "Mine", "Mine", "OPNPS2LD.ELF", otherFile);
        var hashes = new LoaderFileStore(Path.Combine(_root, "loadout.sqlite"));
        hashes.Remember(AppFixtures.Sha256(byHash), "opl-1.1", "1.1.0");
        hashes.Remember(AppFixtures.Sha256(otherFile), "neutrino", "1.8.0");
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var apps = await PsApps.ReadAsync(client, BayConsoleInfo.Parse(bay.ConsoleInfo), hashes, CancellationToken.None);

        var folder = apps.Single(app => app.Folder == "OPL-1.1");
        Assert.Same(KnownApps.Opl11, folder.Known);
        Assert.Equal(AppKnownBy.Folder, folder.KnownBy);
        Assert.Null(folder.Version);
        var hash = apps.Single(app => app.Folder == "OPL-1.2-beta");
        Assert.Same(KnownApps.Opl11, hash.Known);
        Assert.Equal(AppKnownBy.Hash, hash.KnownBy);
        Assert.Equal("1.1.0", hash.Version);
        var name = apps.Single(app => app.Folder == "Mine");
        Assert.Same(KnownApps.Opl12Beta, name.Known);
        Assert.Equal(AppKnownBy.ElfName, name.KnownBy);
        Assert.Null(name.Version);
    }

    [Fact]
    public void Opl11IsKnownByTheSha256OfItsElfThatLoadoutCarries()
    {
        Assert.Equal((KnownApps.Opl11, "1.1.0"), KnownApps.ForPinnedElf("DD6036A06A5C3EC6482625F2E4687AF76448FE46A1B58049C00EA35741499520"));
        Assert.Null(KnownApps.ForPinnedElf("869b51f2c9c442c79f9545a57d65ed1a28a47b19fb82ac7d307ad6cb30ddd4ed"));
        Assert.Null(KnownApps.ForPinnedElf(null));
    }

    [Fact]
    public async Task AFolderLeftWithOnlyItsElfsBackupIsListedAsARemovedApp()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps, Apps + "/OPL", Apps + "/SMS", Apps + "/Notes", Apps + "/NoTitle"]);
        bay.PathFiles[Apps + "/OPL/OPNPS2LD.ELF.bak"] = AppFixtures.Elf(5000, 29);
        bay.PathFiles[Apps + "/SMS/SMS.ELF.bak"] = AppFixtures.Elf(3000, 30);
        bay.PathFiles[Apps + "/SMS/readme.txt"] = new byte[100];
        bay.PathFiles[Apps + "/Notes/notes.txt.bak"] = new byte[100];
        bay.PathFiles[Apps + "/NoTitle/BOOT.ELF"] = AppFixtures.Elf(1000, 31);
        var info = BayConsoleInfo.Parse("opl_partition=+OPL\nopl_free=4000000\nlauncher=fmcb|hdd0:__sysconf/FMCB/FREEHDB.CNF\nlaunch=" + Apps + "/SMS/SMS.ELF\n");
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var apps = await PsApps.ReadAsync(client, info, new LoaderFileStore(Path.Combine(_root, "loadout.sqlite")), CancellationToken.None);

        Assert.Equal(["Open PS2 Loader", "SMS"], apps.Select(app => app.Title));
        var opl = apps[0];
        Assert.True(opl.IsRemoved);
        Assert.True(opl.HasBackup);
        Assert.Equal("OPNPS2LD.ELF", opl.Boot);
        Assert.Null(opl.Sha256);
        Assert.Null(opl.Version);
        Assert.Same(KnownApps.Opl12Beta, opl.Known);
        Assert.Equal(AppKnownBy.ElfName, opl.KnownBy);
        Assert.Equal(5000, opl.Size);
        Assert.True(opl.CanRemove);
        var sms = apps[1];
        // A launcher still names the ELF, so it stays the launcher's app, not a removed one.
        Assert.False(sms.IsRemoved);
        Assert.True(sms.LauncherOnly);
        Assert.Equal("SMS.ELF", sms.Boot);
        Assert.Null(sms.Known);
        Assert.Equal(3100, sms.Size);
        Assert.Equal([new AppLauncher("fmcb", "hdd0:__sysconf/FMCB/FREEHDB.CNF", true)], sms.StartedBy);
        Assert.True(sms.StartedByGuessed);
        Assert.False(sms.CanRemove);
    }

    // Free HDBoot's menu starts the OPL in APPS/OPL and HDLGameInstaller, neither with a title.cfg,
    // as their folders aren't in OPL's Apps tab; Loadout Bay is in OPL's Apps tab.
    private static FakeLoadoutBay LaunchersApps()
    {
        var bay = new FakeLoadoutBay
        {
            ConsoleInfo = "opl_partition=+OPL\nopl_free=4000000\napa_jail=0\nconfig_unparsed=0\nbay=hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf\n"
                + "launcher=fmcb|hdd0:__sysconf/FMCB/FREEHDB.CNF\n"
                + "launch=hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF\nlaunch=hdd0:+OPL/APPS/HDLGameInstaller/HDLGameInstaller.elf\nlaunch=hdd0:+OPL/APPS/Kelf/BOOT.KELF\n"
                + "launch=mass0:/WLE_ISR.ELF\n"
                + "launch_by=hdd0:__sysconf/FMCB/FREEHDB.CNF|hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF\n"
                + "launch_by=hdd0:__sysconf/FMCB/FREEHDB.CNF|hdd0:+OPL/APPS/HDLGameInstaller/HDLGameInstaller.elf\n"
                + "launch_by=hdd0:__sysconf/FMCB/FREEHDB.CNF|hdd0:+OPL/APPS/Kelf/BOOT.KELF\n"
                + "launch_by=hdd0:__sysconf/FMCB/FREEHDB.CNF|mass0:/WLE_ISR.ELF\n",
        };
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps, Apps + "/OPL", Apps + "/HDLGameInstaller", Apps + "/Stray", Apps + "/Kelf"]);
        bay.PathFiles[Apps + "/OPL/OPNPS2LD.ELF"] = AppFixtures.Elf(6000, 70);
        bay.PathFiles[Apps + "/HDLGameInstaller/HDLGameInstaller.elf"] = AppFixtures.Elf(5000, 71);
        Put(bay, "Loadout-Bay", "Loadout Bay for PS2", "loadout-bay.elf", AppFixtures.Elf(3000, 72));
        // No launcher starts it, and it has no title.cfg: OPL doesn't list it, and neither does Loadout.
        bay.PathFiles[Apps + "/Stray/BOOT.ELF"] = AppFixtures.Elf(1000, 73);
        // A launcher starts it, but it is no ELF Loadout could put another app in place of.
        bay.PathFiles[Apps + "/Kelf/BOOT.KELF"] = new byte[900];
        return bay;
    }

    [Fact]
    public async Task TheProgramsALaunchersMenuStartsFromAppsAreListedWithoutATitleCfg()
    {
        using var bay = LaunchersApps();
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var info = await client.GetConsoleInfoAsync();

        var apps = await PsApps.ReadAsync(client, info, new LoaderFileStore(Path.Combine(_root, "loadout.sqlite")), CancellationToken.None);

        Assert.Equal(["HDLGameInstaller", "Loadout Bay for PS2", "Open PS2 Loader"], apps.Select(app => app.Title));
        var freeHdb = new AppLauncher("fmcb", "hdd0:__sysconf/FMCB/FREEHDB.CNF", true);
        var opl = apps.Single(app => app.Folder == "OPL");
        Assert.True(opl.LauncherOnly);
        Assert.False(opl.IsRemoved);
        Assert.Equal("OPNPS2LD.ELF", opl.Boot);
        Assert.Equal(Apps + "/OPL/OPNPS2LD.ELF", opl.ElfPath);
        Assert.Same(KnownApps.Opl12Beta, opl.Known);
        Assert.Equal(AppKnownBy.ElfName, opl.KnownBy);
        Assert.Equal(AppFixtures.Sha256(bay.PathFiles[Apps + "/OPL/OPNPS2LD.ELF"]), opl.Sha256);
        Assert.Equal(6000, opl.Size);
        Assert.Equal([freeHdb], opl.StartedBy);
        Assert.False(opl.StartedByGuessed);
        Assert.False(opl.CanRemove);
        Assert.False(opl.HasBackup);
        var installer = apps.Single(app => app.Folder == "HDLGameInstaller");
        Assert.True(installer.LauncherOnly);
        Assert.Null(installer.Known);
        Assert.Equal("HDLGameInstaller.elf", installer.Boot);
        Assert.Equal([freeHdb], installer.StartedBy);
        Assert.False(apps.Single(app => app.IsLoadoutBay).LauncherOnly);

        // Free HDBoot's menu starts each, as its chip says; OPL's Apps tab lists only Loadout Bay.
        var scene = new AppsScene(apps, info, new BayEntryPlan(BayEntryState.InMenu, [new BayEntrySpot("Free HDBoot", "fmcb", "hdd0:__sysconf/FMCB/FREEHDB.CNF", true, null, string.Empty, false)], string.Empty), "0.12.0");
        var rows = AppsPage.Rows(scene);
        Assert.Equal(["Loadout Bay", "HDLGameInstaller", "Open PS2 Loader"], rows.Select(row => row.Title));
        Assert.All(rows, row => Assert.Equal("IN FREE HDBOOT'S MENU", row.Chip));
        Assert.Equal("Free HDBoot starts this HDLGameInstaller from its menu.", rows[1].Details);
        Assert.StartsWith("Free HDBoot starts this OPL from its menu. Its version isn't known. Update… puts OPL 1.2 beta, the newest build, in its place.", rows[2].Details, StringComparison.Ordinal);
        Assert.False(rows[1].CanRemove || rows[2].CanRemove);
        Assert.True(rows[2].CanUpdate);
        Assert.Equal(3, AppsPage.Count(scene));
        Assert.Equal(("3 apps on the PS2", false), AppsPage.Counted(apps));
    }

    // OPL was moved to +OPL2, and the menu still starts what is in +OPL: the copy in +OPL2 is the program it will start once Finish is done.
    [Fact]
    public async Task AProgramTheMenuStillStartsFromThePartitionOplLeftIsListedInTheNewOne()
    {
        using var bay = LaunchersApps();
        foreach (var folder in bay.PathFolders.Where(path => path.StartsWith("hdd0:+OPL", StringComparison.Ordinal)).ToList())
        {
            bay.PathFolders.Add(folder.Replace("+OPL", "+OPL2", StringComparison.Ordinal));
        }

        foreach (var path in bay.PathFiles.Keys.Where(path => path.StartsWith("hdd0:+OPL/", StringComparison.Ordinal)).ToList())
        {
            bay.PathFiles[path.Replace("+OPL", "+OPL2", StringComparison.Ordinal)] = bay.PathFiles[path];
        }

        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var info = BayConsoleInfo.Parse(bay.ConsoleInfo.Replace("opl_partition=+OPL\n", "opl_partition=+OPL2\nopl_left=+OPL|2027-01-04\n", StringComparison.Ordinal));
        Assert.Equal("+OPL2", info.OplPartition);

        var apps = await PsApps.ReadAsync(client, info, new LoaderFileStore(Path.Combine(_root, "loadout.sqlite")), CancellationToken.None);

        Assert.Equal(["HDLGameInstaller", "Loadout Bay for PS2", "Open PS2 Loader"], apps.Select(app => app.Title));
        var opl = apps.Single(app => app.Folder == "OPL");
        Assert.Equal((true, "hdd0:+OPL2/APPS/OPL/OPNPS2LD.ELF"), (opl.LauncherOnly, opl.ElfPath));

        // No menu starts this copy yet.
        Assert.Empty(opl.StartedBy);
    }

    [Fact]
    public async Task AnUpdatedLauncherOnlyAppWhoseLaunchTargetIsNotReportedIsNeitherListedNorRemoved()
    {
        using var bay = LaunchersApps();
        bay.ConsoleInfo = "opl_partition=+OPL\nopl_free=4000000\napa_jail=0\nconfig_unparsed=0\nbay=hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf\n";
        bay.PathFiles[Apps + "/OPL/OPNPS2LD.ELF.bak"] = AppFixtures.Elf(5500, 74);
        bay.PathFiles[Apps + "/OPL/loadout.cfg"] = Encoding.ASCII.GetBytes("x=1\n");
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var info = await client.GetConsoleInfoAsync();

        var apps = await PsApps.ReadAsync(client, info, new LoaderFileStore(Path.Combine(_root, "loadout.sqlite")), CancellationToken.None);

        Assert.DoesNotContain(apps, app => app.Folder == "OPL");
    }

    [Fact]
    public async Task ALaunchTargetWhoseElfIsMissingButWhoseBackupIsThereStaysLauncherOnly()
    {
        using var bay = LaunchersApps();
        bay.PathFiles[Apps + "/OPL/OPNPS2LD.ELF.bak"] = bay.PathFiles[Apps + "/OPL/OPNPS2LD.ELF"];
        bay.PathFiles.Remove(Apps + "/OPL/OPNPS2LD.ELF");
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var info = await client.GetConsoleInfoAsync();

        var apps = await PsApps.ReadAsync(client, info, new LoaderFileStore(Path.Combine(_root, "loadout.sqlite")), CancellationToken.None);

        var opl = apps.Single(app => app.Folder == "OPL");
        Assert.True(opl.LauncherOnly);
        Assert.False(opl.IsRemoved);
        Assert.True(opl.HasBackup);
        Assert.Equal("OPNPS2LD.ELF", opl.Boot);
        Assert.Null(opl.Sha256);
        Assert.True(opl.StartedBy.Count > 0);
    }

    [Fact]
    public async Task WithALoadoutBayThatDoesntTellWhichSettingsNameAFileEveryFileALauncherStartsCounts()
    {
        using var bay = LaunchersApps();
        bay.ConsoleInfo = "opl_partition=+OPL\nopl_free=4000000\napa_jail=0\nlauncher=fmcb|hdd0:__sysconf/FMCB/FREEHDB.CNF\n"
            + "launch=hdd0:+opl/apps/opl/opnps2ld.elf\n";
        bay.PathFiles[Apps + "/OPL/OPNPS2LD.ELF.bak"] = AppFixtures.Elf(5500, 74);
        bay.PathFiles[Apps + "/OPL/loadout.cfg"] = Encoding.ASCII.GetBytes(AppFollow.Write(
            new AppFollowRecord("ps2homebrew/Open-PS2-Loader", FollowMode.Every, "latest", DateTimeOffset.Parse("2026-11-26T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture), "OPNPS2LD.ELF", string.Empty, 6000, AppFixtures.Sha256(bay.PathFiles[Apps + "/OPL/OPNPS2LD.ELF"])) { AppId = "opl-1.2-beta" }));
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var info = await client.GetConsoleInfoAsync();

        var apps = await PsApps.ReadAsync(client, info, new LoaderFileStore(Path.Combine(_root, "loadout.sqlite")), CancellationToken.None);

        // Only the OPL is a file a launcher starts now; HDLGameInstaller's folder is like any other without a title.cfg.
        Assert.Equal(["Loadout Bay for PS2", "Open PS2 Loader"], apps.Select(app => app.Title));
        var opl = apps.Single(app => app.Folder == "OPL");
        // Updated once: its previous version is kept, and it is still the launcher's OPL, not a removed app.
        Assert.True(opl.LauncherOnly);
        Assert.False(opl.IsRemoved);
        Assert.True(opl.HasBackup);
        Assert.True(opl.StartedByGuessed);
        Assert.Equal((AppKnownBy.Hash, "2026-11-26"), (opl.KnownBy, opl.Version));
        Assert.Equal(("Only Loadout Bay is in OPL's Apps tab", true), AppsPage.Counted([.. apps.Where(app => app.IsLoadoutBay)]));
        Assert.Equal(("2 apps on the PS2", false), AppsPage.Counted(apps));
    }

    [Fact]
    public async Task OnlyTheLaunchersWhoseSettingsNameAnAppsElfStartIt()
    {
        using var bay = new FakeLoadoutBay
        {
            ConsoleInfo = "opl_partition=+OPL\nopl_free=4000000\napa_jail=0\nconfig_unparsed=0\nbay=hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf\n"
                + "launcher=fmcb|hdd0:__sysconf/FMCB/FREEHDB.CNF\nlauncher=fmcb|mc0:/SYS-CONF/FREEMCB.CNF\n"
                + "launch=hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF\nlaunch=mc0:/BOOT/BOOT.ELF\n"
                + "launch_by=hdd0:__sysconf/FMCB/FREEHDB.CNF|hdd0:+OPL/APPS/OPL/opnps2ld.elf\n"
                + "launch_by=mc0:/SYS-CONF/FREEMCB.CNF|mc0:/BOOT/BOOT.ELF\n",
        };
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps]);
        Put(bay, "OPL", "Open PS2 Loader", "OPNPS2LD.ELF", AppFixtures.Elf(6000, 40));
        Put(bay, "wLaunchELF", "wLaunchELF", "BOOT.ELF", AppFixtures.Elf(4000, 41));
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var info = await client.GetConsoleInfoAsync();

        var apps = await PsApps.ReadAsync(client, info, new LoaderFileStore(Path.Combine(_root, "loadout.sqlite")), CancellationToken.None);

        // Free HDBoot's settings name OPL; FreeMcBoot's on the card name only the card's BOOT.ELF.
        var opl = apps.Single(app => app.Folder == "OPL");
        Assert.Equal([new AppLauncher("fmcb", "hdd0:__sysconf/FMCB/FREEHDB.CNF", true)], opl.StartedBy);
        Assert.False(opl.StartedByGuessed);
        Assert.False(opl.CanRemove);
        var wLaunchElf = apps.Single(app => app.Folder == "wLaunchELF");
        Assert.Empty(wLaunchElf.StartedBy);
        Assert.False(wLaunchElf.StartedByGuessed);
        Assert.True(wLaunchElf.CanRemove);
    }

    [Fact]
    public async Task AnAppNamedOnlyBySettingsItsLauncherDoesntReadStillCountsAsStarted()
    {
        // PS2BBL reads its file on the hard disk before the card's PS2BBL.INI, which names SMS. The guard asks a yes for
        // SMS anyway, so it isn't removed, and it is replaced only once Loadout Bay can be started without OPL.
        using var bay = new FakeLoadoutBay
        {
            ConsoleInfo = "opl_partition=+OPL\nopl_free=4000000\napa_jail=0\nconfig_unparsed=0\nbay=\n"
                + "launcher=ps2bbl|hdd0:__sysconf/PS2BBL/CONFIG.INI\nlauncher=ps2bbl|mc0:/SYS-CONF/PS2BBL.INI\n"
                + "launch=" + Apps + "/SMS/SMS.ELF\n"
                + "launch_by=mc0:/SYS-CONF/PS2BBL.INI|" + Apps + "/SMS/SMS.ELF\n",
        };
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps]);
        Put(bay, "SMS", "SMS", "SMS.ELF", AppFixtures.Elf(3000, 42));
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var info = await client.GetConsoleInfoAsync();

        var apps = await PsApps.ReadAsync(client, info, new LoaderFileStore(Path.Combine(_root, "loadout.sqlite")), CancellationToken.None);

        var sms = Assert.Single(apps);
        Assert.Equal([new AppLauncher("ps2bbl", "mc0:/SYS-CONF/PS2BBL.INI", false)], sms.StartedBy);
        Assert.False(sms.StartedByGuessed);
        Assert.False(sms.CanRemove);
        var plan = AppInstaller.Plan(apps, info, null, "SMS", 300_000, bayHasLauncherEntry: false, folder: "SMS");
        Assert.Equal(AppPlanKind.NeedsBayEntry, plan.Kind);
    }

    [Theory]
    [InlineData("+OPL", "", BayPlace.Unknown)]
    [InlineData("+OPL", "bay=\n", BayPlace.Unknown)]
    [InlineData("+OPL", "bay=cdrom0:/LOADOUT.ELF\n", BayPlace.Unknown)]
    [InlineData("+OPL", "bay=hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf\n", BayPlace.HardDisk)]
    [InlineData("+OPL", "bay=hdd0:+opl/apps/loadout-bay/LOADOUT-BAY.ELF\n", BayPlace.HardDisk)]
    [InlineData("OPLX", "bay=hdd0:OPLX/OPL/APPS/Loadout-Bay/loadout-bay.elf\n", BayPlace.HardDisk)]
    [InlineData("OPLX", "bay=hdd0:OPLX/APPS/Loadout-Bay/loadout-bay.elf\n", BayPlace.HardDiskElsewhere)]
    [InlineData("+OPL", "bay=hdd0:+OPL/APPS/Loadout-Bay/old/loadout-bay.elf\n", BayPlace.HardDiskElsewhere)]
    [InlineData("+OPL", "bay=hdd0:__common/loadout-bay.elf\n", BayPlace.HardDiskElsewhere)]
    [InlineData("", "bay=hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf\n", BayPlace.HardDiskElsewhere)]
    [InlineData("+OPL", "bay=mass0:/loadout-bay.elf\n", BayPlace.UsbStick)]
    [InlineData("+OPL", "bay=mc1:/APPS/loadout-bay.elf\n", BayPlace.MemoryCard)]
    public async Task WhereLoadoutBayRunsIsToldByTheFileItWasStartedFrom(string partition, string bayLine, BayPlace expected)
    {
        using var bay = new FakeLoadoutBay { ConsoleInfo = "opl_partition=" + partition + "\nopl_free=4000000\napa_jail=0\nconfig_unparsed=0\n" + bayLine };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        Assert.Equal(expected, PsApps.WhereBayRuns(await client.GetConsoleInfoAsync()));
    }

    [Fact]
    public async Task AnElfWhoseSizeAndTimeDidntChangeIsNotReadAgain()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps]);
        var wle = AppFixtures.Elf(4000, 60);
        Put(bay, "wLaunchELF", "wLaunchELF", "BOOT.ELF", wle);
        var hashes = new LoaderFileStore(Path.Combine(_root, "loadout.sqlite"));
        var info = BayConsoleInfo.Parse(bay.ConsoleInfo);
        var cache = new ElfHashCache();
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        int Reads() => bay.Commands.Count(command => command == BayWire.CommandPathRead);

        var first = await PsApps.ReadAsync(client, info, hashes, CancellationToken.None, cache);
        var afterFirst = Reads();
        var second = await PsApps.ReadAsync(client, info, hashes, CancellationToken.None, cache);
        var afterSecond = Reads();

        Assert.Equal(AppFixtures.Sha256(wle), second.Single().Sha256);
        Assert.Equal(first.Single().Sha256, second.Single().Sha256);
        // Only title.cfg is read again.
        Assert.Equal(1, afterSecond - afterFirst);

        var other = AppFixtures.Elf(4100, 61);
        bay.PathFiles[Apps + "/wLaunchELF/BOOT.ELF"] = other;
        var third = await PsApps.ReadAsync(client, info, hashes, CancellationToken.None, cache);
        Assert.Equal(AppFixtures.Sha256(other), third.Single().Sha256);
        Assert.Equal(2, Reads() - afterSecond);
    }

    [Fact]
    public async Task AnElfLoadoutJustWroteIsNotReadBackWhileItsSizeMatches()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps]);
        var sent = AppFixtures.Elf(4000, 62);
        Put(bay, "SMS", "SMS", "SMS.ELF", sent);
        var hashes = new LoaderFileStore(Path.Combine(_root, "loadout.sqlite"));
        var info = BayConsoleInfo.Parse(bay.ConsoleInfo);
        var cache = new ElfHashCache();
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        int Reads() => bay.Commands.Count(command => command == BayWire.CommandPathRead);

        cache.Written(Apps + "/SMS/SMS.ELF", sent);
        var first = await PsApps.ReadAsync(client, info, hashes, CancellationToken.None, cache);
        Assert.Equal(AppFixtures.Sha256(sent), first.Single().Sha256);
        // Only title.cfg is read; the next read keeps it by its size and time.
        Assert.Equal(1, Reads());
        await PsApps.ReadAsync(client, info, hashes, CancellationToken.None, cache);
        Assert.Equal(2, Reads());

        // A file of another size than the one written is read.
        var replaced = AppFixtures.Elf(4100, 63);
        cache.Written(Apps + "/SMS/SMS.ELF", sent);
        bay.PathFiles[Apps + "/SMS/SMS.ELF"] = replaced;
        var third = await PsApps.ReadAsync(client, info, hashes, CancellationToken.None, cache);
        Assert.Equal(AppFixtures.Sha256(replaced), third.Single().Sha256);
        Assert.Equal(4, Reads());
    }

    [Fact]
    public async Task AnOplsFileIsReadForTheVersionInsideItOnceWhileItsSizeAndTimeDontChange()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps]);
        var opl = OplElfTests.Fixture("beta-2169-old-packer.elf");
        Put(bay, "OPL", "Open PS2 Loader", "OPNPS2LD.ELF", opl);
        // An app that is OPL neither by its name nor by its SHA-256 is read for the version inside it too.
        Put(bay, "SMS", "SMS", "SMS.ELF", opl);
        var hashes = new LoaderFileStore(Path.Combine(_root, "loadout.sqlite"));
        var info = BayConsoleInfo.Parse(bay.ConsoleInfo);
        var cache = new ElfHashCache();
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        int Reads() => bay.Commands.Count(command => command == BayWire.CommandPathRead);

        var first = await PsApps.ReadAsync(client, info, hashes, CancellationToken.None, cache);
        var app = first.Single(found => found.Folder == "OPL");
        Assert.Equal(new OplElfFacts("v1.2.0-Beta-2169-5a3ef8a", false, true), app.ElfFacts);
        // Its version stays the one Loadout knows by its SHA-256: none here.
        Assert.Equal((KnownApps.Opl12Beta, AppKnownBy.ElfName, (string?)null), (app.Known, app.KnownBy, app.Version));
        Assert.Equal(app.ElfFacts, first.Single(found => found.Folder == "SMS").ElfFacts);

        var afterFirst = Reads();
        var second = await PsApps.ReadAsync(client, info, hashes, CancellationToken.None, cache);
        Assert.Equal(app.ElfFacts, second.Single(found => found.Folder == "OPL").ElfFacts);
        // Only the title.cfg files are read again.
        Assert.Equal(2, Reads() - afterFirst);
    }

    [Fact]
    public async Task AnOplLoadoutJustWroteKeepsTheVersionInsideItsFile()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps]);
        var opl = OplElfTests.Fixture("beta-2271.elf");
        Put(bay, "OPL-1.2-beta", "OPL 1.2 beta", "OPNPS2LD.ELF", opl);
        // Where neither its folder's nor its file's name is OPL's, the file written is looked into all the same.
        Put(bay, "Beta", "Beta", "BETA.ELF", opl);
        var hashes = new LoaderFileStore(Path.Combine(_root, "loadout.sqlite"));
        hashes.Remember(AppFixtures.Sha256(opl), KnownApps.Opl12Beta.Id, "2026-11-26");
        var info = BayConsoleInfo.Parse(bay.ConsoleInfo);
        var cache = new ElfHashCache();
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        int Reads() => bay.Commands.Count(command => command == BayWire.CommandPathRead);

        cache.Written(Apps + "/OPL-1.2-beta/OPNPS2LD.ELF", opl);
        cache.Written(Apps + "/Beta/BETA.ELF", opl);
        var apps = await PsApps.ReadAsync(client, info, hashes, CancellationToken.None, cache);

        Assert.All(apps, found => Assert.Equal(new OplElfFacts("v1.2.0-Beta-2271-b3a2199", true, true), found.ElfFacts));
        Assert.All(apps, found => Assert.Equal((AppKnownBy.Hash, "2026-11-26"), (found.KnownBy, found.Version)));
        // Only the two title.cfg files.
        Assert.Equal(2, Reads());
    }

    [Fact]
    public async Task AnOplUnderANameOfTheOwnersChoiceIsToldByTheVersionInsideItsFile()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps]);
        // As Add an app → From a file… stores them: APPS/<name>/BOOT.ELF, known neither by name nor by SHA-256.
        Put(bay, "MyLoader", "MyLoader", "BOOT.ELF", OplElfTests.Fixture("beta-2271.elf"));
        Put(bay, "MyLoader2", "MyLoader2", "BOOT.ELF", OplElfTests.Fixture("beta-2169-old-packer.elf"));
        Put(bay, "Other", "Other", "BOOT.ELF", OplElfTests.Fixture("no-version.elf"));
        var hashes = new LoaderFileStore(Path.Combine(_root, "loadout.sqlite"));
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var apps = await PsApps.ReadAsync(client, BayConsoleInfo.Parse(bay.ConsoleInfo), hashes, CancellationToken.None, new ElfHashCache());

        var mine = apps.Single(app => app.Folder == "MyLoader");
        Assert.Null(mine.Known);
        Assert.Equal("1.2 beta 2271", AppsPage.VersionText(mine));
        Assert.Equal("1.2 beta 2169", AppsPage.VersionText(apps.Single(app => app.Folder == "MyLoader2")));
        var other = apps.Single(app => app.Folder == "Other");
        Assert.Null(other.ElfFacts);
        Assert.Equal("Not known", AppsPage.VersionText(other));

        // PS2 Setup counts both: its summary, the note at HDD (GPT/MBR), and Default Menu's numbering, which both share.
        var snapshot = Loadout.Setup.SetupScenes.Snapshot() with { Apps = apps };
        var builds = Loadout.Setup.OplBuilds.Of(snapshot);
        Assert.Equal("OPL 1.2 beta 2271 + 1.2 beta 2169", builds.Summary);
        Assert.False(builds.AnyUnknown);
        Assert.Equal(Loadout.Setup.OplNumbering.New, builds.Numbering);
        Assert.False(builds.KnowsBdmHdd);
        var form = Loadout.Setup.OplForm.From(
            Loadout.Setup.SetupScenes.Snapshot(Loadout.Setup.SetupScenes.FileOf("mc0:/OPL/conf_opl.cfg", "usb_mode=2\r\n")) with { Apps = apps });
        Assert.Equal("OPL 1.2 beta 2169 doesn't have HDD (GPT/MBR), so Loadout leaves it as it is.", form.BdmHdd.Note);
        // Alone, 2271 numbers Default Menu the new way and has HDD (GPT/MBR).
        var alone = Loadout.Setup.OplBuilds.Of(snapshot with { Apps = [mine] });
        Assert.Equal((Loadout.Setup.OplNumbering.New, true), (alone.Numbering, alone.KnowsBdmHdd));
    }

    [Fact]
    public async Task TwoOplsUnderNamesOfTheOwnersChoiceThatNumberDefaultMenuDifferentlyGetOnlyTheChoicesBothShare()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps]);
        // An OPL 1.1 and an OPL 1.2 beta 2271, both as Add an app → From a file… stores them.
        Put(bay, "A", "A", "BOOT.ELF", OplElfTests.Fixture("v1.1.0-two-sections.elf"));
        Put(bay, "B", "B", "BOOT.ELF", OplElfTests.Fixture("beta-2271.elf"));
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var apps = await PsApps.ReadAsync(
            client, BayConsoleInfo.Parse(bay.ConsoleInfo), new LoaderFileStore(Path.Combine(_root, "loadout.sqlite")), CancellationToken.None, new ElfHashCache());

        // Both are OPLs Loadout knows, which number Default Menu differently, so a save never writes the new numbering
        // that OPL 1.1 would read as another page: Default Menu offers only the two pages both number alike, and says why.
        var builds = Loadout.Setup.OplBuilds.Of(Loadout.Setup.SetupScenes.Snapshot() with { Apps = apps });
        Assert.False(builds.AnyUnknown);
        Assert.Equal(Loadout.Setup.OplNumbering.Mixed, builds.Numbering);
        var form = Loadout.Setup.OplForm.From(
            Loadout.Setup.SetupScenes.Snapshot(Loadout.Setup.SetupScenes.FileOf("mc0:/OPL/conf_opl.cfg", "usb_mode=2\r\napp_mode=1\r\n")) with { Apps = apps });
        Assert.Equal([Loadout.Setup.OplMenu.BdmGames, Loadout.Setup.OplMenu.Apps], form.MenuChoices);
        Assert.Equal(
            "OPL 1.1 and OPL 1.2 beta 2271 number ETH Games and HDD Games differently, so only these two can be chosen for both.",
            form.DefaultMenu.Note);
    }

    [Fact]
    public async Task AnElfWithAVersionTextLoadoutDoesntKnowCountsAsAnOplItDoesntKnow()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps]);
        Put(bay, "Daily", "Daily", "BOOT.ELF", OplElfTests.Fixture("daily-DB-2203.elf"));
        Put(bay, "MyLoader", "MyLoader", "BOOT.ELF", OplElfTests.Fixture("beta-2271.elf"));
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var apps = await PsApps.ReadAsync(
            client, BayConsoleInfo.Parse(bay.ConsoleInfo), new LoaderFileStore(Path.Combine(_root, "loadout.sqlite")), CancellationToken.None);

        var builds = Loadout.Setup.OplBuilds.Of(Loadout.Setup.SetupScenes.Snapshot() with { Apps = apps });
        Assert.True(builds.AnyUnknown);
        Assert.Equal("OPL 1.2 beta 2271", builds.Summary);
        Assert.Equal(Loadout.Setup.OplNumbering.Mixed, builds.Numbering);
    }

    [Fact]
    public void AnyElfWrittenIsLookedIntoForTheVersionInsideIt()
    {
        var cache = new ElfHashCache();
        var opl = OplElfTests.Fixture("beta-2271.elf");

        cache.Written(Apps + "/MyLoader/BOOT.ELF", opl);

        Assert.True(cache.TryRead(Apps + "/MyLoader/BOOT.ELF", opl.LongLength, null, out var read));
        Assert.Equal(new OplElfFacts("v1.2.0-Beta-2271-b3a2199", true, true), read.Facts);
    }

    [Fact]
    public async Task WithoutAnAppsFolderThereAreNoApps()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.Add("hdd0:+OPL");
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var apps = await PsApps.ReadAsync(
            client, BayConsoleInfo.Parse(bay.ConsoleInfo), new LoaderFileStore(Path.Combine(_root, "loadout.sqlite")), CancellationToken.None);

        Assert.Empty(apps);
    }

    [Theory]
    [InlineData("+OPL", "hdd0:+OPL/APPS")]
    [InlineData("__common", "hdd0:__common/OPL/APPS")]
    public void OplKeepsItsAppsAtThePartitionsRootOnlyInOneNamedWithAPlus(string partition, string apps) =>
        Assert.Equal(apps, PsApps.AppsFolder(BayConsoleInfo.Parse("opl_partition=" + partition + "\n")));

    [Fact]
    public void WithoutOplsPartitionThereIsNoAppsFolder()
    {
        // A refusal in the user's words alone, which the Apps page shows: never .NET's " (Parameter 'info')".
        var refused = Assert.Throws<AppRefusedException>(() => PsApps.AppsFolder(BayConsoleInfo.Parse("opl_partition=\n")));
        Assert.Equal("Apps go into OPL's Apps tab on the PS2's hard disk, and Loadout Bay doesn't see a hard disk with OPL's partition.", refused.Reason);
        Assert.Equal(refused.Reason, refused.Message);
        Assert.False(refused.NeedsBayEntry);
    }

    [Fact]
    public void LoadoutRemembersWhichVersionEachFileItDownloadedIs()
    {
        var store = new LoaderFileStore(Path.Combine(_root, "loadout.sqlite"));

        store.Remember("ABCDEF", "wlaunchelf", "2026-11-17");
        store.Remember("012345", "nhddl", Loadout.Drives.LoaderVersion.Parse("v1.2.2")!);

        Assert.Equal(("wlaunchelf", "2026-11-17"), store.Find("abcdef"));
        Assert.Equal(("nhddl", "1.2.2"), store.Find("012345"));
        Assert.Null(store.Find("fedcba"));
        Assert.Null(store.VersionOf("abcdef"));
    }
}
