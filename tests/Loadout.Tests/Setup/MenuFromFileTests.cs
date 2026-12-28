using Loadout.Files;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

/// <summary>"Add to the start-up menu…" of a program on the Files tab (<see cref="MenuFromFile"/>).</summary>
public sealed class MenuFromFileTests
{
    private const string Program = "hdd0:+MEDIA/APPS/wLE/BOOT.ELF";

    private static SetupSnapshot FreeHdBoot(params string[] items) => Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, MenuText(items)));

    private static string? Off(SetupSnapshot snapshot, string path)
    {
        var set = StartupMenus.Of(snapshot);
        return MenuFromFile.Off(set, set.Menus is [var menu, ..] ? MenuSession.From(menu, snapshot) : null, snapshot, path);
    }

    [Theory]
    [InlineData(Program)]
    [InlineData("mc0:/BOOT/BOOT.ELF")]
    [InlineData("mc1:/BOOT/BOOT.ELF")]
    [InlineData("mass0:/x.elf")]
    public void AMenuWithRoomTakesAnyPlacesProgram(string path) => Assert.Null(Off(FreeHdBoot("Browser|OSDSYS"), path));

    [Fact]
    public void WhyNotIsTheMenusOwnReason()
    {
        const string yet = "Loadout hasn't read a start-up menu on this PS2 yet.";
        Assert.Equal(yet, MenuFromFile.Off(null, null, null, Program));
        var full = FreeHdBoot([.. Enumerable.Range(1, 100).Select(i => "Item " + i + "|OSDSYS")]);
        Assert.Equal("Free HDBoot's menu holds 100 items at most.", Off(full, Program));
        Assert.Equal("This name has characters the PS2's launchers can't use.", Off(FreeHdBoot("Browser|OSDSYS"), "mass0:/a%5B1%5D.elf"));

        // FreeMcBoot on a card of a PS2 that doesn't start from its hard disk: the paths dialog wouldn't offer that either.
        const string card = "mc0:/SYS-CONF/FREEMCB.CNF";
        var onCard = Snapshot(LaunchersInfo("0", "fmcb|" + card), FileOf(card, MenuText("Browser|OSDSYS")));
        Assert.Equal("FreeMcBoot on memory card 1 starts nothing from the hard disk, so the hard disk isn't offered.", Off(onCard, Program));
        Assert.Null(Off(onCard, "mc0:/BOOT/BOOT.ELF"));

        // No menu at all: the tab's own card.
        var none = Snapshot();
        Assert.Equal(StartupMenus.Of(none).Card!.TrimEnd('.') + ".", Off(none, Program));

        // One Loadout leaves as it is, with why.
        var broken = Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, "no menu"));
        Assert.Equal(StartupMenus.Of(broken).Menus[0].ReadOnly, Off(broken, Program));
        Assert.False(string.IsNullOrEmpty(Off(broken, Program)));
    }

    [Fact]
    public void AnAppInOplsAppsIsItsOwnChoiceAndAnyOtherAPath()
    {
        var snapshot = FreeHdBoot("Browser|OSDSYS") with { Apps = [AppInApps("wLaunchELF", "wLaunchELF", "BOOT.ELF")] };
        var choices = MenuSession.Choices(StartupMenus.Of(snapshot).Menus[0], snapshot, []);
        var at = MenuFromFile.ChoiceOf(choices, "hdd0:+OPL/APPS/wLaunchELF/boot.elf");
        Assert.Equal("wLaunchELF", choices[at!.Value].Name);
        Assert.Null(MenuFromFile.ChoiceOf(choices, Program));
        Assert.Null(MenuFromFile.ChoiceOf(choices, "hdd0:+OPL/APPS/wLaunchELF/other.elf"));

        Assert.Equal(new PathRow(PathDevice.HardDisk, "+MEDIA", "APPS/wLE/BOOT.ELF"), MenuFromFile.RowOf(Program));
        Assert.Equal(new PathRow(PathDevice.UsbStick, string.Empty, "x.elf"), MenuFromFile.RowOf("mass0:/x.elf"));
        Assert.Null(MenuFromFile.RowOf("mass0:/a%5B1%5D.elf"));
    }

    [Theory]
    [InlineData(Program, "wLE")]
    [InlineData("mass0:/BOOT.ELF", "BOOT")]
    [InlineData("mass0:/APPS/uLaunch.elf", "uLaunch")]
    public void ANewItemIsNamedByItsFileOrItsFolder(string path, string name) => Assert.Equal(name, MenuFromFile.NameOf(path));

    // The box only offers the partitions it knows of: the picked program's is one of them.
    [Fact]
    public void ThePathsDialogListsTheProgramsPartition()
    {
        var snapshot = FreeHdBoot("Browser|OSDSYS");
        var menu = StartupMenus.Of(snapshot).Menus[0];
        Assert.DoesNotContain("+MEDIA", new MenuPaths(menu, snapshot).Partitions);
        Assert.Contains("+MEDIA", new MenuPaths(menu, snapshot, partition: "+MEDIA").Partitions);
        Assert.Equal(new MenuPaths(menu, snapshot).Partitions, new MenuPaths(menu, snapshot, partition: string.Empty).Partitions);
    }
}
