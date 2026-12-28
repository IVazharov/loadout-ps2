using System.Text;
using Loadout.Bay;
using Loadout.Files;
using Loadout.Persistence;
using Loadout.Setup;

namespace Loadout.Apps;

public sealed class LauncherConfigsTests
{
    private const string BayPath = "hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf";

    private const string BayFolder = "hdd0:+OPL/APPS/Loadout-Bay";

    private const string FreeHdb = "hdd0:__sysconf/FMCB/FREEHDB.CNF";

    private const string CardFmcb = "mc0:/SYS-CONF/FREEMCB.CNF";

    private const string CardPs2bbl = "mc0:/SYS-CONF/PS2BBL.INI";

    private const string HddPs2bbl = "hdd0:__sysconf/PS2BBL/CONFIG.INI";

    private const string CardFuntuna = "mc0:/BOOT/FUNTUNA.CNF";

    private const string Fmcb =
        "CNF_version = 1\r\n" +
        "name_OSDSYS_ITEM_1 = Open PS2 Loader\r\n" +
        "path1_OSDSYS_ITEM_1 = hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF\r\n" +
        "arg_OSDSYS_ITEM_1 = -x\r\n" +
        "name_OSDSYS_ITEM_2 = Browser\r\n" +
        "path1_OSDSYS_ITEM_2 = mc?:/BOOT/BOOT.ELF\r\n" +
        "path2_OSDSYS_ITEM_2 = mass:/APPS/BROWSER.ELF\r\n" +
        "name_OSDSYS_ITEM_3 = PS2 Disc\r\n" +
        "path1_OSDSYS_ITEM_3 = cdrom\r\n" +
        "name_OSDSYS_ITEM_4 = Reset\r\n" +
        "path1_OSDSYS_ITEM_4 = rom0:OSDSYS\r\n";

    // The PS2BBL sample: LF line endings, L2 free, and no path on the hard disk.
    private static string Ps2bblSample() =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Apps", "LauncherFixtures", "PS2BBL.INI"), Encoding.Latin1);

    private static BayConsoleInfo Console(string launchers) => BayConsoleInfo.Parse(
        "romver=0160EC20020319\nhdd_boot=unknown\nopl_partition=+OPL\nopl_free=66756608\napa_jail=0\n" + launchers);

    private static FakeLoadoutBay BayWith(string launchers, Dictionary<string, string> files, bool bayOnDisk = true, string extra = "")
    {
        var bay = new FakeLoadoutBay
        {
            ConsoleInfo = "romver=0160EC20020319\nhdd_boot=unknown\nopl_partition=+OPL\nopl_free=66756608\napa_jail=0\n" + launchers + extra,
        };
        bay.PathFolders.UnionWith(["hdd0:+OPL", "hdd0:+OPL/APPS", "hdd0:__sysconf", "hdd0:__sysconf/FMCB", "mc0:/SYS-CONF", "mc0:/BOOT", "mc1:/SYS-CONF", "mass0:"]);
        if (bayOnDisk)
        {
            bay.PathFolders.Add(BayFolder);
            bay.PathFiles[BayFolder + "/loadout-bay.elf"] = AppFixtures.Elf(4000, 1);
        }

        foreach (var (path, text) in files)
        {
            SetupScenes.WithFile(bay, path, Encoding.Latin1.GetBytes(text));
        }

        // As the real guard: a launcher's settings file is Confirm.
        bay.Guard = (path, confirmed) => path.EndsWith(".CNF", StringComparison.Ordinal) && !confirmed
            ? (BayWire.StatusCancelled, "A launcher starts from this file.")
            : (0, string.Empty);
        return bay;
    }

    [Fact]
    public void TheBaysPathIsInLauncherFormAtTheRootOfAPlusPartitionOrInOplsFolder()
    {
        Assert.Equal(BayPath, LauncherConfigs.BayEntryPath(Console(string.Empty)));
        Assert.Equal(
            "hdd0:PP.OPL:pfs:/OPL/APPS/Loadout-Bay/loadout-bay.elf",
            LauncherConfigs.BayEntryPath(BayConsoleInfo.Parse("opl_partition=PP.OPL\n")));
        Assert.Null(LauncherConfigs.BayEntryPath(BayConsoleInfo.Parse("romver=x\n")));
    }

    [Fact]
    public void AnFmcbMenuGetsTheNextFreeItemAndEveryOtherByteStays()
    {
        var added = LauncherConfigs.AddBayEntry("fmcb", CardFmcb, Fmcb, BayPath);

        Assert.NotNull(added);
        Assert.Equal("Loadout Bay in the menu", added.Value.Where);
        Assert.Equal(
            Fmcb + "name_OSDSYS_ITEM_5 = Loadout Bay\r\npath1_OSDSYS_ITEM_5 = " + BayPath + "\r\n",
            added.Value.Text);
        Assert.False(LauncherConfigs.HasBayEntry("fmcb", Fmcb, BayPath));
        Assert.True(LauncherConfigs.HasBayEntry("fmcb", added.Value.Text, BayPath));
    }

    [Fact]
    public void TheItemTakesTheNumberAfterTheOthersAndAFileWithoutAFinalNewlineGetsOne()
    {
        // As PS2 Setup's Add item… numbers it (MenuFile.NewNumber): a gap stays a gap, the new item comes last.
        const string text = "name_OSDSYS_ITEM_1 = A\npath1_OSDSYS_ITEM_1 = cdrom\npath1_OSDSYS_ITEM_3 = rom0:OSDSYS";

        var added = LauncherConfigs.AddBayEntry("fmcb", FreeHdb, text, BayPath);

        Assert.Equal(text + "\nname_OSDSYS_ITEM_4 = Loadout Bay\npath1_OSDSYS_ITEM_4 = " + BayPath + "\n", added!.Value.Text);
    }

    [Fact]
    public void AnEntryThatIsThereAlreadyIsFoundAndNothingIsAdded()
    {
        var text = Fmcb + "name_OSDSYS_ITEM_5 = My Bay\r\npath2_OSDSYS_ITEM_5 = " + BayPath.Replace("hdd0:", "HDD0:", StringComparison.Ordinal) + "\r\n";

        Assert.True(LauncherConfigs.HasBayEntry("fmcb", text, BayPath));
        Assert.Null(LauncherConfigs.AddBayEntry("fmcb", CardFmcb, text, BayPath));
    }

    [Fact]
    public void Ps2bblBindsTheFirstFreeKeyOfTheList()
    {
        var sample = Ps2bblSample();

        var added = LauncherConfigs.AddBayEntry("ps2bbl", HddPs2bbl, sample, BayPath);

        Assert.NotNull(added);
        Assert.Equal("hold L2 while the PS2 starts", added.Value.Where);
        Assert.Equal(sample + "LK_L2_E1 = " + BayPath + "\n", added.Value.Text);
        Assert.True(LauncherConfigs.HasBayEntry("ps2bbl", added.Value.Text, BayPath));
        Assert.False(LauncherConfigs.HasBayEntry("ps2bbl", sample, BayPath));

        var next = LauncherConfigs.AddBayEntry("ps2bbl", HddPs2bbl, "LK_L2_E1 = mc?:/A.ELF\r\nLK_R2_E1 = mc?:/B.ELF\r\n", BayPath);
        Assert.Equal("LK_L2_E1 = mc?:/A.ELF\r\nLK_R2_E1 = mc?:/B.ELF\r\nLK_L1_E1 = " + BayPath + "\r\n", next!.Value.Text);
        Assert.Equal("hold L1 while the PS2 starts", next.Value.Where);
    }

    [Fact]
    public void Ps2bblWithEveryKeyTakenGetsNoEntry()
    {
        const string text = "LK_L2_E1 = a\nLK_R2_E1 = b\nLK_L1_E1 = c\nLK_L3_E1 = d\nLK_R3_E1 = e\n";

        Assert.Null(LauncherConfigs.AddBayEntry("ps2bbl", HddPs2bbl, text, BayPath));
    }

    [Fact]
    public void AConfigOnACardGetsAnEntryOnlyWhenItAlreadyNamesAPathOnTheHardDisk()
    {
        Assert.NotNull(LauncherConfigs.AddBayEntry("fmcb", CardFmcb, Fmcb, BayPath));
        Assert.Null(LauncherConfigs.AddBayEntry("ps2bbl", CardPs2bbl, Ps2bblSample(), BayPath));
        Assert.Null(LauncherConfigs.AddBayEntry("fmcb", CardFmcb, "name_OSDSYS_ITEM_1 = A\npath1_OSDSYS_ITEM_1 = mc?:/A.ELF\n", BayPath));
        Assert.NotNull(LauncherConfigs.AddBayEntry("fmcb", FreeHdb, "name_OSDSYS_ITEM_1 = A\npath1_OSDSYS_ITEM_1 = mc?:/A.ELF\n", BayPath));
    }

