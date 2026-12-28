using System.Text.RegularExpressions;
using Loadout.Drives;

namespace Loadout.Core;

public sealed partial class RunningJobsTests
{
    // Every field of the App that tells that something runs, with the kind of job it belongs to, or why it is none.
    private static readonly Dictionary<string, string> Flags = new(StringComparer.Ordinal)
    {
        ["AboutViewModel._checking"] = "asks GitHub which version is the newest; an update can't begin before it ends",
        ["AppsViewModel.IsRemoving"] = nameof(JobKind.Apps),
        ["AppsViewModel._checking"] = "asks GitHub for the apps' newest releases",
        ["AppsViewModel._finding"] = "searches the network; nothing changes",
        ["AppsViewModel._turnWait"] = nameof(JobKind.Apps),
        ["AppsViewModel._updatingBay"] = nameof(JobKind.InstalledGames),
        ["AppsViewModel._work"] = nameof(JobKind.Apps),
        ["ArtworkViewModel._work"] = nameof(JobKind.Artwork),
        ["BackupViewModel._convertCore"] = nameof(JobKind.DiscBackup),
        ["BackupViewModel._checking"] = nameof(JobKind.DiscBackup),
        ["BackupViewModel._convertRun"] = nameof(JobKind.DiscBackup),
        ["BackupViewModel._convertStop"] = nameof(JobKind.DiscBackup),
        ["BackupViewModel._converting"] = nameof(JobKind.DiscBackup),
        ["BackupViewModel._copyRun"] = nameof(JobKind.DiscBackup),
        ["BackupViewModel._run"] = nameof(JobKind.DiscBackup),
        ["BackupViewModel._sending"] = nameof(JobKind.Install),
        ["BackupViewModel._working"] = nameof(JobKind.DiscBackup),
        ["CardPutRights._answering"] = nameof(JobKind.PutRight),
        ["CardPutRights._puttingBack"] = nameof(JobKind.PutRight),
        ["CardsTabViewModel._connecting"] = "a look of the tab's own; what it reads from the PS2 holds Loadout Bay's turn",
        ["CardsTabViewModel._dragReads"] = "reads saves to copies in Loadout's own folder, for a drag out of the window",
        ["CardsTabViewModel._driveStop"] = "reads the cards of drives",
        ["CardsTabViewModel._driveLoop"] = "reads the cards of drives",
        ["CardsTabViewModel._ejecting"] = nameof(JobKind.EjectDrive),
        ["CardsTabViewModel._iconRead"] = "reads and draws icons",
        ["CardsTabViewModel._iconStop"] = "reads and draws icons",
        ["CardsTabViewModel._job"] = nameof(JobKind.CardJob),
        ["CardsTabViewModel._pcBusy"] = "reads this PC's cards",
        ["CardsTabViewModel._pcRead"] = "reads this PC's cards",
        ["CardsTabViewModel._pcsx2Checking"] = "looks whether PCSX2 runs",
        ["CardsTabViewModel._puttingRight"] = nameof(JobKind.PutRight),
        ["CardsTabViewModel._puttingRightNames"] = nameof(JobKind.PutRight),
        ["CardsTabViewModel._readerStop"] = "reads the PS2's cards in Loadout Bay's turn",
        ["CardsTabViewModel._running"] = "reads this PC's cards",
        ["CardsTabViewModel._coverStop"] = "fetches covers",
        ["DriveEjectViewModel._ejecting"] = nameof(JobKind.EjectDrive),
        ["DriveEjectViewModel._running"] = nameof(JobKind.EjectDrive),
        ["DriveGamesViewModel._reading"] = "reads a drive's games",
        ["DriveGamesViewModel._working"] = nameof(JobKind.DriveGames),
        ["DrivePrepareViewModel._busy"] = nameof(JobKind.PrepareDrive),
        ["FilesTabViewModel._connecting"] = "a read of the tab's own, in Loadout Bay's turn",
        ["InstallViewModel._scan"] = nameof(JobKind.QueueScan),
        ["InstallViewModel._scanning"] = nameof(JobKind.QueueScan),
        ["InstallViewModel._place"] = nameof(JobKind.Install),
        ["InstalledGamesViewModel._connectRuns"] = nameof(JobKind.InstalledGames),
        ["InstalledGamesViewModel._connecting"] = nameof(JobKind.InstalledGames),
        ["InstalledGamesViewModel._finding"] = nameof(JobKind.InstalledGames),
        ["InstalledGamesViewModel._pressedRun"] = nameof(JobKind.InstalledGames),
        ["InstalledGamesViewModel._puttingBay"] = nameof(JobKind.Apps),
        ["InstalledGamesViewModel._reads"] = nameof(JobKind.InstalledGames),
        ["InstalledGamesViewModel._searchRun"] = nameof(JobKind.InstalledGames),
        ["InstalledGamesViewModel._startRun"] = nameof(JobKind.InstalledGames),
        ["InstalledGamesViewModel._settingsWait"] = "reads one game's settings, in Loadout Bay's turn",
        ["MainViewModel._renaming"] = nameof(JobKind.RenameForLoader),
        ["MainViewModel._checkingCutShort"] = nameof(JobKind.InstalledGames),
        ["MenuPathsViewModel._checking"] = "a check of the paths dialog, which stops with it",
        ["MenuTabViewModel._busy"] = nameof(JobKind.Setup),
        ["NhddlOfferViewModel._busy"] = nameof(JobKind.GetNhddl),
        ["BayStickOffer._writing"] = nameof(JobKind.BayToStick),
        ["BayStickViewModel._stop"] = nameof(JobKind.BayToStick),
        ["NhddlOfferViewModel._fetching"] = "asks GitHub for the newest release",
        ["OplTabViewModel._busy"] = nameof(JobKind.Setup),
        ["OwnPictureViewModel._keeping"] = "a few KB kept on this PC, beside the earlier ones, while the window for a picture is open; what is sent then is the Artwork page's work",
        ["OwnPictureViewModel._making"] = "draws the picture chosen in that window; nothing is written",
        ["AsyncRelayCommand._tail"] = "a command of any page, whose work has its own flag",
        ["AsyncRelayCommand._run"] = "a command of any page, whose work has its own flag",
        ["SaveListPanel._makingReady"] = "reads saves for a drag, as above",
        ["SettingsViewModel._checkingSaves"] = "looks at the backups before the question to move them",
        ["SettingsViewModel._findRun"] = "searches the network; nothing changes",
        ["SettingsViewModel._finding"] = "searches the network; nothing changes",
        ["SettingsViewModel._movingSaves"] = nameof(JobKind.MoveSaves),
        ["SetupViewModel._autoRuns"] = nameof(JobKind.AutoBackup),
        ["SetupViewModel._cardWork"] = nameof(JobKind.CardJob),
        ["SetupViewModel._filesWork"] = nameof(JobKind.FilesJob),
        ["SetupViewModel._finding"] = "searches the network; nothing changes",
        ["SetupViewModel._meetsAfterJob"] = "from the end of a job's read until Installed Games' Connect has asked, and shows that PS2 or not",
        ["SetupViewModel._oplRuns"] = "the PS2 changes OPL's partition by itself, and the page only says so",
        ["SetupViewModel._puttingBay"] = nameof(JobKind.Apps),
        ["SetupViewModel._saving"] = nameof(JobKind.Setup),
        ["SetupViewModel._turnWait"] = nameof(JobKind.Setup),
        ["SetupViewModel._updatingBay"] = nameof(JobKind.InstalledGames),
        ["SetupViewModel._work"] = nameof(JobKind.Setup),
        ["TabKeyboard._afterJob"] = "where the keyboard goes once a job has ended",
        ["UpdateViewModel._run"] = "the update itself",
    };

