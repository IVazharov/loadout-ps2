using System.IO;
using System.Windows.Input;
using Loadout.Artwork;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Drives;
using Loadout.Images;

namespace Loadout.App;

/// <summary>
/// The Artwork page's pictures of the person's own: Change picture… and a picture dropped on a game open the window (<see cref="OwnPictureViewModel"/>),
/// which keeps the picture on this PC; the page then sends that one to the PS2, or copies it to the drive, that it lists the games of. And the
/// question before a send that replaces what is there.
/// </summary>
public sealed partial class ArtworkViewModel
{
    private AsyncRelayCommand? _changePicture;

    /// <summary>Shows the window for a picture until it is closed.</summary>
    public Action<OwnPictureViewModel>? ShowPicture { get; set; }

    /// <summary>Asks for a picture file on this PC; null when none was chosen.</summary>
    public Func<string?> AskPicture { get; set; } = () => null;

    /// <summary>Asks before pictures on the PS2 or a drive are replaced; without it none are.</summary>
    public Func<Question, bool> Confirm { get; init; } = _ => false;

    /// <summary>Whether a drive is plugged in still, the same one under its letter.</summary>
    public Func<DriveTarget, bool> IsThere { get; init; } = _ => true;

    /// <summary>
    /// Whether OPL on that PS2 is known to show no artwork, as its Cover Art is off. Asked after a send; true once for each read of its settings, as
    /// they may be others since.
    /// </summary>
    public Func<ListedPs2?, bool> CoverArtIsOff { get; set; } = _ => false;

    /// <summary>A game's picture on this PC is another one now, or the drive listed has it: the other pages that show its cover look again.</summary>
    public event EventHandler<DiscId>? PictureChanged;

    public ICommand ChangePictureCommand => _changePicture ??= new AsyncRelayCommand(() => ChangePictureAsync(_picked.Length == 1 ? _picked[0] : null, null));

    /// <summary>On for exactly one game selected, while nothing runs.</summary>
    public bool CanChangePicture => IsIdle && _picked.Length == 1;

    public string ChangePictureTip => _picked.Length == 1 ? OwnPictureTexts.ChangeTip : OwnPictureTexts.ChangeTipOff;

    /// <summary>What the replace tick does.</summary>
    public string ReplaceTip =>
        "What " + (_drive() is { } drive ? drive.Letter : "the PS2") + " has already is replaced only when this is ticked, and Loadout asks first. "
        + "Each new file is whole there before the old one goes. Your own pictures go there without it.";

    /// <summary>
    /// Files dropped on the page, on <paramref name="row"/> or on no game: one picture opens the window with it for that game. Anything else is told
    /// from what to do instead.
    /// </summary>
    public async Task DropAsync(IReadOnlyList<string>? paths, ArtworkRow? row)
    {
        if (!IsIdle)
        {
            return;
        }

        if (paths is not { Count: > 0 })
        {
            Status = PageStatus.Warn("The picture isn't in a folder on this PC", "Save it in one first, then drop it on its game.");
        }
        else if (paths.Any(path => DiscScanner.IsGameImage(path) || Directory.Exists(path)))
        {
            Status = PageStatus.Warn(OwnPictureTexts.NotAPicture, OwnPictureTexts.ToInstall);
        }
        else if (paths.Count > 1)
        {
            Status = PageStatus.Warn(OwnPictureTexts.OneAtATime);
        }
        else if (row is null)
        {
            Status = PageStatus.Warn(OwnPictureTexts.OnAGame);
        }
        else
        {
            await ChangePictureAsync(row, paths[0]);
        }
    }

