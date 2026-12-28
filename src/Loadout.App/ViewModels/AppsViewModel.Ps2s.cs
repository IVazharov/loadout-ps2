using Loadout.Apps;
using Loadout.Bay;
using Loadout.Setup;

namespace Loadout.App;

/// <summary>The Apps page's part of several PS2s: its read goes on only with the PS2 picked, and another pick clears the page.</summary>
public sealed partial class AppsViewModel
{
    /// <inheritdoc cref="InstalledGamesViewModel.GoesOn"/>
    internal Func<string, string?, bool> GoesOn { get; set; } = (_, _) => true;

    /// <summary>
    /// Installed Games' Connect, which asks about a PS2 this page's Connect met, clears the pages and connects; what it ended with where it didn't.
    /// </summary>
    internal Func<Action<PageStatus>, Task> ConnectForThis { get; set; } = _ => Task.CompletedTask;

    /// <summary>
    /// What this page's search found, from two PS2s on: Installed Games' Connect goes to the one picked, or asks, and says what came of it. False where
    /// this page asks by the address, as ever.
    /// </summary>
    internal Func<BaySearchResult, Action<PageStatus>, Task<bool>> FoundForThis { get; set; } = (_, _) => Task.FromResult(false);

    /// <inheritdoc cref="InstalledGamesViewModel.LeavesPs2"/>
    internal Func<bool> LeavesPs2 { get; set; } = () => false;

    /// <inheritdoc cref="InstalledGamesViewModel.Going"/>
    internal Func<(string Headline, string Detail)?> Going { get; set; } = () => null;

    /// <inheritdoc cref="SettingsViewModel.WhyAddressStays"/>
    internal Func<string?> WhyAddressStays { get; set; } = () => null;

    /// <summary>The card's Find the PS2: not while the page runs something, nor while a job works on the PS2 whose address it would change.</summary>
    public bool CanFind => IsIdle && WhyAddressStays() is null;

    /// <inheritdoc cref="InstalledGamesViewModel.FindTip"/>
    public string FindTip => WhyAddressStays() ?? BaySearch.ButtonTip;

    internal void FindMayChange()
    {
        OnPropertyChanged(nameof(CanFind));
        OnPropertyChanged(nameof(FindTip));
    }

    /// <summary>Another address is set than <paramref name="was"/>: what the status said of the PS2 that answered there goes.</summary>
    internal void AddressLeft(string was)
    {
        if (Status.Kind != StatusKind.Busy && Ps2Texts.SaysWhoAnswers(Status.LogLine, was))
        {
            Status = _read is { } read ? ReadStatus(read) : NotConnected();
        }
    }

    /// <summary>
    /// A Connect to <paramref name="ps2"/> on another page went well: that nothing answered this one there is over. A list from before is read again as the
    /// page is opened next.
    /// </summary>
    internal void ConnectionIsBack(ListedPs2 ps2)
    {
        if (!IsIdle || !Status.NotReached
            || !string.Equals(ps2.Host.Trim(), _hostFor().Trim(), StringComparison.OrdinalIgnoreCase) || (_read is not null && !ps2.MayBe(Listed)))
        {
            return;
        }

        _outdated |= _read is not null;
        Status = NeedsNewerBay ? TooOldStatus() : _read is null ? NotConnected() : NotConnected() with { Detail = AppsPage.ListNotReadAgain(string.Empty) };
    }

    /// <summary>The name of the PS2 picked; null for one PS2 alone.</summary>
    internal Func<string?> Ps2Name { get; set; } = () => null;

    /// <summary>Whether this page changes something on the PS2, not only reads it: no other PS2 is picked then.</summary>
    internal bool ChangesPs2 => _updatingBay || Changing is not null;

    /// <summary>Another PS2 is picked: a read of this one stops, also while it waits for Loadout Bay.</summary>
    internal void StopReading()
    {
        if (!ChangesPs2)
        {
            _work?.Cancel();
        }
    }

    /// <summary>Another PS2 is picked: this one's apps go at once, and the page waits for a Connect.</summary>
    internal void ClearPs2()
    {
        (_read, _fromBefore, _outdated, _mode, _busyLine, _beforeBusy, _updateNews, _theirVersion) = (null, false, false, Mode.NotConnected, null, null, null, string.Empty);
        Apps.Clear();
        Available.Clear();
        SelectedApp = null;
        Summary = string.Empty;
        Status = NotConnected();
        OnModeChanged();
        OnPropertyChanged(nameof(ShowsUpdateButton));
        OnPropertyChanged(nameof(ShowsConnectButtons));
        OnPropertyChanged(nameof(ConnectIsPrimary));
    }

    /// <inheritdoc cref="InstalledGamesViewModel.ShowName"/>
    internal void ShowName(string? was)
    {
        Status = Ps2sViewModel.Named(Status, was, Ps2Name(), NotConnected);
        OnPropertyChanged(nameof(EmptyHeadline));
        OnPropertyChanged(nameof(EmptyDetail));
    }

    // A question that changes something on the PS2, its name over the title.
    private Question AskOnPs2(AppsQuestion question, bool destructive) => Ask(question, destructive) with { Over = Ps2Name() };

    // "Bedroom isn't connected" in the status and on the card, from two PS2s on; on the way to one, that.
    private PageStatus? NamedNotConnected() => Going() is { } going ? PageStatus.Idle(going.Headline, going.Detail) : Ps2Name() is { } name ? PageStatus.Idle(Ps2Texts.IsntConnected(name), Ps2Texts.StartIt) : null;
}
