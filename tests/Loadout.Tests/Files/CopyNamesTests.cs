using System.Diagnostics;
using System.Text;

namespace Loadout.Files;

/// <summary>The names of a copy to the PS2: what replaces a file there, and what never does.</summary>
public sealed class CopyNamesTests
{
    private static readonly Place Disk = new(PlaceKind.Partition, "+OPL");
    private static readonly Place Card = Place.Card(0);

    private static string[] For(Place place, string[] onPs2, params string[] pcNames)
    {
        var names = new CopyNames(place, onPs2);
        return [.. pcNames.Select(name => names.For(name, false))];
    }

    [Fact]
    public void ANameThatStaysReplacesAndANameThatChangesNeverDoes()
    {
        string[] onPs2 = ["BOOT.ELF", "a(1).txt"];
        Assert.Equal(["BOOT.ELF"], For(Disk, onPs2, "BOOT.ELF"));
        Assert.Equal(["a(1) (2).txt"], For(Disk, onPs2, "a[1].txt"));
        Assert.Equal(["a(1).txt"], For(Disk, [], "a[1].txt"));
        Assert.Equal(["A(1) (2).txt"], For(Disk, onPs2, "A[1].txt"));

        // Two of one copy never get one name, and the number then taken is none of the PS2's either.
        Assert.Equal(["BOOT.ELF", "BOOT (2).ELF"], For(Disk, onPs2, "BOOT.ELF", "BOOT.ELF"));
        Assert.Equal(["BOOT.ELF", "boot (3).elf"], For(Disk, ["BOOT.ELF", "BOOT (2).ELF"], "BOOT.ELF", "boot.elf"));
        Assert.Equal(["a(1).txt", "a(1) (2).txt"], For(Disk, [], "a(1).txt", "a{1}.txt"));
        Assert.Equal(["a(1).txt", "a(1) (2).txt", "a(1) (3).txt"], For(Disk, [], "a[1].txt", "a(1).txt", "a{1}.txt"));
    }

    // The hard disk keeps boot.elf and BOOT.ELF as two files, so a copy of the first beside the second would replace nothing.
    [Fact]
    public void ANameInAnotherCaseIsTheFileThePs2Has()
    {
        Assert.Equal(["BOOT.ELF"], For(Disk, ["BOOT.ELF"], "boot.elf"));
        Assert.Equal(["BOOT.ELF"], For(Place.Stick, ["BOOT.ELF"], "boot.elf"));

        // A card's own rule: another name, another file.
        Assert.Equal(["boot.elf"], For(Card, ["BOOT.ELF"], "boot.elf"));

        // Both are there: the one of exactly that name, whichever comes first, else the first.
        foreach (var onPs2 in new[] { new[] { "Save", "SAVE" }, ["SAVE", "Save"] })
        {
            Assert.Equal(["SAVE"], For(Disk, onPs2, "SAVE"));
            Assert.Equal(["Save"], For(Disk, onPs2, "Save"));
            Assert.Equal([onPs2[0]], For(Disk, onPs2, "save"));
        }
    }

    // An old long s is an s in capitals, so the comparer takes the two for one; Loadout Bay makes no such name.
    [Fact]
    public void ANameLoadoutBayCantMakeIsNeverAnswered()
    {
        var odd = Encoding.Latin1.GetString(Encoding.UTF8.GetBytes("\u017F.txt"));
        Assert.Equal(["s.txt"], For(Place.Stick, [odd], "s.txt"));
    }

    [Fact]
    public void AFolderIsNumberedAtItsEnd()
    {
        var names = new CopyNames(Disk, ["v1.2"]);
        Assert.Equal("v1.2", names.For("v1.2", true));
        Assert.Equal("v1.2 (2)", names.For("v1.2", true));
        Assert.Equal("v1(0).2", names.For("v1[0].2", true));
        Assert.Equal("v1(0).2 (2)", names.For("v1{0}.2", true));
        Assert.Equal(new string('a', 60) + " (2)", new CopyNames(Disk, [new string('a', 64)]).For(new string('a', 70), true));
    }

    [Fact]
    public void ThousandsOfNamesThatBecomeOneAreNumberedAtOnce()
    {
        var watch = Stopwatch.StartNew();
        var names = new CopyNames(Place.Stick, ["__.bin", "__ (7).bin"]);
        var made = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < 10_000; i++)
        {
            Assert.True(made.Add(names.For((char)(0x4E00 + (i / 100)) + ((char)(0x4E00 + (i % 100))).ToString() + ".bin", false)));
        }

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), watch.Elapsed.ToString());
        Assert.Contains("__ (2).bin", made);
        Assert.Contains("__ (10002).bin", made);
        Assert.DoesNotContain("__.bin", made);
        Assert.DoesNotContain("__ (7).bin", made);

        // Long names that are cut to one, too.
        var cut = new CopyNames(Card, []);
        Assert.Equal(new string('a', 22) + ".bin", cut.For(new string('a', 30) + ".bin", false));
        Assert.Equal(new string('a', 18) + " (2).bin", cut.For(new string('a', 31) + ".bin", false));
        Assert.Equal(new string('a', 18) + " (3).bin", cut.For(new string('a', 32) + ".bin", false));
    }
}
