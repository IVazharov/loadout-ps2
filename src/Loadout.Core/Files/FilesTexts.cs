using System.Globalization;
using Loadout.Bay;
using Loadout.Cards;

namespace Loadout.Files;

/// <summary>
/// The Files tab's words for its jobs. Names are as they are on the PS2; a place is told in words, a folder on this PC as
/// <see cref="Shown"/> has it, and a path on the PS2 never.
/// </summary>
public static partial class FilesTexts
{
    /// <summary>How many names a line of news gives before it counts the rest.</summary>
    internal const int NamesTold = 3;

    /// <summary>How many names a question lists before it counts the rest.</summary>
    internal const int ItemsListed = 100;

    // After "Plug", for a USB stick with one file under two names: the way to its check, in Windows' own words.
    private const string InThisPcAndCheck = " the stick into this PC, right-click it in File Explorer, then Properties, Tools, Check.";

    // The time a question that isn't given its limits says from here on; a shorter one isn't worth a sentence.
    private static TimeSpan TellFrom => FilesLimits.Default.AskFrom;

    private const string LeaveCardIn = "Leave the card in the PS2, and the PS2 on, until it's done.";

    /// <summary>A folder on this PC in a sentence: "Documents\PS2 Files", or its whole path outside the user's Documents.</summary>
    public static string Shown(string folder)
    {
        var documents = Loadout.Persistence.UserFolders.Documents;
        return documents.Length == 0 ? folder : CardTexts.FolderShown(folder, documents);
    }

    /// <summary>What was selected, in a headline: "BOOT.ELF", or "3 items".</summary>
    internal static string Items(IReadOnlyList<string> names) => names.Count == 1 ? names[0] : Number(names.Count) + " items";

    internal static string Files(int count) => Number(count) + (count == 1 ? " file" : " files");

    private static string Number(long count) => count.ToString("N0", CultureInfo.InvariantCulture);

    internal static string Capital(string words) => char.ToUpperInvariant(words[0]) + words[1..];

