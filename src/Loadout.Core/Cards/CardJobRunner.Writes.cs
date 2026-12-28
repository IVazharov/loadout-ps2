using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>The card job runner's writes: Copy to… (and moving) and Add from a file…, and what each writes on its target.</summary>
public sealed partial class CardJobRunner
{
    // Copy to…, and moving: see the class.
    private async Task<CardNews> CopyAsync(CopyChoice choice, Run run)
    {
        var (from, to) = (choice.From, choice.To);
        if ((from.Card is null) == (from.Backups is null))
        {
            throw new ArgumentException("Copy to… copies from a card or from Backups on this PC.", nameof(choice));
        }

        var source = from.Card;
        if (source is not null && CardActions.IsSource(source, to))
        {
            throw new ArgumentException("Copy to… copies to another card.", nameof(choice));
        }

        var moving = choice.DeleteAfter;
        if (moving && source is not { Card.Kind: not CardKind.WholeBackup })
        {
            throw new ArgumentException("Only a card's saves are moved.", nameof(choice));
        }

        // The runner's own guard (C13-12): a card that can't take saves is never changed, whatever the App builds.
        if (to.CantTake is not null || (moving && source!.CantTake is not null))
        {
            throw new ArgumentException("A card that can't take saves isn't changed.", nameof(choice));
        }

        var work = moving ? CardWork.Move : CardWork.Copy;
        var target = to.Card.Source.SentenceName;
        var sourceName = source is { Card.Kind: not CardKind.WholeBackup } ? source.Card.Source.SentenceName : null;

        // C13-14: a move deletes each save at its source, so each must be one Loadout can delete.
        if (moving && choice.Saves.Concat(choice.AlreadyThere).FirstOrDefault(row => !row.CanDelete) is { } stuck)
        {
            return CardTexts.NothingDone(work, CardTexts.CantDeleteSave(Title(stuck), stuck.Problem));
        }

        var leftOut = new LeftOut(choice.Saves.Select(row => row.Folder));
        var chosen = new List<SaveRow>();
        foreach (var row in choice.Saves)
        {
            if (WhyNot(row) is { } why)
            {
                leftOut.Add(row.Folder, CardTexts.LeftOutNow(Title(row), why));
            }
            else if (!chosen.Any(other => other.Folder == row.Folder))
            {
                chosen.Add(row);
            }
        }

        // For a move, the saves already on the target are deleted at the source too, while they are the same there.
        var alike = moving ? choice.AlreadyThere.Where(row => WhyNot(row) is null && !chosen.Any(other => other.Folder == row.Folder)).ToList() : [];
        // No trim takes the backup picked while this runs, as in Restore…: its own card may be the target. The newest of a save
        // is among the newest 5 also once the save it replaces is backed up.
        using var used = choice.Backup is { } picked ? _backups.Use((picked.Folder, picked.ContentHash)) : null;
        Dictionary<string, SaveRead> reads;
        if (source is null)
        {
            try
            {
                reads = await FromBackupsAsync(from.Backups!, chosen, choice.Backup, run.Ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (run.Ct.IsCancellationRequested)
            {
                return CardTexts.Stopped(work, [], chosen.Count);
            }
        }
        else
        {
            var (read, news) = await ReadFirstAsync(source, [.. chosen.Concat(alike).Select(row => row.Folder)], work, chosen.Count, run).ConfigureAwait(false);
            if (read is null)
            {
                return news!;
            }

            reads = read.ToDictionary(each => each.Key, each => each.Value.OrWhyPart(_backups.IsIncomplete), StringComparer.Ordinal);
        }

        var saves = new List<(string Title, SaveContent Save)>();
        foreach (var row in chosen)
        {
            var read = reads.GetValueOrDefault(row.Folder);
            if (read?.Save is { Folders.Count: 0 } part && source?.Card.Kind == CardKind.WholeBackup && _backups.IsIncomplete(part))
            {
                // The runner's own guard: from a whole-card backup, never a save known to be incomplete, as Restore… never puts
                // its backup back.
                leftOut.Add(row.Folder, CardTexts.LeftOutNow(Title(row), CardTexts.MayBeIncomplete));
            }
            else if (read?.Save is { Folders.Count: 0 } save)
            {
                saves.Add((Title(row), save));
            }
            else
            {
                leftOut.Add(row.Folder, CardTexts.LeftOutNow(Title(row), read?.Save is not null ? CardTexts.HoldsFolder : read?.Problem ?? (source is null ? CardTexts.BackupChanged : CardTexts.NotASave)));
            }
        }

        var others = alike.Where(row => reads.GetValueOrDefault(row.Folder)?.Save is { Folders.Count: 0 }).Select(row => (Title: Title(row), Save: reads[row.Folder].Save!)).ToList();
        var plan = await WritesAsync(to, saves, others, work, leftOut, run).ConfigureAwait(false);
        if (plan.News is not null)
        {
            return plan.News;
        }

        // A move of saves the target has already, the same, only deletes them at the source.
        if (plan.Units.Count + plan.Same.Count + plan.Alike.Count == 0)
        {
            return CardTexts.NothingDone(work, leftOut.Text);
        }

        // A move backs up each save it deletes at its source first.
        var sourceBackups = new Dictionary<string, string>(StringComparer.Ordinal);
        if (moving)
        {
            foreach (var (title, save) in saves.Where(each => plan.Writes(each.Save.Folder) || plan.Same.Contains(each.Save.Folder)).Concat(others.Where(each => plan.Alike.Contains(each.Save.Folder))))
            {
                try
                {
                    sourceBackups[save.Folder] = _backups.BackUp(save, source!.Card.Source, null).File;
                }
                catch (SaveBackupException ex)
                {
                    run.Note(source!.Card, ex);
                    return CardTexts.BackupFailed(BackupFirst.Move, title, CardTexts.WindowsFailure(ex, CardTexts.SavesBackupsFolder) ?? ex.Message);
                }
            }
        }

        var kind = to.Card.Kind;
        var outcome = new Outcome(null, 0);
        if (plan.Units.Count > 0)
        {
            if (kind != CardKind.Ps2Slot)
            {
                run.Tell(CardTexts.WritingImage(target, kind, to.Drive, Pcsx2Running()));
            }

            outcome = await ChangeAsync(
                to.Card,
                plan.Units,
                step => kind == CardKind.Ps2Slot ? CardTexts.CopyBusy(target, kind, step.Current, Ordinal(step), step.Of, moving, bothCards: moving && source!.Card.Kind == CardKind.Ps2Slot) : null,
                run,
                run.Ct).ConfigureAwait(false);
        }

        if (outcome is { Failure: { } failure, Cancelled: false })
        {
            return With(Failed(failure, to, work, plan.Units, outcome.Done, sourceName), await GoneAsync(to.Card, plan.Units, failure).ConfigureAwait(false), warns: false);
        }

        var written = plan.Units.Take(outcome.Done).ToList();
        if (moving)
        {
            // Deleted at the source: the saves the target read back as written, and once it is all done, those there the same.
            var gone = written.Select(unit => unit.Folder)
                .Concat(outcome.Cancelled ? [] : plan.Same.Concat(plan.Alike))
                .Select(folder =>
                {
                    var moved = saves.Concat(others).First(each => each.Save.Folder == folder);
                    return new Unit(moved.Title, folder, null, sourceBackups[folder]) { Hash = moved.Save.ContentHash };
                })
                .ToList();
            if (gone.Count > 0)
            {
                var sourceKind = source!.Card.Kind;
                if (sourceKind != CardKind.Ps2Slot)
                {
                    run.Tell(CardTexts.WritingImage(sourceName!, sourceKind, source.Drive, Pcsx2Running()));
                }

                var deleted = await ChangeAsync(
                    source.Card,
                    gone,
                    step => sourceKind == CardKind.Ps2Slot ? CardTexts.DeleteBusy(sourceName!, sourceKind, Ordinal(step), step.Of, gone.Count) : null,
                    run,
                    CancellationToken.None).ConfigureAwait(false);
                Gone(source.Card, gone, deleted.Done);
                if (deleted.Failure is { } notDeleted)
                {
                    return CardTexts.MoveCut(gone.Count, target, sourceName!, Failed(notDeleted, source, CardWork.Delete, gone, deleted.Done, null));
                }
            }
        }

        if (outcome is { Failure: { } cancelled, Cancelled: true })
        {
            return With(CardTexts.Stopped(work, [.. written.Select(unit => unit.Title)], plan.Units.Count), await GoneAsync(to.Card, plan.Units, cancelled).ConfigureAwait(false), warns: false);
        }

        // Those written that are known to be incomplete, which the news says of the copies too.
        var incomplete = plan.Units.Where(unit => _backups.IsIncomplete(unit.Write!)).Select(unit => unit.Title).ToList();
        if (moving)
        {
            // Moved: the saves written, and those there already, the same, deleted at the source too; one the plan found there
            // that isn't the same now, or doesn't read now, stays at the source, and is named.
            var thereNow = plan.Same.Count + plan.Alike.Count;
            var stayed = alike.Where(row => !plan.Alike.Contains(row.Folder)).Select(row => CardTexts.StaysOn(Title(row), sourceName!, WhyStays(row.Folder, reads.GetValueOrDefault(row.Folder)))).ToList();
            var moved = With(CardTexts.Copied(plan.Units.Count + thereNow, target, sourceName, moved: true, thereNow, incomplete), leftOut.Sentences, warns: true);
            return With(moved, stayed, warns: true) with { Link = ShowCard(to) };
        }

        // Copied: the saves written; those there already, the same, the plan's and those it took for replaces, are told so.
        var there = choice.AlreadyThere.Count + plan.Same.Count;
        var copied = plan.Units.Count == 0 ? CardTexts.AllThereAlready(CardWork.Copy, there, target) : CardTexts.Copied(plan.Units.Count, target, sourceName, moved: false, there, incomplete);
        return With(copied, leftOut.Sentences, warns: true) with { Link = ShowCard(to) };

        // The card the saves went to is selected from the news.
        static CardNewsLink ShowCard(CardTarget card) =>
            new(CardNewsLinkKind.ShowCard, CardTexts.ShowCardLink(card.Card.Source.SentenceName)) { Card = card.Card.Source };

        // One whose copy on the target couldn't be read is told as not checked, never as not the same.
        string WhyStays(string folder, SaveRead? read) =>
            plan.Unchecked.Contains(folder) ? CardTexts.CopyNotChecked(target)
            : read?.Save is { Folders.Count: 0 } ? CardTexts.NotSameNow(target) : read?.Save is not null ? CardTexts.HoldsFolder : read?.Problem ?? CardTexts.NotASave;
    }

    // Add from a file…: the saves written to the card, a replace backed up first.
    private async Task<CardNews> AddAsync(AddChoice choice, Run run)
    {
        var to = choice.To;
        if (to.CantTake is not null)
        {
            throw new ArgumentException("A card that can't take saves isn't changed.", nameof(choice));
        }

        var name = to.Card.Source.SentenceName;
        var kind = to.Card.Kind;
        var leftOut = new LeftOut(choice.Saves.Select(save => save.Folder));
        var saves = new List<(string Title, SaveContent Save)>();
        foreach (var save in choice.Saves)
        {
            var title = Title(save);
            var why = save.Folders.Count > 0 ? CardTexts.HoldsFolder
                : save.Files.Count == 0 ? CardTexts.NoFilesInSave
                : saves.Any(other => other.Save.Folder == save.Folder) ? CardTexts.SameFolderTwice
                : null;
            if (why is null)
            {
                saves.Add((title, save));
            }
            else
            {
                leftOut.Add(save.Folder, CardTexts.LeftOutNow(title, why));
            }
        }

        // A file chosen may be a backup of Loadout's own: no trim takes it while this runs, as in Restore….
        using var used = _backups.Use([.. saves.Select(each => (each.Save.Folder, each.Save.ContentHash))]);
        var plan = await WritesAsync(to, saves, [], CardWork.Add, leftOut, run).ConfigureAwait(false);
        if (plan.News is not null)
        {
            return plan.News;
        }

        if (plan.Units.Count + plan.Same.Count == 0)
        {
            return CardTexts.NothingDone(CardWork.Add, leftOut.Text);
        }

        var outcome = new Outcome(null, 0);
        if (plan.Units.Count > 0)
        {
            if (kind != CardKind.Ps2Slot)
            {
                run.Tell(CardTexts.WritingImage(name, kind, to.Drive, Pcsx2Running()));
            }

            outcome = await ChangeAsync(
                to.Card,
                plan.Units,
                step => kind == CardKind.Ps2Slot ? CardTexts.AddBusy(name, kind, step.Current, Ordinal(step), step.Of) : null,
                run,
                run.Ct).ConfigureAwait(false);
        }

        if (outcome.Failure is { } failure)
        {
            var news = outcome.Cancelled
                ? CardTexts.Stopped(CardWork.Add, [.. plan.Units.Take(outcome.Done).Select(unit => unit.Title)], plan.Units.Count)
                : Failed(failure, to, CardWork.Add, plan.Units, outcome.Done, null);
            return With(news, await GoneAsync(to.Card, plan.Units, failure).ConfigureAwait(false), warns: false);
        }

        var added = plan.Units.Count == 0
            ? CardTexts.AllThereAlready(CardWork.Add, plan.Same.Count, name)
            : With(CardTexts.Added(plan.Units.Count, name, kind), plan.Same.Count == 0 ? [] : [CardTexts.WereThereAlready(plan.Same.Count)], warns: false);
        return With(added, leftOut.Sentences, warns: true);
    }

    // What a copy or an add writes on its target, in the saves' order (on a memory card in the PS2, in the order the room
    // allows): a new save; a replace, the save there read and backed up first; nothing for one there the same (Same). A save
    // the rules leave out, one whose save there can't be backed up first (C13-5), and one with no room at its turn are left
    // out. For a move, the saves the plan found already there are read there again, and those still the same are Alike. A
    // cancel, a target that can't be read, or a backup that fails (M18) is the job's news, nothing changed.
    private async Task<WritePlan> WritesAsync(
        CardTarget to, List<(string Title, SaveContent Save)> saves, List<(string Title, SaveContent Save)> alike, CardWork work, LeftOut leftOut, Run run)
    {
        var rows = to.Read.Saves;
        var candidates = new List<(string Title, SaveContent Save, SaveRow There)>();
        var fresh = new HashSet<string>(StringComparer.Ordinal);
        var same = new List<string>();
        foreach (var (title, save) in saves)
        {
            if (RulesLeaveOut(to, save) is { } rule)
            {
                leftOut.Add(save.Folder, CardTexts.LeftOutNow(title, rule));
            }
            else if (rows.FirstOrDefault(row => row.Folder == save.Folder) is not { } there)
            {
                fresh.Add(save.Folder);
            }
            else if (ThereProblem(there) is not null)
            {
                leftOut.Add(save.Folder, CardTexts.LeftOutNow(title, CardTexts.ThereNotBackedUp));
            }
            else if (there.ContentHash is { } hash && string.Equals(hash, save.ContentHash, StringComparison.OrdinalIgnoreCase))
            {
                same.Add(save.Folder);
            }
            else
            {
                candidates.Add((title, save, there));
            }
        }

        var others = alike
            .Select(each => (each.Save, There: rows.FirstOrDefault(row => row.Folder == each.Save.Folder)))
            .Where(each => each.There is not null)
            .ToList();
        var folders = candidates.Select(each => each.Save.Folder).Concat(others.Where(each => each.There!.ContentHash is null).Select(each => each.Save.Folder)).ToList();
        var (reads, news) = await ReadFirstAsync(to, folders, work, saves.Count, run).ConfigureAwait(false);
        if (reads is null)
        {
            return new WritePlan([], [], [], news);
        }

        var replaced = new Dictionary<string, (string Title, SaveContent There, int Kb)>(StringComparer.Ordinal);
        foreach (var (title, save, row) in candidates)
        {
            var read = reads.GetValueOrDefault(save.Folder);
            if (_backups.ToKeep(read) is not { Folders.Count: 0 } there)
            {
                run.Note(to.Card, read);
                leftOut.Add(save.Folder, CardTexts.LeftOutNow(title, CardTexts.ThereNotBackedUpFor(read)));
            }
            else if (string.Equals(there.ContentHash, save.ContentHash, StringComparison.OrdinalIgnoreCase))
            {
                same.Add(save.Folder);
            }
            else
            {
                replaced[save.Folder] = (Title(row), there, row.Kb);
            }
        }

        var alikeNow = others
            .Where(each => string.Equals(each.There!.ContentHash ?? reads.GetValueOrDefault(each.Save.Folder)?.Save?.ContentHash, each.Save.ContentHash, StringComparison.OrdinalIgnoreCase))
            .Select(each => each.Save.Folder)
            .ToList();

        // Those whose copy there was read for this and didn't read: not checked, so they stay at the source.
        var notChecked = others
            .Where(each => each.There!.ContentHash is null && reads.GetValueOrDefault(each.Save.Folder)?.Save is null)
            .Select(each => each.Save.Folder)
            .ToList();

        // On a memory card in the PS2 each save goes in the room as it stands at its turn, as RealCard deletes the save it
        // replaces before it writes: the replaces that shrink a save go first, the others in the order chosen, so the room
        // only falls after them and every save fits when they all do; one that doesn't fit at its turn is left out with M15's
        // words, its save there untouched and not backed up.
        var going = saves.Where(each => fresh.Contains(each.Save.Folder) || replaced.ContainsKey(each.Save.Folder)).ToList();
        if (to.Card.Kind == CardKind.Ps2Slot && to.Read.FreeKb is { } free)
        {
            var fits = new List<(string Title, SaveContent Save)>();
            foreach (var each in going.OrderBy(each => replaced.TryGetValue(each.Save.Folder, out var old) && CardRoom.SaveKb(each.Save) < old.Kb ? 0 : 1))
            {
                var room = free + (replaced.TryGetValue(each.Save.Folder, out var there) ? there.Kb : 0);
                var needed = CardRoom.NeededKb(Sizes(each.Save), realCard: true);
                if (needed > room)
                {
                    leftOut.Add(each.Save.Folder, CardTexts.NoRoom(to.Card.Source.SentenceName, work, each.Title, needed, room, 0).Detail);
                    continue;
                }

                free = room - CardRoom.SaveKb(each.Save);
                fits.Add(each);
            }

            going = fits;
        }

        // A save known to be incomplete is noted as the memory card then lists it, so the copy is told as one too.
        Action<string>? Listed(string title, SaveContent save) => to.Card.Kind != CardKind.Ps2Slot || !_backups.IsIncomplete(save) ? null : key =>
        {
            try
            {
                _backups.MarkIncomplete(save, key, title);
            }
            catch (SaveBackupException ex)
            {
                // Only the list doesn't say it of the copy.
                run.Note(to.Card, ex);
            }
        };

        // Each save replaced is backed up to this PC and read back before the card is changed.
        var units = new List<Unit>();
        foreach (var (title, save) in going)
        {
            if (fresh.Contains(save.Folder))
            {
                units.Add(new Unit(title, save.Folder, save, null) { Listed = Listed(title, save) });
            }
            else if (replaced.TryGetValue(save.Folder, out var old))
            {
                try
                {
                    var file = _backups.BackUp(old.There, to.Card.Source, null).File;
                    units.Add(new Unit(title, save.Folder, save, file) { ReplacedSaved = old.There.Modified, Hash = old.There.ContentHash, Listed = Listed(title, save) });
                }
                catch (SaveBackupException ex)
                {
                    run.Note(to.Card, ex);
                    return new WritePlan([], [], [], CardTexts.BackupFailed(BackupFirst.Replace, old.Title, CardTexts.WindowsFailure(ex, CardTexts.SavesBackupsFolder) ?? ex.Message));
                }
            }
        }

        return new WritePlan(units, same, alikeNow, null) { Unchecked = notChecked };
    }


    // From Backups on this PC: each save's newest backup, found by its folder and hash as Copy to…'s plan found it, read.
    private static Task<Dictionary<string, SaveRead>> FromBackupsAsync(SaveBackups backups, IReadOnlyList<SaveRow> rows, SaveBackupRecord? picked, CancellationToken ct) => Task.Run(
        () =>
        {
            var all = backups.AllSaves();
            var reads = new Dictionary<string, SaveRead>(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                ct.ThrowIfCancellationRequested();

                // The backup picked of one save, else the save's newest.
                var newest = picked is not null && picked.Folder == row.Folder
                    ? picked
                    : all.FirstOrDefault(each => each.Folder == row.Folder
                        && (row.ContentHash is null || string.Equals(each.Newest.ContentHash, row.ContentHash, StringComparison.OrdinalIgnoreCase)))?.Newest;
                try
                {
                    // Never a save known to be incomplete.
                    reads[row.Folder] = newest is { Incomplete: true }
                        ? new SaveRead(row.Folder, null, CardTexts.MayBeIncomplete)
                        : new SaveRead(row.Folder, newest is null ? null : backups.Read(newest), CardTexts.BackupChanged);
                }
                catch (InvalidDataException ex)
                {
                    reads[row.Folder] = new SaveRead(row.Folder, null, ex.Message);
                }
            }

            return reads;
        },
        ct);

    // What a copy or an add writes: its units, the folders there the same already (not written), those a move found still the
    // same on the target, or the news that ends the job.
    private sealed record WritePlan(IReadOnlyList<Unit> Units, IReadOnlyList<string> Same, IReadOnlyList<string> Alike, CardNews? News)
    {
        // A move's saves found on the target whose copy there couldn't be read now.
        public IReadOnlyList<string> Unchecked { get; init; } = [];

        public bool Writes(string folder) => Units.Any(unit => unit.Folder == folder);
    }
}
