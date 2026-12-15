using System.Collections.ObjectModel;
using System.Globalization;
using System.Net.Http;
using System.Windows.Input;
using Loadout.Artwork;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Library;

namespace Loadout.App;

/// <summary>
/// The Artwork page. Download fetches the covers, icons, backgrounds, and screenshots of the installed
/// games into the artwork cache; Send to PS2 writes the cached files the PS2 lacks into OPL's ART folder
/// through Loadout Bay, or every one of them when the user asks to replace what is there. With a drive picked in the
/// target picker, the page lists the drive's games and Copy to X: writes their artwork into the drive's ART folder.
/// </summary>
public sealed class ArtworkViewModel : ObservableObject, IDisposable
{
    private readonly ArtworkCache _cache;
    private readonly ArtworkDownloader _downloader;
    private readonly Func<string> _hostFor;
    private readonly Func<IReadOnlyList<InstalledGameRow>> _installed;
    private readonly Func<Loadout.Drives.DriveTarget?> _drive;
    private readonly Func<IReadOnlyList<Loadout.Drives.DriveGame>> _driveGames;
    private readonly OperationLog _log;
    private readonly BayTurn _turn;
    private readonly AsyncRelayCommand _download;
    private readonly AsyncRelayCommand _send;
    private CancellationTokenSource? _work;
    private IReadOnlyList<ArtworkRow> _picked = [];
    private bool _replaceExisting;
    private int _cached;
    private PageStatus _status;

    public ArtworkViewModel(
        ArtworkCache cache,
        ArtworkDownloader downloader,
        Func<string> hostFor,
        Func<IReadOnlyList<InstalledGameRow>> installed,
        OperationLog log,
        BayTurn turn,
        Func<Loadout.Drives.DriveTarget?>? drive = null,
        Func<IReadOnlyList<Loadout.Drives.DriveGame>>? driveGames = null)
    {
        _turn = turn ?? throw new ArgumentNullException(nameof(turn));
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        _downloader = downloader ?? throw new ArgumentNullException(nameof(downloader));
        _hostFor = hostFor ?? throw new ArgumentNullException(nameof(hostFor));
        _installed = installed ?? throw new ArgumentNullException(nameof(installed));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _drive = drive ?? (() => null);
        _driveGames = driveGames ?? (() => []);
        _download = new AsyncRelayCommand(DownloadAsync);
        _send = new AsyncRelayCommand(SendAsync);
        CancelCommand = new RelayCommand(() => _work?.Cancel());
        _status = IdleStatus();
    }

    public ObservableCollection<ArtworkRow> Games { get; } = new();

    public ICommand DownloadCommand => _download;

    public ICommand SendCommand => _send;

    public ICommand CancelCommand { get; }

    /// <summary>Download artwork's label: with games picked, it fetches theirs only and says how many.</summary>
    public string DownloadLabel => _picked.Count == 0
        ? "_Download artwork"
        : string.Create(CultureInfo.CurrentCulture, $"_Download artwork ({_picked.Count})");

    /// <summary>Send to PS2's label (Copy to X: for a drive): with games picked, it sends theirs only and says how many.</summary>
    public string SendLabel => (_drive() is { } drive ? "_Copy to " + drive.Letter : "_Send to PS2")
        + (_picked.Count == 0 ? string.Empty : string.Create(CultureInfo.CurrentCulture, $" ({_picked.Count})"));

    /// <summary>What Send does, for its tooltip.</summary>
    public string SendTip => _drive() is { } drive
        ? "Writes the cached artwork " + drive.Letter + " doesn't have yet into its ART folder, where OPL and NHDDL read it: of the games picked in the list, or of every game when none is picked. Download artwork first fetches it."
        : "Writes the cached artwork the PS2 doesn't have yet into OPL's ART folder, through Loadout Bay at the address in Settings: of the games picked in the list, or of every game when none is picked. Download artwork first fetches it.";

