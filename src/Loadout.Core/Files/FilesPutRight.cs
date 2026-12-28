using Loadout.Bay;
using Loadout.Cards;

namespace Loadout.Files;

/// <summary>
/// A change on the PS2 that was cut short, as a Connect found it: its <paramref name="News"/>, and what it offers.
/// <paramref name="Restore"/> puts back what a folder's delete took (<see cref="FilesRunner.PlanRestoreAsync"/>); null where
/// nothing of that is offered.
/// </summary>
public sealed record FilesFind(FilesRecord Record, CardNews News, FilesRestore? Restore)
{
    /// <summary>True where <see cref="FilesRunner.RestoreFindAsync"/> gives the file its previous version back.</summary>
    public bool RestoresVersion { get; init; }

    /// <summary>
    /// What to ask before the find's link does anything, null for nothing: a memory card can't be told from another, and a file may
    /// be one Loadout Bay asks about. With neither <see cref="RestoresVersion"/> nor <see cref="Restore"/> its yes says that it is
    /// the card, or that Windows has checked the stick, and <see cref="FilesRunner.LeaveFindAsync"/> closes the change.
    /// </summary>
    public FileQuestion? Question { get; init; }

    /// <summary>
    /// How long it takes to read what tells whether the change was cut short, where that is too long to do unasked
    /// (<see cref="FilesPutRight.Unasked"/>): <see cref="FilesRunner.CheckFindAsync"/> does it. Null once it is known.
    /// </summary>
    public TimeSpan? Check { get; init; }

    /// <summary>True when the news is all there is: the record closes as they are given.</summary>
    internal bool Closes { get; init; }

    /// <summary>True for two names of the stick on one cluster chain: it stays a find until the pair is gone.</summary>
    internal bool Pair { get; init; }

    /// <summary>The size of the <c>.part</c> the change left, noted as Loadout's own as the record closes; null for none.</summary>
    internal long? OwnPart { get; init; }

    /// <summary>For <see cref="RestoresVersion"/>, true where the version before is the <c>.bak</c> on the PS2, false where it is this PC's copy.</summary>
    internal bool BakIsOld { get; init; }

    /// <summary>True when nothing on the memory card tells that it is the one that was changed: only the question's yes does.</summary>
    internal bool Unsure { get; init; }

    /// <summary>
    /// True for a change that replaced a part-written file of an older one: an older change's find of the same file, which has the
    /// version from before both, goes before it.
    /// </summary>
    internal bool Weak { get; init; }

    /// <summary>The part-written contents to note before the record closes (<see cref="PcCopies.KeepAsPart"/>).</summary>
    internal IReadOnlyList<(string Path, string Sha256)> Parts { get; init; } = [];
}

/// <summary>
/// Finds, at a Connect, the changes of the Files tab that were cut short, by their open records (<see cref="FilesRecords"/>). On
/// the PS2 it only reads. A file on the hard disk or the USB stick is judged by its size, as Loadout Bay gives a file its name
/// there only once it is whole; one on a memory card by its SHA-256, as a card copies it to its name, and a part has any size.
/// <list type="bullet">
/// <item>A name with the old file, the new one, or one changed since by somebody closes the record, with nothing told.</item>
/// <item>A replace that left its name missing, or on a card a part of the new file, is a find: the version before it is the
/// <c>.bak</c>, on a card only one with the old file's SHA-256, else this PC's copy with it. A Restore cut short is the same find
/// again, as its record stays as it was.</item>
/// <item>A new card file cut short, a card's rename that left both names, and a folder's delete without a copy are told once.</item>
/// <item>A folder's delete that left a part of it, by the names it was to delete, offers the copies on this PC, until every name is
/// there again or none is.</item>
/// <item>Two names of the stick with one content are the pair a cut rename leaves on one cluster chain: told until one is gone, or
/// the user says that it was checked. While the record of a user's rename is open, Loadout changes neither name
/// (<see cref="PcCopies.HeldBy"/>).</item>
/// </list>
/// A memory card can't be told from another. Its <c>.bak</c> or <c>.part</c> with the bytes of the change says that it is the one;
/// where nothing does, the find only asks, and nothing is closed but a file's delete. What can't be read now, a stick or card that is
/// out, and another PS2 or stick leave the record for a later Connect.
/// </summary>
public static class FilesPutRight
{
    /// <summary>The longest a Connect reads files for this without being asked.</summary>
    public static readonly TimeSpan Unasked = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The finds of the PS2 <paramref name="info"/> is of, the oldest change's first, one for a file; none, and nothing is asked of
    /// Loadout Bay, without an open record or a console key. Run after the memory cards' put-right. What takes longer to read than
    /// <see cref="Unasked"/> in all isn't read, and its find says so (<see cref="FilesFind.Check"/>). A record that is told once
    /// closes only as this returns, so a lost connection (<see cref="LoadoutBayException"/>) or a cancel loses no news.
    /// <paramref name="skipped"/> gets the changes that couldn't be looked at, each with why.
    /// </summary>
    public static async Task<IReadOnlyList<FilesFind>> FindAsync(
        LoadoutBayClient bay, BayConsoleInfo info, FilesRecords records, PcCopies copies, CancellationToken cancellationToken, IProgress<CardNews>? progress = null,
        ICollection<(FilesRecord Record, string Why, bool CardSwapped)>? skipped = null)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(copies);
        if (info.ConsoleKey is not { Length: > 0 } key)
        {
            return [];
        }

