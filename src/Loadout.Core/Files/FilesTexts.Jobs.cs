using System.Globalization;
using Loadout.Cards;
using Loadout.Core;

namespace Loadout.Files;

public static partial class FilesTexts
{
    /// <summary>The link of news about copies on this PC: File Explorer shows them.</summary>
    public const string ShowOnPcLink = "Show on this PC";

    /// <summary>The title of the dialog for the folder a copy goes to.</summary>
    internal static string ChooseFolderFor(IReadOnlyList<string> names) => "Choose where to copy " + Items(names) + " on this PC";

    /// <summary>The title of the dialog for the files or folders added to a folder.</summary>
    public static string ChooseToAdd(FolderRead into, bool folders)
    {
        ArgumentNullException.ThrowIfNull(into);
        return "Choose " + (folders ? "folders" : "files") + " to copy to " + FolderIn(into.Place, into.Inner);
    }

    /// <summary>The label of the link that brings back what a delete took: "Put it back", "Put them back".</summary>
    public static string PutBackLinkOf(FilesRestore restore)
    {
        ArgumentNullException.ThrowIfNull(restore);
        return PutBackLink(restore.Items.Count);
    }

    /// <summary>A copy on this PC that Show on this PC no longer finds.</summary>
    public static CardNews NotOnPcAnyMore(string path) => new(CardNewsKind.Warn, "The copy isn't there any more", Shown(path) + " was moved or deleted on this PC.");

    /// <summary>A job that has said nothing yet.</summary>
    internal static CardNews Begun(string host) => new(CardNewsKind.Busy, "Looking at the PS2's files", "Loadout Bay at " + host + ".");

    /// <summary>
    /// The rail's line of a job, on every page: how far it is as the job last said it, or what it is, and how much of it is done where that
    /// is known. Until it has <paramref name="begun"/>, as while the files are counted for its question, only that Loadout looks.
    /// </summary>
    internal static string Rail(FilesJobKind kind, string? told, double? percent, bool begun = true)
    {
        var line = told ?? kind switch
        {
            FilesJobKind.CopyToPc or FilesJobKind.CopyToPs2 or FilesJobKind.NewFolder or FilesJobKind.Rename or FilesJobKind.Delete or FilesJobKind.RestoreVersion
                or FilesJobKind.PutBack when !begun => "Looking at files",
            FilesJobKind.MakePartition or FilesJobKind.RemovePartition or FilesJobKind.Repair when !begun => "Looking at the disk",
            FilesJobKind.CopyToPc or FilesJobKind.CopyToPs2 => "Copying files",
            FilesJobKind.NewFolder => "Making a folder",
            FilesJobKind.Rename => "Renaming",
            FilesJobKind.Delete => DeletingRail,
            FilesJobKind.RestoreVersion => "Restoring a file",
            FilesJobKind.PutBack => "Restoring files",
            FilesJobKind.MakePartition => "Making a partition",
            FilesJobKind.RemovePartition => RemovingRail,
            FilesJobKind.Repair => "Repairing the list of games",
            FilesJobKind.ChooseOpl or FilesJobKind.StartBay or FilesJobKind.MoveOpl or FilesJobKind.SwitchOpl or FilesJobKind.FinishOpl or FilesJobKind.WatchOpl => OplRail,
            _ => "Checking a file",
        };
        return percent is { } done ? line + " · " + Math.Floor(Math.Clamp(done, 0, 100)).ToString("0", CultureInfo.InvariantCulture) + "%" : line;
    }

    /// <summary>The busy line after Cancel, while the job ends the step it is at, which may write a memory card (<paramref name="card"/>).</summary>
    internal static CardNews Stopping(CardNews line, bool card) => line with
    {
        Detail = Text("Stopping. Loadout ends the step it is at first, so no file is left half done.", card ? LeaveCardIn : string.Empty),
    };

    /// <summary>In a question whose yes changes a file a tab of PS2 Setup has unsaved changes for: null where neither has.</summary>
    internal static string? ChangesGo(bool opl, bool menu) => !opl && !menu ? null
        : "Your unsaved changes on the " + (opl && menu ? "OPL's settings and Start-up menu tabs" : opl ? "OPL's settings tab" : "Start-up menu tab") + " go too.";

    /// <summary>In a Restore's question, where nothing tells whether the memory card in the PS2 is the one the files were deleted from.</summary>
    internal const string MayBeAnotherCard = "Loadout can't tell whether this is the same memory card: look at its files first.";

