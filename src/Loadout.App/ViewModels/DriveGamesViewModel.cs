using Loadout.Bay;
using Loadout.Cards;
using Loadout.Library;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using Loadout.Core;
using Loadout.Drives;
using Loadout.Images;
using Loadout.Vmc;

namespace Loadout.App;

/// <summary>
/// Installed Games for a drive the target picker names: the games in its DVD and CD folders (and split games in
/// ul.cfg), read on this PC. As for the PS2: Remove… deletes the picked games
/// for good with their artwork and settings files, their memory cards kept; Give memory cards… gives each a card; the
/// details panel changes one game's title (its file's name, as its loader lists it) and OPL's modes (its CFG file).
/// Nothing is changed while Loadout writes to the drive.
/// </summary>
public sealed class DriveGamesViewModel : ObservableObject, IDisposable, IFindsGames
{
    private const int ModeCount = 8;

    private readonly OperationLog _log;
    private readonly Func<Question, bool> _confirm;
    private readonly Func<Question, int?> _choose;
    private readonly Func<DriveSetup?> _setup;
    private readonly Func<DriveTarget, bool> _writing;
    private readonly AsyncRelayCommand _read;

    // The drive whose games are listed, as it was read; null while they aren't.
    private DriveTarget? _readDrive;
    private readonly RelayCommand _remove;
    private readonly RelayCommand _giveCards;
    private readonly RelayCommand _save;
    private readonly RelayCommand _revert;
    private DriveTarget? _drive;
    private PageStatus _status = PageStatus.Idle("No drive picked");
    private PageStatus? _news;
    private DriveGame? _selected;
    private DriveGame[] _selection = [];

    // By what tells a drive from another (DriveTarget.Key), what waits for its list to be read again, or for the drive to be plugged in again.
    private readonly Dictionary<string, Held> _held = new(StringComparer.Ordinal);

    // The change that runs to a drive's games, and how far it is: another drive may be looked at meanwhile, and that one again.
    private (string Drive, PageStatus Status)? _progress;

    // OPL's settings of the games listed, by disc ID, read with them; null for one whose file can't be read.
    private IReadOnlyDictionary<string, OplModes?> _settings = new Dictionary<string, OplModes?>();
    private CancellationTokenSource? _reading;
    private bool _working;
    private string _editorTitle = string.Empty;
    private byte _modes;
    private string _editStatus = string.Empty;
    private bool _editFailed;

    /// <param name="setup">How the PS2 reads the picked drive (its loader names files; its device decides cards).</param>
    /// <param name="writing">True while Loadout writes to the drive elsewhere (an install, artwork, NHDDL, Prepare).</param>
    public DriveGamesViewModel(
        OperationLog log,
        Func<Question, bool> confirm,
        Func<Question, int?> choose,
        Func<DriveSetup?> setup,
        Func<DriveTarget, bool> writing)
    {
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _confirm = confirm ?? throw new ArgumentNullException(nameof(confirm));
        _choose = choose ?? throw new ArgumentNullException(nameof(choose));
        _setup = setup ?? throw new ArgumentNullException(nameof(setup));
        _writing = writing ?? throw new ArgumentNullException(nameof(writing));
        _read = new AsyncRelayCommand(() => _drive is { } drive ? ShowAsync(drive) : Task.CompletedTask);
        _remove = new RelayCommand(() => _ = RemoveAsync(), () => CanRemove);
        _giveCards = new RelayCommand(() => _ = GiveCardsAsync(), () => CanGiveCards);
        _save = new RelayCommand(() => _ = SaveEditAsync(), () => CanSave);
        _revert = new RelayCommand(Revert, () => IsDirty);
        Several = new SeveralGamesViewModel(hasTransfer: false, SaveSeveralAsync);
        for (var mode = 1; mode <= ModeCount; mode++)
        {
            var choice = new CompatibilityModeChoice(mode);
            choice.PropertyChanged += (_, _) => OnEdited();
            CompatibilityModes.Add(choice);
        }

        Find = new FindGameViewModel(Games, NamesOf, GamesTexts.FindFilesTip, OnFound, () => Several.IsDirty ? _selection : IsDirty ? [_selected!] : []);
    }

    /// <summary>Every game on the drive, whatever <see cref="Find"/> hides.</summary>
    public ObservableCollection<DriveGame> Games { get; } = new();

    /// <summary>Find a game, over this list, by its files' names too. What it hides leaves the selection, so nothing acts on it.</summary>
    public FindGameViewModel Find { get; }

    // Two split games may share a file, ul.cfg.
    private static FindableGame NamesOf(object row) =>
        row is DriveGame game ? new(KeyOf(game), game.Title, game.DiscId, game.FileName) : new(string.Empty, null, null);

    private static string KeyOf(DriveGame game) => game.RelativePath + "|" + game.DiscId;

    // With the window's list the hidden rows have left the selection already, and it has told the page.
    private void OnFound()
    {
        var shown = Find.Among(_selection);
        if (shown.Length != _selection.Length)
        {
            SetSelection(shown);
        }

        if (_selected is { } game && !Find.Shows(game))
        {
            SelectedGame = shown.FirstOrDefault();
        }

        OnPropertyChanged(nameof(Summary));
    }

