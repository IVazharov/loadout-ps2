using System.Text.RegularExpressions;
using Loadout.Fakes;
using Loadout.Persistence;

namespace Loadout.Files;

/// <summary>Settings' "Files from the PS2" (<see cref="FilesFolder"/>), and that everything goes by it.</summary>
public sealed partial class FilesFolderTests : IDisposable
{
    // Who may name the default: the settings themselves, and the row, which keeps none for it.
    private static readonly string[] MayNameIt = ["/Persistence/AppSettingsStore.cs", "/Files/FilesFolder.cs"];

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-filesfolder-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    [Fact]
    public void TheNoteSaysWhereOlderCopiesStay()
    {
        Assert.Equal("Loadout copies what it deletes or replaces on the PS2 here first. It never deletes these copies itself.", FilesFolder.Tip);
        Assert.Equal(string.Empty, FilesFolder.Note(null));
        Assert.Equal(@"Older copies stay in D:\Old, and Loadout still finds them there.", FilesFolder.Note(@"D:\Old"));
    }

    [Fact]
    public void AChangeMovesNothingAndNamesTheOldFolderWhereItHoldsSomething()
    {
        var (old, chosen) = (Path.Combine(_root, "old"), Path.Combine(_root, "new"));
        Directory.CreateDirectory(chosen);

        // The same folder, in other words.
        Assert.Null(FilesFolder.Change(chosen, chosen.ToUpperInvariant() + "\\"));

        // Nothing was ever kept, or the folder is empty: there is nothing to tell of it.
        Assert.Equal((chosen, chosen, null), FilesFolder.Change(old, chosen + "\\"));
        Directory.CreateDirectory(old);
        Assert.Equal((chosen, chosen, null), FilesFolder.Change(old, chosen));

        var copy = Path.Combine(Directory.CreateDirectory(Path.Combine(old, "Deleted")).FullName, "a.txt");
        File.WriteAllText(copy, "x");
        Assert.Equal((chosen, chosen, old), FilesFolder.Change(old, chosen));
        Assert.True(File.Exists(copy));
        Assert.Empty(Directory.EnumerateFileSystemEntries(chosen));

        // On a drive that is out nobody can tell what is in it, so it is named, though Windows says "no such folder" there too.
        var drives = DriveInfo.GetDrives().Select(drive => drive.Name).ToList();
        var letter = Enumerable.Range('D', 23).Select(each => (char)each + @":\").First(root => !drives.Contains(root));
        Assert.Equal((chosen, chosen, letter + "Old"), FilesFolder.Change(letter + "Old", chosen));

        // The default is kept as none, so it follows Documents.
        Assert.Equal((AppSettings.DefaultFilesFolder, null, old), FilesFolder.Change(old, AppSettings.DefaultFilesFolder));
    }

    // Found out as it is chosen, not at the first delete.
    [Fact]
    public void AFolderThatTakesNoFileIsRefusedInWords()
    {
        Assert.Null(FilesFolder.WhyNot(_root));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_root));
        var file = Path.Combine(_root, "file");
        File.WriteAllText(file, "x");
        Assert.EndsWith(".", FilesFolder.WhyNot(file), StringComparison.Ordinal);
        Assert.Contains("files backups folder", FilesFolder.WhyNot(Path.Combine(_root, "gone")), StringComparison.Ordinal);
    }

    // Two tests once wrote into Documents, as one of the users of this folder went by a fixed path.
    [Fact]
    public void NothingElseGoesByAFixedFolder()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root!.FullName, "Loadout.slnx")))
        {
            root = root.Parent;
        }

        var found = Directory.EnumerateFiles(Path.Combine(root.FullName, "src"), "*.cs", SearchOption.AllDirectories)
            .Select(file => file.Replace('\\', '/'))
            .Where(file => !file.Contains("/obj/", StringComparison.Ordinal) && !file.Contains("/bin/", StringComparison.Ordinal) && !MayNameIt.Any(name => file.EndsWith(name, StringComparison.Ordinal)))
            .SelectMany(file => File.ReadLines(file).Where(line => Fixed().IsMatch(Comment().Replace(line, string.Empty))).Select(line => Path.GetFileName(file) + ": " + line.Trim()))
            .ToList();
        Assert.Empty(found);
    }

    // The default by its names, or a folder of it by its own.
    [GeneratedRegex("""DefaultRoot|DefaultFilesFolder|"[^"]*PS2 Files""")]
    private static partial Regex Fixed();

    [GeneratedRegex("//.*")]
    private static partial Regex Comment();
}
