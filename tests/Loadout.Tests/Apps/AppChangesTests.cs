namespace Loadout.Apps;

public sealed class AppChangesTests
{
    [Fact]
    public void NothingChangedIsSaidOnlyWhenNothingDid()
    {
        var changes = new AppChanges("NHDDL");

        Assert.False(changes.Any);
        Assert.Equal("Nothing on the PS2 changed.", changes.Describe());
    }

    [Fact]
    public void LoadoutBayOnTheHardDiskAndInAMenuIsSaidInOneSentence()
    {
        var changes = new AppChanges("OPL");
        changes.BayPutOnHardDisk(done: true);
        changes.EntriesAdded([new BayEntryFile("FreeMcBoot", "mc1:/SYS-CONF/FREEMCB.CNF", "Loadout Bay in the menu", true)], complete: true);

        Assert.True(changes.Any);
        Assert.False(changes.AppTouched);
        Assert.Equal("Loadout Bay is on the hard disk and in FreeMcBoot's menu now.", changes.Describe());
    }

    [Fact]
    public void AnEntryAddedToOnlySomeOfTheFilesNamesEachFileWritten()
    {
        var changes = new AppChanges("OPL");
        changes.EntriesAdded(
            [
                new BayEntryFile("FreeMcBoot", "mass0:/FREEMCB.CNF", "Loadout Bay in the menu", true),
                new BayEntryFile("FreeMcBoot", "mc0:/SYS-CONF/FREEMCB.CNF", "Loadout Bay in the menu", false),
            ],
            complete: false);

        Assert.Equal("FREEMCB.CNF on the USB stick starts Loadout Bay now; the old one is kept.", changes.Describe());
    }

    [Fact]
    public void FilesAndPreviousVersionsAreSaidPlainly()
    {
        var update = new AppChanges("OPL");
        update.FileWritten(replaced: true);
        Assert.True(update.AppTouched);
        Assert.Equal("Some of OPL's files were replaced; Restore previous version puts them back.", update.Describe());

        var room = new AppChanges("NHDDL");
        room.BackupDeleted("OPL");
        room.BackupDeleted("wLaunchELF");
        room.FolderMade();
        Assert.Equal(
            "The previous versions of OPL and wLaunchELF were deleted to make room. An empty folder for NHDDL may be left in OPL's Apps; installing it again uses it.",
            room.Describe());

        var removal = new AppChanges("SMS");
        removal.MayHaveRemoved();
        Assert.Equal("Some of SMS may be deleted already; the list shows what is left.", removal.Describe());

        var bay = new AppChanges("OPL");
        bay.BayPutOnHardDisk(done: false);
        Assert.Equal("Loadout Bay's copy on the hard disk may be unfinished; Put on the hard disk… again replaces it.", bay.Describe());

        // Over one that is there: the new one is written beside it, and takes its place only once it is whole.
        var saved = new AppChanges("Loadout Bay");
        saved.BayPutOnHardDisk(done: false, overOne: true);
        Assert.True(saved.Any);
        Assert.Equal("The Loadout Bay saved there is whole and still starts. Save it on the PS2… tries again.", saved.Describe());
    }

    [Fact]
    public void AStoppedActionSaysWhyAndWhatChangedAndAHalfDoneUpdateSaysWhatWasDoneFirst()
    {
        Assert.Equal(
            "Loadout Bay keeps it as it is. Nothing on the PS2 changed.",
            new AppChanges("wLaunchELF").Stopped("Loadout Bay keeps it as it is."));

        var room = new AppChanges("NHDDL");
        room.BackupDeleted("OPL");
        Assert.Equal(
            "The connection to Loadout Bay was lost. OPL's previous version was deleted to make room.",
            room.Stopped("The connection to Loadout Bay was lost."));

        var halfway = new AppChanges("OPL");
        halfway.BayPutOnHardDisk(done: true);
        halfway.EntriesAdded([new BayEntryFile("FreeMcBoot", "mc1:/SYS-CONF/FREEMCB.CNF", "Loadout Bay in the menu", true)], complete: true);
        Assert.Equal(
            "Loadout Bay is on the hard disk and in FreeMcBoot's menu now. The connection to Loadout Bay was lost. The old OPL is as it was.",
            halfway.Stopped("The connection to Loadout Bay was lost.", update: true));
        Assert.Equal(
            "Loadout Bay is on the hard disk and in FreeMcBoot's menu now. The update was cancelled. The old OPL is as it was.",
            halfway.Cancelled(update: true));

        var untouched = new AppChanges("OPL");
        Assert.Equal("Nothing on the PS2 changed.", untouched.Stopped(string.Empty, update: true));
        Assert.Equal("Nothing on the PS2 changed.", untouched.Cancelled(update: true));

        var replaced = new AppChanges("OPL");
        replaced.FileWritten(replaced: true);
        Assert.Equal(
            "It was cancelled. Some of OPL's files were replaced; Restore previous version puts them back.",
            replaced.Cancelled(update: true));
    }
}
