using Loadout.Apps;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;
using Loadout.Updates;

namespace Loadout.Files;

/// <summary>
/// The change of OPL's partition as the question put it: from which partition to which, the hard disk, and what is in OPL's
/// partition as it was counted. The start of the move holds the PS2 against them.
/// </summary>
public sealed record OplMovePlan(string From, string To, BayPartitions Disk, BayTreeCount Inside)
{
    /// <summary>Why there is nothing to ask, told in the page's status; null with a question.</summary>
    public FilesResult? Refusal { get; init; }

    /// <summary>The question, whose picker has <see cref="Sizes"/>; null with a refusal.</summary>
    public FileQuestion? Question { get; init; }

    /// <summary>The sizes offered in MB, smallest first.</summary>
    public IReadOnlyList<int> Sizes { get; init; } = [];

    /// <summary>What becomes of the start-up menus.</summary>
    public OplMenuPlan Menus { get; init; } = OplMenuPlan.None;

    /// <summary>Whether Loadout Bay was started from a partition OPL has left by then, so that it starts again from the new one.</summary>
    public bool RestartsBay { get; init; }

    /// <summary>The version Loadout Bay is saved as in the new partition, while it runs from memory for want of room; null otherwise.</summary>
    public string? UpdatesBayTo { get; init; }

    /// <summary>The partitions OPL left before that are still on the hard disk.</summary>
    public IReadOnlyList<OplLeft> Lefts { get; init; } = [];

    /// <summary>The PS2 as it was when the question was made: the run holds the PS2 against it. Null only for a refusal.</summary>
    internal SetupSnapshot? Setup { get; init; }

    /// <summary>The size an answer to the question picked, in MB: the only one where there was nothing to pick.</summary>
    public int SizeOf(FileAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        return Sizes[Question?.Picker is null ? 0 : answer.Option];
    }

    /// <summary>The same for a try again.</summary>
    internal OplSizeAsked AskedOf(FileAnswer answer) => new(SizeOf(answer), SizeOf(answer) > OplSizes.SizeOf(Disk, From));
}

/// <summary>The size a change was asked for that Loadout refused before it began, and whether that was a bigger one: for its "Try again…".</summary>
public sealed record OplSizeAsked(int Megabytes, bool Bigger)
{
    /// <summary>Whether a partition of this size is what was asked for already.</summary>
    internal bool IsDone(int megabytes) => Bigger ? megabytes >= Megabytes : megabytes <= Megabytes;
}

/// <summary>Finds what becomes of the start-up menus when OPL goes from one partition to another.</summary>
public delegate Task<OplMenuPlan> OplMenuLook(LoadoutBayClient bay, SetupSnapshot setup, string from, string to, CancellationToken cancellationToken);

/// <summary>Whether OPL's partition can be changed, and the question.</summary>
public static class OplMovePlans
{
    /// <summary>
    /// The start-up menus for the question: all that the run may change, with what starts from a partition OPL left before too
    /// (<see cref="OplMenus.PlanBeforeMoveAsync"/>).
    /// </summary>
    public static OplMenuLook LookAtMenus { get; } = (bay, setup, from, to, cancellationToken) =>
        OplMenus.PlanBeforeMoveAsync(bay, setup, [from, .. setup.Info.OplLeft.Select(left => left.Name).Where(name => name != from)], to, cancellationToken);

    // The bytes a memory card takes in OPL's partition: 8 MB and its own record.
    private const long CardBytes = (8L << 20) + OplSizes.Zone;

