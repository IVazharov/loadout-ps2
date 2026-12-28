using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using Microsoft.Win32.SafeHandles;

namespace Loadout.Files;

/// <summary>What goes wrong while Copy to this PC… runs: another card or stick, old files that stay, folders that changed, and drives that fail.</summary>
[SupportedOSPlatform("windows")]
public sealed class CopyToPcFaultTests : IDisposable
{
    private const int Chunk = BayWire.FileReadChunkBytes;

    private static readonly DateTime When = new(2004, 3, 2, 1, 0, 0, DateTimeKind.Utc);

    private readonly CopyRig _rig = new();

    public void Dispose() => _rig.Dispose();

    private string In => "In " + _rig.To + ".";

    private static (CardNewsKind, string, string) Said(FilesResult result) => (result.News.Kind, result.News.Headline, result.News.Detail);

    private void Clear()
    {
        Directory.Delete(_rig.To, recursive: true);
        Directory.CreateDirectory(_rig.To);
    }

    // --- The memory card and the stick ---

    private static FakeCard Save(byte fill) => new FakeCard().WithFolder("SAVE")
        .WithFile("SAVE/a", Filled(10, fill), When).WithFile("SAVE/b", Filled((2 * Chunk) + 1, fill), When).WithFile("SAVE/c", Filled(10, fill), When);

    private static byte[] Filled(int length, byte fill)
    {
        var bytes = new byte[length];
        Array.Fill(bytes, fill);
        return bytes;
    }

