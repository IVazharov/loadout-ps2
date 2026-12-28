using System.Text;
using Loadout.Bay;
using Loadout.Fakes;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

/// <summary>The start-up menus pointed at OPL's new partition: <c>+OPL</c> is the one OPL left, <c>+OPL2</c> the one it uses.</summary>
public sealed class OplMenusTests
{
    private const string FreeMcBoot1 = "mc0:/SYS-CONF/FREEMCB.CNF";

    private const string FreeMcBootStick = "mass0:/FREEMCB.CNF";

    private const string Ps2bbl = "mc0:/PS2BBL/CONFIG.INI";

    private const string OsdMenu1 = "mc0:/SYS-CONF/OSDMENU.CNF";

    private const string HosdMenu = "hdd0:__sysconf/osdmenu/OSDMENU.CNF";

    private const string Opl = ":pfs:/APPS/OPL/OPNPS2LD.ELF";

    private const string P = "hdd0:+OPL" + Opl;

    private const string N = "hdd0:+OPL2" + Opl;

    private static readonly string[] OplsFiles = ["APPS/OPL/OPNPS2LD.ELF", "APPS/Loadout-Bay/loadout-bay.elf", "APPS/HDLGameInstaller/HDLGameInstaller.elf"];

    /// <summary>Each launcher's file as its makers and people's PS2s have it: its fixture, its launcher, where it lies.</summary>
    public static TheoryData<string, string, string> Fixtures => new()
    {
        { "FREEHDB-1966.CNF", "fmcb", FreeHdBootCnf },
        { "FREEHDB-sample.CNF", "fmcb", FreeHdBootCnf },
        { "FREEHDB-console.CNF", "fmcb", FreeHdBootCnf },
        { "FREEHDB-console-bay.CNF", "fmcb", FreeHdBootCnf },
        { "FREEMCB-1966.CNF", "fmcb", FreeMcBoot1 },
        { "UMCS-FREEMCB.CNF", "fmcb", FreeMcBoot1 },
        { "PSBBN-OSDMENU.CNF", "fmcb", OsdMenu1 },
        { "OSDMENU-sample.CNF", "fmcb", OsdMenu1 },
        { "PS2BBL.INI", "ps2bbl", Ps2bbl },
        { "PS2BBL-1.2.0.INI", "ps2bbl", Ps2bbl },
        { "UMCS-PS2BBL.INI", "ps2bbl", Ps2bbl },
        { "UMCS-CONFIG.INI", "ps2bbl", Ps2bbl },
        { "PS2BBL-extended.INI", "ps2bbl", Ps2bbl },
    };

    private static byte[] Bytes(string fixture) =>
        File.Exists(Path.Combine(AppContext.BaseDirectory, "Setup", "SetupFixtures", fixture)) ? SetupFixture(fixture) : Fixture(fixture);

    // The fixture with everything it starts from the USB stick started from OPL's old partition instead.
    private static string OnOldPartition(string fixture) =>
        Encoding.Latin1.GetString(Bytes(fixture)).Replace("mass:/", "hdd0:+OPL:pfs:/", StringComparison.Ordinal).Replace("usb:/", "hdd0:+OPL:pfs:/", StringComparison.Ordinal);

    private static SetupSnapshot Read(params (string Kind, string Path, string Text)[] files) =>
        Snapshot(LaunchersInfo("1", [.. files.Select(file => file.Kind + "|" + file.Path)]), [.. files.Select(file => FileOf(file.Path, file.Text))]);

    private static SetupSnapshot Hdd(string text) => Read(("fmcb", FreeHdBootCnf, text));

    private static FakeLoadoutBay Holding(string partition, params IEnumerable<string> files)
    {
        var bay = new FakeLoadoutBay();
        bay.PathFolders.Add("hdd0:" + partition);
        foreach (var file in files)
        {
            bay.WithFile("hdd0:" + partition + "/" + file, [1]);
        }

        return bay;
    }

    private static async Task<OplMenuPlan> PlanAsync(FakeLoadoutBay bay, SetupSnapshot setup, string[] from, string to, bool pathsMayGo = false)
    {
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        return await OplMenus.PlanAsync(client, setup, from, to, _ => pathsMayGo, CancellationToken.None);
    }

    private static async Task<OplMenuPlan> PlanAsync(SetupSnapshot setup, bool pathsMayGo = false)
    {
        using var bay = Holding("+OPL2", OplsFiles);
        return await PlanAsync(bay, setup, ["+OPL"], "+OPL2", pathsMayGo);
    }

    private static string TextOf(OplMenuPlan plan) => Encoding.Latin1.GetString(Assert.Single(Assert.Single(plan.Changes).Files).Value!);

    // A menu of one item with these paths, and another.
    private static string Item(params string[] paths) =>
        "CNF_version = 1\r\nhacked_OSDSYS = 1\r\nname_OSDSYS_ITEM_1 = One\r\n" + string.Concat(paths.Select((path, at) => "path" + (at + 1) + "_OSDSYS_ITEM_1 = " + path + "\r\n"))
        + "name_OSDSYS_ITEM_2 = Shutdown\r\npath1_OSDSYS_ITEM_2 = POWEROFF\r\n";

    private static string[] PathsOf(string text) => [.. MenuFile.Parse(MenuFamily.FreeHdBoot, Latin1(text)).Items[0].Paths];

    // What one item with these paths becomes; none when nothing changes.
    private static async Task<string[]> ItemAsync(string[] paths, string[] from, string to, bool pathsMayGo = false, params string[] files)
    {
        using var bay = Holding(to, files.Length > 0 ? files : OplsFiles);
        var plan = await PlanAsync(bay, Hdd(Item(paths)), from, to, pathsMayGo);
        return plan.Changes.Count == 0 ? [] : PathsOf(TextOf(plan));
    }

    [Fact]
    public async Task AnItemStartsTheNewPartitionsFileFirstAndKeepsTheOldPathNext()
    {
        var plan = await PlanAsync(Hdd(Item(P)));

        Assert.Empty(plan.Stays);
        var change = Assert.Single(plan.Changes);
        Assert.Equal("Free HDBoot", change.Menu.Launcher);
        Assert.Equal(["One"], change.Items);
        Assert.Equal([FreeHdBootCnf], change.Files.Keys);
        Assert.Equal(Item(N, P), TextOf(plan));
    }

    [Theory]
    [InlineData("hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF", "hdd0:+OPL2:pfs:/APPS/OPL/OPNPS2LD.ELF")]
    [InlineData("hdd0:+opl:pfs:/APPS/OPL/OPNPS2LD.ELF", "hdd0:+OPL2:pfs:/APPS/OPL/OPNPS2LD.ELF")]
    [InlineData("HDD0:+Opl:PFS:/APPS/OPL/OPNPS2LD.ELF", "HDD0:+OPL2:PFS:/APPS/OPL/OPNPS2LD.ELF")]
    [InlineData("hdd0: +OPL:pfs:/APPS//OPL/OPNPS2LD.ELF", "hdd0: +OPL2:pfs:/APPS//OPL/OPNPS2LD.ELF")]
    [InlineData("hdd0:+OPL:pfs:APPS/OPL/OPNPS2LD.ELF", "hdd0:+OPL2:pfs:APPS/OPL/OPNPS2LD.ELF")]
    public async Task EveryFormOfAPathIsTaken(string old, string now) =>
        Assert.Equal([now, old], await ItemAsync([old], ["+OPL"], "+OPL2"));

    [Theory]
    [InlineData("hdd0:+OPL2:pfs:/APPS/OPL/OPNPS2LD.ELF")]
    [InlineData("hdd0:+OPLX:pfs:/APPS/OPL/OPNPS2LD.ELF")]
    [InlineData("hdd0:+OP:pfs:/APPS/OPL/OPNPS2LD.ELF")]
    [InlineData("hdd0:X+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF")]
    [InlineData("hdd1:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF")]
    [InlineData("hdd0:+OPL:PATINFO")]
    [InlineData("hdd0:+OPL:pfs:/")]
    [InlineData("hdd0:+OPL:pfs:/APPS/OPL/")]
    [InlineData("hdd0:+OPL:pfs:/APPS/OPL/opnps2ld.elf")]
    [InlineData("hdd0:+OPL:pfs:/apps/OPL/OPNPS2LD.ELF")]
    [InlineData("hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF ")]
    [InlineData("hdd0:+OPL:pfs:/APPS/NHDDL/nhddl.elf")]
    [InlineData("hdd0:+OPL:pfs:/APPS/OPL")]
    [InlineData("hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF")]
    [InlineData("mass:/APPS/OPL/OPNPS2LD.ELF")]
    [InlineData("OSDSYS")]
    public async Task AnyOtherValueStaysAsItIs(string value)
    {
        var plan = await PlanAsync(Hdd(Item(value)), pathsMayGo: true);

        Assert.Empty(plan.Changes);
        Assert.Empty(plan.Stays);
    }