        var finds = new List<FilesFind>();
        try
        {
            var (stick, entries) = records.AnyOnStick(key) ? await StickAsync(bay, cancellationToken).ConfigureAwait(false) : (PlaceMark.None, 0);
            var judge = new CutJudge(bay, key, copies, Unasked, progress, cancellationToken) { StickEntries = entries };
            judge.Saw(stick);
            foreach (var changes in records.OpenFor(key, stick).GroupBy(record => record, SameFile.OnPs2))
            {
                if (await OfOneFileAsync(judge, records, copies, [.. changes.Reverse()], skipped).ConfigureAwait(false) is { } find)
                {
                    finds.Add(find);
                }
            }
        }
        catch (PcCopyException)
        {
            // The records can't be read now; they wait.
        }

        cancellationToken.ThrowIfCancellationRequested();
        foreach (var find in finds)
        {
            Settle(find, records, copies);
        }

        return finds;
    }

    /// <summary>Closes the record of a find that is told once, its parts noted first, and marks one whose Restore may change what is there.</summary>
    internal static void Settle(FilesFind find, FilesRecords records, PcCopies copies)
    {
        try
        {
            if (find.Closes)
            {
                Close(find.Record, find.Parts, find.OwnPart, records, copies);
            }
            else if (find.Pair || (find.RestoresVersion && !find.Unsure))
            {
                records.MarkFound(find.Record);
            }
        }
        catch (PcCopyException)
        {
            // The next Connect finds it again.
        }
    }

    /// <summary>
    /// Notes the part-written contents a change left and its own <c>.part</c>, then closes it; false where the record couldn't be closed
    /// now. Throws <see cref="PcCopyException"/>, the record still open.
    /// </summary>
    internal static bool Close(FilesRecord record, IReadOnlyList<(string Path, string Sha256)> parts, long? ownPart, FilesRecords records, PcCopies copies)
    {
        if (ownPart is { } size)
        {
            copies.KeepAsLeft(record, size);
        }

        foreach (var (path, sha256) in parts)
        {
            copies.KeepAsPart(path, record.ConsoleKey!, sha256);
        }

        return records.Close(record);
    }

    // The USB stick that is in, and how many entries its top folder has.
    private static async Task<(PlaceMark Stick, int Entries)> StickAsync(LoadoutBayClient bay, CancellationToken cancellationToken)
    {
        try
        {
            var top = await bay.BrowseAsync(Place.Stick.Root, cancellationToken).ConfigureAwait(false);
            return (PlaceMark.Of(top.Stick), top.Entries.Count + top.LeftOut);
        }
        catch (LoadoutBayException ex) when (ex.Status != 0)
        {
            return (PlaceMark.None, 0);
        }
    }

    // The open changes of one file, the last one first: it tells what the file's previous version is.
    private static async Task<FilesFind?> OfOneFileAsync(CutJudge judge, FilesRecords records, PcCopies copies, IReadOnlyList<FilesRecord> changes,
        ICollection<(FilesRecord Record, string Why, bool CardSwapped)>? skipped)
    {
        FilesFind? found = null;
        var (wasWhole, earlier) = (false, false);
        foreach (var record in changes)
        {
            // Off a card a file has its name only while it is whole: one replaced, deleted or renamed since was. A folder has its name
            // while a delete has a part of it.
            var deletesFolder = record is { Change: FilesChange.Delete, Files: not null };
            if (wasWhole)
            {
                records.Close(record);
                continue;
            }

            var isMore = found?.Restore is not null && deletesFolder && !earlier;
            if (found is { Unsure: false, Weak: false } && !isMore)
            {
                continue;
            }

            wasWhole |= Place.Of(record.Ps2Path)?.Place.Slot is null && record.Change != FilesChange.Write && !deletesFolder
                && record is not { Change: FilesChange.Rename, OldSize: null };
            Judged judged;
            try
            {
                // Its files may all be gone from the folder, beside newer ones: only the later delete, and its copies, tell of it.
                judged = await judge.JudgeAsync(isMore ? record with { Found = true } : record).ConfigureAwait(false);
                if (judged.Closed)
                {
                    Close(record, judged.Parts, judged.OwnPart, records, copies);
                }
                else if (isMore && !record.Found && judged.Find is not null)
                {
                    // For the Connects after the later one is answered, whatever the answer.
                    records.MarkFound(record);
                }
            }
            catch (Exception ex) when (ex is LoadoutBayException { Status: not 0 } or PcCopyException)
            {
                skipped?.Add((record, ex.Message, Place.Of(record.Ps2Path)?.Place.Slot is not null && ex is LoadoutBayException { Status: BayWire.StatusStale }));
                continue;
            }

            if (isMore)
            {
                // Its files are offered once the later delete is answered.
                earlier = judged.Find?.Restore is not null;
                found = !earlier ? found : found! with { News = found.News with { Detail = found.News.Detail + " " + FilesTexts.EarlierDelete } };
                continue;
            }

            if (found is null || (judged.Find is { Unsure: false } sure && (found.Unsure || !sure.Weak)))
            {
                found = judged.Find;
            }
        }

        return found;
    }

    // The changes of one file. Two spellings of a path on the stick are one. A rename there stands by itself: what became of either
    // name since doesn't tell that the two aren't on one cluster chain any more.
    private sealed class SameFile : IEqualityComparer<FilesRecord>
    {
        public static SameFile OnPs2 { get; } = new();

        public bool Equals(FilesRecord? x, FilesRecord? y) => ReferenceEquals(x, y)
            || (x is not null && y is not null && !StandsAlone(x) && !StandsAlone(y)
                && string.Equals(x.Ps2Path, y.Ps2Path, OnStick(x) && OnStick(y) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));

        public int GetHashCode(FilesRecord obj) => StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Ps2Path);

        private static bool StandsAlone(FilesRecord record) => record.Change == FilesChange.Rename && OnStick(record);

        private static bool OnStick(FilesRecord record) => Place.Of(record.Ps2Path)?.Place == Place.Stick;
    }
}
