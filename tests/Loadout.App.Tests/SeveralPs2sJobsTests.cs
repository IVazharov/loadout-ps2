using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Discs;
using Loadout.Drives;
using Loadout.Files;

namespace Loadout.App;

/// <summary>
/// No job, question or list of one PS2 on the other: Living room is read, or a job runs there, and Bedroom is picked at each moment of it. While
/// only something reads, the pick goes through and what comes late is dropped (<see cref="TwoPs2s"/> looks all the while); while a job runs, asks
/// or waits, no other PS2 can be picked, and Bedroom hears nothing at all.
/// </summary>
public sealed class SeveralPs2sJobsTests
{
    // --- Picked while a page reads ---

    // Each command that a page's read sends, up to its end and the reads behind it, isn't answered until the pick is made.
    [Theory]
    [InlineData("Installed Games", 0)]
    [InlineData("Installed Games", 1)]
    [InlineData("Apps", 0)]
    [InlineData("Apps", 1)]
    [InlineData("PS2 Setup", 0)]
    [InlineData("PS2 Setup", 1)]
    [InlineData("PS2 Setup", 2)]
    [InlineData("Memory cards", 0)]
    [InlineData("Memory cards", 1)]
    [InlineData("Memory cards", 2)]
    [InlineData("Files", 0)]
    [InlineData("Files", 1)]
    [InlineData("Files", 2)]
    [InlineData("Back up the saves", 0)]
    [InlineData("Back up the saves", 1)]
    [InlineData("As Loadout starts", 0)]
    public Task APickDuringARead(string read, int part) => Ui.Run(async () =>
    {
        var parts = read switch { "PS2 Setup" or "Memory cards" or "Files" => 3, "As Loadout starts" => 1, _ => 2 };
        int commands;
        using (var all = await Opened(read))
        {
            var from = all.Living.Commands.Count;
            Read(all, read);
            await all.Quiet();
            commands = all.Living.Commands.Count - from;
        }

        Assert.True(commands > 2, read + " read nothing.");
        var step = Math.Max(1, commands / 18);
        for (var nth = 1 + (part * step); nth <= commands; nth += parts * step)
        {
            using var two = await Opened(read);
            var (living, questions) = (TwoPs2s.Everything(two.Living), two.App.Questions.Count);
            using var hold = new SeveralPs2sTests.Hold(two.Living, nth: nth);
            var from = two.Living.Commands.Count;
            Read(two, read);
            await Ui.Until(() => hold.IsHeld);

            var pick = two.Main.PickPs2Async(TwoPs2s.BedroomKey);
            await Ui.Idle();
            hold.Dispose();
            await pick;
            await two.Quiet();

            var at = read + ", command " + nth + " of " + commands + ": ";
            Assert.True(two.Main.Ps2s.PickedKey == TwoPs2s.BedroomKey, at + two.Main.Installed.Status.Headline);
            Assert.True(two.Main.Installed.Status.Headline == "Connected to Bedroom", at + two.Main.Installed.Status.Headline + " " + two.Main.Installed.Status.Detail);
            Assert.DoesNotContain(two.Shown(), shown => shown.Of == "Living");
            Assert.Equal(living, TwoPs2s.Everything(two.Living));
            TwoPs2s.NothingChangedOn(two.Living, from);
            TwoPs2s.NothingChangedOn(two.Bedroom, 0);
            Assert.Equal(questions, two.App.Questions.Count);
        }
    });

    // --- Picked while a job runs, asks or waits ---

    [Theory]
    [InlineData("Remove a game")]
    [InlineData("Save a game's title")]
    [InlineData("Save the settings of several games")]
    [InlineData("Give memory cards")]
    [InlineData("Remove an app")]
    [InlineData("Put Loadout Bay on the hard disk")]
    [InlineData("Save OPL's settings")]
    [InlineData("Save the start-up menu")]
    [InlineData("Format a memory card")]
    [InlineData("Delete a save")]
    [InlineData("Back up a save")]
    [InlineData("Make a folder")]
    [InlineData("Delete a file")]
    [InlineData("Send artwork")]
    [InlineData("Install")]
    public Task NoPickWhileAJobRunsOrAsks(string job) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s(app => app.Artwork = (_, kind) => kind == Loadout.Artwork.OplArtKind.Cover ? TinyImages.Png((1, 2, 3), (4, 5, 6)) : null);
        two.App.BundledBay = await Bay(two);
        await two.OpenEveryPage();
        var press = await Ready(two, job);
        var before = TwoPs2s.Everything(two.Living);
        var (heard, tried, let, said) = (two.Bedroom.Commands.Count, 0, new List<string>(), new HashSet<string>());

