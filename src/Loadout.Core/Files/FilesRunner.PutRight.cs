using System.Security.Cryptography;
using Loadout.Bay;
using Loadout.Cards;

namespace Loadout.Files;

public sealed partial class FilesRunner
{
    /// <summary>
    /// Gives the file of a find its previous version back (<see cref="FilesFind.RestoresVersion"/>), on a connection of its own.
    /// What is on the PS2 is judged once more first, and nothing is changed unless it is the same find: a file that came there
    /// since is somebody's. On the hard disk and the USB stick the <c>.bak</c> gets its name back in one step, read whole first
    /// where this PC knows the old file's SHA-256; without a good one this PC's copy is written. On a memory card the old file is
    /// written from bytes with that SHA-256, which are on this PC first; the part-written file isn't kept here nor there, and the <c>.bak</c>
    /// stays as it is where the card has the room. The find's own record stays open as it is until the change is answered, and no other is opened: cut short, it is
    /// the same find at the next Connect. <paramref name="answer"/> is the answer to <see cref="FilesFind.Question"/>.
    /// </summary>
    public async Task<FilesResult> RestoreFindAsync(FilesFind find, FileAnswer? answer, IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(find);
        ArgumentNullException.ThrowIfNull(progress);
        if (!find.RestoresVersion)
        {
            throw new InvalidOperationException("This find has no previous version to restore.");
        }

        if (find.Question is not null && answer is null)
        {
            throw new ArgumentNullException(nameof(answer), "This restore asks first.");
        }

        var started = clock.GetTimestamp();
        var name = CutJudge.NameOf(find.Record.Ps2Path);
        var changing = false;
        FilesResult result;
        try
        {
            using var bay = await ConnectAsync(progress, cancellationToken).ConfigureAwait(false);
            progress.Report(FilesTexts.RestoringVersion(name));
            result = await RestoreFindAsync(bay, find, progress, () => changing = true, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            result = new FilesResult(FilesTexts.RestoreStopped);
        }
        catch (PcCopyException ex)
        {
            result = new FilesResult(FilesTexts.NothingRestored(ex.Message));
        }
        catch (Exception ex) when (ex is BaySourceException or IOException or UnauthorizedAccessException)
        {
            result = new FilesResult(FilesTexts.NothingRestored(FilesTexts.NotRead(ex.InnerException ?? ex)));
        }
        catch (LoadoutBayException ex)
        {
            var twoNames = ex.Status == BayWire.StatusBusy && !ex.WaitsForOpl && Place.Of(find.Record.Ps2Path)?.Place == Place.Stick;
            result = new FilesResult(changing && ex is not BayGuardException && ex.Status is not (BayWire.StatusBusy or BayWire.StatusChangeHeld)
                ? FilesTexts.FindNotKnown(name, ex.Message) : FilesTexts.NothingRestored(twoNames ? FilesTexts.TwoNames : ex.Message))
            {
                ReadAgain = true,
            };
        }

        Log(result.News, clock.GetElapsedTime(started));
        return result;
    }

    // changing is called right before what may change the file's name.
    private async Task<FilesResult> RestoreFindAsync(LoadoutBayClient bay, FilesFind find, IProgress<CardNews> progress, Action changing, CancellationToken ct)
    {
        var (path, name) = (find.Record.Ps2Path, CutJudge.NameOf(find.Record.Ps2Path));
        if ((await bay.GetConsoleInfoAsync(ct).ConfigureAwait(false)).ConsoleKey is not { } key || key != find.Record.ConsoleKey)
        {
            return new FilesResult(FilesTexts.RestoreOnAnotherPs2(await Task.Run(() => copies.FolderOfReplaced(find.Record), CancellationToken.None).ConfigureAwait(false))) { ReadAgain = true };
        }

        var here = new PcWork(bay);
        var record = (await here.DoAsync(() => records.OpenFor(key, find.Record.Mark)).ConfigureAwait(false)).FirstOrDefault(open => open.Id == find.Record.Id);
        var judged = record is null ? null : await new CutJudge(bay, key, copies, null, progress, ct).JudgeAsync(record).ConfigureAwait(false);
        if (record is null || judged?.Find is not { RestoresVersion: true } now || (now.Unsure && !find.Unsure))
        {
            return new FilesResult(FilesTexts.NothingLeftToRestore(name)) { ReadAgain = true };
        }

        if (now.Question is not null && find.Question is null)
        {
            // Loadout Bay asks since, and nobody was asked.
            return new FilesResult(FilesTexts.NothingRestored(now.Question.Body)) { ReadAgain = true };
        }

        if (await here.DoAsync(() => copies.HeldBy(key, record.Mark, path, path + ".bak", path + ".part")).ConfigureAwait(false) is { } held)
        {
            return new FilesResult(FilesTexts.NothingRestored(FilesTexts.HeldByRename(held))) { ReadAgain = true };
        }

        var place = Place.Of(path)!.Value.Place;
        var watch = new PlaceWatch(bay, place, record.Mark, [(place.Root, 0)], ct);
        var modified = judged.Copy?.Modified;
        bool? isOld = false;
        if (place.Slot is not null)
        {
            if (judged.OldBytes is not { } old)
            {
                return new FilesResult(FilesTexts.CopiesChangedBeforeRestore);
            }

            if (await WriteToCardAsync(bay, here, record, judged, old, watch, progress, changing, ct).ConfigureAwait(false) is { } not)
            {
                return new FilesResult(not) { ReadAgain = true };
            }
        }
        else if (judged.BakIsOld && (isOld = await IsOldAsync(bay, record, progress, ct).ConfigureAwait(false)) == true)
        {
            await watch.SameAsync().ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            changing();
            await bay.RenamePathAsync(path + ".bak", path, find.Question is not null, BayWaits.Rename(path, record.OldSize!.Value), CancellationToken.None).ConfigureAwait(false);
        }
        else if (judged.Copy is { } copy && await here.DoAsync(() => StillWhole(copy)).ConfigureAwait(false))
        {
            await using var from = new FileStream(copy.File, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.Asynchronous | FileOptions.SequentialScan);
            await bay.WritePathFromAsync(
                path, from, copy.Size, 0, find.Question is not null, new Bytes(sent => progress.Report(FilesTexts.RestoringFind(name, sent, copy.Size))), changing, ct,
                watch.SameAsync).ConfigureAwait(false);
        }
        else if (judged.Copy is null && isOld == false)
        {
            // The .bak is another file as long, and nothing here has the old one: there is no version to offer again.
            FilesPutRight.Close(record, [], judged.OwnPart, records, copies);
            return new FilesResult(FilesTexts.NotWritten(name, place, FilesTexts.NoPrevious)) { ReadAgain = true };
        }
        else
        {
            return new FilesResult(isOld is null && judged.Copy is null ? FilesTexts.NothingRestored(FilesTexts.ErrorAtFile(place)) : FilesTexts.CopiesChangedBeforeRestore);
        }

        // A card's .bak stays: one that was cut as it was made is noted.
        FilesPutRight.Close(record, now.Parts, isOld == true ? judged.OwnPart : null, records, copies);
        return new FilesResult(FilesTexts.FindRestored(name, modified)) { ReadAgain = true };
    }

    // The old file onto a memory card. The part of the new file that has the name goes: as the commit's old file it would become the .bak, in place of
    // the last whole version, often with its 0 bytes. It does where the card has no room for more: the old file is on this PC by then, whole. The news
    // where it isn't restored, null once it is.
    private async Task<CardNews?> WriteToCardAsync(
        LoadoutBayClient bay, PcWork here, FilesRecord record, Judged judged, byte[] old, PlaceWatch watch, IProgress<CardNews> progress, Action changing,
        CancellationToken ct)
    {
        var (path, name) = (record.Ps2Path, CutJudge.NameOf(record.Ps2Path));
        var isThere = judged.There is not null;

        // Of one that reads short the card may not have all it lists.
        var there = judged.Unreadable ? 0 : judged.There ?? 0;
        var space = await bay.GetPlaceSpaceAsync(Place.Of(path)!.Value.Place.Root, ct).ConfigureAwait(false);
        var bakStays = PlaceRoom.LeavesBak(space, old.Length, there, judged.OwnPart ?? 0);
        if (isThere || !bakStays)
        {
            var copy = judged.Copy ?? await KeepOldAsync(here, record, old, ct).ConfigureAwait(false);
            if (!await here.DoAsync(() => StillWhole(copy)).ConfigureAwait(false))
            {
                return FilesTexts.CopiesChangedBeforeRestore;
            }
        }

        await watch.SameAsync().ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        var goes = isThere && (bakStays || judged.Unreadable);
        if (goes && Updates.BayVersions.IsOlder(bay.Hello, LoadoutBayClient.CutCopyBayVersion))
        {
            // It can't be told what that is, and finds none.
            await bay.DeletePathAsync(path, confirmed: true, CancellationToken.None).ConfigureAwait(false);
            (isThere, goes) = (false, false);
        }

        try
        {
            if (!bakStays && old.Length > 0 && (goes || (!isThere && judged.BakIsOld)))
            {
                // A commit fails over what reads short, its .bak gone by then, and where nothing has the name it has no use for the .bak's room. An empty file
                // in its place, a part as any cut leaves one, does away with both.
                await here.DoAsync(() =>
                {
                    copies.KeepAsPart(path, record.ConsoleKey!, Convert.ToHexStringLower(SHA256.HashData([])), proven: true);
                    return true;
                }).ConfigureAwait(false);
                await bay.WritePathFromAsync(path, Stream.Null, 0, 0, confirmed: true, null, null, ct, watch.SameAsync, goes).ConfigureAwait(false);
                goes = false;
            }

            using var from = new MemoryStream(old, writable: false);
            await bay.WritePathFromAsync(
                path, from, old.Length, there, confirmed: true,
                new Bytes(sent => progress.Report(FilesTexts.RestoringFind(name, sent, old.Length))), changing, ct, watch.SameAsync, goes).ConfigureAwait(false);
            return null;
        }
        catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusNoSpace)
        {
            // Looked at before the .bak is touched.
            return FilesTexts.NoRoomToRestore(ex.Message, name, judged.BakIsOld);
        }
    }

