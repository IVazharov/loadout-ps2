using System.Text;
using Loadout.Apps;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

/// <remarks>
/// PS2BBL reads only <c>LK_&lt;KEY&gt;_E1</c> to <c>E3</c> in upper case (src/main.c builds them with "LK_%s_E%d" for
/// j &lt; 3 and compares them with strcmp); PS2BBL Extended reads <c>NAME_&lt;KEY&gt;</c>, repeated <c>ARG_&lt;KEY&gt;_E#</c>
/// lines and entries up to E10 (CONFIG_KEY_INDEXES). SOURCES.txt in Setup/SetupFixtures cites them by line.
/// </remarks>
public sealed class Ps2bblFileTests
{
    private const string BayPath = "hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf";

    private static Ps2bblFile Read(string text) => Ps2bblFile.Parse(Latin1(text));

    private static string Text(Ps2bblFile file) => Encoding.Latin1.GetString(file.ToBytes());

    private static byte[] Bytes(string fixture) =>
        File.Exists(Path.Combine(AppContext.BaseDirectory, "Setup", "SetupFixtures", fixture)) ? SetupFixture(fixture) : Fixture(fixture);

    private static List<string> Lines(string text) => [.. text.Split('\n')];

    private static List<string> Keys(Ps2bblFile file) => [.. file.Entries.Select(entry => entry.Key)];

    // A line of one of these buttons' (LK_, NAME_ or ARG_ with the button's key).
    private static bool IsLineOf(string line, params string[] keys) =>
        keys.Any(key => line.StartsWith("LK_" + key + "_", StringComparison.Ordinal) || line.StartsWith("ARG_" + key + "_", StringComparison.Ordinal)
            || line.StartsWith("NAME_" + key + " ", StringComparison.Ordinal) || line.StartsWith("NAME_" + key + "=", StringComparison.Ordinal));

    [Theory]
    [InlineData("PS2BBL.INI", false, 8)]
    [InlineData("PS2BBL-1.2.0.INI", false, 8)]
    [InlineData("UMCS-PS2BBL.INI", false, 9)]
    [InlineData("UMCS-CONFIG.INI", false, 9)]
    [InlineData("PS2BBL-extended.INI", true, 15)]
    public void TheRealFilesReadStrictly(string fixture, bool extended, int entries)
    {
        var bytes = Bytes(fixture);

        var file = Ps2bblFile.Parse(bytes);

        Assert.True(file.Strict);
        Assert.Equal(extended, file.Extended);
        Assert.Equal(entries, file.Entries.Count);
        Assert.Equal(bytes, file.ToBytes());
    }

    [Fact]
    public void EntriesComeInTheButtonsOrder()
    {
        var file = Ps2bblFile.Parse(Fixture("PS2BBL.INI"));

        Assert.Equal(["AUTO", "SELECT", "START", "R1", "DOWN", "TRIANGLE", "CROSS", "SQUARE"], Keys(file));
        Assert.Equal(["$OSDSYS"], file.Entries[4].Paths);
        Assert.Equal(["mass:/APPS/OPNPS2LD.ELF", "mc?:/APPS/OPNPS2LD.ELF", "mc?:/OPL/OPNPS2LD.ELF"], file.Entries[0].Paths);
        Assert.Null(file.Entries[0].Name);
        Assert.Empty(file.Entries[0].Args);

        // Only an entry's own E number orders its paths; a button with only empty lines starts nothing.
        var sorted = Read("LK_R1_E1 = mc?:/R1.ELF\nLK_AUTO_E3 = mc?:/C.ELF\nLK_AUTO_E1 = mc?:/A.ELF\nLK_SELECT_E1 =\nLK_UP_E2 = mc?:/UP.ELF\n");
        Assert.Equal(["AUTO", "R1", "UP"], Keys(sorted));
        Assert.Equal(["mc?:/A.ELF", "mc?:/C.ELF"], sorted.Entries[0].Paths);
    }

