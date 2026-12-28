using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Setup;

namespace Loadout.App;

/// <summary>
/// Several PS2s: every page shows the one picked, and there is one way from one to another (<see cref="MoveToAsync"/>). What was read of the PS2
/// before goes first, then Loadout connects, so no list, job or question of one ever stands under the other's name or reaches it.
/// </summary>
public sealed partial class MainViewModel
{
    // How long a pick waits for the PS2 before without a word.
    private static readonly TimeSpan Moment = TimeSpan.FromMilliseconds(500);

    // The ways to another PS2 under way, each from when Loadout begins to leave the one before until its pages are cleared; and what the pages were told.
    private int _leaves;
    private bool _toldLeaves;

    // Installed Games' Connect waits for the changes on PS2 Setup to be saved, and uses Loadout Bay for nothing meanwhile.
    private bool _connectWaits;

    // Those changes are saved, by a yes of the person's, before Loadout leaves the PS2 they are for.
    private bool _savesFirst;

    // A pick is on its way: the PS2 it goes to, and the one picked meanwhile, which it goes to instead.
    private bool _picking;
    private string? _goesTo;
    private string? _wanted;
    private bool _asTarget;

    // The PS2 picked last and its name, as the pages say it.
    private (string? Key, string? Name) _named;

    // The PS2 whose pages were just cleared for it, while Installed Games connects to it; and what the pages without a read say of the way there.
    private string? _arrivesAt;
    private (string Headline, string Detail)? _going;

    // The questions open now, whichever page asks: what they ask is about the PS2 picked.
    private int _asking;
    private bool _whyMayChange;

    /// <summary>The PS2s Loadout has connected to, and the one picked.</summary>
    public Ps2sViewModel Ps2s { get; private set; }

    /// <summary>
    /// <see cref="Ps2sViewModel.News"/> at the foot of the rail, null for none: also where the page's GAMES ON has them in the row of the PS2 picked,
    /// so that they stand once.
    /// </summary>
    public string? RailNews => HasPicker(SelectedPage) && Target.Drive is null && Ps2s.Picked is not null ? null : Ps2s.News;

    public bool HasRailNews => RailNews is not null;

    // Installed Games, Install and Artwork have GAMES ON.
    private bool HasPicker(NavPage page) => ReferenceEquals(page, Pages[0]) || ReferenceEquals(page, Pages[1]) || ReferenceEquals(page, Pages[3]);

    private void RailNewsChanged()
    {
        OnPropertyChanged(nameof(RailNews));
        OnPropertyChanged(nameof(HasRailNews));
    }

    /// <summary>True from a pick until the PS2 it went to is connected, or can't be.</summary>
    internal bool IsPicking => _picking;

    /// <summary>
    /// True from a pick of another PS2, or a Connect's way to one, until the pages are cleared for it, or Loadout stays. Whatever changes a PS2 waits until
    /// then, on every page, as what is pressed for the one just picked would go to the one before; so does a Connect. The wait can be half a minute, where
    /// the one before was switched off as it was read.
    /// </summary>
    internal bool LeavesPs2 => _leaves > 0 || _wanted is not null;

    // Each page's buttons and its line about it follow.
    private void LeavesMayChange()
    {
        if (_toldLeaves == LeavesPs2)
        {
            return;
        }

        _toldLeaves = LeavesPs2;
        Installed.LeavesChanged();
        Install.TargetHeldChanged();
        Backup.LeavesChanged();
        Artwork.LeavesChanged();
        BayBusyMayChange(null);
    }

    /// <summary>
    /// What a page that shows nothing of a PS2 says in place of "press Connect", from "Going to Bedroom…" on until Installed Games' Connect to that one ended:
    /// nothing is to be pressed then. Null else.
    /// </summary>
    internal (string Headline, string Detail)? Going => _going;

    private void GoingMayChange()
    {
        (string, string)? now = Ps2s.IsGoing ? (Ps2s.News!, Ps2Texts.GoesToAnother.Detail) : _arrivesAt is { } name ? (Ps2Texts.Connecting(name), Ps2Texts.GoesToAnother.Detail) : null;
        if (now != _going)
        {
            _going = now;
            Installed.GoingChanged();
            Artwork.Refresh();
            BayBusyMayChange(null);
        }
    }

