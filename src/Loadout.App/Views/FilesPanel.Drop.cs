using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Loadout.App.Controls;
using Loadout.Files;

namespace Loadout.App;

/// <summary>
/// Files dragged from File Explorer over the Files tab: the folder or place under the pointer is outlined, the footer says where they go or
/// why nowhere, and the pointer shows it too. Windows brings a Loadout that runs as administrator none of this; the footer says so instead.
/// </summary>
public partial class FilesPanel
{
    // How near a list's edge the pointer scrolls it, and how often.
    private const double ScrollEdge = 24;
    private static readonly TimeSpan ScrollEvery = TimeSpan.FromMilliseconds(80);

    // What is dragged, looked at once as it comes over the tab; null while nothing is over it. And the line round where it would go.
    private PcDrag? _dragged;
    private DropOutline? _outline;
    private DateTime _scrolled;

    // Set by each message of a drag over the tab, so that a leave that only goes to the next element isn't its end.
    private bool _over;

    private void Drag_OnOver(object sender, DragEventArgs e)
    {
        if (Tab is not { } tab)
        {
            return;
        }

        _over = true;
        _dragged ??= DraggedFiles.KindOf(e);
        var asks = ComponentDispatcher.IsThreadModal;
        var at = e.OriginalSource as DependencyObject;
        UIElement? target;
        DropAnswer answer;
        if (ReferenceEquals(sender, PlacesList))
        {
            var place = PlaceAt(at);
            answer = tab.DragOver(place, _dragged.Value, asks);
            target = Above<ListBoxItem>(at);
            ScrollAtEdge(PlacesList, e);
        }
        else
        {
            var row = Above<ListViewItem>(at);
            answer = tab.DragOver(row?.DataContext as FolderRow, _dragged.Value, asks);
            target = row is { DataContext: FolderRow { IsFolder: true } } ? row : FilesList;
            ScrollAtEdge(FilesList, e);
        }

        _outline = DropOutline.Show(_outline, answer.Takes ? target : null);
        e.Effects = answer.Takes ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    // Also raised on the way from one element to the next, which the next message tells; and by Windows as the button is let go over what
    // takes nothing, when no drop comes: the footer then keeps why.
    private void Drag_OnLeave(object sender, DragEventArgs e)
    {
        _over = false;
        var letGo = !DraggedFiles.ButtonIsDown();
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (!_over)
            {
                EndDrag(letGo);
            }
        });
        e.Handled = true;
    }

    // The copy begins once this has returned: the program the files come from waits for it, and must not wait for a question of Loadout's.
    private void Drag_OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        Drag_OnOver(sender, e);
        var takes = e.Effects == DragDropEffects.Copy;
        var at = e.OriginalSource as DependencyObject;
        var into = !takes || Tab is not { } tab ? null
            : ReferenceEquals(sender, PlacesList) ? PlaceAt(at)?.Row.Place is { } place ? new DropInto(place, string.Empty) : null
            : tab.DropOn(Above<ListViewItem>(at)?.DataContext as FolderRow);
        var paths = DraggedFiles.PathsOf(e);
        _over = false;
        EndDrag(letGo: true);
        if (into is not null && paths is { Length: > 0 })
        {
            Dispatcher.BeginInvoke(() =>
            {
                Window.GetWindow(this)?.Activate();
                Tab?.Drop(into, paths);
            });
        }
        else if (takes)
        {
            // The other program gave no files after all.
            Tab?.NothingDropped();
        }
    }

    private void EndDrag(bool letGo)
    {
        _dragged = null;
        _outline = DropOutline.Show(_outline, null);
        Tab?.DragEnds(letGo);
    }

    // A folder or place further down is reached by holding the pointer near the edge, as in File Explorer.
    private void ScrollAtEdge(ListBox list, DragEventArgs e)
    {
        var y = e.GetPosition(list).Y;
        var up = y < ScrollEdge;
        if ((!up && y < list.ActualHeight - ScrollEdge) || DateTime.UtcNow - _scrolled < ScrollEvery)
        {
            return;
        }

        _scrolled = DateTime.UtcNow;
        var scroller = Below<ScrollViewer>(list).FirstOrDefault();
        if (up)
        {
            scroller?.LineUp();
        }
        else
        {
            scroller?.LineDown();
        }
    }
}
