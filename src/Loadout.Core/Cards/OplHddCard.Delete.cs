using Loadout.Bay;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// Delete this card… on OPL's game card on the PS2's hard disk, and Put it back of one that isn't there any more, from the news after
/// the delete or from its whole-card backup weeks later. The delete goes over one
/// connection, so nothing changes between its steps: the card looked at again, as the question told it, and who uses it now; the
/// whole card backed up on this PC and read back, but an empty one; the job's record opened with the settings files that name the
/// card; the card's file deleted and its folder listed to see it gone; its line taken out of those settings
/// (<see cref="OplCardSettings"/>); then the record closes. Nothing is changed before the record, and nothing stops it after. A
/// connection lost in between keeps the record, and the next Connect finishes it (<see cref="PutRightDeleteAsync"/>). Put it back
/// writes the card's own bytes back where there is no card of its name, read back, compared and its pieces counted as any
/// write of the card, then its lines, as the backup's record keeps them; it needs no record of its own, as a write cut short leaves
/// nothing of the card's name, and the backup still has its Put it back….
/// </summary>
public sealed partial class OplHddCard
{
    /// <summary>Whether Loadout can make OPL's partition bigger (<see cref="Loadout.Files.OplWays.CanGrow"/>), which Put it back without room then offers.</summary>
    public bool CanGrow { get; init; }

