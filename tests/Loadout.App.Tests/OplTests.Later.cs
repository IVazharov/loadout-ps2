using System.Globalization;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;
using Loadout.Setup;

namespace Loadout.App;

/// <summary>More of OPL's partition.</summary>
public sealed partial class OplTests
{
    // "Start them from +OPL2" says that Restore previous menu… brings the old menu back, and it does while the Loadout Bay that menu starts is in +OPL. Once it isn't,
    // Restore is off, and why stands under the box, whose own line is too long to show it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task TheOldMenuComesBackAsTheNewsSays(bool there) => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        await MoveAsync(ps2, host);
        ps2.StepOplJob(100_000);
        var old = Menu(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes };
        var setup = app.Main.Setup;
        await ShowAsync(app, "PS2 Setup");
        setup.ShowsMenuTab = true;
        var menu = (MenuTabViewModel)setup.MenuTab!;
        Assert.Single(menu.StartsLeft).Run.Execute(null);
        await Ui.Until(() => setup.ShownStatus.Kind == StatusKind.Ok && menu.StartsLeft.Count == 0);
        await QuietAsync(app);
        Assert.Equal("The old menu is kept: Restore previous menu… on the Start-up menu tab brings it back.", setup.ShownStatus.Detail);
        if (!there)
        {
            ps2.PathFiles.Remove("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf");
        }

        var changed = Menu(ps2);
        menu.RestoreCommand.Execute(null);
        await Ui.Until(() => app.Questions.Exists(question => question.Title == "Restore previous menu"));
        await QuietAsync(app);

        var picker = app.Questions.Single(question => question.Title == "Restore previous menu").Picker!;
        var view = picker.Show(picker.Selected);
        Assert.Equal((there, there ? string.Empty : "Loadout Bay could no longer be started: this version starts it from +OPL, and it isn't there any more."), (view.CanConfirm, view.ChoiceNote));
        Assert.Equal(there ? old : changed, Menu(ps2));
        if (there)
        {
            Assert.Equal((StatusKind.Ok, "Start them from +OPL2"), (setup.ShownStatus.Kind, Assert.Single(menu.StartsLeft).Button));
        }
    });

    // The list from before, without a Connect in this run: Artwork says so in the words of Installed Games, and what found no room there has the way to a
    // bigger partition all the same, by what the PS2 said as they were sent.
    [Fact]
    public Task FromArtworkWithTheSavedList() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        SavedInstalledGames saved;
        using (var first = new TestApp(before => Ps2Tests.At(before, host)))
        {
            await Ps2Tests.Connect(first);
            saved = first.SavedList.Load()!;
        }

        using var app = new TestApp(before =>
        {
            Ps2Tests.At(before, host);
            before.SavedList.Replace(saved.Games, saved.SavedAt, saved.Ps2);
        })
        { Answer = OnlyBigger(() => null) };
        OwnPicturePageTests.Cached(app);
        app.Main.Start(reconnect: false);
        await QuietAsync(app);
        var (page, games) = (app.Main.Artwork, app.Main.Installed);
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == page);
        await QuietAsync(app);

        var from = "Showing the list from the last Connect, " + saved.SavedAt.ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture) + ".";
        Assert.StartsWith(from, games.Status.Detail, StringComparison.Ordinal);
        Assert.EndsWith(" · SAVED LIST", page.Summary, StringComparison.Ordinal);
        Assert.EndsWith(from, page.Status.Detail, StringComparison.Ordinal);

        ps2.FileWriteStatus = BayWire.StatusNoSpace;
        page.SendCommand.Execute(null);
        await Ui.Until(() => page.IsIdle && page.Status.Kind == StatusKind.Warn);
        await QuietAsync(app);
        Assert.EndsWith(" · SAVED LIST", games.Summary, StringComparison.Ordinal);
        Assert.StartsWith("OPL's partition is full, so ", page.Status.Detail, StringComparison.Ordinal);
        Assert.Equal(Bigger, page.Status.Link);
        await FollowAsync(app, page.Status);
        Assert.Contains("room for the", app.Questions.Last(question => question.Title == BiggerTitle).Picker!.Show(0).Note, StringComparison.Ordinal);

        // Read by a Connect, it is a list of now.
        app.Main.SelectedPage = app.Main.Pages[0];
        await Ps2Tests.Connect(app);
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == page);
        await QuietAsync(app);
        Assert.DoesNotContain("SAVED LIST", page.Summary, StringComparison.Ordinal);
        Assert.DoesNotContain("from the last Connect", page.Status.Detail, StringComparison.Ordinal);
    });
}
