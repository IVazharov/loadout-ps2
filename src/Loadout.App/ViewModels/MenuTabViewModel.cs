using System.Globalization;
using System.Windows.Input;
using Loadout.Bay;
using Loadout.Persistence;
using Loadout.Setup;

namespace Loadout.App;

/// <summary>
/// PS2 Setup's tab "Start-up menu": the menus the PS2's launchers read
/// (<see cref="StartupMenus.Of"/>), one shown at a time, each with its <see cref="MenuSession"/>, which holds every rule
/// and the edits until Save; Add item…, Rename…, Move up, Move down and Remove, or PS2BBL's Add…, Change button… and
/// Remove; Save, Undo changes and Restore previous menu…; and L2's or L3's card when the PS2 has no menu Loadout can
/// change. It only holds the sessions and calls Core: MenuSession for the rows and what can be done to each,
/// <see cref="MenuTexts"/> for the dialogs, questions and statuses, <see cref="SetupRestore"/> for the versions, and the
/// frame (<see cref="SetupViewModel"/>) for the read, the save and the status. Each menu keeps its session while another
/// is shown, and through the page's reads: a menu whose files didn't change keeps its edits, any other starts again from
/// the new read (<see cref="MenuSession.Rebase"/>).
/// </summary>
public sealed class MenuTabViewModel : ObservableObject, ISetupTab, IDisposable
{
    private const string SaveFirst = "Save or undo your changes first.";

    private const string RestoreWords = "Restore previous menu…";

    // Add item…'s and Add…'s button while "Another program on the PS2…" is chosen: the paths dialog comes next.
    private const string NextLabel = "_Next…";

    // What follows the menu shown, raised in this order after any change of it; SelectedRow comes after the rows.
    private static readonly string[] MenuState =
    [
        nameof(Menu), nameof(Session), nameof(ShowsMenu), nameof(ShowsCard), nameof(CardHeadline), nameof(CardDetail),
        nameof(IsButtons), nameof(Heading), nameof(Title), nameof(Tip), nameof(HasTip), nameof(FileLine), nameof(FileLineIsWarning),
        nameof(Notes), nameof(StartsLeft), nameof(Rows), nameof(EmptyText), nameof(ShowsEmptyText), nameof(AddLabel), nameof(CanAdd), nameof(AddTip),
        nameof(ShowsRestore), nameof(CanRestore), nameof(RestoreToolTip), nameof(CanSave), nameof(CannotSave), nameof(CanUndo),
        nameof(BarLine), nameof(BarLineIsWarning), nameof(UndoTip), nameof(SaveTip), nameof(RestoreLabel),
        nameof(HasDetails), nameof(ShowDetails), nameof(ShowsCardDetails), nameof(DetailsLabel),
    ];

    // What follows the selected row.
    private static readonly string[] RowState =
    [
        nameof(CanRename), nameof(CanMoveUp), nameof(CanMoveDown), nameof(CanRemove), nameof(RemoveWhy), nameof(RemoveTip),
        nameof(CanChangeButton), nameof(ChangeButtonTip), nameof(Details),
    ];

    private readonly SetupViewModel _setup;

    // "Start them from +OPL2".
    private readonly RelayCommand _startFromOpls;

    // Each menu's session by its id, kept while another menu shows and through the reads; only the menus of the last read.
    private readonly Dictionary<string, MenuSession> _sessions = new(StringComparer.OrdinalIgnoreCase);

    // The menus of the PS2 the sessions are built over (_shown), the page's read the tab took last (_read), and the
    // menu and row shown.
    private StartupMenuSet? _set;
    private SetupSnapshot? _shown;
    private SetupSnapshot? _read;
    private int _selectedMenu = -1;
    private int _selectedRow = -1;

    // True while this tab's save or restore runs, or Restore reads the versions: the read a save ends with is taken by
    // the save itself, and one that came otherwise meanwhile when it ends (CatchUp).
    private bool _busy;
    private bool _offersRestore;

    // Whether the details panel is open: closed at first, then as the user left it, for as long as Loadout runs (the page
    // makes its tabs once).
    private bool _detailsOpen;

    /// <summary>The tab of <paramref name="setup"/>'s page, which it reads, saves and shows its news through.</summary>
    public MenuTabViewModel(SetupViewModel setup)
    {
        _setup = setup ?? throw new ArgumentNullException(nameof(setup));
        AddCommand = new RelayCommand(Add);
        RenameCommand = new RelayCommand(Rename);
        MoveUpCommand = new RelayCommand(() => Move(-1));
        MoveDownCommand = new RelayCommand(() => Move(1));
        RemoveCommand = new RelayCommand(Remove);
        ChangeButtonCommand = new RelayCommand(ChangeButton);
        SaveCommand = new AsyncRelayCommand(SaveAsync, ex => Failed(restore: false, ex));
        UndoCommand = new RelayCommand(Undo);
        RestoreCommand = new AsyncRelayCommand(RestoreAsync, ex => Failed(restore: true, ex));
        DetailsCommand = new RelayCommand(ToggleDetails);
        _startFromOpls = new RelayCommand(() => _setup.Files.FinishOpl(this));
        ShowInFilesCommand = new RelayCommand(() =>
        {
            if (Menu is { Paths: [var file, ..] } && _shown is { } shown)
            {
                _setup.ShowInFiles(file, Loadout.Bay.ListedPs2.Of(shown.Host, shown.Info));
            }
        });
        _setup.SnapshotChanged += OnSnapshotChanged;
        _setup.PropertyChanged += OnSetupChanged;
        CatchUp();
    }

    /// <summary>Add item… (PS2BBL: Add…), Insert too: the dialog, then the new item, selected, above the items kept at the bottom or at the end.</summary>
    public ICommand AddCommand { get; }

    /// <summary>Rename…, F2 too.</summary>
    public ICommand RenameCommand { get; }

    /// <summary>Move up, Alt+Up too; the moved item stays selected.</summary>
    public ICommand MoveUpCommand { get; }

    /// <summary>Move down, Alt+Down too.</summary>
    public ICommand MoveDownCommand { get; }

    /// <summary>Remove, Del too: no question, but before PS2BBL stops starting a launcher by itself; the next row is selected.</summary>
    public ICommand RemoveCommand { get; }

