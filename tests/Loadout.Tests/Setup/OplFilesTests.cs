using System.Security.Cryptography;
using Loadout.Apps;
using Loadout.Bay;
using Loadout.Persistence;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

public sealed class OplFilesTests : IDisposable
{
    private const string Card1File = "mc0:/OPL/conf_opl.cfg";

    private const string Card2File = "mc1:/OPL/conf_opl.cfg";

    private const string StickFile = "mass0:/conf_opl.cfg";

    private const string DiskFile = "hdd0:+OPL/conf_opl.cfg";

    private const string DiskNetwork = "hdd0:+OPL/conf_network.cfg";

    private const string Settings = "hdd_mode=2\r\napp_mode=1\r\n";

    private const string Network = "ps2_ip_use_dhcp=0\r\nps2_ip_addr=10.0.0.7\r\n";

    // An IPCONFIG.DAT as uLaunchELF and FreeMcBoot keep it: the PS2's address, mask and gateway on one line.
    private const string IpConfig = "192.168.1.20 255.255.255.0 192.168.1.1\r\n";

    private const string CardIpConfig = "mc0:/SYS-CONF/IPCONFIG.DAT";

    private const string SlimInfo = "romver=0160EC20020319\nhdd_boot=unknown\nopl_partition=\nopl_free=0\napa_jail=0\n";

    private const string CommonInfo = "romver=0160EC20020319\nhdd_boot=unknown\nopl_partition=__common\nopl_free=66756608\napa_jail=0\n";

    // Free HDBoot's menu on the hard disk starts the OPL in OPL's APPS.
    private const string FreeHdBoot =
        "launcher=fmcb|" + FreeHdBootCnf + "\nlaunch=" + SetupScenes.Apps + "/OPL/OPNPS2LD.ELF\nlaunch_by=" + FreeHdBootCnf + "|" + SetupScenes.Apps + "/OPL/OPNPS2LD.ELF\n";

    // PS2BBL's settings on memory card 1 start OPL 1.1 from the USB stick.
    private const string Ps2bblStick =
        "launcher=ps2bbl|mc0:/SYS-CONF/PS2BBL.INI\nlaunch=mass0:/OPL/OPNPS2LD-v1.1.0.ELF\nlaunch_by=mc0:/SYS-CONF/PS2BBL.INI|mass0:/OPL/OPNPS2LD-v1.1.0.ELF\n";

    // FreeMcBoot's menu on memory card 1 starts an OPL on the same card.
    private const string FreeMcBootCard =
        "launcher=fmcb|mc0:/SYS-CONF/FREEMCB.CNF\nlaunch=mc0:/APPS/OPNPS2LD.ELF\nlaunch_by=mc0:/SYS-CONF/FREEMCB.CNF|mc0:/APPS/OPNPS2LD.ELF\n";

    private const string O4 = "OPL uses its own network defaults, shown here. Save adds conf_network.cfg beside conf_opl.cfg.";

    private static readonly OplBuilds Known = new([new OplBuild("OPL 1.2 beta", Known: true, Is11: false, NewNumbering: true, HasBdmHdd: true) { Built = new DateOnly(2026, 10, 13) }]);

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-opl-files-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    private static OplChoice Choose(SetupSnapshot snapshot) => OplFiles.Choose(snapshot, Known);

    private static SetupFile On(string path, string text = Settings) => FileOf(path, text);

    [Fact]
    public void ACardsFileComesFirst()
    {
        var choice = Choose(Snapshot(On(Card1File), On(DiskFile)));

        Assert.Equal(Card1File, choice.Path);
        Assert.Equal(OplPlace.Card1, choice.Place);
        Assert.Null(choice.NewPath);
        Assert.False(choice.NewFolder);
        Assert.Equal(OplLock.None, choice.Lock);
        Assert.Equal("conf_opl.cfg on memory card 1", choice.Row);
        // The (i) gives the exact path and the device's name; the copy OPL skips is a muted line under the row.
        Assert.Equal("mc0:/OPL/conf_opl.cfg, on memory card 1 (mc0:). OPL reads it first.", choice.Tip);
        Assert.Equal(["Also on the PS2: conf_opl.cfg on the hard disk, in OPL's partition (OPL skips it while this one is there)."], choice.Notes);
        Assert.Null(choice.Blocked);
        Assert.False(choice.BlockedIsWarning);

        // With a copy on the stick as well, both are named in one line.
        Assert.Equal(
            ["Also on the PS2: conf_opl.cfg on the hard disk, in OPL's partition and on the USB stick (OPL skips them while this one is there)."],
            Choose(Snapshot(On(Card1File), On(StickFile), On(DiskFile))).Notes);
    }

    [Fact]
    public void Card1sEmptyOplFolderHidesCard2sFile()
    {
        var choice = Choose(Snapshot(On(Card2File), On(DiskFile)) with { Card1 = true, Card1HasOplFolder = true });

        Assert.Equal(DiskFile, choice.Path);
        Assert.Equal(OplLock.HddAuto, choice.Lock);
        Assert.Equal("conf_opl.cfg on the hard disk, in OPL's partition", choice.Row);
        Assert.Equal("hdd0:+OPL/conf_opl.cfg, on the hard disk, in OPL's partition (hdd0:+OPL). OPL reads it, as memory card 1 doesn't hold its settings.", choice.Tip);
        Assert.Equal(
            ["Also on the PS2: conf_opl.cfg on memory card 2 (OPL skips it: it looks only at memory card 1, which has an OPL folder)."],
            choice.Notes);

        // With no other copy, OPL reads none: the hard disk gets a new one, which the tip names, and the line still names card 2's.
        var none = Choose(Snapshot(On(Card2File)) with { Card1 = true, Card1HasOplFolder = true });
        Assert.Null(none.Path);
        Assert.Equal(DiskFile, none.NewPath);
        Assert.Equal("None yet", none.Row);
        Assert.Equal("Save makes hdd0:+OPL/conf_opl.cfg, on the hard disk, in OPL's partition (hdd0:+OPL).", none.Tip);
        Assert.Contains("Also on the PS2: conf_opl.cfg on memory card 2 (OPL skips it: it looks only at memory card 1, which has an OPL folder).", none.Notes);
    }

    [Fact]
    public void WithCard1MissingCard2IsTheCard()
    {
        var choice = Choose(Snapshot(On(Card2File), On(DiskFile)));

        Assert.Equal(Card2File, choice.Path);
        Assert.Equal(OplPlace.Card2, choice.Place);
        Assert.Equal("conf_opl.cfg on memory card 2", choice.Row);
        Assert.Equal("mc1:/OPL/conf_opl.cfg, on memory card 2 (mc1:). OPL reads it first.", choice.Tip);
        Assert.Equal(["Also on the PS2: conf_opl.cfg on the hard disk, in OPL's partition (OPL skips it while this one is there)."], choice.Notes);

        // A new file goes to card 2 as well, in an OPL folder Loadout makes.
        var fresh = Choose(Snapshot(SlimInfo) with { Card2 = true });
        Assert.Equal(Card2File, fresh.NewPath);
        Assert.Equal(OplPlace.Card2, fresh.Place);
        Assert.True(fresh.NewFolder);
        Assert.Equal(["OPL uses its own defaults, shown here. Save makes conf_opl.cfg on memory card 2, where OPL looks first."], fresh.Notes);
    }

