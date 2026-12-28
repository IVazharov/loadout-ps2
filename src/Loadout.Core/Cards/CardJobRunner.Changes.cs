using Loadout.Bay;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>The card job runner's other changes to a card: Delete…, Restore… and Format….</summary>
public sealed partial class CardJobRunner
{
    // Delete…: the saves backed up first, read back, then those "for good" after their question, in one change.
    private async Task<CardNews> DeleteAsync(DeleteChoice choice, Func<CardQuestion, Task<int?>> ask, Run run)
    {
        var on = choice.On;
        if (on.CantTake is not null)
        {
            throw new ArgumentException("A card that can't take saves isn't changed.", nameof(choice));
        }

        var name = on.Card.Source.SentenceName;
        var kind = on.Card.Kind;

        // C13-14: a save Loadout can't delete is never sent to the card.
        if (choice.Readable.Concat(choice.ForGood).FirstOrDefault(row => !row.CanDelete) is { } stuck)
        {
            return CardTexts.NothingDone(CardWork.Delete, CardTexts.CantDeleteSave(Title(stuck), stuck.Problem));
        }

        var all = choice.Readable.Count + choice.ForGood.Count;
        var leftOut = new LeftOut(choice.Readable.Select(row => row.Folder));
        var readable = new List<SaveRow>();
        foreach (var row in choice.Readable)
        {
            if (WhyNot(row) is { } why)
            {
                leftOut.Add(row.Folder, CardTexts.LeftOutNow(Title(row), CardTexts.CantBackItUp(why)));
            }
            else
            {
                readable.Add(row);
            }
        }

        run.Tell(CardTexts.DeleteBusy(name, kind, Math.Min(1, all), all, all - choice.ForGood.Count));
        var (reads, news) = await ReadFirstAsync(on, [.. readable.Select(row => row.Folder)], CardWork.Delete, all, run).ConfigureAwait(false);
        if (reads is null)
        {
            return news!;
        }

        var units = new List<Unit>();
        var deleted = new List<SaveRow>();
        var incomplete = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in readable)
        {
            var title = Title(row);
            var read = reads.GetValueOrDefault(row.Folder);
            if (_backups.ToKeep(read) is not { Folders.Count: 0 } save)
            {
                leftOut.Add(row.Folder, CardTexts.LeftOutNow(title, CardTexts.CantBackItUp(read?.Save is not null ? CardTexts.HoldsFolder : read?.Problem)));
                continue;
            }

            try
            {
                // A save known to be incomplete is backed up marked so, and is never put back.
                if (_backups.IsIncomplete(save))
                {
                    incomplete.Add(row.Folder);
                }

                units.Add(new Unit(title, row.Folder, null, _backups.BackUp(save, on.Card.Source, null).File) { Hash = save.ContentHash });
                deleted.Add(row);
            }
            catch (SaveBackupException ex)
            {
                run.Note(on.Card, ex);
                return CardTexts.BackupFailed(BackupFirst.Delete, title, CardTexts.WindowsFailure(ex, CardTexts.SavesBackupsFolder) ?? ex.Message);
            }
        }

