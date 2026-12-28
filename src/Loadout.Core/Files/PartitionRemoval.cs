using Loadout.Apps;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>
/// What removing a partition would take, or why it isn't offered: <see cref="Off"/>, the line a control that is off says, or
/// <see cref="Refusal"/>, the news as it stands. Else it always has a <see cref="Question"/>.
/// </summary>
public sealed record RemovalPlan(Place Partition)
{
    public string? Off { get; init; }

    /// <summary>With <see cref="Off"/>: whether the read of the setup it was asked with allows the remove, so that read is old (<see cref="FilesResult.SetupOld"/>).</summary>
    public bool OffByNow { get; init; }

    public FilesResult? Refusal { get; init; }

    public FileQuestion? Question { get; init; }

    /// <summary>What each of the question's choices does, in its order (<see cref="FileAnswer.Choice"/>); one for a question without choices.</summary>
    public IReadOnlyList<DeleteWay> Answers { get; init; } = [];

    /// <summary>The folder on this PC the copies go in, as the question names it; null where none are made.</summary>
    public string? PcFolder { get; init; }

    internal SetupSnapshot? Setup { get; init; }

    /// <summary>The partition as it was looked at for the question.</summary>
    internal PartitionLook? Look { get; init; }

    /// <summary>The memory cards in it, as they read for the question.</summary>
    internal RemovalCards Cards { get; init; } = RemovalCards.None;

    /// <summary>What an answer does.</summary>
    public DeleteWay Choice(FileAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        return Answers[answer.Choice];
    }
}

/// <summary>
/// A partition with all that is in it, looked at on one connection: as the disk lists it, whether it opens, Loadout Bay's count of it,
/// and every file and folder by its own folder's listing.
/// </summary>
internal sealed record PartitionLook(BayPartition Listed, bool Opens, BayTreeCount? Count, IReadOnlyList<DeleteEntry> Inside)
{
    /// <summary>The folders whose listings left names out.</summary>
    public IReadOnlyList<string> LeftOutIn { get; init; } = [];

    /// <summary>True when a folder in it has a name left out and holds something, so that what is in there isn't known.</summary>
    public bool HidesAFolder { get; init; }

    /// <summary>
    /// The folders the disk's own error kept from being listed, empty for the top one, the first of them first. With any there is no
    /// <see cref="Count"/>, and <see cref="Inside"/> is what the other folders have.
    /// </summary>
    public IReadOnlyList<string> Unread { get; init; } = [];

    /// <summary>With <see cref="Unread"/>, how many names the other folders' listings left out.</summary>
    public int Unnamed { get; init; }

    /// <summary>With <see cref="Unread"/>, what the first of them failed with.</summary>
    public LoadoutBayException? Error { get; init; }

    public IEnumerable<DeleteEntry> Files => Inside.Where(entry => !entry.Listed.IsFolder);

    /// <summary>The files a copy can take: a listing's size for one of 4 GB or more isn't its size.</summary>
    public IEnumerable<DeleteEntry> Copied => Files.Where(file => !IsBig(file));

    public IEnumerable<DeleteEntry> Big => Files.Where(IsBig);

    public int LeftOut => Count?.LeftOut ?? Unnamed;

    public long CopiedBytes => Copied.Sum(file => (long)file.Listed.Size);

    /// <summary>How many files, items it can't name or files of 4 GB or more are in it that no copy has.</summary>
    public int Lost => Big.Count() + LeftOut;

    /// <summary>
    /// Whether this is what <paramref name="other"/> found: the partition's size and pieces, and in it the same files and folders by name,
    /// size and date, as much that can't be named, and the same folders that can't be listed.
    /// </summary>
    public bool IsAs(PartitionLook other) =>
        (Listed.HoldsFiles, Listed.Megabytes, Listed.Pieces, Opens) == (other.Listed.HoldsFiles, other.Listed.Megabytes, other.Listed.Pieces, other.Opens)
        && (Count?.Files, Count?.Folders, Count?.Bytes, Count?.LeftOut, Count?.BigFiles)
            == (other.Count?.Files, other.Count?.Folders, other.Count?.Bytes, other.Count?.LeftOut, other.Count?.BigFiles)
        && Unnamed == other.Unnamed && Unread.ToHashSet(StringComparer.Ordinal).SetEquals(other.Unread)
        && Inside.Count == other.Inside.Count
        && Inside.Select(What).ToHashSet().SetEquals(other.Inside.Select(What));

