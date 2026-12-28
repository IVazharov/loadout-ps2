using System.Globalization;
using Loadout.Bay;

namespace Loadout.Library;

/// <summary>The words Installed Games says of a list it read. How many games there are, and the free room, are in the page's header alone.</summary>
public static class GamesTexts
{
    /// <summary>The status after a Connect, on the Apps page too.</summary>
    public const string Connected = "Connected to the PS2";

    /// <summary>The empty details panel's line while no game is selected.</summary>
    public const string SelectAGame = "Select a game to change its title or settings.";

    /// <summary>What the details panel's Modes are for, on the label and on the boxes, also while they are off.</summary>
    public const string ModesTip = "OPL's compatibility modes, for a game that doesn't start or stops. Most games need none.";

    /// <summary>The same in view, in the panel's line under a game whose settings were read.</summary>
    public const string ModesNeeded = "Most games need no modes. Tick one only if a game doesn't start or stops.";

    /// <summary>What the heading says of several games selected together, after their count, where some can't be changed: "Not for Burnout 3."</summary>
    public static string NotFor(IReadOnlyList<LeftOutGame> games)
    {
        ArgumentNullException.ThrowIfNull(games);
        return games.Count == 0 ? string.Empty : "Not for " + Titles(games, ", ") + ".";
    }

    /// <summary>Its tooltip: those games, and why, those for one reason together.</summary>
    public static string? NotForTip(IReadOnlyList<LeftOutGame> games)
    {
        ArgumentNullException.ThrowIfNull(games);
        return games.Count == 0 ? null
            : string.Join("\n\n", games.GroupBy(game => game.Why).Select(alike => Titles([.. alike], "\n") + "\n" + WhyNotChanged(alike.Key, several: alike.Count() > 1)));
    }

    // The question's own words of them: an unfinished install is there for everyone to see in the list, so it says that.
    private static string NotForWhy(IReadOnlyList<LeftOutGame> games)
    {
        var unfinished = games.Where(game => game.Why == WhyLeftOut.Incomplete).ToList();
        var others = NotFor([.. games.Where(game => game.Why != WhyLeftOut.Incomplete)]);
        return unfinished.Count == 0 ? others
            : others + (others.Length == 0 ? string.Empty : " ") + "Not for " + Titles(unfinished, ", ") + (unfinished.Count == 1 ? ": its install is incomplete." : ": their installs are incomplete.");
    }

    private static string Titles(IReadOnlyList<LeftOutGame> games, string between) => string.Join(between, games.Select(game => game.Title));

    /// <summary>Why an installed game can't be changed, for a list that was read; null for one that can.</summary>
    public static WhyLeftOut? WhyNot(InstalledGameRow game)
    {
        ArgumentNullException.ThrowIfNull(game);
        return game.Incomplete ? WhyLeftOut.Incomplete
            : game.Title == BayGame.UnreadableTitle ? WhyLeftOut.Unreadable
            : !BayGameChanges.CanEdit(game) ? WhyLeftOut.OtherName
            : !OplGameSettings.HasUsualFile(game) ? WhyLeftOut.OtherFile
            : null;
    }

    /// <summary>That in words, for one game selected alone or for several.</summary>
    public static string WhyNotChanged(WhyLeftOut why, bool several) => (why, several) switch
    {
        (WhyLeftOut.Incomplete, false) => "An incomplete install can't be changed. Installing the game again replaces it.",
        (WhyLeftOut.Incomplete, true) => "Incomplete installs can't be changed. Installing the games again replaces them.",
        (WhyLeftOut.Unreadable, false) => "Loadout Bay couldn't read this game's header, so it can't be changed here.",
        (WhyLeftOut.Unreadable, true) => "Loadout Bay couldn't read these games' headers, so they can't be changed here.",
        (WhyLeftOut.OtherName, false) => "Its partition isn't named PP.<disc ID>.<title>, as games are, so Loadout doesn't change it.",
        (WhyLeftOut.OtherName, true) => "Their partitions aren't named PP.<disc ID>.<title>, as games are, so Loadout doesn't change them.",
        (WhyLeftOut.NoDiscId, false) => "Loadout can't read this game's disc ID, so it can't change it.",
        (WhyLeftOut.NoDiscId, true) => "Loadout can't read these games' disc IDs, so it can't change them.",
        (_, false) => OplGameSettings.OtherFile,
        _ => OtherFiles,
    };

    /// <summary>The empty details panel's line where none of several games selected can be changed.</summary>
    public static string NoneCanBeChanged(IReadOnlyList<LeftOutGame> games)
    {
        ArgumentNullException.ThrowIfNull(games);
        return games.Select(game => game.Why).Distinct().ToList() is [var why] ? WhyNotChanged(why, several: true) : "None of these games can be changed. Select one of them to see why.";
    }

