using Loadout.Artwork;

namespace Loadout.Bay;

/// <summary>A <c>.part</c> file that a write cut short left in one of OPL's folders, with its size.</summary>
public sealed record BayLeftover(BayFolder Folder, string Name, long Bytes)
{
    /// <summary>
    /// Whether it stays as it is, as nobody but a person can tell what it is: a memory card's, whose saves never go without a copy, one under a
    /// name Loadout gives no file there, or one whose own name isn't there.
    /// </summary>
    public bool Stays { get; init; }

    /// <summary>Whether it was a game's whole settings, their only copy, and has its own name again, rather than deleted.</summary>
    public bool PutBack { get; init; }

    /// <summary>Why it is still there, when Loadout Bay couldn't read, rename or delete it; else null.</summary>
    public string? Problem { get; init; }

    /// <summary>What Logs says of one that <see cref="Stays"/>, as the Files tab tells an unfinished copy.</summary>
    public string StaysLine => Path + " (" + Files.FileSize.Text(Bytes) + ") stays in OPL's partition on the PS2. It may be a copy that stopped part-way: delete it in PS2 Setup's Files tab to free its room.";

    public string Path => (Folder == BayFolder.App ? "APPS/Loadout-Bay" : Folder.ToString().ToUpperInvariant()) + "/" + Name;
}

/// <summary>
/// Deletes the <c>.part</c> files that writes cut short left in OPL's folders: by a full partition, before
/// Loadout Bay deleted them itself, or by a connection lost halfway through a file. Each write runs within one
/// connection, so at Connect one under a name Loadout writes there, a game's artwork or settings or Loadout Bay's
/// own files, is a leftover that only takes room, while the file itself is there. Any other may be a person's own, and in
/// <c>VMC</c> each may hold a memory card's saves: they stay, and are told (<see cref="BayLeftover.Stays"/>). So does one whose
/// file is missing: a replace cut right before the new file got its name leaves it so, and the Files tab's look for changes
/// cut short (<see cref="Files.FilesPutRight"/>) tells that by this very <c>.part</c>. A game's settings whose file is missing are their only copy: whole, they
/// get their name back; else they stay as they are.
/// </summary>
public static class BayLeftovers
{
    private const string PartSuffix = ".part";

    private static readonly BayFolder[] Folders = [BayFolder.Art, BayFolder.Cfg, BayFolder.Vmc, BayFolder.App];

    public static async Task<IReadOnlyList<BayLeftover>> ClearAsync(string host, int port = BayWire.Port, CancellationToken cancellationToken = default)
    {
        using var bay = await LoadoutBayClient.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
        var cleared = new List<BayLeftover>();
        if (await bay.WhyOplWaitsAsync(cancellationToken: cancellationToken).ConfigureAwait(false) is not null)
        {
            // Nobody asked for it, and the partition at hand may be the one OPL left: a Connect that knows OPL's does it.
            return cleared;
        }

        foreach (var folder in Folders)
        {
            IReadOnlyList<BayFile> files;
            try
            {
                files = await bay.ListFilesAsync(folder, cancellationToken).ConfigureAwait(false);
            }
            catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusNotFound)
            {
                continue;
            }

            var names = files.Select(file => file.Name).ToHashSet(StringComparer.Ordinal);
            foreach (var file in files.Where(file => file.Name.EndsWith(PartSuffix, StringComparison.Ordinal)))
            {
                try
                {
                    if (await ClearAsync(bay, folder, file, names, cancellationToken).ConfigureAwait(false) is { } done)
                    {
                        cleared.Add(done);
                    }
                }
                catch (LoadoutBayException ex) when (ex.Status != 0)
                {
                    // One that can't go doesn't keep the others; a lost connection ends it all.
                    cleared.Add(new BayLeftover(folder, file.Name, file.Size) { Problem = ex.Message });
                }
            }
        }

