using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;

namespace Loadout.Files;

/// <summary>Copy to this PC… as it runs (<see cref="FilesRunner.CopyToPcAsync"/>).</summary>
public sealed class FilesRunnerTests : IDisposable
{
    private const int Chunk = BayWire.FileReadChunkBytes;

    private static readonly string[] Three = ["a.bin", "b.bin", "c.bin"];

    private readonly CopyRig _rig = new();

    public void Dispose() => _rig.Dispose();

    private static (CardNewsKind, string, string) Said(FilesResult result) => (result.News.Kind, result.News.Headline, result.News.Detail);

    private string In => "In " + _rig.To + ".";

    // This PC's side of a copy may take longer than the 30 seconds after which Loadout Bay hangs up: a disk that wakes up, a share on a slow network, a
    // scanner that looks at each file.
    [Theory]
    [InlineData("the file is made")]
    [InlineData("the old one goes to the Recycle Bin")]
    [InlineData("it gets its name")]
    [InlineData("its bytes are written")]
    public async Task ACopyThatTakesLongOnThisPcKeepsTheConnection(string slow)
    {
        void Slow(string step)
        {
            if (step == slow)
            {
                _rig.IsBusyFor(TimeSpan.FromSeconds(40));
            }
        }

        var all = Three.Select((name, i) => _rig.Put("hdd0:+OPL/" + name, Chunk + 7, i)).ToList();
        _rig.OnPc("a.bin");
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        _rig.Bay.HangsUpWhenIdle = true;
        var recycle = _rig.Recycle;
        _rig.Create = file =>
        {
            Slow("the file is made");
            return PcFile.Create(file);
        };
        _rig.Recycle = files =>
        {
            Slow("the old one goes to the Recycle Bin");
            recycle(files);
        };
        _rig.Rename = (file, path) =>
        {
            Slow("it gets its name");
            return PcFile.TryRename(file, path);
        };
        _rig.Through = file => new FullStream(file, () =>
        {
            Slow("its bytes are written");
            return false;
        });

        var result = await _rig.RunAsync(plan, OnPcAlready.Replace);

        Assert.Equal((CardNewsKind.Ok, "Copied 3 items to this PC"), (result.News.Kind, result.News.Headline));
        Assert.Equal(all, Three.Select(_rig.Bytes));
        Assert.Single(_rig.Recycled);
    }