    /// <summary>PS2BBL's Change button…: the entry, with all its lines, to a free button.</summary>
    public ICommand ChangeButtonCommand { get; }

    /// <summary>Save…: asks first, then writes the menu shown. Ctrl+S too.</summary>
    public ICommand SaveCommand { get; }

    /// <summary>Undo changes: the menu shown as read.</summary>
    public ICommand UndoCommand { get; }

    /// <summary>Restore previous menu…: the version picker, then the version chosen written back.</summary>
    public ICommand RestoreCommand { get; }

    /// <summary>The heading's right-click: the menu's file on the Files tab.</summary>
    public ICommand ShowInFilesCommand { get; }

    /// <summary>Show details / Hide details: the details panel (P2, P11) opens or closes; it only shows, never writes.</summary>
    public ICommand DetailsCommand { get; }

    /// <summary>The link's words: "Show details", or "Hide details" while the panel is open (a link takes no access key; Tab reaches it).</summary>
    public string DetailsLabel => _detailsOpen ? "Hide details" : "Show details";

    /// <summary>
    /// True when there are details to show: for every menu, read-only ones too, and with no menu, for a launcher the PS2
    /// shows it has (<see cref="MenuDetails.WithoutMenu"/>), where the panel shows where Loadout looked.
    /// </summary>
    public bool HasDetails => ShowsMenu || (ShowsCard && WithoutMenu.Count > 0);

    /// <summary>True while the panel is open over a menu.</summary>
    public bool ShowDetails => _detailsOpen && ShowsMenu;

    /// <summary>True while the panel is open with no menu (the card's link and its read order).</summary>
    public bool ShowsCardDetails => _detailsOpen && ShowsCard && WithoutMenu.Count > 0;

    /// <summary>
    /// The panel's blocks for the menu shown and the row selected (<see cref="MenuDetails.Of"/>), or with no menu the read
    /// order of each launcher the PS2 shows it has; none while the panel is closed.
    /// </summary>
    public IReadOnlyList<DetailsBlock> Details =>
        !_detailsOpen ? []
        : Menu is { } menu && Session is { } session && _set is { } set && _shown is { } shown ? MenuDetails.Of(menu, set, shown, session, _selectedRow)
        : ShowsCard ? WithoutMenu
        : [];

    private IReadOnlyList<DetailsBlock> WithoutMenu => _set is { } set && _shown is { } shown ? MenuDetails.WithoutMenu(set, shown) : [];

    /// <summary>The Menu row's entries, each menu's <see cref="StartupMenu.ComboText"/> with " · 2 changes" while it has some.</summary>
    public IReadOnlyList<string> MenuChoices =>
        _set is { } set ? [.. set.Menus.Select(menu => MenuSession.ComboText(menu, SessionOf(menu)?.Changes ?? 0))] : [];

    /// <summary>The menu shown, by its place in <see cref="MenuChoices"/>; an entry that isn't one (as a list being replaced gives) is ignored.</summary>
    public int SelectedMenu
    {
        get => _selectedMenu;
        set
        {
            if (_set is not { } set || value < 0 || value >= set.Menus.Count || value == _selectedMenu)
            {
                return;
            }

            _selectedMenu = value;
            RefreshRestore();
            ShowMenu(Rows.Count > 0 ? 0 : -1);
        }
    }

    /// <summary>True with more than one menu: the Menu row shows.</summary>
    public bool ShowsMenuPicker => _set is { Menus.Count: > 1 };

    /// <summary>The menu shown, as read; null before the page's first read and while the PS2 has none.</summary>
    public StartupMenu? Menu => _set is { } set && _selectedMenu >= 0 && _selectedMenu < set.Menus.Count ? set.Menus[_selectedMenu] : null;

    /// <summary>The menu shown's session: its rows as edited and what can be done to each.</summary>
    public MenuSession? Session => Menu is { } menu ? SessionOf(menu) : null;

    /// <summary>The rows of the menu shown, as edited.</summary>
    public IReadOnlyList<MenuRow> Rows => Session?.Rows ?? [];

    /// <summary>The row selected, -1 for none.</summary>
    public int SelectedRow
    {
        get => _selectedRow;
        set
        {
            if (SetField(ref _selectedRow, value))
            {
                RaiseAll(RowState);
            }
        }
    }

    /// <summary>The changes of every menu not saved yet: the tab's dot and the questions.</summary>
    public int Changes => _sessions.Values.Sum(session => session.Changes);

    /// <summary>The sessions with changes that aren't saved.</summary>
    internal IReadOnlyList<MenuSession> Unsaved => [.. _sessions.Values.Where(session => session.Changes > 0)];

    /// <summary>The menus with changes, by their title, in the tab's order ("Free HDBoot's menu", 2); two of one title count as one.</summary>
    public IReadOnlyList<(string Menu, int Changes)> ChangesByMenu =>
        _set is { } set
            ? [.. set.Menus
                .Select(menu => (menu.Title, Changes: SessionOf(menu)?.Changes ?? 0))
                .Where(menu => menu.Changes > 0)
                .GroupBy(menu => menu.Title, StringComparer.Ordinal)
                .Select(group => (group.Key, group.Sum(menu => menu.Changes)))]
            : [];

    /// <summary>True while nothing runs on the page: the list, its toolbar and the save bar can be used.</summary>
    public bool IsIdle => _setup.IsIdle && !_busy;

    public bool ShowsMenu => Menu is not null;

    /// <summary>L2 or L3: the PS2 has no menu Loadout can change, and the tab's card says why.</summary>
    public bool ShowsCard => _set is { Menus.Count: 0 };

    public string CardHeadline => _set?.Card ?? string.Empty;

    public string CardDetail => _set?.CardDetail ?? string.Empty;

    /// <summary>True for PS2BBL's buttons: HOLD and STARTS, and Add…, Change button… and Remove.</summary>
    public bool IsButtons => Menu?.IsButtons ?? false;

    /// <summary>The heading, the menu's title in upper case: "FREE HDBOOT'S MENU".</summary>
    public string Heading => Menu?.Title.ToUpper(CultureInfo.InvariantCulture) ?? string.Empty;

