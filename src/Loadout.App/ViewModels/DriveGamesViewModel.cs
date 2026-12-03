using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using Loadout.Core;
using Loadout.Drives;
using Loadout.Vmc;

namespace Loadout.App;

/// <summary>
/// Installed Games for a drive the target picker names: the games in its DVD and CD folders (and split games in
/// ul.cfg), read on this PC. As for the PS2 (the owner's menu answers of 2026-11-22): Remove… deletes the picked games
/// for good with their artwork and settings files, their memory cards kept; Give memory cards… gives each a card; the
/// details panel changes one game's title (its file's name, as its loader lists it) and OPL's modes (its CFG file).
/// Nothing is changed while Loadout writes to the drive.
/// </summary>
public sealed class DriveGamesViewModel : ObservableObject, IDisposable
{
    private const int ModeCount = 8;

    private readonly OperationLog _log;
    private readonly Func<Question, bool> _confirm;
    private readonly Func<Question, int?> _choose;
    private readonly Func<DriveSetup?> _setup;
    private readonly Func<DriveTarget, bool> _writing;
    private readonly AsyncRelayCommand _read;
    private readonly RelayCommand _remove;
    private readonly RelayCommand _giveCards;
    private readonly RelayCommand _save;
    private readonly RelayCommand _revert;
    private DriveTarget? _drive;
    private PageStatus _status = PageStatus.Idle("No drive picked");
    private PageStatus? _news;
    private DriveGame? _selected;
    private DriveGame[] _selection = [];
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
        for (var mode = 1; mode <= ModeCount; mode++)
        {
            var choice = new CompatibilityModeChoice(mode);
            choice.PropertyChanged += (_, _) => OnEdited();
            CompatibilityModes.Add(choice);
        }
    }

    public ObservableCollection<DriveGame> Games { get; } = new();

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

    /// <summary>The page header's summary, such as "3 GAMES".</summary>
    public string Summary => Games.Count == 0 ? "" : Games.Count.ToString(CultureInfo.CurrentCulture) + (Games.Count == 1 ? " GAME" : " GAMES");

    public string EmptyHeadline => _drive?.Problem is not null ? "The PS2 can't read this drive" : "No games on this drive";

    public string EmptyDetail => _drive?.Problem
        ?? "OPL and NHDDL look for games in its DVD and CD folders. Add games on Install and install them to this drive.";

    /// <summary>True while the picked games can be removed: nothing else writes to the drive.</summary>
    public bool CanRemove => Free && _selection.Length > 0;

    /// <summary>True while a picked game can get a memory card the drive's device and settings don't already give it.</summary>
    public bool CanGiveCards => Free && _setup() is { } setup && DriveMemoryCards.GivesCards(setup)
        && _selection.Any(game => game.DiscId.Length > 0 && (setup.Loader != DriveLoader.Nhddl || game.NhddlFileName is not null));

    /// <summary>True while one game with a disc ID is picked: its title and modes can be changed.</summary>
    public bool CanEdit => Free && _selection.Length == 1 && _selected is { DiscId.Length: > 0 };

    /// <summary>OPL's modes: for drives OPL reads (NHDDL keeps its own settings).</summary>
    public bool CanEditModes => CanEdit && _setup()?.Loader != DriveLoader.Nhddl;

    /// <summary>A split game's name in ul.cfg holds 32 characters; a file's, 160.</summary>
    public int TitleMaxLength => _selected?.IsUsbExtreme == true ? UsbExtreme.NameMax : DriveGameNames.TitleMax;

    public string EditorHint => _selection.Length switch
    {
        0 => "Pick a game to change its title or OPL modes.",
        > 1 => "Pick one game to change its title or modes. Remove… and Give memory cards… act on all the picked games.",
        _ when _selected is { DiscId.Length: 0 } => "Loadout can't read this game's disc ID, so it can't change it.",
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
                OnEdited();
            }
        }
    }

    public bool TitleIsBlank => EditorTitle.Trim().Length == 0;

    public bool IsDirty => _selected is { } game && (EditorTitle.Trim() != game.Title || (CanEditModes && EditorModes() != _modes));

    public bool CanSave => CanEdit && IsDirty && !TitleIsBlank;

    public string DetailsHelp => _editStatus;

    public bool DetailsHelpIsError => _editFailed;

    /// <summary>True while a removal, a save or new memory cards are being written to the drive.</summary>
    public bool IsWorking => _working;

    private bool Free => !_working && _drive is { } drive && !_writing(drive);

    /// <summary>Takes the list's picked rows (its SelectedItems can't be bound).</summary>
    public void SetSelection(IReadOnlyList<DriveGame> selected)
    {
        _selection = [.. selected ?? []];
        Notify();
    }

    /// <summary>Tells the buttons to ask again (something started or stopped writing to the drive).</summary>
    public void Notify()
    {
        OnPropertyChanged(nameof(CanRemove));
        OnPropertyChanged(nameof(CanGiveCards));
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(CanEditModes));
        OnPropertyChanged(nameof(EditorHint));
        OnPropertyChanged(nameof(TitleMaxLength));
        OnEdited();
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
        if (_drive?.Key != drive.Key)
        {
            _news = null;
        }

        _drive = drive;
        Games.Clear();
        SelectedGame = null;
        SetSelection([]);
        ListChanged();
        if (drive.Problem is { } problem)
        {
            Status = PageStatus.Warn("The PS2 can't read " + drive.Name + " (" + drive.Letter + ")", problem);
            return;
        }

        Status = PageStatus.Busy("Reading " + drive.Name + " (" + drive.Letter + ")");
        try
        {
            var games = await Task.Run(() => DriveGameScanner.Scan(drive.Root, reading.Token), reading.Token);
            if (reading.IsCancellationRequested)
            {
                return;
            }

            foreach (var game in games)
            {
                Games.Add(game);
            }

            GamesRead?.Invoke(this, EventArgs.Empty);

            // A change just made stays the news over the list's own line.
            Status = _news ?? PageStatus.Ok(
                Where(drive),
                (games.Count == 1 ? "1 game" : games.Count.ToString(CultureInfo.CurrentCulture) + " games") + " · " + drive.FileSystem
                    + " · " + BackupViewModel.Size(drive.FreeBytes) + " free of " + BackupViewModel.Size(drive.TotalBytes));
            _news = null;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = PageStatus.Error("Couldn't read " + Where(drive), ex.Message);
            _log.Add(Status.LogLine);
        }
        finally
        {
            ListChanged();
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

    private static string Count(int games) => games == 1 ? "1 game" : games.ToString(CultureInfo.CurrentCulture) + " games";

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

        await Work(drive, PageStatus.Busy(games.Length == 1 ? "Removing " + games[0].Title : "Removing " + Count(games.Length), Where(drive)), async () =>
        {
            var result = await Task.Run(() => DriveGameChanges.Remove(drive.Root, plan));
            foreach (var removal in plan.Where(removal => result.Removed.Contains(removal.Game)))
            {
                _log.Add("Removed " + removal.Game.Title + " (" + removal.Game.RelativePath + ") from " + Where(drive) + ": "
                    + string.Join(", ", removal.GameFiles.Concat(removal.Extras)) + ", deleted for good.");
            }

            foreach (var problem in result.Problems)
            {
                _log.Add(problem);
            }

            var freed = BackupViewModel.Size(result.BytesFreed) + " freed. Memory cards stay on the drive.";
            return result.Problems.Count == 0
                ? PageStatus.Ok("Removed " + Count(result.Removed.Count) + " from " + Where(drive), freed)
                : PageStatus.Warn(
                    "Removed " + result.Removed.Count.ToString(CultureInfo.CurrentCulture) + " of " + Count(games.Length) + " from " + Where(drive),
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

        var size = sizes[choice];
        await Work(drive, PageStatus.Busy("Giving memory cards", Where(drive)), async () =>
        {
            var given = 0;
            var failed = new List<string>();
            foreach (var plan in plans.Where(plan => plan.State != DriveCardState.Named))
            {
                if (!DiscId.TryParse(plan.Game.DiscId, out var id))
                {
                    continue;
                }

                var card = await Task.Run(() => DriveMemoryCards.Give(drive.Root, setup, id, plan.Game.NhddlFileName, size, DateTimeOffset.Now));
                _log.Add(plan.Game.Title + " on " + Where(drive) + ":" + card.Note);
                if (card.Note.Contains("could not be made", StringComparison.Ordinal))
                {
                    failed.Add(plan.Game.Title);
                }
                else
                {
                    given++;
                }
            }

            return failed.Count == 0
                ? PageStatus.Ok((given == 1 ? "1 game has" : given.ToString(CultureInfo.CurrentCulture) + " games have") + " a memory card now", "Logs has each card.")
                : PageStatus.Warn("Some memory cards were not made", "Not for: " + string.Join(", ", failed) + ". Logs has the reasons.");
        });
    }

    private static Question CardsQuestion(List<DriveCardPlan> plans, DriveSetup setup, string where, long free, IReadOnlyList<int> sizes)
    {
        var one = plans.Count == 1;
        var named = setup.Loader switch
        {
            DriveLoader.Opl => "set in slot 1 of the game's OPL settings",
            DriveLoader.Nhddl => "named in the game's NHDDL settings",
            _ => "set in slot 1 of the game's OPL settings and named in its NHDDL settings, so both use the same card",
        };
        return new Question(
            one ? "Give " + plans[0].Game.Title + " a memory card?" : "Give " + Count(plans.Count) + " a memory card?",
            "A new card goes into the VMC folder on " + where + ", named as OPL names it, and is " + named + ". "
            + "A card already on the drive is used as it is, with its saves. 8 MB is the size of Sony's cards and holds any game's saves; some games accept only 8 MB.",
            one ? "_Give it a card" : "_Give memory cards",
            "_Cancel",
            Picker: new QuestionPicker(
                "Card size",
                sizes.Select(size => size.ToString(CultureInfo.CurrentCulture) + " MB").ToList(),
                Math.Max(0, sizes.ToList().IndexOf(VmcImage.DefaultSize)),
                index => CardsView(plans, free, sizes[index], where)));
    }

    // One line a game, and the room the new cards need against the drive's free space.
    private static QuestionView CardsView(List<DriveCardPlan> plans, long free, int size, string where)
    {
        var mb = size.ToString(CultureInfo.CurrentCulture) + " MB";
        var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<string>();
        var made = 0;
        foreach (var plan in plans)
        {
            var file = @"VMC\" + plan.Card + ".bin";
            var shared = plan.State is DriveCardState.New or DriveCardState.Missing && owners.TryGetValue(plan.Card, out _);
            items.Add(plan.State switch
            {
                DriveCardState.Named => plan.Game.Title + ": keeps the card its settings name, " + plan.Card,
                DriveCardState.OnDrive => plan.Game.Title + ": the card already on the drive, " + file + ", with its saves",
                _ when shared => plan.Game.Title + ": shares " + file + " with " + owners[plan.Card] + ", as OPL groups them",
                DriveCardState.Missing => plan.Game.Title + ": a new " + mb + " card in place of the missing " + file,
                _ => plan.Game.Title + ": a new " + mb + " card, " + file,
            });
            if (plan.State is DriveCardState.New or DriveCardState.Missing && owners.TryAdd(plan.Card, plan.Game.Title))
            {
                made++;
            }
        }

        var needed = (long)made * size << 20;
        var fits = needed <= free;
        var note = made == 0
            ? "No new card is needed."
            : string.Create(CultureInfo.CurrentCulture, $"{(made == 1 ? "The new card takes" : "The new cards take")} {BackupViewModel.Size(needed)}; {where} has {BackupViewModel.Size(free)} free.");
        return new QuestionView(items, fits ? note : note + " Choose a smaller card, or fewer games.", !fits, fits);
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
        SelectedGame = Games.FirstOrDefault(found => string.Equals(found.RelativePath, path, StringComparison.OrdinalIgnoreCase) || (found.IsUsbExtreme && found.DiscId == game.DiscId && found.Title == UsbExtreme.Name(title)));
    }

    // Runs a change to the drive's games (the caller holds the busy flag), then reads them again, its result staying
    // the news; when another target was picked meanwhile, its list stays, and the change is on the Logs page.
    private async Task Work(DriveTarget drive, PageStatus busy, Func<Task<PageStatus>> change)
    {
        Status = busy;
        var news = await change();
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

        for (var i = 0; i < CompatibilityModes.Count; i++)
        {
            CompatibilityModes[i].IsSet = (_modes & (1 << i)) != 0;
        }

        SetEditStatus(string.Empty, failed: false);
        Notify();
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
        OnPropertyChanged(nameof(EmptyHeadline));
        OnPropertyChanged(nameof(EmptyDetail));
    }
}