    [Fact]
    public void OsdmbrAndFuntunaGetNoEntry()
    {
        Assert.Null(LauncherConfigs.AddBayEntry("osdmbr", "hdd0:__sysconf/osdmenu/OSDMBR.CNF", "boot_auto = hdd0:+OPL\n", BayPath));
        Assert.Null(LauncherConfigs.AddBayEntry("funtuna", CardFuntuna, "x = hdd0:y\n", BayPath));
        Assert.False(LauncherConfigs.HasBayEntry("osdmbr", "x = " + BayPath, BayPath));
    }

    // FunTuna's own default settings (Funtuna-Fork's installer, BOOT/FUNTUNA.CNF): items 1, 3 and 97 to 100.
    private const string Funtuna =
        "# Funtuna Config file\n" +
        "LK_Auto_E1 = mc?:/BOOT/AUTOBOOT.ELF\n" +
        "hacked_OSDSYS = 1\n" +
        "name_OSDSYS_ITEM_1 = uLaunchELF\n" +
        "path1_OSDSYS_ITEM_1 = mass:/FUNTUNA/ULE.ELF\n" +
        "name_OSDSYS_ITEM_3 = Open PS2 Loader\n" +
        "path1_OSDSYS_ITEM_3 = mass:/FUNTUNA/OPNPS2LD.ELF\n" +
        "name_OSDSYS_ITEM_97 = Launch disc\n" +
        "path1_OSDSYS_ITEM_97 = FASTBOOT\n" +
        "name_OSDSYS_ITEM_100 = Power Off console\n" +
        "path1_OSDSYS_ITEM_100 = mass:/FUNTUNA/POWEROFF.ELF\n";

    [Fact]
    public void FuntunasMenuIsFreeMcBoot18sAndNeverStartsAProgramOnTheHardDisk()
    {
        // A menu by FreeMcBoot 1.8's rules, items 1 to 100: the item after the others, above item 100 at the bottom.
        var added = LauncherConfigs.AddBayEntry("funtuna", CardFuntuna, Funtuna, "mass:/APPS/X.ELF");
        Assert.Equal(Funtuna + "name_OSDSYS_ITEM_98 = Loadout Bay\npath1_OSDSYS_ITEM_98 = mass:/APPS/X.ELF\n", added!.Value.Text);
        Assert.Equal("Loadout Bay in the menu", added.Value.Where);
        var full = string.Concat(Enumerable.Range(1, 100).Select(n => "path1_OSDSYS_ITEM_" + n + " = mass:/A" + n + ".ELF\n"));
        Assert.Null(LauncherConfigs.AddBayEntry("funtuna", CardFuntuna, full, "mass:/APPS/X.ELF"));
        Assert.True(LauncherConfigs.HasBayEntry("funtuna", added.Value.Text, "mass:/APPS/X.ELF"));

        // FunTuna has no hard disk driver: Loadout Bay on the hard disk never goes in its menu, even when the file names
        // the hard disk, and an item naming it there doesn't start it.
        Assert.Null(LauncherConfigs.AddBayEntry("funtuna", CardFuntuna, Funtuna + "path1_OSDSYS_ITEM_4 = hdd0:+OPL:pfs:/A.ELF\n", BayPath));
        Assert.False(LauncherConfigs.HasBayEntry("funtuna", "path1_OSDSYS_ITEM_2 = " + BayPath + "\n", BayPath));
    }

    [Fact]
    public async Task AFuntunaConsoleIsReadAsAMenuThatCantStartLoadoutBay()
    {
        const string card = "mc0:/BOOT/FUNTUNA.CNF";
        const string hdb = "hdd0:__sysconf/FMCB/FREEHDB.CNF";
        using var bay = BayWith("launcher=funtuna|" + card + "\nlauncher=fmcb|" + hdb + "\n", new() { [card] = Funtuna, [hdb] = Fmcb });
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var info = await client.GetConsoleInfoAsync();

        var plan = await LauncherConfigs.PlanAsync(client, info, CancellationToken.None);

        Assert.Equal(BayEntryState.CanAdd, plan.State);
        Assert.Equal(["FunTuna", "Free HDBoot"], plan.Spots.Select(spot => spot.Launcher));
        var funtuna = plan.Spots[0];
        Assert.True(funtuna.IsMenu);
        Assert.Equal("FunTuna can't start programs from the hard disk, so its menu can't start Loadout Bay.", funtuna.Problem);
        Assert.False(funtuna.Blocks);
        Assert.Equal(hdb, Assert.Single(plan.Missing).ConfigPath);

        var result = await LauncherConfigs.AddAsync(client, info, CancellationToken.None);
        Assert.Equal(hdb, Assert.Single(result.Files).ConfigPath);
        Assert.Equal(Funtuna, Encoding.Latin1.GetString(bay.PathFiles[card]));
    }

    [Theory]
    [InlineData("mass0:/FREEHDB.CNF", "hdd0:__sysconf/FMCB/FREEHDB.CNF")]
    [InlineData("hdd0:__sysconf/FMCB/FREEHDB.CNF", "mc0:/SYS-CONF/FREEHDB.CNF")]
    [InlineData("mc0:/SYS-CONF/FREEHDB.CNF", "mc1:/SYS-CONF/FREEHDB.CNF")]
    public void FreeHdbootReadsTheFirstOfItsFilesItFinds(string first, string shadowed)
    {
        // Its default file's and R3CONFIGURATOR's order: the stick, the hard disk, memory card 1, then memory card 2.
        var info = Console("launcher=fmcb|" + shadowed + "\nlauncher=fmcb|" + first + "\nlauncher=fmcb|mc0:/SYS-CONF/FREEMCB.CNF\n");

        Assert.True(LauncherConfigs.IsRead(info, new BayLauncher("fmcb", first)));
        Assert.False(LauncherConfigs.IsRead(info, new BayLauncher("fmcb", shadowed)));
        Assert.True(LauncherConfigs.IsRead(info, new BayLauncher("fmcb", "mc0:/SYS-CONF/FREEMCB.CNF")));
        Assert.Equal("Free HDBoot", LauncherConfigs.LauncherName("fmcb", first));
    }

    [Theory]
    [InlineData("mc1:/PS2BBL/CONFIG.INI\nlauncher=ps2bbl|mc1:/SYS-CONF/PS2BBL.INI", "mc1:/PS2BBL/CONFIG.INI", true)]
    [InlineData("mc1:/PS2BBL/CONFIG.INI\nlauncher=ps2bbl|mc1:/SYS-CONF/PS2BBL.INI", "mc1:/SYS-CONF/PS2BBL.INI", true)]
    [InlineData("mc0:/PS2BBL/CONFIG.INI\nlauncher=ps2bbl|mc1:/SYS-CONF/PS2BBL.INI", "mc0:/PS2BBL/CONFIG.INI", false)]
    [InlineData("mc0:/PS2BBL/CONFIG.INI\nlauncher=ps2bbl|mc0:/SYS-CONF/PS2BBL.INI", "mc0:/PS2BBL/CONFIG.INI", true)]
    [InlineData("mc1:/PS2BBL/CONFIG.INI\nlauncher=ps2bbl|mass0:/PS2BBL/CONFIG.INI", "mc1:/PS2BBL/CONFIG.INI", false)]
    [InlineData("mc1:/PS2BBL/CONFIG.INI\nlauncher=ps2bbl|mc0:/PS2BBL/CONFIG.INI", "mc1:/PS2BBL/CONFIG.INI", true)]
    public void Ps2bbl120sCardFileRanksWithThatCardsSysConfFile(string launchers, string path, bool read)
    {
        // PS2BBL 1.2.0 reads mc1:/PS2BBL/CONFIG.INI, then mc0's, where later builds read SYS-CONF/PS2BBL.INI: which
        // build a card has decides, so both count.
        var info = Console("launcher=ps2bbl|" + launchers + "\n");

        Assert.Equal(read, LauncherConfigs.IsRead(info, new BayLauncher("ps2bbl", path)));
    }

