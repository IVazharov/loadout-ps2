using Loadout.Bay;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>The card job runner's backups and ways out: Back up, Back up the whole card, Delete backups…, Delete this backup…, and leaving a change that didn't finish.</summary>
public sealed partial class CardJobRunner
{
    // Back up: each save read and backed up, unless its newest backup is the same; one that can't be is told in the automatic
    // backup's words, and the others go on. A save known to be incomplete is backed up marked so, kept apart from its whole
    // backups, and the news says so.
    private async Task<CardNews> BackUpAsync(BackUpChoice choice, Run run)
    {
        var card = choice.From.Card;
        var name = card.Source.SentenceName;
        var shown = FolderShown();
        var count = choice.Saves.Count;
        var failed = new List<(string Title, string Card, string Message)>();
        var readable = new List<SaveRow>();
        var titles = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in choice.Saves)
        {
            if (WhyNot(row) is { } why)
            {
                failed.Add((Title(row), name, why));
            }
            else if (titles.TryAdd(row.Folder, Title(row)))
            {
                readable.Add(row);
            }
        }

        var done = new List<string>();
        var apart = new List<string>();
        var same = new List<(string Title, SaveContent Save, string File)>();
        var handled = failed.Count;
        run.Tell(CardTexts.BackUpBusy(count, name, shown, Math.Min(handled + 1, count)));
        try
        {
            await card.ReadSavesAsync(
                [.. readable.Select(row => row.Folder)],
                read =>
                {
                    var title = titles.GetValueOrDefault(read.Folder) ?? BayWire.NameText(read.Folder);
                    if (_backups.ToKeep(read) is not { Folders.Count: 0 } save)
                    {
                        failed.Add((title, name, read.Save is null ? read.Problem ?? string.Empty : CardTexts.HoldsFolder));
                    }
                    else
                    {
                        // What a copy cut short left is backed up marked (BackUpSave marks it): never among the save's newest 5
                        // nor its first, never offered back (call 2, I1).
                        var incomplete = _backups.IsIncomplete(save);
                        try
                        {
                            var outcome = _backups.BackUp(save, card.Source, null);
                            done.Add(title);
                            if (incomplete)
                            {
                                apart.Add(title);
                            }

                            if (outcome.Same)
                            {
                                same.Add((title, save, outcome.File));
                            }
                        }
                        catch (SaveBackupException ex)
                        {
                            failed.Add((title, name, ex.Message));
                        }
                    }

                    handled++;
                    run.Tell(CardTexts.BackUpBusy(count, name, shown, Math.Min(handled + 1, count)));
                    return Task.CompletedTask;
                },
                run.Ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (run.Ct.IsCancellationRequested)
        {
            return CardTexts.Stopped(CardWork.BackUp, done, count);
        }
        catch (Exception ex) when (Failure(ex))
        {
            run.Note(card, ex);
            return CardGone(ex, choice.From, CardWork.BackUp, done.Count, count) ?? CardTexts.JobFailed(CardWork.BackUp, ex.Message, done, count);
        }

        var news = failed.Count > 0 ? CardTexts.SavesNotBackedUp(failed, othersDone: done.Count > 0)
            : done.Count > 0 && same.Count == done.Count
                ? same is [var one] ? CardTexts.AlreadyBackedUp(one.Title, SavedOf(one.Save, card.Source, one.File)) : CardTexts.AlreadyBackedUpSeveral()
            : CardTexts.BackedUp(done.Count, shown);
        return apart.Count == 0 ? news : news with { Detail = news.Detail + " " + CardTexts.KeptApart(apart, alone: count == 1) };
    }

    // When the save a backup holds was saved, as its file is named: the backup's record's, else the save's.
    private DateTime SavedOf(SaveContent save, CardSource source, string file) =>
        _backups.Of(save.Folder, source).FirstOrDefault(record => string.Equals(Path.GetFullPath(record.File), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase))?.Saved
        ?? save.Modified;

    // Back up the whole card: read as a .ps2 and kept under WHOLE-CARD BACKUPS; the saves it couldn't read are told.
    private async Task<CardNews> BackUpWholeAsync(BackUpWholeChoice choice, Run run)
    {
        var card = choice.Card;
        var name = card.Card.Source.SentenceName;
        var (whole, failure) = await ReadWholeAsync(card, run).ConfigureAwait(false);
        if (whole is null)
        {
            return failure switch
            {
                OperationCanceledException => CardTexts.Stopped(CardWork.BackUp, [], card.Read.Saves.Count),
                CardChangedException => CardTexts.CardChanged(name),
                CardSameNamesException => CardTexts.WholeCardSameNames(name),
                _ when CardGone(failure!, card, CardWork.BackUp, 0, card.Read.Saves.Count) is { } gone => gone,
                _ => CardTexts.WholeCardNotRead(name, failure!.Message),
            };
        }

        int apart;
        IReadOnlyList<(string Title, string Why)> unread;
        try
        {
            (apart, unread) = await KeepPartsApartAsync(card.Card, whole, run).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (run.Ct.IsCancellationRequested)
        {
            return CardTexts.Stopped(CardWork.BackUp, [], card.Read.Saves.Count);
        }

        WholeCardRecord record;
        try
        {
            record = _backups.BackUpWholeCard(whole.Image, card.Card.Source, whole.Saves, WholeCardReason.Asked);
        }
        catch (SaveBackupException ex)
        {
            run.Note(card.Card, ex);
            return CardTexts.WholeCardNotBackedUp(name, CardTexts.WindowsFailure(ex, CardTexts.SavesBackupsFolder) ?? ex.Message);
        }

        // Its file is shown in File Explorer from the news.
        var othersDone = whole.Saves > whole.Unread.Count;
        var news = whole.Unread.Count == 0 ? CardTexts.WholeCardBackedUp(name, record.CardName, record.Made)
            : apart > 0 ? CardTexts.WholeCardBackedUpApart(name, record.CardName, record.Made, unread, othersDone, apart)
            : CardTexts.WholeCardBackedUpWithout(name, record.CardName, record.Made, unread, othersDone);
        return news with { Link = new CardNewsLink(CardNewsLinkKind.ShowInFolder, CardTexts.ShowInFolderNewsLink) { File = record.File } };
    }

    // The saves a whole card's read left out as they came short, but known to be incomplete:
    // nothing is wrong with the card, and its backup can't hold a part, so each is read again as Back up reads it and kept apart
    // as the automatic backup keeps it. How many, and the others left out, with why; also one that can't be read or kept now.
    private async Task<(int Apart, IReadOnlyList<(string Title, string Why)> Unread)> KeepPartsApartAsync(ICard card, WholeRead whole, Run run)
    {
        var noted = whole.Short.Where(each => _backups.HasIncomplete(each.Folder)).ToDictionary(each => each.Folder, each => each.At, StringComparer.Ordinal);
        var kept = new HashSet<int>();
        if (noted.Count > 0)
        {
            try
            {
                await card.ReadSavesAsync(
                    [.. noted.Keys],
                    read =>
                    {
                        if (read.Save is null && _backups.ToKeep(read) is { } part)
                        {
                            _backups.BackUpUnlessKept(part, card.Source, null);
                            kept.Add(noted[read.Folder]);
                        }

                        return Task.CompletedTask;
                    },
                    run.Ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is SaveBackupException || Failure(ex))
            {
                run.Note(card, ex);
            }
        }

        return (kept.Count, [.. whole.Unread.Where((_, at) => !kept.Contains(at))]);
    }

    // Delete backups…: every backup of the saves, for good.
    private CardNews DeleteBackups(DeleteBackupsChoice choice)
    {
        try
        {
            _backups.Delete(choice.Saves);
        }
        catch (SaveBackupException ex)
        {
            return CardTexts.BackupsNotDeleted(ex.Message, someDeleted: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CardTexts.BackupsNotDeleted(ex.Message, someDeleted: true);
        }

        return CardTexts.BackupsDeleted([.. choice.Saves.Select(save => save.Title)], choice.Saves.Sum(save => save.Count));
    }

    // Keep a backup…: the mark on its record, and nothing else; no file is written or deleted.
    private CardNews KeepBackup(KeepBackupChoice choice)
    {
        try
        {
            return _backups.Keep(choice.Backup, choice.Keep)
                ? CardTexts.BackupKept(choice.Title, choice.Backup.Saved, choice.Keep)
                : CardTexts.BackupNotKept(CardTexts.BackupChanged);
        }
        catch (SaveBackupException ex)
        {
            return CardTexts.BackupNotKept(ex.Message);
        }
    }

    // Delete this backup…: a whole card's backup, for good.
    private CardNews DeleteWholeCard(DeleteWholeCardChoice choice)
    {
        var card = choice.Backup.Source.SentenceName;
        try
        {
            _backups.Delete(choice.Backup);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SaveBackupException)
        {
            return CardTexts.WholeCardNotDeleted(card, ex.Message);
        }

        return CardTexts.WholeCardDeleted(card, Path.GetFileName(choice.Backup.File));
    }

    // C13-4: a card's change that didn't finish, used as it is, by the card's own way out: a drive card's, or OPL's card's on
    // the PS2's hard disk, which changes only this PC.
    private static async Task<CardNews> AbandonAsync(AbandonChoice choice, Run run)
    {
        var card = choice.Card.Card;
        Func<CardJobRecord, CancellationToken, Task<CardNews>> abandon = card switch
        {
            DriveCard drive => drive.AbandonAsync,
            OplHddCard opl => opl.AbandonAsync,
            _ => throw new ArgumentException("Only a drive card's or OPL's card's change that didn't finish is used as it is.", nameof(choice)),
        };

        try
        {
            // Quick, and with no Cancel: it always ends with its news.
            return await abandon(choice.Job, CancellationToken.None).ConfigureAwait(false);
        }
        catch (SaveBackupException ex)
        {
            run.Note(card, ex);
            return CardTexts.AbandonNotKept(card.Source.SentenceName, ex.Message);
        }
    }

    // C13-13: a memory card's record that waits, left: it closes, and nothing on the card changes; a format's too,
    // whose whole-card backup stays and can then be deleted.
    private CardNews Leave(LeaveRecordChoice choice)
    {
        var job = choice.Job;
        if (job.Kind is not (CardJobKind.WriteRealCard or CardJobKind.DeleteRealCard or CardJobKind.FormatRealCard))
        {
            throw new ArgumentException("Only a memory card's record of a save or a format is left as it is.", nameof(choice));
        }

        _jobs.Close(job);
        return job.Kind == CardJobKind.FormatRealCard ? CardTexts.CardLeftAsItIs(job.Source.SentenceName) : CardTexts.LeftAsItIs(job.Title, job.Source.SentenceName);
    }
}
