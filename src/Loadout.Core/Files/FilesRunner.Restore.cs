using Loadout.Bay;
using Loadout.Cards;

namespace Loadout.Files;

public sealed partial class FilesRunner
{
    /// <summary>
    /// The plan of a Restore: what a delete took of what it copied to this PC (<see cref="FilesResult.Restore"/>) put back where it was, by
    /// Add from this PC's own plan, with its question where anything is in the way now. Every copy is read whole first, before
    /// the connection is made: one that isn't the bytes the PS2 had is left out and named. It is refused on another PS2, on
    /// another USB stick, and for copies that are gone from the records.
    /// </summary>
    public async Task<CopyToPs2Plan> PlanRestoreAsync(FilesRestore restore, FilesContext context, IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(restore);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(progress);
        var into = new FolderRead(Place.Stick, string.Empty, new BayBrowse([], 0, new(BayPathClass.Free, string.Empty), new(BayPathClass.Free, string.Empty)), PlaceMark.None);
        CopyToPs2Plan Refused(CardNews news, bool readAgain = false) =>
            new(into, new PcItems([], []), [], []) { Refusal = new FilesResult(news) { ReadAgain = readAgain }, Restores = true };

        try
        {
            var kept = await Task.Run(() => copies.Batch(restore.Batch), cancellationToken).ConfigureAwait(false);
            kept = kept is null ? null : kept with { Items = [.. kept.Items.Where(item => restore.Items.Contains(item.Ps2Path, StringComparer.Ordinal))] };
            if (kept is null || kept.Items.Count == 0 || Place.Of(kept.Items[0].Ps2Path) is not { } at)
            {
                return Refused(FilesTexts.NoCopiesToRestore);
            }

            if (string.IsNullOrEmpty(kept.ConsoleKey) || kept.ConsoleKey != context.Setup.Info.ConsoleKey)
            {
                return Refused(FilesTexts.RestoreOnAnotherPs2(FolderOf(kept)));
            }

            var items = await Task.Run(() => KeptItems(kept, at.Place, progress, cancellationToken), cancellationToken).ConfigureAwait(false);
            into = into with { Place = at.Place, Inner = at.Inner[..Math.Max(at.Inner.LastIndexOf('/'), 0)] };
            using var bay = await ConnectAsync(progress, cancellationToken).ConfigureAwait(false);
            if ((await bay.GetConsoleInfoAsync(cancellationToken).ConfigureAwait(false)).ConsoleKey != kept.ConsoleKey)
            {
                return Refused(FilesTexts.RestoreOnAnotherPs2(FolderOf(kept)));
            }

            await bay.ThrowIfOplWaitsAsync(into.Place.Root, cancellationToken).ConfigureAwait(false);
            into = await FilesReader.ReadFolderAsync(bay, into.Place, into.Inner, cancellationToken).ConfigureAwait(false);
            if (into.Mark != kept.Mark)
            {
                return Refused(FilesTexts.RestoreOnAnotherStick, readAgain: true);
            }

            var plan = await CopyToPs2.PlanAsync(bay, into, items, context, copies, time, limits, progress, cancellationToken, FreeBytes, Unfinished(into, context), restore.AfterCut)
                .ConfigureAwait(false);
            return FilesTexts.AsRestore(plan with { Restores = true, PutsBack = restore });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Refused(FilesTexts.RestoreStopped);
        }
        catch (PcCopyException ex)
        {
            return Refused(FilesTexts.NothingRestored(ex.Message));
        }
        catch (LoadoutBayException ex)
        {
            return Refused(FilesTexts.NothingRestored(ex.Message), readAgain: true);
        }
    }

    /// <summary>
    /// Puts back what <see cref="PlanRestoreAsync"/> planned, as <see cref="SendAsync(CopyToPs2Plan, FileAnswer?, IProgress{CardNews}, CancellationToken)"/>
    /// sends. The copies stay on this PC. While a question waited, one of them may have been changed: they are read once more then,
    /// and nothing is sent where one was. One that came to its end (<see cref="FilesResult.Sent"/>) answers a delete of these items that was cut short, whose record closes.
    /// </summary>
    public async Task<FilesResult> RestoreAsync(CopyToPs2Plan plan, FileAnswer? answer, IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan is { Refusal: null, Question: not null, Restored: { } kept })
        {
            try
            {
                if (await Task.Run(() => kept.All(copy => Whole(copy, cancellationToken)), cancellationToken).ConfigureAwait(false) == false)
                {
                    return new FilesResult(FilesTexts.CopiesChangedBeforeRestore);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return new FilesResult(FilesTexts.RestoreStopped);
            }
        }

        var result = await SendAsync(plan, answer, progress, cancellationToken).ConfigureAwait(false);
        if (plan is { PutsBack: { } restored, Setup: { } setup } && result.Sent)
        {
            await Task.Run(() => records.CloseRestored(setup.Info.ConsoleKey, restored), CancellationToken.None).ConfigureAwait(false);
        }

        return result;
    }

    // The folder on this PC the first item's copy is in; null for a batch of empty folders.
    private static string? FolderOf(PcCopyBatch kept)
    {
        if (kept.Files is not [var file, ..]
            || kept.Items.FirstOrDefault(item => (file.Ps2Path + "/").StartsWith(item.Ps2Path + "/", StringComparison.Ordinal)) is not { } top)
        {
            return null;
        }

        var folder = Path.GetDirectoryName(file.File);
        foreach (var _ in file.Ps2Path[top.Ps2Path.Length..].Where(c => c == '/'))
        {
            folder = Path.GetDirectoryName(folder);
        }

        return folder;
    }

    private bool Whole(FileCopy copy, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return StillWhole(copy);
    }

    // A batch as what is added from this PC, with the names it had on the PS2.
    private PcItems KeptItems(PcCopyBatch kept, Place place, IProgress<CardNews> progress, CancellationToken cancellationToken)
    {
        var (items, leftOut) = (new List<PcItem>(), new List<PcLeftOut>());
        var at = new Dictionary<string, int>(place.TellsCase ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
        var tops = kept.Items.Select(item => item.Ps2Path).ToHashSet(at.Comparer);
        progress.Report(FilesTexts.CheckingCopies);
        foreach (var folder in kept.Folders)
        {
            if (Parent(folder) is { } parent)
            {
                at.Add(folder, items.Count);
                items.Add(new PcItem(parent, string.Empty, NameOf(folder), true, 0, null));
            }
        }

        foreach (var file in kept.Files)
        {
            if (Parent(file.Ps2Path) is not { } parent)
            {
                continue;
            }

            if (Whole(file, cancellationToken))
            {
                items.Add(new PcItem(parent, file.File, NameOf(file.Ps2Path), false, file.Size, file.Modified));
            }
            else
            {
                leftOut.Add(new PcLeftOut(parent, NameOf(file.Ps2Path), File.Exists(file.File) ? FilesTexts.CopyChanged : FilesTexts.CopyGone));
            }
        }

        return new PcItems(items, leftOut) { Kept = kept.Files };

        // The folder it goes in; -1 for an item itself, null for one whose folder isn't in the batch.
        int? Parent(string path) => tops.Contains(path) ? -1 : at.TryGetValue(path[..path.LastIndexOf('/')], out var folder) ? folder : null;

        static string NameOf(string path) => BayWire.NameText(BayWire.UnescapeName(path[(path.LastIndexOf('/') + 1)..]));
    }
}
