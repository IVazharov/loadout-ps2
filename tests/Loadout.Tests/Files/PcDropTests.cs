using Loadout.Fakes;

namespace Loadout.Files;

/// <summary>What is dragged from this PC (<see cref="PcDrop"/>), and what a copy leaves out of it by name.</summary>
public sealed class PcDropTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("loadout-pcdrop-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    private string Put(string name)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllBytes(path, [1, 2, 3]);
        return path;
    }

    private string Folder(string name) => Directory.CreateDirectory(Path.Combine(_root, name)).FullName;

    [Fact]
    public void FilesAndFoldersAreToldApart()
    {
        var folder = Folder("folder.zip");
        Assert.Equal(PcDrag.Files, PcDrop.Of([Put("a.txt")], contents: false));
        Assert.Equal(PcDrag.Folders, PcDrop.Of([folder], contents: false));
        Assert.Equal(PcDrag.Files | PcDrag.Folders, PcDrop.Of([folder, Put("a.txt")], contents: true));

        // A program that writes the files only as they are dropped has none there yet: the copy says what it finds.
        Assert.Equal(PcDrag.Files, PcDrop.Of([Path.Combine(_root, "not yet.txt")], contents: false));
    }

    [Fact]
    public void WhatHasNoPathHereIsElsewhereAndTheRestIsNothingForThePs2()
    {
        Assert.Equal(PcDrag.Elsewhere, PcDrop.Of(null, contents: true));
        Assert.Equal(PcDrag.Elsewhere, PcDrop.Of([], contents: true));
        Assert.Equal(PcDrag.Other, PcDrop.Of(null, contents: false));
        Assert.Equal(PcDrag.Other, PcDrop.Of([], contents: false));
    }

    [Fact]
    public void ShortcutsAloneAndAWholeDriveSayWhatTheyAre()
    {
        var (link, page, drive) = (Put("Game.LNK"), Put("Site.url"), Path.GetPathRoot(_root)!);
        Assert.Equal(PcDrag.Shortcuts, PcDrop.Of([link, page], contents: false));
        Assert.Equal(PcDrag.Files, PcDrop.Of([link, Put("a.txt")], contents: false));
        Assert.Equal(PcDrag.Drive, PcDrop.Of([drive], contents: false));
        Assert.Equal(PcDrag.Drive, PcDrop.Of([link, drive], contents: false));

        // A folder with that name is a folder.
        Assert.Equal(PcDrag.Folders, PcDrop.Of([Folder("old.lnk")], contents: false));
    }

    // The pointer waits for this, also with files on a network drive that sleeps.
    [Fact]
    public void OfALongDragOnlyTheFirstAreLookedAtOnTheirDrive()
    {
        var files = Enumerable.Range(1, 20).Select(i => Path.Combine(_root, i + ".txt")).ToArray();
        var links = Enumerable.Range(1, 200).Select(i => Path.Combine(_root, i + ".lnk"));
        var folder = Folder("folder");
        Assert.Equal(PcDrag.Files, PcDrop.Of([.. files, folder], contents: false));
        Assert.Equal(PcDrag.Files | PcDrag.Folders, PcDrop.Of([.. files.Skip(1), folder], contents: false));

        // A file after many shortcuts is still there to copy.
        Assert.Equal(PcDrag.Files, PcDrop.Of([.. links, files[0]], contents: false));
    }

    // Beside other files they are left out by name, so nothing goes missing unsaid; in a folder they are files as any other.
    [Fact]
    public void AShortcutAmongFilesIsLeftOutByName()
    {
        var folder = Folder("CFG");
        File.WriteAllBytes(Path.Combine(folder, "in it.lnk"), [1]);
        var items = PcItems.Walk([Put("Game.lnk"), Put("a.txt"), folder], CancellationToken.None);
        Assert.Equal(["CFG", "a.txt", "in it.lnk"], items.Items.Select(item => item.Name).Order(StringComparer.Ordinal));
        Assert.Equal(new PcLeftOut(-1, "Game.lnk", "It is a shortcut. Copy the file it opens instead."), Assert.Single(items.LeftOut));
    }

    [Theory]
    [InlineData(PcDrag.Other, "only files and folders can be copied to the PS2.")]
    [InlineData(PcDrag.Elsewhere, "these files aren't in a folder on this PC. Copy or extract them to one first.")]
    [InlineData(PcDrag.Shortcuts, "these files are only shortcuts. Drop the files they open instead.")]
    [InlineData(PcDrag.Drive, "this is a whole drive or network share. Open it, then drop the files or folders you want.")]
    public void WhatCantBeCopiedSaysWhy(PcDrag dragged, string why) =>
        Assert.Equal(new DropAnswer(false, "Can't copy here: " + why), FolderPane.Without(NoFolder.ReadingPlaces).Drop(null, dragged, busy: false));
}
