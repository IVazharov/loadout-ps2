using System.Globalization;
using System.Runtime.InteropServices;
using Loadout.Bay;
using Loadout.Cards;

namespace Loadout.Files;

/// <summary>Whom a sentence of the copy question counts: the one item added, that folder's files, some of the items, or some of all their files.</summary>
internal enum Some
{
    It,
    OfItsFiles,
    OfThem,
    OfTheFiles,
}

public static partial class FilesTexts
{
    // The most characters of a path a question shows whole.
    private const int PathShown = 80;

    // --- Why something isn't copied to the PS2 ---

    /// <summary>A link to a folder on this PC (W6).</summary>
    internal const string LinkToFolder = "It is a link to another folder.";

    /// <summary>A shortcut among what is dropped or picked.</summary>
    internal const string IsShortcut = "It is a shortcut. Copy the file it opens instead.";

    internal const string TooBigForPs2 = "The PS2 takes files under 4 GB.";

    internal const string PathTooLong = "Its path is too long for the PS2.";

    internal const string LastWay = "Loadout Bay could no longer be started: keep this file, or add Loadout Bay to a start-up menu first.";

    /// <summary>A file with the name of a launcher's or OPL's settings, and more in it than <see cref="CopyToPs2.SettingsMax"/>.</summary>
    internal const string TooBigForSettings = "Loadout Bay reads settings files of up to 32 KB, and this one is bigger.";

    /// <summary>A replaced file of 4 GiB or more, beside one of OPL's memory cards, which is never replaced without a copy.</summary>
    internal const string OldTooBig = "The one there is 4 GB or more, so this PC can't keep a copy of it.";

    /// <summary>The guard's reason for every change on a memory card, whatever it is (guard.c).</summary>
    internal const string CardAsks = "Loadout asks before it changes a memory card.";

    /// <summary>A file onto a folder, or a folder onto a file.</summary>
    internal static string NameIsThere(bool folder) => (folder ? "A folder" : "A file") + " of that name is there.";

    internal static string PartOf(string name) => "This name is needed for copying " + name + ".";

    internal static string BakOf(string name) => "The PS2 keeps the old " + name + " under this name.";

    /// <summary>The reason another program's file goes, of which this PC gets a copy before it does.</summary>
    internal static string KeptFirst(string reason) => reason + " This PC keeps a copy first.";

    /// <summary>Another program's <c>.part</c>, or a save's older <c>.bak</c>, that can't be copied to this PC, so that the file that would delete it isn't sent.</summary>
    internal static string PartTooBig(string part) => "The PS2 would delete " + part + ", which is 4 GB or more, so this PC can't keep a copy of it.";

    /// <summary>The reason a file may go that Loadout Bay can't list: its path is too long.</summary>
    internal static string IfItIsThere(string reason) => "It may be there: its path is too long for Loadout to see. " + reason;

    internal static string FolderHasName(string name) => "A folder named " + name + " is in the way.";

    /// <summary>Windows' failure to read a file or folder on this PC (W11), without its path.</summary>
    internal static string NotRead(Exception failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        var own = failure is IOException && (failure.HResult & unchecked((int)0xFFFF0000)) == unchecked((int)0x80070000)
            ? Marshal.GetPInvokeErrorMessage(failure.HResult & 0xFFFF)
            : failure.Message;
        return Ended(CardTexts.WindowsFailure(failure, "it", reading: true) ?? "Windows couldn't read it: " + own.Trim());
    }

    // --- Copy to the PS2: a game, which goes to Install ---

    internal static CardNews LookingForGames { get; } = new(CardNewsKind.Busy, "Looking at the files", "Loadout asks first if one is a game.");

    /// <summary>
    /// Whether games go to Install instead of being copied: <paramref name="name"/> for one, else how many were found, <paramref name="orMore"/>
    /// where not every file was looked at. The other files dropped with them are copied only with "Copy here anyway".
    /// </summary>
    internal static FileQuestion AskInstall(string? name, int games, bool orMore, int others)
    {
        var one = name is not null && !orMore;
        return new FileQuestion(
            one ? name + " is a game. Install it instead?"
                : orMore ? Number(games) + " or more of these are games. Install them instead?"
                : (others > 0 ? Number(games) + " of these are games" : "These are " + Number(games) + " games") + ". Install them instead?",
            (one ? "OPL doesn't list a game that is only copied here. Install puts it where OPL finds it."
                : "OPL doesn't list games that are only copied here. Install puts them where OPL finds them.")
                + (others == 0 ? string.Empty : others == 1 ? " The other file isn't copied then." : " The other " + Number(others) + " files aren't copied then."),
            CardQuestionKind.Question,
            CancelIsDefault: false,
            "_Add to Install",
            "Cancel")
        {
            Alternate = "_Copy here anyway",
        };
    }

