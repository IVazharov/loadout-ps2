using Loadout.Files;

namespace Loadout.Images;

/// <summary>What the Install page says of adding games.</summary>
public static class InstallTexts
{
    /// <summary>The news of files added of which the queue got none.</summary>
    public const string NothingAdded = "Nothing was added";

    /// <summary>Why nothing of a drop could be added that holds no file of this PC's.</summary>
    public const string NotInAFolder = "These files " + FilesTexts.NotInAFolder;

    /// <summary>Where a game installed on the PS2 is, in a row of the queue.</summary>
    public const string OnThePs2 = "on the PS2";

    /// <summary>Add folder…'s tooltip: it looks in the folders inside too.</summary>
    public const string AddFolderTip = "Adds every game in a folder and the folders inside it.";

    /// <summary>The title of the window Add folder… opens.</summary>
    public const string ChooseFolder = "Select a folder with games";

    /// <summary>From a disc…, which opens Back up discs with its Also install ticked.</summary>
    public const string FromADisc = "From a _disc…";

    /// <summary>What <see cref="FromADisc"/> does.</summary>
    public const string FromADiscTip = "Copies a PS2 disc in this PC's drive, and installs it as it is copied.";

    /// <summary>The artwork tick's tooltip.</summary>
    public const string ArtworkTip = "Cover, icon, background and screenshots, from the internet.";

    /// <summary>The check's tick's tooltip, for a game on the PS2, or on the drive with the letter <paramref name="drive"/>.</summary>
    public static string CheckTip(string? drive) =>
        "Reads each game back from " + (drive is null ? "the PS2 and compares it. Adds about a third to the install's time" : drive + " and compares it. Adds the time to read it")
        + "; Skip the check stops it.";

    /// <summary>A row's Detail for a game that is there already: <paramref name="target"/>, "on the PS2" or "on E:", or, for null, in the queue.</summary>
    public static string Already(string? target) => "Already " + (target ?? "in the queue");

    /// <summary>
    /// The install button: "Install on PS2", or for a drive "Install to E:". While Find a game hides one of the <paramref name="ready"/> games it
    /// says how many it installs, as those hidden go too: "Install all 12 on PS2".
    /// </summary>
    public static string Install(string? drive, int ready, bool hidesOne) =>
        "_Install " + (!hidesOne ? string.Empty : ready == 1 ? "1 game " : "all " + ready.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " ")
        + (drive is null ? "on PS2" : "to " + drive);

    /// <summary>A game's title put right in the queue: the rows' menu item, which F2 presses too.</summary>
    public const string ChangeTitle = "Change _title…";

    /// <summary>What its question says: what the title is for on the PS2, or on the drive with the letter <paramref name="drive"/>.</summary>
    public static string ChangeTitleText(string? drive) =>
        (drive is null ? "OPL lists it by this title." : "This becomes the game's title and its file's name on " + drive + ".") + " The file on this PC keeps its name.";

    /// <summary>
    /// Under a title typed for a game on the drive with that letter, which holds signs a file's name can't: what the title becomes there, and which signs
    /// those are. Empty for a title without any.
    /// </summary>
    public static string TitleBecomes(string drive, string typed)
    {
        ArgumentNullException.ThrowIfNull(drive);
        ArgumentNullException.ThrowIfNull(typed);
        var becomes = Drives.DriveGameNames.Safe(typed, Drives.DriveGameNames.TitleMax);
        return becomes.Length > 0 && Drives.DriveGameNames.SignsIn(typed) is { Length: > 0 } signs
            ? "On " + drive + " it becomes " + becomes + ": a file's name can't hold " + string.Join(' ', signs.ToCharArray())
            : string.Empty;
    }

    /// <summary>Its Confirm, on once the title is another one.</summary>
    public const string ChangeTitleConfirm = "_Change title";

    /// <summary>Why a game can't have the title typed on a drive for NHDDL alone.</summary>
    public const string TitleTaken = "Another game in the queue has this title. NHDDL lists games by their file's name, so each needs its own.";

    /// <summary>
    /// After games a person was about to copy on PS2 Setup's Files tab are added, as that person is on another page now: why they weren't copied.
    /// </summary>
    public static string InsteadOfACopy(int games) =>
        (games == 1 ? "It wasn't" : "They weren't") + " copied on the Files tab, as OPL lists only what Install puts on the PS2.";

    /// <summary>
    /// What to do with games added while others install, as Install takes those that were in the queue when it was pressed; and, once that install
    /// is no longer <paramref name="running"/>, what holds then.
    /// </summary>
    public static string PressInstall(int games, bool running) => "Press Install for " + (games == 1 ? "it" : "them") + (running ? " once this install is done." : ".");

    /// <summary>
    /// The card in the place of an empty queue. Windows brings a Loadout that runs as administrator no drops, so with
    /// <paramref name="administrator"/> it asks for none.
    /// </summary>
    public static (string Headline, string Detail) EmptyCard(bool administrator) => administrator
        ? ("Add games to install", "Choose ISO, BIN, CUE or CHD files, or a folder with them. Windows doesn't let files be dropped into Loadout while it runs as administrator.")
        : ("Drop your games here", "ISO, BIN, CUE or CHD files, or a folder with them. Or choose them:");
}
