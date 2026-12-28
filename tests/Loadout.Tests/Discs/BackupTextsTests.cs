using Loadout.Bay;
using Loadout.Drives;
using Loadout.Images;
using Loadout.Persistence;

namespace Loadout.Discs;

/// <summary>Back up discs' one line: how new copies are kept, and what an install from the page adds, as read and as heard.</summary>
public class BackupTextsTests
{
    // A failed install's reason under "TEST wasn't installed": the result's own sentence, without the name and "failed" once more.
    [Theory]
    [InlineData("TEST failed: The connection to Loadout Bay was lost.", "The connection to Loadout Bay was lost.")]
    [InlineData("TEST was skipped: it needs 4.2 GB and the PS2 has 3.1 GB free.", "It needs 4.2 GB and the PS2 has 3.1 GB free.")]
    [InlineData("TEST was not installed: STICK (X:) is no longer there.", "STICK (X:) is no longer there.")]
    [InlineData("TEST failed the check: the copy read back from STICK (X:) differs from the image, so it was deleted.", "The copy read back from STICK (X:) differs from the image, so it was deleted.")]
    [InlineData("TEST needs 4.20 GB, and STICK (X:) has 1.00 GB free.", "It needs 4.20 GB, and STICK (X:) has 1.00 GB free.")]
    [InlineData("TEST is 4.50 GB, and STICK (X:) is FAT32, which holds files up to 4 GB.", "It is 4.50 GB, and STICK (X:) is FAT32, which holds files up to 4 GB.")]
    [InlineData("Something else went wrong.", "Something else went wrong.")]
    public void WhyAGameWasntInstalledIsSaidWithoutItsName(string message, string why) =>
        Assert.Equal(why, BackupTexts.WhyNot(new BayQueueResult(new QueuePreviewItem { SourceFile = "game.iso", DetectedTitle = "TEST" }, BayInstallOutcome.Failed, message)));

    // Then that the copy is safe, and the step there is: nobody should copy a disc again, or think it broken, as the PS2 was off.
    [Fact]
    public void AFailedInstallSaysThatTheCopyIsThereAndWhatToDo()
    {
        var ps2 = InstallTarget.Ps2("10.0.0.2");
        var stick = InstallTarget.On(new DriveTarget("X:\\", "STICK", "FAT32", 32L << 30, 20L << 30, 7, DriveKind.Usb), null);
        const string Lost = "The connection to Loadout Bay was lost.";
        Assert.Equal(Lost + " The copy on this PC is whole: Connect, then Install on PS2.", BackupTexts.NotInstalled(Lost, BayInstallOutcome.Failed, ps2, CopyOnPc.Whole));
        Assert.Equal(Lost + " The copy stays on this PC: Connect, then Install on PS2.", BackupTexts.NotInstalled(Lost, BayInstallOutcome.Failed, ps2, CopyOnPc.Doubtful));
        Assert.Equal(Lost + " Its copy goes on. Once done: Connect, then Install on PS2.", BackupTexts.NotInstalled(Lost, BayInstallOutcome.Failed, ps2, CopyOnPc.BeingMade));
        Assert.Equal(
            "Nothing answered. Is the PS2 on? The copy on this PC is whole: Connect, then Install on PS2.",
            BackupTexts.NotInstalled("Nothing answered. Is the PS2 on? " + BaySearch.LooksForIt, null, ps2, CopyOnPc.Whole));
        Assert.Equal(
            "Nothing answered. Is the PS2 on? The copy on this PC is whole: Connect, then Install on PS2.",
            BackupTexts.NotInstalled("Nothing answered. Is the PS2 on? " + BaySearch.LooksForIt.TrimEnd('.'), null, ps2, CopyOnPc.Whole));
        Assert.Equal("It is large. The copy on this PC is whole: make room there, then Install on PS2.", BackupTexts.NotInstalled("it is large", BayInstallOutcome.DoesNotFit, ps2, CopyOnPc.Whole));
        Assert.Equal("STICK is gone. The copy on this PC is whole: Install to X: tries again.", BackupTexts.NotInstalled("STICK is gone", BayInstallOutcome.NotRun, stick, CopyOnPc.Whole));
        Assert.Equal("Too large. The copy on this PC is whole.", BackupTexts.NotInstalled("Too large.", BayInstallOutcome.TooLargeForFileSystem, stick, CopyOnPc.Whole));
        Assert.Equal("Too large.", BackupTexts.NotInstalled("Too large.", BayInstallOutcome.TooLargeForFileSystem, stick, CopyOnPc.BeingMade));

        // It answers, and works on something else: to connect again is no help.
        const string Busy = "Loadout Bay is changing OPL's partition.";
        foreach (var why in new[] { Busy + " Try again when it's done.", Busy + " Try again when it's done" })
        {
            Assert.Equal(Busy + " The copy on this PC is whole: once that's done, press Install on PS2.", BackupTexts.NotInstalled(why, null, ps2, CopyOnPc.Whole));
            Assert.Equal(Busy + " The copy stays on this PC: once that's done, press Install on PS2.", BackupTexts.NotInstalled(why, BayInstallOutcome.Failed, ps2, CopyOnPc.Doubtful));
            Assert.Equal(Busy + " Its copy goes on. Once both are done, press Install on PS2.", BackupTexts.NotInstalled(why, BayInstallOutcome.Failed, ps2, CopyOnPc.BeingMade));
        }
    }

