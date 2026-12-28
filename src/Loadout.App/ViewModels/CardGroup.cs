using System.Collections.ObjectModel;
using Loadout.Cards;

namespace Loadout.App;

/// <summary>
/// A group of the card list (<see cref="CardListGroup"/>): its heading (Text.Label, AppLabel) and tooltip, whether it folds
/// (OPL's game cards' groups, a chevron at the heading's right) and is folded now, and its cards, also while it is folded.
/// </summary>
public sealed class CardGroup : ObservableObject, IRowHeading
{
    private readonly CardsTabViewModel _tab;
    private string _heading = string.Empty;
    private string? _tip;
    private bool _folds;
    private bool _isFolded;

    internal CardGroup(CardsTabViewModel tab, string key)
    {
        _tab = tab;
        Key = key;
    }

    /// <summary>The group's key (<see cref="CardList"/>'s), which its fold state is kept by.</summary>
    public string Key { get; }

    public string Heading
    {
        get => _heading;
        private set => SetField(ref _heading, value);
    }

    /// <summary>The heading's tooltip; null for none.</summary>
    public string? Tip
    {
        get => _tip;
        private set => SetField(ref _tip, value);
    }

    /// <summary>True for a group that folds: OPL's game cards' groups.</summary>
    public bool Folds
    {
        get => _folds;
        private set => SetField(ref _folds, value);
    }

    /// <summary>True while its cards are folded away; the chevron and Left and Right set it.</summary>
    public bool IsFolded
    {
        get => _isFolded;
        set
        {
            if (value != _isFolded)
            {
                _tab.Fold(this, value);
            }
        }
    }

    /// <summary>Its cards, also while it is folded.</summary>
    public ObservableCollection<CardItem> Items { get; } = [];

    internal void Update(CardListGroup built)
    {
        Heading = built.Heading;
        Tip = built.Tip;
        Folds = built.Folds;
        SetField(ref _isFolded, built.IsFolded, nameof(IsFolded));
    }
}
