using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Data;
using System.Windows.Threading;
using Loadout.App.Controls;
using Loadout.Files;

namespace Loadout.App;

/// <summary>
/// The window for a game's own picture (<see cref="OwnPictureViewModel"/>). It closes by itself once the picture is kept on this PC, or taken away
/// there; closed any other way nothing is changed.
/// </summary>
public partial class OwnPictureDialog : LoadoutWindow
{
    private readonly OwnPictureViewModel _model;

    private OwnPictureDialog(Window owner, OwnPictureViewModel model)
    {
        InitializeComponent();
        StayOnScreen();
        _model = model;
        DataContext = model;
        Owner = owner;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Loaded += (_, _) => (model.CanUse ? UseButton : ChooseButton).Focus();
        model.Closes += Model_OnCloses;
        Closed += (_, _) => model.Closes -= Model_OnCloses;
        model.PictureRead += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => UseButton.Focus());
    }

    /// <summary>Shows the window over <paramref name="owner"/> until it is closed.</summary>
    public static void Show(Window owner, OwnPictureViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var dialog = new OwnPictureDialog(owner, model);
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

    private void Model_OnCloses(object? sender, EventArgs e) => DialogResult = true;

    // While the picture is written on this PC the window waits for it, a moment, and then closes by itself: closed now, it couldn't say that there is no room.
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        e.Cancel |= _model.IsKeeping;
    }

    private void Picture_OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = _model.CanChoose && (DraggedFiles.KindOf(e) & (PcDrag.Files | PcDrag.Folders)) != PcDrag.Other ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    // Looked at once this has returned: the program the file comes from waits for it.
    private void Picture_OnDrop(object sender, DragEventArgs e)
    {
        Picture_OnDragOver(sender, e);
        if (e.Effects == DragDropEffects.Copy && DraggedFiles.PathsOf(e) is { Length: > 0 } paths)
        {
            Dispatcher.BeginInvoke(() =>
            {
                Activate();
                _ = _model.DropAsync(paths);
            });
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
