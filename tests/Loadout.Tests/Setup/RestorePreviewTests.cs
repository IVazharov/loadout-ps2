using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

public sealed class RestorePreviewTests
{
    private const string DiskSettings = "hdd0:+OPL/conf_opl.cfg";

    private const string DiskNetwork = "hdd0:+OPL/conf_network.cfg";

    private const string CardSettings = "mc0:/OPL/conf_opl.cfg";

    private const string OplItem = "hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF";

    private const string Ps2bblCard = "mc0:/SYS-CONF/PS2BBL.INI";

    private const string StickFmcb = "mass0:/FREEMCB.CNF";

    private const string Card1Fmcb = "mc0:/SYS-CONF/FREEMCB.CNF";

    private const string Card1OsdMenu = "mc0:/SYS-CONF/OSDMENU.CNF";

    private const string CantRead = "Loadout can't read this version safely, so it can't list what it changes.";

    private static RestoreVersion Version(params (string Path, string Text)[] files) =>
        new("As it was on 27 Nov 2026 at 10:42 · on this PC", OnPs2: false, files.ToDictionary(file => file.Path, file => (byte[]?)Latin1(file.Text)), Enabled: true);

    private static IReadOnlyList<string> Texts(IReadOnlyList<PreviewLine> lines) => [.. lines.Select(line => line.Text)];

    private static IReadOnlyList<PreviewLine> Opl(SetupSnapshot snapshot, RestoreVersion version) => RestorePreview.Of(version, snapshot, OplForm.From(snapshot));

    private static IReadOnlyList<PreviewLine> Menu(SetupSnapshot snapshot, RestoreVersion version) =>
        RestorePreview.Of(version, snapshot, StartupMenus.Of(snapshot).Menus[0]);

    [Fact]
    public void OplsSettingsChangeInSavesWordsFromNowToTheVersionWithTheOthersCountedInATooltip()
    {
        var snapshot = Snapshot(FileOf(DiskSettings, "app_mode=2\r\neth_mode=2\r\ngui_theme=green\r\n"));

        var lines = Opl(snapshot, Version((DiskSettings, "app_mode=1\r\neth_mode=1\r\ngui_theme=blue\r\nhdd_cache=8\r\n")));

        Assert.Equal(
            ["Network games (ETH Start Mode): Auto → Manual", "Apps (Applications Start Mode): Auto → Manual", "And 2 settings this page doesn't show."],
            Texts(lines));
        Assert.Equal([null, null, "gui_theme: green → blue\nhdd_cache: not set → 8"], lines.Select(line => line.Tip));
        // The keys, reachable without hovering: the list's Show them adds them, muted (U3).
        Assert.Equal(["gui_theme: green → blue", "hdd_cache: not set → 8"], lines[^1].Details);
        Assert.All(lines, line => Assert.Equal(PreviewKind.Change, line.Kind));

        // As the only line, it says so whole: "Only …", the singular too.
        Assert.Equal(["Only 2 settings this page doesn't show change."], Texts(Opl(snapshot, Version((DiskSettings, "app_mode=2\r\neth_mode=2\r\ngui_theme=blue\r\nhdd_cache=8\r\n")))));
        Assert.Equal(["Only 1 setting this page doesn't show changes."], Texts(Opl(snapshot, Version((DiskSettings, "app_mode=2\r\neth_mode=2\r\ngui_theme=blue\r\n")))));
        Assert.Equal("Restoring this version changes:", RestorePreview.Heading);
        Assert.Equal(8, RestorePreview.ShownLines);
    }