    [Fact]
    public void TheStartDeviceDecidesBetweenTheStickAndTheHardDisk()
    {
        var disk = Choose(Snapshot(PlusOplInfo + FreeHdBoot, On(StickFile), On(DiskFile)));
        Assert.Equal(DiskFile, disk.Path);
        Assert.Equal(OplLock.HddAuto, disk.Lock);
        Assert.Equal(
            "hdd0:+OPL/conf_opl.cfg, on the hard disk, in OPL's partition (hdd0:+OPL). OPL reads it, as no memory card holds its settings and Free HDBoot starts OPL from the hard disk.",
            disk.Tip);
        Assert.Equal(["Also on the PS2: conf_opl.cfg on the USB stick (OPL skips it while this one is there)."], disk.Notes);

        var stick = Choose(Snapshot(PlusOplInfo + Ps2bblStick, On(StickFile), On(DiskFile)));
        Assert.Equal(StickFile, stick.Path);
        Assert.Equal(OplLock.BdmAuto, stick.Lock);
        Assert.Equal(
            "mass0:/conf_opl.cfg, on the USB stick (mass0:). OPL reads it, as no memory card holds its settings and PS2BBL starts OPL from the USB stick.",
            stick.Tip);

        // An OPL started from a memory card skips that device: the stick's comes before the hard disk's.
        var card = Choose(Snapshot(PlusOplInfo + FreeMcBootCard, On(StickFile), On(DiskFile)));
        Assert.Equal(StickFile, card.Path);
        Assert.Equal("mass0:/conf_opl.cfg, on the USB stick (mass0:). OPL reads it, as no memory card holds its settings.", card.Tip);
        Assert.Contains("Also on the PS2: conf_opl.cfg on the hard disk, in OPL's partition (OPL skips it while this one is there).", card.Notes);

        // With no launcher that starts an OPL, the tab edits the file OPL reads when started from the hard disk (the spec's
        // "Which file, and why that one"), and says the stick's is read from the stick.
        var none = Choose(Snapshot(On(StickFile), On(DiskFile)));
        Assert.Equal(DiskFile, none.Path);
        Assert.Equal(
            "hdd0:+OPL/conf_opl.cfg, on the hard disk, in OPL's partition (hdd0:+OPL). OPL reads it when it starts from the hard disk, as no memory card holds its settings. OPL started from the USB stick reads the copy there instead.",
            none.Tip);

        // One copy alone is read from wherever OPL starts.
        Assert.Equal("hdd0:+OPL/conf_opl.cfg, on the hard disk, in OPL's partition (hdd0:+OPL). OPL reads it, as no memory card holds its settings.", Choose(Snapshot(PlusOplInfo + Ps2bblStick, On(DiskFile))).Tip);
    }

    [Fact]
    public void AnOplUnderANameOfTheOwnersChoiceIsTheOplALauncherStarts()
    {
        // Free HDBoot's menu starts APPS/MyLoader/BOOT.ELF, as Add an app → From a file… stores a program: with an OPL's
        // version inside its file (F36) it is the OPL that menu starts; the same file without one is any program.
        const string target = SetupScenes.Apps + "/MyLoader/BOOT.ELF";
        const string item = "hdd0:+OPL:pfs:/APPS/MyLoader/BOOT.ELF";
        var info = PlusOplInfo + "launcher=fmcb|" + FreeHdBootCnf + "\nlaunch=" + target + "\nlaunch_by=" + FreeHdBootCnf + "|" + target + "\n";
        var program = new PsApp("MyLoader", "MyLoader", "BOOT.ELF", 6000, new string('c', 64), null, null, false, false, [])
        {
            Path = SetupScenes.Apps + "/MyLoader",
            Files = [new PsAppFile(target, 6000)],
        };
        var opl = Snapshot(info, On(StickFile), On(DiskFile)) with { Apps = [program with { ElfFacts = new OplElfFacts("v1.2.0-Beta-2271-b3a2199", true, true) }] };
        var other = opl with { Apps = [program] };

        Assert.True(OplFiles.IsOpl(opl, target));
        Assert.False(OplFiles.IsOpl(other, target));

        // So OPL starts from the hard disk, and the tab's tip names the launcher that starts it.
        Assert.Equal(OplPlace.HardDisk, OplFiles.StartDevice(opl));
        Assert.Null(OplFiles.StartDevice(other));
        Assert.Equal(
            "hdd0:+OPL/conf_opl.cfg, on the hard disk, in OPL's partition (hdd0:+OPL). OPL reads it, as no memory card holds its settings and Free HDBoot starts OPL from the hard disk.",
            Choose(opl).Tip);
        Assert.Equal(
            "hdd0:+OPL/conf_opl.cfg, on the hard disk, in OPL's partition (hdd0:+OPL). OPL reads it when it starts from the hard disk, as no memory card holds its settings. OPL started from the USB stick reads the copy there instead.",
            Choose(other).Tip);

        // A start-up menu's item that starts it, and a way to start Loadout Bay through it, take it as OPL too: with Loadout
        // Bay in OPL's APPS and that item the only way to it, OPL's settings tab refuses to turn Apps off.
        Assert.True(BayWays.MaybeIsOpl(opl, item));
        Assert.False(BayWays.MaybeIsOpl(other, item));
        var menu = FileOf(FreeHdBootCnf, MenuText("Open PS2 Loader|" + item));
        var reachable = OplForm.From(Snapshot(info, menu, On(Card1File)) with { Apps = [BayInApps(), .. opl.Apps] });
        Assert.False(reachable.AppsOffEnabled);
        Assert.Equal("Loadout Bay could no longer be started. Keep Apps on, or first add Loadout Bay to Free HDBoot's menu on the Start-up menu tab.", reachable.AppsRefusal);
        Assert.True(OplForm.From(Snapshot(info, menu, On(Card1File)) with { Apps = [BayInApps(), program] }).AppsOffEnabled);
    }

    [Fact]
    public void StartDeviceIsTheHardDisksWhenTwoDiffer()
    {
        Assert.Equal(OplPlace.HardDisk, OplFiles.StartDevice(Snapshot(PlusOplInfo + FreeHdBoot)));
        Assert.Equal(OplPlace.Stick, OplFiles.StartDevice(Snapshot(PlusOplInfo + Ps2bblStick)));
        Assert.Equal(OplPlace.HardDisk, OplFiles.StartDevice(Snapshot(PlusOplInfo + Ps2bblStick + FreeHdBoot)));
        Assert.Null(OplFiles.StartDevice(Snapshot(PlusOplInfo + FreeMcBootCard)));
        Assert.Null(OplFiles.StartDevice(Snapshot()));

        // wLaunchELF on the stick isn't an OPL.
        Assert.Null(OplFiles.StartDevice(Snapshot(PlusOplInfo + "launcher=ps2bbl|mc0:/SYS-CONF/PS2BBL.INI\nlaunch=mass0:/WLE_ISR.ELF\n"
            + "launch_by=mc0:/SYS-CONF/PS2BBL.INI|mass0:/WLE_ISR.ELF\n")));

        // An older Loadout Bay doesn't say which launcher starts what: each launcher found counts for each file.
        Assert.Equal(OplPlace.Stick, OplFiles.StartDevice(Snapshot(PlusOplInfo + "launcher=ps2bbl|mc0:/SYS-CONF/PS2BBL.INI\nlaunch=mass0:/OPL/OPNPS2LD.ELF\n")));

        // A file its launcher doesn't read starts nothing: PS2BBL reads its hard disk's file before card 1's.
        Assert.Null(OplFiles.StartDevice(Snapshot(PlusOplInfo + "launcher=ps2bbl|hdd0:__sysconf/PS2BBL/CONFIG.INI\n" + Ps2bblStick)));

        // An OPL in OPL's APPS known by its SHA-256, whatever its ELF's name.
        var renamed = PlusOplInfo + "launcher=fmcb|" + FreeHdBootCnf + "\nlaunch=" + SetupScenes.Apps + "/OPL-1.1/OPL.ELF\nlaunch_by=" + FreeHdBootCnf + "|" + SetupScenes.Apps + "/OPL-1.1/OPL.ELF\n";
        var opl11 = new PsApp("OPL-1.1", "OPL 1.1", "OPL.ELF", 1_364_436, new string('a', 64), KnownApps.Opl11, "1.1.0", false, false, [])
        {
            Path = SetupScenes.Apps + "/OPL-1.1",
            KnownBy = AppKnownBy.Hash,
        };
        Assert.Equal(OplPlace.HardDisk, OplFiles.StartDevice(Snapshot(renamed) with { Apps = [opl11] }));
        Assert.Null(OplFiles.StartDevice(Snapshot(renamed)));
    }

