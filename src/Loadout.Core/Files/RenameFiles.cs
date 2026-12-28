using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>
/// A question for a name: a new one for <paramref name="Item"/> in the folder <paramref name="In"/>, or with null a new folder's
/// there. Where it can't be asked, <see cref="Off"/> is the line a control that is off says, or <see cref="Refusal"/> the news
/// as it stands. Else it always has a <see cref="Question"/>, and the name typed is its answer's text.
/// </summary>
public sealed record NamePlan(FolderRead In, BayBrowseEntry? Item)
{
    public string? Off { get; init; }

    public FilesResult? Refusal { get; init; }

    public FileQuestion? Question { get; init; }

    internal FilesContext? Context { get; init; }

    /// <summary>The guard's reason the question told for the item itself, or for new folders there; null for none.</summary>
    internal string? Asks { get; init; }

    /// <summary>For a question asked once more (<c>RenameFiles.Again</c>), the name it is about and the reasons it told for that name; null for the first.</summary>
    internal (string Name, IReadOnlyList<string> Reasons)? AsksFor { get; init; }

    /// <summary>How long the rename of a memory card's file takes, which is read and copied; nothing for any other item.</summary>
    internal TimeSpan Takes { get; init; }

    /// <summary>The reasons the question's yes is for, with the name typed.</summary>
    internal IReadOnlyList<string> Told(string typed) =>
        [.. new[] { Asks }.OfType<string>(), .. AsksFor is { } again && again.Name == typed ? again.Reasons : []];
}

