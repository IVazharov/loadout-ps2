using System.Text;
using Loadout.Apps;
using Loadout.Bay;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

public sealed class OplFormTests
{
    private const string DiskSettings = "hdd0:+OPL/conf_opl.cfg";

    private const string DiskNetwork = "hdd0:+OPL/conf_network.cfg";

    private const string Card1Settings = "mc0:/OPL/conf_opl.cfg";

    private const string Card1Network = "mc0:/OPL/conf_network.cfg";

    private const string StickSettings = "mass0:/conf_opl.cfg";

    // Loadout Bay's file and the OPL in OPL's APPS on the hard disk, as a launcher's settings name them.
    private const string BayItem = "hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf";

    private const string OplItem = "hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF";

    private const string SlimInfo = "romver=0160EC20020319\nhdd_boot=0\nopl_partition=\nopl_free=0\napa_jail=0\n";

    // A slim whose PS2BBL on memory card 1 starts an OPL from the USB stick.
    private const string StickOplInfo =
        SlimInfo + "launcher=ps2bbl|mc0:/SYS-CONF/PS2BBL.INI\nlaunch=mass0:/OPL/OPNPS2LD.ELF\nlaunch_by=mc0:/SYS-CONF/PS2BBL.INI|mass0:/OPL/OPNPS2LD.ELF\n";

    private const string HddLocked = "Stays on Auto: OPL reads this settings file from the hard disk, so it must look there as soon as it starts.";

    private const string BdmLocked = "Stays on Auto: OPL reads this settings file from the USB stick, so it must look there as soon as it starts.";

    private const string EthOff = "OPL uses its network settings only for ETH Games, so they stay as they are.";

    private const string O4 = "OPL uses its own network defaults, shown here. Save adds conf_network.cfg beside conf_opl.cfg.";

    private const string BarLine = "OPL uses these the next time it starts.";

    private static readonly string FreeHdBoot = LaunchersInfo("1", "fmcb|" + FreeHdBootCnf);

    // The 1.2 beta that has every setting, in APPS/OPL.
    private static PsApp Beta(string version = "2026-10-13", string folder = "OPL") => KnownOpl(KnownApps.Opl12Beta, version, folder);

    private static PsApp Opl11(string folder = "OPL") => KnownOpl(KnownApps.Opl11, "1.1.0", folder);

    // OPL's settings in these files, with the 1.2 beta and no Loadout Bay in OPL's APPS: no way to start it, so no Off is
    // refused.
    private static SetupSnapshot Plain(params SetupFile[] files) => Snapshot(files) with { Apps = [Beta()] };

    // Free HDBoot's menu on the hard disk starts the OPL in APPS/OPL, and Loadout Bay is in OPL's APPS: OPL's Apps tab is
    // the way to start it, through OPL's settings in these files.
    private static SetupSnapshot Reachable(params SetupFile[] files) =>
        Snapshot(FreeHdBoot, [FileOf(FreeHdBootCnf, MenuText("Open PS2 Loader|" + OplItem)), .. files]) with { Apps = [BayInApps(), Beta()] };

    private static string Text(byte[]? bytes) => Encoding.Latin1.GetString(bytes!);

    private static OplRow[] Rows(OplForm form) =>
    [
        form.Bdm, form.BdmDevices, form.ILink, form.Mx4sio, form.BdmHdd, form.Hdd, form.Eth, form.Apps, form.DefaultMenu,
        form.RememberLast, form.Network, form.StaticRows, form.SmbAddress,
    ];

    [Fact]
    public void AFileOnTheHardDiskShowsHddAutoDisabledWithItsNote()
    {
        var form = OplForm.From(Plain(FileOf(DiskSettings, "hdd_mode=1\r\napp_mode=2\r\n")));

        Assert.Equal(OplStartMode.Auto, form.Read.Hdd);
        Assert.Equal(OplStartMode.Auto, form.Now.Hdd);
        Assert.Equal(new OplRow(true, false, false, HddLocked, false, HddLocked), form.Hdd);
        Assert.True(form.Bdm.Enabled);
        Assert.Equal(string.Empty, form.Bdm.Note);
        Assert.Equal(0, form.Changes);
    }

    [Fact]
    public void AFileOnTheStickShowsBdmAutoDisabledWithItsNote()
    {
        var form = OplForm.From(Plain(FileOf(StickSettings, "usb_mode=1\r\n")));

        Assert.Equal(StickSettings, form.Choice.Path);
        Assert.Equal(OplStartMode.Auto, form.Now.Bdm);
        Assert.Equal(new OplRow(true, false, false, BdmLocked, false, BdmLocked), form.Bdm);
        Assert.True(form.Hdd.Enabled);
        Assert.True(form.BdmDevices.Visible);
    }

    [Fact]
    public void ALockedValueIsNeverWritten()
    {
        var form = OplForm.From(Plain(FileOf(DiskSettings, "hdd_mode=0\r\napp_mode=1\r\n")));
        var changed = form.With(form.Now with { Hdd = OplStartMode.Off, Apps = OplStartMode.Auto });

        Assert.Equal(OplStartMode.Auto, changed.Now.Hdd);
        Assert.False(changed.Hdd.Changed);
        Assert.Equal(1, changed.Changes);
        var files = changed.Files();
        Assert.Equal([DiskSettings], files.Keys);
        Assert.Equal("hdd_mode=0\r\napp_mode=2\r\n", Text(files[DiskSettings]));

        // A new file on the hard disk has no hdd_mode line.
        var fresh = OplForm.From(Plain());
        var made = fresh.With(fresh.Now with { Apps = OplStartMode.Auto }).Files();
        Assert.Equal([DiskSettings], made.Keys);
        Assert.Equal(
            "usb_mode=0\r\nenable_ilink=0\r\nenable_mx4sio=0\r\nenable_bdm_hdd=0\r\neth_mode=0\r\napp_mode=2\r\ndefault_device=7\r\nremember_last=0\r\n",
            Text(made[DiskSettings]));
    }

    [Fact]
    public void TheLockFollowsTheFileASaveWillMake()
    {
        var disk = OplForm.From(Plain());
        Assert.Null(disk.Choice.Path);
        Assert.Equal(DiskSettings, disk.Choice.NewPath);
        Assert.Equal(OplStartMode.Auto, disk.Now.Hdd);
        Assert.Equal(new OplRow(true, false, false, HddLocked, false, HddLocked), disk.Hdd);

        // On a slim, the stick OPL starts from: BDM Start Mode, which the new file leaves out.
        var stick = OplForm.From(Snapshot(StickOplInfo) with { Stick = true, Card1 = true });
        Assert.Equal(StickSettings, stick.Choice.NewPath);
        Assert.Equal(OplStartMode.Auto, stick.Now.Bdm);
        Assert.Equal(new OplRow(true, false, false, BdmLocked, false, BdmLocked), stick.Bdm);
        var made = Text(stick.With(stick.Now with { Apps = OplStartMode.Auto }).Files()[StickSettings]);
        Assert.DoesNotContain(OplSettings.BdmKey, made, StringComparison.Ordinal);
        Assert.Contains("app_mode=2\r\n", made, StringComparison.Ordinal);

        // A card's new file locks nothing.
        var card = OplForm.From(Snapshot(SlimInfo) with { Card1 = true, Apps = [Beta()] });
        Assert.Equal(Card1Settings, card.Choice.NewPath);
        Assert.True(card.Bdm.Enabled);
        Assert.True(card.Hdd.Enabled);
        Assert.Equal(OplStartMode.Off, card.Now.Hdd);
    }

    [Fact]
    public void BdmDevicesShowOnlyWhileBdmIsntOff()
    {
        var form = OplForm.From(Plain(FileOf(Card1Settings, "usb_mode=0\r\n")));
        Assert.False(form.BdmDevices.Visible);
        Assert.False(form.ILink.Visible);
        Assert.False(form.Mx4sio.Visible);
        Assert.False(form.BdmHdd.Visible);

        var on = form.With(form.Now with { Bdm = OplStartMode.Manual });
        Assert.True(on.BdmDevices.Visible);
        Assert.Equal(new OplRow(true, true, false, string.Empty, false, "iLink: a drive on the i.LINK port of early PS2s."), on.ILink);
        Assert.Equal(new OplRow(true, true, false, string.Empty, false, "MX4SIO: an SD card adapter in memory card slot 2."), on.Mx4sio);
        Assert.Equal(new OplRow(true, true, false, string.Empty, false, "HDD (GPT/MBR): a hard disk inside the PS2 that a PC formatted."), on.BdmHdd);

        var ticked = on.With(on.Now with { ILink = true });
        Assert.True(ticked.ILink.Changed);
        Assert.True(ticked.BdmDevices.Changed);
    }

    [Fact]
    public void OneHardDiskModeAtATime()
    {
        var form = OplForm.From(Plain(FileOf(Card1Settings, "usb_mode=2\r\nhdd_mode=2\r\n")));
        Assert.False(form.BdmHdd.Enabled);
        Assert.Equal("Turn Hard disk games off first: OPL uses one hard disk mode at a time.", form.BdmHdd.ToolTip);
        Assert.True(form.Hdd.Enabled);
        Assert.Equal(string.Empty, form.Hdd.ToolTip);

        var off = form.With(form.Now with { Hdd = OplStartMode.Off });
        Assert.True(off.BdmHdd.Enabled);
        Assert.Equal("HDD (GPT/MBR): a hard disk inside the PS2 that a PC formatted.", off.BdmHdd.ToolTip);

        var bdmHdd = off.With(off.Now with { BdmHdd = true });
        Assert.False(bdmHdd.Hdd.Enabled);
        Assert.Equal("Turn off HDD (GPT/MBR) first: OPL uses one hard disk mode at a time.", bdmHdd.Hdd.ToolTip);

        // OPL's settings on the hard disk keep HDD (APA) Start Mode on.
        var disk = OplForm.From(Plain(FileOf(DiskSettings, "usb_mode=2\r\n")));
        Assert.False(disk.BdmHdd.Enabled);
        Assert.Equal(
            "Hard disk games stays on Auto, as OPL reads its settings file from the hard disk: OPL uses one hard disk mode at a time.",
            disk.BdmHdd.ToolTip);
    }

    [Fact]
    public void BothHardDiskModesOnAsReadCanStillBeUndone()
    {
        // A file another tool wrote, with both modes on: the HDD (GPT/MBR) box stays enabled while it is ticked.
        var form = OplForm.From(Plain(FileOf(Card1Settings, "usb_mode=2\r\nhdd_mode=2\r\nenable_bdm_hdd=1\r\n")));
        Assert.True(form.BdmHdd.Visible);
        Assert.True(form.BdmHdd.Enabled);
        Assert.False(form.Hdd.Enabled);
        Assert.Equal("Turn off HDD (GPT/MBR) first: OPL uses one hard disk mode at a time.", form.Hdd.ToolTip);

        var unticked = form.With(form.Now with { BdmHdd = false });
        Assert.True(unticked.Hdd.Enabled);
        Assert.False(unticked.BdmHdd.Enabled);
        Assert.Equal("usb_mode=2\r\nhdd_mode=2\r\nenable_bdm_hdd=0\r\n", Text(unticked.Files()[Card1Settings]));
    }

