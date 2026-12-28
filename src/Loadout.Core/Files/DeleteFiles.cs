using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>What becomes of the files a delete takes (<see cref="DeletePlan.Answers"/>).</summary>
public enum DeleteWay
{
    /// <summary>All of them are copied to this PC, whole and checked, before the first is deleted.</summary>
    CopyFirst,

    /// <summary>They are gone for good.</summary>
    WithoutCopy,
}

/// <summary>A file or folder in what is deleted, by its path in the place, in the wire form, as its folder lists it.</summary>
internal sealed record DeleteEntry(string Inner, BayBrowseEntry Listed)
{
    /// <summary>What must be the same for it to be the one the question was about.</summary>
    public (string, bool, uint, DateTime?, BayPathClass, bool) Identity =>
        (Inner, Listed.IsFolder, Listed.Size, Listed.Modified, Listed.Verdict.Class, Listed.KeptAsBak);
}

/// <summary>
/// One selected item: its entry in the folder shown, Loadout Bay's count of it, and for a folder everything in it, each folder
/// before what it holds.
/// </summary>
internal sealed record DeleteItem(DeleteEntry Entry, BayTreeCount Count, IReadOnlyList<DeleteEntry> Inside)
{
    public string Name => BayWire.NameText(Entry.Listed.Name);

    public bool IsFolder => Entry.Listed.IsFolder;

    /// <summary>The files in it, itself where it is one.</summary>
    public IEnumerable<DeleteEntry> Files => IsFolder ? Inside.Where(entry => !entry.Listed.IsFolder) : [Entry];

    /// <summary>Its files the PS2 keeps as <c>.bak</c>.</summary>
    public int Kept => Files.Count(entry => entry.Listed.KeptAsBak);

    /// <summary>
    /// How many <c>.bak</c> files stay once it is deleted: with a file in a folder kept, every <c>.bak</c> of the folder stays, and
    /// the folder with them.
    /// </summary>
    public int Stays(Place place)
    {
        if (Kept == 0 || !IsFolder)
        {
            return Kept;
        }

        var kept = Files.Where(entry => entry.Listed.KeptAsBak).Select(entry => entry.Inner + ".bak").ToHashSet(FileNames.Same(place));
        return kept.Count + Files.Count(entry =>
            !entry.Listed.KeptAsBak && entry.Listed.Name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase) && !kept.Contains(entry.Inner));
    }

    /// <summary>For a file kept as <c>.bak</c>, the size of the older one that goes for it; null for none.</summary>
    public long? OlderBak { get; init; }

    /// <summary>
    /// True for a file kept as <c>.bak</c> where an older one may be there and go for it, unseen: its path is too long for a
    /// listing, and the folder has names left out.
    /// </summary>
    public bool MayHaveOlderBak { get; init; }

    /// <summary>
    /// True when a folder in it has a name left out and holds something: Loadout Bay's count looks into such a folder, and no
    /// listing does, so that what is in it isn't known.
    /// </summary>
    public bool HidesAFolder { get; init; }

    /// <summary>True when the question's yes is for it: it goes with the confirmed flag, and no other does.</summary>
    public bool Confirmed { get; init; }
}

/// <summary>
/// What a delete would take, or why there is none: <see cref="Off"/>, the line a control that is off says, or
/// <see cref="Refusal"/>, the news as it stands. Else it always has a <see cref="Question"/>.
/// </summary>
public sealed record DeletePlan(FolderRead From, IReadOnlyList<string> Names)
{
    public string? Off { get; init; }

    public FilesResult? Refusal { get; init; }

    public FileQuestion? Question { get; init; }

    /// <summary>What each of the question's choices does, in its order (<see cref="FileAnswer.Choice"/>); one for a question without choices.</summary>
    public IReadOnlyList<DeleteWay> Answers { get; init; } = [];

    /// <summary>The folder on this PC the copies go in, as the question names it; null without a copy.</summary>
    public string? PcFolder { get; init; }

    /// <summary>The items in the order they are deleted.</summary>
    internal IReadOnlyList<DeleteItem> Items { get; init; } = [];

    /// <summary>The PS2's folders the plan listed, and how many entries each has.</summary>
    internal IReadOnlyList<(string Path, int Entries)> Listed { get; init; } = [];

    internal SetupSnapshot? Setup { get; init; }

