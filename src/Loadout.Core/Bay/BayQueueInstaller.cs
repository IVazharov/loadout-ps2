using System.Globalization;
using Loadout.Artwork;
using Loadout.Core;
using Loadout.Images;
using Loadout.Library;

namespace Loadout.Bay;

/// <summary>What happened to one game of an install queue.</summary>
public enum BayInstallOutcome
{
    Installed,
    AlreadyOnPs2,
    DoesNotFit,
    NotReady,
    CheckFailed,
    Failed,
    Cancelled,
    NotRun,

    /// <summary>Installing to a drive: the game is larger than its file system allows in one file (FAT32: 4 GB).</summary>
    TooLargeForFileSystem,
}

public sealed record BayQueueResult(QueuePreviewItem Item, BayInstallOutcome Outcome, string Message)
{
    /// <summary>True for a game installed with artwork asked for, when the PS2 ended up with none of it.</summary>
    public bool ArtworkMissing { get; init; }

    /// <summary>The partition the game was installed as, for a game installed.</summary>
    public string? PartitionName { get; init; }

    /// <summary>True when the install failed and Loadout Bay could not remove its partial copy, which is then an incomplete install.</summary>
    public bool PartialCopyLeft { get; init; }

    /// <summary>True for a game installed without the rest of its check, which was skipped on request.</summary>
    public bool CheckSkipped { get; init; }
}

/// <summary>Skips the check of the game being checked now, and only that one: the next game is checked as asked.</summary>
public sealed class BayCheckSkip : IDisposable
{
    private readonly Lock _gate = new();
    private CancellationTokenSource _current = new();

    /// <summary>Skips the rest of the running check; the game is installed without it.</summary>
    public void Skip()
    {
        lock (_gate)
        {
            _current.Cancel();
        }
    }

    // A fresh token for the next game's install.
    internal CancellationToken Next()
    {
        lock (_gate)
        {
            _current.Dispose();
            _current = new CancellationTokenSource();
            return _current.Token;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _current.Dispose();
        }
    }
}

/// <summary>The game being installed: its place in the queue, and how far its copy is.</summary>
public sealed record BayQueueProgress(int Index, int Count, QueuePreviewItem Item, BayInstallStatus Status);

/// <summary>
/// The queue's results in order, and the PS2's library read again at the end, or null when the
/// connection was lost before it could be read. Losing it after the games keeps their results.
/// </summary>
public sealed record BayQueueRun(IReadOnlyList<BayQueueResult> Results, BayLibrary? Library)
{
    /// <summary>
    /// True when the connection was lost before every game had a result of its own: a game failed for it, or was
    /// not started. False when only reading back afterwards failed, so each result says what became of its game.
    /// </summary>
    public bool LostConnection { get; init; }
}

/// <summary>
/// Installs a queue of scanned images through one connection to Loadout Bay. A game already on
/// the PS2 is skipped by its disc ID, and so is one that cannot fit in the free space; an incomplete
/// install of it is replaced. Only a Ready image is sent. An install that fails or is cancelled is
/// removed from the PS2 by Loadout Bay. Cancelling leaves the rest of the queue unrun. With <c>checkCopies</c>, Loadout Bay
/// reads each game back and compares it before the game counts as installed. With <c>memoryCards</c>,
/// each game installed gets the memory card its plan names (<see cref="BayMemoryCards"/>); a card that
/// cannot be made is reported in the game's result and does not undo the install. With <c>backUpReplaced</c>, a card the
/// user chose to replace is backed up on this PC first (<see cref="BayMemoryCards.BackUpReplaced"/>); one whose backup fails
/// is left as it was, which the game's result says, and the queue goes on. With <c>artwork</c>,
/// each game installed gets its files from that cache, unless OPL's ART folder already has them; missing
/// or refused artwork is reported in the same way. It is downloaded before this runs, as a connection
/// left idle while it downloads would be closed. With <c>open</c>, a game's sectors come from it instead of its
/// file, such as a disc copy still being read.
/// </summary>
public static class BayQueueInstaller
{
    /// <summary>The INSTALL_BEGIN request for a Ready image, or null when it cannot be installed as it is.</summary>
    public static BayInstallRequest? RequestFor(QueuePreviewItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Status != QueueItemStatus.Ready || item.DataFile is null || item.Layer0Sectors == 0
            || !DiscId.TryParse(item.DiscId, out var discId))
        {
            return null;
        }

