using Loadout.Apps;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

public sealed class OplTextsTests
{
    private const string DiskSettings = "hdd0:+OPL/conf_opl.cfg";

    private const string DiskNetwork = "hdd0:+OPL/conf_network.cfg";

    private const string Card1Settings = "mc0:/OPL/conf_opl.cfg";

    private const string Card1Network = "mc0:/OPL/conf_network.cfg";

    private const string StickSettings = "mass0:/conf_opl.cfg";

    private const string BayItem = "hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf";

    private const string OplItem = "hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF";

    private const string SlimInfo = "romver=0160EC20020319\nhdd_boot=0\nopl_partition=\nopl_free=0\napa_jail=0\n";

    private const string StickOplInfo =
        SlimInfo + "launcher=ps2bbl|mc0:/SYS-CONF/PS2BBL.INI\nlaunch=mass0:/OPL/OPNPS2LD.ELF\nlaunch_by=mc0:/SYS-CONF/PS2BBL.INI|mass0:/OPL/OPNPS2LD.ELF\n";

    private const string Kept = " Only the settings below change; the rest stay as they are. The old file is kept on the PS2 and on this PC. OPL uses the new settings the next time it starts.";

    private const string Card1Sentence = " Loadout Bay writes memory card 1. Leave the card in the PS2, and the PS2 on, until Loadout says it's done.";

    private const string FreeCard = "Free some room — delete a save you don't need in the PS2's memory card browser — then choose Save again.";

    private const string FreeCardRestore = "Free some room — delete a save you don't need in the PS2's memory card browser — then choose Restore previous settings… again.";

    private const string HddOff = "Hard disk games (HDD (APA) Start Mode): Auto → Off · OPL won't list the games and apps on the hard disk";

    private static PsApp Beta() => KnownOpl(KnownApps.Opl12Beta, "2026-10-13");

    // O15's detail for a save of form that found no room at path before it wrote anything: the room the save needs there.
    private static string NoRoomDetail(OplForm form, string path = Card1Settings) =>
        OplTexts.NotSaved(new SaveResult(SaveOutcome.NoRoom, string.Empty, null) { Path = path }, form).Detail;

    // OPL's settings in these files, with the 1.2 beta and no Loadout Bay in OPL's APPS, so no Off is refused.
    private static SetupSnapshot Plain(params SetupFile[] files) => Snapshot(files) with { Apps = [Beta()] };

    // A form of the PS2 with these values changed.
    private static OplForm Changed(SetupSnapshot snapshot, Func<OplValues, OplValues> change)
    {
        var form = OplForm.From(snapshot);
        return form.With(change(form.Now));
    }

    private static OplForm NetChanged(SetupSnapshot snapshot, Func<OplNetValues, OplNetValues> change)
    {
        var form = OplForm.From(snapshot);
        return form.WithNet(change(form.NowNet));
    }

    [Fact]
    public void AnOrdinarySaveIsAQuestionWithSaveTheDefault()
    {
        var snapshot = Plain(FileOf(DiskSettings, "app_mode=1\r\ndefault_device=6\r\n"));
        var form = Changed(snapshot, now => now with { Apps = OplStartMode.Auto, DefaultMenu = OplMenu.Apps });

        var question = OplTexts.Save(form, snapshot, null);

        Assert.Equal("Save OPL's settings?", question.Title);
        Assert.Equal(
            "OPL reads them from conf_opl.cfg on the hard disk, in OPL's partition. Only the settings below change; the rest stay as they are. The old file is kept on the PS2 and on this PC. OPL uses the new settings the next time it starts.",
            question.Body);
        Assert.Equal(["Apps (Applications Start Mode): Manual → Auto", "Default Menu: HDD Games → Apps"], question.Items);
        Assert.Equal("_Save", question.Confirm);
        Assert.Equal("Cancel", question.Cancel);
        Assert.False(question.Warn);
        Assert.False(question.CancelIsDefault);
    }

    [Fact]
    public void TurningHddBdmOrApplicationsOffIsAWarnWithCancelTheDefault()
    {
        var snapshot = Plain(FileOf(Card1Settings, "usb_mode=2\r\nhdd_mode=2\r\napp_mode=1\r\n"));

        var all = OplTexts.Save(Changed(snapshot, now => now with { Bdm = OplStartMode.Off, Hdd = OplStartMode.Off, Apps = OplStartMode.Off }), snapshot, null);
        Assert.Equal(
            ["USB games (BDM Start Mode): Auto → Off · OPL won't list the games on USB drives", HddOff, "Apps (Applications Start Mode): Manual → Off · OPL won't show its Apps tab"],
            all.Items);
        Assert.True(all.Warn);
        Assert.True(all.CancelIsDefault);

        foreach (var change in new Func<OplValues, OplValues>[]
        {
            now => now with { Bdm = OplStartMode.Off },
            now => now with { Hdd = OplStartMode.Off },
            now => now with { Apps = OplStartMode.Off },
        })
        {
            var one = OplTexts.Save(Changed(snapshot, change), snapshot, null);
            Assert.True(one.Warn);
            Assert.True(one.CancelIsDefault);
        }

        // Off to Manual is an ordinary change.
        var offSnapshot = Plain(FileOf(Card1Settings, "hdd_mode=0\r\n"));
        var on = OplTexts.Save(Changed(offSnapshot, now => now with { Hdd = OplStartMode.Manual }), offSnapshot, null);
        Assert.Equal(["Hard disk games (HDD (APA) Start Mode): Off → Manual"], on.Items);
        Assert.False(on.Warn);
    }

    [Fact]
    public void EthOffStaysAPlainQuestion()
    {
        var snapshot = Plain(FileOf(Card1Settings, "eth_mode=2\r\napp_mode=1\r\n"));
        var question = OplTexts.Save(Changed(snapshot, now => now with { Eth = OplStartMode.Off }), snapshot, null);

        Assert.Equal(["Network games (ETH Start Mode): Auto → Off"], question.Items);
        Assert.False(question.Warn);
        Assert.False(question.CancelIsDefault);
    }

    [Fact]
    public void TheGameCountGoesInOnlyWhenKnown()
    {
        var snapshot = Plain(FileOf(Card1Settings, "hdd_mode=2\r\napp_mode=1\r\n"));
        var form = Changed(snapshot, now => now with { Hdd = OplStartMode.Off });

        Assert.Equal(
            ["Hard disk games (HDD (APA) Start Mode): Auto → Off · OPL won't list the 57 games and the apps on the hard disk"],
            OplTexts.Save(form, snapshot, 57).Items);
        Assert.Equal(
            ["Hard disk games (HDD (APA) Start Mode): Auto → Off · OPL won't list the 1 game and the apps on the hard disk"],
            OplTexts.Save(form, snapshot, 1).Items);
        Assert.Equal([HddOff], OplTexts.Save(form, snapshot, null).Items);
    }

    [Fact]
    public void ACardSaveEndsWithTheCardSentence()
    {
        var snapshot = Plain(FileOf(Card1Settings, "app_mode=1\r\n"));
        var question = OplTexts.Save(Changed(snapshot, now => now with { Apps = OplStartMode.Auto }), snapshot, null);

        Assert.Equal("OPL reads them from conf_opl.cfg on memory card 1." + Kept + Card1Sentence, question.Body);

        // On the USB stick, no sentence after it.
        var stick = Plain(FileOf(StickSettings, "app_mode=1\r\n"));
        Assert.Equal(
            "OPL reads them from conf_opl.cfg on the USB stick." + Kept,
            OplTexts.Save(Changed(stick, now => now with { Apps = OplStartMode.Auto }), stick, null).Body);
    }