    [Fact]
    public void AFileOnTheHardDiskLocksHddAuto()
    {
        var plus = Choose(Snapshot(On(DiskFile)));
        Assert.Equal(DiskFile, plus.Path);
        Assert.Equal(OplPlace.HardDisk, plus.Place);
        Assert.Equal(OplLock.HddAuto, plus.Lock);
        Assert.Equal("conf_opl.cfg on the hard disk, in OPL's partition", plus.Row);
        Assert.Equal("hdd0:+OPL/conf_opl.cfg, on the hard disk, in OPL's partition (hdd0:+OPL). OPL reads it, as no memory card holds its settings.", plus.Tip);
        Assert.Empty(plus.Notes);

        var common = Choose(Snapshot(CommonInfo, On("hdd0:__common/OPL/conf_opl.cfg")));
        Assert.Equal("hdd0:__common/OPL/conf_opl.cfg", common.Path);
        Assert.Equal(OplLock.HddAuto, common.Lock);
        Assert.Equal("conf_opl.cfg on the hard disk, in OPL's folder", common.Row);
    }

    [Fact]
    public void AFileOnTheStickLocksBdmAutoAndSaysItsThereWhileTheStickIs()
    {
        var choice = Choose(Snapshot(SlimInfo, On(StickFile)));

        Assert.Equal(StickFile, choice.Path);
        Assert.Equal(OplPlace.Stick, choice.Place);
        Assert.Equal(OplLock.BdmAuto, choice.Lock);
        Assert.Equal("conf_opl.cfg on the USB stick", choice.Row);
        Assert.Equal("mass0:/conf_opl.cfg, on the USB stick (mass0:). OPL reads it, as no memory card holds its settings.", choice.Tip);
        Assert.Equal(["The settings are there while this USB stick is in the PS2."], choice.Notes);
    }

    [Fact]
    public void ANewFileGoesToTheHardDiskThenTheStickOplStartsFromThenTheCard()
    {
        // (a) OPL's partition, even with a stick OPL starts from and a card.
        var disk = Choose(Snapshot(PlusOplInfo + Ps2bblStick) with { Stick = true, Card1 = true });
        Assert.Null(disk.Path);
        Assert.Equal(DiskFile, disk.NewPath);
        Assert.Equal(OplPlace.HardDisk, disk.Place);
        Assert.False(disk.NewFolder);
        Assert.Equal(OplLock.HddAuto, disk.Lock);
        Assert.Equal("None yet", disk.Row);
        Assert.Equal("Save makes hdd0:+OPL/conf_opl.cfg, on the hard disk, in OPL's partition (hdd0:+OPL).", disk.Tip);
        Assert.Equal(
            ["OPL uses its own defaults, shown here. Save makes conf_opl.cfg on the hard disk, in OPL's partition, which OPL reads when no memory card holds its settings."],
            disk.Notes);
        Assert.Null(disk.Blocked);
        Assert.Equal("hdd0:__common/OPL/conf_opl.cfg", Choose(Snapshot(CommonInfo)).NewPath);

        // (b) No partition: the stick a launcher starts OPL from.
        var stick = Choose(Snapshot(SlimInfo + Ps2bblStick) with { Stick = true, Card1 = true });
        Assert.Equal(StickFile, stick.NewPath);
        Assert.Equal(OplPlace.Stick, stick.Place);
        Assert.Equal(OplLock.BdmAuto, stick.Lock);
        Assert.Equal(
            ["OPL uses its own defaults, shown here. Save makes conf_opl.cfg on the USB stick, which OPL reads when no memory card holds its settings."],
            stick.Notes);

        // (c) Neither: card 1, in a new OPL folder; a stick that OPL doesn't start from doesn't count.
        var card = Choose(Snapshot(SlimInfo) with { Stick = true, Card1 = true });
        Assert.Equal(Card1File, card.NewPath);
        Assert.Equal(OplPlace.Card1, card.Place);
        Assert.True(card.NewFolder);
        Assert.Equal(OplLock.None, card.Lock);
        Assert.Equal(["OPL uses its own defaults, shown here. Save makes conf_opl.cfg on memory card 1, where OPL looks first."], card.Notes);
        Assert.Equal(Card1File, Choose(Snapshot(SlimInfo + Ps2bblStick) with { Card1 = true }).NewPath);

        // (d) Only card 2 has an OPL folder: OPL picks card 2.
        var card2 = Choose(Snapshot(SlimInfo) with { Card1 = true, Card2 = true, Card2HasOplFolder = true });
        Assert.Equal(Card2File, card2.NewPath);
        Assert.False(card2.NewFolder);
        Assert.Equal(["OPL uses its own defaults, shown here. Save makes conf_opl.cfg on memory card 2, where OPL looks first."], card2.Notes);

        // (e) Nowhere: the controls stay, and Task 10's save bar says O3; nothing here blocks the tab.
        var nowhere = Choose(Snapshot(SlimInfo));
        Assert.Null(nowhere.Path);
        Assert.Null(nowhere.NewPath);
        Assert.Null(nowhere.Blocked);
        Assert.Null(nowhere.Place);
        Assert.Equal(OplLock.None, nowhere.Lock);
        Assert.Equal("None yet", nowhere.Row);
        Assert.Empty(nowhere.Notes);
        Assert.Null(nowhere.NetworkPath);
        Assert.Equal(string.Empty, nowhere.NetworkNote);
    }

    [Fact]
    public void AHardDiskWithoutOplsPartitionCountsAsNone()
    {
        const string NoPartition = "romver=0160EC20020319\nhdd_boot=1\nopl_partition=\nopl_free=0\napa_jail=0\n";

        Assert.Equal(Card1File, Choose(Snapshot(NoPartition) with { Card1 = true }).NewPath);
        Assert.Equal(StickFile, Choose(Snapshot(NoPartition + Ps2bblStick) with { Card1 = true, Stick = true }).NewPath);

        // OPL looks for no file on the hard disk without its partition.
        var stray = Choose(Snapshot(NoPartition, On(DiskFile)) with { Card1 = true });
        Assert.Null(stray.Path);
        Assert.Equal(Card1File, stray.NewPath);
    }

