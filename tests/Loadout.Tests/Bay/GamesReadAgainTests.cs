namespace Loadout.Bay;

/// <summary>When Installed Games reads the PS2 again by itself, after another page changed its hard disk.</summary>
public sealed class GamesReadAgainTests
{
    private const string Address = "192.168.1.10";

    private static readonly ListedPs2 Mine = ListedPs2.WithoutOpl(Address, "AA");
    private static readonly ListedPs2 Other = ListedPs2.WithoutOpl(Address, "BB");
    private static readonly ListedPs2 Moved = ListedPs2.WithoutOpl("192.168.1.20", "AA");

    private readonly GamesReadAgain _again = new();

    // Read, or failed at that PS2's list: the page says which PS2 it reached, and it reads once.
    [Fact]
    public void AChangedDiskIsReadOnceMore()
    {
        Assert.False(_again.Reads(Mine, Mine, Address));
        _again.Changed(Mine, Mine);
        Assert.True(_again.Reads(Mine, Mine, " " + Address));
        Assert.False(_again.Reads(Mine, Mine, Address));
    }

    // PS2 Setup's read after the change may have failed: the change tells which PS2 it was.
    [Fact]
    public void WithoutPs2SetupsReadTheChangeDecides()
    {
        _again.Changed(Mine, Mine);
        Assert.True(_again.Reads(Mine, null, Address));
        _again.Changed(Mine, Mine);
        Assert.False(_again.Reads(Mine, null, Moved.Host));
    }

    // Nobody connected there, or no PS2 answered: nothing connects by itself.
    [Fact]
    public void NobodyConnectedSoNothingIsRead()
    {
        _again.Changed(Mine, null);
        Assert.False(_again.Reads(null, Mine, Address));
        _again.Changed(Mine, null);
        Assert.False(_again.Reads(Mine, Mine, Address));
        _again.Changed(Mine, Mine);
        Assert.False(_again.Reads(null, Mine, Address));
    }

    // Another PS2's games are none of that disk's.
    [Fact]
    public void AnotherPs2IsNotRead()
    {
        _again.Changed(Other, Mine);
        Assert.False(_again.Reads(Mine, Other, Address));
        _again.Changed(Mine, Mine);
        Assert.False(_again.Reads(Other, Mine, Address));
        _again.Changed(Mine, Mine);
        Assert.False(_again.Reads(Mine, Other, Address));

        // Nor does it take the place of the change that waits.
        _again.Changed(Mine, Mine);
        _again.Changed(Other, Mine);
        Assert.True(_again.Reads(Mine, Mine, Address));
    }

    // A list from a Loadout Bay before 0.12 has no key, and the PS2 tells one once a new Loadout Bay runs there, as after the way from its own update that had no
    // room in OPL's partition: not read again, the page went on saying that the update wasn't made, beside a link that made one more partition. At the same address
    // it is taken for that PS2, as nothing is written by this: a change goes by the key alone (ListedPs2.CheckAsync).
    [Fact]
    public void WhereOneOfThemHasNoKeyTheAddressDecides()
    {
        var unnamed = ListedPs2.WithoutOpl(Address, null);
        _again.Changed(Mine, unnamed);
        Assert.True(_again.Reads(unnamed, Mine, Address));
        _again.Changed(unnamed, Mine);
        Assert.True(_again.Reads(Mine, null, Address));
        _again.Changed(Moved, unnamed);
        Assert.False(_again.Reads(unnamed, Moved, Moved.Host));
    }

    // The Connect goes to the address in Settings: only where that is this PS2's, which may have got another one since.
    [Fact]
    public void ItReadsWhereThePs2IsNow()
    {
        _again.Changed(Moved, Mine);
        Assert.True(_again.Reads(Mine, Moved, Moved.Host));
        _again.Changed(Mine, Mine);
        Assert.False(_again.Reads(Mine, Mine, Moved.Host));
    }
}
