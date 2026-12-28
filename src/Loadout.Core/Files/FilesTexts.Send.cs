using Loadout.Bay;
using Loadout.Cards;

namespace Loadout.Files;

public static partial class FilesTexts
{
    /// <summary>A file on this PC that isn't what it was when the copy came to it (W11).</summary>
    internal const string ChangedHere = "It changed on this PC while Loadout copied it.";

    /// <summary>
    /// -EBUSY from a stick Loadout Bay still lists: the file, its <c>.bak</c> or its <c>.part</c> shares its clusters with
    /// another name, as a rename cut short leaves it.
    /// </summary>
    internal const string TwoNames = "The USB stick lists it, or its older copy, under two names" + AsACutDoes;

    /// <summary>The same with the file's name, where the news doesn't name it: a save of OPL's settings, or a menu item.</summary>
    internal static string StickTwoNames(string name) => "The USB stick lists " + name + ", or its older copy, under two names" + AsACutDoes;

    /// <summary>The same of Loadout Bay's own file, which its update is to replace.</summary>
    internal static string BayTwoNames { get; } = StickTwoNames("loadout-bay.elf") + " Then update Loadout Bay again.";

    private const string AsACutDoes = ", which can happen when the PS2 goes off during a change. Plug" + InThisPcAndCheck;

    /// <summary>What was added to the copy or is in it, by its path from what was added: <c>CFG\a.cfg</c>.</summary>
    internal static string Shown(PcItems items, PcItem item) =>
        item.Parent < 0 ? item.Name : Shown(items, items.Items[item.Parent]) + "\\" + item.Name;

    /// <summary>The device's error at one file (F20) or folder.</summary>
    internal static string ErrorAtFile(Place place, bool folder) =>
        folder ? ErrorAtFile(place).Replace("this file", "this folder", StringComparison.Ordinal) : ErrorAtFile(place);

    internal static string CopyHereChanged(string name) => "This PC's copy of the old " + name + " changed before the new one was sent.";

    // --- Copy to the PS2: busy ---

    internal static string CopyingToPs2(CopyToPs2Plan plan) => (plan.Restores ? "Restoring " : "Copying ") + Items(Added(plan)) + " to " + Into(plan);

    /// <summary>The copy of an old file that comes before the new one: "First the old BOOT.ELF to this PC · 1.1 of 3.4 MB".</summary>
    internal static string OldFirst(string name, long read, long size) => "First the old " + name + " to this PC · " + Of(read, size);

    // --- Copy to the PS2: before anything is sent ---

    /// <summary>What the plan goes by isn't there as it was (F8).</summary>
    internal static CardNews ChangedSinceRead(Place place) => new(
        CardNewsKind.Warn, TheDevice(place) + " changed since Loadout read it", "Nothing was copied. Check the files and try again.");

    // One that can't be told from another (ListedPs2).
    internal static CardNews MaybeAnotherPs2(OtherPs2Exception other, string host) => new(
        CardNewsKind.Warn, other.Headline, "Loadout can't tell whether the PS2 at " + host + " is the one whose files it shows, so nothing on it was changed. Connect again to see its files.");

    /// <summary>Another PS2 answers, as <paramref name="answers"/> says it (<see cref="Ps2Texts.AnswersAt"/>).</summary>
    internal static CardNews AnotherPs2(string answers) => new(CardNewsKind.Warn, answers, "Nothing was copied. Connect again to see its files.");

    /// <summary>A copy with nothing to send: all is there and skipped, or an empty folder that is there already.</summary>
    internal static CardNews NothingToSend(CopyToPs2Plan plan)
    {
        var names = Added(plan);
        var one = names.Count == 1;
        return plan.Files.Count > 0
                ? new CardNews(CardNewsKind.Info, "Nothing was copied", (plan.Files.Count == 1 ? "The file is " : "The " + Files(plan.Files.Count) + " are ") + In(plan) + " already.")
            : plan.Question is not null ? new CardNews(CardNewsKind.Warn, "Nothing was copied", "Nothing of it can be copied here.")
            : new CardNews(
                CardNewsKind.Info, "Nothing was copied",
                Named(names) + (one ? " is " : " are ") + In(plan) + " already, and there's nothing in " + (one ? "it" : "them") + " to copy.");
    }

    // --- Copy to the PS2: its end ---