    /// <summary>
    /// <paramref name="question"/> with what <paramref name="line"/> gives for each answer after its text, null for nothing, as a warning.
    /// A question for a name has one line, whatever is typed.
    /// </summary>
    internal static FileQuestion WithLine(FileQuestion question, Func<FileAnswer, string?> line)
    {
        var show = question.Show;
        var first = line(FileAnswer.Yes);
        var (kind, cancel) = first is null ? (question.Kind, question.CancelIsDefault) : (CardQuestionKind.Warn, true);
        return question with
        {
            Body = Text(question.Body, first ?? string.Empty),
            Kind = kind,
            CancelIsDefault = cancel,
            Show = show is null ? null : answer => show(answer) is var view && line(answer) is { } says
                ? view with { Body = Text(view.Body ?? question.Body, says), Kind = CardQuestionKind.Warn, CancelIsDefault = true } : view,
        };
    }

    /// <summary>Cancel's tooltip; <paramref name="begun"/> once the job does what its question asked.</summary>
    internal static string CancelJobTip(FilesJobKind kind, bool begun = false) => kind switch
    {
        FilesJobKind.MoveOpl when begun => OplCancelTip,
        FilesJobKind.WatchOpl => OplCancelTip,
        FilesJobKind.CopyToPc => "Stops the copy. The files already on this PC stay there.",
        FilesJobKind.CopyToPs2 or FilesJobKind.RestoreVersion or FilesJobKind.PutBack => "Stops the copy. The files already on the PS2 stay there.",
        FilesJobKind.Delete => "Stops it. What is deleted by then stays deleted.",
        FilesJobKind.Check or FilesJobKind.Leave => "Stops checking.",
        FilesJobKind.RemovePartition => "Stops it before anything is removed.",
        _ => "Stops it before anything is changed.",
    };

    /// <summary>
    /// Closing Loadout's question while a job runs, by the last line it said, <paramref name="line"/>: what is done and stays, and what
    /// becomes of the file it is at. <paramref name="begun"/> once the job changes or copies something, after its question. The text stands as it is until
    /// the answer, so it says nothing that a job going on under it makes untrue: only a delete, which waits meanwhile, has a count. <paramref name="asked"/>
    /// once a change of OPL's partition was asked of the PS2, which goes on with it.
    /// </summary>
    internal static ClosingWords Closing(FilesJobKind kind, CardNews? line, bool begun, bool asked = false)
    {
        if (kind == FilesJobKind.WatchOpl || (asked && kind is FilesJobKind.MoveOpl or FilesJobKind.SwitchOpl or FilesJobKind.FinishOpl))
        {
            return kind == FilesJobKind.FinishOpl ? OplClosingFinish : line?.Headline == OplStopping.Headline ? OplClosingStopped : OplClosing;
        }

        var (title, nothing, done) = kind switch
        {
            FilesJobKind.CopyToPc or FilesJobKind.CopyToPs2 => ("Stop the copy and close Loadout?", "Nothing is copied yet.", "copied"),
            FilesJobKind.RestoreVersion or FilesJobKind.PutBack => ("Stop restoring and close Loadout?", "Nothing is restored yet.", "restored"),
            FilesJobKind.Delete => ("Stop deleting and close Loadout?", "Nothing is deleted yet.", "deleted"),
            FilesJobKind.NewFolder => ("Close Loadout without making the folder?", "The folder isn't made yet.", string.Empty),
            FilesJobKind.Rename => ("Close Loadout without renaming?", "Nothing is renamed yet.", string.Empty),
            FilesJobKind.MakePartition => ("Close Loadout without making the partition?", "The partition isn't made yet.", string.Empty),
            FilesJobKind.RemovePartition => ("Close Loadout without removing the partition?", "Nothing is removed yet.", string.Empty),
            FilesJobKind.Repair => ("Close Loadout without repairing the list?", "Nothing is repaired yet.", string.Empty),
            FilesJobKind.ChooseOpl => ("Close Loadout without choosing OPL's partition?", "OPL's setting isn't written yet.", string.Empty),
            FilesJobKind.StartBay or FilesJobKind.MoveOpl => ("Close Loadout without changing OPL's partition?", "Nothing is changed yet.", string.Empty),
            FilesJobKind.SwitchOpl => ("Close Loadout without switching OPL?", "Nothing is changed yet.", string.Empty),
            FilesJobKind.FinishOpl => ("Close Loadout without changing the start-up menu?", "Nothing is changed yet.", string.Empty),
            _ => ("Stop checking and close Loadout?", "Checking changes nothing on the PS2.", string.Empty),
        };
        if (begun && kind == FilesJobKind.Delete && line?.Headline == CopyingBeforeDelete)
        {
            return new ClosingWords(title, nothing + " Loadout copies the files to this PC first.");
        }

        if (begun && done.Length > 0 && kind != FilesJobKind.Delete)
        {
            return new ClosingWords(title, (done == "copied" ? "The copy" : "Restoring") + " goes on until you answer. What is " + done + " by then stays. The one being copied "
                + (kind == FilesJobKind.CopyToPc ? "isn't kept." : "is left as it was."));
        }

        if (!begun || done.Length == 0 || line?.Files is not { } files)
        {
            return new ClosingWords(title, nothing);
        }

        // No new item goes while the question stands, but a folder under way can't pause: Loadout Bay's delete ends at any other command.
        var count = files.Done == 0 ? "No file is " + done + " yet." : Number(files.Done) + " of " + Files((int)files.Of) + (files.Done == 1 ? " is " : " are ") + done + ".";
        return new ClosingWords(title, count + " What it is deleting now may still go. The rest stays on the PS2.");
    }

