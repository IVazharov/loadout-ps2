using System.Net;
using Loadout.Bay;
using Loadout.Library;

namespace Loadout.App;

/// <summary>
/// Installed Games' part of several PS2s: what its Connect does with a PS2 that isn't the one picked, or that Loadout hasn't met, and how the
/// page is cleared as another is picked.
/// </summary>
public sealed partial class InstalledGamesViewModel
{
    // The Connect's read of the PS2, which a pick of another one stops; null while none can be stopped.
    private CancellationTokenSource? _reads;

    // The Connect a pick made: a PS2 that is off then is no failure of anybody's.
    private bool _connectPicked;

    // The changes typed for a PS2's games and not saved, by its key, while Loadout is at another one.
    private readonly Dictionary<string, (HeldGameEdits? One, HeldSettingsChange? Several, HeldGameEdits? Typed)> _heldOf = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The PS2s Loadout knows, by which this page's Connect goes; MainViewModel sets it. Without them it takes whichever PS2 answers.</summary>
    internal Ps2sViewModel? Ps2s { get; set; }

    /// <summary>Whether a Connect goes on with the PS2 at an address with a key (<c>MainViewModel.GoesOn</c>).</summary>
    internal Func<string, string?, bool> GoesOn { get; set; } = (_, _) => true;

    /// <summary>The way to another PS2, its pages cleared, from this page's own Connect; false where the person stays.</summary>
    internal Func<string, string?, Task<bool>> MoveTo { get; set; } = (_, _) => Task.FromResult(false);

    /// <summary>Whether Loadout is on its way to another PS2 (<see cref="MainViewModel.LeavesPs2"/>): nothing more is begun on this one.</summary>
    internal Func<bool> LeavesPs2 { get; set; } = () => false;

    /// <summary>It began, or is over.</summary>
    internal void LeavesChanged()
    {
        Several.Waits = LeavesPs2();
        foreach (var name in new[] { nameof(CanConnect), nameof(CanFind), nameof(CanPutBay), nameof(CanRemove), nameof(CanGiveCards), nameof(CanShowSaves), nameof(CanSave) })
        {
            OnPropertyChanged(name);
        }
    }

    /// <summary>What the page says while it shows nothing and Loadout goes to another PS2 (<see cref="MainViewModel.Going"/>).</summary>
    internal Func<(string Headline, string Detail)?> Going { get; set; } = () => null;

    /// <summary>Loadout is on its way, is there, or stays: the page without a list says so.</summary>
    internal void GoingChanged()
    {
        if (Games.Count == 0 && Status.Kind == StatusKind.Idle && (Status == NotConnectedYet() || Status.Detail == Ps2Texts.GoesToAnother.Detail))
        {
            Status = NotConnected();
        }

        OnListChanged();
    }

    /// <inheritdoc cref="SettingsViewModel.WhyAddressStays"/>
    internal Func<string?> WhyAddressStays { get; set; } = () => null;

    /// <summary>What Find the PS2 does, or why it is off: it would set another address.</summary>
    public string FindTip => WhyAddressStays() ?? BaySearch.ButtonTip;

    internal void FindMayChange()
    {
        OnPropertyChanged(nameof(CanFind));
        OnPropertyChanged(nameof(FindTip));
    }

    /// <summary>
    /// Under GAMES ON while the list shown was read at another address than the one set, as one typed since: whose list it is, and that Connect goes to the
    /// other. Null for none, and for the PS2 picked, which only moved.
    /// </summary>
    public string? ListNote => Games.Count > 0 && _listed is { } list && _hostFor().Trim() is { Length: > 0 } host && !string.Equals(list.Host.Trim(), host, StringComparison.OrdinalIgnoreCase)
        && !(list.ConsoleKey is { Length: > 0 } key && string.Equals(key, Ps2s?.PickedKey, StringComparison.OrdinalIgnoreCase)) ? Ps2Texts.ListOf(Ps2s?.NameOf(list.ConsoleKey), list.Host.Trim(), host) : null;

    public bool HasListNote => ListNote is not null;