        var backedUp = units.Count;
        WholeCardRecord? whole = null;
        if (choice.ForGood.Count > 0)
        {
            // The plan's own "for good" question was answered already; the runner's gives 0 for Delete for good, 1 for its third
            // button, Back up the whole card first, and none for Cancel.
            var wholeFirst = choice.BackUpWholeFirst;
            var go = choice.ForGoodQuestion is null;
            if (!wholeFirst && choice.ForGoodQuestion is { } asked)
            {
                var answer = await ask(asked).ConfigureAwait(false);
                wholeFirst = answer == 1 && asked.Alternate is not null;
                go = answer == 0;
            }

            if (wholeFirst)
            {
                // The whole card backed up, then the question asked again; nothing deleted before. It says the backup holds
                // the saves only once each is found in it, by its content; else it claims
                // no backup of those it can't find there, and names only the others as kept.
                var (made, read, failed) = await BackUpWholeForAsync(on, all, run).ConfigureAwait(false);
                if (made is null)
                {
                    return failed!;
                }

                whole = made;
                var forGood = choice.ForGoodAsked ?? choice.ForGoodQuestion!;
                var held = WholeBackupHolds(made.File, read!, choice.ForGood, fromReads: on.Card.Kind is CardKind.Ps2Slot or CardKind.Pcsx2Folder);
                var notKept = choice.ForGood.Where(row => !held.Contains(row.Folder)).ToList();
                var again = notKept.Count == 0
                    ? CardTexts.ForGoodWithWholeBackup(forGood, made.CardName, made.Made)
                    : CardTexts.ForGoodNotInWholeBackup(
                        forGood,
                        [.. choice.ForGood.Where(row => held.Contains(row.Folder)).Select(row => Title(row))],
                        [.. notKept.Select(row => Title(row))],
                        made.CardName,
                        made.Made);
                go = await ask(again).ConfigureAwait(false) == 0;
            }

            if (go)
            {
                units.AddRange(choice.ForGood.Select(row => new Unit(Title(row), row.Folder, null, null)));
                deleted.AddRange(choice.ForGood);
            }
        }

        if (units.Count == 0)
        {
            // Call 6: the whole card backed up, and then nothing deleted, says the backup was made.
            return whole is not null ? WholeCardMade(name, whole)
                : leftOut.Count > 0 ? CardTexts.NothingDone(CardWork.Delete, leftOut.Text)
                : CardTexts.Stopped(CardWork.Delete, [], all);
        }

        if (kind != CardKind.Ps2Slot)
        {
            run.Tell(CardTexts.WritingImage(name, kind, on.Drive, Pcsx2Running()));
        }

        var outcome = await ChangeAsync(
            on.Card,
            units,
            step => kind == CardKind.Ps2Slot ? CardTexts.DeleteBusy(name, kind, Ordinal(step), step.Of, backedUp) : null,
            run,
            run.Ct).ConfigureAwait(false);
        Gone(on.Card, units, outcome.Done);
        if (outcome.Failure is { } failure)
        {
            return outcome.Cancelled
                ? CardTexts.Stopped(CardWork.Delete, [.. units.Take(outcome.Done).Select(unit => unit.Title)], units.Count)
                : Failed(failure, on, CardWork.Delete, units, outcome.Done, null);
        }

