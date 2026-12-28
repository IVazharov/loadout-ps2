using System.Text;

namespace Loadout.Apps;

public sealed class AppProgramsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("loadout-programs-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    // PS2BBL's PS2BBL.7z of 11 Feb 2026, as Loadout's own 7z reader lists it: a wrapper folder, one ELF and its
    // compressed twin per device folder, and files beside them.
    internal static byte[] Ps2bbl(string wrapper = "PS2BBL[11-02-2026]-[d2e81fa]", int seed = 0) => AppFixtures.Zip(
        (wrapper + "/LICENSE.TXT", Encoding.ASCII.GetBytes("GPL")),
        (wrapper + "/PS2/COMPRESSED_PS2BBL.ELF", AppFixtures.Elf(1011, seed + 1)),
        (wrapper + "/PS2/PS2BBL.ELF", AppFixtures.Elf(2191, seed + 2)),
        (wrapper + "/PS2BBL.icn", new byte[476]),
        (wrapper + "/PS2_HDD/COMPRESSED_PS2BBL.ELF", AppFixtures.Elf(1420, seed + 3)),
        (wrapper + "/PS2_HDD/PS2BBL.ELF", AppFixtures.Elf(3539, seed + 4)),
        (wrapper + "/PSX/PSXBBL.ELF", AppFixtures.Elf(2223, seed + 5)),
        (wrapper + "/README.md", Encoding.ASCII.GetBytes("# PS2BBL")),
        (wrapper + "/SYS-CONF/PS2BBL.INI", Encoding.ASCII.GetBytes("[x]")),
        (wrapper + "/icon.sys", new byte[964]));

    [Fact]
    public void ABareElfIsOneProgramWithNothingBesideIt()
    {
        var elf = AppFixtures.Elf(3000, 1);

        var program = Assert.Single(AppPrograms.In("BOOT.ELF", elf));

        Assert.Equal(("BOOT.ELF", string.Empty, "BOOT.ELF"), (program.Source, program.Path, program.Name));
        Assert.Same(elf, program.Elf);
        Assert.Empty(program.Files);
        Assert.Equal(3000, program.Bytes);
        Assert.Equal(AppFixtures.Sha256(elf), program.Sha256);
    }

    [Fact]
    public void AFileThatIsntAPs2ProgramHoldsNone()
    {
        Assert.Empty(AppPrograms.In("BOOT.ELF", new byte[3000]));
        Assert.Empty(AppPrograms.In("ENG.LNG", AppFixtures.Elf(3000, 1)));
    }

    [Fact]
    public void EachPs2ProgramInAnArchiveTakesTheFolderThatHoldsItAndNothingElse()
    {
        var programs = AppPrograms.In("PS2BBL.7z", Ps2bbl());

        // Every PS2 program, nearest the archive's top first.
        Assert.Equal(
            ["PS2BBL[11-02-2026]-[d2e81fa]/PS2/COMPRESSED_PS2BBL.ELF", "PS2BBL[11-02-2026]-[d2e81fa]/PS2/PS2BBL.ELF", "PS2BBL[11-02-2026]-[d2e81fa]/PS2_HDD/COMPRESSED_PS2BBL.ELF",
             "PS2BBL[11-02-2026]-[d2e81fa]/PS2_HDD/PS2BBL.ELF", "PS2BBL[11-02-2026]-[d2e81fa]/PSX/PSXBBL.ELF"],
            programs.Select(program => program.Path));
        var hdd = programs[3];
        Assert.Equal(("PS2BBL.7z", "PS2BBL.ELF"), (hdd.Source, hdd.Name));
        // Only the folder holding the program goes, with the program at its top: PS2_HDD's other ELF, nothing above.
        Assert.Equal(["COMPRESSED_PS2BBL.ELF"], hdd.Files.Select(file => file.RelativePath));
        Assert.Equal(1420, hdd.MoreBytes);
    }

    [Fact]
    public void AProgramAtAnArchivesTopTakesTheWholeArchiveWithItsFolders()
    {
        var zip = AppFixtures.Zip(
            ("nhddl.elf", AppFixtures.Elf(3000, 1)),
            ("examples/config.yaml", Encoding.ASCII.GetBytes("x: 1")),
            ("examples/deep/more.txt", Encoding.ASCII.GetBytes("y")),
            ("title.cfg", Encoding.ASCII.GetBytes("title=Theirs\nboot=nhddl.elf\n")),
            ("empty.txt", []));

        var program = Assert.Single(AppPrograms.In("nhddl-v1.2.2.zip", zip));

        // Loadout writes the folder's own title.cfg; an empty file has nothing to write.
        Assert.Equal(["examples/config.yaml", "examples/deep/more.txt"], program.Files.Select(file => file.RelativePath));
        Assert.Equal(2, program.MoreFiles);
        Assert.Equal(5, program.MoreBytes);
    }

    [Fact]
    public void AnArchiveWithNoPs2ProgramHoldsNone()
    {
        var zip = AppFixtures.Zip(("readme.txt", [1]), ("app/FAKE.ELF", new byte[400]));

        Assert.Empty(AppPrograms.In("app.zip", zip));
    }

    [Fact]
    public void AnArchiveThatCantBeOpenedSaysSo() =>
        Assert.Throws<AppArchiveException>(() => AppPrograms.In("app.zip", [1, 2, 3]));

    [Fact]
    public void AProgramFoundLooseAndInAnArchiveIsListedOnceWithTheFilesBesideIt()
    {
        var elf = AppFixtures.Elf(3000, 9);
        var loose = AppPrograms.In("OPNPS2LD.ELF", elf);
        var packed = AppPrograms.In("OPNPS2LD.7z", AppFixtures.Zip(("OPNPS2LD/OPNPS2LD.ELF", elf), ("OPNPS2LD/README", [1])));
        var alone = AppPrograms.In("OPNPS2LD-alone.zip", AppFixtures.Zip(("OPNPS2LD.ELF", elf)));

        var one = Assert.Single(AppPrograms.Distinct([.. loose, .. packed]));
        Assert.Equal("OPNPS2LD.7z", one.Source);
        // With nothing beside it in the archive, the loose one is the one listed.
        Assert.Equal("OPNPS2LD.ELF", Assert.Single(AppPrograms.Distinct([.. alone, .. loose])).Source);
    }

    [Fact]
    public void AFoldersProgramsAreFoundInItsFoldersTooEachWithEverythingInItsOwnFolder()
    {
        var folder = Path.Combine(_root, "SMS");
        Directory.CreateDirectory(Path.Combine(folder, "skins", "dark"));
        File.WriteAllBytes(Path.Combine(folder, "SMS.ELF"), AppFixtures.Elf(3000, 1));
        File.WriteAllBytes(Path.Combine(folder, "readme.txt"), [1, 2]);
        File.WriteAllBytes(Path.Combine(folder, "skins", "dark", "skin.bin"), new byte[10]);
        File.WriteAllBytes(Path.Combine(folder, "skins", "TOOL.ELF"), AppFixtures.Elf(2000, 2));

        var read = AppPrograms.ReadFolder(folder, room: 1 << 20);

        Assert.Equal(("SMS", 4, 5012L, false, 1L << 20), (read.Name, read.FileCount, read.Bytes, read.TooBig, read.Free));
        // As in an archive: nearest the top first, each with the folder that holds it and nothing above.
        Assert.Equal(["SMS.ELF", "skins/TOOL.ELF"], read.Programs.Select(program => program.Path));
        var program = read.Programs[0];
        Assert.Equal(("SMS", "SMS.ELF", "SMS.ELF"), (program.Source, program.Path, program.Name));
        Assert.Equal(["readme.txt", "skins/TOOL.ELF", "skins/dark/skin.bin"], program.Files.Select(file => file.RelativePath).Order(StringComparer.Ordinal));
        Assert.Equal(["dark/skin.bin"], read.Programs[1].Files.Select(file => file.RelativePath));
    }

    [Fact]
    public void AnArchiveUnpackedWithWindowsIsReadAsTheArchiveIs()
    {
        // PS2BBL.7z unpacked into a folder: its programs are in the device folders, none at the top.
        var folder = Path.Combine(_root, "PS2BBL");
        foreach (var (path, data) in new[]
        {
            ("PS2/PS2BBL.ELF", AppFixtures.Elf(2191, 2)),
            ("PS2/COMPRESSED_PS2BBL.ELF", AppFixtures.Elf(1011, 1)),
            ("PS2_HDD/PS2BBL.ELF", AppFixtures.Elf(3539, 4)),
            ("README.md", [1]),
        })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, path))!);
            File.WriteAllBytes(Path.Combine(folder, path), data);
        }

        var read = AppPrograms.ReadFolder(folder, room: 1 << 20);

        Assert.Equal(["PS2/COMPRESSED_PS2BBL.ELF", "PS2/PS2BBL.ELF", "PS2_HDD/PS2BBL.ELF"], read.Programs.Select(program => program.Path));
        Assert.Equal("PS2_HDD/PS2BBL.ELF", AddApp.InPickerOrder(read.Programs)[0].Path);
        // All from the one folder chosen: its name goes unsaid.
        Assert.Equal(
            ["PS2/COMPRESSED_PS2BBL.ELF", "PS2/PS2BBL.ELF", "PS2_HDD/PS2BBL.ELF"],
            AddApp.Options(read.Programs).Select(option => option[..option.IndexOf(" · ", StringComparison.Ordinal)]));
        Assert.DoesNotContain(AddApp.Options(read.Programs), option => option.Contains(", in ", StringComparison.Ordinal));
    }

    [Fact]
    public void AFoldersHiddenAndSystemFilesStayOnThePc()
    {
        var folder = Path.Combine(_root, "OSDMenu");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "OSDMENU.ELF"), AppFixtures.Elf(3000, 1));
        File.WriteAllBytes(Path.Combine(folder, "osdmenu.cnf"), [1]);
        foreach (var (name, attributes) in new[] { ("desktop.ini", FileAttributes.Hidden | FileAttributes.System), ("Thumbs.db", FileAttributes.Hidden), (".secret", FileAttributes.System) })
        {
            var path = Path.Combine(folder, name);
            File.WriteAllBytes(path, [1, 2, 3]);
            File.SetAttributes(path, attributes);
        }

        var read = AppPrograms.ReadFolder(folder, room: 1 << 20);

        Assert.Equal((2, 3001L), (read.FileCount, read.Bytes));
        Assert.Equal(["osdmenu.cnf"], Assert.Single(read.Programs).Files.Select(file => file.RelativePath));
    }

    [Fact]
    public void AFolderTooBigForAnAppIsntRead()
    {
        var folder = Path.Combine(_root, "Downloads");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "BOOT.ELF"), AppFixtures.Elf(3000, 1));
        File.WriteAllBytes(Path.Combine(folder, "movie.bin"), new byte[5000]);

        var read = AppPrograms.ReadFolder(folder, room: 6000);

        Assert.Equal((2, 8000L, true), (read.FileCount, read.Bytes, read.TooBig));
        Assert.Empty(read.Programs);
    }

    [Fact]
    public void AFolderWithNoPs2ProgramAnywhereHasNone()
    {
        var folder = Path.Combine(_root, "Empty");
        Directory.CreateDirectory(Path.Combine(folder, "sub"));
        File.WriteAllBytes(Path.Combine(folder, "sub", "FAKE.ELF"), new byte[3000]);
        File.WriteAllBytes(Path.Combine(folder, "readme.txt"), [1]);

        var read = AppPrograms.ReadFolder(folder, room: 1 << 20);

        Assert.False(read.TooBig);
        Assert.Empty(read.Programs);
    }

    [Fact]
    public void AReadmeOrOtherTextFileWhoseNameLoadoutBayCantWriteIsLeftOutAndTheOthersStay()
    {
        var zip = AppFixtures.Zip(
            ("app/APP.ELF", AppFixtures.Elf(900, 1)),
            ("app/Read me!.txt", [1]),
            ("app/docs [pt]/LEIA-ME.TXT", [1]),
            ("app/Guide (é).PDF", [1]),
            ("app/manual.html", [1]),
            ("app/a-name-that-is-longer-than-fifty-nine-characters-for-sure.md", [1]),
            ("app/Read me!.htm", [1]),
            ("app/data [1].bin", [1]));

        var program = AppPrograms.In("app.zip", zip).Single();

        // A readme the PS2 never needs stays out, and is said; a file the program may need still stops the add.
        Assert.Equal(
            ["Guide (é).PDF", "Read me!.htm", "Read me!.txt", "a-name-that-is-longer-than-fifty-nine-characters-for-sure.md", "docs [pt]/LEIA-ME.TXT"],
            program.LeftOut.Order(StringComparer.Ordinal));
        Assert.Equal(["data [1].bin", "manual.html"], program.Files.Select(file => file.RelativePath).Order(StringComparer.Ordinal));
        Assert.Equal("data [1].bin", AppPrograms.Unwritable(program, AppInstaller.DefaultElfName));

        // A folder the same.
        var folder = Path.Combine(_root, "Tools");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "TOOLS.ELF"), AppFixtures.Elf(900, 2));
        File.WriteAllBytes(Path.Combine(folder, "Read me!.txt"), [1]);
        File.WriteAllBytes(Path.Combine(folder, "tools.cfg"), [1]);
        var read = AppPrograms.ReadFolder(folder, room: 1 << 20).Programs.Single();
        Assert.Equal(["Read me!.txt"], read.LeftOut);
        Assert.Equal(["tools.cfg"], read.Files.Select(file => file.RelativePath));
        Assert.Null(AppPrograms.Unwritable(read, AppInstaller.DefaultElfName));
    }

    [Theory]
    [InlineData("BOOT.ELF", "data/skin.bin", null)]
    [InlineData("BOOT.ELF", "data/skin[1].bin", "data/skin[1].bin")]
    [InlineData("BOOT.ELF", "Ünïcode/x.bin", "Ünïcode/x.bin")]
    [InlineData("my app!.elf", "data/x.bin", "my app!.elf")]
    [InlineData("BOOT.ELF", "data/a-name-that-is-longer-than-fifty-nine-characters-for-sure.bin", "data/a-name-that-is-longer-than-fifty-nine-characters-for-sure.bin")]
    public void ANameLoadoutBayCantWriteIsFoundBeforeAnythingIsSent(string program, string file, string? unwritable)
    {
        var app = new AppProgram("x.zip", program, AppFixtures.Elf(100, 1), [(file, new byte[] { 1 })]);

        Assert.Equal(unwritable, AppPrograms.Unwritable(app));
    }
}
