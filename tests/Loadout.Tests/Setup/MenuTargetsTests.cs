using Loadout.Apps;
using Loadout.Bay;
using Loadout.Persistence;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

public sealed class MenuTargetsTests : IDisposable
{
    private const string BayPath = "hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf";

    private const string OplPath = "hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF";

    private const string WLaunchElfPath = "hdd0:+OPL:pfs:/APPS/wLaunchELF/BOOT.ELF";

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-menu-targets-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    // A real PS2's hard disk, read as PS2 Setup reads it, with wLaunchELF in OPL's Apps tab too, and a launcher's settings
    // naming a program in a folder OPL's APPS doesn't have (APPS/Gone/GONE.ELF), as Loadout Bay tells them.
    private async Task<SetupSnapshot> OwnersAsync()
    {
        using var bay = OwnersFreeHdBoot()
            .WithFile(SetupScenes.Apps + "/wLaunchELF/title.cfg", Latin1("title=wLaunchELF\nboot=BOOT.ELF\n"))
            .WithFile(SetupScenes.Apps + "/wLaunchELF/BOOT.ELF", AppFixtures.Elf(4000, 73));
        bay.ConsoleInfo += "launch=" + SetupScenes.Apps + "/Gone/GONE.ELF\n";
        return await ReadAsync(bay, new LoaderFileStore(Path.Combine(_root, "loadout.sqlite")));
    }

    private static string[] Args(string args) => args.Length == 0 ? [] : args.Split(' ');

    [Fact]
    public async Task AnAppOnTheHardDiskReadsByItsTitle()
    {
        var snapshot = await OwnersAsync();

        Assert.Equal("wLaunchELF, on the hard disk", MenuTargets.Words(WLaunchElfPath, [], snapshot));
        Assert.Equal("Open PS2 Loader, on the hard disk", MenuTargets.Words(OplPath, [], snapshot));
        Assert.Equal("HDLGameInstaller, on the hard disk", MenuTargets.Words("hdd0:+OPL:pfs:/APPS/HDLGameInstaller/HDLGameInstaller.elf", [], snapshot));
        Assert.Equal("Loadout Bay, on the hard disk", MenuTargets.Words(BayPath, [], snapshot));

        // Another file in an app's folder is a file, and so is one that isn't in OPL's APPS.
        Assert.Equal("OTHER.ELF on the hard disk", MenuTargets.Words("hdd0:+OPL:pfs:/APPS/OPL/OTHER.ELF", [], snapshot));
        Assert.Equal("BOOT.ELF on the hard disk", MenuTargets.Words("hdd0:__sysconf:pfs:/FMCB/BOOT.ELF", [], snapshot));
    }

    [Theory]
    [InlineData("mc?:/BOOT/BOOT.ELF", "BOOT.ELF on either memory card")]
    [InlineData("mc0:/BOOT/BOOT.ELF", "BOOT.ELF on memory card 1")]
    [InlineData("mc1:/APPS/OPNPS2LD.ELF", "OPNPS2LD.ELF on memory card 2")]
    [InlineData("mass:/BOOT/BOOT.ELF", "BOOT.ELF on the USB stick")]
    [InlineData("mass0:/WLE_ISR.ELF", "WLE_ISR.ELF on the USB stick")]
    [InlineData("usb:/apps/wLaunchELF.elf", "wLaunchELF.elf on the USB stick")]
    [InlineData("usb?:/apps/wLaunchELF.elf", "wLaunchELF.elf on the USB stick")]
    [InlineData("mass?:/apps/wLaunchELF.elf", "wLaunchELF.elf on the USB stick")]
    [InlineData("mmce?:/apps/wLaunchELF.elf", "wLaunchELF.elf on a memory card emulator's SD card")]
    [InlineData("ata:/APPS/APP_GSM/GSM.ELF", "GSM.ELF on the hard disk's exFAT part")]
    [InlineData("ata0:/APPS/APP_GSM/GSM.ELF", "GSM.ELF on the hard disk's exFAT part")]
    [InlineData("mx4sio:/BOOT.ELF", "BOOT.ELF on the SD card in slot 2")]
    [InlineData("massX:/BOOT.ELF", "BOOT.ELF on the SD card in slot 2")]
    [InlineData("xfrom:/osdmenu/BOOT.ELF", "BOOT.ELF in the PSX's own memory")]
    [InlineData("hdd1:+OPL:pfs:/APPS/X/X.ELF", "X.ELF on the second hard disk")]
    [InlineData("hdd0:__system/launcher/OPNPS2LD.ELF", "OPNPS2LD.ELF on the hard disk")]
    [InlineData("hdd0:__common:pfs:/POPS/BOOT.ELF", "BOOT.ELF on the hard disk")]
    public void AnyOtherFileReadsByNameAndPlace(string value, string words)
    {
        Assert.Equal(words, MenuTargets.Words(value, [], Snapshot()));
    }

