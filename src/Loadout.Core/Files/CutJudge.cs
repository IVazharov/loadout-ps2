using System.Security.Cryptography;
using Loadout.Bay;
using Loadout.Cards;

namespace Loadout.Files;

/// <summary>
/// What an open record comes to: <paramref name="Closed"/> with nothing to tell, a <paramref name="Find"/>, or neither, for a
/// record that waits. The rest is what a Restore goes by.
/// </summary>
internal sealed record Judged(FilesFind? Find, bool Closed = false)
{
    public static Judged Waits { get; } = new((FilesFind?)null);

    /// <summary>For a closed one, true when the file is there whole, the old one or the new one.</summary>
    public bool Whole { get; init; }

    /// <summary>The part-written contents to note as it closes.</summary>
    public IReadOnlyList<(string Path, string Sha256)> Parts { get; init; } = [];

    /// <summary>The size of the <c>.part</c> the change left; null for none.</summary>
    public long? OwnPart { get; init; }

    /// <summary>The size a memory card's file has now, null for none; and whether the card reads less of it than that.</summary>
    public long? There { get; init; }

    public bool Unreadable { get; init; }

    /// <summary>The <c>.bak</c> has the old file's size, and on a memory card its bytes.</summary>
    public bool BakIsOld { get; init; }

    /// <summary>On a memory card, the old file's bytes, from its <c>.bak</c> or this PC's copy.</summary>
    public byte[]? OldBytes { get; init; }

    /// <summary>This PC's copy of the old file.</summary>
    public FileCopy? Copy { get; init; }
}