    // Replace kept both copies: the sentence says what the earlier copy's row in the list says.
    [Theory]
    [InlineData(true, false, "Shrek 2 is still being compressed, so it was not replaced and both are kept. Delete it once that is done.")]
    [InlineData(false, false, "Shrek 2 is still being converted, so it was not replaced and both are kept. Delete it once that is done.")]
    [InlineData(true, true, "Shrek 2 is compressed and waits for an install to end, so it was not replaced and both are kept. Delete it once that is done.")]
    [InlineData(false, true, "Shrek 2 is converted and waits for an install to end, so it was not replaced and both are kept. Delete it once that is done.")]
    public void ACopyThatIsntReplacedSaysWhatItStillWaitsFor(bool toChd, bool waits, string says) => Assert.Equal(says, BackupTexts.KeptBoth("Shrek 2", toChd, waits));

    // What the compressing after a backup adds; what it was made from only where it is still there.
    [Theory]
    [InlineData(60, 100, ": the ISO it was made from is deleted.", "Kept as a CHD, 40% smaller.")]
    [InlineData(1, 1000, ".", "Kept as a CHD, 99% smaller.")]
    [InlineData(1001, 1000, ".", "Kept as a CHD.")]
    [InlineData(0, 0, ".", "Kept as a CHD.")]
    [InlineData(60, 100, ", but the ISO could not be removed (In use), so both are kept.", "Kept as a CHD, 40% smaller, but the ISO could not be removed (In use), so both are kept.")]
    public void TheCompressingAfterABackupSaysWhatTheChdIs(long chd, long image, string removed, string said) => Assert.Equal(said, BackupTexts.KeptAsChd(chd, image, removed));

    [Theory]
    [InlineData(true, false, "DVDs as CHD, CDs as BIN/CUE")]
    [InlineData(true, true, "DVDs as CHD, CDs as CHD")]
    [InlineData(false, false, "DVDs as ISO, CDs as BIN/CUE")]
    [InlineData(false, true, "DVDs as ISO, CDs as CHD")]
    public void NewCopiesSayHowBothAreKept(bool dvdAsChd, bool cdAsChd, string line)
    {
        Assert.Equal(line, BackupTexts.Kept(dvdAsChd, cdAsChd));
        Assert.Equal("Change how new copies are kept: " + line, BackupTexts.ChangeKept(dvdAsChd, cdAsChd));
    }

    [Theory]
    [InlineData(true, 8, true, "Artwork, 8 MB memory card, check", "Artwork, 8 MB card, check", "_Memory card for each game: 8 MB")]
    [InlineData(true, 0, true, "Artwork, check", "Artwork, check", "_Memory card for each game: none")]
    [InlineData(false, 64, false, "64 MB memory card", "64 MB card", "_Memory card for each game: 64 MB")]
    [InlineData(false, 0, true, "Check", "Check", "_Memory card for each game: none")]
    [InlineData(false, 0, false, "The game alone", "The game alone", "_Memory card for each game: none")]
    public void InstallsSayWhatIsOnInOneOrder(bool artwork, int card, bool check, string line, string narrow, string item)
    {
        var options = new InstallOptions(artwork, card > 0, card > 0 ? card : 8, check);
        Assert.Equal(line, BackupTexts.Adds(options));
        Assert.Equal(narrow, BackupTexts.Adds(options, narrow: true));
        Assert.Equal(item, BackupTexts.CardsItem(options));
        Assert.Equal("Change what installs from this page add: " + char.ToLowerInvariant(line[0]) + line[1..], BackupTexts.ChangeAdds(options));
    }

    // No room on a FAT32 drive helps an ISO over 4 GB; where nobody knows how the drive is formatted, both causes are said.
    [Theory]
    [InlineData(4_509_715_660, "FAT32", "Its ISO would be one file of 4.20 GB, and its drive is FAT32, which holds no file of 4 GB or more, so it is kept as a CHD.")]
    [InlineData(4_509_715_660, null, "There was not enough room on its drive to convert it, or that drive is FAT32, which holds no file of 4 GB or more, so it is kept as a CHD.")]
    [InlineData(4_509_715_660, "NTFS", "There was not enough room on its drive to convert it, so it is kept as a CHD. Convert to ISO/BIN, under More ▾, converts it once there is room.")]
    [InlineData(4_294_967_295, null, "There was not enough room on its drive to convert it, so it is kept as a CHD. Convert to ISO/BIN, under More ▾, converts it once there is room.")]
    public void AConversionItsDriveTookNoMoreOfSaysWhy(long bytes, string? fileSystem, string said) =>
        Assert.Equal(said, BackupTexts.NotConverted(bytes, "4.20 GB", fileSystem));

    // The conversions went under More ▾, so the question that offers one says where they are.
    [Theory]
    [InlineData(true, false, "Later: select them, then More ▾, Convert to CHD.")]
    [InlineData(true, true, "Later: select it, then More ▾, Convert to CHD.")]
    [InlineData(false, false, "Later: select them, then More ▾, Convert to ISO/BIN.")]
    public void TheConversionLaterSaysWhere(bool toChd, bool one, string line) => Assert.Equal(line, BackupTexts.ConvertLater(toChd, one));
}
