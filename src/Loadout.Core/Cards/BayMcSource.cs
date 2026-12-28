using Loadout.Bay;

namespace Loadout.Cards;

/// <summary>
/// A card's file on the PS2, such as OPL's card in its <c>VMC</c> folder, read at offsets through Loadout Bay (PATH_READ,
/// <see cref="LoadoutBayClient.ReadPathRangeAsync"/>), so a card is listed from the parts its listing needs
/// (<see cref="McListing"/>) rather than read whole. <paramref name="length"/> is the file's size, as its folder lists it.
/// </summary>
public sealed class BayMcSource : IMcSource
{
    private readonly LoadoutBayClient _bay;
    private readonly string _path;

    public BayMcSource(LoadoutBayClient bay, string path, long length)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        _bay = bay;
        _path = path;
        Length = length;
    }

    public long Length { get; }

    /// <summary>The bytes from <paramref name="offset"/>, fewer at the file's end.</summary>
    public Task<byte[]> ReadAsync(long offset, int length, CancellationToken ct) => _bay.ReadPathRangeAsync(_path, offset, length, ct);
}