    /// <summary>
    /// Why no other PS2 can be picked now, "Once the install on Living room is done": something runs on the one picked, waits for it or asks about
    /// it. Null when one can. The automatic backup of its saves doesn't count: it stops, and goes on at that PS2's next Connect. Nor does a Connect that only
    /// reads: the last pick counts.
    /// </summary>
    public string? WhyNoOtherPs2() => _asking > 0 || System.Windows.Interop.ComponentDispatcher.IsThreadModal ? Ps2Texts.OnceAnswered : WhileItWorks();

    // The same for the PS2's address in Settings, which a question alone doesn't hold.
    private string? WhileItWorks()
    {
        if (InstallsOnPs2() || Install.WaitsForPs2)
        {
            return Ps2Texts.OnceInstalled(Ps2s.Name);
        }

        // None installs while its disc is out to be cleaned, for as long as that takes: that page has the Stop.
        if (Backup.InstallsNextOnPs2)
        {
            return Ps2Texts.OnceDiscInstalled;
        }

        var doing = Installed.Changing ?? (Installed.IsPuttingBay || (!Installed.IsFree && !Installed.IsConnectRunning) ? "reading from the PS2" : null)
            ?? Doing(JobKind.FilesJob) ?? Doing(JobKind.CardJob)
            ?? (Artwork is { IsBusy: true, SendingTo: not null, SendingRoot: null } ? Doing(JobKind.Artwork) : null)
            ?? (Apps.ChangesPs2 ? Doing(JobKind.Apps) ?? "with the Apps page" : null)
            ?? (Setup.ChangesPs2 ? Setup.IsSaving ? Doing(JobKind.Setup) : "with PS2 Setup" : null)
            ?? (_putRights.Answering || _putRights.PuttingBack is not null ? Doing(JobKind.PutRight) : null);
        return doing is null ? null : Ps2Texts.OnceDone(doing);
    }

    private string? Doing(JobKind kind) => Runs(kind)?.What;

    // A page's question, which no pick goes through behind: one that was pressed before it is dropped, and the window lets no other be pressed.
    private Func<TQuestion, TAnswer> Asking<TQuestion, TAnswer>(Func<TQuestion, TAnswer> ask) => question =>
    {
        _asking++;
        try
        {
            return ask(question);
        }
        finally
        {
            _asking--;
            WhyMayChange();
        }
    };

    // A question or a window of Windows' own, such as the one Add files… opens, was the last one open: what ended behind it is seen now.
    private void OnWindowClosed(object? sender, EventArgs e) => WhyMayChange();

    // Something that keeps another PS2 from being picked may have begun or ended: the lists that say so follow, once for all that changed by then.
    // Behind a question nobody sees them, and they say afterwards what holds then. The address in Settings and Find the PS2 wait for it with one PS2 too.
    private void WhyMayChange()
    {
        if (_whyMayChange || Ps2s is null)
        {
            return;
        }

        _whyMayChange = true;
        _later(() =>
        {
            _whyMayChange = false;
            if (_asking == 0 && !System.Windows.Interop.ComponentDispatcher.IsThreadModal)
            {
                Ps2s.WhyChanged();
                if (WhileItWorks() != Settings.AddressStays)
                {
                    Settings.AddressMayStay();
                    Installed.FindMayChange();
                    Apps.FindMayChange();
                    Setup.FindMayChange();
                }
            }
        });
    }

    /// <summary>
    /// Picks another PS2, as in GAMES ON (<paramref name="asTarget"/>: it is the target then, in place of a drive), on the rail and in Settings: its pages are cleared and Loadout connects to it. Picked while the Connect
    /// to one before it still reads, the last pick counts. Nothing for the one picked already, nor while something runs there
    /// (<see cref="WhyNoOtherPs2"/>).
    /// </summary>
    public async Task PickPs2Async(string key, bool asTarget = false)
    {
        if (Ps2s.Listed.All(ps2 => ps2.Key != key))
        {
            return;
        }

        if (_picking)
        {
            // Compared with where it goes, not with where it still is: the first one picked again before it was left counts too.
            if (_goesTo is not null && key != (_wanted ?? _goesTo) && WhyNoOtherPs2() is null)
            {
                (_wanted, _asTarget) = (key, asTarget);
                LeavesMayChange();
                Installed.StopReading();
            }

            return;
        }

        if (key == Ps2s.PickedKey || WhyNoOtherPs2() is not null)
        {
            return;
        }

        (_picking, _asTarget) = (true, asTarget);
        Ps2s.StayedWasRead();
        try
        {
            for (_wanted = key; _wanted is { } next;)
            {
                (_wanted, _goesTo) = (null, next);

                // The one still picked wasn't left yet: a Connect reads again what the pick before had stopped.
                if (next != Ps2s.PickedKey && (Ps2s.Of(next) is not { } to || !await MoveToAsync(to.Host, to.Key)))
                {
                    continue;
                }

                LeavesMayChange();
                await Installed.ConnectPickedAsync();
            }
        }
        finally
        {
            (_picking, _asTarget, _goesTo, _wanted, _arrivesAt) = (false, false, null, null, null);
            LeavesMayChange();
            GoingMayChange();
        }
    }