    internal void ListedAtMayChange()
    {
        OnPropertyChanged(nameof(ListNote));
        OnPropertyChanged(nameof(HasListNote));
    }

    /// <summary>
    /// Another address is set than <paramref name="was"/>, where another PS2 may have answered: what the page said of that one goes, in the status and under the
    /// game's details, whose settings are read again once the address is the list's.
    /// </summary>
    internal void AddressLeft(string was)
    {
        ListedAtMayChange();
        if (Ps2Texts.SaysWhoAnswers(_editStatus, was))
        {
            SetEditStatus("", failed: false);
        }

        if (_listed is { } list && string.Equals(list.Host.Trim(), _hostFor().Trim(), StringComparison.OrdinalIgnoreCase))
        {
            ReadSettingsAgain();
        }

        if (Status.Kind != StatusKind.Busy && Ps2Texts.SaysWhoAnswers(Status.LogLine, was))
        {
            Status = _connected && _connectSaid is { Kind: StatusKind.Ok } said ? said : NotConnected();
        }
    }

    /// <summary>A Connect to <paramref name="ps2"/> on another page went well: that nothing answered this one's Connect there, or not to the end, is over.</summary>
    internal void ConnectionIsBack(ListedPs2 ps2)
    {
        if (!string.Equals(ps2.Host.Trim(), _hostFor().Trim(), StringComparison.OrdinalIgnoreCase) || (_listed is { } list && !ps2.MayBe(list)))
        {
            return;
        }

        Silent(null);
        Opened();
        if (Status.NotReached)
        {
            Status = _connected && _connectSaid is { Kind: StatusKind.Ok } said ? said
                : Games.Count == 0 ? NotConnected() : NotConnected() with { Detail = "The list is from before; Connect reads it again." };
        }
    }

    /// <summary>The PS2's name in this page's status; null for one PS2 alone.</summary>
    private string? Ps2Name => Ps2s?.Name;

    /// <summary>The Connect of a pick, whose pages are cleared already.</summary>
    internal Task ConnectPickedAsync() => CanConnect ? PickedAsync() : Task.CompletedTask;

    private async Task PickedAsync()
    {
        _connectPicked = true;
        try
        {
            await ConnectAsync(searchIfUnreachable: true);
        }
        finally
        {
            _connectPicked = false;
        }
    }

    /// <summary>A Connect pressed on the Apps page or PS2 Setup, which met another PS2: this page's Connect asks, and shows its own.</summary>
    internal Task ConnectFromAsync() => CanConnect ? ConnectAsync(searchIfUnreachable: true) : Task.CompletedTask;

    /// <summary>
    /// Find the PS2 on the Apps page or PS2 Setup found these, from two PS2s on: this page's Connect goes to the one picked, or asks. False where that
    /// is asked by the address, as ever.
    /// </summary>
    internal async Task<bool> ConnectFoundAsync(BaySearchResult found)
    {
        var done = false;
        if (CanFind)
        {
            await RunConnectAsync(async () => done = await GoesToFoundAsync(found));
        }

        return done;
    }

    // From two PS2s on what a search found is told by which PS2 it is, as after a Connect without an answer (OfferAsync). True where that was all there
    // is to do.
    private async Task<bool> GoesToFoundAsync(BaySearchResult found) =>
        Ps2s is { Several: true, PickedKey: not null } && found.Found.Count > 0
        && (await AskAsync(found.Found) is not { } asked || await OfferAsync(asked, _hostFor().Trim()));

    /// <summary>Another PS2 is picked: what only reads this one stops, a Connect among it, with what waits for Loadout Bay.</summary>
    internal void StopReading()
    {
        _reads?.Cancel();
        _searchRun?.Cancel();
        _startRun?.Cancel();
        _settingsWait?.Cancel();
        foreach (var wait in _turnWaits.ToArray())
        {
            wait.Cancel();
        }
    }

