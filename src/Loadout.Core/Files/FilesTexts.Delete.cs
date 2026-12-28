using Loadout.Bay;
using Loadout.Cards;

namespace Loadout.Files;

/// <summary>The words of a delete and of its Restore.</summary>
public static partial class FilesTexts
{
    internal const string CopyingBeforeDelete = "Copying to this PC before deleting";

    internal const string DeletingRail = "Deleting files";

    internal const string TwoNamesToDelete = "The USB stick lists one of its files under two names" + AsACutDoes;

    internal const string NotToItsEnd = "Loadout Bay couldn't read it to its end.";

    internal const string CopyChanged = "Its copy on this PC was changed since then.";

    internal const string CopyGone = "Its copy isn't on this PC any more.";

    /// <summary>Why Loadout Bay's <c>title.cfg</c> stays where it is the last way: also where a menu starts its file, as OPL's Apps tab goes by it alone.</summary>
    internal const string KeepBaysTitle = "Keep title.cfg: OPL's Apps tab finds Loadout Bay by this file.";

    private const string AllThere = "Everything is still on the PS2.";

    private const string LauncherStartsIt = "The PS2's start-up menu starts this file.";

    /// <summary>Loadout Bay's reason (paths.c) to ask before a delete of anything in OPL's partition but an app's own files: it says nothing a delete's question doesn't, and is about no other change.</summary>
    internal const string OutsideApps = "Loadout asks before deleting anything that isn't part of an app.";

    // Loadout Bay's reasons for what is marked read-only on the USB stick (paths.h), up to the sentence they share.
    internal const string MarkedItself = "It's marked read-only on the USB stick, so the PS2 can't delete it.";
    internal const string MarkedInside = " in it is marked read-only.";
    internal const string MarkedBak = "Its older .bak file is marked read-only.";
    internal const string MarkedPart = "Its older .part file is marked read-only.";

    /// <summary>The link beside a delete's result that brings the files back, on this tab as on Memory cards.</summary>
    internal static string PutBackLink(int items) => items == 1 ? CardTexts.PutItBackLink : CardTexts.PutThemBackLink;

    /// <summary>The button of a delete's question.</summary>
    internal static string DeleteButton(DeleteWay way) => way == DeleteWay.CopyFirst ? "_Delete" : "_Delete for good";

    // --- Delete: off ---

    internal static string NeverDeleted(string name, string reason, bool one) =>
        MarkedReadOnly(name, reason)
            ?? (one && reason.Length > 0 ? reason : name + " can't be deleted" + (reason.Length > 0 ? ": " + reason : "."));

    /// <summary>
    /// Loadout Bay's <paramref name="reason"/> where the USB stick keeps <paramref name="name"/>, or something in it or beside it, for its
    /// read-only mark: which one it is, and what takes the mark off. Null for any other reason.
    /// </summary>
    internal static string? MarkedReadOnly(string name, string reason)
    {
        bool Is(string mark) => reason.StartsWith(mark, StringComparison.Ordinal);
        var inside = reason.IndexOf(MarkedInside, StringComparison.Ordinal);
        var marked = Is(MarkedItself) ? name
            : Is(MarkedBak) ? name + ".bak"
            : Is(MarkedPart) ? name + ".part"
            : inside > 0 ? reason[..inside] + " in " + name
            : null;
        return marked is null ? null : marked + " is marked read-only on the USB stick, so the PS2 can't delete it. Take the mark off on a PC, then try again.";
    }

    /// <summary>
    /// Refuses what Loadout Bay's look (<paramref name="now"/>) at <paramref name="path"/>, right before a change that takes it from the PS2, finds marked read-only on
    /// the USB stick, in the words Loadout Bay's own refusal gets.
    /// </summary>
    internal static void ThrowIfMarked(string path, string name, BayTreeCount now)
    {
        if (now.DeleteClass == BayPathClass.Never && MarkedReadOnly(name, now.Reason) is { } marked)
        {
            throw new BayGuardException(BayPathClass.Never, marked, marked, BayWire.StatusAccessDenied) { Path = path };
        }
    }