    [Fact]
    public void TheNetworkFileNeverShowsThePasswordAndBothFilesAreNamedWhenBothChange()
    {
        var snapshot = Snapshot(
            FileOf(DiskSettings, "eth_mode=2\r\n"),
            FileOf(DiskNetwork, "smb_ip=192.168.0.20\r\nsmb_pass=secret\r\nsmb_password_old=hidden1\r\n"));

        var lines = Opl(snapshot, Version(
            (DiskSettings, "eth_mode=1\r\n"),
            (DiskNetwork, "smb_ip=192.168.0.10\r\nsmb_pass=other\r\nsmb_password_old=hidden2\r\n")));

        Assert.Equal(
            ["In conf_opl.cfg:", "Network games (ETH Start Mode): Auto → Manual", "In conf_network.cfg:", "SMB Address: 192.168.0.20 → 192.168.0.10", "Password: changes", "And 1 setting this page doesn't show."],
            Texts(lines));
        // Headed as Save heads them, as headings (F37).
        Assert.Equal([PreviewKind.Heading, PreviewKind.Change, PreviewKind.Heading, PreviewKind.Change, PreviewKind.Change, PreviewKind.Change], lines.Select(line => line.Kind));
        Assert.Equal("smb_password_old: changes", lines[^1].Tip);
        Assert.DoesNotContain(lines, line => $"{line.Text} {line.Tip}".Contains("secret", StringComparison.Ordinal) || $"{line.Text} {line.Tip}".Contains("other", StringComparison.Ordinal)
            || $"{line.Text} {line.Tip}".Contains("hidden", StringComparison.Ordinal));

        // Only the network file changes: still headed by file, as the question names both, the other one said not to change (U10).
        Assert.Equal(
            ["conf_opl.cfg doesn't change.", "In conf_network.cfg:", "SMB Address: 192.168.0.20 → 192.168.0.10", "Password: changes", "And 1 setting this page doesn't show."],
            Texts(Opl(snapshot, Version((DiskSettings, "eth_mode=2\r\n"), (DiskNetwork, "smb_ip=192.168.0.10\r\nsmb_pass=other\r\nsmb_password_old=hidden2\r\n")))));
    }

    [Fact]
    public void AVersionOntoNoFileMakesOneAndOneTheSameAsNowSaysSo()
    {
        var none = Snapshot() with { Card1 = true };
        Assert.Equal(
            ["Makes conf_opl.cfg with:", "USB games (BDM Start Mode): Off → Auto"],
            Texts(Opl(none, Version((CardSettings, "usb_mode=2\r\n")))));

        var snapshot = Snapshot(FileOf(DiskSettings, "app_mode=2\r\n"));
        var same = Version((DiskSettings, "app_mode=2\r\n")) with { SameAsNow = true, Enabled = false };
        Assert.Equal(["This version is the same as the file now."], Texts(Opl(snapshot, same)));
        Assert.Equal(["This version is the same as the files now."], Texts(Opl(snapshot, same with { Files = new Dictionary<string, byte[]?> { [DiskSettings] = Latin1("app_mode=2\r\n"), [DiskNetwork] = Latin1("x=1\r\n") } })));

        // Bytes that differ with every setting the same: the list says what changes.
        Assert.Equal(["Only the file's comments, blank lines or layout change."], Texts(Opl(snapshot, Version((DiskSettings, "# kept\r\napp_mode=2\r\n")))));
    }

