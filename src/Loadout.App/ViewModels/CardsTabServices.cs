using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Drives;
using Loadout.Library;
using Loadout.Persistence;

namespace Loadout.App;

/// <summary>
/// What the Memory cards tab is made with: Backups on this PC and the card jobs' records, Loadout Bay's turn, the icons kept
/// on this PC, where the groups' fold state is kept between sessions, Loadout's title for a disc ID (called from the thread
/// pool too), the installed games with the cards their OPL settings name once Installed Games has read them (null before), the drives plugged in (the target
/// picker's), the Documents folder (PCSX2's cards), the log, the saves folder as the tab names it ("Documents\PS2 Saves",
/// Backups on this PC's heading), the way to Settings (M20's button), and a disc's cover for the save list, the cached one
/// or fetched as the Artwork page fetches it (called from the thread pool; null for none). A card job's busy lines go to
/// the rail's line too (<see cref="Activity"/>, null once it ends), and its start and end, and a drive's put-right's, are told
/// (<see cref="WritesChanged"/>), so Eject and the drives' lists ask again whether Loadout writes to a drive; Open the folder
/// opens the saves folder (<see cref="SavesFolder"/>). One of OPL's cards a job deleted or put back is told to Installed Games,
/// whose rows name the games' cards (<see cref="OplCardChanged"/>), as are the installed games a Connect of the page read anew
/// (<see cref="GamesRead"/>), and at each read which cards are in OPL's folder (<see cref="OplCardsRead"/>). The put-right at a Connect is <see cref="PutRights"/>, which PS2 Setup's read
/// runs.
/// </summary>
public sealed record CardsTabServices(
    SaveBackups Backups,
    CardJobs Jobs,
    BayTurn Turn,
    IconCache Icons,
    UiStateStore? UiState,
    Func<DiscId, string?> TitleOf,
    Func<CardGames?> InstalledGames,
    Func<IReadOnlyList<DriveTarget>> Drives,
    string DocumentsFolder,
    OperationLog Log,
    Func<string> FolderShown,
    Action ShowSettings,
    Func<DiscId, CancellationToken, Task<string?>> FetchCover,
    Action<CardNews?> Activity,
    Action WritesChanged,
    Func<string> SavesFolder,
    CardPutRights PutRights,
    Action<OplCardNow> OplCardChanged,
    Action<IReadOnlyList<InstalledGameRow>> GamesRead,
    Action<IReadOnlyList<(string Name, long Size, DateTime? Modified)>, ListedPs2> OplCardsRead);
