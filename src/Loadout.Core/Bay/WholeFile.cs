using Loadout.Cards;

namespace Loadout.Bay;

/// <summary>
/// A file on the PS2 that the caller writes back, keeps a copy of or goes by what it lacks, so a part of it must never stand for
/// the file. A read that the device's driver fails partway comes short with no error, as fileXio hides it
/// (<see cref="Ps2CardReader.ReadFileAsync"/>): one that ends before the size its folder lists is made once more, and short
/// again it is thrown as the read error it is (<see cref="BayWire.StatusIo"/>), in the device's words.
/// </summary>
internal static class WholeFile
{
    /// <summary>The file at <paramref name="path"/>, which its folder lists at <paramref name="listed"/> bytes.</summary>
    public static async Task<byte[]> ReadAsync(LoadoutBayClient bay, string path, long listed, CancellationToken cancellationToken)
    {
        var read = await Ps2CardReader.ReadFileAsync(bay, path, listed, cancellationToken).ConfigureAwait(false);
        return read.Length < listed ? throw LoadoutBayClient.ReadFailed(path) : read;
    }

    /// <summary>The same for a caller without the listing at hand: its folder is listed first.</summary>
    public static async Task<byte[]> ReadAsync(LoadoutBayClient bay, string path, CancellationToken cancellationToken)
    {
        var slash = path.LastIndexOf('/');
        var folder = path[..slash].EndsWith(':') ? path[..(slash + 1)] : path[..slash];
        var name = path[(slash + 1)..];
        var files = (await bay.ListPathAsync(folder, cancellationToken).ConfigureAwait(false)).Where(entry => !entry.IsFolder).ToList();

        // A launcher's settings may be named in another case than the stick lists them.
        var listed = files.Find(entry => string.Equals(entry.Name, name, StringComparison.Ordinal)) ?? files.Find(entry => string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase));
        return await ReadAsync(bay, path, listed?.Size ?? 0, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The same for a file of one of OPL's folders, listed as <paramref name="file"/>.</summary>
    public static async Task<byte[]> ReadAsync(LoadoutBayClient bay, BayFolder folder, BayFile file, CancellationToken cancellationToken)
    {
        var read = await bay.ReadFileAsync(folder, file.Name, cancellationToken).ConfigureAwait(false);
        read = read.Length < file.Size ? await bay.ReadFileAsync(folder, file.Name, cancellationToken).ConfigureAwait(false) : read;
        return read.Length < file.Size ? throw new LoadoutBayException(BayWire.DescribeStatus(BayWire.StatusIo), BayWire.StatusIo) : read;
    }
}