/// <summary>
/// Judges open records by what is on the PS2 now, only reading. Without a <paramref name="limit"/> it reads what it needs,
/// however long that takes. A read or look that fails throws <see cref="LoadoutBayException"/>, and the record waits then.
/// </summary>
internal sealed class CutJudge(
    LoadoutBayClient bay, string consoleKey, PcCopies copies, TimeSpan? limit, IProgress<CardNews>? progress, CancellationToken ct)
{
    // How many entries of a folder are listed in a second: the stick's 10,000 take a minute; the hard disk's is an estimate.
    private const double StickListsASecond = 150;
    private const double OthersListASecond = 2000;

    // One look at a name, an estimate too.
    private static readonly TimeSpan OneLook = TimeSpan.FromSeconds(0.05);

    private const int Compared = 1 << 19;

    private static readonly TransferTime Time = new();

    private readonly PcWork _here = new(bay);
    private TimeSpan? _left = limit;

    // What the record at hand takes to read, all of it.
    private TimeSpan _whole;

    // On a memory card, the size of the .part the record at hand left there, as far as it was read.
    private long? _cardPart;

    // The stick the last look saw, which nothing was asked of since but what it was for.
    private PlaceMark _stick = PlaceMark.None;

    /// <summary>How many entries the stick's top folder has, whose listing tells which stick is in.</summary>
    public int StickEntries { get; init; }

    /// <summary>The stick was just seen to be in, so that the next change of it is judged without another look first.</summary>
    public void Saw(PlaceMark stick) => _stick = stick;

    public async Task<Judged> JudgeAsync(FilesRecord record)
    {
        if (Place.Of(record.Ps2Path) is not { } at || (record.NewPath is { } to && Place.Of(to) is null))
        {
            return new Judged(null, Closed: true);
        }

        var place = at.Place;
        var watch = new PlaceWatch(bay, place, record.Mark, [(place.Root, 0)], ct);
        Judged judged;
        var seen = place.Kind == PlaceKind.Stick && _stick != PlaceMark.None && _stick == record.Mark;
        _stick = PlaceMark.None;
        if (!seen)
        {
            await LookAsync().ConfigureAwait(false);
        }

        (_whole, _cardPart) = (TimeSpan.Zero, null);
        try
        {
            Afford(TimeSpan.Zero);
            judged = await (record switch
            {
                { Change: FilesChange.Rename } => RenameAsync(record, place),
                { Change: FilesChange.Delete, Files: { } files } => FolderAsync(record, place, at.Inner, files),
                { Change: FilesChange.Delete } => DeleteAsync(record, place),
                _ when place.Slot is not null => CardFileAsync(record, place),
                _ => FileAsync(record, place, at.Inner),
            }).ConfigureAwait(false);
        }
        catch (TooLongException)
        {
            judged = new Judged(new FilesFind(record, FilesTexts.MayNotBeWhole(record, NameOf(record.Ps2Path), place, _whole), null) { Check = _whole });
        }
        catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusIsFolder && place.Slot is null)
        {
            // Somebody made a folder of one of the names.
            judged = Done();
        }

        // What was read is of the stick or card that is still in.
        await LookAsync().ConfigureAwait(false);
        _stick = record.Mark;
        return _cardPart is not { } left ? judged : judged with { OwnPart = left, Find = judged.Find is { } find ? find with { OwnPart = left } : null };

        async Task LookAsync()
        {
            _left -= place.Kind == PlaceKind.Stick ? TimeSpan.FromSeconds(StickEntries / StickListsASecond) : place.Slot is null ? TimeSpan.Zero : OneLook;
            await watch.SameAsync().ConfigureAwait(false);
        }
    }

    internal static string NameOf(string path) => Place.Named(path)!;

    // The folder a file is in, in words; empty for the place itself.
    private static string FolderOf(string path) => Place.Of(path) is { Inner: var inner } && inner.LastIndexOf('/') is > 0 and var end ? FilesTexts.PathIn(inner[..end]) : string.Empty;

    private static Judged Done(bool whole = false, IReadOnlyList<(string Path, string Sha256)>? parts = null) => new(null, Closed: true) { Whole = whole, Parts = parts ?? [] };

    private static Judged ToldOnce(FilesRecord record, CardNews news, params IReadOnlyList<(string Path, string Sha256)> parts) =>
        new(new FilesFind(record, news, null) { Closes = true, Parts = parts });

    // ending: that of the other name of a file and its .part or .bak; null for the two of a rename.
    private static Judged TwoNames(FilesRecord record, string? ending = null)
    {
        var name = NameOf(record.Ps2Path);
        return new Judged(new FilesFind(record, FilesTexts.TwoNamesFound(name, ending is null ? NameOf(record.NewPath!) : name + ending, ending is null), null)
        {
            Pair = true,
            Question = ending is null ? FilesTexts.AskChecked(name, NameOf(record.NewPath!)) : null,
        });
    }

    // On a memory card the earlier version was read and compared by now, elsewhere only its size.
    private static CardNews NotWritten(FilesRecord record, Place place, bool bakIsOld) => FilesTexts.NotWritten(
        NameOf(record.Ps2Path), place, place.Slot is not null ? FilesTexts.EarlierSafe : bakIsOld ? FilesTexts.EarlierThere : FilesTexts.EarlierHere) with { Link = FilesTexts.FindLink(FilesTexts.PutItBack) };

    // ---- A file on the hard disk or the stick ----

    private async Task<Judged> FileAsync(FilesRecord record, Place place, string inner)
    {
        var path = record.Ps2Path;
        var there = await SizeAsync(path).ConfigureAwait(false);
        var bak = await SizeAsync(path + ".bak").ConfigureAwait(false);
        var part = await SizeAsync(path + ".part").ConfigureAwait(false);
        if (there is { } size)
        {
            // A pair with the .part, as that got the file's name: in a replace the .bak has the old file by then, and it is sure where
            // the old file had another size, or there was none. Or a pair with the .bak, as the old file got that name: only with all of
            // the new one in the .part, unless it was found before, and an older .bak may be as long.
            return place.Kind != PlaceKind.Stick || size == 0 ? Done(whole: true) with { OwnPart = part }
                : part == size && (record.Change == FilesChange.Write || bak == record.OldSize)
                    && await OneContentAsync(record, path + ".part", size, sure: record.Change == FilesChange.Write || record.OldSize != record.NewSize).ConfigureAwait(false)
                    ? TwoNames(record, ".part")
                : bak == size && (part == record.NewSize || record.Found) && await OneContentAsync(record, path + ".bak", size, sure: false).ConfigureAwait(false)
                    ? TwoNames(record, ".bak")
                : Done(whole: true) with { OwnPart = part };
        }

        // The old file's name goes only once all of the new one is there: without that, somebody took the file away.
        var isOld = bak is not null && bak == record.OldSize;
        if (record.Change == FilesChange.Write || !((part is not null && part == record.NewSize) || record.Found))
        {
            // A PC may have taken the .part from the stick too: only a line, as nothing tells.
            return place.Kind == PlaceKind.Stick && record.Change == FilesChange.Replace && isOld && part is null
                ? ToldOnce(record, FilesTexts.GoneFromStick(record, NameOf(path))) : Done() with { OwnPart = part };
        }

        var copy = CopyOf(record);
        if (!isOld && copy is null)
        {
            var told = ToldOnce(record, FilesTexts.NotWritten(NameOf(path), place, FilesTexts.NoPrevious));
            return told with { Find = told.Find! with { OwnPart = part } };
        }

        var slash = inner.LastIndexOf('/');
        var name = BayWire.UnescapeName(inner[(slash + 1)..]);
        var verdict = (await bay.ClassifyPathsAsync(place.PathOf(inner[..Math.Max(slash, 0)]), [(name, false)], ct).ConfigureAwait(false))[0];
        return new Judged(new FilesFind(record, NotWritten(record, place, isOld), null)
        {
            RestoresVersion = true,
            BakIsOld = isOld,
            OwnPart = part,
            Question = verdict.Class == BayPathClass.Confirm ? FilesTexts.AskRestoreFind(record, NameOf(path), place, verdict.Reason, folder: false) : null,
        })
        {
            BakIsOld = isOld,
            Copy = copy,
            OwnPart = part,
        };
    }

    // Whether two names of the stick that are as long hold one content. sure: they do as far as the record tells, which is enough
    // where reading them takes too long.
    private async Task<bool> OneContentAsync(FilesRecord record, string other, long size, bool sure)
    {
        _whole = Time.Of(TransferWay.FromStick, 2 * size, 2);
        if (size >= uint.MaxValue || (sure && _left < _whole))
        {
            return sure;
        }

        Spend(_whole);
        for (var at = 0L; at < size; at += Compared)
        {
            progress?.Report(FilesTexts.Checking(NameOf(record.Ps2Path), Place.Stick, at, size));
            var count = (int)Math.Min(Compared, size - at);
            var one = await RangeAsync(record.Ps2Path, at, count).ConfigureAwait(false);
            var two = await RangeAsync(other, at, count).ConfigureAwait(false);
            if (!one.AsSpan().SequenceEqual(two))
            {
                return false;
            }
        }

        return true;
    }

    private async Task<byte[]> RangeAsync(string path, long at, int count)
    {
        ct.ThrowIfCancellationRequested();
        var bytes = await bay.ReadPathRangeAsync(path, at, count, ct).ConfigureAwait(false);
        return bytes.Length == count ? bytes : throw LoadoutBayClient.ReadFailed(path);
    }

    // ---- A file on a memory card ----

    private async Task<Judged> CardFileAsync(FilesRecord record, Place place)
    {
        var path = record.Ps2Path;
        var there = await SizeAsync(path).ConfigureAwait(false);
        var bak = await SizeAsync(path + ".bak").ConfigureAwait(false);
        var part = await SizeAsync(path + ".part").ConfigureAwait(false);
        _whole = Reading(there, bak, part);

        // Where none of it is read, its size tells.
        _cardPart = part == record.NewSize || part == record.OldSize ? part : null;
        if (there != record.NewSize && there != record.OldSize)
        {
            // Not whole, so all three tell: none of them is read where that takes too long.
            Afford(_whole);
        }

        // A part that was replaced in its turn is no version from before this change.
        var replaces = record is { Change: FilesChange.Replace, OldSha256: { } was } && !copies.IsNotedPart(path, consoleKey, was);
        var now = await ReadAsync(record, path, there).ConfigureAwait(false);

        // What a copy noted as a part was replaced by this change itself, or is somebody's file since: nothing tells which.
        var doubtful = now is { Whole: true, IsFolder: false } && copies.IsNotedPart(path, consoleKey, now.Sha256);
        if (now is { Whole: true } && (now.Is(record.NewSha256) || (replaces && now.Is(record.OldSha256))))
        {
            _cardPart = part;
            return Done(whole: true, ShortBak(record, bak < record.OldSize ? await ReadAsync(record, path + ".bak", bak).ConfigureAwait(false) : null));
        }

        var older = await ReadAsync(record, path + ".bak", bak).ConfigureAwait(false);
        var sent = await ReadAsync(record, path + ".part", part).ConfigureAwait(false);
        var copy = replaces ? CopyOf(record) : null;
        var bakIsOld = replaces && older is { Whole: true } && older.Is(record.OldSha256);
        var copied = copy is null ? null : await _here.DoAsync(() => BytesOf(copy)).ConfigureAwait(false);
        copy = copied is null ? null : copy;
        var old = bakIsOld ? older!.Bytes : copied;

        // What a commit copies to the name: the new file, or in a Restore cut short the old one.
        var isNew = sent is { Whole: true } && sent.Is(record.NewSha256);
        var source = isNew || (replaces && sent is { Whole: true } && sent.Is(record.OldSha256)) ? sent!.Bytes : null;
        var noted = now is { IsFolder: false } && copies.IsProvenPart(path, consoleKey, now.PartSha256(there!.Value));
        var isPart = noted || (now is not null && source is not null && IsPartOf(now, there!.Value, source, record.OldSize, old, bakIsOld));
        if ((now is { Whole: false } && !isPart) || (sent is { Whole: false } && !record.Found && (now is not null || record.Change != FilesChange.Write)))
        {
            return Judged.Waits;
        }

        // Whether this is the card: it has bytes of this change.
        var isCard = bakIsOld || source is not null || noted
            || (older is { Whole: true } && (older.Is(record.NewSha256) || copies.IsProvenPart(path + ".bak", consoleKey, older.Sha256)))
            || (old is not null && sent is { Bytes.Length: > 0 } && old.AsSpan().StartsWith(sent.Bytes));
        _cardPart = isCard || (record.Change == FilesChange.Write && now is null) ? part : null;
        var parts = ShortBak(record, older);
        if (now is not null && !isPart)
        {
            var asks = NotKnown(record, place, now);
            return isCard && !doubtful ? Done(parts: parts)
                : record.Change != FilesChange.Replace || copies.FolderOfReplaced(record) is not { } kept ? asks
                : asks with { Find = asks.Find! with { News = asks.Find.News with { Detail = asks.Find.News.Detail + " " + FilesTexts.ReplacedIsHere(kept) } } };
        }

        // An old file that may be a part itself is no version to offer, but the user can look at it.
        string Next(string next) => !replaces && record.Change == FilesChange.Replace && record.OldSha256 is { } was && !copies.IsProvenPart(path, consoleKey, was)
            && copies.FolderOfReplaced(record) is { } folder ? next + " " + FilesTexts.ReplacedIsHere(folder) : next;

        if (now is not null)
        {
            // At once: an older change of this file goes by it too, and a Restore gives it other names, or is cut and leaves nothing else that
            // tells. It proves nothing of an older change where what it replaced isn't known to be that one's part: that may be another card's.
            var goesOn = record.Change == FilesChange.Write || replaces || (record.OldSha256 is { } before && copies.IsProvenPart(path, consoleKey, before));
            copies.KeepAsPart(path, consoleKey, now.PartSha256(there!.Value), proven: goesOn);
            parts = now.Whole ? [.. parts, (path, now.Sha256)] : parts;
        }

        if (!replaces)
        {
            var isWrite = record.Change == FilesChange.Write;
            return now is not null
                ? new Judged(new FilesFind(record, FilesTexts.NotWritten(NameOf(path), place, Next(FilesTexts.DeleteCut(NameOf(path), FolderOf(path)))), null)
                {
                    // One that reads short may be whole at a better contact.
                    Closes = now.Whole,
                    Parts = parts,
                    Weak = !isWrite,
                })
                : isNew && !isWrite ? new Judged(ToldOnce(record, FilesTexts.NotWritten(NameOf(path), place, Next(FilesTexts.NoPrevious)), parts).Find! with { Weak = true })
                : isCard || (isWrite && sent is not null) ? Done(parts: parts) : NotKnown(record, place, null);
        }

        if (!isCard)
        {
            return NotKnown(record, place, null, copy, copied);
        }

        if (now is null && !isNew && !record.Found)
        {
            return Done(parts: parts);
        }

        return old is null
            ? ToldOnce(record, FilesTexts.NotWritten(NameOf(path), place, FilesTexts.NoPrevious), parts)
            : new Judged(new FilesFind(record, NotWritten(record, place, bakIsOld), null)
            {
                RestoresVersion = true,
                BakIsOld = bakIsOld,
                Question = FilesTexts.AskRestoreFind(record, NameOf(path), place, string.Empty, folder: false),
                Parts = parts,
            })
            {
                There = there,
                Unreadable = now is { Whole: false },
                BakIsOld = bakIsOld,
                OldBytes = old,
                Copy = copy,
            };
    }

    // Whether what a name holds is a part of what was copied to it. Its size may be on the card before its bytes, which then read
    // short; so does a whole file at a bad contact, and the old one may begin as the new one does. Where the old one was being copied, either
    // may be put back over; and where the whole old file is its .bak, the old one is safe, so at worst the same bytes go there again.
    private static bool IsPartOf(CardFile now, long listed, byte[] source, long? oldSize, byte[]? old, bool bakIsOld) =>
        !now.IsFolder && source.AsSpan().StartsWith(now.Bytes)
        && (now.Whole ? now.Bytes.Length < source.Length
            : listed <= source.Length && (listed != oldSize || bakIsOld || (old is not null && (!old.AsSpan().StartsWith(now.Bytes) || source.AsSpan().SequenceEqual(old)))));

    // Nothing tells whether this is the card; a yes to the question does. With copy, the name is missing and the old file is here.
    private static Judged NotKnown(FilesRecord record, Place place, CardFile? now, FileCopy? copy = null, byte[]? old = null)
    {
        var name = NameOf(record.Ps2Path);
        return new Judged(new FilesFind(record, FilesTexts.NotKnownWhole(record, name, place, puts: copy is not null), null)
        {
            Unsure = true,
            RestoresVersion = copy is not null,
            Question = copy is null ? FilesTexts.AskSameCard(record, name) : FilesTexts.AskRestoreFind(record, name, place, string.Empty, folder: false),
            Parts = now is { Whole: true, IsFolder: false } ? [(record.Ps2Path, now.Sha256)] : [],
        })
        {
            Copy = copy,
            OldBytes = old,
        };
    }

    // The old file half copied to its .bak: no version of it later.
    private IReadOnlyList<(string Path, string Sha256)> ShortBak(FilesRecord record, CardFile? bak) =>
        bak is { Whole: true, IsFolder: false } && copies.IsPart(record.Ps2Path + ".bak", consoleKey, bak.Sha256) ? [(record.Ps2Path + ".bak", bak.Sha256)] : [];

    // ---- A delete ----

    // It is there or gone, in one step. Kept as its .bak, a card may have a part of that, and the stick both names of a rename.
    private async Task<Judged> DeleteAsync(FilesRecord record, Place place)
    {
        var path = record.Ps2Path;
        if (place.Kind == PlaceKind.Partition || await SizeAsync(path).ConfigureAwait(false) is not { } there || await SizeAsync(path + ".bak").ConfigureAwait(false) is not { } bak)
        {
            return Done();
        }

        if (place.Slot is null)
        {
            return there > 0 && bak == there && await OneContentAsync(record, path + ".bak", there, sure: false).ConfigureAwait(false) ? TwoNames(record, ".bak") : Done(whole: true);
        }

        _whole = Reading(bak);
        return Done(whole: true, bak < record.OldSize ? ShortBak(record, await ReadAsync(record, path + ".bak", bak).ConfigureAwait(false)) : []);
    }

    private async Task<Judged> FolderAsync(FilesRecord record, Place place, string inner, int files)
    {
        if (files == 0)
        {
            return Done();
        }

        _whole = TimeSpan.FromSeconds(files / (place.Kind == PlaceKind.Stick ? StickListsASecond : OthersListASecond));
        Spend(_whole);
        progress?.Report(FilesTexts.CheckingFolder(NameOf(record.Ps2Path), place));
        List<(string Path, long Size)> left;
        try
        {
            var free = new BayVerdict(BayPathClass.Free, string.Empty);
            var inside = await new DeleteWalk(bay, new FolderRead(place, string.Empty, new BayBrowse([], 0, free, free), record.Mark), ct).InsideAsync(inner).ConfigureAwait(false);
            left = [.. inside.Where(entry => !entry.Listed.IsFolder).Select(entry => (BayWire.UnescapeName(place.PathOf(entry.Inner)), (long)entry.Listed.Size))];
        }
        catch (LoadoutBayException ex) when (ex.Status is BayWire.StatusNotFound or BayWire.StatusBadOplPartition)
        {
            // Gone, or a file has its name.
            return Done();
        }

        var copied = record.Batch is null ? []
            : (copies.Batch(record.Batch)?.Files ?? []).Where(copy => copy.Ps2Path.StartsWith(record.Ps2Path + "/", StringComparison.Ordinal)).ToList();
        if (copied.Count == 0)
        {
            // Of a card's folder nothing tells whose it is. Only .bak files left are those a delete keeps, with their folder.
            return place.Slot is not null || left.Count >= files || (left.Count > 0 && left.TrueForAll(file => IsBak(file.Path))) ? Done()
                : ToldOnce(record, FilesTexts.DeleteCut(NameOf(record.Ps2Path), left.Count, files, null));
        }

        // By their names: the PS2 may have written any of them again since.
        var same = FileNames.Same(place);
        var sizes = copied.ToDictionary(copy => BayWire.UnescapeName(copy.Ps2Path), copy => copy.Size, same);
        var still = left.Where(file => sizes.ContainsKey(file.Path)).ToList();
        var asWas = still.Exists(file => sizes[file.Path] == file.Size);
        if (still.Count == sizes.Count && (place.Slot is null || still.TrueForAll(file => sizes[file.Path] == file.Size)))
        {
            return Done(whole: true);
        }

        // A file kept as its .bak keeps every .bak of the folder, and the folder: with nothing else left, the delete is done.
        var names = left.Select(file => file.Path).ToHashSet(same);
        var kept = sizes.Keys.Any(path => !names.Contains(path) && names.Contains(path + ".bak"));
        if (kept && still.TrueForAll(file => IsBak(file.Path)))
        {
            return Done();
        }

        // Those the PS2 couldn't read went without a copy: a file left that isn't one copied may be one of them, and is told as one.
        var given = Math.Max(files - sizes.Count, 0);

        // Newer files alone are a folder somebody made since, unless a later delete of it was found cut short: that one's are the newer.
        var newer = still.Count == 0 && left.Count > given && !kept && place.Slot is null;
        if (newer && !record.Found)
        {
            return Done();
        }

        // On a card, a folder with nothing as it was, an empty one too, may be another card's.
        var restore = new FilesRestore(record.Batch!, [record.Ps2Path]) { AfterCut = true };
        if (place.Slot is not null && ((!asWas && !kept) || still.Count == sizes.Count))
        {
            var asks = NotKnown(record, place, null);
            return (still.Count == 0 && left.Count > 0) || still.Count == sizes.Count ? asks
                : asks with
                {
                    Find = asks.Find! with
                    {
                        News = FilesTexts.NotKnownWhole(record, NameOf(record.Ps2Path), place, puts: true),
                        Restore = restore,
                        Question = FilesTexts.AskRestoreFind(record, NameOf(record.Ps2Path), place, string.Empty, folder: true),
                    },
                };
        }

        var here = await _here.DoAsync(() => copied.Count(copy => new FileInfo(copy.File) is { Exists: true } file && file.Length == copy.Size)).ConfigureAwait(false);
        if (newer && here == 0)
        {
            return Done();
        }

        var news = newer ? FilesTexts.DeleteCutBeforeNewer(NameOf(record.Ps2Path), files, here) : FilesTexts.DeleteCut(NameOf(record.Ps2Path), still.Count + Math.Min(given, left.Count - still.Count), files, here);
        return here == 0 ? ToldOnce(record, news)
            : new Judged(new FilesFind(record, news with { Link = FilesTexts.FindLink(FilesTexts.PutItBack) }, restore)
            {
                Question = place.Slot is null ? null : FilesTexts.AskRestoreFind(record, NameOf(record.Ps2Path), place, string.Empty, folder: true),
            });

        static bool IsBak(string path) => path.EndsWith(".bak", StringComparison.OrdinalIgnoreCase);
    }

    // ---- A rename ----

    private async Task<Judged> RenameAsync(FilesRecord record, Place place)
    {
        var (path, to) = (record.Ps2Path, record.NewPath!);
        if (place.Kind == PlaceKind.Partition)
        {
            return Done();
        }

        if (place.Kind == PlaceKind.Stick)
        {
            return await IsListedTwiceAsync(record, path, to).ConfigureAwait(false) ? TwoNames(record) : Done(whole: true);
        }

        var (was, renamed) = (await SizeAsync(path).ConfigureAwait(false), await SizeAsync(to).ConfigureAwait(false));
        _whole = Reading(was, renamed);
        var old = await ReadAsync(record, path, was).ConfigureAwait(false);
        var copied = await ReadAsync(record, to, renamed).ConfigureAwait(false);

        // A record of before 0.12.0-dev.304 has no hash: the file as long as it was is the one.
        var hash = record.OldSha256 ?? (was == record.OldSize ? old : renamed == record.OldSize ? copied : null)?.Sha256;
        if (old is { Whole: true } && old.Is(hash))
        {
            // Another file under the new name is somebody's.
            return copied is null || renamed > was || !old.Bytes.AsSpan().StartsWith(copied.Bytes) ? Done(whole: true)
                : new Judged(new FilesFind(record, FilesTexts.RenameCut(NameOf(path), NameOf(to), place), null)
                {
                    Closes = copied.Whole,
                    Parts = copied.Whole && !copied.Is(hash) ? [(to, copied.Sha256)] : [],
                });
        }

        if (old is { Whole: false } || copied is { Whole: false })
        {
            return Judged.Waits;
        }

        if (copied is not null && copied.Is(hash))
        {
            return Done(whole: true);
        }

        var asks = NotKnown(record, place, old);
        return copied is null ? asks : asks with { Find = asks.Find! with { Parts = [.. asks.Find!.Parts, (to, copied.Sha256)] } };
    }

    private async Task<bool> IsListedTwiceAsync(FilesRecord record, string path, string to)
    {
        if (string.Equals(BayWire.UnescapeName(path), BayWire.UnescapeName(to), StringComparison.OrdinalIgnoreCase))
        {
            // One name in two spellings is one file, unless its folder lists both.
            var (place, inner) = Place.Of(path)!.Value;
            var slash = inner.LastIndexOf('/');
            var name = BayWire.UnescapeName(inner[(slash + 1)..]);
            var browse = await bay.BrowseAsync(place.PathOf(inner[..Math.Max(slash, 0)]), ct).ConfigureAwait(false);
            return browse.Entries.Count(entry => string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase)) > 1;
        }

        if (record.OldSize is null)
        {
            // Two folders on one chain list the same, two empty ones too.
            return await InsideAsync(path).ConfigureAwait(false) is { } one && await InsideAsync(to).ConfigureAwait(false) is { } two && one.SetEquals(two);
        }

        // Nothing had the new name right before, so both there are the pair, whatever a PS2 program or a PC made of either since: a
        // file that got longer or was written again may still have the other's clusters. An empty one has none.
        return record.OldSize > 0 && await SizeAsync(path).ConfigureAwait(false) is not null && await SizeAsync(to).ConfigureAwait(false) is not null;
    }

    private async Task<HashSet<(string, bool, uint)>?> InsideAsync(string folder)
    {
        try
        {
            return [.. (await bay.BrowseAsync(folder, ct).ConfigureAwait(false)).Entries.Select(entry => (entry.Name, entry.IsFolder, entry.Size))];
        }
        catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusNotFound)
        {
            return null;
        }
    }

    // ---- What is there ----

    // A file's size as a folder lists it, null for none, by one look at its name. A name no request can carry isn't seen.
    private async Task<long?> SizeAsync(string path)
    {
        if (!BayWire.IsPath(path))
        {
            return null;
        }

        _left -= OneLook;
        try
        {
            return Math.Min((await bay.CountTreeAsync(path, null, ct).ConfigureAwait(false)).Bytes, uint.MaxValue);
        }
        catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusNotFound)
        {
            return null;
        }
    }

    // A card's file as far as it reads, read twice where it came short; null for none, and a folder of that name has no bytes. The
    // device's own error is thrown.
    private async Task<CardFile?> ReadAsync(FilesRecord record, string path, long? size)
    {
        if (size is not { } listed)
        {
            return null;
        }

        Spend(Reading(listed));
        var place = Place.Of(path)!.Value.Place;
        var hears = new Hears(read => progress?.Report(FilesTexts.Checking(NameOf(record.Ps2Path), place, read, listed)));
        try
        {
            var bytes = await OnceAsync().ConfigureAwait(false);
            if (bytes.Length < listed)
            {
                Spend(Reading(listed));
                bytes = await OnceAsync().ConfigureAwait(false);
            }

            return new CardFile(bytes, bytes.Length == listed) { Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)) };
        }
        catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusIsFolder)
        {
            return new CardFile([], true) { IsFolder = true };
        }

        async Task<byte[]> OnceAsync()
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                return await bay.ReadPathAsync(path, listed, hears, ct).ConfigureAwait(false);
            }
            catch (BayReadStoppedException ex)
            {
                return ex.Part;
            }
        }
    }

    private static TimeSpan Reading(params long?[] sizes) =>
        Time.Of(TransferWay.FromCard, sizes.Sum(size => size ?? 0), sizes.Count(size => size is not null));

    private void Spend(TimeSpan time)
    {
        Afford(time);
        _left -= time;
    }

    private void Afford(TimeSpan time)
    {
        if (time > _left)
        {
            throw new TooLongException();
        }
    }

    // This PC's copy of the old file: any with its SHA-256.
    private FileCopy? CopyOf(FilesRecord record) => record.OldSha256 is not { } old ? null
        : copies.Versions(record.Ps2Path, consoleKey, record.Mark).FirstOrDefault(copy => string.Equals(copy.Sha256, old, StringComparison.OrdinalIgnoreCase));

    // A copy's bytes, null where it isn't what it was any more.
    private static byte[]? BytesOf(FileCopy copy)
    {
        try
        {
            var bytes = File.ReadAllBytes(copy.File);
            return string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), copy.Sha256, StringComparison.OrdinalIgnoreCase) ? bytes : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // A file read from a card, Whole when it gave all its folder lists.
    private sealed record CardFile(byte[] Bytes, bool Whole)
    {
        // None for a folder.
        public string Sha256 { get; init; } = string.Empty;

        public bool IsFolder { get; init; }

        // As a part is noted. One that reads short goes by the size it lists too: at a bad contact a whole file may read no byte at all.
        public string PartSha256(long listed) => Whole ? Sha256 : Convert.ToHexStringLower(SHA256.HashData([.. Bytes, .. BitConverter.GetBytes(listed)]));

        public bool Is(string? sha256) => string.Equals(Sha256, sha256, StringComparison.OrdinalIgnoreCase);
    }

    // It takes longer to read than a Connect may unasked.
    private sealed class TooLongException : Exception;

    private sealed class Hears(Action<long> hear) : IProgress<long>
    {
        public void Report(long value) => hear(value);
    }
}
