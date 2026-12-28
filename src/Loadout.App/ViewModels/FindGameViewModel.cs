using System.Collections;
using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Input;
using Loadout.Library;

namespace Loadout.App;

/// <summary>A page with Find a game over its list: Installed Games, for the PS2 and for a drive, Install and Artwork.</summary>
public interface IFindsGames
{
    FindGameViewModel Find { get; }
}

/// <summary>
/// Find a game over one page's list, by Core's one rule (<see cref="GameFind"/>). The page's collection keeps every game, as what it counts,
/// installs and saves is all of them; its view, which the list shows, leaves out what the box hides, so a hidden game is never in the list's
/// selection, nor taken by its Ctrl+A. The page drops it from its own selection as it hears of the change.
/// </summary>
public sealed class FindGameViewModel : ObservableObject
{
    private readonly GameFind _find = new();

    // Held here, with its filter: WPF would make a new one, without it, once no list shows this one.
    private readonly ICollectionView _view;
    private readonly Func<object, FindableGame> _names;
    private readonly Action _changed;
    private readonly Func<IEnumerable<object>>? _unsaved;

    /// <param name="rows">The page's collection, which its list is bound to.</param>
    /// <param name="names">What a row goes by.</param>
    /// <param name="tip">The box's tooltip, by what the page's games go by.</param>
    /// <param name="changed">The page drops what is hidden now from its selection, and says its header again.</param>
    /// <param name="unsaved">The rows with changes not saved.</param>
    public FindGameViewModel(IList rows, Func<object, FindableGame> names, string tip, Action changed, Func<IEnumerable<object>>? unsaved = null)
    {
        _names = names ?? throw new ArgumentNullException(nameof(names));
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));
        _unsaved = unsaved;
        Tip = tip;
        _view = CollectionViewSource.GetDefaultView(rows);
        _view.Filter = Shows;
        ShowAllCommand = new RelayCommand(Clear);
    }

    /// <summary>What the box holds.</summary>
    public string Text
    {
        get => _find.Text;
        set
        {
            if (!string.Equals(value ?? string.Empty, _find.Text, StringComparison.Ordinal))
            {
                _find.Type(value ?? string.Empty, Unsaved());
                Refresh();
            }
        }
    }

    public string Tip { get; }

    /// <summary>Whether the box shows (<see cref="GameFind.IsOffered"/>).</summary>
    public bool IsOffered => _find.IsOffered;

    /// <summary>How many games the list shows while something is typed; null while it shows them all.</summary>
    public int? Found => _find.Found;

    /// <summary>True when what is typed hides every game: the list's place then says so, with Show all.</summary>
    public bool NothingMatches => _find.NothingMatches;

    public string NothingText => _find.NothingMatches ? GamesTexts.NoGameMatches(_find.Text) : string.Empty;

    /// <summary>The link Show all, and whatever else takes the text away: every game is shown again.</summary>
    public ICommand ShowAllCommand { get; }

    /// <summary>Whether the list shows a row.</summary>
    public bool Shows(object row) => _find.Shows(_names(row));

    /// <summary>Those of <paramref name="rows"/> the list shows: what a page takes for selected.</summary>
    public T[] Among<T>(IEnumerable<T> rows)
        where T : class => [.. rows.Where(Shows)];

    /// <summary>The page's list was read, and holds these rows next: said before they are put in it, so each is shown or hidden as it comes.</summary>
    public void Read(IEnumerable<object> rows)
    {
        var typed = _find.Text;
        _find.Read([.. rows.Select(_names)], Unsaved());
        if (typed != _find.Text)
        {
            Refresh();
        }
        else
        {
            Tell();
        }
    }

    /// <summary>A row the page selects by itself, as the game just saved: the text goes if it hides it.</summary>
    public void MustShow(object row)
    {
        if (_find.MustShow(_names(row)))
        {
            Refresh();
        }
    }

    public void Clear() => Text = string.Empty;

    /// <summary>Ctrl+F, or the keyboard comes into the box: it shows, in a short list too, until it is left empty. False without a game to find.</summary>
    public bool Use()
    {
        _find.Use(true);
        OnPropertyChanged(nameof(IsOffered));
        return IsOffered;
    }

    /// <summary>The keyboard left the box.</summary>
    public void Leave()
    {
        _find.Use(false);
        OnPropertyChanged(nameof(IsOffered));
    }

    private string[] Unsaved() => [.. (_unsaved?.Invoke() ?? []).Select(row => _names(row).Key)];

    private void Refresh()
    {
        // The list first: it unselects what it no longer shows, and tells the page.
        _view.Refresh();
        Tell();
    }

    private void Tell()
    {
        _changed();
        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(IsOffered));
        OnPropertyChanged(nameof(Found));
        OnPropertyChanged(nameof(NothingMatches));
        OnPropertyChanged(nameof(NothingText));
    }
}
