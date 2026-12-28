using Loadout.Setup;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Cards;

public sealed class CardRulesTests
{
    // The end of a locked row's reason in full, after what keeps it.
    private const string Kept = ", so Loadout never changes, moves or deletes it. It's copied to this PC with the card.";

    private const string MultiDetails = "FreeMcBoot's installer put this folder on the card for several PS2 models" + Kept;

    private const string NeverPuts = " · left out: Loadout never puts files that start the PS2 on a card";

    private const string StartupFiles = "Loadout never formats a card that starts the PS2, and its start-up files are on this one. To clear its saves, select them and choose Delete….";

    private const string DvdPlayer = "Loadout never formats a card the PS2 starts a program from, and the PS2's DVD player update is on this one. To clear its saves, select them and choose Delete….";

    private const string Card1Fmcb = "mc0:/SYS-CONF/FREEMCB.CNF";

    private const string Card2Fmcb = "mc1:/SYS-CONF/FREEMCB.CNF";

    private const string Save = "BASLUS-99901LOADOUT1/icon.sys|list.ico";

    private const string SaveFolder = "BASLUS-99901LOADOUT1";

    private const string Card1 = "memory card 1";

    public static TheoryData<CardKind> Kinds => new()
    {
        CardKind.Ps2Slot,
        CardKind.OplOnHdd,
        CardKind.OplOnDrive,
        CardKind.Pcsx2File,
        CardKind.Pcsx2Folder,
        CardKind.WholeBackup,
    };

    public static TheoryData<CardKind> ImageKinds => new()
    {
        CardKind.OplOnHdd,
        CardKind.OplOnDrive,
        CardKind.Pcsx2File,
        CardKind.Pcsx2Folder,
        CardKind.WholeBackup,
    };

    /// <summary>
    /// Each start-up file of the design's list and every one Loadout Bay's own rule refuses (paths.c's format_stops, a row
    /// each, its folder's and name's case and the dots and spaces after them aside): the folder it is in (null for the
    /// card's root), its name (null for the folder itself), and the refusal.
    /// </summary>
    public static TheoryData<string?, string?, string> Stops => new()
    {
        { "SYS-CONF", "FREEMCB.CNF", Starts("FreeMcBoot") },
        { "SYS-CONF", "FMCBUINST.dat", Starts("FreeMcBoot") },
        { "SYS-CONF", "uninstall.dat", Starts("FreeMcBoot") },
        { "SYS-CONF", "OSDMENU.CNF", Starts("OSDMenu") },
        { "SYS-CONF", "osdsys.bin", Starts("OSDMenu") },
        { "SYS-CONF", "PS2BBL.INI", Starts("PS2BBL") },
        { null, "PS2BBL.INI", Starts("PS2BBL") },
        { "PS2BBL", null, Starts("PS2BBL") },
        { "BOOT", "CONFIG.INI", Starts("PS2BBL") },
        { "BOOT", "FUNTUNA.CNF", Starts("FunTuna") },
        { "BXEXEC-FUNTUNA", null, Starts("FunTuna") },
        { "OPENTUNA", null, Starts("OpenTuna") },
        { "BXEXEC-OPENTUNA", null, Starts("OpenTuna") },
        { "FORTUNA", null, Starts("FortuNa") },
        { "SYS-CONF", "FREEHDB.CNF", StartupFiles },
        { "SYS-CONF", "USBD.IRX", Starts("FreeMcBoot") },
        { "SYS-CONF", "FMCB_CFG.ELF", Starts("FreeMcBoot") },
        { "BAEXEC-DVDPLAYER", null, DvdPlayer },
        { "BIEXEC-DVDPLAYER", null, DvdPlayer },
        { "BAEXEC-SYSTEM", null, StartupFiles },
        { "BIEXEC-SYSTEM", null, StartupFiles },
        { "BEEXEC-SYSTEM", null, StartupFiles },
        { "BCEXEC-SYSTEM", null, StartupFiles },
        { "BIEXEC-SYSTEM", "OSBROWS", StartupFiles },

        // In any case: a card tells cases apart, and the rule doesn't.
        { "sys-conf", "freemcb.cnf", Starts("FreeMcBoot") },
        { "Sys-Conf", "usbd.irx", Starts("FreeMcBoot") },
        { "baexec-system", null, StartupFiles },
        { "boot", "funtuna.cnf", Starts("FunTuna") },
        { null, "ps2bbl.ini", Starts("PS2BBL") },
        { "OpenTuna", null, Starts("OpenTuna") },

        // With dots or spaces after a name, judged without them as Loadout Bay's guard judges a card's names.
        { "BAEXEC-SYSTEM.", null, StartupFiles },
        { "BIEXEC-SYSTEM ", "OSBROWS.", StartupFiles },
        { "OPENTUNA. ", null, Starts("OpenTuna") },
        { "SYS-CONF ", "FREEMCB.CNF", Starts("FreeMcBoot") },
        { "SYS-CONF", "FREEMCB.CNF..", Starts("FreeMcBoot") },
        { "sys-conf.", "usbd.irx ", Starts("FreeMcBoot") },
        { "BOOT.", "FUNTUNA.CNF", Starts("FunTuna") },
        { null, "PS2BBL.INI.", Starts("PS2BBL") },
    };

