using Loadout.Bay;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>The card job runner's Export… (fix round 7b's group D): saves written as .psu files where the user chose, the card only read.</summary>
public sealed partial class CardJobRunner
{
    /// <summary>Called with each exported file just written, before it is read back: tests change it there.</summary>
    internal Action<string>? AfterExport { get; init; }

    // Export…: each save read (from the card, or Backups on this PC's newest backup of it), then written under a name of its own
    // and moved into place. A save that can't be read whole, or that a .psu can't hold, is left out and named, and the others go
    // on, as Back up's; a file that can't be written stops the job, as the place is at fault. One known to be incomplete is
    // exported, and said so. Nothing records an export, and none is left in the saves folder, where the next listing would take
    // it for a backup: not by the path chosen, nor by another that leads there (a junction, a network path, a mapped drive), as
    // the file just written, under a name no other has, is looked for there before it gets its own.
    private async Task<CardNews> ExportAsync(ExportChoice choice, Run run)
    {
        if (_backups.Keeps(choice.To.Path))
        {
            return CardTexts.NothingDone(CardWork.Export, CardTexts.ExportIntoBackups);
        }

        var card = choice.From?.Card;
        var name = card?.Source.SentenceName ?? CardTexts.BackupsOnThisPc;

        // A save left out is named with its card; from Backups on this PC by its title alone.
        var on = card?.Source.SentenceName ?? string.Empty;
        var count = card is null ? choice.BackedUp.Count : choice.Saves.Count;
        var failed = new List<(string Title, string Card, string Message)>();
        var done = new List<string>();
        var files = new List<string>();
        var incomplete = 0;
        SaveBackupException? unwritten = null;
        var intoBackups = false;
        run.Tell(CardTexts.ExportBusy(count, name, choice.To.Name, Math.Min(1, count)));
        try
        {
            if (card is null)
            {
                foreach (var save in choice.BackedUp)
                {
                    run.Ct.ThrowIfCancellationRequested();
                    var (content, problem) = ReadBackup(save);
                    Export(save.Title, content, problem);
                }
            }
            else
            {
                var titles = new Dictionary<string, string>(StringComparer.Ordinal);
                var readable = new List<string>();
                foreach (var row in choice.Saves)
                {
                    if (WhyNot(row) is { } why)
                    {
                        failed.Add((Title(row), on, why));
                    }
                    else if (titles.TryAdd(row.Folder, Title(row)))
                    {
                        readable.Add(row.Folder);
                    }
                }

                await card.ReadSavesAsync(
                    readable,
                    read =>
                    {
                        Export(titles.GetValueOrDefault(read.Folder) ?? BayWire.NameText(read.Folder), read.Save, read.Problem);
                        return Task.CompletedTask;
                    },
                    run.Ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (run.Ct.IsCancellationRequested)
        {
            return Linked(CardTexts.Stopped(CardWork.Export, done, count));
        }
        catch (SaveBackupException) when (intoBackups && files.Count == 0)
        {
            return CardTexts.NothingDone(CardWork.Export, CardTexts.ExportIntoBackups);
        }
        catch (SaveBackupException) when (unwritten is not null)
        {
            return Linked(CardTexts.JobFailed(CardWork.Export, unwritten.Message, done, count));
        }
        catch (Exception ex) when (Failure(ex))
        {
            if (card is not null)
            {
                run.Note(card, ex);
            }

            return Linked((choice.From is { } from ? DriveGone(ex, from, CardWork.Export, done.Count, count) : null) ?? CardTexts.JobFailed(CardWork.Export, ex.Message, done, count));
        }

        return Linked(failed.Count > 0
            ? CardTexts.SavesNotExported(failed, done.Count, incomplete)
            : CardTexts.Exported(done, choice.To.IsFolder ? choice.To.Name : Path.GetFileName(files[0]), incomplete));

        void Export(string title, SaveContent? save, string? problem)
        {
            if (save is not { Folders.Count: 0 })
            {
                failed.Add((title, on, save is null ? problem ?? string.Empty : CardTexts.HoldsFolder));
            }
            else if (PsuOf(save) is var (psu, why) && psu is null)
            {
                failed.Add((title, on, why!));
            }
            else
            {
                try
                {
                    files.Add(SaveExport.Write(choice.To, SaveExport.StemOf(save.Folder, save.Modified, _zone), psu!, AfterExport, NotIntoBackups));
                }
                catch (SaveBackupException ex)
                {
                    unwritten = new SaveBackupException(CardTexts.ExportNotWritten(title, choice.To.Name, ex.Message), ex);
                    throw unwritten;
                }

                done.Add(title);
                incomplete += _backups.IsIncomplete(save) ? 1 : 0;
            }

            run.Tell(CardTexts.ExportBusy(count, name, choice.To.Name, Math.Min(done.Count + failed.Count + 1, count)));
        }

        // Stops a file that another path led into the saves folder, before it gets its name there.
        void NotIntoBackups(string written)
        {
            if (_backups.HoldsFile(Path.GetFileName(written)))
            {
                intoBackups = true;
                throw new SaveBackupException(CardTexts.ExportIntoBackups);
            }
        }

        // File Explorer at the files written, from the news; none without any.
        CardNews Linked(CardNews news) => files.Count == 0 ? news : news with
        {
            Link = new CardNewsLink(CardNewsLinkKind.ShowInFolder, CardTexts.ShowInFolderNewsLink) { File = files[0], Files = files },
        };
    }

    // A save's .psu, or why it can't be one.
    private static (byte[]? Psu, string? Why) PsuOf(SaveContent save)
    {
        try
        {
            return (SaveExport.PsuOf(save), null);
        }
        catch (SaveBackupException ex)
        {
            return (null, ex.Message);
        }
    }

    // The save the newest whole backup of a row of Backups on this PC holds (BackedUpSave.Newest), or why it can't be read.
    private (SaveContent? Save, string? Problem) ReadBackup(BackedUpSave save)
    {
        try
        {
            return (_backups.Read(save.Newest), null);
        }
        catch (InvalidDataException ex)
        {
            return (null, ex.Message);
        }
    }
}
