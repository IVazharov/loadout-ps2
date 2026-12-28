using Loadout.Apps;
using Loadout.Bay;
using Loadout.Persistence;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

public sealed class BayWaysTests : IDisposable
{
    private const string StickFreeHdb = "mass0:/FREEHDB.CNF";

    private const string StickFmcb = "mass0:/FREEMCB.CNF";

    private const string Card1Fmcb = "mc0:/SYS-CONF/FREEMCB.CNF";

    private const string Card1OsdMenu = "mc0:/SYS-CONF/OSDMENU.CNF";

    private const string HosdMenu = "hdd0:__sysconf/osdmenu/OSDMENU.CNF";

    private const string Osdmbr = "hdd0:__sysconf/osdmenu/OSDMBR.CNF";

    private const string Ps2bblCard = "mc0:/SYS-CONF/PS2BBL.INI";

    private const string Ps2bblBoot = "mc0:/BOOT/CONFIG.INI";

    private const string DiskSettings = "hdd0:+OPL/conf_opl.cfg";

    private const string Card1Settings = "mc0:/OPL/conf_opl.cfg";

    private const string StickSettings = "mass0:/conf_opl.cfg";

    // Loadout Bay's file in OPL's APPS on the hard disk, as a launcher's settings write it (LauncherConfigs.BayEntryPath).
    private const string BayItem = "hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf";

    private const string OplItem = "hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF";

    private const string OplsApps = "OPL's Apps tab";

    // The mark on a way that may be real but that Loadout can't be sure of.
    private const string NotSure = " · not sure";

    private const string SlimInfo = "romver=0160EC20020319\nhdd_boot=0\nopl_partition=\nopl_free=0\napa_jail=0\n";

    private const string Browser = "Browser|mc?:/BOOT/BOOT.ELF";

    // A path on the hard disk besides the one judged: proof that a launcher on a memory card or the USB stick can start
    // programs from there (LauncherConfigs' rule), as a menu item and as a PS2BBL button.
    private const string HddProof = "Hard disk browser|hdd0:__common:pfs:/BOOT/BOOT.ELF";

    private const string Ps2bblHddProof = "LK_R3_E1 = hdd0:__common:pfs:/BOOT/BOOT.ELF\r\n";

    private static readonly string BayFolder = SetupScenes.Apps + "/" + PsApps.LoadoutBayFolder;

    // Free HDBoot's menu as the Apps page leaves it, OPL and then Loadout Bay's item; and without that item.
    private static readonly string WithBay = Menu("Open PS2 Loader|" + OplItem, "Loadout Bay|" + BayItem);

    private static readonly string WithoutBay = Menu("Open PS2 Loader|" + OplItem);

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-bay-ways-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    // CONSOLE_INFO with a hard disk with +OPL, whether the PS2 starts from it ("1", "0", "unknown"), and these launchers'
    // files ("fmcb|mc0:/SYS-CONF/FREEMCB.CNF").
    private static string Info(string hardDiskBoot, params string[] launchers) =>
        "romver=0160EC20020319\nhdd_boot=" + hardDiskBoot + "\nopl_partition=+OPL\nopl_free=66756608\napa_jail=0\n"
        + string.Concat(launchers.Select(launcher => "launcher=" + launcher + "\n"));

    // A FreeMcBoot-family file with its menu on and these items, each "name|path".
    private static string Menu(params string[] items) =>
        "CNF_version = 1\r\nhacked_OSDSYS = 1\r\n" + string.Concat(items.Select((item, at) =>
            "name_OSDSYS_ITEM_" + (at + 1) + " = " + item.Split('|')[0] + "\r\npath1_OSDSYS_ITEM_" + (at + 1) + " = " + item.Split('|')[1] + "\r\n"));

    // An OSDMenu file with these items, each "name|path".
    private static string OsdMenu(params string[] items) =>
        string.Concat(items.Select((item, at) =>
            "name_OSDSYS_ITEM_" + (at + 1) + " = " + item.Split('|')[0] + "\r\npath1_OSDSYS_ITEM_" + (at + 1) + " = " + item.Split('|')[1] + "\r\n"));

    // Loadout Bay in OPL's APPS on the hard disk, as PsApps reads it: its title.cfg (boot= naming boot), and its file
    // unless elf is false.
    private static PsApp BayApp(bool elf = true, string boot = "loadout-bay.elf") =>
        new("Loadout-Bay", "Loadout Bay for PS2", boot, 3000, null, null, null, false, true, [])
        {
            Path = BayFolder,
            Files = elf
                ? [new PsAppFile(BayFolder + "/title.cfg", 45), new PsAppFile(BayFolder + "/loadout-bay.elf", 3000)]
                : [new PsAppFile(BayFolder + "/title.cfg", 45)],
        };

    // The OPL in OPL's APPS that Free HDBoot's menu starts, as PsApps reads a folder a launcher starts without a title.cfg.
    private static PsApp OplApp() =>
        new("OPL", "Open PS2 Loader", "OPNPS2LD.ELF", 6000, new string('b', 64), null, null, false, false, [])
        {
            Path = SetupScenes.Apps + "/OPL",
            Files = [new PsAppFile(SetupScenes.Apps + "/OPL/OPNPS2LD.ELF", 6000)],
            LauncherOnly = true,
        };

    // A snapshot built by hand (SetupScenes.Snapshot) with Loadout Bay in OPL's APPS.
    private static SetupSnapshot WithBayApp(string consoleInfo, params SetupFile[] files) => Snapshot(consoleInfo, files) with { Apps = [BayApp()] };

    // The same with the OPL in OPL's APPS too.
    private static SetupSnapshot WithApps(string consoleInfo, params SetupFile[] files) => Snapshot(consoleInfo, files) with { Apps = [BayApp(), OplApp()] };