        return new BayInstallRequest(
            discId.Canonical,
            discId.StartupFileName,
            item.DetectedTitle,
            item.Layer0Sectors,
            item.Layer1Sectors,
            item.HdlDiscType);
    }

    public static async Task<BayQueueRun> RunAsync(
        string host,
        IReadOnlyList<QueuePreviewItem> items,
        IProgress<BayQueueProgress>? progress = null,
        bool checkCopies = false,
        int port = BayWire.Port,
        int dataPort = BayWire.DataPort,
        MemoryCardRequest? memoryCards = null,
        ArtworkCache? artwork = null,
        IProgress<BayQueueResult>? finished = null,
        Func<QueuePreviewItem, Stream>? open = null,
        BayCheckSkip? checkSkip = null,
        Func<string, byte[], CancellationToken, Task>? backUpReplaced = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);
        using var bay = await LoadoutBayClient.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
        if (!bay.Hello.HasHardDisk)
        {
            throw new LoadoutBayException(BayWire.DescribeStatus(BayWire.StatusNoDevice), BayWire.StatusNoDevice);
        }

        // Read fresh, so a game installed since the last Connect is not sent twice.
        var onPs2 = new Dictionary<string, InstalledGameRow>(StringComparer.OrdinalIgnoreCase);
        foreach (var game in await bay.ListGamesAsync(cancellationToken).ConfigureAwait(false))
        {
            var row = game.ToInstalledGameRow();
            if (row.DiscId.Length > 0)
            {
                onPs2.TryAdd(row.DiscId, row);
            }
        }

        var space = await bay.GetFreeSpaceAsync(cancellationToken).ConfigureAwait(false);
        var results = new List<BayQueueResult>();
        var cardsMade = new HashSet<string>(StringComparer.Ordinal);
        HashSet<string>? artOnPs2 = null;
        var connected = true;
        var lostAGame = false;
        // Where new partitions must end, asked once a run, at the first game it may keep out: the free space counts only
        // the room within it, so a game the free space can't hold, or one Loadout Bay refuses past it, is told by cause.
        var limitAsked = false;
        BayDiskLimit? limit = null;
        async Task<BayDiskLimit?> LimitAsync()
        {
            if (!limitAsked)
            {
                limitAsked = true;
                try
                {
                    limit = BayDiskLimit.OnDisk((await BayLibrary.ConsoleInfoAsync(bay, CancellationToken.None).ConfigureAwait(false))?.Limit, space);
                }
                catch (LoadoutBayException)
                {
                    // The connection went while asking: the next request finds that out, and the words stay plain.
                }
            }

            return limit;
        }

        void Add(BayQueueResult result)
        {
            results.Add(result);
            finished?.Report(result);
        }

        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            if (!connected || cancellationToken.IsCancellationRequested)
            {
                Add(new BayQueueResult(item, BayInstallOutcome.NotRun, Name(item) + " was not installed: the queue stopped before it."));
                continue;
            }

            var request = RequestFor(item) is { } ready ? ready with { CheckCopy = checkCopies } : null;
            if (request is null)
            {
                Add(new BayQueueResult(item, BayInstallOutcome.NotReady, Name(item) + " was skipped: it is not ready to install (" + item.StatusLabel + ")."));
                continue;
            }

            // An incomplete install of the game is replaced: Loadout Bay removes it before it makes the new one.
            var replacing = onPs2.TryGetValue(request.DiscId, out var present) && present.Incomplete;
            if (present is not null && !replacing)
            {
                Add(new BayQueueResult(item, BayInstallOutcome.AlreadyOnPs2, Name(item) + " was skipped: it is already on the PS2 as " + present.PartitionName + "."));
                continue;
            }

            // Each 2048-byte sector takes four of the driver's 512-byte sectors. Partitions come in
            // fixed sizes, so a game can still not fit; Loadout Bay then refuses it before writing.
            // The space an incomplete install holds is unknown, so a game replacing one is left to Loadout Bay.
            var needed = (ulong)request.TotalBytes / FreeSpace.ApaSectorSizeBytes;
            if (!replacing && needed > space.FreeSectors)
            {
                var why = (await LimitAsync().ConfigureAwait(false))?.TooLarge
                    ?? "it needs " + Gb(needed * FreeSpace.ApaSectorSizeBytes) + " GB and the PS2 has " + Gb(space.FreeBytes) + " GB free.";
                Add(new BayQueueResult(item, BayInstallOutcome.DoesNotFit, Name(item) + " was skipped: " + why));
                continue;
            }

            var count = items.Count;
            var report = new Relay(status => progress?.Report(new BayQueueProgress(index, count, item, status)));
            try
            {
                using var sectors = open?.Invoke(item) ?? IsoUserDataStream.Open(item.DataFile!);
                var start = await bay.InstallAsync(request, sectors, report, dataPort, cancellationToken, checkSkip?.Next() ?? default).ConfigureAwait(false);
                onPs2[request.DiscId] = new InstalledGameRow(start.PartitionName, request.Title, request.DiscId, 0, 0, 0, 0, 0);
                var message = Name(item) + " was installed as " + start.PartitionName + "."
                    + (start.CheckSkipped ? " It was not checked: its check was skipped." : string.Empty);
                if (memoryCards?.Plans.FirstOrDefault(plan => plan.DiscId == request.DiscId) is { } plan)
                {
                    try
                    {
                        message += " " + await BayMemoryCards.GiveCardAsync(
                            bay, plan, memoryCards.SizeMegabytes, memoryCards.ReplaceExisting, cardsMade, DateTimeOffset.Now, backUpReplaced, CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (LoadoutBayException ex)
                    {
                        message += " Its memory card could not be made: " + ex.Message;
                        connected = ex.Status != 0;
                    }
                    catch (MemoryCardBackupException ex)
                    {
                        // The card stays as it was, with its saves; the queue goes on. Settings' "Saves backups" row is where
                        // the folder is chosen (the spec's M18).
                        message += " It keeps its old memory card, as Loadout couldn't back that card up to this PC first ("
                            + ex.Message.TrimEnd('.') + "). Check the saves backups folder in Settings.";
                    }
                }

                var artworkMissing = false;
                if (artwork is not null && connected)
                {
                    string note;
                    (note, artworkMissing, artOnPs2, connected) = await SendArtworkAsync(bay, item, artwork, artOnPs2).ConfigureAwait(false);
                    message += " " + note;
                }

                Add(new BayQueueResult(item, BayInstallOutcome.Installed, message)
                {
                    ArtworkMissing = artworkMissing,
                    PartitionName = start.PartitionName,
                    CheckSkipped = start.CheckSkipped,
                });
            }
            catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested)
            {
                // Cancelled before Loadout Bay began, nothing was copied. Otherwise it removed the copy, or says it could not.
                var left = ex is BayInstallCancelledException { PartialCopyRemoved: false };
                Add(new BayQueueResult(item, BayInstallOutcome.Cancelled, Name(item) + " was cancelled."
                    + (ex is not BayInstallCancelledException ? ""
                        : left ? " Its partial copy could not be removed from the PS2. The next install of this game replaces it."
                        : " Its partial copy was removed from the PS2.")) { PartialCopyLeft = left });
                continue;
            }
            catch (LoadoutBayException ex)
            {
                var outcome = ex.Status switch
                {
                    BayWire.StatusExists => BayInstallOutcome.AlreadyOnPs2,
                    BayWire.StatusNoSpace or BayWire.StatusTooLarge => BayInstallOutcome.DoesNotFit,
                    BayWire.StatusCopyDiffers => BayInstallOutcome.CheckFailed,
                    _ => BayInstallOutcome.Failed,
                };
                // A game that was sent and failed its check was not skipped. A game past where new partitions must end
                // is told by the cause: an APA-Jail disk's area, or the 128 GB Sony's software reads.
                var verb = outcome is BayInstallOutcome.Failed or BayInstallOutcome.CheckFailed ? " failed: " : " was skipped: ";
                var why = ex.Status == BayWire.StatusTooLarge ? (await LimitAsync().ConfigureAwait(false))?.TooLarge ?? ex.Message : ex.Message;
                Add(new BayQueueResult(item, outcome, Name(item) + verb + why)
                {
                    PartialCopyLeft = ex.PartialCopyLeft,
                });

                // Without a status from Loadout Bay, the failure was the connection itself.
                connected = ex.Status != 0;
                lostAGame |= !connected;
            }
            catch (IOException ex)
            {
                Add(new BayQueueResult(item, BayInstallOutcome.Failed, Name(item) + " failed: its image could not be read. " + ex.Message));
            }

            if (connected)
            {
                try
                {
                    space = await bay.GetFreeSpaceAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch (LoadoutBayException)
                {
                    connected = false;
                }
            }
        }

        var lost = lostAGame || results.Any(result => result.Outcome == BayInstallOutcome.NotRun);
        if (!connected)
        {
            return new BayQueueRun(results, null) { LostConnection = lost };
        }

        // The games are on the PS2 by now: not reading the list back must not lose what became of them.
        try
        {
            // With the memory cards, as Connect reads them: without, the column went blank until the next Connect.
            var games = await bay.ListGamesAsync(CancellationToken.None).ConfigureAwait(false);
            var library = await BayLibrary.WithMemoryCardsAsync(bay, space, games, CancellationToken.None).ConfigureAwait(false);
            return new BayQueueRun(results, library) { LostConnection = lost };
        }
        catch (LoadoutBayException)
        {
            return new BayQueueRun(results, null) { LostConnection = lost };
        }
    }

    // Not cancellable, like the memory card: the game is on the PS2 by now, and this is small.
    private static async Task<(string Note, bool Missing, HashSet<string>? OnPs2, bool Connected)> SendArtworkAsync(
        LoadoutBayClient bay,
        QueuePreviewItem item,
        ArtworkCache artwork,
        HashSet<string>? onPs2)
    {
        if (!DiscId.TryParse(item.DiscId, out var discId))
        {
            return ("It has no disc ID to find artwork by.", true, onPs2, true);
        }

        try
        {
            onPs2 ??= (await bay.ListFilesAsync(BayFolder.Art, CancellationToken.None).ConfigureAwait(false)).Select(file => file.Name).ToHashSet(StringComparer.Ordinal);
            var result = await BayArtwork.SendGameAsync(bay, new ArtworkGame(discId, item.DetectedTitle), artwork, onPs2, CancellationToken.None).ConfigureAwait(false);
            if (result.Plan.WithoutArt.Count > 0)
            {
                return ("No artwork could be downloaded for it.", true, onPs2, true);
            }

            var note = string.Create(CultureInfo.CurrentCulture, $"Its artwork was sent: {result.Sent.Count} of {result.Plan.ToSend.Count} files");
            note += result.Plan.AlreadyOnPs2 > 0 ? string.Create(CultureInfo.CurrentCulture, $", {result.Plan.AlreadyOnPs2} already on the PS2.") : ".";
            if (result.Failed.Count > 0)
            {
                note += " Refused: " + string.Join("; ", result.Failed.Select(failure => failure.File.RemoteName + ": " + failure.Reason));
            }

            return (note, result.Sent.Count == 0 && result.Plan.AlreadyOnPs2 == 0, onPs2, true);
        }
        catch (LoadoutBayException ex)
        {
            return ("Its artwork could not be sent: " + ex.Message, true, onPs2, ex.Status != 0);
        }
    }

    private static string Name(QueuePreviewItem item) =>
        string.IsNullOrWhiteSpace(item.DetectedTitle) ? Path.GetFileName(item.SourceFile) : item.DetectedTitle;

    private static string Gb(ulong bytes) => (bytes / (double)(1L << 30)).ToString("0.0", CultureInfo.CurrentCulture);

    // Reports straight away, on whichever thread the install reports from.
    private sealed class Relay(Action<BayInstallStatus> report) : IProgress<BayInstallStatus>
    {
        public void Report(BayInstallStatus value) => report(value);
    }
}
