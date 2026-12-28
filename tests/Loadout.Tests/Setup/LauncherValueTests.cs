using System.Text;

namespace Loadout.Setup;

public sealed class LauncherValueTests
{
    // ps2/tests/fixtures/GUARD-VALUES.txt, which launchers_test.c reads too: each value with guard_from_launcher's answer,
    // and for a '?' a launcher fills in, whether guard_never_place holds on each card it names.
    private static List<(string Value, string Answer)> Table() =>
        [.. Encoding.ASCII.GetString(SetupScenes.Fixture("GUARD-VALUES.txt")).Split('\n')
            .Where(line => line.Length > 0 && line[0] != '#')
            .Select(line => (line[..line.IndexOf('\t', StringComparison.Ordinal)], line[(line.IndexOf('\t', StringComparison.Ordinal) + 1)..]))];

    private static string Answer(string value) => LauncherValue.Reads(value) switch
    {
        GuardReading.File => "file",
        GuardReading.Wild => LauncherValue.NeverPlace(value) ? "wild-never" : "wild",
        GuardReading.Command => "command",
        _ => "invalid",
    };

    [Fact]
    public void ReadsEveryValueOfTheSharedTableAsLoadoutBaysGuardDoes()
    {
        var table = Table();
        Assert.True(table.Count >= 120, "The table holds " + table.Count + " values.");
        Assert.Contains(table, row => row.Answer == "wild-never");
        var wrong = table.Where(row => Answer(row.Value) != row.Answer)
            .Select(row => row.Value + ": " + Answer(row.Value) + ", the table says " + row.Answer)
            .ToList();
        Assert.Empty(wrong);
    }

    [Fact]
    public void ACharacterBeyondAsciiIsNeverRead()
    {
        // The guard's names take printable ASCII only; a Latin-1 letter that folds to an ASCII one isn't a command either.
        Assert.Equal(GuardReading.NotRead, LauncherValue.Reads("mass:/CAFÉ.ELF"));
        Assert.Equal(GuardReading.NotRead, LauncherValue.Reads("hdd0:+ÖPL:pfs:/X.ELF"));
        Assert.Equal(GuardReading.NotRead, LauncherValue.Reads("$CDVD\u00A0"));
    }

    [Theory]
    [InlineData("mc0:/APPS/X.ELF", false)]
    [InlineData("OPL", false)]
    [InlineData("1", false)]
    [InlineData("-nologo", false)]
    [InlineData("rom0:OSDSYS", false)]
    [InlineData("OSDSYS", false)]
    [InlineData("$CDVD", false)]
    [InlineData("mass1:/X.ELF", true)]
    [InlineData("  mass1:/X.ELF ", true)]
    [InlineData("pfs0:/APPS/X.ELF", true)]
    [InlineData("usb2:/X.ELF", true)]
    [InlineData("$FOO", true)]
    [InlineData("mc0:/APPS/X~1.ELF", true)]
    [InlineData("mc0:/APPS/?.ELF", true)]
    [InlineData("hdd0:+O?L:pfs:/X.ELF", true)]
    [InlineData("mc?:/B?DATA-SYSTEM/X.ELF", false)]
    [InlineData("mc?:/B?EXEC-SYSTEM/OSDSYS.ELF", false)]
    [InlineData(" mc?:/B?DATA-SYSTEM/HDLOADER.ELF\r", false)]
    [InlineData("$RUNKELF:mc0:/B?DATA-SYSTEM/X.KELF", false)]
    [InlineData("hdd0:__sysconf:pfs:/FMCB/?.ELF", false)]
    [InlineData("mc0:/SYS-CONF/?.CNF", true)]
    public void UnparsesOnlyAValueTheLaunchersAskTheGuardAboutThatItCantRead(string value, bool unparses) =>
        Assert.Equal(unparses, LauncherValue.Unparses(value));

    [Fact]
    public void AValueTooLongUnparsesWhenItLooksLikeAPath()
    {
        // A path over 255 characters is unread, even behind $RUNKELF:, which the guard counts after; a word never is.
        Assert.True(LauncherValue.Unparses("mass:/" + string.Concat(Enumerable.Repeat(new string('B', 60) + "/", 5)) + "X.ELF"));
        Assert.False(LauncherValue.Unparses("$RUNKELF:mass:/" + string.Concat(Enumerable.Repeat(new string('B', 60) + "/", 4)) + new string('C', 1) + ".ELF"));
        Assert.False(LauncherValue.Unparses(new string('A', 600)));
    }