    /// <summary>
    /// The line a control for the change shows while it is off, the first that holds; null when it is on. <paramref name="disk"/> is
    /// the page's read, null without one: with <paramref name="mustRepair"/> because the hard disk's list isn't whole.
    /// <paramref name="busy"/> is any job of Loadout's; <paramref name="unread"/>, that OPL's partition didn't open or couldn't be
    /// counted; <paramref name="waits"/>, that a change in it that didn't finish waits for an answer on the Files tab;
    /// <paramref name="listError"/>, why the hard disk's list wasn't read (<see cref="PlacesRead.DiskError"/>), null where that isn't so.
    /// <paramref name="aside"/> for a switch to another partition: that OPL's own is gone, or doesn't open, is no reason against it.
    /// <paramref name="startsBay"/> for a change that begins with this Loadout's own Loadout Bay (<see cref="NeedsNewerBay"/>): that the PS2's is too old, or
    /// tells nothing of the last change, is no reason either, as the new one is asked again.
    /// </summary>
    public static string? Off(
        BayPartitions? disk, SetupSnapshot setup, bool installing, bool busy, bool unsaved, bool mustRepair = false, bool unread = false, bool waits = false,
        string? listError = null, bool aside = false, bool startsBay = false)
    {
        ArgumentNullException.ThrowIfNull(setup);
        var info = setup.Info;
        return busy ? FilesTexts.OplWaitForJob
            // The record then often can't be known either, but the way out is the choice, which a shared disk doesn't have.
            : info.OplSetting == OplSetting.Lost ? disk?.ApaJail ?? info.ApaJail ? FilesTexts.OplSharedDisk : FilesTexts.OplChooseFirst
            : Unsure(setup, disk) is { } unsure ? unsure
            : installing ? FilesTexts.OplWaitForInstall
            : unsaved ? FilesTexts.OplSaveSetupFirst
            // A newer one tells nothing of OPL's last change where it can't use the hard disk.
            : !startsBay && NeedsNewerBay(setup) && (disk is not null || mustRepair || HasDisk(setup, listError)) ? FilesTexts.OplNeedsNewerBay
            : disk is null && !mustRepair ? NoList(setup, listError)
            : !startsBay && info.OplMove is null ? FilesTexts.OplListUnread(listError ?? string.Empty)
            : disk?.ApaJail ?? info.ApaJail ? FilesTexts.OplSharedDisk
            : !setup.HasOplPartition ? FilesTexts.OplNoPartition
            : info.OplPartition[0] != '+' ? FilesTexts.OplInAFolder(info.OplPartition)
            : mustRepair ? FilesTexts.RepairFirst
            : !aside && disk?.Partitions.Any(partition => partition.Name == info.OplPartition) == false
                ? HadPartition(info) ? FilesTexts.OplPartitionGone(info.OplPartition) : FilesTexts.OplNoPartition
            : unread && !aside ? FilesTexts.OplPartitionUnread(info.OplPartition)
            : waits ? FilesTexts.OplAnswerFirst
            : info.OplMove?.Now is OplMoveNow.Stopped or OplMoveNow.Switched ? FilesTexts.OplCutShort
            : null;
    }

    /// <summary>Whether the PS2 runs a Loadout Bay from before it could change OPL's partition.</summary>
    public static bool NeedsNewerBay(SetupSnapshot setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        return setup.Info.OplMove is null && Before(setup, LoadoutBayClient.OplMoveBayVersion);
    }

    /// <summary>
    /// Why nothing may be done with OPL's partition as it is told, or null. A record that can't be read is no reason by itself: Loadout
    /// Bay keeps such a one aside and begins, and refuses where OPL's setting isn't one it is sure of. That the setting was read it tells
    /// by saying nothing else of it, and which partition it names, if any, by <c>opl_partition</c>. <paramref name="disk"/> is the hard disk's list, null
    /// where it isn't at hand (<see cref="OplHold.Unread"/>).
    /// </summary>
    internal static string? Unsure(SetupSnapshot setup, BayPartitions? disk)
    {
        var info = setup.Info;
        return info.OplNeedsNewerLoadout ? FilesTexts.OplLoadoutTooOld
            : info.OplSetting == OplSetting.Unread ? OplHold.Unread(info, disk)
            : info.OplMove?.Now != OplMoveNow.Unread || info.OplSetting != OplSetting.Named ? null
            : Before(setup, LoadoutBayClient.OplSettingBayVersion) ? OplHold.Unread(info, disk)
            : setup.HasOplPartition ? null
            : FilesTexts.OplSettingUnsure;
    }

    /// <summary>Whether Loadout Bay was started from a partition OPL has left once it uses <paramref name="to"/>, so that it starts again from there.</summary>
    internal static bool RunsFromLeft(BayConsoleInfo info, string to) =>
        info.OplLeft.Select(left => left.Name).Append(info.OplPartition).Where(name => name != to)
            .Any(name => info.BayPath?.StartsWith("hdd0:" + name + "/", StringComparison.Ordinal) == true);

    // Whether the PS2's Loadout Bay is older than the first that has something.
    private static bool Before(SetupSnapshot setup, string version) =>
        BayVersions.IsOlder(new BayHello(BayWire.ProtocolVersion, setup.BayVersion, HasHardDisk: true), version);

