using System.IO.Compression;
using System.Text;
using Loadout.Bay;
using Loadout.Drives;
using Loadout.Persistence;

namespace Loadout.Apps;

public sealed class AppInstallerTests : IDisposable
{
    private const string Apps = "hdd0:+OPL/APPS";

    private const string OplElf = Apps + "/OPL/OPNPS2LD.ELF";

    private const string WleElf = Apps + "/wLaunchELF/BOOT.ELF";

    private const string Unparsed = "Loadout couldn't read the launcher's settings, so this file might start the PS2.";

    private static readonly BayConsoleInfo Info = Console(66_756_608);

    // A console where no launcher's settings name an app, as when Loadout Bay couldn't read them.
    private static readonly BayConsoleInfo NoLaunchers = BayConsoleInfo.Parse("opl_partition=+OPL\nopl_free=66756608\napa_jail=0\n");

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-appinstaller-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    private static BayConsoleInfo Console(long free) => BayConsoleInfo.Parse(
        "romver=0160EC20020319\nhdd_boot=unknown\nopl_partition=+OPL\nopl_free=" + free + "\napa_jail=0\n"
        + "launcher=fmcb|hdd0:__sysconf/FMCB/FREEHDB.CNF\nlaunch=" + OplElf + "\n");

    // The OPL Free HDBoot starts, in APPS/OPL, with a backup of 1.3 MB.
    private static PsApp LaunchersOpl() =>
        new("OPL", "Open PS2 Loader", "OPNPS2LD.ELF", 2_664_436, new string('a', 64), KnownApps.Opl12Beta, null, true, false,
            [new AppLauncher("fmcb", "hdd0:__sysconf/FMCB/FREEHDB.CNF", true)])
        {
            Path = Apps + "/OPL",
            Files = [new(OplElf, 1_364_436), new(OplElf + ".bak", 1_300_000)],
        };

    // The same OPL with a backup of 1.3 MB.
    private static PsApp OrdinaryOplWithBackup() =>
        OrdinaryOpl() with { Size = 2_664_436, HasBackup = true, Files = [new(OplElf, 1_364_436), new(OplElf + ".bak", 1_300_000)] };

    // wLaunchELF, which no launcher starts, with a backup of 0.5 MB.
    private static PsApp WLaunchElfWithBackup() =>
        new("wLaunchELF", "wLaunchELF", "BOOT.ELF", 999_620, new string('d', 64), KnownApps.WLaunchElf, null, true, false, [])
        {
            Path = Apps + "/wLaunchELF",
            Files = [new(WleElf, 499_808), new(WleElf + ".bak", 499_812)],
        };

    // An OPL in APPS/OPL that no launcher's settings name.
    private static PsApp OrdinaryOpl() =>
        new("OPL", "Open PS2 Loader", "OPNPS2LD.ELF", 1_364_436, new string('c', 64), KnownApps.Opl12Beta, null, false, false, [])
        {
            Path = Apps + "/OPL",
            Files = [new(OplElf, 1_364_436)],
        };

