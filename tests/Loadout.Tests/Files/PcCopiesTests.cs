using System.Security.Cryptography;
using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Persistence;

namespace Loadout.Files;

/// <summary>The copies on this PC (<see cref="PcCopies"/>), each test in a folder of its own.</summary>
public sealed class PcCopiesTests : IDisposable
{
    private const string Ps2 = "c0ffee";
    private const string Day = "2026-12-22";

    private static readonly Place Opl = new(PlaceKind.Partition, "+OPL");

    // The USB stick in the PS2, and another of the same size.
    private static readonly PlaceMark Stick = new(0x5A3C1E07, 8_000_000_000);
    private static readonly PlaceMark Another = new(0x11112222, 8_000_000_000);

    private static readonly DateTime Year2004 = new(2004, 3, 2, 1, 0, 0, DateTimeKind.Utc);

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-copies-").FullName;
    private readonly FakeClock _clock = new();
    private string _files;

    public PcCopiesTests() => _files = Path.Combine(_root, "PS2 Files");

    private string Database => Path.Combine(_root, "data", "loadout.sqlite");

    public void Dispose()
    {
        if (File.Exists(Database))
        {
            File.SetAttributes(Database, FileAttributes.Normal);
        }

        TempDirectory.Delete(_root);
    }

    private PcCopies Copies(Func<FileStream, Stream>? through = null, Action<FileStream>? flush = null) =>
        new(() => _files, new FilesStore(Database), _clock) { Through = through ?? (file => file), FlushToDisk = flush ?? DiskFlush.ToDisk };

    private static byte[] Bytes(int length, int seed = 1)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    private static async Task<FileCopy> KeepAsync(PcCopies copies, PcCopyTarget target, string relative, byte[] bytes, DateTime? modified = null)
    {
        await using var file = copies.Add(target, relative, bytes.Length, modified);
        await file.WriteAsync(bytes.AsMemory(0, bytes.Length / 2));
        await file.WriteAsync(bytes.AsMemory(bytes.Length / 2));
        return await copies.KeepAsync(file);
    }

    // One file's copy, a target of its own.
    private static Task<FileCopy> KeepFileAsync(
        PcCopies copies, Place place, string inner, byte[] bytes, PcCopyKind kind = PcCopyKind.Replaced, string? key = Ps2, PcCopyTarget? with = null, PlaceMark? stick = null) =>
        KeepAsync(copies, copies.Start(kind, place, inner, folder: false, key, stick ?? (place == Place.Stick ? Stick : PlaceMark.None), with), string.Empty, bytes);

    // Every file and folder below the copies' folder, a folder with a \ at its end.
    private string[] OnDisk() => !Directory.Exists(_files) ? [] :
        [.. Directory.EnumerateFileSystemEntries(_files, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(_files, path) + (Directory.Exists(path) ? "\\" : string.Empty))
            .Order(StringComparer.Ordinal)];

    private string[] FilesOnDisk() => [.. OnDisk().Where(path => !path.EndsWith('\\'))];

    private string At(params string[] parts) => Path.Combine([_files, .. parts]);

    [Fact]
    public async Task AFilesCopyIsInTheDaysFolderByItsPlaceAndPath()
    {
        var copies = Copies();
        var bytes = Bytes(5000);
        var target = copies.Start(PcCopyKind.Deleted, Opl, "APPS/wLaunchELF/BOOT.ELF", folder: false, Ps2, PlaceMark.None);

        var copy = await KeepAsync(copies, target, string.Empty, bytes, Year2004);

        var file = At("Deleted", Day, "+OPL", "APPS", "wLaunchELF", "BOOT.ELF");
        Assert.Equal(file, copy.File);
        Assert.Equal(file, target.Path);
        Assert.Equal(Path.GetDirectoryName(file), target.Folder);
        Assert.Equal(bytes, File.ReadAllBytes(file));
        Assert.Equal(Year2004, File.GetLastWriteTimeUtc(file));
        Assert.Equal(
            (PcCopyKind.Deleted, "hdd0:+OPL/APPS/wLaunchELF/BOOT.ELF", Ps2, 5000L, Convert.ToHexStringLower(SHA256.HashData(bytes))),
            (copy.Kind, copy.Ps2Path, copy.ConsoleKey, copy.Size, copy.Sha256));
        Assert.Equal((Year2004, _clock.GetUtcNow(), target.Batch), (copy.Modified!.Value, copy.Copied, copy.Batch));
        Assert.Equal([copy], Copies().Versions("hdd0:+OPL/APPS/wLaunchELF/BOOT.ELF", Ps2, Stick));
        Assert.True(PcCopies.StillWhole(copy));
        Assert.Equal([Path.GetRelativePath(_files, file)], FilesOnDisk());
    }

    [Fact]
    public void EachPlaceHasItsFolder()
    {
        var copies = Copies();

        Assert.Equal(At("Deleted", Day, "USB stick", "APPS"), copies.FolderFor(PcCopyKind.Deleted, Place.Stick, "APPS/BOOT.ELF"));
        Assert.Equal(At("Replaced", Day, "Memory card 1"), copies.FolderFor(PcCopyKind.Replaced, Place.Card(0), "BOOT.ELF"));
        Assert.Equal(At("Deleted", Day, "Memory card 2", "OPL"), copies.FolderFor(PcCopyKind.Deleted, Place.Card(1), "OPL/a.cfg"));
        Assert.Equal(At("Deleted", Day), copies.FolderFor(PcCopyKind.Deleted, Opl, string.Empty));
        Assert.Equal(At("Deleted", Day, "a_b", "_AUX", "x[1]"), copies.FolderFor(PcCopyKind.Deleted, new(PlaceKind.Partition, "a:b"), "AUX/x%5B1%5D/f"));
        // Asking makes nothing.
        Assert.False(Directory.Exists(_files));
    }

    [Theory]
    [InlineData("a\\..\\..\\b")]
    [InlineData("C:\\Windows")]
    [InlineData("...x")]
    public async Task NoPartitionsNameLeavesTheCopiesFolder(string name)
    {
        var copy = await KeepFileAsync(Copies(), new(PlaceKind.Partition, name), "f.bin", Bytes(3));

        Assert.Equal(At("Replaced", Day), Path.GetDirectoryName(Path.GetDirectoryName(copy.File)));
    }