    /// <summary>The news of that: Install says what became of them.</summary>
    internal static CardNews SentToInstall(string? name) => new(CardNewsKind.Info, "Nothing was copied here", (name ?? "The games") + " went to the Install page.");

    // --- Copy to the PS2: the question ---

    /// <summary>A folder of a place by its own name, the place for its top folder.</summary>
    internal static string FolderName(Place place, string inner) =>
        inner.Length == 0 ? place.InWords : BayWire.NameText(BayWire.UnescapeName(inner[(inner.LastIndexOf('/') + 1)..]));

    /// <summary>A folder of a place in a sentence: "APPS in +OPL", "APPS on the USB stick", "memory card 1".</summary>
    internal static string FolderIn(Place place, string inner) =>
        FolderName(place, inner) + (inner.Length == 0 ? string.Empty : (place.Kind == PlaceKind.Partition ? " in " : " on ") + place.InWords);

    internal static string AskCopyToPs2(IReadOnlyList<string> names, Place place, string inner) =>
        "Copy " + Items(names) + " to " + FolderIn(place, inner) + "?";

    internal static string AreOnPs2(int count, Some some) => Who(count, some) + (count == 1 ? " is" : " are") + " on the PS2 already.";

    /// <summary>
    /// What a delete that was cut short left of <paramref name="files"/> files, two or more, of one folder (<paramref name="its"/>) or of
    /// several items: <paramref name="missing"/> are gone. With <paramref name="others"/>, some that can't go back, which the question names,
    /// aren't among them, so nothing is said of them all.
    /// </summary>
    internal static string CutLeft(int missing, int files, bool its, bool others)
    {
        if (others)
        {
            return missing == 0 ? Files(files) + (files == 1 ? " is still there." : " are still there.")
                : Files(missing) + (missing == 1 ? " is missing and goes back" : " are missing and go back")
                    + (missing == files ? "." : "; " + Number(files - missing) + (files - missing == 1 ? " is still there." : " are still there."));
        }

        var all = (its ? "its " : "the ") + Files(files);
        return missing == 0 ? "All of " + all + " are still there."
            : missing == files ? "All of " + all + " are missing and go back."
            : Number(missing) + " of " + all + (missing == 1 ? " is missing and goes back; " : " are missing and go back; ")
                + (files - missing == 1 ? "the other one is still there." : "the others are still there.");
    }

    internal static string NamesChange(int count) =>
        count == 1 ? "1 name is changed, as the PS2 can't use it." : Number(count) + " names are changed, as the PS2 can't use them.";

    internal static string NeedYes(int count, Some some) =>
        Who(count, some) + (count == 1 ? " is a file" : " are files") + " a PS2 program depends on: a wrong one can stop it from working.";

    internal static string CantBeCopied(int count) => Number(count) + " can't be copied.";

    /// <summary>Of a folder copied onto a memory card that has no icon.sys, which somebody might delete there for its name (<see cref="CardTexts.CorruptedData"/>).</summary>
    internal const string LooksCorrupted = "The PS2's browser shows a folder that is no save as Corrupted Data; the files in it are fine.";

    /// <summary>For a question of a place, what a memory card needs meanwhile; nothing for any other.</summary>
    internal static string WhileItWrites(Place place) => place.Slot is null ? string.Empty : LeaveCardIn;

    /// <summary>
    /// How long it takes, with the old files' copies that come first; to the USB stick W7. Nothing under <paramref name="from"/>, which
    /// isn't worth a sentence.
    /// </summary>
    internal static string PlanTakes(bool stick, TimeSpan time, TimeSpan from) =>
        time < from ? string.Empty : "This takes " + (stick ? SlowFor(time) : TransferTime.Words(time) + ".");