    /// <summary>
    /// Looks at a partition, changing nothing; null for one the disk hasn't. What doesn't list to its end throws, never a shorter one, but
    /// with <paramref name="pastErrors"/> for folders the disk's own error keeps from being listed, each time on a new connection
    /// (<see cref="BayAgain"/>): they are <see cref="Unread"/>.
    /// </summary>
    /// <exception cref="PartitionChangedException">Its count and its listings aren't of the same files.</exception>
    public static async Task<PartitionLook?> TakeAsync(
        BayAgain again, Place place, bool pastErrors, IProgress<CardNews>? progress, CancellationToken cancellationToken)
    {
        var listed = (await again.Bay.ListPartitionsAsync(cancellationToken).ConfigureAwait(false)).Partitions.FirstOrDefault(each => each.Name == place.Name);
        if (listed is null)
        {
            return null;
        }

        // A name no path can carry, or another system's partition: nothing in it can be read.
        if (!listed.HoldsFiles || !BayWire.IsPath(place.Root) || !(await again.Bay.GetPlaceSpaceAsync(place.Root, cancellationToken).ConfigureAwait(false)).Opens)
        {
            return new PartitionLook(listed, false, null, []);
        }

        progress?.Report(FilesTexts.Counting(place.InWords, 0));
        var free = new BayVerdict(BayPathClass.Free, string.Empty);
        var walk = new DeleteWalk(again.Bay, new FolderRead(place, string.Empty, new BayBrowse([], 0, free, free), PlaceMark.None), cancellationToken)
        {
            PastErrors = pastErrors,
            Again = again,
        };
        var inside = await walk.InsideAsync(string.Empty, 0, progress).ConfigureAwait(false);
        if (walk.Unread.Count > 0)
        {
            return new PartitionLook(listed, true, null, inside) { LeftOutIn = walk.LeftOutIn, Unread = walk.Unread, Unnamed = walk.LeftOut, Error = walk.Error };
        }

        // After the listings, as its error names no folder. One where each folder lists is a failure: nothing could be named.
        var count = await again.ReadAsync(bay => bay.CountTreeAsync(place.Root, null, cancellationToken)).ConfigureAwait(false);
        var look = new PartitionLook(listed, true, count, inside)
        {
            LeftOutIn = walk.LeftOutIn,
            HidesAFolder = count.LeftOut > walk.LeftOut,
        };
        return (count.Files, count.Folders) != (look.Files.Count(), look.Inside.Count - look.Files.Count()) || count.LeftOut < walk.LeftOut
            || (!look.Big.Any() && count.Bytes != look.CopiedBytes) ? throw new PartitionChangedException() : look;
    }

    private static bool IsBig(DeleteEntry file) => file.Listed.Size == uint.MaxValue;

    internal static (string, bool, uint, DateTime?) What(DeleteEntry entry) => (entry.Inner, entry.Listed.IsFolder, entry.Listed.Size, entry.Listed.Modified);
}

/// <summary>
/// What is or may be a memory card or a save in a partition (<see cref="SavesRule.MayBeSaves"/>), as it reads for the question: <paramref name="All"/> of
/// it; the <paramref name="Damaged"/>, which the disk's own error keeps from being read to their end; and the
/// <paramref name="Big"/>, of 4 GB or more.
/// </summary>
internal sealed record RemovalCards(IReadOnlyList<DeleteEntry> All, IReadOnlyList<DeleteEntry> Damaged, IReadOnlyList<DeleteEntry> Big)
{
    public static RemovalCards None { get; } = new([], [], []);

    /// <summary>How many of <see cref="All"/> are OPL's memory cards by their names.</summary>
    public int Named { get; init; }

    /// <summary>The other files a copy asked for before couldn't read (<see cref="RemovalAgain"/>), and which failed again for the question.</summary>
    public IReadOnlyList<DeleteEntry> Others { get; init; } = [];

    /// <summary>What a question names of those of <see cref="All"/> that aren't OPL's memory cards, nor in its own <c>VMC</c> folder: they only may hold saves.</summary>
    public IReadOnlyList<string> Elsewhere { get; init; } = [];

    /// <summary>True when some of <see cref="All"/> are OPL's memory cards, or in its own <c>VMC</c> folder.</summary>
    public bool HasOpls { get; init; }

    /// <summary>True when a <c>VMC</c> folder's listing left a name out, which may be a card's.</summary>
    public bool Unnamed { get; init; }

    /// <summary>True when a <c>VMC</c> folder, or anything of <see cref="All"/>, is in sight in a partition with a folder that can't be listed.</summary>
    public bool BesideUnread { get; init; }

    /// <summary>The title of a game by its disc's ID, null where it isn't known.</summary>
    public Func<DiscId, string?> TitleOf { get; init; } = _ => null;

    /// <summary>Those no copy is expected to have.</summary>
    public IEnumerable<DeleteEntry> Lost => All.Where(card => Damaged.Contains(card) || Big.Contains(card));

    public IEnumerable<DeleteEntry> Whole => All.Except(Lost);

    /// <summary>True when saves go that no copy has, or may, or another file that can't be read.</summary>
    public bool ForGood => Damaged.Count + Big.Count + Others.Count > 0 || Unnamed || BesideUnread;