    [Fact]
    public async Task AnItemAlreadyThereThatDayGetsANumberOnItsOwnName()
    {
        var copies = Copies();
        var first = await KeepFileAsync(copies, Opl, "APPS/BOOT.ELF", Bytes(10, 1));
        var second = await KeepFileAsync(copies, Opl, "APPS/BOOT.ELF", Bytes(10, 2));
        _clock.Advance(TimeSpan.FromSeconds(1));
        var third = await KeepFileAsync(Copies(), Opl, "APPS/BOOT.ELF", Bytes(10, 3));

        var folder = Path.GetDirectoryName(first.File)!;
        Assert.Equal(["BOOT.ELF", "BOOT (2).ELF", "BOOT (3).ELF"], new[] { first, second, third }.Select(copy => Path.GetFileName(copy.File)));
        Assert.All([second, third], copy => Assert.Equal(folder, Path.GetDirectoryName(copy.File)));
        Assert.Equal(Bytes(10, 1), File.ReadAllBytes(first.File));
        // Newest first; of two of one moment, the one made later.
        Assert.Equal([third, second, first], copies.Versions("hdd0:+OPL/APPS/BOOT.ELF", Ps2, Stick));

        // A folder, twice the same day, is never merged.
        var one = copies.Start(PcCopyKind.Deleted, Opl, "CFG.d", folder: true, Ps2, PlaceMark.None);
        await KeepAsync(copies, one, "a.cfg", Bytes(4));
        var two = copies.Start(PcCopyKind.Deleted, Opl, "CFG.d", folder: true, Ps2, PlaceMark.None);
        await KeepAsync(copies, two, "a.cfg", Bytes(4));
        Assert.Equal((At("Deleted", Day, "+OPL", "CFG.d"), At("Deleted", Day, "+OPL", "CFG (2).d")), (one.Path, two.Path));
        Assert.Equal((one.Folder, "a.cfg"), (two.Folder, Path.GetFileName(Directory.GetFiles(two.Path!).Single())));

        // The next day begins anew.
        _clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(At("Replaced", "2026-12-23", "+OPL", "APPS", "BOOT.ELF"), (await KeepFileAsync(copies, Opl, "APPS/BOOT.ELF", Bytes(10, 4))).File);
    }

    [Fact]
    public async Task AFileThatTookTheNameWhileTheCopyRanStays()
    {
        var copies = Copies();
        var target = copies.Start(PcCopyKind.Replaced, Opl, "BOOT.ELF", folder: false, Ps2, PlaceMark.None);
        await using var file = copies.Add(target, string.Empty, 3, null);
        await file.WriteAsync(Bytes(3));
        var mine = At("Replaced", Day, "+OPL", "BOOT.ELF");
        File.WriteAllText(mine, "the user's own");

        var copy = await copies.KeepAsync(file);

        Assert.Equal("the user's own", File.ReadAllText(mine));
        Assert.Equal("BOOT (2).ELF", Path.GetFileName(copy.File));
        Assert.Equal(Bytes(3), File.ReadAllBytes(copy.File));

        // And the same inside a folder's copy.
        var folder = copies.Start(PcCopyKind.Deleted, Opl, "CFG", folder: true, Ps2, PlaceMark.None);
        await using var inside = copies.Add(folder, "a.cfg", 3, null);
        await inside.WriteAsync(Bytes(3));
        File.WriteAllText(Path.Combine(folder.Path!, "a.cfg"), "the user's own");
        Assert.Equal("a (2).cfg", Path.GetFileName((await copies.KeepAsync(inside)).File));
        copies.Drop(folder);
        Assert.Equal("the user's own", File.ReadAllText(Path.Combine(folder.Path!, "a.cfg")));
    }

    [Fact]
    public async Task NamesThatAreOneForWindowsStayApart()
    {
        var copies = Copies();
        var lower = await KeepFileAsync(copies, Opl, "boot.elf", Bytes(5, 1));
        var upper = await KeepFileAsync(copies, Opl, "BOOT.ELF", Bytes(5, 2));
        Assert.Equal(("boot.elf", "BOOT (2).ELF"), (Path.GetFileName(lower.File), Path.GetFileName(upper.File)));
        // On the hard disk they are two files, and one's copy is never offered for the other.
        Assert.Equal([lower], copies.Versions("hdd0:+OPL/boot.elf", Ps2, Stick));
        Assert.Equal([upper], copies.Versions("hdd0:+OPL/BOOT.ELF", Ps2, Stick));

        // Two folders inside a folder's copy, and each one's files in its own.
        var target = copies.Start(PcCopyKind.Deleted, Opl, "All", folder: true, Ps2, PlaceMark.None);
        await KeepAsync(copies, target, "Save/x", Bytes(5, 1));
        await KeepAsync(copies, target, "SAVE/x", Bytes(5, 2));
        await KeepAsync(copies, target, "Save/y", Bytes(5, 3));
        await KeepAsync(copies, target, "SAVE/y", Bytes(5, 4));
        Assert.Equal(
            ["SAVE (2)\\x", "SAVE (2)\\y", "Save\\x", "Save\\y"],
            Directory.GetFiles(target.Path!, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(target.Path!, file)).Order(StringComparer.Ordinal));
        Assert.Equal(Bytes(5, 4), File.ReadAllBytes(Path.Combine(target.Path!, "SAVE (2)", "y")));

        // Names Windows keeps for itself, or drops the end of.
        Assert.Equal("_AUX", Path.GetFileName((await KeepFileAsync(copies, Opl, "AUX", Bytes(5))).File));
        Assert.Equal("_x", Path.GetFileName((await KeepFileAsync(copies, Place.Card(0), "x.", Bytes(5))).File));
    }

    [Fact]
    public async Task OnTheStickAPathInAnotherCaseIsTheSameFile()
    {
        var copies = Copies();
        var copy = await KeepFileAsync(copies, Place.Stick, "Apps/%E9t.elf", Bytes(5));

        Assert.Equal([copy], copies.Versions("mass0:/APPS/%C9T.ELF", Ps2, Stick));
        Assert.Equal([copy], copies.Versions("mass0:/Apps/%E9t.elf", Ps2, Stick));
        Assert.Empty(copies.Versions("mass0:/Apps", Ps2, Stick));
        Assert.Empty(copies.Versions("mc0:/Apps/%E9t.elf", Ps2, Stick));
        Assert.Empty(copies.Versions("not a path", Ps2, Stick));

        // A name written with an escape it doesn't need is the same name.
        var all = copies.Start(PcCopyKind.Deleted, Opl, "ART", folder: true, Ps2, PlaceMark.None);
        var escaped = await KeepAsync(copies, all, "%41.png", Bytes(5));
        Assert.Equal("hdd0:+OPL/ART/A.png", escaped.Ps2Path);
        Assert.Equal([escaped], copies.Versions("hdd0:+OPL/ART/A.png", Ps2, Stick));
        Assert.Equal([escaped], copies.Versions("hdd0:+OPL/%41RT/A.png", Ps2, Stick));

        // In a folder's copy too: a folder named again in another case is that folder.
        var target = copies.Start(PcCopyKind.Deleted, Place.Stick, "CFG", folder: true, Ps2, Stick);
        copies.AddFolder(target, "sub");
        await KeepAsync(copies, target, "SUB/x", Bytes(5));
        Assert.Equal([target.Path + "\\sub"], Directory.GetDirectories(target.Path!));
    }

    [Fact]
    public async Task AFileInTheWayOfAFolderStays()
    {
        var copies = Copies();
        var file = await KeepFileAsync(copies, Opl, "APPS", Bytes(5));

        var below = await KeepFileAsync(copies, Opl, "APPS/BOOT.ELF", Bytes(6));

        Assert.Equal(At("Replaced", Day, "+OPL", "APPS (2)", "BOOT.ELF"), below.File);
        Assert.Equal(Path.GetDirectoryName(below.File), copies.FolderFor(PcCopyKind.Replaced, Opl, "APPS/BOOT.ELF"));
        Assert.True(PcCopies.StillWhole(file));
    }

