using System.Globalization;
using System.Text;
using Loadout.Artwork;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Discs;
using Loadout.Images;
using Loadout.Images.Zso;
using Loadout.Persistence;
using Loadout.Vmc;

namespace Loadout.Drives;

/// <summary>
/// Installs a queue of games on a drive plugged into this PC, in the layout OPL and NHDDL read: each game's 2048-byte
/// sectors (an iso as it is, a CD's bin or a chd decoded on the way) in <c>DVD\</c> or <c>CD\</c>, named by the
/// drive's loader (<see cref="DriveGameNames"/>), its artwork in <c>ART\</c>, and with memory cards a card in
/// <c>VMC\</c> named in OPL's <c>CFG\</c> and NHDDL's <c>nhddl\</c> (<see cref="NhddlGameSettings"/>), as the loaders
/// need. On FAT32, a game over 4 GB is split into 1 GB parts (<see cref="UsbExtreme"/>) or compressed as ZSO
/// (<see cref="DriveFileWriter.WriteZso"/>) for OPL, as the user chose. Each game is written as <c>.part</c>, which no
/// loader lists, reserved in one run and past Windows' cache (<see cref="DriveFileWriter"/>), read back from the drive
/// when the check is on (a ZSO decoded as OPL reads it), and only then given its name. Progress and results take the same form as installs on the PS2, so the Install page shows both
/// alike: <see cref="BayInstallOutcome.AlreadyOnPs2"/> means already on the drive.
/// </summary>
public static class DriveInstaller
{
    /// <summary>OPL and NHDDL read a game and its memory card in at most this many runs of clusters.</summary>
    public const int MaxRuns = 64;

    // Room kept beside each game for its artwork and settings.
    private const long Spare = 16L << 20;

    public static Task<IReadOnlyList<BayQueueResult>> RunAsync(
        DriveTarget drive,
        DriveSetup setup,
        IReadOnlyList<QueuePreviewItem> items,
        InstallOptions options,
        ArtworkCache? artwork = null,
        RedumpDat? redump = null,
        IProgress<BayQueueProgress>? progress = null,
        IProgress<BayQueueResult>? finished = null,
        Func<QueuePreviewItem, Stream>? open = null,
        BayCheckSkip? checkSkip = null,
        DateTimeOffset? now = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(drive);
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(options);
        var run = new Run(drive, setup, options, artwork, redump, progress, finished, open, checkSkip, now ?? DateTimeOffset.Now);
        return Task.Run<IReadOnlyList<BayQueueResult>>(() => run.All(items, cancellationToken), CancellationToken.None);
    }