    [Fact]
    public void HddGptMbrOnWithBdmOffSaysHowToChangeHdd()
    {
        // OPL loads the hard disk's drivers for HDD (GPT/MBR) whatever BDM Start Mode is (bdmsupport.c
        // bdmLoadBlockDeviceModules), and its own menu keeps HDD (APA) Start Mode disabled then too (gui.c): the box is
        // hidden with BDM Start Mode Off, so the row says how to get to it.
        var form = OplForm.From(Plain(FileOf(Card1Settings, "usb_mode=0\r\nenable_bdm_hdd=1\r\n")));
        Assert.False(form.BdmHdd.Visible);
        Assert.False(form.Hdd.Enabled);
        Assert.Equal(
            new OplRow(true, false, false, "HDD (GPT/MBR) is on: to change this, turn USB games on, then turn off HDD (GPT/MBR) under BDM Devices.", false, "Turn off HDD (GPT/MBR) first: OPL uses one hard disk mode at a time."),
            form.Hdd);

        // With BDM Start Mode on, the box shows, so only the tooltip says it.
        var on = form.With(form.Now with { Bdm = OplStartMode.Manual });
        Assert.True(on.BdmHdd.Visible);
        Assert.True(on.BdmHdd.Enabled);
        Assert.Equal("OPL won't list the games and apps on the hard disk.", on.Hdd.Note);
    }

    [Fact]
    public void HiddenNetworkFieldsAreNeitherCountedNorWritten()
    {
        var form = OplForm.From(Plain(FileOf(Card1Settings, "eth_mode=1\r\n"), FileOf(Card1Network, "ps2_ip_use_dhcp=1\r\nsmb_share_use_nbns=1\r\n")));

        // A static address typed, then DHCP again: nothing to save, and the address comes back with Static.
        var typed = form.WithNet(form.NowNet with { Dhcp = false, Ip = "192.168.0.20" });
        Assert.Equal(2, typed.Changes);
        var dhcp = typed.WithNet(typed.NowNet with { Dhcp = true });
        Assert.Equal(0, dhcp.Changes);
        Assert.Empty(dhcp.Files());
        Assert.False(dhcp.Network.Changed);
        Assert.False(dhcp.CanUndo);
        Assert.Equal("192.168.0.20", dhcp.WithNet(dhcp.NowNet with { Dhcp = false }).NowNet.Ip);

        // Of the SMB server's address and name, only the one shown counts.
        var both = form.WithNet(form.NowNet with { SmbName = "MYPC", SmbIp = "192.168.0.5" });
        Assert.Equal(1, both.Changes);
        Assert.Equal("ps2_ip_use_dhcp=1\r\nsmb_share_use_nbns=1\r\nsmb_share_nb_addr=MYPC\r\n", Text(both.Files()[Card1Network]));
        var ip = both.WithNet(both.NowNet with { NetBios = false });
        Assert.Equal("ps2_ip_use_dhcp=1\r\nsmb_share_use_nbns=0\r\nsmb_ip=192.168.0.5\r\n", Text(ip.Files()[Card1Network]));

        // A new network file holds the hidden fields as read.
        var fresh = OplForm.From(Plain(FileOf(Card1Settings, "eth_mode=1\r\n")));
        var made = Text(fresh.WithNet(fresh.NowNet with { Ip = "10.0.0.9", Port = 139 }).Files()[Card1Network]);
        Assert.Contains("ps2_ip_addr=192.168.0.10\r\n", made, StringComparison.Ordinal);
        Assert.Contains("smb_port=139\r\n", made, StringComparison.Ordinal);
    }

    [Fact]
    public void EachNetworkFieldTellsWhetherItChanged()
    {
        var form = OplForm.From(Plain(FileOf(Card1Settings, "eth_mode=1\r\n"), FileOf(Card1Network, "ps2_ip_use_dhcp=0\r\nsmb_share_use_nbns=1\r\nsmb_pass=a\r\n")));
        Assert.All(Enum.GetValues<OplNetField>(), field => Assert.False(form.NetChanged(field)));

        var changed = form.WithNet(form.NowNet with { Mask = "255.255.0.0", Port = 139, Password = "b", SmbIp = "192.168.0.5" });
        OplNetField[] marked = [OplNetField.Mask, OplNetField.Port, OplNetField.Password];
        Assert.All(Enum.GetValues<OplNetField>(), field => Assert.Equal(marked.Contains(field), changed.NetChanged(field)));

        // The SMB address of the type chosen, and the static address only with Static.
        var ip = changed.WithNet(changed.NowNet with { NetBios = false });
        Assert.True(ip.NetChanged(OplNetField.NetBios));
        Assert.True(ip.NetChanged(OplNetField.SmbAddress));
        var dhcp = changed.WithNet(changed.NowNet with { Dhcp = true });
        Assert.True(dhcp.NetChanged(OplNetField.Dhcp));
        Assert.False(dhcp.NetChanged(OplNetField.Mask));

        // None while ETH Start Mode is Off.
        var off = changed.With(changed.Now with { Eth = OplStartMode.Off });
        Assert.All(Enum.GetValues<OplNetField>(), field => Assert.False(off.NetChanged(field)));
    }

    [Fact]
    public void UndoIsOffWithNothingToSave()
    {
        // Network edits kept while ETH Start Mode is Off count for nothing, so there is nothing to undo.
        var form = OplForm.From(Plain(FileOf(Card1Settings, "eth_mode=1\r\n")));
        var edited = form.WithNet(form.NowNet with { Port = 139 });
        Assert.True(edited.CanUndo);
        var off = edited.With(edited.Now with { Eth = OplStartMode.Off });
        Assert.Equal(1, off.Changes);
        var back = OplForm.From(Plain(FileOf(Card1Settings, "eth_mode=0\r\n")));
        var hidden = back.With(back.Now with { Eth = OplStartMode.Manual }).WithNet(back.NowNet with { Port = 139 });
        var offAgain = hidden.With(hidden.Now with { Eth = OplStartMode.Off });
        Assert.Equal(0, offAgain.Changes);
        Assert.False(offAgain.CanUndo);

        // A half-filled address box is an edit Undo changes puts back.
        Assert.True(form.WithNetIncomplete(true).CanUndo);
    }

    [Fact]
    public void OffIsDisabledWhenItWouldLeaveNoWayToStartTheBay()
    {
        const string settings = "hdd_mode=2\r\napp_mode=1\r\n";
        var form = OplForm.From(Reachable(FileOf(Card1Settings, settings)));

        Assert.False(form.AppsOffEnabled);
        Assert.Equal("Loadout Bay could no longer be started. Keep Apps on, or first add Loadout Bay to Free HDBoot's menu on the Start-up menu tab.", form.AppsRefusal);
        Assert.Equal(new OplRow(true, true, false, form.AppsRefusal, true, string.Empty), form.Apps);
        Assert.False(form.HddOffEnabled);
        Assert.Equal("Loadout Bay could no longer be started. Keep Hard disk games on, or first add Loadout Bay to Free HDBoot's menu on the Start-up menu tab.", form.HddRefusal);
        Assert.Equal(new OplRow(true, true, false, form.HddRefusal, true, string.Empty), form.Hdd);

        // Other changes still save; one that turns Off anyway doesn't.
        Assert.True(form.With(form.Now with { RememberLast = true }).CanSave);
        Assert.False(form.With(form.Now with { Apps = OplStartMode.Off }).CanSave);

        // With Loadout Bay's own item in Free HDBoot's menu too, Off is allowed.
        var item = OplForm.From(Snapshot(
            FreeHdBoot,
            FileOf(FreeHdBootCnf, MenuText("Open PS2 Loader|" + OplItem, "Loadout Bay|" + BayItem)),
            FileOf(Card1Settings, settings)) with { Apps = [BayInApps(), Beta()] });
        Assert.True(item.AppsOffEnabled);
        Assert.True(item.HddOffEnabled);
        Assert.Equal(string.Empty, item.AppsRefusal);
        Assert.Equal(string.Empty, item.HddRefusal);
        Assert.Equal(string.Empty, item.Apps.Note);

        // Two launchers whose menus can take Loadout Bay's item: "a start-up menu".
        const string card1Fmcb = "mc0:/SYS-CONF/FREEMCB.CNF";
        var two = OplForm.From(Snapshot(
            LaunchersInfo("1", "fmcb|" + FreeHdBootCnf, "fmcb|" + card1Fmcb),
            FileOf(FreeHdBootCnf, MenuText("Open PS2 Loader|" + OplItem)),
            FileOf(card1Fmcb, MenuText("Open PS2 Loader|" + OplItem)),
            FileOf(Card1Settings, settings)) with { Apps = [BayInApps(), Beta()] });
        Assert.Equal("Loadout Bay could no longer be started. Keep Apps on, or first add Loadout Bay to a start-up menu on the Start-up menu tab.", two.AppsRefusal);
        Assert.Equal("Loadout Bay could no longer be started. Keep Hard disk games on, or first add Loadout Bay to a start-up menu on the Start-up menu tab.", two.HddRefusal);

        // No menu that can take it: no launcher Loadout knows, or FunTuna's, which starts nothing from the hard disk even
        // where its menu names a path there.
        var none = OplForm.From(Snapshot(FileOf(DiskSettings, "app_mode=1\r\n")) with { Apps = [BayInApps(), Beta()] });
        Assert.False(none.AppsOffEnabled);
        Assert.Equal("Loadout Bay could no longer be started. Keep Apps on.", none.AppsRefusal);
        const string funTuna = "mc0:/BOOT/FUNTUNA.CNF";
        var tuna = OplForm.From(Snapshot(
            LaunchersInfo("0", "funtuna|" + funTuna),
            FileOf(funTuna, MenuText("Open PS2 Loader|mc0:/APPS/OPNPS2LD.ELF", "Hard disk browser|hdd0:__common:pfs:/BOOT/BOOT.ELF")),
            FileOf(Card1Settings, settings)) with { Apps = [BayInApps(), Beta()] });
        Assert.Equal("Loadout Bay could no longer be started. Keep Apps on.", tuna.AppsRefusal);
        Assert.Equal("Loadout Bay could no longer be started. Keep Hard disk games on.", tuna.HddRefusal);

        // A menu Loadout leaves as it is can't take it either.
        var readOnly = OplForm.From(Snapshot(
            FreeHdBoot,
            FileOf(FreeHdBootCnf, MenuText("Open PS2 Loader|" + OplItem) + "not a setting\r\n"),
            FileOf(Card1Settings, settings)) with { Apps = [BayInApps(), Beta()] });
        Assert.False(readOnly.AppsOffEnabled);
        Assert.Equal("Loadout Bay could no longer be started. Keep Apps on.", readOnly.AppsRefusal);
    }

