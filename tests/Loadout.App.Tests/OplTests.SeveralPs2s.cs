using System.Text;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Fakes;
using Loadout.Files;
using Loadout.Persistence;
using Loadout.Setup;

namespace Loadout.App;

/// <summary>
/// OPL's partition where Loadout knows several PS2s: what was read, asked for or begun of one never goes on, or leads back, on the other.
/// </summary>
public sealed partial class OplTests
{
    // Installed Games still has the list from before a change of the partitions, for which it no longer says which one OPL used: another PS2 can be picked
    // then as at any time.
    [Fact]
    public Task AfterAChangeOfThePartitionsTheOtherPs2CanBePicked() => Ui.Run(async () =>
    {
        var living = Moved(out var livingAt, there: false);
        using var bedroom = Moved(out var bedroomAt, there: false);
        using var app = new TestApp(Knows(living, livingAt, bedroom, bedroomAt)) { Answer = Yes };
        await ShowAsync(app, "PS2 Setup");
        app.Main.Setup.DiskTouched(app.Main.Installed.Listed!);
        Assert.Equal((KeyOf(living), null), (app.Main.Installed.Listed!.ConsoleKey, app.Main.Installed.Listed.OplPartition));

        await app.Main.PickPs2Async(KeyOf(bedroom));
        await QuietAsync(app);
        Assert.Equal((KeyOf(bedroom), "+OPL"), (app.Main.Installed.Listed!.ConsoleKey, app.Main.Installed.Listed.OplPartition));
        Assert.Equal(KeyOf(bedroom), app.Main.Setup.Snapshot!.Info.ConsoleKey);

        // Forget goes the same way, to one that is off.
        app.Main.Setup.DiskTouched(app.Main.Installed.Listed!);
        living.Dispose();
        await app.Main.PickPs2Async(KeyOf(living));
        await QuietAsync(app);
        Assert.Null(app.Main.Installed.Listed);
    });

    // "Show its progress" of a change on the other PS2, which tells nothing of itself until it is over. By its address, typed, it is the one meant and every
    // page shows it at the end; at the address of the one picked it is asked about as at any Connect, and nothing of it is shown before.
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public Task TheEndOfAChangeOnTheOtherPs2IsNotShownAsTheOneBefore(bool typed, bool yes) => Ui.Run(async () =>
    {
        using var living = Moved(out var livingAt, there: false);
        using var bedroom = Moved(out var bedroomAt, there: false);
        WithMenu(bedroom);
        bedroom.OplStepsPerStatus = 0;
        var asked = new List<string>();
        using var app = new TestApp(Knows(living, typed ? livingAt : bedroomAt, bedroom, bedroomAt))
        {
            Answer = Yes,
            Confirm = question =>
            {
                asked.Add(question.Title + " | " + question.ConfirmLabel);
                return yes;
            },
        };
        var (games, setup) = (app.Main.Installed, app.Main.Setup);
        if (typed)
        {
            await ShowAsync(app, "PS2 Setup");
        }

        await MoveAsync(bedroom, bedroomAt);
        if (typed)
        {
            app.Main.Settings.Host = bedroomAt;
        }

        app.Main.SelectedPage = app.Main.Pages[0];
        await QuietAsync(app);
        games.ConnectCommand.Execute(null);
        await Ui.Until(() => games.ShownStatus.Headline == "The PS2 is changing OPL's partition");
        await QuietAsync(app);
        Assert.Equal(Watch, games.ShownStatus.Link);
        Assert.Empty(asked);

        app.Main.FollowLink(Watch);
        await Ui.Until(() => bedroom.Commands.Contains(BayWire.CommandOplStatus));
        bedroom.OplStepsPerStatus = 1000;
        await Ui.Until(() => bedroom.OplPartitionName == "+OPL2");
        await QuietAsync(app);

        // Which PS2 each page shows is one PS2, the one the rail names.
        var goes = typed || yes;
        Assert.Equal(typed ? [] : [Ps2Texts.OtherTitle("Bedroom", "Living room") + " | " + Ps2Texts.UseOther("Bedroom")], asked);
        Assert.Equal(goes ? (KeyOf(bedroom), "Bedroom") : (KeyOf(living), "Living room"), (app.Main.Ps2s.PickedKey, app.Main.Ps2s.Name));
        Assert.Equal(goes ? KeyOf(bedroom) : null, setup.Snapshot?.Info.ConsoleKey);
        Assert.Equal(goes ? KeyOf(bedroom) : null, games.Listed?.ConsoleKey);
    });