    /// <summary>The folders in what is deleted, and the one it is in, that have an <c>icon.sys</c> (<see cref="SavesRule.SaveFolders"/>).</summary>
    internal IReadOnlySet<string> SaveFolders { get; init; } = new HashSet<string>();

    /// <summary>The folders in what is deleted, by their paths in the place, that have names no listing gives.</summary>
    internal IReadOnlyList<string> LeftOutIn { get; init; } = [];

    /// <summary>The files the question says can't be read, which alone may go without a copy.</summary>
    internal IReadOnlyList<DeleteEntry> Unread { get; init; } = [];

    public int Files => Items.Sum(item => item.Files.Count());

    public long Bytes => Items.Sum(item => item.Count.Bytes);

    internal TransferWay Way => From.Place.Kind switch
    {
        PlaceKind.Stick => TransferWay.FromStick,
        PlaceKind.Partition => TransferWay.FromHardDisk,
        _ => TransferWay.FromCard,
    };

    /// <summary>Whether a file of it is or may be a memory card or a save, which never goes without a copy.</summary>
    internal bool MayBeSaves(DeleteEntry file) => SavesRule.MayBeSaves(From.Place, file.Inner, file.Listed.Size, SaveFolders);

    /// <summary>True for a PS2 that gives an ID, where the page's news offers it: a Restore puts the copies back only on the one they are from.</summary>
    internal bool CanRestore => PutsBack && !string.IsNullOrEmpty(Setup?.Info.ConsoleKey);

    /// <summary>False on a page whose news has no Put it back.</summary>
    internal bool PutsBack { get; init; } = true;

    /// <summary>What in it is or may be a memory card or a save, by its path from the folder shown, where the question doesn't name them; empty for none.</summary>
    internal IReadOnlyList<string> SavesToName { get; init; } = [];

    /// <summary>How long Loadout Bay takes to delete it all.</summary>
    internal TimeSpan Deleting => TransferTime.ToDelete(
        From.Place.Kind, Items.Sum(item => item.Count.Files + item.Count.Folders + item.Count.LeftOut + (item.IsFolder ? 1 : 0)));

    /// <summary>What an answer does.</summary>
    public DeleteWay Choice(FileAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        return Answers[answer.Choice];
    }
}

/// <summary>Delete…: what is selected in a folder on the PS2, folders whole.</summary>
public static class DeleteFiles
{
    /// <summary>
    /// Looks at what deleting <paramref name="names"/> (names in <paramref name="from"/>, as <see cref="BayBrowseEntry.Name"/> has
    /// them) would take, changing nothing: Loadout Bay counts and judges each item, and every folder is listed to its end. It is
    /// off where Loadout Bay never changes one of them, a memory card's save or another tab's folder is among them, the last way
    /// to start Loadout Bay would go, a damaged folder lists one of the names twice, or what must be copied to this PC first can't be: all that is less than
    /// <see cref="FilesLimits.ChoiceFrom"/> (and on the USB stick quicker than <see cref="FilesLimits.StickChoiceFrom"/>), and
    /// always what is or may be a memory card or a save, with all that goes with it (<see cref="SavesRule.MayBeSaves"/>). A name left out of a listing can't be copied, and may be a memory card's
    /// anywhere in a <c>VMC</c> folder. From there on the question offers to delete without a copy. A cancel, a failed read and too
    /// little room on this PC are refusals. Only a <c>.part</c> Loadout's records name (<see cref="PcCopies.Unfinished"/>) is an unfinished copy,
    /// which goes without one, but for a memory card's or a save's; any other is copied as every file is. The connection isn't needed after it. <paramref name="unread"/> gives the
    /// plan's files that an earlier delete couldn't read for their copy and that fail again (<see cref="MayGoUnread"/>): the question names them.
    /// </summary>
    internal static async Task<DeletePlan> PlanAsync(
        LoadoutBayClient bay, FolderRead from, IReadOnlyList<string> names, FilesContext context, PcCopies copies, TransferTime time, FilesLimits limits,
        IProgress<CardNews>? progress, CancellationToken cancellationToken, Func<string, long?>? freeBytes = null, Func<DeletePlan, Task<IReadOnlyList<DeleteEntry>>>? unread = null,
        bool putsBack = true)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(copies);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(limits);
        var wanted = names.ToHashSet(StringComparer.Ordinal);
        var entries = from.Browse.Entries.Where(entry => wanted.Contains(entry.Name)).ToList();
        if (entries.Count == 0 || entries.DistinctBy(entry => entry.Name).Count() != wanted.Count)
        {
            throw new ArgumentException("Only what the folder lists can be deleted.", nameof(names));
        }

