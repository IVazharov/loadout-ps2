using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Loadout.App.Controls;
using Loadout.Files;

namespace Loadout.App;

/// <summary>
/// Games dragged from File Explorer over the Install page, all of it, from its heading to its last row: the queue, or the card in its place, is
/// outlined, and the pointer shows what the page can't take. Windows brings a Loadout that runs as administrator none of this; the card says so.
/// </summary>
public partial class MainWindow
{
    // What is dragged, looked at once as it comes over the page; null while nothing is over it. And the line round the queue.
    private PcDrag? _overInstall;
    private DropOutline? _installOutline;

    // Set by each message of a drag over the page, so that a leave that only goes to the next element isn't its end.
    private bool _isOverInstall;

    private void Install_OnDragOver(object sender, DragEventArgs e)
    {
        _isOverInstall = true;
        _overInstall ??= DraggedFiles.KindOf(e);

        // Not while a question of Loadout's stands over the window.
        var takes = InstallViewModel.TakesDrop(_overInstall.Value) && !ComponentDispatcher.IsThreadModal;
        _installOutline = DropOutline.Show(_installOutline, takes ? FindNamed<FrameworkElement>((DependencyObject)sender, "InstallQueue") : null);
        e.Effects = takes ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    // Also raised on the way from one element to the next, which the next message tells; and by Windows as the button is let go over what
    // the page can't take, when no drop comes: files from a zip or a phone then get their sentence.
    private void Install_OnDragLeave(object sender, DragEventArgs e)
    {
        _isOverInstall = false;
        var letGo = !DraggedFiles.ButtonIsDown() && !ComponentDispatcher.IsThreadModal;
        var page = (sender as FrameworkElement)?.DataContext as InstallViewModel;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (_isOverInstall)
            {
                return;
            }

            var dragged = EndInstallDrag();
            if (letGo && dragged == PcDrag.Elsewhere)
            {
                page?.NothingDropped();
            }
        });
        e.Handled = true;
    }

    // The files are looked at once this has returned: the program they come from waits for it, and must not wait for a question of Loadout's.
    private void Install_OnDrop(object sender, DragEventArgs e)
    {
        Install_OnDragOver(sender, e);
        var takes = e.Effects == DragDropEffects.Copy;
        var paths = DraggedFiles.PathsOf(e);
        _isOverInstall = false;
        EndInstallDrag();
        if (!takes || (sender as FrameworkElement)?.DataContext is not InstallViewModel page)
        {
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            Activate();
            if (paths is { Length: > 0 })
            {
                page.Add(paths);
            }
            else
            {
                // The other program gave no files after all.
                page.NothingDropped();
            }
        });
    }

    private PcDrag? EndInstallDrag()
    {
        var dragged = _overInstall;
        _overInstall = null;
        _installOutline = DropOutline.Show(_installOutline, null);
        return dragged;
    }
}
