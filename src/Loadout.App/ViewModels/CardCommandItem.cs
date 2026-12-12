using System.Windows.Input;
using Loadout.Cards;

namespace Loadout.App;

/// <summary>
/// A link of the selected card's heading, an item of its right-click menu, or a button of its toolbar or SAVE DETAILS with its
/// item in the save list's right-click menu (Core's <see cref="CardCommandState"/>): its label with its access key, whether it
/// is on, why not (the muted line under a menu item), and its tooltip: the reason in full while it is off, else what it does.
/// It stays the same object while its card is selected, so the keyboard stays on it while the card is read again.
/// </summary>
public sealed class CardCommandItem : ObservableObject
{
    private string _label = string.Empty;
    private string? _tip;
    private bool _isEnabled;
    private string? _reason;
    private bool _isShown = true;

    internal CardCommandItem(CardCommand command, ICommand run)
    {
        Command = command;
        Run = run;
    }

    /// <summary>What it does.</summary>
    public CardCommand Command { get; }

    /// <summary>Runs it (Eject; the others come with Task 17).</summary>
    public ICommand Run { get; }

    /// <summary>Its label, with its access key ("_Format…").</summary>
    public string Label
    {
        get => _label;
        private set
        {
            if (SetField(ref _label, value))
            {
                OnPropertyChanged(nameof(Name));
            }
        }
    }

    /// <summary>Its label as a screen reader says it, without the access key's mark.</summary>
    public string Name => _label.Replace("_", string.Empty, StringComparison.Ordinal);

    public bool IsEnabled
    {
        get => _isEnabled;
        private set => SetField(ref _isEnabled, value);
    }

    /// <summary>Why it is off, the muted line under a menu item; null while it is on.</summary>
    public string? Reason
    {
        get => _reason;
        private set
        {
            if (SetField(ref _reason, value))
            {
                OnPropertyChanged(nameof(HasReason));
            }
        }
    }

    public bool HasReason => _reason is not null;

    /// <summary>Its tooltip: why it is off, in full, while it is; else what it does (null for none).</summary>
    public string? Tooltip => !_isEnabled && _reason is not null ? _reason : _tip;

    /// <summary>
    /// True while it is offered: a toolbar button of the layout shown, with its item in the save list's right-click menu, which
    /// is the same object. The heading's links and the card's menu items are made only while they show, so theirs stays true.
    /// </summary>
    public bool IsShown
    {
        get => _isShown;
        internal set => SetField(ref _isShown, value);
    }

    internal void Update(CardCommandState state)
    {
        Label = state.Label;
        IsEnabled = state.IsEnabled;
        Reason = state.Reason;
        _tip = state.Tip;
        OnPropertyChanged(nameof(Tooltip));
    }
}