    /// <summary>The replace tick's text.</summary>
    public string ReplaceLabel => "Replace artwork already on " + (_drive() is { } drive ? drive.Letter : "the PS2");

    /// <summary>True while a drive is picked: the empty state then points to Install.</summary>
    public bool ForDrive => _drive() is not null;

    public string EmptyHeadline => _drive() is { } drive ? "No games on " + drive.Name + " (" + drive.Letter + ")" : "No installed games yet";

    public string EmptyDetail => _drive() is not null
        ? "Artwork is fetched for the games on the drive. Install games to it first."
        : "Artwork is fetched for the games on the PS2. Connect on Installed Games to read their list.";

    /// <summary>The games picked in the list, as the list says each time its picking changes; none picked means every game.</summary>
    public void SetPicked(IReadOnlyList<ArtworkRow> picked)
    {
        _picked = picked ?? [];
        OnPropertyChanged(nameof(DownloadLabel));
        OnPropertyChanged(nameof(SendLabel));
    }

    public bool IsIdle => _work is null;

    public bool IsBusy => _work is not null;

    /// <summary>False until there are installed games, when the page shows its empty state instead of the table.</summary>
    public bool HasGames => Games.Count > 0;

    /// <summary>Send also replaces files the PS2 already has. Each new file is whole before the old one goes.</summary>
    public bool ReplaceExisting
    {
        get => _replaceExisting;
        set => SetField(ref _replaceExisting, value);
    }

    public PageStatus Status
    {
        get => _status;
        private set => SetField(ref _status, value);
    }

    /// <summary>Drops the Done line's Eject when another target is picked or the drive is gone.</summary>
    public void KeepEjectFor(Loadout.Drives.DriveTarget? picked) => Status = Status.KeepEjectFor(picked);

    /// <summary>The page header's summary, such as "38 OF 42 CACHED".</summary>
    public string Summary => Games.Count == 0
        ? ""
        : string.Create(CultureInfo.CurrentCulture, $"{_cached} OF {Games.Count} CACHED");

    /// <summary>Stops a download or send that is still running. The window calls this when it closes.</summary>
    public void Dispose()
    {
        _work?.Cancel();
        _download.Dispose();
        _send.Dispose();
    }

    /// <summary>Shows the installed games with what the cache holds for each. The page calls this when it opens.</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(SendLabel));
        OnPropertyChanged(nameof(SendTip));
        OnPropertyChanged(nameof(ReplaceLabel));
        OnPropertyChanged(nameof(ForDrive));
        OnPropertyChanged(nameof(EmptyHeadline));
        OnPropertyChanged(nameof(EmptyDetail));
        _cached = 0;
        var rows = new List<ArtworkRow>();
        foreach (var game in AllTargets())
        {
            var kinds = OplArtCatalog.Kinds.Count(kind => _cache.TryGet(game.DiscId, kind) is not null);
            _cached += kinds > 0 ? 1 : 0;
            rows.Add(new ArtworkRow(
                game.DiscId.Canonical,
                game.Title,
                _cache.CoverOrIconPath(game.DiscId.Canonical),
                kinds == 0 ? "Not downloaded" : kinds.ToString(CultureInfo.CurrentCulture) + " of " + OplArtCatalog.Kinds.Count.ToString(CultureInfo.CurrentCulture) + " kinds cached"));
        }

        // The same games read again change in place, so what is picked in the list stays picked.
        if (Games.Select(row => (row.DiscId, row.Title)).SequenceEqual(rows.Select(row => (row.DiscId, row.Title))))
        {
            for (var i = 0; i < rows.Count; i++)
            {
                Games[i].Update(rows[i].ArtPath, rows[i].Cached);
            }
        }
        else
        {
            Games.Clear();
            foreach (var row in rows)
            {
                Games.Add(row);
            }
        }

