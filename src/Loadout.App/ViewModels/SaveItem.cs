using System.Windows.Media;
using Loadout.Cards;

namespace Loadout.App;

/// <summary>
/// A row of the save list (Core's <see cref="SaveListRow"/>): Cover, the game's cover, else the plain card icon, or the lock
/// of a locked row; Icon, the save's own icon at 40 × 40, an empty square in AppDivider until it is read, the plain card icon
/// for one that can't be drawn (the UX review's UX-019), nothing without one; Name with line 2 (AppWarn when <see cref="Line2IsWarn"/>); Size; Saved with its tooltip; and the row's tooltip. It
/// stays the same object while its card is selected and the save is on it, so the selection and the keyboard stay on it
/// while the card is read again. The locked rows are grouped under "LOCKED" by <see cref="Group"/>.
/// </summary>
public sealed class SaveItem : ObservableObject
{
    private SaveListRow _row;
    private ImageSource? _cover;
    private ImageSource? _icon;
    private bool _iconMissing;

    internal SaveItem(SaveListRow row)
    {
        _row = row;
        Key = row.Key;
    }

    /// <summary>The row's key in its list (<see cref="SaveListRow.Key"/>).</summary>
    public string Key { get; }

    /// <summary>The row as Core gives it.</summary>
    public SaveListRow Row => _row;

    public string Name => _row.Name;

    public string? Line2 => _row.Line2;

    public bool HasLine2 => _row.Line2 is not null;

    public bool Line2IsWarn => _row.Line2IsWarn;

    /// <summary>The KB the save takes, which Size sorts by.</summary>
    public int Kb => _row.Kb;

    public string SizeText => _row.SizeText;

    /// <summary>When the save was saved (UTC), which Saved sorts by.</summary>
    public DateTime? Saved => _row.Saved;

    public string SavedText => _row.SavedText;

    public string? SavedTip => _row.SavedTip;

    /// <summary>The save's folder name as SAVE DETAILS shows it: the Folder column, hidden until the user shows it.</summary>
    public string FolderName => _row.FolderName;

    /// <summary>The row's tooltip: the save's folder name, and on a card image its files with their sizes.</summary>
    public string Tooltip => _row.Tooltip;

    public bool IsLocked => _row.IsLocked;

    /// <summary>The group the row is listed in: "LOCKED" for a locked row, else none (empty).</summary>
    public string Group => _row.IsLocked ? CardTexts.LockedGroup : string.Empty;

    /// <summary>The cover's name for a screen reader: "Cover of KINGDOM HEARTS II".</summary>
    public string CoverName => CardTexts.CoverOf(_row.Name);

    /// <summary>The icon's name for a screen reader: "Icon of KINGDOM HEARTS II".</summary>
    public string IconName => CardTexts.IconOf(_row.Name);

    /// <summary>
    /// The game's cover, cached as the Artwork page caches it and decoded off the UI thread; null without one. A locked row
    /// shows the lock instead.
    /// </summary>
    public ImageSource? Cover
    {
        get => _cover;
        private set
        {
            if (SetField(ref _cover, value))
            {
                OnPropertyChanged(nameof(ShowsCover));
                OnPropertyChanged(nameof(ShowsCardIcon));
            }
        }
    }

    /// <summary>True while the cover shows: a row that isn't locked, with a cover.</summary>
    public bool ShowsCover => !IsLocked && _cover is not null;

    /// <summary>True while the plain card icon stands for the cover: a row that isn't locked, without one.</summary>
    public bool ShowsCardIcon => !IsLocked && _cover is null;

    /// <summary>The save's own icon, 40 × 40 on a transparent ground; null until it is read, and without one.</summary>
    public ImageSource? Icon
    {
        get => _icon;
        private set
        {
            if (SetField(ref _icon, value))
            {
                OnPropertyChanged(nameof(HasIcon));
                OnPropertyChanged(nameof(ShowsIconSquare));
            }
        }
    }

    public bool HasIcon => _icon is not null;

    /// <summary>True until the icon is read: the empty square in AppDivider. A save without one shows nothing.</summary>
    public bool ShowsIconSquare => _row.HasIcon && _icon is null && !_iconMissing;

    /// <summary>True for an icon that was looked for and can't be drawn: the plain card icon stands for it.</summary>
    public bool ShowsPlainIcon => _row.HasIcon && _icon is null && _iconMissing;

    internal void Update(SaveListRow row)
    {
        var was = _row;
        _row = row;
        if (was == row)
        {
            return;
        }

        // Its group by name too, so the list's live grouping moves a row that became locked, or stopped being (F8).
        OnPropertyChanged(string.Empty);
        if (was.IsLocked != row.IsLocked)
        {
            OnPropertyChanged(nameof(Group));
        }
    }

    internal void ShowCover(ImageSource? cover) => Cover = cover;

    // The icon read: its still, or none (the square goes).
    internal void ShowIcon(ImageSource? icon)
    {
        _iconMissing = icon is null;
        Icon = icon;
        OnPropertyChanged(nameof(ShowsIconSquare));
        OnPropertyChanged(nameof(ShowsPlainIcon));
    }
}