    /// <summary>
    /// Deletes the card as the question <paramref name="choice"/> is of, telling its busy lines, and gives its news; Loadout Bay's
    /// failures go to <paramref name="note"/> for the log. Anything else there than the question said stops it, nothing changed:
    /// the card gone or not as it was listed, a game that uses it now and wasn't named, one whose settings can't be read now.
    /// Cancelling stops it only before its record opens.
    /// </summary>
    internal async Task<CardNews> DeleteAsync(DeleteCardChoice choice, string folderShown, Action<CardNews> tell, Action<Exception> note, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(choice);
        var name = Source.SentenceName;
        tell(choice.Empty ? CardTexts.ReadingCard(name, 0, 0) : CardTexts.BackingUpToDelete(name));
        try
        {
            return _jobs.OpenFor(Source).Count > 0 ? CardTexts.CardNotDeletedChangeFirst(name) : await DeleteOverAsync(choice, tell, note, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return CardTexts.DeletingCardStopped(name);
        }
    }

    /// <summary>
    /// Why the card can't be put back now, over a connection of its own, as a message (OK only); null when it can: a change to it
    /// didn't finish; Loadout Bay makes no file of its name; a card of its name is there, or a game that used it names another one now;
    /// its backup can't be read or no longer holds it; or OPL's partition hasn't the room. With it, whether trying again can still
    /// work, and who of its users can use it again (<see cref="OplCardSettings.LookAsync"/>). Throws Loadout Bay's failure.
    /// </summary>
    internal async Task<(CardQuestion? Refusal, PutBackLater Later, IReadOnlyList<CardUser> Users, long Bytes)> LookToPutBackAsync(OplCardBack back, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(back);
        using var bay = await _connect(ct).ConfigureAwait(false);
        ThrowIfTooOld(bay);
        var look = await LookAsync(bay, back, ct).ConfigureAwait(false);
        return (look.Refusal, look.Later, look.Users.Again, look.Image.LongLength);
    }

    /// <summary>
    /// Puts the card back (<paramref name="back"/>), looking again first, and gives its news. One that lands in too many
    /// pieces for OPL, or doesn't read back as it was, is taken away again; its backup on this PC stays either way.
    /// </summary>
    internal async Task<CardNews> PutBackAsync(OplCardBack back, Action<CardNews> tell, Action<Exception> note)
    {
        ArgumentNullException.ThrowIfNull(back);
        var name = Source.SentenceName;
        var fileName = _cardName + FileExtension;
        tell(CardTexts.PuttingCardBack(name));
        var wrote = false;
        try
        {
            using var bay = await ConnectToChangeAsync(CancellationToken.None).ConfigureAwait(false);
            ThrowIfTooOld(bay);
            var (refusal, later, backup, image, users, noFolder) = await LookAsync(bay, back, CancellationToken.None).ConfigureAwait(false);
            if (refusal is not null)
            {
                return RefusedNews(refusal, back, later);
            }

            if (noFolder)
            {
                await bay.MakeFolderAsync(_vmcFolder, confirmed: true, CancellationToken.None).ConfigureAwait(false);
            }

            var path = PathOf(_vmcFolder, fileName)!;
            wrote = true;
            var written = await WriteNewAsync(bay, path, fileName, image).ConfigureAwait(false);
            if (written.Kind != Replaced.Whole)
            {
                note((Exception?)written.Failure ?? new IOException(written.Why ?? CardTexts.CardBackInPieces(name).Detail));
                var stillThere = !await TakeAwayAsync(bay, path, fileName, note).ConfigureAwait(false);
                return written.Kind == Replaced.InPieces ? CardTexts.CardBackInPieces(name, stillThere) : CardTexts.CardNotBack(name, written.Why!, stillThere);
            }

            _backups.IsBack(backup);
            var failed = await OplCardSettings.PutBackAsync(bay, _vmcFolder, _cardName, back.Settings, users.Installed, CancellationToken.None).ConfigureAwait(false);
            failed.ToList().ForEach(each => note(each.Why));
            var told = failed.Where(each => each.File.Title is not null && users.Installed.Contains(each.File.File)).ToList();
            var news = told.Count == 0
                ? CardTexts.CardIsBack(name, back.Saves, users.Again)
                : CardTexts.CardIsBackSettingsNot(name, [.. told.Select(each => each.File.Title!)], told[0].Why.Message, back.GivenBack && told.TrueForAll(each => OplGameSettings.IsUsualFile(each.File.File)));
            var not = StillNaming(users.Again, failed);
            return news with { OplCard = new OplCardNow(_cardName, image.LongLength, [.. users.Again.Where(user => !not.Contains(user))]) { Back = true } };
        }
        catch (LoadoutBayException ex)
        {
            note(ex);
            return !wrote ? NotStartedNews(ex, back)
                : Ps2CardReader.Lost(ex) ? CardTexts.CardMayNotBeBack(name)
                : CardTexts.CardNotBack(name, Why(ex));
        }
    }

    /// <summary>
    /// The news of a Put it back that failed before its first byte, before its question or after it: with its link, to try again;
    /// another PS2 at the address as the tab says it of a PS2 it reads (<see cref="CardTexts.CardBackConnectAgain"/>).
    /// </summary>
    internal CardNews NotStartedNews(LoadoutBayException ex, OplCardBack back) => ex is OtherPs2Exception
        ? RefusedNews(CardTexts.CardBackConnectAgain(Source.SentenceName), back, PutBackLater.CanWork)
        : (Ps2CardReader.DidntAnswer(ex) && !ex.OnButSilent ? CardTexts.CardNotBackNoAnswer(Source.SentenceName) : CardTexts.CardNotBack(Source.SentenceName, Why(ex))) with { Link = PutBackLink(back) };

    /// <summary>
    /// The news of a Put it back that was refused, in place of the delete's, which isn't so any more once the game has a new card:
    /// Warn, as the message said it, with the link only where it can still work (<paramref name="later"/>); where it can't,
    /// the backup's own Put it back… goes too (<see cref="PutBackOffers"/>).
    /// </summary>
    internal CardNews RefusedNews(CardQuestion refusal, OplCardBack back, PutBackLater later) => new(CardNewsKind.Warn, refusal.Title, refusal.Body)
    {
        Link = later is PutBackLater.CanWork or PutBackLater.WithRoom ? PutBackLink(back) : null,
        NoPutBack = later is PutBackLater.CanWork or PutBackLater.WithRoom ? null : new PutBackRefusal(_backups.WholeCardFile(back.File, Source, back.Made), later == PutBackLater.Never),
    };

    /// <summary>Put it back's link, as the delete's news has it.</summary>
    internal CardNewsLink PutBackLink(OplCardBack back) => new(CardNewsLinkKind.PutCardBack, CardTexts.PutItBackLink) { Card = Source, CardBack = back };

    /// <summary>
    /// A delete cut short, at the next Connect (<see cref="CardJobKind.DeleteOplHdd"/>): the card gone, its lines are taken out of
    /// the settings files the record names, safe to repeat, and it says that it is deleted; the card there as it was, nothing had
    /// changed; a card of its name that holds something else was made or changed since, and is left as it is, the settings too.
    /// Each closes the record. OPL's <c>VMC</c> folder gone, as when its partition was made anew, is the card gone with it. Throws
    /// Loadout Bay's failure, the record kept, which the user can then leave (<see cref="AbandonAsync"/>).
    /// </summary>
    internal static async Task<CardNews> PutRightDeleteAsync(LoadoutBayClient bay, string vmcFolder, CardJobRecord job, CardJobs jobs, SaveBackups backups)
    {
        var name = job.Source.SentenceName;
        var fileName = job.CardName + FileExtension;
        var path = PathOf(vmcFolder, fileName) ?? throw new IOException(CardTexts.NameUnread);
        var backedUp = job.BackupFile is { } file && File.Exists(file);
        CardNews news;
        BayPathEntry? listed;
        try
        {
            listed = await ListedAsync(bay, vmcFolder, fileName, CancellationToken.None).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusNotFound)
        {
            listed = null;
        }

        // A card its folder lists is there, whatever its read answers: one that can't be found then couldn't be checked.
        if (listed is null)
        {
            var failed = await OplCardSettings.TakeOutAsync(bay, vmcFolder, job.CardName, job.NamedBy, CancellationToken.None).ConfigureAwait(false);
            news = (NotTakenOut(name, failed) ?? CardTexts.CardDeletedAfterAll(name, backedUp)) with { OplCard = new OplCardNow(job.CardName, null, StillNaming(UsersOf(job.NamedBy), failed)) };
        }
        else if (Same(await WholeFile.ReadAsync(bay, path, listed.Size, CancellationToken.None).ConfigureAwait(false), job.OldHash))
        {
            news = CardTexts.CardNotDeletedAfterAll(name, UsersOf(job.NamedBy));
            if (job.BackupFile is { } copy)
            {
                backups.IsBack(copy);
            }
        }
        else
        {
            news = CardTexts.CardChangedSinceDelete(name, backedUp);
        }

        jobs.Close(job);
        return news;
    }

    // The card's own bytes from its whole-card backup, which keeps them with ECC (McImage.WithEcc), wherever the saves folder is
    // now, proved by the hash its record has, or for an older record by what that has (SaveBackups.CardOf); else why not: the backup
    // gone, or holding something else, or one Windows doesn't read now (Busy).
    private (string File, byte[]? Image, CardQuestion? Problem, bool Busy) OldImage(OplCardBack back)
    {
        var name = Source.SentenceName;
        var file = _backups.WholeCardFile(back.File, Source, back.Made);
        byte[] kept;
        try
        {
            kept = File.ReadAllBytes(file);
        }
        catch (FileNotFoundException)
        {
            return (file, null, CardTexts.CardBackNoBackup(name), false);
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or DriveNotFoundException)
        {
            // Its folder is away, as on a drive taken out: it may be back later.
            return (file, null, CardTexts.CardBackBackupBusy(name, CardTexts.WindowsFailure(ex, CardTexts.SavesBackupsFolder, reading: true) ?? CardTexts.PathFree(ex.Message, file)), true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (file, null, CardTexts.CardBackBackupBusy(name, CardTexts.WindowsFailure(ex, "the backup", reading: true) ?? CardTexts.PathFree(ex.Message, file)), true);
        }

        var image = back.Hash is null ? _backups.CardOf(file, kept)
            : Same(kept, back.Hash) ? kept
            : McImage.WithoutEcc(kept) is { } plain && Same(plain, back.Hash) ? plain
            : null;
        return (file, image, image is null ? CardTexts.CardBackNoBackup(name) : null, false);
    }

    // The delete over its one connection, as DeleteAsync says.
    private async Task<CardNews> DeleteOverAsync(DeleteCardChoice choice, Action<CardNews> tell, Action<Exception> note, CancellationToken ct)
    {
        var name = Source.SentenceName;
        var fileName = _cardName + FileExtension;
        if (PathOf(_vmcFolder, fileName) is not { } path)
        {
            return CardTexts.CardNotDeletedNotRead(name, CardTexts.NameUnread);
        }

        LoadoutBayClient connected;
        try
        {
            connected = await ConnectToChangeAsync(ct).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex)
        {
            note(ex);
            return ex is OtherPs2Exception other ? CardTexts.AnotherPs2(other) : CardTexts.CardNotDeletedNotRead(name, Why(ex));
        }

        using var bay = connected;

        // 1. The card as the question told it, and who uses it now.
        OplCardNaming now;
        byte[] old;
        var readingUsers = false;
        try
        {
            ThrowIfTooOld(bay);
            if (await bay.WhyOplWaitsAsync(_vmcFolder, ct).ConfigureAwait(false) is { } waits)
            {
                return CardTexts.CardNotDeletedYet(name, waits);
            }

            var listed = (await bay.ListPathAsync(_vmcFolder, allNames: true, ct).ConfigureAwait(false)).FirstOrDefault(entry => !entry.IsFolder && entry.Name == fileName);
            if (listed is null)
            {
                return CardTexts.CardGone(name) with { OplCard = new OplCardNow(_cardName, null, choice.Use.Users) };
            }

            if (listed.Size != choice.Size || (choice.Modified is { } then && listed.Modified is { } time && time != then))
            {
                return CardTexts.CardChanged(name);
            }

            readingUsers = true;
            now = await OplCardSettings.ReadAsync(bay, _vmcFolder, _cardName, ct).ConfigureAwait(false);
            if (Otherwise(choice.Use, now.Use) is { } otherwise)
            {
                return otherwise with { OplCard = new OplCardNow(_cardName, listed.Size, now.Use.Users) { Unread = now.Use.Unread } };
            }

            readingUsers = false;
            old = await WholeFile.ReadAsync(bay, path, listed.Size, ct).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex)
        {
            note(ex);
            return NotReadNews(ex, readingUsers);
        }

        var whole = CardImage.Whole(old);
        if (old.LongLength > CardImage.MostFileBytes)
        {
            return CardTexts.CardNotDeletedNotRead(name, CardImage.TooLarge);
        }

        if ((choice.Empty && CardImage.HoldsAnything(whole)) || !AsListed(choice.Card.Read, old))
        {
            return CardTexts.CardChanged(name);
        }

        // 2. The whole card on this PC, read back; none of an empty one.
        WholeCardRecord? backup = null;
        CardJobRecord job;
        try
        {
            backup = choice.Empty ? null : _backups.BackUpWholeCard(whole.Image, Source, whole.Saves, WholeCardReason.BeforeDelete, new OplCardUsedBy(choice.Use.Users, now.Changes));
            ct.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException)
        {
            StillOnThePs2(backup);
            throw;
        }
        catch (SaveBackupException ex)
        {
            note(ex);
            return CardTexts.CardNotDeletedNoBackup(name, CardTexts.WindowsFailure(ex, CardTexts.SavesBackupsFolder) ?? ex.Message);
        }

        try
        {
            // 3. The record; from here on there is no Cancel.
            job = _jobs.Open(
                new CardJobRecord(0, CardJobKind.DeleteOplHdd, Source, _cardName, string.Empty, string.Empty, false, Sha256(old), null, backup?.File, [], [], Clock.GetUtcNow()) { NamedBy = now.Files },
                null,
                null);
        }
        catch (SaveBackupException ex)
        {
            note(ex);
            StillOnThePs2(backup);
            return CardTexts.CardNotDeletedNoRecord(name, ex.Message, backup is not null);
        }

        tell(CardTexts.DeletingCard(name));
        try
        {
            // 4. The card's file, and its folder listed to see it gone.
            if (await DeleteFileAsync(bay, path, fileName, job.OldHash!, note).ConfigureAwait(false) is { } kept)
            {
                if (!kept.AsItWas)
                {
                    return CardTexts.CardMayNotBeDeleted(name, backup is not null, kept.Message);
                }

                _jobs.Close(job);
                StillOnThePs2(backup);
                return CardTexts.CardNotDeleted(name, kept.Message, choice.Use.Users);
            }

            // 5. Its line in the settings of every game that named it.
            var failed = await OplCardSettings.TakeOutAsync(bay, _vmcFolder, _cardName, job.NamedBy, CancellationToken.None).ConfigureAwait(false);
            failed.ToList().ForEach(each => note(each.Why));

            // 6. Done: the record closes, and the room free is read for the news.
            _jobs.Close(job);
            var news = NotTakenOut(name, failed) ?? CardTexts.CardDeleted(name, choice.Use.Users, await FreeAsync(bay, note).ConfigureAwait(false), backup is not null);
            return news with
            {
                OplCard = new OplCardNow(_cardName, null, StillNaming(choice.Use.Users, failed)),
                Link = backup is null ? null : LinkTo(backup),
            };
        }
        catch (LoadoutBayException ex)
        {
            note(ex);
            return CardTexts.CardMayNotBeDeleted(name, backup is not null);
        }
    }

    /// <summary>
    /// The news of a delete that stopped, nothing changed, as who uses the card (<paramref name="readingUsers"/>) or the card itself
    /// couldn't be read: with the connection lost, what to do, which the words of a PS2 that didn't answer in time say already; another
    /// PS2 at the address in the words every page has for it.
    /// </summary>
    internal CardNews NotReadNews(LoadoutBayException ex, bool readingUsers)
    {
        if (ex is OtherPs2Exception other)
        {
            return CardTexts.AnotherPs2(other);
        }

        var lost = Ps2CardReader.Lost(ex) && !CardTexts.TimedOut(ex);
        return readingUsers ? CardTexts.CardNotDeletedUsersNotRead(Source.SentenceName, Why(ex), lost) : CardTexts.CardNotDeletedNotRead(Source.SentenceName, Why(ex), lost);
    }

    // PATH_DELETE of the card's file, and the look that tells whether it went: null for a card that is gone, else why not, and
    // whether the card there reads as it was (no when the look itself fails while the connection stays). A lost connection throws.
    private async Task<(string Message, bool AsItWas)?> DeleteFileAsync(LoadoutBayClient bay, string path, string fileName, string hash, Action<Exception> note)
    {
        var why = CardTexts.StillThereAfterDelete;
        try
        {
            await bay.DeletePathAsync(path, confirmed: true, CancellationToken.None).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (!Ps2CardReader.Lost(ex))
        {
            note(ex);
            why = ex.Message;
        }

        try
        {
            return await ThereAsync(bay, _vmcFolder, path, fileName, CancellationToken.None).ConfigureAwait(false) is { } there ? (why, Same(there, hash)) : null;
        }
        catch (LoadoutBayException ex) when (!Ps2CardReader.Lost(ex))
        {
            note(ex);
            return (ex.Message, false);
        }
    }

    /// <summary>Whether a Put it back that was refused can work when it is tried again.</summary>
    internal enum PutBackLater
    {
        /// <summary>Yes: the backup let go by another program, or a change that didn't finish put right.</summary>
        CanWork,

        /// <summary>Yes, with more room in OPL's partition: the tab then selects a card no game uses.</summary>
        WithRoom,

        /// <summary>Not while the PS2 is as it is: the game has a new card.</summary>
        NotAsItIs,

        /// <summary>Never: the backup is changed or gone, or Loadout Bay makes no file of the card's name.</summary>
        Never,
    }

    // What Put it back goes by, looked at over its connection: why it can't now, and whether it could later, or the card's bytes with
    // its backup's file, its users, and whether OPL's VMC folder isn't there, as on a partition made anew since, so it is made first.
    private async Task<(CardQuestion? Refusal, PutBackLater Later, string Backup, byte[] Image, OplCardUsersNow Users, bool NoFolder)> LookAsync(LoadoutBayClient bay, OplCardBack back, CancellationToken ct)
    {
        var users = new OplCardUsersNow(null, [], new HashSet<string>());
        (CardQuestion? Refusal, PutBackLater Later, string Backup, byte[] Image, OplCardUsersNow Users, bool NoFolder) No(CardQuestion why, PutBackLater later) => (why, later, back.File, [], users, false);
        var name = Source.SentenceName;
        var fileName = _cardName + FileExtension;
        if (!BayWire.IsFileName(fileName))
        {
            return No(CardTexts.CardBackNoName(name), PutBackLater.Never);
        }

        if (_jobs.OpenFor(Source).Count > 0)
        {
            return No(CardTexts.CardBackChangeFirst(name), PutBackLater.CanWork);
        }

        // The PS2 that answers, and its OPL partition, must be those the card was read from: another console at the same address, or
        // OPL's partition named otherwise since, waits for a Connect.
        var info = await bay.GetConsoleInfoAsync(ct).ConfigureAwait(false);
        if ((Source.Kind == CardSourceKind.OplOnHdd && Source.Key != info.ConsoleKey + "|" + _cardName) || Ps2CardReader.VmcFolderOf(info) != _vmcFolder)
        {
            return No(CardTexts.CardBackConnectAgain(name), PutBackLater.CanWork);
        }

        if (await bay.WhyOplWaitsAsync(_vmcFolder, ct).ConfigureAwait(false) is { } waits)
        {
            return No(CardTexts.CardBackNotYet(name, waits), PutBackLater.CanWork);
        }

        IReadOnlyList<BayPathEntry> there = [];
        var noFolder = false;
        try
        {
            there = await bay.ListPathAsync(_vmcFolder, allNames: true, ct).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusNotFound)
        {
            noFolder = true;
        }

        if (there.Any(entry => !entry.IsFolder && string.Equals(entry.Name, fileName, StringComparison.OrdinalIgnoreCase)))
        {
            return No(CardTexts.CardBackNewCard(back.Users is [var user, ..] ? user.Title : Source.Name, back.Saves > 0), PutBackLater.NotAsItIs);
        }

        users = await OplCardSettings.LookAsync(bay, _vmcFolder, _cardName, back.Users, back.Settings, ct).ConfigureAwait(false);
        if (users.OtherCard is { } game)
        {
            return No(CardTexts.CardBackNewCard(game, back.Saves > 0), PutBackLater.NotAsItIs);
        }

        var (file, kept, problem, busy) = OldImage(back);
        if (kept is not { } image)
        {
            return No(problem!, busy ? PutBackLater.CanWork : PutBackLater.Never);
        }

        var free = await bay.GetOplFreeBytesAsync(ct).ConfigureAwait(false);
        return image.LongLength + MemoryCardBatch.OverheadBytesPerCard > free
            ? (CardTexts.CardBackNoRoom(name, CardImage.SizeMb(image.LongLength), free, CanGrow), PutBackLater.WithRoom, file, image, users, noFolder)
            : (null, PutBackLater.CanWork, file, image, users, noFolder);
    }

    // What a write that didn't end whole left of the card is taken away again, as its backup is whole. False when it may still be
    // there: the delete failed, and its folder lists it or can't be listed.
    private async Task<bool> TakeAwayAsync(LoadoutBayClient bay, string path, string fileName, Action<Exception> note)
    {
        try
        {
            await bay.DeletePathAsync(path, confirmed: true, CancellationToken.None).ConfigureAwait(false);
            return true;
        }
        catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusNotFound)
        {
            // Nothing of its name came to be.
            return true;
        }
        catch (LoadoutBayException ex) when (!Ps2CardReader.Lost(ex))
        {
            note(ex);
        }

        try
        {
            return (await bay.ListPathAsync(_vmcFolder, allNames: true, CancellationToken.None).ConfigureAwait(false)).All(entry => entry.IsFolder || entry.Name != fileName);
        }
        catch (LoadoutBayException ex) when (!Ps2CardReader.Lost(ex))
        {
            note(ex);
            return false;
        }
    }

    // The backup made before a delete that then deleted nothing: the card is on the PS2 as it holds it, so it isn't the only copy.
    private void StillOnThePs2(WholeCardRecord? backup)
    {
        if (backup is not null)
        {
            _backups.IsBack(backup.File);
        }
    }

    // What differs now from what the question said of who uses the card: a game that uses it and wasn't named, one whose settings
    // can't be read now and could be, or fewer users; null when it is as it said.
    private CardNews? Otherwise(CardUse asked, CardUse now)
    {
        static bool Has(CardUse use, CardUser user) => use.Users.Any(other => other.Id == user.Id && other.Slot == user.Slot);
        var name = Source.SentenceName;
        var more = now.Users.Where(user => !Has(asked, user)).ToList();
        if (more.Count > 0)
        {
            return CardTexts.CardUsedNow(name, more);
        }

        var unread = now.Unread.Where(game => !asked.Unread.Contains(game)).ToList();
        return unread.Count > 0 ? CardTexts.CardUsersUnreadNow(name, unread)
            : asked.Users.All(user => Has(now, user)) ? null
            : CardTexts.CardChanged(name);
    }

    // Whether the card read whole holds the saves the question listed, each with its time; a card the list couldn't read, or
    // hadn't, says nothing.
    private static bool AsListed(CardRead listed, byte[] whole)
    {
        if (listed.State != CardState.Ready)
        {
            return true;
        }

        var now = CardImage.Read(whole, CardKind.OplOnHdd, null);
        static IEnumerable<(string Folder, DateTime? Modified)> Rows(CardRead read) => read.Saves.Select(row => (row.Folder, row.Modified)).Order();
        return now.State == CardState.Ready && Rows(now).SequenceEqual(Rows(listed));
    }

    // Those of the card's users whose settings couldn't be changed.
    private static List<CardUser> StillNaming(IReadOnlyList<CardUser> users, IReadOnlyList<(OplCardNamed File, LoadoutBayException Why)> failed) =>
        [.. users.Where(user => failed.Any(each => OplGameSettings.IsFileOf(each.File.File, user.Id) && each.File.Slots.Contains(user.Slot)))];

    // The news of a card deleted whose line couldn't be taken out of an installed game's settings; null when it could of each. Give
    // memory cards… is offered only where it sets the very line OPL reads: slot 1's, in a settings file of the usual name.
    private static CardNews? NotTakenOut(string name, IReadOnlyList<(OplCardNamed File, LoadoutBayException Why)> failed)
    {
        var told = failed.Where(each => each.File.Title is not null).ToList();
        return told.Count == 0 ? null : CardTexts.CardDeletedSettingsNot(name, [.. told.Select(each => each.File.Title!)], told[0].Why.Message, told.TrueForAll(each => each.File.Slots.Contains(0) && OplGameSettings.IsUsualFile(each.File.File)));
    }

    // Put it back, or, for a card whose file's name Loadout Bay makes no file of, the backup in its place.
    private CardNewsLink LinkTo(WholeCardRecord backup) =>
        BayWire.IsFileName(_cardName + FileExtension) && OplCardBack.Of(backup) is { } back
            ? PutBackLink(back)
            : new CardNewsLink(CardNewsLinkKind.OpenBackup, CardTexts.OpenTheBackupLink) { File = backup.File };

    // The room free in OPL's partition, where game cards go; null when it can't be read, which only leaves it out of the news.
    private static async Task<long?> FreeAsync(LoadoutBayClient bay, Action<Exception> note)
    {
        try
        {
            return await bay.GetOplFreeBytesAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex)
        {
            note(ex);
            return null;
        }
    }

    // The installed games a record names, as users.
    private static List<CardUser> UsersOf(IReadOnlyList<OplCardNamed> files)
    {
        var users = new List<CardUser>();
        foreach (var file in files)
        {
            if (file.Title is { } title && OplGameSettings.TryIdOf(file.File, out var id))
            {
                users.AddRange(file.Slots.Select(slot => new CardUser(id, title, slot)));
            }
        }

        return users;
    }

    /// <summary>Loadout Bay's failure as these news say it, with the next step for a PS2 that didn't answer in time.</summary>
    internal static string Why(LoadoutBayException ex) => CardTexts.TimedOut(ex) && !ex.OnButSilent ? CardTexts.Ps2DidntAnswer : ex.Message;
}

/// <summary>
/// What Put it back needs of OPL's card that isn't on the PS2's hard disk any more, by the record of its whole-card backup
/// (<see cref="Of"/>): the card's name, the backup and the SHA-256 of the card as it was on the PS2 (null for an older record), how
/// many saves it has, and, where Delete this card… made the backup, who used it and what taking it out of their settings changed.
/// </summary>
public sealed record OplCardBack(string CardName, string File, string? Hash, int Saves, IReadOnlyList<CardUser> Users, IReadOnlyList<OplCardSettingsChange> Settings)
{
    /// <summary>When that backup was made, by which it is found again once the saves folder was moved in Settings.</summary>
    internal DateTimeOffset Made { get; init; }

    /// <summary>What Put it back needs of a card by its whole-card backup, for the news' link and the backup's own command alike; null for a backup of any other card.</summary>
    public static OplCardBack? Of(WholeCardRecord backup)
    {
        ArgumentNullException.ThrowIfNull(backup);
        return backup.Source.OplCardName is { } name ? new OplCardBack(name, backup.File, backup.ImageHash, backup.Saves, backup.UsedBy?.Users ?? [], backup.UsedBy?.Settings ?? []) { Made = backup.Made } : null;
    }

    /// <summary>False for a card whose file's name Loadout Bay makes no file of, so it can't go back.</summary>
    internal bool CanBeMade => BayWire.IsFileName(CardName + ".bin");

    /// <summary>True when Give memory cards… would set this very card for its one user, its name the one OPL gives that game's card in slot 1.</summary>
    internal bool GivenBack => Users is [{ Slot: 0 } user] && CardNames.Same(Vmc.OplVmcGroups.CardName(user.Id), CardName);
}

/// <summary>Who used OPL's card on the PS2's hard disk as Delete this card… backed it up, and the lines of the settings files that named it, kept with that backup's record for Put it back….</summary>
public sealed record OplCardUsedBy(IReadOnlyList<CardUser> Users, IReadOnlyList<OplCardSettingsChange> Settings);
