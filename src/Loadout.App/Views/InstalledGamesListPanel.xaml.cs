using System.Windows;
using System.Windows.Controls;
using Loadout.App.Controls;
using Loadout.Library;

namespace Loadout.App;

public partial class InstalledGamesListPanel : UserControl
{
    private InstalledGamesViewModel? _viewModel;

    public InstalledGamesListPanel()
    {
        InitializeComponent();
    }

    // SelectedItems cannot be bound, so Remove gets the selection from here. Not while the list is being made: the one game it has back from the
    // binding by then is nobody's click.
    private void GamesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_viewModel is { } viewModel && ReferenceEquals(DataContext, viewModel))
        {
            viewModel.SetSelection(GamesList.SelectedItems.Cast<InstalledGameRow>().ToList());
        }
    }

    // Ctrl+C copies the picked games as text, a line of column names first.
    private void GamesList_OnCopy(object sender, System.Windows.Input.ExecutedRoutedEventArgs e) => TableColumns.CopyRows(GamesList);

    // Made again as its page shows, the list has back from the binding the one game selected last: the several selected before are selected again, or
    // else the page hears of that one.
    private void GamesList_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is ListView list)
        {
            GameColumnSort.Enable(list);
        }

        if (DataContext is InstalledGamesViewModel viewModel)
        {
            _viewModel = viewModel;
            viewModel.SelectInList = Select;
            if (!viewModel.SelectSeveralAgain())
            {
                GamesList_SelectionChanged(GamesList, null!);
            }
        }
    }

    private void GamesList_Unloaded(object sender, RoutedEventArgs e)
    {
        // The page is made again before the old one goes: that one's own stays.
        if (_viewModel?.SelectInList == Select)
        {
            _viewModel.SelectInList = null;
        }
    }

    // Several games the page selects itself, as those just changed, whose rows are new.
    private void Select(IReadOnlyList<InstalledGameRow> games) => ListSelection.Select(GamesList, games);
}
