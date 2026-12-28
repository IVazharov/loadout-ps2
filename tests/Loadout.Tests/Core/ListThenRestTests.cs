namespace Loadout.Core;

public class ListThenRestTests
{
    // The Apps page: the list's label, header and four rows; APP DETAILS; MORE APPS, shown from its label and one row.
    private const double Floor = 188;

    private static readonly ListPart Details = new(188);

    private static ListPart MoreApps(int rows) => new(32 + (36 * rows), 68);

    [Fact]
    public void WithRoomEachTakesItsHeightAndWhatIsFreeStaysAtTheBottom()
    {
        Assert.Equal([230, 188, 140], ListThenRest.Heights(900, 230, Floor, [Details, MoreApps(3)]));

        // Fewer rows than four: the list keeps its floor.
        Assert.Equal([188, 188, 68], ListThenRest.Heights(900, 120, Floor, [Details, MoreApps(1)]));

        // Without a limit, as in a page that scrolls.
        Assert.Equal([230, 188, 140], ListThenRest.Heights(double.PositiveInfinity, 230, Floor, [Details, MoreApps(3)]));
        Assert.Equal([188, 188, 140], ListThenRest.Heights(double.PositiveInfinity, 120, Floor, [Details, MoreApps(3)]));
    }

    [Fact]
    public void OnAShortWindowTheListKeepsItsFloorAndMoreAppsGetsWhatIsLeft()
    {
        // 450: MORE APPS gets the 74 left of its 176, so it scrolls.
        Assert.Equal([188, 188, 74], ListThenRest.Heights(450, 120, Floor, [Details, MoreApps(4)]));

        // 390, about the window's least height: 14 left is less than MORE APPS' label and a row, so it gets none and the
        // list, with more rows than four, takes the 14.
        Assert.Equal([202, 188, 0], ListThenRest.Heights(390, 230, Floor, [Details, MoreApps(1)]));
        Assert.Equal([188, 188, 0], ListThenRest.Heights(390, 120, Floor, [Details, MoreApps(4)]));

        // Less than the floor and APP DETAILS: the details keep their height, the list gets the rest.
        Assert.Equal([112, 188, 0], ListThenRest.Heights(300, 230, Floor, [Details, MoreApps(1)]));
        Assert.Equal([0, 100, 0], ListThenRest.Heights(100, 230, Floor, [Details, MoreApps(1)]));
    }

    [Fact]
    public void ManyAppsScrollInTheListWhileMoreAppsFits()
    {
        Assert.Equal([272, 188, 140], ListThenRest.Heights(600, 500, Floor, [Details, MoreApps(3)]));
    }

    [Fact]
    public void NoHeightIsMoreThanThereIsRoomFor()
    {
        for (var available = 0; available <= 1000; available += 7)
        {
            foreach (var list in new double[] { 60, 188, 230, 700 })
            {
                foreach (var rows in new[] { 1, 2, 4 })
                {
                    var heights = ListThenRest.Heights(available, list, Floor, [Details, MoreApps(rows)]);

                    Assert.True(heights.Sum() <= available + 1e-9, $"{available} {list} {rows}: {string.Join(", ", heights)}");
                    Assert.True(heights[0] >= Math.Min(Floor, Math.Max(0, available - Details.Height)), $"{available} {list} {rows}: the list's floor");
                    Assert.True(heights[0] <= Math.Max(list, Floor), $"{available} {list} {rows}: no more than its rows");
                    Assert.True(heights[2] == 0 || heights[2] >= MoreApps(rows).Least || heights[2] == MoreApps(rows).Height, $"{available} {list} {rows}: a sliver");
                }
            }
        }
    }
}
