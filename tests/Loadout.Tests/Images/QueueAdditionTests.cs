namespace Loadout.Images;

public sealed class QueueAdditionTests
{
    public static TheoryData<QueueAddition, string> Lines => new()
    {
        { new() { Games = 1 }, "Added 1 game." },
        { new() { Games = 3, OnTarget = 1 }, "Added 3 games, left out 1 already on the PS2." },
        { new() { Games = 3, OnTarget = 1, InQueue = 2, Unnamed = 1 }, "Added 3 games, left out 1 already on the PS2, 2 already in the queue and 1 given no name." },
        { new() { OnTarget = 2 }, "Left out 2 already on the PS2." },
        { new() { Refused = 1 }, "1 file can't be installed: the Detail column says why." },
        { new() { Refused = 2, InQueue = 1 }, "Left out 1 already in the queue. 2 files can't be installed: the Detail column says why." },
        { new() { EmptyFolders = [@"C:\Users\x\Downloads"] }, "There is no ISO, BIN, CUE or CHD file in Downloads." },
        { new() { EmptyFolders = [@"E:\"] }, "There is no ISO, BIN, CUE or CHD file in E:." },
        { new() { Games = 1, EmptyFolders = ["a", "b"] }, "Added 1 game. There is no ISO, BIN, CUE or CHD file in 2 of the folders." },
        { new(), string.Empty },
    };

    [Theory]
    [MemberData(nameof(Lines))]
    public void SaysWhatBecameOfAllThatWasAdded(QueueAddition added, string said)
    {
        ArgumentNullException.ThrowIfNull(added);
        Assert.Equal(said, added.Say("the PS2"));
    }

    [Fact]
    public void ADriveGoesByItsLetter() => Assert.Equal("Left out 1 already on E:.", new QueueAddition { OnTarget = 1 }.Say("E:"));

    [Fact]
    public void TheChecksTickSaysWhatItCosts() => Assert.Equal(
        ("Reads each game back from the PS2 and compares it. Adds about a third to the install's time; Skip the check stops it.",
            "Reads each game back from E: and compares it. Adds the time to read it; Skip the check stops it."),
        (InstallTexts.CheckTip(null), InstallTexts.CheckTip("E:")));

    // Windows brings a Loadout that runs as administrator no drops: the card asks for none then.
    [Fact]
    public void TheEmptyCardAsksForADropOnlyWhereOneCanCome()
    {
        Assert.Contains("Drop", InstallTexts.EmptyCard(administrator: false).Headline, StringComparison.Ordinal);
        var (headline, detail) = InstallTexts.EmptyCard(administrator: true);
        Assert.DoesNotContain("Drop", headline, StringComparison.Ordinal);
        Assert.Contains("while it runs as administrator", detail, StringComparison.Ordinal);
    }
}
