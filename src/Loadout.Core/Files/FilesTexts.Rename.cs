using System.Globalization;
using Loadout.Bay;
using Loadout.Cards;

namespace Loadout.Files;

/// <summary>The words of a rename, a new folder and a previous version's Restore.</summary>
public static partial class FilesTexts
{
    // The most characters of a name a picker's option has whole.
    private const int PickerName = 40;

    internal const string NewFolderName = "New folder";

    internal const string CardFolderKeepsName = "A memory card can't rename a folder.";

    /// <summary>The same for a save, with where it is looked after.</summary>
    internal const string SaveKeepsName = "This folder is a save, which keeps its name. Back it up, copy it or delete it on the Memory cards tab.";

    /// <summary>With the fitted name an item starts with whose own Loadout Bay couldn't make.</summary>
    internal const string NewNamesTake = "The PS2 takes letters, digits, spaces and _ . - + ( ) in new names.";

    internal const string AmongTheSaves = "A folder here shows among the saves in the PS2's own browser.";

    /// <summary>Restore previous version… for a name Loadout Bay can't make (W28).</summary>
    internal const string CantMakeName = "Loadout can't write this name, so it can't restore an earlier version. Rename the file first.";

    /// <summary>
    /// The note for a file's new name that ends as the PS2's own copies do: Loadout deletes a <c>.part</c> without a copy, and a copy
    /// or a delete takes both for its own. Null for any other name.
    /// </summary>
    internal static string? EndsAsThePs2s(string name) =>
        name.EndsWith(".part", StringComparison.OrdinalIgnoreCase) ? "The PS2 uses names ending in .part for unfinished copies."
        : name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase) ? "The PS2 uses names ending in .bak for older versions of files."
        : null;

    // --- Rename and New folder: the question ---

    internal static string NeverRenamed(string name, string reason) => reason.Length > 0 ? reason : name + " can't be renamed.";

    internal static string NoNewFolder(string reason) => reason.Length > 0 ? reason : "No folder can be made here.";

    internal static string AskRename(string name) => "Rename " + name;

    /// <summary>"New folder in APPS on the USB stick", "New folder in +OPL", "New folder on memory card 1".</summary>
    internal static string AskNewFolder(Place place, string inner) => "New folder " + (inner.Length > 0 ? "in " + FolderIn(place, inner) : At(place));

    internal static string IsThere(BayBrowseEntry there) => "There's a " + (there.IsFolder ? "folder" : "file") + " named " + BayWire.NameText(there.Name) + " here already.";

    /// <summary>
    /// What OPL no longer finds once a folder of its own, at the top of its place on the hard disk or of the USB stick, has another
    /// name; null for any other. The hard disk tells cases apart, so a folder named vmc there isn't OPL's.
    /// </summary>
    internal static string? OplFolderRenamed(BayBrowseEntry item, Place place, string path, string? hardDiskOplFolder)
    {
        var stick = place.Kind == PlaceKind.Stick;
        if (!item.IsFolder || (stick ? path != place.PathOf(item.Wire) : path != hardDiskOplFolder + "/" + item.Wire))
        {
            return null;
        }

        var holds = (stick ? item.Name.ToUpperInvariant() : item.Name) switch
        {
            "VMC" => "OPL's memory cards",
            "ART" => "the covers OPL shows",
            "CFG" => "each game's OPL settings",
            "THM" => "OPL's themes",
            "LNG" => "OPL's languages",
            "APPS" => "the apps in OPL's Apps tab",
            "CD" or "DVD" when stick => "games OPL plays from the USB stick",
            _ => null,
        };
        return holds is null ? null
            : BayWire.NameText(item.Name) + " holds " + holds + ". Under a new name, OPL no longer finds them; the old name brings them back.";
    }

    internal static string RenameBody(NamePlan plan, BayBrowseEntry item, string? opl)
    {
        var place = plan.In.Place;
        return Text(
            plan.Asks is { } reason ? Text(reason, Consequence(reason)) : string.Empty,
            AsksForName(plan),
            opl ?? string.Empty,
            place.Slot is null ? string.Empty
                : "Loadout copies it to the new name, then deletes the old one, so the card needs " + FileSize.Text(item.Size) + " free.",
            PlanTakes(stick: false, plan.Takes, TellFrom),
            WhileItWrites(place));
    }

    internal static string NewFolderBody(NamePlan plan) =>
        Text(plan.Asks ?? string.Empty, AsksForName(plan), WhileItWrites(plan.In.Place));

    // What Loadout Bay asked only for the name typed, or for what is in the folder.
    private static string AsksForName(NamePlan plan)
    {
        if (plan.AsksFor is not { } again || again.Reasons.Where(reason => reason != plan.Asks).ToArray() is not { Length: > 0 } reasons)
        {
            return string.Empty;
        }

        if (reasons is [LauncherStartsIt] && plan.Item is { IsFolder: false })
        {
            return again.Name + " is a name a launcher starts: this file would start in its place.";
        }

        var said = Text(reasons);
        return "Loadout asks before it gives the name " + again.Name + (said.Length == 0 ? "." : ": " + said);
    }

    // What a file's new name stops, after the guard's reason (guard.c) to ask.
    private static string Consequence(string reason) => reason switch
    {
        LauncherStartsIt => "Under a new name, its menu item no longer finds it.",
        "You start Loadout Bay from this file." => "Under a new name, the menu item that starts it no longer finds it.",
        "Loadout Bay reads its network settings from this file." => "Under a new name, Loadout Bay no longer finds it.",
        _ when reason.StartsWith("A launcher ", StringComparison.Ordinal) || reason.EndsWith("inside this folder.", StringComparison.Ordinal) =>
            "Under a new name, it is no longer found.",
        _ when reason.StartsWith("OPL keeps its settings in this ", StringComparison.Ordinal) => "Under a new name, OPL no longer finds it.",
        _ => string.Empty,
    };

    // --- Rename and New folder: the news ---

    /// <summary>The last way to start Loadout Bay.</summary>
    internal static CardNews KeepsItsName(string name, string why) => new(CardNewsKind.Warn, name + " keeps its name", why);

    /// <summary>A folder's longer name that would push what is in it out of every listing.</summary>
    internal static string PathsInItTooLong(int count) => "With this name, " + Number(count) + (count == 1 ? " item" : " items")
        + " in the folder would have a path too long for the PS2. Choose a shorter name.";

    internal static CardNews Naming(NamePlan plan, string name)
    {
        var place = plan.In.Place;
        var doing = plan.Item is null ? "making a folder " : "renaming ";
        return new CardNews(
            CardNewsKind.Busy, plan.Item is { } item ? "Renaming " + BayWire.NameText(item.Name) + " to " + name : "Making the folder " + name,
            WhileItWrites(place))
        {
            RailLine = plan.Item is null ? "Making a folder" : "Renaming",
            NoStop = CloseOnceDone(doing + At(place)),
        };
    }

    /// <summary>The same while a memory card's file is read, before its rename: that can be stopped.</summary>
    internal static CardNews Naming(NamePlan plan, string name, long read, long size) =>
        Naming(plan, name) with { Detail = "Reading it first · " + Of(read, size) + ". " + LeaveCardIn, NoStop = null };

    internal static CardNews NameStopped(NamePlan plan) => new(CardNewsKind.Warn, NothingNamed(plan), "You stopped it before anything was changed.");

    internal static CardNews NotNamed(NamePlan plan, CardNewsKind kind, string reason) => new(kind, NothingNamed(plan), Ended(reason));

    /// <summary>The news of a copy that sent nothing, for a rename or a new folder.</summary>
    internal static CardNews NotNamed(NamePlan plan, CardNews news) => news with
    {
        Detail = news.Detail.Replace("Nothing was copied", NothingNamed(plan), StringComparison.Ordinal)
            .Replace("Files can be copied", plan.Item is null ? "Folders can be made" : "Files can be renamed", StringComparison.Ordinal),
    };

    internal static CardNews Renamed(NamePlan plan, string name) => new(
        CardNewsKind.Ok,
        plan.Item is { } item ? "Renamed " + BayWire.NameText(item.Name) + " to " + name : "Made the folder " + name,
        Capital(plan.In.Inner.Length > 0 ? "in " + FolderIn(plan.In.Place, plan.In.Inner) : At(plan.In.Place)) + ".");

    /// <summary>The news of one that failed.</summary>
    internal static CardNews NotRenamed(NameEnd end)
    {
        var place = end.Plan.In.Place;
        var old = end.Plan.Item is { } item ? BayWire.NameText(item.Name) : null;
        const string ConnectAgain = "Connect again to see what's there.";
        var state = !end.Unsure ? NothingNamed(end.Plan) + "."
            : end.Both ? place.Kind == PlaceKind.Stick
                ? "The stick lists it as " + old + " and as " + end.Name + " now. Delete neither yet: plug" + InThisPcAndCheck
                : StillBoth(old!, end.Name)
            : old is null ? "Loadout doesn't know whether " + end.Name + " was made. " + ConnectAgain
            : "Loadout doesn't know whether " + old + " was renamed. " + ConnectAgain;
        return end.Stop switch
        {
            CopyStop.Lost => new CardNews(CardNewsKind.Error, "The connection to Loadout Bay was lost", state),
            CopyStop.Gone when place.Kind != PlaceKind.Partition => new CardNews(
                CardNewsKind.Error, Capital(place.InWords) + " isn't in the PS2 any more", Text(state, end.Unsure ? string.Empty : "Put it back, then Connect again.")),
            CopyStop.Swapped => new CardNews(
                CardNewsKind.Warn, TheDevice(place) + " changed since Loadout read it", Text(state, end.Unsure ? string.Empty : "Check the files and try again.")),
            CopyStop.Busy => new CardNews(CardNewsKind.Warn, "Loadout Bay is installing a game", Text(state, "Try again when it's done.")),
            CopyStop.Waits => new CardNews(CardNewsKind.Warn, HasToWait, Text(Ended(end.Reason), state)),
            CopyStop.Ps2Full => new CardNews(CardNewsKind.Error, "There isn't room " + At(place), Text(state, !end.Unsure && IsOpl(place, end.Plan.Context?.Setup) ? MakeRoomInIt : string.Empty)),
            _ => new CardNews(
                CardNewsKind.Error, "Loadout Bay couldn't " + (old is null ? "make " + end.Name : "rename " + old), Text(Ended(end.Reason), state)),
        };
    }

    private static string NothingNamed(NamePlan plan) => plan.Item is null ? "No folder was made" : "Nothing was renamed";

    // --- Restore previous version ---

    internal static string NeverRestored(string name, string reason) => reason.Length > 0 ? reason : name + " can't be changed.";

    /// <summary>A file that would go with a restore and that no listing shows: nothing can copy it first.</summary>
    internal static string WouldDeleteUnseen(string name) =>
        "This would delete " + name + ", if it is there: its path is too long for Loadout to see it or keep a copy.";

    internal static string AskVersion(string name) => "Restore an earlier version of " + name + "?";

    /// <summary>
    /// A version of the file <paramref name="name"/> to pick: "From before the last change · 20 Nov 2026 · 1.2 MB", the PS2's
    /// <c>.bak</c>, without the day on the USB stick, which tells none; "BOOT.ELF.bak on the PS2 · …" for one this PC has no record of; or
    /// "Copied to this PC on 26 Nov 2026, 09:15 · 1.2 MB", with the memory card it came from.
    /// </summary>
    internal static string VersionOption(FileVersion version, Place place, string name) => version is { Copy: { } copy, IsBak: false }
        ? "Copied to this PC on " + Moment(copy.Copied) + " · " + FileSize.Text(copy.Size) + (place.Slot is null ? string.Empty : " · from " + place.InWords)
        : (version.Unknown ? InPicker(name) + ".bak on the PS2 · " : "From before the last change · ")
            + (version.Modified is { } modified ? Day(modified) + " · " : string.Empty) + FileSize.Text(version.Size);

    // A long name keeps its start and its end, so the picker stays as narrow as with the other options. It takes no access key, so an
    // underscore is as it is.
    private static string InPicker(string name) => name.Length <= PickerName ? name : name[..22] + "…" + name[^11..];

    internal static string VersionBody(VersionsPlan plan, FileVersion version, TimeSpan takes)
    {
        var (place, name) = (plan.In.Place, BayWire.NameText(plan.Item.Name));
        return Text(
            plan.Asks ?? string.Empty,
            version.Unknown ? NoRecordOf(name) : string.Empty,
            "The one there now is kept too, " + (plan.TooBig ? "but only on the PS2." : "on the PS2 and on this PC."),
            plan.Bak is null ? string.Empty : "It takes the place of the older " + name + ".bak.",
            plan.TooBig ? NoCopyOf(1, name) : string.Empty,
            place.Slot is not null && version.Copy is not null ? "Loadout can't tell one memory card from another: this copy is from the card that was in slot "
                + (place.Slot.Value + 1).ToString(CultureInfo.InvariantCulture) + " then." : string.Empty,
            WhileItWrites(place),
            PlanTakes(place.Kind == PlaceKind.Stick, takes, TellFrom));
    }

    internal static CardNews RestoringVersion(string name) => new(CardNewsKind.Busy, "Restoring " + name, string.Empty) { RailLine = "Restoring a file" };

    internal static CardNews RestoringVersion(string name, long read, long size) =>
        RestoringVersion(name) with { Detail = "First " + name + ".bak to this PC · " + Of(read, size) };

    /// <summary>For a <c>.bak</c> no record or copy on this PC tells of.</summary>
    internal static string NoRecordOf(string name) => "Loadout doesn't know where " + name + ".bak comes from: it may not be an older " + name + ".";

    /// <summary>A <c>.bak</c> whose bytes aren't those of any version this PC kept, as a write cut short may leave it.</summary>
    internal static CardNews NotAKnownVersion(string bak) => new(
        CardNewsKind.Warn, "Nothing was restored", bak + " isn't a version this PC has a record of, so it may not be whole.");

    /// <summary>Which version a restored file is now.</summary>
    internal static string VersionRestored(FileVersion version, string name) =>
        version.Unknown ? "It was " + name + ".bak on the PS2" + (version.Modified is { } day ? ", of " + Day(day) : string.Empty) + "."
        : version is { Copy: { } copy, IsBak: false } ? "The version copied to this PC on " + Moment(copy.Copied) + "."
        : version.Modified is { } modified ? "The version of " + Day(modified) + "."
        : "The version from before the last change.";

    /// <summary>
    /// The plan of a copy to the PS2 that puts back what a delete took, asked in the words of the link that began it: "Put Wave-Box back?", "_Put it
    /// back"; its refusal in a Restore's words.
    /// </summary>
    internal static CopyToPs2Plan AsRestore(CopyToPs2Plan plan)
    {
        var asked = plan.Question?.Show;
        IReadOnlyList<string> names = [.. plan.Items.Items.Where(item => item.Parent < 0).Select(item => item.Name)];
        var confirm = names.Count == 1 ? "_Put it back" : "_Put them back";
        return plan with
        {
            Refusal = plan.Refusal is { } refusal ? refusal with { News = AsRestore(refusal.News) } : null,
            Question = plan.Question is not { } question ? null : question with
            {
                Title = question.Title.StartsWith("Copy ", StringComparison.Ordinal) ? "Put " + Items(names) + " back?" : Restored(question.Title),
                Body = Restored(question.Body),
                Confirm = Button(question.Confirm),
                Items = [.. question.Items.Select(Restored)],
                Show = asked is null ? null : answer => View(asked(answer)),
            },
        };

        CardView View(CardView view) =>
            view with { Items = [.. view.Items.Select(Restored)], Body = view.Body is null ? null : Restored(view.Body), Confirm = Button(view.Confirm) };

        string Button(string said) => said == "_Copy" ? confirm : said;
    }

    /// <summary>A copy's news in a Restore's words.</summary>
    internal static CardNews AsRestore(CardNews news) => news with { Headline = Restored(news.Headline), Detail = Restored(news.Detail) };

    private static string Restored(string text) => text
        .Replace(" can be copied", " can be restored", StringComparison.Ordinal)
        .Replace(" can't be copied", " can't be restored", StringComparison.Ordinal)
        .Replace(" couldn't be copied", " couldn't be restored", StringComparison.Ordinal)
        .Replace("Not copied: ", "Not restored: ", StringComparison.Ordinal)
        .Replace("The one being copied", "The one being restored", StringComparison.Ordinal)
        .Replace("Copy stopped", "Restore stopped", StringComparison.Ordinal)
        .Replace(" is needed for copying ", " is needed for restoring ", StringComparison.Ordinal)
        .Replace("The copy stopped", "The restore stopped", StringComparison.Ordinal)
        .Replace("The copy to ", "The restore to ", StringComparison.Ordinal)
        .Replace("couldn't copy ", "couldn't restore ", StringComparison.Ordinal)
        .Replace(" was copied", " was restored", StringComparison.Ordinal)
        .Replace(" were copied", " were restored", StringComparison.Ordinal)
        .Replace(" copied; the rest weren't.", " restored; the rest weren't.", StringComparison.Ordinal);

    private static string Day(DateTime modified) =>
        DateTime.SpecifyKind(modified, DateTimeKind.Utc).ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture);
}