    [Fact]
    public async Task APathLongerThanWindowsUsuallyTakesIsKept()
    {
        var copies = Copies();
        var inner = string.Join('/', Enumerable.Repeat(new string('d', 55), 4)) + "/boot.elf";
        var copy = await KeepFileAsync(copies, Place.Stick, inner, Bytes(5));
        Assert.True(copy.File.Length > 260);
        Assert.Equal([copy], copies.Versions("mass0:/" + inner, Ps2, Stick));
        Assert.True(PcCopies.StillWhole(copy));

        var target = copies.Start(PcCopyKind.Deleted, Place.Stick, inner[..inner.LastIndexOf('/')], folder: true, Ps2, Stick);
        await KeepAsync(copies, target, "boot.elf", Bytes(5));
        copies.Drop(target);
        Assert.False(Directory.Exists(target.Path));
    }

    [Fact]
    public async Task AnEmptyFolderIsKeptAndTheBatchNamesWhatThisPcRenamed()
    {
        var copies = Copies();
        var target = copies.Start(PcCopyKind.Deleted, Place.Card(0), "Stuff", folder: true, Ps2, PlaceMark.None);
        copies.AddFolder(target, "AUX/empty.");
        var inside = await KeepAsync(copies, target, "AUX/con.txt", Bytes(5));
        var file = await KeepFileAsync(copies, Place.Card(0), "b.elf", Bytes(6), PcCopyKind.Deleted, with: target);
        await KeepFileAsync(copies, Place.Card(0), "other.elf", Bytes(6), PcCopyKind.Deleted);

        Assert.True(Directory.Exists(At("Deleted", Day, "Memory card 1", "Stuff", "_AUX", "_empty")));
        var batch = Copies().Batch(target.Batch)!;
        Assert.Equal((target.Batch, PcCopyKind.Deleted, Ps2), (batch.Id, batch.Kind, batch.ConsoleKey));
        Assert.Equal([new PcCopyItem("mc0:/Stuff", true), new PcCopyItem("mc0:/b.elf", false)], batch.Items);
        Assert.Equal(["mc0:/Stuff", "mc0:/Stuff/AUX", "mc0:/Stuff/AUX/empty."], batch.Folders);
        Assert.Equal([inside, file], batch.Files);
        Assert.Null(copies.Batch("none such"));

        // A folder with nothing in it is a batch of its own.
        var empty = copies.Start(PcCopyKind.Deleted, Opl, "Empty", folder: true, Ps2, PlaceMark.None);
        Assert.Equal(["hdd0:+OPL/Empty"], copies.Batch(empty.Batch)!.Folders);
        Assert.True(Directory.Exists(empty.Path));
    }

    [Fact]
    public async Task APartitionsCopyIsAFolderByItsName()
    {
        var copies = Copies();
        var opl2 = new Place(PlaceKind.Partition, "+OPL2");
        var first = copies.Start(PcCopyKind.Deleted, opl2, string.Empty, folder: true, Ps2, PlaceMark.None);
        var copy = await KeepAsync(copies, first, "CFG/a.cfg", Bytes(5));
        Assert.Equal((At("Deleted", Day, "+OPL2", "CFG", "a.cfg"), "hdd0:+OPL2/CFG/a.cfg"), (copy.File, copy.Ps2Path));

        var second = copies.Start(PcCopyKind.Deleted, opl2, string.Empty, folder: true, Ps2, PlaceMark.None);
        Assert.Equal(At("Deleted", Day, "+OPL2 (2)"), second.Path);
    }

    [Theory]
    [InlineData(99)]
    [InlineData(101)]
    public async Task ACopyThatIsntAsLongAsListedIsNone(int written)
    {
        var copies = Copies();
        var target = copies.Start(PcCopyKind.Deleted, Opl, "APPS/BOOT.ELF", folder: false, Ps2, PlaceMark.None);
        await using var file = copies.Add(target, string.Empty, 100, null);
        await file.WriteAsync(Bytes(written));

        var failed = await Assert.ThrowsAsync<PcCopyException>(() => copies.KeepAsync(file));

        Assert.Equal(At("Deleted", Day, "+OPL", "APPS", "BOOT.ELF"), failed.Path);
        Assert.DoesNotContain(BackupFiles.Partial, failed.Message, StringComparison.Ordinal);
        Assert.Empty(FilesOnDisk());
        Assert.Empty(copies.Versions("hdd0:+OPL/APPS/BOOT.ELF", Ps2, Stick));
        await Assert.ThrowsAsync<InvalidOperationException>(() => copies.KeepAsync(file));
    }

    [Fact]
    public async Task WhileItIsWrittenACopyHasAnUnfinishedNameAndNobodyElseChangesIt()
    {
        var copies = Copies();
        var target = copies.Start(PcCopyKind.Deleted, Opl, "BOOT.ELF", folder: false, Ps2, PlaceMark.None);
        var file = copies.Add(target, string.Empty, 100, null);
        await file.WriteAsync(Bytes(50));

        Assert.EndsWith(BackupFiles.Partial, Assert.Single(FilesOnDisk()), StringComparison.Ordinal);
        Assert.Null(target.Path);
        Assert.Empty(copies.Versions("hdd0:+OPL/BOOT.ELF", Ps2, Stick));
        var partial = At(FilesOnDisk()[0]);
        Assert.Throws<IOException>(() => new FileStream(partial, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete).Dispose());

        // A cancel: the half copy goes.
        await file.DisposeAsync();
        Assert.Empty(FilesOnDisk());
        await Assert.ThrowsAsync<InvalidOperationException>(() => copies.KeepAsync(file));
        copies.Drop(target);
        Assert.Empty(OnDisk());
        // The files backups folder itself is no part of the item.
        Assert.True(Directory.Exists(_files));
    }