    [Fact]
    public void AValueTheLaunchersLinesCantHoldUnparsesThoughTheGuardWouldTakeIt()
    {
        // launchers.c reads a value into 512 bytes: one of 512 characters or more, trimmed, that it would ask the guard
        // about is unread there, though the guard calls a separator's $! a command at any length; rom0: it never asks about.
        var command = "$!" + new string('A', 509);
        Assert.Equal(GuardReading.Command, LauncherValue.Reads(command + "AA"));
        Assert.False(LauncherValue.Unparses(command));
        Assert.False(LauncherValue.Unparses(" " + command + " \t"));
        Assert.True(LauncherValue.Unparses(command + "A"));
        Assert.False(LauncherValue.Unparses("rom0:" + new string('X', 600)));
    }

    [Theory]
    [InlineData("mc?:/B?DATA-SYSTEM/BOOT.ELF", true)]
    [InlineData("mc0:/SYS-CONF/FMCB_CFG.ELF", true)]
    [InlineData("hdd0:__system:pfs:/osd/x.elf", true)]
    [InlineData("mass:/FREEHDB.CNF", true)]
    [InlineData("mc0:/APPS/X.ELF", false)]
    [InlineData("hdd0:+OPL:pfs:/X.ELF", false)]
    [InlineData("hdd0:__newname:pfs:/X.ELF", true)]
    [InlineData("hdd0:__net:pfs:/X.ELF", true)]
    [InlineData("hdd0:__common:pfs:/X.ELF", false)]
    [InlineData("hdd0:__COMMON:pfs:/X.ELF", true)]
    [InlineData("hdd0: __system:pfs:/osd/x.elf", true)]
    [InlineData("hdd0:  PP.FHDB.APPS:pfs:/X.ELF", true)]
    [InlineData("hdd0: __common:pfs:/X.ELF", false)]
    [InlineData("hdd0:__comm?n:pfs:/X.ELF", false)]
    [InlineData("hdd0:__common?:pfs:/X.ELF", true)]
    [InlineData("hdd0:+MEDIA:pfs:/X.ELF", false)]
    [InlineData("hdd0:PP.FHDB.APPS:pfs:/X.ELF", true)]
    [InlineData("OSDSYS", false)]
    [InlineData("mass1:/RESCUE.ELF", false)]
    public void APlaceTheGuardNeverChangesIsToldAsItTellsIt(string value, bool never) =>
        Assert.Equal(never, LauncherValue.NeverPlace(value));

    [Theory]
    [InlineData(MenuFamily.FreeHdBoot, PathDevice.MemoryCard1, null, "mc0:/APPS/MYAPP.ELF")]
    [InlineData(MenuFamily.FreeHdBoot, PathDevice.MemoryCard2, null, "mc1:/APPS/MYAPP.ELF")]
    [InlineData(MenuFamily.FreeHdBoot, PathDevice.EitherCard, null, "mc?:/APPS/MYAPP.ELF")]
    [InlineData(MenuFamily.FreeHdBoot, PathDevice.UsbStick, null, "mass:/APPS/MYAPP.ELF")]
    [InlineData(MenuFamily.FreeHdBoot, PathDevice.HardDisk, "+OPL", "hdd0:+OPL:pfs:/APPS/MYAPP.ELF")]
    [InlineData(MenuFamily.FreeMcBoot, PathDevice.EitherCard, null, "mc?:/APPS/MYAPP.ELF")]
    [InlineData(MenuFamily.FreeMcBoot, PathDevice.HardDisk, "__common", "hdd0:__common:pfs:/APPS/MYAPP.ELF")]
    [InlineData(MenuFamily.FunTuna, PathDevice.UsbStick, null, "mass:/APPS/MYAPP.ELF")]
    [InlineData(MenuFamily.OsdMenu, PathDevice.MemoryCard1, null, "mc0:/APPS/MYAPP.ELF")]
    [InlineData(MenuFamily.OsdMenu, PathDevice.HardDisk, "__sysconf", "hdd0:__sysconf:pfs:/APPS/MYAPP.ELF")]
    [InlineData(null, PathDevice.UsbStick, null, "mass:/APPS/MYAPP.ELF")]
    [InlineData(null, PathDevice.HardDisk, "+OPL", "hdd0:+OPL:pfs:/APPS/MYAPP.ELF")]
    public void MakesTheValueInTheLaunchersFormAndSplitsItBack(MenuFamily? family, PathDevice device, string? partition, string value)
    {
        Assert.Equal(value, LauncherValue.Make(family, device, partition, "APPS/MYAPP.ELF"));
        Assert.Equal(GuardReading.File, LauncherValue.Reads(value));
        Assert.Equal((device, partition ?? string.Empty, "APPS/MYAPP.ELF"), LauncherValue.Split(value));
    }