    [Theory]
    [InlineData("OSDSYS", "", "The PS2's own menu")]
    [InlineData("$OSDSYS", "", "The PS2's own menu")]
    [InlineData("$CDVD", "", "The disc in the drive")]
    [InlineData("cdrom", "", "The disc in the drive")]
    [InlineData("cdrom", "-nologo", "The disc in the drive, without the PS2 logo")]
    [InlineData("cdrom", "-nologo -nogameid", "The disc in the drive, without the PS2 logo, -nogameid")]
    [InlineData("cdrom", "-dkwdrv", "The disc in the drive, -dkwdrv")]
    [InlineData("$CDVD_NO_PS2LOGO", "", "The disc in the drive, without the PS2 logo")]
    [InlineData("FASTBOOT", "", "The disc in the drive, at once")]
    [InlineData("dvd", "", "The DVD player")]
    [InlineData("$CREDITS", "", "PS2BBL's credits")]
    [InlineData("$HDDCHECKER", "", "The hard disk check")]
    [InlineData("POWEROFF", "", "Turns the PS2 off")]
    [InlineData("$PSBBN", "", "PSBBN")]
    [InlineData("$HOSDSYS", "", "The hard disk's own menu")]
    [InlineData("$XOSD", "", "The PSX's own menu")]
    [InlineData("rom0:TESTMODE", "", "A program in the PS2's own memory")]
    [InlineData("rom0:OSDSYS", "", "A program in the PS2's own memory")]
    [InlineData("$RUNKELF:mc?:/BOOT/BOOT.KELF", "", "BOOT.KELF on either memory card")]
    [InlineData("$OSDMENU", "", "$OSDMENU")]
    [InlineData("osdm:d0:3", "", "osdm:d0:3")]
    [InlineData("cdrom0:\\SLUS_200.02;1", "", "cdrom0:\\SLUS_200.02;1")]
    [InlineData("pfs0:/BOOT.ELF", "", "pfs0:/BOOT.ELF")]
    [InlineData("host:BOOT.ELF", "", "host:BOOT.ELF")]
    [InlineData("udpbd:/BOOT.ELF", "", "udpbd:/BOOT.ELF")]
    [InlineData("hdd0:+OSDMENU:PATINFO", "", "hdd0:+OSDMENU:PATINFO")]
    [InlineData("Something", "", "Something")]
    public void ValuesWithAMeaningOfTheirOwn(string value, string args, string words)
    {
        // Each meaning is the launcher's own (PS2BBL's src/main.c CheckPath, OSDMenu's README and launcher/README.md,
        // FreeMcBoot 1.8's launcher2.c); a value or device with none shows as written, never "on the hard disk".
        Assert.Equal(words, MenuTargets.Words(value, Args(args), Snapshot()));
    }

    [Fact]
    public void OtherPathsFollowAfterOr()
    {
        Assert.Equal(
            "BOOT.ELF on either memory card, or BOOT.ELF on the USB stick",
            MenuTargets.Starts(["mc?:/BOOT/BOOT.ELF", "mass:/BOOT/BOOT.ELF"], [], Snapshot(), "Free HDBoot"));
        Assert.Equal(
            "OPL.ELF on the USB stick, or OPNPS2LD.ELF on either memory card, or OPNPS2LD.ELF in PP.FHDB.APPS",
            MenuTargets.Starts(["mass:/UPDT/OPL.ELF", "mc?:/APPS/OPNPS2LD.ELF", "hdd0:PP.FHDB.APPS:pfs:/OPL/OPNPS2LD.ELF"], [], Snapshot(), "Free HDBoot"));
        Assert.Equal("The disc in the drive, without the PS2 logo", MenuTargets.Starts(["cdrom"], ["-nologo"], Snapshot(), "OSDMenu"));
        Assert.Equal(string.Empty, MenuTargets.Starts([], [], Snapshot(), "FreeMcBoot"));

        // Paths that read the same say it once: Free HDBoot's own HD Loader item.
        Assert.Equal(
            "HDLOADER.ELF on the USB stick, or HDLOADER.ELF on either memory card",
            MenuTargets.Starts(["mass:/BOOT/HDLOADER.ELF", "mc?:/BOOT/HDLOADER.ELF", "mc?:/B?DATA-SYSTEM/HDLOADER.ELF"], [], Snapshot(), "Free HDBoot"));
        Assert.Equal("The PS2's own menu", MenuTargets.Starts(["OSDSYS", "$OSDSYS"], [], Snapshot(), "PS2BBL"));
    }