    [Fact]
    public async Task ACopyIsOnTheDiskBeforeItHasItsNameAndItsNameAndDateBeforeItIsRecorded()
    {
        List<(long Length, bool Unfinished, bool Dated, bool Recorded)> flushes = [];
        PcCopies copies = null!;
        copies = Copies(flush: file => flushes.Add((
            file.Length,
            FilesOnDisk().Single().EndsWith(BackupFiles.Partial, StringComparison.Ordinal),
            File.GetLastWriteTimeUtc(file.SafeFileHandle) == Year2004,
            copies.Versions("hdd0:+OPL/BOOT.ELF", Ps2, Stick).Count > 0)));

        await KeepAsync(copies, copies.Start(PcCopyKind.Deleted, Opl, "BOOT.ELF", folder: false, Ps2, PlaceMark.None), string.Empty, Bytes(100), Year2004);

        Assert.Equal([(100, true, false, false), (100, false, true, false)], flushes);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ACopyWhoseFlushFailsIsNone(int which)
    {
        var count = 0;
        var copies = Copies(flush: _ =>
        {
            if (++count == which)
            {
                throw new IOException("The device is not ready.", unchecked((int)0x80070015));
            }
        });

        var failed = await Assert.ThrowsAsync<PcCopyException>(() => KeepFileAsync(copies, Opl, "BOOT.ELF", Bytes(100)));

        Assert.Equal("The drive the files backups folder is on isn't there any more. Choose another folder in Settings.", failed.Message);
        Assert.Empty(FilesOnDisk());
        Assert.Empty(copies.Versions("hdd0:+OPL/BOOT.ELF", Ps2, Stick));
    }

    [Fact]
    public async Task AFullDiskIsSaidAndNothingOfTheCopyIsLeft()
    {
        var copies = Copies(through: file => new FullAt(file, 60));
        var target = copies.Start(PcCopyKind.Deleted, Opl, "BOOT.ELF", folder: false, Ps2, PlaceMark.None);
        await using var file = copies.Add(target, string.Empty, 100, null);
        await file.WriteAsync(Bytes(50));

        var failed = await Assert.ThrowsAsync<PcCopyException>(async () => await file.WriteAsync(Bytes(50)));

        Assert.True(failed.DiskFull);
        Assert.Equal("This PC's drive " + Path.GetPathRoot(_root)!.TrimEnd('\\') + " is full.", failed.Message);
        Assert.Equal(At("Deleted", Day, "+OPL", "BOOT.ELF"), failed.Path);
        await Assert.ThrowsAsync<PcCopyException>(() => copies.KeepAsync(file));
        Assert.Empty(FilesOnDisk());
        copies.Drop(target);
        Assert.Empty(OnDisk());
    }

    [Fact]
    public async Task BytesThatDidntReachTheFileAreMissed()
    {
        // A stream that takes all and says nothing.
        var copies = Copies(through: file => new FullAt(file, 50) { Silent = true });
        var target = copies.Start(PcCopyKind.Deleted, Opl, "BOOT.ELF", folder: false, Ps2, PlaceMark.None);
        await using var file = copies.Add(target, string.Empty, 100, null);
        await file.WriteAsync(Bytes(50));
        await file.WriteAsync(Bytes(50));

        var failed = await Assert.ThrowsAsync<PcCopyException>(() => copies.KeepAsync(file));

        Assert.Equal("The copy on this PC isn't whole: it has 50 of 100 bytes.", failed.Message);
        Assert.Empty(FilesOnDisk());
    }

    [Fact]
    public async Task AWriteThatFailedIsNeverMadeGoodByALaterOne()
    {
        var copies = Copies(through: file => new FullAt(file, 60) { Once = true });
        var target = copies.Start(PcCopyKind.Deleted, Opl, "BOOT.ELF", folder: false, Ps2, PlaceMark.None);
        await using var file = copies.Add(target, string.Empty, 100, null);
        await file.WriteAsync(Bytes(50));
        await Assert.ThrowsAsync<PcCopyException>(async () => await file.WriteAsync(Bytes(50)));

        await Assert.ThrowsAsync<PcCopyException>(async () => await file.WriteAsync(Bytes(50)));
        await Assert.ThrowsAsync<PcCopyException>(() => copies.KeepAsync(file));
        Assert.Empty(FilesOnDisk());
    }

    [Fact]
    public async Task AFolderThatCantBeWrittenToFailsWithPlainWords()
    {
        // A drive that isn't in.
        _files = Path.Combine(MissingDrive(), "PS2 Files");
        var gone = await Assert.ThrowsAsync<PcCopyException>(() => KeepFileAsync(Copies(), Opl, "BOOT.ELF", Bytes(5)));
        Assert.Equal("The files backups folder isn't there any more.", gone.Message);
        Assert.StartsWith(_files, gone.Path, StringComparison.Ordinal);
        Assert.Throws<PcCopyException>(() => Copies().Start(PcCopyKind.Deleted, Opl, "CFG", folder: true, Ps2, PlaceMark.None));

        // A file where the folder should be.
        _files = Path.Combine(_root, "in the way");
        File.WriteAllText(_files, "mine");
        await Assert.ThrowsAsync<PcCopyException>(() => KeepFileAsync(Copies(), Opl, "BOOT.ELF", Bytes(5)));
        Assert.Equal("mine", File.ReadAllText(_files));

        // Not a full path.
        _files = "PS2 Files";
        await Assert.ThrowsAsync<PcCopyException>(() => KeepFileAsync(Copies(), Opl, "BOOT.ELF", Bytes(5)));
        Assert.False(Directory.Exists("PS2 Files"));
    }

    [Theory]
    [InlineData("Deleted")]
    [InlineData(Day)]
    public async Task AFileWhereAFolderOfTheCopiesShouldBeIsSaid(string name)
    {
        var file = name == Day ? At("Deleted", Day) : At(name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "mine");

        var failed = await Assert.ThrowsAsync<PcCopyException>(() => KeepFileAsync(Copies(), Opl, "BOOT.ELF", Bytes(5), PcCopyKind.Deleted));
        var folder = Assert.Throws<PcCopyException>(() => Copies().Start(PcCopyKind.Deleted, Opl, "CFG", folder: true, Ps2, PlaceMark.None));

        Assert.Equal($"There is a file called \"{name}\" in the files backups folder, where Loadout needs a folder.", failed.Message);
        Assert.Equal((file, failed.Message, file), (failed.Path, folder.Message, folder.Path));
        Assert.Equal("mine", File.ReadAllText(file));
    }

    [Fact]
    public async Task AFolderWindowsDoesntLetLoadoutWriteToFailsWithPlainWords()
    {
        var copies = Copies(flush: _ => throw new UnauthorizedAccessException("Access to the path is denied."));

        var denied = await Assert.ThrowsAsync<PcCopyException>(() => KeepFileAsync(copies, Opl, "BOOT.ELF", Bytes(5)));

        Assert.Equal("Windows doesn't let Loadout change the files backups folder: its permissions may not allow it.", denied.Message);
        Assert.Empty(FilesOnDisk());
    }

    [Fact]
    public async Task AFolderTakenAwayInTheMiddleFails()
    {
        var copies = Copies();
        var target = copies.Start(PcCopyKind.Deleted, Opl, "CFG", folder: true, Ps2, PlaceMark.None);
        Directory.Delete(_files, recursive: true);

        var failed = await Assert.ThrowsAsync<PcCopyException>(() => KeepAsync(copies, target, "a.cfg", Bytes(5)));

        Assert.Equal("The files backups folder isn't there any more.", failed.Message);
        Assert.Empty(OnDisk());
        copies.Drop(target);
    }

    [Fact]
    public async Task ACopyEditedOrDeletedByTheUserIsNoVersion()
    {
        var copies = Copies();
        var kept = await KeepFileAsync(copies, Opl, "BOOT.ELF", Bytes(10, 1));
        var longer = await KeepFileAsync(copies, Opl, "BOOT.ELF", Bytes(10, 2));
        var deleted = await KeepFileAsync(copies, Opl, "BOOT.ELF", Bytes(10, 3));
        var sameSize = await KeepFileAsync(copies, Opl, "BOOT.ELF", Bytes(10, 4));
        File.AppendAllText(longer.File, "more");
        File.Delete(deleted.File);
        File.WriteAllBytes(sameSize.File, Bytes(10, 5));

        // The sizes tell most without a read; the hash tells the rest, before one is used.
        Assert.Equal([sameSize, kept], copies.Versions("hdd0:+OPL/BOOT.ELF", Ps2, Stick));
        Assert.Equal([true, false, false, false], new[] { kept, longer, deleted, sameSize }.Select(PcCopies.StillWhole));
    }

    [Fact]
    public async Task ANewCopyUnderAFreedNameIsntTheOlderCopysRecord()
    {
        var copies = Copies();
        var first = await KeepFileAsync(copies, Opl, "BOOT.ELF", Bytes(10, 1));
        File.Delete(first.File);
        var second = await KeepFileAsync(copies, Opl, "BOOT.ELF", Bytes(10, 2));

        Assert.Equal(first.File, second.File);
        Assert.Equal([second], copies.Versions("hdd0:+OPL/BOOT.ELF", Ps2, Stick));
    }

    [Fact]
    public async Task AnotherPs2sCopiesArentOffered()
    {
        var copies = Copies();
        var mine = await KeepFileAsync(copies, Opl, "BOOT.ELF", Bytes(10, 1));
        await KeepFileAsync(copies, Opl, "BOOT.ELF", Bytes(10, 2), key: "beef");
        await KeepFileAsync(copies, Opl, "BOOT.ELF", Bytes(10, 3), key: null);

        Assert.Equal([mine], copies.Versions("hdd0:+OPL/BOOT.ELF", Ps2, Stick));
        // A PS2 that gives no ID can't be told from another.
        Assert.Empty(copies.Versions("hdd0:+OPL/BOOT.ELF", null, Stick));
    }

    [Fact]
    public async Task AnotherUsbSticksCopiesArentOffered()
    {
        var copies = Copies();
        var mine = await KeepFileAsync(copies, Place.Stick, "BOOT/BOOT.ELF", Bytes(10, 1));
        var other = await KeepFileAsync(copies, Place.Stick, "BOOT/BOOT.ELF", Bytes(10, 2), stick: Another);
        // One with the same serial number and another size, as a stick copied whole to a larger one has, and one not known.
        await KeepFileAsync(copies, Place.Stick, "BOOT/BOOT.ELF", Bytes(10, 3), stick: Stick with { Total = 16_000_000_000 });
        await KeepFileAsync(copies, Place.Stick, "BOOT/BOOT.ELF", Bytes(10, 4), stick: PlaceMark.None);

        Assert.Equal((Stick, Another), (mine.Mark, other.Mark));
        Assert.Equal([mine], Copies().Versions("mass0:/BOOT/BOOT.ELF", Ps2, new(Stick.Serial, Stick.Total)));
        Assert.Equal([other], copies.Versions("mass0:/BOOT/BOOT.ELF", Ps2, Another));
        Assert.Empty(copies.Versions("mass0:/BOOT/BOOT.ELF", Ps2, PlaceMark.None));

        // What a job kept says its stick, also where it is an empty folder alone; one job is about one stick.
        var empty = copies.Start(PcCopyKind.Deleted, Place.Stick, "Empty", folder: true, Ps2, Another);
        Assert.Equal((Another, Stick), (copies.Batch(empty.Batch)!.Mark, copies.Batch(mine.Batch)!.Mark));
        Assert.Throws<ArgumentException>(() => copies.Start(PcCopyKind.Deleted, Place.Stick, "b", folder: true, Ps2, Stick, empty));
    }

    [Fact]
    public async Task NobodyMovesOrReadsACopyWhileItIsMade()
    {
        List<Type?> moved = [];
        List<Type?> read = [];
        var copies = Copies(flush: _ =>
        {
            var file = At(FilesOnDisk().Single());
            moved.Add(Record.Exception(() => File.Move(file, Path.Combine(_root, "away" + moved.Count)))?.GetType());
            read.Add(Record.Exception(() => new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete).Dispose())?.GetType());
        });

        var copy = await KeepFileAsync(copies, Opl, "BOOT.ELF", Bytes(10));

        Assert.Equal([typeof(IOException), typeof(IOException)], moved);
        Assert.Equal([typeof(IOException), typeof(IOException)], read);
        Assert.True(PcCopies.StillWhole(copy));
    }