        var plan = new DeletePlan(from, [.. entries.Select(entry => BayWire.NameText(entry.Name))]) { Setup = context.Setup, PutsBack = putsBack };
        if (entries.GroupBy(entry => entry.Name, StringComparer.Ordinal).FirstOrDefault(same => same.Count() > 1) is { } twice)
        {
            return plan with { Off = FilesTexts.ListedTwice(from.Place, BayWire.NameText(twice.Key)) };
        }

        if (OplLost.Off(from.Place, from.Inner, entries, context.Setup) is { } opls)
        {
            return plan with { Off = opls };
        }

        try
        {
            if (copies.HeldBy(context.Setup.Info.ConsoleKey, from.Mark, [.. entries.SelectMany(entry => PathsOf(from, entry))]) is { } held)
            {
                return plan with { Off = FilesTexts.HeldByRename(held) };
            }
        }
        catch (PcCopyException ex)
        {
            return plan with { Refusal = new FilesResult(FilesTexts.NothingDeleted(ex.Message)) };
        }

        var at = from.Place.InWords;
        try
        {
            // A folder whose top the page's read doesn't know is listed before it is judged.
            if (from.Place.Slot is not null && from.Inner.Length > 0 && await OwnedAsync(bay, from, context, cancellationToken).ConfigureAwait(false) is { } owned)
            {
                return plan with { Off = owned };
            }

            var walk = new DeleteWalk(bay, from, cancellationToken);
            var items = new List<DeleteItem>();
            foreach (var entry in entries)
            {
                at = BayWire.NameText(entry.Name);
                progress?.Report(FilesTexts.Counting(at, items.Sum(item => item.Files.Count())));
                var inner = from.Inner.Length == 0 ? entry.Wire : from.Inner + "/" + entry.Wire;
                var count = await bay.CountTreeAsync(from.Place.PathOf(inner), null, cancellationToken).ConfigureAwait(false);
                if (count.DeleteClass == BayPathClass.Never)
                {
                    return plan with { Off = FilesTexts.NeverDeleted(at, count.Reason, entries.Count == 1) };
                }

                var leftOut = walk.LeftOut;
                var inside = entry.IsFolder ? await walk.InsideAsync(inner, items.Sum(item => item.Files.Count()), progress).ConfigureAwait(false) : [];
                if (from.Place.Slot is not null && from.Inner.Length == 0 && entry.IsFolder && NotDeleted(from.Place, context, entry.Name, inside) is { } save)
                {
                    return plan with { Off = save };
                }

                items.Add(new DeleteItem(new DeleteEntry(inner, entry), count, inside)
                {
                    Confirmed = from.Place.Slot is not null || count.DeleteClass == BayPathClass.Confirm,
                    HidesAFolder = count.LeftOut > walk.LeftOut - leftOut,
                    OlderBak = entry.KeptAsBak && !entry.IsFolder ? Bak(from, entry)?.Size : null,
                    MayHaveOlderBak = entry.KeptAsBak && !entry.IsFolder && HidesBak(from, inner),
                });
            }

            // A .bak that is selected too goes before the file the PS2 then keeps under its name.
            items = [.. items.OrderBy(item => item.Entry.Listed.Name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase) ? 0 : 1)];
            var setup = await BayFilesNow.AskAsync(
                bay, context.Setup, [.. entries.SelectMany(entry => PathsOf(from, entry))], cancellationToken).ConfigureAwait(false);
            plan = plan with { Setup = setup };
            return InOrder(setup, from.Place, items) is not { } order ? plan with { Off = WhyLastWay(setup, from.Place, items) }
                : Asked(
                    await WithUnreadAsync(plan with { Items = order, Listed = walk.Listed, LeftOutIn = walk.LeftOutIn, SaveFolders = SaveFolders(from, order) }, unread).ConfigureAwait(false),
                    copies, time, limits, freeBytes ?? CopyToPc.FreeBytes);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return plan with { Refusal = new FilesResult(FilesTexts.DeleteStoppedBefore) };
        }
        catch (WayNotSeenException ex)
        {
            return plan with { Refusal = new FilesResult(FilesTexts.NothingDeleted(ex.Message)) };
        }
        catch (LoadoutBayException ex)
        {
            return plan with { Refusal = new FilesResult(FilesTexts.NotCountedForDelete(from.Place, CopyToPcEnd.StopOf(ex), at, ex.Message)) { ReadAgain = true } };
        }
    }

    // Also the folder shown: a file selected in it may be beside its icon.sys.
    private static IReadOnlySet<string> SaveFolders(FolderRead from, List<DeleteItem> items) => SavesRule.SaveFolders(
        from.Browse.Entries.Where(entry => !entry.IsFolder).Select(entry => from.Inner.Length == 0 ? entry.Wire : from.Inner + "/" + entry.Wire)
            .Concat(items.SelectMany(item => item.Inside).Where(entry => !entry.Listed.IsFolder).Select(entry => entry.Inner)));

    private static async Task<DeletePlan> WithUnreadAsync(DeletePlan plan, Func<DeletePlan, Task<IReadOnlyList<DeleteEntry>>>? unread) =>
        unread is null ? plan : plan with { Unread = await unread(plan).ConfigureAwait(false) };

    /// <summary>
    /// Whether a file that can't be read may be deleted without a copy, after a question that names it:
    /// an ordinary file alone. Never one on a memory card, nor one that is or may be a memory card or a save
    /// (<see cref="SavesRule.MayBeSaves"/>), nor one the PS2 keeps as its <c>.bak</c>, as a launcher or OPL goes by it.
    /// </summary>
    internal static bool MayGoUnread(DeletePlan plan, DeleteEntry file) =>
        plan.From.Place.Slot is null && !file.Listed.IsFolder && !file.Listed.KeptAsBak && !plan.MayBeSaves(file);

    /// <summary>The paths a delete of an entry takes: its own, and that of the older <c>.bak</c> that goes for a file the PS2 keeps as one.</summary>
    internal static IEnumerable<string> PathsOf(FolderRead from, BayBrowseEntry entry)
    {
        var path = RenameFiles.PathOf(from, entry.Wire);
        return entry.KeptAsBak && !entry.IsFolder ? [path, path + ".bak"] : [path];
    }

    /// <summary>The <c>.bak</c> beside a file, as its folder lists it.</summary>
    internal static BayBrowseEntry? Bak(FolderRead from, BayBrowseEntry file) =>
        from.Browse.Entries.FirstOrDefault(entry => !entry.IsFolder && FileNames.Same(from.Place).Equals(entry.Name, file.Name + ".bak"));

    /// <summary>Whether a <c>.bak</c> of the file at <paramref name="inner"/> would be left out of its folder's listing, which left some out.</summary>
    internal static bool HidesBak(FolderRead from, string inner) => Hides(from, inner + ".bak");

    /// <summary>Whether a file at <paramref name="inner"/> would be left out of its folder's listing for its path's length, and the listing left some out.</summary>
    internal static bool Hides(FolderRead from, string inner) => from.Browse.LeftOut > 0 && !BayWire.IsPath(from.Place.PathOf(inner));

    // The most items that each touch a way whose order is looked for: with more the delete is off.
    private const int MostOrdered = 8;

    // The items in an order that leaves a way to start Loadout Bay after each of them: as they are where that does, else those
    // that touch no way first. Null where no order does, and where a .bak would go after the file the PS2 then keeps under its name.
    private static List<DeleteItem>? InOrder(SetupSnapshot setup, Place place, List<DeleteItem> items)
    {
        if (!LastWay(setup, place, items))
        {
            return items;
        }

        var order = InOrder(items, gone =>
        {
            var erase = BayWays.Removing(setup, [.. gone.Select(item => place.PathOf(item.Entry.Inner))]);
            return (erase.Refused, erase.Refused || erase.Gone.Count > 0);
        });
        var same = FileNames.Same(place);
        return order is not null && order.Exists(item => item.Entry.Listed.KeptAsBak
            && order.FindIndex(other => same.Equals(other.Entry.Listed.Name, item.Entry.Listed.Name + ".bak")) > order.IndexOf(item)) ? null : order;
    }

    /// <summary>
    /// An order in which no start of <paramref name="items"/> is refused once gone: first those that touch nothing by themselves, as
    /// they are, then the others in the first order that does; null for none. Where some that touch nothing by themselves are refused
    /// together, all of them are ordered as the others are. <paramref name="removing"/> tells of items gone
    /// together whether that is refused, and whether it touches anything.
    /// </summary>
    internal static List<T>? InOrder<T>(IReadOnlyList<T> items, Func<IReadOnlyList<T>, (bool Refused, bool Touches)> removing)
    {
        if (removing(items).Refused)
        {
            return null;
        }

        var parts = items.ToLookup(item => removing([item]).Touches);
        var (order, touching) = (parts[false].ToList(), parts[true].ToList());
        if (Enumerable.Range(1, order.Count).Any(count => removing(order[..count]).Refused))
        {
            (order, touching) = ([], [.. items]);
        }

        var failed = new HashSet<int>();
        return touching.Count <= MostOrdered && Rest(0) ? order : null;

        // Whether the touching ones that aren't in gone, a bit for each, can go after those that are.
        bool Rest(int gone)
        {
            if (gone == (1 << touching.Count) - 1)
            {
                return true;
            }

            for (var i = 0; i < touching.Count; i++)
            {
                var next = gone | (1 << i);
                if (next == gone || failed.Contains(next))
                {
                    continue;
                }

                order.Add(touching[i]);
                if (!removing(order).Refused && Rest(next))
                {
                    return true;
                }

                order.RemoveAt(order.Count - 1);
                failed.Add(next);
            }

            return false;
        }
    }

    // Judged with each item gone after the others, in the order they go, so that a delete that stops between two leaves a way too.
    private static bool LastWay(SetupSnapshot setup, Place place, List<DeleteItem> items)
    {
        var roots = items.Select(item => place.PathOf(item.Entry.Inner)).ToList();
        if (BayWays.Removing(setup, roots).Refused)
        {
            return true;
        }

        // Only one that touches a way by itself can take one away before the others go; one that doesn't may open one.
        return Enumerable.Range(1, roots.Count - 1).Any(count =>
            BayWays.Removing(setup, [roots[count - 1]]) is { Refused: true } or { Gone.Count: > 0 } && BayWays.Removing(setup, [.. roots.Take(count)]).Refused);
    }

    // Why the last way stays: where only Loadout Bay's title.cfg in OPL's APPS keeps it, what that file is for.
    private static string WhyLastWay(SetupSnapshot setup, Place place, List<DeleteItem> items)
    {
        var others = items.Where(item => !IsBaysTitle(setup, place.PathOf(item.Entry.Inner))).ToList();
        return others.Count == items.Count || (others.Count > 0 && InOrder(setup, place, others) is null) ? LastWayOf(setup) : FilesTexts.KeepBaysTitle;
    }

    /// <summary>Why the last way stays, for the one item at a path.</summary>
    internal static string WhyLastWay(SetupSnapshot setup, string path) => IsBaysTitle(setup, path) ? FilesTexts.KeepBaysTitle : LastWayOf(setup);

    /// <summary>Why the last way to start Loadout Bay stays, with what helps: Finish, while a menu starts the one in a partition OPL left.</summary>
    internal static string LastWayOf(SetupSnapshot setup) => OldStarts.KeepsBay(setup) ?? FilesTexts.LastWay;

    /// <summary>Why items at these paths can't go together: the last way to start Loadout Bay would; null where one stays.</summary>
    internal static string? WhyLastWay(SetupSnapshot setup, IReadOnlyList<string> paths)
    {
        if (!BayWays.Removing(setup, paths).Refused)
        {
            return null;
        }

        var others = paths.Where(path => !IsBaysTitle(setup, path)).ToList();
        return others.Count == paths.Count || BayWays.Removing(setup, others).Refused ? LastWayOf(setup) : FilesTexts.KeepBaysTitle;
    }

    private static bool IsBaysTitle(SetupSnapshot setup, string path) =>
        setup.Apps.Any(app => app.IsLoadoutBay && path.Equals(app.Path + "/title.cfg", StringComparison.OrdinalIgnoreCase));

    // Why nothing in a folder of a memory card is deleted, by the card's top folder it is or is in.
    private static async Task<string?> OwnedAsync(LoadoutBayClient bay, FolderRead from, FilesContext context, CancellationToken cancellationToken)
    {
        var top = from.Inner.Split('/')[0];
        var browse = top.Length == from.Inner.Length ? from.Browse : await bay.BrowseAsync(from.Place.PathOf(top), cancellationToken).ConfigureAwait(false);
        return NotDeleted(from.Place, context, BayWire.UnescapeName(top), [.. browse.Entries.Select(entry => new DeleteEntry(top + "/" + entry.Wire, entry))]);
    }

    private static string? NotDeleted(Place place, FilesContext context, string topFolder, IReadOnlyList<DeleteEntry> inside)
    {
        var facts = context.Card(place) ?? CardFacts.OfPs2Slot(place.Slot!.Value, context.Setup, new Dictionary<string, IReadOnlyList<string>>(), []);
        var folders = new Dictionary<string, IReadOnlyList<string>>(facts.TopFolders, StringComparer.Ordinal)
        {
            [topFolder] = [.. inside.Where(entry => entry.Inner.Count(c => c == '/') == 1).Select(entry => entry.Listed.Name)],
        };
        return CardRules.NotDeleted(facts with { TopFolders = folders }, topFolder);
    }

    // The table of what is copied first, what may go without a copy, and what stays; then the question.
    private static DeletePlan Asked(DeletePlan plan, PcCopies copies, TransferTime time, FilesLimits limits, Func<string, long?> freeBytes)
    {
        var place = plan.From.Place;
        var files = plan.Items.SelectMany(item => item.Files).ToList();
        var takes = time.Of(plan.Way, plan.Bytes, files.Count);

        // What is or may be a memory card or a save never goes without a copy, nor what goes with it: a name left out may be a card's, too.
        var cards = files.Where(plan.MayBeSaves).ToList();
        var ofOpls = plan.Items.Any(item => item.Inside.Append(item.Entry).Any(entry =>
            (entry.Listed.IsFolder && SavesRule.Holds(place, entry.Inner, [])) || (item.Count.LeftOut > 0 && SavesRule.MayHide(place, entry.Inner, entry.Listed.IsFolder))));
        var saves = cards.Count > 0 || ofOpls;

        // A name left out is no unfinished copy, as far as Loadout knows. One of a card is copied as any: it may be all there is of it.
        var unfinished = !saves && files.Count > 0 && plan.Items.All(item => item.Count.LeftOut == 0) && files.TrueForAll(file => IsPart(file.Listed.Name))
            && AreUnfinished(plan, files, copies);
        var big = plan.Items.SelectMany(item => item.Files.Where(file => file.Listed.Size == uint.MaxValue)).Select(file => FilesTexts.InSelection(plan.From, file.Inner)).ToList();
        var leftOut = plan.Items.Sum(item => item.Count.LeftOut);
        var cant = big.Count > 0 || leftOut > 0;
        var large = IsLarge(plan.Bytes, takes);
        var much = !saves && large;

        // Named where a delete without a copy would be offered but for them; the Apps page names them always.
        IReadOnlyList<string> at = [.. cards.Select(file => SavesRule.NamedBy(place, file.Inner, file.Listed.Size, plan.From.Inner)).Distinct(StringComparer.Ordinal)];
        IReadOnlyList<string> named = [.. at.Select(inner => FilesTexts.InSelection(plan.From, inner))];
        var held = large ? named : [];
        if (cant && !much && !unfinished)
        {
            return plan with { Off = FilesTexts.CantCopyFirst(plan, big, leftOut, cards.Exists(file => file.Listed.Size == uint.MaxValue) ? [] : held, GoesWithoutThem()) };
        }

        // The .bak may be a card where the file it is of isn't, as one of another length put in a card's place.
        if (plan.Items.FirstOrDefault(item => FilesTexts.LosesABak(plan, item) && (plan.MayBeSaves(item.Entry)
            || (item.OlderBak is { } older && SavesRule.MayBeSaves(place, item.Entry.Inner + ".bak", older, plan.SaveFolders)))) is { } losing)
        {
            return plan with { Off = FilesTexts.OlderBakMayHoldSaves(losing) };
        }

        var answers = unfinished || cant ? [DeleteWay.WithoutCopy] : much ? new[] { DeleteWay.CopyFirst, DeleteWay.WithoutCopy } : [DeleteWay.CopyFirst];
        string? folder = null;
        var (note, full) = (string.Empty, false);
        if (answers[0] == DeleteWay.CopyFirst)
        {
            try
            {
                folder = copies.FolderFor(PcCopyKind.Deleted, place, plan.Items[0].Entry.Inner);
            }
            catch (PcCopyException ex)
            {
                return plan with { Refusal = new FilesResult(FilesTexts.NothingDeleted(ex.Message)) };
            }

            files = [.. files.Except(plan.Unread)];
            note = files.Count == 0 ? string.Empty : FilesTexts.DeleteCopiesGoTo(folder, files.Count);
            var need = files.Sum(file => CopyToPc.OnDrive(file.Listed.Size));
            if (freeBytes(folder) is { } free && need > free)
            {
                if (answers.Length == 1)
                {
                    return plan with { Refusal = new FilesResult(FilesTexts.NoRoomForDelete(folder, need, free)) };
                }

                (note, full) = (FilesTexts.NoRoomForCopiesNote(folder, need, free), true);
            }
        }

        var opl = plan.Setup?.HardDiskOplFolder is { } root ? root + "/" : null;
        var oplFolders = plan.Items.Where(item => item.IsFolder && FilesTexts.OplFolder(item, place, opl) is not null).ToHashSet();
        var (own, asking) = FilesTexts.DeleteAsks(plan);

        // What there is to say of an item is on its own line, and those with something come first: a long list counts the rest.
        IReadOnlyList<string> items =
        [
            .. FilesTexts.Listed([.. plan.Unread.Select(file => FilesTexts.CantBeRead(FilesTexts.InSelection(plan.From, file.Inner)))]),
            .. FilesTexts.Listed([.. plan.Items.OrderBy(item => own.ContainsKey(item) ? 0 : 1).Select(item =>
                (oplFolders.Contains(item) ? FilesTexts.OplFolder(item, place, opl)! : FilesTexts.DeletesItem(item)) + (own.TryGetValue(item, out var why) ? " · " + why : string.Empty))]),
            .. FilesTexts.Listed(asking),
        ];
        var choice = answers.Length > 1;
        var lost = plan.Unread.Count > 0 && files.Count == 0;
        var forGood = (!unfinished && answers.Contains(DeleteWay.WithoutCopy)) || plan.Unread.Count > 0;
        var warn = own.Count + asking.Count > 0 || place.Slot is not null || oplFolders.Count > 0 || forGood;
        // The menus Loadout sees are those in the PS2 now.
        var others = StartupMenus.BayWithoutAMenu(plan.Setup, [.. plan.Items.Select(item => place.PathOf(item.Entry.Inner))]) ? FilesTexts.OnlyTheseCards("Loadout Bay") : string.Empty;
        note = note.Length > 0 && others.Length > 0 ? note + " " + others : note + others;
        var body = FilesTexts.DeleteBody(plan, answers, takes, unfinished, big, leftOut, held, limits.AskFrom);
        var kind = warn ? CardQuestionKind.Warn : CardQuestionKind.Question;
        return plan with
        {
            Answers = answers,
            PcFolder = folder,
            SavesToName = large ? [] : named,
            Question = new FileQuestion(FilesTexts.AskDelete(plan.Names, forGood && !choice && (plan.Unread.Count == 0 || lost)), body, kind, true, FilesTexts.DeleteButton(lost ? DeleteWay.WithoutCopy : answers[0]), "Cancel")
            {
                Items = items,
                Note = note,
                NoteWarns = full,
                Destructive = forGood && !choice,
                Choices = choice ? [.. answers.Select(answer => FilesTexts.DeleteChoice(answer, plan, takes))] : [],
                Show = !choice ? null : answer => answers[answer.Choice] == DeleteWay.CopyFirst
                    ? new CardView(items, note, full, !full, FilesTexts.DeleteButton(DeleteWay.CopyFirst), null, body, kind, true)
                    : new CardView(items, others, false, true, FilesTexts.DeleteButton(DeleteWay.WithoutCopy), null, body, kind, true) { Destructive = true },
            },
        };

        bool IsLarge(long bytes, TimeSpan copying) => bytes >= limits.ChoiceFrom || (place.Kind == PlaceKind.Stick && copying >= limits.StickChoiceFrom);

        // Whether the saves can be deleted by themselves, each with its copy, and what is left may then go without one.
        bool GoesWithoutThem()
        {
            if (ofOpls || at.Any(save => plan.LeftOutIn.Any(folder => IsIn(folder, save))))
            {
                return false;
            }

            var rest = files.Where(file => !at.Any(save => IsIn(file.Inner, save))).ToList();
            var bytes = rest.Sum(file => (long)file.Listed.Size);
            return IsLarge(bytes, time.Of(plan.Way, bytes, rest.Count));
        }

        static bool IsIn(string inner, string folder) => inner == folder || inner.StartsWith(folder + "/", StringComparison.Ordinal);
    }

    private static bool IsPart(string name) => name.EndsWith(".part", StringComparison.OrdinalIgnoreCase);

    // Whether each of these .part files is one Loadout was writing when it was cut short, by its records: any other may be a
    // person's own, and so may all where the records can't be read.
    private static bool AreUnfinished(DeletePlan plan, List<DeleteEntry> parts, PcCopies copies)
    {
        try
        {
            var unfinished = copies.Unfinished(plan.From.Place, plan.Setup?.Info.ConsoleKey, plan.From.Mark);
            return parts.TrueForAll(part => unfinished.Has(part.Inner, part.Listed.Size));
        }
        catch (PcCopyException)
        {
            return false;
        }
    }
}

