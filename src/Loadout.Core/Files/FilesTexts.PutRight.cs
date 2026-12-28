using System.Globalization;
using Loadout.Cards;

namespace Loadout.Files;

public static partial class FilesTexts
{
    // --- After a change that was cut short ---

    /// <summary>For an earlier version whose bytes were compared with the ones there were.</summary>
    internal const string EarlierSafe = "The earlier version is safe.";

    /// <summary>For one as long as that, on the hard disk or the USB stick, where only its size is known until the Restore reads it.</summary>
    internal const string EarlierThere = "The earlier version should still be on the PS2.";
    internal const string EarlierHere = "The earlier version is on this PC.";

    /// <summary>For a memory card without the room to put it back, which <paramref name="reason"/> says: where the earlier version still is, and what to do.</summary>
    internal static CardNews NoRoomToRestore(string reason, string name, bool isBak) =>
        NothingRestored(Text(reason, isBak ? "The earlier version is safe there as " + name + ".bak." : EarlierHere, "Make room on the card, then try again."));

    internal const string NoPrevious = "Copy it again.";

    /// <summary>
    /// For a memory card's file that is there under its own name with a part of its bytes: that one only, as the older version may lie beside it as
    /// a <c>.bak</c>, in <paramref name="folder"/>, empty for the card itself.
    /// </summary>
    internal static string DeleteCut(string name, string folder) =>
        "Delete only " + name + (folder.Length == 0 ? string.Empty : ", in the folder " + folder) + ", then copy it again.";

    internal const string CantTellNow = "It couldn't be read, or another card or stick is in.";

    /// <summary>The link of a find that brings the old file, or what a delete took, back.</summary>
    internal const string PutItBack = CardTexts.PutItBackLink;

    internal const string CheckIt = "Check it";
    internal const string ItsChecked = "It's checked…";
    internal const string StopAsking = "Stop asking…";

    internal static CardNewsLink FindLink(string label) => new(CardNewsLinkKind.RestoreFiles, label);

    internal static CardNews Checking(string name, Place place, long read, long size) =>
        new(CardNewsKind.Busy, "Checking " + name + " " + At(place), Of(read, size)) { RailLine = "Checking a file" };

    internal static CardNews CheckingFolder(string name, Place place) =>
        new(CardNewsKind.Busy, "Checking " + name + " " + At(place), string.Empty) { RailLine = "Checking a folder" };

    /// <summary>A file a cut write left missing or short (F30, W8); <paramref name="next"/> says what there is of the version before it, or what to do.</summary>
    internal static CardNews NotWritten(string name, Place place, string next) =>
        new(CardNewsKind.Warn, "Copying " + name + " to " + place.InWords + " didn't finish", WentOff(place) + " " + next);

    /// <summary>
    /// The same for a file whose old one isn't known to be whole, as it replaced one while another change of that name was open: where
    /// this PC has it.
    /// </summary>
    internal static string ReplacedIsHere(string folder) => "The file it replaced is on this PC, in " + Shown(folder) + ".";

    /// <summary>A name that is gone from the stick while its old file is in the <c>.bak</c>: a PC may have taken away what told the cut.</summary>
    internal static CardNews GoneFromStick(FilesRecord record, string name) => new(
        CardNewsKind.Info, name + " isn't on the USB stick",
        "A change to it didn't finish on " + When(record) + ", and the file is gone since. If you didn't delete it, its earlier version is " + name + ".bak, beside where it was.");

    /// <summary>
    /// What a cut rename on the USB stick leaves: two names, <paramref name="name"/> and <paramref name="other"/>, on one cluster chain (W27). Loadout Bay leaves a name and its <c>.part</c> or
    /// <c>.bak</c> alone by itself, so that find can be left; after a user's own rename (<paramref name="rename"/>) only the record keeps
    /// Loadout from changing either, so its link asks first.
    /// </summary>
    internal static CardNews TwoNamesFound(string name, string other, bool rename) => new(
        CardNewsKind.Warn, "The USB stick in the PS2 may need a check",
        "It lists one file as " + name + " and as " + other + ". Delete neither yet: plug" + InThisPcAndCheck)
    {
        Link = FindLink(rename ? ItsChecked : LeaveIt),
    };

    internal static FileQuestion AskChecked(string name, string to) => new(
        "Has Windows checked the stick?",
        "Deleting " + name + " or " + to + " before that can lose the file. After your yes, Loadout lets you change both again.",
        CardQuestionKind.Warn, true, "_Yes, it's checked", "No");

    /// <summary>Why nothing changes a name of a rename that was cut short on the USB stick, until its record is closed.</summary>
    internal static string HeldByRename(FilesRecord rename) =>
        "Renaming " + Place.Named(rename.Ps2Path) + " to " + Place.Named(rename.NewPath)
            + " didn't finish, so the USB stick may list one file under both names, and a change to one could lose the other. Plug" + InThisPcAndCheck
            + " Then Connect again.";

    /// <summary>After the news of a folder's delete, where an older one of the same folder has files to offer too.</summary>
    internal const string EarlierDelete = "An earlier delete of it didn't finish either: Loadout offers its files at the next Connect once this one is put back or left as it is.";

    /// <summary>A card's rename that left both names (W10).</summary>
    internal static CardNews RenameCut(string name, string to, Place place) => new(
        CardNewsKind.Warn, "Renaming " + name + " " + At(place) + " didn't finish", StillBoth(name, to));

    private static string StillBoth(string name, string to) => name + " is still there. Delete " + to + " beside it, which may be unfinished, then rename again.";

