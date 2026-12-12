namespace Loadout.Setup;

/// <summary>
/// PS2 Setup's lines while Loadout Bay is busy (P8, P9; Tester H's H5): which one stands for what keeps Loadout Bay busy, and
/// what the status does once that changes, so "Loadout Bay is installing a game" never outlasts the install.
/// </summary>
public sealed class SetupBusyTests
{
    [Fact]
    public void AGameInstallingComesFirstThenInstalledGamesThenTheAppsPage()
    {
        Assert.Equal(BayBusy.None, SetupBusy.Of(installing: false, reading: false, appsBusy: false));
        Assert.Equal(BayBusy.Installing, SetupBusy.Of(installing: true, reading: true, appsBusy: true));
        Assert.Equal(BayBusy.InstalledGamesReads, SetupBusy.Of(installing: false, reading: true, appsBusy: true));
        Assert.Equal(BayBusy.AppsPage, SetupBusy.Of(installing: false, reading: false, appsBusy: true));
    }

    [Fact]
    public void EachBusyLineHasTheWordsOfItsState()
    {
        Assert.Equal(("Loadout Bay is installing a game", "The PS2's setup and its memory cards can change once it's done."), SetupBusy.Words(BayBusy.Installing));
        Assert.Equal(("Loadout Bay is busy", "Installed Games is reading from it. Try again when it's done."), SetupBusy.Words(BayBusy.InstalledGamesReads));
        Assert.Equal(("Loadout Bay is busy", "The Apps page is using it. Try again when it's done."), SetupBusy.Words(BayBusy.AppsPage));
        Assert.Null(SetupBusy.Words(BayBusy.None));
    }

    [Fact]
    public void ABusyLineGoesOnceWhatKeptLoadoutBayBusyEnds()
    {
        // H5: the install ended: the status no longer says Loadout Bay is installing a game.
        Assert.Equal(BusyLine.Clear, SetupBusy.After(BayBusy.Installing, BayBusy.None));
        Assert.Equal(BusyLine.Clear, SetupBusy.After(BayBusy.InstalledGamesReads, BayBusy.None));
        Assert.Equal(BusyLine.Clear, SetupBusy.After(BayBusy.AppsPage, BayBusy.None));

        // Something else keeps it busy now: its own line takes the place.
        Assert.Equal(BusyLine.Replace, SetupBusy.After(BayBusy.Installing, BayBusy.InstalledGamesReads));
        Assert.Equal(BusyLine.Replace, SetupBusy.After(BayBusy.AppsPage, BayBusy.Installing));

        // Still the same: the line stays.
        Assert.Equal(BusyLine.Keep, SetupBusy.After(BayBusy.Installing, BayBusy.Installing));
    }

    [Fact]
    public void TheAppsPagesBusyLinesFollowTheSameRule()
    {
        // Round 3b's Minor 3 (J5): the Apps page waits for a game's install, Installed Games' read and PS2 Setup's card job, in
        // its own words, and its line goes as PS2 Setup's does once that ends.
        Assert.Equal(BayBusy.None, SetupBusy.OfApps(installing: false, reading: false, cardJob: false));
        Assert.Equal(BayBusy.Installing, SetupBusy.OfApps(installing: true, reading: true, cardJob: true));
        Assert.Equal(BayBusy.InstalledGamesReads, SetupBusy.OfApps(installing: false, reading: true, cardJob: true));
        Assert.Equal(BayBusy.CardJob, SetupBusy.OfApps(installing: false, reading: false, cardJob: true));
        Assert.Equal(("Loadout Bay is installing a game", "Apps can change when it's done."), SetupBusy.AppsWords(BayBusy.Installing));
        Assert.Equal(("Loadout Bay is busy", "Installed Games is reading from it. Try again when it's done."), SetupBusy.AppsWords(BayBusy.InstalledGamesReads));
        Assert.Equal(("Loadout Bay is busy", "PS2 Setup is copying saves. Try again when it's done."), SetupBusy.AppsWords(BayBusy.CardJob));
        Assert.Null(SetupBusy.AppsWords(BayBusy.None));
        Assert.Equal(BusyLine.Clear, SetupBusy.After(BayBusy.CardJob, SetupBusy.OfApps(installing: false, reading: false, cardJob: false)));
        Assert.Equal(BusyLine.Replace, SetupBusy.After(BayBusy.Installing, SetupBusy.OfApps(installing: false, reading: false, cardJob: true)));
    }
}
