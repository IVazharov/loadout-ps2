using Loadout.Cards;
using Loadout.Core;
using Loadout.Files;
using Loadout.Persistence;

namespace Loadout.App;

/// <summary>
/// What the Files tab is made with: what it reads and shows, its jobs over the page it is on (told an error nobody expected), the log, where
/// the folder copied to last is kept between sessions, the folder of the files backups, which a first copy starts in, the way to Installed
/// Games, who hears of a job's busy lines, for the rail and the taskbar (null once it ends) and so that Eject and the drives' lists ask
/// again whether Loadout uses a drive, and the way to Install for games that were about to be copied.
/// </summary>
public sealed record FilesTabServices(
    FilesBrowser Files,
    Func<IFilesPage, Action<Exception>, FilesJobs> Jobs,
    OperationLog Log,
    UiStateStore? UiState,
    Func<string> FilesFolder,
    Action ShowInstalledGames,
    Action<CardNews?> Activity,
    Action<IReadOnlyList<string>> Install)
{
    /// <summary>What the last Connect found of OPL's partition, for the bar at the tab's top; null for none.</summary>
    public OplMoveLook? OplLook { get; init; }

    /// <summary>Whether this Loadout has its own Loadout Bay with it, to start on a PS2 whose own is too old to change OPL's partition.</summary>
    public Func<bool> BringsBay { get; init; } = () => false;
}