    [Fact]
    public void WithNoWayYetOffIsAllowedAndTheNoteSaysWhatOnDoes()
    {
        var form = OplForm.From(Reachable(FileOf(Card1Settings, "hdd_mode=2\r\napp_mode=0\r\n")));

        Assert.True(form.AppsOffEnabled);
        Assert.True(form.HddOffEnabled);
        Assert.Equal(
            new OplRow(true, true, false, "OPL won't show its Apps tab. OPL's Apps tab lists Loadout Bay once Apps is on.", false, string.Empty),
            form.Apps);

        var both = form.With(form.Now with { Hdd = OplStartMode.Off });
        Assert.True(both.CanSave);
        Assert.Equal(
            "OPL won't show its Apps tab. OPL's Apps tab lists Loadout Bay once Apps and Hard disk games are on.",
            both.Apps.Note);

        // Turned on, the line goes.
        Assert.Equal(string.Empty, form.With(form.Now with { Apps = OplStartMode.Manual }).Apps.Note);

        // Without Loadout Bay in OPL's Apps, OPL's Apps tab wouldn't list it: only what Off does.
        Assert.Equal("OPL won't show its Apps tab.", OplForm.From(Plain(FileOf(Card1Settings, "hdd_mode=2\r\napp_mode=0\r\n"))).Apps.Note);
    }

    [Fact]
    public void TheOtherTabsEditsDontCount()
    {
        const string settings = "hdd_mode=2\r\napp_mode=1\r\n";
        var read = Snapshot(
            FreeHdBoot,
            FileOf(FreeHdBootCnf, MenuText("Open PS2 Loader|" + OplItem, "Loadout Bay|" + BayItem)),
            FileOf(Card1Settings, settings)) with { Apps = [BayInApps(), Beta()] };

        // The Start-up menu tab may have taken Loadout Bay's item out without saving: the form judges the PS2 as read.
        var form = OplForm.From(read);
        Assert.True(form.AppsOffEnabled);
        var changed = form.With(form.Now with { Apps = OplStartMode.Off });
        Assert.True(changed.CanSave);

        // Once that tab saves and the page reads again, Off is refused, and so is the change still waiting here.
        var saved = read.With(new Dictionary<string, byte[]?> { [FreeHdBootCnf] = Latin1(MenuText("Open PS2 Loader|" + OplItem)) });
        Assert.False(OplForm.From(saved).AppsOffEnabled);
        var rebased = changed.Rebase(saved);
        Assert.False(rebased.AppsOffEnabled);
        Assert.False(rebased.CanSave);
        Assert.True(rebased.Apps.NoteIsWarning);
    }

    [Fact]
    public void DefaultMenuGreysOutMenusThatAreOff()
    {
        var form = OplForm.From(Plain(FileOf(Card1Settings, "usb_mode=0\r\neth_mode=0\r\nhdd_mode=2\r\napp_mode=1\r\n")));

        Assert.Equal([OplMenu.BdmGames, OplMenu.EthGames, OplMenu.HddGames, OplMenu.Apps], form.MenuChoices);
        Assert.False(form.MenuEnabled(OplMenu.BdmGames));
        Assert.Equal("OPL's BDM Games page needs USB games (BDM Start Mode) on.", form.MenuToolTip(OplMenu.BdmGames));
        Assert.False(form.MenuEnabled(OplMenu.EthGames));
        Assert.Equal("OPL's ETH Games page needs Network games (ETH Start Mode) on.", form.MenuToolTip(OplMenu.EthGames));
        Assert.True(form.MenuEnabled(OplMenu.HddGames));
        Assert.Equal(string.Empty, form.MenuToolTip(OplMenu.HddGames));
        Assert.True(form.MenuEnabled(OplMenu.Apps));

        var off = form.With(form.Now with { Hdd = OplStartMode.Off, Apps = OplStartMode.Off });
        Assert.False(off.MenuEnabled(OplMenu.HddGames));
        Assert.Equal("OPL's HDD Games page needs Hard disk games (HDD (APA) Start Mode) on.", off.MenuToolTip(OplMenu.HddGames));
        Assert.Equal("OPL's Apps page needs Apps (Applications Start Mode) on.", off.MenuToolTip(OplMenu.Apps));

        // With OPL 1.1 alone, in its own words.
        var old = OplForm.From(Snapshot(FileOf(Card1Settings, "eth_mode=0\r\nhdd_mode=0\r\n")) with { Apps = [Opl11()] });
        Assert.Equal("OPL's HDD Games page needs Hard disk games (HDD Device Start Mode) on.", old.MenuToolTip(OplMenu.HddGames));
        Assert.Equal("OPL's ETH Games page needs Network games (ETH Device Start Mode) on.", old.MenuToolTip(OplMenu.EthGames));
    }

    [Fact]
    public void TurningOffTheDefaultMenuMovesItToTheFirstMenuStillOn()
    {
        var form = OplForm.From(Plain(FileOf(Card1Settings, "hdd_mode=2\r\napp_mode=1\r\ndefault_device=6\r\n")));
        Assert.Equal(OplMenu.HddGames, form.Now.DefaultMenu);

        var off = form.With(form.Now with { Hdd = OplStartMode.Off });
        Assert.Equal(OplMenu.Apps, off.Now.DefaultMenu);
        Assert.Equal(new OplRow(true, true, true, "Default Menu is now Apps, as HDD Games is off. OPL's BDM Games page needs USB games on; its ETH Games page needs Network games on.", false, string.Empty), off.DefaultMenu);
        Assert.Equal("hdd_mode=0\r\napp_mode=1\r\ndefault_device=7\r\n", Text(off.Files()[Card1Settings]));

        // The first menu still on, in OPL's order.
        var bdm = OplForm.From(Plain(FileOf(Card1Settings, "usb_mode=1\r\nhdd_mode=2\r\napp_mode=1\r\ndefault_device=6\r\n")));
        var moved = bdm.With(bdm.Now with { Hdd = OplStartMode.Off });
        Assert.Equal(OplMenu.BdmGames, moved.Now.DefaultMenu);
        Assert.Equal("Default Menu is now BDM Games, as HDD Games is off. OPL's ETH Games page needs Network games on.", moved.DefaultMenu.Note);

        // Chosen by hand, the note of the move goes; the menus greyed out say why.
        var chosen = moved.With(moved.Now with { DefaultMenu = OplMenu.Apps });
        Assert.Equal("OPL's ETH Games page needs Network games on; its HDD Games page needs Hard disk games on.", chosen.DefaultMenu.Note);
        Assert.True(chosen.DefaultMenu.Changed);
    }

    [Fact]
    public void WithEveryModeOffDefaultMenuStays()
    {
        var form = OplForm.From(Plain(FileOf(Card1Settings, "hdd_mode=2\r\ndefault_device=6\r\n")));
        var off = form.With(form.Now with { Hdd = OplStartMode.Off });

        Assert.Equal(OplMenu.HddGames, off.Now.DefaultMenu);
        Assert.Equal(
            new OplRow(true, true, false, "Default Menu is HDD Games, but Hard disk games is off, so OPL can't open on it. Turn it on, or choose another page.", true, string.Empty),
            off.DefaultMenu);
        Assert.Equal("hdd_mode=0\r\ndefault_device=6\r\n", Text(off.Files()[Card1Settings]));
    }

    [Fact]
    public void NotesForOff()
    {
        var form = OplForm.From(Plain(FileOf(Card1Settings, "hdd_mode=2\r\neth_mode=1\r\napp_mode=1\r\n")));
        Assert.Equal(string.Empty, form.Hdd.Note);
        Assert.Equal(string.Empty, form.Apps.Note);
        Assert.True(form.Network.Visible);

        var off = form.With(form.Now with { Hdd = OplStartMode.Off, Eth = OplStartMode.Off, Apps = OplStartMode.Off });
        Assert.Equal(new OplRow(true, true, true, "OPL won't list the games and apps on the hard disk.", false, string.Empty), off.Hdd);
        Assert.Equal(new OplRow(true, true, true, "OPL won't show its Apps tab.", false, string.Empty), off.Apps);
        Assert.Equal(string.Empty, off.Eth.Note);
        Assert.False(off.Network.Visible);
        Assert.Equal(EthOff, off.Network.Note);
    }

    [Fact]
    public void HddGptMbrHidesForAn11AnOldBetaAndAnUnknownOpl()
    {
        static OplForm On(params PsApp[] opls) => OplForm.From(Snapshot(FileOf(Card1Settings, "usb_mode=2\r\n")) with { Apps = opls });

        var newer = On(Beta());
        Assert.True(newer.BdmHdd.Visible);
        Assert.True(newer.BdmHdd.Enabled);
        Assert.Equal(string.Empty, newer.BdmHdd.Note);

        // Shown read-only with its value, the reason its tooltip; for an OPL Loadout knows, its note too.
        var old = On(Opl11());
        Assert.True(old.BdmHdd.Visible);
        Assert.False(old.BdmHdd.Enabled);
        Assert.Equal("OPL 1.1 doesn't have HDD (GPT/MBR), so Loadout leaves it as it is.", old.BdmHdd.Note);
        Assert.Equal(old.BdmHdd.Note, old.BdmHdd.ToolTip);
        Assert.Equal(old.BdmHdd.Note, On(Opl11("OPL-1.1"), Beta()).BdmHdd.Note);

        var beta = On(Beta("2024-12-26"));
        Assert.False(beta.BdmHdd.Enabled);
        Assert.Equal("OPL 1.2 beta built 26 Dec 2024 doesn't have HDD (GPT/MBR), so Loadout leaves it as it is.", beta.BdmHdd.Note);

        // An OPL told by the version inside its file is named by it.
        var read = On(Beta() with { ElfFacts = new OplElfFacts("v1.2.0-Beta-2169-5a3ef8a", false, true) });
        Assert.False(read.BdmHdd.Enabled);
        Assert.Equal("OPL 1.2 beta 2169 doesn't have HDD (GPT/MBR), so Loadout leaves it as it is.", read.BdmHdd.Note);
        Assert.True(On(Beta() with { ElfFacts = new OplElfFacts("v1.2.0-Beta-2271-b3a2199", true, true) }).BdmHdd.Enabled);

        // A settings file and no OPL Loadout sees: one it doesn't know, whose one line's (i) says it, and the box's own
        // line says why it is greyed.
        var unknown = On();
        Assert.True(unknown.BdmHdd.Visible);
        Assert.False(unknown.BdmHdd.Enabled);
        Assert.Equal("Loadout can't tell whether every OPL on the PS2 has HDD (GPT/MBR), so it leaves it as it is.", unknown.BdmHdd.Note);
        Assert.Equal("An OPL that Loadout doesn't know may not have HDD (GPT/MBR), so Loadout leaves it as it is.", unknown.BdmHdd.ToolTip);
        Assert.Equal("An OPL that Loadout doesn't know is on the PS2, so only the settings every OPL has are shown.", unknown.UnknownNote);
        Assert.Equal(
            "It may number ETH Games and HDD Games differently, so Default Menu offers only BDM Games and Apps. It may not have HDD (GPT/MBR), so Loadout leaves that setting as it is.",
            unknown.UnknownTip);
        Assert.Equal(string.Empty, newer.UnknownNote);
        Assert.Equal(string.Empty, newer.UnknownTip);

        // Beside an OPL Loadout doesn't know, one it knows lacks HDD (GPT/MBR) is still named by the box's line; Loadout
        // can't tell only when no OPL it knows lacks it.
        const string CantTell = "Loadout can't tell whether every OPL on the PS2 has HDD (GPT/MBR), so it leaves it as it is.";
        var daily = Beta(folder: "Daily") with { Known = null, KnownBy = AppKnownBy.NotKnown, Version = null, ElfFacts = new OplElfFacts("v1.2.0-Beta-DB-2203-aa531a8", false, false) };
        Assert.Equal("OPL 1.1 doesn't have HDD (GPT/MBR), so Loadout leaves it as it is.", On(Opl11(), daily).BdmHdd.Note);
        Assert.Equal("OPL 1.2 beta built 26 Dec 2024 doesn't have HDD (GPT/MBR), so Loadout leaves it as it is.", On(Beta("2024-12-26"), daily).BdmHdd.Note);
        Assert.True(On(Opl11(), daily).UnknownNote.Length > 0);
        Assert.Equal(CantTell, On(Beta(), daily).BdmHdd.Note);
        Assert.Equal(CantTell, On(daily).BdmHdd.Note);
    }