    [Fact]
    public void EveryFlagOfTheAppThatSomethingRunsIsAKindOfJobOrSaysWhyNot()
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root(), "src", "Loadout.App"), "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
        {
            var name = "";
            foreach (var line in File.ReadLines(file))
            {
                if (Class().Match(line) is { Success: true } type)
                {
                    name = type.Groups[1].Value;
                }
                else if ((Field().Match(line) is { Success: true } || Property().Match(line) is { Success: true }) && Member(line) is { } member
                    && (Runs().IsMatch(member.Name) || member.Type is "CancellationTokenSource" or "InstallPlace" or "Task"))
                {
                    found.Add(name + "." + member.Name);
                }
            }
        }

        var forgotten = found.Except(Flags.Keys).ToList();
        Assert.True(
            forgotten.Count == 0,
            "New work in the App: " + string.Join(", ", forgotten) + ". An update must wait for it, and closing Loadout asks about it if it writes anything: "
                + "give it a JobKind in Core and what runs of it in MainViewModel.Running.cs, then name it here; or say here why it is none.");
        Assert.Empty(Flags.Keys.Except(found));
    }

    [Fact]
    public void EveryKindOfWorkIsAskedForAndNamedInOrder()
    {
        var asked = new List<JobKind>();

        var running = RunningJobs.All(kind =>
        {
            asked.Add(kind);
            return RunningJob.Reading(kind.ToString());
        });

        Assert.Equal(Enum.GetValues<JobKind>(), asked);

        // Loadout Bay's turn is one of the others', which says what for.
        Assert.Equal(Enum.GetNames<JobKind>().Where(name => name != nameof(JobKind.LoadoutBay)), running.Select(job => job.What));
    }

    [Fact]
    public void SomethingThatOnlyHoldsLoadoutBayMakesAnUpdateWaitToo()
    {
        var running = RunningJobs.All(kind => kind == JobKind.LoadoutBay ? RunningJob.Reading("using Loadout Bay on the PS2") : null);

        Assert.Equal("Loadout is using Loadout Bay on the PS2. Update when that is done.", RunningJobs.UpdateWaits(running));
        Assert.Null(RunningJobs.Closing(running));
    }

    [Fact]
    public void AnUpdateNamesAllItWaitsForAndClosingOnlyWhatItWouldCut()
    {
        RunningJob[] running = [RunningJob.OnPs2("backing up a disc", "One stops."), RunningJob.Reading("reading from the PS2"), RunningJob.OnPs2("copying artwork to X (Y:)", "Two stops.")];

        Assert.Equal("Loadout is backing up a disc, reading from the PS2, and copying artwork to X (Y:). Update when that is done.", RunningJobs.UpdateWaits(running));
        Assert.Equal("One stops. Two stops.", RunningJobs.Closing(running));
        Assert.Equal("Loadout is backing up a disc, and reading from the PS2. Update when that is done.", RunningJobs.UpdateWaits(running[..2]));
    }

    [Theory]
    [InlineData(@"X:\Backups\PS2", true)]
    [InlineData(@"x:\", true)]
    [InlineData(@"C:\X", false)]
    [InlineData(RunningJob.AnyDrive, true)]
    public void ADriveIsWrittenToByWhateverHasAFolderOnIt(string place, bool writes)
    {
        RunningJob[] running = [RunningJob.Reading("reading"), RunningJob.OnPc("compressing", null, null, "", place)];

        Assert.Equal(writes, RunningJobs.WritesTo(running, @"X:\"));
    }

    [Fact]
    public void WorkThatAlwaysWritesOnThisPcAndDoesntSayWhereHoldsEveryDrive()
    {
        // The automatic backup into a saves folder on the stick, for one: without the folder nobody would know that X: is written to.
        foreach (var kind in new[] { JobKind.AutoBackup, JobKind.BayToStick, JobKind.CardJob, JobKind.DiscBackup, JobKind.DriveGames, JobKind.GetNhddl, JobKind.MoveSaves, JobKind.PrepareDrive, JobKind.RenameForLoader })
        {
            var running = RunningJobs.All(asked => asked == kind ? RunningJob.Reading("doing something") : null);

            Assert.True(RunningJobs.WritesTo(running, @"X:\"), kind.ToString());
            Assert.Equal("doing something", Assert.Single(running).What);
        }

        // One that does say is taken at its word, and a read holds nothing.
        Assert.False(RunningJobs.WritesTo(RunningJobs.All(kind => kind == JobKind.AutoBackup ? RunningJob.OnPc("backing up", null, @"C:\Saves") : null), @"X:\"));
        Assert.False(RunningJobs.WritesTo(RunningJobs.All(kind => kind == JobKind.Apps ? RunningJob.Reading("reading") : null), @"X:\"));
    }

    [Fact]
    public void AFolderThatStandsInForADriveIsNotItsNeighbour()
    {
        RunningJob[] running = [RunningJob.OnPc("installing", null, @"C:\Test\stick2\DVD")];

        Assert.False(RunningJobs.WritesTo(running, @"C:\Test\stick"));
        Assert.True(RunningJobs.WritesTo(running, @"C:\Test\stick2"));
    }

    [Fact]
    public void AnInstallAsksWhatElseThereIsWithoutItself()
    {
        static RunningJob? Of(JobKind kind) => kind == JobKind.Install ? RunningJob.OnPc("installing", null, @"X:\") : null;

        Assert.True(RunningJobs.WritesTo(RunningJobs.All(Of), @"X:\"));
        Assert.Empty(RunningJobs.All(Of, but: JobKind.Install));
    }

    [Fact]
    public void TheInstallsSayWhatClosingDoesAndWhichDrivesTheyNeed()
    {
        var x = InstallTarget.On(new DriveTarget(@"X:\", "STICK", "exFAT", 1, 1, 1, DriveKind.Usb), null);
        var y = InstallTarget.On(new DriveTarget(@"Y:\", "CARD", "exFAT", 1, 1, 2, DriveKind.Usb), null);
        var ps2 = InstallTarget.Ps2("10.0.0.2");

        Assert.Null(RunningJobs.Installs(null, [], @"C:\Saves"));

        var alone = RunningJobs.Installs(x, [], @"C:\Saves")!;
        Assert.Equal("installing on STICK (X:)", alone.What);
        Assert.Equal("An install on STICK (X:) is running. Closing cancels it, and what was written of the game is deleted.", alone.Closing);
        Assert.Equal([@"X:\"], alone.Writes);

        // One that waits needs its drive too, and a PS2's replaced card is backed up on this PC.
        var waits = RunningJobs.Installs(ps2, [y], @"C:\Saves")!;
        Assert.EndsWith("Another one waits, on CARD (Y:), and isn't started.", waits.Closing, StringComparison.Ordinal);
        Assert.Equal([@"C:\Saves", @"Y:\"], waits.Writes);
        Assert.EndsWith("2 more wait and aren't started.", RunningJobs.Installs(ps2, [y, x], "")!.Closing, StringComparison.Ordinal);

        // Still being looked at: nothing runs yet, and closing drops it.
        Assert.Equal("An install on CARD (Y:) is about to start. Closing drops it.", RunningJobs.Installs(null, [y], "")!.Closing);
    }

    // The methods that begin work with the PS2 as a read. Any other begins it as a change, named, which closing Loadout asks about.
    [Theory]
    [InlineData("AppsViewModel*.cs", "Begin", new[] { "AnswerPutRightAsync", "FindAndConnectAsync", "ReadOnThisPcAsync", "ReadProjectAsync", "RefreshAsync" })]
    [InlineData("InstalledGamesViewModel.cs", "BeginWork", new[] { "CantChangeNowAsync", "ConnectOnceAsync", "GiveCardsAsync", "SearchAsync" })]
    public void OnlyWorkThatReadsBeginsAsARead(string files, string begin, string[] reads)
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root(), "src", "Loadout.App", "ViewModels"), files))
        {
            var method = "";
            foreach (var line in File.ReadLines(file))
            {
                method = Method().Match(line) is { Success: true } named ? named.Groups[1].Value : method;
                if (line.Contains(begin + "(PageWork.Reads)", StringComparison.Ordinal))
                {
                    found.Add(method);
                }

                // The one that says what it is, and nothing round it.
                Assert.False(line.Contains("SetConnecting(true)", StringComparison.Ordinal) && method != "BeginWork", file + ": " + method);
            }
        }

        Assert.Equal(reads, found);
    }

    [Fact]
    public void AJobAloneHasItsOwnQuestionAndBesideOthersALine()
    {
        var copy = RunningJob.OnPs2("working on the PS2's files", "Loadout is copying.") with { Alone = new ClosingWords("Stop the copy?", "1 of 3.") };
        var other = RunningJob.OnPs2("copying artwork", "Loadout is copying artwork.");

        Assert.Equal(new ClosingWords("Stop the copy?", "1 of 3."), RunningJobs.ClosingQuestion([RunningJob.Reading("reading"), copy]));
        Assert.Equal(new ClosingWords("Close Loadout?", "Loadout is copying. Loadout is copying artwork."), RunningJobs.ClosingQuestion([copy, other]));
        Assert.Equal(new ClosingWords("Close Loadout?", "Loadout is copying artwork."), RunningJobs.ClosingQuestion([other]));
        Assert.Null(RunningJobs.ClosingQuestion([RunningJob.Reading("reading")]));
    }

    [Fact]
    public void AStepNothingStopsKeepsTheWindowOpen()
    {
        var renames = RunningJob.OnPc("renaming", "Loadout is renaming.") with { Wait = "Close it once that is done.", Alone = new ClosingWords("Stop?", "No.") };

        Assert.Equal("Close it once that is done.", RunningJobs.ClosingWaits([RunningJob.OnPs2("x", "X."), renames]));
        Assert.Null(RunningJobs.ClosingWaits([RunningJob.OnPs2("x", "X.")]));

        // Also of a kind that holds every drive as it doesn't say where it writes.
        var held = Assert.Single(RunningJobs.All(kind => kind == JobKind.GetNhddl ? renames : null));
        Assert.Equal((RunningJob.AnyDrive, renames.Wait, renames.Alone), (Assert.Single(held.Writes), held.Wait, held.Alone));
    }

    [Fact]
    public void NothingRunningAsksNothing()
    {
        Assert.Empty(RunningJobs.All(_ => null));
        Assert.Null(RunningJobs.UpdateWaits([]));
        Assert.Null(RunningJobs.Closing([]));
    }

    private static string Root()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "Loadout.slnx")))
        {
            folder = folder.Parent;
        }

        return folder?.FullName ?? throw new InvalidOperationException("The repository's folder wasn't found.");
    }

    [GeneratedRegex(@"^(?:public|internal) .*\b(?:class|record) (\w+)")]
    private static partial Regex Class();

    // The name and the type, without what is nullable or generic of it; null for what can't be a flag, as a function.
    private static (string Name, string Type)? Member(string line)
    {
        var match = Field().Match(line) is { Success: true } field ? field : Property().Match(line);
        var type = match.Groups[1].Value.TrimEnd('?');
        var bare = type.IndexOf('<') is > 0 and var at ? type[..at] : type;
        return bare is "Func" or "Action" or "PageStatus" or "RelayCommand" or "AsyncRelayCommand" ? null : (match.Groups[2].Value, bare);
    }

    // A field of any type, a tuple too; and a property that is set by the class itself, which stands for a flag.
    [GeneratedRegex(@"^    (?:private|internal) (?:static )?(?:readonly |volatile )*((?:\([^)]*\)|[\w.]+(?:<.*>)?)\??) (_\w+)(?: =.*)?;")]
    private static partial Regex Field();

    [GeneratedRegex(@"^    (?:public|internal) (bool|int|string\??|Task\??) (\w+) \{ get; (?:private )?set; \}")]
    private static partial Regex Property();

    [GeneratedRegex(@"^    (?:public|private|internal|protected) .*?(\w+)(?:<\w+>)?\((?!.*=>.*;)")]
    private static partial Regex Method();

    // A name that ends in one of these words: _busy, _movingSaves, _cardWork.
    [GeneratedRegex("(^_?|[a-z0-9_](?=[A-Z]))((?i)busy|work|working|run|runs|running|scansrunning|job|saving|moving|movingsaves|renaming|sending|ejecting|connecting|updating|updatingbay|putting|puttingb\\w+|puttingr\\w+|answering|fetching|converting|checking|checkingcutshort|checkingsaves|finding|restoring|exporting|importing|backingup|scanning|copying|deleting|removing|installing|formatting|preparing|writing)$")]
    private static partial Regex Runs();
}