    /// <summary>The same as a line of a question about all that runs.</summary>
    internal static string ClosingWhile(FilesJobKind kind, ClosingWords words)
    {
        ArgumentNullException.ThrowIfNull(words);
        if (words.LosesNothing)
        {
            // Those that closing doesn't stop, or not for good.
            return "Loadout is " + (kind == FilesJobKind.FinishOpl ? "finishing the change of" : "changing") + " OPL's partition. " + words.Body;
        }

        return "Loadout is " + kind switch
        {
            FilesJobKind.CopyToPc => "copying files to this PC",
            FilesJobKind.CopyToPs2 => "copying files to the PS2",
            FilesJobKind.RestoreVersion or FilesJobKind.PutBack => "restoring files on the PS2",
            FilesJobKind.Delete => "deleting files from the PS2",
            FilesJobKind.NewFolder => "making a folder on the PS2",
            FilesJobKind.Rename => "renaming on the PS2",
            FilesJobKind.MakePartition => "making a partition on the PS2's hard disk",
            FilesJobKind.RemovePartition => "removing a partition from the PS2's hard disk",
            FilesJobKind.Repair => "repairing the list of games on the PS2's hard disk",
            FilesJobKind.ChooseOpl => "choosing the partition with OPL's files",
            FilesJobKind.StartBay or FilesJobKind.MoveOpl or FilesJobKind.WatchOpl => "changing OPL's partition",
            FilesJobKind.SwitchOpl => "switching OPL to another partition",
            FilesJobKind.FinishOpl => "changing the PS2's start-up menu",
            _ => "checking a file on the PS2",
        } + ". Closing stops it. " + words.Body;
    }

    /// <summary>Closing Loadout at a step no Cancel stops, <paramref name="doing"/>: a message, and the window stays open (W21).</summary>
    internal static string CloseOnceDone(string doing) => "Loadout is " + doing + ". Close it once that is done.";

    /// <summary>An error nothing handled, in a job.</summary>
    internal static CardNews JobStopped { get; } =
        new(CardNewsKind.Error, "The job on the PS2's files stopped", "Loadout met an error it didn't expect. The Logs page has the details.");

    /// <summary>The news of a copy that sent nothing, for a delete.</summary>
    internal static CardNews AsDelete(CardNews news)
    {
        return news with { Headline = Deleted(news.Headline), Detail = Deleted(news.Detail) };

        static string Deleted(string text) => text.Replace("Nothing was copied", "Nothing was deleted", StringComparison.Ordinal)
            .Replace("Files can be copied", "Files can be deleted", StringComparison.Ordinal);
    }

    internal static CardNews DeleteIsOff(string why) => new(CardNewsKind.Warn, "Nothing was deleted", Ended(why));

    /// <summary>A name a damaged folder lists more than once: Loadout Bay would delete whichever it finds first.</summary>
    internal static string ListedTwice(Place place, string name) =>
        "This folder lists " + name + " more than once. It may be damaged, and Loadout can't tell which one to delete."
            + (place.Kind == PlaceKind.Stick ? " Plug" + InThisPcAndCheck : string.Empty);
}