    /// <summary>Whether a file is a memory card's by its name.</summary>
    public static bool IsCard(DeleteEntry file) => file.Listed.Name.EndsWith(".bin", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether the question names a file as one that can't be read: it alone may go without a copy, where it fails once more.</summary>
    public bool IsNamed(DeleteEntry file) => Damaged.Contains(file) || Others.Contains(file);

    /// <summary>A card by its game where its file's name tells that, and its path: "Bionicle (VMC\SLUS_208.18_0.bin)".</summary>
    public string NameOf(DeleteEntry card)
    {
        var path = FilesTexts.PathIn(card.Inner);
        var file = BayWire.NameText(card.Listed.Name);
        if (!file.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        var name = CardNames.OplCard(file[..^4], [], TitleOf).Name;
        return name == BayWire.NameText(file[..^4]) ? path : name + " (" + path + ")";
    }
}

/// <summary>What the partition holds isn't what was counted or copied.</summary>
internal sealed class PartitionChangedException : Exception;

/// <summary>Remove partition…: a partition with everything in it.</summary>
public static class PartitionRemoval
{
    // The menu items a question names before it counts the rest.
    private const int LinesNamed = 3;

    private static readonly string[] Cards = ["mc0:/", "mc1:/"];

    /// <summary>
    /// Why a partition can't be removed, the line a control that is off says: Loadout Bay's own reason, with what to do about it, else that a launcher starts the
    /// program in its header, of which Loadout Bay's guard knows nothing, while where Loadout Bay itself was started from isn't known, else
    /// that the last way to start Loadout Bay would go with it (<see cref="BayWays.Removing"/>). Null when it can. <paramref name="disk"/> is the hard
    /// disk's list, null where it isn't at hand: by it a setting of OPL's that can't be read is told apart (<see cref="OplHold.Unread"/>).
    /// </summary>
    public static string? Off(BayPartition partition, SetupSnapshot setup, BayPartitions? disk = null)
    {
        ArgumentNullException.ThrowIfNull(partition);
        ArgumentNullException.ThrowIfNull(setup);
        return KeptBy(partition, setup, disk) ?? LastWayOf(Place.OfPartition(partition)!, setup);
    }

    /// <summary>The first of <see cref="Off"/>'s reasons: all but the last way to start Loadout Bay. Null for none; the partition then has a <see cref="Place"/>.</summary>
    internal static string? KeptBy(BayPartition partition, SetupSnapshot setup, BayPartitions? disk) =>
        !partition.MayRemove || Place.OfPartition(partition) is null ? partition.Reason.Length > 0 ? Kept(partition.Reason, setup, disk) : FilesTexts.BayKeepsIt
        : OplWaits(partition.Name, setup, disk) is { } waits ? waits
        : string.IsNullOrEmpty(setup.Info.BayPath) && MenuTargets.StartsHeader(setup, partition.Name) ? FilesTexts.WhyKept(FilesTexts.MayRunFromIt)
        : null;

    /// <summary>
    /// The last of <see cref="Off"/>'s reasons: that the last way to start Loadout Bay would go with a partition; null where it wouldn't.
    /// <paramref name="files"/>, a start-up menu's new content by path, are written before the partition goes (<see cref="BayWays.Removing"/>).
    /// </summary>
    internal static string? LastWayOf(Place place, SetupSnapshot setup, IReadOnlyDictionary<string, byte[]?>? files = null) =>
        BayWays.Removing(setup, [place.Root], files) is { Refused: true } last ? LastWay(place, setup, last) : null;

    // Why a partition of OPL's stays until its last change is cleared up, or until it is known which one OPL uses: Loadout Bay would refuse it
    // only after the copy to this PC. Null for any other partition, and where nothing waits.
    private static string? OplWaits(string partition, SetupSnapshot setup, BayPartitions? disk)
    {
        var info = setup.Info;
        var move = info.OplMove;
        var isOpls = partition == move?.From || partition == move?.To || partition == info.OplWhole || info.OplLeft.Any(left => left.Name == partition);
        return isOpls && move?.Now is OplMoveNow.Stopped or OplMoveNow.Switched ? FilesTexts.OplCutShort
            : !isOpls && FilesTexts.OplNumber(partition) == 0 && partition != OplHold.NoteOf(info.ConsoleKey) ? null
            : NotKnown(setup, disk);
    }

    // Why it isn't known which partition OPL uses; null where it is.
    private static string? NotKnown(SetupSnapshot setup, BayPartitions? disk) =>
        setup.Info.OplSetting == OplSetting.Lost ? FilesTexts.OplChooseFirst : OplMovePlans.Unsure(setup, disk);

    // Loadout Bay gives one reason for a launcher's file and for OPL's setting: where it is the setting, the same is said of it as elsewhere.
    private static string Kept(string reason, SetupSnapshot setup, BayPartitions? disk) =>
        reason == FilesTexts.NeedsNotRead && NotKnown(setup, disk) is { } unsure ? unsure : FilesTexts.WhyKept(reason);

    /// <summary>Whether a launcher starts something from a partition, as far as the read of the setup knows: without it that read is old.</summary>
    internal static bool IsStartedFrom(SetupSnapshot setup, Place place) => MenuTargets.ItemsStartingFrom(setup, place.Name).Count > 0
        || setup.Info.LaunchPaths.Any(path => MenuTargets.IsAtOrUnder(path, place.Root, anyCase: true));

    // Why the last way to start Loadout Bay goes with a partition, with what helps: not to add an item where one is there already.
    private static string LastWay(Place place, SetupSnapshot setup, BayErase last)
    {
        // With only one of the two cards in, Loadout knows what starts.
        if (setup.Info.Launchers.Select(launcher => LauncherConfigs.LauncherName(launcher.Kind, launcher.ConfigPath)).OfType<string>().FirstOrDefault(each => OplStarts.OnTwoCards(setup, each)) is { } twice
            && Cards.Any(card => BayWays.Sure(BayWays.Without(setup, [card, place.Root]))))
        {
            return FilesTexts.OnBothCards(twice);
        }

        // Past 128 GiB nobody knows whether a button of PS2BBL's own would start the Loadout Bay there, once OPL left a partition within.
        return last.Chained is { } launcher ? FilesTexts.Ps2bblStartsFromIt(launcher, setup.Info.OplLeft.Count == 0 || !setup.Info.EndsPastOld(setup.Info.OplPartition))
            : OldStarts.KeepsBay(setup) ?? FilesTexts.LastWayPartition(place.InWords);
    }

    /// <summary>
    /// What stops working with a partition, a line each: for the one OPL left last, first that OPL can't be switched back to it; then, at
    /// most three and how many more, the menu items and buttons that start a program from it (<see cref="MenuTargets.ItemsStartingFrom"/>),
    /// and what Loadout Bay found a launcher to start that no menu shown has.
    /// </summary>
    public static IReadOnlyList<string> Lines(BayPartition partition, FilesContext context)
    {
        ArgumentNullException.ThrowIfNull(partition);
        ArgumentNullException.ThrowIfNull(context);
        if (Place.OfPartition(partition) is not { } place)
        {
            return [];
        }

        var starts = MenuTargets.StartsFrom(context.Setup, partition.Name);
        var shown = starts.SelectMany(start => start.Values).Select(value => MenuTargets.HardDiskPath(MenuTargets.WithoutRunKelf(value))).OfType<string>().ToList();
        var others = context.Setup.Info.LaunchPaths
            .Where(path => MenuTargets.IsAtOrUnder(path, place.Root, anyCase: true) && !shown.Exists(value => MenuTargets.IsAtOrUnder(value, path, anyCase: true)))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        List<string> lines =
        [
            .. starts.Select(start => FilesTexts.StopsWorking(start.Launcher + "'s " + BayWire.NameText(start.Item), place.InWords, start.Only)),
            .. others.Select(path => FilesTexts.LauncherStarts(Place.Named(path) ?? path, place.InWords)),
        ];
        return [.. LeftLast(context.Setup.Info, partition.Name), .. lines.Take(LinesNamed), .. lines.Count <= LinesNamed ? [] : new[] { FilesTexts.AndMore(lines.Count - LinesNamed) }];
    }

    /// <summary>The line of the partition OPL left last, of those that are on the disk; none for another.</summary>
    internal static IReadOnlyList<string> LeftLast(BayConsoleInfo info, string partition)
    {
        // A record that a later Loadout wrote tells this one nothing, its partitions neither.
        if (info.OplMove is not { Now: not OplMoveNow.Unknown } move || partition == info.OplPartition)
        {
            return [];
        }

        // OPL went back to its old partition by itself: the one it had moved to is offered to switch to, and holds what was saved since.
        if (partition == info.OplWhole)
        {
            return [FilesTexts.NoSwitchToKept(BayWire.NameText(partition))];
        }

        var last = info.OplLeft.TakeWhile(left => left.Name != partition).ToList();
        if (last.Count == info.OplLeft.Count || last.Exists(left => left.Name != info.OplPartition && info.OplAt.Any(at => at.Name == left.Name)))
        {
            return [];
        }

        if (move.NewOne == OplNewPartition.Kept && move.To == partition)
        {
            return [FilesTexts.NoSwitchToKept(BayWire.NameText(partition))];
        }

        var next = last.Count > 0 ? last[^1].Name : move.End == OplMoveEnd.Done ? move.To : move.From;
        return [FilesTexts.NoSwitchBack(BayWire.NameText(partition), BayWire.NameText(next))];
    }

    /// <summary>
    /// Looks at what removing a partition would take, changing nothing: it is listed again, opened, counted, and every folder in it
    /// listed to its end; what is or may be a memory card or a save in it (<see cref="SavesRule.MayBeSaves"/>) is read to its end. The question offers a copy of its files
    /// on this PC first, or none; a partition with such files that read whole is always copied first. Where a card can't be read or is of 4 GB
    /// or more, a name is left out of a <c>VMC</c> folder, or one lies beside a folder that can't be listed, the question is whether to
    /// remove it for good, and names each card that is lost (Delete… still takes no saves without a
    /// copy). <paramref name="before"/> is what an earlier remove's copy couldn't read: those files are read again too, and named where
    /// they fail again. What else no copy can take, a file of 4 GB or more and a name Loadout Bay can't use, is named in the question
    /// whatever is chosen, as is the program in its own header, where a menu item starts one. One that doesn't open has nothing to tell
    /// and no copy. A cancel, a failed read and too little room on this PC are refusals. The connection isn't needed after it.
    /// <para>
    /// A folder the disk's own error keeps from being listed is a refusal too, with the look it was found in; only where
    /// <paramref name="seen"/>, such a look on an earlier connection, found the very same is the partition offered, without a copy
    /// unless a <c>VMC</c> folder, or what may hold saves, is in sight. One that doesn't open any more after such a look is a refusal: what was seen in it
    /// would go untold.
    /// </para>
    /// </summary>
    internal static async Task<RemovalPlan> PlanAsync(
        BayAgain again, Place partition, FilesContext context, PcCopies copies, TransferTime time, Func<DiscId, string?> titleOf, TimeProvider clock,
        IProgress<CardNews>? progress, CancellationToken cancellationToken, Func<string, long?>? freeBytes = null, PartitionLook? seen = null,
        RemovalAgain? before = null)
    {
        ArgumentNullException.ThrowIfNull(again);
        ArgumentNullException.ThrowIfNull(partition);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(copies);
        ArgumentNullException.ThrowIfNull(time);
        if (partition.Kind != PlaceKind.Partition)
        {
            throw new ArgumentException("Only a partition is removed.", nameof(partition));
        }

        var plan = new RemovalPlan(partition) { Setup = context.Setup };
        var name = partition.InWords;
        try
        {
            // Off before anything is counted: that may take a while.
            progress?.Report(FilesTexts.Counting(name, 0));
            var listed = (await again.Bay.ListPartitionsAsync(cancellationToken).ConfigureAwait(false)).Partitions.FirstOrDefault(each => each.Name == partition.Name);

            // By the PS2 as it is now, as a delete is judged: the page's read may still know a way that is gone.
            var setup = await BayFilesNow.AskAsync(again.Bay, context.Setup, [partition.Root], cancellationToken).ConfigureAwait(false);
            if (listed is not null && Off(listed, setup) is { } off)
            {
                return plan with { Setup = setup, Off = off, OffByNow = Off(listed, context.Setup) is null };
            }

            // Since the page's read OPL may have left it: then it goes another way (OldOplRemoval).
            if (listed is not null && OldOplRemoval.IsOld(partition.Name, setup.Info))
            {
                return plan with { Setup = setup, Refusal = new FilesResult(FilesTexts.OplChanged) { ReadAgain = true, SetupOld = true } };
            }

            return await LookAsync(again, plan with { Setup = setup }, context with { Setup = setup }, copies, time, titleOf, clock, progress, freeBytes, seen, before, null, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return plan with { Refusal = new FilesResult(FilesTexts.RemoveStoppedBefore) };
        }
        catch (WayNotSeenException ex)
        {
            return plan with { Refusal = new FilesResult(FilesTexts.NothingRemoved(ex.Message)) };
        }
        catch (PartitionChangedException)
        {
            return plan with { Refusal = new FilesResult(FilesTexts.PartitionChanged(name, copied: false)) { ReadAgain = true } };
        }
        catch (LoadoutBayException ex)
        {
            return plan with { Refusal = new FilesResult(FilesTexts.PartitionNotCounted(name, ex.Message)) { ReadAgain = true } };
        }
    }

    /// <summary>
    /// The look of <see cref="PlanAsync"/> at a partition that may go, and its question, in <paramref name="old"/>'s words where OPL left it. Its
    /// failures aren't caught here.
    /// </summary>
    internal static async Task<RemovalPlan> LookAsync(
        BayAgain again, RemovalPlan plan, FilesContext context, PcCopies copies, TransferTime time, Func<DiscId, string?> titleOf, TimeProvider clock,
        IProgress<CardNews>? progress, Func<string, long?>? freeBytes, PartitionLook? seen, RemovalAgain? before, Func<PartitionLook, RemovalCards, OldOplWords>? old,
        CancellationToken cancellationToken)
    {
        var (partition, name) = (plan.Partition, plan.Partition.InWords);
        if (await PartitionLook.TakeAsync(again, partition, pastErrors: true, progress, cancellationToken).ConfigureAwait(false) is not { } look)
        {
            return plan with { Refusal = new FilesResult(FilesTexts.PartitionGone(name)) { ReadAgain = true, DiskChanged = true } };
        }

        if (OplLost.Off(partition, string.Empty, look.Inside.Where(entry => !entry.Inner.Contains('/', StringComparison.Ordinal)).Select(entry => entry.Listed), context.Setup) is { } opls)
        {
            return plan with { Look = look, Off = opls };
        }

        if ((look.Opens ? look.Error : seen?.Error) is { } error && seen?.IsAs(look) != true)
        {
            return plan with { Look = look, Refusal = new FilesResult(FilesTexts.PartitionNotCounted(name, error.Message)) { ReadAgain = true } };
        }

        var failed = before is not null && before.Partition == partition && before.ConsoleKey == context.Setup.Info.ConsoleKey ? before.Files : [];
        var cards = await CardsAsync(again, partition, look, failed, titleOf, time, progress, clock, cancellationToken).ConfigureAwait(false);
        return Asked(plan with { Look = look, Cards = cards }, context, copies, time, freeBytes ?? CopyToPc.FreeBytes, old?.Invoke(look, cards));
    }

    // Reads every file that is or may be a memory card or a save to its end, but one of 4 GB or more, and the files that failed at a copy before while
    // they are listed as they were then, keeping nothing: those the disk's own error stops
    // twice, the second time on a new connection, are damaged. Anything else that ends a read throws.
    private static async Task<RemovalCards> CardsAsync(
        BayAgain again, Place place, PartitionLook look, IReadOnlyList<DeleteEntry> failed, Func<DiscId, string?> titleOf, TransferTime time, IProgress<CardNews>? progress, TimeProvider clock, CancellationToken cancellationToken)
    {
        var saveFolders = SavesRule.SaveFolders(look.Files.Select(file => file.Inner));
        var all = look.Files.Where(file => SavesRule.MayBeSaves(place, file.Inner, file.Listed.Size, saveFolders)).ToList();

        // Any file in OPL's own VMC folder is told as OPL's, as a delete of that folder takes it.
        var folders = look.Inside.Where(entry => entry.Listed.IsFolder && SavesRule.Holds(place, entry.Inner, [])).Select(folder => folder.Inner + "/").ToList();
        var elsewhere = all.Where(file => !SavesRule.Holds(place, file.Inner, null) && !folders.Exists(folder => file.Inner.StartsWith(folder, StringComparison.Ordinal))).ToList();
        var then = failed.Select(PartitionLook.What).ToHashSet();
        List<DeleteEntry> read = [.. all.Intersect(look.Copied), .. look.Copied.Where(file => then.Contains(PartitionLook.What(file))).Except(all)];
        var damaged = new List<DeleteEntry>();
        if (read.Count > 0)
        {
            var meter = new CopyMeter(
                all.Count > 0 ? FilesTexts.ReadingCards(place.InWords) : FilesTexts.ReadingFilesAgain(place.InWords), time, TransferWay.FromHardDisk, read.Count, read.Sum(card => (long)card.Listed.Size),
                progress ?? new Progress<CardNews>(), clock, all.Count > 0 ? FilesTexts.ReadingCardsRail : FilesTexts.ReadingFilesRail);
            meter.Begin();
            var (behind, bytes) = (0, 0L);
            foreach (var card in read)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    await again.ReadAsync(async bay =>
                    {
                        await bay.ReadPathToAsync(
                            place.PathOf(card.Inner), card.Listed.Size, Stream.Null, new CardBytes(reached => meter.Tell(behind, bytes + reached)), cancellationToken,
                            BayWaits.BadSector).ConfigureAwait(false);
                        return true;
                    }).ConfigureAwait(false);
                }
                catch (LoadoutBayException ex) when (BayAgain.IsDisksError(ex))
                {
                    damaged.Add(card);
                }

                bytes += card.Listed.Size;
                meter.Tell(++behind, bytes);
            }
        }

        return new RemovalCards(all, [.. damaged.Intersect(all)], [.. all.Intersect(look.Big)])
        {
            Others = [.. damaged.Except(all)],
            Elsewhere = [.. elsewhere.Select(file => FilesTexts.PathIn(SavesRule.NamedBy(place, file.Inner, file.Listed.Size, string.Empty))).Distinct(StringComparer.Ordinal)],
            HasOpls = elsewhere.Count < all.Count,
            Named = all.Count(card => SavesRule.Holds(place, card.Inner, null)),
            Unnamed = look.LeftOutIn.Any(folder => SavesRule.MayHide(place, folder, isFolder: true)),
            BesideUnread = look.Unread.Count > 0 && (all.Count > 0 || look.Inside.Any(entry => SavesRule.MayHide(place, entry.Inner, entry.Listed.IsFolder))),
            TitleOf = titleOf,
        };
    }

    private static RemovalPlan Asked(RemovalPlan plan, FilesContext context, PcCopies copies, TransferTime time, Func<string, long?> freeBytes, OldOplWords? old)
    {
        var (place, look, cards) = (plan.Partition, plan.Look!, plan.Cards);
        var name = place.InWords;
        var size = (long)look.Listed.Megabytes << 20;
        var last = LeftLast(context.Setup.Info, look.Listed.Name);
        var lines = old is null ? Lines(look.Listed, context) : [.. last, .. old.Lines];

        // With no start-up menu in sight nothing told that a program in it is used, and the memory card with the menu may be out.
        var also = old?.Note ?? (!StartupMenus.AnyInSight(context.Setup) && look.Files.Any(file => file.Inner.EndsWith("ELF", StringComparison.OrdinalIgnoreCase)) ? FilesTexts.OnlyTheseCards(name) : string.Empty);
        var header = MenuTargets.StartsHeader(context.Setup, look.Listed.Name) ? FilesTexts.HeaderIsLost(name) : string.Empty;
        if (look.Unread.Count > 0 && !cards.ForGood)
        {
            return plan with
            {
                Answers = [DeleteWay.WithoutCopy],
                Question = Question(
                    FilesTexts.AskRemoveUnread(name),
                    FilesTexts.RemoveUnlistedBody(
                        name, FilesTexts.PathIn(look.Unread[0]), look.Unread.Count, look.Files.Count(), look.Files.Sum(file => (long)file.Listed.Size), look.LeftOut, look.Copied.Any(), header, size),
                    DeleteWay.WithoutCopy) with { Items = lines, Note = also },
            };
        }

        if (!look.Opens)
        {
            return plan with
            {
                Answers = [DeleteWay.WithoutCopy],
                Question = Question(FilesTexts.AskRemoveUnread(name), FilesTexts.RemoveUnreadBody(size, header), DeleteWay.WithoutCopy) with { Items = lines, Note = also },
            };
        }

        // What a copy is expected to have, and what no choice leaves out of it: the cards.
        var toCopy = look.Copied.Except(cards.Damaged).Except(cards.Others).ToList();
        var (files, copied, bytes) = (look.Files.Count(), toCopy.Count, toCopy.Sum(file => (long)file.Listed.Size));
        var takes = time.Of(TransferWay.FromHardDisk, bytes, copied);
        var saves = cards.All.Count > 0;
        IReadOnlyList<DeleteWay> answers = copied == 0 ? [DeleteWay.WithoutCopy]
            : cards.ForGood ? cards.Whole.Any() ? [DeleteWay.CopyFirst] : [DeleteWay.CopyFirst, DeleteWay.WithoutCopy]
            : saves ? [DeleteWay.CopyFirst] : [DeleteWay.CopyFirst, DeleteWay.WithoutCopy];
        var others = look.Big.Except(cards.Big).Select(file => FilesTexts.PathIn(file.Inner)).ToList();
        var lost = others.Count + look.LeftOut == 0 ? string.Empty : FilesTexts.LostWithPartition(others, look.LeftOut);
        var held = FilesTexts.Text(cards.HasOpls ? FilesTexts.SavesInPartition(cards.Named) : string.Empty, cards.Elsewhere.Count == 0 ? string.Empty : FilesTexts.MayHoldSaves(cards.Elsewhere));
        string body;
        if (cards.ForGood)
        {
            var unnamed = FilesTexts.UnnamedMayBeCards(cards.Unnamed, look.HidesAFolder || (look.Unread.Count > 0 && look.LeftOut > 0));
            lines =
            [
                .. cards.Lost.Select(card => FilesTexts.LostCard(cards.NameOf(card), cards.Big.Contains(card))),
                .. cards.Others.Select(file => FilesTexts.LostCard(FilesTexts.PathIn(file.Inner), big: false)),
                .. lines,
            ];
            body = FilesTexts.RemoveForGoodBody(
                name, files, look.Count?.Bytes ?? look.Files.Sum(file => (long)file.Listed.Size), size, look.Unread.Count > 0,
                cards.Damaged.Count + cards.Others.Count + look.Unread.Count > 0,
                look.Unread.Count == 0 ? string.Empty : FilesTexts.UnreadBesideCards(name, FilesTexts.PathIn(look.Unread[0]), look.Unread.Count),
                cards.Lost.Any() ? FilesTexts.CardsLost(cards.Lost.Count(), cards.All.Count, cards.Named == cards.All.Count, cards.Elsewhere.Count == 0) : held,
                cards.Others.Count == 0 ? string.Empty : FilesTexts.FilesLost(cards.Others.Count, cards.Lost.Any()),
                lost,
                unnamed.Length > 0 ? unnamed : FilesTexts.UnlistedMayBeSaves(look.LeftOut),
                answers is [DeleteWay.CopyFirst] ? FilesTexts.OthersCopiedFirst(copied, files, takes) : string.Empty,
                header);
        }
        else if (old is not null)
        {
            // Its box says itself that OPL can't be switched back, and names no memory card.
            lines = old.Lines;
            body = FilesTexts.Text(
                old.Body, answers is [DeleteWay.CopyFirst] ? FilesTexts.EverythingCopiedFirst(takes) : string.Empty, FilesTexts.Text(lost, FilesTexts.UnlistedMayBeSaves(look.LeftOut)), header,
                look.HidesAFolder ? FilesTexts.FolderNotLookedInto : string.Empty, CardTexts.LeavePs2On);
        }
        else
        {
            body = FilesTexts.RemovePartitionBody(
                name, files, look.Count!.Bytes, size,
                files == 0 && look.Inside.Count > 0 && header.Length == 0 ? "Only empty folders are in it." : string.Empty,
                held,
                answers is [DeleteWay.CopyFirst] ? FilesTexts.CopiedFirst(copied, takes) : string.Empty,
                FilesTexts.Text(lost, FilesTexts.UnlistedMayBeSaves(look.LeftOut)),
                header,
                look.HidesAFolder ? FilesTexts.FolderNotLookedInto : string.Empty);
        }

        var (folder, note, full) = ((string?)null, string.Empty, false);
        if (answers[0] == DeleteWay.CopyFirst || cards.Damaged.Count + cards.Others.Count > 0)
        {
            try
            {
                folder = copies.FolderForPlace(PcCopyKind.Deleted, place);
            }
            catch (PcCopyException ex)
            {
                return plan with { Refusal = new FilesResult(FilesTexts.NothingRemoved(ex.Message)) };
            }

            // What couldn't be read is tried once more, so its room is needed too, a card's whatever is chosen (ToCopy).
            var (need, always) = (OnDrive(look.Copied), OnDrive(ToCopy(look, cards, answers[^1], answers.Count == 1)));
            if (freeBytes(folder) is { } free && need > free)
            {
                if (always > free)
                {
                    return plan with
                    {
                        Refusal = new FilesResult(answers is [DeleteWay.CopyFirst] ? FilesTexts.NoRoomForRemove(folder, always, free) : FilesTexts.NoRoomToTryAgain(folder, always, free)),
                    };
                }

                (note, full) = (FilesTexts.NoRoomForCopiesNote(folder, need, free), true);
            }
            else
            {
                note = FilesTexts.DeleteCopiesGoTo(folder, copied);
            }

            if (answers[0] != DeleteWay.CopyFirst)
            {
                // Nothing is expected to be copied.
                (folder, note, full) = (null, string.Empty, false);
            }
        }

        var empty = look.Inside.Count + look.LeftOut == 0;
        var title = cards.ForGood ? FilesTexts.AskRemoveForGood(name, 0)
            : copied == 0 && (look.Lost > 0 || header.Length > 0) ? FilesTexts.AskRemoveForGood(name, files)
            : old?.Title ?? FilesTexts.AskRemovePartition(name, files, empty);
        string Button(DeleteWay way) => old is not null && !cards.ForGood && way == DeleteWay.CopyFirst ? FilesTexts.RemoveOldButton : FilesTexts.RemoveButton(cards.ForGood ? DeleteWay.WithoutCopy : way);
        note = FilesTexts.Text(note, also);
        var question = Question(title, body, answers[0]) with
        {
            Confirm = Button(files + look.LeftOut == 0 && header.Length == 0 ? DeleteWay.CopyFirst : answers[0]),
            Items = lines,
            Note = note,
            NoteWarns = full,
        };
        question = cards.ForGood ? question with { Confirm = Button(answers[0]) } : question;
        return plan with
        {
            Answers = answers,
            PcFolder = folder,
            Question = answers.Count == 1 ? question : question with
            {
                Choices = [.. answers.Select(way => FilesTexts.RemoveChoice(way, files, copied, bytes, takes))],
                Show = answer => answers[answer.Choice] == DeleteWay.CopyFirst
                    ? new CardView(lines, note, full, !full, Button(DeleteWay.CopyFirst), null, body, CardQuestionKind.Warn, true) { Destructive = true }
                    : new CardView(lines, also, false, true, Button(DeleteWay.WithoutCopy), null, body, CardQuestionKind.Warn, true) { Destructive = true },
            },
        };

        static long OnDrive(IEnumerable<DeleteEntry> entries) => entries.Sum(file => CopyToPc.OnDrive(file.Listed.Size));
    }

    /// <summary>
    /// What a remove copies, or tries to: with a copy all a copy can take; without one the memory cards that couldn't be read, and where
    /// the question gave no choice (<paramref name="only"/>) the other files that couldn't be, too.
    /// </summary>
    internal static IEnumerable<DeleteEntry> ToCopy(PartitionLook look, RemovalCards cards, DeleteWay way, bool only) =>
        way == DeleteWay.CopyFirst ? look.Copied : only ? cards.Damaged.Concat(cards.Others) : cards.Damaged;

    private static FileQuestion Question(string title, string body, DeleteWay way) =>
        new(title, body, CardQuestionKind.Warn, true, FilesTexts.RemoveButton(way), "Cancel") { Destructive = true };

    private sealed class CardBytes(Action<long> tell) : IProgress<long>
    {
        public void Report(long value) => tell(value);
    }
}