    /// <summary>Opens the window for a game, with a picture in it where <paramref name="file"/> is one, and sends what was chosen there.</summary>
    public async Task ChangePictureAsync(ArtworkRow? row, string? file)
    {
        if (!IsIdle || ShowPicture is null || row is null || AllTargets().FirstOrDefault(each => each.DiscId.Canonical == row.DiscId) is not { DiscId: var disc } game)
        {
            return;
        }

        // Where the games listed now are: the picture goes there, whatever is picked by the time the window closes, as a stick pulled out unpicks itself.
        var (drive, ps2, host, to) = (_drive(), _ps2(), _hostFor().Trim(), TargetKey);
        var model = new OwnPictureViewModel(game, Pictures(drive is null ? ps2 : null), AskPicture);
        if (file is not null)
        {
            _ = model.ReadAsync(file);
        }

        // Nobody waits for the look: it ends with the window.
        using var open = new CancellationTokenSource();
        var look = model.LookAsync(drive is null ? "the PS2" : InstallTarget.NameOf(drive), kinds => LookThereAsync(game, kinds, drive, host, ps2, open.Token));
        ShowPicture(model);
        await model.Ended;
        await open.CancelAsync();
        await look;
        if (model.Done is null && !model.HasFound)
        {
            return;
        }

        // The same PS2, as its list tells of it now: Loadout itself may have moved OPL while the window was open.
        ps2 = ps2 is not null && _ps2() is { } now && ps2.Other(now) is null ? now : ps2;

        // Every other PS2 and drive is without it until the next send, and this one where it can't be sent now.
        var hadAll = _sent.Contains(to);
        _sent.Clear();
        PictureIsNew(disc);
        var isThere = model.Done is not { } done || (drive is null ? await SendOneAsync(game, done, host, ps2) : await CopyOneAsync(game, done, drive));
        if (isThere && hadAll)
        {
            _sent.Add(to);
            OnPropertyChanged(nameof(SendIsPrimary));
        }

        if (model.Done is null)
        {
            return;
        }

        if (isThere && drive is not null)
        {
            // Installed Games shows the drive's own file.
            PictureChanged?.Invoke(this, disc);
        }

        _log.Add(Status.LogLine);
    }

    // Copies the pictures of these kinds that the PS2 or drive has for the game to this PC, for the window. False where it couldn't look at all of them:
    // the PS2 is off or another one, and it isn't waited for while another page uses it.
    private async Task<bool> LookThereAsync(ArtworkGame game, IReadOnlyList<OplArtKind> kinds, DriveTarget? drive, string host, ListedPs2? ps2, CancellationToken ended)
    {
        string? why;
        try
        {
            if (drive is not null ? DriveHeld?.Invoke(drive) is not null || !IsThere(drive) : host.Length == 0 || _turn.Holder is not null)
            {
                return false;
            }

            if (drive is not null)
            {
                why = await Task.Run(() => DriveArtwork.ReadKinds(drive, game.DiscId, kinds, _cache), ended);
            }
            else
            {
                using (await _turn.TakeAsync(BayUse.Artwork, ended))
                {
                    why = await BayArtwork.ReadKindsAsync(host, game.DiscId, kinds, _cache, ps2: ps2, cancellationToken: ended);
                }
            }
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex) when (ex is LoadoutBayException or IOException or UnauthorizedAccessException)
        {
            why = ex.Message;
        }

        if (why is not null)
        {
            _log.Add("The artwork that " + (drive is null ? "the PS2" : InstallTarget.NameOf(drive)) + " has for " + game.Title + " wasn't read. " + why);
        }

        return why is null;
    }

    // The list here, and the other pages, show the picture kept a moment ago, or the downloaded one again.
    private void PictureIsNew(DiscId disc)
    {
        Refresh();
        Games.FirstOrDefault(row => row.DiscId == disc.Canonical)?.PictureIsNew();
        PictureChanged?.Invoke(this, disc);
    }

