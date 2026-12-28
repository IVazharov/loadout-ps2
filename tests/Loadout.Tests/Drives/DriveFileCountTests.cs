using System.Diagnostics;
using Loadout.Drives;

namespace Loadout.Tests.Drives;

/// <summary>The files the question before an erase counts: never "no files" of a drive that has some, or that can't be looked through.</summary>
public sealed class DriveFileCountTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("loadout-count-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    [Fact]
    public void HiddenAndSystemFoldersCountWithTheirFiles()
    {
        Assert.Equal(0, DriveFileCount.Of(_root));

        // As malware leaves a person's folders on a USB stick.
        Write("Photos/2019/a.jpg");
        Write("Photos/b.jpg");
        var photos = new DirectoryInfo(Path.Combine(_root, "Photos"));
        photos.Attributes |= FileAttributes.Hidden | FileAttributes.System;
        Write("c.txt");
        File.SetAttributes(Path.Combine(_root, "c.txt"), FileAttributes.Hidden | FileAttributes.System);
        Directory.CreateDirectory(Path.Combine(_root, "Empty"));

        Assert.Equal(3, DriveFileCount.Of(_root));
        photos.Attributes = FileAttributes.Directory;
    }

    [Fact]
    public void OnlyWindowsOwnFoldersAtTheRootAreLeftOut()
    {
        Write("System Volume Information/IndexerVolumeGuid");
        Write("$Recycle.Bin/S-1-5/x.txt");
        Assert.Equal(0, DriveFileCount.Of(_root));

        Write("Backup/System Volume Information/x");
        Write("Backup/$RECYCLE.BIN/y");
        Assert.Equal(2, DriveFileCount.Of(_root));
    }

    // What Install leaves out of a drive dropped on it or picked with Add folder…: the games in its Recycle Bin were deleted.
    [Theory]
    [InlineData("E:\\$RECYCLE.BIN", true)]
    [InlineData("E:\\$Recycle.Bin", true)]
    [InlineData("E:\\System Volume Information", true)]
    [InlineData("E:\\Games", false)]
    [InlineData("E:\\Games\\$RECYCLE.BIN", false)]
    [InlineData("E:\\", false)]
    [InlineData(@"\\nas\share\$RECYCLE.BIN", true)]
    [InlineData(@"\\nas\share\Old\$RECYCLE.BIN", false)]
    public void WindowsOwnFoldersAreThoseAtADrivesRoot(string folder, bool own) => Assert.Equal(own, DriveFileCount.IsWindowsOwn(folder));

    [Fact]
    public void ALinksFilesAreNotTheDrives()
    {
        var elsewhere = Directory.CreateTempSubdirectory("loadout-elsewhere-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(elsewhere, "x.txt"), "x");
            Write("mine.txt");
            var link = Path.Combine(_root, "link");
            Run(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c", "mklink", "/J", link, elsewhere);
            Assert.True(File.Exists(Path.Combine(link, "x.txt")));

            Assert.Equal(1, DriveFileCount.Of(_root));

            Directory.Delete(link);
        }
        finally
        {
            Directory.Delete(elsewhere, recursive: true);
        }
    }

    [Fact]
    public void AFolderThatCanNotBeOpenedLeavesTheCountUnknown()
    {
        Write("readable.txt");
        Write("Other PC/hers.txt");
        var folder = Path.Combine(_root, "Other PC");
        Icacls(folder, "/deny", "*S-1-1-0:(RD)");
        try
        {
            Assert.Null(DriveFileCount.Of(_root));
        }
        finally
        {
            Icacls(folder, "/remove:d", "*S-1-1-0");
        }

        Assert.Equal(2, DriveFileCount.Of(_root));
        Assert.Null(DriveFileCount.Of(Path.Combine(_root, "gone")));
    }

    private static void Icacls(string folder, params string[] change) => Run(Path.Combine(Environment.SystemDirectory, "icacls.exe"), [folder, .. change]);

    private static void Run(string program, params string[] arguments)
    {
        var start = new ProcessStartInfo(program) { CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        process.StandardOutput.ReadToEnd();
        Assert.True(process.WaitForExit(TimeSpan.FromSeconds(20)));
        Assert.Equal(0, process.ExitCode);
    }

    private void Write(string relative)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
    }
}
