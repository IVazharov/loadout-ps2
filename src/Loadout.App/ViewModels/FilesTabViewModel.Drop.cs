using Loadout.Files;

namespace Loadout.App;

/// <summary>
/// Files and folders dragged from this PC over the Files tab. Where they go, and why nowhere, is Core's (<see cref="FilesBrowser.DragOver"/>):
/// the footer says it while they are over the tab, and the copy itself is a job as Add from this PC's.
/// </summary>
public sealed partial class FilesTabViewModel
{
    /// <summary>True while what is dragged can be dropped where the pointer is: the footer names the folder in AppAccent.</summary>
    public bool DragTakes => _files.Drag is { Takes: true };

    /// <summary>True while it can't, and once it was dropped there all the same: the footer says why in AppWarn.</summary>
    public bool DragRefused => _files.DropRefused;

    /// <summary>Something is dragged over the list, on <paramref name="row"/> or beside the rows; <paramref name="asks"/> while a question stands over the window.</summary>
    internal DropAnswer DragOver(FolderRow? row, PcDrag dragged, bool asks) => _files.DragOver(row?.Name, dragged, asks);

    /// <summary>The same over the places, on a row or, with null, their heading or the space under them.</summary>
    internal DropAnswer DragOver(PlaceItem? place, PcDrag dragged, bool asks) => _files.DragOverPlace(place?.Row, dragged, asks);

    /// <summary>The drag left the tab, or ended; <paramref name="letGo"/> where the button was let go over a target that takes nothing.</summary>
    internal void DragEnds(bool letGo) => _files.DragEnds(letGo);

    /// <summary>Where a drop goes; null for nowhere. Asked as the drop comes, as the tab may show something else once it is worked on.</summary>
    internal DropInto? DropOn(FolderRow? row) => _files.DropOn(row?.Name);

    /// <summary>A drop that was taken brought no files: the footer says so.</summary>
    internal void NothingDropped() => _files.Say(FilesTexts.NothingDropped);

    /// <summary>The dropped files are copied: as any job, with its question where there is something to ask.</summary>
    internal void Drop(DropInto into, IReadOnlyList<string> paths) => Press(_jobs.DropAsync(into, paths));
}
