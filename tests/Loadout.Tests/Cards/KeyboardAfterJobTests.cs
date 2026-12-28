namespace Loadout.Cards;

public sealed class KeyboardAfterJobTests
{
    // Every job of the tab leaves the keyboard in the save list, as Delete… does, whatever its end; one on a card of the list at the
    // card's row; and neither takes it from a place the user gave it.
    [Theory]
    [InlineData(false, true, false, CardsTabPart.Saves, CardsTabPart.None)]
    [InlineData(false, false, false, CardsTabPart.Saves, CardsTabPart.None)]
    [InlineData(true, true, true, CardsTabPart.Cards, CardsTabPart.Tab)]
    [InlineData(true, true, false, CardsTabPart.Cards, CardsTabPart.Cards)]
    [InlineData(true, false, false, CardsTabPart.Cards, CardsTabPart.None)]
    public void OneRuleForEveryJob(bool onCardRow, bool hasNews, bool cardGone, CardsTabPart to, CardsTabPart over) =>
        Assert.Equal(new KeyboardAfterJob(to, over), KeyboardAfterJob.Of(onCardRow, hasNews, cardGone));

    /// <summary>Where the keyboard was found as a job ended, or as the rows were made again after it, and the job that ended.</summary>
    public enum Found
    {
        /// <summary>Put it back of a card, the button that began it turned off, the window itself has the keyboard.</summary>
        M2PutItBack,

        /// <summary>M2: Cancel of a backup, by its button, gone with the job.</summary>
        M2CancelOfABackup,

        /// <summary>Put it back and Put them back of saves, and Back up, each begun by a button the job turned off.</summary>
        N3PutThemBack,

        /// <summary>N's departure: after "no room" the keyboard on the news' button, which stays.</summary>
        N2TheNewsButtonThatStays,

        /// <summary>Put it back of a card three games use, its row made again 0.3 s after the job ended.</summary>
        O1RowMadeAgain,

        /// <summary>O2: Copy to… whose Copy was clicked with the mouse: the question gave the keyboard back to the save list itself.</summary>
        O2CopyClickedWithTheMouse,

        /// <summary>O2: Put it back… of a damaged card, which lists no save: its link went, leaving the empty save list itself.</summary>
        O2DamagedCardWithNoSave,

        /// <summary>Delete… pressed with the keyboard on a save's row: it stays there.</summary>
        DeleteFromItsRow,

        /// <summary>The user went to the side rail while the job ran.</summary>
        TheRail,

        /// <summary>The filter box, where the user typed while the job ran.</summary>
        TheFilterBox,
    }

    // Each case, and where the keyboard goes: a list itself never keeps it, the save list's row is one with a save,
    // and a place the user gave it stays theirs.
    [Theory]
    [InlineData(Found.M2PutItBack, true, KeyboardAt.Nowhere, true, CardsTabPart.Cards)]
    [InlineData(Found.M2CancelOfABackup, false, KeyboardAt.Nowhere, true, CardsTabPart.Saves)]
    [InlineData(Found.N3PutThemBack, false, KeyboardAt.Nowhere, true, CardsTabPart.Saves)]
    [InlineData(Found.N2TheNewsButtonThatStays, false, KeyboardAt.OnTab, true, CardsTabPart.None)]
    [InlineData(Found.O1RowMadeAgain, true, KeyboardAt.CardList, true, CardsTabPart.Cards)]
    [InlineData(Found.O2CopyClickedWithTheMouse, false, KeyboardAt.SaveList, true, CardsTabPart.Saves)]
    [InlineData(Found.O2DamagedCardWithNoSave, true, KeyboardAt.SaveList, false, CardsTabPart.Cards)]
    [InlineData(Found.DeleteFromItsRow, false, KeyboardAt.SaveRow, true, CardsTabPart.None)]
    [InlineData(Found.TheRail, false, KeyboardAt.Elsewhere, true, CardsTabPart.None)]
    [InlineData(Found.TheFilterBox, false, KeyboardAt.OnTab, true, CardsTabPart.None)]
    public void EveryCaseTheTestersFoundEndsOnARow(Found found, bool onCardRow, KeyboardAt at, bool savesListed, CardsTabPart to)
    {
        _ = found;
        Assert.Equal(to, KeyboardAfterJob.Of(onCardRow, hasNews: true, cardGone: false).Move(at, savesListed));
    }

    // A job on the save list whose card lists no save ends on the card's row; the card list itself goes to the card's row after any job.
    [Fact]
    public void TheSaveListWithoutASaveGivesTheCardsRow()
    {
        var saves = KeyboardAfterJob.Of(onCardRow: false, hasNews: false, cardGone: false);
        Assert.Equal(CardsTabPart.Cards, saves.Move(KeyboardAt.Nowhere, savesListed: false));
        Assert.Equal(CardsTabPart.Cards, saves.Move(KeyboardAt.SaveList, savesListed: false));
        Assert.Equal(CardsTabPart.Cards, saves.Move(KeyboardAt.CardList, savesListed: true));
    }

