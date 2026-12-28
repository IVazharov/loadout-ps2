using Loadout.Fakes;

namespace Loadout.Drives;

public class DriveEligibilityTests
{
    [Theory]
    [InlineData(StorageBus.Usb, false, DriveKind.Usb)]
    [InlineData(StorageBus.Usb, true, DriveKind.Usb)]
    [InlineData(StorageBus.Sd, true, DriveKind.SdCard)]
    [InlineData(StorageBus.Mmc, false, DriveKind.SdCard)]
    [InlineData(StorageBus.Sata, true, DriveKind.Removable)]
    [InlineData(StorageBus.Unknown, true, DriveKind.Removable)]
    public void UsbSdAndRemovableMediaAreListed(StorageBus bus, bool removable, DriveKind expected)
    {
        Assert.Equal(expected, DriveEligibility.KindOf(bus, removable, allowVirtual: false));
    }

    [Theory]
    [InlineData(StorageBus.Sata)]
    [InlineData(StorageBus.Nvme)]
    [InlineData(StorageBus.Ata)]
    [InlineData(StorageBus.Sas)]
    [InlineData(StorageBus.Raid)]
    [InlineData(StorageBus.Spaces)]
    [InlineData(StorageBus.Scsi)]
    [InlineData(StorageBus.Unknown)]
    public void AnInternalDiskIsNeverListedWhateverItsFileSystem(StorageBus bus)
    {
        Assert.Null(DriveEligibility.KindOf(bus, removableMedia: false, allowVirtual: true));
    }

    [Theory]
    [InlineData(StorageBus.FileBackedVirtual)]
    [InlineData(StorageBus.Virtual)]
    public void VirtualDisksAreListedOnlyForTesting(StorageBus bus)
    {
        Assert.Null(DriveEligibility.KindOf(bus, removableMedia: false, allowVirtual: false));
        Assert.Equal(DriveKind.Virtual, DriveEligibility.KindOf(bus, removableMedia: false, allowVirtual: true));
    }

    [Theory]
    [InlineData(DriveKind.Usb, false, true, true)]
    [InlineData(DriveKind.SdCard, false, true, true)]
    [InlineData(DriveKind.Usb, true, false, false)]
    [InlineData(DriveKind.SdCard, true, false, false)]

    // A card whose reader calls it fixed, while Windows shows it as removable.
    [InlineData(DriveKind.SdCard, false, false, false)]

    // Test drives, and media that come out by what they are.
    [InlineData(DriveKind.Virtual, false, true, false)]
    [InlineData(DriveKind.Simulated, false, true, false)]
    [InlineData(DriveKind.Removable, true, false, false)]
    public void AHardDiskIsToldFromAStick(DriveKind kind, bool removableMedia, bool windowsSaysFixed, bool disk) =>
        Assert.Equal(disk, DriveEligibility.IsFixedDisk(kind, removableMedia, windowsSaysFixed));
}