    [Fact]
    public async Task AFolderIsCopiedWholeWithItsDates()
    {
        var a = _rig.Put("hdd0:+OPL/CFG/a.cfg", (2 * Chunk) + 5, 1);
        var b = _rig.Put("hdd0:+OPL/CFG/deep/b.cfg", 0, 2);
        var odd = _rig.Put("hdd0:+OPL/CFG/Pok%C3%A9mon%5B1%5D.bin", 77, 3);
        _rig.Folder("hdd0:+OPL/CFG/empty");

        var result = await _rig.RunAsync(await _rig.PlanAsync(CopyRig.Opl));

        Assert.Equal((CardNewsKind.Ok, "Copied CFG to this PC", In), Said(result));
        Assert.Equal(["CFG\\", "CFG\\Pok\u00e9mon[1].bin", "CFG\\a.cfg", "CFG\\deep\\", "CFG\\deep\\b.cfg", "CFG\\empty\\"], _rig.OnDisk());
        Assert.Equal(a, _rig.Bytes("CFG\\a.cfg"));
        Assert.Equal(b, _rig.Bytes("CFG\\deep\\b.cfg"));
        Assert.Equal(odd, _rig.Bytes("CFG\\Pok\u00e9mon[1].bin"));
        Assert.Equal(_rig.Bay.PathClock, File.GetLastWriteTimeUtc(Path.Combine(_rig.To, "CFG", "a.cfg")));
        Assert.Equal(Path.Combine(_rig.To, "CFG"), result.ShowOnPc);
        Assert.False(result.ReadAgain);
        Assert.Null(_rig.Turn.Holder);
        Assert.Contains("Copied CFG to this PC. " + In, _rig.Log.Recent[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFileFromTheStickHasTheTimeItWasCopied()
    {
        _rig.Put("mass0:/a.bin");
        _rig.Put("mass0:/b.bin");
        var before = DateTime.UtcNow.AddMinutes(-1);

        var result = await _rig.RunAsync(await _rig.PlanAsync(Place.Stick));

        Assert.Equal((CardNewsKind.Ok, "Copied 2 items to this PC", In), Said(result));
        Assert.Equal(_rig.To, result.ShowOnPc);
        Assert.InRange(File.GetLastWriteTimeUtc(Path.Combine(_rig.To, "a.bin")), before, DateTime.UtcNow.AddMinutes(1));
    }

    [Fact]
    public async Task AMemoryCardsSaveIsCopied()
    {
        var when = new DateTime(2004, 3, 2, 1, 0, 0, DateTimeKind.Utc);
        _rig.Bay.Cards[0] = new FakeCard().WithFolder("SAVE").WithFile("SAVE/icon.sys", [1, 2, 3], when);

        var result = await _rig.RunAsync(await _rig.PlanAsync(Place.Card(0)));

        Assert.Equal((CardNewsKind.Ok, "Copied SAVE to this PC", In), Said(result));
        Assert.Equal([1, 2, 3], _rig.Bytes("SAVE\\icon.sys"));
        Assert.Equal(when, File.GetLastWriteTimeUtc(Path.Combine(_rig.To, "SAVE", "icon.sys")));
    }

    [Fact]
    public async Task NamesThatMeetAreAllCopiedAndTold()
    {
        var one = _rig.Put("hdd0:+OPL/SAVE", 10, 1);
        var two = _rig.Put("hdd0:+OPL/Save", 10, 2);
        _rig.Put("hdd0:+OPL/AUX");
        _rig.Put("hdd0:+OPL/BOOT.ELF", 10, 3);
        var part = _rig.Put("hdd0:+OPL/BOOT.ELF.part", 5, 4);

        var result = await _rig.RunAsync(await _rig.PlanAsync(CopyRig.Opl));

        Assert.Equal(["BOOT.ELF", "BOOT.ELF.part", "SAVE", "Save (2)", "_AUX"], _rig.OnDisk());
        Assert.Equal((one, two, part), (_rig.Bytes("SAVE"), _rig.Bytes("Save (2)"), _rig.Bytes("BOOT.ELF.part")), new BytesOf3());
        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        Assert.StartsWith(In + " Some names are different on this PC: ", result.News.Detail, StringComparison.Ordinal);
        Assert.Contains("AUX is _AUX", result.News.Detail, StringComparison.Ordinal);
        Assert.Contains("Save is Save (2)", result.News.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFileOfFourGigabytesOrMoreIsNamedAndTheOthersGoOn()
    {
        _rig.PutSize("mass0:/Bully.iso", 5L << 30);
        _rig.Put("mass0:/a.bin");

        var result = await _rig.RunAsync(await _rig.PlanAsync(Place.Stick));

        Assert.Equal(
            (CardNewsKind.Warn, "Copied 1 of 2 files to this PC", In + " Bully.iso is 4 GB or more, and Loadout Bay copies only smaller files."), Said(result));
        Assert.Equal(["a.bin"], _rig.OnDisk());
        Assert.Equal(["mass0:/a.bin"], _rig.Read());
    }

    [Fact]
    public async Task ItemsNoPathCanNameAreCounted()
    {
        _rig.Put("hdd0:+OPL/CFG/a.cfg");
        _rig.Bay.PathFiles["hdd0:+OPL/CFG/raw[1].cfg"] = [1];

        var result = await _rig.RunAsync(await _rig.PlanAsync(CopyRig.Opl));

        Assert.Equal(
            (CardNewsKind.Warn, "Copied CFG to this PC", In + " 1 item wasn't copied: Loadout can't use its name (it may end in a space) or its long path."), Said(result));
    }

    [Fact]
    public async Task TheOldFileGoesOnlyOnceTheNewOneIsWhole()
    {
        var bytes = _rig.Put("hdd0:+OPL/a.bin", (2 * Chunk) + 9);
        _rig.OnPc("a.bin");
        _rig.OnPc("mine.txt");
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        var recycle = _rig.Recycle;
        var whole = false;
        _rig.Recycle = files =>
        {
            Assert.Equal([Path.Combine(_rig.To, "a.bin")], files);
            whole = new FileInfo(Path.Combine(_rig.To, "a (2).bin")).Length == bytes.Length;
            Assert.Empty(Directory.GetFiles(_rig.To, "*" + BackupFiles.Partial));
            recycle(files);
        };

        var result = await _rig.RunAsync(plan, OnPcAlready.Replace);

        Assert.True(whole);
        Assert.Equal([("a.bin", "old")], _rig.Recycled);
        Assert.Equal((CardNewsKind.Ok, "Copied a.bin to this PC", In), Said(result));
        Assert.Equal(["a.bin", "mine.txt"], _rig.OnDisk());
        Assert.Equal(bytes, _rig.Bytes("a.bin"));
        Assert.Equal(Path.Combine(_rig.To, "a.bin"), result.ShowOnPc);
    }

    [Fact]
    public async Task AFileThatDoesntReadLeavesTheOldOne()
    {
        _rig.Put("hdd0:+OPL/a.bin", 3 * Chunk);
        _rig.OnPc("a.bin");
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        _rig.Bay.FailReads("hdd0:+OPL/a.bin", Chunk);

        var result = await _rig.RunAsync(plan, OnPcAlready.Replace);

        Assert.Equal(
            (CardNewsKind.Error, "Loadout Bay couldn't read a.bin",
                "The hard disk gave an error at this file. Nothing was copied."),
            Said(result));
        Assert.Equal((["a.bin"], "old", 0), (_rig.OnDisk(), _rig.Text("a.bin"), _rig.Recycled.Count), new Kept());
        Assert.Null(result.ShowOnPc);
    }

    [Fact]
    public async Task KeepBothNumbersTheCopies()
    {
        var bytes = _rig.Put("hdd0:+OPL/a.bin");
        _rig.Put("hdd0:+OPL/a (2).bin", 20);
        _rig.OnPc("a.bin");
        _rig.OnPc("a (3).bin");

        var result = await _rig.RunAsync(await _rig.PlanAsync(CopyRig.Opl), OnPcAlready.KeepBoth);

        Assert.Equal((CardNewsKind.Ok, "Copied 2 items to this PC", In), Said(result));
        Assert.Equal(["a (2).bin", "a (3).bin", "a (4).bin", "a.bin"], _rig.OnDisk());
        Assert.Equal(("old", "old"), (_rig.Text("a.bin"), _rig.Text("a (3).bin")));
        Assert.Equal(bytes, _rig.Bytes("a (4).bin"));
        Assert.Equal(20, _rig.Bytes("a (2).bin").Length);
        Assert.Empty(_rig.Recycled);
    }

    [Fact]
    public async Task SkippedFilesAreNotReadAndSaidSo()
    {
        _rig.Put("hdd0:+OPL/a.bin");
        _rig.Put("hdd0:+OPL/b.bin");
        _rig.Put("hdd0:+OPL/c.bin");
        _rig.OnPc("a.bin");
        _rig.OnPc("b.bin");

        var result = await _rig.RunAsync(await _rig.PlanAsync(CopyRig.Opl), OnPcAlready.Skip);

        Assert.Equal((CardNewsKind.Ok, "Copied 1 file to this PC", In + " 2 files that were there already were skipped."), Said(result));
        Assert.Equal(["hdd0:+OPL/c.bin"], _rig.Read());
        Assert.Equal("old", _rig.Text("a.bin"));
        Assert.StartsWith("0 of 1 file ", _rig.Told[0].Detail, StringComparison.Ordinal);

        result = await _rig.RunAsync(await _rig.PlanAsync(CopyRig.Opl), OnPcAlready.Skip);
        Assert.Equal((CardNewsKind.Info, "Nothing was copied", "The 3 files are in " + _rig.To + " already."), Said(result));
        Assert.Null(result.ShowOnPc);
    }

    [Theory]
    [InlineData(OnPcAlready.Replace)]
    [InlineData(OnPcAlready.KeepBoth)]
    [InlineData(OnPcAlready.Skip)]
    public async Task ANameTakenSinceTheQuestionIsNeverReplaced(OnPcAlready already)
    {
        _rig.Put("hdd0:+OPL/a.bin");
        _rig.Put("hdd0:+OPL/b.bin");
        _rig.Put("hdd0:+OPL/dir/c.bin");
        _rig.OnPc("a.bin");
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        _rig.OnPc("b.bin", "new here");
        _rig.OnPc("dir", "a file now");

        var result = await _rig.RunAsync(plan, already);

        Assert.Equal("new here", _rig.Text("b.bin"));
        Assert.Equal("a file now", _rig.Text("dir"));
        Assert.Contains("b (2).bin", _rig.OnDisk());
        Assert.Contains("dir (2)\\c.bin", _rig.OnDisk());
        Assert.DoesNotContain(_rig.Recycled, old => old.Name != "a.bin");
        Assert.Contains("b.bin is b (2).bin", result.News.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheDriveFullInTheMiddleEndsTheCopy()
    {
        foreach (var name in new[] { "a", "b", "c" })
        {
            _rig.Put("hdd0:+OPL/" + name + ".bin", 2 * Chunk);
        }

        _rig.OnPc("b.bin");
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        _rig.Through = file => new FullStream(file, () => _rig.Read().Contains("hdd0:+OPL/b.bin"));

        var result = await _rig.RunAsync(plan, OnPcAlready.Replace);

        Assert.Equal(
            (CardNewsKind.Error, "There isn't room on this PC's drive " + Path.GetPathRoot(_rig.To)![..2],
                "1 of 3 files are on this PC, in " + _rig.To + ". The half-copied one, b.bin, was deleted."),
            Said(result));
        Assert.Equal(["a.bin", "b.bin"], _rig.OnDisk());
        Assert.Equal("old", _rig.Text("b.bin"));
        Assert.Equal(["hdd0:+OPL/a.bin", "hdd0:+OPL/b.bin"], _rig.Read());
    }

    // Three files, the second of three chunks, stopped at each request of the copy in turn.
    private async Task<int> AtEachRequestAsync(Func<FilesResult, int, Task> check, Func<int, CancellationToken> stopAt, Place place, string prefix)
    {
        _rig.Put(prefix + "a.bin", 10, 1);
        _rig.Put(prefix + "b.bin", (2 * Chunk) + 1, 2);
        _rig.Put(prefix + "c.bin", 10, 3);
        for (var n = 1; ; n++)
        {
            foreach (var file in Directory.GetFiles(_rig.To))
            {
                File.Delete(file);
            }

            var plan = await _rig.PlanAsync(place);
            var result = await _rig.RunAsync(plan, ct: stopAt(n));
            _rig.Bay.BeforePathRequest = null;
            _rig.Bay.HangUpOn = null;
            if (result.News.Kind == CardNewsKind.Ok)
            {
                Assert.Equal(["a.bin", "b.bin", "c.bin"], _rig.OnDisk());
                return n - 1;
            }

            await check(result, n);
        }
    }

    // What is there after a copy that stopped: whole files alone, as many as it says.
    private string AssertCounted(FilesResult result)
    {
        var there = _rig.OnDisk();
        Assert.Equal(Three.Take(there.Length), there);
        Assert.All(there, name => Assert.Equal(_rig.Bay.PathFiles.Single(file => file.Key.EndsWith(name, StringComparison.Ordinal)).Value, _rig.Bytes(name)));
        var count = there.Length == 0 ? "Nothing was copied." : there.Length + " of 3 files are on this PC, in " + _rig.To + ".";
        Assert.StartsWith(count, result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(there.Length > 0, result.ShowOnPc is not null);
        return result.News.Detail[count.Length..].Trim();
    }

    [Fact]
    public async Task ACancelAtEachChunkKeepsTheFinishedFilesAlone()
    {
        var halves = 0;
        var stops = await AtEachRequestAsync(
            (result, _) =>
            {
                Assert.Equal((CardNewsKind.Warn, "Copy stopped"), (result.News.Kind, result.News.Headline));
                var rest = AssertCounted(result);
                Assert.True(rest is "" or "The half-copied one was deleted.", rest);
                halves += rest.Length > 0 ? 1 : 0;
                return Task.CompletedTask;
            },
            n =>
            {
                var cancel = new CancellationTokenSource();
                var seen = 0;
                _rig.Bay.BeforePathRequest = (_, _) =>
                {
                    if (++seen == n)
                    {
                        cancel.Cancel();
                    }
                };
                return cancel.Token;
            },
            CopyRig.Opl,
            "hdd0:+OPL/");

        // Each of the five reads: a file whose bytes were still on their way when it was pressed goes.
        Assert.Equal((5, 5), (stops, halves));
    }

    [Fact]
    public async Task ACancelBetweenTwoFilesLeavesNoHalfOne()
    {
        _rig.Put("hdd0:+OPL/a.bin");
        _rig.Put("hdd0:+OPL/b.bin");
        _rig.OnPc("a.bin");
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        using var cancel = new CancellationTokenSource();
        var recycle = _rig.Recycle;
        _rig.Recycle = files =>
        {
            recycle(files);
            cancel.Cancel();
        };

        // The old one went, so the new one, which is whole, takes its name before the copy stops.
        var result = await _rig.RunAsync(plan, OnPcAlready.Replace, cancel.Token);

        Assert.Equal((CardNewsKind.Warn, "Copy stopped", "1 of 2 files are on this PC, in " + _rig.To + "."), Said(result));
        Assert.Equal(["a.bin"], _rig.OnDisk());
        Assert.Equal(10, _rig.Bytes("a.bin").Length);
    }

    [Theory]
    [InlineData("hdd0:+OPL/")]
    [InlineData("mass0:/")]
    public async Task AConnectionLostAtEachReadKeepsTheFinishedFilesAlone(string prefix)
    {
        var stops = await AtEachRequestAsync(
            (result, n) =>
            {
                Assert.Equal((CardNewsKind.Error, "The copy stopped: the connection to Loadout Bay was lost"), (result.News.Kind, result.News.Headline));
                var half = n == 1 ? "a.bin" : n == 5 ? "c.bin" : "b.bin";
                Assert.Equal("The half-copied one, " + half + ", was deleted. Connect again to see what's there.", AssertCounted(result));
                Assert.True(result.ReadAgain);
                Assert.Null(_rig.Turn.Holder);
                return Task.CompletedTask;
            },
            n =>
            {
                _rig.Bay.HangUpOn = (BayWire.CommandPathRead, n);
                return CancellationToken.None;
            },
            prefix[0] == 'm' ? Place.Stick : CopyRig.Opl,
            prefix);

        Assert.Equal(5, stops);
    }

    [Fact]
    public async Task AFileThatGivesAnErrorIsNamedAndTheOthersGoOn()
    {
        _rig.Put("mass0:/APPS/a.bin", 10);
        _rig.Put("mass0:/APPS/b.bin", 3 * Chunk);
        _rig.Put("mass0:/APPS/c.bin", 10);
        var plan = await _rig.PlanAsync(Place.Stick);
        _rig.Bay.PathReadLimit = (path, offset) => path == "mass0:/APPS/b.bin" && offset >= Chunk ? 7 : null;

        var result = await _rig.RunAsync(plan);

        Assert.Equal(
            (CardNewsKind.Error, "Loadout Bay couldn't read APPS\\b.bin", "The USB stick gave an error at this file. The other files were copied. " + In), Said(result));
        Assert.Equal(["APPS\\", "APPS\\a.bin", "APPS\\c.bin"], _rig.OnDisk());
        Assert.False(result.ReadAgain);
        // Logs has the path and how far it came.
        Assert.Contains(_rig.Log.Recent, line => line.Contains("mass0:/APPS/b.bin", StringComparison.Ordinal));
        Assert.DoesNotContain("mass0:", _rig.Log.Recent[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task FilesThatChangedSinceTheListingAreNamedAndTheOthersGoOn()
    {
        foreach (var name in new[] { "gone", "grown", "ok", "short", "whole" })
        {
            _rig.Put("hdd0:+OPL/" + name + ".bin", 100);
        }

        var plan = await _rig.PlanAsync(CopyRig.Opl);
        _rig.Bay.PathFiles.Remove("hdd0:+OPL/gone.bin");
        _rig.Put("hdd0:+OPL/grown.bin", 101);
        _rig.Put("hdd0:+OPL/short.bin", 99);

        var result = await _rig.RunAsync(plan);

        Assert.Equal((CardNewsKind.Error, "Loadout couldn't copy 3 files"), (result.News.Kind, result.News.Headline));
        Assert.Contains("grown.bin wasn't copied: grown.bin changed on the PS2 since Loadout listed it.", result.News.Detail, StringComparison.Ordinal);
        Assert.Contains("gone.bin wasn't copied: ", result.News.Detail, StringComparison.Ordinal);
        Assert.Contains("short.bin wasn't copied: short.bin changed on the PS2 since Loadout listed it.", result.News.Detail, StringComparison.Ordinal);
        Assert.EndsWith("2 of 5 files are on this PC, in " + _rig.To + ".", result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(["ok.bin", "whole.bin"], _rig.OnDisk());
        Assert.True(result.ReadAgain);
    }

    [Fact]
    public async Task ManyFailuresAreCountedInTheNewsAndTheLog()
    {
        for (var i = 0; i < 30; i++)
        {
            _rig.Put($"hdd0:+OPL/{i:00}.bin");
        }

        var plan = await _rig.PlanAsync(CopyRig.Opl);
        _rig.Bay.PathReadStatus = _ => BayWire.StatusIo;

        var result = await _rig.RunAsync(plan);

        Assert.Equal("Loadout couldn't copy 30 files", result.News.Headline);
        Assert.Contains("02.bin wasn't copied: The hard disk gave an error at this file. Logs has 27 more. Nothing was copied.", result.News.Detail, StringComparison.Ordinal);
        Assert.Equal(22, _rig.Log.Recent.Count);
        Assert.Equal("And 10 more that weren't copied.", _rig.Log.Recent[1]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStickTakenOutEndsTheCopy(bool saidByTheRead)
    {
        _rig.Put("mass0:/a.bin");
        _rig.Put("mass0:/b.bin", 3 * Chunk);
        _rig.Put("mass0:/c.bin");
        var plan = await _rig.PlanAsync(Place.Stick);
        // Out before b.bin's second chunk: the read says so, or gives the driver's error and only the look after it says so.
        _rig.Bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathRead && path == "mass0:/b.bin" && _rig.Bay.PathReads.Count(read => read.Path == path) == 1)
            {
                _rig.Bay.PathListStatus = _ => BayWire.StatusNoDevice;
                _rig.Bay.PathReadStatus = _ => saidByTheRead ? BayWire.StatusNoDevice : BayWire.StatusIo;
            }
        };

        var result = await _rig.RunAsync(plan);

        Assert.Equal(
            (CardNewsKind.Error, "The USB stick isn't in the PS2 any more",
                "1 of 3 files are on this PC, in " + _rig.To + ". The half-copied one, b.bin, was deleted. Put it back, then Connect again."),
            Said(result));
        Assert.Equal(["a.bin"], _rig.OnDisk());
        Assert.True(result.ReadAgain);
    }

    // In the bytes of a read, which then gives those it had got: the next one finds nothing.
    [Theory]
    [InlineData("mass0:/", 1)]
    [InlineData("mass0:/", 3)]
    [InlineData("mc0:/", 1)]
    [InlineData("mc0:/", 3)]
    public async Task AStickOrCardTakenOutInTheMiddleOfAReadEndsTheCopy(string root, int request)
    {
        if (root == "mc0:/")
        {
            _rig.Bay.Cards[0] = new FakeCard().WithFile("a.bin", new byte[10], DateTime.UtcNow).WithFile("b.bin", new byte[3 * Chunk], DateTime.UtcNow);
        }
        else
        {
            _rig.Put("mass0:/a.bin");
            _rig.Put("mass0:/b.bin", 3 * Chunk);
        }

        var plan = await _rig.PlanAsync(Place.Of(root)!.Value.Place);
        _rig.Bay.TakenOutIn = (BayWire.CommandPathRead, request);

        var result = await _rig.RunAsync(plan);

        Assert.Equal((CardNewsKind.Error, (root == "mc0:/" ? "Memory card 1" : "The USB stick") + " isn't in the PS2 any more"), (result.News.Kind, result.News.Headline));
        Assert.Equal(request == 1 ? [] : ["a.bin"], _rig.OnDisk());
    }

    // The stick swapped right before the n-th command of the copy: every file kept is the first stick's, whenever it was.
    [Fact]
    public async Task AStickSwappedAtAnyMomentNeverGivesAFileOfTheOther()
    {
        var first = new Dictionary<string, byte[]>();
        for (var n = 1; ; n++)
        {
            foreach (var file in Directory.GetFiles(_rig.To))
            {
                File.Delete(file);
            }

            _rig.PutIn(CopyRig.Stick);
            first["a.bin"] = _rig.Put("mass0:/a.bin", 10, 1);
            first["b.bin"] = _rig.Put("mass0:/b.bin", (2 * Chunk) + 1, 2);
            first["c.bin"] = _rig.Put("mass0:/c.bin", 10, 3);
            var plan = await _rig.PlanAsync(Place.Stick);
            var (seen, swapped) = (0, false);
            _rig.Bay.BeforePathRequest = (_, _) =>
            {
                if (++seen == n)
                {
                    // The same names and sizes on another stick.
                    swapped = true;
                    _rig.PutIn(CopyRig.AnotherStick);
                    _rig.Put("mass0:/a.bin", 10, 11);
                    _rig.Put("mass0:/b.bin", (2 * Chunk) + 1, 12);
                    _rig.Put("mass0:/c.bin", 10, 13);
                }
            };

            var result = await _rig.RunAsync(plan);

            _rig.Bay.BeforePathRequest = null;
            Assert.All(_rig.OnDisk(), name => Assert.Equal(first[name], _rig.Bytes(name)));
            if (!swapped)
            {
                Assert.Equal(CardNewsKind.Ok, result.News.Kind);
                // One look before the first file, and one after each beside its reads.
                Assert.Equal(1 + (1 + 1) + (3 + 1) + (1 + 1), n - 1);
                return;
            }

            Assert.Equal((CardNewsKind.Warn, "The USB stick in the PS2 changed since Loadout read it"), (result.News.Kind, result.News.Headline));
            Assert.EndsWith("Check the files and try again.", result.News.Detail, StringComparison.Ordinal);
            var copied = _rig.OnDisk();
            Assert.Equal(copied.Length > 0, result.News.Detail.Contains(" came from the stick that was in before.", StringComparison.Ordinal));
            Assert.True(result.ReadAgain);
        }
    }

    [Fact]
    public async Task AnotherCardSinceTheQuestionCopiesNothing()
    {
        _rig.Bay.Cards[1] = new FakeCard().WithFile("a.bin", [1, 2, 3], new DateTime(2004, 3, 2, 1, 0, 0, DateTimeKind.Utc));
        var plan = await _rig.PlanAsync(Place.Card(1));
        _rig.Bay.Cards[1] = new FakeCard().WithFile("a.bin", [4, 5, 6], new DateTime(2005, 3, 2, 1, 0, 0, DateTimeKind.Utc));

        var result = await _rig.RunAsync(plan);

        Assert.Equal(
            (CardNewsKind.Warn, "Memory card 2 changed since Loadout read it", "Nothing was copied. Check the files and try again."), Said(result));
        Assert.Empty(_rig.OnDisk());

        _rig.Bay.Cards[1]!.TakenOut = true;
        result = await _rig.RunAsync(plan);
        Assert.Equal((CardNewsKind.Error, "Memory card 2 isn't in the PS2 any more", "Nothing was copied. Put it back, then Connect again."), Said(result));
    }

    [Fact]
    public async Task AnInstallThatBeganEndsTheCopy()
    {
        _rig.Put("hdd0:+OPL/a.bin");
        _rig.Put("hdd0:+OPL/b.bin");
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        _rig.Bay.PathReadStatus = path => path.EndsWith("b.bin", StringComparison.Ordinal) ? BayWire.StatusBusy : 0;

        var result = await _rig.RunAsync(plan);

        Assert.Equal(
            (CardNewsKind.Warn, "Loadout Bay is installing a game",
                "1 of 2 files are on this PC, in " + _rig.To + ". The half-copied one, b.bin, was deleted. Files can be copied when it's done."),
            Said(result));
    }

    [Fact]
    public async Task TheBusyLinesTellHowFarAndHowLong()
    {
        // 100 chunks at 1.25 s each.
        _rig.PutSize("mass0:/a.bin", 100 * Chunk);
        _rig.Bay.Takes = (command, _) => command == BayWire.CommandPathRead ? TimeSpan.FromSeconds(1.25) : TimeSpan.Zero;
        var plan = await _rig.PlanAsync(Place.Stick);

        await _rig.RunAsync(plan);

        var told = _rig.Told;
        Assert.All(told, news => Assert.Equal((CardNewsKind.Busy, "Copying a.bin to this PC", "Copying files"), (news.Kind, news.Headline, news.RailLine)));
        Assert.Equal(("0 of 1 file · less than a minute", null), (told[0].Detail, told[0].Percent));

        // From the first second on the bar, and from the fourth the time left by the copy's own speed.
        Assert.Equal([1.0, 2.0, 3.0], told.Skip(1).Take(3).Select(news => news.Percent!.Value));
        Assert.Equal("0 of 1 file · less than a minute", told[3].Detail);
        Assert.Equal("0 of 1 file · 256 KB of 6.3 MB · about 2 minutes left", told[4].Detail);
        Assert.Equal("0 of 1 file · 3.1 of 6.3 MB · about a minute left", told[50].Detail);
        Assert.EndsWith("less than a minute left", told[99].Detail, StringComparison.Ordinal);
        Assert.Equal(100.0, told[^1].Percent);
    }

    [Fact]
    public void ManySmallFilesStillToComeAreInTheTimeLeft()
    {
        // 10 MB in one file, then a thousand of 1 KB, each with its own 0.4 s: 1 % of the bytes, most of the time.
        var meter = new CopyMeter("x", _rig.Time, TransferWay.FromHardDisk, 1001, 11_024_000, new Hears(_rig.Told), _rig.Clock);
        meter.Begin();
        _rig.Clock.Advance(TimeSpan.FromSeconds(4));

        meter.Tell(1, 10_000_000);

        Assert.Equal("1 of 1,001 files · 9.5 of 11 MB · about 7 minutes left", _rig.Told[^1].Detail);
        Assert.Equal("0 of 1,001 files · about 7 minutes", _rig.Told[0].Detail);
    }

    // 1,000 files into a folder on a memory card, each as long as one took: the time left stood at "about 10 minutes" with more than 30 to go.
    [Theory]
    [InlineData(250, "about an hour left")]
    [InlineData(500, "about 55 minutes left")]
    [InlineData(750, "about 35 minutes left")]
    [InlineData(900, "about 15 minutes left")]
    public void TheTimeLeftToACardGoesByItsLastFiles(int behind, string left)
    {
        const int All = 1000;
        double Takes(int file) => 0.55 + (0.0085 * file);
        var meter = new CopyMeter("x", _rig.Time, TransferWay.ToCard, All, All * 100, new Hears(_rig.Told), _rig.Clock);
        meter.Begin();
        for (var file = 0; file < behind; file++)
        {
            _rig.Clock.Advance(TimeSpan.FromSeconds(Takes(file)));
            meter.Tell(file + 1, (file + 1) * 100);
        }

        var toGo = TimeSpan.FromSeconds(Enumerable.Range(behind, All - behind).Sum(Takes));
        Assert.Equal(left, TransferTime.Words(toGo) + " left");
        Assert.EndsWith(" · " + left, _rig.Told[^1].Detail, StringComparison.Ordinal);
    }

    // Two files of 3.5 MB: Loadout Bay writes each a second time on the card, in silence. The last minutes alone, seeing nothing but that, said "about 7
    // minutes left" with 2.6 to go.
    [Fact]
    public void TheTimeLeftOfTwoLargeFilesToACardNeverGrowsPastWhatIsLeft()
    {
        const int Size = 3_500_000;
        const double ASecond = 45_000;
        var all = 2 * ((2 * Size / ASecond) + 0.5);
        var meter = new CopyMeter("x", _rig.Time, TransferWay.ToCard, 2, 2 * Size, new Hears(_rig.Told), _rig.Clock);
        var ran = 0.0;
        meter.Begin();
        for (var file = 0; file < 2; file++)
        {
            for (var sent = 0; sent < Size;)
            {
                var chunk = Math.Min(32_768, Size - sent);
                sent += chunk;
                Runs(chunk / ASecond, file, sent);
            }

            Runs((Size / ASecond) + 0.5, file + 1, 0);
        }

        void Runs(double seconds, int files, int sent)
        {
            _rig.Clock.Advance(TimeSpan.FromSeconds(seconds));
            ran += seconds;
            meter.Tell(files, ((long)files * Size) + sent, force: true);
            var detail = _rig.Told[^1].Detail;
            if (detail.EndsWith(" left", StringComparison.Ordinal))
            {
                Assert.Contains(detail[(detail.LastIndexOf('·') + 2)..^5], Enumerable.Range(0, (int)(all - ran) + 60).Select(left => TransferTime.Words(TimeSpan.FromSeconds(left))));
            }
        }
    }

    // A card that gets slower than Loadout knows: the last minutes count, not the quick ones before them.
    [Fact]
    public void ACardThatGetsSlowIsToldByItsLastMinutes()
    {
        var meter = new CopyMeter("x", _rig.Time, TransferWay.ToCard, 200, 0, new Hears(_rig.Told), _rig.Clock);
        meter.Begin();
        for (var file = 0; file < 150; file++)
        {
            _rig.Clock.Advance(TimeSpan.FromSeconds(file < 120 ? 0.5 : 12));
            meter.Tell(file + 1, 0);
        }

        // 50 files of 12 s are 10 minutes; by the mean of all, 7 minutes behind them, it would be about 2.
        Assert.EndsWith(" · about 10 minutes left", _rig.Told[^1].Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheBusyLinesAreAQuarterOfASecondApart()
    {
        for (var i = 0; i < 12; i++)
        {
            _rig.Put($"hdd0:+OPL/{i:00}.bin", 100_000);
        }

        _rig.Bay.Takes = (command, _) => command == BayWire.CommandPathRead ? TimeSpan.FromSeconds(0.05) : TimeSpan.Zero;

        await _rig.RunAsync(await _rig.PlanAsync(CopyRig.Opl));

        // 24 reads of 0.05 s.
        Assert.InRange(_rig.Told.Count, 4, 6);
        Assert.Equal("Copying 12 items to this PC", _rig.Told[0].Headline);
        Assert.Equal(("0 of 12 files · less than a minute", "Copying 1 of 12"), (_rig.Told[0].Detail, _rig.Told[0].RailLine));
        Assert.All(_rig.Told.SkipLast(1), news => Assert.Null(news.Percent));
    }

    [Fact]
    public async Task TheSessionsSpeedIsLearnt()
    {
        _rig.PutSize("mass0:/a.bin", 100 * Chunk);
        _rig.PutSize("mass0:/b.bin", 100 * Chunk);
        _rig.Bay.Takes = (command, _) => command == BayWire.CommandPathRead ? TimeSpan.FromSeconds(0.25) : TimeSpan.Zero;
        var before = _rig.Time.Of(TransferWay.FromStick, 100_000_000, 0);
        var plan = await _rig.PlanAsync(Place.Stick);
        using var cancel = new CancellationTokenSource();
        _rig.Bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathRead && path == "mass0:/b.bin" && _rig.Bay.PathReads.Count(read => read.Path == path) == 60)
            {
                cancel.Cancel();
            }
        };

        // One stopped half-way in its second file says nothing: that file's time would count, and not its bytes. A file whose last chunk is full takes one read more, which finds its end.
        await _rig.RunAsync(plan, ct: cancel.Token);
        Assert.Equal(before, _rig.Time.Of(TransferWay.FromStick, 100_000_000, 0));

        _rig.Bay.BeforePathRequest = null;
        await _rig.RunAsync(plan);
        Assert.Equal(100_000_000 / (100 * Chunk / 25.0), _rig.Time.Of(TransferWay.FromStick, 100_000_000, 0).TotalSeconds, 0.01);
    }

    [Fact]
    public async Task TheCopyHoldsLoadoutBaysTurnForItsConnectionAlone()
    {
        _rig.Put("hdd0:+OPL/a.bin");
        var from = await _rig.ReadAsync(CopyRig.Opl);
        var held = new List<BayUse?>();
        _rig.Bay.BeforePathRequest = (command, _) => held.Add(_rig.Turn.Holder);
        var connections = _rig.Connections;

        var plan = await _rig.PlanAsync(from);
        Assert.Null(_rig.Turn.Holder);
        var other = await _rig.Turn.TakeAsync(BayUse.Artwork, CancellationToken.None);
        var copy = _rig.RunAsync(plan);
        await WaitForAsync(() => _rig.Told.Count > 0);
        Assert.Equal((BayTurn.Waiting, "Artwork is using it."), (_rig.Told[0].Headline, _rig.Told[0].Detail));
        Assert.Equal(connections + 1, _rig.Connections);
        other.Dispose();
        var result = await copy;

        Assert.Equal(CardNewsKind.Ok, result.News.Kind);
        Assert.NotEmpty(held);
        Assert.All(held, use => Assert.Equal(BayUse.FilesJob, use));
        Assert.Null(_rig.Turn.Holder);
        Assert.Equal(connections + 2, _rig.Connections);
    }

    [Fact]
    public async Task ACancelWhileItWaitsForItsTurnCopiesNothing()
    {
        _rig.Put("hdd0:+OPL/a.bin");
        var plan = await _rig.PlanAsync(CopyRig.Opl);
        using var other = await _rig.Turn.TakeAsync(BayUse.Artwork, CancellationToken.None);
        using var cancel = new CancellationTokenSource();
        var copy = _rig.RunAsync(plan, ct: cancel.Token);
        await cancel.CancelAsync();

        Assert.Equal((CardNewsKind.Warn, "Copy stopped", "Nothing was copied."), Said(await copy));
        Assert.Equal(BayUse.Artwork, _rig.Turn.Holder);
    }

    [Fact]
    public async Task APs2ThatDoesntAnswerIsTold()
    {
        _rig.Put("hdd0:+OPL/a.bin");
        var from = await _rig.ReadAsync(CopyRig.Opl);
        var plan = await _rig.PlanAsync(from);
        _rig.ConnectFails = new LoadoutBayException("Loadout Bay could not be reached.") { Unreachable = true };

        var result = await _rig.RunAsync(plan);
        Assert.Equal((CardNewsKind.Error, "Nothing was copied", "Loadout Bay could not be reached."), Said(result));
        Assert.Equal(Said(result), Said((await _rig.PlanAsync(from)).Refusal!));
        Assert.Null(_rig.Turn.Holder);
    }

    [Fact]
    public async Task WhatACrashLeftInTheFolderGoesAfterADay()
    {
        _rig.Put("hdd0:+OPL/CFG/a.bin");
        var old = Guid.NewGuid().ToString("N") + BackupFiles.Partial;
        var young = Guid.NewGuid().ToString("N") + BackupFiles.Partial;
        foreach (var name in new[] { old, young, "mine" + BackupFiles.Partial, "CFG\\" + old, "other\\" + old })
        {
            _rig.OnPc(name);
            File.SetLastWriteTimeUtc(Path.Combine(_rig.To, name), _rig.Clock.GetUtcNow().UtcDateTime - TimeSpan.FromHours(name == young ? 23 : 25));
        }

        await _rig.RunAsync(await _rig.PlanAsync(CopyRig.Opl));

        // Only by the name Loadout gives them, and only in the folders the copy went into.
        Assert.Equal(
            new[] { "CFG\\", "CFG\\a.bin", "mine" + BackupFiles.Partial, "other\\", "other\\" + old, young }.Order(StringComparer.Ordinal), _rig.OnDisk());
    }

    [Fact]
    public async Task ACopyThatAsksNeedsItsAnswerAndARefusedOneStaysRefused()
    {
        _rig.Put("hdd0:+OPL/a.bin");
        _rig.OnPc("a.bin");
        var asks = await _rig.PlanAsync(CopyRig.Opl);
        await Assert.ThrowsAsync<ArgumentNullException>(() => _rig.Runner.CopyToPcAsync(asks, null, new Progress<CardNews>(), CancellationToken.None));

        _rig.Free = 0;
        var refused = await _rig.PlanAsync(CopyRig.Opl);
        Assert.Same(refused.Refusal, await _rig.Runner.CopyToPcAsync(refused, null, new Progress<CardNews>(), CancellationToken.None));
        Assert.Equal("old", _rig.Text("a.bin"));
    }

    private sealed class Hears(List<CardNews> told) : IProgress<CardNews>
    {
        public void Report(CardNews value) => told.Add(value);
    }

    private static async Task WaitForAsync(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(done());
    }

    private sealed class BytesOf3 : IEqualityComparer<(byte[], byte[], byte[])>
    {
        public bool Equals((byte[], byte[], byte[]) x, (byte[], byte[], byte[]) y) =>
            x.Item1.SequenceEqual(y.Item1) && x.Item2.SequenceEqual(y.Item2) && x.Item3.SequenceEqual(y.Item3);

        public int GetHashCode((byte[], byte[], byte[]) obj) => 0;
    }

    private sealed class Kept : IEqualityComparer<(string[], string, int)>
    {
        public bool Equals((string[], string, int) x, (string[], string, int) y) => x.Item1.SequenceEqual(y.Item1) && x.Item2 == y.Item2 && x.Item3 == y.Item3;

        public int GetHashCode((string[], string, int) obj) => 0;
    }

    // A drive that fails a write once it is told to: full, or gone.
    private sealed class FullStream(Stream to, Func<bool> full) : Stream
    {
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
            if (full())
            {
                throw new IOException("Windows' own words", unchecked((int)0x80070070));
            }

            to.Write(buffer, offset, count);
        }
    }
}