    /// <summary>
    /// What must be copied first and can't be, so that the delete is off. <paramref name="saves"/> are the memory cards and saves without which it could go
    /// without a copy, none of them too big for one: a big file by itself still can. <paramref name="goesWithoutThem"/> is whether it can once
    /// those are deleted, which copies them.
    /// </summary>
    internal static string CantCopyFirst(DeletePlan plan, IReadOnlyList<string> big, int leftOut, IReadOnlyList<string> saves, bool goesWithoutThem)
    {
        var first = saves.Count == 0 ? [] : leftOut == 0 ? big : goesWithoutThem ? saves : [];
        return Text(
            (plan.Names.Count > 1 ? "These" : plan.Items[0].IsFolder ? "This folder" : "This file") + " can't be deleted here: " + CantCopy(plan, big, leftOut)
                + (saves.Count == 0 ? "." : ", and " + MayHoldSaves(saves)),
            first.Count == 0 ? string.Empty : "Delete " + Named(first) + " by " + (first.Count == 1 ? "itself" : "themselves") + " first.");
    }

    // Why a file that couldn't be copied stays where only its length and its ending say that it may be a memory card, and the way out where it is none.
    private static string IsAsLongAsACard(string? name) =>
        name is null ? string.Empty : name + " is as long as a memory card. If it is none, give it a name without .bin, then delete it.";

    /// <summary>Names files, or a folder that is a save, that are or may be memory cards or saves.</summary>
    internal static string MayHoldSaves(IReadOnlyList<string> names) => Named(names) + " may hold saves.";

    /// <summary>The <c>.bak</c> the PS2 loses as it keeps a file under that name, where it may be a save's: none goes without a copy, so the delete is off.</summary>
    internal static string OlderBakMayHoldSaves(DeleteItem item)
    {
        var older = BayWire.NameText(item.Entry.Listed.Name + ".bak");
        return item.MayHaveOlderBak
            ? "An older " + older + " may go with " + item.Name + ", and may hold saves, but its path is too long for Loadout to copy it to this PC first."
            : older + " goes with " + item.Name + ", and may hold saves. Select both, so that Loadout copies both to this PC first.";
    }

    /// <summary>
    /// Why not all can be copied to this PC, as a sentence goes on after it: the files of 4 GB or more, by their paths, and how many
    /// items have a name Loadout Bay can't use.
    /// </summary>
    private static string CantCopy(DeletePlan plan, IReadOnlyList<string> big, int leftOut)
    {
        var it = plan.Names.Count == 1 ? "it" : "them";
        const string First = " to this PC first, as ";
        return "Loadout can't copy " + (big.Count == 0
            ? LeftOutItems(leftOut) + " in " + it + First + (leftOut == 1 ? "its name or path is one it can't use" : "their names or paths are ones it can't use")
            : (plan.Items is [{ IsFolder: false }] ? it + First + "it is" : "all of " + it + First + Named(big) + (big.Count == 1 ? " is" : " are")) + " 4 GB or more"
                + (leftOut == 0 ? string.Empty : " and " + LeftOutItems(leftOut) + (leftOut == 1 ? " has a name or path" : " have names or paths") + " it can't use"));
    }

    /// <summary>What the items may be whose names Loadout Bay can't list, where nothing else says so; empty for none.</summary>
    internal static string UnlistedMayBeSaves(int leftOut) => leftOut switch
    {
        0 => string.Empty,
        1 => "That item may be a save.",
        _ => "Some of those items may be saves.",
    };

    private static string LeftOutItems(int count) => Number(count) + (count == 1 ? " item" : " items");

    /// <summary>A path in the place as a person reads it from the folder shown: <c>CFG/a.cfg</c>.</summary>
    internal static string InSelection(FolderRead from, string inner) =>
        string.Join('/', inner[(from.Inner.Length == 0 ? 0 : from.Inner.Length + 1)..].Split('/').Select(name => BayWire.NameText(BayWire.UnescapeName(name))));

    // --- Delete: the question ---

    /// <summary>The title; with <paramref name="forGood"/>, of a delete that can only be one without a copy.</summary>
    internal static string AskDelete(IReadOnlyList<string> names, bool forGood) => "Delete " + Items(names) + (forGood ? " for good?" : " from the PS2?");

    internal static string DeletesItem(DeleteItem item) =>
        !item.IsFolder ? item.Name + " · " + SizeOf(item)
        : item.Inside.Count == 0 && item.Count.LeftOut == 0 ? item.Name + " · an empty folder"
        : item.Name + " · a folder, " + (item.Count.LeftOut == 0 ? Files(item.Files.Count()) + ", " + SizeOf(item)
            : (item.Files.Any() ? SizeOf(item) + " in " + Files(item.Files.Count()) + ", and " : string.Empty) + LeftOutItems(item.Count.LeftOut) + " Loadout can't read");