public class DriveTargetTests
{
    [Theory]
    [InlineData("FAT32", null)]
    [InlineData("exFAT", null)]
    [InlineData("NTFS", "It is NTFS. The PS2 reads FAT32 and exFAT drives.", "NTFS: the PS2 can't read it. Prepare for PS2 erases it.")]
    [InlineData("FAT", "It is FAT. The PS2 reads FAT32 and exFAT drives.", "FAT: the PS2 can't read it. Prepare for PS2 erases it.")]
    [InlineData("", "It isn't formatted. The PS2 reads FAT32 and exFAT drives.", "Not formatted: the PS2 can't read it. Prepare for PS2 erases it.")]
    public void OnlyFat32AndExFatAreReadableByThePs2(string fileSystem, string? problem, string? inPicker = null)
    {
        var drive = new DriveTarget(@"X:\", "STICK", fileSystem, 16L << 30, 8L << 30, 0x4C5B2719, DriveKind.Usb);
        Assert.Equal(problem, drive.Problem);
        Assert.Equal(problem is null, drive.IsReadableByPs2);

        // Beside Prepare for PS2, what that does to the drive is said before it is pressed; a test folder has no such link.
        Assert.Equal(inPicker, drive.ProblemInPicker);
        Assert.Equal(problem is null ? null : problem + " Prepare for PS2 erases the drive and formats it for the PS2.", drive.ProblemToPrepare);
        var folder = drive with { Kind = DriveKind.Simulated };
        Assert.Equal((problem, problem), (folder.ProblemInPicker, folder.ProblemToPrepare));
    }

    [Fact]
    public void ADriveIsRememberedByItsVolumeSerialAndNamedByItsLabel()
    {
        var drive = new DriveTarget(@"X:\", "USBSTICK", "FAT32", 1, 1, 0x4C5B2719, DriveKind.Usb, "USB 2.0 Flash Disk");
        Assert.Equal("volume:4C5B2719", drive.Key);
        Assert.Equal("USBSTICK", drive.Name);
        Assert.Equal("X:", drive.Letter);
    }

    [Fact]
    public void ADriveWithoutALabelIsNamedByItsModelOrItsKind()
    {
        Assert.Equal("SanDisk Ultra", new DriveTarget(@"E:\", "", "exFAT", 1, 1, 1, DriveKind.Usb, "SanDisk Ultra").Name);
        Assert.Equal("SD card", new DriveTarget(@"E:\", "", "exFAT", 1, 1, 1, DriveKind.SdCard).Name);
        Assert.Equal("USB drive", new DriveTarget(@"E:\", "", "exFAT", 1, 1, 1, DriveKind.Usb).Name);
    }
}

public class SimulatedDriveTests
{
    [Fact]
    public void ASimulatedDriveIsFat32And16GbUnlessGiven()
    {
        var spec = SimulatedDriveSpec.Parse(@"C:\Temp\stick");
        Assert.Equal(@"C:\Temp\stick", spec.Folder);
        Assert.Equal("FAT32", spec.FileSystem);
        Assert.Equal(16L << 30, spec.SizeBytes);
    }

    [Fact]
    public void ASimulatedDriveTakesAFileSystemAndASize()
    {
        var spec = SimulatedDriveSpec.Parse(@"C:\Temp\card|exfat|64");
        Assert.Equal("exFAT", spec.FileSystem);
        Assert.Equal(64L << 30, spec.SizeBytes);
        Assert.Equal("NTFS", SimulatedDriveSpec.Parse(@"C:\Temp\x|NTFS").FileSystem);
    }

    [Theory]
    [InlineData("")]
    [InlineData("|FAT32")]
    [InlineData(@"C:\Temp\x|HFS")]
    [InlineData(@"C:\Temp\x|FAT32|lots")]
    [InlineData(@"C:\Temp\x|FAT32|0")]
    public void ABadSimulatedDriveIsRefused(string text)
    {
        Assert.Throws<FormatException>(() => SimulatedDriveSpec.Parse(text));
    }

    [Fact]
    public void ASimulatedDrivesFreeSpaceIsItsSizeLessWhatItsFolderHolds()
    {
        var root = Directory.CreateTempSubdirectory("loadout-drive-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "DVD"));
            File.WriteAllBytes(Path.Combine(root, "DVD", "game.iso"), new byte[3000]);
            var drive = Assert.Single(new SimulatedDriveFinder([new SimulatedDriveSpec(root, "exFAT", 10_000)]).Find());
            Assert.Equal(DriveKind.Simulated, drive.Kind);
            Assert.Equal("exFAT", drive.FileSystem);
            Assert.Equal(10_000, drive.TotalBytes);
            Assert.Equal(7_000, drive.FreeBytes);
            Assert.Equal("folder:" + root.TrimEnd('\\') + @"\", drive.Key);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}

public sealed class DriveGameScannerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("loadout-drive-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void AnOplStyleNameGivesTheIdAndTheTitle()
    {
        Put(@"DVD\SLUS_208.18.Bionicle.iso", new byte[4096]);
        var game = Assert.Single(DriveGameScanner.Scan(_root));
        Assert.Equal("SLUS-20818", game.DiscId);
        Assert.Equal("Bionicle", game.Title);
        Assert.Equal(@"DVD\SLUS_208.18.Bionicle.iso", game.RelativePath);
        Assert.Equal("DVD", game.DiscTypeLabel);
        Assert.True(game.NamedWithId);
    }

    [Fact]
    public void APlainNameGivesTheTitleAndTheIsoGivesTheId()
    {
        Put(@"DVD\Need for Speed (Europe).iso", DiscImageBuilder.Build("NFS", "BOOT2 = cdrom0:\\SLES_538.86;1\nVER = 1.00\n", extraSectors: 8));
        var game = Assert.Single(DriveGameScanner.Scan(_root));
        Assert.Equal("SLES-53886", game.DiscId);
        Assert.Equal("Need for Speed (Europe)", game.Title);
        Assert.False(game.NamedWithId);
    }

    [Fact]
    public void CdGamesAreInTheCdFolder()
    {
        Put(@"CD\Cd Game.iso", DiscImageBuilder.Build("CD GAME", "BOOT2 = cdrom0:\\SCES_500.01;1\n", extraSectors: 4));
        var game = Assert.Single(DriveGameScanner.Scan(_root));
        Assert.Equal("CD", game.DiscTypeLabel);
        Assert.Equal("SCES-50001", game.DiscId);
    }

    [Fact]
    public void OnlyIsoAndZsoFilesDirectlyInDvdAndCdAreGames()
    {
        Put(@"DVD\notes.txt", [1]);
        Put(@"DVD\sub\SLUS_208.18.Deeper.iso", new byte[10]);
        Put(@"POPS\SLUS_000.01.Ps1.vcd", new byte[10]);
        Put(@"SLUS_208.18.AtTheRoot.iso", new byte[10]);
        Put(@"DVD\SLES_123.45.Compressed.zso", new byte[10]);
        var game = Assert.Single(DriveGameScanner.Scan(_root));
        Assert.Equal("Compressed", game.Title);
        Assert.Equal("SLES-12345", game.DiscId);
    }

    [Fact]
    public void AGameWhoseIdCantBeFoundIsStillListed()
    {
        Put(@"DVD\Mystery.zso", new byte[10]);
        Put(@"DVD\Broken.iso", new byte[10]);
        var games = DriveGameScanner.Scan(_root);
        Assert.Equal(["Broken", "Mystery"], games.Select(g => g.Title));
        Assert.All(games, g => Assert.Equal("", g.DiscId));
    }

    [Fact]
    public void TheCoverComesFromTheDrivesArtFolder()
    {
        Put(@"DVD\SLUS_208.18.Bionicle.iso", new byte[10]);
        Put(@"ART\SLUS_208.18_COV.png", [1, 2, 3]);
        var game = Assert.Single(DriveGameScanner.Scan(_root));
        Assert.Equal(Path.Combine(_root, "ART", "SLUS_208.18_COV.png"), game.ArtPath);
    }

    [Fact]
    public void GamesAreSortedByTitleAndADriveWithoutFoldersHasNone()
    {
        Assert.Empty(DriveGameScanner.Scan(_root));
        Put(@"DVD\SLUS_000.02.zebra.iso", new byte[10]);
        Put(@"CD\SLUS_000.01.Apple.iso", new byte[10]);
        Assert.Equal(["Apple", "zebra"], DriveGameScanner.Scan(_root).Select(g => g.Title));
    }

    private void Put(string relative, byte[] bytes)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }
}