    /// <summary>The menu's title, for screen readers, with what a right-click on it has.</summary>
    public string Title => Menu is { } menu ? menu.Title + ". " + Loadout.Cards.CardTexts.ShowInFilesHint : string.Empty;

    /// <summary>The heading's (i) for a menu on a memory card; null for none.</summary>
    public string? Tip => Text(Menu?.Tip);

    public bool HasTip => Tip is not null;

    /// <summary>The line under the heading: the file and its place, or why the menu is left as it is (L4 to L7) in its place.</summary>
    public string FileLine => Menu is { } menu ? menu.ReadOnly ?? menu.FileLine : string.Empty;

    /// <summary>True when <see cref="FileLine"/> is a warning (AppWarn): any reason but PSBBN's menu (L4).</summary>
    public bool FileLineIsWarning => Menu is { ReadOnly: not null, ReadOnlyIsWarning: true };

    /// <summary>The muted lines under it: the USB stick's, a menu switched off (L15), two files with different items (L17).</summary>
    public IReadOnlyList<string> Notes => Menu?.Notes ?? [];

    /// <summary>What the menu starts from a partition OPL left, with the button that points it at the one OPL uses (Core's <see cref="OplMenus.NotesOf"/>).</summary>
    public IReadOnlyList<MenuStartsLeft> StartsLeft
    {
        get
        {
            if (_shown is not { } shown || Menu is not { } menu)
            {
                return [];
            }

            var off = Loadout.Files.OplWays.MenusOff(!IsIdle, _setup.InstallsOnPs2, _setup.HasUnsavedEdits, _setup.FindsInOpl);
            return [.. OplMenus.NotesOf(shown, menu).Select(note => new MenuStartsLeft(note.Text, note.Button ?? string.Empty, off is null, off ?? note.Tip, _startFromOpls))];
        }
    }

    /// <summary>Whether one of those lines has the button.</summary>
    internal bool HasStartsLeft => StartsLeft.Any(line => line.Button.Length > 0);

    /// <summary>The list's empty text (L8), for a menu that can be changed.</summary>
    public string EmptyText => Session?.EmptyText ?? string.Empty;

    public bool ShowsEmptyText => Session is { CanEdit: true, Rows.Count: 0 };

    /// <summary>"_Add item…", or PS2BBL's "_Add…".</summary>
    public string AddLabel => IsButtons ? "_Add…" : "_Add item…";

    public bool CanAdd => IsIdle && Session is { CanAdd: true };

    /// <summary>Why Add is off (L9): the menu is full, or every button starts something; null for none.</summary>
    public string? AddTip => Text(Session?.AddWhy);

    public bool CanRename => IsIdle && !IsButtons && Session is { CanEdit: true } && Row is not null;

    public bool CanMoveUp => IsIdle && Session is { } session && session.CanMoveUp(_selectedRow);

    public bool CanMoveDown => IsIdle && Session is { } session && session.CanMoveDown(_selectedRow);

    public bool CanRemove => IsIdle && Session is { CanEdit: true } && Row is { RemoveEnabled: true };

    /// <summary>The refusal line beside the toolbar, while the row selected is the last way to start Loadout Bay; empty for none.</summary>
    public string RemoveWhy => Session is { CanEdit: true } && Row is { RemoveEnabled: false } row ? row.RemoveWhy : string.Empty;

    /// <summary>Remove's tooltip: the refusal while it can't, else what it takes out, naming the row ("Takes "wLaunchELF" out of this menu; …").</summary>
    public string? RemoveTip => RemoveWhy.Length > 0 ? RemoveWhy
        : Session is { CanEdit: true } && Row is { IsSeparator: false } row ? MenuTexts.RemoveTip(row, IsButtons)
        : null;

    public bool CanChangeButton => IsIdle && IsButtons && Session is { CanEdit: true, FreeButtons.Count: > 0 } && Row is not null;

    /// <summary>"Every button starts something already." while no button is free; null for none.</summary>
    public string? ChangeButtonTip => IsButtons && Session is { CanEdit: true, FreeButtons.Count: 0 } session ? Text(session.AddWhy) : null;

    // --- The save bar ---

    /// <summary>
    /// Restore previous menu… shows while the menu's files have a version to go back to, on the PS2 or on this PC; for a
    /// menu Loadout leaves as it is, only when <see cref="StartupMenu.Restorable"/>.
    /// </summary>
    public bool ShowsRestore => _offersRestore;

    /// <summary>
    /// "Restore previous menu…", naming its file's place ("Restore previous menu (hard disk)…") while the page shows
    /// P12's Restore of another menu's file, so two restores of different files never read alike.
    /// </summary>
    public string RestoreLabel => _setup.CutShort is { } find && Menu is { Paths.Count: > 0 } menu
        && !IsOplFile(find.Ps2Path) && !menu.Paths.Contains(find.Ps2Path, StringComparer.OrdinalIgnoreCase)
            ? SetupTexts.RestoreNamed(RestoreWords, menu.Paths[0])
            : RestoreWords;

    /// <summary>Restore previous menu… is off while this menu has changes, and while something runs.</summary>
    public bool CanRestore => _offersRestore && Session is { Changes: 0 } && IsIdle;

    /// <summary>"Save or undo your changes first." while this menu has changes; null for none.</summary>
    public string? RestoreToolTip => Session is { Changes: > 0 } ? SaveFirst : null;

    /// <summary>Save… is amber, and on, while the menu has changes it may save.</summary>
    public bool CanSave => Session?.CanSave ?? false;

    public bool CannotSave => !CanSave;

    public bool CanUndo => Session is { Changes: > 0 };

    /// <summary>"2 changes · Free HDBoot shows the menu the next time the PS2 starts.", or the refusal no control shows, in AppWarn.</summary>
    public string BarLine => Session?.BarLine ?? string.Empty;

    public bool BarLineIsWarning => Session?.BarLineIsWarning ?? false;

    public string UndoTip => IsButtons ? "Puts PS2BBL's buttons back as they were read from the PS2." : "Puts this menu back as it was read from the PS2.";

    public string SaveTip => IsButtons
        ? "Asks first, then saves these buttons in the file PS2BBL reads. Ctrl+S does too."
        : "Asks first, then saves this menu in the file its launcher reads. Ctrl+S does too.";