    private static void PutOpl(FakeLoadoutBay bay, byte[] elf)
    {
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps, Apps + "/OPL"]);
        bay.PathFiles[OplElf] = elf;
        bay.PathFiles[Apps + "/OPL/title.cfg"] = Encoding.ASCII.GetBytes("title=Open PS2 Loader\nboot=OPNPS2LD.ELF\n");
    }

    // A guard that wants a yes for every ELF, as Loadout Bay's does where it couldn't read a launcher's settings.
    private static (int Status, string Reason) EveryElfWantsAYes(string path, bool confirmed) =>
        path.EndsWith(".elf", StringComparison.OrdinalIgnoreCase) && !confirmed ? (BayWire.StatusCancelled, Unparsed) : (0, string.Empty);

    private static bool Changes(uint command) =>
        command is BayWire.CommandPathWrite or BayWire.CommandPathCommit or BayWire.CommandPathMkdir or BayWire.CommandPathDelete or BayWire.CommandPathRename;

    private static PsApp LoadoutBay(long elf, long backup) =>
        new("Loadout-Bay", "Loadout Bay for PS2", "loadout-bay.elf", elf + backup, null, null, null, backup > 0, true, [])
        {
            Path = Apps + "/Loadout-Bay",
            Files = backup > 0
                ? [new(Apps + "/Loadout-Bay/loadout-bay.elf", elf), new(Apps + "/Loadout-Bay/loadout-bay.elf.bak", backup)]
                : [new(Apps + "/Loadout-Bay/loadout-bay.elf", elf)],
        };

    [Fact]
    public void ANewAppThatFitsGoesIntoItsOwnFolder()
    {
        var plan = AppInstaller.Plan([LaunchersOpl()], Info, KnownApps.WLaunchElf, "wLaunchELF", 499_812, bayHasLauncherEntry: false);

        Assert.Equal("wLaunchELF", plan.Folder);
        Assert.Equal(Apps + "/wLaunchELF", plan.Path);
        Assert.Equal("BOOT.ELF", plan.ElfName);
        Assert.Equal(AppPlanKind.Install, plan.Kind);
        Assert.False(plan.Replaces);
        Assert.Equal(BayPathClass.Free, plan.Class);
        Assert.Equal(string.Empty, plan.Reason);
        Assert.True(plan.Fits);
        Assert.InRange(plan.Needed, 499_812 + 1, 499_812 + (256 * 1024));
        Assert.Equal(66_756_608, plan.Free);
        Assert.Empty(plan.BackupsThatWouldFit);
    }

    [Fact]
    public void WhenItDoesntFitTheBackupsWhoseRemovalWouldMakeRoomAreNamed()
    {
        var plan = AppInstaller.Plan([OrdinaryOplWithBackup()], Console(400_000), KnownApps.WLaunchElf, "wLaunchELF", 500_000, bayHasLauncherEntry: false);

        Assert.False(plan.Fits);
        Assert.True(plan.Needed > 500_000);
        Assert.Equal([OplElf + ".bak"], plan.BackupsThatWouldFit);
    }

    [Fact]
    public void ThePreviousVersionOfAnAppALauncherStartsIsNeverOfferedToMakeRoom()
    {
        // It is the way back an update of that app promised; a launcher's settings Loadout Bay reads after another's
        // count too.
        var shadowed = LaunchersOpl() with { StartedBy = [new AppLauncher("ps2bbl", "mc1:/SYS-CONF/PS2BBL.INI", false)] };
        foreach (var opl in new[] { LaunchersOpl(), shadowed })
        {
            PsApp[] apps = [opl, WLaunchElfWithBackup()];

            var small = AppInstaller.Plan(apps, Console(400_000), KnownApps.Nhddl, "NHDDL", 600_000, bayHasLauncherEntry: false);
            Assert.False(small.Fits);
            Assert.Equal([WleElf + ".bak"], small.BackupsThatWouldFit);

            // The launcher's 1.3 MB would make room; wLaunchELF's 0.5 MB alone wouldn't, so none is offered.
            var large = AppInstaller.Plan(apps, Console(400_000), KnownApps.Nhddl, "NHDDL", 1_200_000, bayHasLauncherEntry: false);
            Assert.False(large.Fits);
            Assert.Empty(large.BackupsThatWouldFit);
        }
    }

    [Fact]
    public void WhenNoBackupsWouldMakeRoomNoneAreNamed()
    {
        var plan = AppInstaller.Plan([LaunchersOpl()], Console(400_000), KnownApps.WLaunchElf, "wLaunchELF", 5_000_000, bayHasLauncherEntry: false);

        Assert.False(plan.Fits);
        Assert.Empty(plan.BackupsThatWouldFit);
    }

    [Fact]
    public void ACopysSmallSettingsBackupsAreNeverOfferedAsAPreviousVersionToMakeRoom()
    {
        // Restore previous version puts title.cfg and loadout.cfg back with the program; deleting them frees next to
        // nothing. Even one larger than the program's previous version, which would be chosen first, isn't offered.
        var opl = OrdinaryOplWithBackup() with
        {
            Files = [new(OplElf, 1_364_436), new(OplElf + ".bak", 300_000), new(Apps + "/OPL/title.cfg.bak", 40), new(Apps + "/OPL/loadout.cfg.bak", 300)],
        };
        var small = WLaunchElfWithBackup() with
        {
            Files = [new(WleElf, 499_808), new(Apps + "/wLaunchELF/loadout.cfg.bak", 600_000), new(Apps + "/wLaunchELF/title.cfg.bak", 500_000)],
        };

        var plan = AppInstaller.Plan([opl, small], Console(400_000), KnownApps.Nhddl, "NHDDL", 600_000, bayHasLauncherEntry: false);

        Assert.Equal([OplElf + ".bak"], plan.BackupsThatWouldFit);
    }

    [Fact]
    public void RoomForLoadoutBaysNextUpdateIsKept()
    {
        var withoutBackup = AppInstaller.Plan([LoadoutBay(700_000, 0)], Console(1_000_000), KnownApps.WLaunchElf, "wLaunchELF", 499_812, false);
        var withBackup = AppInstaller.Plan([LoadoutBay(700_000, 700_000)], Console(1_000_000), KnownApps.WLaunchElf, "wLaunchELF", 499_812, false);

        Assert.False(withoutBackup.Fits);
        Assert.True(withBackup.Fits);
        Assert.Empty(withoutBackup.BackupsThatWouldFit);
        // The room kept is told apart, so a message can say what the app itself needs.
        Assert.Equal(700_000 + BayUpgrade.SaveOverheadBytes, withoutBackup.KeptForLoadoutBay);
        // The ELF, its title.cfg and its loadout.cfg each take a file's room.
        Assert.Equal(withoutBackup.KeptForLoadoutBay + 499_812 + (3 * AppInstaller.FileOverheadBytes), withoutBackup.Needed);
        Assert.Equal(0, AppInstaller.Plan([], Console(1_000_000), KnownApps.WLaunchElf, "wLaunchELF", 499_812, false).KeptForLoadoutBay);
    }

    [Fact]
    public async Task ASendThatFailsAfterPreviousVersionsWereDeletedToMakeRoomSaysWhatChanged()
    {
        using var bay = new FakeLoadoutBay();
        PutOpl(bay, AppFixtures.Elf(1_364_436, 50));
        bay.PathFiles[OplElf + ".bak"] = AppFixtures.Elf(1_300_000, 51);
        PsApp[] apps = [OrdinaryOplWithBackup()];
        var plan = AppInstaller.Plan(apps, Console(400_000), KnownApps.Nhddl, "NHDDL", 500_000, bayHasLauncherEntry: false, extraFiles: 2);
        Assert.False(plan.Fits);
        Assert.Equal([OplElf + ".bak"], plan.BackupsThatWouldFit);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var changes = new AppChanges("NHDDL");

        var (roomy, deleted) = await AppInstaller.MakeRoomAsync(client, plan, plan.BackupsThatWouldFit, apps, changes, CancellationToken.None);

        Assert.Equal([OplElf + ".bak"], deleted);
        Assert.True(roomy.Fits);
        Assert.Equal("OPL's previous version was deleted to make room.", changes.Describe());

        // Neutrino's second file is cut short: the first is on the PS2, and the backup is gone for good.
        bay.HangUpOn = (BayWire.CommandPathCommit, 2);
        await Assert.ThrowsAnyAsync<LoadoutBayException>(() => AppInstaller.InstallAsync(
            client,
            roomy,
            AppFixtures.Elf(400_000, 52),
            "NHDDL",
            confirmed: false,
            null,
            CancellationToken.None,
            [("neutrino/a.irx", new byte[1000]), ("neutrino/b.irx", new byte[1000])],
            changes));

        Assert.DoesNotContain(OplElf + ".bak", bay.PathFiles.Keys);
        Assert.Contains(Apps + "/NHDDL/neutrino/a.irx", bay.PathFiles.Keys);
        Assert.True(changes.AppTouched);
        Assert.Equal(
            "OPL's previous version was deleted to make room. Part of NHDDL was written; installing it again finishes it.",
            changes.Describe());
    }

    [Fact]
    public async Task ADeleteOrAFolderWhoseReplyIsLostIsToldAsPerhapsMadeAndACancelBeforeThemChangesNothing()
    {
        using var bay = new FakeLoadoutBay();
        PutOpl(bay, AppFixtures.Elf(1_364_436, 55));
        bay.PathFiles[OplElf + ".bak"] = AppFixtures.Elf(1_300_000, 56);
        PsApp[] apps = [OrdinaryOplWithBackup()];
        var plan = AppInstaller.Plan(apps, Console(400_000), KnownApps.Nhddl, "NHDDL", 500_000, bayHasLauncherEntry: false, extraFiles: 2);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        // A Cancel that comes before a delete is sent stops before it.
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var none = new AppChanges("NHDDL");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AppInstaller.MakeRoomAsync(client, plan, plan.BackupsThatWouldFit, apps, none, cancelled.Token));
        Assert.Equal("Nothing on the PS2 changed.", none.Describe());
        Assert.Contains(OplElf + ".bak", bay.PathFiles.Keys);

        // A delete sent whose reply never comes may have been made.
        bay.HangUpOn = (BayWire.CommandPathDelete, 1);
        var lost = new AppChanges("NHDDL");
        await Assert.ThrowsAnyAsync<LoadoutBayException>(() => AppInstaller.MakeRoomAsync(client, plan, plan.BackupsThatWouldFit, apps, lost, CancellationToken.None));
        Assert.Equal("OPL's previous version may have been deleted to make room.", lost.Describe());

        // So may a new app's folder.
        using var fresh = new FakeLoadoutBay();
        fresh.PathFolders.UnionWith(["hdd0:+OPL", Apps]);
        // The first folder asked for is APPS, which is there already; the second is the app's own.
        fresh.HangUpOn = (BayWire.CommandPathMkdir, 2);
        using var second = await LoadoutBayClient.ConnectAsync("127.0.0.1", fresh.Port);
        var folder = new AppChanges("NHDDL");
        var install = AppInstaller.Plan([], Console(66_756_608), KnownApps.Nhddl, "NHDDL", 500_000, bayHasLauncherEntry: false);
        await Assert.ThrowsAnyAsync<LoadoutBayException>(() => AppInstaller.InstallAsync(
            second, install, AppFixtures.Elf(500_000, 57), "NHDDL", confirmed: false, null, CancellationToken.None, changes: folder));
        Assert.Equal("An empty folder for NHDDL may be left in OPL's Apps; installing it again uses it.", folder.Describe());
    }

    [Fact]
    public async Task AFileWhoseCommitReplyIsLostIsToldAsPerhapsWrittenAndTheOldAppIsNeverSaidToBeAsItWas()
    {
        // An update: Loadout Bay replaces the ELF, and its reply never comes.
        using var bay = new FakeLoadoutBay { HangUpOn = (BayWire.CommandPathCommit, 1), HangUpAfterDoing = true };
        PutOpl(bay, AppFixtures.Elf(1_364_436, 58));
        var elf = AppFixtures.Elf(1_000_000, 59);
        var plan = AppInstaller.Plan([OrdinaryOpl()], NoLaunchers, KnownApps.Opl12Beta, "Open PS2 Loader", elf.Length, bayHasLauncherEntry: false, folder: "OPL");
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var update = new AppChanges("OPL");

        await Assert.ThrowsAnyAsync<LoadoutBayException>(() => AppInstaller.InstallAsync(
            client, plan, elf, "Open PS2 Loader", confirmed: false, null, CancellationToken.None, changes: update));

        Assert.Equal(elf, bay.PathFiles[OplElf]);
        Assert.Equal("Some of OPL's files may have been replaced; Restore previous version puts them back.", update.Describe());
        Assert.Equal(
            "The connection was lost. Some of OPL's files may have been replaced; Restore previous version puts them back.",
            update.Stopped("The connection was lost.", update: true));

        // A new app: its first file may be written.
        using var fresh = new FakeLoadoutBay { HangUpOn = (BayWire.CommandPathCommit, 1), HangUpAfterDoing = true };
        fresh.PathFolders.UnionWith(["hdd0:+OPL", Apps]);
        using var second = await LoadoutBayClient.ConnectAsync("127.0.0.1", fresh.Port);
        var install = AppInstaller.Plan([], Console(66_756_608), KnownApps.Nhddl, "NHDDL", 500_000, bayHasLauncherEntry: false);
        var added = new AppChanges("NHDDL");

        await Assert.ThrowsAnyAsync<LoadoutBayException>(() => AppInstaller.InstallAsync(
            second, install, AppFixtures.Elf(500_000, 60), "NHDDL", confirmed: false, null, CancellationToken.None, changes: added));

        Assert.Equal("Some of NHDDL's files may have been written; installing it again finishes it.", added.Describe());

        // A restore: the previous ELF may be back.
        using var third = new FakeLoadoutBay { HangUpOn = (BayWire.CommandPathCommit, 1), HangUpAfterDoing = true };
        PutOpl(third, AppFixtures.Elf(1_364_436, 61));
        var previous = AppFixtures.Elf(1_300_000, 62);
        third.PathFiles[OplElf + ".bak"] = previous;
        using var thirdClient = await LoadoutBayClient.ConnectAsync("127.0.0.1", third.Port);
        var restore = new AppChanges("OPL");

        await Assert.ThrowsAnyAsync<LoadoutBayException>(() => AppInstaller.RestoreAsync(
            thirdClient, OrdinaryOpl() with { HasBackup = true }, confirmed: false, CancellationToken.None, restore));

        Assert.Equal(previous, third.PathFiles[OplElf]);
        Assert.Equal("Some of OPL's files may have been put back, each with the one it replaced kept.", restore.Describe());

        // A connection lost while the file's parts are sent, before that request, leaves the file as it was.
        using var fourth = new FakeLoadoutBay { HangUpOn = (BayWire.CommandPathWrite, 1), HangUpAfterDoing = true };
        var old = AppFixtures.Elf(1_364_436, 63);
        PutOpl(fourth, old);
        using var fourthClient = await LoadoutBayClient.ConnectAsync("127.0.0.1", fourth.Port);
        var unsent = new AppChanges("OPL");

        await Assert.ThrowsAnyAsync<LoadoutBayException>(() => AppInstaller.InstallAsync(
            fourthClient, plan, elf, "Open PS2 Loader", confirmed: false, null, CancellationToken.None, changes: unsent));

        Assert.Equal(old, fourth.PathFiles[OplElf]);
        Assert.Equal("The connection was lost. Nothing on the PS2 changed.", unsent.Stopped("The connection was lost.", update: true));
    }

    [Fact]
    public async Task AnUpdateNotesEachFileItReplacedAndARestoreEachFileItPutBack()
    {
        using var bay = new FakeLoadoutBay();
        PutOpl(bay, AppFixtures.Elf(1_364_436, 53));
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var plan = AppInstaller.Plan([OrdinaryOpl()], NoLaunchers, KnownApps.Opl12Beta, "Open PS2 Loader", 1_000_000, bayHasLauncherEntry: false, folder: "OPL");
        var update = new AppChanges("OPL");

        await AppInstaller.InstallAsync(client, plan, AppFixtures.Elf(1_000_000, 54), "Open PS2 Loader", false, null, CancellationToken.None, changes: update);

        Assert.Equal("Some of OPL's files were replaced; Restore previous version puts them back.", update.Describe());
        var restore = new AppChanges("OPL");
        var cache = new ElfHashCache();
        var previous = bay.PathFiles[OplElf + ".bak"];
        await AppInstaller.RestoreAsync(client, OrdinaryOpl() with { HasBackup = true }, confirmed: false, CancellationToken.None, restore, cache);
        Assert.Equal("Some of OPL's files were put back, each with the one it replaced kept.", restore.Describe());

        // The ELF it put back isn't read again to know its SHA-256.
        Assert.True(cache.TryGet(OplElf, previous.Length, null, out var sha256));
        Assert.Equal(AppFixtures.Sha256(previous), sha256);
    }

    [Fact]
    public void TheOplALauncherStartsNeedsLoadoutBaysOwnLauncherEntryBeforeItIsReplacedAndNoneGoesBesideIt()
    {
        var inItsOwnFolder = LaunchersOpl() with { Folder = "OPL-1.2-beta", Path = Apps + "/OPL-1.2-beta" };
        var cases = new (PsApp[] Apps, string Folder)[]
        {
            ([LaunchersOpl()], "OPL"),
            ([inItsOwnFolder], "OPL-1.2-beta"),
            ([OrdinaryOpl() with { Folder = "OPL-1.2-beta", Path = Apps + "/OPL-1.2-beta" }, LaunchersOpl()], "OPL"),
        };

        foreach (var (apps, folder) in cases)
        {
            var plan = AppInstaller.Plan(apps, Info, KnownApps.Opl12Beta, "OPL 1.2 beta", 1_364_436, bayHasLauncherEntry: false);

            Assert.Equal(AppPlanKind.NeedsBayEntry, plan.Kind);
            Assert.True(plan.Replaces);
            Assert.Equal(folder, plan.Folder);
            Assert.Equal("OPNPS2LD.ELF", plan.ElfName);
            Assert.Equal(BayPathClass.Confirm, plan.Class);
            Assert.False(plan.BayHasLauncherEntry);
            Assert.Equal(
                "A launcher starts this app from its menu. Loadout Bay needs an entry of its own in that menu first, so that it can still be started to put the old app back.",
                plan.Reason);
        }

        var chosen = AppInstaller.Plan([OrdinaryOpl(), inItsOwnFolder], Info, null, "Open PS2 Loader", 1_364_436, false, folder: "OPL-1.2-beta");
        Assert.Equal(AppPlanKind.NeedsBayEntry, chosen.Kind);
        Assert.Equal("OPL-1.2-beta", chosen.Folder);
    }

    [Fact]
    public void TheOplALauncherStartsIsReplacedInPlaceAfterAYesOnceLoadoutBayHasItsOwnEntry()
    {
        var plan = AppInstaller.Plan([LaunchersOpl()], Info, KnownApps.Opl12Beta, "OPL 1.2 beta", 1_364_436, bayHasLauncherEntry: true);

        Assert.Equal(AppPlanKind.Replace, plan.Kind);
        Assert.True(plan.Replaces);
        Assert.True(plan.BayHasLauncherEntry);
        Assert.Equal("OPL", plan.Folder);
        Assert.Equal(OplElf, plan.ElfPath);
        Assert.Equal(BayPathClass.Confirm, plan.Class);
        Assert.Equal("A launcher starts this app from its menu. The old file is kept as a backup.", plan.Reason);
    }

    [Fact]
    public void AnUpdateKeepsTheFolderAndTheElfsNameAnotherToolGaveIt()
    {
        var wle = new PsApp("WLE", "wLaunchELF 4.43", "WLE.ELF", 400_000, new string('b', 64), KnownApps.WLaunchElf, null, false, false, [])
        {
            Path = Apps + "/WLE",
        };

        var plan = AppInstaller.Plan([wle], Info, KnownApps.WLaunchElf, "wLaunchELF", 499_812, bayHasLauncherEntry: false);

        Assert.Equal(AppPlanKind.Replace, plan.Kind);
        Assert.Equal("WLE", plan.Folder);
        Assert.Equal("WLE.ELF", plan.ElfName);
        Assert.Equal(BayPathClass.Free, plan.Class);
    }

    [Fact]
    public async Task TheAppALauncherStartsIsRefusedWhenLoadoutBayCantWriteItsFilesName()
    {
        var boot = new string('L', 60) + ".ELF";
        var target = LaunchersOpl() with { Boot = boot };

        var plan = AppInstaller.Plan([target], Info, KnownApps.Opl12Beta, "Open PS2 Loader", 1_364_436, bayHasLauncherEntry: true);

        Assert.Equal(AppPlanKind.Refused, plan.Kind);
        Assert.Equal(boot, plan.ElfName);
        Assert.Equal("A launcher starts this app, and its file's name is too long for Loadout Bay to replace it.", plan.Reason);

        using var bay = new FakeLoadoutBay();
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var refused = await Assert.ThrowsAsync<AppRefusedException>(
            () => AppInstaller.InstallAsync(client, plan, AppFixtures.Elf(6000, 8), "Open PS2 Loader", true, null, CancellationToken.None));
        Assert.False(refused.NeedsBayEntry);
        Assert.Equal(plan.Reason, refused.Reason);
        Assert.DoesNotContain(bay.Commands, command => command >= BayWire.CommandPathList);
    }

    [Fact]
    public void AnAppFromAFileGoesIntoAFolderNamedAfterItsTitle()
    {
        var plan = AppInstaller.Plan([], Info, null, "SMS 2.9 (Simple Media System)!", 300_000, bayHasLauncherEntry: false);

        Assert.Equal("SMS-2.9-(Simple-Media-System)", plan.Folder);
        Assert.Equal("BOOT.ELF", plan.ElfName);
        Assert.False(plan.Replaces);
    }

    [Theory]
    [InlineData("Loadout-Bay")]
    [InlineData("loadout-bay")]
    public void LoadoutBaysFolderIsNeverATarget(string folder)
    {
        Assert.Throws<ArgumentException>(
            () => AppInstaller.Plan([LoadoutBay(700_000, 0)], Info, null, "Loadout Bay", 700_000, false, folder: folder));
        Assert.Throws<ArgumentException>(() => AppInstaller.Plan([], Info, null, "Loadout Bay", 700_000, false));
    }

    [Fact]
    public void AnAppForAPs2WithoutOplsPartitionIsRefusedInPlainWords()
    {
        // A PS2 without a hard disk, Loadout Bay started from the USB stick: Install OPL 1.2 beta on the Apps page. The
        // page shows the refusal's reason, then what changed: no .NET words such as " (Parameter 'info')".
        var noDisk = BayConsoleInfo.Parse("opl_partition=\nopl_free=0\nbay=mass0:/loadout-bay.elf\n");

        var refused = Assert.Throws<AppRefusedException>(() => AppInstaller.Plan([], noDisk, KnownApps.Opl12Beta, KnownApps.Opl12Beta.Title, 1_362_564, false));

        Assert.DoesNotContain("(Parameter", refused.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("(Parameter", refused.Message, StringComparison.Ordinal);
        Assert.Equal(
            "Apps go into OPL's Apps tab on the PS2's hard disk, and Loadout Bay doesn't see a hard disk with OPL's partition. Nothing on the PS2 changed.",
            refused.Reason + " " + new AppChanges(KnownApps.Opl12Beta.Title).Describe());
    }

    [Fact]
    public async Task AnAppIsInstalledWithItsLoadoutCfgAndOnlyThatChangesWhenOnlyHowItFollowsChanges()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.Add("hdd0:+OPL");
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var elf = AppFixtures.Elf(100_000, 7);
        var plan = AppInstaller.Plan([], Info, KnownApps.Nhddl, "NHDDL 1.2.0", elf.Length, false, folder: "NHDDL-1.2.0");
        var follow = new AppFollowRecord("pcm720/nhddl", FollowMode.Keep("v1.2.0"), "v1.2.0", DateTimeOffset.UnixEpoch, "nhddl-v1.2.0.zip", "nhddl.elf", 361_429, AppFixtures.Sha256(elf))
        {
            AppId = "nhddl",
        };

        await AppInstaller.InstallAsync(client, plan, elf, "NHDDL 1.2.0", false, null, CancellationToken.None, follow: follow);

        var cfg = Apps + "/NHDDL-1.2.0/loadout.cfg";
        Assert.Equal(AppFollow.Write(follow), Encoding.ASCII.GetString(bay.PathFiles[cfg]));
        Assert.Equal(elf, bay.PathFiles[Apps + "/NHDDL-1.2.0/nhddl.elf"]);

        var app = (await PsApps.ReadAsync(client, NoLaunchers, new LoaderFileStore(Path.Combine(_root, "loadout.sqlite")), CancellationToken.None)).Single();
        var stable = follow with { Mode = FollowMode.Stable };
        var changes = new AppChanges("NHDDL 1.2.0");
        await AppInstaller.SaveFollowAsync(client, app, stable, CancellationToken.None, changes);

        Assert.Equal(AppFollow.Write(stable), Encoding.ASCII.GetString(bay.PathFiles[cfg]));
        Assert.Equal(AppFollow.Write(follow), Encoding.ASCII.GetString(bay.PathFiles[cfg + ".bak"]));
        Assert.False(bay.PathFiles.ContainsKey(Apps + "/NHDDL-1.2.0/nhddl.elf.bak"));
        Assert.True(changes.Any);

        // Saying the same again writes nothing.
        bay.PathFiles.Remove(cfg + ".bak");
        await AppInstaller.SaveFollowAsync(client, app, stable, CancellationToken.None);
        Assert.False(bay.PathFiles.ContainsKey(cfg + ".bak"));
    }

    // A copy's loadout.cfg that can't be read whole, at a bad spot on the hard disk read as fileXio reads it (its first 52
    // bytes, then 52 more, then the stop), differs from the new one as one that isn't there does: an install over the copy
    // writes it over after the ELF, and title.cfg after it, and the version dialog's Save writes it, where the read's error
    // stopped the install after the ELF and failed the Save, every time.
    [Theory]
    [InlineData("install")]
    [InlineData("save")]
    public async Task ALoadoutCfgThatCantBeReadWholeIsWrittenOver(string job)
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.Add("hdd0:+OPL");
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var elf = AppFixtures.Elf(100_000, 7);
        var follow = new AppFollowRecord("pcm720/nhddl", FollowMode.Keep("v1.2.0"), "v1.2.0", DateTimeOffset.UnixEpoch, "nhddl-v1.2.0.zip", "nhddl.elf", 361_429, AppFixtures.Sha256(elf))
        {
            AppId = "nhddl",
        };
        await AppInstaller.InstallAsync(
            client, AppInstaller.Plan([], Info, KnownApps.Nhddl, "NHDDL 1.2.0", elf.Length, false, folder: "NHDDL-1.2.0"), elf, "NHDDL 1.2.0", false, null, CancellationToken.None, follow: follow);
        var copy = (await PsApps.ReadAsync(client, NoLaunchers, new LoaderFileStore(Path.Combine(_root, "loadout.sqlite")), CancellationToken.None)).Single();
        var cfg = Apps + "/NHDDL-1.2.0/loadout.cfg";
        var title = Apps + "/NHDDL-1.2.0/title.cfg";
        bay.PathFiles[cfg] = [.. Encoding.ASCII.GetBytes(AppFollow.Write(follow)).Concat(Enumerable.Repeat((byte)'\n', 1_000)).Take(1_000)];
        bay.PathFiles.Remove(title + ".bak");
        bay.PathReadLimit = BayPathTests.BadSector(cfg, 512);
        bay.PathReads.Clear();
        var newer = AppFixtures.Elf(100_000, 8);
        var stable = follow with { Mode = FollowMode.Stable, Sha256 = AppFixtures.Sha256(newer) };

        if (job == "install")
        {
            var plan = AppInstaller.Plan([copy], NoLaunchers, KnownApps.Nhddl, "NHDDL 1.2.0", newer.Length, false, folder: "NHDDL-1.2.0");
            await AppInstaller.InstallAsync(client, plan, newer, "NHDDL 1.2.0", false, null, CancellationToken.None, follow: stable);
            Assert.Equal(newer, bay.PathFiles[Apps + "/NHDDL-1.2.0/nhddl.elf"]);
            Assert.True(bay.PathFiles.ContainsKey(title + ".bak"));
        }
        else
        {
            await AppInstaller.SaveFollowAsync(client, copy, stable, CancellationToken.None);
        }

        Assert.Equal(AppFollow.Write(stable), Encoding.ASCII.GetString(bay.PathFiles[cfg]));
        Assert.Equal([0u, 52u], bay.PathReads.Where(read => read.Path == cfg).Select(read => read.Offset));
    }

    [Fact]
    public async Task AnAppIsInstalledWithItsFolderItsElfAndItsTitle()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.Add("hdd0:+OPL");
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var elf = AppFixtures.Elf(100_000, 6);
        var plan = AppInstaller.Plan([], Info, KnownApps.WLaunchElf, "wLaunchELF", elf.Length, false);
        var sent = new List<long>();

        await AppInstaller.InstallAsync(client, plan, elf, "wLaunchELF", false, new SynchronousProgress(sent.Add), CancellationToken.None);

        Assert.Contains(Apps, bay.PathFolders);
        Assert.Contains(Apps + "/wLaunchELF", bay.PathFolders);
        Assert.Equal(elf, bay.PathFiles[Apps + "/wLaunchELF/BOOT.ELF"]);
        Assert.Equal("title=wLaunchELF\nboot=BOOT.ELF\n", Encoding.ASCII.GetString(bay.PathFiles[Apps + "/wLaunchELF/title.cfg"]));
        Assert.Equal(elf.Length + "title=wLaunchELF\nboot=BOOT.ELF\n".Length, sent[^1]);
    }

    [Fact]
    public async Task AChangeTheGuardWantsAYesForIsRefusedWithoutOneBeforeAnythingChanges()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps, Apps + "/OPL"]);
        bay.PathFiles[OplElf] = AppFixtures.Elf(5000, 7);
        bay.PathFiles[Apps + "/OPL/title.cfg"] = Encoding.ASCII.GetBytes("title=Open PS2 Loader\nboot=OPNPS2LD.ELF\n");
        bay.Guard = (path, confirmed) => path.StartsWith(OplElf, StringComparison.Ordinal) && !confirmed
            ? (BayWire.StatusCancelled, "The PS2's start-up menu starts this file.")
            : (0, string.Empty);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var old = bay.PathFiles[OplElf];
        var elf = AppFixtures.Elf(6000, 8);
        var plan = AppInstaller.Plan([LaunchersOpl()], Info, KnownApps.Opl12Beta, "Open PS2 Loader", elf.Length, bayHasLauncherEntry: true);

        var refused = await Assert.ThrowsAsync<BayGuardException>(
            () => AppInstaller.InstallAsync(client, plan, elf, "Open PS2 Loader", false, null, CancellationToken.None));

        Assert.Equal(BayPathClass.Confirm, refused.Class);
        Assert.Equal("The PS2's start-up menu starts this file.", refused.Reason);
        Assert.Same(old, bay.PathFiles[OplElf]);
        Assert.DoesNotContain(bay.Commands, command => command is BayWire.CommandPathWrite or BayWire.CommandPathMkdir);

        await AppInstaller.InstallAsync(client, plan, elf, "Open PS2 Loader", true, null, CancellationToken.None);

        Assert.Equal(elf, bay.PathFiles[OplElf]);
        Assert.Equal(old, bay.PathFiles[OplElf + ".bak"]);
        Assert.Equal("title=Open PS2 Loader\nboot=OPNPS2LD.ELF\n", Encoding.ASCII.GetString(bay.PathFiles[Apps + "/OPL/title.cfg.bak"]));
    }

    [Fact]
    public async Task ATitleBackupFromARenameNeverBringsBackAFalseNameOnRestore()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps, Apps + "/OPL"]);
        bay.PathFiles[OplElf] = AppFixtures.Elf(5000, 7);
        bay.PathFiles[Apps + "/OPL/title.cfg"] = Encoding.ASCII.GetBytes("title=OPL 1.1\nboot=OPNPS2LD.ELF\n");
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var beta1 = AppFixtures.Elf(6000, 8);
        var beta2 = AppFixtures.Elf(7000, 9);

        // 1. The in-place rename to the beta; 2. a later daily build that keeps the beta's title.
        var plan1 = AppInstaller.Plan([LaunchersOpl()], Info, KnownApps.Opl12Beta, "OPL 1.2 beta", beta1.Length, bayHasLauncherEntry: true);
        await AppInstaller.InstallAsync(client, plan1, beta1, "OPL 1.2 beta", true, null, CancellationToken.None);
        var plan2 = AppInstaller.Plan([LaunchersOpl()], Info, KnownApps.Opl12Beta, "OPL 1.2 beta", beta2.Length, bayHasLauncherEntry: true);
        await AppInstaller.InstallAsync(client, plan2, beta2, "OPL 1.2 beta", true, null, CancellationToken.None);

        // 3. Restore previous version: the program is the first beta, and its title says so.
        await AppInstaller.RestoreAsync(client, LaunchersOpl(), true, CancellationToken.None);

        Assert.Equal(beta1, bay.PathFiles[OplElf]);
        Assert.Equal("title=OPL 1.2 beta\nboot=OPNPS2LD.ELF\n", Encoding.ASCII.GetString(bay.PathFiles[Apps + "/OPL/title.cfg"]));
    }

    // H-I2: an argument OPL starts the app with, and a title in another encoding, are the user's.
    [Fact]
    public async Task AnUpdateInPlaceKeepsTheOtherLinesOfTheTitleFile()
    {
        var mine = Encoding.Latin1.GetBytes("title=OPL \u00E9\r\nargv1=-x\r\nboot=OPNPS2LD.ELF\r\n");
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps, Apps + "/OPL"]);
        bay.PathFiles[OplElf] = AppFixtures.Elf(5000, 7);
        bay.PathFiles[Apps + "/OPL/title.cfg"] = mine;
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var beta = AppFixtures.Elf(6000, 8);
        var plan = AppInstaller.Plan([LaunchersOpl()], Info, KnownApps.Opl12Beta, "Open PS2 Loader", beta.Length, bayHasLauncherEntry: true);

        await AppInstaller.InstallAsync(client, plan, beta, "Open PS2 Loader", true, null, CancellationToken.None, keepTitle: true);

        Assert.Equal(beta, bay.PathFiles[OplElf]);
        Assert.Equal(mine, bay.PathFiles[Apps + "/OPL/title.cfg"]);

        // Written all the same, so its backup is the title of the program the ELF's backup holds.
        Assert.Equal(mine, bay.PathFiles[Apps + "/OPL/title.cfg.bak"]);

        await AppInstaller.InstallAsync(client, plan, beta, "OPL 1.2 beta", true, null, CancellationToken.None);

        Assert.Equal("title=OPL 1.2 beta\r\nargv1=-x\r\nboot=OPNPS2LD.ELF\r\n", Encoding.Latin1.GetString(bay.PathFiles[Apps + "/OPL/title.cfg"]));
    }

    [Fact]
    public async Task APlanThatNeedsLoadoutBaysEntryFirstWritesNothing()
    {
        using var bay = new FakeLoadoutBay();
        var old = AppFixtures.Elf(5000, 7);
        PutOpl(bay, old);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var plan = AppInstaller.Plan([LaunchersOpl()], Info, KnownApps.Opl12Beta, "Open PS2 Loader", 6000, bayHasLauncherEntry: false);

        foreach (var confirmed in new[] { false, true })
        {
            var refused = await Assert.ThrowsAsync<AppRefusedException>(
                () => AppInstaller.InstallAsync(client, plan, AppFixtures.Elf(6000, 8), "Open PS2 Loader", confirmed, null, CancellationToken.None));
            Assert.True(refused.NeedsBayEntry);
            Assert.Equal(plan.Reason, refused.Reason);
        }

        Assert.Same(old, bay.PathFiles[OplElf]);
        Assert.DoesNotContain(bay.Commands, command => command >= BayWire.CommandPathList);
    }

    [Fact]
    public async Task AnElfTheGuardUnexpectedlyWantsAYesForIsNotReplacedWhileLoadoutBayHasNoLauncherEntry()
    {
        using var bay = new FakeLoadoutBay { Guard = EveryElfWantsAYes };
        var old = AppFixtures.Elf(5000, 7);
        PutOpl(bay, old);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var plan = AppInstaller.Plan([OrdinaryOpl()], NoLaunchers, KnownApps.Opl12Beta, "Open PS2 Loader", 6000, bayHasLauncherEntry: false);
        Assert.Equal(AppPlanKind.Replace, plan.Kind);
        Assert.Equal(BayPathClass.Free, plan.Class);

        foreach (var confirmed in new[] { false, true })
        {
            var refused = await Assert.ThrowsAsync<AppRefusedException>(
                () => AppInstaller.InstallAsync(client, plan, AppFixtures.Elf(6000, 8), "Open PS2 Loader", confirmed, null, CancellationToken.None));
            Assert.True(refused.NeedsBayEntry);
            Assert.Equal(Unparsed, refused.Reason);
            Assert.Equal(
                Unparsed + " Loadout Bay needs an entry of its own in the launcher's menu first, so that it can still be started to put the old app back.",
                refused.Message);
        }

        Assert.Same(old, bay.PathFiles[OplElf]);
        Assert.DoesNotContain(bay.Commands, Changes);
    }

    [Fact]
    public async Task AnElfTheGuardUnexpectedlyWantsAYesForIsReplacedAfterTheYesOnceLoadoutBayHasItsOwnEntry()
    {
        using var bay = new FakeLoadoutBay { Guard = EveryElfWantsAYes };
        var old = AppFixtures.Elf(5000, 7);
        PutOpl(bay, old);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var elf = AppFixtures.Elf(6000, 8);
        var plan = AppInstaller.Plan([OrdinaryOpl()], NoLaunchers, KnownApps.Opl12Beta, "Open PS2 Loader", elf.Length, bayHasLauncherEntry: true);

        var refused = await Assert.ThrowsAsync<BayGuardException>(
            () => AppInstaller.InstallAsync(client, plan, elf, "Open PS2 Loader", false, null, CancellationToken.None));
        Assert.Equal(BayPathClass.Confirm, refused.Class);
        Assert.DoesNotContain(bay.Commands, Changes);

        await AppInstaller.InstallAsync(client, plan, elf, "Open PS2 Loader", true, null, CancellationToken.None);

        Assert.Equal(elf, bay.PathFiles[OplElf]);
        Assert.Equal(old, bay.PathFiles[OplElf + ".bak"]);
    }

    [Fact]
    public async Task AnElfInAFolderOplDoesntListIsNotReplacedWhenTheGuardWantsAYesForIt()
    {
        using var bay = new FakeLoadoutBay { Guard = EveryElfWantsAYes };
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps, Apps + "/wLaunchELF"]);
        var old = AppFixtures.Elf(5000, 7);
        bay.PathFiles[Apps + "/wLaunchELF/boot.elf"] = old;
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var plan = AppInstaller.Plan([], NoLaunchers, KnownApps.WLaunchElf, "wLaunchELF", 6000, bayHasLauncherEntry: false);
        Assert.Equal(AppPlanKind.Install, plan.Kind);

        var refused = await Assert.ThrowsAsync<AppRefusedException>(
            () => AppInstaller.InstallAsync(client, plan, AppFixtures.Elf(6000, 8), "wLaunchELF", true, null, CancellationToken.None));

        Assert.True(refused.NeedsBayEntry);
        Assert.Same(old, bay.PathFiles[Apps + "/wLaunchELF/boot.elf"]);
        Assert.DoesNotContain(bay.Commands, Changes);
    }

    [Fact]
    public async Task ANewElfTheGuardWantsAYesForIsWrittenAfterTheYes()
    {
        using var bay = new FakeLoadoutBay { Guard = EveryElfWantsAYes };
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps]);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var elf = AppFixtures.Elf(6000, 8);
        var plan = AppInstaller.Plan([], NoLaunchers, KnownApps.WLaunchElf, "wLaunchELF", elf.Length, bayHasLauncherEntry: false);

        var refused = await Assert.ThrowsAsync<BayGuardException>(
            () => AppInstaller.InstallAsync(client, plan, elf, "wLaunchELF", false, null, CancellationToken.None));
        Assert.Equal(BayPathClass.Confirm, refused.Class);
        Assert.DoesNotContain(bay.Commands, Changes);

        await AppInstaller.InstallAsync(client, plan, elf, "wLaunchELF", true, null, CancellationToken.None);

        Assert.Equal(elf, bay.PathFiles[Apps + "/wLaunchELF/BOOT.ELF"]);
    }

    [Fact]
    public async Task AFileThatIsNoPs2ProgramIsNotSent()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.Add("hdd0:+OPL");
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var plan = AppInstaller.Plan([], Info, null, "Notes", 100, false);

        await Assert.ThrowsAsync<ArgumentException>(
            () => AppInstaller.InstallAsync(client, plan, new byte[100], "Notes", false, null, CancellationToken.None));

        Assert.Empty(bay.PathFiles);
    }

    [Fact]
    public async Task NhddlGoesWithNeutrinoInItsFolder()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps]);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var package = Nhddl();
        var neutrino = AppInstaller.NeutrinoFiles(package);
        var plan = AppInstaller.Plan(
            [], Info, KnownApps.Nhddl, "NHDDL", package.NhddlElf.Length + neutrino.Sum(file => (long)file.Content.Length), false, extraFiles: neutrino.Count);

        await AppInstaller.InstallAsync(client, plan, package.NhddlElf, "NHDDL", false, null, CancellationToken.None, neutrino);

        Assert.Equal(["neutrino/modules/x.irx", "neutrino/neutrino.elf", "neutrino/version.txt"], neutrino.Select(file => file.RelativePath).Order(StringComparer.Ordinal));
        Assert.Equal(package.NhddlElf, bay.PathFiles[Apps + "/NHDDL/nhddl.elf"]);
        Assert.Equal("title=NHDDL\nboot=nhddl.elf\n", Encoding.ASCII.GetString(bay.PathFiles[Apps + "/NHDDL/title.cfg"]));
        Assert.Contains(Apps + "/NHDDL/neutrino/modules", bay.PathFolders);
        foreach (var (path, content) in neutrino)
        {
            Assert.Equal(content, bay.PathFiles[Apps + "/NHDDL/" + path]);
        }
    }

    [Fact]
    public async Task RestoringPutsTheBackupBackAndKeepsTheReplacedFileAsTheBackup()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps, Apps + "/OPL"]);
        var older = AppFixtures.Elf(5000, 9);
        var newer = AppFixtures.Elf(6000, 10);
        bay.PathFiles[OplElf] = newer;
        bay.PathFiles[OplElf + ".bak"] = older;
        var title = Encoding.ASCII.GetBytes("title=Open PS2 Loader\nboot=OPNPS2LD.ELF\n");
        bay.PathFiles[Apps + "/OPL/title.cfg"] = title;
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        await AppInstaller.RestoreAsync(client, LaunchersOpl(), true, CancellationToken.None);

        Assert.Equal(older, bay.PathFiles[OplElf]);
        Assert.Equal(newer, bay.PathFiles[OplElf + ".bak"]);
        Assert.Same(title, bay.PathFiles[Apps + "/OPL/title.cfg"]);
        Assert.False(bay.PathFiles.ContainsKey(Apps + "/OPL/title.cfg.bak"));
    }

    [Fact]
    public async Task RestoringPutsBackEveryFileThatHasABackupNeutrinosToo()
    {
        const string Nhddl = Apps + "/NHDDL";
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps, Nhddl, Nhddl + "/neutrino", Nhddl + "/neutrino/modules"]);
        string[] restored = [Nhddl + "/nhddl.elf", Nhddl + "/neutrino/neutrino.elf", Nhddl + "/neutrino/modules/x.irx"];
        for (var i = 0; i < restored.Length; i++)
        {
            bay.PathFiles[restored[i]] = AppFixtures.Elf(3000 + i, 30 + i);
            bay.PathFiles[restored[i] + ".bak"] = AppFixtures.Elf(2000 + i, 40 + i);
        }

        var older = restored.Select(path => bay.PathFiles[path + ".bak"]).ToList();
        var newer = restored.Select(path => bay.PathFiles[path]).ToList();
        var version = Encoding.ASCII.GetBytes("1.8.0");
        bay.PathFiles[Nhddl + "/neutrino/version.txt"] = version;
        bay.PathFiles[Nhddl + "/title.cfg"] = Encoding.ASCII.GetBytes("title=NHDDL\nboot=nhddl.elf\n");
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var app = new PsApp("NHDDL", "NHDDL", "nhddl.elf", 20_000, new string('d', 64), KnownApps.Nhddl, null, true, false, []) { Path = Nhddl };

        await AppInstaller.RestoreAsync(client, app, false, CancellationToken.None);

        Assert.Equal(older, restored.Select(path => bay.PathFiles[path]));
        Assert.Equal(newer, restored.Select(path => bay.PathFiles[path + ".bak"]));
        Assert.Same(version, bay.PathFiles[Nhddl + "/neutrino/version.txt"]);
        Assert.False(bay.PathFiles.ContainsKey(Nhddl + "/neutrino/version.txt.bak"));
    }

    [Fact]
    public async Task ARestoreTheGuardWantsAYesForChangesNothingWithoutIt()
    {
        const string Nhddl = Apps + "/NHDDL";
        using var bay = new FakeLoadoutBay
        {
            Guard = (path, confirmed) => path.EndsWith("x.irx", StringComparison.Ordinal) && !confirmed ? (BayWire.StatusCancelled, Unparsed) : (0, string.Empty),
        };
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps, Nhddl, Nhddl + "/neutrino"]);
        bay.PathFiles[Nhddl + "/nhddl.elf"] = AppFixtures.Elf(3000, 50);
        bay.PathFiles[Nhddl + "/nhddl.elf.bak"] = AppFixtures.Elf(2000, 51);
        bay.PathFiles[Nhddl + "/neutrino/x.irx"] = [1, 2, 3];
        bay.PathFiles[Nhddl + "/neutrino/x.irx.bak"] = [4, 5, 6];
        bay.PathFiles[Nhddl + "/title.cfg"] = Encoding.ASCII.GetBytes("title=NHDDL\nboot=nhddl.elf\n");
        var before = bay.PathFiles.ToDictionary(file => file.Key, file => file.Value, StringComparer.Ordinal);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var app = new PsApp("NHDDL", "NHDDL", "nhddl.elf", 5000, new string('d', 64), KnownApps.Nhddl, null, true, false, []) { Path = Nhddl };

        var refused = await Assert.ThrowsAsync<BayGuardException>(() => AppInstaller.RestoreAsync(client, app, false, CancellationToken.None));

        Assert.Equal(Unparsed, refused.Reason);
        Assert.Equal(before, bay.PathFiles);
        Assert.DoesNotContain(bay.Commands, Changes);

        await AppInstaller.RestoreAsync(client, app, true, CancellationToken.None);

        Assert.Equal(before[Nhddl + "/neutrino/x.irx.bak"], bay.PathFiles[Nhddl + "/neutrino/x.irx"]);
        Assert.Equal(before[Nhddl + "/nhddl.elf.bak"], bay.PathFiles[Nhddl + "/nhddl.elf"]);
    }

    [Fact]
    public async Task RestoringAnAppWhoseFolderHoldsOnlyItsBackupPutsItsTitleBackToo()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps, Apps + "/OPL", Apps + "/SMS"]);
        var opl = AppFixtures.Elf(5000, 60);
        var sms = AppFixtures.Elf(4000, 61);
        bay.PathFiles[OplElf + ".bak"] = opl;
        bay.PathFiles[Apps + "/SMS/SMS.ELF.bak"] = sms;
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var apps = await PsApps.ReadAsync(client, NoLaunchers, new LoaderFileStore(Path.Combine(_root, "loadout.sqlite")), CancellationToken.None);
        Assert.Equal(2, apps.Count);

        foreach (var app in apps)
        {
            await AppInstaller.RestoreAsync(client, app, false, CancellationToken.None);
        }

        Assert.Equal(opl, bay.PathFiles[OplElf]);
        Assert.Equal("title=Open PS2 Loader\nboot=OPNPS2LD.ELF\n", Encoding.ASCII.GetString(bay.PathFiles[Apps + "/OPL/title.cfg"]));
        Assert.Equal(sms, bay.PathFiles[Apps + "/SMS/SMS.ELF"]);
        Assert.Equal("title=SMS\nboot=SMS.ELF\n", Encoding.ASCII.GetString(bay.PathFiles[Apps + "/SMS/title.cfg"]));
    }

    [Fact]
    public async Task TheOplOnlyALaunchersMenuStartsIsUpdatedRestoredAndSavedWithoutEverGettingATitleCfg()
    {
        // As on a real PS2: APPS/OPL holds only the OPL Free HDBoot's menu starts, which OPL's Apps tab doesn't list.
        using var bay = new FakeLoadoutBay
        {
            ConsoleInfo = "opl_partition=+OPL\nopl_free=66756608\napa_jail=0\nconfig_unparsed=0\nbay=hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf\n"
                + "launcher=fmcb|hdd0:__sysconf/FMCB/FREEHDB.CNF\nlaunch=" + OplElf + "\nlaunch_by=hdd0:__sysconf/FMCB/FREEHDB.CNF|" + OplElf + "\n",
            Guard = (path, confirmed) => path.StartsWith(OplElf, StringComparison.OrdinalIgnoreCase) && !confirmed
                ? (BayWire.StatusCancelled, "The PS2's start-up menu starts this file.")
                : (0, string.Empty),
        };
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps, Apps + "/OPL"]);
        var old = AppFixtures.Elf(5000, 80);
        bay.PathFiles[OplElf] = old;
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var info = await client.GetConsoleInfoAsync();
        var hashes = new LoaderFileStore(Path.Combine(_root, "loadout.sqlite"));
        var opl = (await PsApps.ReadAsync(client, info, hashes, CancellationToken.None)).Single();
        Assert.True(opl.LauncherOnly);
        var elf = AppFixtures.Elf(6000, 81);

        // Its update waits for Loadout Bay's own item in a launcher's menu, as for any app a launcher starts.
        var waits = AppInstaller.Plan([opl], info, KnownApps.Opl12Beta, "OPL 1.2 beta", elf.Length, bayHasLauncherEntry: false);
        Assert.Equal((AppPlanKind.NeedsBayEntry, "OPL"), (waits.Kind, waits.Folder));
        var plan = AppInstaller.Plan([opl], info, KnownApps.Opl12Beta, "OPL 1.2 beta", elf.Length, bayHasLauncherEntry: true, folder: "OPL");
        Assert.Equal((AppPlanKind.Replace, BayPathClass.Confirm, "OPNPS2LD.ELF"), (plan.Kind, plan.Class, plan.ElfName));
        Assert.False(plan.WritesTitle);
        Assert.True(AppInstaller.Plan([], info, KnownApps.Opl12Beta, "OPL 1.2 beta", elf.Length, bayHasLauncherEntry: true).WritesTitle);
        var follow = new AppFollowRecord("ps2homebrew/Open-PS2-Loader", FollowMode.Every, "latest", DateTimeOffset.UnixEpoch, "OPNPS2LD.ELF", string.Empty, elf.Length, AppFixtures.Sha256(elf))
        {
            AppId = "opl-1.2-beta",
        };

        await AppInstaller.InstallAsync(client, plan, elf, "OPL 1.2 beta", true, null, CancellationToken.None, follow: follow);

        Assert.Equal(elf, bay.PathFiles[OplElf]);
        Assert.Equal(old, bay.PathFiles[OplElf + ".bak"]);
        Assert.Equal(AppFollow.Write(follow), Encoding.ASCII.GetString(bay.PathFiles[Apps + "/OPL/loadout.cfg"]));
        Assert.DoesNotContain(bay.PathFiles.Keys, path => path.StartsWith(Apps + "/OPL/title.cfg", StringComparison.OrdinalIgnoreCase));

        // Read again it is still the launcher's OPL, with its previous version; a title.cfg's backup another tool left
        // there doesn't come back with it, nor does a restore give it a title.cfg of its own.
        bay.PathFiles[Apps + "/OPL/title.cfg.bak"] = Encoding.ASCII.GetBytes("title=Open PS2 Loader\nboot=OPNPS2LD.ELF\n");
        var updated = (await PsApps.ReadAsync(client, info, hashes, CancellationToken.None)).Single();
        Assert.True(updated.LauncherOnly);
        Assert.True(updated.HasBackup);
        await AppInstaller.RestoreAsync(client, updated, true, CancellationToken.None);

        Assert.Equal(old, bay.PathFiles[OplElf]);
        Assert.Equal(elf, bay.PathFiles[OplElf + ".bak"]);
        Assert.False(bay.PathFiles.ContainsKey(Apps + "/OPL/title.cfg"));

        var restored = (await PsApps.ReadAsync(client, info, hashes, CancellationToken.None)).Single();
        await AppInstaller.SaveFollowAsync(client, restored, follow with { Mode = FollowMode.Keep("latest") }, CancellationToken.None);
        Assert.False(bay.PathFiles.ContainsKey(Apps + "/OPL/title.cfg"));
        Assert.True(restored.LauncherOnly);
    }

    [Fact]
    public async Task ARestoreNeverWritesATitleCfgForAnAppALauncherStarts()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps, Apps + "/OPL"]);
        var old = AppFixtures.Elf(5000, 80);
        bay.PathFiles[OplElf + ".bak"] = old;
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var app = LaunchersOpl() with { HasBackup = true, LauncherOnly = false, IsRemoved = true };

        await AppInstaller.RestoreAsync(client, app, true, CancellationToken.None);

        Assert.Equal(old, bay.PathFiles[OplElf]);
        Assert.False(bay.PathFiles.ContainsKey(Apps + "/OPL/title.cfg"));
    }

    [Fact]
    public void TheAppALauncherStartsAndLoadoutBayStay()
    {
        Assert.False(LaunchersOpl().CanRemove);
        Assert.True(OrdinaryOpl().CanRemove);
        Assert.False(LoadoutBay(1000, 0).CanRemove);

        AppInstaller.ThrowIfItStays(OrdinaryOpl());
        var refused = Assert.Throws<AppRefusedException>(() => AppInstaller.ThrowIfItStays(LaunchersOpl()));

        Assert.False(refused.NeedsBayEntry);
        Assert.Equal("A launcher starts this app from its menu, so Loadout doesn't remove it.", refused.Reason);
        Assert.Throws<ArgumentException>(() => AppInstaller.ThrowIfItStays(LoadoutBay(1000, 0)));
    }

    private static NhddlPackage Nhddl()
    {
        var release = new NhddlRelease(
            LoaderVersion.Parse("v1.2.2")!,
            new LoaderAsset("nhddl-v1.2.2.zip", new Uri("https://example.invalid/nhddl.zip"), 1, "00"),
            LoaderVersion.Parse("v1.8.0-35-g7b6e14b")!,
            new LoaderAsset("neutrino_v1.8.0-35-g7b6e14b.7z", new Uri("https://example.invalid/neutrino.7z"), 1, "00"));
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var stream = zip.CreateEntry("nhddl.elf").Open();
            stream.Write(AppFixtures.Elf(3000, 12));
        }

        return NhddlPackage.Unpack(release, memory.ToArray(), File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Archives", "SevenZipFixtures", "neutrino.7z")));
    }

    private sealed class SynchronousProgress(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }
}
