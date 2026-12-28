using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Drives;
using Loadout.Setup;

namespace Loadout.App;

/// <summary>What runs in the whole app: the one list that an update waits for and that closing Loadout asks about.</summary>
public sealed partial class MainViewModel
{
    /// <summary>Why Loadout can't close now, as a job is at a step nothing stops: the window says so and stays open; null while there is none.</summary>
    public string? CloseWaits() => RunningJobs.ClosingWaits(RunningJobs.All(Runs));

    /// <summary>What closing Loadout would stop that changes something, as the question the window asks before it closes; null when nothing does.</summary>
    public ClosingWords? CloseWarning() => RunningJobs.ClosingQuestion(RunningJobs.All(Runs));

    /// <summary>That question as the window asks it: its button is red only where closing stops something. Enter never closes Loadout.</summary>
    public static Question ToQuestion(ClosingWords words)
    {
        ArgumentNullException.ThrowIfNull(words);
        return new Question(
            words.Title, words.Body, words.Close, words.Stay, words.LosesNothing ? QuestionKind.Question : QuestionKind.Warn, Destructive: !words.LosesNothing, CancelIsDefault: true);
    }

    /// <summary>Why an update waits: everything that runs, by name; null when nothing does.</summary>
    public string? UpdateWaits() => RunningJobs.UpdateWaits(RunningJobs.All(Runs));

    // What writes to a drive keeps it from being ejected, from being prepared and from being said to be free: everything on the list that
    // names a folder or a drive's root on it.
    private bool WritesTo(DriveTarget drive) => RunningJobs.WritesTo(RunningJobs.All(Runs), drive.Root);

    // The same without the installs, which ask it as they end.
    private bool OthersWriteTo(DriveTarget drive) => RunningJobs.WritesTo(RunningJobs.All(Runs, but: JobKind.Install), drive.Root);