    [Theory]
    [MemberData(nameof(Kinds))]
    public void TheSystemUpdateFolderIsLockedAsTheLauncherFoundStartsThePs2(CardKind kind)
    {
        var freeMcBoot = Facts(kind, "BAEXEC-SYSTEM/osdmain.elf|icon.sys", "SYS-CONF/FREEMCB.CNF|USBD.IRX", Save);
        Assert.Equal(["FreeMcBoot"], freeMcBoot.Launchers);
        Assert.Equal(
            new SaveLock(
                SaveLockKind.Locked,
                "FreeMcBoot, which starts the PS2",
                "FreeMcBoot starts the PS2 from this card, so Loadout never changes, moves or deletes it. It's copied to this PC with the card.",
                null),
            CardRules.Lock(freeMcBoot, "BAEXEC-SYSTEM"));

        // Any region's, in any case and with dots or spaces after its name, as Loadout Bay's guard judges a card's names.
        foreach (var folder in new[] { "BIEXEC-SYSTEM", "BEEXEC-SYSTEM", "BCEXEC-SYSTEM", "baexec-system", "BAEXEC-SYSTEM.", "BAEXEC-SYSTEM " })
        {
            Assert.Equal(new SaveLock(SaveLockKind.Locked, "FreeMcBoot, which starts the PS2", "FreeMcBoot starts the PS2 from this card" + Kept, null), CardRules.Lock(freeMcBoot, folder));
        }

        Assert.Equal(new SaveLock(SaveLockKind.Locked, "Starts the PS2", "It starts the PS2 from this card" + Kept, null), CardRules.Lock(Facts(kind, "BAEXEC-SYSTEM/osdmain.elf", Save), "BAEXEC-SYSTEM"));
        Assert.Equal("PS2BBL, which starts the PS2", CardRules.Lock(Facts(kind, "BAEXEC-SYSTEM", "SYS-CONF/PS2BBL.INI"), "BAEXEC-SYSTEM").Line2);
        Assert.Equal("OSDMenu, which starts the PS2", CardRules.Lock(Facts(kind, "BAEXEC-SYSTEM", "SYS-CONF/OSDMENU.CNF|osdsys.bin"), "BAEXEC-SYSTEM").Line2);
        Assert.Equal(SaveLockKind.None, CardRules.Lock(freeMcBoot, SaveFolder).Kind);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void TheOtherNeverWriteFoldersAreLockedWithWhy(CardKind kind)
    {
        var card = Facts(
            kind,
            "SYS-CONF/FREEMCB.CNF|USBD.IRX",
            "BIDATA-SYSTEM/history|icon.sys",
            "BADATA-SYSTEM/history",
            "BAEXEC-DVDPLAYER/dvdplayer.elf",
            "PS2BBL/CONFIG.INI|USBD.IRX",
            "OPENTUNA/icon.icn",
            "BXEXEC-OPENTUNA",
            "FORTUNA",
            "BXEXEC-FUNTUNA",
            "BOOT/BOOT.ELF",
            "APPS/ULE.ELF|OPNPS2LD.ELF",
            Save);
        AssertLocked(card, "SYS-CONF", "FreeMcBoot's settings · the Start-up menu tab changes them", "FreeMcBoot keeps its settings and drivers in this folder");
        AssertLocked(card, "BIDATA-SYSTEM", "The PS2's own data, such as the games it played", "The PS2 keeps its own data in this folder, such as the games it played");
        AssertLocked(card, "BADATA-SYSTEM", "The PS2's own data, such as the games it played", "The PS2 keeps its own data in this folder, such as the games it played");
        AssertLocked(card, "BAEXEC-DVDPLAYER", "The PS2's DVD player update", "The PS2 starts its DVD player update from this folder");
        AssertLocked(card, "OPENTUNA", "OpenTuna, which starts the PS2", "OpenTuna starts the PS2 from this card");
        AssertLocked(card, "BXEXEC-OPENTUNA", "OpenTuna, which starts the PS2", "OpenTuna starts the PS2 from this card");
        AssertLocked(card, "FORTUNA", "FortuNa, which starts the PS2", "FortuNa starts the PS2 from this card");
        AssertLocked(card, "BXEXEC-FUNTUNA", "FunTuna, which starts the PS2", "FunTuna starts the PS2 from this card");
        AssertLocked(card, "PS2BBL", "PS2BBL's settings and drivers", "PS2BBL keeps its settings and drivers in this folder");
        AssertLocked(card, "BOOT", "OpenTuna starts the PS2 from it", "OpenTuna starts the PS2 from this folder");
        AssertLocked(card, "APPS", "OpenTuna's apps", "OpenTuna starts its apps from this folder");
        Assert.Equal(SaveLockKind.None, CardRules.Lock(card, SaveFolder).Kind);

        // An icon exploit's BOOT, by the exploit on the card; OpenTuna's APPS only with the original OpenTuna; neither
        // without an exploit.
        // Without the program's file name.
        AssertLocked(Facts(kind, "FORTUNA", "BOOT/BOOT.ELF"), "BOOT", "FortuNa starts the PS2 from it", "FortuNa starts the PS2 from this folder");
        AssertLocked(Facts(kind, "BXEXEC-FUNTUNA", "BOOT/BOOT.ELF|FUNTUNA.CNF"), "BOOT", "FunTuna starts the PS2 from it", "FunTuna starts the PS2 from this folder");
        AssertLocked(Facts(kind, "BXEXEC-OPENTUNA", "BOOT/BOOT.ELF"), "BOOT", "OpenTuna starts the PS2 from it", "OpenTuna starts the PS2 from this folder");
        AssertLocked(Facts(kind, "BIEXEC-SYSTEM/OSBROWS", "BOOT/BOOT.ELF"), "BOOT", "The PS2 starts from it", "The PS2 starts from this folder");
        Assert.Equal(SaveLockKind.None, CardRules.Lock(Facts(kind, "FORTUNA", "APPS/ULE.ELF"), "APPS").Kind);
        Assert.Equal(SaveLockKind.None, CardRules.Lock(Facts(kind, "BOOT/BOOT.ELF", "APPS/ULE.ELF"), "BOOT").Kind);
        Assert.Equal(SaveLockKind.None, CardRules.Lock(Facts(kind, "BOOT/BOOT.ELF", "APPS/ULE.ELF"), "APPS").Kind);

        // SYS-CONF names the launcher whose settings it holds; FreeMcBoot when it holds none.
        AssertLocked(Facts(kind, "SYS-CONF/OSDMENU.CNF"), "SYS-CONF", "OSDMenu's settings · the Start-up menu tab changes them", "OSDMenu keeps its settings and drivers in this folder");
        AssertLocked(Facts(kind, "SYS-CONF/USBD.IRX"), "SYS-CONF", "FreeMcBoot's settings · the Start-up menu tab changes them", "FreeMcBoot keeps its settings and drivers in this folder");
    }

    /// <summary>
    /// T9-E: FreeMcBoot's installer writes its folders for several PS2 models, their files sharing clusters, so none of them
    /// is deleted: each is locked whole.
    /// </summary>
    [Theory]
    [MemberData(nameof(Kinds))]
    public void AMultiInstallsFoldersAreLockedWhole(CardKind kind)
    {
        var card = Facts(
            kind,
            multiInstall: true,
            "SYS-CONF/FREEMCB.CNF|FMCBUINST.dat|USBD.IRX",
            "BAEXEC-SYSTEM/osdmain.elf",
            "BIEXEC-SYSTEM/osdmain.elf",
            "BEEXEC-SYSTEM/osdmain.elf",
            "BCEXEC-SYSTEM/osdmain.elf",
            "BAEXEC-OSDMAIN",
            "BADATA-SYSTEM/history",
            "BOOT/BOOT.ELF",
            "APPS/ULE.ELF",
            Save);
        Assert.True(card.MultiInstall);
        Assert.Equal(["FreeMcBoot"], card.Launchers);
        AssertLocked(card, "SYS-CONF", "FreeMcBoot's settings", "FreeMcBoot keeps its settings and drivers in this folder");
        foreach (var folder in new[] { "BAEXEC-SYSTEM", "BIEXEC-SYSTEM", "BEEXEC-SYSTEM", "BCEXEC-SYSTEM" })
        {
            AssertLocked(card, folder, "FreeMcBoot, which starts the PS2", "FreeMcBoot starts the PS2 from this card");
        }

        foreach (var folder in new[] { "BOOT", "APPS", "BAEXEC-OSDMAIN", "boot" })
        {
            Assert.Equal(new SaveLock(SaveLockKind.Locked, "Installed with FreeMcBoot, for several PS2 models", MultiDetails, null), CardRules.Lock(card, folder));
        }

        AssertLocked(card, "BADATA-SYSTEM", "The PS2's own data, such as the games it played", "The PS2 keeps its own data in this folder, such as the games it played");
        Assert.Equal(SaveLockKind.None, CardRules.Lock(card, SaveFolder).Kind);

        // Its uninstall record alone tells a multi-install.
        Assert.True(Facts(kind, "SYS-CONF/uninstall.dat").MultiInstall);
        Assert.False(Facts(kind, "SYS-CONF/FREEMCB.CNF").MultiInstall);
    }

    [Fact]
    public void ADriverALauncherLoadsLocksItsFolderOnTheCardItIsLoadedFrom()
    {
        // Free HDBoot's settings on the hard disk load a driver from memory card 1 (CONSOLE_INFO has no line for drivers).
        var ps2 = Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, "CNF_version = 1\r\nLOAD_IRX_E1 = mc0:/DRV/USBD.IRX\r\n"));
        var card1 = CardFacts.OfPs2Slot(0, ps2, Folders("DRV/USBD.IRX", Save), []);
        var card2 = CardFacts.OfPs2Slot(1, ps2, Folders("DRV/USBD.IRX", Save), []);
        Assert.Equal(["DRV/USBD.IRX"], card1.LockedPaths);
        Assert.Empty(card1.LaunchPaths);
        Assert.Empty(card2.LockedPaths);
        Assert.Equal(
            new SaveLock(SaveLockKind.Locked, "The PS2 needs it to start", "The PS2 needs this folder to start" + Kept, null),
            CardRules.Lock(card1, "DRV"));
        Assert.Equal(SaveLockKind.None, CardRules.Lock(card2, "DRV").Kind);
        Assert.Equal(StartupFiles, CardRules.Format(card1, ps2, unformatted: false, unlistable: false, pcsx2Running: false).Refusal);
        Assert.Null(CardRules.Format(card2, ps2, unformatted: false, unlistable: false, pcsx2Running: false).Refusal);

        // A driver a launcher names that isn't on the card stops nothing.
        Assert.Null(CardRules.Format(CardFacts.OfPs2Slot(0, ps2, Folders(Save), []), ps2, unformatted: false, unlistable: false, pcsx2Running: false).Refusal);