    // Whether the PS2 has a hard disk by what Loadout Bay tells besides its list: OPL's partition and how its last change stands are
    // told of no other, and a list that couldn't be read is no missing disk.
    private static bool HasDisk(SetupSnapshot setup, string? listError) => setup.HasOplPartition || setup.Info.OplMove is not null || listError is not null;

    /// <summary>The line without the hard disk's list: there is no disk, or its list couldn't be read, with the reason where one is known.</summary>
    internal static string NoList(SetupSnapshot setup, string? listError) =>
        HasDisk(setup, listError) ? FilesTexts.OplListUnread(listError ?? string.Empty) : FilesTexts.OplNoHardDisk;

    // Whether OPL had the partition it uses: its setting names another one than OPL takes without one, or the last change tells of it.
    private static bool HadPartition(BayConsoleInfo info) =>
        info.OplPartition != FilesTexts.OplFirstPartition
        || (info.OplMove is { } move && (move.From == info.OplPartition || move.To == info.OplPartition))
        || info.OplLeft.Any(left => left.Name == info.OplPartition);

    /// <summary>
    /// The new partition's name: <c>+OPL2</c>, or the next number that is free. One a start-up menu still names something in is
    /// passed over, or that menu would start programs of a copy that isn't whole yet. Names are the same in any case, as
    /// Loadout Bay makes none that differs from another only in that.
    /// </summary>
    public static string NextName(BayPartitions disk, SetupSnapshot setup)
    {
        ArgumentNullException.ThrowIfNull(disk);
        ArgumentNullException.ThrowIfNull(setup);
        var menus = setup.Files.Values.Select(file => file.Text).Concat(setup.Info.LaunchPaths.Select(path => path + "/")).ToList();
        bool InMenu(string start) => menus.Exists(text => text.Contains(start, StringComparison.OrdinalIgnoreCase));
        bool IsTaken(string name) =>
            disk.Partitions.Any(partition => partition.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) || InMenu("hdd0:" + name + ":") || InMenu("hdd0:" + name + "/");
        var number = 2;
        while (IsTaken(FilesTexts.OplPartitionNamed(number)))
        {
            number++;
        }

        return FilesTexts.OplPartitionNamed(number);
    }