    [Fact]
    public void AMenusItemsAreMatchedByWhatTheyStartThenByName()
    {
        var now = MenuText("Open PS2 Loader|" + OplItem, "wLE 2026|mc0:/BOOT/WLE.ELF", "Test 27|mc0:/APPS/T27.ELF", "Media|mc0:/APPS/SMS.ELF");
        var then = MenuText("wLaunchELF|mc0:/BOOT/WLE.ELF", "Open PS2 Loader|" + OplItem, "Media|mc0:/APPS/SMS2.ELF", "Browser|mc0:/APPS/BR.ELF") + "OSDSYS_Skip_Logo = 1\r\n";
        var snapshot = Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, now));

        Assert.Equal(
            ["Removed: Test 27", "Added: Browser", "Renamed: wLE 2026 → wLaunchELF", "Starts another file: Media", "The order changes.", "And 1 other line of FREEHDB.CNF changes."],
            Texts(Menu(snapshot, Version((FreeHdBootCnf, then)))));

        // Only a move: the order alone.
        var moved = MenuText("wLE 2026|mc0:/BOOT/WLE.ELF", "Open PS2 Loader|" + OplItem, "Test 27|mc0:/APPS/T27.ELF", "Media|mc0:/APPS/SMS.ELF");
        Assert.Equal(["The order changes."], Texts(Menu(snapshot, Version((FreeHdBootCnf, moved)))));
    }

    [Fact]
    public void PsbblsButtonsChangeButtonByButton()
    {
        var now = "LK_AUTO_E1 = " + OplItem + "\r\nLK_L2_E1 = mc0:/APPS/WLE.ELF\r\nLK_R1_E1 = mc0:/APPS/SMS.ELF\r\nSKIP_PS2LOGO = 0\r\n";
        var then = "LK_AUTO_E1 = " + OplItem + "\r\nLK_L2_E1 = mc0:/APPS/ULE.ELF\r\nLK_R2_E1 = mc0:/APPS/ESR.ELF\r\nSKIP_PS2LOGO = 1\r\n";
        var snapshot = Snapshot(LaunchersInfo("0", "ps2bbl|" + Ps2bblCard), FileOf(Ps2bblCard, now));

        Assert.Equal(
            ["L2: WLE.ELF → ULE.ELF", "Removed: SMS.ELF on R1", "Added: ESR.ELF on R2", "And 1 other line of PS2BBL.INI changes."],
            Texts(Menu(snapshot, Version((Ps2bblCard, then)))));
    }

    [Fact]
    public void TwoFilesThatChangeAlikeShowTheirLinesOnceAndApartUnderTheirPlaces()
    {
        var now = MenuText("Open PS2 Loader|" + OplItem);
        var snapshot = Snapshot(LaunchersInfo("0", "fmcb|" + StickFmcb, "fmcb|" + Card1Fmcb), FileOf(StickFmcb, now), FileOf(Card1Fmcb, now));
        var then = MenuText("Open PS2 Loader|" + OplItem, "Browser|mc0:/APPS/BR.ELF");

        Assert.Equal(["Added: Browser"], Texts(Menu(snapshot, Version((StickFmcb, then), (Card1Fmcb, then)))));
        Assert.Equal(
            ["In FREEMCB.CNF on the USB stick:", "Added: Browser", "In FREEMCB.CNF on memory card 1:", "Removed: Open PS2 Loader"],
            Texts(Menu(snapshot, Version((StickFmcb, then), (Card1Fmcb, MenuText())))));
    }

    [Fact]
    public void AVersionLoadoutCantReadSafelyListsNothingInPlaceOfAListThatWouldntBeTrue()
    {
        // OPL's file with a line that is no setting: OplConfigText refuses it, so no list, not every setting to its default.
        var snapshot = Snapshot(FileOf(DiskSettings, "app_mode=2\r\neth_mode=2\r\n"), FileOf(DiskNetwork, "smb_ip=192.168.0.20\r\n"));
        var odd = Version((DiskSettings, "app_mode=1\r\nnot a setting\r\n")) with { Enabled = false };
        Assert.Null(OplConfigText.Parse(odd.Files[DiskSettings]!));
        Assert.Equal([CantRead], Texts(Opl(snapshot, odd)));

        // One file of two that can't be read, or an empty one, is enough.
        Assert.Equal([CantRead], Texts(Opl(snapshot, Version((DiskSettings, "app_mode=1\r\n"), (DiskNetwork, "smb_ip\r\n")))));
        Assert.Equal([CantRead], Texts(Opl(snapshot, Version((DiskSettings, string.Empty)))));

        // A menu the strict parse refuses (an item numbered with a leading zero) gives no partial list.
        var menu = Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, MenuText("Open PS2 Loader|" + OplItem)));
        var loose = MenuText("Open PS2 Loader|" + OplItem) + "name_OSDSYS_ITEM_02 = Browser\r\npath1_OSDSYS_ITEM_02 = mc0:/APPS/BR.ELF\r\n";
        Assert.False(MenuFile.Parse(MenuFamily.FreeHdBoot, Latin1(loose)).Strict);
        Assert.Equal([CantRead], Texts(Menu(menu, Version((FreeHdBootCnf, loose)))));

        // PS2BBL's buttons alike (an entry with a leading zero).
        var buttons = Snapshot(LaunchersInfo("0", "ps2bbl|" + Ps2bblCard), FileOf(Ps2bblCard, "LK_AUTO_E1 = " + OplItem + "\r\n"));
        var looseButtons = "LK_AUTO_E1 = " + OplItem + "\r\nLK_L2_E01 = mc0:/APPS/ULE.ELF\r\n";
        Assert.False(Ps2bblFile.Parse(Latin1(looseButtons)).Strict);
        Assert.Equal([CantRead], Texts(Menu(buttons, Version((Ps2bblCard, looseButtons)))));
    }

    [Fact]
    public void OsdMenusSeparatorsAndItemsWithArgumentsAreMatchedAsTheyAre()
    {
        var now = "name_OSDSYS_ITEM_1 = $!Games\r\nname_OSDSYS_ITEM_2 = Open PS2 Loader\r\npath1_OSDSYS_ITEM_2 = " + OplItem + "\r\n"
            + "name_OSDSYS_ITEM_3 = Browser\r\npath1_OSDSYS_ITEM_3 = mc?:/BOOT/BOOT.ELF\r\narg_OSDSYS_ITEM_3 = -a\r\n";
        var snapshot = Snapshot(LaunchersInfo("0", "fmcb|" + Card1OsdMenu), FileOf(Card1OsdMenu, now));
        string Osd(params string[] items) => string.Concat(items.Select((item, at) => item.Replace("#", (at + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)));
        const string OplLines = "name_OSDSYS_ITEM_# = Open PS2 Loader\r\npath1_OSDSYS_ITEM_# = " + OplItem + "\r\n";

        // A new separator before the one there: added, never the old one renamed and itself added again.
        Assert.Equal(
            ["Added: Tools"],
            Texts(Menu(snapshot, Version((Card1OsdMenu, Osd("name_OSDSYS_ITEM_# = $!Tools\r\n", "name_OSDSYS_ITEM_# = $!Games\r\n", OplLines,
                "name_OSDSYS_ITEM_# = Browser\r\npath1_OSDSYS_ITEM_# = mc?:/BOOT/BOOT.ELF\r\narg_OSDSYS_ITEM_# = -a\r\n"))))));

        // The separator renamed, without its $!, and an item renamed that starts the same file with the same argument.
        Assert.Equal(
            ["Renamed: Games → Media", "Renamed: Browser → Web"],
            Texts(Menu(snapshot, Version((Card1OsdMenu, Osd("name_OSDSYS_ITEM_# = $!Media\r\n", OplLines,
                "name_OSDSYS_ITEM_# = Web\r\npath1_OSDSYS_ITEM_# = mc?:/BOOT/BOOT.ELF\r\narg_OSDSYS_ITEM_# = -a\r\n"))))));

        // Another name with another argument is another item; the separator gone is removed.
        Assert.Equal(
            ["Removed: Games", "Removed: Browser", "Added: Web"],
            Texts(Menu(snapshot, Version((Card1OsdMenu, Osd(OplLines,
                "name_OSDSYS_ITEM_# = Web\r\npath1_OSDSYS_ITEM_# = mc?:/BOOT/BOOT.ELF\r\narg_OSDSYS_ITEM_# = -b\r\n"))))));

        // The same name starting the same file with another argument: not another file.
        Assert.Equal(
            ["Starts with another argument: Browser"],
            Texts(Menu(snapshot, Version((Card1OsdMenu, Osd("name_OSDSYS_ITEM_# = $!Games\r\n", OplLines,
                "name_OSDSYS_ITEM_# = Browser\r\npath1_OSDSYS_ITEM_# = mc?:/BOOT/BOOT.ELF\r\narg_OSDSYS_ITEM_# = -b\r\n"))))));

        // The same name starting another file stays another file.
        Assert.Equal(
            ["Starts another file: Browser"],
            Texts(Menu(snapshot, Version((Card1OsdMenu, Osd("name_OSDSYS_ITEM_# = $!Games\r\n", OplLines,
                "name_OSDSYS_ITEM_# = Browser\r\npath1_OSDSYS_ITEM_# = mc?:/BOOT/WLE.ELF\r\narg_OSDSYS_ITEM_# = -a\r\n"))))));
    }

    [Fact]
    public void ItemsOfOneNameAreMatchedOneToOne()
    {
        const string Separator = "name_OSDSYS_ITEM_# = $!Games\r\n";
        const string OplLines = "name_OSDSYS_ITEM_# = Open PS2 Loader\r\npath1_OSDSYS_ITEM_# = " + OplItem + "\r\n";
        static string Osd(params string[] items) => string.Concat(items.Select((item, at) => item.Replace("#", (at + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)));

        // Two identical separators: one more is added, one fewer removed, never a rename or a move.
        var one = Snapshot(LaunchersInfo("0", "fmcb|" + Card1OsdMenu), FileOf(Card1OsdMenu, Osd(Separator, OplLines)));
        Assert.Equal(["Added: Games"], Texts(Menu(one, Version((Card1OsdMenu, Osd(Separator, OplLines, Separator))))));
        var two = Snapshot(LaunchersInfo("0", "fmcb|" + Card1OsdMenu), FileOf(Card1OsdMenu, Osd(Separator, OplLines, Separator)));
        Assert.Equal(["Removed: Games"], Texts(Menu(two, Version((Card1OsdMenu, Osd(Separator, OplLines))))));

        // Two items of one name, each starting its own file, swapped: only the order changes.
        var media = MenuText("Media|mc0:/APPS/A.ELF", "Media|mc0:/APPS/B.ELF");
        var swapped = MenuText("Media|mc0:/APPS/B.ELF", "Media|mc0:/APPS/A.ELF");
        var snapshot = Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, media));
        Assert.Equal(["The order changes."], Texts(Menu(snapshot, Version((FreeHdBootCnf, swapped)))));

        // One of them gone: the one whose file is gone is removed.
        Assert.Equal(["Removed: Media"], Texts(Menu(snapshot, Version((FreeHdBootCnf, MenuText("Media|mc0:/APPS/B.ELF"))))));
    }
}