    /// <summary>
    /// The one way from one PS2 to another. The changes on PS2 Setup that aren't saved are asked about first; what still reads of the PS2 before is
    /// stopped and waited for, until Loadout Bay's turn is had and nothing of it is on its way; then every page is cleared at once, and the address
    /// and the PS2 picked are the new ones. False where the person stays, picked yet another meanwhile, or a question or a job came first: then nothing
    /// changed. The caller connects.
    /// </summary>
    /// <param name="fromConnect">Installed Games' own Connect, which found this PS2, goes there: it isn't waited for.</param>
    /// <param name="connects">Whether the caller connects then; else each page says that this one isn't connected.</param>
    private async Task<bool> MoveToAsync(string host, string? key, bool fromConnect = false, bool connects = true)
    {
        _leaves++;
        _connectWaits |= fromConnect;
        LeavesMayChange();
        var (moved, says) = (false, false);
        var over = new TaskCompletionSource();
        var to = Ps2s.Of(key)?.Called ?? "the PS2 at " + host;
        try
        {
            while (true)
            {
                if (!await LeavesChangesAsync(to, fromConnect))
                {
                    return false;
                }

                if (!says)
                {
                    says = true;
                    _ = SayGoingAsync(to, key, over.Task);
                }

                await StopReadingAsync(fromConnect);
                if (Stays(fromConnect))
                {
                    return false;
                }

                if (Setup.HasUnsavedEdits)
                {
                    continue;
                }

                using (await BayTurn.TakeAsync(BayUse.InstalledGames, CancellationToken.None))
                {
                    // What those reads still had to tell the window comes before it.
                    var told = new TaskCompletionSource();
                    _later(told.SetResult);
                    await told.Task;

                    // Looked at once more, and from here on nothing is waited for: a question may have opened, or changes been typed, since the last time.
                    if (Stays(fromConnect))
                    {
                        return false;
                    }

                    if (!Setup.HasUnsavedEdits)
                    {
                        Ps2s.GoTo(host, key);
                        Setup.Files.ConnectedTo(ListedPs2.WithoutOpl(host, key));
                        ClearPs2(host);
                        moved = true;
                        return true;
                    }
                }
            }
        }
        finally
        {
            over.SetResult();
            Ps2s.WayIsOver();
            _arrivesAt = moved && connects ? to : null;
            GoingMayChange();
            _leaves--;
            _connectWaits &= !fromConnect;
            if (!moved)
            {
                Setup.StopFilesReading(stop: false);
            }

            LeavesMayChange();
        }
    }

    // "Going to Bedroom…", where the way there takes longer than a moment.
    private async Task SayGoingAsync(string to, string? key, Task over)
    {
        if (await Task.WhenAny(Task.Delay(Moment), over) != over && !over.IsCompleted)
        {
            Ps2s.SayGoing(to, key);
            GoingMayChange();
        }
    }

    // Whether Loadout goes no further on its way to another PS2: yet another was picked, or a question or a job came first, which one line says; after a
    // Connect its own status does.
    private bool Stays(bool fromConnect)
    {
        if (_wanted is not null)
        {
            return true;
        }

        if (WhyNoOtherPs2() is not { } why)
        {
            return false;
        }

        if (!fromConnect)
        {
            var name = Ps2s.Name ?? "the PS2 at " + Settings.Host;
            Ps2s.SayStayed(Ps2Texts.StillOn(name));
            _log.Add("Loadout stayed with " + name + (why == Ps2Texts.OnceAnswered ? ", as a question came first." : ", as it was at work there."));
        }

        return true;
    }