        // In every question, and before each command that changes something.
        void Try(string where)
        {
            tried++;
            if (two.Main.WhyNoOtherPs2() is { } why)
            {
                said.Add(why);
            }
            else
            {
                let.Add(where);
            }

            _ = two.Main.PickPs2Async(TwoPs2s.BedroomKey);
        }

        var asked = two.App.Questions.Count;
        two.App.Confirm = question =>
        {
            Try("the question " + question.Title);
            return true;
        };
        two.App.Answer = question =>
        {
            Try("the question " + question.Title);
            return new QuestionAnswer(0, "Mine") { First = question.FirstPicker is null ? null : 0 };
        };
        two.App.Choose = question =>
        {
            Try("the question " + question.Title);
            return 0;
        };
        var backedUp = 0;
        var window = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        two.Living.BeforeCommand = command =>
        {
            // A backup only reads: the save's files, for this PC, before the tab reads its card again.
            if (!TwoPs2s.Reads.Contains(command) || (job == "Back up a save" && command == BayWire.CommandPathRead && Interlocked.Exchange(ref backedUp, 1) == 0))
            {
                window.Invoke(() => Try("command " + command));
            }
        };
        press();
        await two.Quiet();
        Assert.True(tried > 0, job + " didn't run: " + two.Main.Installed.Status.Headline + " | " + two.Main.Setup.ShownStatus.Headline);
        two.Living.BeforeCommand = null;

        Assert.True(let.Count == 0, job + " let another PS2 be picked at " + string.Join(", ", let));
        Assert.Contains(WhyNot(job), said);
        Assert.Equal(TwoPs2s.LivingKey, two.Main.Ps2s.PickedKey);
        Assert.Equal(heard, two.Bedroom.Commands.Count);
        Assert.DoesNotContain(two.Shown(), shown => shown.Of == "Bedroom");

        // The job was done where it was pressed.
        if (job != "Back up a save")
        {
            Assert.NotEqual(before, TwoPs2s.Everything(two.Living));
        }

