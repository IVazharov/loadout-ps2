using System.Text;
using Loadout.Core;
using Loadout.Library;

namespace Loadout.Drives;

public sealed class DriveGameChangesTests : IDisposable
{
    private static readonly DiscId Bionicle = Id("SLUS-20818");
    private static readonly DiscId Bully = Id("SLUS-21269");
    private static readonly DateTimeOffset Now = new(2026, 11, 22, 20, 0, 0, TimeSpan.Zero);

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-drive-changes-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void RemovingAGameDeletesItsFileArtworkAndSettingsButKeepsItsCard()
    {
        var game = Iso("DVD", "SLUS_208.18.Bionicle.iso", Bionicle);
        Write(@"ART\SLUS_208.18_COV.png", 1);
        Write(@"ART\SLUS_208.18_ICO.png", 1);
        Write(@"ART\SLES_502.19_COV.png", 1);
        Write(@"CFG\SLUS_208.18.cfg", 1);
        Write(@"CFG\SLUS_208.18.cfg.part", 1);
        Write(@"nhddl\SLUS_208.18.Bionicle.yaml", 1);
        Write(@"VMC\SLUS_208.18_0.bin", 1);

        var plan = DriveGameChanges.PlanRemove(_root, [game], [game]);
        var result = DriveGameChanges.Remove(_root, plan);

        Assert.Equal([game], result.Removed);
        Assert.Empty(result.Problems);
        Assert.Equal(6, result.FilesDeleted);
        Assert.Equal(game.Bytes, result.BytesFreed);
        Assert.False(File.Exists(Path.Combine(_root, "DVD", "SLUS_208.18.Bionicle.iso")));
        Assert.False(File.Exists(Path.Combine(_root, "ART", "SLUS_208.18_COV.png")));
        Assert.False(File.Exists(Path.Combine(_root, "CFG", "SLUS_208.18.cfg")));

        // What a write cut short left: the game put there again would take it for its settings.
        Assert.False(File.Exists(Path.Combine(_root, "CFG", "SLUS_208.18.cfg.part")));
        Assert.False(File.Exists(Path.Combine(_root, "nhddl", "SLUS_208.18.Bionicle.yaml")));
        Assert.True(File.Exists(Path.Combine(_root, "VMC", "SLUS_208.18_0.bin")));
        Assert.True(File.Exists(Path.Combine(_root, "ART", "SLES_502.19_COV.png")));
    }

    [Fact]
    public void ArtworkAndSettingsStayWhileAnotherCopyOfTheDiscStays()
    {
        var opl = Iso("DVD", "SLUS_208.18.Bionicle.iso", Bionicle);
        var plain = Iso("DVD", "Bionicle (USA).iso", Bionicle);
        Write(@"ART\SLUS_208.18_COV.png", 1);
        Write(@"CFG\SLUS_208.18.cfg", 1);

        var plan = Assert.Single(DriveGameChanges.PlanRemove(_root, [plain], [opl, plain]));

        Assert.Equal([Path.Combine("DVD", "Bionicle (USA).iso")], plan.GameFiles);
        Assert.Empty(plan.Extras);
    }

    [Fact]
    public void ASplitGameLeavesUlCfgBeforeItsPartsGo()
    {
        var bully = Split("Bully", Bully, parts: 2);
        var bionicle = Split("Bionicle", Bionicle, parts: 1);

        var result = DriveGameChanges.Remove(_root, DriveGameChanges.PlanRemove(_root, [bully], [bully, bionicle]));

        Assert.Equal([bully], result.Removed);
        Assert.False(File.Exists(Path.Combine(_root, UsbExtreme.PartFile("Bully", Bully, 0))));
        Assert.False(File.Exists(Path.Combine(_root, UsbExtreme.PartFile("Bully", Bully, 1))));
        Assert.True(File.Exists(Path.Combine(_root, UsbExtreme.PartFile("Bionicle", Bionicle, 0))));
        var listed = UsbExtreme.Read(File.ReadAllBytes(Path.Combine(_root, UsbExtreme.ListName)));
        Assert.Equal("Bionicle", Assert.Single(listed).Name);

        DriveGameChanges.Remove(_root, DriveGameChanges.PlanRemove(_root, [bionicle], [bionicle]));
        Assert.False(File.Exists(Path.Combine(_root, UsbExtreme.ListName)));
    }

    [Fact]
    public void AnOplNamedGameIsRetitledInOplsFormWithItsNhddlSettings()
    {
        var game = Iso("DVD", "SLUS_208.18.Bionicle.iso", Bionicle);
        Write(@"nhddl\SLUS_208.18.Bionicle.yaml", 1);

        var result = DriveGameChanges.Retitle(_root, game, "Bionicle: Heroes?");

        Assert.Empty(result.Problems);
        Assert.Equal(Path.Combine("DVD", "SLUS_208.18.Bionicle Heroes.iso"), Assert.Single(result.Done).To);
        Assert.True(File.Exists(Path.Combine(_root, "DVD", "SLUS_208.18.Bionicle Heroes.iso")));
        Assert.True(File.Exists(Path.Combine(_root, "nhddl", "SLUS_208.18.Bionicle Heroes.yaml")));
    }

