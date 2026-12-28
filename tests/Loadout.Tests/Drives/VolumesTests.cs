using System.Runtime.InteropServices;
using Loadout.Core;

namespace Loadout.Drives;

/// <summary>What Windows says of a folder's place: only asked, nothing is mounted or written.</summary>
public sealed class VolumesTests
{
    [Theory]
    [InlineData(@"\\127.0.0.1\share\Documents", true)]
    [InlineData(@"\\?\UNC\127.0.0.1\share\Documents", true)]
    [InlineData(@"\\?\C:\Users", false)]
    [InlineData(@"\\.\C:\Users", false)]
    [InlineData(@"C:\Users", false)]
    [InlineData("Users", false)]
    [InlineData("", false)]
    public void AServersFolderIsKnownByItsPath(string folder, bool server) => Assert.Equal(server, Volumes.OnAServer(folder));

    [Fact]
    public void AFolderIsOnItsVolumeByWhicheverPathItIsReached()
    {
        // As a drive mounted in a folder: the path doesn't begin with the letter, and the volume is the same.
        var folder = Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\');
        var root = Path.GetPathRoot(folder)!;
        var name = new char[64];
        Assert.True(GetVolumeNameForVolumeMountPoint(root, name, name.Length), "Windows names no volume at " + root + ".");
        var volume = new string(name, 0, Array.IndexOf(name, '\0'));
        var byVolume = volume + folder[root.Length..];
        Assert.True(Directory.Exists(byVolume));

        Assert.True(Volumes.Same(byVolume, root));
        Assert.True(Volumes.Same(Path.Combine(byVolume, "not there", "at all"), root));
        Assert.True(Volumes.Same(folder, root));
        Assert.True(RunningJobs.IsOn(byVolume, root));

        // Another drive, a folder that is no volume's root, and a server's.
        Assert.False(Volumes.Same(byVolume, NoDrive()));
        Assert.False(Volumes.Same(Path.Combine(folder, "a"), folder + "\\"));
        Assert.False(Volumes.Same(@"\\127.0.0.1\loadout-no-such-share\a", root));
        Assert.False(RunningJobs.IsOn(byVolume, NoDrive()));
    }

    // A drive that says it is FAT32 is asked with an empty file: this PC's own takes the size, and nothing is left there.
    [Fact]
    public void ADriveIsTriedWithAnEmptyFileThatIsGoneAtOnce()
    {
        var folder = Directory.CreateTempSubdirectory("loadout-tests-").FullName;
        try
        {
            Assert.True(new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace > 1L << 33, "This PC's drive has too little room for this test.");
            Assert.True(Volumes.TakesOver4Gb(folder));
            Assert.True(Volumes.TakesOver4Gb(Path.Combine(folder, "not there", "at all")));
            Assert.Empty(Directory.GetFileSystemEntries(folder));
            Assert.Null(Volumes.TakesOver4Gb(NoDrive() + "Backups"));
            Assert.Null(Volumes.TakesOver4Gb(string.Empty));
        }
        finally
        {
            Fakes.TempDirectory.Delete(folder);
        }
    }

    // What Windows' drivers say of 4 GB: FAT32's and a full drive's say the same error, so the room tells them apart.
    [Theory]
    [InlineData(null, 0L, true)]
    [InlineData(0x70, 1L << 40, false)]
    [InlineData(0x70, 4_294_967_295L, null)]
    [InlineData(0xDF, 1L << 40, false)]
    [InlineData(0x57, 1L << 40, false)]
    [InlineData(0x70, null, null)]
    public void OnlyADriveWithTheRoomIsSaidToTurnTheSizeDown(int? error, long? free, bool? takes)
    {
        var lengths = new List<long>();
        void SetLength(long bytes)
        {
            lengths.Add(bytes);
            if (error is { } said)
            {
                throw said == 0x57 ? new ArgumentOutOfRangeException(nameof(bytes)) : new IOException("Said by Windows.", unchecked((int)0x80070000) | said);
            }
        }

        Assert.Equal(takes, Volumes.Takes(SetLength, () => free));
        Assert.Equal(takes is true ? [1L << 32, 0] : [1L << 32], lengths);
    }

    // A FAT32 drive holds no file over 4 GB by whichever path its folder is reached: by the path's first part Windows was asked of C: for a drive
    // mounted in a folder there.
    [Fact]
    public void AFoldersFileSystemIsThatOfItsVolumeByWhicheverPathItIsReached()
    {
        var folder = Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\');
        var root = Path.GetPathRoot(folder)!;
        var name = new char[64];
        Assert.True(GetVolumeNameForVolumeMountPoint(root, name, name.Length), "Windows names no volume at " + root + ".");
        var byVolume = new string(name, 0, Array.IndexOf(name, '\0')) + folder[root.Length..];

        var format = new DriveInfo(root).DriveFormat;
        Assert.Equal(format, Volumes.FileSystemOf(folder));
        Assert.Equal(format, Volumes.FileSystemOf(Path.Combine(folder, "not there", "at all")));
        Assert.Equal(format, Volumes.FileSystemOf(byVolume));
        Assert.Equal(format, Volumes.FileSystemOf(Path.Combine(byVolume, "not there", "at all")));
        Assert.Null(Volumes.FileSystemOf(NoDrive() + "Backups"));
        Assert.Null(Volumes.FileSystemOf(string.Empty));
    }

    // Samba, in most routers and network drives, says NTFS of a FAT32 stick too.
    [Theory]
    [InlineData("NTFS", false, "NTFS")]
    [InlineData("FAT32", false, "FAT32")]
    [InlineData("FAT32", true, "FAT32")]
    [InlineData("fat32", true, "fat32")]
    [InlineData("NTFS", true, null)]
    [InlineData(null, true, null)]
    [InlineData(null, false, null)]
    public void AServersWordForItsDriveIsBelievedOnlyWhereItSaysFat32(string? said, bool server, string? known) => Assert.Equal(known, Volumes.Known(said, server));

    [Fact]
    public void AFolderIsOnADriveByItsPathAlsoWhereWindowsKnowsNoSuchDrive()
    {
        // A drive being erased has no volume for a while.
        var root = NoDrive();
        Assert.True(RunningJobs.IsOn(root + "Saves", root));
        Assert.True(RunningJobs.IsOn(root, root));
        Assert.True(RunningJobs.IsOn(root.ToLowerInvariant() + "Saves", root));
        Assert.False(RunningJobs.IsOn(@"C:\" + root[..1] + "\\Saves", root));
    }

    // A letter this PC has no drive at.
    private static string NoDrive()
    {
        var taken = DriveInfo.GetDrives().Select(drive => drive.Name[0]).ToHashSet();
        return Enumerable.Range('F', 21).Select(letter => (char)letter).First(letter => !taken.Contains(letter)) + @":\";
    }

    [DllImport("kernel32.dll", EntryPoint = "GetVolumeNameForVolumeMountPointW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeNameForVolumeMountPoint(string mountPoint, [Out] char[] volume, int length);
}
