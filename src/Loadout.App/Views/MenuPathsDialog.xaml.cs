using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Loadout.Setup;

namespace Loadout.App;

/// <summary>
/// The paths dialog of Add item…'s "Another program on the PS2…" and PS2BBL Add…'s (<see cref="MenuPathsViewModel"/>):
/// the boxes take only the characters Loadout Bay's folder lists carry, a whole value pasted into a path box fills its
/// row, Add or Add anyway closes it with the values, and closing it any other way (X, Esc, Cancel), during the check too,
/// stops the check and adds nothing.
/// </summary>
public partial class MenuPathsDialog : LoadoutWindow
{
    private readonly MenuPathsViewModel _model;
    private bool _closed;

    private MenuPathsDialog(Window? owner, MenuPathsViewModel model)
    {
        InitializeComponent();
        StayOnScreen();
        _model = model;
        DataContext = model;
        if (owner is null)
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = true;
        }
        else
        {
            Owner = owner;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }

        AutomationProperties.SetName(this, model.Title);
        AutomationProperties.SetHelpText(this, model.Body);
        // Confirm sets DialogResult true, which closes it through here too: only then does it keep the values.
        Closing += (_, _) =>
        {
            _closed = true;
            _model.Closed(DialogResult == true);
        };

        // The keyboard starts in the first path box.
        Loaded += (_, _) =>
        {
            if (RowList.ItemContainerGenerator.ContainerFromIndex(0) is FrameworkElement first && FirstPathBox(first) is { } box)
            {
                box.Focus();
            }
        };
    }

    /// <summary>True when the dialog closed with the values (<see cref="MenuPathsViewModel.Result"/>); false for Cancel.</summary>
    public static bool Ask(Window owner, MenuPathsViewModel model) => Ask(owner, model, dialog => dialog.ShowDialog());

    // Ask with the dialog shown by show, ShowDialog in the app (the off-screen checks drive it without a window).
    internal static bool Ask(Window? owner, MenuPathsViewModel model, Func<MenuPathsDialog, bool?> show)
    {
        ArgumentNullException.ThrowIfNull(model);
        var dialog = new MenuPathsDialog(owner, model);
        QuestionDialog.ChangeOpenCount(1);
        try
        {
            return show(dialog) == true && model.Result is not null;
        }
        finally
        {
            QuestionDialog.ChangeOpenCount(-1);
        }
    }

    private static TextBox? FirstPathBox(DependencyObject parent)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            // A path box, not the partition box's own text box (an editable ComboBox's).
            if (child is TextBox { Tag: "PathBox" } box)
            {
                return box;
            }

            if (FirstPathBox(child) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    // Confirm checks on the PS2 first; the dialog closes when the item goes in.
    private async void Confirm_OnClick(object sender, RoutedEventArgs e)
    {
        if (await _model.ConfirmAsync().ConfigureAwait(true) && !_closed)
        {
            DialogResult = true;
        }
    }

    // A row's state line and the note under the rows are live regions: WPF tells a screen reader of their change only when
    // asked to, once the new text is in its place; an empty line says nothing.
    private void LiveLine_TargetUpdated(object? sender, DataTransferEventArgs e)
    {
        if (sender is not TextBlock line)
        {
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (line.Text.Length > 0 && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            {
                UIElementAutomationPeer.CreatePeerForElement(line)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            }
        });
    }

    // A row on None takes no typing: its path box takes only a whole value pasted, which sets the device.
    private void Path_OnPreviewTextInput(object sender, TextCompositionEventArgs e) =>
        e.Handled = !e.Text.All(MenuPaths.IsPathChar) || sender is TextBox { DataContext: PathRowViewModel { TakesPath: false } };

    private void Partition_OnPreviewTextInput(object sender, TextCompositionEventArgs e) => e.Handled = !e.Text.All(MenuPaths.IsPartitionChar);

    // A whole value fills its row; a path of the box's characters goes in, its first '/' left out; anything else is refused.
    private void Path_OnPasting(object sender, DataObjectPastingEventArgs e)
    {
        e.CancelCommand();
        if (sender is not TextBox { DataContext: PathRowViewModel row } box
            || e.SourceDataObject.GetData(DataFormats.UnicodeText, true) is not string text
            || _model.Paste(row.Index, text, out var path)
            || path is null)
        {
            return;
        }

        // Text put in by code isn't held to MaxLength, so the paste is cut to the room left.
        var room = box.MaxLength > 0 ? Math.Max(0, box.MaxLength - (box.Text.Length - box.SelectionLength)) : path.Length;
        box.SelectedText = path[..Math.Min(path.Length, room)];
        box.CaretIndex = box.SelectionStart + box.SelectionLength;
    }

    // The partition box's text takes a partition's 32 characters at most, as Loadout Bay's guard reads one.
    private void Partition_OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not ComboBox box)
        {
            return;
        }

        box.ApplyTemplate();
        if (box.Template?.FindName("PART_EditableTextBox", box) is TextBox text)
        {
            text.MaxLength = LauncherValue.PartitionMax;
        }
    }

    private void Partition_OnPasting(object sender, DataObjectPastingEventArgs e)
    {
        if (e.SourceDataObject.GetData(DataFormats.UnicodeText, true) is not string text || !text.All(MenuPaths.IsPartitionChar))
        {
            e.CancelCommand();
        }
    }
}
