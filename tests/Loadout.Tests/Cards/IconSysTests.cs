using System.Numerics;
using Loadout.Setup;

namespace Loadout.Cards;

public sealed class IconSysTests
{
    [Fact]
    public void FullWidthTitleReadsPlainInItsTwoLines()
    {
        var sys = IconSys.Parse(IconFixtures.Sys(IconFixtures.Wide("LOADOUT TEST"), breakAt: 14))!;

        Assert.Equal("LOADOUT", sys.Line1);
        Assert.Equal("TEST", sys.Line2);
        Assert.Equal("LOADOUT TEST", sys.Title);
    }

    [Fact]
    public void NamesColoursAndLightsReadFromTheirPlaces()
    {
        var sys = IconSys.Parse(IconFixtures.Sys(
            IconFixtures.Wide("SAVE"),
            breakAt: 8,
            lightDirections: [new(0.5f, -0.5f, 0.25f), new(0f, -0.4f, -0.1f), new(-1f, 10f, 2f)],
            lightColours: [new(0.5f, 0.25f, 1f), new(1.5f, 64f, -0.5f), new(0f, 0.1f, 0f)],
            ambient: new(0.5f, 0.75f, 1f)))!;

        Assert.Equal("list.ico", sys.ListIcon);
        Assert.Equal("copy.ico", sys.CopyIcon);
        Assert.Equal("delete.ico", sys.DeleteIcon);

        // Top left, top right, bottom left, bottom right, 0 to 255 as stored; a number past 255 is 255.
        Assert.Equal([new(10, 20, 30, 0), new(40, 50, 60, 0), new(70, 80, 90, 0), new(100, 110, 255, 128)], sys.Background);
        Assert.Equal(0.75f, sys.BackgroundAlpha); // 0x60 of 0x80
        Assert.Equal([new Vector3(0.5f, -0.5f, 0.25f), new Vector3(0f, -0.4f, -0.1f), new Vector3(-1f, 10f, 2f)], sys.LightDirections);

        // 1.0 is 128, as the PS2 scales a colour, so that a light brighter than 1.0 keeps its strength up to 255.
        Assert.Equal([new(64, 32, 128, 0), new(192, 255, 0, 0), new(0, 13, 0, 0)], sys.LightColours);
        Assert.Equal(new Rgba(64, 96, 128, 0), sys.Ambient);
    }

    [Theory]
    [InlineData(0, "LOADOUT TEST", "")]
    [InlineData(24, "LOADOUT TEST", "")]
    [InlineData(200, "LOADOUT TEST", "")]
    [InlineData(16, "LOADOUT", "TEST")]
    [InlineData(13, "LOADOUT", "TEST")] // inside the T, so after it
    public void TheBreakMayBeAtAnEndOrAfterTheSpaceOrInsideACharacter(int breakAt, string line1, string line2)
    {
        var sys = IconSys.Parse(IconFixtures.Sys(IconFixtures.Wide("LOADOUT TEST"), breakAt))!;

        Assert.Equal(line1, sys.Line1);
        Assert.Equal(line2, sys.Line2);
        Assert.Equal("LOADOUT TEST", sys.Title);
    }

    [Fact]
    public void ATitleThatFillsItsFieldHasNoEndToFind()
    {
        var title = new string('A', 34);

        var sys = IconSys.Parse(IconFixtures.Sys(IconFixtures.Wide(title), breakAt: 32))!;

        Assert.Equal(new string('A', 16), sys.Line1);
        Assert.Equal(new string('A', 18), sys.Line2);
    }

    [Fact]
    public void AByteShiftJisCantReadIsTheReplacementCharacter()
    {
        // 0x85 0xFF is no character, and a user-defined one (0xF0 0x40) has nothing to show. A control character (0x0A)
        // and the first half of a character at the end (0x81) are left out.
        byte[] title = [0x82, 0x60, 0x85, 0xFF, 0x82, 0x61, 0x0A, 0xF0, 0x40, 0x81];

        var sys = IconSys.Parse(IconFixtures.Sys(title, breakAt: 0))!;

        Assert.Equal("A" + (char)0xFFFD + "B" + (char)0xFFFD, sys.Line1);
    }

    [Fact]
    public void LightsThatArentNumbersAreNone()
    {
        var sys = IconSys.Parse(IconFixtures.Sys(
            IconFixtures.Wide("SAVE"),
            breakAt: 8,
            lightDirections: [new(float.NaN, 0f, 1f), new(float.PositiveInfinity, 0f, 0f), Vector3.UnitY],
            lightColours: [new(float.NaN, float.NegativeInfinity, 1f), Vector3.One, Vector3.One]))!;

        Assert.Equal([new Vector3(0f, 0f, 1f), Vector3.Zero, Vector3.UnitY], sys.LightDirections);
        Assert.Equal(new Rgba(0, 0, 128, 0), sys.LightColours[0]);
    }

    [Theory]
    [InlineData(964)]
    [InlineData(965)]
    [InlineData(1_776)] // the one in the PS2's own "Your System Configuration"
    public void AsLongAsItShouldBeOrLongerReads(int length)
    {
        var file = IconFixtures.Sys(IconFixtures.Wide("LOADOUT TEST"), breakAt: 14);
        Array.Resize(ref file, length);

        Assert.Equal("LOADOUT TEST", IconSys.Parse(file)?.Title);
    }

    [Fact]
    public void AShorterOneOrAnotherMagicIsntOne()
    {
        var file = IconFixtures.Sys(IconFixtures.Wide("SAVE"), breakAt: 8);

        Assert.Null(IconSys.Parse([]));
        Assert.Null(IconSys.Parse(file.AsSpan(0, 963)));
        file[3] = (byte)'X';
        Assert.Null(IconSys.Parse(file));
    }

    [Fact]
    public void OplsOwnReads()
    {
        var sys = IconSys.Parse(OplFiles.IconSys)!;

        Assert.Equal("Open PS2 Loader", sys.Line1);
        Assert.Equal("Settings", sys.Line2);
        Assert.Equal("Open PS2 Loader Settings", sys.Title);
        Assert.Equal("opl.icn", sys.ListIcon);
        Assert.Equal(new Rgba(3, 63, 184, 0), sys.Background[1]);
    }
}