    /// <summary>The news of a copy to the PS2, however it ended.</summary>
    internal static CardNews SentToPs2(SendEnd end)
    {
        var place = end.Plan.Into.Place;
        const string ConnectAgain = "Connect again to see what's there.";
        return end.Stop switch
        {
            CopyStop.None => Finished(end),
            CopyStop.Cancelled => Stopped(
                CardNewsKind.Warn, "Copy stopped", end.Copied > 0 ? Arrived(end) + " copied to " + Into(end.Plan) + "." : Nothing(end), WhenStopped(end), string.Empty),
            CopyStop.Lost => Stopped(CardNewsKind.Error, "The copy stopped: the connection to Loadout Bay was lost", Count(end), Half(end), ConnectAgain),
            CopyStop.Gone when place.Kind != PlaceKind.Partition => Stopped(
                CardNewsKind.Error, Capital(place.InWords) + " isn't in the PS2 any more", Count(end), end.Unsure ? Half(end) : string.Empty,
                "Put it back, then Connect again."),
            CopyStop.Swapped => Stopped(
                CardNewsKind.Warn, TheDevice(place) + " changed since Loadout read it",
                end.Copied > 0 && !end.SamePlace ? Number(end.Copied) + " of " + Files(end.Files) + " went to " + TheOneBefore(place) + "." : Count(end), end.Unsure ? Half(end) : string.Empty, "Check the files and try again."),
            CopyStop.Busy => Stopped(CardNewsKind.Warn, "Loadout Bay is installing a game", Count(end), Half(end), "Files can be copied when it's done."),
            CopyStop.Waits => Stopped(CardNewsKind.Warn, HasToWait, Text(Ended(end.Reason), Count(end)), Half(end), string.Empty),
            CopyStop.Ps2Full => Stopped(
                CardNewsKind.Error, "There isn't room " + At(place), end.Copied > 0 ? Arrived(end) + " copied; the rest weren't." : Count(end), Half(end),
                end.Unsure ? ConnectAgain : IsOpl(place, end.Plan.Setup) ? MakeRoomInIt : string.Empty),
            CopyStop.Protected => Stopped(
                CardNewsKind.Error, TheDevice(place) + " is write-protected", Count(end), end.Unsure ? Half(end) : string.Empty,
                place.Kind == PlaceKind.Stick ? "Slide its lock off, then Connect again." : string.Empty),
            CopyStop.PcFull => Stopped(
                CardNewsKind.Error, "There isn't room on " + Drive(end.Reason), "Loadout copies the files it replaces to this PC first. " + Count(end), Half(end),
                MakeRoomForCopies),
            CopyStop.Failed => Stopped(
                CardNewsKind.Error, "Loadout Bay couldn't copy " + end.Half,
                Text(Ended(end.Reason), end.Copied > 0 ? Count(end) : string.Empty), end.HalfWhole ? Half(end) : end.Half + " on the PS2 may be unfinished or missing.",
                Text(end.Copied == 0 && end.Files > 1 ? "Nothing else was copied." : string.Empty, ConnectAgain)),
            _ => Stopped(CardNewsKind.Error, "The copy to " + Into(end.Plan) + " stopped", Text(Ended(end.Reason), Count(end)), Half(end), string.Empty),
        };

        CardNews Stopped(CardNewsKind kind, string headline, string count, string half, string last) =>
            new(kind, headline, Text(count, half, NotSent(end), SkippedThere(end), last));
    }

    private static CardNews Finished(SendEnd end)
    {
        var plan = end.Plan;
        if (end.Failures.Count > 0)
        {
            var one = end.Failures.Count == 1 && end.NotCopied <= 1 ? end.Failures[0] : null;
            var others = end.Copied == 0 ? Nothing(end)
                : one is not null && end.Copied == end.Files - end.NotCopied && end.NotCopied == 1
                    ? (end.Copied == 1 ? "The other file was copied." : "The other files were copied.")
                : Count(end);
            return new CardNews(
                CardNewsKind.Error,
                one is null ? "Loadout couldn't copy " + (end.NotCopied == 0 ? "everything" : Files(end.NotCopied))
                    : one.OnPc ? "Loadout couldn't copy " + one.Name
                    : "Loadout Bay couldn't " + (one.Reads ? "read " : "copy ") + one.Name,
                Text(one is { OnPc: false } ? Ended(one.Reason) : NotSent(end), others, KeptAsBak(end), SkippedThere(end)));
        }

        if (plan.Version is { } version)
        {
            return new CardNews(CardNewsKind.Ok, plan.Items.Items[0].Name + " is restored", version + " The one it replaced is kept.");
        }

        // All that was added, by its name or number, else the files that went, of how many where some couldn't.
        var files = plan.Items.Items.Count(item => !item.IsFolder);
        var leftOut = files - plan.Files.Count + plan.Items.LeftOut.Count;
        var what = end.Copied == files && leftOut == 0 ? "Copied " + Items(Added(plan))
            : end.Copied == 0 ? "Copied " + (end.Folders == 1 ? "1 new folder" : Number(end.Folders) + " new folders")
            : "Copied " + (leftOut == 0 ? string.Empty : Number(end.Copied) + " of ") + Files(leftOut == 0 ? end.Copied : files + plan.Items.LeftOut.Count);
        var rest = leftOut > 0 && end.Copied > 0 && end.Copied == end.Files && end.Files == plan.Files.Count;
        var more = Text(
            leftOut == 0 ? string.Empty
                : (rest ? leftOut == 1 ? "The other one" : "The other " + Number(leftOut) : Files(leftOut)) + " can't go " + (plan.Restores ? "back" : "there")
                    + ", as the question said.",
            KeptAsBak(end), SkippedThere(end));
        if (plan.Restores)
        {
            // An app or another folder is one thing, whatever is in it.
            var from = files == 1 ? "From its copy on this PC, which stays there." : (Added(plan).Count == 1 ? "From its" : "From their") + " copies on this PC, which stay there.";
            return new CardNews(
                leftOut == 0 ? CardNewsKind.Ok : CardNewsKind.Warn, "Put back" + what["Copied".Length..] + " " + In(plan), files == 0 ? more : Text(from, more));
        }

        return new CardNews(leftOut == 0 ? CardNewsKind.Ok : CardNewsKind.Warn, what + " to " + Into(plan), more);
    }