    [Fact]
    public void MakesOnlyWhatTheGuardReadsAsAFile()
    {
        // FunTuna has no hard disk support; no device, no name, a name the Bay's lists can't carry, a ? or a too long value.
        Assert.Throws<ArgumentException>(() => LauncherValue.Make(MenuFamily.FunTuna, PathDevice.HardDisk, "+OPL", "APPS/X.ELF"));
        Assert.Throws<ArgumentException>(() => LauncherValue.Make(MenuFamily.FreeHdBoot, PathDevice.None, null, "APPS/X.ELF"));
        Assert.Throws<ArgumentException>(() => LauncherValue.Make(MenuFamily.FreeHdBoot, PathDevice.MemoryCard1, null, string.Empty));
        Assert.Throws<ArgumentException>(() => LauncherValue.Make(MenuFamily.FreeHdBoot, PathDevice.MemoryCard1, null, "APPS//X.ELF"));
        Assert.Throws<ArgumentException>(() => LauncherValue.Make(MenuFamily.FreeHdBoot, PathDevice.MemoryCard1, null, "APPS/X?.ELF"));
        Assert.Throws<ArgumentException>(() => LauncherValue.Make(MenuFamily.FreeHdBoot, PathDevice.MemoryCard1, null, "APPS/X,ELF"));
        Assert.Throws<ArgumentException>(() => LauncherValue.Make(MenuFamily.FreeHdBoot, PathDevice.MemoryCard1, null, "APPS/X.ELF."));
        Assert.Throws<ArgumentException>(() => LauncherValue.Make(MenuFamily.FreeHdBoot, PathDevice.MemoryCard1, null, "/APPS/X.ELF"));
        Assert.Throws<ArgumentException>(() => LauncherValue.Make(MenuFamily.FreeHdBoot, PathDevice.HardDisk, string.Empty, "APPS/X.ELF"));
        Assert.Throws<ArgumentException>(() => LauncherValue.Make(MenuFamily.FreeHdBoot, PathDevice.HardDisk, "+O?L", "APPS/X.ELF"));
        Assert.Throws<ArgumentException>(() => LauncherValue.Make(MenuFamily.FreeHdBoot, PathDevice.HardDisk, new string('P', 33), "APPS/X.ELF"));
        // A space before a partition's name, which the hard disk's driver skips: another partition than the name says.
        Assert.Throws<ArgumentException>(() => LauncherValue.Make(MenuFamily.FreeHdBoot, PathDevice.HardDisk, " +OPL", "APPS/X.ELF"));
        var longest = new string('A', 63) + "/" + new string('B', 63) + "/" + new string('C', 63) + "/" + new string('D', 54) + ".ELF";
        Assert.Equal(255, LauncherValue.Make(MenuFamily.FreeHdBoot, PathDevice.UsbStick, null, longest[1..]).Length);
        Assert.Throws<ArgumentException>(() => LauncherValue.Make(MenuFamily.FreeHdBoot, PathDevice.UsbStick, null, longest));
    }

    [Theory]
    [InlineData("MC0:/APPS/X.ELF", PathDevice.MemoryCard1, "", "APPS/X.ELF")]
    [InlineData("mc?:/X.ELF", PathDevice.EitherCard, "", "X.ELF")]
    [InlineData("Mass:/X.ELF", PathDevice.UsbStick, "", "X.ELF")]
    [InlineData("HDD0:+OPL:PFS:/APPS/X.ELF", PathDevice.HardDisk, "+OPL", "APPS/X.ELF")]
    public void SplitsEachFormTheDialogOffersInAnyCase(string value, PathDevice device, string partition, string inner) =>
        Assert.Equal((device, partition, inner), LauncherValue.Split(value));

    [Theory]
    [InlineData("mass0:/X.ELF")]
    [InlineData("usb:/X.ELF")]
    [InlineData("mc0:/")]
    [InlineData("mc0:X.ELF")]
    [InlineData("mc0:/APPS//X.ELF")]
    [InlineData("mc0:/APPS/X,ELF")]
    [InlineData("hdd0:+OPL/APPS/X.ELF")]
    [InlineData("hdd0:+OPL:pfs:APPS/X.ELF")]
    [InlineData("hdd0: +OPL:pfs:/APPS/X.ELF")]
    [InlineData("pfs0:/APPS/X.ELF")]
    [InlineData("$RUNKELF:mc0:/X.KELF")]
    [InlineData("/APPS/X.ELF")]
    [InlineData("OSDSYS")]
    public void SplitsNothingElse(string value) => Assert.Null(LauncherValue.Split(value));
}