    /// <summary>
    /// Another PS2 is picked: the list goes at once, with all that is known of the PS2 it was of. What was typed there and not saved is kept for
    /// that PS2's next list.
    /// </summary>
    internal void ClearPs2()
    {
        var edits = UnsavedEdits()?.With(_held) ?? _held;
        var several = Several.IsDirty ? new HeldSettingsChange(_listed, [.. _selection.Select(game => game.PartitionName)], Several.Change) : _heldSeveral;
        HoldTyped();
        if (_listed?.ConsoleKey is { Length: > 0 } key)
        {
            if (edits is not null || several is not null || _typed is not null)
            {
                _heldOf[key] = (edits, several, _typed);
            }
            else
            {
                _heldOf.Remove(key);
            }
        }

        (_held, _heldSettings, _heldSeveral, _typed) = (null, null, null, null);
        SelectedGame = null;
        SetSelection([]);
        _held = null;
        _settingsRead++;
        ShowGames([]);
        (_listed, _oplMayBeElsewhere, _listNotRead, ReadInfo, _oplWaits) = (null, false, null, null, null);
        (BayVersion, BayRunsFrom, _silentAt) = (null, null, null);
        ShowPutBay(null);
        SetHeader(string.Empty);
        Status = NotConnected();
        SetConnected(false);
        OnPropertyChanged(nameof(CanRemove));
        OnPropertyChanged(nameof(RemoveTip));
        OnEditorChanged();
    }

    // The changes of the PS2 whose list was just read, typed before Loadout went to another.
    private void TakeHeld(ListedPs2 ps2)
    {
        if (ps2.ConsoleKey is { Length: > 0 } key && _heldOf.Remove(key, out var held))
        {
            (_held, _heldSeveral, _typed) = (_held ?? held.One, _heldSeveral ?? held.Several, _typed ?? held.Typed);
        }
    }

    // A PS2 answered that this Connect doesn't go on with by itself: nothing of it was shown, and nothing was sent to it.
    private async Task MeetAsync(ListedPs2 there, string version, bool searches)
    {
        if (ConnectedByItself || Ps2s!.WhyNot() is not null || LeavesPs2())
        {
            // Nor while something runs on the one picked, waits for it or asks about it, which began since this Connect did, or yet another is picked.
            NotConnectedAsYet(Ps2Texts.AnotherAtItsAddress(Ps2Name, there.Host, there.ConsoleKey));
            return;
        }

        switch (Ps2s.Meets(there.ConsoleKey))
        {
            case Ps2Meeting.GoOn:
                await GoToAsync(there.Host, there.ConsoleKey);
                break;
            case Ps2Meeting.Unmet:
                await AddAsync(there.Host, there.ConsoleKey!, picked: false);
                break;
            default:
                // The one picked may be at another address by now.
                var found = searches && !StartOptions.Current.Search.Off ? await SearchAsync(Ps2Texts.AnotherAnswers(Ps2Name, there.Host, there.ConsoleKey)) : new BaySearchResult([], false, string.Empty);
                if (found is null)
                {
                    // Cancelled: whether it is there isn't known.
                    NotConnectedAsYet(Ps2Texts.AnotherAtItsAddress(Ps2Name, there.Host, there.ConsoleKey));
                    return;
                }

                if (await AskAsync([.. found.Found.Where(bay => !BaySearch.IsAt(bay, there.Host))]) is not { } others)
                {
                    return;
                }

                await OfferAsync([new AnsweringPs2(new FoundBay(IPAddress.Parse(there.Host), version, 0, true), there.ConsoleKey), .. others], there.Host);
                break;
        }
    }

    // Which PS2 each one found is, by one short connection more to each, in this page's turn. Null when a pick of another PS2 stopped it.
    private async Task<IReadOnlyList<AnsweringPs2>?> AskAsync(IReadOnlyList<FoundBay> found)
    {
        if (found.Count == 0)
        {
            return [];
        }

        BeginWork(PageWork.Reads);
        using var reads = new CancellationTokenSource();
        _reads = reads;
        try
        {
            return await Ps2Search.AskAsync(_turn, found, Ps2Search.AskTime, reads.Token);
        }
        catch (OperationCanceledException) when (reads.IsCancellationRequested)
        {
            Status = Cancelled();
            return null;
        }
        finally
        {
            _reads = null;
            SetConnecting(false);
        }
    }