    [Fact]
    public void AChosenPlaceIsSaidByTheSaveQuestionAsOneChange()
    {
        // No file anywhere, every place offered: memory card 2 chosen, nothing else changed.
        var read = Plain() with { Card1 = true, Card2 = true, Stick = true };
        var card2 = OplForm.From(read).WithNewPlace(OplPlace.Card2);
        var question = OplTexts.Save(card2, read, null);
        Assert.Equal("Save OPL's settings?", question.Title);
        Assert.Equal(
            "OPL has no settings file yet. Loadout makes conf_opl.cfg in an OPL folder on memory card 2, with OPL's icon, which OPL reads first while memory card 1 has no OPL folder. Every setting not shown here keeps OPL's own default. Loadout Bay writes memory card 2. Leave the card in the PS2, and the PS2 on, until Loadout says it's done.",
            question.Body);
        Assert.Equal(["Settings file: on memory card 2", "Hard disk games (HDD (APA) Start Mode): Off → Auto"], question.Items);
        Assert.False(question.Warn);

        // Memory card 2's OPL folder there already; with an edit, the place's line comes first.
        var folder = read with { Card2HasOplFolder = true };
        var edited = OplForm.From(folder).WithNewPlace(OplPlace.Card2);
        edited = edited.With(edited.Now with { Apps = OplStartMode.Auto });
        var withEdit = OplTexts.Save(edited, folder, null);
        Assert.StartsWith(
            "OPL has no settings file yet. Loadout makes conf_opl.cfg in the OPL folder on memory card 2, which OPL reads first while memory card 1 has no OPL folder.",
            withEdit.Body,
            StringComparison.Ordinal);
        Assert.Equal(["Settings file: on memory card 2", "Hard disk games (HDD (APA) Start Mode): Off → Auto", "Apps (Applications Start Mode): Off → Auto"], withEdit.Items);

        // The stick and memory card 1 in O2's words for them.
        var stick = OplTexts.Save(OplForm.From(read).WithNewPlace(OplPlace.Stick), read, null);
        Assert.Equal(
            "OPL has no settings file yet. Loadout makes conf_opl.cfg on the USB stick, which OPL reads when neither a memory card nor the hard disk holds its settings. Every setting not shown here keeps OPL's own default. The settings are there while this USB stick is in the PS2.",
            stick.Body);
        Assert.Equal(["Settings file: on the USB stick", "Hard disk games (HDD (APA) Start Mode): Off → Auto"], stick.Items);
        var card1 = OplTexts.Save(OplForm.From(read).WithNewPlace(OplPlace.Card1), read, null);
        Assert.Equal(
            "OPL has no settings file yet. Loadout makes conf_opl.cfg in an OPL folder on memory card 1, with OPL's icon, where OPL looks first. Every setting not shown here keeps OPL's own default." + Card1Sentence,
            card1.Body);
        Assert.Equal(["Settings file: on memory card 1", "Hard disk games (HDD (APA) Start Mode): Off → Auto"], card1.Items);

        // Saving names the place's file, as for any save.
        Assert.Equal(
            ("Saving OPL's settings", "To conf_opl.cfg on memory card 2. Leave the card in the PS2, and the PS2 on, until Loadout says it's done."),
            OplTexts.Saving(card2));
    }

    [Fact]
    public void ANewFilesBodyIsByPlace()
    {
        var disk = Plain();
        var diskForm = Changed(disk, now => now with { Apps = OplStartMode.Auto });
        var diskQuestion = OplTexts.Save(diskForm, disk, null);
        Assert.Equal(
            "OPL has no settings file yet. Loadout makes conf_opl.cfg on the hard disk, in OPL's partition, which OPL reads when no memory card holds its settings. Every setting not shown here keeps OPL's own default. OPL uses the new settings the next time it starts.",
            diskQuestion.Body);
        Assert.Equal(["Apps (Applications Start Mode): Off → Auto"], diskQuestion.Items);

        var stick = Snapshot(StickOplInfo) with { Stick = true, Card1 = true };
        Assert.Equal(
            "OPL has no settings file yet. Loadout makes conf_opl.cfg on the USB stick, which OPL reads when no memory card holds its settings. Every setting not shown here keeps OPL's own default. The settings are there while this USB stick is in the PS2.",
            OplTexts.Save(Changed(stick, now => now with { Apps = OplStartMode.Auto }), stick, null).Body);

        var card = Snapshot(SlimInfo) with { Card1 = true, Apps = [Beta()] };
        Assert.Equal(
            "OPL has no settings file yet. Loadout makes conf_opl.cfg in an OPL folder on memory card 1, with OPL's icon, where OPL looks first. Every setting not shown here keeps OPL's own default." + Card1Sentence,
            OplTexts.Save(Changed(card, now => now with { Apps = OplStartMode.Auto }), card, null).Body);

        // A card whose OPL folder is there already.
        var folder = card with { Card1HasOplFolder = true };
        Assert.Equal(
            "OPL has no settings file yet. Loadout makes conf_opl.cfg in the OPL folder on memory card 1, where OPL looks first. Every setting not shown here keeps OPL's own default." + Card1Sentence,
            OplTexts.Save(Changed(folder, now => now with { Apps = OplStartMode.Auto }), folder, null).Body);
    }

    [Fact]
    public void TheNetworkFileSentences()
    {
        // None that OPL reads: made beside conf_opl.cfg. With no old file replaced, none is said to be kept.
        var beside = Plain(FileOf(Card1Settings, "eth_mode=1\r\n"));
        var made = OplTexts.Save(NetChanged(beside, net => net with { Dhcp = false }), beside, null);
        Assert.Equal(
            "OPL reads them from conf_opl.cfg on memory card 1. conf_network.cfg is made beside it for the network settings. Only the settings below change; the rest stay as they are. OPL uses the new settings the next time it starts." + Card1Sentence,
            made.Body);
        Assert.Equal(["IP Address Type: DHCP → Static"], made.Items);

        // With conf_opl.cfg changed too, its old file is kept; with both files there and changed, both are.
        var withSettings = NetChanged(beside, net => net with { Dhcp = false });
        withSettings = withSettings.With(withSettings.Now with { RememberLast = true });
        Assert.Equal(
            "OPL reads them from conf_opl.cfg on memory card 1. conf_network.cfg is made beside it for the network settings." + Kept + Card1Sentence,
            OplTexts.Save(withSettings, beside, null).Body);
        var two = Plain(FileOf(Card1Settings, "eth_mode=1\r\n"), FileOf(Card1Network, "smb_port=445\r\n"));
        var twoForm = NetChanged(two, net => net with { Port = 139 });
        twoForm = twoForm.With(twoForm.Now with { RememberLast = true });
        Assert.Equal(
            "OPL reads them from conf_opl.cfg, and its network settings from conf_network.cfg, on memory card 1. Only the settings below change; the rest stay as they are. The old files are kept on the PS2 and on this PC. OPL uses the new settings the next time it starts." + Card1Sentence,
            OplTexts.Save(twoForm, two, null).Body);
        // Only conf_network.cfg changes: it is named as where the network settings are, not as OPL's settings file.
        var netOnly = NetChanged(two, net => net with { Port = 139 });
        Assert.StartsWith(
            "OPL reads its network settings from conf_network.cfg on memory card 1. Only the settings below change;",
            OplTexts.Save(netOnly, two, null).Body,
            StringComparison.Ordinal);

        // OPL reads the hard disk's: the network settings change there, and nothing is written to the card.
        var elsewhere = Plain(FileOf(Card1Settings, "eth_mode=1\r\n"), FileOf(DiskSettings, "eth_mode=1\r\n"), FileOf(DiskNetwork, "ps2_ip_use_dhcp=0\r\nps2_ip_addr=10.0.0.7\r\n"));
        var there = OplTexts.Save(NetChanged(elsewhere, net => net with { Ip = "10.0.0.8" }), elsewhere, null);
        Assert.Equal(
            "OPL reads them from conf_opl.cfg on memory card 1. The network settings change in conf_network.cfg on the hard disk, where OPL reads them." + Kept,
            there.Body);
        Assert.Equal(["IP Address: 10.0.0.7 → 10.0.0.8"], there.Items);

        // A new settings file and its network file.
        var fresh = Plain();
        var both = Changed(fresh, now => now with { Eth = OplStartMode.Manual });
        both = both.WithNet(both.NowNet with { Port = 139 });
        Assert.Equal(
            "OPL has no settings file yet. Loadout makes conf_opl.cfg on the hard disk, in OPL's partition, which OPL reads when no memory card holds its settings. conf_network.cfg is made beside it for the network settings. Every setting not shown here keeps OPL's own default. OPL uses the new settings the next time it starts.",
            OplTexts.Save(both, fresh, null).Body);
    }