    /// <summary>Reads the drive's games again (the button and F5).</summary>
    public ICommand ReadCommand => _read;

    /// <summary>Deletes the picked games from the drive (the button, the row menu and Del).</summary>
    public ICommand RemoveCommand => _remove;

    public ICommand GiveCardsCommand => _giveCards;

    public ICommand SaveEditCommand => _save;

    public ICommand RevertCommand => _revert;

    /// <summary>Raised after a change to the drive's games, so the picker shows its free space again.</summary>
    public event EventHandler? Changed;

    public PageStatus Status
    {
        get => _status;
        private set => SetField(ref _status, value);
    }

    public DriveGame? SelectedGame
    {
        get => _selected;
        set
        {
            if (SetField(ref _selected, value))
            {
                LoadEditor(value);
            }
        }
    }

    public bool HasGames => Games.Count > 0;

    /// <summary>The page header's summary, such as "3 GAMES"; empty while its games aren't read. The drive's free room is in the picker under it.</summary>
    public string Summary => _readDrive is null ? string.Empty : GamesTexts.Games(Games.Count, Find.Found);

    /// <summary>Amber until the drive's games are read, and after a read that failed; then a plain button, as Connect again is.</summary>
    public bool ReadIsPrimary => _readDrive is null;

    public string EmptyHeadline => _drive?.Problem is not null ? "The PS2 can't read this drive" : "No games on this drive";

    public string EmptyDetail => _drive?.ProblemToPrepare
        ?? "OPL and NHDDL look for games in its DVD and CD folders. Add games on Install and install them to this drive.";

    /// <summary>True while the picked games can be removed: nothing else writes to the drive.</summary>
    public bool CanRemove => Free && _selection.Length > 0;

    /// <summary>True while a picked game can get a memory card the drive's device and settings don't already give it.</summary>
    public bool CanGiveCards => Free && _setup() is { } setup && DriveMemoryCards.GivesCards(setup)
        && _selection.Any(game => game.DiscId.Length > 0 && (setup.Loader != DriveLoader.Nhddl || game.NhddlFileName is not null));

    /// <summary>What Give memory cards… does, or why it is off.</summary>
    public string GiveCardsTip => CanGiveCards ? GamesTexts.DriveGiveCardsTip
        : _drive is not null && !Free ? GamesTexts.DriveBeingWritten
        : _setup() is { } setup && !DriveMemoryCards.GivesCards(setup) ? GamesTexts.DeviceGivesCards
        : _selection.Length == 0 ? GamesTexts.GiveCardsSelectFirst
        : _selection.All(game => game.DiscId.Length == 0) ? GamesTexts.NoCardWithoutId
        : GamesTexts.NoCardForNhddl;

    /// <summary>True while one game with a disc ID is picked: its title and modes can be changed.</summary>
    public bool CanEdit => Free && _selection.Length == 1 && _selected is { DiscId.Length: > 0 };

    /// <summary>OPL's modes: for drives OPL reads (NHDDL keeps its own settings).</summary>
    public bool CanEditModes => CanEdit && ForOpl;

    private bool ForOpl => _setup()?.Loader != DriveLoader.Nhddl;

    /// <summary>What the modes are for, or why they are off on a drive for NHDDL alone.</summary>
    public string ModesTip => ForOpl ? GamesTexts.ModesTip : "OPL's compatibility modes. NHDDL keeps its own settings, so a drive set up for NHDDL alone has none.";

    /// <summary>GAME DETAILS with several games selected: their modes, on a drive OPL reads.</summary>
    public SeveralGamesViewModel Several { get; }

    /// <summary>True while the details panel has fields to change: one game's, or those of several (<see cref="Several"/>).</summary>
    public bool HasFields => CanEdit || Several.IsShown;

    /// <summary>True while one game is selected, also one that can't be changed, or several that can: the details panel's heading then names its file, or says how many.</summary>
    public bool NamesGame => (_selection.Length == 1 && _selected is not null) || Several.IsShown;

    public string GameLine => _selection.Length > 1 ? GamesTexts.Count(_selection.Length) + (LeftOut() is { Count: > 0 } left ? " · " + GamesTexts.NotFor(left) : string.Empty)
        : _selected?.RelativePath ?? string.Empty;

    /// <summary>The whole of it, as a path can be cut; of several games those left out and why, null for none.</summary>
    public string? GameLineTip => _selection.Length > 1 ? GamesTexts.NotForTip(LeftOut()) : GameLine;

    // Games whose image names no disc ID have no settings file: the change of several leaves them out by itself, as on the PS2.
    private static bool CanChange(DriveGame game) => game.DiscId.Length > 0;

    private List<LeftOutGame> LeftOut() => [.. _selection.Where(game => !CanChange(game)).Select(game => new LeftOutGame(game.Title, WhyLeftOut.NoDiscId))];

    /// <summary>A split game's name in ul.cfg holds 32 characters; a file's, 160.</summary>
    public int TitleMaxLength => _selected?.IsUsbExtreme == true ? UsbExtreme.NameMax : DriveGameNames.TitleMax;

