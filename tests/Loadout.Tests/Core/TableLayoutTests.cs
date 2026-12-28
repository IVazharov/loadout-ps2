namespace Loadout.Core;

public class TableLayoutTests
{
    [Fact]
    public void ALayoutSurvivesItsJson()
    {
        var layout = new TableLayout(["title", "art"], new Dictionary<string, double> { ["title"] = 340.5 });

        var read = TableLayout.Parse(layout.ToJson());

        Assert.NotNull(read);
        Assert.Equal(["title", "art"], read.Order);
        Assert.Equal(340.5, read.Widths["title"]);
    }

    [Fact]
    public void TheJsonUsesTheDocumentedNames()
    {
        var json = new TableLayout(["art"], new Dictionary<string, double> { ["art"] = 56 }).ToJson();

        Assert.Equal("""{"order":["art"],"widths":{"art":56}}""", json);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    public void TextThatIsNotALayoutGivesNull(string? json) => Assert.Null(TableLayout.Parse(json));

    [Fact]
    public void WidthsThatAreNotPositiveAreDropped()
    {
        var read = TableLayout.Parse("""{"order":[],"widths":{"a":0,"b":-4,"c":90}}""");

        Assert.NotNull(read);
        Assert.Equal(["c"], read.Widths.Keys);
    }

    [Fact]
    public void ColumnsShownAndHiddenSurviveTheJsonAndAnOlderLayoutReadsAsBefore()
    {
        var json = new TableLayout(["cover", "name"], new Dictionary<string, double>()) { Shown = new Dictionary<string, bool> { ["cover"] = false, ["folder"] = true } }.ToJson();
        Assert.Equal("""{"order":["cover","name"],"widths":{},"shown":{"cover":false,"folder":true}}""", json);

        var read = TableLayout.Parse(json)!;
        Assert.False(read.Shows("cover", atFirst: true));
        Assert.True(read.Shows("folder", atFirst: false));
        Assert.True(read.Shows("icon", atFirst: true));

        // A layout stored before: its order and widths as they were, every column as the table has it at first.
        var before = TableLayout.Parse("""{"order":["icon","cover","name","size","saved"],"widths":{"name":320}}""")!;
        Assert.Empty(before.Shown);
        Assert.Equal((true, false), (before.Shows("cover", atFirst: true), before.Shows("folder", atFirst: false)));
        Assert.Equal(320, before.Widths["name"]);
        Assert.Equal(["icon", "cover", "name", "size", "saved", "folder"], before.Arrange(["cover", "icon", "name", "folder", "size", "saved"]));
    }

    [Fact]
    public void AHiddenColumnKeepsItsPlaceWhileTheOthersMove()
    {
        // Hidden: cover (first) and folder (after name). Moved: saved before name.
        Assert.Equal(["cover", "icon", "saved", "name", "folder", "size"], TableLayout.WithHidden(["cover", "icon", "name", "folder", "size", "saved"], ["icon", "saved", "name", "size"]));

        // Two hidden in a row stay together, in their order; none hidden, the order shown.
        Assert.Equal(["name", "a", "b", "size"], TableLayout.WithHidden(["size", "name", "a", "b"], ["name", "size"]));
        Assert.Equal(["b", "a"], TableLayout.WithHidden(["a", "b"], ["b", "a"]));
    }

    [Fact]
    public void ArrangeDropsUnknownIdsAndKeepsNewOnesInTheirDefaultPlace()
    {
        var layout = new TableLayout(["size", "gone", "title", "size"], new Dictionary<string, double>());

        var order = layout.Arrange(["art", "title", "modes", "size"]);

        Assert.Equal(["size", "title", "art", "modes"], order);
    }
}