    [Fact]
    public void O12SaysWhichOldFilesAreKept()
    {
        // As the save found them when it wrote (SaveResult.Replaced), not as the form had them: both replaced, both kept.
        var saved = new SaveResult(SaveOutcome.Saved, string.Empty, null) { Written = [Card1Settings, Card1Network] };
        Assert.Equal(
            ("OPL's settings are saved", "OPL uses them the next time it starts. The old files are kept on the PS2 and on this PC."),
            OplTexts.Saved(saved with { Replaced = [Card1Settings, Card1Network] }));

        // One replaced, one made: the one old file.
        Assert.Equal("OPL uses them the next time it starts. The old file is kept on the PS2 and on this PC.", OplTexts.Saved(saved with { Replaced = [Card1Settings] }).Detail);

        // Only new files made: no old file to keep, also when the form had read one there (gone since, as when the card
        // came back without it and Save ran before a read).
        Assert.Equal("OPL uses them the next time it starts.", OplTexts.Saved(saved).Detail);
    }

    [Fact]
    public void NetworkItemsNameEachSetting()
    {
        var snapshot = Plain(FileOf(Card1Settings, "eth_mode=1\r\n"), FileOf(Card1Network, "ps2_ip_use_dhcp=1\r\nsmb_share_use_nbns=1\r\n"));
        var form = NetChanged(snapshot, net => net with
        {
            Dhcp = false,
            Ip = "192.168.0.20",
            Mask = "255.255.0.0",
            Gateway = "192.168.0.254",
            Dns = "1.1.1.1",
            NetBios = false,
            SmbIp = "192.168.0.5",
            SmbName = "MYPC",
            Port = 139,
            Share = "PS2SMB",
            User = "GUEST",
        });

        // The name typed while the type was NetBIOS is hidden with IP, so it isn't listed.
        Assert.Equal(
            [
                "IP Address Type: DHCP → Static",
                "IP Address: 192.168.0.10 → 192.168.0.20",
                "Mask: 255.255.255.0 → 255.255.0.0",
                "Gateway: 192.168.0.1 → 192.168.0.254",
                "DNS Server: 192.168.0.1 → 1.1.1.1",
                "SMB Address Type: NetBIOS → IP",
                "SMB Address: 192.168.0.2 → 192.168.0.5",
                "Port: 445 → 139",
                "Share: empty → PS2SMB",
                "User: empty → GUEST",
            ],
            OplTexts.Save(form, snapshot, null).Items);

        // By name, only the name; with DHCP, no static address.
        var named = NetChanged(snapshot, net => net with { SmbName = "MYPC", SmbIp = "192.168.0.5", Ip = "192.168.0.20" });
        Assert.Equal(["SMB Address: empty → MYPC"], OplTexts.Save(named, snapshot, null).Items);

        // The other settings' words.
        var settings = Plain(FileOf(Card1Settings, "usb_mode=1\r\n"));
        var switches = Changed(settings, now => now with { ILink = true, Mx4sio = true, BdmHdd = true, RememberLast = true });
        Assert.Equal(
            ["iLink: Off → On", "MX4SIO: Off → On", "HDD (GPT/MBR): Off → On", "Remember Last Played Game: Off → On"],
            OplTexts.Save(switches, settings, null).Items);
        var remembered = Plain(FileOf(Card1Settings, "remember_last=1\r\n"));
        Assert.Equal(
            ["Remember Last Played Game: On → Off"],
            OplTexts.Save(Changed(remembered, now => now with { RememberLast = false }), remembered, null).Items);
    }

    [Fact]
    public void ThePasswordIsNeverShown()
    {
        var snapshot = Plain(FileOf(Card1Settings, "eth_mode=1\r\nparental_lock_password=4321\r\n"), FileOf(Card1Network, "smb_pass=a\r\n"));
        var form = OplForm.From(snapshot);
        Assert.Equal("a", form.ReadNet.Password);
        var changed = form.WithNet(form.NowNet with { Password = "secret1" }).With(form.Now with { RememberLast = true });

        var question = OplTexts.Save(changed, snapshot, null);
        Assert.Equal(["In conf_opl.cfg:", "Remember Last Played Game: Off → On", "In conf_network.cfg:", "Password: changed"], question.Items);
        var saving = OplTexts.Saving(changed);
        var saved = new SaveResult(SaveOutcome.Saved, string.Empty, null) { Written = [Card1Settings, Card1Network], Replaced = [Card1Settings, Card1Network] };
        string[] shown = [question.Title, question.Body, .. question.Items, saving.Headline, saving.Detail, OplTexts.Saved(saved).Detail, OplTexts.ChangedOnPs2.Detail];
        foreach (var text in shown)
        {
            Assert.DoesNotContain("secret1", text, StringComparison.Ordinal);
            Assert.DoesNotContain("4321", text, StringComparison.Ordinal);
            Assert.DoesNotContain("smb_pass", text, StringComparison.Ordinal);
            Assert.DoesNotContain(": a", text, StringComparison.Ordinal);
            Assert.DoesNotContain("→ a", text, StringComparison.Ordinal);
        }

        // The file holds it, as OPL reads it, and the other password's line stays as it is.
        Assert.Equal("smb_pass=secret1\r\n", System.Text.Encoding.Latin1.GetString(changed.Files()[Card1Network]!));
        Assert.Equal("eth_mode=1\r\nparental_lock_password=4321\r\nremember_last=1\r\n", System.Text.Encoding.Latin1.GetString(changed.Files()[Card1Settings]!));

        // Emptied, it reads the same.
        Assert.Equal(["Password: changed"], OplTexts.Save(form.WithNet(form.NowNet with { Password = string.Empty }), snapshot, null).Items);
    }