    [Fact]
    public async Task EachFileGoesByItsOwnPlaceInTheItem()
    {
        const string Hdl = ":pfs:/APPS/HDLGameInstaller/HDLGameInstaller.elf";

        // The stick's path first stays first; another file's paths keep their order.
        Assert.Equal(["mass:/A.ELF", N, P], await ItemAsync(["mass:/A.ELF", P], ["+OPL"], "+OPL2"));
        Assert.Equal([N, P, "mass:/A.ELF"], await ItemAsync([P, "mass:/A.ELF"], ["+OPL"], "+OPL2"));
        Assert.Equal([N, P, "mass:/A.ELF"], await ItemAsync([P, "mass:/A.ELF", N], ["+OPL"], "+OPL2"));
        Assert.Equal([N, P, "mass:/A.ELF"], await ItemAsync([N, "mass:/A.ELF", P], ["+OPL"], "+OPL2"));

        // Already so.
        Assert.Empty(await ItemAsync([N, P], ["+OPL"], "+OPL2"));
        Assert.Empty(await ItemAsync(["mass:/A.ELF", N, P], ["+OPL"], "+OPL2"));
        Assert.Empty(await ItemAsync([N], ["+OPL"], "+OPL2"));

        // The same file twice in one partition is one path.
        Assert.Equal([N, P], await ItemAsync([P, "hdd0:+opl" + Opl, P], ["+OPL"], "+OPL2"));
        Assert.Equal([N, P], await ItemAsync(["hdd0:+opl2" + Opl, P], ["+OPL"], "+OPL2"));

        // Two files, four paths: without a free place the item stays whole, with leave the last old one goes.
        Assert.Empty(await ItemAsync([P, "hdd0:+OPL" + Hdl], ["+OPL"], "+OPL2"));
        Assert.Equal([N, P, "hdd0:+OPL2" + Hdl], await ItemAsync([P, "hdd0:+OPL" + Hdl], ["+OPL"], "+OPL2", pathsMayGo: true));
        Assert.Empty(await ItemAsync([N, P, "hdd0:+OPL2" + Hdl], ["+OPL"], "+OPL2", pathsMayGo: true));

        // A KELF of the same name is another program.
        Assert.Equal([N, "$RUNKELF:" + N], await ItemAsync([N, "$RUNKELF:" + P], ["+OPL"], "+OPL2", pathsMayGo: true));
    }

    // PS2BBL's button with these paths: K and k are a KELF in the old and in the new partition, P and N a program there, m one on the stick.
    private static string Kelfs(string paths) => string.Concat(paths.Split('|').Select((path, at) => "LK_AUTO_E" + (at + 1) + " = "
        + path switch { "K" => "$RUNKELF:" + P, "k" => "$RUNKELF:" + N, "P" => P, "N" => N, _ => "mass:/A.ELF" } + "\n"));

    // PS2BBL hands a KELF over without a look whether it is there (src/main.c, CheckPath), so nothing after it is ever tried.
    [Theory]
    [InlineData("K", "k")]
    [InlineData("m|K", "m|k")]
    [InlineData("P|K", "N|P|k")]
    [InlineData("K|P", "k|N|P")]
    [InlineData("K|k", "k")]
    [InlineData("k|K", null)]
    [InlineData("k", null)]
    public async Task AKelfChangesOnlyWithLeaveAndInItsPlace(string before, string? after)
    {
        var setup = Read(("ps2bbl", Ps2bbl, Kelfs(before)));

        var kept = await PlanAsync(setup);
        var changed = await PlanAsync(setup, pathsMayGo: true);

        Assert.Empty(kept.Changes);
        Assert.Empty(changed.Stays);
        if (after is null)
        {
            Assert.Empty(kept.Stays);
            Assert.Empty(changed.Changes);
            return;
        }

        Assert.Equal("PS2BBL's entry for no button still starts from the old partition. That works.", Assert.Single(kept.Stays).Why);
        Assert.Equal(Kelfs(after), TextOf(changed));
    }

    // Where a launcher can't read past 128 GiB, the oldest copy may be the only one that starts.
    [Fact]
    public async Task AfterTwoMovesEveryOldPathStaysWithoutLeave()
    {
        const string Third = "hdd0:+OPL3" + Opl;

        Assert.Equal([Third, N, P], await ItemAsync([N, P], ["+OPL2", "+OPL"], "+OPL3"));
        Assert.Equal([Third, N, P], await ItemAsync([P, N], ["+OPL2", "+OPL"], "+OPL3"));
        Assert.Equal([Third, P], await ItemAsync([P], ["+OPL2", "+OPL"], "+OPL3"));
        Assert.Empty(await ItemAsync([Third, N, P], ["+OPL2", "+OPL"], "+OPL3"));

        // No place for the third: the item stays as it is.
        using var bay = Holding("+OPL3", OplsFiles);
        var full = await PlanAsync(bay, Hdd(Item("mass:/A.ELF", N, P)), ["+OPL2", "+OPL"], "+OPL3");
        Assert.Empty(full.Changes);
        Assert.Equal("Free HDBoot's item One still starts from the old partition. That works.", Assert.Single(full.Stays).Why);

        // From the partition OPL leaves, and not from one it left before, which the question would then name wrongly.
        Assert.True(full.Stays[0].StartsFromOld);
        full = await PlanAsync(bay, Hdd(Item("mass:/A.ELF", "mass:/B.ELF", P)), ["+OPL2", "+OPL"], "+OPL3");
        Assert.Equal(("One", false), (Assert.Single(full.Stays).Items, full.Stays[0].StartsFromOld));
        full = await PlanAsync(bay, Hdd(Item("mass:/A.ELF", "mass:/B.ELF", P)), ["+OPL"], "+OPL3");
        Assert.Equal(("One", true), (Assert.Single(full.Stays).Items, full.Stays[0].StartsFromOld));
        var buttons = Read(("ps2bbl", Ps2bbl, "LK_R1_E1 = mass:/A.ELF\nLK_R1_E2 = mass:/B.ELF\nLK_R1_E3 = " + P + "\n"));
        Assert.True(Assert.Single((await PlanAsync(bay, buttons, ["+OPL"], "+OPL3")).Stays).StartsFromOld);
        Assert.False(Assert.Single((await PlanAsync(bay, buttons, ["+OPL2", "+OPL"], "+OPL3")).Stays).StartsFromOld);

        // OSDMenu has places enough; two paths in one partition are one.
        var osdMenu = await PlanAsync(
            bay, Read(("fmcb", OsdMenu1, "name_OSDSYS_ITEM_1 = One\npath1_OSDSYS_ITEM_1 = " + P + "\npath2_OSDSYS_ITEM_1 = mass:/A.ELF\npath3_OSDSYS_ITEM_1 = " + N + "\npath4_OSDSYS_ITEM_1 = hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF\n")),
            ["+OPL2", "+OPL"], "+OPL3");
        Assert.Equal([Third, N, P, "mass:/A.ELF"], MenuFile.Parse(MenuFamily.OsdMenu, Latin1(TextOf(osdMenu))).Items[0].Paths);
    }

    [Fact]
    public async Task AfterThreeMovesAllThreeOldPathsStayWithoutLeave()
    {
        const string Fourth = "hdd0:+OPL4" + Opl;
        const string Third = "hdd0:+OPL3" + Opl;
        string[] left = ["+OPL3", "+OPL2", "+OPL"];
        using var bay = Holding("+OPL4", OplsFiles);

        var osdMenu = await PlanAsync(
            bay, Read(("fmcb", OsdMenu1, "name_OSDSYS_ITEM_1 = One\npath1_OSDSYS_ITEM_1 = " + Third + "\npath2_OSDSYS_ITEM_1 = " + N + "\npath3_OSDSYS_ITEM_1 = " + P + "\n")), left, "+OPL4");
        Assert.Equal([Fourth, Third, N, P], MenuFile.Parse(MenuFamily.OsdMenu, Latin1(TextOf(osdMenu))).Items[0].Paths);
        Assert.Empty(osdMenu.Stays);

        // The other launchers have three places.
        var full = await PlanAsync(bay, Hdd(Item(Third, N, P)), left, "+OPL4");
        Assert.Empty(full.Changes);
        Assert.Equal("Free HDBoot's item One still starts from the old partition. That works.", Assert.Single(full.Stays).Why);
    }

