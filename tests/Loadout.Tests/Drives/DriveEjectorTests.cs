namespace Loadout.Drives;

public class DriveEjectorTests
{
    [Fact]
    public void AnEjectedSimulatedDriveLeavesTheListUntilLoadoutStartsAgain()
    {
        var root = Directory.CreateTempSubdirectory("loadout-eject-").FullName;
        try
        {
            var finder = new SimulatedDriveFinder([new SimulatedDriveSpec(root, "FAT32", 10_000)]);
            var drive = Assert.Single(finder.Find());
            var ejector = new DriveEjector(new RefusingEjector(), finder);

            Assert.Equal(DriveEjectOutcome.Ejected, ejector.Eject(drive).Outcome);
            Assert.Empty(finder.Find());
            Assert.True(Directory.Exists(root));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ARealDriveGoesToWindowsAndAFolderNeverDoes()
    {
        var windows = new RefusingEjector();
        var ejector = new DriveEjector(windows);
        var stick = new DriveTarget(@"X:\", "USBSTICK", "FAT32", 16L << 30, 8L << 30, 0x1234, DriveKind.Usb);
        var folder = stick with { Root = @"C:\Temp\stick\", Kind = DriveKind.Simulated };

        Assert.Equal(DriveEjectOutcome.InUse, ejector.Eject(stick).Outcome);
        Assert.Equal(1, windows.Calls);
        Assert.Equal(DriveEjectOutcome.Failed, ejector.Eject(folder).Outcome);
        Assert.Equal(1, windows.Calls);
    }

    [Fact]
    public void WindowsRecordOfARefusalNamesTheProgramAndTheDevice()
    {
        // Kernel-PnP event 225: ProcessId, ProcessNameLength, ProcessName, DeviceInstanceLength, DeviceInstance.
        var blocker = EjectBlocker.FromEvent([4812u, (ushort)48, @"\Device\HarddiskVolume3\Windows\explorer.exe", (ushort)40, @"USB\VID_090C&PID_1000\AA30000000000100"]);

        Assert.NotNull(blocker);
        Assert.Equal(4812, blocker.ProcessId);
        Assert.Equal("explorer.exe", blocker.FileName);
        Assert.Equal(@"USB\VID_090C&PID_1000\AA30000000000100", blocker.Device);
    }

    [Fact]
    public void ARecordNotLaidOutAsWindowsWritesItNamesNobody()
    {
        Assert.Null(EjectBlocker.FromEvent([]));
        Assert.Null(EjectBlocker.FromEvent([4812u, (ushort)0]));
        Assert.Null(EjectBlocker.FromEvent(["4812", (ushort)8, @"\Device\x.exe"]));
        Assert.Null(EjectBlocker.FromEvent([4812u, (ushort)0, string.Empty]));
    }

    [Theory]
    [InlineData(@"\Device\HarddiskVolume3\Windows\explorer.exe", "Windows Explorer", "File Explorer")]
    [InlineData(@"\Device\HarddiskVolume3\Windows\System32\notepad.exe", "Notepad", "Notepad")]
    [InlineData(@"\Device\HarddiskVolume3\Tools\copier.exe", null, "copier")]
    [InlineData(@"\Device\HarddiskVolume3\Tools\copier.exe", "  ", "copier")]
    [InlineData("tool", null, "tool")]
    public void TheProgramIsNamedAsPeopleKnowIt(string image, string? description, string expected)
    {
        Assert.Equal(expected, new EjectBlocker(1, image, string.Empty).Program(description));
    }

    [Fact]
    public void ARefusalSaysWhoUsesTheDriveAndWhatToDo()
    {
        const string where = "USBSTICK (X:)";
        Assert.Equal(
            "USBSTICK (X:) wasn't ejected: File Explorer is using it. Close its windows on the drive, then press Eject again.",
            DriveEjectText.InUse(where, "File Explorer", isLoadout: false));
        Assert.Equal(
            "USBSTICK (X:) wasn't ejected: Notepad is using it. Close what Notepad has open on the drive, then press Eject again.",
            DriveEjectText.InUse(where, "Notepad", isLoadout: false));
        Assert.Equal(
            "USBSTICK (X:) wasn't ejected: a program is using it. Close any window or file open on the drive, then press Eject again.",
            DriveEjectText.InUse(where, null, isLoadout: false));
        Assert.StartsWith("USBSTICK (X:) wasn't ejected: Loadout itself is still using it.", DriveEjectText.InUse(where, "Loadout for PS2", isLoadout: true), StringComparison.Ordinal);
        Assert.Equal("USBSTICK (X:) is ejected: you can pull it out.", DriveEjectText.Ejected(where));
    }

    [Theory]
    [InlineData(8, "Windows can't eject this kind of drive.")]
    [InlineData(10, "Windows needs it to keep running.")]
    [InlineData(12, "Windows wants admin rights to eject it.")]
    [InlineData(6, "Windows said another device or its driver still needs it.")]
    [InlineData(99, "Windows refused (reason 99).")]
    public void OtherRefusalsSayWhatWindowsMeant(int veto, string expected)
    {
        Assert.Equal(expected, WindowsDriveEjector.VetoReason(veto));
    }

    [Theory]
    [InlineData(5, "", true)]
    [InlineData(2, "", true)]
    [InlineData(6, @"STORAGE\Volume\_??_USBSTOR#Disk&Ven_USB&Prod_Flash_Disk&Rev_1100#AAMULA2TB4G6AFOV&0#{53f56307-b6bf-11d0-94f2-00a0c91efb8b}", true)]
    [InlineData(6, @"STORAGE\VOLUME\{9EECA4A9-924E-4A91-85BD-0AE812253693}#0000000000100000", true)]
    [InlineData(6, @"USB\VID_1234&PID_5678\0001", false)]
    [InlineData(7, @"STORAGE\Volume\x", false)]
    [InlineData(8, "", false)]
    public void AVolumeOfTheDriveRefusingMeansAProgramUsesIt(int veto, string vetoName, bool inUse)
    {
        // A file open on a real USB stick came back as Device (6) naming its volume (2026-11-25): that is "in use".
        Assert.Equal(inUse, WindowsDriveEjector.MeansInUse(veto, vetoName));
    }

    private sealed class RefusingEjector : IDriveEjector
    {
        public int Calls { get; private set; }

        public DriveEjectResult Eject(DriveTarget drive)
        {
            Calls++;
            return DriveEjectResult.Busy;
        }
    }
}