    // Another card with the same save, put in right before the n-th command of the copy's connection.
    // PFS keeps its first error of a folder, an inode or a block list for as long as the partition is mounted, and a Loadout Bay before
    // 0.12.0-dev.333 mounts it once a connection: one bad file made every later one look bad.
    [Theory]
    [InlineData("a.bin")]
    [InlineData("b.bin")]
    [InlineData("c.bin")]
    public async Task OneBadFileOnTheHardDiskMakesNoOtherLookBad(string bad)
    {
        _rig.Bay.KeepsFirstError = true;
        string[] names = ["a.bin", "b.bin", "c.bin"];
        var files = names.ToDictionary(name => name, name => _rig.Put("hdd0:+OPL/" + name, 70_000, name[0]));
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        _rig.Bay.PathReadStatus = path => path == "hdd0:+OPL/" + bad ? BayWire.StatusIo : 0;
        var result = await _rig.RunAsync(plan);
        Assert.Contains(bad, result.News.Headline + result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(files.Keys.Where(name => name != bad), _rig.OnDisk());
        Assert.All(files.Where(file => file.Key != bad), file => Assert.Equal(file.Value, File.ReadAllBytes(Path.Combine(_rig.To, file.Key))));
    }

    // An error that is gone on a new connection isn't told, and the file is whole.
    [Fact]
    public async Task AFileThatReadsOnANewConnectionIsCopied()
    {
        _rig.Bay.KeepsFirstError = true;
        var bytes = _rig.Put("hdd0:+OPL/a.bin", 70_000, 1);
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        _rig.Bay.FailReads("hdd0:+OPL/a.bin", 66_000, times: 1);
        var before = _rig.Connections;
        Assert.Equal(CardNewsKind.Ok, (await _rig.RunAsync(plan)).News.Kind);
        Assert.Equal(before + 2, _rig.Connections);
        Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(_rig.To, "a.bin")));
    }

    // A drive may try a bad spot for minutes: the copy waits, names the file and goes on.
    [Fact]
    public async Task ASlowBadSpotIsNoLostConnection()
    {
        _rig.Put("hdd0:+OPL/a.bin", 70, 1);
        _rig.Put("hdd0:+OPL/b.bin", 70, 2);
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        _rig.Bay.PathReadStatus = path => path == "hdd0:+OPL/a.bin" ? BayWire.StatusIo : 0;
        _rig.Bay.Takes = (command, path) => TimeSpan.FromSeconds(command == BayWire.CommandPathRead && path == "hdd0:+OPL/a.bin" ? 100 : 0);
        var result = await _rig.RunAsync(plan);
        Assert.Contains("a.bin", result.News.Headline + result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(["b.bin"], _rig.OnDisk());
    }

    // The new connection after an error goes to the same PS2, or the copy ends.
    [Fact]
    public async Task ANewConnectionToAnotherPs2EndsTheCopy()
    {
        _rig.Bay.KeepsFirstError = true;
        _rig.Bay.ConsoleInfo = _rig.Bay.ConsoleInfo.TrimEnd('\n') + "\nconsole_id=0123456789ABCDEF\n";
        _rig.Put("hdd0:+OPL/a.bin", 70_000, 1);
        _rig.Put("hdd0:+OPL/b.bin", 70_000, 2);
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        _rig.Bay.PathReadStatus = path =>
        {
            _rig.Bay.PathReadStatus = null;
            _rig.Bay.ConsoleInfo = _rig.Bay.ConsoleInfo.Replace("0123456789ABCDEF", "FEDCBA9876543210", StringComparison.Ordinal);
            return BayWire.StatusIo;
        };
        var result = await _rig.RunAsync(plan);
        Assert.Equal((CardNewsKind.Error, "The copy stopped: the connection to Loadout Bay was lost"), (result.News.Kind, result.News.Headline));
        Assert.StartsWith("Another PS2 answers at its address now. Nothing was copied.", result.News.Detail, StringComparison.Ordinal);
        Assert.Empty(_rig.OnDisk());
    }

    // What PFS answers for a damaged file besides the drive's error is told as damage too, not as a file that changed or a wrong request.
    [Theory]
    [InlineData(BayWire.StatusIo)]
    [InlineData(BayWire.StatusNoAddress)]
    [InlineData(BayWire.StatusInvalid)]
    public async Task ADamagedFileIsToldAsOne(int status)
    {
        _rig.Put("hdd0:+OPL/a.bin", 70, 1);
        _rig.Put("hdd0:+OPL/b.bin", 70, 2);
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        _rig.Bay.PathReadStatus = path => path == "hdd0:+OPL/a.bin" ? status : 0;
        var result = await _rig.RunAsync(plan);
        Assert.Contains(FilesTexts.ErrorAtFile(CopyRig.Opl), result.News.Detail, StringComparison.Ordinal);
        Assert.False(result.ReadAgain);
        Assert.Equal(["b.bin"], _rig.OnDisk());
    }

    [Fact]
    public async Task ACardSwappedAtAnyMomentNeverGivesASaveOfTwoCards()
    {
        for (var n = 1; ; n++)
        {
            Clear();
            _rig.Bay.Cards[0] = Save(1);
            var plan = await _rig.PlanAsync(Place.Card(0));
            var (seen, swapped) = (0, false);
            _rig.Bay.BeforeCommand = _ =>
            {
                if (++seen == n)
                {
                    swapped = true;
                    _rig.Bay.SwapCard(0, Save(2));
                }
            };

            var result = await _rig.RunAsync(plan);

            _rig.Bay.BeforeCommand = null;
            var from = _rig.OnDisk().Where(name => name[^1] != '\\').SelectMany(_rig.Bytes).Distinct().ToList();
            Assert.True(from.Count <= 1, "A save of two cards at " + n);
            if (!swapped)
            {
                Assert.Equal((CardNewsKind.Ok, "Copied SAVE to this PC", In), Said(result));
                return;
            }

            if (result.News.Kind == CardNewsKind.Ok)
            {
                // Before Loadout Bay's first look at the card there is nothing to tell the two apart by; the save is one card's.
                Assert.True(n <= 2 && from[0] == 2, "Told as copied at " + n);
                continue;
            }

            Assert.Equal((CardNewsKind.Warn, "Memory card 1 changed since Loadout read it"), (result.News.Kind, result.News.Headline));
            Assert.DoesNotContain((byte)2, from);
            Assert.True(result.ReadAgain);
        }
    }

    [Fact]
    public async Task ACardSwappedForOneWithoutTheFilesIsToldAsAnother()
    {
        _rig.Bay.Cards[0] = Save(1);
        var plan = await _rig.PlanAsync(Place.Card(0));
        _rig.Bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathRead && path.EndsWith("/b", StringComparison.Ordinal))
            {
                _rig.Bay.SwapCard(0, new FakeCard());
            }
        };

        var result = await _rig.RunAsync(plan);

        Assert.Equal(
            (CardNewsKind.Warn, "Memory card 1 changed since Loadout read it",
                "1 of 3 files are on this PC, in " + _rig.To + ". The half-copied one, SAVE\\b, was deleted. SAVE\\a came from the card that was in before. Check the files and try again."),
            Said(result));
    }

    [Fact]
    public async Task ACardTakenOutBehindAReadErrorIsToldAsOut()
    {
        _rig.Bay.Cards[0] = Save(1);
        var plan = await _rig.PlanAsync(Place.Card(0));
        _rig.Bay.PathReadStatus = path =>
        {
            if (!path.EndsWith("/b", StringComparison.Ordinal))
            {
                return 0;
            }

            _rig.Bay.Cards[0]!.TakenOut = true;
            return BayWire.StatusIo;
        };

        var result = await _rig.RunAsync(plan);

        Assert.Equal(
            (CardNewsKind.Error, "Memory card 1 isn't in the PS2 any more",
                "1 of 3 files are on this PC, in " + _rig.To + ". The half-copied one, SAVE\\b, was deleted. Put it back, then Connect again."),
            Said(result));
    }

    [Fact]
    public async Task ACardWhoseSlotDoesntAnswerGivesNoFile()
    {
        _rig.Bay.Cards[0] = Save(1);
        var plan = await _rig.PlanAsync(Place.Card(0));
        _rig.Bay.CardInfoStatus = BayWire.StatusIo;

        var result = await _rig.RunAsync(plan);

        Assert.Equal((CardNewsKind.Error, "Loadout couldn't copy 3 files"), (result.News.Kind, result.News.Headline));
        Assert.Equal(["SAVE\\"], _rig.OnDisk());
    }

    [Fact]
    public async Task ACardsFolderThatGivesAnErrorDoesntEndTheCopy()
    {
        _rig.Bay.Cards[0] = Save(1);
        var plan = await _rig.PlanAsync(Place.Card(0));
        _rig.Bay.PathListStatus = _ => BayWire.StatusIo;
        _rig.Bay.FailListingAfter(1);

        Assert.Equal((CardNewsKind.Ok, "Copied SAVE to this PC", In), Said(await _rig.RunAsync(plan)));
    }

    [Fact]
    public async Task AStickWhoseRoomCantBeCountedStillCopies()
    {
        _rig.Put("mass0:/a.bin");
        var plan = await _rig.PlanAsync(Place.Stick);
        _rig.Bay.PlaceSpaceStatus = BayWire.StatusIo;

        Assert.Equal((CardNewsKind.Ok, "Copied a.bin to this PC", In), Said(await _rig.RunAsync(plan)));
        Assert.DoesNotContain(BayWire.CommandPlaceSpace, _rig.Bay.Commands);
    }

    private string[] Looks() => [.. _rig.Bay.PathRequests.Where(request => request.Command == BayWire.CommandPathBrowse).Select(request => request.Path)];

    [Fact]
    public async Task TheStickIsLookedAtInTheSmallestFolderAtHand()
    {
        for (var i = 0; i < 100; i++)
        {
            _rig.Put($"mass0:/APPS/{i:00}.bin", 1);
        }

        _rig.Put("mass0:/APPS/few/a.bin");
        _rig.Put("mass0:/APPS/few/b.bin");
        _rig.Put("mass0:/x");
        _rig.Put("mass0:/y");
        _rig.Put("mass0:/z");

        await _rig.RunAsync(await _rig.PlanAsync(await _rig.ReadAsync(Place.Stick, "APPS"), ["few", "00.bin"]));
        Assert.Equal(Enumerable.Repeat("mass0:/APPS/few", 4), Looks());

        // Without a small one among those the plan listed, the stick's top folder, listed once more to see that it is small.
        Clear();
        await _rig.RunAsync(await _rig.PlanAsync(await _rig.ReadAsync(Place.Stick, "APPS"), ["00.bin", "01.bin"]));
        Assert.Equal(Enumerable.Repeat("mass0:/", 4), Looks());
    }

    [Fact]
    public async Task AFolderOfTheStickThatDoesntListIsntTheOneLookedAt()
    {
        _rig.Put("mass0:/few/a.bin");
        _rig.Put("mass0:/b.bin");
        _rig.Put("mass0:/c.bin");
        var plan = await _rig.PlanAsync(Place.Stick);
        _rig.Bay.PathListStatus = path => path.EndsWith("few", StringComparison.Ordinal) ? BayWire.StatusIo : 0;

        Assert.Equal((CardNewsKind.Ok, "Copied 3 items to this PC", In), Said(await _rig.RunAsync(plan)));
        Assert.Single(Looks(), path => path.EndsWith("few", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheLooksAtTheStickArentInTheTimeOfTheCopy()
    {
        _rig.PutSize("mass0:/a.bin", 100 * Chunk);
        _rig.PutSize("mass0:/b.bin", 100 * Chunk);
        var plan = await _rig.PlanAsync(Place.Stick);
        _rig.Bay.Takes = (command, _) => TimeSpan.FromSeconds(command == BayWire.CommandPathRead ? 0.25 : 20);

        await _rig.RunAsync(plan);

        // The speed learnt, the time left, and the bar, which waits for the copy's own first second.
        Assert.Equal(100_000_000 / (100 * Chunk / 25.0), _rig.Time.Of(TransferWay.FromStick, 100_000_000, 0).TotalSeconds, 0.01);
        Assert.All(_rig.Told, news => Assert.Contains("less than a minute", news.Detail, StringComparison.Ordinal));
        Assert.Null(_rig.Told[1].Percent);
    }

    // --- Old files on this PC ---

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    [InlineData(typeof(OperationCanceledException))]
    [InlineData(typeof(COMException))]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(null)]
    public async Task AnOldFileThatStaysLeavesBothFiles(Type? failure)
    {
        var bytes = _rig.Put("hdd0:+OPL/a.bin");
        _rig.Put("hdd0:+OPL/b.bin");
        _rig.OnPc("a.bin");
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        _rig.Recycle = _ =>
        {
            if (failure is not null)
            {
                throw (Exception)Activator.CreateInstance(failure)!;
            }
        };

        var result = await _rig.RunAsync(plan, OnPcAlready.Replace);

        Assert.Equal(
            (CardNewsKind.Warn, "Copied 2 items to this PC",
                In + " The old a.bin couldn't be replaced, as another program may have it open: the copy is a (2).bin."),
            Said(result));
        Assert.Equal(["a (2).bin", "a.bin", "b.bin"], _rig.OnDisk());
        Assert.Equal("old", _rig.Text("a.bin"));
        Assert.Equal(bytes, _rig.Bytes("a (2).bin"));
    }

    [Fact]
    public async Task SeveralOldFilesThatStayAreToldTogether()
    {
        foreach (var name in new[] { "AUX", "a.bin" })
        {
            _rig.Put("hdd0:+OPL/" + name);
            _rig.OnPc(name == "AUX" ? "_AUX" : name);
        }

        var plan = await _rig.PlanAsync(CopyRig.Opl);
        _rig.Recycle = _ => { };

        var result = await _rig.RunAsync(plan, OnPcAlready.Replace);

        Assert.StartsWith(
            In + " 2 files couldn't be replaced, as other programs may have them open. The copies have other names: ", result.News.Detail, StringComparison.Ordinal);
        Assert.Contains("a.bin is a (2).bin", result.News.Detail, StringComparison.Ordinal);
        Assert.Contains("AUX is _AUX (2)", result.News.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("Some names", result.News.Detail, StringComparison.Ordinal);
    }

    // A drive without a Recycle Bin: the old file is deleted while a player has it open, and keeps its name until that closes it.
    [Fact]
    public async Task AnOldFileThatGoesOnlyWhenItIsClosedNeverTakesTheNewOneWithIt()
    {
        var bytes = _rig.Put("hdd0:+OPL/a.bin");
        _rig.OnPc("a.bin");
        _rig.HasRecycleBin = false;
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        var pending = false;
        FilesResult result;
        using (new FileStream(Path.Combine(_rig.To, "a.bin"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            _rig.Recycle = files =>
            {
                DeleteTheOldWay(files[0]);
                pending = Directory.GetFiles(_rig.To, "a.bin").Length == 1;
            };
            result = await _rig.RunAsync(plan, OnPcAlready.Replace);
        }

        Assert.True(pending);
        Assert.Equal(["a (2).bin"], _rig.OnDisk());
        Assert.Equal(bytes, _rig.Bytes("a (2).bin"));
        Assert.Equal(CardNewsKind.Warn, result.News.Kind);
        Assert.Contains("the copy is a (2).bin.", result.News.Detail, StringComparison.Ordinal);
    }

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int kind, byte[] info, int size);

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    // FileDispositionInfo, as FAT32 and exFAT delete: the name stays until the last program closes the file.
    private static void DeleteTheOldWay(string file)
    {
        const uint delete = 0x00010000;
        const uint openExisting = 3;
        using var handle = CreateFile(file, delete, 7, IntPtr.Zero, openExisting, 0, IntPtr.Zero);
        Assert.False(handle.IsInvalid);
        Assert.True(SetFileInformationByHandle(handle, 4, [1], 1));
    }

    // Windows lets nothing be made in a folder, or get a name there, until this is disposed.
    private sealed class Denied : IDisposable
    {
        private readonly DirectoryInfo _folder;
        private readonly FileSystemAccessRule _rule;

        public Denied(string folder, FileSystemRights rights)
        {
            _folder = new DirectoryInfo(folder);
            _rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, rights, AccessControlType.Deny);
            var all = _folder.GetAccessControl();
            all.AddAccessRule(_rule);
            _folder.SetAccessControl(all);
        }

        public void Dispose()
        {
            var all = _folder.GetAccessControl();
            all.RemoveAccessRule(_rule);
            _folder.SetAccessControl(all);
        }
    }

    // ERROR_ACCESS_DENIED, ERROR_SHARING_VIOLATION, ERROR_DISK_FULL, ERROR_NOT_READY, ERROR_NETNAME_DELETED, ERROR_PATH_NOT_FOUND.
    public static TheoryData<int> RenameFailures { get; } = [5, 32, 112, 21, 64, 3];

    private static IOException Windows(int error) => new("Windows' error " + error, unchecked((int)0x80070000) | error);

    // The new file gets its number before anything happens to the old one.
    [Theory]
    [MemberData(nameof(RenameFailures))]
    public async Task ACopyThatCanGetNoNameLeavesTheOldFile(int error)
    {
        _rig.Put("hdd0:+OPL/a.bin");
        _rig.OnPc("a.bin");
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        _rig.Rename = (_, _) => throw Windows(error);

        var result = await _rig.RunAsync(plan, OnPcAlready.Replace);

        Assert.Equal(CardNewsKind.Error, result.News.Kind);
        Assert.Contains("Nothing was copied.", result.News.Detail, StringComparison.Ordinal);
        Assert.Empty(_rig.Recycled);
        Assert.Equal(["a.bin"], _rig.OnDisk());
        Assert.Equal("old", _rig.Text("a.bin"));
    }

    // Whatever fails once the old file went, or was to go, the new one is whole under a name no sweep takes.
    [Theory]
    [MemberData(nameof(RenameFailures))]
    public async Task ACopyThatCantTakeTheOldFilesNameKeepsItsNumber(int error)
    {
        var bytes = _rig.Put("hdd0:+OPL/a.bin");
        _rig.OnPc("a.bin");
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        var names = new List<string>();
        _rig.Rename = (file, path) =>
        {
            names.Add(Path.GetFileName(path) + (File.Exists(Path.Combine(_rig.To, "a.bin")) ? " beside the old one" : string.Empty));
            return names.Count == 2 ? throw Windows(error) : PcFile.TryRename(file, path);
        };

        var result = await _rig.RunAsync(plan, OnPcAlready.Replace);

        Assert.Equal(["a (2).bin beside the old one", "a.bin"], names);
        Assert.Equal(["a (2).bin"], _rig.OnDisk());
        Assert.Equal(bytes, _rig.Bytes("a (2).bin"));
        Assert.Equal(CardNewsKind.Warn, result.News.Kind);
        Assert.Equal(In + " The new a.bin is saved as a (2).bin, as its own name couldn't be used.", result.News.Detail);
        Assert.Equal(Path.Combine(_rig.To, "a (2).bin"), result.ShowOnPc);
    }

    [Fact]
    public async Task OldFilesThatWentAndOnesThatStayAreToldApart()
    {
        foreach (var name in new[] { "a.bin", "b.bin", "c.bin" })
        {
            _rig.Put("hdd0:+OPL/" + name);
            _rig.OnPc(name);
        }

        var plan = await _rig.PlanAsync(CopyRig.Opl);
        _rig.Recycle = files =>
        {
            if (!files[0].EndsWith("a.bin", StringComparison.Ordinal))
            {
                File.Delete(files[0]);
            }
        };
        _rig.Rename = (file, path) => !path.Contains('(', StringComparison.Ordinal) ? throw Windows(5) : PcFile.TryRename(file, path);

        var result = await _rig.RunAsync(plan, OnPcAlready.Replace);

        Assert.Equal(
            In + " The old a.bin couldn't be replaced, as another program may have it open: the copy is a (2).bin."
            + " 2 new files are saved under other names, as their own couldn't be used: b.bin is b (2).bin and c.bin is c (2).bin.",
            result.News.Detail);
    }

    // The folder copied to is a link that goes as the old file does, and is back for the next copy, years later.
    [Fact]
    public async Task ADriveGoneAsTheOldFileWentLeavesTheNewOneForGood()
    {
        var bytes = _rig.Put("hdd0:+OPL/a.bin");
        _rig.Put("hdd0:+OPL/b.bin");
        var real = _rig.Beside("real");
        Directory.Delete(_rig.To);
        Link(string.Empty, real);
        _rig.OnPc("a.bin");
        var plan = await _rig.PlanAsync(CopyRig.Opl, names: ["a.bin"]);
        _rig.Recycle = files =>
        {
            File.Delete(files[0]);
            Directory.Delete(_rig.To);
        };

        var result = await _rig.RunAsync(plan, OnPcAlready.Replace);

        Assert.Contains(" is saved as a (2).bin, ", result.News.Detail, StringComparison.Ordinal);
        Link(string.Empty, real);
        _rig.Clock.Advance(TimeSpan.FromDays(400));
        await _rig.RunAsync(await _rig.PlanAsync(CopyRig.Opl, names: ["b.bin"]));
        Assert.Equal(["a (2).bin", "b.bin"], _rig.OnDisk());
        Assert.Equal(bytes, _rig.Bytes("a (2).bin"));
    }

    // A number that is taken, by a file there or by another of the copy, is never the one.
    [Fact]
    public async Task TheNumberBeforeAReplaceIsNobodys()
    {
        var first = _rig.Put("hdd0:+OPL/a.bin", seed: 1);
        var second = _rig.Put("hdd0:+OPL/a (2).bin", seed: 2);
        _rig.OnPc("a.bin");
        _rig.OnPc("a (3).bin", "mine");
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        var names = new List<string>();
        _rig.Rename = (file, path) =>
        {
            names.Add(Path.GetFileName(path));
            return PcFile.TryRename(file, path);
        };

        var result = await _rig.RunAsync(plan, OnPcAlready.Replace);

        Assert.Equal((CardNewsKind.Ok, In), (result.News.Kind, result.News.Detail));
        Assert.Equal(["a (2).bin", "a (3).bin", "a.bin"], _rig.OnDisk());
        Assert.Equal((first, second), (_rig.Bytes("a.bin"), _rig.Bytes("a (2).bin")), Same);
        Assert.Equal("mine", _rig.Text("a (3).bin"));
        Assert.Equal(["a (3).bin", "a (4).bin", "a.bin"], names.Where(name => name != "a (2).bin"));
        Assert.Equal([("a.bin", "old")], _rig.Recycled);
    }

    private static bool Same((byte[], byte[]) one, (byte[], byte[]) other) => one.Item1.SequenceEqual(other.Item1) && one.Item2.SequenceEqual(other.Item2);

    // A Cancel while the old file goes ends the copy after this file, which has its name then.
    [Fact]
    public async Task ACancelAsTheOldFileGoesLeavesTheNewOneInItsPlace()
    {
        var bytes = _rig.Put("hdd0:+OPL/a.bin");
        _rig.Put("hdd0:+OPL/b.bin");
        _rig.OnPc("a.bin");
        var plan = await _rig.PlanAsync(CopyRig.Opl, names: ["a.bin", "b.bin"]);
        using var cancel = new CancellationTokenSource();
        _rig.Recycle = files =>
        {
            File.Delete(files[0]);
            cancel.Cancel();
        };

        var result = await _rig.RunAsync(plan, OnPcAlready.Replace, cancel.Token);

        Assert.Equal("Copy stopped", result.News.Headline);
        Assert.Equal(["a.bin"], _rig.OnDisk());
        Assert.Equal(bytes, _rig.Bytes("a.bin"));
    }

    [Fact]
    public async Task ARenameWindowsRefusesIsNoCopy()
    {
        _rig.Put("hdd0:+OPL/a.bin");
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        Denied? denied = null;
        _rig.Through = file =>
        {
            denied = new Denied(_rig.To, FileSystemRights.CreateFiles);
            return file;
        };

        FilesResult result;
        try
        {
            result = await _rig.RunAsync(plan);
        }
        finally
        {
            denied?.Dispose();
        }

        Assert.Equal((CardNewsKind.Error, "Loadout couldn't write a.bin on this PC"), (result.News.Kind, result.News.Headline));
        Assert.EndsWith(" Nothing was copied.", result.News.Detail, StringComparison.Ordinal);
        Assert.Empty(_rig.OnDisk());
        Assert.Null(result.ShowOnPc);
    }

    [Fact]
    public async Task AnOldFileGoneSinceTheQuestionIsNoTrouble()
    {
        _rig.Put("hdd0:+OPL/a.bin");
        _rig.OnPc("a.bin");
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        File.Delete(Path.Combine(_rig.To, "a.bin"));

        Assert.Equal((CardNewsKind.Ok, "Copied a.bin to this PC", In), Said(await _rig.RunAsync(plan, OnPcAlready.Replace)));
        Assert.Equal(["a.bin"], _rig.OnDisk());
        Assert.Empty(_rig.Recycled);
    }

    // The folder asked about is a file now, and "X (2)" is there with a file of the same name.
    [Theory]
    [InlineData(OnPcAlready.Replace)]
    [InlineData(OnPcAlready.KeepBoth)]
    [InlineData(OnPcAlready.Skip)]
    public async Task AFileInAnotherFolderThanTheQuestionsIsNeverReplaced(OnPcAlready already)
    {
        var bytes = _rig.Put("hdd0:+OPL/X/deep/a.cfg");
        _rig.OnPc("X\\deep\\a.cfg", "old");
        _rig.OnPc("X (2)\\deep\\a.cfg", "old");
        var when = File.GetLastWriteTimeUtc(Path.Combine(_rig.To, "X\\deep\\a.cfg"));
        File.SetLastWriteTimeUtc(Path.Combine(_rig.To, "X (2)\\deep\\a.cfg"), when);
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        Directory.Delete(Path.Combine(_rig.To, "X"), recursive: true);
        _rig.OnPc("X", "a file now");

        var result = await _rig.RunAsync(plan, already);

        Assert.Empty(_rig.Recycled);
        Assert.Equal("old", _rig.Text("X (2)\\deep\\a.cfg"));
        Assert.Equal(bytes, _rig.Bytes("X (2)\\deep\\a (2).cfg"));
        Assert.StartsWith(In, result.News.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("skipped", result.News.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnOldFileThatIsAnotherSinceTheQuestionStays()
    {
        var bytes = _rig.Put("hdd0:+OPL/a.bin");
        _rig.OnPc("a.bin");
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        _rig.OnPc("a.bin", "edited since");

        var result = await _rig.RunAsync(plan, OnPcAlready.Replace);

        Assert.Empty(_rig.Recycled);
        Assert.Equal("edited since", _rig.Text("a.bin"));
        Assert.Equal(bytes, _rig.Bytes("a (2).bin"));
        Assert.Equal((CardNewsKind.Ok, "Copied a.bin to this PC", In + " a.bin is named a (2).bin on this PC."), Said(result));
    }

    // --- The question ---

    private void Link(string name, string target)
    {
        // A junction needs no rights.
        var link = Path.Combine(_rig.To, name);
        using var made = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, target]) { CreateNoWindow = true, RedirectStandardOutput = true })!;
        Assert.True(made.WaitForExit(20_000));
        Assert.True(Directory.Exists(link));
    }

    [Fact]
    public async Task TheRecycleBinIsAskedForWhereTheOldFileIs()
    {
        var other = _rig.Beside("other");
        File.WriteAllText(Path.Combine(other, "a.cfg"), "old");
        Link("CFG", other);
        _rig.Put("hdd0:+OPL/CFG/a.cfg");
        _rig.Put("hdd0:+OPL/b.bin");
        _rig.OnPc("b.bin");
        _rig.Bins = folder => !folder.EndsWith("other", StringComparison.Ordinal);

        var question = (await _rig.PlanAsync(CopyRig.Opl)).Question!;

        Assert.Equal("Replace them (the old ones are deleted for good: this drive has no Recycle Bin)", question.Picker!.Options[0]);
        Assert.Equal(
            "Replace it (the old one goes to the Recycle Bin)", (await _rig.PlanAsync(CopyRig.Opl, names: ["b.bin"])).Question!.Picker!.Options[0]);
    }

    [Fact]
    public async Task TheRoomIsLookedForWhereALinkLeads()
    {
        Link("CFG", _rig.Beside("other"));
        _rig.Put("hdd0:+OPL/CFG/deep/a.cfg", 5000);
        var asked = new List<string>();
        _rig.FreeIn = folder =>
        {
            asked.Add(folder);
            return 1L << 30;
        };

        Assert.Null((await _rig.PlanAsync(CopyRig.Opl)).Refusal);
        Assert.Equal([Path.Combine(_rig.To, "CFG")], asked);

        _rig.FreeIn = _ => 4096;
        Assert.Contains("needs 8 KB", (await _rig.PlanAsync(CopyRig.Opl)).Refusal!.News.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutARecycleBinTheOldFilesRoomIsUsedAgain()
    {
        for (var i = 0; i < 10; i++)
        {
            _rig.PutSize($"hdd0:+OPL/{i}.bin", 40_960);
            _rig.OnPc($"{i}.bin", new string('x', 40_960));
        }

        _rig.HasRecycleBin = false;
        _rig.Free = 40_960;
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        Assert.Null(plan.Refusal);
        Assert.True(plan.Question!.Show!(FileAnswer.Yes).CanConfirm);
        Assert.False(plan.Question.Show(new FileAnswer(1, 0, string.Empty)).CanConfirm);

        // Each new one is whole beside its old one first.
        _rig.Free = 40_959;
        Assert.NotNull((await _rig.PlanAsync(CopyRig.Opl)).Refusal);

        // A Recycle Bin keeps them all.
        _rig.HasRecycleBin = true;
        _rig.Free = 409_599;
        Assert.NotNull((await _rig.PlanAsync(CopyRig.Opl)).Refusal);
    }

    [Fact]
    public void WindowsTellsAFoldersFreeRoomAlsoBeforeItIsMade()
    {
        var free = CopyToPc.FreeBytes(_rig.To);

        Assert.InRange(free!.Value, 1, new DriveInfo(Path.GetPathRoot(_rig.To)!).TotalSize);
        Assert.NotNull(CopyToPc.FreeBytes(Path.Combine(_rig.To, "not", "made")));
    }

    // --- This PC's side ---

    [Fact]
    public async Task AFolderWindowsRefusesIsToldWithItsFiles()
    {
        _rig.Put("hdd0:+OPL/CFG/a.cfg");
        _rig.Put("hdd0:+OPL/CFG/deep/b.cfg");
        _rig.Put("hdd0:+OPL/z.bin");
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        FilesResult result;
        using (new Denied(_rig.To, FileSystemRights.CreateDirectories))
        {
            result = await _rig.RunAsync(plan);
        }

        Assert.Equal((CardNewsKind.Error, "Loadout couldn't copy 2 files"), (result.News.Kind, result.News.Headline));
        Assert.StartsWith("CFG wasn't copied: Windows doesn't let Loadout change ", result.News.Detail, StringComparison.Ordinal);
        Assert.EndsWith("1 of 3 files are on this PC, in " + _rig.To + ".", result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(["z.bin"], _rig.OnDisk());
    }

    private void CreateFailsAt(int nth, Exception failure)
    {
        var made = 0;
        _rig.Create = file => ++made == nth ? throw failure : PcFile.Create(file);
    }

    [Fact]
    public async Task AFileWindowsRefusesToMakeIsToldAndCounted()
    {
        _rig.Put("hdd0:+OPL/a.bin");
        _rig.Put("hdd0:+OPL/b.bin");
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        CreateFailsAt(1, new UnauthorizedAccessException());

        var result = await _rig.RunAsync(plan);

        Assert.Equal((CardNewsKind.Error, "Loadout couldn't write a.bin on this PC"), (result.News.Kind, result.News.Headline));
        Assert.EndsWith("The other file was copied. " + In, result.News.Detail, StringComparison.Ordinal);
        Assert.Contains(_rig.Log.Recent, line => line.Contains("a.bin wasn't copied", StringComparison.Ordinal));

        Clear();
        _rig.Create = _ => throw new UnauthorizedAccessException();
        Assert.Equal("Loadout couldn't copy 2 files", (await _rig.RunAsync(plan)).News.Headline);
    }

    [Theory]
    [InlineData(112, "There isn't room on ")]
    [InlineData(1167, "The copy to this PC stopped")]
    [InlineData(51, "The copy to this PC stopped")]
    [InlineData(121, "The copy to this PC stopped")]
    [InlineData(1231, "The copy to this PC stopped")]
    public async Task ADriveFullOrGoneBeforeAFilesFirstByteEndsTheCopy(int error, string headline)
    {
        foreach (var name in new[] { "a", "b", "c" })
        {
            _rig.Put("hdd0:+OPL/" + name + ".bin");
        }

        var plan = await _rig.PlanAsync(CopyRig.Opl);
        CreateFailsAt(2, new IOException("Windows' own words", unchecked((int)0x80070000) | error));

        var result = await _rig.RunAsync(plan);

        Assert.StartsWith(headline, result.News.Headline, StringComparison.Ordinal);
        Assert.Contains("1 of 3 files are on this PC", result.News.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("half-copied", result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(["a.bin"], _rig.OnDisk());
    }

    [Fact]
    public async Task AFileThatFailedBeforeIsntTheHalfCopiedOne()
    {
        _rig.Put("hdd0:+OPL/a.bin");
        _rig.Put("hdd0:+OPL/b.bin");
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        _rig.Bay.PathReadStatus = _ => BayWire.StatusIo;
        CreateFailsAt(2, new IOException("Windows' own words", unchecked((int)0x80070070)));

        var result = await _rig.RunAsync(plan);

        Assert.StartsWith("There isn't room on ", result.News.Headline, StringComparison.Ordinal);
        Assert.Equal("Nothing was copied. a.bin wasn't copied: The hard disk gave an error at this file.", result.News.Detail);
    }

    [Fact]
    public async Task TheFolderCopiedToGoneInTheMiddleEndsTheCopy()
    {
        foreach (var name in new[] { "a", "b", "c" })
        {
            _rig.Put("hdd0:+OPL/" + name + ".bin");
        }

        var plan = await _rig.PlanAsync(CopyRig.Opl);
        var made = 0;
        _rig.Create = file =>
        {
            if (++made == 2)
            {
                Directory.Delete(_rig.To, recursive: true);
            }

            return PcFile.Create(file);
        };

        var result = await _rig.RunAsync(plan);

        Assert.Equal((CardNewsKind.Error, "The copy to this PC stopped"), (result.News.Kind, result.News.Headline));
        Assert.Equal(["hdd0:+OPL/a.bin"], _rig.Read());
    }

    [Fact]
    public async Task TheFolderCopiedToIsMade()
    {
        _rig.Put("hdd0:+OPL/a.bin");
        Directory.Delete(_rig.To);

        Assert.Equal((CardNewsKind.Ok, "Copied a.bin to this PC", In), Said(await _rig.RunAsync(await _rig.PlanAsync(CopyRig.Opl))));
        Assert.Equal(["a.bin"], _rig.OnDisk());
    }

    [Fact]
    public async Task DayOldUnfinishedCopiesInTheFilesBackupsFolderGo()
    {
        _rig.Put("hdd0:+OPL/a.bin");
        var day = Directory.CreateDirectory(Path.Combine(_rig.Kept, nameof(PcCopyKind.Deleted), "2026-01-02")).FullName;
        var old = Path.Combine(day, Guid.NewGuid().ToString("N") + BackupFiles.Partial);
        File.WriteAllText(old, "half");
        File.SetLastWriteTimeUtc(old, _rig.Clock.GetUtcNow().UtcDateTime - TimeSpan.FromHours(25));

        await _rig.RunAsync(await _rig.PlanAsync(CopyRig.Opl));

        Assert.False(File.Exists(old));
    }

    [Fact]
    public async Task AHalfCopiedFileThatStaysIsntSaidToBeDeleted()
    {
        _rig.Put("hdd0:+OPL/a.bin");
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        // Windows deletes no read-only file, as it can't one on a drive that is gone.
        _rig.Through = file =>
        {
            File.SetAttributes(file.SafeFileHandle, FileAttributes.ReadOnly);
            throw new IOException("Windows' own words", unchecked((int)0x80070000) | 1167);
        };

        var result = await _rig.RunAsync(plan);

        File.SetAttributes(Assert.Single(Directory.GetFiles(_rig.To)), FileAttributes.Normal);
        Assert.Equal(
            (CardNewsKind.Error, "The copy to this PC stopped",
                "This PC's drive " + Path.GetPathRoot(_rig.To)![..2] + " isn't there any more. Nothing was copied."),
            Said(result));
    }

    // --- What the end tells ---

    [Fact]
    public async Task ABadSpotIsTheDevicesErrorAndAFileThatChangedIsNot()
    {
        _rig.Put("hdd0:+OPL/bad.bin", 3 * Chunk);
        _rig.Put("hdd0:+OPL/ok.bin");
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        _rig.Bay.FailReads("hdd0:+OPL/bad.bin", Chunk);

        var result = await _rig.RunAsync(plan);

        Assert.Equal(
            (CardNewsKind.Error, "Loadout Bay couldn't read bad.bin", "The hard disk gave an error at this file. The other file was copied. " + In), Said(result));
        Assert.False(result.ReadAgain);

        Clear();
        _rig.Put("hdd0:+OPL/bad.bin", Chunk);
        result = await _rig.RunAsync(plan);
        Assert.StartsWith("bad.bin changed on the PS2 since Loadout listed it. ", result.News.Detail, StringComparison.Ordinal);
        Assert.True(result.ReadAgain);
    }

    [Fact]
    public async Task ACopyWithFailuresTeachesNoSpeed()
    {
        _rig.PutSize("mass0:/a.bin", 100 * Chunk);
        _rig.Put("mass0:/b.bin");
        _rig.Bay.Takes = (command, _) => command == BayWire.CommandPathRead ? TimeSpan.FromSeconds(0.25) : TimeSpan.Zero;
        _rig.Bay.PathReadStatus = path => path.EndsWith("b.bin", StringComparison.Ordinal) ? BayWire.StatusIo : 0;
        var before = _rig.Time.Of(TransferWay.FromStick, 100_000_000, 0);

        await _rig.RunAsync(await _rig.PlanAsync(Place.Stick));

        Assert.Equal(before, _rig.Time.Of(TransferWay.FromStick, 100_000_000, 0));
    }

    [Fact]
    public async Task NothingCopiedIsNeverToldAsCopied()
    {
        _rig.Put("hdd0:+OPL/CFG/a.cfg");
        _rig.Bay.PathFiles["hdd0:+OPL/CFG/raw[1].cfg"] = [1];
        _rig.OnPc("CFG\\a.cfg");

        var result = await _rig.RunAsync(await _rig.PlanAsync(CopyRig.Opl), OnPcAlready.Skip);

        Assert.Equal(
            (CardNewsKind.Warn, "Nothing was copied",
                "1 item wasn't copied: Loadout can't use its name (it may end in a space) or its long path. 1 file that was there already was skipped."),
            Said(result));
    }

    // A big file, a name left out, one skipped, a changed name and a failure, in a copy that stops and in one that ends.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheEndTellsAllThatWasntCopied(bool stops)
    {
        _rig.Put("hdd0:+OPL/AUX");
        _rig.Put("hdd0:+OPL/bad.bin");
        _rig.Put("hdd0:+OPL/last.bin");
        _rig.Put("hdd0:+OPL/there.bin");
        _rig.PutSize("hdd0:+OPL/Bully.iso", 5L << 30);
        _rig.Put("hdd0:+OPL/CFG/a.cfg");
        _rig.Bay.PathFiles["hdd0:+OPL/CFG/raw[1].cfg"] = [1];
        _rig.OnPc("there.bin");
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        // The last file last, whatever order the folder gives.
        Assert.Contains(plan.Entries.TakeWhile(entry => entry.Name != "last.bin"), entry => entry.Name == "CFG");
        plan = plan with { Entries = [.. plan.Entries.OrderBy(entry => entry.Name == "last.bin")] };
        _rig.Bay.PathReadStatus = path => path.EndsWith("bad.bin", StringComparison.Ordinal) ? BayWire.StatusIo
            : stops && path.EndsWith("last.bin", StringComparison.Ordinal) ? BayWire.StatusBusy : 0;

        var result = await _rig.RunAsync(plan, OnPcAlready.Skip);

        var said = result.News.Detail;
        Assert.Equal(stops ? "Loadout Bay is installing a game" : "Loadout Bay couldn't read bad.bin", result.News.Headline);
        Assert.Contains((stops ? "2" : "3") + " of 4 files are on this PC", said, StringComparison.Ordinal);
        Assert.Contains((stops ? "bad.bin wasn't copied: " : string.Empty) + "The hard disk gave an error at this file.", said, StringComparison.Ordinal);
        Assert.Contains("Bully.iso is 4 GB or more", said, StringComparison.Ordinal);
        Assert.Contains("1 item wasn't copied: Loadout can't use its name", said, StringComparison.Ordinal);
        Assert.Contains("1 file that was there already was skipped.", said, StringComparison.Ordinal);
        Assert.Contains("AUX is named _AUX on this PC.", said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASkippedFileIsToldBesideABigOne()
    {
        _rig.PutSize("hdd0:+OPL/Bully.iso", 5L << 30);
        _rig.Put("hdd0:+OPL/a.bin");
        _rig.Put("hdd0:+OPL/b.bin");
        _rig.OnPc("a.bin");

        var result = await _rig.RunAsync(await _rig.PlanAsync(CopyRig.Opl), OnPcAlready.Skip);

        Assert.EndsWith("only smaller files. 1 file that was there already was skipped.", result.News.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheHardDiskGoneIsToldAsSuch()
    {
        _rig.Put("hdd0:+OPL/a.bin");
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        _rig.Bay.PathReadStatus = _ => BayWire.StatusNoDevice;

        var result = await _rig.RunAsync(plan);

        Assert.Equal((CardNewsKind.Error, "The copy to this PC stopped"), (result.News.Kind, result.News.Headline));
        Assert.EndsWith(" Nothing was copied. The half-copied one, a.bin, was deleted.", result.News.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void EmptyFilesHaveABarAndTheRailNeverPassesTheLastFile()
    {
        var told = new List<CardNews>();
        var meter = new CopyMeter("x", _rig.Time, TransferWay.FromHardDisk, 12, 0, new Hears(told), _rig.Clock);
        meter.Begin();
        _rig.Clock.Advance(TimeSpan.FromSeconds(2));

        meter.Tell(3, 0);
        Assert.Equal((25.0, "Copying 4 of 12"), (told[^1].Percent!.Value, told[^1].RailLine));

        _rig.Clock.Advance(TimeSpan.FromSeconds(2));
        meter.Tell(12, 0);
        Assert.Equal((100.0, "Copying 12 of 12"), (told[^1].Percent!.Value, told[^1].RailLine));
    }

    private sealed class Hears(List<CardNews> told) : IProgress<CardNews>
    {
        public void Report(CardNews value) => told.Add(value);
    }
}
