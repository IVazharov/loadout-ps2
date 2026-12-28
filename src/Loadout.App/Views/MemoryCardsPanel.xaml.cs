using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Loadout.Cards;

namespace Loadout.App;

/// <summary>
/// The panel of PS2 Setup's tab "Memory cards" (<see cref="CardsTabViewModel"/>): the card list's keys (Left and Right on a
/// group's heading fold and unfold it, as a click on it does), its headings never selected, and its right-click menu; on the
/// right, the selected
/// card's heading with its links, its toolbar with its filter box (Ctrl+F, Esc), and its save list with SAVE DETAILS
/// (<see cref="SaveListPanel"/>), or its empty state. The splitter beside the list sets its width, which the window's layout keeps (Core's <see cref="Loadout.Cards.CardListWidth"/>).
/// After a question closes, by keyboard or mouse, the keyboard goes back where it was.
/// </summary>
public partial class MemoryCardsPanel : UserControl, ITwoLists
{
    private readonly TabKeyboard _keyboard;

    // The heading of a group that folds a press began on.
    private CardGroup? _pressedHeading;

    public MemoryCardsPanel()
    {
        InitializeComponent();
        PaneWidth.Keep(ListColumn, ListSplitter);
        _keyboard = new TabKeyboard(this, this);
        Loaded += (_, _) => ShowUnused();

        // The saves the card lists after the job, which OPL's card lists only after its whole read: the rule places the keyboard again.
        SavesPanel.RowsChanged += (_, _) => _keyboard.RowsChanged();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is CardsTabViewModel old)
            {
                old.JobEnded -= OnJobEnded;
                old.Connected -= OnConnected;
                old.UnusedSelected -= OnUnusedSelected;
            }

            if (e.NewValue is CardsTabViewModel tab)
            {
                tab.JobEnded += OnJobEnded;
                tab.Connected += OnConnected;
                tab.UnusedSelected += OnUnusedSelected;
            }
        };
    }

    ListBox ITwoLists.LeftList => CardList;

    bool ITwoLists.RightHasRows => SavesPanel.CanSelectSaves;

    bool ITwoLists.IsRightListItself(object? element) => SavesPanel.IsListItself(element);

    bool ITwoLists.IsInRightList(DependencyObject element) => SavesPanel.IsInList(element);

    void ITwoLists.ToLeftRow() => ToCardRow();

    void ITwoLists.ToRightRow() => ToSaves();

    // After a job on the save list: the save Core's rule gives, selected with it; else as ToSaves.
    void ITwoLists.TakeRightRow()
    {
        if (DataContext is not CardsTabViewModel tab || tab.SaveToTake() is not { } item || !SavesPanel.TakeSave(item))
        {
            ToSaves();
        }
    }

    // A job ended (Core's KeyboardAfterJob): once its status is shown, its Cancel gone and the toolbar on again, the keyboard goes
    // to a row of the save list or the card's row, from nowhere in the window, from a list itself or from the part of the tab the
    // rule gives; and again by the same rule each time it falls back so, until the user's next key or click.
    private void OnJobEnded(object? sender, KeyboardAfterJob after) => _keyboard.Hold(after);

    // The read of a Connect of the tab's is shown: the selected card's row, from nowhere, by the same hold.
    private void OnConnected(object? sender, EventArgs e) => _keyboard.Hold(KeyboardAfterJob.AfterConnect);

    private void OnUnusedSelected(object? sender, EventArgs e) => ShowUnused();

    // The card another page's "Open Memory cards" or the Files tab's "Go to Memory cards" selected: its row, or the save's the latter
    // is about, is scrolled to and has the keyboard, once this panel shows.
    private void ShowUnused() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
    {
        if (IsVisible && DataContext is CardsTabViewModel tab && tab.TakeUnusedToShow() && (tab.TakeSaveToShow() is not { } save || !SavesPanel.TakeSave(save)))
        {
            ToCardRow();
        }
    });

    private void ToSaves()
    {
        if (!SavesPanel.FocusSaves())
        {
            ToCardRow();
        }
    }

    private void ToCardRow() => TabKeyboard.ToRow(CardList, (DataContext as CardsTabViewModel)?.SelectedCard);

    // A click on the heading of a group that folds (OPL's game cards') opens or closes it, as its chevron does:
    // pressed and let go on the same heading, never on the chevron, whose click is its own.
    private void CardList_OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e) =>
        _pressedHeading = e.ClickCount == 1 ? FoldingHeadingAt(e.OriginalSource as DependencyObject) : null;

    private void CardList_OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        var heading = FoldingHeadingAt(e.OriginalSource as DependencyObject);
        if (heading is not null && ReferenceEquals(heading, _pressedHeading))
        {
            heading.IsFolded = !heading.IsFolded;
        }

        _pressedHeading = null;
    }

    // The group whose heading is under the mouse, when it folds and the mouse isn't on its chevron; null otherwise.
    private CardGroup? FoldingHeadingAt(DependencyObject? source)
    {
        for (var node = source; node is not null; node = node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
        {
            switch (node)
            {
                case ToggleButton:
                    return null;
                case ListBoxItem { DataContext: CardGroup { Folds: true } group } when ItemsControl.ItemsControlFromItemContainer(node) == CardList:
                    return group;
                case ListBoxItem:
                    return null;
            }
        }

        return null;
    }

    /// <summary>Ctrl+F: the keyboard goes to the filter box, its text selected; false while it doesn't show (a card with no saves).</summary>
    public bool FindSave()
    {
        if (!FilterBox.IsVisible)
        {
            return false;
        }

        FilterBox.Focus();
        FilterBox.SelectAll();
        return true;
    }

    // The filter box's ways to the list: Esc once it is empty, where the keyboard was; Down or Enter, the first save shown.
    private void FilterBox_OnToList(object? sender, EventArgs e) => SavesPanel.FocusSaves();

    private void FilterBox_OnToFirst(object? sender, EventArgs e) => SavesPanel.TakeFirst();

    // Left and Right on the heading of a group that folds (OPL's game cards') fold and unfold it.
    private void CardList_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Left or Key.Right) || Keyboard.Modifiers != ModifierKeys.None)
        {
            return;
        }

        if (Keyboard.FocusedElement is ListBoxItem { DataContext: CardGroup { Folds: true } group })
        {
            group.IsFolded = e.Key == Key.Left;
            e.Handled = true;
        }
    }

    // A heading the keyboard or the mouse came to is never selected: the card selected stays so, the keyboard on the heading.
    private void CardList_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: CardGroup } list && DataContext is CardsTabViewModel tab)
        {
            list.SelectedItem = tab.SelectedCard;
        }
    }

    // A right-click on a card selects it first, so its menu is its own; a menu without items ("The PS2", Backups on this PC)
    // doesn't open, by the mouse, Shift+F10 or the Menu key.
    private void CardList_OnContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(CardList, source) is ListBoxItem { DataContext: CardItem } row)
        {
            row.IsSelected = true;
        }

        // Asked of the tab, not of the menu, whose items may not be bound yet before it first opens.
        if (DataContext is not CardsTabViewModel { CardMenu.Count: > 0 })
        {
            e.Handled = true;
        }
    }
}
