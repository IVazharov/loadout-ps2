namespace Loadout.Drives;

public sealed class DriveSetupGuessTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("loadout-drive-guess-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    private DriveTarget Drive(DriveKind kind, string model = "") =>
        new(_root, "STICK", "exFAT", 32L << 30, 16L << 30, 0x1234ABCD, kind, model);

    [Theory]
    [InlineData(DriveKind.Usb, "", DriveDevice.UsbPort)]
    [InlineData(DriveKind.Usb, "SanDisk Ultra", DriveDevice.UsbPort)]
    [InlineData(DriveKind.Usb, "Generic- SD/MMC", DriveDevice.Mx4sio)]
    [InlineData(DriveKind.Usb, "USB3.0 CRW-SD", DriveDevice.Mx4sio)]
    [InlineData(DriveKind.Usb, "Multi-Card Reader", DriveDevice.Mx4sio)]
    [InlineData(DriveKind.SdCard, "", DriveDevice.Mx4sio)]
    [InlineData(DriveKind.Removable, "", DriveDevice.Mx4sio)]
    [InlineData(DriveKind.Virtual, "Msft Virtual Disk", DriveDevice.UsbPort)]
    public void AnSdCardOrACardReaderSuggestsMx4sioAndAnythingElseAUsbPort(DriveKind kind, string model, DriveDevice expected)
    {
        Assert.Equal(expected, DriveSetupGuess.DeviceOf(Drive(kind, model)));
    }

    [Fact]
    public void AnEmptyDriveSuggestsOpl() => Assert.Equal(DriveLoader.Opl, DriveSetupGuess.LoaderOf(_root));

    [Fact]
    public void NhddlsOrNeutrinosFolderSuggestsNhddl()
    {
        Directory.CreateDirectory(Path.Combine(_root, "neutrino"));
        Directory.CreateDirectory(Path.Combine(_root, "DVD"));
        Directory.CreateDirectory(Path.Combine(_root, "ART"));
        Assert.Equal(DriveLoader.Nhddl, DriveSetupGuess.LoaderOf(_root));
    }

    [Fact]
    public void NhddlsElfAtTheRootSuggestsNhddl()
    {
        File.WriteAllText(Path.Combine(_root, "nhddl.elf"), "x");
        Assert.Equal(DriveLoader.Nhddl, DriveSetupGuess.LoaderOf(_root));
    }

    [Theory]
    [InlineData("conf_opl.cfg")]
    [InlineData("ul.cfg")]
    public void OplsFilesSuggestOpl(string file)
    {
        File.WriteAllText(Path.Combine(_root, file), "x");
        Assert.Equal(DriveLoader.Opl, DriveSetupGuess.LoaderOf(_root));
    }

    [Fact]
    public void AGameNamedTheOplWaySuggestsOplAlongsideNhddl()
    {
        Directory.CreateDirectory(Path.Combine(_root, "nhddl"));
        Directory.CreateDirectory(Path.Combine(_root, "DVD"));
        File.WriteAllText(Path.Combine(_root, "DVD", "SLUS_208.18.Bionicle.iso"), "x");
        Assert.Equal(DriveLoader.Both, DriveSetupGuess.LoaderOf(_root));
    }

    [Fact]
    public void AGameNamedByRedumpAloneSaysNothing()
    {
        Directory.CreateDirectory(Path.Combine(_root, "DVD"));
        File.WriteAllText(Path.Combine(_root, "DVD", "Bionicle (USA).iso"), "x");
        Assert.Equal(DriveLoader.Opl, DriveSetupGuess.LoaderOf(_root));
    }

    [Fact]
    public void OplsAndNhddlsFoldersTogetherSuggestBoth()
    {
        // As on the test stick of 2026-11-20: OPL's folders and settings, NHDDL's cache, Neutrino.
        foreach (var folder in new[] { "DVD", "CD", "ART", "CFG", "VMC", "THM", "LNG", "CHT", "APPS", "nhddl", "neutrino" })
        {
            Directory.CreateDirectory(Path.Combine(_root, folder));
        }

        File.WriteAllText(Path.Combine(_root, "conf_opl.cfg"), "usb_mode=2");
        var setup = DriveSetupGuess.For(Drive(DriveKind.Usb));

        Assert.Equal(DriveLoader.Both, setup.Loader);
        Assert.Equal(DriveDevice.UsbPort, setup.Device);
        Assert.Equal("volume:1234ABCD", setup.Key);
        Assert.Equal("STICK", setup.Name);
        Assert.Equal(32L << 30, setup.TotalBytes);
    }

    [Fact]
    public void AMissingRootGivesThePlainGuess() =>
        Assert.Equal(DriveLoader.Opl, DriveSetupGuess.LoaderOf(Path.Combine(_root, "gone")));

    [Theory]
    [InlineData(DriveDevice.UsbPort, "usb")]
    [InlineData(DriveDevice.Mx4sio, "mx4sio")]
    [InlineData(DriveDevice.Mmce, "mmce")]
    [InlineData(DriveDevice.InternalHdd, "hdd")]
    public void DeviceCodesGoBothWays(DriveDevice device, string code)
    {
        Assert.Equal(code, DriveSetup.CodeOf(device));
        Assert.Equal(device, DriveSetup.DeviceOf(code));
    }

    [Theory]
    [InlineData(DriveLoader.Opl, "opl")]
    [InlineData(DriveLoader.Nhddl, "nhddl")]
    [InlineData(DriveLoader.Both, "both")]
    public void LoaderCodesGoBothWays(DriveLoader loader, string code)
    {
        Assert.Equal(code, DriveSetup.CodeOf(loader));
        Assert.Equal(loader, DriveSetup.LoaderOf(code));
    }

    [Fact]
    public void UnknownCodesGiveNull()
    {
        Assert.Null(DriveSetup.DeviceOf("ilink"));
        Assert.Null(DriveSetup.LoaderOf("psbbn"));
    }
}
