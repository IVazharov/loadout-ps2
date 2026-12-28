using Loadout.Cards;

namespace Loadout.App;

/// <summary>
/// The empty state of the selected card's side (Core's <see cref="CardEmpty"/>, the design's M1 to M9 and M20; M23 is the save
/// list's empty text): its title, its detail, and its buttons: Connect and Find the PS2 (M1), Update Loadout Bay (M3), the card's
/// Format… (M7), Back up the whole card (M9) or Show in folder (a raw whole-card backup), as its right-click menu has it, Read it again,
/// and Settings (M20).
/// It stays the same object, so the keyboard stays on its button while the list is read again.
/// </summary>
public sealed class CardEmptyState : ObservableObject
{
    private CardEmptyKind? _kind;
    private string _title = string.Empty;
    private string _detail = string.Empty;
    private CardCommandItem? _action;
    private bool _keyed;

    /// <summary>Which empty state shows; null for none.</summary>
    public CardEmptyKind? Kind
    {
        get => _kind;
        private set
        {
            if (SetField(ref _kind, value))
            {
                OnPropertyChanged(nameof(IsShown));
                OnPropertyChanged(nameof(ShowsConnect));
                OnPropertyChanged(nameof(ShowsUpdate));
                OnPropertyChanged(nameof(ShowsSettings));
                OnPropertyChanged(nameof(ShowsReadAgain));
            }
        }
    }

    public bool IsShown => _kind is not null;

    public string Title
    {
        get => _title;
        private set
        {
            if (SetField(ref _title, value))
            {
                OnPropertyChanged(nameof(HasTitle));
            }
        }
    }

    public bool HasTitle => _title.Length > 0;

    public string Detail
    {
        get => _detail;
        private set => SetField(ref _detail, value);
    }

    /// <summary>M1's Connect and Find the PS2, the page's.</summary>
    public bool ShowsConnect => _kind == CardEmptyKind.NotConnected && _toPress;

    // Whether its card has a button: on the way to another PS2 there is nothing to press.
    private bool _toPress = true;

    /// <summary>M3's Update Loadout Bay, the page's.</summary>
    public bool ShowsUpdate => _kind == CardEmptyKind.TooOld;

    /// <summary>Read it again, which reads the cards as F5 does, for PCSX2's card read as PCSX2 was saving to it.</summary>
    public bool ShowsReadAgain => _kind == CardEmptyKind.CantReadNow;

    /// <summary>M20's Settings.</summary>
    public bool ShowsSettings => _kind == CardEmptyKind.NoSavesFolder;

    /// <summary>M7's Format…, M9's Back up the whole card or a raw whole-card backup's Show in folder, the card's menu item, with its state; null for none.</summary>
    public CardCommandItem? Action
    {
        get => _action;
        private set
        {
            if (SetField(ref _action, value))
            {
                OnPropertyChanged(nameof(HasAction));
            }
        }
    }

    public bool HasAction => _action is not null;

    /// <summary>
    /// The action's label on its button: with its access key, or, when the heading's link shows the same action with that key
    /// (M9), without one, so the key presses the link (one access key per action shown).
    /// </summary>
    public string ActionLabel => _action is null ? string.Empty : _keyed ? _action.Label : _action.Name;

    internal void Update(CardEmpty? empty, CardCommandItem? action, bool keyed)
    {
        Title = empty?.Card.Headline ?? string.Empty;
        Detail = empty?.Card.Detail ?? string.Empty;
        Action = action;
        _keyed = keyed;
        OnPropertyChanged(nameof(ActionLabel));
        SetField(ref _toPress, empty is not { Card.Buttons.Count: 0 }, nameof(ShowsConnect));
        Kind = empty?.Kind;
    }
}
