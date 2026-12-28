namespace Loadout.Artwork;

/// <summary>
/// What this PC has of a disc's artwork, <paramref name="Here"/>, and what was looked for in vain, <paramref name="NotOnline"/>, last on
/// <paramref name="Day"/>. What is in neither was never looked for, or the website gave no answer about it: a picture the PS2 already had
/// comes over at a Connect, so having one doesn't say that the others were looked for.
/// </summary>
public sealed record DiscArtwork(IReadOnlyList<OplArtKind> Here, IReadOnlyList<OplArtKind> NotOnline, DateOnly? Day)
{
    /// <summary>Those of <see cref="Here"/> that are the person's own pictures.</summary>
    public IReadOnlyList<OplArtKind> Own { get; init; } = [];

    /// <summary>True once each kind is here or isn't online.</summary>
    public bool IsLookedFor => Here.Count + NotOnline.Count == OplArtCatalog.Kinds.Count;

    /// <summary>True while there is no picture, and none online.</summary>
    public bool HasNone => Here.Count == 0 && IsLookedFor;
}

/// <summary>
/// What a look for one disc's artwork gave: the pictures now on this PC, how many of them are <paramref name="New"/>, whether the website said of
/// each kind if it has one (<paramref name="IsWhole"/>), whether it gave no answer twice in a row, or none in time, so that asking on is no use
/// (<paramref name="Stopped"/>), and whether a picture couldn't be kept on this PC, as on a full disk (<paramref name="NotKept"/>).
/// </summary>
public sealed record ArtworkLook(IReadOnlyList<CachedArtwork> Ready, int New, bool IsWhole, bool Stopped, bool NotKept)
{
    /// <summary>
    /// True where it stopped because the website didn't answer in time: the look for the next game would wait for it as long again. Pictures that fail at once
    /// cost no wait, and the next game's may come.
    /// </summary>
    public bool NotInTime { get; init; }
}

/// <summary>What a look for the artwork of several games gave.</summary>
public sealed record ArtworkSearch
{
    /// <summary>The games it was to look for.</summary>
    public required int Games { get; init; }

    /// <summary>Those the website answered for, each kind.</summary>
    public int LookedFor { get; init; }

    /// <summary>Those it gave a new picture for.</summary>
    public int WithNew { get; init; }

    /// <summary>Those without a picture, and with none online.</summary>
    public int WithNone { get; init; }

    /// <summary>True where it stopped before the last game, as the website stopped answering.</summary>
    public bool Stopped { get; init; }

    /// <summary>True where it stopped as this PC couldn't keep a picture.</summary>
    public bool NotKept { get; init; }
}
