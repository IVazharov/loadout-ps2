using System.Text;
using System.Windows;
using System.Windows.Controls;
using Loadout.App.Controls;
using Loadout.Cards;
using Loadout.Setup;

namespace Loadout.App;

/// <summary>
/// The lists of copies and backups on this PC a person picks from, where Loadout knows two PS2s: a copy of the other one is no earlier version of this one's
/// file, one that may be is said to be so and never chosen first, and a backup, which may go to either on purpose, says whose it is.
/// </summary>
public sealed class WhoseCopyTests
{
    private const string OplSettings = "hdd0:+OPL/conf_opl.cfg", NotKnown = " · not known which PS2 it's from";

    // What a save of PS2 Setup keeps of the file it replaces, on that day of November.
    private static void Keep(TestApp app, string path, string? key, int day, string text)
    {
        var when = new DateTimeOffset(new DateTime(2026, 11, day, 18, 3, 0, DateTimeKind.Local));
        SetupCopies.Keep(app.SetupCopies, SetupCopies.SaveFolder(Path.Combine(app.Folder, "Settings"), when), path, Encoding.ASCII.GetBytes(text), when, key);
    }

    private static string Text(bool menu, string mark) => menu
        ? SetupScenes.MenuText("Browser|OSDSYS", mark + "|mass:/" + mark + ".ELF")
        : "scrolling=2\r\nremember_last=1\r\ntheme=" + mark + "\r\n";