    [Fact]
    public void NoSettingIsGreyedWithoutALineSayingWhy()
    {
        var forms = new List<OplForm>();
        foreach (var path in new[] { Card1Settings, DiskSettings, StickSettings })
        {
            foreach (var text in new[] { "usb_mode=2\r\nhdd_mode=2\r\n", "usb_mode=2\r\nhdd_mode=2\r\nenable_bdm_hdd=1\r\n", "usb_mode=0\r\nenable_bdm_hdd=1\r\n", "usb_mode=2\r\n", "usb_mode=2\r\nhdd_mode=0\r\neth_mode=0\r\n" })
            {
                foreach (var apps in new PsApp[][]
                {
                    [Beta()], [Opl11()], [], [Beta(), Opl11("OPL-1.1")], [Beta("2024-12-26")],
                    [Beta() with { ElfFacts = new OplElfFacts("v1.2.0-Beta-2169-5a3ef8a", false, true) }],
                })
                {
                    var form = OplForm.From(Snapshot(FileOf(path, text)) with { Apps = apps });
                    forms.Add(form);
                    forms.Add(form.With(form.Now with { Bdm = OplStartMode.Manual }));
                    forms.Add(form.With(form.Now with { Hdd = OplStartMode.Off }));
                    forms.Add(form.With(form.Now with { Bdm = OplStartMode.Manual, Hdd = OplStartMode.Off, BdmHdd = true }));
                }
            }
        }

        foreach (var form in forms.Where(form => form.Choice.Blocked is null))
        {
            foreach (var (name, row) in new[]
            {
                ("Bdm", form.Bdm), ("BdmDevices", form.BdmDevices), ("ILink", form.ILink), ("Mx4sio", form.Mx4sio), ("BdmHdd", form.BdmHdd),
                ("Hdd", form.Hdd), ("Eth", form.Eth), ("Apps", form.Apps), ("DefaultMenu", form.DefaultMenu), ("RememberLast", form.RememberLast),
                ("Network", form.Network), ("StaticRows", form.StaticRows with { Note = form.Network.Note }), ("SmbAddress", form.SmbAddress with { Note = form.Network.Note }),
            })
            {
                Assert.True(!row.Visible || row.Enabled || row.Note.Length > 0, name + " is greyed without a line saying why: " + string.Join(" | ", form.Files().Values.Select(Text)));
            }
        }
    }

    [Fact]
    public void AGreyedHddGptMbrSaysWhyInItsLine()
    {
        var both = OplForm.From(Plain(FileOf(Card1Settings, "usb_mode=2\r\nhdd_mode=2\r\n")));
        Assert.Equal("To turn HDD (GPT/MBR) on, turn Hard disk games off first: OPL uses one hard disk mode at a time.", both.BdmHdd.Note);
        Assert.Equal(string.Empty, both.With(both.Now with { Hdd = OplStartMode.Off }).BdmHdd.Note);

        var disk = OplForm.From(Plain(FileOf(DiskSettings, "usb_mode=2\r\n")));
        Assert.Equal("HDD (GPT/MBR) stays off while Hard disk games stays on Auto: OPL uses one hard disk mode at a time.", disk.BdmHdd.Note);

        // Both modes on as read: Hard disk games is greyed until HDD (GPT/MBR) is unticked, and says so.
        var read = OplForm.From(Plain(FileOf(Card1Settings, "usb_mode=2\r\nhdd_mode=2\r\nenable_bdm_hdd=1\r\n")));
        Assert.Equal("Turn off HDD (GPT/MBR) first: OPL uses one hard disk mode at a time.", read.Hdd.Note);
    }

    [Fact]
    public void AHiddenSettingIsNeverWritten()
    {
        var form = OplForm.From(Snapshot(FileOf(Card1Settings, "usb_mode=2\r\nenable_bdm_hdd=1\r\n")) with { Apps = [Opl11()] });
        var changed = form.With(form.Now with { BdmHdd = false, RememberLast = true });

        Assert.True(changed.Now.BdmHdd);
        Assert.False(changed.BdmHdd.Changed);
        Assert.Equal(1, changed.Changes);
        Assert.Equal("usb_mode=2\r\nenable_bdm_hdd=1\r\nremember_last=1\r\n", Text(changed.Files()[Card1Settings]));

        // A new file leaves it out.
        var fresh = OplForm.From(Snapshot() with { Apps = [Opl11()] });
        Assert.Equal(
            "usb_mode=0\r\nenable_ilink=0\r\nenable_mx4sio=0\r\neth_mode=0\r\napp_mode=2\r\ndefault_device=7\r\nremember_last=0\r\n",
            Text(fresh.With(fresh.Now with { Apps = OplStartMode.Auto }).Files()[DiskSettings]));
    }

    [Fact]
    public void DefaultMenuOffersTwoChoicesWhenNumberingIsMixed()
    {
        PsApp[] mixed = [Opl11("OPL-1.1"), Beta()];
        var form = OplForm.From(Snapshot(FileOf(Card1Settings, "eth_mode=1\r\nhdd_mode=2\r\napp_mode=1\r\ndefault_device=7\r\n")) with { Apps = mixed });
        Assert.Equal([OplMenu.BdmGames, OplMenu.Apps], form.MenuChoices);
        Assert.Equal(
            "OPL's BDM Games page needs USB games on. OPL 1.1 and OPL 1.2 beta number ETH Games and HDD Games differently, so only these two can be chosen for both.",
            form.DefaultMenu.Note);

        // A file that opens on ETH Games, as the newest OPL reads it: shown so, and written as it is unless changed.
        var eth = OplForm.From(Snapshot(FileOf(Card1Settings, "eth_mode=1\r\napp_mode=1\r\ndefault_device=5\r\n")) with { Apps = mixed });
        Assert.Equal(OplMenu.EthGames, eth.Now.DefaultMenu);
        Assert.Equal([OplMenu.BdmGames, OplMenu.EthGames, OplMenu.Apps], eth.MenuChoices);
        Assert.Equal(
            "eth_mode=1\r\napp_mode=1\r\ndefault_device=5\r\nremember_last=1\r\n",
            Text(eth.With(eth.Now with { RememberLast = true }).Files()[Card1Settings]));
        Assert.Equal("eth_mode=1\r\napp_mode=1\r\ndefault_device=7\r\n", Text(eth.With(eth.Now with { DefaultMenu = OplMenu.Apps }).Files()[Card1Settings]));

        // An OPL Loadout doesn't know: the same two, the reason in the (i) of its one line (UnknownTip).
        var unknown = OplForm.From(Snapshot(FileOf(Card1Settings, "app_mode=1\r\n")));
        Assert.Equal([OplMenu.BdmGames, OplMenu.Apps], unknown.MenuChoices);
        Assert.Equal("OPL's BDM Games page needs USB games on.", unknown.DefaultMenu.Note);

        // Betas Loadout knows by their downloads' days, on each side of 15 Aug 2024.
        var betas = OplForm.From(Snapshot(FileOf(Card1Settings, "app_mode=1\r\n")) with { Apps = [Beta("2024-08-14", "OPL-old"), Beta()] });
        Assert.Equal([OplMenu.BdmGames, OplMenu.Apps], betas.MenuChoices);
        Assert.Equal(
            "OPL's BDM Games page needs USB games on. OPL 1.2 betas built before and after 15 Aug 2024 number ETH Games and HDD Games differently, so only these two can be chosen for both.",
            betas.DefaultMenu.Note);

        // OPLs told by the versions inside their files are named by them.
        var newest = Beta() with { ElfFacts = new OplElfFacts("v1.2.0-Beta-2271-b3a2199", true, true) };
        var older = Beta("2026-10-13", "OPL-old") with { ElfFacts = new OplElfFacts("v1.2.0-Beta-2050-0123abc", false, false) };
        var read = OplForm.From(Snapshot(FileOf(Card1Settings, "app_mode=1\r\n")) with { Apps = [older, newest] });
        Assert.Equal([OplMenu.BdmGames, OplMenu.Apps], read.MenuChoices);
        Assert.Equal(
            "OPL's BDM Games page needs USB games on. OPL 1.2 beta 2050 and OPL 1.2 beta 2271 number ETH Games and HDD Games differently, so only these two can be chosen for both.",
            read.DefaultMenu.Note);
        Assert.Equal(
            "OPL's BDM Games page needs USB games on. OPL 1.1 and OPL 1.2 beta 2271 number ETH Games and HDD Games differently, so only these two can be chosen for both.",
            OplForm.From(Snapshot(FileOf(Card1Settings, "app_mode=1\r\n")) with { Apps = [Opl11("OPL-1.1"), newest] }).DefaultMenu.Note);

        // One numbering: all four, and no note but why the ones greyed out are.
        var one = OplForm.From(Plain(FileOf(Card1Settings, "app_mode=1\r\n")));
        Assert.Equal([OplMenu.BdmGames, OplMenu.EthGames, OplMenu.HddGames, OplMenu.Apps], one.MenuChoices);
        Assert.Equal("OPL's BDM Games page needs USB games on; its ETH Games page needs Network games on; its HDD Games page needs Hard disk games on.", one.DefaultMenu.Note);
        var all = OplForm.From(Plain(FileOf(Card1Settings, "usb_mode=1\r\neth_mode=1\r\nhdd_mode=1\r\napp_mode=1\r\n")));
        Assert.Equal(string.Empty, all.DefaultMenu.Note);
    }

