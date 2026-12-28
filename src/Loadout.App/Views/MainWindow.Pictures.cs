using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Loadout.App.Controls;
using Loadout.Files;
using Loadout.Persistence;

namespace Loadout.App;

/// <summary>
/// The Artwork page's own pictures: the window for one, Windows' dialog to choose it, and a picture dragged from File Explorer over the page, which
/// outlines the game it would go to. The page tells of a drop that can't be used, also of one beside the games.
/// </summary>
public partial class MainWindow
{
    // The folder of the picture chosen last; the person's Pictures at first.
    private string? _pictureFolder;

    // What is dragged, looked at once as it comes over the page; null while nothing is over it. And the line round the game.
    private PcDrag? _overArtwork;
    private DropOutline? _gameOutline;

    // Set by each message of a drag over the page, so that a leave that only goes to the next element isn't its end.
    private bool _isOverArtwork;

    private void SetUpPictures(ArtworkViewModel artwork)
    {
        artwork.ShowPicture = picture => OwnPictureDialog.Show(this, picture);
        artwork.AskPicture = () =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Choose a picture",
                Filter = "Pictures|*.png;*.jpg;*.jpeg;*.jfif;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.heic;*.heif;*.avif|All files|*.*",
                InitialDirectory = DialogFolder.Of(_pictureFolder ?? string.Empty, UserFolders.Pictures),
                CheckFileExists = true,
            };
            if (dialog.ShowDialog(OwnedWindows.OfType<OwnPictureDialog>().FirstOrDefault() ?? (Window)this) != true)
            {
                return null;
            }

            _pictureFolder = Path.GetDirectoryName(dialog.FileName);
            return dialog.FileName;
        };
    }

    private void Artwork_OnDragOver(object sender, DragEventArgs e)
    {
        _isOverArtwork = true;
        _overArtwork ??= DraggedFiles.KindOf(e);

        // Not while a window of Loadout's stands over this one, nor while the page works.
        var takes = InstallViewModel.TakesDrop(_overArtwork.Value) && !ComponentDispatcher.IsThreadModal
            && (sender as FrameworkElement)?.DataContext is ArtworkViewModel { IsIdle: true };
        _gameOutline = DropOutline.Show(_gameOutline, takes ? GameAt(e) : null);
        e.Effects = takes ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    // Also raised on the way from one element to the next, which the next message tells; and by Windows as the button is let go over what the page
    // can't take, when no drop comes: a picture from a zip or a phone then gets its sentence.
    private void Artwork_OnDragLeave(object sender, DragEventArgs e)
    {
        _isOverArtwork = false;
        var letGo = !DraggedFiles.ButtonIsDown() && !ComponentDispatcher.IsThreadModal;
        var page = (sender as FrameworkElement)?.DataContext as ArtworkViewModel;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (!_isOverArtwork && EndArtworkDrag() == PcDrag.Elsewhere && letGo)
            {
                _ = page?.DropAsync(null, null);
            }
        });
        e.Handled = true;
    }

    // Looked at once this has returned: the program the file comes from waits for it, and must not wait for a window of Loadout's.
    private void Artwork_OnDrop(object sender, DragEventArgs e)
    {
        Artwork_OnDragOver(sender, e);
        var takes = e.Effects == DragDropEffects.Copy;
        var (paths, row) = (DraggedFiles.PathsOf(e), GameAt(e)?.DataContext as ArtworkRow);
        _isOverArtwork = false;
        EndArtworkDrag();
        if (takes && (sender as FrameworkElement)?.DataContext is ArtworkViewModel page)
        {
            Dispatcher.BeginInvoke(() =>
            {
                Activate();
                if (row is not null && PageList() is { } list && list.Items.Contains(row))
                {
                    list.SelectAlone(row);
                }

                _ = page.DropAsync(paths, row);
            });
        }
    }

    private PcDrag? EndArtworkDrag()
    {
        var dragged = _overArtwork;
        _overArtwork = null;
        _gameOutline = DropOutline.Show(_gameOutline, null);
        return dragged;
    }

    // The row of the list of games the pointer is over; null beside them.
    private static ListViewItem? GameAt(DragEventArgs e)
    {
        for (var at = e.OriginalSource as DependencyObject; at is not null; at = at is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
        {
            if (at is ListViewItem { DataContext: ArtworkRow } row)
            {
                return row;
            }
        }

        return null;
    }
}
