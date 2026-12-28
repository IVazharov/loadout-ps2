using System.IO;
using System.Windows.Controls;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Drives;
using Loadout.Persistence;

namespace Loadout.App;

/// <summary>
/// "Put Loadout Bay on a USB stick…", from the link to the result, on sticks that are folders: what the first page and Settings say then, and that
/// Copy is off while Loadout does something else to the stick. No drive is written to.
/// </summary>
public sealed class BayStickTests
{
    private const string Elf = "loadout-bay.elf";
    private static readonly byte[] Bay = [.. Enumerable.Range(0, 300_000).Select(i => (byte)(i * 7))];

    private readonly DriveTarget _stick = TestApp.Drive("STICK", 0x1111, "FAT32");
    private readonly DriveTarget _card = TestApp.Drive("CARD", 0x2222, "exFAT") with { Kind = DriveKind.SdCard };

    private static TestApp App(params DriveTarget[] drives) => new(before => before.BundledBay = Bay, drives);

    /// <summary>The dialog as the window opens it, left open; by then Loadout has looked at the cards of the drives plugged in, as it does when it starts.</summary>
    private static async Task<BayStickViewModel> Open(TestApp app, bool inSettings = false)
    {
        await app.Settled();
        BayStickViewModel? dialog = null;
        app.Main.Stick.ShowDialog = shown => dialog = shown;
        (inSettings ? app.Main.Stick.PutFromSettingsCommand : app.Main.Stick.PutCommand).Execute(null);
        Assert.NotNull(dialog);
        return dialog;
    }

    private static async Task<bool> Copy(BayStickViewModel dialog)
    {
        var closed = false;
        dialog.Closes += (_, _) => closed = true;
        dialog.CopyCommand.Execute(null);
        await Ui.Until(() => !dialog.IsCopying);
        await Ui.Idle();
        if (closed)
        {
            dialog.Dispose();
        }

        return closed;
    }

