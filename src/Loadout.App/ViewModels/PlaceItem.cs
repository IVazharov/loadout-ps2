using System.Collections.ObjectModel;
using Loadout.Files;

namespace Loadout.App;

/// <summary>A heading among a list's rows, which the keyboard reaches and nothing selects.</summary>
public interface IRowHeading
{
}

/// <summary>
/// A row of the Files tab's places (Core's <see cref="PlaceRow"/>), two lines; the same object from one read to the next, so the keyboard
/// stays on it.
/// </summary>
public sealed class PlaceItem : ObservableObject
{
    private PlaceRow _row;

    internal PlaceItem(PlaceRow row) => _row = row;

    /// <summary>What it is now.</summary>
    public PlaceRow Row => _row;

    public string Name => _row.Name;

    public string Detail => _row.Detail;

    public string Tip => _row.Tip;

    /// <summary>What the place holds, the start of its second line, which is cut where the row is narrow; empty for none.</summary>
    public string Holds => _row.Holds;

    /// <summary>The rest of the second line, which always shows: the place's room, after <see cref="Holds"/> with a dot between them.</summary>
    public string Room => _row.Holds.Length == 0 ? _row.Room : _row.Detail[_row.Holds.Length..];

    /// <summary>A slot, port or hard disk with nothing in it.</summary>
    public bool IsDim => _row.Dim;

    /// <summary>The second line is a warning.</summary>
    public bool IsWarn => _row.Warns;

    public bool IsLocked => _row.Locked;

    public bool IsIndented => _row.Indented;

    /// <summary>The row of the PS2's own partitions, which opens and closes.</summary>
    public bool Folds => _row.IsOpen is not null;

    public bool IsOpen => _row.IsOpen == true;

    /// <summary>What a screen reader says of a row that folds.</summary>
    public string Status => _row.IsOpen is not { } open ? string.Empty : open ? "Open" : "Folded";

    /// <summary>A partition's own menu.</summary>
    public ObservableCollection<FileCommandItem> Menu { get; } = [];

    internal void Update(PlaceRow row)
    {
        if (!Equals(_row, row))
        {
            _row = row;
            OnPropertyChanged(string.Empty);
        }
    }
}

/// <summary>The heading HARD DISK among the places, with its menu of partitions.</summary>
public sealed class PlacesHeading : ObservableObject, IRowHeading
{
    private DiskHeading _heading = PlacesPane.Heading(null);

    /// <summary>The heading whole, and as it is where the pane is too narrow for that.</summary>
    public string Text => _heading.Text;

    public string Narrow => _heading.Narrow;

    public string Tip => _heading.Tip;

    public bool HasMenu => _heading.HasMenu;

    /// <summary>Make partition… and Remove partition….</summary>
    public ObservableCollection<FileCommandItem> Menu { get; } = [];

    internal void Update(DiskHeading heading)
    {
        if (_heading != heading)
        {
            _heading = heading;
            OnPropertyChanged(string.Empty);
        }
    }
}