    [Fact]
    public async Task AfterTwoMovesAnItemHasTwoPathsToTheFileWithLeave()
    {
        const string Third = "hdd0:+OPL3" + Opl;

        Assert.Equal([Third, N], await ItemAsync([N, P], ["+OPL2", "+OPL"], "+OPL3", pathsMayGo: true));
        Assert.Equal([Third, N], await ItemAsync([P, N], ["+OPL2", "+OPL"], "+OPL3", pathsMayGo: true));
        Assert.Equal([Third, N], await ItemAsync([Third, N, P], ["+OPL2", "+OPL"], "+OPL3", pathsMayGo: true));
        Assert.Equal(["mass:/A.ELF", Third, N], await ItemAsync(["mass:/A.ELF", P, N], ["+OPL2", "+OPL"], "+OPL3", pathsMayGo: true));

        // An item the first move left alone names only the oldest one, which stays its next choice.
        Assert.Equal([Third, P], await ItemAsync([P], ["+OPL2", "+OPL"], "+OPL3", pathsMayGo: true));
        Assert.Empty(await ItemAsync([Third, P], ["+OPL2", "+OPL"], "+OPL3", pathsMayGo: true));

        // The partitions OPL left may name the one it went back to.
        Assert.Equal([P, N], await ItemAsync([N, P], ["+OPL2", "+OPL"], "+OPL"));
        Assert.Empty(await ItemAsync([P], ["+OPL"], "+OPL"));
    }

    [Fact]
    public async Task WithoutAFreePlaceTheOldPathGoesOnlyWithLeave()
    {
        var setup = Hdd(Item("mass:/A.ELF", "mc?:/A.ELF", P));

        var kept = await PlanAsync(setup);
        var replaced = await PlanAsync(setup, pathsMayGo: true);

        Assert.Empty(kept.Changes);
        var stays = Assert.Single(kept.Stays);
        Assert.Equal("One", stays.Items);
        Assert.Equal("Free HDBoot", stays.Menu?.Launcher);
        Assert.Equal("Free HDBoot's item One still starts from the old partition. That works.", stays.Why);
        Assert.Empty(replaced.Stays);
        Assert.Equal(Item("mass:/A.ELF", "mc?:/A.ELF", N), TextOf(replaced));
    }

    [Fact]
    public async Task ThoseThatStayAreNamedBesideTheOnesThatChange()
    {
        static string Full(int number, string name) =>
            "name_OSDSYS_ITEM_" + number + " = " + name + "\npath1_OSDSYS_ITEM_" + number + " = mass:/A.ELF\npath2_OSDSYS_ITEM_" + number + " = mc?:/A.ELF\npath3_OSDSYS_ITEM_" + number + " = " + P + "\n";
        var text = "CNF_version = 1\nhacked_OSDSYS = 1\nLK_Auto_E1 = mass:/A.ELF\nLK_Auto_E2 = mc?:/A.ELF\nLK_Auto_E3 = " + P + "\nLK_Cross_E1 = " + P + "\n"
            + Full(1, "One") + Full(2, "Two") + "name_OSDSYS_ITEM_3 = Three\npath1_OSDSYS_ITEM_3 = " + P + "\n";

        var plan = await PlanAsync(Hdd(text));

        Assert.Equal(["Three", "OPNPS2LD.ELF (Cross)"], Assert.Single(plan.Changes).Items);
        var stays = Assert.Single(plan.Stays);
        Assert.Equal("One, Two and OPNPS2LD.ELF (no button)", stays.Items);
        Assert.Equal("Free HDBoot's items One and Two and entry for no button still start from the old partition. That works.", stays.Why);
    }

    [Fact]
    public async Task EveryOtherByteStays()
    {
        // Spaces and none, an empty path line, an indented key, an item's lines apart, a driver, another setting, a comment.
        const string Before =
            "CNF_version = 1\r\n# " + P + "\r\nhacked_OSDSYS=1\r\nLOAD_IRX_E1 = " + P + "\r\nESR_Path_E1 = " + P + "\r\n"
            + "  path1_OSDSYS_ITEM_4   =\t" + P + "\r\nLK_Cross_E2=" + P + "\r\nLK_Cross_E1 = \r\n\r\nname_OSDSYS_ITEM_4 = Four \r\nLK_L1_E1 = OSDSYS\r\n"
            + "path2_OSDSYS_ITEM_5 = " + P + "\r\npath1_OSDSYS_ITEM_5 = \r\npath3_OSDSYS_ITEM_5 =\r\nname_OSDSYS_ITEM_5 = Five\r\narg_OSDSYS_ITEM_5 = " + P + "\r\narg_OSDSYS_ITEM_5 = -x\r\n";
        const string After =
            "CNF_version = 1\r\n# " + P + "\r\nhacked_OSDSYS=1\r\nLOAD_IRX_E1 = " + P + "\r\nESR_Path_E1 = " + P + "\r\n"
            + "  path1_OSDSYS_ITEM_4   =\t" + N + "\r\n  path2_OSDSYS_ITEM_4   =\t" + P + "\r\nLK_Cross_E2=" + N + "\r\nLK_Cross_E1 = \r\nLK_Cross_E3=" + P
            + "\r\n\r\nname_OSDSYS_ITEM_4 = Four \r\nLK_L1_E1 = OSDSYS\r\n"
            + "path2_OSDSYS_ITEM_5 = " + N + "\r\npath1_OSDSYS_ITEM_5 = \r\npath3_OSDSYS_ITEM_5 =" + P + "\r\nname_OSDSYS_ITEM_5 = Five\r\narg_OSDSYS_ITEM_5 = " + P + "\r\narg_OSDSYS_ITEM_5 = -x\r\n";

        Assert.Equal(After, TextOf(await PlanAsync(Hdd(Before))));

        // An argument goes too with leave.
        Assert.Equal(After.Replace("arg_OSDSYS_ITEM_5 = " + P, "arg_OSDSYS_ITEM_5 = " + N, StringComparison.Ordinal), TextOf(await PlanAsync(Hdd(Before), pathsMayGo: true)));
    }

    [Theory]
    [InlineData("\r\n")]
    [InlineData("\n")]
    [InlineData("\r")]
    public async Task TheLineEndingsStay(string ending)
    {
        var before = Item(P).Replace("\r\n", ending, StringComparison.Ordinal);
        var after = Item(N, P).Replace("\r\n", ending, StringComparison.Ordinal);
        Assert.Equal(after, TextOf(await PlanAsync(Hdd(before))));

        // The item's last path line is the file's last, with no ending.
        var last = "CNF_version = 1" + ending + "hacked_OSDSYS = 1" + ending + "name_OSDSYS_ITEM_1 = One" + ending + "path1_OSDSYS_ITEM_1 = ";
        Assert.Equal(last + N + ending + "path2_OSDSYS_ITEM_1 = " + P, TextOf(await PlanAsync(Hdd(last + P))));
    }

    [Fact]
    public async Task OsdMenuTakesAnyNumberOfPathsAndItsOwnForm()
    {
        const string Before = "OSDSYS_custom_menu = 1\nname_OSDSYS_ITEM_1 = One\npath1_OSDSYS_ITEM_1 = mass:/A.ELF\npath2_OSDSYS_ITEM_1 = mc?:/A.ELF\n"
            + "path3_OSDSYS_ITEM_1 = hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF\narg_OSDSYS_ITEM_1 = hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF\nname_OSDSYS_ITEM_2 = $!hdd0:+OPL\n";
        const string After = "OSDSYS_custom_menu = 1\nname_OSDSYS_ITEM_1 = One\npath1_OSDSYS_ITEM_1 = mass:/A.ELF\npath2_OSDSYS_ITEM_1 = mc?:/A.ELF\n"
            + "path3_OSDSYS_ITEM_1 = hdd0:+OPL2/APPS/OPL/OPNPS2LD.ELF\npath4_OSDSYS_ITEM_1 = hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF\n"
            + "arg_OSDSYS_ITEM_1 = hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF\nname_OSDSYS_ITEM_2 = $!hdd0:+OPL\n";

        var plan = await PlanAsync(Read(("fmcb", HosdMenu, Before)));

        Assert.Equal("HOSDMenu", Assert.Single(plan.Changes).Menu.Launcher);
        Assert.Equal(After, TextOf(plan));

        // Both forms name the same file.
        var both = Before.Replace("mc?:/A.ELF", N, StringComparison.Ordinal);
        Assert.Equal(["mass:/A.ELF", N, "hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF"], OsdMenuPaths(TextOf(await PlanAsync(Read(("fmcb", HosdMenu, both)), pathsMayGo: true))));

        static IReadOnlyList<string> OsdMenuPaths(string text) => MenuFile.Parse(MenuFamily.OsdMenu, Latin1(text)).Items[0].Paths;
    }