    [Theory]
    [InlineData("mc?:/FMCBD-1.966/FMCBD-1.966.ELF", "FreeMcBoot")]
    [InlineData("mc0:/SYS_FMCBD-1.953/FMCB.ELF", "FreeMcBoot")]
    [InlineData("mc?:/OSDMENU/patcher.elf", "OSDMenu")]
    [InlineData("mc1:/SYS_OSDMENU/OSDMENU.ELF", "OSDMenu")]
    [InlineData("mc?:/BOOT/osdmenu.elf", "OSDMenu")]
    [InlineData("mass:/APPS/patcher.elf", "OSDMenu")]
    [InlineData("$RUNKELF:mc?:/FMCBD-1.966/FMCBD.XLF", "FreeMcBoot")]
    [InlineData("mc?:/BOOT/BOOT.ELF", null)]
    [InlineData("hdd0:__system:pfs:/osdmenu/hosdmenu.elf", null)]
    [InlineData("mc?:/APP_FMCBD/BOOT.ELF", null)]
    [InlineData("OSDSYS", null)]
    public void AChainedLauncherIsToldByItsFolderOrFile(string value, string? launcher)
    {
        // G5's folders (FMCBD-*, SYS_FMCBD-*, OSDMENU, SYS_OSDMENU) and files (osdmenu.elf, patcher.elf).
        Assert.Equal(launcher, MenuTargets.ChainedLauncher(value));
    }

    [Fact]
    public void AChainedLauncherReads()
    {
        Assert.Equal("FreeMcBoot, which shows its menu", MenuTargets.Words("mc?:/FMCBD-1.966/FMCBD-1.966.ELF", [], Snapshot()));
        Assert.Equal("OSDMenu, which shows its menu", MenuTargets.Words("mc?:/OSDMENU/patcher.elf", [], Snapshot()));
        Assert.Equal(
            "FreeMcBoot, which shows its menu, or OSDMenu, which shows its menu",
            MenuTargets.Starts(["mc?:/FMCBD-1.966/FMCBD-1.966.ELF", "mc?:/FMCBD-1.953/FMCBD-1.953.ELF", "mc?:/OSDMENU/patcher.elf"], [], Snapshot(), "PS2BBL"));
    }

    [Fact]
    public async Task AMissingAppSaysSo()
    {
        var snapshot = await OwnersAsync();
        const string gone = "hdd0:+OPL:pfs:/APPS/Gone/GONE.ELF";

        // A folder OPL's APPS doesn't have, a file an app's folder doesn't have: missing, by the launcher's own rule.
        Assert.Equal("GONE.ELF on the hard disk · missing", MenuTargets.Starts([gone], [], snapshot, "OSDMenu"));
        Assert.Equal("GONE.ELF on the hard disk · missing", MenuTargets.Starts([gone], [], snapshot, "PS2BBL"));
        Assert.Equal("GONE.ELF on the hard disk · missing: FreeMcBoot doesn't show it", MenuTargets.Starts([gone], [], snapshot, "FreeMcBoot"));
        Assert.Equal("GONE.ELF on the hard disk · missing: Free HDBoot doesn't show it", MenuTargets.Starts([gone], [], snapshot, "Free HDBoot"));
        Assert.Equal("GONE.ELF on the hard disk · missing: FunTuna doesn't show it", MenuTargets.Starts([gone], [], snapshot, "FunTuna"));
        Assert.Equal(
            "OTHER.ELF on the hard disk, or GONE.ELF on the hard disk · missing: Free HDBoot doesn't show it",
            MenuTargets.Starts(["hdd0:+OPL:pfs:/APPS/OPL/OTHER.ELF", gone], [], snapshot, "Free HDBoot"));

        // The row of such an item: in AppWarn, its tooltip what to do first, then its paths as written.
        Assert.True(MenuTargets.Missing([gone], snapshot));
        Assert.False(MenuTargets.Missing([OplPath], snapshot));
        Assert.False(MenuTargets.Missing([], snapshot));
        Assert.Equal("Free HDBoot hides this item: remove it, or put the program back.", MenuTargets.MissingAdvice("Free HDBoot"));
        Assert.Equal("Its program isn't on the PS2: remove it, or put the program back.", MenuTargets.MissingAdvice("PS2BBL"));
        var withGone = snapshot with
        {
            Files = new Dictionary<string, SetupFile>(snapshot.Files, StringComparer.OrdinalIgnoreCase)
            {
                [FreeHdBootCnf] = FileOf(FreeHdBootCnf, MenuText("Gone|" + gone, "Browser|OSDSYS")),
            },
        };
        var rows = MenuSession.From(StartupMenus.Of(withGone).Menus[0], withGone).Rows;
        Assert.True(rows[0].Missing);
        Assert.Equal("Free HDBoot hides this item: remove it, or put the program back.\n" + gone, rows[0].ToolTip);
        Assert.False(rows[1].Missing);
        Assert.Equal("OSDSYS", rows[1].ToolTip);

        // An app that is there, a path Loadout can't check (a card's, the stick's, another place on the hard disk), and a
        // value that is no file get none.
        Assert.Equal("Open PS2 Loader, on the hard disk", MenuTargets.Starts([OplPath], [], snapshot, "Free HDBoot"));
        Assert.Equal("BOOT.ELF on either memory card", MenuTargets.Starts(["mc?:/BOOT/BOOT.ELF"], [], snapshot, "Free HDBoot"));
        Assert.Equal(
            "GONE.ELF on the hard disk, or BOOT.ELF on either memory card",
            MenuTargets.Starts([gone, "mc?:/BOOT/BOOT.ELF"], [], snapshot, "Free HDBoot"));
        Assert.Equal("The PS2's own menu", MenuTargets.Starts(["OSDSYS"], [], snapshot, "Free HDBoot"));
    }