        // mc?: names both cards.
        var either = Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, "CNF_version = 1\r\n\aLOAD_IRX_E1 = mc?:/DRV/USBD.IRX\r\n"));
        foreach (var slot in new[] { 0, 1 })
        {
            var card = CardFacts.OfPs2Slot(slot, either, Folders("DRV/USBD.IRX", Save), []);
            Assert.Equal(SaveLockKind.Locked, CardRules.Lock(card, "DRV").Kind);
            Assert.Equal(StartupFiles, CardRules.Format(card, either, unformatted: false, unlistable: false, pcsx2Running: false).Refusal);
        }

        // On a card image, by the launcher's settings found on that card itself.
        var image = CardFacts.OfImage(
            CardKind.Pcsx2File,
            Folders("SYS-CONF/FREEMCB.CNF", "DRV/USBD.IRX", Save),
            [],
            new Dictionary<string, byte[]> { ["SYS-CONF/FREEMCB.CNF"] = Latin1("CNF_version = 1\r\nLOAD_IRX_E1 = mc?:/DRV/USBD.IRX\r\n") },
            multiInstall: false);
        Assert.Equal(["DRV/USBD.IRX"], image.LockedPaths);
        Assert.Equal(SaveLockKind.Locked, CardRules.Lock(image, "DRV").Kind);
    }

    [Fact]
    public void TheGuardsAnswerLocksAFolderCoresRulesLeaveAlone()
    {
        var card = CardFacts.OfPs2Slot(0, Snapshot(PlusOplInfo), Folders("MYAPPS/RUN.ELF", "SYS-CONF/USBD.IRX", Save), []) with
        {
            GuardNever = new Dictionary<string, string>
            {
                ["MYAPPS"] = "A launcher starts it.",
                ["SYS-CONF"] = "FreeMcBoot needs this file to start the PS2.",
            },
        };
        Assert.Equal(new SaveLock(SaveLockKind.Locked, "A launcher starts it.", "A launcher starts it" + Kept, null), CardRules.Lock(card, "MYAPPS"));
        Assert.Equal(SaveLockKind.None, CardRules.Lock(card, SaveFolder).Kind);

        // Where Core's rules lock a folder, their line stays.
        Assert.Equal("FreeMcBoot's settings · the Start-up menu tab changes them", CardRules.Lock(card, "SYS-CONF").Line2);
    }

    [Fact]
    public void OtherTabsOwnTheirFoldersOnThePs2sCards()
    {
        // FreeMcBoot on memory card 1, whose menu starts BOOT.ELF from its BOOT; OPL's settings on memory card 1.
        var info = LaunchersInfo("0", "fmcb|" + Card1Fmcb) + "launch=mc0:/BOOT/BOOT.ELF\nlaunch_by=" + Card1Fmcb + "|mc0:/BOOT/BOOT.ELF\n";
        var ps2 = Snapshot(info, FileOf(Card1Fmcb, MenuText("wLaunchELF|mc0:/BOOT/BOOT.ELF")));
        var card1 = CardFacts.OfPs2Slot(0, ps2, Folders("SYS-CONF/FREEMCB.CNF", "BOOT/BOOT.ELF|icon.sys", "OPL/conf_opl.cfg", Save), []);
        Assert.Equal(["BOOT/BOOT.ELF"], card1.LaunchPaths);
        const string oplOff = "OPL keeps its settings in this folder. The OPL's settings tab changes them.";
        const string bootOff = "FreeMcBoot's menu starts BOOT.ELF from this folder. Take it out of the menu on the Start-up menu tab first.";
        Assert.Equal(new SaveLock(SaveLockKind.OtherTab, "OPL's settings", oplOff, oplOff), CardRules.Lock(card1, "OPL"));
        Assert.Equal(new SaveLock(SaveLockKind.OtherTab, "FreeMcBoot's menu starts BOOT.ELF from it", bootOff, bootOff), CardRules.Lock(card1, "BOOT"));

        // OPL's folder on either card; memory card 2's BOOT starts nothing.
        var card2 = CardFacts.OfPs2Slot(1, ps2, Folders("BOOT/BOOT.ELF", "OPL/conf_opl.cfg"), []);
        Assert.Equal(SaveLockKind.OtherTab, CardRules.Lock(card2, "OPL").Kind);
        Assert.Equal(SaveLockKind.None, CardRules.Lock(card2, "BOOT").Kind);

        // On OPL's game cards and PCSX2's, the OPL folder is an ordinary save...
        Assert.Equal(SaveLockKind.None, CardRules.Lock(Facts(CardKind.OplOnHdd, "OPL/conf_opl.cfg"), "OPL").Kind);
        Assert.Equal(SaveLockKind.None, CardRules.Lock(Facts(CardKind.Pcsx2File, "OPL/conf_opl.cfg"), "OPL").Kind);

        // ...and a launcher's folder follows the launcher's settings found on that card itself.
        var image = CardFacts.OfImage(
            CardKind.Pcsx2File,
            Folders("SYS-CONF/FREEMCB.CNF", "BOOT/BOOT.ELF", Save),
            [],
            new Dictionary<string, byte[]> { ["SYS-CONF/FREEMCB.CNF"] = Latin1(MenuText("wLaunchELF|mc?:/BOOT/BOOT.ELF")) },
            multiInstall: false);
        Assert.Equal(["BOOT/BOOT.ELF"], image.LaunchPaths);
        const string imageOff = "FreeMcBoot's menu starts BOOT.ELF from this folder.";
        Assert.Equal(new SaveLock(SaveLockKind.OtherTab, "FreeMcBoot's menu starts BOOT.ELF from it", imageOff, imageOff), CardRules.Lock(image, "BOOT"));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void LockedPartsAreLeftOutOfEveryCard(CardKind kind)
    {
        var target = Facts(kind, Save);
        foreach (var folder in new[] { "OPENTUNA", "BXEXEC-OPENTUNA", "FORTUNA", "BXEXEC-FUNTUNA", "BAEXEC-SYSTEM", "BIEXEC-SYSTEM", "BAEXEC-DVDPLAYER", "BADATA-SYSTEM", "SYS-CONF", "PS2BBL", "baexec-system.", "SYS-CONF " })
        {
            Assert.Equal(NeverPuts, CardRules.LeftOut(target, "the card", folder, ["icon.sys"], kind == CardKind.Ps2Slot));
        }

        Assert.Null(CardRules.LeftOut(target, "the card", SaveFolder, ["icon.sys", "list.ico"], kind == CardKind.Ps2Slot));
    }

    [Fact]
    public void ASaveThatWouldLandOnALaunchersFileIsLeftOut()
    {
        var info = LaunchersInfo("0", "fmcb|" + Card1Fmcb) + "launch=mc0:/BOOT/BOOT.ELF\nlaunch_by=" + Card1Fmcb + "|mc0:/BOOT/BOOT.ELF\n";
        var ps2 = Snapshot(info, FileOf(Card1Fmcb, MenuText("wLaunchELF|mc0:/BOOT/BOOT.ELF")));
        var card1 = CardFacts.OfPs2Slot(0, ps2, Folders("SYS-CONF/FREEMCB.CNF", "BOOT/BOOT.ELF", Save), []);
        var card2 = CardFacts.OfPs2Slot(1, ps2, Folders(Save), []);
        Assert.Equal(
            " · left out: FreeMcBoot's menu starts BOOT.ELF from this folder on memory card 1",
            CardRules.LeftOut(card1, Card1, "BOOT", ["BOOT.ELF", "icon.sys"], targetIsRealCard: true));
        Assert.Null(CardRules.LeftOut(card2, "memory card 2", "BOOT", ["BOOT.ELF", "icon.sys"], targetIsRealCard: true));

        // A driver a launcher loads from the target, and a folder locked there.
        var drivers = Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, "CNF_version = 1\r\nLOAD_IRX_E1 = mc0:/DRV/USBD.IRX\r\n"));
        Assert.Equal(
            " · left out: A launcher loads USBD.IRX from this folder on memory card 1",
            CardRules.LeftOut(CardFacts.OfPs2Slot(0, drivers, Folders(Save), []), Card1, "DRV", ["USBD.IRX"], targetIsRealCard: true));
        Assert.Equal(
            " · left out: it's locked on PCSX2's Mcd001",
            CardRules.LeftOut(Facts(CardKind.Pcsx2File, "FORTUNA", Save), "PCSX2's Mcd001", "BOOT", ["BOOT.ELF"], targetIsRealCard: false));
    }

    [Fact]
    public void OplsFolderIsLeftOutOfThePs2sCardsOnly()
    {
        Assert.Equal(
            " · left out: OPL's settings on the PS2's memory cards are set on the OPL's settings tab",
            CardRules.LeftOut(CardFacts.OfPs2Slot(1, Snapshot(PlusOplInfo), Folders(Save), []), "memory card 2", "OPL", ["conf_opl.cfg"], targetIsRealCard: true));
        Assert.Null(CardRules.LeftOut(Facts(CardKind.Pcsx2File, Save), "PCSX2's Mcd001", "OPL", ["conf_opl.cfg"], targetIsRealCard: false));
        Assert.Null(CardRules.LeftOut(Facts(CardKind.OplOnHdd, Save), "OPL's card for Kingdom Hearts II", "OPL", ["conf_opl.cfg"], targetIsRealCard: false));
    }

    [Fact]
    public void ASaveLoadoutBayCantWriteIsLeftOutOfThePs2sCardsOnly()
    {
        var card = CardFacts.OfPs2Slot(0, Snapshot(PlusOplInfo), Folders(Save), []);
        var image = Facts(CardKind.Pcsx2File, Save);

        // Kingdom Hearts II's '#' goes as %23; Stuntman's '<' is a character no card takes.
        Assert.Null(CardRules.LeftOut(card, Card1, "BASLUS-21005KINGDOM#2", ["icon.sys"], targetIsRealCard: true));
        Assert.Equal(" · left out: Loadout Bay can't write a save named BESLES-50288C<", CardRules.LeftOut(card, Card1, "BESLES-50288C<", ["icon.sys"], targetIsRealCard: true));
        Assert.Null(CardRules.LeftOut(image, "PCSX2's Mcd001", "BESLES-50288C<", ["icon.sys"], targetIsRealCard: false));

        // GTA III's file ends in dots, which a card keeps (T9-A); Vice City's has a ':', which a card keeps too (H2).
        Assert.Null(CardRules.LeftOut(card, Card1, "BASLUS-20062GTA30000", ["icon.sys", "1 'THE EXCHANGE'..."], targetIsRealCard: true));
        Assert.Null(CardRules.LeftOut(card, Card1, "BESLES-54135GTA30001", ["icon.sys", "1: The Sicilian Gambit"], targetIsRealCard: true));
        Assert.Null(CardRules.LeftOut(card, Card1, "BESLES-54135GTA:", ["icon.sys"], targetIsRealCard: true));
        Assert.Equal(
            " · left out: Loadout Bay can't write its file 1: The Sicilian Gambit?",
            CardRules.LeftOut(card, Card1, "BESLES-54135GTA30001", ["icon.sys", "1: The Sicilian Gambit?"], targetIsRealCard: true));
        Assert.Null(CardRules.LeftOut(image, "PCSX2's Mcd001", "BESLES-54135GTA30001", ["icon.sys", "1: The Sicilian Gambit"], targetIsRealCard: false));
    }

    [Fact]
    public void AProgramIsLeftOutWhileLoadoutBayCouldntReadALaunchersSettings()
    {
        var unparsed = CardFacts.OfPs2Slot(0, Snapshot(PlusOplInfo + "config_unparsed=1\n"), Folders(Save), []);
        Assert.True(unparsed.ConfigUnparsed);
        const string noProgram = " · left out: Loadout couldn't read a launcher's settings, so it puts no program on a memory card";
        Assert.Equal(noProgram, CardRules.LeftOut(unparsed, Card1, "APPS2", ["icon.sys", "WLE.ELF"], targetIsRealCard: true));
        Assert.Equal(noProgram, CardRules.LeftOut(unparsed, Card1, "APPS2", ["usbd.irx"], targetIsRealCard: true));
        // A KELF too, as Loadout Bay asks first for one then (PS2BBL's $RUNKELF:, HDD-OSD's OSDSYS_A.XLF).
        Assert.Equal(noProgram, CardRules.LeftOut(unparsed, Card1, "APPS2", ["icon.sys", "BOOT.KELF"], targetIsRealCard: true));
        Assert.Equal(noProgram, CardRules.LeftOut(unparsed, Card1, "APPS2", ["osdsys_a.xlf"], targetIsRealCard: true));
        Assert.Null(CardRules.LeftOut(unparsed, Card1, SaveFolder, ["icon.sys", "BOOT.KELF.txt"], targetIsRealCard: true));
        Assert.Null(CardRules.LeftOut(unparsed, Card1, SaveFolder, ["icon.sys", "list.ico"], targetIsRealCard: true));
        Assert.Null(CardRules.LeftOut(CardFacts.OfPs2Slot(0, Snapshot(PlusOplInfo), Folders(Save), []), Card1, "APPS2", ["WLE.ELF"], targetIsRealCard: true));
        Assert.Null(CardRules.LeftOut(Facts(CardKind.Pcsx2File, Save), "PCSX2's Mcd001", "APPS2", ["WLE.ELF"], targetIsRealCard: false));
    }

    [Theory]
    [InlineData("BASLUS-21005KINGDOM#2", true)]
    [InlineData("BESLES-50288C<", false)]
    [InlineData("BASLUS-20062GTA30000", true)]
    [InlineData("1 'THE EXCHANGE'...", true)]
    [InlineData("1: The Sicilian Gambit", true)]
    [InlineData("SAVE:", true)]
    [InlineData(":", true)]
    [InlineData("A:B<", false)]
    [InlineData("A#B", true)]
    [InlineData("Funk's Goin' On.x", true)]
    [InlineData("SAVE.", true)]
    [InlineData("SAVE ", true)]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZ01234", true)]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZ012345", false)]
    [InlineData(".", false)]
    [InlineData("..", false)]
    [InlineData("...", false)]
    [InlineData(". ", false)]
    [InlineData(".. ", false)]
    [InlineData(" ", false)]
    [InlineData("", false)]
    [InlineData("A/B", false)]
    [InlineData("A?B", false)]
    [InlineData("A*B", false)]
    [InlineData("A\"B", false)]
    [InlineData("A>B", false)]
    [InlineData("A|B", false)]
    public void ACardCanNameWhatLoadoutBayTakesOnACard(string name, bool can)
        => Assert.Equal(can, CardRules.CardCanName(name));

    [Fact]
    public void ACardsNameMayHoldShiftJisButNotTheBytesACardRefuses()
    {
        // 0x83 0x5C is a Shift-JIS character whose second byte is '\'; 0x83 0x41 one that isn't. A byte below 0x20 isn't
        // taken, nor a character past one byte.
        Assert.False(CardRules.CardCanName(string.Concat((char)0x83, (char)0x5C)));
        Assert.True(CardRules.CardCanName(string.Concat((char)0x83, (char)0x41)));
        Assert.False(CardRules.CardCanName(string.Concat("A", (char)0x1F)));
        Assert.False(CardRules.CardCanName(string.Concat("A", (char)0x3042)));
    }

    [Theory]
    [MemberData(nameof(Stops))]
    public void AFormatIsRefusedOnEachStartUpFile(string? folder, string? file, string refusal)
    {
        var top = Folders(folder is null ? new[] { Save } : new[] { file is null ? folder : folder + "/" + file, Save });
        var root = folder is null ? new[] { file! } : [];
        var ps2 = Snapshot(PlusOplInfo);
        Assert.Equal(refusal, CardRules.Format(CardFacts.OfPs2Slot(1, ps2, top, root), ps2, unformatted: false, unlistable: false, pcsx2Running: false).Refusal);
        foreach (var kind in new[] { CardKind.OplOnHdd, CardKind.Pcsx2File, CardKind.WholeBackup })
        {
            var card = CardFacts.OfImage(kind, top, root, new Dictionary<string, byte[]>(), multiInstall: false);
            Assert.Equal(refusal, Format(card).Refusal);
        }
    }

    [Fact]
    public void AFormatGivesTheReasonOfTheFirstStopAsLoadoutBayDoes()
    {
        // A FreeMcBoot card lists its system-update folder before SYS-CONF: FreeMcBoot's name still comes first.
        var card = Facts(CardKind.Pcsx2File, "BAEXEC-SYSTEM/osdmain.elf", "SYS-CONF/USBD.IRX|FREEMCB.CNF", "BAEXEC-DVDPLAYER", Save);
        Assert.Equal(Starts("FreeMcBoot"), Format(card).Refusal);

        // PS2BBL's settings before the drivers beside them, which FreeMcBoot loads otherwise.
        Assert.Equal(Starts("PS2BBL"), Format(Facts(CardKind.Pcsx2File, "SYS-CONF/USBD.IRX|PS2BBL.INI")).Refusal);

        // The system-update folder names the launcher found on the card, when one is (a multi-install's is FreeMcBoot).
        Assert.Equal(Starts("FreeMcBoot"), Format(Facts(CardKind.Pcsx2File, multiInstall: true, "BAEXEC-SYSTEM", Save)).Refusal);
        Assert.Equal(DvdPlayer, Format(Facts(CardKind.Pcsx2File, "BAEXEC-DVDPLAYER", "BAEXEC-SYSTEM", Save)).Refusal);
    }

    [Fact]
    public void AFormatIsAllowedOnNamesThatOnlyLookLikeStartUpFiles()
    {
        // Saves with dots after their names, a folder whose name only starts with SYS-CONF, a SYS-CONF with only an icon,
        // and files of other names in BOOT.
        foreach (var folders in new[]
        {
            new[] { "BASLUS-20062GTA30000./1 'THE EXCHANGE'...", "SYS-CONFX./FREEMCB.CNF" },
            ["SYS-CONF/icon.sys"],
            ["BOOT/BOOT.ELF|CONFIG.TXT|FUNTUNA.CNF.BAK"],
            ["APPS/ULE.ELF|OPNPS2LD.ELF"],
            ["BADATA-SYSTEM/history|icon.sys", Save],
        })
        {
            Assert.Null(Format(Facts(CardKind.Pcsx2File, folders)).Refusal);
            var ps2 = Snapshot(PlusOplInfo);
            Assert.Null(CardRules.Format(CardFacts.OfPs2Slot(0, ps2, Folders(folders), []), ps2, unformatted: false, unlistable: false, pcsx2Running: false).Refusal);
        }
    }

    // Nothing more is refused: the question says which cards were looked at.
    [Fact]
    public void AProgramOnACardWithNoStartupMenuInSightIsSaid()
    {
        static bool Says(string info, SetupFile[] files, params string[] folders)
        {
            var ps2 = Snapshot(info, files);
            var verdict = CardRules.Format(CardFacts.OfPs2Slot(1, ps2, Folders(folders), []), ps2, unformatted: false, unlistable: false, pcsx2Running: false);
            Assert.Null(verdict.Refusal);
            return verdict.MenuMayBeOut;
        }

        Assert.True(Says(PlusOplInfo, [], "APPS/ULE.ELF", Save));
        Assert.True(Says(PlusOplInfo, [], "LOADOUT/loadout-bay.elf"));
        Assert.False(Says(PlusOplInfo, [], Save));
        Assert.False(Says(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), [FileOf(FreeHdBootCnf, "CNF_version = 1\r\n")], "APPS/ULE.ELF"));
        Assert.False(Format(Facts(CardKind.Pcsx2File, "APPS/ULE.ELF")).MenuMayBeOut);
    }

    [Fact]
    public void WhatTheSetupFoundOnTheCardStopsItsFormat()
    {
        // Loadout Bay's markers on memory card 2: an icon exploit, the original OpenTuna, a system update, ProtoPwn's file.
        foreach (var marker in new[] { "mc1:/BXEXEC-FUNTUNA", "mc1:/OPENTUNA", "mc1:/BAEXEC-SYSTEM", "mc1:/BIEXEC-SYSTEM/OSBROWS" })
        {
            var ps2 = Snapshot(PlusOplInfo + "marker=" + marker + "\n");
            Assert.Equal(StartupFiles, CardRules.Format(CardFacts.OfPs2Slot(1, ps2, Folders(Save), []), ps2, unformatted: false, unlistable: false, pcsx2Running: false).Refusal);
            Assert.Equal(StartupFiles, CardRules.Format(CardFacts.OfPs2Slot(1, ps2, Folders(), []), ps2, unformatted: true, unlistable: false, pcsx2Running: false).Refusal);
            Assert.Null(CardRules.Format(CardFacts.OfPs2Slot(0, ps2, Folders(Save), []), ps2, unformatted: false, unlistable: false, pcsx2Running: false).Refusal);
        }

        // A multi-install's record names FreeMcBoot.
        var multi = Snapshot(PlusOplInfo + "marker=mc1:/SYS-CONF/FMCBUINST.dat\n");
        var card = CardFacts.OfPs2Slot(1, multi, Folders(Save), []);
        Assert.True(card.MultiInstall);
        Assert.Equal(Starts("FreeMcBoot"), CardRules.Format(card, multi, unformatted: false, unlistable: false, pcsx2Running: false).Refusal);

        // A launcher's settings file the setup read on the card.
        var settings = Snapshot(PlusOplInfo + "launcher=fmcb|mc1:/CONFIGS/LAUNCH.CNF\n", FileOf("mc1:/CONFIGS/LAUNCH.CNF", "CNF_version = 1\r\n"));
        Assert.Equal(StartupFiles, CardRules.Format(CardFacts.OfPs2Slot(1, settings, Folders("CONFIGS/LAUNCH.CNF", Save), []), settings, unformatted: false, unlistable: false, pcsx2Running: false).Refusal);

        // An unformatted card where the setup read a launcher's settings is another card than the one read: refused too.
        var stale = Snapshot(PlusOplInfo + "launcher=fmcb|" + Card2Fmcb + "\n");
        Assert.Equal(Starts("FreeMcBoot"), CardRules.Format(CardFacts.OfPs2Slot(1, stale, Folders(), []), stale, unformatted: true, unlistable: false, pcsx2Running: false).Refusal);
    }

    [Fact]
    public void AFormatIsRefusedOnACardLoadoutCantReadOrWhilePcsx2Runs()
    {
        Assert.Equal(
            "Loadout can't read this card's folders, so it can't be sure nothing on it starts the PS2.",
            CardRules.Format(CardFacts.OfPs2Slot(0, Snapshot(PlusOplInfo), Folders(), []), Snapshot(PlusOplInfo), unformatted: false, unlistable: true, pcsx2Running: false).Refusal);
        Assert.Equal(
            "Loadout can't read this card's folders, so it can't be sure nothing on it starts the PS2.",
            CardRules.Format(Facts(CardKind.Pcsx2File), null, unformatted: false, unlistable: true, pcsx2Running: false).Refusal);
        Assert.Equal(
            "Save your game and close PCSX2 first: it keeps its memory cards open while it runs.",
            CardRules.Format(Facts(CardKind.Pcsx2File, Save), null, unformatted: false, unlistable: false, pcsx2Running: true).Refusal);
    }

    [Fact]
    public void AFormatThatWouldLeaveLoadoutBayNoWayToStartIsRefused()
    {
        // Free HDBoot's menu on the hard disk starts Loadout Bay from memory card 2, its only way.
        var info = LaunchersInfo("1", "fmcb|" + FreeHdBootCnf) + "bay=mc1:/BOOT/loadout-bay.elf\n";
        var ps2 = Snapshot(info, FileOf(FreeHdBootCnf, MenuText("Loadout Bay|mc1:/BOOT/loadout-bay.elf"))) with { Card1 = true, Card2 = true };
        Assert.Equal(
            "Loadout Bay could no longer be started: Free HDBoot's menu starts it from this card.",
            CardRules.Format(CardFacts.OfPs2Slot(1, ps2, Folders("BOOT/loadout-bay.elf", Save), []), ps2, unformatted: false, unlistable: false, pcsx2Running: false).Refusal);
        Assert.Null(CardRules.Format(CardFacts.OfPs2Slot(0, ps2, Folders(Save), []), ps2, unformatted: false, unlistable: false, pcsx2Running: false).Refusal);

        // OPL reads its settings from memory card 1's OPL folder, which keep its Apps tab on: the only way.
        const string oplItem = "hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF";
        var opl = Snapshot(
            LaunchersInfo("1", "fmcb|" + FreeHdBootCnf),
            FileOf(FreeHdBootCnf, MenuText("Open PS2 Loader|" + oplItem)),
            FileOf("mc0:/OPL/conf_opl.cfg", "hdd_mode=1\r\napp_mode=1\r\n")) with
        {
            Apps = [BayInApps(), AppInApps("OPL", "Open PS2 Loader", "OPNPS2LD.ELF")],
        };
        Assert.True(BayWays.Sure(opl));
        Assert.Equal(
            "Loadout Bay could no longer be started: OPL reads its settings from this card.",
            CardRules.Format(CardFacts.OfPs2Slot(0, opl, Folders("OPL/conf_opl.cfg", Save), []), opl, unformatted: false, unlistable: false, pcsx2Running: false).Refusal);
    }

    // Free HDBoot starts OPL from either memory card (mc?:), and Loadout Bay is only in OPL's Apps. A card that isn't formatted holds no OPL; one that is may
    // be the one that does, and of one that can't be read nobody knows.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void ACardThatIsntFormattedHoldsNothingThatStartsLoadoutBay(int slot)
    {
        var ps2 = Snapshot(
            LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, MenuText("Open PS2 Loader|mc?:/BOOT/OPNPS2LD.ELF")), FileOf("hdd0:+OPL/conf_opl.cfg", "app_mode=1\r\n")) with
        {
            Apps = [BayInApps()],
            Card1 = true,
            Card2 = true,
        };
        FormatVerdict Of(bool unformatted, bool unlistable, params string[] files) =>
            CardRules.Format(CardFacts.OfPs2Slot(slot, ps2, Folders(files), []), ps2, unformatted, unlistable, pcsx2Running: false);

        var blank = Of(unformatted: true, unlistable: false);
        Assert.Null(blank.Refusal);
        Assert.Empty(blank.ExtraItems);
        const string LastWay = "Loadout Bay could no longer be started: what starts it is on this card.";
        Assert.Equal(LastWay, Of(unformatted: false, unlistable: false, "BOOT/OPNPS2LD.ELF", Save).Refusal);
        Assert.Equal(LastWay, Of(unformatted: false, unlistable: false, Save).Refusal);
        Assert.Equal("Loadout can't read this card's folders, so it can't be sure nothing on it starts the PS2.", Of(unformatted: false, unlistable: true).Refusal);
    }

    [Fact]
    public void AFormatOfSavesNamesWhatStopsWorking()
    {
        // Saves and the PS2's play history: allowed, and the question names it with its size.
        var ps2 = Snapshot(PlusOplInfo);
        var history = CardFacts.OfPs2Slot(1, ps2, Folders(Save, "BADATA-SYSTEM/history|icon.sys"), []) with
        {
            FolderKb = new Dictionary<string, int> { ["BADATA-SYSTEM"] = 5, [SaveFolder] = 184 },
        };
        var verdict = CardRules.Format(history, ps2, unformatted: false, unlistable: false, pcsx2Running: false);
        Assert.Null(verdict.Refusal);
        Assert.Equal(["Your System Configuration · 5 KB · the PS2 makes it again when it plays a game"], verdict.ExtraItems);
        var big = Facts(CardKind.Pcsx2File, "BIDATA-SYSTEM/history") with { FolderKb = new Dictionary<string, int> { ["BIDATA-SYSTEM"] = 1203 } };
        Assert.Equal(["Your System Configuration · 1.2 MB · the PS2 makes it again when it plays a game"], Format(big).ExtraItems);

        // An empty card, and one that isn't formatted: nothing to name.
        Assert.Null(CardRules.Format(CardFacts.OfPs2Slot(1, ps2, Folders(), []), ps2, unformatted: false, unlistable: false, pcsx2Running: false).Refusal);
        Assert.Empty(CardRules.Format(CardFacts.OfPs2Slot(1, ps2, Folders(), []), ps2, unformatted: false, unlistable: false, pcsx2Running: false).ExtraItems);
        var unformatted = CardRules.Format(CardFacts.OfPs2Slot(1, ps2, Folders(), []), ps2, unformatted: true, unlistable: false, pcsx2Running: false);
        Assert.Null(unformatted.Refusal);
        Assert.Empty(unformatted.ExtraItems);
        var blank = CardRules.Format(Facts(CardKind.OplOnHdd), null, unformatted: true, unlistable: true, pcsx2Running: false);
        Assert.Null(blank.Refusal);
        Assert.Empty(blank.ExtraItems);

        // FreeMcBoot on memory card 2 starts wLaunchELF from memory card 1's BOOT, and memory card 1 has OPL's folder: the
        // folders other tabs own don't stop the format, and the question says what stops working.
        var menus = Snapshot(LaunchersInfo("0", "fmcb|" + Card2Fmcb), FileOf(Card2Fmcb, MenuText("wLaunchELF|mc0:/BOOT/BOOT.ELF", "Browser|mc1:/APPS/X.ELF")));
        var card1 = CardFacts.OfPs2Slot(0, menus, Folders("BOOT/BOOT.ELF", "OPL/conf_opl.cfg", Save), []);
        var extras = CardRules.Format(card1, menus, unformatted: false, unlistable: false, pcsx2Running: false);
        Assert.Null(extras.Refusal);
        Assert.Equal(["FreeMcBoot's menu item \"wLaunchELF\" won't start any more.", "OPL then reads its settings from the hard disk, or uses its own."], extras.ExtraItems);

        // On a card image the OPL folder is an ordinary save.
        Assert.Empty(Format(Facts(CardKind.Pcsx2File, "OPL/conf_opl.cfg", Save)).ExtraItems);
    }

    [Fact]
    public void TheFilesTabOnlyCopiesSavesAndOwnedFoldersOfACardToThisPc()
    {
        var info = LaunchersInfo("0", "fmcb|" + Card1Fmcb) + "launch=mc0:/APPS/WLE.ELF\n";
        var menus = Snapshot(info, FileOf(Card1Fmcb, "CNF_version = 1\r\nLOAD_IRX_E1 = mc0:/DRV/USBD.IRX\r\n"));
        var card = CardFacts.OfPs2Slot(
            0,
            menus,
            Folders(Save, "OPL/conf_opl.cfg", "BAEXEC-SYSTEM", "SYS-CONF/FREEMCB.CNF", "APPS/WLE.ELF", "DRV/USBD.IRX", "BOOT/FUNTUNA.CNF", "MINE/a.txt", "GUARD/x"),
            ["README.TXT"]) with { GuardNever = new Dictionary<string, string> { ["GUARD"] = "The PS2 can start from this folder." } };
        foreach (var folder in new[] { SaveFolder, "OPL", "BAEXEC-SYSTEM", "SYS-CONF", "APPS", "DRV", "BOOT", "GUARD" })
        {
            Assert.Equal((folder, CardFilesRule.CopyToPcOnly), (folder, CardRules.ForFiles(card, folder)));
        }

        // A folder of the user's own, a file at the root, and a folder that isn't there yet but has no name of its own.
        Assert.Equal(CardFilesRule.AsFiles, CardRules.ForFiles(card, "MINE"));
        Assert.Equal(CardFilesRule.AsFiles, CardRules.ForFiles(card, "README.TXT"));
        Assert.Equal(CardFilesRule.AsFiles, CardRules.ForFiles(card, "NEW"));
        Assert.Equal(CardFilesRule.AsFiles, CardRules.ForFiles(Facts(CardKind.Pcsx2File) with { RootFiles = ["OPENTUNA"] }, "OPENTUNA"));
        Assert.Equal(CardFilesRule.CopyToPcOnly, CardRules.ForFiles(card, "OPENTUNA"));
        Assert.Equal(CardFilesRule.CopyToPcOnly, CardRules.ForFiles(Facts(CardKind.Pcsx2File, Save), SaveFolder));
    }

    [Fact]
    public void WhyTheFilesTabPutsNothingInACardsFolderIsInWords()
    {
        var info = LaunchersInfo("0", "fmcb|" + Card1Fmcb) + "launch=mc0:/APPS/WLE.ELF\nlaunch_by=" + Card1Fmcb + "|mc0:/APPS/WLE.ELF\n";
        var card = CardFacts.OfPs2Slot(0, Snapshot(info, FileOf(Card1Fmcb, "CNF_version = 1\r\n")), Folders(Save, "OPL/conf_opl.cfg", "SYS-CONF/FREEMCB.CNF", "APPS/WLE.ELF", "MINE/a.txt"), []);

        Assert.Equal("Saves are added on the Memory cards tab.", CardRules.NotAdded(card, SaveFolder));
        Assert.Equal("OPL keeps its settings in this folder. The OPL's settings tab changes them.", CardRules.NotAdded(card, "OPL"));
        Assert.Equal("FreeMcBoot's menu starts WLE.ELF from this folder. Take it out of the menu on the Start-up menu tab first.", CardRules.NotAdded(card, "APPS"));
        Assert.Equal("FreeMcBoot keeps its settings and drivers in this folder, so Loadout leaves it as it is.", CardRules.NotAdded(card, "SYS-CONF"));
        Assert.Null(CardRules.NotAdded(card, "MINE"));
    }

    [Fact]
    public void TheLaunchersFilesOnACardAreThoseFound()
    {
        Assert.Equal(
            ["SYS-CONF/FREEMCB.CNF", "SYS-CONF/OSDMENU.CNF", "PS2BBL.INI", "PS2BBL/CONFIG.INI", "BOOT/FUNTUNA.CNF"],
            CardFacts.LauncherFilesOn(Folders("SYS-CONF/FREEMCB.CNF|OSDMENU.CNF|USBD.IRX", "PS2BBL/CONFIG.INI", "BOOT/BOOT.ELF|FUNTUNA.CNF", Save), ["PS2BBL.INI", "README.TXT"]));

        // In the card's own case, as the caller reads them.
        Assert.Equal(["sys-conf/freemcb.cnf", "BOOT/config.ini"], CardFacts.LauncherFilesOn(Folders("sys-conf/freemcb.cnf", "BOOT/config.ini"), []));
        Assert.Empty(CardFacts.LauncherFilesOn(Folders(Save), []));
    }

    /// <summary>
    /// A top folder holding a launcher's settings file that Core doesn't lock whole belongs to the Start-up
    /// menu tab on the PS2's memory cards: Delete off, and left out of a copy onto it.
    /// </summary>
    [Fact]
    public void AFolderHoldingALaunchersSettingsBelongsToTheStartUpMenuTabOnThePs2sCards()
    {
        // PS2BBL's BOOT/CONFIG.INI, as CONSOLE_INFO finds it on memory card 1.
        var ps2 = Snapshot(LaunchersInfo("0", "ps2bbl|mc0:/BOOT/CONFIG.INI"), FileOf("mc0:/BOOT/CONFIG.INI", "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\n"));
        var card = CardFacts.OfPs2Slot(0, ps2, Folders("BOOT/BOOT.ELF|CONFIG.INI", Save), []);
        const string ps2bblOff = "PS2BBL keeps its settings in this folder. The Start-up menu tab changes them.";
        Assert.Equal(new SaveLock(SaveLockKind.OtherTab, "PS2BBL's settings", ps2bblOff, ps2bblOff), CardRules.Lock(card, "BOOT"));
        Assert.Equal(
            " · left out: PS2BBL's settings on memory card 1 are set on the Start-up menu tab",
            CardRules.LeftOut(card, Card1, "BOOT", ["BOOT.ELF", "icon.sys"], targetIsRealCard: true));
        Assert.Equal(SaveLockKind.None, CardRules.Lock(card, SaveFolder).Kind);

        // CONSOLE_INFO names it even where the card's listing doesn't show it.
        Assert.Equal("PS2BBL's settings", CardRules.Lock(CardFacts.OfPs2Slot(0, ps2, Folders("BOOT/BOOT.ELF", Save), []), "BOOT").Line2);

        // Found by its name on the card: FunTuna's settings with no exploit folder on it, and PS2BBL's in any case.
        var funTuna = CardFacts.OfPs2Slot(1, Snapshot(PlusOplInfo), Folders("BOOT/BOOT.ELF|FUNTUNA.CNF", Save), []);
        const string funTunaOff = "FunTuna keeps its settings in this folder. The Start-up menu tab changes them.";
        Assert.Equal(new SaveLock(SaveLockKind.OtherTab, "FunTuna's settings", funTunaOff, funTunaOff), CardRules.Lock(funTuna, "BOOT"));
        Assert.Equal(
            " · left out: FunTuna's settings on memory card 2 are set on the Start-up menu tab",
            CardRules.LeftOut(funTuna, "memory card 2", "BOOT", ["BOOT.ELF"], targetIsRealCard: true));
        Assert.Equal("PS2BBL's settings", CardRules.Lock(CardFacts.OfPs2Slot(1, Snapshot(PlusOplInfo), Folders("boot/config.ini"), []), "boot").Line2);

        // A launcher's settings file CONSOLE_INFO names elsewhere on the card, by a name Loadout doesn't know.
        var other = Snapshot(PlusOplInfo + "launcher=fmcb|mc0:/CONFIGS/LAUNCH.CNF\n", FileOf("mc0:/CONFIGS/LAUNCH.CNF", "CNF_version = 1\r\n"));
        const string otherOff = "A launcher keeps its settings in this folder. The Start-up menu tab changes them.";
        Assert.Equal(new SaveLock(SaveLockKind.OtherTab, "A launcher's settings", otherOff, otherOff), CardRules.Lock(CardFacts.OfPs2Slot(0, other, Folders("CONFIGS/LAUNCH.CNF", Save), []), "CONFIGS"));

        // A file a menu starts from the folder is named first; with an exploit folder, its BOOT stays locked.
        var named = Snapshot(LaunchersInfo("0", "ps2bbl|mc0:/BOOT/CONFIG.INI") + "launch=mc0:/BOOT/BOOT.ELF\nlaunch_by=mc0:/BOOT/CONFIG.INI|mc0:/BOOT/BOOT.ELF\n", FileOf("mc0:/BOOT/CONFIG.INI", "LK_AUTO_E1 = mc0:/BOOT/BOOT.ELF\r\n"));
        Assert.Equal("PS2BBL starts BOOT.ELF from it", CardRules.Lock(CardFacts.OfPs2Slot(0, named, Folders("BOOT/BOOT.ELF|CONFIG.INI"), []), "BOOT").Line2);
        Assert.Equal("FunTuna starts the PS2 from it", CardRules.Lock(CardFacts.OfPs2Slot(1, Snapshot(PlusOplInfo), Folders("BXEXEC-FUNTUNA", "BOOT/BOOT.ELF|FUNTUNA.CNF"), []), "BOOT").Line2);
    }

    /// <summary>On a card image, which has no Start-up menu tab, such a folder is locked.</summary>
    [Theory]
    [MemberData(nameof(ImageKinds))]
    public void AFolderHoldingALaunchersSettingsIsLockedOnACardImage(CardKind kind)
    {
        var ps2bbl = Facts(kind, "BOOT/BOOT.ELF|CONFIG.INI", Save);
        Assert.Equal(new SaveLock(SaveLockKind.Locked, "PS2BBL's settings", "PS2BBL reads its settings from this folder" + Kept, null), CardRules.Lock(ps2bbl, "BOOT"));
        Assert.Equal(" · left out: Loadout never changes a launcher's settings on a card", CardRules.LeftOut(ps2bbl, "PCSX2's Mcd001", "BOOT", ["BOOT.ELF"], targetIsRealCard: false));
        var funTuna = Facts(kind, "BOOT/FUNTUNA.CNF", Save);
        Assert.Equal(new SaveLock(SaveLockKind.Locked, "FunTuna's settings", "FunTuna reads its settings from this folder" + Kept, null), CardRules.Lock(funTuna, "BOOT"));
        Assert.Equal(" · left out: Loadout never changes a launcher's settings on a card", CardRules.LeftOut(funTuna, "PCSX2's Mcd001", "BOOT", ["BOOT.ELF"], targetIsRealCard: false));

        // The exploit's BOOT keeps its line; a BOOT without settings is a folder like any other.
        Assert.Equal("FunTuna starts the PS2 from it", CardRules.Lock(Facts(kind, "BXEXEC-FUNTUNA", "BOOT/FUNTUNA.CNF"), "BOOT").Line2);
        Assert.Equal(SaveLockKind.None, CardRules.Lock(Facts(kind, "BOOT/BOOT.ELF", Save), "BOOT").Kind);
        Assert.Null(CardRules.LeftOut(Facts(kind, "BOOT/BOOT.ELF", Save), "PCSX2's Mcd001", "BOOT", ["BOOT.ELF"], targetIsRealCard: false));
    }

    /// <summary>
    /// On an image with a system-update folder, BOOT is locked as Loadout Bay's guard locks it on a memory
    /// card (guard.c's ancestor_class, CARD_BOOT_FILE), unless a menu on the card names a file in it.
    /// </summary>
    [Theory]
    [MemberData(nameof(ImageKinds))]
    public void OnAnImageWithASystemUpdateItsBootIsLockedAsTheGuardLocksIt(CardKind kind)
    {
        const string reason = "The PS2 can start from this folder.";
        var card = Facts(kind, "BAEXEC-SYSTEM/osdmain.elf", "BOOT/BOOT.ELF", Save);
        Assert.Equal(reason, card.GuardNever["BOOT"]);
        Assert.Equal(new SaveLock(SaveLockKind.Locked, reason, "The PS2 can start from this folder" + Kept, null), CardRules.Lock(card, "BOOT"));
        Assert.Equal(" · left out: it's locked on PCSX2's Mcd001", CardRules.LeftOut(card, "PCSX2's Mcd001", "BOOT", ["BOOT.ELF"], targetIsRealCard: false));

        // Also where the card has no BOOT yet, and for any region's system update.
        Assert.Equal(" · left out: it's locked on PCSX2's Mcd001", CardRules.LeftOut(Facts(kind, "BIEXEC-SYSTEM", Save), "PCSX2's Mcd001", "BOOT", ["BOOT.ELF"], targetIsRealCard: false));
        Assert.Equal(SaveLockKind.None, CardRules.Lock(card, SaveFolder).Kind);

        // Without a system update, BOOT is a folder like any other.
        Assert.Empty(Facts(kind, "BOOT/BOOT.ELF", Save).GuardNever);
        Assert.Equal(SaveLockKind.None, CardRules.Lock(Facts(kind, "BOOT/BOOT.ELF", Save), "BOOT").Kind);

        // A BOOT whose BOOT.ELF the card's own FreeMcBoot menu names stays the menu's.
        var menu = CardFacts.OfImage(
            kind,
            Folders("BAEXEC-SYSTEM/osdmain.elf", "SYS-CONF/FREEMCB.CNF", "BOOT/BOOT.ELF", Save),
            [],
            new Dictionary<string, byte[]> { ["SYS-CONF/FREEMCB.CNF"] = Latin1(MenuText("wLaunchELF|mc?:/BOOT/BOOT.ELF")) },
            multiInstall: false);
        Assert.Equal(new SaveLock(SaveLockKind.OtherTab, "FreeMcBoot's menu starts BOOT.ELF from it", "FreeMcBoot's menu starts BOOT.ELF from this folder.", "FreeMcBoot's menu starts BOOT.ELF from this folder."), CardRules.Lock(menu, "BOOT"));
    }

    /// <summary>
    /// FreeMcBoot starts OPL from either card (mc?:), OPL is on memory card 2, and Loadout Bay is in
    /// OPL's Apps: formatting memory card 2 takes the OPL that way runs through.
    /// </summary>
    [Fact]
    public void AFormatThatTakesTheOplLoadoutBayStartsThroughIsRefused()
    {
        var ps2 = Snapshot(
            LaunchersInfo("0", "fmcb|" + Card1Fmcb),
            FileOf(Card1Fmcb, MenuText("OPL|mc?:/APPS/OPNPS2LD.ELF")),
            FileOf("hdd0:+OPL/conf_opl.cfg", "app_mode=1\r\n")) with
        {
            Apps = [BayInApps()],
            Card2 = true,
        };
        Assert.Equal(
            "Loadout Bay could no longer be started: what starts it is on this card.",
            CardRules.Format(CardFacts.OfPs2Slot(1, ps2, Folders("APPS/OPNPS2LD.ELF", Save), []), ps2, unformatted: false, unlistable: false, pcsx2Running: false).Refusal);
    }

    /// <summary>A memory card in the PS2 is judged only with the PS2's setup.</summary>
    [Fact]
    public void AFormatOfAMemoryCardInThePs2NeedsThePs2sSetup()
    {
        var card = CardFacts.OfPs2Slot(0, Snapshot(PlusOplInfo), Folders(Save), []);
        Assert.Throws<ArgumentException>(() => CardRules.Format(card, null, unformatted: false, unlistable: false, pcsx2Running: false));
        Assert.Throws<ArgumentException>(() => CardRules.Format(card, null, unformatted: true, unlistable: false, pcsx2Running: false));
        Assert.Throws<ArgumentException>(() => CardRules.Format(card with { Slot = null }, Snapshot(PlusOplInfo), unformatted: false, unlistable: false, pcsx2Running: false));
    }

    /// <summary>Whether the target is a memory card in the PS2 is told twice, and must agree.</summary>
    [Fact]
    public void LeftOutRefusesATargetTheTwoArgumentsDisagreeOn()
    {
        Assert.Throws<ArgumentException>(() => CardRules.LeftOut(Facts(CardKind.Pcsx2File, Save), "PCSX2's Mcd001", SaveFolder, ["icon.sys"], targetIsRealCard: true));
        Assert.Throws<ArgumentException>(() => CardRules.LeftOut(CardFacts.OfPs2Slot(0, Snapshot(PlusOplInfo), Folders(Save), []), Card1, SaveFolder, ["icon.sys"], targetIsRealCard: false));
    }

    // "Loadout never formats a card that starts the PS2, and <launcher> is on this one…".
    private static string Starts(string launcher) =>
        "Loadout never formats a card that starts the PS2, and " + launcher + " is on this one. To clear its saves, select them and choose Delete….";

    private static FormatVerdict Format(CardFacts card) => CardRules.Format(card, null, unformatted: false, unlistable: false, pcsx2Running: false);

    private static void AssertLocked(CardFacts card, string folder, string line2, string reason) =>
        Assert.Equal(new SaveLock(SaveLockKind.Locked, line2, reason + Kept, null), CardRules.Lock(card, folder));

    private static CardFacts Facts(CardKind kind, params string[] folders) => Facts(kind, multiInstall: false, folders);

    // A card of that kind with these top folders and nothing at its root: memory card 1 of a PS2 with no launcher's file,
    // or a card image, with its launchers' settings files as empty files.
    private static CardFacts Facts(CardKind kind, bool multiInstall, params string[] folders)
    {
        var top = Folders(folders);
        if (kind == CardKind.Ps2Slot)
        {
            return CardFacts.OfPs2Slot(0, Snapshot(PlusOplInfo), top, []);
        }

        var files = CardFacts.LauncherFilesOn(top, []).ToDictionary(path => path, _ => Array.Empty<byte>());
        return CardFacts.OfImage(kind, top, [], files, multiInstall);
    }

    // Top folders, each "FOLDER" or "FOLDER/file|file", in order.
    private static Dictionary<string, IReadOnlyList<string>> Folders(params string[] folders) =>
        folders.ToDictionary(
            folder => folder.Split('/')[0],
            folder => (IReadOnlyList<string>)(folder.Contains('/', StringComparison.Ordinal) ? folder[(folder.IndexOf('/', StringComparison.Ordinal) + 1)..].Split('|') : []),
            StringComparer.Ordinal);
}