    [Fact]
    public void AddTakesAFreeButton()
    {
        var bytes = Fixture("PS2BBL.INI");
        var text = Encoding.Latin1.GetString(bytes);

        var added = Ps2bblFile.Parse(bytes).Add("L2", [BayPath]);

        Assert.Equal(text + "LK_L2_E1 = " + BayPath + "\n", Text(added));
        Assert.Equal(LauncherConfigs.AddBayEntry("ps2bbl", "hdd0:__sysconf/PS2BBL/CONFIG.INI", text, BayPath)!.Value.Text, Text(added));
        Assert.Equal([BayPath], added.Entries.Single(entry => entry.Key == "L2").Paths);
        Assert.Equal(
            "LK_L1_E1 = mc?:/1.ELF\nLK_L1_E2 = mc?:/2.ELF\nLK_L1_E3 = mc?:/3.ELF\n",
            Text(Read(string.Empty).Add("L1", ["mc?:/1.ELF", "mc?:/2.ELF", "mc?:/3.ELF"])));

        Assert.Throws<InvalidOperationException>(() => added.Add("L2", ["mc?:/OTHER.ELF"]));
        Assert.Throws<ArgumentException>(() => added.Add("l3", ["mc?:/OTHER.ELF"]));
        Assert.Throws<ArgumentException>(() => added.Add("L3", ["mc?:/1.ELF", "mc?:/2.ELF", "mc?:/3.ELF", "mc?:/4.ELF"]));
        Assert.Throws<ArgumentException>(() => added.Add("L3", ["mc?:/1.ELF\nLK_AUTO_E1 = x"]));

        // A button whose lines start nothing is free: they make way for the new entry, which goes where they were.
        var extended = Encoding.Latin1.GetString(SetupFixture("PS2BBL-extended.INI"));
        var l3 = Ps2bblFile.Parse(Latin1(extended)).Add("L3", ["mc?:/APPS/L3.ELF"]);
        Assert.Equal(
            extended.Replace("NAME_L3 =\nLK_L3_E1 =\nLK_L3_E2 =\nLK_L3_E3 =\n", "LK_L3_E1 = mc?:/APPS/L3.ELF\n", StringComparison.Ordinal),
            Text(l3));
    }

    [Fact]
    public void ChangeButtonMovesEveryLineOfTheEntry()
    {
        var text = Encoding.Latin1.GetString(Fixture("PS2BBL.INI"));

        var changed = Ps2bblFile.Parse(Latin1(text)).ChangeButton("R1", "L3");

        Assert.Equal(text.Replace("LK_R1_E", "LK_L3_E", StringComparison.Ordinal), Text(changed));
        Assert.Equal(["mc?:/BOOT/ULE.ELF", "mc?:/APPS/ULE.ELF", "mc?:/BOOT/BOOT.ELF"], changed.Entries.Single(entry => entry.Key == "L3").Paths);
        Assert.DoesNotContain(changed.Entries, entry => entry.Key == "R1");

        // With PS2BBL Extended, its NAME_ and ARG_ lines go along; the free button's empty lines make way.
        var extended = Encoding.Latin1.GetString(SetupFixture("PS2BBL-extended.INI"));
        var moved = Ps2bblFile.Parse(Latin1(extended)).ChangeButton("SELECT", "LEFT");
        Assert.Equal(
            extended
                .Replace("NAME_SELECT = DISC NO LOGO\nLK_SELECT_E1 = cdrom\nARG_SELECT_E1 = -nologo\n", "NAME_LEFT = DISC NO LOGO\nLK_LEFT_E1 = cdrom\nARG_LEFT_E1 = -nologo\n", StringComparison.Ordinal)
                .Replace("NAME_LEFT =\nLK_LEFT_E1 =\nLK_LEFT_E2 =\nLK_LEFT_E3 =\n", string.Empty, StringComparison.Ordinal),
            Text(moved));
        var left = moved.Entries.Single(entry => entry.Key == "LEFT");
        Assert.Equal(("DISC NO LOGO", "-nologo"), (left.Name, Assert.Single(left.Args)));

        // PS2BBL keeps the spaces at a value's end (get_CNF_string), so a moved line keeps them too.
        Assert.Equal("LK_L2_E1 = mc?:/R1.ELF \n", Text(Read("LK_R1_E1 = mc?:/R1.ELF \n").ChangeButton("R1", "L2")));

        var file = Ps2bblFile.Parse(Latin1(text));
        Assert.Throws<InvalidOperationException>(() => file.ChangeButton("R1", "AUTO"));
        Assert.Throws<InvalidOperationException>(() => file.ChangeButton("L2", "L3"));
    }