    [Fact]
    public async Task OnlyAFileInOplsAppsOnTheHardDiskIsToldThereOrNot()
    {
        var snapshot = await OwnersAsync();

        Assert.True(MenuTargets.IsThere(OplPath, snapshot));
        Assert.True(MenuTargets.IsThere(WLaunchElfPath, snapshot));
        Assert.True(MenuTargets.IsThere(BayPath, snapshot));
        Assert.True(MenuTargets.IsThere("$RUNKELF:" + OplPath, snapshot));
        Assert.True(MenuTargets.IsThere("hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF", snapshot));
        Assert.False(MenuTargets.IsThere("hdd0:+OPL:pfs:/APPS/OPL/OTHER.ELF", snapshot));
        Assert.False(MenuTargets.IsThere("hdd0:+OPL:pfs:/APPS/Gone/GONE.ELF", snapshot));

        // A file in a folder that isn't an app, which no launcher's settings name as a program, as an older item a copy on
        // this PC brings back: its folder could be there with no app in it, so Loadout can't tell.
        Assert.Null(MenuTargets.IsThere("hdd0:+OPL:pfs:/APPS/Old/OLD.ELF", snapshot));
        Assert.Null(MenuTargets.IsThere("hdd0:+OPL:pfs:/APPS/Gone/readme.txt", snapshot));
        Assert.Null(MenuTargets.IsThere("hdd0:+OPL:pfs:/APPS/GONE.ELF", snapshot));
        Assert.Null(MenuTargets.IsThere("hdd0:__sysconf:pfs:/FMCB/BOOT.ELF", snapshot));
        Assert.Null(MenuTargets.IsThere("mc?:/BOOT/BOOT.ELF", snapshot));
        Assert.Null(MenuTargets.IsThere("mass:/WLE_ISR.ELF", snapshot));
        Assert.Null(MenuTargets.IsThere("OSDSYS", snapshot));

        // Without OPL's partition Loadout can't tell, nor without the launchers' settings naming the file.
        Assert.Null(MenuTargets.IsThere("hdd0:+OPL:pfs:/APPS/Gone/GONE.ELF", Snapshot("romver=0160EC20020319\nhdd_boot=unknown\nopl_partition=\nopl_free=0\napa_jail=0\nlaunch=hdd0:+OPL/APPS/Gone/GONE.ELF\n")));
        Assert.Null(MenuTargets.IsThere("hdd0:+OPL:pfs:/APPS/Gone/GONE.ELF", Snapshot()));
        Assert.False(MenuTargets.IsThere("hdd0:+OPL:pfs:/APPS/Gone/GONE.ELF", Snapshot(PlusOplInfo + "launch=hdd0:+OPL/APPS/Gone/GONE.ELF\n")));
    }