    // The names of what was added itself, as this PC has them.
    private static List<string> Added(CopyToPs2Plan plan) =>
        [.. plan.Items.Items.Where(item => item.Parent < 0).Select(item => item.Name), .. plan.Items.LeftOut.Where(item => item.Parent < 0).Select(item => item.Name)];

    private static string Into(CopyToPs2Plan plan) => FolderIn(plan.Into.Place, plan.Into.Inner);

    // "in APPS in +OPL", "on the USB stick".
    private static string In(CopyToPs2Plan plan) => plan.Into.Inner.Length > 0 ? "in " + Into(plan) : At(plan.Into.Place);

    // The stick, card or partition at a headline's start.
    private static string TheDevice(Place place) => place.Kind switch
    {
        PlaceKind.Stick => "The USB stick in the PS2",
        PlaceKind.Partition => place.InWords,
        _ => Capital(place.InWords),
    };

    // "5 of 12 files were", "1 of 1 file was".
    private static string Arrived(SendEnd end) => Number(end.Copied) + " of " + Files(end.Files) + (end.Files == 1 ? " was" : " were");

    private static string Nothing(SendEnd end) => end.Folders switch
    {
        0 => "Nothing was copied.",
        1 => "No file was copied. 1 new folder was made.",
        _ => "No file was copied. " + Number(end.Folders) + " new folders were made.",
    };

    // How many arrived; nothing when none did for certain and one may have.
    private static string Count(SendEnd end) => end.Copied > 0 ? Arrived(end) + " copied." : end.Unsure ? string.Empty : Nothing(end);

    // What became of the file the copy was at.
    private static string Half(SendEnd end) =>
        end.Half is not { } name ? string.Empty
        : end.Unsure ? "Loadout doesn't know whether " + name + " was copied."
        : "The one being copied, " + name + ", " + (end.HalfReplaces ? "is as it was on the PS2." : "isn't on the PS2.");

    private static string WhenStopped(SendEnd end) =>
        end.Half is null ? string.Empty : "The one being copied when you stopped, " + end.Half + ", " + (end.HalfReplaces ? "is as it was." : "isn't on the PS2.");

    // The first files that failed while the others went on, each with why, and how many more.
    private static string NotSent(SendEnd end)
    {
        var more = end.Failures.Count - NamesTold;
        return Text(
            [
                .. end.Failures.Take(NamesTold).Select(failure => "Not copied: " + failure.Name + " · " + Ended(failure.Reason)),
                more > 0 ? "Logs has " + Number(more) + " more." : string.Empty,
            ]);
    }

    // The way back, by the button that offers the PS2's .bak and this PC's copies.
    private static string KeptAsBak(SendEnd end) => end.Replaced switch
    {
        0 => string.Empty,
        1 => "The old one is kept: Restore… brings it back.",
        _ => "The " + Number(end.Replaced) + " old ones are kept: Restore… brings one back.",
    };

    private static string SkippedThere(SendEnd end) => (end.Plan.Files.Count - end.Files) switch
    {
        0 => string.Empty,
        1 => "1 file that was there already was skipped.",
        var skipped => Files(skipped) + " that were there already were skipped.",
    };
}
