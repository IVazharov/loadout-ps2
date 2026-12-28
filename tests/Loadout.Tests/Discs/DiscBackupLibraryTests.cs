using System.Security.Cryptography;
using System.Text;

namespace Loadout.Discs;

public sealed class DiscBackupLibraryTests : IDisposable
{
    private const long Sectors = 4;
    private const string Identity = "SLES-55002 4 0123456789abcdef";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "loadout-library-" + Guid.NewGuid().ToString("N"));
    private readonly byte[] _content = Content();

    public DiscBackupLibraryTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => TempDirectory.Delete(_folder);

    [Fact]
    public async Task AMatchingCopyTakesRedumpsNameAndItsHashesAreKept()
    {
        var files = Copy("Need for Speed ProStreet [SLES-55002]", complete: true);

        var backup = await DiscBackupLibrary.FinishAsync(files, Dat(Sha1(_content)), null, CancellationToken.None);

        Assert.Equal(DiscBackupResult.MatchesRedump, backup.Result);
        Assert.Equal("Need for Speed - ProStreet (Europe, Australia)", backup.Files.Name);
        Assert.True(File.Exists(backup.Files.Image));
        Assert.True(File.Exists(backup.Files.Map));
        Assert.DoesNotContain(files.All, File.Exists);
        var hashes = File.ReadAllLines(backup.Files.Hashes);
        Assert.Equal("Need for Speed - ProStreet (Europe, Australia).iso", hashes[0]);
        Assert.Contains($"SHA-1   {Sha1(_content)}", hashes);
        Assert.Equal(Identity, backup.Identity?.Format());
        Assert.Equal(Sectors * DiscSectors.Size, backup.Bytes);
    }

    [Fact]
    public async Task ACopyThatDoesNotMatchKeepsItsName()
    {
        var files = Copy("Need for Speed ProStreet [SLES-55002]", complete: true);

        var backup = await DiscBackupLibrary.FinishAsync(files, Dat(new string('9', 40)), null, CancellationToken.None);

        Assert.Equal(DiscBackupResult.DoesNotMatchRedump, backup.Result);
        Assert.Equal(files.Name, backup.Files.Name);
    }

    [Fact]
    public async Task WithoutRedumpsListACopyIsCheckedLater()
    {
        var files = Copy("Need for Speed ProStreet [SLES-55002]", complete: true);

        var waiting = await DiscBackupLibrary.FinishAsync(files, redump: null, null, CancellationToken.None);
        Assert.Equal(DiscBackupResult.NotCheckedYet, waiting.Result);
        Assert.Equal(files.Name, waiting.Files.Name);

        var checkedLater = DiscBackupLibrary.CheckLater(waiting, Dat(Sha1(_content)));

        Assert.Equal(DiscBackupResult.MatchesRedump, checkedLater?.Result);
        Assert.Equal("Need for Speed - ProStreet (Europe, Australia)", checkedLater?.Files.Name);
        Assert.Null(DiscBackupLibrary.CheckLater(checkedLater!, Dat(Sha1(_content))));
    }

    // Something goes by the name it has, as Install's queue does by its path: it keeps it, and the chance to get Redump's.
    [Fact]
    public async Task ACopyInUseThatMatchesWaitsForTheNextTime()
    {
        var files = Copy("Need for Speed ProStreet [SLES-55002]", complete: true);
        var waiting = await DiscBackupLibrary.FinishAsync(files, redump: null, null, CancellationToken.None);
        var before = Directory.GetFiles(_folder).ToDictionary(file => file, File.ReadAllBytes);

        Assert.Null(DiscBackupLibrary.CheckLater(waiting, Dat(Sha1(_content)), mayRename: false));

        Assert.Equal(before, Directory.GetFiles(_folder).ToDictionary(file => file, File.ReadAllBytes));
        Assert.True(DiscBackupLibrary.Waits(DiscBackupLibrary.Read(files)!));
        Assert.Equal("Need for Speed - ProStreet (Europe, Australia)", DiscBackupLibrary.CheckLater(waiting, Dat(Sha1(_content)))?.Files.Name);
    }

    // Recorded as a match under the name it has, it would never get Redump's.
    [Fact]
    public async Task ACopyAnotherProgramHasOpenWaitsForTheNextTime()
    {
        var files = Copy("Need for Speed ProStreet [SLES-55002]", complete: true);
        var waiting = await DiscBackupLibrary.FinishAsync(files, redump: null, null, CancellationToken.None);
        using (new FileStream(files.Map, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Null(DiscBackupLibrary.CheckLater(waiting, Dat(Sha1(_content))));
        }

        Assert.Equal((files.Name, true), (Assert.Single(DiscBackupLibrary.List(_folder)).Files.Name, DiscBackupLibrary.Waits(DiscBackupLibrary.Read(files)!)));
        Assert.Equal(DiscBackupResult.MatchesRedump, DiscBackupLibrary.CheckLater(waiting, Dat(Sha1(_content)))?.Result);
    }

    // What doesn't match keeps its name, so nothing has to wait to say so; nor has one that is named as Redump does already.
    [Fact]
    public async Task ACopyInUseThatKeepsItsNameIsCheckedAllTheSame()
    {
        var waiting = await DiscBackupLibrary.FinishAsync(Copy("Need for Speed ProStreet [SLES-55002]", complete: true), redump: null, null, CancellationToken.None);
        Assert.Equal(DiscBackupResult.DoesNotMatchRedump, DiscBackupLibrary.CheckLater(waiting, Dat(new string('9', 40)), mayRename: false)?.Result);

        var named = await DiscBackupLibrary.FinishAsync(Copy("Need for Speed - ProStreet (Europe, Australia)", complete: true), redump: null, null, CancellationToken.None);
        var found = DiscBackupLibrary.CheckLater(named, Dat(Sha1(_content)), mayRename: false);
        Assert.Equal((DiscBackupResult.MatchesRedump, named.Files.Name), (found?.Result, found?.Files.Name));
    }

    // Checked by the hashes of its backup, an ISO with a translation patched into it since would be a match, and take Redump's name.
    [Theory]
    [InlineData("patched")]
    [InlineData("longer")]
    [InlineData("chd of another size")]
    [InlineData("chd cut short")]
    [InlineData("chd cut in its header")]
    public async Task ACopyChangedSinceItsBackupStaysUnchecked(string how)
    {
        var files = Copy("Need for Speed ProStreet [SLES-55002]", complete: true);
        await DiscBackupLibrary.FinishAsync(files, redump: null, null, CancellationToken.None);
        var hashed = File.GetLastWriteTimeUtc(files.Hashes);
        if (how.StartsWith("chd", StringComparison.Ordinal))
        {
            await ToChd(files);
            Assert.True(DiscBackupLibrary.Waits(DiscBackupLibrary.Read(files)!));
        }

        switch (how)
        {
            case "patched":
                var patched = File.ReadAllBytes(files.Image);
                patched[5000] ^= 0xFF;
                File.WriteAllBytes(files.Image, patched);
                File.SetLastWriteTimeUtc(files.Image, hashed.AddSeconds(5));
                break;
            case "longer":
                File.WriteAllBytes(files.Image, [.. _content, .. new byte[4096]]);
                File.SetLastWriteTimeUtc(files.Image, hashed.AddSeconds(-5));
                break;
            case "chd of another size":
                var other = Path.Combine(_folder, "other.iso");
                File.WriteAllBytes(other, [.. _content, .. new byte[4096]]);
                await Images.ChdWriter.WriteDvdAsync(other, files.Chd, null, CancellationToken.None);
                File.Delete(other);
                break;
            case "chd cut short":
                File.WriteAllBytes(files.Chd, File.ReadAllBytes(files.Chd)[..^8]);
                break;
            default:
                File.WriteAllBytes(files.Chd, File.ReadAllBytes(files.Chd)[..100]);
                break;
        }

        var before = Directory.GetFiles(_folder).ToDictionary(file => file, File.ReadAllBytes);
        var changed = DiscBackupLibrary.Read(files)!;
        Assert.Equal(DiscBackupResult.NotCheckedYet, changed.Result);
        Assert.False(DiscBackupLibrary.Waits(changed));
        Assert.Null(DiscBackupLibrary.CheckLater(changed, Dat(Sha1(_content))));
        Assert.Null(DiscBackupLibrary.CheckLater(changed, Dat(new string('9', 40))));
        Assert.Equal(before, Directory.GetFiles(_folder).ToDictionary(file => file, File.ReadAllBytes));
    }

    // Both are newer than their hashes, and were compared with them as they were made.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyThatWasConvertedIsCheckedLaterToo(bool andBack)
    {
        var files = Copy("Need for Speed ProStreet [SLES-55002]", complete: true);
        await DiscBackupLibrary.FinishAsync(files, redump: null, null, CancellationToken.None);
        File.SetLastWriteTimeUtc(files.Hashes, DateTime.UtcNow.AddDays(-1));
        await ToChd(files);
        if (andBack)
        {
            await DiscBackupExpander.ExpandAsync(files, null, CancellationToken.None);
            File.Delete(files.Chd);
            File.Delete(files.ImagePending);
        }

        var converted = DiscBackupLibrary.Read(files)!;
        Assert.Equal((andBack ? DiscBackupFormat.Iso : DiscBackupFormat.Chd, true), (converted.Format, DiscBackupLibrary.Waits(converted)));
        var found = DiscBackupLibrary.CheckLater(converted, Dat(Sha1(_content)));
        Assert.Equal((DiscBackupResult.MatchesRedump, "Need for Speed - ProStreet (Europe, Australia)"), (found?.Result, found?.Files.Name));
    }

    // As on a full disk: it has Redump's name by then, which whoever asked is told, and the next time ends it.
    [Fact]
    public async Task ACopyRenamedWhoseResultCantBeWrittenWaitsUnderItsNewName()
    {
        var files = Copy("Need for Speed ProStreet [SLES-55002]", complete: true);
        var waiting = await DiscBackupLibrary.FinishAsync(files, redump: null, null, CancellationToken.None);
        var named = files with { Name = "Need for Speed - ProStreet (Europe, Australia)" };
        var full = Directory.CreateDirectory(named.Hashes + ".new");

        var left = Assert.Throws<CopyRenamedException>(() => DiscBackupLibrary.CheckLater(waiting, Dat(Sha1(_content)))).Copy;

        Assert.Equal((named, DiscBackupResult.NotCheckedYet), (left.Files, left.Result));
        Assert.True(DiscBackupLibrary.Waits(Assert.Single(DiscBackupLibrary.List(_folder))));
        full.Delete();
        Assert.Equal((named, DiscBackupResult.MatchesRedump), (DiscBackupLibrary.CheckLater(left, Dat(Sha1(_content)))?.Files, DiscBackupLibrary.Read(named)?.Result));
    }

    // Loadout closed as it was hashed: Redump's list alone is no help to that one.
    [Fact]
    public async Task OnlyACopyWithItsHashesWaits()
    {
        var files = Copy("Need for Speed ProStreet [SLES-55002]", complete: true);
        Assert.Equal(DiscBackupResult.NotCheckedYet, DiscBackupLibrary.Read(files)?.Result);
        Assert.False(DiscBackupLibrary.Waits(DiscBackupLibrary.Read(files)!));
        Assert.True(DiscBackupLibrary.Waits(await DiscBackupLibrary.FinishAsync(files, redump: null, null, CancellationToken.None)));
        Assert.False(DiscBackupLibrary.Waits(DiscBackupLibrary.CheckLater(DiscBackupLibrary.Read(files)!, Dat(new string('9', 40)))!));
    }

    [Fact]
    public async Task HashesBeingReadAreReplacedOnceThatIsDone()
    {
        var files = Copy("Need for Speed ProStreet [SLES-55002]", complete: true);
        var waiting = await DiscBackupLibrary.FinishAsync(files, redump: null, null, CancellationToken.None);
        var done = Loadout.Persistence.PutInPlaceTests.Hold(waiting.Files.Hashes);

        var checkedLater = DiscBackupLibrary.CheckLater(waiting, Dat(new string('9', 40)));

        await done;
        Assert.Equal(DiscBackupResult.DoesNotMatchRedump, checkedLater?.Result);
        Assert.False(File.Exists(files.Hashes + ".new"));
    }

    [Fact]
    public void TheFolderListsEveryBackupItHolds()
    {
        Copy("Complete [SLES-55002]", complete: true);
        Copy("Half done [SLES-55002]", complete: false);
        File.WriteAllText(Path.Combine(_folder, "Broken.map"), "not a map");
        File.WriteAllText(Path.Combine(_folder, "notes.txt"), "hello");

        var backups = DiscBackupLibrary.List(_folder);

        Assert.Equal(["Complete [SLES-55002]", "Half done [SLES-55002]"], backups.Select(b => b.Files.Name));
        Assert.Equal(DiscBackupResult.NotCheckedYet, backups[0].Result);
        Assert.Equal(DiscBackupResult.Incomplete, backups[1].Result);
        Assert.Equal(2, backups[1].ReadSectors);
        Assert.Equal(Sectors, backups[1].Sectors);
    }

    [Fact]
    public void AFolderThatIsNotThereHasNoBackups() => Assert.Empty(DiscBackupLibrary.List(Path.Combine(_folder, "missing")));

    [Fact]
    public void TheSameDiscIsFoundByItsNewestCopy()
    {
        var half = Copy("A half [SLES-55002]", complete: false);
        var whole = Copy("B whole [SLES-55002]", complete: true);
        var earlier = new DateTime(2026, 11, 11, 10, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(whole.Image, earlier);
        File.SetLastWriteTimeUtc(half.Image, earlier.AddMinutes(5));
        Assert.True(DiscIdentity.TryParse(Identity, out var identity));

        // Backed up again and stopped: the newer, incomplete copy is the one to resume.
        Assert.Equal("A half [SLES-55002]", DiscBackupLibrary.FindSameDisc(DiscBackupLibrary.List(_folder), identity)?.Files.Name);

        File.SetLastWriteTimeUtc(whole.Image, earlier.AddMinutes(10));
        Assert.Equal("B whole [SLES-55002]", DiscBackupLibrary.FindSameDisc(DiscBackupLibrary.List(_folder), identity)?.Files.Name);

        File.SetLastWriteTimeUtc(half.Image, earlier.AddMinutes(10));
        Assert.Equal("B whole [SLES-55002]", DiscBackupLibrary.FindSameDisc(DiscBackupLibrary.List(_folder), identity)?.Files.Name);
        Assert.Null(DiscBackupLibrary.FindSameDisc(DiscBackupLibrary.List(_folder), identity with { VolumeHash = "ffffffffffffffff" }));
    }

    private static async Task ToChd(DiscBackupFiles files)
    {
        await DiscBackupCompressor.CompressAsync(files, null, CancellationToken.None);
        File.Delete(files.Image);
    }

    private DiscBackupFiles Copy(string name, bool complete)
    {
        var files = new DiscBackupFiles(_folder, name);
        File.WriteAllBytes(files.Image, _content);
        var map = DiscCopyMap.New(Sectors, Identity);
        map.Mark(0, complete ? Sectors : 2, DiscSectorState.ReadNormally);
        map.Save(files.Map);
        return files;
    }

    private static RedumpDat Dat(string sha1) => RedumpDatTests.Parse($"""
        <?xml version="1.0"?>
        <datafile>
        	<header><name>Sony - PlayStation 2</name><version>2026-06-15 03-41-38</version></header>
        	<game name="Need for Speed - ProStreet (Europe, Australia)">
        		<category>Games</category>
        		<rom name="Need for Speed - ProStreet (Europe, Australia).iso" size="{Sectors * DiscSectors.Size}" crc="00000000" md5="00000000000000000000000000000000" sha1="{sha1}"/>
        	</game>
        </datafile>
        """);

    private static string Sha1(byte[] data)
    {
        // Redump's list names discs by SHA-1; it is a checksum here, not security.
        using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        sha1.AppendData(data);
        return Convert.ToHexStringLower(sha1.GetHashAndReset());
    }

    private static byte[] Content()
    {
        var data = new byte[Sectors * DiscSectors.Size];
        Encoding.ASCII.GetBytes("PS2 disc").CopyTo(data, 0);
        data[^1] = 7;
        return data;
    }
}