    [Fact]
    public async Task AFileTheReadSawMissingFromItsFolderShowsMissing()
    {
        // Card 1 holds SYS-CONF (listed for OPL's
        // IPCONFIG.DAT) and a region folder, card 2 nothing, the stick a BOOT folder.
        using var bay = OwnersFreeHdBoot()
            .WithCard(2)
            .WithFile("mc0:/SYS-CONF/OTHER.ELF", AppFixtures.Elf(1000, 74))
            .WithFile("mc0:/BEDATA-SYSTEM/HDLOADER.ELF", AppFixtures.Elf(1000, 75))
            .WithFile("mass0:/BOOT/BOOT.ELF", AppFixtures.Elf(1000, 76))
            .WithFile("mass0:/WLE_ISR.ELF", AppFixtures.Elf(1000, 77));
        var snapshot = await ReadAsync(bay, new LoaderFileStore(Path.Combine(_root, "loadout.sqlite")));
        bool? There(string value) => MenuTargets.ShownThere(value, snapshot);

        // The rule that Loadout Bay stays startable doesn't take these: to it, a file outside OPL's APPS is unknown.
        Assert.Null(MenuTargets.IsThere("hdd0:__sysconf:pfs:/FMCB/FMCB_CFG.ELF", snapshot));
        Assert.Null(MenuTargets.IsThere("mc?:/BOOT/BOOT.ELF", snapshot));
        Assert.Null(MenuTargets.IsThere("mass:/APPS/X.ELF", snapshot));

        // Free HDBoot's own folder, listed for its settings: its file is there; the configurator isn't. In another case the
        // hard disk's folder may be another one, so the folder above it judges, which the read didn't list.
        Assert.True(There("hdd0:__sysconf:pfs:/FMCB/FREEHDB.CNF"));
        Assert.Null(There("hdd0:__sysconf:pfs:/fmcb/freehdb.cnf"));
        Assert.True(There("hdd0:__sysconf:pfs:/FMCB/freehdb.cnf"));
        Assert.False(There("hdd0:__sysconf:pfs:/FMCB/FMCB_CFG.ELF"));
        Assert.False(There("hdd0:__sysconf:pfs:/FMCB/BOOT.ELF"));
        Assert.Equal(
            "FMCB_CFG.ELF in __sysconf · missing: Free HDBoot doesn't show it",
            MenuTargets.Starts(["hdd0:__sysconf:pfs:/FMCB/FMCB_CFG.ELF"], [], snapshot, "Free HDBoot"));
        Assert.False(There("hdd0:+OPL:pfs:/OPNPS2LD.ELF"));

        // A card's root and its SYS-CONF: a folder that isn't there, and a file its listed folder doesn't hold, are missing.
        Assert.True(There("mc0:/SYS-CONF/OTHER.ELF"));
        Assert.False(There("mc0:/SYS-CONF/NONE.ELF"));
        Assert.False(There("mc0:/BOOT/BOOT.ELF"));
        Assert.False(There("mc1:/SYS-CONF/OTHER.ELF"));

        // Either card: missing only from both; a region folder there but not listed says nothing.
        Assert.False(There("mc?:/BOOT/BOOT.ELF"));
        Assert.True(There("mc?:/SYS-CONF/OTHER.ELF"));
        Assert.Null(There("mc?:/B?DATA-SYSTEM/HDLOADER.ELF"));
        Assert.Null(There("mc0:/BEDATA-SYSTEM/HDLOADER.ELF"));
        Assert.Equal("BOOT.ELF on either memory card · missing: Free HDBoot doesn't show it", MenuTargets.Starts(["mc?:/BOOT/BOOT.ELF"], [], snapshot, "Free HDBoot"));

        // The stick's root, in any case: its file there, a folder that isn't, and one that is but wasn't listed.
        Assert.True(There("mass:/WLE_ISR.ELF"));
        Assert.True(There("mass0:/wle_isr.elf"));
        Assert.False(There("mass:/APPS/X.ELF"));
        Assert.Null(There("mass:/BOOT/BOOT.ELF"));
        Assert.Equal("BOOT.ELF on the USB stick, or BOOT.ELF on either memory card", MenuTargets.Starts(["mass:/BOOT/BOOT.ELF", "mc?:/BOOT/BOOT.ELF"], [], snapshot, "Free HDBoot"));

        // Another device, or a device that isn't in, says nothing.
        Assert.Null(There("mmce0:/BOOT/BOOT.ELF"));
        Assert.Null(There("mass:/"));
        var noStick = await ReadAsync(OwnersFreeHdBoot(), new LoaderFileStore(Path.Combine(_root, "loadout.sqlite")));
        Assert.Null(MenuTargets.ShownThere("mass:/APPS/X.ELF", noStick));
        Assert.Null(MenuTargets.ShownThere("mc0:/BOOT/BOOT.ELF", noStick));
    }

    // What Free HDBoot and FreeMcBoot put in every menu: one of their programs in several of their places, or their configurator. What a person or
    // Loadout added has the one place its program is in, or another program.
    [Theory]
    [InlineData(true, "Free HDBoot", "mass:/BOOT/BOOT.ELF", "mc?:/BOOT/BOOT.ELF", "hdd0:__sysconf:pfs:/FMCB/BOOT.ELF")]
    [InlineData(true, "Free HDBoot", "mass:/BOOT/ESR.ELF", "mc?:/BOOT/ESR.ELF", "hdd0:__sysconf:pfs:/FMCB/ESR.ELF")]
    [InlineData(true, "FreeMcBoot", "mass:/BOOT/HDLOADER.ELF", "mc?:/BOOT/HDLOADER.ELF", "mc?:/B?DATA-SYSTEM/HDLOADER.ELF")]
    [InlineData(true, "FunTuna", "mass:/BOOT/SMS.ELF", "mc?:/BOOT/SMS.ELF", "mc?:/B?DATA-SYSTEM/SMS.ELF")]
    [InlineData(true, "Free HDBoot", "hdd0:__sysconf:pfs:/FMCB/FMCB_CFG.ELF")]
    [InlineData(true, "FreeMcBoot", "mc?:/SYS-CONF/FMCB_CFG.ELF")]
    [InlineData(false, "Free HDBoot", "mc?:/BOOT/BOOT.ELF")]
    [InlineData(false, "Free HDBoot", "mass:/BOOT/MINE.ELF", "mc?:/BOOT/MINE.ELF")]
    [InlineData(false, "Free HDBoot", "mass:/BOOT/ESR.ELF", "mc?:/BOOT/SMS.ELF")]
    [InlineData(false, "Free HDBoot", "mass:/BOOT/ESR.ELF", "hdd0:+OPL:pfs:/APPS/ESR/ESR.ELF")]
    [InlineData(false, "Free HDBoot", "hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF")]
    [InlineData(false, "OSDMenu", "mass:/BOOT/ESR.ELF", "mc?:/BOOT/ESR.ELF")]
    [InlineData(false, "PS2BBL", "mass:/BOOT/ESR.ELF", "mc?:/BOOT/ESR.ELF")]
    [InlineData(false, "Free HDBoot")]
    public void WhatALauncherPutsInEveryMenuIsItsOwn(bool own, string launcher, params string[] paths) =>
        Assert.Equal(own, MenuTargets.IsLaunchersOwn(paths, launcher));