    /// <summary><see cref="OplGameSettings.OtherFile"/> of several games.</summary>
    public const string OtherFiles =
        "OPL keeps these games' settings under names of their own, as another tool installed them, so Loadout can't change them. To change them here, remove the games, then install them with Loadout.";

    /// <summary>The two lines beside the buttons while several games are selected.</summary>
    public const string SeveralHelp = "Only what you change is saved.\nEverything else stays as each game has it.";

    /// <summary>The same once a change of theirs wasn't saved, or not for all of them.</summary>
    public const string StillHere = "Your changes are still here, not saved yet.";

    /// <summary>Why their title and disc type are off, and on a drive, which has no disc type, their title.</summary>
    public const string SeveralTitlesTip = "Each game has its own title and disc type: select one game to change them.";

    public const string SeveralDriveTitlesTip = "Each game has its own title: select one game to change it.";

    /// <summary>What Transfer is for, with several games selected.</summary>
    public const string SeveralTransferTip = "How OPL reads the hard disk for these games. UDMA 4 is OPL's own choice: change it only if the games have trouble.";

    /// <summary>The empty details panel's line with the list from the last time, which has neither the modes nor by which name OPL keeps each game's settings.</summary>
    public const string SeveralConnectFirst = "Connect first: this list is from the last time, and doesn't have the games' modes.";

    /// <summary>The question before the settings of several games are changed: its title, its text, and its button.</summary>
    public static (string Title, string Body, string Confirm) ChangeQuestion(SettingsChange change, int games, IReadOnlyList<LeftOutGame> left)
    {
        ArgumentNullException.ThrowIfNull(change);
        return (
            "Change " + Count(games) + "?",
            change.Text + ". Everything else stays as each game has it." + (NotForWhy(left) is { Length: > 0 } others ? " " + others : string.Empty),
            "_Change " + Count(games));
    }

    /// <summary>
    /// What a change of several games' settings says of itself, and whether it did all of it: "Changed 12 games"; "Changed 11 of 12 games" / "Not
    /// changed: Burnout 3." and <see cref="Why"/>; "Changed 5 of 12 games" / <paramref name="stopped"/> where the PS2
    /// or the drive was gone in the middle.
    /// </summary>
    public static (bool All, string Headline, string Detail) Changed<TGame>(SettingsChanged<TGame> result, SettingsChange change, int games, Func<TGame, string> title, string stopped)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(title);
        if (result.Done.Count == games)
        {
            return (true, "Changed " + Count(games), change.Text + ".");
        }

