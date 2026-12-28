using Loadout.Setup;

namespace Loadout.Files;

/// <summary>"Copy PS2 path" (<see cref="Ps2PathText"/>).</summary>
public sealed class Ps2PathTextTests
{
    [Theory]
    [InlineData("hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF", "hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF")]
    [InlineData("hdd0:__common/OPL", "hdd0:__common:pfs:/OPL")]
    [InlineData("mc0:/BOOT/BOOT.ELF", "mc0:/BOOT/BOOT.ELF")]
    [InlineData("mc1:/APPS", "mc1:/APPS")]
    [InlineData("mass0:/APPS/x.elf", "mass:/APPS/x.elf")]
    [InlineData("mass0:/My app (1)/x.elf", "mass:/My app (1)/x.elf")]
    public void APathIsAsLaunchersWriteIt(string wire, string text)
    {
        Assert.Equal(text, Ps2PathText.Of(wire));

        // What a launcher's settings hold reads back as the very same file.
        Assert.NotNull(LauncherValue.Split(text));
        Assert.Equal(GuardReading.File, LauncherValue.Reads(text));
    }

    [Theory]
    [InlineData("mass0:/PS2BBL%5B05%5D.ELF")]
    [InlineData("mass0:/caf%E9/x.elf")]
    [InlineData("hdd0:+A%26B/x.elf")]
    [InlineData("mass0:/ends./x.elf")]
    [InlineData("mass0:/")]
    [InlineData("hdd0:+OPL")]
    [InlineData("nowhere")]
    public void ANameNoLauncherTakesAndAPlaceItselfHaveNone(string wire) => Assert.Null(Ps2PathText.Of(wire));

    [Fact]
    public void OneLongerThanALauncherReadsHasNone()
    {
        var folder = new string('a', 60) + "/";
        Assert.NotNull(Ps2PathText.Of("mass0:/" + string.Concat(Enumerable.Repeat(folder, 3)) + "x.elf"));
        Assert.Null(Ps2PathText.Of("mass0:/" + string.Concat(Enumerable.Repeat(folder, 4)) + "x.elf"));
    }
}
