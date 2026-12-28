using System.IO.Compression;
using System.Text;
using Loadout.Drives;
using Loadout.Persistence;

namespace Loadout.Tests.Drives;

public sealed class NhddlTests : IDisposable
{
    private static readonly LoaderVersion Nhddl122 = LoaderVersion.Parse("v1.2.2")!;
    private static readonly LoaderVersion Neutrino18035 = LoaderVersion.Parse("v1.8.0-35-g7b6e14b")!;

    private static readonly NhddlRelease Release = new(
        Nhddl122,
        new LoaderAsset("nhddl-v1.2.2.zip", new Uri("https://example.invalid/nhddl.zip"), 1, "00"),
        Neutrino18035,
        new LoaderAsset("neutrino_v1.8.0-35-g7b6e14b.7z", new Uri("https://example.invalid/neutrino.7z"), 1, "00"));

    private static readonly byte[] Elf = [.. Enumerable.Range(0, 1000).Select(index => (byte)index)];

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-nhddl-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    private static DriveSetup Setup(DriveDevice device = DriveDevice.UsbPort, DriveLoader loader = DriveLoader.Nhddl) =>
        new("key", "STICK", 16L << 30, device, loader);

    private static NhddlPackage Package() =>
        NhddlPackage.Unpack(Release, NhddlZip(), File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Archives", "SevenZipFixtures", "neutrino.7z")));

    private static byte[] NhddlZip()
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "README.md", Encoding.ASCII.GetBytes("# NHDDL"));
            Add(zip, "examples/nhddl.yaml", Encoding.ASCII.GetBytes("mode: usb\n"));
            Add(zip, "nhddl.elf", Elf);
        }

        return memory.ToArray();

        static void Add(ZipArchive zip, string name, byte[] data)
        {
            using var stream = zip.CreateEntry(name).Open();
            stream.Write(data);
        }
    }

    [Theory]
    [InlineData("v1.8.0-35-g7b6e14b", "v1.8.0", 1)]
    [InlineData("v1.8.0-35-g7b6e14b", "v1.8.0-61-g7be8de2", -1)]
    [InlineData("1.2.2", "v1.2.10", -1)]
    [InlineData("v1.2.2", "1.2.2", 0)]
    [InlineData("v1.8", "v1.8.0", 0)]
    public void VersionsCountBuildsAfterARelease(string left, string right, int sign) =>
        Assert.Equal(sign, Math.Sign(LoaderVersion.Parse(left)!.CompareTo(LoaderVersion.Parse(right))));

    [Theory]
    [InlineData("v1.7.0-beta")]
    [InlineData("latest")]
    [InlineData("")]
    public void OtherNamesAreNoVersion(string text) => Assert.Null(LoaderVersion.Parse(text));

    [Fact]
    public void ThePackageHoldsNhddlsElfAndNeutrinoWithoutItsPcServer()
    {
        var package = Package();

        Assert.Equal(Elf, package.NhddlElf);
        Assert.Equal(["modules", "neutrino.elf", "modules/x.irx", "version.txt"], package.Neutrino.Select(entry => entry.Name));
    }

    [Fact]
    public void AZipWithoutNhddlIsRefused() =>
        Assert.Throws<NhddlDownloadException>(() => NhddlPackage.Unpack(Release, [1, 2, 3], []));

    [Fact]
    public void NhddlGoesToTheRootAndNeutrinoIntoItsFolder()
    {
        var written = NhddlDriveInstaller.Install(_root, Setup(), Package());

        Assert.Equal(Elf, File.ReadAllBytes(Path.Combine(_root, "nhddl.elf")));
        Assert.True(File.Exists(Path.Combine(_root, "neutrino", "neutrino.elf")));
        Assert.True(File.Exists(Path.Combine(_root, "neutrino", "modules", "x.irx")));
        Assert.False(Directory.Exists(Path.Combine(_root, "neutrino", "udpfs_server")));
        Assert.False(Directory.Exists(Path.Combine(_root, "APPS")));
        Assert.Empty(Directory.EnumerateFiles(_root, "*.part", SearchOption.AllDirectories));
        Assert.Equal("nhddl.elf", written[^1]);
    }

    [Fact]
    public void Mx4sioNamesItsModeInTheFileName()
    {
        NhddlDriveInstaller.Install(_root, Setup(DriveDevice.Mx4sio), Package());

        Assert.True(File.Exists(Path.Combine(_root, "nhddl-m4s.elf")));
        Assert.False(File.Exists(Path.Combine(_root, "nhddl.elf")));
    }

    [Fact]
    public async Task WithOplTooNhddlIsAlsoAnOplApp()
    {
        NhddlDriveInstaller.Install(_root, Setup(loader: DriveLoader.Both), Package());

        Assert.Equal(Elf, File.ReadAllBytes(Path.Combine(_root, "APPS", "NHDDL", "nhddl.elf")));
        Assert.Equal("title=NHDDL\nboot=nhddl.elf\n", File.ReadAllText(Path.Combine(_root, "APPS", "NHDDL", "title.cfg")));

        // Again, as an update does, while something looks at the one there.
        var done = Loadout.Persistence.PutInPlaceTests.Hold(Path.Combine(_root, "APPS", "NHDDL", "nhddl.elf"));
        NhddlDriveInstaller.Install(_root, Setup(loader: DriveLoader.Both), Package());
        await done;
    }

    [Fact]
    public void TheDriveIsReadBackWithNeutrinosVersion()
    {
        NhddlDriveInstaller.Install(_root, Setup(), Package());

        var onDrive = NhddlOnDrive.Read(_root);

        Assert.Equal("nhddl.elf", onDrive.NhddlElf);
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Elf)), onDrive.NhddlSha256);
        Assert.True(onDrive.HasNeutrino);
        Assert.Equal(Neutrino18035, onDrive.Neutrino);
    }

    [Fact]
    public void OplAloneIsOfferedNothing() =>
        Assert.Equal(NhddlOfferKind.None, NhddlOffer.For(Setup(loader: DriveLoader.Opl), NhddlOnDrive.Read(_root), Release, _ => null).Kind);

    [Fact]
    public void AnEmptyDriveIsOfferedBoth()
    {
        var offer = NhddlOffer.For(Setup(), NhddlOnDrive.Read(_root), null, _ => null);

        Assert.Equal(NhddlOfferKind.Missing, offer.Kind);
        Assert.StartsWith("NHDDL and Neutrino aren't on this drive.", offer.Text, StringComparison.Ordinal);
        Assert.False(offer.ReplacesOthers);
    }

    [Fact]
    public void NhddlWithoutNeutrinoIsOfferedNeutrinoAndSaysItReplacesTheirs()
    {
        File.WriteAllBytes(Path.Combine(_root, "nhddl.elf"), [9, 9, 9]);

        var offer = NhddlOffer.For(Setup(loader: DriveLoader.Both), NhddlOnDrive.Read(_root), Release, _ => null);

        Assert.Equal(NhddlOfferKind.Missing, offer.Kind);
        Assert.Equal("NHDDL starts games with Neutrino, which isn't on this drive.", offer.Text);
        Assert.True(offer.ReplacesOthers);
    }

    [Fact]
    public void AnOlderNeutrinoIsOfferedTheNewOnes()
    {
        NhddlDriveInstaller.Install(_root, Setup(), Package());
        var onDrive = NhddlOnDrive.Read(_root);
        var newer = Release with { Nhddl = LoaderVersion.Parse("v1.2.3")!, Neutrino = LoaderVersion.Parse("v1.9.0")! };

        var offer = NhddlOffer.For(Setup(), onDrive, newer, sha256 => sha256 == onDrive.NhddlSha256 ? Nhddl122 : sha256 == onDrive.NeutrinoSha256 ? Neutrino18035 : null);

        Assert.Equal(NhddlOfferKind.Update, offer.Kind);
        Assert.Equal("NHDDL 1.2.3 and Neutrino 1.9.0 are out (this drive has NHDDL 1.2.2 and Neutrino 1.8.0-35-g7b6e14b).", offer.Text);
        Assert.False(offer.ReplacesOthers);
    }

    [Fact]
    public void TheLatestIsOfferedNothing()
    {
        NhddlDriveInstaller.Install(_root, Setup(), Package());

        Assert.Equal(NhddlOfferKind.None, NhddlOffer.For(Setup(), NhddlOnDrive.Read(_root), Release, _ => null).Kind);
    }

    [Fact]
    public void LoadoutRemembersTheFilesItPutOnDrives()
    {
        var store = new LoaderFileStore(Path.Combine(_root, "loadout.sqlite"));

        store.Remember("ABCDEF", "nhddl", Nhddl122);

        Assert.Equal(Nhddl122, store.VersionOf("abcdef"));
        Assert.Null(store.VersionOf("012345"));
    }
}