    [Fact]
    public void TheNetworkFileIsTheOneOplReads()
    {
        var beside = Choose(Snapshot(On(DiskFile), On(DiskNetwork, Network)));
        Assert.Equal(DiskNetwork, beside.NetworkPath);
        Assert.False(beside.NetworkIsNew);
        Assert.False(beside.NetworkElsewhere);
        Assert.Equal(string.Empty, beside.NetworkNote);

        // A card's file with none beside it: OPL looks again and takes the hard disk's, beside the conf_opl.cfg there.
        var elsewhere = Choose(Snapshot(On(Card1File), On(DiskFile), On(DiskNetwork, Network)));
        Assert.Equal(Card1File, elsewhere.Path);
        Assert.Equal(DiskNetwork, elsewhere.NetworkPath);
        Assert.True(elsewhere.NetworkElsewhere);
        Assert.False(elsewhere.NetworkIsNew);
        Assert.Equal("OPL takes these from conf_network.cfg on the hard disk, as none is beside conf_opl.cfg. Save changes them there.", elsewhere.NetworkNote);

        // None anywhere OPL looks: a new one beside conf_opl.cfg.
        var none = Choose(Snapshot(On(Card1File)));
        Assert.Equal("mc0:/OPL/conf_network.cfg", none.NetworkPath);
        Assert.True(none.NetworkIsNew);
        Assert.False(none.NetworkElsewhere);
        Assert.Equal(O4, none.NetworkNote);

        // A conf_network.cfg on the stick with no conf_opl.cfg there isn't read.
        var lone = Choose(Snapshot(On(Card1File), On("mass0:/conf_network.cfg", Network)));
        Assert.Equal("mc0:/OPL/conf_network.cfg", lone.NetworkPath);
        Assert.True(lone.NetworkIsNew);

        // OPL stops at the first device with conf_opl.cfg: the stick's has none beside it, so the hard disk's isn't read.
        var stops = Choose(Snapshot(PlusOplInfo + Ps2bblStick, On(Card1File), On(StickFile), On(DiskFile), On(DiskNetwork, Network)));
        Assert.Equal("mc0:/OPL/conf_network.cfg", stops.NetworkPath);
        Assert.True(stops.NetworkIsNew);

        // A file on the hard disk or the stick reads only the one beside it.
        var stick = Choose(Snapshot(SlimInfo, On(StickFile)));
        Assert.Equal("mass0:/conf_network.cfg", stick.NetworkPath);
        Assert.True(stick.NetworkIsNew);

        // A new settings file's network file goes beside it.
        var fresh = Choose(Snapshot());
        Assert.Equal(DiskNetwork, fresh.NetworkPath);
        Assert.True(fresh.NetworkIsNew);
        Assert.Equal(O4, fresh.NetworkNote);

        // The values shown are those OPL uses: the file's, or OPL's defaults with none.
        var read = OplSettings.NetDefaults with { Dhcp = false, Ip = "10.0.0.7" };
        Assert.Equal(read, beside.NetworkValues);
        Assert.Equal(read, elsewhere.NetworkValues);
        Assert.Equal(OplSettings.NetDefaults, none.NetworkValues);
        Assert.Equal(OplSettings.NetDefaults, lone.NetworkValues);
        Assert.Equal(OplSettings.NetDefaults, fresh.NetworkValues);
    }

    [Fact]
    public void WithNoNetworkFileBesideItsSettingsOplReadsIpConfigDat()
    {
        var fromIpConfig = OplSettings.NetDefaults with { Ip = "192.168.1.20", Mask = "255.255.255.0", Gateway = "192.168.1.1", Dns = "192.168.1.1" };

        // The card OPL reads gives OPL the PS2's address from its SYS-CONF/IPCONFIG.DAT, so OPL never looks on the hard
        // disk: Save adds conf_network.cfg beside conf_opl.cfg, which OPL reads before IPCONFIG.DAT.
        var card = Choose(Snapshot(On(Card1File), On(CardIpConfig, IpConfig), On(DiskFile), On(DiskNetwork, Network)));
        Assert.Equal("mc0:/OPL/conf_network.cfg", card.NetworkPath);
        Assert.True(card.NetworkIsNew);
        Assert.False(card.NetworkElsewhere);
        Assert.Equal(
            "OPL takes the PS2's address from IPCONFIG.DAT on memory card 1, and its own defaults for the rest, shown here. Save adds conf_network.cfg beside conf_opl.cfg.",
            card.NetworkNote);
        Assert.Equal(fromIpConfig, card.NetworkValues);
        Assert.Null(card.NetworkBlocked);

        // Without it, the hard disk's as before.
        var elsewhere = Choose(Snapshot(On(Card1File), On(DiskFile), On(DiskNetwork, Network)));
        Assert.Equal(DiskNetwork, elsewhere.NetworkPath);
        Assert.True(elsewhere.NetworkElsewhere);

        // A file on the stick: the IPCONFIG.DAT beside it.
        var stick = Choose(Snapshot(SlimInfo, On(StickFile), On("mass0:/IPCONFIG.DAT", IpConfig)));
        Assert.Equal("mass0:/conf_network.cfg", stick.NetworkPath);
        Assert.True(stick.NetworkIsNew);
        Assert.Equal(
            "OPL takes the PS2's address from IPCONFIG.DAT on the USB stick, and its own defaults for the rest, shown here. Save adds conf_network.cfg beside conf_opl.cfg.",
            stick.NetworkNote);
        Assert.Equal(fromIpConfig, stick.NetworkValues);

        // A card's file without either: OPL looks again and takes the IPCONFIG.DAT beside the conf_opl.cfg it finds.
        var again = Choose(Snapshot(On(Card1File), On(StickFile), On("mass0:/IPCONFIG.DAT", IpConfig)));
        Assert.Equal("mc0:/OPL/conf_network.cfg", again.NetworkPath);
        Assert.False(again.NetworkElsewhere);
        Assert.StartsWith("OPL takes the PS2's address from IPCONFIG.DAT on the USB stick,", again.NetworkNote, StringComparison.Ordinal);
        Assert.Equal(fromIpConfig, again.NetworkValues);

        // conf_network.cfg beside conf_opl.cfg comes first.
        var beside = Choose(Snapshot(On(Card1File), On("mc0:/OPL/conf_network.cfg", Network), On(CardIpConfig, IpConfig)));
        Assert.Equal("mc0:/OPL/conf_network.cfg", beside.NetworkPath);
        Assert.False(beside.NetworkIsNew);
        Assert.Equal(string.Empty, beside.NetworkNote);

        // Only the card OPL picks counts: memory card 2's isn't read while OPL's settings are on memory card 1.
        var otherCard = Choose(Snapshot(On(Card1File), On("mc1:/SYS-CONF/IPCONFIG.DAT", IpConfig)));
        Assert.Equal(O4, otherCard.NetworkNote);
        Assert.Equal(OplSettings.NetDefaults, otherCard.NetworkValues);

        // A first settings file on a FreeMcBoot card: OPL takes the card's IPCONFIG.DAT now, and after Save too.
        var fresh = Choose(Snapshot(SlimInfo, On(CardIpConfig, IpConfig)));
        Assert.Equal(Card1File, fresh.NewPath);
        Assert.Equal("mc0:/OPL/conf_network.cfg", fresh.NetworkPath);
        Assert.True(fresh.NetworkIsNew);
        Assert.StartsWith("OPL takes the PS2's address from IPCONFIG.DAT on memory card 1,", fresh.NetworkNote, StringComparison.Ordinal);
        Assert.Equal(fromIpConfig, fresh.NetworkValues);

        // One Loadout Bay couldn't read leaves the network settings as they are.
        var failed = Choose(Snapshot(On(Card1File), new SetupFile(CardIpConfig, null, false, false, "The PS2's hard disk driver reported an error.")));
        Assert.Null(failed.Blocked);
        Assert.Equal("Loadout couldn't read IPCONFIG.DAT on memory card 1: The PS2's hard disk driver reported an error.", failed.NetworkBlocked);
    }