    [Fact]
    public void LabelsFollowTheNewestOpl()
    {
        var newer = OplForm.From(Plain());
        Assert.Equal("BDM Start Mode", newer.Label(nameof(OplForm.Bdm)));
        Assert.Equal("BDM Devices", newer.Label(nameof(OplForm.BdmDevices)));
        Assert.Equal("HDD (APA) Start Mode", newer.Label(nameof(OplForm.Hdd)));
        Assert.Equal("ETH Start Mode", newer.Label(nameof(OplForm.Eth)));
        Assert.Equal("Applications Start Mode", newer.Label(nameof(OplForm.Apps)));
        Assert.Equal("Default Menu", newer.Label(nameof(OplForm.DefaultMenu)));
        Assert.Equal("Remember Last Played Game", newer.Label(nameof(OplForm.RememberLast)));
        Assert.Equal("OPL 1.1 calls it HDD Device Start Mode.", newer.LabelToolTip(nameof(OplForm.Hdd)));
        Assert.Equal("OPL 1.1 calls it ETH Device Start Mode.", newer.LabelToolTip(nameof(OplForm.Eth)));
        Assert.Equal(string.Empty, newer.LabelToolTip(nameof(OplForm.Apps)));

        var old = OplForm.From(Snapshot() with { Apps = [Opl11()] });
        Assert.Equal("HDD Device Start Mode", old.Label(nameof(OplForm.Hdd)));
        Assert.Equal("ETH Device Start Mode", old.Label(nameof(OplForm.Eth)));
        Assert.Equal(string.Empty, old.LabelToolTip(nameof(OplForm.Hdd)));

        // With 1.1 beside a newer OPL, the newer one's.
        Assert.Equal("HDD (APA) Start Mode", OplForm.From(Snapshot() with { Apps = [Opl11("OPL-1.1"), Beta()] }).Label(nameof(OplForm.Hdd)));

        // The refusal line names the mode in the same words.
        var refused = OplForm.From(Snapshot(FreeHdBoot, FileOf(FreeHdBootCnf, MenuText("Open PS2 Loader|" + OplItem)), FileOf(Card1Settings, "hdd_mode=2\r\napp_mode=1\r\n"))
            with { Apps = [BayInApps(), Opl11()] });
        Assert.Equal("Loadout Bay could no longer be started. Keep Hard disk games on, or first add Loadout Bay to Free HDBoot's menu on the Start-up menu tab.", refused.HddRefusal);
        Assert.Throws<ArgumentOutOfRangeException>(() => newer.Label("Password"));
        Assert.Throws<ArgumentOutOfRangeException>(() => newer.PlainLabel("Password"));
    }

    [Fact]
    public void TheStartModesLeadWithPlainWordsAndKeepOplsNames()
    {
        // The owner's answer: plain words first, OPL's own name beside them (the TV shows OPL's); the other rows' own names.
        var newer = OplForm.From(Plain());
        Assert.Equal(
            ["USB games", "Hard disk games", "Network games", "Apps", "BDM Devices", "Default Menu", "Remember Last Played Game"],
            new[] { nameof(OplForm.Bdm), nameof(OplForm.Hdd), nameof(OplForm.Eth), nameof(OplForm.Apps), nameof(OplForm.BdmDevices), nameof(OplForm.DefaultMenu), nameof(OplForm.RememberLast) }
                .Select(newer.PlainLabel));
        Assert.Equal("USB games (BDM Start Mode)", newer.Named(nameof(OplForm.Bdm)));
        Assert.Equal("Hard disk games (HDD (APA) Start Mode)", newer.Named(nameof(OplForm.Hdd)));
        Assert.Equal("Network games (ETH Start Mode)", newer.Named(nameof(OplForm.Eth)));
        Assert.Equal("Apps (Applications Start Mode)", newer.Named(nameof(OplForm.Apps)));
        Assert.Equal("Default Menu", newer.Named(nameof(OplForm.DefaultMenu)));
        Assert.Equal("Hard disk games (HDD Device Start Mode)", OplForm.From(Snapshot() with { Apps = [Opl11()] }).Named(nameof(OplForm.Hdd)));

        // Applications Start Mode's line says Loadout Bay is in OPL's Apps tab only while it is.
        Assert.Equal("OPL's Apps tab.", newer.AppsLine);
        Assert.Equal("OPL's Apps tab, where Loadout Bay is.", OplForm.From(Plain() with { Apps = [BayInApps(), Beta()] }).AppsLine);

        // HDD (APA) Off says Loadout Bay is among what OPL won't list only while it is in OPL's Apps.
        var withBay = OplForm.From(
            Snapshot(FreeHdBoot, FileOf(FreeHdBootCnf, MenuText("Loadout Bay|" + BayItem)), FileOf(Card1Settings, "hdd_mode=2\r\n")) with { Apps = [BayInApps(), Beta()] });
        Assert.Equal("OPL won't list the games and apps on the hard disk, Loadout Bay's among them.", withBay.With(withBay.Now with { Hdd = OplStartMode.Off }).Hdd.Note);
    }

    [Fact]
    public void NetworkShowsOnlyWhileEthIsntOff()
    {
        var form = OplForm.From(Plain(FileOf(Card1Settings, "eth_mode=0\r\n")));
        Assert.Equal(new OplRow(false, true, false, EthOff, false, string.Empty), form.Network);
        Assert.False(form.StaticRows.Visible);
        Assert.False(form.SmbAddress.Visible);

        var on = form.With(form.Now with { Eth = OplStartMode.Manual });
        Assert.Equal(new OplRow(true, true, false, O4, false, string.Empty), on.Network);
        Assert.True(on.SmbAddress.Visible);

        // A network change made while ETH is on stays as it is once ETH is Off again.
        var edited = on.WithNet(on.NowNet with { Port = 139 });
        Assert.Equal(2, edited.Changes);
        var back = edited.With(edited.Now with { Eth = OplStartMode.Off });
        Assert.Equal(0, back.Changes);
        Assert.Empty(back.Files());
        Assert.False(back.CanSave);
    }

    [Fact]
    public void StaticRowsOnlyWithStatic()
    {
        var form = OplForm.From(Plain(FileOf(Card1Settings, "eth_mode=1\r\n")));
        Assert.True(form.NowNet.Dhcp);
        Assert.False(form.StaticRows.Visible);

        var fixedAddress = form.WithNet(form.NowNet with { Dhcp = false });
        Assert.True(fixedAddress.StaticRows.Visible);
        Assert.False(fixedAddress.StaticRows.Changed);
        Assert.True(fixedAddress.Network.Changed);

        var ip = fixedAddress.WithNet(fixedAddress.NowNet with { Ip = "192.168.0.20" });
        Assert.True(ip.StaticRows.Changed);

        // The SMB address follows its type.
        var name = form.WithNet(form.NowNet with { SmbName = "MYPC" });
        Assert.True(name.SmbAddress.Changed);
        Assert.False(name.WithNet(name.NowNet with { NetBios = false }).SmbAddress.Changed);
    }

    [Fact]
    public void ANetworkChangeWritesOnlyTheNetworkFile()
    {
        var form = OplForm.From(Plain(FileOf(Card1Settings, "eth_mode=1\r\n"), FileOf(Card1Network, "ps2_ip_use_dhcp=1\r\nsmb_port=445\r\n")));
        var changed = form.WithNet(form.NowNet with { Port = 139 });

        Assert.True(changed.Network.Changed);
        Assert.Equal(1, changed.Changes);
        var files = changed.Files();
        Assert.Equal([Card1Network], files.Keys);
        Assert.Equal("ps2_ip_use_dhcp=1\r\nsmb_port=139\r\n", Text(files[Card1Network]));
    }

    [Fact]
    public void ASettingsChangeOnlyTheSettingsFile()
    {
        var form = OplForm.From(Plain(FileOf(Card1Settings, "eth_mode=1\r\n"), FileOf(Card1Network, "ps2_ip_use_dhcp=1\r\nsmb_port=445\r\n")));
        var changed = form.With(form.Now with { Apps = OplStartMode.Auto });

        Assert.Equal([Card1Settings], changed.Files().Keys);
        Assert.Equal("eth_mode=1\r\napp_mode=2\r\n", Text(changed.Files()[Card1Settings]));

        // Both, in the order they are written: conf_opl.cfg first.
        var both = changed.WithNet(changed.NowNet with { Port = 139 });
        Assert.Equal([Card1Settings, Card1Network], both.Files().Keys);
        Assert.Equal(2, both.Changes);
    }

    [Fact]
    public void ANetworkChangeGoesToTheFileOplReadsOnAnotherDevice()
    {
        var form = OplForm.From(Plain(
            FileOf(Card1Settings, "eth_mode=1\r\n"),
            FileOf(DiskSettings, "eth_mode=1\r\n"),
            FileOf(DiskNetwork, "ps2_ip_use_dhcp=0\r\nps2_ip_addr=10.0.0.7\r\n")));
        Assert.Equal(Card1Settings, form.Choice.Path);
        Assert.Equal("10.0.0.7", form.NowNet.Ip);

        var changed = form.WithNet(form.NowNet with { Ip = "10.0.0.8" });
        Assert.Equal([DiskNetwork], changed.Files().Keys);
        Assert.Equal("ps2_ip_use_dhcp=0\r\nps2_ip_addr=10.0.0.8\r\n", Text(changed.Files()[DiskNetwork]));
    }

    [Fact]
    public void ANewNetworkFileHoldsOnlyTheShownKeys()
    {
        var form = OplForm.From(Plain(FileOf(Card1Settings, "eth_mode=1\r\n")));
        var changed = form.WithNet(form.NowNet with { Dhcp = false, Share = "PS2SMB" });

        Assert.Equal([Card1Network], changed.Files().Keys);
        Assert.Equal(
            "ps2_ip_use_dhcp=0\r\nps2_ip_addr=192.168.0.10\r\nps2_netmask=255.255.255.0\r\nps2_gateway=192.168.0.1\r\nps2_dns=192.168.0.1\r\n"
            + "smb_share_use_nbns=1\r\nsmb_ip=192.168.0.2\r\nsmb_share_nb_addr=\r\nsmb_port=445\r\nsmb_share=PS2SMB\r\nsmb_user=\r\nsmb_pass=\r\n",
            Text(changed.Files()[Card1Network]));

        // The values of the IPCONFIG.DAT OPL takes them from until then carry over.
        var legacy = OplForm.From(Plain(FileOf(Card1Settings, "eth_mode=1\r\n"), FileOf("mc0:/SYS-CONF/IPCONFIG.DAT", "192.168.1.20 255.255.255.0 192.168.1.1\r\n")));
        Assert.Equal("192.168.1.20", legacy.NowNet.Ip);
        var kept = legacy.WithNet(legacy.NowNet with { Dhcp = false });
        Assert.StartsWith(
            "ps2_ip_use_dhcp=0\r\nps2_ip_addr=192.168.1.20\r\nps2_netmask=255.255.255.0\r\nps2_gateway=192.168.1.1\r\nps2_dns=192.168.1.1\r\n",
            Text(kept.Files()[Card1Network]),
            StringComparison.Ordinal);

        // With no conf_opl.cfg yet, the network settings show only once ETH Start Mode is on, so the new conf_opl.cfg comes
        // with them, as OPL reads conf_network.cfg only beside the one it finds.
        var fresh = OplForm.From(Plain());
        Assert.False(fresh.Network.Visible);
        Assert.Empty(fresh.WithNet(fresh.NowNet with { Port = 139 }).Files());
        var both = fresh.With(fresh.Now with { Eth = OplStartMode.Manual }).WithNet(fresh.NowNet with { Port = 139 });
        Assert.Equal([DiskSettings, DiskNetwork], both.Files().Keys);
        var network = fresh.With(fresh.Now with { Eth = OplStartMode.Manual });
        Assert.Equal([DiskSettings], network.Files().Keys);
    }

