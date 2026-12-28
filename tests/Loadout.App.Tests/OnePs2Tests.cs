using System.Globalization;
using System.Text.RegularExpressions;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.App;

/// <summary>
/// With one PS2 nothing is new: what Loadout says and sends to it, step by step, is what it said and sent before it knew several
/// (0.12.0-dev.370, on which this list was made).
/// </summary>
public sealed class OnePs2Tests
{
    [Fact]
    public Task AListAnOlderLoadoutSavedSinceIsShown() => Ui.Run(async () =>
    {
        _ = Ps2Tests.Ps2(out var host);
        SavedInstalledGames? saved;
        KnownPs2 known;
        using (var first = new TestApp(before => Ps2Tests.At(before, host)))
        {
            await Ps2Tests.Connect(first);
            saved = first.SavedList.Load();
            known = Assert.Single(first.Main.Ps2s.Listed);
        }

        // It keeps no word of whose list it is.
        Assert.NotNull(saved);
        using var app = new TestApp(before =>
        {
            before.SavedList.Replace(saved.Games, saved.SavedAt);
            before.SaveStore.Seen(known.Key, known.Host, known.LastConnected);
            before.SettingsStore.Save(before.SettingsStore.Load() with { Ps2Host = known.Host, Ps2Key = known.Key });
        });
        Assert.Equal(known.Key, app.Main.Ps2s.PickedKey);
        Assert.NotEmpty(saved.Games);
        Assert.Equal(saved.Games.Count, app.Main.Installed.Games.Count);
    });