    /// <summary>
    /// The picker for files already on the PS2, its options in the plan's order (<see cref="CopyToPs2Plan.Answers"/>):
    /// <paramref name="copied"/> of them can be copied to this PC, and the question's text says why not all.
    /// </summary>
    internal static CardPicker AlreadyOnPs2(IReadOnlyList<OnPs2Already> answers, int count, int copied, long oldBytes, TimeSpan oldTime)
    {
        var one = count == 1;
        var them = one ? "it" : "them";
        var kept = one ? " (the old one is kept" : " (the old ones are kept";

        // Only where there is a choice does the copy say what it costs (W13).
        var choice = answers.Contains(OnPs2Already.ReplaceWithCopy) && answers.Contains(OnPs2Already.ReplaceOnly);
        return new CardPicker(
            "Already on the PS2",
            [
                .. answers.Select(answer => answer switch
                {
                    OnPs2Already.Skip => "Skip " + them,
                    OnPs2Already.ReplaceOnly => "Replace " + them + kept + " only on the PS2)",
                    _ when choice => "Replace " + them + ", and copy the " + (copied == count ? string.Empty : "other ") + "old " + (copied == 1 ? "one" : "ones") + " to this PC first ("
                        + FileSize.Text(oldBytes) + ", " + TransferTime.Words(oldTime) + " more)",
                    _ => "Replace " + them + kept + (copied == count ? ", on the PS2 and on this PC)" : " on the PS2, and " + Number(copied) + " of them on this PC)"),
                }),
            ],
            [.. answers.Select(_ => true)],
            0);
    }

