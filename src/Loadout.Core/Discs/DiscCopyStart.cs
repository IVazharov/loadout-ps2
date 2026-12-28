namespace Loadout.Discs;

/// <summary>What backing up a disc with an incomplete copy does.</summary>
public enum DiscCopyNext
{
    /// <summary>Goes on from the copy's map: its image is whole.</summary>
    GoesOn,

    /// <summary>
    /// Says first that the image is gone, and starts nothing: the page still offered to go on, and the map tells of sectors that may
    /// come back, as when the file was only moved away for a moment.
    /// </summary>
    TellsFirst,

    /// <summary>Starts from the beginning under the same name: the image is gone and the page says so, or nothing was ever read.</summary>
    StartsAnew,
}

/// <summary>
/// Where a disc copy starts from: its map, when its image still holds what that map says, else the beginning. An image that was
/// moved away, deleted or cut short would otherwise be made again as zeros the map calls read.
/// </summary>
public static class DiscCopyStart
{
    /// <summary>
    /// The files a copy goes into, as a CD or a DVD as the disc in the drive is, and whether it goes on from their map, by its image
    /// as it is now. <paramref name="incomplete"/> is the copy as the page last showed it.
    /// </summary>
    public static (DiscBackupFiles Files, DiscCopyNext Next) For(DiscBackup incomplete, bool isCd)
    {
        ArgumentNullException.ThrowIfNull(incomplete);
        var files = incomplete.Files with { IsCd = isCd };
        return (files, files.HasWholeImage(incomplete.Sectors) ? DiscCopyNext.GoesOn
            : !incomplete.ImageGone && incomplete.ReadSectors > 0 ? DiscCopyNext.TellsFirst
            : DiscCopyNext.StartsAnew);
    }

    /// <summary>
    /// The copy's map, saved: the one it goes on from, started over on what is missing, or a new one, with what an earlier copy of
    /// that name left (its hashes and marks) removed, so nothing it said is taken for the new copy's.
    /// </summary>
    /// <exception cref="IOException">The image went since <see cref="For"/> looked.</exception>
    /// <exception cref="InvalidDataException">The map is another disc's, or can't be read.</exception>
    public static DiscCopyMap Map(DiscBackupFiles files, DiscIdentity disc, long sectors, bool goesOn, bool cleaned, IReadOnlyList<double> rings)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(disc);
        DiscCopyMap map;
        if (goesOn)
        {
            map = DiscCopyMap.Load(files.Map);
            if (!DiscIdentity.TryParse(map.Identity, out var was) || !was.IsSameDisc(disc))
            {
                throw new InvalidDataException($"{files.Name} is the copy of another disc.");
            }

            if (!files.HasWholeImage(map.Sectors))
            {
                throw new IOException($"The copy's file, {Path.GetFileName(files.Image)}, is gone or cut short.");
            }

            // Cleaned, in another drive, or the same one after a while: the passes start over on what is missing, in big pieces.
            map.StartOver(cleaned, rings);
        }
        else
        {
            map = DiscCopyMap.New(sectors, disc.Format());
            Directory.CreateDirectory(files.Folder);
            foreach (var left in new[] { files.Hashes, files.ChdPending, files.ImagePending })
            {
                File.Delete(left);
            }
        }

        map.Save(files.Map);
        return map;
    }
}
