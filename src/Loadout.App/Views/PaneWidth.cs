using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Loadout.App.Controls;
using Loadout.Cards;

namespace Loadout.App;

/// <summary>
/// The width of the list at the left of PS2 Setup's Memory cards and Files tabs, one for both, so nothing moves from one tab to the other:
/// as the splitter leaves it, dragged or by the keyboard, kept with the window's layout (Core's <see cref="CardListWidth"/>). A width that
/// can't be read or kept only costs the default next time.
/// </summary>
internal static class PaneWidth
{
    /// <summary>Gives <paramref name="list"/> the width kept, and keeps what <paramref name="splitter"/> makes of it.</summary>
    public static void Keep(ColumnDefinition list, GridSplitter splitter)
    {
        list.Width = new GridLength(CardListWidth.Parse(Kept()));
        splitter.DragCompleted += (_, _) => Store(list.ActualWidth);
        splitter.KeyUp += (_, e) =>
        {
            if (e.Key is Key.Left or Key.Right)
            {
                Store(list.ActualWidth);
            }
        };
    }

    private static string? Kept()
    {
        try
        {
            return TableColumns.Store?.Get(CardListWidth.Key);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            return null;
        }
    }

    private static void Store(double width)
    {
        try
        {
            TableColumns.Store?.Set(CardListWidth.Key, CardListWidth.Format(width));
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            // As TableColumns' own layout.
        }
    }
}
