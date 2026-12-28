using System.Runtime.InteropServices;
using Loadout.Drives;
using Loadout.Fakes;

namespace Loadout.Bay;

/// <summary>
/// Loadout Bay put on a stick, which is a folder here: what is on it after each way the copy can end. No drive is written to.
/// </summary>
public sealed class BayStickCopyTests : IDisposable
{
    private const string Name = "loadout-bay.elf";
    private const string Bak = Name + ".bak";
    private const string Part = Name + ".part";
    private const string Own = Name + ".tmp";

    private static readonly byte[] New = Content(1, 200_000);
    private static readonly byte[] Old = Content(2, 180_000);
    private static readonly byte[] Older = Content(3, 170_000);

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-bay-stick-").FullName;
    private readonly DriveTarget _stick;

    public BayStickCopyTests()
    {
        _stick = Drive("STICK", 0x1111);
        Put("DVD/SLUS_200.02.Game.iso", Content(4, 50_000));
        Put("loadout-bay.cfg", Content(5, 60));
        Put("notes.tmp", Content(6, 70));
    }

    public void Dispose() => TempDirectory.Delete(_root);

    private DriveTarget Drive(string label, uint serial, string? folder = null) =>
        new((folder ?? Directory.CreateDirectory(Path.Combine(_root, "stick")).FullName) + "\\", label, "FAT32", 16L << 30, 8L << 30, serial, DriveKind.Usb);

    private static byte[] Content(int seed, int length)
    {
        var data = new byte[length];
        new Random(seed).NextBytes(data);
        return data;
    }

    private string At(string name) => Path.Combine(_stick.Root, name);

