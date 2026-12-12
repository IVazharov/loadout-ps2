using System.Collections;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Loadout.App.Controls;
using Loadout.Cards;

namespace Loadout.App;

/// <summary>
/// The Memory cards tab's save list and SAVE DETAILS (<see cref="CardsTabViewModel"/>): the list's selection, the LOCKED group
/// last, regrouped live, its keys (Ctrl+A the saves only, Del, Insert, Ctrl+C), its right-click menu, and save files dropped on
/// it.
/// </summary>
public partial class SaveListPanel : UserControl
{
    public SaveListPanel()
    {
        InitializeComponent();
    }

    /// <summary>True while saves are selected in the list shown: Esc unselects them.</summary>
    public bool HasSelectedSaves => SaveList.IsVisible && SaveList.SelectedItems.Count > 0;

    /// <summary>True while the save list shows with rows: Ctrl+A selects its saves.</summary>
    public bool CanSelectSaves => SaveList.IsVisible && SaveList.Items.Count > 0;

    /// <summary>Ctrl+A and the menu's Select all: every save, never a locked row, so "select all, Delete…" just works.</summary>
    public void SelectAllSaves()
    {
        SaveList.SelectedItems.Clear();
        foreach (var item in SaveList.Items.OfType<SaveItem>().Where(item => !item.IsLocked))
        {
            SaveList.SelectedItems.Add(item);
        }

        SaveList.Focus();
    }

    /// <summary>Esc: no save selected.</summary>
    public void UnselectSaves() => SaveList.UnselectAll();

    // Made again as the page shows: its headers sort it as the session does, its header shows the sort, and the locked rows
    // are grouped under LOCKED, last, a row that becomes locked or stops being moved at once (live grouping).
    private void SaveList_Loaded(object sender, RoutedEventArgs e)
    {
        GameColumnSort.Enable(SaveList);
        GameColumnSort.ShowSort(SaveList);
        if (CollectionViewSource.GetDefaultView(SaveList.ItemsSource) is { GroupDescriptions.Count: 0 } view)
        {
            view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(SaveItem.Group)) { CustomSort = new SavesFirst() });
            if (view is ICollectionViewLiveShaping { CanChangeLiveGrouping: true } live)
            {
                live.LiveGroupingProperties.Add(nameof(SaveItem.Group));
                live.IsLiveGrouping = true;
            }
        }

        SaveList_SelectionChanged(SaveList, null!);
    }

    // SelectedItems can't be bound: the toolbar and SAVE DETAILS get the selection from here.
    private void SaveList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is CardsTabViewModel tab)
        {
            tab.SelectSaves([.. SaveList.SelectedItems.OfType<SaveItem>()]);
        }
    }

    // Ctrl+A selects the saves only; Del is Delete… (Delete backups… on Backups on this PC); Insert is Add from a file….
    private void SaveList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not CardsTabViewModel tab)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.A when Keyboard.Modifiers == ModifierKeys.Control:
                SelectAllSaves();
                e.Handled = true;
                break;
            case Key.Delete when Keyboard.Modifiers == ModifierKeys.None:
                tab.RunSaveKey(CardCommand.Delete);
                tab.RunSaveKey(CardCommand.DeleteBackups);
                e.Handled = true;
                break;
            case Key.Insert when Keyboard.Modifiers == ModifierKeys.None:
                tab.RunSaveKey(CardCommand.AddFromFile);
                e.Handled = true;
                break;
        }
    }

    // Ctrl+C copies the picked rows as text, a line of column names first, as the Apps page's list does.
    private void SaveList_OnCopy(object sender, ExecutedRoutedEventArgs e) => TableColumns.CopyRows(SaveList);

    private void SelectAllSaves_OnClick(object sender, RoutedEventArgs e) => SelectAllSaves();

    // Files dragged from File Explorer are taken while Add from a file… is on.
    private void SaveList_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) && DataContext is CardsTabViewModel { AddItem: { IsShown: true, IsEnabled: true } }
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void SaveList_Drop(object sender, DragEventArgs e)
    {
        if (DataContext is CardsTabViewModel tab && e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            tab.DropFiles(files);
            e.Handled = true;
        }
    }

    // The saves' group (no name) before the LOCKED one.
    private sealed class SavesFirst : IComparer
    {
        public int Compare(object? x, object? y) =>
            string.CompareOrdinal((x as CollectionViewGroup)?.Name as string, (y as CollectionViewGroup)?.Name as string);
    }
}
