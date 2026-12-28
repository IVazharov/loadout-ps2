using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Drives;

namespace Loadout.App;

/// <summary>
/// The Memory cards tab's selected card, above its toolbar (Core's <see cref="CardPane"/>): its heading, the muted line under
/// it and their tooltip, the links at its right, the empty states M1 to M9, M20 and M23, and the card's
/// right-click menu, each link and item with whether it is on and why not (off while PS2 Setup runs something, a card job
/// among them). Eject ejects the card's own drive; the other links and items run as CardsTabViewModel.Actions.cs says.
/// </summary>
public sealed partial class CardsTabViewModel
{
    // The links and the menu's items by what they do, kept while they are shown, so the keyboard stays on one.
    private readonly Dictionary<CardCommand, CardCommandItem> _links = [];
    private readonly Dictionary<CardCommand, CardCommandItem> _items = [];

    private DriveEjectViewModel? _eject;
    private RelayCommand? _showSettings;
    private bool _showsHeading;
    private string _heading = string.Empty;
    private string _headingLine = string.Empty;
    private bool _headingLineIsWarn;
    private string? _headingTip;

    /// <summary>The page, whose Connect, Find the PS2 and Update Loadout Bay M1's and M3's buttons are.</summary>
    public SetupViewModel Page => _setup;

    /// <summary>True while the card's heading shows: not behind an empty state that names the card itself.</summary>
    public bool ShowsHeading
    {
        get => _showsHeading;
        private set => SetField(ref _showsHeading, value);
    }

    /// <summary>The card's heading, in capitals: "MEMORY CARD 1".</summary>
    public string Heading
    {
        get => _heading;
        private set => SetField(ref _heading, value);
    }

    /// <summary>The muted line under it: "FreeMcBoot starts the PS2 from this card · 12 saves · 3,412 KB free".</summary>
    public string HeadingLine
    {
        get => _headingLine;
        private set => SetField(ref _headingLine, value);
    }

    /// <summary>True while the line is a warning, in AppWarn: PCSX2 running (M12).</summary>
    public bool HeadingLineIsWarn
    {
        get => _headingLineIsWarn;
        private set => SetField(ref _headingLineIsWarn, value);
    }

    /// <summary>The heading's tooltip: a multi-install's, or the card's in the list (its file, the games that share it, its full path); null for none.</summary>
    public string? HeadingTip
    {
        get => _headingTip;
        private set => SetField(ref _headingTip, value);
    }

    /// <summary>The links at the heading's right.</summary>
    public ObservableCollection<CardCommandItem> Links { get; } = [];

    /// <summary>The empty state of the card selected, the same object throughout; <see cref="CardEmptyState.IsShown"/> says whether it shows.</summary>
    public CardEmptyState EmptyState { get; } = new();

    /// <summary>M20's Settings: opens Settings, where the saves backups folder is chosen.</summary>
    public ICommand ShowSettingsCommand => _showSettings ??= new RelayCommand(() => _services.ShowSettings());

    /// <summary>
    /// The target picker's Eject, which Eject on a drive's card uses for that card's own drive: off while Loadout writes to it,
    /// with the target bar's tooltip. The composition root sets it once the picker has it.
    /// </summary>
    public void UseEject(DriveEjectViewModel eject)
    {
        ArgumentNullException.ThrowIfNull(eject);
        if (_eject is not null)
        {
            _eject.PropertyChanged -= EjectChanged;
        }

        _eject = eject;
        _eject.PropertyChanged += EjectChanged;
        ShowPane();
    }