    /// <summary>
    /// A folder's delete that left <paramref name="left"/> of its <paramref name="files"/> files (W9), <paramref name="here"/> of
    /// which are copied to this PC, null for a delete without a copy; with any there, its link puts them back.
    /// </summary>
    internal static CardNews DeleteCut(string name, int left, int files, int? here)
    {
        var still = left == 0 ? "Only the folder is still on the PS2, with none of its " + Files(files) + "."
            : Number(left) + " of its " + Files(files) + (left == 1 ? " is" : " are") + " still on the PS2.";
        var next = here is null or 0 ? left == 0 ? "Delete it again to remove it." : "Delete it again to remove " + (left == 1 ? "it." : "them.")
            : OnThisPc(files, here.Value) + " Put it back, or press Delete… for the rest.";
        return new CardNews(CardNewsKind.Warn, "Deleting " + name + " didn't finish", still + " " + next);
    }

    private static string OnThisPc(int files, int here) =>
        (here != files ? Number(here) + " of the " + Files(files) + (here == 1 ? " is" : " are") : files == 1 ? "That file is" : "All " + Number(files) + " are") + " on this PC.";

    /// <summary>The same where newer files are all that is in the folder, whose own <paramref name="here"/> of <paramref name="files"/> are on this PC.</summary>
    internal static CardNews DeleteCutBeforeNewer(string name, int files, int here) => new(
        CardNewsKind.Warn, "Deleting " + name + " didn't finish",
        (files == 1 ? "Its 1 file isn't" : "None of its " + Files(files) + " is") + " on the PS2 any more, only newer ones. " + OnThisPc(files, here) + " Put it back, or leave it.");

    /// <summary>A file, or a folder's delete, that takes too long to look through unasked.</summary>
    internal static CardNews MayNotBeWhole(FilesRecord record, string name, Place place, TimeSpan time)
    {
        return new CardNews(CardNewsKind.Info, MayBeCut(record, name, place), "A change to it didn't finish. Checking it takes " + TransferTime.Words(time) + ".")
        {
            Link = FindLink(CheckIt),
        };
    }

    private static string MayBeCut(FilesRecord record, string name, Place place) =>
        record.Files is null ? name + " " + At(place) + " may not be whole" : "Deleting " + name + " " + At(place) + " may not have finished";

    /// <summary>
    /// A memory card on which nothing tells whether it is the one a change was cut short on. With <paramref name="puts"/> its link brings
    /// what this PC has back, else it asks whether to stop asking.
    /// </summary>
    internal static CardNews NotKnownWhole(FilesRecord record, string name, Place place, bool puts) => new(
        CardNewsKind.Info, MayBeCut(record, name, place), "A change didn't finish on " + When(record) + ", on this card or another one.")
    {
        Link = FindLink(puts ? PutItBack : StopAsking),
    };

    internal static FileQuestion AskSameCard(FilesRecord record, string name) => new(
        "Stop asking about " + name + "?",
        "A change to it didn't finish on " + When(record) + ", and Loadout can't tell one memory card from another. If this is that card, "
            + (record.Files is null ? "try " + name + " on the PS2 first." : "look at what is in " + name + " first.") + " Loadout leaves it as it is.",
        CardQuestionKind.Question, true, "_Stop asking", "Keep asking");

    /// <summary>The title of that question for a file.</summary>
    internal static string AskPutBack(FilesRecord record) => "Put the earlier version of " + Place.Named(record.Ps2Path) + " back?";

    /// <summary>The question before a find is restored: which memory card is in, and why the file asks first.</summary>
    internal static FileQuestion AskRestoreFind(FilesRecord record, string name, Place place, string reason, bool folder) => new(
        folder ? "Put " + name + " back?" : "Put the earlier version of " + name + " back?",
        Text(
            place.Slot is null ? string.Empty : "Is this the same memory card as on " + When(record) + "? Loadout can't tell one card from another.",
            Ended(reason), WhileItWrites(place)),
        CardQuestionKind.Warn, true, "_Put it back", "Cancel");

    internal static CardNews IsWhole(string name, Place place) => new(CardNewsKind.Ok, name + " " + At(place) + " is whole", string.Empty);

    internal static CardNews NothingLeftToRestore(string name) =>
        new(CardNewsKind.Info, "There is nothing to restore", name + " changed on the PS2 since Loadout looked. Nothing was restored.");

    internal static CardNews NotChecked(string name, string reason) =>
        new(CardNewsKind.Warn, "Loadout couldn't check " + name, Text(Ended(reason), "Connect again to try once more.")) { Link = FindLink(CheckIt) };

    internal static CardNews RestoringFind(string name, long sent, long size) => RestoringVersion(name) with { Detail = Of(sent, size) };

    internal static CardNews FindRestored(string name, DateTime? modified) => new(
        CardNewsKind.Ok, name + " is restored", modified is { } day ? "The version of " + Day(day) + "." : "The version from before the last change.");

    /// <summary>A Restore whose end didn't come: the next Connect finds it again.</summary>
    internal static CardNews FindNotKnown(string name, string reason) =>
        new(CardNewsKind.Error, "Loadout doesn't know whether " + name + " was restored", Text(Ended(reason), "Connect again to see what's there."));

    private static string When(FilesRecord record) => Moment(record.Started);

    // A day and time as Memory cards has them: "26 Nov 2026, 09:15".
    private static string Moment(DateTimeOffset at) => at.ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);

    private static string WentOff(Place place) => "The PS2 went off or " + place.Kind switch
    {
        PlaceKind.Stick => "the stick came out.",
        PlaceKind.Partition => "the connection was lost.",
        _ => "the card came out.",
    };
}
