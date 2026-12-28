namespace Loadout.Core;

public sealed class AccessLabelTests
{
    // A card's name in a label keeps its underscores, which are no access key's mark.
    [Theory]
    [InlineData("_Delete it from OPL's card for SLUS_207.45;_0 once copied", "Delete it from OPL's card for SLUS_207.45;_0 once copied")]
    [InlineData("Back up the _whole card first", "Back up the whole card first")]
    [InlineData("Delete th_is card…", "Delete this card…")]
    [InlineData("Copy to…", "Copy to…")]
    [InlineData("A__B _C_", "A_B C_")]
    [InlineData("__A", "_A")]
    [InlineData("_", "_")]
    [InlineData("", "")]
    public void AScreenReaderSaysTheLabelAsItIsShown(string label, string spoken) => Assert.Equal(spoken, AccessLabel.Spoken(label));
}
