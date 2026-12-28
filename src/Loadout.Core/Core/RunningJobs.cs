using Loadout.Drives;

namespace Loadout.Core;

/// <summary>
/// Every kind of work Loadout does that takes a while, in the whole app, in the order closing names it. An update waits for each,
/// and closing asks about those that change something. The App says what runs of each kind in one switch over these
/// (MainViewModel.Runs), which doesn't compile while a kind is left out; and RunningJobsTests fails when the App gets a new
/// flag of something that runs which none of these is named for.
/// </summary>
public enum JobKind
{
    /// <summary>A disc backup, the check of its copy, and compressing or converting copies.</summary>
    DiscBackup,

    /// <summary>An install on the PS2 or a drive, from Install or Back up discs, and those waiting for it.</summary>
    Install,

    /// <summary>Installed Games changing the games on a drive: removing, giving memory cards, saving a title.</summary>
    DriveGames,

    /// <summary>A drive's games renamed for its new loader.</summary>
    RenameForLoader,

    /// <summary>NHDDL and Neutrino copied to a drive.</summary>
    GetNhddl,

    /// <summary>Loadout Bay put on a USB stick.</summary>
    BayToStick,

    /// <summary>Prepare for PS2.</summary>
    PrepareDrive,

    /// <summary>A drive being ejected.</summary>
    EjectDrive,

    /// <summary>Artwork sent to the PS2, copied to a drive or downloaded.</summary>
    Artwork,

    /// <summary>The Apps page's work.</summary>
    Apps,

    /// <summary>Installed Games' work with the PS2, its read included.</summary>
    InstalledGames,

    /// <summary>A save or a restore of PS2 Setup, or what else it does with the PS2.</summary>
    Setup,

    /// <summary>A job of PS2 Setup's Files tab.</summary>
    FilesJob,

    /// <summary>A job of PS2 Setup's Memory cards tab, about which closing asks a question of its own.</summary>
    CardJob,

    /// <summary>Card changes cut short, looked for and put right.</summary>
    PutRight,

    /// <summary>The automatic backup of the PS2's saves.</summary>
    AutoBackup,

    /// <summary>The saves backups moving to another folder.</summary>
    MoveSaves,

    /// <summary>Disc images being read for Install's queue.</summary>
    QueueScan,

    /// <summary>Anything else that uses Loadout Bay, whatever it is.</summary>
    LoadoutBay,
}

/// <summary>Work under way. It is made by one of the three ways below, so whoever adds one says where on this PC it writes.</summary>
public sealed record RunningJob
{
    /// <summary>Among <see cref="Writes"/>: any drive, for work that doesn't say which.</summary>
    public const string AnyDrive = "*";

    private RunningJob(string what, string? closing, IReadOnlyList<string> writes)
    {
        What = what;
        Closing = closing;
        Writes = writes;
    }

    /// <summary>What Loadout does, to follow "Loadout is": "copying artwork to USBSTICK (X:)".</summary>
    public string What { get; }

    /// <summary>What closing Loadout does to it, in whole sentences; null for what closing may stop unasked, as a read.</summary>
    public string? Closing { get; }

    /// <summary>Closing's question where it asks about this job alone, in the words of the step the job is at; null for the general one.</summary>
    public ClosingWords? Alone { get; init; }

    /// <summary>Why Loadout can't close now: the job is at a step nothing stops. Null while closing may stop it.</summary>
    public string? Wait { get; init; }

    /// <summary>The folders and drives of this PC it writes to, or soon will.</summary>
    public IReadOnlyList<string> Writes { get; internal init; }

    /// <summary>It only reads: closing stops it unasked, and no drive waits for it.</summary>
    public static RunningJob Reading(string what) => new(what, null, []);

    /// <summary>It changes something on the PS2, and nothing on this PC but what is in Loadout's own data folder.</summary>
    public static RunningJob OnPs2(string what, string? closing) => new(what, closing, []);

    /// <summary>It writes in these places of this PC, folders or drives' roots, or <see cref="AnyDrive"/>; empty ones are none.</summary>
    public static RunningJob OnPc(string what, string? closing, params IEnumerable<string?> places) =>
        new(what, closing, [.. places.OfType<string>().Where(place => place.Length > 0)]);
}

/// <summary>The question closing Loadout asks: its title and its text, and its buttons, by their access labels.</summary>
public sealed record ClosingWords(string Title, string Body)
{
    public string Close { get; init; } = "_Close anyway";

    public string Stay { get; init; } = "_Keep Loadout open";

    /// <summary>What runs goes on without Loadout, or is offered again: closing stops and loses nothing, so its button is no danger's.</summary>
    public bool LosesNothing { get; init; }
}

/// <summary>What runs in the whole app: one list, which an update waits for and closing asks about.</summary>
public static class RunningJobs
{
    // What always writes on this PC while it runs. One of them that doesn't say where holds every drive, so that a folder forgotten in the
    // App costs an Eject that is off, never a stick pulled out in mid-write.
    private static readonly JobKind[] WritesHere =
    [
        JobKind.DiscBackup, JobKind.DriveGames, JobKind.RenameForLoader, JobKind.GetNhddl, JobKind.BayToStick, JobKind.PrepareDrive, JobKind.CardJob, JobKind.AutoBackup,
        JobKind.MoveSaves,
    ];