        return cleared;
    }

    /// <summary>
    /// Deletes a game's settings file, and first the <c>.part</c> an unfinished write of them left: alone, it would be taken for
    /// their only copy at the next Connect, and bring back what was just reset. <paramref name="there"/> are the folder's files.
    /// </summary>
    internal static async Task DeleteSettingsAsync(LoadoutBayClient bay, string name, IEnumerable<string> there, CancellationToken cancellationToken)
    {
        if (there.Contains(name + PartSuffix, StringComparer.Ordinal))
        {
            await bay.DeleteFileAsync(BayFolder.Cfg, name + PartSuffix, cancellationToken).ConfigureAwait(false);
        }

        await bay.DeleteFileAsync(BayFolder.Cfg, name, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// A game's settings as the PS2 holds them now, from its file <paramref name="name"/> in the folder whose files are <paramref name="there"/>;
    /// <see cref="OplGameSettings.Empty"/> where it has none, or only a <c>.part</c> that may be cut short; one that can't be read throws. Settings
    /// that are there only as the whole <c>.part</c> of a write a power cut stopped get their name back first: taken for none, the next write would go
    /// over their only copy.
    /// </summary>
    internal static async Task<OplGameSettings> SettingsAsync(LoadoutBayClient bay, string name, IReadOnlyList<BayFile> there, CancellationToken cancellationToken)
    {
        if (there.FirstOrDefault(file => file.Name == name) is { } listed)
        {
            return OplGameSettings.Parse(await WholeFile.ReadAsync(bay, BayFolder.Cfg, listed, cancellationToken).ConfigureAwait(false));
        }

        return there.FirstOrDefault(file => file.Name == name + PartSuffix) is { } part
            && await PutSettingsBackAsync(bay, part, cancellationToken).ConfigureAwait(false) is { } bytes
                ? OplGameSettings.Parse(bytes)
                : OplGameSettings.Empty;
    }

    // Loadout Bay takes the old settings away just before the new ones get their name: after a power cut between the two, the .part is the only
    // copy of a game's settings, and only its name is missing. The commit alone gives it that, one rename, which a cut leaves done or not done: a
    // new write would go through this very .part and empty it first. Settings without their last line's end may be cut short: they stay as they
    // are, and this returns null.
    private static async Task<byte[]?> PutSettingsBackAsync(LoadoutBayClient bay, BayFile part, CancellationToken cancellationToken)
    {
        if (part.Size is <= 0 or > BayWire.FileChunkMaxBytes)
        {
            return null;
        }

        var bytes = await bay.ReadFileAsync(BayFolder.Cfg, part.Name, cancellationToken).ConfigureAwait(false);
        if (bytes.Length != part.Size || bytes[^1] != (byte)'\n')
        {
            return null;
        }

        await bay.CommitFileAsync(BayFolder.Cfg, part.Name[..^PartSuffix.Length], bytes.Length, cancellationToken).ConfigureAwait(false);
        return bytes;
    }

    // What was done with one leftover, or null for one that stays.
    private static async Task<BayLeftover?> ClearAsync(LoadoutBayClient bay, BayFolder folder, BayFile file, HashSet<string> names, CancellationToken cancellationToken)
    {
        var name = file.Name[..^PartSuffix.Length];
        var isLoadouts = IsLoadouts(folder, name);
        if (!isLoadouts || (folder != BayFolder.Cfg && !names.Contains(name)))
        {
            // With the old file beside it, it is the new one of a replace: the Files tab's to tell, and nothing to delete.
            return isLoadouts && names.Contains(name + ".bak") ? null : new BayLeftover(folder, file.Name, file.Size) { Stays = true };
        }

        if (!names.Contains(name))
        {
            return await PutSettingsBackAsync(bay, file, cancellationToken).ConfigureAwait(false) is null ? null : new BayLeftover(folder, file.Name, file.Size) { PutBack = true };
        }
        else
        {
            await bay.DeleteFileAsync(folder, file.Name, cancellationToken).ConfigureAwait(false);
        }

        return new BayLeftover(folder, file.Name, file.Size);
    }

    // Whether Loadout gives a file in the folder this name, and it is no memory card's. OPL and other tools write theirs without a .part.
    private static bool IsLoadouts(BayFolder folder, string name) => folder switch
    {
        BayFolder.Art => OplArtNames.IsName(name),
        BayFolder.Cfg => name.EndsWith(".cfg", StringComparison.Ordinal) && OplGameSettings.TryIdOf(name, out _),
        BayFolder.App => name is BayUpgrade.HardDiskElfName or "title.cfg",
        _ => false,
    };
}
