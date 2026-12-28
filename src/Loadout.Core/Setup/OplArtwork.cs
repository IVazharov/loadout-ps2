namespace Loadout.Setup;

/// <summary>Whether OPL shows artwork at all: its Cover Art, which rules every picture of a game, is off until somebody turns it on.</summary>
public static class OplArtwork
{
    private const string Setting = "enable_coverart";

    /// <summary>
    /// True where the settings file OPL reads, as PS2 Setup read it, has Cover Art off or doesn't name it. False where it is on, and where Loadout can't
    /// tell: no such file where it looks, or one it couldn't read.
    /// </summary>
    public static bool IsOff(SetupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return OplFiles.Choose(snapshot, OplBuilds.Of(snapshot)).Path is { } path
            && snapshot.File(path).Content is { } content
            && OplConfigText.Parse(content) is { } settings
            && settings.Get(Setting)?.Trim() is null or "" or "0";
    }
}
