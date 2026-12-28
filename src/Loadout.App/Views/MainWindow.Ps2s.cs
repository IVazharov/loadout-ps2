using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Loadout.App.Controls;
using Loadout.Bay;

namespace Loadout.App;

/// <summary>The window's part of several PS2s: the menu at the foot of the rail, and the keys of Settings' list.</summary>
public partial class MainWindow
{
    private void Ps2Menu_OnClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel model && sender is Button { ContextMenu: { } menu } button)
        {
            Fill(menu, model, () => ShowPs2sInSettings(model));
            menu.PlacementTarget = button;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
            menu.IsOpen = true;
        }
    }

    // The same with the right mouse button, or the menu key on the link.
    private void Ps2Menu_OnContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (DataContext is MainViewModel model && sender is Button { ContextMenu: { } menu })
        {
            Fill(menu, model, () => ShowPs2sInSettings(model));
        }
    }

    /// <summary>The menu's items as they are now: the PS2s, the one picked ticked, and Settings' list of them.</summary>
    internal static void Fill(ContextMenu menu, MainViewModel model, Action settings)
    {
        model.Ps2s.WhyChanged();
        menu.Items.Clear();
        foreach (var row in model.Ps2s.Rows)
        {
            var said = new StackPanel();
            said.Children.Add(new TextBlock { Text = row.Name });
            if (row.Why is { } why)
            {
                var second = new TextBlock { Text = why };
                second.SetResourceReference(StyleProperty, "Text.Detail");
                second.SetResourceReference(TextBlock.ForegroundProperty, "AppMuted");
                said.Children.Add(second);
            }

            var item = new ChoiceMenuItem { Header = said, IsChecked = row.IsPicked, IsEnabled = row.CanPick, Command = row.PickCommand };
            AutomationProperties.SetName(item, row.Name + (row.Why is null ? string.Empty : ", " + row.Why));
            menu.Items.Add(item);
        }

        menu.Items.Add(new Separator());
        var toSettings = new MenuItem { Header = Ps2Texts.InSettings };
        toSettings.Click += (_, _) => settings();
        menu.Items.Add(toSettings);
    }

    // The keyboard on the PS2 picked, in Settings' list.
    private void ShowPs2sInSettings(MainViewModel model)
    {
        model.SelectedPage = model.Pages.First(page => page.Content == model.Settings);
        model.Ps2s.SelectedRow = model.Ps2s.Rows.FirstOrDefault(row => row.IsPicked) ?? model.Ps2s.SelectedRow;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (FindNamed<ListBox>(PageHost, "Ps2List") is { SelectedItem: { } row } list)
            {
                (list.ItemContainerGenerator.ContainerFromItem(row) as ListBoxItem)?.Focus();
            }
        });
    }

    private void Ps2List_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.None && ((ListBox)sender).SelectedItem is Ps2Row row)
        {
            e.Handled = row.Press(e.Key);
        }
    }
}