    /// <summary>
    /// Reads what the question needs on <paramref name="bay"/> and makes it, changing nothing: which PS2 it is and which partition OPL
    /// uses, the hard disk, OPL's partition counted, and by <paramref name="menus"/> what becomes of the start-up menus.
    /// <paramref name="wanted"/> is the room missing for what didn't fit, 0 for none; <paramref name="fromMessage"/>, that a message
    /// about missing room led here: only bigger sizes then. <paramref name="updatesBayTo"/> is the version of a Loadout Bay that runs
    /// from memory and is saved in the new partition. <paramref name="asked"/> is the size a try again is about, null for none: it is asked for again,
    /// and never a smaller one where that was bigger than OPL's partition. What stands in the way, a cancel and a lost connection too, is a refusal.
    /// </summary>
    public static async Task<OplMovePlan> PlanAsync(
        LoadoutBayClient bay, FilesContext context, long wanted, bool fromMessage, OplMenuLook menus, IProgress<CardNews>? progress,
        CancellationToken cancellationToken, string? updatesBayTo = null, OplSizeAsked? asked = null)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(menus);
        ArgumentOutOfRangeException.ThrowIfNegative(wanted);
        fromMessage |= asked is { Bigger: true };
        var setup = context.Setup;
        var from = setup.Info.OplPartition;
        var plan = new OplMovePlan(
            from, string.Empty, new BayPartitions(0, 0, 0, false, 0, [], 0, []), new BayTreeCount(0, 0, 0, 0, 0, null, BayPathClass.Free, string.Empty, false));
        OplMovePlan Refused(CardNews news, bool readAgain = false, bool other = false) => plan with { Refusal = new FilesResult(news) { ReadAgain = readAgain, OtherPs2 = other } };
        try
        {
            progress?.Report(FilesTexts.ReadingOplPartition);
            var info = await bay.GetConsoleInfoAsync(cancellationToken).ConfigureAwait(false);
            if (ListedPs2.Of(setup.Host, setup.Info).Other(ListedPs2.Of(setup.Host, info)) is { } other)
            {
                return Refused(new CardNews(CardNewsKind.Warn, other.Headline, other.Detail), readAgain: true, other: true);
            }

            var now = setup with { Info = info, BayVersion = bay.Hello.Version };

            // Which one it uses isn't known while its setting can't be read, or is lost: that is said below.
            if (info.OplSetting == OplSetting.Named && Unsure(now, null) is null && info.OplPartition != from)
            {
                // By that read each further try would say the same.
                return plan with { Refusal = new FilesResult(FilesTexts.OplChanged) { ReadAgain = true, SetupOld = true, Next = OplNext.TryAgain, SizeAsked = asked } };
            }

            var disk = await bay.ListPartitionsAsync(cancellationToken).ConfigureAwait(false);
            plan = plan with { Disk = disk };
            if (Off(disk, now, installing: false, busy: false, unsaved: false) is { } off)
            {
                // Off by now, as the page's control was on; and where OPL's partition is gone, the way back to the one before.
                var back = off == FilesTexts.OplPartitionGone(info.OplPartition) ? info.OplLeft.Select(left => left.Name).FirstOrDefault(name => disk.Partitions.Any(partition => partition.Name == name)) : null;
                return plan with
                {
                    Refusal = new FilesResult(FilesTexts.OplNotChanged(off))
                    {
                        ReadAgain = true, DiskChanged = true, SetupOld = true, SwitchTo = back, SwitchesBack = back is not null && FilesTexts.IsBack(back, info.OplPartition),
                    },
                };
            }

            var size = OplSizes.SizeOf(disk, from);
            if (asked?.IsDone(size) == true)
            {
                return Refused(FilesTexts.OplIsThatSize(size), readAgain: true);
            }

            var place = new Place(PlaceKind.Partition, from);
            var space = await bay.GetPlaceSpaceAsync(place.Root, cancellationToken).ConfigureAwait(false);
            if (!space.Opens)
            {
                return Refused(FilesTexts.OplNotChanged(FilesTexts.OplPartitionUnread(from)), readAgain: true);
            }

            var inside = await bay.CountTreeAsync(place.Root, null, cancellationToken).ConfigureAwait(false);
            plan = plan with { Inside = inside };
            if (inside.FirstBig is { } big)
            {
                return Refused(FilesTexts.OplCantCopy(big));
            }

            if (inside.LeftOut > 0)
            {
                return Refused(FilesTexts.OplOddName(from, await FolderWithOddNameAsync(bay, place, cancellationToken).ConfigureAwait(false)));
            }

            var update = AppInstaller.LoadoutBayUpdateRoom(setup.Apps);
            var sizes = OplSizes.Offered(disk, from, space, inside, update, wanted, fromMessage);
            if (sizes.Count == 0)
            {
                var least = OplSizes.Holding(size, space, inside, update, wanted, fromMessage).FirstOrDefault();
                return Refused(least > 0 && OplSizes.CanBe(disk, least) ? FilesTexts.OplNoPiece(disk, least, PartitionMaking.IsSonys(disk, now))
                    : size >= Math.Min(OplSizes.All[^1], disk.MaxPieceMegabytes) ? fromMessage ? FilesTexts.OplLargest(size, disk) : FilesTexts.OplNoOtherSize(space.Total - space.Free)
                    : least > 0 ? FilesTexts.OplNeedsMoreThanFits(least, disk)
                    : FilesTexts.OplNeedsTooMuch(OplSizes.Needed(space, inside, update) + wanted - OplSizes.FreshFree(OplSizes.All[^1])));
            }

            var to = NextName(disk, now);
            plan = plan with
            {
                Setup = now,
                To = to,
                Sizes = sizes,
                Menus = await menus(bay, now, from, to, cancellationToken).ConfigureAwait(false),
                RestartsBay = RunsFromLeft(info, to),
                UpdatesBayTo = updatesBayTo,
                Lefts = [.. info.OplLeft.Where(left => disk.Partitions.Any(partition => partition.Name == left.Name))],
            };

            var left = info.OplMove is { Now: OplMoveNow.Ended } last ? FilesTexts.OplStillThere(last, info.DiskChangeHeld, disk) : string.Empty;
            var cards = await CardsMissingAsync(bay, disk, place, cancellationToken).ConfigureAwait(false);
            return plan with { Question = Ask(plan, space, size, update, wanted, fromMessage, info.OplMove?.Doubt ?? OplMoveDoubt.None, left, cards, asked) };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Refused(FilesTexts.OplStoppedBefore);
        }
        catch (LoadoutBayException ex)
        {
            return Refused(ex.BusyWith == BayBusyWith.OplJob ? FilesTexts.OplChangesNow : FilesTexts.OplNotRead(ex.Message));
        }
    }

    // How many games on the hard disk have no memory card in OPL's partition, by the names OPL gives the first card of each; 0 where that can't be told.
    private static async Task<int> CardsMissingAsync(LoadoutBayClient bay, BayPartitions disk, Place place, CancellationToken cancellationToken)
    {
        try
        {
            var cards = await bay.BrowseAsync(place.PathOf("VMC"), cancellationToken).ConfigureAwait(false);
            return Math.Max(0, disk.Games - cards.Entries.Count(entry => !entry.IsFolder && entry.Name.EndsWith("_0.bin", StringComparison.OrdinalIgnoreCase)));
        }
        catch (LoadoutBayException ex) when (ex.Status != 0)
        {
            return ex.Status == BayWire.StatusNotFound ? disk.Games : 0;
        }
    }

    // The question, its box and text following the size picked. After a write the hard disk refused in the last change, or one that may
    // have been, it is asked all the same, as only a new change ends that, but it warns first (doubt). left is the box's line of that
    // one's partition, empty for none.
    private static FileQuestion Ask(OplMovePlan plan, BayPlaceSpace space, int size, long update, long wanted, bool fromMessage, OplMoveDoubt doubt, string left, int cards, OplSizeAsked? asked)
    {
        var one = plan.Sizes.Count == 1;
        var room = FilesTexts.RoomForWhatDidnt(wanted, one);
        var kind = doubt != OplMoveDoubt.None ? CardQuestionKind.Warn : CardQuestionKind.Question;
        var time = TransferTime.OfOplMove(plan.Inside.Bytes, plan.Inside.Files);
        long CardsFor(int megabytes) => Math.Max(0, OplSizes.FreeAfter(megabytes, space, plan.Inside) - update) / CardBytes;
        var best = OplSizes.BestOf(plan.Sizes, size, megabytes => CardsFor(megabytes) >= cards);
        var first = plan.Sizes.ToList().IndexOf(OplSizes.First(plan.Sizes, size, best, asked?.Megabytes));

        // With no bigger size than OPL has now the text begins with why, else the note does.
        var smaller = plan.Sizes.All(megabytes => megabytes < size);
        var whyNoBigger = smaller ? string.Empty : FilesTexts.OplWhyNoBigger(plan.Sizes[^1], plan.Disk);
        var limit = !smaller ? string.Empty : FilesTexts.OplOnlySmaller(OplSizes.All.Any(megabytes => megabytes > size && OplSizes.CanBe(plan.Disk, megabytes)));
        var (title, confirm) = FilesTexts.AskOplMove(fromMessage, smaller);
        CardView View(FileAnswer answer)
        {
            var megabytes = plan.Sizes[answer.Option];
            var free = OplSizes.FreeAfter(megabytes, space, plan.Inside);
            return new CardView(
                FilesTexts.OplMoveBox(plan, megabytes, free, space.Free, CardsFor(megabytes), left),
                (room + " " + FilesTexts.OplMoveNote(megabytes, whyNoBigger)).TrimStart(), false, true, confirm, null,
                FilesTexts.OplMoveBody(plan.Menus, time, megabytes > size, doubt, limit), kind, true);
        }

        var shown = View(new FileAnswer(first, 0, string.Empty));
        return new FileQuestion(title, shown.Body!, kind, true, confirm, "Cancel")
        {
            Items = shown.Items,
            Note = shown.Note,
            Picker = one ? null : new CardPicker("New size", [.. plan.Sizes.Select(megabytes => FilesTexts.OplSize(megabytes, megabytes == best))], [.. plan.Sizes.Select(_ => true)], first),
            Show = one ? null : View,
        };
    }

    // The first folder of the partition that holds a name Loadout can't use, by its path in the partition; empty for the top folder,
    // null when none is found any more.
    private static async Task<string?> FolderWithOddNameAsync(LoadoutBayClient bay, Place place, CancellationToken cancellationToken)
    {
        var folders = new Queue<string>([string.Empty]);
        while (folders.TryDequeue(out var folder))
        {
            var listed = await bay.BrowseAsync(place.PathOf(folder), cancellationToken).ConfigureAwait(false);
            if (listed.LeftOut > 0)
            {
                return folder;
            }

            foreach (var inner in listed.Entries.Where(entry => entry.IsFolder))
            {
                folders.Enqueue((folder.Length > 0 ? folder + "/" : string.Empty) + BayWire.EscapeName(inner.Name));
            }
        }

        return null;
    }
}