    /// <summary>Each text the note is told of from now on: a screen reader says it every time.</summary>
    private static List<string> Told(BayStickViewModel dialog)
    {
        var told = new List<string>();
        dialog.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(BayStickViewModel.Note))
            {
                told.Add(dialog.Note);
            }
        };
        return told;
    }

    private static string On(DriveTarget drive) => InstallTarget.NameOf(drive);

    private static string[] Files(DriveTarget drive) => [.. Directory.GetFiles(drive.Root, "*", SearchOption.AllDirectories).Select(file => Path.GetFileName(file)).Order()];

    // Narrator said "button" and no more: a button with a spinner in it has no text of its own. The dialog's XAML, without its window.
    [Fact]
    public Task TheCopyButtonHasItsNameForAScreenReader() => Ui.Run(async () =>
    {
        using var app = App(_stick);
        var dialog = await Open(app);
        using var themes = new AppThemes();
        var view = ArtworkBarTests.View("BayStickDialog.xaml");
        var at = view.LastIndexOf("<Button", view.IndexOf("x:Name=\"CopyButton\"", StringComparison.Ordinal), StringComparison.Ordinal);
        const string End = "</Button>";
        var button = ArtworkBarTests.Load<Button>(view[at..(view.IndexOf(End, at, StringComparison.Ordinal) + End.Length)]);
        button.DataContext = dialog;
        await Ui.Idle();
        var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(button);
        Assert.Equal("Copy to " + _stick.Letter, peer.GetName());
        Assert.Contains(nameof(dialog.CopyName), (string[])typeof(BayStickViewModel).GetField("Shown", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!);
    });

    // The link, the dialog, the copy; then the card is what to do on the PS2, also after a restart, until a PS2 has connected.
    [Fact]
    public Task TheFirstPagePutsItOnAStickAndThenSaysWhatToDoOnThePs2() => Ui.Run(async () =>
    {
        string? kept;
        using (var app = App(_stick))
        {
            var games = app.Main.Installed;
            Assert.Equal((true, false, false, false), (games.OffersStick, games.OffersStickAgain, games.HasEmptySteps, games.ConnectIsPrimary));
            using (var view = new PageView(games, app.Main))
            {
                // Of the two Connects the card's is the amber one, as on every page.
                Assert.Equal(["ConnectNext"], view.All<Button>().Where(button => button.Style == button.TryFindResource("PrimaryButton") || Controls.Buttons.GetIsPrimary(button)).Select(button => button.Name));
            }

            Assert.DoesNotContain("a download of its own", games.EmptyDetail, StringComparison.Ordinal);

            var dialog = await Open(app);
            Assert.Equal((_stick, "", true, "_Copy to " + _stick.Letter), (dialog.Selected?.Drive, dialog.Note, dialog.CanCopy, dialog.CopyLabel));
            Assert.True(await Copy(dialog));

            Assert.Equal(Bay, File.ReadAllBytes(_stick.Root + Elf));
            Assert.Equal([Elf], Files(_stick));
            Assert.Equal((StatusKind.Ok, "Loadout Bay is on " + On(_stick), "Press Eject " + _stick.Letter + ", then take the stick out.", "Eject " + _stick.Letter), Said(games));
            Assert.Equal((false, true, true, false), (games.OffersStick, games.OffersStickAgain, games.HasEmptySteps, games.ConnectIsPrimary));
            Assert.Equal(("Start Loadout Bay on the PS2", 3), (games.EmptyHeadline, games.EmptySteps.Count));
            Assert.Contains(app.Log.Recent, line => line.EndsWith("Loadout Bay " + ProductInfo.Version + " was copied to " + On(_stick) + ".", StringComparison.Ordinal));

            // Once more: it is there.
            Assert.True(await Copy(await Open(app)));
            Assert.Equal("Loadout Bay is already on " + On(_stick), games.Status.Headline);
            Assert.Equal([Elf], Files(_stick));
            kept = new UiStateStore(app.Database).Get(BayOnStick.Key);
        }

        using var ps2 = Ps2Tests.Ps2(out var host);
        using (var app = new TestApp(before =>
        {
            before.BundledBay = Bay;
            Ps2Tests.At(before, host);
            new UiStateStore(before.Database).Set(BayOnStick.Key, kept!);
        }))
        {
            var games = app.Main.Installed;
            Assert.True(games.HasEmptySteps);
            games.ConnectCommand.Execute(null);
            await Ui.Until(() => games.IsConnected && !games.IsConnectRunning);
            Assert.False(games.HasEmptySteps || games.OffersStick || games.OffersStickAgain || games.OffersGuide);
            await app.Settled();
        }
    });

    [Fact]
    public Task SettingsSaysItInItsOwnNote() => Ui.Run(async () =>
    {
        using var app = App(_stick);
        var (stick, before) = (app.Main.Stick, app.Main.Installed.Status);
        Assert.Equal((BayStickTexts.SettingsNote, true, false), (stick.SettingsNote, stick.IsOffered, stick.OffersEject));

        Assert.True(await Copy(await Open(app, inSettings: true)));

        Assert.StartsWith("Loadout Bay is on " + On(_stick) + ". Press Eject " + _stick.Letter + ", plug it into the PS2, start wLaunchELF there", stick.SettingsNote, StringComparison.Ordinal);
        Assert.Equal((true, "Eject " + _stick.Letter, true), (stick.OffersEject, stick.EjectLabel, stick.CanEject));
        Assert.Equal(before, app.Main.Installed.Status);

        // Windows keeps it, then lets it go.
        app.Drives.Ejects = _ => DriveEjectResult.Failed("Windows said no.");
        stick.EjectCommand.Execute(null);
        await Ui.Until(() => stick.OffersEject);
        await app.Settled();
        Assert.Contains("Windows said no.", stick.EjectLine, StringComparison.Ordinal);
        app.Drives.Ejects = _ =>
        {
            app.Drives.Now();
            return DriveEjectResult.Done;
        };
        stick.EjectCommand.Execute(null);
        await Ui.Until(() => !app.Main.Target.Eject!.IsEjecting);
        await app.Settled();
        Assert.False(stick.OffersEject);
        Assert.Contains("STICK", stick.EjectLine, StringComparison.Ordinal);
        Assert.DoesNotContain("Windows said no.", stick.EjectLine, StringComparison.Ordinal);
    });

    // "Eject E:" goes when the stick does; a refusal takes the second line, under a headline that stays green.
    [Fact]
    public Task EjectBesideTheResultIsForThatStickWhileItIsThere() => Ui.Run(async () =>
    {
        using var app = App(_stick, _card);
        var games = app.Main.Installed;
        var ejected = new List<DriveTarget>();
        app.Drives.Ejects = drive =>
        {
            ejected.Add(drive);
            return DriveEjectResult.Failed("Windows said no.");
        };
        var dialog = await Open(app);
        dialog.Selected = dialog.Rows.Single(row => row.Drive.Root == _stick.Root);
        Assert.True(await Copy(dialog));

        app.Main.FollowLink(games.Status.Link);
        await Ui.Until(() => ejected.Count == 1 && !app.Main.Target.Eject!.IsEjecting);
        await app.Settled();
        Assert.Equal(_stick, Assert.Single(ejected));
        Assert.Equal((StatusKind.Ok, "Loadout Bay is on " + On(_stick), "Eject " + _stick.Letter), (games.Status.Kind, games.Status.Headline, games.Status.Link));
        Assert.Contains("Windows said no.", games.Status.Detail, StringComparison.Ordinal);

        app.Drives.Now(_card);
        app.Main.Target.Refresh();
        Assert.Equal(("Loadout Bay is on " + On(_stick), ""), (games.Status.Headline, games.Status.Link));
        app.Main.FollowLink("Eject " + _stick.Letter);
        await Ui.Idle();
        Assert.Single(ejected);
    });

    // Ejected, "press Eject" would be about nothing: it says that the stick can come out, and what is next.
    [Fact]
    public Task OnceEjectedTheResultSaysToTakeItOut() => Ui.Run(async () =>
    {
        using var app = App(_stick);
        app.Drives.Ejects = _ =>
        {
            app.Drives.Now();
            return DriveEjectResult.Done;
        };
        Assert.True(await Copy(await Open(app)));
        app.Main.FollowLink("Eject " + _stick.Letter);
        await Ui.Until(() => app.Main.Installed.Status.Link.Length == 0 && !app.Main.Target.Eject!.IsEjecting);
        await app.Settled();
        Assert.Equal((StatusKind.Ok, "Loadout Bay is on " + On(_stick), "The stick is ejected: take it out, and go on with the steps below.", ""), Said(app.Main.Installed));
    });

    // Pulled out by hand after Windows refused: nothing is left to press Eject for, on the card, in Settings and at the drive picker, also when the
    // stick is back.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ARefusedEjectIsForgottenWithTheStick(bool inSettings) => Ui.Run(async () =>
    {
        using var app = App(_stick);
        await app.Pick(_stick);
        var (stick, games, eject) = (app.Main.Stick, app.Main.Installed, app.Main.Target.Eject!);
        Assert.True(await Copy(await Open(app, inSettings)));
        stick.EjectCommand.Execute(null);
        await Ui.Until(() => (inSettings ? stick.EjectLine : games.Status.Detail).Contains("Not in this test.", StringComparison.Ordinal));
        await app.Settled();
        Assert.Contains("Not in this test.", eject.Text, StringComparison.Ordinal);

        app.Drives.Now();
        app.Main.Target.Refresh();
        Assert.False(stick.HasEjectLine || stick.OffersEject);
        if (!inSettings)
        {
            Assert.Equal((StatusKind.Ok, "Loadout Bay is on " + On(_stick), "The stick is out. Go on with the steps below.", ""), Said(games));
        }

        app.Drives.Now(_stick);
        app.Main.Target.Refresh();
        await app.Settled();
        Assert.Equal(_stick, app.Main.Target.Drive);
        Assert.Equal("", eject.Text);
    });

    // Loadout started from the stick keeps it in use: closing it comes first.
    [Fact]
    public Task TheStickLoadoutRunsFromHasNoEject() => Ui.Run(async () =>
    {
        using var app = App(_stick);
        app.Main.Stick.AppFolder = Path.Combine(_stick.Root, "Loadout");

        Assert.True(await Copy(await Open(app)));

        Assert.Equal(("Loadout runs from this stick: close Loadout before you take it out.", ""), (app.Main.Installed.Status.Detail, app.Main.Installed.Status.Link));
    });

    [Fact]
    public Task CopyIsOffWhileLoadoutInstallsToTheStickPreparesOrEjectsIt() => Ui.Run(async () =>
    {
        using var app = App(_stick, _card);
        var dialog = await Open(app);
        using var game = await DrivesTests.Running(app, _stick);
        dialog.Selected = dialog.Rows.Single(row => row.Drive.Root == _stick.Root);
        var uses = "Loadout is using " + On(_stick) + ". Copy once that is done.";
        await IsOff("an install");
        game.LetGo();
        await IsOn("an install");

        var over = new TaskCompletionSource<PrepareResult>();
        app.Prepare = (_, _) => over.Task;
        app.Answer = _ => new QuestionAnswer(0, "PS2");
        var prepare = app.Main.Target.Prepare!.PrepareAsync(_stick);
        await Ui.Until(() => app.Main.Target.Prepare.IsErasing);
        await IsOff("Prepare for PS2");
        over.SetResult(new PrepareResult(null, "Windows' permission wasn't given.", true));
        await prepare;
        await IsOn("Prepare for PS2");

        using var held = new ManualResetEventSlim();
        app.Drives.Ejects = _ =>
        {
            held.Wait(TimeSpan.FromSeconds(30));
            return DriveEjectResult.Failed("no");
        };
        var eject = app.Main.Target.Eject!.EjectAsync(_stick);
        await IsOff("an eject");
        held.Set();
        await eject;
        await IsOn("an eject");
        dialog.Dispose();
        await app.Settled();

        async Task IsOff(string what)
        {
            await Ui.Until(() => !dialog.CanCopy);
            Assert.True(dialog.Note == uses, what + ": " + dialog.Note);

            // Pressed all the same, as by a key on its way.
            dialog.CopyCommand.Execute(null);
            await Ui.Idle();
            Assert.False(File.Exists(_stick.Root + Elf), what);
        }

        async Task IsOn(string what)
        {
            await Ui.Until(() => dialog.CanCopy);
            Assert.True(dialog.Note.Length == 0, what + ": " + dialog.Note);
        }
    });

    // The other way round: nothing erases or ejects the stick while the file is written, and an update waits.
    [Theory]
    [InlineData("FAT32")]
    [InlineData("exFAT")]
    public Task WhileItCopiesTheStickIsKeptAndCancelStopsIt(string fileSystem) => Ui.Run(async () =>
    {
        var stick = _stick with { FileSystem = fileSystem };
        var exFat = fileSystem == "exFAT";
        using var app = App(stick);
        await app.Pick(stick);
        var (began, ended) = (new TaskCompletionSource(), new TaskCompletionSource());
        app.Main.Stick.Copy = (_, _, _, stop) =>
        {
            began.SetResult();
            stop.WaitHandle.WaitOne(TimeSpan.FromSeconds(30));
            ended.Task.Wait(TimeSpan.FromSeconds(30), CancellationToken.None);
            return new BayStickResult(stop.IsCancellationRequested ? BayStickOutcome.Cancelled : BayStickOutcome.Copied);
        };
        var status = app.Main.Installed.Status;
        var dialog = await Open(app);
        dialog.Anyway = exFat;
        var note = dialog.Note;
        Assert.Equal(exFat, note.StartsWith("The PS2 may show this stick as empty", StringComparison.Ordinal));
        var told = Told(dialog);
        dialog.CopyCommand.Execute(null);
        await began.Task;

        Assert.Equal((true, false, false, false, "Copying…"), (dialog.IsCopying, dialog.CanCopy, dialog.CanChoose, dialog.CancelIsDefault, dialog.CopyLabel));

        // The note is as it was: it isn't "Loadout is using it", which this copy does, nor that the stick fills up as the file goes there.
        app.Drives.Now(stick with { FreeBytes = 1000 });
        app.Main.Target.Refresh();
        await Ui.Idle();
        Assert.Equal((note, exFat), (dialog.Note, dialog.NoteWarns));
        Assert.Empty(told);
        Assert.False(app.Main.Target.Eject!.CanEjectDrive(stick));
        Assert.False(app.Main.Target.Prepare!.CanPrepare);
        Assert.Contains("putting Loadout Bay on a USB stick", app.Main.UpdateWaits(), StringComparison.Ordinal);

        // Cancel closes the dialog at once; the stick is Loadout's until the copy has ended.
        dialog.Dispose();
        await Ui.Idle();
        Assert.False(app.Main.Target.Eject.CanEjectDrive(stick));
        ended.SetResult();
        await app.Settled();
        Assert.Equal(status, app.Main.Installed.Status);
        Assert.False(app.Main.Installed.HasEmptySteps);
    });

    [Fact]
    public Task AFailureStaysInTheDialogAndCopyCanBePressedAgain() => Ui.Run(async () =>
    {
        File.WriteAllBytes(_stick.Root + Elf, [1, 2, 3]);
        using var app = App(_stick);
        var dialog = await Open(app);
        await Ui.Until(() => dialog.Note.StartsWith("It has a loadout-bay.elf already.", StringComparison.Ordinal));
        using (File.Open(_stick.Root + Elf, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(await Copy(dialog));
        }

        Assert.StartsWith("Loadout couldn't copy to " + On(_stick) + ": ", dialog.Note, StringComparison.Ordinal);
        Assert.Equal((true, true), (dialog.NoteWarns, dialog.CanCopy));
        Assert.Contains(app.Log.Recent, line => line.Contains("Loadout Bay wasn't copied to " + On(_stick) + ": ", StringComparison.Ordinal));
        Assert.Equal([Elf], Files(_stick));
        Assert.False(app.Main.Installed.HasEmptySteps);

        Assert.True(await Copy(dialog));
        Assert.Equal([Elf, Elf + ".bak"], Files(_stick));
    });

    // Another stick in the same port as Copy is pressed, before Loadout has heard of it: the same letter, another volume.
    [Fact]
    public Task NothingGoesToAStickThatTookTheChosenOnesPlace() => Ui.Run(async () =>
    {
        using var app = App(_stick);
        var dialog = await Open(app);
        app.Drives.Now(_stick with { VolumeSerial = 0x3333, Label = "OTHER" });

        Assert.False(await Copy(dialog));

        Assert.Empty(Files(_stick));
        await Ui.Until(() => dialog.Rows is [{ Drive.Label: "OTHER" }]);
        dialog.Dispose();
    });

    // Sticks that come and go while the dialog is open: the picker at GAMES ON doesn't move.
    [Fact]
    public Task TheDialogFollowsTheSticksAsTheyComeAndGo() => Ui.Run(async () =>
    {
        using var app = App();
        var dialog = await Open(app);
        Assert.Equal(("No USB stick in this PC", false, true, "_Copy"), (dialog.NoteHeadline, dialog.CanCopy, dialog.CancelIsDefault, dialog.CopyLabel));

        await Plug(_card);
        Assert.Equal((_card, true, false), (dialog.Selected?.Drive, dialog.OffersAnyway, dialog.CanCopy));
        dialog.Anyway = true;
        Assert.True(dialog.CanCopy);

        await Plug(_card, _stick);
        Assert.Equal((_stick, 2, false, true), (dialog.Selected?.Drive, dialog.Rows.Count, dialog.OffersAnyway, dialog.CanCopy));
        dialog.Pick(dialog.Rows.Single(row => row.Drive.Root == _card.Root));
        Assert.False(dialog.Anyway || dialog.CanCopy);

        app.Drives.Now();
        dialog.LookAgain();
        await Ui.Until(() => dialog.Rows.Count == 0);
        Assert.Equal((null, 0, "No USB stick in this PC"), (dialog.Selected, dialog.Rows.Count, dialog.NoteHeadline));
        Assert.Null(app.Main.Target.Drive);
        dialog.Dispose();
        await Ui.Idle();

        // Loadout looks at the cards on a drive as it comes, and Copy waits for that.
        async Task Plug(params DriveTarget[] drives)
        {
            app.Drives.Now(drives);
            app.Main.Target.Refresh();
            await app.Settled();
        }
    });

    // A stick that hangs keeps whoever reads it waiting: that is never the window, as the dialog opens, when it comes to the front, and after a
    // copy failed, when a stick is most likely to.
    [Fact]
    public Task TheDialogReadsTheDrivesAndTheStickOffTheWindowsThread() => Ui.Run(async () =>
    {
        using var app = App(_stick);
        var looks = new System.Collections.Concurrent.ConcurrentQueue<bool>();
        app.Main.Stick.Look = drive =>
        {
            looks.Enqueue(Ui.IsHere);
            return BayStickLook.Of(drive);
        };
        app.Main.Stick.Copy = (_, _, _, _) => new BayStickResult(BayStickOutcome.Failed, "No.");
        await app.Settled();
        var before = app.Drives.Reads;

        var dialog = await Open(app);
        await Ui.Until(() => app.Drives.Reads.All == before.All + 1);
        dialog.LookAgain();
        await Ui.Until(() => app.Drives.Reads.All == before.All + 2);
        Assert.False(await Copy(dialog));
        await Ui.Until(() => app.Drives.Reads.All == before.All + 3);
        await Ui.Until(() => !looks.IsEmpty);

        Assert.Equal(before.OnWindow, app.Drives.Reads.OnWindow);
        Assert.DoesNotContain(true, looks);
        dialog.Dispose();
        await Ui.Idle();
    });

    [Fact]
    public Task AScreenReaderHearsANoteOnce() => Ui.Run(async () =>
    {
        using var app = App(_stick, _card);
        var dialog = await Open(app);
        await Ui.Idle();
        var told = Told(dialog);
        var (stick, card) = (dialog.Rows.Single(row => row.Drive.Root == _stick.Root), dialog.Rows.Single(row => row.Drive.Root == _card.Root));

        // Choosing the drive, what the look at it finds, the box on and off, and the drives read again.
        dialog.Pick(card);
        await Task.Delay(100);
        dialog.Anyway = true;
        dialog.Anyway = false;
        app.Main.Target.Refresh();
        await Ui.Idle();
        Assert.StartsWith("The PS2 may show this card as empty", Assert.Single(told), StringComparison.Ordinal);

        // Once another note stood there it is news again.
        dialog.Pick(stick);
        dialog.Pick(card);
        Assert.Equal([dialog.Note, "", dialog.Note], told);
        dialog.Dispose();
        await Ui.Idle();
    });

    [Fact]
    public void ANotesLastWordNeverStandsAlone() => Assert.Equal(
        "It holds 2\u00A0games, so use another\u00A0stick.",
        new Controls.WholeUnitsConverter { LongestLoneWord = 6 }.Convert("It holds 2 games, so use another stick.", typeof(string), null!, System.Globalization.CultureInfo.InvariantCulture));

    // A build without the file keeps the way there was: the README.
    [Fact]
    public Task ALoadoutWithoutTheFileOffersNothing() => Ui.Run(async () =>
    {
        using var app = new TestApp(_stick);
        app.Main.Stick.ShowDialog = _ => Assert.Fail("There is nothing to copy.");

        Assert.False(app.Main.Stick.IsOffered || app.Main.Installed.OffersStick);
        Assert.True(!app.Main.Installed.ConnectIsPrimary && app.Main.Installed.OffersGuide);
        app.Main.Stick.PutCommand.Execute(null);
        await Ui.Idle();
    });

    private static (StatusKind Kind, string Headline, string Detail, string Link) Said(InstalledGamesViewModel games) =>
        (games.Status.Kind, games.Status.Headline, games.Status.Detail, games.Status.Link);
}
