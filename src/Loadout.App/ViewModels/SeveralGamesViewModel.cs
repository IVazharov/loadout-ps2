using System.Globalization;
using System.Windows.Input;
using Loadout.Bay;
using Loadout.Library;

namespace Loadout.App;

/// <summary>One of the games selected together: what tells it from another in the page's list, and its OPL settings, null where they aren't known.</summary>
public sealed record SelectedGameSettings(string Key, OplModes? Settings);

/// <summary>
/// GAME DETAILS with several games selected: OPL's modes, and for the PS2 the transfer, of all of them at once. What they share shows as for one
/// game; where they differ a box is filled, neither on nor off, and Transfer says Mixed. Only what the user changes is saved, and into each game's own
/// settings; the page does that (<see cref="SaveCommand"/>).
/// </summary>
public sealed class SeveralGamesViewModel : ObservableObject
{
    private SelectedGameSettings[] _games = [];
    private SeveralSettings _known = new([]);
    private int _dma = -1;
    private bool _waits;
    private bool _isShown;
    private bool _held;

    public SeveralGamesViewModel(bool hasTransfer, Func<Task> save)
    {
        HasTransfer = hasTransfer;
        SaveCommand = new AsyncRelayCommand(save);
        UndoCommand = new RelayCommand(() => Load(SettingsChange.None));
        CompatibilityModes = [.. Enumerable.Range(1, 8).Select(mode => new SeveralModeChoice(mode, OnEdited))];
    }

    /// <summary>True for the PS2's hard disk; a drive's games have no transfer, nor a disc type.</summary>
    public bool HasTransfer { get; }

    public IReadOnlyList<SeveralModeChoice> CompatibilityModes { get; }

    public IReadOnlyList<string> DmaChoices { get; } = OplGameSettings.DmaLabels;

    /// <summary>The transfer chosen for all of them, or the one they have; -1 where they differ or it isn't known (<see cref="DmaPlaceholder"/>).</summary>
    public int Dma
    {
        get => _dma;
        set
        {
            if (SetField(ref _dma, value))
            {
                OnPropertyChanged(nameof(DmaPlaceholder));
                OnEdited();
            }
        }
    }

    /// <summary>In the closed Transfer box while it has none: "Mixed", which isn't in its list.</summary>
    public string DmaPlaceholder => _dma < 0 ? _known.DmaPlaceholder : string.Empty;

    public string TransferTip => _known.DmaTip.Length == 0 ? GamesTexts.SeveralTransferTip : _known.DmaTip + "\n" + GamesTexts.SeveralTransferTip;

    /// <summary>Why the title is off, and the disc type.</summary>
    public string TitleTip => HasTransfer ? GamesTexts.SeveralTitlesTip : GamesTexts.SeveralDriveTitlesTip;

    /// <summary>True while the panel shows these games: the page is free, and each of them can be changed.</summary>
    public bool IsShown
    {
        get => _isShown;
        set
        {
            if (SetField(ref _isShown, value))
            {
                OnPropertyChanged(nameof(CanSave));
            }
        }
    }

    /// <summary>The line beside the buttons.</summary>
    public string Help => _held && IsDirty ? GamesTexts.StillHere : GamesTexts.SeveralHelp;

    public bool IsDirty => !Change.IsNone;

    public bool CanSave => IsShown && IsDirty && !Waits;

    /// <summary>True while Loadout goes to another PS2 than the one these games are on (<see cref="MainViewModel.LeavesPs2"/>).</summary>
    internal bool Waits
    {
        get => _waits;
        set
        {
            if (SetField(ref _waits, value))
            {
                OnPropertyChanged(nameof(CanSave));
            }
        }
    }

    public ICommand SaveCommand { get; }

    /// <summary>Puts back what the games have, a filled box where they differ.</summary>
    public ICommand UndoCommand { get; }

    /// <summary>What the user changed: each box that isn't as the games have it, and the transfer when it isn't.</summary>
    public SettingsChange Change
    {
        get
        {
            var (touched, modes) = (0, 0);
            for (var bit = 0; bit < CompatibilityModes.Count; bit++)
            {
                if (CompatibilityModes[bit].IsSet is { } set && set != _known.Mode(bit))
                {
                    touched |= 1 << bit;
                    modes |= set ? 1 << bit : 0;
                }
            }

            return new SettingsChange((byte)touched, (byte)modes, HasTransfer && _dma >= 0 && _dma != _known.Dma ? _dma : null);
        }
    }

    /// <summary>
    /// The games selected now, none for fewer than two. What was changed and not saved stays while the selection only grows or shrinks, as by
    /// Ctrl and a click on one more; for other games it goes.
    /// </summary>
    public void Show(IReadOnlyList<SelectedGameSettings> games)
    {
        ArgumentNullException.ThrowIfNull(games);
        var (before, now) = (_games.Select(game => game.Key).ToHashSet(StringComparer.Ordinal), games.Select(game => game.Key).ToHashSet(StringComparer.Ordinal));
        var kept = before.Count > 0 && now.Count > 0 && (before.IsSubsetOf(now) || now.IsSubsetOf(before)) ? Change : SettingsChange.None;
        _held = _held && !kept.IsNone;
        _games = [.. games];
        _known = new SeveralSettings([.. games.Select(game => game.Settings)]);
        Load(kept);
    }

    /// <summary>Changes that weren't saved, or not for all of these games, back in the panel, whose line says so; none for what the games have.</summary>
    public void Hold(SettingsChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        _held = !change.IsNone;
        Load(change);
    }

    // What the games have, and over it a change. One they have by now is none.
    private void Load(SettingsChange change)
    {
        for (var bit = 0; bit < CompatibilityModes.Count; bit++)
        {
            CompatibilityModes[bit].Load((change.Touched & (1 << bit)) != 0 ? (change.Modes & (1 << bit)) != 0 : _known.Mode(bit), _known.ModeTip(bit));
        }

        _dma = change.Dma ?? _known.Dma ?? -1;
        OnPropertyChanged(nameof(Dma));
        OnPropertyChanged(nameof(DmaPlaceholder));
        OnPropertyChanged(nameof(TransferTip));
        OnEdited();
    }

    private void OnEdited()
    {
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(Help));
    }
}

/// <summary>One of OPL's compatibility modes for several games: on in all, off in all, or null where they differ or it isn't known.</summary>
public sealed class SeveralModeChoice(int number, Action edited) : ObservableObject
{
    private bool? _isSet;
    private string _differs = string.Empty;

    public string Label { get; } = number.ToString(CultureInfo.InvariantCulture);

    /// <summary>"Mode 3", for UI Automation.</summary>
    public string Name { get; } = "Mode " + number.ToString(CultureInfo.InvariantCulture);

    /// <summary>"Mode 3", and where the games differ in how many it is on.</summary>
    public string Tip => _differs.Length == 0 ? Name : Name + ". " + _differs;

    public bool? IsSet
    {
        get => _isSet;
        set
        {
            if (SetField(ref _isSet, value))
            {
                edited();
            }
        }
    }

    // What a screen reader names the item: its words, not the class's.
    public override string ToString() => Label;

    internal void Load(bool? isSet, string differs)
    {
        (_isSet, _differs) = (isSet, differs);
        OnPropertyChanged(nameof(IsSet));
        OnPropertyChanged(nameof(Tip));
    }
}