    private void Put(string name, byte[] content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(At(name))!);
        File.WriteAllBytes(At(name), content);
    }

    private byte[]? On(string name) => File.Exists(At(name)) ? File.ReadAllBytes(At(name)) : null;

    private BayStickResult Copy(BayStickCopy.StickFiles? files = null, CancellationToken stop = default, params DriveTarget[] plugged) =>
        BayStickCopy.Run(_stick, () => plugged.Length == 0 ? [_stick] : plugged, New, files ?? new BayStickCopy.StickFiles(), stop);

    // The person's own files, whatever happens to Loadout Bay's.
    private void AssertTheRestStands()
    {
        Assert.Equal(Content(4, 50_000), On("DVD/SLUS_200.02.Game.iso"));
        Assert.Equal(Content(5, 60), On("loadout-bay.cfg"));
        Assert.Equal(Content(6, 70), On("notes.tmp"));
        var names = Directory.EnumerateFileSystemEntries(_stick.Root).Select(path => Path.GetFileName(path)!);
        Assert.Empty(names.Except(["DVD", "loadout-bay.cfg", "notes.tmp", Name, Bak, Part, Own]));
    }

    [Fact]
    public void ItGoesToTheRootWithNothingElse()
    {
        Assert.Equal(new BayStickResult(BayStickOutcome.Copied), Copy());

        Assert.Equal(New, On(Name));
        Assert.Null(On(Bak));
        Assert.Null(On(Own));
        AssertTheRestStands();
    }

    [Fact]
    public void TheOldOneStaysAsTheBak()
    {
        Put(Name, Old);
        Put(Bak, Older);
        File.SetAttributes(At(Name), FileAttributes.ReadOnly);
        File.SetAttributes(At(Bak), FileAttributes.ReadOnly);

        Assert.Equal(BayStickOutcome.Copied, Copy().Outcome);

        Assert.Equal((New, Old), (On(Name)!, On(Bak)!), Same);
        Assert.Null(On(Own));

        // A read-only one would stop the PS2's next update of its own.
        Assert.False(File.GetAttributes(At(Name)).HasFlag(FileAttributes.ReadOnly));
        Assert.False(File.GetAttributes(At(Bak)).HasFlag(FileAttributes.ReadOnly));
        AssertTheRestStands();
    }

    // As a virus scanner looks at the file just written, or File Explorer at the old one: the copy waits for it a moment.
    [Theory]
    [InlineData(Own)]
    [InlineData(Name)]
    public void AFileBeingLookedAtIsPutInPlaceOnceThatIsDone(string looked)
    {
        Put(Name, Old);
        var files = new Looked(At(looked));

        Assert.Equal(new BayStickResult(BayStickOutcome.Copied), Copy(files));

        Assert.True(files.Held);
        Assert.Equal(New, On(Name));
        Assert.Equal(Old, On(Bak));
        Assert.Null(On(Own));
        AssertTheRestStands();
    }

    [Fact]
    public void TheSameFileIsntWrittenAgain()
    {
        Put(Name, New);
        Put(Bak, Older);
        var before = File.GetLastWriteTimeUtc(At(Name));
        var files = new Steps();

        Assert.Equal(BayStickOutcome.Already, Copy(files).Outcome);

        Assert.DoesNotContain(files.Done, step => step is "Write" or "Move" or "Delete");
        Assert.Equal((New, Older), (On(Name)!, On(Bak)!), Same);
        Assert.Equal(before, File.GetLastWriteTimeUtc(At(Name)));

        // One of the same size that isn't the same is replaced.
        var other = (byte[])New.Clone();
        other[^1] ^= 1;
        Put(Name, other);
        Assert.Equal(BayStickOutcome.Copied, Copy().Outcome);
        Assert.Equal((New, other), (On(Name)!, On(Bak)!), Same);
    }

    // The stick is looked at again as Copy is pressed: by its letter and the volume in it.
    [Fact]
    public void NothingIsWrittenToAStickThePersonDidntChoose()
    {
        Put(Name, Old);
        var files = new Steps();

        // Another stick at the same letter; the same stick at another letter; none; and one that isn't in the list any more.
        foreach (var plugged in new[] { _stick with { VolumeSerial = 0x2222 }, _stick with { Root = _root + "\\" }, Drive("CARD", 0x3333, Directory.CreateDirectory(Path.Combine(_root, "card")).FullName), _stick with { IsFixedDisk = true, FileSystem = "NTFS" } })
        {
            Assert.Equal(BayStickOutcome.PulledOut, Copy(files, default, plugged).Outcome);
        }

        Assert.Empty(files.Done);
        Assert.Equal(Old, On(Name));
        Assert.Null(On(Bak));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(_root, "card")));
        AssertTheRestStands();
    }

    // Pulled out before, in the middle of or after any step: loadout-bay.elf is a whole one or isn't there, and the old one is somewhere. A second
    // try then ends as a first one does.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void CutAfterEachStepTheStickHoldsWholeFilesAndASecondTryEndsWell(bool hasOld, bool hasOlder)
    {
        var steps = new Steps();
        var all = 0;
        for (var cut = 0; cut <= all; cut++)
        {
            foreach (var how in new[] { Cut.Before, Cut.After, Cut.Halfway })
            {
                Fresh(hasOld, hasOlder);
                steps = new Steps { CutAt = cut, How = how };
                var plugged = true;
                var result = BayStickCopy.Run(_stick, () => plugged ? [_stick] : [], New, steps.OnCut(() => plugged = false), default);
                all = Math.Max(all, steps.Done.Count);
                var at = $"{how} step {cut} of {string.Join(", ", steps.Done)}";
                if (steps.WasCut)
                {
                    Assert.True(result.Outcome == BayStickOutcome.PulledOut, at + ": " + result);
                }

                var now = On(Name);
                Assert.True(now is null || now.SequenceEqual(New) || (hasOld && now.SequenceEqual(Old)), "Not whole: " + at);
                Assert.True(!hasOld || now?.SequenceEqual(Old) == true || On(Bak)?.SequenceEqual(Old) == true, "The old one is lost: " + at);
                Assert.True(hasOld || now is null || now.SequenceEqual(New), at);
                AssertTheRestStands();

                Assert.True(Copy() is { IsThere: true }, "The second try: " + at);
                Assert.True(On(Name)!.SequenceEqual(New), "After the second try: " + at);
                Assert.True(!hasOld || On(Bak)!.SequenceEqual(Old), "The old one after the second try: " + at);
                AssertTheRestStands();
            }
        }

        Assert.InRange(all, 6, 30);
        Assert.Contains("Write", steps.Done);
        Assert.Contains("Flush", steps.Done);
    }

    // An error at a step on a stick that stays: everything has its old name and content, and nothing of Loadout's is left.
    [Theory]
    [InlineData(19, BayStickOutcome.WriteProtected)]
    [InlineData(112, BayStickOutcome.Full)]
    [InlineData(39, BayStickOutcome.Full)]
    [InlineData(21, BayStickOutcome.PulledOut)]
    [InlineData(1167, BayStickOutcome.PulledOut)]
    [InlineData(32, BayStickOutcome.Failed)]
    [InlineData(5, BayStickOutcome.Failed)]
    public void AnErrorAtAnyStepPutsTheOldNameBack(int code, BayStickOutcome outcome)
    {
        foreach (var step in new[] { "Write", "ReadBack", "Move", "Move2" })
        {
            Fresh(hasOld: true, hasOlder: false);
            var files = new Steps { FailsAt = step, Code = code };

            var result = Copy(files);

            Assert.Equal(outcome, result.Outcome);
            Assert.EndsWith(".", result.Why, StringComparison.Ordinal);
            Assert.True(On(Name)?.SequenceEqual(Old) == true, step);
            Assert.True(On(Bak) is null, step);
            Assert.True(On(Own) is null, step);
            AssertTheRestStands();
        }
    }

    [Fact]
    public void AFailureHasWindowsOwnSentence()
    {
        Assert.Equal(Marshal.GetPInvokeErrorMessage(32).Trim(), Copy(new Steps { FailsAt = "Write", Code = 32 }).Why);

        // A file another program holds, as Windows says it.
        Put(Name, Old);
        using (File.Open(At(Name), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal(BayStickOutcome.Failed, Copy().Outcome);
        }

        Assert.Equal(Old, On(Name));
        Assert.Null(On(Own));
    }

    [Fact]
    public void WhatReadsBackAsSomethingElseNeverGetsTheName()
    {
        Put(Name, Old);

        Assert.Equal(new BayStickResult(BayStickOutcome.NotKept), Copy(new Steps { Spoils = true }));

        Assert.Equal(Old, On(Name));
        Assert.Null(On(Bak));
        Assert.Null(On(Own));
        AssertTheRestStands();
    }

    [Theory]
    [InlineData("Length")]
    [InlineData("Write")]
    [InlineData("ReadBack")]
    public void CancelledItLeavesTheStickAsItWas(string during)
    {
        Put(Name, Old);
        using var stop = new CancellationTokenSource();

        Assert.Equal(BayStickOutcome.Cancelled, Copy(new Steps { During = step => { if (step == during) { stop.Cancel(); } } }, stop.Token).Outcome);

        Assert.Equal(Old, On(Name));
        Assert.Null(On(Bak));
        Assert.Null(On(Own));
        AssertTheRestStands();
    }

    // Once the names change it is too late for a Cancel: the copy ends, and is there.
    [Fact]
    public void OnceTheNamesChangeItGoesOnToItsEnd()
    {
        Put(Name, Old);
        using var stop = new CancellationTokenSource();

        Assert.Equal(BayStickOutcome.Copied, Copy(new Steps { During = step => { if (step == "Move") { stop.Cancel(); } } }, stop.Token).Outcome);

        Assert.Equal((New, Old), (On(Name)!, On(Bak)!), Same);
    }

    // An update of the PS2's, or a copy from here, cut in the middle of a rename leaves two names on one data on FAT, as two hard links do here:
    // deleting one would take the other's data. Nothing is touched then, and Windows can repair it.
    [Theory]
    [InlineData(Bak, Name)]
    [InlineData(Bak, Part)]
    [InlineData(Own, Name)]
    [InlineData(Own, Bak)]
    public void TwoNamesOnOneDataAreLeftAlone(string one, string other)
    {
        Put(Name, Old);
        if (other != Name)
        {
            Put(other, Older);
        }

        Assert.True(CreateHardLink(At(one), At(other), IntPtr.Zero));
        var files = new Steps();

        var result = Copy(files);

        Assert.Equal(BayStickOutcome.Failed, result.Outcome);
        Assert.StartsWith("two of Loadout Bay's files there share their data", result.Why, StringComparison.Ordinal);
        Assert.DoesNotContain(files.Done, step => step is "Write" or "Move" or "Delete");
        Assert.Equal(On(one), On(other));
        Assert.Equal(Old, On(Name));
    }

    // A cut rename of the new file itself: it is there already, and its other name is left alone.
    [Fact]
    public void ANewFileWithTwoNamesIsThereAlready()
    {
        Put(Name, New);
        Assert.True(CreateHardLink(At(Own), At(Name), IntPtr.Zero));

        Assert.Equal(BayStickOutcome.Already, Copy().Outcome);

        Assert.Equal(New, On(Name));
        Assert.Equal(New, On(Own));
    }

    // Loadout Bay's own unfinished file isn't this PC's to delete.
    [Fact]
    public void ThePs2sPartIsLeftAlone()
    {
        Put(Name, Old);
        Put(Part, Older);
        Put(Own, Content(9, 1000));

        Assert.Equal(BayStickOutcome.Copied, Copy().Outcome);

        Assert.Equal(Older, On(Part));
        Assert.Equal((New, Old), (On(Name)!, On(Bak)!), Same);
        Assert.Null(On(Own));
    }

    [Fact]
    public void ALookFindsTheFileAndTheGamesOfAnExFatStick()
    {
        Assert.Equal(new BayStickLook(null, 0), BayStickLook.Of(_stick));
        Put(Name, Old);
        Assert.Equal(new BayStickLook(Old.Length, 0), BayStickLook.Of(_stick));
        Assert.Equal(new BayStickLook(Old.Length, 1), BayStickLook.Of(_stick with { FileSystem = "exFAT" }));
        Assert.Equal(new BayStickLook(null, 0), BayStickLook.Of(_stick with { Root = _root + @"\gone\", FileSystem = "exFAT" }));
    }

    private static bool Same((byte[] First, byte[] Second) one, (byte[] First, byte[] Second) other) =>
        one.First.SequenceEqual(other.First) && one.Second.SequenceEqual(other.Second);

    private void Fresh(bool hasOld, bool hasOlder)
    {
        foreach (var name in new[] { Name, Bak, Own })
        {
            File.Delete(At(name));
        }

        if (hasOld)
        {
            Put(Name, Old);
        }

        if (hasOlder)
        {
            Put(Bak, Older);
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string made, string of, IntPtr security);

    private enum Cut
    {
        Before,
        After,
        Halfway,
    }

    // Another program opens a file for a moment as it is about to be renamed.
    private sealed class Looked(string path) : BayStickCopy.StickFiles
    {
        public bool Held { get; private set; }

        public override void Move(string from, string to)
        {
            if (from == path && !Held)
            {
                Held = true;
                _ = Loadout.Persistence.PutInPlaceTests.Hold(path);
            }

            base.Move(from, to);
        }
    }

    /// <summary>The copy's steps on the folder, each written down; the stick pulled out at one of them, or an error at one.</summary>
    private sealed class Steps : BayStickCopy.StickFiles
    {
        private Action _onCut = () => { };
        private int _moves;

        public List<string> Done { get; } = [];

        public int CutAt { get; init; } = -1;

        public Cut How { get; init; }

        public bool WasCut { get; private set; }

        /// <summary>The step that fails, once; "Move2" is the second rename.</summary>
        public string? FailsAt { get; init; }

        public int Code { get; init; }

        /// <summary>What is written isn't what it was given.</summary>
        public bool Spoils { get; init; }

        public Action<string> During { get; init; } = _ => { };

        public Steps OnCut(Action then)
        {
            _onCut = then;
            return this;
        }

        public override long? Length(string path) => Step("Length", () => base.Length(path), gone: () => null);

        public override void Write(string path, ReadOnlyMemory<byte> content, CancellationToken cancellationToken) => Step(
            "Write",
            () =>
            {
                var given = content.ToArray();
                given[^1] ^= (byte)(Spoils ? 1 : 0);
                base.Write(path, given, CancellationToken.None);
                return true;
            },
            half: () => File.WriteAllBytes(path, content[..(content.Length / 2)].ToArray()));

        public override string ReadBack(string path) => Step("ReadBack", () => base.ReadBack(path));

        public override void Move(string from, string to) => Step("Move", () => Did(() => base.Move(from, to)));

        public override void Delete(string path) => Step("Delete", () => Did(() => base.Delete(path)));

        public override void ClearReadOnly(string path) => Step("ClearReadOnly", () => Did(() => base.ClearReadOnly(path)));

        public override bool ShareData(string one, string other) => Step("ShareData", () => base.ShareData(one, other));

        public override void Flush(string root) => Step("Flush", () => Did(() => base.Flush(root)), gone: () => true);

        private static bool Did(Action what)
        {
            what();
            return true;
        }

        private T Step<T>(string name, Func<T> does, Func<T>? gone = null, Action? half = null)
        {
            if (WasCut)
            {
                return gone is null ? throw Error(21) : gone();
            }

            var at = Done.Count;
            Done.Add(name);
            During(name);
            if (name == "Move")
            {
                _moves++;
            }

            if (FailsAt == name && _moves <= 1 || FailsAt == "Move2" && name == "Move" && _moves == 2)
            {
                throw Error(Code);
            }

            if (at != CutAt)
            {
                return does();
            }

            WasCut = true;
            if (How == Cut.After)
            {
                does();
            }
            else if (How == Cut.Halfway)
            {
                half?.Invoke();
            }

            _onCut();
            return gone is null ? throw Error(21) : gone();
        }

        private static Exception Error(int code) => code == 5
            ? new UnauthorizedAccessException("Access to the path is denied.")
            : new IOException("The error " + code + ".", unchecked((int)0x80070000) | code);
    }
}