    // "Loadout Bay wasn't updated" is said on the page it was pressed on too, once that has read the PS2. While that read still waits another PS2 can be picked:
    // nothing of it is said of that one, and PS2 Setup doesn't go on saying that it updates Loadout Bay.
    [Theory]
    [InlineData("Apps")]
    [InlineData("PS2 Setup")]
    public Task AnUpdateOnOnePs2IsNotSaidOfTheOther(string page) => Ui.Run(async () =>
    {
        using var living = Moved(out var livingAt, there: false);
        IsOld(living, "0.12.0-dev.335");
        using var bedroom = Moved(out var bedroomAt, there: false);
        using var app = new TestApp(Knows(living, livingAt, bedroom, bedroomAt)) { BundledBay = FakeLoadoutBay.BayElf(ProductInfo.Version), Answer = _ => null, Confirm = _ => true };
        var (apps, setup) = (app.Main.Apps, app.Main.Setup);
        var content = Content(app, page);
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == content);
        await Ui.Idle();
        (page == "Apps" ? apps.RefreshCommand : setup.ConnectCommand).Execute(null);
        await QuietAsync(app);

        // Before the page reads, Loadout looks whether a save of PS2 Setup was cut short, which takes a while here.
        var menu = living.PathFiles[SetupScenes.FreeHdBootCnf];
        app.SetupCopies.Note(new PendingWrite(
            livingAt, SetupScenes.FreeHdBootCnf, menu.Length, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(menu)), DateTimeOffset.Now));
        using var looked = new ManualResetEventSlim();
        var looks = false;
        living.BeforePathRequest = (_, path) =>
        {
            if (path == SetupScenes.FreeHdBootCnf && !looked.IsSet)
            {
                looks = true;
                looked.Wait(TimeSpan.FromSeconds(20));
            }
        };
        (page == "Apps" ? apps.UpdateBayCommand : setup.UpdateBayCommand).Execute(null);
        await Ui.Until(() => looks && apps.IsIdle && setup.IsIdle);
        Assert.Equal((TooFull, page == "PS2 Setup"), (app.Main.Installed.Status.Headline, setup.ShowsUpdating));

