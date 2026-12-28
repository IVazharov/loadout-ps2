namespace Loadout.Files;

public sealed class CrumbsShownTests
{
    [Theory]
    [InlineData(300, 0)]
    [InlineData(299, 1)]
    [InlineData(270, 1)]
    [InlineData(269, 2)]
    [InlineData(220, 2)]
    [InlineData(219, 3)]
    [InlineData(120, 3)]
    [InlineData(10, 3)]
    public void TheLastPartsStayAndTheFirstGiveWay(double available, int from) =>
        Assert.Equal(from, CrumbsShown.From([50, 50, 100, 100], 20, available));

    // The first part alone never gives way to an ellipsis: the place's own name is shorter to say.
    [Fact]
    public void OnePartIsAlwaysShown()
    {
        Assert.Equal(0, CrumbsShown.From([500], 20, 100));
        Assert.Equal(0, CrumbsShown.From([], 20, 100));
        Assert.Equal(1, CrumbsShown.From([50, 500], 20, 100));
    }
}
