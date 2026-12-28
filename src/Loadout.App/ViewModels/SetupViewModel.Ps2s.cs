using Loadout.Bay;
using Loadout.Setup;

namespace Loadout.App;

/// <summary>PS2 Setup's part of several PS2s: its read goes on only with the PS2 picked, and another pick clears what is the PS2's.</summary>
public sealed partial class SetupViewModel
{
    // The page's own read of the PS2 runs (ReadAsync), which only reads.
    private bool _pageReads;

    // The read after a job of the Files tab, "Show its progress" or the start of a new Loadout Bay, met another PS2 than the one picked: until it is known
    // whether Loadout goes there.
    private bool _meetsAfterJob;

    /// <inheritdoc cref="InstalledGamesViewModel.GoesOn"/>
    internal Func<string, string?, bool> GoesOn { get; set; } = (_, _) => true;

    /// <inheritdoc cref="AppsViewModel.ConnectForThis"/>
    internal Func<Action<PageStatus>, Task> ConnectForThis { get; set; } = _ => Task.CompletedTask;

    /// <inheritdoc cref="AppsViewModel.FoundForThis"/>
    internal Func<BaySearchResult, Action<PageStatus>, Task<bool>> FoundForThis { get; set; } = (_, _) => Task.FromResult(false);

    /// <summary>
    /// As <see cref="InstalledGamesViewModel.LeavesPs2"/>, but while this page's own changes are saved first.
    /// </summary>
    internal Func<bool> LeavesPs2 { get; set; } = () => false;

    /// <summary>Whether the address in Settings was typed, or found, since the last Connect: which PS2 is there isn't known yet.</summary>
    internal Func<bool> AddressIsNew { get; set; } = () => false;

    /// <inheritdoc cref="AppsViewModel.Ps2Name"/>
    internal Func<string?> Ps2Name { get; set; } = () => null;

    /// <inheritdoc cref="InstalledGamesViewModel.Going"/>
    internal Func<(string Headline, string Detail)?> Going { get; set; } = () => null;

    /// <inheritdoc cref="SettingsViewModel.WhyAddressStays"/>
    internal Func<string?> WhyAddressStays { get; set; } = () => null;

    /// <inheritdoc cref="AppsViewModel.CanFind"/>
    public bool CanFind => IsIdle && WhyAddressStays() is null;

    /// <inheritdoc cref="InstalledGamesViewModel.FindTip"/>
    public string FindTip => WhyAddressStays() ?? BaySearch.ButtonTip;

    internal void FindMayChange()
    {
        OnPropertyChanged(nameof(CanFind));
        OnPropertyChanged(nameof(FindTip));
        _files.FindMayChange();
    }

    /// <summary>Another address is set than <paramref name="was"/>: what a tab's news, or the page's own status, said of the PS2 that answered there goes.</summary>
    internal void AddressLeft(string was)
    {
        foreach (var tab in new[] { OplTab, MenuTab, CardsTab, FilesTab })
        {
            if (tab is not null && _news[IndexOf(tab)] is { } news && Ps2Texts.SaysWhoAnswers(news.LogLine, was))
            {
                TakeBack(tab, news);
            }
        }

        if (_status.Kind != StatusKind.Busy && Ps2Texts.SaysWhoAnswers(_status.LogLine, was))
        {
            Status = BaseStatus();
        }
    }

    /// <summary>The PS2s Loadout knows, for the copies and backups on this PC that the tabs list (<see cref="Ps2sViewModel.OnThisPc"/>); null for one alone.</summary>
    internal Func<SeveralPs2s?> SeveralPs2s { get; set; } = () => null;

    /// <summary>A PS2 was met, renamed or forgotten: the backups the Memory cards tab lists say whose they are.</summary>
    internal void Ps2sChanged() => _cards.Ps2sChanged();

    /// <summary>
    /// Whether this page does more than read the PS2 for itself: a save, a restore, a job of a tab's, its question among it, or Loadout Bay's
    /// update. No other PS2 is picked then.
    /// </summary>
    internal bool ChangesPs2 => !IsIdle && !_pageReads && !_finding;

    /// <summary>The PS2 whose settings the page shows, or showed last, which its changes are for.</summary>
    internal ListedPs2? MadeFor => _madeFor;

    /// <summary>Another PS2 is picked: the page's read of this one stops, also while it waits for Loadout Bay.</summary>
    internal void StopReading()
    {
        if (!ChangesPs2)
        {
            _work?.Cancel();
        }
    }

    /// <summary>The same for the Files tab's reads; with false they go on, as the person stays with this PS2.</summary>
    internal void StopFilesReading(bool stop)
    {
        if (stop)
        {
            _files.PageReads();
        }
        else
        {
            _files.PageReadEnded();
        }
    }

    /// <summary>Drops the changes of OPL's settings and the Start-up menu that aren't saved.</summary>
    internal void DropEdits()
    {
        OplTab?.DropChanges();
        MenuTab?.DropChanges();
    }

