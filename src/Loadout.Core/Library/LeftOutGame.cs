namespace Loadout.Library;

/// <summary>Why a game selected among several gets none of their change (<see cref="GamesTexts.WhyNotChanged"/>).</summary>
public enum WhyLeftOut
{
    /// <summary>An unfinished install, which is only removed, or replaced by installing the game again.</summary>
    Incomplete,

    /// <summary>Loadout Bay couldn't read its header.</summary>
    Unreadable,

    /// <summary>Its partition isn't named as games' are.</summary>
    OtherName,

    /// <summary>OPL keeps its settings under another name than Loadout writes (<see cref="Bay.OplGameSettings.OtherFile"/>).</summary>
    OtherFile,

    /// <summary>On a drive: its image names no disc ID.</summary>
    NoDiscId,
}

/// <summary>A game selected among several whose settings Loadout doesn't change, by its title.</summary>
public sealed record LeftOutGame(string Title, WhyLeftOut Why);
