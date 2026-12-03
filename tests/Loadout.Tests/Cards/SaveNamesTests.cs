using Loadout.Core;

namespace Loadout.Cards;

public sealed class SaveNamesTests
{
    [Theory]
    [InlineData("BASLUS-21005KH2S00", "SLUS-21005")]
    [InlineData("BESLES-50765SAVE", "SLES-50765")]
    [InlineData("BISCPS-15100", "SCPS-15100")]
    [InlineData("BKSLPM-67524S00", "SLPM-67524")]
    public void ASavesFolderNameHoldsItsDiscId(string folder, string discId)
        => Assert.Equal(discId, SaveNames.DiscIdOf(folder)?.Canonical);

    [Theory]
    [InlineData("")]
    [InlineData("B")]
    [InlineData("OPL")]
    [InlineData("BADATA-SYSTEM")]
    [InlineData("BAEXEC-SYSTEM")]
    [InlineData("BASLUS-2100")]
    [InlineData("BASLUS21005KH2")]
    [InlineData("CASLUS-21005KH2S00")]
    [InlineData("B1SLUS-21005KH2S00")]
    [InlineData("SLUS-21005")]
    public void AnotherNameHoldsNone(string folder)
        => Assert.Null(SaveNames.DiscIdOf(folder));

    [Theory]
    [InlineData("FFX Save 01", "Final Fantasy X", "Final Fantasy X")]
    [InlineData("KINGDOM HEARTS", "Kingdom Hearts II", "Kingdom Hearts II")]
    [InlineData("", "Final Fantasy X", "Final Fantasy X")]
    [InlineData("FINAL FANTASY X", "Final Fantasy X", null)]
    [InlineData("Final-Fantasy X!", "Final Fantasy X", null)]
    [InlineData("KINGDOM HEARTS II SAVE 3", "Kingdom Hearts II", null)]
    [InlineData("FFX Save 01", null, null)]
    [InlineData("FFX Save 01", " ", null)]
    public void LoadoutsTitleIsTheSecondLineOnlyWhenTheFirstDoesntStartWithIt(string title, string? loadoutTitle, string? line)
        => Assert.Equal(line, SaveNames.SecondLine(title, loadoutTitle));
}