    [Fact]
    public async Task TheEntryIsAddedOnTheConsoleWithAYesAndTheOldFileKeptAsBak()
    {
        using var bay = BayWith("launcher=fmcb|" + FreeHdb + "\n", new() { [FreeHdb] = Fmcb });
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var info = await client.GetConsoleInfoAsync();

        Assert.False(await LauncherConfigs.HasEntryAsync(client, info, CancellationToken.None));
        var result = await LauncherConfigs.AddAsync(client, info, CancellationToken.None);

        Assert.True(result.Added);
        var one = Assert.Single(result.Files);
        Assert.Equal("Loadout Bay in the menu", one.Where);
        Assert.Equal("Free HDBoot", one.Launcher);
        Assert.Equal(FreeHdb, one.ConfigPath);
        Assert.Equal(Fmcb, Encoding.Latin1.GetString(bay.PathFiles[FreeHdb + ".bak"]));
        Assert.Equal(
            Fmcb + "name_OSDSYS_ITEM_5 = Loadout Bay\r\npath1_OSDSYS_ITEM_5 = " + BayPath + "\r\n",
            Encoding.Latin1.GetString(bay.PathFiles[FreeHdb]));
        Assert.True(await LauncherConfigs.HasEntryAsync(client, info, CancellationToken.None));

        var again = await LauncherConfigs.AddAsync(client, info, CancellationToken.None);
        Assert.False(again.Added);
        Assert.True(again.AlreadyThere);
        Assert.Equal("Loadout Bay in the menu", Assert.Single(again.Files).Where);
        Assert.Equal("Free HDBoot", again.Files[0].Launcher);
    }

    // OPL uses +OPL2 now, and the menu was left as it is: its item starts the Loadout Bay in +OPL, which is there still. That is an item for Loadout Bay, so no
    // second one is offered or written. Once that file is gone, or its partition, the item starts nothing, and the new one's is missing.
    [Theory]
    [InlineData("there", true)]
    [InlineData("its file is gone", false)]
    [InlineData("its partition doesn't open", false)]
    [InlineData("OPL never left it", false)]
    public async Task AnItemThatStartsTheOneInAPartitionOplLeftCounts(string what, bool counts)
    {
        var text = Fmcb + "name_OSDSYS_ITEM_5 = Loadout Bay\r\npath1_OSDSYS_ITEM_5 = " + BayPath + "\r\n";
        using var bay = BayWith("launcher=fmcb|" + FreeHdb + "\n", new() { [FreeHdb] = text });
        bay.ConsoleInfo = bay.ConsoleInfo.Replace("opl_partition=+OPL\n", "opl_partition=+OPL2\n", StringComparison.Ordinal) + (what == "OPL never left it" ? string.Empty : "opl_left=+OPL|2026-12-25\n");
        bay.PathFolders.UnionWith(["hdd0:+OPL2", "hdd0:+OPL2/APPS", "hdd0:+OPL2/APPS/Loadout-Bay"]);
        bay.PathFiles["hdd0:+OPL2/APPS/Loadout-Bay/loadout-bay.elf"] = AppFixtures.Elf(4000, 1);
        if (what == "its file is gone")
        {
            bay.PathFiles.Remove(BayFolder + "/loadout-bay.elf");
        }

        if (what == "its partition doesn't open")
        {
            bay.PathListStatus = path => path.StartsWith("hdd0:+OPL/", StringComparison.Ordinal) ? BayWire.StatusIo : 0;
        }

        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var info = await client.GetConsoleInfoAsync();

        var plan = await LauncherConfigs.PlanAsync(client, info, CancellationToken.None);
        var has = await LauncherConfigs.HasEntryAsync(client, info, CancellationToken.None);
        var result = await LauncherConfigs.AddAsync(client, info, CancellationToken.None);

        var spot = Assert.Single(plan.Spots);
        Assert.Equal((counts ? BayEntryState.InMenu : BayEntryState.CanAdd, counts, counts ? "+OPL" : null), (plan.State, spot.HasEntry, spot.From));
        Assert.Equal((counts, counts, !counts), (has, result.AlreadyThere, result.Added));
        Assert.Equal(counts ? text : text + "name_OSDSYS_ITEM_6 = Loadout Bay\r\npath1_OSDSYS_ITEM_6 = " + BayPath.Replace("+OPL:", "+OPL2:", StringComparison.Ordinal) + "\r\n", Encoding.Latin1.GetString(bay.PathFiles[FreeHdb]));

        // Then it is there either way, once.
        var after = await LauncherConfigs.PlanAsync(client, info, CancellationToken.None);
        Assert.Equal((BayEntryState.InMenu, counts ? "+OPL" : null), (after.State, Assert.Single(after.Spots).From));
    }

    [Fact]
    public async Task ACardLauncherThatNamesAHardDiskPathGetsTheEntryAndOneThatDoesNotIsLeftAlone()
    {
        const string card = "mc0:/SYS-CONF/FREEMCB.CNF";
        using var bay = BayWith(
            "launcher=fmcb|" + card + "\n",
            new() { [card] = "name_OSDSYS_ITEM_1 = OPL\npath1_OSDSYS_ITEM_1 = hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF\n" });
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var info = await client.GetConsoleInfoAsync();

        var result = await LauncherConfigs.AddAsync(client, info, CancellationToken.None);
        Assert.True(result.Added);
        Assert.Contains("name_OSDSYS_ITEM_2 = Loadout Bay\n", Encoding.Latin1.GetString(bay.PathFiles[card]), StringComparison.Ordinal);

        var plainText = "name_OSDSYS_ITEM_1 = B\npath1_OSDSYS_ITEM_1 = mc?:/BOOT/BOOT.ELF\n";
        bay.PathFiles[card] = Encoding.Latin1.GetBytes(plainText);
        var plain = await LauncherConfigs.AddAsync(client, info, CancellationToken.None);
        Assert.False(plain.Added);
        Assert.Contains("hard disk", plain.Reason, StringComparison.Ordinal);
        Assert.Equal(plainText, Encoding.Latin1.GetString(bay.PathFiles[card]));
    }