    /// <summary>A file that is there: "Replaces BOOT.ELF · 1.2 MB of 20 Nov 2026 → 1.3 MB of 26 Nov 2026".</summary>
    internal static string ReplacesFile(Ps2Entry file, bool skips, bool dates)
    {
        var old = file.Replaces!;
        var name = BayWire.NameText(old.Name);
        return skips ? "Skips " + name
            : "Replaces " + name + " · " + (old.Size == uint.MaxValue ? "4 GB or more" : FileSize.Text(old.Size)) + Day(old.Modified)
                + " → " + FileSize.Text(file.Size) + Day(file.Source.Modified);

        string Day(DateTime? modified) => dates && modified is { } utc
            ? " of " + DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture)
            : string.Empty;
    }

    internal static string ReplacesIn(int files, string folder, bool skips) => (skips ? "Skips " : "Replaces ") + Files(files) + " in " + folder;

    /// <summary>One of several replaced files this PC gets no copy of (<see cref="NoCopyOf"/>).</summary>
    internal static string WithoutCopy(string shown) => "Without a copy on this PC: " + Short(shown);

    /// <summary>A file of the PS2's that goes when another is written; a folder's are counted (<see cref="DeletesIn"/>).</summary>
    internal static string DeletesFile(string name, string reason) => "Deletes " + BayWire.NameText(name) + " · " + reason;

    internal static string DeletesIn(IReadOnlyList<string> names, string folder, bool kept)
    {
        var parts = names.Count(name => name.EndsWith(".part", StringComparison.OrdinalIgnoreCase));
        var kinds = parts == names.Count ? ".part" : parts == 0 ? ".bak" : ".part and .bak";
        return "Deletes " + Number(names.Count) + (kept ? " " : " older ") + kinds + (names.Count == 1 ? " file" : " files") + " in " + folder
            + (kept ? KeptFirst(" ·") : string.Empty);
    }

    internal static string AsksFirst(string shown, string reason) => "Careful: " + Short(shown) + " · " + reason;

    internal static string IsRenamed(string shown, string name) => "Renamed: " + Short(shown) + " → " + name;

    internal static IReadOnlyList<string> NotCopiedItems(IReadOnlyList<(string Shown, string Reason)> leftOut) =>
        Listed([.. leftOut.Select(item => "Not copied: " + Short(item.Shown) + " · " + item.Reason)]);

    /// <summary>The message when nothing of what was added can be copied.</summary>
    internal static FileQuestion NothingToCopy(IReadOnlyList<(string Shown, string Reason)> leftOut) =>
        new("Nothing can be copied here", string.Empty, CardQuestionKind.Warn, true, string.Empty, "OK") { Items = NotCopiedItems(leftOut) };

    /// <summary>Where this PC's copies of the old files go.</summary>
    internal static string CopiesGoTo(string folder, int count) => (count == 1 ? "This PC's copy goes to " : "This PC's copies go to ") + Shown(folder) + ".";

    /// <summary>The replaced files this PC gets no copy of; of several, the items name each.</summary>
    internal static string NoCopyOf(int count, string first) => "This PC can't keep a copy of "
        + (count == 1 ? "the old " + Short(first) + ", as it is 4 GB or more." : Number(count) + " old files, as they are 4 GB or more.");

    // --- Copy to the PS2: refused before it starts ---

    internal static string NoRoomOnPs2Note(Place place, long need, long free, long kept) =>
        "There isn't room " + At(place) + " for this: it needs " + FileSize.Text(need) + FreeThere(place, free, kept);

    internal static string NoRoomForCopiesNote(string folder, long need, long free) =>
        "There isn't room on " + Drive(folder) + " for this PC's copy: it needs " + FileSize.Text(need) + ", and " + FileSize.Text(free) + " is free there.";

    /// <summary>
    /// Too little room on the PS2: <paramref name="free"/> is all there is and <paramref name="kept"/> what of it Loadout keeps
    /// for Loadout Bay's updates; with <paramref name="replaces"/>, why a replace needs so much. In the partition OPL uses (<paramref name="opl"/>), what
    /// makes room there: a USB stick or another partition the person knows.
    /// </summary>
    internal static CardNews NoRoomOnPs2(Place place, bool one, long need, long free, long kept, bool replaces, bool opl = false) => new(
        CardNewsKind.Error,
        "There isn't room " + At(place),
        Text(
            (one ? "This needs " : "These need ") + FileSize.Text(need) + FreeThere(place, free, kept),
            "Nothing was copied.",
            replaces ? "The old files stay on the PS2 too, so they need room as well." : string.Empty,
            opl ? MakeRoomInIt : string.Empty));

    internal static CardNews NoRoomForCopies(string folder, long need, long free) => new(
        CardNewsKind.Error,
        "There isn't room on " + Drive(folder),
        "Loadout copies the files it replaces to this PC first. That needs " + FileSize.Text(need) + ", and " + FileSize.Text(free)
            + " is free there. Nothing was copied. " + MakeRoomForCopies);

    /// <summary>What ended the look at the PS2 before the question (F8 where the stick or card isn't the one read).</summary>
    internal static CardNews NotPlanned(Place place, CopyStop stop, string at, string message) => stop switch
    {
        CopyStop.Swapped => new CardNews(
            CardNewsKind.Warn,
            (place.Kind == PlaceKind.Stick ? "The USB stick in the PS2" : Capital(place.InWords)) + " changed since Loadout read it",
            "Nothing was copied. Check the files and try again."),
        CopyStop.Gone when place.Kind != PlaceKind.Partition => new CardNews(
            CardNewsKind.Error, Capital(place.InWords) + " isn't in the PS2 any more", "Nothing was copied. Put it back, then Connect again."),
        CopyStop.Busy => new CardNews(
            CardNewsKind.Warn, "Loadout Bay is installing a game", "Nothing was copied. Files can be copied when it's done."),
        CopyStop.Waits => NothingCopiedYet(message),
        _ => NotCounted(at, message),
    };

    /// <summary>What was to be copied waits, for OPL's partition or a change of the hard disk's list: <paramref name="why"/>.</summary>
    internal static CardNews NothingCopiedYet(string why) => new(CardNewsKind.Warn, HasToWait, Text(Ended(why), "Nothing was copied."));

    /// <summary>The news of a drop on a folder that went since the list showed it.</summary>
    internal static CardNews FolderIsGone(DropInto into) =>
        new(CardNewsKind.Warn, "Nothing was copied", FolderIn(into.Place, into.Inner) + " isn't there any more.");

    // What is free after a need: all there is, with what of it is kept for Loadout Bay's updates.
    private static string FreeThere(Place place, long free, long kept) =>
        kept > 0
            ? ". " + place.InWords + " has " + FileSize.Text(free) + " free, and Loadout keeps " + FileSize.Text(kept) + " of it for Loadout Bay's updates."
            : ", and " + FileSize.Text(free) + " is free there.";

    private static string At(Place place) => (place.Kind == PlaceKind.Partition ? "in " : "on ") + place.InWords;

    private static string Who(int count, Some some) => some switch
    {
        Some.It => "It",
        Some.OfItsFiles => Number(count) + " of its files",
        Some.OfThem => Number(count) + " of them",
        _ => Number(count) + " of the files",
    };

    // A path for one line, this PC's or one on the PS2: a long one keeps its first two folders and its name.
    private static string Short(string shown, int most = PathShown)
    {
        var between = shown.Contains('\\', StringComparison.Ordinal) ? '\\' : '/';
        return shown.Length > most && shown.Split(between) is [var first, var second, _, .., var last] ? string.Join(between, first, second, "…", last) : shown;
    }
}