    // Free HDBoot's menu on the hard disk starting the OPL in OPL's APPS (or startsOpl), and OPL's settings at settingsPath.
    private static SetupSnapshot OplScene(string settingsPath, string settings, string startsOpl = OplItem) =>
        WithApps(Info("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, Menu("Open PS2 Loader|" + startsOpl)), FileOf(settingsPath, settings));

    private static SetupFile FixtureFile(string path, string fixture) => new(path, Fixture(fixture), false, false, null);

    private static SetupFile Busy(string path) => new(path, null, false, false, "Loadout Bay is installing a game, so " + path + " has to wait.");

    private static Dictionary<string, byte[]?> After(string path, string text) => new() { [path] = Latin1(text) };

    private static Dictionary<string, byte[]?> After(string path, byte[]? content) => new() { [path] = content };

    // OPL's settings with one value changed, as the OPL tab changes it.
    private static string Changed(string settings, string key, string value) =>
        System.Text.Encoding.Latin1.GetString(OplConfigText.Parse(Latin1(settings))!.With([new(key, value)]));

    private async Task<SetupSnapshot> ReadOwnersAsync(FakeLoadoutBay bay) =>
        await ReadAsync(bay, new LoaderFileStore(Path.Combine(_root, "loadout.sqlite")));

    // The snapshot with both memory cards in and listed by the read (SetupSnapshot.Listings), as SetupReader keeps them:
    // memory card 1's root holds SYS-CONF alone and memory card 2's nothing, unless more says otherwise, and neither has
    // OPL's OPL folder in its case. STARTS shows a file on a card outside SYS-CONF missing (MenuTargets.ShownThere).
    private static SetupSnapshot CardsListed(SetupSnapshot snapshot, params (string Folder, string[] Folders)[] more)
    {
        var listings = new Dictionary<string, IReadOnlyList<BayPathEntry>?>(StringComparer.OrdinalIgnoreCase)
        {
            ["mc0:/"] = Folders("SYS-CONF"),
            ["mc0:/OPL"] = null,
            ["mc1:/"] = Folders(),
            ["mc1:/OPL"] = null,
        };
        foreach (var (folder, folders) in more)
        {
            listings[folder] = Folders(folders);
        }

        return snapshot with { Card1 = true, Card2 = true, Listings = listings };

        static List<BayPathEntry> Folders(params string[] names) => [.. names.Select(name => new BayPathEntry(name, true, 0, null))];
    }

    [Fact]
    public void AnItemThatStartsTheBayOnTheHardDiskIsAWay()
    {
        var snapshot = WithBayApp(Info("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, WithBay));
        Assert.Equal(["Free HDBoot's menu"], BayWays.Of(snapshot));
        Assert.True(BayWays.Any(snapshot));
        Assert.True(BayWays.Sure(snapshot));

        // HOSDMenu's form of the path, on a PSBBN disk too, where its menu counts as it is; a separator starts nothing.
        var psbbn = WithBayApp(
            Info("1", "fmcb|" + HosdMenu, "osdmbr|" + Osdmbr) + "apa_jail=1\n",
            FileOf(HosdMenu, OsdMenu("Loadout Bay|hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf")),
            FixtureFile(Osdmbr, "PSBBN-OSDMBR.CNF"));
        Assert.Equal(["HOSDMenu's menu"], BayWays.Of(psbbn));
        Assert.True(BayWays.Sure(psbbn));
        Assert.Empty(BayWays.Of(WithBayApp(Info("1", "fmcb|" + HosdMenu), FileOf(HosdMenu, OsdMenu("$!Loadout Bay|" + BayItem)))));

        // FunTuna has no hard disk driver, so its item can't start it.
        const string funTuna = "mc0:/BOOT/FUNTUNA.CNF";
        Assert.Empty(BayWays.Of(WithBayApp(Info("0", "funtuna|" + funTuna), FileOf(funTuna, Menu("Loadout Bay|" + BayItem)))));
    }

    [Fact]
    public void AnItemForABayThatIsntThereIsNoWay()
    {
        var menu = FileOf(FreeHdBootCnf, WithBay);
        var info = Info("1", "fmcb|" + FreeHdBootCnf);

        // Loadout Bay's folder in OPL's APPS without its file: Loadout sees it missing.
        Assert.Empty(BayWays.Of(Snapshot(info, menu) with { Apps = [BayApp(elf: false)] }));

        // Loadout Bay started from the USB stick isn't the one the item names.
        Assert.Empty(BayWays.Of(Snapshot(info + "bay=mass0:/loadout-bay.elf\n", menu) with { Apps = [BayApp(elf: false)], Stick = true }));

        // No folder of Loadout Bay's that Loadout lists (it lists none without its title.cfg): the file may be there, so
        // the item may be a way, though not a sure one, and taking it away is refused.
        var unlisted = Snapshot(info, menu);
        Assert.Equal(["Free HDBoot's menu" + NotSure], BayWays.Of(unlisted));
        Assert.False(BayWays.Sure(unlisted));
        Assert.True(BayWays.Refuses(unlisted, After(FreeHdBootCnf, WithoutBay)));

        // Started from there, it is there.
        Assert.True(BayWays.Sure(Snapshot(info + "bay=" + BayFolder + "/loadout-bay.elf\n", menu)));
    }

    [Fact]
    public void AnItemAnotherToolMadeForTheSticksBayIsAWay()
    {
        var info = SlimInfo + "bay=mass0:/loadout-bay.elf\nlauncher=fmcb|" + Card1Fmcb + "\n";
        var stick = Snapshot(info, FileOf(Card1Fmcb, Menu("Loadout Bay|mass:/loadout-bay.elf"))) with { Stick = true };
        Assert.Equal(["FreeMcBoot's menu"], BayWays.Of(stick));

        // Not a sure way: the stick may be taken out. So taking it away is refused.
        Assert.False(BayWays.Sure(stick));
        Assert.True(BayWays.Refuses(stick, After(Card1Fmcb, Menu(Browser))));

        // OSDMenu's forms of the USB stick name it too; on another USB device it may be a copy, never a sure way.
        var osdInfo = SlimInfo + "bay=mass0:/loadout-bay.elf\nlauncher=fmcb|" + Card1OsdMenu + "\n";
        Assert.Equal(["OSDMenu's menu"], BayWays.Of(Snapshot(osdInfo, FileOf(Card1OsdMenu, OsdMenu("Loadout Bay|usb0:/LOADOUT-BAY.ELF"))) with { Stick = true }));
        Assert.Equal(["FreeMcBoot's menu" + NotSure], BayWays.Of(Snapshot(info, FileOf(Card1Fmcb, Menu("Loadout Bay|mass1:/loadout-bay.elf"))) with { Stick = true }));

        // Started from memory card 2, it is the file an item names there, surely; mc?: tries memory card 1 first, so
        // there it may be the way, not surely, and so may a copy on memory card 1 itself.
        var card = SlimInfo + "bay=mc1:/APPS/loadout-bay.elf\nlauncher=fmcb|" + Card1Fmcb + "\n";
        var sure = Snapshot(card, FileOf(Card1Fmcb, Menu("Loadout Bay|mc1:/APPS/loadout-bay.elf")));
        Assert.Equal(["FreeMcBoot's menu"], BayWays.Of(sure));
        Assert.True(BayWays.Sure(sure));
        Assert.Equal(["FreeMcBoot's menu" + NotSure], BayWays.Of(Snapshot(card, FileOf(Card1Fmcb, Menu("Loadout Bay|mc?:/APPS/loadout-bay.elf")))));
        Assert.Equal(["FreeMcBoot's menu" + NotSure], BayWays.Of(Snapshot(card, FileOf(Card1Fmcb, Menu("Loadout Bay|mc0:/APPS/loadout-bay.elf")))));
    }

    [Fact]
    public void APs2bblButtonIsAWay()
    {
        var info = Info("0", "ps2bbl|" + Ps2bblCard);
        var button = WithBayApp(info, FileOf(Ps2bblCard, "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\nLK_L2_E1 = " + BayItem + "\r\n" + Ps2bblHddProof));
        Assert.Equal(["PS2BBL's buttons"], BayWays.Of(button));
        Assert.True(BayWays.Sure(button));

        // As its button's later entry, after a file that may be there: a way, not a sure one.
        Assert.Equal(
            ["PS2BBL's buttons" + NotSure],
            BayWays.Of(WithBayApp(info, FileOf(Ps2bblCard, "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\nLK_L2_E1 = mc?:/APPS/OLD.ELF\r\nLK_L2_E2 = " + BayItem + "\r\n"))));

        // An entry PS2BBL doesn't read starts nothing.
        Assert.Empty(BayWays.Of(WithBayApp(info, FileOf(Ps2bblCard, "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\nLK_L2_E4 = " + BayItem + "\r\n"))));
    }

    [Fact]
    public void AFreeMcBootLkButtonIsAWay()
    {
        var text = Menu(Browser, HddProof) + "LK_L2_E1 = " + BayItem + "\r\n";
        var card = WithBayApp(Info("0", "fmcb|" + Card1Fmcb), FileOf(Card1Fmcb, text));
        Assert.Equal(["FreeMcBoot's buttons"], BayWays.Of(card));
        Assert.True(BayWays.Sure(card));
        Assert.Equal(["Free HDBoot's buttons"], BayWays.Of(WithBayApp(Info("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, text))));

        // With its item too, both.
        Assert.Equal(
            ["Free HDBoot's menu", "Free HDBoot's buttons"],
            BayWays.Of(WithBayApp(Info("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, WithBay + "LK_L2_E1 = " + BayItem + "\r\n"))));
    }

    [Fact]
    public async Task OplsAppsTabIsAWayWhileBothModesAreOnAndAnItemStartsOpl()
    {
        // Free HDBoot's menu starts OPL, Loadout Bay is in OPL's Apps, and with no settings file
        // OPL's Apps tab is off.
        using var owners = OwnersFreeHdBoot();
        var read = await ReadOwnersAsync(owners);
        Assert.True(BayWays.BayIsInOplsApps(read));
        Assert.Empty(BayWays.Of(read));

        // With OPL's settings on its hard disk and Applications Start Mode on: its menu's item for the OPL in OPL's APPS,
        // which Loadout sees there, is a sure way; its items for an OPL on memory cards, the USB stick and another
        // partition, where Loadout doesn't see one, are ways that may be real.
        using var on = OwnersFreeHdBoot().WithFile(DiskSettings, Latin1("app_mode=1\r\n"));
        var withSettings = await ReadOwnersAsync(on);
        Assert.Equal([OplsApps + NotSure, OplsApps], BayWays.Of(withSettings));
        Assert.True(BayWays.Sure(withSettings));

        // An OPL Loadout sees in OPL's APPS, its settings on a memory card with both modes on, Manual or Auto: sure.
        Assert.Equal([OplsApps], BayWays.Of(OplScene(Card1Settings, "hdd_mode=1\r\napp_mode=1\r\n")));
        Assert.True(BayWays.Sure(OplScene(Card1Settings, "hdd_mode=1\r\napp_mode=1\r\n")));
        Assert.Equal([OplsApps], BayWays.Of(OplScene(Card1Settings, "hdd_mode=2\r\napp_mode=2\r\n")));

        // An OPL Loadout knows in OPL's APPS by its SHA-256, whatever its ELF's name, is sure; another ELF of that name
        // may be an OPL, never surely.
        var opl11 = new PsApp("OPL-1.1", "OPL 1.1", "OPL.ELF", 1_364_436, new string('a', 64), KnownApps.Opl11, "1.1.0", false, false, [])
        {
            Path = SetupScenes.Apps + "/OPL-1.1",
            Files = [new PsAppFile(SetupScenes.Apps + "/OPL-1.1/OPL.ELF", 1_364_436)],
            KnownBy = AppKnownBy.Hash,
        };
        var renamed = OplScene(Card1Settings, "hdd_mode=1\r\napp_mode=1\r\n", "hdd0:+OPL:pfs:/APPS/OPL-1.1/OPL.ELF");
        Assert.Equal([OplsApps], BayWays.Of(renamed with { Apps = [BayApp(), opl11] }));
        Assert.Equal([OplsApps + NotSure], BayWays.Of(renamed));

        // A PS2BBL button that starts OPL.
        Assert.Equal(
            [OplsApps],
            BayWays.Of(WithApps(Info("0", "ps2bbl|" + Ps2bblCard), FileOf(Ps2bblCard, "LK_AUTO_E1 = " + OplItem + "\r\n" + Ps2bblHddProof), FileOf(Card1Settings, "hdd_mode=1\r\napp_mode=1\r\n"))));
    }

    [Fact]
    public void OplsAppsTabIsNoWayWithApplicationsOff()
    {
        Assert.Empty(BayWays.Of(OplScene(DiskSettings, "app_mode=0\r\n")));
        Assert.Empty(BayWays.Of(OplScene(Card1Settings, "hdd_mode=2\r\napp_mode=0\r\n")));

        // No app_mode line: OPL's default, Off.
        Assert.Empty(BayWays.Of(OplScene(Card1Settings, "hdd_mode=2\r\n")));
    }

    [Fact]
    public void OplsAppsTabIsNoWayWithHddOffOnACardFile()
    {
        Assert.Empty(BayWays.Of(OplScene(Card1Settings, "hdd_mode=0\r\napp_mode=1\r\n")));

        // No hdd_mode line: OPL's default, Off.
        Assert.Empty(BayWays.Of(OplScene(Card1Settings, "app_mode=1\r\n")));
    }

    [Fact]
    public void OplsAppsTabIsNoWayWithNoSettingsFile()
    {
        Assert.Empty(BayWays.Of(WithApps(Info("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, WithoutBay))));
    }

    [Fact]
    public void OplsAppsTabIsNoWayWhenNothingStartsOpl()
    {
        var info = Info("1", "fmcb|" + FreeHdBootCnf);
        Assert.Empty(BayWays.Of(WithApps(info, FileOf(FreeHdBootCnf, Menu(Browser)), FileOf(DiskSettings, "app_mode=1\r\n"))));

        // Nor without Loadout Bay in OPL's Apps.
        Assert.Empty(BayWays.Of(OplScene(DiskSettings, "app_mode=1\r\n") with { Apps = [OplApp()] }));

        // Nor by an OPL that isn't there: its folder is in OPL's APPS without it.
        var empty = new PsApp("OPL", "Open PS2 Loader", "OPNPS2LD.ELF", 0, null, null, null, false, false, [])
        {
            Path = SetupScenes.Apps + "/OPL",
            Files = [new PsAppFile(SetupScenes.Apps + "/OPL/title.cfg", 40)],
        };
        Assert.Empty(BayWays.Of(OplScene(DiskSettings, "app_mode=1\r\n") with { Apps = [BayApp(), empty] }));

        // Nor PS2BBL's way of running a file as a KELF.
        Assert.Empty(BayWays.Of(OplScene(DiskSettings, "app_mode=1\r\n", "$RUNKELF:" + OplItem)));
    }

    [Fact]
    public void AFileOnTheHardDiskCountsHddAsAuto()
    {
        // OPL that reads its settings from the hard disk starts it, whatever the file says.
        Assert.Equal([OplsApps], BayWays.Of(OplScene(DiskSettings, "hdd_mode=0\r\napp_mode=1\r\n")));
        Assert.Empty(BayWays.Of(OplScene(Card1Settings, "hdd_mode=0\r\napp_mode=1\r\n")));
    }

    [Fact]
    public void EachOplIsJudgedByTheFileItReads()
    {
        // Free HDBoot's menu starts OPL from the USB stick, which reads the stick's file, with Applications Start Mode off.
        var info = Info("1", "fmcb|" + FreeHdBootCnf);
        var stick = WithApps(
            info,
            FileOf(FreeHdBootCnf, Menu("OPL|mass:/OPL/OPNPS2LD.ELF")),
            FileOf(StickSettings, "hdd_mode=2\r\napp_mode=0\r\n"),
            FileOf(DiskSettings, "app_mode=1\r\n"));
        Assert.Empty(BayWays.Of(stick));

        // Started from the hard disk, OPL reads the hard disk's file before the stick's.
        var disk = WithApps(info, FileOf(FreeHdBootCnf, WithoutBay), FileOf(StickSettings, "hdd_mode=2\r\napp_mode=0\r\n"), FileOf(DiskSettings, "app_mode=1\r\n"));
        Assert.Equal([OplsApps], BayWays.Of(disk));
        Assert.True(BayWays.Sure(disk));
    }

    [Fact]
    public void WithNoKnownLauncherOplsAppsTabCountsByItsSettingsAlone()
    {
        // Loadout can't see what starts OPL, so OPL's Apps tab may be the way, never surely.
        var none = WithBayApp(PlusOplInfo, FileOf(DiskSettings, "app_mode=1\r\n"));
        Assert.Equal([OplsApps + NotSure], BayWays.Of(none));
        Assert.False(BayWays.Sure(none));
        Assert.Empty(BayWays.Of(WithBayApp(PlusOplInfo, FileOf(DiskSettings, "app_mode=0\r\n"))));
        Assert.Empty(BayWays.Of(Snapshot(FileOf(DiskSettings, "app_mode=1\r\n"))));
        Assert.Empty(BayWays.Of(WithBayApp(PlusOplInfo)));

        // So turning it off is refused there.
        Assert.True(BayWays.Refuses(none, After(DiskSettings, "app_mode=0\r\n")));

        // PSBBN's start-up alone has no menu either, nor a launcher whose memory card isn't in.
        Assert.Equal(
            [OplsApps + NotSure],
            BayWays.Of(WithBayApp(PlusOplInfo + "launcher=osdmbr|" + Osdmbr + "\napa_jail=1\n", FixtureFile(Osdmbr, "PSBBN-OSDMBR.CNF"), FileOf(DiskSettings, "app_mode=1\r\n"))));
        Assert.Equal([OplsApps + NotSure], BayWays.Of(WithBayApp(PlusOplInfo + "launcher=fmcb|" + Card1Fmcb + "\n", FileOf(DiskSettings, "app_mode=1\r\n"))));
    }

    [Fact]
    public void WithConfigUnparsedTheSame()
    {
        // Loadout can't see the start-up: nothing is sure, and every way that may be real counts, OPL's Apps tab by its
        // settings alone and the menu's own item too.
        var info = Info("1", "fmcb|" + FreeHdBootCnf) + "config_unparsed=1\n";
        var unparsed = WithBayApp(info, FileOf(FreeHdBootCnf, Menu("Loadout Bay|" + BayItem)), FileOf(DiskSettings, "app_mode=1\r\n"));
        Assert.Equal(["Free HDBoot's menu" + NotSure, OplsApps + NotSure], BayWays.Of(unparsed));
        Assert.False(BayWays.Sure(unparsed));
        Assert.True(BayWays.Refuses(unparsed, After(DiskSettings, "app_mode=0\r\n")));

        // With Applications Start Mode off, the menu's item is still a way, so a version of the menu without it is refused.
        var off = WithBayApp(info, FileOf(FreeHdBootCnf, WithBay), FileOf(DiskSettings, "app_mode=0\r\n"));
        Assert.Equal(["Free HDBoot's menu" + NotSure], BayWays.Of(off));
        Assert.True(BayWays.Refuses(off, After(FreeHdBootCnf, WithoutBay)));
    }

    [Fact]
    public void TwoCandidateFilesCountSurelyOnlyWhenBothHaveTheItem()
    {
        // FreeMcBoot may read the USB stick's file or memory card 1's.
        var info = Info("unknown", "fmcb|" + Card1Fmcb, "fmcb|" + StickFmcb);
        Assert.True(BayWays.Sure(WithBayApp(info, FileOf(Card1Fmcb, WithBay), FileOf(StickFmcb, WithBay))));

        // Only one has it: it may be the way, not surely, so taking it from there is refused.
        var one = WithBayApp(info, FileOf(Card1Fmcb, WithBay), FileOf(StickFmcb, WithoutBay));
        Assert.Equal(["FreeMcBoot's menu"], BayWays.Of(one));
        Assert.False(BayWays.Sure(one));
        Assert.True(BayWays.Refuses(one, After(Card1Fmcb, WithoutBay)));

        // Files whose other items differ count when both have it.
        Assert.True(BayWays.Sure(WithBayApp(info, FileOf(Card1Fmcb, WithBay), FileOf(StickFmcb, Menu("Loadout Bay|" + BayItem, HddProof)))));

        // PS2BBL's boot folder's file, or the file after it.
        var ps2bbl = Info("0", "ps2bbl|" + Ps2bblCard, "ps2bbl|" + Ps2bblBoot);
        var button = "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\nLK_L2_E1 = " + BayItem + "\r\n" + Ps2bblHddProof;
        Assert.True(BayWays.Sure(WithBayApp(ps2bbl, FileOf(Ps2bblCard, button), FileOf(Ps2bblBoot, button))));
        var half = WithBayApp(ps2bbl, FileOf(Ps2bblCard, button), FileOf(Ps2bblBoot, "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\n"));
        Assert.Equal(["PS2BBL's buttons"], BayWays.Of(half));
        Assert.False(BayWays.Sure(half));
    }

    [Fact]
    public void TheSticksFileAndTheOneReadWhileItIsOutCountSurelyOnlyWhenBothHaveTheItem()
    {
        // Free HDBoot reads the USB stick's file while the stick is in, and the hard disk's while it is out; the PS2 may
        // start either way.
        var info = Info("1", "fmcb|" + StickFreeHdb, "fmcb|" + FreeHdBootCnf);
        var both = WithBayApp(info, FileOf(StickFreeHdb, WithBay), FileOf(FreeHdBootCnf, WithBay));
        Assert.Equal(["Free HDBoot's menu"], BayWays.Of(both));
        Assert.True(BayWays.Sure(both));
        Assert.False(BayWays.Sure(WithBayApp(info, FileOf(StickFreeHdb, WithBay), FileOf(FreeHdBootCnf, WithoutBay))));

        // So taking it from the hard disk's file is refused while the stick's still has it: the stick may be taken out.
        Assert.True(BayWays.Refuses(both, After(FreeHdBootCnf, WithoutBay)));

        // Only the file read while the stick is out has it: that may be the way, so taking it away is refused too.
        var outOnly = WithBayApp(info, FileOf(StickFreeHdb, Menu(Browser)), FileOf(FreeHdBootCnf, WithBay));
        Assert.False(BayWays.Sure(outOnly));
        Assert.True(BayWays.Refuses(outOnly, After(FreeHdBootCnf, WithoutBay)));

        // A file below those two Free HDBoot never reads.
        var card = WithBayApp(
            Info("1", "fmcb|" + StickFreeHdb, "fmcb|" + FreeHdBootCnf, "fmcb|mc0:/SYS-CONF/FREEHDB.CNF"),
            FileOf(StickFreeHdb, WithBay),
            FileOf(FreeHdBootCnf, WithBay),
            FileOf("mc0:/SYS-CONF/FREEHDB.CNF", WithoutBay));
        Assert.True(BayWays.Sure(card));
    }

    [Fact]
    public void EachSituationHasItsOwnRoute()
    {
        // With the USB stick in, Free HDBoot shows the stick's menu, with Loadout Bay's item; with it out, the hard
        // disk's, which starts OPL with its Apps tab on: Loadout Bay can be started either way.
        var now = WithApps(
            Info("1", "fmcb|" + StickFreeHdb, "fmcb|" + FreeHdBootCnf),
            FileOf(StickFreeHdb, Menu("Loadout Bay|" + BayItem)),
            FileOf(FreeHdBootCnf, WithoutBay),
            FileOf(DiskSettings, "app_mode=1\r\n"));
        Assert.True(BayWays.Sure(now));
        Assert.Equal(["Free HDBoot's menu", OplsApps], BayWays.Of(now));

        // Taking either away is refused; a change to neither isn't.
        Assert.True(BayWays.Refuses(now, After(StickFreeHdb, Menu("Browser|mass:/BOOT/BOOT.ELF"))));
        Assert.True(BayWays.Refuses(now, After(DiskSettings, "app_mode=0\r\n")));
        Assert.False(BayWays.Refuses(now, After(DiskSettings, "app_mode=1\r\nusb_mode=1\r\n")));
    }

    [Fact]
    public void AFileLoadoutBayCouldntReadIsNeverSure()
    {
        // FreeMcBoot may read the USB stick's file or memory card 1's, which couldn't be read: nothing through them is
        // sure, but the stick's item may be the way, so taking it away is refused.
        var sibling = WithBayApp(Info("unknown", "fmcb|" + Card1Fmcb, "fmcb|" + StickFmcb), Busy(Card1Fmcb), FileOf(StickFmcb, WithBay));
        Assert.Equal(["FreeMcBoot's menu"], BayWays.Of(sibling));
        Assert.False(BayWays.Sure(sibling));
        Assert.True(BayWays.Refuses(sibling, After(StickFmcb, WithoutBay)));

        // A sure way elsewhere stands beside it.
        var whole = WithBayApp(Info("1", "fmcb|" + Card1Fmcb, "fmcb|" + FreeHdBootCnf), Busy(Card1Fmcb), FileOf(FreeHdBootCnf, WithBay));
        Assert.Equal(["Free HDBoot's menu"], BayWays.Of(whole));
        Assert.True(BayWays.Sure(whole));
        Assert.True(BayWays.Refuses(whole, After(FreeHdBootCnf, WithoutBay)));
    }

    [Fact]
    public void AnUnreadableLauncherFileMayHoldOplsAppsTabButNeverSurely()
    {
        // FreeMcBoot's file on memory card 1 couldn't be read, so it may start OPL: OPL's Apps tab may be a way, by its
        // settings alone. It isn't a sure one, so taking Free HDBoot's item for Loadout Bay away is refused.
        var now = WithBayApp(
            Info("1", "fmcb|" + Card1Fmcb, "fmcb|" + FreeHdBootCnf),
            Busy(Card1Fmcb),
            FileOf(FreeHdBootCnf, Menu("Loadout Bay|" + BayItem)),
            FileOf(DiskSettings, "app_mode=1\r\n"));
        Assert.Equal(["Free HDBoot's menu", OplsApps + NotSure], BayWays.Of(now));
        Assert.True(BayWays.Sure(now));
        Assert.True(BayWays.Refuses(now, After(FreeHdBootCnf, Menu(Browser))));
    }

    [Fact]
    public void AnUnreadablePs2bblFileLeavesAChainedMenusItemAWay()
    {
        // Whether PS2BBL's file starts FreeMcBoot is unknown: FreeMcBoot's item may be the way, so taking it away is refused.
        var now = WithBayApp(
            Info("0", "ps2bbl|" + Ps2bblCard, "fmcb|" + Card1Fmcb),
            new SetupFile(Ps2bblCard, null, false, false, "The memory card in slot 1 reported an error."),
            FileOf(Card1Fmcb, Menu("Loadout Bay|" + BayItem)));
        Assert.Equal(["FreeMcBoot's menu" + NotSure], BayWays.Of(now));
        Assert.False(BayWays.Sure(now));
        Assert.True(BayWays.Refuses(now, After(Card1Fmcb, Menu(Browser))));
    }

    [Fact]
    public void AnUnreadableSettingsFileLeavesOplsAppsTabAWay()
    {
        // OPL's settings file couldn't be read, so its Apps tab may be on: the menu's OPL item may be the way, so taking it
        // away is refused.
        var now = WithApps(Info("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, WithoutBay), Busy(DiskSettings));
        Assert.Equal([OplsApps + NotSure], BayWays.Of(now));
        Assert.False(BayWays.Sure(now));
        Assert.True(BayWays.Refuses(now, After(FreeHdBootCnf, Menu(Browser))));
    }

    [Fact]
    public void AnOplLoadoutCantSeeIsNeverSure()
    {
        // Free HDBoot's own menu (FREEHDB-1966.CNF) starts OPL from memory cards, the USB stick, another partition and
        // OPL's APPS, where Loadout sees none here, with Loadout Bay's item added and OPL's settings on the hard disk:
        // taking the item away is refused, as OPL's Apps tab may not be there.
        var disk = MenuFile.Parse(MenuFamily.FreeHdBoot, Fixture("FREEHDB-1966.CNF")).Add("Loadout Bay", [BayItem], []);
        var now = WithBayApp(Info("1", "fmcb|" + FreeHdBootCnf), new SetupFile(FreeHdBootCnf, disk.ToBytes(), false, false, null), FileOf(DiskSettings, "app_mode=1\r\n"));
        Assert.Equal(["Free HDBoot's menu", OplsApps + NotSure], BayWays.Of(now));
        Assert.True(BayWays.Refuses(now, After(FreeHdBootCnf, disk.Remove(BayAt(disk)).ToBytes())));

        // The same with FreeMcBoot's own card menu (FREEMCB-1966.CNF), whose item isn't sure either: nothing else in it
        // names the hard disk, so Loadout can't be sure that FreeMcBoot starts programs from there.
        var card = MenuFile.Parse(MenuFamily.FreeMcBoot, Fixture("FREEMCB-1966.CNF")).Add("Loadout Bay", [BayItem], []);
        var cardNow = WithBayApp(Info("0", "fmcb|" + Card1Fmcb), new SetupFile(Card1Fmcb, card.ToBytes(), false, false, null), FileOf(DiskSettings, "app_mode=1\r\n"));
        Assert.Equal(["FreeMcBoot's menu" + NotSure, OplsApps + NotSure], BayWays.Of(cardNow));
        Assert.True(BayWays.Refuses(cardNow, After(Card1Fmcb, card.Remove(BayAt(card)).ToBytes())));

        // The item added goes above the items those files number 98 to 100.
        static int BayAt(MenuFile file) => file.Items.ToList().FindIndex(item => item.Name == "Loadout Bay");
    }

    [Fact]
    public void FreeMcBootBesideAPs2bblFileIsNeverSure()
    {
        // FreeMcBoot may start by its own exploit beside a PS2BBL file that doesn't start it: its item may be the way, not
        // surely, so taking it away is refused.
        var now = WithBayApp(
            Info("0", "ps2bbl|" + Ps2bblCard, "fmcb|" + Card1Fmcb),
            FileOf(Ps2bblCard, "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\n"),
            FileOf(Card1Fmcb, Menu("Loadout Bay|" + BayItem)));
        Assert.Equal(["FreeMcBoot's menu" + NotSure], BayWays.Of(now));
        Assert.False(BayWays.Sure(now));
        Assert.True(BayWays.Refuses(now, After(Card1Fmcb, Menu(Browser))));
    }

    [Fact]
    public void AFileWithoutTheVersionLineMayHoldAWay()
    {
        // FreeMcBoot 1.8 skips such a file; Free HDBoot, closed source, may not: its item may be the way, so a version of
        // the file without it is refused.
        var noVersion = "hacked_OSDSYS = 1\r\nname_OSDSYS_ITEM_1 = Loadout Bay\r\npath1_OSDSYS_ITEM_1 = " + BayItem + "\r\n";
        var now = WithBayApp(Info("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, noVersion));
        Assert.Equal(["Free HDBoot's menu" + NotSure], BayWays.Of(now));
        Assert.False(BayWays.Sure(now));
        Assert.True(BayWays.Refuses(now, After(FreeHdBootCnf, "hacked_OSDSYS = 1\r\n")));
    }

    [Fact]
    public void OsdmbrsButtonsMayHoldAWay()
    {
        // OSDMenu MBR's own buttons may start Loadout Bay, beside HOSDMenu's menu: a version without that button is refused.
        var info = Info("1", "fmcb|" + HosdMenu, "osdmbr|" + Osdmbr);
        var now = WithBayApp(info, FileOf(HosdMenu, OsdMenu("Browser|hdd0:__common/BOOT.ELF")), FileOf(Osdmbr, "boot_auto = $HOSDSYS\r\nboot_cross = " + BayItem + "\r\n"));
        Assert.Equal(["OSDMenu's start-up" + NotSure], BayWays.Of(now));
        Assert.False(BayWays.Sure(now));
        Assert.True(BayWays.Refuses(now, After(Osdmbr, "boot_auto = $HOSDSYS\r\n")));

        // A button's arguments start nothing.
        Assert.Empty(BayWays.Of(WithBayApp(info, FileOf(HosdMenu, OsdMenu("Browser|hdd0:__common/BOOT.ELF")), FileOf(Osdmbr, "boot_auto = $HOSDSYS\r\nboot_auto_arg1 = " + BayItem + "\r\n"))));
    }

    [Fact]
    public void AMenuSwitchedOffCountsOnlyItsButtonsAndNotSurely()
    {
        var off = WithBay.Replace("hacked_OSDSYS = 1", "hacked_OSDSYS = 0", StringComparison.Ordinal);
        var snapshot = WithApps(Info("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, off + "LK_L2_E1 = " + BayItem + "\r\n"), FileOf(DiskSettings, "app_mode=1\r\n"));

        // Its items count for nothing; FreeMcBoot may still read its buttons whatever that setting says, so its button may
        // be the way, not surely, and a version without that button is refused.
        Assert.Equal(["Free HDBoot's buttons" + NotSure], BayWays.Of(snapshot));        Assert.Equal(["Free HDBoot's buttons" + NotSure], BayWays.Remaining(snapshot, After(DiskSettings, "app_mode=1\r\n")));
        Assert.False(BayWays.Sure(snapshot));
        Assert.True(BayWays.Refuses(snapshot, After(FreeHdBootCnf, off)));

        // Switched on, its item, its button and its OPL count, surely.
        Assert.Equal(
            ["Free HDBoot's menu", "Free HDBoot's buttons", OplsApps],
            BayWays.Of(snapshot.With(After(FreeHdBootCnf, WithBay + "LK_L2_E1 = " + BayItem + "\r\n"))));

        // OSDMenu's own switch.
        var osd = "OSDSYS_custom_menu = 0\r\n" + OsdMenu("Loadout Bay|" + BayItem);
        Assert.Empty(BayWays.Of(WithBayApp(Info("0", "fmcb|" + Card1OsdMenu), FileOf(Card1OsdMenu, osd))));
    }

    // PS2BBL's button starts FreeMcBoot from either card (mc?:), and FreeMcBoot's menu holds the
    // only way to Loadout Bay: erasing either card may take that chain with it, so both are refused.
    [Fact]
    public void ErasingEitherCardIsRefusedWhenAButtonChainsFromEitherCardToTheOnlyWay()
    {
        var scene = WithBayApp(
            Info("0", "ps2bbl|" + Ps2bblCard, "fmcb|" + Card1Fmcb),
            FileOf(Ps2bblCard, "LK_AUTO_E1 = mc?:/FMCBD-1.966/FMCBD-1.966.ELF\r\n"),
            FileOf(Card1Fmcb, Menu("Loadout Bay|" + BayItem, HddProof))) with
        {
            Card1 = true,
            Card2 = true,
        };

        foreach (var slot in new[] { 1, 0 })
        {
            Assert.True(BayWays.Erasing(scene, slot).Refused, "slot " + slot);
        }
    }

    [Fact]
    public void AChainedMenuCountsOnlyWhileAButtonStartsIt()
    {
        const string chain = "LK_AUTO_E1 = mc?:/FMCBD-1.966/FMCBD-1.966.ELF\r\nLK_CIRCLE_E1 = mc?:/APPS/OPNPS2LD.ELF\r\n";
        const string noChain = "LK_AUTO_E1 = mc?:/APPS/OPNPS2LD.ELF\r\n";
        const string bayButton = "LK_L2_E1 = " + BayItem + "\r\n" + Ps2bblHddProof;
        var bayMenu = FileOf(Card1Fmcb, Menu("Loadout Bay|" + BayItem, HddProof));
        var info = Info("0", "ps2bbl|" + Ps2bblCard, "fmcb|" + Card1Fmcb);

        // PS2BBL's entry for no button starts FreeMcBoot from a memory card, where Loadout doesn't see its program: that
        // entry and FreeMcBoot's item may be the way, not surely.
        var chained = WithBayApp(info, FileOf(Ps2bblCard, chain), bayMenu);
        Assert.Equal(["FreeMcBoot's menu" + NotSure, "PS2BBL's button that starts FreeMcBoot" + NotSure], BayWays.Of(chained));
        Assert.False(BayWays.Sure(chained));

        // Taking that entry away takes FreeMcBoot's menu with it, and moving it is taking it from its button: refused.
        Assert.True(BayWays.Refuses(chained, After(Ps2bblCard, noChain)));
        Assert.True(BayWays.Refuses(chained, After(Ps2bblCard, noChain + "LK_R1_E1 = mc?:/FMCBD-1.966/FMCBD-1.966.ELF\r\n")));

        // With PS2BBL's own button for Loadout Bay, which is sure, neither is.
        var own = WithBayApp(info, FileOf(Ps2bblCard, chain + bayButton), bayMenu);
        Assert.True(BayWays.Sure(own));
        Assert.False(BayWays.Refuses(own, After(Ps2bblCard, noChain + bayButton)));

        // UMCS's card as it comes, PS2BBL's entry for no button starting FreeMcBoot from both files PS2BBL may read.
        var umcs = WithBayApp(
            Info("0", "ps2bbl|" + Ps2bblCard, "ps2bbl|" + Ps2bblBoot, "fmcb|" + Card1Fmcb),
            FixtureFile(Ps2bblCard, "UMCS-PS2BBL.INI"),
            FixtureFile(Ps2bblBoot, "UMCS-CONFIG.INI"),
            bayMenu);
        Assert.Equal(["FreeMcBoot's menu" + NotSure, "PS2BBL's button that starts FreeMcBoot" + NotSure], BayWays.Of(umcs));
        Assert.True(BayWays.Refuses(umcs, After(Card1Fmcb, Menu(Browser))));

        // Without PS2BBL, FreeMcBoot's menu counts as it is.
        var alone = WithBayApp(Info("0", "fmcb|" + Card1Fmcb), bayMenu);
        Assert.Equal(["FreeMcBoot's menu"], BayWays.Of(alone));
        Assert.True(BayWays.Sure(alone));
    }

    [Fact]
    public void ThePs2IsJudgedAsAWhole()
    {
        var both = WithBayApp(Info("1", "fmcb|" + Card1Fmcb, "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, WithBay), FileOf(Card1Fmcb, WithBay));
        Assert.Equal(["Free HDBoot's menu", "FreeMcBoot's menu"], BayWays.Of(both));

        // Removing Loadout Bay's item from FreeMcBoot's menu is allowed while Free HDBoot's still has one.
        Assert.False(BayWays.Refuses(both, After(Card1Fmcb, WithoutBay)));
        Assert.True(BayWays.Refuses(both, new Dictionary<string, byte[]?> { [Card1Fmcb] = Latin1(WithoutBay), [FreeHdBootCnf] = Latin1(WithoutBay) }));
    }

    [Fact]
    public void RemovingTheLastWayIsRefused()
    {
        var now = WithBayApp(Info("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, WithBay));
        var menu = MenuFile.Parse(MenuFamily.FreeHdBoot, Latin1(WithBay));
        Assert.Equal("Loadout Bay", menu.Items[1].Name);

        Assert.True(BayWays.Refuses(now, After(FreeHdBootCnf, menu.Remove(1).ToBytes())));
        Assert.True(BayWays.Refuses(now, After(FreeHdBootCnf, (byte[]?)null)));

        // Renaming or moving it keeps it.
        Assert.False(BayWays.Refuses(now, After(FreeHdBootCnf, menu.Rename(1, "Loadout").ToBytes())));
        Assert.False(BayWays.Refuses(now, After(FreeHdBootCnf, menu.Move(1, 0).ToBytes())));
    }

    [Fact]
    public void RenamingOrMovingTheBaysItemIsNeverRefused()
    {
        // Nothing is sure here (FreeMcBoot may read the USB stick's file, which lacks the item), so a way's identity
        // decides: what it starts, its file, its path and its button, never the item's number or name.
        var text = Menu("Open PS2 Loader|" + OplItem, "Loadout Bay|" + BayItem, Browser);
        var now = WithBayApp(Info("unknown", "fmcb|" + Card1Fmcb, "fmcb|" + StickFmcb), FileOf(Card1Fmcb, text), FileOf(StickFmcb, WithoutBay));
        Assert.False(BayWays.Sure(now));
        var menu = MenuFile.Parse(MenuFamily.FreeMcBoot, Latin1(text));

        Assert.False(BayWays.Refuses(now, After(Card1Fmcb, menu.Rename(1, "Loadout").ToBytes())));
        Assert.False(BayWays.Refuses(now, After(Card1Fmcb, menu.Move(1, 0).ToBytes())));
        Assert.False(BayWays.Refuses(now, After(Card1Fmcb, menu.Move(1, 2).ToBytes())));
        Assert.True(BayWays.Refuses(now, After(Card1Fmcb, menu.Remove(1).ToBytes())));
    }

    [Fact]
    public void AChangeThatRemovesNoWayIsNeverRefused()
    {
        // The same PS2, where nothing is sure: another item renamed, moved or removed takes no way away.
        var text = Menu("Open PS2 Loader|" + OplItem, "Loadout Bay|" + BayItem, Browser);
        var now = WithBayApp(Info("unknown", "fmcb|" + Card1Fmcb, "fmcb|" + StickFmcb), FileOf(Card1Fmcb, text), FileOf(StickFmcb, WithoutBay));
        var menu = MenuFile.Parse(MenuFamily.FreeMcBoot, Latin1(text));
        Assert.False(BayWays.Refuses(now, After(Card1Fmcb, menu.Rename(2, "wLaunchELF").ToBytes())));
        Assert.False(BayWays.Refuses(now, After(Card1Fmcb, menu.Move(2, 0).ToBytes())));
        Assert.False(BayWays.Refuses(now, After(Card1Fmcb, menu.Remove(2).ToBytes())));

        // OPL's Apps tab through an OPL Loadout doesn't see: a BDM setting changed takes no way away, Applications off does.
        const string settings = "hdd_mode=2\r\napp_mode=1\r\n";
        var opl = WithBayApp(Info("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, WithoutBay), FileOf(DiskSettings, settings));
        Assert.Equal([OplsApps + NotSure], BayWays.Of(opl));
        Assert.False(BayWays.Refuses(opl, After(DiskSettings, Changed(settings, OplSettings.BdmKey, "1"))));
        Assert.True(BayWays.Refuses(opl, After(DiskSettings, Changed(settings, OplSettings.AppsKey, "0"))));
    }

    [Fact]
    public void WithNoWayYetNothingIsRefused()
    {
        // Loadout Bay runs only from the first-install stick: no menu starts it, and OPL's Apps tab is off.
        var now = WithBayApp(
            Info("1", "fmcb|" + FreeHdBootCnf) + "bay=mass0:/loadout-bay.elf\n", FileOf(FreeHdBootCnf, WithoutBay), FileOf(DiskSettings, "app_mode=0\r\n"));
        Assert.Empty(BayWays.Of(now));
        Assert.False(BayWays.Any(now));
        Assert.False(BayWays.Sure(now));

        Assert.False(BayWays.Refuses(now, After(FreeHdBootCnf, Menu(Browser))));
        Assert.False(BayWays.Refuses(now, After(DiskSettings, "app_mode=0\r\nhdd_mode=0\r\n")));
    }

    [Fact]
    public void TurningApplicationsOffIsRefusedOnlyWhenItWasTheLastWay()
    {
        const string settings = "hdd_mode=1\r\napp_mode=1\r\n";
        var only = OplScene(DiskSettings, settings);
        Assert.True(BayWays.Refuses(only, After(DiskSettings, Changed(settings, OplSettings.AppsKey, "0"))));

        // HDD (APA) Start Mode off counts only off the hard disk.
        Assert.False(BayWays.Refuses(only, After(DiskSettings, Changed(settings, OplSettings.HddKey, "0"))));
        var card = OplScene(Card1Settings, settings);
        Assert.True(BayWays.Refuses(card, After(Card1Settings, Changed(settings, OplSettings.HddKey, "0"))));

        // With Loadout Bay's own item too, it isn't refused.
        var also = WithApps(Info("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, WithBay), FileOf(DiskSettings, settings));
        Assert.Equal(["Free HDBoot's menu", OplsApps], BayWays.Of(also));
        Assert.False(BayWays.Refuses(also, After(DiskSettings, Changed(settings, OplSettings.AppsKey, "0"))));
    }

    [Fact]
    public void ALaterPathIsSureOnlyBehindPathsSeenMissing()
    {
        // Free HDBoot tries an item's paths in turn: behind a file that may be there, Loadout Bay's path may be the way.
        var info = Info("1", "fmcb|" + FreeHdBootCnf);
        var behindUnknown = WithBayApp(info, FileOf(FreeHdBootCnf, Menu("Loadout Bay|mc?:/BOOT/OLD.ELF") + "path2_OSDSYS_ITEM_1 = " + BayItem + "\r\n"));
        Assert.Equal(["Free HDBoot's menu" + NotSure], BayWays.Of(behindUnknown));
        Assert.False(BayWays.Sure(behindUnknown));

        // Behind a file Loadout sees missing in OPL's APPS, it is sure.
        var behindMissing = WithBayApp(info, FileOf(FreeHdBootCnf, Menu("Loadout Bay|" + BayFolder.Replace("hdd0:+OPL", "hdd0:+OPL:pfs:", StringComparison.Ordinal) + "/OLD.ELF") + "path2_OSDSYS_ITEM_1 = " + BayItem + "\r\n"));
        Assert.True(BayWays.Sure(behindMissing));
    }

    [Fact]
    public void APathStartsShowsMissingByTheFoldersTheReadListedStillComesFirst()
    {
        // STARTS shows OLD.ELF missing, as the read listed both memory cards without it; the rule takes only paths Loadout
        // sees missing in OPL's APPS, so Free HDBoot may start OLD.ELF, and Loadout Bay's path behind it is no sure way.
        // Turning Applications off would leave none: refused.
        const string old = "mc?:/BOOT/OLD.ELF";
        var info = Info("1", "fmcb|" + FreeHdBootCnf);
        var item = Menu("Open PS2 Loader|" + OplItem, "Loadout Bay|" + old) + "path2_OSDSYS_ITEM_2 = " + BayItem + "\r\n";
        var now = CardsListed(WithApps(info, FileOf(FreeHdBootCnf, item), FileOf(DiskSettings, "app_mode=1\r\n")));
        Assert.EndsWith(" · missing: Free HDBoot doesn't show it", MenuTargets.Starts([old], [], now, "Free HDBoot"), StringComparison.Ordinal);
        Assert.Equal(["Free HDBoot's menu" + NotSure, OplsApps], BayWays.Of(now));
        Assert.True(BayWays.Refuses(now, After(DiskSettings, "app_mode=0\r\n")));

        // FunTuna's own file names mc?:/BOOT/POWEROFF,ELF, a name Loadout Bay's folder list leaves out: it may be in a
        // BOOT folder listed empty, and the PS2 then starts it, not Loadout Bay.
        const string comma = "mc?:/BOOT/POWEROFF,ELF";
        var listedEmpty = CardsListed(
            WithApps(info, FileOf(FreeHdBootCnf, item.Replace(old, comma, StringComparison.Ordinal)), FileOf(DiskSettings, "app_mode=1\r\n")),
            ("mc0:/", ["SYS-CONF", "BOOT"]),
            ("mc0:/BOOT", []),
            ("mc1:/", ["BOOT"]),
            ("mc1:/BOOT", []));
        Assert.Equal(["Free HDBoot's menu" + NotSure, OplsApps], BayWays.Of(listedEmpty));
        Assert.True(BayWays.Refuses(listedEmpty, After(DiskSettings, "app_mode=0\r\n")));
    }

    [Fact]
    public void AnAutoEntryStartsShowsMissingByTheFoldersTheReadListedMayStillStart()
    {
        // LK_Auto's first entry, AUTO.ELF, shows missing in STARTS by the read's listings of both memory cards; to the rule
        // FreeMcBoot may start it and never show its menu, so the menu's item for Loadout Bay isn't sure, and taking away its
        // button, which is, is refused.
        const string auto = "mc?:/BOOT/AUTO.ELF";
        var menu = Menu("Loadout Bay|" + BayItem) + "LK_Auto_E1 = " + auto + "\r\nLK_Auto_E2 = OSDSYS\r\n";
        var now = CardsListed(WithBayApp(Info("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, menu + "LK_L2_E1 = " + BayItem + "\r\n")));
        Assert.EndsWith(" · missing: Free HDBoot doesn't show it", MenuTargets.Starts([auto], [], now, "Free HDBoot"), StringComparison.Ordinal);
        Assert.Equal(["Free HDBoot's menu" + NotSure, "Free HDBoot's buttons"], BayWays.Of(now));
        Assert.True(BayWays.Refuses(now, After(FreeHdBootCnf, menu)));
        Assert.False(BayWays.Sure(now.With(After(FreeHdBootCnf, menu))));
    }

    [Fact]
    public void APs2bblEntryStartsShowsMissingByTheFoldersTheReadListedMayStillStart()
    {
        // PS2BBL's entry for no button tries AUTO.ELF, which STARTS shows missing by the read's listings, before FreeMcBoot
        // in OPL's APPS: to the rule PS2BBL may start AUTO.ELF, so FreeMcBoot's menu isn't sure, and taking away PS2BBL's
        // own button for Loadout Bay is refused.
        const string auto = "mc?:/BOOT/AUTO.ELF";
        var freeMcBoot = new PsApp("FMCBD-1.966", "FreeMcBoot", "FMCBD-1.966.ELF", 5000, new string('d', 64), null, null, false, false, [])
        {
            Path = SetupScenes.Apps + "/FMCBD-1.966",
            Files = [new PsAppFile(SetupScenes.Apps + "/FMCBD-1.966/FMCBD-1.966.ELF", 5000)],
            LauncherOnly = true,
        };
        var chain = "LK_AUTO_E1 = " + auto + "\r\nLK_AUTO_E2 = hdd0:+OPL:pfs:/APPS/FMCBD-1.966/FMCBD-1.966.ELF\r\n" + Ps2bblHddProof;
        var now = CardsListed(
            Snapshot(Info("0", "ps2bbl|" + Ps2bblCard, "fmcb|" + Card1Fmcb), FileOf(Ps2bblCard, chain + "LK_L2_E1 = " + BayItem + "\r\n"), FileOf(Card1Fmcb, Menu("Loadout Bay|" + BayItem, HddProof)))
                with { Apps = [BayApp(), freeMcBoot] });
        Assert.EndsWith(" · missing", MenuTargets.Starts([auto], [], now, "PS2BBL"), StringComparison.Ordinal);
        Assert.True(BayWays.Sure(now));
        Assert.True(BayWays.Refuses(now, After(Ps2bblCard, chain)));
        Assert.Equal(
            ["FreeMcBoot's menu" + NotSure, "PS2BBL's button that starts FreeMcBoot" + NotSure],
            BayWays.Of(now.With(After(Ps2bblCard, chain))));
    }

    [Fact]
    public void AnOplStartsShowsMissingByTheFoldersTheReadListedMayStillBeAWay()
    {
        // OPL on a memory card, which STARTS shows missing by the read's listings of both cards: to the rule it may be there,
        // so OPL's Apps tab may be the way, and turning Applications off is refused while it is the only one.
        const string opl = "mc?:/APPS/OPNPS2LD.ELF";
        var info = Info("0", "fmcb|" + Card1Fmcb);
        var now = CardsListed(WithBayApp(info, FileOf(Card1Fmcb, Menu("Open PS2 Loader|" + opl, HddProof)), FileOf(DiskSettings, "app_mode=1\r\n")));
        Assert.EndsWith(" · missing: FreeMcBoot doesn't show it", MenuTargets.Starts([opl], [], now, "FreeMcBoot"), StringComparison.Ordinal);
        Assert.Equal([OplsApps + NotSure], BayWays.Of(now));
        Assert.True(BayWays.Refuses(now, After(DiskSettings, "app_mode=0\r\n")));

        // OPL in the card's own opl folder, where the read looked for OPL's OPL in its case and found none: it may be there.
        var lower = CardsListed(
            WithBayApp(info, FileOf(Card1Fmcb, Menu("Open PS2 Loader|mc?:/opl/OPNPS2LD.ELF", HddProof)), FileOf(DiskSettings, "app_mode=1\r\n")),
            ("mc0:/", ["SYS-CONF", "opl"]),
            ("mc1:/", ["opl"]));
        Assert.Equal([OplsApps + NotSure], BayWays.Of(lower));
        Assert.True(BayWays.Refuses(lower, After(DiskSettings, "app_mode=0\r\n")));
    }

    [Fact]
    public void ANamesCaseCountsWhereTheDeviceTellsCasesApart()
    {
        // The hard disk and the memory cards tell a name's case apart: in another case, the item may be the way, not surely.
        var upper = WithBayApp(Info("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, Menu("Loadout Bay|hdd0:+OPL:pfs:/APPS/Loadout-Bay/LOADOUT-BAY.ELF")));
        Assert.Equal(["Free HDBoot's menu" + NotSure], BayWays.Of(upper));
        Assert.False(BayWays.Sure(upper));
        var card = SlimInfo + "bay=mc0:/APPS/loadout-bay.elf\nlauncher=fmcb|" + Card1Fmcb + "\n";
        Assert.Equal(["FreeMcBoot's menu" + NotSure], BayWays.Of(Snapshot(card, FileOf(Card1Fmcb, Menu("Loadout Bay|mc0:/apps/loadout-bay.elf")))));
        Assert.True(BayWays.Sure(Snapshot(card, FileOf(Card1Fmcb, Menu("Loadout Bay|mc0:/APPS/loadout-bay.elf")))));

        // The USB stick finds a name in any case.
        var stick = SlimInfo + "bay=mass0:/loadout-bay.elf\nlauncher=fmcb|" + Card1Fmcb + "\n";
        Assert.Equal(["FreeMcBoot's menu"], BayWays.Of(Snapshot(stick, FileOf(Card1Fmcb, Menu("Loadout Bay|mass:/LOADOUT-BAY.ELF"))) with { Stick = true }));
    }

    [Fact]
    public void EachLauncherIsSureOnlyOfItsOwnPathForms()
    {
        // FreeMcBoot writes the USB stick as mass:, not as OSDMenu's usb0: or mass0:.
        var info = SlimInfo + "bay=mass0:/loadout-bay.elf\nlauncher=fmcb|" + Card1Fmcb + "\n";
        Assert.Equal(["FreeMcBoot's menu" + NotSure], BayWays.Of(Snapshot(info, FileOf(Card1Fmcb, Menu("Loadout Bay|usb0:/loadout-bay.elf"))) with { Stick = true }));
        Assert.Equal(["FreeMcBoot's menu" + NotSure], BayWays.Of(Snapshot(info, FileOf(Card1Fmcb, Menu("Loadout Bay|mass0:/loadout-bay.elf"))) with { Stick = true }));

        // Nor the hard disk as HOSDMenu's hdd0:<partition>/.
        Assert.Equal(
            ["Free HDBoot's menu" + NotSure],
            BayWays.Of(WithBayApp(Info("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, Menu("Loadout Bay|hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf")))));
    }

    [Fact]
    public void WhetherLoadoutCanSeeTheStartUpIsDecidedOnThePs2AsItIs()
    {
        // Loadout sees Free HDBoot's file now: its file gone doesn't turn OPL's Apps tab into a way by its settings alone.
        var now = WithBayApp(Info("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, Menu("Loadout Bay|" + BayItem)), FileOf(DiskSettings, "app_mode=1\r\n"));
        Assert.Equal(["Free HDBoot's menu"], BayWays.Of(now));
        Assert.True(BayWays.Refuses(now, After(FreeHdBootCnf, (byte[]?)null)));

        // Loadout doesn't see a launcher's file now (its memory card wasn't in): OPL's Apps tab counts by its settings
        // alone, and still does once the file is there, so a change that brings the file takes no way away.
        var unseen = WithBayApp(Info("1", "fmcb|" + Card1Fmcb), FileOf(DiskSettings, "app_mode=1\r\n"));
        Assert.Equal([OplsApps + NotSure], BayWays.Of(unseen));
        Assert.False(BayWays.Refuses(unseen, After(Card1Fmcb, Menu(Browser))));
    }

    [Fact]
    public void AnOplLoadoutDoesntKnowByNameMayStillBeAWay()
    {
        // UMCS's own OPL (APP_OPL/OPL.ELF), uOPL and an OPL in a renamed folder of OPL's APPS may each be the way, never
        // surely, so turning Applications Start Mode off is refused while one is the only way.
        var info = Info("0", "fmcb|" + Card1Fmcb);
        foreach (var path in (string[])["mc?:/APP_OPL/OPL.ELF", "mc?:/APPS/UOPL.ELF", "hdd0:+OPL:pfs:/APPS/OPL-Mine/LAUNCHER.ELF"])
        {
            var now = WithBayApp(info, FileOf(Card1Fmcb, Menu("Open PS2 Loader|" + path, HddProof)), FileOf(DiskSettings, "app_mode=1\r\n"));
            Assert.Equal([OplsApps + NotSure], BayWays.Of(now));
            Assert.True(BayWays.Refuses(now, After(DiskSettings, "app_mode=0\r\n")));
        }

        // Seen in OPL's APPS, an OPL Loadout doesn't know is still not a sure one.
        var mine = new PsApp("OPL-Mine", "My OPL", "LAUNCHER.ELF", 6000, new string('c', 64), null, null, false, false, [])
        {
            Path = SetupScenes.Apps + "/OPL-Mine",
            Files = [new PsAppFile(SetupScenes.Apps + "/OPL-Mine/LAUNCHER.ELF", 6000)],
        };
        var seen = OplScene(DiskSettings, "app_mode=1\r\n", "hdd0:+OPL:pfs:/APPS/OPL-Mine/LAUNCHER.ELF") with { Apps = [BayApp(), mine] };
        Assert.Equal([OplsApps + NotSure], BayWays.Of(seen));
        Assert.False(BayWays.Sure(seen));

        // Another app's ELF in an OPL folder is no OPL, nor Loadout Bay's own file in one.
        Assert.Empty(BayWays.Of(WithBayApp(info, FileOf(Card1Fmcb, Menu("wLaunchELF|mc?:/OPL/WLE_ISR.ELF")), FileOf(DiskSettings, "app_mode=1\r\n"))));
        var stickBay = WithBayApp(info + "bay=mass0:/OPL/loadout-bay.elf\n", FileOf(Card1Fmcb, Menu("Loadout Bay|mass:/OPL/loadout-bay.elf")), FileOf(DiskSettings, "app_mode=1\r\n"));
        Assert.Equal(["FreeMcBoot's menu"], BayWays.Of(stickBay with { Stick = true }));
    }

    [Fact]
    public void AMenuItemIsSureOnlyWhileTheMenuIsSurelyShown()
    {
        // FreeMcBoot 1.8 (launcher2.c check_exec_paths) starts its LK_Auto entries first and shows its menu only when they
        // reach OSDSYS: a file that boots straight into OPL never shows Loadout Bay's item, so turning Applications Start
        // Mode off is refused.
        var info = Info("1", "fmcb|" + FreeHdBootCnf);
        var straight = WithApps(info, FileOf(FreeHdBootCnf, Menu("Loadout Bay|" + BayItem) + "LK_Auto_E1 = " + OplItem + "\r\n"), FileOf(DiskSettings, "app_mode=1\r\n"));
        Assert.Equal(["Free HDBoot's menu" + NotSure, OplsApps], BayWays.Of(straight));
        Assert.True(BayWays.Refuses(straight, After(DiskSettings, "app_mode=0\r\n")));

        // With LK_Auto_E1 = OSDSYS, or behind entries Loadout sees missing, the menu shows: the item is sure.
        var menu = WithApps(info, FileOf(FreeHdBootCnf, Menu("Loadout Bay|" + BayItem) + "LK_Auto_E1 = OSDSYS\r\n"), FileOf(DiskSettings, "app_mode=1\r\n"));
        Assert.False(BayWays.Refuses(menu, After(DiskSettings, "app_mode=0\r\n")));
        Assert.True(BayWays.Sure(WithBayApp(info, FileOf(FreeHdBootCnf, Menu("Loadout Bay|" + BayItem) + "LK_Auto_E1 = " + BayFolder.Replace("hdd0:+OPL", "hdd0:+OPL:pfs:", StringComparison.Ordinal) + "/OLD.ELF\r\nLK_Auto_E2 = OSDSYS\r\n"))));

        // Behind a program that may be there, or the disc it may boot, it may not.
        Assert.False(BayWays.Sure(WithBayApp(info, FileOf(FreeHdBootCnf, Menu("Loadout Bay|" + BayItem) + "LK_Auto_E1 = mc?:/BOOT/AUTO.ELF\r\nLK_Auto_E2 = OSDSYS\r\n"))));
        Assert.False(BayWays.Sure(WithBayApp(info, FileOf(FreeHdBootCnf, Menu("Loadout Bay|" + BayItem) + "LK_Auto_E1 = FASTBOOT\r\nLK_Auto_E2 = OSDSYS\r\n"))));

        // With no LK_Auto entry FreeMcBoot shows its menu, unless Debug_Screen is on, which shows a green screen instead.
        Assert.True(BayWays.Sure(WithBayApp(info, FileOf(FreeHdBootCnf, Menu("Loadout Bay|" + BayItem) + "Debug_Screen = 0\r\n"))));
        Assert.False(BayWays.Sure(WithBayApp(info, FileOf(FreeHdBootCnf, Menu("Loadout Bay|" + BayItem) + "Debug_Screen = 1\r\n"))));
    }

    [Fact]
    public void AChangeThatLeavesASureWayInDoubtIsRefused()
    {
        // Loadout Bay's item is sure now; each of these would leave it a way that may be real, nothing more.
        var now = WithBayApp(Info("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, WithBay));
        Assert.True(BayWays.Sure(now));
        Assert.True(BayWays.Refuses(now, After(FreeHdBootCnf, WithBay.Replace("CNF_version = 1\r\n", string.Empty, StringComparison.Ordinal))));
        Assert.True(BayWays.Refuses(now, After(FreeHdBootCnf, Menu("Open PS2 Loader|" + OplItem, "Loadout Bay|mc?:/BOOT/OLD.ELF") + "path2_OSDSYS_ITEM_2 = " + BayItem + "\r\n")));

        // OPL's Apps tab is sure now; a settings file Loadout can't read would leave it in doubt.
        const string settings = "hdd_mode=2\r\napp_mode=1\r\n";
        var opl = OplScene(DiskSettings, settings);
        Assert.True(BayWays.Sure(opl));
        Assert.True(BayWays.Refuses(opl, After(DiskSettings, settings + "OPL settings\r\n")));

        // A change that keeps it sure isn't refused.
        Assert.False(BayWays.Refuses(opl, After(DiskSettings, Changed(settings, OplSettings.BdmKey, "1"))));
    }

    [Fact]
    public void AFileLoadoutCantReadEveryLineOfIsNeverSure()
    {
        // A key that looks like an item's in another spelling: the launcher may read the file otherwise.
        var odd = WithBayApp(Info("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, WithBay + "name_OSDSYS_ITEM_01 = Old\r\n"));
        Assert.Equal(["Free HDBoot's menu" + NotSure], BayWays.Of(odd));
        Assert.False(BayWays.Sure(odd));

        var ps2bbl = WithBayApp(Info("0", "ps2bbl|" + Ps2bblCard), FileOf(Ps2bblCard, "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\nLK_Auto_E2 = mc?:/BOOT/OLD.ELF\r\nLK_L2_E1 = " + BayItem + "\r\n" + Ps2bblHddProof));
        Assert.Equal(["PS2BBL's buttons" + NotSure], BayWays.Of(ps2bbl));
    }

    [Fact]
    public void OplsAppsTabIsSureOnlyWithLoadoutBaysFileInItsOwnCase()
    {
        // title.cfg names LOADOUT-BAY.ELF, and the hard disk holds loadout-bay.elf: OPL's Apps tab lists a file it may not
        // start, so it is a way that may be real, not a sure one; BayIsInOplsApps compares in any case.
        var scene = OplScene(DiskSettings, "app_mode=1\r\n") with { Apps = [BayApp(boot: "LOADOUT-BAY.ELF"), OplApp()] };
        Assert.True(BayWays.BayIsInOplsApps(scene));
        Assert.Equal([OplsApps + NotSure], BayWays.Of(scene));
        Assert.False(BayWays.Sure(scene));
    }

    [Fact]
    public void ALaunchersFileThatIsntThereLeavesOplsAppsTabAWay()
    {
        // FreeMcBoot's file on memory card 1 is listed, but the card isn't in: it may start OPL, so OPL's Apps tab may be a
        // way by its settings alone, never a sure one.
        var now = WithBayApp(
            Info("1", "fmcb|" + Card1Fmcb, "fmcb|" + FreeHdBootCnf),
            FileOf(FreeHdBootCnf, Menu("Loadout Bay|mc?:/BOOT/OLD.ELF") + "path2_OSDSYS_ITEM_1 = " + BayItem + "\r\n"),
            FileOf(DiskSettings, "app_mode=1\r\n"));
        Assert.Equal(["Free HDBoot's menu" + NotSure, OplsApps + NotSure], BayWays.Of(now));
        Assert.True(BayWays.Refuses(now, After(DiskSettings, "app_mode=0\r\n")));
    }

    [Fact]
    public void ACardLaunchersHardDiskPathIsSureOnlyWhereItStartsFromTheHardDisk()
    {
        // FreeMcBoot on memory card 1 whose file names the hard disk nowhere else: Loadout can't be sure it starts programs
        // from there (LauncherConfigs' rule for adding Loadout Bay's item).
        var info = Info("0", "fmcb|" + Card1Fmcb);
        var alone = WithBayApp(info, FileOf(Card1Fmcb, Menu("Loadout Bay|" + BayItem)));
        Assert.Equal(["FreeMcBoot's menu" + NotSure], BayWays.Of(alone));
        Assert.False(BayWays.Sure(alone));
        Assert.True(BayWays.Sure(WithBayApp(info, FileOf(Card1Fmcb, Menu("Loadout Bay|" + BayItem, HddProof)))));

        // PS2BBL on memory card 1 the same.
        var ps2bbl = Info("0", "ps2bbl|" + Ps2bblCard);
        Assert.False(BayWays.Sure(WithBayApp(ps2bbl, FileOf(Ps2bblCard, "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\nLK_L2_E1 = " + BayItem + "\r\n"))));
        Assert.True(BayWays.Sure(WithBayApp(ps2bbl, FileOf(Ps2bblCard, "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\nLK_L2_E1 = " + BayItem + "\r\n" + Ps2bblHddProof))));
    }

    [Fact]
    public void OnlyOplAppsTellsWhenTurningApplicationsOffWouldBeRefused()
    {
        Assert.True(BayWays.OnlyOplApps(OplScene(DiskSettings, "app_mode=1\r\n")));
        Assert.True(BayWays.OnlyOplApps(WithBayApp(PlusOplInfo, FileOf(DiskSettings, "app_mode=1\r\n"))));
        Assert.True(BayWays.OnlyOplApps(WithBayApp(Info("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, WithoutBay), FileOf(DiskSettings, "app_mode=1\r\n"))));
        Assert.False(BayWays.OnlyOplApps(WithApps(Info("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, WithBay), FileOf(DiskSettings, "app_mode=1\r\n"))));
        Assert.False(BayWays.OnlyOplApps(WithBayApp(Info("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, WithBay))));
        Assert.False(BayWays.OnlyOplApps(OplScene(DiskSettings, "app_mode=0\r\n")));
    }

    [Fact]
    public void BayIsInOplsAppsNeedsItsFile()
    {
        Assert.True(BayWays.BayIsInOplsApps(Snapshot() with { Apps = [BayApp()] }));
        Assert.False(BayWays.BayIsInOplsApps(Snapshot() with { Apps = [BayApp(elf: false)] }));
        Assert.False(BayWays.BayIsInOplsApps(Snapshot()));

        // Another app's folder with Loadout Bay's file in it isn't Loadout Bay's.
        Assert.False(BayWays.BayIsInOplsApps(Snapshot() with { Apps = [BayApp() with { IsLoadoutBay = false }] }));
    }

    [Fact]
    public void ErasingACardRefusesWhenItHoldsTheLastWay()
    {
        // Free HDBoot's menu on the hard disk starts Loadout Bay from memory card 2's BOOT, the only way.
        var info = Info("1", "fmcb|" + FreeHdBootCnf) + "bay=mc1:/BOOT/loadout-bay.elf\n";
        var card2 = Snapshot(info, FileOf(FreeHdBootCnf, Menu("Loadout Bay|mc1:/BOOT/loadout-bay.elf"))) with { Card1 = true, Card2 = true };
        Assert.True(BayWays.Sure(card2));
        var erased = BayWays.Erasing(card2, 1);
        Assert.True(erased.Refused);
        Assert.Equal(["Free HDBoot's menu"], erased.Gone);
        var other = BayWays.Erasing(card2, 0);
        Assert.False(other.Refused);
        Assert.Empty(other.Gone);

        // The PS2 itself isn't changed.
        Assert.Equal(["Free HDBoot's menu"], BayWays.Of(card2));
    }

    // ---- What is deleted by its path ----

    [Theory]
    [InlineData("hdd0:+OPL/APPS/Loadout-Bay", true)]
    [InlineData("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf", true)]
    [InlineData("hdd0:+OPL/APPS", true)]
    [InlineData("hdd0:+OPL", true)]
    [InlineData("hdd0:__sysconf/FMCB/FREEHDB.CNF", true)]
    [InlineData("hdd0:__sysconf/FMCB", true)]
    [InlineData("hdd0:+OPL/APPS/OPL", false)]
    [InlineData("hdd0:+OPL/APPS/Loadout", false)]
    [InlineData("hdd0:+OPL/APPS/Loadout-Bay/old", false)]
    [InlineData("mass0:/APPS", false)]
    public void RemovingWhatTheOnlyWayNeedsIsRefused(string path, bool refused)
    {
        var scene = WithApps(Info("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, WithBay));
        Assert.True(BayWays.Sure(scene));

        var removed = BayWays.Removing(scene, [path]);

        Assert.Equal((refused, refused), (removed.Refused, removed.Gone.Count > 0));
        Assert.True(BayWays.Sure(scene));
    }

    [Theory]
    [InlineData("hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF", true)]
    [InlineData("hdd0:+OPL/APPS/OPL", true)]
    [InlineData("hdd0:+OPL/APPS/Loadout-Bay/title.cfg", true)]
    [InlineData("hdd0:+OPL/conf_opl.cfg", true)]
    [InlineData("hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF.bak", false)]
    [InlineData("hdd0:+OPL/CFG", false)]
    public void RemovingWhatOplsAppsTabNeedsIsRefusedWhereThatIsTheWay(string path, bool refused)
    {
        var scene = WithApps(
            Info("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, Menu("Open PS2 Loader|" + OplItem)), FileOf(DiskSettings, "hdd_mode=1\r\napp_mode=1\r\n"));
        Assert.True(BayWays.Sure(scene));

        Assert.Equal(refused, BayWays.Removing(scene, [path]).Refused);
    }

    // Loadout Bay's folder isn't listed without its title.cfg: its file may be there, and is a way that may be real until it goes.
    [Fact]
    public void RemovingLoadoutBaysFileFromAFolderTheReadDidntListIsRefused()
    {
        var scene = Snapshot(Info("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, WithBay));

        Assert.True(BayWays.Removing(scene, ["hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf"]).Refused);
        Assert.False(BayWays.Removing(scene, ["hdd0:+OPL/APPS/other"]).Refused);
    }

    // Each alone leaves the other way; both together leave none.
    [Fact]
    public void RemovingTwoPathsIsJudgedWithBothGone()
    {
        var info = Info("1", "fmcb|" + FreeHdBootCnf) + "bay=mc0:/BOOT/loadout-bay.elf\n";
        var scene = Snapshot(info, FileOf(FreeHdBootCnf, Menu("One|mc0:/BOOT/loadout-bay.elf", "Two|hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf")))
            with { Card1 = true, Apps = [BayApp()] };
        const string OnDisk = "hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf";
        const string OnCard = "mc0:/BOOT/loadout-bay.elf";
        Assert.True(BayWays.Sure(scene));

        Assert.False(BayWays.Removing(scene, [OnDisk]).Refused);
        Assert.False(BayWays.Removing(scene, [OnCard]).Refused);
        Assert.True(BayWays.Removing(scene, [OnDisk, OnCard]).Refused);
        Assert.True(BayWays.Removing(scene, [OnCard, OnDisk]).Refused);
    }

    [Theory]
    [InlineData("mass:/APPS/X.ELF", "mass0:/apps", true, true)]
    [InlineData("usb:/APPS/X.ELF", "mass0:/APPS/X.ELF", true, true)]
    [InlineData("mass1:/APPS/X.ELF", "mass0:/APPS/X.ELF", false, false)]
    [InlineData("mc0:/BOOT/X.ELF", "mc0:/BOOT", true, true)]
    [InlineData("MC0:/BOOT/X.ELF", "mc0:/BOOT", true, true)]
    [InlineData("mc0:/BOOT/X.ELF", "mc0:/boot", false, true)]
    [InlineData("mc0:/BOOT2/X.ELF", "mc0:/BOOT", false, false)]
    [InlineData("mc1:/BOOT/X.ELF", "mc0:/BOOT", false, false)]
    [InlineData("mc?:/BOOT/X.ELF", "mc1:/BOOT", false, true)]
    [InlineData("$RUNKELF:mc0:/BOOT/X.KELF", "mc0:/BOOT/X.KELF", true, true)]
    [InlineData("hdd0:+OPL:pfs:/A B/X.ELF", "hdd0:+OPL/A B/X.ELF", true, true)]
    [InlineData("hdd0:+OPL:pfs:/A%/X.ELF", "hdd0:+OPL/A%25", true, true)]
    [InlineData("mc0:/A", "mc0:/A/X.ELF", false, false)]
    [InlineData("$OSDSYS", "mc0:/", false, false)]
    public void ALaunchersPathIsHeldGoneAtAPathAndUnderIt(string value, string gone, bool isGone, bool maybe)
    {
        var scene = Snapshot() with { Gone = ["hdd0:+ELSEWHERE", gone] };

        Assert.Equal((isGone, maybe), (MenuTargets.IsHeldGone(value, scene), MenuTargets.MayBeHeldGone(value, scene)));
        Assert.Equal(isGone, MenuTargets.IsThere(value, scene) == false);
    }

    [Fact]
    public void ErasingTheCardOplReadsItsSettingsFromRefusesWhenItsAppsTabIsTheWay()
    {
        // Memory card 1's OPL folder hides memory card 2's, and its settings keep OPL's Apps tab on; memory card 2's keep it off.
        var scene = WithApps(
            Info("1", "fmcb|" + FreeHdBootCnf),
            FileOf(FreeHdBootCnf, Menu("Open PS2 Loader|" + OplItem)),
            FileOf(Card1Settings, "hdd_mode=1\r\napp_mode=1\r\n"),
            FileOf("mc1:/OPL/conf_opl.cfg", "hdd_mode=1\r\napp_mode=0\r\n"));
        Assert.True(BayWays.Sure(scene));
        var erased = BayWays.Erasing(scene, 0);
        Assert.True(erased.Refused);
        Assert.Equal([OplsApps], erased.Gone);

        // Memory card 2's settings, which OPL skips, can go.
        Assert.False(BayWays.Erasing(scene, 1).Refused);
    }

    [Fact]
    public void ErasingACardThatTurnsASureWayIntoOneThatMayBeIsRefused()
    {
        // Once memory card 1's settings are gone, OPL reads memory card 2's, which Loadout Bay couldn't read: its Apps tab
        // may be on, but not surely.
        var scene = WithApps(
            Info("1", "fmcb|" + FreeHdBootCnf),
            FileOf(FreeHdBootCnf, Menu("Open PS2 Loader|" + OplItem)),
            FileOf(Card1Settings, "hdd_mode=1\r\napp_mode=1\r\n"),
            new SetupFile("mc1:/OPL/conf_opl.cfg", null, false, false, "The memory card in slot 2 reported an error.")) with { Card2 = true, Card2HasOplFolder = true };
        Assert.True(BayWays.Sure(scene));
        var erased = BayWays.Erasing(scene, 0);
        Assert.True(erased.Refused);
        Assert.Equal([OplsApps], erased.Gone);
    }

    [Fact]
    public void ErasingACardRefusesNothingWithoutAWayOrWithASureOneLeft()
    {
        // No way at all before.
        var none = Snapshot(Info("1"), FileOf(Card1Settings, "hdd_mode=1\r\napp_mode=1\r\n"));
        Assert.Empty(BayWays.Of(none));
        Assert.False(BayWays.Erasing(none, 0).Refused);
        Assert.Empty(BayWays.Erasing(none, 0).Gone);

        // A sure way on the hard disk stays: FreeMcBoot's menu on memory card 1 goes, and nothing is refused.
        var both = WithBayApp(
            Info("1", "fmcb|" + FreeHdBootCnf, "fmcb|" + Card1Fmcb),
            FileOf(FreeHdBootCnf, WithBay),
            FileOf(Card1Fmcb, Menu("Loadout Bay|" + BayItem, HddProof)));
        Assert.True(BayWays.Sure(both));
        var erased = BayWays.Erasing(both, 0);
        Assert.False(erased.Refused);
        Assert.Equal(["FreeMcBoot's menu"], erased.Gone);
    }

    [Fact]
    public void ErasingACardTakesTheCopiesOfFilesOnItThatAnyCardPathNames()
    {
        // An item names mc?:, and Loadout Bay runs from memory card 1, which the launcher tries first: erasing memory card 1
        // takes the copy it starts, erasing memory card 2 doesn't.
        var info = Info("1", "fmcb|" + FreeHdBootCnf) + "bay=mc0:/APPS/loadout-bay.elf\n";
        var either = Snapshot(info, FileOf(FreeHdBootCnf, Menu("Loadout Bay|mc?:/APPS/loadout-bay.elf"))) with { Card1 = true, Card2 = true };
        Assert.True(BayWays.Sure(either));
        Assert.True(BayWays.Erasing(either, 0).Refused);
        Assert.False(BayWays.Erasing(either, 1).Refused);

        // A path on the card erased is missing, so the launcher goes on to the item's next path; an mc?: path isn't, as the
        // launcher then tries memory card 2, which may hold that file: Loadout Bay on the hard disk behind it isn't sure.
        var behind = "name_OSDSYS_ITEM_2 = Either\r\npath1_OSDSYS_ITEM_2 = mc?:/BOOT/X.ELF\r\npath2_OSDSYS_ITEM_2 = " + BayItem + "\r\n";
        var two = WithBayApp(info, FileOf(FreeHdBootCnf, Menu("Loadout Bay|mc0:/APPS/loadout-bay.elf") + behind)) with { Card1 = true, Card2 = true };
        Assert.True(BayWays.Sure(two));
        Assert.True(BayWays.Erasing(two, 0).Refused);
        var exact = "name_OSDSYS_ITEM_2 = Either\r\npath1_OSDSYS_ITEM_2 = mc0:/BOOT/X.ELF\r\npath2_OSDSYS_ITEM_2 = " + BayItem + "\r\n";
        var one = WithBayApp(info, FileOf(FreeHdBootCnf, Menu("Loadout Bay|mc0:/APPS/loadout-bay.elf") + exact)) with { Card1 = true, Card2 = true };
        Assert.False(BayWays.Erasing(one, 0).Refused);
    }

    /// <summary>
    /// An mc?: path stays unknown where the launcher goes on to an item's next path, but the program a way
    /// runs through, an OPL there, counts as gone with either card, as either may be the one holding it.
    /// </summary>
    [Fact]
    public void ErasingACardTakesAWayThroughAProgramAnyCardPathNames()
    {
        // FreeMcBoot on memory card 1 starts OPL from either card, FreeMcBoot's usual form, and Loadout Bay is in OPL's Apps.
        var scene = WithBayApp(Info("0", "fmcb|" + Card1Fmcb), FileOf(Card1Fmcb, Menu("OPL|mc?:/APPS/OPNPS2LD.ELF")), FileOf(DiskSettings, "app_mode=1\r\n")) with
        {
            Card1 = true,
            Card2 = true,
        };
        Assert.Equal([OplsApps + NotSure], BayWays.Of(scene));
        foreach (var slot in new[] { 1, 0 })
        {
            var erased = BayWays.Erasing(scene, slot);
            Assert.True(erased.Refused);
            Assert.Equal([OplsApps + NotSure], erased.Gone);
        }

        // With OPL on the hard disk too, surely started, its way stays: nothing is refused.
        var disk = WithApps(
            Info("0", "fmcb|" + Card1Fmcb),
            FileOf(Card1Fmcb, Menu("OPL|mc?:/APPS/OPNPS2LD.ELF", "OPL on the hard disk|" + OplItem, HddProof)),
            FileOf(DiskSettings, "app_mode=1\r\n")) with
        {
            Card1 = true,
            Card2 = true,
        };
        Assert.True(BayWays.Sure(disk));
        Assert.False(BayWays.Erasing(disk, 1).Refused);
    }

    // Loadout Bay started from the stick, the menu's item naming a copy in a third place.
    [Theory]
    [InlineData("hdd0:__common:pfs:/Loadout/loadout-bay.elf", "hdd0:__common/Loadout")]
    [InlineData("hdd0:+OPL2:pfs:/APPS/Loadout-Bay/LOADOUT-BAY.ELF", "hdd0:+OPL2")]
    [InlineData("mc?:/APPS/loadout-bay.elf", "mc1:/APPS")]
    public void ACopyOfLoadoutBayInAThirdPlaceMayBeAWay(string item, string folder)
    {
        var ps2 = Snapshot(Info("1", "fmcb|" + FreeHdBootCnf) + "bay=mass0:/loadout-bay.elf\n", FileOf(FreeHdBootCnf, Menu("Loadout Bay|" + item))) with { Stick = true };

        Assert.Equal(["Free HDBoot's menu" + NotSure], BayWays.Of(ps2));
        Assert.False(BayWays.Sure(ps2));
        Assert.True(BayWays.NamesBay(ps2, item));
        Assert.True(BayWays.Refuses(ps2, After(FreeHdBootCnf, Menu(Browser))));
        var gone = BayWays.Removing(ps2, [folder]);
        Assert.True(gone.Refused);
        Assert.Equal(["Free HDBoot's menu" + NotSure], gone.Gone);

        // Another program there is no way, nor a file of that name that a KELF's runner is given.
        Assert.Empty(BayWays.Of(Snapshot(Info("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, Menu("Program|hdd0:__common:pfs:/Loadout/other.elf")))));
        Assert.Empty(BayWays.Of(Snapshot(Info("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, Menu("Program|$RUNKELF:" + item)))));
    }

    // A copy in a third place that the read's own listing doesn't have is no way, so its old item can go.
    [Fact]
    public void AnItemForACopyTheListingsDontHaveIsNoWay()
    {
        var old = Snapshot(Info("0", "fmcb|" + Card1Fmcb) + "bay=mass0:/loadout-bay.elf\n", FileOf(Card1Fmcb, Menu("Old|mc1:/APPS/loadout-bay.elf"))) with { Stick = true };
        Assert.Equal(["FreeMcBoot's menu" + NotSure], BayWays.Of(old));

        var listed = CardsListed(old);
        Assert.Empty(BayWays.Of(listed));
        Assert.False(BayWays.Refuses(listed, After(Card1Fmcb, Menu(Browser))));

        // Where the folder is there and wasn't read, it still may be.
        Assert.Single(BayWays.Of(CardsListed(old, ("mc1:/", ["APPS"]))));
    }
}