    [Fact]
    public async Task WithoutALoadoutBayOnTheHardDiskUnparsedSettingsOrNoUsableConfigNothingIsAddedAndTheReasonSaysWhy()
    {
        using var noBay = BayWith("launcher=fmcb|" + FreeHdb + "\n", new() { [FreeHdb] = Fmcb }, bayOnDisk: false);
        using var c1 = await LoadoutBayClient.ConnectAsync("127.0.0.1", noBay.Port);
        var r1 = await LauncherConfigs.AddAsync(c1, await c1.GetConsoleInfoAsync(), CancellationToken.None);
        Assert.False(r1.Added);
        Assert.Contains("isn't on the PS2's hard disk", r1.Reason, StringComparison.Ordinal);
        Assert.Equal(Fmcb, Encoding.Latin1.GetString(noBay.PathFiles[FreeHdb]));

        using var unparsed = BayWith("launcher=fmcb|" + FreeHdb + "\n", new() { [FreeHdb] = Fmcb }, extra: "config_unparsed=1\n");
        using var c2 = await LoadoutBayClient.ConnectAsync("127.0.0.1", unparsed.Port);
        var r2 = await LauncherConfigs.AddAsync(c2, await c2.GetConsoleInfoAsync(), CancellationToken.None);
        Assert.False(r2.Added);
        Assert.Contains("couldn't read", r2.Reason, StringComparison.Ordinal);

        using var none = BayWith("launcher=osdmbr|hdd0:__sysconf/OSDMBR.CNF\n", new());
        using var c3 = await LoadoutBayClient.ConnectAsync("127.0.0.1", none.Port);
        var r3 = await LauncherConfigs.AddAsync(c3, await c3.GetConsoleInfoAsync(), CancellationToken.None);
        Assert.False(r3.Added);
        Assert.Contains("no launcher menu", r3.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AGuardThatNeverAllowsTheConfigGivesItsReasonAndChangesNothing()
    {
        const string card = "mc0:/SYS-CONF/FREEMCB.CNF";
        using var bay = BayWith("launcher=fmcb|" + card + "\n", new() { [card] = "path1_OSDSYS_ITEM_1 = hdd0:+OPL:pfs:/A.ELF\n" });
        bay.Guard = (_, _) => (BayWire.StatusAccessDenied, "This memory card starts several installs, so its settings are read only.");
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var info = await client.GetConsoleInfoAsync();

        var result = await LauncherConfigs.AddAsync(client, info, CancellationToken.None);

        Assert.False(result.Added);
        Assert.Contains("several installs", result.Reason, StringComparison.Ordinal);
        Assert.Equal("path1_OSDSYS_ITEM_1 = hdd0:+OPL:pfs:/A.ELF\n", Encoding.Latin1.GetString(bay.PathFiles[card]));
    }

    [Fact]
    public void AButtonWithAnyOfItsStartsTakenIsNotFree()
    {
        const string text = "LK_L2_E2 = mc?:/A.ELF\nLK_R2_e3 = mc?:/B.ELF\nLK_AUTO_E1 = hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF\n";

        var added = LauncherConfigs.AddBayEntry("ps2bbl", CardPs2bbl, text, BayPath);

        Assert.Equal(text + "LK_L1_E1 = " + BayPath + "\n", added!.Value.Text);
        Assert.Equal("hold L1 while the PS2 starts", added.Value.Where);
    }

    private const string Ps2bblHdd = "LK_AUTO_E1 = hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF\n";

    [Fact]
    public async Task Ps2bblIsAddedToTheBootFileAndTheFirstFileAfterItAndALowerFileIsNeverWritten()
    {
        const string boot = "mc0:/BOOT/CONFIG.INI";
        const string next = "mc1:/SYS-CONF/PS2BBL.INI";
        const string lower = "mc0:/SYS-CONF/PS2BBL.INI";
        using var bay = BayWith(
            "launcher=ps2bbl|" + lower + "\nlauncher=ps2bbl|" + next + "\nlauncher=ps2bbl|" + boot + "\n",
            new() { [boot] = Ps2bblHdd, [next] = Ps2bblHdd, [lower] = Ps2bblHdd });
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var info = await client.GetConsoleInfoAsync();

        var result = await LauncherConfigs.AddAsync(client, info, CancellationToken.None);

        Assert.True(result.Added);
        Assert.Equal([next, boot], result.Files.Select(file => file.ConfigPath));
        Assert.All(result.Files, file => Assert.Equal(("PS2BBL", "hold L2 while the PS2 starts"), (file.Launcher, file.Where)));
        Assert.Equal(Ps2bblHdd + "LK_L2_E1 = " + BayPath + "\n", Encoding.Latin1.GetString(bay.PathFiles[boot]));
        Assert.Equal(Ps2bblHdd + "LK_L2_E1 = " + BayPath + "\n", Encoding.Latin1.GetString(bay.PathFiles[next]));
        Assert.Equal(Ps2bblHdd, Encoding.Latin1.GetString(bay.PathFiles[lower]));
        Assert.DoesNotContain(lower + ".bak", bay.PathFiles.Keys);
        Assert.True(await LauncherConfigs.HasEntryAsync(client, info, CancellationToken.None));

        bay.PathFiles[boot] = Encoding.Latin1.GetBytes(Ps2bblHdd);
        Assert.False(await LauncherConfigs.HasEntryAsync(client, info, CancellationToken.None));
    }

    [Fact]
    public async Task AnEntryOnlyInAShadowedFileDoesNotCountAndEntriesInTheFilesThatAreReadDo()
    {
        const string boot = "mc0:/BOOT/CONFIG.INI";
        const string next = "mc1:/SYS-CONF/PS2BBL.INI";
        const string lower = "mc0:/SYS-CONF/PS2BBL.INI";
        using var bay = BayWith(
            "launcher=ps2bbl|" + boot + "\nlauncher=ps2bbl|" + next + "\nlauncher=ps2bbl|" + lower + "\n",
            new() { [boot] = Ps2bblHdd, [next] = Ps2bblHdd, [lower] = Ps2bblHdd + "LK_L2_E1 = " + BayPath + "\n" });
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var info = await client.GetConsoleInfoAsync();

        Assert.False(await LauncherConfigs.HasEntryAsync(client, info, CancellationToken.None));

        bay.PathFiles[boot] = Encoding.Latin1.GetBytes(Ps2bblHdd + "LK_R2_E1 = " + BayPath + "\n");
        Assert.False(await LauncherConfigs.HasEntryAsync(client, info, CancellationToken.None));
        bay.PathFiles[next] = Encoding.Latin1.GetBytes(Ps2bblHdd + "LK_L2_E1 = " + BayPath + "\n");
        Assert.True(await LauncherConfigs.HasEntryAsync(client, info, CancellationToken.None));
        var again = await LauncherConfigs.AddAsync(client, info, CancellationToken.None);
        Assert.True(again.AlreadyThere);
        Assert.Equal([boot, next], again.Files.Select(file => file.ConfigPath));
        Assert.Equal(["hold R2 while the PS2 starts", "hold L2 while the PS2 starts"], again.Files.Select(file => file.Where));
    }

    [Fact]
    public async Task FreeMcBootOnTheStickAndOnACardAreBothWrittenAndHasEntryNeedsBoth()
    {
        const string stick = "mass0:/FREEMCB.CNF";
        const string card = "mc0:/SYS-CONF/FREEMCB.CNF";
        const string text = "name_OSDSYS_ITEM_1 = OPL\npath1_OSDSYS_ITEM_1 = hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF\n";
        using var bay = BayWith("launcher=fmcb|" + stick + "\nlauncher=fmcb|" + card + "\n", new() { [stick] = text, [card] = text });
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var info = await client.GetConsoleInfoAsync();

        var result = await LauncherConfigs.AddAsync(client, info, CancellationToken.None);

        Assert.True(result.Added);
        Assert.Equal([stick, card], result.Files.Select(file => file.ConfigPath));
        Assert.All(result.Files, file => Assert.Equal(("FreeMcBoot", "Loadout Bay in the menu", true), (file.Launcher, file.Where, file.Added)));
        Assert.True(await LauncherConfigs.HasEntryAsync(client, info, CancellationToken.None));

        bay.PathFiles[card] = Encoding.Latin1.GetBytes(text);
        Assert.False(await LauncherConfigs.HasEntryAsync(client, info, CancellationToken.None));
    }

    [Fact]
    public async Task FreeHdbootAndAFreeMcBootCardEachGetTheirOwnEntryNamedAfterTheLauncher()
    {
        const string card = "mc0:/SYS-CONF/FREEMCB.CNF";
        const string text = "name_OSDSYS_ITEM_1 = OPL\npath1_OSDSYS_ITEM_1 = hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF\n";
        using var bay = BayWith("launcher=fmcb|" + FreeHdb + "\nlauncher=fmcb|" + card + "\n", new() { [FreeHdb] = text, [card] = text });
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var info = await client.GetConsoleInfoAsync();

        var result = await LauncherConfigs.AddAsync(client, info, CancellationToken.None);

        Assert.Equal([("Free HDBoot", FreeHdb), ("FreeMcBoot", card)], result.Files.Select(file => (file.Launcher, file.ConfigPath)));
        Assert.Contains(BayPath, Encoding.Latin1.GetString(bay.PathFiles[FreeHdb]), StringComparison.Ordinal);
        Assert.Contains(BayPath, Encoding.Latin1.GetString(bay.PathFiles[card]), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("fmcb", "hdd0:__sysconf/FMCB/FREEHDB.CNF", "Free HDBoot", "FREEHDB.CNF", "on the hard disk")]
    [InlineData("fmcb", "hdd0:__sysconf/osdmenu/OSDMENU.CNF", "HOSDMenu", "OSDMENU.CNF", "on the hard disk")]
    [InlineData("ps2bbl", "hdd0:__sysconf/PS2BBL/CONFIG.INI", "PS2BBL", "CONFIG.INI", "on the hard disk")]
    [InlineData("fmcb", "mc0:/SYS-CONF/FREEMCB.CNF", "FreeMcBoot", "FREEMCB.CNF", "on memory card 1")]
    [InlineData("fmcb", "mc1:/SYS-CONF/OSDMENU.CNF", "OSDMenu", "OSDMENU.CNF", "on memory card 2")]
    [InlineData("ps2bbl", "mc1:/SYS-CONF/PS2BBL.INI", "PS2BBL", "PS2BBL.INI", "on memory card 2")]
    [InlineData("ps2bbl", "mc0:/BOOT/CONFIG.INI", "PS2BBL", "CONFIG.INI", "on memory card 1")]
    [InlineData("fmcb", "mass0:/FREEMCB.CNF", "FreeMcBoot", "FREEMCB.CNF", "on the USB stick")]
    [InlineData("ps2bbl", "mass0:/PS2BBL/CONFIG.INI", "PS2BBL", "CONFIG.INI", "on the USB stick")]
    [InlineData("osdmbr", "hdd0:__sysconf/osdmenu/OSDMBR.CNF", "OSDMenu", "OSDMBR.CNF", "on the hard disk")]
    [InlineData("funtuna", "mc1:/BOOT/FUNTUNA.CNF", "FunTuna", "FUNTUNA.CNF", "on memory card 2")]
    public void ALauncherIsNamedByItsSettingsFileAndWhereThatIs(string kind, string path, string name, string file, string place)
    {
        var launcher = new AppLauncher(kind, path, true);

        Assert.Equal(name, launcher.Name);
        Assert.Equal(file, launcher.FileName);
        Assert.Equal(place, launcher.Place);
        Assert.Equal(name, LauncherConfigs.LauncherName(kind, path));
    }

    [Theory]
    [InlineData("mc0:/SYS-CONF/FREEMCB.CNF", "on memory card 1")]
    [InlineData("mc1:/SYS-CONF/FREEMCB.CNF", "on memory card 2")]
    [InlineData("mc?:/BOOT/BOOT.ELF", "on either memory card")]
    [InlineData("mmce?:/BOOT/BOOT.ELF", "on a memory card emulator's SD card")]
    [InlineData("mmce0:/APPS/x.elf", "on a memory card emulator's SD card")]
    [InlineData("ata:/x.elf", "on the hard disk's exFAT part")]
    [InlineData("ata0:/x.elf", "on the hard disk's exFAT part")]
    [InlineData("ata?:/x.elf", "on the hard disk's exFAT part")]
    [InlineData("mx4sio:/x.elf", "on the SD card in slot 2")]
    [InlineData("massX:/x.elf", "on the SD card in slot 2")]
    [InlineData("mass:/x.elf", "on the USB stick")]
    [InlineData("mass0:/x", "on the USB stick")]
    [InlineData("usb:/x.elf", "on the USB stick")]
    [InlineData("usb0:/x.elf", "on the USB stick")]
    [InlineData("usb?:/x.elf", "on the USB stick")]
    [InlineData("xfrom:/x.elf", "in the PSX's own memory")]
    [InlineData("hdd1:x", "on the second hard disk")]
    [InlineData("hdd0:+OPL/x", "on the hard disk")]
    public void PlaceNamesEachDeviceAsThePs2LabelsIt(string path, string place)
    {
        Assert.Equal(place, LauncherConfigs.Place(path));
    }

    [Fact]
    public void OsdMenuOnTheHardDiskIsHosdMenu()
    {
        Assert.Equal("HOSDMenu", LauncherConfigs.LauncherName("fmcb", "hdd0:__sysconf/osdmenu/OSDMENU.CNF"));
        Assert.Equal("OSDMenu", LauncherConfigs.LauncherName("fmcb", "mc0:/SYS-CONF/OSDMENU.CNF"));
    }

    [Fact]
    public void ALauncherLoadoutDoesntKnowHasNoName()
    {
        Assert.Null(new AppLauncher("launcher", string.Empty, true).Name);
        Assert.Null(LauncherConfigs.LauncherName("fmcb", "hdd0:__sysconf/FMCB/OTHER.CNF"));
    }

    [Fact]
    public async Task ThePlanTellsEachFileTheLaunchersReadWithItsEntryOrWhatWouldBeAddedAndWritesNothing()
    {
        const string card = "mc1:/SYS-CONF/FREEMCB.CNF";
        const string cardText = "name_OSDSYS_ITEM_1 = OPL\npath1_OSDSYS_ITEM_1 = hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF\n";
        using var bay = BayWith("launcher=fmcb|" + FreeHdb + "\nlauncher=fmcb|" + card + "\n", new() { [FreeHdb] = Fmcb + "name_OSDSYS_ITEM_5 = Loadout Bay\r\npath1_OSDSYS_ITEM_5 = " + BayPath + "\r\n", [card] = cardText });
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var info = await client.GetConsoleInfoAsync();

        var plan = await LauncherConfigs.PlanAsync(client, info, CancellationToken.None);

        Assert.Equal(BayEntryState.CanAdd, plan.State);
        Assert.Equal(string.Empty, plan.Why);
        Assert.Equal([("Free HDBoot", FreeHdb, true), ("FreeMcBoot", card, false)], plan.Spots.Select(spot => (spot.Launcher, spot.ConfigPath, spot.HasEntry)));
        var missing = Assert.Single(plan.Missing);
        Assert.Equal(("FREEMCB.CNF", "on memory card 2", true, null), (missing.FileName, missing.Place, missing.IsMenu, missing.Key));
        Assert.Equal(cardText, Encoding.Latin1.GetString(bay.PathFiles[card]));
        Assert.DoesNotContain(card + ".bak", bay.PathFiles.Keys);

        bay.PathFiles[card] = Encoding.Latin1.GetBytes(cardText + "name_OSDSYS_ITEM_2 = Loadout Bay\npath1_OSDSYS_ITEM_2 = " + BayPath + "\n");
        var inMenu = await LauncherConfigs.PlanAsync(client, info, CancellationToken.None);
        Assert.Equal(BayEntryState.InMenu, inMenu.State);
        Assert.Empty(inMenu.Missing);
        Assert.Equal(["Free HDBoot", "FreeMcBoot"], inMenu.Targets.Select(spot => spot.Launcher));
    }

    [Fact]
    public async Task ThePlanNamesPs2bblsFreeKeyOrTheKeyThatAlreadyStartsLoadoutBay()
    {
        const string ini = "hdd0:__sysconf/PS2BBL/CONFIG.INI";
        using var bay = BayWith("launcher=ps2bbl|" + ini + "\n", new() { [ini] = "LK_L2_E1 = mc?:/A.ELF\n" + Ps2bblHdd });
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var info = await client.GetConsoleInfoAsync();

        var plan = await LauncherConfigs.PlanAsync(client, info, CancellationToken.None);

        Assert.Equal(BayEntryState.CanAdd, plan.State);
        var spot = Assert.Single(plan.Spots);
        Assert.Equal(("PS2BBL", "R2", false), (spot.Launcher, spot.Key, spot.IsMenu));

        bay.PathFiles[ini] = Encoding.Latin1.GetBytes(Ps2bblHdd + "LK_R3_E1 = " + BayPath + "\n");
        var there = await LauncherConfigs.PlanAsync(client, info, CancellationToken.None);
        Assert.Equal(BayEntryState.InMenu, there.State);
        Assert.Equal("R3", Assert.Single(there.Spots).Key);
    }

    [Theory]
    [InlineData("launcher=fmcb|mc0:/SYS-CONF/FREEMCB.CNF\n", "mc0:/SYS-CONF/FREEMCB.CNF", "name_OSDSYS_ITEM_1 = B\npath1_OSDSYS_ITEM_1 = mc?:/BOOT/BOOT.ELF\n", "", "FreeMcBoot on memory card 1 starts nothing from the hard disk, so Loadout can't be sure it could start Loadout Bay.")]
    [InlineData("launcher=ps2bbl|hdd0:__sysconf/PS2BBL/CONFIG.INI\n", "hdd0:__sysconf/PS2BBL/CONFIG.INI", "LK_L2_E1 = a\nLK_R2_E1 = b\nLK_L1_E1 = c\nLK_L3_E1 = d\nLK_R3_E1 = e\n", "", "PS2BBL's keys L2, R2, L1, L3 and R3 all start other programs already.")]
    [InlineData("launcher=fmcb|mc1:/SYS-CONF/FREEMCB.CNF\n", "mc1:/SYS-CONF/FREEMCB.CNF", "path1_OSDSYS_ITEM_1 = hdd0:+OPL:pfs:/A.ELF\n", "marker=mc1:/SYS-CONF/FMCBUINST.dat\n", "FreeMcBoot is set up on memory card 2 for several PS2 models, so Loadout doesn't change the start-up menu on it.")]
    [InlineData("launcher=fmcb|" + FreeHdb + "\n", FreeHdb, Fmcb, "config_unparsed=1\n", "Loadout couldn't read Free HDBoot's settings, so it leaves them as they are.")]
    [InlineData("launcher=fmcb|" + FreeHdb + "\nlauncher=ps2bbl|mc0:/SYS-CONF/PS2BBL.INI\n", FreeHdb, Fmcb, "config_unparsed=1\n", "Loadout couldn't read the settings your PS2 starts with, so it leaves them as they are.")]
    [InlineData("launcher=osdmbr|hdd0:__sysconf/osdmenu/OSDMBR.CNF\n", "hdd0:__sysconf/osdmenu/OSDMBR.CNF", "boot_auto = hdd0:+OPL\n", "", "Your PS2 starts from the hard disk with OSDMenu's start-up, as PSBBN sets it up, and that has no menu Loadout can add to.")]
    [InlineData("launcher=funtuna|mc0:/BOOT/FUNTUNA.CNF\n", "mc0:/BOOT/FUNTUNA.CNF", "x = hdd0:y\n", "", "FunTuna can't start programs from the hard disk, so its menu can't start Loadout Bay.")]
    [InlineData("", "hdd0:__sysconf/none", "", "", "")]
    public async Task WhenNoEntryCanBeAddedThePlanSaysWhyInPlainWords(string launchers, string path, string text, string extra, string why)
    {
        using var bay = BayWith(launchers, text.Length > 0 ? new() { [path] = text } : new(), extra: extra);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var plan = await LauncherConfigs.PlanAsync(client, await client.GetConsoleInfoAsync(), CancellationToken.None);

        Assert.Equal(BayEntryState.CantAdd, plan.State);
        Assert.Equal(why, plan.Why);
        Assert.Empty(plan.Missing);
    }

    [Fact]
    public async Task AFileTheGuardNeverAllowsOrThatCantBeReadKeepsEveryEntryFromBeingAdded()
    {
        const string stick = "mass0:/FREEMCB.CNF";
        const string card = "mc0:/SYS-CONF/FREEMCB.CNF";
        const string text = "name_OSDSYS_ITEM_1 = OPL\npath1_OSDSYS_ITEM_1 = hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF\n";
        using var bay = BayWith("launcher=fmcb|" + stick + "\nlauncher=fmcb|" + card + "\n", new() { [stick] = text, [card] = text });
        bay.Guard = (path, _) => path.StartsWith("mc0:", StringComparison.Ordinal) ? (BayWire.StatusAccessDenied, "This memory card holds several ways to start the PS2, so Loadout only reads it.") : (0, string.Empty);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var info = await client.GetConsoleInfoAsync();

        var plan = await LauncherConfigs.PlanAsync(client, info, CancellationToken.None);

        Assert.Equal(BayEntryState.CantAdd, plan.State);
        Assert.Equal("This memory card holds several ways to start the PS2, so Loadout only reads it.", plan.Why);
        Assert.Equal(text, Encoding.Latin1.GetString(bay.PathFiles[stick]));

        bay.Guard = (_, _) => (0, string.Empty);
        bay.PathFiles.Remove(card);
        var unread = await LauncherConfigs.PlanAsync(client, info, CancellationToken.None);
        Assert.Equal(BayEntryState.CantAdd, unread.State);
        Assert.Equal("Loadout couldn't read FreeMcBoot's settings, so it leaves them as they are.", unread.Why);
    }

    [Fact]
    public async Task WhenTheGuardRefusesOneOfTwoFilesTheResultIsNeitherAddedNorAlreadyThereAndHasEntryIsFalse()
    {
        const string stick = "mass0:/FREEMCB.CNF";
        const string card = "mc0:/SYS-CONF/FREEMCB.CNF";
        const string text = "name_OSDSYS_ITEM_1 = OPL\npath1_OSDSYS_ITEM_1 = hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF\n";
        const string refusal = "This memory card starts several installs, so its settings are read only.";
        using var bay = BayWith("launcher=fmcb|" + card + "\nlauncher=fmcb|" + stick + "\n", new() { [stick] = text, [card] = text });
        bay.Guard = (path, _) => path.StartsWith("mc0:", StringComparison.Ordinal) ? (BayWire.StatusAccessDenied, refusal) : (0, string.Empty);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var info = await client.GetConsoleInfoAsync();

        var first = await LauncherConfigs.AddAsync(client, info, CancellationToken.None);

        Assert.False(first.Added);
        Assert.False(first.AlreadyThere);
        Assert.Contains(refusal, first.Reason, StringComparison.Ordinal);
        Assert.Equal(stick, Assert.Single(first.Files).ConfigPath);
        Assert.Contains(BayPath, Encoding.Latin1.GetString(bay.PathFiles[stick]), StringComparison.Ordinal);
        Assert.Equal(text, Encoding.Latin1.GetString(bay.PathFiles[card]));
        Assert.False(await LauncherConfigs.HasEntryAsync(client, info, CancellationToken.None));

        var second = await LauncherConfigs.AddAsync(client, info, CancellationToken.None);

        Assert.False(second.Added);
        Assert.False(second.AlreadyThere);
        Assert.Contains(refusal, second.Reason, StringComparison.Ordinal);
        Assert.False(await LauncherConfigs.HasEntryAsync(client, info, CancellationToken.None));
    }

    [Fact]
    public async Task LoadoutBaysItemIsntAddedToHosdMenuOnAPsbbnDisk()
    {
        // PSBBN's installer writes every item of this file again at each sync from the PC (G4).
        const string hosd = "hdd0:__sysconf/osdmenu/OSDMENU.CNF";
        const string menu = "name_OSDSYS_ITEM_1 = Open PS2 Loader\npath1_OSDSYS_ITEM_1 = hdd0:__system/launcher/OPNPS2LD.ELF\n";
        const string psbbn = "PSBBN's installer rebuilds this menu each time you sync from the PC, so Loadout leaves it as it is.";
        using var bay = BayWith("launcher=fmcb|" + hosd + "\nlauncher=fmcb|" + FreeHdb + "\n", new() { [hosd] = menu, [FreeHdb] = Fmcb }, extra: "apa_jail=1\n");
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var info = await client.GetConsoleInfoAsync();

        var plan = await LauncherConfigs.PlanAsync(client, info, CancellationToken.None);
        Assert.Equal(BayEntryState.CanAdd, plan.State);
        Assert.Equal([("HOSDMenu", psbbn), ("Free HDBoot", string.Empty)], plan.Spots.Select(spot => (spot.Launcher, spot.Problem)));
        Assert.Equal(FreeHdb, Assert.Single(plan.Missing).ConfigPath);

        var result = await LauncherConfigs.AddAsync(client, info, CancellationToken.None);
        Assert.Equal(FreeHdb, Assert.Single(result.Files).ConfigPath);
        Assert.Equal(menu, Encoding.Latin1.GetString(bay.PathFiles[hosd]));
        Assert.DoesNotContain(hosd + ".bak", bay.PathFiles.Keys);
        Assert.True(await LauncherConfigs.HasEntryAsync(client, info, CancellationToken.None));

        // Alone, it says why; the item PSBBN's installer left there still counts.
        using var alone = BayWith("launcher=fmcb|" + hosd + "\n", new() { [hosd] = menu }, extra: "apa_jail=1\n");
        using var aloneClient = await LoadoutBayClient.ConnectAsync("127.0.0.1", alone.Port);
        var aloneInfo = await aloneClient.GetConsoleInfoAsync();
        var none = await LauncherConfigs.PlanAsync(aloneClient, aloneInfo, CancellationToken.None);
        Assert.Equal((BayEntryState.CantAdd, psbbn), (none.State, none.Why));
        var refused = await LauncherConfigs.AddAsync(aloneClient, aloneInfo, CancellationToken.None);
        Assert.False(refused.Added);
        Assert.Equal(psbbn, refused.Reason);
        Assert.Equal(menu, Encoding.Latin1.GetString(alone.PathFiles[hosd]));

        alone.PathFiles[hosd] = Encoding.Latin1.GetBytes(menu + "name_OSDSYS_ITEM_2 = Loadout Bay\npath1_OSDSYS_ITEM_2 = " + BayPath + "\n");
        Assert.Equal(BayEntryState.InMenu, (await LauncherConfigs.PlanAsync(aloneClient, aloneInfo, CancellationToken.None)).State);

        // HOSDMenu on a disk that isn't PSBBN's takes the item.
        using var plain = BayWith("launcher=fmcb|" + hosd + "\n", new() { [hosd] = menu });
        plain.PathFolders.Add("hdd0:__sysconf/osdmenu");
        using var plainClient = await LoadoutBayClient.ConnectAsync("127.0.0.1", plain.Port);
        Assert.True((await LauncherConfigs.AddAsync(plainClient, await plainClient.GetConsoleInfoAsync(), CancellationToken.None)).Added);
    }

    [Fact]
    public async Task ASettingsFileWhoseCommitReplyIsLostMayStartLoadoutBayAndIsToldSo()
    {
        using var bay = BayWith("launcher=fmcb|" + FreeHdb + "\n", new() { [FreeHdb] = Fmcb });
        bay.HangUpOn = (BayWire.CommandPathCommit, 1);
        bay.HangUpAfterDoing = true;
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var info = await client.GetConsoleInfoAsync();

        var result = await LauncherConfigs.AddAsync(client, info, CancellationToken.None);

        Assert.False(result.Added);
        Assert.False(result.AlreadyThere);
        Assert.Empty(result.Files);
        Assert.Contains(BayPath, Encoding.Latin1.GetString(bay.PathFiles[FreeHdb]), StringComparison.Ordinal);
        var perhaps = Assert.Single(result.Perhaps);
        Assert.Equal(("Free HDBoot", FreeHdb, "Loadout Bay in the menu"), (perhaps.Launcher, perhaps.ConfigPath, perhaps.Where));
        var changes = new AppChanges("OPL");
        changes.EntriesAdded(result.Files, complete: false, result.Perhaps);
        Assert.Equal(
            "FREEHDB.CNF on the hard disk may start Loadout Bay now; the old one is kept. The connection was lost. The old OPL is as it was.",
            changes.Stopped("The connection was lost.", update: true));
    }

    [Fact]
    public async Task AddingTheBaysItemKeepsACopyOfTheLaunchersFileOnThisPc()
    {
        var root = Directory.CreateTempSubdirectory("loadout-launcher-copies-").FullName;
        try
        {
            var copies = Path.Combine(root, "Settings");
            var store = new SetupCopyStore(Path.Combine(root, "loadout.sqlite"));
            using var bay = BayWith("launcher=fmcb|" + FreeHdb + "\n", new() { [FreeHdb] = Fmcb }, extra: "console_id=0123456789ABCDEF\n");
            using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
            var info = await client.GetConsoleInfoAsync();

            var result = await LauncherConfigs.AddAsync(client, info, CancellationToken.None, store, copies, "127.0.0.1");

            Assert.True(result.Added);
            Assert.Contains(BayPath, Encoding.Latin1.GetString(bay.PathFiles[FreeHdb]), StringComparison.Ordinal);
            var copy = Assert.Single(store.For(FreeHdb));
            Assert.Equal(Fmcb, File.ReadAllText(copy.File, Encoding.Latin1));
            Assert.Equal(Path.Combine(copies, copy.SaveId, "__sysconf", "FMCB", "FREEHDB.CNF"), copy.File);
            Assert.Equal(copy, Assert.Single(SetupCopies.Restorable(store, FreeHdb, null)));

            // The copy is this PS2's by its console key, so a cut-short Restore on another PS2 never offers it.
            Assert.NotNull(info.ConsoleKey);
            Assert.Equal(info.ConsoleKey, copy.ConsoleKey);

            // Already there: nothing written, nothing copied.
            Assert.True((await LauncherConfigs.AddAsync(client, info, CancellationToken.None, store, copies, "127.0.0.1")).AlreadyThere);
            Assert.Single(store.For(FreeHdb));
        }
        finally
        {
            TempDirectory.Delete(root);
        }
    }

    [Fact]
    public async Task ALaunchersFileWhoseCopyCantBeKeptIsLeftAsItIs()
    {
        var root = Directory.CreateTempSubdirectory("loadout-launcher-copies-").FullName;
        try
        {
            // A file where the copies' folder should be.
            var copies = Path.Combine(root, "Settings");
            File.WriteAllBytes(copies, []);
            var store = new SetupCopyStore(Path.Combine(root, "loadout.sqlite"));
            using var bay = BayWith("launcher=fmcb|" + FreeHdb + "\n", new() { [FreeHdb] = Fmcb });
            using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
            var info = await client.GetConsoleInfoAsync();

            var result = await LauncherConfigs.AddAsync(client, info, CancellationToken.None, store, copies, "127.0.0.1");

            Assert.False(result.Added);
            Assert.False(result.AlreadyThere);
            Assert.Empty(result.Files);
            Assert.StartsWith("Loadout couldn't keep a copy of FREEHDB.CNF on this PC, so it left the file on the PS2 as it was.", result.Reason, StringComparison.Ordinal);
            Assert.Equal(Fmcb, Encoding.Latin1.GetString(bay.PathFiles[FreeHdb]));
            Assert.DoesNotContain(FreeHdb + ".bak", bay.PathFiles.Keys);
            Assert.DoesNotContain(BayWire.CommandPathWrite, bay.Commands);
            Assert.Empty(store.For(FreeHdb));

            // Nor while the drive those copies go to is being erased.
            File.Delete(copies);
            store.FolderHeld = _ => "it is being prepared for the PS2";
            result = await LauncherConfigs.AddAsync(client, info, CancellationToken.None, store, copies, "127.0.0.1");
            Assert.False(result.Added);
            Assert.Contains("it is being prepared for the PS2", result.Reason, StringComparison.Ordinal);
            Assert.Equal(Fmcb, Encoding.Latin1.GetString(bay.PathFiles[FreeHdb]));
            Assert.DoesNotContain(BayWire.CommandPathWrite, bay.Commands);
        }
        finally
        {
            TempDirectory.Delete(root);
        }
    }

    // F-M5: PFS tells cases apart, so an item in other capitals starts nothing, and the right one is added beside it.
    [Theory]
    [InlineData("hdd0:+OPL:pfs:/APPS/Loadout-Bay/LOADOUT-BAY.ELF", false)]
    [InlineData("hdd0:+opl:pfs:/APPS/Loadout-Bay/loadout-bay.elf", false)]
    [InlineData("HDD0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf", true)]
    public void AnItemInOtherCapitalsStartsLoadoutBayOnlyWhereTheDeviceAloneDiffers(string path, bool starts)
    {
        var menu = Fmcb + "name_OSDSYS_ITEM_40 = Loadout Bay\r\npath1_OSDSYS_ITEM_40 = " + path + "\r\n";

        Assert.Equal(starts, LauncherConfigs.HasBayEntry("fmcb", menu, BayPath));
        Assert.Equal(starts, LauncherConfigs.HasBayEntry("ps2bbl", "LK_L2_E1 = " + path + "\r\n", BayPath));
        Assert.Equal(starts, LauncherConfigs.AddBayEntry("fmcb", FreeHdb, menu, BayPath) is null);
    }

    [Fact]
    public async Task ACopyOfLoadoutBayInOtherCapitalsIsntTheOneTheItemStarts()
    {
        using var bay = BayWith("launcher=fmcb|" + FreeHdb + "\n", new() { [FreeHdb] = Fmcb }, bayOnDisk: false);
        bay.PathFolders.Add(BayFolder);
        bay.PathFiles[BayFolder + "/LOADOUT-BAY.ELF"] = AppFixtures.Elf(4000, 1);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var result = await LauncherConfigs.AddAsync(client, await client.GetConsoleInfoAsync(), CancellationToken.None);

        Assert.Equal("Loadout Bay isn't on the PS2's hard disk, so a menu item could not start it.", result.Reason);
    }

    // F-M4: one file more than Loadout Bay's guard keeps track of would leave the PS2's whole start-up unread to it.
    [Theory]
    [InlineData(511, true)]
    [InlineData(512, false)]
    public async Task TheItemIsCountedAgainstTheFilesTheGuardKeeps(int kept, bool fits)
    {
        var launches = Enumerable.Range(0, kept).Select(at => "launch=hdd0:+OPL/APPS/A" + at + "/A.ELF\n");
        using var bay = BayWith("launcher=fmcb|" + FreeHdb + "\n", new() { [FreeHdb] = Fmcb }, extra: string.Concat(launches));
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var result = await LauncherConfigs.AddAsync(client, await client.GetConsoleInfoAsync(), CancellationToken.None);

        Assert.Equal((fits, fits ? "" : SetupSaver.TooManyFiles + " So it left FREEHDB.CNF as it was."), (result.Added, result.Reason));
        Assert.Equal(fits, bay.Commands.Contains(BayWire.CommandPathWrite));
    }

    // One byte more than Loadout Bay reads would do the same.
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task TheItemNeverMakesTheMenuLongerThanLoadoutBayReads(int more, bool fits)
    {
        var item = LauncherConfigs.AddBayEntry("fmcb", FreeHdb, Fmcb, BayPath)!.Value.Text.Length - Fmcb.Length;
        var text = Fmcb + "#" + new string('x', SetupSaver.MaxMenuBytes - item - Fmcb.Length - 3 + more) + "\r\n";
        using var bay = BayWith("launcher=fmcb|" + FreeHdb + "\n", new() { [FreeHdb] = text });
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var result = await LauncherConfigs.AddAsync(client, await client.GetConsoleInfoAsync(), CancellationToken.None);

        Assert.Equal((fits, fits ? "" : "Loadout Bay reads a start-up menu of up to 32 KB, and this one would be longer. So it left FREEHDB.CNF as it was."), (result.Added, result.Reason));
        Assert.Equal(fits, bay.Commands.Contains(BayWire.CommandPathWrite));
    }

    // D-I3: a write cut short is found at the next Connect, as one of PS2 Setup's is, and what it restores is the menu from before.
    [Fact]
    public async Task AWriteOfTheItemCutShortIsFoundAtTheNextConnect()
    {
        var root = Directory.CreateTempSubdirectory("loadout-launcher-cut-").FullName;
        try
        {
            var store = new SetupCopyStore(Path.Combine(root, "loadout.sqlite"));
            using var bay = BayWith("launcher=fmcb|" + FreeHdb + "\n", new() { [FreeHdb] = Fmcb }, extra: "console_id=0123456789ABCDEF\n");
            bay.HangUpOn = (BayWire.CommandPathCommit, 1);
            using (var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port))
            {
                var result = await LauncherConfigs.AddAsync(client, await client.GetConsoleInfoAsync(), CancellationToken.None, store, Path.Combine(root, "Settings"), "127.0.0.1");
                Assert.False(result.Added);
                Assert.Single(result.Perhaps);
            }

            var note = Assert.Single(store.Pending("127.0.0.1"));
            var copy = Assert.Single(store.For(FreeHdb));
            Assert.Equal((FreeHdb, copy.Saved, copy.ConsoleKey), (note.Ps2Path, note.Started, note.ConsoleKey));

            // The PS2 went off between the commit's two renames: the old file is the .bak, and the name is missing.
            bay.PathFiles[FreeHdb + ".bak"] = Encoding.Latin1.GetBytes(Fmcb);
            bay.PathFiles.Remove(FreeHdb);
            bay.HangUpOn = null;

            var find = Assert.Single(await CutShort.CheckAsync("127.0.0.1", store, CancellationToken.None, bay.Port));

            Assert.Equal(("Free HDBoot's menu on the hard disk wasn't saved whole", "Restore Free HDBoot's menu…"), (find.Headline, find.Button));
            Assert.Equal(Fmcb, Encoding.Latin1.GetString(find.Restore[FreeHdb]!));
        }
        finally
        {
            TempDirectory.Delete(root);
        }
    }

    // D-M2, on the Apps page: both names of a rename cut short on the stick may be on one cluster chain.
    [Fact]
    public async Task TheItemLeavesAMenuOnTheStickThatARenameCutShortHolds()
    {
        const string StickHdb = "mass0:/FREEHDB.CNF";
        var root = Directory.CreateTempSubdirectory("loadout-launcher-held-").FullName;
        try
        {
            using var bay = new FakeLoadoutBay(version: LoadoutBayClient.StickMarkBayVersion);
            bay.ConsoleInfo += "launcher=fmcb|" + StickHdb + "\n";
            bay.PathFolders.UnionWith(["hdd0:+OPL", "hdd0:+OPL/APPS", BayFolder, "mass0:"]);
            bay.PathFiles[BayFolder + "/loadout-bay.elf"] = AppFixtures.Elf(4000, 1);
            bay.PathFiles[StickHdb] = Encoding.Latin1.GetBytes(Fmcb);
            using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
            var info = await client.GetConsoleInfoAsync();
            var files = new FilesStore(Path.Combine(root, "files.sqlite"));
            files.Open(new FilesRecord(
                0, info.ConsoleKey, FilesChange.Rename, "mass0:/FREEHDB.OLD", StickHdb, Fmcb.Length, null, Fmcb.Length, null, null, null, DateTimeOffset.Now,
                PlaceMark.Of((await client.BrowseAsync("mass0:/")).Stick)));

            var result = await LauncherConfigs.AddAsync(
                client, info, CancellationToken.None, pcCopies: new PcCopies(() => Path.Combine(root, "Files"), files, TimeProvider.System));

            Assert.False(result.Added);
            Assert.StartsWith("Renaming FREEHDB.OLD", result.Reason, StringComparison.Ordinal);
            Assert.Equal(Fmcb, Encoding.Latin1.GetString(bay.PathFiles[StickHdb]));

            // Without the rename's record it goes in.
            Assert.True((await LauncherConfigs.AddAsync(client, info, CancellationToken.None)).Added);
        }
        finally
        {
            TempDirectory.Delete(root);
        }
    }

    [Theory]
    [InlineData(BayWire.StatusAccessDenied)]
    [InlineData(BayWire.StatusNotPermitted)]
    public async Task AWriteOfTheItemThatEndedLeavesNoNote(int refusal)
    {
        var root = Directory.CreateTempSubdirectory("loadout-launcher-notes-").FullName;
        try
        {
            var store = new SetupCopyStore(Path.Combine(root, "loadout.sqlite"));
            using var bay = BayWith("launcher=fmcb|" + FreeHdb + "\n", new() { [FreeHdb] = Fmcb });

            // Refused, by the guard or otherwise: nothing changed, so nothing is left to look at.
            var noted = 0;
            bay.Guard = (_, _) =>
            {
                noted = Math.Max(noted, store.Pending("127.0.0.1").Count);
                return (refusal, "It stays.");
            };
            using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
            var info = await client.GetConsoleInfoAsync();
            Assert.False((await LauncherConfigs.AddAsync(client, info, CancellationToken.None, store, Path.Combine(root, "Settings"), "127.0.0.1")).Added);
            Assert.Equal((1, 0), (noted, store.Pending("127.0.0.1").Count));

            // Written, and read back as sent.
            bay.Guard = (_, _) => (0, string.Empty);
            Assert.True((await LauncherConfigs.AddAsync(client, info, CancellationToken.None, store, Path.Combine(root, "Settings"), "127.0.0.1")).Added);
            Assert.Empty(store.Pending("127.0.0.1"));

            // Copies without the address the notes go by are a mistake of the caller's.
            await Assert.ThrowsAsync<ArgumentNullException>(() => LauncherConfigs.AddAsync(client, info, CancellationToken.None, store));
        }
        finally
        {
            TempDirectory.Delete(root);
        }
    }

    // What the PS2 then holds decides, not Loadout Bay's yes, and a file neither old nor new keeps its note.
    [Theory]
    [InlineData(false, " doesn't read back as Loadout Bay wrote it.")]
    [InlineData(true, "")]
    public async Task AMenuThatReadsBackAsAnotherKeepsItsNote(bool fails, string reason)
    {
        var root = Directory.CreateTempSubdirectory("loadout-launcher-back-").FullName;
        try
        {
            var store = new SetupCopyStore(Path.Combine(root, "loadout.sqlite"));
            using var bay = BayWith("launcher=fmcb|" + FreeHdb + "\n", new() { [FreeHdb] = Fmcb });
            bay.Guard = (path, _) =>
            {
                // As the commit is asked: the file the PS2 makes is neither the old nor the new one.
                if (path == FreeHdb && bay.PathFiles.TryGetValue(path + ".part", out var part) && part.Length > Fmcb.Length)
                {
                    part[0] = (byte)'#';
                    if (fails)
                    {
                        bay.PathFiles[FreeHdb] = part[..40];
                        return (BayWire.StatusIo, string.Empty);
                    }
                }

                return (0, string.Empty);
            };
            using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

            var result = await LauncherConfigs.AddAsync(client, await client.GetConsoleInfoAsync(), CancellationToken.None, store, Path.Combine(root, "Settings"), "127.0.0.1");

            Assert.False(result.Added);
            Assert.Empty(result.Files);
            Assert.Single(result.Perhaps);
            Assert.EndsWith(reason, result.Reason, StringComparison.Ordinal);
            Assert.Equal(FreeHdb, Assert.Single(store.Pending("127.0.0.1")).Ps2Path);
        }
        finally
        {
            TempDirectory.Delete(root);
        }
    }

    [Fact]
    public async Task ARefusedItemLeavesTheNoteOfAnOlderCutSave()
    {
        var root = Directory.CreateTempSubdirectory("loadout-launcher-older-").FullName;
        try
        {
            var store = new SetupCopyStore(Path.Combine(root, "loadout.sqlite"));
            using var bay = BayWith("launcher=fmcb|" + FreeHdb + "\n", new() { [FreeHdb] = Fmcb });
            var older = new PendingWrite("127.0.0.1", FreeHdb, 999, new string('a', 64), DateTimeOffset.Now.AddDays(-1));
            store.Note(older);
            bay.Guard = (_, _) => (BayWire.StatusAccessDenied, "It stays.");
            using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

            await LauncherConfigs.AddAsync(client, await client.GetConsoleInfoAsync(), CancellationToken.None, store, Path.Combine(root, "Settings"), "127.0.0.1");

            Assert.Equal(999, Assert.Single(store.Pending("127.0.0.1")).Size);
        }
        finally
        {
            TempDirectory.Delete(root);
        }
    }

    // R2: Loadout Bay answered with an error, but the menu reads as sent: no older cut save of it is told of again.
    [Fact]
    public async Task AMenuWrittenDespiteAnErrorClearsAnOlderNoteToo()
    {
        var root = Directory.CreateTempSubdirectory("loadout-launcher-written-").FullName;
        try
        {
            var store = new SetupCopyStore(Path.Combine(root, "loadout.sqlite"));
            using var bay = BayWith("launcher=fmcb|" + FreeHdb + "\n", new() { [FreeHdb] = Fmcb });
            store.Note(new PendingWrite("127.0.0.1", FreeHdb, 99_999, new string('a', 64), DateTimeOffset.Now.AddDays(-1)));
            bay.Guard = (path, _) =>
            {
                if (path == FreeHdb && bay.PathFiles.TryGetValue(path + ".part", out var part) && part.Length > Fmcb.Length)
                {
                    bay.PathFiles[FreeHdb] = [.. part];
                    return (BayWire.StatusIo, string.Empty);
                }

                return (0, string.Empty);
            };
            using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

            var result = await LauncherConfigs.AddAsync(client, await client.GetConsoleInfoAsync(), CancellationToken.None, store, Path.Combine(root, "Settings"), "127.0.0.1");

            Assert.Single(result.Perhaps);
            Assert.Contains(BayPath, Encoding.Latin1.GetString(bay.PathFiles[FreeHdb]), StringComparison.Ordinal);
            Assert.False(store.AnyPending());
        }
        finally
        {
            TempDirectory.Delete(root);
        }
    }
}
