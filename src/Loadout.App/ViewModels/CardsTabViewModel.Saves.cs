using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using System.Windows.Media;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.App;

/// <summary>
/// The Memory cards tab's save list, toolbar and SAVE DETAILS (Core's <see cref="SaveList"/> and <see cref="SavePane"/>): the
/// selected card's saves, the LOCKED group last, sorted for the session, and of them those the filter box lets show, the rows
/// selected always among them (<see cref="ShownSaves"/>); the toolbar's buttons and the list's right-click
/// menu with each one's state and reason (they run as CardsTabViewModel.Actions.cs says); and SAVE DETAILS for the
/// selection, with the save's backups. Their icons are CardsTabViewModel.Icons.cs's, their covers CardsTabViewModel.Covers.cs's.
/// </summary>
public sealed partial class CardsTabViewModel
{
    // The toolbar's and SAVE DETAILS' commands, one object each for the session: a button, and the same object as its item in
    // the save list's right-click menu.
    private static readonly CardCommand[] ToolbarCommands =
        [CardCommand.BackUp, CardCommand.CopyTo, CardCommand.Restore, CardCommand.Delete, CardCommand.AddFromFile, CardCommand.DeleteBackups];

    // The extras of the list's right-click menu, which have no button (SavePaneView.MenuOnly).
    private static readonly CardCommand[] MenuCommands = [CardCommand.Export, CardCommand.KeepBackup, CardCommand.ShowInFiles];

    private readonly Dictionary<CardCommand, CardCommandItem> _saveCommands = [];

    // The rows of the card shown, by key, kept while it stays shown, those the filter hides too; and Core's list of them: what
    // the filter box lets show, and what is selected, which is never a row it hides.
    private readonly Dictionary<string, SaveItem> _saveItems = new(StringComparer.Ordinal);
    private readonly ShownSaves _shownSaves = new();
    private string? _savesCard;
    private RelayCommand? _showAll;

    // Backups on this PC's saves as this PC's read found them (null before).
    private IReadOnlyList<BackedUpSave>? _backupSaves;

    // SAVE DETAILS: the backups of one save, by the card's key and its folder, until this PC is read again; and the
    // background of the save's icon, drawn for its icon.sys.
    private readonly Dictionary<string, IReadOnlyList<SaveBackupRecord>> _backupsOf = new(StringComparer.Ordinal);
    private readonly HashSet<string> _backupsReading = new(StringComparer.Ordinal);
    private IconSys? _backgroundOf;
    private ImageSource? _background;

    private bool _showsSaves;
    private string _saveListName = string.Empty;
    private string? _saveListText;
    private string? _toolbarMiddle;
    private bool _toolbarMiddleIsReason;
    private bool _toolbarMiddleIsWarn;
    private string? _toolbarNote;
    private bool _hasDeleteItem;

    /// <summary>The save list's rows: the selected card's saves, the locked ones last, in the session's sort.</summary>
    public SaveRows Saves { get; } = new();

    /// <summary>SAVE DETAILS under the list.</summary>
    public SaveDetails Details { get; } = new();

    /// <summary>The toolbar's buttons at its left, in the layout of the card shown.</summary>
    public ObservableCollection<CardCommandItem> ToolbarLeft { get; } = [];

    /// <summary>True while the card shown has a save list: its toolbar, the list and SAVE DETAILS show.</summary>
    public bool ShowsSaves
    {
        get => _showsSaves;
        private set => SetField(ref _showsSaves, value);
    }

    /// <summary>The save list's name for a screen reader: "Saves on memory card 1".</summary>
    public string SaveListName
    {
        get => _saveListName;
        private set => SetField(ref _saveListName, value);
    }

    /// <summary>The list's text while it has no row: its empty text, or "Reading…"; null while it has rows.</summary>
    public string? SaveListText
    {
        get => _saveListText;
        private set
        {
            if (SetField(ref _saveListText, value))
            {
                OnPropertyChanged(nameof(HasSaveListText));
            }
        }
    }

    public bool HasSaveListText => _saveListText is not null;