/// <summary>Lists what is in the folders a delete takes, each to its end, off the stick the folder shown was read from.</summary>
internal sealed class DeleteWalk(LoadoutBayClient bay, FolderRead from, CancellationToken cancellationToken)
{
    public List<(string Path, int Entries)> Listed { get; } = [(from.Place.PathOf(from.Inner), from.Browse.Entries.Count + from.Browse.LeftOut)];

    /// <summary>How many names the folders listed so far left out, without the folder shown.</summary>
    public int LeftOut { get; private set; }

    /// <summary>The folders, by their paths in the place, whose listings left names out.</summary>
    public List<string> LeftOutIn { get; } = [];

    /// <summary>True to go on past a folder the device's own error keeps from being listed: it is in <see cref="Unread"/> then, and nothing it holds is found.</summary>
    public bool PastErrors { get; init; }

    /// <summary>For a hard disk's partition: lists each folder by this in place of the walk's own connection, so that one that fails is asked for twice.</summary>
    public BayAgain? Again { get; init; }

    /// <summary>With <see cref="PastErrors"/>, the folders that couldn't be listed, by their paths in the place.</summary>
    public List<string> Unread { get; } = [];

    /// <summary>What the first of them failed with.</summary>
    public LoadoutBayException? Error { get; private set; }