    // The one picture to the PS2, or with one taken away what goes in its place: nothing else of the game's is sent. True once the PS2 has it so.
    private async Task<bool> SendOneAsync(ArtworkGame game, OwnPictureDone done, string host, ListedPs2? ps2)
    {
        var downloaded = done.TookAway && Pictures(ps2).TryGet(game.DiscId, done.Kind) is not null;
        if (host.Length == 0)
        {
            Status = Missed(PictureMiss.Else, PageStatus.NoAddress.Detail) with { Link = PageStatus.NoAddress.Link };
            return false;
        }

        using var work = Begin("the PS2");
        Status = PageStatus.Busy(OwnPictureTexts.Working(done.Kind, done.TookAway, null), game.Title);
        var sending = false;
        try
        {
            ArtworkSendResult result;
            using (await _turn.TakeAsync(BayUse.Artwork, Waiting(), work.Token))
            {
                sending = true;
                result = await BayArtwork.SendAsync(host, [game], _cache, replaceExisting: !done.TookAway, ps2: ps2, only: done.Kind, cancellationToken: work.Token);
            }

            var isThere = Ended(game, done, downloaded, result, null, Missed);
            Status = isThere && !done.TookAway && CoverArtIsOff(ps2) ? Status with { Detail = OwnPictureTexts.CoverArtOff } : Status;
            return isThere;
        }
        catch (OperationCanceledException)
        {
            Status = Missed(PictureMiss.Cancelled, string.Empty);
        }
        catch (OtherPs2Exception ex)
        {
            sending = false;
            Status = _otherPs2 = Missed(ex.Told ? PictureMiss.OtherPs2 : PictureMiss.MaybeOtherPs2, ex.Headline);
        }
        catch (LoadoutBayException ex) when (ex.BusyWith == BayBusyWith.OplElsewhere)
        {
            sending = false;
            Status = Missed(PictureMiss.OplElsewhere, string.Empty);
        }
        catch (LoadoutBayException ex)
        {
            var isDrivers = ex.Status is BayWire.StatusIo or BayWire.StatusNoAddress;
            Status = (ex.Unreachable || (ex.TimedOut && !ex.OnButSilent) ? Missed(PictureMiss.NoAnswer, string.Empty)
                : Missed(PictureMiss.Else, isDrivers ? NotToldWhy(done, copies: false, ex.Message) : PageStatus.BayReason(ex))) with { LogPath = ex.LogNote };
        }
        finally
        {
            End();
            if (sending)
            {
                SentToPs2?.Invoke(this, EventArgs.Empty);
            }
        }

        return false;

        PageStatus Missed(PictureMiss miss, string message, long bytes = 0) => NotThere(done, downloaded, miss, null, "Send to PS2", host, bytes, message);
    }

    // The same for a drive.
    private async Task<bool> CopyOneAsync(ArtworkGame game, OwnPictureDone done, DriveTarget drive)
    {
        var where = InstallTarget.NameOf(drive);
        var downloaded = done.TookAway && _cache.TryGet(game.DiscId, done.Kind) is not null;
        if (DriveHeld?.Invoke(drive) is { } held)
        {
            Status = Missed(PictureMiss.Else, OwnPictureTexts.Held(held, done.TookAway ? null : where));
            return false;
        }

        // Pulled out while the window was open: what has its letter now may be another one.
        if (!IsThere(drive))
        {
            Status = Missed(PictureMiss.Gone, string.Empty);
            return false;
        }

        using var work = Begin(where, drive.Root);
        Status = PageStatus.Busy(OwnPictureTexts.Working(done.Kind, done.TookAway, where), game.Title);
        try
        {
            var result = await Task.Run(() => DriveArtwork.Copy(drive, [game], _cache, !done.TookAway, null, work.Token, done.Kind), work.Token);
            var isThere = Ended(game, done, downloaded, result, where, Missed);
            Status = isThere && _drive()?.Key == drive.Key ? Status with { Eject = drive } : Status;
            return isThere;
        }
        catch (OperationCanceledException)
        {
            Status = Missed(PictureMiss.Cancelled, string.Empty);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = OwnPictureTexts.IsFull(ex) ? Missed(PictureMiss.NoRoom, string.Empty) : Missed(PictureMiss.Else, NotToldWhy(done, copies: true, ex.Message));
        }
        finally
        {
            End();
        }

        return false;

        PageStatus Missed(PictureMiss miss, string message, long bytes = 0) =>
            NotThere(done, downloaded, miss, where, "Copy to " + drive.Letter, string.Empty, bytes, message);
    }