    [Fact]
    public Task ItSaysAndSendsWhatItDid() => Ui.Run(async () =>
    {
        var ps2 = Ps2Tests.Ps2(out var host);
        Ps2Tests.PutApp(ps2, "SNES", "SNESticle");
        ps2.PathFiles["hdd0:+OPL/conf_opl.cfg"] = "remember_last=0\r\n"u8.ToArray();
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Confirm = _ => false };
        var main = app.Main;
        var said = new List<string>();
        var (sent, asked) = (0, 0);
        async Task Step(string step, Action does)
        {
            does();
            for (var i = 0; i < 3; i++)
            {
                await Ui.Idle();
                await Ui.Until(() => main.Installed.CanConnect && !main.Installed.IsConnectRunning && main.Setup.IsIdle && main.Apps.IsIdle && main.BayTurn.Holder is null && main.UpdateWaits() is null);
            }

            var commands = ps2.Commands.Skip(sent).ToList();
            sent = ps2.Commands.Count;
            var status = main.SelectedPage.Content switch
            {
                InstalledGamesViewModel page => page.Status,
                InstallViewModel page => page.Status,
                ArtworkViewModel page => page.Status,
                AppsViewModel page => page.Status,
                SetupViewModel page => page.ShownStatus,
                _ => null,
            };
            said.Add(step + ": " + status?.Kind + ", " + status?.Headline + " | " + status?.Detail);
            said.Add("  GAMES ON " + main.Target.Selected.Label + " | " + main.Target.Selected.Detail + "; the list " + string.Join(", ", main.Target.Choices.Select(choice => choice.Label)) + "; Settings " + main.Settings.Host + " | " + main.Settings.ConnectAtStartNote);

            // How often each command, not in which order: what a tab reads in the background goes beside the page's own.
            said.Add("  sent " + string.Join(", ", commands.GroupBy(command => command).OrderBy(each => each.Key).Select(each => string.Create(CultureInfo.InvariantCulture, $"{each.Key} x {each.Count()}"))));
            foreach (var question in app.Questions.Skip(asked))
            {
                said.Add("  asked " + question.Title + " | " + question.Body);
            }

            asked = app.Questions.Count;
        }

        await Step("As it starts", () => { });
        await Step("Connect", () => main.Installed.ConnectCommand.Execute(null));
        await Step("Apps", () => main.SelectedPage = main.Pages[4]);
        await Step("PS2 Setup", () => main.SelectedPage = main.Pages[5]);
        await Step("Start-up menu", () => main.Setup.ShowsMenuTab = true);
        await Step("Memory cards", () => main.Setup.ShowsCardsTab = true);
        await Step("Files", () => main.Setup.ShowsFilesTab = true);
        await Step("Connect again there", () => main.Setup.ConnectCommand.Execute(null));
        await Step("Artwork", () => main.SelectedPage = main.Pages[3]);
        await Step("Install", () => main.SelectedPage = main.Pages[1]);
        await Step("Apps again", () =>
        {
            main.SelectedPage = main.Pages[4];
            main.Apps.RefreshCommand.Execute(null);
        });
        await Step("Installed Games again", () =>
        {
            main.SelectedPage = main.Pages[0];
            main.Installed.ConnectCommand.Execute(null);
        });
        ps2.Dispose();
        await Step("Connect with the PS2 off", () => main.Installed.ConnectCommand.Execute(null));
        await Step("Apps with the PS2 off", () =>
        {
            main.SelectedPage = main.Pages[4];
            main.Apps.RefreshCommand.Execute(null);
        });
        await Step("PS2 Setup with the PS2 off", () =>
        {
            main.SelectedPage = main.Pages[5];
            main.Setup.ConnectCommand.Execute(null);
        });

        var all = string.Join("\n", said).Replace(host, "HOST", StringComparison.Ordinal).Replace(ProductInfo.Version, "VERSION", StringComparison.Ordinal);
        all = Regex.Replace(all, @"at \d\d:\d\d", "at TIME");
        Assert.Equal(Before.ReplaceLineEndings("\n"), all);
    });

    private const string Before = """
        As it starts: Idle, Not connected | Start Loadout Bay on the PS2, then Connect.
          GAMES ON PS2 at HOST | Its hard disk, through Loadout Bay over the network; the list PS2 at HOST; Settings HOST | Only to the address above. If the PS2 is off, Loadout shows the games it listed last.
          sent 
        Connect: Ok, Connected to the PS2 | Loadout Bay VERSION
          GAMES ON PS2 at HOST | Its hard disk, through Loadout Bay over the network; the list PS2 at HOST; Settings HOST | Only to the address above. If the PS2 is off, Loadout shows the games it listed last.
          sent 1 x 5, 2 x 1, 3 x 1, 13 x 7, 27 x 5, 28 x 10, 29 x 6, 30 x 4, 37 x 2
          asked Back up this PS2's saves at each Connect? | Loadout copies new and changed saves from this PS2 to this PC each time it connects. It only reads the PS2. The first time can take a few minutes. Settings can change this later.
        Apps: Ok, Connected to the PS2 | Loadout Bay VERSION
          GAMES ON PS2 at HOST | Its hard disk, through Loadout Bay over the network; the list PS2 at HOST; Settings HOST | Only to the address above. If the PS2 is off, Loadout shows the games it listed last.
          sent 1 x 2, 27 x 2, 28 x 2, 30 x 2
        PS2 Setup: Idle, Loadout doesn't know how this PS2 starts | Loadout Bay VERSION · OPL reads its settings from the hard disk
          GAMES ON PS2 at HOST | Its hard disk, through Loadout Bay over the network; the list PS2 at HOST; Settings HOST | Only to the address above. If the PS2 is off, Loadout shows the games it listed last.
          sent 1 x 3, 27 x 4, 28 x 10, 29 x 6, 30 x 3, 36 x 1, 37 x 2
        Start-up menu: Idle, Loadout doesn't know how this PS2 starts | Loadout Bay VERSION · OPL reads its settings from the hard disk
          GAMES ON PS2 at HOST | Its hard disk, through Loadout Bay over the network; the list PS2 at HOST; Settings HOST | Only to the address above. If the PS2 is off, Loadout shows the games it listed last.
          sent 
        Memory cards: Idle, Loadout doesn't know how this PS2 starts | Loadout Bay VERSION · OPL reads its settings from the hard disk
          GAMES ON PS2 at HOST | Its hard disk, through Loadout Bay over the network; the list PS2 at HOST; Settings HOST | Only to the address above. If the PS2 is off, Loadout shows the games it listed last.
          sent 
        Files: Idle, Loadout doesn't know how this PS2 starts | Loadout Bay VERSION · OPL reads its settings from the hard disk
          GAMES ON PS2 at HOST | Its hard disk, through Loadout Bay over the network; the list PS2 at HOST; Settings HOST | Only to the address above. If the PS2 is off, Loadout shows the games it listed last.
          sent 1 x 3, 2 x 1, 27 x 3, 37 x 1, 40 x 1, 42 x 7, 43 x 1
        Connect again there: Idle, Loadout doesn't know how this PS2 starts | Loadout Bay VERSION · OPL reads its settings from the hard disk
          GAMES ON PS2 at HOST | Its hard disk, through Loadout Bay over the network; the list PS2 at HOST; Settings HOST | Only to the address above. If the PS2 is off, Loadout shows the games it listed last.
          sent 1 x 6, 2 x 1, 27 x 7, 28 x 10, 29 x 6, 30 x 3, 36 x 1, 37 x 3, 40 x 1, 42 x 7, 43 x 1
        Artwork: Idle, 2 games weren't looked for yet | Download artwork looks for them.
          GAMES ON PS2 at HOST | Its hard disk, through Loadout Bay over the network; the list PS2 at HOST; Settings HOST | Only to the address above. If the PS2 is off, Loadout shows the games it listed last.
          sent 
        Install: Idle, Nothing to install yet | 
          GAMES ON PS2 at HOST | Its hard disk, through Loadout Bay over the network; the list PS2 at HOST; Settings HOST | Only to the address above. If the PS2 is off, Loadout shows the games it listed last.
          sent 
        Apps again: Ok, Connected to the PS2 | Loadout Bay VERSION
          GAMES ON PS2 at HOST | Its hard disk, through Loadout Bay over the network; the list PS2 at HOST; Settings HOST | Only to the address above. If the PS2 is off, Loadout shows the games it listed last.
          sent 1 x 2, 27 x 2, 28 x 2, 30 x 1
        Installed Games again: Ok, Connected to the PS2 | Loadout Bay VERSION
          GAMES ON PS2 at HOST | Its hard disk, through Loadout Bay over the network; the list PS2 at HOST; Settings HOST | Only to the address above. If the PS2 is off, Loadout shows the games it listed last.
          sent 1 x 5, 2 x 1, 3 x 1, 13 x 7, 27 x 5, 28 x 7, 29 x 6, 30 x 2, 37 x 1
        Connect with the PS2 off: Error, Couldn't reach the PS2 | Nothing answered at HOST. Is Loadout Bay's screen on the TV, and does it show this address? The list is from before.
          GAMES ON PS2 at HOST | Its hard disk, through Loadout Bay over the network; the list PS2 at HOST; Settings HOST | Only to the address above. If the PS2 is off, Loadout shows the games it listed last.
          sent 
        Apps with the PS2 off: Error, Couldn't reach the PS2 | Nothing answered at HOST. Is Loadout Bay's screen on the TV, and does it show this address? The list is from before.
          GAMES ON PS2 at HOST | Its hard disk, through Loadout Bay over the network; the list PS2 at HOST; Settings HOST | Only to the address above. If the PS2 is off, Loadout shows the games it listed last.
          sent 
        PS2 Setup with the PS2 off: Error, Couldn't reach the PS2 | Nothing answered at HOST. Is Loadout Bay's screen on the TV, and does it show this address? The page shows what Loadout read at TIME.
          GAMES ON PS2 at HOST | Its hard disk, through Loadout Bay over the network; the list PS2 at HOST; Settings HOST | Only to the address above. If the PS2 is off, Loadout shows the games it listed last.
          sent 
        """;
}
