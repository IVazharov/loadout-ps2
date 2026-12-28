using Loadout.Bay;
using Loadout.Cards;

namespace Loadout.Updates;

public sealed class BayUpdateTextsTests
{
    private const string Ours = "0.12.0";

    // "Newer" only where the PS2's is older; Enter puts none back; and one whose version can't be told is said to be another.
    [Theory]
    [InlineData("0.11.2", 0, "Update Loadout Bay on the PS2?", "This Loadout comes with a newer one, 0.12.0. It starts at once and takes the old one's place; the old one is kept.", "_Update", false)]
    [InlineData("0.12.1", 0, "Put an older Loadout Bay on the PS2?", "The PS2 has 0.12.1, this Loadout comes with 0.12.0. It's better to update Loadout: Check for updates is in About.", "_Put 0.12.0 on it", true)]
    [InlineData("0.13.0", 1, "Put an older Loadout Bay on the PS2?", "The PS2 has 0.13.0, this Loadout comes with 0.12.0. It's better to update Loadout: Check for updates is in About.", "_Put 0.12.0 on it", true)]
    [InlineData("?", 1, "Put an older Loadout Bay on the PS2?", "The PS2 has a newer one, this Loadout comes with 0.12.0. It's better to update Loadout: Check for updates is in About.", "_Put 0.12.0 on it", true)]
    [InlineData("?", 0, "Change Loadout Bay on the PS2?", "The PS2 runs another version than the one this Loadout comes with, 0.12.0. That one starts at once and takes its place; the other is kept.", "_Change it", false)]
    public void TheQuestionSaysWhichOfTheTwoIsNewer(string theirs, int protocol, string title, string body, string confirm, bool cancels)
    {
        var asked = BayUpdateTexts.Question(new BayHello((uint)(BayWire.ProtocolVersion + protocol), theirs, true), Ours);
        Assert.Equal((title, body, confirm, "_Not now"), (asked.Title, asked.Body, asked.Confirm, asked.Cancel));
        Assert.Equal((CardQuestionKind.Question, false, cancels), (asked.Kind, asked.Destructive, asked.CancelIsDefault));
    }

    [Fact]
    public void ABayThatSaysNothingOfItselfIsAnotherVersion() => Assert.Equal("Change Loadout Bay on the PS2?", BayUpdateTexts.Question(null, Ours).Title);

    [Fact]
    public void WithoutRoomItNamesWhatMakesSome()
    {
        var room = new BayUpgradeRoom(1_572_864, 4_404_019);
        var (free, needs) = ("1.5", "4.2");
        Assert.Equal(
            ($"It needs {needs} MB in OPL's partition, which has {free} MB free. Free some room in it, then Connect again. The one there works until then.", false),
            BayUpdateTexts.NoRoom(room with { Cards = new OplCardsInUse(0, true) }));
        Assert.Equal(
            ($"It needs {needs} MB in OPL's partition, which has {free} MB free. Delete a card no game uses, then Connect again. The one there works until then.", true),
            BayUpdateTexts.NoRoom(room with { Cards = new OplCardsInUse(2, false) }));
        Assert.False(BayUpdateTexts.NoRoom(room).OpensCards);
    }
}