/// <summary>Rename… and New folder…: what is asked, and what keeps it from being asked. Nothing here connects.</summary>
public static class RenameFiles
{
    /// <summary>
    /// The question for a new name for <paramref name="name"/> (a name in <paramref name="from"/>, as
    /// <see cref="BayBrowseEntry.Name"/> has it). It is off for a folder on a memory card, in a card's save or another tab's
    /// folder, and where Loadout Bay never changes it; refused where the last way to start Loadout Bay would go. A name another
    /// item there has, in any case of its letters, is taken; the item's own in another case isn't. From two minutes on the question
    /// says how long a memory card's file takes, by <paramref name="time"/>.
    /// </summary>
    public static NamePlan Ask(FolderRead from, string name, FilesContext context, TransferTime time)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(time);
        var item = from.Browse.Entries.FirstOrDefault(entry => entry.Name == name)
            ?? throw new ArgumentException("Only what the folder lists can be renamed.", nameof(name));
        var plan = new NamePlan(from, item) { Context = context, Takes = from.Place.Slot is null ? TimeSpan.Zero : time.OfCardRename(item.Size) };
        var shown = BayWire.NameText(name);
        return from.Place.Slot is not null && item.IsFolder ? plan with { Off = IsSave(from, item, context) ? FilesTexts.SaveKeepsName : FilesTexts.CardFolderKeepsName }
            : Owned(from, context) is { } owned ? plan with { Off = owned }
            : item.Verdict.Class == BayPathClass.Never ? plan with { Off = FilesTexts.NeverRenamed(shown, item.Verdict.Reason) }
            : OplLost.Off(from.Place, from.Inner, [item], context.Setup) is { } opls ? plan with { Off = opls }
            : BayWays.Removing(context.Setup, [PathOf(from, item.Wire)]).Refused
                ? plan with { Refusal = new FilesResult(FilesTexts.KeepsItsName(shown, DeleteFiles.WhyLastWay(context.Setup, PathOf(from, item.Wire)))) }
            : Asked(plan);
    }

    private static bool IsSave(FolderRead from, BayBrowseEntry item, FilesContext context) =>
        from.Inner.Length == 0 && CardRules.OwnerOf(Facts(from.Place, context), item.Name) == CardFolderOwner.Save;

    /// <summary>
    /// The question for a new folder's name in <paramref name="into"/>, off where Loadout Bay never makes one there, and in a
    /// card's save or another tab's folder.
    /// </summary>
    public static NamePlan NewFolder(FolderRead into, FilesContext context)
    {
        ArgumentNullException.ThrowIfNull(into);
        ArgumentNullException.ThrowIfNull(context);
        var plan = new NamePlan(into, null) { Context = context };
        var verdict = into.Browse.NewFolder;
        return Owned(into, context) is { } owned ? plan with { Off = owned }
            : verdict.Class == BayPathClass.Never ? plan with { Off = FilesTexts.NoNewFolder(verdict.Reason) }
            : Asked(plan);
    }

    /// <summary>
    /// The same question once more with the name typed, for a <paramref name="reason"/> to ask that Loadout Bay gave only for
    /// that name, or for what is in the folder.
    /// </summary>
    internal static NamePlan Again(NamePlan plan, string typed, string reason) => Asked(plan with { AsksFor = (typed, [.. ReasonsFor(plan, typed), reason]) });

    /// <summary>The same question once more with the name typed, for an item that asks by its folder's listing <paramref name="now"/>.</summary>
    internal static NamePlan Again(NamePlan plan, string typed, FolderRead now, BayBrowseEntry item) =>
        Asked(plan with { In = now, Item = item, AsksFor = (typed, ReasonsFor(plan, typed)) });

    private static IReadOnlyList<string> ReasonsFor(NamePlan plan, string typed) => plan.AsksFor is { } asked && asked.Name == typed ? asked.Reasons : [];

    /// <summary>
    /// The guard's reason to ask before a change, beyond what it asks of every change on a memory card and of every delete in OPL's partition;
    /// null for none. A listing's verdict is that of a delete.
    /// </summary>
    internal static string? AsksBy(Place place, BayVerdict verdict) =>
        verdict.Class == BayPathClass.Confirm && verdict.Reason != FilesTexts.OutsideApps && !(place.Slot is not null && verdict.Reason == FilesTexts.CardAsks) ? verdict.Reason : null;

    /// <summary>The path of what has the wire name <paramref name="wire"/> in a folder.</summary>
    internal static string PathOf(FolderRead folder, string wire) => folder.Place.PathOf(folder.Inner.Length == 0 ? wire : folder.Inner + "/" + wire);

    /// <summary>The item other than <paramref name="item"/> that has <paramref name="name"/> in a folder, in any case of its letters.</summary>
    internal static BayBrowseEntry? Taken(FolderRead folder, BayBrowseEntry? item, string name)
    {
        var same = FileNames.AnyCase(folder.Place);
        return folder.Browse.Entries.FirstOrDefault(entry => entry.Name != item?.Name && same.Equals(entry.Name, name));
    }

    /// <summary>
    /// Why nothing is renamed or made in a folder of a memory card, by the card's top folder it is or is in: with
    /// <paramref name="top"/>, that folder's listing, else as the page's read knows it. Null where it may be, and where that
    /// folder isn't known (<see cref="KnowsTop"/>).
    /// </summary>
    internal static string? Owned(FolderRead at, FilesContext context, BayBrowse? top = null) =>
        TopFolder(at, context, top) is { } known ? CardRules.NotDeleted(known.Facts, known.Name) : null;

    /// <summary>The card's top folder a folder of a memory card is or is in, with what is known of the card; null off a card and at its top.</summary>
    internal static (CardFacts Facts, string Name)? TopFolder(FolderRead at, FilesContext context, BayBrowse? top)
    {
        if (at.Place.Slot is null || at.Inner.Length == 0)
        {
            return null;
        }

        var name = TopOf(at);
        var facts = Facts(at.Place, context);
        var files = (top ?? (at.Inner.Contains('/', StringComparison.Ordinal) ? null : at.Browse))?.Entries.Select(entry => entry.Name).ToList();
        return (files is null ? facts : WithTop(facts, name, files), name);
    }

    /// <summary>Whether <see cref="Owned"/> can tell without a listing of the card's top folder.</summary>
    internal static bool KnowsTop(FolderRead at, FilesContext context) =>
        at.Place.Slot is null || !at.Inner.Contains('/', StringComparison.Ordinal) || Facts(at.Place, context).TopFolders.ContainsKey(TopOf(at));

    private static string TopOf(FolderRead at) => BayWire.UnescapeName(at.Inner.Split('/')[0]);

    /// <summary>What the page's read knows of the card; the PS2's setup alone where it couldn't read it.</summary>
    internal static CardFacts Facts(Place place, FilesContext context) =>
        context.Card(place) ?? CardFacts.OfPs2Slot(place.Slot!.Value, context.Setup, new Dictionary<string, IReadOnlyList<string>>(), []);

    private static CardFacts WithTop(CardFacts facts, string name, IReadOnlyList<string> files) =>
        facts with { TopFolders = new Dictionary<string, IReadOnlyList<string>>(facts.TopFolders, StringComparer.Ordinal) { [name] = files } };

    private static NamePlan Asked(NamePlan plan)
    {
        var (at, item) = (plan.In, plan.Item);
        var folder = item?.IsFolder ?? true;
        var card = at.Place.Slot is not null;
        var verdict = item?.Verdict ?? at.Browse.NewFolder;
        plan = plan with { Asks = AsksBy(at.Place, verdict) };
        var opl = item is null ? null : FilesTexts.OplFolderRenamed(item, at.Place, PathOf(at, item.Wire), plan.Context!.Setup.HardDiskOplFolder);

        // A rename is undone by another, and a new folder by a delete, so on a card too Enter gives the name: only what something else finds by
        // its name warns.
        var warn = plan.Asks is not null || plan.AsksFor is not null || opl is not null;
        var kind = warn ? CardQuestionKind.Warn : CardQuestionKind.Question;

        // A name Loadout Bay couldn't make starts as the one it can be put right with.
        var makes = item is null || FileNames.IsNew(BayWire.NameText(item.Name), at.Place, folder) is null;
        var start = plan.AsksFor?.Name ?? (item is not null && makes ? item.Name
            : FileNames.FitAnyCase(
                item is null ? FilesTexts.NewFolderName : BayWire.NameText(item.Name), at.Place, folder,
                at.Browse.Entries.Where(entry => entry.Name != item?.Name).Select(entry => entry.Name)));
        var dot = folder ? -1 : start.LastIndexOf('.');
        var text = new FileQuestionText(item is null ? "Name" : "New name", start, FileNames.MaxLength(at.Place, folder), name => Check(plan, name))
        {
            Selected = dot > 0 ? dot : null,
            Takes = BayWire.IsNameChar,
            NotTaken = FileNames.CharsTaken,
        };
        return plan with
        {
            Question = item is null
                ? new FileQuestion(FilesTexts.AskNewFolder(at.Place, at.Inner), FilesTexts.NewFolderBody(plan), kind, warn, "_Make folder", "Cancel")
                {
                    Note = card && at.Inner.Length == 0 ? FilesTexts.AmongTheSaves : string.Empty,
                    Text = text,
                }
                : new FileQuestion(FilesTexts.AskRename(BayWire.NameText(item.Name)), FilesTexts.RenameBody(plan, item, opl), kind, warn, "_Rename", "Cancel")
                {
                    Note = StartupMenus.BayWithoutAMenu(plan.Context!.Setup, [PathOf(at, item.Wire)]) ? FilesTexts.OnlyTheseCards("this name") : makes ? string.Empty : FilesTexts.NewNamesTake,
                    Text = text,
                },
        };
    }

    private static (string Note, bool Warns, bool Ok) Check(NamePlan plan, string name)
    {
        var at = plan.In;
        var folder = plan.Item?.IsFolder ?? true;
        if (name == plan.Item?.Name)
        {
            return (string.Empty, false, false);
        }

        var note = FileNames.IsNew(name, at.Place, folder)
            ?? (folder ? null : FilesTexts.EndsAsThePs2s(name))
            ?? (Taken(at, plan.Item, name) is { } there ? FilesTexts.IsThere(there)
                : !BayWire.IsPath(PathOf(at, name)) ? FilesTexts.PathTooLong
                : at.Place.Slot is not null && at.Inner.Length == 0 && folder ? CardRules.NotAdded(WithTop(Facts(at.Place, plan.Context!), name, []), name)
                : at.Place.Slot is not null && at.Inner.Length > 0 && !at.Inner.Contains('/', StringComparison.Ordinal)
                    ? CardRules.NotAdded(
                        WithTop(Facts(at.Place, plan.Context!), TopOf(at), [.. at.Browse.Entries.Where(entry => entry.Name != plan.Item?.Name).Select(entry => entry.Name), name]),
                        TopOf(at))
                : null);
        return note is null ? (string.Empty, false, true) : (note, note.Length > 0, false);
    }
}