    // What the PS2's driver or Windows says of a file goes to Logs; this is the reason the news gives instead.
    private string NotToldWhy(OwnPictureDone done, bool copies, string words)
    {
        _log.Add(OwnPictureTexts.ForLogs(done.Kind, done.TookAway, copies, words));
        return done.TookAway ? string.Empty : OwnPictureTexts.NotWritten;
    }

    // The news of what was sent or copied, or why it wasn't.
    private bool Ended(ArtworkGame game, OwnPictureDone done, bool downloaded, ArtworkSendResult result, string? drive, Func<PictureMiss, string, long, PageStatus> missed)
    {
        foreach (var failure in result.Failed)
        {
            _log.Add(failure.File.RemoteName + " was not written. " + failure.Reason);
        }

        foreach (var stays in result.NotTakenAway)
        {
            _log.Add(stays);
        }

        if (result.Failed is [var first, ..])
        {
            Status = missed(
                first.NoRoom ? PictureMiss.NoRoom : first.StaysFirst is null ? PictureMiss.Else : PictureMiss.NotCopiedFirst,
                first.StaysFirst ?? (done.TookAway ? string.Empty : OwnPictureTexts.NotWritten),
                first.File.Cached.Content.Length);
            Status = first.NoRoom && drive is null ? (Status with { Link = Loadout.Cards.CardTexts.OpenMemoryCards }).WithWay(WayFor(result)) : Status;
            return false;
        }

        if (result.NotTakenAway.Count > 0)
        {
            Status = missed(PictureMiss.Else, string.Empty, 0);
            return false;
        }

        // Another program had the picture open just then: it is kept, and the next send takes it.
        if (!done.TookAway && result.Sent.Count == 0)
        {
            Status = missed(PictureMiss.Else, "Another program had it open.", 0);
            return false;
        }

        var (headline, detail) = done.TookAway
            ? OwnPictureTexts.TakenAway(done.Kind, game.Title, downloaded, result.Plan.ThereStill.Any(there => there.Kind == done.Kind) ? drive ?? "the PS2" : null)
            : OwnPictureTexts.Sent(done.Kind, game.Title, drive);
        Status = PageStatus.Ok(headline, detail);
        return true;
    }

    private static PageStatus NotThere(OwnPictureDone done, bool downloaded, PictureMiss miss, string? drive, string send, string host, long bytes, string message)
    {
        var (headline, detail) = done.TookAway
            ? OwnPictureTexts.TakenAwayHereOnly(done.Kind, downloaded, miss, drive, send, host, bytes, message)
            : OwnPictureTexts.Missed(done.Kind, miss, drive, send, host, bytes, message);
        return PageStatus.Warn(headline, detail);
    }

    // Loadout Bay's turn for a connection: while another page uses it, Cancel stops the wait, and the status says so once it has lasted about a
    // second (TurnWait).
    private TurnWait Waiting()
    {
        PageStatus? shown = null;
        return new TurnWait(null, holder =>
        {
            shown ??= Status;
            Status = holder is { } other ? PageStatus.WaitingFor(other, BayUse.Artwork) : shown;
        });
    }

    // Whether what a send with the tick replaces may go: asked only where it replaces any.
    private bool MayReplace(int count, string? drive)
    {
        if (count == 0)
        {
            return true;
        }

        var (title, body, confirm) = OwnPictureTexts.Replace(count, drive);
        return Confirm(new Question(title, body, confirm, "Cancel", QuestionKind.Warn, Destructive: true) { Over = drive is null ? Ps2Name() : null });
    }
}