    private sealed class Run(
        DriveTarget drive,
        DriveSetup setup,
        InstallOptions options,
        ArtworkCache? artwork,
        RedumpDat? redump,
        IProgress<BayQueueProgress>? progress,
        IProgress<BayQueueResult>? finished,
        Func<QueuePreviewItem, Stream>? open,
        BayCheckSkip? checkSkip,
        DateTimeOffset now)
    {
        private readonly List<BayQueueResult> _results = [];
        private readonly string _where = drive.Name + " (" + drive.Letter + ")";
        private HashSet<string> _onDrive = new(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, long>? _artOnDrive;
        private long _spent;

        public List<BayQueueResult> All(IReadOnlyList<QueuePreviewItem> items, CancellationToken cancellationToken)
        {
            _onDrive = DriveGameScanner.Scan(drive.Root, cancellationToken).Select(game => game.DiscId).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var gone = false;
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (gone || cancellationToken.IsCancellationRequested)
                {
                    Add(new BayQueueResult(item, BayInstallOutcome.NotRun, gone
                        ? item.DetectedTitle + " was not installed: " + _where + " is no longer there."
                        : item.DetectedTitle + " was not installed: the install was cancelled before it."));
                    continue;
                }

                One(i, items.Count, item, cancellationToken);
                gone = !Directory.Exists(drive.Root);
            }

            return _results;
        }

        private void One(int index, int count, QueuePreviewItem item, CancellationToken cancellationToken)
        {
            var title = item.DetectedTitle;
            if (BayQueueInstaller.RequestFor(item) is null || !DiscId.TryParse(item.DiscId, out var discId))
            {
                Add(new BayQueueResult(item, BayInstallOutcome.NotReady, title + " is not ready to install."));
                return;
            }

            if (_onDrive.Contains(discId.Canonical))
            {
                Add(new BayQueueResult(item, BayInstallOutcome.AlreadyOnPs2, title + " is already on " + _where + "."));
                return;
            }

            // Over FAT32's 4 GB: split or compressed as ZSO for OPL when chosen (NHDDL reads neither), else refused.
            var length = item.InstallBytes;
            var way = LargeGames.LeaveOut;
            if (DriveGameNames.TooLargeFor(drive.FileSystem, length))
            {
                if (options.Large == LargeGames.LeaveOut || setup.Loader == DriveLoader.Nhddl)
                {
                    Add(new BayQueueResult(item, BayInstallOutcome.TooLargeForFileSystem,
                        title + " is " + Size(length) + ", and " + _where + " is FAT32, which holds files up to 4 GB. "
                        + (setup.Loader == DriveLoader.Nhddl
                            ? "NHDDL doesn't read split or compressed games: prepare the drive as exFAT to install it."
                            : "Prepare the drive as exFAT, or split or compress it for OPL, to install it.")));
                    return;
                }

                way = options.Large;
            }

            var split = way == LargeGames.Split;
            var zso = way == LargeGames.Zso;

            // A ZSO is reserved as large as it can get, up to FAT32's largest file, and cut to its size once written.
            var reserve = zso ? Math.Min(ZsoFormat.MostBytes(length), DriveGameNames.Fat32FileMax) : length;
            var card = options.MemoryCards && DriveMemoryCards.GivesCards(setup) ? (long)options.MemoryCardSize << 20 : 0;
            var free = FreeNow();
            if (reserve + card + Spare > free)
            {
                Add(new BayQueueResult(item, BayInstallOutcome.DoesNotFit,
                    title + " needs " + Size(reserve) + (zso ? " while it is compressed" : string.Empty) + ", and " + _where + " has " + Size(Math.Max(free, 0)) + " free."));
                return;
            }

            // What is written: the game as one .part file in DVD\ or CD\ (an iso, or a zso), or split, its 1 GiB parts at
            // the root.
            var folder = Path.Combine(drive.Root, DriveGameNames.FolderOf(item.Media));
            var splitName = split ? UsbExtreme.Name(title) is { Length: > 0 } cleaned ? cleaned : discId.OplFileStem : string.Empty;
            var segments = split
                ? Enumerable.Range(0, UsbExtreme.Parts(length))
                    .Select(part => (Path: Path.Combine(drive.Root, UsbExtreme.PartFile(splitName, discId, part)) + ".part",
                        Length: Math.Min(UsbExtreme.PartBytes, length - (part * UsbExtreme.PartBytes))))
                    .ToList()
                : [(Path: Path.Combine(folder, discId.OplFileStem + (zso ? ".zso.part" : ".iso.part")), Length: length)];
            long zsoBytes = 0;
            try
            {
                if (!split)
                {
                    Directory.CreateDirectory(folder);
                }

                var written = new List<string>();
                using (var source = open?.Invoke(item) ?? IsoUserDataStream.Open(item.DataFile!))
                {
                    long before = 0;
                    foreach (var segment in segments)
                    {
                        var at = before;
                        var forward = new DiscBackupCompressor.Forward<long>(done => Report(index, count, item, length, at + done, null));
                        if (zso)
                        {
                            var made = DriveFileWriter.WriteZso(source, segment.Path, length, DriveGameNames.Fat32FileMax, forward, cancellationToken);
                            written.Add(made.ImageSha1);
                            zsoBytes = made.FileBytes;
                        }
                        else
                        {
                            written.Add(DriveFileWriter.Write(source, segment.Path, segment.Length, forward, cancellationToken));
                        }

                        before += segment.Length;
                    }
                }

                var checkSkipped = false;
                if (options.Check)
                {
                    Report(index, count, item, length, length, 0);
                    var skip = checkSkip?.Next() ?? default;
                    using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, skip);
                    try
                    {
                        long before = 0;
                        for (var i = 0; i < segments.Count; i++)
                        {
                            var at = before;
                            var forward = new DiscBackupCompressor.Forward<long>(done => Report(index, count, item, length, length, at + done));
                            string back;
                            try
                            {
                                // A ZSO is read back as OPL reads it: the image it holds is the one written.
                                back = zso ? DriveFileWriter.ReadBackZso(segments[i].Path, forward, either.Token) : DriveFileWriter.ReadBack(segments[i].Path, forward, either.Token);
                            }
                            catch (InvalidDataException)
                            {
                                back = string.Empty;
                            }

                            if (!string.Equals(back, written[i], StringComparison.OrdinalIgnoreCase))
                            {
                                DeleteAll(segments);
                                Add(new BayQueueResult(item, BayInstallOutcome.CheckFailed,
                                    title + " failed the check: the copy read back from " + _where + " differs from the image, so it was deleted."));
                                return;
                            }

                            before += segments[i].Length;
                        }
                    }
                    catch (OperationCanceledException) when (skip.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                    {
                        checkSkipped = true;
                    }
                }

                // Named last, so a game only shows in the loaders once it is whole (and checked).
                string relative;
                string? gameFileName;
                List<string> finals;
                if (split)
                {
                    finals = [.. segments.Select(segment => segment.Path[..^".part".Length])];
                    try
                    {
                        var list = Path.Combine(drive.Root, UsbExtreme.ListName);
                        var listed = File.Exists(list) ? File.ReadAllBytes(list) : [];
                        for (var i = 0; i < segments.Count; i++)
                        {
                            PutInPlace.Move(segments[i].Path, finals[i]);
                        }

                        byte[] entries = [.. listed.AsSpan(0, listed.Length / UsbExtreme.EntryBytes * UsbExtreme.EntryBytes), .. UsbExtreme.Entry(splitName, discId, segments.Count, item.Media == MediaKind.Cd)];
                        DriveFileWriter.WriteAll(list + ".part", entries);
                        PutInPlace.Move(list + ".part", list);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        foreach (var final in finals)
                        {
                            TryDelete(final);
                        }

                        throw;
                    }

                    relative = Path.GetFileName(finals[0]);
                    gameFileName = null;
                }
                else
                {
                    // A DVD's iso is Redump's own file, so its hash names it; a CD's iso holds only its sectors' data, so
                    // Redump's .bin of that many raw sectors does, when only one disc is that size (as renaming does).
                    var cd = item.Media is MediaKind.Cd or MediaKind.CdMultiTrack;
                    // A title a person gave wins over both.
                    var redumpName = zso || item.TitleIsGiven
                        ? null
                        : redump?.Check(length, written[0]) is { Verdict: RedumpVerdict.Matches, Game: { } game }
                            ? game.Name
                            : cd ? DriveGameNames.RedumpNameBySize(redump, length, cd: true) : null;
                    var name = zso ? DriveGameNames.ZsoFileName(discId, title) : DriveGameNames.FileName(setup.Loader, discId, title, redumpName);
                    var path = Path.Combine(folder, name);
                    relative = Path.GetRelativePath(drive.Root, path);
                    if (File.Exists(path))
                    {
                        DeleteAll(segments);
                        Add(new BayQueueResult(item, BayInstallOutcome.Failed, title + " was not installed: " + _where + " already has a file named " + relative + "."));
                        return;
                    }

                    PutInPlace.Move(segments[0].Path, path, replace: false);
                    finals = [path];

                    // NHDDL reads no ZSO, so a compressed game gets no NHDDL settings.
                    gameFileName = zso ? null : name;
                }

                _onDrive.Add(discId.Canonical);
                _spent += zso ? zsoBytes : length;
                var runs = finals.Sum(final => DriveFileWriter.Runs(final) ?? 1);

                var message = title + " was installed on " + _where
                    + (split
                        ? string.Create(CultureInfo.InvariantCulture, $" in {segments.Count} parts of up to 1 GB for OPL (USBExtreme, as \"{splitName}\"), as FAT32 holds no file of 4 GB or more")
                        : zso
                            ? " as " + relative + ", compressed as ZSO for OPL 1.2 from " + Size(length) + " to " + Size(zsoBytes) + ", as FAT32 holds no file of 4 GB or more"
                            : " as " + relative)
                    + (checkSkipped ? ". It was not checked: its check was skipped." : options.Check ? (split ? "; each part was checked." : zso ? "; it was checked." : " and checked.") : ".");
                var (cardNote, cardRuns, cardFailed) = options.MemoryCards ? GiveCard(discId, gameFileName) : (string.Empty, 0, false);
                var (artNote, artMissing, artWhy) = artwork is null ? (string.Empty, false, null) : SendArtwork(discId, title, artwork.For(drive));
                if (runs + cardRuns > MaxRuns)
                {
                    message += string.Create(CultureInfo.InvariantCulture,
                        $" Its files are in {runs + cardRuns} pieces, and OPL and NHDDL read at most {MaxRuns}: the drive's free space is broken up. Move other files off the drive and install it again.");
                }

                Add(new BayQueueResult(item, BayInstallOutcome.Installed, message + artNote + cardNote)
                {
                    ArtworkMissing = artMissing,
                    ArtworkWhy = artWhy,
                    CardLeftOut = cardFailed ? new InstallCardLeft(InstallCardWhy.Other, InstallCardHas.None, cardNote.Trim()) : null,
                    PartitionName = relative,
                    CheckSkipped = checkSkipped,
                });
            }
            catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested || ex is DiscCopyFeedBrokenException)
            {
                DeleteAll(segments);
                Add(new BayQueueResult(item, BayInstallOutcome.Cancelled, title + " was cancelled. What was written of it was deleted."));
            }
            catch (ZsoTooLargeException)
            {
                DeleteAll(segments);
                Add(new BayQueueResult(item, BayInstallOutcome.TooLargeForFileSystem,
                    title + " was not installed: compressed as ZSO it is still over the 4 GB that FAT32 holds in one file. Split it for OPL, or prepare the drive as exFAT."));
            }
            catch (EndOfStreamException)
            {
                DeleteAll(segments);
                Add(new BayQueueResult(item, BayInstallOutcome.Failed, title + " failed: its image ended before all of it was read. Nothing of it was left on " + _where + "."));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                DeleteAll(segments);
                Add(new BayQueueResult(item, BayInstallOutcome.Failed, title + " failed: " + ex.Message.TrimEnd() + " Nothing of it was left on " + _where + "."));
            }
        }