    [Fact]
    public void AFileThatCantBeReadSafelyBlocksTheTab()
    {
        var withNul = new SetupFile(DiskFile, [.. Latin1("hdd_mode=2\r\n"), 0, .. Latin1("app_mode=1\r\n")], false, false, null);
        var choice = Choose(Snapshot(withNul));

        Assert.Equal(DiskFile, choice.Path);
        Assert.Equal("conf_opl.cfg on the hard disk, in OPL's partition", choice.Row);
        Assert.Equal("Loadout can't read conf_opl.cfg safely, so it changes nothing in it.", choice.Blocked);
        Assert.True(choice.BlockedIsWarning);
        Assert.Null(choice.NetworkBlocked);

        // A copy OPL doesn't read blocks nothing.
        Assert.Null(Choose(Snapshot(On(Card1File), withNul)).Blocked);
    }

    [Fact]
    public void ANetworkFileThatCantBeReadBlocksOnlyTheNetworkSettings()
    {
        var network = Choose(Snapshot(On(DiskFile), On(DiskNetwork, "not a setting\r\n")));
        Assert.Null(network.Blocked);
        Assert.False(network.BlockedIsWarning);
        Assert.Equal("Loadout can't read conf_network.cfg safely, so it changes nothing in it.", network.NetworkBlocked);
        Assert.Equal(OplSettings.NetDefaults, network.NetworkValues);

        // One Loadout Bay couldn't read, by its own name.
        var failed = new SetupFile(DiskNetwork, null, false, false, "The PS2's hard disk driver reported an error.");
        var choice = Choose(Snapshot(On(DiskFile), failed));
        Assert.Null(choice.Blocked);
        Assert.Equal(
            "Loadout couldn't read conf_network.cfg on the hard disk, in OPL's partition: The PS2's hard disk driver reported an error.",
            choice.NetworkBlocked);

        // A readable one blocks nothing.
        Assert.Null(Choose(Snapshot(On(DiskFile), On(DiskNetwork, Network))).NetworkBlocked);
    }

    [Fact]
    public void AMultiInstallCardBlocksTheTab()
    {
        var choice = Choose(Snapshot(PlusOplInfo + "marker=mc0:/SYS-CONF/FMCBUINST.dat\n", On(Card1File)));

        Assert.Equal(Card1File, choice.Path);
        Assert.Equal("FreeMcBoot is set up on memory card 1 for several PS2 models, so Loadout doesn't change FreeMcBoot's files or OPL's settings there. The card's saves can be changed on the Memory cards tab.", choice.Blocked);
        Assert.True(choice.BlockedIsWarning);

        // A new file that would go on such a card too.
        var fresh = Choose(Snapshot(SlimInfo + "marker=mc1:/SYS-CONF/uninstall.dat\n") with { Card2 = true });
        Assert.Equal(Card2File, fresh.NewPath);
        Assert.Equal("FreeMcBoot is set up on memory card 2 for several PS2 models, so Loadout doesn't change FreeMcBoot's files or OPL's settings there. The card's saves can be changed on the Memory cards tab.", fresh.Blocked);
    }

    [Fact]
    public void APlaceTheGuardNeverChangesBlocksTheTabWithTheGuardsReason()
    {
        var never = On(DiskFile) with { Class = BayPathClass.Never, Reason = "Loadout can't change this place yet." };
        var choice = Choose(Snapshot(never));

        Assert.Equal("Loadout can't change this place yet.", choice.Blocked);
        Assert.True(choice.BlockedIsWarning);

        // With no reason from the guard, Loadout says it plainly.
        Assert.Equal(
            "Loadout Bay never changes conf_opl.cfg on the hard disk, in OPL's partition.",
            Choose(Snapshot(On(DiskFile) with { Class = BayPathClass.Never })).Blocked);

        // A file the guard changes after a yes is OPL's file as usual.
        Assert.Null(Choose(Snapshot(On(DiskFile) with { Class = BayPathClass.Confirm, Reason = "OPL keeps its settings in this file." })).Blocked);
    }

    [Fact]
    public void AFileLoadoutBayCouldntReadBlocksTheTabWithItsMessageInPlainWords()
    {
        var busy = new SetupFile(Card1File, null, false, false, "Loadout Bay is installing a game, so mc0:/OPL/conf_opl.cfg has to wait.");
        var choice = Choose(Snapshot(busy, On(DiskFile)));

        Assert.Equal(Card1File, choice.Path);
        Assert.Equal("conf_opl.cfg on memory card 1", choice.Row);
        Assert.Equal("Loadout couldn't read conf_opl.cfg on memory card 1: Loadout Bay is installing a game, so conf_opl.cfg has to wait.", choice.Blocked);
        Assert.True(choice.BlockedIsWarning);

        // A folder Loadout Bay couldn't list, by its plain name.
        var folder = new SetupFile(DiskFile, null, false, false, "Loadout Bay can't do that with hdd0:+OPL.");
        Assert.Equal(
            "Loadout couldn't read conf_opl.cfg on the hard disk, in OPL's partition: Loadout Bay can't do that with OPL's partition.",
            Choose(Snapshot(folder)).Blocked);

        // A message that would still show a place in Loadout Bay's own form is left out.
        var odd = new SetupFile(StickFile, null, false, false, "Loadout Bay found nothing at mass0:/, or its folder isn't there.");
        Assert.Equal("Loadout couldn't read conf_opl.cfg on the USB stick.", Choose(Snapshot(SlimInfo, odd)).Blocked);
    }

    [Fact]
    public void AnUnknownOplsLineIsTheTabsOwnNotTheFilesNote()
    {
        // The one line, with its (i), is OplForm.UnknownNote's; the file's notes don't repeat it.
        var unknown = new OplBuilds([new OplBuild("Open PS2 Loader", Known: false, Is11: false, NewNumbering: false, HasBdmHdd: false)]);

        Assert.Equal(["The settings are there while this USB stick is in the PS2."], OplFiles.Choose(Snapshot(SlimInfo, On(StickFile)), unknown).Notes);
        Assert.Empty(Choose(Snapshot(On(DiskFile))).Notes);
    }

