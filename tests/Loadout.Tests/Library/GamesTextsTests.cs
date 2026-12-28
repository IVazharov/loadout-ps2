using Loadout.Bay;

namespace Loadout.Library;

public sealed class GamesTextsTests
{
    [Fact]
    public void ThePanelSaysWhatTheHeaderDoesnt()
    {
        Assert.Equal("Loadout Bay 0.12.0", GamesTexts.ConnectedDetail("0.12.0", null));
        Assert.Equal(
            "Loadout Bay 0.12.0. Games go only in the first 128 GB of this disk, the part Sony's HDD Browser can read.",
            GamesTexts.ConnectedDetail("0.12.0", new BayDiskLimit(1, Sony: true, PartitionsPast: false)));
        Assert.Equal("14 GAMES · 16.5 GB FREE OF 40.0 GB", GamesTexts.Summary(14, "16.5 GB", "40.0 GB"));
        Assert.Equal("1 GAME · 1.0 GB FREE OF 40.0 GB", GamesTexts.Summary(1, "1.0 GB", "40.0 GB"));
    }

    // While something is typed in Find a game, the header says how many it shows, on all three pages alike.
    [Fact]
    public void TheHeaderSaysHowManyAreShown()
    {
        Assert.Equal("3 OF 14 GAMES · 16.5 GB FREE OF 40.0 GB", GamesTexts.Summary(14, "16.5 GB", "40.0 GB", found: 3));
        Assert.Equal("0 OF 1 GAME", GamesTexts.Games(1, found: 0));
        Assert.Equal("3 OF 15 GAMES · 13 WITH ARTWORK", Artwork.ArtworkTexts.Summary(15, 13, found: 3));
        Assert.Equal("No game here matches \"kh2\".", GamesTexts.NoGameMatches(" kh2 "));
    }
}