    public string EditorHint => _selection.Length switch
    {
        0 => GamesTexts.SelectAGame,
        > 1 when !ForOpl => "Select one game to change its title. Remove… and Give memory cards… act on all the selected games.",
        > 1 when !_selection.Any(CanChange) => GamesTexts.NoneCanBeChanged(LeftOut()),
        > 1 when _drive is { } drive && _writing(drive) => "Loadout is writing to the drive. Change the games once it has finished.",
        > 1 => string.Empty,
        _ when _selected is { DiscId.Length: 0 } => GamesTexts.WhyNotChanged(WhyLeftOut.NoDiscId, several: false),
        _ when _drive is { } drive && _writing(drive) => "Loadout is writing to the drive. Change the game once it has finished.",
        _ => string.Empty,
    };

    public ObservableCollection<CompatibilityModeChoice> CompatibilityModes { get; } = new();

    public string EditorTitle
    {
        get => _editorTitle;
        set
        {
            if (SetField(ref _editorTitle, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(TitleIsBlank));
                OnPropertyChanged(nameof(DetailsHelp));
                OnPropertyChanged(nameof(DetailsHelpIsError));
                OnEdited();
            }
        }
    }

    public bool TitleIsBlank => EditorTitle.Trim().Length == 0;

    public bool IsDirty => _selected is { } game && (EditorTitle.Trim() != game.Title || (CanEditModes && EditorModes() != _modes));

    // What was typed or ticked for the one game selected and not saved, also while a save of it runs; null for none.
    private Typed? Unsaved()
    {
        if (_selected is not { } game || _selection.Length > 1)
        {
            return null;
        }

        var typed = new Typed(EditorTitle.Trim() == game.Title ? null : EditorTitle, ForOpl && EditorModes() != _modes ? EditorModes() : null);
        return typed is { Title: null, Modes: null } ? null : typed;
    }

    public bool CanSave => CanEdit && IsDirty && !TitleIsBlank;

    /// <summary>The details panel's line: what the title typed becomes as a file's name, the last save's result, or when a game needs modes at all.</summary>
    public string DetailsHelp => TitleBecomes is { Length: > 0 } becomes ? becomes
        : _editStatus.Length > 0 ? _editStatus
        : CanEditModes ? GamesTexts.ModesNeeded : string.Empty;

    // Only of a title that was changed; a split game's stands in ul.cfg, which holds these signs.
    private string TitleBecomes => _drive is { } drive && _selected is { IsUsbExtreme: false } game && EditorTitle.Trim() != game.Title
        ? InstallTexts.TitleBecomes(drive.Letter, EditorTitle.Trim())
        : string.Empty;

    public bool DetailsHelpIsError => _editFailed && TitleBecomes.Length == 0;

    /// <summary>True while a removal, a save or new memory cards are being written to the drive.</summary>
    public bool IsWorking => _working;

    /// <summary>The drive whose games are being changed, by name and letter; empty while none are.</summary>
    public string WorkingOn { get; private set; } = string.Empty;

    /// <summary>That drive's root.</summary>
    public string WorkingRoot { get; private set; } = string.Empty;

    private bool Free => !_working && _drive is { } drive && !_writing(drive);

    /// <summary>Takes the list's picked rows (its SelectedItems can't be bound); none that Find a game hides.</summary>
    public void SetSelection(IReadOnlyList<DriveGame> selected)
    {
        _selection = Find.Among(selected ?? []);
        ShowSeveral();
        Notify();
    }

    /// <summary>Selects these games in the list, whose SelectedItems can't be bound; the list on the screen sets it, null while there is none.</summary>
    public Action<IReadOnlyList<DriveGame>>? SelectInList { get; set; }

    /// <summary>Selects the several games selected before in a list just made with its page, their change with them; false where there were none or one.</summary>
    public bool SelectSeveralAgain()
    {
        if (_selection.Length < 2)
        {
            return false;
        }

        SelectSeveral(_selection, Several.Change);
        return true;
    }

    private void SelectSeveral(IReadOnlyList<DriveGame> games, SettingsChange change)
    {
        foreach (var game in games)
        {
            Find.MustShow(game);
        }

        SelectInList?.Invoke(games);
        if (!_selection.SequenceEqual(games))
        {
            SelectedGame = games[0];
            SetSelection(games);
        }

        ShowSeveral();
        Several.Hold(change);
    }

    // The games selected before, those of them that are still there, with what was changed and not saved.
    private void SelectAgain(Held held)
    {
        var games = Games.Where(game => held.Games.Contains(KeyOf(game))).ToList();
        if (games.Count > 1)
        {
            SelectSeveral(games, held.Change);
        }
        else if (games is [var alone] && (held.Typed is not null || Find.Shows(alone)))
        {
            Find.MustShow(alone);
            SelectedGame = alone;
            if (_selection is not [var now] || now != alone)
            {
                SetSelection([alone]);
            }

            if (held.Typed is { } typed)
            {
                EditorTitle = typed.Title ?? EditorTitle;
                ShowModes(typed.Modes ?? _modes);
                SetEditStatus(GamesTexts.StillHere, failed: false);
            }
        }
    }