    [Fact]
    public void AHalfFilledAddressKeepsSaveOffWithItsLine()
    {
        var form = OplForm.From(Plain(FileOf(Card1Settings, "eth_mode=1\r\n")));
        var changed = form.WithNet(form.NowNet with { Dhcp = false });
        Assert.True(changed.CanSave);

        var half = changed.WithNetIncomplete(true);
        Assert.False(half.CanSave);
        Assert.True(half.CanUndo);
        Assert.Equal("Type four numbers, such as 192.168.0.10.", half.BarLine);
        Assert.True(half.BarLineIsWarning);

        var whole = half.WithNetIncomplete(false);
        Assert.True(whole.CanSave);
        Assert.Equal(BarLine, whole.BarLine);
        Assert.False(whole.BarLineIsWarning);
    }

    [Fact]
    public void SaveIsOffWithNoChangesAndUndoPutsEveryValueBack()
    {
        var form = OplForm.From(Plain(FileOf(Card1Settings, "eth_mode=1\r\napp_mode=1\r\n")));
        Assert.Equal(0, form.Changes);
        Assert.False(form.CanSave);
        Assert.False(form.CanUndo);
        Assert.Empty(form.Files());
        Assert.Equal(BarLine, form.BarLine);
        Assert.False(form.BarLineIsWarning);

        var changed = form.With(form.Now with { Apps = OplStartMode.Auto, RememberLast = true }).WithNet(form.NowNet with { Port = 139 });
        Assert.Equal(3, changed.Changes);
        Assert.True(changed.CanSave);
        Assert.True(changed.CanUndo);

        var undone = changed.WithNetIncomplete(true).Undo();
        Assert.Equal(form.Read, undone.Now);
        Assert.Equal(form.ReadNet, undone.NowNet);
        Assert.Equal(0, undone.Changes);
        Assert.False(undone.CanSave);
        Assert.False(undone.CanUndo);
        Assert.Empty(undone.Files());
        Assert.All(Rows(undone), row => Assert.False(row.Changed));
    }

    [Fact]
    public void AValuePutBackByHandIsNoLongerChanged()
    {
        var form = OplForm.From(Plain(FileOf(Card1Settings, "eth_mode=1\r\napp_mode=1\r\n")));
        var changed = form.With(form.Now with { Apps = OplStartMode.Auto });
        Assert.True(changed.Apps.Changed);

        var back = changed.With(changed.Now with { Apps = OplStartMode.Manual });
        Assert.False(back.Apps.Changed);
        Assert.Equal(0, back.Changes);
        Assert.False(back.CanSave);
        Assert.False(back.CanUndo);

        var port = form.WithNet(form.NowNet with { Port = 139 }).WithNet(form.NowNet);
        Assert.False(port.Network.Changed);
        Assert.Equal(0, port.Changes);
    }

    [Fact]
    public void NoPlaceForANewFileKeepsSaveOffWithO3()
    {
        var form = OplForm.From(Snapshot(SlimInfo) with { Apps = [Beta()] });
        Assert.Null(form.Choice.Path);
        Assert.Null(form.Choice.NewPath);
        Assert.Null(form.Choice.Blocked);

        var changed = form.With(form.Now with { Apps = OplStartMode.Auto });
        Assert.True(changed.Apps.Enabled);
        Assert.True(changed.Bdm.Enabled);
        Assert.True(changed.Apps.Changed);
        Assert.Equal(1, changed.Changes);
        Assert.False(changed.CanSave);
        Assert.Equal("Put a memory card in slot 1 and Connect again: OPL's settings go there.", changed.BarLine);
        Assert.True(changed.BarLineIsWarning);
        Assert.Empty(changed.Files());
    }

    [Fact]
    public void ABlockedTabDisablesEveryRow()
    {
        var withNul = new SetupFile(DiskSettings, [.. Latin1("eth_mode=1\r\n"), 0, .. Latin1("app_mode=1\r\n")], false, false, null);
        var never = new SetupFile(Card1Settings, Latin1("eth_mode=1\r\napp_mode=1\r\n"), false, false, null)
        {
            Class = BayPathClass.Never,
            Reason = "Loadout Bay never changes this memory card.",
        };
        foreach (var form in new[] { OplForm.From(Plain(withNul)), OplForm.From(Plain(never)) })
        {
            Assert.NotNull(form.Choice.Blocked);
            Assert.All(Rows(form), row => Assert.False(row.Enabled));
            Assert.All(Enum.GetValues<OplMenu>(), menu => Assert.False(form.MenuEnabled(menu)));

            var changed = form.With(form.Now with { Eth = OplStartMode.Auto, RememberLast = true }).WithNet(form.NowNet with { Port = 139 });
            Assert.Equal(0, changed.Changes);
            Assert.False(changed.CanSave);
            Assert.Empty(changed.Files());
        }
    }

    [Fact]
    public void ANetworkFileThatCantBeReadDisablesOnlyTheNetworkRows()
    {
        var form = OplForm.From(Plain(FileOf(Card1Settings, "eth_mode=1\r\n"), FileOf(Card1Network, "not a setting\r\n")));

        Assert.Equal(new OplRow(true, false, false, "Loadout can't read conf_network.cfg safely, so it changes nothing in it.", true, string.Empty), form.Network);
        Assert.False(form.StaticRows.Enabled);
        Assert.False(form.SmbAddress.Enabled);
        Assert.All(Rows(form)[..10], row => Assert.True(row.Enabled));

        var changed = form.With(form.Now with { Apps = OplStartMode.Auto }).WithNet(form.NowNet with { Port = 139 });
        Assert.Equal(1, changed.Changes);
        Assert.Equal([Card1Settings], changed.Files().Keys);
    }

    [Fact]
    public void RebaseKeepsOnlyTheChangedValues()
    {
        var form = OplForm.From(Plain(FileOf(Card1Settings, "eth_mode=0\r\napp_mode=1\r\n")));
        var changed = form.With(form.Now with { Apps = OplStartMode.Auto });

        var again = changed.Rebase(Plain(FileOf(Card1Settings, "eth_mode=1\r\napp_mode=1\r\n")));
        Assert.Equal(OplStartMode.Manual, again.Read.Eth);
        Assert.Equal(OplStartMode.Manual, again.Now.Eth);
        Assert.False(again.Eth.Changed);
        Assert.Equal(OplStartMode.Auto, again.Now.Apps);
        Assert.True(again.Apps.Changed);
        Assert.Equal(1, again.Changes);
        Assert.Equal("eth_mode=1\r\napp_mode=2\r\n", Text(again.Files()[Card1Settings]));

        // A network change too; one the PS2 now has is no longer a change.
        var port = again.WithNet(again.NowNet with { Port = 139, User = "GUEST" });
        var later = port.Rebase(Plain(FileOf(Card1Settings, "eth_mode=1\r\napp_mode=1\r\n"), FileOf(Card1Network, "smb_port=139\r\nsmb_share=GAMES\r\n")));
        Assert.Equal(139, later.NowNet.Port);
        Assert.Equal("GAMES", later.NowNet.Share);
        Assert.Equal("GUEST", later.NowNet.User);
        Assert.Equal(2, later.Changes);
    }

    [Fact]
    public void ARebaseOntoAnotherSettingsFileDropsTheChanges()
    {
        // Changes made for memory card 1's file; a save of them cut short left the card's OPL folder without it, so OPL
        // now reads the hard disk's.
        var card = OplForm.From(Plain(FileOf(Card1Settings, "eth_mode=1\r\napp_mode=1\r\n"), FileOf(DiskSettings, "eth_mode=1\r\napp_mode=0\r\n")));
        Assert.Equal(Card1Settings, card.Choice.Path);
        var changed = card.With(card.Now with { Eth = OplStartMode.Auto }).WithNet(card.NowNet with { Port = 139 });
        Assert.Equal(2, changed.Changes);
        var cut = Plain(new SetupFile(Card1Settings, null, HasBak: true, HasPart: false, Error: null), FileOf(DiskSettings, "eth_mode=1\r\napp_mode=0\r\n"));

        var disk = changed.Rebase(cut);

        Assert.Equal(DiskSettings, disk.Choice.Path);
        Assert.Equal(0, disk.Changes);
        Assert.False(disk.CanUndo);
        Assert.Equal(disk.Read, disk.Now);
        Assert.Equal(disk.ReadNet, disk.NowNet);
        Assert.Equal(OplStartMode.Manual, disk.Now.Eth);
        Assert.Equal(
            "Your changes were for conf_opl.cfg on memory card 1. OPL now reads conf_opl.cfg on the hard disk, in OPL's partition, so they were dropped: Network games (ETH Start Mode) Manual → Auto; Port 445 → 139.",
            OplTexts.Dropped(changed, disk));

        // An address box left half empty is a change too.
        var typing = card.WithNetIncomplete(true);
        Assert.True(typing.CanUndo);
        var gone = typing.Rebase(cut);
        Assert.False(gone.NetIncomplete);
        Assert.Equal(
            "Your changes were for conf_opl.cfg on memory card 1. OPL now reads conf_opl.cfg on the hard disk, in OPL's partition, so they were dropped.",
            OplTexts.Dropped(typing, gone));

        // With no file left on the card, which is in without its OPL folder now, the one Save makes elsewhere is another
        // file too.
        var none = changed.Rebase(Plain() with { Card1 = true });
        Assert.Null(none.Choice.Path);
        Assert.Equal(DiskSettings, none.Choice.NewPath);
        Assert.Equal(0, none.Changes);
        Assert.Equal(
            "Your changes were for conf_opl.cfg on memory card 1. OPL now has no settings file, so they were dropped: Network games (ETH Start Mode) Manual → Auto; Port 445 → 139.",
            OplTexts.Dropped(changed, none));

        // The same file changed on the PS2 keeps them, as O14 says; with no change, nothing is dropped.
        var same = changed.Rebase(Plain(FileOf(Card1Settings, "eth_mode=0\r\napp_mode=1\r\n"), FileOf(DiskSettings, "eth_mode=1\r\napp_mode=0\r\n")));
        Assert.Equal(Card1Settings, same.Choice.Path);
        Assert.Equal(OplStartMode.Auto, same.Now.Eth);
        Assert.Equal(139, same.NowNet.Port);
        Assert.Equal(2, same.Changes);
        Assert.Null(OplTexts.Dropped(changed, same));
        Assert.Null(OplTexts.Dropped(card, card.Rebase(cut)));

        // A file on the USB stick, then a read with the stick in and no place for any file (O3): no place is another file.
        var stick = OplForm.From(Snapshot(SlimInfo, FileOf(StickSettings, "eth_mode=1\r\n")) with { Apps = [Beta()] });
        Assert.Equal(StickSettings, stick.Choice.Path);
        var stickChanged = stick.With(stick.Now with { Apps = OplStartMode.Auto });
        var noPlace = stickChanged.Rebase(Snapshot(SlimInfo) with { Stick = true, Apps = [Beta()] });
        Assert.Null(noPlace.Choice.Path ?? noPlace.Choice.NewPath);
        Assert.Equal(0, noPlace.Changes);
        Assert.Equal(
            "Your changes were for conf_opl.cfg on the USB stick. OPL now has no settings file, so they were dropped: Apps (Applications Start Mode) Off → Auto.",
            OplTexts.Dropped(stickChanged, noPlace));
    }

