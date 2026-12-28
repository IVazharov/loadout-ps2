using System.Text;
using Loadout.Bay;
using Loadout.Cards;

namespace Loadout.Files;

public sealed class FileNamesTests
{
    private static readonly HashSet<string> None = [];
    private static readonly Place Disk = new(PlaceKind.Partition, "+OPL");
    private static readonly Place Card = Place.Card(0);

    private static string Fit(string name) => FileNames.Fit(name, Place.Stick, false, None);

    private static HashSet<string> Names(params string[] names) => new(names);

    // A name's bytes as PATH_BROWSE gives them, one character each.
    private static string Bytes(string name) => Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(name));

    [Theory]
    [InlineData("BOOT.ELF", "BOOT.ELF")]
    [InlineData("A b_c.-+().x", "A b_c.-+().x")]
    [InlineData(" led.txt", " led.txt")]
    [InlineData("PS2BBL[05-10-2023]", "PS2BBL(05-10-2023)")]
    [InlineData("{a}", "(a)")]
    [InlineData("Pok\u00E9mon.bin", "Pokemon.bin")]
    [InlineData("Poke\u0301mon.bin", "Pokemon.bin")]
    [InlineData("\u1EBF\u00C5\u00F1", "eAn")]
    [InlineData("Stra\u00DFe", "Stra_e")]
    [InlineData("R&D, 100%.txt", "R_D_ 100_.txt")]
    [InlineData("\u304C.iso", "_.iso")]
    [InlineData("\u304B\u3099.iso", "_.iso")]
    [InlineData("\uD55C.iso", "_.iso")]
    [InlineData("\u65E5\u672C.iso", "__.iso")]
    [InlineData("a\uD83D\uDE00b", "a_b")]
    [InlineData("a\uD83D\uDC4D\uD83C\uDFFDb", "a_b")]
    [InlineData("a\uD83D\uDC68\u200D\uD83D\uDC69\u200D\uD83D\uDC67b", "a_b")]
    [InlineData("a\u2764\uFE0Fb", "a_b")]
    [InlineData("\u0301a", "_a")]
    [InlineData("a\tb", "a_b")]
    [InlineData("name.", "name")]
    [InlineData("name. . ", "name")]
    [InlineData("a.txt ", "a.txt")]
    [InlineData("...", "_")]
    [InlineData("", "_")]
    public void ANameIsMadeOneThePs2Takes(string name, string fitted) => Assert.Equal(fitted, Fit(name));

    [Fact]
    public void HalfOfALetterWindowsKeepsInANameIsOneUnderscore()
    {
        Assert.Equal("a_b", Fit("a" + (char)0xD83D + "b"));
        Assert.Equal("a_", Fit("a" + (char)0xDE00));
    }

    [Theory]
    [InlineData(false, false, 59)]
    [InlineData(false, true, 64)]
    [InlineData(true, false, 26)]
    [InlineData(true, true, 31)]
    public void ALongNameIsShortenedToWhatThePlaceTakes(bool card, bool folder, int most)
    {
        foreach (var place in card ? new[] { Card, Place.Card(1) } : [Place.Stick, Disk])
        {
            Assert.Equal(most, FileNames.MaxLength(place, folder));
            var whole = new string('a', most);
            Assert.Equal(whole, FileNames.Fit(whole, place, folder, None));
            Assert.Equal(whole, FileNames.Fit(whole + "b", place, folder, None));

            // A file keeps its extension; a folder has none.
            var odd = new string('a', most) + ".elf";
            Assert.Equal(folder ? whole : new string('a', most - 4) + ".elf", FileNames.Fit(odd, place, folder, None));
        }
    }

    [Fact]
    public void AShortenedNameKeepsAStemAndEndsInNoDotOrSpace()
    {
        // 60 bytes to 59, before the extension.
        Assert.Equal(new string('a', 55) + ".bin", Fit(new string('a', 56) + ".bin"));
        Assert.Equal(new string('a', 53) + ".bin", Fit(new string('a', 53) + "  bbbbbbb.bin"));
        Assert.Equal(new string('a', 63), FileNames.Fit(new string('a', 63) + ". bbbbbbbb", Disk, true, None));

        // What follows the last dot is no extension when it is most of the name, nor in a name that only begins with a dot.
        Assert.Equal("a." + new string('b', 57), Fit("a." + new string('b', 70)));
        Assert.Equal("." + new string('b', 58), Fit("." + new string('b', 70)));
        Assert.Equal("_", FileNames.Fit(new string('.', 70) + "a", Disk, true, None));

        // The longest one kept is 29 characters with its dot, of 59; one more, and it is cut as the rest. On a card 13 of 26.
        var (longest, longer) = ("." + new string('b', 28), "." + new string('b', 29));
        Assert.Equal(new string('a', 30) + longest, Fit(new string('a', 40) + longest));
        Assert.Equal(new string('a', 40) + longer[..19], Fit(new string('a', 40) + longer));
        Assert.Equal(new string('a', 13) + longest[..13], FileNames.Fit(new string('a', 20) + longest[..13], Card, false, None));
        Assert.Equal(new string('a', 20) + longest[..6], FileNames.Fit(new string('a', 20) + longest[..14], Card, false, None));
    }

    [Fact]
    public void ATakenNameGetsANumberBeforeItsExtensionWithinTheLimit()
    {
        Assert.Equal("a(b) (2).elf", FileNames.Fit("a[b].elf", Disk, false, Names("a(b).elf")));
        Assert.Equal("a(b) (3).elf", FileNames.Fit("a[b].elf", Disk, false, Names("a(b).elf", "a(b) (2).elf")));
        Assert.Equal("v1.2 (2)", FileNames.Fit("v1.2", Disk, true, Names("v1.2")));
        Assert.Equal(".ini (2)", FileNames.Fit(".ini", Disk, false, Names(".ini")));

        var most = new string('a', 22) + ".elf";
        var second = FileNames.Fit(most, Card, false, Names(most));
        Assert.Equal(new string('a', 18) + " (2).elf", second);
        var ten = Names(most);
        for (var n = 2; n < 10; n++)
        {
            ten.Add(new string('a', 18) + " (" + n + ").elf");
        }

        Assert.Equal(new string('a', 17) + " (10).elf", FileNames.Fit(most, Card, false, ten));
        Assert.Equal(new string('a', 27) + " (2)", FileNames.Fit(new string('a', 31), Card, true, Names(new string('a', 31))));
    }

    [Fact]
    public void NamesMeetAsThePlaceTakesThem()
    {
        // A name Loadout makes meets one in any case on the disk too, though they would be two files there; a card's don't.
        Assert.Equal("boot (2).elf", FileNames.Fit("boot.elf", Disk, false, Names("BOOT.ELF")));
        Assert.Equal("boot (2).elf", FileNames.Fit("boot.elf", Place.Stick, false, Names("BOOT.ELF")));
        Assert.Equal("boot.elf", FileNames.Fit("boot.elf", Card, false, Names("BOOT.ELF")));

        // The stick's drops the dots and spaces a name ends in; a card keeps them.
        Assert.Equal("save (2)", FileNames.Fit("save", Place.Stick, true, Names("SAVE. ")));
        Assert.Equal("SAVE", FileNames.Fit("SAVE", Card, true, Names("SAVE.")));

        // A set that compares as the place does, and one that doesn't, answer the same.
        var own = new HashSet<string>(["BOOT.ELF"], FileNames.Comparer(Disk));
        Assert.Equal("boot (2).elf", FileNames.Fit("boot.elf", Disk, false, own));
        var anyCase = new HashSet<string>(["BOOT.ELF"], StringComparer.OrdinalIgnoreCase);
        Assert.Equal("boot.elf", FileNames.Fit("boot.elf", Card, false, anyCase));
    }

    [Fact]
    public void TheComparerTakesTwoSpellingsForOneNameWhereThePlaceDoes()
    {
        bool Same(Place place, string a, string b)
        {
            var comparer = FileNames.Comparer(place);
            Assert.True(!comparer.Equals(a, b) || comparer.GetHashCode(a) == comparer.GetHashCode(b));
            return comparer.Equals(a, b);
        }

        Assert.True(Same(Place.Stick, Bytes("POK\u00C9MON"), Bytes("pok\u00E9mon")));
        Assert.True(Same(Place.Stick, Bytes("\u0395\u03BB"), Bytes("\u03B5\u039B")));
        Assert.True(Same(Place.Stick, "a. .", "A"));
        Assert.False(Same(Place.Stick, "a.b", "ab"));
        Assert.True(Same(Disk, "a", "A"));
        Assert.False(Same(Disk, "a.", "a"));

        // Two bytes that only as Latin-1 are one letter in two cases.
        Assert.False(Same(Disk, "\u00E3", "\u00C3"));
        Assert.False(Same(Card, "a", "A"));
        Assert.True(Same(Card, "a", "a"));
    }

    [Fact]
    public void TwoNamesAreOneFileOnlyWhereThePlacesDriverSaysSo()
    {
        Assert.Equal((false, true, true, true), (Place.Stick.TellsCase, Disk.TellsCase, Card.TellsCase, Place.Card(1).TellsCase));
        Assert.True(FileNames.Same(Place.Stick).Equals("boot.elf", "BOOT.ELF"));
        Assert.False(FileNames.Same(Disk).Equals("boot.elf", "BOOT.ELF"));
        Assert.False(FileNames.Same(Card).Equals("boot.elf", "BOOT.ELF"));
        Assert.True(FileNames.Same(Disk).Equals("boot.elf", "boot.elf"));
    }

    [Fact]
    public void EveryNameLoadoutMakesIsOneThePs2Takes()
    {
        var random = new Random(9);
        string[] pieces =
        [
            ".", " ", ".elf", " (2)", "[", "]", "{", "&", "%", "/", "\\", ":", "*", "\0", "\n", "\u00E9", "e\u0301", "\u0301", "\u00DF", "\u0130", "\u0131",
            "\u03B1\u0301", "\u0416", "\u65E5", "\uD55C", "\uD83D\uDE00", "\u200D", "\uFE0F", "\u202E", "\uFF21", "\u212A", "\uFFFF", ((char)0xD800).ToString(), ((char)0xDFFF).ToString(),
        ];
        Place[] places = [Place.Stick, Disk, Card, Place.Card(1)];
        var taken = places.SelectMany(place => new[] { new HashSet<string>(FileNames.Comparer(place)), new HashSet<string>(FileNames.Comparer(place)) }).ToArray();
        for (var i = 0; i < 10_000; i++)
        {
            var text = new StringBuilder();
            for (var length = random.Next(1, i % 3 == 0 ? 6 : 90); length > 0; length--)
            {
                text.Append(random.Next(2) == 0 ? ((char)random.Next(' ', 127)).ToString()
                    : random.Next(4) == 0 ? ((char)random.Next(1, 0x10000)).ToString() : pieces[random.Next(pieces.Length)]);
            }

            var name = text.ToString();
            for (var p = 0; p < places.Length; p++)
            {
                foreach (var folder in new[] { false, true })
                {
                    var (place, names) = (places[p], taken[(p * 2) + (folder ? 1 : 0)]);
                    var fitted = FileNames.Fit(name, place, folder, names);
                    Assert.True(BayWire.IsPathName(fitted), fitted);
                    Assert.True(fitted.Length <= FileNames.MaxLength(place, folder), fitted);
                    Assert.True(BayWire.IsPath(place.PathOf(fitted)), fitted);
                    Assert.True(place.Slot is null || CardRules.CardCanName(fitted), fitted);
                    Assert.True(names.Add(fitted), fitted);
                    Assert.Null(FileNames.IsNew(fitted, place, folder));
                    Assert.Equal(fitted, FileNames.Fit(fitted, place, folder, None));
                }
            }
        }
    }

    [Theory]
    [InlineData("BOOT.ELF", "BOOT.ELF")]
    [InlineData("AUX", "_AUX")]
    [InlineData("aux", "_aux")]
    [InlineData("con.txt", "_con.txt")]
    [InlineData("com1.a.b", "_com1.a.b")]
    [InlineData("nul .txt", "_nul .txt")]
    [InlineData("CONIN$", "_CONIN$")]
    [InlineData("console", "console")]
    [InlineData("com10", "com10")]
    [InlineData("a:b", "a_b")]
    [InlineData("a\\b?*\"<>|\u0001", "a_b_______")]
    [InlineData("x.", "_x")]
    [InlineData("x. .", "_x")]
    [InlineData("x ", "_x")]
    [InlineData("aux.", "_aux")]
    [InlineData("a%b[c]", "a%b[c]")]
    [InlineData("caf\u00E9", "caf\u00E9")]
    public void APs2NameIsMadeOneWindowsKeeps(string name, string windows) => Assert.Equal(windows, FileNames.ForWindows(name, new HashSet<string>()));

    [Fact]
    public void AUtf8NameKeepsItsLettersOnWindows()
    {
        Assert.Equal("Pok\u00E9mon.bin", FileNames.ForWindows(Bytes("Pok\u00E9mon.bin"), new HashSet<string>()));
        Assert.Equal("\u65E5\u672C", FileNames.ForWindows(Bytes("\u65E5\u672C"), new HashSet<string>()));
    }

    [Fact]
    public void NoTwoNamesOfACopyMeetOnWindows()
    {
        var taken = new HashSet<string>();
        Assert.Equal("Save", FileNames.ForWindows("Save", taken));
        Assert.Equal("SAVE (2)", FileNames.ForWindows("SAVE", taken));
        Assert.Equal("save (3)", FileNames.ForWindows("save", taken));
        Assert.Equal("a_b.txt", FileNames.ForWindows("a:b.txt", taken));
        Assert.Equal("a_b (2).txt", FileNames.ForWindows("a?b.txt", taken));
        Assert.Equal("_x", FileNames.ForWindows("x.", taken));
        Assert.Equal("_x (2)", FileNames.ForWindows("x ", taken));
        Assert.Equal(["Save", "SAVE (2)", "save (3)", "a_b.txt", "a_b (2).txt", "_x", "_x (2)"], taken);
    }

    [Fact]
    public void ALongNameLeavesRoomForAnUnfinishedCopysEnding()
    {
        var taken = new HashSet<string>();
        Assert.Equal(new string('a', 239) + ".bin", FileNames.ForWindows(new string('a', 251) + ".bin", taken));
        Assert.Equal(new string('a', 235) + " (2).bin", FileNames.ForWindows(new string('a', 250) + ".bin", taken));
        var longest = FileNames.ForWindows(new string('a', 250), taken);
        Assert.Equal(new string('a', 243), longest);

        // Windows takes at most 255 characters, the ending this PC's unfinished copies have among them.
        Assert.Equal(255, (longest + BackupFiles.Partial).Length);
    }

    [Fact]
    public void AShortenedNameKeepsWholeLettersAndIsNoDevice()
    {
        // A letter of two UTF-16 units that the cut would halve goes whole; one that fits stays.
        var face = "\uD83D\uDE00";
        Assert.Equal(new string('a', 242), FileNames.ForWindows(Bytes(new string('a', 242) + face + "b"), new HashSet<string>()));
        Assert.Equal(new string('a', 241) + face, FileNames.ForWindows(Bytes(new string('a', 241) + face + "b"), new HashSet<string>()));

        // A name that is a device's only once it is cut.
        Assert.Equal("_con", FileNames.ForWindows("con" + new string(' ', 245) + "x", new HashSet<string>()));
        Assert.Equal("con x", FileNames.ForWindows("con x", new HashSet<string>()));
    }

    [Fact]
    public void ARandomPs2NameIsAlwaysOneWindowsKeeps()
    {
        var random = new Random(10);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string[] parts = ["aux", "con", ".", " ", "COM1", "\u00B9", "$", "x", "X"];
        for (var i = 0; i < 5000; i++)
        {
            var name = string.Concat(Enumerable.Range(0, random.Next(1, 9)).Select(_ =>
                random.Next(2) == 0 ? parts[random.Next(parts.Length)] : ((char)random.Next(1, 256)).ToString()));
            var windows = FileNames.ForWindows(name, taken);
            Assert.True(windows.Length is > 0 and <= 243);
            Assert.False(windows[^1] is '.' or ' ', windows);
            Assert.DoesNotContain(windows, c => c < ' ' || "\\/:*?\"<>|".Contains(c, StringComparison.Ordinal));
            Assert.False(BackupFiles.IsDeviceName(windows), windows);
        }

        Assert.Equal(5000, taken.Count);
    }

    [Fact]
    public void ATypedNameIsCheckedWithItsNote()
    {
        const string Characters = "Names on the PS2 take letters, digits, spaces and _ . - + ( ) only.";
        Assert.Null(FileNames.IsNew("wLE (2).ELF", Disk, false));
        Assert.Equal(string.Empty, FileNames.IsNew(string.Empty, Disk, false));
        Assert.Equal(Characters, FileNames.IsNew("a[b]", Disk, false));
        Assert.Equal(Characters, FileNames.IsNew("Pok\u00E9mon", Place.Stick, true));
        Assert.Equal("A name can't end with a dot or a space.", FileNames.IsNew("a.", Disk, false));
        Assert.Equal("A name can't end with a dot or a space.", FileNames.IsNew("a ", Card, true));
        Assert.Equal("A name can't end with a dot or a space.", FileNames.IsNew("..", Disk, true));

        Assert.Null(FileNames.IsNew(new string('a', 59), Disk, false));
        Assert.Equal("A file's name here has at most 59 characters.", FileNames.IsNew(new string('a', 60), Disk, false));
        Assert.Null(FileNames.IsNew(new string('a', 64), Disk, true));
        Assert.Equal("A folder's name here has at most 64 characters.", FileNames.IsNew(new string('a', 65), Place.Stick, true));
        Assert.Equal("A file's name here has at most 26 characters.", FileNames.IsNew(new string('a', 27), Card, false));
        Assert.Equal("A folder's name here has at most 31 characters.", FileNames.IsNew(new string('a', 32), Card, true));
    }
}