    // What the search for the PS2 picked found: that one is gone to unasked, another only by a yes. True where that was all there is to do; false
    // where a Loadout Bay didn't say which PS2 it runs on, which is asked about by its address, as ever, or where none was found.
    private async Task<bool> OfferAsync(IReadOnlyList<AnsweringPs2> found, string host)
    {
        var (kind, one) = Ps2Rule.Finds(Ps2s!.PickedKey!, found, Ps2s.Met);
        if (kind == Ps2FoundKind.Several)
        {
            one = Ps2s.OneOf(found);
            if (one is null)
            {
                NotConnectedAsYet(Ps2Texts.NotOnNetwork(Ps2Name));
                return true;
            }
        }

        var address = one?.Bay.Address.ToString() ?? string.Empty;
        switch (kind)
        {
            case Ps2FoundKind.Picked:
                if (address != host)
                {
                    _log.Add((Ps2Name ?? "The PS2") + " is at " + address + " now, not at " + host + ".");
                }

                Ps2s.GoTo(address, one!.Key);
                await ConnectAsync(searchIfUnreachable: false);
                return true;
            case Ps2FoundKind.Known when !Ps2s.UsesOther(one!):
                NotConnectedAsYet(Ps2Texts.NotOnNetwork(Ps2Name));
                return true;
            case Ps2FoundKind.Known:
            case Ps2FoundKind.Several when Ps2s.Of(one!.Key) is not null:
                await GoToAsync(address, one!.Key);
                return true;
            case Ps2FoundKind.Several when string.IsNullOrEmpty(one!.Key):
                await GoToAsync(address, null);
                return true;
            case Ps2FoundKind.Unmet:
            case Ps2FoundKind.Several:
                await AddAsync(address, one!.Key!, picked: kind == Ps2FoundKind.Unmet);
                return true;
            default:
                return false;
        }
    }

    // "This is another PS2", its name asked for; picked is whether another one was picked, so that Not now is the default.
    private async Task AddAsync(string host, string key, bool picked)
    {
        if (Ps2s!.Add(host, key, picked))
        {
            await GoToAsync(host, key);
            return;
        }

        // Nothing of it was shown, and the PS2 and address from before are back.
        Ps2s.Back();
        NotConnectedAsYet(Ps2Texts.NotAdded(host));
    }

    private async Task GoToAsync(string host, string? key)
    {
        var stays = Ps2Name;
        if (await MoveTo(host, key))
        {
            await ConnectAsync(searchIfUnreachable: false);
            return;
        }

        Ps2s!.Back();
        NotConnectedAsYet(Ps2s.WhyNot() is null ? Ps2Texts.Stayed(Ps2Name ?? stays ?? "the PS2") : Ps2Texts.StayedAtWork(Ps2Name ?? stays ?? "the PS2"));
    }

    /// <summary>The PS2 this page is for is called something else now; <paramref name="was"/> is what it was called, null for no name.</summary>
    internal void ShowName(string? was)
    {
        Status = Ps2sViewModel.Named(Status, was, Ps2Name, () => Games.Count == 0 ? NotConnected() : Status with { Headline = Ps2Name is { } name ? Ps2Texts.IsntConnected(name) : Ps2Texts.NotConnected });
        OnPropertyChanged(nameof(EmptyHeadline));
        OnPropertyChanged(nameof(EmptyDetail));
    }

    // A pick of a PS2 that is off, which isn't on the network either: what to do, in grey, where a Connect somebody pressed says what went wrong.
    private void PickedIsOff()
    {
        if (_connectPicked && Ps2Name is { } name)
        {
            NotConnectedAsYet(Ps2Texts.StartIt, Ps2Texts.IsntConnected(name));
        }
    }

    // In grey, as nothing went wrong; and nothing follows this Connect. A list on screen is the one from before, of the PS2 still picked.
    private void NotConnectedAsYet(string detail, string headline = Ps2Texts.NotConnected)
    {
        ConnectCancelled = true;
        SetConnected(false);
        (ReadInfo, _oplWaits) = (null, null);
        Status = PageStatus.Idle(headline, detail);
        _log.Add(Status.LogLine);
    }
}
