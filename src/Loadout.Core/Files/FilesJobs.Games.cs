using Loadout.Core;
using Loadout.Images;

namespace Loadout.Files;

/// <summary>
/// A PS2 game among the files a person drops on the tab, or picks: only copied, OPL doesn't list it, after a copy that may take an hour. So
/// Loadout asks first whether it goes to Install instead, whichever way the files came.
/// </summary>
public sealed partial class FilesJobs
{
    // The files looked at, which may be on a slow network's drive; and the bytes from which a bin may be a disc's, as a memory card is one too.
    private const int GamesLookedAt = 20;
    private const long SmallestBin = 100L << 20;

    // Whether the copy goes on, asked nothing or told to; else what the job ends with, null for a Cancel.
    private async Task<(bool Copies, FilesResult? Instead)> GamesAsync(Job job, FolderRead folder, PcItems items)
    {
        if (!job.Shown.HasDisk || items.Items.Where((_, at) => MayBeGame(folder, items, at)).ToList() is not { Count: > 0 } may)
        {
            return (true, null);
        }

        // Nothing goes into OPL's partition while it isn't known which one that is: said now, not after a question that would be for nothing.
        if (await DoAsync(job, lines => job.Runner.WhyItWaitsAsync(folder.Place, lines, job.Token)).ConfigureAwait(true) is { } waits)
        {
            return (false, new FilesResult(waits));
        }

        var found = await DoAsync(job, lines =>
        {
            lines.Report(FilesTexts.LookingForGames);
            return DiscScanner.ScanAsync([.. may.Take(GamesLookedAt).Select(item => new ScanInput(item.Path, ScanDepth.File))], null, new DiscScanOptions(), null, job.Token);
        }).ConfigureAwait(true);
        if (job.Token.IsCancellationRequested)
        {
            return (false, new FilesResult(FilesTexts.StoppedBefore));
        }

        // By its disc ID, not its name; and only one Install takes.
        var games = found.Items.Where(item => item.DiscId is not null && item.Preliminary == QueueItemStatus.Ready).ToList();
        if (games.Count == 0)
        {
            return (true, null);
        }

        var unseen = may.Skip(GamesLookedAt).Select(item => item.Path).ToList();
        var theirs = games.SelectMany(game => game.RelatedFiles.Append(game.SourceFile)).Concat(unseen).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var others = items.Items.Count(item => !item.IsFolder && !theirs.Contains(item.Path));
        if (!Yes(job, FilesTexts.AskInstall(games.Count == 1 ? NameOf(games[0]) : null, games.Count, unseen.Count > 0, others), out var answer) || answer is null)
        {
            return (false, null);
        }

        return answer.Alternate ? (true, null)
            : (false, new FilesResult(FilesTexts.SentToInstall(games.Count == 1 && unseen.Count == 0 ? NameOf(games[0]) : null)) { ToInstall = [.. games.Select(game => game.SourceFile), .. unseen] });
    }

    // By its name and size, and where it would go: a game in the stick's own DVD or CD folder is one OPL lists.
    private static bool MayBeGame(FolderRead folder, PcItems items, int at)
    {
        var item = items.Items[at];
        var isImage = Path.GetExtension(item.Path).ToUpperInvariant() switch
        {
            ".ISO" or ".CHD" or ".CUE" => true,
            ".BIN" => item.Size >= SmallestBin,
            _ => false,
        };
        if (item.IsFolder || !isImage)
        {
            return false;
        }

        if (folder.Place != Place.Stick)
        {
            return true;
        }

        var top = string.Empty;
        for (var parent = item.Parent; parent >= 0; parent = items.Items[parent].Parent)
        {
            top = items.Items[parent].Name;
        }

        return (folder.Inner.Length > 0 ? folder.Inner.Split('/')[0] : top).ToUpperInvariant() is not ("DVD" or "CD");
    }

    private string NameOf(QueuePreviewItem game) => DiscId.TryParse(game.DiscId, out var disc) && TitleOf(disc) is { Length: > 0 } title ? title
        : game.NeedsName ? Path.GetFileName(game.SourceFile)
        : game.DetectedTitle;
}