    /// <summary>The filter box, "Find a save": the list shows the saves it finds (<see cref="SaveList.Matches"/>).</summary>
    public string SaveFilter
    {
        get => _shownSaves.Filter;
        set
        {
            if (!string.Equals(value ?? string.Empty, _shownSaves.Filter, StringComparison.Ordinal))
            {
                _shownSaves.FilterBy(value ?? string.Empty);
                ShowRows();
            }
        }
    }

    /// <summary>True while the filter box shows: the card's list holds saves.</summary>
    public bool OffersSaveFilter => _shownSaves.OffersFilter;

    /// <summary>True when the filter hides every save of the card: "S_how all" shows under the list's text, and clears it.</summary>
    public bool NoSaveMatches => _shownSaves.NothingMatches;

    /// <summary>True when the last change of the filter box or the card's rows hid the last save shown, which a screen reader is told (I5).</summary>
    public bool SaveListJustEmptied => _shownSaves.JustEmptied;

    /// <summary>The empty list's "S_how all": no filter.</summary>
    public ICommand ShowAllCommand => _showAll ??= new RelayCommand(() => SaveFilter = string.Empty);

    /// <summary>What Ctrl+A and the menu's Select all select: the rows shown but the locked ones (<see cref="ShownSaves.Selectable"/>).</summary>
    public IReadOnlyList<SaveItem> SelectableSaves => [.. _shownSaves.Selectable.Select(row => _saveItems.GetValueOrDefault(row.Key)).OfType<SaveItem>()];

    /// <summary>The toolbar's middle: "2 selected · 596 KB", or why a button is off; null for nothing.</summary>
    public string? ToolbarMiddle
    {
        get => _toolbarMiddle;
        private set
        {
            if (SetField(ref _toolbarMiddle, value))
            {
                OnPropertyChanged(nameof(ToolbarCount));
                OnPropertyChanged(nameof(HasToolbarCount));
                OnPropertyChanged(nameof(ToolbarReason));
                OnPropertyChanged(nameof(HasToolbarReason));
            }
        }
    }

    /// <summary>The selection's count after the buttons, which wraps under them rather than being cut; null for none.</summary>
    public string? ToolbarCount => _toolbarMiddleIsReason ? null : _toolbarMiddle;

    public bool HasToolbarCount => ToolbarCount is not null;

    /// <summary>Why a button is off, on a line of its own under the toolbar, at its full width; null for none.</summary>
    public string? ToolbarReason => _toolbarMiddleIsReason ? _toolbarMiddle : null;

    public bool HasToolbarReason => ToolbarReason is not null;

    /// <summary>The line under the toolbar, in AppWarn, that says which change "Leave it as it is…" is of; null for none.</summary>
    public string? ToolbarNote
    {
        get => _toolbarNote;
        private set
        {
            if (SetField(ref _toolbarNote, value))
            {
                OnPropertyChanged(nameof(HasToolbarNote));
            }
        }
    }

    public bool HasToolbarNote => _toolbarNote is not null;

    /// <summary>True while the middle is why the whole card can't be changed, in AppWarn.</summary>
    public bool ToolbarMiddleIsWarn
    {
        get => _toolbarMiddleIsWarn;
        private set => SetField(ref _toolbarMiddleIsWarn, value);
    }

    /// <summary>The toolbar's Add from a file…, at its right on a card.</summary>
    public CardCommandItem AddItem => SaveCommand(CardCommand.AddFromFile);

    /// <summary>The save list's menu's Back up, the toolbar's.</summary>
    public CardCommandItem BackUpItem => SaveCommand(CardCommand.BackUp);

    /// <summary>The save list's menu's Copy to…, the toolbar's.</summary>
    public CardCommandItem CopyToItem => SaveCommand(CardCommand.CopyTo);

    /// <summary>The save list's menu's and SAVE DETAILS' Restore…, the toolbar's.</summary>
    public CardCommandItem RestoreItem => SaveCommand(CardCommand.Restore);

    /// <summary>The save list's menu's Delete…, the toolbar's.</summary>
    public CardCommandItem DeleteItem => SaveCommand(CardCommand.Delete);