    // Whatever only reads the PS2 stops, and is waited for: a Connect of any page with what follows it, the looks after one, and the automatic backup.
    private async Task StopReadingAsync(bool fromConnect)
    {
        _ = _filesPutRights.LookAsync(Settings.Host, null);
        _ = _oplLook.LookAsync(Settings.Host, null);
        Setup.StopFilesReading(stop: true);
        while (true)
        {
            if (!fromConnect)
            {
                Installed.StopReading();
            }

            Apps.StopReading();
            Setup.StopReading();
            _autoBackups.Leave();
            if ((fromConnect || (Installed.IsFree && !Installed.IsConnectRunning && !_checkingCutShort)) && Apps.IsIdle && Setup.IsIdle && !_autoBackups.IsWorking)
            {
                return;
            }

            if (_wanted is not null || WhyNoOtherPs2() is not null)
            {
                return;
            }

            await Task.Delay(20);
        }
    }

    // PS2 Setup's changes that aren't saved, before anything else: saved, dropped, or the person stays, which is the default.
    private async Task<bool> LeavesChangesAsync(string to, bool fromConnect)
    {
        if (!Setup.HasUnsavedEdits)
        {
            return true;
        }

        var name = Ps2s.NameOf(Setup.MadeFor?.ConsoleKey) ?? "the PS2 at " + (Setup.MadeFor?.Host ?? Settings.Host);
        var answer = _answer(new Question(
            Ps2Texts.UnsavedTitle(name), Ps2Texts.UnsavedBody(to), Ps2Texts.SaveChanges, Ps2Texts.Stay, QuestionKind.Warn, CancelIsDefault: true) { Alternate = Ps2Texts.DropThem });
        if (answer is null)
        {
            return false;
        }

        if (answer.Alternate)
        {
            Setup.DropEdits();
            return true;
        }

        await StopReadingAsync(fromConnect);
        _savesFirst = true;
        try
        {
            if (await Setup.SaveEditsAsync())
            {
                return true;
            }
        }
        finally
        {
            _savesFirst = false;
        }

        // What kept them from being saved is said there.
        SelectedPage = Pages.First(page => ReferenceEquals(page.Content, Setup));
        return false;
    }

    // The PS2 picked is called something else, or by nothing: the pages that say its name follow. Not as another one is picked, whose pages are
    // cleared, or as an address is typed, while the pages still show the one before.
    private void ShowName()
    {
        var (key, name) = (Ps2s.PickedKey, Ps2s.Name);
        if (key is not null && key == _named.Key && name != _named.Name)
        {
            var was = _named.Name;
            _named = (key, name);
            NameShows(was);
        }

        _named = key is null ? _named : (key, name);
    }

    private void NameShows(string? was)
    {
        Installed.ShowName(was);
        Apps.ShowName(was);
        Setup.ShowName(was);
    }

    // Another address is set, by a person or as the one before is back: what a page said of the PS2 that answered at the one left goes.
    private void AddressLeft(string was)
    {
        Installed.AddressLeft(was);
        Install.Ps2Answers();
        Artwork.Ps2Answers();
        Apps.AddressLeft(was);
        Setup.AddressLeft(was);
    }

    // Every page of the PS2 before, at once: its games, marks, room, apps, settings, cards and files. What is on this PC stays, the queue too.
    private void ClearPs2(string host)
    {
        Installed.ClearPs2();
        Install.ClearPs2();
        Apps.ClearPs2();
        Setup.ClearPs2();
        ShowCardActivity(null);
        _ = _filesPutRights.LookAsync(host, null);
        Artwork.ClearPs2();
        if (_selected.Content is BackupViewModel backup)
        {
            backup.RefreshList();
        }

        if (Target.Drive is null)
        {
            foreach (var page in new IFindsGames[] { Installed, Install, Artwork })
            {
                page.Find.Clear();
            }
        }

        if (_asTarget)
        {
            Target.GoToPs2();
        }
        else
        {
            Target.ShowAgain();
        }
    }

    // The PS2 picked is forgotten: Loadout goes to the other one, and doesn't connect.
    private async Task<bool> LeaveForgottenAsync(KnownPs2 other)
    {
        if (_picking || WhyNoOtherPs2() is not null)
        {
            return false;
        }

        _picking = true;
        try
        {
            return await MoveToAsync(other.Host, other.Key, connects: false);
        }
        finally
        {
            _picking = false;
        }
    }