    /// <summary>Tells the buttons to ask again (something started or stopped writing to the drive).</summary>
    public void Notify()
    {
        OnPropertyChanged(nameof(CanRemove));
        OnPropertyChanged(nameof(CanGiveCards));
        OnPropertyChanged(nameof(GiveCardsTip));
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(CanEditModes));
        OnPropertyChanged(nameof(ModesTip));
        Several.IsShown = Free && _selection.Length > 1 && EditorHint.Length == 0;
        OnPropertyChanged(nameof(HasFields));
        OnPropertyChanged(nameof(NamesGame));
        OnPropertyChanged(nameof(GameLine));
        OnPropertyChanged(nameof(GameLineTip));
        OnPropertyChanged(nameof(EditorHint));
        OnPropertyChanged(nameof(TitleMaxLength));
        OnPropertyChanged(nameof(DetailsHelp));
        OnEdited();
        if (!_working && _readDrive is { } read && (Status == ReadLine(read, written: true) || Status == ReadLine(read, written: false)))
        {
            // The list's own line, which nothing else took the place of.
            Status = ReadLine(read, _writing(read));
        }

        _remove.RaiseCanExecuteChanged();
        _giveCards.RaiseCanExecuteChanged();
    }

    /// <summary>Shows a drive and reads its games, off the window's thread.</summary>
    public async Task ShowAsync(DriveTarget drive)
    {
        ArgumentNullException.ThrowIfNull(drive);
        _reading?.Cancel();
        _reading?.Dispose();
        var reading = _reading = new CancellationTokenSource();
        if (_drive is { } shown)
        {
            // What was changed and not saved goes with the list: it waits for this drive's next one, and so does what is selected where the same drive is
            // read again.
            var typed = Several.IsDirty ? null : Unsaved();
            if (Several.IsDirty || typed is not null || (shown.Key == drive.Key && _selection.Length > 0))
            {
                _held[shown.Key] = new([.. (typed is null ? _selection : [_selected!]).Select(KeyOf)], Several.Change, _held.GetValueOrDefault(shown.Key)?.News, typed);
            }
        }

        if (_drive?.Key != drive.Key)
        {
            (_news, _readDrive) = (null, null);
        }

        _drive = drive;
        Games.Clear();
        SelectedGame = null;
        SetSelection([]);
        ListChanged();
        if (drive.ProblemToPrepare is { } problem)
        {
            Status = PageStatus.Warn("The PS2 can't read " + drive.Name + " (" + drive.Letter + ")", problem);
            return;
        }

        Status = ProgressOn(drive) ?? PageStatus.Busy("Reading " + drive.Name + " (" + drive.Letter + ")");
        try
        {
            var (games, settings) = await Task.Run(
                () =>
                {
                    var found = DriveGameScanner.Scan(drive.Root, reading.Token);
                    return (found, DriveGameChanges.SettingsOf(drive.Root, found));
                },
                reading.Token);
            if (reading.IsCancellationRequested)
            {
                return;
            }

            _settings = settings;
            Find.Read(games);
            foreach (var game in games)
            {
                Games.Add(game);
            }

            GamesRead?.Invoke(this, EventArgs.Empty);

            // A change just made stays the news over the list's own line.
            _readDrive = drive;
            _held.Remove(drive.Key, out var held);
            Status = ProgressOn(drive) ?? _news ?? held?.News ?? ReadLine(drive, _writing(drive));
            _news = null;
            if (held is not null)
            {
                SelectAgain(held);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _readDrive = null;
            Status = PageStatus.Error("Couldn't read " + Where(drive), ex.Message);
            _log.Add(Status.LogLine);
        }
        finally
        {
            ListChanged();
        }
    }

    private PageStatus? ProgressOn(DriveTarget drive) => _progress is { } running && running.Drive == drive.Key ? running.Status : null;

    // The line of a list that was read and has no other news: green, which somebody takes for "take the stick out", only while nothing is written there.
    private PageStatus ReadLine(DriveTarget drive, bool written)
    {
        if (written)
        {
            var (headline, detail) = GamesTexts.WritingTo(drive.Letter);
            return PageStatus.Idle(headline, detail);
        }

        return PageStatus.Ok("Read " + drive.Letter, drive.FileSystem + (_setup() is { } setup ? " · for " + DriveSetupText.InPicker(setup.Loader) : string.Empty));
    }

    // How far the change to that drive's games is, or null once it has ended. Another drive picked meanwhile has a status of its own.
    private void Progress(DriveTarget drive, PageStatus? status)
    {
        _progress = status is null ? null : (drive.Key, status);
        if (status is not null && _drive?.Key == drive.Key)
        {
            Status = status;
        }
    }

    /// <summary>The drives plugged in now, read off the window's thread, for a look after a question was answered.</summary>
    public Func<Task<IReadOnlyList<DriveTarget>>>? DrivesNow { get; init; }

    // A question can stand for hours: the drive it was about may be out by then, and another one under its letter, which gets nothing.
    private async Task<bool> IsThereAsync(DriveTarget drive) =>
        DrivesNow is null || (await DrivesNow()).Any(now => now.Key == drive.Key && string.Equals(now.Root, drive.Root, StringComparison.OrdinalIgnoreCase));

    // Said, and the picker reads the drives again, which shows what is there now.
    private void SayNotThere(DriveTarget drive, string headline)
    {
        var news = PageStatus.Warn(headline, GamesTexts.DriveNotThere(Where(drive)));
        _log.Add(news.LogLine);
        if (_drive?.Key == drive.Key)
        {
            Status = news;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// A game's cover on the drive listed is another one now, or gone: its rows show it. One whose changes aren't saved keeps its row, and shows it as the
    /// drive is read next.
    /// </summary>
    public void CoverChanged(DiscId disc)
    {
        if (_readDrive is not { } drive)
        {
            return;
        }

        var path = DriveGameScanner.CoverOf(drive.Root, disc);
        var (several, change) = (_selection.Length > 1 && _selection.Any(game => game.DiscId == disc.Canonical && game.ArtPath != path) ? _selection.Select(KeyOf).ToList() : null, Several.Change);
        for (var i = 0; i < Games.Count; i++)
        {
            var (game, isShown) = (Games[i], ReferenceEquals(Games[i], _selected));
            if (game.DiscId != disc.Canonical || game.ArtPath == path || (isShown && IsDirty))
            {
                continue;
            }

            Games[i] = game with { ArtPath = path };
            if (isShown)
            {
                SelectedGame = Games[i];
            }
        }

        // A row that is replaced drops out of the list's selection: several games selected are selected again, with their change.
        if (several is not null)
        {
            SelectSeveral([.. Games.Where(game => several.Contains(KeyOf(game)))], change);
        }
    }

    /// <summary>Raised when a drive's games have been read, so Install can mark the ones already there.</summary>
    public event EventHandler? GamesRead;

    public void Dispose()
    {
        _reading?.Cancel();
        _reading?.Dispose();
        _read.Dispose();
    }

    private static string Where(DriveTarget drive) => drive.Name + " (" + drive.Letter + ")";

    private static string Count(int games) => games == 1 ? "1 game" : games.ToString(CultureInfo.InvariantCulture) + " games";

    private async Task RemoveAsync()
    {
        if (!CanRemove || _drive is not { } drive)
        {
            return;
        }

        // Busy from the first press, so a second one (or Del held down) starts nothing more.
        Begin();
        try
        {
            await RemoveAsync(drive);
        }
        finally
        {
            End();
        }
    }

    /// <summary>Keeps the titles of the games removed, by disc ID, so the memory cards they leave on the drive keep their names.</summary>
    public Action<IEnumerable<(string DiscId, string Title)>>? KeepTitles { get; init; }

    private async Task RemoveAsync(DriveTarget drive)
    {
        var games = _selection;
        var all = Games.ToList();
        IReadOnlyList<DriveRemoval> plan;
        try
        {
            plan = await Task.Run(() => DriveGameChanges.PlanRemove(drive.Root, games, all));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = PageStatus.Error("Nothing was removed", ex.Message);
            return;
        }

        if (!_confirm(RemoveQuestion(games, Where(drive))))
        {
            return;
        }

        if (!await IsThereAsync(drive))
        {
            SayNotThere(drive, "Nothing was removed");
            return;
        }

        await Work(drive, PageStatus.Busy(games.Length == 1 ? "Removing " + games[0].Title : "Removing " + Count(games.Length), Where(drive)), async () =>
        {
            var result = await Task.Run(() => DriveGameChanges.Remove(drive.Root, plan));
            foreach (var removal in plan.Where(removal => result.Removed.Contains(removal.Game)))
            {
                _log.Add("Removed " + removal.Game.Title + " (" + removal.Game.RelativePath + ") from " + Where(drive) + ": "
                    + string.Join(", ", removal.GameFiles.Concat(removal.Extras)) + ", deleted for good.");
            }

            KeepTitles?.Invoke(result.Removed.Select(game => (game.DiscId, game.Title)));
            foreach (var problem in result.Problems)
            {
                _log.Add(problem);
            }

            var freed = BackupViewModel.Size(result.BytesFreed) + " freed. Memory cards stay on the drive.";
            return result.Problems.Count == 0
                ? PageStatus.Ok("Removed " + Count(result.Removed.Count) + " from " + Where(drive), freed)
                : PageStatus.Warn(
                    "Removed " + result.Removed.Count.ToString(CultureInfo.InvariantCulture) + " of " + Count(games.Length) + " from " + Where(drive),
                    "Some files could not be deleted: Logs has them. " + freed);
        });
    }

    private static Question RemoveQuestion(DriveGame[] games, string where)
    {
        var one = games.Length == 1;
        return new Question(
            one ? "Remove " + games[0].Title + " from " + where + "?" : "Remove " + Count(games.Length) + " from " + where + "?",
            (one ? "Its" : "Their") + " files are deleted for good: a USB stick or SD card has no Recycle Bin. "
            + (one ? "Its" : "Their") + " artwork and OPL and NHDDL settings go too, unless another copy of the same game stays on the drive. "
            + "Memory cards stay, with their saves. To play a game again, install it again.",
            one ? "_Remove the game" : "_Remove " + Count(games.Length),
            one ? "_Keep it" : "_Keep them",
            QuestionKind.Warn,
            Destructive: true,
            Items: one ? null : games.Select(game => game.Title + " (" + game.RelativePath + ")").ToList());
    }

    private async Task GiveCardsAsync()
    {
        if (!CanGiveCards || _drive is not { } drive || _setup() is not { } setup)
        {
            return;
        }

        Begin();
        try
        {
            await GiveCardsAsync(drive, setup);
        }
        finally
        {
            End();
        }
    }

    private async Task GiveCardsAsync(DriveTarget drive, DriveSetup setup)
    {
        var games = _selection;
        List<DriveCardPlan> plans;
        try
        {
            plans = await Task.Run(() => games.Select(game => DriveMemoryCards.Plan(drive.Root, setup, game)).OfType<DriveCardPlan>().ToList());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = PageStatus.Error("Couldn't read the memory cards", ex.Message);
            return;
        }

        if (plans.Count == 0)
        {
            Status = PageStatus.Warn("No memory card was made", "NHDDL can't start the picked split or ZSO games, so they take no card on a drive set up for it alone.");
            return;
        }

        if (plans.All(plan => plan.State == DriveCardState.Named))
        {
            Status = PageStatus.Ok(
                plans.Count == 1 ? plans[0].Game.Title + " already has its memory card" : "The picked games already have their memory cards",
                string.Join(", ", plans.Select(plan => plan.Card).Distinct()));
            return;
        }

        var sizes = VmcImage.Sizes;
        if (_choose(CardsQuestion(plans, setup, Where(drive), drive.FreeBytes, sizes)) is not { } choice)
        {
            return;
        }

        if (!await IsThereAsync(drive))
        {
            SayNotThere(drive, "No memory card was made");
            return;
        }

        var size = sizes[choice];
        await Work(drive, PageStatus.Busy("Giving memory cards", Where(drive)), async () =>
        {
            var given = 0;
            var failed = new List<(string Title, string Why)>();
            foreach (var plan in plans.Where(plan => plan.State != DriveCardState.Named))
            {
                if (!DiscId.TryParse(plan.Game.DiscId, out var id))
                {
                    continue;
                }

                var card = await Task.Run(() => DriveMemoryCards.Give(drive.Root, setup, id, plan.Game.NhddlFileName, size, DateTimeOffset.Now));
                _log.Add(plan.Game.Title + " on " + Where(drive) + ":" + card.Note);
                if (card.Why is { } why)
                {
                    failed.Add((plan.Game.Title, why));
                }
                else
                {
                    given++;
                }
            }

            return failed.Count == 0
                ? PageStatus.Ok((given == 1 ? "1 game has" : given.ToString(CultureInfo.InvariantCulture) + " games have") + " a memory card now")
                : PageStatus.Warn("Some memory cards were not made", "Not for: " + string.Join(", ", failed.Select(each => each.Title)) + ". " + GamesTexts.Why(failed.Select(each => each.Why)));
        });
    }

    private static Question CardsQuestion(List<DriveCardPlan> plans, DriveSetup setup, string where, long free, IReadOnlyList<int> sizes)
    {
        var one = plans.Count == 1;
        return new Question(
            one ? "Give " + plans[0].Game.Title + " a memory card?" : "Give " + Count(plans.Count) + " a memory card?",
            CardTexts.GiveCardsBody(one, where, inSlot1: setup.Loader != DriveLoader.Nhddl),
            one ? "_Give it a card" : "_Give memory cards",
            "_Cancel",
            Picker: new QuestionPicker(
                "Card size",
                sizes.Select(size => size.ToString(CultureInfo.InvariantCulture) + " MB").ToList(),
                Math.Max(0, sizes.ToList().IndexOf(VmcImage.DefaultSize)),
                index => CardsView(plans, setup.Loader, free, sizes[index], sizes[index] == sizes.Min(), where)));
    }

    // One line a game, and the room the new cards need against the drive's free space.
    private static QuestionView CardsView(List<DriveCardPlan> plans, DriveLoader loader, long free, int size, bool smallest, string where)
    {
        var mb = size.ToString(CultureInfo.InvariantCulture) + " MB";
        var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<string>();
        var tips = new List<string?>();
        var made = 0;
        foreach (var plan in plans)
        {
            var shared = plan.State is DriveCardState.New or DriveCardState.Missing && owners.ContainsKey(plan.Card);
            var card = plan.State switch
            {
                DriveCardState.Named => GivenCard.KeptAsSet,
                DriveCardState.OnDrive => GivenCard.Kept,
                _ when shared => GivenCard.Shared,
                DriveCardState.Missing => GivenCard.NewForOneGone,
                _ => GivenCard.New,
            };
            items.Add(CardTexts.GiveCardsItem(plan.Game.Title, card, mb, loader == DriveLoader.Both ? null : DriveSetupText.InPicker(loader), shared ? owners[plan.Card] : null));
            tips.Add(card == GivenCard.KeptAsSet ? plan.Card : @"VMC\" + plan.Card + ".bin");
            if (plan.State is DriveCardState.New or DriveCardState.Missing && owners.TryAdd(plan.Card, plan.Game.Title))
            {
                made++;
            }
        }

        var needed = (long)made * size << 20;
        var fits = needed <= free;
        var note = made == 0
            ? "No new card is needed."
            : string.Create(CultureInfo.InvariantCulture, $"{(made == 1 ? "The new card takes" : "The new cards take")} {BackupViewModel.Size(needed)}; {where} has {BackupViewModel.Size(free)} free.");
        return new QuestionView(items, fits ? note : note + CardTexts.CardsNoRoomNext(smallest, made == 1, (long)Loadout.Bay.MemoryCardBatch.SmallestMb << 20 <= free), !fits, fits) { ItemTips = tips };
    }

    private async Task SaveEditAsync()
    {
        if (!CanSave || _drive is not { } drive || _selected is not { } game || !DiscId.TryParse(game.DiscId, out var id))
        {
            return;
        }

        // What was changed is read before the busy flag turns the editor off.
        var title = EditorTitle.Trim();
        var modes = EditorModes();
        var modesChanged = CanEditModes && modes != _modes;
        Begin();
        try
        {
            await SaveEditAsync(drive, game, id, title, modes, modesChanged);
        }
        finally
        {
            End();
        }
    }

    private async Task SaveEditAsync(DriveTarget drive, DriveGame game, DiscId id, string title, byte modes, bool modesChanged)
    {
        var titleChanged = title != game.Title;
        string? renamedTo = null;
        await Work(drive, PageStatus.Busy("Saving " + game.Title, Where(drive)), async () =>
        {
            DriveRenameResult? rename = null;
            try
            {
                if (modesChanged)
                {
                    await Task.Run(() => DriveGameChanges.SetModes(drive.Root, id, modes));
                    if (ReferenceEquals(_selected, game))
                    {
                        // Saved: only what isn't waits for the next list.
                        _modes = modes;
                    }

                    _log.Add(game.Title + " on " + Where(drive) + ": OPL's modes are now " + Loadout.Library.InstalledGameRow.Modes(modes) + " (CFG\\" + Loadout.Bay.OplGameSettings.FileName(id) + ").");
                }

                if (titleChanged)
                {
                    rename = await Task.Run(() => DriveGameChanges.Retitle(drive.Root, game, title));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                SetEditStatus(game.Title + " was not changed: " + ex.Message.TrimEnd(), failed: true);
                _log.Add(_editStatus);
                return PageStatus.Error(game.Title + " was not changed", ex.Message.TrimEnd());
            }

            if (rename is { Done: [var done, ..] })
            {
                renamedTo = done.To;
                if (ReferenceEquals(_selected, game))
                {
                    _editorTitle = game.Title;
                }

                _log.Add(done.From + " on " + Where(drive) + " is now " + done.To + (done.SettingsTo is { } settings ? ", and its NHDDL settings " + settings : string.Empty) + ".");
            }

            if (rename is { Problems.Count: > 0 })
            {
                foreach (var problem in rename.Problems)
                {
                    _log.Add(problem);
                }

                // Renamed, but its NHDDL settings file kept the old name; or not renamed at all.
                return renamedTo is not null
                    ? PageStatus.Warn("Saved " + title + ", but not all of it", "Its file is now " + renamedTo + ". " + rename.Problems[0])
                    : PageStatus.Warn(modesChanged ? "Saved " + game.Title + "'s modes, not its title" : game.Title + " kept its title", rename.Problems[0]);
            }

            return PageStatus.Ok("Saved " + (titleChanged ? title : game.Title), renamedTo is not null ? "Its file is now " + renamedTo + "." : "Its OPL settings file has the new modes.");
        });

        // The game is picked again under its new name.
        var path = renamedTo ?? game.RelativePath;
        var now = Games.FirstOrDefault(found => string.Equals(found.RelativePath, path, StringComparison.OrdinalIgnoreCase) || (found.IsUsbExtreme && found.DiscId == game.DiscId && found.Title == UsbExtreme.Name(title)));
        if (now is not null)
        {
            // Its new title may not be what is typed in Find a game.
            Find.MustShow(now);
        }

        SelectedGame = now;
    }

    private void ShowSeveral() =>
        Several.Show(_selection.Length > 1 ? [.. _selection.Where(CanChange).Select(game => new SelectedGameSettings(KeyOf(game), _settings.GetValueOrDefault(game.DiscId)))] : []);

    // The games selected, the change of several that wasn't saved, or not for all of them, or what was typed for one, and what the last save says once
    // they show again.
    private sealed record Held(IReadOnlyList<string> Games, SettingsChange Change, PageStatus? News, Typed? Typed = null);

    // The title and the modes of one game; null for one that is as it was read.
    private sealed record Typed(string? Title, byte? Modes);

    // The modes of the games selected, those the user changed, over each game's own file. The list stays as it is, as it shows none of it.
    private async Task SaveSeveralAsync()
    {
        if (!Several.CanSave || _drive is not { } drive)
        {
            return;
        }

        var (selected, change) = (_selection, Several.Change);
        var games = selected.Where(CanChange).ToArray();
        var (title, body, confirm) = GamesTexts.ChangeQuestion(change, games.Length, LeftOut());
        if (!_confirm(new Question(title, body, confirm, "_Cancel", Items: [.. games.Select(game => game.Title)])))
        {
            return;
        }

        void Tell(int over) => Progress(drive, PageStatus.Busy(
            "Changing " + GamesTexts.Count(games.Length), string.Create(CultureInfo.InvariantCulture, $"{over} of {games.Length}"), over * 100.0 / games.Length));

        SettingsChanged<DriveGame> result;
        var over = false;
        Begin();
        Tell(0);
        try
        {
            var progress = new Progress<int>(count =>
            {
                if (!over)
                {
                    Tell(count);
                }
            });
            result = await IsThereAsync(drive)
                ? await Task.Run(() => DriveGameChanges.ChangeModes(drive.Root, games, change, progress))
                : new([], [], new IOException(GamesTexts.DriveNotThere(Where(drive))));
        }
        finally
        {
            over = true;
            Progress(drive, null);
            End();
        }

        foreach (var (game, now) in result.Done)
        {
            _log.Add(game.Title + " on " + Where(drive) + ": OPL's modes are now " + InstalledGameRow.Modes(now.Modes) + " (CFG\\" + (DiscId.TryParse(game.DiscId, out var id) ? OplGameSettings.FileName(id) : game.DiscId) + ").");
        }

        foreach (var (game, reason) in result.Failed)
        {
            _log.Add(game.Title + " on " + Where(drive) + " was not changed: " + reason);
        }

        var (all, headline, detail) = GamesTexts.Changed(result, change, games.Length, game => game.Title, GamesTexts.DriveStopped(drive.Letter));
        var news = all ? PageStatus.Ok(headline, detail) : PageStatus.Warn(headline, detail);
        _log.Add(news.LogLine + (result.Stopped is { } stopped ? " " + stopped.Message.TrimEnd() : string.Empty));

        // Changed has the picker read the drives, and with another "GB free", or a drive that is gone, this list is read again, at once or once the
        // drive is back: the news, the games and what wasn't saved wait for that.
        var held = _held[drive.Key] = new(
            [.. selected.Select(KeyOf)], all ? SettingsChange.None : change, result.Stopped is null ? news : PageStatus.Warn(headline, GamesTexts.DriveBack));
        if (_drive?.Key == drive.Key)
        {
            Status = news;
            var settings = new Dictionary<string, OplModes?>(_settings, StringComparer.OrdinalIgnoreCase);
            foreach (var (game, now) in result.Done)
            {
                settings[game.DiscId] = now;
            }

            _settings = settings;
            SelectAgain(held);
        }

        // Without games shown the list is being read since before the save's end.
        var reading = _reading;
        Changed?.Invoke(this, EventArgs.Empty);
        if (_drive?.Key == drive.Key && Games.Count > 0 && ReferenceEquals(reading, _reading) && result.Stopped is null)
        {
            _held.Remove(drive.Key);
        }
    }

    // Runs a change to the drive's games (the caller holds the busy flag), then reads them again, its result staying
    // the news; when another target was picked meanwhile, its list stays, and the change is on the Logs page.
    private async Task Work(DriveTarget drive, PageStatus busy, Func<Task<PageStatus>> change)
    {
        Progress(drive, busy);
        PageStatus news;
        try
        {
            news = await change();
        }
        finally
        {
            Progress(drive, null);
        }

        _log.Add(news.LogLine);
        Changed?.Invoke(this, EventArgs.Empty);
        if (_drive?.Key == drive.Key)
        {
            _news = news;
            await ShowAsync(_drive);
        }
    }

    private void Begin()
    {
        _working = true;
        (WorkingOn, WorkingRoot) = _drive is { } drive ? (InstallTarget.NameOf(drive), drive.Root) : (string.Empty, string.Empty);
        OnPropertyChanged(nameof(IsWorking));
        Notify();
    }

    private void End()
    {
        _working = false;
        OnPropertyChanged(nameof(IsWorking));
        Notify();
    }

    private void Revert()
    {
        LoadEditor(_selected);
    }

    private void LoadEditor(DriveGame? game)
    {
        _editorTitle = game?.Title ?? string.Empty;
        OnPropertyChanged(nameof(EditorTitle));
        OnPropertyChanged(nameof(TitleIsBlank));
        _modes = 0;
        if (game is not null && _drive is { } drive && DiscId.TryParse(game.DiscId, out var id))
        {
            try
            {
                _modes = DriveGameChanges.ModesOf(drive.Root, id);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _modes = 0;
            }
        }

        ShowModes(_modes);
        SetEditStatus(string.Empty, failed: false);
        Notify();
    }

    private void ShowModes(byte modes)
    {
        for (var i = 0; i < CompatibilityModes.Count; i++)
        {
            CompatibilityModes[i].IsSet = (modes & (1 << i)) != 0;
        }
    }

    private byte EditorModes()
    {
        var modes = 0;
        for (var i = 0; i < CompatibilityModes.Count; i++)
        {
            modes |= CompatibilityModes[i].IsSet ? 1 << i : 0;
        }

        return (byte)modes;
    }

    private void SetEditStatus(string text, bool failed)
    {
        _editStatus = text;
        _editFailed = failed;
        OnPropertyChanged(nameof(DetailsHelp));
        OnPropertyChanged(nameof(DetailsHelpIsError));
    }

    private void OnEdited()
    {
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(CanSave));
        _save?.RaiseCanExecuteChanged();
        _revert?.RaiseCanExecuteChanged();
    }

    private void ListChanged()
    {
        OnPropertyChanged(nameof(HasGames));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(ReadIsPrimary));
        OnPropertyChanged(nameof(EmptyHeadline));
        OnPropertyChanged(nameof(EmptyDetail));
    }
}
