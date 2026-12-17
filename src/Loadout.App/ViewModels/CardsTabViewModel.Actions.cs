using System.IO;
using Loadout.Cards;
using Loadout.Core;

namespace Loadout.App;

/// <summary>
/// The Memory cards tab's actions (Task 17): each plans with Core's <see cref="CardActions"/> (its reads behind a busy line,
/// with Cancel), asks its question (<see cref="CardQuestions.ToQuestion"/>, a picker's option and box through the page's
/// Answer), and runs with Core's <see cref="CardJobRunner"/>, as a job of the tab (CardsTabViewModel.Jobs.cs): begun before
/// its question, so a job on the PS2's cards is refused while Loadout Bay installs, Installed Games reads or the Apps page
/// uses it (M21) before anything is asked, and ended once whatever happens. Back up and Back up the whole card ask nothing
/// (Appendix B); Open the folder, Show in folder and Show the backups open File Explorer.
/// </summary>
public sealed partial class CardsTabViewModel
{
    // A read made for a card only an open record names (OPL's card left out of its folder, or a drive's, K1): it is only read.
    private static readonly CardRead MissingRead = CardActions.MissingRead;

    // The card last copied to this session, Copy to…'s default.
    private CardSource? _lastCopiedTo;

    // A link, a menu item or a button chosen: Eject ejects the card's drive; Open the folder, Show in folder and Show the
    // backups open File Explorer; the others plan, ask and run.
    private void RunCommand(CardCommand command)
    {
        switch (command)
        {
            case CardCommand.Eject:
                _ = EjectAsync();
                break;
            case CardCommand.OpenFolder:
                OpenFolder();
                break;
            case CardCommand.ShowInFolder:
                if (_selectedCard?.Path is { } path)
                {
                    ShowInFolder(path);
                }

                break;
            case CardCommand.ShowTheBackups:
                ShowTheBackups();
                break;
            default:
                _ = ActAsync(command, null);
                break;
        }
    }