    [Fact]
    public void ChangesForAFileWhoseCardIsOutStayOnThatFileUntilItIsBack()
    {
        // Changes made for memory card 1's file; then a read finds the card out of the PS2 (taken out during a save, or
        // before a later read), and OPL would read the hard disk's file.
        var cardFile = FileOf(Card1Settings, "eth_mode=1\r\napp_mode=1\r\n");
        var diskFile = FileOf(DiskSettings, "eth_mode=1\r\napp_mode=0\r\n");
        var card = OplForm.From(Plain(cardFile, diskFile));
        var changed = card.With(card.Now with { Eth = OplStartMode.Auto });
        var cardOut = Plain(diskFile);
        Assert.False(cardOut.Card1);

        var kept = changed.Rebase(cardOut);

        // The form keeps that file and the changes, so Save can only ever write it; Save stays on, and its read first
        // says O13 while the card is out.
        Assert.Equal(Card1Settings, kept.Choice.Path);
        Assert.Equal(OplPlace.Card1, kept.Away);
        Assert.Equal(1, kept.Changes);
        Assert.Equal(OplStartMode.Auto, kept.Now.Eth);
        Assert.True(kept.CanSave);
        Assert.Equal([Card1Settings], kept.Files().Keys);
        Assert.Equal("Memory card 1 isn't in the PS2. Put it back and choose Save again.", kept.BarLine);
        Assert.True(kept.BarLineIsWarning);
        Assert.Null(OplTexts.Dropped(changed, kept));

        // Another read with the card still out: the same; an edit meanwhile counts as any.
        var still = kept.With(kept.Now with { Apps = OplStartMode.Auto }).Rebase(cardOut);
        Assert.Equal((Card1Settings, OplPlace.Card1, 2), (still.Choice.Path, still.Away, still.Changes));

        // Every change put back by hand while the card is out: nothing is left to keep, so the form follows the latest read.
        var byHand = kept.With(kept.Now with { Eth = OplStartMode.Manual });
        Assert.Equal((DiskSettings, (OplPlace?)null, 0), (byHand.Choice.Path, byHand.Away, byHand.Changes));

        // An address box left half empty while the card is out keeps Save off, and the bar says why first.
        var typing = kept.WithNetIncomplete(true);
        Assert.Equal(OplPlace.Card1, typing.Away);
        Assert.False(typing.CanSave);
        Assert.Equal("Type four numbers, such as 192.168.0.10.", typing.BarLine);

        // The card back with its file: the changes go over it as O14 rebases them, and the form is no longer away.
        var back = kept.Rebase(Plain(FileOf(Card1Settings, "eth_mode=0\r\napp_mode=1\r\n"), diskFile));
        Assert.Equal((Card1Settings, (OplPlace?)null, 1), (back.Choice.Path, back.Away, back.Changes));
        Assert.Equal(OplStartMode.Auto, back.Now.Eth);
        Assert.Equal("OPL uses these the next time it starts.", back.BarLine);

        // The card back without the file (its backup left, as after a save cut short): OPL reads another file, so they are
        // dropped, as the device is there.
        var cut = kept.Rebase(Plain(new SetupFile(Card1Settings, null, HasBak: true, HasPart: false, Error: null), diskFile));
        Assert.Equal((DiskSettings, (OplPlace?)null, 0), (cut.Choice.Path, cut.Away, cut.Changes));
        Assert.Equal(
            "Your changes were for conf_opl.cfg on memory card 1. OPL now reads conf_opl.cfg on the hard disk, in OPL's partition, so they were dropped: Network games (ETH Start Mode) Manual → Auto.",
            OplTexts.Dropped(kept, cut));

        // Undo changes drops them: the form is then the latest read's, the hard disk's file.
        var undone = kept.Undo();
        Assert.Equal((DiskSettings, (OplPlace?)null, 0), (undone.Choice.Path, undone.Away, undone.Changes));

        // With no changes, a read with the card out shows the file OPL reads now, as before.
        Assert.Equal((DiskSettings, (OplPlace?)null), (card.Rebase(cardOut).Choice.Path, card.Rebase(cardOut).Away));

        // The USB stick likewise, in O13's words for it.
        var stick = OplForm.From(Plain(FileOf(StickSettings, "eth_mode=1\r\n")));
        Assert.Equal(StickSettings, stick.Choice.Path);
        var stickOut = stick.With(stick.Now with { Apps = OplStartMode.Auto }).Rebase(Plain());
        Assert.Equal((StickSettings, (OplPlace?)OplPlace.Stick), (stickOut.Choice.Path, stickOut.Away));
        Assert.Equal("The USB stick isn't in the PS2. Put it back and choose Save again.", stickOut.BarLine);
    }

    private const string Card2Settings = "mc1:/OPL/conf_opl.cfg";

    private const string Card2Note = "OPL uses its own defaults, shown here. Save makes conf_opl.cfg on memory card 2, which OPL reads first while memory card 1 has no OPL folder.";

    // No settings file anywhere OPL looks, OPL's partition, both memory cards and the stick in: every place is offered.
    private static SetupSnapshot Nowhere() => Plain() with { Card1 = true, Card2 = true, Stick = true };

    [Fact]
    public void AFormOnACardThatIsntFormattedOrAFolderWithoutOplsIconSaysSo()
    {
        // A card in slot 2 that isn't formatted, as CARD_INFO says: memory card 2 isn't offered, and the reason says why.
        var unformatted = OplForm.From(Nowhere() with { Card2 = false, CardSlots = Slots(BayCardKind.Ps2, BayCardKind.Ps2Unformatted) });
        Assert.Equal([OplPlace.HardDisk, OplPlace.Card1, OplPlace.Stick], unformatted.Places.Offered.Select(offer => offer.Place));
        Assert.Equal(["Memory card 2 isn't offered: it isn't formatted."], unformatted.Places.NotOffered);

        // Memory card 1's OPL folder holds conf_opl.cfg but not OPL's icon, which Save puts in first: icon.sys 1 KB, opl.icn
        // 22 KB, the file's 1 KB, and 1 KB for the two entries the icon adds to the folder.
        var bare = Plain(FileOf(Card1Settings, "eth_mode=1\r\n")) with
        {
            Listings = new Dictionary<string, IReadOnlyList<BayPathEntry>?>(StringComparer.OrdinalIgnoreCase)
            {
                ["mc0:/OPL"] = [new BayPathEntry("conf_opl.cfg", false, 12, null)],
            },
        };
        var form = OplForm.From(bare);
        var changed = form.With(form.Now with { Apps = OplStartMode.Auto });
        Assert.Equal([Card1Settings], changed.Files().Keys);
        Assert.StartsWith(
            "OPL's settings need 25 KB on memory card 1. ",
            OplTexts.NotSaved(new SaveResult(SaveOutcome.NoRoom, string.Empty, null) { Path = Card1Settings }, changed).Detail,
            StringComparison.Ordinal);
        Assert.Equal(28 * 1024, OplFiles.NewFolderBytes);
    }

    [Fact]
    public void AnotherPlaceIsOneChangeThatUndoPutsBack()
    {
        var form = OplForm.From(Nowhere());
        Assert.True(form.OffersPlaces);
        Assert.Equal([OplPlace.HardDisk, OplPlace.Card1, OplPlace.Card2, OplPlace.Stick], form.Places.Offered.Select(offer => offer.Place));
        Assert.Null(form.NewPlace);
        Assert.Equal((0, false), (form.Changes, form.CanSave));
        Assert.Equal(OplStartMode.Auto, form.Now.Hdd);

        // Memory card 2: a change of place, Save makes a file of OPL's defaults there with the values the page showed, the
        // Settings file row stays None yet, and nothing is locked on a card, so Hard disk games stays on the Auto the hard
        // disk's lock showed, now a change from OPL's own default Off.
        var card2 = form.WithNewPlace(OplPlace.Card2);
        Assert.Equal(OplPlace.Card2, card2.NewPlace);
        Assert.Equal((2, true, true), (card2.Changes, card2.CanUndo, card2.CanSave));
        Assert.Equal((Card2Settings, "None yet", OplLock.None), (card2.Choice.NewPath, card2.Choice.Row, card2.Choice.Lock));
        Assert.Equal([Card2Note], card2.Choice.Notes);
        Assert.Equal((OplStartMode.Off, OplStartMode.Auto, true, true), (card2.Read.Hdd, card2.Now.Hdd, card2.Hdd.Enabled, card2.Hdd.Changed));
        Assert.NotEqual(HddLocked, card2.Hdd.Note);
        var files = card2.Files();
        Assert.Equal([Card2Settings], files.Keys);
        Assert.Equal(
            Text(OplConfigText.New([.. OplSettings.All(OplSettings.Defaults with { Hdd = OplStartMode.Auto }, card2.Builds.Numbering)])),
            Text(files[Card2Settings]));
        Assert.StartsWith(
            "OPL's settings need 28 KB on memory card 2. ",
            OplTexts.NotSaved(new SaveResult(SaveOutcome.NoRoom, string.Empty, null) { Path = Card2Settings }, card2).Detail,
            StringComparison.Ordinal);
        Assert.Equal(28 * 1024, OplFiles.NewFolderBytes);
        Assert.True(card2.OffersPlaces);

        // Undo changes, or Loadout's own place chosen again, puts Loadout's place back with nothing to save.
        foreach (var back in new[] { card2.Undo(), card2.WithNewPlace(OplPlace.HardDisk) })
        {
            Assert.Null(back.NewPlace);
            Assert.Equal(("hdd0:+OPL/conf_opl.cfg", 0, OplStartMode.Auto), (back.Choice.NewPath, back.Changes, back.Now.Hdd));
        }

        // A place that isn't offered changes nothing.
        var folder = OplForm.From(Nowhere() with { Card1HasOplFolder = true });
        Assert.Same(folder, folder.WithNewPlace(OplPlace.Card2));
    }

