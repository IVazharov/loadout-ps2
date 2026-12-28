namespace Loadout.Files;

/// <summary>
/// From where on the Files tab asks more: the bytes from which a delete or a replace may go without a copy on this PC
/// (<paramref name="ChoiceFrom"/>), the time of that copy from which it may on the USB stick whatever its bytes
/// (<paramref name="StickChoiceFrom"/>), and the time from which a copy to or from the stick asks before it starts
/// (<paramref name="AskFrom"/>). Each holds from its own value on. Saves are always copied first.
/// </summary>
public sealed record FilesLimits(long ChoiceFrom, TimeSpan StickChoiceFrom, TimeSpan AskFrom)
{
    /// <summary>1 GB, 10 minutes and 2 minutes.</summary>
    public static FilesLimits Default { get; } = new(1L << 30, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(2));
}