    // A copy of the old file on this PC, which has none any more. Whole it stays, whatever comes after; else nothing of it does.
    private async Task<FileCopy> KeepOldAsync(PcWork here, FilesRecord record, byte[] old, CancellationToken ct)
    {
        var (place, inner) = Place.Of(record.Ps2Path)!.Value;
        var target = await here.DoAsync(() => copies.Start(PcCopyKind.Replaced, place, inner, folder: false, record.ConsoleKey, PlaceMark.None)).ConfigureAwait(false);
        try
        {
            var file = await here.DoAsync(() => copies.Add(target, string.Empty, old.Length, null)).ConfigureAwait(false);
            await using var to = here.Write(file);
            await to.WriteAsync(old, ct).ConfigureAwait(false);
            return await here.DoAsync(() => copies.KeepAsync(file)).ConfigureAwait(false);
        }
        catch
        {
            await here.ToTheEndAsync(() => copies.Drop(target)).ConfigureAwait(false);
            throw;
        }
    }

    // Whether the .bak has the old file's bytes, where this PC knows their SHA-256; else its size has told. Null where it can't be read.
    private static async Task<bool?> IsOldAsync(LoadoutBayClient bay, FilesRecord record, IProgress<CardNews> progress, CancellationToken ct)
    {
        if (record.OldSha256 is null || record.OldSize is not { } size || size >= uint.MaxValue)
        {
            return true;
        }

        var (name, place) = (CutJudge.NameOf(record.Ps2Path), Place.Of(record.Ps2Path)!.Value.Place);
        using var sha = SHA256.Create();
        await using var to = new CryptoStream(Stream.Null, sha, CryptoStreamMode.Write);
        try
        {
            await bay.ReadPathToAsync(
                record.Ps2Path + ".bak", size, to, new Bytes(read => progress.Report(FilesTexts.Checking(name + ".bak", place, read, size))), ct, BayWaits.Read(place)).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusIo)
        {
            return null;
        }

        await to.FlushFinalBlockAsync(ct).ConfigureAwait(false);
        return string.Equals(Convert.ToHexString(sha.Hash!), record.OldSha256, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Reads what a find's <see cref="FilesFind.Check"/> says takes long, and gives the find it comes to, or its news that the file
    /// is whole. After a Cancel, or where it couldn't be told, it is still to be checked, and its record stays.
    /// </summary>
    public async Task<FilesFind> CheckFindAsync(FilesFind find, IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(find);
        ArgumentNullException.ThrowIfNull(progress);
        var (record, name) = (find.Record, CutJudge.NameOf(find.Record.Ps2Path));
        try
        {
            using var bay = await ConnectAsync(progress, cancellationToken).ConfigureAwait(false);
            if ((await bay.GetConsoleInfoAsync(cancellationToken).ConfigureAwait(false)).ConsoleKey is not { } key || key != record.ConsoleKey)
            {
                return find with { News = FilesTexts.NotChecked(name, "It is on another PS2.") };
            }

            var judged = await new CutJudge(bay, key, copies, null, progress, cancellationToken).JudgeAsync(record).ConfigureAwait(false);
            if (judged.Find is { } now)
            {
                FilesPutRight.Settle(now, records, copies);
                return now;
            }

            if (!judged.Closed)
            {
                return find with { News = FilesTexts.NotChecked(name, FilesTexts.CantTellNow) };
            }

            FilesPutRight.Close(record, judged.Parts, judged.OwnPart, records, copies);
            return new FilesFind(
                record, judged.Whole ? FilesTexts.IsWhole(name, Place.Of(record.Ps2Path)!.Value.Place) : FilesTexts.NothingLeftToRestore(name), null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return find;
        }
        catch (Exception ex) when (ex is LoadoutBayException or PcCopyException)
        {
            return find with { News = FilesTexts.NotChecked(name, ex.Message) };
        }
    }

    /// <summary>
    /// Leaves what a find is about as it is on the PS2 and closes its change, so that no Connect tells it again: the yes to the
    /// question of a memory card nothing tells of or of a stick Windows has checked, and a person's own choice for any other. A part-written file on a card is noted
    /// as one, so that it is never offered as a version. Its news say where the version before is, or a delete's copies. A change that can't be
    /// closed now stays, and they say that it asks again.
    /// </summary>
    public async Task<FilesResult> LeaveFindAsync(FilesFind find)
    {
        ArgumentNullException.ThrowIfNull(find);
        var record = find.Record;
        CardNews news;
        try
        {
            var (closed, folder) = await Task.Run(() => (FilesPutRight.Close(record, find.Parts, find.OwnPart, records, copies), copies.FolderOf(find))).ConfigureAwait(false);
            var name = CutJudge.NameOf(record.Ps2Path);
            news = !closed ? FilesTexts.NotLeft(string.Empty)
                : find.Pair && find.Question is not null && record.NewPath is { } to ? FilesTexts.NamesFree(name, CutJudge.NameOf(to))
                : find is { Unsure: true, RestoresVersion: false, Restore: null } ? FilesTexts.NotAskedAgain(name)
                : FilesTexts.LeftAsItIs(find, name, Place.Of(record.Ps2Path)!.Value.Place, folder);
        }
        catch (PcCopyException ex)
        {
            log.Add(ex.Message);
            news = FilesTexts.NotLeft(ex.Message);
        }

        return new FilesResult(news) { ReadAgain = true };
    }
}