    [Fact]
    public void TwoOplsThatReadDifferentFilesNameTheOther()
    {
        var choice = Choose(Snapshot(PlusOplInfo + Ps2bblStick + FreeHdBoot, On(StickFile), On(DiskFile)));

        Assert.Equal(DiskFile, choice.Path);
        Assert.Equal(OplLock.HddAuto, choice.Lock);
        Assert.Equal(
            "hdd0:+OPL/conf_opl.cfg, on the hard disk, in OPL's partition (hdd0:+OPL). OPL reads it, as no memory card holds its settings and Free HDBoot starts OPL from the hard disk. "
            + "OPL 1.1, which PS2BBL starts from the USB stick, reads the copy there instead.",
            choice.Tip);
        Assert.Empty(choice.Notes);

        // An OPL whose name doesn't tell its version is named by what starts it.
        var unnamed = Choose(Snapshot(PlusOplInfo + Ps2bblStick.Replace("OPNPS2LD-v1.1.0.ELF", "OPNPS2LD.ELF", StringComparison.Ordinal) + FreeHdBoot, On(StickFile), On(DiskFile)));
        Assert.EndsWith(" The OPL that PS2BBL starts from the USB stick reads the copy there instead.", unnamed.Tip, StringComparison.Ordinal);

        // With the file on a card, both OPLs read it.
        var card = Choose(Snapshot(PlusOplInfo + Ps2bblStick + FreeHdBoot, On(Card1File), On(StickFile), On(DiskFile)));
        Assert.Equal("mc0:/OPL/conf_opl.cfg, on memory card 1 (mc0:). OPL reads it first.", card.Tip);
        Assert.Equal(["Also on the PS2: conf_opl.cfg on the hard disk, in OPL's partition and on the USB stick (OPL skips them while this one is there)."], card.Notes);
    }

    // "Where should OPL's settings go?" (P5): the places as the picker lists them, by place, label and line.
    private static (OplPlace, string, string)[] Offered(OplPlaces places) => [.. places.Offered.Select(offer => (offer.Place, offer.Label, offer.Line))];

    private const string HardDiskLabel = "Hard disk, in OPL's partition (hdd0:+OPL) · recommended";

    private const string HardDiskLine = "Loadout keeps OPL's settings here. OPL reads them while no memory card holds OPL's settings; HDD (APA) Start Mode is then always Auto.";

    private const string Card1Line = "OPL looks here first. Loadout makes an OPL folder here, with OPL's icon.";

    private const string Card2Line = "OPL reads it only while memory card 1 has no OPL folder.";

    [Fact]
    public void ThePlacesForANewFileAreThoseOplWouldReadLoadoutsOwnFirst()
    {
        // No launcher, so the OPL a launcher starts counts as started from the hard disk: OPL looks at its card, then the
        // hard disk, then the stick. Loadout's own place, OPL's partition, comes first and is marked.
        var all = OplFiles.Places(Snapshot(PlusOplInfo) with { Card1 = true, Card2 = true, Stick = true }, Known);
        Assert.Equal(
            [
                (OplPlace.HardDisk, HardDiskLabel, HardDiskLine),
                (OplPlace.Card1, "Memory card 1 (mc0:/OPL)", Card1Line),
                (OplPlace.Card2, "Memory card 2 (mc1:/OPL)", Card2Line),
                (OplPlace.Stick, "USB stick (mass0:/conf_opl.cfg)", "OPL reads it only while this USB stick is in the PS2 and neither a memory card nor the hard disk holds OPL's settings. BDM Start Mode is then always Auto."),
            ],
            Offered(all));
        Assert.Equal(["hdd0:+OPL/conf_opl.cfg", Card1File, Card2File, StickFile], all.Offered.Select(offer => offer.Path));
        Assert.Equal([true, false, false, false], all.Offered.Select(offer => offer.Recommended));
        Assert.Empty(all.NotOffered);
        Assert.True(all.Any);

        // Memory card 1 with an OPL folder: OPL looks only at it, so memory card 2 isn't offered; the stick is out.
        var folder = OplFiles.Places(Snapshot(PlusOplInfo) with { Card1 = true, Card1HasOplFolder = true, Card2 = true }, Known);
        Assert.Equal(
            [(OplPlace.HardDisk, HardDiskLabel, HardDiskLine), (OplPlace.Card1, "Memory card 1 (mc0:/OPL)", "OPL looks here first. OPL's folder is here already.")],
            Offered(folder));
        Assert.Equal(
            ["Memory card 2 isn't offered: OPL looks only at memory card 1, which has an OPL folder.", "The USB stick isn't offered: it isn't in the PS2."],
            folder.NotOffered);

        // Only memory card 2 has an OPL folder: a new one on memory card 1 is read instead, which its line says.
        var card2Folder = OplFiles.Places(Snapshot(PlusOplInfo) with { Card1 = true, Card2 = true, Card2HasOplFolder = true }, Known);
        Assert.Equal(
            [
                (OplPlace.HardDisk, HardDiskLabel, HardDiskLine),
                (OplPlace.Card1, "Memory card 1 (mc0:/OPL)", Card1Line + " OPL then looks at memory card 1 instead of memory card 2's OPL folder."),
                (OplPlace.Card2, "Memory card 2 (mc1:/OPL)", Card2Line),
            ],
            Offered(card2Folder));

        // Memory card 1 out, memory card 2 in.
        var card1Out = OplFiles.Places(Snapshot(PlusOplInfo) with { Card2 = true }, Known);
        Assert.Equal([OplPlace.HardDisk, OplPlace.Card2], card1Out.Offered.Select(offer => offer.Place));
        Assert.Equal(["Memory card 1 isn't offered: it isn't in the PS2.", "The USB stick isn't offered: it isn't in the PS2."], card1Out.NotOffered);

        // No OPL partition: Loadout's own place is memory card 1, and the stick follows it; with OPL counted as started
        // from the hard disk the stick's line names no hard disk, as there is none to look at.
        var slim = OplFiles.Places(Snapshot(SlimInfo) with { Card1 = true, Stick = true }, Known);
        Assert.Equal(
            [
                (OplPlace.Card1, "Memory card 1 (mc0:/OPL) · recommended", "Loadout keeps OPL's settings here. " + Card1Line),
                (OplPlace.Stick, "USB stick (mass0:/conf_opl.cfg)", "OPL reads it only while this USB stick is in the PS2 and no memory card holds OPL's settings. BDM Start Mode is then always Auto."),
            ],
            Offered(slim));
        Assert.Equal(["Memory card 2 isn't offered: it isn't in the PS2.", "The hard disk isn't offered: Loadout Bay doesn't see a hard disk with OPL's partition."], slim.NotOffered);

        // One place only: nothing to choose.
        var one = OplFiles.Places(Snapshot(SlimInfo) with { Card1 = true }, Known);
        Assert.Single(one.Offered);
        Assert.False(one.Any);

        // OPL's folder in __common names it so.
        var common = OplFiles.Places(Snapshot(CommonInfo) with { Card1 = true }, Known);
        Assert.Equal("Hard disk, in OPL's folder (hdd0:__common/OPL) · recommended", common.Offered[0].Label);
        Assert.Equal("hdd0:__common/OPL/conf_opl.cfg", common.Offered[0].Path);
    }