    /// <summary>Hears before each folder it lists how many files it has found so far, for a walk whose job has a line of its own for it.</summary>
    public Action<long>? Found { get; init; }

    /// <summary>Everything in the folder at <paramref name="inner"/> (empty for the whole place), each folder before what it holds. Never a call in a call.</summary>
    public async Task<List<DeleteEntry>> InsideAsync(string inner, int filesBefore = 0, IProgress<CardNews>? progress = null)
    {
        var found = new List<DeleteEntry>();
        var folders = new Queue<string>([inner]);
        var files = filesBefore;
        while (folders.TryDequeue(out var folder))
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(FilesTexts.Counting(FilesTexts.FolderName(from.Place, folder), files));
            Found?.Invoke(files);
            BayBrowse browse;
            try
            {
                var path = from.Place.PathOf(folder);
                browse = await (Again is null ? bay.BrowseAsync(path, cancellationToken) : Again.ReadAsync(fresh => fresh.BrowseAsync(path, cancellationToken))).ConfigureAwait(false);
            }
            catch (LoadoutBayException ex) when (PastErrors && BayAgain.IsDisksError(ex))
            {
                Unread.Add(folder);
                Error ??= ex;
                continue;
            }

            if (PlaceMark.Of(browse.Stick) != from.Mark)
            {
                throw PlaceWatch.AnotherStick();
            }

            Listed.Add((from.Place.PathOf(folder), browse.Entries.Count + browse.LeftOut));
            LeftOut += browse.LeftOut;
            if (browse.LeftOut > 0)
            {
                LeftOutIn.Add(folder);
            }

            foreach (var entry in browse.Entries)
            {
                var at = new DeleteEntry(folder.Length == 0 ? entry.Wire : folder + "/" + entry.Wire, entry);
                found.Add(at);
                if (entry.IsFolder)
                {
                    folders.Enqueue(at.Inner);
                }
                else
                {
                    files++;
                }
            }
        }

        return found;
    }
}
