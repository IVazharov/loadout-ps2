using Loadout.Cards;

namespace Loadout.App;

/// <summary>What stands beside Install: Back up discs, opened by From a disc…, and the pages that wait while a game installs on the PS2.</summary>
public sealed class InstallNeighboursTests
{
    // Its tick is for that visit: a plain backup later installs nothing nobody asked for. What the person ticked, before it or in it, stays theirs.
    [Fact]
    public Task FromADiscTicksAlsoInstallForThatVisit() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var (main, backup) = (app.Main, app.Main.Backup);
        var asked = 0;
        main.FromADisc += (_, _) => asked++;

        void Visit(Action? there = null)
        {
            main.SelectedPage = main.Pages[1];
            main.FromADiscCommand.Execute(null);
            Assert.Same(backup, main.SelectedPage.Content);
            Assert.True(backup.AlsoInstall);
            there?.Invoke();
            main.SelectedPage = main.Pages[0];
        }

        Visit();
        Assert.Equal((false, 1), (backup.AlsoInstall, asked));
        Visit(() => backup.AlsoInstall = false);
        Assert.False(backup.AlsoInstall);
        Visit(() =>
        {
            backup.AlsoInstall = false;
            backup.AlsoInstall = true;
        });
        Assert.True(backup.AlsoInstall);

        // Ticked before it.
        Visit();
        Assert.Equal((true, 4), (backup.AlsoInstall, asked));
    });

    // Loadout Bay serves one connection at a time, so during an install PS2 Setup and Apps can read nothing. They say that, not that the PS2 isn't
    // connected, with nothing to press, and read once it is done.
    [Fact]
    public Task WhileAGameInstallsTheOtherPagesSayThatTheyWait() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var (main, setup, apps) = (app.Main, app.Main.Setup, app.Main.Apps);
        await Ps2Tests.Queue(app, "SLUS_200.05");
        main.SelectedPage = main.Pages[4];
        main.SelectedPage = main.Pages[5];
        Assert.Equal(("Not connected", true, true), (setup.Status.Headline, setup.CanConnect, setup.ShowsConnectButtons));
        Assert.Equal(("Not connected", true, true), (apps.Status.Headline, apps.CanConnect, apps.ShowsConnectButtons));
        setup.ShowsCardsTab = true;
        var cards = setup.MemoryCards;
        cards.SelectedRow = cards.Rows.OfType<CardItem>().Single(card => card.Kind == CardItemKind.ThePs2);
        Assert.Equal((CardEmptyKind.NotConnected, true), (cards.EmptyState.Kind, cards.EmptyState.ShowsConnect));
        setup.Tab = 0;
        using (var hold = new Ps2Tests.BayHold(ps2))
        {
            main.Install.InstallCommand.Execute(null);
            await Ui.Until(() => hold.IsHeld);
            await Ui.Idle();
            Assert.Equal(("The PS2 is installing a game", "Its settings, memory cards and files can be shown once it's done."), (setup.EmptyHeadline, setup.EmptyDetail));
            Assert.Equal((false, false, false), (setup.CanConnect, setup.ShowsConnectButtons, setup.ShowsUpdateButton));
            Assert.Equal((StatusKind.Idle, "Waiting for the install"), (setup.Status.Kind, setup.Status.Headline));
            Assert.StartsWith("Loadout Bay is installing a game. ", setup.ConnectTip, StringComparison.Ordinal);
            Assert.Equal((CardEmptyKind.Installing, "The PS2 is installing a game", false), (cards.EmptyState.Kind, cards.EmptyState.Title, cards.EmptyState.ShowsConnect));
            Assert.Equal("Installing a game", cards.Rows.OfType<CardItem>().Single(card => card.Kind == CardItemKind.ThePs2).Detail);

            main.SelectedPage = main.Pages[4];
            Assert.Equal(("The PS2 is installing a game", "Its apps can be shown once it's done."), (apps.EmptyHeadline, apps.EmptyDetail));
            Assert.Equal((false, false, "Waiting for the install"), (apps.CanConnect, apps.ShowsConnectButtons, apps.Status.Headline));

            // F5 all the same: it says why, and the line goes with the install.
            main.SelectedPage = main.Pages[5];
            setup.ConnectCommand.Execute(null);
            await Ui.Until(() => setup.Status.Kind == StatusKind.Warn);
            Assert.Equal("Loadout Bay is installing a game", setup.Status.Headline);
        }

        await Ui.Until(() => !main.Install.IsInstalling && setup.Snapshot is not null && setup.IsIdle && main.BayTurn.Holder is null);
        Assert.Equal((true, false), (setup.CanConnect, setup.ShowsEmpty));
        main.SelectedPage = main.Pages[4];
        await Ui.Until(() => apps.IsIdle && apps.ShowsList);
        Assert.True(apps.CanConnect);
    });

    // Copy to… with only other games' cards: the dialog's picker says that a card is to be chosen.
    [Fact]
    public void ThePickersPlaceholderReachesTheDialog()
    {
        var question = CardQuestions.ToQuestion(new CardQuestion("Copy?", string.Empty, CardQuestionKind.Question, Destructive: false, CancelIsDefault: false, "_Copy", "Cancel")
        {
            Picker = new CardPicker("To", ["A", "B"], [true, true], -1) { Placeholder = CardTexts.ChooseCard },
        });
        Assert.Equal((-1, "Choose a card"), (question.Picker!.Selected, question.Picker.Placeholder));
    }
}