    // A program is told one file and has no next choice, so it goes on with the old one until the new one is surely there for it.
    [Fact]
    public async Task AnArgumentChangesOnlyWithLeaveAndWhereTheNewPartitionHasTheFile()
    {
        static string Text(string path, string arg) => "name_OSDSYS_ITEM_1 = One\npath1_OSDSYS_ITEM_1 = " + path + "\narg_OSDSYS_ITEM_1 = " + arg + "\n";
        const string Now = "hdd0:+OPL2/APPS/OPL/OPNPS2LD.ELF";
        const string Old = "hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF";
        SetupSnapshot Setup(string path, string arg) => Read(("fmcb", OsdMenu1, Text(path, arg)));

        var kept = await PlanAsync(Setup("mass:/A.ELF", Old));
        Assert.Empty(kept.Changes);
        Assert.Equal(("One", "OSDMenu's item One still uses a file in the old partition. That works."), (Assert.Single(kept.Stays).Items, kept.Stays[0].Why));
        Assert.False(kept.Stays[0].StartsFromOld);
        var changed = await PlanAsync(Setup("mass:/A.ELF", Old), pathsMayGo: true);
        Assert.Empty(changed.Stays);
        Assert.Equal(Text("mass:/A.ELF", Now), TextOf(changed));

        // An item whose path changes says the same of its argument, and so does the next plan.
        kept = await PlanAsync(Setup(Old, Old));
        Assert.Equal(["One"], Assert.Single(kept.Changes).Items);
        Assert.Contains("\narg_OSDSYS_ITEM_1 = " + Old + "\n", TextOf(kept), StringComparison.Ordinal);
        var next = await PlanAsync(Read(("fmcb", OsdMenu1, TextOf(kept))));
        Assert.Empty(next.Changes);
        Assert.Equal("OSDMenu's item One still uses a file in the old partition. That works.", Assert.Single(kept.Stays).Why);
        Assert.Equal((kept.Stays[0].Items, kept.Stays[0].Why), (Assert.Single(next.Stays).Items, next.Stays[0].Why));

        // Two such, beside one that has no free place left: a line for each kind.
        const string Two = "name_OSDSYS_ITEM_{0} = {1}\npath1_OSDSYS_ITEM_{0} = mass:/A.ELF\narg_OSDSYS_ITEM_{0} = " + Old + "\n";
        var two = await PlanAsync(Read(("fmcb", OsdMenu1, string.Format(System.Globalization.CultureInfo.InvariantCulture, Two, 1, "One") + string.Format(System.Globalization.CultureInfo.InvariantCulture, Two, 2, "Two"))));
        Assert.Equal("OSDMenu's items One and Two still use a file in the old partition. That works.", Assert.Single(two.Stays).Why);

        // A file the new partition hasn't stays the old one's, with nothing to say.
        foreach (var leave in new[] { false, true })
        {
            var none = await PlanAsync(Setup("mass:/A.ELF", "hdd0:+OPL/APPS/OPL/OTHER.ELF"), leave);
            Assert.Empty(none.Changes);
            Assert.Empty(none.Stays);
        }
    }

    [Fact]
    public async Task EachMenuIsAskedForItsOwnLauncher()
    {
        var setup = Read(("fmcb", FreeHdBootCnf, Item("mass:/A.ELF", "mc?:/A.ELF", P)), ("ps2bbl", Ps2bbl, "LK_AUTO_E1 = mass:/A.ELF\nLK_AUTO_E2 = mc?:/A.ELF\nLK_AUTO_E3 = " + P + "\n"));
        using var bay = Holding("+OPL2", OplsFiles);
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);

        var plan = await OplMenus.PlanAsync(client, setup, ["+OPL"], "+OPL2", menu => menu.Launcher == "PS2BBL", CancellationToken.None);