    [Fact]
    public void TheOnlyWayOnACardAddsItsSentence()
    {
        const string settings = "hdd_mode=2\r\napp_mode=1\r\n";
        const string only = " OPL's Apps tab is the only way to start Loadout Bay on this PS2, and it depends on this file: add Loadout Bay to a start-up menu first, and it starts whatever happens to this card.";
        var card = Snapshot(
            LaunchersInfo("1", "fmcb|" + FreeHdBootCnf),
            FileOf(FreeHdBootCnf, MenuText("Open PS2 Loader|" + OplItem)),
            FileOf(Card1Settings, settings)) with { Apps = [BayInApps(), Beta()] };

        Assert.Equal(
            "OPL reads them from conf_opl.cfg on memory card 1." + Kept + Card1Sentence + only,
            OplTexts.Save(Changed(card, now => now with { RememberLast = true }), card, null).Body);

        // Not with Loadout Bay's own item in the menu too, nor for a file on the hard disk.
        var item = Snapshot(
            LaunchersInfo("1", "fmcb|" + FreeHdBootCnf),
            FileOf(FreeHdBootCnf, MenuText("Open PS2 Loader|" + OplItem, "Loadout Bay|" + BayItem)),
            FileOf(Card1Settings, settings)) with { Apps = [BayInApps(), Beta()] };
        Assert.DoesNotContain("only way", OplTexts.Save(Changed(item, now => now with { RememberLast = true }), item, null).Body, StringComparison.Ordinal);
        var disk = Snapshot(
            LaunchersInfo("1", "fmcb|" + FreeHdBootCnf),
            FileOf(FreeHdBootCnf, MenuText("Open PS2 Loader|" + OplItem)),
            FileOf(DiskSettings, settings)) with { Apps = [BayInApps(), Beta()] };
        Assert.DoesNotContain("only way", OplTexts.Save(Changed(disk, now => now with { RememberLast = true }), disk, null).Body, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryStatusReadsAsTheSpecHasIt()
    {
        // O11, by where the files go.
        var card = Changed(Plain(FileOf(Card1Settings, "eth_mode=1\r\n")), now => now with { Apps = OplStartMode.Auto });
        Assert.Equal(
            ("Saving OPL's settings", "To conf_opl.cfg on memory card 1. Leave the card in the PS2, and the PS2 on, until Loadout says it's done."),
            OplTexts.Saving(card));
        Assert.Equal(
            ("Saving OPL's settings", "To conf_opl.cfg on the hard disk, in OPL's partition."),
            OplTexts.Saving(Changed(Plain(FileOf(DiskSettings, "app_mode=1\r\n")), now => now with { Apps = OplStartMode.Auto })));
        Assert.Equal(
            ("Saving OPL's settings", "To conf_opl.cfg on the USB stick. Leave the USB stick in the PS2, and the PS2 on, until Loadout says it's done."),
            OplTexts.Saving(Changed(Plain(FileOf(StickSettings, "app_mode=1\r\n")), now => now with { Apps = OplStartMode.Auto })));
        Assert.Equal(
            ("Saving OPL's settings", "To conf_opl.cfg and conf_network.cfg on memory card 1. Leave the card in the PS2, and the PS2 on, until Loadout says it's done."),
            OplTexts.Saving(card.WithNet(card.NowNet with { Port = 139 })));
        Assert.Equal(
            ("Saving OPL's settings", "To conf_network.cfg on memory card 1. Leave the card in the PS2, and the PS2 on, until Loadout says it's done."),
            OplTexts.Saving(NetChanged(Plain(FileOf(Card1Settings, "eth_mode=1\r\n")), net => net with { Port = 139 })));
        var elsewhere = Changed(
            Plain(FileOf(Card1Settings, "eth_mode=1\r\n"), FileOf(DiskSettings, "eth_mode=1\r\n"), FileOf(DiskNetwork, "smb_port=445\r\n")),
            now => now with { Apps = OplStartMode.Auto });
        Assert.Equal(
            ("Saving OPL's settings", "To conf_opl.cfg on memory card 1 and conf_network.cfg on the hard disk, in OPL's partition. Leave the card in the PS2, and the PS2 on, until Loadout says it's done."),
            OplTexts.Saving(elsewhere.WithNet(elsewhere.NowNet with { Port = 139 })));

        Assert.Equal(
            ("OPL's settings are saved", "OPL uses them the next time it starts. The old file is kept on the PS2 and on this PC."),
            OplTexts.Saved(new SaveResult(SaveOutcome.Saved, string.Empty, null) { Written = [DiskSettings], Replaced = [DiskSettings] }));
        Assert.Equal(("Memory card 1 isn't in the PS2", "Nothing changed. Put it back and choose Save again."), OplTexts.CardOut(OplPlace.Card1));
        Assert.Equal(("Memory card 2 isn't in the PS2", "Nothing changed. Put it back and choose Save again."), OplTexts.CardOut(OplPlace.Card2));
        Assert.Equal(("The USB stick isn't in the PS2", "Nothing changed. Put it back and choose Save again."), OplTexts.CardOut(OplPlace.Stick));
        Assert.Equal(
            ("OPL's settings changed on the PS2", "Loadout read them again and kept your changes. Check them and choose Save again."),
            OplTexts.ChangedOnPs2);

        // O15: the room a save needs, in whole KB.
        Assert.Equal(("There isn't room on memory card 1", "OPL's settings need 2 KB on memory card 1. " + FreeCard + " Nothing changed."), OplTexts.NoRoom(OplPlace.Card1, 2048));
        Assert.Equal(("There isn't room on the USB stick", "OPL's settings need 1 KB on the USB stick. Free some room there, then choose Save again. Nothing changed."), OplTexts.NoRoom(OplPlace.Stick, 10));
        Assert.Equal("OPL's settings need 1 KB on memory card 1. " + FreeCard + " Nothing changed.", NoRoomDetail(card));
        var folder = Changed(Snapshot(SlimInfo) with { Card1 = true, Apps = [Beta()] }, now => now with { Eth = OplStartMode.Manual });
        Assert.True(folder.Choice.NewFolder);
        Assert.Equal(28 * 1024, OplFiles.NewFolderBytes);
        Assert.Equal("OPL's settings need 28 KB on memory card 1. " + FreeCard + " Nothing changed.", NoRoomDetail(folder));
        var withNetwork = folder.WithNet(folder.NowNet with { Port = 139 });
        Assert.Equal("OPL's settings need 29 KB on memory card 1. " + FreeCard + " Nothing changed.", NoRoomDetail(withNetwork));

        // O16 never doubles the period.
        Assert.Equal(
            ("Loadout Bay keeps this file as it is", "OPL keeps its settings in this file. Nothing changed."),
            OplTexts.Refused("OPL keeps its settings in this file."));
        Assert.Equal("Loadout Bay never changes it. Nothing changed.", OplTexts.Refused("Loadout Bay never changes it").Detail);

        Assert.Equal(
            ("OPL's settings may not be saved whole", "The connection was lost while Loadout Bay was saving them. Connect again checks them and offers to restore the previous ones if needed."),
            OplTexts.ConnectionLost);
        // O18 says the replaced files are kept only when the restore replaced one; one that only made files says nothing more.
        var restored = new SaveResult(SaveOutcome.Saved, string.Empty, null) { Written = [Card1Settings, Card1Network] };
        Assert.Equal(
            ("OPL's previous settings are restored", "OPL uses them the next time it starts. The one they replaced is kept, on the PS2 and on this PC."),
            OplTexts.Restored(restored with { Replaced = [Card1Settings] }));
        Assert.Equal(
            ("OPL's previous settings are restored", "OPL uses them the next time it starts. The ones they replaced are kept, on the PS2 and on this PC."),
            OplTexts.Restored(restored with { Replaced = [Card1Settings, Card1Network] }));
        Assert.Equal(("OPL's previous settings are restored", "OPL uses them the next time it starts."), OplTexts.Restored(restored));

        // One file restored speaks of it, one replaced of the one (F34).
        var one = restored with { Written = [Card1Network] };
        Assert.Equal("OPL uses it the next time it starts. The one it replaced is kept, on the PS2 and on this PC.", OplTexts.Restored(one with { Replaced = [Card1Network] }).Detail);
        Assert.Equal("OPL uses it the next time it starts.", OplTexts.Restored(one).Detail);
    }

    [Fact]
    public void ASaveThatStoppedSaysWhyByItsOutcome()
    {
        var card = Changed(Plain(FileOf(Card1Settings, "eth_mode=1\r\n")), now => now with { Apps = OplStartMode.Auto });
        SaveResult Stopped(SaveOutcome outcome, string detail = "", string path = Card1Settings) => new(outcome, detail, null) { Path = path };

        Assert.Equal(OplTexts.CardOut(OplPlace.Card1), OplTexts.NotSaved(Stopped(SaveOutcome.PlaceGone), card));
        Assert.Equal(
            ("Loadout Bay can't reach the PS2's hard disk", "Nothing changed. Connect again, then choose Save again."),
            OplTexts.NotSaved(Stopped(SaveOutcome.PlaceGone, path: DiskSettings), Changed(Plain(FileOf(DiskSettings, "app_mode=1\r\n")), now => now with { Apps = OplStartMode.Auto })));
        Assert.Equal(OplTexts.ChangedOnPs2, OplTexts.NotSaved(Stopped(SaveOutcome.ChangedOnPs2), card));
        Assert.Equal(OplTexts.ConnectionLost, OplTexts.NotSaved(Stopped(SaveOutcome.ConnectionLost), card));
        Assert.Equal(OplTexts.Refused("OPL keeps its settings in this file."), OplTexts.NotSaved(Stopped(SaveOutcome.Refused, "OPL keeps its settings in this file."), card));
        Assert.Equal(SetupTexts.CopyFailed("The disk is full."), OplTexts.NotSaved(Stopped(SaveOutcome.CopyFailed, "The disk is full."), card));
        Assert.Equal(("OPL's settings weren't saved", "Loadout Bay stopped answering."), OplTexts.NotSaved(Stopped(SaveOutcome.Failed, " Loadout Bay stopped answering. "), card));

        // Cancel while it waited for Loadout Bay: nothing was sent, and the changes stay; a restore's, as its own.
        Assert.Equal(
            ("OPL's settings weren't saved", "Cancelled while waiting for Loadout Bay. Nothing changed, and your changes are kept."),
            OplTexts.NotSaved(SetupSaver.WaitStopped, card));
        Assert.Equal(
            ("OPL's settings weren't restored", "Cancelled while waiting for Loadout Bay. Nothing changed."),
            OplTexts.NotRestored(SetupSaver.WaitStopped, new Dictionary<string, byte[]?>()));

        // The save's own refusal on the PS2 as it is now is not the guard's: it says so as itself.
        Assert.Equal(
            ("OPL's settings weren't saved", "Loadout Bay could no longer be started after this. Nothing changed."),
            OplTexts.NotSaved(Stopped(SaveOutcome.Refused, SetupSaver.NoWayLeft), card));

        // O15's number is the room the save needs there: 28 KB with a new OPL folder and its icon.
        var folder = Changed(Snapshot(SlimInfo) with { Card1 = true, Apps = [Beta()] }, now => now with { Eth = OplStartMode.Manual });
        Assert.Equal(
            ("There isn't room on memory card 1", "OPL's settings need 28 KB on memory card 1. " + FreeCard + " Nothing changed."),
            OplTexts.NotSaved(Stopped(SaveOutcome.NoRoom), folder));

        Assert.Throws<ArgumentException>(() => OplTexts.NotSaved(new SaveResult(SaveOutcome.Saved, string.Empty, null), card));
    }

    [Fact]
    public void ASaveThatStoppedAfterAFileSaysWhichIsSaved()
    {
        // conf_opl.cfg is written on memory card 1, then the hard disk's conf_network.cfg can't be reached.
        var elsewhere = Changed(
            Plain(FileOf(Card1Settings, "eth_mode=1\r\n"), FileOf(DiskSettings, "eth_mode=1\r\n"), FileOf(DiskNetwork, "smb_port=445\r\n")),
            now => now with { Apps = OplStartMode.Auto });
        elsewhere = elsewhere.WithNet(elsewhere.NowNet with { Port = 139 });
        var gone = new SaveResult(SaveOutcome.PlaceGone, string.Empty, null) { Path = DiskNetwork, Written = [Card1Settings] };
        Assert.Equal(
            ("Loadout Bay can't reach the PS2's hard disk", "Only conf_opl.cfg on memory card 1 is saved. Connect again, then choose Save again."),
            OplTexts.NotSaved(gone, elsewhere));

        // Both on memory card 1, the second without room: the room it needs leaves out the file saved.
        var two = Changed(Plain(FileOf(Card1Settings, "eth_mode=1\r\n"), FileOf(Card1Network, "smb_port=445\r\n")), now => now with { Apps = OplStartMode.Auto });
        two = two.WithNet(two.NowNet with { Port = 139 });
        Assert.Equal("OPL's settings need 2 KB on memory card 1. " + FreeCard + " Nothing changed.", NoRoomDetail(two));
        var full = new SaveResult(SaveOutcome.NoRoom, string.Empty, null) { Path = Card1Network, Written = [Card1Settings] };
        Assert.Equal(
            ("There isn't room on memory card 1", "OPL's settings need 1 KB on memory card 1. " + FreeCard + " Only conf_opl.cfg on memory card 1 is saved."),
            OplTexts.NotSaved(full, two));
        var refused = new SaveResult(SaveOutcome.Refused, "Loadout Bay never changes it.", null) { Path = Card1Network, Written = [Card1Settings] };
        Assert.Equal("Loadout Bay never changes it. Only conf_opl.cfg on memory card 1 is saved.", OplTexts.NotSaved(refused, two).Detail);
    }

    [Fact]
    public void ASaveWhoseReadAfterDroppedTheChangesSaysSoAndNotToSaveAgain()
    {
        // A save that stopped, whose read after found the card's file gone and OPL reading the hard disk's: the changes,
        // made for the card's, are dropped (OplForm.Rebase), so nothing asks to save them again. (With the card out, they
        // stay, and O13 is as it is: the stop's words without a note.)
        // The note names the changes dropped, as Save's question does.
        const string Note = "Your changes were for conf_opl.cfg on memory card 1. OPL now reads conf_opl.cfg on the hard disk, in OPL's partition, so they were dropped: Apps (Applications Start Mode) Off → Auto.";
        var card = Changed(Plain(FileOf(Card1Settings, "eth_mode=1\r\n")), now => now with { Apps = OplStartMode.Auto });
        var after = card.Rebase(Plain(FileOf(DiskSettings, "eth_mode=1\r\n")) with { Card1 = true });
        SaveResult Stopped(SaveOutcome outcome, string detail = "", string path = Card1Settings) => new(outcome, detail, null) { Path = path };

        Assert.Equal(Note, OplTexts.Dropped(card, after));
        Assert.Equal(("Memory card 1 isn't in the PS2", "Nothing changed. " + Note), OplTexts.NotSaved(Stopped(SaveOutcome.PlaceGone), card, after));
        Assert.Equal(("OPL's settings changed on the PS2", "Loadout read them again. " + Note), OplTexts.NotSaved(Stopped(SaveOutcome.ChangedOnPs2), card, after));
        Assert.Equal(("There isn't room on memory card 1", "OPL's settings need 1 KB on memory card 1. " + FreeCard + " Nothing changed. " + Note), OplTexts.NotSaved(Stopped(SaveOutcome.NoRoom), card, after));
        Assert.Equal(("OPL's settings weren't saved", "Loadout Bay stopped answering. " + Note), OplTexts.NotSaved(Stopped(SaveOutcome.Failed, "Loadout Bay stopped answering."), card, after));
        Assert.Equal(
            ("Loadout Bay can't reach the PS2's hard disk", "Only conf_opl.cfg on memory card 1 is saved. " + Note),
            OplTexts.NotSaved(Stopped(SaveOutcome.PlaceGone, path: DiskNetwork) with { Written = [Card1Settings] }, card, after));

        // Without a read after it, as before.
        Assert.Equal(OplTexts.CardOut(OplPlace.Card1), OplTexts.NotSaved(Stopped(SaveOutcome.PlaceGone), card, null));

        // After a read with no news of its own, the note stands under its own headline.
        Assert.Equal("Your changes to OPL's settings were dropped", OplTexts.DroppedHeadline);

        // A restore that stopped, whose read after dropped a half-filled address box: the note follows its words too.
        var files = new Dictionary<string, byte[]?> { [Card1Settings] = Latin1("app_mode=1\r\n") };
        Assert.Equal(
            ("OPL's settings changed on the PS2", "Loadout read them again. Nothing was restored. " + Note),
            OplTexts.NotRestored(Stopped(SaveOutcome.ChangedOnPs2), files, null, Note));
        Assert.Equal(OplTexts.NotRestored(Stopped(SaveOutcome.ChangedOnPs2), files), OplTexts.NotRestored(Stopped(SaveOutcome.ChangedOnPs2), files, null, null));
    }

    [Fact]
    public void O15CountsOplsIconAndNoStopSaysNothingChangedOnceSomethingWasWritten()
    {
        // Memory card 1's OPL folder as the read listed it: conf_opl.cfg without OPL's icon (a folder another tool made, or
        // one cut short between its PATH_MKDIR and the icon), which a save puts in first.
        IReadOnlyList<Loadout.Bay.BayPathEntry> Entries(params string[] names) => [.. names.Select(name => new Loadout.Bay.BayPathEntry(name, false, 100, null))];
        SetupSnapshot Listed(params string[] names) => Plain(FileOf(Card1Settings, "eth_mode=1\r\n")) with
        {
            Listings = new Dictionary<string, IReadOnlyList<Loadout.Bay.BayPathEntry>?>(StringComparer.OrdinalIgnoreCase) { ["mc0:/OPL"] = Entries(names) },
        };
        SaveResult Stopped(SaveOutcome outcome, params string[] prepared) => new(outcome, string.Empty, null) { Path = Card1Settings, Prepared = prepared };
        var card = Changed(Listed("conf_opl.cfg"), now => now with { Apps = OplStartMode.Auto });

        // icon.sys 1 KB, opl.icn 22 KB, conf_opl.cfg 1 KB, and 1 KB for the two entries the icon adds to the folder (two to
        // a cluster).
        Assert.Equal(("There isn't room on memory card 1", "OPL's settings need 25 KB on memory card 1. " + FreeCard + " Nothing changed."), OplTexts.NotSaved(Stopped(SaveOutcome.NoRoom), card));

        // opl.icn written, then no room for icon.sys (the card filled after the check before the save): the rest is needed
        // (icon.sys, its entry and the file), and only part of the icon is there.
        Assert.Equal(
            ("There isn't room on memory card 1", "OPL's settings need 3 KB on memory card 1. " + FreeCard + " Only part of OPL's icon is added on memory card 1."),
            OplTexts.NotSaved(Stopped(SaveOutcome.NoRoom, "mc0:/OPL/opl.icn"), card));

        // The check before the save refused it: the room it counted, Loadout Bay's commits included, and nothing changed.
        Assert.Equal(
            ("There isn't room on memory card 1", "OPL's settings need 45 KB on memory card 1. " + FreeCard + " Nothing changed."),
            OplTexts.NotSaved(Stopped(SaveOutcome.NoRoom) with { RoomNeeded = 45 * 1024 }, card));

        // A folder that held icon.sys already gets opl.icn, and then the file finds no room: the icon is whole now, which
        // the words say; a restore says it the same way.
        var withIconSys = Changed(Listed("conf_opl.cfg", "icon.sys"), now => now with { Apps = OplStartMode.Auto });
        Assert.Equal(
            ("There isn't room on memory card 1", "OPL's settings need 1 KB on memory card 1. " + FreeCard + " Only the rest of OPL's icon is added on memory card 1."),
            OplTexts.NotSaved(Stopped(SaveOutcome.NoRoom, "mc0:/OPL/opl.icn"), withIconSys));
        Assert.EndsWith(
            " Only the rest of OPL's icon is added on memory card 1.",
            OplTexts.NotRestored(Stopped(SaveOutcome.NoRoom, "mc0:/OPL/opl.icn"), new Dictionary<string, byte[]?> { [Card1Settings] = Latin1("app_mode=2\r\n") }, withIconSys.Snapshot).Detail,
            StringComparison.Ordinal);
        Assert.Equal(
            ("Memory card 1 isn't in the PS2", "Only OPL's icon is added on memory card 1. Put it back and choose Save again."),
            OplTexts.NotSaved(Stopped(SaveOutcome.PlaceGone, "mc0:/OPL/icon.sys", "mc0:/OPL/opl.icn"), card));

        // A folder with one icon file lacks the other only (and its entry); with both, only the file counts.
        Assert.Equal("OPL's settings need 3 KB on memory card 1. " + FreeCard + " Nothing changed.", NoRoomDetail(Changed(Listed("conf_opl.cfg", "opl.icn"), now => now with { Apps = OplStartMode.Auto })));
        Assert.Equal("OPL's settings need 1 KB on memory card 1. " + FreeCard + " Nothing changed.", NoRoomDetail(Changed(Listed("conf_opl.cfg", "icon.sys", "opl.icn"), now => now with { Apps = OplStartMode.Auto })));

        // A restore onto memory card 1 with no OPL folder: the folder with OPL's icon and the file, 28 KB, as Save's.
        var noFolder = Snapshot(SlimInfo) with { Card1 = true, Apps = [Beta()] };
        var files = new Dictionary<string, byte[]?> { [Card1Settings] = Latin1("app_mode=2\r\n") };
        Assert.Equal(("There isn't room on memory card 1", "OPL's settings need 28 KB on memory card 1. " + FreeCardRestore + " Nothing changed."), OplTexts.NotRestored(Stopped(SaveOutcome.NoRoom), files, noFolder));

        // Once the folder is made, its entry in the card's root and its first cluster are taken; then the icon too, and
        // the file and the cluster its entry adds are left.
        Assert.Equal(
            ("There isn't room on memory card 1", "OPL's settings need 26 KB on memory card 1. " + FreeCardRestore + " Only an OPL folder is made on memory card 1."),
            OplTexts.NotRestored(Stopped(SaveOutcome.NoRoom, "mc0:/OPL"), files, noFolder));
        Assert.Equal(
            ("There isn't room on memory card 1", "OPL's settings need 2 KB on memory card 1. " + FreeCardRestore + " Only an OPL folder with OPL's icon is made on memory card 1."),
            OplTexts.NotRestored(Stopped(SaveOutcome.NoRoom, "mc0:/OPL", "mc0:/OPL/icon.sys", "mc0:/OPL/opl.icn"), files, noFolder));

        // Without the read, the file's own room, as before.
        Assert.Equal("OPL's settings need 1 KB on memory card 1. " + FreeCardRestore + " Nothing changed.", OplTexts.NotRestored(Stopped(SaveOutcome.NoRoom), files).Detail);
    }

    [Fact]
    public void ARestoreSaysWhereItGoesAndWhyItStopped()
    {
        var files = new Dictionary<string, byte[]?> { [Card1Settings] = Latin1("app_mode=1\r\n"), [Card1Network] = Latin1("smb_port=445\r\n") };
        SaveResult Stopped(SaveOutcome outcome, string detail = "", string path = Card1Settings) => new(outcome, detail, null) { Path = path };

        Assert.Equal(
            ("Restoring OPL's previous settings", "To conf_opl.cfg and conf_network.cfg on memory card 1. Leave the card in the PS2, and the PS2 on, until Loadout says it's done."),
            OplTexts.Restoring([Card1Settings, Card1Network]));
        Assert.Equal(
            ("Restoring OPL's previous settings", "To conf_opl.cfg on the hard disk, in OPL's partition."),
            OplTexts.Restoring([DiskSettings]));

        Assert.Equal(
            ("Memory card 1 isn't in the PS2", "Nothing changed. Put it back and choose Restore previous settings… again."),
            OplTexts.NotRestored(Stopped(SaveOutcome.PlaceGone), files));
        Assert.Equal(
            ("Loadout Bay can't reach the PS2's hard disk", "Nothing changed. Connect again, then choose Restore previous settings… again."),
            OplTexts.NotRestored(Stopped(SaveOutcome.PlaceGone, path: DiskSettings), new Dictionary<string, byte[]?> { [DiskSettings] = Latin1("app_mode=1\r\n") }));
        Assert.Equal(
            ("There isn't room on memory card 1", "OPL's settings need 2 KB on memory card 1. " + FreeCardRestore + " Nothing changed."),
            OplTexts.NotRestored(Stopped(SaveOutcome.NoRoom), files));
        Assert.Equal(
            ("There isn't room on memory card 1", "OPL's settings need 1 KB on memory card 1. " + FreeCardRestore + " Only conf_opl.cfg on memory card 1 is restored."),
            OplTexts.NotRestored(Stopped(SaveOutcome.NoRoom, path: Card1Network) with { Written = [Card1Settings] }, files));
        Assert.Equal(OplTexts.Refused("Loadout Bay never changes it."), OplTexts.NotRestored(Stopped(SaveOutcome.Refused, "Loadout Bay never changes it."), files));
        Assert.Equal(
            ("OPL's settings weren't restored", "Loadout Bay could no longer be started after this. Nothing changed."),
            OplTexts.NotRestored(Stopped(SaveOutcome.Refused, SetupSaver.NoWayLeft), files));
        Assert.Equal(
            ("OPL's settings may not be restored whole", "The connection was lost while Loadout Bay was restoring them. Connect again checks them."),
            OplTexts.NotRestored(Stopped(SaveOutcome.ConnectionLost), files));
        Assert.Equal(
            ("OPL's settings changed on the PS2", "Loadout read them again. Nothing was restored."),
            OplTexts.NotRestored(Stopped(SaveOutcome.ChangedOnPs2), files));
        Assert.Equal(SetupTexts.CopyFailed("The disk is full."), OplTexts.NotRestored(Stopped(SaveOutcome.CopyFailed, "The disk is full."), files));
        Assert.Equal(("OPL's settings weren't restored", "Loadout Bay stopped answering."), OplTexts.NotRestored(Stopped(SaveOutcome.Failed, "Loadout Bay stopped answering."), files));
        Assert.Throws<ArgumentException>(() => OplTexts.NotRestored(new SaveResult(SaveOutcome.Saved, string.Empty, null), files));

        // A save or a restore confirmed while the page read the PS2 again: nothing was written, and it says so.
        Assert.Equal(
            ("Nothing was saved", "Loadout read the PS2's setup again while it asked, and kept your changes. Check them and choose Save again."),
            OplTexts.NotSavedMeanwhile);
        Assert.Equal(
            ("Nothing was restored", "Loadout read the PS2's setup again while you chose. Choose Restore previous settings… again."),
            OplTexts.NotRestoredMeanwhile);

        // When nothing is there to go back to, and when the versions can't be read.
        Assert.Equal(
            ("No previous settings to restore", "Loadout found no earlier version of OPL's settings on the PS2 or on this PC."),
            OplTexts.NoVersions);
        Assert.Equal(
            ("Loadout couldn't read OPL's previous settings", "Loadout Bay couldn't read the conf_opl.cfg kept on the PS2 from before your last save."),
            OplTexts.VersionsFailed("Loadout Bay couldn't read the conf_opl.cfg kept on the PS2 from before your last save. "));
    }

    [Fact]
    public void AnOffThatTakesAWayToStartTheBayNamesTheWayThatRemainsAndTheRisk()
    {
        // Loadout Bay in OPL's Apps, Free HDBoot's menu starting OPL and Loadout Bay itself: turning Apps off leaves the
        // menu's item; HDD off says Loadout Bay is among what OPL won't list.
        var snapshot = Snapshot(
            LaunchersInfo("1", "fmcb|" + FreeHdBootCnf),
            FileOf(FreeHdBootCnf, MenuText("Open PS2 Loader|" + OplItem, "Loadout Bay|" + BayItem)),
            FileOf(Card1Settings, "hdd_mode=2\r\napp_mode=1\r\n")) with { Apps = [BayInApps(), Beta()] };

        var apps = OplTexts.Save(Changed(snapshot, now => now with { Apps = OplStartMode.Off }), snapshot, null);
        Assert.Equal("Apps (Applications Start Mode): Manual → Off · OPL won't show its Apps tab; Loadout Bay still starts from Free HDBoot's menu", apps.Items[0]);
        Assert.EndsWith("A start mode turned off hides its games or apps in OPL until you turn it on again.", apps.Body, StringComparison.Ordinal);
        Assert.Equal(
            ["Hard disk games (HDD (APA) Start Mode): Auto → Off · OPL won't list the 14 games and the apps on the hard disk, Loadout Bay's among them; Loadout Bay still starts from Free HDBoot's menu"],
            OplTexts.Save(Changed(snapshot, now => now with { Hdd = OplStartMode.Off }), snapshot, 14).Items);

        // An ordinary save has no risk line.
        Assert.DoesNotContain("turned off", OplTexts.Save(Changed(snapshot, now => now with { RememberLast = true }), snapshot, null).Body, StringComparison.Ordinal);
    }

    [Fact]
    public void O14NamesWhatChangedOnThePs2AndACardPutBackIsNotAChange()
    {
        var read = Plain(FileOf(Card1Settings, "eth_mode=2\r\napp_mode=1\r\n"));
        var form = Changed(read, now => now with { Apps = OplStartMode.Auto });
        SaveResult Changed14() => new(SaveOutcome.ChangedOnPs2, string.Empty, null) { Path = Card1Settings };

        // ETH Start Mode changed on the TV since the read: named, the changes kept.
        var after = form.Rebase(Plain(FileOf(Card1Settings, "eth_mode=1\r\napp_mode=1\r\n")));
        Assert.Equal("Network games (ETH Start Mode) Auto → Manual", OplTexts.ChangedThere(form, after));
        Assert.Equal(
            ("OPL's settings changed on the PS2", "Changed there: Network games (ETH Start Mode) Auto → Manual. Loadout read them again and kept your changes. Check them and choose Save again."),
            OplTexts.NotSaved(Changed14(), form, after));

        // Only a setting the page doesn't show changed there.
        var hidden = form.Rebase(Plain(FileOf(Card1Settings, "eth_mode=2\r\napp_mode=1\r\nhide_mode=1\r\n")));
        Assert.Equal(string.Empty, OplTexts.ChangedThere(form, hidden));
        Assert.Equal(
            "Only settings this page doesn't show changed there. Loadout read them again and kept your changes. Check them and choose Save again.",
            OplTexts.NotSaved(Changed14(), form, hidden).Detail);

        // Many: a few and how many more.
        var many = form.Rebase(Plain(FileOf(Card1Settings, "eth_mode=0\r\napp_mode=1\r\nusb_mode=2\r\nhdd_mode=1\r\nremember_last=1\r\n")));
        Assert.EndsWith(" and 1 more", OplTexts.ChangedThere(form, many), StringComparison.Ordinal);

        // Changes kept while memory card 1 was out, the card back: not "changed on the PS2", but that Loadout read it again.
        var card = Plain(FileOf(Card1Settings, "eth_mode=2\r\napp_mode=1\r\n"));
        var away = Changed(card, now => now with { Apps = OplStartMode.Auto }).Rebase(card with { Card1 = false, Files = new Dictionary<string, SetupFile>() });
        Assert.Equal(OplPlace.Card1, away.Away);
        var back = away.Rebase(card);
        Assert.Equal(
            ("Loadout read memory card 1 again", "Memory card 1 is back, and your changes are kept. Check them and choose Save again."),
            OplTexts.NotSaved(Changed14(), away, back));
        var backChanged = away.Rebase(Plain(FileOf(Card1Settings, "eth_mode=1\r\napp_mode=1\r\n")));
        Assert.Equal(
            "Memory card 1 is back, and your changes are kept. Changed there since Loadout read it: Network games (ETH Start Mode) Auto → Manual. Check them and choose Save again.",
            OplTexts.NotSaved(Changed14(), away, backChanged).Detail);
    }

    [Fact]
    public void ResultsSayWhatWasMadeAndWhichVersionCameBack()
    {
        // O12 after a save that made memory card 1's OPL folder with OPL's icon, or added the icon to one there.
        var made = new SaveResult(SaveOutcome.Saved, string.Empty, null) { Written = [Card1Settings], Prepared = ["mc0:/OPL", "mc0:/OPL/opl.icn", "mc0:/OPL/icon.sys"] };
        Assert.Equal(("OPL's settings are saved", "OPL uses them the next time it starts. A new OPL folder with OPL's icon is on memory card 1."), OplTexts.Saved(made));
        var added = made with { Prepared = ["mc0:/OPL/opl.icn", "mc0:/OPL/icon.sys"], Replaced = [Card1Settings] };
        Assert.Equal(
            "OPL uses them the next time it starts. OPL's icon was added to memory card 1's OPL folder. The old file is kept on the PS2 and on this PC.",
            OplTexts.Saved(added).Detail);

        // O18 names the version that came back.
        var at = new DateTimeOffset(new DateTime(2026, 11, 28, 10, 12, 0, DateTimeKind.Local));
        var pc = new RestoreVersion("28 Nov 2026, 10:12 · on this PC", OnPs2: false, new Dictionary<string, byte[]?> { [Card1Settings] = [1] }, Enabled: true) { When = at };
        var restored = new SaveResult(SaveOutcome.Saved, string.Empty, null) { Written = [Card1Settings], Replaced = [Card1Settings] };
        Assert.Equal(
            ("OPL's previous settings are restored", "conf_opl.cfg on memory card 1 is back to how it was on 28 Nov 2026 at 10:12 (the copy on this PC). OPL uses it the next time it starts. The one it replaced is kept, on the PS2 and on this PC."),
            OplTexts.Restored(restored, pc));
        var both = pc with { Files = new Dictionary<string, byte[]?> { [Card1Settings] = [1], [Card1Network] = [2] } };
        Assert.Equal("conf_opl.cfg and conf_network.cfg on memory card 1 are back to how it was on 28 Nov 2026 at 10:12 (the copy on this PC).", OplTexts.Back(both));
        Assert.Equal(
            "conf_opl.cfg on memory card 1 is back to how it was before your last change (the copy on the PS2).",
            OplTexts.Back(pc with { OnPs2 = true, When = null }));
        Assert.Equal("conf_opl.cfg on memory card 1 is back to how it was before the change of 28 Nov 2026 at 10:12 (the copy on the PS2).", OplTexts.Back(pc with { OnPs2 = true }));
    }

    [Fact]
    public void O5GoesToAppsOnlyWhereLoadoutCanInstallOpl()
    {
        Assert.Equal(("No OPL on the PS2", "Install OPL on the Apps page, then set it up here.", "Go to Apps"), OplTexts.NoOpl(Snapshot(PlusOplInfo)));
        Assert.Equal(
            ("No OPL on the PS2",
                "Loadout installs OPL only into OPL's partition on a hard disk, and Loadout Bay doesn't see a hard disk with OPL's partition. If you start OPL from a memory card or a USB stick, put it in the PS2 and choose Connect again.",
                (string?)null),
            OplTexts.NoOpl(Snapshot(SlimInfo)));
    }

    [Fact]
    public void ARestoreVersionThatTurnsAStartModeOffSaysSo()
    {
        // Against the file as read: USB games and Hard disk games on Auto, Apps on Manual.
        var read = Plain(FileOf(Card1Settings, "usb_mode=2\r\nhdd_mode=2\r\napp_mode=1\r\neth_mode=1\r\n"));
        var form = OplForm.From(read);
        RestoreVersion Version(string text) =>
            new("27 Nov 2026, 10:42 · on this PC", OnPs2: false, new Dictionary<string, byte[]?> { [Card1Settings] = Latin1(text) }, Enabled: true);

        Assert.Equal("This version turns USB games (BDM Start Mode) off.", OplTexts.RestoreOff(form, Version("usb_mode=0\r\nhdd_mode=2\r\napp_mode=1\r\neth_mode=1\r\n")));
        Assert.Equal(
            "This version turns USB games (BDM Start Mode) and Apps (Applications Start Mode) off.",
            OplTexts.RestoreOff(form, Version("usb_mode=0\r\nhdd_mode=2\r\napp_mode=0\r\neth_mode=1\r\n")));
        Assert.Equal(
            "This version turns USB games (BDM Start Mode), Hard disk games (HDD (APA) Start Mode) and Apps (Applications Start Mode) off.",
            OplTexts.RestoreOff(form, Version("usb_mode=0\r\nhdd_mode=0\r\napp_mode=0\r\neth_mode=1\r\n")));

        // Network games off hides no games or apps the warning is about; Manual isn't Off; a mode Off already stays unsaid.
        Assert.Empty(OplTexts.RestoreOff(form, Version("usb_mode=1\r\nhdd_mode=2\r\napp_mode=2\r\neth_mode=0\r\n")));
        var off = OplForm.From(Plain(FileOf(Card1Settings, "usb_mode=0\r\nhdd_mode=2\r\napp_mode=1\r\n")));
        Assert.Empty(OplTexts.RestoreOff(off, Version("usb_mode=0\r\nhdd_mode=2\r\napp_mode=1\r\n")));

        // A version without conf_opl.cfg (only conf_network.cfg goes back) turns nothing off.
        var network = new RestoreVersion("x", OnPs2: false, new Dictionary<string, byte[]?> { [Card1Network] = Latin1("smb_port=445\r\n") }, Enabled: true);
        Assert.Empty(OplTexts.RestoreOff(form, network));
    }
}