    // At any time, a job or none: a list itself never keeps the keyboard while it has a row; an empty save list keeps it, so Tab goes
    // through it as through any control, and every other place stays.
    [Theory]
    [InlineData(KeyboardAt.CardList, true, CardsTabPart.Cards)]
    [InlineData(KeyboardAt.CardList, false, CardsTabPart.Cards)]
    [InlineData(KeyboardAt.SaveList, true, CardsTabPart.Saves)]
    [InlineData(KeyboardAt.SaveList, false, CardsTabPart.None)]
    [InlineData(KeyboardAt.Nowhere, true, CardsTabPart.None)]
    [InlineData(KeyboardAt.CardRow, true, CardsTabPart.None)]
    [InlineData(KeyboardAt.SaveRow, true, CardsTabPart.None)]
    [InlineData(KeyboardAt.OnTab, true, CardsTabPart.None)]
    [InlineData(KeyboardAt.Elsewhere, true, CardsTabPart.None)]
    public void AListItselfNeverKeepsTheKeyboard(KeyboardAt at, bool savesListed, CardsTabPart to) =>
        Assert.Equal(to, KeyboardAfterJob.Settle(at, savesListed));

    // On OPL's card the save list is made again only once the card is read whole after the job, and a memory card a
    // delete emptied lists the saves Put them back wrote only once it is read again. Meanwhile the keyboard waits on the card's row,
    // which the rule put it on, and goes on to a save as they are listed; a card that lists none keeps it on its row.
    [Fact]
    public void P1TheCardsRowWaitsForTheSavesReadAgain()
    {
        var saves = KeyboardAfterJob.Of(onCardRow: false, hasNews: true, cardGone: false);
        var meanwhile = saves.Move(KeyboardAt.Nowhere, savesListed: false);
        Assert.Equal(CardsTabPart.Cards, meanwhile);

        var waits = saves.Holding(meanwhile, savesListed: false);
        Assert.Equal(CardsTabPart.Saves, waits.Move(KeyboardAt.CardRow, savesListed: true));
        Assert.Equal(CardsTabPart.Saves, waits.Move(KeyboardAt.CardList, savesListed: true));
        Assert.Equal(CardsTabPart.Cards, waits.Move(KeyboardAt.CardRow, savesListed: false));
        Assert.Equal(CardsTabPart.None, waits.Move(KeyboardAt.Elsewhere, savesListed: true));
        Assert.Equal(CardsTabPart.None, waits.Move(KeyboardAt.OnTab, savesListed: true));

        // A card's row the user went to during the job stays theirs, as before; so does every rule that didn't wait.
        Assert.Equal(CardsTabPart.None, saves.Move(KeyboardAt.CardRow, savesListed: true));
        Assert.Equal(saves, saves.Holding(CardsTabPart.Saves, savesListed: true));
        var card = KeyboardAfterJob.Of(onCardRow: true, hasNews: true, cardGone: false);
        Assert.Equal(card, card.Holding(CardsTabPart.Cards, savesListed: false));
    }

    // Show in Files on another tab: the file's row, from PS2 Setup's tabs and anything else, where Down would go to the next tab.
    [Theory]
    [InlineData(KeyboardAt.Nowhere)]
    [InlineData(KeyboardAt.CardList)]
    [InlineData(KeyboardAt.CardRow)]
    [InlineData(KeyboardAt.SaveList)]
    [InlineData(KeyboardAt.SaveRow)]
    [InlineData(KeyboardAt.OnTab)]
    [InlineData(KeyboardAt.Elsewhere)]
    public void AFileAskedForGetsTheKeyboardFromAnywhereOnce(KeyboardAt at)
    {
        var asked = KeyboardAfterJob.AfterFileAsked;
        Assert.Equal(CardsTabPart.Saves, asked.Move(at, savesListed: true));

        // It has it: a place the user or WPF gives the keyboard after that keeps it, but for a row made again.
        var has = asked.Holding(CardsTabPart.Saves, savesListed: true);
        Assert.Equal(KeyboardAfterJob.AfterFilesJob, has);

        // Its folder is read first: the place's row has it meanwhile, and gives it on as the rows come.
        Assert.Equal(CardsTabPart.Cards, asked.Move(at, savesListed: false));
        var waits = asked.Holding(CardsTabPart.Cards, savesListed: false);
        Assert.Equal(CardsTabPart.Saves, waits.Move(KeyboardAt.CardRow, savesListed: true));
        Assert.Equal(CardsTabPart.None, waits.Move(KeyboardAt.Elsewhere, savesListed: true));
    }

    // Connect again pressed with the mouse, the button off while it reads, the window itself had the keyboard: once the
    // read is listed it goes to the selected card's row, but never from a place the user gave it.
    [Theory]
    [InlineData(KeyboardAt.Nowhere, CardsTabPart.Cards)]
    [InlineData(KeyboardAt.CardList, CardsTabPart.Cards)]
    [InlineData(KeyboardAt.SaveList, CardsTabPart.Saves)]
    [InlineData(KeyboardAt.CardRow, CardsTabPart.None)]
    [InlineData(KeyboardAt.SaveRow, CardsTabPart.None)]
    [InlineData(KeyboardAt.OnTab, CardsTabPart.None)]
    [InlineData(KeyboardAt.Elsewhere, CardsTabPart.None)]
    public void P2AfterConnectTheCardsRow(KeyboardAt at, CardsTabPart to) =>
        Assert.Equal(to, KeyboardAfterJob.AfterConnect.Move(at, savesListed: true));
}
