using Loadout.Cards;
using Loadout.Persistence;

namespace Loadout.App;

/// <summary>
/// A card of the list (<see cref="CardListItem"/>): its name on the first line and its detail, muted (AppWarn when
/// <see cref="IsWarn"/>), on the second, the small Spinner while <see cref="IsReading"/>; and what it is: the card
/// (<see cref="Card"/>, as the list names it now), its read, OPL's card's name, or a whole-card backup's record; none of them
/// for "The PS2" and for Backups on this PC.
/// </summary>
public sealed class CardItem : ObservableObject
{
    private string _name = string.Empty;
    private string _ending = string.Empty;
    private string _detail = string.Empty;
    private bool _isWarn;
    private bool _isReading;
    private string? _tip;

    internal CardItem(string key, CardItemKind kind)
    {
        Key = key;
        Kind = kind;
    }

    /// <summary>The card's key (<see cref="CardList"/>'s), which the selection is kept by.</summary>
    public string Key { get; }

    public CardItemKind Kind { get; }

    public string Name
    {
        get => _name;
        private set
        {
            if (SetField(ref _name, value))
            {
                OnPropertyChanged(nameof(NameStart));
            }
        }
    }

    /// <summary>The end of <see cref="Name"/> that the list never cuts (<see cref="CardListItem.Ending"/>), a whole-card backup's day and time; empty for the others.</summary>
    public string Ending
    {
        get => _ending;
        private set
        {
            if (SetField(ref _ending, value))
            {
                OnPropertyChanged(nameof(NameStart));
            }
        }
    }

    /// <summary>The name before <see cref="Ending"/>, which gives way to it in a narrow list.</summary>
    public string NameStart => _name.EndsWith(_ending, StringComparison.Ordinal) ? _name[..^_ending.Length] : _name;

    public string Detail
    {
        get => _detail;
        private set => SetField(ref _detail, value);
    }

    public bool IsWarn
    {
        get => _isWarn;
        private set => SetField(ref _isWarn, value);
    }

    public bool IsReading
    {
        get => _isReading;
        private set => SetField(ref _isReading, value);
    }

    /// <summary>The row's tooltip: OPL's card's file and the games that share it, and the full path of a card on this PC; null for none.</summary>
    public string? Tip
    {
        get => _tip;
        private set => SetField(ref _tip, value);
    }

    /// <summary>OPL's card's name (its file's without <c>.bin</c>), on the PS2 or a drive; null for the others.</summary>
    public string? CardName { get; private set; }

    /// <summary>The full path of the card's file or folder on this PC, which Show in folder shows; null for the others.</summary>
    public string? Path { get; private set; }

    /// <summary>The card, named as the list names it now; null for "The PS2" and Backups on this PC.</summary>
    public ICard? Card { get; private set; }

    /// <summary>The card as last read: a memory card's from the page's read, OPL's from the background read; null before.</summary>
    public CardRead? Read { get; private set; }

    /// <summary>A whole-card backup's record; null for the others.</summary>
    public WholeCardRecord? WholeCard { get; private set; }

    /// <summary>True for Backups on this PC.</summary>
    public bool IsBackups => Kind == CardItemKind.Backups;

    // Which of the tab's reads its card was made after.
    internal int Made { get; private set; }

    internal void Update(CardListItem shown, string? cardName, CardRead? read, WholeCardRecord? whole, ICard? card, int made)
    {
        Made = made;
        Name = shown.Name;
        Ending = shown.Ending;
        Detail = shown.Detail;
        IsWarn = shown.IsWarn;
        IsReading = shown.IsReading;
        Tip = shown.Tip;
        Path = shown.Path;
        CardName = cardName;
        Read = read;
        WholeCard = whole;
        Card = card;
    }
}