    [Fact]
    public void RemoveTakesEveryLineOfTheButton()
    {
        var text = Encoding.Latin1.GetString(Fixture("PS2BBL.INI"));
        var removed = Ps2bblFile.Parse(Latin1(text)).Remove("AUTO");
        Assert.Equal(text.Replace("LK_AUTO_E1 = mass:/APPS/OPNPS2LD.ELF\nLK_AUTO_E2 = mc?:/APPS/OPNPS2LD.ELF\nLK_AUTO_E3 = mc?:/OPL/OPNPS2LD.ELF\n", string.Empty, StringComparison.Ordinal), Text(removed));
        Assert.Equal("AUTO", removed.FreeKeys[0]);

        // Extended's NAME_ line goes too; its commented ARG_ lines are comments and stay.
        var extended = Encoding.Latin1.GetString(SetupFixture("PS2BBL-extended.INI"));
        var r1 = Text(Ps2bblFile.Parse(Latin1(extended)).Remove("R1"));
        Assert.Equal(Lines(extended).Where(line => !IsLineOf(line, "R1")), Lines(r1));
        Assert.Contains("# ARG_R1_E1 = -video=480p", Lines(r1));
        Assert.Throws<InvalidOperationException>(() => Ps2bblFile.Parse(Latin1(text)).Remove("L2"));
    }