        return (
            false,
            result.Done.Count == 0 ? NoneChanged : "Changed " + result.Done.Count.ToString("N0", CultureInfo.InvariantCulture) + " of " + Count(games),
            result.Stopped is not null ? stopped
                : "Not changed: " + string.Join(", ", result.Failed.Select(failure => title(failure.Game))) + ". " + Why(result.Failed.Select(failure => failure.Reason)));
    }

    /// <summary>What <see cref="Why"/> says where there are several reasons.</summary>
    public const string LogsHasThem = "Logs has the reasons.";

    /// <summary>Why nothing became of some games: the reason itself where all have the same one, else that Logs has them.</summary>
    public static string Why(IEnumerable<string> reasons)
    {
        ArgumentNullException.ThrowIfNull(reasons);
        return reasons.Select(Sentence).Distinct(StringComparer.Ordinal).ToList() is [var one] ? one : LogsHasThem;
    }

    /// <summary>Why a game got no memory card, and none after it, where there was no room for one.</summary>
    public const string OplIsFull = "OPL's partition is full.";

    // Windows and Loadout Bay say why with or without the full stop.
    private static string Sentence(string reason) => reason.Trim() is { Length: > 0 } said
        ? char.ToUpper(said[0], CultureInfo.InvariantCulture) + said[1..] + (said[^1] is '.' or '!' or '?' ? string.Empty : ".")
        : "Logs has the reason.";

    /// <summary>What the question before games are removed from the PS2 says, <paramref name="whole"/> where one of them is no unfinished install.</summary>
    public static string RemoveBody(bool one, bool whole) =>
        (one ? "It is" : "They are") + " deleted from the PS2's hard disk for good: to play " + (one ? "it" : "one") + " again, install it again."
        + (whole ? " Memory cards stay, with their saves. Loadout then asks whether to delete " + (one ? "its" : "their") + " artwork and OPL settings too." : string.Empty);

    /// <summary>The headline where no game's settings were changed.</summary>
    public const string NoneChanged = "No game was changed";

    /// <summary>Where the PS2 was gone in the middle, or the drive: what to do. Saving the whole of it again does no harm.</summary>
    public const string Ps2Stopped = "The PS2 stopped answering. Connect again, then save once more.";

    /// <summary>The drive isn't where it was as its question was asked, as pulled out meanwhile: another one under its letter gets nothing.</summary>
    public static string DriveNotThere(string drive) => drive + " isn't plugged in any more.";

    public static string DriveStopped(string letter) => letter + " can't be reached any more. Connect the drive again, then save once more.";

    /// <summary>What the news of it says once the drive is back, instead: its games and the change are there again.</summary>
    public const string DriveBack = "The drive was unplugged before all of it was saved. Save once more.";

    /// <summary>The line of a drive whose list was read while Loadout writes to it: never the green one, which somebody takes for "take it out".</summary>
    public static (string Headline, string Detail) WritingTo(string letter) => ("Loadout is writing to " + letter, "Eject it once Loadout has finished.");

    /// <summary>"1 game", "12 games".</summary>
    public static string Count(int games) => games == 1 ? "1 game" : games.ToString("N0", CultureInfo.InvariantCulture) + " games";

    /// <summary>Give memory cards…, for games on the PS2 and on a drive: what it does.</summary>
    public const string GiveCardsTip = "Gives each selected game without a memory card a new one on the PS2's hard disk. Cards already there are kept, with their saves.";

    public const string DriveGiveCardsTip = "Gives each selected game without a memory card a new one on the drive. Cards already there are kept, with their saves.";

    /// <summary>Why it is off, first what can be done about it: the list isn't a Connect's own.</summary>
    public const string GiveCardsConnectFirst = "Connect first: Loadout looks which games have a memory card.";

    public const string GiveCardsSelectFirst = "Select the games to give a memory card first.";

    /// <summary>The games selected, whole and unfinished ones, of which none can get a card.</summary>
    public static string NoneNeedsACard(IReadOnlyList<InstalledGameRow> games)
    {
        ArgumentNullException.ThrowIfNull(games);
        var whole = games.Where(game => !game.Incomplete).ToList();
        return whole.Count switch
        {
            0 => games.Count == 1 ? "An incomplete install gets no memory card." : "Incomplete installs get no memory card.",
            1 => whole[0].Title + " has a memory card already.",
            _ => "Each of these games has a memory card already.",
        };
    }

    /// <summary>Why it is off for a drive in a memory card device, which has a card for each game itself.</summary>
    public const string DeviceGivesCards = "The memory card device keeps a card for each game itself.";

    /// <summary>And for games whose image names no disc ID, or that the drive's loader can't start.</summary>
    public const string NoCardWithoutId = "Loadout can't read the disc ID of the games selected, so it can't make them a memory card.";

    public const string NoCardForNhddl = "NHDDL can't start the split or ZSO games selected, so they get no memory card.";

    public const string DriveBeingWritten = "Loadout is writing to the drive. This is on again once it has finished.";

    /// <summary>The title's box, on the PS2 and on a drive.</summary>
    public const string TitleTip = "The game's title, as OPL lists it. F2 comes here from the list.";

    public const string DriveTitleTip = "The game's title, which is its file's name too. F2 comes here from the list.";

    public const string SaveTip = "Saves what you changed. Ctrl+S does too.";

    /// <summary>What its Transfer is for.</summary>
    public const string TransferTip = "How OPL reads the hard disk for this game. UDMA 4 is OPL's own choice: change it only if the game has trouble.";

    /// <summary>What the partition in its heading is.</summary>
    public const string PartitionTip = "The game's own part of the PS2's hard disk, under the name the disk has for it. It keeps the title the game was installed with.";

    /// <summary>
    /// The (i) of the details panel, and how to see in the list what only it shows; with one game selected the name of OPL's settings
    /// <paramref name="file"/> for it.
    /// </summary>
    public static string DetailsTip(string? file) => "The title and the disc type are in the game itself, the modes and the transfer in OPL's settings file for it"
        + (file is null ? string.Empty : " (" + file + ")") + ", as OPL's own game settings save them. "
        + "Save changes writes only what you changed. Select several games to change their modes and transfer together. To see modes, transfer or partition of every game, right-click a column's heading.";

    /// <summary>The same with a drive picked.</summary>
    public const string DriveDetailsTip = "On a drive, the title is the game's file name, as its loader lists it: disc ID and title for OPL, the title alone for NHDDL, and up to 32 letters in ul.cfg for a split game. "
        + "The modes are OPL's, saved in its settings file in the CFG folder, as OPL's own game settings save them. Save changes writes only what you changed. Select several games to change their modes together. To see the file of every game, right-click a column's heading.";

    /// <summary>The game in the details panel's heading: "SLUS-20675 · Partition PP.SLUS-20675.HDL.Baldur_s_Gate", without the disc ID where it has none.</summary>
    public static string GameLine(string discId, string partition) => (discId.Length == 0 ? "" : discId + " · ") + "Partition " + partition;

    /// <summary>
    /// The details panel's line once OPL's settings of the game were read now, as <paramref name="now"/>: when a game needs modes at all.
    /// Where the list has another state (<paramref name="listed"/>, null while it isn't known), as after a change on the TV, it says so; and
    /// where OPL has no file but another tool left modes in the game's header (<paramref name="headerModes"/>), that OPL doesn't read those.
    /// </summary>
    public static string SettingsRead(string file, bool isThere, OplModes now, OplModes? listed, byte headerModes)
    {
        const string None = "no modes, UDMA 4";
        const string Changed = "Changed since the last Connect. ";
        if (listed is not null && listed != now)
        {
            return isThere
                ? Changed + "This is what " + file + " says now; Connect again shows it in the list."
                : Changed + "OPL has no settings for this game now: " + None + ". Connect again shows it in the list.";
        }

        return !isThere && headerModes != 0
            ? "OPL has no settings for this game: " + None + ". It carries " + (byte.IsPow2(headerModes) ? "mode " : "modes ") + InstalledGameRow.Modes(headerModes) + " from another tool, which OPL doesn't read."
            : ModesNeeded;
    }

    /// <summary>That line where they couldn't be read, before why.</summary>
    public const string SettingsNotRead = "OPL's settings were not read, so modes and transfer can't be changed.";

    /// <summary>Which Loadout Bay answered: "Loadout Bay 0.12.0". Where, the foot of the rail says on every page.</summary>
    public static string Bay(string version) => "Loadout Bay " + version;

    /// <summary>That, and on a disk whose games must end before a limit, where they go.</summary>
    public static string ConnectedDetail(string version, BayDiskLimit? limit) => Bay(version)
        + (limit?.SpaceNote is { Length: > 0 } note ? ". " + char.ToUpperInvariant(note[0]) + note[1..] + "." : string.Empty);

    /// <summary>The page's header: "14 GAMES · 16.5 GB FREE OF 40.0 GB", the sizes as they are given, the count as <see cref="Games"/> has it.</summary>
    public static string Summary(int games, string free, string total, int? found = null) => Games(games, found) + " · " + Room(free, total);

    /// <summary>That header after the count.</summary>
    public static string Room(string free, string total) => free + " FREE OF " + total;

    /// <summary>
    /// The count a page's header begins with: "14 GAMES"; while something is typed in Find a game, "3 OF 14 GAMES", with how many it found
    /// (<see cref="GameFind.Found"/>, null for none typed).
    /// </summary>
    public static string Games(int games, int? found = null) =>
        (found is { } shown ? shown.ToString("N0", CultureInfo.InvariantCulture) + " OF " : string.Empty)
        + (games == 1 ? "1 GAME" : games.ToString("N0", CultureInfo.InvariantCulture) + " GAMES");

    /// <summary>The box over the lists of Installed Games, Install and Artwork: its placeholder, and its name for a screen reader.</summary>
    public const string FindGame = "Find a game";

    /// <summary>The box's tooltip on Installed Games and Artwork.</summary>
    public const string FindTip = "Shows only the games whose title or disc ID holds what you type. Ctrl+F comes here; Esc clears it.";

    /// <summary>The same where the games are files on this PC: on Install, and on Installed Games with a drive picked.</summary>
    public const string FindFilesTip = "Shows only the games whose title, disc ID or file name holds what you type. Ctrl+F comes here; Esc clears it.";

    /// <summary>Under a game while the PS2 doesn't answer, which the status says with what to do: what that means for the game.</summary>
    public const string SettingsNoAnswer = "The PS2 didn't answer, so this game's modes and transfer can't be changed. Connect first.";

    /// <summary>Why Remove… is off then: it would ask about a game that nobody could remove.</summary>
    public const string RemoveNoAnswer = "The PS2 didn't answer. Turn it on, start Loadout Bay, then Connect.";

    /// <summary>In the list's place while what is typed hides every game.</summary>
    public static string NoGameMatches(string typed)
    {
        ArgumentNullException.ThrowIfNull(typed);
        return "No game here matches \"" + typed.Trim() + "\".";
    }

    /// <summary>The link under it, with its access key, as a screen reader names it, and its tooltip.</summary>
    public const string ShowAllLink = "Show _all";

    public const string ShowAllName = "Show all";

    public const string ShowAllTip = "Clears Find a game and shows every game.";
}
