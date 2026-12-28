using System.Text;
using Loadout.Apps;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

/// <remarks>
/// Which files are strict follows the launchers' own readers (SOURCES.txt in Setup/SetupFixtures cites them by line):
/// FreeMcBoot 1.8's launcher2.c (FunTuna's is the same), OSDMenu's patcher/src/settings.c and launcher/src/handler_osdm.c,
/// and PS2BBL's src/util.c, all of them uLaunchELF's get_CNF_string, which stops reading at a line with no <c>=</c>
/// after its key. Loadout Bay's own launchers.c is lenient (it skips such lines and any key spelling), so it judges none
/// of this.
/// </remarks>
public sealed class MenuFileTests
{
    private const string BayPath = "hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf";

    private static MenuFile Read(MenuFamily family, string text) => MenuFile.Parse(family, Latin1(text));

    private static string Text(MenuFile file) => Encoding.Latin1.GetString(file.ToBytes());

    private static byte[] Bytes(string fixture) =>
        File.Exists(Path.Combine(AppContext.BaseDirectory, "Setup", "SetupFixtures", fixture)) ? SetupFixture(fixture) : Fixture(fixture);

    private static List<string> Lines(string text) => [.. text.Split('\n')];

    private static List<int> Numbers(MenuFile file) => [.. file.Items.Select(item => item.Number)];

    private static List<string> Names(MenuFile file) => [.. file.Items.Select(item => item.Name)];

    private static bool IsItemLine(string line) =>
        line.Split('=')[0].Contains("_OSDSYS_ITEM_", StringComparison.Ordinal) && !line.TrimStart().StartsWith('#');

    [Theory]
    [InlineData("FREEHDB-1966.CNF", MenuFamily.FreeHdBoot, 11)]
    [InlineData("FREEHDB-sample.CNF", MenuFamily.FreeHdBoot, 3)]
    [InlineData("FREEMCB-1966.CNF", MenuFamily.FreeMcBoot, 8)]
    [InlineData("FUNTUNA.CNF", MenuFamily.FunTuna, 6)]
    [InlineData("UMCS-FREEMCB.CNF", MenuFamily.FreeMcBoot, 53)]
    [InlineData("PSBBN-OSDMENU.CNF", MenuFamily.OsdMenu, 5)]
    [InlineData("OSDMENU-sample.CNF", MenuFamily.OsdMenu, 3)]
    public void EveryRealFileReadsStrictly(string fixture, MenuFamily family, int items)
    {
        var bytes = Bytes(fixture);

        var file = MenuFile.Parse(family, bytes);

        Assert.True(file.Strict);
        Assert.Equal(family, file.Family);
        Assert.Equal(items, file.Items.Count);
        Assert.Equal(bytes, file.ToBytes());
    }