    [Fact]
    public void OtherKeysStayByteForByte()
    {
        var extended = Encoding.Latin1.GetString(SetupFixture("PS2BBL-extended.INI"));
        var file = Ps2bblFile.Parse(Latin1(extended));

        var after = Text(file.Remove("R2").ChangeButton("UP", "L3").Add("LEFT", [BayPath]));

        var kept = Lines(extended).Where(line => !IsLineOf(line, "R2", "UP", "L3", "LEFT")).ToList();
        Assert.Equal(kept, Lines(after).Where(line => !IsLineOf(line, "R2", "UP", "L3", "LEFT")));
        Assert.Contains("LOAD_IRX_E5 =", kept);
        Assert.Contains("DISC_STOP = 1", kept);
        Assert.Contains("LOGO_DISPLAY = 3", kept);
        Assert.Contains("# Disc Hotkeys                   #", kept);
        Assert.Contains("NAME_START= DISC", kept);

        var plain = Encoding.Latin1.GetString(Fixture("UMCS-CONFIG.INI"));
        var umcs = Text(Ps2bblFile.Parse(Latin1(plain)).Remove("START"));
        Assert.Equal(Lines(plain).Where(line => !IsLineOf(line, "START")), Lines(umcs));
        Assert.StartsWith("# PlayStation2 Basic Bootloader config file\r\n# configurations:\r\nSKIP_PS2LOGO = 0\r\nEJECT_TRAY = 1\r\n", umcs, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("lk_auto_e1 = mc?:/A.ELF")]
    [InlineData("LK_Auto_E1 = mc?:/A.ELF")]
    [InlineData("lk_AUTO_E1 = mc?:/A.ELF")]
    [InlineData("name_AUTO = Menus")]
    [InlineData("LK_AUTO_E4 = mc?:/A.ELF")]
    [InlineData("LK_AUTO_E01 = mc?:/A.ELF")]
    [InlineData("LK_HOME_E1 = mc?:/A.ELF")]
    [InlineData("LK_R1_E1 = mc?:/TWICE.ELF")]
    [InlineData("SKIP PS2LOGO = 0")]
    [InlineData("SKIP_PS2LOGO 0")]
    public void AButtonKeyInAnotherSpellingOrE4IsNotStrict(string line)
    {
        var file = Read("SKIP_PS2LOGO = 0\nLK_R1_E1 = mc?:/BOOT/ULE.ELF\n" + line + "\n");

        Assert.False(file.Strict);
        Assert.Equal("R1", Assert.Single(file.Entries).Key);
        Assert.Throws<InvalidOperationException>(file.ToBytes);
        Assert.Throws<InvalidOperationException>(() => file.Add("L2", [BayPath]));
    }

    [Fact]
    public void ExtendedAllowsMoreEntries()
    {
        var text = new StringBuilder("NAME_AUTO = Menus\n");
        for (var entry = 1; entry <= 10; entry++)
        {
            text.Append("LK_AUTO_E").Append(entry).Append(" = mc?:/").Append(entry).Append(".ELF\n");
        }

        text.Append("ARG_AUTO_E2 = -b\nARG_AUTO_E1 = -a1\nARG_AUTO_E1 = -a2\n");

        var file = Read(text.ToString());

        Assert.True(file.Strict);
        Assert.True(file.Extended);
        var auto = Assert.Single(file.Entries);
        Assert.Equal(10, auto.Paths.Count);
        Assert.Equal("Menus", auto.Name);
        Assert.Equal(["-a1", "-a2", "-b"], auto.Args);
        Assert.False(Read(text + "LK_AUTO_E11 = mc?:/11.ELF\n").Strict);
        Assert.False(Read(text + "NAME_AUTO = Twice\n").Strict);
        Assert.True(Read(text.ToString()).ChangeButton("AUTO", "L2").Strict);

        // Without Extended's keys, E4 and up aren't PS2BBL's.
        Assert.False(Read(text.ToString().Replace("NAME_AUTO = Menus\n", string.Empty, StringComparison.Ordinal).Replace("ARG_", "# ARG_", StringComparison.Ordinal)).Strict);
        Assert.Throws<ArgumentException>(() => Read("NAME_R1 = R1\nLK_R1_E1 = mc?:/R1.ELF\n").Add("L2", [.. Enumerable.Range(1, 11).Select(entry => "mc?:/" + entry + ".ELF")]));
    }

    [Fact]
    public void AnExtendedFileStaysExtendedAfterAnEdit()
    {
        // Removing its only NAME_ line doesn't change the PS2's PS2BBL: AUTO's E4 and E5 are still PS2BBL Extended's.
        var autoLines = string.Concat(Enumerable.Range(1, 5).Select(entry => "LK_AUTO_E" + entry + " = mc?:/" + entry + ".ELF\n"));
        var file = Read("NAME_R1 = R1\nLK_R1_E1 = mc?:/R1.ELF\n" + autoLines);
        Assert.True(file.Strict);
        Assert.True(file.Extended);

        var removed = file.Remove("R1");

        Assert.True(removed.Strict);
        Assert.True(removed.Extended);
        Assert.Equal(autoLines, Text(removed));
        Assert.Equal(5, Assert.Single(removed.Entries).Paths.Count);
        Assert.True(file.ChangeButton("R1", "L2").Remove("L2").Add("L1", [BayPath]).Strict);
    }

    [Fact]
    public void FreeKeysStartWithL2AndWithAutoWhenItIsFree()
    {
        var file = Ps2bblFile.Parse(Fixture("PS2BBL.INI"));

        Assert.Equal(["L2", "R2", "L1", "L3", "R3", "UP", "LEFT", "RIGHT", "CIRCLE"], file.FreeKeys);
        Assert.Equal(["AUTO", "L2", "R2", "L1", "L3", "R3", "SELECT", "START", "R1", "UP", "DOWN", "LEFT", "RIGHT", "TRIANGLE", "CIRCLE", "CROSS", "SQUARE"], Read(string.Empty).FreeKeys);
        Assert.Equal("L1", Read("LK_L2_E1 = mc?:/A.ELF\nLK_R2_E1 = mc?:/B.ELF\nLK_AUTO_E1 = mc?:/C.ELF\n").FreeKeys[0]);
    }

    [Theory]
    [InlineData("AUTO", "No button")]
    [InlineData("SELECT", "Select")]
    [InlineData("START", "Start")]
    [InlineData("L2", "L2")]
    [InlineData("R3", "R3")]
    [InlineData("UP", "Up")]
    [InlineData("RIGHT", "Right")]
    [InlineData("TRIANGLE", "Triangle")]
    [InlineData("SQUARE", "Square")]
    public void ButtonsHaveThePs2sNames(string key, string name)
    {
        Assert.Equal(name, Ps2bblFile.ButtonName(key));
    }

    [Fact]
    public void WithPathsChangesOneButtonsLines()
    {
        const string Before = "# start\r\nLK_R1_E2=2\r\nLK_AUTO_E1 = A\r\nLK_R1_E1 =1\r\nLOAD_IRX_E1 = 1\r\n";
        var file = Read(Before);

        Assert.Same(file, file.WithPaths("R1", ["1", "2"]));
        Assert.Equal("# start\r\nLK_R1_E2=1\r\nLK_AUTO_E1 = A\r\nLK_R1_E1 =2\r\nLOAD_IRX_E1 = 1\r\n", Text(file.WithPaths("R1", ["2", "1"])));
        Assert.Equal("# start\r\nLK_R1_E2=2\r\nLK_AUTO_E1 = A\r\nLK_R1_E1 =1\r\nLK_R1_E3=3\r\nLOAD_IRX_E1 = 1\r\n", Text(file.WithPaths("R1", ["1", "2", "3"])));
        Assert.Throws<ArgumentException>(() => file.WithPaths("R1", ["1", "2", "3", "4"]));
        Assert.Throws<InvalidOperationException>(() => file.WithPaths("L1", ["1"]));
    }

    [Fact]
    public void WithoutPathsMovesAButtonsOthersUp()
    {
        var file = Read("LK_R1_E1 = 1\nLK_R1_E2=2\nLK_R1_E3 = 3\nLK_L1_E1 = 1\n");

        Assert.Equal("LK_R1_E1 = 2\nLK_R1_E2=3\nLK_L1_E1 = 1\n", Text(file.WithoutPaths("R1", ["1"])));
        Assert.Equal("LK_R1_E1 = 1\nLK_R1_E2=3\nLK_L1_E1 = 1\n", Text(file.WithoutPaths("R1", ["2"])));
        Assert.Equal("LK_R1_E1 = 1\nLK_R1_E2=2\nLK_L1_E1 = 1\n", Text(file.WithoutPaths("R1", ["3"])));
        Assert.True(file.WithoutPaths("R1", ["1"]).Strict);
        Assert.Same(file, file.WithoutPaths("R1", ["4"]));
        Assert.Throws<InvalidOperationException>(() => file.WithoutPaths("L1", ["1"]));
    }

    [Fact]
    public void AnEntrysArgumentsStayWithIt()
    {
        const string Before = "LK_R1_E1 = 1\nARG_R1_E1 = -a\nLK_R1_E2 = 2\nARG_R1_E2 = -b\nLK_R1_E3 = 3\nARG_R1_E3 = -c\n";
        var file = Read(Before);

        Assert.Equal(Before.Replace("= 2", "= 4", StringComparison.Ordinal), Text(file.WithPaths("R1", ["1", "4", "3"])));
        Assert.Throws<InvalidOperationException>(() => file.WithPaths("R1", ["2", "1", "3"]));
        Assert.Throws<InvalidOperationException>(() => file.WithPaths("R1", ["1", "2", "3", "4"]));
        Assert.Throws<InvalidOperationException>(() => file.WithPaths("R1", ["1", "2"]));

        var without = file.WithoutPaths("R1", ["1"]);
        Assert.Equal("LK_R1_E2 = 2\nARG_R1_E2 = -b\nLK_R1_E3 = 3\nARG_R1_E3 = -c\n", Text(without));
        Assert.Equal(["2", "3"], without.Entries[0].Paths);
        Assert.Equal(["-b", "-c"], without.Entries[0].Args);
    }
}
