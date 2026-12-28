using System.IO.Compression;
using System.Text;

namespace Loadout.Apps;

public sealed class AppArchivesTests
{
    private static readonly string SevenZipFixtures = Path.Combine(AppContext.BaseDirectory, "Archives", "SevenZipFixtures");

    [Fact]
    public void OneListOfArchiveKindsFeedsTheFileDialogAndTheTexts()
    {
        Assert.Equal([".zip", ".7z"], AppArchives.Extensions);
        Assert.Equal("*.elf;*.zip;*.7z", AppArchives.FileTypes);
        // Every file can be seen, so a .rar downloaded from a forum is found, and refused with a reason.
        Assert.Equal("PS2 programs and archives (*.elf;*.zip;*.7z)|*.elf;*.zip;*.7z|All files (*.*)|*.*", AppArchives.FileFilter);
        Assert.True(AppArchives.IsOtherArchive("PS2InfoGB.rar"));
        Assert.True(AppArchives.IsOtherArchive("app.tar.gz"));
        foreach (var name in new[] { "a.TAR", "a.tgz", "a.xz", "a.bz2" })
        {
            Assert.True(AppArchives.IsOtherArchive(name));
        }

        Assert.False(AppArchives.IsOtherArchive("PS2BBL.7z"));
        Assert.False(AppArchives.IsOtherArchive("BOOT.ELF"));
        Assert.False(AppArchives.IsOtherArchive("readme.txt"));
        Assert.True(AppArchives.IsArchive("PS2BBL.7z"));
        Assert.True(AppArchives.IsArchive("nhddl-v1.2.2.ZIP"));
        Assert.False(AppArchives.IsArchive("PS2InfoGB.rar"));
        Assert.False(AppArchives.IsArchive("app.tar.gz"));
        Assert.True(AppArchives.IsProgram("BOOT.ELF"));
        Assert.True(AppArchives.IsProgram("nhddl.elf"));
        Assert.False(AppArchives.IsProgram("ENG.LNG"));
    }

    [Fact]
    public void AZipGivesItsFilesWithTheirPathsAndNoFolders()
    {
        var zip = AppFixtures.Zip(("PS2BBL/PS2_HDD/PS2BBL.ELF", [1, 2, 3]), ("PS2BBL/", []), ("PS2BBL\\README.md", Encoding.ASCII.GetBytes("hi")));

        var files = AppArchives.Open("PS2BBL.zip", zip);

        Assert.Equal(["PS2BBL/PS2_HDD/PS2BBL.ELF", "PS2BBL/README.md"], files.Select(file => file.Path));
        Assert.Equal(new byte[] { 1, 2, 3 }, files[0].Data);
    }

    [Fact]
    public void A7zGivesItsFilesWithTheirPathsAndNoFolders()
    {
        var files = AppArchives.Open("neutrino.7z", File.ReadAllBytes(Path.Combine(SevenZipFixtures, "files.7z")));

        Assert.Equal(["neutrino/neutrino.elf", "neutrino/modules/a.irx", "neutrino/version.txt", "neutrino/empty.txt"], files.Select(file => file.Path));
    }

    [Theory]
    [InlineData("../evil.elf")]
    [InlineData("app/../../evil.elf")]
    [InlineData("/etc/evil.elf")]
    [InlineData("C:/evil.elf")]
    [InlineData("app/./evil.elf")]
    public void AZipWhosePathWouldLeaveItsFolderIsRefused(string path)
    {
        var zip = AppFixtures.Zip(("app/BOOT.ELF", AppFixtures.Elf(100, 1)), (path, [1]));

        var error = Assert.Throws<AppArchiveException>(() => AppArchives.Open("app.zip", zip));

        Assert.Contains(path.Replace('\\', '/'), error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoFilesOfOneNameInAZipAreRefused()
    {
        var zip = AppFixtures.Zip(("app/BOOT.ELF", [1]), ("app/boot.elf", [2]));

        Assert.Throws<AppArchiveException>(() => AppArchives.Open("app.zip", zip));
    }

    [Fact]
    public void AZipThatUnpacksToAnAbsurdSizeIsRefusedBeforeItIsUnpacked()
    {
        // 70 MB of zeros packs into a few dozen KB.
        var zip = AppFixtures.Zip(("app/BOOT.ELF", [1]), ("app/big.bin", new byte[70 << 20]));

        var error = Assert.Throws<AppArchiveException>(() => AppArchives.Open("app.zip", zip));

        Assert.Contains("64 MB", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AZipWithMoreFilesThanAnAppHasIsRefused()
    {
        var zip = AppFixtures.Zip([.. Enumerable.Range(0, AppArchives.MaxFiles + 1).Select(n => ("app/f" + n + ".txt", new byte[] { 1 }))]);

        Assert.Throws<AppArchiveException>(() => AppArchives.Open("app.zip", zip));
    }

    [Theory]
    [InlineData("app.zip")]
    [InlineData("app.7z")]
    [InlineData("app.rar")]
    public void ADamagedArchiveOrAKindLoadoutDoesntUnpackCantBeOpened(string name)
    {
        var bytes = Encoding.ASCII.GetBytes("Rar!\u001a\u0007\u0000 not an archive Loadout unpacks");

        Assert.Throws<AppArchiveException>(() => AppArchives.Open(name, bytes));
    }

    [Fact]
    public void A7zMadeWithAFilterLoadoutDoesntUnpackCantBeOpened()
    {
        var error = Assert.Throws<AppArchiveException>(() => AppArchives.Open("bcj.7z", File.ReadAllBytes(Path.Combine(SevenZipFixtures, "bcj.7z"))));

        Assert.IsType<NotSupportedException>(error.InnerException);
    }

    [Fact]
    public void AnEncryptedZipCantBeOpened()
    {
        // A zip entry with the encryption flag (bit 0 of the general purpose flags) set.
        var zip = AppFixtures.Zip(("app/BOOT.ELF", AppFixtures.Elf(100, 1)));
        var local = BitConverter.ToInt32(zip, 0) == 0x04034b50 ? 0 : throw new InvalidOperationException();
        zip[local + 6] |= 1;
        var central = FindSignature(zip, 0x02014b50);
        zip[central + 8] |= 1;

        Assert.Throws<AppArchiveException>(() => AppArchives.Open("app.zip", zip));
    }

    private static int FindSignature(byte[] bytes, int signature)
    {
        for (var at = 0; at <= bytes.Length - 4; at++)
        {
            if (BitConverter.ToInt32(bytes, at) == signature)
            {
                return at;
            }
        }

        throw new InvalidOperationException("No such signature.");
    }
}