    /// <summary>What runs, in <see cref="JobKind"/>'s order. <paramref name="of"/> is asked for every kind there is.</summary>
    /// <param name="but">A kind to leave out, as an install does that asks what else there is.</param>
    public static IReadOnlyList<RunningJob> All(Func<JobKind, RunningJob?> of, JobKind? but = null)
    {
        ArgumentNullException.ThrowIfNull(of);
        var found = new List<RunningJob>();
        foreach (var kind in Enum.GetValues<JobKind>().Where(kind => kind != but))
        {
            // Loadout Bay's turn is held by most of the others: it is named only when none of them says what for.
            if (of(kind) is { } job && (kind != JobKind.LoadoutBay || found.Count == 0))
            {
                found.Add(job.Writes.Count == 0 && WritesHere.Contains(kind) ? job with { Writes = [RunningJob.AnyDrive] } : job);
            }
        }

        return found;
    }

    /// <summary>
    /// Whether any of them writes to the drive at <paramref name="root"/>, or into a folder on it: it can't be ejected then, and is
    /// never said to be free to remove.
    /// </summary>
    public static bool WritesTo(IEnumerable<RunningJob> running, string root)
    {
        ArgumentNullException.ThrowIfNull(running);
        ArgumentException.ThrowIfNullOrEmpty(root);
        return running.SelectMany(job => job.Writes).Any(place => place == RunningJob.AnyDrive || IsOn(place, root));
    }

    /// <summary>
    /// Whether a folder, or a file, is on the drive at <paramref name="root"/>, or is that root itself: by its path, or as Windows says for
    /// a drive that is mounted in a folder too (<see cref="Volumes.Same"/>).
    /// </summary>
    public static bool IsOn(string folder, string root)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        ArgumentException.ThrowIfNullOrEmpty(root);
        static string Whole(string path) => Path.GetFullPath(path).TrimEnd('\\') + "\\";
        return Whole(folder).StartsWith(Whole(root), StringComparison.OrdinalIgnoreCase) || Volumes.Same(Path.GetFullPath(folder), root);
    }

    /// <summary>Why Loadout can't close now: the first job at a step nothing stops; null where there is none.</summary>
    public static string? ClosingWaits(IEnumerable<RunningJob> running)
    {
        ArgumentNullException.ThrowIfNull(running);
        return running.Select(job => job.Wait).OfType<string>().FirstOrDefault();
    }

    /// <summary>The question closing asks, in a job's own words where it is the only one asked about; null when nothing runs that it asks about.</summary>
    public static ClosingWords? ClosingQuestion(IReadOnlyList<RunningJob> running)
    {
        ArgumentNullException.ThrowIfNull(running);
        return Closing(running) is not { } all ? null
            : running.Where(job => job.Closing is not null).ToList() is [{ Alone: { } alone }] ? alone
            : new ClosingWords("Close Loadout?", all);
    }

    /// <summary>What closing's question says of all that runs; null when nothing runs that it asks about.</summary>
    public static string? Closing(IEnumerable<RunningJob> running)
    {
        ArgumentNullException.ThrowIfNull(running);
        var parts = running.Select(job => job.Closing).OfType<string>().ToList();
        return parts.Count == 0 ? null : string.Join(" ", parts);
    }

    /// <summary>Why an update waits: "Loadout is copying a disc, and installing on the PS2. Update when that is done."; null when nothing runs.</summary>
    public static string? UpdateWaits(IEnumerable<RunningJob> running)
    {
        ArgumentNullException.ThrowIfNull(running);
        var what = running.Select(job => job.What).ToList();
        return what.Count == 0 ? null
            : "Loadout is " + string.Join(", ", what.SkipLast(1)) + (what.Count > 1 ? ", and " : string.Empty) + what[^1] + ". Update when that is done.";
    }

    /// <summary>What closing does to work that changes files on the PS2 or a drive step by step, where no page has better words.</summary>
    public static string StopsWhereItIs(string what) =>
        "Loadout is " + what + ". Closing stops it where it is: what is done stays, and what it is writing now may be left unfinished.";

    /// <summary>
    /// The installs: the one that has the place, and those that wait for it or are still being looked at, which are lost with the
    /// window. Null when there are none.
    /// </summary>
    /// <param name="savesFolder">Where a memory card an install on the PS2 replaces is backed up.</param>
    public static RunningJob? Installs(InstallTarget? held, IReadOnlyList<InstallTarget> waiting, string savesFolder)
    {
        ArgumentNullException.ThrowIfNull(waiting);
        if ((held ?? (waiting.Count > 0 ? waiting[0] : null)) is not { } first)
        {
            return null;
        }

        var closing = held is null ? "An install on " + first.Where + " is about to start. Closing drops it."
            : held.Drive is null ? "An install on the PS2 is running. Closing cancels it, and Loadout Bay removes what it has received of the game; a game it is already checking stays if the check passes."
            : "An install on " + held.Where + " is running. Closing cancels it, and what was written of the game is deleted.";
        var more = waiting.Count - (held is null ? 1 : 0);
        closing += more == 1 ? " Another one waits, on " + waiting[^1].Where + ", and isn't started."
            : more > 1 ? " " + more.ToString(System.Globalization.CultureInfo.InvariantCulture) + " more wait and aren't started."
            : string.Empty;
        var targets = held is null ? waiting : waiting.Prepend(held);
        return RunningJob.OnPc("installing on " + first.Where, closing, targets.Select(target => target.Drive?.Root ?? savesFolder));
    }
}
