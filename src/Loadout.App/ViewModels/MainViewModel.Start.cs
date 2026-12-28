namespace Loadout.App;

/// <summary>What Loadout does by itself once its window is up.</summary>
public sealed partial class MainViewModel
{
    /// <summary>
    /// Connects as Loadout starts, once at most. After its own update, where the old Loadout was connected (<paramref name="reconnect"/>), as a press
    /// of Connect does, with its search of the network. Else only where Settings' Connect when Loadout starts is ticked and GAMES ON is the
    /// PS2, by <see cref="InstalledGamesViewModel.ConnectAtStartCommand"/>, which never searches.
    /// </summary>
    internal void Start(bool reconnect)
    {
        if (reconnect)
        {
            if (Installed.ConnectCommand.CanExecute(null))
            {
                Installed.ConnectCommand.Execute(null);
            }
        }
        else if (Settings.ConnectAtStart && Target.Drive is null)
        {
            Installed.ConnectAtStartCommand.Execute(null);
        }
    }
}
