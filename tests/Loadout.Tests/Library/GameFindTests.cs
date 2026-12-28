namespace Loadout.Library;

/// <summary>Find a game, one rule for Installed Games, Install and Artwork: when the box is there, what it shows, and when its text goes by itself.</summary>
public sealed class GameFindTests
{
    private static readonly FindableGame Kh2 = new("kh2", "Kingdom Hearts II", "SLUS-21005");
    private static readonly FindableGame Burnout = new("b3", "Burnout 3", "SLUS-21050", "takedown.iso");

    [Fact]
    public void TheBoxIsThereFromTenGamesOn()
    {
        Assert.False(Of(9).IsOffered);
        Assert.True(Of(10).IsOffered);
        Assert.False(new GameFind().IsOffered);
    }

    // Below ten, by Ctrl+F; and it goes once it is left empty, not before.
    [Fact]
    public void InAShortListItIsThereWhileItIsUsed()
    {
        var find = Of(3);
        find.Use(true);
        Assert.True(find.IsOffered);
        find.Type("kh");
        find.Use(false);
        Assert.True(find.IsOffered);
        find.Type(string.Empty);
        Assert.False(find.IsOffered);

        // With no game there is nothing to find.
        var none = new GameFind();
        none.Use(true);
        Assert.False(none.IsOffered);

        // Fewer games by now, with the keyboard in it.
        var fewer = Of(10);
        fewer.Use(true);
        fewer.Read(Games(9));
        Assert.True(fewer.IsOffered);
    }

    [Fact]
    public void ItShowsWhatIsFoundByTitleDiscIdOrFile()
    {
        var find = new GameFind();
        find.Read([Kh2, Burnout]);
        Assert.Equal((null, true, true), (find.Found, find.Shows(Kh2), find.Shows(Burnout)));

        find.Type("slus21005");
        Assert.Equal((1, true, false), (find.Found, find.Shows(Kh2), find.Shows(Burnout)));
        find.Type("TAKEDOWN");
        Assert.Equal((1, false, true), (find.Found, find.Shows(Kh2), find.Shows(Burnout)));
        find.Type("tekken");
        Assert.Equal((0, true), (find.Found, find.NothingMatches));
        find.Clear();
        Assert.Equal((null, false, string.Empty), (find.Found, find.NothingMatches, find.Text));
        find.Type("  ");
        Assert.Equal((null, false), (find.Found, find.IsOn));
    }

    [Fact]
    public void AGameWithChangesNotSavedStaysShown()
    {
        var find = new GameFind();
        find.Read([Kh2, Burnout]);
        find.Type("kingdom", unsaved: ["b3"]);
        Assert.Equal((2, true), (find.Found, find.Shows(Burnout)));

        // Read again with them, too; saved or undone by the next letter, it goes by the box as the others do.
        find.Read([Kh2, Burnout], unsaved: ["b3"]);
        Assert.True(find.Shows(Burnout));
        find.Type("kingdom h");
        Assert.False(find.Shows(Burnout));
    }

    // It stays over Connect again, and goes where it would hide what is new there, or what was given another title.
    [Fact]
    public void ItGoesWhereItWouldHideWhatThePersonLooksForNext()
    {
        GameFind Typed()
        {
            var find = new GameFind();
            find.Read([Kh2, Burnout]);
            find.Type("kingdom");
            return find;
        }

        var again = Typed();
        again.Read([Burnout, Kh2]);
        Assert.Equal("kingdom", again.Text);
        again.Read([Burnout]);
        Assert.Equal(("kingdom", true), (again.Text, again.NothingMatches));

        var added = Typed();
        added.Read([Kh2, Burnout, new("new", "Tekken 5", "SLUS-21059")]);
        Assert.Equal((string.Empty, null), (added.Text, added.Found));

        var matching = Typed();
        matching.Read([Kh2, Burnout, new("new", "Kingdom Hearts", "SLUS-20370")]);
        Assert.Equal(("kingdom", 2), (matching.Text, matching.Found));

        var renamed = Typed();
        renamed.Read([Kh2 with { Title = "KH 2" }, Burnout]);
        Assert.Equal(string.Empty, renamed.Text);
    }

    [Fact]
    public void WhatMustBeSeenTakesTheTextAwayOnlyWhereItIsHidden()
    {
        var find = new GameFind();
        find.Read([Kh2, Burnout]);
        find.Type("kingdom");
        Assert.False(find.MustShow(Kh2));
        Assert.Equal("kingdom", find.Text);
        Assert.True(find.MustShow(Burnout));
        Assert.Equal(string.Empty, find.Text);
    }

    private static GameFind Of(int games)
    {
        var find = new GameFind();
        find.Read(Games(games));
        return find;
    }

    private static List<FindableGame> Games(int games) => [.. Enumerable.Range(0, games).Select(i => new FindableGame("game " + i, "Game " + i, "SLUS-2000" + i))];
}
