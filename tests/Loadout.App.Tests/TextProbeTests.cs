using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Loadout.App.Controls;

namespace Loadout.App;

/// <summary>What Loadout measures to tell whether a text fits is as wide as what the page then draws, whatever the display's scaling: at 100 % letters are put
/// on whole pixels, so a text measured in another way there can be some pixels off.</summary>
public sealed class TextProbeTests
{
    // 1s and 4s are as wide as each other only where the figures are of one width.
    private const string Line = "1,111 MB of 4,417 MB, 11.7 MB/s, 11 min 11 s left. Will it fit? KINGDOM HEARTS II";

    private static readonly double[] Scalings = [.. Ui.Scalings, 2, 2.5];

    [Fact]
    public Task ATextIsMeasuredAsThePageDrawsIt() => Ui.AtEach(() =>
    {
        using var themes = new AppThemes();
        string[] styles = ["Text.Headline", "Text.Detail", "Text.Cell", "Text.Label"];
        List<TextBlock> texts = [];

        // Each style by itself, with figures of one width said on the text, as a status panel's, and in a list, which says so for all its rows.
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var columns = new GridView();
        var list = new ListView { View = columns, ItemsSource = new[] { Line } };
        foreach (var style in styles)
        {
            row.Children.Add(Text(style));
            var status = Text(style);
            Typography.SetNumeralAlignment(status, FontNumeralAlignment.Tabular);
            row.Children.Add(status);
            var cell = new FrameworkElementFactory(typeof(TextBlock));
            cell.SetValue(TextBlock.TextProperty, Line);
            cell.SetValue(FrameworkElement.StyleProperty, status.Style);
            columns.Columns.Add(new GridViewColumn { Width = 1000, CellTemplate = new DataTemplate { VisualTree = cell } });
        }

        Page(new StackPanel { Children = { row, list } });
        var rows = PageView.Under<TextBlock>(list).Where(text => text.Text == Line).ToList();
        Assert.Equal(styles.Length, rows.Count);
        texts.AddRange(rows);
        Assert.All(texts, text => Assert.InRange(text.DesiredSize.Width, 300, 900));
        Assert.All(texts, text => Assert.Equal(text.DesiredSize.Width, TextProbe.Like(text).WidthOf(Line)));

        // And told only the style and the list, as a table's columns are fitted before their rows are made.
        Assert.All(rows, text => Assert.Equal(text.DesiredSize.Width, TextProbe.In(list, text.Style).WidthOf(Line)));

        TextBlock Text(string style)
        {
            var text = new TextBlock { Text = Line, Style = (Style)Application.Current.FindResource(style) };
            texts.Add(text);
            return text;
        }
    }, Scalings);

    // A question's picker, whose tooltip has the option whole only where the closed picker cuts it.
    [Fact]
    public Task APickersOptionIsMeasuredAsItDrawsIt() => Ui.AtEach(() =>
    {
        using var themes = new AppThemes();
        var picker = new ComboBox { ItemsSource = new[] { Line }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Left };
        Page(picker);
        var shown = Assert.Single(PageView.Under<TextBlock>(picker), text => text.Text == Line);
        Assert.Equal(shown.DesiredSize.Width, TextProbe.Like(picker).WidthOf(Line));
    }, Scalings);

    private static void Page(UIElement content)
    {
        var page = Ui.At(new Grid { Children = { content } });
        TextOptions.SetTextFormattingMode(page, TextFormattingMode.Display);
        page.SetResourceReference(TextElement.FontFamilyProperty, "FontUi");
        TextElement.SetFontSize(page, 14);
        page.Measure(new Size(20000, 2000));
        page.Arrange(new Rect(page.DesiredSize));
        page.UpdateLayout();
    }
}