    [Fact]
    public void ItemsShowInNumberOrderWithGapsSkipped()
    {
        var funTuna = MenuFile.Parse(MenuFamily.FunTuna, Fixture("FUNTUNA.CNF"));
        Assert.Equal([1, 3, 97, 98, 99, 100], Numbers(funTuna));
        Assert.Equal(["uLaunchELF", "Open PS2 Loader", "Launch disc", "Reboot FunTuna", "Configure FunTuna", "Power Off console"], Names(funTuna));
        Assert.Equal(["mass:/FUNTUNA/ULE.ELF", "mc?:/BOOT/ULE.ELF", "mc?:/APPS/ULE.ELF"], funTuna.Items[0].Paths);

        // Free HDBoot's items 6 to 8 are at the end of the file, after item 100: the launcher shows them by number.
        var freeHdBoot = MenuFile.Parse(MenuFamily.FreeHdBoot, Fixture("FREEHDB-1966.CNF"));
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 98, 99, 100], Numbers(freeHdBoot));

        // FreeMcBoot tries path1, path2 and path3 in that order, whatever their lines' order.
        var paths = Read(MenuFamily.FreeMcBoot, "name_OSDSYS_ITEM_1 = One\npath2_OSDSYS_ITEM_1 = mc?:/B.ELF\npath1_OSDSYS_ITEM_1 = mc?:/A.ELF\n");
        Assert.Equal(["mc?:/A.ELF", "mc?:/B.ELF"], paths.Items[0].Paths);
    }

    [Fact]
    public void OsdMenuShowsInLineOrder()
    {
        const string Text = "name_OSDSYS_ITEM_3 = Three\npath1_OSDSYS_ITEM_3 = mc?:/THREE.ELF\n"
            + "name_OSDSYS_ITEM_1 = One\npath1_OSDSYS_ITEM_1 = mc?:/ONE.ELF\n"
            + "path1_OSDSYS_ITEM_2 = mc?:/TWO.ELF\nname_OSDSYS_ITEM_2 = Two\n";

        var osdMenu = Read(MenuFamily.OsdMenu, Text);
        Assert.True(osdMenu.Strict);
        Assert.Equal([3, 1, 2], Numbers(osdMenu));
        Assert.Equal(["mc?:/TWO.ELF"], osdMenu.Items[2].Paths);

        Assert.Equal([1, 2, 3], Numbers(Read(MenuFamily.FreeMcBoot, Text)));

        var sample = MenuFile.Parse(MenuFamily.OsdMenu, SetupFixture("OSDMENU-sample.CNF"));
        Assert.Equal(["Launch Disc", "wLaunchELF", "Shutdown"], Names(sample));
        Assert.Equal(["-nologo"], sample.Items[0].Args);
        Assert.Equal(["mc?:/BOOT/BOOT.ELF", "mmce?:/apps/wLaunchELF.elf", "usb:/apps/wLaunchELF.elf"], sample.Items[1].Paths);
    }

    [Theory]
    // FreeMcBoot builds its keys with "name_OSDSYS_ITEM_%d", "path%1d_OSDSYS_ITEM_%d" (path1 to path3) and items 1 to 100
    // and compares them with strcmp, so these aren't items to it.
    [InlineData(MenuFamily.FreeMcBoot, "name_OSDSYS_ITEM_01 = Old", new[] { 2, 3 })]
    [InlineData(MenuFamily.FreeHdBoot, "Name_OSDSYS_ITEM_1 = Old", new[] { 2, 3 })]
    [InlineData(MenuFamily.FunTuna, "path4_OSDSYS_ITEM_2 = mc?:/FOUR.ELF", new[] { 2, 3 })]
    [InlineData(MenuFamily.FreeMcBoot, "name_OSDSYS_ITEM_101 = Too far", new[] { 2, 3 })]
    [InlineData(MenuFamily.OsdMenu, "name_OSDSYS_ITEM_201 = Too far", new[] { 2, 3 })]
    // OSDMenu's launcher takes the number after a path or arg key's last _, so this is item 3's path to it.
    [InlineData(MenuFamily.OsdMenu, "path_extra_3 = mc?:/EXTRA.ELF", new[] { 2, 3 })]
    // OSDMenu's launcher finds an item's path and arg lines by their first bytes, so it doesn't read an indented one.
    [InlineData(MenuFamily.OsdMenu, "  arg_OSDSYS_ITEM_3 = -x", new[] { 2, 3 })]
    // Every launcher's reader stops at a line with no = after its key, or a key with another character than a letter, a
    // digit or _ in it: the items after it aren't read.
    [InlineData(MenuFamily.OsdMenu, "OSDSYS_scroll_menu 1", new[] { 2 })]
    [InlineData(MenuFamily.OsdMenu, "OSDSYS-scroll_menu = 1", new[] { 2 })]
    [InlineData(MenuFamily.FreeHdBoot, "LK_Auto_E1 OSDSYS", new[] { 2 })]
    public void AWrongSpellingMakesItReadOnly(MenuFamily family, string line, int[] listed)
    {
        var text = "CNF_version = 1\r\nname_OSDSYS_ITEM_2 = Two\r\npath1_OSDSYS_ITEM_2 = mc?:/TWO.ELF\r\n" + line
            + "\r\nname_OSDSYS_ITEM_3 = Three\r\npath1_OSDSYS_ITEM_3 = mc?:/THREE.ELF\r\n";

        var file = Read(family, text);

        Assert.False(file.Strict);
        Assert.Equal(listed, Numbers(file));
        Assert.Equal(["mc?:/TWO.ELF"], file.Items[0].Paths);
        Assert.Throws<InvalidOperationException>(file.ToBytes);
        Assert.Throws<InvalidOperationException>(() => file.Rename(0, "Changed"));
        Assert.Throws<InvalidOperationException>(() => file.Add("New", ["mc?:/NEW.ELF"], []));
    }

    [Fact]
    public void RenameChangesOneLine()
    {
        var before = Fixture("FREEHDB-1966.CNF");
        var file = MenuFile.Parse(MenuFamily.FreeHdBoot, before);

        var renamed = file.Rename(3, "SMS 2");

        var was = Lines(Encoding.Latin1.GetString(before));
        var now = Lines(Text(renamed));
        Assert.Equal(was.Count, now.Count);
        var changed = Enumerable.Range(0, was.Count).Where(line => was[line] != now[line]).ToList();
        var index = Assert.Single(changed);
        Assert.Equal(("name_OSDSYS_ITEM_4 = Simple Media System\r", "name_OSDSYS_ITEM_4 = SMS 2\r"), (was[index], now[index]));
        Assert.Equal("SMS 2", renamed.Items[3].Name);
        Assert.Equal(4, renamed.Items[3].Number);

        // The same name again changes nothing.
        Assert.Equal(before, file.Rename(3, "Simple Media System").ToBytes());
    }

    [Fact]
    public void RemoveTakesEveryPathAndArgLineAlong()
    {
        var sample = Encoding.Latin1.GetString(Fixture("FREEHDB-sample.CNF"));

        var removed = MenuFile.Parse(MenuFamily.FreeHdBoot, Latin1(sample)).Remove(0);

        Assert.Equal(
            sample.Replace("name_OSDSYS_ITEM_1 = Open PS2 Loader\r\npath1_OSDSYS_ITEM_1 = hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF\r\narg_OSDSYS_ITEM_1 = -x\r\n", string.Empty, StringComparison.Ordinal),
            Text(removed));
        Assert.Equal([2, 3], Numbers(removed));

        var psbbn = Encoding.Latin1.GetString(Fixture("PSBBN-OSDMENU.CNF"));
        var popsGone = MenuFile.Parse(MenuFamily.OsdMenu, Latin1(psbbn)).Remove(1);
        Assert.Equal(
            psbbn.Replace("name_OSDSYS_ITEM_2 = POPSLoader\npath1_OSDSYS_ITEM_2 = ata:/POPS/POPSLOADER.ELF\narg_OSDSYS_ITEM_2 = -page=ata\narg_OSDSYS_ITEM_2 = -titleid=POPSLOADER\n", string.Empty, StringComparison.Ordinal),
            Text(popsGone));
    }

    [Fact]
    public void MoveRenumbers1ToNAsOneBlockWhereTheFirstItemWas()
    {
        const string Before = "OSDSYS_video_mode = AUTO\n# The menu\nname_OSDSYS_ITEM_4 = Four\npath1_OSDSYS_ITEM_4 = mc?:/FOUR.ELF\n"
            + "arg_OSDSYS_ITEM_4 = -a\narg_OSDSYS_ITEM_4 = -b\nOSDSYS_scroll_menu = 1\nname_OSDSYS_ITEM_9 = Nine\n"
            + "path1_OSDSYS_ITEM_9 = mc?:/NINE.ELF\ncdrom_skip_ps2logo = 0\n";

        var moved = Read(MenuFamily.OsdMenu, Before).Move(1, 0);

        Assert.Equal(
            "OSDSYS_video_mode = AUTO\n# The menu\nname_OSDSYS_ITEM_1 = Nine\npath1_OSDSYS_ITEM_1 = mc?:/NINE.ELF\n"
            + "name_OSDSYS_ITEM_2 = Four\npath1_OSDSYS_ITEM_2 = mc?:/FOUR.ELF\narg_OSDSYS_ITEM_2 = -a\narg_OSDSYS_ITEM_2 = -b\n"
            + "OSDSYS_scroll_menu = 1\ncdrom_skip_ps2logo = 0\n",
            Text(moved));
        Assert.Equal(["-a", "-b"], moved.Items[1].Args);

        // Free HDBoot's items 6 to 8 at the end of the file join the block, and every other line stays in its order.
        var before = Encoding.Latin1.GetString(Fixture("FREEHDB-1966.CNF"));
        var file = MenuFile.Parse(MenuFamily.FreeHdBoot, Latin1(before)).Move(10, 0);
        var was = Lines(before);
        var now = Lines(Text(file));
        Assert.Equal(was.Where(line => !IsItemLine(line)), now.Where(line => !IsItemLine(line)));
        var first = was.FindIndex(IsItemLine);
        var block = now.Skip(first).TakeWhile(IsItemLine).ToList();
        Assert.Equal(was.Count(IsItemLine), block.Count);
        Assert.Equal("name_OSDSYS_ITEM_1 = Shutdown System\r", block[0]);
        Assert.Equal("path1_OSDSYS_ITEM_1 = POWEROFF\r", block[1]);
        Assert.Equal(Enumerable.Range(1, 11), Numbers(file));
        Assert.Equal("Shutdown System", file.Items[0].Name);
        Assert.Equal("wLaunchELF ISR", file.Items[8].Name);
        Assert.Equal("Restart System", file.Items[^1].Name);
        Assert.True(file.Strict);
    }

    [Fact]
    public void AddTakesTheNumberAfterTheLast()
    {
        var sample = Fixture("FREEHDB-sample.CNF");

        var added = MenuFile.Parse(MenuFamily.FreeHdBoot, sample).Add("Loadout Bay", [BayPath], []);

        var text = Encoding.Latin1.GetString(sample);
        Assert.Equal(text + "name_OSDSYS_ITEM_4 = Loadout Bay\r\npath1_OSDSYS_ITEM_4 = " + BayPath + "\r\n", Text(added));

        // The Apps page's "add Loadout Bay to the menu" writes the same lines.
        Assert.Equal(LauncherConfigs.AddBayEntry("fmcb", FreeHdBootCnf, text, BayPath)!.Value.Text, Text(added));

        // A gap below the last item stays a gap.
        var gap = Read(MenuFamily.FreeMcBoot, "name_OSDSYS_ITEM_1 = One\npath1_OSDSYS_ITEM_1 = OSDSYS\nname_OSDSYS_ITEM_5 = Five\npath1_OSDSYS_ITEM_5 = OSDSYS\n")
            .Add("Six", ["mc?:/SIX.ELF", "mass:/SIX.ELF"], []);
        Assert.Equal([1, 5, 6], Numbers(gap));
        Assert.EndsWith("name_OSDSYS_ITEM_6 = Six\npath1_OSDSYS_ITEM_6 = mc?:/SIX.ELF\npath2_OSDSYS_ITEM_6 = mass:/SIX.ELF\n", Text(gap));

        // OSDMenu shows it last, as its name line is the last one.
        var osdMenu = Read(MenuFamily.OsdMenu, "name_OSDSYS_ITEM_7 = Seven\npath1_OSDSYS_ITEM_7 = OSDSYS\nname_OSDSYS_ITEM_2 = Two\npath1_OSDSYS_ITEM_2 = OSDSYS\n")
            .Add("Eight", ["mc?:/EIGHT.ELF"], []);
        Assert.Equal([7, 2, 8], Numbers(osdMenu));
    }

    [Fact]
    public void AddGoesAboveTheItemsNumbered98To100()
    {
        var before = Encoding.Latin1.GetString(Fixture("FREEMCB-1966.CNF"));

        var added = MenuFile.Parse(MenuFamily.FreeMcBoot, Latin1(before)).Add("Loadout test", ["mc?:/TEST.ELF"], []);

        // FreeMcBoot's own file numbers its last three items 98 to 100: the new item takes 6, after 5, and shows above
        // them, its two lines at the file's end and no other line changing.
        Assert.Equal([1, 2, 3, 4, 5, 6, 98, 99, 100], Numbers(added));
        Assert.Equal(
            ["wLaunchELF 4.43x_isr", "ESR", "Open PS2 Loader", "Simple Media System", "Launch disc", "Loadout test", "Free MCBoot Configurator", "Restart System", "Shutdown System"],
            Names(added));
        Assert.Equal(before + "name_OSDSYS_ITEM_6 = Loadout test\npath1_OSDSYS_ITEM_6 = mc?:/TEST.ELF\n", Text(added));
        Assert.Equal(5, MenuFile.Parse(MenuFamily.FreeMcBoot, Latin1(before)).AddsAt);
        Assert.Equal(6, added.AddsAt);
        Assert.True(added.Strict);
    }

    [Fact]
    public void AnItemAddedToAConsolesMenuIsTheAppsPagesItem9()
    {
        // Free HDBoot's file as a PS2 had it, and the same file after the Apps page added Loadout Bay to its menu there.
        var console = SetupFixture("FREEHDB-console.CNF");
        var expected = SetupFixture("FREEHDB-console-bay.CNF");

        var added = MenuFile.Parse(MenuFamily.FreeHdBoot, console).Add("Loadout Bay", [BayPath], []);

        Assert.Equal(expected, added.ToBytes());
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 9, 98, 99, 100], Numbers(added));
        Assert.Equal(Encoding.Latin1.GetString(expected), LauncherConfigs.AddBayEntry("fmcb", FreeHdBootCnf, Encoding.Latin1.GetString(console), BayPath)!.Value.Text);
    }

    [Fact]
    public void AddWithNoNumberLeftAboveTheBottomItemsNumbersThoseAbove()
    {
        // 97 and 98 taken: the items above the bottom ones are numbered from 1, the new one after them, and 98 and 99
        // keep their numbers and lines.
        const string Bottom = "name_OSDSYS_ITEM_98 = Restart\npath1_OSDSYS_ITEM_98 = OSDSYS\nname_OSDSYS_ITEM_99 = Off\npath1_OSDSYS_ITEM_99 = POWEROFF\n";
        var file = Read(MenuFamily.FreeHdBoot, "name_OSDSYS_ITEM_3 = Three\npath1_OSDSYS_ITEM_3 = mc?:/3.ELF\n" + Bottom + "name_OSDSYS_ITEM_97 = Disc\npath1_OSDSYS_ITEM_97 = FASTBOOT\n");
        Assert.Null(MenuFile.NewNumber(MenuFamily.FreeHdBoot, Numbers(file)));

        var added = file.Add("New", ["mc?:/NEW.ELF"], []);
        Assert.Equal([1, 2, 3, 98, 99], Numbers(added));
        Assert.Equal(["Three", "Disc", "New", "Restart", "Off"], Names(added));
        Assert.Equal(
            "name_OSDSYS_ITEM_1 = Three\npath1_OSDSYS_ITEM_1 = mc?:/3.ELF\nname_OSDSYS_ITEM_2 = Disc\npath1_OSDSYS_ITEM_2 = FASTBOOT\n"
            + "name_OSDSYS_ITEM_3 = New\npath1_OSDSYS_ITEM_3 = mc?:/NEW.ELF\n" + Bottom,
            Text(added));

        // With every number below 98 taken too, every item is numbered, the new one above the bottom ones still.
        var full = Read(MenuFamily.FreeMcBoot, string.Concat(Enumerable.Range(1, 98).Select(n => "name_OSDSYS_ITEM_" + n + " = Item " + n + "\npath1_OSDSYS_ITEM_" + n + " = OSDSYS\n")));
        var last = full.Add("New", ["mc?:/NEW.ELF"], []);
        Assert.Equal(Enumerable.Range(1, 99), Numbers(last));
        Assert.Equal(["Item 97", "New", "Item 98"], Names(last).Skip(96));
        Assert.True(last.Strict);

        // The Apps page's "add Loadout Bay to the menu" writes there what Add item… writes, both times.
        Assert.Equal(Text(file.Add("Loadout Bay", [BayPath], [])), LauncherConfigs.AddBayEntry("fmcb", FreeHdBootCnf, Text(file), BayPath)!.Value.Text);
        Assert.Equal(
            Text(Read(MenuFamily.FreeHdBoot, Text(full)).Add("Loadout Bay", [BayPath], [])),
            LauncherConfigs.AddBayEntry("fmcb", FreeHdBootCnf, Text(full), BayPath)!.Value.Text);
    }

    [Fact]
    public void TheAppsPageWritesWhatAddItemWritesWhereNoNumberIsLeftAboveTheBottomItems()
    {
        // Free HDBoot's file with items 1, 2, 4 and 97 above 98 to 100: no number after 97, so both writers number the
        // items above the bottom ones from 1 and the new one after them, byte for byte the same.
        const string Bottom = "name_OSDSYS_ITEM_98 = Free HDBoot Configurator\npath1_OSDSYS_ITEM_98 = hdd0:__sysconf:pfs:/FMCB/FMCB_CFG.ELF\n"
            + "name_OSDSYS_ITEM_99 = Restart System\npath1_OSDSYS_ITEM_99 = OSDSYS\nname_OSDSYS_ITEM_100 = Shutdown System\npath1_OSDSYS_ITEM_100 = POWEROFF\n";
        var text = "CNF_version = 1\nhacked_OSDSYS = 1\n" + Item(1) + Item(2) + Item(4) + Item(97) + Bottom;
        var file = Read(MenuFamily.FreeHdBoot, text);
        Assert.Null(MenuFile.NewNumber(MenuFamily.FreeHdBoot, Numbers(file)));

        var added = file.Add("Loadout Bay", [BayPath], []);
        Assert.Equal([1, 2, 3, 4, 5, 98, 99, 100], Numbers(added));
        Assert.Equal(["Item 1", "Item 2", "Item 4", "Item 97", "Loadout Bay"], Names(added).Take(5));
        var apps = LauncherConfigs.AddBayEntry("fmcb", FreeHdBootCnf, text, BayPath);
        Assert.Equal(Text(added), apps!.Value.Text);
        Assert.Equal("Loadout Bay in the menu", apps.Value.Where);

        // Every number taken, 1 to 97 and 98 to 100: no free place at all, and Add item… is off (the menu is full).
        var hundred = string.Concat(Enumerable.Range(1, 100).Select(n => "name_OSDSYS_ITEM_" + n + " = Item " + n + "\npath1_OSDSYS_ITEM_" + n + " = OSDSYS\n"));
        Assert.True(Read(MenuFamily.FreeHdBoot, hundred).IsFull);
        Assert.Null(LauncherConfigs.AddBayEntry("fmcb", FreeHdBootCnf, hundred, BayPath));

        // A file Loadout can't read every line of takes the first number free below 98, its lines at the end, as the Apps
        // page adds Loadout Bay.
        var odd = text + "name_OSDSYS_ITEM_101 = Too far\n";
        Assert.False(Read(MenuFamily.FreeHdBoot, odd).Strict);
        Assert.Equal(
            odd + "name_OSDSYS_ITEM_3 = Loadout Bay\npath1_OSDSYS_ITEM_3 = " + BayPath + "\n",
            LauncherConfigs.AddBayEntry("fmcb", FreeHdBootCnf, odd, BayPath)!.Value.Text);
        Assert.Null(LauncherConfigs.AddBayEntry("fmcb", FreeHdBootCnf, hundred + "name_OSDSYS_ITEM_101 = Too far\n", BayPath));

        static string Item(int number) => "name_OSDSYS_ITEM_" + number + " = Item " + number + "\npath1_OSDSYS_ITEM_" + number + " = mc?:/" + number + ".ELF\n";
    }

    [Fact]
    public void OsdMenuTakesTheNumberAfterTheHighestAndNeverNumbersItsItemsAgain()
    {
        // OSDMenu shows its items in their lines' order and holds 200: with 97 and 98 taken the new item takes 99, its lines
        // at the end, no other line changing; the Apps page writes the same, in OSDMenu's file on a card and HOSDMenu's on
        // the hard disk.
        const string Taken = "name_OSDSYS_ITEM_1 = wLaunchELF\npath1_OSDSYS_ITEM_1 = hdd0:__common/BOOT/BOOT.ELF\n"
            + "name_OSDSYS_ITEM_97 = Launch Disc\npath1_OSDSYS_ITEM_97 = cdrom\nname_OSDSYS_ITEM_98 = Shutdown\npath1_OSDSYS_ITEM_98 = POWEROFF\n";
        var added = Read(MenuFamily.OsdMenu, Taken).Add("Loadout Bay", [BayPath], []);
        Assert.Equal(Taken + "name_OSDSYS_ITEM_99 = Loadout Bay\npath1_OSDSYS_ITEM_99 = " + BayPath + "\n", Text(added));
        Assert.Equal([1, 97, 98, 99], Numbers(added));
        Assert.Equal(Text(added), LauncherConfigs.AddBayEntry("fmcb", "mc0:/SYS-CONF/OSDMENU.CNF", Taken, BayPath)!.Value.Text);
        Assert.Equal(Text(added), LauncherConfigs.AddBayEntry("fmcb", "hdd0:__sysconf/osdmenu/OSDMENU.CNF", Taken, BayPath)!.Value.Text);
        Assert.Equal(99, MenuFile.NewNumber(MenuFamily.OsdMenu, [1, 97, 98]));

        // With item 200, the first free number: it still shows last, as its name line is the last one.
        const string AtTheTop = "name_OSDSYS_ITEM_2 = wLaunchELF\npath1_OSDSYS_ITEM_2 = hdd0:__common/BOOT/BOOT.ELF\n"
            + "name_OSDSYS_ITEM_5 = Launch Disc\npath1_OSDSYS_ITEM_5 = cdrom\nname_OSDSYS_ITEM_200 = Shutdown\npath1_OSDSYS_ITEM_200 = POWEROFF\n";
        var top = Read(MenuFamily.OsdMenu, AtTheTop).Add("Loadout Bay", [BayPath], []);
        Assert.Equal(AtTheTop + "name_OSDSYS_ITEM_1 = Loadout Bay\npath1_OSDSYS_ITEM_1 = " + BayPath + "\n", Text(top));
        Assert.Equal([2, 5, 200, 1], Numbers(top));
        Assert.Equal("Loadout Bay", top.Items[^1].Name);
        Assert.Equal(Text(top), LauncherConfigs.AddBayEntry("fmcb", "hdd0:__sysconf/osdmenu/OSDMENU.CNF", AtTheTop, BayPath)!.Value.Text);
        Assert.Equal(1, MenuFile.NewNumber(MenuFamily.OsdMenu, [2, 5, 200]));
        Assert.Null(MenuFile.NewNumber(MenuFamily.OsdMenu, Enumerable.Range(1, 200)));

        // FreeMcBoot's family keeps 98 to 100 at the bottom.
        Assert.Equal(9, MenuFile.NewNumber(MenuFamily.FreeHdBoot, [1, 2, 3, 4, 5, 6, 7, 8, 98, 99, 100]));
        Assert.Equal(6, MenuFile.NewNumber(MenuFamily.FunTuna, [1, 5, 100]));
    }

    [Fact]
    public void ItemsNumbered98To100StayInOrder()
    {
        var bytes = Fixture("FREEHDB-1966.CNF");
        var file = MenuFile.Parse(MenuFamily.FreeHdBoot, bytes);
        string[] lastThree = ["Free HDBoot Configurator", "Restart System", "Shutdown System"];

        // A removal or a rename keeps every number, so 98 to 100 stay where they are, their lines byte for byte.
        var removed = file.Remove(0);
        Assert.Equal([2, 3, 4, 5, 6, 7, 8, 98, 99, 100], Numbers(removed));
        Assert.Contains("name_OSDSYS_ITEM_100 = Shutdown System\r\npath1_OSDSYS_ITEM_100 = POWEROFF\r\n", Text(removed), StringComparison.Ordinal);
        Assert.Equal([98, 99, 100], Numbers(file.Rename(0, "wLaunchELF")).TakeLast(3));
        var bottom = Lines(Encoding.Latin1.GetString(bytes)).Where(line => line.Contains("_OSDSYS_ITEM_9", StringComparison.Ordinal) || line.Contains("_OSDSYS_ITEM_100", StringComparison.Ordinal)).ToList();
        Assert.Equal(6, bottom.Count);
        Assert.All(bottom, line => Assert.Contains(line, Lines(Text(removed))));

        // A move above them numbers only the items above them: the three keep their numbers and lines.
        var moved = file.Move(0, 1);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 98, 99, 100], Numbers(moved));
        Assert.Equal(lastThree, Names(moved).TakeLast(3));
        Assert.Equal(["wLaunchELF 4.43x_isr_hdd", "wLaunchELF 4.43x_isr"], Names(moved).Take(2));
        Assert.All(bottom, line => Assert.Contains(line, Lines(Text(moved))));

        // A move into them, out of them or within them numbers every item 1 to N, as one block.
        Assert.Equal(Enumerable.Range(1, 11), Numbers(file.Move(7, 8)));
        Assert.Equal("wLaunchELF ISR", Names(file.Move(7, 8))[8]);
        Assert.Equal(Enumerable.Range(1, 11), Numbers(file.Move(8, 7)));
        Assert.Equal(Enumerable.Range(1, 11), Numbers(file.Move(9, 10)));
        Assert.Equal(["Free HDBoot Configurator", "Shutdown System", "Restart System"], Names(file.Move(9, 10)).TakeLast(3));
    }

    [Fact]
    public void OsdMenuHolds200ItemsAndRepeatedArgLines()
    {
        var text = new StringBuilder("OSDSYS_custom_menu = 1\n");
        for (var item = 1; item <= 200; item++)
        {
            text.Append("name_OSDSYS_ITEM_").Append(item).Append(" = Item ").Append(item).Append('\n')
                .Append("path1_OSDSYS_ITEM_").Append(item).Append(" = mc?:/APPS/").Append(item).Append(".ELF\n");
        }

        text.Append("arg_OSDSYS_ITEM_7 = -a\narg_OSDSYS_ITEM_7 = -b\narg_OSDSYS_ITEM_7 = -c\npath9_OSDSYS_ITEM_7 = mass:/7.ELF\n");

        var full = Read(MenuFamily.OsdMenu, text.ToString());

        Assert.True(full.Strict);
        Assert.Equal(200, full.Capacity);
        Assert.Equal(200, full.Items.Count);
        Assert.True(full.IsFull);
        Assert.Equal(["-a", "-b", "-c"], full.Items[6].Args);
        Assert.Equal(["mc?:/APPS/7.ELF", "mass:/7.ELF"], full.Items[6].Paths);
        Assert.Throws<InvalidOperationException>(() => full.Add("One too many", ["mc?:/MORE.ELF"], []));
        Assert.False(full.Remove(0).IsFull);

        // FreeMcBoot's menu holds 100.
        var freeMcBoot = new StringBuilder();
        for (var item = 1; item <= 100; item++)
        {
            freeMcBoot.Append("name_OSDSYS_ITEM_").Append(item).Append(" = Item\npath1_OSDSYS_ITEM_").Append(item).Append(" = OSDSYS\n");
        }

        var hundred = Read(MenuFamily.FreeMcBoot, freeMcBoot.ToString());
        Assert.True(hundred.Strict);
        Assert.Equal(100, hundred.Capacity);
        Assert.True(hundred.IsFull);
        Assert.Throws<InvalidOperationException>(() => hundred.Add("One too many", ["OSDSYS"], []));
    }

    [Fact]
    public void ASeparatorIsAnItemWithoutStarts()
    {
        const string Text = "name_OSDSYS_ITEM_1 = OPL\npath1_OSDSYS_ITEM_1 = mc?:/OPL.ELF\nname_OSDSYS_ITEM_2 = $!Tools\nname_OSDSYS_ITEM_3 = wLaunchELF\npath1_OSDSYS_ITEM_3 = mc?:/BOOT/BOOT.ELF\n";

        var file = Read(MenuFamily.OsdMenu, Text);

        Assert.True(file.Strict);
        Assert.Equal(3, file.Items.Count);
        Assert.True(file.Items[1].IsSeparator);
        Assert.Empty(file.Items[1].Paths);
        Assert.False(file.Items[0].IsSeparator);
        Assert.True(file.Move(1, 2).Items[2].IsSeparator);

        // $! means nothing to FreeMcBoot.
        Assert.False(Read(MenuFamily.FreeMcBoot, Text).Items[1].IsSeparator);
    }

    [Theory]
    [InlineData(MenuFamily.FreeMcBoot)]
    [InlineData(MenuFamily.FreeHdBoot)]
    [InlineData(MenuFamily.FunTuna)]
    public void NoArgLineIsEverWrittenToAFreeMcBootFamilyFile(MenuFamily family)
    {
        var file = MenuFile.Parse(family, Fixture("FREEHDB-sample.CNF"));

        var added = file.Add("Disc", ["cdrom"], ["-nologo"]);
        Assert.Equal(Text(file) + "name_OSDSYS_ITEM_4 = Disc\r\npath1_OSDSYS_ITEM_4 = cdrom\r\n", Text(added));
        Assert.Empty(added.Items[3].Args);

        // The arg_ line that was there goes with its item, and no other comes.
        var moved = file.Move(0, 2);
        Assert.Single(Lines(Text(moved)), line => line.StartsWith("arg_", StringComparison.Ordinal));
        Assert.Contains("arg_OSDSYS_ITEM_3 = -x\r", Lines(Text(moved)));
        Assert.Equal(["-x"], moved.Items[2].Args);

        var osdMenu = MenuFile.Parse(MenuFamily.OsdMenu, SetupFixture("OSDMENU-sample.CNF")).Remove(2).Add("Disc", ["cdrom"], ["-nologo", "-nogameid"]);
        Assert.EndsWith("name_OSDSYS_ITEM_3 = Disc\npath1_OSDSYS_ITEM_3 = cdrom\narg_OSDSYS_ITEM_3 = -nologo\narg_OSDSYS_ITEM_3 = -nogameid\n", Text(osdMenu));
        Assert.Equal(["-nologo", "-nogameid"], osdMenu.Items[2].Args);
    }

    [Fact]
    public void TheFilesLineEndingIsKept()
    {
        var crlf = Text(MenuFile.Parse(MenuFamily.FreeHdBoot, Fixture("FREEHDB-1966.CNF")).Move(1, 0).Add("New", ["mc?:/NEW.ELF"], []));
        Assert.DoesNotContain('\n', crlf.Replace("\r\n", string.Empty, StringComparison.Ordinal));
        Assert.DoesNotContain('\r', crlf.Replace("\r\n", string.Empty, StringComparison.Ordinal));

        var lf = Text(MenuFile.Parse(MenuFamily.FreeMcBoot, Fixture("FREEMCB-1966.CNF")).Move(1, 0).Add("New", ["mc?:/NEW.ELF"], []));
        Assert.DoesNotContain('\r', lf);

        // A last line without a line end gets one before the new lines; a last item without one, moved up, too.
        Assert.Equal(
            "CNF_version = 1\r\nname_OSDSYS_ITEM_1 = One\r\npath1_OSDSYS_ITEM_1 = OSDSYS\r\nname_OSDSYS_ITEM_2 = Two\r\npath1_OSDSYS_ITEM_2 = OSDSYS\r\n",
            Text(Read(MenuFamily.FreeMcBoot, "CNF_version = 1\r\nname_OSDSYS_ITEM_1 = One\r\npath1_OSDSYS_ITEM_1 = OSDSYS").Add("Two", ["OSDSYS"], [])));
        Assert.Equal(
            "name_OSDSYS_ITEM_1 = Two\r\npath1_OSDSYS_ITEM_1 = POWEROFF\r\nname_OSDSYS_ITEM_2 = One\r\npath1_OSDSYS_ITEM_2 = OSDSYS\r\n",
            Text(Read(MenuFamily.FreeMcBoot, "name_OSDSYS_ITEM_1 = One\r\npath1_OSDSYS_ITEM_1 = OSDSYS\r\nname_OSDSYS_ITEM_2 = Two\r\npath1_OSDSYS_ITEM_2 = POWEROFF").Move(1, 0)));
    }

    [Fact]
    public void MixedLineEndsStayLineByLine()
    {
        // CRLF, LF and a CR alone in one file: each line keeps its own; new lines take CRLF, as the file has one.
        const string Before = "CNF_version = 1\r\nname_OSDSYS_ITEM_1 = One\npath1_OSDSYS_ITEM_1 = mc?:/ONE.ELF\r"
            + "name_OSDSYS_ITEM_2 = Two\r\npath1_OSDSYS_ITEM_2 = mc?:/TWO.ELF\nhacked_OSDSYS = 1\r";
        var file = Read(MenuFamily.FreeMcBoot, Before);
        Assert.True(file.Strict);
        Assert.Equal(Latin1(Before), file.ToBytes());

        Assert.Equal(Before.Replace("= One\n", "= Uno\n", StringComparison.Ordinal), Text(file.Rename(0, "Uno")));
        Assert.Equal(
            "CNF_version = 1\r\nname_OSDSYS_ITEM_1 = Two\r\npath1_OSDSYS_ITEM_1 = mc?:/TWO.ELF\n"
            + "name_OSDSYS_ITEM_2 = One\npath1_OSDSYS_ITEM_2 = mc?:/ONE.ELF\rhacked_OSDSYS = 1\r",
            Text(file.Move(1, 0)));
        Assert.Equal(Before + "name_OSDSYS_ITEM_3 = Three\r\npath1_OSDSYS_ITEM_3 = mc?:/THREE.ELF\r\n", Text(file.Add("Three", ["mc?:/THREE.ELF"], [])));

        // Without a CRLF anywhere, new lines take LF.
        Assert.Equal(
            "name_OSDSYS_ITEM_1 = One\rpath1_OSDSYS_ITEM_1 = OSDSYS\nname_OSDSYS_ITEM_2 = Two\npath1_OSDSYS_ITEM_2 = OSDSYS\n",
            Text(Read(MenuFamily.FreeMcBoot, "name_OSDSYS_ITEM_1 = One\rpath1_OSDSYS_ITEM_1 = OSDSYS\n").Add("Two", ["OSDSYS"], [])));
    }

    [Fact]
    public void SpacesAtAValuesEndStayAsTheLaunchersReadThem()
    {
        // get_CNF_string skips the spaces after = and keeps those at the value's end, in every one of these launchers.
        const string Before = "name_OSDSYS_ITEM_1 = One\npath1_OSDSYS_ITEM_1 = mc?:/ONE.ELF \nname_OSDSYS_ITEM_2 = Two \t\n"
            + "path1_OSDSYS_ITEM_2 = OSDSYS\nLK_Auto_E1 = mc?:/AUTO.ELF \n";
        var file = Read(MenuFamily.FreeMcBoot, Before);

        Assert.True(file.Strict);
        Assert.Equal(Latin1(Before), file.ToBytes());
        Assert.Equal(["mc?:/ONE.ELF "], file.Items[0].Paths);
        Assert.Equal("Two \t", file.Items[1].Name);
        Assert.Equal(["mc?:/AUTO.ELF "], file.ButtonTargets);

        var moved = file.Move(1, 0);
        Assert.Equal(
            "name_OSDSYS_ITEM_1 = Two \t\npath1_OSDSYS_ITEM_1 = OSDSYS\nname_OSDSYS_ITEM_2 = One\npath1_OSDSYS_ITEM_2 = mc?:/ONE.ELF \n"
            + "LK_Auto_E1 = mc?:/AUTO.ELF \n",
            Text(moved));
        Assert.Equal(["mc?:/ONE.ELF "], moved.Items[1].Paths);
    }

    [Fact]
    public void BelCodesAndHighBytesRoundTrip()
    {
        // FreeMcBoot's reader keeps BEL (0x07) in a value: OSDSYS's colour codes start with it.
        const string Text = "CNF_version = 1\r\n# Caf\u00E9 menu\r\nOSDSYS_left_cursor = \u0007o009\r\nname_OSDSYS_ITEM_1 = \u0007c0Red\u0007r0 games\r\n"
            + "path1_OSDSYS_ITEM_1 = mc?:/APPS/RED.ELF\r\nname_OSDSYS_ITEM_2 = Pok\u00E9mon\r\npath1_OSDSYS_ITEM_2 = mc?:/APPS/POKE.ELF\r\n";
        var bytes = Latin1(Text);
        Assert.Contains((byte)0xE9, bytes);

        var file = MenuFile.Parse(MenuFamily.FreeMcBoot, bytes);

        Assert.True(file.Strict);
        Assert.Equal(bytes, file.ToBytes());
        Assert.Equal("\u0007c0Red\u0007r0 games", file.Items[0].Name);
        Assert.Equal("Pok\u00E9mon", file.Items[1].Name);
        var renamed = Lines(Encoding.Latin1.GetString(file.Rename(1, "Pokemon").ToBytes()));
        var was = Lines(Text);
        Assert.Equal(was.Take(5), renamed.Take(5));
        Assert.Equal("name_OSDSYS_ITEM_2 = Pokemon\r", renamed[5]);
    }

    [Fact]
    public void AnItemWithNoPathOrNoNameOrANumberTwiceDoesntCrash()
    {
        // A name without a path: every line reads by the launchers' rules, so it is strict; FreeMcBoot doesn't show the
        // item (launcher2.c shows one only with a name and a path), OSDMenu shows it (its patcher's settings.c takes any
        // name_ line with a value).
        var noPath = Read(MenuFamily.FreeMcBoot, "name_OSDSYS_ITEM_1 = Lonely\nname_OSDSYS_ITEM_2 = Two\npath1_OSDSYS_ITEM_2 = OSDSYS\n");
        Assert.True(noPath.Strict);
        Assert.Empty(noPath.Items[0].Paths);
        Assert.Equal(Latin1("name_OSDSYS_ITEM_1 = Lonely\nname_OSDSYS_ITEM_2 = Two\npath1_OSDSYS_ITEM_2 = OSDSYS\n"), noPath.ToBytes());

        // Paths without a name: no launcher shows such an item, and its lines couldn't go with an item when the items are
        // numbered again, so it isn't strict and isn't listed. A name with no value is the same (both launchers skip it).
        var noName = Read(MenuFamily.FreeMcBoot, "path1_OSDSYS_ITEM_1 = mc?:/ORPHAN.ELF\nname_OSDSYS_ITEM_2 = Two\npath1_OSDSYS_ITEM_2 = OSDSYS\n");
        Assert.False(noName.Strict);
        Assert.Equal([2], Numbers(noName));
        var emptyName = Read(MenuFamily.OsdMenu, "name_OSDSYS_ITEM_1 =\npath1_OSDSYS_ITEM_1 = mc?:/ORPHAN.ELF\nname_OSDSYS_ITEM_2 = Two\n");
        Assert.False(emptyName.Strict);
        Assert.Equal([2], Numbers(emptyName));

        // A name twice: FreeMcBoot keeps the last (its strcmp loop sets the item again), OSDMenu shows two items for the
        // one number. Not strict in either.
        foreach (var family in new[] { MenuFamily.FreeMcBoot, MenuFamily.OsdMenu })
        {
            var twice = Read(family, "name_OSDSYS_ITEM_1 = First\npath1_OSDSYS_ITEM_1 = OSDSYS\nname_OSDSYS_ITEM_1 = Second\n");
            Assert.False(twice.Strict);
            Assert.Equal("Second", Assert.Single(twice.Items).Name);
        }

        // A path key twice: FreeMcBoot keeps the last one only (not strict); OSDMenu's launcher tries every path line of
        // the item, in order (strict).
        const string PathTwice = "name_OSDSYS_ITEM_1 = One\npath1_OSDSYS_ITEM_1 = mc?:/A.ELF\npath1_OSDSYS_ITEM_1 = mc?:/B.ELF\n";
        var freeMcBoot = Read(MenuFamily.FreeMcBoot, PathTwice);
        Assert.False(freeMcBoot.Strict);
        Assert.Equal(["mc?:/B.ELF"], freeMcBoot.Items[0].Paths);
        var osdMenu = Read(MenuFamily.OsdMenu, PathTwice);
        Assert.True(osdMenu.Strict);
        Assert.Equal(["mc?:/A.ELF", "mc?:/B.ELF"], osdMenu.Items[0].Paths);
        Assert.Equal(Latin1(PathTwice), osdMenu.ToBytes());

        // And bytes no launcher's file holds (a NUL, where their readers stop).
        var nul = MenuFile.Parse(MenuFamily.FreeMcBoot, [.. Latin1("name_OSDSYS_ITEM_1 = One\npath1_OSDSYS_ITEM_1 = OSDSYS\n"), 0, .. Latin1("name_OSDSYS_ITEM_2 = Two\n")]);
        Assert.False(nul.Strict);
        Assert.Equal([1], Numbers(nul));
        Assert.Empty(MenuFile.Parse(MenuFamily.OsdMenu, []).Items);
        Assert.True(MenuFile.Parse(MenuFamily.OsdMenu, []).Strict);
    }

    [Fact]
    public void AMenuSwitchedOffSaysSo()
    {
        Assert.True(Read(MenuFamily.FreeMcBoot, "hacked_OSDSYS = 0\nname_OSDSYS_ITEM_1 = One\npath1_OSDSYS_ITEM_1 = OSDSYS\n").SwitchedOff);
        Assert.True(Read(MenuFamily.FreeHdBoot, "name_OSDSYS_ITEM_1 = One\npath1_OSDSYS_ITEM_1 = OSDSYS\n").SwitchedOff);
        Assert.False(Read(MenuFamily.FunTuna, "hacked_OSDSYS = 1\n").SwitchedOff);
        Assert.False(MenuFile.Parse(MenuFamily.FreeHdBoot, Fixture("FREEHDB-1966.CNF")).SwitchedOff);
        Assert.True(MenuFile.Parse(MenuFamily.FreeHdBoot, Fixture("FREEHDB-sample.CNF")).SwitchedOff);

        // OSDMenu's custom menu is on unless OSDSYS_custom_menu turns it off.
        Assert.True(Read(MenuFamily.OsdMenu, "OSDSYS_custom_menu = 0\n").SwitchedOff);
        Assert.False(Read(MenuFamily.OsdMenu, "OSDSYS_scroll_menu = 0\n").SwitchedOff);
        Assert.False(MenuFile.Parse(MenuFamily.OsdMenu, SetupFixture("OSDMENU-sample.CNF")).SwitchedOff);

        // The last line wins, as the launchers read each one in turn.
        Assert.False(Read(MenuFamily.OsdMenu, "OSDSYS_custom_menu = 0\nOSDSYS_custom_menu = 1\n").SwitchedOff);
    }

    [Fact]
    public void SameItemsComparesNamesPathsAndArgs()
    {
        var file = MenuFile.Parse(MenuFamily.FreeHdBoot, Fixture("FREEHDB-sample.CNF"));

        Assert.True(file.SameItems(file.Move(0, 1).Move(1, 0)));
        Assert.True(file.SameItems(Read(MenuFamily.FreeHdBoot,
            "name_OSDSYS_ITEM_5 = Open PS2 Loader\npath1_OSDSYS_ITEM_5 = hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF\narg_OSDSYS_ITEM_5 = -x\n"
            + "name_OSDSYS_ITEM_6 = Browser\npath1_OSDSYS_ITEM_6 = mc?:/BOOT/BOOT.ELF\npath2_OSDSYS_ITEM_6 = mass:/APPS/BROWSER.ELF\n"
            + "name_OSDSYS_ITEM_9 = PS2 Disc\npath1_OSDSYS_ITEM_9 = cdrom\n")));
        Assert.False(file.SameItems(file.Rename(1, "Browser 2")));
        Assert.False(file.SameItems(file.Move(0, 1)));
        Assert.False(file.SameItems(file.Remove(2)));
        Assert.False(file.SameItems(Read(MenuFamily.FreeHdBoot, Text(file).Replace("-x", "-y", StringComparison.Ordinal))));
        Assert.False(file.SameItems(Read(MenuFamily.FreeHdBoot, Text(file).Replace("BROWSER.ELF", "OTHER.ELF", StringComparison.Ordinal))));
    }

    [Fact]
    public void ButtonTargetsAreTheButtonsPaths()
    {
        var file = MenuFile.Parse(MenuFamily.FreeHdBoot, Fixture("FREEHDB-1966.CNF"));

        Assert.Contains("hdd0:__sysconf:pfs:/FMCB/FMCB_CFG.ELF", file.ButtonTargets);
        Assert.Contains("mc?:/B?DATA-SYSTEM/HDLOADER.ELF", file.ButtonTargets);
        Assert.Contains("POWEROFF", file.ButtonTargets);
        Assert.DoesNotContain(string.Empty, file.ButtonTargets);
        Assert.DoesNotContain("mass:/BOOT/ESR.ELF", file.ButtonTargets);
        Assert.DoesNotContain("mass:/BOOT/BOOT.ELF\r", file.ButtonTargets);

        // FreeMcBoot's exact mixed case, E1 to E3, and the last line of a key: what launcher2.c reads.
        Assert.Equal(
            ["mc?:/B.ELF", "mc?:/C.ELF"],
            Read(MenuFamily.FreeMcBoot, "LK_Auto_E1 = mc?:/A.ELF\nLK_AUTO_E2 = mc?:/X.ELF\nLK_Auto_E4 = mc?:/Y.ELF\nLK_Auto_E1 = mc?:/B.ELF\nLK_R1_E3 = mc?:/C.ELF\n").ButtonTargets);
        Assert.Empty(MenuFile.Parse(MenuFamily.OsdMenu, SetupFixture("OSDMENU-sample.CNF")).ButtonTargets);
    }

    [Fact]
    public void ButtonsAreEachButtonsEntriesInTheOrderItTriesThem()
    {
        // E1 to E3 by number, each key's last, empty ones left out; buttons in FreeMcBoot's own order (LK_ID).
        var file = Read(MenuFamily.FreeMcBoot, "LK_R1_E3 = mc?:/C.ELF\nLK_Auto_E2 = mc?:/X.ELF\nLK_Auto_E1 = mc?:/A.ELF\nLK_AUTO_E3 = mc?:/Y.ELF\nLK_Auto_E1 = mc?:/B.ELF\nLK_L2_E1 =\n");

        Assert.Equal(["Auto", "R1"], file.Buttons.Select(button => button.Key));
        Assert.Equal(["mc?:/B.ELF", "mc?:/X.ELF"], file.Buttons[0].Paths);
        Assert.Equal(["mc?:/C.ELF"], file.Buttons[1].Paths);
        Assert.Equal(26, MenuFile.Parse(MenuFamily.FreeHdBoot, Fixture("FREEHDB-1966.CNF")).Buttons.Sum(button => button.Paths.Count));
        Assert.Empty(MenuFile.Parse(MenuFamily.OsdMenu, SetupFixture("OSDMENU-sample.CNF")).Buttons);
    }

    [Fact]
    public void NamesHardDiskWhenAValueHoldsTheHardDisk()
    {
        Assert.True(MenuFile.Parse(MenuFamily.FreeHdBoot, Fixture("FREEHDB-1966.CNF")).NamesHardDisk);
        Assert.False(MenuFile.Parse(MenuFamily.FreeMcBoot, Fixture("FREEMCB-1966.CNF")).NamesHardDisk);
        Assert.True(Read(MenuFamily.FreeMcBoot, "ESR_Path_E1 = HDD0:__common:pfs:/ESR.ELF\n").NamesHardDisk);
        Assert.False(Read(MenuFamily.FreeMcBoot, "# ESR_Path_E1 = hdd0:__common:pfs:/ESR.ELF\n").NamesHardDisk);
    }

    [Fact]
    public void ANameOrPathThatWouldBreakALineIsRefused()
    {
        var file = MenuFile.Parse(MenuFamily.FreeHdBoot, Fixture("FREEHDB-sample.CNF"));

        Assert.Throws<ArgumentException>(() => file.Rename(0, "Two\nname_OSDSYS_ITEM_9 = Lines"));
        Assert.Throws<ArgumentException>(() => file.Rename(0, "  "));
        Assert.Throws<ArgumentException>(() => file.Add("New", [], []));
        Assert.Throws<ArgumentException>(() => file.Add("New", ["mc?:/A.ELF\r"], []));
        Assert.Throws<ArgumentException>(() => file.Add("New", ["mc?:/1.ELF", "mc?:/2.ELF", "mc?:/3.ELF", "mc?:/4.ELF"], []));
        Assert.Throws<ArgumentException>(() => file.Add("\u2605", ["mc?:/A.ELF"], []));
        Assert.Throws<ArgumentOutOfRangeException>(() => file.Remove(3));
        Assert.Throws<ArgumentOutOfRangeException>(() => file.Move(0, 3));
        Assert.Equal(Fixture("FREEHDB-sample.CNF"), file.Move(1, 1).ToBytes());
    }

    private const string ThreePaths =
        "name_OSDSYS_ITEM_7=Seven\r\npath3_OSDSYS_ITEM_7=mc?:/C.ELF\r\n# between\r\npath1_OSDSYS_ITEM_7 =  mc?:/A.ELF\r\npath2_OSDSYS_ITEM_7= mc?:/B.ELF \r\n"
        + "LK_L1_E2 = mc?:/B.ELF\r\nLK_L1_E1 = mc?:/A.ELF\r\n";

    [Fact]
    public void WithPathsChangesOnlyTheValuesThatChange()
    {
        var file = Read(MenuFamily.FreeMcBoot, ThreePaths);

        Assert.Same(file, file.WithPaths(0, ["mc?:/A.ELF", "mc?:/B.ELF ", "mc?:/C.ELF"]));
        Assert.Equal(ThreePaths.Replace("=mc?:/C.ELF", "=mass:/D.ELF", StringComparison.Ordinal), Text(file.WithPaths(0, ["mc?:/A.ELF", "mc?:/B.ELF ", "mass:/D.ELF"])));

        // A value the file has keeps its spaces when it moves.
        Assert.Equal(["mc?:/B.ELF ", "mc?:/A.ELF", "mc?:/C.ELF"], file.WithPaths(0, ["mc?:/B.ELF ", "mc?:/A.ELF", "mc?:/C.ELF"]).Items[0].Paths);
        Assert.Throws<ArgumentException>(() => file.WithPaths(0, []));
        Assert.Throws<ArgumentException>(() => file.WithPaths(0, ["mc?:/A.ELF", "mc?:/B.ELF ", "mc?:/C.ELF", "mass:/D.ELF"]));
        Assert.Throws<ArgumentException>(() => file.WithPaths(0, ["mc?:/A\n.ELF"]));
        Assert.Throws<InvalidOperationException>(() => Read(MenuFamily.FreeMcBoot, ThreePaths + "nonsense\n").WithPaths(0, ["mc?:/A.ELF"]));
        Assert.Throws<ArgumentException>(() => Read(MenuFamily.FreeMcBoot, "name_OSDSYS_ITEM_1 = One\n").WithPaths(0, ["mc?:/A.ELF"]));
    }

    [Theory]
    [InlineData("path1_OSDSYS_ITEM_1 = 1\n", "path1_OSDSYS_ITEM_1 = 1\npath2_OSDSYS_ITEM_1 = 2\n")]
    [InlineData("path1_OSDSYS_ITEM_1 = 1\npath2_OSDSYS_ITEM_1 = \n", "path1_OSDSYS_ITEM_1 = 1\npath2_OSDSYS_ITEM_1 = 2\n")]
    [InlineData("path1_OSDSYS_ITEM_1 = 1\npath3_OSDSYS_ITEM_1 = \n", "path1_OSDSYS_ITEM_1 = 1\npath3_OSDSYS_ITEM_1 = \npath2_OSDSYS_ITEM_1 = 2\n")]
    [InlineData("path2_OSDSYS_ITEM_1 = 1\n", "path2_OSDSYS_ITEM_1 = 1\npath3_OSDSYS_ITEM_1 = 2\n")]
    [InlineData("path3_OSDSYS_ITEM_1 = 1\n", "path3_OSDSYS_ITEM_1 = 2\npath2_OSDSYS_ITEM_1 = 1\n")]
    [InlineData("path1_OSDSYS_ITEM_1 = \npath3_OSDSYS_ITEM_1 = 1\n", "path1_OSDSYS_ITEM_1 = \npath3_OSDSYS_ITEM_1 = 2\npath2_OSDSYS_ITEM_1 = 1\n")]
    public void APathMoreTakesTheNextFreeLine(string before, string after)
    {
        var file = Read(MenuFamily.FreeMcBoot, "name_OSDSYS_ITEM_1 = One\n" + before + "# end\n").WithPaths(0, ["1", "2"]);

        Assert.Equal("name_OSDSYS_ITEM_1 = One\n" + after + "# end\n", Text(file));
        Assert.Equal(["1", "2"], file.Items[0].Paths);
    }

    [Fact]
    public void WithPathsKeepsOsdMenusOrder()
    {
        var file = Read(MenuFamily.OsdMenu, "name_OSDSYS_ITEM_1 = One\npath2_OSDSYS_ITEM_1 = 1\npath_OSDSYS_ITEM_1 = 2\npath4_OSDSYS_ITEM_1 = 3\n");

        var after = file.WithPaths(0, ["1", "2", "3", "4", "5"]);

        Assert.Equal(["1", "2", "3", "4", "5"], after.Items[0].Paths);
        Assert.Equal(Text(file) + "path5_OSDSYS_ITEM_1 = 4\npath6_OSDSYS_ITEM_1 = 5\n", Text(after));
        Assert.True(after.Strict);
    }

    [Fact]
    public void WithArgsReplacesOnlyWhatChanges()
    {
        const string Before = "name_OSDSYS_ITEM_1 = One\npath1_OSDSYS_ITEM_1 = 1\narg_OSDSYS_ITEM_1 = a \narg_OSDSYS_ITEM_1 = \narg_OSDSYS_ITEM_1=b\n";
        var file = Read(MenuFamily.OsdMenu, Before);

        Assert.Same(file, file.WithArgs(0, ["a ", "b"]));
        Assert.Equal(Before.Replace("=b", "=c", StringComparison.Ordinal), Text(file.WithArgs(0, ["a ", "c"])));
        Assert.Throws<ArgumentException>(() => file.WithArgs(0, ["a "]));
    }

    [Fact]
    public void WithoutPathsMovesTheOthersUp()
    {
        const string Head = "name_OSDSYS_ITEM_7=Seven\r\n# between\r\n";
        const string Tail = "LK_L1_E2 = mc?:/B.ELF\r\nLK_L1_E1 = mc?:/A.ELF\r\n";
        var file = Read(MenuFamily.FreeMcBoot, ThreePaths);

        Assert.Equal(Head + "path1_OSDSYS_ITEM_7 =  mc?:/B.ELF \r\npath2_OSDSYS_ITEM_7= mc?:/C.ELF\r\n" + Tail, Text(file.WithoutPaths(0, ["mc?:/A.ELF"])));
        Assert.Equal(Head + "path1_OSDSYS_ITEM_7 =  mc?:/A.ELF\r\npath2_OSDSYS_ITEM_7= mc?:/C.ELF\r\n" + Tail, Text(file.WithoutPaths(0, ["mc?:/B.ELF "])));
        Assert.Equal(Head + "path1_OSDSYS_ITEM_7 =  mc?:/A.ELF\r\npath2_OSDSYS_ITEM_7= mc?:/B.ELF \r\n" + Tail, Text(file.WithoutPaths(0, ["mc?:/C.ELF"])));
        Assert.Same(file, file.WithoutPaths(0, ["mass:/D.ELF"]));
        Assert.Throws<InvalidOperationException>(() => file.WithoutPaths(0, ["mc?:/A.ELF", "mc?:/B.ELF ", "mc?:/C.ELF"]));

        var button = file.WithoutPaths("L1", ["mc?:/A.ELF"]);
        Assert.EndsWith("path2_OSDSYS_ITEM_7= mc?:/B.ELF \r\nLK_L1_E1 = mc?:/B.ELF\r\n", Text(button), StringComparison.Ordinal);
        Assert.True(button.Strict);
        Assert.Throws<InvalidOperationException>(() => button.WithoutPaths("L1", ["mc?:/B.ELF"]));
        Assert.Throws<ArgumentException>(() => file.WithoutPaths("L2", ["mc?:/B.ELF"]));
    }

    [Fact]
    public void AButtonsKeyThereTwiceIsItsLastLine()
    {
        var file = Read(MenuFamily.FreeMcBoot, "LK_L1_E1 = 1\nLK_L1_E2 = old\nLK_L1_E2 = 2\n");

        Assert.Equal("LK_L1_E1 = 1\nLK_L1_E2 = old\nLK_L1_E2 = 3\n", Text(file.WithButtonPaths("L1", ["1", "3"])));
        Assert.Equal("LK_L1_E1 = 1\n", Text(file.WithoutPaths("L1", ["2"])));
    }
}