    private MenuRow? Row => _selectedRow >= 0 && _selectedRow < Rows.Count ? Rows[_selectedRow] : null;

    /// <summary>Drops the changes of every menu: the frame's Read again (P11) came with a new read.</summary>
    public void DropChanges()
    {
        foreach (var id in _sessions.Keys.ToList())
        {
            _sessions[id] = _sessions[id].Undo();
        }

        ShowAll(_selectedRow);
    }

    public void Dispose()
    {
        _setup.SnapshotChanged -= OnSnapshotChanged;
        _setup.PropertyChanged -= OnSetupChanged;
        (SaveCommand as IDisposable)?.Dispose();
        (RestoreCommand as IDisposable)?.Dispose();
    }

    // An empty tooltip or tip shows as an empty box: none instead.
    private static string? Text(string? text) => string.IsNullOrEmpty(text) ? null : text;

    private void ToggleDetails()
    {
        _detailsOpen = !_detailsOpen;
        RaiseAll([nameof(DetailsLabel), nameof(ShowDetails), nameof(ShowsCardDetails), nameof(Details)]);
    }

    // The picker's view of a version: the body names the files it puts back, and those of them there now that are kept;
    // the list says what it changes (P8a), the link shows its copy; a version that can't be restored keeps Restore off, and
    // the line under the picker says why.
    private QuestionView VersionView(RestoreVersion version, SetupSnapshot read, StartupMenu menu, int leftOut)
    {
        var lines = RestorePreview.Of(version, read, menu);
        return new QuestionView([.. lines.Select(line => line.Text)], string.Empty, false, version.Enabled)
        {
            Body = SetupRestore.Question([.. version.Files.Keys], read, menu: true, leftOut: leftOut, note: version.Note).Body,
            ItemTips = [.. lines.Select(line => line.Tip)],
            ItemHeadings = SetupViewModel.Headings(lines),
            Link = _setup.CopyLink(version),
            ChoiceNote = version.Why,
        };
    }

    // A name as the menu takes it: fitted (MenuNames.Fit), not refused, with a letter or a digit; null for none.
    private static string? Fitted(string typed)
    {
        var name = MenuNames.Fit(typed).Name;
        return MenuNames.Refusal(name) is null && name.Any(char.IsAsciiLetterOrDigit) ? name : null;
    }

    // PS2BBL's row of a button, after an edit gave it an entry.
    private static int RowOf(MenuSession session, string key)
    {
        var name = Ps2bblFile.ButtonName(key);
        return session.Rows.ToList().FindIndex(row => row.Name == name);
    }

    // The menu the tab shows after a read: the one it showed (by its files), else the one the PS2 shows at start-up.
    private static int Pick(StartupMenuSet set, StartupMenu? shown)
    {
        var menus = set.Menus.ToList();
        if (shown is not null)
        {
            var same = menus.FindIndex(menu => string.Equals(menu.Id, shown.Id, StringComparison.OrdinalIgnoreCase));
            if (same < 0 && shown.Paths.Count > 0)
            {
                same = menus.FindIndex(menu => menu.Paths.Contains(shown.Paths[0], StringComparer.OrdinalIgnoreCase));
            }

            if (same >= 0)
            {
                return same;
            }
        }

        var atStart = menus.FindIndex(menu => menu.ShownAtStartup);
        return atStart >= 0 ? atStart : menus.Count > 0 ? 0 : -1;
    }

    private MenuSession? SessionOf(StartupMenu menu) => _sessions.TryGetValue(menu.Id, out var session) ? session : null;

