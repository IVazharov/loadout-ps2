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
/// games to this PC; Send to PS2 writes the files the PS2 lacks into OPL's ART folder
/// through Loadout Bay, or every one of them when the user asks to replace what is there. With a drive picked in the
/// target picker, the page lists the drive's games and Copy to X: writes their artwork into the drive's ART folder.
/// </summary>
public sealed partial class ArtworkViewModel : ObservableObject, IDisposable, IFindsGames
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
    private ArtworkRow[] _picked = [];
    private bool _replaceExisting;
    private List<DiscArtwork> _artwork = [];

    // Where all of it was sent, by the PS2 or drive, since the last look that found something.
    private readonly HashSet<string> _sent = new(StringComparer.Ordinal);
    private PageStatus _status;

    // The PS2 or drive whose games were listed as the status was last looked at.
    private (string Key, Loadout.Drives.DriveTarget? Drive) _newsOf = (string.Empty, null);

    // The PS2 the list of its games was read from, which alone gets their artwork; null before a list.
    private readonly Func<ListedPs2?> _ps2;

    public ArtworkViewModel(
        ArtworkCache cache,
        ArtworkDownloader downloader,
        Func<string> hostFor,
        Func<IReadOnlyList<InstalledGameRow>> installed,
        OperationLog log,
        BayTurn turn,
        Func<Loadout.Drives.DriveTarget?>? drive = null,
        Func<IReadOnlyList<Loadout.Drives.DriveGame>>? driveGames = null,
        Func<ListedPs2?>? ps2 = null)
    {
        _ps2 = ps2 ?? (() => null);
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
        Find = new FindGameViewModel(Games, NamesOf, GamesTexts.FindTip, OnFound);
        _status = IdleStatus();
    }

    /// <summary>Every game of the list, whatever <see cref="Find"/> hides.</summary>
    public ObservableCollection<ArtworkRow> Games { get; } = new();

    /// <summary>
    /// Find a game, over this list. What it hides is never downloaded or sent for: it leaves the selection, and with nothing selected the
    /// buttons are for the games shown, which they then count.
    /// </summary>
    public FindGameViewModel Find { get; }

    private static FindableGame NamesOf(object row) => row is ArtworkRow game ? new(game.DiscId, game.Title, game.DiscId) : new(string.Empty, null, null);

    // With the window's list the hidden rows have left the selection already, and it has told the page.
    private void OnFound()
    {
        var shown = Find.Among(_picked);
        if (shown.Length != _picked.Length)
        {
            _picked = shown;
        }

        OnPropertyChanged(nameof(DownloadLabel));
        OnPropertyChanged(nameof(SendLabel));
        OnPropertyChanged(nameof(CanWork));
        OnPropertyChanged(nameof(CanSend));
        OnPropertyChanged(nameof(CanChangePicture));
        OnPropertyChanged(nameof(ChangePictureTip));
        OnPropertyChanged(nameof(Summary));
    }

    public ICommand DownloadCommand => _download;

    public ICommand SendCommand => _send;

    public ICommand CancelCommand { get; }

    // How many games the buttons are for, where it isn't every one: those picked, or those Find a game shows.
    private string OfHowMany => _picked.Length > 0 || Find.Found is not null
        ? string.Create(CultureInfo.InvariantCulture, $" ({(_picked.Length > 0 ? _picked.Length : Find.Found)})")
        : string.Empty;

    /// <summary>Download artwork's label: with games picked, or some found, it fetches theirs only and says how many.</summary>
    public string DownloadLabel => "_Download artwork" + OfHowMany;

    /// <summary>Send to PS2's label (Copy to X: for a drive): with games picked, or some found, it sends theirs only and says how many.</summary>
    public string SendLabel => (_drive() is { } drive ? "_Copy to " + drive.Letter : "_Send to PS2") + OfHowMany;

    /// <summary>Whether the two buttons are on: nothing runs, there are games, and what is typed in Find a game finds some.</summary>
    public bool CanWork => IsIdle && HasGames && !Find.NothingMatches;

    /// <summary>The same for Send, which waits while Loadout goes to another PS2.</summary>
    public bool CanSend => CanWork && !LeavesPs2();

    /// <summary>What Send does, for its tooltip.</summary>
    public string SendTip => _drive() is { } drive
        ? "Copies the artwork on this PC into the ART folder of " + drive.Letter + ", where OPL and NHDDL read it: of the games selected, or of every game shown. What the drive has already" + Kept
        : "Puts the artwork on this PC into OPL's folder on the PS2: of the games selected, or of every game shown. What the PS2 has already" + Kept;

    private const string Kept = " is kept, but where you chose a picture of your own.";

    /// <summary>True while a game shown wasn't looked for yet: Download is then the amber button.</summary>
    public bool DownloadIsPrimary => _artwork.Any(game => !game.IsLookedFor);

    /// <summary>
    /// True once every game was looked for, until its artwork was sent. Loadout doesn't know what the PS2 has before it asks, so the button stays
    /// on after it too.
    /// </summary>
    public bool SendIsPrimary => !DownloadIsPrimary && _artwork.Any(game => game.Here.Count > 0) && !_sent.Contains(TargetKey);

    private string TargetKey => _drive()?.Key ?? KeyOf(_ps2());

    private static string KeyOf(ListedPs2? ps2) => "ps2 " + (ps2?.ConsoleKey ?? ps2?.Host);

    /// <summary>
    /// The hard disk's partitions are others now, OPL's among them maybe: whether <paramref name="ps2"/> has all the artwork isn't known any more. The next
    /// send looks what is there, as every one does.
    /// </summary>
    public void DiskChanged(ListedPs2 ps2)
    {
        ArgumentNullException.ThrowIfNull(ps2);
        if (_sent.Remove(KeyOf(ps2)))
        {
            OnPropertyChanged(nameof(SendIsPrimary));
        }
    }

    /// <summary>The replace tick's text.</summary>
    public string ReplaceLabel => "Replace those on " + (_drive() is { } drive ? drive.Letter : "the PS2");

    /// <summary>Whether the page is empty as no PS2 was read yet, which may be full of games: it then points to Installed Games, else to Install.</summary>
    public bool NeedsConnect => _drive() is null && _ps2() is null;

    /// <summary>False while the empty page says all there is to say: then the status panel would say it twice.</summary>
    public bool ShowsStatus => HasGames || Status.Kind != StatusKind.Idle;

    public string EmptyHeadline => _drive() is { } drive ? "No games on " + drive.Name + " (" + drive.Letter + ")" : NeedsConnect ? Going()?.Headline ?? "Connect to see your games" : "No installed games yet";

    public string EmptyDetail => _drive() is not null
        ? "Artwork is for the games on the drive. Install games to it first."
        : NeedsConnect && Going() is { } going ? going.Detail
        : "Artwork is for the games on the PS2. " + (NeedsConnect ? "Connect on Installed Games first." : "Install one first.");

    /// <summary>The games picked in the list, as the list says each time its picking changes; none picked means every game shown.</summary>
    public void SetPicked(IReadOnlyList<ArtworkRow> picked)
    {
        _picked = Find.Among(picked ?? []);
        OnPropertyChanged(nameof(DownloadLabel));
        OnPropertyChanged(nameof(SendLabel));
        OnPropertyChanged(nameof(CanChangePicture));
        OnPropertyChanged(nameof(ChangePictureTip));
    }

    public bool IsIdle => _work is null;

    public bool IsBusy => _work is not null;

    /// <summary>Why nothing may be copied to a drive now, as "it is being ejected"; null when it may.</summary>
    public Func<Loadout.Drives.DriveTarget, string?>? DriveHeld { get; set; }

    /// <summary>Where the artwork goes now, "the PS2" or a drive by name and letter; null while nothing is sent, as in a download.</summary>
    public string? SendingTo { get; private set; }

    /// <summary>The root of the drive it goes to; null for the PS2 and while nothing is sent.</summary>
    public string? SendingRoot { get; private set; }

    /// <summary>Raised once a send to the PS2 ended, however: files in OPL's partition may be others.</summary>
    public event EventHandler? SentToPs2;

    /// <summary>False until there are installed games, when the page shows its empty state instead of the table.</summary>
    public bool HasGames => Games.Count > 0;

    /// <summary>Send also replaces files the PS2 already has, once the question before it is answered. Each new file is whole before the old one goes.</summary>
    public bool ReplaceExisting
    {
        get => _replaceExisting;
        set => SetField(ref _replaceExisting, value);
    }

    public PageStatus Status
    {
        get => _status;
        private set
        {
            if (SetField(ref _status, value))
            {
                OnPropertyChanged(nameof(ShowsStatus));
            }
        }
    }

    /// <summary>Drops the Done line's Eject when another target is picked or the drive is gone.</summary>
    public void KeepEjectFor(Loadout.Drives.DriveTarget? picked) => Status = Status.KeepEjectFor(picked);

    /// <summary>The page header's summary, such as "42 GAMES · 38 WITH ARTWORK", and that the list is a saved one, as Installed Games' header says it.</summary>
    public string Summary => ArtworkTexts.Summary(_artwork.Count, _artwork.Count(game => game.Here.Count > 0), Find.Found)
        + (HasGames && FromBefore is not null ? " · " + InstalledGamesViewModel.SavedListHeader : string.Empty);

    /// <summary>What the list of the PS2's games is while it is from an earlier run (<see cref="InstalledGamesViewModel.SavedList"/>); null for one read in this run.</summary>
    public Func<string?> SavedList { get; init; } = () => null;

    private string? FromBefore => _drive() is null ? SavedList() : null;

    /// <summary>Stops a download or send that is still running. The window calls this when it closes.</summary>
    public void Dispose()
    {
        _work?.Cancel();
        _download.Dispose();
        _send.Dispose();
        _changePicture?.Dispose();
    }

    /// <summary>Shows the installed games with what this PC has for each. The page calls this when it opens.</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(SendTip));
        OnPropertyChanged(nameof(ReplaceLabel));
        OnPropertyChanged(nameof(ReplaceTip));
        OnPropertyChanged(nameof(NeedsConnect));
        OnPropertyChanged(nameof(EmptyHeadline));
        OnPropertyChanged(nameof(EmptyDetail));
        var rows = new List<ArtworkRow>();
        var artwork = new List<DiscArtwork>();
        var pictures = Pictures(_drive() is null ? _ps2() : null);
        foreach (var game in AllTargets())
        {
            var has = pictures.Of(game.DiscId);
            artwork.Add(has);
            rows.Add(new ArtworkRow(game.DiscId.Canonical, game.Title, pictures.CoverOrIconPath(game.DiscId.Canonical), ArtworkTexts.Cell(has), ArtworkTexts.Tip(has)));
        }

        _artwork = artwork;
        Find.Read(rows);

        // The same games read again change in place, so what is picked in the list stays picked.
        if (Games.Select(row => (row.DiscId, row.Title)).SequenceEqual(rows.Select(row => (row.DiscId, row.Title))))
        {
            for (var i = 0; i < rows.Count; i++)
            {
                Games[i].Update(rows[i]);
            }
        }
        else
        {
            // Those picked are gone with the rest.
            _picked = [];
            Games.Clear();
            foreach (var row in rows)
            {
                Games.Add(row);
            }
        }

        OnPropertyChanged(nameof(HasGames));
        OnPropertyChanged(nameof(CanWork));
        OnPropertyChanged(nameof(CanSend));
        OnPropertyChanged(nameof(CanChangePicture));
        OnPropertyChanged(nameof(ChangePictureTip));
        OnPropertyChanged(nameof(DownloadLabel));
        OnPropertyChanged(nameof(ShowsStatus));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(SendLabel));
        OnPropertyChanged(nameof(DownloadIsPrimary));
        OnPropertyChanged(nameof(SendIsPrimary));
        // A result stays until the next download or send, or until the games of another PS2 or drive are listed. What went wrong on a drive stays also
        // as that is pulled out: nobody picked anything else.
        if (IsIdle)
        {
            var pulledOut = _newsOf.Drive is { } drive && !IsThere(drive) && Status.Kind is StatusKind.Warn or StatusKind.Error;
            if (Status.Kind == StatusKind.Idle || (_newsOf.Key != TargetKey && !pulledOut))
            {
                Status = IdleStatus();
            }

            _newsOf = (TargetKey, _drive());
        }
    }

    private PageStatus IdleStatus()
    {
        if (Games.Count == 0)
        {
            return PageStatus.Idle(EmptyHeadline, EmptyDetail);
        }

        var (headline, detail) = ArtworkTexts.AtRest(_artwork, SendHint());
        return PageStatus.Idle(headline, FromBefore is { } list ? detail + " " + list : detail);
    }

    private string SendHint() => _drive() is { } drive ? "Copy to " + drive.Letter + " puts it on the drive." : "Send to PS2 puts it on the PS2.";

    // The picked games, or every one the list shows when none is picked: never one that Find a game hides.
    private List<ArtworkGame> Targets()
    {
        var all = AllTargets();
        var on = _picked.Length > 0 ? _picked : Find.Found is not null ? Find.Among(Games) : null;
        return on is null ? all : [.. all.Where(game => on.Any(row => row.DiscId == game.DiscId.Canonical))];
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

        using var work = Begin(sendingTo: null);
        var search = new ArtworkSearch { Games = games.Count };
        try
        {
            // The games never looked for come first, those that have all of it last: a look that stops midway goes on with the rest next time.
            var ordered = games.Select(game => (Game: game, Has: _cache.Of(game.DiscId)))
                .OrderBy(each => each.Has.IsLookedFor ? each.Has.NotOnline.Count > 0 ? 1 : 2 : 0).Select(each => each.Game).ToList();
            for (var i = 0; i < ordered.Count && !search.Stopped && !search.NotKept; i++)
            {
                Status = PageStatus.Busy(
                    "Downloading artwork",
                    string.Create(CultureInfo.InvariantCulture, $"{ordered[i].Title} ({i + 1} of {ordered.Count})"),
                    i * 100.0 / ordered.Count);
                var look = await _downloader.LookAsync(ordered[i].DiscId, work.Token);
                search = search with
                {
                    LookedFor = search.LookedFor + (look.IsWhole ? 1 : 0),
                    WithNew = search.WithNew + (look.New > 0 ? 1 : 0),
                    WithNone = search.WithNone + (look.IsWhole && look.Ready.Count == 0 ? 1 : 0),
                    Stopped = look.Stopped,
                    NotKept = look.NotKept,
                };
                if (look.New > 0)
                {
                    _sent.Clear();
                }
            }

            var (headline, detail, ok) = ArtworkTexts.Looked(search, SendHint());
            Status = ok ? PageStatus.Ok(headline, detail) : PageStatus.Warn(headline, detail);
        }
        catch (OperationCanceledException)
        {
            Status = PageStatus.Warn("Download cancelled", "What was downloaded stays on this PC.");
        }
        finally
        {
            End();
        }

        _log.Add(Status.LogLine);
    }

    private async Task SendAsync()
    {
        if (LeavesPs2())
        {
            return;
        }

        if (_drive() is { } drive)
        {
            await CopyAsync(drive);
            return;
        }

        // The PS2 these games were read from: whichever answers once the turn has come and the question is answered, nothing goes to another.
        var (host, ps2) = (_hostFor().Trim(), _ps2());
        var games = Targets();
        if (!IsIdle || host.Length == 0 || games.Count == 0)
        {
            Status = host.Length == 0 ? PageStatus.NoAddress : games.Count == 0 ? IdleStatus() : Status;
            return;
        }

        var before = Status;
        using var work = Begin("the PS2");
        var to = TargetKey;
        const string Sending = "Sending artwork to the PS2";
        Status = PageStatus.Busy(Sending, "Asking Loadout Bay which artwork the PS2 has.");
        var progress = new Progress<ArtworkSendProgress>(step =>
        {
            var percent = step.BytesTotal == 0 ? 100 : step.BytesDone * 100.0 / step.BytesTotal;
            Status = PageStatus.Busy(
                Sending,
                step.CurrentFile.Length == 0
                    ? Status.Detail
                    : string.Create(CultureInfo.InvariantCulture, $"File {step.FilesDone + 1} of {step.FilesTotal}: {step.CurrentFile} · {Mb(step.BytesDone)} of {Mb(step.BytesTotal)} MB"),
                percent);
        });
        var sending = false;
        try
        {
            // What the tick replaces may be a person's own work: how much of it there is asked first, and the turn given back meanwhile.
            var replace = ReplaceExisting;
            if (replace)
            {
                int count;
                using (await _turn.TakeAsync(BayUse.Artwork, Waiting(), work.Token))
                {
                    count = await BayArtwork.CountReplacedAsync(host, games, _cache, ps2: ps2, cancellationToken: work.Token);
                }

                if (!MayReplace(count, null))
                {
                    Status = before;
                    return;
                }
            }

            ArtworkSendResult result;
            using (await _turn.TakeAsync(BayUse.Artwork, Waiting(), work.Token))
            {
                sending = true;
                result = await BayArtwork.SendAsync(host, games, _cache, replace, progress, cancellationToken: work.Token, ps2: ps2);
            }

            foreach (var failure in result.Failed)
            {
                _log.Add(failure.File.RemoteName + " was not sent. " + failure.Reason);
            }

            foreach (var stays in result.NotTakenAway)
            {
                _log.Add(stays);
            }

            Status = SendStatus(result, "the PS2", "Sent", result.Sent.Count > 0 && CoverArtIsOff(ps2) ? OwnPictureTexts.CoverArtOff : null);
            AllSent(result, games.Count, to);
        }
        catch (OperationCanceledException)
        {
            Status = sending
                ? PageStatus.Warn("Sending cancelled", "The file being sent was left as it was on the PS2.")
                : PageStatus.Warn("Sending cancelled", BayTurn.Cancelled + " Nothing was sent.");
        }
        catch (OtherPs2Exception ex)
        {
            sending = false;

            // Nothing is wrong and nothing was changed: amber, as on the other pages.
            Status = _otherPs2 = PageStatus.Warn(ex.Headline, ex.ArtworkDetail);
        }
        catch (LoadoutBayException ex)
        {
            // Waiting for the choice of OPL's partition is no fault.
            Status = (ex.WaitsForOpl ? PageStatus.Warn("Artwork wasn't sent", WhyItWaits(ex)) : PageStatus.Error("Artwork wasn't sent", PageStatus.BayReason(ex))) with { LogPath = ex.LogNote };
        }
        finally
        {
            End();
            if (sending)
            {
                SentToPs2?.Invoke(this, EventArgs.Empty);
            }
        }

        _log.Add(Status.LogLine);
    }

    // This page has no Connect: its games are Installed Games', and so is the read its artwork goes by.
    private static string WhyItWaits(LoadoutBayException ex) =>
        ex.BusyWith == BayBusyWith.OplElsewhere ? Loadout.Files.FilesTexts.OplElsewhereOnGames : PageStatus.BayReason(ex);

    // The drive's version of Send: the cached files it lacks go into its ART folder.
    private async Task CopyAsync(Loadout.Drives.DriveTarget drive)
    {
        var games = Targets();
        if (!IsIdle || games.Count == 0)
        {
            Status = games.Count == 0 ? IdleStatus() : Status;
            return;
        }

        var where = Loadout.Drives.InstallTarget.NameOf(drive);
        if (DriveHeld?.Invoke(drive) is { } held)
        {
            Status = PageStatus.Warn("Artwork wasn't copied to " + where, OwnPictureTexts.Held(held, null));
            _log.Add(Status.LogLine);
            return;
        }

        var before = Status;
        using var work = Begin(where, drive.Root);
        var copying = "Copying artwork to " + where;
        Status = PageStatus.Busy(copying, "Reading which artwork it has.");
        var progress = new Progress<ArtworkSendProgress>(step => Status = PageStatus.Busy(
            copying,
            step.CurrentFile.Length == 0
                ? Status.Detail
                : string.Create(CultureInfo.InvariantCulture, $"File {step.FilesDone + 1} of {step.FilesTotal}: {step.CurrentFile} · {Mb(step.BytesDone)} of {Mb(step.BytesTotal)} MB"),
            step.BytesTotal == 0 ? 100 : step.BytesDone * 100.0 / step.BytesTotal));
        try
        {
            var replace = ReplaceExisting;
            if (replace && !MayReplace(await Task.Run(() => Loadout.Drives.DriveArtwork.CountReplaced(drive, games, _cache), work.Token), where))
            {
                Status = before;
                return;
            }

            // Pulled out while the question stood: what has its letter now may be another one.
            if (replace && !IsThere(drive))
            {
                Status = PageStatus.Warn("Artwork wasn't copied to " + where, "It isn't there any more.");
                return;
            }

            var result = await Task.Run(() => Loadout.Drives.DriveArtwork.Copy(drive, games, _cache, replace, progress, work.Token), work.Token);
            foreach (var failure in result.Failed)
            {
                _log.Add(failure.File.RemoteName + " was not copied to " + where + ". " + failure.Reason);
            }

            foreach (var stays in result.NotTakenAway)
            {
                _log.Add(stays);
            }

            // Once files went to the drive, the Done line offers to eject it.
            var status = SendStatus(result, where, "Copied");
            Status = result.Sent.Count > 0 && _drive()?.Key == drive.Key ? status with { Eject = drive } : status;
            AllSent(result, games.Count, drive.Key);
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

    private PageStatus SendStatus(ArtworkSendResult result, string where, string did, string? see = null)
    {
        var (plan, pictures) = (result.Plan, result.Pictures);
        see ??= OwnPictureTexts.See([.. result.Sent.Select(file => file.Cached.Kind).Distinct()], drive: did == "Copied", one: pictures.Sent == 1);
        var none = plan.WithoutArt.Count(game => _cache.Of(game.DiscId).HasNone);

        // What found no room on the PS2: OPL's partition is where all its artwork goes.
        var full = did == "Sent" ? result.NoRoomPictures : 0;
        var way = full > 0 ? WayFor(result) : null;
        var (headline, detail, ok) = ArtworkTexts.Sent(
            where, did, pictures.Sent, pictures.Of, plan.PicturesThere, plan.WithoutArt.Count - none, none, pictures.Failed + result.NotTakenAway.Count, see, result.TakenAway, full, way is not null,
            result.NotTakenAway.Count == 0 ? GamesTexts.Why(result.Failed.Where(failure => !(full > 0 && failure.NoRoom)).Select(failure => failure.Reason)) : GamesTexts.LogsHasThem);
        return (ok ? PageStatus.Ok(headline, detail) : PageStatus.Warn(headline, detail)).WithWay(way);
    }

    /// <summary>The way to a bigger OPL partition on the PS2 it is sent to, for something of that many bytes that had no room in it; null where Loadout can't make it bigger.</summary>
    public Func<long, OplWay?> Bigger { get; init; } = _ => null;

    /// <summary>The same on the PS2 a send reached, as that told, where Installed Games hasn't read it in this run: its list is a saved one.</summary>
    public Func<ArtworkSentTo, long, OplWay?> BiggerOn { get; init; } = (_, _) => null;

    private OplWay? WayFor(ArtworkSendResult result) => Bigger(result.NoRoomBytes) ?? (result.SentTo is { } ps2 ? BiggerOn(ps2, result.NoRoomBytes) : null);

    // What every game shown has is there now, so Send has nothing more to do until a look finds more.
    private void AllSent(ArtworkSendResult result, int games, string to)
    {
        if (result.Failed.Count == 0 && games == Games.Count)
        {
            _sent.Add(to);
        }
    }

    private CancellationTokenSource Begin(string? sendingTo, string? root = null)
    {
        (SendingTo, SendingRoot) = (sendingTo, root);
        _work = new CancellationTokenSource();
        OnPropertyChanged(nameof(IsIdle));
        OnPropertyChanged(nameof(CanWork));
        OnPropertyChanged(nameof(CanSend));
        OnPropertyChanged(nameof(CanChangePicture));
        OnPropertyChanged(nameof(IsBusy));
        return _work;
    }

    private void End()
    {
        _work = null;
        (SendingTo, SendingRoot) = (null, null);
        _newsOf = (TargetKey, _drive());
        OnPropertyChanged(nameof(IsIdle));
        OnPropertyChanged(nameof(CanWork));
        OnPropertyChanged(nameof(CanSend));
        OnPropertyChanged(nameof(CanChangePicture));
        OnPropertyChanged(nameof(IsBusy));
        Refresh();
    }

    private static string Mb(long bytes) => (bytes / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture);
}

/// <summary>A game on the Artwork page: its picture on this PC, if any, and what this PC has of its artwork.</summary>
public sealed class ArtworkRow(string discId, string title, string? artPath, string has, string? tip) : ObservableObject
{
    private string? _artPath = artPath;
    private string _has = has;
    private string? _tip = tip;

    public string DiscId { get; } = discId;

    public string Title { get; } = title;

    public string? ArtPath
    {
        get => _artPath;
        private set => SetField(ref _artPath, value);
    }

    /// <summary>The On this PC column: how many pictures, or why there is none (<see cref="ArtworkTexts.Cell"/>).</summary>
    public string Has
    {
        get => _has;
        private set => SetField(ref _has, value);
    }

    /// <summary>Which pictures there are, and which weren't found; null while there is nothing to say.</summary>
    public string? Tip
    {
        get => _tip;
        private set => SetField(ref _tip, value);
    }

    /// <summary>What this PC has now, read again in place, so the row stays picked.</summary>
    public void Update(ArtworkRow now)
    {
        ArgumentNullException.ThrowIfNull(now);
        ArtPath = now.ArtPath;
        Has = now.Has;
        Tip = now.Tip;
    }

    /// <summary>The picture is another one, also under the name the last one had: the list reads it again.</summary>
    public void PictureIsNew() => OnPropertyChanged(nameof(ArtPath));

    /// <summary>What a screen reader says for the row.</summary>
    public override string ToString() => Title;
}
