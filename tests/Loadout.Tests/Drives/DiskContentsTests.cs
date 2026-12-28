using System.Buffers.Binary;
using System.Globalization;
using Loadout.Drives;

namespace Loadout.Tests.Drives;

/// <summary>
/// What Prepare for PS2 may erase: it writes a whole disk, so a disk with another volume a person can reach is refused, by the
/// question's side and again by the one with admin rights. Everything here is made up; no disk is asked.
/// </summary>
public sealed class DiskContentsTests
{
    private const long Gib = 1L << 30;
    private const long Mib = 1L << 20;

    private static readonly DiskVolume E = new(Mib, 10 * Gib, "GAMES", 0x11111111, true, ["E:\\"]);
    private static readonly DiskVolume F = new(11 * Gib, 20 * Gib, "Photos", 0x22222222, true, ["F:\\"]);

    [Fact]
    public void ADiskWithAnotherLetterIsRefusedNamingIt()
    {
        var contents = Disk(31 * Gib, E, F);

        var why = PrepareCheck.Refusal(contents, "E:");

        Assert.Equal("F: (Photos, 20.00 GB) is on the same disk as E:, and Prepare for PS2 erases the whole disk, so it would be erased too.", why);
        var what = PrepareCheck.WhatToDo(contents, "E:");
        Assert.Contains("Copy what you want to keep from F: to another disk, then delete F: in Windows' Disk Management", what, StringComparison.Ordinal);
        Assert.Contains("prepare E: again", what, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryOtherVolumeIsNamedAlsoOneInAFolderOrUnreadable()
    {
        var folder = F with { Mounts = ["C:\\Mounts\\Photos\\"] };
        var linux = new DiskVolume(40 * Gib, 3 * Gib, string.Empty, 0, false, ["G:\\"]);

        var why = PrepareCheck.Refusal(Disk(50 * Gib, E, folder, linux), "E:");

        Assert.StartsWith("C:\\Mounts\\Photos (Photos, 20.00 GB) and G: (3.00 GB, Windows can't read what is on it) are on the same disk as E:", why, StringComparison.Ordinal);
        Assert.EndsWith("so they would be erased too.", why, StringComparison.Ordinal);

        // Disk Management shows no folder, and somebody looking for C:\\Mounts there finds C:.
        Assert.StartsWith(
            "Copy what you want to keep from C:\\Mounts\\Photos and G: to another disk, then delete the volume Photos (20.00 GB) and G: in Windows' Disk Management",
            PrepareCheck.WhatToDo(Disk(50 * Gib, E, folder, linux), "E:"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void TheDrivesOwnVolumeAloneMayGoAlsoWithAFolderOfItsOwn()
    {
        Assert.Null(PrepareCheck.Refusal(Disk(11 * Gib, E), "E:"));
        Assert.Null(PrepareCheck.Refusal(Disk(11 * Gib, E with { Mounts = ["C:\\Stick\\", "E:\\"] }), "e:"));
    }

    [Fact]
    public void ADiskWindowsDoesNotDescribeIsRefused()
    {
        Assert.Contains("Windows didn't say what else is on its disk", PrepareCheck.Refusal(null, "E:"), StringComparison.Ordinal);
        Assert.Contains("no longer shows E:", PrepareCheck.Refusal(Disk(11 * Gib), "E:"), StringComparison.Ordinal);
    }

    [Fact]
    public void AVolumeWindowsDoesNotPlaceCountsWhileAPartitionIsUnknown()
    {
        var lost = new DiskVolume(null, 0, string.Empty, 0, false, ["H:\\"]);
        var known = Disk(31 * Gib, E) with { Unplaced = [lost] };
        Assert.Null(PrepareCheck.Refusal(known, "E:"));

        var unknown = known with { Partitions = [.. known.Partitions, new DiskPartition(11 * Gib, 20 * Gib, string.Empty)] };

        // Nobody knows it is there, so nothing says so, nor to delete it.
        Assert.StartsWith("H: (Windows can't read what is on it) may be on the same disk as E:, as Windows doesn't say where it is", PrepareCheck.Refusal(unknown, "E:"), StringComparison.Ordinal);
        Assert.Equal("Unplug or close H: and prepare E: again. Or use another drive.", PrepareCheck.WhatToDo(unknown, "E:"));
    }

    [Fact]
    public void ADiskWithLargerSectorsIsRefusedBeforeAnythingIsErased()
    {
        var why = PrepareCheck.Refusal(Disk(11 * Gib, E) with { SectorBytes = 4096 }, "E:");

        Assert.Contains("sectors of 512 bytes", why, StringComparison.Ordinal);
    }

    [Fact]
    public void PartitionsWithoutALetterAreNamedInTheQuestion()
    {
        var recovery = new DiskVolume(12 * Gib, 512 * Mib, "WINRE", 5, true, []);
        var contents = Disk(13 * Gib, E, recovery) with
        {
            Partitions = [new(Mib, 10 * Gib, string.Empty), new(11 * Gib, 100 * Mib, "EFI"), new(12 * Gib, 512 * Mib, "recovery"), new(0, 16 * Mib, string.Empty) { HoldsNothing = true }],
        };

        Assert.Null(PrepareCheck.Refusal(contents, "E:"));
        Assert.StartsWith(" The disk's 2 other partitions (EFI, 100 MB), (WINRE, 512 MB), which have no drive letter, are erased too.", PrepareCheck.AlsoErased(contents), StringComparison.Ordinal);
        Assert.Equal(" The disk's other partition (100 MB), which has no drive letter, is erased too.",
            PrepareCheck.AlsoErased(Disk(10 * Gib + (200 * Mib), E) with { Partitions = [new(Mib, 10 * Gib, string.Empty), new(11 * Gib, 100 * Mib, string.Empty)] }));
        Assert.Empty(PrepareCheck.AlsoErased(Disk(10 * Gib + Mib, E)));
    }

    [Fact]
    public void MuchRoomInNoPartitionMayBeAnotherSystems()
    {
        // A PS2's own hard disk that shares a part with a PC shows the PC that part alone.
        var text = PrepareCheck.AlsoErased(Disk(110 * Gib, E));

        Assert.EndsWith(PrepareCheck.AlsoErased(Disk((11 * Gib) + 1, E)), " The rest of the disk is erased too, 1.00 GB in no partition Windows shows, with anything a PS2 or another system keeps there.", StringComparison.Ordinal);
        Assert.NotEmpty(PrepareCheck.AlsoErased(Disk((11 * Gib) + 1, E)));
        Assert.Equal(" The rest of the disk is erased too, 100.00 GB in no partition Windows shows, with anything a PS2 or another system keeps there.", text);
    }

    [Fact]
    public void TheQuestionNeverSaysNoFilesOfAVolumeItCouldNotRead()
    {
        var size = "10.00 GB";
        var most = DriveFileCount.Most.ToString("N0", CultureInfo.InvariantCulture);
        var nearly = (DriveFileCount.Most - 2).ToString("N0", CultureInfo.InvariantCulture);
        Assert.Equal($"Everything on this {size} drive is deleted for good. It holds no files now.", PrepareCheck.Deleted(0, 0, 0, formatted: true, 10 * Gib));
        Assert.Equal($"Everything on this {size} drive is deleted for good: 2 games and 3 other files.", PrepareCheck.Deleted(2, 0, 5, formatted: true, 10 * Gib));
        Assert.Equal($"Everything on this {size} drive is deleted for good: 1 file.", PrepareCheck.Deleted(0, 0, 1, formatted: true, 10 * Gib));
        Assert.Equal($"Everything on this {size} drive is deleted for good. Loadout couldn't count its files.", PrepareCheck.Deleted(0, 0, null, formatted: true, 10 * Gib));

        Assert.EndsWith(" is deleted for good: 2 games.", PrepareCheck.Deleted(2, 0, 2, formatted: true, 10 * Gib), StringComparison.Ordinal);

        // A stick with a damaged file system is one Windows can't read too, and its photos are still there.
        Assert.Equal(
            $"Everything on this {size} drive is deleted for good. Windows can't read what is on it: it is new, damaged, or another system wrote it.",
            PrepareCheck.Deleted(0, 0, null, formatted: false, 10 * Gib));

        // Windows gives no size of a drive it can't read, and the count stops at a million.
        Assert.StartsWith("Everything on it is deleted for good. Windows can't read", PrepareCheck.Deleted(0, 0, null, formatted: false, 0), StringComparison.Ordinal);
        Assert.EndsWith($": at least {most} files.", PrepareCheck.Deleted(0, 0, DriveFileCount.Most, formatted: true, 10 * Gib), StringComparison.Ordinal);
        Assert.EndsWith($": 2 games and at least {nearly} other files.", PrepareCheck.Deleted(2, 0, DriveFileCount.Most, formatted: true, 10 * Gib), StringComparison.Ordinal);
    }

    // The saves of a drive's memory cards go with it: they are named, not among the "other files", and that nothing keeps them, as everywhere else Loadout
    // copies saves to this PC before it deletes them.
    [Theory]
    [InlineData(3, 3, 114, ": 3 games, 3 memory cards with their saves and 108 other files. Loadout makes no copy first.")]
    [InlineData(0, 1, 1, ": 1 memory card with its saves. Loadout makes no copy first.")]
    [InlineData(0, 2, 3, ": 2 memory cards with their saves and 1 other file. Loadout makes no copy first.")]
    [InlineData(1, 1, null, ": 1 game, 1 memory card with its saves and files Loadout couldn't count. Loadout makes no copy first.")]
    public void TheMemoryCardsThatGoAreNamed(int games, int cards, int? files, string gone) =>
        Assert.EndsWith(" is deleted for good" + gone, PrepareCheck.Deleted(games, cards, files, formatted: true, 32 * Gib), StringComparison.Ordinal);

    // Who reads only the title, or only the first line, knows which drive is erased and that nothing on it comes back; the partition and the
    // format come after that, and Windows' own question last.
    [Fact]
    public void TheQuestionNamesTheDriveAndSaysThatItIsErasedBeforeAnythingElse()
    {
        var hidden = new DiskVolume(12 * Gib, 512 * Mib, "WINRE", 5, true, []);
        var contents = Disk(13 * Gib, E, hidden) with { Partitions = [new(Mib, 10 * Gib, string.Empty), new(12 * Gib, 512 * Mib, "recovery")] };

        Assert.Equal("Erase My Passport (E:) and prepare it for the PS2?", PrepareCheck.Title("My Passport (E:)"));
        var body = PrepareCheck.Body(contents, games: 0, cards: 0, files: 5, formatted: true, 10 * Gib, asks: true);
        Assert.Equal(
            "Everything on this 10.00 GB drive is deleted for good: 5 files." + PrepareCheck.AlsoErased(contents)
            + "\nThen it gets one partition, formatted as chosen below, as OPL and NHDDL read it. Windows may ask for permission first.",
            body);
        Assert.Contains("WINRE", body, StringComparison.Ordinal);

        // Nothing asks after this question where Loadout has admin rights already: no second chance is promised.
        Assert.Equal(body.Replace(" Windows may ask for permission first.", "", StringComparison.Ordinal), PrepareCheck.Body(contents, games: 0, cards: 0, files: 5, formatted: true, 10 * Gib, asks: false));
    }

    // The volume a cut leaves where Prepare was at work has 31.9 MB of a 64 GB stick: "this 31.9 MB drive" was said of it, and who looks for the 64 GB
    // one takes another. A drive's own size stays, a little under its partition's, and one Windows gives no size keeps its disk's.
    [Theory]
    [InlineData(DiskLayout.StandInBytes, 10 * Gib)]
    [InlineData((5 * Gib) - 1, 10 * Gib)]
    [InlineData(5 * Gib, 5 * Gib)]
    [InlineData((10 * Gib) - (3 * Mib), (10 * Gib) - (3 * Mib))]
    [InlineData(0, 0)]
    public void ADriveIsKnownByItsPartitionsSizeWhereItsVolumeFillsLessThanHalfOfIt(long volume, long size)
    {
        var contents = Disk(31 * Gib, E, F);

        Assert.Equal(size, PrepareCheck.SizeOf(contents, "E:", volume));
        Assert.Equal(volume, PrepareCheck.SizeOf(contents, "G:", volume));
    }

    // Of a drive Windows can't read it gives no size, but its disk has one, which tells a stick from a big disk that has no name either.
    // The last sentence of what goes stands by itself: before it another sentence may say what Windows can't read, not that it is erased.
    [Fact]
    public void ADriveWindowsCannotReadIsNamedByItsDisksSize()
    {
        var gone = PrepareCheck.Body(Disk(899 * Gib), games: 0, cards: 0, files: null, formatted: false, bytes: 0, asks: false).Split('\n')[0];
        Assert.Equal(
            "Everything on this 899.00 GB drive is deleted for good. Windows can't read what is on it: it is new, damaged, or another system wrote it."
            + " The rest of the disk is erased too, 899.00 GB in no partition Windows shows, with anything a PS2 or another system keeps there.",
            gone);

        // And where Windows doesn't tell that either, no size is made up.
        Assert.StartsWith("Everything on it is deleted for good.", PrepareCheck.Body(Disk(0), 0, 0, null, formatted: false, 0, asks: false), StringComparison.Ordinal);
    }

    [Fact]
    public void TheFingerprintTellsAnyChangeOfPartitionsLettersOrSerials()
    {
        var hidden = new DiskVolume(11 * Gib, 100 * Mib, "EFI", 9, true, []);
        var contents = Disk(12 * Gib, E, hidden);
        var print = contents.Fingerprint();

        // What only admin rights show of a hidden volume, and the order Windows lists things in, are no change.
        Assert.Equal(print, (contents with { Volumes = [hidden with { Serial = 0, Label = string.Empty, Readable = false }, E] }).Fingerprint());
        Assert.Equal(16, print.Length);
        foreach (var changed in new[]
        {
            Disk(13 * Gib, E, hidden),
            contents with { Volumes = [E with { Serial = 0x33333333 }, hidden] },
            contents with { Volumes = [E, hidden with { Mounts = ["F:\\"] }] },
            contents with { Partitions = [contents.Partitions[0]] },
            contents with { Partitions = [contents.Partitions[0], contents.Partitions[1] with { Offset = 11 * Gib + Mib }] },
            contents with { Volumes = [E with { Offset = 2 * Mib }, hidden] },
            contents with { Partitions = [contents.Partitions[0], contents.Partitions[1] with { Bytes = Gib }] },
        })
        {
            Assert.NotEqual(print, changed.Fingerprint());
        }
    }

    [Fact]
    public void TheAdminSideLooksThroughItsOneOpeningBeforeAndAfterTheLocks()
    {
        // Locked, no volume tells its serial any more: that is no change.
        var contents = Disk(11 * Gib, E);
        var disk = new FakeDisk(contents, contents with { Volumes = [E with { Serial = 0, Label = string.Empty, Readable = false }] });

        var root = Prepare(Request(contents), disk, out var opened);

        Assert.Equal("E:\\ with 7", root);
        Assert.Equal(1, opened);
        Assert.Equal(["read", "lock", "read", "write " + (11 * Gib), "closed"], disk.Did);
    }

    [Fact]
    public void TheAdminSideErasesNothingOnADiskWithAnotherLetterOrAChange()
    {
        var asked = Disk(31 * Gib, E);
        Assert.Contains("F: (Photos", Refused(Request(asked), Disk(31 * Gib, E, F)), StringComparison.Ordinal);

        // Also when the question's side let it through.
        Assert.Contains("F: (Photos", Refused(Request(Disk(31 * Gib, E, F)), Disk(31 * Gib, E, F)), StringComparison.Ordinal);
        Assert.Contains("Windows didn't say", Refused(Request(asked), (DiskContents?)null), StringComparison.Ordinal);
        var hidden = asked with { Partitions = [.. asked.Partitions, new DiskPartition(12 * Gib, Gib, "Linux")] };
        Assert.Contains("changed since Loadout asked", Refused(Request(asked), hidden), StringComparison.Ordinal);
    }

    [Fact]
    public void WhatComesWhileTheDiskIsBeingLockedStopsItBeforeTheFirstWrite()
    {
        var hidden = F with { Mounts = [], Serial = 0 };
        var asked = Disk(31 * Gib, E, hidden);

        // A letter given to a hidden partition in the seconds the locks take, a partition made, and the disk pulled out.
        Assert.Contains("F: (Photos", Refused(Request(asked), asked, Disk(31 * Gib, E, F)), StringComparison.Ordinal);
        var made = asked with { Partitions = [.. asked.Partitions, new DiskPartition(31 * Gib, Mib, string.Empty)] };
        Assert.Contains("changed just now", Refused(Request(asked), asked, made), StringComparison.Ordinal);
        Assert.Contains("Windows didn't say", Refused(Request(asked), asked, null), StringComparison.Ordinal);
    }

    // Loadout holds every volume there by now, so Windows reads none of them: that is no fault of theirs, and nothing for the message.
    [Fact]
    public void AVolumeLoadoutHoldsIsNamedAsItWasReadBeforeAndNotCalledUnreadable()
    {
        static DiskVolume Held(DiskVolume volume) => volume with { Label = string.Empty, Serial = 0, Readable = false };
        var hidden = F with { Mounts = [], Label = "Hidden2", Bytes = 318 * Mib };
        var asked = Disk(31 * Gib, E, hidden);

        // The disk test's S6: the hidden one gets a letter in the seconds the locks take.
        Assert.Equal(
            "H: (Hidden2, 318 MB) is on the same disk as E:, and Prepare for PS2 erases the whole disk, so it would be erased too. Nothing was changed. Prepare it again to see what is on it now.",
            Refused(Request(asked), asked, Disk(31 * Gib, Held(E), Held(hidden) with { Mounts = ["H:\\"] })));

        // One that Windows couldn't read before either is still said to be so, and of one made just now nothing is said that isn't known.
        var raw = hidden with { Label = string.Empty, Readable = false };
        var old = Disk(31 * Gib, E, raw);
        Assert.StartsWith("H: (318 MB, Windows can't read what is on it) is on", Refused(Request(old), old, Disk(31 * Gib, Held(E), raw with { Mounts = ["H:\\"] })), StringComparison.Ordinal);
        var alone = Disk(31 * Gib, E);
        Assert.StartsWith("H: (318 MB) is on", Refused(Request(alone), alone, Disk(31 * Gib, Held(E), Held(hidden) with { Mounts = ["H:\\"] })), StringComparison.Ordinal);
    }

    // A write that fails: "Nothing was changed" only where that is sure, and else that the drive is prepared again.
    [Theory]
    [InlineData(1, 19, true, "it is write-protected. Slide the small switch on its side if it has one, or use another drive. Nothing was changed.")]
    [InlineData(1, 5, true, "Windows didn't let Loadout write to the drive: Said by Windows. Nothing was changed.")]
    [InlineData(1, 1117, false, "Writing to the drive failed: Said by Windows. Prepare it again before using it.")]
    [InlineData(2, 19, false, "Writing to the drive failed: Said by Windows. Prepare it again before using it.")]
    [InlineData(2, 5, false, "Writing to the drive failed: Said by Windows. Prepare it again before using it.")]
    [InlineData(3, 1117, false, "Writing to the drive failed: Said by Windows. Prepare it again before using it.")]
    public void AWriteThatFailsSaysWhetherAnythingWasChanged(int fails, int error, bool nothing, string says)
    {
        var disk = new FailingDisk(fails, error);

        var stopped = Assert.Throws<PrepareException>(() => PrepareSteps.Write(disk, writer => DiskLayout.Write(writer, 5 * Gib, PreparedFileSystem.ExFat, "PS2", 1, 1)));

        Assert.Equal((nothing, says), (stopped.ChangedNothing, stopped.Message));
        Assert.Equal(fails, disk.Asked);
    }

    [Fact]
    public void ADiskThatTakesEveryWriteGetsThemAll()
    {
        var disk = new FailingDisk(int.MaxValue, 0);

        PrepareSteps.Write(disk, writer => DiskLayout.Write(writer, 5 * Gib, PreparedFileSystem.ExFat, "PS2", 1, 1));

        Assert.Equal(3, disk.Asked);
    }

    [Fact]
    public void ACardSwappedInAReaderForOneLaidOutAlikeIsSeenByItsTablesId()
    {
        // The reader keeps its number and its handle, and a locked volume tells no serial.
        var asked = Disk(11 * Gib, E) with { TableId = "11111111" };

        Assert.Contains("changed just now", Refused(Request(asked), asked, asked with { TableId = "22222222" }), StringComparison.Ordinal);
        Assert.Contains("changed since Loadout asked", Refused(Request(asked), asked with { TableId = "22222222" }), StringComparison.Ordinal);
    }

    [Fact]
    public void ALetteredVolumeThatCanNotBeOpenedEndsTheLockingAHiddenOneDoesNot()
    {
        string? Lock(string volume) => volume is "shut" ? null : "handle of " + volume;

        var locked = PrepareSteps.LockAll(["games", "shut", "last"], Lock, _ => []);
        Assert.Equal(["games", "last"], locked.Keys.Order(StringComparer.Ordinal));

        foreach (IReadOnlyList<string>? mounts in new[] { new[] { "F:\\" }, null })
        {
            var tried = new List<string>();
            var error = Assert.Throws<PrepareException>(() => PrepareSteps.LockAll(["games", "shut", "last"], volume => { tried.Add(volume); return Lock(volume); }, _ => mounts));
            Assert.True(error.ChangedNothing);
            Assert.EndsWith("Nothing was changed.", error.Message, StringComparison.Ordinal);
            Assert.Equal(["games", "shut"], tried);
        }
    }

    [Fact]
    public void OnlyTheNewPartitionOfTheDiskJustWrittenIsFormatted()
    {
        var places = new Dictionary<string, (int Disk, long Offset)?> { ["nowhere"] = null, ["other disk"] = (4, Mib), ["further on"] = (3, 2 * Mib), ["new"] = (3, Mib) };

        Assert.Equal("new", PrepareSteps.NewVolume(3, 7, () => 7, places.Keys, volume => places[volume]));

        // Another disk has the number by now, or Windows doesn't tell yet.
        Assert.Null(PrepareSteps.NewVolume(3, 7, () => 8, places.Keys, volume => places[volume]));
        Assert.Null(PrepareSteps.NewVolume(3, 7, () => null, places.Keys, volume => places[volume]));
        Assert.Null(PrepareSteps.NewVolume(5, 7, () => 7, places.Keys, volume => places[volume]));
    }

    [Fact]
    public void AVolumeAPersonReachesThatCanNotBeLockedStopsTheWork()
    {
        Assert.Equal("Windows didn't let Loadout lock E:.", PrepareCheck.NotLocked(["E:\\"]));
        Assert.Equal("Windows didn't let Loadout lock C:\\Mounts\\Photos.", PrepareCheck.NotLocked(["C:\\Mounts\\Photos\\"]));
        Assert.NotNull(PrepareCheck.NotLocked(null));
        Assert.Null(PrepareCheck.NotLocked([]));

        var asked = Disk(11 * Gib, E);
        var disk = new FakeDisk(asked, asked) { LockFails = true };
        Assert.Throws<PrepareException>(() => Prepare(Request(asked), disk, out _));
        Assert.Equal(["read", "lock", "closed"], disk.Did);
    }

    [Fact]
    public void AVolumeIsOnTheDiskByAPieceOrItsNumberAndElsewhereElse()
    {
        var asked = new List<string>();
        var contents = DiskContents.From(
            3,
            40 * Gib,
            512,
            "CAFEF00D",
            [new(Mib, 10 * Gib, string.Empty)],
            [
                new("games", [(3, Mib, 10 * Gib)], 3, false, ["E:\\"]),
                new("spanned", [(4, Mib, Gib), (3, 11 * Gib, 2 * Gib)], null, false, ["S:\\"]),
                new("number alone", [], 3, false, ["N:\\"]),
                new("system", [(0, Mib, Gib)], 0, false, ["C:\\"]),
                new("other number alone", [], 4, false, ["O:\\"]),
                new("other, letters unknown", [(4, 5 * Gib, Gib)], 4, false, null),
                new("DVD drive", [], null, true, ["D:\\"]),
                new("placed nowhere", [], null, false, ["H:\\"]),
                new("nowhere, letters unknown", [], null, false, null),
            ],
            name =>
            {
                asked.Add(name);
                return name == "games" ? ("GAMES", 0x11111111u) : null;
            });

        Assert.NotNull(contents);
        Assert.Equal((40 * Gib, 512, "CAFEF00D"), (contents.DiskBytes, contents.SectorBytes, contents.TableId));
        Assert.Equal(["E:\\", "S:\\", "N:\\"], contents.Volumes.Select(volume => volume.Mounts.Single()));
        Assert.Equivalent(E, contents.Volumes[0]);
        Assert.Equal((11 * Gib, 2 * Gib, false), (contents.Volumes[1].Offset!.Value, contents.Volumes[1].Bytes, contents.Volumes[1].Readable));
        Assert.Null(contents.Volumes[2].Offset);
        Assert.Equal([["H:\\"], []], contents.Unplaced.Select(volume => volume.Mounts.ToArray()));
        Assert.Equal(["games", "spanned", "number alone", "placed nowhere", "nowhere, letters unknown"], asked);
        Assert.StartsWith("S: (", PrepareCheck.Refusal(contents, "E:"), StringComparison.Ordinal);
    }

    [Fact]
    public void ADiskWithAVolumeWhoseLettersCanNotBeHadIsNotKnown()
    {
        Assert.Null(DiskContents.From(3, 40 * Gib, 512, "none", [], [new("a", [(3, Mib, Gib)], 3, false, null)], _ => null));
        Assert.Null(DiskContents.From(3, 40 * Gib, 512, "none", [], [new("a", [], 3, false, null)], _ => null));
    }

    [Fact]
    public void ADriveThatHadNoSerialMustStillHaveNone()
    {
        Assert.True(WindowsDiskPreparer.SameVolume(0, null));
        Assert.True(WindowsDiskPreparer.SameVolume(7, 7));
        Assert.False(WindowsDiskPreparer.SameVolume(0, 7));
        Assert.False(WindowsDiskPreparer.SameVolume(7, 8));
        Assert.False(WindowsDiskPreparer.SameVolume(7, null));
    }

    [Theory]
    [InlineData("Ivan\u2019s PS2")]
    [InlineData("\u2018;x \u201A\u201B'")]
    [InlineData("$(x)`a'")]
    [InlineData("")]
    public void ALabelIsNeverTextOfTheFormatCommand(string label)
    {
        const string Volume = "\\\\?\\Volume{0}\\";
        var plain = WindowsDiskPreparer.FormatCommand(Volume, "PS2");

        var start = WindowsDiskPreparer.FormatCommand(Volume, label);

        Assert.Equal(plain.ArgumentList, start.ArgumentList);
        Assert.Equal(label, start.Environment["LOADOUT_LABEL"]);
        Assert.Equal(Volume, start.Environment["LOADOUT_VOLUME"]);
        Assert.DoesNotContain(start.ArgumentList, argument => argument.Contains("Volume{", StringComparison.Ordinal));
        Assert.Contains("-NewFileSystemLabel ([string]$env:LOADOUT_LABEL)", start.ArgumentList[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void WindowsLayoutIsReadWithHiddenPartitionsAndTheirKinds()
    {
        var gpt = new byte[48 + (144 * 4)];
        BinaryPrimitives.WriteInt32LittleEndian(gpt.AsSpan(4), 4);
        Entry(gpt, 0, 1, 1, Mib, 16 * Mib, new Guid("e3c9e316-0b5c-4db8-817d-f92df00215ae").ToByteArray());
        Entry(gpt, 1, 1, 2, 17 * Mib, 100 * Mib, new Guid("c12a7328-f81f-11d2-ba4b-00a0c93ec93b").ToByteArray());
        Entry(gpt, 2, 1, 3, 117 * Mib, Gib, new Guid("ebd0a0a2-b9e5-4433-87c0-68b6b72699c7").ToByteArray());
        Entry(gpt, 3, 1, 0, 0, 0, new byte[16]);

        var read = DiskAnswers.Layout(gpt, gpt.Length);

        Assert.Equal([1, 2, 3], read.Select(entry => entry.Number));
        Assert.True(read[0].Partition.HoldsNothing);
        Assert.Equal(new DiskPartition(17 * Mib, 100 * Mib, "EFI"), read[1].Partition);
        Assert.Equal(new DiskPartition(117 * Mib, Gib, string.Empty), read[2].Partition);

        var mbr = new byte[48 + (144 * 2)];
        BinaryPrimitives.WriteInt32LittleEndian(mbr.AsSpan(4), 2);
        Entry(mbr, 0, 0, 1, Mib, Gib, [0x83]);
        Entry(mbr, 1, 0, 0, 2 * Gib, Gib, [0x0F]);
        Assert.Equal(new DiskPartition(Mib, Gib, "Linux"), Assert.Single(DiskAnswers.Layout(mbr, mbr.Length)).Partition);
        Assert.Empty(DiskAnswers.Layout(mbr, 40));
    }

    [Fact]
    public void WindowsOtherAnswersAreReadWhereTheyStand()
    {
        var extents = new byte[8 + 48];
        BinaryPrimitives.WriteInt32LittleEndian(extents, 2);
        BinaryPrimitives.WriteInt32LittleEndian(extents.AsSpan(8), 3);
        BinaryPrimitives.WriteInt64LittleEndian(extents.AsSpan(16), Mib);
        BinaryPrimitives.WriteInt64LittleEndian(extents.AsSpan(24), Gib);
        BinaryPrimitives.WriteInt32LittleEndian(extents.AsSpan(32), 4);
        Assert.Equal([(3, Mib, Gib), (4, 0L, 0L)], DiskAnswers.Extents(extents, extents.Length));
        Assert.Empty(DiskAnswers.Extents(extents, 0));

        var layout = new byte[48];
        BinaryPrimitives.WriteUInt32LittleEndian(layout.AsSpan(8), 0xCAFEF00D);
        Assert.Equal(0xCAFEF00Du, DiskAnswers.MbrSignature(layout, layout.Length));
        Assert.Null(DiskAnswers.MbrSignature(layout, 0));
        Assert.Equal("CAFEF00D", DiskAnswers.TableId(layout, layout.Length));
        layout[0] = 1;
        Assert.Null(DiskAnswers.MbrSignature(layout, layout.Length));
        var gpt = new Guid("e3c9e316-0b5c-4db8-817d-f92df00215ae");
        gpt.ToByteArray().CopyTo(layout, 8);
        Assert.Equal(gpt.ToString("N"), DiskAnswers.TableId(layout, layout.Length));
        layout[0] = 2;
        Assert.Equal("none", DiskAnswers.TableId(layout, layout.Length));
        Assert.Equal("none", DiskAnswers.TableId(layout, 0));

        // Disk 3, and CD and DVD drive 3, which are not on it.
        Assert.Null(DiskAnswers.DiskNumber([0x33, 0, 0, 0, 3, 0, 0, 0, 0, 0, 0, 0]));
        Assert.Equal(3, DiskAnswers.DiskNumber([7, 0, 0, 0, 3, 0, 0, 0, 0, 0, 0, 0]));
        Assert.Null(DiskAnswers.DiskNumber([2, 0, 0, 0, 3, 0, 0, 0, 0, 0, 0, 0]));

        var geometry = new byte[40];
        BinaryPrimitives.WriteInt32LittleEndian(geometry.AsSpan(20), 4096);
        BinaryPrimitives.WriteInt64LittleEndian(geometry.AsSpan(24), 5 * Gib);
        Assert.Equal((5 * Gib, 4096), DiskAnswers.Geometry(geometry));
    }

    private static void Entry(byte[] layout, int index, int style, int number, long offset, long bytes, byte[] type)
    {
        var at = layout.AsSpan(48 + (index * 144), 144);
        BinaryPrimitives.WriteInt32LittleEndian(at, style);
        BinaryPrimitives.WriteInt64LittleEndian(at[8..], offset);
        BinaryPrimitives.WriteInt64LittleEndian(at[16..], bytes);
        BinaryPrimitives.WriteInt32LittleEndian(at[24..], number);
        type.CopyTo(at[32..]);
    }

    // The words of a run that must write nothing, over a disk that answers so before and (else the same) after the locks.
    private static string Refused(PrepareRequest request, params DiskContents?[] looks)
    {
        var disk = new FakeDisk(looks);
        var error = Assert.Throws<PrepareException>(() => Prepare(request, disk, out _));
        Assert.DoesNotContain(disk.Did, did => did.StartsWith("write", StringComparison.Ordinal));
        Assert.Equal("closed", disk.Did[^1]);
        Assert.True(error.ChangedNothing);
        Assert.Contains("Nothing was changed.", error.Message, StringComparison.Ordinal);
        return error.Message;
    }

    private static string Prepare(PrepareRequest request, FakeDisk disk, out int opened)
    {
        var count = 0;
        try
        {
            return WindowsDiskPreparer.Run(
                request,
                _ => { },
                _ => { },
                _ =>
                {
                    count++;
                    return disk;
                },
                (_, signature, _) => "E:\\ with " + signature);
        }
        finally
        {
            opened = count;
        }
    }

    private sealed class FakeDisk(params DiskContents?[] looks) : IDiskToPrepare
    {
        private int _look;

        public List<string> Did { get; } = [];

        public bool LockFails { get; init; }

        public DiskContents? Read()
        {
            Did.Add("read");
            return looks[Math.Min(_look++, looks.Length - 1)];
        }

        public void Lock()
        {
            Did.Add("lock");
            if (LockFails)
            {
                throw new PrepareException("Locked elsewhere. Nothing was changed.", true);
            }
        }

        public uint Write(long diskBytes)
        {
            Did.Add("write " + diskBytes);
            return 7;
        }

        public void Dispose() => Did.Add("closed");
    }

    // A disk whose nth write fails with an error of Windows', as .NET says it.
    private sealed class FailingDisk(int fails, int error) : IDiskWriter
    {
        public int Asked { get; private set; }

        public void Write(long offset, ReadOnlySpan<byte> data)
        {
            if (++Asked == fails)
            {
                const string Said = "Said by Windows.";
                throw error == 5 ? new UnauthorizedAccessException(Said) : new IOException(Said, unchecked((int)0x80070000) | error);
            }
        }
    }

    private static PrepareRequest Request(DiskContents asked) =>
        new("E:", 3, 0x11111111, PreparedFileSystem.ExFat, "PS2", AllowVirtual: false, asked.Fingerprint());

    // A disk with a partition under each volume.
    private static DiskContents Disk(long bytes, params DiskVolume[] volumes) =>
        new(bytes, 512, [.. volumes.Select(volume => new DiskPartition(volume.Offset!.Value, volume.Bytes, string.Empty))], volumes, []);
}