        // One save deleted with its backup made first can be put back from the news, but for one known to be
        // incomplete, whose backup Restore… never offers. Of several, those backed up first
        // (but such a one) are put back together when there are two or more.
        int? free = on.Read.FreeKb is { } kb ? kb + deleted.Sum(row => row.Kb) : null;
        // Such a one is told as Back up tells it.
        var told = CardTexts.Deleted(units.Count, name, free, backedUp);
        var apart = units.Where(unit => incomplete.Contains(unit.Folder)).Select(unit => unit.Title).ToList();
        told = apart.Count == 0 ? told : told with { Detail = told.Detail + " " + CardTexts.KeptApart(apart, alone: units.Count == 1) };
        var done = With(told, leftOut.Sentences, warns: true);
        var back = units.Where(unit => unit.Backup is not null && unit.Hash is not null && !incomplete.Contains(unit.Folder)).ToList();
        return units is [{ Backup: not null } one] && !incomplete.Contains(one.Folder)
            ? done with { Link = new CardNewsLink(CardNewsLinkKind.PutBack, CardTexts.PutItBackLink) { Card = on.Card.Source, Folder = one.Folder } }
            : units.Count > 1 && back.Count > 1
                ? done with
                {
                    Link = new CardNewsLink(CardNewsLinkKind.PutThemBack, CardTexts.PutThemBackLink)
                    {
                        Card = on.Card.Source,
                        Saves = [.. back.Select(unit => (unit.Folder, unit.Hash!))],
                        Others = [.. units.Where(unit => !back.Contains(unit)).Select(unit => (unit.Title, ForGood: unit.Backup is null))],
                    },
                }
                : done;
    }

    // Restore…: the backup read, the save there now compared by hash, backed up first and replaced, as one change.
    private async Task<CardNews> RestoreAsync(RestoreChoice choice, Run run)
    {
        var (card, record) = (choice.Card, choice.Backup);
        if (!card.Card.Source.Is(record.Source))
        {
            throw new ArgumentException("A backup goes back only to the card it came from.", nameof(choice));
        }

        if (card.CantTake is not null)
        {
            throw new ArgumentException("A card that can't take saves isn't changed.", nameof(choice));
        }

        var name = card.Card.Source.SentenceName;
        var kind = card.Card.Kind;
        var row = card.Read.Saves.FirstOrDefault(each => each.Folder == record.Folder);
        var title = SaveNames.RestoreTitle(row, [record, .. _backups.Of(record.Folder, record.Source)], TitleOf);

        // No trim takes the backup while this runs: the save on the card, backed up first, may push it out, and the write fail.
        using var used = _backups.Use((record.Folder, record.ContentHash));
        SaveContent save;
        try
        {
            save = _backups.Read(record);
        }
        catch (InvalidDataException ex)
        {
            return CardTexts.NothingDone(CardWork.Restore, ex.Message);
        }

        // The rules judge the backup by its own files, which its record doesn't hold.
        if (RulesLeaveOut(card, save) is { } rule)
        {
            return CardTexts.NothingDone(CardWork.Restore, CardTexts.LeftOutNow(title, rule));
        }

        run.Tell(CardTexts.RestoreBusy(title, name, kind));
        SaveContent? there = null;
        if (row is not null)
        {
            if (!row.CanDelete)
            {
                return CardTexts.NothingDone(CardWork.Restore, CardTexts.CantDeleteSave(title, row.Problem));
            }

            if (ThereProblem(row) is not null)
            {
                return CardTexts.NothingDone(CardWork.Restore, CardTexts.LeftOutNow(title, CardTexts.ThereNotBackedUp));
            }

            if (row.ContentHash is { } hash && string.Equals(hash, save.ContentHash, StringComparison.OrdinalIgnoreCase))
            {
                return CardTexts.RestoreSame(title, record.Saved, name);
            }

            var (reads, news) = await ReadFirstAsync(card, [row.Folder], CardWork.Restore, 1, run).ConfigureAwait(false);
            if (reads is null)
            {
                return news!;
            }

            var read = reads.GetValueOrDefault(row.Folder);
            if (_backups.ToKeep(read) is not { Folders.Count: 0 } now)
            {
                run.Note(card.Card, read);
                return CardTexts.NothingDone(CardWork.Restore, CardTexts.LeftOutNow(title, CardTexts.ThereNotBackedUpFor(read)));
            }

            if (string.Equals(now.ContentHash, save.ContentHash, StringComparison.OrdinalIgnoreCase))
            {
                return CardTexts.RestoreSame(title, record.Saved, name);
            }

            there = now;
        }

        // On a memory card in the PS2 a restore is a delete then a write: the backup must fit in the room the delete leaves.
        if (kind == CardKind.Ps2Slot && card.Read.FreeKb is { } free)
        {
            var needed = CardRoom.NeededKb(Sizes(save), realCard: true);
            var room = free + (row?.Kb ?? 0);
            if (needed > room)
            {
                return CardTexts.NoRoom(name, CardWork.Restore, title, needed, room, 0);
            }
        }

        Unit unit;
        if (there is null)
        {
            unit = new Unit(title, record.Folder, save, null) { Restores = true };
        }
        else
        {
            try
            {
                unit = new Unit(title, record.Folder, save, _backups.BackUp(there, card.Card.Source, null).File) { ReplacedSaved = there.Modified, Restores = true, Hash = there.ContentHash };
            }
            catch (SaveBackupException ex)
            {
                run.Note(card.Card, ex);
                return CardTexts.BackupFailed(BackupFirst.Replace, title, CardTexts.WindowsFailure(ex, CardTexts.SavesBackupsFolder) ?? ex.Message);
            }
        }

        var outcome = await ChangeAsync(card.Card, [unit], _ => CardTexts.RestoreBusy(title, name, kind), run, run.Ct).ConfigureAwait(false);
        if (outcome.Failure is { } failure)
        {
            var news = outcome.Cancelled ? CardTexts.Stopped(CardWork.Restore, [], 1) : Failed(failure, card, CardWork.Restore, [unit], outcome.Done, null);
            var gone = await GoneAsync(card.Card, [unit], failure).ConfigureAwait(false);
            run.Wrote |= gone.Count > 0;
            return With(news, gone, warns: false);
        }

        return CardTexts.Restored(title, record.Saved, name, replaced: there is not null);
    }

    // Put them back: each backup a delete of several made put back on its card as
    // Restore… puts back a save no longer there, in one change: no trim takes those backups meanwhile, each is read and judged
    // by its own files' rules, and a write cut short is asked of as a restore. A save on the card again is left out, never
    // replaced, as is one whose backup doesn't read, that the rules leave out, or that the room on a memory card in the PS2
    // left by those before it doesn't hold; the news says how many came back, and which didn't and why, the plan's first.
    private async Task<CardNews> PutBackAsync(PutBackChoice choice, Run run)
    {
        var card = choice.Card;
        if (choice.Backups.Any(record => !card.Card.Source.Is(record.Source)))
        {
            throw new ArgumentException("A backup goes back only to the card it came from.", nameof(choice));
        }

        if (card.CantTake is not null)
        {
            throw new ArgumentException("A card that can't take saves isn't changed.", nameof(choice));
        }

        var name = card.Card.Source.SentenceName;
        var kind = card.Card.Kind;
        var leftOut = new LeftOut(choice.Backups.Select(record => record.Folder));
        using var used = _backups.Use([.. choice.Backups.Select(record => (record.Folder, record.ContentHash))]);
        var units = new List<Unit>();
        var free = card.Read.FreeKb;
        foreach (var record in choice.Backups)
        {
            var row = card.Read.Saves.FirstOrDefault(each => each.Folder == record.Folder);
            var title = SaveNames.RestoreTitle(row, [record, .. _backups.Of(record.Folder, record.Source)], TitleOf);
            if (row is not null)
            {
                leftOut.Add(record.Folder, CardTexts.LeftOutNow(title, CardTexts.OnCardAgain(name)));
                continue;
            }

            SaveContent save;
            try
            {
                save = _backups.Read(record);
            }
            catch (InvalidDataException ex)
            {
                leftOut.Add(record.Folder, CardTexts.LeftOutNow(title, ex.Message));
                continue;
            }

            if (RulesLeaveOut(card, save) is { } rule)
            {
                leftOut.Add(record.Folder, CardTexts.LeftOutNow(title, rule));
                continue;
            }

            // On a memory card in the PS2 each is a write: it must fit in the room the ones before it leave.
            if (kind == CardKind.Ps2Slot && free is { } room)
            {
                var needed = CardRoom.NeededKb(Sizes(save), realCard: true);
                if (needed > room)
                {
                    leftOut.Add(record.Folder, CardTexts.LeftOutNow(title, CardTexts.PutBackNoRoom(needed, room, perGame: false)));
                    continue;
                }

                free = room - needed;
            }

            units.Add(new Unit(title, record.Folder, save, null) { Restores = true });
        }

        IReadOnlyList<string> sentences = [.. choice.LeftOut, .. leftOut.Sentences];
        if (units.Count == 0)
        {
            return CardTexts.NothingDone(CardWork.Restore, string.Join(" ", sentences));
        }

        run.Tell(CardTexts.PutBackBusy(name, kind, 1, units.Count));
        var outcome = await ChangeAsync(card.Card, units, step => CardTexts.PutBackBusy(name, kind, Ordinal(step), step.Of), run, run.Ct).ConfigureAwait(false);
        if (outcome.Failure is { } failure)
        {
            var news = outcome.Cancelled
                ? CardTexts.Stopped(CardWork.Restore, [.. units.Take(outcome.Done).Select(unit => unit.Title)], units.Count)
                : Failed(failure, card, CardWork.Restore, units, outcome.Done, null);
            return With(news, await GoneAsync(card.Card, units, failure).ConfigureAwait(false), warns: false);
        }

        return With(CardTexts.PutBack(units.Count, units.Count + sentences.Count, name), sentences, warns: true);
    }

    // Format…: the whole card backed up first and read back, the second question when saves couldn't be read, then the
    // format, which can't be stopped. A memory card in the PS2 is backed up when the page's read holds saves, as RealCard
    // formats only a card whose top folder is as that read found it. Any other card checks nothing against that read, so it
    // is read whole again right before the format, and backed up when that read holds anything: what is backed up is what
    // is formatted, whatever was put on it since the page's read.
    private async Task<CardNews> FormatAsync(FormatChoice choice, Func<CardQuestion, Task<int?>> ask, Run run)
    {
        if (choice.Verdict.Refusal is not null)
        {
            throw new ArgumentException("Format… is refused on this card.", nameof(choice));
        }

        var card = choice.Card;
        var name = card.Card.Source.SentenceName;
        var image = card.Card.Kind != CardKind.Ps2Slot;
        string? backupFile = null;
        string? sign = null;
        if (image || card.Read is { State: CardState.Ready, Saves.Count: > 0 })
        {
            var (whole, failure) = await ReadWholeAsync(card, run).ConfigureAwait(false);
            if (whole is null)
            {
                return failure switch
                {
                    OperationCanceledException => CardTexts.FormatStopped(name),
                    CardChangedException => CardTexts.CardChanged(name),
                    CardSameNamesException => CardTexts.FormatSameNames(name),
                    _ when CardGoneBeforeFormat(failure!, card) is { } gone => gone,
                    _ => CardTexts.FormatNotRead(name, failure!.Message),
                };
            }

            // A card on this PC is formatted only while it is still the card read here.
            sign = whole.Sign;
            if (!image || CardImage.HoldsAnything(whole))
            {
                try
                {
                    backupFile = _backups.BackUpWholeCard(whole.Image, card.Card.Source, whole.Saves, WholeCardReason.BeforeFormat).File;
                }
                catch (SaveBackupException ex)
                {
                    run.Note(card.Card, ex);
                    return CardTexts.BackupFailed(BackupFirst.Format, name, CardTexts.WindowsFailure(ex, CardTexts.SavesBackupsFolder) ?? ex.Message);
                }

                if (whole.Unread.Count > 0)
                {
                    var read = Math.Max(0, whole.Saves - whole.Unread.Count);
                    if (await ask(CardTexts.FormatAnywayQuestion(name, read, whole.Saves, [.. whole.Unread.Select(save => save.Title)])).ConfigureAwait(false) is null)
                    {
                        return CardTexts.FormatCancelled(name, read);
                    }
                }
            }
        }

        if (run.Ct.IsCancellationRequested)
        {
            return CardTexts.FormatStopped(name);
        }

        run.Tell(CardTexts.Formatting(name, card.Card.Kind, Pcsx2Running()));
        try
        {
            await card.Card.FormatAsync(backupFile, sign, CancellationToken.None).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (run.Ct.IsCancellationRequested)
        {
            // The format takes no Cancel: only the card's connection, still waiting for Loadout Bay's turn, does (F5), before
            // anything is sent, so nothing changed.
            return CardTexts.FormatStopped(name);
        }
        catch (Exception ex) when (Failure(ex))
        {
            run.Note(card.Card, ex);
            return FormatFailed(ex, card, backupFile is not null);
        }

        // The whole-card backup made first is opened from the news.
        var formatted = CardTexts.Formatted(name, backupFile);
        return backupFile is null ? formatted : formatted with { Link = new CardNewsLink(CardNewsLinkKind.OpenBackup, CardTexts.OpenTheBackupLink) { File = backupFile } };
    }

    // The whole card a "for good" delete is on backed up first, as Back up the whole card does, with the
    // card as it was read for it, or the news that ends the delete when it can't be (nothing deleted).
    private async Task<(WholeCardRecord? Made, byte[]? Read, CardNews? Failed)> BackUpWholeForAsync(CardTarget card, int of, Run run)
    {
        var name = card.Card.Source.SentenceName;
        var (whole, failure) = await ReadWholeAsync(card, run).ConfigureAwait(false);
        if (whole is null)
        {
            return (null, null, failure switch
            {
                OperationCanceledException => CardTexts.Stopped(CardWork.Delete, [], of),
                CardChangedException => CardTexts.CardChanged(name),
                CardSameNamesException => CardTexts.WholeCardSameNames(name),
                _ when CardGone(failure!, card, CardWork.Delete, 0, of) is { } gone => gone,
                _ => CardTexts.WholeCardNotRead(name, failure!.Message),
            });
        }

        try
        {
            return (_backups.BackUpWholeCard(whole.Image, card.Card.Source, whole.Saves, WholeCardReason.Asked), whole.Image, null);
        }
        catch (SaveBackupException ex)
        {
            run.Note(card.Card, ex);
            return (null, null, CardTexts.WholeCardNotBackedUp(name, CardTexts.WindowsFailure(ex, CardTexts.SavesBackupsFolder) ?? ex.Message));
        }
    }

    // The folders of the saves to delete for good that the whole-card backup in file is
    // found to hold, by the backup's own read: its file read back from this PC as a card, the save's folder at its top, and
    // what it holds the save's own, by its hash where the card's read gave one (the save there must read whole with it).
    // Else, on a card image, by the backup being the card's whole read (wholeRead) byte for byte, the image's own bytes, so
    // the folder there is the card's as it was read, whatever reads of it; and on a card whose whole read is built from the
    // saves that read (fromReads: a memory card's, a folder card's), by the folder there holding the same tree as the card's
    // own listing of the save (SaveRow.Tree: every file's name and size, every folder inside it), so a folder the build left out is never claimed. A backup that doesn't read back holds none.
    private static HashSet<string> WholeBackupHolds(string file, byte[] wholeRead, IReadOnlyList<SaveRow> rows, bool fromReads)
    {
        var held = new HashSet<string>(StringComparer.Ordinal);
        byte[] bytes;
        McImage backup;
        HashSet<string> tops;
        try
        {
            bytes = File.ReadAllBytes(file);
            backup = McImage.Open(bytes);
            tops = backup.List(string.Empty).Where(entry => entry.IsFolder).Select(entry => entry.Name).ToHashSet(StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return held;
        }

        bool? asRead = null;
        McImage? read = null;
        foreach (var row in rows.Where(row => tops.Contains(row.Folder)))
        {
            bool holds;
            if (row.ContentHash is { } hash)
            {
                try
                {
                    holds = string.Equals(backup.ReadSave(row.Folder).ContentHash, hash, StringComparison.OrdinalIgnoreCase);
                }
                catch (IOException)
                {
                    holds = false;
                }
            }
            else if (fromReads)
            {
                // M1: and each file's bytes, read back from the backup's file, the card's read's.
                holds = row.Tree is { } tree && SameTree(backup, row.Folder, tree) && SameAsRead(backup, read ??= OpenRead(wholeRead), row.Folder);
            }
            else
            {
                asRead ??= SameCard(bytes, wholeRead);
                holds = asRead.Value;
            }

            if (holds)
            {
                held.Add(row.Folder);
            }
        }

        return held;
    }

    // The card's whole read as a card, for SameAsRead; null for one that doesn't open.
    private static McImage? OpenRead(byte[] wholeRead)
    {
        try
        {
            return McImage.Open(wholeRead);
        }
        catch (McFormatException)
        {
            return null;
        }
    }

    // Whether a save in a whole-card backup holds the bytes the card's read gave it, every file in it and its folders (M1).
    private static bool SameAsRead(McImage backup, McImage? read, string folder)
    {
        if (read is null)
        {
            return false;
        }

        try
        {
            return string.Equals(backup.ReadSave(folder).ContentHash, read.ReadSave(folder).ContentHash, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or McFormatException)
        {
            return false;
        }
    }

    // Whether a save's folder in a whole-card backup holds the tree the card listed for it, every name and size (J4).
    private static bool SameTree(McImage backup, string folder, IReadOnlyList<SaveTreeEntry> tree)
    {
        var found = new List<SaveTreeEntry>();
        try
        {
            List(folder, string.Empty);
        }
        catch (Exception ex) when (ex is IOException or McFormatException)
        {
            return false;
        }

        static IOrderedEnumerable<SaveTreeEntry> Sorted(IEnumerable<SaveTreeEntry> entries) => entries.OrderBy(entry => entry.Path, StringComparer.Ordinal);
        return Sorted(found).SequenceEqual(Sorted(tree));

        void List(string at, string below)
        {
            foreach (var entry in backup.List(at))
            {
                if (entry.IsFolder)
                {
                    found.Add(new SaveTreeEntry(below + entry.Name + "/", null));
                    List(at + "/" + entry.Name, below + entry.Name + "/");
                }
                else
                {
                    found.Add(new SaveTreeEntry(below + entry.Name, entry.Size));
                }
            }
        }
    }

    // Whether a whole-card backup's bytes are the card's whole read, as BackUpWholeCard keeps it (with each page's ECC).
    private static bool SameCard(byte[] backup, byte[] wholeRead)
    {
        try
        {
            return backup.AsSpan().SequenceEqual(McImage.WithEcc(wholeRead));
        }
        catch (McFormatException)
        {
            return false;
        }
    }

    // Call 6: the whole card backed up before a "for good" delete that then deleted nothing, with its Show in folder link.
    private static CardNews WholeCardMade(string card, WholeCardRecord whole) =>
        CardTexts.WholeCardBackedUp(card, whole.CardName, whole.Made) with
        {
            Link = new CardNewsLink(CardNewsLinkKind.ShowInFolder, CardTexts.ShowInFolderNewsLink) { File = whole.File },
        };

    // The same for Format…, its backup's read or the card's opening (CardGone): another PS2, or M19 for a drive taken out before the
    // format began; null for any other failure or card.
    private static CardNews? CardGoneBeforeFormat(Exception ex, CardTarget card) => ex switch
    {
        OtherPs2Exception other => CardTexts.AnotherPs2(other),
        CardTakenOutException { BeforeChange: true } when card.Card.Kind == CardKind.OplOnDrive =>
            CardTexts.DriveTakenOutBeforeFormat(card.Drive ?? card.Card.Source.SentenceName, card.Card.Source.SentenceName),
        _ => null,
    };

    // A format's failure as its news.
    private static CardNews FormatFailed(Exception ex, CardTarget card, bool backedUp)
    {
        var name = card.Card.Source.SentenceName;
        return ex switch
        {
            CardTakenOutException when card.Card.Source.Slot is { } slot => CardTexts.FormatTakenOut(slot),
            _ when CardGoneBeforeFormat(ex, card) is { } gone => gone,
            CardTakenOutException when card.Card.Kind == CardKind.OplOnDrive => CardTexts.DriveTakenOutWriting(card.Drive ?? name, name),
            CardChangedException { Held: true } held => CardTexts.CardHeld(name, held.Message),
            CardChangedException => CardTexts.CardChanged(name),
            BayGuardException guard => CardTexts.GuardRefused(guard.Reason),
            CardWriteFailedException failed => failed.News,
            SaveBackupException backup => CardTexts.BackupFailed(BackupFirst.Format, name, backup.Message),

            // J3: lost while the card was only looked at, before the format was sent: it wasn't formatted.
            CardReadLostException lost => CardTexts.NotFormattedLost(name, lost, backedUp),
            _ when Lost(ex) => CardTexts.FormatConnectionLost(name, card.Card.Kind),
            _ => CardTexts.FormatFailed(name, ex.Message, backedUp),
        };
    }
}