    // One action: a job, begun (or not, the status saying why) and ended once (LiveAsync); an error before it begins is only
    // logged.
    private async Task ActAsync(CardCommand command, IReadOnlyList<string>? dropped)
    {
        try
        {
            switch (command)
            {
                case CardCommand.BackUp:
                    await BackUpAsync();
                    break;
                case CardCommand.BackUpWholeCard:
                    await BackUpWholeAsync();
                    break;
                case CardCommand.Export:
                    await ExportAsync();
                    break;
                case CardCommand.CopyTo:
                    await CopyToAsync();
                    break;
                case CardCommand.Restore:
                    await RestoreAsync();
                    break;
                case CardCommand.Delete:
                    await DeleteAsync();
                    break;
                case CardCommand.AddFromFile:
                    await AddAsync(dropped);
                    break;
                case CardCommand.Format:
                    await FormatAsync();
                    break;
                case CardCommand.DeleteBackups:
                    await DeleteBackupsAsync();
                    break;
                case CardCommand.DeleteThisBackup:
                    await DeleteThisBackupAsync();
                    break;
                case CardCommand.KeepBackup:
                    await KeepBackupAsync();
                    break;
                case CardCommand.WayOut:
                    await WayOutAsync();
                    break;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Unexpected(ex);
        }
    }

    // --- The actions ---

    // Back up: the saves selected, to this PC; no question.
    private async Task BackUpAsync()
    {
        if (_selectedCard is not { } item || TargetOf(item) is not { } from || SelectedSaves() is not { Count: > 0 } rows
            || Begin(CardBay.AtPress(CardCommand.BackUp, from), CardList.BackupsKey) is not { } job)
        {
            return;
        }

        await LiveAsync(job, CardWork.BackUp, rows.Count, from, () => RunAsync(job, new BackUpChoice(from, rows), CardCancelKind.BackUp, null));
    }

    // Back up the whole card; no question.
    private async Task BackUpWholeAsync()
    {
        if (_selectedCard is not { } item || TargetOf(item) is not { } card || Begin(CardBay.AtPress(CardCommand.BackUpWholeCard, card), item.Key) is not { } job)
        {
            return;
        }

        await LiveAsync(job, CardWork.BackUp, card.Read.Saves.Count, card, () => RunAsync(job, new BackUpWholeChoice(card), CardCancelKind.BackUpWholeCard, null));
    }

    // Export…: the saves selected, of any card, a whole-card backup or Backups on this PC, as .psu files: one to the file named
    // in the Save As dialog, several to a folder picked once; a job that only reads the card, as Back up does.
    private async Task ExportAsync()
    {
        if (_selectedCard is not { } item)
        {
            return;
        }

        var fromBackups = item.Kind == CardItemKind.Backups;
        var from = fromBackups ? null : TargetOf(item);
        var selected = SelectedRows();
        List<BackedUpSave> backedUp = fromBackups ? [.. selected.Select(row => row.Backup).OfType<BackedUpSave>()] : [];
        List<SaveRow> rows = fromBackups ? [] : [.. selected.Select(row => row.Row).OfType<SaveRow>()];
        var count = rows.Count + backedUp.Count;
        if (count == 0 || (from is null && !fromBackups) || Begin(CardBay.AtPress(CardCommand.Export, from), null) is not { } job)
        {
            return;
        }

        await LiveAsync(job, CardWork.Export, count, from, async () =>
        {
            _setup.CardJobAsks();
            if (PickExport(selected) is not { } to)
            {
                return null;
            }

            // A drive the files go to is written meanwhile, so its Eject is off.
            if (_services.Drives().FirstOrDefault(drive => to.Path.StartsWith(drive.Root, StringComparison.OrdinalIgnoreCase)) is { } drive && job.Drives.Add(drive.Key))
            {
                _services.WritesChanged();
            }

            return await RunAsync(job, new ExportChoice(from, rows, to) { BackedUp = backedUp }, CardCancelKind.Export, null);
        });
    }

    // Where Export… writes: one save's Save As dialog, offering the name its backup gets, or the folder dialog for several;
    // null for Cancel.
    private static ExportPlace? PickExport(List<SaveListRow> rows)
    {
        var title = CardTexts.ExportDialogTitle([.. rows.Select(row => row.Name)]);
        if (rows is [var one])
        {
            var file = new Microsoft.Win32.SaveFileDialog
            {
                Title = title,
                Filter = CardTexts.ExportFilter,
                DefaultExt = SaveExport.Extension,
                AddExtension = true,
                OverwritePrompt = true,
                FileName = SaveExport.StemOf(one.Folder, one.Saved, TimeZoneInfo.Local) + SaveExport.Extension,
            };
            return file.ShowDialog() == true ? new ExportPlace(file.FileName, IsFolder: false) : null;
        }

        var folder = new Microsoft.Win32.OpenFolderDialog { Title = title };
        return folder.ShowDialog() == true ? new ExportPlace(folder.FolderName, IsFolder: true) : null;
    }

    // --- Saves dragged out to File Explorer (fix round 7b's D7; Core's SaveDrag) ---

    // The reads of drags, also of one let go, which reads on until it can stop: a job's run (RunAsync), Eject and a put-right
    // wait for them, so none finds a card's file open or its drive still read.
    private Task _dragReads = Task.CompletedTask;

    /// <summary>
    /// True while a drag may start on the card shown at all, before its rows are looked at: their bytes are on this PC, the page
    /// runs nothing, and the card's drive isn't being ejected, which no read may hold up.
    /// </summary>
    public bool OffersDrag => _setup.IsIdle && _selectedCard is { } card && SaveDrag.CanDrag(card.Kind) && (_ejecting is null || DriveOf(card.Key)?.Key != _ejecting);

    /// <summary>
    /// True when a drag of the rows selected may start: their bytes are on this PC, one of them reads whole, and no job runs (as
    /// Export… is on). Never from the PS2's cards.
    /// </summary>
    public bool CanDragSaves => ExportItem.IsEnabled && _selectedCard is { } card && SaveDrag.Rows(card.Kind, SelectedRows()).Count > 0;

    /// <summary>The files of a drag of the rows selected, written off the UI thread, ready to be dropped, with what they leave out; none when no save could be, or the mouse was let go (<paramref name="letGo"/>).</summary>
    public Task<DraggedSaves> DragFilesAsync(CancellationToken letGo)
    {
        var files = MakeDragFilesAsync(letGo);
        _dragReads = _dragReads.IsCompleted ? files : Task.WhenAll(_dragReads, files);
        return files;
    }

    private async Task<DraggedSaves> MakeDragFilesAsync(CancellationToken letGo)
    {
        if (_selectedCard is not { } card)
        {
            return DraggedSaves.None;
        }

        var selected = SelectedRows();
        var rows = SaveDrag.Rows(card.Kind, selected);
        var source = card.Card;
        try
        {
            return await Task.Run(
                async () =>
                {
                    var files = await _drag.WriteAsync(source, rows, letGo).ConfigureAwait(false);
                    var leftOut = DragLeftOut.Of(selected, rows, files, _services.Backups.IsIncomplete, TimeZoneInfo.Local);
                    return new DraggedSaves(files, leftOut.Count == 0 ? null : CardTexts.LeftOutOfDrag(leftOut));
                },
                letGo);
        }
        catch (OperationCanceledException) when (letGo.IsCancellationRequested)
        {
            return DraggedSaves.None;
        }
        catch (Exception ex) when (CardFailure.Is(ex))
        {
            _services.Log.Add("Loadout couldn't get the saves ready to be dragged out: " + ex.Message);
            return DraggedSaves.None;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Unexpected(ex);
            return DraggedSaves.None;
        }
    }

    /// <summary>A line for Logs, from the save list's drag.</summary>
    public void Log(string line) => _services.Log.Add(line);

    /// <summary>
    /// The drag of these saves is over: dropped nowhere, their files go at once; dropped, File Explorer still copies them, so
    /// they go once it says its copy on its own thread ended (<paramref name="drop"/>, Windows' asynchronous drop), or after
    /// <see cref="SaveDrag.Keep"/> where the target never says it. The news says what it left out once the others were
    /// dropped, or when none could be dragged; nothing for a drag given up, which took nothing anywhere.
    /// </summary>
    public void DragEnded(DraggedSaves saves, bool dropped, AsyncDrop? drop = null)
    {
        ArgumentNullException.ThrowIfNull(saves);
        if (saves.LeftOut is { } leftOut && (dropped || saves.Files.Count == 0))
        {
            Tell(leftOut);
        }

        if (saves.Files.Count == 0)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            var gone = _drag.Ended(saves.Files, dropped, drop);
            if (dropped && await Task.WhenAny(gone, Task.Delay(SaveDrag.Keep + TimeSpan.FromSeconds(1))).ConfigureAwait(false) != gone)
            {
                _drag.Clean();
            }
        });
    }

    // Copy to…: from the card shown or from Backups on this PC (the newest backup of each, or for one save the backup picked),
    // to any card but the source, planned behind its busy line, then its pickers and box; a move deletes the saves at the
    // source once copied. While
    // Loadout Bay is busy, the PS2's cards are listed off with why, so a copy from this PC's cards or Backups on this PC runs,
    // and only one from a card of the PS2 is refused at the press (M21; Tester H's H4).
    private async Task CopyToAsync()
    {
        if (_selectedCard is not { } item)
        {
            return;
        }

        var fromBackups = item.Kind == CardItemKind.Backups;
        var source = fromBackups ? null : TargetOf(item);
        List<BackedUpSave> backedUp = fromBackups ? [.. SelectedRows().Select(row => row.Backup).OfType<BackedUpSave>()] : [];
        List<SaveRow> rows = fromBackups ? [.. backedUp.Select(CardActions.BackupRow)] : SelectedSaves();
        var targets = Targets();
        if (_setup.BayBusyWords() is { } busy)
        {
            var off = CardBay.WhileBusy([.. targets.Select(target => target.Target)], busy.Headline);
            targets = [.. targets.Zip(off, (target, shown) => (shown, target.Key))];
        }

        if ((!fromBackups && source is null) || rows.Count == 0
            || Begin(CardBay.CopyNeeds(source, [.. targets.Select(target => target.Target)]), null) is not { } job)
        {
            return;
        }

        // The backups it may copy stay on this PC from before the plan lists them until the job is over, whatever is backed up
        // beside it while the question is open.
        await LiveAsync(job, CardWork.Copy, rows.Count, source, () => CardJobLife.HoldingAsync(() => fromBackups ? _services.Backups.UseToCopy(backedUp) : null, async () =>
        {
            // One save of Backups on this PC gets a "Backup" picker over its backups (the owner's call 1); from a whole-card
            // backup, a save known to be incomplete isn't copied (M2).
            var plan = await CardActions.PlanCopyAsync(
                new CopyFrom(source, fromBackups ? _services.Backups : null) { BackedUp = backedUp, IsIncomplete = _services.Backups.IsIncomplete, Pcsx2Running = Pcsx2Cards.IsRunning() },
                rows,
                [.. targets.Select(target => target.Target)],
                _lastCopiedTo,
                _games,
                _services.TitleOf,
                Progress(job),
                job.Stop.Token);

            // J4: a card the plan found swapped or taken out is read again as the job ends, whatever its end.
            job.ReadAgain = plan.ReadAgain.Count > 0;
            job.ReadPs2Again = plan.ReadAgain.Any(target => CardBay.Needs(target));
            _setup.CardJobAsks();
            if (plan.Refusal is not null)
            {
                _setup.Confirm(CardQuestions.ToQuestion(plan.Question));
                return null;
            }

            var answer = _setup.Answer(CardQuestions.ToQuestion(plan.Question));
            var picked = answer is null ? null
                : answer.First is { } first ? plan.ChoiceWith(first, answer.Option, answer.Checked)
                : plan.Choice(answer.Option, answer.Checked);
            if (picked is not CopyChoice choice)
            {
                return null;
            }

            var to = targets.First(target => ReferenceEquals(target.Target, choice.To));
            job.Key = to.Key;
            AddDrive(job, to.Key);
            job.UsesBay = CardBay.Needs(choice);
            var news = await RunAsync(job, choice, CardCancelKind.Copy, choice.To);
            _lastCopiedTo = choice.To.Card.Source;
            return news;
        }));
    }

    // Restore…: one save of the card shown, or of Backups on this PC back to the card it came from (off with the note when
    // that card isn't here), planned off the UI thread, then its picker of backups.
    private async Task RestoreAsync()
    {
        if (_selectedCard is not { } item || SelectedRows() is not [var one])
        {
            return;
        }

        if (one.Backup is { } save)
        {
            await RestoreFromAsync(save.Folder, save.Source);
        }
        else if (one.Row is { } row && TargetOf(item) is { } card)
        {
            await RestoreFromAsync((card, item.Key, row.Folder, card.Card.Source));
        }
    }

    // The news link Put it back after a delete of one save (the owner's call 4): Restore… of that save back to its card, as
    // from Backups on this PC, with its usual question, its newest backup the default, by what the card holds after the delete.
    private async Task PutBackAsync(CardSource card, string folder)
    {
        try
        {
            await RestoreFromAsync(folder, card, afterTheNews: true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Unexpected(ex);
        }
    }

    // The news link Put them back after a delete of several saves (the owner's call "Put back several"): each put back on its
    // card from the backup that delete made, after one question in Restore…'s style, in one job, as Restore… puts back one, by
    // what the card holds after the delete; their backups stay on this PC from before the plan finds them until the job is over.
    private async Task PutThemBackAsync(CardSource source, IReadOnlyList<(string Folder, string ContentHash)> saves)
    {
        try
        {
            var at = CardAt(source);
            if (Begin(CardBay.AtPress(CardCommand.Restore, at.Target), at.Key) is not { } job)
            {
                return;
            }

            await LiveAsync(job, CardWork.Restore, saves.Count, at.Target, () => CardJobLife.HoldingAsync(() => _services.Backups.Use(saves), async () =>
            {
                var card = await AfterTheNewsAsync(source, job);

                // Each backup's file is read to tell it still holds its save: off the UI thread, behind the job's busy line.
                var plan = await Task.Run(() => CardActions.PlanPutBack(_services.Backups, card, source, saves, _services.TitleOf));
                _setup.CardJobAsks();
                if (plan.Refusal is not null)
                {
                    _setup.Confirm(CardQuestions.ToQuestion(plan.Question));
                    return null;
                }

                if (!_setup.Confirm(CardQuestions.ToQuestion(plan.Question)) || plan.Choice(0, false) is not PutBackChoice choice)
                {
                    return null;
                }

                AddDrive(job, at.Key);
                return await RunAsync(job, choice, CardCancelKind.Restore, choice.Card);
            }));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Unexpected(ex);
        }
    }

    // The card with this source as it is listed now; none when it isn't here.
    private (CardTarget? Target, string? Key) CardAt(CardSource source) =>
        Targets().FirstOrDefault(target => target.Target.Card.Kind != CardKind.WholeBackup && target.Target.Card.Source.Is(source));

    // The card a news link goes back to, as it is after the change the news told of, whose link shows while the cards are
    // still being read again (the calls review's I1): a memory card in the PS2 once that read lists it, any other card read now
    // (CardsReadAgain), the job's busy line saying so from the click on.
    private Task<CardTarget?> AfterTheNewsAsync(CardSource source, CardJob job) => Ps2Again.CardAsync(
        () => CardAt(source).Target,
        card => ReadToRestoreAsync(card, CardAt(source).Key, job, now: true),
        () => Progressed(job, CardTexts.ReadingCard(source.SentenceName, 0, 0)),
        job.Stop.Token);

    // Restore… of a save of a card, by its folder, back to that card as it is listed now, or (afterTheNews) as it is after the
    // change a news link followed.
    private Task RestoreFromAsync(string folder, CardSource source, bool afterTheNews = false)
    {
        var at = CardAt(source);
        return RestoreFromAsync((at.Target, at.Key, folder, source), afterTheNews);
    }

    // Restore… planned, asked and run for a save of a card.
    private async Task RestoreFromAsync((CardTarget? Card, string? Key, string Folder, CardSource Source) restore, bool afterTheNews = false)
    {
        if (Begin(CardBay.AtPress(CardCommand.Restore, restore.Card), restore.Key) is not { } job)
        {
            return;
        }

        // The save's backups stay on this PC from before the plan lists them until the job is over, as in Copy to….
        await LiveAsync(job, CardWork.Restore, 1, restore.Card, () => CardJobLife.HoldingAsync(() => _services.Backups.UseAllOf(restore.Folder, restore.Source), async () =>
        {
            var card = afterTheNews ? await AfterTheNewsAsync(restore.Source, job) : await ReadToRestoreAsync(restore.Card, restore.Key, job);
            var progress = Progress(job);
            RestorePlan plan;
            try
            {
                // G6: a save without a hash whose time and size are a backup's is read first, behind the job's busy line.
                plan = await Task.Run(() => CardActions.PlanRestoreAsync(_services.Backups, card, restore.Folder, restore.Source, _services.TitleOf, progress, job.Stop.Token));
            }
            catch (ArgumentException)
            {
                // No backup of it from that card any more: Backups on this PC is read again.
                _ = ReadThisPcAsync();
                return null;
            }

            _setup.CardJobAsks();
            if (plan.Refusal is not null)
            {
                _setup.Confirm(CardQuestions.ToQuestion(plan.Question));
                return null;
            }

            var answer = _setup.Answer(CardQuestions.ToQuestion(plan.Question));
            if (answer is null || plan.Choice(answer.Option, false) is not RestoreChoice choice)
            {
                return null;
            }

            AddDrive(job, restore.Key);
            return await RunAsync(job, choice, CardCancelKind.Restore, choice.Card);
        }));
    }

    // F12: the card Restore… goes back to, read now when the background read hasn't come to it yet (OPL's card on the PS2, a
    // drive's or PCSX2's card), or whatever was read of it (now), in the job; a memory card only ever by the page's read
    // (C17-1); else as last read, or null for a card that isn't here.
    private async Task<CardTarget?> ReadToRestoreAsync(CardTarget? target, string? key, CardJob job, bool now = false)
    {
        if (target is null || key is null || target.Card.Kind == CardKind.Ps2Slot
            || _itemsByKey.GetValueOrDefault(key) is not { } item || (item.Read is not null && !now) || IsMissing(item))
        {
            return target;
        }

        var read = await target.Card.ReadAsync(job.Stop.Token);
        return CardActions.Target(target.Card, read, target.Games, WhereOf(item));
    }

    // Delete…: a refusal's message, or (once the job may begin) the question, then the run, which asks the "for good" one in
    // the middle.
    private async Task DeleteAsync()
    {
        if (_selectedCard is not { } item || TargetOf(item) is not { } on || SelectedSaves() is not { Count: > 0 } rows)
        {
            return;
        }

        var plan = CardActions.PlanDelete(on, rows, _services.TitleOf);
        if (plan.Refusal is not null || plan.Choice(0, false) is not DeleteChoice choice)
        {
            _setup.Confirm(CardQuestions.ToQuestion(plan.Question));
            return;
        }

        if (Begin(CardBay.AtPress(CardCommand.Delete, on), item.Key) is not { } job)
        {
            return;
        }

        await LiveAsync(job, CardWork.Delete, rows.Count, on, async () =>
        {
            _setup.CardJobAsks();

            // The plan's own "for good" question may offer Back up the whole card first (the owner's call 6): the run backs it
            // up, then asks again naming that backup.
            if (plan.Question.Alternate is not null)
            {
                return _setup.Answer(CardQuestions.ToQuestion(plan.Question)) is { } answer
                    ? await RunAsync(job, choice with { BackUpWholeFirst = answer.Alternate }, CardCancelKind.Delete, on)
                    : null;
            }

            return _setup.Confirm(CardQuestions.ToQuestion(plan.Question)) ? await RunAsync(job, choice, CardCancelKind.Delete, on) : null;
        });
    }

    // Add from a file…: the files chosen in the file dialog ("Add saves to memory card 1", several at once) or dropped on the
    // list, read off the UI thread, planned behind its busy line, then its question or message.
    private async Task AddAsync(IReadOnlyList<string>? dropped)
    {
        if (_selectedCard is not { } item || TargetOf(item) is not { } to || Begin(CardBay.AtPress(CardCommand.AddFromFile, to), item.Key) is not { } job)
        {
            return;
        }

        await LiveAsync(job, CardWork.Add, 0, to, async () =>
        {
            _setup.CardJobAsks();
            if ((dropped ?? PickSaveFiles(to.Card.Source.SentenceName)) is not { Count: > 0 } files)
            {
                return null;
            }

            var reads = await Task.Run(() => files.Select(file => (Path.GetFileName(file), Read: SaveFileReader.ReadFile(file))).ToList(), job.Stop.Token);

            // A file chosen may be a backup of the saves folder itself, which stays there as Restore…'s do.
            var saves = reads.Select(each => each.Read.Save).OfType<SaveContent>().ToList();
            return await CardJobLife.HoldingAsync(() => _services.Backups.Use([.. saves.Select(save => (save.Folder, save.ContentHash))]), async () =>
            {
                var plan = await CardActions.PlanAddAsync(to, reads, _services.TitleOf, Progress(job), job.Stop.Token, _services.Backups.IsIncomplete);
                _setup.CardJobAsks();
                if (plan.Choice(0, false) is not AddChoice choice)
                {
                    _setup.Confirm(CardQuestions.ToQuestion(plan.Question));
                    return null;
                }

                return _setup.Confirm(CardQuestions.ToQuestion(plan.Question)) ? await RunAsync(job, choice, CardCancelKind.Add, to) : null;
            });
        });
    }

    // Format…: by the rules' verdict its menu item shows (CardPane.FormatVerdictOf), the question, then the run, which asks
    // "Format anyway" when saves couldn't be read during the backup. A refusal is shown at the control only.
    private async Task FormatAsync()
    {
        if (_selectedCard is not { } item || TargetOf(item) is not { } card || CardPane.FormatVerdictOf(PaneInput(item)) is not { } verdict)
        {
            return;
        }

        var plan = CardActions.PlanFormat(card, verdict, _services.TitleOf);
        if (plan.Question is not { } question || plan.Choice(0, false) is not FormatChoice choice || Begin(CardBay.AtPress(CardCommand.Format, card), item.Key) is not { } job)
        {
            return;
        }

        // A format that stops says so in its own words (UX-047).
        await LiveAsync(job, CardWork.Format, card.Read.Saves.Count, card, async () =>
        {
            _setup.CardJobAsks();
            return _setup.Confirm(CardQuestions.ToQuestion(question)) ? await RunAsync(job, choice, CardCancelKind.Format, card) : null;
        });
    }

    // Delete backups…: every backup of the saves selected on Backups on this PC, for good, after the Destructive question,
    // which says when a save isn't on its card any more. A save whose card isn't here counts as not on it. No Cancel.
    private async Task DeleteBackupsAsync()
    {
        var saves = SelectedRows().Select(row => row.Backup).OfType<BackedUpSave>().ToList();
        if (saves.Count == 0 || Begin(false, CardList.BackupsKey, cancels: false) is not { } job)
        {
            return;
        }

        var choice = new DeleteBackupsChoice(saves);
        await LiveAsync(job, CardWork.Delete, saves.Count, null, async () =>
        {
            _setup.CardJobAsks();
            return _setup.Confirm(CardQuestions.ToQuestion(CardActions.QuestionFor(choice, OnItsCard))) ? await RunAsync(job, choice, CardCancelKind.Reading, null) : null;
        });
    }

    // Keep a backup…: which backup of the save selected stays for good, or no more, asked with Restore…'s picker over them; the
    // backups read off the UI thread. It marks a record and changes no file or card, so no Cancel.
    private async Task KeepBackupAsync()
    {
        if (_selectedCard is not { } item || SelectedRows() is not [var one] || (one.Backup?.Source ?? item.Card?.Source) is not { } source
            || Begin(false, null, cancels: false) is not { } job)
        {
            return;
        }

        // The save's backups stay on this PC from before the picker lists them until the job is over, as in Restore…, so the
        // automatic backup's trim never takes the one picked (final review B's M1).
        await LiveAsync(job, CardWork.BackUp, 1, null, () => CardJobLife.HoldingAsync(() => _services.Backups.UseAllOf(one.Folder, source), async () =>
        {
            var plan = await Task.Run(() => CardActions.PlanKeep(_services.Backups, one.Folder, source, one.Name));
            _setup.CardJobAsks();
            if (plan.Refusal is not null)
            {
                _setup.Confirm(CardQuestions.ToQuestion(plan.Question));
                return null;
            }

            return _setup.Answer(CardQuestions.ToQuestion(plan.Question)) is { } answer && plan.Choice(answer.Option, false) is KeepBackupChoice choice
                ? await RunAsync(job, choice, CardCancelKind.Reading, null)
                : null;
        }));
    }

    // Delete this backup…: the whole-card backup shown, for good, after its Destructive question. No Cancel.
    private async Task DeleteThisBackupAsync()
    {
        if (_selectedCard is not { WholeCard: { } whole } item || Begin(false, item.Key, cancels: false) is not { } job)
        {
            return;
        }

        var choice = new DeleteWholeCardChoice(whole);
        await LiveAsync(job, CardWork.Delete, 1, null, async () =>
        {
            _setup.CardJobAsks();
            return _setup.Confirm(CardQuestions.ToQuestion(CardActions.QuestionFor(choice))) ? await RunAsync(job, choice, CardCancelKind.Reading, null) : null;
        });
    }

    // Open the folder: the saves folder in File Explorer, when it is there, asked for and opened off the UI thread.
    private void OpenFolder() => _ = SafelyAsync(ShellFolder.OpenFolderAsync(_services.SavesFolder()));

    // Show in folder: File Explorer at a card's file or folder, a whole-card backup, or the files an export wrote, selected; a
    // read, so whatever runs.
    // One that is gone says so in the page's news and opens nothing, and this PC is read again, so the list drops it. The file
    // is asked for, and File Explorer opened, off the UI thread: a drive asleep or a network folder that is gone holds up nothing.
    private void ShowInFolder(params IReadOnlyList<string> paths) => _ = SafelyAsync(ShowInFolderAsync(paths));

    private async Task ShowInFolderAsync(IReadOnlyList<string> paths)
    {
        if (!await ShellFolder.ShowFilesAsync(paths) && !_disposed)
        {
            Tell(CardTexts.NotThereAnyMore(paths[0]));
            BackupsChanged();
        }
    }

    // Show the backups: File Explorer at the save's backups, the newest selected.
    private void ShowTheBackups()
    {
        if (_selectedCard is not { } item || SelectedRows() is not [var one])
        {
            return;
        }

        var newest = one.Backup is { } save ? save.Newest.File : BackupsOf(item, one.Folder)?.MaxBy(backup => backup.Made)?.File;
        if (newest is not null)
        {
            _ = SafelyAsync(ShellFolder.ShowFilesAsync([newest]));
        }
    }

    // --- What the actions work on ---

    // The card an item is as an action's source or target: as last read; not read yet, listed with why (a card only a record
    // lists, as OPL's change that didn't finish left it); null for "The PS2" and Backups on this PC.
    private CardTarget? TargetOf(CardItem item) => item.Card is not { } card ? null
        : item.Read is { } read ? CardActions.Target(card, read, GamesOf(item), WhereOf(item))
        : IsMissing(item) ? CardActions.Target(card, MissingRead, GamesOf(item), WhereOf(item))
        : CardActions.Unread(card, WhereOf(item));

    // Every card a save can go to, by its item's key, in the list's order (Copy to…'s plan orders its picker).
    private List<(CardTarget Target, string Key)> Targets() =>
    [
        .. _built.SelectMany(group => group.Items)
            .Where(shown => shown.Kind is CardItemKind.MemoryCard or CardItemKind.OplOnHdd or CardItemKind.OplOnDrive or CardItemKind.Pcsx2)
            .Select(shown => _itemsByKey.GetValueOrDefault(shown.Key))
            .OfType<CardItem>()
            .Select(item => (Target: TargetOf(item), item.Key))
            .Where(target => target.Target is not null)
            .Select(target => (target.Target!, target.Key)),
    ];

    // The installed games whose settings name an OPL card, on the PS2 or the drive it is on.
    private IReadOnlyList<DiscId> GamesOf(CardItem item)
    {
        var games = item.Kind switch
        {
            CardItemKind.OplOnHdd => _games,
            CardItemKind.OplOnDrive => _drives.Values.FirstOrDefault(cards => DriveOf(item.Key)?.Key == cards.Drive.Key)?.Games ?? [],
            _ => [],
        };
        return [.. games.Where(game => string.Equals(game.NamedCard, item.CardName, StringComparison.OrdinalIgnoreCase)).Select(game => game.Id)];
    }

    // The rows selected, in the list's order: always among those shown, so no action ever takes a save the filter box hides
    // (Core's ShownSaves).
    private List<SaveListRow> SelectedRows() => Saves.InOrder(_shownSaves.Selected);

    // The saves selected of a card.
    private List<SaveRow> SelectedSaves() => [.. SelectedRows().Select(row => row.Row).OfType<SaveRow>()];

    // Whether a save of Backups on this PC is on its card as read now; a card that isn't here doesn't say it is.
    private bool OnItsCard(BackedUpSave save) =>
        _itemsByKey.Values.Any(item => item.Card is { Kind: not CardKind.WholeBackup } card && card.Source.Is(save.Source)
            && item.Read is { State: CardState.Ready } read && read.Saves.Any(row => row.Folder == save.Folder));

    // Add from a file…'s file dialog: "Add saves to memory card 1", the save files' filter, several at once; null for Cancel.
    private static string[]? PickSaveFiles(string card)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = CardTexts.AddDialogTitle(card),
            Filter = CardTexts.AddFilter,
            Multiselect = true,
            CheckFileExists = true,
        };
        return dialog.ShowDialog() == true ? dialog.FileNames : null;
    }
}

/// <summary>
/// The saves of a drag out of the list: their files, ready to be dropped, and the news of those selected that gave none
/// (<see cref="CardTexts.LeftOutOfDrag"/>), or null.
/// </summary>
public sealed record DraggedSaves(IReadOnlyList<string> Files, CardNews? LeftOut)
{
    /// <summary>No drag: it was let go, or the card couldn't be read.</summary>
    public static DraggedSaves None { get; } = new([], null);
}