        // And once it is over, the other one can be picked: the news of what was done on the first one goes.
        Assert.Null(two.Main.WhyNoOtherPs2());
        await two.Main.PickPs2Async(TwoPs2s.BedroomKey);
        Assert.Equal("Connected to Bedroom", two.Main.Installed.Status.Headline);
        Assert.Equal((StatusKind.Idle, StatusKind.Idle), (two.Main.Install.Status.Kind, two.Main.Artwork.Status.Kind));
        TwoPs2s.NothingChangedOn(two.Bedroom, 0);
    });

    // The router gave each the other's address since the pages were read: every page names the one that answers, in the one text, and does nothing there.
    [Theory]
    [InlineData("Remove a game")]
    [InlineData("Save a game's title")]
    [InlineData("Save the settings of several games")]
    [InlineData("Give memory cards")]
    [InlineData("Remove an app")]
    [InlineData("Put Loadout Bay on the hard disk")]
    [InlineData("Save OPL's settings")]
    [InlineData("Save the start-up menu")]
    [InlineData("Format a memory card")]
    [InlineData("Delete a save")]
    [InlineData("Back up a save")]
    [InlineData("Make a folder")]
    [InlineData("Delete a file")]
    [InlineData("Send artwork")]
    [InlineData("Install")]
    public Task EveryPageNamesTheOneThatAnswers(string job) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s(app => app.Artwork = (_, kind) => kind == Loadout.Artwork.OplArtKind.Cover ? TinyImages.Png((1, 2, 3), (4, 5, 6)) : null);
        two.App.BundledBay = await Bay(two);
        await two.OpenEveryPage();
        var press = await Ready(two, job);
        two.App.Confirm = _ => true;
        two.App.Answer = question => new QuestionAnswer(0, "Mine") { First = question.FirstPicker is null ? null : 0 };
        two.App.Choose = _ => 0;
        two.Swap();
        var from = two.Living.Commands.Count;
        press();
        await two.Quiet();
        var said = new[] { two.Main.Installed.Status, two.Main.Apps.Status, two.Main.Setup.ShownStatus, two.Main.Artwork.Status, two.Main.Install.Status }.Select(status => status.LogLine)
            .Append(two.Main.Installed.DetailsHelp).Where(line => line.Contains(" answers at ", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(said);
        Assert.All(said, line => Assert.Contains("Bedroom answers at " + two.LivingAt + " now, not Living room", line, StringComparison.Ordinal));
        TwoPs2s.NothingChangedOn(two.Living, from);
        if (job != "Delete a file")
        {
            return;
        }

        // The news says it, and the page in place of the folder, as the news stands above it, only that there is nothing to show: neither speaks of a list
        // that is gone.
        var files = two.Main.Setup.Files;
        await Ui.Until(() => files.HasCard);
        Assert.Equal("Nothing was deleted. Connect again to see its files.", two.Main.Setup.ShownStatus.Detail);
        Assert.Equal((string.Empty, "Connect again to see what's there.", true), (files.CardTitle, files.CardDetail, two.Main.Setup.ConnectIsPrimary));
    });

    // What the lists of PS2s say while it runs.
    private static string WhyNot(string job) => job == "Install" ? "Once the install on Living room is done" : "Once Loadout is done " + job switch
    {
        "Remove a game" => "removing games from the PS2",
        "Save a game's title" => "saving the changes to a game on the PS2",
        "Save the settings of several games" => "changing the settings of games on the PS2",
        "Give memory cards" => "giving games memory cards on the PS2",
        "Remove an app" => "removing Living app from the PS2",
        "Put Loadout Bay on the hard disk" => "changing Loadout Bay on the PS2",
        "Save OPL's settings" or "Save the start-up menu" => "saving PS2 Setup's changes to the PS2",
        "Make a folder" or "Delete a file" => "working on the PS2's files",
        "Send artwork" => "copying artwork to the PS2",
        _ => "working on a memory card",
    };

    // Pressed while Loadout still waits to leave Living room, as in the last moment before it does: none begins there, none asks, and the pick goes on.
    [Theory]
    [InlineData("Remove a game")]
    [InlineData("Save a game's title")]
    [InlineData("Save the settings of several games")]
    [InlineData("Give memory cards")]
    [InlineData("Remove an app")]
    [InlineData("Put Loadout Bay on the hard disk")]
    [InlineData("Format a memory card")]
    [InlineData("Delete a save")]
    [InlineData("Back up a save")]
    [InlineData("Make a folder")]
    [InlineData("Delete a file")]
    [InlineData("Send artwork")]
    [InlineData("Install")]
    [InlineData("Connect")]
    [InlineData("Connect on Apps")]
    public Task NoJobBeginsWhileAPickIsOnItsWay(string job) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s(app => app.Artwork = (_, kind) => kind == Loadout.Artwork.OplArtKind.Cover ? TinyImages.Png((1, 2, 3), (4, 5, 6)) : null);
        two.App.BundledBay = await Bay(two);
        await two.OpenEveryPage();
        var press = await Ready(two, job);
        var before = (TwoPs2s.Everything(two.Living), TwoPs2s.Everything(two.Bedroom));
        two.App.Questions.Clear();
        two.App.Confirm = _ => true;
        two.App.Answer = question => new QuestionAnswer(0, "Mine") { First = question.FirstPicker is null ? null : 0 };
        two.App.Choose = _ => 0;
        Task pick;
        using (await two.Main.BayTurn.TakeAsync(BayUse.CardJob, CancellationToken.None))
        {
            pick = two.Main.PickPs2Async(TwoPs2s.BedroomKey);
            await Ui.Idle();
            press();
            await Ui.Idle();
            Assert.Equal((true, TwoPs2s.LivingKey), (two.Main.IsPicking, two.Main.Ps2s.PickedKey));
        }

        await pick;
        await two.Quiet();
        Assert.Empty(two.App.Questions);
        Assert.Equal((TwoPs2s.BedroomKey, "Connected to Bedroom"), (two.Main.Ps2s.PickedKey, two.Main.Installed.Status.Headline));
        Assert.Equal(before, (TwoPs2s.Everything(two.Living), TwoPs2s.Everything(two.Bedroom)));
        TwoPs2s.NothingChangedOn(two.Bedroom, 0);
        Assert.DoesNotContain(new[] { two.Main.Apps.Status, two.Main.Setup.Status, two.Main.Artwork.Status, two.Main.Install.Status }, status => status.Headline.Contains("another PS2", StringComparison.Ordinal));
        Assert.Null(two.Main.Ps2s.News);
    });

    // Living room runs an older Loadout Bay, which a Connect updates without a question: not once Bedroom is picked, whatever the Connect still waited for.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ThePs2LeftIsNotUpdatedAnyMore(bool unasked) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        two.App.BundledBay = await Bay(two);
        two.Main.Settings.CheckForUpdates = unasked;
        two.Living.Version = "0.12.0-dev.1";
        var before = TwoPs2s.Everything(two.Living);

        // The read of the games is over then, and the room for the new one is looked at.
        using var hold = new SeveralPs2sTests.Hold(two.Living, BayWire.CommandHello, nth: 2);
        two.Main.Installed.ConnectCommand.Execute(null);
        await Ui.Until(() => hold.IsHeld);
        var pick = two.Main.PickPs2Async(TwoPs2s.BedroomKey);
        await Ui.Idle();
        hold.Dispose();
        await pick;
        await two.Quiet();
        Assert.Empty(two.App.Questions);
        Assert.Equal((TwoPs2s.BedroomKey, "Connected to Bedroom"), (two.Main.Ps2s.PickedKey, two.Main.Installed.Status.Headline));
        Assert.Equal((before, "0.12.0-dev.1"), (TwoPs2s.Everything(two.Living), two.Living.Version));
    });

    // An install to the PS2 that waits for one to a drive: until it has gone, the PS2 it goes to is the one picked.
    [Fact]
    public Task NoPickWhileAnInstallWaits() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await two.OpenEveryPage();
        var stick = TestApp.Drive("STICK", 0x1111);
        two.App.Drives.Now(stick);
        using var first = await DrivesTests.Running(two.App, stick);
        Assert.Null(two.Main.WhyNoOtherPs2());
        var install = two.Main.Install;
        var waits = install.InstallNowAsync(install.Target, two.App.Game("SLUS_200.06", "Second"), null, _ => { }, DrivesTests.Quiet, CancellationToken.None);
        await Ui.Idle();

        Assert.Equal("Once the install on Living room is done", two.Main.WhyNoOtherPs2());
        await two.Main.PickPs2Async(TwoPs2s.BedroomKey);
        Assert.Equal(TwoPs2s.LivingKey, two.Main.Ps2s.PickedKey);
        Assert.NotEmpty(two.Main.Installed.Games);

        first.LetGo();
        var (result, why) = await waits;
        Assert.True(result?.Outcome == BayInstallOutcome.Installed, why);
        Assert.Empty(two.Bedroom.Commands);
        await two.Quiet();
        Assert.Null(two.Main.WhyNoOtherPs2());
    });

    // A disc being copied that goes on to the PS2 as its copy ends: also until then, and while the page waits for the disc to come back cleaned.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NoPickWhileADiscIsCopiedForThePs2(bool isCleaned) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await two.OpenEveryPage();
        two.Main.SelectedPage = two.Main.Pages[2];
        two.Main.Backup.AlsoInstall = true;
        using var hold = BackupTests.Hold(two.App);
        await BackupTests.PutIn(two.App, "SLUS_200.05");
        two.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Until(() => hold.IsHeld && (!isCleaned || two.Main.Backup.CanPauseToClean));
        if (isCleaned)
        {
            two.Main.Backup.PauseToCleanCommand.Execute(null);
            hold.LetGo();
            await Ui.Until(() => two.App.Discs.Ejected == 1 && !two.Main.Install.IsInstalling && !two.Main.Backup.IsInstalling);
            await Ui.Idle();
        }

        // It installs as it is copied. While its disc is out none does: the reason names the page that has it, and its Stop.
        var why = isCleaned ? "Once the game on Back up discs is installed" : "Once the install on Living room is done";
        Assert.Equal(why, two.Main.WhyNoOtherPs2());
        Assert.Equal((false, why), (two.Main.Settings.CanEditAddress, two.Main.Settings.AddressNote));
        await two.Main.PickPs2Async(TwoPs2s.BedroomKey);
        Assert.Equal(TwoPs2s.LivingKey, two.Main.Ps2s.PickedKey);

        hold.LetGo();
        if (isCleaned)
        {
            two.App.Discs.Put(null);
            await BackupTests.Look(two.App);
            two.App.Discs.Put(TestApp.Disc("SLUS_200.05", 1200));
            await BackupTests.Look(two.App);
        }

        await BackupTests.Ended(two.App);
        await two.Quiet();
        Assert.InRange(two.Living.InstallRequests.Count, 1, isCleaned ? 2 : 1);
        Assert.Empty(two.Bedroom.Commands);
        Assert.Null(two.Main.WhyNoOtherPs2());
    });

    // The automatic backup of the saves is no such job: it stops, and goes on at that PS2's next Connect.
    [Fact]
    public Task TheAutomaticBackupStopsAndGoesOnAtItsNextConnect() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s(app =>
        {
            app.SaveStore.SetAnswer(TwoPs2s.LivingKey, true);
            app.SaveStore.SetAnswer(TwoPs2s.BedroomKey, true);
        });
        var backups = (AutoBackupSession)Private.Get(two.Main, "_autoBackups")!;
        using var hold = new SeveralPs2sTests.Hold(two.Living, BayWire.CommandPathRead, when: () => backups.IsRunning);
        two.Main.Installed.ConnectCommand.Execute(null);
        await Ui.Until(() => hold.IsHeld);
        Assert.Null(two.Main.WhyNoOtherPs2());

        var pick = two.Main.PickPs2Async(TwoPs2s.BedroomKey);
        await Ui.Idle();
        hold.Dispose();
        await pick;
        await two.Quiet();
        var kept = two.App.SaveBackups.AllSaves();
        Assert.All(kept, backup => Assert.StartsWith(TwoPs2s.BedroomKey, backup.Source.Key, StringComparison.Ordinal));
        Assert.Contains(kept, backup => backup.Folder == "BASLUS-30001SAVE");

        await two.Main.PickPs2Async(TwoPs2s.LivingKey);
        await two.Quiet();
        Assert.Contains(two.App.SaveBackups.AllSaves(), backup => backup.Folder == "BASLUS-20675SAVE" && backup.Source.Key.StartsWith(TwoPs2s.LivingKey, StringComparison.Ordinal));
    });

    // --- Any order ---

    // Steps in an order nobody thought of, most of them without waiting for the one before: picks, Connects on three pages, pages opened, a game's title
    // changed and a folder made, each named after the PS2 whose list was on screen as it was asked for. What each PS2 has at the end is its own.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public Task AnyOrderOfStepsLeavesEachPs2ItsOwn(int seed) => Ui.Run(async () =>
    {
        var random = new Random(seed);
        using var two = new TwoPs2s();
        var main = two.Main;
        var (steps, changed) = (new List<string>(), 0);
        two.App.Confirm = _ => true;
        string? made = null;
        two.App.Answer = question => question.Text is null ? new QuestionAnswer(0, string.Empty) : new QuestionAnswer(0, made!);
        string Shown() => main.Installed.Listed?.ConsoleKey == TwoPs2s.LivingKey ? "Living" : "Bedroom";
        for (var i = 0; i < 40; i++)
        {
            switch (random.Next(10))
            {
                case 0 or 1 or 2:
                    var to = random.Next(2) == 0 ? TwoPs2s.LivingKey : TwoPs2s.BedroomKey;
                    steps.Add("pick " + (to == TwoPs2s.LivingKey ? "Living" : "Bedroom"));
                    _ = main.PickPs2Async(to);
                    break;
                case 3:
                    steps.Add("Connect");
                    main.Installed.ConnectCommand.Execute(null);
                    break;
                case 4:
                    steps.Add("Connect on Apps");
                    main.Apps.RefreshCommand.Execute(null);
                    break;
                case 5:
                    steps.Add("Connect on PS2 Setup");
                    main.Setup.ConnectCommand.Execute(null);
                    break;
                case 6 or 7:
                    var page = random.Next(5) switch { 0 => 0, 1 => 1, 2 => 3, 3 => 4, _ => 5 };
                    main.Setup.Tab = random.Next(4);
                    steps.Add("page " + page + ", tab " + main.Setup.Tab);
                    main.SelectedPage = main.Pages[page];
                    break;
                case 8 when main.Installed.Games.Count > 0:
                    main.Installed.SelectedGame = main.Installed.Games[random.Next(main.Installed.Games.Count)];
                    main.Installed.SetSelection([main.Installed.SelectedGame!]);
                    main.Installed.EditorTitle = Shown() + " title " + i;
                    steps.Add("save " + main.Installed.EditorTitle);
                    main.Installed.SaveEditCommand.Execute(null);
                    changed++;
                    break;
                case 9 when main.Setup.Files is { ShowsFolder: true } files && main.Setup.MadeFor is { } its:
                    made = (its.ConsoleKey == TwoPs2s.LivingKey ? "Living" : "Bedroom") + " folder " + i;
                    steps.Add("make " + made);
                    Ps2Tests.Do(files, FileCommand.NewFolder);
                    changed++;
                    break;
            }

            switch (random.Next(4))
            {
                case 0:
                    await two.Quiet();
                    break;
                case 1:
                    await Task.Delay(random.Next(40));
                    break;
                case 2:
                    await Ui.Idle();
                    break;
            }
        }

        await two.Quiet();
        var all = string.Join(", ", steps);
        Assert.True(changed > 0, all);
        foreach (var (ps2, own, other) in new[] { (two.Living, "Living", "Bedroom"), (two.Bedroom, "Bedroom", "Living") })
        {
            Assert.All(ps2.Games, game => Assert.True(TitleIn(game.Header).StartsWith(own, StringComparison.Ordinal), own + " has " + TitleIn(game.Header) + " after " + all));
            Assert.All(ps2.PathFolders, folder => Assert.False(folder.Contains(other + " folder", StringComparison.Ordinal), own + " has " + folder + " after " + all));
        }

        await main.PickPs2Async(TwoPs2s.LivingKey);
        await two.Quiet();
        Assert.True(main.Installed.Status.Headline == "Connected to Living room" || main.Ps2s.PickedKey == TwoPs2s.LivingKey, main.Installed.Status.Headline + " after " + all);
        Assert.DoesNotContain(two.Shown(), shown => shown.Of == "Bedroom");
    });

    private static string TitleIn(byte[] header) => System.Text.Encoding.UTF8.GetString(header, 8, 160).TrimEnd('\0');

    // --- What they share ---

    private static async Task<TwoPs2s> Opened(string read)
    {
        var two = new TwoPs2s(app =>
        {
            if (read == "Back up the saves")
            {
                app.SaveStore.SetAnswer(TwoPs2s.LivingKey, true);
            }
        });
        if (read is "Installed Games" or "As Loadout starts" or "Back up the saves")
        {
            return two;
        }

        await two.OpenEveryPage();
        two.Main.SelectedPage = two.Main.Pages[read == "Apps" ? 4 : 5];
        two.Main.Setup.Tab = read switch { "Memory cards" => 2, "Files" => 3, _ => 0 };
        await two.Quiet();
        return two;
    }

    private static void Read(TwoPs2s two, string read) => (read switch
    {
        "Installed Games" or "Back up the saves" => two.Main.Installed.ConnectCommand,
        "As Loadout starts" => two.Main.Installed.ConnectAtStartCommand,
        "Apps" => two.Main.Apps.RefreshCommand,
        _ => two.Main.Setup.ConnectCommand,
    }).Execute(null);

    private static Task<byte[]> Bay(TwoPs2s two) => Task.FromResult(Loadout.Apps.AppFixtures.Elf(3000, two.LivingAt.Length));

    // The job, ready to press, on the page it is on.
    private static async Task<Action> Ready(TwoPs2s two, string job)
    {
        var (app, main) = (two.App, two.Main);
        var games = main.Installed;
        switch (job)
        {
            case "Remove a game":
                games.SetSelection([games.Games[0]]);
                return () => games.RemoveCommand.Execute(null);
            case "Save a game's title":
                games.SelectedGame = games.Games[0];
                games.SetSelection([games.Games[0]]);
                await Ui.Until(() => games.CanConnect && main.BayTurn.Holder is null);
                games.EditorTitle = "Living mine";
                return () => games.SaveEditCommand.Execute(null);
            case "Save the settings of several games":
                games.SetSelection([.. games.Games]);
                games.Several.CompatibilityModes[2].IsSet = true;
                return () => games.Several.SaveCommand.Execute(null);
            case "Give memory cards":
                games.SetSelection([.. games.Games]);
                return () => games.GiveCardsCommand.Execute(null);
            case "Remove an app":
                main.SelectedPage = main.Pages[4];
                main.Apps.SelectedApp = main.Apps.Apps.Single(row => row.View.App?.Title == "Living app");
                return () => main.Apps.RemoveCommand.Execute(null);
            case "Put Loadout Bay on the hard disk":
                main.SelectedPage = main.Pages[4];
                await two.Quiet();
                return () => main.Apps.PutBayOnDiskCommand.Execute(null);
            case "Save OPL's settings":
                main.SelectedPage = main.Pages[5];
                main.Setup.Tab = 0;
                var opl = (OplTabViewModel)main.Setup.OplTab!;
                opl.RememberLast = !opl.RememberLast;
                return () => opl.SaveCommand.Execute(null);
            case "Save the start-up menu":
                main.SelectedPage = main.Pages[5];
                main.Setup.Tab = 1;
                var menu = (MenuTabViewModel)main.Setup.MenuTab!;
                menu.SelectedRow = 1;
                menu.RemoveCommand.Execute(null);
                await Ui.Idle();
                Assert.True(menu.Changes == 1, "menu " + menu.BarLine + " " + menu.SelectedRow + " " + menu.CanRemove + " " + menu.RemoveWhy + " " + menu.IsIdle + " " + string.Join(";", menu.Rows.Select(row => row.Name + " " + row.RemoveEnabled)));
                return () => menu.SaveCommand.Execute(null);
            case "Format a memory card" or "Delete a save" or "Back up a save":
                main.SelectedPage = main.Pages[5];
                main.Setup.Tab = 2;
                await two.Quiet();
                var cards = main.Setup.MemoryCards;
                cards.SelectedRow = cards.Rows.OfType<CardItem>().Single(card => card.Key == CardList.SlotKey(0));
                await Ui.Idle();
                if (job == "Format a memory card")
                {
                    return () => cards.CardMenu.Single(each => each.Command == CardCommand.Format).Run.Execute(null);
                }

                cards.SelectSaves([cards.Saves[0]]);
                return () => (job == "Delete a save" ? cards.DeleteItem : cards.BackUpItem).Run.Execute(null);
            case "Make a folder" or "Delete a file":
                main.SelectedPage = main.Pages[5];
                main.Setup.Tab = 3;
                await two.Quiet();
                var files = main.Setup.Files;
                await Ui.Until(() => files.ShowsFolder);
                if (job == "Delete a file")
                {
                    files.Select(["Living.txt"]);
                    await Ui.Idle();
                }

                return () => Ps2Tests.Do(files, job == "Make a folder" ? FileCommand.NewFolder : FileCommand.Delete);
            case "Send artwork":
                main.SelectedPage = main.Pages[3];
                main.Artwork.DownloadCommand.Execute(null);
                await Ui.Until(() => main.Artwork.IsIdle && main.Artwork.Status.Kind != StatusKind.Busy);
                return () => main.Artwork.SendCommand.Execute(null);
            case "Connect":
                return () => games.ConnectCommand.Execute(null);
            case "Connect on Apps":
                main.SelectedPage = main.Pages[4];
                return () => main.Apps.RefreshCommand.Execute(null);
            default:
                Assert.Equal("Install", job);
                await Ps2Tests.Queue(app, "SLUS_200.05");
                return () => main.Install.InstallCommand.Execute(null);
        }
    }
}
