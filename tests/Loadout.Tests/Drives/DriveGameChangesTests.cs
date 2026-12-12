using System.Text;
using Loadout.Core;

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
        Write(@"nhddl\SLUS_208.18.Bionicle.yaml", 1);
        Write(@"VMC\SLUS_208.18_0.bin", 1);

        var plan = DriveGameChanges.PlanRemove(_root, [game], [game]);
        var result = DriveGameChanges.Remove(_root, plan);

        Assert.Equal([game], result.Removed);
        Assert.Empty(result.Problems);
        Assert.Equal(5, result.FilesDeleted);
        Assert.Equal(game.Bytes, result.BytesFreed);
        Assert.False(File.Exists(Path.Combine(_root, "DVD", "SLUS_208.18.Bionicle.iso")));
        Assert.False(File.Exists(Path.Combine(_root, "ART", "SLUS_208.18_COV.png")));
        Assert.False(File.Exists(Path.Combine(_root, "CFG", "SLUS_208.18.cfg")));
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
    public void ASplitGameWhosePartsAreNotFoundStaysListed()
    {
        File.WriteAllBytes(Path.Combine(_root, UsbExtreme.ListName), UsbExtreme.Entry("Bully", Bully, 2, isCd: false));
        var game = new DriveGame("DVD", UsbExtreme.PartFile("Bully", Bully, 0), "Bully", Bully.Canonical, 0, null) { IsUsbExtreme = true };

        var result = DriveGameChanges.Remove(_root, DriveGameChanges.PlanRemove(_root, [game], [game]));

        Assert.Empty(result.Removed);
        Assert.Contains("parts were not found", Assert.Single(result.Problems), StringComparison.Ordinal);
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