    [Fact]
    public async Task ACopyThatFailsGoesItselfNeverAnotherFileOfItsName()
    {
        // The files backups folder is a link, which leads to another folder by the time the copy fails.
        var (one, two) = (Path.Combine(_root, "one"), Path.Combine(_root, "two"));
        Directory.CreateDirectory(one);
        var mine = Path.Combine(two, "Replaced", Day, "+OPL", "BOOT.ELF");
        Directory.CreateDirectory(Path.GetDirectoryName(mine)!);
        File.WriteAllText(mine, "the user's own");
        Link(_files, one);
        var count = 0;
        var copies = Copies(flush: _ =>
        {
            if (++count == 2)
            {
                Directory.Delete(_files);
                Link(_files, two);
                throw new IOException("The device is not ready.", unchecked((int)0x80070015));
            }
        });

        await Assert.ThrowsAsync<PcCopyException>(() => KeepFileAsync(copies, Opl, "BOOT.ELF", Bytes(10)));

        Assert.True(File.Exists(mine));
        Assert.Equal("the user's own", File.ReadAllText(mine));
        Assert.Empty(Directory.GetFiles(one, "*", SearchOption.AllDirectories));
        Directory.Delete(_files);
    }

    [Fact]
    public async Task CopiesOfOneNameMadeAtOnceNeverWriteOverEachOther()
    {
        var copies = Copies();
        var kept = new System.Collections.Concurrent.ConcurrentBag<FileCopy>();

        await Parallel.ForEachAsync(Enumerable.Range(1, 40), new ParallelOptions { MaxDegreeOfParallelism = 4 }, async (seed, _) =>
            kept.Add(await KeepFileAsync(copies, Opl, "BOOT.ELF", Bytes(100, seed))));

        Assert.Equal(40, kept.Select(copy => copy.File).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(kept, copy => Assert.True(PcCopies.StillWhole(copy)));
    }

    [Fact]
    public async Task TheNewestIsByItsTimeAlsoAfterThePcsClockWentBack()
    {
        var copies = Copies();
        var later = await KeepFileAsync(copies, Opl, "BOOT.ELF", Bytes(10, 1));
        _clock.Advance(TimeSpan.FromHours(-1));
        var earlier = await KeepFileAsync(copies, Opl, "BOOT.ELF", Bytes(10, 2));

        Assert.Equal([later, earlier], copies.Versions("hdd0:+OPL/BOOT.ELF", Ps2, Stick));
    }

    [Fact]
    public async Task TheFolderMovedBetweenTwoCopiesLeavesTheFirstFoundAndABatchTogether()
    {
        var copies = Copies();
        var before = _files;
        var target = copies.Start(PcCopyKind.Replaced, Opl, "BOOT.ELF", folder: false, Ps2, PlaceMark.None);
        var first = await KeepAsync(copies, target, string.Empty, Bytes(10, 1));
        _files = Path.Combine(_root, "Elsewhere");
        _clock.Advance(TimeSpan.FromDays(1));

        // The same job's next item goes where its first went, the next job's where the folder is now.
        var same = await KeepFileAsync(copies, Opl, "b.elf", Bytes(10, 2), with: target);
        var second = await KeepFileAsync(copies, Opl, "BOOT.ELF", Bytes(10, 3));

        Assert.Equal(Path.Combine(before, "Replaced", Day, "+OPL", "b.elf"), same.File);
        Assert.Equal(target.Batch, same.Batch);
        Assert.NotEqual(target.Batch, second.Batch);
        Assert.Equal(At("Replaced", "2026-12-23", "+OPL", "BOOT.ELF"), second.File);
        Assert.Equal([second, first], copies.Versions("hdd0:+OPL/BOOT.ELF", Ps2, Stick));
    }

    [Fact]
    public async Task ADropTakesWhatTheTargetWroteAndNothingElse()
    {
        var copies = Copies();
        var other = await KeepFileAsync(copies, Opl, "APPS/other.elf", Bytes(5), PcCopyKind.Deleted);
        var target = copies.Start(PcCopyKind.Deleted, Opl, "APPS/CFG", folder: true, Ps2, PlaceMark.None);
        copies.AddFolder(target, "empty");
        await KeepAsync(copies, target, "a.cfg", Bytes(5));
        var edited = await KeepAsync(copies, target, "sub/b.cfg", Bytes(5), Year2004);
        File.WriteAllBytes(edited.File, Bytes(5, 9));
        File.WriteAllText(Path.Combine(target.Path!, "notes.txt"), "the user's own");
        var open = copies.Add(target, "c.cfg", 10, null);
        await open.WriteAsync(Bytes(5));

        copies.Drop(target);

        Assert.Equal(
            ["Deleted\\2026-12-22\\+OPL\\APPS\\CFG\\notes.txt", "Deleted\\2026-12-22\\+OPL\\APPS\\CFG\\sub\\b.cfg", "Deleted\\2026-12-22\\+OPL\\APPS\\other.elf"],
            FilesOnDisk());
        Assert.False(Directory.Exists(Path.Combine(target.Path!, "empty")));
        Assert.True(PcCopies.StillWhole(other));
        Assert.Empty(copies.Versions("hdd0:+OPL/APPS/CFG/a.cfg", Ps2, Stick));
        Assert.Throws<InvalidOperationException>(() => { copies.Add(target, "d.cfg", 1, null); });
        await Assert.ThrowsAsync<InvalidOperationException>(() => copies.KeepAsync(open));
        await open.DisposeAsync();
        copies.Drop(target);
    }

    [Fact]
    public async Task ADropLeavesNoFolderItMadeAndEveryOneItFound()
    {
        var copies = Copies();
        Directory.CreateDirectory(At("Deleted", Day, "+OPL"));
        var target = copies.Start(PcCopyKind.Deleted, Opl, "APPS/CFG", folder: true, Ps2, PlaceMark.None);
        await KeepAsync(copies, target, "a/b/c", Bytes(5));

        copies.Drop(target);

        Assert.Equal(["Deleted\\", $"Deleted\\{Day}\\", $"Deleted\\{Day}\\+OPL\\"], OnDisk());
        Assert.Null(copies.Batch(target.Batch));
    }

    [Fact]
    public async Task ADropKeepsTheRecordsOfWhatStays()
    {
        var copies = Copies();
        var target = copies.Start(PcCopyKind.Deleted, Opl, "CFG", folder: true, Ps2, PlaceMark.None);
        copies.AddFolder(target, "gone");
        var edited = await KeepAsync(copies, target, "sub/b.cfg", Bytes(5));
        await KeepAsync(copies, target, "sub/c.cfg", Bytes(5));
        File.AppendAllText(edited.File, "more");

        copies.Drop(target);

        var batch = copies.Batch(target.Batch)!;
        Assert.Equal([new PcCopyItem("hdd0:+OPL/CFG", true)], batch.Items);
        Assert.Equal(["hdd0:+OPL/CFG", "hdd0:+OPL/CFG/sub"], batch.Folders);
        Assert.Equal([edited], batch.Files);
    }

    // Each try at a share that went away may take Windows a minute: the first that finds it gone is the last. What went before that has no record
    // any more, all else keeps its own.
    [Theory]
    [InlineData(1, 6, 4)]
    [InlineData(3, 4, 4)]
    [InlineData(7, 0, 4)]
    [InlineData(9, 0, 2)]
    [InlineData(1, 6, 4, 51)]
    [InlineData(1, 6, 4, 121)]
    [InlineData(1, 6, 4, 1231)]
    public async Task ADropEndsAtTheFirstTryThatFindsTheDriveGone(int gone, int files, int folders, int error = 53)
    {
        var tries = 0;
        void Tries()
        {
            if (++tries >= gone)
            {
                throw new IOException("Windows' own words", unchecked((int)0x80070000) | error);
            }
        }

        var copies = new PcCopies(() => _files, new FilesStore(Database), _clock)
        {
            DeletesFile = (file, ours) =>
            {
                Tries();
                return PcFile.Delete(file, FileShare.Read | FileShare.Delete, ours);
            },
            DeletesFolder = folder =>
            {
                Tries();
                Directory.Delete(folder);
            },
        };
        var target = copies.Start(PcCopyKind.Deleted, Opl, "CFG", folder: true, Ps2, PlaceMark.None);
        for (var i = 0; i < 6; i++)
        {
            await KeepAsync(copies, target, (i % 3) + "/" + i, Bytes(5, i));
        }

        copies.Drop(target);

        Assert.Equal(gone, tries);
        var batch = copies.Batch(target.Batch)!;
        Assert.Equal((files, folders), (batch.Files.Count, batch.Folders.Count));
        Assert.Equal(files, FilesOnDisk().Length);
    }

    // One that is only held or isn't there any more doesn't end it.
    [Fact]
    public async Task ADropGoesOnPastWhatStaysForAnotherReason()
    {
        var copies = Copies();
        var target = copies.Start(PcCopyKind.Deleted, Opl, "CFG", folder: true, Ps2, PlaceMark.None);
        var held = await KeepAsync(copies, target, "a/1", Bytes(5));
        var away = await KeepAsync(copies, target, "b/2", Bytes(5));
        await KeepAsync(copies, target, "c/3", Bytes(5));
        File.Delete(away.File);
        using (new FileStream(held.File, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            copies.Drop(target);
        }

        Assert.Equal([@"Deleted\2026-12-22\+OPL\CFG\a\1"], FilesOnDisk());
        Assert.Equal(["hdd0:+OPL/CFG", "hdd0:+OPL/CFG/a"], copies.Batch(target.Batch)!.Folders);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADropLeavesAFileOfTheUsersInACopysPlaceAndOneBeingWritten(bool replaced)
    {
        var copies = Copies();
        var target = copies.Start(PcCopyKind.Deleted, Opl, "b.cfg", folder: false, Ps2, PlaceMark.None);
        var copy = await KeepAsync(copies, target, string.Empty, Bytes(5), Year2004);
        if (replaced)
        {
            // The same size and date, and made later, as its creation says.
            File.Delete(copy.File);
            File.WriteAllBytes(copy.File, Bytes(5, 9));
            File.SetCreationTimeUtc(copy.File, DateTime.UtcNow.AddMinutes(1));
            File.SetLastWriteTimeUtc(copy.File, Year2004);
            copies.Drop(target);
        }
        else
        {
            using var writing = new FileStream(copy.File, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            copies.Drop(target);
        }

        Assert.True(File.Exists(copy.File));
    }

    [Fact]
    public async Task ADropLeavesAnotherJobsCopyUnderTheNameItsOwnHad()
    {
        var first = Copies();
        var target = first.Start(PcCopyKind.Replaced, Opl, "BOOT.ELF", folder: false, Ps2, PlaceMark.None);
        var gone = await KeepAsync(first, target, string.Empty, Bytes(5), Year2004);
        var made = File.GetCreationTimeUtc(gone.File);
        File.Delete(gone.File);
        // Another Loadout copies the same file seconds later, and Windows gives it the date of the one before.
        var second = await KeepAsync(Copies(), Copies().Start(PcCopyKind.Replaced, Opl, "BOOT.ELF", folder: false, Ps2, PlaceMark.None), string.Empty, Bytes(5), Year2004);
        File.SetCreationTimeUtc(second.File, made);
        Assert.Equal(gone.File, second.File);

        first.Drop(target);

        Assert.True(PcCopies.StillWhole(second));
    }

    [Fact]
    public async Task TheCopiesOfAChangeWithoutARecordCanBeMarkedUsed()
    {
        var copies = Copies();
        var opl2 = new Place(PlaceKind.Partition, "+OPL2");
        var removed = copies.Start(PcCopyKind.Deleted, opl2, string.Empty, folder: true, Ps2, PlaceMark.None);
        var copy = await KeepAsync(copies, removed, "CFG/a.cfg", Bytes(5));
        var empty = copies.Start(PcCopyKind.Deleted, new(PlaceKind.Partition, "+EMPTY"), string.Empty, folder: true, Ps2, PlaceMark.None);
        var other = copies.Start(PcCopyKind.Deleted, Opl, "ART", folder: true, Ps2, PlaceMark.None, removed);

        copies.MarkUsed(removed);
        copies.MarkUsed(empty);
        copies.Drop(removed);
        copies.Drop(empty);
        copies.Drop(other);

        Assert.True(PcCopies.StillWhole(copy));
        Assert.True(Directory.Exists(empty.Path));
        Assert.False(Directory.Exists(other.Path));

        // Not one whose copies are gone or not recorded: the partition must stay then.
        Assert.Throws<InvalidOperationException>(() => copies.MarkUsed(other));
        Assert.Throws<InvalidOperationException>(() => copies.MarkUsed(copies.Start(PcCopyKind.Deleted, Opl, "a.elf", folder: false, Ps2, PlaceMark.None)));
        var lost = copies.Start(PcCopyKind.Deleted, opl2, string.Empty, folder: true, Ps2, PlaceMark.None);
        await KeepAsync(copies, lost, "a.cfg", Bytes(5));
        using (var connection = SqliteFile.Open("Data Source=" + Database + ";Pooling=False"))
        {
            SqliteFile.Execute(connection, "DELETE FROM files_copies;");
        }

        Assert.Throws<PcCopyException>(() => copies.MarkUsed(lost));
    }

    [Fact]
    public async Task ACopyAChangeOnThePs2WentOnToUseIsNeverDropped()
    {
        var copies = Copies();
        var records = new FilesRecords(new FilesStore(Database));
        var used = copies.Start(PcCopyKind.Deleted, Opl, "CFG", folder: true, Ps2, PlaceMark.None);
        await KeepAsync(copies, used, "a.cfg", Bytes(5));
        var unused = copies.Start(PcCopyKind.Deleted, Opl, "ART", folder: true, Ps2, PlaceMark.None, used);
        var second = await KeepAsync(copies, unused, "b.png", Bytes(5));
        var file = copies.Start(PcCopyKind.Deleted, Opl, "c.elf", folder: false, Ps2, PlaceMark.None, used);
        await KeepAsync(copies, file, string.Empty, Bytes(5));

        // The deletes of the first and the third begin; the first ends, too.
        records.Close(records.Open(FilesRecordsTests.Record(FilesChange.Delete, "hdd0:+OPL/CFG", used.Batch)));
        records.Open(FilesRecordsTests.Record(FilesChange.Delete, "hdd0:+OPL/c.elf", used.Batch));
        copies.Drop(used);
        copies.Drop(unused);
        copies.Drop(file);

        Assert.Equal([$"Deleted\\{Day}\\+OPL\\CFG\\a.cfg", $"Deleted\\{Day}\\+OPL\\c.elf"], FilesOnDisk());
        Assert.Single(copies.Versions("hdd0:+OPL/CFG/a.cfg", Ps2, Stick));
        Assert.False(PcCopies.StillWhole(second));

        // A record that names none of its batch's items, as a path in another case: all of the batch counts as used.
        var other = copies.Start(PcCopyKind.Replaced, Place.Stick, "BOOT.ELF", folder: false, Ps2, Stick);
        var kept = await KeepAsync(copies, other, string.Empty, Bytes(5));
        records.Open(FilesRecordsTests.Record(FilesChange.Replace, "mass0:/boot.elf", other.Batch, mark: Stick));
        copies.Drop(other);
        Assert.True(PcCopies.StillWhole(kept));
    }

    [Fact]
    public async Task ADatabaseThatCantBeWrittenLeavesNoCopyAndNoRecord()
    {
        var copies = Copies();
        var store = new FilesStore(Database);
        var kept = await KeepFileAsync(copies, Opl, "BOOT.ELF", Bytes(5, 1), PcCopyKind.Deleted);
        var target = copies.Start(PcCopyKind.Deleted, Opl, "CFG", folder: true, Ps2, PlaceMark.None);
        File.SetAttributes(Database, FileAttributes.ReadOnly);

        var failed = await Assert.ThrowsAsync<PcCopyException>(() => KeepFileAsync(copies, Opl, "BOOT.ELF", Bytes(5, 2), PcCopyKind.Deleted));
        Assert.Equal(store.DatabasePath, failed.Path);
        await Assert.ThrowsAsync<PcCopyException>(() => KeepAsync(copies, target, "a.cfg", Bytes(5)));
        Assert.Throws<PcCopyException>(() => copies.AddFolder(target, "sub"));
        Assert.Throws<PcCopyException>(() => copies.Start(PcCopyKind.Deleted, Opl, "ART", folder: true, Ps2, PlaceMark.None));
        // Nor the folders made above it.
        Assert.Throws<PcCopyException>(() => copies.Start(PcCopyKind.Replaced, Place.Card(0), "a/b/c", folder: true, Ps2, PlaceMark.None));
        Assert.False(Directory.Exists(At("Replaced")));
        // Nothing on the PS2 changes without its record.
        Assert.Throws<PcCopyException>(() => new FilesRecords(store).Open(FilesRecordsTests.Record(FilesChange.Delete, "hdd0:+OPL/CFG", target.Batch)));

        Assert.Equal([Path.GetRelativePath(_files, kept.File)], FilesOnDisk());
        Assert.Equal([target.Path!], Directory.GetDirectories(target.Folder));
        Assert.Empty(Directory.GetDirectories(target.Path!));
    }

    [Fact]
    public async Task ASweepTakesOnlyUnfinishedCopiesOlderThanADay()
    {
        var copies = Copies();
        var day = At("Deleted", "2026-12-20", "+OPL");
        string Left(string folder, string name, int hours)
        {
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, name);
            File.WriteAllText(file, "half");
            File.SetLastWriteTimeUtc(file, _clock.GetUtcNow().UtcDateTime.AddHours(-hours));
            return file;
        }

        string Partial() => Guid.NewGuid().ToString("N") + BackupFiles.Partial;
        var old = Left(Path.Combine(day, "APPS"), Partial(), 25);
        var replaced = Left(At("Replaced", "2026-12-20", "USB stick"), Partial(), 25);
        string[] stay =
        [
            Left(day, Partial(), 23),
            Left(day, "BOOT.ELF", 9000),
            Left(day, "mine" + BackupFiles.Partial, 9000),
            Left(At("Deleted", "my own"), Partial(), 9000),
            Left(At("Settings", "2026-12-20"), Partial(), 9000),
            Left(_files, Partial(), 9000),
        ];
        // One another Loadout still writes, the first Windows lists of its folder, which keeps no other from going.
        var writing = Left(day, new string('0', 32) + BackupFiles.Partial, 9000);
        var beside = Left(day, Partial(), 25);
        using (new FileStream(writing, FileMode.Open, FileAccess.Write, FileShare.Delete))
        {
            File.SetLastWriteTimeUtc(writing, _clock.GetUtcNow().UtcDateTime.AddDays(-9));
            copies.Sweep();
            Assert.True(File.Exists(writing));
        }

        Assert.False(File.Exists(old));
        Assert.False(File.Exists(beside));
        Assert.False(File.Exists(replaced));
        Assert.All(stay, file => Assert.True(File.Exists(file), file));

        // A PS2's file with such a name, and an old date, is a copy and no leftover.
        var name = Partial();
        var odd = copies.Start(PcCopyKind.Deleted, Opl, name, folder: false, Ps2, PlaceMark.None);
        var kept = await KeepAsync(copies, odd, string.Empty, Bytes(5), Year2004);
        copies.Sweep();
        Assert.True(PcCopies.StillWhole(kept));
        Assert.Equal([kept], copies.Versions("hdd0:+OPL/" + name, Ps2, Stick));

        // A drive out, or no folder yet: nothing to do.
        _files = Path.Combine(MissingDrive(), "PS2 Files");
        copies.Sweep();
    }

    [Fact]
    public void ASweepNeverGoesThroughAFolderLink()
    {
        var elsewhere = Path.Combine(_root, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        var file = Path.Combine(elsewhere, Guid.NewGuid().ToString("N") + BackupFiles.Partial);
        File.WriteAllText(file, "x");
        File.SetLastWriteTimeUtc(file, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Directory.CreateDirectory(At("Deleted", Day));
        var link = At("Deleted", Day, "+OPL");
        Link(link, elsewhere);
        Assert.True(File.Exists(Path.Combine(link, Path.GetFileName(file))));

        Copies().Sweep();

        Assert.True(File.Exists(file));
        Directory.Delete(link);
    }

    [Fact]
    public async Task ADateWindowsCantKeepIsLeftOutAndTheCopyIsWhole()
    {
        var copies = Copies();
        var target = copies.Start(PcCopyKind.Deleted, Opl, "BOOT.ELF", folder: false, Ps2, PlaceMark.None);
        var copy = await KeepAsync(copies, target, string.Empty, Bytes(5), new DateTime(1, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.True(PcCopies.StillWhole(copy));
        Assert.Equal([copy], copies.Versions("hdd0:+OPL/BOOT.ELF", Ps2, Stick));
    }

    [Fact]
    public async Task AFileOfNoBytesIsACopyToo()
    {
        var copies = Copies();
        var copy = await KeepFileAsync(copies, Opl, "empty.cfg", []);

        Assert.Equal((0L, 0L), (copy.Size, new FileInfo(copy.File).Length));
        Assert.True(PcCopies.StillWhole(copy));
        Assert.Equal([copy], copies.Versions("hdd0:+OPL/empty.cfg", Ps2, Stick));
    }

    [Fact]
    public void WhatIsntAPathOnThePs2IsRefused()
    {
        var copies = Copies();
        Assert.Throws<ArgumentException>(() => copies.Start(PcCopyKind.Deleted, Opl, "a%zz", folder: false, Ps2, PlaceMark.None));
        Assert.Throws<ArgumentException>(() => copies.Start(PcCopyKind.Deleted, Opl, "../x", folder: false, Ps2, PlaceMark.None));
        Assert.Throws<ArgumentException>(() => copies.Start(PcCopyKind.Deleted, new(PlaceKind.Partition, ".."), "x", folder: false, Ps2, PlaceMark.None));
        Assert.Throws<ArgumentException>(() => copies.Start(PcCopyKind.Deleted, Opl, string.Empty, folder: false, Ps2, PlaceMark.None));
        var file = copies.Start(PcCopyKind.Deleted, Opl, "BOOT.ELF", folder: false, Ps2, PlaceMark.None);
        Assert.Throws<ArgumentException>(() => { copies.Add(file, "x", 1, null); });
        Assert.Throws<ArgumentException>(() => copies.AddFolder(file, "x"));
        var folder = copies.Start(PcCopyKind.Deleted, Opl, "CFG", folder: true, Ps2, PlaceMark.None);
        Assert.Throws<ArgumentException>(() => { copies.Add(folder, string.Empty, 1, null); });
        Assert.Throws<ArgumentException>(() => { copies.Add(folder, "../x", 1, null); });
        Assert.Throws<ArgumentOutOfRangeException>(() => { copies.Add(folder, "x", -1, null); });
    }

    // A folder that leads to another.
    private static void Link(string link, string to)
    {
        using var made = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            "cmd.exe", "/c mklink /J \"" + link + "\" \"" + to + "\"") { CreateNoWindow = true, RedirectStandardOutput = true })!;
        Assert.True(made.WaitForExit(30_000));
        Assert.True(Directory.Exists(link));
    }

    private static string MissingDrive() =>
        Enumerable.Range('D', 23).Select(letter => (char)letter + ":\\").Last(drive => !Directory.Exists(drive));

    // A stream that takes so many bytes and is then full, as a disk is; Once, only the first time.
    private sealed class FullAt(Stream to, int most) : Stream
    {
        private long _taken;
        private bool _failed;

        public bool Once { get; init; }

        public bool Silent { get; init; }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => to.Length;

        public override long Position { get => to.Position; set => throw new NotSupportedException(); }

        public override void Flush() => to.Flush();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (_taken + count > most && !(Once && _failed))
            {
                if (Silent)
                {
                    return;
                }

                _failed = true;
                throw new IOException("There is not enough space on the disk.", unchecked((int)0x80070070));
            }

            _taken += count;
            to.Write(buffer, offset, count);
        }
    }
}
