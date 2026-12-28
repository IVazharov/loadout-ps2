using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;

namespace Loadout.App;

/// <summary>
/// The dialog "Put Loadout Bay on a USB stick" (<see cref="BayStickViewModel"/>). It closes by itself once the file is on the stick; closed any other
/// way, a copy under way stops.
/// </summary>
public partial class BayStickDialog : LoadoutWindow
{
    private readonly BayStickViewModel _model;
    private bool _opened;

    private BayStickDialog(Window owner, BayStickViewModel model)
    {
        InitializeComponent();
        StayOnScreen();
        _model = model;
        DataContext = model;
        Owner = owner;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Loaded += (_, _) => FocusList();
        Activated += (_, _) =>
        {
            // Back from File Explorer, where room was made: Copy comes on without the stick being pulled out.
            if (_opened)
            {
                _model.LookAgain();
            }

            _opened = true;
        };
        model.Closes += (_, _) => DialogResult = true;
        model.PropertyChanged += Model_OnPropertyChanged;
        Closed += (_, _) =>
        {
            model.PropertyChanged -= Model_OnPropertyChanged;
            model.Dispose();
        };
    }

    /// <summary>Shows the dialog over <paramref name="owner"/> until it is closed, and disposes its model.</summary>
    public static void Show(Window owner, BayStickViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var dialog = new BayStickDialog(owner, model);
        QuestionDialog.ChangeOpenCount(1);
        try
        {
            dialog.ShowDialog();
        }
        finally
        {
            QuestionDialog.ChangeOpenCount(-1);
        }
    }

    // A stick that comes is chosen, and the keyboard goes to it from the list or from nowhere, as when the row it was on has gone or a copy ended;
    // never from a button or the box the person went to.
    private void Model_OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(BayStickViewModel.Selected) or nameof(BayStickViewModel.CanChoose) && _model.CanChoose)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                if (IsActive && _model.CanChoose && (DriveList.IsKeyboardFocusWithin || !(Keyboard.FocusedElement is Control focused and not Window && focused.IsEnabled)))
                {
                    FocusList();
                }
            });
        }
    }

    // On the row chosen; with none on the list itself, where Down goes to its first row and Enter is Cancel's.
    private void FocusList()
    {
        if (DriveList.SelectedItem is not null && DriveList.ItemContainerGenerator.ContainerFromItem(DriveList.SelectedItem) is ListBoxItem row)
        {
            if (!row.IsKeyboardFocused)
            {
                row.Focus();
            }
        }
        else
        {
            DriveList.Focus();
        }
    }

    // A click on the row already chosen is a choice too, which the list doesn't tell.
    private void DriveList_OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject clicked && ItemsControl.ContainerFromElement(DriveList, clicked) is ListBoxItem { DataContext: BayStickItem row })
        {
            _model.Pick(row);
        }
    }

    // WPF tells a screen reader of the note's change only when asked to, once the new text is in its place; an empty one says nothing.
    private void Note_OnTargetUpdated(object? sender, DataTransferEventArgs e) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
    {
        if (NoteText.Text.Length > 0 && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
        {
            UIElementAutomationPeer.CreatePeerForElement(NoteText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    });
}