        // From another page, so that this one hears of it only as it is shown again.
        app.Main.SelectedPage = app.Main.Pages[0];
        var pick = app.Main.PickPs2Async(KeyOf(bedroom));
        await Ui.Until(() => app.Main.LeavesPs2);
        looked.Set();
        await pick;
        await QuietAsync(app);
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == content);
        await QuietAsync(app);

        Assert.Equal((KeyOf(bedroom), false), (page == "Apps" ? apps.ListedOn?.ConsoleKey : setup.Snapshot?.Info.ConsoleKey, setup.ShowsUpdating));
        Assert.NotEqual(TooFull, Shown(app, page).Headline);
    });

    // Where one of them has a question or a message of its own about OPL's partition, the other, which is off, doesn't show it as its own; nor is what was
    // asked for on the first, while its page waited to be read, asked on the second, or said to be about another one there.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task WhatWaitsOnOnePs2IsNotOnTheOther(bool bigger) => Ui.Run(async () =>
    {
        var living = Moved(out var livingAt);
        Lose(living);
        using var bedroom = Moved(out var bedroomAt);
        Lose(bedroom);
        using var app = new TestApp(Knows(living, livingAt, bedroom, bedroomAt)) { Answer = _ => null };
        var setup = app.Main.Setup;
        await ShowAsync(app, "PS2 Setup");
        setup.ShowsFilesTab = true;
        await QuietAsync(app);
        Assert.Equal("OPL's setting is lost", setup.Files.BarTitle);

        // The page is to be read again first, once it is shown.
        app.Main.SelectedPage = app.Main.Pages[6];
        await QuietAsync(app);
        setup.OplChanged(app.Main.Installed.Listed!);
        if (bigger)
        {
            setup.Files.ChangeOplSize(new OplTrip(new OplWay(0, app.Main.Installed.Listed), "Installed Games", null));
        }
        else
        {
            setup.Files.ChooseOplPartition(app.Main.Installed.Listed);
        }

        await Ui.Idle();
        Assert.Empty(Asked(app));

        await app.Main.PickPs2Async(KeyOf(bedroom));
        await QuietAsync(app);
        app.Main.SelectedPage = app.Main.Pages[5];
        await Ui.Until(() => setup.Snapshot?.Info.ConsoleKey == KeyOf(bedroom));
        await QuietAsync(app);
        Assert.Empty(Asked(app));
        Assert.DoesNotContain("The message was about the other one", setup.Status.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("another PS2", setup.Status.Headline, StringComparison.OrdinalIgnoreCase);

        // Back to the first, which is off now.
        living.Dispose();
        await app.Main.PickPs2Async(KeyOf(living));
        await QuietAsync(app);
        Assert.Equal((false, string.Empty), (setup.Files.HasBar, setup.Files.BarTitle));
    });

    // The message is of one PS2 and PS2 Setup shows the other: that is said, and nothing is asked of it.
    [Fact]
    public Task TheChoiceOfOnePs2IsNotAskedOfTheOther() => Ui.Run(async () =>
    {
        using var living = Moved(out var livingAt);
        using var bedroom = Moved(out var bedroomAt);
        Lose(bedroom);
        using var app = new TestApp(Knows(living, livingAt, bedroom, bedroomAt)) { Answer = _ => new QuestionAnswer(1, string.Empty) };
        await ShowAsync(app, "PS2 Setup");
        var livings = ListedPs2.Of(livingAt, app.Main.Setup.Snapshot!.Info);
        await app.Main.PickPs2Async(KeyOf(bedroom));
        await QuietAsync(app);
        Assert.Equal(KeyOf(bedroom), app.Main.Setup.Snapshot!.Info.ConsoleKey);
        app.Main.Setup.ShowsFilesTab = true;
        await QuietAsync(app);

        app.Main.Setup.Files.ChooseOplPartition(livings);
        await QuietAsync(app);
        Assert.Empty(Asked(app));
        Assert.Equal("Bedroom answers at " + bedroomAt + " now, not Living room", app.Main.Setup.Status.Headline);
        Assert.Equal("nothing here", Encoding.ASCII.GetString(bedroom.PathFiles[FakeLoadoutBay.OplSettingPath]));

        // Of its own it is asked.
        app.Main.Setup.Files.ChooseOplPartition(ListedPs2.Of(bedroomAt, app.Main.Setup.Snapshot!.Info));
        await Ui.Until(() => Asked(app).Count > 0);
        await QuietAsync(app);
        Assert.Equal("Which partition has OPL's files?", Assert.Single(Asked(app)));
    });

    // The way back to Apps goes with the PS2 whose list that was, also where the one picked is off and no Connect tells of it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TheWayBackGoesWithItsPs2(bool forgets) => Ui.Run(async () =>
    {
        using var living = Moved(out var livingAt, there: false);
        WithMenu(living);
        IsFull(living);
        var bedroom = Moved(out var bedroomAt, there: false);
        using var app = new TestApp(Knows(living, livingAt, bedroom, bedroomAt)) { Answer = OnlyBigger(() => new QuestionAnswer(0, string.Empty)), Confirm = _ => true };
        var setup = app.Main.Setup;
        await ShowAsync(app, "Apps");
        await FollowAsync(app, app.Main.Apps.ShownStatus);
        Assert.Equal("Back to Apps", setup.ShownStatus.Link);

        bedroom.Dispose();
        if (forgets)
        {
            await app.Main.Ps2s.ForgetAsync(KeyOf(living));
        }
        else
        {
            await app.Main.PickPs2Async(KeyOf(bedroom));
        }

        await QuietAsync(app);
        Assert.Equal(KeyOf(bedroom), app.Main.Ps2s.PickedKey);
        Assert.DoesNotContain("Back to", setup.ShownStatus.Link + setup.ShownStatus.SecondLink, StringComparison.Ordinal);
        Assert.Null(Private.Get(setup.Files, "_trip"));
    });

    // The way to a bigger partition, followed in the moment before Loadout has left the PS2 its message is about: nothing begins there, nothing is asked, and
    // it doesn't wait for the other one either.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NoWayToABiggerPartitionBeginsOnceAnotherIsPicked(bool startsBay) => Ui.Run(async () =>
    {
        using var living = Moved(out var livingAt, there: false);
        WithMenu(living);
        IsFull(living);
        using var bedroom = Moved(out var bedroomAt, there: false);
        WithMenu(bedroom);
        IsFull(bedroom);
        using var app = new TestApp(Knows(living, livingAt, bedroom, bedroomAt)) { Answer = Yes, Confirm = _ => true };
        await ShowAsync(app, "PS2 Setup");
        await ShowAsync(app, "Apps");
        var way = app.Main.Apps.ShownStatus.Opl! with { StartsBay = startsBay };
        living.Commands.Clear();

        var held = await app.Main.BayTurn.TakeAsync(BayUse.InstalledGames, CancellationToken.None);
        var pick = app.Main.PickPs2Async(KeyOf(bedroom));
        await Ui.Until(() => app.Main.LeavesPs2);
        app.Main.ChangeOplSize(way);
        await Ui.Idle();
        Assert.Equal((false, KeyOf(living)), (app.Main.Setup.Files.JobRuns, app.Main.Ps2s.PickedKey));
        held.Dispose();
        await pick;
        await QuietAsync(app);
        await Ui.Until(() => app.Main.Setup.Snapshot?.Info.ConsoleKey == KeyOf(bedroom));
        await QuietAsync(app);

        Assert.Empty(Asked(app));
        Assert.Equal(("+OPL", "+OPL"), (living.OplPartitionName, bedroom.OplPartitionName));
        Assert.DoesNotContain(living.Commands, command => !TwoPs2s.Reads.Contains(command));
        Assert.DoesNotContain("Back to", app.Main.Setup.ShownStatus.Link + app.Main.Setup.ShownStatus.SecondLink, StringComparison.Ordinal);
    });

    // Living room changes its partition, and Bedroom is picked: until Loadout is there each page says where it goes, not to press Connect once Living room is done.
    // Where Loadout stays after all, or Bedroom is at the same work, that is said again.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task OnTheWayFromAPs2ThatChangesItsPartitionNoPageSaysToConnect(bool stays) => Ui.Run(async () =>
    {
        using var living = Moved(out var livingAt, there: false);
        using var bedroom = Moved(out var bedroomAt, there: false);
        foreach (var ps2 in new[] { living, bedroom })
        {
            WithMenu(ps2);
            ps2.OplStepsPerStatus = 0;
        }

        using var app = new TestApp(Knows(living, livingAt, bedroom, bedroomAt));
        var (games, apps, setup) = (app.Main.Installed, app.Main.Apps, app.Main.Setup);
        await MoveAsync(living, livingAt);
        await MoveAsync(bedroom, bedroomAt);
        async Task ConnectAsync(string page)
        {
            var content = Content(app, page);
            app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == content);
            await QuietAsync(app);
            (page switch { "Installed Games" => games.ConnectCommand, "Apps" => apps.RefreshCommand, _ => setup.ConnectCommand }).Execute(null);
            await Ui.Until(() => Status(app, content).Headline == FilesTexts.OplChangesNow.Headline);
            await QuietAsync(app);
        }

        await ConnectAsync("Installed Games");
        await ConnectAsync("Apps");
        await ConnectAsync("PS2 Setup");
        setup.MemoryCards.SelectedRow = setup.MemoryCards.Rows.OfType<CardItem>().Single(card => card.Kind == CardItemKind.ThePs2);
        string[] Says() =>
        [
            games.EmptyHeadline + ". " + games.EmptyDetail, apps.EmptyHeadline + ". " + apps.EmptyDetail, setup.EmptyHeadline + ". " + setup.EmptyDetail,
            setup.Files.CardTitle + ". " + setup.Files.CardDetail, setup.MemoryCards.EmptyState.Title + ". " + setup.MemoryCards.EmptyState.Detail,
        ];
        int Buttons() => new[] { games.ShowsConnectButtons, apps.ShowsConnectButtons, apps.ShowsUpdateButton, setup.ShowsConnectButtons, setup.ShowsUpdateButton, games.ConnectIsPrimary, apps.ConnectIsPrimary, setup.ConnectIsPrimary }
            .Count(on => on) + setup.Files.CardButtons.Count;
        var changes = FilesTexts.OplChangesNow.Headline + ". Connect once it's done to see its ";
        string[] changing = [changes + "games.", changes + "apps.", .. Enumerable.Repeat(changes + "settings, memory cards and files.", 3)];
        Assert.Equal(changing, Says());

        var turn = await app.Main.BayTurn.TakeAsync(BayUse.CardJob, CancellationToken.None);
        var pick = app.Main.PickPs2Async(KeyOf(bedroom));
        await Ui.Until(() => app.Main.Going is not null);
        await Ui.Idle();
        Assert.Equal(Enumerable.Repeat("Going to Bedroom…. " + Ps2Texts.GoesToAnother.Detail, 5), Says());
        Assert.Equal(0, Buttons());

        if (stays)
        {
            app.AskText = _ =>
            {
                turn.Dispose();
                Ui.BehindAQuestion(() => !app.Main.IsPicking);
                return null;
            };
            app.Main.Ps2s.Rename(KeyOf(bedroom));
        }

        turn.Dispose();
        await pick;
        await QuietAsync(app);
        Assert.Equal((stays ? KeyOf(living) : KeyOf(bedroom), null), (app.Main.Ps2s.PickedKey, app.Main.Going));
        if (!stays)
        {
            Assert.Equal(changing[0], Says()[0]);
            await ConnectAsync("Apps");
            await ConnectAsync("PS2 Setup");
        }

        Assert.Equal(changing, Says());
        Assert.Equal(0, Buttons());
    });

    // "Make OPL's partition bigger…" on a PS2 whose old Loadout Bay doesn't tell which one it is: this Loadout's own is started from memory first, and tells
    // it. The name of one that Loadout hasn't met is asked then, and the size after it, once, as for one it has met: also where that Connect still looks whether
    // Loadout Bay, which tells no file it was started from, is on the hard disk.
    [Theory]
    [InlineData("not met", 1)]
    [InlineData("another was picked", 0)]
    [InlineData("picked", 0)]
    public Task TheSizeIsAskedAfterTheNameOfAPs2NotMet(string which, int names) => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        using var other = Moved(out var otherAt, there: false);
        IsOld(ps2);
        ps2.StartedBy(BayStart.Launcher);
        using var app = new TestApp(before =>
        {
            Ps2Tests.At(before, host);
            Assert.True(before.SaveStore.AddPs2(KeyOf(other), which == "another was picked" ? host : otherAt, "Bedroom", DateTimeOffset.UtcNow.AddDays(-3)));
            before.SaveStore.SetAnswer(KeyOf(other), false);
            if (which != "not met")
            {
                Assert.True(before.SaveStore.AddPs2(KeyOf(ps2), which == "picked" ? host : otherAt, "Living room", DateTimeOffset.UtcNow.AddDays(-2)));
                before.SettingsStore.Save(before.SettingsStore.Load() with { Ps2Key = which == "picked" ? KeyOf(ps2) : KeyOf(other) });
            }
        })
        { Answer = OnlyBigger(() => null), AskText = TestApp.AddsIt, Confirm = _ => true, BundledBay = FakeLoadoutBay.BayElf(ProductInfo.Version) };
        var (games, setup) = (app.Main.Installed, app.Main.Setup);
        games.ConnectCommand.Execute(null);
        await Ui.Until(() => games.CanConnect && games.Status.Kind is not (StatusKind.Busy or StatusKind.Idle));
        await QuietAsync(app);
        Assert.Equal(("Loadout Bay wasn't updated", Bigger), (games.ShownStatus.Headline, games.ShownStatus.Link));

        app.Questions.Clear();
        app.Main.Follow(games.ShownStatus);
        await Ui.Until(() => app.Main.Ps2s.PickedKey == KeyOf(ps2) && games.IsConnected && setup.HasRead);
        await QuietAsync(app);
        var asked = app.Questions.Select(question => question.Title).ToList();
        Assert.Equal((names, 1), (asked.Count(title => title == Ps2Texts.AddTitle), asked.Count(title => title == BiggerTitle)));
        Assert.True(asked.IndexOf(BiggerTitle) > asked.IndexOf(Ps2Texts.AddTitle), string.Join(" | ", asked));
        Assert.Equal((games, 1), (Page(app), ps2.StartedElfs.Count));
        Assert.Empty(other.StartedElfs);
    });

    // Update Loadout Bay pressed for such a PS2 on Apps or PS2 Setup: the page is read after the name.
    [Theory]
    [InlineData("Apps")]
    [InlineData("PS2 Setup")]
    public Task ThePageIsReadAfterTheNameOfAPs2JustUpdated(string page) => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        using var other = Moved(out var otherAt, there: false);
        IsOld(ps2);
        IsFull(ps2, 60_000_000);
        ps2.StartedBy(BayStart.Launcher);
        using var app = new TestApp(before =>
        {
            Ps2Tests.At(before, host);
            Assert.True(before.SaveStore.AddPs2(KeyOf(other), otherAt, "Bedroom", DateTimeOffset.UtcNow.AddDays(-3)));
            before.SaveStore.SetAnswer(KeyOf(other), false);
        })
        { AskText = TestApp.AddsIt, Confirm = _ => true, BundledBay = FakeLoadoutBay.BayElf(ProductInfo.Version) };
        var (apps, setup) = (app.Main.Apps, app.Main.Setup);
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == Content(app, page));
        await Ui.Idle();
        (page == "Apps" ? apps.RefreshCommand : setup.ConnectCommand).Execute(null);
        await QuietAsync(app);
        Assert.True(page == "Apps" ? apps.NeedsNewerBay : setup.NeedsNewerBay);

        app.Questions.Clear();
        (page == "Apps" ? apps.UpdateBayCommand : setup.UpdateBayCommand).Execute(null);
        await Ui.Until(() => app.Main.Ps2s.PickedKey == KeyOf(ps2) && app.Main.Installed.IsConnected);
        await Ui.Until(() => page == "Apps" ? apps.ShowsList : setup.HasRead);
        await QuietAsync(app);
        Assert.Single(app.Questions, question => question.Title == Ps2Texts.AddTitle);
        Assert.Equal(ProductInfo.Version, ps2.Version);
        Assert.Empty(other.StartedElfs);
    });

    // Loadout has met both, and asked each about the automatic backup of its saves: Living room is the one picked.
    private static Action<TestApp> Knows(FakeLoadoutBay living, string livingAt, FakeLoadoutBay bedroom, string bedroomAt) => app =>
    {
        Ps2Tests.At(app, livingAt);
        Assert.True(app.SaveStore.AddPs2(KeyOf(living), livingAt, "Living room", DateTimeOffset.UtcNow.AddDays(-2)));
        Assert.True(app.SaveStore.AddPs2(KeyOf(bedroom), bedroomAt, "Bedroom", DateTimeOffset.UtcNow.AddDays(-3)));
        app.SaveStore.SetAnswer(KeyOf(living), false);
        app.SaveStore.SetAnswer(KeyOf(bedroom), false);
        app.SettingsStore.Save(app.SettingsStore.Load() with { Ps2Key = KeyOf(living) });
    };

    private static string KeyOf(FakeLoadoutBay ps2) => BayConsoleInfo.Parse(ps2.ConsoleInfo).ConsoleKey!;
}
