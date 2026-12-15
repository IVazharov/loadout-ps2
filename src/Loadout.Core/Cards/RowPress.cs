namespace Loadout.Cards;

/// <summary>
/// A press of the left mouse button on a row of the save list, from when it goes down until it is let go or a drag starts
/// (fix round 9b): whether it is a click on one of several selected rows, which then stay selected until the button is let go;
/// when the mouse has moved far enough for a drag; and which rows the drag takes, those selected as the row was pressed, never
/// one the mouse only crossed. The next Delete… or Copy to… takes what is selected, so a button let go that didn't go down on a
/// row here selects nothing.
/// </summary>
/// <typeparam name="T">A row of the list, one object for as long as it is listed.</typeparam>
public sealed class RowPress<T>
    where T : class
{
    private T? _row;
    private (double X, double Y)? _at;
    private bool _ofSeveral;

    // The rows selected before the press, and as the press left them: those the user chose.
    private IReadOnlyList<T> _before = [];
    private IReadOnlyList<T> _selected = [];

    /// <summary>
    /// The button went down at a place in the list, on <paramref name="row"/>, or on none (a scroll bar, a column header, the
    /// LOCKED heading), where no drag ever begins; any press before it is over. True for a <paramref name="plain"/> press (one
    /// click, no Ctrl or Shift) on one of several rows <paramref name="selected"/>: the list then never sees it, so they all
    /// stay selected, to be dragged together, until <see cref="LetGo"/>.
    /// </summary>
    public bool Down(T? row, double x, double y, bool plain, IReadOnlyList<T> selected)
    {
        ArgumentNullException.ThrowIfNull(selected);
        Forget();
        if (row is null)
        {
            return false;
        }

        _row = row;
        _at = (x, y);
        _before = [.. selected];

        // The list takes any other press itself, and says then what it selected (Selects).
        _ofSeveral = plain && selected.Count > 1 && selected.Contains(row);
        return _ofSeveral;
    }

    /// <summary>The rows selected once the list has taken the press: those a drag takes.</summary>
    public void Selects(IReadOnlyList<T> selected)
    {
        ArgumentNullException.ThrowIfNull(selected);
        if (_row is not null)
        {
            _selected = [.. selected];
        }
    }

    /// <summary>
    /// The mouse moved in the list: true once for a press, as it passes the system's drag distance with the button still down.
    /// With the button up, the press ended where the list didn't see it, so it is over.
    /// </summary>
    public bool Moves(double x, double y, bool down, double farX, double farY)
    {
        if (!down)
        {
            Forget();
            return false;
        }

        if (_at is not { } at || (Math.Abs(x - at.X) < farX && Math.Abs(y - at.Y) < farY))
        {
            return false;
        }

        _at = null;
        return true;
    }

    /// <summary>
    /// The rows a drag starting now takes: those selected as the press left them, whatever the list selected under the mouse
    /// since; where the press itself took the row pressed out of them (Ctrl), those selected before it; else that row alone.
    /// Only those still <paramref name="shown"/>, and none once the row pressed isn't.
    /// </summary>
    public IReadOnlyList<T> Takes(IReadOnlyCollection<T> shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        if (_row is not { } row || !shown.Contains(row))
        {
            return [];
        }

        IReadOnlyList<T> chosen = _selected.Contains(row) ? _selected : _before.Contains(row) ? _before : [row];
        return [.. chosen.Where(shown.Contains)];
    }

    /// <summary>The button was let go in the list: the row to select alone, after a press on one of several selected; null for none. The press is over.</summary>
    public T? LetGo()
    {
        var row = _ofSeveral ? _row : null;
        Forget();
        return row;
    }

    /// <summary>The press is over: a drag starts, or the mouse left the list, which doesn't see the button let go elsewhere.</summary>
    public void Forget()
    {
        _row = null;
        _at = null;
        _ofSeveral = false;
        _before = [];
        _selected = [];
    }
}