    [Fact]
    public void ANameLoadoutBayCantListOrAnyUsbDeviceNeverShowsMissing()
    {
        // Both memory cards with a BOOT folder, listed, and the USB stick's root, listed, all of them empty: Loadout Bay's
        // folder list leaves out a name its paths can't carry (guard_name_ok), so such a file may be in a folder listed
        // without it, as FunTuna's own POWEROFF,ELF.
        var snapshot = Snapshot() with
        {
            Card1 = true,
            Card2 = true,
            Stick = true,
            Listings = new Dictionary<string, IReadOnlyList<BayPathEntry>?>(StringComparer.OrdinalIgnoreCase)
            {
                ["mc0:/"] = [new("BOOT", true, 0, null)],
                ["mc0:/BOOT"] = [new("FUNTUNA.CNF", false, 600, null)],
                ["mc1:/"] = [new("BOOT", true, 0, null)],
                ["mc1:/BOOT"] = [],
                ["mass0:/"] = [],
            },
        };
        bool? There(string value) => MenuTargets.ShownThere(value, snapshot);

        Assert.Null(There("mc?:/BOOT/POWEROFF,ELF"));
        Assert.Equal("POWEROFF,ELF on either memory card", MenuTargets.Starts(["mc?:/BOOT/POWEROFF,ELF"], [], snapshot, "FunTuna"));
        Assert.Null(There("mc0:/BOOT/GAME[1].ELF"));
        Assert.Null(There("mc0:/BOOT/" + new string('A', 61) + ".ELF"));
        Assert.Null(There("mc0:/BOOT/RESCUE.ELF."));
        Assert.Null(There("mc0:/BOOT/RESCUE.ELF "));
        Assert.Null(There("mc0:/BOOT[1]/X.ELF"));
        Assert.Null(There("mc0:/BOOT/X?.ELF"));

        // A '\' or a "." or ".." part: never a name in a listing.
        Assert.Null(There("mc0:/BOOT\\X.ELF"));
        Assert.Null(There("mc0:\\BOOT\\X.ELF"));
        Assert.Null(There("mc0:/./BOOT/X.ELF"));
        Assert.Null(There("mc0:/BOOT/./X.ELF"));
        Assert.Null(There("mc0:/BOOT/../X.ELF"));

        // mass?: and usb?: may be any USB device, not only the stick Loadout Bay lists.
        Assert.Null(There("mass?:/X.ELF"));
        Assert.Null(There("usb?:/X.ELF"));

        // The same folders judge every other name: 64 characters, a ? the launcher fills in, the stick's first device.
        Assert.False(There("mc0:/BOOT/" + new string('A', 60) + ".ELF"));
        Assert.False(There("mc?:/BOOT/NONE.ELF"));
        Assert.False(There("mc?:/B?DATA-SYSTEM/HDLOADER.ELF"));
        Assert.True(There("mc0:/BOOT/funtuna.cnf"));
        Assert.False(There("mass:/X.ELF"));
        Assert.False(There("usb0:/X.ELF"));
        Assert.Equal(
            "NONE.ELF on either memory card · missing: FunTuna doesn't show it",
            MenuTargets.Starts(["mc?:/BOOT/NONE.ELF"], [], snapshot, "FunTuna"));
    }

