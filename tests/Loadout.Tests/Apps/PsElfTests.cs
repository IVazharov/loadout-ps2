using System.Text;

namespace Loadout.Apps;

public sealed class PsElfTests
{
    [Fact]
    public void WLaunchElfsHeaderIsAPs2Program()
    {
        Assert.Equal(52, AppFixtures.WLaunchElfHeader.Length);
        Assert.True(PsElf.IsPs2Elf(AppFixtures.WLaunchElfHeader));
    }

    [Fact]
    public void AWindowsProgramIsNot()
    {
        var program = new byte[512];
        "MZ"u8.CopyTo(program);
        "PE\0\0"u8.CopyTo(program.AsSpan(0x80));

        Assert.False(PsElf.IsPs2Elf(program));
    }

    [Fact]
    public void TextIsNot() =>
        Assert.False(PsElf.IsPs2Elf(Encoding.ASCII.GetBytes("title=wLaunchELF\nboot=BOOT.ELF\nand some more text to pass 52 bytes\n")));

    [Theory]
    [InlineData(4, 2)] // 64-bit
    [InlineData(5, 2)] // big-endian
    [InlineData(16, 1)] // relocatable, not a program
    [InlineData(18, 3)] // for an x86 PC
    public void AnotherKindOfElfIsNot(int offset, byte value)
    {
        var elf = AppFixtures.WLaunchElfHeader.ToArray();
        elf[offset] = value;

        Assert.False(PsElf.IsPs2Elf(elf));
    }

    [Fact]
    public void AHeaderCutShortIsNot() => Assert.False(PsElf.IsPs2Elf(AppFixtures.WLaunchElfHeader.AsSpan(0, 51)));
}