    [Fact]
    public void APlainNamedGameKeepsAPlainName()
    {
        var game = Iso("CD", "NBA Street (Europe) (En,Fr).iso", Id("SLES-50219"));

        var result = DriveGameChanges.Retitle(_root, game, "NBA Street");

        Assert.Equal(Path.Combine("CD", "NBA Street.iso"), Assert.Single(result.Done).To);
    }

    [Fact]
    public void ATitleAnotherFileHasIsRefusedAndNothingChanges()
    {
        var game = Iso("DVD", "SLUS_208.18.Bionicle.iso", Bionicle);
        Iso("DVD", "SLUS_208.18.Other.iso", Bionicle);

        var result = DriveGameChanges.Retitle(_root, game, "Other");

        Assert.Empty(result.Done);
        Assert.Contains("is already on the drive", Assert.Single(result.Problems), StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(_root, "DVD", "SLUS_208.18.Bionicle.iso")));
    }

    [Fact]
    public void ASplitGameIsRetitledInUlCfgAndItsPartsTakeTheNewChecksum()
    {
        var bully = Split("Bully", Bully, parts: 2);
        var before = File.ReadAllBytes(Path.Combine(_root, UsbExtreme.ListName));

        var result = DriveGameChanges.Retitle(_root, bully, "Bully – Scholarship Edition, the long title");

        Assert.Empty(result.Problems);
        var name = UsbExtreme.Name("Bully – Scholarship Edition, the long title");
        Assert.Equal(32, name.Length);
        Assert.True(File.Exists(Path.Combine(_root, UsbExtreme.PartFile(name, Bully, 0))));
        Assert.True(File.Exists(Path.Combine(_root, UsbExtreme.PartFile(name, Bully, 1))));
        Assert.False(File.Exists(Path.Combine(_root, UsbExtreme.PartFile("Bully", Bully, 0))));
        var after = File.ReadAllBytes(Path.Combine(_root, UsbExtreme.ListName));
        Assert.Equal(name, Assert.Single(UsbExtreme.Read(after)).Name);
        Assert.Equal(before.AsSpan(32).ToArray(), after.AsSpan(32).ToArray());
    }

    [Fact]
    public void ModesGoIntoTheGamesSettingsFileWithItsOtherLinesKept()
    {
        Write(@"CFG\SLUS_208.18.cfg", "$VMC_0=SLUS_208.18_0\r\n");

        DriveGameChanges.SetModes(_root, Bionicle, 0b101);

        Assert.Equal(5, DriveGameChanges.ModesOf(_root, Bionicle));
        Assert.Equal("$VMC_0=SLUS_208.18_0\r\n$Compatibility=5\r\n", File.ReadAllText(Path.Combine(_root, "CFG", "SLUS_208.18.cfg")));
        DriveGameChanges.SetModes(_root, Bionicle, 0);
        Assert.Equal("$VMC_0=SLUS_208.18_0\r\n", File.ReadAllText(Path.Combine(_root, "CFG", "SLUS_208.18.cfg")));
        Assert.Equal(0, DriveGameChanges.ModesOf(_root, Id("SLES-50219")));
    }

    // Several games at once: each game's own file, and in it only what is touched; one that can't be read stays as it is, never made anew.
    [Fact]
    public void ModesOfSeveralGamesGoIntoEachGamesOwnFile()
    {
        Write(@"CFG\SLUS_208.18.cfg", "Title=B\r\n$Compatibility=33\r\n$DMA=7\r\n$VMC_0=mine\r\n");
        Write(@"CFG\SLES_502.19.cfg", "$VMC_0=held\r\n");
        DriveGame[] games = [Iso("DVD", "SLUS_208.18.Bionicle.iso", Bionicle), Iso("DVD", "SLES_502.19.Held.iso", Id("SLES-50219")), Iso("DVD", "SLUS_212.69.Bully.iso", Bully)];
        var change = new SettingsChange(0b0010_0100, 0b0000_0100, null);
        SettingsChanged<DriveGame> result;
        using (new FileStream(Path.Combine(_root, "CFG", "SLES_502.19.cfg"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Null(DriveGameChanges.SettingsOf(_root, games)["SLES-50219"]);
            result = DriveGameChanges.ChangeModes(_root, games, change);
        }

        Assert.Equal([("SLUS-20818", 5), ("SLUS-21269", 4)], result.Done.Select(done => (done.Game.DiscId, (int)done.Now.Modes)));
        Assert.Equal("SLES-50219", Assert.Single(result.Failed).Game.DiscId);
        Assert.Null(result.Stopped);
        Assert.Equal("Title=B\r\n$Compatibility=5\r\n$DMA=7\r\n$VMC_0=mine\r\n", Settings("SLUS_208.18"));
        Assert.Equal("$VMC_0=held\r\n", Settings("SLES_502.19"));
        Assert.Equal("$Compatibility=4\r\n", Settings("SLUS_212.69"));

        // Once more, with the file free again: the others are as they were.
        var untouched = File.GetLastWriteTimeUtc(Path.Combine(_root, "CFG", "SLUS_208.18.cfg"));
        Assert.Equal(3, DriveGameChanges.ChangeModes(_root, games, change).Done.Count);
        Assert.Equal("$VMC_0=held\r\n$Compatibility=4\r\n", Settings("SLES_502.19"));
        Assert.Equal(untouched, File.GetLastWriteTimeUtc(Path.Combine(_root, "CFG", "SLUS_208.18.cfg")));
        Assert.Equal([5, 4, 4], DriveGameChanges.SettingsOf(_root, games).Values.Select(known => (int)known!.Modes));
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "CFG"), "*.part"));
    }

    // Taken out after the first game: the result says so, rather than that each of the others failed for a reason of its own.
    [Fact]
    public void ADriveTakenOutInTheMiddleSaysHowFarItCame()
    {
        DriveGame[] games = [Iso("DVD", "SLUS_208.18.Bionicle.iso", Bionicle), Iso("DVD", "SLUS_212.69.Bully.iso", Bully)];
        var root = Path.Combine(_root, "stick");
        Directory.CreateDirectory(root);
        var result = DriveGameChanges.ChangeModes(Path.Combine(root, "."), games, new SettingsChange(1, 1, null), new Gone(root));
        Assert.Equal("SLUS-20818", Assert.Single(result.Done).Game.DiscId);
        Assert.Empty(result.Failed);
        Assert.NotNull(result.Stopped);
        Assert.False(Directory.Exists(root));
    }

    // Without the drive no file says otherwise than "no modes": turning one off there is no change made.
    [Fact]
    public void ADriveThatIsGoneIsNoGameWithoutModes()
    {
        var game = Iso("DVD", "SLUS_208.18.Bionicle.iso", Bionicle);
        var root = Path.Combine(_root, "gone");
        var result = DriveGameChanges.ChangeModes(root, [game], new SettingsChange(4, 0, null));
        Assert.Empty(result.Done);
        Assert.NotNull(result.Stopped);
        Assert.Throws<DirectoryNotFoundException>(() => DriveGameChanges.SetModes(root, Bionicle, 0));
        Assert.False(Directory.Exists(root));
    }

    // A drive taken out while Windows puts the new file in the old one's place may keep the settings only as their .part.
    [Theory]
    [InlineData("several")]
    [InlineData("one")]
    [InlineData("card")]
    public void SettingsThatOnlyAnUnfinishedWriteKeepsAreNotTakenForNone(string by)
    {
        Write(@"CFG\SLUS_208.18.cfg.part", "Title=B\r\n$DMA=3\r\n");
        var game = Iso("DVD", "SLUS_208.18.Bionicle.iso", Bionicle);
        switch (by)
        {
            case "several":
                DriveGameChanges.ChangeModes(_root, [game], new SettingsChange(4, 4, null));
                break;
            case "one":
                DriveGameChanges.SetModes(_root, Bionicle, 4);
                break;
            default:
                DriveMemoryCards.Give(_root, Setup(DriveLoader.Opl), Bionicle, game.FileName, 8, Now);
                break;
        }

        Assert.Equal("Title=B\r\n$DMA=3\r\n" + (by == "card" ? "$VMC_0=SLUS_208.18_0" : "$Compatibility=4") + "\r\n", Settings("SLUS_208.18"));
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "CFG"), "*.part"));

        // One cut short is no file.
        File.Delete(Path.Combine(_root, "CFG", "SLUS_208.18.cfg"));
        Write(@"CFG\SLUS_208.18.cfg.part", "Titl");
        DriveGameChanges.SetModes(_root, Bionicle, 4);
        Assert.Equal("$Compatibility=4\r\n", Settings("SLUS_208.18"));
    }

    [Fact]
    public void ACardIsPlannedNewOnTheDriveNamedOrMissing()
    {
        var setup = Setup(DriveLoader.Both);
        var game = Iso("DVD", "SLUS_208.18.Bionicle.iso", Bionicle);

        Assert.Equal(DriveCardState.New, DriveMemoryCards.Plan(_root, setup, game)!.State);
        Write(@"VMC\SLUS_208.18_0.bin", 1);
        Assert.Equal(DriveCardState.OnDrive, DriveMemoryCards.Plan(_root, setup, game)!.State);
        Write(@"CFG\SLUS_208.18.cfg", "$VMC_0=Mine\r\n");
        Write(@"nhddl\SLUS_208.18.Bionicle.yaml", "mc0: /VMC/Mine.bin\n");
        var missing = DriveMemoryCards.Plan(_root, setup, game)!;
        Assert.Equal((DriveCardState.Missing, "Mine"), (missing.State, missing.Card));
        Write(@"VMC\Mine.bin", 1);
        Assert.Equal(DriveCardState.Named, DriveMemoryCards.Plan(_root, setup, game)!.State);
        Assert.Null(DriveMemoryCards.Plan(_root, setup with { Device = DriveDevice.Mmce }, game));
    }

    [Fact]
    public void ACardItsSettingsNameButTheDriveLacksIsMade()
    {
        Write(@"CFG\SLUS_208.18.cfg", "$VMC_0=Mine\r\n");

        var card = DriveMemoryCards.Give(_root, Setup(DriveLoader.Opl), Bionicle, "SLUS_208.18.Bionicle.iso", 8, Now);

        Assert.Equal(8L << 20, card.Bytes);
        Assert.Contains("VMC\\Mine.bin (8 MB), which its settings named.", card.Note, StringComparison.Ordinal);
        Assert.Equal(8L << 20, new FileInfo(Path.Combine(_root, "VMC", "Mine.bin")).Length);
        Assert.Equal("$VMC_0=Mine\r\n", File.ReadAllText(Path.Combine(_root, "CFG", "SLUS_208.18.cfg")));
    }

    [Fact]
    public void ACopyThatCanNotBeDeletedKeepsTheArtworkAndSettingsItShares()
    {
        var opl = Iso("DVD", "SLUS_208.18.Bionicle.iso", Bionicle);
        var plain = Iso("DVD", "Bionicle (USA).iso", Bionicle);
        Write(@"ART\SLUS_208.18_COV.png", 1);
        Write(@"CFG\SLUS_208.18.cfg", "$VMC_0=SLUS_208.18_0\r\n");
        var plan = DriveGameChanges.PlanRemove(_root, [opl, plain], [opl, plain]);

        DriveRemovalResult result;
        using (File.Open(Path.Combine(_root, "DVD", "Bionicle (USA).iso"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            result = DriveGameChanges.Remove(_root, plan);
        }

        Assert.Equal([opl], result.Removed);
        Assert.Single(result.Problems);
        Assert.True(File.Exists(Path.Combine(_root, "ART", "SLUS_208.18_COV.png")));
        Assert.True(File.Exists(Path.Combine(_root, "CFG", "SLUS_208.18.cfg")));
    }

    [Fact]
    public void AnotherToolsSplitNameStillFindsItsParts()
    {
        // A name that Loadout's tidying changes (two spaces) checksums differently here than OPL reads it.
        Write("ul.0BADF00D.SLUS_212.69.00", 100);
        Write("ul.0BADF00D.SLUS_212.69.01", 100);
        File.WriteAllBytes(Path.Combine(_root, UsbExtreme.ListName), RawEntry("Bully  Other Tool", Bully, 2));
        var game = Assert.Single(DriveGameScanner.Scan(_root));
        Assert.Equal(200, game.Bytes);

        var result = DriveGameChanges.Remove(_root, DriveGameChanges.PlanRemove(_root, [game], [game]));

        Assert.Equal([game], result.Removed);
        Assert.Empty(Directory.EnumerateFiles(_root, "ul.*"));
    }

    [Fact]
    public void ASplitGameWhosePartsAreGoneLeavesTheList()
    {
        File.WriteAllBytes(Path.Combine(_root, UsbExtreme.ListName), [.. UsbExtreme.Entry("Bully", Bully, 2, isCd: false), .. UsbExtreme.Entry("Bionicle", Bionicle, 1, isCd: false)]);
        Write(UsbExtreme.PartFile("Bionicle", Bionicle, 0), 100);
        var game = new DriveGame("DVD", UsbExtreme.PartFile("Bully", Bully, 0), "Bully", Bully.Canonical, 0, null) { IsUsbExtreme = true };

        var result = DriveGameChanges.Remove(_root, DriveGameChanges.PlanRemove(_root, [game], [game]));

        Assert.Equal([game], result.Removed);
        Assert.Empty(result.Problems);
        Assert.Equal((0, 0L), (result.FilesDeleted, result.BytesFreed));
        Assert.Equal("Bionicle", Assert.Single(UsbExtreme.Read(File.ReadAllBytes(Path.Combine(_root, UsbExtreme.ListName)))).Name);
        Assert.True(File.Exists(Path.Combine(_root, UsbExtreme.PartFile("Bionicle", Bionicle, 0))));
    }

    [Fact]
    public void ASplitGameWithoutPartsNeverTakesAnothersOfTheSameStartup()
    {
        // An original and its translation: the same startup file, two entries, and the parts of the second alone.
        File.WriteAllBytes(Path.Combine(_root, UsbExtreme.ListName), [.. UsbExtreme.Entry("Bully", Bully, 1, isCd: false), .. UsbExtreme.Entry("Bully BG", Bully, 1, isCd: false)]);
        var theirs = UsbExtreme.PartFile("Bully BG", Bully, 0);
        Write(theirs, 100);
        var games = DriveGameScanner.Scan(_root);
        var broken = games.Single(game => game.Title == "Bully");
        Assert.Equal(0, broken.Bytes);
        Assert.Empty(UsbExtreme.FindParts(_root, "Bully", Bully));

        Assert.Empty(DriveGameChanges.Retitle(_root, broken, "Bully SE").Done);
        Assert.True(File.Exists(Path.Combine(_root, theirs)));

        var plan = DriveGameChanges.PlanRemove(_root, [broken], games);
        Assert.Empty(Assert.Single(plan).GameFiles);
        var result = DriveGameChanges.Remove(_root, plan);

        Assert.Equal([broken], result.Removed);
        Assert.True(File.Exists(Path.Combine(_root, theirs)));
        Assert.Equal("Bully BG", Assert.Single(UsbExtreme.Read(File.ReadAllBytes(Path.Combine(_root, UsbExtreme.ListName)))).Name);
    }

    [Fact]
    public void PartsAnotherProgramIsStillCopyingAreNotTakenForAListedGames()
    {
        // ul.cfg lists the parts' own game only once they are all there.
        File.WriteAllBytes(Path.Combine(_root, UsbExtreme.ListName), UsbExtreme.Entry("Bully", Bully, 3, isCd: false));
        var theirs = UsbExtreme.PartFile("Bully BG", Bully, 0);
        Write(theirs, 100);
        var games = DriveGameScanner.Scan(_root);

        var result = DriveGameChanges.Remove(_root, DriveGameChanges.PlanRemove(_root, games, games));

        Assert.Empty(result.Removed);
        Assert.Equal("Bully was not removed: ul.cfg says 3 parts and the drive has 1, so ul.cfg keeps it.", Assert.Single(result.Problems));
        Assert.True(File.Exists(Path.Combine(_root, theirs)));
        Assert.Equal("Bully kept its name: ul.cfg says 3 parts and the drive has 1.", Assert.Single(DriveGameChanges.Retitle(_root, games[0], "Bully SE").Problems));
    }

    [Fact]
    public void MorePartsThanListedAreNotTakenEither()
    {
        // Named by another tool, so only the startup finds them; there is no other game, and the reason says none.
        File.WriteAllBytes(Path.Combine(_root, UsbExtreme.ListName), RawEntry("Bully  Other Tool", Bully, 1));
        Write("ul.0BADF00D.SLUS_212.69.00", 100);
        Write("ul.0BADF00D.SLUS_212.69.01", 100);
        var games = DriveGameScanner.Scan(_root);

        var result = DriveGameChanges.Remove(_root, DriveGameChanges.PlanRemove(_root, games, games));

        Assert.Empty(result.Removed);
        Assert.Equal("Bully  Other Tool was not removed: ul.cfg says 1 part and the drive has 2, so ul.cfg keeps it.", Assert.Single(result.Problems));
        Assert.Equal(3, Directory.EnumerateFiles(_root, "ul.*").Count());
    }

    [Fact]
    public void PartsInSmallLettersAreTheirOwnGames()
    {
        File.WriteAllBytes(Path.Combine(_root, UsbExtreme.ListName), [.. UsbExtreme.Entry("Bully", Bully, 1, isCd: false), .. UsbExtreme.Entry("Bully BG", Bully, 1, isCd: false)]);
        Write(UsbExtreme.PartFile("Bully BG", Bully, 0).ToLowerInvariant(), 100);

        Assert.Empty(UsbExtreme.FindParts(_root, "Bully", Bully));
        Assert.True(UsbExtreme.PartsAreGone(_root, "Bully", Bully));
    }

    [Fact]
    public void AListThatCanNotBeReadNeverMeansThePartsAreGone()
    {
        var list = Path.Combine(_root, UsbExtreme.ListName);
        File.WriteAllBytes(list, UsbExtreme.Entry("Bully", Bully, 1, isCd: false));
        Assert.True(UsbExtreme.PartsAreGone(_root, "Bully", Bully));

        using (File.Open(list, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(UsbExtreme.PartsAreGone(_root, "Bully", Bully));
        }

        Assert.False(UsbExtreme.PartsAreGone(Path.Combine(_root, "gone"), "Bully", Bully));
    }

    // Another program reads the old file at that moment.
    [Fact]
    public async Task AFileBeingReadIsReplacedOnceThatIsDone()
    {
        var settings = Path.Combine(_root, "CFG", "SLUS_208.18.cfg");
        Write(@"CFG\SLUS_208.18.cfg", "$VMC_0=SLUS_208.18_0\r\n");
        var done = Loadout.Persistence.PutInPlaceTests.Hold(settings);
        DriveGameChanges.SetModes(_root, Bionicle, 0b101);
        await done;
        Assert.Equal(5, DriveGameChanges.ModesOf(_root, Bionicle));

        done = Loadout.Persistence.PutInPlaceTests.Hold(settings);
        DriveFileWriter.WriteWhole(settings, [1, 2, 3]);
        await done;
        Assert.Equal([1, 2, 3], File.ReadAllBytes(settings));

        var bully = Split("Bully", Bully, parts: 2);
        done = Loadout.Persistence.PutInPlaceTests.Hold(Path.Combine(_root, UsbExtreme.ListName));
        Assert.Empty(DriveGameChanges.Retitle(_root, bully, "Bully 2").Problems);
        await done;
        Assert.Equal("Bully 2", Assert.Single(UsbExtreme.Read(File.ReadAllBytes(Path.Combine(_root, UsbExtreme.ListName)))).Name);
    }

    [Fact]
    public void AWriteThatFailsLeavesNoPart()
    {
        // The name is a folder's, so the last step fails, as on a full stick an earlier one does.
        var path = Path.Combine(_root, "VMC", "card.bin");
        Directory.CreateDirectory(path);

        Assert.ThrowsAny<Exception>(() => DriveFileWriter.WriteWhole(path, new byte[5000]));

        Assert.False(File.Exists(path + ".part"));
    }

    [Fact]
    public void NhddlsSettingsCutShortNeverTakeTheirName()
    {
        var setup = DriveSetup.For(new DriveTarget(_root, "STICK", "exFAT", 1L << 34, 1L << 33, 1, DriveKind.Usb), DriveDevice.UsbPort, DriveLoader.Nhddl);
        var settings = Path.Combine(NhddlGameSettings.Folder, NhddlGameSettings.FileName("Bully.iso"));
        Write(settings, "gsm: 1\n");
        using (File.Open(Path.Combine(_root, settings + ".part"), FileMode.Create, FileAccess.Write, FileShare.None))
        {
            Assert.True(DriveMemoryCards.Give(_root, setup, Bully, "Bully.iso", 8, Now).Failed);
        }

        Assert.Equal("gsm: 1\n", File.ReadAllText(Path.Combine(_root, settings)));
    }

    [Fact]
    public void ASetOfPartsTwoListedGamesMayOwnIsNeithers()
    {
        // Neither name checksums to the parts' name, so whose they are can't be told.
        File.WriteAllBytes(Path.Combine(_root, UsbExtreme.ListName), [.. RawEntry("Bully  Other Tool", Bully, 1), .. RawEntry("Bully  BG", Bully, 1)]);
        Write("ul.0BADF00D.SLUS_212.69.00", 100);
        var games = DriveGameScanner.Scan(_root);

        var result = DriveGameChanges.Remove(_root, DriveGameChanges.PlanRemove(_root, [games[0]], games));

        Assert.Empty(result.Removed);
        Assert.Contains("can't be told from another game's", Assert.Single(result.Problems), StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(_root, "ul.0BADF00D.SLUS_212.69.00")));
        Assert.Equal(2, UsbExtreme.Read(File.ReadAllBytes(Path.Combine(_root, UsbExtreme.ListName))).Count);
    }

    [Fact]
    public void PartsBelongToTheGameNamedAsTheyAreNotToOneTidiedIntoItsName()
    {
        File.WriteAllBytes(Path.Combine(_root, UsbExtreme.ListName), [.. RawEntry("Bully  BG", Bully, 1), .. UsbExtreme.Entry("Bully BG", Bully, 1, isCd: false)]);
        Write(UsbExtreme.PartFile("Bully BG", Bully, 0), 100);

        Assert.Empty(UsbExtreme.FindParts(_root, "Bully  BG", Bully));
        Assert.Single(UsbExtreme.FindParts(_root, "Bully BG", Bully));
    }

    [Fact]
    public void ACardOrSettingsCutShortNeverTakeTheirNames()
    {
        var setup = new DriveTarget(_root, "STICK", "exFAT", 1L << 34, 1L << 33, 1, DriveKind.Usb) is var drive ? DriveSetup.For(drive, DriveDevice.UsbPort, DriveLoader.Opl) : null!;
        var card = Path.Combine(_root, "VMC", OplVmcGroupsCard(Bully) + ".bin");
        Directory.CreateDirectory(Path.GetDirectoryName(card)!);
        using (File.Open(card + ".part", FileMode.Create, FileAccess.Write, FileShare.None))
        {
            // The write of its .part fails here as one to a drive pulled out does.
            Assert.True(DriveMemoryCards.Give(_root, setup, Bully, null, 8, Now).Failed);
        }

        Assert.False(File.Exists(card));

        Write("CFG/SLUS_212.69.cfg", "$Compatibility=2\r\n");
        using (File.Open(Path.Combine(_root, "CFG", "SLUS_212.69.cfg.part"), FileMode.Create, FileAccess.Write, FileShare.None))
        {
            Assert.True(DriveMemoryCards.Give(_root, setup, Bully, null, 8, Now).Failed);
        }

        Assert.Equal("$Compatibility=2\r\n", File.ReadAllText(Path.Combine(_root, "CFG", "SLUS_212.69.cfg")));
        Assert.True(File.Exists(card));
        Assert.False(DriveMemoryCards.Give(_root, setup, Bully, null, 8, Now).Failed);
        Assert.Empty(Directory.EnumerateFiles(_root, "*.part", SearchOption.AllDirectories));
    }

    private static string OplVmcGroupsCard(DiscId id) => Loadout.Vmc.OplVmcGroups.CardName(id);

    [Fact]
    public void ASplitGameWhosePartsCanNotBeToldStaysListed()
    {
        File.WriteAllBytes(Path.Combine(_root, UsbExtreme.ListName), UsbExtreme.Entry("Bully", Bully, 2, isCd: false));
        Write("ul.0BADF00D.SLUS_212.69.00", 100);
        Write("ul.0BADF00E.SLUS_212.69.00", 100);
        var game = new DriveGame("DVD", UsbExtreme.PartFile("Bully", Bully, 0), "Bully", Bully.Canonical, 0, null) { IsUsbExtreme = true };

        var result = DriveGameChanges.Remove(_root, DriveGameChanges.PlanRemove(_root, [game], [game]));

        Assert.Empty(result.Removed);
        Assert.Contains("can't be told from another game's", Assert.Single(result.Problems), StringComparison.Ordinal);
        Assert.Equal("Bully", Assert.Single(UsbExtreme.Read(File.ReadAllBytes(Path.Combine(_root, UsbExtreme.ListName)))).Name);
    }

    [Fact]
    public void ASplitGameNoneOfWhosePartsCouldGoIsListedAgain()
    {
        var bully = Split("Bully", Bully, parts: 2);
        var plan = DriveGameChanges.PlanRemove(_root, [bully], [bully]);

        DriveRemovalResult result;
        using (File.Open(Path.Combine(_root, UsbExtreme.PartFile("Bully", Bully, 0)), FileMode.Open, FileAccess.Read, FileShare.None))
        using (File.Open(Path.Combine(_root, UsbExtreme.PartFile("Bully", Bully, 1)), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            result = DriveGameChanges.Remove(_root, plan);
        }

        Assert.Empty(result.Removed);
        Assert.Equal("Bully", Assert.Single(UsbExtreme.Read(File.ReadAllBytes(Path.Combine(_root, UsbExtreme.ListName)))).Name);
    }

    [Fact]
    public void ASplitEntryWithNoPartsIsNotRenamed()
    {
        File.WriteAllBytes(Path.Combine(_root, UsbExtreme.ListName), UsbExtreme.Entry("Bully", Bully, 0, isCd: false));
        var before = File.ReadAllBytes(Path.Combine(_root, UsbExtreme.ListName));
        var game = new DriveGame("DVD", UsbExtreme.PartFile("Bully", Bully, 0), "Bully", Bully.Canonical, 0, null) { IsUsbExtreme = true };

        var result = DriveGameChanges.Retitle(_root, game, "Bully SE");

        Assert.Empty(result.Done);
        Assert.Single(result.Problems);
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(_root, UsbExtreme.ListName)));
    }

    [Fact]
    public void AGameNhddlCanNotStartGetsNoCardOnAnNhddlDrive()
    {
        Write(@"DVD\SLUS_214.09.LEGO.zso", 10);
        var zso = new DriveGame("DVD", "SLUS_214.09.LEGO.zso", "LEGO", Id("SLUS-21409").Canonical, 10, null);

        Assert.Null(DriveMemoryCards.Plan(_root, Setup(DriveLoader.Nhddl), zso));
        var card = DriveMemoryCards.Give(_root, Setup(DriveLoader.Nhddl), Id("SLUS-21409"), null, 8, Now);
        Assert.Equal(0, card.Bytes);
        Assert.False(Directory.Exists(Path.Combine(_root, "VMC")));
    }

    [Fact]
    public void NamedCardsGiveEachGamesCardByOplsSettingsElseNhddls()
    {
        Iso("DVD", "SLUS_208.18.Bionicle.iso", Bionicle);
        Iso("DVD", "SLUS_212.69.Bully.iso", Bully);
        Iso("DVD", "SLES_502.19.NBA Street.iso", Id("SLES-50219"));
        Iso("CD", "SLUS_210.05.Kingdom Hearts II.iso", Id("SLUS-21005"));
        Write(@"DVD\SLUS_214.09.LEGO.zso", 10);

        // OPL's settings alone; NHDDL's alone; both, where OPL's come first; NHDDL's naming a card elsewhere; neither.
        Write(@"CFG\SLUS_208.18.cfg", "$VMC_0=Mine\r\n");
        Write(@"nhddl\SLUS_212.69.Bully.yaml", "mc0: /VMC/BullyCard.bin\n");
        Write(@"CFG\SLES_502.19.cfg", "$CallbackTimer=0\r\n$VMC_0=OplCard\r\n");
        Write(@"nhddl\SLES_502.19.NBA Street.yaml", "mc0: /VMC/NhddlCard.bin # the card\n");
        Write(@"nhddl\SLUS_210.05.Kingdom Hearts II.yaml", "mc0: mass:/cards/kh2.bin\n");

        var named = DriveMemoryCards.NamedCards(_root);

        Assert.Equal(
            [("Bionicle", "Mine"), ("Bully", "BullyCard"), ("Kingdom Hearts II", "mass:/cards/kh2.bin"), ("LEGO", (string?)null), ("NBA Street", "OplCard")],
            named.Select(pair => (pair.Game.Title, pair.Card)));
        Assert.Equal("SLUS_208.18.Bionicle.iso", named[0].Game.FileName);
    }

    [Fact]
    public void NamedCardsLeaveOutACardNhddlHasTurnedOff()
    {
        Iso("DVD", "SLUS_212.69.Bully.iso", Bully);
        Iso("DVD", "SLES_502.19.NBA Street.iso", Id("SLES-50219"));
        Write(@"nhddl\SLUS_212.69.Bully.yaml", "$mc0: /VMC/BullyCard.bin # off for now\n");
        Write(@"nhddl\SLES_502.19.NBA Street.yaml", "$mc0: /VMC/Old.bin\nmc0: /VMC/NbaCard.bin\n");

        Assert.Equal(
            [("Bully", (string?)null), ("NBA Street", "NbaCard")],
            DriveMemoryCards.NamedCards(_root).Select(pair => (pair.Game.Title, pair.Card)));
    }

    [Fact]
    public void AnotherDiscsAudioTrackOfTheSameSizeNamesNoCd()
    {
        var redump = Loadout.Discs.RedumpDatTests.Parse("""
            <?xml version="1.0"?>
            <datafile>
            	<game name="Data CD (Europe)"><description>Data CD (Europe)</description>
            		<rom name="Data CD (Europe).bin" size="2352000" crc="00000001" md5="00000000000000000000000000000001" sha1="1111111111111111111111111111111111111111"/>
            	</game>
            	<game name="Music Game (USA)"><description>Music Game (USA)</description>
            		<rom name="Music Game (USA) (Track 1).bin" size="4704000" crc="00000002" md5="00000000000000000000000000000002" sha1="2222222222222222222222222222222222222222"/>
            		<rom name="Music Game (USA) (Track 2).bin" size="2352000" crc="00000003" md5="00000000000000000000000000000003" sha1="3333333333333333333333333333333333333333"/>
            	</game>
            </datafile>
            """);

        Assert.Equal("Data CD (Europe)", DriveGameNames.RedumpNameBySize(redump, 2_048_000, cd: true));
        Assert.Null(DriveGameNames.RedumpNameBySize(redump, 4_096_000, cd: true));
    }

    private static byte[] RawEntry(string name, DiscId id, int parts)
    {
        var entry = UsbExtreme.Entry("x", id, parts, isCd: false);
        Array.Clear(entry, 0, UsbExtreme.NameMax);
        Encoding.ASCII.GetBytes(name).CopyTo(entry, 0);
        return entry;
    }

    private string Settings(string startup) => File.ReadAllText(Path.Combine(_root, "CFG", startup + ".cfg"));

    private sealed class Gone(string root) : IProgress<int>
    {
        // As a drive that is taken out: nothing of it is there any more.
        public void Report(int value) => Directory.Delete(root, recursive: true);
    }

    private static DiscId Id(string text) => DiscId.TryParse(text, out var id) ? id : throw new ArgumentException(text);

    private static DriveSetup Setup(DriveLoader loader) => new("folder:test", "TEST", 1L << 34, DriveDevice.UsbPort, loader);

    private DriveGame Iso(string folder, string file, DiscId id)
    {
        Write(Path.Combine(folder, file), 4096);
        var named = file.Length > 12 && file[11] == '.';
        return new DriveGame(folder, file, Path.GetFileNameWithoutExtension(named ? file[12..] : file), id.Canonical, 4096, null);
    }

    private DriveGame Split(string name, DiscId id, int parts)
    {
        for (var part = 0; part < parts; part++)
        {
            Write(UsbExtreme.PartFile(name, id, part), 100);
        }

        var list = Path.Combine(_root, UsbExtreme.ListName);
        byte[] listed = File.Exists(list) ? File.ReadAllBytes(list) : [];
        File.WriteAllBytes(list, [.. listed, .. UsbExtreme.Entry(name, id, parts, isCd: false)]);
        return new DriveGame("DVD", UsbExtreme.PartFile(name, id, 0), name, id.Canonical, parts * 100L, null) { IsUsbExtreme = true };
    }

    private void Write(string relative, int bytes)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
    }

    private void Write(string relative, string text)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, new UTF8Encoding(false));
    }
}