    // A change on a PS2 that was cut short, which a Connect to it puts right: on its memory cards, its files or its settings files.
    private bool HasOpenChange(KnownPs2 ps2)
    {
        try
        {
            return _cardJobs.OpenForConsole(ps2.Key).Count > 0 || _filesRecords.AnyOpenOn(ps2.Key)
                || _setupCopies.Pending(ps2.Host, ps2.Key).Any(note => string.Equals(note.ConsoleKey, ps2.Key, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or System.IO.IOException)
        {
            return false;
        }
    }

    // What the PS2s that Find the PS2 found are called, one short connection more to each; nothing where Loadout Bay is busy.
    private async Task<IReadOnlyList<string?>> NamesOfAsync(IReadOnlyList<FoundBay> found, CancellationToken stop)
    {
        if (!Ps2s.Several || BayTurn.Holder is not (null or BayUse.AutoBackup))
        {
            return [.. found.Select(_ => (string?)null)];
        }

        return [.. (await Ps2Search.AskAsync(BayTurn, found, Ps2Search.AskTime, stop)).Select(Ps2s.NameOfFound)];
    }

    // GAMES ON's lines for the PS2s: as ever for one alone; from two on each by its name, in the order Loadout met them, and first the one at an
    // address typed since, which no Connect has reached yet.
    private IReadOnlyList<TargetChoice> Ps2Choices()
    {
        if (!Ps2s.Several)
        {
            return [new TargetChoice(null, Settings.Host)];
        }

        var (why, now) = (WhyNoOtherPs2(), TimeProvider.System.GetUtcNow());
        IEnumerable<TargetChoice> all = Ps2s.Listed.Select(ps2 =>
            ps2.Key == Ps2s.PickedKey ? TargetChoice.Picked(ps2.Called, Settings.Host, Ps2s.News) : TargetChoice.Other(ps2, why, now));
        return Ps2s.Picked is null ? [new TargetChoice(null, Settings.Host), .. all] : [.. all];
    }

    // A page's Connect reached the PS2 with this key: true where the page goes on with it, as it is the one picked, or the one meant, and no page
    // shows another. Else Installed Games' Connect asks, clears the pages and connects (Meet), and nothing of it is shown until then.
    private bool GoesOn(string host, string? key)
    {
        if (Ps2s.Meets(key) != Ps2Meeting.GoOn || ShowsAnother(key))
        {
            return false;
        }

        var was = _named;
        Ps2s.Arrived(host, key);
        if (Ps2s is { Several: true, PickedKey: { } now } && was.Key != now)
        {
            // A page that showed nothing yet, and so wasn't cleared, still says that the one before isn't connected.
            NameShows(was.Name);
        }

        Install.Ps2Answers();
        Artwork.Ps2Answers();
        return true;
    }

    // Whether a page shows something of another PS2 than the one with this key. One without a key can't be told from another.
    private bool ShowsAnother(string? key) =>
        !string.IsNullOrEmpty(key)
        && new[] { Installed.Listed, Installed.Reached, Apps.ListedOn, Setup.MadeFor }.Any(shown => shown?.ConsoleKey is { Length: > 0 } other && !string.Equals(other, key, StringComparison.OrdinalIgnoreCase));

    // The Apps page's or PS2 Setup's Connect met a PS2 that needs an answer first, or a search for the one picked: Installed Games' Connect has both.
    private async Task ConnectForAsync(Action<PageStatus> say)
    {
        await Installed.ConnectFromAsync();
        if (!Installed.IsConnected)
        {
            say(Installed.Status);
        }
    }

    // What Find the PS2 on the Apps page or PS2 Setup found, from two PS2s on: which one Loadout goes to is Installed Games' to ask. False where that is
    // asked by the address, as ever.
    private async Task<bool> FoundForAsync(BaySearchResult found, Action<PageStatus> say)
    {
        if (Ps2s is not { Several: true, PickedKey: not null } || !await Installed.ConnectFoundAsync(found))
        {
            return false;
        }

        if (!Installed.IsConnected)
        {
            say(Installed.Status);
        }

        return true;
    }

    // The PS2 the pages are for: the one Installed Games shows or reached, else the one picked, where there are several.
    private ListedPs2? InstallsGoTo() =>
        Installed.Reached ?? Installed.Listed ?? (Ps2s.Picked is { } picked ? ListedPs2.WithoutOpl(Settings.Host, picked.Key) : null);
}
