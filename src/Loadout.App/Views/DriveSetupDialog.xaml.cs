using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Loadout.Drives;

namespace Loadout.App;

/// <summary>
/// Asks how the PS2 reads a drive: through what (a USB port, MX4SIO, a memory card device, its internal hard disk) and
/// with which loader (OPL, NHDDL, both). It opens with a setup chosen, so its button is never off.
/// </summary>
public partial class DriveSetupDialog : LoadoutWindow
{
    private DriveSetupDialog(Window owner, DriveTarget drive, DriveSetup initial, bool first)
    {
        InitializeComponent();
        StayOnScreen();
        Owner = owner;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        TitleText.Text = "How does the PS2 read " + drive.Name + " (" + drive.Letter + ")?";
        BodyText.Text = first
            ? "Loadout names the games on it and makes their memory cards to suit, and remembers this for the drive. You can change it later in Settings."
            : "Loadout names the games on it and makes their memory cards to suit.";
        AutomationProperties.SetName(this, TitleText.Text);
        AutomationProperties.SetHelpText(this, BodyText.Text);
        DeviceList.ItemsSource = DriveSetupText.Devices.Select(device => new Choice(DriveSetupText.Name(device), DriveSetupText.Detail(device))).ToList();
        DeviceList.SelectedIndex = Index(DriveSetupText.Devices, initial.Device);
        LoaderList.ItemsSource = DriveSetupText.Loaders.Select(loader => new Choice(DriveSetupText.Name(loader), DriveSetupText.Detail(loader))).ToList();
        LoaderList.SelectedIndex = Index(DriveSetupText.Loaders, initial.Loader);
        ConfirmButton.Content = first ? "_Use this drive" : "_Save";

        // The keyboard starts on the chosen device, so Up and Down move at once.
        Loaded += (_, _) =>
        {
            if (DeviceList.ItemContainerGenerator.ContainerFromIndex(DeviceList.SelectedIndex) is ListBoxItem item)
            {
                item.Focus();
            }
        };
    }

    /// <summary>The setup chosen, or null for Cancel.</summary>
    public static DriveSetup? Ask(Window owner, DriveTarget drive, DriveSetup initial, bool first)
    {
        ArgumentNullException.ThrowIfNull(drive);
        ArgumentNullException.ThrowIfNull(initial);
        var dialog = new DriveSetupDialog(owner, drive, initial, first);
        QuestionDialog.ChangeOpenCount(1);
        try
        {
            if (dialog.ShowDialog() != true)
            {
                return null;
            }
        }
        finally
        {
            QuestionDialog.ChangeOpenCount(-1);
        }

        return DriveSetup.For(drive, DriveSetupText.Devices[dialog.DeviceList.SelectedIndex], DriveSetupText.Loaders[dialog.LoaderList.SelectedIndex]);
    }

    private static int Index<T>(IReadOnlyList<T> list, T value)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (EqualityComparer<T>.Default.Equals(list[i], value))
            {
                return i;
            }
        }

        return 0;
    }

    private void Confirm_OnClick(object sender, RoutedEventArgs e) => DialogResult = true;

    /// <summary>One choice: its name and a line saying what it means.</summary>
    public sealed record Choice(string Name, string Detail)
    {
        /// <summary>What a screen reader says for the row.</summary>
        public override string ToString() => Name;
    }
}
