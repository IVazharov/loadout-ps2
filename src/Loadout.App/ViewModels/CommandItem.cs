using System.Windows.Input;

namespace Loadout.App;

/// <summary>
/// A button, link or menu item of the Memory cards tab (<see cref="CardCommandItem"/>) or the Files tab (<see cref="FileCommandItem"/>),
/// as the styles the two share draw it (MemoryCardsStyles.xaml): its label with its access key, whether it is on, why not (the muted
/// line under a menu item), and its tooltip: the reason in full while it is off, else what it does. It stays the same object while it
/// shows, so the keyboard stays on it while what it goes by is read again.
/// </summary>
public abstract class CommandItem : ObservableObject
{
    private string _label = string.Empty;
    private string? _tip;
    private bool _isEnabled;
    private string? _reason;
    private bool _isShown = true;
    private bool _startsGroup;

    private protected CommandItem(ICommand run) => Run = run;

    /// <summary>Runs it.</summary>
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
    public string Name => Loadout.Core.AccessLabel.Spoken(_label);

    /// <summary>What a screen reader calls the item of the toolbar or menu it is in: UI Automation takes this where a row has no name of its own.</summary>
    public override string ToString() => Name;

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

    /// <summary>True for the menu item a thin line stands above.</summary>
    public bool StartsGroup
    {
        get => _startsGroup;
        private set => SetField(ref _startsGroup, value);
    }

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

    private protected void Update(string label, bool isEnabled, string? reason, string? tip, bool startsGroup)
    {
        Label = label;
        IsEnabled = isEnabled;
        Reason = reason;
        StartsGroup = startsGroup;
        _tip = tip;
        OnPropertyChanged(nameof(Tooltip));
    }
}