        Assert.Equal("PS2BBL", Assert.Single(plan.Changes).Menu.Launcher);
        Assert.Equal("Free HDBoot", Assert.Single(plan.Stays).Menu?.Launcher);
    }

    // One byte more than Loadout Bay reads, and it would count the PS2's whole start-up as unread.
    [Fact]
    public async Task AFileThatWouldBeLongerThanLoadoutBayReadsStaysAsItIs()
    {
        static string Text(int length)
        {
            var text = "name_OSDSYS_ITEM_1 = One\npath1_OSDSYS_ITEM_1 = " + P + "\nname_OSDSYS_ITEM_2 = Two\npath1_OSDSYS_ITEM_2 = " + P + "\n#";
            return text + new string('x', length - text.Length);
        }

        var more = ("path2_OSDSYS_ITEM_1 = " + P + "\n+").Length * 2;
        var fits = await PlanAsync(Read(("fmcb", OsdMenu1, Text(SetupSaver.MaxMenuBytes - more))));
        Assert.Equal(SetupSaver.MaxMenuBytes, Assert.Single(Assert.Single(fits.Changes).Files).Value!.Length);

        var over = await PlanAsync(Read(("fmcb", OsdMenu1, Text(SetupSaver.MaxMenuBytes - more + 1))));
        Assert.Empty(over.Changes);
        var stays = Assert.Single(over.Stays);
        Assert.Equal("One and Two", stays.Items);
        Assert.Equal("OSDMENU.CNF is too long to change, so its items go on starting from the old partition. That works.", stays.Why);
        Assert.False(stays.StartsFromOld);

        // The second file of a menu alone.
        var long2 = Item(P) + "#" + new string('x', SetupSaver.MaxMenuBytes - Item(P).Length - 10);
        var both = await PlanAsync(Read(("fmcb", FreeMcBootStick, Item(P)), ("fmcb", FreeMcBoot1, long2)));
        Assert.Empty(both.Changes);
        Assert.StartsWith("FREEMCB.CNF is too long to change, ", Assert.Single(both.Stays).Why, StringComparison.Ordinal);

        // PS2BBL has no items but buttons.
        var button = "LK_AUTO_E1 = " + P + "\n#";
        var ps2bbl = await PlanAsync(Read(("ps2bbl", Ps2bbl, button + new string('x', SetupSaver.MaxMenuBytes - button.Length - 10))));
        Assert.Equal("CONFIG.INI is too long to change, so its buttons go on starting from the old partition. That works.", Assert.Single(ps2bbl.Stays).Why);
    }

    // That they go on working is said only where each of them starts a file that is there from the partition OPL left last.
    [Fact]
    public async Task ALongMenuWithAnItemThatDoesntStartFromTheOldPartitionPromisesNothing()
    {
        var text = "name_OSDSYS_ITEM_1 = One\npath1_OSDSYS_ITEM_1 = " + P + "\nname_OSDSYS_ITEM_2 = Two\npath1_OSDSYS_ITEM_2 = mass:/A.ELF\narg_OSDSYS_ITEM_2 = " + P + "\n#";

        var over = await PlanAsync(Read(("fmcb", OsdMenu1, text + new string('x', SetupSaver.MaxMenuBytes - text.Length))), pathsMayGo: true);

        Assert.Empty(over.Changes);
        Assert.Equal(("One and Two", "OSDMENU.CNF would be longer than the 32 KB Loadout Bay reads, so it stays as it is."), (Assert.Single(over.Stays).Items, over.Stays[0].Why));
    }

    // Four by name, those that stay as those that change; more are counted.
    [Fact]
    public async Task ItemsAreNamedAlikeInBothLists()
    {
        static string Full(int count) => "CNF_version = 1\nhacked_OSDSYS = 1\n" + string.Concat(Enumerable.Range(1, count).Select(at =>
            "name_OSDSYS_ITEM_" + at + " = I" + at + "\npath1_OSDSYS_ITEM_" + at + " = mass:/A.ELF\npath2_OSDSYS_ITEM_" + at + " = mc?:/A.ELF\npath3_OSDSYS_ITEM_" + at + " = " + P + "\n"));

        var four = Assert.Single((await PlanAsync(Hdd(Full(4)))).Stays);
        Assert.Equal("I1, I2, I3 and I4", four.Items);
        Assert.Equal("Free HDBoot's items I1, I2, I3 and I4 still start from the old partition. That works.", four.Why);
        Assert.Equal("I1, I2, I3 and 2 more", Assert.Single((await PlanAsync(Hdd(Full(5)))).Stays).Items);
    }

    [Fact]
    public async Task Ps2bblsButtonsAreRepointed()
    {
        const string Before = "SKIP_PS2LOGO = 1\nLK_AUTO_E1 = " + P + "\nLOAD_IRX_E1 = " + P + "\nLK_R1_E1 = mass:/A.ELF\nLK_R1_E2 = mc?:/A.ELF\nLK_R1_E3 = " + P + "\n";

        var plan = await PlanAsync(Read(("ps2bbl", Ps2bbl, Before)));

        Assert.Equal(["OPNPS2LD.ELF (no button)"], Assert.Single(plan.Changes).Items);
        Assert.Equal(Before.Replace("LK_AUTO_E1 = " + P + "\n", "LK_AUTO_E1 = " + N + "\nLK_AUTO_E2 = " + P + "\n", StringComparison.Ordinal), TextOf(plan));
        Assert.Equal("PS2BBL's R1 button still starts from the old partition. That works.", Assert.Single(plan.Stays).Why);
    }

    [Fact]
    public async Task AButtonIsNamedByWhatItStarts()
    {
        const string Bay = "hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf";
        const string Text = "LK_AUTO_E1 = mass:/A.ELF\nLK_AUTO_E2 = " + Bay + "\nLK_L2_E1 = " + P + "\nNAME_L2 = Games\n";
        var setup = Read(("ps2bbl", Ps2bbl, Text)) with { Apps = [new Loadout.Apps.PsApp("Loadout-Bay", "Loadout Bay for PS2", "loadout-bay.elf", 0, null, null, null, false, true, []) { Path = "hdd0:+OPL/APPS/Loadout-Bay" }] };

        Assert.Equal(["Loadout Bay (no button)", "Games (L2)"], Assert.Single((await PlanAsync(setup)).Changes).Items);

        // Also in a menu Loadout doesn't change.
        setup = setup with { Files = Read(("ps2bbl", Ps2bbl, Text + "nonsense\n")).Files };
        Assert.Equal("Loadout Bay (no button) and Games (L2)", Assert.Single((await PlanAsync(setup)).Stays).Items);
    }

    [Fact]
    public async Task ArgumentsOfPs2bblExtendedStayWithTheirEntry()
    {
        const string R1 = "LK_R1_E1 = " + P + "\nARG_R1_E1 = -a\nLK_R1_E2 = mass:/A.ELF\nARG_R1_E2 = -b\n";
        const string L1 = "LK_L1_E1 = " + N + "\nLK_L1_E2 = " + P + "\n";
        var setup = Read(("ps2bbl", Ps2bbl, R1 + "LK_L1_E1 = " + P + "\n"));

        var kept = await PlanAsync(setup);
        var replaced = await PlanAsync(setup, pathsMayGo: true);

        Assert.Equal(R1 + L1, TextOf(kept));
        Assert.Equal("OPNPS2LD.ELF (R1)", Assert.Single(kept.Stays).Items);
        Assert.Equal(R1.Replace(P, N, StringComparison.Ordinal) + L1, TextOf(replaced));
        Assert.Empty(replaced.Stays);
    }

    [Fact]
    public async Task BothFilesOfFreeMcBootGoTogether()
    {
        // The same items, each file in its own form, and a button only the card's file has.
        static string Tight(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace(" = ", "=", StringComparison.Ordinal);
        var setup = Read(("fmcb", FreeMcBootStick, Item(P)), ("fmcb", FreeMcBoot1, Tight(Item(P)) + "LK_L1_E1=" + P + "\n"));

        var change = Assert.Single((await PlanAsync(setup)).Changes);

        Assert.Equal(["One", "OPNPS2LD.ELF (L1)"], change.Items);
        Assert.Equal([FreeMcBootStick, FreeMcBoot1], change.Files.Keys);
        Assert.Equal(Item(N, P), Encoding.Latin1.GetString(change.Files[FreeMcBootStick]!));
        Assert.Equal(Tight(Item(N, P)) + "LK_L1_E1=" + N + "\nLK_L1_E2=" + P + "\n", Encoding.Latin1.GetString(change.Files[FreeMcBoot1]!));

        // One file has nothing to change: it is among the menu's files, as it was.
        setup = Read(("fmcb", FreeMcBootStick, Item("mass:/A.ELF")), ("fmcb", FreeMcBoot1, Item("mass:/A.ELF") + "LK_L1_E1 = " + P + "\r\n"));
        change = Assert.Single((await PlanAsync(setup)).Changes);
        Assert.Equal(2, change.Files.Count);
        Assert.Equal(Item("mass:/A.ELF"), Encoding.Latin1.GetString(change.Files[FreeMcBootStick]!));
    }

    [Fact]
    public async Task FunTunaStartsNothingFromTheHardDisk()
    {
        var plan = await PlanAsync(Read(("funtuna", "mc0:/SYS-CONF/FUNTUNA.CNF", Item(P))), pathsMayGo: true);

        Assert.Empty(plan.Changes);
        Assert.Empty(plan.Stays);
    }

    [Fact]
    public async Task AMenuLoadoutCantReadStaysWithItsReason()
    {
        var plan = await PlanAsync(Hdd(Item(P) + "nonsense\r\n"));
        Assert.Empty(plan.Changes);
        var stays = Assert.Single(plan.Stays);
        Assert.Equal("One", stays.Items);
        Assert.Equal("Loadout can't read every line of FREEHDB.CNF, so it changes nothing in Free HDBoot's menu.", stays.Why);

        // An item that names it only by its argument is told too.
        Assert.Equal("One", Assert.Single((await PlanAsync(Hdd(Item("mass:/A.ELF") + "arg_OSDSYS_ITEM_1 = " + P + "\r\nnonsense\r\n"))).Stays).Items);

        // The old partition is named only after the line Loadout can't read, or nowhere: then there is nothing to say.
        Assert.Equal("programs", Assert.Single((await PlanAsync(Hdd(Item("mass:/A.ELF") + "nonsense\r\npath1_OSDSYS_ITEM_9 = " + P + "\r\n"))).Stays).Items);
        Assert.Empty((await PlanAsync(Hdd(Item("mass:/A.ELF") + "nonsense\r\n"))).Stays);

        // Loadout Bay couldn't read it: it may name the partition.
        var unread = Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), new SetupFile(FreeHdBootCnf, null, false, false, "It failed."));
        stays = Assert.Single((await PlanAsync(unread)).Stays);
        Assert.StartsWith("Loadout couldn't read FREEHDB.CNF", stays.Why, StringComparison.Ordinal);
        Assert.Equal(string.Empty, stays.Items);
    }

    [Fact]
    public async Task AMenuLoadoutNeverChangesStaysWithItsReason()
    {
        var item = "OSDSYS_custom_menu = 1\nname_OSDSYS_ITEM_1 = One\npath1_OSDSYS_ITEM_1 = " + P + "\n";
        SetupSnapshot[] all =
        [
            Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, Item(P)) with { Class = BayPathClass.Never, Reason = "Never." }),
            Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf) + "config_unparsed=1\n", FileOf(FreeHdBootCnf, Item(P))),
            Snapshot(LaunchersInfo("0", "fmcb|" + FreeMcBoot1) + "marker=mc0:/SYS-CONF/FMCBUINST.dat\n", FileOf(FreeMcBoot1, Item(P))),
            Snapshot(LaunchersInfo("1", "osdmbr|hdd0:__sysconf/osdmenu/OSDMBR.CNF", "fmcb|" + HosdMenu).Replace("apa_jail=0", "apa_jail=1", StringComparison.Ordinal), FileOf(HosdMenu, item)),
        ];

        Assert.All(all, setup => Assert.NotNull(StartupMenus.Of(setup).Menus[0].ReadOnly));
        foreach (var setup in all)
        {
            var plan = await PlanAsync(setup, pathsMayGo: true);
            Assert.Empty(plan.Changes);
            var stays = Assert.Single(plan.Stays);
            Assert.Equal("One", stays.Items);
            Assert.Equal(stays.Menu!.ReadOnly, stays.Why);
        }
    }

    [Fact]
    public async Task OsdMenuMbrsFileIsNamedAndLeft()
    {
        const string Mbr = "hdd0:__sysconf/osdmenu/OSDMBR.CNF";
        var plan = await PlanAsync(Read(("osdmbr", Mbr, "boot_auto = $HOSDSYS\nboot_cross = " + P + "\n")));
        Assert.Empty(plan.Changes);
        var stays = Assert.Single(plan.Stays);
        Assert.Null(stays.Menu);
        Assert.Equal("programs", stays.Items);
        Assert.Equal("OSDMBR.CNF on the hard disk still starts programs from the old partition. That works.", stays.Why);

        Assert.Empty((await PlanAsync(Read(("osdmbr", Mbr, Encoding.Latin1.GetString(Fixture("PSBBN-OSDMBR.CNF")))))).Stays);
    }

    [Fact]
    public async Task AFolderLoadoutBayCantListLeavesTheMenuAsItIs()
    {
        using var bay = Holding("+OPL2", OplsFiles);
        bay.PathListStatus = path => path.EndsWith("/OPL", StringComparison.Ordinal) ? BayWire.StatusIo : 0;
        var text = Item(P) + "name_OSDSYS_ITEM_3 = Bay\r\npath1_OSDSYS_ITEM_3 = hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf\r\n";

        var plan = await PlanAsync(bay, Hdd(text), ["+OPL"], "+OPL2");

        Assert.Empty(plan.Changes);
        var stays = Assert.Single(plan.Stays);
        Assert.Equal("One and Bay", stays.Items);
        Assert.NotEmpty(stays.Why);
        Assert.DoesNotContain("That works", stays.Why, StringComparison.Ordinal);

        // A partition that isn't there holds nothing.
        using var none = new FakeLoadoutBay();
        var empty = await PlanAsync(none, Hdd(text), ["+OPL"], "+OPL2");
        Assert.Empty(empty.Changes);
        Assert.Empty(empty.Stays);
    }

    [Fact]
    public async Task ALostConnectionIsNoPlan()
    {
        var bay = Holding("+OPL2", OplsFiles);
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        bay.Dispose();

        await Assert.ThrowsAsync<LoadoutBayException>(() => OplMenus.PlanAsync(client, Hdd(Item(P)), ["+OPL"], "+OPL2", _ => false, CancellationToken.None));
    }

    [Fact]
    public async Task BeforeTheMoveTheOldPartitionTellsWhatTheNewOneWillHold()
    {
        using var bay = Holding("+OPL", OplsFiles);
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        Task<OplMenuPlan> Before(params string[] paths) => OplMenus.PlanBeforeMoveAsync(client, Hdd(Item(paths)), ["+OPL", "+OPL0"], "+OPL2", CancellationToken.None);

        Assert.Equal(Item(N, P), TextOf(await Before(P)));

        // Looked up in the partition whose files the new one gets, also for an item that names only an older one.
        const string Oldest = "hdd0:+OPL0" + Opl;
        Assert.Equal(Item(N, Oldest), TextOf(await Before(Oldest)));
        bay.PathFolders.Add("hdd0:+OPL0");
        bay.WithFile("hdd0:+OPL0/APPS/OLD.ELF", [1]);
        Assert.Empty((await Before("hdd0:+OPL0:pfs:/APPS/OLD.ELF")).Changes);

        // The wider plan: a full item changes too, and the run may still leave it.
        Assert.Equal(Item("mass:/A.ELF", "mc?:/A.ELF", N), TextOf(await Before("mass:/A.ELF", "mc?:/A.ELF", P)));

        // Without that name the new partition holds nothing yet.
        Assert.Empty((await OplMenus.PlanAsync(client, Hdd(Item(P)), ["+OPL"], "+OPL2", _ => false, CancellationToken.None)).Changes);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => OplMenus.PlanBeforeMoveAsync(client, Hdd(Item(P)), [], "+OPL2", CancellationToken.None));
    }

    [Fact]
    public async Task ANameOnlyAnEscapedPathCarriesIsLookedUpToo()
    {
        const string App = ":pfs:/APPS/Tom & Jerry/T&J.ELF";

        Assert.Equal(["hdd0:+OPL2" + App, "hdd0:+OPL" + App], await ItemAsync(["hdd0:+OPL" + App], ["+OPL"], "+OPL2", files: ["APPS/Tom %26 Jerry/T%26J.ELF"]));
    }

    [Fact]
    public async Task APathTooLongForLoadoutBaysGuardStays()
    {
        // 255 characters: one more with +OPL2, which would leave the whole start-up unread to the guard.
        var inner = "APPS/" + string.Join('/', Enumerable.Repeat(new string('a', 60), 3)) + "/";
        inner += new string('b', 255 - "hdd0:+OPL:pfs:/".Length - inner.Length - 4) + ".ELF";
        var value = "hdd0:+OPL:pfs:/" + inner;
        Assert.Equal(255, value.Length);
        using var bay = Holding("+OPL2", inner);

        var plan = await PlanAsync(bay, Hdd(Item(value)), ["+OPL"], "+OPL2", pathsMayGo: true);

        Assert.Empty(plan.Changes);
        Assert.Equal("Free HDBoot's item One still starts from the old partition. That works.", Assert.Single(plan.Stays).Why);
    }

    [Fact]
    public async Task MoreFilesThanLoadoutBaysGuardKeepsLeaveTheMenuAsItIs()
    {
        static SetupSnapshot With(int launched) => Snapshot(
            LaunchersInfo("1", "fmcb|" + FreeHdBootCnf) + string.Concat(Enumerable.Range(0, launched).Select(at => "launch=mass0:/" + at + ".ELF\n")), FileOf(FreeHdBootCnf, Item(P)));

        Assert.Single((await PlanAsync(With(MenuSession.GuardListMax - 1))).Changes);
        var full = await PlanAsync(With(MenuSession.GuardListMax));
        Assert.Empty(full.Changes);
        Assert.Equal(SetupSaver.TooManyFiles, Assert.Single(full.Stays).Why);

        // What one menu adds counts for the next.
        var both = Snapshot(
            LaunchersInfo("1", "fmcb|" + FreeHdBootCnf, "ps2bbl|" + Ps2bbl) + string.Concat(Enumerable.Range(0, MenuSession.GuardListMax - 1).Select(at => "launch=mass0:/" + at + ".ELF\n")),
            FileOf(FreeHdBootCnf, Item(P)), FileOf(Ps2bbl, "LK_R1_E1 = hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf\n"));
        var one = await PlanAsync(both);
        Assert.Equal("Free HDBoot", Assert.Single(one.Changes).Menu.Launcher);
        Assert.Equal("PS2BBL", Assert.Single(one.Stays).Menu?.Launcher);
    }

    [Fact]
    public void ATextThatNoLongerReadsAsItsMenuIsNoChange()
    {
        static OplMenus.Launchers Menu(string text) => new(MenuFile.Parse(MenuFamily.FreeHdBoot, Latin1(text)), null, Latin1(text));
        static OplMenus.Launchers Buttons(string text) => new(null, Ps2bblFile.Parse(Latin1(text)), Latin1(text));
        var before = Menu(Item(P));

        Assert.True(OplMenus.StillReads(before, Menu(Item(N, P))));
        Assert.False(OplMenus.StillReads(before, Menu(Item(N, P) + "nonsense\r\n")));
        Assert.False(OplMenus.StillReads(before, Menu(Item(N, P).Replace("= One", "= Two", StringComparison.Ordinal))));
        Assert.False(OplMenus.StillReads(before, Menu(Item(N, P).Replace("ITEM_1", "ITEM_3", StringComparison.Ordinal))));
        Assert.False(OplMenus.StillReads(before, Menu(Item("hdd0:+OPL2:xfs:/A.ELF", P))));
        Assert.True(OplMenus.StillReads(Buttons("LK_R1_E1 = " + P), Buttons("LK_R1_E1 = " + N)));
        Assert.False(OplMenus.StillReads(Buttons("LK_R1_E1 = " + P), Buttons("LK_L1_E1 = " + N)));
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public async Task ThereAndBackOnEveryLaunchersFile(string fixture, string kind, string path)
    {
        const string Old = "hdd0:+OPL:pfs:/";
        foreach (var pathsMayGo in new[] { false, true })
        {
            foreach (var before in new[] { Encoding.Latin1.GetString(Bytes(fixture)), OnOldPartition(fixture) })
            {
                var setup = Read((kind, path, before));
                var named = Lists(setup).SelectMany(list => list.Paths).Where(value => value.StartsWith(Old, StringComparison.Ordinal)).Select(value => value[Old.Length..]).Distinct().ToList();
                using var bay = Holding("+OPL2", named);
                foreach (var file in named)
                {
                    bay.WithFile("hdd0:+OPL/" + file, [1]);
                }

                var there = await PlanAsync(bay, setup, ["+OPL"], "+OPL2", pathsMayGo);
                Assert.Equal(named.Count > 0, there.Changes.Count + there.Stays.Count > 0);
                var after = there.Changes.Count == 0 ? before : TextOf(there);
                HasTheRule(setup, Read((kind, path, after)), "+OPL", "+OPL2", pathsMayGo);
                OnlyPathsChanged(before, after);
                Assert.True(there.Changes.Count == 0 || !BayWays.Refuses(setup, there.Changes[0].Files));

                // At rest.
                var second = await PlanAsync(bay, Read((kind, path, after)), ["+OPL"], "+OPL2", pathsMayGo);
                Assert.Empty(second.Changes);
                Assert.Equal(there.Stays.Select(stay => stay.Items), second.Stays.Select(stay => stay.Items));

                var switched = await PlanAsync(bay, Read((kind, path, after)), ["+OPL2", "+OPL"], "+OPL", pathsMayGo);
                var back = switched.Changes.Count == 0 ? after : TextOf(switched);
                HasTheRule(Read((kind, path, after)), Read((kind, path, back)), "+OPL2", "+OPL", pathsMayGo);
                OnlyPathsChanged(after, back);
                Assert.Empty((await PlanAsync(bay, Read((kind, path, back)), ["+OPL2"], "+OPL", pathsMayGo)).Changes);
            }
        }
    }

    [Fact]
    public async Task AFreeHdBootMenuKeepsItsWayToLoadoutBay()
    {
        var setup = Hdd(Encoding.Latin1.GetString(SetupFixture("FREEHDB-console-bay.CNF")));

        var plan = await PlanAsync(setup);

        var change = Assert.Single(plan.Changes);
        Assert.Empty(plan.Stays);
        Assert.Contains("Loadout Bay", change.Items);
        Assert.False(BayWays.Refuses(setup, change.Files));

        // Also from the partition OPL uses then, and back on the first path only: the same way both times.
        var moved = Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf).Replace("=+OPL\n", "=+OPL2\n", StringComparison.Ordinal) + "bay=hdd0:+OPL2/APPS/Loadout-Bay/loadout-bay.elf\n", setup.File(FreeHdBootCnf));
        Assert.False(BayWays.Refuses(moved, change.Files));
        Assert.True(BayWays.Sure(moved.With(change.Files)));
    }

    // The plan of a run, by what its question named.
    private static async Task<OplMenuPlan> RunAsync(SetupSnapshot setup, OplMenuPlan question, bool pathsMayGo = true)
    {
        using var bay = Holding("+OPL2", OplsFiles);
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        return await OplMenus.PlanAsync(client, setup, ["+OPL"], "+OPL2", _ => pathsMayGo, CancellationToken.None, question.Changes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARunChangesTheItemsItsQuestionNamedAndNoOther(bool pathsMayGo)
    {
        const string Hdl = "hdd0:+OPL:pfs:/APPS/HDLGameInstaller/HDLGameInstaller.elf";
        var asked = await PlanAsync(Hdd(MenuText("One|" + P)), pathsMayGo: true);
        var plan = await RunAsync(Hdd(MenuText("Two|" + Hdl, "One|" + P)), asked, pathsMayGo);

        Assert.Equal(["One"], Assert.Single(plan.Changes).Items);
        var items = MenuFile.Parse(MenuFamily.FreeHdBoot, Latin1(TextOf(plan))).Items;
        Assert.Equal([Hdl], items[0].Paths);
        Assert.Equal([N, P], items[1].Paths);
        var stays = Assert.Single(plan.Stays);
        Assert.Equal(("Two", "Free HDBoot's item Two still starts from the old partition. That works.", true), (stays.Items, stays.Why, stays.StartsFromOld));
    }

    [Fact]
    public async Task ARunLeavesTheArgumentOfAnItemItsQuestionDidntName()
    {
        var setup = Read(("fmcb", OsdMenu1, "name_OSDSYS_ITEM_1 = Two\npath1_OSDSYS_ITEM_1 = mass:/A.ELF\narg_OSDSYS_ITEM_1 = hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF\n"));
        Assert.Equal(["Two"], Assert.Single((await PlanAsync(setup, pathsMayGo: true)).Changes).Items);
        var plan = await RunAsync(setup, new OplMenuPlan([], []));

        Assert.Empty(plan.Changes);
        Assert.Equal("OSDMenu's item Two still uses a file in the old partition. That works.", Assert.Single(plan.Stays).Why);
    }

    [Fact]
    public async Task ARunLeavesAButtonItsQuestionDidntNameAndKnowsOneByItsKey()
    {
        var asked = await PlanAsync(Read(("ps2bbl", Ps2bbl, "LK_CROSS_E1 = " + P + "\r\n")), pathsMayGo: true);
        var plan = await RunAsync(Read(("ps2bbl", Ps2bbl, "LK_CROSS_E1 = " + P + "\r\nLK_CIRCLE_E1 = " + P + "\r\n")), asked);

        Assert.Equal("LK_CROSS_E1 = " + N + "\r\nLK_CROSS_E2 = " + P + "\r\nLK_CIRCLE_E1 = " + P + "\r\n", TextOf(plan));
        Assert.Contains("still start", Assert.Single(plan.Stays).Why, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARunChangesNothingOfAMenuItsQuestionLeftAlone()
    {
        // Named for another launcher, or for the same one's file elsewhere.
        var asked = await PlanAsync(Hdd(Item(P)), pathsMayGo: true);
        Assert.Empty((await RunAsync(Read(("fmcb", FreeMcBoot1, Item(P))), asked)).Changes);
        Assert.Empty((await RunAsync(Hdd(Item(P)), OplMenuPlan.None)).Changes);
        Assert.Single((await RunAsync(Hdd(Item(P)), asked)).Changes);
    }

    [Fact]
    public async Task WhatThePartitionDoesntHaveIsToldAndStays()
    {
        const string Nhddl = "hdd0:+OPL:pfs:/APPS/NHDDL/nhddl.elf";
        var plan = await PlanAsync(Hdd(MenuText("NHDDL|" + Nhddl, "One|" + P, "Other|mass:/APPS/NHDDL/nhddl.elf")));

        var missing = Assert.Single(plan.NotThere);
        Assert.Equal(("Free HDBoot", "NHDDL"), (missing.Menu.Launcher, Assert.Single(missing.Items)));
        Assert.Equal(["One"], Assert.Single(plan.Changes).Items);
        Assert.Equal("nhddl.elf (Cross)", Assert.Single(Assert.Single((await PlanAsync(Read(("ps2bbl", Ps2bbl, "LK_CROSS_E1 = " + Nhddl + "\r\n")))).NotThere).Items), ignoreCase: true);
    }

    // The items and buttons of the one menu read, each with its paths.
    private static List<(string Name, IReadOnlyList<string> Paths)> Lists(SetupSnapshot setup)
    {
        var menu = Assert.Single(StartupMenus.Of(setup).Menus);
        return [.. (menu.Menu?.Items ?? []).Select(item => (item.Name, item.Paths)), .. (menu.Menu?.Buttons ?? menu.Buttons!.Entries).Select(button => (button.Key, button.Paths))];
    }

    // The rule said another way: the programs an item starts, wherever they lie, stay in their order; one with nothing in the
    // partition OPL left is as it was; with room, each file there starts from the new one, the old one right behind it.
    private static void HasTheRule(SetupSnapshot before, SetupSnapshot after, string from, string to, bool pathsMayGo)
    {
        var (old, now) = ("hdd0:" + from + ":pfs:/", "hdd0:" + to + ":pfs:/");
        string Plain(string path) => path.StartsWith(old, StringComparison.Ordinal) ? path[old.Length..] : path.StartsWith(now, StringComparison.Ordinal) ? path[now.Length..] : path;
        var most = before.Info.Launchers[0].ConfigPath == OsdMenu1 ? int.MaxValue : 3;
        Assert.Equal(Lists(before).Select(list => list.Name), Lists(after).Select(list => list.Name));
        foreach (var (was, item) in Lists(before).Zip(Lists(after)))
        {
            var files = was.Paths.Where(path => path.StartsWith(old, StringComparison.Ordinal)).Select(Plain).Distinct().ToList();
            var all = was.Paths.Select(Plain).Distinct().ToList();
            Assert.Equal(all, item.Paths.Select(Plain).Distinct());
            if (files.Count == 0)
            {
                Assert.Equal(was.Paths, item.Paths);
            }
            else if (was.Paths.Count(path => !files.Contains(Plain(path))) + (2 * files.Count) <= Math.Max(most, was.Paths.Count))
            {
                Assert.All(files, file => Assert.Equal(now + file, item.Paths[item.Paths.ToList().IndexOf(old + file) - 1]));
            }
            else if (pathsMayGo)
            {
                Assert.All(files, file => Assert.Contains(now + file, item.Paths));
                Assert.True(item.Paths.Count <= Math.Max(most, was.Paths.Count));
            }
            else
            {
                Assert.Equal(was.Paths, item.Paths);
            }
        }
    }

    // Line by line: the same lines, but the values of path lines, and path lines more.
    private static void OnlyPathsChanged(string before, string after)
    {
        var olds = before.Split('\n');
        var at = 0;
        foreach (var line in after.Split('\n'))
        {
            if (at < olds.Length && (line == olds[at] || (IsPath(line) && line.Split('=')[0] == olds[at].Split('=')[0])))
            {
                at++;
                continue;
            }

            Assert.True(IsPath(line), line);
        }

        Assert.Equal(olds.Length, at);
        static bool IsPath(string line) => line.StartsWith("path", StringComparison.Ordinal) || line.StartsWith("LK_", StringComparison.Ordinal);
    }

    // ---- Before the old partition is removed ----

    private static async Task<OplMenuPlan> WithoutAsync(SetupSnapshot setup, params string[] files)
    {
        using var bay = Holding("+OPL2", files.Length > 0 ? files : OplsFiles);
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        return await OplMenus.PlanWithoutAsync(client, setup, "+OPL", "+OPL2", CancellationToken.None);
    }

    private const string Other = "hdd0:+OPL:pfs:/APPS/OTHER/other.elf";
    private const string Third = "hdd0:+OPL3" + Opl;

    // Whatever it starts that the new partition has too is started from there alone; what only the old one has stays, to be named as lost.
    [Theory]
    [InlineData(new[] { N, P }, new[] { N })]
    [InlineData(new[] { P }, new[] { N })]
    [InlineData(new[] { P, N }, new[] { N })]
    [InlineData(new[] { "mass:/A.ELF", P, "mc?:/B.ELF" }, new[] { "mass:/A.ELF", N, "mc?:/B.ELF" })]
    [InlineData(new[] { P, "mass:/A.ELF", "mc?:/B.ELF" }, new[] { N, "mass:/A.ELF", "mc?:/B.ELF" })]
    [InlineData(new[] { N, Third, P }, new[] { N, Third })]
    [InlineData(new[] { N, P, Other }, new[] { N, Other })]
    [InlineData(new[] { Other }, new string[0])]
    [InlineData(new[] { N, Third }, new string[0])]
    public async Task BeforeItIsRemovedNoItemNamesTheOldPartitionWhereTheNewOneHasTheFile(string[] paths, string[] after)
    {
        var plan = await WithoutAsync(Hdd(Item(paths)));

        Assert.Equal(after, plan.Changes.Count == 0 ? [] : PathsOf(TextOf(plan)));
        Assert.Equal(after.Length == 0, plan.Changes.Count == 0);

        // Then nothing is left to do.
        if (after.Length > 0)
        {
            Assert.Empty((await WithoutAsync(Hdd(TextOf(plan)))).Changes);
        }
    }

    // Nor a KELF, of which only the first is ever tried.
    [Theory]
    [InlineData("K", "k")]
    [InlineData("k|K", "k")]
    [InlineData("K|k", "k")]
    [InlineData("m|k|K", "m|k")]
    public async Task BeforeItIsRemovedNoKelfInItIsNamed(string before, string after) =>
        Assert.Equal(Kelfs(after), TextOf(await WithoutAsync(Read(("ps2bbl", Ps2bbl, Kelfs(before))))));

    // The same by what the page's read knows, with nothing asked of the PS2.
    [Fact]
    public async Task ThePagesReadTellsTheSame()
    {
        Loadout.Apps.PsAppFile File(string path) => new(path, 1);
        var setup = Hdd(Item(P, "mass:/A.ELF", "mc?:/B.ELF")) with
        {
            Apps = [new Loadout.Apps.PsApp("OPL", "OPL", "OPNPS2LD.ELF", 1, null, null, null, false, false, []) { Path = "hdd0:+OPL2/APPS/OPL", Files = [File("hdd0:+OPL2/APPS/OPL/OPNPS2LD.ELF")] }],
        };

        Assert.Equal(TextOf(await WithoutAsync(setup)), TextOf(OplMenus.PlanAsRead(setup, "+OPL", "+OPL2", drops: true)));
        Assert.Empty(OplMenus.PlanAsRead(setup, "+OPL", "+OPL2", drops: false).Changes);
        Assert.Single(OplMenus.PlanAsRead(setup with { Files = Hdd(Item(P)).Files }, "+OPL", "+OPL2", drops: false).Changes);
        Assert.Empty(OplMenus.PlanAsRead(setup with { Apps = [] }, "+OPL", "+OPL2", drops: true).Changes);
    }

    // An argument, a button and PS2BBL Extended's ARG_ lines, each of which goes with its own path.
    [Fact]
    public async Task ArgumentsAndButtonsLoseTheOldPartitionToo()
    {
        const string Before = "LK_AUTO_E1 = " + N + "\nLK_AUTO_E2 = " + P + "\nLK_R1_E1 = " + N + "\nARG_R1_E1 = -a\nLK_R1_E2 = " + P + "\nARG_R1_E2 = -a\nLK_R1_E3 = mass:/A.ELF\nARG_R1_E3 = -b\nLK_L1_E1 = " + P + "\nARG_L1_E1 = -c\n";
        var text = TextOf(await WithoutAsync(Read(("ps2bbl", Ps2bbl, Before))));

        Assert.DoesNotContain("+OPL:", text, StringComparison.Ordinal);
        var file = Ps2bblFile.Parse(Latin1(text));
        Assert.True(file.Strict);
        string PathsOf(string key) => string.Join(',', file.Entries.Single(entry => entry.Key == key).Paths);
        Assert.Equal((N, N + ",mass:/A.ELF", N), (PathsOf("AUTO"), PathsOf("R1"), PathsOf("L1")));
        Assert.Contains("ARG_R1_E1 = -a\n", text, StringComparison.Ordinal);
        Assert.Contains("ARG_R1_E3 = -b\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ARG_R1_E2", text, StringComparison.Ordinal);

        const string Osd = "name_OSDSYS_ITEM_1 = One\npath1_OSDSYS_ITEM_1 = mass:/A.ELF\narg_OSDSYS_ITEM_1 = hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF\n";
        Assert.DoesNotContain("+OPL/", TextOf(await WithoutAsync(Read(("fmcb", OsdMenu1, Osd)))), StringComparison.Ordinal);
    }

    // A menu with no room for both paths, which a change of the partition left as it is, has room for the new one in the old one's place.
    [Fact]
    public async Task AMenuTooLongForBothPathsTakesTheNewOneThen()
    {
        static string Text(int length)
        {
            var text = "name_OSDSYS_ITEM_1 = One\npath1_OSDSYS_ITEM_1 = " + P + "\n#";
            return text + new string('x', length - text.Length);
        }

        var setup = Read(("fmcb", OsdMenu1, Text(SetupSaver.MaxMenuBytes - 1)));
        Assert.Empty((await PlanAsync(setup)).Changes);

        var text = TextOf(await WithoutAsync(setup));
        Assert.Equal((SetupSaver.MaxMenuBytes, false), (text.Length, text.Contains("+OPL:", StringComparison.Ordinal)));
    }
}