    /// <summary>
    /// Saves them, each tab's by its own Save…, with its question, a menu after the other. False once one wasn't saved: that tab says why, and is
    /// the one shown.
    /// </summary>
    internal async Task<bool> SaveEditsAsync()
    {
        if (OplChanges > 0 && OplTab is OplTabViewModel opl)
        {
            await opl.SaveAsync();
        }

        if (OplChanges == 0 && MenuTab is MenuTabViewModel menu)
        {
            await menu.SaveEveryMenuAsync();
        }

        if (HasUnsavedEdits)
        {
            Tab = OplChanges > 0 ? 0 : 1;
        }

        return !HasUnsavedEdits;
    }

    /// <summary>
    /// Another PS2 is picked: this one's settings, menus, memory cards and files go at once, with the news of them. This PC's cards, PCSX2's and
    /// the backups stay.
    /// </summary>
    internal void ClearPs2()
    {
        DropEdits();
        Array.Clear(_news);
        (_cardNewsKept, _cardNewsSeen, _after, _appended) = (false, true, null, null);
        (_snapshot, _menus, _readAt, _madeFor, _toShowInFiles, _dropped) = (null, null, null, null, null, null);
        (_stale, _oplIsOld, _bayVersion, _bayLost, _theirVersion, _oplRuns) = (false, false, null, false, string.Empty, false);
        (_connectedTo, _forgetsRead, _keepsBefore) = (null, false, false);

        // What an update of the one before came to waited for its read, which doesn't come any more.
        _updateNews = null;
        SetAfterUpdate(false);
        _mode = Mode.NotConnected;
        Summary = string.Empty;
        SetCutShort([], _hostFor().Trim(), fromRead: false);
        Status = NotConnectedStatus();
        _cards.ClearPs2();
        _files.ClearPs2();
        OnModeChanged();
        SnapshotChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>True until that is known: what the Files tab was asked for on that PS2 waits for it.</summary>
    internal bool MeetsAfterJob => _meetsAfterJob;

    // Installed Games' Connect asks, and shows that PS2 on every page, or none. What ended that job shows its news first.
    private async Task MeetAfterJobAsync()
    {
        var goes = true;
        try
        {
            await Task.Yield();
            await ConnectForThis(status => (Status, goes) = (status, false));

            // What that Connect still looks for has Loadout Bay, and this page's read would be refused for it: what the job left to ask waits for its end.
            while (goes && _reading())
            {
                await Task.Delay(20);
            }
        }
        finally
        {
            _meetsAfterJob = false;
            _files.Met(goes);
        }
    }

    /// <inheritdoc cref="InstalledGamesViewModel.ShowName"/>
    internal void ShowName(string? was)
    {
        var named = Ps2sViewModel.Named(Status, was, Ps2Name(), NotConnectedStatus);
        if (named != Status)
        {
            Status = named;
        }

        if (!HasRead)
        {
            FilesWithoutRead();
            _cards.InstallChanged();
            OnPropertyChanged(nameof(EmptyHeadline));
            OnPropertyChanged(nameof(EmptyDetail));
        }
    }

    /// <summary>What the Memory cards tab's "The PS2" says while nothing is read, by its name; null for one PS2 alone.</summary>
    internal SetupCard? NamedCards() => GoingCard() ?? (Ps2Name() is { } name
        ? Loadout.Cards.CardTexts.NotConnectedCard() with { Headline = Ps2Texts.IsntConnected(name), Detail = Ps2Texts.StartIt }
        : null);

    // Each question of this page is about the PS2, but one of a card job that has nothing to do there, as on PCSX2's cards or a backup: its name
    // stands over the title.
    private Func<Question, TAnswer> OnThePs2<TAnswer>(Func<Question, TAnswer> ask) => question =>
        ask(question.ConfirmLabel.Length > 0 && (!_cards.JobRuns || _cards.JobUsesBay) ? question with { Over = Ps2Name() } : question);

    // "Bedroom isn't connected", in the status and on every tab's card, from two PS2s on; on the way to one, that.
    private SetupCard? NamedCard() => GoingCard() ?? (Ps2Name() is { } name
        ? SetupTexts.NotConnectedCard() with { Headline = Ps2Texts.IsntConnected(name), Detail = Ps2Texts.StartIt }
        : null);

    // Without a button: nothing is to be pressed until Loadout is there.
    private SetupCard? GoingCard() => Going() is { } going ? new SetupCard(going.Headline, going.Detail, []) : null;

    private Loadout.Files.NoFolder FilesNotConnected() =>
        Going() is { } going ? Loadout.Files.NoFolder.Going(going.Headline, going.Detail)
        : Ps2Name() is { } name ? Loadout.Files.NoFolder.PickedNotConnected(name) : Loadout.Files.NoFolder.NotConnected;
}
