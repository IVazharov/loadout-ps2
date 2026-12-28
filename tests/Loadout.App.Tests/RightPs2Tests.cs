using System.Security.Cryptography;
using System.Text;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Discs;
using Loadout.Drives;
using Loadout.Persistence;

namespace Loadout.App;

/// <summary>
/// Another PS2 answers at the address by then, as the router gives it (<see cref="ListedPs2"/>), with cards of the same names and the same
/// saves on them, as two empty cards look alike: no job of the Memory cards tab and no install touches it, and the news says so.
/// </summary>
public sealed class RightPs2Tests
{
    private const string CardName = "SLUS_999.01_0", CardFile = CardName + ".bin", CardPath = "hdd0:+OPL/VMC/" + CardFile;

    private const string Slot1Save = "BASLUS-20675SAVE";

    private const string FirstId = "console_id=0123456789ABCDEF", OtherId = "console_id=FEDCBA9876543210";

    [Theory]
    [InlineData(CardCommand.Format, "OPL's card", false)]
    [InlineData(CardCommand.Format, "OPL's card", true)]
    [InlineData(CardCommand.Format, "memory card 1", false)]
    [InlineData(CardCommand.Format, "memory card 2", true)]
    [InlineData(CardCommand.DeleteCard, "OPL's card", true)]
    [InlineData(CardCommand.BackUpWholeCard, "OPL's card", false)]
    [InlineData(CardCommand.BackUpWholeCard, "memory card 1", false)]
    [InlineData(CardCommand.Delete, "OPL's card", true)]
    [InlineData(CardCommand.Delete, "memory card 1", true)]
    [InlineData(CardCommand.BackUp, "OPL's card", false)]
    [InlineData(CardCommand.BackUp, "memory card 1", false)]
    [InlineData(CardCommand.Export, "memory card 1", true)]
    [InlineData(CardCommand.CopyTo, "memory card 1", false)]
    [InlineData(CardCommand.CopyTo, "OPL's card", true)]
    [InlineData(CardCommand.AddFromFile, "memory card 2", false)]
    [InlineData(CardCommand.AddFromFile, "memory card 2", true)]
    [InlineData(CardCommand.AddFromFile, "OPL's card", true)]
    public Task AJobOfTheMemoryCardsTabGoesToNoOtherPs2(CardCommand job, string on, bool behindTheQuestion) => Ui.Run(async () =>
    {
        using var ps2 = With(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var tab = await OpenCards(app);
        await Select(app, on);
        if (job is CardCommand.Delete or CardCommand.BackUp or CardCommand.Export or CardCommand.CopyTo)
        {
            tab.SelectSaves([tab.Saves[0]]);
        }

        var file = Path.Combine(app.Folder, "new.psu");
        File.WriteAllBytes(file, Psu());
        var out_ = Path.Combine(app.Folder, "out.psu");
        var swap = new Swap(ps2, app);
        void Asked()
        {
            if (behindTheQuestion)
            {
                swap.Now();
            }
        }

        tab.ExportTo = _ =>
        {
            Asked();
            return new ExportPlace(out_, IsFolder: false);
        };
        app.Confirm = _ =>
        {
            Asked();
            return true;
        };
        app.Answer = question =>
        {
            Asked();
            return AnswerTo(question);
        };
        if (!behindTheQuestion)
        {
            swap.Now();
        }

        var before = app.Questions.Count;
        Press(tab, job, file);
        await Ended(app);

        Refused(app, host);
        swap.NothingHappened();
        Assert.False(File.Exists(out_));
        Assert.Equal(behindTheQuestion || job is CardCommand.Format or CardCommand.CopyTo or CardCommand.AddFromFile, app.Questions.Count > before || job == CardCommand.Export);

        // The list stays the first one's: the read after the job never lists the other's cards under it. Its own back, the same press does it.
        await Ui.Until(() => app.Main.BayTurn.Holder is null && app.Main.Setup.IsIdle);
        Assert.Equal(Key(FirstId), app.Main.Setup.Snapshot!.Info.ConsoleKey);
        Assert.StartsWith(Key(FirstId), tab.Rows.OfType<CardItem>().Single(card => card.Kind == CardItemKind.OplOnHdd).Card!.Source.Key, StringComparison.Ordinal);
    });

    // A save that isn't on the card: nothing there to compare with, so only the PS2's key keeps it off the other one's.
    [Theory]
    [InlineData("Restore", "memory card 1")]
    [InlineData("Restore", "OPL's card")]
    [InlineData("Put it back", "memory card 1")]
    [InlineData("Put it back", "OPL's card")]
    [InlineData("Put them back", "OPL's card")]
    public Task ASaveGoesBackToNoOtherPs2(string job, string on) => Ui.Run(async () =>
    {
        using var ps2 = With(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var tab = await OpenCards(app);
        await Select(app, on);
        app.Confirm = _ => true;
        app.Answer = AnswerTo;
        tab.SelectSaves(job == "Put them back" ? [.. tab.Saves.Take(2)] : [tab.Saves[0]]);
        var source = tab.SelectedCard!.Card!.Source;
        tab.DeleteItem.Run.Execute(null);
        await Ended(app);
        var deleted = app.Main.Setup.ShownStatus;
        Assert.Equal(StatusKind.Ok, deleted.Kind);
        await Settled(app);

        var swap = new Swap(ps2, app);
        app.Answer = question =>
        {
            swap.Now();
            return AnswerTo(question);
        };
        app.Confirm = _ =>
        {
            swap.Now();
            return true;
        };
        if (job == "Restore")
        {
            tab.SelectedRow = tab.Rows.OfType<CardItem>().Single(card => card.Kind == CardItemKind.Backups);
            await Ui.Until(() => tab.Saves.Any(save => save.Row.Backup!.Source.Is(source)));
            tab.SelectSaves([tab.Saves.First(save => save.Row.Backup!.Source.Is(source))]);
            tab.RestoreItem.Run.Execute(null);
        }
        else
        {
            app.Main.Setup.FollowCardLink(deleted.CardLink!);
        }

        await Ended(app);
        Refused(app, host);
        swap.NothingHappened();

        // What was to go back is still there to go back, by the same button.
        Assert.Equal(job == "Restore" ? null : deleted.CardLink!.Label, app.Main.Setup.ShownStatus.CardLink?.Label);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ACardDeletedGoesBackToNoOtherPs2(bool behindTheQuestion) => Ui.Run(async () =>
    {
        using var ps2 = With(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var tab = await OpenCards(app);
        await Select(app, "OPL's card");
        app.Confirm = _ => true;
        Press(tab, CardCommand.DeleteCard, string.Empty);
        await Ended(app);
        var deleted = app.Main.Setup.ShownStatus;
        Assert.False(ps2.PathFiles.ContainsKey(CardPath));
        await Settled(app);

        var swap = new Swap(ps2, app);
        if (!behindTheQuestion)
        {
            swap.Now();
        }

        app.Confirm = _ =>
        {
            swap.Now();
            return true;
        };
        app.Main.Setup.FollowCardLink(deleted.CardLink!);
        await Ended(app);

        Assert.Equal((StatusKind.Warn, "OPL's card for Loadout test 1 can't go back now"), (app.Main.Setup.ShownStatus.Kind, app.Main.Setup.ShownStatus.Headline));
        Assert.StartsWith("Connect again first: the PS2, or OPL's partition on it, isn't the one Loadout read.", app.Main.Setup.ShownStatus.Detail, StringComparison.Ordinal);
        Assert.Equal(deleted.CardLink!.Label, app.Main.Setup.ShownStatus.CardLink?.Label);
        swap.NothingHappened();
    });

    // What each card holds is read in the background, on connections of their own after the page's read: nothing of another PS2's goes into the list.
    [Fact]
    public Task WhatTheCardsHoldIsReadFromNoOtherPs2() => Ui.Run(async () =>
    {
        using var ps2 = With(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(app);
        await Settled(app);
        var (setup, swap) = (app.Main.Setup, new Swap(ps2, app));
        ps2.BeforeCommand = command =>
        {
            if (command == BayWire.CommandHello && setup.Snapshot is not null)
            {
                swap.Now();
            }
        };
        app.Main.SelectedPage = app.Main.Pages[5];
        setup.ShowsCardsTab = true;
        await Ui.Until(() => app.Log.Recent.Any(line => line.Contains("Another PS2 answers", StringComparison.Ordinal)));
        await Settled(app);

        swap.NothingHappened();
        Assert.Null(setup.MemoryCards.Rows.OfType<CardItem>().Single(card => card.Kind == CardItemKind.OplOnHdd).Read);
    });

    // What another page changed has the tab read the cards again: it lists no other PS2's in their place.
    [Fact]
    public Task TheTabsOwnReadsListNoOtherPs2sCards() => Ui.Run(async () =>
    {
        using var ps2 = With(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var tab = await OpenCards(app);
        var swap = new Swap(ps2, app);
        ps2.Cards[0] = new FakeCard();
        swap.Now();

        tab.Ps2CardsChanged();
        await Ui.Until(() => app.Log.Recent.Any(line => line.Contains("Another PS2 answers", StringComparison.Ordinal)));
        await Settled(app);

        swap.NothingHappened();
        await Select(app, "memory card 1");
        Assert.Equal(Slot1Save, Assert.Single(tab.Saves).FolderName);
    });

    // The question whether half a save goes is asked of one PS2's card. The answer goes to no other's.
    [Fact]
    public Task TheAnswerAboutAHalfWrittenSaveGoesToNoOtherPs2() => Ui.Run(async () =>
    {
        using var ps2 = With(out var host);
        var save = SaveBackupsTests.Kh2Save();
        var half = save.Files.Single(file => file.Name == "data.bin");
        ps2.Cards[0] = new FakeCard().WithFolder(Slot1Save, When).WithFolder(save.Folder).WithFile(save.Folder + "/data.bin", half.Data);
        var asked = 0;
        Swap? swap = null;
        using var app = new TestApp(before =>
        {
            Ps2Tests.At(before, host);
            new CardJobs(before.SaveStore, before.Folder).Open(
                new CardJobRecord(
                    0, CardJobKind.WriteRealCard, CardSource.OfSlot(Key(FirstId), 0), string.Empty, save.Folder, "KINGDOM HEARTS II", false, null, save.ContentHash, null,
                    [.. save.Files.OrderBy(file => file.Name == "icon.sys").Select(file => (file.Name, (long)file.Data.Length))], [Slot1Save, save.Folder], DateTimeOffset.UtcNow)
                {
                    CardTimes = [(Slot1Save, When)],
                    FileHashes = [.. save.Files.Select(file => (file.Name, Convert.ToHexStringLower(SHA256.HashData(file.Data))))],
                },
                null,
                null);
        });
        app.Confirm = question =>
        {
            if (question.Title != "A save on memory card 1 may not be whole")
            {
                return false;
            }

            asked++;
            swap = new Swap(ps2, app);
            swap.Now();
            return true;
        };
        var games = app.Main.Installed;
        games.ConnectCommand.Execute(null);
        await Ui.Until(() => asked > 0 && app.Main.UpdateWaits() is null && app.Main.BayTurn.Holder is null);

        Assert.Equal(1, asked);
        Assert.Contains(save.Folder, ps2.Cards[0]!.Names(string.Empty));
        Assert.Equal((StatusKind.Warn, "Another PS2 answers at " + host + " now"), (games.Status.Kind, games.Status.Headline));

        // The pages that show more of a PS2 after a Connect read the one there now; nobody writes to it.
        swap!.NothingHappened(readsToo: true);
        Assert.Single(new CardJobs(app.SaveStore, app.Folder).OpenForConsole(Key(FirstId)!));
    });

    // --- Install ---

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AnInstallGoesToNoOtherPs2ThanTheOneShown(bool withCards) => Ui.Run(async () =>
    {
        using var ps2 = With(out var host);
        ps2.Files[(BayFolder.Vmc, "SLUS_200.05_0.bin")] = CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves);
        using var app = new TestApp(before => Ps2Tests.At(before, host, settings => settings with { InstallPage = new InstallOptions(SendArtwork: false, MemoryCards: withCards) }))
        {
            Confirm = _ => true,
            AskText = TestApp.AddsIt,
        };
        await Ps2Tests.Connect(app);
        await Settled(app);
        await Ps2Tests.Queue(app, "SLUS_200.05");
        var install = app.Main.Install;
        var swap = new Swap(ps2, app);
        swap.Now();
        var asked = app.Questions.Count;

        install.InstallCommand.Execute(null);
        await Ui.Until(() => !install.IsInstalling && install.Status.Kind != StatusKind.Busy);

        Assert.Empty(ps2.InstallRequests);
        Assert.Equal((StatusKind.Warn, "Another PS2 answers at " + host + " now"), (install.Status.Kind, install.Status.Headline));
        Assert.Equal("Nothing was installed on it. Connect again on Installed Games, then install.", install.Status.Detail);

        // Nor is it asked about the other one's memory cards.
        Assert.Equal(asked, app.Questions.Count);

        // Connected again, the list is that one's, and so is the game.
        await Ps2Tests.Connect(app);
        await Settled(app);
        app.Confirm = _ => false;
        install.InstallCommand.Execute(null);
        await Ui.Until(() => !install.IsInstalling && install.Status.Kind != StatusKind.Busy);
        Assert.StartsWith("Installed 1 game", install.Status.Headline, StringComparison.Ordinal);
    });

    // Back up discs' own installs, "Also install on the PS2" among them, keep the PS2 of the moment they were asked for while they wait.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AnInstallThatWaitedGoesToThePs2ItWasStartedFor(bool connectsMeanwhile) => Ui.Run(async () =>
    {
        using var ps2 = With(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(app);
        await Settled(app);
        var install = app.Main.Install;
        var x = TestApp.Drive("STICK", 0x1111);
        app.Drives.Now(x);
        using var first = new HeldGame(TestApp.Disc("SLUS_200.05"));
        var runs = install.InstallNowAsync(InstallTarget.On(x, DrivesTests.Setup(x)), app.Game("SLUS_200.05", "First"), _ => first, _ => { }, DrivesTests.Quiet, CancellationToken.None);
        await first.Reading.Task;
        var target = install.Target;
        var waits = install.InstallNowAsync(target, app.Game("SLUS_200.06", "Second"), null, _ => { }, DrivesTests.Quiet, CancellationToken.None);
        await Ui.Idle();

        ps2.ConsoleInfo = ps2.ConsoleInfo.Replace(FirstId, OtherId, StringComparison.Ordinal);
        if (connectsMeanwhile)
        {
            // A Connect goes to no other PS2 while an install waits for the first, nor asks about one.
            var (listed, asked) = (app.Main.Installed.Listed, app.Questions.Count);
            app.Main.Installed.ConnectCommand.Execute(null);
            await Ui.Until(() => app.Main.Installed.CanConnect && !app.Main.Installed.IsConnectRunning);
            Assert.Equal((listed, false, asked), (app.Main.Installed.Listed, app.Main.Installed.IsConnected, app.Questions.Count));
            Assert.Equal("Another PS2 answers at " + host + " now. Connect looks for yours.", app.Main.Installed.Status.Detail);
        }

        first.LetGo();
        await runs;
        var (result, why) = await waits;

        Assert.Null(result);
        Assert.Equal("Another PS2 answers at " + host + " now. Connect again on Installed Games, then install", why);
        Assert.Empty(ps2.InstallRequests);
    });

    // Nothing connected yet, or another address typed since: what the person typed is what they meant.
    [Fact]
    public Task WithNoPs2ShownAnInstallGoesToTheAddress() => Ui.Run(async () =>
    {
        using var ps2 = With(out var host);
        using var other = With(out var typed);
        other.ConsoleInfo = other.ConsoleInfo.Replace(FirstId, OtherId, StringComparison.Ordinal);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var install = app.Main.Install;
        var (result, why) = await install.InstallNowAsync(install.Target, app.Game("SLUS_200.05", "Five"), null, _ => { }, DrivesTests.Quiet, CancellationToken.None);
        Assert.True(result?.Outcome == BayInstallOutcome.Installed, why);

        await Ps2Tests.Connect(app);
        app.Main.Settings.Host = typed;
        (result, why) = await install.InstallNowAsync(install.Target, app.Game("SLUS_200.06", "Six"), null, _ => { }, DrivesTests.Quiet, CancellationToken.None);
        Assert.True(result?.Outcome == BayInstallOutcome.Installed, why);
        Assert.Single(other.InstallRequests);
    });

    // Put it back or Put them back pressed with the PS2 off says to press it again once it is on: the Connect on another page then leaves both the news and the button.
    [Theory]
    [InlineData("Put it back", false)]
    [InlineData("Put them back", false)]
    [InlineData("Put it back", true)]
    public Task TheWayBackStaysOnceAnotherPageConnected(string button, bool card) => Ui.Run(async () =>
    {
        var ps2 = With(out var host);
        FakeLoadoutBay? back = null;
        Task? off = null;
        try
        {
            using var app = new TestApp(before => Ps2Tests.At(before, host)) { Confirm = _ => true, Answer = AnswerTo };
            var setup = app.Main.Setup;
            var tab = await OpenCards(app);
            await Select(app, "OPL's card");
            if (card)
            {
                Press(tab, CardCommand.DeleteCard, string.Empty);
            }
            else
            {
                tab.SelectSaves(button == "Put them back" ? [.. tab.Saves.Take(2)] : [tab.Saves[0]]);
                Press(tab, CardCommand.Delete, string.Empty);
            }

            await Ended(app);
            await Settled(app);
            await (off = Task.Run(ps2.Dispose));
            setup.FollowCardLink(setup.ShownStatus.CardLink!);
            await Ended(app);
            await Settled(app);
            var said = setup.ShownStatus;
            Assert.Equal((StatusKind.Error, button), (said.Kind, said.CardLink?.Label));
            Assert.Contains("The PS2 didn't answer.", said.Detail, StringComparison.Ordinal);

            back = Ps2Tests.Ps2(out _, again: host);
            app.Main.SelectedPage = app.Main.Pages[0];
            await Ps2Tests.Connect(app);
            await Settled(app);
            app.Main.SelectedPage = app.Main.Pages[5];
            await Settled(app);
            Assert.Equal((said.Headline, said.Detail, button), (setup.ShownStatus.Headline, setup.ShownStatus.Detail, setup.ShownStatus.CardLink?.Label));
        }
        finally
        {
            back?.Dispose();
            await (off ?? Task.Run(ps2.Dispose));
        }
    });

    // --- What the tests share ---

    private static readonly DateTime When = new(2026, 11, 20, 10, 0, 0, DateTimeKind.Utc);

    private static string? Key(string id) => BayConsoleInfo.Parse(id + "\n").ConsoleKey;

    // One game with its own card, two saves on it; memory card 1 with a save, memory card 2 empty.
    private static FakeLoadoutBay With(out string host)
    {
        var ps2 = Ps2Tests.Ps2(out host);
        ps2.Games = [("PP.SLUS-99901.HDL.Loadout_test_1", BayGameTests.Synthetic("Loadout test 1", "SLUS_999.01"))];
        ps2.PathFolders.Add("hdd0:+OPL/VMC");
        ps2.Files[(BayFolder.Vmc, CardFile)] = ps2.PathFiles[CardPath] = CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves);
        ps2.Files[(BayFolder.Cfg, "SLUS_999.01.cfg")] = Encoding.ASCII.GetBytes("$VMC_0=" + CardName + "\r\n");
        ps2.Cards[1] = new FakeCard();
        return ps2;
    }

    private static byte[] Psu() => SaveFileWriters.Write("psu", SaveBackupsTests.Kh2Save());

    // The first option of each, and every box left as it is.
    private static QuestionAnswer AnswerTo(Question question) => new(0, string.Empty) { First = question.FirstPicker is null ? null : 0 };

    private static async Task<CardsTabViewModel> OpenCards(TestApp app)
    {
        await Ps2Tests.Connect(app);
        app.Main.SelectedPage = app.Main.Pages[5];
        app.Main.Setup.ShowsCardsTab = true;
        var tab = app.Main.Setup.MemoryCards;
        await Ui.Until(() => tab.Rows.OfType<CardItem>().Any(card => card.Kind == CardItemKind.OplOnHdd && card.Read is not null));
        await Settled(app);
        return tab;
    }

    // Nothing reads the PS2 any more, in the background neither.
    private static async Task Settled(TestApp app)
    {
        for (var i = 0; i < 3; i++)
        {
            await Ui.Idle();
            await Ui.Until(() => app.Main.Setup.IsIdle && app.Main.BayTurn.Holder is null && app.Main.UpdateWaits() is null);
        }
    }

    private static async Task Select(TestApp app, string card)
    {
        var tab = app.Main.Setup.MemoryCards;
        tab.SelectedRow = tab.Rows.OfType<CardItem>().Single(item => card switch
        {
            "memory card 1" => item.Key == CardList.SlotKey(0),
            "memory card 2" => item.Key == CardList.SlotKey(1),
            _ => item.Kind == CardItemKind.OplOnHdd,
        });
        await Ui.Idle();
    }

    private static void Press(CardsTabViewModel tab, CardCommand job, string file)
    {
        if (job == CardCommand.AddFromFile)
        {
            Assert.True(tab.AddItem.IsEnabled, tab.AddItem.Reason);
            tab.DropFiles([file]);
            return;
        }

        var item = job switch
        {
            CardCommand.Delete => tab.DeleteItem,
            CardCommand.BackUp => tab.BackUpItem,
            CardCommand.Export => tab.ExportItem,
            CardCommand.CopyTo => tab.CopyToItem,
            _ => tab.CardMenu.Single(each => each.Command == job),
        };
        Assert.True(item.IsEnabled, job + " is off: " + item.Reason);
        item.Run.Execute(null);
    }

    private static async Task Ended(TestApp app)
    {
        var tab = app.Main.Setup.MemoryCards;
        await Ui.Until(() => !tab.JobRuns && app.Main.Setup.ShownStatus.Kind != StatusKind.Busy);
        await Ui.Idle();
    }

    private static void Refused(TestApp app, string host)
    {
        var status = app.Main.Setup.ShownStatus;
        Assert.Equal((StatusKind.Warn, "Another PS2 answers at " + host + " now"), (status.Kind, status.Headline));
        Assert.StartsWith("The list is another PS2's, so nothing on this one was changed. Connect again to see what's on it.", status.Detail, StringComparison.Ordinal);
    }

    // From Now on it is another PS2 that answers, with the same cards. It is asked who it is, and nothing else; and nothing of it is backed up here.
    private sealed class Swap(FakeLoadoutBay ps2, TestApp app)
    {
        private int _asked = -1;
        private string[] _backups = [];
        private byte[]? _card;
        private string[] _saves = [];

        public void Now()
        {
            if (_asked >= 0)
            {
                return;
            }

            ps2.ConsoleInfo = ps2.ConsoleInfo.Replace(FirstId, OtherId, StringComparison.Ordinal);
            _asked = ps2.Commands.Count;
            _backups = Backups();
            _card = ps2.PathFiles.GetValueOrDefault(CardPath);
            _saves = Saves();
        }

        public void NothingHappened(bool readsToo = false)
        {
            Assert.True(_asked >= 0, "No other PS2 came.");
            uint[] reads = readsToo ? [BayWire.CommandPathList, BayWire.CommandPathClass, BayWire.CommandPathRead, BayWire.CommandCardInfo] : [];
            Assert.All(ps2.Commands.Skip(_asked), command => Assert.Contains(command, (uint[])[BayWire.CommandHello, BayWire.CommandConsoleInfo, .. reads]));
            Assert.Same(_card, ps2.PathFiles.GetValueOrDefault(CardPath));
            Assert.Equal(_saves, Saves());
            Assert.Empty(ps2.CardFormats);
            Assert.Equal(_backups, Backups());
        }

        private string[] Saves() => [.. ps2.Cards[0]!.Names(string.Empty), "2:", .. ps2.Cards[1]!.Names(string.Empty)];

        private string[] Backups() =>
            Directory.Exists(app.Main.Settings.SavesFolder) ? [.. Directory.GetFiles(app.Main.Settings.SavesFolder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)] : [];
    }
}