    private void EjectChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DriveEjectViewModel.CanEject) or nameof(DriveEjectViewModel.IsEjecting))
        {
            ShowPane();
        }
    }

    /// <summary>A game's install on the PS2 began or ended while the page shows no read: "The PS2" says so, or how to connect.</summary>
    internal void InstallChanged() => Rebuild();

    /// <summary>The PS2s Loadout knows, or their names, are others now: what is backed up on this PC says whose it is.</summary>
    internal void Ps2sChanged() => Rebuild();

    // The selected card's side shown again, from what the tab knows of it now.
    private void ShowPane()
    {
        if (_disposed)
        {
            return;
        }

        var view = _selectedCard is { } card ? CardPane.Of(PaneInput(card)) : null;
        ShowsHeading = view is { Heading.Length: > 0 };
        Heading = view?.Heading ?? string.Empty;
        // A unit never wraps alone onto a line of its own.
        HeadingLine = CardTexts.Unbroken(view?.Line ?? string.Empty);
        HeadingLineIsWarn = view?.LineIsWarn ?? false;
        HeadingTip = view?.Tip;
        SyncList(Links, Commands(_links, view?.Links ?? []));
        SyncList(CardMenu, Commands(_items, view?.Menu ?? []));
        // M7's Format…, M9's Back up the whole card and a raw whole-card backup's Show in folder are the menu's items, with
        // their access keys: M9 and that backup have no heading link of theirs.
        var action = view?.Empty?.Kind switch
        {
            CardEmptyKind.NotFormatted => _items.GetValueOrDefault(CardCommand.Format),
            CardEmptyKind.CantReadImage => _items.GetValueOrDefault(CardCommand.BackUpWholeCard),
            CardEmptyKind.RawBackup => _items.GetValueOrDefault(CardCommand.ShowInFolder),
            _ => null,
        };
        var empty = view?.Empty is { Kind: CardEmptyKind.TooOld } old && _setup.Going() is not null ? old with { Kind = CardEmptyKind.NotConnected } : view?.Empty;
        empty = empty is { Kind: CardEmptyKind.NotConnected } none && _setup.NamedCards() is { } named ? none with { Card = named } : empty;
        EmptyState.Update(empty, action, keyed: true);
    }

    // The objects of the commands shown, each kept while it shows and updated in place.
    private List<CardCommandItem> Commands(Dictionary<CardCommand, CardCommandItem> kept, IReadOnlyList<CardCommandState> states)
    {
        var shown = new List<CardCommandItem>();
        foreach (var state in states)
        {
            if (!kept.TryGetValue(state.Command, out var item))
            {
                var command = state.Command;
                item = new CardCommandItem(command, new RelayCommand(() => RunCommand(command)));
                kept[command] = item;
            }

            item.Update(state);
            shown.Add(item);
        }

        foreach (var gone in kept.Keys.Where(command => !states.Any(state => state.Command == command)).ToList())
        {
            kept.Remove(gone);
        }

        return shown;
    }

    // What the selected card's side is shown from.
    private CardPaneInput PaneInput(CardItem card)
    {
        var drive = card.Kind == CardItemKind.OplOnDrive ? DriveOf(card.Key) : null;
        var pcsx2 = card.Kind == CardItemKind.Pcsx2 ? _pcsx2.FirstOrDefault(shown => CardList.Pcsx2Key(shown.Card.Path) == card.Key)?.Card : null;
        return new CardPaneInput
        {
            Kind = card.Kind,
            Name = card.Name,
            Ps2 = _reading ? Ps2Shown.Read : _ps2,
            Installing = _setup.WaitsForInstall,
            ChangesOpl = _setup.WaitsForOpl,
            ReadsAfterOpl = _setup.ReadsAfterOpl,
            OurVersion = ProductInfo.Version,
            Slot = card.Key == CardList.SlotKey(1) ? 1 : 0,
            Card = card.Card,
            Read = card.Read,
            CardName = card.CardName,
            Several = _setup.SeveralPs2s(),
            Missing = IsMissing(card),
            Drive = drive is null ? null : drive.Name + " (" + drive.Letter + ")",
            RowTip = card.Tip,
            Path = card.Path,
            SlotText = pcsx2?.SlotText,
            FileName = pcsx2 is not null ? System.IO.Path.GetFileName(pcsx2.Path) : card.CardName is { } name ? name + ".bin" : null,
            Totals = _totals,
            WholeCards = _wholeCards.Count,
            FolderShown = _services.FolderShown(),
            SavesFolderProblem = _folderProblem,
            WholeCard = card.WholeCard,
            OplCards = card.WholeCard is not null && _ps2 == Ps2Shown.Read && _oplListed && _vmc is not null ? new OplCardsHere(_consoleKey, _oplCards) : null,
            PutBackRefused = card.WholeCard is { } whole && _putBackOffers.Refused(whole),
            Mx4sio = _setup.OplTab is OplTabViewModel { Mx4sio: true },
            Setup = _snapshot,
            CanEject = drive is not null && _eject is { } eject ? eject.CanEjectDrive(drive) : null,
            EjectTip = drive is not null && _eject is { } tip ? tip.TipFor(drive) : string.Empty,
            Busy = _setup.IsIdle ? null : CardTexts.WaitForPage,
            Use = UseOf(card),
            GamesReading = _reader is not null && _gamesUnread is null,
            WayOut = HasWayOut(card),
        };
    }

    // Ejects the selected card's drive, as the target bar's Eject does; how it went in PS2 Setup's status, as this tab's news
    // (the eject logs its own line). The tab's own reads of the drives' cards and of their icons stop first and are waited
    // for, as Windows refuses a drive a program still reads (M-2), and so are a read of this PC already running, which could
    // still be listing that drive (C17-13), and the read of a drag let go; unless the drive went, its cards are read again. The
    // drive's group goes once Windows lets it go.
    private async Task EjectAsync()
    {
        if (_eject is not { } eject || _selectedCard is not { Kind: CardItemKind.OplOnDrive } card || DriveOf(card.Key) is not { } drive)
        {
            return;
        }

        // Until the eject ends, nothing of the tab reads that drive: the icons, the drives' cards and this PC's read (F4).
        _ejecting = drive.Key;
        (bool Ejected, string Note)? ended;
        try
        {
            _driveStop?.Cancel();
            _driveStop = null;
            await Task.WhenAll(_driveLoop, StopIconsAsync(), _pcRead, _dragReads).ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
            ended = await eject.EjectAsync(drive);
        }
        finally
        {
            _ejecting = null;
        }

        if (ended is { } done)
        {
            _setup.Show(this, done.Ejected ? PageStatus.Ok(done.Note) : PageStatus.Warn(done.Note), log: false);
        }

        if (ended is not { Ejected: true } && !_disposed)
        {
            ReadDriveCards();
            ShowSaves();
        }
    }

    // The drive a drive's card is on, by the card's key, one only an open record names too (K1); null for one no longer listed.
    private DriveTarget? DriveOf(string cardKey) =>
        _drives.Values.FirstOrDefault(cards => cards.Names().Any(name => CardList.DriveCardKey(cards.Drive.Key, name) == cardKey))?.Drive;
}