        OnPropertyChanged(nameof(HasGames));
        OnPropertyChanged(nameof(Summary));
        // A result stays until the next download or send; only the idle line follows the list.
        if (IsIdle && Status.Kind == StatusKind.Idle)
        {
            Status = IdleStatus();
        }
    }

    private PageStatus IdleStatus() =>
        Games.Count == 0
            ? _drive() is { } drive
                ? PageStatus.Idle("No games on " + drive.Name + " (" + drive.Letter + ")", "Install games to it first.")
                : PageStatus.Idle("No installed games yet", "Connect on Installed Games first.")
            : PageStatus.Idle(
                string.Create(CultureInfo.CurrentCulture, $"Artwork is cached for {_cached} of {Games.Count} games"),
                _cached < Games.Count ? "Download artwork fetches what is missing." : SendHint());

    private string SendHint() => _drive() is { } drive
        ? "Copy to " + drive.Letter + " copies it into the drive's ART folder."
        : "Send to PS2 copies it into OPL's ART folder.";

    // The picked games, or every one when none is picked.
    private List<ArtworkGame> Targets()
    {
        var all = AllTargets();
        return _picked.Count == 0 ? all : [.. all.Where(game => _picked.Any(row => row.DiscId == game.DiscId.Canonical))];
    }

    // Whole games with a disc ID, once each: art is named after the disc, not the partition. With a drive picked, the
    // games on the drive.
    private List<ArtworkGame> AllTargets() =>
        (_drive() is not null
            ? _driveGames().Select(game => DiscId.TryParse(game.DiscId, out var discId) ? new ArtworkGame(discId, game.Title) : null)
            : _installed()
                .Where(BayGameChanges.CanEdit)
                .Select(row => DiscId.TryParse(row.DiscId, out var discId) ? new ArtworkGame(discId, row.Title) : null))
            .OfType<ArtworkGame>()
            .DistinctBy(game => game.DiscId)
            .OrderBy(game => game.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    private async Task DownloadAsync()
    {
        var games = Targets();
        if (!IsIdle || games.Count == 0)
        {
            Status = games.Count == 0 ? IdleStatus() : Status;
            return;
        }

        using var work = Begin();
        var withArt = 0;
        try
        {
            for (var i = 0; i < games.Count; i++)
            {
                Status = PageStatus.Busy(
                    "Downloading artwork",
                    string.Create(CultureInfo.CurrentCulture, $"{games[i].Title} ({i + 1} of {games.Count})"),
                    i * 100.0 / games.Count);
                var cached = await _downloader.CollectAsync(games[i].DiscId, work.Token);
                withArt += cached.Count > 0 ? 1 : 0;
            }

            Status = PageStatus.Ok(
                string.Create(CultureInfo.CurrentCulture, $"Artwork is cached for {withArt} of {games.Count} games"),
                withArt < games.Count ? "Games without it have none online." : SendHint());
        }
        catch (OperationCanceledException)
        {
            Status = PageStatus.Warn("Download cancelled", "What was downloaded stays cached.");
        }
        catch (HttpRequestException ex)
        {
            Status = PageStatus.Error("Artwork wasn't downloaded", ex.Message);
        }
        finally
        {
            End();
        }

        _log.Add(Status.LogLine);
    }

    private async Task SendAsync()
    {
        if (_drive() is { } drive)
        {
            await CopyAsync(drive);
            return;
        }

        var host = _hostFor().Trim();
        var games = Targets();
        if (!IsIdle || host.Length == 0 || games.Count == 0)
        {
            Status = host.Length == 0 ? PageStatus.NoAddress : games.Count == 0 ? IdleStatus() : Status;
            return;
        }

        using var work = Begin();
        const string Sending = "Sending artwork to the PS2";
        Status = PageStatus.Busy(Sending, "Asking Loadout Bay which artwork the PS2 has.");
        var progress = new Progress<ArtworkSendProgress>(step =>
        {
            var percent = step.BytesTotal == 0 ? 100 : step.BytesDone * 100.0 / step.BytesTotal;
            Status = PageStatus.Busy(
                Sending,
                step.CurrentFile.Length == 0
                    ? Status.Detail
                    : string.Create(CultureInfo.CurrentCulture, $"File {step.FilesDone + 1} of {step.FilesTotal}: {step.CurrentFile} · {Mb(step.BytesDone)} of {Mb(step.BytesTotal)} MB"),
                percent);
        });
        var sending = false;
        try
        {
            // Loadout Bay's turn for the send's connection: while another page uses it, Cancel stops the wait, and the status
            // says so once it has lasted about a second (TurnWait).
            PageStatus? shown = null;
            var waiting = new TurnWait(null, holder =>
            {
                shown ??= Status;
                Status = holder is { } other ? PageStatus.WaitingFor(other, BayUse.Artwork) : shown;
            });
            ArtworkSendResult result;
            using (await _turn.TakeAsync(BayUse.Artwork, waiting, work.Token))
            {
                sending = true;
                result = await BayArtwork.SendAsync(host, games, _cache, ReplaceExisting, progress, cancellationToken: work.Token);
            }

            foreach (var failure in result.Failed)
            {
                _log.Add(failure.File.RemoteName + " was not sent. " + failure.Reason);
            }

            Status = SendStatus(result);
        }
        catch (OperationCanceledException)
        {
            Status = sending
                ? PageStatus.Warn("Sending cancelled", "The file being sent was left as it was on the PS2.")
                : PageStatus.Warn("Sending cancelled", BayTurn.Cancelled + " Nothing was sent.");
        }
        catch (LoadoutBayException ex)
        {
            Status = PageStatus.Error("Artwork wasn't sent", PageStatus.BayReason(ex));
        }
        finally
        {
            End();
        }

        _log.Add(Status.LogLine);
    }

    // The drive's version of Send: the cached files it lacks go into its ART folder.
    private async Task CopyAsync(Loadout.Drives.DriveTarget drive)
    {
        var games = Targets();
        if (!IsIdle || games.Count == 0)
        {
            Status = games.Count == 0 ? IdleStatus() : Status;
            return;
        }

        using var work = Begin();
        var where = drive.Name + " (" + drive.Letter + ")";
        var copying = "Copying artwork to " + where;
        Status = PageStatus.Busy(copying, "Reading which artwork it has.");
        var progress = new Progress<ArtworkSendProgress>(step => Status = PageStatus.Busy(
            copying,
            step.CurrentFile.Length == 0
                ? Status.Detail
                : string.Create(CultureInfo.CurrentCulture, $"File {step.FilesDone + 1} of {step.FilesTotal}: {step.CurrentFile} · {Mb(step.BytesDone)} of {Mb(step.BytesTotal)} MB"),
            step.BytesTotal == 0 ? 100 : step.BytesDone * 100.0 / step.BytesTotal));
        try
        {
            var replace = ReplaceExisting;
            var result = await Task.Run(() => Loadout.Drives.DriveArtwork.Copy(drive.Root, games, _cache, replace, progress, work.Token), work.Token);
            foreach (var failure in result.Failed)
            {
                _log.Add(failure.File.RemoteName + " was not copied to " + where + ". " + failure.Reason);
            }

            // Once files went to the drive, the Done line offers to eject it.
            Status = result.Sent.Count > 0 && _drive()?.Key == drive.Key ? CopyStatus(result, where) with { Eject = drive } : CopyStatus(result, where);
        }
        catch (OperationCanceledException)
        {
            Status = PageStatus.Warn("Copying cancelled", "The files copied so far stay on " + where + ".");
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Status = PageStatus.Error("Artwork wasn't copied to " + where, ex.Message);
        }
        finally
        {
            End();
        }

        _log.Add(Status.LogLine);
    }

    private static PageStatus CopyStatus(ArtworkSendResult result, string where)
    {
        var plan = result.Plan;
        var headline = plan.ToSend.Count == 0
            ? where + " already has all the cached artwork"
            : string.Create(CultureInfo.CurrentCulture, $"Copied {result.Sent.Count} of {plan.ToSend.Count} files to {where}");
        var detail = new List<string>();
        if (plan.ToSend.Count > 0)
        {
            detail.Add(Mb(plan.Bytes) + " MB.");
        }

        if (plan.AlreadyOnPs2 > 0)
        {
            detail.Add(string.Create(CultureInfo.CurrentCulture, $"{plan.AlreadyOnPs2} files were already on the drive and were kept."));
        }

        if (plan.WithoutArt.Count > 0)
        {
            detail.Add(string.Create(CultureInfo.CurrentCulture, $"{plan.WithoutArt.Count} games have no cached artwork: Download first."));
        }

        if (result.Failed.Count > 0)
        {
            detail.Add(string.Create(CultureInfo.CurrentCulture, $"{result.Failed.Count} files could not be written: see Logs."));
            return PageStatus.Warn(headline, string.Join(" ", detail));
        }

        return PageStatus.Ok(headline, string.Join(" ", detail));
    }

    private static PageStatus SendStatus(ArtworkSendResult result)
    {
        var plan = result.Plan;
        var headline = plan.ToSend.Count == 0
            ? "The PS2 already has all the cached artwork"
            : string.Create(CultureInfo.CurrentCulture, $"Sent {result.Sent.Count} of {plan.ToSend.Count} files");
        var detail = new List<string>();
        if (plan.ToSend.Count > 0)
        {
            detail.Add(Mb(plan.Bytes) + " MB.");
        }

        if (plan.AlreadyOnPs2 > 0)
        {
            detail.Add(string.Create(CultureInfo.CurrentCulture, $"{plan.AlreadyOnPs2} files were already on the PS2 and were kept."));
        }

        if (plan.WithoutArt.Count > 0)
        {
            detail.Add(string.Create(CultureInfo.CurrentCulture, $"{plan.WithoutArt.Count} games have no cached artwork: Download first."));
        }

        if (result.Failed.Count > 0)
        {
            detail.Add(string.Create(CultureInfo.CurrentCulture, $"{result.Failed.Count} files were refused: see Logs."));
            return PageStatus.Warn(headline, string.Join(" ", detail));
        }

        return PageStatus.Ok(headline, string.Join(" ", detail));
    }

    private CancellationTokenSource Begin()
    {
        _work = new CancellationTokenSource();
        OnPropertyChanged(nameof(IsIdle));
        OnPropertyChanged(nameof(IsBusy));
        return _work;
    }

    private void End()
    {
        _work = null;
        OnPropertyChanged(nameof(IsIdle));
        OnPropertyChanged(nameof(IsBusy));
        Refresh();
    }

    private static string Mb(long bytes) => (bytes / 1048576.0).ToString("0.0", CultureInfo.CurrentCulture);
}

/// <summary>A game on the Artwork page: its picture from the cache, if any, and what the cache holds.</summary>
public sealed class ArtworkRow(string discId, string title, string? artPath, string cached) : ObservableObject
{
    private string? _artPath = artPath;
    private string _cached = cached;

    public string DiscId { get; } = discId;

    public string Title { get; } = title;

    public string? ArtPath
    {
        get => _artPath;
        private set => SetField(ref _artPath, value);
    }

    public string Cached
    {
        get => _cached;
        private set => SetField(ref _cached, value);
    }

    /// <summary>What the cache holds now, read again in place, so the row stays picked.</summary>
    public void Update(string? artPath, string cached)
    {
        ArtPath = artPath;
        Cached = cached;
    }

    /// <summary>What a screen reader says for the row.</summary>
    public override string ToString() => Title;
}