    // What OPL loses with a folder of its own; null for any other.
    internal static string? OplFolder(DeleteItem item, Place place, string? oplFolder)
    {
        if (oplFolder is null || !place.PathOf(item.Entry.Inner).Equals(oplFolder + item.Entry.Listed.Wire, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var cards = item.Files.Count(file => file.Listed.Name.EndsWith(".bin", StringComparison.OrdinalIgnoreCase));
        return item.Entry.Listed.Name.ToUpperInvariant() switch
        {
            "VMC" => item.Name + " · OPL's memory cards" + (cards == 0 ? string.Empty : ": the saves of " + (cards == 1 ? "1 game" : Number(cards) + " games")),
            "ART" => item.Name + " · the covers OPL shows",
            "CFG" => item.Name + " · each game's OPL settings",
            "THM" => item.Name + " · OPL's themes",
            "APPS" => item.Name + " · the apps in OPL's Apps tab",
            _ => null,
        };
    }

    // What asks first: of an item itself, for its own line, why, and what becomes of it; and the lines of the files in a folder that do, and of the
    // .bak files that go for those kept.
    internal static (IReadOnlyDictionary<DeleteItem, string> Own, IReadOnlyList<string> Lines) DeleteAsks(DeletePlan plan)
    {
        var place = plan.From.Place;
        var own = new Dictionary<DeleteItem, string>(ReferenceEqualityComparer.Instance);
        var lines = new List<string>();
        foreach (var item in plan.Items)
        {
            var kept = item.Files.Where(file => file.Listed.KeptAsBak).ToList();
            if (item.IsFolder)
            {
                lines.AddRange(kept.Select(file => Short(InSelection(plan.From, file.Inner)) + " · " + Kept(file)));
            }
            else if (kept.Count > 0)
            {
                own[item] = Kept(kept[0]);
            }

            if (LosesABak(plan, item))
            {
                // The file itself is kept as that .bak, as its own line says, and so does the result.
                var older = BayWire.NameText(item.Entry.Listed.Name + ".bak");
                lines.Add((item.MayHaveOlderBak ? "If there is an older " + older + ", it" : "The older " + older) + " goes without a copy: " + item.Name + " takes its place");
            }

            if (kept.Count == 0 && item.Count.DeleteClass == BayPathClass.Confirm && Asks(item.Count.Reason) is { } why)
            {
                own[item] = HoldsBay(plan, item) ? "You start Loadout Bay from a file inside this folder. Without it, you need another way to start Loadout Bay." : why;
            }
        }

        return (own, lines);

        // The question itself is what Loadout Bay asks for on a card, and in OPL's partition.
        string? Asks(string reason) => reason.Length == 0 || reason == OutsideApps || (place.Slot is not null && reason == CardAsks) ? null : reason;

        string Kept(DeleteEntry file) => (Asks(file.Listed.Verdict.Reason) is { } reason ? reason + " " : string.Empty)
            + (file.Listed.Verdict.Reason == LauncherStartsIt ? "Its menu item stops working; the PS2" : "The PS2")
            + " keeps the file as " + BayWire.NameText(file.Listed.Name) + ".bak.";
    }

    // Whether an older .bak goes for the item without a copy; one that is selected too is copied as any item.
    internal static bool LosesABak(DeletePlan plan, DeleteItem item) => item.MayHaveOlderBak
        || (item.OlderBak is not null && !plan.Items.Any(other => FileNames.Same(plan.From.Place).Equals(other.Entry.Listed.Name, item.Entry.Listed.Name + ".bak")));

    private static bool HoldsBay(DeletePlan plan, DeleteItem item) =>
        item.IsFolder && plan.Setup?.Info.BayPath is { } bay && Loadout.Setup.MenuTargets.IsAtOrUnder(bay, plan.From.Place.PathOf(item.Entry.Inner), anyCase: false);

    /// <summary>
    /// The question's text. <paramref name="big"/> and <paramref name="leftOut"/> are why a delete without a choice makes no copy; times from
    /// <paramref name="tellFrom"/> on are said. <paramref name="saves"/> are the memory cards and saves for which a delete that big has no choice.
    /// </summary>
    internal static string DeleteBody(
        DeletePlan plan, IReadOnlyList<DeleteWay> answers, TimeSpan takes, bool unfinished, IReadOnlyList<string> big, int leftOut, IReadOnlyList<string> saves, TimeSpan tellFrom)
    {
        var place = plan.From.Place;
        var one = plan.Names.Count == 1;
        var them = one ? "it" : "them";
        var unread = plan.Unread.Count;
        var allUnread = unread > 0 && unread == plan.Files;
        var body = unfinished ? plan.Files == 1 ? "This is only an unfinished copy, so Loadout keeps no copy of it." : "These are only unfinished copies, so Loadout keeps no copy of them."
            : answers.Count > 1 ? (one ? "This is " : "These are ") + FileSize.Text(plan.Bytes) + ". Choose whether Loadout keeps a copy on this PC first."
            : allUnread ? UnreadGo(unread, plan.Files)
            : answers[0] == DeleteWay.WithoutCopy ? CantCopy(plan, big, leftOut) + ", so nothing brings " + them + " back."
            : Text(
                plan.Files == 0 ? "There are no files in " + them + " to copy to this PC first, so Loadout only deletes " + them + " from " + FolderIn(place, plan.From.Inner) + "."
                    : unread > 0 ? "Loadout copies what it can read to this PC first, then deletes " + (one ? "it" : "all of them") + " from " + FolderIn(place, plan.From.Inner) + "."
                    : "Loadout copies " + them + " to this PC first, then deletes " + them + " from " + FolderIn(place, plan.From.Inner) + ".",
                !plan.CanRestore ? string.Empty
                    : PutBackLink(plan.Names.Count) + ", beside the result, " + (unread > 0 || plan.Items.Any(item => LosesABak(plan, item)) ? "brings back what was copied." : "undoes it."),
                takes < tellFrom ? string.Empty
                    : "The copy takes " + TransferTime.Words(takes) + (place.Kind == PlaceKind.Stick ? ", as the PS2's USB ports are slow." : "."));
        return Text(
            body,
            UnlistedMayBeSaves(leftOut),
            saves.Count == 0 ? string.Empty : Named(saves) + " may hold saves, so nothing here is deleted without a copy.",
            unread > 0 && !allUnread ? UnreadGo(unread, plan.Files) : string.Empty,
            place.Slot is null && plan.Items.Any(item => item.HidesAFolder) ? "Loadout can't look into a folder in " + them + ", which may hold OPL's memory cards." : string.Empty,
            plan.Deleting >= tellFrom ? "Deleting " + them + " takes " + TransferTime.Words(plan.Deleting) + "." : string.Empty,
            WhileItWrites(place));
    }

    // What becomes of the files that can't be read: they alone go without a copy.
    private static string UnreadGo(int unread, int files) =>
        (files == 1 ? "The PS2 can't read this file to its end, so Loadout can't copy it to this PC first: it's"
            : (unread == files ? "The PS2 can't read these files to their end" : "The PS2 can't read " + Number(unread) + " of the files to " + (unread == 1 ? "its" : "their") + " end")
                + ", so Loadout can't copy " + (unread == 1 ? "it: it's" : "them: they're"))
        + " gone for good.";

    /// <summary>A question's line for a file that can't be read and goes without a copy.</summary>
    internal static string CantBeRead(string path) => path + " can't be read: gone for good";

    /// <summary>The note under a delete that copies first: where on this PC the copies go.</summary>
    internal static string DeleteCopiesGoTo(string folder, int files) => (files == 1 ? "The copy goes to " : "The copies go to ") + Shown(folder) + ".";

    internal static string DeleteChoice(DeleteWay way, DeletePlan plan, TimeSpan takes)
    {
        var one = plan.Names.Count == 1;
        var them = one ? "it" : "them";
        return way == DeleteWay.CopyFirst
            ? "Copy " + them + " to this PC, then delete " + them + " (" + TransferTime.Words(takes + plan.Deleting) + ")"
            : "Delete " + them + " without a copy: " + (one ? "it's" : "they're") + " gone for good";
    }

    // --- Delete: refused before it starts ---

    internal static CardNews DeleteStoppedBefore { get; } = new(CardNewsKind.Warn, "Nothing was deleted", "You stopped it before anything was deleted. " + AllThere);

    internal static CardNews NothingDeleted(string reason) => new(CardNewsKind.Error, "Nothing was deleted", reason);

    internal static CardNews NoRoomForDelete(string folder, long need, long free) => new(
        CardNewsKind.Error, "There isn't room on " + Drive(folder),
        "The copy needs " + FileSize.Text(need) + ", and " + FileSize.Text(free) + " is free there. Nothing was deleted. " + MakeRoomForCopies);

    internal static CardNews NotCountedForDelete(Place place, CopyStop stop, string at, string message)
    {
        var news = NotPlanned(place, stop, at, message);
        return news with
        {
            Detail = news.Detail.Replace("Nothing was copied.", "Nothing was deleted.", StringComparison.Ordinal)
                .Replace("Files can be copied", "Files can be deleted", StringComparison.Ordinal),
        };
    }

    internal static string CopyChangedBeforeDelete(string name) => "This PC's copy of " + name + " changed before it was deleted from the PS2.";

    // --- Delete: busy ---

    internal static string Deleting(DeletePlan plan) => "Deleting " + Items(plan.Names) + " from " + FolderIn(plan.From.Place, plan.From.Inner);

    internal static string DeletedSoFar(long gone, int files, Place place) => Text(
        files > 1 ? Number(gone) + " of " + Files(files) + "." : string.Empty,
        WhileItWrites(place));

    /// <summary>While nothing of a folder is gone yet and it is looked over again, which on a big one takes minutes; <paramref name="files"/> found so far.</summary>
    internal static string LooksOnceMore(long files) => "Looking at the folder on the PS2 once more" + (files == 0 ? "." : ": " + Files((int)files) + " so far.");

    // --- Delete: its end ---

    internal static CardNews Deleted(DeleteEnd end)
    {
        var plan = end.Plan;
        var place = plan.From.Place;
        var touched = end.Gone.Count > 0 || end.Half is not null;
        var from = FolderIn(place, plan.From.Inner);
        var (stay, baks) = (end.Staying, end.BaksInStaying);
        var older = end.Gone.Count < plan.Names.Count ? 0 : plan.Items.Count(item => item.OlderBak is not null && LosesABak(plan, item));
        var kept = Text(
            end.Kept switch
            {
                0 => string.Empty,
                1 => "1 file stays on the PS2 as a .bak file" + (older == 0 ? "." : ", in place of an older one."),
                _ => Number(end.Kept) + " files stay on the PS2 as .bak files" + (older == 0 ? "." : ", " + Number(older) + " in place of " + (older == 1 ? "an older one." : "older ones.")),
            },
            stay.Count == 0 ? string.Empty
                : Named(stay) + (stay.Count == 1 ? " stays" : " stay") + " on the PS2, with " + Number(baks) + " .bak file" + (baks == 1 ? string.Empty : "s")
                    + (stay.Count == 1 ? " in it." : " in them."));
        var copies = end.Folder is null ? string.Empty
            : (end.Copies.Here < end.Copies.Of ? (end.Copies.Here == 1 ? "The copy of 1" : "The copies of " + Number(end.Copies.Here)) + " of the " + Files(end.Copies.Of) + (end.Copies.Here == 1 ? " is" : " are")
                : end.Gone.Count + (end.Half is null ? 0 : 1) == 1 ? "Its copy is" : "Their copies are") + " on this PC, in " + Shown(end.Folder) + ".";
        var given = Text(
            end.Given.Count == 0 ? string.Empty : Named(end.Given) + " couldn't be read and " + (end.Given.Count == 1 ? "is" : "are") + " gone for good.",
            end.HalfGiven.Count == 0 ? string.Empty
                : Named(end.HalfGiven) + (end.HalfGiven.Count == 1 ? " has no copy, as the PS2 couldn't read it." : " have no copy, as the PS2 couldn't read them."));
        if (end.Unread.Count > 0)
        {
            return new CardNews(
                CardNewsKind.Error, "Nothing was deleted",
                "The PS2 can't read " + Named(end.Unread) + " to " + (end.Unread.Count == 1 ? "its" : "their") + " end, so Loadout couldn't copy " + (end.Unread.Count == 1 ? "it" : "them") + " to this PC first.");
        }

        if (end.Stop == CopyStop.None)
        {
            return new CardNews(
                CardNewsKind.Ok, stay.Count > 0 && plan.Names.Count == 1 ? "Deleted the files in " + stay[0] : "Deleted " + Items(plan.Names) + " from " + from,
                Text(copies.Length > 0 ? copies : kept.Length > 0 ? string.Empty : plan.Names.Count == 1 ? "It's gone from the PS2." : "They're gone from the PS2.", kept, given));
        }

        // Where the copies are comes last: the path is long, and what the news say to do next stands before what a line may cut.
        var there = touched ? copies : string.Empty;
        var count = !touched ? "Nothing was deleted."
            : Text(
                plan.Names.Count > 1 ? Number(end.Gone.Count) + " of " + Number(plan.Names.Count) + " items " + (end.Gone.Count == 1 ? "was" : "were") + " deleted." : string.Empty,
                end.Half is null ? string.Empty
                    : end.HalfFiles.Files == 0 ? "Loadout doesn't know how much of " + end.Half + " was deleted."
                    : Number(end.HalfFiles.Gone) + " of the " + Files((int)end.HalfFiles.Files) + " in " + end.Half + (end.HalfFiles.Gone == 1 ? " is" : " are") + " gone.",
                kept, given);
        return end.Stop switch
        {
            CopyStop.Cancelled when !touched => new CardNews(
                CardNewsKind.Warn, "Nothing was deleted",
                (end.Copying ? "You stopped the copy to this PC before it finished. " : "You stopped it before anything was deleted. ") + AllThere),
            CopyStop.Cancelled => new CardNews(CardNewsKind.Warn, "Deleting stopped", Text(count, there)),
            CopyStop.Lost when end.Copying && !touched => new CardNews(
                CardNewsKind.Error, "Nothing was deleted: the connection to Loadout Bay was lost",
                Text(end.Other, "Loadout was still copying to this PC. Connect again, then delete again.")),
            CopyStop.Lost => new CardNews(
                CardNewsKind.Error, "Deleting stopped: the connection to Loadout Bay was lost", Text(end.Other, count, "Connect again to see what's there.", there)),
            CopyStop.Gone when place.Kind != PlaceKind.Partition => new CardNews(
                CardNewsKind.Error, Capital(place.InWords) + " isn't in the PS2 any more", Text(count, "Put it back, then Connect again.", there)),
            CopyStop.Swapped when end is { Changed: true, At: { } item } => new CardNews(
                CardNewsKind.Warn, item + (end.Copied ? " changed while Loadout copied it" : " changed since Loadout read it"),
                Text(count, "Try again.", there)),
            CopyStop.Swapped => new CardNews(
                CardNewsKind.Warn, TheDevice(place) + " changed " + (touched ? "while Loadout deleted from it" : "since Loadout read it"),
                Text(count, touched ? "Connect again to see what's there." : "Check the files and try again.", there)),
            CopyStop.Busy => new CardNews(CardNewsKind.Warn, "Loadout Bay is installing a game", Text(count, "Files can be deleted when it's done.", there)),
            CopyStop.Waits => new CardNews(CardNewsKind.Warn, HasToWait, Text(Ended(end.Reason), count, there)),
            CopyStop.PcFull => new CardNews(
                CardNewsKind.Error, "There isn't room on " + Drive(end.Reason), Text("Loadout copies what it deletes to this PC first.", count, MakeRoomForCopies, there)),
            CopyStop.PcFailed => new CardNews(CardNewsKind.Error, "Loadout couldn't keep a copy on this PC", Text(Ended(end.Reason), count, there)),
            _ => new CardNews(
                CardNewsKind.Error,
                end.Copying ? "Loadout couldn't copy " + end.At + " to this PC" : "Loadout Bay couldn't delete " + (end.Half ?? end.At ?? Items(plan.Names)),
                Text(Ended(end.Reason), IsAsLongAsACard(end.AsLongAsACard), count, there)),
        };
    }

    // --- Restore ---

    internal static CardNews CheckingCopies { get; } = new(CardNewsKind.Busy, "Checking the copies on this PC", string.Empty);

    internal static CardNews RestoreStopped { get; } = new(CardNewsKind.Warn, "Restore stopped", "Nothing was restored.");

    internal static CardNews NoCopiesToRestore { get; } = new(CardNewsKind.Warn, "Nothing was restored", "Loadout has no copies of this delete any more.");

    /// <summary>With the folder on this PC the copies are in, where one is known.</summary>
    internal static CardNews RestoreOnAnotherPs2(string? folder) => new(
        CardNewsKind.Warn, "Nothing was restored", "These files are from another PS2. Their copies stay on this PC" + (folder is null ? "." : ", in " + Shown(folder) + "."));

    internal static CardNews RestoreOnAnotherStick { get; } =
        new(CardNewsKind.Warn, "Nothing was restored", "These files are from another USB stick. Put that one in the PS2, then Connect again.");

    internal static CardNews CopiesChangedBeforeRestore { get; } =
        new(CardNewsKind.Warn, "Nothing was restored", "A copy on this PC changed since Loadout checked it. Try again.");

    internal static CardNews NothingRestored(string reason) => new(CardNewsKind.Error, "Nothing was restored", reason);

    private static string SizeOf(DeleteItem item) => item.Count.Bytes >= uint.MaxValue && !item.IsFolder ? "4 GB or more" : FileSize.Text(item.Count.Bytes);
}