    /// <summary>The save list's menu's Delete backups…, the toolbar's on Backups on this PC.</summary>
    public CardCommandItem DeleteBackupsItem => SaveCommand(CardCommand.DeleteBackups);

    /// <summary>The save list's menu's Export…, which has no button.</summary>
    public CardCommandItem ExportItem => SaveCommand(CardCommand.Export);

    /// <summary>The save list's menu's Keep a backup…, with one save selected that has backups.</summary>
    public CardCommandItem KeepBackupItem => SaveCommand(CardCommand.KeepBackup);

    /// <summary>The save list's and SAVE DETAILS' menus' Show in Files, for what is on the PS2.</summary>
    public CardCommandItem ShowInFilesItem => SaveCommand(CardCommand.ShowInFiles);

    /// <summary>SAVE DETAILS' Show the backups.</summary>
    public CardCommandItem ShowTheBackupsItem => SaveCommand(CardCommand.ShowTheBackups);

    /// <summary>True while the menu has Delete… or Delete backups…, which a separator sets apart.</summary>
    public bool HasDeleteItem
    {
        get => _hasDeleteItem;
        private set => SetField(ref _hasDeleteItem, value);
    }

    /// <summary>The rows selected in the list, which SelectedItems can't bind: the toolbar and SAVE DETAILS follow them.</summary>
    public void SelectSaves(IReadOnlyList<SaveItem> selected)
    {
        ArgumentNullException.ThrowIfNull(selected);

        // A row of the card shown before, still in the list for a moment, is none of this card's, whatever its key.
        _shownSaves.Select(selected.Where(item => ReferenceEquals(_saveItems.GetValueOrDefault(item.Key), item)).Select(item => item.Key));
        ShowSavePane();
    }

    /// <summary>Del, Insert: the toolbar's command, when it is offered and on.</summary>
    public void RunSaveKey(CardCommand command)
    {
        if (_saveCommands.TryGetValue(command, out var item) && item is { IsShown: true, IsEnabled: true })
        {
            item.Run.Execute(null);
        }
    }

    /// <summary>Save files dropped on the list from File Explorer: Add from a file… with them, when it is on.</summary>
    public void DropFiles(IReadOnlyList<string> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (files.Count > 0 && AddItem is { IsShown: true, IsEnabled: true })
        {
            _ = ActAsync(CardCommand.AddFromFile, files);
        }
    }

    // The selected card's saves shown again, from what the tab knows of it now: its rows, kept as the same objects while
    // the card stays shown; their icons and covers; the list's name and empty text; then the toolbar and SAVE DETAILS.
    private void ShowSaves()
    {
        if (_disposed)
        {
            return;
        }

        var card = _selectedCard;
        if (!string.Equals(card?.Key, _savesCard, StringComparison.Ordinal))
        {
            _saveItems.Clear();
            _savesCard = card?.Key;
        }

        var rows = card is null ? [] : RowsOf(card);
        _shownSaves.Show(card?.Key, rows, reading: card is not null && IsBeingRead(card));
        var items = new List<SaveItem>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            // Each row has a key of its own (SaveList.OfCard); one given twice is listed once, never the same object twice.
            if (!keys.Add(row.Key))
            {
                continue;
            }

            if (_saveItems.TryGetValue(row.Key, out var item))
            {
                item.Update(row);
            }
            else
            {
                item = new SaveItem(row);
                _saveItems[row.Key] = item;
            }

            items.Add(item);
        }

        foreach (var gone in _saveItems.Keys.Where(key => !keys.Contains(key)).ToList())
        {
            _saveItems.Remove(gone);
        }

        if (card is not null)
        {
            foreach (var item in items)
            {
                ShowIcon(card, item);
            }

            ReadIcons(card, items);
            WantCovers(items);
            ReadWholeCard(card);
        }

