namespace Loadout.Drives;

public sealed class InstallCourseTests
{
    private static readonly DriveTarget Stick = new(@"X:\", "STICK", "FAT32", 32_000, 16_000, 0x1234, DriveKind.Usb);
    private static readonly DriveTarget Card = Stick with { Root = @"Y:\", Label = "CARD", VolumeSerial = 0x5678 };
    private static readonly DriveSetup Setup = DriveSetupGuess.For(Stick);
    private static readonly InstallTarget OnStick = InstallTarget.On(Stick, Setup);

    private readonly InstallPlace _place = new();
    private readonly InstallCourse _course;
    private readonly List<string> _steps = [];
    private IReadOnlyList<DriveTarget> _plugged = [Stick, Card];
    private Action? _looked;
    private TaskCompletionSource _prepared = Done();

    public InstallCourseTests() => _course = new InstallCourse(
        _place,
        () =>
        {
            _steps.Add("look");
            _looked?.Invoke();
            return Task.FromResult(_plugged);
        },
        _ => Setup);

    [Fact]
    public async Task AnInstallTakesThePlaceLooksAsksLooksAgainAndRuns()
    {
        var end = await Run(OnStick, InstallAnswer.Yes);

        Assert.Equal((InstallEnd.Ran, null), end);
        Assert.Equal(["look", "ask STICK (X:)", "look", "run STICK (X:)"], _steps);
        Assert.Null(_place.Held);
    }

    [Fact]
    public async Task WithoutAQuestionOneLookIsEnough()
    {
        await Run(OnStick, InstallAnswer.Unasked);

        Assert.Equal(["look", "ask STICK (X:)", "run STICK (X:)"], _steps);
    }

    [Fact]
    public async Task OneThatWaitedRunsOnItsOwnTargetWhateverIsPluggedInOrPicked()
    {
        var first = _place.TryTake(InstallTarget.On(Card, Setup), CancellationToken.None)!;
        var running = Run(OnStick, InstallAnswer.Unasked);
        _plugged = [Card, Stick with { FreeBytes = 7 }];

        first.Dispose();

        Assert.Equal(InstallEnd.Ran, (await running.WaitAsync(TimeSpan.FromSeconds(10))).End);
        Assert.Equal("run STICK (X:)", _steps[^1]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ADriveGoneAsItsTurnComesOrWhileItsQuestionWasOpenStartsNothing(int look)
    {
        _looked = () => _plugged = _steps.Count(step => step == "look") >= look ? [Card] : _plugged;

        var end = await Run(OnStick, InstallAnswer.Yes);

        Assert.Equal((InstallEnd.NotStarted, "STICK (X:) is no longer there"), end);
        Assert.DoesNotContain(_steps, step => step.StartsWith("run", StringComparison.Ordinal));
        Assert.Null(_place.Held);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ACancelWhileItLooksEndsItBeforeAnythingElse(int look)
    {
        _looked = () =>
        {
            if (_steps.Count(step => step == "look") == look)
            {
                _place.Held!.Cancel();
                _plugged = [];
            }
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run(OnStick, InstallAnswer.Yes));

        // Neither its question nor a word of a drive that is gone.
        Assert.Equal(look == 1 ? ["look"] : ["look", "ask STICK (X:)", "look"], _steps);
        Assert.Null(_place.Held);
    }

    [Theory]
    [InlineData(InstallAnswer.No, InstallEnd.Declined)]
    [InlineData(InstallAnswer.Prepare, InstallEnd.Prepare)]
    public async Task ANoAndPrepareRunNothingAndLeaveThePlaceFree(InstallAnswer answer, InstallEnd end)
    {
        Assert.Equal(end, (await Run(OnStick, answer)).End);

        Assert.Equal(answer == InstallAnswer.No ? ["look", "ask STICK (X:)"] : ["look", "ask STICK (X:)", "prepare X:"], _steps);
        Assert.Null(_place.Held);
    }

    [Fact]
    public async Task OnlyItsOwnDriveBeingHeldStopsIt()
    {
        _course.DriveHeld = drive => drive.Key == Card.Key ? "it is being ejected" : null;

        Assert.Equal(InstallEnd.Ran, (await Run(OnStick, InstallAnswer.Unasked)).End);
        Assert.Equal((InstallEnd.NotStarted, "it is being ejected"), await Run(InstallTarget.On(Card, Setup), InstallAnswer.Unasked));
    }

    [Fact]
    public async Task ADriveHeldWhileItsQuestionWasOpenStopsItToo()
    {
        // Prepare or Eject begun on it from another page meanwhile.
        _course.DriveHeld = _ => _steps.Contains("ask STICK (X:)") ? "it is being ejected" : null;

        Assert.Equal((InstallEnd.NotStarted, "it is being ejected"), await Run(OnStick, InstallAnswer.Yes));
        Assert.Equal(["look", "ask STICK (X:)", "look"], _steps);
    }

    [Fact]
    public async Task AnInstallThatWaitsForADriveToBePreparedStartsOnlyOnceThatIsOver()
    {
        _prepared = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var asked = Run(OnStick, InstallAnswer.Prepare);
        var waiting = Run(OnStick, InstallAnswer.Unasked);
        await Task.Delay(50);

        // Else it would write to the drive as Prepare looks at it, which then refuses.
        Assert.Equal(["look", "ask STICK (X:)", "prepare X:"], _steps);
        Assert.True(_place.Held!.Prepares);

        // Erased and formatted, it is another drive: what waited for the old one is told so.
        _plugged = [Stick with { VolumeSerial = 0x4321, Label = "" }];
        _prepared.SetResult();
        Assert.Equal((InstallEnd.Prepare, null), await asked.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal((InstallEnd.NotStarted, "STICK (X:) was prepared or changed since, so start it again"), await waiting.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Null(_place.Held);
    }

    [Fact]
    public async Task ACancelWhileTheDriveIsPreparedIsSeenOnceThatIsOver()
    {
        _prepared = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var asked = Run(OnStick, InstallAnswer.Prepare);

        _place.Held!.Cancel();
        _prepared.SetResult();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asked.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Null(_place.Held);
    }

    [Fact]
    public async Task ThePs2NeedsNoLook()
    {
        await Run(InstallTarget.Ps2("10.0.0.2"), InstallAnswer.Unasked);

        Assert.Equal(["ask the PS2", "run the PS2"], _steps);
    }

    [Fact]
    public async Task OneThatDoesntWaitSaysThatThePlaceIsTaken()
    {
        using var held = _place.TryTake(OnStick, CancellationToken.None);

        Assert.Equal((InstallEnd.Busy, null), await Run(OnStick, InstallAnswer.Unasked, wait: false));
        Assert.Empty(_steps);
    }

    [Fact]
    public async Task AnInstallThatFailsGivesThePlaceBack()
    {
        await Assert.ThrowsAsync<IOException>(() => _course.RunAsync(
            OnStick, true, null, _ => InstallAnswer.Unasked, (_, _) => throw new IOException("full"), null, CancellationToken.None));

        Assert.Null(_place.Held);
    }

    private static TaskCompletionSource Done()
    {
        var done = new TaskCompletionSource();
        done.SetResult();
        return done;
    }

    private Task<(InstallEnd End, string? Why)> Run(InstallTarget target, InstallAnswer answer, bool wait = true) => _course.RunAsync(
        target,
        wait,
        null,
        now =>
        {
            Assert.NotNull(_place.Held);
            _steps.Add("ask " + now.Where);
            return answer;
        },
        (hold, now) =>
        {
            Assert.Same(_place.Held, hold);
            _steps.Add("run " + now.Where);
            return Task.CompletedTask;
        },
        async drive =>
        {
            _steps.Add("prepare " + drive.Letter);
            await _prepared.Task;
        },
        CancellationToken.None);
}
