using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Loadout.Cards;

/// <summary>
/// The stills <see cref="IconRenderer"/> drew, in one folder on this PC, by the card, the save's folder and the still's
/// size. Each goes with the icon file it was drawn from: another size or date of that file isn't found, and its still
/// takes the older one's place. Only a cache: a file that can't be read or written means the icon is drawn again.
/// </summary>
/// <param name="root">The cache's own folder; made when the first still is kept.</param>
public sealed class IconCache(string root)
{
    // Raised whenever the renderer draws the same icon otherwise, so that no older still is shown.
    private const int Version = 1;

    private const int HeaderBytes = sizeof(int) + (2 * sizeof(long));

    /// <summary>The still kept for this icon (<see cref="IconRenderer.Render"/>'s bytes), or null.</summary>
    /// <param name="cardKey">Which card the save is on.</param>
    /// <param name="folder">The save's folder on it.</param>
    /// <param name="iconSize">The icon file's size in bytes.</param>
    /// <param name="iconTime">The icon file's date, when known.</param>
    /// <param name="size">The still's width and height.</param>
    public byte[]? Get(string cardKey, string folder, long iconSize, DateTime? iconTime, int size)
    {
        try
        {
            var kept = File.ReadAllBytes(PathOf(cardKey, folder, size));
            return kept.Length == HeaderBytes + StillBytes(size) && kept.AsSpan().StartsWith(Header(iconSize, iconTime))
                ? kept[HeaderBytes..]
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Keeps a still of <paramref name="size"/> x <paramref name="size"/> pixels, BGRA32, for this icon.</summary>
    public void Put(string cardKey, string folder, long iconSize, DateTime? iconTime, int size, byte[] still)
    {
        ArgumentNullException.ThrowIfNull(still);
        if (still.Length != StillBytes(size))
        {
            throw new ArgumentException("The still isn't of that size.", nameof(still));
        }

        var path = PathOf(cardKey, folder, size);
        var partial = path + ".partial";
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllBytes(partial, [.. Header(iconSize, iconTime), .. still]);
            File.Move(partial, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The icon is drawn again next time.
        }
    }

    private static int StillBytes(int size) => size * size * 4;

    private static byte[] Header(long iconSize, DateTime? iconTime)
    {
        var header = new byte[HeaderBytes];
        BinaryPrimitives.WriteInt32LittleEndian(header, Version);
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(sizeof(int)), iconSize);
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(sizeof(int) + sizeof(long)), iconTime?.Ticks ?? -1);
        return header;
    }

    // A card's and a folder's name may hold characters no file name can.
    private string PathOf(string cardKey, string folder, int size)
    {
        var key = SHA256.HashData(Encoding.UTF8.GetBytes(cardKey + '\0' + folder));
        return Path.Combine(root, $"{Convert.ToHexStringLower(key)}-{size}.still");
    }
}