    [Fact]
    public void AnotherPlaceNeverQuietlyHidesTheHardDisksGamesOrLoadoutBay()
    {
        // Loadout Bay is in OPL's Apps on the hard disk, and no settings file is anywhere yet: Loadout's place on the hard
        // disk holds Hard disk games on Auto. Memory card 2 chosen keeps it on Auto, unlocked, as a change Save's question
        // names and the file holds, and Apps' note says Apps alone is left to turn on for OPL's Apps tab to list Loadout Bay.
        var read = Reachable() with { Card1 = true, Card2 = true, Stick = true };
        var form = OplForm.From(read);
        Assert.Equal((OplLock.HddAuto, OplStartMode.Auto, true), (form.Choice.Lock, form.Now.Hdd, form.OffersPlaces));

        var card2 = form.WithNewPlace(OplPlace.Card2);
        Assert.Equal((OplStartMode.Off, OplStartMode.Auto), (card2.Read.Hdd, card2.Now.Hdd));
        Assert.Equal((true, true, string.Empty), (card2.Hdd.Enabled, card2.Hdd.Changed, card2.Hdd.Note));
        Assert.Contains("Hard disk games (HDD (APA) Start Mode): Off → Auto", OplTexts.Save(card2, read, null).Items);
        Assert.Contains(OplSettings.HddKey + "=2", Text(card2.Files()[Card2Settings]), StringComparison.Ordinal);
        Assert.EndsWith(" OPL's Apps tab lists Loadout Bay once Apps is on.", card2.Apps.Note, StringComparison.Ordinal);

        // BayWays judges the kept values as any edit's: with no way yet to start Loadout Bay, turning it off is allowed.
        Assert.Equal((true, true), (card2.HddOffEnabled, card2.CanSave));
        var off = card2.With(card2.Now with { Hdd = OplStartMode.Off });
        Assert.Equal((OplStartMode.Off, true), (off.Now.Hdd, off.CanSave));
        Assert.EndsWith(" OPL's Apps tab lists Loadout Bay once Apps and Hard disk games are on.", off.Apps.Note, StringComparison.Ordinal);
    }

    [Fact]
    public void TheLocksAndTheEditsFollowTheChosenPlace()
    {
        // Every value the page showed stays over another place, an edit or one a lock held, and the lock follows the place:
        // the stick locks USB games on Auto (never written), the hard disk Hard disk games.
        var form = OplForm.From(Nowhere());
        var apps = form.With(form.Now with { Apps = OplStartMode.Auto });
        var stick = apps.WithNewPlace(OplPlace.Stick);
        Assert.Equal((OplPlace.Stick, OplLock.BdmAuto, 3), (stick.NewPlace, stick.Choice.Lock, stick.Changes));
        Assert.Equal((OplStartMode.Auto, OplStartMode.Auto, OplStartMode.Auto), (stick.Now.Apps, stick.Now.Bdm, stick.Now.Hdd));
        Assert.Equal((false, BdmLocked), (stick.Bdm.Enabled, stick.Bdm.Note));
        Assert.True(stick.Hdd.Enabled);
        var text = Text(stick.Files()[StickSettings]);
        Assert.DoesNotContain(OplSettings.BdmKey + "=", text, StringComparison.Ordinal);
        Assert.Contains(OplSettings.AppsKey + "=2", text, StringComparison.Ordinal);
        Assert.Contains(OplSettings.HddKey + "=2", text, StringComparison.Ordinal);

        // USB games, held on Auto by the stick, stays on Auto on memory card 1, now a change Save writes.
        var card1 = stick.WithNewPlace(OplPlace.Card1);
        Assert.Equal((OplLock.None, true, true), (card1.Choice.Lock, card1.Bdm.Enabled, card1.Hdd.Enabled));
        Assert.Equal((OplStartMode.Auto, OplStartMode.Auto, OplStartMode.Auto, 4), (card1.Now.Apps, card1.Now.Bdm, card1.Now.Hdd, card1.Changes));
        Assert.Contains(OplSettings.BdmKey + "=2", Text(card1.Files()[Card1Settings]), StringComparison.Ordinal);

        var disk = card1.WithNewPlace(OplPlace.HardDisk);
        Assert.Equal(((OplPlace?)null, OplLock.HddAuto, (false, HddLocked)), (disk.NewPlace, disk.Choice.Lock, (disk.Hdd.Enabled, disk.Hdd.Note)));
        Assert.Equal((OplStartMode.Auto, OplStartMode.Auto, 2), (disk.Now.Apps, disk.Now.Bdm, disk.Changes));

        // Undo puts back every value and Loadout's place.
        var undone = card1.Undo();
        Assert.Equal(((OplPlace?)null, 0, OplStartMode.Off), (undone.NewPlace, undone.Changes, undone.Now.Apps));
    }

    [Fact]
    public void ARebaseKeepsTheChosenPlaceWhileItIsOfferedAndDropsItOnceOplReadsAFile()
    {
        var card2 = OplForm.From(Nowhere()).WithNewPlace(OplPlace.Card2);
        var edited = card2.With(card2.Now with { Eth = OplStartMode.Auto });

        // A read after the other tab's save that still finds no file keeps the place and the edits (Hard disk games kept on
        // Auto from Loadout's place is one).
        var again = edited.Rebase(Nowhere());
        Assert.Equal((OplPlace.Card2, 3, OplStartMode.Auto), (again.NewPlace, again.Changes, again.Now.Eth));
        Assert.Null(OplTexts.Dropped(edited, again));

        // Memory card 2 taken out: O13 for that card, the changes kept for it.
        var cardOut = edited.Rebase(Nowhere() with { Card2 = false });
        Assert.Equal((OplPlace.Card2, (OplPlace?)OplPlace.Card2, true), (cardOut.NewPlace, cardOut.Away, cardOut.CanSave));
        Assert.Equal([Card2Settings], cardOut.Files().Keys);
        Assert.Equal("Memory card 2 isn't in the PS2. Put it back and choose Save again.", cardOut.BarLine);
        Assert.False(cardOut.OffersPlaces);
        Assert.Null(OplTexts.Dropped(edited, cardOut));

        // A place no longer offered (memory card 1 now has an OPL folder) while OPL still has no file: dropped, and the note
        // says why the place went.
        var hidden = edited.Rebase(Nowhere() with { Card1HasOplFolder = true });
        Assert.Equal(((OplPlace?)null, 0, "hdd0:+OPL/conf_opl.cfg"), (hidden.NewPlace, hidden.Changes, hidden.Choice.NewPath));
        Assert.Equal(
            "Your changes were for a new conf_opl.cfg on memory card 2, so they were dropped: Settings file on memory card 2; Hard disk games (HDD (APA) Start Mode) Off → Auto; Network games (ETH Start Mode) Off → Auto. Memory card 2 isn't offered: OPL looks only at memory card 1, which has an OPL folder.",
            OplTexts.Dropped(edited, hidden));

        // OPL now reads a file: no place is offered, and the place is dropped with F21's note.
        var read = Plain(FileOf(DiskSettings, "eth_mode=1\r\n")) with { Card1 = true, Card2 = true, Stick = true };
        var file = edited.Rebase(read);
        Assert.Equal((DiskSettings, (OplPlace?)null, 0, false), (file.Choice.Path, file.NewPlace, file.Changes, file.OffersPlaces));
        Assert.Equal(
            "Your changes were for conf_opl.cfg on memory card 2. OPL now reads conf_opl.cfg on the hard disk, in OPL's partition, so they were dropped: Settings file on memory card 2; Hard disk games (HDD (APA) Start Mode) Off → Auto; Network games (ETH Start Mode) Off → Auto.",
            OplTexts.Dropped(edited, file));
        Assert.False(OplForm.From(read).OffersPlaces);
        Assert.Empty(OplForm.From(read).Places.Offered);
    }

    [Fact]
    public void AChosenPlaceStaysThroughAReadForWhichItIsLoadoutsOwn()
    {
        // No OPL partition: Loadout's own place is memory card 1. Memory card 2 chosen, with an edit.
        var both = Snapshot(SlimInfo) with { Card1 = true, Card2 = true, Apps = [Beta()] };
        var card2 = OplForm.From(both).WithNewPlace(OplPlace.Card2);
        var edited = card2.With(card2.Now with { Eth = OplStartMode.Auto });
        Assert.Equal((OplPlace.Card2, 2), (edited.NewPlace, edited.Changes));

        // Memory card 1 out for one read: memory card 2 is then Loadout's own place, so the place is no change, but the
        // edit stays for its file and nothing is dropped.
        var card1Out = edited.Rebase(both with { Card1 = false });
        Assert.Equal(((OplPlace?)null, 1, Card2Settings, OplStartMode.Auto), (card1Out.NewPlace, card1Out.Changes, card1Out.Choice.NewPath, card1Out.Now.Eth));
        Assert.Null(OplTexts.Dropped(edited, card1Out));

        // Memory card 1 back: memory card 2 is still the place, one change again, with the edit; nothing dropped.
        var back = card1Out.Rebase(both);
        Assert.Equal((OplPlace.Card2, 2, Card2Settings, OplStartMode.Auto), (back.NewPlace, back.Changes, back.Choice.NewPath, back.Now.Eth));
        Assert.Null(OplTexts.Dropped(card1Out, back));

        // The place alone likewise: never a quiet move back to memory card 1.
        var only = card2.Rebase(both with { Card1 = false }).Rebase(both);
        Assert.Equal((OplPlace.Card2, 1, Card2Settings), (only.NewPlace, only.Changes, only.Choice.NewPath));

        // Undo changes in between puts Loadout's place back for good.
        var undone = card1Out.Undo().Rebase(both);
        Assert.Equal(((OplPlace?)null, 0, Card1Settings), (undone.NewPlace, undone.Changes, undone.Choice.NewPath));
    }

    [Fact]
    public void NoOplAndNoFileIsO5()
    {
        Assert.True(OplForm.From(Snapshot() with { Apps = [BayInApps()] }).NoOpl);
        Assert.False(OplForm.From(Plain()).NoOpl);

        // A settings file where no OPL is seen: an OPL Loadout doesn't know.
        Assert.False(OplForm.From(Snapshot(FileOf(Card1Settings, "app_mode=1\r\n"))).NoOpl);

        Assert.Equal(("No OPL on the PS2", "Install OPL on the Apps page, then set it up here.", "Go to Apps"), OplTexts.NoOpl(Snapshot()));
    }
}