    // "a", "a and b", "a, b and c", "a, b, c and 4 more".
    private static string Named(IReadOnlyList<string> names, bool all = false) =>
        names.Count > NamesTold && !all ? string.Join(", ", names.Take(NamesTold)) + " and " + Number(names.Count - NamesTold) + " more"
        : names.Count > 1 ? string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1]
        : names[0];

    // The drive a folder is on, in a sentence: "this PC's drive C:", "\\nas\share".
    private static string Drive(string folder) => Path.GetPathRoot(folder) switch
    {
        [_, ':', ..] root => "this PC's drive " + root[..2],
        { Length: > 0 } share => share,
        _ => "this PC",
    };

    // --- Busy lines ---

    internal static string CopyingToPc(IReadOnlyList<string> names) => "Copying " + Items(names) + " to this PC";

    /// <summary>
    /// The rail's line of a copy: "Copying 3 of 12", the file it is at. The rail has room for a percentage beside it with two numbers of three digits;
    /// from 1,000 files on it is "Copying 2,000 files", and the percentage alone says how far it is.
    /// </summary>
    internal static string CopyingRail(int behind, int files) =>
        files <= 1 ? "Copying files"
        : files < 1000 ? "Copying " + Number(Math.Min(behind + 1, files)) + " of " + Number(files)
        : "Copying " + Files(files);

    /// <summary>
    /// How far a copy is: "3 of 12 files · 1.1 of 3.4 MB · about 2 minutes left", and before its own speed is known
    /// (<paramref name="left"/> null) "0 of 12 files · about 2 minutes" (W5).
    /// </summary>
    internal static string Copying(int behind, int files, long bytesBehind, long bytes, TimeSpan whole, TimeSpan? left)
    {
        var count = Number(behind) + " of " + Files(files);
        return left is null
            ? count + " · " + TransferTime.Words(whole)
            : count + " · " + Of(bytesBehind, bytes) + " · " + TransferTime.Words(left.Value) + " left";
    }

    // "1.1 of 3.4 MB", "512 KB of 3.4 MB".
    private static string Of(long done, long all)
    {
        var (first, last) = (FileSize.Text(done), FileSize.Text(all));
        var unit = first.LastIndexOf(' ');
        return (last.EndsWith(first[unit..], StringComparison.Ordinal) ? first[..unit] : first) + " of " + last;
    }

    internal static CardNews Counting(string folder, int files) =>
        new(CardNewsKind.Busy, "Counting what's in " + folder, files == 0 ? string.Empty : Files(files) + " so far.");

    internal static CardNews Waiting(BayUse holder, BayUse waiting) => new(CardNewsKind.Busy, BayTurn.Waiting, BayTurn.UsingIt(holder, waiting));

    // --- Copy to this PC: before it starts ---

    /// <summary>What a slow copy with the USB stick takes, and that it holds the PS2 (W4).</summary>
    internal static string SlowStick(long bytes, TimeSpan time) =>
        "Copying " + FileSize.Text(bytes) + " takes " + SlowFor(time);

    // "about 50 minutes, as the PS2's USB ports are slow. Until it's done, …"
    private static string SlowFor(TimeSpan time) =>
        TransferTime.Words(time) + ", as the PS2's USB ports are slow. Until it's done, Loadout can't do anything else on the PS2. You can stop it while it copies.";

    /// <summary>The time of any other copy, in a question that shows for another reason.</summary>
    internal static string Takes(long bytes, TimeSpan time) => "Copying " + FileSize.Text(bytes) + " takes " + TransferTime.Words(time) + ".";

    internal static string AskCopyToPc(IReadOnlyList<string> names) => "Copy " + Items(names) + " to this PC?";

    internal static string AskReplaceOnPc(IReadOnlyList<string> there) =>
        "Replace " + (there.Count == 1 ? there[0] : Files(there.Count)) + " on this PC?";

    internal static string AreThere(int count, string folder) => (count == 1 ? "It's in " : "These are in ") + folder + " already.";

    /// <summary>The picker for files already on this PC, its options in <see cref="OnPcAlready"/>'s order.</summary>
    internal static CardPicker AlreadyOnPc(int count, bool recycleBin)
    {
        var one = count == 1;
        var goes = recycleBin ? (one ? "goes" : "go") + " to the Recycle Bin)" : (one ? "is" : "are") + " deleted for good: this drive has no Recycle Bin)";
        return new CardPicker(
            "Already on this PC",
            [
                (one ? "Replace it (the old one " : "Replace them (the old ones ") + goes,
                one ? "Keep both (the copy gets (2) in its name)" : "Keep both (the copies get (2) in their names)",
                one ? "Skip it" : "Skip them",
            ],
            [true, true, true],
            0);
    }

    /// <summary>The names a question lists, those past <see cref="ItemsListed"/> counted.</summary>
    internal static IReadOnlyList<string> Listed(IReadOnlyList<string> names) =>
        names.Count <= ItemsListed ? names : [.. names.Take(ItemsListed), "and " + Number(names.Count - ItemsListed) + " more"];

    internal static string NoRoomNote(string folder, long need, long free) =>
        "There isn't room on " + Drive(folder) + " for this: it needs " + FileSize.Text(need) + ", and " + FileSize.Text(free) + " is free there.";

    internal static CardNews NoRoomOnPc(string folder, long need, long free) => new(
        CardNewsKind.Error, "There isn't room on " + Drive(folder),
        "The copy needs " + FileSize.Text(need) + ", and " + FileSize.Text(free) + " is free there. Nothing was copied.");

    /// <summary>The way out where this PC's drive has no room for what Loadout copies to it before it deletes, removes or replaces: Settings' <see cref="FilesFolder.Row"/>, called as every message calls it.</summary>
    internal const string MakeRoomForCopies = "Make room there, or choose another files backups folder in Settings.";

    internal static CardNews OnlyBig(IReadOnlyList<string> big) => new(CardNewsKind.Warn, "Nothing was copied", TooBig(big));

    internal static CardNews NotCounted(string folder, string message) =>
        new(CardNewsKind.Error, "Loadout Bay couldn't read what's in " + folder, message + " Nothing was copied.");

    /// <summary>The headline over what Loadout Bay itself says a change waits for (<see cref="CopyStop.Waits"/>).</summary>
    internal const string HasToWait = "This has to wait";

    /// <summary>No connection to Loadout Bay for the copy, in the connection's own words.</summary>
    internal static CardNews NotConnected(string message) => new(CardNewsKind.Error, "Nothing was copied", message);

    internal static CardNews StoppedBefore { get; } = new(CardNewsKind.Warn, "Copy stopped", "Nothing was copied.");

    /// <summary>Why no job begins while the drive of the files backups is being prepared or ejected: what a job deletes or replaces is copied there first.</summary>
    public static CardNews CopiesDriveBusy(string held) => new(
        CardNewsKind.Warn, "Nothing was changed", "Loadout copies what it deletes or replaces to this PC first, and the drive of those copies is busy: " + held + ".");

    /// <summary>Why nothing is copied into the folder picked while its drive is being prepared or ejected.</summary>
    public static CardNews FolderDriveBusy(string held) => new(CardNewsKind.Warn, "Nothing was copied", "The drive of the folder you chose is busy: " + held + ".");

    // --- Copy to this PC: its end ---

    /// <summary>What a job says where the connection it made again was another PS2's; empty for any other failure.</summary>
    internal static string OtherAnswers(LoadoutBayException failure) =>
        failure is OtherPs2Exception other ? other.Told ? other.Headline + "." : "Another PS2 may answer at its address now." : string.Empty;

    /// <summary>The news of a copy to this PC, however it ended.</summary>
    internal static CardNews CopiedToPc(CopyToPcEnd end)
    {
        var folder = Shown(end.Plan.ToFolder);
        var place = end.Plan.From.Place;
        return end.Stop switch
        {
            CopyStop.None => Finished(end, folder),
            CopyStop.Cancelled => Stopped(CardNewsKind.Warn, "Copy stopped", string.Empty, string.Empty),
            CopyStop.Lost => Stopped(
                CardNewsKind.Error, "The copy stopped: the connection to Loadout Bay was lost", end.Other, "Connect again to see what's there."),
            CopyStop.Gone => place.Kind == PlaceKind.Partition
                ? Stopped(CardNewsKind.Error, "The copy to this PC stopped", Ended(end.Reason), string.Empty)
                : Stopped(CardNewsKind.Error, Capital(place.InWords) + " isn't in the PS2 any more", string.Empty, "Put it back, then Connect again."),
            CopyStop.Swapped => Stopped(
                CardNewsKind.Warn,
                (place.Kind == PlaceKind.Stick ? "The USB stick in the PS2" : Capital(place.InWords)) + " changed since Loadout read it",
                string.Empty,
                Text(end.Copied.Count > 0 ? Named(end.Copied) + " came from " + TheOneBefore(place) + "." : string.Empty, "Check the files and try again.")),
            CopyStop.Busy => Stopped(CardNewsKind.Warn, "Loadout Bay is installing a game", string.Empty, "Files can be copied when it's done."),
            CopyStop.Waits => Stopped(CardNewsKind.Warn, HasToWait, Ended(end.Reason), string.Empty),
            CopyStop.PcFull => Stopped(CardNewsKind.Error, "There isn't room on " + Drive(end.Plan.ToFolder), string.Empty, string.Empty),
            _ => Stopped(CardNewsKind.Error, "The copy to this PC stopped", Ended(end.Reason), string.Empty),
        };

        // How far it came, what became of the file it was at, and what else there is to say.
        CardNews Stopped(CardNewsKind kind, string headline, string first, string last)
        {
            var half = end.Half is not { } name ? string.Empty
                : end.Stop == CopyStop.Cancelled ? "The half-copied one was deleted."
                : "The half-copied one, " + name + ", was deleted.";
            return new CardNews(
                kind, headline,
                Text(
                    first, end.Copied.Count == 0 ? "Nothing was copied." : Count(end, folder), half, NotCopied(end), Left(end.Plan), Skipped(end), Beside(end),
                    Renamed(end), last));
        }
    }

    // The stick or card a copy began with, where another is in the PS2 now.
    private static string TheOneBefore(Place place) => "the " + (place.Slot is null ? "stick" : "card") + " that was in before";

    /// <summary>Windows' failure to write in a folder on this PC, in words, without a full stop.</summary>
    internal static string PcFailure(Exception failure, string folder)
    {
        var drive = Capital(Drive(folder));
        return PcFile.DriveGone(failure) ? drive + " isn't there any more"
            : CardTexts.WindowsFailure(failure, Shown(folder), drive, folder: true) ?? "Windows couldn't write to " + Shown(folder);
    }

    /// <summary>A file that got shorter, by its name's bytes.</summary>
    internal static string Changed(string name) => BayWire.NameText(name) + " changed on the PS2 since Loadout listed it.";

    /// <summary>The device's error at one file (F20).</summary>
    internal static string ErrorAtFile(Place place) => (place.Kind switch
    {
        PlaceKind.Stick => "The USB stick",
        PlaceKind.Partition => "The hard disk",
        _ => Capital(place.InWords),
    }) + " gave an error at this file.";

    private static CardNews Finished(CopyToPcEnd end, string folder)
    {
        var plan = end.Plan;
        var into = "In " + folder + ".";
        var left = Left(plan);
        if (end.Failures.Count > 0)
        {
            var one = end.Failures.Count == 1 && end.NotCopied <= 1 ? end.Failures[0] : null;
            var others = end.Copied.Count == 0 ? "Nothing was copied."
                : one is not null && left.Length == 0 && end.Skipped == 0
                    ? (end.Copied.Count == 1 ? "The other file was copied. " : "The other files were copied. ") + into
                : Count(end, folder);
            var headline = one is null ? "Loadout couldn't copy " + (end.NotCopied == 0 ? "everything" : Files(end.NotCopied))
                : one.OnPc ? "Loadout couldn't write " + one.Name + " on this PC"
                : "Loadout Bay couldn't " + (one.Reads ? "read " : "copy ") + one.Name;
            return new CardNews(
                CardNewsKind.Error, headline, Text(one is null ? NotCopied(end) : Ended(one.Reason), others, left, Skipped(end), Beside(end), Renamed(end)));
        }

        if (left.Length > 0)
        {
            if (end.Copied.Count == 0)
            {
                return new CardNews(CardNewsKind.Warn, "Nothing was copied", Text(left, Skipped(end)));
            }

            return new CardNews(
                CardNewsKind.Warn,
                "Copied " + (plan.Big.Count > 0 ? Number(end.Copied.Count) + " of " + Files(end.Files + plan.Big.Count) : Items(plan.Names)) + " to this PC",
                Text(into, left, Skipped(end), Beside(end), Renamed(end)));
        }

        var kind = end.Beside.Count > 0 ? CardNewsKind.Warn : CardNewsKind.Ok;
        return end.Skipped == 0 ? new CardNews(kind, "Copied " + Items(plan.Names) + " to this PC", Text(into, Beside(end), Renamed(end)))
            : end.Copied.Count == 0 ? new CardNews(
                CardNewsKind.Info, "Nothing was copied", (end.Skipped == 1 ? "The file is" : "The " + Files(end.Skipped) + " are") + " in " + folder + " already.")
            : new CardNews(CardNewsKind.Ok, "Copied " + Files(end.Copied.Count) + " to this PC", Text(into, Skipped(end), Renamed(end)));
    }

    /// <summary>The sentences that say something, one after the other.</summary>
    internal static string Text(params string[] sentences) => string.Join(" ", sentences.Where(sentence => sentence.Length > 0));

    private static string Ended(string sentence) => sentence.Length == 0 || sentence[^1] is ('.' or '?' or '!') ? sentence : sentence + ".";

    // "5 of 12 files are on this PC, in Documents\PS2 Files."
    private static string Count(CopyToPcEnd end, string folder) =>
        Number(end.Copied.Count) + " of " + Files(end.Files) + (end.Files == 1 ? " is" : " are") + " on this PC, in " + folder + ".";

    // The first files that couldn't be copied, each with why, and how many more.
    private static string NotCopied(CopyToPcEnd end)
    {
        var more = end.Failures.Count - NamesTold;
        return Text(
            [
                .. end.Failures.Take(NamesTold).Select(failure => failure.Name + " wasn't copied: " + Ended(failure.Reason)),
                more > 0 ? "Logs has " + Number(more) + " more." : string.Empty,
            ]);
    }

    // What no answer could have copied.
    private static string Left(CopyToPcPlan plan) => Text(plan.Big.Count > 0 ? TooBig(plan.Big) : string.Empty, LeftOut(plan.LeftOut));

    // The copies that have another name, as the old file couldn't go, or went and its name couldn't be given.
    private static string Beside(CopyToPcEnd end)
    {
        var stay = end.Beside.Where(name => name.OldStays).ToList();
        var went = end.Beside.Where(name => !name.OldStays).ToList();
        return Text(
            stay.Count switch
            {
                0 => string.Empty,
                1 => "The old " + stay[0].From + " couldn't be replaced, as another program may have it open: the copy is " + stay[0].To + ".",
                _ => Files(stay.Count) + " couldn't be replaced, as other programs may have them open. The copies have other names: " + Names(stay) + ".",
            },
            went.Count switch
            {
                0 => string.Empty,
                1 => "The new " + went[0].From + " is saved as " + went[0].To + ", as its own name couldn't be used.",
                _ => Number(went.Count) + " new files are saved under other names, as their own couldn't be used: " + Names(went) + ".",
            });

        static string Names(List<(string From, string To, bool OldStays)> names) => Named([.. names.Select(name => name.From + " is " + name.To)]);
    }

    private static string Skipped(CopyToPcEnd end) => end.Skipped switch
    {
        0 => string.Empty,
        1 => "1 file that was there already was skipped.",
        _ => Files(end.Skipped) + " that were there already were skipped.",
    };

    // The names that are different on this PC: "AUX is named _AUX on this PC."
    private static string Renamed(CopyToPcEnd end) => end.Renamed.Count switch
    {
        0 => string.Empty,
        1 => end.Renamed[0].From + " is named " + end.Renamed[0].To + " on this PC.",
        _ => "Some names are different on this PC: " + Named([.. end.Renamed.Select(name => name.From + " is " + name.To)]) + ".",
    };

    private static string TooBig(IReadOnlyList<string> big) =>
        Named(big) + (big.Count == 1 ? " is" : " are") + " 4 GB or more, and Loadout Bay copies only smaller files.";

    private static string LeftOut(int names) => names switch
    {
        0 => string.Empty,
        1 => "1 item wasn't copied: Loadout can't use its name (it may end in a space) or its long path.",
        _ => Number(names) + " items weren't copied: Loadout can't use their names (they may end in a space) or their long paths.",
    };
}