    private void RaiseAll(IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            OnPropertyChanged(name);
        }
    }

    // The menu shown changed, or its session: everything about it, then the row selected.
    private void ShowMenu(int row)
    {
        RaiseAll(MenuState);
        SetRow(row);
    }

    // The sessions changed: the Menu row's entries (whose list, replaced, the ComboBox follows with the menu shown), the
    // tab's changes for the frame, and the menu shown.
    private void ShowAll(int row)
    {
        OnPropertyChanged(nameof(MenuChoices));
        OnPropertyChanged(nameof(ShowsMenuPicker));
        OnPropertyChanged(nameof(SelectedMenu));
        OnPropertyChanged(nameof(Changes));
        OnPropertyChanged(nameof(ChangesByMenu));
        ShowMenu(row);
    }

    // The row selected, within the rows; raised even when it is the same, as the list was replaced.
    private void SetRow(int row)
    {
        _selectedRow = Rows.Count == 0 ? -1 : Math.Clamp(row, 0, Rows.Count - 1);
        OnPropertyChanged(nameof(SelectedRow));
        RaiseAll(RowState);
    }

    // An edit of the menu shown, on the session the dialog was opened on (a read that came meanwhile drops it): the new
    // session, then the row it selects.
    private void Edit(MenuSession session, Func<MenuSession, MenuSession> change, Func<MenuSession, int> select)
    {
        if (!IsIdle || Menu is not { } menu || !ReferenceEquals(Session, session))
        {
            return;
        }

        var next = change(session);
        _sessions[menu.Id] = next;
        ShowAll(select(next));
    }

    // Add item…: what it starts and its name; PS2BBL's Add…: a free button and what it starts.
    private void Add() => Add(null);

    /// <summary>Why a program at <paramref name="wirePath"/> on the PS2 can't be added to the menu shown; null where it can.</summary>
    internal string? WhyNotAdd(string wirePath) => MenuFromFile.Off(_set, Session, _shown, wirePath);

    /// <summary>
    /// "Add to the start-up menu…" on the Files tab: an app in OPL's APPS as Add item… offers it, with its name; any other program as "Another program on
    /// the PS2…", its path filled in and its name taken from the file. PS2BBL's button is asked for first. Nothing is saved.
    /// </summary>
    internal void AddProgram(string wirePath)
    {
        if (!IsIdle || Menu is not { } menu || Session is not { CanAdd: true } session || _shown is not { } shown || WhyNotAdd(wirePath) is not null
            || MenuFromFile.RowOf(wirePath) is not { } row)
        {
            return;
        }

        var choices = MenuSession.Choices(session.Edited, shown, Older(menu), _setup.SeveralPs2s());
        var app = MenuFromFile.ChoiceOf(choices, wirePath);
        if (!menu.IsButtons && app is { } at)
        {
            Add(at);
            return;
        }

        string? key = null;
        if (menu.IsButtons)
        {
            var keys = session.FreeButtons;
            var answer = _setup.Answer(new Question(
                MenuTexts.StartOnButton(app is { } known ? choices[known].Name : MenuFromFile.NameOf(wirePath)),
                string.Empty,
                app is null ? NextLabel : "_Add",
                "Cancel",
                Picker: new QuestionPicker("Hold", [.. keys.Select(Ps2bblFile.ButtonName)], 0, _ => new QuestionView([], string.Empty, false, true))));
            if (answer is null || answer.Option < 0 || answer.Option >= keys.Count)
            {
                return;
            }

            key = keys[answer.Option];
        }

        var choice = app is { } its ? choices[its] : null;
        var name = MenuFromFile.NameOf(wirePath);
        if (choice is null)
        {
            if (AskPaths(session, shown, name, key is null ? null : Ps2bblFile.ButtonName(key), row) is not { } paths)
            {
                return;
            }

            choice = MenuSession.AnotherProgram(paths, shown);
        }

        if (session.GuardRefusal(choice) is { } full)
        {
            _setup.Show(this, PageStatus.Warn(MenuTexts.NotAdded, full), log: false);
            return;
        }

        if (key is not null)
        {
            Edit(session, now => now.AddButton(key, choice), now => RowOf(now, key));
            return;
        }

        var place = session.AddPlace;
        Edit(session, now => now.Add(choice, name), _ => place);
    }

    // With at, the choice it opens on: a program of the Files tab.
    private void Add(int? at)
    {
        if (!IsIdle || Menu is not { } menu || Session is not { CanAdd: true } session || _shown is not { } shown)
        {
            return;
        }

        var choices = MenuSession.Choices(session.Edited, shown, Older(menu), _setup.SeveralPs2s());
        var note = MenuSession.ChoicesNote(session.Edited, shown);
        if (choices.Count == 0)
        {
            return;
        }

        if (menu.IsButtons)
        {
            AddButton(session, shown, choices, note);
            return;
        }

        // It opens on the first program not in the menu yet, so Add never offers a copy of an item there by default.
        var name = new NameBox();
        var where = MenuTexts.AddNoteFor(session);
        var first = at ?? MenuSession.FirstChoice(choices);
        var question = new Question(
            MenuTexts.AddTitle(menu),
            note.Length > 0 ? where + " " + note : where,
            "_Add",
            "Cancel",
            Picker: new QuestionPicker("Starts", [.. choices.Select(choice => choice.Text)], first, index => name.For(session.GuardRefusal(choices[index]), choices[index].IsAnotherProgram))
            {
                TextFor = index => choices[index].Name,
            },
            Text: new QuestionText("Name in the menu", choices[first].Name, 0) { Check = name.Check },
            PickerFirst: true)
        {
            NoteLink = AppsLink,
        };
        if (_setup.Answer(question) is not { } answer || answer.Option < 0 || answer.Option >= choices.Count || Fitted(answer.Text) is not { } fitted
            || session.GuardRefusal(choices[answer.Option]) is not null)
        {
            return;
        }

        // "Another program on the PS2…": its paths come from the paths dialog, which checks them on the PS2 first.
        var choice = choices[answer.Option];
        if (choice.IsAnotherProgram)
        {
            if (AskPaths(session, shown, fitted, button: null) is not { } paths)
            {
                return;
            }

            choice = MenuSession.AnotherProgram(paths, shown);
        }

        // The new item is selected where it went: above the items kept at the bottom, or last.
        var place = session.AddPlace;
        Edit(session, now => now.Add(choice, fitted), _ => place);
    }

    private void AddButton(MenuSession session, SetupSnapshot shown, IReadOnlyList<AddChoice> choices, string note)
    {
        var keys = session.FreeButtons;
        if (keys.Count == 0)
        {
            return;
        }

        var question = new Question(
            MenuTexts.AddTitle(session.Edited),
            note,
            "_Add",
            "Cancel",
            Items: [.. choices.Select(choice => choice.Text)],
            ChooseItem: true,
            Picker: new QuestionPicker("Hold", [.. keys.Select(Ps2bblFile.ButtonName)], 0, _ => new QuestionView([], string.Empty, false, true)))
        {
            ItemShow = item => choices[item].IsAnotherProgram
                ? new QuestionView([], MenuTexts.AnotherProgramNote, false, true, NextLabel)
                : new QuestionView([], string.Empty, false, true, "_Add"),
            NoteLink = AppsLink,
        };
        if (_setup.Answer(question) is not { Item: { } item } answer || item < 0 || item >= choices.Count || answer.Option < 0 || answer.Option >= keys.Count)
        {
            return;
        }

        var (key, choice) = (keys[answer.Option], choices[item]);
        if (choice.IsAnotherProgram)
        {
            if (AskPaths(session, shown, string.Empty, Ps2bblFile.ButtonName(key)) is not { } paths)
            {
                return;
            }

            choice = MenuSession.AnotherProgram(paths, shown);
        }

        if (session.GuardRefusal(choice) is { } full)
        {
            // PA7: the list Add… chooses from has no note of its own, so the refusal is the tab's news.
            _setup.Show(this, PageStatus.Warn(MenuTexts.NotAdded, full), log: false);
            return;
        }

        Edit(session, now => now.AddButton(key, choice), now => RowOf(now, key));
    }

    // "Apps" in the note of "Another program on the PS2…": it closes Add item… (or Add…) and opens the Apps page, where a
    // program on this PC goes onto the PS2.
    private QuestionLink AppsLink => new("Apps", _setup.ShowApps);

    // The paths dialog of "Another program on the PS2…" for the item named name, or PS2BBL's button: the values it closed
    // with, or null for Cancel. Values the 512 files' rule refuses (PA7) keep its button off there, with that refusal.
    // With first, its first row is filled: a program of the Files tab.
    private IReadOnlyList<string>? AskPaths(MenuSession session, SetupSnapshot shown, string name, string? button, PathRow? first = null)
    {
        var rules = new MenuPaths(session.Edited, shown, button, first?.Partition);
        var paths = new MenuPathsViewModel(
            rules,
            name,
            (rows, cancellationToken) => _setup.CheckPathsAsync(rules, rows, cancellationToken),
            values => session.GuardRefusal(MenuSession.AnotherProgram(values, shown)));
        if (first is not null)
        {
            paths.Fill(first);
        }

        return _setup.AskPaths(paths) ? paths.Result : null;
    }

    // The older versions of the menu's files on this PC, for Add item…'s older items; none when their records can't be read.
    private IReadOnlyList<(SetupCopy Copy, byte[] Content)> Older(StartupMenu menu)
    {
        try
        {
            return MenuSession.OlderVersions(_setup.Copies, menu, _shown?.Info.ConsoleKey);
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            return [];
        }
    }

    private void Rename()
    {
        if (!IsIdle || IsButtons || Session is not { CanEdit: true } session || Row is null)
        {
            return;
        }

        var row = _selectedRow;
        var current = session.ItemName(row);
        var name = new NameBox();
        // Its title names the item, and a muted line says what it starts.
        var typed = _setup.AskText(new Question(
            MenuTexts.RenameTitle(Rows[row].Name),
            MenuTexts.RenameLine(Rows[row].Starts),
            "_Rename",
            "Cancel",
            Text: new QuestionText("Name in the menu", current, 0) { Check = name.Check }));

        // The box shows the name fitted from the start: confirmed as it came, it changes nothing, so a name with colour
        // codes or accented letters isn't renamed to itself without them.
        if (typed is not null && Fitted(typed) is { } fitted
            && !string.Equals(fitted.Trim(), MenuNames.Fit(current).Name.Trim(), StringComparison.Ordinal))
        {
            Edit(session, now => now.Rename(row, fitted), _ => row);
        }
    }

    private void Move(int by)
    {
        if (!IsIdle || Session is not { } session || !(by < 0 ? session.CanMoveUp(_selectedRow) : session.CanMoveDown(_selectedRow)))
        {
            return;
        }

        var row = _selectedRow;
        Edit(session, now => now.Move(row, row + by), _ => row + by);
    }

    private void Remove()
    {
        if (!CanRemove || Session is not { } session || !StopAutoAgreed(session, _selectedRow))
        {
            return;
        }

        var row = _selectedRow;
        Edit(session, now => now.Remove(row), _ => row);
    }

    private void ChangeButton()
    {
        if (!CanChangeButton || Session is not { } session || !StopAutoAgreed(session, _selectedRow))
        {
            return;
        }

        var row = _selectedRow;
        var keys = session.FreeButtons;
        var answer = _setup.Answer(new Question(
            MenuTexts.ChangeButtonTitle(session.ItemName(row)),
            string.Empty,
            "_Change",
            "Cancel",
            Picker: new QuestionPicker("Hold", [.. keys.Select(Ps2bblFile.ButtonName)], 0, _ => new QuestionView([], string.Empty, false, true))));
        if (answer is null || answer.Option < 0 || answer.Option >= keys.Count)
        {
            return;
        }

        var key = keys[answer.Option];
        Edit(session, now => now.ChangeButton(row, key), now => RowOf(now, key));
    }

    // PS2BBL's No button entry that starts a launcher showing the menu seen at start-up: Remove and Change button… ask first.
    private bool StopAutoAgreed(MenuSession session, int row) =>
        !session.AsksBeforeChanging(row) || session.ChainedAt(row) is not { } chained
        || _setup.Confirm(SetupViewModel.AsQuestion(MenuTexts.StopAuto(chained)));

    private void Undo()
    {
        if (IsIdle && Menu is { } menu && Session is { Changes: > 0 } session)
        {
            _sessions[menu.Id] = session.Undo();
            ShowAll(_selectedRow);
        }
    }

    // Takes a read of the PS2: each menu's session over it, the one named fresh starting again, the others keeping their
    // edits when their files didn't change (MenuSession.Rebase); the menu shown stays when it is still there.
    private void Take(SetupSnapshot snapshot, string? fresh = null)
    {
        var shown = Menu;
        var row = _selectedRow;
        var set = StartupMenus.Of(snapshot);
        var sessions = set.Menus.ToDictionary(
            menu => menu.Id,
            menu => _sessions.TryGetValue(menu.Id, out var was) && !string.Equals(menu.Id, fresh, StringComparison.OrdinalIgnoreCase)
                ? was.Rebase(menu, snapshot)
                : MenuSession.From(menu, snapshot),
            StringComparer.OrdinalIgnoreCase);
        _sessions.Clear();
        foreach (var (id, session) in sessions)
        {
            _sessions[id] = session;
        }

        _set = set;
        _shown = snapshot;
        _selectedMenu = Pick(set, shown);
        RefreshRestore();
        var same = shown is not null && Menu is { } now && string.Equals(now.Id, shown.Id, StringComparison.OrdinalIgnoreCase);
        ShowAll(same ? row : 0);
    }

    // The page read the PS2 again (Connect again, the other tab's save, Put Loadout Bay on the hard disk…): the sessions
    // go over the new read. During this tab's own save, the save's end decides.
    private void OnSnapshotChanged(object? sender, EventArgs e)
    {
        if (_busy)
        {
            return;
        }

        CatchUp();
    }

    private void OnSetupChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(SetupViewModel.IsIdle))
        {
            RaiseIdle();
        }

        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(SetupViewModel.CutShort))
        {
            OnPropertyChanged(nameof(RestoreLabel));
        }

        // The second as a game's install begins and ends.
        if (e.PropertyName is nameof(SetupViewModel.HasUnsavedEdits) or nameof(SetupViewModel.CanConnect) or nameof(SetupViewModel.FindsInOpl))
        {
            OnPropertyChanged(nameof(StartsLeft));
        }
    }

    // OPL's own settings files, whose P12 Restore isn't this tab's.
    private static bool IsOplFile(string path) =>
        Loadout.Apps.LauncherConfigs.FileName(path) is var name
        && (string.Equals(name, OplFiles.SettingsName, StringComparison.OrdinalIgnoreCase) || string.Equals(name, OplFiles.NetworkName, StringComparison.OrdinalIgnoreCase));

    private void RaiseIdle()
    {
        OnPropertyChanged(nameof(IsIdle));
        RaiseAll([nameof(CanAdd), nameof(CanRestore), nameof(StartsLeft), .. RowState]);
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        RaiseIdle();
    }

    // Whether the menu's files have a version to go back to. A menu Loadout leaves as it is offers one only when a file fails
    // the strict parse or lacks its version line (StartupMenu.Restorable); a store that can't be read offers none.
    private void RefreshRestore()
    {
        var offers = false;
        if (_setup.Snapshot is { } read && Menu is { } menu && (menu.ReadOnly is null || menu.Restorable))
        {
            try
            {
                offers = SetupRestore.Offered(read, menu.Paths, _setup.Copies);
            }
            catch (Microsoft.Data.Sqlite.SqliteException)
            {
                offers = false;
            }
        }

        _offersRestore = offers;
        OnPropertyChanged(nameof(ShowsRestore));
        OnPropertyChanged(nameof(CanRestore));
    }

    // The read the save ended with, when the page read the PS2 again after it; null when that read failed.
    private SetupSnapshot? ReadAfter(SetupSnapshot before) => _setup.Snapshot is { } now && !ReferenceEquals(now, before) ? now : null;

    // A save or a restore that threw: its menu's "wasn't saved" or "wasn't restored" with the message.
    private void Failed(bool restore, Exception ex)
    {
        var failed = new SaveResult(SaveOutcome.Failed, ex.Message, null);
        var (headline, detail) = Menu is not { } menu ? ("The start-up menu wasn't saved", ex.Message)
            : restore ? MenuTexts.NotRestored(failed, menu, new Dictionary<string, byte[]?>())
            : MenuTexts.NotSaved(failed, menu, new Dictionary<string, byte[]?>());
        _setup.Show(this, PageStatus.Error(headline, detail));
    }

    /// <summary>Saves every menu with changes, each shown first and by its own question; the first that isn't saved ends it.</summary>
    internal async Task SaveEveryMenuAsync()
    {
        for (var changed = Unsaved; changed.Count > 0; changed = Unsaved)
        {
            var id = changed[0].Menu.Id;
            SelectedMenu = _set?.Menus.ToList().FindIndex(menu => string.Equals(menu.Id, id, StringComparison.OrdinalIgnoreCase)) ?? -1;
            await SaveAsync();
            if (Unsaved.Any(left => string.Equals(left.Menu.Id, id, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }
        }
    }

    // Save…: the question, then the menu shown written (both files with "Save writes both"), then the sessions over the
    // read after it, and the outcome.
    private async Task SaveAsync()
    {
        if (_busy || Menu is not { } menu || Session is not { CanSave: true } session || _shown is not { } shown
            || _setup.Snapshot is not { } read || !_setup.HasRead || !_setup.IsIdle || _setup.BayIsBusy())
        {
            return;
        }

        var files = session.Files();
        if (files.Count == 0 || !_setup.Confirm(SetupViewModel.AsQuestion(MenuTexts.Save(session, menu, shown))))
        {
            return;
        }

        // While the question was open, the page may have read again (the sessions then follow that read) or another page
        // started using Loadout Bay (BayIsBusy says so): nothing is written, and the status says why.
        if (ReadMeanwhile(session, read))
        {
            var kept = Session is { Changes: > 0 } now && string.Equals(now.Menu.Id, menu.Id, StringComparison.OrdinalIgnoreCase);
            var (headline, detail) = MenuTexts.NotSavedMeanwhile(menu, kept);
            _setup.Show(this, PageStatus.Warn(headline, detail));
            return;
        }

        if (_setup.BayIsBusy())
        {
            return;
        }

        SetBusy(true);
        try
        {
            var result = await _setup.SaveAsync(new SaveRequest(files, NewCardFolder: false, Restore: false), MenuTexts.Saving(menu));
            var after = ReadAfter(read);
            switch (result.Outcome)
            {
                case SaveOutcome.Saved:
                    // When the read after it failed, the tab shows the PS2 as saved.
                    Take(after ?? read.With(files), fresh: menu.Id);
                    var (saved, then) = MenuTexts.Saved(menu);
                    _setup.Show(this, PageStatus.Ok(saved, then));
                    break;
                case SaveOutcome.ChangedOnPs2:
                    // L12: nothing is merged; the menu starts again from the file as it is now.
                    Take(after ?? result.Reread ?? read, fresh: menu.Id);
                    var (changed, again) = MenuTexts.ChangedOnPs2(menu);
                    _setup.Show(this, PageStatus.Warn(changed, again), log: false);
                    break;
                case SaveOutcome.Cancelled:
                    // Cancel while it waited for Loadout Bay: nothing was sent, nor read again, and the menu keeps its
                    // changes as they are.
                    var (cancelled, kept) = MenuTexts.NotSaved(result, menu, files);
                    _setup.Show(this, PageStatus.Warn(cancelled, kept));
                    break;
                default:
                    // The changes stay over the read after it while the menu's files are as they were.
                    if (after is not null)
                    {
                        Take(after);
                    }

                    var (headline, detail) = MenuTexts.NotSaved(result, menu, files);
                    _setup.Show(this, result.Outcome is SaveOutcome.PlaceGone or SaveOutcome.OtherPs2 ? PageStatus.Warn(headline, detail) : PageStatus.Error(headline, detail), log: false);
                    break;
            }

            _read = _setup.Snapshot;
        }
        finally
        {
            Ended();
        }
    }

    // Restore previous menu…: the versions, the picker, then the version chosen written back as a save is (L14).
    private async Task RestoreAsync()
    {
        if (_busy || !CanRestore || Menu is not { } menu || _setup.Snapshot is not { } read || !_setup.HasRead || _setup.BayIsBusy())
        {
            return;
        }

        RestoreList? list;
        SetBusy(true);
        try
        {
            list = await _setup.VersionsAsync(menu.Paths, SetupRestore.MenuReadable(menu));
        }
        catch (Exception ex) when (ex is LoadoutBayException or Microsoft.Data.Sqlite.SqliteException)
        {
            // Nothing was tried yet: the versions, on the PS2 or in the copies' records on this PC, couldn't be read.
            var (failed, why) = ex is LoadoutBayException { Unreachable: true } ? SetupTexts.CantReach(read.Host) : MenuTexts.VersionsFailed(menu, ex.Message);
            _setup.Show(this, PageStatus.Error(failed, why) with { LogPath = (ex as LoadoutBayException)?.LogNote });
            return;
        }
        finally
        {
            Ended();
        }

        if (list is null)
        {
            // Cancel while the read waited for Loadout Bay: nothing was read, and nothing changed.
            var (stopped, nothing) = SetupTexts.NothingRestored;
            _setup.Show(this, PageStatus.Warn(stopped, nothing));
            return;
        }

        var (versions, leftOut) = list;
        if (versions.Count == 0)
        {
            var (none, why) = MenuTexts.NoVersions(menu);
            _setup.Show(this, PageStatus.Idle(none, why));
            return;
        }

        // While the picker is open the tab isn't busy, so a read of the page that comes meanwhile is taken as any other.
        var session = Session;
        // Where only copies that may be another PS2's can go back, nothing is chosen, and Restore is off until something is.
        var first = SetupRestore.DefaultChoice(versions);
        var question = SetupViewModel.AsQuestion(SetupRestore.Question([.. versions[Math.Max(0, first)].Files.Keys], read, menu: true, leftOut: leftOut)) with
        {
            Picker = new QuestionPicker(SetupRestore.PickerLabel, [.. versions.Select(version => version.Label)], first, index => VersionView(versions[index], read, menu, leftOut))
            {
                Enabled = [.. versions.Select(version => version.Enabled)],
                Placeholder = first < 0 ? SetupRestore.ChooseOne : null,
                ItemsHeading = RestorePreview.Heading,
                ItemLines = RestorePreview.ShownLines,
            },
        };
        if (_setup.Answer(question) is not { } answer || answer.Option < 0 || answer.Option >= versions.Count || !versions[answer.Option].Enabled)
        {
            return;
        }

        // The versions were judged on the read before the picker: one that came meanwhile stops it, as does another page
        // using Loadout Bay (BayIsBusy says so).
        if (session is null || ReadMeanwhile(session, read))
        {
            _setup.Show(this, PageStatus.Warn(MenuTexts.NotRestoredMeanwhile.Headline, MenuTexts.NotRestoredMeanwhile.Detail));
            return;
        }

        if (_setup.BayIsBusy())
        {
            return;
        }

        var chosen = versions[answer.Option];
        SetBusy(true);
        try
        {
            var result = await _setup.SaveAsync(new SaveRequest(chosen.Files, NewCardFolder: false, Restore: true), MenuTexts.Restoring(menu, [.. chosen.Files.Keys]));
            var after = ReadAfter(read);
            if (result.Outcome == SaveOutcome.Saved)
            {
                Take(after ?? read.With(chosen.Files), fresh: menu.Id);
                var (restored, then) = MenuTexts.Restored(menu, chosen);
                _setup.Show(this, PageStatus.Ok(restored, then));
            }
            else
            {
                if ((after ?? result.Reread) is { } now)
                {
                    Take(now, fresh: result.Outcome == SaveOutcome.ChangedOnPs2 ? menu.Id : null);
                }

                // A Cancel while it waited for Loadout Bay sent nothing; SetupSaver logged no line for it, so this one is.
                var (headline, detail) = MenuTexts.NotRestored(result, menu, chosen.Files);
                var cancelled = result.Outcome == SaveOutcome.Cancelled;
                _setup.Show(this, result.Outcome is SaveOutcome.ChangedOnPs2 or SaveOutcome.PlaceGone or SaveOutcome.OtherPs2 || cancelled ? PageStatus.Warn(headline, detail) : PageStatus.Error(headline, detail), log: cancelled);
            }

            _read = _setup.Snapshot;
        }
        finally
        {
            Ended();
        }
    }

    // True when the page read the PS2 again since the question was asked over read, or is reading it: the sessions follow
    // the new read (CatchUp), so what was asked about is no longer what would be written.
    private bool ReadMeanwhile(MenuSession session, SetupSnapshot read)
    {
        CatchUp();
        return !ReferenceEquals(Session, session) || !ReferenceEquals(_setup.Snapshot, read) || !_setup.IsIdle;
    }

    // A save, a restore or the versions' read is over: the tab is free again, takes a read that came while it was busy,
    // and looks again for versions to restore.
    private void Ended()
    {
        SetBusy(false);
        CatchUp();
        RefreshRestore();
    }

    // A read of the page the tab hasn't taken (one that came while it was busy, or before the tab was made).
    private void CatchUp()
    {
        if (_setup.Snapshot is { } now && !ReferenceEquals(now, _read))
        {
            _read = now;
            Take(now);
        }
    }

    // The name box of Add item… and Rename…: fitted as it is typed or pasted (TypedName, the box then showing the name
    // fitted), with the muted note of every change in the name shown, from what was typed, and none when nothing was
    // changed; a name starting with "$" refused with its line; an empty name keeps the button off with no line. The
    // picker's view of Add item… says the same as the box.
    private sealed class NameBox
    {
        private TypedName _typed = TypedName.Empty;
        private string _note = string.Empty;
        private bool _refused;
        private bool _can = true;

        // The program chosen's refusal (PA7, MenuSession.GuardRefusal), which keeps Add off whatever the name.
        private string? _full;

        // "Another program on the PS2…" chosen: the button reads "_Next…", and its note goes right under the Starts box.
        private bool _another;

        public QuestionView View => new([], Note, _full is not null || _refused, _full is null && _can, Label)
        {
            ChoiceNote = _another && _full is null ? MenuTexts.AnotherProgramNote : string.Empty,
        };

        private string Note => _full ?? _note;

        private string Label => _another ? NextLabel : "_Add";

        // The view for the program chosen, with its refusal.
        public QuestionView For(string? full, bool another)
        {
            _full = full;
            _another = another;
            return View;
        }

        public QuestionTextView Check(string box)
        {
            _typed = _typed.Edit(box);
            var name = _typed.Name;
            var refusal = MenuNames.Refusal(name);
            _refused = refusal is not null;
            _note = refusal ?? _typed.Note;
            _can = refusal is null && name.Any(char.IsAsciiLetterOrDigit);
            return new QuestionTextView(Note, _full is not null || _refused, _full is null && _can, _another ? NextLabel : null) { Replace = name == box ? null : name };
        }
    }
}
