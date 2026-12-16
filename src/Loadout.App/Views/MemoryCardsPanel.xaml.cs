using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Loadout.App;

/// <summary>
/// The panel of PS2 Setup's tab "Memory cards" (<see cref="CardsTabViewModel"/>): the card list's keys (Left and Right on a
/// group's heading fold and unfold it, as a click on it does), its headings never selected, and its right-click menu; on the
/// right, the selected
/// card's heading with its links, its toolbar with its filter box (Ctrl+F, Esc), and its save list with SAVE DETAILS
/// (<see cref="SaveListPanel"/>), or its empty state. The splitter beside the list sets its width, which the window's layout keeps (Core's <see cref="Loadout.Cards.CardListWidth"/>).
/// After a question closes, by keyboard or mouse, the keyboard goes back where it was.
/// </summary>
public partial class MemoryCardsPanel : UserControl
{
    // Where the keyboard last was in the panel, and the heading of a group that folds a press began on.
    private IInputElement? _lastFocus;
    private CardGroup? _pressedHeading;

    public MemoryCardsPanel()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            ListColumn.Width = new GridLength(Loadout.Cards.CardListWidth.Parse(KeptWidth()));
            QuestionDialog.StaticPropertyChanged += OnQuestionChanged;
        };
        Unloaded += (_, _) => QuestionDialog.StaticPropertyChanged -= OnQuestionChanged;
        PreviewGotKeyboardFocus += (_, e) => _lastFocus = e.NewFocus;
    }

    // A question closed: once the window is back, the keyboard goes where it was, the control that opened the question, or the
    // save list when that can't take it now, as a button a job turned off (Tester I's I14). Never over a place the question's
    // answer or WPF gave it meanwhile: only when nothing in the window has it, as after a click on the question's button.
    private void OnQuestionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(QuestionDialog.IsOpen) && !QuestionDialog.IsOpen && IsVisible)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, KeyboardBack);
        }
    }

    private void KeyboardBack()
    {
        if (!IsVisible || QuestionDialog.IsOpen || Window.GetWindow(this) is not { IsActive: true } window
            || (Keyboard.FocusedElement is DependencyObject now && !ReferenceEquals(now, window) && window.IsAncestorOf(now)))
        {
            return;
        }

        if (_lastFocus is UIElement { IsVisible: true, IsEnabled: true, Focusable: true } last && IsAncestorOf(last) && last.Focus())
        {
            return;
        }

        if (SavesPanel.IsVisible)
        {
            SavesPanel.FocusSaves();
        }
        else
        {
            CardList.Focus();
        }
    }

    // A click on the heading of a group that folds (OPL's game cards') opens or closes it, as its chevron does (Tester I's I6):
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

    // Esc in the filter box clears it, and once it is empty goes to the list.
    private void FilterBox_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || Keyboard.Modifiers != ModifierKeys.None || DataContext is not CardsTabViewModel tab)
        {
            return;
        }

        if (tab.SaveFilter.Length > 0)
        {
            tab.SaveFilter = string.Empty;
        }
        else
        {
            SavesPanel.FocusSaves();
        }

        e.Handled = true;
    }

    // The list's width the window's layout keeps; null for none, or when it can't be read.
    private static string? KeptWidth()
    {
        try
        {
            return Controls.TableColumns.Store?.Get(Loadout.Cards.CardListWidth.Key);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            return null;
        }
    }

    // The list's width, as the splitter left it, kept with the window's layout; losing it only costs the default next time.
    private void ListSplitter_OnDragCompleted(object sender, DragCompletedEventArgs e) => KeepWidth();

    // The splitter moved by the keyboard (Left and Right, the fix 6 review's M3): its width kept as a drag's.
    private void ListSplitter_OnKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right)
        {
            KeepWidth();
        }
    }

    private void KeepWidth()
    {
        try
        {
            Controls.TableColumns.Store?.Set(Loadout.Cards.CardListWidth.Key, Loadout.Cards.CardListWidth.Format(ListColumn.ActualWidth));
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            // As TableColumns' own layout: a width not kept is only the default at the next start.
        }
    }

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

/// <summary>The card list's rows: a group's heading takes the heading's look, a card the card's.</summary>
public sealed class CardRowStyleSelector : StyleSelector
{
    /// <summary>The style of a group's heading row.</summary>
    public Style? Heading { get; set; }

    /// <summary>The style of a card's row.</summary>
    public Style? Card { get; set; }

    public override Style? SelectStyle(object item, DependencyObject container) => item is CardGroup ? Heading : Card;
}
