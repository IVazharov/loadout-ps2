namespace Loadout.Cards;

/// <summary>
/// After a job that changed the saves of the card shown, the keyboard is on a save row that is also selected:
/// the one after the last deleted, else the one before, else (none left) the card's row; after any other job the save selected, else
/// the one selected as the job began, else the first.
/// </summary>
public sealed class SavesBeforeJobTests
{
    private const string Card = "mc|0";

    [Theory]
    [InlineData("B", "C")]
    [InlineData("C", "D")]
    [InlineData("D", "C")]
    [InlineData("A", "B")]
    [InlineData("B C", "D")]
    [InlineData("C D", "B")]
    [InlineData("A D", "C")]
    public void P7TheOneAfterTheLastDeletedElseTheOneBefore(string deleted, string row)
    {
        string[] order = ["A", "B", "C", "D"];
        var gone = deleted.Split(' ');
        var before = new SavesBeforeJob(Card, order, gone, Deletes: true);
        string[] now = [.. order.Except(gone)];

        // Read again after the delete, the list has lost what was selected.
        Assert.Equal(row, before.RowNow(Card, now, []));
    }

    // Until the read after it lands, the list still shows what was deleted: the keyboard stays on it, and goes on as it goes.
    [Fact]
    public void WhatWasDeletedStillListedKeepsItsRow() =>
        Assert.Equal("B", new SavesBeforeJob(Card, ["A", "B", "C"], ["B"], Deletes: true).RowNow(Card, ["A", "B", "C"], ["B"]));

    [Fact]
    public void NoneLeftGivesTheCardsRow() =>
        Assert.Null(new SavesBeforeJob(Card, ["A", "B"], ["A", "B"], Deletes: true).RowNow(Card, [], []));

    // P1: OPL's card is listed again only after its whole read, the selection gone with its rows; Put them back after it.
    [Fact]
    public void P1TheRowSelectedAsTheJobBeganWhenTheReadLostIt() =>
        Assert.Equal("C", new SavesBeforeJob(Card, ["A", "C"], ["C"], Deletes: false).RowNow(Card, ["A", "B", "C"], []));

    // Put them back to a memory card the delete had emptied: nothing was selected, so the first save.
    [Fact]
    public void P1TheFirstSaveOfACardThatHadNone() =>
        Assert.Equal("A", new SavesBeforeJob(Card, [], [], Deletes: false).RowNow(Card, ["A", "B"], []));

    // A selection that is still there stays, the keyboard on the first of it in the list's order.
    [Fact]
    public void TheSelectionThatStaysKeepsTheKeyboard() =>
        Assert.Equal("B", new SavesBeforeJob(Card, ["A", "B", "C"], ["C"], Deletes: true).RowNow(Card, ["A", "B", "C", "D"], ["D", "B"]));

    // Another card shown since the job began: its own selection, else its first save.
    [Theory]
    [InlineData(new string[0], "X")]
    [InlineData(new[] { "Y" }, "Y")]
    public void AnotherCardKeepsItsOwn(string[] selected, string row) =>
        Assert.Equal(row, new SavesBeforeJob(Card, ["A", "B"], ["A"], Deletes: true).RowNow("opl|KH2", ["X", "Y"], selected));

    // A job that began with no card shown (a news link's) knows nothing of the list's order.
    [Fact]
    public void NoneBeforeGivesTheSelectedElseTheFirst()
    {
        Assert.Equal("B", SavesBeforeJob.None.RowNow(Card, ["A", "B"], ["B"]));
        Assert.Equal("A", SavesBeforeJob.None.RowNow(Card, ["A", "B"], []));
        Assert.Null(SavesBeforeJob.None.RowNow(Card, [], []));
    }
}
