namespace Loadout.Files;

/// <summary>When a page's status gives way to the line that changes wait on the Files tab (<see cref="FindsLine{T}"/>).</summary>
public sealed class FindsLineTests
{
    private sealed record Said(string Headline);

    private static readonly Said Read = new("The PS2 starts with Free HDBoot");
    private static readonly Said Done = new("Loadout Bay is on the hard disk");

    // PS2 Setup's other tabs: what the page did is read before the line takes its place.
    [Fact]
    public void ThePagesOwnNewsAreCoveredOnlyOnceTheyWereSeen()
    {
        var line = new FindsLine<Said>();
        Assert.True(line.MayCover(Read, new Said(Read.Headline)));
        Assert.False(line.MayCover(Done, Read));
        line.Seen(Done);
        Assert.True(line.MayCover(new Said(Done.Headline), Read));

        // The same words again are new news once something ran for them.
        line.Began();
        Assert.False(line.MayCover(Done, Read));
        Assert.True(line.MayCover(Read, Read));
    }

    // Installed Games and Apps: over the status as the finds came.
    [Fact]
    public void ALooksFindsCoverTheStatusThereIsAndNoLaterNews()
    {
        var line = new FindsLine<Said>();
        Assert.False(line.MayCover(Read));
        line.Came(Read, busy: false);
        line.Now(Read, busy: false);
        Assert.True(line.MayCover(Read));
        line.Now(Done, busy: false);
        Assert.False(line.MayCover(Done));
    }

    [Fact]
    public void WhatEndsTheWorkTheyCameDuringIsCovered()
    {
        var line = new FindsLine<Said>();
        var busy = new Said("Reading the game list");
        line.Came(busy, busy: true);
        Assert.False(line.MayCover(busy));
        line.Now(busy, busy: true);
        Assert.False(line.MayCover(busy));
        line.Now(Read, busy: false);
        Assert.True(line.MayCover(Read));
        line.Now(Done, busy: false);
        Assert.False(line.MayCover(Done));
    }
}
