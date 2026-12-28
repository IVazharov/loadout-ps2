namespace Loadout.App;

/// <summary>
/// What stands around PS2 Setup's tabs: the status panel, which Memory cards and Files show only with something of their own to say. And the rows of
/// Settings that say something only when there is news.
/// </summary>
public sealed class SetupFrameTests
{
    // "The PS2 starts with …" says nothing of saves or files and takes 76 pixels from their lists. The first news brings the panel, which then stays,
    // so the list moves once at most, until the tab is opened anew.
    [Fact]
    public Task MemoryCardsAndFilesLeaveOutHowThePs2Starts() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var (main, setup) = (app.Main, app.Main.Setup);
        var told = 0;
        setup.PropertyChanged += (_, e) => told += e.PropertyName == nameof(SetupViewModel.ShowsStatus) ? 1 : 0;

        // Not connected: every tab says so, once, in the status.
        main.SelectedPage = main.Pages[5];
        foreach (var tab in Enumerable.Range(0, 4))
        {
            setup.Tab = tab;
            Assert.Equal((true, "Not connected", string.Empty), (setup.ShowsStatus, setup.ShownStatus.Headline, setup.ShownStatus.Link));
        }

        // The first read is news on Files, and the panel stays with the read's own line until the tab is opened anew.
        setup.ConnectCommand.Execute(null);
        Assert.True(setup.ShowsStatus);
        await Ui.Until(() => setup.HasRead && setup.IsIdle && main.BayTurn.Holder is null);
        var starts = setup.ShownStatus;
        Assert.Equal("Loadout doesn't know how this PS2 starts", starts.Headline);
        Assert.True(setup.ShowsStatus);
        foreach (var (tab, shows) in new[] { (2, false), (3, false), (1, true), (0, true), (3, false) })
        {
            told = 0;
            setup.Tab = tab;
            Assert.Equal((shows, starts), (setup.ShowsStatus, setup.ShownStatus));
            Assert.True(told > 0);
        }

        // Another page and back is opening it anew too; news of its own brings the panel at once, and it stays when that news goes.
        setup.Tab = 2;
        await Ui.Until(() => setup.IsIdle && main.BayTurn.Holder is null);
        setup.ShowCardNews(PageStatus.Ok("Backed up 2 saves"));
        Assert.Equal((true, "Backed up 2 saves"), (setup.ShowsStatus, setup.ShownStatus.Headline));
        setup.ConnectCommand.Execute(null);
        await Ui.Until(() => setup.IsIdle && setup.ShownStatus.Equals(starts) && main.BayTurn.Holder is null);
        Assert.True(setup.ShowsStatus);
        main.SelectedPage = main.Pages[0];
        main.SelectedPage = main.Pages[5];
        await Ui.Until(() => setup.IsIdle && main.BayTurn.Holder is null);
        Assert.Equal((false, starts), (setup.ShowsStatus, setup.ShownStatus));
        setup.Tab = 0;
        Assert.True(setup.ShowsStatus);
    });

    // News that waited for the tab shows as it opens.
    [Fact]
    public Task NewsThatCameMeanwhileShowsAsTheTabOpens() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var (main, setup) = (app.Main, app.Main.Setup);
        main.SelectedPage = main.Pages[5];
        setup.ConnectCommand.Execute(null);
        await Ui.Until(() => setup.HasRead && setup.IsIdle && main.BayTurn.Holder is null);
        setup.ShowCardNews(PageStatus.Warn("A card wasn't put back"));
        setup.Tab = 2;
        Assert.Equal((true, "A card wasn't put back"), (setup.ShowsStatus, setup.ShownStatus.Headline));
    });

    // Settings' three folders stand under one line that says what they are: a row has a line of its own only for news.
    [Fact]
    public Task TheFoldersInSettingsSayMoreOnlyWithNews() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var settings = app.Main.Settings;
        Assert.Equal((false, false, string.Empty, string.Empty), (settings.HasSavesFolderNote, settings.HasFilesFolderNote, settings.SavesFolderNote, settings.FilesFolderNote));
        Assert.Equal((true, "Loadout copies what it deletes or replaces on the PS2 here first. It never deletes these copies itself."), (settings.CanChangeFilesFolder, settings.FilesFolderTip));

        Private.Call(settings, "SetMovingSaves", true);
        Assert.Equal((true, "Moving the saves backups to the new folder… 0%"), (settings.HasSavesFolderNote, settings.SavesFolderNote));
        Private.Call(settings, "SetMovingSaves", false);
        Assert.False(settings.HasSavesFolderNote);

        // Older copies that stay behind are news.
        var old = settings.FilesFolder;
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(old).FullName, "a.txt"), "x");
        var told = new List<string?>();
        settings.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        settings.PickFolder = (_, _) => app.Made("Elsewhere");
        settings.ChangeFilesFolderCommand.Execute(null);
        Assert.StartsWith("Older copies stay in ", settings.FilesFolderNote, StringComparison.Ordinal);
        Assert.True(settings.HasFilesFolderNote);
        Assert.Contains(nameof(settings.HasFilesFolderNote), told);

        settings.FilesFolderIsUsed = () => true;
        Assert.Equal((false, "Loadout is working with the PS2. Wait until that is done."), (settings.CanChangeFilesFolder, settings.FilesFolderTip));
    });
}