    // On both tabs.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RestorePreviousListsThisPs2sOwnCopies(bool menu) => Ui.Run(async () =>
    {
        var path = menu ? SetupScenes.FreeHdBootCnf : OplSettings;
        using var two = new TwoPs2s(app => Keep(app, path, TwoPs2s.BedroomKey, 26, Text(menu, "THEIRS")));
        var setup = two.Main.Setup;
        (setup.ShowsOplTab, setup.ShowsMenuTab) = (!menu, menu);
        bool Shows() => menu ? ((MenuTabViewModel)setup.MenuTab!).ShowsRestore : ((OplTabViewModel)setup.OplTab!).ShowsRestore;
        async Task<QuestionPicker> Asks()
        {
            two.App.Questions.Clear();
            (menu ? ((MenuTabViewModel)setup.MenuTab!).RestoreCommand : ((OplTabViewModel)setup.OplTab!).RestoreCommand).Execute(null);
            await Ui.Until(() => two.App.Questions.Count > 0);
            await two.Quiet();
            return Assert.Single(two.App.Questions).Picker!;
        }

        await Ps2Tests.Connect(two.App);
        two.Main.SelectedPage = two.Main.Pages.Single(page => page.Content == setup);
        await two.Quiet();
        Assert.Equal(TwoPs2s.LivingKey, setup.Snapshot!.Info.ConsoleKey);
        Assert.False(Shows());

        // One that may be this PS2's: it is there to choose, and Restore waits until it is.
        Keep(two.App, path, null, 27, Text(menu, "WHOSE"));
        setup.ConnectCommand.Execute(null);
        await two.Quiet();
        Assert.True(Shows());
        var picker = await Asks();
        Assert.Equal(["As it was on 27 Nov 2026 at 18:03 · on this PC" + NotKnown], picker.Options);
        Assert.Equal((-1, "Choose a version"), (picker.Selected, picker.Placeholder));
        Assert.True(picker.Show(0).CanConfirm);

        await two.Main.PickPs2Async(TwoPs2s.BedroomKey);
        await two.Quiet();
        two.Main.SelectedPage = two.Main.Pages.Single(page => page.Content == setup);
        await two.Quiet();
        if (setup.Snapshot is null)
        {
            setup.ConnectCommand.Execute(null);
            await two.Quiet();
        }

        Assert.Equal(TwoPs2s.BedroomKey, setup.Snapshot!.Info.ConsoleKey);
        picker = await Asks();
        Assert.Equal(["As it was on 27 Nov 2026 at 18:03 · on this PC" + NotKnown, "As it was on 26 Nov 2026 at 18:03 · on this PC"], picker.Options);
        Assert.Equal((1, null), (picker.Selected, picker.Placeholder));
    });

    // In the window itself, never shown: with nothing chosen it says "Choose a version" and Restore is off, whatever the question
    // knows of each version, and on once one is chosen.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RestoreWaitsForAVersionInTheWindow(bool showFor) => Ui.AtEach(() =>
    {
        // The windows' own style takes its picture from the app, which isn't the one that runs here.
        using var themes = new AppThemes();
        Application.Current.Resources[typeof(Window)] = new Style(typeof(Window));
        try
        {
            var view = new QuestionView([], string.Empty, false, true);
            var question = new Question("Restore previous settings", "Puts back a copy.", "_Restore", "Cancel")
            {
                Picker = new QuestionPicker("Version", ["As it was on 27 Nov 2026 at 18:03"], -1, _ => view) { Enabled = [true], Placeholder = "Choose a version", ItemLines = 4 },
                ShowFor = showFor ? (index, _) => view with { CanConfirm = index >= 0 } : null,
            };
            var seen = new List<(bool On, Visibility Placeholder, string Text)>();
            var (box, words) = (0.0, 0.0);
            var answer = QuestionDialog.Answer(null, question, dialog =>
            {
                seen.Add((dialog.ConfirmButton.IsEnabled, dialog.PickerPlaceholder.Visibility, dialog.PickerPlaceholder.Text));
                var content = Ui.At((FrameworkElement)dialog.Content);
                content.Measure(new Size(dialog.Width, double.PositiveInfinity));
                content.Arrange(new Rect(content.DesiredSize));
                (box, words) = (dialog.PickerBox.ActualWidth, TextProbe.Like(dialog.PickerPlaceholder).WidthOf(dialog.PickerPlaceholder.Text));
                dialog.PickerBox.SelectedIndex = 0;
                seen.Add((dialog.ConfirmButton.IsEnabled, dialog.PickerPlaceholder.Visibility, dialog.PickerPlaceholder.Text));
                dialog.Close();
                return false;
            });
            Assert.Null(answer);
            Assert.Equal((false, Visibility.Visible, "Choose a version"), seen[0]);

            // They stand before the box's arrow, never under it.
            Assert.True(words > 40 && box >= 12 + words + 32, "Box " + box + ", words " + words);
            Assert.Equal((true, Visibility.Collapsed), (seen[1].On, seen[1].Placeholder));
        }
        finally
        {
            Application.Current.Resources.Remove(typeof(Window));
        }

        return Task.CompletedTask;
    });

    [Fact]
    public Task AddItemOffersNoItemOfTheOtherPs2sMenu() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s(app =>
        {
            Keep(app, SetupScenes.FreeHdBootCnf, TwoPs2s.BedroomKey, 26, Text(true, "THEIRS"));
            Keep(app, SetupScenes.FreeHdBootCnf, null, 27, Text(true, "WHOSE"));
            Keep(app, SetupScenes.FreeHdBootCnf, TwoPs2s.LivingKey, 25, Text(true, "MINE"));
        });
        var setup = two.Main.Setup;
        setup.ShowsMenuTab = true;
        await Ps2Tests.Connect(two.App);
        two.Main.SelectedPage = two.Main.Pages.Single(page => page.Content == setup);
        await two.Quiet();
        two.App.Questions.Clear();

        ((MenuTabViewModel)setup.MenuTab!).AddCommand.Execute(null);

        var picker = Assert.Single(two.App.Questions).Picker!;
        Assert.Equal(
            ["MINE · in the menu until 25 Nov 2026", "Browser · in the menu until 25 Nov 2026", "WHOSE · in the menu until 27 Nov 2026" + NotKnown],
            picker.Options.Where(option => option.Contains(" until ", StringComparison.Ordinal)).OrderBy(option => option.StartsWith("Browser", StringComparison.Ordinal)).ThenBy(option => option, StringComparer.Ordinal)
                .OrderBy(option => option.EndsWith(NotKnown, StringComparison.Ordinal)));
    });

    // Each PS2 has a memory card 1. Its name is the one it has now, and one forgotten keeps it.
    [Fact]
    public Task BackupsOnThisPcSayWhosePs2TheyAreOf() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s(app =>
        {
            app.SaveStore.SetAnswer(TwoPs2s.LivingKey, true);
            app.SaveStore.SetAnswer(TwoPs2s.BedroomKey, true);
        });
        var (setup, cards) = (two.Main.Setup, two.Main.Setup.MemoryCards);
        await Ps2Tests.Connect(two.App);
        await two.Quiet();
        await two.Main.PickPs2Async(TwoPs2s.BedroomKey);
        await two.Quiet();
        Assert.Equal(2, two.App.SaveBackups.AllSaves().Count);
        setup.ShowsCardsTab = true;
        two.Main.SelectedPage = two.Main.Pages.Single(page => page.Content == setup);
        await two.Quiet();
        cards.SelectedRow = cards.Rows.OfType<CardItem>().Single(card => card.Kind == CardItemKind.Backups);
        await Ui.Until(() => cards.Saves.Count == 2);
        IEnumerable<string?> Lines() => cards.Saves.Select(save => save.Line2).Order(StringComparer.Ordinal);
        Assert.Equal(["From memory card 1 of Bedroom · 1 backup", "From memory card 1 of Living room · 1 backup"], Lines());

        two.App.AskText = _ => "Attic";
        two.Main.Ps2s.Rows.Single(row => row.Key == TwoPs2s.BedroomKey).RenameCommand.Execute(null);
        Assert.Equal(["From memory card 1 of Attic · 1 backup", "From memory card 1 of Living room · 1 backup"], Lines());

        two.App.AskText = _ => "Cellar";
        two.Main.Ps2s.Rows.Single(row => row.Key == TwoPs2s.LivingKey).RenameCommand.Execute(null);
        Assert.Equal(["From memory card 1 of Attic · 1 backup", "From memory card 1 of Cellar · 1 backup"], Lines());

        two.App.Confirm = _ => true;
        two.Main.Ps2s.Rows.Single(row => row.Key == TwoPs2s.LivingKey).ForgetCommand.Execute(null);
        await two.Quiet();
        Assert.Equal(["From memory card 1 of Attic · 1 backup", "From memory card 1 of Cellar · 1 backup"], Lines());

        // A backup's record keeps the card's own name.
        Assert.All(two.App.SaveBackups.AllSaves(), backup => Assert.Equal("memory card 1", backup.Source.SentenceName));
    });
}