        private static void DeleteAll(IEnumerable<(string Path, long Length)> segments)
        {
            foreach (var segment in segments)
            {
                TryDelete(segment.Path);
            }
        }

        // One card per game, as DriveMemoryCards gives it; what it writes counts against the free space.
        private (string Note, int Runs, bool Failed) GiveCard(DiscId discId, string? gameFileName)
        {
            var card = DriveMemoryCards.Give(drive.Root, setup, discId, gameFileName, options.MemoryCardSize, now);
            _spent += card.Bytes;
            return (card.Note, card.Runs, card.Failed);
        }

        private (string Note, bool Missing, string? Why) SendArtwork(DiscId discId, string title, ArtworkCache cache)
        {
            var art = Path.Combine(drive.Root, "ART");
            try
            {
                _artOnDrive ??= DriveArtwork.List(drive.Root);
                var plan = BayArtwork.Plan([new ArtworkGame(discId, title)], cache, _artOnDrive, replaceExisting: false);
                if (plan.WithoutArt.Count > 0)
                {
                    return (" No artwork could be downloaded for it.", true, null);
                }

                Directory.CreateDirectory(art);
                var stays = DriveArtwork.KeepFirst(drive.Root, plan, cache);
                List<ArtworkFile> goes = [.. plan.ToSend.Where(file => !stays.ContainsKey((discId, file.Cached.Kind)))];
                foreach (var file in goes)
                {
                    DriveFileWriter.WriteWhole(Path.Combine(art, file.RemoteName), file.Cached.Content);
                    _artOnDrive[file.RemoteName] = file.Cached.Content.Length;
                    _spent += file.Cached.Content.Length;
                }

                var none = goes.Count == 0 && plan.AlreadyOnPs2 == 0;
                var note = none ? string.Empty : string.Create(CultureInfo.InvariantCulture, $" Its artwork was copied: {goes.Count} files");
                note += plan.AlreadyOnPs2 > 0 ? string.Create(CultureInfo.InvariantCulture, $", {plan.AlreadyOnPs2} already on the drive.") : none ? string.Empty : ".";
                return (
                    note + string.Concat(stays.Values.Select(why => " " + why.Whole)),
                    none,
                    none && stays.Count > 0 ? ArtworkTexts.NotThere("copied", stays.Values.First().Told) : null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return (" Its artwork could not be copied: " + ex.Message.TrimEnd(), true, Loadout.Artwork.ArtworkTexts.NotThere("copied", UserFacingText.Describe(ex.Message)));
            }
        }

        private void Report(int index, int count, QueuePreviewItem item, long length, long written, long? checkedBytes) =>
            progress?.Report(new BayQueueProgress(
                index,
                count,
                item,
                new BayInstallStatus((ulong)length, (ulong)written, (ulong)written, Checking: checkedBytes is not null) { CheckedBytes = (ulong?)checkedBytes }));

        // A simulated drive's room is its size less what is in its folder, as read when it was listed.
        private long FreeNow()
        {
            if (drive.Kind == DriveKind.Simulated)
            {
                return drive.FreeBytes - _spent;
            }

            try
            {
                return new DriveInfo(drive.Root).AvailableFreeSpace;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return drive.FreeBytes - _spent;
            }
        }

        private void Add(BayQueueResult result)
        {
            _results.Add(result);
            finished?.Report(result);
        }

        private static void TryDelete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A .part file no loader lists; the next install of the game writes over it.
            }
        }

        private static string Size(long bytes) => bytes >= 1L << 30
            ? (bytes / (double)(1L << 30)).ToString("0.00", CultureInfo.InvariantCulture) + " GB"
            : (bytes / (double)(1L << 20)).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
    }
}