    // What runs of a kind now, and where on this PC it writes. A new kind of job gets a JobKind, and this doesn't compile until it says
    // what runs of it: so there is no default, and CS8524, which would ask for one, is off here.
#pragma warning disable CS8524
    private RunningJob? Runs(JobKind kind) => kind switch
    {
        JobKind.DiscBackup => BackupRuns(),
        JobKind.Install => Install.Running(Settings.SavesFolder),
        JobKind.DriveGames => DriveGames?.IsWorking == true ? Changing("changing the games on " + DriveGames.WorkingOn, DriveGames.WorkingRoot) : null,
        JobKind.RenameForLoader => _renaming
            ? RunningJob.OnPc(
                "renaming the games on " + InstallTarget.NameOf(_renamingOn!),
                "Loadout is renaming the games on " + InstallTarget.NameOf(_renamingOn!) + " for their new loader. Closing stops it: the others keep their old names until you choose the loader again.",
                _renamingOn!.Root)
            : null,
        JobKind.GetNhddl => Target?.Nhddl is { IsBusy: true } nhddl
            ? RunningJob.OnPc(
                "getting NHDDL and Neutrino for a drive",
                "Loadout is getting NHDDL and Neutrino for a drive. Closing stops it, and they may not start from the drive until you get them again.",
                nhddl.WorkingRoot)
            : null,

        // Closing stops it unasked: what was on the stick stays.
        JobKind.BayToStick => Stick is { Writes.Count: > 0 } stick ? RunningJob.OnPc("putting Loadout Bay on a USB stick", null, stick.Writes) : null,

        // While it only looks at the drive, before its question, closing loses nothing; the drive stays in for it all the same.
        JobKind.PrepareDrive => Target?.Prepare is { IsBusy: true } prepare
            ? !prepare.IsErasing ? RunningJob.OnPc("looking at what is on a drive", null, prepare.WorkingRoot) : RunningJob.OnPc(
                "preparing a drive for the PS2",
                "Loadout is preparing a drive for the PS2. Closing doesn't stop that, but you won't see how it ends: leave the drive in for a few minutes, then check it.",
                prepare.WorkingRoot)
            : null,

        // Windows takes away the whole device, with every drive on it.
        JobKind.EjectDrive => Target?.Eject?.IsEjecting == true ? RunningJob.OnPc("ejecting a drive", null, RunningJob.AnyDrive) : null,
        JobKind.Artwork => !Artwork.IsBusy ? null
            : Artwork.SendingTo is { } where
                ? RunningJob.OnPc(
                    "copying artwork to " + where, "Loadout is copying artwork to " + where + ". Closing stops it; the pictures already copied stay.", Artwork.SendingRoot)
                : RunningJob.Reading("downloading artwork"),

        // Adding Loadout Bay to a start-up menu copies the menu to this PC first, and removing an app the app.
        JobKind.Apps => !Apps.IsBusy ? null
            : Apps is { IsRemoving: true, Changing: { } gone } ? RunningJob.OnPc(
                "removing " + gone + " from the PS2",
                "Loadout is removing " + gone + " from the PS2. Closing stops it: what is deleted by then stays deleted.",
                Setup.CopiesRoot())
            : Apps.Changing is { } app
                ? RunningJob.OnPc(
                    "changing " + app + " on the PS2",
                    "Loadout is changing " + app + " on the PS2. Closing stops it, and it may be left with some new files and some old ones, and not start until you install it again.",
                    Setup.CopiesRoot())
                : RunningJob.Reading("reading the PS2's apps"),

        // A memory card it replaces is backed up on this PC first.
        JobKind.InstalledGames => !InstalledReads() ? null
            : Installed.Changing is { } change ? Changing(change, Settings.SavesFolder)
            : RunningJob.Reading("reading from the PS2"),
        JobKind.Setup => Setup.IsSaving ? RunningJob.OnPc("saving PS2 Setup's changes to the PS2", SetupTexts.ClosingWhileSaving, Setup.CopiesRoot())
            // Its card jobs and Files jobs have their own kinds.
            : Setup.IsBusy && !Setup.MemoryCards.JobRuns && !Setup.Files.JobRuns ? RunningJob.Reading("reading how the PS2 is set up")
            : null,
        JobKind.FilesJob => Setup.Files.JobRuns
            ? RunningJob.OnPc("working on the PS2's files", Setup.Files.Closing, Drives(drive => Setup.Files.WritesTo(drive.Root))) with { Alone = Setup.Files.ClosingAlone, Wait = Setup.Files.ClosingWaits }
            : null,

        // Closing asks about it by itself, in the words of its kind (MainWindow.OnClosing).
        JobKind.CardJob => Setup.MemoryCards.JobRuns
            ? RunningJob.OnPc("working on a memory card", null, [Settings.SavesFolder, .. Drives(Setup.MemoryCards.WritesTo)])
            : null,
        JobKind.PutRight => PutRightRuns(),

        // Closing stops it without asking: each save is whole or not there, and the next Connect goes on.
        JobKind.AutoBackup => _autoBackups?.IsRunning == true ? RunningJob.OnPc("backing up the PS2's saves", null, Settings.SavesFolder) : null,
        JobKind.MoveSaves => Settings.IsMovingSaves
            ? RunningJob.OnPc(
                "moving the saves backups",
                "Loadout is moving the saves backups to their new folder. Closing stops it: no backup is lost, but some are in the new folder and some in the old one. Change… beside Saves in Settings moves the rest.",
                Settings.SavesFolder,
                Settings.MovingSavesTo)
            : null,
        JobKind.QueueScan => Install.IsScanning ? RunningJob.Reading("reading disc images for Install") : null,
        JobKind.LoadoutBay => BayTurn.Holder is not null ? RunningJob.Reading("using Loadout Bay on the PS2") : null,
    };
#pragma warning restore CS8524

    private static RunningJob Changing(string what, string place) => RunningJob.OnPc(what, RunningJobs.StopsWhereItIs(what), place);

    // The roots of the drives plugged in that a page says it writes to.
    private IEnumerable<string> Drives(Func<DriveTarget, bool> writes) => (Target?.Drives ?? []).Where(writes).Select(drive => drive.Root);

    private RunningJob? BackupRuns() => Backup.RunningWork is { Count: > 0 } what
        ? RunningJob.OnPc(string.Join(" and ", what), Backup.RunningBackup, Backup.Writes)
        : null;

    // The put-right's answers at a Connect, which may change a memory card (F7); its put-back of OPL's card (J2), a whole write and read
    // again; and a drive's cards put right as it is plugged in, which may write a card's backup back.
    private RunningJob? PutRightRuns()
    {
        string?[] closing =
        [
            _putRights.Answering ? CardTexts.ClosingWhilePuttingRight : null,
            _putRights.PuttingBack is { } card ? CardTexts.ClosingWhilePuttingBack(card) : null,
            Setup.MemoryCards.PuttingRightOn is { } plugged ? CardTexts.ClosingWhilePuttingRightOn(plugged) : null,
        ];
        var said = closing.OfType<string>().ToList();
        return said.Count == 0 ? null
            : RunningJob.OnPc(
                "checking a memory card after a change that didn't finish", string.Join(" ", said), [Settings.SavesFolder, .. Drives(Setup.MemoryCards.WritesTo)]);
    }
}