    [Fact]
    public async Task AFolderTheReadCheckedInOneCaseJudgesOnlyThatCase()
    {
        // Memory card 1 holds SYS-CONF and, in its own case, sys-conf and opl; memory card 2 sys-conf alone. The read looks
        // for OPL's OPL folder and SYS-CONF in their own case (cards tell cases apart): neither card has OPL, card 2 has no
        // SYS-CONF, and card 1's SYS-CONF is listed.
        using var bay = OwnersFreeHdBoot()
            .WithFile("mc0:/SYS-CONF/OTHER.ELF", AppFixtures.Elf(1000, 74))
            .WithFile("mc0:/sys-conf/X.ELF", AppFixtures.Elf(1000, 75))
            .WithFile("mc0:/opl/X.ELF", AppFixtures.Elf(1000, 76))
            .WithFile("mc1:/sys-conf/X.ELF", AppFixtures.Elf(1000, 77));
        var snapshot = await ReadAsync(bay, new LoaderFileStore(Path.Combine(_root, "loadout.sqlite")));
        bool? There(string value) => MenuTargets.ShownThere(value, snapshot);
        Assert.False(snapshot.Card1HasOplFolder);

        // In another case, the folder above judges: these folders are there, so Loadout can't tell.
        Assert.Null(There("mc?:/opl/X.ELF"));
        Assert.Null(There("mc0:/opl/X.ELF"));
        Assert.Null(There("mc1:/sys-conf/X.ELF"));
        Assert.Null(There("mc0:/sys-conf/X.ELF"));
        Assert.Equal("X.ELF on either memory card", MenuTargets.Starts(["mc?:/opl/X.ELF"], [], snapshot, "Free HDBoot"));

        // In the case the read checked, as it found them.
        Assert.False(There("mc?:/OPL/X.ELF"));
        Assert.False(There("mc1:/SYS-CONF/X.ELF"));
        Assert.True(There("mc0:/SYS-CONF/OTHER.ELF"));
        Assert.False(There("mc0:/SYS-CONF/X.ELF"));
        Assert.False(There("mc?:/Opl2/X.ELF"));
    }

    [Fact]
    public void TheOwnMenuAndTheDiscAreEachLaunchersOwnValues()
    {
        // FreeMcBoot's, Free HDBoot's and FunTuna's default files (ps2/tests/fixtures FREEMCB-1966.CNF, FREEHDB-1966.CNF,
        // FUNTUNA.CNF: "Restart System" OSDSYS, "Launch disc" FASTBOOT); PS2BBL's (PS2BBL-1.2.0.INI, its v1.2.0 release's
        // CONFIG.INI: LK_DOWN_E3 = $OSDSYS, LK_CROSS_E1 = $CDVD); OSDMenu's (pcm720/OSDMenu f0b6989 patcher/README.md: the
        // special paths cdrom, OSDSYS and POWEROFF; examples/OSDMENU.CNF: "Launch Disc" cdrom).
        foreach (var family in new MenuFamily?[] { MenuFamily.FreeMcBoot, MenuFamily.FreeHdBoot, MenuFamily.FunTuna })
        {
            Assert.Equal("OSDSYS", MenuTargets.OwnMenuValue(family));
            Assert.Equal("FASTBOOT", MenuTargets.DiscValue(family));
        }

        Assert.Equal("$OSDSYS", MenuTargets.OwnMenuValue(null));
        Assert.Equal("$CDVD", MenuTargets.DiscValue(null));
        Assert.Equal("OSDSYS", MenuTargets.OwnMenuValue(MenuFamily.OsdMenu));
        Assert.Equal("cdrom", MenuTargets.DiscValue(MenuFamily.OsdMenu));
        Assert.Equal("The PS2's own menu", MenuTargets.Words(MenuTargets.OwnMenuValue(null), [], Snapshot()));
        Assert.Equal("The disc in the drive", MenuTargets.Words(MenuTargets.DiscValue(MenuFamily.OsdMenu), [], Snapshot()));
    }

    // ---- After OPL's partition changed ----

    private const string OldOpl = "hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF";

    private const string NewOpl = "hdd0:+OPL2:pfs:/APPS/OPL/OPNPS2LD.ELF";

    // OPL in the partition it uses, and the one it left.
    private static SetupSnapshot Moved(string opl, string left, bool there = true) =>
        Snapshot(PlusOplInfo.Replace("=+OPL\n", "=" + opl + "\n", StringComparison.Ordinal) + "opl_move=ended|move|" + left + "|" + opl + "|1024|2026-12-24|done|0|0|0|5c1e9a02\nopl_left=" + left + "|2026-12-24\n") with
        {
            Apps =
            [
                AppInApps("OPL", "Open PS2 Loader", "OPNPS2LD.ELF") with
                {
                    Path = "hdd0:" + opl + "/APPS/OPL",
                    Files = [new PsAppFile("hdd0:" + opl + "/APPS/OPL/" + (there ? "OPNPS2LD.ELF" : "title.cfg"), 6000)],
                },
            ],
        };

