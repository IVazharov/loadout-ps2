namespace Loadout.Cards;

/// <summary>
/// A save's list icon as the save list and SAVE DETAILS show it: drawn by <see cref="IconRenderer"/> at
/// <see cref="CardContentsReader.IconSize"/> for the list and at <see cref="DetailsSize"/> for SAVE DETAILS, both kept in an
/// <see cref="IconCache"/> at once, by the card, the save's folder and the icon file's size and time, so that SAVE DETAILS
/// finds its still wherever the list's was drawn.
/// </summary>
public static class SaveIcons
{
    /// <summary>SAVE DETAILS' icon is drawn this many pixels wide and high.</summary>
    public const int DetailsSize = 96;

    private const string IconSysName = "icon.sys";

    /// <summary>The save's list icon among its files, by its <c>icon.sys</c>; null without one.</summary>
    public static SaveRowFile? ListIconOf(SaveRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.Sys?.ListIcon is { Length: > 0 } name ? row.Files.FirstOrDefault(file => file.Name == name) : null;
    }

    /// <summary>The still kept for the row's list icon at <paramref name="size"/>, by its file's size and time; null for none.</summary>
    public static byte[]? Kept(string cacheKey, SaveRow row, int size, IconCache cache)
    {
        ArgumentNullException.ThrowIfNull(cacheKey);
        ArgumentNullException.ThrowIfNull(cache);
        return ListIconOf(row) is { } icon ? cache.Get(cacheKey, row.Folder, icon.Size, icon.Modified, size) : null;
    }

    /// <summary>
    /// Draws an icon file as a still of <paramref name="size"/>, lit by <paramref name="sys"/>, and keeps it in
    /// <paramref name="cache"/> with the still of the other size (the list's or SAVE DETAILS'), both by
    /// <paramref name="iconSize"/> and <paramref name="iconTime"/>; null for a file that isn't an icon.
    /// </summary>
    public static byte[]? Draw(byte[] iconFile, IconSys? sys, string cacheKey, string folder, long iconSize, DateTime? iconTime, int size, IconCache cache)
    {
        ArgumentNullException.ThrowIfNull(iconFile);
        ArgumentNullException.ThrowIfNull(cacheKey);
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(cache);
        if (Ps2Icon.Parse(iconFile) is not { } icon)
        {
            return null;
        }

        byte[]? asked = null;
        foreach (var each in new[] { size, CardContentsReader.IconSize, DetailsSize }.Distinct())
        {
            var still = IconRenderer.Render(icon, sys, each);
            cache.Put(cacheKey, folder, iconSize, iconTime, each, still);
            asked ??= still;
        }

        return asked;
    }

    /// <summary>
    /// The PS2 browser's background behind a save's icon in SAVE DETAILS: <paramref name="size"/> pixels wide and tall, BGRA32,
    /// opaque, each pixel the four corner colours of <paramref name="sys"/> blended by how near it is to each (top left, top
    /// right, bottom left, bottom right). How opaque it shows is <see cref="IconSys.BackgroundAlpha"/>.
    /// </summary>
    public static byte[] Background(IconSys sys, int size)
    {
        ArgumentNullException.ThrowIfNull(sys);
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 2);
        var corners = sys.Background;
        var pixels = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
        {
            var v = y / (float)(size - 1);
            for (var x = 0; x < size; x++)
            {
                var u = x / (float)(size - 1);
                byte Channel(Func<Rgba, byte> of) => (byte)Math.Round(
                    (of(corners[0]) * (1 - u) * (1 - v)) + (of(corners[1]) * u * (1 - v)) + (of(corners[2]) * (1 - u) * v) + (of(corners[3]) * u * v));
                var at = ((y * size) + x) * 4;
                pixels[at] = Channel(colour => colour.B);
                pixels[at + 1] = Channel(colour => colour.G);
                pixels[at + 2] = Channel(colour => colour.R);
                pixels[at + 3] = 255;
            }
        }

        return pixels;
    }

    /// <summary>A save's list icon file and its <c>icon.sys</c>, from its content (a card image's save, a backup's); null without them.</summary>
    public static (byte[] File, IconSys Sys)? ListIconIn(SaveContent save)
    {
        ArgumentNullException.ThrowIfNull(save);
        if (save.Files.FirstOrDefault(file => file.Name == IconSysName) is not { } iconSys
            || IconSys.Parse(iconSys.Data) is not { ListIcon.Length: > 0 } sys
            || save.Files.FirstOrDefault(file => file.Name == sys.ListIcon) is not { } icon)
        {
            return null;
        }

        return (icon.Data, sys);
    }
}
