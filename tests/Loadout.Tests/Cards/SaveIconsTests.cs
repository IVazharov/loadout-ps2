namespace Loadout.Cards;

/// <summary>
/// A save's list icon for the save list and SAVE DETAILS: found by its <c>icon.sys</c>, drawn at both sizes at once and kept
/// by the icon file's size and time, so SAVE DETAILS finds its still wherever the list's was drawn.
/// </summary>
public sealed class SaveIconsTests : IDisposable
{
    private const string Folder = "BASLUS-21005KH2S00";

    private static readonly DateTime Saved = new(2026, 11, 27, 14, 5, 0, DateTimeKind.Utc);

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-saveicons-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    [Fact]
    public void AListIconIsFoundByItsIconSys()
    {
        var sys = IconSys.Parse(IconFixtures.StillSys());
        var icon = new SaveRowFile("list.ico", 4_000, Saved);
        Assert.Equal(icon, SaveIcons.ListIconOf(Row(sys, icon)));

        // Without an icon.sys, or without the file it names.
        Assert.Null(SaveIcons.ListIconOf(Row(null, icon)));
        Assert.Null(SaveIcons.ListIconOf(Row(sys, new SaveRowFile("other.ico", 4_000, Saved))));
    }

    [Fact]
    public void AnIconIsDrawnAtTheListsSizeAndSaveDetailsAndBothAreKept()
    {
        var cache = new IconCache(_root);
        var sys = IconSys.Parse(IconFixtures.StillSys());
        var file = IconFixtures.Box();
        var row = Row(sys, new SaveRowFile("list.ico", file.Length, Saved));

        var still = SaveIcons.Draw(file, sys, "mc0:/", Folder, file.Length, Saved, 40, cache);

        var icon = Ps2Icon.Parse(file)!;
        Assert.Equal(IconRenderer.Render(icon, sys, 40), still);
        Assert.Equal(still, SaveIcons.Kept("mc0:/", row, 40, cache));
        Assert.Equal(IconRenderer.Render(icon, sys, SaveIcons.DetailsSize), SaveIcons.Kept("mc0:/", row, SaveIcons.DetailsSize, cache));

        // SAVE DETAILS' size asked first keeps the list's as well.
        var other = new IconCache(Path.Combine(_root, "other"));
        Assert.Equal(IconRenderer.Render(icon, sys, SaveIcons.DetailsSize), SaveIcons.Draw(file, sys, "mc0:/", Folder, file.Length, Saved, SaveIcons.DetailsSize, other));
        Assert.Equal(still, SaveIcons.Kept("mc0:/", row, 40, other));

        // Another card, or another date of the icon file, isn't the same icon.
        Assert.Null(SaveIcons.Kept("mc1:/", row, 40, cache));
        Assert.Null(SaveIcons.Kept("mc0:/", row with { Files = [new SaveRowFile("list.ico", file.Length, Saved.AddMinutes(1))] }, 40, cache));
    }

    [Fact]
    public void AFileThatIsntAnIconIsNeitherDrawnNorKept()
    {
        var cache = new IconCache(_root);
        var sys = IconSys.Parse(IconFixtures.StillSys());

        Assert.Null(SaveIcons.Draw([1, 2, 3], sys, "mc0:/", Folder, 3, Saved, 40, cache));
        Assert.Null(SaveIcons.Kept("mc0:/", Row(sys, new SaveRowFile("list.ico", 3, Saved)), 40, cache));
        Assert.Null(SaveIcons.Kept("mc0:/", Row(null, new SaveRowFile("list.ico", 3, Saved)), 40, cache));
    }

    [Fact]
    public void ASavesContentGivesItsListIconAndIconSys()
    {
        var save = CardFixtureBuilder.Save(Folder, "Loadout test 1", ("icon.sys", 964), ("list.ico", 1), ("data.bin", 100));
        save = save with { Files = [.. save.Files.Select(file => file.Name == "list.ico" ? file with { Data = IconFixtures.Box() } : file)] };

        var found = SaveIcons.ListIconIn(save);

        Assert.Equal(IconFixtures.Box(), found!.Value.File);
        Assert.Equal("list.ico", found.Value.Sys.ListIcon);

        // Without an icon.sys, or without the file it names.
        Assert.Null(SaveIcons.ListIconIn(save with { Files = [.. save.Files.Where(file => file.Name != "icon.sys")] }));
        Assert.Null(SaveIcons.ListIconIn(save with { Files = [.. save.Files.Where(file => file.Name != "list.ico")] }));
    }

    [Fact]
    public void SaveDetailsBackgroundBlendsTheFourCornersOfIconSys()
    {
        var sys = IconSys.Parse(IconFixtures.StillSys())! with
        {
            Background = [new Rgba(255, 0, 0, 0), new Rgba(0, 255, 0, 0), new Rgba(0, 0, 255, 0), new Rgba(255, 255, 255, 0)],
        };

        var pixels = SaveIcons.Background(sys, 3);

        // BGRA, opaque: the corners as they are, the middle their mean, the top edge's middle its two corners' mean.
        Assert.Equal(3 * 3 * 4, pixels.Length);
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, pixels[0..4]);
        Assert.Equal(new byte[] { 0, 255, 0, 255 }, pixels[8..12]);
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, pixels[24..28]);
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, pixels[32..36]);
        Assert.Equal(new byte[] { 0, 128, 128, 255 }, pixels[4..8]);
        Assert.Equal(new byte[] { 128, 128, 128, 255 }, pixels[16..20]);
    }

    private static SaveRow Row(IconSys? sys, SaveRowFile icon) =>
        new(Folder, sys, 184, Saved, [new SaveRowFile("icon.sys", 964, Saved), icon], null);
}
