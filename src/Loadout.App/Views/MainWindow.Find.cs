using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using Loadout.App.Controls;

namespace Loadout.App;

/// <summary>
/// Find a game on Installed Games, Install and Artwork (<see cref="FindGameViewModel"/>): Ctrl+F, the box's ways into the list under it, and that
/// nothing was found, told to a screen reader.
/// </summary>
public partial class MainWindow
{
    // Ctrl+F: the box, which a list of fewer than ten games shows only now, with its text selected. False with no game to find.
    private bool FindAGame(IFindsGames page)
    {
        if (!page.Find.Use())
        {
            return false;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (FindNamed<FindBox>(PageHost, "FindGameBox") is { IsVisible: true } box)
            {
                box.Focus();
                box.SelectAll();
            }
        });
        return true;
    }

    private void FindGame_OnToList(object? sender, EventArgs e) => ToGame(first: false);

    private void FindGame_OnToFirst(object? sender, EventArgs e) => ToGame(first: true);

    // Show all hides its own link: the keyboard goes to the list, so it never loses its place.
    private void ShowAllGames_OnClick(object sender, RoutedEventArgs e) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => ToGame(first: false));

    // Left empty, the box of a short list goes again; a frame later, as the keyboard may only go round a menu or another window and back.
    private void FindGame_OnFocusChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not FindBox { DataContext: FindGameViewModel find } box)
        {
            return;
        }

        if (e.NewValue is true)
        {
            find.Use();
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            // Not while its own menu is open, whose Paste is for it.
            if (!box.IsKeyboardFocusWithin && IsActive && box.ContextMenu is not { IsOpen: true })
            {
                find.Leave();
            }
        });
    }

    // The keyboard to a row of the page's list: the first one shown, which is selected alone, or the one selected already.
    private void ToGame(bool first)
    {
        if (PageList() is not { Items.Count: > 0 } list)
        {
            return;
        }

        var item = first ? list.Items[0] : list.SelectedItem ?? list.Items[0];
        if (first)
        {
            list.SelectAlone(item);
        }

        TabKeyboard.ToRow(list, item);
    }

    // That nothing matches, told as the keyboard is in the box: WPF tells a screen reader of a live region's change only when asked to. Not
    // again at each letter typed after that.
    private void NoGame_TargetUpdated(object? sender, DataTransferEventArgs e)
    {
        if (sender is not TextBlock { DataContext: FindGameViewModel find } text)
        {
            return;
        }

        var told = text.Tag is true;
        text.Tag = find.NothingMatches;
        if (told || !find.NothingMatches)
        {
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            {
                UIElementAutomationPeer.CreatePeerForElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            }
        });
    }
}
