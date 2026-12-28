using System.Text;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

public sealed class AnotherProgramTests
{
    private const string OplItem = "hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF";

    private const string Card1OsdMenu = "mc0:/SYS-CONF/OSDMENU.CNF";

    private const string Ps2bblCard = "mc0:/SYS-CONF/PS2BBL.INI";

    private const string Another = "Another program on the PS2…";

    private static readonly string[] MyApp = ["mc0:/APPS/MYAPP.ELF", "mass:/MYAPP.ELF"];

    private static StartupMenu Only(SetupSnapshot snapshot) => Assert.Single(StartupMenus.Of(snapshot).Menus);

    private static MenuSession Session(SetupSnapshot snapshot) => MenuSession.From(Only(snapshot), snapshot);

    private static SetupSnapshot OnCard(string kind, string path, string text) => Snapshot(LaunchersInfo("0", kind + "|" + path), FileOf(path, text));

    [Fact]
    public void AnotherProgramIsTheLastChoiceAndNeverTheOneAddOpensOn()
    {
        var snapshot = Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, MenuText("Browser|OSDSYS", "Launch disc|FASTBOOT")));
        var choices = MenuSession.Choices(Only(snapshot), snapshot, []);
        Assert.Equal(["The PS2's own menu (already in the menu)", "The disc in the drive (already in the menu)", Another], choices.Select(choice => choice.Text));
        Assert.True(choices[^1].IsAnotherProgram);
        Assert.Empty(choices[^1].Paths);
        Assert.Equal(0, MenuSession.FirstChoice(choices));
        Assert.Null(Session(snapshot).GuardRefusal(choices[^1]));

        var ps2bbl = OnCard("ps2bbl", Ps2bblCard, "LK_AUTO_E1 = " + OplItem + "\r\n");
        Assert.Equal(Another, MenuSession.Choices(Only(ps2bbl), ps2bbl, [])[^1].Text);
        Assert.Equal("Then type where it is on the PS2. A program on this PC goes onto the PS2 from Apps first.", MenuTexts.AnotherProgramNote);
    }

    // The change's line names a program as the new row does, by its partition and, after a change of OPL's, once.
    [Fact]
    public void TheChangesLineSaysWhatTheRowSays()
    {
        const string Moved = "opl_move=ended|move|+OLD|+OPL|1024|2026-12-24|done|0|0|0|5c1e9a02\nopl_left=+OLD|2026-12-24\nopl_at=+OPL|600000|700000\nopl_at=+OLD|262144|524288\n";
        var snapshot = Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf) + Moved, FileOf(FreeHdBootCnf, MenuText("Browser|OSDSYS")));
        foreach (var (words, paths) in new (string, string[])[]
        {
            ("OPL.ELF in PP.FHDB.APPS", ["hdd0:PP.FHDB.APPS:pfs:/OPL.ELF"]),
            ("X.ELF on the hard disk", ["hdd0:+OPL:pfs:/X.ELF", "hdd0:+OLD:pfs:/X.ELF"]),
        })
        {
            var added = Session(snapshot).Add(MenuSession.AnotherProgram(paths, snapshot), "X");
            Assert.Equal(words, Assert.Single(added.Rows, row => row.Name == "X").Starts);
            Assert.Equal(["Added: X · starts " + words], added.ChangeItems);
        }
    }

    [Fact]
    public void TheOwnersFreeHdBootTakesAnotherProgramAboveTheItemsKeptAtTheBottom()
    {
        var console = Encoding.Latin1.GetString(SetupFixture("FREEHDB-console.CNF"));
        var snapshot = Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, console)) with { Apps = [BayInApps()] };
        var session = Session(snapshot);
        var added = session.Add(MenuSession.AnotherProgram(MyApp, snapshot), "My app");

        Assert.Equal("My app", added.Rows[8].Name);
        Assert.Equal("MYAPP.ELF on memory card 1, or MYAPP.ELF on the USB stick", added.Rows[8].Starts);
        Assert.Equal(["Free HDBoot Configurator", "Restart System", "Shutdown System"], added.Rows.Skip(9).Select(row => row.Name));
        Assert.Equal(["Added: My app · starts MYAPP.ELF on memory card 1, or MYAPP.ELF on the USB stick"], added.ChangeItems);

        // The lines Add item… writes for Loadout Bay on that PS2, with this item's: item 9, its two paths, no arg_ line,
        // and every other byte as it was (98 to 100 kept at the bottom).
        var bay = Encoding.Latin1.GetString(SetupFixture("FREEHDB-console-bay.CNF"));
        var at = bay.IndexOf("name_OSDSYS_ITEM_9 = Loadout Bay", StringComparison.Ordinal);
        var eol = bay[(at + "name_OSDSYS_ITEM_9 = Loadout Bay".Length)..bay.IndexOf("path1_OSDSYS_ITEM_9", at, StringComparison.Ordinal)];
        var expected = bay[..at] + "name_OSDSYS_ITEM_9 = My app" + eol + "path1_OSDSYS_ITEM_9 = mc0:/APPS/MYAPP.ELF" + eol + "path2_OSDSYS_ITEM_9 = mass:/MYAPP.ELF" + eol;
        Assert.Equal(expected, Encoding.Latin1.GetString(added.Files()[FreeHdBootCnf]!));
        Assert.DoesNotContain("arg_OSDSYS_ITEM_9", Encoding.Latin1.GetString(added.Files()[FreeHdBootCnf]!), StringComparison.Ordinal);
    }

    [Fact]
    public void OsdMenuGivesItTheNumberAfterTheHighestOrTheFirstFree()
    {
        var osd = OnCard("fmcb", Card1OsdMenu, "name_OSDSYS_ITEM_1 = Browser\r\npath1_OSDSYS_ITEM_1 = OSDSYS\r\nname_OSDSYS_ITEM_5 = Disc\r\npath1_OSDSYS_ITEM_5 = cdrom\r\n");
        var written = Encoding.Latin1.GetString(Session(osd).Add(MenuSession.AnotherProgram(["mc?:/APPS/MYAPP.ELF"], osd), "My app").Files()[Card1OsdMenu]!);
        Assert.EndsWith("name_OSDSYS_ITEM_6 = My app\r\npath1_OSDSYS_ITEM_6 = mc?:/APPS/MYAPP.ELF\r\n", written, StringComparison.Ordinal);

        var high = OnCard("fmcb", Card1OsdMenu, "name_OSDSYS_ITEM_2 = Browser\r\npath1_OSDSYS_ITEM_2 = OSDSYS\r\nname_OSDSYS_ITEM_200 = Disc\r\npath1_OSDSYS_ITEM_200 = cdrom\r\n");
        var first = Encoding.Latin1.GetString(Session(high).Add(MenuSession.AnotherProgram(["mass:/MYAPP.ELF"], high), "My app").Files()[Card1OsdMenu]!);
        Assert.EndsWith("name_OSDSYS_ITEM_1 = My app\r\npath1_OSDSYS_ITEM_1 = mass:/MYAPP.ELF\r\n", first, StringComparison.Ordinal);
    }

    [Fact]
    public void Ps2bblTakesItOnAFreeButton()
    {
        var snapshot = OnCard("ps2bbl", Ps2bblCard, "LK_AUTO_E1 = " + OplItem + "\r\n");
        var added = Session(snapshot).AddButton("R1", MenuSession.AnotherProgram(MyApp, snapshot));
        Assert.Equal(["Added: MYAPP.ELF on memory card 1 on R1"], added.ChangeItems);
        Assert.Equal(
            "LK_AUTO_E1 = " + OplItem + "\r\nLK_R1_E1 = mc0:/APPS/MYAPP.ELF\r\nLK_R1_E2 = mass:/MYAPP.ELF\r\n",
            Encoding.Latin1.GetString(added.Files()[Ps2bblCard]!));
    }

    [Fact]
    public void ItCountsTowardTheGuardsFilesEitherCardTwice()
    {
        // 511 files: one file more fits, either memory card (two files) doesn't.
        var info = LaunchersInfo("1", "fmcb|" + FreeHdBootCnf) + "config_unparsed=0\n" + string.Concat(Enumerable.Range(1, 511).Select(at => "launch=hdd0:+OPL/APPS/A" + at + "/a.elf\n"));
        var snapshot = Snapshot(info, FileOf(FreeHdBootCnf, MenuText("Open PS2 Loader|" + OplItem)));
        var session = Session(snapshot);
        Assert.Null(session.GuardRefusal(MenuSession.AnotherProgram(["mc0:/APPS/MYAPP.ELF"], snapshot)));
        Assert.Equal(MenuTexts.GuardFull, session.GuardRefusal(MenuSession.AnotherProgram(["mc?:/APPS/MYAPP.ELF"], snapshot)));
    }

    [Fact]
    public void OnlyValuesTheDialogMakesAreTaken()
    {
        var snapshot = Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, MenuText("Browser|OSDSYS")));
        Assert.Throws<ArgumentException>(() => MenuSession.AnotherProgram([], snapshot));
        Assert.Throws<ArgumentException>(() => MenuSession.AnotherProgram(["mc0:/A.ELF", "mc0:/B.ELF", "mc0:/C.ELF", "mc0:/D.ELF"], snapshot));
        Assert.Throws<ArgumentException>(() => MenuSession.AnotherProgram(["mc0:/APPS/X?.ELF"], snapshot));
        Assert.Throws<ArgumentException>(() => MenuSession.AnotherProgram(["mass0:/X.ELF"], snapshot));
        Assert.Throws<ArgumentException>(() => MenuSession.AnotherProgram(["OSDSYS"], snapshot));
    }
}