    [Fact]
    public void ACardThatIsntFormattedIsntOfferedForThatReason()
    {
        // CARD_INFO tells a card in slot 2 that isn't formatted from an empty slot, which its listing can't.
        var unformatted = OplFiles.Places(Snapshot(PlusOplInfo) with { Card1 = true, CardSlots = Slots(BayCardKind.Ps2, BayCardKind.Ps2Unformatted) }, Known);
        Assert.Equal([OplPlace.HardDisk, OplPlace.Card1], unformatted.Offered.Select(offer => offer.Place));
        Assert.Equal(["Memory card 2 isn't offered: it isn't formatted.", "The USB stick isn't offered: it isn't in the PS2."], unformatted.NotOffered);

        var card1 = OplFiles.Places(Snapshot(PlusOplInfo) with { Card2 = true, CardSlots = Slots(BayCardKind.Ps2Unformatted, BayCardKind.Ps2) }, Known);
        Assert.Equal("Memory card 1 isn't offered: it isn't formatted.", card1.NotOffered[0]);

        // A PlayStation card, or another kind such as a PocketStation, is in the slot but isn't a PS2 memory card.
        foreach (var kind in new[] { BayCardKind.PlayStation, BayCardKind.Other })
        {
            var other = OplFiles.Places(Snapshot(PlusOplInfo) with { Card1 = true, CardSlots = Slots(BayCardKind.Ps2, kind) }, Known);
            Assert.Equal("Memory card 2 isn't offered: it isn't a PS2 memory card.", other.NotOffered[0]);
        }

        // An empty slot, and a Loadout Bay without CARD_INFO (or whose CARD_INFO failed), say it isn't in the PS2, as before.
        foreach (var slots in new[] { Slots(BayCardKind.Ps2, BayCardKind.None), null })
        {
            var out2 = OplFiles.Places(Snapshot(PlusOplInfo) with { Card1 = true, CardSlots = slots }, Known);
            Assert.Equal("Memory card 2 isn't offered: it isn't in the PS2.", out2.NotOffered[0]);
        }
    }

    [Fact]
    public void ThePlacesFollowOplsOrderForTheDeviceItStartsFrom()
    {
        // PS2BBL starts OPL from the stick: OPL looks at the stick before the hard disk, which the lines say.
        var stickOpl = OplFiles.Places(Snapshot(PlusOplInfo + Ps2bblStick) with { Card1 = true, Stick = true }, Known);
        Assert.Equal(
            [
                (OplPlace.HardDisk, HardDiskLabel, "Loadout keeps OPL's settings here. OPL reads them while neither a memory card nor a USB stick holds OPL's settings; HDD (APA) Start Mode is then always Auto."),
                (OplPlace.Card1, "Memory card 1 (mc0:/OPL)", Card1Line),
                (OplPlace.Stick, "USB stick (mass0:/conf_opl.cfg)", "OPL reads it only while this USB stick is in the PS2 and no memory card holds OPL's settings. BDM Start Mode is then always Auto."),
            ],
            Offered(stickOpl));

        // Without OPL's partition, the stick OPL starts from is Loadout's own place.
        var slim = OplFiles.Places(Snapshot(SlimInfo + Ps2bblStick) with { Card1 = true, Stick = true }, Known);
        Assert.Equal([(OplPlace.Stick, true), (OplPlace.Card1, false)], slim.Offered.Select(offer => (offer.Place, offer.Recommended)));
        Assert.Equal("USB stick (mass0:/conf_opl.cfg) · recommended", slim.Offered[0].Label);

        // With only OPL 1.1s on the PS2, the hard disk's line names the setting as OPL 1.1 does.
        var opl11 = new OplBuilds([new OplBuild("OPL 1.1", Known: true, Is11: true, NewNumbering: false, HasBdmHdd: false)]);
        Assert.Equal(
            "Loadout keeps OPL's settings here. OPL reads them while no memory card holds OPL's settings; HDD Device Start Mode is then always Auto.",
            OplFiles.Places(Snapshot(PlusOplInfo) with { Card1 = true }, opl11).Offered[0].Line);
    }

    [Fact]
    public void NoPlaceIsOfferedWhileOplReadsAFileAnywhere()
    {
        foreach (var file in new[] { On(DiskFile), On(StickFile), On(Card1File), new SetupFile(Card1File, null, false, false, "-EIO") })
        {
            var places = OplFiles.Places(Snapshot(PlusOplInfo, file) with { Card1 = true, Card2 = true, Stick = true }, Known);
            Assert.Empty(places.Offered);
            Assert.Empty(places.NotOffered);
            Assert.False(places.Any);
        }

        // A place the guard never changes isn't offered, with the guard's reason.
        var never = Snapshot(PlusOplInfo, new SetupFile(Card2File, null, false, false, null) { Class = BayPathClass.Never, Reason = "Loadout Bay never writes there." })
            with { Card1 = true, Card2 = true };
        var guarded = OplFiles.Places(never, Known);
        Assert.Equal([OplPlace.HardDisk, OplPlace.Card1], guarded.Offered.Select(offer => offer.Place));
        Assert.Equal(["Memory card 2 isn't offered: Loadout Bay never writes there.", "The USB stick isn't offered: it isn't in the PS2."], guarded.NotOffered);
    }

    [Fact]
    public void ABlockedOwnPlaceIsNotOfferedAndAnotherPlaceUnblocksTheTab()
    {
        // The guard never changes OPL's partition's file: Loadout's own place is blocked, so it isn't offered (nor marked
        // recommended) and says why; the two memory cards are offered, and either one gives a tab that can be edited.
        var never = new SetupFile(DiskFile, null, false, false, null) { Class = BayPathClass.Never, Reason = "Loadout Bay never writes there." };
        var read = Snapshot(PlusOplInfo, never) with { Card1 = true, Card2 = true };
        var places = OplFiles.Places(read, Known);
        Assert.Equal([(OplPlace.Card1, false), (OplPlace.Card2, false)], places.Offered.Select(offer => (offer.Place, offer.Recommended)));
        Assert.DoesNotContain(places.Offered, offer => offer.Label.EndsWith(" · recommended", StringComparison.Ordinal));
        Assert.Equal(["The hard disk isn't offered: Loadout Bay never writes there.", "The USB stick isn't offered: it isn't in the PS2."], places.NotOffered);
        Assert.True(places.Any);
        Assert.Equal("Loadout Bay never writes there.", OplFiles.Choose(read, Known).Blocked);
        var card2 = OplFiles.Choose(read, Known, OplPlace.Card2);
        Assert.Equal((Card2File, true, (string?)null), (card2.NewPath, card2.Chosen, card2.Blocked));

        // A multi-install memory card 1, Loadout's own place without OPL's partition, likewise.
        var multi = Snapshot(SlimInfo + "marker=mc0:/SYS-CONF/FMCBUINST.dat\n") with { Card1 = true, Card2 = true, Stick = true };
        var multiPlaces = OplFiles.Places(multi, Known);
        Assert.Equal([OplPlace.Card2, OplPlace.Stick], multiPlaces.Offered.Select(offer => offer.Place));
        Assert.Equal("Memory card 1 isn't offered: FreeMcBoot is set up on it for several PS2 models, so Loadout doesn't change FreeMcBoot's files or OPL's settings there. The card's saves can be changed on the Memory cards tab.", multiPlaces.NotOffered[0]);
        Assert.Null(OplFiles.Choose(multi, Known, OplPlace.Stick).Blocked);
    }