    [Theory]
    [InlineData("Open PS2 Loader, on the hard disk", NewOpl)]
    [InlineData("OPNPS2LD.ELF in +OPL", OldOpl)]
    [InlineData("Open PS2 Loader, on the hard disk", NewOpl, OldOpl)]
    [InlineData("OPNPS2LD.ELF in +OPL, or Open PS2 Loader, on the hard disk", OldOpl, NewOpl)]
    [InlineData("OPL.ELF on the USB stick, or Open PS2 Loader, on the hard disk", "mass:/OPL.ELF", NewOpl, "hdd0:+opl:pfs:APPS//OPL/OPNPS2LD.ELF")]
    [InlineData("OPNPS2LD.ELF in +OPL", OldOpl, OldOpl)]
    [InlineData("Open PS2 Loader, on the hard disk, or OTHER.ELF in +OPL", NewOpl, "hdd0:+OPL:pfs:/APPS/OPL/OTHER.ELF")]
    [InlineData("Open PS2 Loader, on the hard disk, or OPNPS2LD.ELF in __common", NewOpl, "hdd0:__common:pfs:/APPS/OPL/OPNPS2LD.ELF")]
    [InlineData("X.KELF in +OPL", "$RUNKELF:hdd0: +OPL/X.KELF")]
    [InlineData("X.ELF in PP.Pokémon", "hdd0:PP.Pok\u00c3\u00a9mon:pfs:/X.ELF")]
    [InlineData("OSDMenu, which shows its menu", "hdd0:+OPL:pfs:/APPS/osdmenu.elf")]
    [InlineData("hdd0:+OPL:PATINFO", "hdd0:+OPL:PATINFO")]
    [InlineData("X.ELF on the second hard disk", "hdd1:+OPL:pfs:/X.ELF")]
    public void AFileInAnotherPartitionThanOplsNamesIt(string words, params string[] paths) =>
        Assert.Equal(words, MenuTargets.Starts(paths, [], Moved("+OPL2", "+OPL"), "Free HDBoot"));

    [Fact]
    public void TheOldCopyIsSaidWhereTheNewOneIsMissing()
    {
        Assert.Equal("OPNPS2LD.ELF on the hard disk, or OPNPS2LD.ELF in +OPL", Says(NewOpl, OldOpl));
        Assert.Equal("OPNPS2LD.ELF on the hard disk · missing: Free HDBoot doesn't show it", Says(NewOpl));

        static string Says(params string[] paths) =>
            MenuTargets.Starts(paths, [], Moved("+OPL2", "+OPL", there: false) with { Apps = [Moved("+OPL2", "+OPL", there: false).Apps[0] with { Boot = "title.cfg" }] }, "Free HDBoot");
    }

    // Back on the old partition the other one is the one OPL left, and without a partition of OPL's nothing is another.
    [Fact]
    public void WhichPartitionIsOplsDecidesWhatIsNamed()
    {
        Assert.Equal("Open PS2 Loader, on the hard disk", MenuTargets.Starts([OldOpl, NewOpl], [], Moved("+OPL", "+OPL2"), "Free HDBoot"));
        Assert.Equal("OPNPS2LD.ELF in +OPL2", MenuTargets.Starts([NewOpl], [], Moved("+OPL", "+OPL2"), "Free HDBoot"));

        // OPL's own is said also where the record has it among those it left once.
        var again = Moved("+OPL2", "+OPL");
        again = again with { Info = again.Info with { OplLeft = [.. again.Info.OplLeft, new OplLeft("+OPL2", null)] } };
        Assert.Equal("OPNPS2LD.ELF in +OPL, or Open PS2 Loader, on the hard disk", MenuTargets.Starts([OldOpl, NewOpl], [], again, "Free HDBoot"));
        Assert.Equal("OPNPS2LD.ELF on the hard disk", MenuTargets.Starts([NewOpl], [], Snapshot("opl_partition=\n"), "Free HDBoot"));
        Assert.Equal("X.ELF on the hard disk", MenuTargets.Starts(["hdd0:__common:pfs:/OPL/APPS/X/X.ELF"], [], Snapshot("opl_partition=__common\n"), "Free HDBoot"));
    }

    [Fact]
    public void ARowsTooltipHasTheOldPathToo()
    {
        var setup = Moved("+OPL2", "+OPL");
        const string Text = "CNF_version = 1\r\nhacked_OSDSYS = 1\r\nname_OSDSYS_ITEM_1 = OPL\r\npath1_OSDSYS_ITEM_1 = " + NewOpl + "\r\npath2_OSDSYS_ITEM_1 = " + OldOpl + "\r\n";
        setup = setup with
        {
            Info = setup.Info with { Launchers = [new BayLauncher("fmcb", FreeHdBootCnf)] },
            Files = new Dictionary<string, SetupFile> { [FreeHdBootCnf] = FileOf(FreeHdBootCnf, Text) },
        };

        var row = Assert.Single(MenuSession.From(StartupMenus.Of(setup).Menus[0], setup).Rows);
        Assert.Equal(("Open PS2 Loader, on the hard disk", NewOpl + "\n" + OldOpl), (row.Starts, row.ToolTip));
    }
}