        SaveListName = card is null ? string.Empty : SaveList.ListName(card.Kind, SentenceOf(card), card.Name);
        ShowRows();
    }

    // The rows the filter box lets show, in the list, with its text while it shows none and the box as it is now; then the
    // toolbar and SAVE DETAILS, as a row hidden has left the selection.
    private void ShowRows()
    {
        var card = _selectedCard;
        Saves.Show([.. _shownSaves.Shown.Select(row => _saveItems.GetValueOrDefault(row.Key)).OfType<SaveItem>()]);
        SaveListText = card is null || _shownSaves.Shown.Count > 0 ? null
            : _shownSaves.NothingMatches ? CardTexts.NoSaveMatches(_shownSaves.Filter, card.Kind, _wholeCards.Count)
            : IsBeingRead(card) ? CardTexts.Reading
            : SaveList.EmptyText(card.Kind, SentenceOf(card), IsMissing(card), WritesTo(card), card.Read?.Unlisted == true, CardPane.CanDelete(card.Card));
        OnPropertyChanged(nameof(SaveFilter));
        OnPropertyChanged(nameof(OffersSaveFilter));
        OnPropertyChanged(nameof(NoSaveMatches));
        ShowSavePane();
    }

    // True while a card's saves aren't known yet, the first time or as it is read again: its list says "Reading…".
    private bool IsBeingRead(CardItem card) => card.Kind == CardItemKind.Backups ? _backupSaves is null : card.Read is null && !IsMissing(card);

    // The rows of a card: its saves as read but those deleted since, Backups on this PC's saves, none before they are read.
    private IReadOnlyList<SaveListRow> RowsOf(CardItem card) => card switch
    {
        { Kind: CardItemKind.Backups } => _folderProblem is null && _backupSaves is { } saves ? _deleted.Left(saves, SaveList.OfBackups(saves, _services.TitleOf, _setup.SeveralPs2s())) : [],
        { Read: { State: CardState.Ready } read, Card: { } source } => _deleted.Left(read, SaveList.OfCard(read, source.Kind, _services.TitleOf)),
        _ => [],
    };

    // The toolbar and SAVE DETAILS of the card shown and the rows selected, in the list's order.
    private void ShowSavePane()
    {
        if (_disposed)
        {
            return;
        }

        var card = _selectedCard;
        var rows = SelectedRows();
        var view = SavePane.Of(new SavePaneInput
        {
            Kind = card?.Kind ?? CardItemKind.ThePs2,
            Card = card?.Card,
            Read = card?.Read,
            Where = card is null ? null : WhereOf(card),
            Selected = rows,
            Backups = card is not null && rows is [{ Row: { } one }] ? BackupsOf(card, one.Folder) : null,
            SavesFolderProblem = _folderProblem,
            Missing = card is not null && IsMissing(card),
            TitleOf = _services.TitleOf,
            Several = _setup.SeveralPs2s(),
            Busy = _setup.IsIdle ? null : CardTexts.WaitForPage,
            Waiting = card is { Kind: CardItemKind.MemoryCard } ? WaitingOn(card.Key) : [],
        });

        // Each command shown or not once, so a button the keyboard is on never goes and comes back.
        ShowsSaves = view.Toolbar.Layout != SaveToolbarLayout.None;
        var shown = view.Toolbar.Left.Concat(view.Toolbar.Right is { } right ? [right] : []).Concat(view.MenuOnly).ToDictionary(state => state.Command);
        foreach (var command in ToolbarCommands.Concat(MenuCommands))
        {
            var item = SaveCommand(command);
            if (shown.TryGetValue(command, out var state))
            {
                item.Update(state);
            }

            item.IsShown = state is not null;
        }

        SyncList(ToolbarLeft, [.. view.Toolbar.Left.Select(state => SaveCommand(state.Command))]);
        // A count and a reason show in two places: both said again, as the same words may change from one to the other.
        _toolbarMiddleIsReason = view.Toolbar.MiddleIsReason;
        ToolbarMiddle = view.Toolbar.Middle;
        OnPropertyChanged(nameof(ToolbarCount));
        OnPropertyChanged(nameof(HasToolbarCount));
        OnPropertyChanged(nameof(ToolbarReason));
        OnPropertyChanged(nameof(HasToolbarReason));
        ToolbarMiddleIsWarn = view.Toolbar.MiddleIsWarn;
        ToolbarNote = view.Toolbar.Note;
        HasDeleteItem = DeleteItem.IsShown || DeleteBackupsItem.IsShown;
        ShowTheBackupsItem.Update(new CardCommandState(CardCommand.ShowTheBackups, CardTexts.ShowTheBackupsButton, CardTexts.ShowTheBackupsTip, true, null));
        if (!ReferenceEquals(view.Details.Sys, _backgroundOf))
        {
            _backgroundOf = view.Details.Sys;
            _background = _backgroundOf is { } sys ? Image(SaveIcons.Background(sys, SaveIcons.DetailsSize), SaveIcons.DetailsSize) : null;
        }

        Details.Update(view.Details, _background);
        var alone = card is not null && view.Details.Kind is SaveDetailsKind.One or SaveDetailsKind.Locked && rows is [var only] ? only : null;
        Details.ShowIcon(alone is null ? null : DetailsIcon(card!, alone));
    }

    // The command's one object, made the first time it is asked for.
    private CardCommandItem SaveCommand(CardCommand command)
    {
        if (!_saveCommands.TryGetValue(command, out var item))
        {
            item = new CardCommandItem(command, new RelayCommand(() => RunCommand(command))) { IsShown = false };
            _saveCommands[command] = item;
        }

        return item;
    }

    // True while the tab's job writes to the card: its save list then says so, never inviting a copy there.
    private bool WritesTo(CardItem card) =>
        _job is { Key: { } key, Kind: CardCancelKind.Copy or CardCancelKind.Add or CardCancelKind.Delete or CardCancelKind.DeleteForGood or CardCancelKind.Restore or CardCancelKind.Format } && key == card.Key;

    // The card in a sentence: "memory card 2"; Backups on this PC has none.
    private static string SentenceOf(CardItem card) => card.Card?.Source.SentenceName ?? card.WholeCard?.Source.SentenceName ?? string.Empty;

    // True for OPL's card on the PS2's hard disk (C15-3), or a drive's card (K1), that only an open record of a change that
    // didn't finish lists.
    private bool IsMissing(CardItem card) =>
        (card.Kind == CardItemKind.OplOnHdd && _oplCards.Any(shown => shown.Missing && CardList.OplKey(shown.Name) == card.Key))
        || (card.Kind == CardItemKind.OplOnDrive && _drives.Values.Any(drive => drive.MissingNames().Any(name => CardList.DriveCardKey(drive.Drive.Key, name) == card.Key)));

    // Where a card is, as Copy to…'s picker and CardActions.Target take it: a drive card's drive, a PCSX2 card's slot.
    private string? WhereOf(CardItem card) => card.Kind switch
    {
        CardItemKind.OplOnDrive => DriveOf(card.Key) is { } drive ? drive.Name + " (" + drive.Letter + ")" : null,
        CardItemKind.Pcsx2 => _pcsx2.FirstOrDefault(shown => CardList.Pcsx2Key(shown.Card.Path) == card.Key)?.Card.SlotText,
        _ => null,
    };

    // --- SAVE DETAILS ---

    // The backups of one save from the card shown (a whole-card backup's: from the card it came from), read off the UI thread
    // the first time; null while they are read, and while the saves folder can't be opened.
    private IReadOnlyList<SaveBackupRecord>? BackupsOf(CardItem card, string folder)
    {
        var source = card.WholeCard?.Source ?? card.Card?.Source;
        var key = card.Key + "|" + folder;
        if (source is null || _folderProblem is not null)
        {
            return null;
        }

        if (_backupsOf.TryGetValue(key, out var known))
        {
            return known;
        }

        if (_backupsReading.Add(key))
        {
            _ = ReadBackupsAsync(key, folder, source);
        }

        return null;
    }

    private async Task ReadBackupsAsync(string key, string folder, CardSource source)
    {
        try
        {
            IReadOnlyList<SaveBackupRecord> backups;
            try
            {
                backups = await Task.Run(() => _services.Backups.Of(folder, source));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
            {
                _services.Log.Add("Loadout couldn't read the backups of a save: " + ex.Message);
                backups = [];
            }

            _backupsOf[key] = backups;
            ShowSavePane();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Unexpected(ex);
        }
        finally
        {
            _backupsReading.Remove(key);
        }
    }
}