    [Fact]
    public void AChosenPlaceIsWhereSaveMakesTheFile()
    {
        var read = Snapshot(PlusOplInfo) with { Card1 = true, Card2 = true, Stick = true };

        var card2 = OplFiles.Choose(read, Known, OplPlace.Card2);
        Assert.Null(card2.Path);
        Assert.Equal(Card2File, card2.NewPath);
        Assert.Equal(OplPlace.Card2, card2.Place);
        Assert.True(card2.Chosen);
        Assert.True(card2.NewFolder);
        Assert.Equal(OplLock.None, card2.Lock);
        Assert.Equal("None yet", card2.Row);
        Assert.Equal("Save makes mc1:/OPL/conf_opl.cfg, on memory card 2 (mc1:).", card2.Tip);
        Assert.Equal(
            ["OPL uses its own defaults, shown here. Save makes conf_opl.cfg on memory card 2, which OPL reads first while memory card 1 has no OPL folder."],
            card2.Notes);
        Assert.Null(card2.Blocked);
        Assert.Equal(("mc1:/OPL/conf_network.cfg", true), (card2.NetworkPath, card2.NetworkIsNew));

        var stick = OplFiles.Choose(read, Known, OplPlace.Stick);
        Assert.Equal((StickFile, OplPlace.Stick, OplLock.BdmAuto, true, false), (stick.NewPath, stick.Place, stick.Lock, stick.Chosen, stick.NewFolder));
        Assert.Equal(
            ["OPL uses its own defaults, shown here. Save makes conf_opl.cfg on the USB stick, which OPL reads when neither a memory card nor the hard disk holds its settings."],
            stick.Notes);

        var card1 = OplFiles.Choose(read, Known, OplPlace.Card1);
        Assert.Equal((Card1File, OplLock.None, true, true), (card1.NewPath, card1.Lock, card1.Chosen, card1.NewFolder));
        Assert.Equal(["OPL uses its own defaults, shown here. Save makes conf_opl.cfg on memory card 1, where OPL looks first."], card1.Notes);

        // Loadout's own place, or none, is the file Choose gives without one.
        foreach (var own in new OplPlace?[] { OplPlace.HardDisk, null })
        {
            var choice = OplFiles.Choose(read, Known, own);
            Assert.Equal(("hdd0:+OPL/conf_opl.cfg", OplLock.HddAuto, false), (choice.NewPath, choice.Lock, choice.Chosen));
            Assert.Equal(Choose(read).Notes, choice.Notes);
        }

        // A place not offered, or any while OPL reads a file, gives what Choose gives without one.
        var hidden = OplFiles.Choose(read with { Card1HasOplFolder = true }, Known, OplPlace.Card2);
        Assert.Equal(("hdd0:+OPL/conf_opl.cfg", false), (hidden.NewPath, hidden.Chosen));
        var withFile = OplFiles.Choose(Snapshot(PlusOplInfo, On(DiskFile)) with { Card2 = true }, Known, OplPlace.Card2);
        Assert.Equal((DiskFile, (string?)null, false), (withFile.Path, withFile.NewPath, withFile.Chosen));
    }

    [Fact]
    public void TheIconsAreOplsOwn()
    {
        Assert.Equal(964, OplFiles.IconSys.Length);
        Assert.Equal(21744, OplFiles.OplIcn.Length);
        Assert.Equal("2f36d915d8be9ff13cc4540084f705091380013ff5b0855f10942d7a7b133cfa", Convert.ToHexStringLower(SHA256.HashData(OplFiles.IconSys)));
        Assert.Equal("167f474094320e119a65ce4bf06af642cdfebbf9b6d26e8ff3baa8f9d6b61145", Convert.ToHexStringLower(SHA256.HashData(OplFiles.OplIcn)));

        // Each a copy of its own, so no caller changes another's.
        Assert.NotSame(OplFiles.IconSys, OplFiles.IconSys);

        // In whole 1 KB clusters: icon.sys 1 KB, opl.icn 22 KB, the settings file 1 KB, the folder's five entries of 512
        // bytes (".", "..", and the three files) 3 KB, and 1 KB for the folder's own entry in the card's root.
        Assert.Equal(28 * 1024, OplFiles.NewFolderBytes);
    }

    [Fact]
    public void OplsIconInAFolderThereCountsTheEntriesItAdds()
    {
        // Memory card 1's OPL folder holds conf_opl.cfg alone: ".", ".." and it take two clusters of the folder's 512-byte
        // entries, two to a cluster. OPL's icon adds two entries, a cluster more: icon.sys 1 KB, opl.icn 22 KB and 1 KB.
        IReadOnlyList<BayPathEntry> Entries(params string[] names) => [.. names.Select(name => new BayPathEntry(name, false, 100, null))];
        SetupSnapshot Listed(params string[] names) => Snapshot(On(Card1File)) with
        {
            Listings = new Dictionary<string, IReadOnlyList<BayPathEntry>?>(StringComparer.OrdinalIgnoreCase) { ["mc0:/OPL"] = Entries(names) },
        };
        Assert.Equal(24 * 1024, OplFiles.IconRoom(Listed("conf_opl.cfg"), Card1File, []));

        // opl.icn written already (by the save that stopped): icon.sys, and a cluster more for its entry.
        Assert.Equal(2 * 1024, OplFiles.IconRoom(Listed("conf_opl.cfg"), Card1File, ["mc0:/OPL/opl.icn"]));
        Assert.Equal(2 * 1024, OplFiles.IconRoom(Listed("conf_opl.cfg", "opl.icn"), Card1File, []));

        // With conf_network.cfg there too, icon.sys's entry fits the folder's last cluster: icon.sys alone.
        Assert.Equal(1024, OplFiles.IconRoom(Listed("conf_opl.cfg", "opl.icn", "conf_network.cfg"), Card1File, []));

        // A new settings file in a folder that holds OPL's icon only: its entry, a cluster more. Everything there: none.
        Assert.Equal(1024, OplFiles.IconRoom(Listed("icon.sys", "opl.icn"), Card1File, []));
        Assert.Equal(0, OplFiles.IconRoom(Listed("conf_opl.cfg", "icon.sys", "opl.icn"), Card1File, []));

        // A folder the save made before it stopped: what a new one takes (NewFolderBytes, 28 KB) but the file's own 1 KB,
        // the folder's entry in the card's root and its first cluster, which "." and ".." take: 25 KB. One not there yet
        // takes NewFolderBytes less the file, as before.
        var none = Snapshot(SlimInfo) with { Card1 = true };
        Assert.Equal(25 * 1024, OplFiles.IconRoom(none, Card1File, ["mc0:/OPL"]));
        Assert.Equal(OplFiles.NewFolderBytes - 1024, OplFiles.IconRoom(none, Card1File, []));
        Assert.Equal(28 * 1024, OplFiles.NewFolderBytes);
    }

    [Fact]
    public async Task TheOwnersFreeHdBootEditsTheHardDisksFile()
    {
        using var bay = OwnersFreeHdBoot().WithStick().WithFile(StickFile, Latin1(Settings)).WithFile(DiskFile, Latin1(Settings));
        var snapshot = await SetupScenes.ReadAsync(bay, new LoaderFileStore(Path.Combine(_root, "loadout.sqlite")));

        var choice = OplFiles.Choose(snapshot, OplBuilds.Of(snapshot));

        Assert.Equal(OplPlace.HardDisk, OplFiles.StartDevice(snapshot));
        Assert.Equal(DiskFile, choice.Path);
        Assert.Equal(OplLock.HddAuto, choice.Lock);
        Assert.Null(choice.Blocked);
        Assert.Equal(DiskNetwork, choice.NetworkPath);
        Assert.True(choice.NetworkIsNew);
        Assert.StartsWith("hdd0:+OPL/conf_opl.cfg, on the hard disk, in OPL's partition (hdd0:+OPL). OPL reads it, as no memory card holds its settings and Free HDBoot starts OPL from the hard disk.", choice.Tip, StringComparison.Ordinal);
    }
}
